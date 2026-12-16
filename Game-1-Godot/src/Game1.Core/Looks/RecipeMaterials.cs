using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

/// <summary>One content material's palette row (material-palette.json <c>recipeMaterials.rows</c>, F7): the swatch its
/// colour draws (a key of the palette's <c>materials</c>), the finish it takes (a named finish or a class word) and the
/// colour its wear turns (the tarnish term's colour, PROPOSAL 4.5). Keyed by the MATERIAL, never by an item.</summary>
public sealed record MaterialRow(string MaterialId, string Swatch, string Finish, string Tarnish);

/// <summary>
/// The <c>recipeMaterials</c> block of material-palette.json (F7): the rows, the field fallback and the tier defaults.
/// Parsed here, by the one reader of the block, with the people configs' reader rules (a wrong type throws naming the
/// key path; an unknown key is one notice; prose keys are silent), so the palette's own parser only has to know the
/// block's name. Bound to the content and the rest of the palette by <see cref="RecipeMaterials"/>, never here.
/// </summary>
public sealed class RecipeMaterialsConfig
{
    /// <summary>The block's key in material-palette.json.</summary>
    public const string Block = "recipeMaterials";

    public required IReadOnlyDictionary<string, MaterialRow> Rows { get; init; }
    /// <summary>The roles, in order, whose top input gives an item its main colour when no input takes the field.</summary>
    public required IReadOnlyList<string> FieldFallback { get; init; }
    /// <summary>Tier 1..4 to the content material an item with no usable recipe is drawn in.</summary>
    public required IReadOnlyDictionary<int, string> TierDefaults { get; init; }
    /// <summary>Unknown keys, one line each, in file order.</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();

    /// <summary>The block as the build embedded the palette (F0): the fallback when the content root's file is missing
    /// or broken, so a missing file draws exactly what the shipped one does. Throws only for a defect of the BUILD.</summary>
    public static RecipeMaterialsConfig BuiltIn => EmbeddedCopy.Value;

    private static readonly Lazy<RecipeMaterialsConfig> EmbeddedCopy =
        new(() => LookConfigFile.ParseEmbedded(MaterialPaletteConfig.FileName, Parse));

    /// <summary>&lt;contentRoot&gt;/Definitions.JSON/material-palette.json's block. Never throws, never null: on any
    /// failure <see cref="BuiltIn"/> plus one warning (the people configs' load posture, LookConfigFile.Load).</summary>
    public static (RecipeMaterialsConfig Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
        => LookConfigFile.Load(contentRoot, MaterialPaletteConfig.FileName, "material palette (recipeMaterials)",
                               () => BuiltIn, Parse, c => c.Notices);

    /// <summary>
    /// Reads the block out of the WHOLE palette text. Every other key of the file is the palette parser's and is not
    /// looked at here, so this reader can never disagree with that one about them. The block is required: a palette
    /// without it would leave every item to the tier defaults with no row to say so, which is the silent plausible
    /// default the build refuses (D21), so its absence throws like a wrong type.
    /// </summary>
    public static RecipeMaterialsConfig Parse(string json)
    {
        var r = new LookConfigReader(MaterialPaletteConfig.FileName);
        var root = r.Root(json);
        var block = r.Obj(r.Required(root, Block, ""), Block);
        r.OnlyKnown(block, Block, "rows", "fieldFallback", "tierDefaults");
        var rowsPath = Block + ".rows";
        var rows = r.Map(r.Required(block, "rows", Block), rowsPath, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "swatch", "finish", "tarnish");
            return new MaterialRow(ep[(rowsPath.Length + 1)..], r.Str(r.Required(o, "swatch", ep), ep + ".swatch"),
                                   r.Str(r.Required(o, "finish", ep), ep + ".finish"),
                                   r.Hex(r.Required(o, "tarnish", ep), ep + ".tarnish"));
        });
        var fallback = r.StrList(r.Required(block, "fieldFallback", Block), Block + ".fieldFallback");
        var tierPath = Block + ".tierDefaults";
        var tiers = new SortedDictionary<int, string>();
        foreach (var (key, node) in r.Entries(r.Obj(r.Required(block, "tierDefaults", Block), tierPath)))
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var tier) || tier < 1 || tier > 4)
                throw r.Bad(tierPath + "." + key, "a tier key 1..4", node);
            tiers[tier] = r.Str(node, tierPath + "." + key);
        }
        for (var t = 1; t <= 4; t++)
            if (!tiers.ContainsKey(t)) throw r.Bad(tierPath + "." + t.ToString(CultureInfo.InvariantCulture), "a material for every tier 1..4", null);
        return new RecipeMaterialsConfig { Rows = rows, FieldFallback = fallback, TierDefaults = tiers, Notices = r.Notices.ToArray() };
    }
}

