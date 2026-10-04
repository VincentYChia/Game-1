using Godot;
using Game1.Core;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Progression;
using Game1.Core.Vfx;
using System.Text.Json.Nodes;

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
///
/// The attackers are CREATURE BODIES (creature-bodies spec 7.2): each marker is the CreatureBody of
/// the synthetic proving_&lt;category&gt; definition the catalogue browses (the derived route), or of a
/// shipped species from the SPECIES list, and every marker attack roots its drawn limb on that body's
/// sockets. The "capsule markers" switch restores the bare capsules, which draw every attack from the
/// body radius exactly as before bodies existed. Bodies are presentation only: nothing here reaches
/// the kernel, the hurtboxes or a timer through a body.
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
    /// <summary>The game's enemy definitions, loaded the way the game loads them (base files, then the
    /// Update-N packs), for the SPECIES list and PG_PLANTS. A private instance: the browse mutates a
    /// definition's Attacks for the length of one runtime construction, as BodyLab does.</summary>
    private readonly EnemyDatabase _enemyDb = new();
    /// <summary>The shipped species the SPECIES list plays, WES-generated definitions excluded (they
    /// have no art and no row; the derived route already shows what an unseen species gets).</summary>
    private readonly List<EnemyDefinition> _species = new();
    private readonly Dictionary<string, List<AttackEntry>> _speciesEntries = new(StringComparer.Ordinal);
    /// <summary>One proving_&lt;category&gt; definition per category: the body a catalogue row's marker
    /// wears. The per-verb definitions the catalogue compiles from share its EnemyId, and the body cache
    /// is keyed by EnemyId, so one definition per category is the whole truth about its body.</summary>
    private readonly Dictionary<string, EnemyDefinition> _synth = new(StringComparer.Ordinal);

    // ---- hostile attack sim (the real kernel, not a mock)
    private readonly SweepSystem _sweeps = new();
    private readonly HitboxSystem _boxes = new();
    private readonly List<Carrier> _live = new();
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
    /// <summary>The attackers. Six, because the crowd needs six; the single-attack browser uses the
    /// first, and the socket locks use the first four, one per facing.</summary>
    private readonly List<Marker> _markers = new();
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
                         _deliveryOpt = null!, _attackOpt = null!, _speciesOpt = null!;
    private HSlider _reach = null!, _arcDeg = null!, _windup = null!;
    private Label _sentence = null!, _hud = null!, _log = null!, _rigLine = null!;
    private CheckBox _autoLoop = null!, _rigOn = null!, _ornOn = null!, _persistOn = null!, _capsuleOn = null!;
    private int _castAllIndex = -1;
    private double _castAllAt;
    private int _playAllIndex = -1;
    private double _playAllAt;
    private string _last = "ready";

    // PG_SELFTEST=1 — drive every control once, headless. See RunSelfTest.
    private int _stStep = -1;
    private double _stAt;
    private int _stContacts;
    private int _stWalk;
    private LockPhase? _lockPhase;
    private bool _lockPassed = true;
    // The contact total when the lock phase began: the closing total counts the lock attacks too, so
    // without it the old exercise's own figure could not be compared with a run from before bodies.
    private int _stContactsBeforeLocks = -1;

    // PG_PLANTS=<speciesId> - the scripted plant scenario (spec 9.4). See StepPlants.
    private PlantsRun? _plants;

    // Physics seconds since the scene started: the clock a queued attack's body wait is measured on.
    private double _physTime;

    /// <summary>
    /// The loader every player row resolves its strike through. There is no reach constant here any
    /// more (weapon spec 4.8, 4.9): this browser used to keep its own copy of the player's 1.8, which
    /// is exactly the second copy that lets a weapon be browsed at one reach and swung at another. A
    /// row now asks PlayerStrikes - the one function the game's swing, gate and identity ask - and
    /// carries the answer (<see cref="AttackEntry.Strike"/>). One loader, so every row of a class gets
    /// the very cached definition the game's loader hands out for the same key.
    /// </summary>
    private readonly CombatDataLoader _strikeLoader = new();

    /// <summary>The player body a drawn limb starts at. CombatWorld.PlayerHurtboxRadius: 0.4, the
    /// radius it registers with the hitbox system, NOT the design note's 0.35 - two numbers for one
    /// body is the drift this codebase is named for, and the game already picked one.</summary>
    private const double PlayerBodyRadius = 0.4;

    /// <summary>How tall a dummy's box is drawn: its drawn top, where a target-anchored weapon proc stacks
    /// from (weapon spec D17, 7).</summary>
    private const float DummyHeight = 1.5f;

    /// <summary>The hurtbox every dummy registers with, the stage's three and PG_WEAPON_SHOT's target.</summary>
    private const double DummyHurtboxRadius = 0.5;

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
    /// How long a queued marker attack waits for its body before it plays on the capsule instead.
    /// Bodies build on the worker pool in well under a second each (spec 8), so reaching this means a
    /// build or an attach failed; the capsule is what D43 keeps on screen while a body is not Ready,
    /// and an attack that waited for ever would be a button that silently does nothing.
    /// </summary>
    private const double BodyWaitSec = 30.0;

    /// <summary>The stage is the y = 0 plane, so HMesh and H agree everywhere (5.2: GroundOffset 0).</summary>
    private static readonly Func<double, double, float> FlatGround = static (_, _) => 0f;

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
        /// <summary>The marker attack this tell belongs to; null for the slider hostile, which has no
        /// attacker on the field.</summary>
        public MarkerAttack? Owner;
        /// <summary>This tick's windup progress, counted down before the kernel step and drawn after the
        /// bodies are posed (7.2's order), so the tell and the body read one number.</summary>
        public double W;
    }

    /// <summary>A carrier in flight and its renderer; <see cref="Owner"/> is the marker attack it
    /// strikes for, null for a swing, a delivery or the slider hostile.</summary>
    private sealed class Carrier
    {
        public SweepInstance Inst = null!;
        public SweptAttack? Vis;
        public MarkerAttack? Owner;
    }

    /// <summary>
    /// One attacker on the field.
    ///
    /// The root sits where the attacker stands and is never rotated or scaled: a CreatureBody writes
    /// its own transform RELATIVE to the node it hangs under (5.11), so a scaled or turned root would
    /// put the drawn body somewhere its sockets are not. The capsule keeps its own scaled child, so
    /// "capsule markers" is today's capsule, tag and scale exactly.
    /// </summary>
    private sealed class Marker
    {
        public int Slot;
        public Node3D Root = null!;
        public Node3D Capsule = null!;
        public Label3D CapsuleTag = null!;
        public Label3D BodyTag = null!;
        /// <summary>This slot's bodies, one per definition it has worn, created lazily and never freed:
        /// a body is ~60 us to create (7.3) and its asset is shared, so swapping species re-shows a body
        /// rather than rebuilding one.</summary>
        public readonly Dictionary<string, CreatureBody> Bodies = new(StringComparer.Ordinal);
        public readonly Queue<Request> Queue = new();
        /// <summary>The attack this marker is performing, windup through recovery; null when idle.</summary>
        public MarkerAttack? Attack;
        public int Tick;
        /// <summary>The body <see cref="Present"/> put on screen and the definition it wears, null while the
        /// capsule stands in. A body on screen is posed every physics tick, attacking or not (the wave-2
        /// CreatureBody contract), so one left standing between two queued attacks idles instead of
        /// freezing in its last strike frame.</summary>
        public CreatureBody? Shown;
        public EnemyDefinition? ShownDef;
        /// <summary>The facing of the last attack, held while the marker stands idle.</summary>
        public float Facing;
        /// <summary>A marker performs one attack at a time, as an enemy does: a body can pose only one
        /// blow, and the solver resolves its socket and style once per attack (5.7.1).</summary>
        public bool Idle => Attack is null && Queue.Count == 0;
    }

    /// <summary>A marker attack waiting for its marker to be idle and for every marker's body to be
    /// Ready (7.2).</summary>
    private sealed class Request
    {
        public AttackEntry Entry = null!;
        public double Bearing;
        public bool Crowd;
        public LockCase? Lock;
        /// <summary>When this request, at the head of its queue, first found its body not Ready: the
        /// wait is measured from there, not from the enqueue, so a request that queued behind its
        /// marker's other attacks is not charged for their time.</summary>
        public double WaitFrom = double.NaN;
        /// <summary>It waited <see cref="BodyWaitSec"/> for its body and plays on the capsule (D43).</summary>
        public bool GaveUp;
    }

    /// <summary>
    /// What a marker is doing, derived from the attack's own objects rather than kept as a second
    /// timer: windup while its tell is up, active while its carrier is unfinished, then recovery for
    /// the attack's own recovery window. The body is posed from exactly these.
    /// </summary>
    private sealed class MarkerAttack
    {
        public AttackEntry Entry = null!;
        /// <summary>The body the attack was shown with, latched at its start: null on the capsule. An
        /// attack in flight keeps the socket source it was given (7.1), whatever the switch says now.</summary>
        public CreatureBody? Body;
        public Tell? Tell;
        public Carrier? Strike;
        public float Angle;
        public double WindupMs, ActiveMs, RecoveryMs, RecoveryLeft;
        public bool Recovering;
        public LockRun? Lock;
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

        /// <summary>
        /// The player strike this row shows: set on every weapon row (the ten classes, the three alarm
        /// probes, the arrow), null on enemy rows. A weapon row's class is <c>Strike.Class</c>, never
        /// something parsed back out of its key: an alarm probe's key is "weapon:whip", and
        /// PlayerStrikes.ForClass("whip") throws by design, because a word that is not a profile key
        /// must never quietly become a plausible swing (weapon spec 4.8).
        /// </summary>
        public PlayerStrike? Strike;

        /// <summary>
        /// The arrow row (the bow's projectile), and only that row. It changes what the row compiles (a
        /// Point carrier, not an arc) and what it may hang on it (nothing: an arrow is not a limb, spec
        /// D6).
        ///
        /// WHY A FIELD AND NOT <c>Strike?.Projectile is not null</c> (the spec's wording): the bow's
        /// CLASS row carries PlayerStrikes.ForClass("bow"), and that strike has a projectile too - it is
        /// the same strike the game fires. Deriving the flag from the projectile would turn the class
        /// row into a second arrow and take away the rig the spec says it keeps on its release stub.
        /// "Only the arrow row is true" is the requirement; the arrow row is the one row that says so.
        /// </summary>
        public bool IsArrow;

        // Enemy rows only - the footprint BeginEnemySweep compiles.
        public string Shape = "arc";
        public double ArcDegrees;
        public double Reach;
        public double ActiveMs;
        /// <summary>The definition whose body the marker wears for this row: proving_&lt;category&gt;
        /// for the catalogue, the species itself for the SPECIES list. Null for weapon rows.</summary>
        public EnemyDefinition? Def;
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
        // PG_WEAPON_SHOT is judged (and refused) BEFORE anything is loaded or drawn, BodyLab's BODY_SHOT
        // rule: a refused run must not first spend a minute building a stage it will never photograph.
        if (!ShotPreflight()) return;

        BuildStage();
        LoadSkills();
        LoadBodies();
        BuildAttackCatalogue();
        BuildUi();
        Say($"{_skills.Count} skills, {_enemyKeyCount} enemy verbs, {_weaponKeyCount} weapon classes " +
            $"and {_alarmCount} alarm probes + 1 arrow loaded");

        if (_shotDir.Length > 0)
        {
            // The capture run owns the stage, the kernel and the camera end to end, so neither the
            // self-test nor the plant scenario may run beside it; and it prewarms no marker body,
            // because no marker appears in any shot.
            foreach (var other in new[] { "PG_SELFTEST", "PG_PLANTS" })
                if (!string.IsNullOrEmpty(global::System.Environment.GetEnvironmentVariable(other)))
                    GD.PushWarning($"[weaponshot] {other} is ignored: PG_WEAPON_SHOT owns the scene");
            RunWeaponShots();
            return;
        }

        var plants = global::System.Environment.GetEnvironmentVariable("PG_PLANTS");
        if (!string.IsNullOrEmpty(plants))
        {
            // The plant scenario owns the stage and the body counters (CreatureBody.TakeCounters is one
            // process-wide window), so nothing else may tick a body while it runs: no self-test.
            StartPlants(plants.Trim());
            return;
        }
        // Built only now that the scenario is known not to be PG_PLANTS: a prewarm of the nine
        // proving_<category> bodies would otherwise put eight MISS builds in its log for nothing.
        BodyLibrary.Prewarm(_synth.Values);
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
            _boxes.RegisterHurtbox(d.Id, DummyHurtboxRadius);
            _boxes.UpdateHurtboxPosition(d.Id, x, z, 0);
        }

        // Six attacker markers, hidden until something is browsed. A rig is a limb belonging to a
        // creature and its innermost sample sits at that creature's body radius, so judging one
        // without a body on screen judges a ribbon floating in a field - which is the exact
        // "looks fine in isolation" trap this scene exists to close.
        for (var i = 0; i < 6; i++) _markers.Add(MakeMarker(i));

        _sweeps.Poses = (string id, out double x, out double y, out double f) =>
        { x = 0; y = 0; f = 0; return false; };   // arena sweeps are fixed-frame
    }

    private Marker MakeMarker(int slot)
    {
        var root = new Node3D { Name = "marker" + slot, Visible = false };
        AddChild(root);
        var capsule = new Node3D { Name = "capsule" };
        root.AddChild(capsule);
        // Radius 0.4 at scale 1, so setting Scale to bodyRadius/0.4 puts the capsule's surface
        // exactly where the rig's innermost sample will sit. The body is the measurement.
        capsule.AddChild(new MeshInstance3D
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
        capsule.AddChild(tag);
        // The body's tag hangs off the unscaled root at APEX + 0.35, where 7.3 puts an enemy's label in
        // the body arms: the capsule's tag rides its scale, and a body's height is its own.
        var bodyTag = new Label3D
        {
            Text = "", FontSize = 30, Visible = false,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = new Color(1f, 0.62f, 0.56f),
        };
        root.AddChild(bodyTag);
        return new Marker { Slot = slot, Root = root, Capsule = capsule, CapsuleTag = tag, BodyTag = bodyTag };
    }

    /// <summary>
    /// Put the attacker on the field for one attack. The body is shown only when it is Ready; until
    /// then (and on the capsule switch) the capsule stands in, so an attacker is never invisible
    /// while its attack plays (D43).
    /// </summary>
    private static void Present(Marker m, CreatureBody? body, EnemyDefinition? def, double x, double z,
                                double bodyRadius, string text)
    {
        m.Root.Position = new Vector3((float)x, 0, (float)z);
        var shown = body is { Ready: true } ? body : null;
        m.Shown = shown;
        m.ShownDef = shown is null ? null : def;
        m.Capsule.Scale = Vector3.One * (float)Math.Max(0.25, bodyRadius / 0.4);
        m.Capsule.Visible = shown is null;
        m.CapsuleTag.Text = text;
        foreach (var b in m.Bodies.Values) b.Visible = ReferenceEquals(b, shown);
        m.BodyTag.Visible = shown is not null;
        if (shown is not null)
        {
            m.BodyTag.Text = text;
            m.BodyTag.Position = new Vector3(0, shown.Apex + 0.35f, 0);
        }
        m.Root.Visible = true;
    }

    private Dummy MakeDummy(float x, float z, string name)
    {
        var node = new Node3D { Position = new Vector3(x, 0, z) };
        AddChild(node);
        node.AddChild(DummyBox());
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

    /// <summary>A dummy's drawn body: a box <see cref="DummyHeight"/> tall standing on the floor. One
    /// builder, because PG_WEAPON_SHOT stacks its procs above "the dummy's drawn top" (weapon spec 7), and
    /// a second copy of the box's height there is a number that could quietly stop being the top.</summary>
    private static MeshInstance3D DummyBox() => new()
    {
        Mesh = new BoxMesh { Size = new Vector3(0.8f, DummyHeight, 0.8f) },
        MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.38f, 0.38f) },
        Position = new Vector3(0, DummyHeight / 2f, 0),
    };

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

    /// <summary>
    /// The creature-body library and the enemy definitions it dresses. The config is the game's own
    /// (7.1's <c>BodyConfig.Load(root)</c>, no probe fixtures), because the markers are judged as the
    /// game will draw them; BodyLibrary.Init prints the load warning and notices itself.
    /// </summary>
    private void LoadBodies()
    {
        foreach (var category in AttackProfileGenerator.Categories.OrderBy(c => c, StringComparer.Ordinal))
            _synth[category] = SynthDefinition(category, null);

        var root = ContentPaths.TryGetContentRoot();
        if (root is null)
        {
            // No content: every marker is the MISS body, which is built in C# and needs no config (D19).
            BodyLibrary.Init((null, "[pg] content root not found; every marker is the MISS body",
                              Array.Empty<string>()), VisualTheme.Rows);
            return;
        }
        BodyLibrary.Init(BodyConfig.Load(root), VisualTheme.Rows);
        _enemyDb.LoadFromFiles(root);
        UpdateLoader.LoadEnemyUpdates(root, _enemyDb);
        _species.AddRange(_enemyDb.Enemies.Values
            .Where(d => !d.SourceFile.StartsWith("hostiles-generated", StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d.EnemyId, StringComparer.Ordinal));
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
    /// exactly as StartMeleeSwing does: from the strike PlayerStrikes resolves for the class, so the
    /// carrier AND the identity's timings are the class's own (weapon spec D14). They have to agree
    /// with each other and with the game, in that order: a hammer's anticipation derived from a fist's
    /// 200 ms windup would under-promise, and one derived from a hammer's profile over a fist's carrier
    /// would promise danger the timing does not keep - which is what this browser drew while the swap
    /// was quarantined and every swing in the game rode the unarmed arc.
    ///
    /// Then three alarm probes, because the loudness rules are otherwise the only part of this design
    /// with no way to look at them: a CLAIMED word with no gesture (the miss rig), and bare hands
    /// (absence, which must draw nothing at all and is NOT a miss).
    ///
    /// Then the arrow: the bow's real projectile carrier, which hangs no rig (spec D6).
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
                _attacks.Add(EnemyEntry(rt, def, atk, _synth[category],
                                        $"tier {def.Tier} {category}"));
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
        // AFTER the alarm count is taken (spec 4.8): the arrow is neither a class nor an alarm, so
        // both counts stay what they were and every count line names it separately as "+ 1 arrow".
        BuildArrowRow();
    }

    /// <summary>
    /// One enemy row, field for field what BeginEnemySweep hangs on the carrier, read off a runtime
    /// that actually started the attack. <paramref name="bodyDef"/> is the definition whose body the
    /// marker wears; <paramref name="what"/> opens the remark.
    /// </summary>
    private static AttackEntry EnemyEntry(EnemyRuntime rt, EnemyDefinition def, EnemyAttackDef atk,
                                          EnemyDefinition bodyDef, string what) => new()
    {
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
        Remark = $"{what} - shipped windup {rt.AttackShippedWindupMs:0} ms - " +
                 $"active {rt.AttackActiveMs:0} - recovery {rt.AttackRecoveryMs:0} - " +
                 $"weight {rt.AttackWeight} - dmg x{rt.AttackDamageMult:0.00}",
        Tags = new List<string>(atk.Tags),
        Shape = rt.AttackShape,
        ArcDegrees = rt.AttackArcDegrees,
        // BeginEnemySweep's own reach: the instant check it replaced tested
        // distance <= AttackRadius + 0.6, so that is the radius compiled.
        Reach = rt.AttackRadius + 0.6,
        ActiveMs = rt.AttackActiveMs,
        Def = bodyDef,
    };

    /// <summary>
    /// A shipped species' attacks, generated as the game generates them (7.2:
    /// <c>AttackProfileGenerator.Generate(def)</c>) and each started on its own runtime.
    ///
    /// The runtime is built from the species' OWN definition carrying only that verb - its tier,
    /// attack speed and behaviour are what scale the timings the game plays - so the definition's
    /// Attacks list is swapped for the one construction and restored at once (BodyLab's pattern; the
    /// definition belongs to this scene's private database). Cached per species.
    /// </summary>
    private List<AttackEntry> SpeciesEntries(EnemyDefinition def)
    {
        if (_speciesEntries.TryGetValue(def.EnemyId, out var cached)) return cached;
        var list = new List<AttackEntry>();
        var saved = def.Attacks;
        foreach (var atk in AttackProfileGenerator.Generate(def))
        {
            EnemyRuntime rt;
            try
            {
                def.Attacks = new List<EnemyAttackDef> { atk };
                rt = new EnemyRuntime(def, (0.0, 0.0), (0L, 0L), new PythonRandom(1));
                if (!rt.StartPhasedAttack((1.0, 0.0)))
                {
                    GD.PushError($"[pg] {def.EnemyId}/{atk.AttackId}: a fresh EnemyRuntime refused " +
                                 "StartPhasedAttack, so this attack cannot be played");
                    continue;
                }
            }
            finally
            {
                def.Attacks = saved;
            }
            list.Add(EnemyEntry(rt, def, atk, def, $"{def.EnemyId} tier {def.Tier} {def.Category}"));
        }
        _speciesEntries[def.EnemyId] = list;
        return list;
    }

    /// <summary>
    /// One row per WeaponProfiles class, each carrying the strike the game swings for that class
    /// (weapon spec 4.8, D14): its own arc, reach and timings, from PlayerStrikes.ForClass, so the
    /// identity's band, edge speed and fade describe the swing a player of that class actually makes.
    /// Before the weapon-profile swap every row rode the unarmed carrier, because every swing in the
    /// game did; the rows follow the game, never a re-derivation of it.
    /// </summary>
    private void BuildWeaponCatalogue()
    {
        foreach (var cls in CombatGen.WeaponProfiles.Keys)
        {
            var strike = PlayerStrikes.ForClass(cls, _strikeLoader);
            var atk = strike.Attack;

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

            // The bow's class row is the RELEASE STUB (the projectile-shape attack's 0.5-tile, 30 degree
            // arc), kept so the authored draw gesture stays browsable. In play the bow fires the arrow
            // row's Point carrier instead and nothing draws during the windup, so this gesture is seen
            // nowhere else (spec D25).
            if (strike.Projectile is not null)
                remark += " - the draw gesture; not drawn in play until a player windup visual exists " +
                          "(spec D25)";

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
                    // The class attack's OWN numbers, pre-re-split, exactly as StartMeleeSwing builds the
                    // identity (D14): the band and fade then describe this class's swing, not a fist's.
                    DamageMult: atk.DamageMultiplier,
                    ShippedWindupMs: atk.WindupMs,
                    ActiveMs: atk.ActiveMs,
                    RecoveryMs: atk.RecoveryMs,
                    Claimed: true),
                Label = AttackRig.WeaponKey(cls),
                // The printed footprint is what THIS row compiles. For the bow that is the stub, not the
                // strike's 10.3-tile OuterReach, which belongs to the arrow row; printing the arrow's
                // reach on the stub's row would describe a carrier this row never draws.
                Remark = Inv($"{remark} - this class's own carrier and timings ") +
                         Inv($"({atk.WindupMs:0}/{atk.ActiveMs:0}/{atk.RecoveryMs:0} ms, ") +
                         (strike.Projectile is null
                             ? Inv($"reach {strike.Reach:0.0} -> outer {strike.OuterReach:0.00} tiles, ") +
                               Inv($"{atk.HitboxArcDegrees:0} deg)")
                             : Inv($"release stub {atk.HitboxRadius:0.0} tiles, {atk.HitboxArcDegrees:0} deg; ") +
                               Inv($"the arrow row flies {strike.OuterReach:0.00})")),
                IsWeapon = true,
                Strike = strike,
                // The unarmed default. An equipped weapon's effectTags would supply the element, but
                // 20 of 27 enemy templates are ["physical"] too: a monoculture the rig channel has to
                // survive is exactly what this browser should be showing, not papering over.
                Tags = new List<string> { "physical" },
            });
            PrintPlayerRow(_attacks[^1]);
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
        void Probe(string label, string? subtype, List<string>? tags, string remark)
        {
            // The strike and the key from the SAME two functions StartMeleeSwing calls (weapon spec
            // D30). This used to be a hand copy of the game's key block that called itself a
            // liability, and a browser holding a copy can only ever show what the copy does. The
            // rule - the resolved branch keys on the CLASS, the claimed-but-unmapped branch on the
            // rejected WORD, bare hands on nothing - and its reasons now live once, in
            // PlayerStrikes.RigKey.
            //
            // All three probes resolve to class "unarmed" (two claimed-but-unmapped words and bare
            // hands, D5), so their carrier and timings are the bare-hand swing's, unchanged.
            var strike = PlayerStrikes.ResolveWords(null, subtype, tags, _strikeLoader);
            var key = PlayerStrikes.RigKey(strike, null, subtype);
            var atk = strike.Attack;

            _attacks.Add(new AttackEntry
            {
                Id = new StrikeIdentity(
                    Key: key, Family: "player", IdentitySalt: "probe_" + label,
                    BodyRadius: PlayerBodyRadius, VisualSize: 1.0, Tier: 1,
                    Weight: PlayerStrikeWeight, DamageMult: atk.DamageMultiplier,
                    ShippedWindupMs: atk.WindupMs, ActiveMs: atk.ActiveMs,
                    RecoveryMs: atk.RecoveryMs, Claimed: strike.Claimed),
                Label = label,
                Remark = remark + $" - Resolve says claimed {strike.Claimed}, resolved {strike.Resolved}, " +
                         $"class {strike.Class}, key '{key}'",
                IsWeapon = true,
                Strike = strike,
                Tags = new List<string> { "physical" },
            });
            PrintPlayerRow(_attacks[^1]);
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
    /// The arrow: the carrier the bow ACTUALLY fires in play, as opposed to the bow's class row, which
    /// browses the release stub's draw gesture (spec 4.8, D6, D25).
    ///
    /// Its identity is DISPLAY-ONLY and is never handed to a rig: the row needs one only because
    /// AttackEntry.Id is non-nullable and every row is walked through ShowRigSentence and PlayAttack,
    /// which read it. The key is "" (it claims no gesture), the salt names the row, and the timings
    /// are the bow attack's own so the readout describes the windup the archer really draws. The spec
    /// handed to the renderer carries no Strike at all (CompileEntry), exactly like the game's arrow,
    /// so even the renderer's own derivation finds nothing to hang a limb on.
    /// </summary>
    private void BuildArrowRow()
    {
        var strike = PlayerStrikes.ForClass("bow", _strikeLoader);
        var atk = strike.Attack;
        var proj = strike.Projectile!;
        _attacks.Add(new AttackEntry
        {
            Id = new StrikeIdentity(
                Key: "", Family: "player", IdentitySalt: "arrow",
                BodyRadius: PlayerBodyRadius, VisualSize: 1.0, Tier: 1,
                Weight: PlayerStrikeWeight, DamageMult: atk.DamageMultiplier,
                ShippedWindupMs: atk.WindupMs, ActiveMs: atk.ActiveMs,
                RecoveryMs: atk.RecoveryMs, Claimed: false),
            Label = "arrow",
            Remark = Inv($"the bow's projectile as play fires it: a Point carrier, {proj.MaxRange:0.0} tiles at ") +
                     Inv($"{proj.Speed:0} tiles/s, hit radius {proj.HitboxRadius:0.0}, ") +
                     (proj.Piercing ? "piercing" : "stops at its first target") +
                     Inv($", released after a {atk.WindupMs:0} ms draw - no rig, an arrow is not a limb (spec D6)"),
            IsWeapon = true,
            IsArrow = true,
            Strike = strike,
            Tags = new List<string> { "physical" },
        });
        PrintPlayerRow(_attacks[^1]);
    }

    /// <summary>
    /// One stdout line per player row, at catalogue time. The panel shows the same remark, but a
    /// headless PG_SELFTEST has no panel, and "each class prints its own timings; each alarm prints the
    /// key PlayerStrikes.RigKey gave" (weapon spec 9, W2b) is only checkable if it reaches the log.
    /// </summary>
    private static void PrintPlayerRow(AttackEntry e)
    {
        var s = e.Strike!;
        GD.Print(Inv($"[proving] player row '{e.Label}' class={s.Class} key='{e.Id.Key}' ") +
                 Inv($"W/A/R={e.Id.ShippedWindupMs:0}/{e.Id.ActiveMs:0}/{e.Id.RecoveryMs:0} ms ") +
                 Inv($"reach={s.Reach:0.0} outer={s.OuterReach:0.00} gate={s.GateReach:0.00} ") +
                 (e.IsArrow ? "arrow" : s.Projectile is not null ? "release-stub" : "arc"));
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
                   "zoom - [A] play attack - [,] [.] step it - [6] six at once - [P] play species.",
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
                  $"{_alarmCount} alarms + 1 arrow)");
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

        // Latched per attack when it starts, never mid-blow: an attack in flight keeps the socket
        // source it was shown with (7.1), so flipping this can never re-root a limb already drawn.
        _capsuleOn = new CheckBox { Text = "capsule markers", ButtonPressed = false };
        _capsuleOn.Toggled += on => Say(on
            ? "capsule markers: every marker attack from now on draws from the body radius, as before bodies"
            : "creature bodies: every marker attack from now on roots its limb on the body's sockets");
        v.AddChild(_capsuleOn);

        // ---- species
        Header(v, $"SPECIES  ({_species.Count} shipped, the game's generated attacks)");
        _speciesOpt = new OptionButton();
        var rows = BodyLibrary.Config?.Species;
        foreach (var d in _species)
            _speciesOpt.AddItem(rows is not null && rows.ContainsKey(d.EnemyId) ? $"{d.EnemyId}  [row]" : d.EnemyId);
        v.AddChild(_speciesOpt);
        v.AddChild(Button("Play species  [P]", PlaySpecies));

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
    /// Weapon rows reproduce StartMeleeSwing: the carrier is the row's own class attack (the strike it
    /// carries, weapon spec 4.8), and the combo parity is real because SweepDir is what a mirrored blade
    /// reads its sign from. The arrow row reproduces the bow's release instead: a Point carrier, no
    /// identity, no parity.
    /// </summary>
    private (SweepSpec Spec, double WindupMs, double Stand) CompileEntry(
        AttackEntry e, double bearingDeg, string ownerId)
    {
        // Tested BEFORE IsWeapon, because the arrow is a weapon row too (it is played at the dummy like
        // the class rows) but it is not an arc, and the arc branch below would compile the 0.5-tile
        // release stub and call it an arrow.
        if (e.IsArrow)
        {
            var target = _dummies.Count > 0 ? _dummies[0].Node.GlobalPosition : new Vector3(4.5f, 0, 0);
            var d = target - _caster.GlobalPosition;
            var facing = PyMath.Degrees(Math.Atan2(d.Z, d.X));
            var arrow = SweepCompiler.FromProjectile(e.Strike!.Projectile!, ownerId, 0, 0, 0, facing);
            // Every row in this browser takes the same generous gate: the stage is flat and the gate is
            // not what any row is here to show.
            arrow.HeightGate = 4.0;
            // The player-arrow streak (spec D19): the renderer draws the last trailMs of the flight at
            // the hit width only for a Point carrier that says it is a weapon's.
            arrow.WeaponFx = true;
            // No arrow.Strike, deliberately: LiveCarrierField would grow a 10-tile bow along the flight
            // (fact 17), and the game's arrow carries none either.
            return (arrow, 0.0, 0.0);
        }

        if (e.IsWeapon)
        {
            var target = _dummies.Count > 0 ? _dummies[0].Node.GlobalPosition : new Vector3(4.5f, 0, 0);
            var d = target - _caster.GlobalPosition;
            var facing = PyMath.Degrees(Math.Atan2(d.Z, d.X));
            var atk = e.Strike!.Attack;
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
        // Before ForceProfile.From or AttackRig.For ever see the arrow's 10-tile Point spec: a rig
        // derived there would be a limb ten tiles long (fact 17), and the arrow's display identity is
        // not a claim on any gesture.
        if (e.IsArrow)
            return (RigPlan.NoneBecause("an arrow is not a limb (spec D6)"), ForceProfile.Neutral(AttackRig.Tuning));
        return RigFor(e.Id, spec, e.Tags);
    }

    /// <summary>
    /// The four calls SweptAttack.Show makes, in its order, for an identity drawn with <paramref name="tags"/>.
    /// Shared by the browser's readout and PG_WEAPON_SHOT's ornament count, so the count a capture records
    /// is the one the renderer derives for the same carrier, not a third copy of the derivation.
    /// </summary>
    private static (RigPlan Plan, ForceProfile Force) RigFor(StrikeIdentity id, SweepSpec spec,
                                                             IReadOnlyList<string> tags)
    {
        var row = VisualTheme.RowFor(tags);
        var shape = VisualTheme.Rows.ShapeFor(row.Shape);
        // Tuning MUST come from the loaded config: without it attack-rigs.json's bands, edgeSpeed,
        // amplitude and fade blocks are parsed, held and never consulted - a file that lies.
        var force = ForceProfile.From(id, spec, AttackRig.Tuning);
        return (AttackRig.For(id, spec, force, row, shape), force);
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
    /// Play every attack the game generates for the selected shipped species, one after another on the
    /// first marker, which wears that species' body (7.2).
    /// </summary>
    private void PlaySpecies()
    {
        if (_species.Count == 0) { Say("no shipped species loaded (content root not found?)"); return; }
        var def = _species[Mathf.Clamp(_speciesOpt.Selected, 0, _species.Count - 1)];
        var entries = SpeciesEntries(def);
        foreach (var e in entries) PlayAttack(e, 0, 0.0, crowd: false);
        var recipe = BodyLibrary.Resolve(def);
        Say($"{def.EnemyId}: {entries.Count} attacks queued - body route {recipe.Route}" +
            (recipe.IsMiss ? $" (MISS: {recipe.MissReason})" : ""));
    }

    /// <summary>
    /// Play one catalogue row through the shipping renderer.
    ///
    /// Enemy rows raise the telegraph and then strike, because the anticipation pose is half of this
    /// design and the band strokes are drawn on the telegraph ONLY. Weapon rows go straight to the
    /// strike, because that is the whole of the player path: StartMeleeSwing arms a carrier and
    /// SpawnSweep draws it at the active frame, and there has never been a player telegraph. Adding
    /// one here to make the browser symmetrical would certify a feature the game does not have.
    ///
    /// An enemy row is QUEUED on its marker rather than started here: the marker performs one attack
    /// at a time, as an enemy does, and no marker attack starts until every marker's body is Ready
    /// (7.2). The start happens at the top of the next physics tick (StartQueuedAttacks).
    /// </summary>
    private void PlayAttack(AttackEntry e, int markerSlot, double bearingDeg, bool crowd, LockCase? lockCase = null)
    {
        if (e.IsWeapon)
        {
            var (spec, _, _) = CompileEntry(e, bearingDeg, "caster");
            var (plan, _) = DeriveRig(e, spec);
            // Parity flips per swing exactly as the combo does, so two presses of Play show the
            // mirrored pair rather than the same silhouette twice.
            _swingParity = -_swingParity;
            var inst = _sweeps.Spawn(spec);
            _live.Add(new Carrier
            {
                Inst = inst,
                // An arrow flies at the configured flight height above the release point (the game's
                // SpawnSweep reads the same weapon-fx.json number); a swing at the old chest height.
                // The caster stands on the ground plane at origin height 0, so both are absolute here.
                Vis = SweptAttack.Show(this, spec, e.Tags, VfxBudget.Priority.PlayerTell,
                                       e.IsArrow ? (float)WeaponFxConfig.Current.PlayerArrowDrawHeight : 0.45f),
            });
            // The full report lives in the panel above; the log stays one line so it is still
            // readable when Play All is walking the catalogue.
            if (!crowd) Say($"{e.Label} strike - {PlanLine(plan)}");
            return;
        }

        if (markerSlot < 0 || markerSlot >= _markers.Count || e.Def is null) return;
        _markers[markerSlot].Queue.Enqueue(new Request
        {
            Entry = e, Bearing = bearingDeg, Crowd = crowd, Lock = lockCase,
        });
    }

    /// <summary>
    /// This slot's body for a definition, created on first use (after BodyLibrary.Init, hidden until it
    /// is presented) and attached as soon as its asset is built. SpawnReason.Streamed: a marker that
    /// appears for an attack must not spend its windup materialising (5.10's silent spawn).
    /// </summary>
    private static CreatureBody BodyFor(Marker m, EnemyDefinition def)
    {
        if (m.Bodies.TryGetValue(def.EnemyId, out var body)) return body;
        // 4.2's per-instance phase is keyed on the spawn position; a marker has no spawn position, and
        // its slot is the one thing that tells two markers of one species apart.
        body = BodyLibrary.Create(def, SpawnReason.Streamed, StableSeed.Hash01($"{def.EnemyId}:{m.Slot}:0"));
        body.Name = "body_" + def.EnemyId;
        body.GroundAt = FlatGround;
        body.Visible = false;
        m.Root.AddChild(body);
        body.TryFinishAttach();
        m.Bodies[def.EnemyId] = body;
        return body;
    }

    /// <summary>Whether this request plays on a body: the capsule switch as it stands when the attack
    /// starts, and never once the request gave up waiting for its body.</summary>
    private bool WantsBody(Request r) => !_capsuleOn.ButtonPressed && !r.GaveUp;

    /// <summary>
    /// Start every queued marker attack whose marker is idle - but only once EVERY queued attack's body
    /// is Ready (7.2), so six markers committing together start together instead of in build order,
    /// and no attack is ever drawn from a body that is still building.
    /// </summary>
    private void StartQueuedAttacks()
    {
        // Every head is visited before deciding, so every body a waiting crowd needs is requested (and its
        // wait clock started) on the same tick; stopping at the first unready head would build a crowd of
        // six different bodies one after another and start the later markers' 30 s clocks late.
        var any = false;
        var waiting = false;
        foreach (var m in _markers)
        {
            if (m.Queue.Count == 0) continue;
            any = true;
            var head = m.Queue.Peek();
            if (!WantsBody(head)) continue;
            var body = BodyFor(m, head.Entry.Def!);
            if (body.Ready) continue;
            if (double.IsNaN(head.WaitFrom)) head.WaitFrom = _physTime;
            if (_physTime - head.WaitFrom < BodyWaitSec)
            {
                waiting = true;
                continue;
            }
            head.GaveUp = true;
            GD.PushError($"[pg] body for '{head.Entry.Def!.EnemyId}' on marker {m.Slot} not Ready after " +
                         $"{BodyWaitSec:0} s; the attack plays on the capsule (D43)");
        }
        if (!any || waiting) return;
        foreach (var m in _markers)
            if (m.Attack is null && m.Queue.Count > 0) StartAttack(m, m.Queue.Dequeue());
    }

    private void StartAttack(Marker m, Request r)
    {
        var e = r.Entry;
        var body = WantsBody(r) ? BodyFor(m, e.Def!) : null;
        if (body is { Ready: false }) body = null;
        var owner = r.Crowd ? "crowd" + m.Slot : m.Slot == 0 ? "browse" : "browse" + m.Slot;
        var (spec, windupMs, _) = CompileEntry(e, r.Bearing, owner);
        var (plan, force) = DeriveRig(e, spec);

        Present(m, body, e.Def, spec.OriginX, spec.OriginY, e.Id.BodyRadius, e.Label);
        m.Facing = (float)spec.FacingDeg;
        if (r.Lock is { } counted)
        {
            counted.Tally.Runs++;
            // A lock run on the capsule would check nothing and expect nothing; it is a failure, not a pass.
            if (body is null)
                counted.Tally.Fail($"[pg] socket-lock FAIL {counted.Pair} played on the capsule, not on its body");
        }
        var attack = new MarkerAttack
        {
            Entry = e,
            Body = body,
            Angle = (float)spec.FacingDeg,
            WindupMs = windupMs,
            ActiveMs = e.ActiveMs,
            RecoveryMs = e.Id.RecoveryMs,
            Lock = r.Lock is { } lc ? new LockRun { Case = lc } : null,
        };
        var quiet = r.Crowd || r.Lock is not null;
        var tell = new Tell
        {
            Spec = spec,
            Left = windupMs / 1000.0,
            Total = windupMs / 1000.0,
            Tags = e.Tags,
            StrikeHeight = 0.5f,
            Priority = VfxBudget.Priority.Critical,
            Crowd = r.Crowd,
            Note = quiet ? "" : $"{e.Label} STRIKE - {PlanLine(plan)}",
            Owner = attack,
            // Critical and salmon: a tell reads as danger first and as an element second, and the
            // class may never be thinned away by a busy frame. The body is passed as the socket
            // source (7.2); null on the capsule, which keeps today's mapping to the bit.
            Vis = SweptAttack.Show(this, spec, e.Tags, VfxBudget.Priority.Critical, 0.07f,
                                   new Color(1f, 0.38f, 0.30f), body),
        };
        attack.Tell = tell;
        m.Attack = attack;
        _tells.Add(tell);
        if (!quiet)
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
            _live.Add(new Carrier
            {
                Inst = inst,
                Vis = SweptAttack.Show(this, payload, new List<string> { tag },
                                       VfxBudget.Priority.PlayerTell, 0.25f),
            });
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

        var atk = new CombatDataLoader().GetWeaponAttack(
            "unarmed", weaponRange: CombatGen.WeaponReach(WeaponClass.Unarmed));
        var spec = SweepCompiler.FromAttack(atk, "caster", 0, 0, 0, facing,
            SweepCompiler.EaseForArchetype(VisualTheme.ArchetypeFor(new[] { tag })));
        spec.DurationMs = 260;   // slowed a little so the travel is actually watchable here
        var inst = _sweeps.Spawn(spec);
        _live.Add(new Carrier
        {
            Inst = inst,
            Vis = SweptAttack.Show(this, spec, new List<string> { tag }, VfxBudget.Priority.PlayerTell, 0.5f),
        });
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
    /// grammar changes. Then the socket locks of spec 9.4 (LockPhase).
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
        //
        // Enemy rows go round the six markers, each at its own crowd bearing: a marker performs one
        // attack at a time (the body poses one blow), so the walk waits for the row's marker to be
        // idle instead of piling every row onto one body.
        if (i < _attacks.Count)
        {
            var row = _attacks[i];
            var slot = _stWalk % _markers.Count;
            if (!row.IsWeapon && !_markers[slot].Idle)
            {
                _stStep--;
                _stAt = 0.05;
                return;
            }
            _attackOpt.Selected = i;
            ShowRigSentence();
            if (row.IsWeapon) PlayAttack(row, 0, 0.0, crowd: false);
            else PlayAttack(row, slot, -75.0 + slot * 30.0, crowd: false);
            if (!row.IsWeapon) _stWalk++;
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
            // Six markers committing TOGETHER is the gate; one still finishing a walk row would join
            // late and the peak would measure five.
            if (!AllMarkersIdle())
            {
                _stStep--;
                _stAt = 0.05;
                return;
            }
            FireCrowd();
            _stAt = 3.0;   // six windups, six strikes and the settle before the report prints
            return;
        }
        i -= 1;

        if (i == 0)
        {
            // The crowd gate reports once the field has been quiet for half a second; a lock attack started
            // before that would be measured as part of the crowd's peak and would keep resetting its settle.
            if (_crowdRunning)
            {
                _stStep--;
                _stAt = 0.05;
                return;
            }
            if (_lockPhase is null)
            {
                _stContactsBeforeLocks = _stContacts;
                _lockPhase = new LockPhase(BuildLockSubjects());
            }
            if (!StepLockPhase(_lockPhase))
            {
                _stStep--;
                _stAt = 0.05;
                return;
            }
            _lockPassed = ReportLocks(_lockPhase);
            return;
        }
        i -= 1;

        if (i == 0)
        {
            GD.Print($"[proving] exercised {nSkills} skills, {HostileShapes.Length} hostile shapes, " +
                     $"{Deliveries.Length} deliveries, {Elements.Length} swings + impacts, " +
                     $"{Statuses.Length} statuses, {_enemyKeyCount} enemy attack verbs + " +
                     $"{_weaponKeyCount} weapon classes + {_alarmCount} alarm probes + 1 arrow, " +
                     $"3 layer toggles and {CrowdKeys.Length} simultaneous attackers - no errors");
            // Hostile strikes against the caster AND delivered payloads against the dummies both
            // land here, because both are carriers stepped by the same kernel. Saying "against the
            // caster" was wrong the moment deliveries were added.
            GD.Print($"[proving] carriers reported {_stContacts} contacts in total " +
                     "(hostile strikes + delivered payloads)" +
                     (_stContactsBeforeLocks >= 0
                         ? $", {_stContactsBeforeLocks} of them before the socket-lock phase" : ""));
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

        // SELFTEST_QUIT=1: this line is the last verdict, and nothing is still running that could
        // print an error afterwards (the budget has just been measured), so leave now rather than
        // idle until an outer timeout reports a passing run as killed. The exit code carries the
        // BUDGET and SOCKET-LOCK verdicts (a leak or a failed lock exits 1); an error pushed earlier
        // in the run is in the log, so a script still reads the log for those.
        if (global::System.Environment.GetEnvironmentVariable("SELFTEST_QUIT") == "1")
            GetTree().Quit(live == 0 && queued == 0 && _lockPassed ? 0 : 1);
    }

    private bool AllMarkersIdle()
    {
        foreach (var m in _markers) if (!m.Idle) return false;
        return true;
    }

    public override void _Process(double delta)
    {
        // A capture run steps everything it draws itself, on a fixed clock (RunWeaponShots).
        if (_plants is not null || _shotDir.Length > 0) return;
        if (_stStep >= 0) RunSelfTest(delta);

        // Statuses tick on their real manager, so auras fade and expire exactly as in game.
        foreach (var d in _dummies)
        {
            d.Status.Update(delta);
            d.Aura.Sync(StatusVisualSnapshot.From(d.Status.ActiveEffects));
        }

        // The crowd gate's measurements, taken while it is running and printed once it settles.
        if (_crowdRunning)
        {
            // A crowd member still queued behind its marker's body is part of the crowd too: counting
            // only raised tells would let the gate "settle" before a late member ever committed.
            var crowdTells = 0;
            foreach (var t in _tells) if (t.Crowd) crowdTells++;
            foreach (var m in _markers)
                foreach (var r in m.Queue) if (r.Crowd) crowdTells++;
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

        // Play-all walks the whole attack catalogue, which is the only way "do 27 verbs actually
        // look like 27 things" can be judged - it is a claim about the set, not about one attack.
        // The countdown runs only while the first marker is idle: it performs one attack at a time,
        // and a walk that outran it would queue the whole catalogue behind one body.
        if (_playAllIndex >= 0 && _playAllIndex < _attacks.Count && _markers[0].Idle)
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
            var bodies = 0;
            var ready = 0;
            foreach (var m in _markers)
                foreach (var b in m.Bodies.Values) { bodies++; if (b.Ready) ready++; }
            _hud.Text = $"carriers {_sweeps.Active.Count} - winding up {_tells.Count} - " +
                        $"vfx live {live} - queued {queued} - skills {_skills.Count} - " +
                        $"attacks {_attacks.Count} - bodies {ready}/{bodies} ready";
        }
    }

    /// <summary>
    /// The attack tick, in spec 7.2's order: queued starts, the tells count down (a spent tell arms its
    /// strike), the kernel steps every carrier, the markers' bodies are posed from what that left, and
    /// only then do the renderers draw - so every Telegraph and Advance reads a socket posed THIS tick
    /// (6.7), which the tick lock checks at the end.
    /// </summary>
    public override void _PhysicsProcess(double delta)
    {
        // The capture run's kernel is ProvingGround's own _sweeps, stepped ONLY by its fixed ticks: a
        // physics tick here would age a frozen shot by however long the frame happened to take.
        if (_shotDir.Length > 0) return;
        if (_plants is not null)
        {
            StepPlants(delta);
            return;
        }
        _physTime += delta;
        foreach (var m in _markers)
            foreach (var b in m.Bodies.Values)
                if (!b.Ready) b.TryFinishAttach();
        StartQueuedAttacks();

        // Windup -> strike, for every attack in flight.
        for (var i = _tells.Count - 1; i >= 0; i--)
        {
            var t = _tells[i];
            t.Left -= delta;
            t.W = t.Total <= 0 ? 1 : 1.0 - t.Left / t.Total;
            if (t.Left > 0) continue;

            t.Vis?.Finish();
            t.Vis = null;
            _tells.RemoveAt(i);

            var inst = _sweeps.Spawn(t.Spec);
            // NO COLOUR OVERRIDE ON THE STRIKE, matching CombatWorld: the tell is red because a tell
            // reads as danger first, and the strike is where the player learns WHAT hit them. This
            // scene used to force salmon on both, which hid the single largest readability asymmetry
            // in the whole design behind the one control built to judge it. The strike roots on the
            // same body its tell did (7.2: every marker attack's Show passes the marker).
            var strike = new Carrier
            {
                Inst = inst,
                Vis = SweptAttack.Show(this, t.Spec, t.Tags, t.Priority, t.StrikeHeight, null, t.Owner?.Body),
                Owner = t.Owner,
            };
            _live.Add(strike);
            if (t.Owner is { } owner)
            {
                owner.Tell = null;
                owner.Strike = strike;
            }
            if (t.Note.Length > 0) Say(t.Note);
        }

        if (_sweeps.Active.Count > 0)
            foreach (var c in _sweeps.Step(delta * 1000.0, _boxes.Hurtboxes))
            {
                _stContacts++;
                Say($"CONTACT {c.AttackerId} -> {c.TargetId} at u={c.ContactParam:F3} " +
                    $"point ({c.HitPoint.X:F2}, {c.HitPoint.Y:F2})");
            }

        PoseMarkers((float)delta);

        foreach (var t in _tells) t.Vis?.Telegraph(t.W);
        for (var i = _live.Count - 1; i >= 0; i--)
        {
            var c = _live[i];
            if (c.Inst.Finished) { c.Vis?.Finish(); _live.RemoveAt(i); }
            else c.Vis?.Advance(c.Inst.UNow);
        }

        CheckLocks();
    }

    /// <summary>
    /// Pose every marker that is attacking, from the attack's own objects: windup from its tell, active
    /// from its carrier's own UNow (already eased, fact 20), recovery over the attack's recovery window.
    /// The tick that ends the recovery is posed Idle, so the solver closes the attack (5.7.1 resolves
    /// the next attack's socket afresh) before the marker is hidden.
    /// </summary>
    private void PoseMarkers(float dt)
    {
        foreach (var m in _markers)
        {
            var a = m.Attack;
            if (a is null)
            {
                // Idle on screen (queued behind another marker's body, or the tick after its recovery): the
                // body is still posed this tick, Idle, facing where it last struck.
                if (m.Root.Visible && m.Shown is { Ready: true } idle && m.ShownDef is { } idleDef)
                {
                    var still = BaseInput(m, idle, idleDef, dt, m.Facing, BodyAttackPhase.Idle);
                    idle.Tick(in still);
                }
                continue;
            }

            var phase = BodyAttackPhase.Idle;
            if (a.Tell is not null) phase = BodyAttackPhase.Windup;
            else if (a.Strike is { Inst.Finished: false }) phase = BodyAttackPhase.Active;
            else
            {
                if (!a.Recovering)
                {
                    a.Recovering = true;
                    a.RecoveryLeft = a.RecoveryMs / 1000.0;
                }
                else a.RecoveryLeft -= dt;
                if (a.RecoveryLeft > 0) phase = BodyAttackPhase.Recovery;
            }

            if (a.Body is { Ready: true } body)
            {
                var input = BaseInput(m, body, a.Entry.Def!, dt, a.Angle, phase);
                input.WindupMs = (float)a.WindupMs;
                input.ActiveMs = (float)a.ActiveMs;
                input.RecoveryMs = (float)a.RecoveryMs;
                switch (phase)
                {
                    case BodyAttackPhase.Windup:
                        var tell = a.Tell!;
                        input.Windup01 = (float)Math.Clamp(tell.W, 0.0, 1.0);
                        input.PhaseTimerMs = (float)Math.Max(0.0, tell.Left * 1000.0);
                        input.Plan = tell.Vis?.Plan;
                        input.Force = tell.Vis?.Force;
                        input.Spec = tell.Spec;
                        break;
                    case BodyAttackPhase.Active:
                    case BodyAttackPhase.Recovery:
                        var s = a.Strike!;
                        input.Windup01 = 1f;
                        input.StrikeU = (float)s.Inst.UNow;
                        input.PhaseTimerMs = phase == BodyAttackPhase.Active
                            ? (float)(a.ActiveMs * (1.0 - s.Inst.LinearProgress))
                            : (float)Math.Max(0.0, a.RecoveryLeft * 1000.0);
                        input.Plan = s.Vis?.Plan;
                        input.Force = s.Vis?.Force;
                        input.Spec = s.Inst.Spec;
                        break;
                }
                body.Tick(in input);
                if (phase == BodyAttackPhase.Active && a.Lock is { Registered: false } run) RegisterLock(run, body, a);
            }

            if (phase != BodyAttackPhase.Idle) continue;
            m.Attack = null;
            if (m.Queue.Count > 0) continue;
            m.Root.Visible = false;
            m.Shown = null;
            m.ShownDef = null;
            foreach (var b in m.Bodies.Values) b.Visible = false;
        }
    }

    /// <summary>
    /// The PoseInput every marker tick shares (5.2): a living attacker standing on the flat stage (GroundOffset
    /// 0), no status, no knockback, full health, <c>SpeedNominal = Definition.Speed * 2</c>; the Attack state
    /// through windup, active and recovery and Idle otherwise. The caller fills the phase timers and the rig.
    /// </summary>
    private PoseInput BaseInput(Marker m, CreatureBody body, EnemyDefinition def, float dt, float facing,
                                BodyAttackPhase phase)
    {
        var root = m.Root.Position;
        return new PoseInput
        {
            Dt = dt,
            Tick = ++m.Tick,
            RootWorld = root,
            GroundOffset = body.GroundOffsetAt(root),
            CameraDistance = (_cam.GlobalPosition - root).Length(),
            FacingDeg = facing,
            AttackAngleDeg = facing,
            Ai = phase == BodyAttackPhase.Idle ? BodyAiState.Idle : BodyAiState.Attack,
            Phase = phase,
            StrikeU = float.NaN,
            Alive = true,
            SpeedNominal = (float)(def.Speed * 2.0),
            HpFrac = 1f,
        };
    }

    // =============================================================================================
    // PG_SELFTEST socket locks (spec 9.4, D41)
    // =============================================================================================

    /// <summary>The four facings the locks play at. A marker at bearing b faces the caster, so it faces
    /// b + 180: these bearings put the bodies at facings 0, 90, 180 and 270.</summary>
    private static readonly double[] LockBearings = { 180.0, 270.0, 0.0, 90.0 };

    /// <summary>The strike progress the locks are read at (9.4).</summary>
    private static readonly double[] LockUs = { 0.25, 0.5, 0.75 };

    private const double TickTol = 1e-6, AnchorTol = 1e-4, AimTolDeg = 3.0, DriveTol = 1e-6;

    /// <summary>One subject of the locks: a definition that has a loaded row, and its attacks.</summary>
    private sealed record LockSubject(string Name, EnemyDefinition Def, List<AttackEntry> Entries);

    /// <summary>The label a lock run reports under and the tally it feeds.</summary>
    private sealed record LockCase(string Pair, LockTally Tally);

    /// <summary>
    /// What one attack on one body is expected to prove, decided when its strike starts (the body has
    /// resolved its socket and style by then, 5.7.1), and how far through the three u values it got.
    /// </summary>
    private sealed class LockRun
    {
        public LockCase Case = null!;
        public bool Registered;
        public int Next;
        public BodySocket? Choice;
        public bool Tick, Anchor, Aim, Drive;
        public BodySocket Socket;
        public StrikeStyle Style;
    }

    private sealed class LockTally
    {
        public double Tick, Anchor, Aim, Drive;   // the largest error each lock measured
        public int Checked, Expected, Clamped, Skipped, Failed;
        /// <summary>Lock attacks started, and those that reached an active tick on their body and were
        /// registered. A run that never registered expected nothing, so it is counted here instead of
        /// vanishing from checked/expected.</summary>
        public int Runs, Registered;
        public readonly List<string> Failures = new();

        public void Fail(string line)
        {
            Failed++;
            if (Failures.Count < 40) Failures.Add(line);
        }
    }

    private sealed class LockPhase(List<LockSubject> subjects)
    {
        public readonly List<LockSubject> Subjects = subjects;
        public readonly LockTally Tally = new();
        public int Subject, Attack;
        public bool Checked;
        public double Waited;
    }

    /// <summary>
    /// The wave-3 scope of 9.4: every shipped species with a loaded row, playing the attacks the game
    /// generates for it, and every proving_&lt;category&gt; marker whose category has a row, playing its
    /// catalogue rows. As the library grows (wave 5) this list grows with it, with no edit here.
    /// </summary>
    private List<LockSubject> BuildLockSubjects()
    {
        var list = new List<LockSubject>();
        var cfg = BodyLibrary.Config;
        if (cfg is null) return list;
        foreach (var d in _species)
            if (cfg.Species.ContainsKey(d.EnemyId)) list.Add(new LockSubject(d.EnemyId, d, SpeciesEntries(d)));
        foreach (var (category, def) in _synth)
            if (cfg.Categories.ContainsKey(category))
                list.Add(new LockSubject(def.EnemyId, def,
                    _attacks.Where(a => !a.IsWeapon && ReferenceEquals(a.Def, def)).ToList()));
        return list;
    }

    /// <summary>
    /// Walk the subjects: for each (subject, attack) pair play the attack on four markers at the four
    /// facings together, then wait until all four are idle. True once every pair has played.
    /// </summary>
    private bool StepLockPhase(LockPhase p)
    {
        if (!AllMarkersIdle()) return false;
        while (p.Subject < p.Subjects.Count)
        {
            var subject = p.Subjects[p.Subject];
            if (!p.Checked)
            {
                var bodies = LockBearings.Select((_, k) => BodyFor(_markers[k], subject.Def)).ToList();
                if (bodies.Any(b => !b.Ready))
                {
                    p.Waited += 0.05;
                    if (p.Waited < BodyWaitSec) return false;
                    p.Tally.Fail($"[pg] socket-lock FAIL {subject.Name} body not Ready after {BodyWaitSec:0} s");
                    NextSubject(p);
                    continue;
                }
                p.Waited = 0;
                p.Checked = true;
                // 9.4: MISS bodies are skipped and counted. A MISS is loud on its own (D19); the locks
                // judge the bodies that were meant to exist.
                if (bodies[0].Recipe.IsMiss)
                {
                    p.Tally.Skipped++;
                    GD.Print($"[pg] socket-lock skipped {subject.Name}: MISS ({bodies[0].Recipe.MissReason})");
                    NextSubject(p);
                    continue;
                }
            }
            if (p.Attack >= subject.Entries.Count)
            {
                NextSubject(p);
                continue;
            }
            var entry = subject.Entries[p.Attack++];
            for (var k = 0; k < LockBearings.Length; k++)
            {
                var facing = Mathf.PosMod(LockBearings[k] + 180.0, 360.0);
                PlayAttack(entry, k, LockBearings[k], crowd: false,
                           new LockCase($"{subject.Name}/{entry.Label}@{facing:0}", p.Tally));
            }
            return false;
        }
        return true;
    }

    private static void NextSubject(LockPhase p)
    {
        p.Subject++;
        p.Attack = 0;
        p.Checked = false;
        p.Waited = 0;
    }

    /// <summary>
    /// Decide, at the attack's first active tick, which locks apply to it (9.4), and add their cases to
    /// the expected count up front: a case that never gets checked then shows up as checked + clamped
    /// below expected instead of vanishing.
    /// <list type="bullet">
    /// <item>tick: the rig row has a socket choice - the renderer's own pick, BodySockets.Pick over the
    /// plan's preferences and the body's publication, made here independently of the renderer;</item>
    /// <item>anchor: the row is ROOTED (6.4);</item>
    /// <item>aim: the body's RESOLVED style is Aim, AimBoth or WhipOver;</item>
    /// <item>drive: the primary stroke has a drive.</item>
    /// </list>
    /// </summary>
    private static void RegisterLock(LockRun run, CreatureBody body, MarkerAttack a)
    {
        run.Registered = true;
        var tally = run.Case.Tally;
        tally.Registered++;
        var plan = a.Strike?.Vis?.Plan;
        if (plan is null)
        {
            tally.Fail($"[pg] socket-lock FAIL {run.Case.Pair} the strike has no renderer to check against");
            return;
        }
        run.Choice = plan is { IsNone: false, IsMiss: false, SocketPrefs.Length: > 0 }
            ? BodySockets.Pick(plan.SocketPrefs, body.Publishes)
            : null;
        run.Tick = run.Choice is not null;
        // The classifier ATTACKFX_DUMP and BODY_DUMP print (6.4), so the rows this lock anchors are exactly
        // the rows the dumps call ROOTED.
        run.Anchor = CombatWorld.RootClass(plan) == "ROOTED";
        var primary = PrimaryIndex(plan);
        run.Drive = primary >= 0 && plan.Strokes[primary].Drive.Active;
        if (body.Solver?.Attack is { } resolved)
        {
            run.Socket = resolved.Socket;
            run.Style = resolved.Style;
            run.Aim = resolved.Style is StrikeStyle.Aim or StrikeStyle.AimBoth or StrikeStyle.WhipOver;
        }
        else tally.Fail($"[pg] socket-lock FAIL {run.Case.Pair} the body resolved no attack on an active tick");
        var locks = (run.Tick ? 1 : 0) + (run.Anchor ? 1 : 0) + (run.Aim ? 1 : 0) + (run.Drive ? 1 : 0);
        tally.Expected += locks * LockUs.Length;
    }

    /// <summary>
    /// The end of the physics frame: every marker attack under a lock that has reached its next u is
    /// checked now, after BodyPass-equivalent posing and after its renderer drew, comparing what the
    /// renderer recorded while drawing with what the body independently answers (D41).
    /// </summary>
    private void CheckLocks()
    {
        foreach (var m in _markers)
        {
            var a = m.Attack;
            if (a?.Lock is not { Registered: true } run || a.Body is not { Ready: true } body) continue;
            if (a.Strike is not { Inst.Finished: false } strike || strike.Vis is not { } vis) continue;
            var u = strike.Inst.UNow;
            while (run.Next < LockUs.Length && u >= LockUs[run.Next])
            {
                CheckOnce(m, body, run, vis, LockUs[run.Next]);
                run.Next++;
            }
        }
    }

    private void CheckOnce(Marker m, CreatureBody body, LockRun run, SweptAttack vis, double atU)
    {
        var t = run.Case.Tally;
        var where = $"{run.Case.Pair} u={atU:0.00}";
        var frame = Engine.GetPhysicsFrames();

        if (run.Tick)
        {
            // Same physics frame, same point: a draw that ran before the body was posed misses by a
            // tick of movement and by one frame number, and fails here.
            double err;
            if (vis.LastSocketChoice != run.Choice) err = double.PositiveInfinity;
            else if (vis.LastSocketTick != frame) err = double.PositiveInfinity;
            else err = vis.LastSocket is { } drawn && body.SocketWorld(run.Choice!.Value) is { } own
                ? (drawn - own).Length() : double.PositiveInfinity;
            t.Checked++;
            t.Tick = Math.Max(t.Tick, err);
            if (!(err <= TickTol))
                t.Fail($"[pg] socket-lock FAIL {where} tick: renderer {SocketName(vis.LastSocketChoice)} " +
                       $"at frame {vis.LastSocketTick} vs body {SocketName(run.Choice)} at frame {frame}, error {err:G3}");
        }

        if (run.Anchor)
        {
            // A ROOTED row's primary starts exactly on the socket (6.4).
            var own = run.Choice is { } c ? body.SocketWorld(c) : null;
            var err = vis.LastPrimaryAnchor is { } anchor && own is { } s ? (anchor - s).Length() : double.PositiveInfinity;
            t.Checked++;
            t.Anchor = Math.Max(t.Anchor, err);
            if (!(err <= AnchorTol))
                t.Fail($"[pg] socket-lock FAIL {where} anchor: drawn root {err:G3} tiles off {SocketName(run.Choice)}");
        }

        if (run.Aim)
        {
            var (err, clamped, why) = AimError(m, body, run, vis.LastPrimaryFront);
            if (clamped) t.Clamped++;
            else
            {
                t.Checked++;
                t.Aim = Math.Max(t.Aim, err);
                if (!(err <= AimTolDeg))
                    t.Fail($"[pg] socket-lock FAIL {where} aim: {run.Style} on {BodySockets.Name(run.Socket)} " +
                           $"is {err:0.00} deg off the drawn front{why}");
            }
        }

        if (run.Drive)
        {
            // The body's own drive: the plan's drive at the u the body was POSED with, against the value
            // the renderer applied while drawing. A body posed on a stale u disagrees here.
            var plan = vis.Plan;
            var primary = PrimaryIndex(plan);
            var own = primary >= 0 && body.Solver is { } solver
                ? plan.DriveAt(plan.Strokes[primary], solver.CurrentU) : double.NaN;
            var drawn = vis.LastPrimaryDrive;
            var err = double.IsFinite(own) && double.IsFinite(drawn) ? Math.Abs(own - drawn) : double.PositiveInfinity;
            t.Checked++;
            t.Drive = Math.Max(t.Drive, err);
            if (!(err <= DriveTol))
                t.Fail($"[pg] socket-lock FAIL {where} drive: body {own:G6} vs drawn {drawn:G6}");
        }
    }

    /// <summary>
    /// The aim lock (9.4): the horizontal angle between the body effector's direction from its chain
    /// root and the direction from that root to the front point the renderer DREW. Clamped - and not
    /// checked - wherever a joint limit clamps or the drawn front lies within 0.25 x L of the chain root
    /// (5.7.2: a front at the chain's own root has no direction).
    /// <list type="bullet">
    /// <item>Aim, MAW: the MAW socket from the MAW chain's first joint.</item>
    /// <item>Aim, HAND or LIMB: the chain's IK end (its third joint; its last joint or tip on a shorter
    /// chain) from the chain's first joint.</item>
    /// <item>AimBoth: the two hands SUMMED from their roots against the bisector of the two root-to-front
    /// directions. Each hand carries a declared lateral gap along body Z (5.7.3), equal and opposite on
    /// the two mirrored arms, so the sum cancels it and leaves only the two aims; a single hand would
    /// read the gap as aim error.</item>
    /// <item>WhipOver: the tail lies in the vertical plane through its root that contains the aim, so its
    /// farthest point is compared as a LINE (modulo 180), not a direction: a curled tail points back
    /// along that same plane.</item>
    /// </list>
    /// </summary>
    private static (double Err, bool Clamped, string Why) AimError(Marker m, CreatureBody body, LockRun run, Vector3? drawnFront)
    {
        if (drawnFront is not { } front) return (double.PositiveInfinity, false, " (the primary did not draw a front)");
        var solver = body.Solver!;
        var rig = body.Asset!.Rig;
        var root = m.Root.Position;
        Vector3 JointWorld(int j) => root + solver.BodyLocal * solver.JointGlobals[j].Origin;
        Vector3 PointWorld(int j, Vector3 pivotSpace) => root + solver.BodyLocal * (solver.JointGlobals[j] * pivotSpace);
        var clamped = solver.AimClamped || solver.LimitHit;

        BodyChain? ChainOf(BodySocket s)
        {
            foreach (var b in body.Recipe.Sockets)
            {
                if (b.Socket != s) continue;
                var j = rig.IndexOf(b.Joint);
                return j > 0 ? rig.Chains[rig.ChainOfJoint(j)] : null;
            }
            return null;
        }

        bool Near(Vector3 chainRoot, float length) => Horizontal(front - chainRoot).Length() < 0.25f * length;

        switch (run.Style)
        {
            case StrikeStyle.Aim when run.Socket == BodySocket.Maw:
            {
                var chain = solver.MawChain;
                var binding = body.Recipe.Sockets.FirstOrDefault(b => b.Socket == BodySocket.Maw);
                if (chain.Count == 0 || binding is null || body.SocketWorld(BodySocket.Maw) is not { } maw)
                    return (double.PositiveInfinity, false, " (no MAW chain)");
                // 5.7.3's MAW chain length: its rest segments plus the reach from the last joint to the
                // MAW rest point (plan units x Unit = tiles).
                var length = 0f;
                for (var i = 0; i + 1 < chain.Count; i++) length += (rig.Pivots[chain[i + 1]] - rig.Pivots[chain[i]]).Length();
                length += (binding.RestPoint * body.Recipe.Unit - rig.Pivots[chain[^1]]).Length();
                var r0 = JointWorld(chain[0]);
                if (clamped || Near(r0, length)) return (0, true, "");
                return (DeltaDeg(Bearing(maw - r0), Bearing(front - r0), 360.0), false, "");
            }
            case StrikeStyle.Aim:
            {
                if (ChainOf(run.Socket) is not { Joints.Length: > 0 } ch) return (double.PositiveInfinity, false, " (no chain)");
                var r0 = JointWorld(ch.Joints[0]);
                if (clamped || Near(r0, ch.L)) return (0, true, "");
                return (DeltaDeg(Bearing(Effector(ch) - r0), Bearing(front - r0), 360.0), false, "");
            }
            case StrikeStyle.AimBoth:
            {
                if (ChainOf(BodySocket.HandR) is not { Joints.Length: > 0 } right ||
                    ChainOf(BodySocket.HandL) is not { Joints.Length: > 0 } left)
                    return (double.PositiveInfinity, false, " (no hand chains)");
                var rr = JointWorld(right.Joints[0]);
                var rl = JointWorld(left.Joints[0]);
                if (clamped || Near(rr, right.L) || Near(rl, left.L)) return (0, true, "");
                var body2 = Horizontal(Effector(right) - rr) + Horizontal(Effector(left) - rl);
                var drawn = Horizontal(front - rr).Normalized() + Horizontal(front - rl).Normalized();
                return (DeltaDeg(Bearing(body2), Bearing(drawn), 360.0), false, "");
            }
            case StrikeStyle.WhipOver:
            {
                if (ChainOf(BodySocket.Tail) is not { Joints.Length: > 0 } tail) return (double.PositiveInfinity, false, " (no TAIL chain)");
                var r0 = JointWorld(tail.Joints[0]);
                if (clamped || Near(r0, tail.L)) return (0, true, "");
                var far = Vector3.Zero;
                foreach (var j in tail.Joints)
                {
                    var h = Horizontal(JointWorld(j) - r0);
                    if (h.LengthSquared() > far.LengthSquared()) far = h;
                }
                var last = tail.Joints[^1];
                var tip = Horizontal(PointWorld(last, tail.Tip - rig.Pivots[last]) - r0);
                if (tip.LengthSquared() > far.LengthSquared()) far = tip;
                if (far.LengthSquared() < 1e-12f) return (0, true, "");
                return (DeltaDeg(Bearing(far), Bearing(front - r0), 180.0), false, "");
            }
            default:
                return (double.PositiveInfinity, false, $" (style {run.Style} has no aim)");
        }

        Vector3 Effector(BodyChain ch)
        {
            var js = ch.Joints;
            if (js.Length >= 3) return JointWorld(js[2]);
            if (js.Length == 2) return JointWorld(js[1]);
            return PointWorld(js[0], ch.Tip - rig.Pivots[js[0]]);
        }
    }

    private static Vector3 Horizontal(Vector3 v) => new(v.X, 0f, v.Z);

    /// <summary>Gate lines are parsed by scripts, so their numbers never take the machine's locale.</summary>
    private static string Inv(FormattableString f) => FormattableString.Invariant(f);

    private static double Bearing(Vector3 v) => Mathf.RadToDeg(Math.Atan2(v.Z, v.X));

    /// <summary>|a - b| on a circle of <paramref name="period"/> degrees: 360 for a direction, 180 for a
    /// line.</summary>
    private static double DeltaDeg(double a, double b, double period)
    {
        var d = Mathf.PosMod(a - b, period);
        return Math.Min(d, period - d);
    }

    private static string SocketName(BodySocket? s) => s is { } v ? BodySockets.Name(v) : "none";

    /// <summary>The primary stroke: the one flagged Primary, else stroke 0 (the rule RigPlan.PrimaryRoot
    /// and the body's pose, 5.7.2, both use); -1 when the plan draws nothing.</summary>
    private static int PrimaryIndex(RigPlan plan)
    {
        if (plan.IsNone || plan.Strokes.Length == 0) return -1;
        for (var i = 0; i < plan.Strokes.Length; i++) if (plan.Strokes[i].Primary) return i;
        return 0;
    }

    /// <summary>
    /// 9.4's line and verdict: non-zero (false) on any failed lock, on a case that was expected and
    /// never checked (checked + clamped &lt; expected), on clamped &gt; 0.25 x expected, and on an
    /// expected count of zero - a lock phase with nothing to check proves nothing, and saying PASS for
    /// it would be the silent-default failure D41 names.
    /// </summary>
    private static bool ReportLocks(LockPhase p)
    {
        var t = p.Tally;
        foreach (var line in t.Failures) GD.PrintErr(line);
        GD.Print(Inv($"[pg] socket-lock tick={t.Tick:G3} anchor={t.Anchor:G3} aim={t.Aim:0.00} drive={t.Drive:G3} ") +
                 Inv($"checked={t.Checked}/{t.Expected} clamped={t.Clamped} skipped={t.Skipped}"));
        var reasons = new List<string>();
        if (t.Failed > 0) reasons.Add($"{t.Failed} failed");
        if (t.Checked + t.Clamped < t.Expected) reasons.Add($"{t.Expected - t.Checked - t.Clamped} never checked");
        if (t.Clamped > 0.25 * t.Expected) reasons.Add($"clamped {t.Clamped} > 0.25 x {t.Expected}");
        if (t.Registered < t.Runs) reasons.Add($"{t.Runs - t.Registered} of {t.Runs} lock attacks never reached an active tick on their body");
        if (t.Expected == 0) reasons.Add(p.Subjects.Count == 0
            ? "no subject: no loaded species or category row (body config unavailable?)"
            : "nothing expected: every subject was skipped");
        var pass = reasons.Count == 0;
        GD.Print(pass
            ? $"[pg] socket-lock PASS over {p.Subjects.Count} subjects"
            : $"[pg] socket-lock FAIL: {string.Join("; ", reasons)}");
        return pass;
    }

    // =============================================================================================
    // PG_PLANTS=<speciesId> (spec 9.4, 11 criterion 5)
    // =============================================================================================

    /// <summary>The scripted scenario's clock: one scripted tick is one 60 Hz physics tick of the game,
    /// whatever this process runs at, so the plants measure the gait the game plays.</summary>
    private const float PlantsDt = 1f / 60f;
    private const float PlantsWalkSec = 60f, PlantsStandSec = 30f;
    /// <summary>Half the side of the square the walk loops: four 90 degree turns per lap, on the stage.</summary>
    private const float PlantsHalfSide = 4f;
    private const float PlantsTargetRadius = 2f;
    /// <summary>Scripted ticks per physics frame, so the 90 s scenario plays in about 22 s of wall time
    /// and is still watchable; the ticks themselves are unchanged.</summary>
    private const int PlantsTicksPerFrame = 4;

    /// <summary>11 criterion 5's bounds.</summary>
    private const double PlantsMeanMax = 0.02, PlantsMaxMax = 0.05, PlantsUnderMax = 0.03;

    /// <summary>
    /// The all-feet-up criterion (review dec-airborne-bypass, 2026-10-01: the owner kept 5.6's cap exception - a
    /// stance foot that can no longer hold its plant steps past the cap - and asked for its cost, ticks with no foot
    /// on the ground, to be gated as a new criterion). A run may have every foot up for at most PlantsAllAirMax ticks
    /// in all and PlantsAllAirRunMax in a row, and never more than PlantsSettleTicks after a disturbance (the start,
    /// a corner, the switch to the standing turn): the exception answers a disturbance the gait did not plan for, so
    /// a hop on a straight or in the steady turn is a defect, not its cost. The numbers are the [LIB] test's
    /// (BodyPoseTests.AllAirTotalMax / AllAirRunMax, which carry the measurements: worst 22 ticks and 8 in a row over
    /// 12 shipped legged rows x 16 instance phases, none away from a disturbance), restated here because this scene
    /// is not compiled into the test project.
    /// </summary>
    private const int PlantsAllAirMax = 30, PlantsAllAirRunMax = 12, PlantsSettleTicks = 60;

    private sealed class PlantsRun
    {
        public EnemyDefinition Def = null!;
        public Marker Marker = null!;
        public CreatureBody Body = null!;
        public bool Started, Done;
        public double Waited;
        public int Tick;
        public float T, S, Heading, StandHeading, Omega, Speed;
        public Vector3 Root;
        public BodyCounters? Walk;
        /// <summary>Ticks with no foot in stance (the all-feet-up criterion, gated in FinishPlants), the longest
        /// stretch of them, and those more than PlantsSettleTicks after the last disturbance.</summary>
        public int AllAirTicks, AllAirRun, AllAirLongest, AllAirSteady, FirstSteady = -1;
        /// <summary>The tick of the last disturbance (0 = the start) and the side of the square being walked.</summary>
        public int LastDisturbance, Side;
    }

    private void StartPlants(string id)
    {
        if (!_enemyDb.Enemies.TryGetValue(id, out var def))
        {
            GD.PrintErr($"[pg] PG_PLANTS='{id}' names no shipped enemy definition");
            GetTree().Quit(2);
            return;
        }
        var m = _markers[0];
        var body = BodyFor(m, def);
        _plants = new PlantsRun
        {
            Def = def, Marker = m, Body = body,
            Speed = (float)(def.Speed * 2.0),
            Root = LoopPoint(0f).Point,
        };
        Say($"PG_PLANTS {id}: waiting for the body");
    }

    /// <summary>
    /// The scenario (9.4): 60 s walking at SpeedNominal round a fixed square (90 degree turns), then 30 s
    /// standing in the Attack state while the facing target circles at 2 tiles at the body's full turn
    /// rate (5.5: max(minDegPerSec, degPerSec / sqrt(VS))), all at A0. The plant numbers are the body's
    /// own BODY_VERBOSE aggregates (CreatureBody.TakeCounters), the posed-foot slide of 5.6, so this
    /// measures exactly what the game's printer would.
    /// </summary>
    private void StepPlants(double delta)
    {
        var p = _plants!;
        // Finished: the quit lands at the end of this frame. The run stays in plants mode until then, so no
        // marker pass ticks the body after its counters were read.
        if (p.Done) return;
        if (!p.Started)
        {
            if (!p.Body.TryFinishAttach())
            {
                p.Waited += delta;
                if (p.Waited < BodyWaitSec) return;
                GD.PrintErr($"[pg] plants FAIL: body '{p.Def.EnemyId}' not Ready after {BodyWaitSec:0} s");
                p.Done = true;
                GetTree().Quit(1);
                return;
            }
            p.Started = true;
            // 5.5's full turn rate, from the numbers the solver turns by: the asset's config and the recipe's VS.
            var turn = p.Body.Asset!.Config.Animation.Turn;
            p.Omega = MathF.Max(turn.MinDegPerSec, turn.DegPerSec / MathF.Sqrt(MathF.Max(p.Body.Recipe.VisualSize, 1e-3f)));
            Present(p.Marker, p.Body, p.Def, p.Root.X, p.Root.Z, p.Def.HurtboxRadius, p.Def.EnemyId);
            // Open the counter window on this body alone: nothing else ticks a body in this mode.
            CreatureBody.TakeCounters();
            GD.Print(Inv($"[pg] plants {p.Def.EnemyId}: walk {PlantsWalkSec:0} s at {p.Speed:0.###} tiles/s, then stand ") +
                     Inv($"{PlantsStandSec:0} s turning at {p.Omega:0.#} deg/s"));
        }

        for (var k = 0; k < PlantsTicksPerFrame; k++)
        {
            if (p.T >= PlantsWalkSec + PlantsStandSec)
            {
                FinishPlants(p);
                return;
            }
            PlantsTick(p);
        }
    }

    private void PlantsTick(PlantsRun p)
    {
        p.T += PlantsDt;
        p.Tick++;
        var walking = p.T <= PlantsWalkSec;
        float facing;
        if (walking)
        {
            p.S += p.Speed * PlantsDt;
            (p.Root, p.Heading) = LoopPoint(p.S);
            facing = p.Heading;
            p.StandHeading = p.Heading;
            // A 90 degree corner is a disturbance: the plants were predicted for the old heading.
            var side = (int)(p.S / (2f * PlantsHalfSide));
            if (side != p.Side) { p.Side = side; p.LastDisturbance = p.Tick; }
        }
        else
        {
            // The switch to the standing turn is the last disturbance of the run.
            if (p.Walk is null) { p.Walk = CreatureBody.TakeCounters(); p.LastDisturbance = p.Tick; }
            // The target circles the standing body at 2 tiles; the body faces it (Attack state, 5.5).
            facing = p.StandHeading + p.Omega * (p.T - PlantsWalkSec);
        }
        p.Marker.Root.Position = p.Root;
        var input = new PoseInput
        {
            Dt = PlantsDt,
            Tick = p.Tick,
            RootWorld = p.Root,
            GroundOffset = p.Body.GroundOffsetAt(p.Root),
            // Scripted at A0 (9.4): the camera is not part of the scenario.
            CameraDistance = 0f,
            FacingDeg = facing,
            AttackAngleDeg = facing,
            Ai = walking ? BodyAiState.Wander : BodyAiState.Attack,
            Phase = BodyAttackPhase.Idle,
            StrikeU = float.NaN,
            Alive = true,
            SpeedNominal = p.Speed,
            HpFrac = 1f,
        };
        p.Body.Tick(in input);
        // Read after the tick like the plant counters: a tick on which every foot is off the ground. 5.6 caps airborne
        // feet at ⌈legs/2⌉, gait swings included, so a legged body gets here only through the one sanctioned exception
        // (a stance foot that can no longer hold its plant - strain 1, or its IK stopped short by a joint limit -
        // stepping past the cap). The all-feet-up criterion bounds what that exception costs (FinishPlants).
        if (p.Body.Solver is { LegCount: > 0 } solver)
        {
            var down = false;
            for (var i = 0; i < solver.LegCount && !down; i++) down = solver.LegMode(i) == "Stance";
            if (down) p.AllAirRun = 0;
            else
            {
                p.AllAirTicks++;
                p.AllAirLongest = Math.Max(p.AllAirLongest, ++p.AllAirRun);
                if (p.Tick - p.LastDisturbance > PlantsSettleTicks) { p.AllAirSteady++; if (p.FirstSteady < 0) p.FirstSteady = p.Tick; }
            }
        }
        if (!walking)
        {
            var r = Mathf.DegToRad(facing);
            _dummies[0].Node.Position = p.Root + new Vector3(MathF.Cos(r), 0f, MathF.Sin(r)) * PlantsTargetRadius;
        }
    }

    /// <summary>The point <paramref name="s"/> tiles along the square loop, and its heading in sim
    /// degrees (atan2 of world Z over X, the convention FacingDeg uses).</summary>
    private static (Vector3 Point, float Heading) LoopPoint(float s)
    {
        var side = 2f * PlantsHalfSide;
        var d = s % (4f * side);
        var leg = Math.Min(3, (int)(d / side));
        var f = d - leg * side;
        var h = PlantsHalfSide;
        return leg switch
        {
            0 => (new Vector3(-h + f, 0f, -h), 0f),
            1 => (new Vector3(h, 0f, -h + f), 90f),
            2 => (new Vector3(h - f, 0f, h), 180f),
            _ => (new Vector3(-h, 0f, h - f), 270f),
        };
    }

    private void FinishPlants(PlantsRun p)
    {
        var walk = p.Walk ?? new BodyCounters();
        var stand = CreatureBody.TakeCounters();
        var samples = walk.SlideSamples + stand.SlideSamples;
        var mean = samples > 0 ? (walk.SlideSum + stand.SlideSum) / samples : double.NaN;
        var max = Math.Max(walk.SlideMax, stand.SlideMax);
        var under = Math.Max(walk.UnderMax, stand.UnderMax);
        var forced = walk.ForcedSlides + stand.ForcedSlides;
        var rig = p.Body.Asset!.Rig;
        var strainLimit = p.Body.Asset.Config.Animation.Feet.StanceStrain;

        GD.Print(Inv($"[pg] plants mean={mean:0.0000} max={max:0.0000} under={under:0.0000} forcedSlides={forced} allAirTicks={p.AllAirTicks}") +
                 Inv($" allAirLongest={p.AllAirLongest} allAirSteady={p.AllAirSteady}"));
        GD.Print(Inv($"[pg] plants {p.Def.EnemyId} walk samples={walk.SlideSamples} max={walk.SlideMax:0.0000} ") +
                 Inv($"catchUps={walk.CatchUpSteps} | stand samples={stand.SlideSamples} max={stand.SlideMax:0.0000} ") +
                 Inv($"catchUps={stand.CatchUpSteps} | crouch {rig.Crouch:0.0000} tiles found={rig.CrouchFound} ") +
                 Inv($"stanceStrain {rig.StanceStrain:0.000} limit {strainLimit:0.000}"));

        // 11 criterion 5, both halves: the plant bounds, and the rest crouch found without a notice with
        // its stance strain within stanceStrain. Samples in BOTH halves, or the scenario measured
        // nothing and a legless or broken body would pass on zeros.
        var reasons = new List<string>();
        if (!(mean <= PlantsMeanMax)) reasons.Add(Inv($"mean {mean:0.0000} > {PlantsMeanMax}"));
        if (!(max <= PlantsMaxMax)) reasons.Add(Inv($"max {max:0.0000} > {PlantsMaxMax}"));
        if (!(under <= PlantsUnderMax)) reasons.Add(Inv($"under {under:0.0000} > {PlantsUnderMax}"));
        if (forced != 0) reasons.Add($"forcedSlides {forced} != 0");
        if (walk.SlideSamples == 0 || stand.SlideSamples == 0)
            reasons.Add($"no stance foot measured (walk {walk.SlideSamples}, stand {stand.SlideSamples} samples)");
        if (!rig.CrouchFound) reasons.Add("rest crouch not found");
        if (!(rig.StanceStrain <= strainLimit))
            reasons.Add(Inv($"stance strain {rig.StanceStrain:0.000} > {strainLimit:0.000}"));
        // The all-feet-up criterion (see PlantsAllAirMax).
        if (p.AllAirTicks > PlantsAllAirMax) reasons.Add($"every foot up for {p.AllAirTicks} ticks > {PlantsAllAirMax}");
        if (p.AllAirLongest > PlantsAllAirRunMax) reasons.Add($"every foot up for {p.AllAirLongest} ticks in a row > {PlantsAllAirRunMax}");
        if (p.AllAirSteady > 0)
            reasons.Add($"every foot up for {p.AllAirSteady} ticks away from any disturbance (first at tick {p.FirstSteady})");
        var pass = reasons.Count == 0;
        GD.Print(pass ? "[pg] plants PASS" : $"[pg] plants FAIL: {string.Join("; ", reasons)}");
        p.Done = true;
        GetTree().Quit(pass ? 0 : 1);
    }

    // =============================================================================================
    // PG_WEAPON_SHOT - the weapon integration's visual review captures (weapon spec 4.8 item 2, 7)
    // =============================================================================================

    /// <summary>The absolute directory PG_WEAPON_SHOT writes to, or "" when this is not a capture run.
    /// Non-empty only after <see cref="ShotPreflight"/> accepted it.</summary>
    private string _shotDir = "";

    /// <summary>
    /// The parent of every carrier and burst a shot creates, and the reason a capture is a pure function of
    /// its manifest entry.
    ///
    /// ProcessMode Disabled: SweptAttack and ImpactBurst never set their own, so every one made under this
    /// root inherits Disabled and its render-clock _Process never runs. The carrier's fade, the burst's
    /// sequence and a proc's delay then move ONLY through AdvanceForShot, by exactly the manifest's seqMs
    /// (spec fact 43: on the render clock a frame captured "N ms after the hit" shows whatever age the frame
    /// pacing produced). Frozen by PARENT, not by handle (spec 4.4 item 4): ImpactBurst.Play and
    /// WeaponProcFx.Play deliberately never return the nodes they make, so the shot reaches them as this
    /// root's children and nowhere else. _Ready still runs under a disabled parent, so each node builds.
    /// </summary>
    private Node3D _shotRoot = null!;

    /// <summary>The shot's furniture, kept for the whole run (only _shotRoot's children are freed after each
    /// save): the 4-tile ruler, the 11-tile ruler for the arrow, and the target dummy.</summary>
    private Node3D _ruler4 = null!, _ruler11 = null!, _shotTarget = null!;

    /// <summary>The kernel's fixed tick: the game's 60 Hz physics step, so a contact lands on the tick it
    /// lands on in play rather than wherever a frame happened to fall.</summary>
    private const double ShotTickMs = 1000.0 / 60.0;

    /// <summary>Where an enchant and a grade row's target stands, dead ahead: the WEAPON_SELFTEST proc
    /// probe's 2.0 tiles (spec 4.7 item 4), inside sword_1h's 2.80 + 0.5 contact limit.</summary>
    private const double ShotMeleeTargetAt = 2.0;

    /// <summary>Where the arrow's target stands: inside its 10.30-tile contact limit and far enough out that
    /// the 30% and 60% flight frames (tips at 3.0 and 6.0) are free flight. The arrow's front reaches the
    /// target's near edge at 8.0 - 0.3 - 0.5 = 7.2 tiles, u = 0.72.</summary>
    private const double ShotArrowTargetAt = 8.0;

    /// <summary>The impact's height on a target with no body: CombatWorld.ImpactHeight's sprite answer, and
    /// the height this scene's own Impact button plays at.</summary>
    private const float ShotImpactHeight = 0.9f;

    /// <summary>The age every impact frame of a set is captured at. The enchant pair (30, 160) is spec 7's:
    /// at 30 the impact alone (the procs are inside their 90 ms delay), at 160 the procs 70 ms into their
    /// own sequence. The grade rows only need ONE equal age; 60 sits inside the impact's bloom for every
    /// archetype, which is where a difference in scale is easiest to read.</summary>
    private static readonly double[] EnchantImpactSeqMs = { 30.0, 160.0 };
    private const double GradeImpactSeqMs = 60.0;
    private const double ArrowHitSeqMs = 60.0;

    /// <summary>
    /// One row of the capture list: what is swung, how it is drawn and what its hit observes.
    ///
    /// The class rows and the arrow ARE the catalogue's rows (<see cref="Entry"/>), compiled by
    /// CompileEntry exactly as the browser compiles them. The enchant, grade and miss rows are built from
    /// real shipped items only for a capture run (they need the equipment and recipe databases, which no
    /// other part of this scene loads): each is the swing StartMeleeSwing would build for that item, its
    /// look from WeaponLook.For, its grade from WeaponGrade.For, and the outcomes its hit draws from
    /// WeaponFxProbe - the real orchestrator's answer, never a hand-written list (spec D16, D17).
    /// </summary>
    private sealed class ShotRow
    {
        public string Set = "", Name = "", Item = "";
        public AttackEntry? Entry;
        public PlayerStrike Strike = null!;
        /// <summary>Null only for the arrow, which carries no identity (spec D6).</summary>
        public StrikeIdentity? Id;
        /// <summary>What the swing EASES by (spec D15, D32): the damage tags, never the look.</summary>
        public List<string> DamageTags = new();
        /// <summary>What is DRAWN: the damage tags plus any lent enchantment element (spec D15).</summary>
        public List<string> Look = new();
        public List<string> Lent = new();
        public double ImpactScale = 1.0;
        public List<ProcOutcome> Outcomes = new();
        /// <summary>Grade rows: spec 4.8's typed numbers, checked against the derivation so a capture whose
        /// grade drifted fails instead of being photographed.</summary>
        public double? ExpectImpactScale;
        public int? ExpectOrnamentCount;
        /// <summary>The stacking row: how many TARGET procs its one hit must stack above the dummy. Set
        /// only there, because it is the only row whose hit carries more than one outcome; every other
        /// row leaves its manifest entry exactly as it was before this row existed.</summary>
        public int? ExpectTargetStack;
        public bool IsArrow => Entry?.IsArrow == true;
    }

    /// <summary>One PNG: a row, a camera, and either a swing progress <see cref="U"/> (the kernel's own,
    /// eased u) or an age <see cref="SeqMs"/> after the hit, with the target dummy dead ahead at
    /// <see cref="TargetAt"/> tiles or absent.</summary>
    private sealed record ShotFrame(ShotRow Row, string Camera, double? U, double? SeqMs, double? TargetAt)
    {
        public string Id => $"{Row.Set}_{Row.Name}_" +
            (U is { } u ? FormattableString.Invariant($"u{Math.Round(u * 100):000}")
                        : FormattableString.Invariant($"{(Row.IsArrow ? "hit" : "impact")}{SeqMs:000}")) +
            "_" + Camera;
    }

    /// <summary>
    /// PG_WEAPON_SHOT's two refusals, BodyLab's BODY_SHOT rules (BodyLab.PathInside is the one containment
    /// test): a directory inside the Godot project is refused because the editor would import every PNG as a
    /// game resource, and a headless run is refused because the dummy renderer returns no image, so it would
    /// write nothing and could look like it passed. Both exit 2, before anything is loaded. Unset or blank
    /// is not a capture run.
    /// </summary>
    private bool ShotPreflight()
    {
        var shot = global::System.Environment.GetEnvironmentVariable("PG_WEAPON_SHOT");
        if (string.IsNullOrWhiteSpace(shot)) return true;

        var project = Path.GetFullPath(ProjectSettings.GlobalizePath("res://"));
        var full = Path.GetFullPath(shot.Trim());
        string? refusal = null;
        if (BodyLab.PathInside(full, project))
            refusal = $"[weaponshot] REFUSED: PG_WEAPON_SHOT='{shot}' resolves to '{full}', which is inside the " +
                      $"Godot project '{project}'. Godot would import every capture as a game resource. Point " +
                      "PG_WEAPON_SHOT at a directory outside Game-1-Godot.";
        else if (DisplayServer.GetName() == "headless")
            refusal = "[weaponshot] REFUSED: PG_WEAPON_SHOT needs a windowed run (the headless renderer returns " +
                      "no image, so it would write nothing)";
        if (refusal is null)
        {
            _shotDir = full;
            return true;
        }
        GD.PushError(refusal);
        GD.PrintErr(refusal);
        // Nothing was built, so nothing may tick until the quit lands at the end of this frame.
        SetProcess(false);
        SetPhysicsProcess(false);
        SetProcessUnhandledInput(false);
        GetTree().Quit(2);
        return false;
    }

    /// <summary>
    /// The capture run: every spec 7 PNG and <c>manifest.json</c>, then quit (0 = every shot clean, 1 = any
    /// problem, each named in the log and in its manifest entry).
    /// </summary>
    private async void RunWeaponShots()
    {
        var failed = new List<string>();
        var shots = new JsonArray();
        var count = 0;
        try
        {
            Directory.CreateDirectory(_shotDir);
            var root = ContentPaths.TryGetContentRoot()
                       ?? throw new InvalidOperationException("content root not found - set GAME1_CONTENT_ROOT");
            var cfg = WeaponFxConfig.Current;
            if (WeaponFxConfig.LoadWarning is { } warning)
                failed.Add("weapon-fx.json did not load, so the shots would show the built-in defaults: " + warning);

            PrepareShotStage();
            var frames = BuildShotList(BuildShotRows(root, cfg, failed));
            if (failed.Count == 0)
                foreach (var f in frames)
                {
                    shots.Add(await CaptureShot(f, cfg, failed));
                    count++;
                }

            var manifest = new JsonObject
            {
                ["version"] = 1,
                ["spec"] = "Game-1-Godot/docs/WEAPON_INTEGRATION_SPEC.md sections 4.8 item 2 and 7",
                ["viewport"] = new JsonArray(GetViewport().GetVisibleRect().Size.X, GetViewport().GetVisibleRect().Size.Y),
                ["tickMs"] = ShotTickMs,
                ["cameras"] = new JsonObject
                {
                    ["top"] = "pitch -70 deg from behind the caster, FOV 40; looking at 2.0 tiles ahead from 8 tiles " +
                              "(the arrow: 5.5 ahead from 18), so +X runs up the frame",
                    ["game"] = "the player camera's default pitch -18.3 deg, FOV 72, from behind the caster and 30 deg " +
                               "to its -Z side (the side a swing meets the target on); looking at 1.4 tiles ahead at " +
                               "chest height from 4.2 tiles (the arrow: 4.5 ahead from 9)",
                },
                ["shots"] = shots,
            };
            File.WriteAllText(Path.Combine(_shotDir, "manifest.json"),
                manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            failed.Add("the capture run threw: " + ex);
        }

        foreach (var f in failed) GD.PrintErr("[weaponshot] FAIL " + f);
        GD.Print(failed.Count == 0
            ? $"[weaponshot] RESULT PASS {count} PNGs + manifest.json in {_shotDir}"
            : $"[weaponshot] RESULT FAIL {failed.Count} problem(s); {count} PNGs written to {_shotDir}");
        GetTree().Quit(failed.Count == 0 ? 0 : 1);
    }

    /// <summary>
    /// Clear the stage down to the caster and build the shot's furniture: the UI and the three stage dummies
    /// are hidden (the panel would cover the frame, dummy A stands in the arrow's path), the frozen root,
    /// both rulers and the target dummy are added.
    /// </summary>
    private void PrepareShotStage()
    {
        GetNode<CanvasLayer>("UI").Visible = false;
        foreach (var d in _dummies) d.Node.Visible = false;

        _shotRoot = new Node3D { Name = "ShotRoot", ProcessMode = ProcessModeEnum.Disabled };
        AddChild(_shotRoot);
        _ruler4 = BuildRuler(4.0, 1.0f);
        _ruler11 = BuildRuler(11.0, 2.2f);
        _shotTarget = new Node3D { Name = "ShotTarget", Visible = false };
        _shotTarget.AddChild(DummyBox());
        AddChild(_shotTarget);
        _cam.Current = true;
    }

    /// <summary>
    /// The floor ruler (spec 4.8): a thin quad every 0.5 tile along +X from the caster out to
    /// <paramref name="toTiles"/>, whole tiles twice as long and labelled. Laid across the axis the shots
    /// face, so a wake's outer edge and an arrow's tail can be read straight off it. <paramref name="k"/>
    /// scales the marks with the camera's distance (the arrow's top view is from more than twice as far).
    /// The colour is a pale straw that no visual row uses, and never magenta: spec 7's miss check is that
    /// nothing but a miss rig is.
    /// </summary>
    private Node3D BuildRuler(double toTiles, float k)
    {
        var ruler = new Node3D { Name = FormattableString.Invariant($"Ruler{toTiles:0}"), Visible = false };
        AddChild(ruler);
        var colour = new Color(0.86f, 0.84f, 0.70f);
        var mat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = colour };
        var halves = (int)Math.Round(toTiles / 0.5);
        for (var i = 0; i <= halves; i++)
        {
            var whole = i % 2 == 0;
            var x = i * 0.5f;
            var length = (whole ? 0.6f : 0.3f) * k;
            ruler.AddChild(new MeshInstance3D
            {
                // A PlaneMesh lies in XZ: X is the tick's width along the ruler, Z its length across it.
                Mesh = new PlaneMesh { Size = new Vector2(0.04f * k, length) },
                MaterialOverride = mat,
                Position = new Vector3(x, 0.015f, 0),
            });
            if (whole)
                ruler.AddChild(new Label3D
                {
                    Text = (i / 2).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    FontSize = 64,
                    PixelSize = 0.004f * k,
                    Position = new Vector3(x, 0.02f, length / 2f + 0.2f * k),
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    Modulate = colour,
                });
        }
        return ruler;
    }

    /// <summary>
    /// The rows spec 7 photographs, in its order: the ten class rows and the arrow (the catalogue's own),
    /// then six enchant rows, one stacking row, three grade rows and three miss rows built from shipped
    /// items. Any item, enchantment or refusal problem is added to <paramref name="failed"/>, and the run
    /// then captures nothing: a shot set missing a row would look complete.
    /// </summary>
    private List<ShotRow> BuildShotRows(string root, WeaponFxConfig cfg, List<string> failed)
    {
        var rows = new List<ShotRow>();
        for (var i = _enemyKeyCount; i < _enemyKeyCount + _weaponKeyCount; i++)
        {
            var e = _attacks[i];
            rows.Add(new ShotRow
            {
                Set = "class", Name = e.Strike!.Class, Entry = e, Strike = e.Strike, Id = e.Id,
                DamageTags = new List<string>(e.Tags), Look = new List<string>(e.Tags),
            });
        }
        var arrow = _attacks.Single(a => a.IsArrow);
        rows.Add(new ShotRow
        {
            Set = "arrow", Name = "arrow", Entry = arrow, Strike = arrow.Strike!,
            DamageTags = new List<string>(arrow.Tags), Look = new List<string>(arrow.Tags),
        });

        // The equippable set and every loadable enchantment, loaded as CombatWorld.Build loads them: the two
        // base item files, the recipes, then every installed update (fact 8, fact 44).
        var equipDb = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = Path.Combine(root, "items.JSON", f);
            if (File.Exists(p)) equipDb.LoadFromFile(p);
        }
        var recipeDb = new RecipeDatabase();
        recipeDb.LoadFromFiles(root);
        UpdateLoader.LoadAll(root, equipDb, new SkillDatabase(), new MaterialDatabase(), recipeDb, new TitleDatabase());

        EquipmentItem? Make(string itemId, params string[] enchantments)
        {
            var item = equipDb.CreateEquipmentFromId(itemId);
            if (item is null) { failed.Add($"no equipment item '{itemId}' is loaded"); return null; }
            foreach (var enchId in enchantments)
            {
                // The debug loadout's own checks (spec 4.7 item 1), in its order: a loaded enchantment
                // recipe, applicable to this item by its applicableTo, and accepted by ApplyEnchantment.
                var recipe = recipeDb.Recipes.Values.FirstOrDefault(r => r.IsEnchantment && r.OutputId == enchId);
                if (recipe is null) { failed.Add($"no enchantment recipe '{enchId}' is loaded"); return null; }
                var (applicable, why) = item.CanApplyEnchantment(null, recipe.ApplicableTo as JsonArray);
                if (!applicable) { failed.Add($"'{enchId}' does not apply to {itemId}: {why}"); return null; }
                var (ok, reason) = item.ApplyEnchantment(enchId, recipe.EnchantmentName,
                                                         (JsonObject)recipe.Effect.DeepClone());
                if (!ok) { failed.Add($"'{enchId}' was refused on {itemId}: {reason}"); return null; }
            }
            return item;
        }

        // Enchant rows (spec 4.8): each on iron_shortsword, its look lent by the real recipe effect.
        foreach (var enchId in new[] { "fire_aspect", "frost_touch", "poison", "lightning_strike", "lifesteal", "knockback" })
            if (Make("iron_shortsword", enchId) is { } item)
                rows.Add(ItemRow("enchant", enchId, item, root, cfg));

        // The stacking row (spec 7, W4a flag wpn-proc-stacking-unshown): every enchant row above carries
        // ONE outcome, so none of them shows what spec 4.4 item 6's stacking index is for - two procs of
        // one hit as two figures above the dummy, k = 1 and k = 2, with the heal at the hands. This is
        // the WEAPON_SELFTEST proc probe's loadout (CombatWorld.ProcProbeLoadout), so the frame draws the
        // hit acceptance J and the probe already measure: burn and knockback stacked on the target, the
        // heal at the caster. Its outcomes are the probe's like every row's, never a list typed here; a
        // drift that left fewer than two target procs fails the run (ShotStack) instead of photographing
        // a stack of one.
        if (Make("iron_shortsword", "fire_aspect", "knockback", "lifesteal") is { } stacked)
        {
            var row = ItemRow("stack", "fire_aspect_knockback_lifesteal", stacked, root, cfg);
            row.ExpectTargetStack = 2;
            rows.Add(row);
        }

        // Grade rows (spec D18, 4.8): ONE item, so one class and one element; only the grade differs, and it
        // comes from WeaponGrade.For on the (tier, rarity, quality) combinations the spec names. The typed
        // pairs are spec 4.8's, so a drifted grade table fails the run rather than being photographed.
        if (Make("iron_shortsword") is { } sword)
            foreach (var (name, tier, rarity, quality, scale, ornaments) in new[]
                     {
                         ("a_t1_common", 1.0, "common", (string?)null, 1.000, 2),
                         ("b_t2_uncommon_masterwork", 2.0, "uncommon", "Masterwork", 1.113, 3),
                         ("c_t4_legendary_legendary", 4.0, "legendary", "Legendary", 1.454, 4),
                     })
            {
                var row = ItemRow("grade", name, sword, root, cfg, (tier, rarity, quality));
                row.ExpectImpactScale = scale;
                row.ExpectOrnamentCount = ornaments;
                rows.Add(row);
            }

        // Miss rows: shipped items whose subtype is claimed and unmapped, so their key is the rejected word
        // and the renderer must draw the magenta miss rig.
        foreach (var missId in new[] { "lightning_chain_whip", "iron_round_shield", "steel_sickle" })
            if (Make(missId) is { } item)
                rows.Add(ItemRow("miss", missId, item, root, cfg));

        return rows;
    }

    /// <summary>
    /// The swing StartMeleeSwing builds for <paramref name="item"/>, as a capture row: the strike, the rig
    /// key and the identity from the item (D14, D30), the look from WeaponLook.For (D15), the grade from
    /// WeaponGrade.For (D18) - from <paramref name="grade"/> instead of the item's own when given - and the
    /// hit's outcomes from WeaponFxProbe (D17). The row prints its look, outcomes and grade.
    /// </summary>
    private ShotRow ItemRow(string set, string name, EquipmentItem item, string root, WeaponFxConfig cfg,
                            (double Tier, string Rarity, string? Quality)? grade = null)
    {
        var strike = PlayerStrikes.Resolve(item, _strikeLoader);
        var damage = PlayerStrikes.DamageTags(item);
        var (look, lent, notes) = WeaponLook.For(damage, item.Enchantments, cfg);
        var (tier, rarity, quality) = grade ?? (item.Tier, item.Rarity, ItemTooltip.Quality(item));
        var g = WeaponGrade.For(tier, rarity, quality, cfg);
        foreach (var n in notes.Concat(g.Notices)) GD.PushWarning("[weaponshot] " + n);

        var row = new ShotRow
        {
            Set = set, Name = name, Item = item.ItemId, Strike = strike,
            Id = new StrikeIdentity(
                Key: PlayerStrikes.RigKey(strike, item.ItemType, item.Subtype), Family: "player",
                IdentitySalt: item.ItemId, BodyRadius: PlayerBodyRadius, VisualSize: 1.0,
                Tier: (long)tier, Weight: PlayerStrikeWeight,
                DamageMult: strike.Attack.DamageMultiplier, ShippedWindupMs: strike.Attack.WindupMs,
                ActiveMs: strike.Attack.ActiveMs, RecoveryMs: strike.Attack.RecoveryMs,
                Claimed: strike.Claimed, OrnamentBonus: g.OrnamentBonus),
            DamageTags = damage, Look = look, Lent = lent, ImpactScale = g.ImpactScale,
            Outcomes = WeaponFxProbe.ObservedOutcomes(root, item),
        };
        GD.Print(Inv($"[weaponshot] row {set} {name} item={item.ItemId} class={strike.Class} key='{row.Id!.Key}' ") +
                 $"look=[{string.Join(", ", look)}] lent=[{string.Join(", ", lent)}] " +
                 $"outcomes=[{string.Join(", ", row.Outcomes.Select(OutcomeWord))}] " +
                 Inv($"grade=WeaponGrade.For({tier:0}, {rarity}, {quality ?? "none"}) -> scale {g.ImpactScale:0.000}, ornament +{g.OrnamentBonus}"));
        return row;
    }

    private static string OutcomeWord(ProcOutcome o) => o.Kind == HitOutcome.Status ? $"status:{o.Word}" : o.Kind;

    /// <summary>The spec 7 list, set by set: classes (u 0.25 / 0.5 / 0.75 top, u 0.5 game), the arrow (30%
    /// and 60% of flight and 60 ms after the hit, top and game), enchant (swing u 0.5, impacts at 30 and
    /// 160 ms), stack (one impact at 160 ms), grade (impact at one shared age, swing u 0.5) and miss
    /// (u 0.5).</summary>
    private static List<ShotFrame> BuildShotList(List<ShotRow> rows)
    {
        var frames = new List<ShotFrame>();
        foreach (var r in rows)
        {
            switch (r.Set)
            {
                case "class":
                    foreach (var u in new[] { 0.25, 0.5, 0.75 }) frames.Add(new ShotFrame(r, "top", u, null, null));
                    frames.Add(new ShotFrame(r, "game", 0.5, null, null));
                    break;
                case "arrow":
                    foreach (var cam in new[] { "top", "game" })
                    {
                        frames.Add(new ShotFrame(r, cam, 0.3, null, ShotArrowTargetAt));
                        frames.Add(new ShotFrame(r, cam, 0.6, null, ShotArrowTargetAt));
                        frames.Add(new ShotFrame(r, cam, null, ArrowHitSeqMs, ShotArrowTargetAt));
                    }
                    break;
                case "enchant":
                    frames.Add(new ShotFrame(r, "game", 0.5, null, null));
                    foreach (var seq in EnchantImpactSeqMs) frames.Add(new ShotFrame(r, "game", null, seq, ShotMeleeTargetAt));
                    break;
                case "stack":
                    // ONE frame, at the enchant rows' proc age (the last of the pair, 70 ms into every
                    // proc's own sequence): its swing and its seqMs-30 impact are the enchant rows'
                    // frames again, so only the age where the procs are drawn says anything new.
                    frames.Add(new ShotFrame(r, "game", null, EnchantImpactSeqMs[^1], ShotMeleeTargetAt));
                    break;
                case "grade":
                    frames.Add(new ShotFrame(r, "game", null, GradeImpactSeqMs, ShotMeleeTargetAt));
                    frames.Add(new ShotFrame(r, "game", 0.5, null, null));
                    break;
                case "miss":
                    frames.Add(new ShotFrame(r, "game", 0.5, null, null));
                    break;
            }
        }
        return frames;
    }

    /// <summary>
    /// The carrier a row swings, facing +X from the caster at the origin. Catalogue rows go through
    /// CompileEntry, so the capture is the row as the browser plays it (its swing parity pinned to 1, so
    /// every capture travels the same way round and side-by-side frames compare like with like). Item rows
    /// are compiled as StartMeleeSwing compiles: the ease from the DAMAGE tags (D32), the look only on what
    /// is drawn (D15), the facing held (D8).
    /// </summary>
    private SweepSpec CompileShot(ShotRow r)
    {
        if (r.Entry is { } e)
        {
            _swingParity = 1;
            return CompileEntry(e, 0.0, "caster").Spec;
        }
        var spec = SweepCompiler.FromAttack(r.Strike.Attack, "caster", 0, 0, 0, 0.0,
                                            PlayerStrikes.SwingEase(r.DamageTags, VisualTheme.Rows), sweepDir: 1);
        spec.HeightGate = 4.0;
        spec.HoldFacing = true;
        spec.VisualTags = new List<string>(r.Look);
        spec.WeaponFx = true;
        spec.Strike = r.Id;
        return spec;
    }

    /// <summary>The linear progress at which a carrier eased by <paramref name="ease"/> reaches kernel progress
    /// <paramref name="u"/>. Bisection on SweepTiming.Shape itself (monotone on [0, 1]), so the capture asks
    /// the kernel's own curve rather than a second copy of its inverse.</summary>
    private static double LinearFor(double u, SweepEase ease)
    {
        double lo = 0.0, hi = 1.0;
        for (var i = 0; i < 64; i++)
        {
            var mid = 0.5 * (lo + hi);
            if (SweepTiming.Shape(mid, ease) < u) lo = mid; else hi = mid;
        }
        return hi;
    }

    /// <summary>
    /// One capture: set the stage, swing, step the kernel on fixed ticks, play what the hit does, age every
    /// burst and fading carrier by the same seqMs, check that all of them hang under the frozen root, save,
    /// free. Returns the manifest entry; every problem is named in it and added to <paramref name="failed"/>.
    /// </summary>
    private async Task<JsonObject> CaptureShot(ShotFrame f, WeaponFxConfig cfg, List<string> failed)
    {
        var r = f.Row;
        var problems = new List<string>();
        var arrowHeight = (float)cfg.PlayerArrowDrawHeight;

        _ruler4.Visible = !r.IsArrow;
        _ruler11.Visible = r.IsArrow;
        PlaceShotCamera(f.Camera, r.IsArrow);   // before Show: a carrier reads its camera once, at _Ready

        var boxes = new HitboxSystem();
        _shotTarget.Visible = f.TargetAt is not null;
        if (f.TargetAt is { } targetAt)
        {
            _shotTarget.Position = new Vector3((float)targetAt, 0f, 0f);
            boxes.RegisterHurtbox("shot_target", DummyHurtboxRadius);
            boxes.UpdateHurtboxPosition("shot_target", targetAt, 0, 0);
        }

        _sweeps.Clear();
        var spec = CompileShot(r);
        if (Math.Abs(spec.FacingDeg) > 1e-9)
            problems.Add(Inv($"the carrier faces {spec.FacingDeg:0.###} deg, not +X"));
        var inst = _sweeps.Spawn(spec);
        var vis = SweptAttack.Show(_shotRoot, spec, r.Look, VfxBudget.Priority.PlayerTell,
                                   r.IsArrow ? arrowHeight : 0.45f);

        // One fixed tick, in the order the scene's own physics tick uses: the kernel, then the renderer.
        List<ContactEvent> Tick(double ms)
        {
            var contacts = _sweeps.Step(ms, boxes.Hurtboxes);
            if (inst.Finished) vis.Finish();
            else vis.Advance(inst.UNow);
            return contacts;
        }

        // The two proc anchors (spec 4.8). The drawn top is the dummy's box; the hands are the caster's
        // chest-height point 0.6 tiles along its facing, the same offset CombatWorld.HandsAnchor adds.
        // Named here, not inside the hit branch, because the stacking row's check (ShotStack) states
        // where each proc must sit from the same two points the procs were played at.
        var top = _shotTarget.Position + Vector3.Up * DummyHeight;
        var hands = _caster.GlobalPosition + Vector3.Up * 0.85f + Vector3.Right * 0.6f;

        ContactEvent? hit = null;
        var procsDrawn = 0;
        if (f.U is { } u)
        {
            // Whole fixed ticks up to the last one at or before the target, then the remainder, so the
            // carrier sits at EXACTLY u: frames of different classes are compared at one progress, not at
            // whichever u the 60 Hz grid happened to land a short swing on. Deterministic either way.
            var targetMs = spec.DurationMs * LinearFor(u, spec.Ease);
            while (inst.ElapsedMs + ShotTickMs <= targetMs + 1e-9)
                if (Tick(ShotTickMs).Count > 0) problems.Add("a contact landed before the frame's u");
            var rest = targetMs - inst.ElapsedMs;
            if (rest > 1e-9 && Tick(rest).Count > 0) problems.Add("a contact landed before the frame's u");
            if (Math.Abs(inst.UNow - u) > 1e-6) problems.Add(Inv($"the carrier stands at u {inst.UNow:0.######}, not {u}"));
        }
        else
        {
            // Whole fixed ticks until the hit; the frame is that tick, its bursts aged by seqMs.
            while (!inst.Finished && hit is null && inst.ElapsedMs < 10_000)
            {
                var contacts = Tick(ShotTickMs);
                if (contacts.Count > 0) hit = contacts[0];
            }
            if (hit is null) problems.Add("the swing never reached the target");
            else
            {
                var at = new Vector3((float)hit.HitPoint.X, ShotImpactHeight, (float)hit.HitPoint.Y);
                var outward = new Vector3((float)hit.Normal.X, 0f, (float)hit.Normal.Y);
                if (!ImpactBurst.Play(_shotRoot, at, outward, r.Look, (float)r.ImpactScale))
                    problems.Add("the impact's budget reservation was refused");
                if (r.Outcomes.Count > 0)
                {
                    var (drawn, refused) = WeaponProcFx.Play(_shotRoot, top, hands, r.Outcomes, r.ImpactScale, cfg);
                    procsDrawn = drawn;
                    if (refused > 0) problems.Add($"{refused} proc burst(s) refused");
                }
            }
        }

        var seqMs = f.SeqMs ?? 0.0;
        var bursts = 0;
        var carriers = 0;
        var burstAt = new List<Vector3>();
        foreach (var child in _shotRoot.GetChildren())
        {
            if (child is ImpactBurst b) { b.AdvanceForShot(seqMs); bursts++; burstAt.Add(b.Position); }
            else if (child is SweptAttack s) { s.AdvanceForShot(seqMs); carriers++; }
        }
        // The done-when's claim, checked rather than assumed: every burst and carrier in the scene hangs
        // directly under the frozen root, and the root is still Disabled.
        var strays = new List<string>();
        CollectStrays(GetTree().Root, strays);
        if (strays.Count > 0) problems.Add("not under the frozen shot root: " + string.Join(", ", strays));
        if (_shotRoot.ProcessMode != ProcessModeEnum.Disabled) problems.Add("the shot root is not Disabled");

        var plan = r.Id is { } id ? RigFor(id, spec, r.Look).Plan : null;
        var entry = ShotEntry(f, spec, inst, hit, plan, seqMs, procsDrawn, bursts, carriers, cfg, problems);
        if (r.ExpectTargetStack is { } wantStack)
            entry["stack"] = ShotStack(r, wantStack, top, hands, burstAt, procsDrawn, hit is not null, cfg, problems);

        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var file = f.Id + ".png";
        var img = GetViewport().GetTexture().GetImage();
        if (img is null) problems.Add("the viewport returned no image");
        else if (img.SavePng(Path.Combine(_shotDir, file)) is var err && err != Error.Ok)
            problems.Add($"could not write {file}: {err}");

        foreach (var child in _shotRoot.GetChildren()) child.Free();
        _sweeps.Clear();

        entry["file"] = file;
        entry["problems"] = new JsonArray(problems.Select(p => (JsonNode?)p).ToArray());
        foreach (var p in problems) failed.Add($"{f.Id}: {p}");
        GD.Print(Inv($"[weaponshot] {f.Id} seqMs={seqMs:0} look={entry["expectLook"]} ") +
                 $"outcomes={entry["expectOutcomes"]!.ToJsonString()} bursts={bursts} carriers={carriers} " +
                 (problems.Count == 0 ? "ok" : "PROBLEMS " + string.Join("; ", problems)));
        return entry;
    }

    /// <summary>Every ImpactBurst and SweptAttack in the tree whose parent is not the frozen shot root.</summary>
    private void CollectStrays(Node n, List<string> strays)
    {
        foreach (var c in n.GetChildren())
        {
            if ((c is ImpactBurst || c is SweptAttack) && c.GetParent() != _shotRoot)
                strays.Add($"{c.GetType().Name} under {c.GetParent()?.Name}");
            CollectStrays(c, strays);
        }
    }

    /// <summary>
    /// The manifest entry for one PNG (spec 4.8): what was captured and what the reviewer should see in it.
    /// The expectations are derived from the same objects the frame drew from - the compiled carrier, the
    /// resolved row, the probe's outcomes - and, where the spec types a number (the grade rows' scale and
    /// ornament count, the arrow's streak), checked against it here, so a drifted number fails the run.
    /// </summary>
    private JsonObject ShotEntry(ShotFrame f, SweepSpec spec, SweepInstance inst, ContactEvent? hit, RigPlan? plan,
                                 double seqMs, int procsDrawn, int bursts, int carriers, WeaponFxConfig cfg,
                                 List<string> problems)
    {
        var r = f.Row;
        static double R(double v) => Math.Round(v, 4);
        var e = new JsonObject
        {
            ["id"] = f.Id,
            ["set"] = r.Set,
            ["row"] = r.Name,
            ["item"] = r.Item.Length > 0 ? r.Item : null,
            ["camera"] = f.Camera,
            ["u"] = f.U is { } fu ? fu : null,
            ["ms"] = R(inst.ElapsedMs),
            ["seqMs"] = seqMs,
            ["class"] = r.Strike.Class,
            ["rigKey"] = r.Id?.Key,
            ["expectLook"] = VisualTheme.Rows.Resolve(r.Look).Key,
            ["look"] = new JsonArray(r.Look.Select(t => (JsonNode?)t).ToArray()),
            ["lent"] = new JsonArray(r.Lent.Select(t => (JsonNode?)t).ToArray()),
            ["expectOutcomes"] = new JsonArray(r.Outcomes.Select(o => (JsonNode?)OutcomeWord(o)).ToArray()),
            ["target"] = f.TargetAt is { } ta
                ? new JsonObject { ["at"] = ta, ["hurtbox"] = DummyHurtboxRadius, ["drawnTop"] = DummyHeight }
                : null,
            ["contact"] = hit is null ? null : new JsonObject
            {
                ["u"] = R(hit.ContactParam), ["ms"] = R(inst.ElapsedMs),
                ["x"] = R(hit.HitPoint.X), ["y"] = R(hit.HitPoint.Y),
            },
            ["impactScale"] = R(r.ImpactScale),
            ["procsDrawn"] = procsDrawn,
            ["bursts"] = bursts,
            ["carriers"] = carriers,
            ["ornamentCount"] = plan?.Ornament.Count,
            ["rig"] = plan is null ? "none (an arrow is not a limb)" : plan.IsMiss ? "MISS" : plan.IsNone ? "NONE" : "drawn",
        };

        if (spec.Kind == SweepKind.Point)
        {
            // The arrow (spec D19): its streak is the last trailMs of its own travel, at its hit width.
            var streak = spec.Radius * cfg.PlayerArrowTrailMs / spec.DurationMs;
            var aspect = streak / (2.0 * spec.CarrierRadius);
            if (Math.Abs(streak - 1.80) > 0.005) problems.Add(Inv($"the arrow's streak is {streak:0.000} tiles, spec 7 says 1.80"));
            if (Math.Abs(aspect - 3.0) > 0.01) problems.Add(Inv($"the arrow's aspect is {aspect:0.000}, spec 7 says 3.0"));
            var tip = spec.Radius * inst.UNow;
            e["expectOuterReach"] = R(spec.Radius + spec.CarrierRadius);
            e["expectStreakTiles"] = R(streak);
            e["expectAspect"] = R(aspect);
            e["expectTipAt"] = R(tip);
            e["expectTailAt"] = R(Math.Max(0.0, tip - streak));
        }
        else
        {
            e["expectOuterReach"] = R(spec.Radius);
            e["expectArcDeg"] = R(spec.ArcDegrees);
        }

        if (r.ExpectImpactScale is { } wantScale)
        {
            e["expectImpactScale"] = wantScale;
            if (Math.Abs(r.ImpactScale - wantScale) > 0.0005)
                problems.Add(Inv($"WeaponGrade.For gives impact scale {r.ImpactScale:0.0000}, spec 4.8 says {wantScale:0.000}"));
        }
        if (r.ExpectOrnamentCount is { } wantCount)
        {
            e["expectOrnamentCount"] = wantCount;
            if (plan?.Ornament.Count != wantCount)
                problems.Add($"the rig sheds {plan?.Ornament.Count} ornaments, spec 4.8 says {wantCount}");
        }
        return e;
    }

    /// <summary>
    /// The stacking row's manifest block and its checks (spec 7; the stacking index of spec 4.4 item 6).
    ///
    /// <b>expectProcAnchors</b> states where each of the hit's procs must sit, from the SPEC's rule
    /// rather than from WeaponProcFx: in outcome order, up to maxOutcomesPerHit, a target proc at the
    /// drawn top plus lift x k (k counting this hit's target procs from 1), an attacker proc at the
    /// hands plus its lift. <b>procsAt</b> is where the bursts actually are, read off the frozen root's
    /// children (ImpactBurst.Play places its node at its anchor; the impact is played first, so every
    /// burst after the first is a proc, in the order WeaponProcFx played them). The two are compared, so
    /// a renderer that stopped stacking - every target proc at k = 1, one figure drawn over another -
    /// fails the run rather than being photographed as a stack. Restating the rule here is the point:
    /// a check that called WeaponProcFx's own arithmetic would agree with any change to it.
    ///
    /// It also fails a hit that stacks fewer than <paramref name="wantStack"/> target procs (an outcome
    /// drift would otherwise leave a frame of one proc labelled "stacking"), two target procs at one
    /// point (a lift of 0 in weapon-fx.json), an outcome with no row, and any proc not drawn. Whether
    /// the FIGURES overlap on screen is a reading of the PNG (their size is the burst's own sequence),
    /// which the section 7 reviewer makes; this pins only that they are played apart.
    /// </summary>
    private static JsonObject ShotStack(ShotRow r, int wantStack, Vector3 top, Vector3 hands,
                                        IReadOnlyList<Vector3> burstAt, int procsDrawn, bool hit,
                                        WeaponFxConfig cfg, List<string> problems)
    {
        static double R(double v) => Math.Round(v, 4);
        static JsonArray P(Vector3 v) => new(R(v.X), R(v.Y), R(v.Z));
        const float Tol = 1e-3f;

        var anchors = new JsonArray();
        var expected = new List<Vector3>();
        var targetAt = new List<Vector3>();
        var considered = Math.Min(r.Outcomes.Count, Math.Max(0, cfg.MaxOutcomesPerHit));
        for (var i = 0; i < considered; i++)
        {
            var o = r.Outcomes[i];
            if (!cfg.Outcomes.TryGetValue(o.Kind, out var row))
            {
                problems.Add($"weapon-fx.json has no outcomes.{o.Kind} row, so '{OutcomeWord(o)}' is not drawn");
                continue;
            }
            var onTarget = row.At != "attacker";
            var k = onTarget ? targetAt.Count + 1 : 0;
            var lift = onTarget ? row.Lift * k : row.Lift;
            var at = (onTarget ? top : hands) + Vector3.Up * (float)lift;
            if (onTarget) targetAt.Add(at);
            expected.Add(at);
            anchors.Add(new JsonObject
            {
                ["outcome"] = OutcomeWord(o),
                ["at"] = onTarget ? "target" : "attacker",
                ["k"] = onTarget ? k : null,
                ["lift"] = R(lift),
                ["expectAt"] = P(at),
            });
        }

        if (targetAt.Count < wantStack)
            problems.Add($"the stacking row's hit stacks {targetAt.Count} target proc(s) above the dummy, spec 7 asks for {wantStack}");
        for (var i = 1; i < targetAt.Count; i++)
            if (targetAt[i].DistanceTo(targetAt[i - 1]) <= Tol)
                problems.Add(Inv($"target procs {i} and {i + 1} are played at one point ({targetAt[i].Y:0.###} high)"));

        var procs = burstAt.Skip(1).ToList();
        if (!hit) problems.Add("the stacking row's swing never hit, so nothing was stacked");
        else if (procs.Count != expected.Count)
            problems.Add($"{procs.Count} proc burst(s) under the shot root, {expected.Count} expected");
        else
            for (var i = 0; i < procs.Count; i++)
                if (procs[i].DistanceTo(expected[i]) > Tol)
                    problems.Add(Inv($"proc {i + 1} ({anchors[i]!["outcome"]}) sits at ({procs[i].X:0.###}, {procs[i].Y:0.###}, {procs[i].Z:0.###}), ") +
                                 Inv($"the stacking rule puts it at ({expected[i].X:0.###}, {expected[i].Y:0.###}, {expected[i].Z:0.###})"));
        if (hit && procsDrawn != expected.Count)
            problems.Add($"{procsDrawn} of the stacking row's {expected.Count} procs drew");

        return new JsonObject
        {
            ["expectTargetStack"] = wantStack,
            ["expectProcAnchors"] = anchors,
            ["procsAt"] = new JsonArray(procs.Select(p => (JsonNode?)P(p)).ToArray()),
        };
    }

    /// <summary>
    /// The two spec 7 cameras. <b>top</b>: pitch -70 deg from behind the caster, so +X runs up the frame and
    /// reach reads straight off the ruler. <b>game</b>: the player camera's default pitch, -18.3 deg (body
    /// spec fact 24) at its third-person FOV 72, from behind and 30 deg to the caster's -Z side, 4.2 tiles out.
    /// Three choices, each made from a capture that could not be reviewed without it: the -Z side because a
    /// swing travelling the scene's way round (parity 1) meets the target on ITS -Z face (contact z = -0.48),
    /// which from the +Z side sits behind the dummy's box; 30 deg because the line from the camera to the
    /// blade then clears the caster's capsule (it passes x = 0 about 0.7 tiles off the axis); 4.2 tiles
    /// because from 6 the impact and its procs are a few pixels each, and spec 7 asks the reviewer to tell
    /// the procs apart from the impact and from each other.
    /// </summary>
    private void PlaceShotCamera(string camera, bool arrow)
    {
        Vector3 look, dir;
        float dist;
        if (camera == "top")
        {
            look = new Vector3(arrow ? 5.5f : 2.0f, 0f, 0f);
            var p = Mathf.DegToRad(70f);
            dir = new Vector3(-Mathf.Cos(p), Mathf.Sin(p), 0f);
            dist = arrow ? 18f : 8f;
            _cam.Fov = 40f;
        }
        else
        {
            look = new Vector3(arrow ? 4.5f : 1.4f, 0.9f, 0f);
            var p = Mathf.DegToRad(18.3f);
            var y = Mathf.DegToRad(30f);
            dir = new Vector3(-Mathf.Cos(p) * Mathf.Cos(y), Mathf.Sin(p), -Mathf.Cos(p) * Mathf.Sin(y));
            dist = arrow ? 9f : 4.2f;
            _cam.Fov = 72f;
        }
        _cam.Position = look + dir * dist;
        _cam.LookAt(look, Vector3.Up);
    }

    // =============================================================================================
    // input
    // =============================================================================================

    public override void _UnhandledInput(InputEvent e)
    {
        // The plant scenario is scripted end to end; a key that started an attack would tick a second
        // body into its counter window.
        if (_plants is not null)
        {
            if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape }) GetTree().Quit();
            return;
        }
        // A capture run is scripted too: a stray key would start an attack into the frozen shot root's
        // stage, and a drag would move the camera between a shot's setup and its save.
        if (_shotDir.Length > 0) return;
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
                case Key.P: PlaySpecies(); break;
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
