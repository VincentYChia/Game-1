using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// PeopleLab's held sets (people spec 12.1; created empty by F1b, spec 14.1.2.5). The weapons track owns this file:
// `slice-held` (WE2h, here) and the full `weapons` set (WE7) register through RegisterWeaponsSets. PeopleLab.cs lists
// `weapons` as pending until WE7; a name the armor partial already registered is refused before anything is drawn.
//
// THE SLICE-HELD SET (spec 12.1's row; CP1's held pictures, 14.1.8.2 #9). The held grammar's first pictures, so they are
// built to be READ ONE BY ONE (D160): every picture is a composed item with its sentence (D150) beside it.
//   * The tier strips: a class (sword_1h by default) x each of its forms x T1-T4 x styles 0 and 3, each item ALONE and
//     BROADSIDE (its flat to the camera, its length along the screen) at five rungs of the read ladder (D89): `near` (1.6
//     tiles, the design rung where the fancy knife's elaboration, sharpness and polish are judged), `eye8`, `fp42` (first
//     person's rest frame, the item's V level), and the two play-distance rows `game14` and `eye14` (LOD0), each in colour
//     at noon and as a coverage mask. Every item of a class is placed with its GRIP on one point, so two tiers' masks are
//     registered by the hand that holds them and the T1/T4 overlay, the bracket's XOR and the signature's IoU need no
//     alignment guess. CT-8: `near_tq` (the catalogue's three-quarter twist) joins the rungs, and an item whose span runs
//     ACROSS its grip (a bow's limbs, a shield's board: BroadsideFaceOf, read from its own geometry) shows its FACE, its
//     thinnest axis to the lens, instead of the blade's flat, so its pictures and area numbers measure its face, never
//     its thickness.
//   * Both T4 signature candidates (O37): the class row's candidates in turn, each drawn as the winner (the row's own
//     candidate list rotated; no candidate is authored here), so the owner compares the shapes the data declares.
//   * The sign words `crescent` and `jagged` at T1-T4 (the stamp's tier ladder: a punched line, a ring, the relief
//     frame, the bright cut).
//   * The time-of-day strip (review-2 note N25): the T4 item at noon, dusk and night at eye8 and game14, with the
//     ground and sheen lights it was drawn under, so D195's "never glows at night" and rule 2's dusk rims are looked at.
//   * WE2b's four representatives (axe, spear, bow, buckler) at T1 and T4, when their class rows exist (each absent row
//     is said in the record: SC-WE2 captures them on the merged output).
//   * Held FIGURES through F2e's figure hook (review 2, RV4R2-13): a Planoman preview look composed with a held item by
//     ComposeHeld below (the game's own WeaponModelLook path on HeldPath = Composed), captured at fp42 by the figure
//     machinery's item view from the look's OWN held entry, so the hook path itself is pictured. The body draws its held
//     item from WE5 (PersonBody.Held.cs); until then the figure's body views would show an empty hand, so the view set
//     frames the item alone.
// `slice-held:<class>` draws the strips, the candidates and the signs of any class (the chassis tasks' examination
// sheet, WE3a-WE3e): a new class is a row of weapon-parts-*.json and is drawn here with no edit.
//
// THE MESH (HeldBuilder, WE2a). The set draws HeldBuilder's LOD0 and V through the game's own uploads (ToHeldDetailMesh,
// the item's detail material with its INK table, sign and cartouche). In a tree where HeldBuilder is still WE0's stub
// (its NotImplementedException names WE2a), the set draws a LABELLED STAND-IN, said on every record and on the sheet:
// the composed parts parsed by the loaded BodyConfig and meshed by BodyMesher at LOD0 on the held cells (spec 5.14.1
// steps 1-2, no modules, no channels), uploaded through the legacy held path (PeopleAssets.ToStaticMesh, PeopleHeld).
// That is the "fixture key" the row's done-when captures on: the composition is the real one, only the meshing of its
// modules waits for WE2a. A stand-in is never silent and never reaches the game; once the builder lands the same code
// draws it and the stand-in is never reached (any other builder exception is an error, never a fallback).
public partial class PeopleLab
{
    private const string SliceHeld = "slice-held";
    private const string SliceOwner = "PeopleLab.Weapons.cs (WE2h)";
    private const string HeldFigViews = "heldFp42";

    // The default class (spec 12.1: "sword_1h at T1-T4") and its material (CP1 picture 9: "sword_1h in steel, T1-T4").
    private const string SliceDefaultClass = "sword_1h";
    private const string SliceSteel = "steel";

    // The two style indices the row names (D140: a style is detail, never structure, so 0 and 3 must read as the same
    // item made by a different hand).
    private static readonly int[] SliceStyles = { 0, 3 };

    // The sign words the row names (spec 12.1).
    private static readonly string[] SliceSigns = { "crescent", "jagged" };

    // WE2b's four representatives (spec 12.1's slice-held row): one class per remaining chassis.
    private static readonly string[] SliceRepresentatives = { "axe", "spear", "bow", "buckler" };

    // Where every broadside item is placed: its GRIP this far left of the camera's look point, along the screen's right
    // axis, so a sword's 1-tile length sits about centred in the near frame and every tier shares one grip pixel.
    private const float SliceGripLead = 0.36f;

    // The near (design) rung: the eye lens at 1.6 tiles, about 600 px per tile at the 1080 frame. Chosen so the longest
    // sword_1h (the longsword at T4, about 1.06 tiles grip to tip plus its pommel) is whole in the frame.
    private const float SliceNearDist = 1.6f;

    // CT-3 (audit S2-012 / PREP 3.1): every broadside rung FITS the item it frames, the way the lineup fits its group
    // into turnDist (PeopleLab.cs: "the group's width fits at 0.95 x it"): a rung keeps its own distance when the item
    // lies within this share of the frame's half-width and half-height, and otherwise steps back just far enough that it
    // does (FitDist). Before CT-3 the rods, the spears and the staff ran off the 1.6-tile near frame, so their butts and
    // tips could not be examined. The share is the lineup's own number, fixed before any measurement.
    private const float SliceFill = 0.95f;

    private string? _sliceClass;        // slice-held:<class>; null: the default slice
    private EquipmentDatabase? _heldItems;

    /// <summary>The weapons track's sets. Called by BuildSets.</summary>
    partial void RegisterWeaponsSets(LabSets sets)
    {
        // The held figures' cameras: first person's rest frame only (the item alone, from the figure's own look; see the
        // file header). Not recorded in raceViews: no races or armor figure uses it.
        sets.ViewSet(HeldFigViews, SliceOwner, (_, _) => new List<View> { Fp42() });
        sets.Add(new LabSet
        {
            Name = SliceHeld, Owner = SliceOwner, UsesLibrary = true,
            // Not in "all": a slice is a checkpoint's capture (CP1, SC-WE2), never part of a whole-lab run.
            InAll = false,
            Figures = SliceHeldFigures, Filter = SliceHeldFilter, Stage = SliceHeldStage,
        });
        // MOD-1 (the shipped catalogue): the held half (weapons, the shield, tools) is its own stage, Catalogue
        // Views' near/eye8/game14 shared with the armor partial's worn half (CatalogWornFigures registers the
        // "catalog" view set the two sets both name).
        sets.Add(new LabSet { Name = CatalogHeld, Owner = CatalogOwner, UsesLibrary = true, InAll = false, Stage = CatalogHeldStage });
    }

    /// <summary>"slice-held:&lt;class&gt;": a class id's syntax only (the content is not loaded yet when filters are
    /// checked); the stage refuses a class with no row, naming the loaded classes.</summary>
    private string? SliceHeldFilter(string? filter)
    {
        if (filter is null) { _sliceClass = null; return null; }
        if (filter.Length == 0 || !filter.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            return $"'{filter}' is not a held class id (letters, digits and '_')";
        _sliceClass = filter;
        return null;
    }

    // =================================================================================================================
    // The figure hook (review 2, RV4R2-13): ComposeHeld
    // =================================================================================================================

    /// <summary>
    /// Adds the figure's held item (spec 14.1.2.5's hook; called once from ComposeLook). <see cref="RaceFig.HeldSpec"/>
    /// names it: <c>item:&lt;id&gt;</c> is a shipped item through WeaponModelLook.For in the main hand (the game's path,
    /// on the figure's own HeldPath, so a Legacy figure holds the legacy look); <c>key:&lt;class&gt;/&lt;form&gt;/&lt;tier&gt;/
    /// &lt;material&gt;/&lt;style&gt;/&lt;sign&gt;</c> is a composed key with no item behind it. A figure with no HeldSpec
    /// holds nothing, so every other set's figures are untouched. A spec that cannot be read throws, naming it: ComposeLook's
    /// caller turns that into the figure's error, never an empty hand that looks like a pass.
    /// </summary>
    partial void ComposeHeld(RaceFig f, LookContext ctx, List<HeldLook> held)
    {
        if (f.HeldSpec is not { } spec) return;
        held.Add(HeldLookOf(spec, ctx));
    }

    /// <summary>The held look a HeldSpec string names (see <see cref="ComposeHeld"/>), on <paramref name="ctx"/>'s path.</summary>
    private HeldLook HeldLookOf(string spec, LookContext ctx)
    {
        if (spec.StartsWith("item:", StringComparison.Ordinal))
        {
            var id = spec[5..];
            var item = HeldItems().CreateEquipmentFromId(id) ?? throw new InvalidOperationException($"held item '{id}' is not in the game's equipment files");
            var r = WeaponModelLook.For(item, "main", true, ctx);
            foreach (var n in r.Notices) Warn($"[peoplelab] {SliceHeld}: {id}: {n}");
            return r.Held ?? throw new InvalidOperationException($"held item '{id}' composed to no held look");
        }
        if (spec.StartsWith("key:", StringComparison.Ordinal))
        {
            var key = ParseSliceKey(spec[4..], ctx);
            var composed = ComposeSpec(key, ctx.Weapons, ctx);
            return LookOfKey(key, composed, ctx);
        }
        throw new InvalidOperationException($"held spec '{spec}' is neither item:<id> nor key:<class>/<form>/<tier>/<material>/<style>/<sign>");
    }

    /// <summary>key:&lt;class&gt;/&lt;form&gt;/&lt;tier&gt;/&lt;material&gt;/&lt;style&gt;/&lt;sign&gt; (sign may be empty): the
    /// class's default grip span (HeldGrammar.GripSpanOf "default"), no traits, a player's (unmuted) key.</summary>
    private static HeldKey ParseSliceKey(string text, LookContext ctx)
    {
        var w = text.Split('/');
        if (w.Length != 6 || !int.TryParse(w[2], NumberStyles.None, CultureInfo.InvariantCulture, out var tier)
            || !int.TryParse(w[4], NumberStyles.None, CultureInfo.InvariantCulture, out var style))
            throw new InvalidOperationException($"held key '{text}' is not <class>/<form>/<tier>/<material>/<style>/<sign>");
        var cls = ctx.Weapons.Parts?.ClassOf(w[0]) ?? throw new InvalidOperationException($"held class '{w[0]}' has no row in weapon-parts-*.json");
        return new HeldKey(cls.Id, w[1], HeldGrammar.GripSpanOf("default", cls.Hands), tier, "", w[5], w[3], style, false);
    }

    /// <summary>
    /// The composed <see cref="HeldLook"/> a key is: the look WeaponModelLook's composed step writes for an item of that
    /// key (the grammar version, form, span, traits, sign and Canon, the canonical text's FNV-1a), so its MeshKey is the
    /// one the held cache would look the item up by. Hand, grip and pose are not in the mesh key (spec 4.1): the main
    /// hand's one fist. The headless probe's class rows make the same look (Program.People.Weapons.cs, LookOfKey).
    /// </summary>
    private static HeldLook LookOfKey(HeldKey key, HeldSpec spec, LookContext ctx)
        => new HeldLook("main", key.Family, key.Tier, key.Style, key.Material, "", "one", false, key.Family)
        {
            Grammar = ctx.Weapons.GrammarVersion, Form = key.Form, GripSpan = key.GripSpan, Traits = key.Traits, Sign = key.Sign,
            Canon = LookHash.Fnv1a64(spec.CanonicalText).ToString("x16", CultureInfo.InvariantCulture),
        };

    /// <summary>The game's own two equipment files (CombatWorld boots exactly these), loaded once.</summary>
    private EquipmentDatabase HeldItems()
    {
        if (_heldItems is not null) return _heldItems;
        var db = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = Path.Combine(_root, "items.JSON", f);
            if (File.Exists(p)) db.LoadFromFile(p);
            else Warn($"[peoplelab] {SliceHeld}: {p} is missing; its items cannot be held");
        }
        return _heldItems = db;
    }

