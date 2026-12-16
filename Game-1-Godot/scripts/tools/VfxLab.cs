using Godot;
using System;
using System.Collections.Generic;

namespace Game1.Godot;

/// <summary>
/// VFX LAB — a standalone prototyping stage for the Modular Visual System, deliberately OUTSIDE the
/// game so the assembly and the normally-invisible backend are surfaced for inspection.
///
/// LEFT PANEL — transient 2D-style effects (the real SkillVfx primitives): fire one, see its anchor
/// field as gizmos, accrete sparks AT / ALONG / OVER with live modulation, trip the VfxBudget.
///
/// RIGHT PANEL — 3D ASSEMBLY: generators are true 3D scaffolds (tube-rendered curves) that can be
/// DEFORMED (bow / wave / twist / tilt — anchors follow), ECHOED under a transform sequence (rotation
/// lifts a 2D ring into a 3D atom; offset → petals; stride → helix), and RECURSED (a decorator is a
/// full sub-assembly with its own anchors). Structures persist so you can orbit and inspect them;
/// electrons orbit live. Presets: Atom · Flower · Helix · Curved beam · Fractal ring.
///
/// Run: python launch.py --scene VfxLab   (drag-left orbits, wheel zooms)
/// </summary>
public partial class VfxLab : Node3D
{
    private static readonly string[] GenNames = { "Circle", "Beam", "Wedge", "Burst" };
    private static readonly string[] ElemNames =
        { "fire", "ice", "lightning", "poison", "arcane", "shadow", "holy", "chaos", "physical" };

    private const float TubeRadius = 0.04f;
    private const int MaxGizmos = 240;

    // ---- camera
    private Camera3D _cam = null!;
    private float _yaw = 0.7f, _pitch = 0.5f, _dist = 9f;
    private readonly Vector3 _target = new(0, 1, 0);

    private SkillVfx _vfx = null!;
    private Node3D _stage = null!;       // transient effects + their gizmos
    private Node3D _structure = null!;   // persistent 3D assembly

    // ---- transient panel
    private OptionButton _genOpt = null!, _elemOpt = null!;
    private HSlider _size = null!, _count = null!, _speed = null!, _intensity = null!;
    private CheckBox _showAnchors = null!;
    private Label _sentence = null!, _hud = null!;

    // ---- 3D assembly
    private readonly AssemblyModel _m = new();
    private bool _syncing;
    private Label _tree = null!, _stats = null!;
    private CheckBox _animate = null!;
    private readonly List<(Orbiter o, Node3D node)> _orbiters = new();
    private double _time;
    private readonly Dictionary<HSlider, (Label lab, string name)> _sliderLabels = new();

    private OptionButton _aGen = null!, _aAxis = null!, _aMode = null!, _aAnchor = null!, _aChild = null!, _aColour = null!;
    private HSlider _aSize = null!, _aBow = null!, _aWaveAmp = null!, _aWaveFreq = null!, _aTwist = null!, _aTilt = null!,
                    _aEchoCount = null!, _aEchoStep = null!, _aEchoOffset = null!, _aEchoStride = null!, _aEchoScale = null!,
                    _aEchoTime = null!, _aBindCount = null!, _aChildScale = null!, _aOrbitSpeed = null!, _aDepth = null!,
                    _aIntensity = null!;
    private CheckBox _aBindOn = null!, _aOrbit = null!, _aNucleus = null!, _aTip = null!;

    public override void _Ready()
    {
        BuildWorld();
        BuildTransientPanel();
        BuildAssemblyPanel();
        UpdateCam();
    }

    public override void _Process(double delta)
    {
        var (live, frame, q) = VfxBudget.Snapshot();
        var (c, k, s) = VfxBudget.ScopeSnapshot();
        _hud.Text = $"VfxBudget arbiter\n live {live}   frame {frame}   spill {q}\n scope  combat {c}  craft {k}  screen {s}";

        if (_animate.ButtonPressed)
        {
            _time += delta;
            foreach (var (o, node) in _orbiters)
            {
                var t = o.Phase + (float)(_time * o.Speed);
                if (!o.Path.Closed)
                {
                    var u = t - 2f * Mathf.Floor(t * 0.5f);   // ping-pong on open paths
                    t = u < 1f ? u : 2f - u;
                }
                node.Position = o.Path.Sample(t);
            }
        }
    }

    // ======================================================================================
    // world / camera
    // ======================================================================================

