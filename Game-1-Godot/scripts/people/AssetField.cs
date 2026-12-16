using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 3.8.4 and 5.13.1; D112, D177): Godot math types only, no GD.*
// call, no Node, no clock, no RNG. Linked into both visual test projects by the scripts/people/*.cs wildcard. AR0 froze
// the entry points; AR2a fills them (spec 14.1.4).
//
// WHAT A PLACED ASSET PUBLISHES. Every built layer publishes its own anchor field, DERIVED LAST from its own built
// coverage on the composed body's bone splines and blobs, after the canonical, posture and rest frames (D112; the
// effect maker's "derive last, never transform a field", MVT 16.1), so a Versyn hunch or an Arval cranium moves the
// anchor, never the asset:
//   EDGE  each boundary of the coverage as a path, classified by THE FOUNDATION'S ONE RULE (DetailBuilder.FieldOf and
//         ClassifyEdge, F2b, review-2 note N8; never a rule of AssetField's own) into the TEN worn classes (hem, lower,
//         upper, cuff, collar, lead, armhole, opening, inner, covered; GearGrammar.EdgeClasses less the three a held part
//         kind declares), a lame stack's edge.lower.<k> and edge.lower.last. The one fact the classifier cannot see in
//         one asset's geometry, whether a bottom boundary is the outfit's HEM, comes from the composer
//         (LayerInstance.HemParts, carried in LayerPlacement) as EdgeFlags.Lowest (SC-A0, RA fix 3);
//   SEAM  seam.closure (theta 0), seam.side.X (theta +-90), seam.back (theta 180), a helm's seam.meridian.<k>;
//   FACE  face.outer with its chart (u = theta * r(s), v = s * L in tiles, one repeat count per (asset, part));
//   POINT the asset's landmarks (point.apex, point.sternum, point.crown, point.eyeline, point.knuckle.<k>, point.toe),
//         each lame's ends, a hang's hem corners;
//   RING  ring.s<value>, a cross-section at s.
// It is published as the Foundation's sampled DetailBuilder.Field (data, not delegates), so it caches with its piece,
// compares across threads and tests without geometry; DetailBuilder binds every module call to it by the one placement
// grammar. Whether an edge is EXPOSED is never decided here: that is Core's coverage algebra at assembly (D177).
//
// HOW AN EDGE IS FOUND (AR2a). A part's coverage is cut into atoms at every cell end in s and every arc end in theta;
// the boundary between a covered atom and an open one (or the span's end) is a set of unit segments, chained through
// every vertex where the face turns INTO the opening (a reflex corner: the bottom corners of an armhole) and split where
// it turns away (a convex corner: the cuirass's neck edge meeting the top of the armhole). So an armhole is ONE edge,
// its two sides and its sill together, and the Foundation's classifier reads its mean outward direction as the side of
// the body (ClassifyEdge's armhole rule), never three separate lead and upper edges. Each sample's outward direction is
// the surface step from the edge toward the opening, laid in the tangent plane, and its running direction N x outward,
// so the face is on the edge's left seen from outside (F2b's convention).

/// <summary>The anchor field of a built layer, and its hand-over to the detail builder (spec 3.8.4, 5.13.1; AR2a).</summary>
public static class AssetField
{
    /// <summary>The anchor vocabulary's word for a helm's meridians (spec 3.8.4: <c>seam.meridian.&lt;k&gt;</c>, the gores'
    /// seams; <c>path.meridian</c>, the line a comb runs on): one home for the word the publisher names those anchors with
    /// and an <c>a.segment</c> row's division into gores reads (DetailBuilder.Armor.cs), so the division and the seams it
    /// publishes can never be spelled apart.</summary>
    public const string MeridianWord = "meridian";

    /// <summary>
    /// THE TEN WORN EDGE CLASSES (spec 3.8.4; review-2 note N27, RV4R2-84): <see cref="GearGrammar.EdgeClasses"/> less
    /// <see cref="GearGrammar.DeclaredEdgeClasses"/>, in the grammar's order. A worn edge is classified by geometry in the
    /// body frame, so it can only ever be one of these; <c>blade</c>, <c>rim</c> and <c>cartouche</c> exist only because a
    /// held part kind declared them on a host that has no body frame. Derived from the two vocabularies, never typed here,
    /// so a class the grammar gains is a worn class unless the grammar declares it held.
    /// </summary>
    public static readonly IReadOnlyList<string> WornEdgeClasses =
        GearGrammar.EdgeClasses.Where(c => !GearGrammar.DeclaredEdgeClasses.Contains(c, StringComparer.Ordinal)).ToList();

    /// <summary>
    /// The load error for a worn edge of <paramref name="pieceId"/> classified <paramref name="edgeClass"/>, or null when
    /// the class is one of the ten <see cref="WornEdgeClasses"/> (note N27). A declared held class on a worn asset would
    /// let a shield's rim kit bind a cuirass's hem by accident (T93's one edge kit binds both by class), and a class outside
    /// the grammar would bind nothing silently; either is a load error, returned as the notice (errors are returned, never
    /// thrown, spec 4.6), and the publisher drops the edge (a MISS, D21). The publisher calls it on every edge it names.
    /// </summary>
    public static string? WornEdgeClassError(string pieceId, string edgeClass)
        => WornEdgeClasses.Contains(edgeClass, StringComparer.Ordinal) ? null
         : $"[layers] {pieceId}: a worn edge classified '{edgeClass}', which is not one of the ten geometric classes "
           + $"({string.Join(", ", WornEdgeClasses)}); the edge is dropped (a load error, review-2 note N27)";

