using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// CT-7 (review5 PLAN_DELTA row CT-7; audit review6 S5-001 and S1-004): THE SHIPPED ARMOUR, LOADED THE WAY THE LAB'S
/// <c>layers</c> SET LOADS IT, for the reports that until now built only the toy outfits. <see cref="LayeredLooks.Catalog"/>
/// with no argument installs <c>gear-outfits-toy.json</c>, and <see cref="LayeredBench.Catalog"/> installs whatever text it is
/// handed and leaves the shipped files out, so the nothing-floats contact row and the race keep-out check measured a
/// fixture whose templates differ from the shipped ones (the toy has no light or padded chest, no light helm, hands, legs or
/// feet, and its two heavy templates carry other rows: audit GATES.md 1.2). This bench reads what the game reads.
/// <para>WHY THIS LOAD: PeopleConfigs.Load (the library PeopleLab's <c>layers</c> set draws from) loads
/// <c>GearLayersConfig.Load(root)</c> over the content root, which takes gear-layers.json, EVERY shipped
/// <c>gear-outfits-*.json</c> and EVERY shipped <c>gear-fit-*.json</c>, and then <c>GearLayersCatalog.Create</c> against the
/// kit, the detail library and gear-looks.json. The same two calls run here on <see cref="Env.Root"/>, and the load's warning
/// and notices are handed to the caller to print, never swallowed: a load notice is a finding of its own.</para>
/// <para>WHY THIS CHAIN: a cell (one claimed template at one tier on one people) is built as PeopleLab's capture and the
/// headless battery build it, the chain LaneCChestSmokeTests' assembler case drives: D66's preview item on its slot,
/// <c>PlayerLook.For</c> for the people, <c>LayeredMeshing.MeshesOf</c> (each layered asset on the look's OWN finished
/// placement, on the people's own body) and <c>LookAssembler.Assemble</c> at LOD0. A cell is "not built" exactly when that
/// chain throws, so a template that cannot draw (audit S1-002: the light and padded chest's skirt has no sides, so the
/// assembler throws "no mesh was handed in") is reported by the exception the game itself would raise, never by a rule of
/// the bench's own.</para>
/// <para>WHY ONE TEMPLATE PER CELL: each claimed template is worn alone, so the template that cannot build takes no other
/// template's report down with it, and the contact and keep-out numbers belong to the template's own rows. The material is
/// the lab's (<c>PeopleLab.OutfitMaterial</c>): the row's own base material, or steel where the row names the item's.</para>
/// Deterministic: no RNG, no clock; the templates and peoples come in a fixed order.
/// </summary>
internal static class ShippedArmourBench
{
    /// <summary>The five peoples, in the lab lineup's order (Planoman first).</summary>
    public static readonly string[] Peoples = ["planoman", "arval", "nerrus", "solteria", "versyn"];

    /// <summary>The tiers each template is reported at (the row's T1 and T4: the plainest and the most finished).</summary>
    public static readonly int[] Tiers = [1, 4];

    /// <summary>The armour slots in the lab's dressing order (PeopleLab.Armor's LayersSlots), so the report reads head to toe
    /// the way the lab's strips do; a slot a future outfit file claims beyond these comes after them, by its id.</summary>
    private static readonly string[] SlotOrder = ["chestplate", "helmet", "gauntlets", "leggings", "boots"];

    /// <summary>The material the lab paints an outfit whose row names the item's own ("item") in (PeopleLab.Armor's
    /// LayersMaterial).</summary>
    private const string LabMaterial = "steel";

    /// <summary>The shipped layered catalog with the load's warning and every notice of the load and the catalog lint.</summary>
    public static readonly Lazy<(GearLayersCatalog Catalog, string? Warning, IReadOnlyList<string> Notices)> Shipped = new(() =>
    {
        var (config, warning, loaded) = GearLayersConfig.Load(Env.Root);
        Assert.True(config is not null, $"the shipped layered config did not load: {warning}");
        var (catalog, lint) = GearLayersCatalog.Create(config!, PeopleShipped.Catalog.Value, LayeredBench.Details.Value, PeopleShipped.Context.Value.Gear);
        return (catalog, warning, loaded.Concat(lint).ToList());
    });