    private void BuildWorld()
    {
        AddChild(new WorldEnvironment
        {
            Environment = new global::Godot.Environment
            {
                BackgroundMode = global::Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.05f, 0.06f, 0.08f),
                AmbientLightColor = new Color(0.5f, 0.55f, 0.6f),
                AmbientLightSource = global::Godot.Environment.AmbientSource.Color,
                AmbientLightEnergy = 0.6f,
            },
        });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, -40, 0) });
        AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(40, 40) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.11f, 0.12f, 0.14f) },
        });
        for (var i = -1; i <= 1; i += 2)
        {
            var bar = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(20, 0.02f, 0.04f) },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.22f, 0.26f) },
                Position = new Vector3(0, 0.01f, 0),
            };
            if (i < 0) bar.RotationDegrees = new Vector3(0, 90, 0);
            AddChild(bar);
        }

        _cam = new Camera3D();
        AddChild(_cam);
        _vfx = new SkillVfx();
        AddChild(_vfx);
        _stage = new Node3D();
        AddChild(_stage);
        _structure = new Node3D { Position = new Vector3(0, 1.2f, 0) };
        AddChild(_structure);
    }

    private void UpdateCam()
    {
        var off = new Vector3(
            Mathf.Cos(_pitch) * Mathf.Sin(_yaw),
            Mathf.Sin(_pitch),
            Mathf.Cos(_pitch) * Mathf.Cos(_yaw)) * _dist;
        _cam.Position = _target + off;
        _cam.LookAt(_target, Vector3.Up);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion mm && Input.IsMouseButtonPressed(MouseButton.Left))
        {
            _yaw -= mm.Relative.X * 0.01f;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * 0.01f, -0.4f, 1.5f);
            UpdateCam();
        }
        else if (e is InputEventMouseButton mb && mb.Pressed)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) _dist = Mathf.Max(2.5f, _dist - 0.6f);
            else if (mb.ButtonIndex == MouseButton.WheelDown) _dist = Mathf.Min(30f, _dist + 0.6f);
            UpdateCam();
        }
    }

    // ======================================================================================
    // UI helpers
    // ======================================================================================

    private HSlider AddSlider(VBoxContainer col, string name, float min, float max, float val, float step, Action<double> onChange)
    {
        var lab = new Label { Text = $"{name}: {val:0.00}" };
        col.AddChild(lab);
        var s = new HSlider { MinValue = min, MaxValue = max, Value = val, Step = step, CustomMinimumSize = new Vector2(270, 0) };
        col.AddChild(s);
        _sliderLabels[s] = (lab, name);
        s.ValueChanged += v =>
        {
            lab.Text = $"{name}: {v:0.00}";
            if (!_syncing) onChange(v);
        };
        return s;
    }

    private OptionButton AddOption(VBoxContainer col, string name, string[] items, int selected, Action<int> onChange)
    {
        col.AddChild(new Label { Text = name });
        var o = new OptionButton();
        foreach (var it in items) o.AddItem(it);
        o.Selected = selected;
        o.ItemSelected += idx => { if (!_syncing) onChange((int)idx); };
        col.AddChild(o);
        return o;
    }

    private CheckBox AddCheck(VBoxContainer col, string text, bool val, Action<bool> onChange)
    {
        var c = new CheckBox { Text = text, ButtonPressed = val };
        c.Toggled += on => { if (!_syncing) onChange(on); };
        col.AddChild(c);
        return c;
    }

    private static Button AddButton(VBoxContainer col, string text, Action onPressed)
    {
        var b = new Button { Text = text };
        b.Pressed += onPressed;
        col.AddChild(b);
        return b;
    }

    private static Label Header(VBoxContainer col, string text)
    {
        var l = new Label { Text = text, Modulate = new Color(1f, 0.85f, 0.4f) };
        col.AddChild(l);
        return l;
    }

    // ======================================================================================
    // LEFT — transient effects (kept from v1)
    // ======================================================================================

    private void BuildTransientPanel()
    {
        var layer = new CanvasLayer();
        AddChild(layer);

        var panel = new PanelContainer { Position = new Vector2(16, 16), CustomMinimumSize = new Vector2(260, 0) };
        layer.AddChild(panel);
        var col = new VBoxContainer();
        panel.AddChild(col);

        Header(col, "VFX LAB — transient effects");
        _genOpt = AddOption(col, "Generator", GenNames, 0, _ => { });
        _elemOpt = AddOption(col, "Element (colour source)", ElemNames, 0, _ => { });
        _size = AddSlider(col, "Size", 0.3f, 4f, 1.6f, 0.1f, _ => { });
        _count = AddSlider(col, "Decorator count", 0, 24, 8, 1, _ => { });
        _speed = AddSlider(col, "Speed", 0.3f, 2f, 1f, 0.1f, _ => { });
        _intensity = AddSlider(col, "Intensity", 0.2f, 1.5f, 0.9f, 0.05f, _ => { });
        _showAnchors = AddCheck(col, "Show anchor field", true, _ => { });
        AddButton(col, "Fire  (assemble + play)", Fire);
        AddButton(col, "Stress ×60  (trip the budget)", Stress);
        AddButton(col, "Clear effects", () => { foreach (var c in _stage.GetChildren()) c.QueueFree(); });
        _sentence = new Label { Text = "sentence: (fire something)", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(240, 0) };
        col.AddChild(_sentence);
        col.AddChild(new Label { Text = "drag-left orbit · wheel zoom", Modulate = new Color(1, 1, 1, 0.5f) });

        var hudPanel = new PanelContainer { AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -330, OffsetTop = 16, OffsetRight = -16 };
        layer.AddChild(hudPanel);
        _hud = new Label { Text = "VfxBudget" };
        hudPanel.AddChild(_hud);
    }

    private void Fire()
    {
        var size = (float)_size.Value;
        var count = (int)_count.Value;
        var speed = (float)_speed.Value;
        var intensity = (float)_intensity.Value;
        var elem = ElemNames[Mathf.Max(0, _elemOpt.Selected)];
        var col = SkillVfx.ColorFor(new[] { elem });

        AnchorField field;
        string genDesc;
        switch (_genOpt.Selected)
        {
            case 1:
                var from = new Vector3(-size * 1.5f, 1f, 0);
                var to = new Vector3(size * 1.5f, 1f, 0);
                _vfx.Beam(from, to, col);
                field = VisualAssembly.ForBeam(from, to);
                genDesc = $"beam[len={from.DistanceTo(to):0.0}]";
                break;
            case 2:
                _vfx.Wedge(Vector3.Zero, 0, 0.6f, size * 1.5f, col);
                field = VisualAssembly.ForWedge(Vector3.Zero, 0, 0.6f, size * 1.5f);
                genDesc = $"wedge[range={size * 1.5f:0.0}]";
                break;
            case 3:
                _vfx.Burst(Vector3.Zero, col);
                field = VisualAssembly.ForBurst(Vector3.Zero);
                genDesc = "burst";
                break;
            default:
                _vfx.Circle(Vector3.Zero, size, col);
                field = VisualAssembly.ForCircle(Vector3.Zero, size);
                genDesc = $"circle[size={size:0.0}]";
                break;
        }

        if (_showAnchors.ButtonPressed) DrawGizmos(field);
        var deco = BindDecorators(field, count, col, size * 0.22f, speed, intensity);
        _sentence.Text = $"sentence:\n{genDesc}[colour={elem}]\n· {deco}";
    }

    private string BindDecorators(AnchorField field, int count, Color col, float decoSize, float speed, float intensity)
    {
        if (count <= 0) return "(no decorators)";
        if (field.Paths.Count > 0)
        {
            var path = field.Paths[0];
            var tip = field.Points.Count > 0 ? field.Points[^1] : new AnchorPoint { Name = "TIP", P = path.Sample(1f) };
            var counts = VfxBudget.AllocateAcrossAnchors(count, new[] { 3, 1 });
            for (var i = 0; i < counts[0]; i++)
            {
                var t = counts[0] == 1 ? 0.5f : (float)i / (counts[0] - 1);
                SpawnSpark(path.Sample(t), col, decoSize, speed, intensity);
            }
            for (var i = 0; i < counts[1]; i++) SpawnSpark(tip.P, col, decoSize * 1.3f, speed, intensity);
            return $"spark×{counts[0]} @{path.Name}(ALONG) · spark×{counts[1]} @{tip.Name}(AT)";
        }
        var center = field.Points.Count > 0 ? field.Points[0].P : new Vector3(0, 0.9f, 0);
        for (var i = 0; i < count; i++)
        {
            var a = Mathf.Tau * i / Mathf.Max(1, count);
            SpawnSpark(center + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * 0.6f, col, decoSize, speed, intensity);
        }
        return $"spark×{count} @CENTER(OVER)";
    }

    private void SpawnSpark(Vector3 pos, Color col, float size, float speed, float intensity)
    {
        if (!VfxBudget.TryReserve(1, VfxBudget.Priority.Ambient)) return;
        var mat = GlowMat(col, Mathf.Clamp(intensity, 0.1f, 1f));
        var mesh = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = Mathf.Max(0.03f, size), Height = Mathf.Max(0.06f, size * 2) },
            MaterialOverride = mat, Position = pos, Scale = Vector3.One * 0.2f,
        };
        _stage.AddChild(mesh);
        mesh.TreeExiting += () => VfxBudget.Release(1);
        var life = 0.6f / Mathf.Max(0.2f, speed);
        var tw = CreateTween();
        tw.TweenProperty(mesh, "scale", Vector3.One, life).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.Parallel().TweenProperty(mat, "albedo_color:a", 0f, life).SetEase(Tween.EaseType.In);
        tw.TweenCallback(Callable.From(mesh.QueueFree));
    }

    private void Stress()
    {
        for (var i = 0; i < 60; i++)
        {
            var a = Mathf.Tau * i / 60f;
            SpawnSpark(new Vector3(Mathf.Cos(a), 1f, Mathf.Sin(a)) * 2.2f, new Color(1f, 0.6f, 0.2f), 0.16f, 1f, 0.9f);
        }
    }

    private void DrawGizmos(AnchorField f)
    {
        foreach (var p in f.Points) AddFadingGizmo(p.P, new Color(1f, 0.9f, 0.2f), 0.12f);
        foreach (var path in f.Paths)
            for (var i = 0; i <= 16; i++) AddFadingGizmo(path.Sample(i / 16f), new Color(0.3f, 0.85f, 1f), 0.05f);
        foreach (var s in f.Surfaces)
        {
            var mat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = new Color(1f, 0.3f, 0.9f, 0.14f),
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };
            var m = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = s.Radius, BottomRadius = s.Radius, Height = 0.02f },
                MaterialOverride = mat, Position = s.Center,
            };
            _stage.AddChild(m);
            FadeAndFree(m, mat);
        }
    }

    private void AddFadingGizmo(Vector3 pos, Color color, float radius)
    {
        var mat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = color };
        var m = new MeshInstance3D
        { Mesh = new SphereMesh { Radius = radius, Height = radius * 2 }, MaterialOverride = mat, Position = pos };
        _stage.AddChild(m);
        FadeAndFree(m, mat);
    }

    private void FadeAndFree(Node3D node, StandardMaterial3D mat)
    {
        var tw = CreateTween();
        tw.TweenInterval(2.4f);
        tw.TweenProperty(mat, "albedo_color:a", 0f, 0.5f);
        tw.TweenCallback(Callable.From(node.QueueFree));
    }

    // ======================================================================================
    // RIGHT — 3D assembly (deform · echo · recurse)
    // ======================================================================================

    private void BuildAssemblyPanel()
    {
        var layer = new CanvasLayer();
        AddChild(layer);

        var scroll = new ScrollContainer
        {
            AnchorLeft = 1, AnchorRight = 1, AnchorTop = 0, AnchorBottom = 1,
            OffsetLeft = -330, OffsetRight = -16, OffsetTop = 100, OffsetBottom = -16,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        layer.AddChild(scroll);
        var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(panel);
        var col = new VBoxContainer();
        panel.AddChild(col);

        Header(col, "3D ASSEMBLY — deform · echo · recurse");

        // presets
        var presets = new HBoxContainer();
        col.AddChild(presets);
        foreach (var (name, make) in new (string, Func<AssemblyModel>)[]
                 {
                     ("Atom", AssemblyModel.Atom), ("Flower", AssemblyModel.Flower), ("Helix", AssemblyModel.Helix),
                     ("Bowed beam", AssemblyModel.CurvedBeam), ("Fractal", AssemblyModel.FractalRing),
                 })
        {
            var b = new Button { Text = name };
            var mk = make;
            b.Pressed += () => ApplyPreset(mk());
            presets.AddChild(b);
        }

        Header(col, "Generator");
        _aGen = AddOption(col, "Kind", AssemblyModel.GenNames, _m.Gen, v => _m.Gen = v);
        _aSize = AddSlider(col, "Size", 0.3f, 3f, _m.Size, 0.05f, v => _m.Size = (float)v);
        _aColour = AddOption(col, "Colour", ElemNames, _m.Colour, v => _m.Colour = v);
        _aIntensity = AddSlider(col, "Intensity", 0.2f, 1.5f, _m.Intensity, 0.05f, v => _m.Intensity = (float)v);

        Header(col, "Deform  (anchors follow)");
        _aBow = AddSlider(col, "Bow", -2f, 2f, _m.Bow, 0.05f, v => _m.Bow = (float)v);
        _aWaveAmp = AddSlider(col, "Wave amp", 0f, 1f, _m.WaveAmp, 0.02f, v => _m.WaveAmp = (float)v);
        _aWaveFreq = AddSlider(col, "Wave freq", 1f, 8f, _m.WaveFreq, 1f, v => _m.WaveFreq = (float)v);
        _aTwist = AddSlider(col, "Twist °", 0f, 360f, _m.Twist, 5f, v => _m.Twist = (float)v);
        _aTilt = AddSlider(col, "Tilt ° (stand up)", 0f, 180f, _m.Tilt, 5f, v => _m.Tilt = (float)v);

        Header(col, "Echo  (repeat under a transform)");
        _aEchoCount = AddSlider(col, "Copies", 1, 12, _m.EchoCount, 1, v => _m.EchoCount = (int)v);
        _aAxis = AddOption(col, "Axis", AssemblyModel.AxisNames, _m.EchoAxis, v => _m.EchoAxis = v);
        _aEchoStep = AddSlider(col, "Step °", 0f, 180f, _m.EchoStep, 5f, v => _m.EchoStep = (float)v);
        _aEchoOffset = AddSlider(col, "Offset (radial → petals)", 0f, 2.5f, _m.EchoOffset, 0.05f, v => _m.EchoOffset = (float)v);
        _aEchoStride = AddSlider(col, "Stride (rise → helix)", 0f, 1f, _m.EchoStride, 0.02f, v => _m.EchoStride = (float)v);
        _aEchoScale = AddSlider(col, "Scale step", 0.5f, 1.3f, _m.EchoScale, 0.01f, v => _m.EchoScale = (float)v);
        _aEchoTime = AddSlider(col, "Time step (stagger)", 0f, 0.6f, _m.EchoTime, 0.02f, v => _m.EchoTime = (float)v);

        Header(col, "Bind  (accrete a sub-assembly)");
        _aBindOn = AddCheck(col, "Bind enabled", _m.BindOn, v => _m.BindOn = v);
        _aMode = AddOption(col, "Mode", AssemblyModel.BindModeNames, _m.BindMode, v => _m.BindMode = v);
        _aAnchor = AddOption(col, "Anchor", AssemblyModel.AnchorNames, _m.Anchor, v => _m.Anchor = v);
        _aBindCount = AddSlider(col, "Count", 1, 24, _m.BindCount, 1, v => _m.BindCount = (int)v);
        _aChild = AddOption(col, "Child", AssemblyModel.ChildNames, _m.Child, v => _m.Child = v);
        _aChildScale = AddSlider(col, "Child scale", 0.05f, 0.8f, _m.ChildScale, 0.01f, v => _m.ChildScale = (float)v);
        _aDepth = AddSlider(col, "Recursion depth", 1, 3, _m.Depth, 1, v => _m.Depth = (int)v);
        _aOrbit = AddCheck(col, "Orbit (live, ALONG only)", _m.Orbit, v => _m.Orbit = v);
        _aOrbitSpeed = AddSlider(col, "Orbit speed (laps/s)", 0.05f, 1.5f, _m.OrbitSpeed, 0.05f, v => _m.OrbitSpeed = (float)v);
        _aNucleus = AddCheck(col, "Nucleus (point AT CENTER)", _m.Nucleus, v => _m.Nucleus = v);
        _aTip = AddCheck(col, "Cap (point AT TIP)", _m.Tip, v => _m.Tip = v);

        Header(col, "Build");
        _animate = AddCheck(col, "Animate orbiters", true, _ => { });
        AddButton(col, "ASSEMBLE  (build the 3D structure)", Assemble);
        AddButton(col, "Clear structure", ClearStructure);
        _stats = new Label { Text = "" };
        col.AddChild(_stats);
        _tree = new Label
        {
            Text = "tree: (assemble something)",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(290, 0),
        };
        col.AddChild(_tree);
    }

    private void ApplyPreset(AssemblyModel preset)
    {
        _m.CopyFrom(preset);
        SyncUiFromModel();
        Assemble();
    }

    private void SyncUiFromModel()
    {
        _syncing = true;
        _aGen.Selected = _m.Gen; _aSize.Value = _m.Size; _aColour.Selected = _m.Colour; _aIntensity.Value = _m.Intensity;
        _aBow.Value = _m.Bow; _aWaveAmp.Value = _m.WaveAmp; _aWaveFreq.Value = _m.WaveFreq; _aTwist.Value = _m.Twist; _aTilt.Value = _m.Tilt;
        _aEchoCount.Value = _m.EchoCount; _aAxis.Selected = _m.EchoAxis; _aEchoStep.Value = _m.EchoStep;
        _aEchoOffset.Value = _m.EchoOffset; _aEchoStride.Value = _m.EchoStride; _aEchoScale.Value = _m.EchoScale; _aEchoTime.Value = _m.EchoTime;
        _aBindOn.ButtonPressed = _m.BindOn; _aMode.Selected = _m.BindMode; _aAnchor.Selected = _m.Anchor; _aBindCount.Value = _m.BindCount;
        _aChild.Selected = _m.Child; _aChildScale.Value = _m.ChildScale; _aDepth.Value = _m.Depth;
        _aOrbit.ButtonPressed = _m.Orbit; _aOrbitSpeed.Value = _m.OrbitSpeed; _aNucleus.ButtonPressed = _m.Nucleus; _aTip.ButtonPressed = _m.Tip;
        foreach (var (s, (lab, name)) in _sliderLabels) lab.Text = $"{name}: {s.Value:0.00}";
        _syncing = false;
    }

    private void Assemble()
    {
        ClearStructure();
        var spec = _m.ToSpec();
        var scaffold = Assembler.Build(spec, out var st);
        RenderStructure(scaffold, spec.Intensity);
        if (_showAnchors.ButtonPressed) DrawStructureGizmos(scaffold);
        _tree.Text = "tree:\n" + spec.Describe();
        _stats.Text = $"curves {st.Curves} · points {st.Points} · orbiters {st.Orbiters}" +
                      (st.Truncated > 0 ? $"  ·  TRUNCATED ×{st.Truncated} (caps)" : "");
        _time = 0;
    }

    private void ClearStructure()
    {
        foreach (var c in _structure.GetChildren()) c.QueueFree();
        _orbiters.Clear();
    }

    private void RenderStructure(Scaffold s, float intensity)
    {
        // one merged tube mesh per echo copy (≤12 meshes) so per-copy stagger can animate
        var groups = new Dictionary<int, List<PolyCurve>>();
        foreach (var c in s.Curves)
        {
            if (!groups.TryGetValue(c.EchoIndex, out var l)) groups[c.EchoIndex] = l = new List<PolyCurve>();
            l.Add(c);
        }
        var alpha = Mathf.Clamp(intensity, 0.05f, 1f);
        foreach (var (_, curves) in groups)
        {
            if (!VfxBudget.TryReserve(1, VfxBudget.Priority.BodyDetail)) continue;
            var mat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                VertexColorUseAsAlbedo = true,
                AlbedoColor = new Color(1, 1, 1, 0f),
            };
            var mi = new MeshInstance3D { Mesh = TubeMesh.Build(curves, TubeRadius), MaterialOverride = mat };
            _structure.AddChild(mi);
            mi.TreeExiting += () => VfxBudget.Release(1);

            var tw = CreateTween();
            var delay = curves[0].Phase;
            if (delay > 0f) tw.TweenInterval(delay);
            tw.TweenProperty(mat, "albedo_color:a", alpha, 0.35f);
        }

        foreach (var p in s.Points)
        {
            if (!VfxBudget.TryReserve(1, VfxBudget.Priority.BodyDetail)) break;
            var node = GlowSphere(p.P, p.Radius, p.Color, alpha);
            _structure.AddChild(node);
            node.TreeExiting += () => VfxBudget.Release(1);
        }

        foreach (var o in s.Orbiters)
        {
            if (!VfxBudget.TryReserve(1, VfxBudget.Priority.BodyDetail)) break;
            var node = GlowSphere(o.Path.Sample(o.Phase), o.Size, o.Color, Mathf.Min(1f, alpha + 0.2f));
            _structure.AddChild(node);
            node.TreeExiting += () => VfxBudget.Release(1);
            _orbiters.Add((o, node));
        }
    }

    /// <summary>Persistent gizmos of the assembled scaffold's DERIVED field — the surfaced backend.</summary>
    private void DrawStructureGizmos(Scaffold s)
    {
        var n = 0;
        var f = s.Field();
        foreach (var p in f.Points)
        {
            if (n++ > MaxGizmos) return;
            if (p.Name is "CENTER" or "TIP" or "ORIGIN" or "APEX")
                _structure.AddChild(GlowSphere(p.P, 0.06f, new Color(1f, 0.9f, 0.2f), 1f));
        }
        foreach (var c in s.Curves)
        {
            if (c.Depth > 0) continue;   // only the root level, or it becomes noise
            for (var i = 0; i < 10; i++)
            {
                if (n++ > MaxGizmos) return;
                _structure.AddChild(GlowSphere(c.Sample(i / 10f), 0.03f, new Color(0.3f, 0.85f, 1f), 1f));
            }
        }
    }

    private static StandardMaterial3D GlowMat(Color c, float alpha) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        BlendMode = BaseMaterial3D.BlendModeEnum.Add,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        AlbedoColor = new Color(c, alpha),
    };

    private static MeshInstance3D GlowSphere(Vector3 pos, float r, Color c, float alpha) => new()
    {
        Mesh = new SphereMesh { Radius = Mathf.Max(0.02f, r), Height = Mathf.Max(0.04f, r * 2) },
        MaterialOverride = GlowMat(c, alpha),
        Position = pos,
    };
}

