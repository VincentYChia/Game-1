using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 5.13.1): Godot math types only, no GD.* call, no Node, no clock, no
// RNG. Linked into both visual test projects by the scripts/people/*.cs wildcard. AR0 froze the entry points; AR2a fills
// them (spec 14.1.4).
//
// THE LAYER BUILDER turns one placed layer (a LayerInstance from GearLayers.Compose) into KIT FORMS - the very forms
// humanoid-kit.json pieces are made of (fact 123) - so PieceBuilder expands a layered piece exactly as it expands a
// revision-3 piece: no new SDF primitive, no new PartKind, MesherVersion 1 (spec 3.8.3). Each layer kind compiles as
// spec 3.8.3's table says: a shell is one SH per covered part span with its relief keys and THETA KEYS (D174), and a
// subtract fan for every uncovered theta sector; a patch takes t = max(t_shape, t_out + delta); a cop is a patch domed at
// its landmark; lames are an echo of patch bands at ONE base t with sealed lower walls (the count law adds lames, never
// thickness, R3b); a hang is one panel per side, tucked under and sealed along its named hanger (C-3); a band is a BD; a
// strap and a drape are Ls through seats. A cut narrower than two cells of a level carries a level mask with a masked
// region paint, so the mail in an armhole survives at distance as colour (D175).
//
// HOW IT READS THE DETAIL LIBRARY. The builder never places a module itself. After the forms are built, AssetField
// derives the anchors the built asset publishes (EDGE classified, SEAM, FACE with its chart, POINT, RING; D112: derived
// last, from the asset's own geometry), Placed() hands them with the seat surface and the keep-outs to the Foundation's
// DetailBuilder.Build as a PlacedForm, and the DETAIL parts it returns (with their level masks) are appended to the
// asset's pieces (Dress). The EXPOSURE-DEPENDENT edge modules (rolls, rivet rows, border RELIEF on an edge an upper
// stratum may cover) are NOT part of the asset's pieces: they are their own small DETAIL pieces keyed by (asset recipe
// hash, edge, exposure), built by EdgeModules() at assembly, so a helmet swap re-meshes no chest shell (D177, T99).
//
// WHERE THE THICKNESS COMES FROM (AR2a). Every number a layered form stands at is the PLACEMENT's: LookOutfit writes the
// asset's own effective t at each loft station (StrataPlacer.Stations, the theta keys of D174: t_out under it plus its
// delta, relief, shape and crown, through the one formula StrataPlacer.TEff), and the builder reads those keys back as
// the shell's t keys (their minimum round the section) and its theta keys (the rest). So a hauberk stands on whatever
// arming coat or gambeson the look really wears, and its recipe id (which carries the Param) moves when that changes.
// Where a part has no station the asset is built over bare skin (TEff over t_out 0), which is exact for the innermost
// asset and is the documented contract for every other (request AR/2: the writer keeps every station, a round stack
// included, and writes them for every kind that stands on what is under it).
//
// FRAMES. A layered form is either a shell (SH: re-sampled over its base loft by PieceBuilder's own rule, t keys and theta
// keys in canonical s, which PieceBuilder carries through the canonical map) or a part LayerBuilder computes in the BIND
// frame of the composed body itself (a fan's slab, a panel, a strap's loft, a head shell's bucket), marked
// LayerGeometry.BindFrame so PieceBuilder writes it as it is. Body theta is one rule for both (LayerGeometry.Dir): the
// body's front (+x) and, for theta 90, the right (+z; a sided part's outer side), each taken perpendicular to the part's
// own axis, which is exactly the hanging frame turned into the bind on an arm and the posture's turn on a hunched torso,
// with no frame of its own to drift.

/// <summary>Which composed body a layer is built on: the people, the build and the head (the head matters only for a
/// head-built asset, as for a revision-3 piece, spec 5.2).</summary>
public sealed record LayerBody(string Race, string Build, string Head);

/// <summary>
/// One layer built into kit forms (spec 5.13.1): its pieces (one per covered part whenever the asset carries subtract
/// fans, because the fused field applies a subtract to every union part in its bounds, fact 167, so a fan may carve only
/// its own shell), in a fixed order, and the builder's notices (one per miss: an unknown hanger, a cop with no landmark).
///
/// THE KEYS, STATED (RA fix 16). One LookPiece can build several kit pieces, so the names and the hash every cache keys
/// on are fixed here, not left to the filler: a per-part piece's id is <c>&lt;LookPiece id&gt;/&lt;part&gt;</c> (side
/// resolved, <c>chestplate.heavy.rigid.cuirass/torso</c>; one piece with no fans keeps the LookPiece id), and
/// <see cref="RecipeHash"/> is THE asset recipe hash that <see cref="LayerBuilder.EdgeModuleKey"/>, the mask pairs and the
/// inter-layer AO pairs key on.
/// </summary>
/// <param name="RecipeHash">LookHash.Fnv1a64 over the pieces' canonical recipe texts (each KitPiece as PieceBuilder
/// expands it, its BodyRecipe's canonical text), joined by a newline in <see cref="Pieces"/> order: equal pieces give an
/// equal hash, and any change of any piece moves it. AR2a: the text hashed is each kit piece's id and its forms' JSON
/// (the input PieceBuilder expands, deterministic, numbers at 1e-6) after the body's race, build and head: with the body
/// it determines the expansion, and material never shapes (T3), so the geometry keys never move with a colour.</param>
public sealed record LayerForms(string AssetId, IReadOnlyList<KitPiece> Pieces, ulong RecipeHash, IReadOnlyList<string> Notices);

/// <summary>
/// One exposure-dependent edge-module piece (D177): the DETAIL parts an edge kit puts on one EDGE of one asset when that
/// edge is exposed. <see cref="Key"/> is (asset recipe hash, edge, exposure) and nothing else, so it is shared by every
/// look that leaves the edge exposed, and a covered edge has no piece at all.
/// </summary>
public sealed record EdgeModulePiece(string Key, string AssetId, string Edge, KitPiece Piece);

/// <summary>The layer builder's entry points (spec 5.13.1; AR2a).</summary>
public static class LayerBuilder
{
    /// <summary>
    /// Builds one placed layer into kit forms on <paramref name="body"/>: the conformal shell, patch, cop, lames, hang,
    /// head shell, band, strap or drape of spec 3.8.3, from the asset's params (its archetype at the outfit's weight
    /// row), its compiled coverage, and its <paramref name="placement"/> (the theta keys per loft station, the hinge
    /// offset; parsed from LookPiece.Param by <see cref="LayerPlacement.Parse"/>, never here). Grown from below (C-1),
    /// resting (C-2), sealed along its hanger (C-3), free children rooted at least 25% in (C-4). Pure.
    /// The frozen form: no detail library, so a lame stack is its tier-1 count and every narrow cut is made at LOD-H
    /// and LOD-V (one notice each where it matters); the layered path calls the overload with the library.
    /// </summary>
    public static LayerForms BuildForms(LayerInstance asset, LayerPlacement placement, LayerBody body, PeopleKit kit,
                                        GearLayersCatalog layers)
        => BuildForms(asset, placement, body, kit, layers, null);

