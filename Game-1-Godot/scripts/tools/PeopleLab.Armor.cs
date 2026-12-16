using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// PeopleLab's armor sets (people spec 12, W2c: families and materials; moved out of PeopleLab.cs by F1b, spec 14.1.2.5).
// The armor track owns this file: its later sets (`layers` and `slice-armor`, AR4h) and its examination rows (spec 12.1,
// D160) register here, never in PeopleLab.cs, so the weapons track's sets and these never share a file. The sets are
// W2c's, unchanged; what PeopleLab.cs's ComposeLook and CaptureRaceFigure used to do with a legacy family (dress the
// figure, record what it wears, cut the slot's region mask) is now asked of the figure through three generic fields
// (Worn, Record, Region), filled here by WornAs's helpers, so the stage file names no legacy family and the armor
// cut-over (AR8) can retire this half without touching it.
public partial class PeopleLab
{
    /// <summary>The families and materials sets (both in "all") and their three view sets (recorded in raceViews).</summary>
    partial void RegisterArmorSets(LabSets sets)
    {
        const string owner = "PeopleLab.Armor.cs (W2c)";
        sets.Add(new LabSet
        {
            Name = "families", Owner = owner, InAll = true, UsesLibrary = true, Figures = FamiliesSet,
            Viewer = () => FamiliesSet().Where(f => f.Colour).ToList(),
        });
        sets.Add(new LabSet { Name = "materials", Owner = owner, InAll = true, UsesLibrary = true, Figures = MaterialsSet });
        foreach (var name in new[] { "fam", "famlite", "mat" })
            sets.ViewSet(name, owner, (height, turnDist) => ArmorViews(name, height, turnDist), record: true);
        // AR4h (spec 12.1, 14.1.4 AR4h): the layered sets, each a stage of its own (see LayersStage), superseding the
        // pending names PeopleLab.cs holds for them. Not in "all": a whole-lab capture stays the figure sets', and these
        // need a content root that holds layered outfits.
        sets.Add(new LabSet { Name = "layers", Owner = LayersOwner, UsesLibrary = true, InAll = false, Filter = LayersFilter, Stage = () => LayersStage(slice: false) });
        sets.Add(new LabSet { Name = "slice-armor", Owner = LayersOwner, UsesLibrary = true, InAll = false, Filter = LayersFilter, Stage = () => LayersStage(slice: true) });
        // MOD-1 (the shipped catalogue): the worn half (armour and accessories), through the generic races engine
        // the families and materials sets above already use -- the "catalog" view set (PeopleLab.Weapons.cs's
        // CatalogViews, shared with that file's held half) is this set's own camera rig, near/near_tq/eye8/game14.
        // CT-6 (superseding CR6's one lowered "catalog-low" rig): one view set per worn FRAME ROW (PeopleLab.Weapons.cs's
        // CatalogFrames, one per visual slot), the SAME rungs with the eye moved to that region's share of the figure's
        // own height (the registry's height argument: the tallest point the capture draws); CatalogWornCells picks the
        // row by the item's visual slot, never by item id. The helm's HEAD slot keeps "catalog" itself.
        sets.ViewSet(CatalogViewSet, CatalogOwner, (_, _) => CatalogViews());
        foreach (var frame in CatalogFrames)
            sets.ViewSet(frame.ViewSet, CatalogOwner, (height, _) => CatalogViews(frame, height));
        // CT-4: `catalog-worn:<paths>` chooses the path(s) the run draws (CatalogWornFilter); the legacy half is these
        // figures (PersonBody, through the races engine), the layered half its own stage (CatalogWornLayeredStage).
        sets.Add(new LabSet
        {
            Name = CatalogWorn, Owner = CatalogOwner, InAll = false, UsesLibrary = true, Filter = CatalogWornFilter,
            Figures = CatalogWornFigures, Stage = CatalogWornLayeredStage,
        });
    }

    /// <summary>W2c: one family worn by a families- or materials-set figure: its equipment slot, family, step (1-4) and
    /// variant index into <c>KitFamily.VariantsAt(step)</c> (-1 where the step has none).</summary>
    private sealed record WornFamily(string Slot, string Family, int Step, int Variant);

    /// <summary>
    /// The joint set of each armor slot's REGION mask (spec 11.1 T4's distance half, D37's arm-subset rule over another
    /// set): a region mask is the look's triangles whose three vertices are weighted most to one of these joints. Typed
    /// here from the spec, as StepVisibilityTests types them for its headless replica, so the captures and the replica cut
    /// one window.
    /// </summary>
    private static readonly Dictionary<string, string[]> RegionJoints = new(StringComparer.Ordinal)
    {
        ["chestplate"] = new[] { "spine.0", "spine.1", "spine.2", "neck.0", "arm.R.0", "arm.L.0", "leg.R.0", "leg.L.0" },
        ["helmet"] = new[] { "neck.0", "head.0", "jaw.0" },
        ["gauntlets"] = new[] { "arm.R.1", "arm.R.2", "arm.L.1", "arm.L.2" },
        ["leggings"] = new[] { "leg.R.0", "leg.R.1", "leg.R.2", "leg.L.0", "leg.L.1", "leg.L.2" },
        ["boots"] = new[] { "leg.R.1", "leg.R.2", "leg.L.1", "leg.L.2" },
    };

    /// <summary>The distance rows' views (spec 12: game14 and eye14, front and three-quarter, at the 1080-px frame); a
    /// figure with a region slot gets a region mask in each.</summary>
    private static readonly HashSet<string> DistanceViews = new(StringComparer.Ordinal) { "game14_front", "game14_tq", "eye14", "eye14_tq" };

