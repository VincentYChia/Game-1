using Game1.Core.Data;
using Game1.Core.Looks.Modifiers;
using Game1.Core.Vfx;

namespace Game1.Core.Looks;

/// <summary>
/// Everything the look functions read besides their arguments (people spec 4.2): the six people configs, the
/// visual rows, the weapon-fx config, the recipe-derived material hints and the role tints. Built ONCE - by
/// PeopleLibrary.Context in the game (W2b) and by PeopleLab - and never mutated after, so every look made in a
/// session reads the same data and a look is a pure function of (gear, role, seed) given the context.
///
/// The members are init-only properties rather than the spec's public fields: same names and the same
/// "required, set once" contract, but the compiler then refuses a write after construction, which is the
/// contract's whole point.
/// </summary>
public sealed class LookContext
{
    public required GearLooksConfig Gear { get; init; }
    public required KitCatalog Kit { get; init; }
    public required WeaponModelsCatalog Weapons { get; init; }
    public required MaterialPaletteConfig Palette { get; init; }
    public required NpcLooksConfig Npc { get; init; }
    public required VisualRows Rows { get; init; }
    public required WeaponFxConfig WeaponFx { get; init; }
    /// <summary>D56's fourth route: an output itemId to the material its recipe is mostly made of
    /// (<see cref="Looks.MaterialHints.FromRecipes"/>).</summary>
    public required IReadOnlyDictionary<string, string> MaterialHints { get; init; }
    /// <summary>Role to "#RRGGBB", the section 3.5 tint BEFORE muting (<see cref="Looks.RoleTints.Build"/>).</summary>
    public required IReadOnlyDictionary<string, string> RoleTints { get; init; }

    /// <summary>Flair on (D51: flair is players only). <see cref="PlayerLook"/> reads <see cref="AsPlayer"/>;
    /// NpcLook never adds flair whatever this says (R6).</summary>
    public bool IsPlayer { get; init; }

    // ---- revision 4: the strangler switches and the shared library (people spec 4.8, 14.1.2.7; D157) ------------
    //
    // WHY SWITCHES AND NOT A SWAP. The layered armor (spec 3.8) and the composed held items (3.9) are built BESIDE the
    // revision-3 kit, behind these two switches, both Legacy by default: every built test, the game and the legacy
    // [peoplehash] lines run the old path unedited while the new path grows, CP1 can render mid-track, and a failed
    // design costs new files, never a revert. AR8 and WE9 each flip one switch and retire its legacy branch in one
    // hash-checked task; I0 deletes the switches (spec 14.1.2.7). F1c added them; nothing reads them yet.

    /// <summary>The armor path (D157). <see cref="GearPathMode.Legacy"/> (the default) runs the revision-3 kit; with
    /// <see cref="GearPathMode.Layered"/>, GearLook.For composes a layered outfit wherever gear-outfits-&lt;slot&gt;.json
    /// has one for that slot and weight, and falls back to the legacy family otherwise.</summary>
    public GearPathMode GearPath { get; init; } = GearPathMode.Legacy;

    /// <summary>The held-item path (D157, D151). <see cref="HeldPathMode.Legacy"/> (the default) runs the per-family
    /// models; with <see cref="HeldPathMode.Composed"/>, WeaponModelLook.For and HeldBuilder compose from the chassis
    /// files.</summary>
    public HeldPathMode HeldPath { get; init; } = HeldPathMode.Legacy;

    /// <summary>The shared detail library (spec 3.7.10), or null when it is not loaded. The legacy paths never read it,
    /// so a null here changes no legacy byte. The game's context (PeopleLibrary.Context, F2f) carries it whenever
    /// gear-details.json loads, through WithPaths with both paths left Legacy; the test fixtures (LookTestKit.Make,
    /// LookHashTests, PeopleKitTests) leave it null.</summary>
    public GearDetailsConfig? Details { get; init; }

    /// <summary>The layered armor's config (spec 4.8's <c>ctx.Layers</c>), or null when it is not loaded. Typed by the
    /// Foundation's seam <see cref="IGearLayers"/>, because its concrete type, GearLayersConfig, is the armor track's
    /// (AR0) and no Foundation file may name an armor file (D154); the armor code that needs the full config reads it
    /// as its own type.</summary>
    public IGearLayers? Layers { get; init; }