/// <summary>
/// The Lab's editable model of one assembly. Expressive enough to reproduce every preset exactly, and
/// to compile into a VisualSpec TREE (the bind nests <see cref="Depth"/> times; the deepest level is
/// always a point so recursion terminates in sparks).
/// </summary>
public sealed class AssemblyModel
{
    public static readonly string[] GenNames = { "Circle", "Beam", "Arc", "Point" };
    public static readonly string[] AxisNames = { "X", "Y", "Z" };
    public static readonly string[] BindModeNames = { "AT", "ALONG", "OVER" };
    public static readonly string[] AnchorNames = { "RIM", "SPINE", "ARC-EDGE", "CENTER", "TIP", "ORIGIN", "APEX", "SURFACE", "*" };
    public static readonly string[] ChildNames = { "Point", "Circle", "Beam" };
    private static readonly string[] Colours =
        { "fire", "ice", "lightning", "poison", "arcane", "shadow", "holy", "chaos", "physical" };

    public int Gen; public float Size = 1.5f;
    public float Bow, WaveAmp, WaveFreq = 2f, Twist, Tilt;
    public int EchoCount = 1; public int EchoAxis = 1; public float EchoStep = 60f, EchoOffset, EchoStride, EchoScale = 1f, EchoTime;
    public bool BindOn = true; public int BindMode = 1; public int Anchor; public int BindCount = 6; public int Child;
    public float ChildScale = 0.25f; public bool Orbit; public float OrbitSpeed = 0.3f; public int Depth = 1;
    public bool Nucleus, Tip; public int Colour = 4; public float Intensity = 0.9f;

