using System.Text.Json.Nodes;
using Game1.Core;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Data;
using Game1.Core.Progression;
using Game1.Core.Tags;
using Game1.Core.World;
using Game1.Core.Vfx;
using Godot;

namespace Game1.Godot;

/// <summary>
/// Playable combat slice: runs the CERTIFIED sim (EnemyRuntime AI, attack
/// state machine, hitbox system, chunk resource spawns) inside the 3D scene.
/// This node is glue only — every rule it executes is covered by the
/// conformance suite; presentation maps sim (x, y) → world (x, 0, z).
/// </summary>
/// <summary>A clickable NPC: canonical (npcs-3.JSON, with speechbank +
/// quests) or a village-template flavor villager.</summary>
public sealed class LiveNpc
{
    public required Node3D Node;
    public required string Name;
    public required string Role;
    public required string VillageName;
    public required string NationName;
    /// <summary>Set for canonical NPCs only.</summary>
    public NpcDefinition? Def;
    public NpcDialogueState Dialogue { get; } = new();
    /// <summary>CR3: this NPC's live-posed body, built lazily by CombatWorld.PeopleBodies.cs the way
    /// CombatWorld.Bodies.cs builds an enemy's; null while that villager still wears its plain capsule.</summary>
    public PersonBody? Body;
    /// <summary>CR3 fix (review finding, S2.CR3-fix2): true once this NPC's placeholder capsule has been
    /// swapped out for its live Body, mirroring LiveEnemy's BodyActive. Kept false (and the capsule left
    /// visible) for as long as Body is null or not yet Ready, so an NPC is never drawn twice at once.</summary>
    public bool BodyActive;
}

public partial class CombatWorld : Node3D
{
    /// <summary>
    /// One streamed or sandbox hostile: the certified runtime plus everything drawn for it.
    ///
    /// Partial because the creature bodies attach their per-enemy state in their own file
    /// (CombatWorld.Bodies.cs, build spec 7.1) rather than threading it through this one.
    /// </summary>
    private sealed partial class LiveEnemy
    {
        public required EnemyRuntime Runtime;
        public required Node3D Node;
        public required string EntityId;
        public required Label3D Label;
        public bool CorpseShown;
        public double FlashUntil;   // white hit-flash window (FxManager era)
        /// <summary>The 4 textured side-face materials (empty = untextured,
        /// tint the body box instead).</summary>
        public List<StandardMaterial3D> SideMats = new();
        public StandardMaterial3D? BodyMat;
        /// <summary>Ground rings showing this enemy's live statuses (null until first needed).</summary>
        public StatusAura? Aura;
        /// <summary>Holds the meshes; lunges independently of the sim-driven
        /// node position (attack animation).</summary>
        public Node3D? Visual;
        /// <summary>The windup tell for the attack this enemy is committing to. It is the compiled
        /// sweep's own footprint, so the region shown IS the region about to be tested — a tell,
        /// never a betrayal.</summary>
        public SweptAttack? Telegraph;
        /// <summary>Compiled when the windup starts, spawned when the strike starts: one object
        /// drawn during the tell and tested during the strike.</summary>
        public SweepSpec? PendingSweep;

        /// <summary>
        /// The strike this enemy launched: the carrier and the node drawing it, the same pair
        /// <see cref="_sweptVisuals"/> holds, handed back by SpawnSweep at active_start.
        ///
        /// Held rather than looked up, because the only other route to them is a scan of
        /// _sweptVisuals by owner id, and entity ids are reused by a respawned roster: a scan can
        /// find a stale carrier of the same id, and nothing about the pair it returned would say so.
        /// The creature-body adapter poses the attack on StrikeInst.UNow and reads the rig plan off
        /// StrikeVis (build spec 7.1). Presentation only; the kernel owns the carrier either way.
        /// </summary>
        public SweepInstance? StrikeInst;
        public SweptAttack? StrikeVis;

        /// <summary>
        /// The windup the telegraph is drawn at this tick, or -1 for "draws nothing this tick".
        ///
        /// Recorded in the enemy loop at the exact point the draw used to happen - the same value,
        /// read at the same point - and drawn in DrawPass, after everything that moves the enemy this
        /// tick (build spec D7). Reset to -1 at the top of every enemy's iteration, so a telegraph
        /// nothing recorded this tick (a corpse's, or one retired in the same iteration) is never
        /// redrawn from a value left over from an earlier tick.
        /// </summary>
        public double TelegraphW = -1;

        /// <summary>The root node position exactly as the enemy loop wrote it this tick,
        /// (x, H(x, y), y): the one place a body is posed from, so a drawn body can never stand
        /// anywhere its hurtbox does not.</summary>
        public Vector3 RootWorld;

        /// <summary>
        /// Health and knockback sampled BEFORE UpdateAi, because both change inside it and the change
        /// is the information. A health drop that happened inside UpdateAi was a status tick rather
        /// than a blow; and UpdateKnockback zeroes its timer on the very tick it applies the last
        /// displacement, so the timer read after UpdateAi misses the final tick of every knockback.
        /// </summary>
        public double HpBeforeAi;
        public bool KnockbackBeforeAi;
    }

    private readonly HitboxSystem _hitboxes = new();

    /// <summary>
    /// THE SWEPT PATH — "treat every attack like a projectile".
    ///
    /// An attack advances as a carrier on the physics tick, so its hit region travels the same ground
    /// the player watches it travel: a swing connects where the blade IS, not wherever the target
    /// stood at the instant the active window opened. This runs ALONGSIDE <see cref="_hitboxes"/>,
    /// which still serves anything not compiled into a sweep — the static path was never deleted, so
    /// the F10 toggle below is a genuine A/B rather than a switch over a one-way door.
    /// </summary>
    private readonly SweepSystem _sweeps = new();

    /// <summary>Live carriers paired with the node drawing them. The pairing is what keeps render and
    /// sim on the same progress: the visual is only ever told a u the kernel just produced.</summary>
    private readonly List<(SweepInstance Inst, SweptAttack? Vis)> _sweptVisuals = new();

    /// <summary>Compiled at click, spawned when the windup ends — so the carrier that gets tested is
    /// the one whose travel time was already paid for out of that windup.</summary>
    private SweepSpec? _pendingPlayerSweep;

    /// <summary>Alternates the blade's travel direction each swing, so a combo reads as a combo
    /// instead of the same stroke repeated.</summary>
    private int _swingParity = 1;

    /// <summary>F10. Swept attacks change how combat FEELS, so this stays switchable at runtime
    /// rather than being a decision baked in at build time.</summary>
    public static bool SweptAttacksEnabled = true;

    /// <summary>
    /// WEAPON_PROFILES=0 - the weapon swap's own switch (weapon spec D31; attack spec 16 required the swap
    /// "behind its own flag beside SweptAttacksEnabled"). On (the default), every swing compiles from the
    /// equipped item's class row - arc, timing, reach, the click gate and, for a bow, the arrow. Off, play
    /// swings PlayerStrikes.Unswapped: the whole unarmed row, so every item swings, gates and reaches
    /// exactly as it did before the swap, while its rig key (presentation) still comes from its own class.
    ///
    /// WHY A RUNTIME FLAG AND NOT A REVERT. The swap is a balance change (spec 2.1-2.5): slow weapons slow
    /// down, the dagger ranking inverts, the bow outranges three leashes. Every owner question it raises
    /// (O1, O4, O14, O16, O17) waits on a playtest, and a playtest needs the old and the new swing in one
    /// build. The trace proves the flag really reverts the sim: with it off, every weapon arm prints its
    /// pre-swap FINAL (spec 5.2). It does NOT revert the hold, the one-hand rule, the buffer or the hands
    /// (W2a-i), none of which moved a FINAL. ATTACKFX and ProvingGround ignore it: they browse the class
    /// rows as catalogues, not as play.
    /// </summary>
    public static bool WeaponProfilesEnabled = global::System.Environment.GetEnvironmentVariable("WEAPON_PROFILES") != "0";

    /// <summary>
    /// The carrier for the skill currently being cast, or null when the skill has no location.
    ///
    /// This replaced a bare "was caster centred" boolean, and the upgrade matters: a boolean could
    /// only say WHERE NOT to draw, so the size of the drawing was still being derived independently
    /// and disagreed with the damage. Handing over the carrier itself leaves nothing to derive.
    ///
    /// Set inside UseSkill and consumed by the VFX call immediately after it, in the same frame.
    /// </summary>
    private SweepSpec? _pendingSkillEffect;

    private bool _skillDumpDone;

    // COMBAT_SELFTEST=1 boot check — see RunCombatSelfTest.
    private bool _selfTestDone;
    private LiveEnemy? _selfTestTarget;
    private double _selfTestHpBefore;
    private double _selfTestReportAt;
    private double _selfTestNextAt;
    private int _selfTestPhase;
    private double _selfTestSweptDamage = -1;

    // SELFTEST_QUIT=1 - see QuitWhenDiagnosticsSettle. Read once: the check runs every tick.
    private static readonly bool QuitOnSettle =
        global::System.Environment.GetEnvironmentVariable("SELFTEST_QUIT") == "1";
    private static readonly bool AskedCombatSelfTest =
        global::System.Environment.GetEnvironmentVariable("COMBAT_SELFTEST") == "1";
    private static readonly bool AskedSkillDump =
        global::System.Environment.GetEnvironmentVariable("SKILLFX_DUMP") == "1";
    private static readonly bool AskedAttackDump =
        global::System.Environment.GetEnvironmentVariable("ATTACKFX_DUMP") == "1";

    /// <summary>How long the process stays up after the last verdict. The combat self-test's final
    /// probe holds burn, freeze and shock on an enemy for 8 seconds so the aura path runs headless;
    /// quitting on the verdict line would end that exercise before its first tick, and an error
    /// inside it would never print.</summary>
    private const double DiagnosticGraceSeconds = 10.0;
    private double _diagSettledAt = -1;

    /// <summary>The combat self-test's verdict, for the exit code. It passes only if the comparison
    /// actually ran, said IDENTICAL, and both passes hit with nothing left alive afterwards - a
    /// run that never reached the comparison (no player, no enemy in range) is a failure, not a
    /// silent pass.</summary>
    private bool _selfTestCompared;
    private bool _selfTestHealthy = true;

    // CR3's people-body stage of the same self-test (CombatWorld.PeopleBodies.cs's PumpPeopleSelfTest):
    // proves the player's and an NPC's PersonBody are posed from a genuinely moving root during real
    // gameplay, the way _selfTestHealthy already proves the swept and static damage paths agree.
    private bool _peopleSelfTestDone;
    private bool _peopleSelfTestHealthy = true;

    private readonly CombatDataLoader _combatData = new();
    private readonly List<LiveEnemy> _enemies = new();
    private readonly Dictionary<string, LiveEnemy> _byId = new();
    private PythonRandom _rng = new(0);
    // Enemy AI draws from _rng every frame; spawn PLACEMENT gets its own isolated
    // stream so re-spawning on each window recenter can't perturb live AI behaviour.
    private PythonRandom _spawnRng = new(0);

    /// <summary>The orchestrator's crit stream and effect stream. Held rather than constructed inline
    /// so the parity trace's reset can reseed them in place (build spec §9.4): the orchestrator keeps
    /// both for its whole life, so a replacement object would never reach it.</summary>
    private PythonRandom _orchManagerRng = new(0);
    private PythonRandom _orchGlobalRng = new(0);

    /// <summary>
    /// The seed of every combat stream, derived once from the world seed. Build constructs the four
    /// streams from these and the parity trace reseeds them from the same four values, so "the Build
    /// seed" has one definition - a second copy of the XOR salts in the trace would agree the day it
    /// was written and drift the first time either one was edited.
    /// </summary>
    private (long Ai, long Spawn, long OrchManager, long OrchGlobal) _combatSeeds;
    private long _worldSeed;

    // Streamed-enemy refs — the certified origin spawn, replayed per window.
    private EnemyDatabase? _enemyDb;

    // ---- F11 combat sandbox ------------------------------------------------------------------
    /// <summary>True while the sandbox is running. Nothing here changes a rule; it changes how often
    /// the RESOURCES a rule consumes are topped back up, which is the only honest way to make a
    /// debug room without a debug damage pipeline.</summary>
    private bool _sandbox;
    private double _sandboxRestockIn;
    private int _sandboxCycle;
    private Label? _sandboxBanner;

    /// <summary>
    /// What the character was before the sandbox maxed it.
    ///
    /// A debug room that permanently rewrites your save is a trap, and this one had every ingredient:
    /// it sets level 30 and all six stats to 30, and the pause menu writes a save on a function key.
    /// Entering to look at an effect and leaving would have left a maxed character behind with
    /// nothing on screen having said so.
    /// </summary>
    private (int Level, int Str, int Def, int Vit, int Lck, int Agi, int Int, double MaxHp)? _preSandbox;

    /// <summary>Set while the arena is up: the streaming recenter clears every enemy in the world,
    /// which would silently replace the curated roster with whatever the chunk you wandered into
    /// happens to hold.</summary>
    public bool SuppressStreaming { get; private set; }

    /// <summary>How many hostiles the arena keeps alive. Enough to see several tells overlap;
    /// few enough that you can still tell which one hit you.</summary>
    private const int SandboxRoster = 6;

    /// <summary>Tiles from the player that count as "in the arena" for restocking.</summary>
    private const double SandboxArenaRadius = 11.0;

    /// <summary>Ring the roster spawns on: outside melee reach, inside the distance an enemy will
    /// close in a couple of seconds, so a fight starts on its own without you hunting for one.</summary>
    private const double SandboxSpawnRing = 6.5;
    private BiomeGenerator? _enemyBiomes;
    private Game1.Core.World.Geography.WorldMap? _enemyWorldMap;
    private int _enemyChunkRadius;

    private PlayerController? _player;
    private AttackStateMachine _playerAttack = new("player");
    private double _playerFacingDeg;
    private PlayerCharacter? _pc;
    private TagAttackOrchestrator? _orch;
    private GatheringSystem? _gathering;
    private CraftingSystem? _crafting;
    private PythonRandom _craftRng = new(0);
    private FxManager? _fx;
    private SkillVfx? _skillVfx;
    private ViewModelHands? _hands;
    private MaterialDatabase? _matDb;
    private RecipeDatabase? _recipeDb;
    private PlacementDatabase? _placementDb;
    private InventionService? _invention;
    private InventedRecipeStore? _inventedStore;
    private double _now;
    private readonly List<LiveNpc> _npcs = new();
    /// <summary>(type, tier, node) — the 20 starter stations (world_system
    /// .py:671-692). Native stations are indestructible fixtures.</summary>
    private readonly List<(string Type, int Tier, Node3D Node)> _stations = new();
    private Label3D? _prompt;   // single shared "what would I interact with" label
    private Sprite3D? _resIcon;   // proximity resource nameplate — icon + name, near only
    private Label3D? _resName;
    private Node3D? _resTarget;

    /// <summary>
    /// The player's body, as the sim models it - the radius registered with the hitbox system at
    /// boot, and now also where a drawn limb starts (StrikeIdentity.BodyRadius).
    ///
    /// Named rather than written twice. The design note for BodyRadius suggests 0.35 for the player,
    /// but this file already registers a 0.4 hurtbox, and two numbers describing the same body is
    /// precisely the drift this codebase is named for - three copies of one table. The registration
    /// keeps the value it always had; only the literal is gone.
    ///
    /// Reading it as BodyRadius is presentation only: it decides where a rig's innermost sample sits,
    /// never what the swing tests. The hit's own inner radius is SweepSpec.InnerRadius and nothing
    /// here touches it.
    /// </summary>
    private const double PlayerHurtboxRadius = 0.4;

    /// <summary>
    /// The player's strike weight, for StrikeIdentity only.
    ///
    /// An enemy's weight is the roster weight its attack selector chose with (1 to 3). The player has
    /// no roster and no selector, so there is no such number to read; 2 is the middle of that range
    /// and is what the identity's own documentation names for this case. It is read once, as an
    /// amplitude, at a single clamped site inside ForceProfile.
    /// </summary>
    private const long PlayerStrikeWeight = 2;

    /// <summary>UI screens read the certified character (inventory/equipment).</summary>
    public PlayerCharacter? Pc => _pc;
    public MaterialDatabase? MaterialDb => _matDb;
    public CraftingSystem? Crafting => _crafting;
    public RecipeDatabase? RecipeDb => _recipeDb;
    public PlacementDatabase? PlacementDb => _placementDb;   // per-recipe tier placement templates
    public InventionService? Invention => _invention;        // recipe discovery via the Python sidecar
    public InventedRecipeStore? InventedRecipes => _inventedStore;
    public TitleDatabase? TitleDb { get; private set; }
    public SkillDatabase? SkillDb { get; private set; }
    public EquipmentDatabase? EquipDb { get; private set; }
    public SkillManager? SkillMgr { get; private set; }
    public NpcDatabase? NpcDb { get; private set; }
    public ClassDatabase? ClassDb { get; private set; }
    public QuestManager? QuestMgr { get; private set; }
    public IReadOnlyList<(NaturalResourceRuntime Node, Node3D Visual)> Resources
        => _resources;
    public DialogueScreen? Dialogue { get; set; }
    public IReadOnlyList<LiveNpc> Npcs => _npcs;

    public void RegisterNpc(LiveNpc npc) => _npcs.Add(npc);
    public void RegisterStation(string type, int tier, Node3D node) =>
        _stations.Add((type, tier, node));

    /// <summary>Append a landmark to the F5/F6 tour — WorldBootstrap adds the road
    /// landmarks (longest bridge / longest tunnel) since it owns the road network.</summary>
    public void AddTourStop(string name, int cx, int cy) => _biomeTargets.Add((name, cx, cy));

