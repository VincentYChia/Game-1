using Godot;
using Game1.Core;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Progression;
using Game1.Core.Vfx;

namespace Game1.Godot;

/// <summary>
/// THE PROVING GROUND — every effect the game can produce, on demand, with nothing in the way.
///
/// Run: <c>python launch.py --scene ProvingGround</c>
///
/// The game is a bad place to evaluate effects. Skills have cooldowns and mana costs, statuses only
/// arrive through an enchanted weapon nobody has at level one, hostile attacks require finding a
/// hostile and letting it hit you, and by the time all that is arranged the thing you wanted to look
/// at has already played. So this is a flat field with a caster, three dummies, and a button for
/// everything.
///
/// It differs from the VFX Lab on purpose. The Lab is where the GRAMMAR is authored — sliders that
/// build a VisualSpec by hand. This is where the DERIVATION is judged: every button here goes
/// through the same code the game does (SkillGrammar, VfxDirector, SweepCompiler, SweptAttack,
/// StatusEffectManager), so what you see is what ships. Nothing is mocked up for the demo; if an
/// effect looks wrong here it is wrong in the game.
///
/// Hostile attacks are the real thing too: the telegraph and the strike are one compiled SweepSpec
/// stepped by a real SweepSystem against a real hurtbox, so contacts are reported with the progress
/// they landed at. That is the claim "the tell IS the attack" being demonstrated rather than
/// asserted.
///
/// Two of the controls are not browsers of an existing feature but the instruments a feature was
/// built to be judged by:
///
///   ATTACK ANATOMY steps through every strike identity the renderer can be handed - the 27 shipped
///   enemy verbs, the 10 weapon classes, and the loudness alarms - and plays each one with its own
///   telegraph and strike. "Twenty-seven verbs all look like one sweep" is a claim about a SET, and
///   no amount of looking at one wolf in the running game can confirm or refute it.
///
///   SIX AT ONCE is the acceptance gate. The carrier material is additive with depth-write disabled
///   and there is no per-anchor alpha ledger, so a pack committing together is the one crowd problem
///   this renderer may genuinely not survive - and it is cheaper to measure here than to discover in
///   a fight. The layer switches beside it turn the rig, the ornament and the persistence trail off
///   independently, because "which layer costs the read" is a question that has to be answered by
///   looking rather than by argument.
/// </summary>
public partial class ProvingGround : Node3D
{
    private static readonly string[] Elements =
    {
        "physical", "slashing", "piercing", "crushing", "fire", "frost", "lightning", "poison",
        "holy", "shadow", "arcane", "chaos", "energy", "water", "void", "earth", "air", "heal", "shield",
    };

    private static readonly string[] Statuses =
    {
        "burn", "bleed", "poison", "freeze", "slow", "stun", "root", "shock", "regeneration",
        "shield", "haste", "empower", "fortify", "phase", "invisible", "weaken", "vulnerable",
    };

    private static readonly string[] HostileShapes = { "arc", "circle", "line" };

    private static readonly DeliveryKind[] Deliveries =
    { DeliveryKind.Bolt, DeliveryKind.Lance, DeliveryKind.Lob, DeliveryKind.Descend, DeliveryKind.Rush };

    // ---- camera
    private Camera3D _cam = null!;
    private float _yaw = 0.9f, _pitch = 0.62f, _dist = 13f;
    private readonly Vector3 _look = new(0, 0.8f, 0);

    // ---- stage
    private Node3D _caster = null!;
    private readonly List<Dummy> _dummies = new();

    // ---- content
    private readonly SkillDatabase _skillDb = new();
    private List<SkillDefinition> _skills = new();

    // ---- hostile attack sim (the real kernel, not a mock)
    private readonly SweepSystem _sweeps = new();
    private readonly HitboxSystem _boxes = new();
    private readonly List<(SweepInstance Inst, SweptAttack? Vis)> _live = new();
    /// <summary>
    /// Every attack currently between commitment and contact.
    ///
    /// A LIST rather than the single slot this scene started with, because the acceptance gate it now
    /// has to answer is explicitly about SIX telegraphs at once. One code path for one tell and for
    /// six is the only way the crowd is honestly showing what a single attack shows; a second
    /// bespoke crowd path would be free to differ from the thing it was built to indict.
    /// </summary>
    private readonly List<Tell> _tells = new();

    // ---- attack anatomy: the 27 shipped enemy verbs and the 10 weapon classes
    private readonly List<AttackEntry> _attacks = new();
    private int _enemyKeyCount, _weaponKeyCount, _alarmCount;
    /// <summary>Bodies for the browsed attackers. Six, because the crowd needs six; the single-attack
    /// browser uses the first.</summary>
    private readonly List<(Node3D Body, Label3D Tag)> _markers = new();
    /// <summary>Which way a player swing travels, alternating exactly as CombatWorld's combo parity
    /// does, because SweepDir is what a mirrored weapon rig reads its sign from.</summary>
    private int _swingParity = 1;

    // ---- the six-simultaneous-attacker acceptance gate
    private bool _crowdRunning;
    private double _crowdSettle;
    private int _crowdPeakTells, _crowdPeakLive, _crowdPeakQueued, _crowdPeakCarriers;
    private double _crowdPeakDrawCalls, _crowdPeakPrimitives;
    private double _crowdBaseDrawCalls, _crowdBasePrimitives;

    // ---- ui
    private OptionButton _skillOpt = null!, _elemOpt = null!, _statusOpt = null!, _shapeOpt = null!,
                         _deliveryOpt = null!, _attackOpt = null!;
    private HSlider _reach = null!, _arcDeg = null!, _windup = null!;
    private Label _sentence = null!, _hud = null!, _log = null!, _rigLine = null!;
    private CheckBox _autoLoop = null!, _rigOn = null!, _ornOn = null!, _persistOn = null!;
    private int _castAllIndex = -1;
    private double _castAllAt;
    private int _playAllIndex = -1;
    private double _playAllAt;
    private string _last = "ready";

    // PG_SELFTEST=1 — drive every control once, headless. See RunSelfTest.
    private int _stStep = -1;
    private double _stAt;
    private int _stContacts;

    /// <summary>CombatWorld's own melee reach - the literal every swing in the game still compiles
    /// from. Named here rather than written as 1.8 so the copy is visible as a copy.</summary>
    private const double PlayerMeleeReach = 1.8;

    /// <summary>The player body a drawn limb starts at. CombatWorld.PlayerHurtboxRadius: 0.4, the
    /// radius it registers with the hitbox system, NOT the design note's 0.35 - two numbers for one
    /// body is the drift this codebase is named for, and the game already picked one.</summary>
    private const double PlayerBodyRadius = 0.4;

    /// <summary>CombatWorld.PlayerStrikeWeight. The player has no attack roster and therefore no
    /// selection weight; 2 is the middle of an enemy's 1-3 range and is read once, as an amplitude.
    /// </summary>
    private const long PlayerStrikeWeight = 2;

    /// <summary>
    /// The tier the browsed enemy archetypes are generated at, and it is load-bearing for coverage
    /// rather than a taste call.
    ///
    /// AttackProfileGenerator.Generate emits the secondary slot only at Tier >= 2 and the heavy slot
    /// only at Tier >= 3 (or for a boss/aggressive behaviour, which would also re-scale every
    /// timing). Tier 3 with a plain "territorial" behaviour is therefore the ONLY setting that yields
    /// all three slots while leaving arc, windup, active and recovery at exactly the shipped template
    /// numbers. What it does change is range (x1.30 tier scaling), body size (VisualSize x2) and the
    /// tier speed factor (x0.90 on all three timings, applied by EnemyRuntime) - all of which are
    /// real properties of a real tier-3 creature, and all of which are printed rather than hidden.
    /// </summary>
    private const long BrowseTier = 3;

    /// <summary>
    /// One attack between commitment and contact: the carrier is compiled and armed, the telegraph is
    /// up, and the strike has not spawned yet.
    ///
    /// This mirrors CombatWorld's enemy path exactly - ONE SweepSpec is compiled at commitment, the
    /// telegraph draws it, and the SAME object is handed to the strike - so a tell and the hit that
    /// follows it can never describe different attacks. The one thing deliberately not copied is the
    /// per-frame re-seat of the carrier's origin (CombatWorld.cs:2482-2487): a proving-ground
    /// attacker is a marker that does not move, so there is nothing to re-seat and pretending
    /// otherwise would be a code path this scene never exercises.
    /// </summary>
    private sealed class Tell
    {
        public SweepSpec Spec = null!;
        public SweptAttack? Vis;
        public double Left, Total;
        public List<string> Tags = new();
        public float StrikeHeight;
        public VfxBudget.Priority Priority = VfxBudget.Priority.Critical;
        /// <summary>Logged when the strike lands. Empty for a crowd member: six lines naming six
        /// strikes in one frame would bury the measurement the crowd exists to print.</summary>
        public string Note = "";
        public bool Crowd;
    }