    /// <summary>
    /// The anchors <paramref name="asset"/> publishes, derived from its built <paramref name="forms"/> on
    /// <paramref name="body"/> (D112), in the publisher's fixed order (kind, then name). Pure.
    ///
    /// EDGE CLASSES ARE THE FOUNDATION'S (RA fix 1): every boundary is classified by <c>DetailBuilder.FieldOf</c> /
    /// <c>ClassifyEdge</c> (F2b, review-2 note N8), the one rule the held composer uses too, with
    /// <c>EdgeFlags.Lowest</c> set for the bottom boundary of each part in the asset's <see cref="LayerInstance.HemParts"/>
    /// (RA fix 3) and the axilla and neck flags read from the region table; AssetField never classifies by a rule of its
    /// own. ClassifyEdge always answers (<c>lead</c> is its fallback for a free edge), so there is no "unclassifiable"
    /// edge. EDGE NAMES ARE UNIQUE PER ASSET: FieldOf numbers <c>&lt;class&gt;.&lt;i&gt;</c> per grid (one grid per part),
    /// so the per-part fields are merged with a stated renaming (<c>&lt;class&gt;.&lt;i&gt;</c> renumbered in (part, then
    /// the grid's own order)); a name collision is one notice and a MISS (the later edge is dropped and said), never a
    /// silent overwrite. DEPARTURE (SC-A0): the notices are returned beside the field, which has no channel of its own.
    /// </summary>
    public static (DetailBuilder.Field Field, IReadOnlyList<string> Notices) Derive(LayerInstance asset, LayerForms forms,
                                                                                    LayerBody body, PeopleKit kit,
                                                                                    GearLayersCatalog layers)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(forms);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(kit);
        ArgumentNullException.ThrowIfNull(layers);
        var d = new Deriver(asset, forms, body, kit, layers.Config, layers.FitsOff ? null : layers.Config.Fit.GetValueOrDefault(body.Race));
        d.Run();
        var field = new DetailBuilder.Field(asset.PieceId, d.Anchors);
        Sides.AddOrUpdate(field, new SideTables(d.Rides, d.Charts));
        return (field, d.Notices);
    }

    /// <summary>
    /// THE FIELD'S EDGES AS CORE READS THEM (RA fix 1): one <see cref="EdgeTrace"/> per EDGE anchor of
    /// <paramref name="field"/>, in the field's order, its name and class exactly as published and its samples' canonical
    /// (Part, S, Theta) (<c>DetailBuilder.AnchorSample</c> carries them). <see cref="StrataPlacer.ExposedEdges"/> takes
    /// these, so every edge name Core reports exposed is a name the field published. Pure.
    /// </summary>
    public static IReadOnlyList<EdgeTrace> Traces(DetailBuilder.Field field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge)
                    .Select(a => new EdgeTrace(a.Name, DetailBuilder.EdgeClassOf(a),
                                               a.Samples.Select(s => (s.Part, (double)s.S, (double)s.Theta)).ToList()))
                    .ToList();
    }

    /// <summary>
    /// The asset's EDGE anchors as the polylines the Foundation's SurfaceChart caches per-vertex distances to (D177: at
    /// most <see cref="SurfaceChart.MaxEdgesPerAsset"/> per asset, a cached side array never uploaded), in the field's
    /// order, so assembly can write the signed distance to the nearest EXPOSED edge into CUSTOM2.z.
    ///
    /// OVER THE CAP (RA fix 22): a T4 lame cascade can publish more edges than the cap. The edges dropped are the
    /// <c>inner</c> and <c>covered</c> ones first (they never take a module), then the last in the field's order, and
    /// every dropped edge is NAMED in one notice, never a silent truncation. DEPARTURE (SC-A0): the notices are returned
    /// beside the lines. AR2a types it.
    ///
    /// TWO POOLS, ONE EACH (FX-7, audit S1-009/S1-023): a keep-out's cut (class <c>opening</c>) is capped on its OWN,
    /// against <see cref="SurfaceChart.MaxCutEdgesPerAsset"/>, never pooled with the other nine worn and declared
    /// classes' <see cref="SurfaceChart.MaxEdgesPerAsset"/>. BoundaryEdges' chaining necessarily splits an irregular
    /// keep-out's rim (Versyn's dorsal spine, Solteria's wing root) at every convex corner of its own boundary, which
    /// published dozens of small <c>opening</c> fragments competing with the asset's hem, collar and cuffs for the one
    /// shared budget of eight; most lost, so most of the cut went unfinished (a notice named them, but a cut takes its
    /// roll or rim like any other edge, whatever the cap - the owner's rule). The two pools are capped independently
    /// and then recombined in the field's own order, so the surviving lines are exactly as if one cap had simply grown
    /// for cut edges: <see cref="SurfaceChart.MaxCutEdgesPerAsset"/> is wide enough that a shipped keep-out's own
    /// fragments fit inside it, and <see cref="SurfaceChart.MaxEdgesPerAsset"/> keeps its old meaning for everything
    /// else. Past either budget, the edge is still named in its own notice (G4): never a silent truncation.
    /// </summary>
    public static (IReadOnlyList<SurfaceChart.EdgeLine> Lines, IReadOnlyList<string> Notices) EdgeLines(DetailBuilder.Field field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var edges = field.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge).ToList();
        var cut = edges.Where(a => DetailBuilder.EdgeClassOf(a) == "opening").ToList();
        var worn = edges.Where(a => DetailBuilder.EdgeClassOf(a) != "opening").ToList();
        var notices = new List<string>();
        var droppedCut = CapToBudget(cut, SurfaceChart.MaxCutEdgesPerAsset, field.HostId, "cut", notices);
        var droppedWorn = CapToBudget(worn, SurfaceChart.MaxEdgesPerAsset, field.HostId, "edges", notices);
        var dropped = new HashSet<string>(droppedCut.Concat(droppedWorn), StringComparer.Ordinal);
        var lines = edges.Where(a => !dropped.Contains(a.Name))
                          .Select(a => new SurfaceChart.EdgeLine("edge." + a.Name, DetailBuilder.EdgeClassOf(a), a.Samples.Select(s => s.P).ToList()))
                          .ToList();
        return (lines, notices);
    }

    /// <summary>
    /// The names <see cref="EdgeLines"/> drops from one budget POOL (the cut class alone, or the other nine classes
    /// together, FX-7): <c>inner</c> and <c>covered</c> first (they never take a module; never true of the cut pool,
    /// whose one class always takes one), from the end of the pool's own field order, then whatever is still over the
    /// pool's own cap, from the end. Appends one notice naming <paramref name="pool"/> and every dropped name when it
    /// drops anything (G4): the cap is never lifted past its own budget, only lifted to it, so a pool that is still
    /// over its (generous) budget still says so, by name, never by a silently shrinking picture.
    /// </summary>
    private static List<string> CapToBudget(List<DetailBuilder.FieldAnchor> pool, int budget, string hostId, string label, List<string> notices)
    {
        var keep = new List<DetailBuilder.FieldAnchor>(pool);
        var dropped = new List<string>();
        for (var i = keep.Count - 1; i >= 0 && keep.Count > budget; i--)
            if (!GearGrammar.EdgeTakesModules(DetailBuilder.EdgeClassOf(keep[i])))
            {
                dropped.Add(keep[i].Name);
                keep.RemoveAt(i);
            }
        while (keep.Count > budget)
        {
            dropped.Add(keep[^1].Name);
            keep.RemoveAt(keep.Count - 1);
        }
        if (dropped.Count > 0)
            notices.Add($"[layers] {hostId}: {pool.Count} {label} published, the chart keeps {budget}; dropped {string.Join(", ", dropped.Select(n => "edge." + n))} (D177, RA fix 22, FX-7)");
        return dropped;
    }

    /// <summary>
    /// THE KEEP-OUTS THAT APPLY TO <paramref name="asset"/>, BUILT ONCE (RA fix 23): the race's K2 keep-outs
    /// (<see cref="RaceLayerFit.KeepOuts"/> of <paramref name="fit"/>, each resolved from its <c>part:</c>, <c>group:</c> or
    /// <c>piece:</c> target and its pad on <paramref name="body"/>, filtered by its strata), the glyph reserves on their
    /// regions, and the gap keep-outs (a gap that must show the stratum beneath), all as the Foundation's canonical
    /// <c>DetailBuilder.KeepOut</c>s the detail builder skips by. <see cref="Placed"/> and
    /// <see cref="LayerBuilder.EdgeModules"/> both take its output, so the two can never resolve a keep-out differently.
    /// <paramref name="fit"/> is null for Planoman (no fit file) and under <c>--fit none</c>. Pure. AR2a.
    /// AR2a: a target resolves to canonical cells through the coverage grammar (a region, a group or a part span), each
    /// grown by its pad (plan) along s on its part and by the pad's angle at the part's mean radius round it; a
    /// <c>piece:</c> target is a race feature whose volume is not in the coverage grammar and is said in one notice
    /// (LookAssembler's feature keep-outs carry it); the glyph reserve is the library's <c>keepouts</c> rows on the asset's
    /// parts; a gap keep-out is every flexion region inside the asset's span it leaves open (the armhole, the elbow pit).
    /// </summary>
    public static IReadOnlyList<DetailBuilder.KeepOut> KeepOuts(RaceLayerFit? fit, LayerInstance asset, LayerBody body, PeopleKit kit,
                                                                 GearLayersCatalog layers)
        => KeepOuts(fit, asset, body, kit, layers, null);

    /// <summary>
    /// <see cref="KeepOuts(RaceLayerFit?, LayerInstance, LayerBody, PeopleKit, GearLayersCatalog)"/>, with every keep-out
    /// whose target resolves to no cell on this body named in <paramref name="notices"/> (K1). The load lint
    /// (GearLayersLint.KeepOutTargets) already says so for a target the vocabularies do not hold; this is the geometry
    /// half, for a feature whose parts the composed body cannot place (a part the race removed, a part with no root).
    /// </summary>
    public static IReadOnlyList<DetailBuilder.KeepOut> KeepOuts(RaceLayerFit? fit, LayerInstance asset, LayerBody body, PeopleKit kit,
                                                                 GearLayersCatalog layers, List<string>? notices)
        => KeepOuts(fit, asset, body, kit, layers, notices, MergeStep);

    /// <summary>
    /// <see cref="KeepOuts(RaceLayerFit?, LayerInstance, LayerBody, PeopleKit, GearLayersCatalog, List{string}?)"/> with the
    /// feature keep-outs merged on a grid of <paramref name="step"/> pads (<see cref="MergeKeepOuts"/>); a negative step
    /// keeps one keep-out per cell, as K1 emitted them (the probe's baseline, never a shipped path).
    /// </summary>
    internal static IReadOnlyList<DetailBuilder.KeepOut> KeepOuts(RaceLayerFit? fit, LayerInstance asset, LayerBody body, PeopleKit kit,
                                                                   GearLayersCatalog layers, List<string>? notices, double step)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(kit);
        ArgumentNullException.ThrowIfNull(layers);
        var cfg = layers.Config;
        var geo = LayerGeometry.Base(kit, body.Race, body.Build, body.Head);
        var list = new List<DetailBuilder.KeepOut>();
        var parts = asset.Cover.Select(c => c.Part).Distinct(StringComparer.Ordinal).ToList();
        if (fit is not null)
            foreach (var k in fit.KeepOuts)
            {
                if (k.Strata is { Count: > 0 } strata && !strata.Contains(asset.Stratum, StringComparer.Ordinal)) continue;
                var targets = KeepOutCells(k.Of, cfg, kit, body.Race, geo, LayerGeometry.Canon(kit, body.Race, body.Build, body.Head), out var why);
                if (targets.Count == 0 && why is not null)
                    notices?.Add($"[layers] {asset.PieceId}: keep-out '{k.Of}' of the {body.Race} fit holds no cell ({why}); it protects nothing");
                // One rule's padded cells, by part in first-cell order, then merged per part (D0-3): K1 handed the
                // builder one keep-out PER CELL, and a crown that resolves to a thousand overlapping station cells cut
                // every INK record of a heavy helm into slivers round each of them (DetailBuilder.ClipInk), past the
                // 252-record table (lineup.nerrus.helmet.heavy 1114 records, S2.D0 cap2).
                var byPart = new List<(string Part, double PadS, double PadTh, List<DetailBuilder.KeepOut> Cells)>();
                foreach (var cell in targets)
                {
                    if (!parts.Contains(cell.Part, StringComparer.Ordinal)) continue;
                    var (padS, padTh) = PadOf(geo, cell, k.Pad);
                    var at = byPart.FindIndex(x => x.Part == cell.Part);
                    if (at < 0) byPart.Add((cell.Part, padS, padTh, [Keep($"feature.{k.Of}", cell, padS, padTh)]));
                    else byPart[at].Cells.Add(Keep($"feature.{k.Of}", cell, padS, padTh));
                }
                foreach (var (_, padS, padTh, cells) in byPart)
                    list.AddRange(step < 0 ? cells : MergeKeepOuts(cells, step * padS, step * padTh));
            }
        // The gap keep-outs: every flexion region the asset's span crosses and its coverage leaves open must show the
        // stratum beneath (spec 3.8.6), so no module of this asset may sit in it.
        foreach (var r in cfg.Regions.Values.Where(r => r.Flex).OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            if (!parts.Contains(r.Host, StringComparer.Ordinal) || r.Blob) continue;
            var (lo, hi) = (r.Lo.Value, r.Hi.Value);
            var mid = (lo + hi) / 2;
            var arc = r.Arc ?? (0, 360);
            var thMid = (arc.A0 + arc.A1) / 2;
            var onPart = asset.Cover.Where(c => c.Part == r.Host).ToList();
            var s0 = onPart.Where(c => double.IsFinite(c.S0)).Select(c => c.S0).DefaultIfEmpty(1).Min();
            var s1 = onPart.Where(c => double.IsFinite(c.S1)).Select(c => c.S1).DefaultIfEmpty(0).Max();
            if (mid < s0 || mid > s1 || LayerCoverage.Contains(onPart, r.Host, mid, LayerBuilder.Wrap(thMid))) continue;
            list.Add(new DetailBuilder.KeepOut($"gap.{r.Id}", r.Host, (float)lo, (float)hi, (float)arc.A0, (float)arc.A1));
        }
        return list;
    }

    /// <summary>
    /// The asset as the Foundation's detail builder needs it (DetailBuilder.PlacedForm): its id (the jitter seed's piece
    /// id), layer kind, stratum and ply, material family (gear-details.json <c>byMaterial</c>) and shading class (the
    /// finish row), the WORN size block (D173: <c>params.worn</c> x the race's gearScale, K5), its tier, whether it is a
    /// player's (C6), its published <paramref name="field"/>, the outermost present surface it seats on, and the
    /// keep-outs that apply (<see cref="KeepOuts"/>'s output: the race's K2 keep-outs, the glyph reserves on their
    /// regions, the gaps that must show the stratum beneath). Pure.
    /// AR2a: the joints its details ride and its parts' chart scales are the ones <see cref="Derive"/> measured on the
    /// body with the field (F2b's RideSpan and PartChart: the builder has no body to ask), carried with the field.
    /// </summary>
    public static DetailBuilder.PlacedForm Placed(LayerInstance asset, DetailBuilder.Field field, DetailBuilder.ISeatSurface seat,
                                                  IReadOnlyList<DetailBuilder.KeepOut> keepOuts, string materialFamily,
                                                  string shadingClass, bool player, float gearScale)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(seat);
        ArgumentNullException.ThrowIfNull(keepOuts);
        if (keepOuts.Count > 0 && seat is FormSurface form) keepOuts = SeatCrossings(field, form, keepOuts);
        return new DetailBuilder.PlacedForm(asset.PieceId, asset.Kind, asset.Stratum, asset.Ply, materialFamily ?? "", shadingClass ?? "",
                                            GearGrammar.SizeBlock.Worn, asset.Tier, player, gearScale, field, seat, keepOuts)
        {
            Rides = RidesOf(field), Charts = ChartsOf(field),
        };
    }

    /// <summary>
    /// The keep-outs, plus one on a face sample's OWN coordinates wherever the seat moves that sample onto another part
    /// inside a keep-out. WHY: the builder tests a detail's keep-outs on the (part, s, theta) its face published
    /// (DetailBuilder.KeepOutHit), but seats it on the outermost surface (FormSurface), which can be a different part: a
    /// greathelm's neck face runs up under the head shell to s 0.7, and a rivet published there is drawn on the head
    /// shell beside the Versyn's cheek spines, 0.03 from where its coordinates say; its jaw face (the jaw, a blob under
    /// the head shell) is moved 0.045-0.057 onto the same strip (S2.K1-fix diag4, diag7). Resolving the crest onto the
    /// jaw itself was tried and dropped: a cell projected onto a small blob from a station 0.05 off it is far wider than
    /// the strip, and it took about 200 helm rivets nowhere near the crest (reach1). Each crossing grid
    /// sample keeps out its own half grid step round it (half the row step in s, half the column step in theta), so every
    /// slot interpolated next to it is tested where it is drawn. A sample the seat keeps on its own part adds nothing, so
    /// an asset with no crossing keeps its keep-outs as they were. Deterministic: the field's own order.
    /// </summary>
    private static IReadOnlyList<DetailBuilder.KeepOut> SeatCrossings(DetailBuilder.Field field, FormSurface seat,
                                                                      IReadOnlyList<DetailBuilder.KeepOut> keepOuts)
    {
        static bool Inside(DetailBuilder.KeepOut k, string part, double s, double th)
        {
            if (k.Part != "*" && !string.Equals(k.Part, part, StringComparison.Ordinal)) return false;
            if (s < k.S0 || s > k.S1) return false;
            var off = ((th - (k.Theta0 + k.Theta1) / 2) % 360 + 540) % 360 - 180;
            return Math.Abs(off) <= Math.Abs(k.Theta1 - k.Theta0) / 2;
        }
        static double Turn(double a, double b) => Math.Abs(((b - a) % 360 + 540) % 360 - 180);

        List<DetailBuilder.KeepOut>? extra = null;
        foreach (var face in field.Anchors)
        {
            if (face.Kind != GearGrammar.AnchorKind.Face || face.Columns < 2) continue;
            var cols = face.Columns;
            var rows = face.Samples.Count / cols;
            if (rows < 2) continue;
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++)
                {
                    var s = face.Samples[r * cols + c];
                    var (part, ss, th) = seat.Read(DetailBuilder.SeatSample(seat, s).P);
                    if (part is null || string.Equals(part, s.Part, StringComparison.Ordinal)) continue;
                    var hit = keepOuts.FirstOrDefault(k => Inside(k, part, ss, th));
                    if (hit is null) continue;
                    var up = face.Samples[Math.Min(r + 1, rows - 1) * cols + c];
                    var down = face.Samples[Math.Max(r - 1, 0) * cols + c];
                    var ds = Math.Max(Math.Abs(up.S - s.S), Math.Abs(s.S - down.S)) / 2;
                    var left = face.Samples[r * cols + Math.Max(c - 1, 0)];
                    var right = face.Samples[r * cols + Math.Min(c + 1, cols - 1)];
                    var dth = Math.Max(Turn(s.Theta, right.Theta), Turn(left.Theta, s.Theta)) / 2;
                    (extra ??= []).Add(new DetailBuilder.KeepOut(hit.Reason, s.Part, (float)(s.S - ds), (float)(s.S + ds),
                                                                 (float)(s.Theta - dth), (float)(s.Theta + dth)));
                }
        }
        if (extra is null) return keepOuts;
        // D0-3 (review2 N-S2-17 (2)): the crossing samples' boxes, one per grid sample, are merged per reason and part as
        // the rule's own cells are (MergeKeepOuts), so a greathelm whose neck face crosses onto the head shell under a crown
        // is not handed one rectangle per sample to cut its INK records round. EXACT (no snap, step 0): the boxes already
        // lie on the face's own sample grid, so equal rows and columns join whole, and A1's snap is a rule's pad, which
        // a crossing box does not carry. Same union, fewer rectangles, none thinner than a box.
        var merged = extra.GroupBy(k => (k.Reason, k.Part)).SelectMany(g => MergeKeepOuts(g.ToList(), 0, 0));
        return keepOuts.Concat(merged).ToList();
    }

    // ---- added by AR2a beside the frozen entry points ----------------------------------------------------------------

    /// <summary>The material family of an asset (spec 3.7.10's <c>byMaterial</c>; a <c>mail</c> stratum is <c>mail</c>
    /// whatever its metal, as LookAssembler's PieceFamily reads it), <c>bare</c> for a material the library does not map.</summary>
    public static string MaterialFamilyOf(LayerInstance asset, GearDetailsConfig details)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(details);
        if (asset.Stratum == "mail") return "mail";
        return details.ByMaterial.TryGetValue(asset.Material, out var f) ? f : "bare";
    }

    /// <summary>The shading class an edge-module host hands the detail builder. The builder reads neither this nor the
    /// family (they are the host record's, for the finish pass at assembly), so the edge pieces take the asset's family
    /// word and the asset's own pieces the palette's class through <see cref="Placed"/>'s caller.</summary>
    public static string ShadingClassOf(LayerInstance asset, GearDetailsConfig details) => MaterialFamilyOf(asset, details);

    /// <summary>
    /// The asset's surface field pattern as ONE full-chart field record per drawing (review 2b, RV4R2-50, note N16:
    /// <c>InkRegions.FieldEverywhere</c>, never one record per part chart): its family's surface ladder at its tier
    /// (spec 3.7.8: the one substitutive row), at the pattern's period by the tier's density and its own contrast, in the
    /// family's low ink role. Equal drawings on two pieces are then one record of the look's table (InkRegions.Build
    /// merges exact duplicates), and a bounded ornament field still wins where it reaches (SurfaceChart). Null, with a
    /// notice, when the library has no ladder or pattern for the family (D21).
    /// </summary>
    public static InkRegion? SurfaceRecord(LayerInstance asset, GearDetailsConfig details, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(notices);
        var family = MaterialFamilyOf(asset, details);
        if (!details.Surfaces.TryGetValue(family, out var ladder) || ladder.Count < Math.Max(1, asset.Tier))
        {
            notices.Add($"[layers] {asset.PieceId}: no surface ladder for family '{family}' at tier {asset.Tier}; no field record (D21)");
            return null;
        }
        var word = ladder[Math.Clamp(asset.Tier, 1, ladder.Count) - 1];
        if (!details.Patterns.TryGetValue(word, out var row))
        {
            notices.Add($"[layers] {asset.PieceId}: surfaces.{family} names '{word}', which patterns does not hold (D21)");
            return null;
        }
        var period = row.Period > 0 ? TierQuality.Pitch(row.Period, Math.Max(1, asset.Tier), details) : 0;
        return InkRegions.FieldEverywhere(word, SurfaceRole, (float)period, (float)row.Contrast);
    }

    /// <summary>The ink role a surface field pattern draws in (spec 3.7.4: <c>ink.low</c>, "the weave, the grain, the
    /// ring rows": the low-contrast value of the material's own texture).</summary>
    private const string SurfaceRole = "ink.low";

    /// <summary>
    /// ROW W3: a PAINT layer's pattern (the heavy suit's brocade) as ONE full-chart field record, or null when the paint
    /// names no pattern. A field pattern reads its row exactly as <see cref="SurfaceRecord"/> does; a field-family MOTIF
    /// (gear-details.json <c>motifRows</c>: the brocade's floret, a cellular figure on a ground) reads the paint row's own
    /// <c>patternPeriod</c>, since a motif row carries no period. Either way the tier's density law makes it finer
    /// (TierQuality.Pitch, spec 3.7.8: tier is quality, never a bigger flower). The figure draws in <see cref="PaintRole"/>,
    /// the value lift over the ground: the ground and figure COLOUR roles (<c>brocade.ground</c>, <c>brocade.figure</c>) are
    /// the finish table's binding (W11), and this record is what that binding paints. Null, with a notice, for a word
    /// neither table holds (D21). Pure.
    /// </summary>
    public static InkRegion? PaintRecord(LayerInstance paint, GearDetailsConfig details, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(paint);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(notices);
        if (!StrataPlacer.IsPaint(paint))
            throw new ArgumentException($"{paint.PieceId} is a {paint.Kind}, not paint: its surface record is SurfaceRecord's", nameof(paint));
        if (paint.Params["pattern"] is not JsonValue pv || !pv.TryGetValue<string>(out var word)) return null;
        double period1;
        double contrast;
        if (details.Patterns.TryGetValue(word, out var row))
        {
            period1 = row.Period;
            contrast = row.Contrast;
        }
        else if (GearGrammar.MotifFamilyOf(word) == GearGrammar.MotifFamily.Field
                 && paint.Params["patternPeriod"] is JsonValue ppv && ppv.TryGetValue<double>(out var pp) && pp > 0)
        {
            period1 = pp;
            contrast = PaintMotifContrast;
        }
        else
        {
            notices.Add($"[layers] {paint.PieceId}: paint pattern '{word}' is neither a field pattern nor a field motif with a patternPeriod; no record (D21)");
            return null;
        }
        var period = period1 > 0 ? TierQuality.Pitch(period1, Math.Max(1, paint.Tier), details) : 0;
        return new InkRegion(-InkRegions.EverywhereBound, InkRegions.EverywhereBound, -InkRegions.EverywhereBound, InkRegions.EverywhereBound,
                              GearGrammar.InkRegionKinds[2], word, PaintRole, (float)period, (float)contrast, 0f);
    }

    /// <summary>The ink role a paint's figure draws in: <c>ink.lift</c> (spec 3.7.4, x1.15), the figure a woven float
    /// LIGHTER than its ground, as the brocade's flowers are over the near-black silk.</summary>
    private const string PaintRole = "ink.lift";

    /// <summary>A paint motif's contrast: half, the figure plainly apart from its ground (the engraving's field reads at
    /// the same share), where a material's own texture is a tenth of that.</summary>
    private const double PaintMotifContrast = 0.5;

    /// <summary>
    /// THE OUTERMOST PRESENT SURFACE an asset's details seat on (spec 3.7.3 item 5, D170): its own built outer surface,
    /// read from its forms on the body (the shells' t keys and theta keys, its buckets and panels), so a rivet on the
    /// cuirass seats on the cuirass and a roll on the hauberk's cuff on the hauberk. A signed distance (plan, negative
    /// inside) and the outward normal; the nearest part decides. Pure, deterministic, thread-safe.
    /// </summary>
    public static DetailBuilder.ISeatSurface SeatOf(LayerInstance asset, LayerForms forms, LayerBody body, PeopleKit kit)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(forms);
        var geo = LayerGeometry.Base(kit, body.Race, body.Build, body.Head);
        var canon = LayerGeometry.Canon(kit, body.Race, body.Build, body.Head);
        return new FormSurface(FormShape.Of(forms, geo, canon), geo, canon);
    }

    /// <summary>The point <paramref name="at"/> (<c>point.&lt;name&gt;</c>) of an asset on the body, on its built outer
    /// surface, before its forms are complete (an archetype's own parts are placed at it): the points of
    /// <see cref="AssetPoints"/>, which reads them from the body field. Null for a point this asset does not publish.</summary>
    internal static Vector3? PointOf(LayerInstance asset, string at, PieceBuilder.BaseGeometry geo, CanonMap canon, LayerThickness t,
                                     GearLayersConfig cfg)
        => Landmark(asset, at, geo, canon, t, cfg)?.P;

    /// <summary>A published point with what a child placed at it needs to know of its host (AR2a-fix, C-4): the point
    /// on the host's built outer surface, the part the host's surface is read on there, the host's outward normal (the
    /// crown's straight up, a blob landmark's the blob's surface normal, a loft landmark's the body theta direction the
    /// point was pushed out along) and the host's thickness over the body there (a head shell's size and crown raise
    /// counted in), which is the host's outer surface <c>LayerBuilder.Children</c> measures a child's root against.
    /// <c>OnBody</c> (row FX-2): the point is a ribbon's seat, laid on its host chain's body (<see cref="BodyHull"/>), so the
    /// surface a child hung there rests on is that body grown by <c>T</c>, never the seat part's own analytic surface.
    /// <c>Rides</c> (row FX-2): the joint the seat itself rides, so a child hung there moves with its cord (a bracelet's
    /// bead with the forearm), never with a joint chosen for it; null for every other landmark (the child's own rule).</summary>
    internal readonly record struct LandmarkPoint(Vector3 P, string Part, Vector3 N, double T, double Raise, bool OnBody = false,
                                                  string? Rides = null);

    /// <summary><see cref="PointOf"/> as a <see cref="LandmarkPoint"/>; null for a point this asset does not publish.</summary>
    internal static LandmarkPoint? Landmark(LayerInstance asset, string at, PieceBuilder.BaseGeometry geo, CanonMap canon, LayerThickness t,
                                            GearLayersConfig cfg)
    {
        var name = at.StartsWith("point.", StringComparison.Ordinal) ? at["point.".Length..] : at;
        if (RibbonSeatPoint(asset, name, geo, canon, t, cfg) is { } seat) return seat;
        foreach (var (pname, part, s, theta) in AssetPoints(asset, geo, cfg))
        {
            if (pname != name) continue;
            if (geo.Parts.TryGetValue(part, out var def) && def is BlobDef blob)
            {
                var tt = t.At(part, s, theta);
                var radii = blob.Radii;
                if (asset.Profile.Size is { } size)
                    tt = Math.Max(tt, Math.Max(size.Dx, Math.Max(size.Dy, size.Dz)));
                var raise = LayerBuilder.Num(asset.Params["raise"]) ?? 0;
                if (name == PeopleField.Crown)
                    return new LandmarkPoint(blob.Center + new Vector3(0, (float)(radii.Y + tt + raise), 0), part, new Vector3(0, 1, 0), tt, raise);
                var bp = LayerGeometry.BlobPoint(geo, part, theta, s, tt);
                return new LandmarkPoint(bp.P, part, bp.N, tt, raise);
            }
            var sb = LayerGeometry.BodyS(canon, part, s);
            var dir = LayerGeometry.Dir(geo, part, sb, theta);
            var tl = t.At(part, s, theta);
            return new LandmarkPoint(geo.Surface(part, sb, dir, tl), part, dir, tl, 0);
        }
        return null;
    }

    /// <summary>The name prefix of a ribbon's written seats as points (<c>point.seat.&lt;k&gt;</c>).</summary>
    internal const string SeatPointPrefix = "seat.";

    /// <summary>
    /// A RIBBON's written seat k as a point (row FX-2, request IT6-1 option 2): <c>point.seat.&lt;k&gt;</c> of an asset whose
    /// kind row routes to the ribbon path (a strap or a drape, LayerBuilder.RouteOf: the row's path, never the kind word)
    /// is its k-th seat, resolved exactly as the builder lays it (<see cref="LayerBuilder.SeatsOf"/>, then
    /// <see cref="BodyHull.RibbonSeat"/> with no lift): the point the band rests on, on its host chain's body, with that body's
    /// normal there, so an archetype's own <c>parts</c> (an amulet's pendant, a bracelet's charm, a baldric's buckle) are
    /// placed by a seat the row itself wrote, with no new kind and no per-item point. Null for anything else (the asset is
    /// no ribbon, the word is no seat index, the index is past its seats), so every other landmark reads exactly as before.
    /// <para>NOT THE ANCHOR FIELD'S seat.1 (review rv-S2.FX-2): the anchor field the detail module calls read
    /// (Deriver.StrapPath, the trim kits' <c>point.seat.*</c> rivets) publishes a ribbon's path ENDS under <c>seat.0</c>
    /// (its first sample) and <c>seat.1</c> (its LAST), while this landmark's <c>seat.&lt;k&gt;</c> is the k-th WRITTEN seat.
    /// The two name the same seat at <c>seat.0</c> only (the path's first sample is the band's centreline over its first
    /// written seat, this landmark the point under it on the body); <c>seat.1</c> names two different
    /// points in the two mechanisms. Nothing reads <c>point.seat.1</c> by that name today (the rivets take the wildcard
    /// on the anchor field; the shipped pendant and bead hang at <c>point.seat.0</c>), so the clash is latent; unifying
    /// the anchor field's end name belongs to that field's owner (request FX-2-2).</para>
    /// </summary>
    private static LandmarkPoint? RibbonSeatPoint(LayerInstance asset, string name, PieceBuilder.BaseGeometry geo, CanonMap canon,
                                                  LayerThickness t, GearLayersConfig cfg)
    {
        if (!name.StartsWith(SeatPointPrefix, StringComparison.Ordinal)
            || !int.TryParse(name[SeatPointPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var k)
            || LayerBuilder.RouteOf(asset.Kind, cfg, out _) is not { Path: LayerBuilder.RibbonPath }) return null;
        var seats = LayerBuilder.SeatsOf(asset, cfg, geo, []);
        if (k >= seats.Count) return null;
        var (part, s, theta) = seats[k];
        var (p, n, tt, _, _) = BodyHull.RibbonSeat(geo, canon, t, part, s, theta, 0, LayerBuilder.SeatRootIn);
        return new LandmarkPoint(p, part, n, tt, 0, true, geo.RidesAt(part, LayerGeometry.BodyS(canon, part, s)));
    }

    /// <summary>
    /// The points an asset publishes, as (name, part, canonical s or a blob's height, theta), each READ FROM THE BODY
    /// FIELD (PeopleField.Layout; VAS 2.4 item 5: a landmark table in builder code was a defect, and this was one): an
    /// asset over the head's blob publishes the head's points (crown, brow, eyeline, temples, occiput, cheeks); a patch
    /// over the sternum publishes it; a cop or a domed patch its APEX (the asset's own: the middle of its own first
    /// coverage cell, which no body knows); a covered hand (the blob at an arm's free end) its knuckles; a covered foot
    /// (the blob at a leg's free end) its toe. The order and the values are the retired table's, so every field and every
    /// child placed at a point is unchanged.
    /// </summary>
    internal static IEnumerable<(string Name, string Part, double S, double Theta)> AssetPoints(LayerInstance a, PieceBuilder.BaseGeometry geo,
                                                                                               GearLayersConfig cfg)
    {
        var lm = PeopleField.Layout(cfg, geo);
        var parts = a.Cover.Select(c => c.Part).Distinct(StringComparer.Ordinal).ToList();
        foreach (var name in PeopleField.HeadPoints)
            if (lm.TryGetValue(name, out var hp) && parts.Contains(hp.Part))
                yield return (name, hp.Part, hp.S, hp.Theta);
        if (a.Kind is "patch" && lm.TryGetValue(PeopleField.Sternum, out var st) && parts.Contains(st.Part)
            && a.Cover.Any(c => c.Part == st.Part && LayerCoverage.Contains([c], st.Part, st.S, st.Theta)))
            yield return (PeopleField.Sternum, st.Part, st.S, st.Theta);
        if (a.Profile.Crown > 0 || a.Kind == "cop")
        {
            var on = a.Cover.FirstOrDefault(c => !c.Blob && double.IsFinite(c.S0) && double.IsFinite(c.S1));
            if (on is not null)
            {
                var th = on.Th1 - on.Th0 >= 360 - 1e-9 ? 0 : LayerBuilder.Wrap((on.Th0 + on.Th1) / 2);
                yield return ("apex", on.Part, (on.S0 + on.S1) / 2, th);
            }
            else if (a.Cover.FirstOrDefault(c => c.Blob) is { } bc)
                yield return ("apex", bc.Part, 0, 0);
        }
        foreach (var p in parts)
            foreach (var (name, at) in PeopleField.EndPoints(geo, p))
                yield return (name, at.Part, at.S, at.Theta);
    }

    // ---- the people body field --------------------------------------------------------------------------------------

    /// <summary>
    /// THE PEOPLE ROOT'S BODY FIELD (VAS 2.4; fold-in VS2, PLAN F2). The people root publishes, over the shared
    /// <see cref="BodyField"/> of its composed base recipe (roles, bone landmarks, sockets, the role-ruled host words):
    /// <list type="bullet">
    /// <item>its REGIONS, the coverage table of gear-layers.json (the people root's published regions, spec 3.8.1), and
    /// every host word its map (visual-designs.json <c>hosts._roots.person</c>) sends to a region, landed on the region's
    /// cells (a sided region on both sides, each companion part of a region its own site);</item>
    /// <item>its LANDMARKS (spec 3.8.1's points and landmark paths), each derived from what the body publishes: a head
    /// point is the middle of the head region it names (the brow, the temples, the occiput, the cheeks), the crown the
    /// crown region's apex, CENTRE-FRONT and CENTRE-BACK the foot of the chest and of the upper back at their arcs'
    /// middles, a knuckle row from the hand blob's own height and a toe the foot blob's front. What no region or part
    /// gives (the eyeline, the sternum, the neckline, the shoulder ridges, the hip line an edge seat falls back to) is the
    /// root's declared landmark LAYOUT (<see cref="DeclaredLayout"/>): VAS 1's "a root template owns ... a landmark
    /// layout ... the only place plan-unit coordinates are allowed", in ONE home that the builders read; request F2-1
    /// moves it into gear-layers.json beside the regions;</item>
    /// <item>the derived host word <c>encloses</c> (request AR3-1): <see cref="Encloses"/>.</item>
    /// </list>
    /// Engine-free, pure, deterministic.
    /// </summary>
    public sealed class PeopleField
    {
        /// <summary>The people root's name in visual-designs.json <c>hosts._roots</c>.</summary>
        public const string Root = "person";

        /// <summary>The crown point's name: the top of the head blob (its <c>s</c> is the apex marker 1).</summary>
        public const string Crown = "crown";

        /// <summary>The sternum point's name.</summary>
        public const string Sternum = "sternum";

        /// <summary>The group <see cref="Encloses"/> names a spine part by (the cuirass encloses the torso).</summary>
        public const string TorsoGroup = "torso";

        /// <summary>The head points in publishing order (the retired table's order): each the middle of the head region of
        /// the same name, the crown its apex, the eyeline declared.</summary>
        public static readonly IReadOnlyList<string> HeadPoints = [Crown, "brow", "eyeline", "temple.R", "temple.L", "occiput", "cheek.R", "cheek.L"];

        /// <summary>
        /// THE DECLARED LAYOUT: the landmarks of spec 3.8.1 that no published region or part derives, as (name, the region
        /// whose host part they lie on, canonical s or a blob's height, theta), so a body whose region table moves a part
        /// moves them with it. The eyeline sits 0.040 under the head blob's centre (the visor and great-helm slits' line);
        /// the sternum at torso s 0.70 on the front; the NECKLINE's front at s 0.96 and the SHOULDER-RIDGEs' tops at s 0.95,
        /// 70 degrees either side of the front (the drapes' ends); an EDGE seat (<c>trim.belt:edge.lower</c>) at the hip
        /// line's front, s 0.08. These are the retired tables' numbers, unchanged, so every seat and point keeps its value
        /// to the bit (PlacementWriterTests pins the builder's seats to Core's copy, StrataPlacer.Seats).
        /// </summary>
        internal static readonly IReadOnlyList<(string Name, string Region, double S, double Theta)> DeclaredLayout =
        [
            ("eyeline", "brow", -0.040, 0),
            (Sternum, "chest", 0.70, 0),
            ("NECKLINE", "chest", 0.96, 0),
            ("SHOULDER-RIDGE.R", "chest", 0.95, 70),
            ("SHOULDER-RIDGE.L", "chest", 0.95, 290),
            ("EDGE", "chest", 0.08, 0),
        ];

        /// <summary>The landmark paths a drape's <c>from</c> / <c>to</c> may name (spec 3.8.1), each a field landmark.</summary>
        public static readonly IReadOnlyList<string> PathWords = ["NECKLINE", "SHOULDER-RIDGE.R", "SHOULDER-RIDGE.L", "CENTRE-BACK", "CENTRE-FRONT"];

        private static readonly ConditionalWeakTable<GearLayersConfig, ConditionalWeakTable<PieceBuilder.BaseGeometry, LayoutBox>> Layouts = new();

        /// <summary>The cache's value (a ConditionalWeakTable holds reference types only).</summary>
        private sealed record LayoutBox(IReadOnlyDictionary<string, (string Part, double S, double Theta)> Map);

        /// <summary>
        /// The people root's landmarks on one composed body (see the class summary), name to (part, canonical s or a
        /// blob's height, theta). A landmark whose region the table lacks is left out (its asset then publishes no such
        /// point, and a child placed at it is the builder's notice, D21). Region middles are rounded to 9 decimals: the
        /// region table is written in decimal plan units, so the rounded middle is the exact decimal it denotes (the brow
        /// band's (-0.01 + 0.03) / 2 is 0.009999999999999998 in binary, 0.010 as written). Cached per (config, body).
        /// </summary>
        internal static IReadOnlyDictionary<string, (string Part, double S, double Theta)> Layout(GearLayersConfig cfg, PieceBuilder.BaseGeometry geo)
        {
            ArgumentNullException.ThrowIfNull(cfg);
            ArgumentNullException.ThrowIfNull(geo);
            return Layouts.GetValue(cfg, _ => new()).GetValue(geo, g => new LayoutBox(BuildLayout(cfg, g))).Map;
        }

        private static IReadOnlyDictionary<string, (string Part, double S, double Theta)> BuildLayout(GearLayersConfig cfg, PieceBuilder.BaseGeometry geo)
        {
            var lm = new Dictionary<string, (string Part, double S, double Theta)>(StringComparer.Ordinal);
            static double Mid(double a, double b) => Math.Round((a + b) / 2, 9);
            static double ArcMid(RegionRow r) => r.Arc is { } arc ? Mid(arc.A0, arc.A1) : 0;
            if (cfg.Regions.TryGetValue(Crown, out var crown) && crown.Blob && geo.Parts.ContainsKey(crown.Host))
                lm[Crown] = (crown.Host, 1, 0);
            foreach (var name in HeadPoints)
            {
                if (name == Crown) continue;
                // The eyeline is declared (below): no head region is its band. A sided point reads its own side's row
                // (the config expands a .X region to .R and .L, the left's arc already mirrored).
                if (!cfg.Regions.TryGetValue(name, out var r) || !r.Blob || !geo.Parts.ContainsKey(r.Host) || !double.IsFinite(r.Lo.Value + r.Hi.Value))
                    continue;
                lm[name] = (r.Host, Mid(r.Lo.Value, r.Hi.Value), LayerBuilder.Wrap(ArcMid(r)));
            }
            if (cfg.Regions.TryGetValue("chest", out var chest) && geo.Parts.ContainsKey(chest.Host))
                lm["CENTRE-FRONT"] = (chest.Host, chest.Lo.Value, ArcMid(chest));
            if (cfg.Regions.TryGetValue("back.upper", out var back) && geo.Parts.ContainsKey(back.Host))
                lm["CENTRE-BACK"] = (back.Host, back.Lo.Value, ArcMid(back));
            foreach (var (name, region, s, theta) in DeclaredLayout)
                if (cfg.Regions.TryGetValue(region, out var r) && geo.Parts.ContainsKey(r.Host))
                    lm[name] = (r.Host, s, theta);
            return lm;
        }

        /// <summary>
        /// The points a covered part at a limb's free end publishes (the hand's knuckles, the foot's toe), derived from the
        /// part itself, never from its name: a blob that rides the LAST joint of an arm bone is a hand, and its four
        /// knuckles stand 0.6 of its own height under its centre, 15 degrees apart about its front; one that rides the last
        /// joint of a leg bone is a foot, and its toe is its front at its centre height. Any other part publishes none. The
        /// values are the retired table's.
        /// </summary>
        internal static IEnumerable<(string Name, (string Part, double S, double Theta) At)> EndPoints(PieceBuilder.BaseGeometry geo, string part)
        {
            if (!geo.Parts.TryGetValue(part, out var def) || def is not BlobDef blob || blob.Rides is not { } j
                || !BodyRules.TryParseJoint(j, out var bone, out var idx) || geo.BoneById(bone) is not { } bd || idx != bd.Joints.Max())
                yield break;
            if (bd.Role == BoneRole.Arm)
                for (var k = 0; k < 4; k++)
                    yield return ($"knuckle.{k}", (part, -0.6 * blob.Radii.Y, k * 15 - 22.5));
            else if (BodyRules.IsLegRole(bd.Role))
                yield return ("toe", (part, 0, 0));
        }

        /// <summary>A landmark path's seat (spec 3.8.1: a drape's <c>from</c> or <c>to</c>), read from the field: one of
        /// <see cref="PathWords"/>, or an EDGE of another asset (<c>trim.belt:edge.lower</c>) at the declared hip line.
        /// Null for any other word, or a body whose regions lack it.</summary>
        internal static (string Part, double S, double Theta)? PathSeat(string word, GearLayersConfig cfg, PieceBuilder.BaseGeometry geo)
        {
            ArgumentNullException.ThrowIfNull(word);
            var lm = Layout(cfg, geo);
            if (PathWords.Contains(word, StringComparer.Ordinal)) return lm.TryGetValue(word, out var p) ? p : null;
            return word.Contains(":edge.", StringComparison.Ordinal) && lm.TryGetValue("EDGE", out var e) ? e : null;
        }

        // ---- the field ---------------------------------------------------------------------------------------------

        private readonly Dictionary<string, List<(CoverCell Cell, string Side)>> _regionSites;

        /// <summary>The shared body field of the composed base recipe, read through the people root's map.</summary>
        public BodyField Body { get; }

        /// <summary>The composed base body.</summary>
        internal PieceBuilder.BaseGeometry Geo { get; }

        /// <summary>The canonical maps of the composed body (D100).</summary>
        public CanonMap Canon { get; }

        /// <summary>The landmarks (see <see cref="Layout"/>).</summary>
        public IReadOnlyDictionary<string, (string Part, double S, double Theta)> Landmarks { get; }

        /// <summary>The notices of publishing: a region rule whose region compiles to nothing (VAS 2.4: never silent),
        /// and the body field's own.</summary>
        public IReadOnlyList<string> Notices { get; }

        private PeopleField(BodyField body, PieceBuilder.BaseGeometry geo, CanonMap canon,
                            IReadOnlyDictionary<string, (string Part, double S, double Theta)> landmarks,
                            Dictionary<string, List<(CoverCell Cell, string Side)>> regionSites, List<string> notices)
        {
            Body = body;
            Geo = geo;
            Canon = canon;
            Landmarks = landmarks;
            _regionSites = regionSites;
            Notices = notices;
        }

        /// <summary>The words this people body lands through a region (the rest land through <see cref="Body"/>).</summary>
        public IReadOnlyCollection<string> RegionWords => _regionSites.Keys;

        /// <summary>Every host word this people body has (a region site or a role site), in vocabulary order.</summary>
        public IReadOnlyList<string> HostWords(HostMap map)
        {
            ArgumentNullException.ThrowIfNull(map);
            return map.Words.Where(w => _regionSites.ContainsKey(w) || Body.Hosts.ContainsKey(w)).ToList();
        }

        /// <summary>
        /// Publishes the field of one composed people body (<paramref name="body"/> on <paramref name="kit"/>) through
        /// <paramref name="map"/>'s <see cref="Root"/> rules and <paramref name="cfg"/>'s region table. Pure.
        /// </summary>
        public static PeopleField Of(PeopleKit kit, LayerBody body, GearLayersConfig cfg, HostMap map)
        {
            ArgumentNullException.ThrowIfNull(kit);
            ArgumentNullException.ThrowIfNull(body);
            ArgumentNullException.ThrowIfNull(cfg);
            ArgumentNullException.ThrowIfNull(map);
            var geo = LayerGeometry.Base(kit, body.Race, body.Build, body.Head);
            var canon = LayerGeometry.Canon(kit, body.Race, body.Build, body.Head);
            var field = BodyField.Publish(geo.Recipe, map, Root);
            var notices = field.Notices.ToList();
            var sites = new Dictionary<string, List<(CoverCell Cell, string Side)>>(StringComparer.Ordinal);
            foreach (var word in map.Words)
                foreach (var rule in map.RulesFor(Root, word))
                {
                    if (rule.Region is not { } region) continue;
                    var cells = LayerCoverage.Compile([region], cfg, out var errors);
                    if (errors.Count > 0 || cells.Count == 0)
                    {
                        notices.Add($"[hosts] {body.Race}: {word}'s region '{region}' compiles to nothing ({string.Join("; ", errors)}); the word lands nowhere through it");
                        continue;
                    }
                    if (!sites.TryGetValue(word, out var list)) sites[word] = list = [];
                    foreach (var c in LayerGeometry.OnPart(geo, cells))
                        if (geo.Parts.ContainsKey(c.Part))
                            list.Add((c, LayerGeometry.IsLeft(c.Part) ? "L" : c.Part.EndsWith(".R", StringComparison.Ordinal) ? "R" : ""));
                }
            return new PeopleField(field, geo, canon, Layout(cfg, geo), sites, notices);
        }

        /// <summary>
        /// An attachment by host word on this people body (VAS 2.4 item 3), one landing per site: a region word's every
        /// cell (u along the cell's s or height span, v round its theta or longitude arc), else the body field's role
        /// sites (BodyField.Land's u and v); none and one "no host" notice when the body has neither.
        /// </summary>
        public IReadOnlyList<HostLanding> Land(string word, double u, double v, double depth, List<string> notices)
        {
            ArgumentNullException.ThrowIfNull(word);
            ArgumentNullException.ThrowIfNull(notices);
            if (!_regionSites.TryGetValue(word, out var sites)) return Body.Land(word, u, v, depth, notices);
            u = Math.Clamp(u, 0, 1);
            v = Math.Clamp(v, 0, 1);
            var list = new List<HostLanding>();
            foreach (var (c, side) in sites)
            {
                var shape = Body.ShapeOf(c.Part);
                var th0 = double.IsFinite(c.Th0) ? c.Th0 : 0;
                var th1 = double.IsFinite(c.Th1) ? c.Th1 : 360;
                var theta = th0 + (th1 - th0) * v;
                if (Geo.Parts[c.Part] is BlobDef blob)
                {
                    // A blob cell's span is a height over the centre; an open end ("apex", "bottom", or a whole-blob
                    // companion) reaches the blob's own top or bottom, held a hair inside so the latitude search has a
                    // surface point at that height.
                    var top = 0.999 * blob.Radii.Y;
                    var y0 = Math.Clamp(double.IsFinite(c.S0) ? c.S0 : -top, -top, top);
                    var y1 = Math.Clamp(double.IsFinite(c.S1) ? c.S1 : top, -top, top);
                    var (bp, _) = LayerGeometry.BlobPoint(Geo, c.Part, theta, y0 + (y1 - y0) * u, 0);
                    list.Add(BodyField.Project(word, c.Part, side, shape, blob.Center, bp - blob.Center, depth));
                    continue;
                }
                var s = c.S0 + (c.S1 - c.S0) * u;
                var sb = LayerGeometry.BodyS(Canon, c.Part, s);
                list.Add(BodyField.Project(word, c.Part, side, shape, Geo.Centre(c.Part, sb), LayerGeometry.Dir(Geo, c.Part, sb, theta), depth));
            }
            return list;
        }

        /// <summary>
        /// THE DERIVED HOST WORD <c>encloses</c> (request AR3-1; T56's own reading, WornnessTests.Unworn): the groups of the
        /// parts a coverage ENCLOSES, in coverage order. A part is enclosed when it is a loft the coverage holds no blob
        /// cell of, the coverage holds more than 180 degrees round some station of it (21 stations, 5-degree steps, T56's
        /// sampling), and the coverage is a TUBE there, not a CAP: it holds no blob that rides the part's own bone (the
        /// deltoid ball a shoulder cop or the shoulder lames sit over; T56 counts those caps as enclosing, and their own
        /// kind rows already show how they are worn, request AR3-1). Its group is <c>limb</c> for an arm or a leg role
        /// (BodyField.LimbGroup), <c>torso</c> for the spine, else its role word. So a rerebrace, a bracer, a cuisse or a
        /// greave encloses a limb and the cuirass the torso, and a detail row hosted by <c>{ "encloses": "limb" }</c>
        /// reaches every closed limb tube, a shipped archetype or a new one, never the cuirass or a cap. Pure.
        /// </summary>
        public IReadOnlyList<string> Encloses(IReadOnlyList<CoverCell> cover)
            => EnclosedGroups(cover);

        /// <summary>
        /// <see cref="Encloses(IReadOnlyList{CoverCell})"/> for a placed asset: an asset HUNG from another (its row names a
        /// <c>hanger</c>: the shoulder lames under the cop, the fauld under the cuirass's hem, a lame stack of a hand or a
        /// foot) is a stack of separate lames worn through that hanger, so no single plate of it closes round the body and
        /// it encloses nothing as a whole, though its coverage may hold as much of the limb as a rerebrace's (its kind rows
        /// show how it is worn, request AR3-1). Every other asset is read by its coverage.
        /// </summary>
        public IReadOnlyList<string> Encloses(LayerInstance asset)
        {
            ArgumentNullException.ThrowIfNull(asset);
            return asset.Params["hanger"] is not null ? [] : EnclosedGroups(asset.Cover);
        }

        private List<string> EnclosedGroups(IReadOnlyList<CoverCell> cover)
        {
            ArgumentNullException.ThrowIfNull(cover);
            var groups = new List<string>();
            foreach (var p in cover.Select(c => c.Part).Distinct(StringComparer.Ordinal))
            {
                if (cover.Any(c => c.Part == p && c.Blob) || Geo.Parts.GetValueOrDefault(p) is not LoftDef { Bone: { } bone }) continue;
                // A CAP, not a tube: a coverage that also holds a blob riding this part's own bone (the deltoid ball under
                // a shoulder cop or the shoulder lames) is seated over the joint, and its kind rows show how it is worn.
                if (cover.Any(c => Geo.Parts.GetValueOrDefault(c.Part) is BlobDef { Rides: { } j }
                                   && BodyRules.TryParseJoint(j, out var jb, out _) && jb == bone)) continue;
                if (!Enumerable.Range(0, 21).Any(k => ArcHeld(cover, p, k / 20.0) > 180)) continue;
                if (Body.RoleOf(p) is not { } role) continue;
                var g = BodyField.RoleIs(role, BodyField.LimbGroup) ? BodyField.LimbGroup
                      : role == BodyField.RoleWord(BoneRole.Spine) ? TorsoGroup : role;
                if (!groups.Contains(g)) groups.Add(g);
            }
            return groups;
        }

        /// <summary>Degrees of theta a coverage holds round one station of a part (T56's 72 samples of 5 degrees).</summary>
        private static double ArcHeld(IReadOnlyList<CoverCell> cover, string part, double s)
            => Enumerable.Range(0, 72).Count(k => LayerCoverage.Contains(cover, part, Math.Min(s, 1 - 1e-6), k * 5.0)) * 5.0;
    }

    // ---- the side tables: what Placed needs that the Field cannot carry ------------------------------------------------

    private sealed record SideTables(IReadOnlyList<DetailBuilder.RideSpan> Rides, IReadOnlyList<DetailBuilder.PartChart> Charts);

    private static readonly ConditionalWeakTable<DetailBuilder.Field, SideTables> Sides = new();

    /// <summary>The joints a derived field's details ride, per part (F2b's RideSpan), measured by <see cref="Derive"/>.</summary>
    internal static IReadOnlyList<DetailBuilder.RideSpan> RidesOf(DetailBuilder.Field field)
        => Sides.TryGetValue(field, out var s) ? s.Rides : [];

    /// <summary>The chart scale of a derived field's parts (F2b's PartChart), measured by <see cref="Derive"/>.</summary>
    internal static IReadOnlyList<DetailBuilder.PartChart> ChartsOf(DetailBuilder.Field field)
        => Sides.TryGetValue(field, out var s) ? s.Charts : [];

    // ---- the keep-out targets ----------------------------------------------------------------------------------------

    /// <summary>
    /// The cells a keep-out target compiles to in the COVERAGE grammar (a region word, a <c>group:</c> of regions, a
    /// <c>part:</c> span), with the compiler's errors in <paramref name="errors"/> (K1: before, a failed compile returned
    /// no cell and dropped its errors, so a keep-out that compiled to nothing was silent, request AR4h-2). A <c>piece:</c>
    /// target is no coverage (the assembler's feature keep-out): no cell and no error.
    /// </summary>
    private static IReadOnlyList<CoverCell> TargetCells(string of, GearLayersConfig cfg, out IReadOnlyList<string> errors)
    {
        errors = [];
        var word = of.StartsWith("part:", StringComparison.Ordinal) ? of
                 : of.StartsWith("group:", StringComparison.Ordinal) ? of["group:".Length..]
                 : of.StartsWith("piece:", StringComparison.Ordinal) ? null
                 : of;
        if (word is null) return [];
        var cells = LayerCoverage.Compile([word], cfg, out errors);
        return errors.Count > 0 ? [] : cells;
    }

    /// <summary>
    /// THE CANONICAL CELLS A KEEP-OUT TARGET NAMES ON ONE BODY (K1, request AR4h-2). A coverage selector compiles as
    /// coverage does (<see cref="TargetCells"/>). Otherwise the target may name a RACE FEATURE (GearLayersLint.FeatureParts:
    /// a <c>group:</c> of the people's own kit pieces, the Versyn crest and trailers; a <c>part:</c> glob over the parts
    /// its block adds, the talons and spurs), and each part of it resolves THROUGH THE KIT'S ATTACHMENT to the coverage
    /// cells it rides: the joint the part rides (its <c>rides</c>) names the regions of gear-layers.json that ride the same
    /// joint, their hosts (and companions) are the surfaces it may sit on, and the part's ROOT (a loft's first control
    /// point, a blob's centre; a left part mirrored) is read on the nearest of those surfaces as a cell its root radius
    /// spans round that reading (canonical s and body theta on a loft, height over the centre and longitude on a blob, as
    /// <c>FormSurface</c> reads a point). So a crest spine riding <c>head.0</c> keeps detail off the strip of the head it
    /// grows from, never off the whole head, and a talon riding <c>arm.R.2</c> off the hand where it roots.
    /// <para>WHY the attachment, not the nearest skin alone: the joint is the kit's own statement of what a feature moves
    /// with, so a crest spine that hangs past the neck still belongs to the head it rides, and a feature can never be
    /// resolved onto a part of another limb that happens to pass near it in the bind pose.</para>
    /// Empty, with <paramref name="why"/> set, when nothing resolves (the caller's notice); <paramref name="why"/> stays
    /// null for a <c>piece:</c> target, which is not a failure. Pure; equal inputs give equal cells in feature order.
    /// </summary>
    internal static IReadOnlyList<CoverCell> KeepOutCells(string of, GearLayersConfig cfg, PeopleKit kit, string race,
                                                          PieceBuilder.BaseGeometry geo, CanonMap canon, out string? why)
    {
        why = null;
        var compiled = TargetCells(of, cfg, out var errors);
        if (compiled.Count > 0 || of.StartsWith("piece:", StringComparison.Ordinal)) return compiled;
        // A feature's cells depend on the target and the body only, never on the asset, so they are resolved once per
        // (config, kit, target, body) and shared by every asset of every look on that body (the stations are many).
        var byKit = FeatureCellCache.GetValue(cfg, _ => new());
        var cache = byKit.GetValue(kit, _ => new());
        var (cached, cachedWhy) = cache.GetOrAdd((of, race, geo.Build, geo.Head), _ =>
        {
            var c = FeatureCells(of, cfg, kit, race, geo, canon, out var w);
            return (c, w is null ? null : $"{string.Join("; ", errors)}; {w}");
        });
        why = cachedWhy;
        return cached;
    }

    private static readonly ConditionalWeakTable<GearLayersConfig, ConditionalWeakTable<PeopleKit,
        System.Collections.Concurrent.ConcurrentDictionary<(string Of, string Race, string Build, string Head), (IReadOnlyList<CoverCell> Cells, string? Why)>>> FeatureCellCache = new();

    /// <summary>The feature half of <see cref="KeepOutCells"/>, uncached.</summary>
    private static IReadOnlyList<CoverCell> FeatureCells(string of, GearLayersConfig cfg, PeopleKit kit, string race,
                                                         PieceBuilder.BaseGeometry geo, CanonMap canon, out string? why)
    {
        why = null;
        var features = GearLayersLint.FeatureParts(of, race, kit.Catalog, out var vocabulary);
        if (features.Count == 0)
        {
            why = $"it is {vocabulary}";
            return [];
        }
        var cells = new List<CoverCell>();
        var lost = new List<string>();
        foreach (var f in features)
        {
            // The surfaces the part may sit on: every host (and companion) of a region that rides the part's joint and
            // that this composed body has, in id order so equal bodies pick equal hosts.
            // D0-2 (review2 N-S2-17 (3)): a part whose own joint no region rides (a Solteria wing part rides a WING joint)
            // is read on the regions of the first joint up its PARENT chain that one rides (wing.R.1 -> wing.R.0 ->
            // spine.2, where back.upper and the chest ride), so a wing keeps armour off the back it grows from. The far
            // stations stay out by the stack-cap reach below; a part whose own joint is ridden reads exactly as before.
            // The walk is Core's (GearLayersLint.RiddenJoint, request D0-4), the same call the load lint makes, so a
            // keep-out the lint passes is one the cells honour.
            var joint = GearLayersLint.RiddenJoint(cfg, kit.Catalog, race, f.Rides);
            var hosts = cfg.Regions.Values.Where(r => joint is not null && string.Equals(r.Rides, joint, StringComparison.Ordinal))
                           .SelectMany(r => r.With.Select(w => w.Host).Prepend(r.Host))
                           .Where(geo.Parts.ContainsKey).Distinct(StringComparer.Ordinal).OrderBy(h => h, StringComparer.Ordinal).ToList();
            // Row FX-3 (request FX-3-2, NOTES N-S2-59): a people's own part JOINED to a general part is read on that part by
            // the drawn surface (ConformalBase.JoinHostOf: the toes on the foot), so its keep-out cells are read there too.
            // Read on whichever ridden host lay nearest, the toes' cells fell on the leg past its end while their vertices
            // read on the foot, and the trim cut nothing the boot drew: the Nerrus and Solteria toes, which their fits keep
            // out ("every boot opens where the toes emerge"), came out sheathed.
            if (ConformalBase.JoinHostOf(kit, geo, f.Part) is { } joined && hosts.Contains(joined)) hosts = [joined];
            // The stations the worn stack can meet: the root always (a feature grows from the skin), and every other
            // station whose surface comes within the deepest stack cap of the bare body (layering.stackCap: no worn
            // surface stands further off it), so a crest ridge that runs over the head keeps detail off its whole run
            // while a spine's tip, far above every layer, adds nothing.
            var stations = StationsOf(f, geo);
            if (hosts.Count == 0 || stations.Count == 0)
            {
                lost.Add($"{f.Part} ({(hosts.Count == 0 ? $"no region rides '{f.Rides}'" : "no root")})");
                continue;
            }
            var reach = Math.Max(cfg.Layering.StackCap.Torso, cfg.Layering.StackCap.UpperArm);
            for (var i = 0; i < stations.Count; i++)
            {
                var (pt, rad) = stations[i];
                var best = hosts.Select(h => ReadOn(geo, canon, h, pt)).OrderBy(x => Math.Abs(x.DSurf)).First();
                if (i > 0 && best.DSurf - rad > reach) continue;
                cells.Add(best.Blob
                    ? new CoverCell(best.Part, best.S - rad, best.S + rad, best.Theta - best.HalfDeg(rad), best.Theta + best.HalfDeg(rad), true)
                    : new CoverCell(best.Part, best.S - rad / best.Length, best.S + rad / best.Length,
                                    best.Theta - best.HalfDeg(rad), best.Theta + best.HalfDeg(rad), false));
            }
        }
        if (cells.Count == 0) why = $"its {features.Count} part(s) of race '{race}' place on no surface: {string.Join(", ", lost.Take(4))}";
        return cells;
    }

    /// <summary>
    /// A feature part's STATIONS on the composed body (plan units): its root first (a loft's first control point, a blob's
    /// centre), then points along its length at most <see cref="StationStep"/> apart, each with the part's radius there.
    /// An added base part is read from the body itself (its spline and profile, a blob's centre and largest radius); a kit
    /// piece's part from its row as authored (its control polyline and profile keys, or its centre and largest radius),
    /// mirrored for a left piece by the kit's mirror (z negated). Empty for a part placed by a seat or a bone, or a part
    /// the composed body does not hold.
    /// </summary>
    private static List<(Vector3 P, double R)> StationsOf(GearLayersLint.KeepOutFeature f, PieceBuilder.BaseGeometry geo)
    {
        var list = new List<(Vector3 P, double R)>();
        if (f.Authored is null)
        {
            switch (geo.Parts.GetValueOrDefault(f.Part))
            {
                case LoftDef l:
                {
                    var spline = geo.LoftSpline(l);
                    var n = Math.Max(1, (int)Math.Ceiling(spline.Length / StationStep));
                    for (var k = 0; k <= n; k++)
                    {
                        var (a, b) = geo.ProfileAt(l, k / (double)n);
                        list.Add((spline.PointAt((float)(k / (double)n)), (a + b) / 2.0));
                    }
                    break;
                }
                case BlobDef b:
                    list.Add((b.Center, Math.Max(b.Radii.X, Math.Max(b.Radii.Y, b.Radii.Z))));
                    break;
                case MembraneDef m:
                    // D0-2: a film between its spars has no section, so its stations walk each spar from its root at
                    // most StationStep apart with the film's half thickness; the first spar's root is the part's root
                    // (the Solteria root vane's spars run from the wing root in to the spine at the shoulder blades,
                    // and only the stations within the stack cap of the back resolve, as for a loft).
                    foreach (var spar in m.Spars.Where(sp => sp.Length > 0))
                    {
                        if (list.Count == 0) list.Add((spar[0], m.Thickness / 2.0));
                        for (var i = 1; i < spar.Length; i++)
                        {
                            var n = Math.Max(1, (int)Math.Ceiling((spar[i] - spar[i - 1]).Length() / StationStep));
                            for (var k = 1; k <= n; k++) list.Add((spar[i - 1] + (spar[i] - spar[i - 1]) * (k / (float)n), m.Thickness / 2.0));
                        }
                    }
                    break;
            }
            return list;
        }
        static Vector3? V(JsonNode? n) => n is JsonArray a && a.Count == 3 && a.All(x => x is JsonValue)
            ? new Vector3(a[0]!.GetValue<float>(), a[1]!.GetValue<float>(), a[2]!.GetValue<float>()) : null;
        var o = f.Authored;
        var mirror = f.Side == "L";
        Vector3 M(Vector3 v) => mirror ? new Vector3(v.X, v.Y, -v.Z) : v;
        if (o["ctrl"] is JsonArray ctrl && ctrl.Select(V).ToList() is var pts && pts.Count > 0 && pts.All(x => x is not null))
        {
            // The profile keys [s, a, b] read linearly over the polyline's arc fraction (a station needs the radius only
            // to size its cell; the mesher's monotone curve differs from it by far less than a pad).
            var keys = o["prof"] is JsonArray pr
                ? pr.OfType<JsonArray>().Where(k => k.Count >= 3).Select(k => (S: k[0]!.GetValue<double>(), R: (k[1]!.GetValue<double>() + k[2]!.GetValue<double>()) / 2)).OrderBy(k => k.S).ToList()
                : [];
            double RadiusAt(double s)
            {
                if (keys.Count == 0) return 0.01;
                if (s <= keys[0].S) return keys[0].R;
                for (var i = 1; i < keys.Count; i++)
                    if (s <= keys[i].S) return keys[i - 1].R + (keys[i].R - keys[i - 1].R) * (s - keys[i - 1].S) / Math.Max(1e-9, keys[i].S - keys[i - 1].S);
                return keys[^1].R;
            }
            var p = pts.Select(x => M(x!.Value)).ToList();
            var total = 0.0;
            for (var i = 1; i < p.Count; i++) total += (p[i] - p[i - 1]).Length();
            list.Add((p[0], RadiusAt(0)));
            var run = 0.0;
            for (var i = 1; i < p.Count; i++)
            {
                var seg = (p[i] - p[i - 1]).Length();
                var n = Math.Max(1, (int)Math.Ceiling(seg / StationStep));
                for (var k = 1; k <= n; k++)
                {
                    var t = k / (double)n;
                    list.Add((p[i - 1] + (p[i] - p[i - 1]) * (float)t, RadiusAt(total < 1e-9 ? 0 : (run + seg * t) / total)));
                }
                run += seg;
            }
        }
        else if (V(o["center"]) is { } c)
            list.Add((M(c), o["radii"] is JsonArray rr && rr.Count == 3 ? rr.Max(x => x!.GetValue<double>()) : 0.01));
        return list;
    }

    /// <summary>The longest step between two stations of a feature part (plan units): the smallest keep-out pad the printed
    /// fits write (0.004, the talons'). Each station's cell is grown by its pad on both sides, so the cells of neighbouring
    /// stations always overlap and a feature's footprint is one strip, never a row of islands with detail seated between
    /// them.</summary>
    private const double StationStep = 0.004;

    /// <summary>One point read on one base part, as <c>FormSurface</c> reads a point: on a loft its canonical s (the body s
    /// of the nearest spline point carried back through the canonical map), the body theta of the point round the axis,
    /// the spline's length and the section's mean radius; on a blob its height over the centre, its longitude and its
    /// horizontal radius. <see cref="DSurf"/> is the point's signed distance from the part's bare surface, which picks the
    /// surface it sits on.</summary>
    private readonly record struct Reading(string Part, bool Blob, double S, double Theta, double Length, double Radius, double DSurf)
    {
        /// <summary>The half arc, in degrees, a root radius spans round this reading.</summary>
        public double HalfDeg(double r) => r / Math.Max(1e-3, Radius) * 180 / Math.PI;
    }

    private static Reading ReadOn(PieceBuilder.BaseGeometry geo, CanonMap canon, string part, Vector3 p)
    {
        if (geo.Parts[part] is BlobDef b)
        {
            var v = p - b.Center;
            var phi = LayerBuilder.Wrap(Math.Atan2(LayerGeometry.IsLeft(part) ? -v.Z : v.Z, v.X) * 180 / Math.PI);
            var dir = v.LengthSquared() < 1e-12f ? new Vector3(0, 1, 0) : v.Normalized();
            var surf = (geo.Surface(part, 0, dir, 0) - b.Center).Length();
            var horiz = Math.Max(1e-3, Math.Sqrt(v.X * v.X + v.Z * v.Z) * surf / Math.Max(1e-6, v.Length()));
            return new Reading(part, true, v.Y, phi, 1, horiz, v.Length() - surf);
        }
        var l = (LoftDef)geo.Parts[part];
        var spline = geo.LoftSpline(l);
        // The nearest spline station: 256 stations (a 1/256 step of an arm is under 0.002 plan, finer than any pad),
        // the first of equal distances kept, so the reading is deterministic.
        double bestD = double.MaxValue, sb = 0;
        for (var k = 0; k <= 256; k++)
        {
            var s = k / 256.0;
            var d = (p - spline.PointAt((float)s)).Length();
            if (d < bestD) (bestD, sb) = (d, s);
        }
        var c = spline.PointAt((float)sb);
        var (a, bb) = geo.ProfileAt(l, sb);
        var r = (a + bb) / 2.0;
        var dirL = bestD < 1e-9 ? LayerGeometry.Dir(geo, part, sb, 0) : (p - c).Normalized();
        var f0 = LayerGeometry.Dir(geo, part, sb, 0);
        var f90 = LayerGeometry.Dir(geo, part, sb, 90);
        var theta = LayerBuilder.Wrap(Math.Atan2(dirL.Dot(f90), dirL.Dot(f0)) * 180 / Math.PI);
        return new Reading(part, false, CanonS(canon, part, sb), theta, Math.Max(1e-6, spline.Length), r, bestD - r);
    }

    /// <summary>A body s back to canonical s (the canonical map is monotone: bisection, as <c>FormSurface</c> inverts it).</summary>
    private static double CanonS(CanonMap canon, string part, double sBody)
    {
        if (canon.IsIdentity) return sBody;
        double lo = 0, hi = 1;
        for (var i = 0; i < 40; i++)
        {
            var m = (lo + hi) / 2;
            if (LayerGeometry.BodyS(canon, part, m) < sBody) lo = m; else hi = m;
        }
        return (lo + hi) / 2;
    }

    private static (double S, double Th) PadOf(PieceBuilder.BaseGeometry geo, CoverCell c, double pad)
    {
        if (c.Blob || !geo.Parts.TryGetValue(c.Part, out var def) || def is not LoftDef l) return (pad, 15);
        var spline = geo.LoftSpline(l);
        var len = Math.Max(1e-6, spline.Length);
        var (a, b) = geo.ProfileAt(l, 0.5);
        var r = Math.Max(1e-3, (a + b) / 2);
        return (pad / len, pad / r * 180 / Math.PI);
    }

    private static DetailBuilder.KeepOut Keep(string reason, CoverCell c, double padS, double padTh)
        => new(reason, c.Part, (float)(c.S0 - padS), (float)(c.S1 + padS),
               (float)(c.Th1 - c.Th0 >= 360 - 1e-9 ? 0 : c.Th0 - padTh), (float)(c.Th1 - c.Th0 >= 360 - 1e-9 ? 360 : c.Th1 + padTh));

    /// <summary>
    /// THE MERGE GRID (A1, the owner's call of 2026-11-28 on request D0-5; one named control): a rule's padded cells are
    /// snapped OUTWARD to a grid of this many of that rule's pads on that part before they are merged (0 would merge them
    /// exactly, with no snap). WHY ONE PAD: merged exactly, a crown's or a crest's stations stay hundreds of rectangles a
    /// fraction of a pad apart, and the builder cuts every INK record round each one (DetailBuilder.ClipInk), so the Nerrus
    /// and Versyn heavy greathelms kept 360 and 384 records against the 252-record table (S2.D0 t16). Snapped to one pad,
    /// neighbouring stations share their edges and join whole. The cost is bounded: a feature keeps detail off at most one
    /// more pad round it, never less (RaceKeepOutsTests prints the added area per rule). It is one rule for every people
    /// and every future feature, and it is reversible here; option B (ClipInk dropping the slivers it cuts) stays open in
    /// MOD-F.
    /// </summary>
    internal const double MergeStep = 1.0;

    /// <summary>One rectangle of <see cref="MergeKeepOuts"/>, in double precision until it is handed out.</summary>
    private readonly record struct MergeRect(double S0, double S1, double T0, double T1)
    {
        public bool Holds(MergeRect o) => S0 <= o.S0 && o.S1 <= S1 && T0 <= o.T0 && o.T1 <= T1;

        /// <summary>The union of the two when it is itself a rectangle (equal s bounds and theta spans that overlap or
        /// abut, or the same across), or one holds the other; null otherwise.</summary>
        public MergeRect? Join(MergeRect o)
        {
            if (Holds(o)) return this;
            if (o.Holds(this)) return o;
            if (S0 == o.S0 && S1 == o.S1 && o.T0 <= T1 && T0 <= o.T1) return this with { T0 = Math.Min(T0, o.T0), T1 = Math.Max(T1, o.T1) };
            if (T0 == o.T0 && T1 == o.T1 && o.S0 <= S1 && S0 <= o.S1) return this with { S0 = Math.Min(S0, o.S0), S1 = Math.Max(S1, o.S1) };
            return null;
        }

        public static int Order(MergeRect a, MergeRect b)
        {
            var c = a.S0.CompareTo(b.S0);
            if (c == 0) c = a.T0.CompareTo(b.T0);
            if (c == 0) c = a.S1.CompareTo(b.S1);
            return c != 0 ? c : a.T1.CompareTo(b.T1);
        }
    }

    /// <summary>
    /// ONE RULE'S PADDED CELLS ON ONE PART AS A FEW WHOLE RECTANGLES (D0-3, review2 N-S2-17 (2); the joining rule is D0c's).
    /// Each cell is first grown OUTWARD to the grid of <paramref name="stepS"/> in s and <paramref name="stepTh"/> degrees
    /// in theta (a step of 0 keeps its edges). Then two rectangles join when their union is itself a rectangle (equal s
    /// bounds and theta spans that overlap or abut, or equal theta bounds and s spans that overlap or abut), and a
    /// rectangle another holds whole is dropped, until nothing joins. So every rectangle handed out is a union of whole
    /// snapped cells: the union is the snapped cells' union, never less, and NO RECTANGLE IS THINNER THAN THE THINNEST CELL
    /// IT JOINS. Rectangles may overlap; the builder reads their union (KeepOutHit, ClipInk).
    /// WHY THAT RULE (D0c's profile): D0's first form cut the union into bands between every two consecutive s edges, so
    /// two cells a hair apart left a band a hair tall (0.00029 in s on the Solteria toe trim, whose cells are 0.0244). The
    /// builder re-samples a line at a quarter of the thinnest keep-out the line can meet (DetailBuilder.KeepOutStep), so
    /// every strap and seam near a toe was walked eighty times finer: the Solteria heavy boot took 49.6 s against 5.4 s,
    /// the Versyn heavy build 9.3 times as long, and every detail on those lines moved with the finer walk. A keep-out the
    /// builder is handed must mean what a cell means, a reserve at least as large as the feature's own step.
    /// A cell's theta is first moved by whole turns to start in [0, 360) (the builder reads a keep-out modulo one turn:
    /// KeepOutHit, ClipInk's whole-turn shifts), so a cell written across theta 0 joins its neighbours; a float bound the
    /// cast would narrow is pushed one float outward, so the float rectangle still holds its cells. Never more rectangles
    /// than cells. WHY IN THE RESOLVER, NOT THE BUILDER: the cut is the builder's, and a keep-out it is handed is a
    /// rectangle it must honour; only here is it known that a thousand rectangles are one feature's strip. Deterministic:
    /// the joins run over a sorted list, so equal inputs give equal lists.
    /// </summary>
    internal static List<DetailBuilder.KeepOut> MergeKeepOuts(IReadOnlyList<DetailBuilder.KeepOut> cells, double stepS, double stepTh)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count <= 1) return cells.ToList();
        var (reason, part) = (cells[0].Reason, cells[0].Part);
        static double Down(double x, double q) => q > 0 ? Math.Min(x, Math.Floor(x / q) * q) : x;
        static double Up(double x, double q) => q > 0 ? Math.Max(x, Math.Ceiling(x / q) * q) : x;
        var rects = new List<MergeRect>(cells.Count);
        foreach (var c in cells)
        {
            if (c.Reason != reason || c.Part != part)
                throw new ArgumentException($"one merge takes one rule's cells on one part ('{reason}' on {part}), not '{c.Reason}' on {c.Part}", nameof(cells));
            double t0 = c.Theta0, t1 = c.Theta1;
            if (t1 - t0 >= 360) (t0, t1) = (0, 360);
            else
            {
                var turns = Math.Floor(t0 / 360);
                (t0, t1) = (t0 - turns * 360, t1 - turns * 360);
            }
            rects.Add(new MergeRect(Down(c.S0, stepS), Up(c.S1, stepS), Down(t0, stepTh), Up(t1, stepTh)));
        }
        // To a fixed point: a pass sorts, then joins every pair it can; a rectangle that grew is tested again against every
        // later one at once, and against the earlier ones by the next pass.
        for (var joined = true; joined;)
        {
            joined = false;
            rects.Sort(MergeRect.Order);
            for (var i = 0; i < rects.Count; i++)
                for (var j = i + 1; j < rects.Count; j++)
                {
                    if (rects[i].Join(rects[j]) is not { } u) continue;
                    rects[i] = u;
                    rects.RemoveAt(j);
                    j = i;
                    joined = true;
                }
        }
        // A bound narrowed by the float cast is pushed one float outward, so the float rectangle still holds the cell.
        static float Lo(double x) => (float)x > x ? MathF.BitDecrement((float)x) : (float)x;
        static float Hi(double x) => (float)x < x ? MathF.BitIncrement((float)x) : (float)x;
        return rects.Select(r => new DetailBuilder.KeepOut(reason, part, Lo(r.S0), Hi(r.S1), Lo(r.T0), Hi(r.T1))).ToList();
    }

    // =================================================================================================================
    // The derivation
    // =================================================================================================================

    private sealed class Deriver
    {
        private readonly LayerInstance _a;
        private readonly PeopleKit _kit;
        private readonly LayerBody _body;
        private readonly GearLayersConfig _cfg;
        private readonly RaceLayerFit? _fit;
        private readonly PieceBuilder.BaseGeometry _geo;
        private readonly CanonMap _canon;
        private readonly FormShape _shape;
        private readonly double _unit;
        private readonly List<(string Part, string Class, List<DetailBuilder.AnchorSample> Samples, bool Closed, string? Fixed)> _edges = [];
        private readonly List<DetailBuilder.FieldAnchor> _other = [];

        public readonly List<string> Notices = [];
        public readonly List<DetailBuilder.RideSpan> Rides = [];
        public readonly List<DetailBuilder.PartChart> Charts = [];
        public List<DetailBuilder.FieldAnchor> Anchors = [];

        public Deriver(LayerInstance a, LayerForms forms, LayerBody body, PeopleKit kit, GearLayersConfig cfg, RaceLayerFit? fit)
        {
            _a = a;
            _kit = kit;
            _body = body;
            _cfg = cfg;
            _fit = fit;
            _geo = LayerGeometry.Base(kit, body.Race, body.Build, body.Head);
            _canon = LayerGeometry.Canon(kit, body.Race, body.Build, body.Head);
            _shape = FormShape.Of(forms, _geo, _canon);
            _unit = _geo.Recipe.Unit;
        }

        public void Run()
        {
            switch (_a.Kind)
            {
                case "lames":
                    LameStack();
                    break;
                case "hang":
                    Panels();
                    break;
                case "strap":
                case "drape":
                    StrapPath();
                    break;
                default:
                    Coverage();
                    break;
            }
            Points();
            Rings();
            NameEdges();
            Anchors = Unique(_other).Concat(Anchors).OrderBy(x => (int)x.Kind).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
            RidesAndCharts();
        }

        /// <summary>
        /// Names unique per asset (RA fix 1's stated renaming, for every kind): an anchor name more than one part of the
        /// asset publishes (the arming coat's torso, arms and neck each have a closure seam and a face) is numbered
        /// <c>&lt;name&gt;.&lt;i&gt;</c> in publishing order (the part order), so the selector that names the bare word
        /// (<c>seam.closure</c>, <c>face.outer</c>) still binds every one of them (an index token may follow it).
        /// </summary>
        private static List<DetailBuilder.FieldAnchor> Unique(List<DetailBuilder.FieldAnchor> anchors)
        {
            var list = new List<DetailBuilder.FieldAnchor>();
            foreach (var g in anchors.GroupBy(a => (a.Kind, a.Name)))
            {
                var items = g.ToList();
                if (items.Count == 1) list.Add(items[0]);
                else for (var i = 0; i < items.Count; i++) list.Add(items[i] with { Name = $"{items[i].Name}.{i}" });
            }
            return list;
        }

        // ---- shells, patches, cops, bands and head shells: the coverage's boundary ---------------------------------------

        private void Coverage()
        {
            var cells = _a.Kind == "band" ? _shape.ShellCells() : LayerBuilder.PointCopCells(_a, _cfg) ?? _a.Cover.ToList();
            var parts = cells.Select(c => c.Part).Distinct(StringComparer.Ordinal).ToList();
            foreach (var part in parts)
            {
                if (!_geo.Parts.TryGetValue(part, out var def)) continue;
                // A shellWith companion is part of its host's shell (LayerBuilder's rule): it publishes nothing of its own.
                if (LayerGeometry.CompanionOf(_kit, _body.Race, part) is { } host && parts.Contains(host, StringComparer.Ordinal)) continue;
                var on = LayerGeometry.OnPart(_geo, cells.Where(c => c.Part == part));
                var blob = def is BlobDef;
                var (lo, hi) = blob ? (-((BlobDef)def).Radii.Y - 0.1, ((BlobDef)def).Radii.Y + 0.1)
                                    : (Math.Max(0, on.Where(c => double.IsFinite(c.S0)).Select(c => c.S0).DefaultIfEmpty(0).Min()),
                                       Math.Min(1, on.Where(c => double.IsFinite(c.S1)).Select(c => c.S1).DefaultIfEmpty(1).Max()));
                List<CoverCell>? trimmedAway = null;
                if (blob) on = on.Select(c => c with { S0 = Math.Max(lo, c.S0), S1 = Math.Min(hi, c.S1) }).ToList();
                else
                {
                    // The same keep-out trim the builder cut with (LayerKeepOuts, one home), so a trimmed opening's rim is
                    // an edge where the fans cut it. FX-7 (audit S1-009/S1-023): kept alongside the trim, never recomputed
                    // from a keep-out's target and mode (trim, ring, slit, stop each shape the removal differently; this
                    // asks none of them, it only diffs before against after), so BoundaryEdges below can tell a keep-out's
                    // own rim from the part's natural span edge atom-for-atom, with no way to disagree with what Trim cut.
                    trimmedAway = on;
                    on = LayerKeepOuts.Trim(_a, part, on, _fit, _cfg, _geo, _canon, Notices, _kit, _body.Race);
                }
                var cuts = blob ? CutCells(part) : [];
                BoundaryEdges(part, on, lo, hi, blob, cuts, trimmedAway);
                Face(part, on, lo, hi, blob);
                if (!blob) Seams(part, on);
            }
        }

        /// <summary>The openings a head shell's <c>cut</c> names, as cells on its blob (their boundary is an <c>opening</c>).</summary>
        private List<CoverCell> CutCells(string part)
        {
            var list = new List<CoverCell>();
            if (_a.Params["cut"] is not JsonArray cut) return list;
            foreach (var n in cut)
                if (n is JsonValue v && v.TryGetValue<string>(out var w) && _cfg.Regions.TryGetValue(w, out var r) && r.Blob && r.Host == part)
                {
                    var arc = r.Arc ?? (0, 360);
                    list.Add(new CoverCell(part, r.Lo.Landmark is null ? r.Lo.Value : double.NegativeInfinity,
                                           r.Hi.Landmark is null ? r.Hi.Value : double.PositiveInfinity, arc.A0, arc.A1, true));
                }
            return list;
        }

        /// <summary>
        /// The boundary of one part's coverage as chained edges (see the file header): atoms at every cell end, unit
        /// segments between a covered atom and an open one, chained through straight and reflex vertices and split at convex
        /// and diagonal ones, sampled every <see cref="EdgeStepS"/> of s and <see cref="EdgeStepDeg"/> of theta.
        ///
        /// FX-7 (audit S1-009/S1-023): <paramref name="before"/>, the part's cells BEFORE the keep-out trim (non-blob
        /// only; Coverage keeps it beside the call), tells an atom the trim removed from one the part's own span simply
        /// ends at: covered in <paramref name="before"/> but not in <paramref name="cells"/> is a keep-out's own rim, and
        /// is flagged exactly as a head shell's named <paramref name="cuts"/> already are, so <see cref="Flags"/> and
        /// then <c>DetailBuilder.ClassifyEdge</c> read it as <c>opening</c> (a cut) whatever direction it happens to face.
        /// <paramref name="before"/> never changes <paramref name="cells"/>' own boundary or <c>cov</c> below (an atom the
        /// trim removed is already absent from <paramref name="cells"/>, so <c>Contains(cells, ...)</c> alone already
        /// reads it as open): the flag adds no geometry, it only names what carved the hole.
        /// </summary>
        private void BoundaryEdges(string part, List<CoverCell> cells, double lo, double hi, bool blob, List<CoverCell> cuts,
                                    List<CoverCell>? before = null)
        {
            var sb = new SortedSet<double> { LayerBuilder.R9(lo), LayerBuilder.R9(hi) };
            foreach (var c in cells.Concat(cuts).Concat(before ?? []))
                foreach (var s in new[] { c.S0, c.S1 })
                    if (double.IsFinite(s) && s > lo && s < hi) sb.Add(LayerBuilder.R9(s));
            var tb = new SortedSet<double> { 0 };
            foreach (var c in cells.Concat(cuts).Concat(before ?? []))
                if (c.Th1 - c.Th0 < 360 - 1e-9)
                {
                    tb.Add(LayerBuilder.R9(LayerBuilder.Wrap(c.Th0)));
                    tb.Add(LayerBuilder.R9(LayerBuilder.Wrap(c.Th1)));
                }
            tb.Remove(360);
            var S = sb.ToArray();
            var Th = tb.ToArray();
            int nS = S.Length - 1, nT = Th.Length;
            double ThEnd(int j) => j + 1 < nT ? Th[j + 1] : Th[0] + 360;
            var cov = new bool[nS, nT];
            var cutAtom = new bool[nS, nT];
            for (var i = 0; i < nS; i++)
                for (var j = 0; j < nT; j++)
                {
                    var sm = (S[i] + S[i + 1]) / 2;
                    var tm = LayerBuilder.Wrap((Th[j] + ThEnd(j)) / 2);
                    var inCells = LayerCoverage.Contains(cells, part, sm, tm);
                    var keepOutRim = before is not null && !inCells && LayerCoverage.Contains(before, part, sm, tm);
                    cutAtom[i, j] = keepOutRim || (cuts.Count > 0 && LayerCoverage.Contains(cuts, part, sm, tm));
                    cov[i, j] = inCells && !cutAtom[i, j];
                }
            bool C(int i, int j) => i >= 0 && i < nS && cov[i, ((j % nT) + nT) % nT];
            bool Cut(int i, int j) => i >= 0 && i < nS && cutAtom[i, ((j % nT) + nT) % nT];
            // Unit segments: H(i, j) along theta at S[i] from Th[j] to ThEnd(j); V(i, j) along s at Th[j] from S[i] to S[i+1].
            var segs = new List<Seg>();
            for (var i = 0; i <= nS; i++)
                for (var j = 0; j < nT; j++)
                    if (C(i - 1, j) != C(i, j)) segs.Add(new Seg(true, i, j, C(i, j), Cut(i - 1, j) || Cut(i, j)));
            if (nT > 1)
                for (var i = 0; i < nS; i++)
                    for (var j = 0; j < nT; j++)
                        if (C(i, j - 1) != C(i, j)) segs.Add(new Seg(false, i, j, C(i, j), Cut(i, j - 1) || Cut(i, j)));
            if (segs.Count == 0) return;
            // A vertex (i, j): the corner at S[i], Th[j]. Its four atoms tell whether a chain runs through it.
            int Covered4(int i, int j) => (C(i - 1, j - 1) ? 1 : 0) + (C(i - 1, j) ? 1 : 0) + (C(i, j - 1) ? 1 : 0) + (C(i, j) ? 1 : 0);
            (int, int) A(Seg s) => (s.I, s.J);
            (int, int) B(Seg s) => s.H ? (s.I, (s.J + 1) % nT) : (s.I + 1, s.J);
            var used = new bool[segs.Count];
            var byVertex = new Dictionary<(int, int), List<int>>();
            for (var k = 0; k < segs.Count; k++)
                foreach (var v in new[] { A(segs[k]), B(segs[k]) })
                {
                    if (!byVertex.TryGetValue(v, out var l)) byVertex[v] = l = [];
                    l.Add(k);
                }
            bool PassThrough((int I, int J) v)
            {
                var at = byVertex[v];
                if (at.Count != 2) return false;
                var n = Covered4(v.I, v.J);
                if (segs[at[0]].H == segs[at[1]].H) return true;   // straight on
                return n == 3;                                       // reflex: the face wraps round the opening's corner
            }
            for (var k0 = 0; k0 < segs.Count; k0++)
            {
                if (used[k0]) continue;
                used[k0] = true;
                var chain = new LinkedList<int>();
                chain.AddFirst(k0);
                var head = B(segs[k0]);
                var tail = A(segs[k0]);
                var closed = false;
                // Extend forward from B, then backward from A.
                while (PassThrough(head))
                {
                    var next = byVertex[head].FirstOrDefault(x => !used[x], -1);
                    if (next < 0) { closed = head == tail; break; }
                    used[next] = true;
                    chain.AddLast(next);
                    head = A(segs[next]) == head ? B(segs[next]) : A(segs[next]);
                }
                if (head == tail && chain.Count > 1) closed = true;
                if (!closed)
                    while (PassThrough(tail))
                    {
                        var prev = byVertex[tail].FirstOrDefault(x => !used[x], -1);
                        if (prev < 0) break;
                        used[prev] = true;
                        chain.AddFirst(prev);
                        tail = A(segs[prev]) == tail ? B(segs[prev]) : A(segs[prev]);
                    }
                // Walk the chain's vertices in order from tail to head, sampling each segment.
                var pts = new List<(double S, double Th, double OpenDs, double OpenDth)>();
                var at = tail;
                foreach (var k in chain)
                {
                    var g = segs[k];
                    var forward = A(g) == at;
                    var (i0, j0) = forward ? A(g) : B(g);
                    var (i1, j1) = forward ? B(g) : A(g);
                    double s0 = S[i0], s1 = S[i1];
                    if (g.H)
                    {
                        // Along theta at fixed s; theta runs from t0 to t1 the short way of the unit (the atom's own arc).
                        var a0 = Th[g.J];
                        var a1 = ThEnd(g.J);
                        var from = forward ? a0 : a1;
                        var to = forward ? a1 : a0;
                        var n = Math.Max(1, (int)Math.Ceiling(Math.Abs(to - from) / EdgeStepDeg));
                        for (var q = 0; q <= n; q++)
                        {
                            if (q == 0 && pts.Count > 0) continue;
                            pts.Add((S[g.I], LayerBuilder.Wrap(from + (to - from) * q / n), g.FaceUp ? -1 : 1, 0));
                        }
                    }
                    else
                    {
                        var n = Math.Max(1, (int)Math.Ceiling(Math.Abs(s1 - s0) / (blob ? EdgeStepS * 0.2 : EdgeStepS)));
                        for (var q = 0; q <= n; q++)
                        {
                            if (q == 0 && pts.Count > 0) continue;
                            pts.Add((s0 + (s1 - s0) * q / n, Th[g.J], 0, g.FaceUp ? -1 : 1));
                        }
                    }
                    at = forward ? B(g) : A(g);
                }
                if (closed && pts.Count > 1) pts.RemoveAt(pts.Count - 1);
                var samples = pts.Select(p => EdgeSample(part, p.S, p.Th, p.OpenDs, p.OpenDth, blob)).ToList();
                OrderAlongT(samples, closed);
                var flags = Flags(part, pts.Select(p => (p.S, p.Th)).ToList(), chain.Any(k => segs[k].Cut));
                var outward = samples.Aggregate(Vector3.Zero, (acc, s) => acc + DetailBuilder.Outward(s));
                var cls = DetailBuilder.ClassifyEdge(new DetailBuilder.EdgeFacts(part, closed, outward, (float)samples.Average(s => s.S), flags));
                _edges.Add((part, cls, samples, closed, null));
            }
        }

        private sealed record Seg(bool H, int I, int J, bool FaceUp, bool Cut);

        /// <summary>An edge is sampled at least every this much canonical s along a part and this many degrees round it.</summary>
        private const double EdgeStepS = 0.02;
        private const double EdgeStepDeg = 5;

        /// <summary>
        /// One edge sample: the point on the asset's built outer surface, the outward normal there, and the outward
        /// in-surface direction toward the opening (the surface step from the edge into the open side, laid in the tangent
        /// plane); its running direction is N x outward, so T x N = outward (F2b's convention: the face on its left).
        /// </summary>
        private DetailBuilder.AnchorSample EdgeSample(string part, double s, double th, double openDs, double openDth, bool blob)
        {
            var p = _shape.Point(part, s, th, blob);
            var n = _shape.Normal(part, s, th, blob);
            var step = blob ? 0.004 : 0.004;
            var q = _shape.Point(part, s + openDs * step, th + openDth * (blob ? 4 : 2), blob);
            var o = q - p;
            o -= n * o.Dot(n);
            o = o.LengthSquared() > 1e-12f ? o.Normalized() : DetailBuilder.PerpendicularTo(n);
            var t = n.Cross(o).Normalized();
            return new DetailBuilder.AnchorSample(p, n, t, part, (float)s, (float)LayerBuilder.Wrap(th), 0);
        }

        /// <summary>The samples ordered so they run along T (a closed loop keeps its first sample), then re-arced.</summary>
        private static void OrderAlongT(List<DetailBuilder.AnchorSample> samples, bool closed)
        {
            if (samples.Count > 1 && (samples[1].P - samples[0].P).Dot(samples[0].T) < 0)
            {
                samples.Reverse();
                if (closed)
                {
                    var first = samples[^1];
                    samples.RemoveAt(samples.Count - 1);
                    samples.Insert(0, first);
                }
            }
            var arc = 0f;
            for (var i = 0; i < samples.Count; i++)
            {
                if (i > 0) arc += (samples[i].P - samples[i - 1].P).Length();
                samples[i] = samples[i] with { Arc = arc };
            }
        }

        /// <summary>The publisher's flags (F2b's EdgeFlags): the hem from the composer's HemParts (RA fix 3), the axilla and
        /// neck bands from the region table (an edge is in the band when its middle sample is), a cut from a head shell's
        /// named opening OR (FX-7) a non-blob part's own keep-out rim (BoundaryEdges' <c>before</c>/<c>cells</c> diff).
        /// Covered and inner are never set here: exposure is the assembly's (D177).</summary>
        private DetailBuilder.EdgeFlags Flags(string part, List<(double S, double Th)> pts, bool cut)
        {
            var mid = pts[pts.Count / 2];
            bool In(string prefix) => _cfg.Regions.Values.Any(r => r.Id.StartsWith(prefix, StringComparison.Ordinal) && r.Host == part && !r.Blob
                                                                  && LayerCoverage.Contains([new CoverCell(part, r.Lo.Value, r.Hi.Value, r.Arc?.A0 ?? 0, r.Arc?.A1 ?? 360, false)], part, mid.S, mid.Th));
            return new DetailBuilder.EdgeFlags(Lowest: _a.HemParts.Contains(part, StringComparer.Ordinal), Cut: cut,
                                              AtAxilla: In("axilla."), AtNeck: part == "neck" || In("gorget") || In("throat") || In("nape"));
        }

        /// <summary>The FACE of a part: its built outer surface sampled on its span's rows and its covered arc's columns
        /// (the whole turn, closed, when the coverage runs all round it), through the Foundation's FieldOf (the face only:
        /// the edges are the chained boundary above).</summary>
        private void Face(string part, List<CoverCell> cells, double lo, double hi, bool blob)
        {
            var full = cells.Any(c => c.Th1 - c.Th0 >= 360 - 1e-9) || ArcsCoverTurn(cells);
            double a0 = 0, a1 = 360;
            if (!full)
            {
                // The covered arc's extent: from the end of the widest open gap round the section to its start.
                var ends = cells.SelectMany(c => new[] { LayerBuilder.Wrap(c.Th0), LayerBuilder.Wrap(c.Th1) }).Distinct().OrderBy(x => x).ToList();
                var best = (Gap: -1.0, From: 0.0, To: 0.0);
                for (var i = 0; i < ends.Count; i++)
                {
                    var from = ends[i];
                    var to = i + 1 < ends.Count ? ends[i + 1] : ends[0] + 360;
                    var mid = LayerBuilder.Wrap((from + to) / 2);
                    if (!cells.Any(c => LayerBuilder.ArcHas(c, mid)) && to - from > best.Gap) best = (to - from, from, to);
                }
                if (best.Gap > 0)
                {
                    a0 = best.To;
                    a1 = best.From + 360;
                    if (a1 - a0 > 360) a1 -= 360;
                }
            }
            var rows = new List<float>();
            var nRows = blob ? 9 : Math.Max(3, (int)Math.Ceiling((hi - lo) / 0.05) + 1);
            for (var r = 0; r < nRows; r++) rows.Add((float)(lo + (hi - lo) * r / (nRows - 1)));
            if (blob)
            {
                var top = cells.Where(c => double.IsFinite(c.S1)).Select(c => c.S1).DefaultIfEmpty(hi).Max();
                var bottom = cells.Where(c => double.IsFinite(c.S0)).Select(c => c.S0).DefaultIfEmpty(lo).Min();
                rows = Enumerable.Range(0, nRows).Select(r => (float)(bottom + (top - bottom) * r / (nRows - 1))).ToList();
            }
            var cols = new List<float>();
            var nCols = full ? 36 : Math.Max(3, (int)Math.Ceiling((a1 - a0) / 10) + 1);
            for (var c = 0; c < nCols; c++) cols.Add((float)(full ? c * 10.0 : a0 + (a1 - a0) * c / (nCols - 1)));
            var P = new List<Vector3>();
            var N = new List<Vector3>();
            foreach (var s in rows)
                foreach (var th in cols)
                {
                    P.Add(_shape.Point(part, s, th, blob));
                    N.Add(_shape.Normal(part, s, th, blob));
                }
            var grid = new DetailBuilder.SurfaceGrid(part, rows, cols, P, N, full);
            var f = DetailBuilder.FieldOf(_a.PieceId, grid, new DetailBuilder.FieldSpec([], [], [], [], "outer"));
            _other.AddRange(f.Anchors.Select(a => a with { Samples = a.Samples.Select(x => x with { Theta = (float)LayerBuilder.Wrap(x.Theta) }).ToList() }));
        }

        private static bool ArcsCoverTurn(List<CoverCell> cells)
        {
            for (var th = 0.5; th < 360; th += 1)
                if (!cells.Any(c => LayerBuilder.ArcHas(c, th))) return false;
            return true;
        }

        /// <summary>The seams of a loft part (spec 3.8.4): closure at theta 0, the side seam at 90 (the right, or a sided
        /// part's outer side; 270 too on an unsided torso or neck) and the back at 180, each published where the coverage
        /// holds it, from the lowest to the highest covered s on that line.</summary>
        private void Seams(string part, List<CoverCell> cells)
        {
            var sided = part.EndsWith(".R", StringComparison.Ordinal) || part.EndsWith(".L", StringComparison.Ordinal);
            var lines = new List<(string Name, double Theta)> { ("closure", 0), ("back", 180) };
            if (sided) lines.Add(($"side.{part[^1]}", 90));
            else
            {
                lines.Add(("side.R", 90));
                lines.Add(("side.L", 270));
            }
            foreach (var (name, th) in lines)
            {
                var ss = new List<double>();
                for (var s = 0.0; s <= 1.0 + 1e-9; s += EdgeStepS)
                    if (LayerCoverage.Contains(cells, part, Math.Min(s, 1 - 1e-6), th)) ss.Add(Math.Min(s, 1));
                if (ss.Count < 2) continue;
                var samples = ss.Select(s => SampleAt(part, s, th, false)).ToList();
                for (var i = 0; i < samples.Count; i++)
                {
                    var d = i + 1 < samples.Count ? samples[i + 1].P - samples[i].P : samples[i].P - samples[i - 1].P;
                    var n = samples[i].N;
                    samples[i] = samples[i] with { T = (d - n * d.Dot(n)).Normalized() };
                }
                OrderAlongT(samples, false);
                _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Seam, name, null, false, 0, samples));
            }
        }

        private DetailBuilder.AnchorSample SampleAt(string part, double s, double th, bool blob)
        {
            var p = _shape.Point(part, s, th, blob);
            var n = _shape.Normal(part, s, th, blob);
            return new DetailBuilder.AnchorSample(p, n, DetailBuilder.PerpendicularTo(n), part, (float)s, (float)LayerBuilder.Wrap(th), 0);
        }

        // ---- lames ---------------------------------------------------------------------------------------------------

        /// <summary>A lame stack's edges (spec 3.8.4): each lame's lower edge, <c>edge.lower.&lt;k&gt;</c> from the top lame
        /// down (<c>edge.lower.last</c> binds the highest k), the top lame's upper edge, each lame's ends
        /// (<c>point.end.&lt;k&gt;.L/R</c>) where the arc is open, one face over the stack, and its seams on each loft part.</summary>
        private void LameStack()
        {
            var lames = _shape.Lames();
            if (lames.Count == 0)
            {
                Notices.Add($"[layers] {_a.PieceId}: a lame stack whose forms hold no lame; it publishes nothing (D21)");
                return;
            }
            var span = _a.Params["span"] as JsonArray;
            var th0 = LayerBuilder.Num(span?[3]) ?? 0;
            var th1 = LayerBuilder.Num(span?[4]) ?? 360;
            var full = th1 - th0 >= 360 - 1e-9;
            for (var k = 0; k < lames.Count; k++)
            {
                var (part, la, lb, down, blob) = lames[k];
                var low = down ? lb : la;
                var n = full ? 72 : Math.Max(2, (int)Math.Ceiling((th1 - th0) / EdgeStepDeg) + 1);
                var pts = Enumerable.Range(0, n).Select(q => full ? q * 360.0 / n : th0 + (th1 - th0) * q / (n - 1)).ToList();
                var samples = pts.Select(th => EdgeSample(part, low, th, down ? 1 : -1, 0, blob)).ToList();
                OrderAlongT(samples, full);
                _edges.Add((part, "lower", samples, full, $"lower.{k}"));
                if (k == 0)
                {
                    var top = down ? la : lb;
                    var up = pts.Select(th => EdgeSample(part, top, th, down ? -1 : 1, 0, blob)).ToList();
                    OrderAlongT(up, full);
                    _edges.Add((part, "upper", up, full, null));
                }
                if (!full)
                {
                    var mid = (la + lb) / 2;
                    _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Point, $"end.{k}.L", null, false, 0, [SampleAt(part, mid, th0, blob)]));
                    _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Point, $"end.{k}.R", null, false, 0, [SampleAt(part, mid, th1, blob)]));
                }
            }
            var first = lames[0];
            var cells = lames.Select(l => new CoverCell(l.Part, l.A, l.B, full ? 0 : th0, full ? 360 : th1, l.Blob)).ToList();
            Face(first.Part, cells, lames.Min(l => l.A), lames.Max(l => l.B), first.Blob);
            // SEAM is published by EVERY placed asset (spec 3.8.4, "the asset's chart"), a lame stack too: a fauld that
            // wraps the hips is laced, riveted or strapped at its sides and back like any plate that encloses a body
            // (T56), and its modules can only bind a seam the stack publishes. On each loft part the stack covers, over
            // the s the stack spans there; a blob part has no seam lines (as for every asset).
            foreach (var g in cells.Where(c => !c.Blob).GroupBy(c => c.Part, StringComparer.Ordinal))
                Seams(g.Key, g.ToList());
        }

        // ---- hangs ---------------------------------------------------------------------------------------------------

        /// <summary>A hang's edges and corners (spec 3.8.4): each panel's bottom edge (a hem when the composer says the hang
        /// is the outfit's lowest, else lower: RA fix 3, by the classifier), its two sides (leads), and the hem corners of
        /// the front-most panel as <c>point.corner.L/R</c>.</summary>
        private void Panels()
        {
            var panels = _shape.Panels();
            var first = true;
            foreach (var p in panels)
            {
                var samples = new List<DetailBuilder.AnchorSample>();
                const int Steps = 6;
                // The panel's bottom edge, its outward in-surface direction DOWN the panel (away from its face), so its
                // running direction is N x down and the classifier reads it as the edge it is (a hem when the composer
                // says the hang is the outfit's lowest).
                var downPanel = (p.Bottom - p.Top).Normalized();
                var along = p.Out.Cross(downPanel).Normalized();
                for (var q = 0; q <= Steps; q++)
                {
                    var f = q / (float)Steps;
                    var pt = p.BottomL.Lerp(p.BottomR, f);
                    samples.Add(new DetailBuilder.AnchorSample(pt, p.Out, along, p.Part, (float)p.S, (float)p.Theta, 0));
                }
                OrderAlongT(samples, false);
                var outward = samples.Aggregate(Vector3.Zero, (acc, s) => acc + DetailBuilder.Outward(s));
                var flags = new DetailBuilder.EdgeFlags(Lowest: _a.HemParts.Count > 0);
                var cls = DetailBuilder.ClassifyEdge(new DetailBuilder.EdgeFacts(p.Part, false, outward, (float)p.S, flags));
                _edges.Add((p.Part, cls, samples, false, null));
                if (first)
                {
                    _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Point, "corner.L", null, false, 0,
                        [new DetailBuilder.AnchorSample(p.BottomL, p.Out, (p.BottomR - p.BottomL).Normalized(), p.Part, (float)p.S, (float)p.Theta, 0)]));
                    _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Point, "corner.R", null, false, 0,
                        [new DetailBuilder.AnchorSample(p.BottomR, p.Out, (p.BottomR - p.BottomL).Normalized(), p.Part, (float)p.S, (float)p.Theta, 0)]));
                    first = false;
                }
            }
        }

        // ---- straps and drapes ---------------------------------------------------------------------------------------

        /// <summary>A strap's or a drape's path and its seat points (<c>point.seat.&lt;k&gt;</c>).</summary>
        private void StrapPath()
        {
            var path = _shape.StrapPath();
            if (path.Count < 2) return;
            var samples = path.Select(p => new DetailBuilder.AnchorSample(p.P, p.N, Vector3.Zero, p.Part, (float)p.S, (float)p.Theta, 0)).ToList();
            for (var i = 0; i < samples.Count; i++)
            {
                var d = i + 1 < samples.Count ? samples[i + 1].P - samples[i].P : samples[i].P - samples[i - 1].P;
                var n = samples[i].N;
                samples[i] = samples[i] with { T = (d - n * d.Dot(n)).Normalized() };
            }
            OrderAlongT(samples, false);
            _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Path, _a.Kind, null, false, 0, samples));
            _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Point, "seat.0", null, false, 0, [samples[0]]));
            _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Point, "seat.1", null, false, 0, [samples[^1]]));
        }

        // ---- points and rings ----------------------------------------------------------------------------------------

        private void Points()
        {
            var t = _shape;
            foreach (var (name, part, s, theta) in AssetPoints(_a, _geo, _cfg))
            {
                if (!_geo.Parts.TryGetValue(part, out var def)) continue;
                var blob = def is BlobDef;
                if (blob && name == PeopleField.Crown)
                {
                    var top = t.Point(part, 1e3, 0, true);
                    _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Point, name, null, false, 0,
                        [new DetailBuilder.AnchorSample(top, new Vector3(0, 1, 0), new Vector3(1, 0, 0), part, (float)s, 0, 0)]));
                    continue;
                }
                var sample = SampleAt(part, s, theta, blob);
                _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Point, name, null, false, 0, [sample]));
            }
            // The meridian a helm's segments and crests run on: from the brow over the crown to the occiput.
            if (_a.Kind == "headShell" && _a.Cover.Any(c => c.Part == "head"))
            {
                var pts = new List<DetailBuilder.AnchorSample>();
                for (var q = 0; q <= 12; q++)
                {
                    var lat = -10 + 190.0 * q / 12;
                    var front = lat <= 90;
                    var latDeg = front ? lat : 180 - lat;
                    var phi = front ? 0 : 180;
                    var dir = LayerGeometry.BlobDir("head", phi, latDeg);
                    var p = t.BlobAlong("head", dir);
                    pts.Add(new DetailBuilder.AnchorSample(p, dir, Vector3.Zero, "head", (float)(p.Y - _geo.Blob("head").Center.Y), phi, 0));
                }
                for (var i = 0; i < pts.Count; i++)
                {
                    var d = i + 1 < pts.Count ? pts[i + 1].P - pts[i].P : pts[i].P - pts[i - 1].P;
                    pts[i] = pts[i] with { T = (d - pts[i].N * d.Dot(pts[i].N)).Normalized() };
                }
                OrderAlongT(pts, false);
                _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Path, MeridianWord, null, false, 0, pts));
            }
        }

        /// <summary>The rings the asset's own calls name (<c>ring.&lt;part&gt;.s&lt;value&gt;</c>, spec 3.8.4: a cross-section
        /// at s), each on every covered side of its part: a <c>.X</c> ring of an unsided asset is published once per side
        /// with the side as its trailing token (which the selector's match allows), a sided asset's on its own side.</summary>
        private void Rings()
        {
            var wanted = _a.Details.Concat(_a.EdgeKit).Select(c => c.Selector).Where(x => x.StartsWith("ring.", StringComparison.Ordinal))
                           .Distinct(StringComparer.Ordinal).ToList();
            foreach (var sel in wanted)
            {
                var name = sel["ring.".Length..];
                var sIdx = name.IndexOf(".s", StringComparison.Ordinal);
                if (sIdx < 0 || !double.TryParse(name[(sIdx + 2)..].Split('[')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) continue;
                var partWritten = name[..sIdx];
                var parts = partWritten.Contains(".X", StringComparison.Ordinal)
                    ? new[] { "R", "L" }.Select(sd => (Part: partWritten.Replace(".X", "." + sd, StringComparison.Ordinal), Suffix: _a.AssetId.EndsWith(".R") || _a.AssetId.EndsWith(".L") ? "" : "." + sd))
                    : [(Part: partWritten, Suffix: "")];
                foreach (var (part, suffix) in parts)
                {
                    if (!_a.Cover.Any(c => c.Part == part) || !_geo.Parts.TryGetValue(part, out var def) || def is not LoftDef) continue;
                    var samples = Enumerable.Range(0, 36).Select(k => SampleAt(part, s, k * 10.0, false)).ToList();
                    for (var i = 0; i < samples.Count; i++)
                    {
                        var d = samples[(i + 1) % samples.Count].P - samples[i].P;
                        samples[i] = samples[i] with { T = (d - samples[i].N * d.Dot(samples[i].N)).Normalized() };
                    }
                    OrderAlongT(samples, true);
                    _other.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Ring, (sel.Split('[')[0])["ring.".Length..] + suffix, null, true, 0, samples));
                }
            }
        }

        /// <summary>
        /// Edge names (spec 3.8.4; RA fix 1's stated renaming): a lame's lower edge keeps its index (<c>lower.&lt;k&gt;</c>);
        /// every other edge of a class met once on the asset is the bare class, and several are <c>&lt;class&gt;.&lt;i&gt;</c>
        /// in (part, then the chain's) order across ALL the asset's parts. A collision is one notice and the later edge is
        /// dropped (a MISS, never an overwrite).
        /// </summary>
        private void NameEdges()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in _edges.GroupBy(e => e.Class))
            {
                var unnamed = g.Where(e => e.Fixed is null).ToList();
                var i = 0;
                // Note N27: only the ten geometric classes name a worn edge; any other is a load error and the class's
                // edges are dropped, said once per class.
                if (WornEdgeClassError(_a.PieceId, g.Key) is { } bad)
                {
                    Notices.Add(bad);
                    continue;
                }
                foreach (var e in g)
                {
                    var name = e.Fixed ?? (unnamed.Count == 1 ? e.Class : $"{e.Class}.{i++}");
                    if (!names.Add(name))
                    {
                        Notices.Add($"[layers] {_a.PieceId}: edge name '{name}' published twice; the later edge is dropped (a MISS, RA fix 1)");
                        continue;
                    }
                    Anchors.Add(new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Edge, name, e.Class, e.Closed, 0, e.Samples));
                }
            }
        }

        // ---- what Placed needs -------------------------------------------------------------------------------------------

        /// <summary>The joint each covered part's details ride (F2b's RideSpan: per part, up to canonical s, the joint the
        /// body's RidesAt names there), and each part's chart scale (F2b's PartChart: its length along the part and its
        /// mean circumference in tiles, the build's plan-to-tiles unit).</summary>
        private void RidesAndCharts()
        {
            var parts = _a.Cover.Select(c => c.Part).Concat(Anchors.SelectMany(a => a.Samples.Select(s => s.Part)))
                            .Distinct(StringComparer.Ordinal).Where(p => _geo.Parts.ContainsKey(p)).ToList();
            foreach (var part in parts)
            {
                var def = _geo.Parts[part];
                if (def is BlobDef b)
                {
                    Rides.Add(new DetailBuilder.RideSpan(part, float.MaxValue, b.Rides ?? "root"));
                    var circ = Math.PI * (b.Radii.X + b.Radii.Z);
                    Charts.Add(new DetailBuilder.PartChart(part, (float)(2 * b.Radii.Y * _unit), (float)(circ * _unit), (float)_unit));
                    continue;
                }
                var loft = (LoftDef)def;
                string? last = null;
                for (var k = 0; k <= 100; k++)
                {
                    var sc = k / 100.0;
                    var j = _geo.RidesAt(part, LayerGeometry.BodyS(_canon, part, sc));
                    if (last is not null && j != last) Rides.Add(new DetailBuilder.RideSpan(part, (float)sc, last));
                    last = j;
                }
                Rides.Add(new DetailBuilder.RideSpan(part, float.MaxValue, last!));
                var spline = _geo.LoftSpline(loft);
                var (a, bb) = _geo.ProfileAt(loft, 0.5);
                var circumference = Math.PI * (3 * (a + bb) - Math.Sqrt((3 * a + bb) * (a + 3 * bb)));
                Charts.Add(new DetailBuilder.PartChart(part, (float)(spline.Length * _unit), (float)(circumference * _unit), (float)_unit));
            }
        }
    }
}