/// <summary>One input of an item, read from its recipe (or an invented item's placement): the material's own category,
/// tier and tags (the content's, read only), the summed quantity, the colour role the palette's categoryRoles gives it
/// (null: the category routes to no role), and its palette row's swatch, finish and tarnish.</summary>
public sealed record ItemMaterial(string MaterialId, string Category, double Tier, IReadOnlyList<string> Tags, double Quantity,
                                  string? Role, string Swatch, string Finish, string Tarnish);

/// <summary>
/// What an item is made of (F7). <see cref="Inputs"/> are grouped by category (ordinal) and ranked by quantity within
/// each (ties: the ordinal-smaller materialId), the row's "ranked by quantity within each category". A ROLE's top input
/// is ranked by quantity across every category that routes to it (<see cref="TopOf"/>): one role can come from two
/// categories (gem: an elemental, or a monster_drop tagged ancient), and the material that role is mostly made of must
/// win it, never the category whose name sorts first. <see cref="Field"/> is the item's main material: the top input of
/// the field role, else of the first role of <see cref="RecipeMaterialsConfig.FieldFallback"/> an input takes, else the
/// tier default (<see cref="FromTierDefault"/>).
/// </summary>
public sealed record ItemMaterials(string Source, IReadOnlyList<ItemMaterial> Inputs, ItemMaterial Field, bool FromTierDefault,
                                   IReadOnlyList<string> Notices)
{
    /// <summary>The palette key the item's main colour draws: the field's swatch.</summary>
    public string Swatch => Field.Swatch;

    /// <summary>The inputs of one category, best first.</summary>
    public IEnumerable<ItemMaterial> InCategory(string category) => Inputs.Where(i => i.Category == category);

    /// <summary>The top input of a colour role (<see cref="TopOf"/>), or null when no input takes it.</summary>
    public ItemMaterial? Top(string role) => TopOf(Inputs, role);

    /// <summary>Every role an input takes, to its top input, in the order the ranked inputs first reach it.</summary>
    public IReadOnlyList<(string Role, ItemMaterial Material)> Roles
        => Inputs.Where(i => i.Role is not null).Select(i => i.Role!).Distinct(StringComparer.Ordinal)
                 .Select(r => (r, TopOf(Inputs, r)!)).ToList();

    /// <summary>The input of <paramref name="ranked"/> (category-grouped, as <see cref="Inputs"/> are) that a role is
    /// mostly made of: the most quantity across every category routed to the role. The sort is stable, so a tie keeps
    /// the ranked order (the ordinal-smaller category, then the ordinal-smaller materialId): deterministic, never load
    /// order.</summary>
    public static ItemMaterial? TopOf(IEnumerable<ItemMaterial> ranked, string role)
        => ranked.Where(i => i.Role == role).OrderByDescending(i => i.Quantity).FirstOrDefault();
}