    // --- lifetime -------------------------------------------------------------
    // The invention sidecar (Python + TensorFlow/LightGBM/LLM) is a heavyweight
    // child process. ProcessJob already guarantees the OS kills it if the game is
    // force-terminated; on a graceful quit (window close / GetTree().Quit()) kill it
    // immediately instead of waiting for teardown — and this also covers non-Windows.
    public override void _ExitTree() => _invention?.Shutdown();

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) _invention?.Shutdown();
    }

    /// <summary>Station-click gate → CraftingScreen (the ONLY way to open
    /// crafting, character.py:1412-1419).</summary>
    public CraftingScreen? CraftingUi { get; set; }

    /// <summary>Discipline → minigame overlay ('adornments' = enchanting).</summary>
    public Dictionary<string, MinigameOverlay> Minigames { get; } = new();

    /// <summary>P11: combat connects only within this height difference.</summary>
    public const double CombatHeightGate = 2.0;

    /// <summary>Hostile no-spawn radius around the player spawn (item 3),
    /// a touch beyond the flat safe zone.</summary>
    public const double SpawnSafeRadius = 26.0;
    private readonly List<EnemyRuntime> _runtimes = new();
    private readonly List<(NaturalResourceRuntime Node, Node3D Visual)> _resources = new();
    /// <summary>Integer tiles currently blocked by an undepleted resource —
    /// rebuilt each frame, read by IsTileWalkable so enemies slide around
    /// trees/rocks instead of phasing through them.</summary>
    private readonly HashSet<(long, long)> _blockedTiles = new();

    /// <summary>The F5/F6 landscape tour: one stop per region identity across
    /// the WHOLE world, as a destination CHUNK.</summary>
    private readonly List<(string Name, int CX, int CY)> _biomeTargets = new();
    private int _biomeIndex = -1;

    /// <summary>Set by WorldBootstrap — rebuilds terrain around a far tour
    /// destination so there's ground to stand on before we teleport there.</summary>
    public System.Action<int, int>? RecenterWorld;
    private Label? _hud;
    private string _lastEvent = "";

    private static readonly Dictionary<string, Color> CategoryColors = new()
    {
        ["beast"] = new Color(0.65f, 0.42f, 0.2f),
        ["ooze"] = new Color(0.35f, 0.8f, 0.35f),
        ["insect"] = new Color(0.55f, 0.5f, 0.25f),
        ["construct"] = new Color(0.6f, 0.6f, 0.7f),
        ["undead"] = new Color(0.75f, 0.75f, 0.65f),
        ["elemental"] = new Color(0.4f, 0.6f, 1f),
        ["aberration"] = new Color(0.7f, 0.3f, 0.8f),
        ["dragon"] = new Color(0.9f, 0.25f, 0.2f),
        ["humanoid"] = new Color(0.85f, 0.65f, 0.5f),
    };

    public void Build(string contentRoot, long worldSeed, BiomeGenerator biomes,
                      ChunkGenerator chunkGen, PlayerController player,
                      int enemyChunkRadius,
                      Game1.Core.World.Geography.WorldMap? worldMap = null)
    {
        _player = player;
        _worldSeed = worldSeed;
        _combatSeeds = (worldSeed ^ 0x5DEECE66D, worldSeed ^ 0x5DEECE66D ^ 0x9E3779B9,
                        worldSeed ^ 101, worldSeed ^ 202);
        _rng = new PythonRandom(_combatSeeds.Ai);
        _spawnRng = new PythonRandom(_combatSeeds.Spawn);
        _fx = new FxManager { Name = "Fx" };
        AddChild(_fx);
        _skillVfx = new SkillVfx { Name = "SkillVfx" };
        AddChild(_skillVfx);
        _hands = new ViewModelHands { Name = "Hands" };
        player.AddChild(_hands);   // world-space arms on the body

        var enemyDb = new EnemyDatabase();
        enemyDb.LoadFromFiles(contentRoot);
        UpdateLoader.LoadEnemyUpdates(contentRoot, enemyDb);

        // Certified damage pipeline: real PlayerCharacter + orchestrator
        var registry = TagRegistry.LoadFrom(contentRoot);
        var scaling = StatScalingConfig.Load(contentRoot);
        var matDb = new MaterialDatabase();
        matDb.LoadFromFiles(contentRoot);
        var equipDb = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = System.IO.Path.Combine(contentRoot, "items.JSON", f);
            if (File.Exists(p)) equipDb.LoadFromFile(p);
        }
        _matDb = matDb;
        // Canonical 40-slot bag (F1's unlimited materials is a ghost overlay,
        // so it no longer needs oversized inventory).
        _pc = new PlayerCharacter(new CharacterStats(scaling),
                                  new Inventory(matDb, equipDb, 40), (8.0, 8.0))
        { Health = 100, MaxHealthValue = 100 };
        _pc.Equipment.Slots["axe"] = equipDb.CreateEquipmentFromId("copper_axe");
        _pc.Equipment.Slots["pickaxe"] = equipDb.CreateEquipmentFromId("copper_pickaxe");
        // CR3's one hand-off: PlayerController owns and ticks the player's PersonBody, but only CombatWorld
        // holds the certified PlayerCharacter whose real equipment that body's look is drawn from.
        player.SetCharacter(_pc);
        _orchManagerRng = new PythonRandom(_combatSeeds.OrchManager);
        _orchGlobalRng = new PythonRandom(_combatSeeds.OrchGlobal);
        _orch = new TagAttackOrchestrator(_pc, registry, _orchManagerRng, _orchGlobalRng);
        _orch.Config.LoadFromFile(System.IO.Path.Combine(
            contentRoot, "Definitions.JSON", "combat-config.JSON"));
        _orch.ActiveEnemies = _runtimes;

        // Certified gathering path (titles DB for award churn)
        var titleDb = new TitleDatabase();
        titleDb.LoadFromFiles(contentRoot);
        var recipeDb = new RecipeDatabase();
        recipeDb.LoadFromFiles(contentRoot);
        _recipeDb = recipeDb;
        var placementDb = new PlacementDatabase();   // real per-tier placement templates
        placementDb.LoadFromFiles(contentRoot);
        _placementDb = placementDb;
        var skillDb = new SkillDatabase();
        skillDb.LoadFromFiles(contentRoot);
        UpdateLoader.LoadAll(contentRoot, equipDb, skillDb,
                             matDb, recipeDb, titleDb);
        // weapon-fx.json, settled once for the session, its load warning and notices said once (weapon
        // spec 4.6 item 2). After LoadAll, beside the other content the weapon layer reads.
        InitWeaponFx();
        TitleDb = titleDb;
        SkillDb = skillDb;
        EquipDb = equipDb;

        // Skills runtime (skill_manager.py port): shares the orchestrator's
        // effect executor so skill combat effects use the same RNG stream.
        SkillMgr = new SkillManager(_pc, skillDb, SkillTranslation.Load(contentRoot))
        {
            Executor = _orch.Executor,
            LiveEnemies = () => _runtimes.Where(r => r.IsAlive)
                                         .Cast<ICombatEntity>().ToList(),
            OnSkillKill = t => { if (t is EnemyRuntime rt) HandleSkillKill(rt); },
        };
        // NPC/quest runtime over the certified v3 database
        var npcDb = new NpcDatabase();
        npcDb.LoadFromFiles(contentRoot);
        NpcDb = npcDb;
        var classDb = new ClassDatabase();
        classDb.LoadFromFile(System.IO.Path.Combine(
            contentRoot, "progression", "classes-1.JSON"));
        ClassDb = classDb;
        QuestMgr = new QuestManager(_pc, titleDb, SkillMgr);

        SkillMgr.InstantAoe = radius =>
        {
            if (_player is null || _orch is null) return 0;
            var psim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);

            if (SweptAttacksEnabled)
            {
                // The ring the player watches expand IS the test. Enemies near the centre are struck
                // before the ones at the edge, and anything that leaves before the rim arrives is
                // genuinely missed — which is the whole point of the ask, applied to an AoE.
                //
                // The count returned is of enemies currently inside the radius, because the caller
                // composes its message string synchronously; the damage itself lands as the rim
                // reaches each one. Predicting the count is honest here in a way that predicting the
                // DAMAGE would not be.
                var pz = TerrainHeightField.H(psim.X, psim.Y);
                var ring = SweepCompiler.FromFootprint(
                    "circle", radius, 360, 1.0, 0.5, radius, 0.0, 0.0,
                    activeMs: 60.0 + 55.0 * radius,       // bigger areas take longer to cross
                    ownerId: "player", attackerX: psim.X, attackerY: psim.Y, attackerZ: pz,
                    facingDeg: _playerFacingDeg);
                ring.HeightGate = CombatHeightGate;
                ring.DamageContext = new Dictionary<string, object?>
                { ["tags"] = new List<string> { "physical" }, ["baseDamage"] = 10.0 };

                // HAND THE CARRIER OVER — do not spawn it here.
                //
                // `radius` is the authority: SkillRuntime computed it as magnitude x (1 + level +
                // affinity), and it is the only number that has any claim to be this skill's reach.
                // Spawning here and letting the visual layer separately decide how big to draw is
                // exactly how the two diverged before. The director now receives this carrier and
                // sizes the drawing from it, so there is no second number to get wrong.
                _pendingSkillEffect = ring;

                return _enemies.Count(en => en.Runtime.IsAlive
                                            && en.Runtime.DistanceTo(psim) <= radius);
            }

            var hits = 0;
            foreach (var e in _enemies)
            {
                if (!e.Runtime.IsAlive) continue;
                if (e.Runtime.DistanceTo(psim) > radius) continue;
                var hpBefore = e.Runtime.CurrentHealth;
                _orch.PlayerAttackEnemyWithTags(e.Runtime,
                    new List<string> { "physical" },
                    new Dictionary<string, object?> { ["baseDamage"] = 10.0 });
                e.FlashUntil = _now + 0.13;
                // The Sprite arm's punch, or the body's own hit layer (7.1, PunchScale row): no tween ever
                // targets a body (D15). A ring has no contact point, so the push runs from the player out.
                if (!e.BodyActive) _fx?.PunchScale(e.Visual ?? e.Node);
                else BodyHitFromPlayer(e, hpBefore, null, crit: false, Colors.White);
                hits++;
            }
            return hits;
        };
        _gathering = new GatheringSystem(_pc, titleDb,
                                         new PythonRandom(worldSeed ^ 303));

        // P6 core craft loop ([C] key; performance roll = minigame seam)
        _crafting = new CraftingSystem(_pc, recipeDb, equipDb, _gathering);
        _craftRng = new PythonRandom(worldSeed ^ 404);

        // Recipe DISCOVERY: the Python invention sidecar (classifier + LLM) + persisted
        // discoveries re-injected as first-class recipes.
        _invention = new InventionService(contentRoot);
        _inventedStore = new InventedRecipeStore();
        _inventedStore.InjectAll(this);

        // P11 fall damage through the real take_damage
        player.OnHardLanding = excess =>
        {
            var dmg = excess * (8.0 / 3.0);   // ~1/3 the damage per tile fallen
            _pc.TakeDamageFull(dmg, fromAttack: false);
            _lastEvent = $"hard landing! -{dmg:F0} hp";
            _fx?.FloatText(player.GlobalPosition, $"-{dmg:F0}",
                new Color(1f, 0.25f, 0.2f));
        };

        _hitboxes.RegisterHurtbox("player", PlayerHurtboxRadius);

        // Owner-anchored carriers re-read the attacker's pose every tick, so a swing follows the body
        // instead of hanging in the air where the attack began.
        //
        // The FACING deliberately does not track. An enemy reports AttackAnimAngle — the angle it
        // committed to when the windup started — rather than its live facing, because an attack that
        // keeps re-aiming through its own active window cannot be dodged, and the telegraph drawn
        // during the windup would have been a lie. Committing to a direction is what makes the tell
        // worth reading.
        //
        // CR4 (plan delta section 4): the POSITION this hands back now prefers the attacker's own
        // live weapon/limb bone (TryGetAttackerBoneWorld, below) over the plain root, whenever the
        // body currently resolves one for its attack — BodyPoseSolver already computes exactly that
        // every tick (CombatWorld.PeopleBodies.cs ticks it for the player and every canonical NPC;
        // CombatWorld.Bodies.cs for every enemy), the sweep system simply never read it before. The
        // fallback (no live body, or none mid-attack right now) is the unchanged root read, so this
        // is additive: any owner without a body samples exactly as it did before CR4.
        _sweeps.Poses = (string ownerId, out double x, out double y, out double facingDeg) =>
        {
            if (ownerId == "player" && _player is not null)
            {
                if (!TryGetAttackerBoneWorld(ownerId, out x, out y))
                {
                    x = _player.Position.X;
                    y = _player.Position.Z;
                }
                facingDeg = _playerFacingDeg;
                return true;
            }
            if (_byId.TryGetValue(ownerId, out var le) && le.Runtime.IsAlive)
            {
                if (!TryGetAttackerBoneWorld(ownerId, out x, out y))
                {
                    x = le.Runtime.Position[0];
                    y = le.Runtime.Position[1];
                }
                facingDeg = le.Runtime.AttackAnimAngle;
                return true;
            }
            x = 0; y = 0; facingDeg = 0;
            return false;   // owner gone: the carrier keeps its last pose and expires normally
        };

        // CR4: the legacy static path's own live pose, wired the same way and from the same helper —
        // see HitboxSystem.Poses's doc and the one spawn call (below, the F10-off melee fallback) that
        // opts a hitbox into tracking it via trackOwner: true. Every other hitbox (every pre-CR4 call
        // site, and ProjectileSystem's AoE-on-impact explosions) never sets TrackOwner, so it is never
        // touched here even though Poses is wired globally on this one HitboxSystem instance.
        _hitboxes.Poses = (string ownerId, out double x, out double y) =>
        {
            if (ownerId == "player" && _player is not null)
            {
                if (!TryGetAttackerBoneWorld(ownerId, out x, out y))
                {
                    x = _player.Position.X;
                    y = _player.Position.Z;
                }
                return true;
            }
            if (_byId.TryGetValue(ownerId, out var le) && le.Runtime.IsAlive)
            {
                if (!TryGetAttackerBoneWorld(ownerId, out x, out y))
                {
                    x = le.Runtime.Position[0];
                    y = le.Runtime.Position[1];
                }
                return true;
            }
            x = 0; y = 0;
            return false;   // owner gone: the hitbox keeps its last position and expires normally
        };

        // Enemies STREAM with the window (see StreamEnemies) so the frontier has
        // hostiles too, not just an origin cluster — WorldBootstrap calls it once
        // per window. Retain the refs the certified spawn needs.
        _enemyDb = enemyDb;
        _enemyBiomes = biomes;
        _enemyWorldMap = worldMap;
        _enemyChunkRadius = enemyChunkRadius;

        BuildBiomeTargets(biomes, worldMap, enemyChunkRadius);
        BuildHud();

        // proximity resource nameplate (icon + name), shown only near a resource
        _resIcon = new Sprite3D
        {
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true, Shaded = false, Visible = false,
        };
        AddChild(_resIcon);
        _resName = new Label3D
        {
            FontSize = 30, OutlineSize = 8,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true, Visible = false,
        };
        AddChild(_resName);

        GD.Print($"CombatWorld ready — {_biomeTargets.Count} biomes for the F5/F6 tour");
        // Touch the visual rows at boot so a missing or malformed row file fails HERE, loudly,
        // rather than silently rendering every element magenta the first time something is cast.
        GD.Print($"[vfx] visual rows: {VisualTheme.Rows.Keys.Count} loaded"
                 + (VisualTheme.Rows.Loaded ? "" : "  (FAILED — elements will render as the miss colour)"));

        // Last, after the rows above: the body resolver reads them, and no enemy has spawned yet, so every
        // body is created after BodyLibrary.Init (build spec 7.1, Build row).
        InitBodies(contentRoot, enemyDb);
        ApplyLoadoutFromEnv();
        ApplyArmorLoadoutFromEnv();
    }

    /// <summary>
    /// CR4 (plan delta section 4): the attacker's live weapon/limb world position for THIS tick, read
    /// straight off BodyPoseSolver.JointGlobals via the body's own SocketWorld (RootWorld + BodyLocal
    /// * JointGlobals — see BodyPose.cs's SocketWorld and the Driver.World helper BodyPoseTests uses
    /// to prove the same formula), never an approximation built from root + a fixed offsetForward. It
    /// reads whichever socket the body's OWN attack resolution already picked for the swing in
    /// progress (HandR for a sword, Maw for a bite, Tail for a sting, ... — BodyPose.Substitute/
    /// ChainOf, entirely unchanged by this row), so no per-species or per-weapon logic lives here: CR4
    /// only has to ask the body what it is already doing.
    ///
    /// False whenever there is nothing live to read (no body yet, body not Ready, or the body is not
    /// resolved to an attack socket this tick) — both <see cref="_sweeps"/> and <see cref="_hitboxes"/>
    /// Poses closures (wired in <see cref="Build"/>) then fall back to the pose they already had,
    /// which is byte-identical to every path's behaviour before CR4. One method so the bone-preference
    /// logic — and its one rule, "prefer the body's own resolved attack socket" — lives in exactly one
    /// place for both the static and the swept path, for both the player and every enemy.
    /// </summary>
    private bool TryGetAttackerBoneWorld(string ownerId, out double x, out double y)
    {
        BodyPoseSolver? solver;
        IBodySocketSource? body;
        if (ownerId == "player")
        {
            body = _player?.Body;
            solver = _player?.Body?.Solver;
        }
        else if (_byId.TryGetValue(ownerId, out var le))
        {
            body = le.Body;
            solver = le.Body?.Solver;
        }
        else
        {
            body = null;
            solver = null;
        }

        if (body is null || solver?.Attack is not { Socket: var socket } || !body.Publishes(socket)
            || body.SocketWorld(socket) is not { } world)
        {
            x = 0; y = 0;
            return false;
        }
        x = world.X;
        y = world.Z;
        return true;
    }

    /// <summary>Build the F5/F6 tour by sampling the ACTUAL elevation field so
    /// every stop shows a real feature: a vista beneath a towering range, a
    /// mountain pass, the largest connected lake's shore, the biggest forest /
    /// plains / highlands / marsh, a quarry pit, and a cave mouth. Lands at
    /// vistas/passes, never a needle summit.</summary>
    private void BuildBiomeTargets(BiomeGenerator biomes,
        Game1.Core.World.Geography.WorldMap? worldMap, int radius)
    {
        _biomeTargets.Clear();
        _biomeTargets.Add(("Spawn — home", 0, 0));   // start at the populated area

        if (worldMap is null || worldMap.ChunkData.Count == 0)
        {
            // Legacy biome world: fall back to distinct chunk types near origin.
            var seen = new HashSet<string>();
            for (var cy = -radius; cy <= radius; cy++)
                for (var cx = -radius; cx <= radius; cx++)
                {
                    var t = biomes.GetChunkType(cx, cy);
                    if (seen.Add(t)) _biomeTargets.Add((Prettify(t), cx, cy));
                }
            return;
        }

        // One elevation sample per generated chunk centre + nearest-to-centre
        // representative chunk per region (so region stops land INSIDE the region).
        var hc = new Dictionary<(int, int), float>(worldMap.ChunkData.Count);
        var rep = new Dictionary<int, (int X, int Y, double D)>();
        foreach (var (key, geo) in worldMap.ChunkData)
        {
            hc[key] = TerrainHeightField.H(key.X * 16 + 8, key.Y * 16 + 8);
            if (worldMap.Regions.TryGetValue(geo.RegionId, out var r))
            {
                var ccx = (r.Bounds.MinX + r.Bounds.MaxX) / 2.0;
                var ccy = (r.Bounds.MinY + r.Bounds.MaxY) / 2.0;
                var d = (key.X - ccx) * (key.X - ccx) + (key.Y - ccy) * (key.Y - ccy);
                if (!rep.TryGetValue(geo.RegionId, out var cur) || d < cur.D)
                    rep[geo.RegionId] = (key.X, key.Y, d);
            }
        }
        float HC(int cx, int cy) => hc.TryGetValue((cx, cy), out var v) ? v : 0f;

        // Highest peak (fallback), a VISTA shoulder beneath a towering neighbour,
        // and a PASS saddle between higher shoulders — all from the real field.
        (int X, int Y) peak = (0, 0);
        var peakH = float.NegativeInfinity;
        (int X, int Y) valley = (0, 0);
        var valleyH = float.PositiveInfinity;
        (int X, int Y)? hill = null;
        var hillH = float.NegativeInfinity;
        (int X, int Y)? vista = null;
        var vScore = 0f;
        (int X, int Y)? pass = null;
        var pScore = 0f;
        foreach (var (k, h) in hc)
        {
            if (h > peakH) { peakH = h; peak = k; }
            if (h < valleyH && h >= TerrainHeightField.WaterLevel) { valleyH = h; valley = k; }
            // the tallest HILL in NON-mountain country (a real hill, not a peak)
            if (h > hillH && h is >= 12f and < 140f
                && worldMap.ChunkData.TryGetValue(k, out var gk)
                && worldMap.Regions.TryGetValue(gk.RegionId, out var rk)
                && rk.Identity is not ("mountains" or "highlands" or "caverns"))
            { hillH = h; hill = k; }
            // vista/pass windows rescaled for the megascale peaks (~600-680u)
            if (h is >= 40f and <= 180f)
            {
                var near = 0f;
                for (var dy = -3; dy <= 3; dy++)
                    for (var dx = -3; dx <= 3; dx++)
                        near = Math.Max(near, HC(k.Item1 + dx, k.Item2 + dy));
                if (near > 240f && near - h > vScore) { vScore = near - h; vista = k; }
            }
            if (h is >= 56f and <= 220f)
            {
                var ax = Math.Min(HC(k.Item1 - 2, k.Item2), HC(k.Item1 + 2, k.Item2)) - h;
                var ay = Math.Min(HC(k.Item1, k.Item2 - 2), HC(k.Item1, k.Item2 + 2)) - h;
                var s = Math.Max(ax, ay);
                if (s > pScore && s > 36f) { pScore = s; pass = k; }
            }
        }

        // SUPERLATIVE LANDMARKS — the extremes of the real elevation field.
        _biomeTargets.Add(($"The Tallest Peak · {peakH:F0}u", peak.X, peak.Y));
        if (vista is { } vv)
            _biomeTargets.Add(($"Mountain Vista · {RegionName(worldMap, vv)}", vv.X, vv.Y));
        if (pass is { } pp) _biomeTargets.Add(("The Mountain Pass", pp.X, pp.Y));
        if (valleyH < float.PositiveInfinity)
            _biomeTargets.Add(($"The Deepest Valley · {valleyH:F0}u", valley.X, valley.Y));
        if (hill is { } hh)
            _biomeTargets.Add(($"The Highest Hill · {hillH:F0}u", hh.X, hh.Y));

        var (shore, lakeSize) = FindLargestWater(hc);
        if (shore is { } sh && lakeSize >= 3) _biomeTargets.Add(("The Great Lake", sh.X, sh.Y));

        void AddRegion(string identity, string label)
        {
            Game1.Core.World.Geography.RegionData? best = null;
            foreach (var r in worldMap.Regions.Values)
                if (r.Identity == identity
                    && (best is null || r.ChunkCount > best.ChunkCount))
                    best = r;
            if (best is not null && rep.TryGetValue(best.RegionId, out var c))
                _biomeTargets.Add(($"{best.Name} · {label}", c.X, c.Y));
        }
        AddRegion("forest", "Deep Forest");
        AddRegion("plains", "Open Plains");
        AddRegion("highlands", "The Highlands");
        AddRegion("marshlands", "The Marshes");

        // Quarry pit + cave mouth — nearest to origin so they're a modest trek.
        AddNearestChunk(worldMap, t => t == "quarry", "The Quarry");
        AddNearestCave(worldMap);
    }

    private void AddNearestChunk(Game1.Core.World.Geography.WorldMap map,
        System.Func<string, bool> match, string label)
    {
        (int X, int Y)? nearest = null;
        var bd = double.MaxValue;
        foreach (var (k, geo) in map.ChunkData)
        {
            if (!match(geo.ChunkType)) continue;
            var d = (double)k.X * k.X + (double)k.Y * k.Y;
            if (d < bd) { bd = d; nearest = k; }
        }
        if (nearest is { } n) _biomeTargets.Add((label, n.X, n.Y));
    }

    private void AddNearestCave(Game1.Core.World.Geography.WorldMap map)
    {
        (int X, int Y)? nearest = null;
        var bd = double.MaxValue;
        foreach (var (k, _) in map.ChunkData)
        {
            if (!TerrainHeightField.IsCaveChunk(k.X, k.Y)) continue;
            var d = (double)k.X * k.X + (double)k.Y * k.Y;
            if (d < bd) { bd = d; nearest = k; }
        }
        if (nearest is { } n) _biomeTargets.Add(("Cave Mouth", n.X, n.Y));
    }

    private static string RegionName(Game1.Core.World.Geography.WorldMap map,
        (int X, int Y) c)
    {
        if (map.ChunkData.TryGetValue(c, out var g)
            && map.Regions.TryGetValue(g.RegionId, out var r) && r.Name.Length > 0)
            return r.Name;
        return "the Range";
    }

    /// <summary>Largest connected below-water body; returns a dry shore chunk to
    /// land on (so "Great Lake" drops you at the water's edge, not in it).</summary>
    private static ((int X, int Y)? Shore, int Size) FindLargestWater(
        Dictionary<(int, int), float> hc)
    {
        var water = new HashSet<(int, int)>();
        foreach (var (k, h) in hc)
            if (h < TerrainHeightField.WaterLevel) water.Add(k);

        var visited = new HashSet<(int, int)>();
        (int, int)? bestShore = null;
        var bestSize = 0;
        foreach (var start in water)
        {
            if (visited.Contains(start)) continue;
            var comp = new List<(int, int)>();
            var stack = new Stack<(int, int)>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var c = stack.Pop();
                if (!water.Contains(c) || !visited.Add(c)) continue;
                comp.Add(c);
                stack.Push((c.Item1 - 1, c.Item2));
                stack.Push((c.Item1 + 1, c.Item2));
                stack.Push((c.Item1, c.Item2 - 1));
                stack.Push((c.Item1, c.Item2 + 1));
            }
            if (comp.Count <= bestSize) continue;
            bestSize = comp.Count;
            bestShore = comp[0];
            foreach (var w in comp)
            {
                var found = false;
                foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                {
                    var nb = (w.Item1 + dx, w.Item2 + dy);
                    if (hc.TryGetValue(nb, out var nh)
                        && nh >= TerrainHeightField.WaterLevel)
                    { bestShore = nb; found = true; break; }
                }
                if (found) break;
            }
        }
        return (bestShore, bestSize);
    }

    /// <summary>F5/F6: teleport the player to the next/previous distinct biome,
    /// naming the terrain we land in.</summary>
    private void TeleportBiome(int dir)
    {
        if (_biomeTargets.Count == 0) return;
        _biomeIndex = ((_biomeIndex + dir) % _biomeTargets.Count
                       + _biomeTargets.Count) % _biomeTargets.Count;
        var (name, cx, cy) = _biomeTargets[_biomeIndex];
        TeleportToChunk(cx, cy,
            $"{name}   [{_biomeIndex + 1}/{_biomeTargets.Count}]");
    }

    /// <summary>Rebuild ground at (cx, cy) and drop the player in from above so
    /// they always land ON the surface. Shared by the F5/F6 tour and map clicks.</summary>
    public void TeleportToChunk(int cx, int cy, string label)
    {
        if (_player is null) return;
        RecenterWorld?.Invoke(cx, cy);   // build ground at the destination FIRST
        var wx = cx * 16 + 8.0;
        var wy = cy * 16 + 8.0;
        _player.TeleportTo(new Vector3((float)wx,
            TerrainHeightField.H(wx, wy) + 6f, (float)wy));
        _lastEvent = $"⇒ {label}   (chunk {cx}, {cy})";
        _fx?.FloatText(_player.GlobalPosition + new Vector3(0, 1.8f, 0),
            label, new Color(1f, 0.95f, 0.6f), 1.6f);
    }

    private void SpawnEnemy(EnemyDefinition def, (double X, double Y) pos,
                            (long X, long Y) chunk, SpawnReason reason = SpawnReason.Streamed)
    {
        var runtime = new EnemyRuntime(def, pos, chunk, _rng)
        {
            // Reactive collision: the certified MoveTowards slides around
            // non-walkable tiles once this oracle is supplied.
            IsWalkable = IsTileWalkable,
        };
        var entityId = $"enemy_{_enemies.Count}_{def.EnemyId}";

        var size = (float)def.VisualSize;
        var color = CategoryColors.GetValueOrDefault(def.Category,
            new Color(0.8f, 0.3f, 0.3f));
        var node = new Node3D { Name = entityId };
        // Figure, not Get: the entity art is masked into a body so the creature does not read
        // as a framed painting standing in a field. Item icons keep the raw path - they are
        // drawn flat in 2D UI where a square IS the right shape.
        var tex = IconCache.Figure(def.IconPath);
        var s = 1.0f * size;

        // Meshes live under a visual root that can lunge (attack anim).
        var visual = new Node3D { Name = "vis" };
        node.AddChild(visual);
        var (bodyMat, sideMats) = BillboardCube.Build(visual, s, color, tex);
        node.Position = new Vector3((float)pos.X, 0, (float)pos.Y);

        // Name + HP readout above the head (the game's enemy nameplates)
        var label = new Label3D
        {
            Text = def.Name,
            FontSize = 30,
            OutlineSize = 10,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            // depth-tested (walls/terrain occlude it) + shown only when near — a
            // quiet resource-style nameplate, not an always-on gamertag through walls.
            NoDepthTest = false,
            Visible = false,
            Position = new Vector3(0, 1.2f * size + 0.55f, 0),
        };
        node.AddChild(label);
        AddChild(node);

        _hitboxes.RegisterHurtbox(entityId, runtime.HurtboxRadius);

        var live = new LiveEnemy
        {
            Runtime = runtime, Node = node, EntityId = entityId, Label = label,
            SideMats = sideMats, BodyMat = bodyMat, Visual = visual,
            Spawn = reason, Art = tex,
        };
        _enemies.Add(live);
        _runtimes.Add(runtime);
        _byId[entityId] = live;

        // The sprite or cube above is built in every arm and stays drawn until the body is Ready and the
        // enemy is idle (D43). A body is made only when this arm will show one: the Sprite arm keeps its
        // sprites, and an art-less species has no sprite to keep (7.1 SpawnEnemy row, 7.3).
        if (Mode != BodyMode.Sprite || tex is null) AttachBody(live);
    }

    /// <summary>Quick forward lunge toward the player when an enemy strikes
    /// (2D enemies had a visible attack move). Tweens the visual root, which
    /// is independent of the sim-driven node position.</summary>
    private void LungeEnemy(LiveEnemy e, (double X, double Y) playerSim)
    {
        if (e.Visual is null) return;
        var dx = playerSim.X - e.Runtime.Position[0];
        var dy = playerSim.Y - e.Runtime.Position[1];
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 0.01) return;
        var reach = new Vector3((float)(dx / len) * 0.55f, 0,
                                (float)(dy / len) * 0.55f);
        var t = CreateTween();
        e.Visual.Position = Vector3.Zero;
        t.TweenProperty(e.Visual, "position", reach, 0.08f)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        t.TweenProperty(e.Visual, "position", Vector3.Zero, 0.18f)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
    }

    /// <summary>WorldBootstrap registers each certified chunk resource with its
    /// visual so gathering can deplete/respawn it live. The pick radius/centre
    /// (stored as node meta) lets the click ray-pick match the real visual size
    /// — so clicking a big tree's canopy registers, not just its base.</summary>
    public void RegisterResource(NaturalResourceRuntime node, Node3D visual,
                                 float pickRadius = 1.0f, float pickCenterY = 0.6f)
    {
        visual.SetMeta("pr", pickRadius);
        visual.SetMeta("pcy", pickCenterY);
        _resources.Add((node, visual));
    }

    /// <summary>Drop every resource handle — called before the streamed window's
    /// resource visuals are freed and re-placed, so no stale/freed node is touched.</summary>
    public void ClearResources()
    {
        _resources.Clear();
        _blockedTiles.Clear();
        _resTarget = null;
        if (_resIcon is not null) _resIcon.Visible = false;
        if (_resName is not null) _resName.Visible = false;
    }

    /// <summary>Drop every streamed NPC handle before the window's "Npcs" node is
    /// freed and re-placed — recenters happen far from any conversation, so no
    /// active dialogue target is lost.</summary>
    public void ClearNpcs() => _npcs.Clear();

    /// <summary>Despawn every streamed enemy (before the window recenters): free the
    /// visual nodes, unregister their hurtboxes, and clear the runtime lists IN
    /// PLACE so the orchestrator's ActiveEnemies and the skill manager's live-enemy
    /// view (both alias _runtimes) stay valid.
    ///
    /// Every attack object an enemy owns is retired here too, exactly as a kill retires it (ApplyPlayerHit's
    /// death branch), because none of them is a child of the enemy's node and so none of them goes with it.
    /// The telegraph is a SweptAttack parented to this CombatWorld: freeing the enemy left it alive and
    /// never finished, holding its Critical slot and its rig's EnemyTell slot for the rest of the session -
    /// one pair per enemy that happened to be winding up when the window recentred or F11 handed the world
    /// back. Critical is never refused, so nothing broke visibly; the leak only ratcheted the readout and
    /// the tell pool. The strike in flight is the same story one step later, and worse: its carrier keeps
    /// being tested, and the roster respawned straight after this reuses entity ids
    /// (enemy_{index}_{def}), so a stale blade could resolve through ApplyEnemyHit as the NEW enemy of the
    /// same id and land a hit nothing on screen threw. Cancelled here by owner id, which is safe at this
    /// one point - every enemy carrying that id is being cleared, so any carrier wearing it is stale.
    /// The aura, body, portrait and label are children of e.Node and are freed with it.
    /// </summary>
    public void ClearStreamedEnemies()
    {
        foreach (var e in _enemies)
        {
            _hitboxes.UnregisterHurtbox(e.EntityId);
            e.Telegraph?.Finish();
            e.Telegraph = null;
            e.PendingSweep = null;
            CancelSweepsOwnedBy(e.EntityId);
            e.StrikeInst = null;
            e.StrikeVis = null;
            e.Node.QueueFree();
        }
        _enemies.Clear();
        _runtimes.Clear();
        _byId.Clear();
    }

    /// <summary>Spawn hostiles for the window centred on (cCX,cCY) — the SAME
    /// certified spawn the origin used, now streamed so the frontier has enemies
    /// too. Geographic danger drives tier/count; a safe zone rings the world spawn.
    /// (Glue placement only — every combat rule the enemies then run is certified.)</summary>
    public void StreamEnemies(int cCX, int cCY)
    {
        ClearStreamedEnemies();
        if (_enemyDb is null || _enemyBiomes is null) return;

        var spawned = 0;
        for (var cy = cCY - _enemyChunkRadius; cy <= cCY + _enemyChunkRadius; cy++)
            for (var cx = cCX - _enemyChunkRadius; cx <= cCX + _enemyChunkRadius; cx++)
            {
                int tier;
                if (_enemyWorldMap?.GetChunkData(cx, cy) is { } geo)
                {
                    var danger = (int)geo.DangerLevel;   // Tranquil/Peaceful skip
                    if (danger <= 2) continue;
                    tier = danger <= 4 ? 1 : 2;
                }
                else
                {
                    var chunkType = _enemyBiomes.GetChunkType(cx, cy);
                    if (!chunkType.Contains("dangerous") && !chunkType.Contains("rare"))
                        continue;
                    tier = chunkType.Contains("rare") ? 2 : 1;
                }
                var pool = _enemyDb.EnemiesByTier.GetValueOrDefault(tier)
                           ?? _enemyDb.EnemiesByTier.GetValueOrDefault(1);
                if (pool is null || pool.Count == 0) continue;

                var count = _spawnRng.RandInt(1, 3);
                for (var i = 0; i < count && spawned < 150; i++)
                {
                    var def = _spawnRng.Choice(pool);
                    var ex = cx * 16 + (double)_spawnRng.RandInt(2, 13);
                    var ey = cy * 16 + (double)_spawnRng.RandInt(2, 13);
                    // no-spawn safe zone around the player's world spawn (item 3)
                    var dx = ex - TerrainHeightField.SpawnX;
                    var dy = ey - TerrainHeightField.SpawnY;
                    if (dx * dx + dy * dy < SpawnSafeRadius * SpawnSafeRadius)
                        continue;
                    SpawnEnemy(def, (ex, ey), (cx, cy), SpawnReason.Streamed);
                    spawned++;
                }
            }
    }

    /// <summary>Enable/disable a resource's colliders (its "rbody" StaticBody
    /// children) — off while depleted so a chopped tree/rock leaves no wall.</summary>
    private static void SetResourceSolid(Node3D visual, bool solid)
    {
        foreach (var child in visual.GetChildren())
            if (child is StaticBody3D sb)
                sb.CollisionLayer = solid ? 1u : 0u;
    }

    /// <summary>Show a resource's icon + name ONLY when the player is near it: the
    /// nearest undepleted resource within range gets a floating nameplate that
    /// fades with distance. Replaces the always-on per-resource "cards" that
    /// cluttered the world.</summary>
    private void UpdateResourceNameplate((double X, double Y) playerSim)
    {
        if (_resIcon is null || _resName is null) return;
        const double showRange = 9.0;
        NaturalResourceRuntime? best = null;
        Node3D? bestVis = null;
        var bestD = showRange;
        foreach (var (node, vis) in _resources)
        {
            if (node.Depleted) continue;
            var dx = node.Position.X - playerSim.X;
            var dy = node.Position.Y - playerSim.Y;
            var d = Math.Sqrt(dx * dx + dy * dy);
            if (d < bestD) { bestD = d; best = node; bestVis = vis; }
        }
        if (best is null || bestVis is null)
        {
            _resIcon.Visible = false; _resName.Visible = false; _resTarget = null;
            return;
        }
        if (bestVis != _resTarget)
        {
            _resTarget = bestVis;
            var tex = IconCache.Get($"resources/{best.ResourceType}.png")
                      ?? IconCache.Get($"resources/{best.ResourceType}_node.png");
            _resIcon.Texture = tex;
            if (tex is not null) _resIcon.PixelSize = 1.3f / Math.Max(1, tex.GetHeight());
            _resName.Text = $"{Prettify(best.ResourceType)}  ·  T{best.Tier}";
        }
        var pr = bestVis.GetMeta("pr", 1.0f).AsSingle();
        var basePos = bestVis.GlobalPosition + Vector3.Up * (pr * 1.7f + 1.1f);
        _resName.Position = basePos;
        _resIcon.Position = basePos + Vector3.Up * 1.0f;
        var fade = (float)Math.Clamp(1.0 - (bestD - 5.0) / 4.0, 0.4, 1.0);
        _resIcon.Visible = _resIcon.Texture is not null;
        _resName.Visible = true;
        _resIcon.Modulate = new Color(1, 1, 1, fade);
        _resName.Modulate = new Color(0.85f, 1f, 0.85f, fade);
    }

    /// <summary>Refresh the resource-occupied tile set (once per frame). Cheap
    /// O(resources); read O(1) by IsTileWalkable across every moving enemy.</summary>
    private void RebuildBlockedTiles()
    {
        _blockedTiles.Clear();
        foreach (var (node, _) in _resources)
        {
            if (node.Depleted) continue;
            _blockedTiles.Add(((long)Math.Floor(node.Position.X),
                               (long)Math.Floor(node.Position.Y)));
        }
    }

    /// <summary>Enemy walkability oracle (world_system.is_walkable analog):
    /// deep water and undepleted-resource tiles block movement. Fed to the
    /// certified EnemyRuntime.MoveTowards, which then slides X-then-Y.</summary>
    private bool IsTileWalkable(Game1.Core.World.Position p)
    {
        if (TerrainHeightField.H(p.X, p.Y) < TerrainHeightField.WaterLevel)
            return false;
        return !_blockedTiles.Contains(
            ((long)Math.Floor(p.X), (long)Math.Floor(p.Y)));
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        // A parity trace scripts the only combat input (build spec §9.4). A stray click or key would
        // be a second, unrecorded input stream, and the hash mismatch it caused would read as a sim
        // nondeterminism. Escape still passes, so a traced session can be paused and closed.
        if (TraceIgnores(@event)) return;

        // Debug keys work anytime (before the menu guard)
        if (@event is InputEventKey { Pressed: true, Echo: false } dbg
            && dbg.PhysicalKeycode is Key.F1 or Key.F2 or Key.F3
                or Key.F4 or Key.F5 or Key.F6 or Key.F7 or Key.F8 or Key.F9 or Key.F10
                or Key.F11 or Key.F12)
        {
            HandleDebugKey(dbg.PhysicalKeycode);
            // CLAIM THE KEY. The bare return let the event keep propagating, and PauseScreen binds
            // save to F8 and load to F9 WITHOUT gating on whether the pause menu is open - so
            // pressing F9 to look at status auras also silently reverted the session to the last
            // save, and F8 wrote one. Combined with a debug room that mutates the character, that is
            // how a cheat becomes permanent.
            GetViewport().SetInputAsHandled();
            return;
        }

        if (UiHub.ScreenOpen) return;   // popup screens swallow world input
        if (@event is InputEventMouseButton
            { ButtonIndex: MouseButton.Left, Pressed: true } click)
            TryClickAction(click.Position);
        if (@event is InputEventKey { PhysicalKeycode: Key.E, Pressed: true, Echo: false })
            TryHarvest();
        if (@event is InputEventKey { Pressed: true, Echo: false } sk
            && sk.PhysicalKeycode is >= Key.Key1 and <= Key.Key5)
            UseSkillSlot((int)sk.PhysicalKeycode - (int)Key.Key1);
        if (@event is InputEventKey { PhysicalKeycode: Key.F, Pressed: true, Echo: false }
            && TalkToNearestNpc())
            // Consume so the SAME F doesn't reach DialogueScreen and close it
            GetViewport().SetInputAsHandled();
    }

    /// <summary>[F] talks to the nearest NPC within its interaction radius
    /// (game_engine.py:916-929; Euclidean, default 3.0). Returns true when a
    /// conversation was opened.</summary>
    private bool TalkToNearestNpc()
    {
        if (_player is null) return false;
        LiveNpc? nearest = null;
        var best = double.PositiveInfinity;
        foreach (var n in _npcs)
        {
            var d = n.Node.GlobalPosition.DistanceTo(_player.GlobalPosition);
            var radius = n.Def?.InteractionRadius ?? 3.0;
            if (d <= radius && d < best)
            {
                best = d;
                nearest = n;
            }
        }
        if (nearest is null) return false;
        Dialogue?.Open(nearest);
        return true;
    }

    /// <summary>F1: toggle a "ghost inventory" of unlimited materials. No
    /// visible slots are used — the certified inventory just reports infinite
    /// materials and crafting skips consumption while it's on.</summary>
    private void ToggleDebugMaterials()
    {
        if (_pc is null) return;
        _pc.Inventory.DebugInfiniteMaterials = !_pc.Inventory.DebugInfiniteMaterials;
        _lastEvent = _pc.Inventory.DebugInfiniteMaterials
            ? "DEBUG: unlimited materials ON — every recipe craftable"
            : "DEBUG: unlimited materials OFF";
    }

    /// <summary>Debug cheats (game_engine.py:1016-1229): F1 give-all-materials
    /// toggle, F2 learn all skills, F3 all titles, F4 max level+stats, F7
    /// toggle infinite durability.</summary>
    private void HandleDebugKey(Key key)
    {
        if (_pc is null) return;
        switch (key)
        {
            case Key.F1:
                ToggleDebugMaterials();
                break;
            case Key.F2:
                if (SkillDb is not null && SkillMgr is not null)
                {
                    foreach (var id in SkillDb.Skills.Keys)
                        SkillMgr.Learn(id, skipChecks: true);
                    var eq = 0;
                    foreach (var id in SkillDb.Skills.Keys)
                    {
                        if (eq >= SkillManager.HotbarSlots) break;
                        SkillMgr.Equip(id, eq++);
                    }
                    _lastEvent = "DEBUG: learned all skills";
                }
                break;
            case Key.F3:
                if (TitleDb is not null)
                {
                    foreach (var t in TitleDb.Titles.Values)
                        if (_pc.Titles.EarnedTitles.All(e => e.TitleId != t.TitleId))
                            _pc.Titles.EarnedTitles.Add(t);
                    _lastEvent = "DEBUG: granted all titles";
                }
                break;
            case Key.F4:
                _pc.Leveling.Level = 30;
                _pc.Leveling.UnallocatedStatPoints += 30;
                _pc.Stats.Strength = _pc.Stats.Defense = _pc.Stats.Vitality =
                    _pc.Stats.Luck = _pc.Stats.Agility = _pc.Stats.Intelligence = 30;
                _pc.MaxHealthValue = 100 + 30 * 15;
                _pc.Health = _pc.MaxHealthValue;
                _pc.Mana = _pc.MaxMana;
                _lastEvent = "DEBUG: max level + stats";
                break;
            case Key.F5:
                TeleportBiome(-1);
                break;
            case Key.F6:
                TeleportBiome(1);
                break;
            case Key.F7:
                if (_player is not null)
                {
                    _player.ToggleFly();
                    _lastEvent = _player.Flying
                        ? "DEBUG: fly ON — WASD + Space/Ctrl (hold Shift = faster); double-tap Space to toggle"
                        : "DEBUG: fly OFF";
                }
                break;
            case Key.F10:
            {
                // The A/B. Both paths are live code, so this is a real comparison rather than a
                // feature flag over a deleted alternative.
                SweptAttacksEnabled = !SweptAttacksEnabled;
                ClearSweeps();
                _lastEvent = SweptAttacksEnabled
                    ? "DEBUG: swept attacks ON (the hitbox travels with the blade)"
                    : "DEBUG: swept attacks OFF (instant hitbox on active frame)";
                break;
            }
            case Key.F9:
            {
                // Statuses only reach an enemy through an ENCHANTED weapon in main/off hand, so on a
                // fresh save nothing ever applies one and the status auras look broken when they are
                // simply never triggered. This applies a spread of them to nearby enemies so the
                // aura, its stack width and its expiry cue can actually be seen.
                if (_player is null) { _lastEvent = "DEBUG: no player"; break; }
                string[] sample = { "burn", "freeze", "poison", "shock", "regeneration" };
                var applied = 0;
                var idx = 0;
                foreach (var le in _enemies)
                {
                    if (!le.Runtime.IsAlive) continue;
                    var d = le.Node.GlobalPosition.DistanceTo(_player.GlobalPosition);
                    if (d > 14f) continue;
                    var tag = sample[idx++ % sample.Length];
                    le.Runtime.StatusManager.ApplyStatus(tag, new JsonObject
                    {
                        ["duration"] = 12.0,
                        ["damage_per_second"] = 3.0,
                    });
                    applied++;
                }
                _lastEvent = applied > 0
                    ? $"DEBUG: applied sample statuses to {applied} nearby enemies (watch the ground rings)"
                    : "DEBUG: no living enemies within 14 tiles";
                break;
            }
            case Key.F8:
                if (_orch is not null)
                {
                    _orch.DebugInfiniteDurability = !_orch.DebugInfiniteDurability;
                    _lastEvent = $"DEBUG: infinite durability "
                                 + (_orch.DebugInfiniteDurability ? "ON" : "OFF");
                }
                break;
            case Key.F11:
                ToggleCombatSandbox();
                break;
            case Key.F12:
                CycleBodyMode();
                break;
        }
    }

    // ==============================================================================================
    // F11 — THE COMBAT SANDBOX
    // ==============================================================================================

    /// <summary>
    /// A room to look at combat in, rather than a mode that changes what combat IS.
    ///
    /// The distinction is the whole design of this. Nothing here touches the damage pipeline, the
    /// attack timings, the hitbox geometry or any balance number: enemies swing exactly as hard and
    /// exactly as often as they do in the world, and the numbers that float off you are the real
    /// ones the certified resolver produced. What the sandbox does is refill what the rules SPEND —
    /// health after a blow has already landed, mana after a cast has already paid for it, cooldowns
    /// after a skill has already gone on one. So every effect you are here to watch is produced by
    /// the shipping path, and the only thing that is false is that you never run out.
    ///
    /// A debug room whose damage pipeline is special teaches you about the debug room.
    /// </summary>
    private void ToggleCombatSandbox()
    {
        if (_pc is null || _player is null) { _lastEvent = "sandbox: no player"; return; }
        _sandbox = !_sandbox;

        if (!_sandbox)
        {
            if (_orch is not null) _orch.DebugInfiniteDurability = false;
            _sandboxBanner?.QueueFree();
            _sandboxBanner = null;
            SuppressStreaming = false;

            // Hand the character back. Learned skills are left alone deliberately - unlearning is
            // not a thing the game models, and knowing a skill is not a stat - but level, stats and
            // max health all go back to what they were, because those are what a save would keep.
            if (_preSandbox is { } was)
            {
                _pc.Leveling.Level = was.Level;
                _pc.Stats.Strength = was.Str; _pc.Stats.Defense = was.Def;
                _pc.Stats.Vitality = was.Vit; _pc.Stats.Luck = was.Lck;
                _pc.Stats.Agility = was.Agi; _pc.Stats.Intelligence = was.Int;
                _pc.MaxHealthValue = was.MaxHp;
                _pc.Health = Math.Min(_pc.Health, _pc.MaxHealthValue);
                _preSandbox = null;
            }
            // Hand the world back its own inhabitants: the arena cleared them to get a clean roster.
            var cx = (int)Math.Floor(_player.Position.X / 16f);
            var cy = (int)Math.Floor(_player.Position.Z / 16f);
            StreamEnemies(cx, cy);
            _lastEvent = "SANDBOX OFF — world enemies restored";
            return;
        }

        // Somewhere flat. Slope is a real combat mechanic here (attacks are height-gated, so a step
        // up a bank can make a swing whiff for reasons that look like a bug), and that is exactly
        // what you do NOT want to be debugging while you are looking at an effect.
        var (ax, ay) = FlattestChunkNear(_player.Position.X, _player.Position.Z, search: 3);
        TeleportToChunk(ax, ay, "COMBAT SANDBOX");

        // Snapshot BEFORE granting anything, so leaving is a real undo rather than a second cheat.
        _preSandbox = (_pc.Leveling.Level, _pc.Stats.Strength, _pc.Stats.Defense, _pc.Stats.Vitality,
                       _pc.Stats.Luck, _pc.Stats.Agility, _pc.Stats.Intelligence, _pc.MaxHealthValue);

        // Everything a fight needs, granted rather than earned - and the hotbar filled with the five
        // skills that actually DO something in a fight. Taking the first five in file order, which is
        // what the F2 debug key does, hands you miners_fury, lumberjacks_rhythm, battle_stance,
        // combat_strike and quick_repair: four gathering buffs and a repair, in a combat room.
        if (SkillDb is not null && SkillMgr is not null)
        {
            foreach (var id in SkillDb.Skills.Keys) SkillMgr.Learn(id, skipChecks: true);
            var ranked = SkillDb.Skills.Values
                .OrderBy(d => d.EffectCategory == "damage" ? 0
                            : d.EffectCategory == "combat" ? 1
                            : d.EffectTarget is "enemy" or "area" ? 2 : 3)
                .ThenBy(d => d.SkillId, StringComparer.Ordinal)
                .Select(d => d.SkillId);
            var eq = 0;
            foreach (var id in ranked)
            {
                if (eq >= SkillManager.HotbarSlots) break;
                SkillMgr.Equip(id, eq++);
            }
        }
        _pc.Leveling.Level = 30;
        _pc.Stats.Strength = _pc.Stats.Defense = _pc.Stats.Vitality =
            _pc.Stats.Luck = _pc.Stats.Agility = _pc.Stats.Intelligence = 30;
        _pc.MaxHealthValue = 100 + 30 * 15;
        if (_orch is not null) _orch.DebugInfiniteDurability = true;

        SuppressStreaming = true;
        ClearStreamedEnemies();
        _sandboxRestockIn = 0;
        ShowSandboxBanner();
        _lastEvent = "SANDBOX ON — hp/mana pinned, cooldowns cleared, roster self-restocks. F11 to leave.";
    }

    /// <summary>
    /// Top the resources back up, every tick, AFTER the rules have spent them.
    ///
    /// Order matters and is the reason this sits below the mana/buff tick rather than above it: a
    /// blow has to actually land, roll its crit, subtract its defence and print its real number
    /// before the health goes back. Pinning first would make the sandbox lie about how hard things
    /// hit, which is most of what you would come in here to find out.
    /// </summary>
    private void SandboxUpkeep(double delta)
    {
        if (_pc is null || _player is null) return;

        _pc.Health = _pc.MaxHealthValue;
        _pc.Mana = _pc.MaxMana;
        if (SkillMgr is not null)
            foreach (var ps in SkillMgr.Known.Values)
                ps.CurrentCooldown = 0;

        _sandboxRestockIn -= delta;
        if (_sandboxRestockIn > 0) return;
        _sandboxRestockIn = 1.5;
        RestockSandbox();
    }

    /// <summary>
    /// Keep hostiles on the floor. Self-restocking rather than a respawn key, because the thing you
    /// most want to look at is a kill — and a room that empties out the moment you are good at it is
    /// a room you have to keep leaving.
    /// </summary>
    private void RestockSandbox()
    {
        if (_enemyDb is null || _player is null) return;

        var psim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);

        // Reap the dead first. Nothing in the Godot build ever frees a corpse, so an arena that
        // restocks every 1.5 seconds would grow the enemy list, the node count and the per-tick pose
        // pass without bound for as long as you stood in it.
        for (var i = _enemies.Count - 1; i >= 0; i--)
        {
            var e = _enemies[i];
            if (e.Runtime.IsAlive || e.Runtime.TimeSinceDeath < e.Runtime.CorpseLifetime) continue;
            _hitboxes.UnregisterHurtbox(e.EntityId);
            e.Node.QueueFree();
            _enemies.RemoveAt(i);
            _runtimes.Remove(e.Runtime);
            _byId.Remove(e.EntityId);
        }

        var alive = 0;
        foreach (var le in _enemies)
        {
            if (!le.Runtime.IsAlive) continue;
            if (le.Runtime.DistanceTo(psim) <= SandboxArenaRadius) alive++;
        }
        if (alive >= SandboxRoster) return;

        // Cycle the pool rather than sampling it, so a session shows you every archetype the build
        // has instead of whichever three the RNG likes. Tier 2 is included: the higher tiers are
        // where the ability tags that drive the richer tells live.
        var pool = new List<EnemyDefinition>();
        for (var tier = 1; tier <= 4; tier++)
            if (_enemyDb.EnemiesByTier.GetValueOrDefault(tier) is { Count: > 0 } t)
                pool.AddRange(t);
        if (pool.Count == 0) return;

        for (var i = alive; i < SandboxRoster; i++)
        {
            var def = pool[_sandboxCycle % pool.Count];
            // Spread them around the ring rather than stacking: overlapping telegraphs on the same
            // bearing are unreadable, and reading the telegraph is the point.
            // Walk the bearing until the tile is somewhere a creature can stand. The flat-chunk
            // search below already refuses water and blocked tiles; spawning without the same test
            // put hostiles in the sea, where they are alive, hostile and unreachable.
            var ex = psim.X;
            var ey = psim.Y;
            var placed = false;
            for (var attempt = 0; attempt < 8 && !placed; attempt++)
            {
                var a = Mathf.Tau * (((_sandboxCycle + attempt * 3) * 0.618f) % 1f);
                ex = psim.X + Math.Cos(a) * SandboxSpawnRing;
                ey = psim.Y + Math.Sin(a) * SandboxSpawnRing;
                placed = IsTileWalkable(new Game1.Core.World.Position(ex, ey));
            }
            _sandboxCycle++;
            if (!placed) continue;
            SpawnEnemy(def, (ex, ey),
                       ((long)Math.Floor(ex / 16.0), (long)Math.Floor(ey / 16.0)), SpawnReason.Sandbox);
        }
    }

    /// <summary>
    /// A debug mode you can forget you are in is a trap — every number you read afterwards is wrong
    /// and nothing on screen says so. This is the smallest thing that prevents it.
    /// </summary>
    private void ShowSandboxBanner()
    {
        _sandboxBanner?.QueueFree();
        var layer = new CanvasLayer { Layer = 50 };
        AddChild(layer);
        _sandboxBanner = new Label
        {
            Text = "COMBAT SANDBOX   hp/mana pinned - cooldowns cleared - roster restocks - F11 to leave",
            Modulate = new Color(1f, 0.82f, 0.35f),
        };
        _sandboxBanner.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _sandboxBanner.Position = new Vector2(-330, 8);
        layer.AddChild(_sandboxBanner);
        _sandboxBanner.TreeExiting += () => layer.QueueFree();
    }

    /// <summary>
    /// The flattest chunk within <paramref name="search"/> of here, scored by how far the terrain
    /// strays from its own mean over a coarse grid. Flat matters because attacks are height-gated:
    /// on a bank, a swing that looks like it connects is refused by the gate, and you would spend
    /// the session debugging the effect rather than watching it.
    /// </summary>
    private (int Cx, int Cy) FlattestChunkNear(double wx, double wy, int search)
    {
        var bcx = (int)Math.Floor(wx / 16.0);
        var bcy = (int)Math.Floor(wy / 16.0);
        var best = (Cx: bcx, Cy: bcy);
        var bestScore = double.MaxValue;

        for (var cy = bcy - search; cy <= bcy + search; cy++)
            for (var cx = bcx - search; cx <= bcx + search; cx++)
            {
                var sum = 0.0;
                var sumSq = 0.0;
                var n = 0;
                var walkable = true;
                for (var gy = 2; gy <= 14 && walkable; gy += 4)
                    for (var gx = 2; gx <= 14; gx += 4)
                    {
                        var x = cx * 16 + gx + 0.5;
                        var y = cy * 16 + gy + 0.5;
                        if (!IsTileWalkable(new Game1.Core.World.Position(x, y))) { walkable = false; break; }
                        var h = TerrainHeightField.H(x, y);
                        sum += h; sumSq += h * h; n++;
                    }
                if (!walkable || n == 0) continue;
                var mean = sum / n;
                var variance = sumSq / n - mean * mean;
                // Prefer flat, then near — a perfectly flat chunk eight chunks away is a worse arena
                // than a nearly flat one next door, because getting there streams half the world.
                var dist = Math.Abs(cx - bcx) + Math.Abs(cy - bcy);
                var score = variance + dist * 0.08;
                if (score >= bestScore) continue;
                bestScore = score;
                best = (cx, cy);
            }
        return best;
    }

    /// <summary>Keys 1-5: activate hotbar slot, aiming at the mouse's world
    /// position (game_engine.py:974-1015).</summary>
    private void UseSkillSlot(int slot)
    {
        if (SkillMgr is null || _player is null || _pc is null) return;

        (double X, double Y)? mouseWorld = null;
        var cam = GetViewport().GetCamera3D();
        if (cam is not null)
        {
            var mp = GetViewport().GetMousePosition();
            var o = cam.ProjectRayOrigin(mp);
            var d = cam.ProjectRayNormal(mp);
            if (Math.Abs(d.Y) > 1e-4)
            {
                var t = (_player.Position.Y - o.Y) / d.Y;
                if (t is > 0 and < 120)
                {
                    var p = o + d * (float)t;
                    mouseWorld = (p.X, p.Z);
                }
            }
        }

        _pc.SetPositionXY(_player.Position.X, _player.Position.Z);
        var skillId = SkillMgr.Equipped[slot];
        var def = skillId is not null ? SkillDb?.Skills.GetValueOrDefault(skillId) : null;
        var (ok, msg) = SkillMgr.UseSkill(slot, mouseWorld);
        _lastEvent = msg;
        _fx?.FloatText(_player.GlobalPosition, msg,
            ok ? new Color(0.6f, 1f, 0.6f) : new Color(1f, 0.6f, 0.6f), 0.8f);
        if (ok)
        {
            _hands?.PlayAttack();   // cast gesture
            SpawnSkillVfx(def, mouseWorld);
        }
    }

    /// <summary>Modular 3D skill effect keyed on the skill's geometry tags
    /// (circle/beam/cone/chain/single) + element color — the 2D
    /// attack_effects port.</summary>
    private void SpawnSkillVfx(SkillDefinition? def, (double X, double Y)? mouse)
    {
        if (def is null || _player is null || _skillVfx is null) return;

        var origin = _player.GlobalPosition;
        Vector3 target;
        if (mouse is { } m)
            target = new Vector3((float)m.X, TerrainHeightField.H(m.X, m.Y), (float)m.Y);
        else
        {
            var fwd = -(GetViewport().GetCamera3D()?.GlobalTransform.Basis.Z
                        ?? Vector3.Forward);
            fwd.Y = 0;
            target = origin + fwd.Normalized() * 4f;
        }

        var tags = def.CombatTags is JsonArray ct
            ? ct.Select(t => t?.GetValue<string>() ?? "").Where(t => t.Length > 0).ToList()
            : new List<string>();

        // One derived call. The effect is assembled from what the SKILL IS — its verb, domain,
        // magnitude, target, duration, tier and rarity — so two skills are alike only where they are
        // genuinely alike. Adding a skill costs nothing here; this call site never grows.
        var effect = _pendingSkillEffect;
        _pendingSkillEffect = null;

        // THE CARRIER CARRIES ITS OWN LOOK. The ring is compiled inside SkillManager.InstantAoe,
        // which is handed a radius and nothing else, so it cannot know what element it is; the skill
        // definition only comes back into scope here. Setting the presentation tags ON the carrier
        // rather than passing them alongside it keeps the one-object property the whole design rests
        // on: what hits and what is drawn are the same thing and travel together.
        //
        // The damage tags in DamageContext are deliberately NOT touched - they are composed into
        // damage by the certified pipeline, and changing them would be a balance change wearing a
        // rendering change's clothes.
        // ONE resolution, used by both halves. The director repaints the assembly from an explicit
        // combat tag when a skill carries one, and falls back to the domain palette otherwise; asking
        // SkillGrammar alone here would have answered the domain for a skill that declares itself
        // shadow or arcane, so the assembly and the ring that damages through it would disagree about
        // their element — the exact failure this field was added to close, reintroduced one line down
        // from the fix.
        if (effect is not null)
            effect.VisualTags = new List<string>
            { VfxDirector.ElementIn(tags) ?? SkillGrammar.ElementFor(def) };

        // The skill carrier's SweepSpec.Strike is deliberately left NULL, and that is the whole of
        // what this paragraph does. A spell is not a limb: there is no verb, no creature family and
        // no body for a rig to start at, so the honest answer is no rig and one info log rather than
        // a plausible generic one. Filling it in with something defensible - the caster's "family",
        // the skill's verb word - is exactly how a vocabulary meant for bodies ends up describing
        // things that have none.
        //
        // One call. When the skill has a carrier the director draws THAT and spawns it through this
        // hook when the visual arrives, so the hit region and the picture are the same object at the
        // same moment. When it has none, the skill is a stat change on the caster and is drawn there.
        VfxDirector.PlaySkill(
            this, _player, def, tags, origin, target,
            coneRange: ParamF(def, "cone_range", 3f),
            effect: effect,
            spawnEffect: carrier => SpawnSweep(
                carrier,
                carrier.VisualTags.Count > 0 ? carrier.VisualTags : new List<string> { "physical" },
                VfxBudget.Priority.PlayerTell,
                (float)carrier.OriginZ + 0.08f));
    }

    private static float ParamF(SkillDefinition def, string key, float fallback)
    {
        if (def.CombatParams is JsonObject o && o[key] is JsonValue v
            && v.TryGetValue<double>(out var d))
            return (float)d;
        return fallback;
    }

    /// <summary>Skill kills: EXP via the certified reward calc + loot to
    /// inventory (skill_manager.py:1023-1049).</summary>
    private void HandleSkillKill(EnemyRuntime rt)
    {
        if (_orch is null || _pc is null) return;
        var exp = _orch.CalculateExpReward(rt);
        _pc.Leveling.AddExp((int)exp);
        foreach (var (materialId, qty) in rt.GenerateLoot())
            _pc.Inventory.AddItem(materialId, (int)qty);
        _lastEvent = $"killed {rt.Definition.Name} by skill! +{exp} exp";
    }

    /// <summary>Rolled-performance fallback for disciplines with no
    /// minigame overlay registered.</summary>
    public CraftResult? CraftRecipe(Recipe recipe) =>
        CraftRecipe(recipe, 0.4 + _craftRng.NextDouble() * 0.6);

    /// <summary>Certified craft with an explicit minigame performance.</summary>
    public CraftResult? CraftRecipe(Recipe recipe, double performance)
    {
        if (_crafting is null) return null;
        var result = _crafting.Craft(recipe, performance);
        _lastEvent = result.Success
            ? $"{result.Message} [perf {performance:F2}]"
            : result.Message;
        if (result.Success && _player is not null)
            _fx?.FloatText(_player.GlobalPosition, result.Message,
                new Color(0.5f, 1f, 0.55f), 0.8f);
        return result;
    }

    /// <summary>Unified LMB: ray-picks NPCs / resources / enemies (nearest
    /// along the ray) — talk, gather, or attack. Empty click swings at air.</summary>
    private void TryClickAction(Vector2 mousePos)
    {
        if (_player is null || _pc is null) return;
        var camera = GetViewport().GetCamera3D();
        if (camera is null) return;

        var origin = camera.ProjectRayOrigin(mousePos);
        var dir = camera.ProjectRayNormal(mousePos);

        LiveEnemy? hitEnemy = null;
        (NaturalResourceRuntime Node, Node3D Visual)? hitRes = null;
        LiveNpc? hitNpc = null;
        var bestT = 80f;

        foreach (var e in _enemies)
        {
            if (!e.Runtime.IsAlive) continue;
            var size = (float)e.Runtime.Definition.VisualSize;
            var center = e.Node.GlobalPosition + new Vector3(0, 0.6f * size, 0);
            if (RayHit(origin, dir, center, 0.45f * size + 0.35f) is { } t && t < bestT)
            { bestT = t; hitEnemy = e; hitRes = null; hitNpc = null; }
        }
        foreach (var r in _resources)
        {
            if (r.Node.Depleted) continue;
            var pr = r.Visual.GetMeta("pr", 1.0f).AsSingle();
            var pcy = r.Visual.GetMeta("pcy", 0.6f).AsSingle();
            var rc = r.Visual.GlobalPosition + new Vector3(0, pcy, 0);
            if (RayHit(origin, dir, rc, pr) is { } t && t < bestT)
            { bestT = t; hitRes = r; hitEnemy = null; hitNpc = null; }
        }
        foreach (var n in _npcs)
        {
            var center = n.Node.GlobalPosition + new Vector3(0, 0.9f, 0);
            if (RayHit(origin, dir, center, 0.8f) is { } t && t < bestT)
            { bestT = t; hitNpc = n; hitEnemy = null; hitRes = null; }
        }
        (string Type, int Tier, Node3D Node)? hitStation = null;
        foreach (var s in _stations)
        {
            var center = s.Node.GlobalPosition + new Vector3(0, 0.7f, 0);
            if (RayHit(origin, dir, center, 1.0f) is { } t && t < bestT)
            { bestT = t; hitStation = s; hitNpc = null; hitEnemy = null; hitRes = null; }
        }

        if (hitStation is { } st)
        {
            // Out-of-range station clicks are SILENT (character.py:1412-1415)
            var d = st.Node.GlobalPosition.DistanceTo(_player.GlobalPosition);
            if (d <= _pc.InteractionRange)
            {
                CraftingUi?.OpenAtStation(st.Type, st.Tier);
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (hitNpc is not null)
        {
            var d = hitNpc.Node.GlobalPosition.DistanceTo(_player.GlobalPosition);
            if (d <= _pc.InteractionRange + 1.0)
            {
                Dialogue?.Open(hitNpc);
                // Consume so the opening click doesn't also advance dialogue
                GetViewport().SetInputAsHandled();
            }
            else _lastEvent = $"too far to talk to {hitNpc.Name}";
            return;
        }
        if (hitRes is { } res)
        {
            HarvestNode(res.Node, res.Visual);
            return;
        }

        // Enemy or air: face the click, refuse an out-of-reach target, then swing or buffer (ClickAt, in
        // CombatWorld.Weapons.cs - the same statements in the same order, plus the input buffer, D10).
        // An air click with a bow aims at the ground point under the cursor (AirAim, D27); every other
        // class keeps the ray's own heading, as before.
        var playerSim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);
        ClickAt(hitEnemy, AirAim(origin, dir), playerSim);
    }

    /// <summary>
    /// The click path's reach guard (weapon spec D4): a swing at an enemy starts only within the held
    /// strike's GateReach plus the target's own hurtbox and half a tile of grace. One definition, because
    /// the parity trace's scripted swing stands behind this same guard - a trace that swung at targets a
    /// click refuses would be measuring a game nobody plays, and a copy of the sum would drift from this one.
    ///
    /// GateReach comes from the same strike the swing compiles from (CurrentStrike, which honours
    /// WEAPON_PROFILES), so the gate and the carrier can never disagree about reach: for an arc class it is
    /// the class Radius, which keeps the gate 0.3 tiles inside what the carrier can touch; for the bow it is
    /// the arrow's contact limit minus 0.8, the same 0.3-tile margin (PlayerStrikeTests pins both). It is an
    /// instance method now because the reach depends on what is in the hand. The expression keeps the old
    /// operand order (reach + hurtbox + 0.5), so for bare hands, whose GateReach is exactly 1.8, it is
    /// bit-identical to the old hand-kept 1.8 sum and the bare trace cannot move.
    /// </summary>
    private bool OutOfSwingReach(LiveEnemy target, (double X, double Y) playerSim)
        => target.Runtime.DistanceTo(playerSim) > CurrentStrike().GateReach + target.Runtime.HurtboxRadius + 0.5;

    /// <summary>
    /// Begin a melee swing - or, with a bow, a shot - at <paramref name="hitEnemy"/> (null = at air).
    ///
    /// Extracted from the click handler so the swing is reachable by something other than a mouse:
    /// the boot self-test drives this exact method, which is the only way a headless run can prove
    /// the engine-side wiring works. A self-test that called a near-copy would prove nothing.
    ///
    /// Returns true exactly when the attack state machine ACCEPTED the swing; false on the early return
    /// and on a refusal. The click path needs the answer to decide whether to remember the click for the
    /// input buffer (weapon spec D10, QueueOrSwing in CombatWorld.Weapons.cs); the trace and the combat
    /// self-test call this as a statement and ignore it, exactly as before.
    ///
    /// THE SWAP (weapon spec W2a-ii). Every swing used to compile from one boot-time unarmed definition,
    /// whatever was held. It now compiles from the held item's own class row through PlayerStrikes: arc,
    /// the four timings and the reach (the WeaponProfiles Radius column) all come from that one row, and
    /// the click gate (OutOfSwingReach) reads the same strike, so reach, arc and timing have one source.
    /// WEAPON_PROFILES=0 swings the old unarmed row instead (PlayStrike, D31).
    /// </summary>
    private bool StartMeleeSwing(LiveEnemy? hitEnemy, (double X, double Y) playerSim)
    {
        if (_player is null || _pc is null) return false;
        var weapon = MainHandWeapon();
        var resolved = PlayerStrikes.Resolve(weapon, _combatData);   // the item's own class: the rig key
        var strike = PlayStrike(resolved);                          // what play swings (D31)
        if (strike.Notice is { } note) WarnOnce("[weapon] " + note);
        var tags = MeleeTags();
        var swing = strike.Attack;
        SweepSpec? compiled = null;

        // The weapon's LOOK and GRADE (weapon spec 4.6 item 4, D15, D18, D22), computed once for both
        // branches. The look is the damage tags plus the elements the enchantments lend; it goes only to
        // what is DRAWN - the carrier's VisualTags, which the spawn, the impact and the number read, and the
        // F10 wedge's colour. DamageContext["tags"] and the ease keep `tags`: an enchantment word in the
        // damage tags would auto-apply its status (damage), and in the ease it would move first contact
        // (fact 20). The grade is amplitude only: an ornament bonus here, an impact scale at hit time.
        var cfg = WeaponFxConfig.Current;
        var (look, lent, notes) = WeaponFxOn
            ? WeaponLook.For(tags, weapon?.Enchantments ?? (IEnumerable<JsonObject>)Array.Empty<JsonObject>(), cfg)
            : (new List<string>(tags), new List<string>(), new List<string>());
        foreach (var n in notes) WarnOnce("[weaponfx] " + n);
        foreach (var w in lent) if (!VisualTheme.Rows.TryGet(w, out _))
            WarnOnce($"[weaponfx] enchantment element '{w}' on '{weapon?.ItemId}' has no visual row");
        var grade = WeaponFxOn && weapon is not null
            ? WeaponGrade.For(weapon.Tier, weapon.Rarity, ItemTooltip.Quality(weapon), cfg)   // Tier is a double; For takes one (spec 3.3)
            : (ImpactScale: 1.0, OrnamentBonus: 0, Notices: new List<string>());   // named: an unnamed literal drops the names
        foreach (var n in grade.Notices) WarnOnce("[weaponfx] " + n);

        if (strike.Projectile is { } proj)
        {
            // D6: compiled now, re-seated at release, in BOTH F10 modes. An arrow is not a limb: no Strike.
            //
            // The arrow is a Point carrier from a FIXED origin travelling MaxRange at Speed (Python's 10
            // tiles at 12 tiles/s, radius 0.3, non-piercing: fact 15), tested against the stretch it flew
            // each tick, so it is tunnel-proof for a target standing still or walking into it (D7c). It
            // carries no StrikeIdentity because LiveCarrierField would hang a 10-tile bow rig on it
            // (fact 17). No re-split either: the windup is the draw, and the flight is paid for AFTER it,
            // as Python's projectile was - an arrow's travel is not a blade's sweep.
            var arrow = SweepCompiler.FromProjectile(proj, "player", playerSim.X, playerSim.Y,
                                                     _player.Position.Y, _playerFacingDeg);
            arrow.HeightGate = CombatHeightGate;
            arrow.DamageContext = new Dictionary<string, object?>
            { ["tags"] = tags, ["baseDamage"] = PlayerStrikes.SwingBaseDamage };
            arrow.VisualTags = look;
            arrow.WeaponFx = true;
            compiled = arrow;
        }
        else if (SweptAttacksEnabled)
        {
            var pz = TerrainHeightField.H(playerSim.X, playerSim.Y);
            var spec = SweepCompiler.FromAttack(
                strike.Attack, "player", playerSim.X, playerSim.Y, pz, _playerFacingDeg,
                PlayerStrikes.SwingEase(tags, VisualTheme.Rows), sweepDir: _swingParity);   // D32: same chain, one home
            spec.HeightGate = CombatHeightGate;
            // The swing keeps the facing it is released with (weapon spec D8, Python parity, fact 12):
            // Python froze its hitbox at the angle captured at spawn, while this owner-anchored carrier
            // re-read _playerFacingDeg every tick - and every click writes that field, refused clicks
            // included - so clicking during the active window steered the blade already in flight. The
            // carrier still follows the player's POSITION, and clicks during the WINDUP still re-aim the
            // pending swing (the release re-seat writes the facing it then holds), as in Python.
            spec.HoldFacing = true;
            spec.DamageContext = new Dictionary<string, object?>
            { ["tags"] = tags, ["baseDamage"] = PlayerStrikes.SwingBaseDamage };
            // The look and the weapon on-hit flag ride the spec because the spec is the object handed to
            // the strike at release (_pendingPlayerSweep). Both are presentation: the look is the damage
            // tags plus any lent enchantment element (D15), and the kernel never reads either - it only
            // copies them onto the contact, where ApplyPlayerHit draws the impact and the procs from them.
            spec.VisualTags = look;
            spec.WeaponFx = true;

            // WHO is swinging and WITH WHAT, attached to the carrier the moment it is compiled.
            //
            // It rides on the spec rather than through a Show parameter because _pendingPlayerSweep
            // hands this SAME object to the strike spawn at the end of the windup: telegraph and
            // strike cannot disagree about the weapon, because there is only one of them. Nothing in
            // the kernel reads SweepSpec.Strike, so no footprint, timing, tag or damage number moves
            // by a hair for any of this.
            //
            // The key is PlayerStrikes.RigKey on the RESOLVED strike (D30: bare hands "", a resolved
            // class its gesture, a claimed-but-unmapped word the marked miss rig - the rule and its
            // reasons live with RigKey). Never `strike`: with WEAPON_PROFILES=0 that is the unarmed row,
            // and a hammer would lose its rig to a fist; with the flag on the two are the same object.
            //
            // The timings are the class attack's OWN numbers (D14), the ones the player now actually
            // swings, so the band, edge speed, front width and fade describe the swing that runs: a
            // hammer reads as a heave because it is one. They are the PRE-RESPLIT numbers by construction:
            // ResplitForSweep below returns a NEW definition and never mutates strike.Attack (the loader's
            // shared instance), which is the player-path half of the ordering rule BeginEnemySweep states
            // for the enemy path.
            spec.Strike = new StrikeIdentity(
                Key: PlayerStrikes.RigKey(resolved, weapon?.ItemType, weapon?.Subtype), Family: "player",
                IdentitySalt: weapon?.ItemId ?? WeaponClass.Unarmed,
                BodyRadius: PlayerHurtboxRadius, VisualSize: 1.0,
                Tier: weapon is null ? 1L : (long)weapon.Tier, Weight: PlayerStrikeWeight,
                DamageMult: strike.Attack.DamageMultiplier,          // D14: the class attack's own numbers,
                ShippedWindupMs: strike.Attack.WindupMs,             // PRE-resplit (ResplitForSweep copies)
                ActiveMs: strike.Attack.ActiveMs,
                RecoveryMs: strike.Attack.RecoveryMs,
                Claimed: strike.Claimed,
                OrnamentBonus: grade.OrnamentBonus);                 // D18: grade as ornament count, never structure

            // Pay for the blade's travel time OUT of the windup. Skipping this would add however long
            // the blade takes to reach the target on TOP of the existing anticipation, so every
            // weapon in the game would silently get slower - a balance change wearing a rendering
            // change's clothes. The contact parameter is derived at the real engagement distance (an
            // air swing engages at the strike's own reach); the plausible-looking constant 0.5 would have
            // cut 60-100ms off instead. The re-split stays linear while the swing is eased, so an eased
            // item lands off its shipped windup by the amount spec 2.2 announces per item (D32, fact 47).
            var engage = hitEnemy is not null ? hitEnemy.Runtime.DistanceTo(playerSim) : strike.Reach;
            swing = SweepCompiler.ResplitForSweep(strike.Attack, spec, engage,
                                                  hitEnemy?.Runtime.HurtboxRadius ?? 0.4);
            compiled = spec;
        }

        // The carrier is armed only if the state machine ACCEPTS the swing.
        //
        // Arming before asking was wrong in a way that only shows up under fast clicking: a click
        // during an existing windup is refused, and the refusal path then cleared _pendingPlayerSweep
        // - discarding the carrier belonging to the swing already in flight. That swing reached its
        // active frame with nothing armed and silently fell back to the static hitbox, so mashing
        // attack quietly turned the feature off mid-fight.
        if (!_playerAttack.StartAttack(swing, new Dictionary<string, object?>())) return false;
        _lastEvent = strike.Projectile is null ? "swing!" : "loose!";
        // The hands move on the swing's own timing (D20): wind up over the windup, strike over the
        // active window, settle over the recovery. `swing` is the definition the machine accepted -
        // post-resplit on the swept path - so the hands strike when the blade does; the old fixed
        // 0.12 s + 0.22 s tween finished before a long windup had even released. Presentation only.
        _hands?.PlayAttack(swing.WindupMs, swing.ActiveMs, swing.RecoveryMs);
        _swingParity = -_swingParity;
        _pendingPlayerSweep = compiled;

        // No instant arc on the swept path. The flash that used to fire HERE fired at click time
        // - before the windup had even elapsed - so what the player saw was never the attack, it
        // was a decoration that happened to point the right way. The swing now draws itself from
        // its own carrier, during the window that carrier is live. The static (F10) path still has
        // nothing else to show, so it keeps a wedge - now the class's own footprint (its subtended arc
        // and outer reach) rather than a fixed 2-tile fan, so the A/B shows the reach it tests. A bow
        // draws none: its arrow flies in both modes.
        if (!SweptAttacksEnabled && strike.Projectile is null)
            _skillVfx?.Wedge(_player.GlobalPosition, -(float)_playerFacingDeg,
                Mathf.DegToRad((float)(SweepCompiler.SubtendedArcDegrees(
                    PlayerStrikes.SwingOffsetForward, strike.Reach, strike.Attack.HitboxArcDegrees) / 2.0)),
                (float)strike.OuterReach, VisualTheme.ColorFor(look));   // D15: the lent element shows on the wedge
        return true;
    }



    /// <summary>
    /// The item the player is swinging: whatever is in mainHand, or null for bare hands.
    ///
    /// ONE HAND FOR THE SWING (weapon spec D9). Class, reach, timing, tags, identity, rig and look all
    /// come from mainHand - the same hand the certified damage call reads its base weapon damage, hand
    /// multiplier and lifesteal from (PlayerCharacter.SelectedSlot = "mainHand", TagAttackOrchestrator.
    /// EquippedWeapon). An empty mainHand is bare hands, even with something in offHand.
    ///
    /// WHY THE offHand FALLBACK WAS REMOVED (spec fact 10). This used to fall back to offHand when mainHand
    /// was empty, so a shield alone made the swing's tags, identity and rig come from the SHIELD while the
    /// damage came from bare hands: the swing and the hit disagreed about which hand was held, and the
    /// player saw a buckler blow that the damage never dealt. Only a shield can occupy offHand with shipped
    /// content (fact 9) and no offhand attack is ported, so there was never anything legitimate for the
    /// fallback to find. The shield-alone swing is now bare hands, drawn with no rig, which is what it hits
    /// as. The trace's A10 arm (off:iron_round_shield) proves the removal is presentation only: shield tags
    /// were "physical" either way, and the base damage and hand multiplier never read offHand.
    ///
    /// WHAT STILL READS BOTH HANDS. The orchestrator's on-hit enchantment loop
    /// (TagAttackOrchestrator.ApplyWeaponEnchantmentEffects, foreach mainHand/offHand) is golden-tested
    /// and is NOT edited. Nothing in play can enchant an offhand item (enchanting is not ported, fact 22),
    /// and the debug loadout refuses an enchanted off: entry (D23), so no build can reach an offhand proc
    /// this one-hand rule would hide.
    ///
    /// "mainHand", not "weapon": EquipmentManager's slot dictionary is keyed by the ten shipped slot
    /// names (EquipmentManager.cs:15-19); a "weapon" key once made every lookup silently miss and every
    /// swing fall through to the unarmed default. One method, because the strike identity, the tags and
    /// the rig must name the same item - two lookups are how a mismatch between legitimate answers hides.
    /// </summary>
    private EquipmentItem? MainHandWeapon()
    { var eq = _pc?.Equipment.Slots; return eq is not null && eq.TryGetValue("mainHand", out var main) ? main : null; }

    /// <summary>
    /// What the player's melee swing IS, as tags: one source for the arc's colour, the damage
    /// resolution and the damage number, so those three can never disagree about the element.
    /// The rule (the held item's effectTags, else ["physical"]) lives in Core as PlayerStrikes.DamageTags,
    /// so WeaponFxProbe - which asks the real orchestrator what an enchanted hit does - swings with exactly
    /// the tags the game swings with (weapon spec 3.3; the rule moved there verbatim).
    /// </summary>
    private List<string> MeleeTags() => PlayerStrikes.DamageTags(MainHandWeapon());

    private static float? RayHit(Vector3 origin, Vector3 dir, Vector3 center,
                                 float radius)
    {
        var to = center - origin;
        var t = to.Dot(dir);
        if (t < 0.5f || t > 80f) return null;
        return (to - dir * t).Length() <= radius ? t : null;
    }

    private void TryHarvest()
    {
        if (_pc is null || _player is null) return;
        var playerSim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);

        NaturalResourceRuntime? nearest = null;
        Node3D? nearestVis = null;
        var nearestDist = double.PositiveInfinity;
        foreach (var (node, visual) in _resources)
        {
            if (node.Depleted) continue;
            var d = node.Position.DistanceTo(new Game1.Core.World.Position(
                playerSim.X, playerSim.Y, 0));
            if (d < nearestDist)
            {
                nearestDist = d;
                nearest = node;
                nearestVis = visual;
            }
        }
        if (nearest is null || nearestVis is null
            || nearestDist > _pc.InteractionRange)
        {
            _lastEvent = "no resource in range";
            return;
        }
        HarvestNode(nearest, nearestVis);
    }

    private void HarvestNode(NaturalResourceRuntime node, Node3D visual)
    {
        if (_pc is null || _gathering is null || _player is null) return;
        var playerSim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);
        _pc.SetPositionXY(playerSim.X, playerSim.Y);

        var dist = node.Position.DistanceTo(new Game1.Core.World.Position(
            playerSim.X, playerSim.Y, 0));
        if (dist > _pc.InteractionRange)
        {
            _lastEvent = $"{Prettify(node.ResourceType)}: too far away";
            return;
        }

        // Fishing spots run the fishing minigame; performance >= 0.5 lands
        // the catch (then the certified harvest resolves the loot)
        if (node.ResourceType.Contains("fishing")
            && Minigames.GetValueOrDefault("fishing") is { Running: false } fishing)
        {
            fishing.Begin(2.0 + node.Tier * 2.0, $"T{node.Tier}",
                performance =>
                {
                    if (performance >= 0.5) DoHarvest(node, visual);
                    else _lastEvent = "the fish got away...";
                },
                () => _lastEvent = "stopped fishing");
            return;
        }

        DoHarvest(node, visual);
    }

    private void DoHarvest(NaturalResourceRuntime node, Node3D visual)
    {
        if (_pc is null || _gathering is null || _player is null) return;
        _hands?.PlayGather();

        var allNodes = _resources.Select(r => r.Node).ToList();
        var result = _gathering.HarvestResource(node, allNodes);
        _fx?.PunchScale(visual, 1.12f);
        if (result is { } r)
        {
            _lastEvent = $"harvested {node.ResourceType}: " + string.Join(", ",
                r.Loot.Select(l => $"{l.Qty}x {l.ItemId}")) + (r.Crit ? " CRIT!" : "");
            _fx?.FloatText(visual.GlobalPosition,
                string.Join("\n", r.Loot.Select(l => $"+{l.Qty} {Prettify(l.ItemId)}")),
                new Color(0.5f, 1f, 0.55f), r.Crit ? FxManager.CritScale * 0.6f : 0.8f);
        }
        else
        {
            var (ok, reason) = _gathering.CanHarvestResource(node);
            _lastEvent = ok
                ? $"chopping {node.ResourceType} ({node.CurrentHp:F0}/{node.MaxHp:F0})"
                : reason;
            if (ok)
                _fx?.FloatText(visual.GlobalPosition,
                    $"{node.CurrentHp:F0}/{node.MaxHp:F0}",
                    new Color(1f, 1f, 1f, 0.85f), 0.6f);
        }
    }

    /// <summary>"iron_deposit" → "Iron Deposit" for player-facing text.</summary>
    public static string Prettify(string id) =>
        string.Join(" ", id.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>
    /// The one place a player hit becomes damage. Both paths land here — the static hitbox and the
    /// swept carrier — so they cannot drift into resolving the same blow differently. What reaches
    /// this method is only WHO was hit and WHAT the blow was; how the contact was discovered is the
    /// caller's business and stops at the door.
    /// </summary>
    /// <param name="at">Where on the carrier contact happened, when a sweep supplied it. The static
    /// path has no such point — it knows only that an overlap existed somewhere — which is exactly
    /// the resolution the swept path adds.</param>
    /// <param name="look">
    /// Presentation tags, when the carrier makes a separate claim about what it looks like. Null
    /// means the damage tags are also the look, which is the truth for a plain weapon swing.
    /// </param>
    /// <param name="weaponFx">The contact came from a player weapon carrier (ContactEvent.WeaponFx): its
    /// impact is scaled by the held weapon's grade and what the hit did is observed and drawn as procs
    /// (weapon spec 4.6 item 5, D17, D18). False for skills, the static path and every other caller, which
    /// keep today's impact exactly.</param>
    private void ApplyPlayerHit(string targetId, IReadOnlyList<string> tags, double baseDamage,
                                Vector3? at, Vector3 outward = default,
                                IReadOnlyList<string>? look = null, bool weaponFx = false)
    {
        if (_orch is null) return;
        // Damage composes from `tags`; everything the player SEES of this blow comes off `look`.
        // They are the same list for a weapon swing and differ only where a carrier makes its own
        // claim - which is how an area skill can hit as physical and still read as fire.
        look ??= tags;
        if (!_byId.TryGetValue(targetId, out var target) || !target.Runtime.IsAlive) return;

        // The CERTIFIED path: full composition + defense + loot + EXP
        var hpBefore = target.Runtime.CurrentHealth;
        // Spec D17: what this hit DOES is read from state before and after the certified call, never re-derived.
        //
        // The orchestrator's on-hit rules ("a DoT only on a survivor, lifesteal always, before the death
        // check") live in a golden-tested function that reports none of them, so the procs are drawn from
        // the difference these three reads make with the same reads after it: the target's statuses, the
        // attacker's health and the target's knockback timer. Reads only - nothing here is written, so the
        // blow resolves exactly as it did. Only a contact point can anchor a proc (the static path has none,
        // and draws neither an impact nor procs, as before), and WEAPON_FX=0 skips the reads entirely.
        var observeProcs = weaponFx && WeaponFxOn && at is not null && _pc is not null;
        var stBefore = observeProcs ? StatusVisualSnapshot.From(target.Runtime.StatusManager.ActiveEffects) : null;
        var playerHpBefore = observeProcs ? _pc!.Health : 0.0;
        var knockBefore = observeProcs ? target.Runtime.KnockbackDurationRemaining : 0.0;
        var res = _orch.PlayerAttackEnemyWithTags(
            target.Runtime, new List<string>(tags),
            new Dictionary<string, object?> { ["baseDamage"] = baseDamage });
        var name = target.Runtime.Definition.Name;

        // WHAT THE NUMBER SHOULD SAY.
        //
        // TagAttackResult.TotalDamage only accumulates inside a death branch
        // (TagAttackOrchestrator.cs:249-253) — it is a kill-reporting field, not a per-hit one. So
        // rendering it directly floated a literal "0" over the enemy on every blow that did not kill,
        // which is every blow. It survived my own self-test because that measures the health delta
        // rather than the number on screen, and it survived review because 0 is a plausible-looking
        // value rather than a crash.
        //
        // The health delta is the truthful per-hit figure; on a killing blow it is capped at the
        // remaining health, so take whichever is larger to show the full force of the blow.
        var dealt = Math.Max(0.0, hpBefore - Math.Max(0.0, target.Runtime.CurrentHealth));
        var shown = Math.Max(dealt, res.TotalDamage);
        // WEAPON_SELFTEST's one measure of "damaged" (weapon spec D29, 4.5 item 15): the health delta this
        // certified call produced, recorded HERE, per target id, because the self-test re-pins its targets'
        // health every tick and a health read after the pin could never see the blow. Written only when the
        // variable is set; nothing else reads it.
        if (AskedWeaponSelfTest)
            _weaponProbeDealt[targetId] = _weaponProbeDealt.GetValueOrDefault(targetId) + dealt;

        // Impact feedback: white flash + punch + damage number
        target.FlashUntil = _now + 0.13;
        // The BODY, not the root. The root also parents the floating nameplate, the HP readout and
        // the status aura, so punching it inflated the creature's own label and its status rings in
        // lockstep with the hit - a reaction that belonged to the flesh, applied to the UI attached
        // to it.
        //
        // An active body takes the blow through its own hit layer instead (7.1 PunchScale row): a tween on
        // the node would be a second writer fighting the one composer (D15). The push runs along the
        // contact normal when the carrier supplied one, else from the player out.
        if (!target.BodyActive) _fx?.PunchScale(target.Visual ?? target.Node);
        else BodyHitFromPlayer(target, hpBefore, at is not null ? outward : null, res.IsCrit,
                               VisualTheme.DamageColor(look, res.IsCrit));
        // Colour derived from the element row rather than a literal, so a fire strike's numbers match
        // its effect automatically and a new element needs no edit here. Over a body the number rises
        // from its drawn top (APEX, 6.1) rather than the sprite's fixed 1.9.
        var number = $"{shown:F0}" + (res.IsCrit ? "!" : "");
        var numberColour = VisualTheme.DamageColor(look, res.IsCrit);
        var numberScale = res.IsCrit ? FxManager.CritScale : 1f;
        if (target.BodyActive)
            _fx?.FloatTextAt(target.Node.GlobalPosition + Vector3.Up * (target.Body!.Apex + 0.25f),
                number, numberColour, numberScale);
        else
            _fx?.FloatText(target.Node.GlobalPosition, number, numberColour, numberScale);

        // An impact exactly where the blade met the body, opening along the direction the blade was
        // pushing. Both facts are information the swept path has and the static one never did: an
        // overlap test knows only that a hit happened somewhere, so its feedback could only ever be a
        // symmetric puff on the target's centre.
        //
        // A weapon contact's impact is scaled by the held weapon's grade (D18: amplitude only, never hue or
        // shape), read at hit time from the hand (spec 11 item 9). Then the procs: one small burst per
        // observed outcome, stacked above the target's drawn top or at the player's hands, each delayed past
        // the impact's flash and drawn only while the shared budget keeps headroom for impacts (D28).
        if (at is { } pt)
        {
            var gradeScale = weaponFx ? GradeScaleNow() : 1.0;
            ImpactBurst.Play(this, pt, outward, look, (float)gradeScale);
            if (stBefore is not null)
            {
                var outcomes = HitOutcome.Between(
                    stBefore, StatusVisualSnapshot.From(target.Runtime.StatusManager.ActiveEffects),
                    playerHpBefore, _pc!.Health, knockBefore, target.Runtime.KnockbackDurationRemaining);
                if (AskedWeaponSelfTest) _weaponProbeOutcomes[targetId] = outcomes;   // spec 4.7 item 4, keyed by target
                if (outcomes.Count > 0)
                    WeaponProcFx.Play(this, DrawnTop(target), HandsAnchor(), outcomes, gradeScale, WeaponFxConfig.Current);
            }
        }

        if (!target.Runtime.IsAlive)
        {
            _lastEvent = $"killed {name}!" + (res.Loot.Count > 0
                ? " loot: " + string.Join(", ",
                    res.Loot.Select(l => $"{l.Quantity}x {l.MaterialId}"))
                : "");
            _hitboxes.UnregisterHurtbox(target.EntityId);
            target.Telegraph?.Finish();
            target.Telegraph = null;
            target.PendingSweep = null;
            // A corpse does not finish its swing. Without this the carrier stays live — the pose
            // provider simply reports "owner gone" and it keeps its last frame — so killing an enemy
            // mid-strike still cost you the hit, which reads as the game ignoring your kill.
            CancelSweepsOwnedBy(target.EntityId);
            if (res.Loot.Count > 0)
                _fx?.FloatText(target.Node.GlobalPosition + new Vector3(0, 0.6f, 0),
                    string.Join("\n", res.Loot.Select(
                        l => $"+{l.Quantity} {l.MaterialId}")),
                    new Color(0.5f, 1f, 0.55f), 0.8f);
        }
        else
        {
            _lastEvent = $"hit {name} ({target.Runtime.CurrentHealth:F0} hp)"
                         + (res.IsCrit ? " CRIT!" : "");
        }
    }

    /// <summary>An enemy's carrier reached the player. The certified defense pipeline, unchanged —
    /// only WHEN it fires has moved, from "the instant the window opened" to "when the blow arrives".</summary>
    private void ApplyEnemyHit(string attackerId, Vector3? at = null, Vector3 outward = default)
    {
        if (_pc is null || _player is null) return;
        if (!_byId.TryGetValue(attackerId, out var e) || !e.Runtime.IsAlive) return;

        var dmg = EnemyAttackResolver.Resolve(e.Runtime, _pc);
        _lastEvent = $"{e.Runtime.Definition.Name} hits you for {dmg:F0}";
        // The number reads through the attacker's own element too. It was a literal red at every
        // site while the tags were already in hand and the helper already existed one line below -
        // so being set on fire and being clubbed produced the same red digits.
        var hitTags = EnemyAttackTags(e.Runtime);
        _fx?.FloatText(_player.GlobalPosition, $"-{dmg:F0}", VisualTheme.DamageColor(hitTags));
        // An enemy's blow reads through the enemy's own attack tags where it has them, so a burning
        // hound's bite does not land like a club.
        if (at is { } pt)
            ImpactBurst.Play(this, pt, outward, EnemyAttackTags(e.Runtime), 1.15f);
    }

    /// <summary>What an enemy's current attack IS, as tags — the same source its impact is drawn
    /// from. Falls back to physical when the attack carries none.</summary>
    private static List<string> EnemyAttackTags(EnemyRuntime rt)
    {
        if (rt.AttackPendingData?.TryGetValue("tags", out var tv) == true
            && tv is List<string> { Count: > 0 } tags)
            return tags;
        return new List<string> { "physical" };
    }

    /// <summary>Spawn a carrier and the node that draws it, as one act — there is no way to get one
    /// without the other, which is what keeps the drawn attack and the tested attack the same object.
    ///
    /// Returns the pair it added, so a caller that has to remember THIS attack - an enemy's strike,
    /// which its body poses on - keeps the very objects _sweptVisuals holds instead of finding them
    /// again later by an owner id that a respawned roster reuses.
    ///
    /// <paramref name="sockets"/> is the body the limb grows out of (D46), handed straight to Show and
    /// read by nothing on the sim side: null for the player, a skill, and an enemy whose body is not
    /// active, which is exactly the pre-body mapping.</summary>
    private (SweepInstance Inst, SweptAttack? Vis) SpawnSweep(
        SweepSpec spec, IReadOnlyList<string> tags, VfxBudget.Priority priority,
        float drawHeight, Color? colourOverride = null, IBodySocketSource? sockets = null)
    {
        var inst = _sweeps.Spawn(spec);
        SweptAttack? vis = SweptAttack.Show(this, spec, tags, priority, drawHeight, colourOverride, sockets);
        _sweptVisuals.Add((inst, vis));
        return (inst, vis);
    }

    /// <summary>
    /// Advance every carrier one physics tick and apply what it touched. This is the contact half of
    /// what was StepSweeps, moved verbatim; nothing in it draws.
    ///
    /// The renderer half moved to <see cref="DrawPass"/>, after the enemy loop (build spec D7). A limb
    /// that starts at a body socket has to be drawn after the body has moved this tick, or it trails
    /// the body by a tick of movement. Splitting HERE, at the line between testing and drawing, is
    /// what keeps that reorder provable: every hit still resolves at the same point in the tick, so
    /// the parity trace can show that no hit moved.
    /// </summary>
    private void StepSweepKernel(double dtMs)
    {
        if (_sweeps.Active.Count > 0)
        {
            foreach (var c in _sweeps.Step(dtMs, _hitboxes.Hurtboxes))
            {
                var tags = c.DamageContext.TryGetValue("tags", out var tv) && tv is List<string> tl
                    ? tl : new List<string> { "physical" };
                var baseDamage = c.DamageContext.TryGetValue("baseDamage", out var bv) && bv is double bd
                    ? bd : 10.0;

                // sim (x, y) maps to world (x, height, y); the contact normal is flat by
                // construction, so it carries straight across with a zero Y. An impact on an active
                // body lands at half its drawn height instead of the sprite's fixed 0.9 (7.1, contact
                // impact row). `at` feeds only the impact burst: the hit was decided by the kernel above.
                var at = new Vector3((float)c.HitPoint.X,
                    ImpactHeight(c.AttackerId == "player" ? c.TargetId : null, c.HitPoint.X, c.HitPoint.Y),
                    (float)c.HitPoint.Y);
                var outward = new Vector3((float)c.Normal.X, 0, (float)c.Normal.Y);

                // Damage composes from `tags`; the number and the impact read `look`. Without the
                // split there was no way to give a fire skill orange digits except by changing the
                // tags its damage resolves with, so every skill in the game hit for white.
                var look = c.VisualTags.Count > 0 ? c.VisualTags : tags;
                if (c.AttackerId == "player")
                    ApplyPlayerHit(c.TargetId, tags, baseDamage, at, outward, look, c.WeaponFx);
                else if (c.TargetId == "player") ApplyEnemyHit(c.AttackerId, at, outward);
            }
        }
    }

    /// <summary>
    /// Everything combat draws this tick, after everything that moved it (build spec 5.3, step 9):
    /// the telegraphs the enemy loop recorded, then every carrier renderer catching up to the progress
    /// the kernel produced. The renderer loop is StepSweeps' second half, moved verbatim; only its
    /// place in the tick changed. The sim still moves first and render still reads it, never the
    /// reverse - render now simply reads it after the enemy loop rather than before.
    ///
    /// Two consequences of the new place, both presentation only. A strike spawned in the enemy loop
    /// is drawn at its spawn progress on the tick it spawns, where it used to first appear a tick
    /// later. And a carrier the kernel finished this tick is still listed through the static hitboxes
    /// and the enemy loop, so a kill there can retire it through CancelSweepsOwnedBy before its
    /// terminal Advance. That order is safe because SweptAttack.Finish draws the terminal pose itself
    /// for a swing that was within a step of its end - it was written so that no caller's order could
    /// leave the end of a swing undrawn.
    /// </summary>
    private void DrawPass()
    {
        foreach (var e in _enemies)
            if (e.Telegraph is not null && e.TelegraphW >= 0) e.Telegraph.Telegraph(e.TelegraphW);

        for (var i = _sweptVisuals.Count - 1; i >= 0; i--)
        {
            var (inst, vis) = _sweptVisuals[i];
            if (inst.Finished)
            {
                // ADVANCE, THEN finish. The kernel tests the terminal tick and then the instance
                // reports Finished, so retiring the renderer here without advancing it first meant
                // the final position of every swing in the game was hit-tested and never drawn: the
                // blade visibly stopped short of the end of its own arc, worst on the deliberate
                // ease where the last tick covers the most angle.
                vis?.Advance(inst.UNow);
                vis?.Finish();
                _sweptVisuals.RemoveAt(i);
            }
            else vis?.Advance(inst.UNow);
        }
    }

    /// <summary>
    /// An enemy has just committed to an attack. Compile its footprint, pay the travel time out of
    /// the windup exactly as the player's swing does, and raise the tell.
    ///
    /// Reach is preserved to the tile: the instant check this replaces tested
    /// <c>distance &lt;= AttackRadius + 0.6</c>, so that is the radius compiled here. What changes is
    /// not how far an enemy can reach but whether it still connects when you are no longer there —
    /// which is the point. An "arc" attack now sweeps its shipped AttackArcDegrees about the angle it
    /// committed to, so stepping around a swing beats it. Enemies whose shape is "circle" convert
    /// exactly: an expanding ring of the same radius is the same set of targets, just reached in
    /// centre-outward order.
    /// </summary>
    private void BeginEnemySweep(LiveEnemy e, (double X, double Y) playerSim)
    {
        var rt = e.Runtime;
        var reach = rt.AttackRadius + 0.6;
        var z = TerrainHeightField.H(rt.Position[0], rt.Position[1]);

        var spec = SweepCompiler.FromFootprint(
            rt.AttackShape, reach, rt.AttackArcDegrees, 1.0, 0.5, reach, 0.0, 0.0,
            rt.AttackActiveMs, e.EntityId, rt.Position[0], rt.Position[1], z, rt.AttackAnimAngle);
        spec.HeightGate = CombatHeightGate;

        // WHAT is striking, attached to the carrier BEFORE the re-split two lines below.
        //
        // The ordering is deliberate even though it is currently redundant. AttackShippedWindupMs is
        // a snapshot EnemyRuntime takes at the moment the attack is chosen, so it survives
        // ResplitWindupMs rewriting AttackWindupMs in place; building the identity ABOVE that line
        // means a future edit that reaches for rt.AttackWindupMs here is visibly reading a number
        // that has not been mutated yet, rather than silently picking up the post-split one. The
        // post-split windup shrinks with engagement distance, so deriving heft from it would make the
        // same creature read as a different one merely because it loaded from further away. The
        // post-split value describes exactly one thing truthfully - the rate the tell fills at.
        //
        // AN EMPTY AttackVerbId IS A REAL ANSWER. It means a SpecialAbility drove this attack and no
        // verb was claimed, and it is carried through as Claimed:false rather than repaired: the
        // primary attack's key is sitting right there on the definition, and borrowing it would claim
        // the creature bit you when what it actually did was cast. Absence is not a miss.
        //
        // The salt is the DEFINITION's id, never e.EntityId ("enemy_7_dire_wolf"): two wolves in one
        // pack must bite identically while a wolf and a dire wolf must not, and seeding the
        // micro-variation off the live entity would read as a glitch rather than as variety.
        //
        // Presentation only - SweepSystem and SweepContact never read this field. e.PendingSweep is
        // this same object, so the strike spawned when the windup ends carries the identity for free
        // and the tell and the hit can never describe different creatures.
        spec.Strike = new StrikeIdentity(
            Key: rt.AttackVerbId,
            Family: rt.Definition.Category,
            IdentitySalt: rt.Definition.EnemyId,
            BodyRadius: rt.HurtboxRadius,
            VisualSize: rt.Definition.VisualSize,
            Tier: rt.Definition.Tier,
            Weight: rt.AttackWeight,
            DamageMult: rt.AttackDamageMult,
            ShippedWindupMs: rt.AttackShippedWindupMs,
            ActiveMs: rt.AttackActiveMs,
            RecoveryMs: rt.AttackRecoveryMs,
            Claimed: rt.AttackVerbId.Length > 0);

        var u = spec.CentreParamFor(rt.DistanceTo(playerSim), 0.4);
        rt.AttackWindupMs = SweepTiming.ResplitWindupMs(rt.AttackWindupMs, rt.AttackActiveMs, u);
        rt.AttackPhaseTimer = rt.AttackWindupMs;

        e.PendingSweep = spec;
        // Critical: a tell the player is expected to react to may not be thinned away by a busy
        // frame. This is the class's first real caller, and the reason it exists.
        // The body, when this enemy is drawn as one, so the tell's limb roots on the posed socket (7.1).
        // BodyActive changes only while the enemy is idle, so this attack keeps the source it starts with.
        e.Telegraph = SweptAttack.Show(this, spec, EnemyAttackTags(rt), VfxBudget.Priority.Critical,
                                       (float)z + 0.07f, new Color(1f, 0.38f, 0.30f),
                                       sockets: e.BodyActive ? e.Body : null);
    }

    /// <summary>
    /// SKILLFX_DUMP=1 — print the derived visual sentence for every loaded skill, and say how many
    /// are distinct.
    ///
    /// This exists because "the effects all look the same" is a claim about the WHOLE CATALOGUE, and
    /// no amount of looking at one cast in the running game can confirm or refute it. The previous
    /// director genuinely did collapse all thirty skills onto one shape, and it did so silently —
    /// nothing logged, nothing failed, every individual effect looked fine in isolation. A count of
    /// distinct assemblies is the cheapest thing that would have caught it, so it is worth keeping.
    /// </summary>
    /// <summary>
    /// What a player could actually point at and call different: generator, silhouette, echo depth,
    /// what is bound where, where it is placed and how it gets there. Deliberately EXCLUDES the
    /// per-skill jitter, which is what made the old distinctness count unable to fail.
    /// </summary>
    private static string StructureKey(SkillVisual v)
    {
        var b = new System.Text.StringBuilder();
        b.Append(v.Spec.Gen).Append('/').Append(v.Spec.Segments).Append('/')
         .Append(v.Spec.EchoCount).Append('/')
         .Append(v.Spec.TiltDeg > 45 ? "upright" : "flat").Append('/')
         .Append(v.Spec.EchoStride.LengthSquared() > 1e-4f ? "stride" : "-").Append('/')
         .Append(v.Spec.EchoOffset.LengthSquared() > 1e-4f ? "offset" : "-").Append('/')
         .Append(v.Spec.EchoScaleStep > 1.02f ? "grow" : v.Spec.EchoScaleStep < 0.98f ? "shrink" : "-").Append('/')
         .Append(v.Spec.WaveAmp > 0.01f ? "wavy" : "-").Append('/')
         // SIZE BUCKET, not Placement and Delivery.
         //
         // This key fingerprints the ASSEMBLY — what SkillCast builds and draws. Placement and
         // Delivery are real and are read (the director places the cast, and SkillDelivery renders
         // the journey), but they describe where a payload arrives and how it gets there, not what is
         // assembled when it does; counting them let two skills that build the identical object score
         // as different, which is the failure mode of a guard whose whole job is to notice when every
         // skill has collapsed onto one shape. The radius bucket replaces them because it IS assembly
         // geometry: it is the Assembler's root scale, so it sizes the whole tree.
         .Append(Mathf.RoundToInt(v.Radius * 2f)).Append('/').Append(v.Spec.Colour);
        foreach (var bind in v.Spec.Binds)
            b.Append('|').Append(bind.Mode).Append(':').Append(bind.Anchor)
             .Append(bind.Orbit ? ":orbit" : "").Append(':').Append(bind.Child.Gen);
        return b.ToString();
    }

    private void DumpSkillGrammar()
    {
        if (SkillDb is null) { GD.Print("[skillfx] no skill database"); return; }
        var seen = new HashSet<string>();
        var shapes = new HashSet<string>();
        var byVerb = new Dictionary<string, int>();
        foreach (var (id, def) in SkillDb.Skills)
        {
            var v = SkillGrammar.Derive(def);
            seen.Add(v.Sentence);
            shapes.Add(StructureKey(v));
            byVerb[def.EffectType] = byVerb.GetValueOrDefault(def.EffectType) + 1;
            GD.Print($"[skillfx] {id,-26} {def.EffectType,-11} {def.EffectCategory,-12} " +
                     $"{def.EffectMagnitude,-9} {def.EffectTarget,-14} {v.Placement,-6} " +
                     $"via {v.Delivery,-8} r={v.Radius:F2} t={v.LifetimeS:F2}s\n           {v.Sentence.Replace("\n", "\n           ")}");
        }
        // TWO counts, because the first one on its own is worthless.
        //
        // "distinct sentences" is what this used to report, and it is CIRCULAR: the sentence contains
        // the per-skill jitter (echo step, stagger, spin) which is drawn from a hash of the skill id,
        // so every skill gets a unique string whether or not its actual shape differs. It would have
        // reported 41/41 even in the original broken state where every skill drew the same ring.
        //
        // The structure count strips the jitter and keeps only what a player could point at: the
        // generator, silhouette, echo depth, bind kinds, placement and delivery. THAT is the number
        // that would have read 1 before this work, and it is the one worth watching.
        GD.Print($"[skillfx] {SkillDb.Skills.Count} skills -> {shapes.Count} DISTINCT STRUCTURES " +
                 $"({seen.Count} distinct sentences incl. per-skill jitter) across {byVerb.Count} verbs " +
                 $"({string.Join(", ", byVerb.OrderByDescending(k => k.Value).Select(k => $"{k.Key}x{k.Value}"))})");

        // Deriving a spec proves the GRAMMAR; it proves nothing about whether the thing can be drawn.
        // Queue every skill to actually render, a few at a time, so a headless run exercises the
        // assembler, the tube mesher, both MultiMeshes and the lifetime sequence for real. Anything
        // that throws, leaks a reservation or builds a degenerate mesh surfaces here rather than in
        // front of the player.
        _skillCastQueue = SkillDb.Skills.Values.ToList();
        _skillCastAt = _now + 0.5;
    }

    private List<SkillDefinition>? _skillCastQueue;
    private int _skillCastIndex;
    private double _skillCastAt;

    /// <summary>Fire the next queued diagnostic cast (SKILLFX_DUMP only).</summary>
    private void PumpSkillCastProbe()
    {
        if (_skillCastQueue is null || _player is null) return;
        if (_skillCastIndex >= _skillCastQueue.Count)
        {
            GD.Print($"[skillfx] rendered {_skillCastIndex} casts without error");
            _skillCastQueue = null;
            return;
        }
        _skillCastAt = _now + 0.25;
        var def = _skillCastQueue[_skillCastIndex++];
        var origin = _player.GlobalPosition;
        var target = origin + new Vector3(3.5f, 0, 0);
        VfxDirector.PlaySkill(this, _player, def, new List<string>(), origin, target);
    }

    private bool _attackDumpDone;

    /// <summary>The element every probe below is measured at, held constant on purpose - see the
    /// element-blind remark in <see cref="DumpAttackRigs"/>. Read-only because a diagnostic that can
    /// be edited by whatever it calls is measuring something it no longer controls.</summary>
    private static readonly IReadOnlyList<string> ProbeElement = new List<string> { "physical" };

    /// <summary>
    /// ATTACKFX_DUMP=1 - derive every authored strike in the catalogue, print the sentence each one
    /// produces, and count how many DISTINCT STRUCTURES the 27 enemy verbs and the 10 weapon classes
    /// actually build.
    ///
    /// WHY A DUMP RATHER THAN A PLAYTEST. "The monster attacks all look the same" is a claim about
    /// the WHOLE catalogue, and no amount of watching one wolf bite can confirm or refute it. Nine
    /// categories and twenty-seven verbs of shipped content reached the renderer as one anonymous arc
    /// for the entire life of this project: nothing logged, nothing failed, and every individual
    /// attack looked perfectly fine on its own.
    ///
    /// WHAT THE NUMBER PROVES. RigPlan.StructureKey is composed only of AUTHORED values - the mount
    /// set, the stroke kinds, the declared generator groups, which u-function drives which channel,
    /// the lag kinds, whether the limb reaches behind the pivot, the ornament word and the band count
    /// - and every one of those tokens is appended before the identity seed is consulted. So the
    /// count says exactly this much: these rows build structurally different limbs, and no amount of
    /// per-creature jitter can inflate the figure. That distinction is the whole point. This project
    /// already shipped a distinctness metric measured over a field the seed jittered; it read 41/41
    /// while every skill in the game drew the same ring. A metric the seed can move cannot fail, and
    /// a metric that cannot fail is not a metric.
    ///
    /// WHAT IT DOES NOT PROVE, said plainly so the number is never quoted as a ship gate:
    ///   * NOT that the difference is VISIBLE. The bite / mandible / grab family separates by 0.3-0.5
    ///     tiles of vertical jaw gap against a fixed three-quarter view of unshaded additive ribbons.
    ///     Whether a player can see that is a proving-ground question and this dump cannot answer it.
    ///   * NOT that the rig DRAWS. It builds each plan for real - generators, deforms, echoes and the
    ///     flatten - which is where a bad row throws or folds to a degenerate curve. The triangles are
    ///     SweptAttack's half, and COMBAT_SELFTEST / PG_SELFTEST are where those are exercised.
    ///   * NOT coverage of the RUNTIME. AttackProfileGenerator prefixes the key with the enemy's own
    ///     category even when that category has no archetype row, so a hostile shipped as "critter"
    ///     produces "critter_bite" - a key that can never appear in this dump and is correctly a loud
    ///     miss in game.
    ///   * NOT that two distinct structures read as two distinct CREATURES. Distinct is the floor.
    ///
    /// This builds plans and never spawns carriers, which is the one place it departs from
    /// SKILLFX_DUMP's queue-every-skill-to-actually-render. A queued cast is a decoration; a queued
    /// CARRIER is a live hit region that would step, test contacts and damage whatever stands near
    /// the player. A diagnostic may not be able to hurt anyone.
    /// </summary>
    private void DumpAttackRigs()
    {
        // Stated before a single row is printed, so a threshold cannot be chosen after seeing the
        // numbers it is meant to judge.
        const int enemyThreshold = 24;
        const int weaponThreshold = 9;

        GD.Print($"[attackfx] THRESHOLDS, stated up front: >= {enemyThreshold} of 27 enemy keys and " +
                 $">= {weaponThreshold} of 10 weapon classes must build a DISTINCT structure " +
                 "(RigPlan.StructureKey, which excludes the identity seed by construction). The " +
                 "number is printed even when it disappoints.");
        GD.Print(AttackRig.ConfigLoaded
            ? "[attackfx] attack-rigs.json loaded"
            : "[attackfx] attack-rigs.json NOT loaded - built-in defaults in use: " + AttackRig.ConfigWarning);

        // THE CATALOGUE IS MEASURED AT THE TEMPLATE'S OWN NUMBERS, not at any live enemy's.
        //
        // One probe definition per category at tier 2 with a "boss" meta tag: tier 2 is what makes the
        // table publish its secondary slot and the boss tag is what makes it publish the heavy. Neither
        // touches a timing - the behaviour keywords and the tanky/agile stat tests are the modifiers
        // that scale windup, recovery and arc, and this definition trips none of them. So every windup,
        // active, recovery, arc, weight and damage multiplier below is exactly the number in
        // AttackProfileGenerator's table. Only Range carries the tier multiplier (x1.15), and Range
        // moves the carrier's reach, never the band.
        //
        // Real instances DO cross the band thresholds under behaviour and tier scaling - that is the
        // system working, not a flaw in the probe. What is being measured here is the catalogue.
        var enemyByElement = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var enemyBlind = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var produced = new HashSet<string>(StringComparer.Ordinal);
        var enemyDrawn = 0;

        foreach (var category in AttackProfileGenerator.Categories)
        {
            var def = ProbeDefinition(category);
            foreach (var atk in AttackProfileGenerator.Generate(def))
            {
                produced.Add(atk.AttackId);
                var reach = atk.Range + 0.6;                              // BeginEnemySweep's own reach
                var arc = atk.Shape == "arc" ? atk.Arc : 360.0;           // EnemyRuntime's own widening

                // Compiled through the shipped compiler with the arguments BeginEnemySweep passes, so
                // a row whose shape word stops compiling to the carrier kind its gesture needs - a
                // FIELD mount on anything but a Disc - fails HERE, in a dump, rather than in front of
                // a player. The origin and facing are zeros because world placement is a per-frame
                // read that no part of the derivation consults.
                var spec = SweepCompiler.FromFootprint(
                    atk.Shape, reach, arc, 1.0, 0.5, reach, 0.0, 0.0, atk.Active,
                    "attackfx_probe", 0.0, 0.0, 0.0, 0.0);
                var id = new StrikeIdentity(
                    Key: atk.AttackId,
                    Family: category,
                    IdentitySalt: def.EnemyId,
                    BodyRadius: def.HurtboxRadius,
                    VisualSize: def.VisualSize,
                    Tier: def.Tier,
                    Weight: atk.Weight,
                    DamageMult: atk.DamageMultiplier,
                    ShippedWindupMs: atk.Windup,
                    ActiveMs: atk.Active,
                    RecoveryMs: atk.Recovery,
                    Claimed: true);
                spec.Strike = id;

                var plan = ProbeRig(id, spec, atk.Tags);
                var blind = ProbeRig(id, spec, ProbeElement);

                GD.Print($"[attackfx] {atk.AttackId,-24} {atk.Shape,-6} arc {arc,5:0} reach {reach:0.00} " +
                         $"{atk.Windup:0}/{atk.Active:0}/{atk.Recovery:0}ms w{atk.Weight} x{atk.DamageMultiplier:0.00} " +
                         $"root {RootClass(plan)}" +
                         $"\n           {ProbeSentence(plan)}");
                if (plan.IsMiss) GD.Print("[attackfx]   MISS: " + plan.MissReason);
                if (plan.IsNone) GD.Print("[attackfx]   NO RIG: " + plan.AbsenceReason);
                if (plan.Notice is not null) GD.Print("[attackfx]   NOTICE: " + plan.Notice);

                // A miss and an absence are NOT structures. Recording them would let a row that failed
                // to resolve buy the catalogue a point of distinctness, which is the kind of arithmetic
                // that turns an alarm into a score.
                if (plan.IsMiss || plan.IsNone) continue;
                enemyDrawn++;
                RecordStructure(enemyByElement, plan.StructureKey, atk.AttackId);
                RecordStructure(enemyBlind, blind.StructureKey, atk.AttackId);
            }
        }

        // GUARD THE PROBE ITSELF. If a future edit to the slot-selection rules means tier 2 plus a boss
        // tag no longer publishes all three slots, this dump would otherwise measure 18 keys of 27 and
        // still print a healthy-looking distinctness ratio over them.
        var expected = new HashSet<string>(AttackProfileGenerator.AllAttackKeys(), StringComparer.Ordinal);
        foreach (var key in expected.Where(k => !produced.Contains(k)).OrderBy(k => k, StringComparer.Ordinal))
            GD.Print($"[attackfx] PROBE GAP: '{key}' is in AttackProfileGenerator.AllAttackKeys() but the " +
                     "probe definition never produced it - the measurement below is over fewer keys than it claims");
        foreach (var key in produced.Where(k => !expected.Contains(k)).OrderBy(k => k, StringComparer.Ordinal))
            GD.Print($"[attackfx] PROBE SURPLUS: '{key}' was produced but is not in AllAttackKeys()");

        // THE THRESHOLD IS APPLIED TO THE ELEMENT-BLIND COUNT.
        //
        // The ornament word comes from the element row's own sibling word, and seven of the 27 rows
        // ship a non-physical element, so counting at each row's shipped element lets the PALETTE break
        // a structural tie. That is the same failure as a seed breaking one, displaced by a step: the
        // claim being tested is that these limbs are built differently, not that they are coloured
        // differently. Both numbers are printed; the strict one is the one that judges.
        var enemyDistinct = enemyBlind.Count;
        GD.Print($"[attackfx] ENEMY: {produced.Count} keys, {enemyDrawn} drew a rig, " +
                 $"{enemyDistinct} DISTINCT STRUCTURES element-blind " +
                 $"({enemyByElement.Count} at each row's own shipped element) - " +
                 $"threshold {enemyThreshold} of 27 -> {(enemyDistinct >= enemyThreshold ? "PASS" : "FAIL")}");
        PrintStructureCollisions("enemy", enemyBlind);

        // Printed before the weapon half can return early. This dump shows no renderer, so the figure is
        // the session's own count so far: attacks drawn with a body that published none of their
        // preferred sockets (6.5; 12.1 requires 0).
        GD.Print($"[attackfx] unpublishedPrefs={SweptAttack.Stats.UnpublishedPrefs} " +
                 "(attacks whose body published none of the rig's preferred sockets; must be 0)");

        // EVERY WEAPON CLASS IS MEASURED ON ITS OWN CARRIER AND ITS OWN TIMINGS, because that is what the
        // game now swings (weapon spec W2a-ii): each class's strike comes from PlayerStrikes.ForClass, the
        // one source the swing, the click gate and the identity read, so these lines print spec 2.1's
        // numbers - arc, reach and W/A/R per class - and the band each class's own timing earns (D14).
        // The dump measures the class rows whatever WEAPON_PROFILES says (D31): it is a catalogue, not
        // play. The element is held at physical for all ten for the same reason the enemy threshold uses
        // the element-blind count: the claim being tested is that the ten limbs are BUILT differently, so
        // the palette must not be able to break a structural tie.
        var weaponStructures = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var weaponDrawn = 0;
        var ease = SweepCompiler.EaseForArchetype(VisualTheme.ArchetypeFor(ProbeElement));

        foreach (var cls in CombatGen.WeaponProfiles.Keys)
        {
            var strike = PlayerStrikes.ForClass(cls, _combatData);
            var atk = strike.Attack;
            // The bow is measured on its own release stub (GenerateWeaponAttack's 0.5-tile, 30 degree arc,
            // outer 1.30), which is what its rig gesture is authored against; in play the arrow is a Point
            // carrier that builds no identity and draws no rig (D6, D25), stated on its own line below.
            var spec = SweepCompiler.FromAttack(atk, "attackfx_probe", 0.0, 0.0, 0.0, 0.0, ease);
            var id = new StrikeIdentity(
                Key: AttackRig.WeaponKey(cls),
                Family: "player",
                // In game this is the item's own id; here it is the class word, because the salt moves
                // only the micro-variation the structure key excludes by construction.
                IdentitySalt: cls,
                BodyRadius: PlayerHurtboxRadius,
                VisualSize: 1.0,
                Tier: 1,
                Weight: PlayerStrikeWeight,
                DamageMult: atk.DamageMultiplier,
                ShippedWindupMs: atk.WindupMs,
                ActiveMs: atk.ActiveMs,
                RecoveryMs: atk.RecoveryMs,
                Claimed: true);
            spec.Strike = id;

            var force = ForceProfile.From(id, spec, AttackRig.Tuning);
            var plan = ProbeRig(id, spec, ProbeElement);
            var label = AttackRig.WeaponKey(cls);
            GD.Print($"[attackfx] {label,-24} {atk.HitboxShape,-6} " +
                     $"arc {spec.ArcDegrees:0.00} reach {spec.Radius:0.00} " +
                     $"{atk.WindupMs:0}/{atk.ActiveMs:0}/{atk.RecoveryMs:0}ms " +
                     $"band {force.Band} root {RootClass(plan)}" +
                     $"\n           {ProbeSentence(plan)}");
            if (strike.Projectile is { } proj)
                GD.Print($"[attackfx]   bow: in play the arrow is a Point carrier (travel {proj.MaxRange:0.00}, " +
                         $"speed {proj.Speed:0.0}, radius {proj.HitboxRadius:0.00}, " +
                         $"flight {1000.0 * proj.MaxRange / Math.Max(1e-6, proj.Speed):0} ms, " +
                         $"MaxTargets {(proj.Piercing ? 0 : 1)}); this rig is its release stub and is not " +
                         "drawn in play (spec D25)");
            if (plan.IsMiss) GD.Print("[attackfx]   MISS: " + plan.MissReason);
            if (plan.IsNone) GD.Print("[attackfx]   NO RIG: " + plan.AbsenceReason);
            if (plan.Notice is not null) GD.Print("[attackfx]   NOTICE: " + plan.Notice);
            if (plan.IsMiss || plan.IsNone) continue;
            weaponDrawn++;
            RecordStructure(weaponStructures, plan.StructureKey, cls);
        }

        GD.Print($"[attackfx] WEAPON: {CombatGen.WeaponProfiles.Count} classes, {weaponDrawn} drew a rig, " +
                 $"{weaponStructures.Count} DISTINCT STRUCTURES - threshold {weaponThreshold} of 10 -> " +
                 $"{(weaponStructures.Count >= weaponThreshold ? "PASS" : "FAIL")}");
        PrintStructureCollisions("weapon", weaponStructures);
    }

    /// <summary>
    /// A category's archetype slots at the table's own numbers.
    ///
    /// Tier 2 publishes the secondary slot and the boss meta tag publishes the heavy; neither scales a
    /// timing. Behavior is a word that deliberately contains NONE of the six behaviour keywords
    /// (passive, docile, stationary, territorial, aggressive, boss) that would multiply windup and
    /// recovery, and the stats sit outside both the tanky and the agile tests. Every other field is
    /// left at its default because nothing downstream of Generate reads it.
    /// </summary>
    private static EnemyDefinition ProbeDefinition(string category) => new()
    {
        EnemyId = "attackfx_probe_" + category,
        Name = "attackfx probe",
        Tier = 2,
        Category = category,
        Behavior = "probe",
        Ai = new AiPattern("idle", false, false, 0.0, 0.0, false, new List<string>()),
        AttackSpeed = 1.0,
        Speed = 1.0,
        Defense = 0.0,
        Tags = new List<string> { "boss" },
    };

    /// <summary>
    /// Resolve the element row and the shape profile the way SweptAttack.Show does, then derive the
    /// force and the rig. One place, so this diagnostic cannot end up measuring a derivation the
    /// renderer does not perform.
    ///
    /// AttackRig.Tuning is passed explicitly: without it, attack-rigs.json's bands, edgeSpeed,
    /// amplitude and fade blocks are parsed, held and never consulted - a configuration file that
    /// lies, which is worse than one that is missing.
    /// </summary>
    private static RigPlan ProbeRig(StrikeIdentity id, SweepSpec spec, IReadOnlyList<string> tags)
    {
        var row = VisualTheme.RowFor(tags);
        var shape = VisualTheme.Rows.ShapeFor(row.Shape);
        var force = ForceProfile.From(id, spec, AttackRig.Tuning);
        return AttackRig.For(id, spec, force, row, shape);
    }

    /// <summary>
    /// The plan's own sentence, or the reason there is not one.
    ///
    /// An absence builds no sentence at all, and a blank line printed under a key would read as
    /// "nothing to report" for the one outcome that means nothing was drawn.
    /// </summary>
    private static string ProbeSentence(RigPlan plan)
        => plan.Sentence.Length > 0 ? plan.Sentence
         : plan.AbsenceReason is not null ? "NO RIG - " + plan.AbsenceReason
         : "NO SENTENCE - the plan built nothing and said nothing";

    private static void RecordStructure(Dictionary<string, List<string>> into, string key, string member)
    {
        if (!into.TryGetValue(key, out var members)) into[key] = members = new List<string>();
        members.Add(member);
    }

    /// <summary>
    /// Name every group of keys that built the SAME structure.
    ///
    /// A bare count says a catalogue collapsed; it does not say where, and "26 of 27" is unactionable
    /// without the pair. The two likeliest collisions are known in advance - unarmed against dagger
    /// (a point and a short beam, twice) - so seeing which rows actually landed together is the
    /// difference between a number and a next edit.
    /// </summary>
    private static void PrintStructureCollisions(string half, Dictionary<string, List<string>> groups)
    {
        foreach (var group in groups.Where(e => e.Value.Count > 1)
                                    .OrderBy(e => e.Key, StringComparer.Ordinal))
            GD.Print($"[attackfx] {half} COLLISION: {string.Join(", ", group.Value)} share one " +
                     $"structure [{group.Key}]");
    }

    /// <summary>
    /// COMBAT_SELFTEST=1 — exercise the swept path once at boot and print what happened.
    ///
    /// A headless run has no mouse, so the whole engine-side half of this feature (mesh building,
    /// budget reservation and return, the per-tick step, telegraph retirement) would otherwise never
    /// execute outside a human playtest. The Core tests prove the geometry and the timing; this
    /// proves the wiring actually runs, and it is how a regression in the glue gets caught by CI
    /// rather than by the player.
    ///
    /// Gated on an env var and printed with a tag, following the house pattern already used by
    /// VFX_VERBOSE and WES_VERBOSE.
    /// </summary>
    private void RunCombatSelfTest()
    {
        _selfTestNextAt = 0;
        if (_player is null || _pc is null) { _selfTestDone = true; return; }
        _selfTestPhase++;
        SweptAttacksEnabled = _selfTestPhase == 1;
        if (_selfTestPhase > 2) { _selfTestDone = true; SweptAttacksEnabled = true; return; }

        var psim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);
        LiveEnemy? nearest = null;
        var best = double.MaxValue;
        foreach (var e in _enemies)
        {
            if (!e.Runtime.IsAlive) continue;
            var d = e.Runtime.DistanceTo(psim);
            if (d < best) { best = d; nearest = e; }
        }
        if (nearest is null) { GD.Print("[selftest] no living enemy to swing at"); return; }

        // Bring the enemy to the player rather than the player to the enemy.
        //
        // Teleporting the PLAYER was the obvious way to set this up and it quietly invalidated the
        // whole test: crossing a chunk boundary triggers a streaming recenter, which re-spawns every
        // enemy and unregisters their hurtboxes, so the swing resolved against a target that no
        // longer existed and reported a confident MISS. Moving the enemy disturbs nothing.
        var ex = psim.X + 1.2;
        var ey = psim.Y;
        nearest.Runtime.Position[0] = ex;
        nearest.Runtime.Position[1] = ey;
        _hitboxes.UpdateHurtboxPosition(nearest.EntityId, ex, ey, TerrainHeightField.H(ex, ey));
        _playerFacingDeg = PyMath.Degrees(Math.Atan2(ey - psim.Y, ex - psim.X));
        _hitboxes.UpdateHurtboxPosition("player", psim.X, psim.Y, _player.Position.Y);

        // Full health before EACH pass, or the second one is measured against a corpse.
        //
        // Damage is read as a health delta, and a delta is capped by whatever health remains. Once a
        // real weapon was equipped, pass 1's 37.9 left a 50 HP slime with 12, so pass 2 could not
        // report more than 12 however hard it hit -- and the A/B called that a mismatch between the
        // two code paths when it was only a mismatch between two starting healths.
        nearest.Runtime.CurrentHealth = nearest.Runtime.MaxHealth;
        var hpBefore = nearest.Runtime.CurrentHealth;

        // Equip a real weapon before reporting, because a fresh character's mainHand is EMPTY and an
        // empty hand resolves to the same "physical" the broken slot lookup used to return. Without
        // something actually in hand this check could not tell the fix from the bug.
        if (_selfTestPhase == 1 && EquipDb is not null)
            foreach (var id in new[] { "iron_shortsword", "copper_pickaxe", "iron_axe" })
                if (EquipDb.CreateEquipmentFromId(id) is { } w)
                {
                    _pc.Equipment.Equip(w, _pc);
                    break;
                }

        // Print what the equipped weapon actually resolves to. A silent fallback to "physical" here
        // is what hid the wrong-slot-key bug, so the resolution is now stated out loud.
        var mainHand = _pc.Equipment.Slots.TryGetValue("mainHand", out var mh) ? mh : null;
        var row = VisualTheme.RowFor(MeleeTags());
        GD.Print($"[selftest] mainHand={(mainHand?.ItemId ?? "(empty)")} " +
                 $"-> melee tags [{string.Join(", ", MeleeTags())}] " +
                 $"-> row shape '{row.Shape}' motion '{row.Motion}'");
        GD.Print($"[selftest] pass {_selfTestPhase} (swept={SweptAttacksEnabled}): swinging at " +
                 $"{nearest.Runtime.Definition.Name} {nearest.Runtime.DistanceTo(psim):F2} tiles " +
                 $"away, hp {hpBefore:F0}");
        StartMeleeSwing(nearest, psim);
        _selfTestTarget = nearest;
        _selfTestHpBefore = hpBefore;
        _selfTestReportAt = _now + 1.6;
    }

    /// <summary>Learn, equip and fire the first area-damage skill available (self-test only).</summary>
    private void CastNovaForSelfTest()
    {
        if (SkillDb is null || SkillMgr is null) return;
        var nova = SkillDb.Skills.Values.FirstOrDefault(
            d => d.EffectType == "devastate" && d.EffectDuration == "instant"
                 && d.EffectCategory is "damage" or "combat");
        if (nova is null) { GD.Print("[selftest] no area-damage skill to cast"); return; }

        SkillMgr.Learn(nova.SkillId, skipChecks: true);
        SkillMgr.Equip(nova.SkillId, 0);
        if (_pc is not null) _pc.Mana = 9999;   // self-test only: never let mana gate the check
        UseSkillSlot(0);
        GD.Print($"[selftest] cast '{nova.SkillId}' — carrier path exercised; any radius mismatch " +
                 "would have been pushed as an error above");
    }

    /// <summary>The other half of the self-test: report once the swing has had time to land.</summary>
    private void ReportCombatSelfTest()
    {
        _selfTestReportAt = 0;
        var t = _selfTestTarget;
        if (t is null) return;
        _selfTestTarget = t;   // keep the handle: the post-comparison probes still need a subject
        var dealt = _selfTestHpBefore - t.Runtime.CurrentHealth;
        GD.Print($"[selftest] pass {_selfTestPhase} swept={SweptAttacksEnabled} damage={dealt:F1} " +
                 $"carriers-live={_sweeps.Active.Count} visuals-live={_sweptVisuals.Count} " +
                 $"(both should be 0) verdict={(dealt > 0 ? "HIT" : "MISS")}");
        if (dealt <= 0 || _sweeps.Active.Count != 0 || _sweptVisuals.Count != 0) _selfTestHealthy = false;
        _selfTestTarget = null;

        if (_selfTestPhase == 1)
        {
            _selfTestSweptDamage = dealt;
            _selfTestNextAt = _now + 2.2;   // let the state machine finish its recovery + cooldown
            return;
        }

        // The comparison this whole self-test exists for. Both paths run the SAME applier, so a
        // difference here means the swept route is composing damage differently — the one failure
        // mode that would be invisible in play until the numbers were already wrong.
        var same = Math.Abs(_selfTestSweptDamage - dealt) < 0.01;
        _selfTestCompared = true;
        if (!same) _selfTestHealthy = false;
        GD.Print($"[selftest] swept={_selfTestSweptDamage:F1} vs static={dealt:F1} — " +
                 (same ? "IDENTICAL (both paths resolve damage the same way)"
                       : "*** MISMATCH: the two paths disagree ***"));
        SweptAttacksEnabled = true;

        // AFTER the comparison, never during it — and this now covers BOTH side-effecting probes.
        //
        // The nova came out first: its cooldown let it fire in pass 1 only, so its damage landed on
        // one side of the comparison. The statuses were the same mistake wearing different clothes,
        // and I did not spot it until a weapon made the numbers large enough to be obviously wrong:
        // burn and shock tick damage into the very enemy whose health delta IS the measurement.
        //
        // The rule this keeps arriving at: a probe that changes the thing being measured belongs
        // outside the measurement, always.
        CastNovaForSelfTest();
        // `t`, not `_selfTestTarget` - the field is cleared thirty lines above, so this probe read
        // null and silently did nothing, and the enemy status aura (the only readout that an enemy
        // is burning, frozen or poisoned, and a path that has already regressed once) had no
        // headless exercise at all. The local has been in scope the whole time.
        foreach (var st in new[] { "burn", "freeze", "shock" })
            t.Runtime.StatusManager.ApplyStatus(st, new JsonObject
            { ["duration"] = 8.0, ["damage_per_second"] = 2.0 });
        GD.Print($"[selftest] applied 3 statuses to {t.Runtime.Definition.Name} " +
                 $"- the enemy aura path now has headless exercise");
        // Not done yet: the telegraph-leak check runs last, and only it may say so (see below).
        _leakCheck = TelegraphLeakCheck();
    }

    /// <summary>The leak check's script while it runs; pumped once per physics tick beside the self-test.</summary>
    private IEnumerator<int>? _leakCheck;

    /// <summary>How long the leak check lets the world go quiet, before the baseline and again after the
    /// clear. A finished SweptAttack fades over its force profile's FadeSeconds, clamped to at most 0.75 s,
    /// and only gives its slots back when the fade ends; two seconds covers that with room for an impact
    /// burst or a floating number the fight left behind, so a CLEAN verdict never rests on a fade that
    /// simply had not finished, and a LEAK verdict never rests on one either.</summary>
    private const double LeakSettleSeconds = 2.0;

    /// <summary>How long a round waits for a restocked enemy to be caught winding up (or striking) before
    /// calling the check INVALID. The arena's ring is 6.5 tiles out, so a hostile reaches the player and
    /// commits in a few seconds; thirty is a generous ceiling, not an expectation.</summary>
    private const double LeakWindupTimeoutSeconds = 30.0;

    /// <summary>
    /// COMBAT_SELFTEST's last stage: the telegraph-leak budget check (weapon spec Appendix A.4 item 8).
    ///
    /// ClearStreamedEnemies used to free each enemy's node without finishing its telegraph, which is
    /// parented to this CombatWorld rather than to the enemy, so every enemy caught winding up kept one
    /// Critical slot and one EnemyTell slot after a plain sandbox exit (F11) or a window recentre. Critical
    /// is never refused, so nothing failed to draw - the leak only showed as a VfxBudget readout that never
    /// came back to zero, which is exactly the kind of quiet drift no other check here would ever notice.
    /// This pins it: a real fight, a real windup, the plain clear, and the arbiter's own counters compared
    /// before and after.
    ///
    /// The sequence, one physics tick per yield:
    ///   1. Wait out the aura probe above (8 s of statuses on the target; clearing the roster sooner would
    ///      cut that exercise short, and it is the only headless run the enemy aura gets).
    ///   2. Enter the sandbox through the F11 path, with the restock held off, and wait for a still world:
    ///      player on the floor, streaming idle, no swing, no carrier, LeakSettleSeconds gone by. The
    ///      VfxBudget live and Critical counts THEN are the pre-fight baseline. Measured, not assumed zero,
    ///      because the check is about what the clear gives back, not about what else happens to be alive.
    ///   3. Two rounds, "windup" then "strike". Each lets the arena restock and waits for the first enemy
    ///      caught holding its object - a telegraph, then a strike carrier still in flight. A check that
    ///      cleared a roster holding neither would pass with or without the fix, so nothing caught within
    ///      LeakWindupTimeoutSeconds is INVALID and fails the self-test, not a silent pass.
    ///   4. On that tick, hold the restock again and clear the roster with ClearStreamedEnemies - the one
    ///      function every plain clear runs (F11's exit reaches it through StreamEnemies, a recentre
    ///      directly). The arena is kept rather than left, so no world roster streams in afterwards to
    ///      telegraph into the measurement. Straight after the clear, no live carrier may still wear a
    ///      cleared enemy's id.
    ///   5. Settle again, read the counters, and require both to equal the baseline. After both rounds,
    ///      leave the sandbox through F11 as a player would, which hands the world its roster back for
    ///      anything that runs after this (WEAPON_SELFTEST waits on _selfTestDone, so enters a fresh arena).
    /// </summary>
    private IEnumerator<int> TelegraphLeakCheck()
    {
        var auraUntil = _now + 8.5;
        while (_now < auraUntil) yield return 0;

        // The arbiter is an autoload; without it every count reads 0 and the comparison would agree with
        // anything. That is a broken harness, and it says so.
        var budget = GetNodeOrNull<VfxBudget>("/root/VfxBudget");
        if (budget is null)
        {
            LeakCheckVerdict("INVALID no VfxBudget autoload - the counts would read 0 whatever leaked");
            yield break;
        }

        if (!_sandbox) ToggleCombatSandbox();
        if (!_sandbox)
        {
            LeakCheckVerdict("INVALID the combat sandbox did not come up");
            yield break;
        }
        // SandboxUpkeep has already run this tick, so the restock ToggleCombatSandbox armed (0) cannot fire
        // before this line holds it off. Positive means "not yet" to SandboxUpkeep; infinity means never.
        _sandboxRestockIn = double.PositiveInfinity;

        var enteredAt = _now;
        var floorRun = 0;
        while (true)
        {
            floorRun = _player is not null && _player.IsOnFloor() ? floorRun + 1 : 0;
            if (floorRun >= TraceSettleTicks && TraceStreamingIdle() && _playerAttack.Phase == AttackPhase.Idle
                && _sweptVisuals.Count == 0 && _now - enteredAt >= LeakSettleSeconds)
                break;
            if (_now - enteredAt > LeakWindupTimeoutSeconds)
            {
                LeakCheckVerdict("INVALID the arena never went still enough to take a baseline");
                yield break;
            }
            yield return 0;
        }
        var liveBefore = budget.LiveInstances;
        var critBefore = budget.CriticalInstances;

        // Two rounds, one per kind of object a cleared enemy can leave behind. A round restocks the arena,
        // waits for the tick an enemy is caught in its state, clears the roster there, and measures. One
        // round could not cover both: a strike starts by retiring the telegraph that promised it, so an
        // enemy never holds both at once, and a clear timed for either one leaves the other unexercised.
        var rounds = new (string Name, string Holds, Func<LiveEnemy, bool> Caught)[]
        {
            // The telegraph, the leak the owner saw: one Critical and one EnemyTell slot held forever.
            ("windup", "a telegraph", e => e.Telegraph is not null),
            // The strike in flight: its carrier still being tested under an id the next roster reuses.
            ("strike", "a strike in flight", e => e.StrikeInst is { Finished: false }),
        };
        var allClean = true;
        var summary = new List<string>();
        foreach (var (name, holds, caught) in rounds)
        {
            _sandboxRestockIn = 0;
            var waitFrom = _now;
            var held = new List<LiveEnemy>();
            while (true)
            {
                held.Clear();
                foreach (var e in _enemies)
                    if (e.Runtime.IsAlive && caught(e)) held.Add(e);
                if (held.Count > 0) break;
                if (_now - waitFrom > LeakWindupTimeoutSeconds)
                {
                    LeakCheckVerdict($"INVALID round {name}: no enemy held {holds} within " +
                                     $"{LeakWindupTimeoutSeconds:F0} s (roster {_enemies.Count}) - " +
                                     "the clear would have had nothing to retire");
                    yield break;
                }
                yield return 0;
            }

            _sandboxRestockIn = double.PositiveInfinity;
            var clearedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in _enemies) clearedIds.Add(e.EntityId);
            var rosterAtClear = _enemies.Count;
            ClearStreamedEnemies();
            var staleCarriers = 0;
            foreach (var (inst, _) in _sweptVisuals)
                if (clearedIds.Contains(inst.Spec.OwnerId)) staleCarriers++;

            var clearedAt = _now;
            while (_now - clearedAt < LeakSettleSeconds) yield return 0;
            var liveAfter = budget.LiveInstances;
            var critAfter = budget.CriticalInstances;

            var clean = staleCarriers == 0 && liveAfter == liveBefore && critAfter == critBefore;
            allClean &= clean;
            summary.Add($"{name} {(clean ? "CLEAN" : "LEAK")}");
            GD.Print($"[selftest] telegraph-leak round {name}: {(clean ? "CLEAN" : "LEAK")} cleared " +
                     $"{rosterAtClear} enemies, {held.Count} holding {holds} " +
                     $"({string.Join(", ", held.Select(e => e.Runtime.Definition.EnemyId))}); " +
                     $"carriers left wearing a cleared id={staleCarriers}; " +
                     $"budget live {liveBefore}->{liveAfter} crit {critBefore}->{critAfter} " +
                     $"(both must return to the pre-fight baseline {LeakSettleSeconds:F1} s after the clear)");
        }
        LeakCheckVerdict($"{(allClean ? "CLEAN" : "LEAK")} ({string.Join(", ", summary)})", failed: !allClean);

        if (_sandbox) ToggleCombatSandbox();
    }

    /// <summary>Print the leak check's one line, fold it into the self-test's exit code, and end the
    /// self-test: this is its last stage, so this is the only place _selfTestDone becomes true on a run
    /// that reached the comparison. An INVALID run is a failure for the same reason a comparison that
    /// never ran is one - it proved nothing.</summary>
    private void LeakCheckVerdict(string what, bool failed = true)
    {
        GD.Print($"[selftest] telegraph-leak {what}");
        if (failed) _selfTestHealthy = false;
        _selfTestDone = true;
    }

    /// <summary>
    /// SELFTEST_QUIT=1 - end the process once every diagnostic this run asked for has printed its
    /// verdict, instead of idling until an outer timeout kills it.
    ///
    /// None of the diagnostics ever quit, so every scripted run sat out its whole timeout (180 s for a
    /// check that is finished in about 15) and then reported exit 124, "killed", for a run that
    /// passed. Across a wave gate that runs four of them, that was most of the gate's wall clock.
    /// Opt-in rather than the default: someone who starts a self-test by hand is usually watching
    /// the window and wants it to stay up.
    /// </summary>
    private void QuitWhenDiagnosticsSettle()
    {
        // Nothing asked of THIS scene: another scene's self-test (PG_SELFTEST) owns the quit.
        // WEAPON_SELFTEST is one of this scene's (weapon spec 4.5 item 16): without it here a weapon
        // self-test run alone never quit, and beside COMBAT_SELFTEST it was cut short ten seconds after
        // the combat verdict, long before its last arm had swung (fact 41).
        if (!AskedCombatSelfTest && !AskedSkillDump && !AskedAttackDump && !AskedBodyDump && !AskedWeaponSelfTest) return;
        var settled = (!AskedCombatSelfTest || (_selfTestDone && _peopleSelfTestDone))
                      && (!AskedSkillDump || (_skillDumpDone && _skillCastQueue is null))
                      && (!AskedAttackDump || _attackDumpDone)
                      && (!AskedBodyDump || _bodyDumpDone)
                      && (!AskedWeaponSelfTest || _weaponSelfTestDone);
        if (!settled) return;
        if (_diagSettledAt < 0) { _diagSettledAt = _now; return; }
        if (_now - _diagSettledAt < DiagnosticGraceSeconds) return;
        // The socket lock's tally for the whole run (9.4); a failure already printed its own FAIL line
        // and cleared _selfTestHealthy when it happened.
        if (AskedCombatSelfTest) PrintSelfTestSocketLock();
        // The exit code carries every verdict this run asked for - the combat self-test's and the weapon
        // self-test's - so a script need not grep for them. The dumps have no verdict of their own; an
        // error inside them is pushed to the log as it happens. The quit line names which verdict failed,
        // so an exit 1 is never ambiguous about where to look.
        var combatFailed = AskedCombatSelfTest && !(_selfTestCompared && _selfTestHealthy && _peopleSelfTestHealthy);
        var weaponFailed = AskedWeaponSelfTest && !_weaponSelfTestPassed;
        var failed = combatFailed || weaponFailed;
        var why = combatFailed && weaponFailed ? "the combat self-test and the weapon self-test did not pass"
                : combatFailed ? "the combat self-test did not pass"
                : "the weapon self-test did not pass";
        GD.Print("[selftest] every requested diagnostic has settled - quitting (SELFTEST_QUIT=1, " +
                 (failed ? $"exit 1: {why})" : "exit 0)"));
        GetTree().Quit(failed ? 1 : 0);
    }

    /// <summary>Retire any carrier belonging to <paramref name="ownerId"/>, with its renderer.</summary>
    private void CancelSweepsOwnedBy(string ownerId)
    {
        for (var i = _sweptVisuals.Count - 1; i >= 0; i--)
        {
            var (inst, vis) = _sweptVisuals[i];
            if (inst.Spec.OwnerId != ownerId) continue;
            inst.Finished = true;
            _sweeps.Active.Remove(inst);
            vis?.Finish();
            _sweptVisuals.RemoveAt(i);
        }
    }

    /// <summary>Drop every live carrier and its renderer — used when the swept path is switched off
    /// mid-fight, so a half-finished swing cannot land after the rules changed under it.</summary>
    private void ClearSweeps()
    {
        _sweeps.Clear();
        foreach (var (_, vis) in _sweptVisuals) vis?.Finish();
        _sweptVisuals.Clear();
        _pendingPlayerSweep = null;
        foreach (var e in _enemies)
        {
            e.Telegraph?.Finish();
            e.Telegraph = null;
            e.PendingSweep = null;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_player is null) return;
        _now += delta;
        var dtMs = delta * 1000.0;
        var playerSim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);

        // Skills/mana/buff ticks (character.py update loop)
        SkillMgr?.UpdateCooldowns(delta);
        _pc?.TickManaAndBuffs(delta);
        // CR3's other hand-off: the player's real attack-state-machine phase and timings, read (never
        // written) and passed to the one file that owns the player's body (PlayerController.TickBody).
        _player.SetAttackState(_playerAttack.Phase, _playerAttack.PhaseTimer,
            _playerAttack.CurrentAttack?.WindupMs ?? 0.0, _playerAttack.CurrentAttack?.ActiveMs ?? 0.0,
            _playerAttack.CurrentAttack?.RecoveryMs ?? 0.0, _playerAttack.WindupProgress);
        if (_sandbox) SandboxUpkeep(delta);
        // WEAPON_SELFTEST's hook (weapon spec 4.7 item 4): here, before the pose pass, so a probe target it
        // pins reaches its hurtbox this same tick, and before the attack-phase loop, so the hold check
        // reads the phase the previous tick left. Inert unless the variable is set.
        if (AskedWeaponSelfTest) WeaponSelfTestHook(delta, playerSim);
        StepWeaponFxTally(delta);   // the [weaponfx] procs line under VFX_VERBOSE=1 (weapon spec 4.6 item 7)
        UpdateResourceNameplate(playerSim);

        // ONE pose pass, before any contact test. Enemy hurtboxes used to be refreshed later in the
        // frame (inside the enemy loop, after _hitboxes.Update), so the player's attacks resolved
        // against LAST tick's enemy positions — a systematic one-tick lag that a swept hitbox, which
        // pins contact to a single frame, would turn from invisible into a visible miss.
        // Heights travel with the pose now. The cliff rule used to be re-derived inline at each
        // damage site from TerrainHeightField; as sweep data it is evaluated inside the kernel, before
        // the once-per-sweep ledger is touched, so a target failing the gate no longer burns its slot.
        _hitboxes.UpdateHurtboxPosition("player", playerSim.X, playerSim.Y, _player.Position.Y);
        foreach (var le in _enemies)
            if (le.Runtime.IsAlive)
                _hitboxes.UpdateHurtboxPosition(le.EntityId, le.Runtime.Position[0], le.Runtime.Position[1],
                    TerrainHeightField.H(le.Runtime.Position[0], le.Runtime.Position[1]));

        // Player attack phases → hitbox on active start
        foreach (var ev in _playerAttack.Update(dtMs))
        {
            if (ev.Data.TryGetValue("phase", out var ph) && ph is "active"
                && _playerAttack.CurrentAttack is { } atk)
            {
                // An arrow (a Point carrier) fires in BOTH F10 modes (D6): the static path has no
                // projectile of its own, so without the second arm a bow under F10 would fall through to
                // the static branch below. Every melee swing still takes the swept path only when it is on.
                if (_pendingPlayerSweep is { } pending && (SweptAttacksEnabled || pending.Kind == SweepKind.Point))
                {
                    // Re-seat on the pose the swing actually starts from: the player may have moved
                    // during the windup, and an attack that launches from where they were STANDING
                    // when they clicked is the same dishonesty in a different direction. For a swing the
                    // facing written here is the one it now HOLDS (D8); for an arrow it is the line it flies.
                    pending.OriginX = playerSim.X;
                    pending.OriginY = playerSim.Y;
                    pending.OriginZ = _player.Position.Y;
                    pending.FacingDeg = _playerFacingDeg;
                    // The look rides the spec (StartMeleeSwing set it); an arrow is drawn at the configured
                    // flight height above the release point, a swing at the old chest height.
                    SpawnSweep(pending, pending.VisualTags.Count > 0 ? pending.VisualTags : MeleeTags(),
                               VfxBudget.Priority.PlayerTell,
                               pending.Kind == SweepKind.Point
                                   ? _player.Position.Y + (float)WeaponFxConfig.Current.PlayerArrowDrawHeight
                                   : _player.Position.Y + 0.45f);
                    _pendingPlayerSweep = null;
                }
                else
                {
                    // The static path builds the class's own footprint: `atk` is the class attack now, so
                    // HitboxDefFromAttack gives the class arc and reach the swept path compiles from.
                    //
                    // Except a projectile attack: a bow whose arrow was cleared mid-windup (F10 calls
                    // ClearSweeps, which nulls the pending sweep) fires nothing - as any F10 mid-windup loses
                    // its carrier - never the 0.5-tile/30 degree projectile stub, which would be a 1.3-tile
                    // melee poke. (RunCombatSelfTest flips SweptAttacksEnabled without clearing; an arrow is
                    // unaffected by that, because the Point arm of the condition above fires it regardless.)
                    if (atk.ProjectileId is null)
                    {
                        var hbDef = CombatDataLoader.HitboxDefFromAttack(atk);
                        var world = hbDef.ComputeWorldPosition(playerSim.X, playerSim.Y,
                                                               _playerFacingDeg);
                        // CR4: this is the "legacy static path" that used to spawn once and freeze
                        // for its whole active window — trackOwner: true opts it into re-sampling the
                        // player's live weapon/limb bone every tick via _hitboxes.Poses (wired in
                        // Build), instead of staying at the position computed just above. No other
                        // SpawnHitbox call site in the game sets this (ProjectileSystem's AoE-on-impact
                        // explosions must stay anchored where they land), so this is the only hitbox
                        // whose behaviour changes.
                        _hitboxes.SpawnHitbox(hbDef, world, _playerFacingDeg, "player",
                                              atk.ActiveMs, new Dictionary<string, object?>(),
                                              trackOwner: true);
                    }
                }
            }
        }

        // A click the machine refused, remembered for BufferWindowMs (D10), fires on the first tick the
        // machine is Idle. ONCE per tick, after the phase loop above has closed: inside it, it would run
        // once per attack EVENT, and the phase the machine ends this tick in is only final once the loop
        // has drained. Before StepSweepKernel, at the spec's anchor (4.5 item 7); a swing it starts here
        // is a windup with no carrier yet, so nothing the kernel steps this tick depends on it.
        PumpBufferedClick(playerSim);

        // Advance every live carrier one tick and apply what it touched. Drawing them waits for
        // DrawPass, after the enemy loop.
        StepSweepKernel(dtMs);

        if (!_skillDumpDone && _now > 1.0)
        {
            _skillDumpDone = true;
            if (global::System.Environment.GetEnvironmentVariable("SKILLFX_DUMP") == "1")
                DumpSkillGrammar();
        }
        // Same one-second grace as the skill dump, and for the same reason: the databases and the
        // visual row table finish loading during the first frames, and a catalogue measured against a
        // half-loaded table would report a collapse that does not exist.
        if (!_attackDumpDone && _now > 1.0)
        {
            _attackDumpDone = true;
            if (global::System.Environment.GetEnvironmentVariable("ATTACKFX_DUMP") == "1")
                DumpAttackRigs();
        }
        // BODY_DUMP (9.3): the same one-second grace, one definition per tick after that.
        if (AskedBodyDump && _now > 1.0) PumpBodyDump();
        if (_skillCastQueue is not null && _now >= _skillCastAt) PumpSkillCastProbe();
        // BODY_CYCLE=1 presses F12 three times before the self-test starts, so the self-test runs "again
        // after a full F12 cycle" (spec 10, W3a) on a run nobody is at the keyboard for. The first pass
        // waits for the cycle: a pass that overlapped it would be judging a half-switched roster.
        PumpBodyCycle();
        // COMBAT_SHOT (Bodies.cs): the windowed look at bodies in the sandbox; inert unless asked.
        PumpCombatShot();
        // CR3's proof that the player's and an NPC's PersonBody are truly live-posed during real play
        // (CombatWorld.PeopleBodies.cs), piggybacked on COMBAT_SELFTEST rather than a new env var.
        PumpPeopleSelfTest();
        if (!_selfTestDone
            && global::System.Environment.GetEnvironmentVariable("COMBAT_SELFTEST") == "1"
            && (_selfTestPhase == 0 ? _now > 3.0 && BodyCycleSettled
                                    : _selfTestNextAt > 0 && _now >= _selfTestNextAt))
            RunCombatSelfTest();
        if (_selfTestReportAt > 0 && _now >= _selfTestReportAt) ReportCombatSelfTest();
        // The telegraph-leak stage (TelegraphLeakCheck), after the report that starts it and before the
        // quit check that waits for it. Here, beside the rest of the self-test, which is after SandboxUpkeep:
        // the restock it holds off cannot fire between its toggling the sandbox and its holding it.
        if (_leakCheck is not null && !_leakCheck.MoveNext()) _leakCheck = null;
        if (QuitOnSettle) QuitWhenDiagnosticsSettle();

        // Hitbox collisions → certified enemy damage path
        foreach (var hit in _hitboxes.Update(dtMs))
        {
            // P11 height gate: swings can't connect across cliffs
            var heightOk = true;
            if (hit.AttackerId == "player" && _byId.TryGetValue(hit.TargetId, out var hTarget))
            {
                var enemyH = TerrainHeightField.H(hTarget.Runtime.Position[0],
                                                  hTarget.Runtime.Position[1]);
                heightOk = Math.Abs(_player.Position.Y - enemyH) <= CombatHeightGate;
                if (!heightOk) _lastEvent = "too high/low to hit!";
            }

            if (heightOk && hit.AttackerId == "player")
                ApplyPlayerHit(hit.TargetId, MeleeTags(), PlayerStrikes.SwingBaseDamage, null);
        }

        // Enemy AI + phased attacks (all certified EnemyRuntime logic)
        RebuildBlockedTiles();   // walkability oracle for MoveTowards this frame
        foreach (var e in _enemies)
        {
            var rt = e.Runtime;
            // Nothing drawn yet this tick, and two read-only samples of what UpdateAi is about to
            // change (see the fields).
            e.TelegraphW = -1;
            e.HpBeforeAi = rt.CurrentHealth;
            e.KnockbackBeforeAi = rt.KnockbackDurationRemaining > 0;
            rt.UpdateAi(delta, playerSim);

            // Statuses were previously invisible on enemies: VisualEffects is a boolean set nothing
            // rendered. The aura derives colour from the visual row and intensity from the live
            // state (stacks widen, remaining fades), so burning/frozen/poisoned finally read.
            if (rt.IsAlive)
            {
                // Skip the allocation entirely when there is nothing to show, which is most enemies
                // most of the time; only build a snapshot once a status actually exists.
                var effects = rt.StatusManager.ActiveEffects;
                if (effects.Count > 0)
                {
                    e.Aura ??= StatusAura.Attach(e.Node, (float)Math.Max(0.3, rt.HurtboxRadius));
                    // Kept as well as drawn (fact 26): the body's status lean reads this same snapshot in
                    // BodyPass, so the ring and the lean can never describe different statuses.
                    var snap = StatusVisualSnapshot.From(effects);
                    e.Aura.Sync(snap);
                    e.StatusSnap = snap;
                }
                else
                {
                    e.Aura?.Sync(null);
                    e.StatusSnap = null;
                }
            }
            else
            {
                e.StatusSnap = null;
                if (e.Aura is not null)
                {
                    e.Aura.QueueFree();
                    e.Aura = null;
                }
            }

            if (!rt.IsAlive)
            {
                if (!e.CorpseShown)
                {
                    e.CorpseShown = true;
                    // Single kill-count site for ALL kill paths (weapon,
                    // skill, AoE, DoT) — feeds combat-quest baselines
                    _pc?.Activities.RecordActivity("combat", 1);

                    // A CORPSE HOLDS NO ATTACK, however it died. Only a weapon kill used to retire
                    // one, in ApplyPlayerHit's kill branch; a skill, an area or a DoT kills without
                    // passing through there, and this block continues before the telegraph-retire
                    // branch below ever runs. So an enemy killed that way mid-windup kept its tell
                    // drawn and its Critical budget slot held - reaping the corpse frees the enemy's
                    // node, not the tell, which is parented here - and one killed mid-strike kept its
                    // carrier stepping to the end of its arc: harmless, since ApplyEnemyHit refuses
                    // a dead attacker, but still drawn as a live blow. The same single site as the
                    // kill count, for the same reason. The hurtbox is left registered on purpose,
                    // although the weapon path unregisters it: whether a corpse stops being hittable
                    // is an owner decision (build spec 12.3), not a side effect of this cleanup.
                    e.Telegraph?.Finish();
                    e.Telegraph = null;
                    e.PendingSweep = null;
                    CancelSweepsOwnedBy(e.EntityId);

                    e.Label.Visible = false;
                    if (e.BodyActive)
                    {
                        // The body falls and greys itself (5.10), away from the killer; the sprite it
                        // replaced is hidden and stays untouched, so no RotateZ and no albedo writes.
                        BodyBeginDeath(e);
                    }
                    else
                    {
                        var grey = new Color(0.3f, 0.3f, 0.3f);
                        if (e.BodyMat is not null) e.BodyMat.AlbedoColor = grey;
                        // Grey, and the flash put out. A blow inside the last flash window leaves the
                        // emission lit, and the tint block that would dim it never runs for a corpse
                        // again, so without this a creature killed by a quick second hit would glow for
                        // as long as its corpse lies there.
                        foreach (var sm in e.SideMats)
                        {
                            sm.AlbedoColor = grey;
                            sm.Emission = Colors.Black;
                        }
                        e.Node.RotateZ(Mathf.DegToRad(80));
                    }
                }
                continue;
            }

            // Nameplate: name + HP, shown only when the player is near (fades with
            // distance) and occluded by walls — no more all-map gamertags.
            const double NameRange = 16.0;
            var nameDist = rt.DistanceTo(playerSim);
            if (nameDist < NameRange)
            {
                var hpFrac = (float)Math.Clamp(rt.CurrentHealth / rt.MaxHealth, 0, 1);
                var fade = (float)Math.Clamp(1.0 - (nameDist - 9.0) / 7.0, 0.25, 1.0);
                e.Label.Text = $"{rt.Definition.Name}\n{rt.CurrentHealth:F0}/{rt.MaxHealth:F0}";
                e.Label.Modulate = new Color(1f, 0.35f + 0.65f * hpFrac,
                                             0.3f + 0.7f * hpFrac, fade);
                e.Label.Visible = true;
            }
            else if (e.Label.Visible)
                e.Label.Visible = false;

            if (rt.CanAttack() && rt.DistanceTo(playerSim) <= 1.5
                && rt.StartPhasedAttack(playerSim) && SweptAttacksEnabled)
                BeginEnemySweep(e, playerSim);

            // The tell grows through the windup. It is the compiled carrier's own footprint, so the
            // shape the player is reading is literally the shape about to be tested — there is no
            // second set of numbers here that could be tuned out of agreement with the first.
            if (e.Telegraph is not null && rt.AttackPhase == "windup")
            {
                // RE-SEAT THE PROMISE EVERY FRAME. The pending carrier was posed once, at the moment
                // of commitment, and the strike re-poses from the live position when it launches -
                // so backing away from a winding-up enemy, or knocking it back, left the tell
                // painted on ground the enemy had already left while the blow came from somewhere
                // else. That breaks the first rule of this whole feature: the telegraph IS the
                // footprint. Only the pose moves; reach, spread, timing and damage are untouched.
                if (e.PendingSweep is { } armed)
                {
                    armed.OriginX = rt.Position[0];
                    armed.OriginY = rt.Position[1];
                    armed.OriginZ = TerrainHeightField.H(rt.Position[0], rt.Position[1]);
                }
                // Recorded here, drawn in DrawPass: the windup is read at the point the draw used to
                // happen, before UpdateAttackPhase moves it, so the tell shows the same value it
                // always did - only later in the tick, once everything that moves the enemy has run.
                e.TelegraphW = rt.WindupProgress;
            }

            var transition = rt.UpdateAttackPhase(dtMs);
            if (transition == "active_start")
            {
                // The Sprite arm's attack lunge; an active body strikes through its own attack layer,
                // which a tween on its parent would fight (7.1 LungeEnemy row, D15).
                if (!e.BodyActive) LungeEnemy(e, playerSim);
                if (SweptAttacksEnabled && e.PendingSweep is { } pending)
                {
                    // The tell is spent; the strike replaces it, launching from where the enemy is
                    // NOW rather than where it stood when it committed.
                    e.Telegraph?.Finish();
                    e.Telegraph = null;
                    pending.OriginX = rt.Position[0];
                    pending.OriginY = rt.Position[1];
                    pending.OriginZ = TerrainHeightField.H(rt.Position[0], rt.Position[1]);
                    // NO COLOUR OVERRIDE ON THE STRIKE. The tell is red because a tell reads as
                    // danger first - that is deliberate and it stays. The strike is the other half
                    // of the sentence: it is where the player learns WHAT hit them. Forcing the same
                    // salmon on both made every enemy in the game swing the identical ribbon, so a
                    // poison ooze's dissolve, a golem's arcane eruption and a drake's fire breath
                    // were colour-identical at the only moment that could have told them apart -
                    // while the row hue was resolved on this very line and thrown away.
                    (e.StrikeInst, e.StrikeVis) = SpawnSweep(
                        pending, EnemyAttackTags(rt), VfxBudget.Priority.Critical,
                        (float)pending.OriginZ + 0.5f, sockets: e.BodyActive ? e.Body : null);
                    e.PendingSweep = null;
                }
                else if (rt.DistanceTo(playerSim) <= rt.AttackRadius + 0.6)
                {
                    // Certified defense pipeline: DEF + armor eff + Protection +
                    // shield + fortify + min-1 + Thorns. P11: height-gated.
                    var enemyH = TerrainHeightField.H(rt.Position[0], rt.Position[1]);
                    if (_pc is not null
                        && Math.Abs(_player.Position.Y - enemyH) <= CombatHeightGate)
                    {
                        var dmg = EnemyAttackResolver.Resolve(rt, _pc);
                        _lastEvent = $"{rt.Definition.Name} hits you for {dmg:F0}";
                        _fx?.FloatText(_player.GlobalPosition, $"-{dmg:F0}",
                            VisualTheme.DamageColor(EnemyAttackTags(rt)));
                    }
                }
            }
            else if (e.Telegraph is not null && rt.AttackPhase is not ("windup" or "active"))
            {
                // Interrupted or staggered mid-windup: retire the promise rather than leaving a tell
                // hanging over an enemy that is no longer going to swing. A kill never reaches this
                // branch - a corpse continues above - so the death block retires a corpse's attack.
                e.Telegraph.Finish();
                e.Telegraph = null;
                e.PendingSweep = null;
            }

            // (hurtbox pose already refreshed in the single pass at the top of the frame)
            // P11: enemies stand on the terrain
            e.Node.Position = new Vector3(
                (float)rt.Position[0],
                TerrainHeightField.H(rt.Position[0], rt.Position[1]),
                (float)rt.Position[1]);
            e.RootWorld = e.Node.Position;

            // An active body tints through its own ledger (5.12); these materials belong to the hidden
            // sprite, and writing 600 of them a frame is exactly the cost a body arm saves (8).
            if (e.BodyActive) continue;

            // Telegraph: flash red during windup; hit flash overrides in white.
            // Tint the textured SIDE faces (white base) when present, else the
            // colored body box.
            Color Tint(Color baseColor) =>
                _now < e.FlashUntil ? new Color(1f, 1f, 1f)
                : rt.IsInWindup
                    ? baseColor.Lerp(new Color(1, 0.1f, 0.1f), (float)rt.WindupProgress)
                    : baseColor;
            if (e.SideMats.Count > 0)
            {
                // On a textured face the flash rides EMISSION (see BillboardCube.Build). Tint still
                // answers white for the flash window, and white is the art's own resting colour, so
                // through albedo alone the flash drew nothing on any creature that has a sprite.
                var flash = _now < e.FlashUntil ? new Color(1, 1, 1) * 0.8f : Colors.Black;
                foreach (var sm in e.SideMats)
                {
                    sm.AlbedoColor = Tint(Colors.White);
                    sm.Emission = flash;
                }
            }
            else if (e.BodyMat is not null)
                e.BodyMat.AlbedoColor = Tint(CategoryColors.GetValueOrDefault(
                    rt.Definition.Category, new Color(0.8f, 0.3f, 0.3f)));
        }

        // Every combat mutation of the tick is done (the kernel, the static hitboxes, the enemy loop),
        // so this is the one point where the state the parity trace hashes is final for the tick.
        TraceTick();

        // Pose every body on this tick's final sim state (5.3 step 8), BEFORE anything draws, so a limb
        // that reads a socket reads this tick's pose (D7, 6.7). Presentation only: it reads the runtime
        // and writes nodes, never a value the sim or the hash reads.
        BodyPass(delta);
        PeopleBodyPass(delta);

        // Then draw what the tick produced (build spec 5.3). DrawPass writes nothing a hit or an AI
        // decision is computed from, which is why it can sit after the hash without the hash missing
        // anything - and what the parity trace exists to keep true. The socket lock notes which renderers
        // draw this tick first, and checks them once the tick is over (9.4).
        CollectSocketLockDraws();
        DrawPass();

        // Resource respawn ticking + depleted visuals/collision (certified runtime)
        foreach (var (node, visual) in _resources)
        {
            node.Update(delta);
            if (node.Depleted && visual.Visible)
            {
                visual.Visible = false;
                SetResourceSolid(visual, false);   // no invisible wall once chopped
            }
            else if (!node.Depleted && !visual.Visible)
            {
                visual.Visible = true;
                SetResourceSolid(visual, true);
            }
        }

        UpdateInteractionPrompt();

        if (_hud is not null && _pc is not null)
        {
            var alive = _enemies.Count(x => x.Runtime.IsAlive);

            var hpFrac = (float)Math.Clamp(
                _pc.Health / Math.Max(1, _pc.MaxHealthValue), 0, 1);
            _hpFill.Size = new Vector2(BarW * hpFrac, _hpFill.Size.Y);
            _hpLabel.Text = $"HP  {(int)_pc.Health} / {(int)_pc.MaxHealthValue}";

            var mpFrac = (float)Math.Clamp(_pc.Mana / Math.Max(1, _pc.MaxMana), 0, 1);
            _mpFill.Size = new Vector2(BarW * mpFrac, _mpFill.Size.Y);
            _mpLabel.Text = $"MP  {(int)_pc.Mana} / {(int)_pc.MaxMana}";

            var need = _pc.Leveling.GetExpForNextLevel();
            var xpFrac = need > 0
                ? (float)Math.Clamp((double)_pc.Leveling.CurrentExp / need, 0, 1) : 1f;
            _xpFill.Size = new Vector2(BarW * xpFrac, _xpFill.Size.Y);

            var buffs = string.Join("  ", _pc.Buffs.ActiveBuffs.Select(
                b => $"{b.Name} {b.DurationRemaining:F0}s"));
            _infoLabel.Text = $"Lv {_pc.Leveling.Level}   ·   {_pc.Leveling.CurrentExp} xp"
                              + $"   ·   enemies {alive}/{_enemies.Count}"
                              + (buffs.Length > 0 ? $"\nbuffs: {buffs}" : "");
            _hud.Text = _lastEvent;
        }
        UpdateHotbar();

        // The CombatWorld tick lock (9.4): at the end of the physics tick, every renderer that drew with
        // a socket must have read it on this frame and must agree with the body's own answer now.
        CheckSocketLocks();
    }

    private readonly List<Label> _hotbarSlots = new();

    private void UpdateHotbar()
    {
        if (SkillMgr is null || _pc is null || _hotbarSlots.Count == 0) return;
        for (var i = 0; i < SkillManager.HotbarSlots; i++)
        {
            var label = _hotbarSlots[i];
            var icon = _hotbarIcons[i];
            var id = SkillMgr.Equipped[i];
            if (id is null || SkillDb?.Skills.GetValueOrDefault(id) is not { } def)
            {
                label.Text = $"[{i + 1}]\n—";
                label.Modulate = new Color(1, 1, 1, 0.45f);
                icon.Texture = null;
                continue;
            }
            icon.Texture = IconCache.Get(def.IconPath);
            var ps = SkillMgr.Known[id];
            if (ps.CurrentCooldown > 0)
            {
                label.Text = $"[{i + 1}]\n{ps.CurrentCooldown:F1}s";
                label.Modulate = new Color(1f, 0.45f, 0.4f);
                icon.Modulate = new Color(0.5f, 0.5f, 0.5f);   // dim on cooldown
            }
            else
            {
                var cost = SkillMgr.ManaCostOf(def);
                label.Text = $"[{i + 1}]\n{(int)cost} MP";
                label.Modulate = _pc.Mana >= cost
                    ? new Color(0.7f, 0.9f, 1f)
                    : new Color(1f, 0.5f, 0.45f);
                icon.Modulate = _pc.Mana >= cost
                    ? Colors.White : new Color(0.6f, 0.6f, 0.6f);
            }
        }
    }

    /// <summary>One shared floating hint over whatever is in interaction
    /// range — tells the player the world is clickable.</summary>
    private void UpdateInteractionPrompt()
    {
        if (_player is null || _pc is null) return;
        _prompt ??= CreatePrompt();

        var pos = _player.GlobalPosition;
        string? text = null;
        Vector3 at = default;
        var best = _pc.InteractionRange;

        foreach (var (node, visual) in _resources)
        {
            if (node.Depleted) continue;
            var d = visual.GlobalPosition.DistanceTo(pos);
            if (d < best)
            {
                best = d;
                text = $"{Prettify(node.ResourceType)} (T{node.Tier})\nclick to gather";
                at = visual.GlobalPosition + new Vector3(0, 1.6f, 0);
            }
        }
        foreach (var n in _npcs)
        {
            var d = n.Node.GlobalPosition.DistanceTo(pos);
            if (d < best)
            {
                best = d;
                text = $"{n.Name}\nclick to talk";
                at = n.Node.GlobalPosition + new Vector3(0, 2.2f, 0);
            }
        }
        foreach (var s in _stations)
        {
            var d = s.Node.GlobalPosition.DistanceTo(pos);
            if (d < best)
            {
                best = d;
                text = $"{Prettify(s.Type)} Station (T{s.Tier})\nclick to craft";
                at = s.Node.GlobalPosition + new Vector3(0, 1.9f, 0);
            }
        }

        _prompt.Visible = text is not null;
        if (text is not null)
        {
            _prompt.Text = text;
            _prompt.GlobalPosition = at;
        }
    }

    private Label3D CreatePrompt()
    {
        var prompt = new Label3D
        {
            FontSize = 34,
            OutlineSize = 10,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Modulate = new Color(1f, 1f, 0.75f),
            Visible = false,
        };
        AddChild(prompt);
        return prompt;
    }

    private ColorRect _hpFill = null!, _mpFill = null!, _xpFill = null!;
    private Label _hpLabel = null!, _mpLabel = null!, _infoLabel = null!;
    private readonly List<TextureRect> _hotbarIcons = new();
    private const float BarW = 440f;

    private void BuildHud()
    {
        var layer = new CanvasLayer();

        // -- HP / MP / XP bars, top-left (renderer.py:3173-3193) --
        _hpFill = BuildBar(layer, 16, 36, new Color(0.14f, 0.03f, 0.03f),
            new Color(0.86f, 0.22f, 0.2f), out _hpLabel, 18);
        _mpFill = BuildBar(layer, 58, 28, new Color(0.03f, 0.05f, 0.14f),
            new Color(0.3f, 0.5f, 1f), out _mpLabel, 16);
        _xpFill = BuildBar(layer, 92, 12, new Color(0.05f, 0.05f, 0.05f),
            new Color(0.95f, 0.82f, 0.3f), out var xpLbl, 10);
        xpLbl.Visible = false;

        _infoLabel = new Label { Position = new Vector2(18, 110) };
        _infoLabel.AddThemeFontSizeOverride("font_size", 18);
        _infoLabel.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0));
        _infoLabel.AddThemeConstantOverride("outline_size", 4);
        layer.AddChild(_infoLabel);

        // Event / buffs line (kept as text)
        _hud = new Label { Position = new Vector2(18, 142) };
        _hud.AddThemeFontSizeOverride("font_size", 16);
        _hud.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0));
        _hud.AddThemeConstantOverride("outline_size", 4);
        layer.AddChild(_hud);

        // -- Skill hotbar: 5 bigger icon slots, centered along the bottom.
        // A full-width bottom strip holds the bar so it's always fully on
        // screen (the old CenterBottom preset grew the row BELOW the edge).
        var hotbarHolder = new Control();
        hotbarHolder.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        hotbarHolder.OffsetTop = -122;    // strip height
        hotbarHolder.OffsetBottom = -20;  // margin above the bottom edge
        hotbarHolder.MouseFilter = Control.MouseFilterEnum.Ignore;
        layer.AddChild(hotbarHolder);

        var bar = new HBoxContainer();
        bar.AddThemeConstantOverride("separation", 10);
        bar.SetAnchorsPreset(Control.LayoutPreset.Center);
        bar.GrowHorizontal = Control.GrowDirection.Both;
        bar.GrowVertical = Control.GrowDirection.Both;
        for (var i = 0; i < SkillManager.HotbarSlots; i++)
        {
            var slot = new PanelContainer { CustomMinimumSize = new Vector2(140, 92) };
            var holder = new Control { CustomMinimumSize = new Vector2(140, 92) };
            var icon = new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            icon.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            var label = new Label
            {
                Text = $"[{i + 1}]\n—",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ClipText = true,
            };
            label.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            label.AddThemeFontSizeOverride("font_size", 16);
            label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0));
            label.AddThemeConstantOverride("outline_size", 4);
            holder.AddChild(icon);
            holder.AddChild(label);
            slot.AddChild(holder);
            bar.AddChild(slot);
            _hotbarSlots.Add(label);
            _hotbarIcons.Add(icon);
        }
        hotbarHolder.AddChild(bar);
        AddChild(layer);
    }

    /// <summary>Background + fill + centered label bar; returns the fill
    /// (whose width is set to fraction*BarW each frame).</summary>
    private static ColorRect BuildBar(CanvasLayer layer, float y, float h,
                                      Color bg, Color fg, out Label label,
                                      int fontSize)
    {
        layer.AddChild(new ColorRect
        { Position = new Vector2(16, y), Size = new Vector2(BarW, h), Color = bg });
        var fill = new ColorRect
        { Position = new Vector2(16, y), Size = new Vector2(BarW, h), Color = fg };
        layer.AddChild(fill);
        label = new Label
        {
            Position = new Vector2(16, y - 2),
            Size = new Vector2(BarW, h),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0));
        label.AddThemeConstantOverride("outline_size", 4);
        layer.AddChild(label);
        return fill;
    }
}