    /// <summary>Every (slot, outfit) the shipped outfit files claim, head to toe, each slot's outfits by id.</summary>
    public static IReadOnlyList<(string Slot, string Outfit)> Templates(GearLayersCatalog c)
        => c.Config.Outfits
            .OrderBy(kv => Array.IndexOf(SlotOrder, kv.Key) is var i && i >= 0 ? i : SlotOrder.Length)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .SelectMany(kv => kv.Value.Keys.OrderBy(o => o, StringComparer.Ordinal).Select(o => (kv.Key, o)))
            .ToList();

    /// <summary>PeopleLab.OutfitMaterial's rule: the outfit row's own base material, or steel where it names the item's.</summary>
    public static string Material(GearLayersCatalog c, string slot, string outfit)
        => c.Config.Outfits.TryGetValue(slot, out var rows) && rows.TryGetValue(outfit, out var row) && row.BaseMaterial != "item"
            ? row.BaseMaterial : LabMaterial;

    /// <summary>The lab's preview item for one worn slot (PeopleLab.Armor's PreviewItem, D66): the outfit, tier and material
    /// named outright, so no item id draws a variant.</summary>
    public static EquipmentItem Preview(string slot, string outfit, int tier, string material) => new()
    {
        ItemId = $"preview:{slot}:{outfit}:{tier}:{material}", Name = $"Preview {outfit} (T{tier} {material})",
        Tier = tier, Rarity = "common", Slot = slot, Defense = 0, ItemType = "armor", Subtype = outfit, Tags = new List<string>(),
    };

    /// <summary>The shipped context on the layered path over the shipped catalog (the lab's layered figure context).</summary>
    public static LookContext Ctx(GearLayersCatalog c) => LayeredBench.Ctx(c);

    /// <summary>One template worn alone by one people at a tier, composed and finished by PlayerLook.For (Core only).</summary>
    public static LookRecipe Compose(GearLayersCatalog c, string slot, string outfit, int tier, string race)
    {
        var eq = new EquipmentManager();
        eq.Slots[slot] = Preview(slot, outfit, tier, Material(c, slot, outfit));
        return PlayerLook.For(eq, new PlayerLookState(null, race), Ctx(c));
    }

    /// <summary>One built mesh's recipe: the look piece it was built for, its recipe (the mesher's MASS field reads it) and
    /// whether it is an edge-module piece (D177: a kit along an exposed edge, never the asset's own body).</summary>
    public sealed record Drawn(LookPiece Piece, BodyRecipe Recipe, bool EdgeModule);

    /// <summary>One cell as the lab's chain left it: the look (null when composing threw), the recipes of every mesh it
    /// handed the assembler (empty when the chain threw; the meshes themselves are let go, so 110 cells never hold 110
    /// figures' vertex arrays at once), the chain's notices, and the exception that stopped it (null: built).</summary>
    public sealed record Cell(string Slot, string Outfit, int Tier, string Race, LookRecipe? Look, IReadOnlyList<Drawn> Meshes,
                              IReadOnlyList<string> Notices, Exception? Error)
    {
        public string Label => $"{Race} T{Tier} {Slot}.{Outfit}";

        /// <summary>
        /// Row FX-1 (audit S1-002, S1-003): every look piece the look WEARS whose meshes, handed to the assembler, hold no
        /// LOD0 vertex at all (a piece with no mesh handed in counts too), by key "pieceId@material". Measured on the
        /// meshes BEFORE the assembler runs, so a cell the assembler then refuses still says which piece was empty. A
        /// paint piece is left out, exactly as LookAssembler.InLookOrder leaves it out: it meshes nothing by design (row
        /// W3, the base suit painted on the body). WHY A RULE OF ITS OWN: an empty piece is a piece the player cannot
        /// see, and LaneCChestSmokeTests used to excuse one as "a trait of the headless harness"; here it is a finding,
        /// whether or not the assembler happens to throw for it.
        /// </summary>
        public IReadOnlyList<string> Empty { get; init; } = [];

        /// <summary>The exception as one line: its type and message (the inner one's too), as the report prints it.</summary>
        public string ErrorText => Error is null ? "" : string.Join(" <- ", Chain(Error).Select(e => $"{e.GetType().Name}: {e.Message}"));

        private static IEnumerable<Exception> Chain(Exception e)
        {
            for (var x = e; x is not null; x = x.InnerException) yield return x;
        }
    }

