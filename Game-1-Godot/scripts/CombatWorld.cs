using System.Text.Json.Nodes;
using Game1.Core;
using Game1.Core.Combat;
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
}

public partial class CombatWorld : Node3D
{
    private sealed class LiveEnemy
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
    }

    private readonly HitboxSystem _hitboxes = new();
    private readonly CombatDataLoader _combatData = new();
    private readonly List<LiveEnemy> _enemies = new();
    private readonly Dictionary<string, LiveEnemy> _byId = new();
    private PythonRandom _rng = new(0);
    // Enemy AI draws from _rng every frame; spawn PLACEMENT gets its own isolated
    // stream so re-spawning on each window recenter can't perturb live AI behaviour.
    private PythonRandom _spawnRng = new(0);

    // Streamed-enemy refs — the certified origin spawn, replayed per window.
    private EnemyDatabase? _enemyDb;
    private BiomeGenerator? _enemyBiomes;
    private Game1.Core.World.Geography.WorldMap? _enemyWorldMap;
    private int _enemyChunkRadius;

    private PlayerController? _player;
    private AttackStateMachine _playerAttack = new("player");
    private AttackDefinition? _unarmed;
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
    private const double MeleeReach = 1.8;   // matches the unarmed weaponRange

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
        _rng = new PythonRandom(worldSeed ^ 0x5DEECE66D);
        _spawnRng = new PythonRandom(worldSeed ^ 0x5DEECE66D ^ 0x9E3779B9);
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
        _orch = new TagAttackOrchestrator(_pc, registry,
                                          new PythonRandom(worldSeed ^ 101),
                                          new PythonRandom(worldSeed ^ 202));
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
            var hits = 0;
            foreach (var e in _enemies)
            {
                if (!e.Runtime.IsAlive) continue;
                if (e.Runtime.DistanceTo(psim) > radius) continue;
                _orch.PlayerAttackEnemyWithTags(e.Runtime,
                    new List<string> { "physical" },
                    new Dictionary<string, object?> { ["baseDamage"] = 10.0 });
                e.FlashUntil = _now + 0.13;
                _fx?.PunchScale(e.Node);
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

        _unarmed = _combatData.GetWeaponAttack("unarmed", weaponRange: 1.8);
        _hitboxes.RegisterHurtbox("player", 0.4);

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
                            (long X, long Y) chunk)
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
        var tex = IconCache.Get(def.IconPath);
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
        };
        _enemies.Add(live);
        _runtimes.Add(runtime);
        _byId[entityId] = live;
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
    /// view (both alias _runtimes) stay valid.</summary>
    public void ClearStreamedEnemies()
    {
        foreach (var e in _enemies)
        {
            _hitboxes.UnregisterHurtbox(e.EntityId);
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
                    SpawnEnemy(def, (ex, ey), (cx, cy));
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
        // Debug keys work anytime (before the menu guard)
        if (@event is InputEventKey { Pressed: true, Echo: false } dbg
            && dbg.PhysicalKeycode is Key.F1 or Key.F2 or Key.F3
                or Key.F4 or Key.F5 or Key.F6 or Key.F7 or Key.F8 or Key.F9)
        {
            HandleDebugKey(dbg.PhysicalKeycode);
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
        }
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

        // One derived call: the visual row supplies colour + archetype feel, the geometry table
        // supplies the generator, and the budget is asked once. Adding an element is a JSON row and
        // adding a geometry is one table entry — neither touches this call site.
        VfxDirector.PlaySkill(
            _skillVfx, tags, origin, target,
            circleRadius: ParamF(def, "circle_radius", 3f),
            coneRange: ParamF(def, "cone_range", 3f));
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
        if (_player is null || _unarmed is null || _pc is null) return;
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

        // Enemy or air: face the click, then the certified swing/hitbox path
        var playerSim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);
        var aim = hitEnemy is not null
            ? hitEnemy.Node.GlobalPosition - _player.GlobalPosition
            : dir;
        _playerFacingDeg = PyMath.Degrees(Math.Atan2(aim.Z, aim.X));

        if (hitEnemy is not null)
        {
            var reach = MeleeReach + hitEnemy.Runtime.HurtboxRadius + 0.5;
            if (hitEnemy.Runtime.DistanceTo(playerSim) > reach)
            {
                _lastEvent = $"{hitEnemy.Runtime.Definition.Name}: out of reach";
                return;
            }
        }
        if (_playerAttack.StartAttack(_unarmed, new Dictionary<string, object?>()))
        {
            _lastEvent = "swing!";
            _hands?.PlayAttack();
            // Melee slash arc toward the facing (sim angle a → world yaw -a). Colour comes from the
            // SAME tags the damage is resolved with, so a fire weapon's swing is fire-coloured
            // automatically and the arc can never claim an element the hit does not deal.
            _skillVfx?.Wedge(_player.GlobalPosition, -(float)_playerFacingDeg,
                0.5f, 2.0f, VisualTheme.ColorFor(MeleeTags()));
        }
    }

    /// <summary>
    /// What the player's melee swing IS, as tags. One source for the arc's colour, the damage
    /// resolution and the damage number, so those three can never disagree about the element.
    /// Falls back to the unarmed default when nothing weapon-like is equipped.
    /// </summary>
    private List<string> MeleeTags()
    {
        var weapon = _pc?.Equipment.Slots.TryGetValue("weapon", out var w) == true ? w : null;
        if (weapon?.EffectTags is JsonArray arr)
        {
            var tags = arr
                .Select(n => n?.GetValue<string>() ?? "")
                .Where(t => t.Length > 0)
                .ToList();
            if (tags.Count > 0) return tags;
        }
        return new List<string> { "physical" };
    }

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

    public override void _PhysicsProcess(double delta)
    {
        if (_player is null) return;
        _now += delta;
        var dtMs = delta * 1000.0;
        var playerSim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);

        // Skills/mana/buff ticks (character.py update loop)
        SkillMgr?.UpdateCooldowns(delta);
        _pc?.TickManaAndBuffs(delta);
        UpdateResourceNameplate(playerSim);

        // ONE pose pass, before any contact test. Enemy hurtboxes used to be refreshed later in the
        // frame (inside the enemy loop, after _hitboxes.Update), so the player's attacks resolved
        // against LAST tick's enemy positions — a systematic one-tick lag that a swept hitbox, which
        // pins contact to a single frame, would turn from invisible into a visible miss.
        _hitboxes.UpdateHurtboxPosition("player", playerSim.X, playerSim.Y);
        foreach (var le in _enemies)
            if (le.Runtime.IsAlive)
                _hitboxes.UpdateHurtboxPosition(le.EntityId, le.Runtime.Position[0], le.Runtime.Position[1]);

        // Player attack phases → hitbox on active start
        foreach (var ev in _playerAttack.Update(dtMs))
        {
            if (ev.Data.TryGetValue("phase", out var ph) && ph is "active"
                && _playerAttack.CurrentAttack is { } atk)
            {
                var hbDef = CombatDataLoader.HitboxDefFromAttack(atk);
                var world = hbDef.ComputeWorldPosition(playerSim.X, playerSim.Y,
                                                       _playerFacingDeg);
                _hitboxes.SpawnHitbox(hbDef, world, _playerFacingDeg, "player",
                                      atk.ActiveMs, new Dictionary<string, object?>());
            }
        }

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

            if (heightOk && hit.AttackerId == "player"
                && _byId.TryGetValue(hit.TargetId, out var target)
                && target.Runtime.IsAlive && _orch is not null)
            {
                // The CERTIFIED path: full composition + defense + loot + EXP
                var res = _orch.PlayerAttackEnemyWithTags(
                    target.Runtime, MeleeTags(),
                    new Dictionary<string, object?> { ["baseDamage"] = 10.0 });
                var name = target.Runtime.Definition.Name;

                // Impact feedback: white flash + punch + damage number
                target.FlashUntil = _now + 0.13;
                _fx?.PunchScale(target.Node);
                // Colour derived from the element row rather than a literal, so a fire strike's
                // numbers match its effect automatically and a new element needs no edit here.
                _fx?.FloatText(target.Node.GlobalPosition,
                    $"{res.TotalDamage:F0}" + (res.IsCrit ? "!" : ""),
                    VisualTheme.DamageColor(MeleeTags(), res.IsCrit),
                    res.IsCrit ? FxManager.CritScale : 1f);

                if (!target.Runtime.IsAlive)
                {
                    _lastEvent = $"killed {name}!" + (res.Loot.Count > 0
                        ? " loot: " + string.Join(", ",
                            res.Loot.Select(l => $"{l.Quantity}x {l.MaterialId}"))
                        : "");
                    _hitboxes.UnregisterHurtbox(target.EntityId);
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
        }

        // Enemy AI + phased attacks (all certified EnemyRuntime logic)
        RebuildBlockedTiles();   // walkability oracle for MoveTowards this frame
        foreach (var e in _enemies)
        {
            var rt = e.Runtime;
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
                    e.Aura.Sync(StatusVisualSnapshot.From(effects));
                }
                else e.Aura?.Sync(null);
            }
            else if (e.Aura is not null)
            {
                e.Aura.QueueFree();
                e.Aura = null;
            }

            if (!rt.IsAlive)
            {
                if (!e.CorpseShown)
                {
                    e.CorpseShown = true;
                    // Single kill-count site for ALL kill paths (weapon,
                    // skill, AoE, DoT) — feeds combat-quest baselines
                    _pc?.Activities.RecordActivity("combat", 1);
                    e.Label.Visible = false;
                    var grey = new Color(0.3f, 0.3f, 0.3f);
                    if (e.BodyMat is not null) e.BodyMat.AlbedoColor = grey;
                    foreach (var sm in e.SideMats) sm.AlbedoColor = grey;
                    e.Node.RotateZ(Mathf.DegToRad(80));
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

            if (rt.CanAttack() && rt.DistanceTo(playerSim) <= 1.5)
                rt.StartPhasedAttack(playerSim);

            var transition = rt.UpdateAttackPhase(dtMs);
            if (transition == "active_start")
            {
                LungeEnemy(e, playerSim);   // attack lunge animation
                if (rt.DistanceTo(playerSim) <= rt.AttackRadius + 0.6)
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
                            new Color(1f, 0.25f, 0.2f));
                    }
                }
            }

            // (hurtbox pose already refreshed in the single pass at the top of the frame)
            // P11: enemies stand on the terrain
            e.Node.Position = new Vector3(
                (float)rt.Position[0],
                TerrainHeightField.H(rt.Position[0], rt.Position[1]),
                (float)rt.Position[1]);

            // Telegraph: flash red during windup; hit flash overrides in white.
            // Tint the textured SIDE faces (white base) when present, else the
            // colored body box.
            Color Tint(Color baseColor) =>
                _now < e.FlashUntil ? new Color(1f, 1f, 1f)
                : rt.IsInWindup
                    ? baseColor.Lerp(new Color(1, 0.1f, 0.1f), (float)rt.WindupProgress)
                    : baseColor;
            if (e.SideMats.Count > 0)
                foreach (var sm in e.SideMats) sm.AlbedoColor = Tint(Colors.White);
            else if (e.BodyMat is not null)
                e.BodyMat.AlbedoColor = Tint(CategoryColors.GetValueOrDefault(
                    rt.Definition.Category, new Color(0.8f, 0.3f, 0.3f)));
        }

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
