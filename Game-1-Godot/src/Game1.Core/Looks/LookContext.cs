using Game1.Core.Data;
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

    private LookContext? _asPlayer;

    /// <summary>A copy with <see cref="IsPlayer"/> true, made once on first use and then reused, so every player
    /// look of a session reads the very same instance (this one, when it is already the player's).</summary>
    public LookContext AsPlayer => IsPlayer
        ? this
        : LazyInitializer.EnsureInitialized(ref _asPlayer, () => new LookContext
        {
            Gear = Gear, Kit = Kit, Weapons = Weapons, Palette = Palette, Npc = Npc, Rows = Rows, WeaponFx = WeaponFx,
            MaterialHints = MaterialHints, RoleTints = RoleTints, IsPlayer = true,
        });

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
        var hints = recipes is null
            ? (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.Ordinal)
            : Looks.MaterialHints.FromRecipes(recipes, gear);
        var (tints, notices) = Looks.RoleTints.Load(contentRoot, npc);
        var ctx = new LookContext
        {
            Gear = gear, Kit = kit, Weapons = weapons, Palette = palette, Npc = npc, Rows = rows, WeaponFx = weaponFx,
            MaterialHints = hints, RoleTints = tints,
        };
        return (ctx, notices);
    }
}