    /// <summary>The assembler of the lab's chain over a catalog (one thread per cell: the cells themselves run in parallel).</summary>
    private static LookAssembler Assembler(GearLayersCatalog c)
        => new(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted,
               Ctx(c).Gear.SlotCodes, new ParallelOptions { MaxDegreeOfParallelism = 1 })
        { Details = LayeredBench.Details.Value, Layers = c.Config };

    private static readonly ConcurrentDictionary<(string, string, int, string), Cell> Cells = new();

    /// <summary>
    /// One cell built through the lab's chain (PlayerLook.For, LayeredMeshing.MeshesOf at LOD0-2, LookAssembler.Assemble at
    /// LOD0), once per test run: both reports read the same build, so the keep-out report says "not built" for exactly the
    /// cells the contact report does. Any exception the chain raises is caught and carried, never rethrown: the reports
    /// REPORT (row CT-7), and one template that cannot build must not hide every other template's numbers.
    /// </summary>
    public static Cell Build(GearLayersCatalog c, string slot, string outfit, int tier, string race)
        => Cells.GetOrAdd((slot, outfit, tier, race), key => Run(c, slot, outfit, tier, race, () => Compose(c, slot, outfit, tier, race)));

    /// <summary>
    /// Row FX-1: one SHIPPED ITEM (from the game's own equipment files, <see cref="Item"/>) worn alone in its slot by one
    /// people, through the same chain as <see cref="Build"/>: the cell the game itself draws when that item is equipped
    /// (audit S1-002: the shipped leather_tunic, which routes to chestplate.light, threw on the layered path). Its
    /// <see cref="Cell.Outfit"/> is the item id, its tier the item's own. Not cached: an item cell is built once by the
    /// one test that asks for it.
    /// </summary>
    public static Cell BuildItem(GearLayersCatalog c, string slot, string itemId, string race)
    {
        var item = Item(itemId);
        return Run(c, slot, itemId, (int)Math.Round(item.Tier), race, () =>
        {
            var eq = new EquipmentManager();
            eq.Slots[slot] = item;
            return PlayerLook.For(eq, new PlayerLookState(null, race), Ctx(c));
        });
    }

    /// <summary>
    /// THE CHAIN, uncached (row FX-1): compose, mesh every layered asset on the look's own placement, measure which worn
    /// pieces came out empty (<see cref="Cell.Empty"/>), then assemble at LOD0. <see cref="Build"/> caches it per cell of
    /// the shipped catalog; a test over a PLANTED catalog (a row edited to break on purpose) calls this directly, so a
    /// planted build can never be served from, or poison, the shipped cache (whose key carries no catalog).
    /// </summary>
    public static Cell Run(GearLayersCatalog c, string slot, string outfit, int tier, string race, Func<LookRecipe> compose)
    {
        LookRecipe? look = null;
        var notices = new List<string>();
        var empty = new List<string>();
        try
        {
            look = compose();
            var asm = Assembler(c);
            var formed = LayeredMeshing.MeshesOf(look, asm, PeopleShipped.Builder.Value, PeopleShipped.Kit.Value, c, LayeredBench.Details.Value,
                                                 null, notices, out var assets);
            var baseMesh = asm.MeshBase(PeopleShipped.Kit.Value, look.Race, look.Build, look.Head);
            // Row FX-1: THE DRAWN SURFACE, as the lab (PeopleLab.Armor's BuildLayeredFresh) and the headless battery draw it:
            // every layer its kind row puts on the conformal path is given its visible surface cut from this base body's own
            // mesh (LookAssembler.Conformal, row W2) between meshing and assembly. Without this step the chain assembled the
            // formed (lattice) solids, which is not what the game draws: a belt band built at its row's width since W2 (thinner
            // than the lattice) has an EMPTY formed solid on Planoman and Nerrus and a full conformal surface, so the empty-
            // piece rule would have read a drawn belt as missing. A conformal piece keeps its formed piece's recipe (the
            // logical layer the contact and keep-out reports read), so the Drawn records below are unchanged by this step.
            var meshes = asm.Conformal(look, baseMesh, formed, PeopleShipped.Kit.Value, c, notices);
            empty.AddRange(EmptyPieces(look, meshes));
            var arrays = asm.Assemble(look, baseMesh, meshes, 0);
            if (arrays.Positions.Length == 0) throw new InvalidOperationException("LookAssembler.Assemble produced an empty mesh");
            var drawn = meshes.Select(m => new Drawn(m.Piece, m.Recipe, m.Layered?.EdgeModuleOf is not null)).ToList();
            return new Cell(slot, outfit, tier, race, look, drawn, notices, null) { Empty = empty };
        }
        catch (Exception e)
        {
            return new Cell(slot, outfit, tier, race, look, [], notices, e) { Empty = empty };
        }
    }