    /// <summary>The look context on the composed held path (legacy gear: a held picture never depends on the armor
    /// track's path), a player's, so the T4 signature and the bright ink are drawn (C6 mutes a villager's).</summary>
    private LookContext HeldCtx() => _ctx!.WithPaths(GearPathMode.Legacy, HeldPathMode.Composed, _ctx.Details, _ctx.Layers).AsPlayer;

    private static HeldSpec ComposeSpec(HeldKey key, WeaponModelsCatalog weapons, LookContext ctx)
        => HeldGrammar.Compose(key, weapons, ctx.Details ?? throw new InvalidOperationException("the composed held path needs the detail library"),
                               ctx.Rows, ctx.Palette);

    /// <summary>
    /// The held figures (see the file header): the shipped sword_1h items, each at its own tier, and the slice's steel
    /// sword at T1 and T4, each a Planoman preview look holding it through ComposeHeld, framed at fp42 from the look's own
    /// held entry. A class with no shipped item draws only its keys.
    /// </summary>
    private List<RaceFig> SliceHeldFigures()
    {
        var ctx = HeldCtx();
        var cls = _sliceClass ?? SliceDefaultClass;
        var list = new List<RaceFig>();
        var specs = new List<(string Id, string Spec)>();
        foreach (var id in HeldItems().Items.Keys)
        {
            if (HeldItems().CreateEquipmentFromId(id) is not { Slot: "mainHand" } item) continue;
            var r = WeaponModelLook.For(item, "main", true, ctx);
            if (r.Held is { Grammar: > 0 } h && h.Family == cls) specs.Add(($"held.fig.item.{id}", "item:" + id));
        }
        if (ctx.Weapons.Parts?.ClassOf(cls) is { } row)
            foreach (var tier in new[] { GearGrammar.MinTier, GearGrammar.MaxTier })
                specs.Add(($"held.fig.{cls}.{row.Standard}.t{tier}", $"key:{cls}/{row.Standard}/{tier}/{SliceSteel}/0/"));
        foreach (var (id, spec) in specs)
        {
            JsonObject record;
            Fp42Pose? pose = null;
            try
            {
                var look = HeldLookOf(spec, ctx);
                // CT-3: an item is held at its own route's pose class; a bare key at its class's (ClassPoseOf).
                pose = spec.StartsWith("item:", StringComparison.Ordinal) ? Fp42PoseOf(look.PoseClass, look.AttachLeft, look.Family) : ClassPoseOf(cls, ctx);
                var composed = ComposeSpec(HeldGrammar.KeyOf(look, false), ctx.Weapons, ctx);
                record = new JsonObject
                {
                    ["heldSpec"] = spec, ["heldKeyText"] = look.KeyText(), ["heldMeshKey"] = look.MeshKey(ctx.Kit.KitVersion, false).ToString("x16"),
                    ["class"] = look.Family, ["form"] = look.Form, ["tier"] = look.Step, ["material"] = look.Material,
                    ["style"] = look.Variant, ["sign"] = look.Sign, ["sentence"] = HeldGrammar.Sentence(composed),
                    ["restKey"] = pose.Key, ["restNote"] = pose.Note,
                };
            }
            catch (Exception e)
            {
                Warn($"[peoplelab] {SliceHeld}: {id}: the held figure was not composed: {e.GetType().Name}: {e.Message}");
                record = new JsonObject { ["heldSpec"] = spec, ["sentence"] = "" };
            }
            var held = spec;
            list.Add(Fig(id, "held", KitCatalog.Planoman, views: HeldFigViews) with
            {
                Set = SliceHeld, HeldSpec = spec, HeldPath = HeldPathMode.Composed, Record = record, Pose = pose,
                // The item the fp42 view frames: the figure's OWN held entry, composed again from its spec on the same
                // context, so the picture is of exactly the item the look carries.
                Item = () => HeldNodeOf(ComposeSpec(HeldGrammar.KeyOf(HeldLookOf(held, ctx), false), ctx.Weapons, ctx), ctx, v: true, out _),
            });
        }
        return list;
    }

    // =================================================================================================================
    // The stage: items alone, broadside, up the read ladder
    // =================================================================================================================

    /// <summary>One slice row: an item key (on its catalog), why it is drawn, and its labels for the sheet. A time-of-day
    /// row (review-2 note N25) carries its DayNightCycle fraction and the views it is shot at; every other row is noon at
    /// every view of <see cref="SliceViews"/>.</summary>
    private sealed record SliceRow(string Id, string Group, HeldKey Key, WeaponModelsCatalog Weapons, int Candidate)
    {
        public string? Time { get; init; }
        public float Fraction { get; init; } = NoonFraction;
        public IReadOnlyList<string>? Views { get; init; }
        /// <summary>CT-3: the first-person rest its fp42 view holds it at (the item's own pose class, or its class's).
        /// Null: the set's view, which says "none".</summary>
        public Fp42Pose? Pose { get; init; }
    }

    // The time-of-day strip (review-2 note N25, RV4R2-69; widened to all five by request IT8d-4): the T4 item at every
    // GearTimes hour (DayNightCycle's own keys, as the gear sheet's strip draws them), at eye8 and game14. WHY: D195's
    // ground term and FW4w's edge sheen change polished metal by the hour - a T4 blade must read as metal at night
    // without glowing (D195), and at dusk the sheen takes the sky's horizon colour (FW4w-fix flagged saturated hot-pink
    // rims against rule 2) - and a sheet drawn only at noon could never show either. The sheet measures the item's own
    // pixels per hour from its mask. IT8d-4: this reads GearTimes itself (PeopleLab.Gear.cs, the finish board's same
    // five hours) rather than its own copy of three of them, so the two can never drift and a held item (the mana
    // potion flask, IT8d) is captured at dawn and last light too, not just noon/dusk/night.
    // A property, not a second static field: a field initializer's cross-partial-file order against GearTimes'
    // (PeopleLab.Gear.cs) is not guaranteed, so a field copy could freeze on GearTimes' pre-initialization default.
    // Reading the live field on each access is the one safe way to have no second list.
    private static (string Name, float Fraction)[] SliceTimes => GearTimes;
    private static readonly string[] SliceTimeViews = { "eye8", "game14" };

    /// <summary>The stage's broadside cameras (see the file header). fp42 is the figure machinery's own (F1b).
    /// <para>CT-8: <c>near_tq</c>, the catalogue's own three-quarter row (CatalogViews: the examination sheet's "tq"
    /// angle as the item's twist), so every class, including the ones no shipped item composes to (kite, tower, turret),
    /// is checked off the frame at near and near_tq, and an item turned to its face is seen turning off it. Added after
    /// near; no other rung's camera, distance or placement moves (each rung's run distance is fitted on its own).</para></summary>
    private List<View> SliceViews()
    {
        var eye = VerticalFov(EyeFovH);
        var tq = ExamineSides.First(s => s.Name == "tq").Yaw;
        return new List<View>
        {
            new("near", 0f, 0f, eye, SliceNearDist, true),
            new("near_tq", tq, 0f, eye, SliceNearDist, true) { ItemTwist = tq },
            new("eye8", 0f, 0f, eye, 8f, true),
            Fp42(),
            new("game14", 20f, -18.3f, 72f, 14f, false),
            new("eye14", 0f, 0f, eye, 14f, true),
        };
    }

    /// <summary>
    /// Every row of the slice. The strips (forms x T1-T4 x styles), the T4 signature candidates, the signs, and (the default
    /// slice only) WE2b's representatives at T1 and T4. Names are fixed here, from the data, before anything is meshed.
    /// </summary>
    private List<SliceRow> SliceRows(LookContext ctx, JsonArray notes)
    {
        var w = ctx.Weapons;
        var parts = w.Parts!;
        var cls = _sliceClass ?? SliceDefaultClass;
        var row = parts.ClassOf(cls) ?? throw new InvalidOperationException(
            $"slice-held: class '{cls}' has no row in weapon-parts-*.json (loaded: {string.Join(" ", parts.Files.SelectMany(f => f.Classes).Select(c => c.Id))})");
        var file = parts.FileOf(row.Chassis)!;
        var material = cls == SliceDefaultClass ? SliceSteel : ReferenceMaterialOf(cls, ctx, notes);
        var span = HeldGrammar.GripSpanOf("default", row.Hands);
        var pose = ClassPoseOf(cls, ctx);
        var rows = new List<SliceRow>();
        foreach (var form in file.Forms.Where(f => f.Class == cls && !f.Latent))
            foreach (var style in SliceStyles.Where(s => s < row.Styles))
                for (var tier = GearGrammar.MinTier; tier <= GearGrammar.MaxTier; tier++)
                    rows.Add(new SliceRow($"strip.{cls}.{form.Id}.s{style}.t{tier}", "strip",
                                          new HeldKey(cls, form.Id, span, tier, "", "", material, style, false), w, 0) { Pose = pose });
        // O37: each signature candidate as the T4 winner. Candidate 1 is the shipped catalog's own T4; candidate k > 1 is
        // the class row's candidate list rotated so k is first, parsed through the real catalog parser (the data's own
        // candidates, never authored here). One candidate only: the second is said missing, with the data request to add it.
        for (var k = 0; k < Math.Max(2, row.Signature.Count); k++)
        {
            if (k >= row.Signature.Count)
            {
                notes.Add((JsonNode?)($"O37: class {cls} declares {row.Signature.Count} T4 signature candidate(s); candidate {k + 1} " +
                                      "is not in weapon-parts-*.json, so it cannot be drawn (scratchpad/w19/requests/WE/data-1.md)"));
                continue;
            }
            var cat = k == 0 ? w : CatalogWithCandidate(w, cls, k);
            rows.Add(new SliceRow($"o37.{cls}.{row.Standard}.c{k + 1}", "o37",
                                  new HeldKey(cls, row.Standard, span, GearGrammar.MaxTier, "", "", material, 0, false), cat, k + 1) { Pose = pose });
        }
        foreach (var sign in SliceSigns)
            for (var tier = GearGrammar.MinTier; tier <= GearGrammar.MaxTier; tier++)
                rows.Add(new SliceRow($"sign.{cls}.{row.Standard}.{sign}.t{tier}", "sign",
                                      new HeldKey(cls, row.Standard, span, tier, "", sign, material, 0, false), w, 0) { Pose = pose });
        // N25: the T4 standard form at style 0, the item the tier strip ends on, at each hour (the same key, so the three
        // pictures differ only by the light).
        foreach (var (time, fraction) in SliceTimes)
            rows.Add(new SliceRow($"tod.{cls}.{row.Standard}.t{GearGrammar.MaxTier}.{time}", "tod",
                                  new HeldKey(cls, row.Standard, span, GearGrammar.MaxTier, "", "", material, 0, false), w, 0)
            { Time = time, Fraction = fraction, Views = SliceTimeViews, Pose = pose });
        if (_sliceClass is null)
            foreach (var rep in SliceRepresentatives)
            {
                if (parts.ClassOf(rep) is not { } r)
                {
                    notes.Add((JsonNode?)$"representative {rep}: no class row yet (WE2b adds one; SC-WE2 captures it on the merged output)");
                    continue;
                }
                var m = ReferenceMaterialOf(rep, ctx, notes);
                var repPose = ClassPoseOf(rep, ctx);
                foreach (var tier in new[] { GearGrammar.MinTier, GearGrammar.MaxTier })
                    rows.Add(new SliceRow($"rep.{rep}.{r.Standard}.t{tier}", "rep",
                                          new HeldKey(rep, r.Standard, HeldGrammar.GripSpanOf("default", r.Hands), tier, "", "", m, 0, false), w, 0)
                    { Pose = repPose });
            }
        return rows;
    }