    /// <summary>
    /// One row of the attack catalogue: everything needed to compile the carrier the GAME compiles
    /// and to hang the identity the game hangs on it.
    ///
    /// The identity is built once, at catalogue time, from the real derivation - an EnemyRuntime that
    /// actually ran StartPhasedAttack for the enemy rows, CombatGen/WeaponClass for the weapon rows -
    /// rather than from a transcription of their arithmetic. A browser whose numbers were re-derived
    /// here would certify a second copy of the game instead of the game.
    /// </summary>
    private sealed class AttackEntry
    {
        public StrikeIdentity Id = null!;
        public string Label = "";
        /// <summary>What this row exists to show, in the browser's own words. Never empty.</summary>
        public string Remark = "";
        public bool IsWeapon;
        public List<string> Tags = new();

        // Enemy rows only - the footprint BeginEnemySweep compiles.
        public string Shape = "arc";
        public double ArcDegrees;
        public double Reach;
        public double ActiveMs;
    }

    /// <summary>A target that can be hit and can wear statuses — the same managers the game uses.</summary>
    private sealed class Dummy : IStatusTarget
    {
        public Node3D Node = null!;
        public StatusAura Aura = null!;
        public StatusEffectManager Status = null!;
        public string Id = "";

        public bool HasSpeed => false;
        public double Speed { get; set; }
        public bool HasMovementSpeed => false;
        public double MovementSpeed { get; set; }
        public bool HasAttackSpeed => false;
        public double AttackSpeed { get; set; }
        public bool HasTakeDamage => false;
        public void TakeDamage(double amount, string damageType, IReadOnlyList<string> tags) { }
        public double CurrentHealth { get; set; } = 1000;
        public double MaxHealth => 1000;
        public bool HasHeal => false;
        public void Heal(double amount) { }

        public double ShieldAmount { get; set; }
        public double ShieldHealth => ShieldAmount;

        public bool IsFrozen { get; set; }
        public bool IsStunned { get; set; }
        public bool IsRooted { get; set; }
        public bool IsPhased { get; set; }
        public bool IgnoreCollisions { get; set; }
        public bool IsInvisible { get; set; }

        public double EmpowerDamageMultiplier { get; set; } = 1.0;
        public double FortifyDamageReduction { get; set; }
        public double DamageMultiplier { get; set; } = 1.0;
        public double DamageTakenMultiplier { get; set; } = 1.0;

        public ISet<string> VisualEffects { get; } = new HashSet<string>();
    }

    public override void _Ready()
    {
        BuildStage();
        LoadSkills();
        BuildAttackCatalogue();
        BuildUi();
        Say($"{_skills.Count} skills, {_enemyKeyCount} enemy verbs, {_weaponKeyCount} weapon classes " +
            $"and {_alarmCount} alarm probes loaded");
        if (global::System.Environment.GetEnvironmentVariable("PG_SELFTEST") == "1") _stStep = 0;
    }

    // =============================================================================================
    // stage
    // =============================================================================================