    /// <summary>
    /// The worn look pieces no handed-in mesh draws (<see cref="Cell.Empty"/>): for every piece of the look but a paint
    /// layer's, the meshes built for it (matched by the look piece itself, so an edge-module mesh counts for the piece it
    /// dresses) must hold at least one LOD0 vertex between them.
    /// </summary>
    public static IReadOnlyList<string> EmptyPieces(LookRecipe look, IReadOnlyList<PieceMesh> meshes)
    {
        var verts = new Dictionary<string, int>(StringComparer.Ordinal);
        static string Key(LookPiece p) => $"{p.PieceId}@{p.Material}";
        foreach (var m in meshes)
            verts[Key(m.Piece)] = verts.GetValueOrDefault(Key(m.Piece)) + (m.Lods.Length > 0 ? m.Lods[0]?.Positions.Length ?? 0 : 0);
        return look.Pieces.Where(p => !(p.Source?.Instance is { } inst && StrataPlacer.IsPaint(inst)))
                          .Where(p => verts.GetValueOrDefault(Key(p)) == 0)
                          .Select(Key).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The game's own equipment files (CombatWorld boots exactly these two, as the headless battery's
    /// PlanomanLooks loads them), read once.</summary>
    private static readonly Lazy<EquipmentDatabase> Equipment = new(() =>
    {
        var db = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = Path.Combine(Env.Root, "items.JSON", f);
            if (File.Exists(p)) db.LoadFromFile(p);
        }
        return db;
    });

    /// <summary>A shipped item by id, as the game creates it from its equipment files; an id the files do not hold fails
    /// the test that asked (never a preview stand-in).</summary>
    public static EquipmentItem Item(string id)
        => Equipment.Value.CreateEquipmentFromId(id) ?? throw new InvalidOperationException($"'{id}' is not in the game's equipment files");