    /// <summary>
    /// <see cref="BuildForms(LayerInstance, LayerPlacement, LayerBody, PeopleKit, GearLayersCatalog)"/> with the detail
    /// library (AR2a's overload beside the frozen signature): its count law sets a lame stack's or a band echo's count at
    /// the asset's tier (D120: the count adds lames, never thickness), its <c>levels</c> the LOD-H and LOD-V cell divisors
    /// a narrow cut is measured against (D175), and its strap module the strap's width and thickness (one key per fact).
    /// </summary>
    public static LayerForms BuildForms(LayerInstance asset, LayerPlacement placement, LayerBody body, PeopleKit kit,
                                        GearLayersCatalog layers, GearDetailsConfig? details)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(kit);
        ArgumentNullException.ThrowIfNull(layers);
        var b = new FormBuilder(asset, placement, body, kit, layers, details);
        b.Build();
        return b.Result();
    }

    /// <summary>
    /// The exposure-dependent edge modules of <paramref name="asset"/> (D177): for each EXPOSED edge
    /// (<see cref="StrataPlacer.ExposedEdges"/>, resolved by the assembler) the asset's EDGE-KIT calls
    /// (<see cref="LayerInstance.EdgeKit"/> only, never <see cref="LayerInstance.Details"/>, which the asset's own pieces
    /// carry: RA fix 2, so no kit is built twice) of that edge's class are placed through DetailBuilder.Build on the
    /// asset's published <paramref name="field"/>, and each edge's DETAIL parts become one piece keyed by
    /// <see cref="EdgeModuleKey"/> with <paramref name="assetRecipeHash"/> = <see cref="LayerForms.RecipeHash"/>. A covered
    /// or inner edge gives none (the exposure rule, spec 3.8.4). Pure.
    /// AR2a: each edge's calls bind to a field holding THAT edge only (and nothing else the asset publishes), so a call
    /// written <c>edge.lower</c> can never land on another lower edge through this piece; an edge whose kit places no
    /// geometry (an INK-only kit at this tier) gives no piece (its ink is the assembler's record, never a mesh).
    /// This form builds at gear scale 1, PLANOMAN's (humanoid-kit.json <c>gearScale: 1.00</c>), for the unit tests that
    /// read one edge of a bench asset on Planoman; every drawing path goes through LayeredMeshing, which passes the
    /// people's own scale to the overload below (row W0).
    /// </summary>
    public static IReadOnlyList<EdgeModulePiece> EdgeModules(LayerInstance asset, DetailBuilder.Field field,
                                                             IReadOnlyList<string> exposedEdges, ulong assetRecipeHash,
                                                             DetailBuilder.ISeatSurface seat,
                                                             IReadOnlyList<DetailBuilder.KeepOut> keepOuts,
                                                             GearDetailsConfig details)
        => EdgeModules(asset, field, exposedEdges, assetRecipeHash, seat, keepOuts, details, 1f);

    /// <summary>
    /// <see cref="EdgeModules(LayerInstance, DetailBuilder.Field, IReadOnlyList{string}, ulong, DetailBuilder.ISeatSurface, IReadOnlyList{DetailBuilder.KeepOut}, GearDetailsConfig)"/>
    /// on a people whose gear scale is <paramref name="gearScale"/> (row W0, request AR4h-1): the edge kits are sized as
    /// the asset's own details are (AssetField.Placed's gear scale, D173: detail is gear-sized, never body-stretched), so
    /// a Nerrus cuirass's rim rivets are Planoman's times 1.1, like the rivets on its face. Until W0 every people's edge
    /// kits were built at 1 while the same asset's own details took the people's scale. Each edge's kit is
    /// <see cref="EdgeKit"/>'s; the key is unchanged (asset recipe hash, edge, exposure): the recipe hash is built on the
    /// people's body, so two peoples never share a key.
    /// </summary>
    public static IReadOnlyList<EdgeModulePiece> EdgeModules(LayerInstance asset, DetailBuilder.Field field,
                                                             IReadOnlyList<string> exposedEdges, ulong assetRecipeHash,
                                                             DetailBuilder.ISeatSurface seat,
                                                             IReadOnlyList<DetailBuilder.KeepOut> keepOuts,
                                                             GearDetailsConfig details, float gearScale)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(exposedEdges);
        ArgumentNullException.ThrowIfNull(seat);
        ArgumentNullException.ThrowIfNull(keepOuts);
        ArgumentNullException.ThrowIfNull(details);
        var list = new List<EdgeModulePiece>();
        foreach (var name in exposedEdges.Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
        {
            var built = EdgeKit(asset, field, name, seat, keepOuts, details, gearScale, null);
            if (built is null || built.Parts.Count == 0) continue;
            var key = EdgeModuleKey(assetRecipeHash, name, true);
            var forms = built.Parts.Select((p, i) => BindForm(p, $"{asset.PieceId}.edge.{name}.{i}")).ToList();
            var piece = MakePiece(asset, $"{asset.PieceId}#edge.{name}", forms);
            list.Add(new EdgeModulePiece(key, asset.AssetId, name, piece));
        }
        return list;
    }

    /// <summary>
    /// The edge kit of ONE published edge of <paramref name="asset"/> (D177), as the Foundation's detail builder returns
    /// it: the asset's EDGE-KIT calls that bind that edge, placed through DetailBuilder.Build on a field holding that edge
    /// only (so a call written <c>edge.lower</c> can never land on another lower edge), with the asset's seat and
    /// keep-outs, the whole field's rides and charts, at <paramref name="gearScale"/>, under <paramref name="share"/>
    /// (null: the library's own). Null when the asset publishes no such edge, its class takes no modules, or its kit has
    /// no call for it. Its parts are <see cref="EdgeModules(LayerInstance, DetailBuilder.Field, IReadOnlyList{string}, ulong, DetailBuilder.ISeatSurface, IReadOnlyList{DetailBuilder.KeepOut}, GearDetailsConfig, float)"/>'s
    /// geometry; its INK records, instances and run manifest are what the surface inputs and T82's vector read. WHY ONE
    /// FUNCTION: EdgeModules keeps only the geometry, so every reader of the records had rebuilt the kit with its own copy
    /// of these lines (request AR4h-1); a copy that missed a change here would have drawn records for kits the geometry
    /// no longer places. Pure.
    /// </summary>
    public static DetailBuilder.DetailOut? EdgeKit(LayerInstance asset, DetailBuilder.Field field, string edgeName,
                                                  DetailBuilder.ISeatSurface seat, IReadOnlyList<DetailBuilder.KeepOut> keepOuts,
                                                  GearDetailsConfig details, float gearScale, DetailBuilder.BudgetShare? share)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(edgeName);
        ArgumentNullException.ThrowIfNull(seat);
        ArgumentNullException.ThrowIfNull(keepOuts);
        ArgumentNullException.ThrowIfNull(details);
        var edge = field.Anchors.FirstOrDefault(a => a.Kind == GearGrammar.AnchorKind.Edge && string.Equals(a.Name, edgeName, StringComparison.Ordinal));
        if (edge is null || edge.EdgeClass is not { } cls || !GearGrammar.EdgeTakesModules(cls)) return null;
        var calls = asset.EdgeKit.Where(c => EdgeCallBinds(c.Selector, edge)).ToList();
        if (calls.Count == 0) return null;
        var only = new DetailBuilder.Field(field.HostId, [edge]);
        var placed = AssetField.Placed(asset, only, seat, keepOuts, AssetField.MaterialFamilyOf(asset, details),
                                       AssetField.ShadingClassOf(asset, details), false, gearScale) with
        {
            Rides = AssetField.RidesOf(field), Charts = AssetField.ChartsOf(field),
        };
        return DetailBuilder.Build(placed, calls, details, share);
    }

    // ---- row W2: the kind words are rows over four paths ---------------------------------------------------------------

    /// <summary>
    /// THE FOUR PATHS and the seats each takes (VAS 2.1 amendment of 2026-11-14; THIN_FINISH_PLAN 3 step 3; PLAN review4
    /// 2.1 "Each becomes a row naming one of four shared paths ... plus a seat mode and its defaults"). The path is the
    /// family of code that builds the layer; the seat is how that code finds where the layer sits:
    /// <list type="bullet">
    /// <item><c>conformal</c>, the conformal surface (a coverage region of the surface beneath, offset by t): seated by its
    /// <c>cover</c> (shell, patch), its <c>region</c> (a cop: the region's coverage, or a landmark point), its <c>blob</c>
    /// (a head shell's bucket, round, the host's own exponent), one of D3b's three named shapes (<c>bucket</c>, <c>cone</c>,
    /// <c>sallet</c>: the SAME blob, read through <see cref="ConformalLayer.HeadShapeExponent"/>'s own exponent instead -
    /// row D3b, PLAN review4, AR3-6 item 1's "a shape parameter of the head-shell family"; a head shell's "seat" override
    /// never reaches ConformalLayer.Build, see <see cref="ConformalLayer.KeptSeats"/>) or a <c>ring</c> (a band: a part, an
    /// s and a width);</item>
    /// <item><c>echo</c>, the element echo (n elements on a host): along a <c>span</c> (lames), from a <c>hanger</c>
    /// (a hang's panels), or tiled on a face (an <c>apron</c>, row W8b: VS1b's tiles purpose);</item>
    /// <item><c>ribbon</c>, a strip along a path through its <c>seats</c> (strap, drape);</item>
    /// <item><c>paint</c>, no geometry, a coverage mask with colour roles (the base suit and inlays; its builder is row
    /// W3's).</item>
    /// </list>
    /// The words are code because each names a builder that exists; WHICH path and seat a kind takes is data
    /// (<c>gear-layers.json</c> <c>kinds.&lt;kind&gt;.path</c> and <c>.seat</c>), so the nine kind words stay valid as
    /// rows, and a new style is a design-family row over a path (row W8b: splints are <c>lames</c> with its new
    /// <c>axis: around</c> row; tiles are <c>lames</c> with an asset's own <c>seat: apron</c> override of its kind's
    /// default seat, <c>FormBuilder.Build</c>'s one override point below), never a new kind word or builder.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> PathSeats = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        // Row D3b adds "bucket", "cone" and "sallet": the SAME blob seat ConformalLayer.KeptSeats still keeps off its own
        // path (so they build exactly where "blob" always has, through LayerBuilder.HeadShell below), named so an asset's
        // own "seat" override can pick a shape row (gear-layers.json kinds.headShell.shapes) without a new archetype key -
        // the same override shape "flare" already has over its kind's flareMin/flareMax (row W8b), never a new kind word.
        ["conformal"] = ["cover", "region", "blob", "bucket", "cone", "sallet", "ring"],
        ["echo"] = ["span", "hanger", "apron"],
        ["ribbon"] = ["seats"],
        ["paint"] = ["cover"],
    };

    /// <summary>A kind row's path and seat (<see cref="PathSeats"/>).</summary>
    public readonly record struct KindRoute(string Path, string Seat);

    /// <summary>The ribbon path's word (<see cref="PathSeats"/>): a strap or a drape laid through its seats.</summary>
    internal const string RibbonPath = "ribbon";

    /// <summary>How far a plate's inner face is rooted into what it rests on (plan): so the union is sealed, never a
    /// hairline gap the lattice could open. Row FX-2: also how deep a ribbon's seat may lie in its host's body (BodyHull: its chain of the composed body) before it
    /// counts as buried and is laid on the body's surface (<see cref="BodyHull.LayOn"/>), so a seat sunk by no more than
    /// every seated part sinks by keeps its point.</summary>
    internal const double SeatRootIn = 0.001;

    /// <summary>
    /// ROW FX-2 (G4): whether a ribbon point seated on <paramref name="part"/> lies deeper in its HOST'S body than half
    /// the band's <paramref name="thick"/>ness, so the band's outer face is under the skin there: the post-condition of
    /// the lay, read on the same field the seat was laid on (<see cref="BodyHull.Of"/>, the host's chain).
    /// <para>WHY THE HOST'S CHAIN ONLY, never the whole body: G4's clause is a drape that meshes inside its HOST. A part
    /// of another chain (the arm beside the flank, the hand by the thigh) is a separately posed body: where it crosses
    /// a band at the base pose depends on the pose, not on the band (the arm swings away from the strap it rests on),
    /// so the builder, which builds at the base pose, cannot judge it; the rest-pose crossing gate of the chest rows
    /// (FX-5, FX-6) is what reports a limb crossing gear. And a band passing UNDER a limb is hidden by that limb, not
    /// buried in its own host.</para>
    /// <para>WHAT IT CAN CATCH TODAY: every buried seat is laid on this field's surface and lifted outward by the stack
    /// under it and the row's standoff, which the loader refuses below 0 (GearLayersConfig's NonNegative: "a size is 0
    /// or more"), so with the shipped rules a point fails this only where its seat was lost (never reached the
    /// surface, said on its own) or a future lift rule sinks it. That is the point of a post-condition: the next rule
    /// that sinks a band is said by the build, not found in a capture (JewelleryDrapeTests plants a sunk band against
    /// it).</para>
    /// </summary>
    internal static bool SunkInHost(PieceBuilder.BaseGeometry geo, string part, Vector3 p, double thick)
        => BodyHull.Of(geo, part).Distance(p) < -thick / 2;

    /// <summary>The one notice for a ribbon of which <paramref name="inside"/> of <paramref name="total"/> points are
    /// <see cref="SunkInHost"/> (G4, D21): it is drawn where it lies, and said.</summary>
    internal static string InsideNotice(string pieceId, string kind, int inside, int total)
        => $"[layers] {pieceId}: {inside} of {total} points of the {kind} lie inside the body (it meshes inside its host there); drawn where they lie (G4, D21)";

    /// <summary>
    /// The path and seat the kinds row of <paramref name="kind"/> names, or null with the reason in
    /// <paramref name="miss"/> when the kind has no row, the row names no path or seat, or names a word the four paths do
    /// not have. WHY LOUD: a kind row that lost its path must never fall back to a builder chosen by the kind word (the
    /// SILENT PLAUSIBLE DEFAULT the 2026-09-18 audit found in every finding); the builder draws nothing and says so.
    /// </summary>
    public static KindRoute? RouteOf(string kind, GearLayersConfig cfg, out string? miss)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(cfg);
        miss = null;
        if (!cfg.Kinds.TryGetValue(kind, out var row))
        {
            miss = $"layer kind '{kind}' has no row in {GearLayersConfig.LayersFile} kinds (spec 3.8.3's nine kinds)";
            return null;
        }
        var path = row["path"] is JsonValue pv && pv.TryGetValue<string>(out var p) ? p : null;
        var seat = row["seat"] is JsonValue sv && sv.TryGetValue<string>(out var s) ? s : null;
        if (path is null || !PathSeats.TryGetValue(path, out var seats))
        {
            miss = $"kinds.{kind}.path is '{path ?? "(none)"}', not one of the four paths ({string.Join(", ", PathSeats.Keys)})";
            return null;
        }
        if (seat is null || !seats.Contains(seat, StringComparer.Ordinal))
        {
            miss = $"kinds.{kind}.seat is '{seat ?? "(none)"}', not a seat of the {path} path ({string.Join(", ", seats)})";
            return null;
        }
        return new KindRoute(path, seat);
    }

    /// <summary>
    /// Whether <paramref name="a"/>'s kind is on the CONFORMAL path by its kinds row (<see cref="RouteOf"/>): the kinds
    /// whose visible surface the conformal emitter may draw (PLAN review4 section 3: shell, patch, band, the covered cop;
    /// head shells from D3b). The emitter's own test (ConformalLayer.Routes) adds its conditions (coverage on a loft part;
    /// a head shell's blob keeps its bucket); request W2-1 asks it to read this instead of a kind list of its own.
    /// </summary>
    public static bool OnConformalPath(LayerInstance a, GearLayersConfig cfg)
        => RouteOf(a.Kind, cfg, out _) is { Path: "conformal" };

    /// <summary>The cache key of one edge-module piece (D177): the asset's recipe hash, the edge's full name and its
    /// exposure, and nothing else, so no other slot's change can move it.</summary>
    public static string EdgeModuleKey(ulong assetRecipeHash, string edge, bool exposed)
    {
        ArgumentNullException.ThrowIfNull(edge);
        return string.Create(CultureInfo.InvariantCulture, $"edge|{assetRecipeHash:x16}|{edge}|{(exposed ? "x" : "c")}");
    }

    /// <summary>
    /// The asset's EXPOSURE-INDEPENDENT details (<see cref="LayerInstance.Details"/>, built by DetailBuilder.Build on the
    /// asset's published field: RA fix 2) joined to its own pieces (spec 5.13.1 step 4): each DETAIL part goes into the
    /// piece of the part it rides on (one piece per part when the asset has fans), or the asset's one piece. The recipe
    /// hash is recomputed over the dressed pieces, so a changed idiom row moves every key that reads it. Pure.
    /// </summary>
    public static LayerForms Dress(LayerForms forms, DetailBuilder.DetailOut details)
    {
        ArgumentNullException.ThrowIfNull(forms);
        ArgumentNullException.ThrowIfNull(details);
        if (details.Parts.Count == 0 || forms.Pieces.Count == 0) return forms;
        var added = forms.Pieces.Select(_ => new List<KitForm>()).ToList();
        for (var i = 0; i < details.Parts.Count; i++)
        {
            var part = details.Parts[i];
            var idx = 0;
            if (forms.Pieces.Count > 1 && i < details.Instances.Count)
            {
                // Each instance's seated sample names its canonical part through its anchor; a part's piece is
                // <pieceId>/<part>. A detail with no matching piece goes with the first (it rides that asset all the same).
                var host = PartOfDetail(details, part);
                var at = host is null ? -1 : IndexOfPart(forms.Pieces, host);
                idx = at < 0 ? 0 : at;
            }
            added[idx].Add(BindForm(part, $"{forms.AssetId}.detail.{i}"));
        }
        var pieces = forms.Pieces.Select((p, i) => added[i].Count == 0 ? p : WithForms(p, p.Forms.Concat(added[i]).ToList())).ToList();
        return forms with { Pieces = pieces, RecipeHash = HashOf(BodyText(forms), pieces) };
    }

    /// <summary>The coverage a cop at a POINT stands on (see FormBuilder.PointCop): the cell <c>kinds.cop.point</c> gives
    /// on its foot blob (row FX-3: the cap's reach is a row, read by <see cref="StrataPlacer.PointCopCell"/>, the composer's
    /// own reader, so the two homes cannot drift), or null for a cop whose landmark is no TOE or a row that is missing
    /// (said in <paramref name="notices"/>). The builder cuts it and AssetField publishes its edges from it. With no
    /// <paramref name="cfg"/> there is no row to read, so there is no cell (never a built-in reach: G4).</summary>
    internal static List<CoverCell>? PointCopCells(LayerInstance a, GearLayersConfig? cfg = null, List<string>? notices = null)
    {
        if (a.Kind != "cop" || a.Cover.Count > 0) return null;
        var at = a.Params["region"] is JsonValue rv && rv.TryGetValue<string>(out var r) ? r : a.Profile.CrownAt;
        if (at is null || !at.StartsWith("TOE.", StringComparison.Ordinal)) return null;
        var side = at.Length > 4 ? at[4].ToString() : "R";
        var foot = $"foot.{(side == "X" ? (a.AssetId.EndsWith(".L", StringComparison.Ordinal) ? "L" : "R") : side)}";
        if (cfg is null)
        {
            notices?.Add($"[layers] {a.PieceId}: a point cop read with no layers config has no kinds.cop.point row, so no cell (G4)");
            return null;
        }
        return StrataPlacer.PointCopCell(foot, cfg, a.PieceId, notices) is { } cell ? [cell] : null;
    }

    // ---- shared piece plumbing ---------------------------------------------------------------------------------------

    /// <summary>Whether a call's selector names this edge: the class (<c>edge.lower</c> binds every lower edge, as
    /// DetailBuilder's own matcher reads it) or the edge's full name.</summary>
    private static bool EdgeCallBinds(string selector, DetailBuilder.FieldAnchor edge)
    {
        var r = DetailBuilder.Match(selector, [edge]);
        return r.Ok && r.Matched.Count > 0;
    }

    /// <summary>A DETAIL part (DetailBuilder's output, already in the bind frame with its rides and level mask) as a
    /// layered kit form, written by PieceBuilder as it is.</summary>
    internal static KitForm BindForm(JsonObject part, string fallbackId)
    {
        var json = (JsonObject)part.DeepClone();
        json[LayerGeometry.FrameKey] = LayerGeometry.BindFrame;
        var id = json["id"] is JsonValue iv && iv.TryGetValue<string>(out var s) ? s : fallbackId;
        json["id"] = id;
        var kind = json["kind"] is JsonValue kv && kv.TryGetValue<string>(out var k) ? k : "slab";
        var mass = json["fuse"] is JsonValue fv && fv.TryGetValue<string>(out var fu) ? fu == "mass" : false;
        return new KitForm { Kind = KitFormKind.Part, Json = json, Id = id, PartKind = kind, IsMass = mass };
    }

    /// <summary>The kit piece of a layered asset: the instance's surface, its visual slot (the composer's, else the
    /// equipment slot's default), its equipment slot and hide group; layer 0, so PieceBuilder reads no floor parameter
    /// (every thickness is already in the forms).</summary>
    internal static KitPiece MakePiece(LayerInstance a, string id, IReadOnlyList<KitForm> forms)
    {
        var visual = a.Params["slot"] is JsonValue sv && sv.TryGetValue<string>(out var vs) ? vs
                   : KitCatalog.DefaultSlot.TryGetValue(a.EquipSlot, out var ds) ? ds : "TORSO";
        return new KitPiece
        {
            Id = id, AuthoredId = id, Side = "", Slot = visual, Layer = 0, Surface = a.Surface, Group = a.Group,
            EquipSlot = a.EquipSlot, Parts = new JsonArray(forms.Select(f => (JsonNode)f.Json.DeepClone()).ToArray()), Forms = forms,
        };
    }

    private static KitPiece WithForms(KitPiece p, IReadOnlyList<KitForm> forms)
        => new()
        {
            Id = p.Id, AuthoredId = p.AuthoredId, Side = p.Side, Slot = p.Slot, Layer = p.Layer, Surface = p.Surface,
            Material = p.Material, Group = p.Group, FirstPerson = p.FirstPerson, Covers = p.Covers, EquipSlot = p.EquipSlot,
            Families = p.Families, Parts = new JsonArray(forms.Select(f => (JsonNode)f.Json.DeepClone()).ToArray()), Forms = forms,
            InvalidReason = p.InvalidReason, Race = p.Race, Swatch = p.Swatch,
        };

    private static string? PartOfDetail(DetailBuilder.DetailOut details, JsonObject part)
    {
        var id = part["id"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        if (id is null) return null;
        foreach (var inst in details.Instances)
            if (inst.Parts.Any(p => ReferenceEquals(p, part) || (p["id"] is JsonValue pv && pv.TryGetValue<string>(out var ps) && ps == id)))
                return inst.Anchor;
        return null;
    }

    private static int IndexOfPart(IReadOnlyList<KitPiece> pieces, string anchorOrPart)
    {
        for (var i = 0; i < pieces.Count; i++)
        {
            var slash = pieces[i].Id.LastIndexOf('/');
            if (slash >= 0 && anchorOrPart.Contains(pieces[i].Id[(slash + 1)..], StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    /// <summary>The body's identity line every asset recipe hash starts with (the forms are read against it).</summary>
    internal static string BodyText(LayerForms forms) => forms.Pieces.Count == 0 ? "" : forms.Pieces[0].Slot;

    /// <summary>THE ASSET RECIPE HASH (RA fix 16; see <see cref="LayerForms.RecipeHash"/>).</summary>
    internal static ulong HashOf(string bodyText, IReadOnlyList<KitPiece> pieces)
    {
        var sb = new StringBuilder(bodyText);
        foreach (var p in pieces)
        {
            sb.Append('\n').Append(p.Id).Append('|').Append(p.Surface).Append('|');
            foreach (var f in p.Forms) sb.Append(f.Json.ToJsonString()).Append(';');
        }
        return LookHash.Fnv1a64(sb.ToString());
    }

    /// <summary>The seats of a strap or a drape, resolved to canonical (part, s, theta); a seat that names nothing
    /// resolvable is one notice and is left out. Static since row FX-2, so the anchor field resolves a ribbon's
    /// <c>point.seat.&lt;k&gt;</c> (AssetField.Landmark) from the very list the builder lays the band through.</summary>
    internal static List<(string Part, double S, double Theta)> SeatsOf(LayerInstance a, GearLayersConfig cfg, PieceBuilder.BaseGeometry geo,
                                                                        List<string> notices)
    {
        var list = new List<(string, double, double)>();
        // The seats are read by the ROW'S SHAPE, never the kind word (row W2): a seat list, or a from/to pair (a drape's
        // two ends) when the row writes no list.
        var nodes = a.Params["seats"] as JsonArray;
        if (a.Params["seats"] is null && (a.Params["from"] is not null || a.Params["to"] is not null))
            nodes = new JsonArray(a.Params["from"]?.DeepClone(), a.Params["to"]?.DeepClone());
        foreach (var node in nodes ?? [])
        {
            if (node is JsonObject o && o["part"] is JsonValue pv && pv.TryGetValue<string>(out var p) && Num(o["s"]) is { } s)
            {
                list.Add((LayerGeometry.Sided(p, a.AssetId), s, Num(o["theta"]) ?? 0));
                continue;
            }
            if (node is not JsonValue v || !v.TryGetValue<string>(out var word))
            {
                notices.Add($"[layers] {a.PieceId}: a seat is a selector or {{part, s, theta}}; one is neither and is left out (D21)");
                continue;
            }
            word = LayerGeometry.Sided(word, a.AssetId);
            if (word.StartsWith("seam.side.", StringComparison.Ordinal))
            {
                // A strap ACROSS a side seam, at the flank's middle height: from 12 degrees in front of the seam to 12
                // behind it (the cuirass's flank straps join the front and back plates there).
                var right = word.EndsWith(".R", StringComparison.Ordinal);
                var th = right ? 90.0 : 270.0;
                var flank = cfg.Regions.TryGetValue(right ? "flank.R" : "flank.L", out var fr) ? (fr.Lo.Value + fr.Hi.Value) / 2 : 0.5;
                list.Add(("torso", flank, th - (right ? 12 : -12)));
                list.Add(("torso", flank, th + (right ? 12 : -12)));
                continue;
            }
            // A landmark path (NECKLINE, a SHOULDER-RIDGE, CENTRE-BACK, CENTRE-FRONT) or another asset's EDGE: the body
            // field's landmark (VAS 2.4 item 5: the builder holds no body fact; AssetField.PeopleField publishes it).
            if (AssetField.PeopleField.PathSeat(word, cfg, geo) is { } lm)
            {
                list.Add(lm);
                continue;
            }
            var sel = SelectorParser.ParseCover(word, out _);
            var cells = LayerCoverage.Compile([word], cfg, out var errors);
            if (sel is null || errors.Count > 0 || cells.Count == 0)
            {
                notices.Add($"[layers] {a.PieceId}: seat '{word}' resolves to no region (D21)");
                continue;
            }
            var c = cells[0];
            var sMid = double.IsFinite(c.S0) && double.IsFinite(c.S1) ? (c.S0 + c.S1) / 2 : 0;
            list.Add((c.Part, sMid, (c.Th0 + c.Th1) / 2));
        }
        return list;
    }

    // =================================================================================================================
    // The builder of one asset
    // =================================================================================================================

    /// <summary>One asset's build: the body it stands on, the thickness it reads, the forms it makes.</summary>
    private sealed class FormBuilder
    {
        private readonly LayerInstance _a;
        private readonly LayerPlacement _place;
        private readonly LayerBody _body;
        private readonly PeopleKit _kit;
        private readonly GearLayersConfig _cfg;
        private readonly RaceLayerFit? _fit;
        private readonly GearDetailsConfig? _details;
        private readonly PieceBuilder.BaseGeometry _geo;
        private readonly CanonMap _canon;
        private readonly LayerThickness _t;
        private readonly List<string> _notices = [];
        // One list of forms per part (an asset with fans is one piece per part); a key "" is the asset's own piece.
        private readonly List<(string Part, List<KitForm> Forms, bool Fans)> _groups = [];

        public FormBuilder(LayerInstance a, LayerPlacement place, LayerBody body, PeopleKit kit, GearLayersCatalog layers,
                           GearDetailsConfig? details)
        {
            _a = a;
            _place = place;
            _body = body;
            _kit = kit;
            _cfg = layers.Config;
            _fit = layers.FitsOff ? null : layers.Config.Fit.GetValueOrDefault(body.Race);
            _details = details;
            _geo = LayerGeometry.Base(kit, body.Race, body.Build, body.Head);
            _canon = LayerGeometry.Canon(kit, body.Race, body.Build, body.Head);
            _t = new LayerThickness(a, place);
        }

        private string Surface => _a.Surface;

        public void Build()
        {
            if (_a.Kind == GearLayers.PlaceholderKind)
            {
                _notices.Add($"[layers] {_a.PieceId}: a placeholder layer has no forms (the composer drew the marked band, D21)");
                return;
            }
            // ROW W2: the kind word is a ROW naming a path and a seat (LayerBuilder.RouteOf), never a switch on the word, so
            // a new kind of plate, band or cascade is a kinds row over a path that exists (VAS 2.1 amendment of
            // 2026-11-14). A kind whose row names no path, or a seat its path does not have, is loud and draws nothing.
            var route = RouteOf(_a.Kind, _cfg, out var miss);
            // ROW W8b: an asset may override its KIND's own default seat (lames defaults to span; "seat": "apron" asks
            // for the element field's apron mode instead, VS1b's tiles purpose) - exactly the same override shape
            // "flare" already has over its kind's flareMin/flareMax, never a new kind word. A word that is not one of
            // the route's OWN path's seats (PathSeats) is one load notice and the kind row's own seat is kept, never a
            // silent ignore.
            if (route is { } r0 && Str(_a.Params["seat"]) is { } seatWord)
            {
                if (PathSeats.TryGetValue(r0.Path, out var seats) && seats.Contains(seatWord, StringComparer.Ordinal))
                    route = r0 with { Seat = seatWord };
                else
                    _notices.Add($"[layers] {_a.PieceId}: seat '{seatWord}' is not one of the {r0.Path} path's seats ({string.Join(", ", seats ?? [])}); kinds.{_a.Kind}.seat ('{r0.Seat}') is used instead (D21)");
            }
            switch (route?.Path, route?.Seat)
            {
                case ("conformal", "cover"):
                    Conformal(_a.Cover);
                    break;
                case ("conformal", "region"):
                    // A cop: its region compiled to coverage is a conformal patch; a landmark with no coverage (TOE.X) is
                    // the point cop on its foot blob.
                    if (_a.Cover.Count > 0) Conformal(_a.Cover);
                    else PointCop();
                    break;
                case ("conformal", "blob" or "bucket" or "cone" or "sallet"):
                    // Row D3b: all four seats build the SAME blob path (ConformalLayer.KeptSeats keeps every one of them
                    // off ConformalLayer.Build); only the shape word, resolved here from the kind's own default or this
                    // asset's override exactly as every other PathSeats entry is, picks the exponent HeadShell builds with.
                    HeadShell(route!.Value.Seat);
                    break;
                case ("conformal", "ring"):
                    Band();
                    break;
                case ("echo", "span"):
                    Lames();
                    break;
                case ("echo", "hanger"):
                    Hang();
                    break;
                case ("echo", "apron"):
                    Apron();
                    break;
                case ("ribbon", "seats"):
                    Strap();
                    break;
                case ("paint", _):
                    // Row W3: the paint path builds NO form (PROPOSAL 3.2 step 2, the fourth primitive). The base suit is
                    // colour on the body beneath, painted at assembly (LookAssembler.SuitPaint) inside its coverage trimmed
                    // by the race's keep-outs, so it adds 0 vertices here and 0 to every stack (StrataPlacer.Stack). The
                    // kinds row routes it here like any other kind; a paint row carries no parts or children (a load
                    // error in GearLayersConfig), so there is nothing to recurse into either.
                    return;
                default:
                    _notices.Add($"[layers] {_a.PieceId}: {miss ?? $"layer kind '{_a.Kind}' routes to {route?.Path}/{route?.Seat}, which no builder takes"}; nothing is drawn for it (D21)");
                    break;
            }
            Children();
        }

        public LayerForms Result()
        {
            var pieces = new List<KitPiece>();
            var split = _groups.Any(g => g.Fans) && _groups.Count > 1;
            if (split)
            {
                foreach (var (part, forms, _) in _groups)
                    if (forms.Count > 0) pieces.Add(MakePiece(_a, $"{_a.PieceId}/{part}", forms));
            }
            else
            {
                var all = _groups.SelectMany(g => g.Forms).ToList();
                if (all.Count > 0) pieces.Add(MakePiece(_a, _a.PieceId, all));
            }
            var bodyText = $"{_body.Race}|{_body.Build}|{_body.Head}";
            return new LayerForms(_a.AssetId, pieces, HashOf(bodyText, pieces), _notices);
        }

        private List<KitForm> Group(string part, bool fans = false)
        {
            for (var i = 0; i < _groups.Count; i++)
                if (_groups[i].Part == part)
                {
                    if (fans && !_groups[i].Fans) _groups[i] = (_groups[i].Part, _groups[i].Forms, true);
                    return _groups[i].Forms;
                }
            var list = new List<KitForm>();
            _groups.Add((part, list, fans));
            return list;
        }

        // ---- shell, patch, cop: the conformal forms ------------------------------------------------------------------

        /// <summary>
        /// The conformal kinds (spec 3.8.3): per covered part, one SH over the part's covered span whose t keys are the
        /// asset's effective t round the section at each station (its minimum: the round shell) and whose theta keys are
        /// the rest (D174: a robe stands at the plate's height in front and at its own delta behind); every theta sector
        /// of the span the coverage leaves open is carved by a subtract fan; a blob is shelled whole and carved the same
        /// way about its vertical axis.
        /// </summary>
        private void Conformal(IReadOnlyList<CoverCell> cover)
        {
            var parts = PartsOf(cover).ToList();
            foreach (var part in parts)
            {
                // A shellWith companion (D110: the deltoid with the arm, the trapezius with the torso) of a part this
                // asset shells is shelled WITH that part by PieceBuilder's own rule (its companions, the shell's largest
                // t), so it is not shelled a second time here. ROW W2: that rule carries a companion only when the host's
                // shell is a LOFT whose span reaches the companion's root (PieceBuilder.ShellCompanions), so a do that
                // covers the chest and the traps but stops its torso at the chest's top used to lose the traps with no
                // word (the silent skip PLAN review4 2.1 names). Now the skip is taken only where PieceBuilder draws the
                // companion as one continuous plate with its host; anywhere else it is one notice (VAS 2.1: a plate
                // across parts is a coverage rule, and a companion it cannot cover gives a notice).
                if (LayerGeometry.CompanionOf(_kit, _body.Race, part) is { } host && parts.Contains(host, StringComparer.Ordinal))
                {
                    if (CompanionShelledWith(host, part, cover) is { } why) _notices.Add($"[layers] {_a.PieceId}: {why}");
                    continue;
                }
                var cells = LayerGeometry.OnPart(_geo, cover.Where(c => c.Part == part));
                if (!_geo.Parts.TryGetValue(part, out var def))
                {
                    _notices.Add($"[layers] {_a.PieceId}: covers '{part}', which the body has no part for; that cell is not built (D21)");
                    continue;
                }
                if (def is LoftDef) LoftShell(part, cells);
                else if (def is BlobDef) BlobShell(part, cells);
                else _notices.Add($"[layers] {_a.PieceId}: '{part}' is neither a loft nor a blob; a shell cannot follow it (D21)");
            }
        }

        /// <summary>
        /// PieceBuilder's D110 reach (<c>PieceBuilder.CompanionReach</c>, private there): how far, in arc fraction of the
        /// shelled loft, a span end may stop short of a companion's root and still carry it. One number in two files, so
        /// <c>LayerRoutingTests.TheCompanionReachIsPieceBuildersOwn</c> reads both and is red when they differ.
        /// </summary>
        internal const double CompanionReach = 0.05;

        /// <summary>
        /// Null when PieceBuilder shells <paramref name="companion"/> with its covered <paramref name="host"/> as one
        /// continuous plate (D110: the host's shell is a loft whose covered span, in body s, reaches the companion's root
        /// within <see cref="CompanionReach"/>); else the notice that says the companion is not drawn and why. The span is
        /// the one LoftShell builds (the host's finite cover ends, clamped to [0, 1]), carried to body s as PieceBuilder
        /// carries it (LayerGeometry.BodyS), and the root is PieceBuilder's own (BaseGeometry.RootSOn).
        /// </summary>
        private string? CompanionShelledWith(string host, string companion, IReadOnlyList<CoverCell> cover)
        {
            if (!_geo.Parts.TryGetValue(host, out var hd) || hd is not LoftDef || !_geo.Parts.ContainsKey(companion))
                return $"covers '{companion}', the shellWith companion of '{host}', which is not a loft: D110 shells a companion only with a loft host, so '{companion}' is not drawn (cover it without its host, or give the host a loft)";
            var finite = LayerGeometry.OnPart(_geo, cover.Where(c => c.Part == host)).SelectMany(c => new[] { c.S0, c.S1 }).Where(double.IsFinite).ToList();
            // LoftShell builds no shell over a host with no finite cover end, so nothing could carry the companion either.
            if (finite.Count == 0)
                return $"covers '{companion}', the shellWith companion of '{host}', whose cover has no finite span, so no {host} shell carries '{companion}' and it is not drawn";
            var s0 = Math.Max(0, finite.Min());
            var s1 = Math.Min(1, finite.Max());
            var b0 = LayerGeometry.BodyS(_canon, host, s0);
            var b1 = LayerGeometry.BodyS(_canon, host, s1);
            var root = _geo.RootSOn(host, companion);
            if (root >= b0 - CompanionReach && root <= b1 + CompanionReach) return null;
            return string.Create(CultureInfo.InvariantCulture,
                $"covers '{companion}', the shellWith companion of '{host}', but its {host} cover spans body s {b0:0.###}-{b1:0.###}, short of the companion's root at s {root:0.###} by more than {CompanionReach:0.##}: D110 shells a companion only with a host span that reaches its root, so '{companion}' is not drawn. Cover {host} up to its root for one continuous plate (VAS 2.1: a plate across parts is a coverage rule)");
        }

        private void LoftShell(string part, IReadOnlyList<CoverCell> cells)
        {
            var finite = cells.SelectMany(c => new[] { c.S0, c.S1 }).Where(double.IsFinite).ToList();
            if (finite.Count == 0) return;
            var s0 = Math.Max(0, finite.Min());
            var s1 = Math.Min(1, finite.Max());
            if (s1 - s0 < 1e-6) return;
            // The race's keep-outs (spec 3.8.16, K2) trim the coverage on this part; the span stays the authored one, so a
            // trimmed region is an opening the fans cut, never a shorter shell that would move the asset's rim.
            cells = LayerKeepOuts.Trim(_a, part, cells, _fit, _cfg, _geo, _canon, _notices, _kit, _body.Race);
            var stations = StationsOn(part, s0, s1);
            var thetas = LayerThickness.Thetas(_cfg);
            var tKeys = new JsonArray();
            var keys = new List<(double S, double V)>();
            var thetaT = new JsonArray();
            var varies = false;
            foreach (var s in stations)
            {
                var ts = thetas.Select(th => _t.At(part, s, th)).ToList();
                var tb = ts.Min();
                keys.Add((s, tb));
                tKeys.Add(new JsonArray(R6(s), R6(tb)));
                var dts = new JsonArray();
                for (var k = 0; k < thetas.Count; k++)
                {
                    var dt = ts[k] - tb;
                    if (dt > ThetaKeyFloor) varies = true;
                    dts.Add(new JsonArray(R6(thetas[k]), R6(dt)));
                }
                thetaT.Add(new JsonArray(R6(s), dts));
            }
            var loft = (LoftDef)_geo.Parts[part];
            var caps = new JsonArray(s0 <= 1e-6 ? Cap(loft.CapStart) : Cap(CapKind.Flat), s1 >= 1 - 1e-6 ? Cap(loft.CapEnd) : Cap(CapKind.Flat));
            var shellId = $"{_a.PieceId}.{part}";
            var holes = Holes(part, cells, s0, s1);
            var masks = MaskGroups(holes);
            var forms = Group(part, holes.Count > 0);
            foreach (var (letters, made) in masks)
            {
                var id = masks.Count == 1 ? shellId : $"{shellId}.{(letters.Length == 0 ? "all" : letters)}";
                var json = new JsonObject
                {
                    ["form"] = "shell", ["id"] = id, ["base"] = part, ["span"] = new JsonArray(R6(s0), R6(s1)), ["t"] = tKeys.DeepClone(),
                    ["caps"] = caps.DeepClone(),
                };
                if (varies) json["thetaT"] = thetaT.DeepClone();
                if (masks.Count > 1) json["lods"] = letters;
                var unmade = holes.Where(h => !made.Contains(h)).ToList();
                if (unmade.Count > 0)
                {
                    // Row W3 (request AR2a-1 closed): the opening is painted in the gap surface (the base suit), which
                    // the piece builder bakes from the colour model, so it needs no notice: it is the built answer.
                    json["regions"] = GapPaint(part, unmade, s0, s1);
                }
                forms.Add(new KitForm
                {
                    Kind = KitFormKind.Shell, Json = json, Id = id, Base = part, S0 = s0, S1 = s1, Keys = keys, IsMass = true,
                });
                foreach (var h in made) forms.AddRange(Fan(part, h, id, masks.Count > 1 ? letters : null));
            }
        }

        /// <summary>A theta key under this (half the three decimals the Param carries) is the round shell's own t.</summary>
        private const double ThetaKeyFloor = 0.0005;

        /// <summary>The s of every t key on a part's span: the placement's stations there (the ones the theta keys were
        /// written at), else every <c>layering.sector.spanStep</c> plus each cover-cell end and each keyed thickness
        /// (deltaKeys, relief, shape), so a relief's peak is a key, never a chord across it; the span's ends always.</summary>
        private List<double> StationsOn(string part, double s0, double s1)
        {
            var set = new SortedSet<double> { R9(s0), R9(s1) };
            var given = _place.Stations.Where(st => st.Part == part && st.S > s0 - 1e-9 && st.S < s1 + 1e-9).Select(st => R9(st.S)).ToList();
            if (given.Count > 0)
            {
                foreach (var s in given) set.Add(s);
                return set.ToList();
            }
            var step = _cfg.Layering.Sector.SpanStep;
            if (step > 0)
                for (var k = 1; s0 + k * step < s1 - 1e-9; k++) set.Add(R9(s0 + k * step));
            foreach (var c in _a.Cover.Where(c => c.Part == part))
                foreach (var s in new[] { c.S0, c.S1 })
                    if (double.IsFinite(s) && s > s0 && s < s1) set.Add(R9(s));
            var p = _a.Profile;
            IEnumerable<double> profile = (p.DeltaKeys.TryGetValue(part, out var dk) ? dk.Select(k => k.S) : [])
                .Concat(p.Relief.TryGetValue(part, out var rel) ? rel.Values.SelectMany(v => v.Select(k => k.S)) : [])
                .Concat(part == ShapePart ? p.Shape.Select(k => k.S) : []);
            foreach (var s in profile)
                if (s > s0 && s < s1) set.Add(R9(s));
            return set.ToList();
        }

        /// <summary>The part a patch's t_shape is keyed on (spec 3.8.19.2: the cuirass's V is the torso's).</summary>
        private const string ShapePart = "torso";

        /// <summary>
        /// A blob shell (spec 3.8.3: a companion's whole blob, a glove's hand, a boot's foot): the blob grown by the
        /// asset's largest t over the blob (a blob carries one t, so the largest is the one that stands over all of what
        /// is under it), carved about its vertical axis where the coverage leaves a sector or band open.
        /// </summary>
        private void BlobShell(string part, IReadOnlyList<CoverCell> cells)
        {
            var t = BlobT(part, cells);
            var id = $"{_a.PieceId}.{part}";
            var json = new JsonObject { ["form"] = "shell", ["id"] = id, ["base"] = part, ["t"] = new JsonArray(new JsonArray(0.0, R6(t))) };
            var holes = BlobHoles(part, cells);
            var forms = Group(part, holes.Count > 0);
            forms.Add(new KitForm { Kind = KitFormKind.Shell, Json = json, Id = id, Base = part, Keys = [(0, t)], IsMass = true });
            foreach (var h in holes) forms.AddRange(Fan(part, h, id, null));
        }

        private double BlobT(string part, IReadOnlyList<CoverCell> cells)
        {
            var thetas = LayerThickness.Thetas(_cfg);
            var ss = _place.Stations.Where(st => st.Part == part).Select(st => st.S).DefaultIfEmpty(0).ToList();
            var best = 0.0;
            foreach (var s in ss)
                foreach (var th in thetas)
                    best = Math.Max(best, _t.At(part, s, th));
            return best;
        }

        /// <summary>
        /// A cop at a POINT (spec 3.8.3: <c>TOE.X</c>, <c>TOE.X.k</c>): the composer compiles no coverage for a landmark,
        /// so the cop covers the cell kinds.cop.point gives on its foot blob (row FX-3: the toe box, sole to top) and is
        /// domed by its crown there: a patch over the blob, carved to that sector like any blob shell. Its thickness reads
        /// the placement's stations on the foot (request AR/2: the composer gives a POINT cop its coverage, and the writer
        /// its stations); with none it is built over bare skin and says so.
        /// </summary>
        private void PointCop()
        {
            if (PointCopCells(_a, _cfg, _notices) is not { } cells || !_geo.Parts.TryGetValue(cells[0].Part, out var def) || def is not BlobDef)
            {
                _notices.Add($"[layers] {_a.PieceId}: a cop with no coverage and no TOE landmark on a foot blob has no place to stand (D21)");
                return;
            }
            var foot = cells[0].Part;
            if (!_t.Stated(foot))
                _notices.Add($"[layers] {_a.PieceId}: a POINT cop has no coverage from the composer and no station; its toe cap is built over bare skin (request AR/2)");
            var t = BlobT(foot, cells) + _a.Profile.Crown;
            var id = $"{_a.PieceId}.{foot}";
            var json = new JsonObject { ["form"] = "shell", ["id"] = id, ["base"] = foot, ["t"] = new JsonArray(new JsonArray(0.0, R6(t))) };
            var holes = BlobHoles(foot, cells);
            var forms = Group(foot, holes.Count > 0);
            forms.Add(new KitForm { Kind = KitFormKind.Shell, Json = json, Id = id, Base = foot, Keys = [(0, t)], IsMass = true });
            foreach (var h in holes) forms.AddRange(Fan(foot, h, id, null));
        }

        // ---- the head shell ----------------------------------------------------------------------------------------------

        /// <summary>
        /// A head shell (spec 3.8.3): on its blob (the head, a hand, a foot), the blob grown by its t over what is under it,
        /// or by its <c>size</c> (<c>R+(dx,dy,dz)</c>, a bucket whose volume is not a stack: the great helm, the deep cowl,
        /// the gauntlet), its crown lifted by <c>raise</c>; every opening named in <c>cut</c> and every region the coverage
        /// leaves open carved by a fan about the blob's axis; every other covered part (the jaw companion, the nape, the
        /// throat of a hood, the cuff of a glove) shelled conformally beside it.
        /// <para>ROW D3b, THE SHAPE T-FIELD: <paramref name="seat"/> is the resolved seat Build already read off this
        /// asset's own "seat" override or the kind's default ("blob", unchanged). It never touches the radii or centre
        /// above (AR3-6's own call: a SHAPE parameter, not a bigger bucket) - only the exponent the blob's JSON ships with,
        /// via <see cref="ConformalLayer.HeadShapeExponent"/>, which the SAME superquadric mesher every blob already reads
        /// (BodyGeometry.BlobPart) turns into a flatter crown and straighter sides at bucket's e, or keeps round at blob's.
        /// </para>
        /// </summary>
        private void HeadShell(string seat = ConformalLayer.RoundSeat)
        {
            var blobs = _a.Cover.Where(c => c.Blob).Select(c => c.Part).Distinct(StringComparer.Ordinal).ToList();
            var host = blobs.FirstOrDefault(p => _geo.Parts.TryGetValue(p, out var d) && d is BlobDef);
            if (host is null)
            {
                // A head shell worn "down" (the cowl laid on the shoulders) covers parts, not a blob: it is a drape of the
                // conformal kind, delta and standoff its row's (spec 3.8.3).
                Conformal(_a.Cover);
                return;
            }
            var blob = (BlobDef)_geo.Parts[host];
            var cells = _a.Cover.Where(c => c.Part == host).ToList();
            var t = BlobT(host, cells);
            var radii = blob.Radii + new Vector3((float)t, (float)t, (float)t);
            if (_a.Profile.Size is { } size)
            {
                var g = _canon.IsIdentity ? 1.0 : _canon.GearScale;
                var r = new Vector3((float)(blob.Radii.X + size.Dx * g), (float)(blob.Radii.Y + size.Dy * g), (float)(blob.Radii.Z + size.Dz * g));
                radii = new Vector3(Math.Max(radii.X, r.X), Math.Max(radii.Y, r.Y), Math.Max(radii.Z, r.Z));
            }
            var raise = Num(_a.Params["raise"]) ?? 0;
            var centre = blob.Center + new Vector3(0, (float)(raise / 2), 0);
            radii = new Vector3(radii.X, (float)Math.Max(0.004, radii.Y + raise / 2), radii.Z);
            var id = $"{_a.PieceId}.{host}";
            // Row D3b: the shape t-field is this one exponent, read off kinds.<kind>.shapes.<seat> when the asset asked
            // for a named shape, else the host blob's own (today's byte-identical default). Nothing else here changes:
            // same radii, same centre, same rim and cut - a shape is a read, never a bigger bucket (AR3-6).
            var e = ConformalLayer.HeadShapeExponent(seat, blob.E, _cfg.Kinds.GetValueOrDefault(_a.Kind), _a.PieceId, _notices);
            var json = new JsonObject
            {
                ["id"] = id, ["kind"] = "blob", ["center"] = V(centre), ["radii"] = V(radii), ["e"] = R6(e),
                ["rot"] = Euler(blob.Rot), ["rides"] = blob.Rides, ["fuse"] = "mass", ["swatch"] = Surface,
                [LayerGeometry.FrameKey] = LayerGeometry.BindFrame,
            };
            var holes = BlobHoles(host, cells);
            foreach (var word in Words(_a.Params["cut"]))
                if (_cfg.Regions.TryGetValue(word, out var region) && region.Blob && region.Host == host)
                    holes.Add(HoleOfRegion(region));
                else _notices.Add($"[layers] {_a.PieceId}: cut '{word}' names no region of '{host}'; nothing is cut (D21)");
            var forms = Group(host, holes.Count > 0);
            forms.Add(new KitForm { Kind = KitFormKind.Part, Json = json, Id = id, PartKind = "blob", IsMass = true });
            foreach (var h in Distinct(holes)) forms.AddRange(Fan(host, h, id, null, centre, radii));
            Conformal(_a.Cover.Where(c => c.Part != host).ToList());
        }

        // ---- lames ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// A lame stack (spec 3.8.3): the count law's n lames (n1 at tier 1, more with tier: D120 adds lames, never
        /// thickness) down the span, each overlapping the next by <c>overlap</c> of its height, ALL at one base t (t_out
        /// plus delta, the station keys), each a solid shell from the body out (its flat lower cap is a sealed wall, never an
        /// air gap) whose lower edge flares out by <c>flare</c> (0.011-0.020) over the top of the lame below, which tucks
        /// under it. The stack's outer reach is base + flare whatever n is (R3b). On a blob (the back of a hand, the top of a
        /// foot) each lame is a curved plate across its arc, rooted on the blob.
        /// <para>ROW W8b, THE AXIS ROW: this is the field's <c>axis: down</c> read (the one this method always had). An
        /// <c>axis: around</c> row (<see cref="AxisOf"/>) takes the field's OTHER read instead - n elements side by side
        /// round the host's circumference, each spanning the field's whole [s0, s1] (VS1b's "splints" purpose: "tube
        /// elements laid along a limb" - laid ALONG the limb's length, spread AROUND its girth) - built by
        /// <see cref="RingElement"/>, never by the height-stacked loop below. A mutation that deletes the branch (so an
        /// around-axis row is laid down s like today) is exactly the defect the element field's own mutation test
        /// (row W8b) must catch red.</para>
        /// </summary>
        private void Lames()
        {
            if (_a.Params["span"] is not JsonArray span || span.Count != 5 || span[0] is not JsonValue pv || !pv.TryGetValue<string>(out var part0))
            {
                _notices.Add($"[layers] {_a.PieceId}: a lame stack needs span [part, s0, s1, theta0, theta1] (spec 3.8.3); nothing is drawn (D21)");
                return;
            }
            var part = LayerGeometry.Sided(part0, _a.AssetId);
            var s0 = Num(span[1]) ?? 0;
            var s1 = Num(span[2]) ?? 1;
            var th0 = Num(span[3]) ?? 0;
            var th1 = Num(span[4]) ?? 360;
            var n1 = (int)Math.Round(Num(_a.Params["n1"]) ?? 1);
            var n = _details is null ? n1 : TierQuality.Count(n1, _a.Tier, _details);
            if (_details is null && _a.Tier > 1)
                _notices.Add($"[layers] {_a.PieceId}: no detail library, so the lame count is its tier-1 {n1} (the count law needs it, D120)");
            n = Math.Max(1, n);
            var kinds = _cfg.Kinds.TryGetValue("lames", out var kr) ? kr : null;
            if (!_geo.Parts.TryGetValue(part, out var def))
            {
                _notices.Add($"[layers] {_a.PieceId}: lames on '{part}', which the body has no part for (D21)");
                return;
            }
            // A lame stack that meshes nothing is a notice naming the piece, never a silent empty mesh (G4, the
            // 2026-09-18 audit's "every finding was a SILENT PLAUSIBLE DEFAULT"): a span with no length is exactly
            // the geometry every lame below would be built on, so it is caught once here, before the loop, rather
            // than once per k.
            if (!(s1 > s0))
            {
                _notices.Add($"[layers] {_a.PieceId}: a lame stack's span has no length ({Fmt(s0)} to {Fmt(s1)}); nothing is drawn (D21)");
                return;
            }
            var axis = AxisOf(kinds);
            if (axis == "around")
            {
                RingField(part, def, s0, s1, th0, th1, n, kinds, SectionOf(kinds, "bowed"));
                return;
            }
            var overlap = Num(_a.Params["overlap"]) ?? Num(kinds?["overlap"]) ?? 0.35;
            var flareMin = Num(kinds?["flareMin"]) ?? 0.011;
            var flareMax = Num(kinds?["flareMax"]) ?? 0.020;
            var flare = Math.Clamp(Num(_a.Params["flare"]) ?? flareMin, flareMin, flareMax);
            var h = (s1 - s0) / (n - (n - 1) * overlap);
            var down = LayerGeometry.HangsTowardPlusS(_geo, part, (s0 + s1) / 2);
            for (var k = 0; k < n; k++)
            {
                // Lame 0 is the top one (next to the hanger); lame k+1 tucks under lame k's lower edge.
                var top = down ? s0 + k * h * (1 - overlap) : s1 - k * h * (1 - overlap);
                var bottom = down ? top + h : top - h;
                var (la, lb) = (Math.Min(top, bottom), Math.Max(top, bottom));
                if (def is LoftDef) LoftLame(part, k, la, lb, down, th0, th1, flare);
                else BlobLame(part, k, la, lb, th0, th1, flare);
            }
        }

        /// <summary>The element field's AXIS row (row W8b; <see cref="GearGrammar.ElementAxes"/>): an asset's own
        /// override, else the kind row's default, else "down" (today's one read, kept so every shipped lame stack is
        /// unchanged). A word neither has is one load notice, "down" used - never a silent fall-back chosen by the kind
        /// word (the 2026-09-18 audit's SILENT PLAUSIBLE DEFAULT).</summary>
        private string AxisOf(JsonObject? kinds)
        {
            var word = Str(_a.Params["axis"]) ?? Str(kinds?["axis"]) ?? "down";
            if (GearGrammar.IndexOf(GearGrammar.ElementAxes, word) >= 0) return word;
            _notices.Add($"[layers] {_a.PieceId}: axis '{word}' is not one of the element field's axes ({string.Join(", ", GearGrammar.ElementAxes)}); 'down' is used (D21)");
            return "down";
        }

        /// <summary>The element field's SECTION row (row W8b; <see cref="GearGrammar.ElementSections"/>), the same way
        /// as <see cref="AxisOf"/> but with its own fallback word (lames: "bowed"; tiles: also "bowed", VS1b's thigh
        /// apron).</summary>
        private string SectionOf(JsonObject? kinds, string fallback)
        {
            var word = Str(_a.Params["section"]) ?? Str(kinds?["section"]) ?? fallback;
            if (GearGrammar.IndexOf(GearGrammar.ElementSections, word) >= 0) return word;
            _notices.Add($"[layers] {_a.PieceId}: section '{word}' is not one of the element field's sections ({string.Join(", ", GearGrammar.ElementSections)}); '{fallback}' is used (D21)");
            return fallback;
        }

        private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        /// <summary>
        /// THE AROUND AXIS (row W8b, VS1b's "splints" purpose): n elements laid side by side round
        /// <paramref name="part"/>'s circumference within [<paramref name="th0"/>, <paramref name="th1"/>] (the FULL
        /// round where that span is 360, a closed tube), each spanning the WHOLE field height [<paramref name="s0"/>,
        /// <paramref name="s1"/>] rather than its own height band - the splint "laid along" the limb's length. A
        /// <c>gap</c> row (degrees, kind default or asset override, never negative) opens a real slot between every
        /// pair of neighbours (and, on a closed ring, between the last and the first): one notice and nothing drawn
        /// where the elements and their gaps do not fit the arc, rather than a degenerate zero-width element.
        /// </summary>
        private void RingField(string part, PartDef def, double s0, double s1, double th0, double th1, int n, JsonObject? kinds, string section)
        {
            if (def is not LoftDef)
            {
                _notices.Add($"[layers] {_a.PieceId}: an around-axis element field needs a loft host; '{part}' is not one, so it is not built on a blob yet (D21)");
                return;
            }
            var gap = Math.Max(0, Num(_a.Params["gap"]) ?? Num(kinds?["gap"]) ?? 0);
            var arc = th1 - th0;
            var full = arc >= 360 - 1e-9;
            var gaps = n <= 1 ? 0 : full ? n : n - 1;
            var each = (arc - gaps * gap) / n;
            if (!(each > 1e-6))
            {
                _notices.Add($"[layers] {_a.PieceId}: {n} around-axis elements with a {gap:0.##} degree gap each do not fit {arc:0.##} degrees; nothing is drawn (D21)");
                return;
            }
            for (var k = 0; k < n; k++)
            {
                var thA = th0 + k * (each + gap);
                // "lame" in the suffix (never just "ring<k>"): AssetField.FormShape reads a shell's own id for that
                // substring to find the lames it must publish edges for (request S2.W8b-1: its reader assumes a
                // height band per element, so an around-axis stack's n identical [s0,s1] publish n coincident edges
                // rather than n distinct ones - harmless here, nothing hangs off them, but left for whoever owns
                // AssetField.cs to widen).
                RingElement(part, $"lame.ring{k}", s0, s1, thA, thA + each, section);
            }
        }

        /// <summary>
        /// ONE element of the around axis or the apron grid (row W8b): a full shell across [<paramref name="la"/>,
        /// <paramref name="lb"/>] at ONE base t (the largest effective t over that height and arc, R3b, exactly as
        /// <see cref="LoftLame"/> reads it, so an around-axis stack and a down-axis stack never differ in thickness for
        /// the same placement), restricted to [<paramref name="thA"/>, <paramref name="thB"/>] by a Fan complement cut
        /// UNLESS that is already the full round (a closed tube, VS1b's "tube" section: no cut at all, so it shares the
        /// part's one group with any other full-round element there). <paramref name="section"/> is recorded on the
        /// form (<c>["section"]</c>) for the finishing pass and the detail ladder (W9, W10) to read; it moves no vertex
        /// here (PROPOSAL 3.3: a splint's round read is the finishing pass's own normal and bevel). The Fan's complement
        /// is forced (Narrow = +infinity, as <see cref="LoftLame"/>'s own cut is): the GAP it opens is never a magenta
        /// miss or a new mesh of its own, because the base suit under every rigid layer already paints the body right
        /// there (row W3), so "no geometry" is what a real cut here already gives, not an extra case to build.
        /// </summary>
        private void RingElement(string part, string idSuffix, double la, double lb, double thA, double thB, string section)
        {
            var thetas = LayerThickness.Thetas(_cfg);
            var tb = new[] { la, (la + lb) / 2, lb }.SelectMany(s => thetas.Where(th => LayerGeometry.ArcContains(thA, thB, th)).Select(th => _t.At(part, s, th))).DefaultIfEmpty(_a.Delta).Max();
            var tKeys = new JsonArray(new JsonArray(R6(la), R6(tb)), new JsonArray(R6(lb), R6(tb)));
            var keys = new List<(double, double)> { (la, tb), (lb, tb) };
            var id = $"{_a.PieceId}.{idSuffix}";
            var json = new JsonObject
            {
                ["form"] = "shell", ["id"] = id, ["base"] = part, ["span"] = new JsonArray(R6(la), R6(lb)), ["t"] = tKeys,
                ["caps"] = new JsonArray(Cap(CapKind.Flat), Cap(CapKind.Flat)), ["section"] = section,
            };
            var full = thB - thA >= 360 - 1e-9;
            var groupKey = full ? part : $"{part}#{idSuffix}";
            var forms = Group(groupKey, !full);
            forms.Add(new KitForm { Kind = KitFormKind.Shell, Json = json, Id = id, Base = part, S0 = la, S1 = lb, Keys = keys, IsMass = true });
            if (!full)
                forms.AddRange(Fan(part, new Hole(la - 0.002, lb + 0.002, thB, thA + 360, double.PositiveInfinity), id, null));
        }

        // ---- the apron seat ------------------------------------------------------------------------------------------

        /// <summary>
        /// THE APRON SEAT (row W8b, VS1b's "tiles" purpose: "small elements tiled on a face"): a grid of
        /// <see cref="RingElement"/> plates over a face rather than a stack down a span (<see cref="Lames"/>) or a hang
        /// off an edge (<see cref="Hang"/>) - the same echo primitive, never a new one. The field's own <c>span</c>
        /// [part, s0, s1, theta0, theta1] is the face rectangle; <c>n1</c> (the count law lames already has, D120) is
        /// its ROW count down the span; <c>cols</c> is its column count round the arc (not tier-scaled: a face's width
        /// is the content author's own choice, PLAN review4 2.1); <c>gap</c> (degrees) opens a real slot between
        /// columns exactly as the around axis's does, <c>gapS</c> (a fraction of the field's own span) between rows.
        /// </summary>
        private void Apron()
        {
            if (_a.Params["span"] is not JsonArray span || span.Count != 5 || span[0] is not JsonValue pv || !pv.TryGetValue<string>(out var part0))
            {
                _notices.Add($"[layers] {_a.PieceId}: an apron needs span [part, s0, s1, theta0, theta1] (the element field's apron seat, row W8b); nothing is drawn (D21)");
                return;
            }
            var part = LayerGeometry.Sided(part0, _a.AssetId);
            if (!_geo.Parts.TryGetValue(part, out var def) || def is not LoftDef)
            {
                _notices.Add($"[layers] {_a.PieceId}: an apron needs a loft host; '{part}' is not one, so it is not built on a blob yet (D21)");
                return;
            }
            var s0 = Num(span[1]) ?? 0;
            var s1 = Num(span[2]) ?? 1;
            var th0 = Num(span[3]) ?? 0;
            var th1 = Num(span[4]) ?? 360;
            var n1 = (int)Math.Round(Num(_a.Params["n1"]) ?? 1);
            var rows = Math.Max(1, _details is null ? n1 : TierQuality.Count(n1, _a.Tier, _details));
            var cols = Math.Max(1, (int)Math.Round(Num(_a.Params["cols"]) ?? 1));
            // row W8b: the apron seat is an override of its own kind's row (lames today), never a "tiles" row of its
            // own - so its gap/gapS/section defaults are read from THAT kind, by _a.Kind, like RingField's are.
            var kinds = _cfg.Kinds.TryGetValue(_a.Kind, out var kr) ? kr : null;
            var gap = Math.Max(0, Num(_a.Params["gap"]) ?? Num(kinds?["gap"]) ?? 0);
            var gapS = Math.Max(0, Num(_a.Params["gapS"]) ?? Num(kinds?["gapS"]) ?? 0);
            var section = SectionOf(kinds, "bowed");
            var rowH = ((s1 - s0) - (rows - 1) * gapS) / rows;
            var arc = th1 - th0;
            var colW = (arc - (cols - 1) * gap) / cols;
            if (!(rowH > 1e-6) || !(colW > 1e-6))
            {
                _notices.Add($"[layers] {_a.PieceId}: {rows} rows by {cols} columns of tiles do not fit their gaps in this span; nothing is drawn (D21)");
                return;
            }
            for (var ri = 0; ri < rows; ri++)
            {
                var la = s0 + ri * (rowH + gapS);
                var lb = la + rowH;
                for (var ci = 0; ci < cols; ci++)
                {
                    var thA = th0 + ci * (colW + gap);
                    RingElement(part, $"lame.tile{ri}.{ci}", la, lb, thA, thA + colW, section);
                }
            }
        }

        private void LoftLame(string part, int k, double la, double lb, bool down, double th0, double th1, double flare)
        {
            var loft = (LoftDef)_geo.Parts[part];
            var thetas = LayerThickness.Thetas(_cfg);
            // ONE base t for the whole stack (R3b): the largest effective t over the stack's span and arc at its stations.
            var tb = new[] { la, (la + lb) / 2, lb }.SelectMany(s => thetas.Where(th => LayerGeometry.ArcContains(th0, th1, th)).Select(th => _t.At(part, s, th))).DefaultIfEmpty(_a.Delta).Max();
            var tKeys = new JsonArray(new JsonArray(R6(la), R6(down ? tb : tb + flare)), new JsonArray(R6(lb), R6(down ? tb + flare : tb)));
            var keys = new List<(double, double)> { (la, down ? tb : tb + flare), (lb, down ? tb + flare : tb) };
            var id = $"{_a.PieceId}.lame{k}";
            var json = new JsonObject
            {
                ["form"] = "shell", ["id"] = id, ["base"] = part, ["span"] = new JsonArray(R6(la), R6(lb)), ["t"] = tKeys,
                ["caps"] = new JsonArray(Cap(CapKind.Flat), Cap(CapKind.Flat)),
            };
            var full = th1 - th0 >= 360 - 1e-9;
            var groupKey = full ? part : $"{part}#lame{k}";
            var forms = Group(groupKey, !full);
            forms.Add(new KitForm { Kind = KitFormKind.Shell, Json = json, Id = id, Base = part, S0 = la, S1 = lb, Keys = keys, IsMass = true });
            if (!full)
                forms.AddRange(Fan(part, new Hole(la - 0.002, lb + 0.002, th1, th0 + 360, double.PositiveInfinity), id, null));
        }

        /// <summary>
        /// S1-038 (audit, found by FX-3): on a FOOT blob, a tier-1 lame wide enough that its half-height passes
        /// <see cref="FootLameSafeRatio"/> of the blob's own horizontal reach meshed no LOD0 vertex at all on the
        /// Versyn (a narrower foot than Planoman's, whose T1 sabaton is the same width but builds) - with no notice
        /// (request FX-3-5; the empty piece was measured, never explained, through <c>ShippedArmourBench.EmptyPieces</c>).
        /// Forcing the lame count up to what the next tier already uses (<c>FX8_FORCEN</c>'s diagnostic, S2.FX-8's own
        /// investigation) made it build every time, so the fix halves an over-wide foot lame instead of handing the
        /// mesher a band it cannot resolve: a lame already inside the ratio is untouched (byte-identical geometry, so
        /// Planoman's T1 sabaton and every other already-building cell keep their exact plate count), and only a band
        /// that crosses it splits into two over its own [la, lb], each named and reported (G4: a split is a notice
        /// naming the piece, never a silent change). Scoped to the audited host (<c>foot</c>) rather than every blob
        /// lame (a hand's lames.hand.X is a separate row's finding if the same symptom is ever measured there; this
        /// row fixes what S1-038 found, not a guess at every blob the ratio might also touch).
        /// </summary>
        private const string FootHostPrefix = "foot";

        /// <summary>The widest a foot lame's half-height may be, as a fraction of the blob's larger horizontal radius,
        /// before it is split (S1-038): set between the Versyn T1 sabaton's failing ratio (0.222) and the Planoman T1
        /// sabaton's building one (0.159), so the fix changes exactly the measured failure and nothing already fine.</summary>
        private const double FootLameSafeRatio = 0.19;

        private void BlobLame(string part, int k, double la, double lb, double th0, double th1, double flare, string idSuffix = "")
        {
            var blob = (BlobDef)_geo.Parts[part];
            var t = BlobT(part, _a.Cover.Where(c => c.Part == part).ToList());
            var thick = Math.Max(t, _a.Delta) + flare;
            // A blob span is a fraction of the blob's height from its top (the wrist, the instep) to its bottom (the
            // knuckles, the toe), round the arc theta0..theta1 about its vertical axis: a plate across the back of the hand.
            var ys = new[] { la, lb }.Select(f => blob.Radii.Y * (1 - 2 * f)).ToArray();
            var yMid = (ys[0] + ys[1]) / 2;
            var halfH = Math.Abs(ys[0] - ys[1]) / 2;
            if (!(halfH > 0) || !(thick > 0))
            {
                _notices.Add($"[layers] {_a.PieceId}: lame {k} has no height or thickness to build (D21)");
                return;
            }
            if (idSuffix.Length == 0 && part.StartsWith(FootHostPrefix, StringComparison.Ordinal))
            {
                var safe = FootLameSafeRatio * Math.Max(blob.Radii.X, blob.Radii.Z);
                if (halfH > safe)
                {
                    var mid = (la + lb) / 2;
                    _notices.Add($"[layers] {_a.PieceId}: lame {k} splits in two (half-height {Fmt(halfH)} over the foot's safe {Fmt(safe)}; S1-038)");
                    BlobLame(part, k, la, mid, th0, th1, flare, "a");
                    BlobLame(part, k, mid, lb, th0, th1, flare, "b");
                    return;
                }
            }
            var ctrl = new JsonArray();
            const int Steps = 8;
            for (var i = 0; i <= Steps; i++)
            {
                var th = th0 + (th1 - th0) * i / Steps;
                var (surf, normal) = LayerGeometry.BlobPoint(_geo, part, th, yMid, 0);
                ctrl.Add(V(surf + normal * (float)(thick / 2 - RootIn)));
            }
            var id = $"{_a.PieceId}.lame{k}{idSuffix}";
            var json = new JsonObject
            {
                ["id"] = id, ["kind"] = "loft", ["ctrl"] = ctrl,
                ["prof"] = new JsonArray(new JsonArray(0.0, R6(thick / 2), R6(halfH)), new JsonArray(1.0, R6(thick / 2), R6(halfH))),
                ["caps"] = new JsonArray(Cap(CapKind.Flat), Cap(CapKind.Flat)), ["frame"] = "rmf", ["ref"] = V(new Vector3(0, 1, 0)),
                ["rides"] = blob.Rides, ["fuse"] = "mass", ["swatch"] = Surface, [LayerGeometry.FrameKey] = LayerGeometry.BindFrame,
            };
            Group(part).Add(new KitForm { Kind = KitFormKind.Part, Json = json, Id = id, PartKind = "loft", IsMass = true });
        }

        /// <summary>How far a plate's inner face is rooted into what it rests on (plan): the outer class's one number.</summary>
        private const double RootIn = SeatRootIn;

        // ---- the hanging panel ---------------------------------------------------------------------------------------

        /// <summary>
        /// A hang (spec 3.8.3, C-3): one panel per side (the sides as written, each side between 0 and 180 mirrored to the
        /// left: a skirt is symmetric), each hung from its NAMED HANGER's lower edge: its top tucked
        /// <c>layering.noFloat.hangTuck</c> (0.010) above that edge, so it is under the hanger; its top
        /// <c>hangSealTop</c> (0.03) a vertical tab whose inner face lies on the stack under the hanger (sealed: no sky
        /// between it and the body, a closed tent); below the tab the panel hinges out by its flare, or further where a
        /// bulge below would meet it (D72, kept: the hinge offsets LookOutfit wrote), riding the joint the top rides. A
        /// <c>split</c> side panel that reaches past the knee is two slabs, the lower riding the knee (D83).
        /// <para>A SIDED hang (an asset of a <c>.X</c> archetype: the tassets, the tabard's and the apron's flaps) is one of
        /// a pair, so it is never mirrored into a symmetric set: its <c>.R</c> piece hangs its sides as written and its
        /// <c>.L</c> piece their mirror (360 - side), because the other piece IS the mirror copy. Its panels centre on its
        /// own leg (D74's tassets, rev 2's <c>PN joint=leg.X.0 side=front|outer</c>; D83's flaps, "one riding each thigh"),
        /// and the reach they stand on is the body's under that panel's own width, not the whole section's. Without both,
        /// the pair built two coincident copies of every panel at the torso's centre front and both flanks: three panels a
        /// piece where Core's anchors count two (<c>GearLayersCatalog.Anchors</c>), each panel drawn twice and z-fighting,
        /// and no tasset over either thigh.</para>
        /// </summary>
        private void Hang()
        {
            var sidedLeg = _a.AssetId.EndsWith(".R", StringComparison.Ordinal) ? "leg.R"
                         : _a.AssetId.EndsWith(".L", StringComparison.Ordinal) ? "leg.L" : null;
            var sides = new List<double>();
            foreach (var node in _a.Params["sides"] as JsonArray ?? [])
                if (Num(node) is { } sd)
                {
                    var a = sidedLeg == "leg.L" ? Wrap(360 - sd) : Wrap(sd);
                    if (!sides.Any(x => Math.Abs(x - a) < 1e-9)) sides.Add(a);
                    if (sidedLeg is null && a > 1e-9 && a < 180 - 1e-9 && !sides.Any(x => Math.Abs(x - (360 - a)) < 1e-9)) sides.Add(360 - a);
                }
            // Row FX-1 (audit S1-002, S3-035; G4): a hang with no side is REFUSED BY NAME, never built as an empty piece.
            // It used to add a notice and return, so the piece came out with 0 forms and LookAssembler then refused the
            // whole look with "no mesh was handed in for the look's piece ...", the cause lost on the way (no capture and
            // no battery log ever printed it): chestplate.light and chestplate.padded failed so on every people and tier.
            // The load already says it (GearLayersFileReader.HangSidesAtEveryWeight, CheckWornHangSides); this is the
            // same miss said where the look is built, in the exception that stops it, so whoever builds the look reads
            // the asset and the rule, not a symptom three calls later.
            if (sides.Count == 0)
                throw new InvalidOperationException($"{_a.PieceId}: a hang needs sides (spec 3.8.3): neither its archetype's row, " +
                                                    "its weight row nor its wear entry names one, so it would mesh nothing (G4)");
            var (hangerPart, hangerS, edgeKnown) = HangerEdge();
            var nf = _cfg.Layering.NoFloat;
            var sealTop = nf.HangSealTop;
            foreach (var side in sides.OrderBy(x => x))
            {
                var mirrorOf = side > 180 + 1e-9 ? 360 - side : side;
                var length = ByAngle(_a.Params["length"], mirrorOf) ?? 0.2;
                var width = ByAngle(_a.Params["width"], mirrorOf) ?? 0.1;
                var thick = Math.Max(ByAngle(_a.Params["thick"], mirrorOf) ?? 0.008, 0.004);
                var flareDeg = ByAngle(_a.Params["flare"], mirrorOf) ?? 0;
                var standoff = ByAngle(_a.Params["standoff"], mirrorOf) ?? 0;
                var hinge = _place.Hinges.Where(hh => Math.Abs(Wrap(hh.SideDeg) - mirrorOf) < 1e-6).Select(hh => hh.Offset).DefaultIfEmpty(0).Max();
                // The top: on the hanger's part at its lower edge (sBody), in the side's direction; the support is the
                // stack under the hang there (the station keys), sealed against.
                var sTop = LayerGeometry.BodyS(_canon, hangerPart, hangerS);
                var dir = Horizontal(LayerGeometry.Dir(_geo, hangerPart, sTop, side));
                var tUnder = _t.Under(hangerPart, hangerS, side);
                var support = _geo.Surface(hangerPart, sTop, dir, tUnder);
                var edgeY = support.Y;
                var topY = edgeY + nf.HangTuck;
                if (!edgeKnown && Num(_a.Params["top"]) is { } authored)
                {
                    topY = _canon.Height(authored);
                    support = SupportAtHeight(dir, topY, tUnder);
                }
                var up = new Vector3(0, 1, 0);
                var across = dir.Cross(up).Normalized();
                // A sided panel's lateral seat: its own leg's axis at the panel's mid height (the thigh it covers), and
                // the span of the body it stands on is that panel's width there; an unsided panel is centred on the
                // hanger's axis and stands on the whole section, as a skirt does.
                (double U0, double U1)? span = null;
                var lateral = support;
                if (sidedLeg is not null && _geo.Parts.ContainsKey(sidedLeg))
                {
                    var legSpline = _geo.LoftSpline(_geo.Loft(sidedLeg));
                    lateral = legSpline.PointAt((float)SAt(legSpline, topY - length / 2));
                    var u = across.Dot(lateral);
                    span = (u - width / 2, u + width / 2);
                }
                var face = SupportReach(dir, support.Y, tUnder, across, span);
                var pivot = PlaneAt(dir, across, lateral, face, topY);
                var rides = _geo.RidesAt(hangerPart, sTop);
                var tabId = $"{_a.PieceId}.side{Fmt(side)}.top";
                var forms = Group(hangerPart);
                // Below the tab the panel hangs at its own flare from a hinge pushed out just far enough that it clears
                // every bulge of the body below it by the stack's hinge offset plus its standoff (D72, kept: the panel
                // clears what is under it, never by a steeper flare than its row's), and the tab bridges from the
                // stack under the hanger to that hinge: its inner face on the support (sealed, C-3), its outer face
                // meeting the panel's inner face, so no sky shows between panel and body (a closed tent).
                var rad = flareDeg * Math.PI / 180;
                var downV = (-up * (float)Math.Cos(rad) + dir * (float)Math.Sin(rad)).Normalized();
                var outV = (dir * (float)Math.Cos(rad) + up * (float)Math.Sin(rad)).Normalized();
                var mainLen = Math.Max(0.01, length - sealTop);
                var push = PushOut(dir, pivot - up * (float)sealTop, downV, mainLen, hinge + standoff, across, span);
                var hingePoint = pivot + dir * (float)push - up * (float)sealTop;
                // The tab: from its sealed top on the support (its inner face on the stack under the hanger, tucked
                // under it) down to the panel's hinge. Where nothing below pushes the panel out it is vertical, the
                // spec's sealed top; where a bulge does (the hips under a mail skirt) it slants out to the hinge as one
                // plate, the skirt's cone, rather than standing out as a shelf.
                var tabTop = pivot;
                var tabBottom = hingePoint;
                var tabAxis = (tabTop - tabBottom).Normalized();
                var tabOut = across.Cross(tabAxis).Normalized();
                if (tabOut.Dot(dir) < 0) tabOut = -tabOut;
                forms.Add(Slab(tabId, (tabTop + tabBottom) / 2 + tabOut * (float)(thick / 2), tabOut, tabAxis,
                               thick / 2, (tabTop - tabBottom).Length() / 2 + RootIn, width / 2, rides));
                var split = _a.Params["split"] is JsonValue sv && sv.TryGetValue<bool>(out var sp) && sp && mirrorOf > 30 && mirrorOf < 150;
                var leg = sidedLeg ?? (side < 180 ? "leg.R" : "leg.L");
                var kneeY = _geo.Parts.ContainsKey(leg) ? _geo.JointPivot(leg + ".1").Y : float.NegativeInfinity;
                var bottomY = hingePoint.Y + downV.Y * (float)mainLen;
                if (split && bottomY < kneeY - 0.02f && hingePoint.Y > kneeY)
                {
                    var upperLen = (float)((hingePoint.Y - kneeY) / Math.Max(1e-6, -downV.Y));
                    forms.Add(Slab($"{_a.PieceId}.side{Fmt(side)}", hingePoint + downV * (upperLen / 2) + outV * (float)(thick / 2),
                                   outV, -downV, thick / 2, upperLen / 2 + RootIn, width / 2, rides));
                    var lowerLen = (float)(mainLen - upperLen);
                    var kneeTop = hingePoint + downV * upperLen;
                    forms.Add(Slab($"{_a.PieceId}.side{Fmt(side)}.knee", kneeTop + downV * (float)(lowerLen / 2) + outV * (float)(thick / 2),
                                   outV, -downV, thick / 2, lowerLen / 2 + RootIn, width / 2, leg + ".1"));
                }
                else
                    forms.Add(Slab($"{_a.PieceId}.side{Fmt(side)}", hingePoint + downV * (float)(mainLen / 2) + outV * (float)(thick / 2),
                                   outV, -downV, thick / 2, mainLen / 2 + RootIn, width / 2, rides));
                TentWalls(side, forms, pivot, hingePoint, downV, bottomY, dir, across, width, thick, rides,
                          split ? leg + ".1" : null, kneeY);
            }
        }

        // ---- the closed tent (C-3) ------------------------------------------------------------------------------------

        /// <summary>
        /// C-3's third clause: "no sky shows between it and the body in the front and side silhouettes (a closed tent)". A
        /// panel hangs at its row's flare and stands its row's standoff off every bulge below its top (D72, kept), so below
        /// its sealed tab its inner face leaves the body wherever the body narrows under it - the flank tassets off the
        /// thigh under the hip, the mail skirt's 0.030-standoff side panels - and seen edge-on (a flank panel from the front,
        /// a front panel from the side) that gap is open sky: a plate floating beside the leg. A single straight plate
        /// cannot follow the body in and keep its flare, so the panel CLOSES ITS TENT: two walls, one along each lateral edge
        /// of the panel, flush with it (inside its width by their own thickness, the panel's), in the plane of the panel's
        /// outward direction and the vertical, reaching from the panel's inner face (rooted into it) back to the BARE body
        /// along that very edge line (buried under every layer between, so the wall's inner edge never shows and never
        /// floats over a receding surface). The flare, the standoff and the panel's outer silhouette are the row's
        /// unchanged; what the walls add is the side of the tent, the way a box pleat or a tasset curved round the thigh
        /// closes on the leg - the owner's "nothing floats", in shared geometry every hang gets from its own numbers.
        /// <para>Each wall is a run of slabs down the panel from the tab's top to the hem. A slab's outer end is the panel's
        /// OUTERMOST inner-face reach over the slab's height plus the root, so it never stops short of the panel; the slab is cut short enough (at most <see cref="WallSegMax"/> tall, and its run of inner face
        /// varying by at most 0.6 of the panel's thickness) that the overshoot stays inside the panel's own thickness, never
        /// through its outer face. Its inner end is the LEAST reach of the bare body along the wall's line over the slab's
        /// height less the root, so its steps lie inside the body. A segment with no depth (the wall's line already inside
        /// the panel's tab, under the belt) is not drawn. Below the knee of a split panel the wall rides the knee, as the
        /// lower slab does. Deterministic: the body's sections are sampled every <see cref="WallStepDeg"/> degrees.</para>
        /// </summary>
        private void TentWalls(double side, List<KitForm> forms, Vector3 pivot, Vector3 hingePoint, Vector3 downV, double bottomY,
                               Vector3 dir, Vector3 across, double width, double thick, string rides, string? kneeRides, double kneeY)
        {
            // The panel's inner face reach along dir at a height: the tab's line from its sealed top to the hinge, then
            // the main slab's line down from the hinge (a split panel's knee slab continues that line). Both lines are
            // the inner faces of their slabs (each slab's centre stands half its thickness outside them), and every
            // inner face is a plane holding the panel's across axis, so the reach is the same at any lateral offset.
            double InnerAt(double y)
            {
                if (y >= hingePoint.Y - 1e-9)
                {
                    var f = Math.Clamp((pivot.Y - y) / Math.Max(1e-9, pivot.Y - hingePoint.Y), 0, 1);
                    return (pivot + (hingePoint - pivot) * (float)f).Dot(dir);
                }
                var l = (hingePoint.Y - y) / Math.Max(1e-6, -downV.Y);
                return (hingePoint + downV * (float)l).Dot(dir);
            }
            var up = new Vector3(0, 1, 0);
            var centreU = across.Dot(pivot);
            var top = pivot.Y;
            var bottom = bottomY;
            if (top - bottom < 0.005) return;
            // The heights sampled down the panel, top first, every WallSample.
            var n = Math.Max(2, (int)Math.Ceiling((top - bottom) / WallSample)) + 1;
            var ys = Enumerable.Range(0, n).Select(i => top - (top - bottom) * i / (n - 1)).ToArray();
            var inner = ys.Select(InnerAt).ToArray();
            foreach (var (tag, sign) in new[] { ("a", -1.0), ("b", 1.0) })
            {
                var u = centreU + sign * (width / 2 - thick / 2);
                var reach = ys.Select(y => BareReachAtLine(dir, y, across, u)).ToArray();
                var k = 0;
                var seg = 0;
                while (k < n - 1)
                {
                    // Grow the slab down while it stays short and the inner face it spans stays inside the panel's thickness.
                    var end = k + 1;
                    while (end + 1 < n && ys[k] - ys[end + 1] <= WallSegMax + 1e-9
                           && Range(inner, k, end + 1) <= 0.6 * thick)
                        end++;
                    var yTop = ys[k];
                    var yBot = ys[end];
                    var rOut = Max(inner, k, end) + RootIn;
                    var rIn = Min(reach, k, end);
                    if (!double.IsFinite(rIn))
                    {
                        // The wall's own line misses the body (a panel wider than what it hangs over): its inner end stops
                        // at the body's reach under the panel's width, which still closes the silhouette (one notice).
                        rIn = Enumerable.Range(k, end - k + 1)
                                        .Select(i => SupportReach(dir, ys[i], 0, across, (u - thick, u + thick))).Min();
                        _notices.Add($"[layers] {_a.PieceId}: side {Fmt(side)}'s tent wall {tag} misses the body along its own line at {Fmt(yTop)}; it closes on the reach under the panel instead (C-3)");
                    }
                    rIn -= RootIn;
                    if (rOut - rIn > 2 * RootIn)
                    {
                        var yMid = (yTop + yBot) / 2;
                        var centre = across * (float)u + up * (float)yMid + dir * (float)((rOut + rIn) / 2);
                        var ride = kneeRides is not null && yMid < kneeY ? kneeRides : rides;
                        forms.Add(Slab($"{_a.PieceId}.tent{Fmt(side)}.{tag}{seg}", centre, across, up,
                                       thick / 2, (yTop - yBot) / 2 + RootIn, (rOut - rIn) / 2, ride));
                        seg++;
                    }
                    k = end;
                }
            }

            static double Range(double[] v, int a, int b) => Max(v, a, b) - Min(v, a, b);
            static double Max(double[] v, int a, int b) { var m = double.NegativeInfinity; for (var i = a; i <= b; i++) if (double.IsFinite(v[i])) m = Math.Max(m, v[i]); return m; }
            static double Min(double[] v, int a, int b) { var m = double.PositiveInfinity; for (var i = a; i <= b; i++) if (double.IsFinite(v[i])) m = Math.Min(m, v[i]); return m; }
        }

        /// <summary>The tallest slab of a tent wall (plan): short enough that a 14-degree flare moves the panel's inner face
        /// by at most 0.006 over it, under the 0.008 of the thinnest panel row.</summary>
        private const double WallSegMax = 0.025;

        /// <summary>The height step at which a tent wall samples the panel and the body (plan).</summary>
        private const double WallSample = 0.0025;

        /// <summary>The angular step of the bare sections a tent wall reads (degrees): 1 degree is a 0.003 chord round the
        /// 0.17-radius hips, inside <see cref="WallLineTol"/>.</summary>
        private const double WallStepDeg = 1;

        /// <summary>How near a section point must lie to a wall's line (plan, across) to stand on it.</summary>
        private const double WallLineTol = 0.004;

        private readonly Dictionary<long, Vector3[]> _bareSections = new();

        /// <summary>The bare torso's, neck's (row D3b: a hang above the torso's own range, as mail.aventail's neck-height
        /// cascade is - the same reach <see cref="SupportReach"/> added "neck" to) and both legs' section points at a
        /// height (every <see cref="WallStepDeg"/> degrees round each part whose height range holds it), cached per
        /// height.</summary>
        private Vector3[] BareSection(double y)
        {
            var key = (long)Math.Round(y * 1e5);
            if (_bareSections.TryGetValue(key, out var pts)) return pts;
            var list = new List<Vector3>();
            foreach (var part in new[] { "torso", "neck", "leg.R", "leg.L" })
            {
                if (!_geo.Parts.ContainsKey(part)) continue;
                var spline = _geo.LoftSpline(_geo.Loft(part));
                var a = spline.PointAt(0).Y;
                var b = spline.PointAt(1).Y;
                if (y > Math.Max(a, b) + 1e-6 || y < Math.Min(a, b) - 1e-6) continue;
                var s = SAt(spline, y);
                for (var deg = 0.0; deg < 360 - 1e-9; deg += WallStepDeg)
                {
                    var r = deg * Math.PI / 180;
                    list.Add(_geo.Surface(part, s, new Vector3((float)Math.Cos(r), 0, (float)Math.Sin(r)), 0));
                }
            }
            return _bareSections[key] = list.ToArray();
        }

        /// <summary>The bare body's outermost reach along <paramref name="dir"/> at height <paramref name="y"/> on the
        /// vertical line whose across coordinate is <paramref name="u"/>: the front-most section point within
        /// <see cref="WallLineTol"/> of the line; NaN where no part's section meets it.</summary>
        private double BareReachAtLine(Vector3 dir, double y, Vector3 across, double u)
        {
            var best = double.NegativeInfinity;
            foreach (var p in BareSection(y))
                if (Math.Abs(across.Dot(p) - u) <= WallLineTol) best = Math.Max(best, p.Dot(dir));
            return double.IsFinite(best) ? best : double.NaN;
        }

        /// <summary>
        /// The hanger's lower edge as (part, canonical s): the hang's own station on the hanger's part (request AR/2: the
        /// writer puts one station there, its keys the t under the hang), else the hanger archetype's own band or its
        /// coverage's lowest end, else the asset's authored <c>top</c> height (one notice: the panel then hangs where its
        /// row says, which seals only if the row is right).
        /// </summary>
        private (string Part, double S, bool Known) HangerEdge()
        {
            var hanger = _a.Params["hanger"] is JsonValue hv && hv.TryGetValue<string>(out var hs) ? hs : null;
            var station = _place.Stations.FirstOrDefault();
            if (station is not null) return (station.Part, station.S, true);
            if (hanger is not null)
            {
                var id = LayerGeometry.Sided(hanger.Split(':')[0], _a.AssetId);
                if (_cfg.Assets.TryGetValue(id, out var arch) || _cfg.Assets.TryGetValue(GearLayers.BaseOf(id), out arch))
                {
                    var row = arch.Geometry;
                    if (row["part"] is JsonValue pv && pv.TryGetValue<string>(out var part) && Num(row["s"]) is { } s)
                    {
                        // Row FX-1 (audit S1-002, G4): the writer puts a station on every hang whose hanger the look
                        // WEARS (StrataPlacer.HangerEdge), so no station here means the hanger is not in the look, and
                        // this seat is read from the hanger archetype's own band row, a belt nobody draws: the padded
                        // chest's skirt hung so, silently, from the light chest's belt. Kept as the seat (the panel
                        // still hangs where that band would be), but said, naming the asset and the hanger.
                        _notices.Add($"[layers] {_a.PieceId}: hanger '{hanger}' is not in the look (no station), so the panel hangs " +
                                     $"at {id}'s own band row ({part} s {Fmt(s)}), where nothing is drawn (C-3, G4)");
                        return (part, s - (Num(row["w"]) ?? 0) / 2, true);
                    }
                }
            }
            _notices.Add($"[layers] {_a.PieceId}: hanger '{hanger}' has no station in the placement and no band row; the panel hangs at its row's top (request AR/2)");
            return ("torso", 0.10, false);
        }

        /// <summary>The support's point at a body height in a horizontal direction: the torso where the torso reaches that
        /// height, else the outermost leg.</summary>
        private Vector3 SupportAtHeight(Vector3 dir, double y, double t)
        {
            var torso = _geo.Splines[_geo.BoneOf("torso")];
            var sT = SAt(torso, y);
            return _geo.Surface("torso", sT, dir, t);
        }

        /// <summary>The outermost reach along <paramref name="dir"/> at height <paramref name="y"/> of the body under a
        /// panel: the torso's and both legs' bare sections at that height, grown by <paramref name="t"/>, and (row D3b:
        /// the first hang ever composed above the torso's own range, mail.aventail's neck-height cascade; AR3-6 item 1's
        /// neighbour) the neck's, for a hang whose hanger sits at throat or jaw height, past the torso's own top. With a
        /// <paramref name="span"/> (a sided panel's own width, as coordinates along <paramref name="across"/>), only the
        /// section's points inside that span count: a tasset over one thigh stands on that thigh and the hip above it, not
        /// on the belly's centre-front bulge beside it, which would hold it off its own support (C-3). The section is
        /// sampled every <see cref="ReachStepDeg"/> degrees round each part; a span no sample falls in (a panel past
        /// the body's side) reads the whole section, as an unsided panel does. WHY THIS WAS D21-SILENT, NOT LOUD (the
        /// defect this row fixes): no part matching <paramref name="y"/> left <c>best</c> at its negative-infinity seed,
        /// which <see cref="Hang"/> then wrote straight into a plane point and on into a piece's JSON - a crash
        /// (System.Text.Json refuses to write Infinity), never a notice, for the one case (above the torso) nothing had
        /// exercised before this row's own mail.aventail composition.</summary>
        private double SupportReach(Vector3 dir, double y, double t, Vector3 across = default, (double U0, double U1)? span = null)
        {
            var best = double.NegativeInfinity;
            var inSpan = double.NegativeInfinity;
            foreach (var part in new[] { "torso", "neck", "leg.R", "leg.L" })
            {
                if (!_geo.Parts.ContainsKey(part)) continue;
                var spline = _geo.LoftSpline(_geo.Loft(part));
                var top = spline.PointAt(0).Y;
                var bottom = spline.PointAt(1).Y;
                if (y > Math.Max(top, bottom) + 1e-6 || y < Math.Min(top, bottom) - 1e-6) continue;
                var s = SAt(spline, y);
                best = Math.Max(best, _geo.Surface(part, s, dir, t).Dot(dir));
                if (span is not { } sp) continue;
                for (var deg = 0.0; deg < 360 - 1e-9; deg += ReachStepDeg)
                {
                    var r = deg * Math.PI / 180;
                    var p = _geo.Surface(part, s, new Vector3((float)Math.Cos(r), 0, (float)Math.Sin(r)), t);
                    var u = across.Dot(p);
                    if (u >= sp.U0 - 1e-9 && u <= sp.U1 + 1e-9) inSpan = Math.Max(inSpan, p.Dot(dir));
                }
            }
            return double.IsFinite(inSpan) ? inSpan : best;
        }

        /// <summary>The angular step of a sided panel's span sampling (<see cref="SupportReach"/>): 5 degrees puts a
        /// sample every ~0.008 round a 0.09-radius thigh, under a quarter of a 0.045 half-width tasset.</summary>
        private const double ReachStepDeg = 5;

        /// <summary>The panel's top inner edge: the support's point on the vertical plane through the support along
        /// <paramref name="dir"/>, at the reach <paramref name="face"/> and height <paramref name="y"/>.</summary>
        private static Vector3 PlaneAt(Vector3 dir, Vector3 across, Vector3 support, double face, double y)
        {
            var up = new Vector3(0, 1, 0);
            var reach = double.IsFinite(face) ? face : support.Dot(dir);
            return dir * (float)reach + across * across.Dot(support) + up * (float)y;
        }

        /// <summary>How far out (plan, along <paramref name="dir"/>) a panel hinged at <paramref name="hinge"/> and hanging
        /// along <paramref name="downV"/> for <paramref name="length"/> must move so the body's reach below it, plus
        /// <paramref name="clearance"/>, never meets its inner face (D72: the hinge offset, measured over every height the
        /// panel spans), 0 when it already clears. A sided panel's <paramref name="span"/> limits the reach to the body
        /// under its own width (<see cref="SupportReach"/>).</summary>
        private double PushOut(Vector3 dir, Vector3 hinge, Vector3 downV, double length, double clearance,
                               Vector3 across = default, (double U0, double U1)? span = null)
        {
            var need = 0.0;
            const int Steps = 16;
            for (var i = 0; i <= Steps; i++)
            {
                var at = hinge + downV * (float)(length * i / Steps);
                var reach = SupportReach(dir, at.Y, 0, across, span) + clearance;
                if (!double.IsFinite(reach)) continue;
                need = Math.Max(need, reach - at.Dot(dir));
            }
            return need;
        }

        private KitForm Slab(string id, Vector3 centre, Vector3 x, Vector3 y, double hx, double hy, double hz, string rides)
        {
            var mass = !Thin(2 * hx);
            var json = new JsonObject
            {
                ["id"] = id, ["kind"] = "slab", ["center"] = V(centre), ["half"] = new JsonArray(R6(hx), R6(hy), R6(hz)),
                ["rot"] = DetailBuilder.Euler(x.Normalized(), y.Normalized(), x.Normalized().Cross(y.Normalized()).Normalized()),
                ["rides"] = rides, ["fuse"] = mass ? "mass" : "detail", ["swatch"] = Surface, [LayerGeometry.FrameKey] = LayerGeometry.BindFrame,
            };
            return new KitForm { Kind = KitFormKind.Part, Json = json, Id = id, PartKind = "slab", IsMass = mass };
        }

        /// <summary>
        /// Whether a plate is thinner than one LOD0 cell of this body's lattice. The fused field's Surface Nets cannot hold
        /// such a plate (a 0.008 mail skirt panel or a 0.004 strap falls between the lattice's planes and meshes as
        /// slivers), so it is a DETAIL part: emitted from its own exact shape at every level (spec 3.5), its thickness the
        /// row's, never floored into bulk (R3b), and still riding its joint like the MASS parts beside it.
        /// </summary>
        private bool Thin(double thickness) => thickness < _kit.Lattice(_body.Race, _body.Build).Cells[0];

        // ---- the band ------------------------------------------------------------------------------------------------

        /// <summary>
        /// A band (spec 3.8.3): a shell over [s - w/2, s + w/2] of its part at its own d over the stack under it (D170: a
        /// band counts with its own t), flat caps, with theta keys where what it rings is not round; an echo of bands
        /// (<c>span</c> and <c>n1</c>: the Versyn shin wraps) is the count law's n bands spaced evenly down the span.
        /// </summary>
        private void Band()
        {
            var part = _a.Params["part"] is JsonValue pv && pv.TryGetValue<string>(out var p) ? LayerGeometry.Sided(p, _a.AssetId) : null;
            var w = Num(_a.Params["w"]) ?? 0.04;
            var centres = new List<double>();
            if (_a.Params["span"] is JsonArray span && span.Count == 5 && Num(_a.Params["n1"]) is { } n1)
            {
                part ??= span[0] is JsonValue sp && sp.TryGetValue<string>(out var spn) ? LayerGeometry.Sided(spn, _a.AssetId) : null;
                var a0 = Num(span[1]) ?? 0;
                var a1 = Num(span[2]) ?? 1;
                var n = Math.Max(1, _details is null ? (int)Math.Round(n1) : TierQuality.Count((int)Math.Round(n1), _a.Tier, _details));
                for (var k = 0; k < n; k++) centres.Add(n == 1 ? (a0 + a1) / 2 : a0 + (a1 - a0) * k / (n - 1));
            }
            else if (Num(_a.Params["s"]) is { } s) centres.Add(s);
            if (part is null || centres.Count == 0 || !_geo.Parts.TryGetValue(part, out var def) || def is not LoftDef)
            {
                _notices.Add($"[layers] {_a.PieceId}: a band needs a loft part and its s (spec 3.8.3); nothing is drawn (D21)");
                return;
            }
            // ROW W2 (request AR3-8; PLAN review4 2.1 "the two-cell floor goes"): the band is built at its ROW'S width, w of
            // its part's canonical s (the very span the composer compiles its coverage from, s +- w/2), never widened.
            // The old floor (fact 120: at least two LOD0 cells, because a band thinner than that fell between the
            // lattice's rows) widened every shipped belt and neck band about three times (0.014 and 0.017 plan drawn at
            // 0.044) and said so on every build. The band is on the conformal path (its kinds row), whose visible surface
            // is cut exactly from the base body's own mesh with no lattice (ConformalLayer), so a 0.004 band is drawn 0.004
            // wide; this logical shell keeps the same span, so the edges AssetField publishes from it (the belt's
            // edge.lower a skirt hangs from, the rims its edge kits ride) are where the drawn band's edges are.
            var cells = centres.Select(c => new CoverCell(part, Math.Max(0, c - w / 2), Math.Min(1, c + w / 2), 0, 360, false)).ToList();
            foreach (var cell in cells)
            {
                var band = new List<CoverCell> { cell };
                LoftShell(part, band);
            }
        }

        // ---- the strap and the drape -------------------------------------------------------------------------------------

        /// <summary>The builder's own seat reading of this ribbon (request MG-S2.FX-2-1: PlacementWriterTests.
        /// TheSeatsAreTheBuildersOwn reads this private method by reflection, so the Core port StrataPlacer.Seats is
        /// pinned to the builder itself, never a third copy); the list is LayerBuilder.SeatsOf's, unchanged - the
        /// builder's own calls (just below) stay on SeatsOf directly.</summary>
        private List<(string Part, double S, double Theta)> Seats() => SeatsOf(_a, _cfg, _geo, _notices);

        /// <summary>
        /// A strap or a drape (spec 3.8.3): an L laid over the outermost present surface through its seats (2-5 written
        /// seats, each a region's or a sub-arc's centre or an explicit {part, s, theta}; a SEAM seat <c>seam.side.X</c> is a
        /// strap ACROSS that seam at its stratum's flank: the cuirass's flank straps), with points between seats on one part
        /// following the surface. A strap's width and thickness are the strap module's (one key per fact); a drape is
        /// <c>width</c> wide and <c>layering.deltaMin</c> thick at standoff 0.002. Its seats' t_out are the placement's
        /// stations there (request AR/2), else the bare body.
        /// </summary>
        private void Strap()
        {
            double width, thick, standoff;
            // ROW W2 (PLAN review4 2.1: "Width and thickness from module rows, relative"): a strap's width and thickness
            // and a drape's width are DETAIL sizes, gear-sized like the asset's own rivets and its edge kits (D173; row W0
            // gave the edge kits the people's gear scale), so a Nerrus's flank strap is Planoman's times its gear scale,
            // as the head shell's bucket size is (HeadShell). The drape's thickness and both standoffs are stack terms
            // (layering.deltaMin, the row's standoff), left to row W6's relative bulk. Planoman's canon is the identity,
            // so no Planoman strap moves.
            var gear = _canon.IsIdentity ? 1.0 : _canon.GearScale;
            // WHERE THE SIZE COMES FROM is the kinds row's (kinds.<kind>.size, row W2: "module", the strap module's worn keys,
            // or "row", the row's own width), never the kind word, so a new ribbon kind is a row naming one of the two. A row
            // naming neither is one notice and draws nothing (never a size chosen by the word).
            var size = _cfg.Kinds.TryGetValue(_a.Kind, out var kindRow) && kindRow["size"] is JsonValue zv && zv.TryGetValue<string>(out var z) ? z : null;
            if (size is not (RibbonSizeModule or RibbonSizeRow))
            {
                _notices.Add($"[layers] {_a.PieceId}: kinds.{_a.Kind}.size is '{size ?? "(none)"}', not {RibbonSizeModule} or {RibbonSizeRow}; the {_a.Kind} is not drawn (D21)");
                return;
            }
            if (size == RibbonSizeRow)
            {
                // ROW FX-2 (audit S1-027): a drape SIZES AND STANDS OFF FROM ITS HOST'S OWN RADIUS on this people. Its row
                // writes width and standoff for Planoman's host (the standoff a W6 fraction of bulk.hostRadius, the width
                // a plan extent at the same body); both are carried to this people by its own host's radius over that
                // reference (RibbonHostScale), never by the people's whole gear scale, so a Solteria collar (a neck 0.81
                // of Planoman's under a 0.93 gear scale) gets a cord in proportion to her neck, and a Nerrus wrist one in
                // proportion to his.
                var host = RibbonHostScale(gear);
                width = (Num(_a.Params["width"]) ?? 0.06) * host;
                thick = _cfg.Layering.DeltaMin;
                standoff = (Num(_a.Params["standoff"]) ?? 0.002) * host;
            }
            else
            {
                var worn = _details is not null && _details.Modules.TryGetValue("strap", out var m) ? m.Worn : null;
                width = (Num(worn?["width"]) ?? 0) * gear;
                thick = (Num(worn?["thick"]) ?? 0) * gear;
                if (width <= 0 || thick <= 0)
                {
                    _notices.Add($"[layers] {_a.PieceId}: the strap module's worn width and thick are not in the detail library; the strap is not drawn (one key per fact, D21)");
                    return;
                }
                standoff = 0;
            }
            var seats = SeatsOf(_a, _cfg, _geo, _notices);
            if (seats.Count < 2)
            {
                _notices.Add($"[layers] {_a.PieceId}: a {_a.Kind} needs at least two seats it can resolve (spec 3.8.3); nothing is drawn (D21)");
                return;
            }
            var pts = new List<Vector3>();
            var normals = new List<Vector3>();
            for (var i = 0; i < seats.Count; i++)
            {
                var (pa, sa, ta) = seats[i];
                if (i > 0)
                {
                    var (pb, sb, tb) = seats[i - 1];
                    if (pb == pa)
                        for (var q = 1; q < 6; q++)
                        {
                            var f = q / 6.0;
                            var (pt, nn) = SeatPoint(pa, sb + (sa - sb) * f, LerpAngle(tb, ta, f), thick, standoff);
                            pts.Add(pt);
                            normals.Add(nn);
                        }
                }
                var (p, n) = SeatPoint(pa, sa, ta, thick, standoff);
                pts.Add(p);
                normals.Add(n);
            }
            // ROW FX-2 (fix guideline G4): a band that still lies inside its host is said, never drawn silently. Its points
            // were laid on the host's body (SeatPoint, which counts them), so this holds unless a seat could not reach the
            // surface; a point whose centre is deeper inside than half the band's thickness means the band meshes inside
            // its host there (<see cref="SunkInHost"/>, which says why it reads the host's chain only).
            if (_lostSeats > 0)
                _notices.Add($"[layers] {_a.PieceId}: {_lostSeats} seat point(s) of the {_a.Kind} lie inside the body and could not be laid on its surface; drawn where they lie (G4, D21)");
            if (_insidePoints > 0) _notices.Add(InsideNotice(_a.PieceId, _a.Kind, _insidePoints, pts.Count));
            var rides = _geo.RidesAt(seats[seats.Count / 2].Part, LayerGeometry.BodyS(_canon, seats[seats.Count / 2].Part, seats[seats.Count / 2].S));
            var id = $"{_a.PieceId}.{_a.Kind}";
            var json = new JsonObject
            {
                ["id"] = id, ["kind"] = "loft", ["ctrl"] = new JsonArray(pts.Select(p => (JsonNode)V(p)).ToArray()),
                ["prof"] = new JsonArray(new JsonArray(0.0, R6(thick / 2), R6(width / 2)), new JsonArray(1.0, R6(thick / 2), R6(width / 2))),
                ["caps"] = new JsonArray(Cap(CapKind.Flat), Cap(CapKind.Flat)), ["frame"] = "rmf", ["ref"] = V(normals[0]),
                ["rides"] = rides, ["fuse"] = Thin(thick) ? "detail" : "mass", ["swatch"] = Surface, [LayerGeometry.FrameKey] = LayerGeometry.BindFrame,
            };
            Group(seats[0].Part).Add(new KitForm { Kind = KitFormKind.Part, Json = json, Id = id, PartKind = "loft", IsMass = !Thin(thick) });
        }

        /// <summary>The two size sources a ribbon kind's row may name (gear-layers.json kinds.&lt;kind&gt;.size): the strap
        /// module's worn width and thick (one key per fact, D21), or the row's own width at layering.deltaMin.</summary>
        internal const string RibbonSizeModule = "module", RibbonSizeRow = "row";

        /// <summary>A strap point: on the part's surface at (s, theta) with the stack under it (the station keys), out by
        /// half the strap's thickness less the root (so the strap rests on it, rooted), with the surface normal. ROW FX-2:
        /// the surface is the DRAWN body's (<see cref="BodyHull.RibbonSeat"/>): a seat its own part puts inside a
        /// neighbour (the collar under the trapezius, the cuff inside the hand) is laid on its host chain's drawn body there, with
        /// the body's normal; a seat no neighbour buries keeps its own part's point and direction byte for byte.</summary>
        private (Vector3 P, Vector3 N) SeatPoint(string part, double s, double theta, double thick, double standoff)
        {
            var (p, n, _, _, lost) = BodyHull.RibbonSeat(_geo, _canon, _t, part, s, theta, standoff + thick / 2 - RootIn, RootIn);
            if (lost) _lostSeats++;
            if (SunkInHost(_geo, part, p, thick)) _insidePoints++;
            return (p, n);
        }

        /// <summary>Seat points of this ribbon that could not be laid on the body's surface, and points whose centre lies
        /// deeper in its host's body than half the band's thickness (each said once by Strap).</summary>
        private int _lostSeats, _insidePoints;


        /// <summary>
        /// ROW FX-2: the factor a drape's row width and standoff take on this people: its HOST'S OWN RADIUS here over the
        /// reference radius its row was written for (bulk.hostRadius of the archetype's host word, Planoman's), each
        /// measured by the one rule bulk.hostRadius states (a loft part's widest section's smaller radius, a blob's
        /// smallest radius) on the part its first seat names. Where the catalog carries no bulk table (a frozen fixture
        /// written in plan units throughout, GearLayersConfig.OptionalLayersKeys) the people's gear scale is kept, as every
        /// plan-unit extent takes it; where it carries one but the archetype names no host the table has, that is one
        /// notice and the gear scale is used (G4: never a silent stand-in; JewelleryDrapeTests plants an amulet row with
        /// its host word taken out and reads this notice, and the gear-scale width, on a non-Planoman people). The second
        /// notice, a host part with no radius, guards a part the rule cannot measure: a loft with no sections, or a slab,
        /// facet or membrane (PartKind); every seat a shipped or plantable ribbon names is a loft or a blob with sections
        /// (a seat on any other kind then stops the build at the seat's own surface read, PieceBuilder.BaseGeometry.Surface,
        /// which reads it as a loft), so it is a guard for a future part kind, never reached by data today.
        /// </summary>
        private double RibbonHostScale(double gear)
        {
            if (_cfg.Bulk is not { } bulk) return gear;
            var seats = SeatsOf(_a, _cfg, _geo, []);
            var word = bulk.Hosts.TryGetValue(_a.AssetId, out var w) ? w : bulk.Hosts.TryGetValue(GearLayers.BaseOf(_a.AssetId), out w) ? w : null;
            if (word is null || !bulk.HostRadius.TryGetValue(word, out var reference) || !(reference > 0) || seats.Count == 0
                || !_geo.Parts.TryGetValue(seats[0].Part, out var def))
            {
                _notices.Add($"[layers] {_a.PieceId}: the {_a.Kind} names no host of bulk.hostRadius it can be sized from ({word ?? "(none)"}); its width and standoff take the people's gear scale (G4)");
                return gear;
            }
            double radius = def switch
            {
                LoftDef l => l.Prof.Length > 0 ? l.Prof.Max(k => Math.Min(k.A, k.B)) : 0,
                BlobDef b => Math.Min(b.Radii.X, Math.Min(b.Radii.Y, b.Radii.Z)),
                _ => 0,
            };
            if (!(radius > 0))
            {
                _notices.Add($"[layers] {_a.PieceId}: the {_a.Kind}'s host part {seats[0].Part} has no radius to size it from; its width and standoff take the people's gear scale (G4)");
                return gear;
            }
            return radius / reference;
        }

        // ---- archetype parts (C-4) -----------------------------------------------------------------------------------

        /// <summary>
        /// An archetype's own <c>parts</c> (the cap's bill, the great helm's eye slit, the visor's slits, the straw hat's
        /// brim, the pack's bedroll): each a species part placed AT a point the asset publishes (C-4: a free child of its
        /// host asset), its centre or control points offset from that point in body axes, its surface its own row's.
        /// <para>C-4's second clause (AR2a-fix): a free child is ROOTED at least <c>layering.noFloat.childRoot</c> (0.25)
        /// inside its host (MVT M1). The row's offset is data, so the builder measures rather than moves: the child's
        /// MASS volume is sampled over its own shape (<see cref="ChildSamples"/>) and each sample is read against the
        /// host's outer surface on the landmark's part (<see cref="InsideHost"/>); a child under the fraction is one
        /// notice naming the fraction and the row (D21), drawn where its row puts it, so a bill offset clear of its cap is
        /// loud in the build and in the notice count, never a plausible float. A <c>void</c> child (an eye slit) is a cut,
        /// not a volume, and is not measured.</para>
        /// </summary>
        private void Children()
        {
            if (_a.Params["parts"] is not JsonArray parts) return;
            foreach (var node in parts)
            {
                if (node is not JsonObject src) continue;
                var at = src["at"] is JsonValue av && av.TryGetValue<string>(out var aw) ? aw : null;
                var anchor = at is null ? null : AssetField.Landmark(_a, at, _geo, _canon, _t, _cfg);
                if (anchor is not { } landmark)
                {
                    _notices.Add($"[layers] {_a.PieceId}: part '{src["id"]}' is at '{at}', which this asset does not publish; it is not drawn (D21)");
                    continue;
                }
                var point = landmark.P;
                var json = (JsonObject)src.DeepClone();
                var id = $"{_a.PieceId}.{(json["id"] is JsonValue iv && iv.TryGetValue<string>(out var ids) ? ids : "part")}";
                foreach (var k in new[] { "at", "_", "surface", "off" }) json.Remove(k);
                var off = src["off"] is JsonArray oa ? Vec(oa) : Vector3.Zero;
                json["id"] = id;
                json["swatch"] = src["surface"] is JsonValue sv && sv.TryGetValue<string>(out var surf) ? surf : Surface;
                // ROW FX-2: a child hung at a RIBBON's seat (an amulet's pendant at point.seat.0) hangs off a cord that lies on
                // its host chain's body, so where its row's offset puts a point of it inside that body (a pendant dropped below
                // the collar meets the chest as it bulges forward) the point rests on the body instead (BodyHull.LayOn, then
                // out by the stack under the seat along the body's normal): the child lies against the chest, half in it like every rooted child, never
                // swallowed by it. A point the body does not bury stays where the row puts it, so a row offset clear of
                // the body is still measured below as floating, never hidden. Every other landmark is untouched.
                Vector3 Rest(Vector3 q) => landmark.OnBody && BodyHull.Of(_geo, landmark.Part).LayOn(q, RootIn) is { } laid ? laid.P + laid.N * (float)landmark.T : q;
                if (json["center"] is JsonArray ca) json["center"] = V(Rest(point + off + Vec(ca)));
                if (json["ctrl"] is JsonArray ctrl)
                    json["ctrl"] = new JsonArray(ctrl.OfType<JsonArray>().Select(c => (JsonNode)V(Rest(point + off + Vec(c)))).ToArray());
                // ROW FX-2: a child hung at a ribbon's seat rides the seat's own joint (LandmarkPoint.Rides), so a bracelet's
                // bead goes where the wrist goes; the cover rule below had sent a coverless ribbon's child to spine.2, and the
                // bead hung in the air beside the posed figure (capture capFinal, near_tq, every people).
                json["rides"] ??= landmark.Rides ?? (_a.Cover.Count > 0 ? _geo.RidesAt(_a.Cover[0].Part, 0.5) : "spine.2");
                json[LayerGeometry.FrameKey] = LayerGeometry.BindFrame;
                var kind = json["kind"] is JsonValue kv && kv.TryGetValue<string>(out var kk) ? kk : "slab";
                var voidPart = json["swatch"]!.GetValue<string>() == "void";
                var isMass = kind is "loft" or "blob" or "slab" && !voidPart;
                if (isMass)
                {
                    var rooted = RootedIn(json, kind, landmark);
                    var asks = _cfg.Layering.NoFloat.ChildRoot;
                    if (rooted + 1e-9 < asks)
                        _notices.Add($"[layers] {_a.PieceId}: part '{id}' at '{at}' is rooted {Fmt(rooted * 100)}% inside its host, under the {Fmt(asks * 100)}% C-4 asks (layering.noFloat.childRoot); it is drawn where its row puts it, floating (D21)");
                }
                Group(_groups.Count > 0 ? _groups[0].Part : "").Add(new KitForm
                {
                    Kind = KitFormKind.Part, Json = json, Id = id, PartKind = kind, IsMass = isMass,
                });
            }
        }

        /// <summary>The fraction of a MASS child's sampled volume that lies inside its host's outer surface (C-4).</summary>
        private double RootedIn(JsonObject json, string kind, AssetField.LandmarkPoint landmark)
        {
            var samples = ChildSamples(json, kind);
            return samples.Count == 0 ? 1 : (double)samples.Count(p => InsideHost(p, landmark)) / samples.Count;
        }

        /// <summary>
        /// Whether a point lies inside the host's outer surface on the landmark's part: the host is its body part grown by
        /// the host's thickness at the landmark (a head shell's size and crown raise counted in, the raise along the up
        /// share of the direction, a pointed dome). A blob host is read along the ray from the blob's centre; a loft host
        /// radially in the section through the point's nearest axis point, in the theta frame the builder places with
        /// (<see cref="LayerGeometry.Dir"/>), so a sample's reach compares with the surface reach in its own direction.
        /// The root allowance (<see cref="RootIn"/>) is the same one every seated part sinks by.
        /// </summary>
        private bool InsideHost(Vector3 p, AssetField.LandmarkPoint landmark)
        {
            // ROW FX-2: a ribbon's seat lies on its host's body (the host's chain, BodyHull), so a child hung there is
            // rooted in that body grown by the stack under the seat, the surface it rests on, never in the seat part's own
            // analytic surface (the collar's neck lies under the trapezius and the chest).
            if (landmark.OnBody) return BodyHull.Of(_geo, landmark.Part).Distance(p) <= landmark.T + RootIn;
            var part = landmark.Part;
            if (!_geo.Parts.TryGetValue(part, out var def)) return false;
            if (def is BlobDef blob)
            {
                var v = p - blob.Center;
                var len = v.Length();
                if (len < 1e-6f) return true;
                var dir = v / len;
                var reach = (_geo.Surface(part, 0, dir, landmark.T) - blob.Center).Length() + Math.Max(0, landmark.Raise) * Math.Max(0, dir.Y);
                return len <= reach + RootIn;
            }
            var spline = _geo.LoftSpline(_geo.Loft(part));
            var best = 0.0;
            var bd = double.MaxValue;
            for (var k = 0; k <= 200; k++)
            {
                var d = (spline.PointAt(k / 200f) - p).LengthSquared();
                if (d < bd) { bd = d; best = k / 200.0; }
            }
            var axis = spline.PointAt((float)best);
            var w = p - axis;
            var d0 = LayerGeometry.Dir(_geo, part, best, 0);
            var d90 = LayerGeometry.Dir(_geo, part, best, 90);
            var theta = Wrap(Math.Atan2(w.Dot(d90), w.Dot(d0)) * 180 / Math.PI);
            var radial = LayerGeometry.Dir(_geo, part, best, theta);
            var surface = _geo.Surface(part, best, radial, landmark.T);
            return w.Dot(radial) <= (surface - axis).Dot(radial) + RootIn;
        }

        /// <summary>
        /// Points over a child's volume, in body axes as the child is placed (<see cref="LayerGeometry.BindFrame"/>): a slab
        /// on a 5 x 5 x 5 grid of its box (its <c>rot</c> applied as the species parser applies it); a blob on a 7 x 7 x 7
        /// grid of its box kept inside its ellipsoid; a loft along its control polyline every quarter segment, each station
        /// its centre and two rings of eight at the profile's full and half radii, the profile interpolated by its s.
        /// Deterministic; a few hundred points at most, so the measure costs nothing beside the build.
        /// </summary>
        private static List<Vector3> ChildSamples(JsonObject json, string kind)
        {
            var pts = new List<Vector3>();
            if (kind == "slab" && json["center"] is JsonArray sc && json["half"] is JsonArray sh)
            {
                var c = Vec(sc);
                var h = Vec(sh);
                var rot = json["rot"] is JsonArray ra && ra.Count == 3
                    ? PieceRotation.FromEulerDegrees(Num(ra[0]) ?? 0, Num(ra[1]) ?? 0, Num(ra[2]) ?? 0) : PieceRotation.FromEulerDegrees(0, 0, 0);
                for (var i = -2; i <= 2; i++)
                    for (var j = -2; j <= 2; j++)
                        for (var k = -2; k <= 2; k++)
                            pts.Add(c + rot.Apply(new Vector3(h.X * i / 2f, h.Y * j / 2f, h.Z * k / 2f)));
                return pts;
            }
            if (kind == "blob" && json["center"] is JsonArray bc)
            {
                var c = Vec(bc);
                var r = json["radii"] is JsonArray br ? Vec(br) : new Vector3(0.01f, 0.01f, 0.01f);
                for (var i = -3; i <= 3; i++)
                    for (var j = -3; j <= 3; j++)
                        for (var k = -3; k <= 3; k++)
                            if (i * i + j * j + k * k <= 9) pts.Add(c + new Vector3(r.X * i / 3f, r.Y * j / 3f, r.Z * k / 3f));
                return pts;
            }
            if (kind == "loft" && json["ctrl"] is JsonArray ctrl && ctrl.Count >= 2)
            {
                var path = ctrl.OfType<JsonArray>().Select(Vec).ToList();
                var prof = (json["prof"] as JsonArray)?.OfType<JsonArray>()
                    .Select(row => (S: Num(row[0]) ?? 0, A: Num(row[1]) ?? 0, B: Num(row[2]) ?? 0)).OrderBy(x => x.S).ToList() ?? [];
                var total = 0.0;
                for (var i = 1; i < path.Count; i++) total += (path[i] - path[i - 1]).Length();
                if (total < 1e-9) return pts;
                (double A, double B) Radii(double s)
                {
                    if (prof.Count == 0) return (0.01, 0.01);
                    if (s <= prof[0].S) return (prof[0].A, prof[0].B);
                    for (var i = 1; i < prof.Count; i++)
                        if (s <= prof[i].S)
                        {
                            var f = (s - prof[i - 1].S) / Math.Max(1e-9, prof[i].S - prof[i - 1].S);
                            return (prof[i - 1].A + (prof[i].A - prof[i - 1].A) * f, prof[i - 1].B + (prof[i].B - prof[i - 1].B) * f);
                        }
                    return (prof[^1].A, prof[^1].B);
                }
                var up = new Vector3(0, 1, 0);
                var run = 0.0;
                for (var i = 1; i < path.Count; i++)
                {
                    var seg = path[i] - path[i - 1];
                    var len = seg.Length();
                    if (len < 1e-9f) continue;
                    var tangent = seg / len;
                    var helper = Math.Abs(tangent.Y) < 0.9f ? up : new Vector3(1, 0, 0);
                    var u = tangent.Cross(helper).Normalized();
                    var v = tangent.Cross(u).Normalized();
                    var last = i == path.Count - 1;
                    for (var q = 0; q < (last ? 5 : 4); q++)
                    {
                        var f = q / 4.0;
                        var centre = path[i - 1] + seg * (float)f;
                        var (a, b) = Radii((run + len * f) / total);
                        pts.Add(centre);
                        for (var ring = 1; ring <= 2; ring++)
                            for (var k = 0; k < 8; k++)
                            {
                                var ang = k * Math.PI / 4;
                                pts.Add(centre + u * (float)(a * Math.Cos(ang) * ring / 2) + v * (float)(b * Math.Sin(ang) * ring / 2));
                            }
                    }
                    run += len;
                }
            }
            return pts;
        }

        // ---- fans, holes and the level masks -------------------------------------------------------------------------

        /// <summary>One open sector of a span: canonical s (or a blob's y) from <see cref="S0"/> to <see cref="S1"/>, theta
        /// from <see cref="Th0"/> to <see cref="Th1"/> (degrees, Th1 above Th0, possibly past 360), and how narrow the opening
        /// is in plan units (the smaller of its width round the section and its height along the part).</summary>
        internal sealed record Hole(double S0, double S1, double Th0, double Th1, double Narrow);

        /// <summary>
        /// The open sectors of a part's span (spec 3.8.3): the span cut at every cell end in s and every arc end in theta
        /// into atoms, each atom open when no cell holds its middle; open atoms of one s band merged round the section, and
        /// one band's arc carried down every band below with the same arc (one opening, one height), so the narrowness a
        /// level mask reads is the opening's own.
        /// </summary>
        private List<Hole> Holes(string part, IReadOnlyList<CoverCell> cells, double s0, double s1)
        {
            var sb = new SortedSet<double> { R9(s0), R9(s1) };
            foreach (var c in cells)
                foreach (var s in new[] { c.S0, c.S1 })
                    if (double.IsFinite(s) && s > s0 && s < s1) sb.Add(R9(s));
            var tb = new SortedSet<double> { 0 };
            foreach (var c in cells)
                if (c.Th1 - c.Th0 < 360 - 1e-9)
                {
                    tb.Add(R9(Wrap(c.Th0)));
                    tb.Add(R9(Wrap(c.Th1)));
                }
            tb.Remove(360);
            var ss = sb.ToList();
            var ts = tb.ToList();
            var arcs = new List<(double Sa, double Sb, double Ta, double Tb)>();
            for (var i = 0; i + 1 < ss.Count; i++)
            {
                var sm = (ss[i] + ss[i + 1]) / 2;
                var open = new bool[ts.Count];
                for (var j = 0; j < ts.Count; j++)
                {
                    var ta = ts[j];
                    var tbb = j + 1 < ts.Count ? ts[j + 1] : ts[0] + 360;
                    var tm = Wrap((ta + tbb) / 2);
                    open[j] = !LayerCoverage.Contains(cells, part, sm, tm);
                }
                if (open.All(o => !o)) continue;
                if (open.All(o => o))
                {
                    arcs.Add((ss[i], ss[i + 1], 0, 360));
                    continue;
                }
                // Merge round the section: start at a closed atom so a run never straddles the start.
                var start = Array.FindIndex(open, o => !o);
                var j0 = -1;
                for (var q = 1; q <= ts.Count; q++)
                {
                    var j = (start + q) % ts.Count;
                    if (open[j] && j0 < 0) j0 = j;
                    var endHere = j0 >= 0 && (!open[(j + 1) % ts.Count] || q == ts.Count);
                    if (endHere)
                    {
                        var ta = ts[j0];
                        var tEnd = j + 1 < ts.Count ? ts[j + 1] : ts[0] + 360;
                        if (tEnd <= ta) tEnd += 360;
                        arcs.Add((ss[i], ss[i + 1], ta, tEnd));
                        j0 = -1;
                    }
                }
            }
            // One opening, one height: bands sharing an arc are one hole.
            var holes = new List<Hole>();
            foreach (var g in arcs.GroupBy(a => (R9(a.Ta), R9(a.Tb))))
            {
                var runs = g.OrderBy(a => a.Sa).ToList();
                var k = 0;
                while (k < runs.Count)
                {
                    var a = runs[k];
                    var sEnd = a.Sb;
                    var m = k + 1;
                    while (m < runs.Count && Math.Abs(runs[m].Sa - sEnd) < 1e-9) sEnd = runs[m++].Sb;
                    var narrow = Narrowness(part, a.Sa, sEnd, a.Ta, a.Tb);
                    for (var q = k; q < m; q++) holes.Add(new Hole(runs[q].Sa, runs[q].Sb, runs[q].Ta, runs[q].Tb, narrow));
                    k = m;
                }
            }
            return holes;
        }

        /// <summary>How narrow an opening is (plan): its width round the section at the shell's surface, and its height
        /// along the part; the smaller one decides whether a level can make the cut (two cells, D175).</summary>
        private double Narrowness(string part, double sa, double sb, double ta, double tb)
        {
            var sm = (sa + sb) / 2;
            var smb = LayerGeometry.BodyS(_canon, part, sm);
            var c = _geo.Centre(part, smb);
            var r = 0.0;
            foreach (var th in new[] { ta, (ta + tb) / 2, tb })
                r = Math.Max(r, (_geo.Surface(part, smb, LayerGeometry.Dir(_geo, part, smb, th), _t.At(part, sm, Wrap(th))) - c).Length());
            var width = tb - ta >= 360 - 1e-9 ? double.PositiveInfinity : r * (tb - ta) * Math.PI / 180;
            var height = (_geo.Centre(part, LayerGeometry.BodyS(_canon, part, sb)) - _geo.Centre(part, LayerGeometry.BodyS(_canon, part, sa))).Length();
            return Math.Min(width, height);
        }

        /// <summary>A blob's open regions: its coverage cut into y bands and phi arcs, an open atom carved (a cap's face and
        /// cheeks, a hood's face).</summary>
        private List<Hole> BlobHoles(string part, IReadOnlyList<CoverCell> cells)
        {
            var blob = (BlobDef)_geo.Parts[part];
            var lo = -blob.Radii.Y - 0.1;
            var hi = blob.Radii.Y + 0.1;
            var clamped = cells.Select(c => c with { S0 = Math.Max(lo, c.S0), S1 = Math.Min(hi, c.S1) }).ToList();
            return Holes(part, clamped, lo, hi).Select(h => h with { Narrow = double.PositiveInfinity }).ToList();
        }

        /// <summary>A blob region (a face opening) as a hole: its y band and phi arc.</summary>
        private static Hole HoleOfRegion(RegionRow r)
        {
            var (lo, hi) = (r.Lo.Landmark is not null ? -1.0 : r.Lo.Value, r.Hi.Landmark is not null ? 1.0 : r.Hi.Value);
            var arc = r.Arc ?? (0, 360);
            var a0 = arc.A0;
            var a1 = arc.A1 < a0 ? arc.A1 + 360 : arc.A1;
            return new Hole(lo, hi, a0, a1, double.PositiveInfinity);
        }

        private static List<Hole> Distinct(List<Hole> holes)
        {
            var list = new List<Hole>();
            foreach (var h in holes)
                if (!list.Any(x => Math.Abs(x.S0 - h.S0) < 1e-9 && Math.Abs(x.S1 - h.S1) < 1e-9 && Math.Abs(x.Th0 - h.Th0) < 1e-9 && Math.Abs(x.Th1 - h.Th1) < 1e-9))
                    list.Add(h);
            return list;
        }

        /// <summary>
        /// D175: which openings each level makes. A cut narrower than two cells of a level is not made there (LOD0, LOD1 and
        /// LOD2 by the build's lattice; LOD-H and LOD-V by the library's divisors of LOD0's cell). The levels are grouped by
        /// the set of openings they make, in the canonical mask order (h v 0 1 2), one shell copy per group: with one group
        /// the asset is one shell and no mask is written.
        /// </summary>
        private List<(string Letters, List<Hole> Made)> MaskGroups(List<Hole> holes)
        {
            var cells = _kit.Lattice(_body.Race, _body.Build).Cells;
            var levels = _details?.Levels;
            var size = new (char Letter, double Cell)[]
            {
                ('h', levels is { HCellDiv: > 0 } ? cells[0] / levels.HCellDiv : 0),
                ('v', levels is { VArmCellDiv: > 0 } ? cells[0] / levels.VArmCellDiv : 0),
                ('0', cells[0]), ('1', cells.Length > 1 ? cells[1] : cells[0]), ('2', cells.Length > 2 ? cells[2] : cells[0]),
            };
            var groups = new List<(string Letters, List<Hole> Made)>();
            foreach (var (letter, cell) in size)
            {
                var made = holes.Where(h => h.Narrow >= 2 * cell - 1e-9).ToList();
                var g = groups.FindIndex(x => x.Made.Count == made.Count && x.Made.All(made.Contains));
                if (g >= 0) groups[g] = (groups[g].Letters + letter, groups[g].Made);
                else groups.Add((letter.ToString(), made));
            }
            return groups.Count == 1 ? [("", groups[0].Made)] : groups;
        }

        /// <summary>
        /// The masked gap paint (D175) of the openings a level does not cut: a <c>set</c> region over each opening's span
        /// of the loft's own s and its arc of section angle (as cos and the sign of the normalised z, the body system's
        /// region predicates). D175 wanted it "in the lower stratum's swatch"; which swatch lies beneath depends on the
        /// OTHER slots (a chest swap changes it), so the piece would have to bake a key that assembly replaces, and until
        /// row W3 nothing did: AR2a-fix painted the MISS swatch with one notice per part (request AR2a-1).
        /// <para>ROW W3 (the paint kind and the base suit; PROPOSAL 3.2 step 2: "a cut too narrow to mesh shows the suit
        /// instead of today's magenta miss swatch, which closes request AR2a-1"): the region is painted in the GAP SURFACE,
        /// <c>layering.gapSurface</c> (the shipped word <c>suit</c>), a row of material-palette.json <c>surfaceRoles</c>
        /// whose colour role (<c>base</c>, the near-black cloth) the piece builder bakes through the colour model
        /// (PieceBuilder.RoleSurfaceColour), banded and muted as every surface is. The suit is what every gap of the thin
        /// method shows, so a masked armhole at LOD1 reads as the opening it is, dark under the plate, and it is the one
        /// colour that is right whatever the other slots wear. The word is data: a look that wants the stratum's own colour
        /// in its gaps is a different word, never an edit here.</para>
        /// </summary>
        private JsonArray GapPaint(string part, List<Hole> holes, double s0, double s1)
        {
            var regions = new JsonArray();
            var b0 = LayerGeometry.BodyS(_canon, part, s0);
            var b1 = LayerGeometry.BodyS(_canon, part, s1);
            var len = Math.Max(1e-9, b1 - b0);
            foreach (var h in holes)
            {
                var sa = Math.Clamp((LayerGeometry.BodyS(_canon, part, h.S0) - b0) / len, 0, 1);
                var sbv = Math.Clamp((LayerGeometry.BodyS(_canon, part, h.S1) - b0) / len, 0, 1);
                var sm = LayerGeometry.BodyS(_canon, part, (h.S0 + h.S1) / 2);
                var phis = new[] { h.Th0, (h.Th0 + h.Th1) / 2, h.Th1 }.Select(th => LayerGeometry.SectionAngleDeg(_geo, part, sm, Wrap(th))).ToArray();
                // The arc in section angle runs from the first to the last through the middle (either way round).
                var a = phis[0];
                var mid = Wrap(phis[1] - a);
                var end = Wrap(phis[2] - a);
                var (lo, hi) = mid <= end ? (a, a + end) : (phis[2], phis[2] + Wrap(a - phis[2]));
                foreach (var (x0, x1) in Halves(lo, hi))
                {
                    var upper = x0 < 180 - 1e-9;
                    var c0 = Math.Cos(x0 * Math.PI / 180);
                    var c1 = Math.Cos(x1 * Math.PI / 180);
                    regions.Add(new JsonObject
                    {
                        ["kind"] = "set", ["swatch"] = _cfg.Layering.GapSurface,
                        ["when"] = new JsonObject
                        {
                            ["s"] = new JsonArray(R6(sa), R6(sbv)),
                            ["cos"] = new JsonArray(R6(Math.Min(c0, c1)), R6(Math.Max(c0, c1))),
                            ["lz"] = upper ? new JsonArray(0.0, 1e6) : new JsonArray(-1e6, 0.0),
                        },
                    });
                }
            }
            return regions;
        }

        /// <summary>A section-angle arc split at 0 and 180 into pieces inside one half (cos is monotone there).</summary>
        private static IEnumerable<(double, double)> Halves(double lo, double hi)
        {
            var cuts = new List<double> { lo };
            for (var k = (int)Math.Floor(lo / 180) + 1; k * 180 < hi - 1e-9; k++) cuts.Add(k * 180);
            cuts.Add(hi);
            for (var i = 0; i + 1 < cuts.Count; i++)
            {
                var a = Wrap(cuts[i]);
                var b = a + (cuts[i + 1] - cuts[i]);
                yield return (a, b);
            }
        }

        /// <summary>
        /// A subtract fan (spec 3.8.3): radial slabs riding the part's joint, at most <c>layering.sector.maxDeg</c> apart,
        /// one fan per <c>layering.sector.spanStep</c> of s, bounded to the part, carving the shell named
        /// <paramref name="carves"/> where the coverage leaves the sector open. Each slab runs from just inside the axis to
        /// past the shell's surface; its sides meet the sector's ends at the shell's surface, so the cut wall stands where
        /// the coverage ends. On a blob the axis is the blob's vertical through its centre, s its height.
        /// </summary>
        private IEnumerable<KitForm> Fan(string part, Hole h, string carves, string? lods, Vector3? blobCentre = null, Vector3? blobRadii = null)
        {
            var maxDeg = _cfg.Layering.Sector.MaxDeg > 0 ? _cfg.Layering.Sector.MaxDeg : 20;
            var step = _cfg.Layering.Sector.SpanStep > 0 ? _cfg.Layering.Sector.SpanStep : 0.1;
            var blob = _geo.Parts[part] as BlobDef;
            var span = h.Th1 - h.Th0;
            var n = Math.Max(1, (int)Math.Ceiling(span / maxDeg - 1e-9));
            var delta = span / n;
            var chunks = blob is null ? Math.Max(1, (int)Math.Ceiling((h.S1 - h.S0) / step - 1e-9)) : 1;
            for (var ci = 0; ci < chunks; ci++)
            {
                var ca = h.S0 + (h.S1 - h.S0) * ci / chunks;
                var cb = h.S0 + (h.S1 - h.S0) * (ci + 1) / chunks;
                Vector3 c0, c1;
                string rides;
                if (blob is not null)
                {
                    var bc = blobCentre ?? blob.Center;
                    var yb = (float)Math.Max(ca, -(blobRadii?.Y ?? blob.Radii.Y) - 0.05);
                    var yt = (float)Math.Min(cb, (blobRadii?.Y ?? blob.Radii.Y) + 0.05);
                    c0 = bc + new Vector3(0, yb, 0);
                    c1 = bc + new Vector3(0, yt, 0);
                    rides = blob.Rides ?? "head.0";
                }
                else
                {
                    c0 = _geo.Centre(part, LayerGeometry.BodyS(_canon, part, ca));
                    c1 = _geo.Centre(part, LayerGeometry.BodyS(_canon, part, cb));
                    rides = _geo.RidesAt(part, LayerGeometry.BodyS(_canon, part, (ca + cb) / 2));
                }
                var axis = c1 - c0;
                var len = axis.Length();
                if (len < 1e-6) continue;
                var T = axis / len;
                var mid = (c0 + c1) / 2;
                var sm = (ca + cb) / 2;
                var smb = blob is null ? LayerGeometry.BodyS(_canon, part, sm) : 0;
                // The shell's surface radius at the sector's ends (where the cut wall must stand) and its largest radius.
                double RadiusAt(double th)
                {
                    if (blob is not null)
                    {
                        var r = blobRadii ?? blob.Radii;
                        var d = LayerGeometry.BlobDir(part, th, 0);
                        return Math.Sqrt(d.X * d.X * r.X * r.X + d.Z * d.Z * r.Z * r.Z);
                    }
                    var dd = LayerGeometry.Dir(_geo, part, smb, Wrap(th));
                    return (_geo.Surface(part, smb, dd, _t.At(part, sm, Wrap(th))) - _geo.Centre(part, smb)).Length();
                }
                var rOut = 0.0;
                for (var q = 0; q <= 8; q++) rOut = Math.Max(rOut, RadiusAt(h.Th0 + span * q / 8));
                var rEdge = Math.Max(RadiusAt(h.Th0), RadiusAt(h.Th1));
                rOut += FanMargin;
                // THE SLAB LAYOUT. A slab's side is a plane, so its angular reach falls with radius (atan(hz / r)): slabs
                // whose sides just meet at the shell's surface leave a sliver of shell standing between them just outside
                // it. So every slab is wide enough to overlap its neighbour out to the fan's full reach (hz from rOut, plus
                // 15%), and the two end slabs are pulled in until their outer sides land exactly on the sector's ends at the
                // shell's surface (rEdge): the cut wall stands where the coverage ends, and no skin is left in the opening.
                // One slab alone is the sector itself at rEdge.
                var hz = n == 1 ? rEdge * Math.Tan(span * Math.PI / 360) : rOut * Math.Tan(delta * Math.PI / 360) * 1.15;
                var endIn = n == 1 ? span / 2 : Math.Atan(hz / Math.Max(1e-6, rEdge)) * 180 / Math.PI;
                for (var k = 0; k < n; k++)
                {
                    var th = Wrap(n == 1 ? h.Th0 + span / 2 : h.Th0 + endIn + (span - 2 * endIn) * k / (n - 1));
                    var dir = blob is not null ? LayerGeometry.BlobDir(part, th, 0) : LayerGeometry.Dir(_geo, part, smb, th);
                    dir = (dir - T * dir.Dot(T)).Normalized();
                    var hx = rOut / 2 + FanMargin;
                    var hy = len / 2 + (blob is null ? 0.002 : 0);
                    var x = dir;
                    var y = T;
                    var z = x.Cross(y).Normalized();
                    var json = new JsonObject
                    {
                        ["id"] = $"{carves}.fan.{Fmt(h.S0)}.{Fmt(h.Th0)}.{ci}.{k}", ["kind"] = "slab",
                        ["center"] = V(mid + dir * (float)(rOut / 2)), ["half"] = new JsonArray(R6(hx), R6(hy), R6(Math.Max(hz, 0.002))),
                        ["rot"] = DetailBuilder.Euler(x, y, z), ["rides"] = rides, ["swatch"] = Surface,
                        [LayerGeometry.FrameKey] = LayerGeometry.BindFrame,
                    };
                    if (lods is not null) json["lods"] = lods;
                    yield return new KitForm
                    {
                        Kind = KitFormKind.Cut, Json = json, Id = json["id"]!.GetValue<string>(), PartKind = "slab", CutIn = carves, CutK = 0,
                    };
                }
            }
        }

        /// <summary>How far past the shell's largest radius (and inside the axis) a fan's slab reaches: far enough that the
        /// lattice never leaves a skin of the shell standing in the sector, near enough that no slab reaches another part
        /// of the piece (one piece per part keeps every other shell out of its bounds anyway).</summary>
        private const double FanMargin = 0.012;

        // ---- small readers -------------------------------------------------------------------------------------------

        private static IEnumerable<string> PartsOf(IReadOnlyList<CoverCell> cover)
        {
            var seen = new List<string>();
            foreach (var c in cover)
                if (!seen.Contains(c.Part)) seen.Add(c.Part);
            return seen;
        }

        private static IEnumerable<string> Words(JsonNode? n)
        {
            if (n is JsonArray a)
                foreach (var x in a)
                    if (x is JsonValue v && v.TryGetValue<string>(out var s)) yield return s;
        }

        private Vector3 Horizontal(Vector3 d)
        {
            var h = new Vector3(d.X, 0, d.Z);
            return h.LengthSquared() > 1e-8f ? h.Normalized() : new Vector3(1, 0, 0);
        }

        private static double SAt(BodyGeometry.BoneSpline spline, double y)
        {
            var y0 = spline.PointAt(0).Y;
            var y1 = spline.PointAt(1).Y;
            var rising = y1 > y0;
            double lo = 0, hi = 1;
            for (var i = 0; i < 48; i++)
            {
                var m = (lo + hi) / 2;
                var ym = spline.PointAt((float)m).Y;
                if (ym < y == rising) lo = m; else hi = m;
            }
            return (lo + hi) / 2;
        }

        private static double LerpAngle(double a, double b, double f)
        {
            var d = ((b - a) % 360 + 540) % 360 - 180;
            return Wrap(a + d * f);
        }

        /// <summary>A number keyed by side angle (spec 3.8.3: "a number or keyed by side angle and interpolated"): the
        /// number itself, else linear between the two keys that bracket the angle (held past the ends).</summary>
        internal static double? ByAngle(JsonNode? n, double angle)
        {
            if (Num(n) is { } v) return v;
            if (n is not JsonObject o) return null;
            var keys = o.Select(kv => (A: double.TryParse(kv.Key, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) ? a : double.NaN, V: Num(kv.Value)))
                        .Where(k => double.IsFinite(k.A) && k.V is not null).Select(k => (k.A, V: k.V!.Value)).OrderBy(k => k.A).ToList();
            if (keys.Count == 0) return null;
            if (angle <= keys[0].A) return keys[0].V;
            for (var i = 1; i < keys.Count; i++)
                if (angle <= keys[i].A)
                    return keys[i - 1].V + (keys[i].V - keys[i - 1].V) * (angle - keys[i - 1].A) / Math.Max(1e-9, keys[i].A - keys[i - 1].A);
            return keys[^1].V;
        }
    }

    // ---- numbers, as the piece builder writes them ------------------------------------------------------------------

    /// <summary>A hang row's value keyed by side angle (<c>FormBuilder.ByAngle</c>), for the bench that writes the
    /// placement contract (request AR/4: a lower hang's reach at a side is read from its own keyed rows).</summary>
    internal static double? SideKeyed(JsonNode? n, double angle) => FormBuilder.ByAngle(n, angle);

    internal static double? Num(JsonNode? n)
        => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    internal static double R6(double v)
    {
        var r = Math.Round(v, 6, MidpointRounding.AwayFromZero);
        return r == 0 ? 0 : r;
    }

    internal static double R9(double v) => Math.Round(v, 9, MidpointRounding.AwayFromZero) + 0.0;

    internal static double Wrap(double deg) => ((deg % 360) + 360) % 360;

    /// <summary>Whether a cell's arc holds a body theta.</summary>
    internal static bool ArcHas(CoverCell c, double theta) => LayerGeometry.ArcContains(c.Th0, c.Th1, theta);

    internal static string Fmt(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    internal static JsonArray V(Vector3 v) => new(R6(v.X), R6(v.Y), R6(v.Z));

    internal static Vector3 Vec(JsonArray a)
        => new((float)(Num(a[0]) ?? 0), (float)(Num(a[1]) ?? 0), (float)(Num(a[2]) ?? 0));

    internal static string Cap(CapKind k) => k.ToString().ToLowerInvariant();

    /// <summary>A blob's rotation as the body system's Euler degrees (PieceBuilder's BlobShellJson rule, the same
    /// conversion, so a bucket and a shell of one blob turn alike).</summary>
    private static JsonArray Euler(Quaternion q)
    {
        var (x, y, z) = PieceRotation.FromQuaternion(q).ToEulerDegrees();
        return new JsonArray(R6(x), R6(y), R6(z));
    }
}

/// <summary>
/// THE ASSET'S THICKNESS, as the placement states it (spec 3.8.2, D174): its effective outer t at a canonical (part, s,
/// theta), read from the placement's stations (linear in s between stations, periodic linear in theta round each), and
/// over bare skin (<see cref="StrataPlacer.TEff"/> with t_out 0) on a part the placement carries no station for. Also the
/// t UNDER the asset there (its t less its own profile), which a hang's top and a strap's seat stand on.
/// </summary>
internal sealed class LayerThickness
{
    private readonly LayerInstance _a;
    private readonly Dictionary<string, List<ThetaStation>> _byPart = new(StringComparer.Ordinal);

    public LayerThickness(LayerInstance a, LayerPlacement placement)
    {
        _a = a;
        foreach (var st in placement.Stations)
        {
            if (!_byPart.TryGetValue(st.Part, out var list)) _byPart[st.Part] = list = [];
            list.Add(st);
        }
        foreach (var list in _byPart.Values) list.Sort((x, y) => x.S.CompareTo(y.S));
    }

    /// <summary>The theta keys' angles: every <c>layering.sector.thetaStepDeg</c> round the section (36 at 10 degrees).</summary>
    public static IReadOnlyList<double> Thetas(GearLayersConfig cfg)
    {
        var step = cfg.Layering.Sector.ThetaStepDeg > 0 ? cfg.Layering.Sector.ThetaStepDeg : 10;
        var n = Math.Max(4, (int)Math.Round(360 / step));
        return Enumerable.Range(0, n).Select(k => k * 360.0 / n).ToList();
    }

    /// <summary>Whether the placement states the t on this part.</summary>
    public bool Stated(string part) => _byPart.ContainsKey(part);

    /// <summary>The asset's effective outer t at (part, s, theta).</summary>
    public double At(string part, double s, double thetaDeg)
    {
        if (!_byPart.TryGetValue(part, out var list) || list.Count == 0)
            return StrataPlacer.TEff(_a, part, s, thetaDeg, 0);
        if (s <= list[0].S) return KeyAt(list[0].Keys, thetaDeg);
        if (s >= list[^1].S) return KeyAt(list[^1].Keys, thetaDeg);
        for (var i = 1; i < list.Count; i++)
            if (s <= list[i].S)
            {
                var f = (s - list[i - 1].S) / Math.Max(1e-12, list[i].S - list[i - 1].S);
                var a = KeyAt(list[i - 1].Keys, thetaDeg);
                return a + (KeyAt(list[i].Keys, thetaDeg) - a) * f;
            }
        return KeyAt(list[^1].Keys, thetaDeg);
    }

    /// <summary>The t under the asset at (part, s, theta): its effective t less what its own profile adds there (the
    /// station keys are TEff over t_out, so t_out is the keys less the asset's own delta, relief and dome), never below 0.
    /// For a hang, whose station is on its hanger's part, the keys ARE the t under it (the writer's contract, AR/2).</summary>
    public double Under(string part, double s, double thetaDeg)
    {
        if (_a.Kind == "hang") return _byPart.ContainsKey(part) ? At(part, s, thetaDeg) : 0;
        var own = StrataPlacer.TEff(_a, part, s, thetaDeg, 0);
        return _byPart.ContainsKey(part) ? Math.Max(0, At(part, s, thetaDeg) - own) : 0;
    }

    private static double KeyAt(IReadOnlyList<(double ThetaDeg, double T)> keys, double deg)
    {
        if (keys.Count == 0) return 0;
        if (keys.Count == 1) return keys[0].T;
        var d = ((deg % 360) + 360) % 360;
        for (var i = 0; i < keys.Count; i++)
        {
            var a = keys[i];
            var b = keys[(i + 1) % keys.Count];
            var a0 = ((a.ThetaDeg % 360) + 360) % 360;
            var span = (((b.ThetaDeg - a.ThetaDeg) % 360) + 360) % 360;
            if (span <= 1e-12) continue;
            var at = (((d - a0) % 360) + 360) % 360;
            if (at <= span + 1e-12) return a.T + (b.T - a.T) * (at / span);
        }
        return keys[0].T;
    }
}

/// <summary>
/// THE LAYERED GEOMETRY RULES, ONE HOME (AR2a): the composed body a layer stands on, the canonical s map, and body theta
/// as a direction - read by LayerBuilder (the forms), AssetField (the anchors) and PieceBuilder's theta-key pass-through
/// alike, so the keys a shell is built with, the point an anchor publishes and the cut a fan makes all name one point.
/// </summary>
internal static class LayerGeometry
{
    /// <summary>The marker key of a layered part computed in the bind frame (PieceBuilder writes it as it is).</summary>
    public const string FrameKey = "_frame";

    /// <summary>The marker's one value.</summary>
    public const string BindFrame = "bind";

    private static readonly ConditionalWeakTable<PeopleKit, ConcurrentDictionary<(string, string, string), Lazy<PieceBuilder.BaseGeometry>>> Bases = new();
    private static readonly ConditionalWeakTable<PeopleKit, ConcurrentDictionary<(string, string, string), CanonMap>> Canons = new();

    /// <summary>The composed base body of (race, build, head), built once per kit (the piece builder's own type, so a
    /// seat, a shell and an anchor sample the very curve the mesher draws).</summary>
    public static PieceBuilder.BaseGeometry Base(PeopleKit kit, string race, string build, string head)
        => Bases.GetValue(kit, _ => new()).GetOrAdd((race, build, head), k => new Lazy<PieceBuilder.BaseGeometry>(
               () => new PieceBuilder.BaseGeometry(k.Item1, k.Item2, k.Item3, kit.BaseRecipe(k.Item1, k.Item2, k.Item3),
                                                   kit.BaseRow(k.Item1, k.Item2, k.Item3)),
               LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    /// <summary>D100's maps from the canonical body to (race, build, head) (RaceTree.Canon, the piece builder's very maps).</summary>
    public static CanonMap Canon(PeopleKit kit, string race, string build, string head)
        => Canons.GetValue(kit, _ => new()).GetOrAdd((race, build, head), k => RaceTree.Canon(kit.Catalog, k.Item1, k.Item2, k.Item3));

    /// <summary>A canonical bone s on a part, carried to the body (D100 rule 1): the rule of PieceBuilder's MapS (the torso
    /// on the spine, an arm or a leg on its own bone, every other part unmapped).</summary>
    public static double BodyS(CanonMap canon, string part, double s)
        => !canon.IsIdentity && MappedBone(part) is { } bone ? canon.BoneS(bone, s) : s;

    private static string? MappedBone(string part)
        => part == "torso" ? "spine"
         : part.StartsWith("arm.", StringComparison.Ordinal) || part.StartsWith("leg.", StringComparison.Ordinal) ? part
         : null;

    /// <summary>A <c>.X</c> name resolved to the asset's own side (a <c>.R</c> or <c>.L</c> asset), right for an unsided one.</summary>
    public static string Sided(string name, string assetId)
    {
        if (!name.Contains(".X", StringComparison.Ordinal)) return name;
        var side = assetId.EndsWith(".L", StringComparison.Ordinal) ? ".L" : ".R";
        return name.Replace(".X", side, StringComparison.Ordinal);
    }

    /// <summary>The part a shellWith companion is shelled with (D110: the race's map, else the kit's), or null for a part
    /// that is no companion.</summary>
    public static string? CompanionOf(PeopleKit kit, string race, string part)
    {
        var map = RaceTree.RaceOf(kit.Catalog, race)?.ShellWith ?? kit.Catalog.ShellWith;
        return map.TryGetValue(part, out var host) ? host : null;
    }

    /// <summary>The cells on one part as its body part reads them: on a BLOB, a cell written in canonical s (a region's
    /// companion named as a part, the deltoid of the shoulder cap) covers the whole blob height, since a blob has no
    /// bone s; every other cell as it is.</summary>
    public static List<CoverCell> OnPart(PieceBuilder.BaseGeometry geo, IEnumerable<CoverCell> cells)
        => cells.Select(c => geo.Parts.TryGetValue(c.Part, out var d) && d is BlobDef && !c.Blob
                                 ? c with { S0 = double.NegativeInfinity, S1 = double.PositiveInfinity, Blob = true } : c).ToList();

    /// <summary>A sided part (an arm, a leg, a hand, a foot, a trapezius, a deltoid) on the left: theta mirrors there.</summary>
    public static bool IsLeft(string part) => part.EndsWith(".L", StringComparison.Ordinal);

    /// <summary>The spline a SHELL of <paramref name="part"/> is drawn along (the bone's for a bone loft, as the mesher
    /// gives a shell with no frame of its own; the loft's own ctrl spline otherwise).</summary>
    private static BodyGeometry.BoneSpline ShellSpline(PieceBuilder.BaseGeometry geo, string part)
    {
        var l = geo.Loft(part);
        return l.Bone is { } b ? geo.Splines[b] : geo.LoftSpline(l);
    }

    /// <summary>
    /// BODY THETA AS A DIRECTION (spec 3.8.1): theta 0 the front, theta 90 the right on an unsided part (the torso, the
    /// neck) and the outer side on a sided one (mirrored on the left), each taken perpendicular to the part's axis at s:
    /// the front is the body's +x less its component along the axis, the side the body's +z (-z on the left) less its
    /// components along the axis and the front. On an arm in the A-pose bind that is the hanging frame turned by the bind
    /// splay (the turn is about x), and on a hunched torso the posture's turn (about z): the same directions those frames
    /// give, with no frame to keep in step.
    /// </summary>
    public static Vector3 Dir(PieceBuilder.BaseGeometry geo, string part, double sBody, double thetaDeg)
    {
        if (geo.Parts.TryGetValue(part, out var p) && p is BlobDef) return BlobDir(part, thetaDeg, 0);
        var T = ShellSpline(geo, part).FrameAt((float)Math.Clamp(sBody, 0, 1)).T.Normalized();
        var x = new Vector3(1, 0, 0);
        var f = x - T * x.Dot(T);
        if (f.LengthSquared() < 1e-6f) f = DetailBuilder.PerpendicularTo(T);
        f = f.Normalized();
        var z = new Vector3(0, 0, IsLeft(part) ? -1 : 1);
        var o = z - T * z.Dot(T) - f * z.Dot(f);
        if (o.LengthSquared() < 1e-6f) o = T.Cross(f);
        o = o.Normalized();
        var r = thetaDeg * Math.PI / 180;
        return (f * (float)Math.Cos(r) + o * (float)Math.Sin(r)).Normalized();
    }

    /// <summary>A blob's longitude as a direction (spec 3.8.1: phi 0 the front, 90 the right; mirrored on a left blob) at
    /// latitude <paramref name="latDeg"/>.</summary>
    public static Vector3 BlobDir(string part, double phiDeg, double latDeg)
    {
        var p = phiDeg * Math.PI / 180;
        var l = latDeg * Math.PI / 180;
        var z = Math.Sin(p) * Math.Cos(l) * (IsLeft(part) ? -1 : 1);
        return new Vector3((float)(Math.Cos(p) * Math.Cos(l)), (float)Math.Sin(l), (float)z).Normalized();
    }

    /// <summary>
    /// The point of a blob at longitude <paramref name="phiDeg"/> and height <paramref name="yRel"/> over its centre, on its
    /// surface grown by <paramref name="t"/>, and the outward direction there: the latitude whose surface point stands at
    /// that height, found by bisection on the body system's own superellipsoid radius (BaseGeometry.Surface), so a plate
    /// across the back of a hand or a head-shell anchor sits on the blob at every height, never on its equator's radius.
    /// </summary>
    public static (Vector3 P, Vector3 N) BlobPoint(PieceBuilder.BaseGeometry geo, string part, double phiDeg, double yRel, double t)
    {
        var blob = geo.Blob(part);
        double lo = -89.9, hi = 89.9;
        for (var i = 0; i < 40; i++)
        {
            var m = (lo + hi) / 2;
            var y = geo.Surface(part, 0, BlobDir(part, phiDeg, m), t).Y - blob.Center.Y;
            if (y < yRel) lo = m; else hi = m;
        }
        var dir = BlobDir(part, phiDeg, (lo + hi) / 2);
        return (geo.Surface(part, 0, dir, t), dir);
    }

    /// <summary>D174's conversion: body theta at (part, body s) as the section angle of the shell's own frame, measured from
    /// N toward B (atan2(v, u), the mesher's ThetaDt), in [0, 360).</summary>
    public static double SectionAngleDeg(PieceBuilder.BaseGeometry geo, string part, double sBody, double thetaDeg)
    {
        var fr = ShellSpline(geo, part).FrameAt((float)Math.Clamp(sBody, 0, 1));
        var d = Dir(geo, part, sBody, thetaDeg);
        var deg = Math.Atan2(d.Dot(fr.B), d.Dot(fr.N)) * 180 / Math.PI;
        return ((deg % 360) + 360) % 360;
    }

    /// <summary>Whether a part's s runs DOWN the body at s (an arm, a leg: a lame stack hangs toward +s; the torso's s runs
    /// up, so its stack hangs toward -s).</summary>
    public static bool HangsTowardPlusS(PieceBuilder.BaseGeometry geo, string part, double s)
    {
        if (geo.Parts.TryGetValue(part, out var p) && p is BlobDef) return true;
        return ShellSpline(geo, part).FrameAt((float)Math.Clamp(s, 0, 1)).T.Y < 0;
    }

    /// <summary>Whether an arc [th0, th1] (degrees; th1 may pass 360) holds theta.</summary>
    public static bool ArcContains(double th0, double th1, double theta)
    {
        if (th1 - th0 >= 360 - 1e-9) return true;
        var at = (((theta - th0) % 360) + 360) % 360;
        return at <= th1 - th0 + 1e-9;
    }
}

/// <summary>
/// THE RACE'S KEEP-OUTS ON A LAYER (spec 3.8.16, D124: K2; AR2a): every keep-out of the people's fit whose strata hold the
/// asset's stratum, resolved from its <c>part:</c> or region/<c>group:</c> target to canonical cells, grown by its pad,
/// and applied to the asset's coverage on one part by its MODE: <c>trim</c> (the default) and <c>ring</c> cut the feature
/// out (a ring's rim is its opening edge, published as such); <c>slit</c> cuts the feature's arc from the feature to the
/// asset's nearer end of its span, so the garment passes the feature; <c>stop</c> ends the coverage short of the feature,
/// from the feature to the part's far end, WITHIN THE FEATURE'S OWN ARC PLUS ITS PAD (the owner's QUESTIONS 6 (b),
/// 2026-11-28: a strip like the Versyn crest stops a collar only behind itself, never round the whole section); <c>yield</c>
/// moves the FEATURE (the wing yield of the pose), never the asset.
/// One home: LayerBuilder cuts with it and AssetField publishes the same openings' edges, so the fans and the edges agree.
/// A <c>piece:</c> target (a race feature with no coverage cells) is one notice per asset: its volume is the
/// assembler's keep-out, not a coverage cut.
/// </summary>
internal static class LayerKeepOuts
{
    /// <summary>The asset's cells on <paramref name="part"/> after the keep-outs that apply to it, with every target read in
    /// the COVERAGE grammar only (no kit, no race: a race feature resolves to no cell here). Kept for the callers that cut
    /// a coverage selector on a bench body; every building path passes the kit and the race (the overload below).</summary>
    public static List<CoverCell> Trim(LayerInstance a, string part, IReadOnlyList<CoverCell> cells, RaceLayerFit? fit, GearLayersConfig cfg,
                                       PieceBuilder.BaseGeometry geo, CanonMap canon, List<string> notices)
        => Trim(a, part, cells, fit, cfg, geo, canon, notices, null, null);

    /// <summary>
    /// The asset's cells on <paramref name="part"/> after the keep-outs that apply to it, each target resolved by the ONE
    /// keep-out resolver the detail path reads (<see cref="AssetField.KeepOutCells"/>, K1): a coverage selector compiles
    /// as coverage does, and a RACE FEATURE (the Versyn <c>group:crest</c> and <c>group:trailers</c>, the
    /// <c>part:talon.*</c> family) resolves through the kit's attachment to the cells it rides on this body.
    /// WHY (request K1-1, routed to W3): before, this home compiled every target with LayerCoverage.Compile and skipped
    /// one that did not compile, so the modes that act on coverage (slit, stop, ring, trim) cut no shell at the crest, the
    /// trailers or the talons while the detail keep-out did (a rigid helm still ran over the crest, only its rivets were
    /// kept off). One resolver for both homes means the fans, the published edges and the detail skip all read the same
    /// cells. A null <paramref name="kit"/> or <paramref name="race"/> reads the coverage grammar alone (the overload above).
    /// </summary>
    public static List<CoverCell> Trim(LayerInstance a, string part, IReadOnlyList<CoverCell> cells, RaceLayerFit? fit, GearLayersConfig cfg,
                                       PieceBuilder.BaseGeometry geo, CanonMap canon, List<string> notices, PeopleKit? kit, string? race)
    {
        var list = cells.ToList();
        if (fit is not null && fit.KeepOuts.Count > 0 && geo.Parts.TryGetValue(part, out var bdef) && bdef is BlobDef blob)
            return TrimJoinedOnBlob(a, part, list, blob, fit, cfg, geo, canon, kit, race);
        if (fit is null || fit.KeepOuts.Count == 0 || !geo.Parts.TryGetValue(part, out var def) || def is not LoftDef loft) return list;
        var spanLo = cells.Where(c => double.IsFinite(c.S0)).Select(c => c.S0).DefaultIfEmpty(0).Min();
        var spanHi = cells.Where(c => double.IsFinite(c.S1)).Select(c => c.S1).DefaultIfEmpty(1).Max();
        foreach (var k in fit.KeepOuts)
        {
            if (k.Strata is { Count: > 0 } strata && !strata.Contains(a.Stratum, StringComparer.Ordinal)) continue;
            if (k.Of.StartsWith("piece:", StringComparison.Ordinal))
            {
                notices.Add($"[layers] {a.PieceId}: keep-out '{k.Of}' names a piece, whose volume is not coverage; the assembler's keep-out holds it");
                continue;
            }
            IReadOnlyList<CoverCell> targets;
            if (kit is not null && race is not null)
                // A target that resolves to nothing is AssetField.KeepOuts' notice (the detail home, once per asset), and a
                // target neither vocabulary holds is the load lint's (GearLayersLint.KeepOutTargets): one notice per fact,
                // so this home adds none and cuts nothing for it.
                targets = AssetField.KeepOutCells(k.Of, cfg, kit, race, geo, canon, out _);
            else
            {
                var word = k.Of.StartsWith("group:", StringComparison.Ordinal) ? k.Of["group:".Length..] : k.Of;
                targets = LayerCoverage.Compile([word], cfg, out var errors);
                if (errors.Count > 0) continue;
            }
            var onPart = targets.Where(t => t.Part == part).ToList();
            if (onPart.Count == 0) continue;
            // QUESTIONS 6 (b), review2 N-S2-24 (2): a stop is read per FEATURE, not per cell. Which way it runs is the
            // feature's, from its whole extent on this part (the side of the asset's span its middle lies on), so every
            // station of one crest stops the coverage toward the same end. Before, each station chose its own end from its
            // own s, so a feature that runs the length of a part (the crest down the whole nape) stopped it both ways.
            var fLo = onPart.Min(t => t.S0);
            var fHi = onPart.Max(t => t.S1);
            var featureTowardEnd = (fLo + fHi) / 2 > (spanLo + spanHi) / 2;
            foreach (var t in onPart)
            {
                var len = Math.Max(1e-6, geo.LoftSpline(loft).Length);
                var (pa, pb) = geo.ProfileAt(loft, LayerGeometry.BodyS(canon, part, (Math.Max(0, t.S0) + Math.Min(1, t.S1)) / 2));
                var padS = k.Pad / len;
                var padTh = k.Pad / Math.Max(1e-3, (pa + pb) / 2) * 180 / Math.PI;
                var full = t.Th1 - t.Th0 >= 360 - 1e-9;
                var th0 = full ? 0 : t.Th0 - padTh;
                var th1 = full ? 360 : t.Th1 + padTh;
                CoverCell cut;
                switch (k.Mode)
                {
                    case "yield":
                        continue;
                    case "slit":
                    {
                        var toLow = t.S0 - spanLo < spanHi - t.S1;
                        cut = new CoverCell(part, toLow ? spanLo - 1 : t.S0 - padS, toLow ? t.S1 + padS : spanHi + 1, th0, th1, false);
                        break;
                    }
                    case "stop":
                    {
                        // QUESTIONS 6 (b): the stop cuts only within this station's own arc grown by the pad (th0..th1, the
                        // trim's arc), from the station to the feature's end of the span. The union over the feature's
                        // stations is the coverage BEHIND the feature and nothing round it: the crest takes the back of a
                        // hauberk's collar above itself and leaves its front, a talon's stop takes the finger's run past the
                        // talon on the talon's side only. A station whose cell is a whole section (th 0-360) still stops the
                        // whole section, so a feature that rings a part reads as before. One rule for every people and every
                        // future feature: no fit row changes with it.
                        var towardEnd = featureTowardEnd;
                        cut = new CoverCell(part, towardEnd ? t.S0 - padS : spanLo - 1, towardEnd ? spanHi + 1 : t.S1 + padS, th0, th1, false);
                        break;
                    }
                    default:
                        cut = new CoverCell(part, t.S0 - padS, t.S1 + padS, th0, th1, false);
                        break;
                }
                list = Subtract(list, cut);
            }
        }
        return list;
    }

    /// <summary>
    /// Row FX-3 (request FX-3-2, NOTES N-S2-59): on a BLOB, the keep-outs of the people's own parts JOINED to it. Since row
    /// FX-3 such a part is read on its join blob (ConformalBase.JoinHostOf: the toes on the foot), and AssetField.KeepOutCells
    /// reads its feature cells there too, so a fit that keeps the part out must cut the blob's cells round it, or the boot
    /// that now reaches the toes would sheath the very toes the Nerrus and Solteria fits open ("every boot opens where the
    /// toes emerge"). The cut is the feature's own cells grown by the row's pad (in height, and round the blob's longitude by
    /// the pad over the blob's mean radius), for the modes that cut round a feature (trim, ring); a stop or a slit runs
    /// along a loft's s and has no meaning on a blob, so it is left to the loft rule above. A feature that is not joined
    /// to this blob (an ear, a fin) is untouched here: its vertices were never read on the blob. Needs the kit and the race
    /// (a race feature resolves through them); with neither nothing is cut, as the loft rule's coverage-only overload.
    /// </summary>
    private static List<CoverCell> TrimJoinedOnBlob(LayerInstance a, string part, List<CoverCell> list, BlobDef blob, RaceLayerFit fit,
                                                    GearLayersConfig cfg, PieceBuilder.BaseGeometry geo, CanonMap canon, PeopleKit? kit, string? race)
    {
        if (kit is null || race is null) return list;
        var mean = Math.Max(1e-3, (blob.Radii.X + blob.Radii.Y + blob.Radii.Z) / 3.0);
        foreach (var k in fit.KeepOuts)
        {
            if (k.Strata is { Count: > 0 } strata && !strata.Contains(a.Stratum, StringComparer.Ordinal)) continue;
            if (k.Mode is not ("trim" or "ring") || k.Of.StartsWith("piece:", StringComparison.Ordinal)) continue;
            var features = GearLayersLint.FeatureParts(k.Of, race, kit.Catalog, out _);
            if (!features.Any(f => ConformalBase.JoinHostOf(kit, geo, f.Part) == part)) continue;
            var padTh = k.Pad / mean * 180 / Math.PI;
            foreach (var t in AssetField.KeepOutCells(k.Of, cfg, kit, race, geo, canon, out _).Where(t => t.Part == part))
                list = Subtract(list, new CoverCell(part, t.S0 - k.Pad, t.S1 + k.Pad, t.Th0 - padTh, t.Th1 + padTh, true));
        }
        return list;
    }

    /// <summary>Cells less one cut: each cell split into the parts of its s span and theta arc the cut does not hold.</summary>
    internal static List<CoverCell> Subtract(List<CoverCell> cells, CoverCell cut)
    {
        var res = new List<CoverCell>();
        foreach (var c in cells)
        {
            var s0 = Math.Max(c.S0, cut.S0);
            var s1 = Math.Min(c.S1, cut.S1);
            if (s1 <= s0 + 1e-12)
            {
                res.Add(c);
                continue;
            }
            if (c.S0 < s0 - 1e-12) res.Add(c with { S1 = s0 });
            if (c.S1 > s1 + 1e-12) res.Add(c with { S0 = s1 });
            foreach (var (a0, a1) in ArcMinus(c.Th0, c.Th1, cut.Th0, cut.Th1))
                res.Add(c with { S0 = s0, S1 = s1, Th0 = a0, Th1 = a1 });
        }
        return res;
    }

    /// <summary>The parts of arc [a0, a1) outside arc [c0, c1) (degrees; an end past 360 kept as written).</summary>
    private static IEnumerable<(double, double)> ArcMinus(double a0, double a1, double c0, double c1)
    {
        if (c1 - c0 >= 360 - 1e-9) yield break;
        if (a1 - a0 >= 360 - 1e-9)
        {
            var w0 = LayerBuilder.Wrap(c1);
            yield return (w0, w0 + 360 - (c1 - c0));
            yield break;
        }
        // The cut may sit one turn round the arc: take it out at each of its three turns.
        var pieces = new List<(double, double)> { (a0, a1) };
        foreach (var shift in new[] { -360.0, 0, 360 })
        {
            var (x0, x1) = (c0 + shift, c1 + shift);
            var next = new List<(double, double)>();
            foreach (var (p0, p1) in pieces)
            {
                if (x1 <= p0 || x0 >= p1) { next.Add((p0, p1)); continue; }
                if (x0 > p0) next.Add((p0, x0));
                if (x1 < p1) next.Add((x1, p1));
            }
            pieces = next;
        }
        foreach (var p in pieces)
            if (p.Item2 - p.Item1 > 1e-9) yield return p;
    }
}