/// <summary>
/// AN ASSET'S BUILT SHAPE, read back from its forms (AR2a; D112: derived last, from the asset's own geometry): the shells'
/// t keys and theta keys (in the layered grammar: canonical s, body theta) on their parts, a blob shell's grown blob, a head
/// shell's bucket, the panels' slabs, the lames' spans and a strap's control points. The one reader AssetField's anchors
/// and the seat surface sample, so a rivet seats where the shell is and an edge runs where the shell ends.
/// </summary>
internal sealed class FormShape
{
    private readonly PieceBuilder.BaseGeometry _geo;
    private readonly CanonMap _canon;
    private readonly Dictionary<string, (List<(double S, double T)> Keys, List<(double S, List<(double Th, double Dt)> Keys)> Theta, double S0, double S1)> _shells = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Vector3 Centre, Vector3 Radii, double E)> _buckets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _blobT = new(StringComparer.Ordinal);
    private readonly List<(string Part, double A, double B, bool Down, bool Blob)> _lames = [];
    private readonly List<Panel> _panels = [];
    private readonly List<(Vector3 P, Vector3 N, string Part, double S, double Theta)> _strap = [];
    private readonly List<CoverCell> _shellCells = [];
    // The outer surface of the forms that are no shell (a strap's or a drape's band, a hang's panels, a lame plate on a
    // blob), as (point, outward normal): what a detail on such an asset seats on.
    private readonly List<(Vector3 P, Vector3 N)> _plates = [];

    internal sealed record Panel(string Part, double S, double Theta, Vector3 Top, Vector3 Bottom, Vector3 BottomL, Vector3 BottomR, Vector3 Out);

    private FormShape(PieceBuilder.BaseGeometry geo, CanonMap canon)
    {
        _geo = geo;
        _canon = canon;
    }

    public static FormShape Of(LayerForms forms, PieceBuilder.BaseGeometry geo, CanonMap canon)
    {
        var s = new FormShape(geo, canon);
        foreach (var piece in forms.Pieces)
            foreach (var f in piece.Forms)
                s.Read(f);
        return s;
    }

    private void Read(KitForm f)
    {
        var o = f.Json;
        if (f.Kind == KitFormKind.Shell)
        {
            var part = f.Base;
            if (!_geo.Parts.TryGetValue(part, out var def)) return;
            var keys = (o["t"] as JsonArray ?? []).OfType<JsonArray>().Select(k => (LayerBuilder.Num(k[0]) ?? 0, LayerBuilder.Num(k[1]) ?? 0)).ToList();
            if (def is BlobDef)
            {
                _blobT[part] = Math.Max(_blobT.GetValueOrDefault(part), keys.Count > 0 ? keys.Max(k => k.Item2) : 0);
                return;
            }
            var theta = (o["thetaT"] as JsonArray ?? []).OfType<JsonArray>()
                .Select(sec => (LayerBuilder.Num(sec[0]) ?? 0, ((sec[1] as JsonArray) ?? []).OfType<JsonArray>().Select(k => (LayerBuilder.Num(k[0]) ?? 0, LayerBuilder.Num(k[1]) ?? 0)).ToList())).ToList();
            var span = o["span"] as JsonArray;
            var s0 = LayerBuilder.Num(span?[0]) ?? 0;
            var s1 = LayerBuilder.Num(span?[1]) ?? 1;
            var id = f.Id;
            var lame = id.Contains(".lame", StringComparison.Ordinal);
            if (lame)
            {
                var down = LayerGeometry.HangsTowardPlusS(_geo, part, (s0 + s1) / 2);
                _lames.Add((part, s0, s1, down, false));
            }
            else _shellCells.Add(new CoverCell(part, s0, s1, 0, 360, false));
            // A shell copy at other levels (the D175 copies) is the same shell: the first read stands; a lame or a band on
            // the same part beside a shell extends the part's keys over its own span.
            if (_shells.TryGetValue(part, out var have))
            {
                if (have.S0 <= s0 + 1e-9 && have.S1 >= s1 - 1e-9 && !lame) return;
                var merged = have.Keys.Where(k => k.S < s0 - 1e-9 || k.S > s1 + 1e-9).Concat(keys).OrderBy(k => k.Item1).ToList();
                _shells[part] = (merged, theta.Count > 0 ? theta : have.Theta, Math.Min(have.S0, s0), Math.Max(have.S1, s1));
                return;
            }
            _shells[part] = (keys, theta, s0, s1);
            return;
        }
        if (f.Kind != KitFormKind.Part) return;
        var kind = f.PartKind;
        var idp = f.Id;
        if (kind == "blob" && o["center"] is JsonArray c && o["radii"] is JsonArray r)
        {
            var host = _geo.Parts.Values.OfType<BlobDef>().Select(b => b.Id).FirstOrDefault(b => idp.EndsWith("." + b, StringComparison.Ordinal));
            if (host is not null) _buckets[host] = (LayerBuilder.Vec(c), LayerBuilder.Vec(r), LayerBuilder.Num(o["e"]) ?? 2);
            return;
        }
        if (kind == "slab" && idp.Contains(".side", StringComparison.Ordinal) && !idp.EndsWith(".top", StringComparison.Ordinal)
            && o["center"] is JsonArray pc && o["half"] is JsonArray ph && o["rot"] is JsonArray pr)
        {
            var centre = LayerBuilder.Vec(pc);
            var half = LayerBuilder.Vec(ph);
            var rot = PieceRotation.FromEulerDegrees(LayerBuilder.Num(pr[0]) ?? 0, LayerBuilder.Num(pr[1]) ?? 0, LayerBuilder.Num(pr[2]) ?? 0);
            var x = rot.Apply(new Vector3(1, 0, 0));
            var y = rot.Apply(new Vector3(0, 1, 0));
            var z = rot.Apply(new Vector3(0, 0, 1));
            var outer = centre + x * half.X;
            var bottom = outer - y * half.Y;
            var top = outer + y * half.Y;
            var theta = LayerBuilder.Wrap(Math.Atan2(x.Z, x.X) * 180 / Math.PI);
            // The panel's chain: a knee slab continues the upper one (the lower's bottom is the panel's hem).
            var knee = idp.EndsWith(".knee", StringComparison.Ordinal);
            var p = new Panel("torso", 0.08, theta, top, bottom, bottom - z * half.Z, bottom + z * half.Z, x);
            for (var q = 0; q <= 4; q++)
                for (var w = -1; w <= 1; w++)
                    _plates.Add((top + (bottom - top) * (q / 4f) + z * (half.Z * w), x));
            if (knee && _panels.Count > 0) _panels[^1] = p with { Top = _panels[^1].Top };
            else _panels.Add(p);
            return;
        }
        if (kind == "loft" && idp.Contains(".lame", StringComparison.Ordinal) && o["ctrl"] is JsonArray lc)
        {
            var pts = lc.OfType<JsonArray>().Select(LayerBuilder.Vec).ToList();
            var blob = _geo.Parts.Values.OfType<BlobDef>().OrderBy(b => (b.Center - pts[pts.Count / 2]).LengthSquared()).FirstOrDefault();
            if (blob is not null)
            {
                var yRel = pts.Average(p => p.Y) - blob.Center.Y;
                var halfH = LayerBuilder.Num((o["prof"] as JsonArray)?[0]?[2]) ?? 0.01;
                var halfT = LayerBuilder.Num((o["prof"] as JsonArray)?[0]?[1]) ?? 0.005;
                _lames.Add((blob.Id, yRel - halfH, yRel + halfH, false, true));
                foreach (var pt in pts)
                {
                    var n = (pt - blob.Center).Normalized();
                    _plates.Add((pt + n * (float)halfT, n));
                }
            }
            return;
        }
        if (kind == "loft" && (idp.EndsWith(".strap", StringComparison.Ordinal) || idp.EndsWith(".drape", StringComparison.Ordinal)) && o["ctrl"] is JsonArray sc)
        {
            var pts = sc.OfType<JsonArray>().Select(LayerBuilder.Vec).ToList();
            for (var i = 0; i < pts.Count; i++)
            {
                var d = (i + 1 < pts.Count ? pts[i + 1] : pts[i]) - (i > 0 ? pts[i - 1] : pts[i]);
                var refN = LayerBuilder.Vec(o["ref"] as JsonArray ?? new JsonArray(1.0, 0.0, 0.0));
                var n = (refN - d.Normalized() * refN.Dot(d.Normalized())).Normalized();
                _strap.Add((pts[i], n, "torso", 0.5, 0));
                var halfT = LayerBuilder.Num((o["prof"] as JsonArray)?[0]?[1]) ?? 0.002;
                _plates.Add((pts[i] + n * (float)halfT, n));
            }
        }
    }

    /// <summary>The outer surface points of the asset's non-shell forms (see <c>_plates</c>).</summary>
    public IReadOnlyList<(Vector3 P, Vector3 N)> Plates => _plates;

    /// <summary>Whether the asset holds a shell or a bucket on this blob.</summary>
    public bool HasBlob(string id) => _buckets.ContainsKey(id) || _blobT.ContainsKey(id);

    /// <summary>Whether the asset holds a shell on this loft.</summary>
    public bool HasLoft(string id) => _shells.ContainsKey(id);

    /// <summary>The shells' own spans as cells (a band's rectangle: its edges are its upper and lower rims).</summary>
    public List<CoverCell> ShellCells() => _shellCells.ToList();

    /// <summary>The lames in build order (part, span, whether the stack hangs toward +s, whether it is on a blob).</summary>
    public List<(string Part, double A, double B, bool Down, bool Blob)> Lames() => _lames.ToList();

    /// <summary>The hang's panels in build order.</summary>
    public List<Panel> Panels() => _panels.ToList();

    /// <summary>A strap's or a drape's control points with their normals.</summary>
    public List<(Vector3 P, Vector3 N, string Part, double S, double Theta)> StrapPath() => _strap.ToList();

    /// <summary>The asset's t at a canonical (part, s, theta): the shell's t key there plus its theta key.</summary>
    public double T(string part, double s, double theta)
    {
        if (!_shells.TryGetValue(part, out var sh)) return 0;
        var t = Lerp(sh.Keys, s);
        if (sh.Theta.Count == 0) return t;
        // The theta keys are in canonical s per station (the layered grammar); read linearly between stations.
        var list = sh.Theta;
        double At(int i) => KeyAt(list[i].Keys, theta);
        if (s <= list[0].S) return t + At(0);
        if (s >= list[^1].S) return t + At(list.Count - 1);
        for (var i = 1; i < list.Count; i++)
            if (s <= list[i].S)
            {
                var f = (s - list[i - 1].S) / Math.Max(1e-12, list[i].S - list[i - 1].S);
                return t + At(i - 1) + (At(i) - At(i - 1)) * f;
            }
        return t;
    }

    /// <summary>The built outer surface at (part, s, theta): on a loft the base section grown by the asset's t there; on a
    /// blob the bucket or the grown blob at that height (s is the height over the blob's centre) and longitude.</summary>
    public Vector3 Point(string part, double s, double theta, bool blob)
    {
        if (!blob)
        {
            var sb = LayerGeometry.BodyS(_canon, part, Math.Clamp(s, 0, 1));
            return _geo.Surface(part, sb, LayerGeometry.Dir(_geo, part, sb, theta), T(part, Math.Clamp(s, 0, 1), theta));
        }
        var b = _geo.Blob(part);
        if (_buckets.TryGetValue(part, out var bk))
        {
            var top = bk.Centre.Y + bk.Radii.Y - b.Center.Y;
            var bottom = bk.Centre.Y - bk.Radii.Y - b.Center.Y;
            var y = Math.Clamp(s, bottom + 1e-4, top - 1e-4);
            double lo = -89.9, hi = 89.9;
            for (var i = 0; i < 40; i++)
            {
                var m = (lo + hi) / 2;
                if (BucketAlong(bk, LayerGeometry.BlobDir(part, theta, m)).Y - b.Center.Y < y) lo = m; else hi = m;
            }
            return BucketAlong(bk, LayerGeometry.BlobDir(part, theta, (lo + hi) / 2));
        }
        var t = _blobT.GetValueOrDefault(part);
        var yy = Math.Clamp(s, -b.Radii.Y - t + 1e-4, b.Radii.Y + t - 1e-4);
        return LayerGeometry.BlobPoint(_geo, part, theta, yy, t).P;
    }

    /// <summary>The surface point of a blob's shell (its bucket, else the grown blob) along a direction from its centre.</summary>
    public Vector3 BlobAlong(string part, Vector3 dir)
    {
        if (_buckets.TryGetValue(part, out var bk)) return BucketAlong(bk, dir);
        return _geo.Surface(part, 0, dir, _blobT.GetValueOrDefault(part));
    }

    private static Vector3 BucketAlong((Vector3 Centre, Vector3 Radii, double E) bk, Vector3 dir)
    {
        var e = Math.Max(1e-3, bk.E);
        var sum = Math.Pow(Math.Abs(dir.X / bk.Radii.X), e) + Math.Pow(Math.Abs(dir.Y / bk.Radii.Y), e) + Math.Pow(Math.Abs(dir.Z / bk.Radii.Z), e);
        return bk.Centre + dir * (float)Math.Pow(sum, -1.0 / e);
    }

    /// <summary>The outward normal at (part, s, theta), by central differences of <see cref="Point"/> in s and theta,
    /// turned to face away from the part's axis.</summary>
    public Vector3 Normal(string part, double s, double theta, bool blob)
    {
        var ds = blob ? 0.004 : 0.004;
        var dth = 2.0;
        var a = Point(part, s - ds, theta, blob);
        var b = Point(part, s + ds, theta, blob);
        var c = Point(part, s, theta - dth, blob);
        var d = Point(part, s, theta + dth, blob);
        var n = (b - a).Cross(d - c);
        var p = Point(part, s, theta, blob);
        var centre = blob ? (_buckets.TryGetValue(part, out var bk) ? bk.Centre : _geo.Blob(part).Center)
                          : _geo.Centre(part, LayerGeometry.BodyS(_canon, part, Math.Clamp(s, 0, 1)));
        if (n.LengthSquared() < 1e-14f) n = p - centre;
        n = n.Normalized();
        if (n.Dot(p - centre) < 0) n = -n;
        return n;
    }

    private static double Lerp(List<(double S, double T)> keys, double s)
    {
        if (keys.Count == 0) return 0;
        if (s <= keys[0].S) return keys[0].T;
        for (var i = 1; i < keys.Count; i++)
            if (s <= keys[i].S)
            {
                var (s0, v0) = keys[i - 1];
                var (s1, v1) = keys[i];
                return s1 - s0 <= 1e-12 ? v1 : v0 + (v1 - v0) * (s - s0) / (s1 - s0);
            }
        return keys[^1].T;
    }

    private static double KeyAt(List<(double Th, double Dt)> k, double deg)
    {
        if (k.Count == 0) return 0;
        if (k.Count == 1) return k[0].Dt;
        var d = LayerBuilder.Wrap(deg);
        for (var i = 0; i < k.Count; i++)
        {
            var a = k[i];
            var b = k[(i + 1) % k.Count];
            var span = LayerBuilder.Wrap(b.Th - a.Th);
            if (span <= 1e-12) continue;
            var at = LayerBuilder.Wrap(d - a.Th);
            if (at <= span + 1e-12) return a.Dt + (b.Dt - a.Dt) * (at / span);
        }
        return k[0].Dt;
    }
}