    public void CopyFrom(AssemblyModel o)
    {
        Gen = o.Gen; Size = o.Size; Bow = o.Bow; WaveAmp = o.WaveAmp; WaveFreq = o.WaveFreq; Twist = o.Twist; Tilt = o.Tilt;
        EchoCount = o.EchoCount; EchoAxis = o.EchoAxis; EchoStep = o.EchoStep; EchoOffset = o.EchoOffset; EchoStride = o.EchoStride;
        EchoScale = o.EchoScale; EchoTime = o.EchoTime; BindOn = o.BindOn; BindMode = o.BindMode; Anchor = o.Anchor;
        BindCount = o.BindCount; Child = o.Child; ChildScale = o.ChildScale; Orbit = o.Orbit; OrbitSpeed = o.OrbitSpeed;
        Depth = o.Depth; Nucleus = o.Nucleus; Tip = o.Tip; Colour = o.Colour; Intensity = o.Intensity;
    }

    public VisualSpec ToSpec()
    {
        var colour = Colours[Mathf.Clamp(Colour, 0, Colours.Length - 1)];
        var root = new VisualSpec
        {
            Gen = (GenKind)Gen, Size = Size, Bow = Bow, WaveAmp = WaveAmp, WaveFreq = WaveFreq, TwistDeg = Twist, TiltDeg = Tilt,
            EchoCount = EchoCount, EchoAxis = EchoAxis == 0 ? Vector3.Right : EchoAxis == 2 ? Vector3.Back : Vector3.Up,
            EchoStepDeg = EchoStep, EchoOffset = new Vector3(EchoOffset, 0, 0), EchoStride = new Vector3(0, EchoStride, 0),
            EchoScaleStep = EchoScale, EchoTimeStep = EchoTime, Colour = colour, Intensity = Intensity,
        };
        if (BindOn) root.Binds.Add(MakeBind(Depth, colour));
        if (Nucleus)
            root.Binds.Add(new BindSpec { Mode = global::Game1.Godot.BindMode.At, Anchor = "CENTER", Scale = 0.45f,
                                          Child = new VisualSpec { Gen = GenKind.Point, Size = 1f, Colour = "holy" } });
        if (Tip)
            root.Binds.Add(new BindSpec { Mode = global::Game1.Godot.BindMode.At, Anchor = "TIP", Scale = 0.4f,
                                          Child = new VisualSpec { Gen = GenKind.Point, Size = 1f, Colour = colour } });
        return root;
    }

