using Game1.Core.Combat;

namespace Game1.Godot;

// Engine-free: the game assembly (BODY_DUMP, BodyLab) and both test projects use these definitions, so the
// file lives in scripts/body/ rather than in a test project (spec 10, Appendix C C16).

/// <summary>Code-built enemy definitions for the resolver's fixtures and for synthetic bodies (spec 2.10, 9.1).</summary>
public static class BodyFixtures
{
    /// <summary>
    /// A code-built definition (so CategorySource.Code) of <paramref name="category"/> and
    /// <paramref name="tier"/>, with no tags, abilities or narrative, resolving by category (spec 9.1
    /// CodeBuiltDefinitionIsNotMiss). BodyLab resolves fixture rows such as flame_probe through it (spec 9.2, 11).
    ///
    /// The default id is "synthetic" and the name is empty ON PURPOSE: the resolver scans the name and the id
    /// for family and plan nouns, and an id carrying the category word would reroute some categories -
    /// "ooze" is a slime family noun, so "synthetic_ooze" would resolve as a slime template, not by category.
    /// </summary>
    public static EnemyDefinition Synthetic(string category, long tier, string? enemyId = null)
    {
        ArgumentNullException.ThrowIfNull(category);
        return Make(enemyId ?? "synthetic", "", category, tier);
    }

    /// <summary>The 18 worked examples of spec 2.10, in order: index 0 is F1, index 17 is F18.</summary>
    public static IReadOnlyList<EnemyDefinition> Fixtures => All.Value;

    /// <summary>The unnumbered case hoard_keeper (dragon T2, "Hoard Keeper"): AlreadyPresentOnThePlanDefault (spec 2.10).</summary>
    public static EnemyDefinition HoardKeeper => Hoard.Value;

    // Built once: every consumer (the tests, BODY_DUMP, BodyLab) must see the same objects' values, and the
    // definitions are immutable after construction.
    private static readonly Lazy<IReadOnlyList<EnemyDefinition>> All = new(BuildAll);
    private static readonly Lazy<EnemyDefinition> Hoard = new(() => Make("hoard_keeper", "Hoard Keeper", "dragon", 2));

    private static IReadOnlyList<EnemyDefinition> BuildAll() => Array.AsReadOnly(new[]
    {
        // F1..F18 transcribe the "Definition" column of spec 2.10's table; unlisted fields are empty.
        Make("frost_wolf", "Frost Wolf", "beast", 2, tags: new[] { "wolf", "aggressive", "mid-game" }),
        Make("fogbound_terrorbeak", "Fogbound Terrorbeak", "beast", 2),
        Make("copperlash_rider", "Copperlash Rider", "humanoid", 2,
             tags: new[] { "humanoid", "aggressive", "mid-game", "physical" },
             narrative: "A rider in boiled-copper mail."),
        Make("cinder_wyrm", "Cinder Wyrm", "dragon", 4, tags: new[] { "fire" }),
        Make("hollow_warden", "Hollow Warden", "undead", 3),
        Make("ember_wisp", "Ember Wisp", "elemental", 2),
        Make("tidal_eel", "Tidal Eel", "beast", 1),
        Make("stone_sentinel", "Stone Sentinel", "construct", 3),
        Make("bog_pudding", "Bog Pudding", "ooze", 2, tags: new[] { "poison" }),
        Make("wingless_drake", "Wingless Drake", "beast", 3),
        // F11 is the shipped WES file (Game-1-modular/saves/wes_sidecar/Definitions.JSON/
        // hostiles-generated-2026-08-14T02-18-39_00-00.JSON) as the loader projects it: its tags are
        // metadata.tags, and with no abilities block its ability ids survive only in aiPattern.specialAbilities
        // (spec 0 fact 4), which the loader also lists in PresentationAbilityIds.
        Make("ashfall_copper_scavenger", "Ashfall Copper Scavenger", "humanoid", 4,
             tags: new[] { "aggressive", "territorial", "end-game" },
             abilities: new[] { "howl_buff", "charge_attack", "rampage" },
             narrative: "Lean-framed scavengers scarred by volcanic heat, their ash-caked skin and copper-stained fingers mark them as relentless miners of the ashfall moors. They hunt in coordinated packs, using territorial aggression and synchronized tactics to defend rich copper deposits. When threatened, they rally their kin with piercing howls and charge with brutal ferocity.",
             source: "hostiles-generated-2026-08-14T02-18-39_00-00.JSON", presentation: true),
        Make("critter_x", "Critter X", "critter", 1),
        // F13: a hostile with no category key. The loader parses it as "beast" and marks the source missing;
        // the gate must refuse it on the source, not on the (plausible) category.
        Make("uncategorised_hostile", "Uncategorised Hostile", "beast", 1, source: "fixture-no-category.JSON",
             categorySource: CategorySource.JsonMissing),
        Make("moss_hound", "Moss Hound", "beast", 1, narrative: "It coils like a serpent in the reeds."),
        Make("giant_spider", "Giant Spider", "insect", 1),
        Make("dune_scorpion", "Dune Scorpion", "insect", 1),
        Make("abyss_colossus", "Abyss Colossus", "construct", 5),
        Make("sunken_idol", "Sunken Idol", "construct", 0),
    });

    private static EnemyDefinition Make(string id, string name, string category, long tier,
                                        string[]? tags = null, string[]? abilities = null, string narrative = "",
                                        string source = "", CategorySource categorySource = CategorySource.Code,
                                        bool presentation = false)
    {
        var ids = abilities ?? Array.Empty<string>();
        return new EnemyDefinition
        {
            EnemyId = id,
            Name = name,
            Tier = tier,
            Category = category,
            CategorySource = categorySource,
            Behavior = "passive_patrol",
            MaxHealth = 100,
            DamageMin = 1,
            DamageMax = 2,
            Defense = 10,
            Speed = 1.0,
            AggroRange = 8,
            AttackSpeed = 1.0,
            Ai = new AiPattern("patrol", true, true, 0.0, 0.0, false, ids.ToList()),
            Narrative = narrative,
            Tags = (tags ?? Array.Empty<string>()).ToList(),
            // A loaded file fills the presentation projections; a code-built definition leaves them empty
            // (spec 9.1 EnemyPresentationTests), so only the file-shaped fixture sets them.
            PresentationTags = presentation ? (tags ?? Array.Empty<string>()).ToArray() : Array.Empty<string>(),
            PresentationAbilityIds = presentation ? ids.ToArray() : Array.Empty<string>(),
            SourceFile = source,
        };
    }
}