/// <summary>A seat surface over an asset's built shape (<see cref="AssetField.SeatOf"/>): the signed distance from a point
/// to the asset's outer surface along the ray from the nearest part's axis, and that ray's direction as the normal.</summary>
internal sealed class FormSurface(FormShape shape, PieceBuilder.BaseGeometry geo, CanonMap canon) : DetailBuilder.ISeatSurface
{
    public float Distance(Vector3 p)
    {
        if (Plate(p) is { } pl) return (p - pl.P).Dot(pl.N);
        var (part, s, theta, blob, r) = Locate(p);
        if (part is null) return 0f;
        var q = shape.Point(part, s, theta, blob);
        var c = blob ? geo.Blob(part).Center : geo.Centre(part, LayerGeometry.BodyS(canon, part, s));
        return (float)(r - (q - c).Length());
    }

    public Vector3 Normal(Vector3 p)
    {
        if (Plate(p) is { } pl) return pl.N;
        var (part, s, theta, blob, _) = Locate(p);
        return part is null ? new Vector3(0, 1, 0) : shape.Normal(part, s, theta, blob);
    }

    /// <summary>The nearest outer-surface point of a non-shell form (a strap, a panel, a blob plate) when the asset has no
    /// shell nearer: such an asset's details seat on its own band or plate, never on a body part it does not cover.</summary>
    private (Vector3 P, Vector3 N)? Plate(Vector3 p)
    {
        if (shape.Plates.Count == 0) return null;
        var best = shape.Plates[0];
        var bd = (p - best.P).LengthSquared();
        foreach (var q in shape.Plates)
        {
            var d = (p - q.P).LengthSquared();
            if (d < bd) { bd = d; best = q; }
        }
        var d0 = Distance0(p);
        return d0 * d0 < bd ? null : best;
    }

