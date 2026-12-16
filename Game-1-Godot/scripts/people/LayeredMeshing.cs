using Game1.Core.Looks;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 5.13.1; D177): no GD.* call, no Node, no clock, no RNG. Linked into
// both visual test projects by the scripts/people/*.cs wildcard, and into the game assembly, so the bench, the headless
// probe and PeopleLab all call THIS file.
//
// THE ONE LAYERED MESHING CHAIN (second-pass plan row W0, request AR4h-1). A layered asset becomes meshes through one
// fixed sequence of steps: LayerBuilder.BuildForms (the kit forms), AssetField.Derive (the field the built asset
// publishes), AssetField.SeatOf / KeepOuts / Placed (what the Foundation's detail builder needs), DetailBuilder.Build on
// the asset's own detail calls, LayerBuilder.Dress (those details joined to its pieces), then, per look, the edge kits of
// the edges that look leaves exposed (LayerBuilder.EdgeModules for their geometry, LayerBuilder.EdgeKit for their INK
// records and run manifest) and PieceBuilder.Build for every piece. Until W0 that sequence was written out three times
// (the test bench's LayeredBench.Build, the probe's LayeredMeshes and the lab's LayeredMeshesOf) plus T82's edge-kit
// half, and the three were equal only because each was copied from the bench: a new argument added to one copy (a
// keep-out rule, the people's gear scale) would have split what the probe hashes from what the lab draws without any
// test noticing. So the sequence lives here once, and LayeredMeshingTests holds that no other file composes it.
//
// WHAT THE PEOPLE'S GEAR SCALE REACHES. Detail is gear-sized, never body-stretched (D173, K5): a rivet on a Nerrus is
// Planoman's rivet times the Nerrus gearScale. The asset's own details always took it (AssetField.Placed's last
// argument); its EDGE KITS were built at 1 on every people (LayerBuilder.EdgeModules' fixed 1f, the bench's and the
// copies' too). Every step below reads the one GearScaleOf, so an asset's own rivets and its rim's rivets are one size
// on every body.
//
// WHAT STAYS WITH THE CALLER. The placement (the look's own LookOutfit.Finish Param for the lab and the probe, the
// bench's request-AR/2 writer for the bench), the body (race, build, head), the budget share (T82 passes a tighter one
// as its degrade mutation) and the assembly of the meshes into levels: these are what the callers measure, so they are
// arguments, never re-derived here.
/// <summary>
/// The one layered meshing chain (row W0, request AR4h-1): one asset built from its placement to its dressed forms, its
/// exposure-dependent edge kits, its pieces, and every piece mesh of a look. Pure apart from the meshes it makes.
/// </summary>
public static class LayeredMeshing
{
    /// <summary>
    /// The people's gear scale (humanoid-kit.json <c>races.&lt;race&gt;.gearScale</c>; Planoman's is 1.00): the factor every
    /// worn detail and edge kit of a layered asset is sized by (D173, K5). A race the kit does not name is an exception
    /// naming it, never a silent 1: a look always carries a race its kit resolved, so a miss here is a wiring defect.
    /// </summary>
    public static float GearScaleOf(KitCatalog catalog, string race)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(race);
        return catalog.Races.TryGetValue(race, out var r)
            ? (float)r.GearScale
            : throw new InvalidOperationException($"race '{race}' is not in the kit catalog, so its gear scale is unknown (row W0's chain sizes every worn detail by it)");
    }

    /// <summary>
    /// One layered asset built from its placement (spec 5.13.1 steps 1-4): <see cref="Forms"/> as BuildForms made them
    /// (after the caller's mutation, when one was given), the <see cref="Field"/> it publishes and that field's notices,
    /// its <see cref="Seat"/> and <see cref="KeepOuts"/> (the people's fit unless the catalog's fits are off), its own
    /// detail calls' output <see cref="Own"/> at <see cref="GearScale"/>, and <see cref="Dressed"/>, the forms with those
    /// details joined (its <c>RecipeHash</c> is the asset recipe hash the edge-module keys read).
    /// </summary>
    public sealed record Asset(LayerInstance Instance, LayerPlacement Placement, LayerBody Body, float GearScale, LayerForms Forms,
                               DetailBuilder.Field Field, IReadOnlyList<string> FieldNotices, DetailBuilder.ISeatSurface Seat,
                               IReadOnlyList<DetailBuilder.KeepOut> KeepOuts, DetailBuilder.DetailOut Own, LayerForms Dressed);

    /// <summary>
    /// Builds <paramref name="inst"/> on <paramref name="body"/> at <paramref name="placement"/> through steps 1-4 of the
    /// chain. <paramref name="share"/> is the asset's detail budget share (null: the library's own, as every drawing
    /// path builds it); <paramref name="mutate"/> rewrites the built forms before anything reads them (the bench's
    /// fixtures that move one form and watch the field follow).
    /// </summary>
    public static Asset BuildAsset(LayerInstance inst, LayerPlacement placement, LayerBody body, PeopleKit kit, GearLayersCatalog layers,
                                   GearDetailsConfig details, DetailBuilder.BudgetShare? share = null,
                                   Func<LayerForms, LayerForms>? mutate = null)
    {
        ArgumentNullException.ThrowIfNull(inst);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(kit);
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(details);
        var gearScale = GearScaleOf(kit.Catalog, body.Race);
        var forms = LayerBuilder.BuildForms(inst, placement, body, kit, layers, details);
        if (mutate is not null) forms = mutate(forms);
        var (field, fieldNotices) = AssetField.Derive(inst, forms, body, kit, layers);
        var seat = AssetField.SeatOf(inst, forms, body, kit);
        var keepOuts = AssetField.KeepOuts(layers.FitsOff ? null : layers.Config.Fit.GetValueOrDefault(body.Race), inst, body, kit, layers);
        var placed = AssetField.Placed(inst, field, seat, keepOuts, AssetField.MaterialFamilyOf(inst, details), "", false, gearScale);
        var own = DetailBuilder.Build(placed, inst.Details, details, share);
        return new Asset(inst, placement, body, gearScale, forms, field, fieldNotices, seat, keepOuts, own, LayerBuilder.Dress(forms, own));
    }

    /// <summary>
    /// The edge kits of the edges in <paramref name="exposed"/> (D177), each one edge's <see cref="DetailBuilder.DetailOut"/>
    /// built by <see cref="LayerBuilder.EdgeKit"/> at the asset's gear scale, in the ordinal order of the edge names: an
    /// edge that takes no modules, or whose kit has no call for it, gives none. The geometry of the same kits is
    /// <see cref="EdgePieces"/>; this is their INK records, instances and run manifest (the lab's and the probe's surface
    /// inputs, T82's vector, which passes <paramref name="share"/>).
    /// </summary>
    public static IReadOnlyList<(string Edge, DetailBuilder.DetailOut Kit)> EdgeKits(Asset asset, IReadOnlyList<string> exposed,
                                                                                    GearDetailsConfig details,
                                                                                    DetailBuilder.BudgetShare? share = null)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(exposed);
        ArgumentNullException.ThrowIfNull(details);
        var list = new List<(string, DetailBuilder.DetailOut)>();
        foreach (var name in exposed.Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
            if (LayerBuilder.EdgeKit(asset.Instance, asset.Field, name, asset.Seat, asset.KeepOuts, details, asset.GearScale, share) is { } kit)
                list.Add((name, kit));
        return list;
    }

    /// <summary>The edge-module pieces (D177) of the edges in <paramref name="exposed"/>: <see cref="LayerBuilder.EdgeModules"/>
    /// at the asset's gear scale, keyed on its dressed recipe hash.</summary>
    public static IReadOnlyList<EdgeModulePiece> EdgePieces(Asset asset, IReadOnlyList<string> exposed, GearDetailsConfig details)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return LayerBuilder.EdgeModules(asset.Instance, asset.Field, exposed, asset.Dressed.RecipeHash, asset.Seat, asset.KeepOuts,
                                        details, asset.GearScale);
    }

    /// <summary>
    /// Every INK record the asset wants and every module instance it placed (D176): its own calls' (<see cref="Asset.Own"/>)
    /// and then each exposed edge's kit's (<see cref="EdgeKits"/>). A covered or inner edge gives none (the exposure rule,
    /// spec 3.8.4). These are the records each of the asset's pieces is handed, and the counts the close rung prints.
    /// </summary>
    public static (List<InkRegion> Ink, List<DetailBuilder.ModuleInstance> Instances) InkOf(Asset asset, IReadOnlyList<string> exposed,
                                                                                         GearDetailsConfig details)
    {
        ArgumentNullException.ThrowIfNull(asset);
        var ink = new List<InkRegion>(asset.Own.Ink);
        var instances = new List<DetailBuilder.ModuleInstance>(asset.Own.Instances);
        foreach (var (_, kit) in EdgeKits(asset, exposed, details))
        {
            ink.AddRange(kit.Ink);
            instances.AddRange(kit.Instances);
        }
        return (ink, instances);
    }

    /// <summary>One kit piece of a layered asset built by PieceBuilder (spec 5.13.1 step 5) on the asset's body, as the
    /// look piece <paramref name="look"/>, at <paramref name="level"/> (null: the shared LOD0-2 recipe).</summary>
    public static PieceResult BuildPiece(PieceBuilder builder, LayerBody body, KitPiece piece, LookPiece look, bool muted, float sharpDeg,
                                         LevelVariant? level = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(body);
        return builder.Build(body.Race, body.Build, body.Head, piece, look, muted, sharpDeg, level);
    }

    /// <summary>
    /// Every piece mesh of <paramref name="look"/>, the layered ones included, meshed at LOD0-LOD2 and, when
    /// <paramref name="level"/> is given, at that detail level too: each revision-3 piece through
    /// <see cref="LookAssembler.MeshPiece(PieceBuilder, string, string, string, LookPiece, bool, IReadOnlyList{int}?)"/>
    /// as PeopleLibrary meshes it; each layered asset on the look's OWN placement (LookOutfit.Finish's Param, parsed by
    /// LayerPlacement.Parse), then its dressed pieces and its exposed edges' module pieces, each mesh carrying its traces
    /// and detail-part shares (so the assembler's exposure and budget accounting read what is drawn) and its surface
    /// inputs at LOD0 and at the level built: the asset's published edge polylines and every INK record it wants (an
    /// edge-module piece carries its own edge only, and no record: its kit's engraving and stitching lie on the asset's
    /// surface, so they are the asset pieces' records). WHY THE INPUTS: without them a layered figure reaches the shader
    /// with no INK at all (capture L1's defect). Meshes come in look-piece order, an asset's pieces before its edge
    /// pieces. <paramref name="assets"/> counts the layered assets; <paramref name="tally"/>, when given, sees each
    /// asset's records and instances before any hand-over (the close rung's counts).
    /// </summary>
    public static List<PieceMesh> MeshesOf(LookRecipe look, LookAssembler asm, PieceBuilder builder, PeopleKit kit, GearLayersCatalog layers,
                                           GearDetailsConfig details, LevelVariant? level, List<string> notices, out int assets,
                                           Action<IReadOnlyList<InkRegion>, IReadOnlyList<DetailBuilder.ModuleInstance>>? tally = null)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(asm);
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(notices);
        var meshes = new List<PieceMesh>();
        var body = new LayerBody(look.Race, look.Build, look.Head);
        var sharp = (float)details.Levels.SharpDeg;
        var letter = level?.Letter.ToString();
        var inputLevels = letter is null ? new[] { "0" } : new[] { "0", letter };
        assets = 0;
        foreach (var p in look.Pieces)
        {
            if (p.Source is not { } src)
            {
                var m = asm.MeshPiece(builder, look.Race, look.Build, look.Head, p, look.Muted);
                if (level is not null) asm.MeshLevel(m, letter!, builder.Build(look.Race, look.Build, look.Head, p, look.Muted, level).Recipe);
                meshes.Add(m);
                continue;
            }
            assets++;
            var layered = look.Layered ?? src.Look ?? throw new InvalidOperationException($"{p.PieceId}: the finished look carries no layered composition");
            var place = LayerPlacement.Parse(p.Param, out var error) ?? throw new InvalidOperationException($"{p.PieceId}: its placement does not parse ({error})");
            var a = BuildAsset(src.Instance, place, body, kit, layers, details);
            notices.AddRange(a.Forms.Notices.Concat(a.FieldNotices));
            var traces = AssetField.Traces(a.Field);
            var info = new LayeredPieceInfo { Traces = traces, DetailParts = LayeredPieceInfo.SharesOf(a.Own) };
            var exposed = StrataPlacer.ExposedEdges(a.Instance, layered, traces);
            var (lines, lineNotices) = AssetField.EdgeLines(a.Field);
            notices.AddRange(lineNotices);
            var (records, instances) = InkOf(a, exposed, details);
            tally?.Invoke(records, instances);
            void Add(KitPiece kp, LayeredPieceInfo pieceInfo, IReadOnlyList<SurfaceChart.EdgeLine> edges, IReadOnlyList<InkRegion> ink)
            {
                var built = BuildPiece(builder, body, kp, p, look.Muted, sharp);
                notices.AddRange(built.Notices);
                var m = asm.MeshLayered(p, built.Recipe, look.Muted, pieceInfo);
                if (level is not null) asm.MeshLevel(m, letter!, BuildPiece(builder, body, kp, p, look.Muted, sharp, level).Recipe);
                foreach (var l in inputLevels) m.SetDetailInputs(l, edges, ink);
                meshes.Add(m);
            }
            foreach (var kp in a.Dressed.Pieces) Add(kp, info, lines, records);
            foreach (var e in EdgePieces(a, exposed, details))
                Add(e.Piece, new LayeredPieceInfo { EdgeModuleOf = e.Edge, Traces = traces.Where(t => t.Name == e.Edge).ToList() },
                    lines.Where(x => x.Name == "edge." + e.Edge).ToList(), Array.Empty<InkRegion>());
        }
        return meshes;
    }
}