    /// <summary>A class's reference material: its lowest-tier shipped item's (data), else iron, said in the notes (the
    /// headless probe's rule, so the two read one material per class).</summary>
    private string ReferenceMaterialOf(string cls, LookContext ctx, JsonArray notes)
    {
        if (ReferenceHeldOf(cls, ctx) is { } h) return h.Material;
        notes.Add((JsonNode?)$"class {cls}: no shipped item composes to it, so its rows are drawn in iron");
        return "iron";
    }

    /// <summary>The composed held look of a class's lowest-tier shipped item (ReferenceMaterialOf's rule), or null when
    /// no shipped item composes to the class.</summary>
    private HeldLook? ReferenceHeldOf(string cls, LookContext ctx)
    {
        var db = HeldItems();
        foreach (var item in db.Items.Keys.Select(db.CreateEquipmentFromId).OfType<EquipmentItem>().OrderBy(i => i.Tier))
        {
            var hand = item.Slot == "offHand" ? "off" : item.Slot == "mainHand" ? "main" : item.ItemType == "tool" ? "tool" : null;
            if (hand is null) continue;
            if (WeaponModelLook.For(item, hand, true, ctx).Held is { Grammar: > 0 } h && h.Family == cls) return h;
        }
        return null;
    }

    /// <summary>
    /// CT-3: the first-person rest a class's KEYS are held at (a slice strip has no item behind it): the pose class and
    /// hand side of the class's reference item (its lowest-tier shipped item, the same item ReferenceMaterialOf reads,
    /// so a strip of sickles is held as the shipped sickle is: toolSwing, tool.rest), else the class word itself on the
    /// class row's own attach side (a kite or a tower: no shipped item). Read from the data, never from a class list.
    /// </summary>
    private Fp42Pose ClassPoseOf(string cls, LookContext ctx)
        => ReferenceHeldOf(cls, ctx) is { } h
            ? Fp42PoseOf(h.PoseClass, h.AttachLeft, h.Family)
            : Fp42PoseOf(cls, ctx.Weapons.Parts?.ClassOf(cls)?.Attach == "off", cls);

    /// <summary>
    /// The catalog with <paramref name="cls"/>'s signature candidates rotated so candidate <paramref name="k"/> (0-based)
    /// is first, re-parsed from weapon-models.json through the real parser and lints: the T4 winner is then that
    /// candidate, by the composer's own law (D139), with nothing else changed.
    /// </summary>
    private WeaponModelsCatalog CatalogWithCandidate(WeaponModelsCatalog w, string cls, int k)
    {
        var parts = w.Parts!;
        var files = parts.Files.Select(f => f with
        {
            Classes = f.Classes.Select(c => c.Id != cls ? c
                : c with { Signature = c.Signature.Skip(k).Concat(c.Signature.Take(k)).ToList() }).ToList(),
        }).ToList();
        var rotated = new WeaponPartsConfig { Files = files, Notices = parts.Notices };
        var json = File.ReadAllText(Path.Combine(_root, "Definitions.JSON", WeaponModelsCatalog.FileName));
        var cat = WeaponModelsCatalog.Parse(json, rotated);
        if (!cat.GrammarAvailable) throw new InvalidOperationException($"O37 candidate {k + 1} of {cls}: {cat.GrammarWarning}");
        return cat;
    }