    /// <summary>The signed distance to the nearest shell part (no plate), or a large number with none.</summary>
    private double Distance0(Vector3 p)
    {
        var (part, s, theta, blob, r) = Locate(p);
        if (part is null) return 1e3;
        var q = shape.Point(part, s, theta, blob);
        var c = blob ? geo.Blob(part).Center : geo.Centre(part, LayerGeometry.BodyS(canon, part, s));
        return r - (q - c).Length();
    }

    /// <summary>The (part, canonical s or height, theta) the seat reads a point on: the keep-out coordinates of where a
    /// seated detail is drawn (AssetField.SeatCrossings).</summary>
    public (string? Part, double S, double Theta) Read(Vector3 p)
    {
        var (part, s, theta, _, _) = Locate(p);
        return (part, s, theta);
    }

    /// <summary>The asset's part nearest <paramref name="p"/>: its canonical s (or height), the body theta of the point round
    /// it, and the point's distance from the axis there.</summary>
    private (string? Part, double S, double Theta, bool Blob, double R) Locate(Vector3 p)
    {
        string? best = null;
        double bestD = double.MaxValue, bs = 0, bth = 0, br = 0;
        var bb = false;
        foreach (var (id, def) in geo.Parts)
        {
            if (def is BlobDef b)
            {
                var d = (p - b.Center).Length() - b.Radii.Length() / 1.732;
                if (d < bestD && shape.HasBlob(id))
                {
                    bestD = d; best = id; bb = true; bs = p.Y - b.Center.Y;
                    var v = p - b.Center;
                    bth = LayerBuilder.Wrap(Math.Atan2(LayerGeometry.IsLeft(id) ? -v.Z : v.Z, v.X) * 180 / Math.PI);
                    br = v.Length();
                }
                continue;
            }
            if (def is not LoftDef || !shape.HasLoft(id)) continue;
            var spline = geo.LoftSpline((LoftDef)def);
            for (var k = 0; k <= 64; k++)
            {
                var sb = k / 64.0;
                var c = spline.PointAt((float)sb);
                var dd = (p - c).Length();
                if (dd >= bestD) continue;
                bestD = dd; best = id; bb = false; br = dd;
                bs = InverseS(id, sb);
                var dir = (p - c).Normalized();
                var f0 = LayerGeometry.Dir(geo, id, sb, 0);
                var f90 = LayerGeometry.Dir(geo, id, sb, 90);
                bth = LayerBuilder.Wrap(Math.Atan2(dir.Dot(f90), dir.Dot(f0)) * 180 / Math.PI);
            }
        }
        return (best, bs, bth, bb, br);
    }