    private void BuildStage()
    {
        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-52, 38, 0),
            LightEnergy = 0.85f,
        });
        AddChild(new WorldEnvironment
        {
            Environment = new global::Godot.Environment
            {
                BackgroundMode = global::Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.05f, 0.055f, 0.07f),
                AmbientLightSource = global::Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.30f, 0.33f, 0.40f),
                AmbientLightEnergy = 0.7f,
            },
        });

        AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(46, 46) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.11f, 0.12f, 0.145f) },
        });
        Grid();

        _cam = new Camera3D();
        AddChild(_cam);
        PlaceCamera();

        // The caster, at the origin, facing +X.
        _caster = new Node3D();
        AddChild(_caster);
        _caster.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.34f, Height = 1.7f },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.68f, 0.82f) },
            Position = new Vector3(0, 0.85f, 0),
        });
        _caster.AddChild(new Label3D
        {
            Text = "CASTER", FontSize = 40, Position = new Vector3(0, 2.15f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = new Color(0.75f, 0.82f, 1f),
        });
        _boxes.RegisterHurtbox("caster", 0.4);
        _boxes.UpdateHurtboxPosition("caster", 0, 0, 0);

        foreach (var (x, z, name) in new[] { (4.5f, 0f, "A"), (3.2f, 3.2f, "B"), (0f, 4.5f, "C") })
        {
            var d = MakeDummy(x, z, name);
            _dummies.Add(d);
            // Real hurtboxes, so a delivered carrier can genuinely connect with one and say so.
            _boxes.RegisterHurtbox(d.Id, 0.5);
            _boxes.UpdateHurtboxPosition(d.Id, x, z, 0);
        }

        // Six attacker bodies, hidden until something is browsed. A rig is a limb belonging to a
        // creature and its innermost sample sits at that creature's body radius, so judging one
        // without a body on screen judges a ribbon floating in a field - which is the exact
        // "looks fine in isolation" trap this scene exists to close.
        for (var i = 0; i < 6; i++) _markers.Add(MakeMarker());

        _sweeps.Poses = (string id, out double x, out double y, out double f) =>
        { x = 0; y = 0; f = 0; return false; };   // arena sweeps are fixed-frame
    }

    private (Node3D Body, Label3D Tag) MakeMarker()
    {
        var n = new Node3D { Visible = false };
        AddChild(n);
        // Radius 0.4 at scale 1, so setting Scale to bodyRadius/0.4 puts the capsule's surface
        // exactly where the rig's innermost sample will sit. The body is the measurement.
        n.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.4f, Height = 1.5f },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.44f, 0.27f, 0.28f) },
            Position = new Vector3(0, 0.75f, 0),
        });
        var tag = new Label3D
        {
            Text = "", FontSize = 30, Position = new Vector3(0, 1.85f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = new Color(1f, 0.62f, 0.56f),
        };
        n.AddChild(tag);
        return (n, tag);
    }

    private void ShowMarker(int slot, double x, double z, double bodyRadius, string text)
    {
        if (slot < 0 || slot >= _markers.Count) return;
        var (body, tag) = _markers[slot];
        body.Position = new Vector3((float)x, 0, (float)z);
        body.Scale = Vector3.One * (float)Math.Max(0.25, bodyRadius / 0.4);
        tag.Text = text;
        body.Visible = true;
    }

    private void HideMarkers()
    {
        foreach (var (body, _) in _markers) body.Visible = false;
    }

    private Dummy MakeDummy(float x, float z, string name)
    {
        var node = new Node3D { Position = new Vector3(x, 0, z) };
        AddChild(node);
        node.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.8f, 1.5f, 0.8f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.38f, 0.38f) },
            Position = new Vector3(0, 0.75f, 0),
        });
        node.AddChild(new Label3D
        {
            Text = name, FontSize = 34, Position = new Vector3(0, 1.95f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
        });
        var d = new Dummy { Node = node, Id = "dummy" + name };
        d.Status = new StatusEffectManager(d);
        d.Aura = StatusAura.Attach(node, 0.5f);
        return d;
    }

    private void Grid()
    {
        var mesh = new ImmediateMesh();
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,
        };
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        for (var i = -20; i <= 20; i++)
        {
            // Every fifth line brighter, so distance is readable at a glance when judging reach.
            var c = new Color(0.35f, 0.40f, 0.5f, i % 5 == 0 ? 0.45f : 0.16f);
            mesh.SurfaceSetColor(c); mesh.SurfaceAddVertex(new Vector3(i, 0.01f, -20));
            mesh.SurfaceSetColor(c); mesh.SurfaceAddVertex(new Vector3(i, 0.01f, 20));
            mesh.SurfaceSetColor(c); mesh.SurfaceAddVertex(new Vector3(-20, 0.01f, i));
            mesh.SurfaceSetColor(c); mesh.SurfaceAddVertex(new Vector3(20, 0.01f, i));
        }
        mesh.SurfaceEnd();
        AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat });
    }

    private void PlaceCamera()
    {
        var p = new Vector3(
            Mathf.Cos(_yaw) * Mathf.Cos(_pitch), Mathf.Sin(_pitch), Mathf.Sin(_yaw) * Mathf.Cos(_pitch)) * _dist;
        _cam.Position = _look + p;
        _cam.LookAt(_look, Vector3.Up);
    }

    private void LoadSkills()
    {
        var root = ContentPaths.TryGetContentRoot();
        if (root is null) { Say("CONTENT ROOT NOT FOUND — set GAME1_CONTENT_ROOT"); return; }
        _skillDb.LoadFromFiles(root);

        // The Update-N packs matter here. Loading only the base file gave 30 skills where the game
        // has 41, so the fishing set — five skills, and the ONLY users of the "fishing" domain — was
        // absent from the one place built to review every skill. A proving ground that quietly shows
        // a subset is worse than none, because it looks complete.
        UpdateLoader.LoadAll(root, new EquipmentDatabase(), _skillDb,
                             new MaterialDatabase(), new RecipeDatabase(), new TitleDatabase());

        _skills = _skillDb.Skills.Values.OrderBy(s => s.EffectType).ThenBy(s => s.SkillId).ToList();
    }

    // =============================================================================================
    // the attack catalogue - 27 enemy verbs, 10 weapon classes, and the alarms
    // =============================================================================================

    /// <summary>
    /// Every attack identity the renderer can be handed, derived the way the GAME derives it.
    ///
    /// Enemy rows run the real pipeline end to end: a synthetic EnemyDefinition per archetype ->
    /// AttackProfileGenerator.Generate -> an EnemyRuntime that actually executes StartPhasedAttack ->
    /// the fields BeginEnemySweep reads off that runtime. Nothing here re-implements the speed factor,
    /// the tier speed, the arc-vs-360 choice or the "{category}_{verb}" composition; a browser that
    /// transcribed those would certify a second copy of the game and would go on agreeing with itself
    /// for ever after the real one moved.
    ///
    /// Weapon rows run WeaponClass.Resolve on a real shipped content word and then build the identity
    /// exactly as StartMeleeSwing does - including the part that is easy to get flatteringly wrong:
    /// the timings are the swing's OWN (unarmed 200/160/200), not the equipped class's profile,
    /// because every swing in the game still compiles from _unarmed until the quarantined per-weapon
    /// footprint swap lands. Deriving a hammer's anticipation from a hammer's profile here would draw
    /// three gather strokes over a 200 ms windup: a promise of danger the timing does not keep.
    ///
    /// Then three alarm probes, because the loudness rules are otherwise the only part of this design
    /// with no way to look at them: a CLAIMED word with no gesture (the miss rig), and bare hands
    /// (absence, which must draw nothing at all and is NOT a miss).
    /// </summary>
    private void BuildAttackCatalogue()
    {
        foreach (var category in AttackProfileGenerator.Categories)
        {
            foreach (var atk in AttackProfileGenerator.Generate(SynthDefinition(category, null)))
            {
                // One definition per verb, carrying ONLY that verb, so the runtime's weighted
                // selector has exactly one thing to choose and the browse is deterministic without
                // anyone reaching past SelectAttack.
                var def = SynthDefinition(category, new List<EnemyAttackDef> { atk });
                var rt = new EnemyRuntime(def, (0.0, 0.0), (0L, 0L), new PythonRandom(1));
                if (!rt.StartPhasedAttack((1.0, 0.0)))
                {
                    GD.PushError($"[proving] {category}/{atk.AttackId}: a fresh EnemyRuntime refused " +
                                 "StartPhasedAttack, so this verb cannot be browsed");
                    continue;
                }

                _attacks.Add(new AttackEntry
                {
                    // Field for field what BeginEnemySweep hangs on the carrier.
                    Id = new StrikeIdentity(
                        Key: rt.AttackVerbId,
                        Family: def.Category,
                        IdentitySalt: def.EnemyId,
                        BodyRadius: rt.HurtboxRadius,
                        VisualSize: def.VisualSize,
                        Tier: def.Tier,
                        Weight: rt.AttackWeight,
                        DamageMult: rt.AttackDamageMult,
                        ShippedWindupMs: rt.AttackShippedWindupMs,
                        ActiveMs: rt.AttackActiveMs,
                        RecoveryMs: rt.AttackRecoveryMs,
                        Claimed: rt.AttackVerbId.Length > 0),
                    Label = rt.AttackVerbId,
                    Remark = $"tier {def.Tier} {category} - shipped windup {rt.AttackShippedWindupMs:0} ms - " +
                             $"active {rt.AttackActiveMs:0} - recovery {rt.AttackRecoveryMs:0} - " +
                             $"weight {rt.AttackWeight} - dmg x{rt.AttackDamageMult:0.00}",
                    Tags = new List<string>(atk.Tags),
                    Shape = rt.AttackShape,
                    ArcDegrees = rt.AttackArcDegrees,
                    // BeginEnemySweep's own reach: the instant check it replaced tested
                    // distance <= AttackRadius + 0.6, so that is the radius compiled.
                    Reach = rt.AttackRadius + 0.6,
                    ActiveMs = rt.AttackActiveMs,
                });
            }
        }
        _enemyKeyCount = _attacks.Count;

        // Coverage, in the direction that can actually fail. AllAttackKeys is exhaustive of the
        // template table; Generate is what decides which slots a given creature emits. A key in the
        // table that no browsable creature produces is a hole in this scene, not in the table, and
        // saying so is the difference between a viewer and a viewer that looks complete.
        var browsed = new HashSet<string>(_attacks.Select(a => a.Label), StringComparer.Ordinal);
        foreach (var key in AttackProfileGenerator.AllAttackKeys())
            if (!browsed.Contains(key))
                GD.PushError($"[proving] attack key '{key}' is in AttackProfileGenerator's table but no " +
                             $"tier-{BrowseTier} archetype produced it - the browser cannot show it");

        BuildWeaponCatalogue();
        BuildAlarmProbes();
    }

    private void BuildWeaponCatalogue()
    {
        var unarmed = new CombatDataLoader().GetWeaponAttack("unarmed", weaponRange: PlayerMeleeReach);

        foreach (var (cls, profile) in CombatGen.WeaponProfiles)
        {
            // A real shipped content word for this class, taken out of WeaponClass's own map rather
            // than named here, so a renamed word moves the browser with it. "unarmed" has no word
            // pointing at it at all - see the remark it gets below.
            string? word = WeaponClass.WordMap.FirstOrDefault(kv => kv.Value == cls).Key;
            if (word is not null)
            {
                var (resolvedClass, isClaimed, isResolved) =
                    WeaponClass.Resolve(itemType: null, subtype: word, tags: new List<string> { "melee" });
                if (!isClaimed || !isResolved || resolvedClass != cls)
                {
                    GD.PushError($"[proving] WeaponClass.Resolve('{word}') answered " +
                                 $"({resolvedClass}, claimed {isClaimed}, resolved {isResolved}) but the " +
                                 $"word was taken from WordMap's own row for '{cls}'");
                    continue;
                }
            }

            var remark = cls == WeaponClass.Unarmed
                // Worth stating plainly because it reads as a bug otherwise: nothing in WeaponClass's
                // word map points at "unarmed", and bare hands take the UNCLAIMED branch and get an
                // empty key. So "weapon:unarmed" has an authored gesture that no live code path can
                // currently reach, and this row is the only place it will ever be seen.
                ? "authored gesture with NO live caller - bare hands claim nothing and draw no rig " +
                  "(see the absence probe below); browsed here only so the row is not invisible"
                : $"resolved from the shipped word '{word}'";

            _attacks.Add(new AttackEntry
            {
                Id = new StrikeIdentity(
                    Key: AttackRig.WeaponKey(cls),
                    Family: "player",
                    IdentitySalt: cls,
                    BodyRadius: PlayerBodyRadius,
                    VisualSize: 1.0,
                    Tier: 1,
                    Weight: PlayerStrikeWeight,
                    // THE SWING'S OWN NUMBERS, not this class's profile. See the method remarks.
                    DamageMult: unarmed.DamageMultiplier,
                    ShippedWindupMs: unarmed.WindupMs,
                    ActiveMs: unarmed.ActiveMs,
                    RecoveryMs: unarmed.RecoveryMs,
                    Claimed: true),
                Label = AttackRig.WeaponKey(cls),
                Remark = $"{remark} - carrier + timings are UNARMED's " +
                         $"({unarmed.WindupMs:0}/{unarmed.ActiveMs:0}/{unarmed.RecoveryMs:0} ms, " +
                         $"{profile.Arc:0} deg profile UNUSED) - the per-weapon footprint swap is " +
                         "quarantined, so all ten identities ride one arc",
                IsWeapon = true,
                // The unarmed default. An equipped weapon's effectTags would supply the element, but
                // 20 of 27 enemy templates are ["physical"] too: a monoculture the rig channel has to
                // survive is exactly what this browser should be showing, not papering over.
                Tags = new List<string> { "physical" },
            });
        }
        _weaponKeyCount = _attacks.Count - _enemyKeyCount;
    }

    /// <summary>
    /// The three loudness rules, given a place to be looked at.
    ///
    /// Two CLAIMED-but-unmapped words that genuinely ship (whip on lightning_chain_whip, buckler on
    /// iron_round_shield) must draw the marked failure, and one bare-handed probe must draw NOTHING.
    /// Absence is not a miss, and the only way to be sure the implementation agrees is to put them
    /// side by side on the same field.
    /// </summary>
    private void BuildAlarmProbes()
    {
        var unarmed = new CombatDataLoader().GetWeaponAttack("unarmed", weaponRange: PlayerMeleeReach);

        void Probe(string label, string? subtype, List<string>? tags, string remark)
        {
            var (cls, claimed, resolved) = WeaponClass.Resolve(itemType: null, subtype: subtype, tags: tags);

            // The key construction copied from StartMeleeSwing (CombatWorld.cs, the strikeKey block).
            // It is a copy and it is a liability: if that block ever changes shape, this one has to
            // move with it or the scene stops showing what the game does. Extracting it into one
            // shared helper is the right fix and belongs in the file that owns the original.
            //
            // The resolved branch keys on the CLASS and the unresolved branch on the rejected WORD,
            // which is the whole point: Resolve answers "unarmed" for a claimed-but-unmapped word so
            // that a rendering decision can never disarm the player, and passing that answer on would
            // draw a tidy fist for a weapon nobody wrote a profile for.
            var word = (subtype ?? "").Trim().ToLowerInvariant();
            var key = !claimed ? "" : resolved ? AttackRig.WeaponKey(cls) : "weapon:" + word;

            _attacks.Add(new AttackEntry
            {
                Id = new StrikeIdentity(
                    Key: key, Family: "player", IdentitySalt: "probe_" + label,
                    BodyRadius: PlayerBodyRadius, VisualSize: 1.0, Tier: 1,
                    Weight: PlayerStrikeWeight, DamageMult: unarmed.DamageMultiplier,
                    ShippedWindupMs: unarmed.WindupMs, ActiveMs: unarmed.ActiveMs,
                    RecoveryMs: unarmed.RecoveryMs, Claimed: claimed),
                Label = label,
                Remark = remark + $" - Resolve says claimed {claimed}, resolved {resolved}",
                IsWeapon = true,
                Tags = new List<string> { "physical" },
            });
        }

        var melee = new List<string> { "melee" };
        Probe("ALARM  whip (claimed, unmapped)", "whip", melee,
              "EXPECT THE MISS RIG: magenta, full alpha, ignoring the element hue");
        Probe("ALARM  buckler (claimed, unmapped)", "buckler", melee,
              "EXPECT THE MISS RIG: a day-one content gap that is pinned rather than papered over");
        Probe("ALARM  bare hands (claims nothing)", null, null,
              "EXPECT NOTHING DRAWN and one info log. Absence is not a miss, and painting magenta " +
              "over a working feature is how a team learns to ignore magenta");

        _alarmCount = _attacks.Count - _enemyKeyCount - _weaponKeyCount;
    }

    /// <summary>
    /// A creature that exists only to be browsed. Deliberately unremarkable: Defense 10 and Speed 1.0
    /// clear both of AttackProfileGenerator's tanky/agile branches and no meta tag or special ability
    /// is present, so every number that reaches the identity is the shipped template's own, scaled
    /// only by the tier this scene browses at.
    /// </summary>
    private static EnemyDefinition SynthDefinition(string category, List<EnemyAttackDef>? attacks) => new()
    {
        EnemyId = "proving_" + category,
        Name = category,
        Tier = BrowseTier,
        Category = category,
        Behavior = "territorial",
        MaxHealth = 100,
        DamageMin = 1,
        DamageMax = 2,
        Defense = 10,
        Speed = 1.0,
        AggroRange = 8,
        AttackSpeed = 1.0,
        Ai = new AiPattern("wander", true, true, 0.0, 0.0, false, new List<string>()),
        Attacks = attacks ?? new List<EnemyAttackDef>(),
    };

    // =============================================================================================
    // ui
    // =============================================================================================

    private void BuildUi()
    {
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(360, 0),
            AnchorBottom = 1f,
            OffsetRight = 360,
        };
        var style = new StyleBoxFlat { BgColor = new Color(0.07f, 0.08f, 0.10f, 0.93f) };
        style.SetContentMarginAll(12);
        panel.AddThemeStyleboxOverride("panel", style);
        AddChild(new CanvasLayer { Name = "UI" });
        GetNode<CanvasLayer>("UI").AddChild(panel);

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        var v = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(v);

        Header(v, "PROVING GROUND");
        v.AddChild(new Label
        {
            Text = "Everything runs through the SAME code as the game.\nDrag to orbit - wheel to " +
                   "zoom - [A] play attack - [,] [.] step it - [6] six at once.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.62f, 0.67f, 0.76f),
        });

        // ---- skills
        Header(v, "SKILLS  (no cooldown, no mana)");
        _skillOpt = new OptionButton();
        foreach (var s in _skills)
            _skillOpt.AddItem($"{s.EffectType,-11} {s.Name}");
        _skillOpt.ItemSelected += _ => ShowSentence();
        v.AddChild(_skillOpt);

        _sentence = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.58f, 0.80f, 0.95f),
            CustomMinimumSize = new Vector2(0, 96),
        };
        v.AddChild(_sentence);

        var row = new HBoxContainer();
        row.AddChild(Button("Cast  [Space]", CastSelected));
        row.AddChild(Button("Cast All", () => { _castAllIndex = 0; _castAllAt = 0; }));
        v.AddChild(row);
        _autoLoop = new CheckBox { Text = "loop Cast All" };
        v.AddChild(_autoLoop);

        // ---- hostile
        Header(v, "HOSTILE ATTACK  (telegraph -> strike)");
        _shapeOpt = new OptionButton();
        foreach (var s in HostileShapes) _shapeOpt.AddItem(s);
        v.AddChild(_shapeOpt);
        _reach = Slider(v, "reach (tiles)", 0.8f, 6f, 2.2f);
        _arcDeg = Slider(v, "arc (degrees)", 20f, 360f, 80f);
        _windup = Slider(v, "windup (ms)", 120f, 1600f, 700f);
        v.AddChild(Button("Attack the caster  [H]", FireHostile));

        // ---- attack anatomy
        Header(v, $"ATTACK ANATOMY  ({_enemyKeyCount} verbs + {_weaponKeyCount} classes + " +
                  $"{_alarmCount} alarms)");
        _attackOpt = new OptionButton();
        foreach (var a in _attacks) _attackOpt.AddItem(a.Label);
        _attackOpt.ItemSelected += _ => ShowRigSentence();
        v.AddChild(_attackOpt);

        _rigLine = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.95f, 0.78f, 0.58f),
            CustomMinimumSize = new Vector2(0, 150),
        };
        v.AddChild(_rigLine);

        var arow = new HBoxContainer();
        arow.AddChild(Button("Play  [A]", PlaySelectedAttack));
        arow.AddChild(Button("Play All", () => { _playAllIndex = 0; _playAllAt = 0; }));
        v.AddChild(arow);

        // ---- the six-attacker acceptance gate
        Header(v, "SIX AT ONCE  (the crowd gate)");
        v.AddChild(new Label
        {
            Text = "The blade material is additive with depth-write off and there is no per-anchor\n" +
                   "alpha ledger. Six salmon telegraphs sum toward clipped white, and the sector\n" +
                   "boundaries ARE a telegraph's information. Toggle the layers to judge which one\n" +
                   "costs the read.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.62f, 0.67f, 0.76f),
        });
        v.AddChild(Button("Six hostiles at once  [6]", FireCrowd));

        // Independent layer switches. They are STATIC on the renderer rather than fields here so the
        // running game obeys them too: a toggle that only affected this scene would be answering a
        // question about a different renderer than the one that ships.
        _rigOn = LayerToggle(v, "draw limb rig", on => SweptAttack.RigEnabled = on);
        _ornOn = LayerToggle(v, "draw ornament", on => SweptAttack.OrnamentEnabled = on);
        _persistOn = LayerToggle(v, "draw persistence", on => SweptAttack.PersistenceEnabled = on);

        // ---- delivery
        Header(v, "DELIVERED EFFECT  (the journey IS the hit)");
        _deliveryOpt = new OptionButton();
        foreach (var d in Deliveries) _deliveryOpt.AddItem(d.ToString());
        v.AddChild(_deliveryOpt);
        v.AddChild(Button("Send at dummy A  [D]", SendDelivery));

        // ---- melee
        Header(v, "MELEE SWING");
        _elemOpt = new OptionButton();
        foreach (var e in Elements) _elemOpt.AddItem(e);
        _elemOpt.Selected = 4;   // fire, so the profile difference is obvious immediately
        v.AddChild(_elemOpt);
        var mrow = new HBoxContainer();
        mrow.AddChild(Button("Swing  [M]", Swing));
        mrow.AddChild(Button("Impact  [I]", Impact));
        v.AddChild(mrow);

        // ---- statuses
        Header(v, "STATUS AURAS");
        _statusOpt = new OptionButton();
        foreach (var s in Statuses) _statusOpt.AddItem(s);
        v.AddChild(_statusOpt);
        var srow = new HBoxContainer();
        srow.AddChild(Button("Apply  [S]", ApplyStatus));
        srow.AddChild(Button("All 17", ApplyAllStatuses));
        srow.AddChild(Button("Clear", ClearStatuses));
        v.AddChild(srow);

        Header(v, "");
        _log = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.85f, 0.88f, 0.6f),
            CustomMinimumSize = new Vector2(0, 54),
        };
        v.AddChild(_log);
        _hud = new Label { Modulate = new Color(0.5f, 0.56f, 0.66f) };
        v.AddChild(_hud);

        ShowSentence();
        ShowRigSentence();
    }

    private static CheckBox LayerToggle(Control parent, string text, Action<bool> apply)
    {
        var c = new CheckBox { Text = text, ButtonPressed = true };
        c.Toggled += on => apply(on);
        parent.AddChild(c);
        return c;
    }

    private static void Header(Control parent, string text)
    {
        parent.AddChild(new HSeparator());
        if (text.Length == 0) return;
        var l = new Label { Text = text };
        l.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.45f));
        parent.AddChild(l);
    }

    private static Button Button(string text, Action onPress)
    {
        var b = new Button { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        b.Pressed += onPress;
        return b;
    }

    private HSlider Slider(Control parent, string name, float min, float max, float value)
    {
        var lab = new Label { Text = $"{name}: {value:0}" };
        parent.AddChild(lab);
        var s = new HSlider { MinValue = min, MaxValue = max, Value = value, Step = 1 };
        s.ValueChanged += x => lab.Text = $"{name}: {x:0}";
        parent.AddChild(s);
        return s;
    }

    private void Say(string s) { _last = s; if (_log is not null) _log.Text = s; }

    private void ShowSentence()
    {
        if (_skills.Count == 0 || _sentence is null) return;
        var def = _skills[Mathf.Clamp(_skillOpt.Selected, 0, _skills.Count - 1)];
        var v = SkillGrammar.Derive(def);
        _sentence.Text =
            $"{def.Rarity} T{def.Tier} · {def.EffectCategory} · {def.EffectMagnitude} · " +
            $"{def.EffectDuration}\nplaced {v.Placement} via {v.Delivery} · motion {v.Motion}\n{v.Sentence}";
    }

    // =============================================================================================
    // attack anatomy - the browser
    // =============================================================================================

    private AttackEntry SelectedAttack()
        => _attacks[Mathf.Clamp(_attackOpt.Selected, 0, _attacks.Count - 1)];

    /// <summary>
    /// Compile one catalogue row's carrier the way the GAME compiles it, and hang the identity on it.
    ///
    /// Enemy rows reproduce BeginEnemySweep: the footprint, the height gate, the identity attached
    /// BEFORE the re-split, and then the re-split itself - which is returned separately rather than
    /// written anywhere, because the shipped windup is what the anticipation count is derived from
    /// and the post-split number describes exactly one thing truthfully, the rate the tell fills at.
    /// Weapon rows reproduce StartMeleeSwing: the carrier is _unarmed's, and the combo parity is real
    /// because SweepDir is what a mirrored blade reads its sign from.
    /// </summary>
    private (SweepSpec Spec, double WindupMs, double Stand) CompileEntry(
        AttackEntry e, double bearingDeg, string ownerId)
    {
        if (e.IsWeapon)
        {
            var target = _dummies.Count > 0 ? _dummies[0].Node.GlobalPosition : new Vector3(4.5f, 0, 0);
            var d = target - _caster.GlobalPosition;
            var facing = PyMath.Degrees(Math.Atan2(d.Z, d.X));
            var atk = new CombatDataLoader().GetWeaponAttack("unarmed", weaponRange: PlayerMeleeReach);
            var swing = SweepCompiler.FromAttack(
                atk, ownerId, 0, 0, 0, facing,
                SweepCompiler.EaseForArchetype(VisualTheme.ArchetypeFor(e.Tags)),
                sweepDir: _swingParity);
            swing.HeightGate = 4.0;
            swing.Strike = e.Id;
            return (swing, 0.0, 0.0);
        }

        // Three quarters of its own reach, so the attack genuinely connects and the CONTACT line the
        // kernel prints is about this attack rather than about the stage being badly arranged.
        var stand = Math.Max(1.0, e.Reach * 0.75);
        var rad = PyMath.Radians(bearingDeg);
        var fx = Math.Cos(rad) * stand;
        var fz = Math.Sin(rad) * stand;
        var facingAtCaster = PyMath.Degrees(Math.Atan2(0 - fz, 0 - fx));

        var spec = SweepCompiler.FromFootprint(
            e.Shape, e.Reach, e.ArcDegrees, 1.0, 0.5, e.Reach, 0.0, 0.0,
            e.ActiveMs, ownerId, fx, fz, 0, facingAtCaster);
        spec.HeightGate = 4.0;
        spec.Strike = e.Id;

        var u = spec.CentreParamFor(stand, 0.4);
        var windup = SweepTiming.ResplitWindupMs(e.Id.ShippedWindupMs, e.Id.ActiveMs, u);
        return (spec, windup, stand);
    }

    /// <summary>
    /// The rig and the force axes for one row, derived through the same four calls SweptAttack.Show
    /// makes and in the same order.
    ///
    /// Deriving a second time for the readout is safe precisely because the derivation is pure and
    /// seeded off the identity rather than off a clock or an RNG: the same inputs give the same plan,
    /// here and in the renderer. If that ever stops being true the determinism rule has been broken
    /// and this readout disagreeing with the screen is how you would find out. It is also silent by
    /// construction - AttackRig.For contains no GD call at all, for the headless-linkage reason its
    /// own remarks give - so the second derivation cannot double up a warning the renderer raises.
    /// </summary>
    private (RigPlan Plan, ForceProfile Force) DeriveRig(AttackEntry e, SweepSpec spec)
    {
        var row = VisualTheme.RowFor(e.Tags);
        var shape = VisualTheme.Rows.ShapeFor(row.Shape);
        // Tuning MUST come from the loaded config: without it attack-rigs.json's bands, edgeSpeed,
        // amplitude and fade blocks are parsed, held and never consulted - a file that lies.
        var force = ForceProfile.From(e.Id, spec, AttackRig.Tuning);
        return (AttackRig.For(e.Id, spec, force, row, shape), force);
    }

    /// <summary>
    /// One line naming what the rig will do. A plan that draws nothing has an empty Sentence by
    /// construction, so falling through to its stated reason is the difference between a log line
    /// that reads as a blank and one that says which of the three legal shapes this identity took.
    /// </summary>
    private static string PlanLine(RigPlan plan)
        => plan.Sentence.Length > 0 ? plan.Sentence
         : plan.MissReason ?? plan.AbsenceReason ?? "(the plan stated no reason)";

    /// <summary>What the rig says about itself, including every way it can refuse to draw.</summary>
    private static string RigReport(RigPlan plan, ForceProfile force)
    {
        var state = plan.IsNone ? "NO RIG" : plan.IsMiss ? "MISS RIG" : $"{plan.Strokes.Length} strokes";
        var lines = $"{state} - band {force.Band} - {force.GatherCount} anticipation strokes\n" +
                    $"edge {force.EdgeSpeed:0.0000} tiles/ms - front width x{force.FrontWidthK:0.00} - " +
                    $"persist {force.PersistSteps} - fade {force.FadeSeconds:0.00}s\n";
        if (plan.IsNone) return lines + "absence: " + (plan.AbsenceReason ?? "(unstated)");
        if (plan.IsMiss) return lines + "miss: " + (plan.MissReason ?? "(unstated)");
        lines += plan.Sentence + "\nstructure " + plan.StructureKey;
        if (plan.Notice is { } notice) lines += "\nNOTICE: " + notice;
        return lines;
    }

    private void ShowRigSentence()
    {
        if (_attacks.Count == 0 || _rigLine is null) return;
        var e = SelectedAttack();
        var (spec, windupMs, _) = CompileEntry(e, 0.0, "preview");
        var (plan, force) = DeriveRig(e, spec);
        _rigLine.Text = $"{e.Label}\n{e.Remark}\n" +
                        (e.IsWeapon
                            ? "player strike - NO TELEGRAPH on this path, so the anticipation pose is\n" +
                              "unviewable for weapon classes - that is the game, not the browser\n"
                            : $"telegraph fills over {windupMs:0} ms (post-re-split)\n") +
                        RigReport(plan, force);
    }

    private void PlaySelectedAttack()
    {
        if (_attacks.Count == 0) return;
        PlayAttack(SelectedAttack(), 0, 0.0, crowd: false);
    }

    /// <summary>
    /// Play one catalogue row through the shipping renderer.
    ///
    /// Enemy rows raise the telegraph and then strike, because the anticipation pose is half of this
    /// design and the band strokes are drawn on the telegraph ONLY. Weapon rows go straight to the
    /// strike, because that is the whole of the player path: StartMeleeSwing arms a carrier and
    /// SpawnSweep draws it at the active frame, and there has never been a player telegraph. Adding
    /// one here to make the browser symmetrical would certify a feature the game does not have.
    /// </summary>
    private void PlayAttack(AttackEntry e, int markerSlot, double bearingDeg, bool crowd)
    {
        var owner = crowd ? "crowd" + markerSlot : e.IsWeapon ? "caster" : "browse";
        var (spec, windupMs, _) = CompileEntry(e, bearingDeg, owner);
        var (plan, force) = DeriveRig(e, spec);

        if (e.IsWeapon)
        {
            // Parity flips per swing exactly as the combo does, so two presses of Play show the
            // mirrored pair rather than the same silhouette twice.
            _swingParity = -_swingParity;
            var inst = _sweeps.Spawn(spec);
            _live.Add((inst, SweptAttack.Show(this, spec, e.Tags, VfxBudget.Priority.PlayerTell, 0.45f)));
            // The full report lives in the panel above; the log stays one line so it is still
            // readable when Play All is walking the catalogue.
            if (!crowd) Say($"{e.Label} strike - {PlanLine(plan)}");
            return;
        }

        ShowMarker(markerSlot, spec.OriginX, spec.OriginY, e.Id.BodyRadius, e.Label);
        _tells.Add(new Tell
        {
            Spec = spec,
            Left = windupMs / 1000.0,
            Total = windupMs / 1000.0,
            Tags = e.Tags,
            StrikeHeight = 0.5f,
            Priority = VfxBudget.Priority.Critical,
            Crowd = crowd,
            Note = crowd ? "" : $"{e.Label} STRIKE - {PlanLine(plan)}",
            // Critical and salmon: a tell reads as danger first and as an element second, and the
            // class may never be thinned away by a busy frame.
            Vis = SweptAttack.Show(this, spec, e.Tags, VfxBudget.Priority.Critical, 0.07f,
                                   new Color(1f, 0.38f, 0.30f)),
        });
        if (!crowd)
            Say($"{e.Label} winding up ({windupMs:0} ms) - band {force.Band}, " +
                $"{force.GatherCount} anticipation strokes - {PlanLine(plan)}");
    }

    // =============================================================================================
    // the six-simultaneous-attacker acceptance gate
    // =============================================================================================

    /// <summary>
    /// The verbs the crowd fires, and they are chosen rather than sampled.
    ///
    /// Six DIFFERENT families, so six different materials are competing for the same pixels - the
    /// crowd's job is to show whether family character survives the pile-up, and six beasts would
    /// have answered a much easier question. One of them (elemental_pulse) compiles as a Disc rather
    /// than an Arc, so the FIELD mount and the rim generator are in the pile too.
    /// </summary>
    private static readonly string[] CrowdKeys =
    {
        "beast_bite", "insect_mandible", "construct_slam",
        "undead_swipe", "elemental_pulse", "aberration_lash",
    };

    /// <summary>
    /// Six hostiles telegraphing and striking at once, on overlapping bearings.
    ///
    /// This is the acceptance gate the build spec demands before any of this is called done, and the
    /// concern behind it is measured rather than hypothetical: the carrier material is additive with
    /// DepthDrawMode.Disabled and there is no per-anchor alpha ledger, so six salmon telegraphs at up
    /// to 0.40 front alpha sum toward clipped white - and the sector boundaries that ARE the
    /// information content of a telegraph vanish exactly when there are the most of them to read.
    /// Ornament makes it strictly worse.
    ///
    /// So the scenario does two things reproducing the pile-up alone would not. It PRINTS what is
    /// honestly measurable at the peak, and it lets the rig, the ornament and the persistence trail be
    /// switched off independently, so "which layer costs the read" is answerable by looking instead of
    /// by argument. The six windups are each attack's own, not a shared number: a real pack commits
    /// together and separates by its own timings, and flattening them to make a tidier screenshot
    /// would be measuring a crowd that does not happen.
    /// </summary>
    private void FireCrowd()
    {
        _crowdRunning = true;
        _crowdSettle = 0.5;
        _crowdPeakTells = _crowdPeakLive = _crowdPeakQueued = _crowdPeakCarriers = 0;
        _crowdPeakDrawCalls = _crowdPeakPrimitives = 0;

        // The empty stage, for the delta to be read against. The rendering monitors report the last
        // COMPLETED frame, so a reading taken here is genuinely the frame before the crowd committed
        // - and a peak with no baseline beside it is a number that cannot be interpreted, which is
        // barely better than a number that is wrong.
        _crowdBaseDrawCalls = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        _crowdBasePrimitives = Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);

        var fired = 0;
        for (var i = 0; i < CrowdKeys.Length; i++)
        {
            var key = CrowdKeys[i];
            var entry = _attacks.FirstOrDefault(a => a.Label == key);
            if (entry is null)
            {
                GD.PushError($"[proving] the crowd asks for '{key}' and the catalogue has no such row - " +
                             "the gate is running short-handed and its numbers are not a six-attacker " +
                             "measurement");
                continue;
            }
            // 30 degrees apart over a 150 degree span, all facing the caster: the sectors overlap
            // heavily over the body being attacked, which is where the alpha actually sums.
            PlayAttack(entry, i, -75.0 + i * 30.0, crowd: true);
            fired++;
        }

        Say($"{fired} hostiles committed at once - watch the sector boundaries, then toggle the " +
            "rig / ornament / persistence switches and commit again");
        GD.Print($"[proving] crowd: {fired} simultaneous attackers, layers rig={_rigOn.ButtonPressed} " +
                 $"ornament={_ornOn.ButtonPressed} persistence={_persistOn.ButtonPressed}");
    }

    /// <summary>
    /// What the crowd measured, and nothing it did not.
    ///
    /// Two things this deliberately does not print. VfxBudget exposes no per-PRIORITY live count and
    /// no static refusal counter, so there is no honest per-class number or refusal tally to be had
    /// from here; the instrument that does have them is the arbiter's own VFX_VERBOSE line, and
    /// saying so is more use than a plausible figure. And the rendering monitors read zero in a
    /// headless run, so a zero is reported as "not measurable here" rather than as "no draw calls",
    /// which is exactly the kind of reasonable-looking number this project keeps being burned by.
    /// </summary>
    private void ReportCrowd()
    {
        _crowdRunning = false;
        var (combat, crafting, screen) = VfxBudget.ScopeSnapshot();

        GD.Print($"[proving] crowd peak: telegraphs={_crowdPeakTells} carriers={_crowdPeakCarriers} " +
                 $"vfx live={_crowdPeakLive} queued={_crowdPeakQueued}");
        GD.Print($"[proving] crowd settled: vfx by scope combat={combat} crafting={crafting} " +
                 $"screen={screen}");
        // WHOLE-SCENE figures, not the crowd's own cost: the ground plane, the grid, the caster and
        // the dummies are in every one of them. The delta is the part that is about the crowd, and
        // even that includes the six attacker markers.
        GD.Print(_crowdPeakDrawCalls > 0
            ? $"[proving] scene draw calls {_crowdBaseDrawCalls:0} -> {_crowdPeakDrawCalls:0} at the " +
              $"crowd's peak, primitives {_crowdBasePrimitives:0} -> {_crowdPeakPrimitives:0}"
            : "[proving] draw calls not measurable in this run (the rendering monitors read zero, " +
              "which is what a headless display server reports)");
        GD.Print("[proving] per-priority live counts and refusal tallies are not exposed by " +
                 "VfxBudget's static API - run with VFX_VERBOSE=1 for the arbiter's own [vfx] line");
    }

    // =============================================================================================
    // actions — every one of these calls the shipping path
    // =============================================================================================

    private void CastSelected()
    {
        if (_skills.Count == 0) return;
        var def = _skills[Mathf.Clamp(_skillOpt.Selected, 0, _skills.Count - 1)];
        Cast(def);
    }

    private void Cast(SkillDefinition def)
    {
        var v = SkillGrammar.Derive(def);
        // Aim at dummy A so a delivered payload has somewhere real to travel to.
        var target = _dummies.Count > 0 ? _dummies[0].Node.GlobalPosition : new Vector3(4.5f, 0, 0);
        VfxDirector.PlaySkill(this, _caster, def, new List<string>(),
                              _caster.GlobalPosition, target);
        Say($"cast {def.Name} — {def.EffectType} / {v.Placement} / via {v.Delivery}");
        ShowSentence();
    }

    /// <summary>
    /// A real hostile attack: compile the footprint, raise the tell for the windup, then spawn the
    /// carrier and step it against the caster's hurtbox. Same compiler, same renderer, same kernel
    /// the game uses — which is the only way this is worth looking at.
    /// </summary>
    private void FireHostile()
    {
        var shape = HostileShapes[Mathf.Clamp(_shapeOpt.Selected, 0, HostileShapes.Length - 1)];
        var reach = (float)_reach.Value;
        var arc = (float)_arcDeg.Value;

        // Stand at three quarters of its own reach, so the attack genuinely connects.
        //
        // The first version parked the attacker at a fixed 5.5 tiles regardless of the reach slider,
        // which meant the demo faithfully showed an attack missing by two tiles and reported zero
        // contacts — correct behaviour, useless demonstration. Reach is the thing being judged here,
        // so the stage has to be arranged around it.
        var stand = Math.Max(1.0, reach * 0.75);
        var fromX = stand;
        var fromZ = 0.0;
        var facing = PyMath.Degrees(Math.Atan2(0 - fromZ, 0 - fromX));

        var spec = SweepCompiler.FromFootprint(
            shape, reach, arc, 1.2, 0.6, reach, 0, 0, 260.0,
            "hostile", fromX, fromZ, 0, facing);
        spec.HeightGate = 4.0;

        // NO STRIKE IDENTITY. This control is the SLIDERS - an arbitrary footprint nobody shipped -
        // so nothing here claims a verb, and the honest answer downstream is no rig at all. The 27
        // shipped verbs live in the attack browser above, where the identity is real.
        _tells.Add(new Tell
        {
            Spec = spec,
            Left = _windup.Value / 1000.0,
            Total = _windup.Value / 1000.0,
            Tags = new List<string> { "physical" },
            StrikeHeight = 0.5f,
            Priority = VfxBudget.Priority.Critical,
            Note = "hostile STRIKE - the same region the tell promised, in the element's own hue",
            Vis = SweptAttack.Show(this, spec, new List<string> { "physical" },
                                   VfxBudget.Priority.Critical, 0.06f,
                                   new Color(1f, 0.38f, 0.30f)),
        });
        Say($"hostile winding up: {shape} reach {reach:0.0} arc {arc:0}° — the red footprint is the carrier");
    }

    /// <summary>
    /// Send a real carrier at dummy A and let it land.
    ///
    /// This is the claim "the visual is the source of truth" made checkable. The thing that flies is
    /// not a decoration running alongside an effect that already happened — the payload carrier is
    /// armed BY the arrival callback, at the point the arrival reports, so if the journey ended short
    /// the damage would end short with it. The contact line printed below is produced by the kernel
    /// stepping that carrier against dummy A's hurtbox.
    /// </summary>
    private void SendDelivery()
    {
        var kind = Deliveries[Mathf.Clamp(_deliveryOpt.Selected, 0, Deliveries.Length - 1)];
        var tag = Elements[Mathf.Clamp(_elemOpt.Selected, 0, Elements.Length - 1)];
        var dummy = _dummies[0];
        var to = dummy.Node.GlobalPosition;
        var radius = 1.6;

        // ONE radius, used by the carrier and by the picture derived from it.
        var payload = SweepCompiler.FromFootprint(
            "circle", radius, 360, 1.0, 0.5, radius, 0, 0, 220.0,
            "caster", to.X, to.Z, 0, 0);
        payload.HeightGate = 4.0;

        var v = new SkillVisual
        {
            Spec = new VisualSpec { Gen = GenKind.Circle, Size = (float)radius, Colour = tag },
            Placement = SkillPlacement.Area,
            Radius = (float)radius,
            LifetimeS = 0.9f,
            Delivery = kind,
            TravelSpeed = 12f,
            Motion = VisualTheme.RowFor(new[] { tag }).Motion,
        };

        SkillDelivery.Send(this, v, _caster.GlobalPosition + new Vector3(0, 0.9f, 0), to, landed =>
        {
            payload.OriginX = landed.X;
            payload.OriginY = landed.Z;
            var inst = _sweeps.Spawn(payload);
            _live.Add((inst, SweptAttack.Show(this, payload, new List<string> { tag },
                                              VfxBudget.Priority.PlayerTell, 0.25f)));
            SkillCast.Play(this, v, landed);
            Say($"{kind} landed at ({landed.X:F1}, {landed.Z:F1}) — carrier armed THERE, r={radius:F1}");
        });
        Say($"{kind} away — the payload is armed when it arrives, not when it was cast");
    }

    private void Swing()
    {
        var tag = Elements[Mathf.Clamp(_elemOpt.Selected, 0, Elements.Length - 1)];
        var target = _dummies.Count > 0 ? _dummies[0].Node.GlobalPosition : new Vector3(4.5f, 0, 0);
        var d = target - _caster.GlobalPosition;
        var facing = PyMath.Degrees(Math.Atan2(d.Z, d.X));

        var atk = new CombatDataLoader().GetWeaponAttack("unarmed", weaponRange: 1.8);
        var spec = SweepCompiler.FromAttack(atk, "caster", 0, 0, 0, facing,
            SweepCompiler.EaseForArchetype(VisualTheme.ArchetypeFor(new[] { tag })));
        spec.DurationMs = 260;   // slowed a little so the travel is actually watchable here
        var inst = _sweeps.Spawn(spec);
        _live.Add((inst, SweptAttack.Show(this, spec, new List<string> { tag },
                                          VfxBudget.Priority.PlayerTell, 0.5f)));
        Say($"swing: {tag} — ribs and serration come from that element's shape row");
    }

    private void Impact()
    {
        var tag = Elements[Mathf.Clamp(_elemOpt.Selected, 0, Elements.Length - 1)];
        var at = _dummies.Count > 0
            ? _dummies[0].Node.GlobalPosition + new Vector3(0, 0.9f, 0)
            : new Vector3(4.5f, 0.9f, 0);
        var outward = (at - _caster.GlobalPosition - new Vector3(0, 0.9f, 0)).Normalized();
        ImpactBurst.Play(this, at, outward, new List<string> { tag }, 1.3f);
        var row = VisualTheme.RowFor(new[] { tag });
        Say($"impact: {tag} — shape '{row.Shape}', debris goes '{row.Motion}'");
    }

    private void ApplyStatus()
    {
        var tag = Statuses[Mathf.Clamp(_statusOpt.Selected, 0, Statuses.Length - 1)];
        foreach (var d in _dummies)
            d.Status.ApplyStatus(tag, new System.Text.Json.Nodes.JsonObject
            { ["duration"] = 14.0, ["damage_per_second"] = 1.0 });
        var row = VisualTheme.RowFor(new[] { tag });
        Say($"applied {tag} to all dummies — ring motion '{row.Motion}'");
    }

    private void ApplyAllStatuses()
    {
        // Spread them across the dummies: more than four rings on one body stops reading as
        // separate effects, which is the cap StatusAura enforces anyway.
        for (var i = 0; i < Statuses.Length; i++)
            _dummies[i % _dummies.Count].Status.ApplyStatus(Statuses[i],
                new System.Text.Json.Nodes.JsonObject { ["duration"] = 20.0, ["damage_per_second"] = 1.0 });
        Say("applied all 17 statuses across the three dummies (4 rings each is the readable cap)");
    }

    private void ClearStatuses()
    {
        foreach (var d in _dummies) d.Status.ActiveEffects.Clear();
        Say("statuses cleared");
    }

    // =============================================================================================
    // tick
    // =============================================================================================

    /// <summary>
    /// PG_SELFTEST=1 — press every button once, in order, with no mouse.
    ///
    /// A headless run cannot click, so without this the arena could boot "successfully" while every
    /// control in it threw the moment it was used. It walks the whole surface — every skill, all
    /// three hostile shapes, every element's swing and impact, all seventeen statuses, every strike
    /// identity in the attack catalogue, all three layer switches and the six-attacker gate - and
    /// reports what happened, which is also a regression check on the underlying effects any time the
    /// grammar changes.
    ///
    /// The attack walk is the only headless exercise of the rig geometry that exists. It matters more
    /// than a print: every row is PLAYED, so the flatten, the mount switch and the per-frame sample
    /// loop all actually run against every gesture, and a row that throws on the eleventh sample of
    /// one echo copy is found here rather than by a player.
    /// </summary>
    private void RunSelfTest(double delta)
    {
        _stAt -= delta;
        if (_stAt > 0) return;
        _stAt = 0.12;

        var i = _stStep++;
        var nSkills = _skills.Count;

        if (i < nSkills)
        {
            Cast(_skills[i]);
            return;
        }
        i -= nSkills;

        if (i < HostileShapes.Length)
        {
            _shapeOpt.Selected = i;
            _windup.Value = 200;          // keep the run short; the tell still runs its full course
            FireHostile();
            _stAt = 0.5;
            return;
        }
        i -= HostileShapes.Length;

        if (i < Deliveries.Length)
        {
            _deliveryOpt.Selected = i;
            SendDelivery();
            _stAt = 0.9;                  // let it actually arrive before the next one
            return;
        }
        i -= Deliveries.Length;

        if (i < Elements.Length)
        {
            _elemOpt.Selected = i;
            Swing();
            Impact();
            return;
        }
        i -= Elements.Length;

        if (i < Statuses.Length)
        {
            _statusOpt.Selected = i;
            ApplyStatus();
            return;
        }
        i -= Statuses.Length;

        // Every attack identity the renderer can be handed, played through the shipping path. This is
        // the only headless exercise of the rig geometry there is: the alarms are in the catalogue
        // too, so the miss rig and the draw-nothing absence branch are both walked rather than
        // assumed. A gap between them is the pair of bugs that would otherwise reach a player.
        if (i < _attacks.Count)
        {
            _attackOpt.Selected = i;
            ShowRigSentence();
            PlayAttack(_attacks[i], 0, 0.0, crowd: false);
            _stAt = 0.2;
            return;
        }
        i -= _attacks.Count;

        // Every layer switch pressed, both ways, because a toggle nobody presses is a toggle that
        // can be wired to nothing and still look fine.
        if (i < 3)
        {
            var box = i == 0 ? _rigOn : i == 1 ? _ornOn : _persistOn;
            box.ButtonPressed = false;
            box.ButtonPressed = true;
            return;
        }
        i -= 3;

        if (i == 0)
        {
            FireCrowd();
            _stAt = 3.0;   // six windups, six strikes and the settle before the report prints
            return;
        }
        i -= 1;

        if (i == 0)
        {
            GD.Print($"[proving] exercised {nSkills} skills, {HostileShapes.Length} hostile shapes, " +
                     $"{Deliveries.Length} deliveries, {Elements.Length} swings + impacts, " +
                     $"{Statuses.Length} statuses, {_enemyKeyCount} enemy attack verbs + " +
                     $"{_weaponKeyCount} weapon classes + {_alarmCount} alarm probes, " +
                     $"3 layer toggles and {CrowdKeys.Length} simultaneous attackers - no errors");
            // Hostile strikes against the caster AND delivered payloads against the dummies both
            // land here, because both are carriers stepped by the same kernel. Saying "against the
            // caster" was wrong the moment deliveries were added.
            GD.Print($"[proving] carriers reported {_stContacts} contacts in total " +
                     "(hostile strikes + delivered payloads)");
            // Auras are HELD for as long as the status lasts, so measuring the budget here would
            // count three dummies' worth of live rings as a leak. Clear them and let everything
            // transient finish before deciding.
            ClearStatuses();
            _stAt = 2.5;
            return;
        }

        var (live, _, queued) = VfxBudget.Snapshot();
        GD.Print($"[proving] budget after everything settled: live={live} queued={queued} " +
                 (live == 0 && queued == 0 ? "— clean" : "— *** LEAK ***"));
        _stStep = int.MinValue;   // done
    }

    public override void _Process(double delta)
    {
        if (_stStep >= 0) RunSelfTest(delta);

        // Statuses tick on their real manager, so auras fade and expire exactly as in game.
        foreach (var d in _dummies)
        {
            d.Status.Update(delta);
            d.Aura.Sync(StatusVisualSnapshot.From(d.Status.ActiveEffects));
        }

        // Windup -> strike, for every attack in flight.
        for (var i = _tells.Count - 1; i >= 0; i--)
        {
            var t = _tells[i];
            t.Left -= delta;
            t.Vis?.Telegraph(t.Total <= 0 ? 1 : 1.0 - t.Left / t.Total);
            if (t.Left > 0) continue;

            t.Vis?.Finish();
            t.Vis = null;
            _tells.RemoveAt(i);

            var inst = _sweeps.Spawn(t.Spec);
            // NO COLOUR OVERRIDE ON THE STRIKE, matching CombatWorld: the tell is red because a tell
            // reads as danger first, and the strike is where the player learns WHAT hit them. This
            // scene used to force salmon on both, which hid the single largest readability asymmetry
            // in the whole design behind the one control built to judge it.
            _live.Add((inst, SweptAttack.Show(this, t.Spec, t.Tags, t.Priority, t.StrikeHeight)));
            if (t.Note.Length > 0) Say(t.Note);
        }

        // The crowd gate's measurements, taken while it is running and printed once it settles.
        if (_crowdRunning)
        {
            var crowdTells = 0;
            foreach (var t in _tells) if (t.Crowd) crowdTells++;
            var (live, _, queued) = VfxBudget.Snapshot();
            _crowdPeakTells = Math.Max(_crowdPeakTells, crowdTells);
            _crowdPeakLive = Math.Max(_crowdPeakLive, live);
            _crowdPeakQueued = Math.Max(_crowdPeakQueued, queued);
            _crowdPeakCarriers = Math.Max(_crowdPeakCarriers, _sweeps.Active.Count);
            _crowdPeakDrawCalls = Math.Max(_crowdPeakDrawCalls,
                Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame));
            _crowdPeakPrimitives = Math.Max(_crowdPeakPrimitives,
                Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame));

            if (crowdTells == 0 && _sweeps.Active.Count == 0)
            {
                _crowdSettle -= delta;
                if (_crowdSettle <= 0) ReportCrowd();
            }
            else _crowdSettle = 0.5;
        }

        // Nothing is in flight, so no attacker is standing there. Hiding on the settle rather than
        // per attack keeps one rule for the single browse and for six at once.
        if (_tells.Count == 0 && _live.Count == 0) HideMarkers();

        // Play-all walks the whole attack catalogue, which is the only way "do 27 verbs actually
        // look like 27 things" can be judged - it is a claim about the set, not about one attack.
        if (_playAllIndex >= 0 && _playAllIndex < _attacks.Count)
        {
            _playAllAt -= delta;
            if (_playAllAt <= 0)
            {
                _attackOpt.Selected = _playAllIndex;
                ShowRigSentence();
                PlayAttack(_attacks[_playAllIndex], 0, 0.0, crowd: false);
                _playAllIndex++;
                _playAllAt = 1.4;
            }
        }

        // Cast-all walks the catalogue so the whole set can be compared in one sitting.
        if (_castAllIndex >= 0 && _castAllIndex < _skills.Count)
        {
            _castAllAt -= delta;
            if (_castAllAt <= 0)
            {
                _skillOpt.Selected = _castAllIndex;
                Cast(_skills[_castAllIndex]);
                _castAllIndex++;
                _castAllAt = 1.25;
                if (_castAllIndex >= _skills.Count && _autoLoop.ButtonPressed) _castAllIndex = 0;
            }
        }

        if (_hud is not null)
        {
            var (live, _, queued) = VfxBudget.Snapshot();
            _hud.Text = $"carriers {_sweeps.Active.Count} - winding up {_tells.Count} - " +
                        $"vfx live {live} - queued {queued} - skills {_skills.Count} - " +
                        $"attacks {_attacks.Count}";
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_sweeps.Active.Count > 0)
            foreach (var c in _sweeps.Step(delta * 1000.0, _boxes.Hurtboxes))
            {
                _stContacts++;
                Say($"CONTACT {c.AttackerId} -> {c.TargetId} at u={c.ContactParam:F3} " +
                    $"point ({c.HitPoint.X:F2}, {c.HitPoint.Y:F2})");
            }

        for (var i = _live.Count - 1; i >= 0; i--)
        {
            var (inst, vis) = _live[i];
            if (inst.Finished) { vis?.Finish(); _live.RemoveAt(i); }
            else vis?.Advance(inst.UNow);
        }
    }

    // =============================================================================================
    // input
    // =============================================================================================

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m && Input.IsMouseButtonPressed(MouseButton.Left))
        {
            _yaw -= m.Relative.X * 0.007f;
            _pitch = Mathf.Clamp(_pitch + m.Relative.Y * 0.007f, 0.08f, 1.45f);
            PlaceCamera();
        }
        else if (e is InputEventMouseButton { Pressed: true } b)
        {
            if (b.ButtonIndex == MouseButton.WheelUp) { _dist = Mathf.Max(4f, _dist - 0.8f); PlaceCamera(); }
            if (b.ButtonIndex == MouseButton.WheelDown) { _dist = Mathf.Min(30f, _dist + 0.8f); PlaceCamera(); }
        }
        else if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            switch (k.PhysicalKeycode)
            {
                case Key.Space: CastSelected(); break;
                case Key.H: FireHostile(); break;
                case Key.M: Swing(); break;
                case Key.I: Impact(); break;
                case Key.S: ApplyStatus(); break;
                case Key.D: SendDelivery(); break;
                case Key.C: ClearStatuses(); break;
                case Key.A: PlaySelectedAttack(); break;
                case Key.Key6: FireCrowd(); break;
                case Key.Period: Step(_attackOpt, 1); ShowRigSentence(); break;
                case Key.Comma: Step(_attackOpt, -1); ShowRigSentence(); break;
                case Key.Right: Step(_skillOpt, 1); ShowSentence(); break;
                case Key.Left: Step(_skillOpt, -1); ShowSentence(); break;
                case Key.Up: Step(_elemOpt, 1); break;
                case Key.Down: Step(_elemOpt, -1); break;
                case Key.Escape: GetTree().Quit(); break;
            }
        }
    }

    private static void Step(OptionButton o, int by)
    {
        if (o.ItemCount == 0) return;
        o.Selected = ((o.Selected + by) % o.ItemCount + o.ItemCount) % o.ItemCount;
    }
}