/// <summary>
/// F7 (PLAN_DELTA rev 3, section 3): an item's materials from its RECIPE, never from its id. The content has no
/// material field on an item, and an itemId names a material only when its author happened to start it with one
/// (<c>iron_boots</c> does; <c>composite_longbow</c> and <c>fire_crystal_staff</c> do not, and gear-looks.json's
/// id-keyed overrides were the patch over that). The recipe is the content's own statement of what the item is made
/// of: each input's material carries a category, a tier and tags (items.JSON, read only), the palette's categoryRoles
/// turn those into a colour role (a metal the field, a wood the haft, a monster_drop by its tag: leather the strap,
/// carapace the second plate, fang a spike) and the material's palette row gives its swatch, finish and tarnish.
/// An invented item's placed materials read through <see cref="ForPlaced"/> exactly as a recipe's inputs do, and an
/// invention injected as a recipe into the recipes THIS reader was built over reads through <see cref="For"/>. What
/// holds in the game today (request F7-2): the look context is built ONCE, at load, over a fresh RecipeDatabase
/// (PeopleLibrary), while the crafting screen's InventedRecipeStore injects into CombatWorld.RecipeDb, which the look
/// never reads, and nothing calls ForPlaced yet; so an invented item has no hint and is drawn in its tier default
/// (with its one notice) until the runtime wiring lands.
///
/// The ONE place an item's id is read is the join to its recipe (a recipe's outputId is the item's id: the content's
/// only link between the two). Nothing is keyed on an item, no id is split into words, and no tag is added.
///
/// Built once per session (it binds the palette's category table to the content first, request F3-5: a misspelt
/// category row throws here, at load, naming the row) and pure after: the same item always reads the same materials.
/// </summary>
public sealed class RecipeMaterials
{
    private readonly Dictionary<string, Recipe> _byOutput = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MaterialDefinition> _materials = new(StringComparer.Ordinal);
    private readonly MaterialPaletteConfig _palette;
    private readonly RecipeMaterialsConfig _config;
    private readonly HashSet<string> _finishWords;

    /// <summary>
    /// Binds the recipes, the content's materials, the palette and the block. Throws InvalidDataException (from
    /// <see cref="MaterialPaletteConfig.BindCategories"/>) when a categoryRoles row names a category or tag no shipped
    /// material has: that row would route nothing, silently, for ever. Every other defect is one line in
    /// <see cref="LoadNotices"/>: a content material of a routed category with no row (it draws 'unknown'), a row for a
    /// material the content does not have, a row whose swatch or finish is not a key of the palette, a field-fallback
    /// role the palette does not define, a tier default with no row, and the content categories no row routes.
    /// </summary>
    public RecipeMaterials(RecipeDatabase recipes, IEnumerable<MaterialDefinition> materials, MaterialPaletteConfig palette,
                           RecipeMaterialsConfig config)
    {
        ArgumentNullException.ThrowIfNull(recipes);
        ArgumentNullException.ThrowIfNull(materials);
        _palette = palette ?? throw new ArgumentNullException(nameof(palette));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        foreach (var m in materials) _materials[m.MaterialId] = m;

        var notices = new List<string>();
        UnroutedCategories = palette.BindCategories(_materials.Values);

        // Recipes are walked in ordinal RecipeId order and the FIRST one for an output wins (MaterialHints' rule), so a
        // second recipe for one output can never make an item's materials depend on load order.
        foreach (var recipe in recipes.Recipes.Values.OrderBy(x => x.RecipeId, StringComparer.Ordinal))
            if (recipe.OutputId.Length > 0 && !recipe.IsEnchantment) _byOutput.TryAdd(recipe.OutputId, recipe);

        _finishWords = palette.Finishes.Keys.Concat(palette.Materials.Values.Select(m => m.Mat)).ToHashSet(StringComparer.Ordinal);
        var routed = palette.CategoryRoles.Select(c => c.Category).ToHashSet(StringComparer.Ordinal);
        foreach (var m in _materials.Values.Where(m => routed.Contains(m.Category)).OrderBy(m => m.MaterialId, StringComparer.Ordinal))
            if (!config.Rows.ContainsKey(m.MaterialId))
                notices.Add($"[looks] recipe materials: the {m.Category} material '{m.MaterialId}' has no recipeMaterials row; an item made of it draws 'unknown'");
        foreach (var row in config.Rows.Values)
        {
            if (!_materials.ContainsKey(row.MaterialId))
                notices.Add($"[looks] recipe materials: recipeMaterials.rows.{row.MaterialId} names a material the content does not have");
            if (!palette.Materials.ContainsKey(row.Swatch))
                notices.Add($"[looks] recipe materials: recipeMaterials.rows.{row.MaterialId}.swatch '{row.Swatch}' is not a materials key; it draws 'unknown'");
            if (!_finishWords.Contains(row.Finish))
                notices.Add($"[looks] recipe materials: recipeMaterials.rows.{row.MaterialId}.finish '{row.Finish}' is neither a named finish nor a class word");
        }
        foreach (var role in config.FieldFallback.Where(x => !palette.Roles.ContainsKey(x)))
            notices.Add($"[looks] recipe materials: recipeMaterials.fieldFallback names '{role}', which is not a colour role of 'roles'");
        foreach (var (tier, id) in config.TierDefaults)
            if (!config.Rows.ContainsKey(id) || !_materials.ContainsKey(id))
                notices.Add($"[looks] recipe materials: recipeMaterials.tierDefaults.{tier.ToString(CultureInfo.InvariantCulture)} '{id}' is not a content material with a row");
        LoadNotices = notices;
    }

