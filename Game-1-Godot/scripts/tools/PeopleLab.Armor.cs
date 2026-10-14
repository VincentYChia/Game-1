using System.Text.Json.Nodes;
using Game1.Core.Looks;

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
}