    /// <summary>
    /// The modifier stack's catalog (FOLD_IN 3.5, task VS2m: "people, armor and held items receive the catalog through
    /// LookContext.Mods"): visual-designs.json and every visual-modifiers*.json, loaded ONCE per session by
    /// <see cref="LoadMods"/> and handed to every look through this context, so the armor and held adapters (VS3a, VS3h)
    /// resolve against the very catalog the cache key hashed (<c>PeopleCacheKey.Registry</c> lists the same files) and
    /// never load a second copy of their own. Null when it is not loaded (a test fixture, a context with no content root).
    ///
    /// WHY CARRYING IT CHANGES NO BYTE. No look function reads it yet: the adapters that resolve against it arrive with
    /// VS3a and VS3h, and even then a look whose resolution is identity writes no <c>mods</c> segment
    /// (<see cref="LookRecipe.ModsHash"/>, FOLD_IN 3.3 item 4), so the game's context may carry the shipped catalog today
    /// with every <c>[peoplehash]</c> line byte-equal. It is carried by <see cref="AsPlayer"/> and
    /// <see cref="WithPaths"/> (LookContextTests reflects over every member, so a copy that dropped it is red) and set by
    /// <see cref="WithMods"/> alone.
    /// </summary>
    public ModifierCatalog? Mods { get; init; }

    private LookContext? _asPlayer;

    /// <summary>A copy with <see cref="IsPlayer"/> true, made once on first use and then reused, so every player
    /// look of a session reads the very same instance (this one, when it is already the player's). It carries the
    /// switches and the revision-4 configs with it: a player look must run the same path as the context it came from,
    /// or a Layered lab set would quietly draw its player on the legacy kit.</summary>
    public LookContext AsPlayer => IsPlayer
        ? this
        : LazyInitializer.EnsureInitialized(ref _asPlayer, () => new LookContext
        {
            Gear = Gear, Kit = Kit, Weapons = Weapons, Palette = Palette, Npc = Npc, Rows = Rows, WeaponFx = WeaponFx,
            MaterialHints = MaterialHints, RoleTints = RoleTints, IsPlayer = true,
            GearPath = GearPath, HeldPath = HeldPath, Details = Details, Layers = Layers, Mods = Mods,
        });

    /// <summary>
    /// A copy that runs the given paths with the given revision-4 configs (spec 14.1.2.7: PeopleLab sets, the new tests
    /// and the headless probe's <c>--gear layered</c> and <c>--held composed</c> choose a path EXPLICITLY). Everything
    /// else is shared with this context, <see cref="IsPlayer"/> included; the copy builds its own <see cref="AsPlayer"/>
    /// on first use, so it never hands out this context's player copy on the other path.
    /// </summary>
    public LookContext WithPaths(GearPathMode gearPath, HeldPathMode heldPath, GearDetailsConfig? details, IGearLayers? layers)
        => new()
        {
            Gear = Gear, Kit = Kit, Weapons = Weapons, Palette = Palette, Npc = Npc, Rows = Rows, WeaponFx = WeaponFx,
            MaterialHints = MaterialHints, RoleTints = RoleTints, IsPlayer = IsPlayer,
            GearPath = gearPath, HeldPath = heldPath, Details = details, Layers = layers, Mods = Mods,
        };

    /// <summary>
    /// A copy that carries <paramref name="mods"/> as its modifier catalog (VS2m) and shares everything else with this
    /// context, the switches and <see cref="IsPlayer"/> included; like <see cref="WithPaths"/> it builds its own
    /// <see cref="AsPlayer"/> on first use. The catalog has its own copy method, rather than a fifth WithPaths argument,
    /// so every existing WithPaths call (the lab's sets, the headless modes, the tests) carries the catalog of the
    /// context it came from untouched, and only the two places that load one (PeopleLibrary.Context, a test) set it.
    /// </summary>
    public LookContext WithMods(ModifierCatalog? mods)
        => new()
        {
            Gear = Gear, Kit = Kit, Weapons = Weapons, Palette = Palette, Npc = Npc, Rows = Rows, WeaponFx = WeaponFx,
            MaterialHints = MaterialHints, RoleTints = RoleTints, IsPlayer = IsPlayer,
            GearPath = GearPath, HeldPath = HeldPath, Details = Details, Layers = Layers, Mods = mods,
        };