    /// <summary>The binding's defects (see the constructor), for the caller to print once. Empty for the shipped content
    /// (RecipeMaterialsTests holds it), so any line here is a real miss.</summary>
    public IReadOnlyList<string> LoadNotices { get; }

    /// <summary>The content categories no categoryRoles row routes (BindCategories' answer: the stations, devices and
    /// consumables, which are no gear input). Not a defect: the caller prints it once (request F3-5), so a new category
    /// that SHOULD colour something is seen the first time it ships.</summary>
    public IReadOnlyList<string> UnroutedCategories { get; }

    /// <summary>The one line a caller prints for <see cref="UnroutedCategories"/>, or null when every category routes.</summary>
    public string? UnroutedLine => UnroutedCategories.Count == 0 ? null
        : $"[looks] recipe materials: the content categories {string.Join(", ", UnroutedCategories)} route to no colour role " +
          "(categoryRoles has no row for them); an input of one takes no role";

    /// <summary>
    /// The session's reader from &lt;contentRoot&gt;: the palette block (<see cref="RecipeMaterialsConfig.Load"/>) and the
    /// content's materials (the base files plus every installed update's, as the game boots them, read only) over the
    /// caller's recipes. The reader sees exactly the recipes it is given, at the moment it is built: the callers give the
    /// base and update recipes, and an invention injected later is not among them (request F7-2). Returns the load
    /// warning, the block's notices and the binding's
    /// defects with it, never logs (spec 4.6); <see cref="UnroutedCategories"/> is not a defect and is left for the caller
    /// to print once, so a context whose load must be silent on the shipped content (LookTestKit.Make) stays silent.
    /// </summary>
    public static (RecipeMaterials Materials, IReadOnlyList<string> Notices) Build(RecipeDatabase recipes, string contentRoot,
                                                                                  MaterialPaletteConfig palette)
    {
        var (config, warning, notices) = RecipeMaterialsConfig.Load(contentRoot);
        var db = new MaterialDatabase();
        db.LoadFromFiles(contentRoot);
        // The installed updates' materials too, the way both callers load the updates' recipes (UpdateLoader.LoadAll, as
        // CombatWorld boots): otherwise an input an update ships would read as "not a content material" and say nothing
        // about the look. The other databases are throwaways; only the materials are kept.
        UpdateLoader.LoadAll(contentRoot, new EquipmentDatabase(), new SkillDatabase(), db, new RecipeDatabase(), new TitleDatabase());
        var reader = new RecipeMaterials(recipes, db.Materials.Values, palette, config);
        var all = new List<string>();
        if (warning is not null) all.Add(warning);
        all.AddRange(notices);
        all.AddRange(reader.LoadNotices);
        return (reader, all);
    }