    private BindSpec MakeBind(int levels, string colour)
    {
        var mode = (global::Game1.Godot.BindMode)BindMode;
        var b = new BindSpec
        {
            Mode = mode, Anchor = AnchorNames[Mathf.Clamp(Anchor, 0, AnchorNames.Length - 1)], Count = BindCount,
            Scale = ChildScale, Orbit = Orbit && mode == global::Game1.Godot.BindMode.Along, OrbitSpeed = OrbitSpeed,
        };
        var leaf = levels <= 1 || Child == 0 || b.Orbit;
        if (leaf)
        {
            // deeper leaves inherit a tiny cumulative scale, so grow the point so sparks stay legible
            var absoluteLevel = Depth - levels + 1;
            b.Child = new VisualSpec { Gen = GenKind.Point, Size = 1f + 0.8f * (absoluteLevel - 1), Colour = colour };
        }
        else
        {
            b.Child = new VisualSpec { Gen = Child == 1 ? GenKind.Circle : GenKind.Beam, Size = 1.5f, Colour = colour };
            b.Child.Binds.Add(MakeBind(levels - 1, colour));
        }
        return b;
    }

    // ---- presets (all expressible in the UI, so you can tweak them live)

    /// <summary>Ground ring stood up (tilt 90°) → echoed about Y by 60° ×3 → three orbital rings as a 3D cage.
    /// Electrons orbit each ring with a per-ring phase; a nucleus sits at CENTER.</summary>
    public static AssemblyModel Atom() => new()
    {
        Gen = 0, Size = 1.6f, Tilt = 90f, EchoCount = 3, EchoAxis = 1, EchoStep = 60f, EchoTime = 0.33f,
        BindOn = true, BindMode = 1, Anchor = 0, BindCount = 2, Child = 0, ChildScale = 0.22f, Orbit = true, OrbitSpeed = 0.35f,
        Depth = 1, Nucleus = true, Colour = 4, Intensity = 0.9f,
    };