    /// <summary>A body s back to canonical s (the canonical map is monotone: bisection).</summary>
    private double InverseS(string part, double sBody)
    {
        if (canon.IsIdentity) return sBody;
        double lo = 0, hi = 1;
        for (var i = 0; i < 40; i++)
        {
            var m = (lo + hi) / 2;
            if (LayerGeometry.BodyS(canon, part, m) < sBody) lo = m; else hi = m;
        }
        return (lo + hi) / 2;
    }
}

// ---- the body a ribbon lies on (row FX-2; audit S1-027) ---------------------------------------------------------------

/// <summary>
/// THE BODY A RIBBON'S HOST LIES IN, as one signed field: what a ribbon (a strap or a drape, spec 3.8.3: "an L laid over
/// the outermost present surface") seated on a host part lies on, and what a child hung from that ribbon rests on.
/// <para>WHY (row FX-2, audit S1-027: "the layered amulet covers 0 px on all five peoples; the bracelet 0 px on Nerrus and
/// Versyn"). A ribbon's seat used to be read on its OWN part's analytic surface alone (PieceBuilder.BaseGeometry.Surface),
/// never on the body the mesher draws, which fuses the host with the parts round it. Where the host is wrapped by such a
/// part, that surface lies inside the drawn body: the neck at the collar's s is buried 0.02-0.06 plan units under the
/// torso and the trapezius on every people (the neck shows only just under the jaw), and the wrist at the cuff's s lies
/// 0.001-0.014 inside the hand blob, deepest on Nerrus. A ribbon 0.003 thick laid there meshes inside the body and the
/// player sees nothing; a standoff of a few thousandths, however it is scaled, cannot reach out of a burial that deep.
/// So the seat is laid on THIS field instead: a seat buried deeper than the root allowance is moved to the nearest point
/// of the host's drawn surface (along the field's gradient, so a collar seat under the trapezius rises onto the trapezius
/// beside the neck, where a necklace really lies, never out sideways over the shoulder), and its normal is the field's
/// there. A seat the field does not bury keeps its own part's point and direction exactly.</para>
/// <para>WHICH PARTS BURY A HOST: the parts of its own BODY CHAIN, never another limb. A part's chain is its bone's (the
/// bone it follows, or the bone of the joint it rides): every part of the axial body (spine, neck, head, jaw, core roles)
/// is one chain; every other role (an arm, a leg, a wing, a tail, ...) is a chain of its own bone, so the hand blob and a
/// Versyn talon are in the arm's chain and bury its wrist, and the torso, the trapezius and the head are in the neck's
/// and bury its collar. A limb is never in the torso's chain: the arm hanging beside the flank is a separate body that
/// passes beside the flank, so a limb resting against the body (the arm at rest, a folded wing) can never push a torso
/// strap out onto itself. The join table cannot tell these apart (the arm is joined to the torso exactly as the
/// trapezius is), so the chain is read from the bones.</para>
/// <para>WHAT THE FIELD IS: the mesher's own F of spec 3.3 (BodyMesher.FusedField) over the chain's Union parts of the base
/// recipe, each baked at cell 0 (the finest spacing, as BodyField.ShapeOf and the resolver bake a host), min-joined, and
/// smooth-joined by smin_k over the pairs inside the chain the recipe declares (a part's own join, every pair of a join
/// group; the first declaration wins, as the mesher declares them), so the fillet a join grows at a crease (the neck into
/// the torso) is part of the surface a ribbon lies on. Subtract parts (a carved socket) are left out: they only take
/// body away, so leaving them out can lift a seat by a carve's depth, never bury one. A part is culled where the point
/// lies outside its bounds grown by the largest join's reach and a margin, as the mesher culls.</para>
/// Engine-free, pure, deterministic, thread-safe (immutable after construction); one per (base geometry, chain).
/// </summary>
internal sealed class BodyHull
{
    /// <summary>One base geometry's baked parts, chains and joins, and its hulls by chain (built once per geometry).</summary>
    private sealed class Baked
    {
        public readonly string[] Ids;
        public readonly string[] Chains;
        public readonly BodyGeometry.Shape[] Shapes;
        public readonly (int A, int B, float K)[] Joins;
        public readonly Dictionary<string, int> Index = new(StringComparer.Ordinal);
        public readonly System.Collections.Concurrent.ConcurrentDictionary<string, BodyHull> Hulls = new(StringComparer.Ordinal);