    /// <summary>
    /// The families set (spec 12, W2c), every figure a Planoman preview look drawn by a PersonBody, bald (hair would
    /// stand in for a hood or cap), in the player's underlayer tint:
    /// <list type="number">
    /// <item><b>empty</b>: nothing worn (T2's empty-chest-slot rows, D88);</item>
    /// <item><b>family</b>: every family of every armor slot (a race-only family is W2e's), at every step and every
    ///   variant, standard build: the thirteen views of the bases set plus the distance rows, colour and masks, and the
    ///   region masks of the family's slot in the distance views (T2, T4 both halves, T1 sheet #1);</item>
    /// <item><b>shoulderbare</b>: each shoulder layout's twin with its shoulder pieces left out (the robe's T3 mantle without
    ///   its mantle), masks only: what T13's shoulder rows measure the layout against ("past the sleeve");</item>
    /// <item><b>build</b>: every chest family at every step on the slim and broad builds, masks only (T11's sheet, D23).</item>
    /// </list>
    /// </summary>
    private List<RaceFig> FamiliesSet()
    {
        var kit = _ctx!.Kit;
        var list = new List<RaceFig>();
        RaceFig Worn(string id, string group, IReadOnlyList<WornFamily> wear, string? region, string build = "standard",
                     string views = "fam", bool colour = true, IReadOnlyList<string>? omit = null)
            => Fig(id, group, KitCatalog.Planoman, build: build, omit: omit, views: views, colour: colour)
               with { Set = "families", Worn = LegacyWear(wear, null), Record = WearRecord(wear, null, region),
                      Region = region is null ? null : new RegionMask(RegionJoints[region], DistanceViews) };

        list.Add(Worn("fam.empty", "empty", Array.Empty<WornFamily>(), "chestplate"));
        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, fam) in fams)
            {
                if (fam.Races.Count > 0) continue;
                for (var step = 1; step <= 4; step++)
                {
                    var n = fam.VariantsAt(step).Count;
                    for (var v = n == 0 ? -1 : 0; v < Math.Max(n, 0); v++)
                        list.Add(Worn($"fam.{slot}.{name}.s{step}.v{v}", "family", new[] { new WornFamily(slot, name, step, v) }, slot));
                }
            }

        // T13's shoulder layouts (spec 11.1): light v1 and v2 (one pad), padded and mail (two pads), heavy at step 1
        // (pauldrons) and step 4 (great pauldrons), the robe's step-3 mantle; light v0 is "none".
        (string Family, int Step, int Variant, string Group)[] layouts =
        {
            ("light", 1, 1, "shoulder"), ("light", 1, 2, "shoulder"), ("padded", 1, -1, "shoulder"), ("mail", 1, -1, "shoulder"),
            ("heavy", 1, 0, "shoulder"), ("heavy", 4, 0, "shoulder"), ("robes", 3, 0, "mantle"),
        };
        foreach (var (family, step, variant, group) in layouts)
            list.Add(Worn($"fam.shoulder.{family}.s{step}.v{variant}.bare", "shoulderbare",
                          new[] { new WornFamily("chestplate", family, step, variant) }, "chestplate", views: "famlite", colour: false,
                          omit: new[] { group }));

        foreach (var build in new[] { "slim", "broad" })
            foreach (var (name, fam) in kit.Families["chestplate"].Where(kv => kv.Value.Races.Count == 0))
                for (var step = 1; step <= 4; step++)
                {
                    var v = fam.VariantsAt(step).Count == 0 ? -1 : 0;
                    list.Add(Worn($"fam.build.{build}.{name}.s{step}", "build", new[] { new WornFamily("chestplate", name, step, v) },
                                  "chestplate", build: build, views: "famlite", colour: false));
                }
        return list;
    }

    /// <summary>
    /// The materials set (spec 12, W2c): one plate figure in every material of material-palette.json (the heavy family
    /// of every armor slot at step 1, every item-material surface in that material), seen in T5's contrast views at noon
    /// and up close (T3: the outline never changes; T5: every material passes edge contrast; T33's lit row: every two
    /// plate figures at least 10 apart in CIELAB at game14). A sword in every material is the held items' (W3e), whose
    /// models do not exist yet; the sheet says so.
    /// </summary>
    private List<RaceFig> MaterialsSet()
    {
        var kit = _ctx!.Kit;
        var plate = new[] { "helmet", "chestplate", "gauntlets", "leggings", "boots" }
            .Select(slot => new WornFamily(slot, "heavy", 1, kit.Families[slot]["heavy"].VariantsAt(1).Count == 0 ? -1 : 0)).ToArray();
        return _palette.Materials.Keys
            .Select(m => Fig($"mat.{m}", "material", KitCatalog.Planoman, views: "mat")
                         with { Set = "materials", Worn = LegacyWear(plate, m), Record = WearRecord(plate, m, null) })
            .ToList();
    }

    /// <summary>
    /// The armor partial's figure hook (PeopleLab.cs declares it and calls it once from ComposeLook; review 2, RV4R2-13):
    /// today's worn-family loop, moved here from ComposeLook by F2e, unchanged - the figure's <c>Worn</c> gear (W2c's
    /// families and materials, through <see cref="LegacyWear"/>) after the race's own pieces and states, and its chest's
    /// splay in place of the bare one. The armor track grows it (AR4h: a figure's <c>GearSpec</c> on the layered path)
    /// without an edit to the frozen stage file. A figure with no worn gear keeps its pieces and the bare splay.
    /// </summary>
    partial void ComposeWorn(RaceFig f, LookContext ctx, List<LookPiece> pieces, ref float? chestSplay)
    {
        if (f.Worn is not { } worn) return;
        var gear = worn(ctx);
        pieces.AddRange(gear.Pieces);
        chestSplay = gear.ChestSplay;
    }

    /// <summary>
    /// W2c's dressing of a figure (PeopleLab.ComposeLook's family step before F1b, unchanged): each family's pieces at its
    /// step and variant as GearLook lists them for a D66 preview item (spec 4.2, D66): the item's material is
    /// <paramref name="itemMaterial"/>, else the family's base material (the preview default where the family is the
    /// item's own); a trim or hum surface bakes the item's material, every other surface the family's body material, a
    /// piece's fixed material wins. The chest family's splay replaces the bare splay.
    /// </summary>
    private static Func<LookContext, WornGear> LegacyWear(IReadOnlyList<WornFamily> wear, string? itemMaterial) => ctx =>
    {
        var kit = ctx.Kit;
        var pieces = new List<LookPiece>();
        float? chestSplay = null;
        foreach (var w in wear)
        {
            var fam = kit.Families[w.Slot][w.Family];
            var item = itemMaterial ?? (fam.BaseMaterial == "item" ? ctx.Gear.PreviewDefaults.ItemMaterial : fam.BaseMaterial);
            var body = fam.BaseMaterial == "item" ? item : fam.BaseMaterial;
            foreach (var id in kit.PiecesFor(fam, w.Step, w.Variant))
            {
                var kp = kit.Pieces[id];
                var material = kp.Material ?? (kp.Surface is "trim" or "hum" ? item : kp.Surface == "hair" ? "" : body);
                pieces.Add(new LookPiece(id, material, kp.Layer, kp.Slot, kp.Surface, kp.EquipSlot, ""));
            }
            if (w.Slot == "chestplate") chestSplay = (float)fam.ArmSplayDeg;
        }
        return new WornGear(pieces, chestSplay);
    };

    /// <summary>W2c: what the figure wears (each family's slot, step and variant), the item material and the slot its
    /// region masks are cut for, so the sheet groups and windows by the record, never by parsing the id. The same three
    /// keys, in the same order and with the same nulls, as CaptureRaceFigure wrote before F1b.</summary>
    private static JsonObject WearRecord(IReadOnlyList<WornFamily> wear, string? itemMaterial, string? region) => new()
    {
        ["wear"] = new JsonArray(wear.Select(w => (JsonNode?)new JsonObject
        {
            ["slot"] = w.Slot, ["family"] = w.Family, ["step"] = w.Step, ["variant"] = w.Variant,
        }).ToArray()),
        ["itemMaterial"] = itemMaterial,
        ["region"] = region,
    };

    /// <summary>The armor figures' cameras (the cases of PeopleLab's RaceViews before F1b, unchanged): fam, famlite, mat.</summary>
    private static List<View> ArmorViews(string set, float height, float turnDist)
    {
        var eye = VerticalFov(EyeFovH);
        switch (set)
        {
            case "fam":
                // W2c (spec 12 families): the bases set's thirteen views, then the distance rows' front and three-quarter
                // views (eye14, yaw 0, is already among the thirteen).
                // The close half's eye8 is read from the three-quarter and the back as well: a step that adds a piece
                // on the back (the half-cape, a heel spur, an elbow cop) changes nothing a front view can see.
                return Views(height).Concat(new View[]
                {
                    new("game14_front", 0f, -18.3f, 72f, 14f, false), new("game14_tq", 45f, -18.3f, 72f, 14f, false),
                    new("eye14_tq", 45f, 0f, eye, 14f, true), new("eye8_tq", 45f, 0f, eye, 8f, true),
                    new("eye8_back", 180f, 0f, eye, 8f, true),
                }).ToList();
            case "famlite":
                // W2c: a figure measured, not reviewed in colour (the other builds' chests, the shoulder twins): T2's three
                // views and the distance rows.
                return new List<View>
                {
                    new("game14", 20f, -18.3f, 72f, 14f, false), new("game14_front", 0f, -18.3f, 72f, 14f, false),
                    new("game14_tq", 45f, -18.3f, 72f, 14f, false), new("eye14", 0f, 0f, eye, 14f, true),
                    new("eye14_tq", 45f, 0f, eye, 14f, true),
                };
            case "mat":
                // W2c (spec 12 materials, T5, T33): T5's three contrast views at noon and the close view.
                return new List<View>
                {
                    new("game8", 20f, -18.3f, 72f, 8f, false), new("game14", 20f, -18.3f, 72f, 14f, false),
                    new("high14", 20f, -55f, 72f, 14f, false), new("eye8", 0f, 0f, eye, 8f, true),
                };
            default: throw new ArgumentException($"no armor view set '{set}'");
        }
    }

    // =================================================================================================================
    // The layered sets: `layers` and `slice-armor` (AR4h; spec 12.1, 14.1.4 AR4h; FOLD 5.3 phase 0)
    // =================================================================================================================
    //
    // WHAT THEY DRAW. Every figure here wears LAYERED armor (GearPath Layered, D157): each slot's outfit composed by
    // GearLook.For on the layered path from a D66 preview item in steel, finished with the race's own pieces through
    // ComposeLook (the stage's one composition, so the race, splay and hide rules are a preview's). `layers` is the
    // per-outfit set (every outfit of every slot at tiers 1-4, the gaps, the seated views, the fit lineup, the exploded
    // strata, the noon / dusk / night strip, the mail readability row, the Nerrus `--fit none` row and the first-person
    // arm rows); `slice-armor` is CP1's armor slice: the head-to-toe figure (every outfit id that outfits all five armor
    // slots) at T1-T4 on Planoman and on a Nerrus with `--fit none`, with the same gaps, exploded strata, strip and rows.
    //
    // HOW THEY ARE DRAWN, AND WHY NOT THROUGH THE FIGURE LOOP. The people path (PeopleLibrary) meshes revision-3 kit pieces
    // only until the armor cut-over (AR8): a layered piece reaching it is the marked placeholder. So each figure is built
    // here (LayeredBuildOf: every layered asset through LayerBuilder, its details, its exposed edges' modules and
    // PieceBuilder, exactly the test bench's chain on the look's own placement; request AR4h-1 asks the people path for it)
    // and drawn on a PersonBody that wears the figure's BARE look (the same race, build, head and splay, so the same base
    // body, rig, Skin and rest pose): once the body is posed, its mesh is swapped for the layered look's mesh at the
    // view's level and given the look's own detail material (its INK table), exactly what PersonBody.ApplySurfaceMaterial
    // would hand it. The body is never ticked again, so its own LOD logic never swaps the mesh back. Each set is a Stage
    // (PeopleLab.cs's hook for a capture with its own loop) and writes one record per figure into metrics_raw.json under
    // its set's name, which people_sheet_armor.py reads.
    //
    // THE CONTENT. The sets read the layered outfits of the content root the lab runs on. The shipped outfit files are
    // scaffolds until AR3, so the sets refuse, naming why, on a root with none; AR4h captures them on a scratch root that
    // holds AR1a's toy outfits (w19/AR4h/toyroot), and SC-AR3 captures the slice on the merged AR3 rows.
    //
    // WHICH PEOPLE (row CT-2, PLAN_DELTA.md section 4; review6/AUDIT_PLAN.md Stage 1). The tier strips and the head-to-toe
    // figures are drawn on Planoman unless the filter names a race: a race id (any people the kit loaded and did not
    // refuse) or `races` (all of them, in the lineup's order) draws those strips and figures on each named people, every
    // figure id then carrying its race first (`<race>.<slot>.<outfit>.t<tier>`, `<race>.full.<outfit>.t<tier>`) so the
    // peoples never share a folder and the sheet tools group them by race. The figure, its cameras, its masks and its
    // projections are built exactly as Planoman's (one LayerFig, one CaptureLayered), so a race strip is read by the
    // same tools as Planoman's. With no race token nothing changes: Planoman, unprefixed ids, the same stage record. The
    // other sections keep their own people (the lineup and the K1 row already choose theirs).
    //
    // A RACE TOKEN IS NEVER GUESSED (the CT-2 review's rule, for every people and every future section). `race-<id>`
    // names the people <id> whatever else that word means, so every people the kit loads has one spelling that is only a
    // race. A bare race id is read as a race only where it is nothing else: a word that is also a section keeps its
    // section meaning (`nerrus` is the K1 row, so `layers:nerrus` draws exactly what it drew before CT-2), and beside a
    // strip section (strips, gaps, seated) such a word is refused by name, pointing at `race-<id>` and `races`, because
    // either reading would draw something plausible and wrong; a word that is also an outfit id is refused the same way.
    // A race token chooses the people of the strips and head-to-toe figures only, so a filter that names one and runs no
    // strip section is refused too: the run would draw nothing on that people while its record said it had.
    //
    // WHICH TIERS AND WHICH SLOTS (row CT-5, PLAN_DELTA.md section 4; request CT-2-1). Two more token kinds, read where the
    // race token is read and held by the same never-guess rule. A tier token `t1`..`t4` keeps only the named tiers in the
    // tier strips and head-to-toe figures (the strip sections), so a per-race T1-against-T4 pass draws two tiers, not four;
    // like a race token it moves those figures only, and a filter that names one and runs no strip section is refused. A
    // pair token `<slot>.<outfit>` (`chestplate.heavy`) keeps that one per-slot figure wherever the per-slot list is read,
    // beside any bare outfit id; when the filter names pairs and no bare outfit id, the head-to-toe figures are skipped
    // (a pair names one slot, never a whole outfit). A tier or pair word that is also a people or an outfit id is refused
    // by name, and a pair whose slot or outfit this root does not hold is refused with the pairs it does. With neither
    // token the figures, their ids and the stage record are exactly what they were.

    private const string LayersOwner = "PeopleLab.Armor.cs (AR4h)";

    /// <summary>The sections a `layers:` or `slice-armor:` filter may name (any other token names a race, `races`, or an
    /// outfit id).</summary>
    private static readonly string[] LayerSections = { "strips", "gaps", "seated", "lineup", "exploded", "tod", "mail", "nerrus", "fp" };

    /// <summary>The filter token that draws the strips and head-to-toe figures on every people (row CT-2).</summary>
    private const string AllRacesToken = "races";

    /// <summary>The prefix that makes a filter word a race and nothing else (`race-nerrus`): the one spelling of a people
    /// that no section or outfit id can shadow (the CT-2 review's rule).</summary>
    private const string RaceTokenPrefix = "race-";

    /// <summary>The sections that draw the tier strips and head-to-toe figures, the only figures a race token moves.</summary>
    private static readonly string[] StripSections = { "strips", "gaps", "seated" };

    /// <summary>CT-6: the sections that read the per-slot list a pair token narrows on `layers` (the strips block's
    /// per-slot strips with its gaps and seated views, the lineup, the exploded view and the first-person rows); on
    /// `slice-armor` none does (its strips, exploded and first-person rows draw the head-to-toe figures only, and it has
    /// no lineup), so there a pair token with no bare outfit beside it draws nothing in any section.</summary>
    private static readonly string[] PairSections = { "strips", "gaps", "seated", "lineup", "exploded", "fp" };

    /// <summary>The material a layered figure's "item" outfits are drawn in: steel, FW3b's dressed figures' metal, so the
    /// mail readability row is measured against FW3b's numbers on the same material (an outfit row naming its own base
    /// material, robes' cloth, keeps it: OutfitMaterial).</summary>
    private const string LayersMaterial = "steel";

    /// <summary>The marked material (FW3b's): a palette key no row defines, drawn as the miss swatch, far from steel and
    /// every shadow of it, so the pixels a layer owns are the ones that change when that layer alone wears it.</summary>
    private const string MarkedMaterial = "unknown";

    /// <summary>The armor slots in dressing order (spec 3.8.19.2's groups).</summary>
    private static readonly string[] LayersSlots = { "chestplate", "helmet", "gauntlets", "leggings", "boots" };

    /// <summary>The noon / dusk / night strip's day fractions (DayNightCycle's keys; review 2c, RV4R2-69).</summary>
    private static readonly (string Name, float Fraction)[] StripTimes = { ("noon", 0.50f), ("dusk", 0.77f), ("night", 0.00f) };

    /// <summary>
    /// FW3b's dressed-figure numbers (FW3-4, w13/appendixA/FW3b; spec 14.1.4 AR4h): mail against plate on the legacy
    /// dressed figures read 28.9-35.8 luma apart and CIELAB dE 16.8-18.4. The layered row is FLAGGED below the low end of
    /// either (a flag, never a gate: the owner judges "the mail is not really visible" on the figure the build ships).
    /// </summary>
    private const double Fw3bMailGapLuma = 28.9, Fw3bMailDe = 16.8;

    /// <summary>The views the mail readability row reads (FW3b's DressedViews at 8 and 14 tiles: the eye and the game
    /// camera).</summary>
    private static readonly (string Name, float Yaw, float Pitch, float Fov, float Dist, bool Eye)[] MailViews =
    {
        ("eye8", 0f, 0f, 0f, 8f, true), ("eye8_tq", 45f, 0f, 0f, 8f, true), ("eye14", 0f, 0f, 0f, 14f, true),
        ("game8", 20f, -18.3f, 72f, 8f, false), ("game14", 20f, -18.3f, 72f, 14f, false),
    };

    /// <summary>`layers:&lt;tokens&gt;` and `slice-armor:&lt;tokens&gt;`: comma-separated section names, race tokens
    /// (`race-&lt;id&gt;`, a bare race id that is no section, or `races`), tier tokens (`t1`..`t4`), slot pairs
    /// (`&lt;slot&gt;.&lt;outfit&gt;`) and outfit ids, each a lowercase word, checked
    /// before anything loads; whether a race or an outfit id exists is checked by the stage, which has the kit and the catalog.</summary>
    private static string? LayersFilter(string? filter)
    {
        if (filter is null) return null;
        foreach (var t in filter.Split(','))
            if (t.Length == 0 || !t.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-'))
                return $"'{t}' is not a section ({string.Join("|", LayerSections)}), a race ('{RaceTokenPrefix}<id>', a bare race id that is no section, or '{AllRacesToken}'), a tier (t1..t4), a '<slot>.<outfit>' pair or an outfit id (lowercase words, comma-separated)";
        return null;
    }

    /// <summary>One worn slot of a layered figure.</summary>
    private sealed record LayerWear(string Slot, string Outfit, int Tier);

    /// <summary>
    /// A layered figure's worn gear (the figure hook's input, F2e): each slot's outfit composed by GearLook.For on the
    /// layered path over <paramref name="layers"/> (the library's catalog, or its WithoutFits twin for the K1 rows) from
    /// D66's preview item <c>preview:&lt;slot&gt;:&lt;outfit&gt;:&lt;tier&gt;:steel</c>, for the figure's race. A slot that
    /// does not compose layered is an exception naming it: a figure that silently fell back to the revision-3 family
    /// would be measured as a layered one. The chest's splay replaces the bare one.
    /// </summary>
    private static Func<LookContext, WornGear> LayeredWorn(IReadOnlyList<LayerWear> wear, GearLayersCatalog layers, string race)
        => ctx =>
        {
            var lctx = ctx.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, ctx.Details, layers);
            var pieces = new List<LookPiece>();
            float? splay = null;
            foreach (var w in wear)
            {
                var r = GearLook.For(PreviewItem(w, OutfitMaterial(layers, w.Slot, w.Outfit)), w.Slot, lctx, race);
                if (!r.Layered)
                    throw new InvalidOperationException($"{w.Slot}.{w.Outfit} T{w.Tier} did not compose on the layered path: {string.Join("; ", r.Notices)}");
                pieces.AddRange(r.Pieces);
                if (w.Slot == "chestplate") splay = r.ArmSplayDeg;
            }
            return new WornGear(pieces, splay);
        };

    /// <summary>D66's preview item for one worn slot (the probe's LayeredWear builds the same id): the outfit, the tier and
    /// the material named outright, so no item id draws a variant.</summary>
    private static Game1.Core.Data.EquipmentItem PreviewItem(LayerWear w, string material) => new()
    {
        ItemId = $"preview:{w.Slot}:{w.Outfit}:{w.Tier}:{material}", Name = $"Preview {w.Outfit} (T{w.Tier} {material})",
        Tier = w.Tier, Rarity = "common", Slot = w.Slot, Defense = 0, ItemType = "armor", Subtype = w.Outfit, Tags = new List<string>(),
    };

    /// <summary>The material a preview of an outfit is drawn in (D66's rule, as the probe's Preview reads a family's): the
    /// outfit row's own base material, or steel where the row names the item's ("item"), so robes are cloth and plate is
    /// steel, FW3b's dressed figures' metal.</summary>
    internal static string OutfitMaterial(GearLayersCatalog layers, string slot, string outfit)
        => layers.Config.Outfits.TryGetValue(slot, out var rows) && rows.TryGetValue(outfit, out var row) && row.BaseMaterial != "item"
            ? row.BaseMaterial : LayersMaterial;

    /// <summary>One layered look built for the lab: its meshes, its assembled levels and what the record prints.</summary>
    private sealed class LayeredBuild
    {
        public required LookRecipe Look;
        public required BaseMesh Base;
        public required List<PieceMesh> Meshes;
        /// <summary>LOD0 (with the people channels when they assembled), LOD1, LOD2.</summary>
        public required PeopleArrays Lod0;
        public required BodyArrays Lod1, Lod2;
        public PeopleArrays? LodH;
        public required float[] Ink;
        public required double Ms;
        public required List<string> Notices;
        public required int Assets;
        /// <summary>The close rung's counts (PROPOSAL 3.9), filled by LayeredMeshesOf.</summary>
        public required CloseTally Close;
        /// <summary>Whether the INK inputs reached the meshes (the capture rule's INK clause), read off the built meshes.</summary>
        public required InkWiring Wiring;
        public ArrayMesh[]? Uploaded;
        public ArrayMesh? UploadedH;
        public ShaderMaterial? Material;
        /// <summary>The worn finish <see cref="Material"/> binds (row CT-5: PersonBody's own builder on PersonBody's own
        /// arguments), null for the identity; set by <see cref="Upload"/>.</summary>
        public LookFinish? Finish;
    }

    private LookAssembler? _layAsm;
    private PieceBuilder? _layBuilder;

    /// <summary>The layered assembler (the detail library and the layered config on it, as LayerMaskingTests' bench and the
    /// probe's layered list build theirs) and the piece builder, made once per run.</summary>
    private (LookAssembler Asm, PieceBuilder Builder) LayeredTools(GearLayersCatalog layers, GearDetailsConfig details)
    {
        if (_layAsm is null || _layBuilder is null)
        {
            var configs = PeopleConfigs.Current;
            _layAsm = new LookAssembler(_kitCatalog, _cfg, _palette, configs.Npc.Muted, configs.Gear.SlotCodes, _par) { Details = details, Layers = layers.Config };
            _layBuilder = new PieceBuilder(_kit, _palette, configs.Npc.Muted);
        }
        return (_layAsm, _layBuilder);
    }

    /// <summary>
    /// Every piece mesh of a look, the layered ones included, meshed at LOD0-LOD2 and, when <paramref name="level"/> is
    /// given, at that detail level too: the one layered meshing chain (LayeredMeshing.MeshesOf, row W0, request AR4h-1),
    /// the very function the headless probe's layered [peoplehash] list (Program.People.Armor.cs, LayeredMeshes) and the
    /// test bench call, so the hash lines it prints are of the bytes these figures draw by construction, not by two
    /// copies staying in step (until W0 this file held its own copy of the chain and of its AssetInk). The surface
    /// inputs (FIN-0's lab half, PROPOSAL rev 2 4.4: the edge polylines and every INK record the asset's details and
    /// exposed edge kits want, at LOD0 and at the level built) are handed by that chain, so a layered figure here always
    /// draws its INK; InkWiring still reads the clause off the built meshes.
    /// </summary>
    private List<PieceMesh> LayeredMeshesOf(LookRecipe look, GearLayersCatalog layers, GearDetailsConfig details, LevelVariant? level,
                                            List<string> notices, out int assets, CloseTally? tally = null)
    {
        var (asm, builder) = LayeredTools(layers, details);
        return LayeredMeshing.MeshesOf(look, asm, builder, _kit, layers, details, level, notices, out assets, tally is null ? null : tally.Add);
    }

    /// <summary>
    /// THE CLOSE RUNG'S COUNTS OF ONE LOOK (PROPOSAL rev 2, 3.9: "for the same look, at eye8, the new build must have at
    /// least today's count of INK and film records"; AR4h records them, REPORTED, not yet a gate): the INK records handed
    /// to the asset pieces (by region kind) and every placed module instance's depth at the lod0 and lodH ladder columns
    /// (a cell's deepest word). The record adds the records that survive LOD0's assembly (eye8 draws LOD0; eye4 LOD-H).
    /// FILM is 0: no film form exists yet (FIN-2 and the R4 shader terms bring it), and the record says so, so today's
    /// baseline reads as "no film", never as a missing column. The probe's CloseTally prints the same counts.
    /// </summary>
    private sealed class CloseTally
    {
        public int Inputs { get; private set; }
        public int Modules { get; private set; }
        private readonly SortedDictionary<string, int> _kinds = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> _lod0 = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> _lodH = new(StringComparer.Ordinal);

        /// <summary>The depth words, deepest first (T82's ranking: a cell holding several reads its deepest).</summary>
        private static readonly string[] Words = { "sil", "relief", "crease", "ink", "finish", "none" };

        public void Add(IEnumerable<InkRegion> ink, IEnumerable<DetailBuilder.ModuleInstance> instances)
        {
            foreach (var r in ink)
            {
                Inputs++;
                _kinds[r.Kind] = _kinds.GetValueOrDefault(r.Kind) + 1;
            }
            foreach (var i in instances)
            {
                Modules++;
                // The ladder's columns are v, lodH, lod0, lod1, lod2 (GearGrammar.LadderColumns).
                Bump(_lodH, Deepest(i.Ladder.Count > 1 ? i.Ladder[1] : Array.Empty<string>()));
                Bump(_lod0, Deepest(i.Ladder.Count > 2 ? i.Ladder[2] : Array.Empty<string>()));
            }
        }

        private static void Bump(SortedDictionary<string, int> d, string w) => d[w] = d.GetValueOrDefault(w) + 1;

        private static string Deepest(IReadOnlyList<string> cell)
        {
            foreach (var w in Words)
                if (cell.Contains(w)) return w;
            return cell.Contains(GearGrammar.DepthByDepth) ? "relief" : "none";
        }

        private static JsonObject Depths(SortedDictionary<string, int> d)
        {
            var o = new JsonObject();
            foreach (var w in Words) o[w] = d.GetValueOrDefault(w);
            return o;
        }

        /// <summary>The record's <c>close</c> object; <paramref name="assembled"/> is LOD0's assembled region count.</summary>
        public JsonObject Json(int assembled)
        {
            var kinds = new JsonObject();
            foreach (var k in GearGrammar.InkRegionKinds) kinds[k] = _kinds.GetValueOrDefault(k);
            return new JsonObject
            {
                ["inkInputs"] = Inputs, ["inkKinds"] = kinds, ["assembledLod0"] = assembled, ["film"] = 0,
                ["filmNote"] = "no film form until FIN-2", ["modules"] = Modules, ["lod0"] = Depths(_lod0), ["lodH"] = Depths(_lodH),
            };
        }
    }

    /// <summary>
    /// THE CAPTURE RULE'S INK CLAUSE, READ OFF THE BUILT MESHES (PROPOSAL rev 2 4.8; review rv-AR4h finding 1). Capture L1's
    /// defect was a lab chain that never called PeopleMesh.SetDetailInputs, so its figures drew no INK at all; a record
    /// that wrote a constant "inkWired: true" could never catch that defect coming back. So the clause is DERIVED from what
    /// the meshes hold after LayeredMeshesOf, never from the call site: <see cref="Pieces"/> counts every layered piece
    /// (an asset piece or an edge-module piece; a revision-3 piece takes no inputs), <see cref="Wired"/> those that hold
    /// inputs at every level the build meshed (PeopleMesh.InputsOf returns the shared DetailInputs.None for a level never
    /// handed any, so a reference compare tells "handed an empty list" from "never handed"), <see cref="Handed"/> the
    /// INK records those pieces hold at LOD0 (summed per piece: an asset's records go to each of its pieces), and
    /// <see cref="Wanted"/> the records the assets' details asked for (LayeredMeshing.InkOf's count, CloseTally.Inputs, computed
    /// before any hand-over). The figure is wired when every layered piece holds its inputs and, if the details want
    /// any record, at least one record arrived; the sheet's capture_evidence refuses it otherwise.
    /// </summary>
    private sealed record InkWiring(int Pieces, int Wired, int Handed, int Wanted)
    {
        public bool Ok => Wired == Pieces && (Wanted == 0 || Handed > 0);

        public static InkWiring Of(IReadOnlyList<PieceMesh> meshes, IReadOnlyList<string> levels, int wanted)
        {
            var layered = meshes.Where(m => m.Layered is not null).ToList();
            var wired = layered.Where(m => levels.All(l => !ReferenceEquals(m.InputsOf(l), DetailInputs.None))).ToList();
            return new InkWiring(layered.Count, wired.Count, wired.Sum(m => m.InputsOf("0").Records.Count), wanted);
        }

        /// <summary>The record's fields beside the shader names (the counts, so a refusal can say how far it fell short).</summary>
        public void WriteTo(JsonObject shader)
        {
            shader["inkWired"] = Ok;
            shader["inkPieces"] = Pieces;
            shader["inkPiecesWired"] = Wired;
            shader["inkRecordsHanded"] = Handed;
            shader["inkRecordsWanted"] = Wanted;
        }
    }

    /// <summary>
    /// A layered look built for drawing: the base body (and its LOD-H variant when <paramref name="withH"/>), every piece
    /// mesh, LOD0 with the people channels (AssemblePeople "0", as PeopleLibrary.AssembleLod0), LOD1 and LOD2 (Assemble, as
    /// AssembleLite) and LOD-H (AssemblePeople "h", as BuildLookH), the INK table from LOD0's regions. Timed whole (the
    /// record's build ms is a measurement, never a determinism claim).
    /// </summary>
    private LayeredBuild LayeredBuildOf(LookRecipe look, GearLayersCatalog layers, GearDetailsConfig details, bool withH)
    {
        // A look the run built moments ago (the strips' head-to-toe T4 is the mail row's and the strip's figure too) is
        // served from the run's small cache by its MeshKey, when the cached build holds every level asked for: a layered
        // T4 figure costs minutes to build (the probe's [peoplepiece] lines), and the same key is the same bytes.
        if (_layCache.FirstOrDefault(c => c.Look.MeshKey == look.MeshKey && (c.LodH is not null || !withH)) is { } hit)
            return hit;
        var built = BuildLayeredFresh(look, layers, details, withH);
        _layCache.Add(built);
        if (_layCache.Count > LayCacheSize) _layCache.RemoveAt(0);
        return built;
    }

    /// <summary>How many built looks the run keeps (oldest dropped first): enough for one head-to-toe tier's four mail
    /// twins and its strip figure, small enough that the run never holds more than a few large looks.</summary>
    private const int LayCacheSize = 6;

    private readonly List<LayeredBuild> _layCache = new();

    private LayeredBuild BuildLayeredFresh(LookRecipe look, GearLayersCatalog layers, GearDetailsConfig details, bool withH)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (asm, _) = LayeredTools(layers, details);
        var notices = new List<string>(look.Notices);
        var level = withH ? LevelVariant.For(GearGrammar.DetailLevel.LodH, details.Levels) : null;
        var close = new CloseTally();
        var meshes = LayeredMeshesOf(look, layers, details, level, notices, out var assets, close);
        var bm = asm.MeshBase(_kit, look.Race, look.Build, look.Head);
        if (level is not null) asm.MeshLevel(bm, "h", _kit.BaseRecipe(look.Race, look.Build, look.Head, level));
        // ROW W2 (request W1-1 / W2-1 item 1, review2 N-S2-11): the figure draws the CONFORMAL visible surface of every layer
        // its kind row puts on the conformal path (ConformalLayer.Routes), cut from this base body's own mesh at every level
        // it holds, and not the formed (lattice) solid, which stays the logical layer. After the base is meshed (its LOD-H
        // too, so the emitter builds that level) and before any assembly, as ConformalLayerTests' bench calls it; a look
        // with no layered piece comes back as the same list, so the lab's legacy figures are untouched.
        meshes = asm.Conformal(look, bm, meshes, _kit, layers, notices).ToList();
        var lod0 = asm.AssemblePeople(look, bm, meshes, "0", out var n0);
        var lod1 = asm.Assemble(look, bm, meshes, 1, out var n1);
        var lod2 = asm.Assemble(look, bm, meshes, 2, out var n2);
        PeopleArrays? lodH = null;
        if (level is not null)
        {
            lodH = asm.AssemblePeople(look, bm, meshes, "h", out var nh);
            notices.AddRange(nh);
        }
        notices.AddRange(n0.Concat(n1).Concat(n2));
        return new LayeredBuild
        {
            Look = look, Base = bm, Meshes = meshes, Lod0 = lod0, Lod1 = lod1, Lod2 = lod2, LodH = lodH,
            Ink = lod0.Regions.Count == 0 ? [] : InkRegions.Pack(lod0.Regions), Ms = sw.Elapsed.TotalMilliseconds,
            Notices = notices, Assets = assets, Close = close,
            Wiring = InkWiring.Of(meshes, level is null ? new[] { "0" } : new[] { "0", level.Letter.ToString() }, close.Inputs),
        };
    }

    /// <summary>The build's engine meshes (main thread), made once: LOD0 with its channels (ToDetailLookMesh, falling back
    /// to the lite mesh exactly as PeopleLibrary.Lod0Mesh does), LOD1 and LOD2 lite, LOD-H with its channels; and the
    /// look's detail material (PersonBody.DetailMaterialFor's arguments: its INK table, bright ink for an unmuted look,
    /// tiles per worn plan unit = the base's Unit x the race's gearScale, and the look's worn finish).</summary>
    /// <remarks>
    /// THE FINISH (row CT-5, PLAN_DELTA.md section 4; audit Stage 3 S3-001). This method's doc promised
    /// PersonBody.DetailMaterialFor's arguments, and CR5 added one more there (the look's F4 finish,
    /// <see cref="WornFinishBuilder.BuildWornFinish"/>) without this copy following, so every layered figure the lab ever
    /// drew bound <see cref="LookFinish.Identity"/> through PeopleShaders.ApplyFinishLocked's fallback: no variation,
    /// tarnish, glimmer or metal lift, and steel drew its dark blue albedo at every tier. The finish is now built by the
    /// SAME call on the SAME arguments the game's PersonBody makes (the look, PeopleLibrary.Context's palette), never a lab
    /// rule of its own, so a lab picture shows what the game would draw for that look - including the builder's known
    /// faults (S3-003: one slot per look, in the material of the last piece at the look's highest tier; S3-004: every gear
    /// family, hair and the painted underlayer included, bound to that slot), which are the builder's to fix and are
    /// reproduced here on purpose, so the lab makes them visible before the cut-over. Kept on the build
    /// (<see cref="LayeredBuild.Finish"/>) for the record (<see cref="FinishRecord"/>). The build cache stays sound: the
    /// finish reads only the pieces' tier and material, both in the look's MeshKey for a tiered piece.
    /// </remarks>
    private void Upload(LayeredBuild b, List<string> notices, LayeredBuild? finishFrom = null)
    {
        if (b.Uploaded is not null) return;
        ArrayMesh lod0;
        try { lod0 = PeopleAssets.ToDetailLookMesh(b.Lod0); }
        catch (Exception e)
        {
            notices.Add($"[layers] {b.Look.MeshKey:x16} LOD0 channels could not be uploaded ({e.GetType().Name}: {e.Message}); drawn lite");
            lod0 = PeopleAssets.ToLookMesh(b.Lod0.Core);
        }
        b.Uploaded = [lod0, PeopleAssets.ToLookMesh(b.Lod1), PeopleAssets.ToLookMesh(b.Lod2)];
        if (b.LodH is { } h)
        {
            try { b.UploadedH = PeopleAssets.ToDetailLookMesh(h); }
            catch (Exception e) { notices.Add($"[layers] {b.Look.MeshKey:x16} LOD-H could not be uploaded ({e.GetType().Name}: {e.Message}); LOD0 drawn"); }
        }
        var gearScale = _kitCatalog.Races.TryGetValue(b.Look.Race, out var race) ? race.GearScale : 1.0;
        var muted = b.Look.Muted ? (_ctx?.Npc ?? NpcLooksConfig.BuiltIn).Muted : null;
        b.Finish = WornFinishBuilder.BuildWornFinish(b.Look, PeopleLibrary.Context?.Palette);
        // CT-6: a marked twin (the worn catalogue's item-mask twin) binds its CELL's finish, not one built from its own
        // marked look: the finish is look-wide (one slot material lifts every tiered piece, S3-003), so a finish built
        // from the marked material would repaint pieces that are not the item and the twin's difference would no longer
        // be the item alone (capA: a Solteria's armature and the arming layers moved under every jewellery twin).
        if (finishFrom is not null) b.Finish = finishFrom.Finish;
        b.Material = PeopleShaders.DetailAvailable
            ? PeopleShaders.DetailInstance(b.Ink, false, brightInk: !b.Look.Muted, wornUnitTiles: (float)(b.Base.Recipe.Unit * gearScale), muted: muted,
                                           finish: b.Finish)
            : null;
    }

    /// <summary>
    /// What a layered figure's material bound for its finish, for the record (row CT-5; audit S3-006: no record could say
    /// whether a figure drew the identity). <c>bound</c> is <c>identity</c> (the builder returned none: no palette, or no
    /// tiered piece, each named in <c>why</c>) or <c>look</c>; <c>tier</c> is the look's highest piece tier, the one the
    /// builder reads; <c>material</c> is the slot's material and <c>materialsAtTier</c> every material worn at that tier
    /// (more than one is S3-003's case: one slot paints them all in one material). The slot's terms follow (variation,
    /// tarnish, glimmer, metal lift, its f0 target) and the gear families bound to it (S3-004's reach).
    /// <para>WHY THE MATERIAL IS ATTRIBUTED, NOT RE-DERIVED. Copying the builder's "last piece at the highest tier" rule here
    /// would be a second copy of it, the very drift S3-001 was (this file's copy of PersonBody's material rule). So the
    /// builder itself answers: each material worn at the top tier is handed to it alone (a one-piece look of that
    /// material's piece), and the material whose slot equals the bound slot is the slot's material. A slot no candidate
    /// reproduces, or two candidates reproduce, is listed as such, never guessed.</para>
    /// </summary>
    private static JsonObject FinishRecord(LookRecipe look, LookFinish? finish, MaterialPaletteConfig? palette)
    {
        var tier = look.Pieces.Select(p => p.Tier).DefaultIfEmpty(0).Max();
        var rec = new JsonObject { ["bound"] = finish is null ? "identity" : "look", ["tier"] = tier };
        if (finish is null)
        {
            rec["why"] = palette is null ? "no palette in the people context" : "no tiered piece (every piece Tier 0: the legacy kit)";
            return rec;
        }
        var atTier = look.Pieces.Where(p => p.Tier == tier && p.Material.Length > 0).ToList();
        rec["materialsAtTier"] = new JsonArray(atTier.Select(p => p.Material).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                                                     .Select(m => (JsonNode?)m).ToArray());
        var slot = finish.Slots.Count > 1 ? finish.Slots[1] : FinishSlot.Identity;
        var owners = atTier.GroupBy(p => p.Material, StringComparer.Ordinal)
                           .Where(g => WornFinishBuilder.BuildWornFinish(CopyLook(look, new[] { g.Last() }), palette) is { } one
                                       && one.Slots.Count > 1 && one.Slots[1] == slot)
                           .Select(g => g.Key).Order(StringComparer.Ordinal).ToList();
        rec["material"] = owners.Count == 1 ? owners[0] : null;
        if (owners.Count != 1)
            rec["materialNote"] = owners.Count == 0 ? "no material worn at the top tier reproduces the bound slot"
                                                    : $"{owners.Count} materials reproduce the bound slot: {string.Join(", ", owners)}";
        rec["inPalette"] = owners.Count == 1 && palette is not null && palette.Materials.ContainsKey(owners[0]);
        rec["slot"] = new JsonObject
        {
            ["variation"] = Num(slot.Variation), ["tarnish"] = Num(slot.Tarnish), ["glimmer"] = Num(slot.Glimmer),
            ["metalLift"] = Num(slot.MetalLift), ["f0"] = new JsonArray(Num(slot.F0R), Num(slot.F0G), Num(slot.F0B)),
            ["tarnishColour"] = new JsonArray(Num(slot.TarnishR), Num(slot.TarnishG), Num(slot.TarnishB)),
        };
        rec["families"] = new JsonArray(SurfaceChart.SubClasses.Where(f => finish.FamilySlots[SurfaceChart.SubClassOf(f)] == 1)
                                                               .Select(f => (JsonNode?)f).ToArray());
        return rec;
    }

    /// <summary>
    /// Draws <paramref name="b"/> on the posed bare body at <paramref name="level"/> (0-2, or 3 for LOD-H, LOD0 when the
    /// build has none): the mesh swapped, the look's detail material on a mesh with channels (PersonBody's rule, spec
    /// 5.12.7), the lite PeopleSolid otherwise, the span uniform from the look's own assembled apex, and a cull box grown
    /// from the assembled rest so a crest or a pauldron is never culled.
    /// </summary>
    private static void ShowLayered(RaceBody body, LayeredBuild b, int level)
    {
        var mi = body.Body.MeshInstance!;
        var mesh = level == 3 ? b.UploadedH ?? b.Uploaded![0] : b.Uploaded![Math.Clamp(level, 0, 2)];
        mi.Mesh = mesh;
        mi.SetSurfaceOverrideMaterial(0, PeopleAssets.HasDetailChannels(mesh) && PeopleShaders.DetailAvailable ? b.Material : null);
        mi.SetInstanceShaderParameter(PeopleShaders.PSpan, b.Lod0.Core.Rest.ApexY);
        var bounds = b.Lod0.Core.Rest.Bounds;
        mi.CustomAabb = new Aabb(bounds.Position - Vector3.One * 0.5f, bounds.Size + Vector3.One);
    }

    /// <summary>The level a view draws: LOD-H at eye4 (the close rows, D178's hTiles), LOD1 from 28 tiles (T51), else LOD0.</summary>
    private static int LayerLevelOf(View v) => v.Name.StartsWith("eye4", StringComparison.Ordinal) || v.Name.StartsWith("seat", StringComparison.Ordinal) ? 3
                                          : v.Dist >= 28f ? 1 : 0;

    /// <summary>
    /// The tier strips' cameras (spec 12.1 layers: eye4, eye8, eye14 and game14, front, three-quarter and back; high14;
    /// the turntable; and, for T51, game28 and eye28 at LOD1), with <paramref name="seated"/> adding the seated sheet's
    /// two views (eye4 from the side, and from below the shoulder). The gap close-ups are cut by the sheet from the eye4
    /// and eye8 shots at the joints' projections (the record carries them).
    ///
    /// <c>far40_front</c>/<c>far40_tq</c> (row D1, PLAN_DELTA.md section 4: "Drill F ... at game14, eye14 and a 40 px
    /// figure"): a third, farther game-style camera (the same yaw/pitch/FOV convention as game14) at Dist 32 tiles, so a
    /// standing figure (height 1.70 tiles, this file's own LayersStage constant) renders about 1.70 x 1080 / (2 x 32 x
    /// tan 36 deg) =~ 39.5 px tall - the "40 px figure" VAS 2.6 and THIN_FINISH_PLAN.md 13.6 ask Drill F to read the far
    /// rung at, distinct from game14/eye14 (which render the same figure at roughly 90-100 px) and from game28/eye28
    /// (T51's LOD1 read, a different question). LayerLevelOf already routes any Dist >= 28 to LOD1, so this view draws
    /// the same coarse mesh T51 does, which is correct for a view this far out.
    /// </summary>
    private static List<View> StripViews(float height, bool seated)
    {
        var eye = VerticalFov(EyeFovH);
        var v = new List<View>();
        v.AddRange(ExamineSides.Select(s => Eye4(s.Name, s.Yaw)));
        v.AddRange(ExamineSides.Select(s => new View($"eye8_{s.Name}", s.Yaw, 0f, eye, 8f, true)));
        v.AddRange(ExamineSides.Select(s => new View($"eye14_{s.Name}", s.Yaw, 0f, eye, 14f, true)));
        v.AddRange(ExamineSides.Select(s => new View($"game14_{s.Name}", s.Yaw, -18.3f, 72f, 14f, false)));
        v.AddRange(ExamineSides.Where(s => s.Name is "front" or "tq").Select(s => new View($"far40_{s.Name}", s.Yaw, -18.3f, 72f, 32f, false)));
        v.Add(new View("game14", 20f, -18.3f, 72f, 14f, false));
        v.Add(new View("high14", 20f, -55f, 72f, 14f, false));
        v.Add(new View("game28", 20f, -18.3f, 72f, 28f, false));
        v.Add(new View("eye28", 0f, 0f, eye, 28f, true));
        v.AddRange(TurnYaws.Select(y => new View($"turn_{y:000}", y, -8f, 60f, 2.6f * height, false)));
        if (seated)
        {
            v.Add(new View("seat_side", 90f, 0f, eye, 4f, true));
            v.Add(new View("seat_below", 30f, 25f, 60f, 2.2f, false));
        }
        return v;
    }

    /// <summary>The fit lineup's and the K1 rows' cameras (spec 12.1: game14 and eye14, front, three-quarter, side and
    /// back; eye8 for the K1 row's close read).</summary>
    private static List<View> LineupViews(bool close)
    {
        var eye = VerticalFov(EyeFovH);
        var sides = new (string Name, float Yaw)[] { ("front", 0f), ("tq", 45f), ("side", 90f), ("back", 180f) };
        var v = sides.Select(s => new View($"game14_{s.Name}", s.Yaw, -18.3f, 72f, 14f, false))
                     .Concat(sides.Select(s => new View($"eye14_{s.Name}", s.Yaw, 0f, eye, 14f, true))).ToList();
        if (close) v.AddRange(ExamineSides.Select(s => new View($"eye8_{s.Name}", s.Yaw, 0f, eye, 8f, true)));
        return v;
    }

    /// <summary>Where a view aims: the turntable at 0.45 of the figure's height (as the races set), the seated views at
    /// the shoulder line, every other orbit view at RaceTargetY; eye views look level from EyeHeight whatever this is.</summary>
    private static Vector3 LayerTarget(View v, float top)
        => new(0f, v.Name.StartsWith("turn_", StringComparison.Ordinal) ? 0.45f * top
                   : v.Name.StartsWith("seat", StringComparison.Ordinal) ? 0.80f * top : RaceTargetY, 0f);

    /// <summary>One figure of a layered set: its id, group, race, build, wear, catalog (fits on or off) and cameras.</summary>
    private sealed record LayerFig(string Id, string Group, string Race, IReadOnlyList<LayerWear> Wear, GearLayersCatalog Layers,
                                   IReadOnlyList<View> Views, bool LevelH, bool FitsOff);

    /// <summary>The figure's look: ComposeLook on a preview figure of its race (bald, the race's default features) wearing
    /// the layered gear, so the race's replacements, hide rules and splay are a preview's.</summary>
    private LookRecipe LayeredLook(LayerFig f, IReadOnlyDictionary<string, string>? material = null)
    {
        var fig = Fig(f.Id, f.Group, f.Race) with { Set = "layers", GearPath = GearPathMode.Layered, Worn = LayeredWorn(f.Wear, f.Layers, f.Race) };
        var look = ComposeLook(fig);
        if (material is null) return look;
        // The marked twin (the mail readability row): the same look with every piece of the named strata in the marked
        // material. Only RGB changes (a material moves no triangle and no placement), so the pixels that change between
        // the two pictures are exactly that stratum's visible pixels.
        return CopyLook(look, look.Pieces.Select(p => material.TryGetValue(p.Stratum, out var m) ? p with { Material = m } : p).ToList());
    }

    /// <summary>A look with its pieces replaced and every other field kept (LookRecipe is a class, not a record).</summary>
    private static LookRecipe CopyLook(LookRecipe l, IReadOnlyList<LookPiece> pieces) => new()
    {
        KitVersion = l.KitVersion, Race = l.Race, Build = l.Build, Head = l.Head, SkinTone = l.SkinTone, AccentTone = l.AccentTone,
        WingOutDeg = l.WingOutDeg, WingBackDeg = l.WingBackDeg, HairTone = l.HairTone, UnderlayerTint = l.UnderlayerTint,
        Muted = l.Muted, ArmSplayDeg = l.ArmSplayDeg, Pieces = pieces, Held = l.Held, Flair = l.Flair, Mark = l.Mark,
        DevMarker = l.DevMarker, Notices = l.Notices,
    };

    /// <summary>The bare body a layered look is drawn on: the look's race pieces only (no equipment slot), the same race,
    /// build, head and splay, so PeopleLibrary builds the same base body, rig and Skin and the solver poses the same
    /// rest.</summary>
    private static LookRecipe BareOf(LookRecipe l) => CopyLook(l, l.Pieces.Where(p => p.EquipSlot.Length == 0).ToList());

    /// <summary>Each worn outfit's composed sentence (ArmorSentence.Sentence, the armor-dump's, D126) and its structure
    /// key text, one string per outfit.</summary>
    private static List<string> SentencesOf(LookRecipe look, GearLayersCatalog layers, GearDetailsConfig details)
        => look.Layered is not { } l ? new List<string>()
           : l.Outfits.Select(o => ArmorSentence.Sentence(o, l, layers.Config, details, look.Build)).ToList();

    /// <summary>
    /// Spawns the bare body of <paramref name="look"/>, waits for it and poses it at rest (the races set's five ticks at
    /// LOD0), then hides its nameplate. Null, with the error added, when the body never became Ready.
    /// </summary>
    private async Task<RaceBody?> PosedBare(string id, LookRecipe look, List<string> errors)
    {
        var fig = Fig(id, "layers", look.Race, look.Build, look.Head) with { Set = "layers" };
        var body = SpawnRace(fig, BareOf(look), Vector3.Zero);
        if (!await WaitReady(new[] { body }))
        {
            errors.Add($"[layers] {id}: the bare body never became Ready (see the [people] warnings)");
            body.Root.QueueFree();
            return null;
        }
        for (var t = 0; t < RestTicks; t++) TickRace(body, LodPoseDistance[0]);
        body.Body.NameplateText = "";
        return body;
    }

    /// <summary>
    /// One layered figure captured: composed, built, drawn on its posed bare body, each view in colour and (for every view
    /// but the turntable and the close rows) as a mask, into <c>&lt;shot&gt;/&lt;set&gt;/&lt;id&gt;/</c>; its record carries
    /// the wear, the sentences, the look key, the vertices per level, the build ms, the INK record count, the joints and
    /// each view's projection (joints, ground, pixel scale), so the sheet crops regions and gaps and scales by the record.
    /// Returns the build (for the sections that reuse it) or null on a failure, which is in <paramref name="errors"/>.
    /// <para>CT-4 (the worn catalog's layered half, CatalogWornLayeredStage) is the one caller of the four optional
    /// arguments, each defaulting to exactly what the layered sets did before it, so `layers` and `slice-armor` draw and
    /// record byte-for-byte as they did: <paramref name="compose"/> composes the look in place of
    /// <see cref="LayeredLook"/> (a SHIPPED item's look instead of a D66 preview), called inside the same try, so a look
    /// that cannot compose is "not built" with its exception like one that cannot mesh; <paramref name="record"/>'s keys
    /// are copied over the record's own (the catalog's item columns, its path labels, the item's own material in place
    /// of OutfitMaterial's preview one); <paramref name="recordKey"/> is the key in metrics_raw.json's figures (the
    /// catalog's is the figure's folder id, as every races-engine figure's is, so people_sheet_items.py finds its
    /// pictures by it); <paramref name="plainBackdrop"/> draws the colour pass against the catalog's plain backdrop
    /// (SetPlainBackdrop, CR6/CT-1), so a layered catalog picture sits on the same backdrop as its legacy twin. CT-6 adds a fifth,
    /// <paramref name="viewsAt"/>: the views as a function of the build's own height (the worn catalogue's frame rows),
    /// read once the body is posed; without it the figure's own fixed views draw, as before. And a sixth,
    /// <paramref name="finishFrom"/>: the build whose finish this figure binds (a marked twin binds its cell's; see
    /// Upload), none for every other caller.</para>
    /// </summary>
    private async Task<LayeredBuild?> CaptureLayered(string set, LayerFig f, GearDetailsConfig details, List<string> errors,
                                                     bool masks = true, Func<LookRecipe>? compose = null, JsonObject? record = null,
                                                     string? recordKey = null, bool plainBackdrop = false,
                                                     Func<float, IReadOnlyList<View>>? viewsAt = null, LayeredBuild? finishFrom = null)
    {
        var dir = Path.Combine(_shotDir, set, f.Id);
        Directory.CreateDirectory(dir);
        var rec = new JsonObject
        {
            ["set"] = set, ["group"] = f.Group, ["race"] = f.Race, ["fitsOff"] = f.FitsOff, ["material"] = string.Join(",", f.Wear.Select(w => OutfitMaterial(f.Layers, w.Slot, w.Outfit)).Distinct()),
            ["wear"] = new JsonArray(f.Wear.Select(w => (JsonNode?)new JsonObject { ["slot"] = w.Slot, ["outfit"] = w.Outfit, ["tier"] = w.Tier }).ToArray()),
        };
        foreach (var (key, value) in record ?? new JsonObject()) rec[key] = value?.DeepClone();
        var recErrors = new JsonArray();
        rec["errors"] = recErrors;
        _rawFigures[recordKey ?? $"{set}:{f.Id}"] = rec;
        LayeredBuild b;
        try
        {
            b = LayeredBuildOf(compose is null ? LayeredLook(f) : compose(), f.Layers, details, f.LevelH);
        }
        catch (Exception e)
        {
            var msg = $"[layers] {f.Id}: not built: {e.GetType().Name}: {e.Message}";
            errors.Add(msg);
            Line(recErrors, msg);
            return null;
        }
        var look = b.Look;
        rec["build"] = look.Build;
        rec["head"] = look.Head;
        rec["meshKey"] = look.MeshKey.ToString("x16");
        rec["sentences"] = new JsonArray(SentencesOf(look, f.Layers, details).Select(s => (JsonNode?)s).ToArray());
        rec["verts"] = new JsonArray(b.Lod0.Core.Positions.Length, b.Lod1.Positions.Length, b.Lod2.Positions.Length, b.LodH?.Core.Positions.Length ?? 0);
        rec["buildMs"] = Num(b.Ms);
        rec["inkRecords"] = b.Lod0.Regions.Count;
        rec["close"] = b.Close.Json(b.Lod0.Regions.Count);
        rec["assets"] = b.Assets;
        rec["pieces"] = new JsonArray(look.Pieces.Select(p => (JsonNode?)(p.PieceId + (p.Stratum.Length > 0 ? $"@{p.Stratum}.t{p.Tier}" : ""))).ToArray());
        // CT-4: a record handed in with notices of its own (the catalog's GearLook notices) keeps them ahead of the
        // build's; with none (`layers`, `slice-armor`) the list is the build's alone, as before.
        var ownNotices = rec["notices"] is JsonArray given ? given.Select(n => n?.GetValue<string>() ?? "").ToList() : new List<string>();
        rec["notices"] = new JsonArray(ownNotices.Concat(b.Notices.Distinct(StringComparer.Ordinal).Where(n => !n.StartsWith("[body]", StringComparison.Ordinal)))
                                                 .Distinct(StringComparer.Ordinal).Select(n => (JsonNode?)n).ToArray());
        var body = await PosedBare(f.Id, look, errors);
        if (body is null) return b;
        try
        {
            var notices = new List<string>();
            Upload(b, notices, finishFrom);
            foreach (var n in notices) Line(recErrors, n);
            // THE CAPTURE RULE (PROPOSAL rev 2 4.8): a picture is evidence of a look only when it was drawn through the real
            // people shader with the INK inputs wired. The record names the shader each level drew with, so the sheet
            // refuses a figure that fell back to the lite material (no detail channels uploaded) instead of showing it,
            // and carries the INK clause as InkWiring read it off the built meshes (with its counts), so a chain that
            // stops handing the inputs is refused too.
            var shader = new JsonObject
            {
                ["lod0"] = b.Material is not null && PeopleAssets.HasDetailChannels(b.Uploaded![0]) ? "people-detail" : "lite",
                ["lodH"] = b.UploadedH is { } uh && b.Material is not null && PeopleAssets.HasDetailChannels(uh) ? "people-detail" : "none",
            };
            b.Wiring.WriteTo(shader);
            // CT-5 (audit S3-006): the finish the detail material bound, beside the shader names, so a record says whether
            // a figure drew the identity and, when not, in which material and at which tier (LOD1 and LOD2 draw the lite
            // material, which carries no finish at any time, as in the game: PersonBody.ApplySurfaceMaterial).
            if (b.Material is not null) shader["finish"] = FinishRecord(b.Look, b.Finish, PeopleLibrary.Context?.Palette);
            rec["shader"] = shader;
            var top = b.Lod0.Core.Rest.Bounds.End.Y - body.Body.Asset!.Rig.Crouch;
            // CT-6: a caller that frames by the figure's own height (the worn catalogue's frame rows) gets its views
            // here, at the tallest point this build draws, as CaptureRaceFigure hands its view sets the same number;
            // every other caller draws the figure's own fixed views, as before.
            var views = viewsAt?.Invoke(top) ?? f.Views;
            rec["apex"] = Num(b.Lod0.Core.Rest.ApexY);
            rec["joints"] = JointsJson(body);
            rec["crown"] = Num(RaceTree.HitOf(_ctx!.Kit, f.Race, look.Build).Height);
            var proj = new JsonObject();
            var shots = new JsonArray();
            var levels = new JsonObject();
            _day?.SetFraction(NoonFraction);
            SetMaskModeRace(false, new[] { body });
            if (plainBackdrop) SetPlainBackdrop(true);
            foreach (var v in views)
            {
                var level = LayerLevelOf(v);
                ShowLayered(body, b, level);
                Aim(LayerTarget(v, top), v);
                proj[v.Name] = ProjectRace(body, RaceTree.HitOf(_ctx!.Kit, f.Race, look.Build).Height);
                levels[v.Name] = level == 3 && b.UploadedH is null ? 0 : level;
                await Shot(Path.Combine(dir, v.Name + ".png"));
                shots.Add((JsonNode?)v.Name);
            }
            // The plain backdrop is the colour pass's only: put the live sky and ground back before anything else draws
            // (the mask pass below sets its own black either way; a set without masks goes on to its next figure).
            if (plainBackdrop) SetPlainBackdrop(false);
            if (masks)
            {
                SetMaskModeRace(true, new[] { body });
                foreach (var v in views.Where(v => !v.Name.StartsWith("turn_", StringComparison.Ordinal) && !v.Name.StartsWith("eye4", StringComparison.Ordinal)
                                                     && !v.Name.StartsWith("seat", StringComparison.Ordinal)))
                {
                    ShowLayered(body, b, LayerLevelOf(v));
                    Aim(LayerTarget(v, top), v);
                    await Shot(Path.Combine(dir, "mask_" + v.Name + ".png"));
                    shots.Add((JsonNode?)("mask_" + v.Name));
                }
                SetMaskModeRace(false, new[] { body });
            }
            rec["proj"] = proj;
            rec["levels"] = levels;
            rec["shots"] = shots;
            GD.Print($"[layers] {set} {f.Id}: key={look.MeshKey:x16} verts={b.Lod0.Core.Positions.Length}/{b.Lod1.Positions.Length}/{b.Lod2.Positions.Length}/{b.LodH?.Core.Positions.Length ?? 0} ink={b.Lod0.Regions.Count} build={b.Ms:0}ms");
        }
        finally
        {
            body.Root.Visible = false;
            body.Root.QueueFree();
            await Frames(2);
        }
        return b;
    }

    /// <summary>
    /// The stage of both sets. Reads the library's layered catalog and detail library, refuses a root with no layered
    /// outfit (naming why), takes the filter's sections and outfit ids, then runs each section in turn and returns every
    /// error (a figure that did not build, a body that never became Ready). The day is reset to noon after every
    /// section that moved it.
    /// </summary>
    private async Task<IReadOnlyList<string>> LayersStage(bool slice)
    {
        var set = slice ? "slice-armor" : "layers";
        var errors = new List<string>();
        var layers = _ctx?.Layers as GearLayersCatalog;
        var details = _ctx?.Details;
        if (layers is null || details is null)
        {
            errors.Add($"[layers] {set} needs the layered config and the detail library (layers {(layers is null ? "absent" : "loaded")}, details {(details is null ? "absent" : "loaded")})");
            return errors;
        }
        var outfits = layers.Config.Outfits;
        if (outfits.Sum(kv => kv.Value.Count) == 0)
        {
            errors.Add($"[layers] {set}: the content root ({_root}) holds no layered outfit (the shipped gear-outfits files are scaffolds until AR3); " +
                       "run it on a root that holds outfits (AR4h's w19/AR4h/toyroot holds AR1a's toy outfits)");
            return errors;
        }
        var tokens = _setFilter?.Split(',') ?? Array.Empty<string>();
        var sections = tokens.Where(t => LayerSections.Contains(t)).ToHashSet(StringComparer.Ordinal);
        var known = outfits.Values.SelectMany(v => v.Keys).ToHashSet(StringComparer.Ordinal);
        // Every people the lab can draw, in the lineup's order: Planoman first, then each race the kit loaded and did not
        // refuse, in the races block's order. The lineup and the race tokens read this one list, so a race strip and a
        // lineup figure can never disagree about which peoples exist.
        var peoples = new[] { KitCatalog.Planoman }.Concat(_kitCatalog.Races.Where(kv => kv.Value.InvalidReason is null && kv.Key != KitCatalog.Planoman)
                                                                         .Select(kv => kv.Key)).ToList();
        // The race tokens, each read to the people it names (`races` stays itself): `race-<id>` always, a bare people id
        // only where it is not a section (a section word keeps its section meaning; see A RACE TOKEN IS NEVER GUESSED).
        // The bare ids the filter can take, and the advertised list, leave the section words out for the same reason.
        var bareRaces = peoples.Where(p => !LayerSections.Contains(p)).ToList();
        string RaceOf(string t) => t.StartsWith(RaceTokenPrefix, StringComparison.Ordinal) ? t[RaceTokenPrefix.Length..] : t;
        // CT-5: the tier tokens (`t1`..`t4`) and the pair tokens (`<slot>.<outfit>`, a word with a dot), each read by its
        // shape alone and kept out of the race and outfit readings, so a word is one kind of token only; a word that is
        // also a people or an outfit id is refused below (see WHICH TIERS AND WHICH SLOTS).
        static bool IsTier(string t) => t.Length == 2 && t[0] == 't' && t[1] is >= '1' and <= '4';
        var tierTokens = tokens.Where(t => !LayerSections.Contains(t) && IsTier(t)).ToHashSet(StringComparer.Ordinal);
        var pairTokens = tokens.Where(t => !LayerSections.Contains(t) && !IsTier(t) && t.Contains('.')).ToHashSet(StringComparer.Ordinal);
        var raceTokens = tokens.Where(t => !LayerSections.Contains(t) && !tierTokens.Contains(t) && !pairTokens.Contains(t)
                                           && (t == AllRacesToken || bareRaces.Contains(t) || t.StartsWith(RaceTokenPrefix, StringComparison.Ordinal)))
                               .ToHashSet(StringComparer.Ordinal);
        var only = tokens.Where(t => !LayerSections.Contains(t) && !raceTokens.Contains(t) && !tierTokens.Contains(t) && !pairTokens.Contains(t))
                         .ToHashSet(StringComparer.Ordinal);
        var raceList = $"{string.Join("|", bareRaces)}|{AllRacesToken}, or {RaceTokenPrefix}<id> for any of {string.Join("|", peoples)}";
        // A word that names both a people and an outfit cannot be read either way without guessing: refused, naming it.
        foreach (var t in raceTokens.Where(known.Contains))
            errors.Add($"[layers] {set}: '{t}' names both a race and an outfit id of this root; the filter cannot tell which is meant");
        // `race-<id>` must name a people the lab can draw: one the kit refused is named with its reason, any other word is
        // not a people at all.
        foreach (var t in raceTokens.Where(t => t != AllRacesToken && !peoples.Contains(RaceOf(t))))
            errors.Add(_kitCatalog.Races.TryGetValue(RaceOf(t), out var refusedRace) && refusedRace.InvalidReason is not null
                ? $"[layers] {set}: '{t}' is a race the kit refused ({refusedRace.InvalidReason}); it cannot be drawn"
                : $"[layers] {set}: '{t}' names no people of the kit (a race is {raceList})");
        // A section word that is also a people, beside a section that draws the strips: either reading draws something
        // plausible (the section, or the people's strips), so the word is refused, pointing at the spelling that is only
        // a race. Alone or beside other sections it keeps its section meaning, unchanged.
        if (sections.Overlaps(StripSections))
            foreach (var t in sections.Where(peoples.Contains).OrderBy(x => x, StringComparer.Ordinal))
                errors.Add($"[layers] {set}: '{t}' names both a section and a race, and this filter also runs a strip section " +
                           $"({string.Join("|", StripSections)}); it cannot tell which is meant: write '{RaceTokenPrefix}{t}' for that race's strips " +
                           $"(or '{AllRacesToken}' for every people), or drop the strip section to run the '{t}' section");
        // A race token chooses the people of the strips and head-to-toe figures only: a filter whose sections draw none
        // would draw nothing on that people while the stage record named it, so it is refused, naming the sections.
        if (raceTokens.Count > 0 && sections.Count > 0 && !sections.Overlaps(StripSections))
            errors.Add($"[layers] {set}: race token(s) {string.Join(", ", raceTokens.OrderBy(x => x, StringComparer.Ordinal))} choose the people of the " +
                       $"strip sections ({string.Join("|", StripSections)}) only, and this filter runs none of them ({string.Join("|", LayerSections.Where(sections.Contains))})");
        // CT-5: a tier or pair word that also names a people or an outfit id cannot be read either way without guessing.
        foreach (var t in tierTokens.Concat(pairTokens).Where(t => peoples.Contains(t) || known.Contains(t)).Order(StringComparer.Ordinal))
            errors.Add($"[layers] {set}: '{t}' is a {(tierTokens.Contains(t) ? "tier" : "slot pair")} token and also names {(peoples.Contains(t) ? "a race" : "an outfit id")} of this root; the filter cannot tell which is meant");
        // A pair must name a slot and an outfit this root holds for that slot: anything else would narrow to nothing while
        // the record named it, so it is refused with the pairs the root does hold.
        var pairsKnown = LayersSlots.Where(outfits.ContainsKey).SelectMany(sl => outfits[sl].Keys.Select(o => $"{sl}.{o}")).ToHashSet(StringComparer.Ordinal);
        foreach (var t in pairTokens.Where(t => !pairsKnown.Contains(t) && !known.Contains(t)).Order(StringComparer.Ordinal))
            errors.Add($"[layers] {set}: '{t}' is not a '<slot>.<outfit>' pair of this root ({string.Join(", ", pairsKnown.Order(StringComparer.Ordinal))})");
        // A tier token chooses the tiers of the strip sections only (as a race token chooses their people): a filter whose
        // sections draw none would draw nothing at that tier while the stage record named it, so it is refused.
        if (tierTokens.Count > 0 && sections.Count > 0 && !sections.Overlaps(StripSections))
            errors.Add($"[layers] {set}: tier token(s) {string.Join(", ", tierTokens.Order(StringComparer.Ordinal))} choose the tiers of the " +
                       $"strip sections ({string.Join("|", StripSections)}) only, and this filter runs none of them ({string.Join("|", LayerSections.Where(sections.Contains))})");
        // CT-6 (request MG-S2.CT-5-1 part 1): a pair token narrows the PER-SLOT list only, and with no bare outfit id
        // beside it the head-to-toe figures are skipped (Wanted, below), so a filter whose sections read the head-to-toe
        // figures alone (nerrus, mail, tod; every section of the slice, which draws no per-slot figure) would draw nothing
        // while the stage record named the pairs. Refused by name, as the tier tokens are above.
        var pairReaders = slice ? Array.Empty<string>() : PairSections;
        var pairsRead = sections.Count == 0 ? pairReaders.Length > 0 : sections.Overlaps(pairReaders);
        if (pairTokens.Count > 0 && only.Count == 0 && !pairsRead)
            errors.Add($"[layers] {set}: slot pair token(s) {string.Join(", ", pairTokens.Order(StringComparer.Ordinal))} choose the per-slot " +
                       $"figures of the sections that read them ({(pairReaders.Length == 0 ? $"none on {set}" : string.Join("|", pairReaders))}) only, and this " +
                       $"filter names no bare outfit and runs none of them ({(sections.Count == 0 ? "every section" : string.Join("|", LayerSections.Where(sections.Contains)))}); " +
                       "its head-to-toe sections would draw nothing");
        foreach (var t in only.Where(t => !known.Contains(t)))
            errors.Add(_kitCatalog.Races.TryGetValue(t, out var refused) && refused.InvalidReason is not null
                ? $"[layers] {set}: '{t}' is a race the kit refused ({refused.InvalidReason}); it cannot be drawn"
                : $"[layers] {set}: '{t}' is neither a section ({string.Join("|", LayerSections)}), a race ({raceList}), a tier (t1..t4), a '<slot>.<outfit>' pair nor an outfit id of this root ({string.Join(", ", known.OrderBy(x => x, StringComparer.Ordinal))})");
        if (errors.Count > 0) return errors;
        // The peoples the strips and head-to-toe figures are drawn on, and whether their ids carry the race: none named is
        // Planoman alone with unprefixed ids (the set's output before CT-2, unchanged in ids and records); `races` is
        // every people; otherwise the named ones, in the lineup's order whatever order the filter wrote them in.
        var stripRaces = raceTokens.Count == 0 ? new List<string> { KitCatalog.Planoman }
                       : raceTokens.Contains(AllRacesToken) ? peoples
                       : peoples.Where(p => raceTokens.Select(RaceOf).Contains(p)).ToList();
        string FigId(string race, string id) => raceTokens.Count == 0 ? id : $"{race}.{id}";
        bool On(string section) => sections.Count == 0 || sections.Contains(section);
        // An outfit's head-to-toe figures (and its per-slot figures) are wanted when the filter names no outfit and no pair,
        // or names it bare; a pair adds its one per-slot figure only (CT-5), so a pairs-only filter draws no full figure.
        bool Wanted(string outfit) => only.Count == 0 && pairTokens.Count == 0 || only.Contains(outfit);
        bool WantedPair(string slot, string outfit) => Wanted(outfit) || pairTokens.Contains($"{slot}.{outfit}");
        // The strips' tiers (CT-5): the named ones in ascending order, or all four with no tier token (the loop as before).
        var stripTiers = tierTokens.Count == 0 ? new[] { 1, 2, 3, 4 } : tierTokens.Select(t => t[1] - '0').Order().ToArray();
        if (PeopleShaders.DetailAvailable) PeopleShaders.ConfigureDetails(details);
        var dir = Path.Combine(_shotDir, set);
        Directory.CreateDirectory(dir);
        // The head-to-toe figures: every outfit id that outfits all five armor slots (the slice's heavy figure), in
        // ordinal order. The per-slot figures: every (slot, outfit) of the catalog, slots in dressing order.
        var full = known.Where(o => LayersSlots.All(s => outfits.TryGetValue(s, out var row) && row.ContainsKey(o)) && Wanted(o))
                        .OrderBy(o => o, StringComparer.Ordinal).ToList();
        var perSlot = LayersSlots.Where(outfits.ContainsKey)
                                 .SelectMany(s => outfits[s].Keys.Where(o => WantedPair(s, o)).OrderBy(o => o, StringComparer.Ordinal).Select(o => (Slot: s, Outfit: o)))
                                 .ToList();
        IReadOnlyList<LayerWear> FullWear(string outfit, int tier) => LayersSlots.Select(s => new LayerWear(s, outfit, tier)).ToList();
        var height = 1.70f;
        var nerrus = _kitCatalog.Races.ContainsKey("nerrus") ? "nerrus" : null;
        var k1 = layers.WithoutFits();
        var meta = new JsonObject
        {
            ["set"] = set, ["root"] = _root, ["material"] = LayersMaterial, ["full"] = new JsonArray(full.Select(o => (JsonNode?)o).ToArray()),
            ["perSlot"] = new JsonArray(perSlot.Select(x => (JsonNode?)$"{x.Slot}.{x.Outfit}").ToArray()),
            ["sections"] = new JsonArray(LayerSections.Where(On).Select(s => (JsonNode?)s).ToArray()),
        };
        // Only a run that named a race records which (a run without one keeps the record it always wrote); a race token is
        // refused above unless a strip section runs, so the record never names a people nothing was drawn on.
        if (raceTokens.Count > 0) meta["races"] = new JsonArray(stripRaces.Select(r => (JsonNode?)r).ToArray());
        // CT-5, by the same rule: only a run that named tiers or pairs records them.
        if (tierTokens.Count > 0) meta["tiers"] = new JsonArray(stripTiers.Select(t => (JsonNode?)t).ToArray());
        if (pairTokens.Count > 0) meta["pairs"] = new JsonArray(pairTokens.Order(StringComparer.Ordinal).Select(p => (JsonNode?)p).ToArray());
        try
        {
            // 1. THE TIER STRIPS (and the seated views and the gap close-ups' source shots).
            if (On("strips") || On("gaps") || On("seated"))
            {
                // One people at a time (CT-2): each race's strips and head-to-toe figures are the very figures Planoman
                // gets with the race swapped in, so the cameras (StripViews), masks and projections are Planoman's by
                // construction. The cameras keep Planoman's 1.70-tile height for every people: one camera set is what
                // lets a sheet lay the peoples' strips side by side at one scale.
                var figs = new List<LayerFig>();
                foreach (var race in stripRaces)
                {
                    if (!slice)
                        foreach (var (slot, outfit) in perSlot)
                            foreach (var tier in stripTiers)
                                figs.Add(new LayerFig(FigId(race, $"{slot}.{outfit}.t{tier}"), "strip", race, new[] { new LayerWear(slot, outfit, tier) },
                                                      layers, StripViews(height, seated: slot == "chestplate" && tier is 1 or 4), true, false));
                    foreach (var outfit in full)
                        foreach (var tier in stripTiers)
                            figs.Add(new LayerFig(FigId(race, $"full.{outfit}.t{tier}"), "full", race, FullWear(outfit, tier), layers,
                                                  StripViews(height, seated: false), true, false));
                }
                foreach (var f in figs) await CaptureLayered(set, f, details, errors);
            }
            // 2. THE K1 ROW: the head-to-toe figure on a Nerrus standard build with `--fit none` (no race gear data).
            if (On("nerrus") && nerrus is not null)
                foreach (var outfit in full)
                    for (var tier = 1; tier <= 4; tier++)
                        await CaptureLayered(set, new LayerFig($"nerrus.fitnone.{outfit}.t{tier}", "k1", nerrus, FullWear(outfit, tier), k1,
                                                                LineupViews(close: true), false, true), details, errors);
            // 3. THE FIT LINEUP (layers only): every outfit at step 3 on every people.
            if (!slice && On("lineup"))
                foreach (var race in peoples)
                    foreach (var (slot, outfit) in perSlot)
                        await CaptureLayered(set, new LayerFig($"lineup.{race}.{slot}.{outfit}", "lineup", race, new[] { new LayerWear(slot, outfit, 3) },
                                                                layers, LineupViews(close: false), false, false), details, errors);
            // 4. THE EXPLODED STRATA at T3, with each frame's sentence.
            if (On("exploded"))
            {
                var subjects = (slice ? new List<(string Id, IReadOnlyList<LayerWear> Wear)>()
                                      : perSlot.Select(x => ($"{x.Slot}.{x.Outfit}", (IReadOnlyList<LayerWear>)new[] { new LayerWear(x.Slot, x.Outfit, 3) })).ToList())
                               .Concat(full.Select(o => ($"full.{o}", FullWear(o, 3)))).ToList();
                foreach (var (id, wear) in subjects) await Exploded(set, id, wear, layers, details, errors);
            }
            // 5. THE MAIL READABILITY ROW (T1-T4, inter-layer AO on and off) and THE NOON / DUSK / NIGHT STRIP (T4).
            if (On("mail") || On("tod"))
                foreach (var outfit in full)
                    await MailAndStrip(set, outfit, FullWear, layers, details, On("mail"), On("tod"), errors);
            // 6. THE FIRST-PERSON ARM ROWS (stand-ins until I2): the head-to-toe figure at T1 and T4, and (layers) every
            // gauntlets and chest outfit at T1 and T4.
            if (On("fp"))
            {
                var subjects = full.SelectMany(o => new[] { 1, 4 }.Select(t => ($"fp.full.{o}.t{t}", FullWear(o, t)))).ToList();
                if (!slice)
                    subjects.AddRange(perSlot.Where(x => x.Slot is "gauntlets" or "chestplate")
                                             .SelectMany(x => new[] { 1, 4 }.Select(t => ($"fp.{x.Slot}.{x.Outfit}.t{t}", (IReadOnlyList<LayerWear>)new[] { new LayerWear(x.Slot, x.Outfit, t) }))));
                foreach (var (id, wear) in subjects) await ArmRows(set, id, wear, layers, details, errors);
            }
        }
        finally
        {
            _day?.SetFraction(NoonFraction);
            PeopleShaders.HoldEdgeSheen(null);
            _vp!.Size = new Vector2I(Px, Px);
            SetMaskMode(false, null);
        }
        meta["errors"] = new JsonArray(errors.Select(e => (JsonNode?)e).ToArray());
        File.WriteAllText(Path.Combine(dir, "stage.json"), meta.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return errors;
    }

    /// <summary>
    /// The exploded strata (spec 12.1 layers): the T3 figure built once, then drawn with its strata added one by one in
    /// stack order (each stratum word the look wears: soft; + mail; + rigid; + over; + trim; + worn), each frame the
    /// same meshes (so every asset stands exactly where the whole stack placed it) assembled over the pieces worn so far,
    /// at eye8 three-quarter and eye4 front, with the frame's piece list; the record carries the outfit sentences, so
    /// the sheet names the shared assets each frame adds.
    /// </summary>
    private async Task Exploded(string set, string id, IReadOnlyList<LayerWear> wear, GearLayersCatalog layers, GearDetailsConfig details,
                                List<string> errors)
    {
        var fid = $"exploded.{id}";
        var dir = Path.Combine(_shotDir, set, fid);
        Directory.CreateDirectory(dir);
        var rec = new JsonObject { ["set"] = set, ["group"] = "exploded", ["race"] = KitCatalog.Planoman };
        var recErrors = new JsonArray();
        rec["errors"] = recErrors;
        _rawFigures[$"{set}:{fid}"] = rec;
        LayeredBuild b;
        var f = new LayerFig(fid, "exploded", KitCatalog.Planoman, wear, layers, Array.Empty<View>(), false, false);
        try { b = LayeredBuildOf(LayeredLook(f), layers, details, withH: false); }
        catch (Exception e)
        {
            var msg = $"[layers] {fid}: not built: {e.GetType().Name}: {e.Message}";
            errors.Add(msg);
            Line(recErrors, msg);
            return;
        }
        rec["sentences"] = new JsonArray(SentencesOf(b.Look, layers, details).Select(s => (JsonNode?)s).ToArray());
        var body = await PosedBare(fid, b.Look, errors);
        if (body is null) return;
        var (asm, _) = LayeredTools(layers, details);
        var strata = layers.Config.Strata.Values.OrderBy(s => s.Ord).Select(s => s.Word)
                           .Where(w => b.Look.Pieces.Any(p => p.Stratum == w)).ToList();
        var frames = new JsonArray();
        var eye = VerticalFov(EyeFovH);
        var views = new[] { new View("eye8_tq", 45f, 0f, eye, 8f, true), Eye4("front", 0f) };
        try
        {
            var top = b.Lod0.Core.Rest.Bounds.End.Y - body.Body.Asset!.Rig.Crouch;
            for (var k = 0; k < strata.Count; k++)
            {
                var shown = strata.Take(k + 1).ToHashSet(StringComparer.Ordinal);
                var look = CopyLook(b.Look, b.Look.Pieces.Where(p => p.Source is null || shown.Contains(p.Stratum)).ToList());
                var arrays = asm.AssemblePeople(look, b.Base, b.Meshes, "0", out _);
                var frame = new LayeredBuild
                {
                    Look = look, Base = b.Base, Meshes = b.Meshes, Lod0 = arrays, Lod1 = b.Lod1, Lod2 = b.Lod2, LodH = null,
                    Ink = arrays.Regions.Count == 0 ? [] : InkRegions.Pack(arrays.Regions), Ms = 0, Notices = new List<string>(), Assets = b.Assets, Close = b.Close,
                    Wiring = b.Wiring,
                };
                Upload(frame, new List<string>());
                var name = $"{k + 1}_{strata[k]}";
                foreach (var v in views)
                {
                    ShowLayered(body, frame, 0);
                    Aim(LayerTarget(v, top), v);
                    await Shot(Path.Combine(dir, $"{name}_{v.Name}.png"));
                }
                frames.Add((JsonNode?)new JsonObject
                {
                    ["name"] = name, ["strata"] = new JsonArray(shown.OrderBy(s => layers.Config.Strata[s].Ord).Select(s => (JsonNode?)s).ToArray()),
                    ["pieces"] = new JsonArray(look.Pieces.Where(p => p.Source is not null).Select(p => (JsonNode?)p.PieceId).ToArray()),
                    ["views"] = new JsonArray(views.Select(v => (JsonNode?)v.Name).ToArray()),
                });
            }
        }
        finally
        {
            body.Root.Visible = false;
            body.Root.QueueFree();
            await Frames(2);
        }
        rec["frames"] = frames;
        GD.Print($"[layers] {set} {fid}: {frames.Count} frames ({string.Join(" + ", strata)})");
    }

    /// <summary>
    /// The mail readability row and the noon / dusk / night strip of one head-to-toe outfit (review 2c, RV4R2-65 and -69).
    /// At each tier 1-4 the figure is built four times on one pose and one camera: as drawn (A), with its mail stratum
    /// marked (B), its rigid stratum marked (C) and its soft stratum marked (D); FW3b's LayerContrast then reads mail
    /// against plate from A, B, C and mail against soft from A, B, D (a pixel is a layer's where only that layer's marked
    /// picture differs from A), in every MailViews camera, with the inter-layer AO on and then held OFF (every pair's baked
    /// byte replaced by open for one LOD0 assembly, then restored, so the AO's own share of the read is the difference),
    /// and each row is flagged below FW3b's dressed-figure numbers. At T4 the same A, B, C are drawn at noon, dusk and night
    /// at eye8 and game14 (the strip, three columns by two rows, and the mail row at each time), the edge sheen and the
    /// ground reflection as the game draws them.
    /// </summary>
    private async Task MailAndStrip(string set, string outfit, Func<string, int, IReadOnlyList<LayerWear>> fullWear, GearLayersCatalog layers,
                                    GearDetailsConfig details, bool mail, bool strip, List<string> errors)
    {
        var fid = $"mail.{outfit}";
        var dir = Path.Combine(_shotDir, set, fid);
        Directory.CreateDirectory(dir);
        var rec = new JsonObject
        {
            ["set"] = set, ["group"] = "mail", ["outfit"] = outfit, ["race"] = KitCatalog.Planoman,
            ["fw3b"] = new JsonObject { ["lumaGapMin"] = Fw3bMailGapLuma, ["dEMin"] = Fw3bMailDe, ["source"] = "FW3b's dressed figures (FW3-4): 28.9-35.8 luma, dE 16.8-18.4" },
        };
        var recErrors = new JsonArray();
        rec["errors"] = recErrors;
        _rawFigures[$"{set}:{fid}"] = rec;
        var rows = new JsonArray();
        var timeRows = new JsonArray();
        var eye = VerticalFov(EyeFovH);
        var marks = new (string Tag, string? Stratum)[] { ("a", null), ("mail", "mail"), ("plate", "rigid"), ("soft", "soft") };
        foreach (var tier in mail ? new[] { 1, 2, 3, 4 } : new[] { 4 })
        {
            if (!mail && !strip) break;
            var f = new LayerFig($"{fid}.t{tier}", "mail", KitCatalog.Planoman, fullWear(outfit, tier), layers, Array.Empty<View>(), false, false);
            var builds = new LayeredBuild[marks.Length];
            try
            {
                for (var k = 0; k < marks.Length; k++)
                    builds[k] = LayeredBuildOf(LayeredLook(f, marks[k].Stratum is { } s ? new Dictionary<string, string> { [s] = MarkedMaterial } : null),
                                               layers, details, withH: false);
            }
            catch (Exception e)
            {
                var msg = $"[layers] {f.Id}: not built: {e.GetType().Name}: {e.Message}";
                errors.Add(msg);
                Line(recErrors, msg);
                continue;
            }
            var body = await PosedBare(f.Id, builds[0].Look, errors);
            if (body is null) continue;
            try
            {
                foreach (var b in builds) Upload(b, new List<string>());
                var top = builds[0].Lod0.Core.Rest.Bounds.End.Y - body.Body.Asset!.Rig.Crouch;
                async Task<Image[]> Four((string Name, float Yaw, float Pitch, float Fov, float Dist, bool Eye) mv, string? save)
                {
                    var v = new View(mv.Name, mv.Yaw, mv.Pitch, mv.Fov > 0f ? mv.Fov : eye, mv.Dist, mv.Eye);
                    var imgs = new Image[builds.Length];
                    for (var k = 0; k < builds.Length; k++)
                    {
                        ShowLayered(body, builds[k], 0);
                        Aim(new Vector3(0f, mv.Eye ? EyeHeight : 0.62f * top, 0f), v);
                        await Frames(2);
                        imgs[k] = await Shot(k == 0 && save is not null ? Path.Combine(dir, save) : null);
                        imgs[k].Convert(Image.Format.Rgba8);
                    }
                    return imgs;
                }
                if (mail)
                {
                    _day?.SetFraction(NoonFraction);
                    foreach (var ao in new[] { true, false })
                    {
                        var held = new List<(PeopleMesh Mesh, ulong Key, byte[] Bytes)>();
                        if (!ao)
                        {
                            // AO held off: every cached pair byte array of every build's meshes replaced by open, LOD0
                            // re-assembled and re-uploaded; the arrays go back after the shots.
                            foreach (var b in builds)
                            {
                                foreach (var m in b.Meshes.Cast<PeopleMesh>().Append(b.Base))
                                    foreach (var (key, bytes) in m.InterAo.ToArray())
                                    {
                                        held.Add((m, key, bytes));
                                        var open = new byte[bytes.Length];
                                        Array.Fill(open, InterLayerAo.Open);
                                        m.InterAo[key] = open;
                                    }
                                var (asm, _) = LayeredTools(layers, details);
                                var off = asm.AssemblePeople(b.Look, b.Base, b.Meshes, "0", out _);
                                b.Uploaded![0] = PeopleAssets.ToDetailLookMesh(off);
                            }
                        }
                        foreach (var mv in MailViews)
                        {
                            var imgs = await Four(mv, $"t{tier}_{mv.Name}{(ao ? "" : "_aooff")}.png");
                            var plate = LayerContrast(imgs[0], imgs[1], imgs[2]);
                            var soft = LayerContrast(imgs[0], imgs[1], imgs[3]);
                            var gap = plate["lumaGap"]!.GetValue<double>();
                            var dE = plate["dE"]!.GetValue<double>();
                            var flag = plate["mailPx"]!.GetValue<int>() == 0 ? "NO MAIL VISIBLE"
                                     : Math.Abs(gap) < Fw3bMailGapLuma || dE < Fw3bMailDe ? "BELOW FW3b" : "ok";
                            rows.Add((JsonNode?)new JsonObject
                            {
                                ["tier"] = tier, ["view"] = mv.Name, ["ao"] = ao, ["plate"] = plate, ["soft"] = soft, ["flag"] = flag,
                            });
                            GD.Print($"[layers] mail {outfit} t{tier} {mv.Name} ao={(ao ? "on" : "off")}: mail {plate["mailPx"]} px luma {plate["mailLuma"]} vs plate {plate["platePx"]} px luma {plate["plateLuma"]} gap {gap} dE {dE}; vs soft dE {soft["dE"]} [{flag}]");
                        }
                        foreach (var (m, key, bytes) in held) m.InterAo[key] = bytes;
                        if (!ao)
                            foreach (var b in builds)
                            {
                                var (asm, _) = LayeredTools(layers, details);
                                b.Uploaded![0] = PeopleAssets.ToDetailLookMesh(asm.AssemblePeople(b.Look, b.Base, b.Meshes, "0", out _));
                            }
                    }
                }
                if (strip && tier == 4)
                {
                    var stripViews = MailViews.Where(v => v.Name is "eye8" or "game14").ToArray();
                    var img = Image.CreateEmpty(Px / 2 * StripTimes.Length, Px / 2 * stripViews.Length, false, Image.Format.Rgba8);
                    for (var ti = 0; ti < StripTimes.Length; ti++)
                    {
                        var (time, frac) = StripTimes[ti];
                        _day?.SetFraction(frac);
                        await Frames(3);
                        for (var vi = 0; vi < stripViews.Length; vi++)
                        {
                            var imgs = await Four(stripViews[vi], $"tod_{time}_{stripViews[vi].Name}.png");
                            Blit(img, imgs[0], ti, vi);
                            var plate = LayerContrast(imgs[0], imgs[1], imgs[2]);
                            timeRows.Add((JsonNode?)new JsonObject
                            {
                                ["time"] = time, ["fraction"] = frac, ["view"] = stripViews[vi].Name, ["plate"] = plate,
                                ["figureLuma"] = Math.Round(FigureLuma(imgs[0], imgs[1], imgs[2], imgs[3]), 2),
                            });
                        }
                    }
                    _day?.SetFraction(NoonFraction);
                    await Frames(3);
                    img.SavePng(Path.Combine(dir, "tod_strip.png"));
                    rec["strip"] = "tod_strip.png: columns noon, dusk, night; rows eye8 (front), game14; the T4 figure as drawn";
                }
            }
            finally
            {
                body.Root.Visible = false;
                body.Root.QueueFree();
                _day?.SetFraction(NoonFraction);
                await Frames(2);
            }
        }
        rec["rows"] = rows;
        rec["times"] = timeRows;
    }

    /// <summary>The mean luma (0-255) of the pixels any of the three marked twins moves (mail, plate and soft together): the
    /// armor's own pixels in <paramref name="a"/>, the strip's "does it glow at night" number, read beside the ground.</summary>
    private static double FigureLuma(Image a, Image mail, Image plate, Image soft)
    {
        double sum = 0;
        var n = 0;
        for (var y = 0; y < a.GetHeight(); y++)
            for (var x = 0; x < a.GetWidth(); x++)
            {
                var c = a.GetPixel(x, y);
                bool Diff(Image o) { var d = o.GetPixel(x, y); return Math.Max(Math.Abs(d.R - c.R), Math.Max(Math.Abs(d.G - c.G), Math.Abs(d.B - c.B))) > 0.06f; }
                if (!Diff(mail) && !Diff(plate) && !Diff(soft)) continue;
                sum += Luma(c);
                n++;
            }
        return n == 0 ? 0 : sum / n;
    }

    /// <summary>The arm chain joints of the right arm (the first-person forearm: D37's arm subset, the right hand holds).</summary>
    private static readonly string[] RightArm = { "arm.R.0", "arm.R.1", "arm.R.2", "hand.R" };

    /// <summary>
    /// The first-person arm rows (spec 12.1 layers; review 2b, RV4R2-55; CP1's picture 11), STAND-INS UNTIL I2 (the
    /// viewmodel and LOD-V's arm selection arrive at I1, and I2 re-renders these rows): the figure's right arm cut from
    /// (a) the LOD-H look (the triangles whose three vertices are weighted most to the right arm chain, D37's rule over
    /// the whole look, masked among all its pieces) and (b) a PROBE LOD-V build (F2c's .v maker at levels.vArmCellDiv:
    /// the base and the arm's own pieces, those whose first-person cell shows, meshed at V and assembled among
    /// themselves, then cut the same way), each with its vertex count and build ms, framed as first person would see
    /// its own forearm: 0.42 tiles from the forearm's middle toward the head, the eye lens (90 h) in first person's 16:9
    /// frame. The record says "stand-in until I2" on every row.
    /// </summary>
    private async Task ArmRows(string set, string id, IReadOnlyList<LayerWear> wear, GearLayersCatalog layers, GearDetailsConfig details,
                               List<string> errors)
    {
        var dir = Path.Combine(_shotDir, set, id);
        Directory.CreateDirectory(dir);
        var rec = new JsonObject
        {
            ["set"] = set, ["group"] = "fp", ["race"] = KitCatalog.Planoman, ["label"] = "stand-in until I2",
            ["wear"] = new JsonArray(wear.Select(w => (JsonNode?)new JsonObject { ["slot"] = w.Slot, ["outfit"] = w.Outfit, ["tier"] = w.Tier }).ToArray()),
        };
        var recErrors = new JsonArray();
        rec["errors"] = recErrors;
        _rawFigures[$"{set}:{id}"] = rec;
        var f = new LayerFig(id, "fp", KitCatalog.Planoman, wear, layers, Array.Empty<View>(), true, false);
        LayeredBuild b;
        try { b = LayeredBuildOf(LayeredLook(f), layers, details, withH: true); }
        catch (Exception e)
        {
            var msg = $"[layers] {id}: not built: {e.GetType().Name}: {e.Message}";
            errors.Add(msg);
            Line(recErrors, msg);
            return;
        }
        var body = await PosedBare(id, b.Look, errors);
        if (body is null) return;
        try
        {
            Upload(b, new List<string>());
            var arm = RightArm.Select(j => body.Body.Asset!.Rig.JointIds.ToList().IndexOf(j)).Where(j => j >= 0).ToHashSet();
            var rows = new JsonArray();
            // (a) the LOD-H look's arm subset.
            var hArrays = b.LodH ?? b.Lod0;
            var hMesh = ArmCut(hArrays, arm, out var hVerts);
            rows.Add((JsonNode?)new JsonObject { ["row"] = "lodh", ["verts"] = hVerts, ["lookVerts"] = hArrays.Core.Positions.Length, ["buildMs"] = Num(b.Ms), ["label"] = "LOD-H look, arm triangles (stand-in until I2)" });
            // (b) the probe LOD-V build of the arm's own pieces.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            PeopleArrays? v = null;
            try
            {
                var (asm, _) = LayeredTools(layers, details);
                var variant = LevelVariant.For(GearGrammar.DetailLevel.LodV, details.Levels);
                var armLook = CopyLook(b.Look, b.Look.Pieces.Where(p => b.Meshes.Any(m => ReferenceEquals(m.Piece, p) && m.FirstPerson)).ToList());
                var notices = new List<string>();
                var meshes = LayeredMeshesOf(armLook, layers, details, variant, notices, out _);
                var bm = asm.MeshBase(_kit, armLook.Race, armLook.Build, armLook.Head);
                asm.MeshLevel(bm, "v", _kit.BaseRecipe(armLook.Race, armLook.Build, armLook.Head, variant));
                // The arm's own pieces draw their conformal surface at LOD-V too (row W2; as the figure's build above).
                meshes = asm.Conformal(armLook, bm, meshes, _kit, layers, notices).ToList();
                v = asm.AssemblePeople(armLook, bm, meshes, "v", out _);
            }
            catch (Exception e)
            {
                Line(recErrors, $"[layers] {id}: the probe LOD-V build failed: {e.GetType().Name}: {e.Message}");
            }
            var vMs = sw.Elapsed.TotalMilliseconds;
            ArrayMesh? vMesh = null;
            var vVerts = 0;
            if (v is not null)
            {
                vMesh = ArmCut(v, arm, out vVerts);
                rows.Add((JsonNode?)new JsonObject { ["row"] = "lodv", ["verts"] = vVerts, ["lookVerts"] = v.Core.Positions.Length, ["buildMs"] = Num(vMs), ["cellDiv"] = details.Levels.VArmCellDiv, ["label"] = "probe LOD-V build of the arm's pieces (F2c's .v maker; stand-in until I2)" });
            }
            // The camera: first person's eye looking at its own forearm, 0.42 tiles out (fp42), in the 16:9 frame.
            var w = JointWorld(body);
            var ids = body.Body.Asset!.Rig.JointIds.ToList();
            var elbow = w[ids.IndexOf("arm.R.1")];
            var wrist = w[ids.IndexOf("arm.R.2")];
            var head = w[ids.IndexOf("head.0")];
            var mid = (elbow + wrist) * 0.5f;
            var toward = (head - mid).Normalized();
            _vp!.Size = new Vector2I(ItemPxW, Px);
            _cam.Fov = VerticalFov(EyeFovH);
            _cam.Position = mid + toward * 0.42f;
            _cam.LookAt(mid, Vector3.Up);
            var mi = body.Body.MeshInstance!;
            foreach (var (name, mesh, material) in new (string, ArrayMesh?, ShaderMaterial?)[] { ("lodh", hMesh, b.Material), ("lodv", vMesh, null) })
            {
                if (mesh is null) continue;
                mi.Mesh = mesh;
                mi.SetSurfaceOverrideMaterial(0, PeopleShaders.DetailAvailable ? material ?? b.Material : null);
                await Shot(Path.Combine(dir, $"fp42_{name}.png"));
            }
            _vp.Size = new Vector2I(Px, Px);
            rec["rows"] = rows;
            GD.Print($"[layers] {set} {id}: fp42 stand-ins: LOD-H arm {hVerts} verts (build {b.Ms:0} ms); probe LOD-V arm {vVerts} verts (build {vMs:0} ms)");
        }
        finally
        {
            _vp!.Size = new Vector2I(Px, Px);
            body.Root.Visible = false;
            body.Root.QueueFree();
            await Frames(2);
        }
    }

    /// <summary>The triangles of <paramref name="a"/> whose three vertices are each weighted most to a joint of
    /// <paramref name="joints"/> (D37's subset rule, RegionMesh's), uploaded with the people channels when it carries
    /// them; <paramref name="verts"/> counts the vertices those triangles use.</summary>
    private static ArrayMesh ArmCut(PeopleArrays a, IReadOnlySet<int> joints, out int verts)
    {
        var core = a.Core;
        var n = core.Positions.Length;
        var k = n == 0 ? 4 : core.Bones.Length / n;
        var inArm = new bool[n];
        for (var v = 0; v < n; v++)
        {
            var best = -1;
            var w = -1f;
            for (var i = 0; i < k; i++)
                if (core.Weights[v * k + i] > w) { w = core.Weights[v * k + i]; best = core.Bones[v * k + i]; }
            inArm[v] = joints.Contains(best);
        }
        int[] Keep(int[] tris)
        {
            var kept = new List<int>();
            for (var t = 0; t + 2 < tris.Length; t += 3)
                if (inArm[tris[t]] && inArm[tris[t + 1]] && inArm[tris[t + 2]]) kept.AddRange(new[] { tris[t], tris[t + 1], tris[t + 2] });
            return kept.ToArray();
        }
        var solid = Keep(core.IndicesCcw);
        verts = solid.Distinct().Count();
        // The cut keeps every vertex (unreferenced ones draw nothing), so the people channels stay aligned with Core.
        var cut = new PeopleArrays
        {
            Core = new BodyArrays
            {
                Positions = core.Positions, Normals = core.Normals, Colors = core.Colors, Custom0 = core.Custom0, Custom1 = core.Custom1,
                Bones = core.Bones, Weights = core.Weights, IndicesCcw = solid, FlameIndicesCcw = Keep(core.FlameIndicesCcw),
                Version = core.Version, Stats = core.Stats, Rest = core.Rest,
            },
            Custom2 = a.Custom2, Custom3 = a.Custom3, Uv = a.Uv, Uv2 = a.Uv2,
            Tangent = a.Tangent, Regions = a.Regions, Level = a.Level,
        };
        try { return PeopleAssets.ToDetailLookMesh(cut); }
        catch (Exception) { return PeopleAssets.ToLookMesh(cut.Core); }
    }

    // =================================================================================================================
    // MOD-1 (PLAN_DELTA rev 3 row MOD-1): the shipped catalogue -- the WORN half (armour and accessories; the
    // weapons partial's CatalogHeldStage is the held half: weapons, the shield, tools). Every figure below wears a
    // REAL shipped item (GearLook.For), never a demo family/step/variant the way FamiliesSet/MaterialsSet do, and is
    // driven by the SAME generic races engine those two sets already use (CaptureRaceFigure, through Figures and
    // the "catalog" view set PeopleLab.Weapons.cs's CatalogViews builds) -- no new capture code, posing, masking or
    // metrics_raw.json writing is written here. "Zero per-item rows" (the done-when): every figure is built from
    // CatalogueItems() (PeopleLab.Weapons.cs; the game's own equipment files, read generically), never a literal
    // item id (ProvenanceTests.NoPerItemRowsInTheCatalogueCode holds this file to it, with PeopleLab.Weapons.cs and
    // tools/people_sheet_items.py).
    // =================================================================================================================

    private const string CatalogWorn = "catalog-worn";

    // CT-4 (PLAN_DELTA rev 3 row CT-4; audit Stage 0, review6/stage0/CENSUS.md): THE PATH SWITCH. Until CT-4 every worn
    // catalogue figure composed on the legacy path (the figure's GearPath default, PeopleLab.cs's RaceFig), so the
    // catalogue showed the revision-3 kit and nothing in a record said so. Now the set draws either path or both from
    // one command and every record names the path that drew it:
    //   `catalog-worn`                 the legacy path only (the default, exactly the figures MOD-1 drew);
    //   `catalog-worn:layered`         the layered path only;
    //   `catalog-worn:legacy,layered`  both, each item on each people twice (the audit's baseline column beside the
    //                                  new system), legacy first, whatever order the filter names them in.
    // WHY TWO DRAWING ROUTES. The legacy figure is drawn by PersonBody through PeopleLibrary (the races engine), the way
    // the game draws a person today. PeopleLibrary meshes the revision-3 kit only until the armor cut-over (AR8;
    // PeopleLibrary.cs builds the game's one context with GearPathMode.Legacy), so a layered piece reaching it would be
    // drawn as the marked placeholder, not as the layered asset. The layered figure is therefore drawn by the chain the
    // `layers` set already uses (CaptureLayered: LayeredBuildOf, the one layered meshing chain, on the posed bare body
    // of the same race, build and head), fed the SHIPPED item's look: GearLook.For on the layered path, finished by
    // ComposeLook with the figure's GearPath set to Layered, exactly as `layers` sets it (LayeredLook). Same views,
    // same plain backdrop, same noon, same aim: only the path differs between the twins.
    // WHAT A RECORD SAYS (both paths, the same keys): `gearPath` (the GearPathMode the item was composed on),
    // `layered` and `structureKey` (GearLookResult.Layered and .StructureKey: true and the outfit's key only when a
    // layered outfit really composed), `material` (the item's own, GearLookResult.Material), `drawnBy` (which of the two
    // routes above drew the pictures), and the figure's folder id ends with the path word, so a picture moved out of
    // its record still says what drew it.
    // A FAILURE ON THE NEW PATH IS A RECORD, NEVER A FIX HERE (the row: "no gear code changes"). An item whose layered
    // look cannot compose or mesh is recorded as not built with its exception (CaptureLayered's own rule) and the run
    // goes on to the next cell; one whose layered request fell back to the revision-3 family (Layered false) is not
    // built either, its notices the reason, because drawing it through the layered chain would label a revision-3 look
    // "layered" (LayeredWorn's rule for the `layers` set, the same one).

    /// <summary>The filter word of each path, and the order a run draws them in (legacy first: the baseline).</summary>
    private static readonly (string Word, GearPathMode Path)[] CatalogWornPaths =
    {
        ("legacy", GearPathMode.Legacy), ("layered", GearPathMode.Layered),
    };

    /// <summary>What drew a worn catalogue figure of each path (the record's <c>drawnBy</c>; see CT-4's header).</summary>
    private const string CatalogDrawnLegacy = "PersonBody via PeopleLibrary (the revision-3 kit, the game's people path today)";
    private const string CatalogDrawnLayered = "LayeredMeshing via LayeredBuildOf on the posed bare body (the layers set's chain)";

    /// <summary>`catalog-worn:&lt;paths&gt;`: comma-separated path words (legacy, layered), each at most once, checked
    /// before anything loads. No filter is the legacy path alone.</summary>
    private static string? CatalogWornFilter(string? filter)
    {
        if (filter is null) return null;
        var words = filter.Split(',');
        var known = string.Join("|", CatalogWornPaths.Select(p => p.Word));
        foreach (var w in words)
            if (!CatalogWornPaths.Any(p => p.Word == w)) return $"'{w}' is not a gear path ({known}, comma-separated)";
        if (words.Distinct(StringComparer.Ordinal).Count() != words.Length) return $"a gear path is named twice in '{filter}'";
        return null;
    }

    /// <summary>The paths this run draws for the worn catalogue: the filter's, in <see cref="CatalogWornPaths"/>' order,
    /// or the legacy path alone with no filter (the default the catalogue always had).</summary>
    private IReadOnlyList<(string Word, GearPathMode Path)> CatalogWornPathsWanted()
    {
        var words = _set?.Name == CatalogWorn && _setFilter is { } filter ? filter.Split(',') : new[] { "legacy" };
        return CatalogWornPaths.Where(p => words.Contains(p.Word)).ToList();
    }

    /// <summary>One worn catalogue cell: the item on one people on one path, its GearLook result on that path, its
    /// record keys (item columns, route, path labels) and its folder id (<c>catalog.&lt;item&gt;.&lt;race&gt;.&lt;path&gt;</c>).
    /// <para>CT-6: <c>Frame</c> is the frame row the cell reads (null for the HEAD slot's first-person rig, and for a
    /// visual slot with no row, which <c>FrameError</c> names and the framing gate refuses), <c>FrameSlot</c> the
    /// visual slot that chose it.</para></summary>
    private sealed record CatalogWornCell(EquipmentItem Item, string Race, GearPathMode Path, string Word, GearLookResult Result,
                                          JsonObject Record, string Id, string ViewSet, CatalogFrame? Frame = null,
                                          string FrameSlot = "", string? FrameError = null);

    /// <summary>
    /// MOD-1's worn catalogue cells on one path: every shipped armour and accessory item (IsWornSlot, PeopleLab.Weapons.cs)
    /// on all five peoples (Planoman plus every loaded race) -- the catalogue's 9 of the 38 shipped items that are worn;
    /// the held 29 are CatalogHeldStage's. Each cell wears the item as itself (GearLook.For, never a WornFamily demo) over
    /// the race's bare pieces and states, the same as every other races-set figure (ComposeLook's generic path), so a
    /// race's replacements and hide rules apply exactly as they would in play. GearLook.For's own Notices (a route that
    /// misses, a no-recipe tier default, a layered request that fell back) are computed once, here, on a context carrying
    /// the cell's path (CT-4), and carried in the record, not dropped: a silent miss would be the one new path that never
    /// says so. The route and the game-path column stay read on the lab's own context, the one the game composes with.
    /// </summary>
    private List<CatalogWornCell> CatalogWornCells(GearPathMode path, string word)
    {
        var ctx = _ctx!;
        var pathCtx = ctx.WithPaths(path, HeldPathMode.Legacy, ctx.Details, ctx.Layers);
        var kit = ctx.Kit;
        var races = kit.Races.Keys.Prepend(KitCatalog.Planoman).Distinct(StringComparer.Ordinal).OrderBy(r => r, StringComparer.Ordinal).ToArray();
        var list = new List<CatalogWornCell>();
        foreach (var item in CatalogueItems().Where(i => IsWornSlot(i.Slot)))
            foreach (var race in races)
            {
                var result = GearLook.For(item, item.Slot, pathCtx, race);
                var routeNotices = new List<string>();
                var route = GearLook.Route(item, item.Slot, ctx, routeNotices);
                var record = new JsonObject
                {
                    ["itemId"] = item.ItemId, ["type"] = item.ItemType, ["subtype"] = item.Subtype, ["slot"] = item.Slot,
                    ["tier"] = Num(item.Tier), ["race"] = race, ["family"] = result.Family,
                    ["tags"] = new JsonArray(item.Tags.Select(t => (JsonNode?)t).ToArray()),
                    ["notices"] = new JsonArray(result.Notices.Select(n => (JsonNode?)n).ToArray()),
                    ["route"] = $"{route.Kind} {route.Family}{(route.PoseClass.Length > 0 ? " pose " + route.PoseClass : "")} | {string.Join("; ", route.Chose)}",
                    // MOD-1's game-path column (see PeopleLab.Weapons.cs's CatalogHeldStage and ProvenanceGolden.cs's
                    // file header for why this one route, read on _ctx itself, IS the game's path today).
                    ["gamePath"] = route.IsMiss ? "MISS" : "reaches",
                    // CT-4: which path composed the item and what drew it (see CT-4's header).
                    ["gearPath"] = path.ToString(), ["layered"] = result.Layered, ["structureKey"] = result.StructureKey,
                    ["material"] = result.Material,
                    ["drawnBy"] = path == GearPathMode.Layered ? CatalogDrawnLayered : CatalogDrawnLegacy,
                };
                // CT-6: the cell's frame, from the item's own body region (CatalogFrameOf: its visual slot, never its
                // id), recorded so a picture says which rig drew it; every worn catalog figure draws its colour pass
                // against the plain backdrop (PlainBackdrop, CR6), never the live gameplay sky/ground.
                var (frameSlot, frame, frameError) = CatalogFrameOf(item, result);
                var viewSet = frame?.ViewSet ?? CatalogViewSet;
                record["frameSlot"] = frameSlot;
                record["frameViewSet"] = viewSet;
                record["frameEyeShare"] = frame is null ? null : Num(frame.EyeShare);
                record["frameSlots"] = new JsonArray(result.Pieces.Select(p => p.Slot).Distinct(StringComparer.Ordinal).Select(s => (JsonNode?)s).ToArray());
                list.Add(new CatalogWornCell(item, race, path, word, result, record, $"catalog.{item.ItemId}.{race}.{word}", viewSet,
                                             frame, frameSlot, frameError));
            }
        return list;
    }

    /// <summary>
    /// CT-6: the frame a worn cell reads, from its item's own body region (PeopleLab.Weapons.cs's frame rule): the
    /// VISUAL slot of the item's equip slot (KitCatalog.DefaultSlot, the kit's own table: FEET, LEGS, FOREARMS, TORSO,
    /// HEAD), or for a slot with no such row (the accessory slot) the slot its look's piece is authored on (the
    /// subtype's kit piece or layered jewellery family: NECK, WRIST, FINGER; the first piece's when a future item
    /// composes several, every one listed in the record's frameSlots). HEAD reads the first-person "catalog" rig
    /// (null frame, no error); a slot with no frame row is null with the reason, which the framing gate refuses by name
    /// rather than framing the item by a guess.
    /// </summary>
    private static (string Slot, CatalogFrame? Frame, string? Error) CatalogFrameOf(EquipmentItem item, GearLookResult result)
    {
        var slot = KitCatalog.DefaultSlot.TryGetValue(item.Slot, out var armourSlot) ? armourSlot
                 : result.Pieces.Select(p => p.Slot).FirstOrDefault(s => s.Length > 0) ?? "";
        if (slot == CatalogEyeSlot) return (slot, null, null);
        var frame = CatalogFrames.FirstOrDefault(f => f.VisualSlot == slot);
        return frame is not null ? (slot, frame, null)
             : (slot, null, $"visual slot '{slot}' (equip slot '{item.Slot}') has no catalogue frame row (PeopleLab.Weapons.cs CatalogFrames)");
    }

    /// <summary>The worn catalogue's figure for a cell (either path): the race's preview figure wearing the cell's
    /// pieces, on the cell's GearPath (so ComposeLook finishes it on that path's context, as `layers` does for its own).</summary>
    private RaceFig CatalogWornFig(CatalogWornCell c)
        => Fig(c.Id, "worn", c.Race, views: c.ViewSet)
           with
           {
               Set = CatalogWorn, GearPath = c.Path, Worn = _ => new WornGear(c.Result.Pieces, c.Result.ArmSplayDeg),
               Record = c.Record, PlainBackdrop = true,
           };

    // CT-6: THE ITEM'S OWN MASK. A worn figure is one skinned mesh (body and item together), and its mask passes cover
    // the whole figure, so neither says where the ITEM is in the frame. Each drawn cell therefore gets a MARKED TWIN: the
    // same look with the cell's own pieces (the ones with an equip slot; the race's pieces have none, BareOf's rule) in
    // the marked material (the mail readability row's FW3b twin, MarkedMaterial), drawn by the same route, pose, views,
    // noon and plain backdrop. A material moves no triangle and no placement, so the pixels that differ between the
    // cell's colour shot and its twin's are exactly the item's VISIBLE pixels (FigureLuma's rule: a channel more than
    // 0.06 apart): the item's own mask, written as imask_<view>.png beside the cell's pictures. The twins live under
    // their own set folder (catalog-worn-mark), never in catalog-worn, so the sheets read the cells alone.

    /// <summary>The marked twins' set (folder and record "set") and their id suffix (a twin's record key must differ
    /// from its cell's, both being metrics_raw.json figures).</summary>
    private const string CatalogWornMark = "catalog-worn-mark";
    private const string CatalogMarkSuffix = ".mark";

    /// <summary>The cell's look with its own pieces in the marked material (the twin's look, either path).</summary>
    private LookRecipe CatalogMarkedLook(CatalogWornCell c)
    {
        var look = ComposeLook(CatalogWornFig(c));
        return CopyLook(look, look.Pieces.Select(p => p.EquipSlot.Length > 0 ? p with { Material = MarkedMaterial } : p).ToList());
    }

    /// <summary>The twin's record: which cell it marks, on which path, in which material (nothing a sheet groups by).</summary>
    private static JsonObject CatalogMarkRecord(CatalogWornCell c)
        => new() { ["markOf"] = c.Id, ["gearPath"] = c.Path.ToString(), ["markedMaterial"] = MarkedMaterial, ["frameViewSet"] = c.ViewSet };

    /// <summary>The legacy twin of a cell: its figure with the marked look, under the twins' set.</summary>
    private RaceFig CatalogWornMarkFig(CatalogWornCell c)
        => CatalogWornFig(c) with
           {
               Id = c.Id + CatalogMarkSuffix, Set = CatalogWornMark, Look = _ => CatalogMarkedLook(c), Record = CatalogMarkRecord(c),
           };

    /// <summary>The legacy half of the worn catalogue (drawn by the races engine, PersonBody): every cell on the legacy
    /// path when the run draws it (no filter, or a filter naming `legacy`), each followed by its marked twin (CT-6);
    /// none otherwise.</summary>
    private List<RaceFig> CatalogWornFigures()
        => CatalogWornPathsWanted().Where(p => p.Path == GearPathMode.Legacy)
                                   .SelectMany(p => CatalogWornCells(p.Path, p.Word))
                                   .SelectMany(c => new[] { CatalogWornFig(c), CatalogWornMarkFig(c) }).ToList();

    /// <summary>
    /// The layered half of the worn catalogue (CT-4), a stage run after the legacy figures: every cell on the layered
    /// path, drawn by CaptureLayered (the `layers` set's chain) on the same catalogue views (the cell's frame set, read
    /// from the registry at the figure's own height exactly as the races engine reads it for the legacy twin), the same
    /// plain backdrop and the same noon, its record under the figure's folder id beside its legacy twin's, then its
    /// marked twin (CT-6). Each cell is captured on its own, so a cell that is not built (its exception in its record,
    /// CaptureLayered's rule; or a request that fell back to the revision-3 family) never stops the next. Then, for
    /// every path the run drew, THE FRAMING GATE (CT-6, <see cref="CatalogFramingGate"/>). Returns every error, which
    /// fails the run's exit code as the `layers` set's not-built figures do.
    /// </summary>
    private async Task<IReadOnlyList<string>> CatalogWornLayeredStage()
    {
        var errors = new List<string>();
        var gated = CatalogWornPathsWanted().Where(p => p.Path == GearPathMode.Legacy).SelectMany(p => CatalogWornCells(p.Path, p.Word)).ToList();
        var wanted = CatalogWornPathsWanted().Where(p => p.Path == GearPathMode.Layered).ToList();
        var layers = _ctx?.Layers as GearLayersCatalog;
        var details = _ctx?.Details;
        if (wanted.Count > 0 && (layers is null || details is null))
            errors.Add($"[peoplelab] {CatalogWorn}: the layered path needs the layered config and the detail library (layers {(layers is null ? "absent" : "loaded")}, details {(details is null ? "absent" : "loaded")})");
        else if (wanted.Count > 0)
        {
            var cells = wanted.SelectMany(p => CatalogWornCells(p.Path, p.Word)).ToList();
            GD.Print($"[peoplelab] {CatalogWorn}: {cells.Count} layered cell(s) -> {Path.Combine(_shotDir, CatalogWorn)}");
            var built = 0;
            foreach (var c in cells)
            {
                if (!c.Result.Layered)
                {
                    // Not drawn: the layered chain would draw a revision-3 look and the record would call it layered.
                    var rec = new JsonObject { ["set"] = CatalogWorn, ["group"] = "worn" };
                    foreach (var (key, value) in c.Record) rec[key] = value?.DeepClone();
                    var msg = $"[layers] {c.Id}: not built: the item did not compose on the layered path: {string.Join("; ", c.Result.Notices)}";
                    rec["errors"] = new JsonArray((JsonNode?)msg);
                    _rawFigures[c.Id] = rec;
                    errors.Add(msg);
                    continue;
                }
                var fig = new LayerFig(c.Id, "worn", c.Race, new[] { new LayerWear(c.Item.Slot, c.Result.Family, c.Result.Step) }, layers!,
                                       CatalogViews(c.Frame), LevelH: false, FitsOff: false);
                // CT-6: the cell's views at its own height, from the same registry row the legacy twin reads (RaceViews:
                // the view set the cell chose, at the tallest point the build draws, as CaptureRaceFigure passes it).
                IReadOnlyList<View> ViewsAt(float top) => RaceViews(c.ViewSet, top, 2.6f * top);
                var before = errors.Count;
                try
                {
                    var b = await CaptureLayered(CatalogWorn, fig, details!, errors, compose: () => ComposeLook(CatalogWornFig(c)),
                                                 record: c.Record, recordKey: c.Id, plainBackdrop: true, viewsAt: ViewsAt);
                    if (b is not null && errors.Count == before)
                    {
                        built++;
                        gated.Add(c);
                        // The marked twin (colour only: the item's mask is the twin's difference, not a mask pass).
                        var markId = c.Id + CatalogMarkSuffix;
                        await CaptureLayered(CatalogWornMark, fig with { Id = markId }, details!, errors, masks: false,
                                             compose: () => CatalogMarkedLook(c), record: CatalogMarkRecord(c),
                                             recordKey: markId, plainBackdrop: true, viewsAt: ViewsAt, finishFrom: b);
                    }
                }
                catch (Exception e)
                {
                    var msg = $"[layers] {c.Id}: capture failed: {e.GetType().Name}: {e.Message}";
                    errors.Add(msg);
                    if (_rawFigures[c.Id] is JsonObject r && r["errors"] is JsonArray errs) Line(errs, msg);
                }
                WriteRaw();
            }
            GD.Print($"[peoplelab] {CatalogWorn}: layered {built} of {cells.Count} cell(s) built and drawn clean, {errors.Count} error(s)");
        }
        errors.AddRange(CatalogFramingGate(gated));
        WriteRaw();
        return errors;
    }

    // =================================================================================================================
    // CT-6: THE FRAMING GATE (the done-when's text gate; request MG-S2.CT-4-1's "the item mask's bounding box touches no
    // frame edge at near and near_tq", the check CT-3 applies to a held item's own mask, EdgesTouched). For every cell
    // the run drew, on either path: in each gate view the item's own mask (the marked twin's difference, above) must
    // cover some pixel (an item the view cannot see would pass any edge check silently) and touch no frame edge; in the
    // close view of a jewellery slot it must also cover at least CatalogCloseMinPx pixels, so a ring, an amulet or a
    // bracelet can be judged there. Every number is printed per cell ([frame] lines) and written into the cell's record
    // (`framing`), and every miss is an error that fails the run. Thresholds fixed before the first measurement (CT-6's
    // PROGRESS.md): no edge, more than 0 px, close at least 120 px.
    // =================================================================================================================

    /// <summary>The views the framing gate reads (the read ladder's near rungs and the jewellery close view).</summary>
    private static readonly string[] CatalogGateViews = { "near", "near_tq", CatalogCloseView };

    /// <summary>The fewest item pixels a jewellery cell's close view may show (an 11 x 11 px patch at the 1080 px frame:
    /// about a third of a ring's full disc at the close distance, the least a reviewer can judge a band and a stone on).</summary>
    private const int CatalogCloseMinPx = 120;

    /// <summary>A pixel is the item's when its colour and its marked twin's differ by more than this in any channel
    /// (FigureLuma's 0.06, in bytes).</summary>
    private const int CatalogMarkDiffByte = 15;

    private List<string> CatalogFramingGate(IReadOnlyList<CatalogWornCell> cells)
    {
        var errors = new List<string>();
        var views = 0;
        var failed = 0;
        foreach (var c in cells)
        {
            var dir = Path.Combine(_shotDir, CatalogWorn, c.Id);
            var markDir = Path.Combine(_shotDir, CatalogWornMark, c.Id + CatalogMarkSuffix);
            var framing = new JsonObject { ["frameSlot"] = c.FrameSlot, ["viewSet"] = c.ViewSet };
            var cellErrors = new List<string>();
            if (c.FrameError is { } fe) cellErrors.Add(fe);
            var line = new List<string>();
            foreach (var v in CatalogGateViews)
            {
                var shot = Path.Combine(dir, v + ".png");
                var mark = Path.Combine(markDir, v + ".png");
                if (v == CatalogCloseView && c.Frame is not { Close: true }) continue;
                views++;
                if (!File.Exists(shot) || !File.Exists(mark))
                {
                    cellErrors.Add($"{v}: {(File.Exists(shot) ? "its marked twin" : "the cell")} drew no {v}.png; the item's mask cannot be read");
                    continue;
                }
                var (px, box, edges) = ItemMask(shot, mark, Path.Combine(dir, "imask_" + v + ".png"));
                framing[v] = new JsonObject
                {
                    ["itemPx"] = px, ["bbox"] = box is { } bb ? new JsonArray(bb.X0, bb.Y0, bb.X1, bb.Y1) : null,
                    ["edges"] = new JsonArray(edges.Select(e => (JsonNode?)e).ToArray()), ["mask"] = "imask_" + v,
                };
                line.Add($"{v} px={px} edges={(edges.Count == 0 ? "-" : string.Join("+", edges))}");
                if (px == 0) cellErrors.Add($"{v}: the item covers no pixel; it cannot be judged in this view");
                if (edges.Count > 0) cellErrors.Add($"{v}: the item's own mask touches the {string.Join(", ", edges)} edge(s); part of it is cut by the frame");
                if (v == CatalogCloseView && px < CatalogCloseMinPx) cellErrors.Add($"{v}: the item covers {px} px, under the close view's {CatalogCloseMinPx}");
            }
            framing["pass"] = cellErrors.Count == 0;
            framing["errors"] = new JsonArray(cellErrors.Select(e => (JsonNode?)e).ToArray());
            if (_rawFigures[c.Id] is JsonObject rec) rec["framing"] = framing;
            GD.Print($"[frame] {c.Id} {c.FrameSlot} {c.ViewSet}: {string.Join("; ", line)} {(cellErrors.Count == 0 ? "PASS" : "FAIL")}");
            if (cellErrors.Count == 0) continue;
            failed++;
            errors.AddRange(cellErrors.Select(e => $"[frame] {c.Id}: {e}"));
        }
        GD.Print($"[frame] {CatalogWorn} framing gate: {cells.Count} cell(s), {views} view(s), {cells.Count - failed} pass, {failed} fail (close min {CatalogCloseMinPx} px)");
        return errors;
    }

    /// <summary>
    /// The item's own mask of one view: the pixels whose colour differs from the marked twin's (CatalogMarkDiffByte),
    /// written as a white-on-black PNG to <paramref name="maskPath"/>, with their count, their bounding box (inclusive
    /// pixel corners; null when empty) and the frame edges it touches (EdgesTouched, CT-3's own check).
    /// </summary>
    private static (int Px, (int X0, int Y0, int X1, int Y1)? Box, List<string> Edges) ItemMask(string shotPath, string markPath, string maskPath)
    {
        var a = Image.LoadFromFile(shotPath);
        var m = Image.LoadFromFile(markPath);
        if (a.GetWidth() != m.GetWidth() || a.GetHeight() != m.GetHeight())
            throw new InvalidOperationException($"{shotPath} and its marked twin differ in size ({a.GetWidth()}x{a.GetHeight()} vs {m.GetWidth()}x{m.GetHeight()})");
        a.Convert(Image.Format.Rgb8);
        m.Convert(Image.Format.Rgb8);
        var da = a.GetData();
        var dm = m.GetData();
        var w = a.GetWidth();
        var h = a.GetHeight();
        var mask = new byte[w * h];
        var px = 0;
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (var i = 0; i < w * h; i++)
        {
            var d = Math.Max(Math.Abs(da[3 * i] - dm[3 * i]), Math.Max(Math.Abs(da[3 * i + 1] - dm[3 * i + 1]), Math.Abs(da[3 * i + 2] - dm[3 * i + 2])));
            if (d <= CatalogMarkDiffByte) continue;
            mask[i] = 255;
            px++;
            var x = i % w;
            var y = i / w;
            x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
        }
        var img = Image.CreateFromData(w, h, false, Image.Format.L8, mask);
        img.SavePng(maskPath);
        return (px, px == 0 ? null : (x0, y0, x1, y1), EdgesTouched(img));
    }
}
