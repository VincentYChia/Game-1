using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Core.Progression;
using Game1.Core.Tags;

namespace Game1.Core.Vfx;

/// <summary>
/// The one harness that asks the REAL orchestrator what an enchanted hit does (WEAPON_INTEGRATION_SPEC
/// 3.3, D16, D17). The agreement test, the orchestrator test and ProvingGround's enchant rows all call it,
/// so none of them holds a hand-written list of what an enchantment procs - a hand list is a second copy
/// of TagAttackOrchestrator's rules, and the day that function changes the hand list would keep passing.
/// </summary>
public static class WeaponFxProbe
{
    /// <summary>Where the probe's player stands: CombatWorld.Build's spawn point. Any point would do (the
    /// knockback direction depends only on the offset to the enemy); this one keeps the probe's world
    /// recognisably the game's.</summary>
    private static readonly (double X, double Y) PlayerAt = (8.0, 8.0);

    /// <summary>How far ahead of the player the probe enemy stands, along +X (spec 3.3).</summary>
    private const double EnemyAhead = 1.2;

    /// ONE real TagAttackOrchestrator.PlayerAttackEnemyWithTags with `weapon` assigned directly to mainHand
    /// (offHand empty), against a fresh EnemyRuntime of `enemyId` standing 1.2 tiles ahead, and
    /// HitOutcome.Between around it. The player is built as CombatWorld.Build builds it (MaxHealthValue 100)
    /// at Health 50, so a heal is observable. The enemy is at full health, or at 1 when `lethal`. Tags are
    /// PlayerStrikes.DamageTags(weapon), base damage PlayerStrikes.SwingBaseDamage. RNGs are seeded
    /// (PythonRandom 9000 manager, 13000 global), and the registry, stat scaling, combat config and enemy
    /// database (base + UpdateLoader.LoadEnemyUpdates) load from `contentRoot` and are cached per root.
    ///
    /// Two choices worth naming:
    /// - Health 50, not CombatWorld's full 100: a lifesteal heal is clamped at MaxHealthValue, so a player
    ///   at full health would heal by zero and the probe would report no heal for an enchantment that has
    ///   one - the same blindness fact 26 describes for the sandbox's pinned health.
    /// - DebugInfiniteDurability is on, so the probe never wears the caller's item. Durability loss is the
    ///   orchestrator's last act, after every outcome this reads, so it cannot change what is observed;
    ///   leaving it on would make asking "what does this item do" quietly damage the item asked about.
    /// The whole call runs under one lock: the cached databases and registry are shared across callers and
    /// xUnit runs test classes in parallel, and a probe is cheap enough that serialising it costs nothing.
    public static List<ProcOutcome> ObservedOutcomes(string contentRoot, EquipmentItem weapon,
                                                     string enemyId = "wolf_elder", bool lethal = false)
    {
        lock (ProbeContent.Gate)
        {
            var content = ProbeContent.For(contentRoot);
            if (!content.Enemies.Enemies.TryGetValue(enemyId, out var definition))
                throw new ArgumentException($"no enemy '{enemyId}' is loaded from {contentRoot}", nameof(enemyId));

            var player = new PlayerCharacter(new CharacterStats(content.Scaling),
                                             new Inventory(content.Materials, content.Equipment, 40), PlayerAt)
            { Health = 50, MaxHealthValue = 100 };
            player.Equipment.Slots["mainHand"] = weapon;
            player.Equipment.Slots["offHand"] = null;

            // The golden harness's seeds (TagAttackTests: 9000 + i manager, 13000 + i global) at case 0, and
            // the enemy draws its construction-time roll from the global stream exactly as the golden
            // harness constructs it, which is how Python's global random module was shared.
            var managerRng = new PythonRandom(9000);
            var globalRng = new PythonRandom(13000);
            var orch = new TagAttackOrchestrator(player, content.Registry, managerRng, globalRng)
            {
                Config = content.Combat,
                DebugInfiniteDurability = true,
            };
            var enemy = new EnemyRuntime(definition, (PlayerAt.X + EnemyAhead, PlayerAt.Y), (0L, 0L), globalRng);
            if (lethal) enemy.CurrentHealth = 1;
            orch.ActiveEnemies = new List<EnemyRuntime> { enemy };

            var before = StatusVisualSnapshot.From(enemy.StatusManager.ActiveEffects);
            var hpBefore = player.Health;
            var knockbackBefore = enemy.KnockbackDurationRemaining;

            orch.PlayerAttackEnemyWithTags(enemy, PlayerStrikes.DamageTags(weapon),
                new Dictionary<string, object?> { ["baseDamage"] = PlayerStrikes.SwingBaseDamage });

            return HitOutcome.Between(before, StatusVisualSnapshot.From(enemy.StatusManager.ActiveEffects),
                                      hpBefore, player.Health,
                                      knockbackBefore, enemy.KnockbackDurationRemaining);
        }
    }
}

/// <summary>
/// The content the probe and the weapon-fx checks need, loaded once per content root the way
/// CombatWorld.Build loads it: enemies (base + updates), the tag registry, stat scaling, combat config,
/// materials, the equippable item set (items-tools-1 + items-smithing-2 + every installed update's items,
/// fact 8) and the recipes (base + every installed update's, so an update's enchantment is checked like a
/// base one, fact 44). Internal: it is the probe's private world, not a second boot path for anyone else.
/// </summary>
internal sealed class ProbeContent
{
    /// <summary>Guards the cache AND every use of the shared objects in it. Monitor locks are re-entrant,
    /// so a caller holding it can call into the probe.</summary>
    internal static readonly object Gate = new();

    private static readonly Dictionary<string, ProbeContent> Cache = new(StringComparer.Ordinal);

    public required TagRegistry Registry { get; init; }
    public required StatScalingConfig Scaling { get; init; }
    public required CombatConfig Combat { get; init; }
    public required EnemyDatabase Enemies { get; init; }
    public required MaterialDatabase Materials { get; init; }
    public required EquipmentDatabase Equipment { get; init; }
    public required RecipeDatabase Recipes { get; init; }

    public static ProbeContent For(string contentRoot)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(contentRoot, out var cached)) return cached;

            var enemies = new EnemyDatabase();
            enemies.LoadFromFiles(contentRoot);
            UpdateLoader.LoadEnemyUpdates(contentRoot, enemies);

            var materials = new MaterialDatabase();
            materials.LoadFromFiles(contentRoot);
            var equipment = new EquipmentDatabase();
            foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
            {
                var p = Path.Combine(contentRoot, "items.JSON", f);
                if (File.Exists(p)) equipment.LoadFromFile(p);
            }
            var recipes = new RecipeDatabase();
            recipes.LoadFromFiles(contentRoot);
            var skills = new SkillDatabase();
            skills.LoadFromFiles(contentRoot);
            var titles = new TitleDatabase();
            titles.LoadFromFiles(contentRoot);
            UpdateLoader.LoadAll(contentRoot, equipment, skills, materials, recipes, titles);

            var combat = new CombatConfig();
            combat.LoadFromFile(Path.Combine(contentRoot, "Definitions.JSON", "combat-config.JSON"));

            var loaded = new ProbeContent
            {
                Registry = TagRegistry.LoadFrom(contentRoot),
                Scaling = StatScalingConfig.Load(contentRoot),
                Combat = combat,
                Enemies = enemies,
                Materials = materials,
                Equipment = equipment,
                Recipes = recipes,
            };
            Cache[contentRoot] = loaded;
            return loaded;
        }
    }
}