        public Baked(PieceBuilder.BaseGeometry geo)
        {
            var parts = geo.Recipe.Parts.Where(p => p.Op == PartOp.Union).ToArray();
            Ids = parts.Select(p => p.Id).ToArray();
            Shapes = parts.Select(p => BodyGeometry.Bake(p, geo.Splines, 0f, false)).ToArray();
            Chains = parts.Select(p => ChainOf(geo, p.Id)).ToArray();
            for (var i = 0; i < parts.Length; i++) Index.TryAdd(parts[i].Id, i);
            var declared = new HashSet<(int, int)>();
            var joins = new List<(int, int, float)>();
            void Declare(int a, int b, float k)
            {
                if (a == b) return;
                if (declared.Add(a < b ? (a, b) : (b, a))) joins.Add((a, b, k));
            }
            for (var i = 0; i < parts.Length; i++)
                if (parts[i].JoinPart is { } jp && Index.TryGetValue(jp, out var j)) Declare(i, j, parts[i].JoinK);
            foreach (var g in geo.Recipe.JoinGroups)
            {
                var members = g.Parts.Where(Index.ContainsKey).Select(id => Index[id]).ToArray();
                for (var a = 0; a < members.Length; a++)
                    for (var b = a + 1; b < members.Length; b++)
                        Declare(members[a], members[b], g.K);
            }
            Joins = joins.ToArray();
        }
    }