    public static AssemblyModel Flower() => new()
    {
        Gen = 0, Size = 0.55f, EchoCount = 8, EchoAxis = 1, EchoStep = 45f, EchoOffset = 0.85f,
        BindOn = false, Nucleus = true, Colour = 3, Intensity = 0.9f,
    };

    /// <summary>Offset + stride + rotation: each ring is pushed off-axis, then each copy rises and turns → a true spiral.</summary>
    public static AssemblyModel Helix() => new()
    {
        Gen = 0, Size = 0.6f, EchoCount = 12, EchoAxis = 1, EchoStep = 30f, EchoOffset = 0.6f, EchoStride = 0.22f,
        EchoScale = 0.96f, EchoTime = 0.08f, BindOn = false, Colour = 1, Intensity = 0.9f,
    };

    public static AssemblyModel CurvedBeam() => new()
    {
        Gen = 1, Size = 1.6f, Bow = 0.9f, BindOn = true, BindMode = 1, Anchor = 1, BindCount = 7, Child = 0, ChildScale = 0.18f,
        Depth = 1, Tip = true, Colour = 0, Intensity = 0.9f,
    };

    public static AssemblyModel FractalRing() => new()
    {
        Gen = 0, Size = 1.5f, BindOn = true, BindMode = 1, Anchor = 0, BindCount = 6, Child = 1, ChildScale = 0.22f,
        Depth = 2, Colour = 2, Intensity = 0.9f,
    };
}