    /// <summary>
    /// The stage (LabSet.Stage, F2e): every slice row composed, meshed (HeldBuilder, or the labelled stand-in) and shot at
    /// each of <see cref="SliceViews"/> in colour at noon and as a mask, into <c>&lt;shot&gt;/slice-held/&lt;row&gt;/</c>, with
    /// <c>stage.json</c> beside them: per row its key, sentence, canonical hash, structure hash, builder and notices, and per
    /// view the frame, the pixel scale at the item, the grip's and the tip's pixels and the frame edges the mask touches
    /// (people_sheet_weapons.py measures from these, never from a guess).
    /// </summary>
    private async Task<IReadOnlyList<string>> SliceHeldStage()
    {
        var errors = new List<string>();
        var dir = Path.Combine(_shotDir, SliceHeld);
        Directory.CreateDirectory(dir);
        var ctx = HeldCtx();
        var notes = new JsonArray();
        List<SliceRow> rows;
        try { rows = SliceRows(ctx, notes); }
        catch (Exception e)
        {
            errors.Add($"[peoplelab] {SliceHeld}: {e.Message}");
            return errors;
        }
        var views = SliceViews();
        var runDist = SliceRunDist(rows, ctx, views);
        var rec = new JsonObject
        {
            ["set"] = SliceHeld, ["class"] = _sliceClass ?? SliceDefaultClass, ["px"] = Px, ["itemPxW"] = ItemPxW,
            // CT-3: each broadside rung's distance for this whole run (FitDist over every row), so every strip of the
            // class stays registered by its grip at one scale; a rung the items already fit keeps its own distance.
            ["runDist"] = new JsonObject(runDist.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)Num(kv.Value)))),
            ["gripLead"] = SliceGripLead, ["eyeHeight"] = EyeHeight, ["grammar"] = ctx.Weapons.GrammarVersion,
            ["views"] = ViewsJson(views), ["notes"] = notes,
            // The class row's distance word (D135): the sheet gates the bracket of an `outline` class and flags a `thin` one.
            ["distance"] = ctx.Weapons.Parts?.ClassOf(_sliceClass ?? SliceDefaultClass)?.Distance,
        };
        var recRows = new JsonObject();
        rec["rows"] = recRows;
        GD.Print($"[peoplelab] {SliceHeld}: {rows.Count} items x {views.Count} views -> {dir}");
        string? builder = null;
        foreach (var row in rows)
        {
            var r = new JsonObject
            {
                ["group"] = row.Group, ["class"] = row.Key.Family, ["form"] = row.Key.Form, ["tier"] = row.Key.Tier,
                ["style"] = row.Key.Style, ["sign"] = row.Key.Sign, ["material"] = row.Key.Material, ["span"] = row.Key.GripSpan,
                ["candidate"] = row.Candidate,
            };
            if (row.Time is not null)
            {
                r["time"] = row.Time;
                r["fraction"] = row.Fraction;
            }
            recRows[row.Id] = r;
            var rowErrors = new JsonArray();
            r["errors"] = rowErrors;
            HeldSpec spec;
            try
            {
                spec = ComposeSpec(row.Key, row.Weapons, ctx);
                r["sentence"] = HeldGrammar.Sentence(spec);
                r["canon"] = LookHash.Fnv1a64(spec.CanonicalText).ToString("x16");
                r["struct"] = HeldGrammar.StructHash(spec).ToString("x8");
                r["meshKey"] = LookOfKey(row.Key, spec, ctx).MeshKey(ctx.Kit.KitVersion, false).ToString("x16");
                r["notices"] = new JsonArray(spec.Notices.Select(n => (JsonNode?)n).ToArray());
                if (row.Group == "o37")
                {
                    // The candidate's own words on the sheet: every placed slot's kind at T4, so the two candidates
                    // are labelled by what the data placed, never by the lab.
                    var kinds = spec.Slots.Where(s => s.Kind.Length > 0 && s.Layer is "core" or "fittings")
                        .Select(s => (JsonNode?)$"{s.Slot}.{s.Kind}").ToArray();
                    r["kinds"] = new JsonArray(kinds);
                }
            }
            catch (Exception e)
            {
                Line(rowErrors, $"not composed: {e.GetType().Name}: {e.Message}");
                errors.Add($"[peoplelab] {SliceHeld}: {row.Id}: not composed: {e.Message}");
                continue;
            }
            try
            {
                var shots = new JsonArray();
                var proj = new JsonObject();
                var rowViews = row.Views is { } names ? views.Where(v => names.Contains(v.Name)).ToList() : views;
                await CaptureSliceItem(row, spec, ctx, rowViews, Path.Combine(dir, row.Id), shots, proj, rowErrors, r, runDist: runDist);
                r["shots"] = shots;
                r["proj"] = proj;
                builder ??= (string?)r["builder"];
                foreach (var e in rowErrors) errors.Add($"[peoplelab] {SliceHeld}: {row.Id}: {e}");
            }
            catch (Exception e)
            {
                Line(rowErrors, $"capture failed: {e}");
                errors.Add($"[peoplelab] {SliceHeld}: {row.Id}: capture failed: {e.Message}");
            }
            if (recRows.Count % 10 == 0) WriteSliceRecord(dir, rec);
        }
        rec["builder"] = builder ?? "none";
        WriteSliceRecord(dir, rec);
        GD.Print($"[peoplelab] {SliceHeld}: wrote {recRows.Count} items ({builder ?? "no"} builder), {errors.Count} error(s)");
        return errors;
    }

    /// <summary>
    /// CT-3: one distance per broadside rung for a whole slice run: the farthest FitDist any of its rows needs, from each
    /// row's own LOD0 positions (built here once more, without an upload). One distance for the run, not one per item,
    /// because the strips are registered by the GRIP at one scale (the file header: two tiers' masks overlay with no
    /// alignment guess, and the area checks compare their pixels); the catalogue, whose items are each read alone, fits
    /// per item instead. A row that does not compose is skipped here (the stage reports it).
    /// </summary>
    private Dictionary<string, float> SliceRunDist(List<SliceRow> rows, LookContext ctx, List<View> views)
    {
        var dist = views.Where(v => !v.Item).ToDictionary(v => v.Name, v => v.Dist);
        foreach (var row in rows)
        {
            Vector3[] points;
            try { points = HeldPointsOf(ComposeSpec(row.Key, row.Weapons, ctx), ctx); }
            catch (Exception) { continue; }
            foreach (var v in views.Where(v => !v.Item && (row.Views is null || row.Views.Contains(v.Name))))
                dist[v.Name] = MathF.Max(dist[v.Name], FitDist(v, points));
        }
        return dist;
    }

    /// <summary>The item's LOD0 positions in its own frame (grip at the origin, +X along it), from the builder
    /// HeldNodeOf would use, with nothing uploaded: the stand-in's while HeldBuilder is still WE0's stub.</summary>
    private Vector3[] HeldPointsOf(HeldSpec spec, LookContext ctx)
    {
        if (_heldBuilderReal != false)
        {
            try { return HeldBuilder.Build(spec, ctx.Weapons, ctx.Details!, _cfg, _par).Lod0.Core.Positions; }
            catch (NotImplementedException e) when (e.Message.Contains("WE2a", StringComparison.Ordinal)) { }
        }
        return StandInHeld(spec, ctx, new List<string>()).Positions;
    }

    /// <summary>
    /// CT-3: the distance a broadside rung <paramref name="v"/> needs so that every one of the item's
    /// <paramref name="points"/> (its own frame) lies within <see cref="SliceFill"/> of the square frame's half-width and
    /// half-height, never nearer than the rung's own distance. Closed form, no search: the camera's axes for a view do
    /// not depend on its distance (Aim moves the camera along one ray), so PlaceSliceItem's placement is fixed relative
    /// to the look point, and a point at lateral offset u and depth z toward the camera (both from the look point) is
    /// inside when |u| &lt;= tan(fov/2) x fill x (d - z), that is d &gt;= |u| / (tan(fov/2) x fill) + z. The item views
    /// (fp42) are never fitted: they are first person's own frame.
    /// </summary>
    private float FitDist(View v, IReadOnlyList<Vector3> points)
    {
        if (v.Item || points.Count == 0) return v.Dist;
        // PlaceSliceItem's own placement, from the one helper both read (review rv-S2.CT-3 #3).
        var (basis, grip, look, right, up, back) = BroadsidePlacement(v, points);
        var t = MathF.Tan(Mathf.DegToRad(v.Fov) * 0.5f) * SliceFill;
        var need = v.Dist;
        foreach (var p in points)
        {
            var q = grip + basis * p - look;
            var lateral = MathF.Max(MathF.Abs(q.Dot(right)), MathF.Abs(q.Dot(up)));
            need = MathF.Max(need, lateral / t + q.Dot(back));
        }
        return need;
    }

    private static void WriteSliceRecord(string dir, JsonObject rec)
        => File.WriteAllText(Path.Combine(dir, "stage.json"), rec.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

    /// <summary>
    /// One item at every view: built once (LOD0 and V), placed broadside with its grip on the shared point (or at fp42's
    /// first-person anchor), shot in colour, then every view again as a mask (the item's meshes drawn with the mask
    /// material against the black, linear environment), each view's projection recorded.
    /// <paramref name="plainBackground"/> (CR6, default false: every slice-held caller keeps its own look unchanged):
    /// true draws the colour pass's backdrop plain (SetPlainBackdrop) instead of the live gameplay sky/ground,
    /// for the catalog's held half (CatalogHeldStage); the mask pass is unaffected either way. CT-1: the plain
    /// backdrop is a copy of the game's own environment with only the background changed (ColourBackdropEnv), so
    /// the item is lit, reflected and tone-mapped exactly as the game draws it.
    /// <para>CT-3: <paramref name="runDist"/> (slice-held: SliceRunDist) gives each broadside rung its run's distance;
    /// null (the catalogue) fits each rung to this item alone (FitDist on its LOD0). Each rung's record keeps its own
    /// distance as <c>rungDist</c> beside the one drawn at. The item view (fp42) is held at the row's own
    /// <see cref="SliceRow.Pose"/>, named in the record.</para>
    /// </summary>
    private async Task CaptureSliceItem(SliceRow row, HeldSpec spec, LookContext ctx, List<View> views, string dir,
                                        JsonArray shots, JsonObject proj, JsonArray errors, JsonObject r,
                                        bool plainBackground = false, IReadOnlyDictionary<string, float>? runDist = null)
    {
        Directory.CreateDirectory(dir);
        string P(string name) => Path.Combine(dir, name + ".png");
        var lod0 = HeldNodeOf(spec, ctx, v: false, out var how);
        var vNode = HeldNodeOf(spec, ctx, v: true, out _);
        r["builder"] = how.Builder;
        r["verts"] = new JsonObject { ["lod0"] = how.Lod0Verts, ["v"] = how.VVerts };
        foreach (var n in how.Notices) Line(errors, n);
        var length = how.Length;
        r["length"] = Num(length);
        var rungDist = views.ToDictionary(v => v.Name, v => v.Dist);
        // CT-8: which face the broadside rungs show, from the item's own LOD0 (BroadsideFaceOf), so a text gate can hold
        // every bow and board row to "across its grip" and every other row to the first rule without opening a picture.
        r["broadside"] = BroadsideFaceOf(how.Points).Name;
        views = views.Select(v => v.Item
                ? (row.Pose is { } p ? Fp42View(p) : v)
                : v with { Dist = runDist is not null && runDist.TryGetValue(v.Name, out var d) ? d : FitDist(v, how.Points) })
            .ToList();
        var fpPose = views.FirstOrDefault(v => v.Item)?.Pose;
        if (fpPose is not null)
        {
            r["restKey"] = fpPose.Key;
            r["restNote"] = fpPose.Note;
        }
        _stage.AddChild(lod0);
        _stage.AddChild(vNode);
        var nodes = new[] { lod0, vNode };
        Node3D NodeFor(View v) => v.Item ? vNode : lod0;
        var own = nodes.SelectMany(n => n.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
                                         .Concat(n is MeshInstance3D self ? new[] { self } : Array.Empty<MeshInstance3D>()))
                       .Distinct().ToDictionary(m => m, m => m.MaterialOverride);
        try
        {
            _day?.SetFraction(row.Fraction);
            if (row.Time is not null)
            {
                // A new hour: the sky, the sun and the people materials' ground and sheen lights (followed per frame, on
                // the frame-pre-draw signal) settle over a few frames, as the gear sheet's strip waits for them.
                await Frames(3);
            }
            for (var pass = 0; pass < 2; pass++)
            {
                var mask = pass == 1;
                // CR6: the colour pass (mask false) draws the catalog's plain backdrop when asked; the mask pass
                // keeps SetMaskMode exactly as before (its own black, linear environment IS the coverage pass).
                if (mask) SetMaskMode(true, null);
                else SetPlainBackdrop(plainBackground);
                foreach (var (m, material) in own) m.MaterialOverride = mask ? BodyShaders.Mask : material;
                foreach (var v in views)
                {
                    _vp!.Size = v.Item ? new Vector2I(ItemPxW, Px) : new Vector2I(Px, Px);
                    foreach (var n in nodes) n.Visible = n == NodeFor(v);
                    var node = NodeFor(v);
                    var (grip, axis) = PlaceSliceItem(node, v, how.Points);
                    var tip = grip + axis * length;
                    if (!mask)
                    {
                        var dist = v.Item ? (Fp42Camera.Origin - grip).Length() : v.Dist;
                        proj[v.Name] = new JsonObject
                        {
                            ["frame"] = new JsonArray(_vp.Size.X, _vp.Size.Y), ["dist"] = Num(dist),
                            // Pixels per tile at the item's depth: the frame's height over the height the lens sees there.
                            ["pxPerTile"] = Num(_vp.Size.Y / (2.0 * dist * Math.Tan(Mathf.DegToRad(v.Fov) * 0.5))),
                            ["grip"] = Px2(_cam.UnprojectPosition(grip)), ["tip"] = Px2(_cam.UnprojectPosition(tip)),
                        };
                        var pj = (JsonObject)proj[v.Name]!;
                        if (!v.Item) pj["rungDist"] = Num(rungDist[v.Name]);
                        // fp42: framing targets 1 and 1b and the pose's own key (ProjectItem, the figure path's same read).
                        else foreach (var (k, n) in ProjectItem(row.Id, v).Where(kv => kv.Key is not ("frame" or "grip")).ToList()) pj[k] = n?.DeepClone();
                        await Shot(P(v.Name));
                        shots.Add((JsonNode?)v.Name);
                        if (row.Time is not null) r["light"] = LightsNow();
                    }
                    else
                    {
                        var img = await Shot(P("mask_" + v.Name));
                        shots.Add((JsonNode?)("mask_" + v.Name));
                        var edges = EdgesTouched(img);
                        if (proj[v.Name] is JsonObject pv) pv["edges"] = new JsonArray(edges.Select(e => (JsonNode?)e).ToArray());
                        // CT-3-2 (NOTES N-S2-50): an off-hand rest (offhand.<family>) is judged by spec 6.4 target 5 - the
                        // lower-left quadrant and the family's coverage cap - instead of the grip-inside rule below.
                        if (v.Item && (v.Pose ?? Fp42().Pose!) is { OffHand: true } offPose)
                        {
                            var t5 = Target5(img, offPose, out var t5Pass);
                            if (proj[v.Name] is JsonObject p5) p5["target5"] = t5;
                            if (t5Pass)
                                Line((JsonArray)(r["firstPersonNotes"] ??= new JsonArray()),
                                     $"fp42: the off hand ({offPose.Key}) passes spec 6.4 target 5: coverage {(double)t5["coverage"]!:0.0000}, cap {t5["cap"]!.ToJsonString()}, all in the lower-left quadrant");
                            else
                            {
                                // Spec 6.4 classes target 5 as a FLAG WITH A PICTURE, never as blocking ("Blocking ... 1, 1b, 2,
                                // 3, 7, 8, 9, 10 and 12. Flags with pictures: 4, 5, 6 and 11"; FPV-10: target 5 "stays a flag;
                                // W4e tunes against it on the shipped config"), and the figure path (CaptureItemViews) already
                                // warns on the same miss. So a miss goes to the row's fp42Flags, naming its picture and the
                                // viewmodel.json row W4e tunes, and to the run's warnings - never to errors. The family's cap
                                // and the quadrant are unchanged; only the class is the spec's own (review rv-S2.CT-3 #1).
                                Line((JsonArray)(r["fp42Flags"] ??= new JsonArray()),
                                     $"FLAG (spec 6.4 target 5; W4e tunes viewmodel.json {offPose.Key}): the off-hand item misses it: {t5.ToJsonString()}; picture {P(v.Name)}");
                                Warn($"[peoplelab] {row.Id}: fp42's off-hand item ({offPose.Key}) misses spec 6.4 target 5 (a flag): {t5.ToJsonString()}");
                            }
                            continue;
                        }
                        if (edges.Count == 0) continue;
                        // First person's rest frame shows the business end and the guard above the fist; the grip and
                        // pommel run on under the fist and out of the frame, which is what first person draws (spec
                        // 5.14.4: "hidden: the grip under the fist"). So at fp42 a cut is a problem only when the TIP or the
                        // GRIP point itself (the hand, where the guard sits) leaves the frame; anywhere else (the broadside
                        // rungs) any cut is one.
                        bool Inside(Vector3 p)
                        {
                            var s = _cam.UnprojectPosition(p);
                            return s.X >= 0 && s.Y >= 0 && s.X < _vp.Size.X && s.Y < _vp.Size.Y;
                        }
                        // CT-3 (spec 6.4 target 2): an UPRIGHT hold (Fp42Pose.Upright: sword_2h, hammer_2h, staff at their own
                        // rests) carries its tip up past the top of first person's screen, and the game shows exactly that,
                        // so for it a tip leaving through the top edge alone is the hold, not a cut; the grip must stay in.
                        var upright = v.Item && (v.Pose ?? Fp42().Pose!).Upright && FrameExit(tip) == "top";
                        if (v.Item && Inside(grip) && Inside(tip))
                        {
                            // Which part crosses each edge (wording only, the rule is unchanged; review rv-S2.CT-3 #6: the
                            // bows' note once called the upper limb "the grip"). Read from the item's own built geometry
                            // (how.Points, its frame, +X along the grip): an item whose span across its grip (Y or Z) is
                            // over twice its length along it (a bow: limbs above and below a riser only a hand deep; no
                            // blade, haft or tool head comes near that) touches the frame with that span, not with its
                            // grip, and off the top that is spec 6.4
                            // target 2's named allowance (the bow's upper limb). Otherwise toButt points on screen from the
                            // tip toward the butt: an edge on its side (its component toward that edge over a quarter of
                            // its length) is the grip running on under the fist (spec 5.14.4), any other the far end.
                            var toButt = _cam.UnprojectPosition(grip) - _cam.UnprojectPosition(tip);
                            var spanWide = SpansAcrossGrip(how.Points);
                            var notes = (JsonArray)(r["firstPersonNotes"] ??= new JsonArray());
                            if (spanWide)
                            {
                                if (edges.Contains("top"))
                                    Line(notes, "fp42: the item's span across its grip (a bow's upper limb) runs on past the top edge (spec 6.4 target 2 allows the bow's upper limb off the top)");
                                if (edges.Any(e => e != "top"))
                                    Line(notes, $"fp42: the item's span across its grip (a bow's lower limb) runs on under the fist past the {string.Join(", ", edges.Where(e => e != "top"))} edge (first person hides it, spec 5.14.4)");
                            }
                            else
                            {
                                var quarter = toButt.Length() * 0.25f;
                                bool GripSide(string e) => e switch
                                {
                                    "left" => -toButt.X > quarter, "right" => toButt.X > quarter, "top" => -toButt.Y > quarter, _ => toButt.Y > quarter,
                                };
                                var gripEdges = edges.Where(GripSide).ToList();
                                var farEdges = edges.Where(e => !GripSide(e)).ToList();
                                if (gripEdges.Count > 0)
                                    Line(notes, $"fp42: the grip runs on under the fist past the {string.Join(", ", gripEdges)} edge (first person hides it, spec 5.14.4)");
                                if (farEdges.Count > 0)
                                    Line(notes, $"fp42: the far end (past the tip point) touches the {string.Join(", ", farEdges)} edge; the tip and grip points are inside");
                            }
                        }
                        else if (v.Item && Inside(grip) && upright)
                            Line((JsonArray)(r["firstPersonNotes"] ??= new JsonArray()),
                                 $"fp42: an upright hold ({(v.Pose ?? Fp42().Pose!).Key}): the tip runs on past the top edge (spec 6.4 target 2 allows it); edges {string.Join(", ", edges)}");
                        else
                            Line(errors, $"{v.Name}: the item runs off the frame at the {string.Join(", ", edges)} edge(s); part of it cannot be examined");
                    }
                }
            }
        }
        finally
        {
            _vp!.Size = new Vector2I(Px, Px);
            _day?.SetFraction(NoonFraction);
            foreach (var (m, material) in own) m.MaterialOverride = material;
            SetMaskMode(false, null);
            foreach (var n in nodes)
            {
                n.Visible = false;
                n.QueueFree();
            }
        }
    }

    /// <summary>
    /// Places the camera for <paramref name="v"/> and the item broadside to it, showing the face
    /// <see cref="BroadsideFaceOf"/> reads from the item's own built <paramref name="points"/>: a blade-like item with its
    /// +X along the screen's right, its +Z (the blade's width, the guard's span: the composed items' frame) along the
    /// screen's up, so its flat (the item's Y) faces the lens, with the GRIP <see cref="SliceGripLead"/> left of the look
    /// point; an item whose span runs ACROSS its grip (a bow's limbs, a shield's board) turned a quarter so its thinnest
    /// axis faces the lens, its grip on the look point. fp42 places it at first person's rest anchor instead (F1b's
    /// Fp42Item: the rest pitch and yaw). Returns the grip's world point and the record's grip-to-tip axis: the item's
    /// +X for fp42, the screen's right for every broadside item (see the return below).
    /// </summary>
    private (Vector3 Grip, Vector3 Axis) PlaceSliceItem(Node3D node, View v, IReadOnlyList<Vector3> points)
    {
        if (v.Item)
        {
            var t = Fp42Item(v);
            node.GlobalTransform = t;
            AimItem(v);
            return (t.Origin, t.Basis.X.Normalized());
        }
        var (basis, grip, _, right, _, _) = BroadsidePlacement(v, points);
        node.GlobalTransform = new Transform3D(basis, grip);
        // Every broadside item returns the SCREEN'S RIGHT, exactly as before CT-8, face-turned or not (review rv-S2.CT-8
        // #1). The record's grip and tip pixels are the frame people_sheet_weapons._frame measures in (the bulk row,
        // turns, tip angle, film, glimmer and the area T4/T1 all hang off the grip-to-tip axis), so that axis must lie in
        // the image plane. A board's own +X is its LENS axis once it is turned to its face, and its grip sits on the look
        // point, so its tip pixel would land on its grip pixel and every one of those readings would go n/a while the run
        // still exits 0. The screen's right is the item's +X for a blade-like item at every rung but near_tq (whose record
        // has always read it so) and for a bow at every rung but near_tq too (its role swap keeps X right).
        return (grip, right);
    }

    /// <summary>
    /// The broadside rungs' one placement (aims the camera for <paramref name="v"/>): the item's basis, its grip's world
    /// point, the look point and the camera's right, up and back. PlaceSliceItem draws from it and FitDist fits to it, so
    /// the two can never drift apart (review rv-S2.CT-3 #3: FitDist once re-derived the same math, kept in step by a
    /// comment). The distance does not change the axes (Aim moves the camera along one ray), which FitDist relies on.
    /// </summary>
    private (Basis Basis, Vector3 Grip, Vector3 Look, Vector3 Right, Vector3 Up, Vector3 Back) BroadsidePlacement(View v, IReadOnlyList<Vector3> points)
    {
        var target = new Vector3(0f, EyeHeight, 0f);
        Aim(target, v);
        var cb = _cam.GlobalTransform.Basis;
        var right = cb.X.Normalized();
        var up = cb.Y.Normalized();
        var back = cb.Z.Normalized();
        // (right, -back, up) is right-handed (right x -back = up), so the item is turned, never mirrored.
        // CR6 (View.ItemTwist): the item is placed BROADSIDE TO THE CAMERA'S OWN AXES, so the camera's Yaw alone
        // (which orbits the camera, then this re-derives right/back/up from wherever it landed) can never turn the
        // item to a three-quarter angle -- it always re-faces the camera. The extra rotation around the camera's
        // own up axis is the one thing that actually turns the object; 0 for every view but CatalogViews' new
        // "near_tq" row, so "near", "eye8" and "game14" place exactly as they did before this row.
        // CT-8: the face turn (BroadsideFaceOf) is applied in the item's own frame, first, so the twist above still turns
        // the placed item about the camera's up; a blade-like item's turn is the identity, so its basis is the one it
        // had before CT-8 to the bit.
        var face = BroadsideFaceOf(points);
        var basis = new Basis(right, -back, up).Rotated(up, Mathf.DegToRad(v.ItemTwist)) * face.Turn;
        var look = v.Eye ? new Vector3(0f, v.EyeY, 0f) : target;
        // The grip lead centres a LENGTH that runs one way from the grip (a sword's 1 tile to its right); an item whose
        // span runs across its grip (both ways from it: a bow's limbs, a shield's board) is already centred on its grip.
        return (basis, look - right * (face.Across ? 0f : SliceGripLead), look, right, up, back);
    }

    /// <summary>
    /// CT-8 (audit Stage 2, ledger S2-O01 and S2-O05): which side of a held item the broadside rungs show, read from the
    /// item's OWN built geometry in its own frame (grip at the origin, +X along the grip), never from an item id, a class
    /// or a chassis name, so a new chassis that lies across its grip is shown by its face with no edit here.
    /// <para>WHY. The rig's first rule (X right, Z up, Y to the lens) assumes the composed items' frame of a blade: the
    /// length along +X, the flat in XZ. A bow's limbs and a shield's board lie ACROSS the grip instead (the probe,
    /// checkpoints/people/S2.CT-8/1/probe_extents.log: a bow spans 1.2-1.6 tiles in Y, curves 0.08-0.14 in X and is 0.05
    /// deep in Z; a board spans 0.55-0.73 in Y and Z and is 0.07-0.10 deep in X), so the first rule drew a bow as a short
    /// cylinder and a shield as its rim, and every area and outline number on them measured thickness.</para>
    /// <para>THE RULE. (1) An item spans across its grip when <see cref="SpansAcrossGrip"/> holds (the read fp42's notes
    /// already make: its span in Y or Z over twice its length in X; measured by BroadsideFaceTests on every composed item,
    /// T1-T4: a bow 9.9-14.1x, a board 7.5-7.8x, every blade, haft, pole, tool head, the turret, the flask and every
    /// station 1.3x or under). Any other item keeps the first rule exactly (its turn is the
    /// identity). (2) A spanning item's THINNEST axis faces the lens, by ONE role swap with Y (the first rule's lens axis):
    /// that axis takes the lens and Y takes its old place, so the third axis keeps its first-rule role (a bow keeps X
    /// right, its limbs come up and show their curve; a board keeps Z up, its face comes round to the lens). A spanning
    /// item whose thinnest axis is already Y keeps the first rule's turn. (3) The lens sees the side the item stands PROUD
    /// on along that axis (its bounds' centre off the grip by over <see cref="ProudShare"/> of its depth: a shield's boss
    /// and face, never its back planks), and the moved Y's sign keeps the turn a rotation (det +1, never a mirror); an
    /// item level about its grip along it (a bow) keeps Y positive (the upper nock up) and the lens side follows from the
    /// rotation. (4) A spanning item's grip sits on the look point (BroadsidePlacement): its span runs both ways from
    /// the grip.</para>
    /// </summary>
    private static BroadsideFace BroadsideFaceOf(IReadOnlyList<Vector3> points)
    {
        if (!SpansAcrossGrip(points)) return BroadsideFace.Blade;
        var lo = new[] { points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z) };
        var hi = new[] { points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z) };
        var ext = new[] { hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2] };
        // The thinnest axis; a tie keeps the lower axis (X before Y before Z), so the choice is the same on every run.
        var c = Enumerable.Range(0, 3).OrderBy(i => ext[i]).ThenBy(i => i).First();
        const int lensAxis = 1;
        if (c == lensAxis)
            return BroadsideFace.Blade with { Across = true, Name = "across its grip, its thinnest axis Y already to the lens (the first rule's turn)" };
        // The first rule's role of each item axis, in the first rule's own frame (screen right, away from the lens,
        // screen up): X right, Y away from the lens, Z up. The swap gives c the lens role and Y c's old role.
        static Vector3 Role(int axis) => axis switch { 0 => new Vector3(1f, 0f, 0f), 1 => new Vector3(0f, 1f, 0f), _ => new Vector3(0f, 0f, 1f) };
        var cols = new[] { Role(0), Role(1), Role(2) };
        cols[lensAxis] = Role(c);
        cols[c] = Role(lensAxis);
        // Toward the lens is -Y in that frame (its +Y is -back: away from the camera).
        var proud = (lo[c] + hi[c]) * 0.5f;
        var proudSide = MathF.Abs(proud) > ProudShare * ext[c] ? MathF.Sign(proud) : 0;
        if (proudSide != 0) cols[c] = new Vector3(0f, -proudSide, 0f);
        if (new Basis(cols[0], cols[1], cols[2]).Determinant() < 0f)
        {
            if (proudSide != 0) cols[lensAxis] = -cols[lensAxis];
            else cols[c] = -cols[c];
        }
        // The record's words: which item axis, with its sign, shows on each screen axis.
        string Shows(Vector3 screen)
        {
            for (var i = 0; i < 3; i++)
            {
                var d = cols[i].Dot(screen);
                if (MathF.Abs(d) > 0.5f) return (d > 0f ? "+" : "-") + "XYZ"[i];
            }
            return "?";
        }
        var name = $"across its grip: {Shows(new Vector3(1f, 0f, 0f))} right, {Shows(new Vector3(0f, 0f, 1f))} up, {Shows(new Vector3(0f, -1f, 0f))} toward the lens"
                   + (proudSide != 0 ? " (the side it stands proud on)" : " (level about its grip)");
        return new BroadsideFace(new Basis(cols[0], cols[1], cols[2]), true, name);
    }

    /// <summary>CT-8: the share of an item's depth its bounds' centre must sit off the grip, along the axis that faces
    /// the lens, for that side to count as the side it stands proud on (a buckler's sits 22% off, a bow's 0). Fixed
    /// before any measurement.</summary>
    private const float ProudShare = 0.05f;

    /// <summary>
    /// CT-8: an item spans across its grip when its span in Y or Z (across the grip) is over twice its length in X (along
    /// it): a bow's limbs above and below a riser only a hand deep, a shield's board; no blade, haft, pole or tool head
    /// comes near that. The one read: fp42's notes (CaptureSliceItem) and the broadside face (BroadsideFaceOf) both call
    /// it, so the two can never disagree on which items lie across their grips. False for no points.
    /// </summary>
    private static bool SpansAcrossGrip(IReadOnlyList<Vector3> points)
    {
        if (points.Count == 0) return false;
        float Span(Func<Vector3, float> axis) => points.Max(axis) - points.Min(axis);
        return MathF.Max(Span(q => q.Y), Span(q => q.Z)) > 2f * Span(q => q.X);
    }

    /// <summary>CT-8: an item's broadside face: the turn applied in its own frame before the rig's placement, whether it
    /// spans across its grip (its grip then sits on the look point), and the record's words for it.</summary>
    private sealed record BroadsideFace(Basis Turn, bool Across, string Name)
    {
        /// <summary>The first rule: X right, Z up, Y to the lens; the grip led left by SliceGripLead.</summary>
        public static readonly BroadsideFace Blade = new(Basis.Identity, false, "blade-like: +X right, +Z up, +Y away from the lens (the first rule)");
    }

    /// <summary>What a held node was built from: the builder ("HeldBuilder" or the labelled stand-in), its vertex counts,
    /// the item's length along +X (grip to its far end) and the build's notices.</summary>
    private sealed record HeldBuild(string Builder, int Lod0Verts, int VVerts, float Length, IReadOnlyList<string> Notices)
    {
        /// <summary>CT-3: the built LOD's positions in the item's frame (FitDist fits the broadside rungs to them).</summary>
        public Vector3[] Points { get; init; } = Array.Empty<Vector3>();
    }

    private bool? _heldBuilderReal;

    /// <summary>
    /// The item as a node (grip at its origin, +X along it): HeldBuilder's V (<paramref name="v"/>) or LOD0 uploaded with
    /// the people channels and the item's detail material (its INK table, its sign and its cartouche), or, while
    /// HeldBuilder is WE0's stub, the labelled stand-in (see the file header).
    /// </summary>
    private Node3D HeldNodeOf(HeldSpec spec, LookContext ctx, bool v, out HeldBuild how)
    {
        var notes = new List<string>();
        if (_heldBuilderReal != false)
        {
            try
            {
                var details = ctx.Details!;
                PeopleArrays arrays;
                IReadOnlyList<InkRegion> regions;
                int l0, vv;
                if (v)
                {
                    arrays = HeldBuilder.BuildV(spec, ctx.Weapons, details, _cfg, _par);
                    regions = arrays.Regions;
                    (l0, vv) = (0, arrays.Core.Positions.Length);
                }
                else
                {
                    var built = HeldBuilder.Build(spec, ctx.Weapons, details, _cfg, _par);
                    arrays = built.Lod0;
                    regions = built.Regions;
                    notes.AddRange(built.Notices);
                    (l0, vv) = (arrays.Core.Positions.Length, 0);
                }
                _heldBuilderReal = true;
                var mesh = PeopleAssets.ToHeldDetailMesh(arrays);
                var mi = new MeshInstance3D { Name = "held", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
                var sign = spec.Key.Sign.Length == 0 ? -1 : PeopleShaders.ShapeIndex(spec.Key.Sign);
                var material = PeopleShaders.HeldDetailInstance(InkRegions.Pack(regions), sign, CartoucheOf(spec, arrays), brightInk: !spec.Key.Muted);
                if (material is not null) mi.SetSurfaceOverrideMaterial(0, material);
                else notes.Add("the detail path is off on this device: the item is drawn on the lite held material");
                var node = new Node3D { Name = "heldItem" };
                node.AddChild(mi);
                how = new HeldBuild("HeldBuilder", l0, vv, LengthOf(arrays.Core), notes) { Points = arrays.Core.Positions };
                return node;
            }
            catch (NotImplementedException e) when (e.Message.Contains("WE2a", StringComparison.Ordinal))
            {
                // Only WE0's stub (its message names WE2a): every later item takes the stand-in at once.
                _heldBuilderReal = false;
                Warn($"[peoplelab] {SliceHeld}: HeldBuilder is WE0's stub in this tree ({e.Message}); every item is drawn by the " +
                     "labelled stand-in (parts only, legacy held upload), and stage.json and the sheet say so");
            }
        }
        var standIn = StandInHeld(spec, ctx, notes);
        how = new HeldBuild("stand-in (parts only; HeldBuilder pending, WE2a)", standIn.Positions.Length, standIn.Positions.Length,
                            LengthOf(standIn), notes) { Points = standIn.Positions };
        var smi = new MeshInstance3D
        {
            Name = "heldStandIn", Mesh = PeopleAssets.ToStaticMesh(standIn), MaterialOverride = null,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        smi.SetSurfaceOverrideMaterial(0, PeopleShaders.Held);
        var root = new Node3D { Name = "heldItem" };
        root.AddChild(smi);
        return root;
    }

    /// <summary>
    /// The light the people materials were drawn with at this hour (note N25: "with the sheen light printed"): the sunlit
    /// ground's radiance (FW3b's <c>PeopleShaders.GroundLight</c>) and FW4w's edge-sheen light, both linear. The sheen is
    /// read by NAME through reflection, on purpose: FW4w's <c>PeopleShaders.SheenLight</c> lands with the FW4 gate, which
    /// this sub-sandbox's source (track b) predates, and a compile-time reference would make this file depend on a
    /// Foundation edit no weapons task owns. Read by name, the same code prints the sheen the moment the tree has it and
    /// says "absent" before then (never a zero that would read as "no sheen at this hour").
    /// </summary>
    private static JsonObject LightsNow()
    {
        static JsonArray Rgb(Vector3 c) => new(Num(Math.Round(c.X, 4)), Num(Math.Round(c.Y, 4)), Num(Math.Round(c.Z, 4)));
        var o = new JsonObject { ["ground"] = Rgb(PeopleShaders.GroundLight) };
        var sheen = typeof(PeopleShaders).GetProperty("SheenLight", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (sheen?.GetValue(null) is Vector3 s) o["sheen"] = Rgb(s);
        else o["sheen"] = "absent (FW4w's edge sheen is not in this tree)";
        return o;
    }

    /// <summary>The item's far end along +X (its tip, from the grip at the origin), from the meshed positions.</summary>
    private static float LengthOf(BodyArrays a) => a.Positions.Length == 0 ? 0f : a.Positions.Max(p => p.X);

    /// <summary>
    /// The sign's cartouche for the held detail material (PeopleShaders.HeldDetailInstance: the field region index of the
    /// cartouche's part, s0, s1 and R, in chart tiles). Read from the data and the built mesh, never guessed: the part and
    /// its s span and radius are the composition's (HeldAnchors.Cartouche); the part's length is its placed loft's (v = s
    /// x length, SurfaceChart's convention, as HeldGrammar.ToInkRegion converts); the region index is the one CUSTOM3.r the
    /// vertices of that part at the cartouche's s carry (the majority of the vertices nearest its centre). No such
    /// vertex, or no sign: (-1, 0, 0, 0), the shader's "no stamp". WE5's HeldItemNode is the game's owner of this wiring;
    /// the lab reads it the same way until then.
    /// </summary>
    private static Vector4 CartoucheOf(HeldSpec spec, PeopleArrays a)
    {
        var none = new Vector4(-1f, 0f, 0f, 0f);
        if (spec.Key.Sign.Length == 0 || a.Custom3.Length < 4 * a.Core.Positions.Length) return none;
        var (partId, s0, s1, radius) = spec.Anchors.Cartouche;
        var part = spec.Parts.FirstOrDefault(p => p.Id == partId || p.Id.StartsWith(partId + ".", StringComparison.Ordinal)
                                                  || p.Slot == partId);
        if (part?.Part["ctrl"] is not JsonArray ctrl || ctrl.Count < 2) return none;
        // A composed control point is a JsonValue the grammar BUILT from a double (HeldGrammar.Vec rounds doubles), not one
        // parsed from text, and JsonNode's explicit (float) operator asks for a float exactly: it threw "A value of type
        // 'System.Double' cannot be converted to a 'System.Single'" on every sign row once HeldBuilder was real (WEfix3,
        // inserted by SC-WE2; found by the 2026-11-01 review's finish unit). So read the number as the double it is, which
        // also reads a value parsed from JSON text (HeldBuilder's Num reads composed numbers the same way); anything else
        // still throws through GetValue<float>, so a non-number stays a loud capture failure, never a silent zero.
        static float F(JsonNode n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? (float)d : n.GetValue<float>();
        static Vector3 V(JsonNode? n) => n is JsonArray c && c.Count == 3 ? new Vector3(F(c[0]!), F(c[1]!), F(c[2]!)) : Vector3.Zero;
        var a0 = V(ctrl[0]);
        var a1 = V(ctrl[^1]);
        var len = (a1 - a0).Length();
        if (len <= 0f) return none;
        var centre = a0 + (a1 - a0) * (0.5f * (s0 + s1));
        var counts = new Dictionary<byte, int>();
        var pos = a.Core.Positions;
        var near = Enumerable.Range(0, pos.Length).OrderBy(i => (pos[i] - centre).LengthSquared()).Take(24);
        foreach (var i in near)
        {
            var region = a.Custom3[4 * i];
            counts[region] = counts.TryGetValue(region, out var c) ? c + 1 : 1;
        }
        if (counts.Count == 0) return none;
        var idx = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
        return new Vector4(idx, s0 * len, s1 * len, radius);
    }

    /// <summary>
    /// The labelled stand-in (see the file header): spec 5.14.1 steps 1-2 only. Each composed part (the item's own, never
    /// its separate pieces) is parsed by the loaded BodyConfig (its held-only <c>tipSec</c> key removed, as HeldBuilder
    /// removes it before parsing, because a CBS loft carries one superN), every part on the root; the recipe is meshed at
    /// LOD0 on the held cells. Its palette bakes the held roles the way spec 3.7.4 names them: body and hum the material,
    /// trim the material at the palette's trim value, grip and leather the palette's leather, haft its light wood, void
    /// the fixed opening colour; a role outside them is the MISS magenta (D21). No modules, no INK, no finish rewrite.
    /// </summary>
    private BodyArrays StandInHeld(HeldSpec spec, LookContext ctx, List<string> notes)
    {
        var id = "standin." + LookHash.Fnv1a64(spec.CanonicalText).ToString("x16");
        var defs = spec.Parts.Select(p =>
        {
            var q = (JsonObject)p.Part.DeepClone();
            q.Remove("tipSec");
            q["rides"] = BodyRules.RootJoint;
            return BodyRules.ToDef(_cfg.ParsePart(q, id, notes), _ => null);
        }).Select(d => d with { PieceHash = StableSeed.Hash01($"{id}:{d.Id}") }).ToArray();
        var builder = new PieceBuilder(_kit, _palette, PeopleConfigs.Current.Npc.Muted);
        SwatchDef Role(string key)
        {
            string Hex(string m) => _palette.Materials.TryGetValue(m, out var s) ? s.Hex : _palette.Flair.Miss;
            MatClass Mat(string m) => _palette.Materials.TryGetValue(m, out var s) && Enum.TryParse<MatClass>(s.Mat, true, out var c) ? c : MatClass.Matte;
            var material = spec.Key.Material;
            return key switch
            {
                "body" or "hum" => builder.Swatch(key, Hex(material), Mat(material), 0f),
                "trim" => builder.Swatch(key, LookColor.FromHex(Hex(material)).ScaleValue(_palette.TrimValue).ToHex(), Mat(material), 0f),
                "grip" or "leather" => builder.Swatch(key, Hex("leather"), Mat("leather"), 0f),
                "haft" => builder.Swatch(key, Hex("wood_light"), Mat("wood_light"), 0f),
                "void" => builder.Swatch(key, _palette.Void, MatClass.Matte, 0f),
                _ => builder.Swatch(key, _palette.Flair.Miss, MatClass.Matte, 0f),
            };
        }
        var palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal);
        foreach (var p in spec.Parts)
            if (p.Part["swatch"]?.GetValue<string>() is { } sw && !palette.ContainsKey(sw)) palette[sw] = Role(sw);
        palette[PieceBuilder.MissSwatch] = builder.Swatch(PieceBuilder.MissSwatch, _palette.Flair.Miss, MatClass.Matte, 0f);
        var r = new BodyRecipe
        {
            EnemyId = id, Plan = "biped", Units = "H", Unit = 1f, VisualSize = 1f, HurtboxRadius = 0.2f, Tier = spec.Key.Tier,
            Category = "held", Rim = 0f, Parts = defs, Palette = palette,
            PieceCells = ctx.Weapons.Cells.Select(c => (float)c).ToArray(),
        };
        r.Hash = r.ComputeHash();
        return BodyMesher.Build(r, _cfg, 0, _par);
    }

    // =================================================================================================================
    // MOD-1 (PLAN_DELTA rev 3 row MOD-1): the shipped catalogue -- the HELD half (weapons, the shield, tools; the
    // armor partial's CatalogWornFigures is the worn half: armour and accessories). Every shipped item drawn from
    // its JSON fields alone, through the SAME functions the game and IT2's/the provenance goldens read (GameLook's
    // sibling for held items, WeaponModelLook; HeldGrammar's composer; the slice-held set's own CaptureSliceItem),
    // never a second per-item path and never an item id literal (ProvenanceTests.NoPerItemRowsInTheCatalogueCode
    // holds this file and PeopleLab.Armor.cs and tools/people_sheet_items.py to that, by scanning their source text).
    // "A game-path column" (the re-plan): each row also prints the SAME route function read on the context
    // PeopleLibrary.cs builds the game's one LookContext with today (GearPathMode.Legacy, HeldPathMode.Legacy -- see
    // ProvenanceGolden.cs's file header for why that is _ctx itself, read with no Godot-side special case needed).
    // =================================================================================================================

    private const string CatalogHeld = "catalog-held";
    private const string CatalogViewSet = "catalog";
    private const string CatalogOwner = "PeopleLab.Armor.cs + PeopleLab.Weapons.cs (MOD-1)";

    private EquipmentDatabase? _catalogueEquipment;

    /// <summary>
    /// near (slice-held's own 1.6-tile design rung), near_tq, eye8 and game14: the three rungs MOD-1's done-when
    /// names plus CR6's three-quarter row, shared by the worn (PeopleLab.Armor.cs) and held halves of the catalogue
    /// through the "catalog" view set and the worn frame sets (<see cref="CatalogFrames"/>). Height and turntable
    /// distance are unused by the no-frame rig (as PeopleLab.Armor.cs's own ArmorViews cases ignore them too): every
    /// row here is a fixed-distance read, never a turntable.
    /// <para>With no <paramref name="frame"/> (every held item, and the HEAD slot's worn cells) each Eye view reads at
    /// the ordinary first-person EyeHeight, exactly the four views this rig always drew. CT-6: a worn cell's frame row
    /// moves each Eye view's own <see cref="View.EyeY"/> to the row's share of the figure's OWN height
    /// (<paramref name="height"/>, the tallest point the capture draws, the one number the view registry hands a
    /// factory, so a short Arval and a tall Nerrus are each framed on their own body, never on Planoman's), and a
    /// jewellery row adds one <c>close</c> eye view (<see cref="CatalogCloseDist"/>, scaled with the height) at the same eye, where a
    /// ring, an amulet or a bracelet covers enough pixels to be judged. The rungs' distances, lenses and angles never
    /// move: near is still the 1.6-tile design rung, so a framed boot and an unframed helm read at one scale.
    /// <c>near_tq</c> reuses the examination sheet's own three-quarter angle (<see cref="ExamineSides"/>' "tq").</para>
    /// </summary>
    private List<View> CatalogViews(CatalogFrame? frame = null, float height = 0f)
    {
        var eye = VerticalFov(EyeFovH);
        var tq = ExamineSides.First(s => s.Name == "tq").Yaw;
        var eyeY = frame is null ? EyeHeight : frame.EyeShare * height;
        var views = new List<View>
        {
            new("near", 0f, 0f, eye, SliceNearDist, true) { EyeY = eyeY },
            // ItemTwist (CR6): Yaw=tq genuinely orbits the camera for a figure (a worn catalog item); it alone does
            // nothing for a held item (PlaceSliceItem's broadside placement), so ItemTwist carries the SAME angle
            // to the one place that actually turns a standalone item.
            new("near_tq", tq, 0f, eye, SliceNearDist, true) { EyeY = eyeY, ItemTwist = tq },
            new("eye8", 0f, 0f, eye, 8f, true) { EyeY = eyeY },
            new("game14", 20f, -18.3f, 72f, 14f, false),
        };
        if (frame is { Close: true })
            views.Add(new View(CatalogCloseView, 0f, 0f, eye, CatalogCloseDist * height / CatalogCloseRefHeight, true) { EyeY = eyeY });
        return views;
    }

    // =================================================================================================================
    // CT-6 (PLAN_DELTA rev 3 row CT-6; request MG-S2.CT-4-1): THE WORN CATALOGUE'S FRAME RULE. Until CT-6 every worn
    // cell read through the first-person eye rig (or CR6's lowered twin of it for two slots named in a list), so a boot
    // ran off the bottom edge at near and near_tq on every people, the chest items' skirts and faulds did the same,
    // and a ring, an amulet or a bracelet was never legible in any view. Now each worn cell's frame is chosen from its
    // item's own BODY REGION, read from data, never from an item id:
    //   * the region is a VISUAL slot (humanoid-kit.json's visualSlots): an armour slot's own one
    //     (KitCatalog.DefaultSlot: FEET for boots, LEGS for leggings, FOREARMS for gauntlets, TORSO, HEAD), an
    //     accessory's the slot its subtype's piece is authored on (the kit piece, or gear-layers.json's jewellery
    //     family on the layered path: NECK, WRIST, FINGER), so a new subtype on a new piece is framed by its piece's
    //     slot alone;
    //   * each visual slot is one row below: where the eye sits, as a share of the figure's own height, and whether
    //     the region is small enough to need the close view. HEAD keeps the first-person rig unchanged (the helm
    //     already sits at eye height); every other row centres the camera on its region at the same rungs.
    // Each share is its region's middle on the five peoples' rest poses (sole to ankle for FEET, sole to hip for LEGS,
    // knuckles to elbow for FOREARMS, mid-thigh to collar for TORSO, whose items hang faulds and skirts below the hip
    // and pauldrons above the collar: on a Nerrus the two bound it, the layered faulds meeting the bottom edge at
    // near_tq at 0.62 (capB) and the legacy pauldrons the top edge at 0.55 (capC), so TORSO sits midway; the knuckles,
    // the wrist and the collar for the three jewellery slots), a fraction of the body's height so it holds on any body
    // the kit can grow, and it is checked on every capture by the framing gate (PeopleLab.Armor.cs's
    // CatalogFramingGate: the item's own mask touches no frame edge), never assumed.
    // =================================================================================================================

    /// <summary>One worn frame row: the visual slot it frames, the view set it registers under, the eye's height as a
    /// share of the figure's own height, and whether the region takes the close view.</summary>
    private sealed record CatalogFrame(string VisualSlot, string ViewSet, float EyeShare, bool Close);

    /// <summary>The close view's name and distance (CT-6): 0.70 tiles on a body of the reference height (Planoman's
    /// 1.70), scaled with the figure's own height, holds the body's whole width (both hands, about 0.2 tiles either side
    /// of a Planoman's axis at rest) and the error of a share of height inside the frame, so one front view serves a
    /// right-hand ring and a left-wrist bracelet alike, about 1370 px per tile on a Planoman. Scaled, not fixed: a
    /// Nerrus's hands sit 0.27 tiles out and its share of height overshoots by its horns, and capA's fixed 0.70 cut a
    /// Nerrus's ring and bracelet at the frame's edge.</summary>
    private const string CatalogCloseView = "close";
    private const float CatalogCloseDist = 0.70f;
    private const float CatalogCloseRefHeight = 1.70f;

    /// <summary>
    /// The frame rows, one per visual slot of humanoid-kit.json's visualSlots but HEAD (every word a piece can be
    /// authored on, so no worn item falls through to a frame nobody chose; a word with no row is refused by name in
    /// CatalogFrameOf's caller, never framed by a guess). HEAD's cells keep the "catalog" rig.
    /// </summary>
    private static readonly IReadOnlyList<CatalogFrame> CatalogFrames = new CatalogFrame[]
    {
        new("NECK", "catalog-neck", 0.77f, true),
        new("SHOULDERS", "catalog-shoulders", 0.78f, false),
        new("TORSO", "catalog-torso", 0.585f, false),
        new("BACK", "catalog-back", 0.62f, false),
        new("UPPER_ARMS", "catalog-upper-arms", 0.66f, false),
        new("FOREARMS", "catalog-forearms", 0.52f, false),
        new("HANDS", "catalog-hands", 0.46f, false),
        new("WRIST", "catalog-wrist", 0.48f, true),
        new("FINGER", "catalog-finger", 0.44f, true),
        new("WAIST", "catalog-waist", 0.55f, false),
        new("HOLSTER", "catalog-holster", 0.55f, false),
        new("LEGS", "catalog-legs", 0.28f, false),
        new("FEET", "catalog-feet", 0.07f, false),
    };

    /// <summary>The visual slot that keeps the first-person "catalog" rig (the helm's own region sits at eye height).</summary>
    private const string CatalogEyeSlot = "HEAD";

    /// <summary>The worn equip slots (IT2's and the provenance golden's own split): every other slot (a weapon, the
    /// shield or a tool) is held.</summary>
    private static bool IsWornSlot(string slot) => slot is "helmet" or "chestplate" or "gauntlets" or "leggings" or "boots" or "accessory";

    /// <summary>The hand a shipped item is held in (ReferenceMaterialOf's own rule, shared here so the two never
    /// drift): offHand/mainHand name their hand; any other slot (a tool's own slot name: pickaxe, axe, sickle, ...)
    /// is the tool hand. Null for a slot that is neither (a worn slot: IsWornSlot's items never reach this).</summary>
    private static string? HandOf(EquipmentItem item)
        => item.Slot == "offHand" ? "off" : item.Slot == "mainHand" ? "main" : item.ItemType == "tool" ? "tool" : null;

    /// <summary>
    /// MOD-1's shipped catalogue: every item the game can equip, loaded exactly as CombatWorld.Build boots it and as
    /// the Core.Tests provenance goldens read it (items-tools-1, items-smithing-2, then every installed update
    /// through UpdateLoader.LoadAll) -- the one 38-item list (6 armour, 15 weapons, the shield, 13 tools, 3
    /// accessories), never a second, narrower one: PeopleLab.Weapons.cs's own HeldItems() stays the slice-held set's
    /// (its two base files only), unedited, so this new set changes no existing capture.
    /// </summary>
    private EquipmentDatabase CatalogueEquipment()
    {
        if (_catalogueEquipment is not null) return _catalogueEquipment;
        var db = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = Path.Combine(_root, "items.JSON", f);
            if (File.Exists(p)) db.LoadFromFile(p);
            else Warn($"[peoplelab] {CatalogHeld}: {p} is missing; its items cannot be drawn");
        }
        UpdateLoader.LoadAll(_root, db, new SkillDatabase(), new MaterialDatabase(), new RecipeDatabase(), new TitleDatabase());
        return _catalogueEquipment = db;
    }

    private IReadOnlyList<EquipmentItem> CatalogueItems()
        => CatalogueEquipment().Items.Keys.Select(CatalogueEquipment().CreateEquipmentFromId).OfType<EquipmentItem>()
                                .OrderBy(i => i.ItemId, StringComparer.Ordinal).ToList();

    /// <summary>
    /// The held half of MOD-1's catalogue (see the file header): every shipped weapon, the shield and every tool, at
    /// CatalogViews' three rungs, into &lt;shot&gt;/catalog-held/&lt;itemId&gt;/, with stage.json carrying each item's
    /// route provenance (ItemRoute.Chose, on the legacy path) and the game-path column beside its shots. A class
    /// whose composed grammar is not in this tree yet (Grammar 0: legacy-only) is one notice, the same rule for every
    /// item, never a per-item branch.
    /// </summary>
    private async Task<IReadOnlyList<string>> CatalogHeldStage()
    {
        var errors = new List<string>();
        var dir = Path.Combine(_shotDir, CatalogHeld);
        Directory.CreateDirectory(dir);
        var ctx = HeldCtx();
        var legacy = _ctx!;
        // CT-3 (the owner, 2026-12-10: "a POV screenshot for tools/weapons would be nice too, because that is how it
        // actually appears in game too"): the held half adds first person's own frame, each item at its own class's rest
        // (the row's Pose below). Added here, not in CatalogViews: the worn half's figures share those rungs and have no
        // item to frame.
        var views = CatalogViews();
        views.Add(Fp42());
        // CT-4 (PLAN_DELTA row CT-4 as amended 2026-12-10; audit ledger S2-001): this stage has drawn the COMPOSED held
        // path since MOD-1 (HeldCtx: HeldPathMode.Composed; every row through HeldNodeOf, HeldBuilder), and the route and
        // game-path columns are the only reads made on the legacy context. So the held half of CT-4 is labels only: the
        // stage and every row say which held path drew them (heldPath) and with which builder (builder: CaptureSliceItem
        // writes the one HeldNodeOf used; "none" where no mesh was drawn). A legacy default here would empty the
        // catalogue: every row would read Grammar 0 and be skipped below.
        var rec = new JsonObject
        {
            ["set"] = CatalogHeld, ["px"] = Px, ["itemPxW"] = ItemPxW, ["views"] = ViewsJson(views), ["heldPath"] = ctx.HeldPath.ToString(),
        };
        var recRows = new JsonObject();
        rec["rows"] = recRows;
        var items = CatalogueItems().Where(i => !IsWornSlot(i.Slot)).ToList();
        GD.Print($"[peoplelab] {CatalogHeld}: {items.Count} items x {views.Count} views -> {dir}");
        foreach (var item in items)
        {
            var hand = HandOf(item) ?? "main";
            var r = new JsonObject
            {
                ["type"] = item.ItemType, ["subtype"] = item.Subtype, ["slot"] = item.Slot, ["tier"] = Num(item.Tier),
                ["tags"] = new JsonArray(item.Tags.Select(t => (JsonNode?)t).ToArray()),
                // CT-4: the held path that drew the row, and its builder until CaptureSliceItem names the real one.
                ["heldPath"] = ctx.HeldPath.ToString(), ["builder"] = "none",
            };
            recRows[item.ItemId] = r;
            var rowErrors = new JsonArray();
            r["errors"] = rowErrors;

            var routeNotices = new List<string>();
            var route = WeaponModelLook.Route(item, hand, legacy, routeNotices);
            r["route"] = $"{route.Kind} {route.Family}{(route.PoseClass.Length > 0 ? " pose " + route.PoseClass : "")} | {string.Join("; ", route.Chose)}";
            // MOD-1's game-path column: the SAME route, read on the context PeopleLibrary.cs builds the game's looks
            // against today (ProvenanceGolden.cs's file header: GearPathMode.Legacy/HeldPathMode.Legacy, which is
            // exactly _ctx here, since every figure's own path is set only through ComposeLook's WithPaths, never
            // changing _ctx itself).
            r["gamePath"] = route.IsMiss ? "MISS" : "reaches";

            var held = WeaponModelLook.For(item, hand, true, ctx).Held;
            if (held is not { Grammar: > 0 })
            {
                Line(rowErrors, "not composed (Grammar 0: legacy-only, or no held look); the composed catalogue draws no mesh for it");
                foreach (var e in rowErrors) errors.Add($"[peoplelab] {CatalogHeld}: {item.ItemId}: {e}");
                continue;
            }
            SliceRow row;
            HeldSpec spec;
            try
            {
                row = new SliceRow($"catalog.{item.ItemId}", "catalog", HeldGrammar.KeyOf(held, false), ctx.Weapons, 0)
                { Pose = Fp42PoseOf(held.PoseClass, held.AttachLeft, held.Family) };
                spec = ComposeSpec(row.Key, row.Weapons, ctx);
                r["sentence"] = HeldGrammar.Sentence(spec);
            }
            catch (Exception e)
            {
                Line(rowErrors, $"not composed: {e.GetType().Name}: {e.Message}");
                errors.Add($"[peoplelab] {CatalogHeld}: {item.ItemId}: not composed: {e.Message}");
                continue;
            }
            try
            {
                var shots = new JsonArray();
                var proj = new JsonObject();
                // CR6: the catalog's own plain backdrop, never the live gameplay sky/ground slice-held's own strips
                // still draw through (plainBackground defaults false for every other CaptureSliceItem caller). CT-1:
                // the same game-lit backdrop the worn half uses (ColourBackdropEnv), never the mask pass's black.
                await CaptureSliceItem(row, spec, ctx, views, Path.Combine(dir, item.ItemId), shots, proj, rowErrors, r,
                                      plainBackground: true);
                r["shots"] = shots;
                r["proj"] = proj;
                foreach (var e in rowErrors) errors.Add($"[peoplelab] {CatalogHeld}: {item.ItemId}: {e}");
            }
            catch (Exception e)
            {
                Line(rowErrors, $"capture failed: {e}");
                errors.Add($"[peoplelab] {CatalogHeld}: {item.ItemId}: capture failed: {e.Message}");
            }
            if (recRows.Count % 10 == 0) WriteSliceRecord(dir, rec);
        }
        WriteSliceRecord(dir, rec);
        GD.Print($"[peoplelab] {CatalogHeld}: wrote {recRows.Count} items, {errors.Count} error(s)");
        return errors;
    }
}