    private static readonly ConditionalWeakTable<PieceBuilder.BaseGeometry, Baked> Bodies = new();

    /// <summary>The axial chain's name: every part whose bone has an axial role.</summary>
    private const string Axial = "axial";

    /// <summary>
    /// The chain a base part belongs to (see the class summary): <see cref="Axial"/> for a part on, or riding, a spine,
    /// neck, head, jaw or core bone, or on no bone at all; otherwise the bone's own id (an arm and its hand, a leg and its
    /// foot, a wing, a tail).
    /// </summary>
    internal static string ChainOf(PieceBuilder.BaseGeometry geo, string part)
    {
        string bone;
        try
        {
            bone = geo.BoneOf(part);
        }
        catch (ArgumentException)
        {
            return Axial;
        }
        return geo.BoneById(bone)?.Role is BoneRole.Spine or BoneRole.Neck or BoneRole.Head or BoneRole.Jaw or BoneRole.Core or null
            ? Axial : bone;
    }

    /// <summary>The hull a ribbon seated on <paramref name="host"/> lies on: the host's chain of the composed base body.</summary>
    public static BodyHull Of(PieceBuilder.BaseGeometry geo, string host)
    {
        ArgumentNullException.ThrowIfNull(geo);
        ArgumentNullException.ThrowIfNull(host);
        var baked = Bodies.GetValue(geo, g => new Baked(g));
        var chain = baked.Index.TryGetValue(host, out var h) ? baked.Chains[h] : ChainOf(geo, host);
        return baked.Hulls.GetOrAdd(chain, c => new BodyHull(baked, c));
    }

    /// <summary>The cull margin beyond a part's bounds (plan units): far past any seat's step, so a part a seat could lie
    /// in is never culled.</summary>
    private const float CullMargin = 0.05f;

    /// <summary>What the field reads where every part is culled: far outside (no seat is moved there).</summary>
    private const float Outside = 1f;

    /// <summary>The gradient's central-difference step (plan units), BodyField.Project's own.</summary>
    private const float GradStep = 1e-4f;

    /// <summary>How many steps a buried seat may take to the surface (each the remaining depth along the gradient; a
    /// distance field converges in a few, a crease in a few more).</summary>
    private const int LayIterations = 64;

    private readonly BodyGeometry.Shape[] _shapes;
    private readonly Vector3[] _min, _max;
    private readonly (int A, int B, float K)[] _joins;

    private BodyHull(Baked baked, string chain)
    {
        var members = Enumerable.Range(0, baked.Ids.Length).Where(i => baked.Chains[i] == chain).ToArray();
        var slot = new Dictionary<int, int>();
        for (var s = 0; s < members.Length; s++) slot[members[s]] = s;
        _shapes = members.Select(i => baked.Shapes[i]).ToArray();
        _joins = baked.Joins.Where(j => slot.ContainsKey(j.A) && slot.ContainsKey(j.B)).Select(j => (slot[j.A], slot[j.B], j.K)).ToArray();
        var kmax = _joins.Length > 0 ? _joins.Max(j => j.K) : 0f;
        var grow = new Vector3(1, 1, 1) * (1.5f * kmax + CullMargin);
        _min = _shapes.Select(s => s.Bounds.Position - grow).ToArray();
        _max = _shapes.Select(s => s.Bounds.End + grow).ToArray();
    }

    /// <summary>The field at <paramref name="p"/>: negative inside the chain's drawn body, its distance to the surface outside.</summary>
    public float Distance(Vector3 p)
    {
        Span<float> d = _shapes.Length <= 256 ? stackalloc float[_shapes.Length] : new float[_shapes.Length];
        var f = Outside;
        for (var i = 0; i < _shapes.Length; i++)
        {
            if (p.X < _min[i].X || p.Y < _min[i].Y || p.Z < _min[i].Z || p.X > _max[i].X || p.Y > _max[i].Y || p.Z > _max[i].Z)
            {
                d[i] = float.PositiveInfinity;
                continue;
            }
            d[i] = _shapes[i].Distance(p);
            if (d[i] < f) f = d[i];
        }
        foreach (var (a, b, k) in _joins)
        {
            if (float.IsPositiveInfinity(d[a]) || float.IsPositiveInfinity(d[b])) continue;
            var s = SMin(d[a], d[b], k);
            if (s < f) f = s;
        }
        return f;
    }

    /// <summary>The field's outward unit normal at <paramref name="p"/> (central differences); a flat spot reads +Y.</summary>
    public Vector3 Normal(Vector3 p)
    {
        var g = new Vector3(Distance(p + new Vector3(GradStep, 0, 0)) - Distance(p - new Vector3(GradStep, 0, 0)),
                            Distance(p + new Vector3(0, GradStep, 0)) - Distance(p - new Vector3(0, GradStep, 0)),
                            Distance(p + new Vector3(0, 0, GradStep)) - Distance(p - new Vector3(0, 0, GradStep)));
        return g.LengthSquared() > 1e-18f ? g.Normalized() : new Vector3(0, 1, 0);
    }

    /// <summary>
    /// A point laid on the field's SURFACE (its zero): null when the point is not buried deeper than
    /// <paramref name="rootIn"/> (the root allowance every seated part sinks by), so that seat keeps its own point; else
    /// the nearest surface point, stepped along the gradient by the remaining depth until it is reached, with the field's
    /// normal there. <c>Lost</c> says the steps ran out still buried (the caller says so in a notice; the point is the last
    /// step's). WHY ONLY THE ZERO, never a level grown by the stack: the baked parts' distances are exact only at their
    /// surface (a loft's is its section's normalised radius, which grows slower than a true distance away from it), so a
    /// level t above the surface would be reached too far out (measured: the heavy chest's flank straps, laid at their
    /// cuirass's t, moved 0.02-0.07 plan units off the plate). The stack is added by the caller along the normal.
    /// </summary>
    public (Vector3 P, Vector3 N, bool Lost)? LayOn(Vector3 p, double rootIn)
    {
        var f = Distance(p);
        if (f >= -rootIn) return null;
        for (var i = 0; i < LayIterations; i++)
        {
            p += Normal(p) * (-f + GradStep);
            f = Distance(p);
            if (f >= -GradStep) return (p, Normal(p), false);
        }
        return (p, Normal(p), true);
    }

    /// <summary>
    /// A ribbon's seat on the body (row FX-2): its part's own point at canonical (s, theta) over the stack under it (a
    /// blob at its equator, a loft in the section at s, as the seat always was), lifted <paramref name="lift"/>; but where
    /// the host chain's field buries the part's BARE point there (<see cref="LayOn"/>), the bare point is laid on that
    /// body's surface and the stack and the lift are added along the body's normal there. <c>T</c> is the stack under the
    /// seat; <c>Laid</c> says the field moved it; <c>Lost</c> that it could not reach the surface.
    /// </summary>
    public static (Vector3 P, Vector3 N, double T, bool Laid, bool Lost) RibbonSeat(PieceBuilder.BaseGeometry geo, CanonMap canon,
        LayerThickness t, string part, double s, double theta, double lift, double rootIn)
    {
        var tt = t.Under(part, s, theta);
        Vector3 surf, bare, dir;
        if (geo.Parts[part] is BlobDef)
        {
            dir = LayerGeometry.BlobDir(part, theta, 0);
            surf = geo.Surface(part, 0, dir, tt);
            bare = geo.Surface(part, 0, dir, 0);
        }
        else
        {
            var sb = LayerGeometry.BodyS(canon, part, s);
            dir = LayerGeometry.Dir(geo, part, sb, theta);
            surf = geo.Surface(part, sb, dir, tt);
            bare = geo.Surface(part, sb, dir, 0);
        }
        if (Of(geo, part).LayOn(bare, rootIn) is not { } laid) return (surf + dir * (float)lift, dir, tt, false, false);
        return (laid.P + laid.N * (float)(tt + lift), laid.N, tt, true, laid.Lost);
    }

    /// <summary>smin_k of spec 3.3 (BodyMesher.SMin's own rule): k at or below 0 is the plain min.</summary>
    private static float SMin(float a, float b, float k)
    {
        if (!(k > 0f)) return Math.Min(a, b);
        var h = Math.Max(k - Math.Abs(a - b), 0f);
        return Math.Min(a, b) - h * h / (4f * k);
    }
}
