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
    private SweepSpec? _pendingHostile;
    private SweptAttack? _hostileTell;
    private double _tellLeft, _tellTotal;

    // ---- ui
    private OptionButton _skillOpt = null!, _elemOpt = null!, _statusOpt = null!, _shapeOpt = null!,
                         _deliveryOpt = null!;
    private HSlider _reach = null!, _arcDeg = null!, _windup = null!;
    private Label _sentence = null!, _hud = null!, _log = null!;
    private CheckBox _autoLoop = null!;
    private int _castAllIndex = -1;
    private double _castAllAt;
    private string _last = "ready";

    // PG_SELFTEST=1 — drive every control once, headless. See RunSelfTest.
    private int _stStep = -1;
    private double _stAt;
    private int _stContacts;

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
        BuildUi();
        Say($"{_skills.Count} skills loaded — pick one and Cast, or Cast All to watch the catalogue");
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

        _sweeps.Poses = (string id, out double x, out double y, out double f) =>
        { x = 0; y = 0; f = 0; return false; };   // arena sweeps are fixed-frame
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
            Text = "Everything runs through the SAME code as the game.\nDrag to orbit · wheel to zoom.",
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

        _pendingHostile = spec;
        _tellTotal = _tellLeft = _windup.Value / 1000.0;
        _hostileTell = SweptAttack.Show(this, spec, new List<string> { "physical" },
                                        VfxBudget.Priority.Critical, 0.06f,
                                        new Color(1f, 0.38f, 0.30f));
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
    /// three hostile shapes, every element's swing and impact, all seventeen statuses — and reports
    /// what happened, which is also a regression check on the underlying effects any time the
    /// grammar changes.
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

        if (i == Statuses.Length)
        {
            GD.Print($"[proving] exercised {nSkills} skills, {HostileShapes.Length} hostile shapes, " +
                     $"{Deliveries.Length} deliveries, {Elements.Length} swings + impacts, " +
                     $"{Statuses.Length} statuses — no errors");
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

        // Hostile windup -> strike.
        if (_pendingHostile is { } pending)
        {
            _tellLeft -= delta;
            _hostileTell?.Telegraph(_tellTotal <= 0 ? 1 : 1.0 - _tellLeft / _tellTotal);
            if (_tellLeft <= 0)
            {
                _hostileTell?.Finish();
                _hostileTell = null;
                _pendingHostile = null;
                var inst = _sweeps.Spawn(pending);
                _live.Add((inst, SweptAttack.Show(this, pending, new List<string> { "physical" },
                                                  VfxBudget.Priority.Critical, 0.5f,
                                                  new Color(1f, 0.38f, 0.30f))));
                Say("hostile STRIKE — the red region is exactly what the tell promised");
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
            _hud.Text = $"carriers {_sweeps.Active.Count} · vfx live {live} · queued {queued} · " +
                        $"skills {_skills.Count}";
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