    /// <summary>Every cell of the shipped templates x <see cref="Tiers"/> x <see cref="Peoples"/>, in report order (template,
    /// then tier, then people), built in parallel (each cell on one thread; the cache makes a second report free).</summary>
    public static IReadOnlyList<Cell> All(GearLayersCatalog c)
    {
        var keys = Templates(c).SelectMany(t => Tiers.SelectMany(tier => Peoples.Select(race => (t.Slot, t.Outfit, tier, race)))).ToList();
        var cells = new Cell[keys.Count];
        Parallel.For(0, keys.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 },
                     i => cells[i] = Build(c, keys[i].Slot, keys[i].Outfit, keys[i].tier, keys[i].race));
        return cells;
    }

    /// <summary>
    /// The path and seat <paramref name="a"/> is built on, read as LayerBuilder's own Build reads it: its kind's row
    /// (<see cref="LayerBuilder.RouteOf"/>, gear-layers.json kinds.&lt;kind&gt;.path and .seat), then the asset's own
    /// <c>seat</c> override when it names a seat of that row's path (row W8b; a word that is not is ignored there with a
    /// notice, so it is ignored here). Null when the kind has no route (<paramref name="miss"/> says why). WHY A READ OF
    /// THE ROW: which builder a kind takes is data (row W2), so the reports ask the row, never the kind word.
    /// </summary>
    public static LayerBuilder.KindRoute? RouteOf(LayerInstance a, GearLayersConfig cfg, out string? miss)
    {
        var route = LayerBuilder.RouteOf(a.Kind, cfg, out miss);
        if (route is { } r && a.Params["seat"] is JsonValue v && v.TryGetValue<string>(out var word)
            && LayerBuilder.PathSeats.TryGetValue(r.Path, out var seats) && seats.Contains(word, StringComparer.Ordinal))
            return r with { Seat = word };
        return route;
    }

    /// <summary>
    /// Whether the race keep-outs CUT <paramref name="a"/>'s coverage where the game draws it, and the reading that says
    /// so (review rv-S2.CT-7, its one major finding: the keep-out report recomputed the cut for every kind, so a kind no
    /// builder cuts read "0 covered after it" while its drawn mesh still lay over the feature). The cut is
    /// <c>LayerKeepOuts.Trim</c>, and the game makes it in exactly three homes, all of them on a route:
    /// <list type="bullet">
    /// <item>the CONFORMAL path, every seat: LayerBuilder.LoftShell trims each loft part it shells, and it is reached by
    /// the cover and region seats (Conformal), the head-shell seats (HeadShell shells its non-host parts through
    /// Conformal) and the ring seat (Band); the visible surface the conformal emitter cuts reads the same trim
    /// (ConformalLayer.TrimmedCover);</item>
    /// <item>the PAINT path in stratum <c>under</c>: LookAssembler.SuitPaintOf paints the base body inside the trimmed
    /// coverage;</item>
    /// <item>nowhere else: the echo path (Lames, Hang, Apron) and the ribbon path (Strap) build no keep-out trim, so a lame
    /// stack, a hang or a strap over a feature covers it as composed.</item>
    /// </list>
    /// </summary>
    public static (bool Cut, string Why) CutOf(LayerInstance a, GearLayersConfig cfg)
        => RouteOf(a, cfg, out var miss) switch
        {
            null => (false, $"its kind has no route ({miss}), so no builder cuts it"),
            { Path: "conformal" } r => (true, $"conformal/{r.Seat}: LayerBuilder.LoftShell cuts it"),
            { Path: "paint" } r when a.Stratum == "under" => (true, $"paint/{r.Seat} under: LookAssembler.SuitPaintOf cuts it"),
            { } r => (false, $"{r.Path}/{r.Seat}: its builder does not cut this kind"),
        };

    /// <summary>The chain notices of a cell, each once, in the order the chain raised them, as indented report lines under
    /// the cell's own line (review rv-S2.CT-7: a notice is a finding of its own, so it is printed, never only counted).</summary>
    public static string NoticeLines(Cell cell, string tag)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var n in cell.Notices.Distinct(StringComparer.Ordinal)) sb.Append($"[{tag}]     notice: {n}\n");
        return sb.ToString();
    }

    /// <summary>The templates none of whose drawn pieces a report read, across every built cell (review rv-S2.CT-7: a
    /// template that builds but is read by nothing is named in the summary, never counted as measured).</summary>
    public static List<string> Unread(IReadOnlyList<ShippedArmourBench.Cell> cells, IReadOnlyList<int> read)
        => cells.Select((c, i) => (c, i)).Where(x => x.c.Error is null).GroupBy(x => $"{x.c.Slot}.{x.c.Outfit}")
                .Where(g => g.Sum(x => read[x.i]) == 0).Select(g => g.Key).ToList();

    /// <summary>The report's file, when <c>CT7_REPORT</c> names a folder (the checkpoint's logs); the output helper always
    /// carries the same text.</summary>
    public static void Save(string name, string text)
    {
        var dir = System.Environment.GetEnvironmentVariable("CT7_REPORT");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name), text);
    }
}