    /// <summary>
    /// The session's modifier catalog (VS2m) from &lt;contentRoot&gt;/Definitions.JSON: <see cref="ModifierCatalog.Load"/>
    /// over <paramref name="rows"/>, the visual rows the context already carries, so the element vocabulary the stack
    /// reads is the one the looks read. Null with no notice when there is no content root (a fixture context). Never
    /// throws: the loader refuses only the offending row, family or file, so a catalog with errors is still returned,
    /// and each error and review notice comes back as one line for the caller to print (spec 4.6: notices are returned,
    /// never logged). The domain vocabularies are not registered here: each domain registers its own as it wires its
    /// adapter (VS2-VS4, FOLD_IN 3.1), and the shipped rows load clean without them (ShippedStackTests).
    /// </summary>
    public static (ModifierCatalog? Mods, IReadOnlyList<string> Notices) LoadMods(string? contentRoot, VisualRows rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (contentRoot is null) return (null, Array.Empty<string>());
        var mods = ModifierCatalog.Load(contentRoot, rows);
        var notices = mods.Errors.Select(e => e.ToString())
                          .Concat(mods.Notices.Select(n => "[mods] notice: " + n))
                          .ToList();
        return (mods, notices);
    }

    /// <summary>
    /// Builds a context from configs that are already loaded, deriving the two tables the context holds besides
    /// them: the material hints from <paramref name="recipes"/> (null: no hints, so an item no other route names is
    /// "unknown" and marked, D21) and the role tints from &lt;contentRoot&gt;/Definitions.JSON/village-config.JSON
    /// (null root: every role takes its fallback tint). It loads no config itself - PeopleConfigs owns that (W2b) -
    /// so there is one load path for the six files. Notices from the two derivations are returned, never logged
    /// (spec 4.6).
    /// </summary>
    public static (LookContext Context, IReadOnlyList<string> Notices) Create(
        GearLooksConfig gear, KitCatalog kit, WeaponModelsCatalog weapons, MaterialPaletteConfig palette,
        NpcLooksConfig npc, VisualRows rows, WeaponFxConfig weaponFx, RecipeDatabase? recipes, string? contentRoot)
    {
        // F7 (PLAN_DELTA rev 3 section 3): the hints are RecipeMaterials' (each output's main colour, the top input of the
        // field role ranked within its category, from the palette's recipeMaterials rows), never an item id's words. With
        // no content root there are no content materials to read roles from, so the old largest-sum hints stand in.
        IReadOnlyDictionary<string, string> hints;
        var recipeNotices = new List<string>();
        if (recipes is null) hints = new Dictionary<string, string>(StringComparer.Ordinal);
        else if (contentRoot is null) hints = Looks.MaterialHints.FromRecipes(recipes, gear);
        else
        {
            var (reader, readerNotices) = RecipeMaterials.Build(recipes, contentRoot, palette);
            hints = reader.Hints();
            recipeNotices.AddRange(readerNotices);
        }
        var (tints, tintNotices) = Looks.RoleTints.Load(contentRoot, npc);
        var notices = recipeNotices.Concat(tintNotices).ToList();
        var ctx = new LookContext
        {
            Gear = gear, Kit = kit, Weapons = weapons, Palette = palette, Npc = npc, Rows = rows, WeaponFx = weaponFx,
            MaterialHints = hints, RoleTints = tints,
        };
        return (ctx, notices);
    }
}

/// <summary>The armor strangler switch's values (D157; spec 14.1.2.7). I0 deletes the type with the switch.</summary>
public enum GearPathMode
{
    /// <summary>The revision-3 kit (humanoid-kit.json pieces and families): the default until AR8.</summary>
    Legacy,
    /// <summary>The layered armor (spec 3.8): strata of shared archetypes, composed by GearLayers.Compose.</summary>
    Layered,
}

/// <summary>The held-item strangler switch's values (D157, D151; spec 14.1.2.7). I0 deletes the type with the switch.</summary>
public enum HeldPathMode
{
    /// <summary>The per-family held models of weapon-models.json v1: the default until WE9.</summary>
    Legacy,
    /// <summary>The held grammar (spec 3.9): chassis, stations, slots and rungs, composed by HeldGrammar.Compose.</summary>
    Composed,
}