    /// <summary>
    /// The item's materials: its recipe's inputs (joined by the recipe's outputId, the one read of the item's id);
    /// with no recipe, its tier's default material and ONE notice.
    /// </summary>
    public ItemMaterials For(EquipmentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_byOutput.TryGetValue(item.ItemId, out var recipe))
            return Resolve("recipe " + recipe.RecipeId, recipe.Inputs as JsonArray ?? new JsonArray(), item.Tier, item.ItemId);
        var notices = new List<string>();
        var field = TierDefault(item.Tier, item.ItemId, "has no recipe", notices);
        return new ItemMaterials("tier default", Array.Empty<ItemMaterial>(), field, true, notices);
    }

    /// <summary>An invented item's materials before it has a recipe: the placed materials (<c>{materialId, quantity}</c>
    /// objects, the recipe inputs' own shape), read exactly as a recipe's inputs are, so an invention and a hand-written
    /// item made of the same materials read the same.</summary>
    public ItemMaterials ForPlaced(JsonArray placed, double tier, string who)
    {
        ArgumentNullException.ThrowIfNull(placed);
        return Resolve("placed", placed, tier, who);
    }

    /// <summary>Every recipe output to its main colour's palette key: the shape of the look context's material hints
    /// (D56's recipe route), built by this reader's rules instead of the largest sum across every category. An output
    /// whose inputs take no colour role has no hint, so the look falls to the ITEM's own tier default (the hint has no
    /// tier to choose by), with its one notice.</summary>
    public IReadOnlyDictionary<string, string> Hints()
    {
        var hints = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (output, recipe) in _byOutput)
        {
            var m = Resolve("recipe " + recipe.RecipeId, recipe.Inputs as JsonArray ?? new JsonArray(), 1, output);
            if (!m.FromTierDefault) hints[output] = m.Swatch;
        }
        return hints;
    }

    private ItemMaterials Resolve(string source, JsonArray inputs, double tier, string who)
    {
        var notices = new List<string>();
        var sums = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var input in inputs.OfType<JsonObject>())
        {
            var id = J.Str(input, "materialId");
            if (id.Length == 0) continue;
            var qty = J.AsNum(input["quantity"]) ?? 0;
            sums[id] = sums.GetValueOrDefault(id) + qty;
        }

        var list = new List<ItemMaterial>();
        foreach (var (id, qty) in sums)
        {
            if (!_materials.TryGetValue(id, out var def))
            {
                notices.Add($"[looks] {who}: input '{id}' is not a content material; it says nothing about the look");
                continue;
            }
            var tags = def.Tags is JsonArray a ? a.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null)
                                                  .Where(s => s is not null).Select(s => s!).ToArray()
                                               : Array.Empty<string>();
            var role = _palette.RoleOfMaterial(def.Category, tags);
            if (role is null && _palette.CategoryRoles.Any(c => c.Category == def.Category))
                notices.Add($"[looks] {who}: the {def.Category} input '{id}' carries no tag its categoryRoles row routes; it takes no role");
            list.Add(Material(def, tags, qty, role, who, notices));
        }
        var ranked = list.OrderBy(m => m.Category, StringComparer.Ordinal)
                         .ThenByDescending(m => m.Quantity)
                         .ThenBy(m => m.MaterialId, StringComparer.Ordinal)
                         .ToList();

        var field = ItemMaterials.TopOf(ranked, "field");
        foreach (var role in _config.FieldFallback)
        {
            if (field is not null) break;
            field = ItemMaterials.TopOf(ranked, role);
        }
        var fromDefault = field is null;
        field ??= TierDefault(tier, who, "has no input that takes a colour role", notices);
        return new ItemMaterials(source, ranked, field, fromDefault, notices);
    }

    /// <summary>A tier's default material and the swatch its row draws ('unknown' for a default with no usable row): the
    /// one rule for an item no recipe speaks for, shared by <see cref="For"/> and GearLook's no-hint route. A fractional
    /// or out-of-range tier takes clamp(floor(tier), 1, 4), as GearLook's step does.</summary>
    public static (int Step, string MaterialId, string Swatch) TierDefault(RecipeMaterialsConfig config, MaterialPaletteConfig palette, double tier)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(palette);
        var step = double.IsFinite(tier) ? (int)Math.Clamp(Math.Floor(tier), 1, 4) : 1;
        var id = config.TierDefaults[step];
        var swatch = config.Rows.TryGetValue(id, out var row) && palette.Materials.ContainsKey(row.Swatch) ? row.Swatch : "unknown";
        return (step, id, swatch);
    }

    private ItemMaterial TierDefault(double tier, string who, string why, List<string> notices)
    {
        var (step, id, _) = TierDefault(_config, _palette, tier);
        notices.Add($"[looks] {who} {why}; drawn in its tier {step.ToString(CultureInfo.InvariantCulture)} default material '{id}'");
        if (!_materials.TryGetValue(id, out var def))
            return new ItemMaterial(id, "", step, Array.Empty<string>(), 0, "field", "unknown", "matte", _palette.Flair.Miss);
        var tags = def.Tags is JsonArray a ? a.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : "").ToArray()
                                           : Array.Empty<string>();
        return Material(def, tags, 0, "field", who, notices);
    }

    /// <summary>The input with its palette row; a material with no row, or a row whose swatch is not a palette key,
    /// draws a DERIVED swatch from its category/tier (<see cref="DerivedSwatchFor"/>, request MOD-4-2) with one
    /// notice, or — when the category gives it no usable derived role either (and only then) — the marked 'unknown'
    /// (D21), never a silently borrowed colour.</summary>
    private ItemMaterial Material(MaterialDefinition def, IReadOnlyList<string> tags, double qty, string? role, string who, List<string> notices)
    {
        if (_config.Rows.TryGetValue(def.MaterialId, out var row) && _palette.Materials.ContainsKey(row.Swatch))
            return new ItemMaterial(def.MaterialId, def.Category, def.Tier, tags, qty, role, row.Swatch, row.Finish, row.Tarnish);

        // MOD-F (2026-12-09), request MOD-4-2 (S2.MOD-4's own finding: "a material with NO row ... draws the literal
        // 'unknown'/miss colour today, never a derived look"): section 3's contract ("the recipe inputs, through each
        // material's category, tier and tags ... the colour roles") still applies to a material the content author
        // never gave a recipeMaterials row — an invented item's own placed material, or a future hand-authored one no
        // one has keyed in yet. Two rungs, in order, before the miss:
        //   1. the ROLE its category/tags already route to (RoleOfMaterial, read by the caller) names a LITERAL
        //      swatch in the derived colourway's own role table (wood -> haft -> wood_dark, stone -> stone -> bone,
        //      elemental -> gem/emitter -> crystal, a monster_drop leather tag -> strap -> leather): these roles are
        //      never `$material`/`$fitting` tokens (there is no item material to substitute here, that is exactly
        //      what is missing), so only a literal `Materials` key counts;
        //   2. else the material's own TIER default (the SAME rule an item with no recipe at all gets): a `metal`-
        //      routed ore or ingot with no row reads as its tier's representative metal, never a miss.
        // Either way: ONE notice, never silent, and never a colour the material's own category/tier did not earn.
        if (DerivedSwatchFor(role) is { } derived)
        {
            notices.Add($"[looks] {who}: material '{def.MaterialId}' has no recipeMaterials row; derived from its category (role '{role}') as '{derived}'");
            return new ItemMaterial(def.MaterialId, def.Category, def.Tier, tags, qty, role, derived, row?.Finish ?? "matte",
                                    row?.Tarnish ?? _palette.Materials[derived].Hex);
        }
        var (_, tierId, tierSwatch) = TierDefault(_config, _palette, def.Tier);
        if (tierSwatch != "unknown")
        {
            notices.Add($"[looks] {who}: material '{def.MaterialId}' has no recipeMaterials row; derived from its tier {def.Tier.ToString(CultureInfo.InvariantCulture)} as '{tierId}' ('{tierSwatch}')");
            return new ItemMaterial(def.MaterialId, def.Category, def.Tier, tags, qty, role, tierSwatch, row?.Finish ?? "matte",
                                    row?.Tarnish ?? _palette.Materials[tierSwatch].Hex);
        }

        notices.Add($"[looks] {who}: material '{def.MaterialId}' has no usable recipeMaterials row; drawn as 'unknown'");
        return new ItemMaterial(def.MaterialId, def.Category, def.Tier, tags, qty, role, "unknown", row?.Finish ?? "matte",
                                row?.Tarnish ?? _palette.Flair.Miss);
    }

    /// <summary>The derived colourway's own literal fallback for <paramref name="role"/> (request MOD-4-2): null for
    /// no role, an unresolved role, or a role whose source is the `$material`/`$fitting` TOKEN (there is no item
    /// material to substitute in this exact fallback — that absence is why this method is being asked at all), or a
    /// token that happens to name something outside <see cref="MaterialPaletteConfig.Materials"/> (the separate,
    /// role-only <c>Swatches</c> table, e.g. `cloth.black`/`leather.dark`, is not a valid <see cref="ItemMaterial.Swatch"/>
    /// value anywhere else this type is used, so this fallback never reaches into it).</summary>
    private string? DerivedSwatchFor(string? role)
    {
        if (role is null) return null;
        if (!_palette.Colourways.TryGetValue(MaterialPaletteConfig.DerivedColourway, out var derived)) return null;
        if (!derived.Roles.TryGetValue(role, out var source)) return null;
        var candidate = source.Material;
        return candidate is not null
            && candidate != MaterialPaletteConfig.MaterialToken && candidate != MaterialPaletteConfig.FittingToken
            && _palette.Materials.ContainsKey(candidate) ? candidate : null;
    }
}
