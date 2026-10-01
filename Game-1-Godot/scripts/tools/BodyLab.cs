using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using Game1.Core;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Content;
using Game1.Core.Data;

namespace Game1.Godot;

/// <summary>
/// BODYLAB - the visual review stage for creature bodies (creature-bodies build spec 9.2).
///
/// Run: <c>BODY_SHOT=&lt;dir&gt; [BODY_SHOT_SET=probe|shipped|synthetic|all] [BODY_SHOT_IDS=a,b]
/// [BODY_SHOT_MSAA=0|4] python launch.py --scene BodyLab</c>, windowed: the dummy renderer of a headless run
/// returns no image (spec fact 13). Without BODY_SHOT it is an interactive viewer (arrows cycle species,
/// the mouse orbits, G / A / D play gait, attack and death). <c>BODY_STRESS=&lt;n&gt;</c> is the cost probe of
/// section 8 and of GolemProbe criterion 6.
///
/// Every capture goes through the code the game runs: the body is BodyLibrary's CreatureBody posed by its
/// own solver, the light is WorldLook's, the ground is the terrain shader on WorldLook's grass, and an
/// attack is a real SweptAttack compiled exactly as BeginEnemySweep compiles it and handed the body as its
/// socket source. Nothing here reads or writes the simulation: the lab builds its own PoseInputs.
/// </summary>
public partial class BodyLab : Node3D
{
    private const int Px = 768;                       // 9.2: the SubViewport is 768 x 768
    private const float Dt = 1f / 60f;                // project.godot pins physics at 60 ticks/s
    private const float SocketPx = 3f;                // 9.2: sockets inside the mask within 3 px
    private const float BoxSize = 3f;                 // the cube control's BillboardCube size (see CubeControl)
    // Coverage 0.5 as the captured byte. The MSAA resolve averages coverage in the linear HDR buffer and the
    // tonemap pass then writes sRGB-encoded bytes into the viewport texture (it is not an HDR-2D viewport), so
    // a half-covered mask pixel reads 1.055 * 0.5^(1/2.4) - 0.055 = 0.735 = 187.5/255, not 128. Testing >= 128
    // would put the "inside" boundary at a linear coverage of 0.21, outside 9.2's 0.5 isoline.
    internal const byte MaskHalfByte = 188;

    private static readonly int[] TurnYaws = { 0, 45, 90, 135, 180, 225, 270, 315 };
    private static readonly (string Key, float W)[] WindupFrames = { ("w050", 0.5f), ("w100", 1f) };
    private static readonly (string Key, float U)[] ActiveFrames = { ("u025", 0.25f), ("u050", 0.5f), ("u075", 0.75f) };
    private static readonly (string Key, float T)[] DeathFrames = { ("02", 0.2f), ("06", 0.6f), ("20", 2.0f), ("54", 5.4f) };

    // Shared across modes.
    private string _root = "";
    private readonly EnemyDatabase _db = new();
    private readonly List<Entry> _entries = new();
    private readonly List<string> _warnings = new();

    // The capture stage (9.2) or the on-screen stage (interactive, stress).
    private SubViewport? _vp;
    private Node3D _stage = null!;
    private Camera3D _cam = null!;
    private MeshInstance3D _ground = null!;
    private DayNightCycle? _day;
    private global::Godot.Environment _env = null!;
    private global::Godot.Environment _maskEnv = null!;
    private Viewport.Msaa _colourMsaa = Viewport.Msaa.Disabled;

    // Capture run.
    private string _shotDir = "";
    private string _setName = "probe";
    private readonly JsonObject _raw = new();
    private readonly JsonObject _rawSpecies = new();

    /// <summary>One species to look at. Shipped says whether it is one of the game's own enemies, which the
    /// blind-naming sheet (9.2 owner gate) separates from its decoys. Icon is the art the game draws for it: the
    /// definition's own, except for a fixture row of a shipped enemy, whose code-built definition (9.2: resolved
    /// from BodyFixtures.Synthetic) carries no icon although the game's enemy has one (wolf_grey). Without it the
    /// probe wolf's sheet had no art column, no hue lint and a Sprite arm that showed the mesh instead of the
    /// sprite the game shows, so its blind-naming pair compared the mesh with itself.</summary>
    private sealed record Entry(string Id, EnemyDefinition Def, bool Shipped, string? Icon);

    /// <summary>A posed body under its own root node, the way CombatWorld nests it (7.1: the body sits under
    /// the enemy's root, whose position is the sim position; the body's own transform is the solver's).</summary>
    private sealed class Subject
    {
        public required Node3D Root;
        public required CreatureBody Body;
        public required EnemyDefinition Def;
        public int Tick;
        public float Facing;
        public float Clock;
    }

    public override void _Ready()
    {
        var env = (string name) => global::System.Environment.GetEnvironmentVariable(name);
        var shot = env("BODY_SHOT");
        // Refuse BEFORE anything is loaded or drawn: a PNG written inside the project is imported by the
        // editor on its next scan and ends up in the game's resource set (9.2).
        if (!string.IsNullOrEmpty(shot))
        {
            var project = Path.GetFullPath(ProjectSettings.GlobalizePath("res://"));
            var full = Path.GetFullPath(shot);
            if (PathInside(full, project))
            {
                var msg = $"[bodylab] REFUSED: BODY_SHOT='{shot}' resolves to '{full}', which is inside the Godot " +
                          $"project '{project}'. Godot would import every capture as a game resource. Point " +
                          "BODY_SHOT at a directory outside Game-1-Godot.";
                GD.PushError(msg);
                GD.PrintErr(msg);
                GetTree().Quit(2);
                return;
            }
            _shotDir = full;
        }

        var root = ContentPaths.TryGetContentRoot();
        if (root is null)
        {
            const string msg = "[bodylab] CONTENT ROOT NOT FOUND - set GAME1_CONTENT_ROOT";
            GD.PushError(msg);
            GD.PrintErr(msg);
            GetTree().Quit(2);
            return;
        }
        _root = root;
        IconCache.Init(root);
        _db.LoadFromFiles(root);
        UpdateLoader.LoadEnemyUpdates(root, _db);

        // 10 W1f: tests and BodyLab load the probe fixtures when they exist and the shipped data otherwise.
        // flame_probe stays a fixture for good; wolf_grey's moves into shipped data at wave 4.
        var extras = new List<string>();
        foreach (var f in new[] { "wolf_grey.probe.json", "flame_probe.json" })
        {
            var p = ProjectSettings.GlobalizePath("res://tests/Game1.Visual.Tests/fixtures/" + f);
            if (File.Exists(p)) extras.Add(p);
        }
        BodyLibrary.Init(BodyConfig.Load(root, extras), VisualTheme.Rows);
        if (!BodyLibrary.Available)
            Warn($"[bodylab] body config unavailable ({BodyLibrary.Warning}); every body is the MISS marker");

        var ids = (env("BODY_SHOT_IDS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var setEnv = env("BODY_SHOT_SET");
        _setName = string.IsNullOrEmpty(setEnv) ? (ids.Length > 0 ? "all" : "probe") : setEnv;
        if (!SelectEntries(_setName, ids)) { GetTree().Quit(2); return; }

        var stress = env("BODY_STRESS");
        if (!string.IsNullOrEmpty(stress))
        {
            if (!int.TryParse(stress, out var n) || n < 1)
            {
                GD.PrintErr($"[bodylab] BODY_STRESS='{stress}' is not a positive count");
                GetTree().Quit(2);
                return;
            }
            RunStress(n);
            return;
        }
        if (_shotDir.Length > 0)
        {
            _colourMsaa = env("BODY_SHOT_MSAA") switch
            {
                null or "" or "0" => Viewport.Msaa.Disabled,
                "4" => Viewport.Msaa.Msaa4X,
                var bad => Fail($"BODY_SHOT_MSAA='{bad}' (0 or 4)"),
            };
            RunCaptures();
            return;
        }
        StartInteractive();
    }

    private Viewport.Msaa Fail(string what)
    {
        Warn($"[bodylab] {what}; using MSAA off (the game's own setting)");
        return Viewport.Msaa.Disabled;
    }

    private void Warn(string msg)
    {
        _warnings.Add(msg);
        GD.PushWarning(msg);
    }

    /// <summary>
    /// The containment test behind the BODY_SHOT refusal. Both paths are already absolute; the comparison is
    /// on whole path segments (a trailing separator), so "Game-1-Godot-shots" is not inside "Game-1-Godot",
    /// and case-insensitive where the file system is.
    /// </summary>
    internal static bool PathInside(string path, string dir)
    {
        static string Norm(string p) =>
            p.Replace('\\', '/').TrimEnd('/') + "/";
        var cmp = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return Norm(path).StartsWith(Norm(dir), cmp);
    }

    /// <summary>
    /// Builds the entry list. 9.2's probe set is golem_stone plus the wolf_grey and flame_probe FIXTURE rows,
    /// each fixture resolved from <c>BodyFixtures.Synthetic(category, tier, id)</c>; shipped is every enemy the
    /// game loads from a hand-authored file; synthetic is spec 2.10's 18 fixtures plus hoard_keeper.
    /// BODY_SHOT_IDS narrows the chosen set, and an id that names nothing is a loud refusal, never a silently
    /// shorter run.
    /// </summary>
    private bool SelectEntries(string set, string[] ids)
    {
        var shipped = _db.Enemies.Values
            .Where(d => !d.SourceFile.StartsWith("hostiles-generated", StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d.EnemyId, StringComparer.Ordinal)
            .Select(d => new Entry(d.EnemyId, d, true, d.IconPath)).ToList();
        var probe = new List<Entry>
        {
            _db.Enemies.TryGetValue("golem_stone", out var golem)
                ? new Entry("golem_stone", golem, true, golem.IconPath)
                : new Entry("golem_stone", BodyFixtures.Synthetic("construct", 3, "golem_stone"), true, null),
            FixtureEntry("wolf_grey", "beast", 1),
            FixtureEntry("flame_probe", "construct", 3),
        };
        var synthetic = BodyFixtures.Fixtures.Append(BodyFixtures.HoardKeeper)
            .Select(d => new Entry(d.EnemyId, d, false, d.IconPath)).ToList();

        List<Entry> chosen = set switch
        {
            "probe" => probe,
            "shipped" => shipped,
            "synthetic" => synthetic,
            "all" => shipped.Concat(probe).Concat(synthetic).ToList(),
            _ => null!,
        };
        if (chosen is null)
        {
            GD.PrintErr($"[bodylab] BODY_SHOT_SET='{set}' is not probe, shipped, synthetic or all");
            return false;
        }
        // One entry per id: the first set that names an id wins (in "all", a shipped definition over the probe's
        // synthetic copy of the same id - the species row is authoritative either way, 2.10).
        var byId = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var e in chosen) byId.TryAdd(e.Id, e);
        if (ids.Length > 0)
        {
            foreach (var id in ids)
            {
                if (!byId.TryGetValue(id, out var e))
                {
                    GD.PrintErr($"[bodylab] BODY_SHOT_IDS names '{id}', which set '{set}' does not contain");
                    return false;
                }
                _entries.Add(e);
            }
        }
        else _entries.AddRange(chosen.Where(e => ReferenceEquals(byId[e.Id], e)));
        GD.Print($"[bodylab] set={set} species={_entries.Count}: {string.Join(", ", _entries.Select(e => e.Id))}");
        return true;
    }

    private Entry FixtureEntry(string id, string category, long tier)
    {
        // The category and tier come from the game's own definition when it has one, so the fixture's
        // VisualSize and HurtboxRadius are the shipped enemy's (both derive from those two fields).
        var shipped = _db.Enemies.TryGetValue(id, out var d);
        if (shipped) { category = d!.Category; tier = d.Tier; }
        // wolf_grey is a shipped enemy even while its row is a fixture: the blind naming counts it as one.
        return new Entry(id, BodyFixtures.Synthetic(category, tier, id), shipped, shipped ? d!.IconPath : null);
    }

    /// <summary>
    /// The shared game light (WorldLook, D17: palettes are calibrated under exactly this light), the day/night
    /// cycle held still by SetFraction, and a 40 x 40 ground in the terrain shader coloured with the terrain's
    /// own grass albedo. The three look numbers are read from a WorldBootstrap instance rather than restated,
    /// because a second copy of them would drift from the game the first time someone tunes the world.
    /// </summary>
    private void BuildStage(Node parent, float groundSize)
    {
        _stage = new Node3D { Name = "Stage" };
        parent.AddChild(_stage);

        var wb = new WorldBootstrap();
        var (sat, con, glow, fog, sdfgi) = (wb.Saturation, wb.Contrast, wb.GlowStrength, wb.EnableVolumetricFog, wb.EnableSdfgi);
        wb.Free();
        var look = WorldLook.Build(_stage, sat, con, glow, fog, sdfgi, dayNight: true);
        _env = look.Env;
        _day = look.DayNight;
        if (_day is not null)
        {
            _day.ProcessMode = ProcessModeEnum.Disabled;
            _day.SetFraction(0.50f);
        }

        var plane = new PlaneMesh { Size = new Vector2(groundSize, groundSize), SubdivideWidth = 8, SubdivideDepth = 8 };
        var arrays = plane.GetMeshArrays();
        var n = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
        var cols = new Color[n];
        var grass = WorldLook.GrassAlbedo;
        // a = 1: the terrain shader reads COLOR.a as ambient occlusion.
        for (var i = 0; i < n; i++) cols[i] = new Color(grass.R, grass.G, grass.B, 1f);
        arrays[(int)Mesh.ArrayType.Color] = cols;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _ground = new MeshInstance3D { Name = "Ground", Mesh = mesh, MaterialOverride = ShaderLib.TerrainSurface() };
        _stage.AddChild(_ground);

        _cam = new Camera3D { Name = "Cam", Fov = 75f };
        _stage.AddChild(_cam);
        _cam.Current = true;

        // The mask pass renders against this, not the world environment: a black background and a linear tone
        // map, so an unshaded white body reads exactly 1.0 and the MSAA resolve is the coverage.
        _maskEnv = new global::Godot.Environment
        {
            BackgroundMode = global::Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black,
            AmbientLightSource = global::Godot.Environment.AmbientSource.Disabled,
            TonemapMode = global::Godot.Environment.ToneMapper.Linear,
        };
    }

    private void BuildCaptureViewport()
    {
        _vp = new SubViewport
        {
            Name = "BodyLabViewport",
            Size = new Vector2I(Px, Px),
            OwnWorld3D = true,
            Msaa3D = _colourMsaa,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        AddChild(_vp);
        BuildStage(_vp, 40f);
        // The operator sees what is being captured; the capture itself reads the viewport texture, not this.
        var layer = new CanvasLayer();
        AddChild(layer);
        layer.AddChild(new TextureRect { Texture = _vp.GetTexture(), Position = Vector2.Zero, Size = new Vector2(Px, Px) });
    }

    /// <summary>Camera on a sphere about <paramref name="target"/>. yaw 0 is the creature's front (a body faces
    /// +X at facing 0), yaw 90 its right side (+Z, 2.1); a negative pitch looks down.</summary>
    private void Aim(Vector3 target, View v)
    {
        var y = Mathf.DegToRad(v.Yaw);
        var p = Mathf.DegToRad(v.Pitch);
        var dir = new Vector3(Mathf.Cos(p) * Mathf.Cos(y), -Mathf.Sin(p), Mathf.Cos(p) * Mathf.Sin(y));
        _cam.Fov = v.Fov;
        _cam.Position = target + dir * v.Dist;
        _cam.LookAt(target, Vector3.Up);
    }

    /// <summary>9.2: two FramePostDraw signals, then the viewport's image. The first frame after a change can
    /// still show the previous state (the camera and bone poses are applied before the next draw); two make
    /// the capture the frame that drew this state.</summary>
    private async Task<Image> Shot(string? path)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = _vp!.GetTexture().GetImage()
                  ?? throw new InvalidOperationException("the viewport returned no image (is the run windowed?)");
        if (path is not null)
        {
            var err = img.SavePng(path);
            if (err != Error.Ok) Warn($"[bodylab] could not write {path}: {err}");
        }
        return img;
    }

    private void SetMaskMode(bool on, CreatureBody? body)
    {
        _ground.Visible = !on;
        _cam.Environment = on ? _maskEnv : null;
        _vp!.Msaa3D = on ? Viewport.Msaa.Msaa4X : _colourMsaa;
        // MaterialOverride wins over every surface material, the Flame surface's included, so an aura is part
        // of the silhouette (9.2: "Masks include Flame parts").
        if (body?.MeshInstance is { } mi) mi.MaterialOverride = on ? BodyShaders.Mask : null;
    }

    private void SetSun(float fraction) => _day?.SetFraction(fraction);

    private Subject? Spawn(EnemyDefinition def, Vector3 at, float facing, JsonArray? errors)
    {
        var root = new Node3D { Name = "subject_" + def.EnemyId, Position = at };
        _stage.AddChild(root);
        var body = BodyLibrary.Create(def, SpawnReason.Streamed, 0f);
        // The stage is flat at y = 0; HMesh and H agree everywhere, so GroundOffset is 0 (5.2).
        body.GroundAt = static (_, _) => 0f;
        root.AddChild(body);
        if (!body.TryFinishAttach())
        {
            var msg = $"[bodylab] {def.EnemyId}: body not Ready after GetOrBuild (TryFinishAttach false)";
            Warn(msg);
            if (errors is not null) Line(errors, msg);
            root.QueueFree();
            return null;
        }
        return new Subject { Root = root, Body = body, Def = def, Facing = facing };
    }

    /// <summary>Hidden at once and freed at the end of the frame, so the next capture (two frames later) can
    /// never show it.</summary>
    private static void Despawn(Subject s)
    {
        s.Root.Visible = false;
        s.Root.QueueFree();
    }

    /// <summary>An idle, alive PoseInput. Every sim-shaped field carries what a standing enemy reports; the
    /// adapter's masking rules (5.2) are applied by the callers that change phase or liveness.</summary>
    private PoseInput Input(Subject s, float dt, float? cameraDistance = null)
    {
        var at = s.Root.Position;
        return new PoseInput
        {
            Dt = dt,
            Tick = s.Tick,
            RootWorld = at,
            GroundOffset = s.Body.GroundOffsetAt(at),
            CameraDistance = cameraDistance ?? (_cam.GlobalPosition - s.Root.GlobalPosition).Length(),
            FacingDeg = s.Facing,
            AttackAngleDeg = s.Facing,
            Ai = BodyAiState.Idle,
            Phase = BodyAttackPhase.Idle,
            StrikeU = float.NaN,
            Alive = true,
            SpeedNominal = (float)(s.Def.Speed * 2.0),
            HpFrac = 1f,
        };
    }

    private static void Step(Subject s, PoseInput input)
    {
        s.Tick++;
        input.Tick = s.Tick;
        s.Clock += input.Dt;
        s.Body.Tick(in input);
    }

    /// <summary>9.2 readback: the CPU joint globals against Skeleton3D.GetBoneGlobalPose, in tiles. Rotation
    /// error is scaled by the body's bounding radius, so a basis that is off by e rotates the farthest point
    /// of the body by about e * R: the one number that says how far a drawn vertex could be from the pose the
    /// sockets were computed on. Not async: JointGlobals is a span.</summary>
    private static float Readback(CreatureBody body, float boundR)
    {
        if (body.Skeleton is not { } sk || body.Solver is not { } sv) return float.NaN;
        var g = sv.JointGlobals;
        if (sk.GetBoneCount() != g.Length) return float.PositiveInfinity;
        var worst = 0f;
        for (var j = 0; j < g.Length; j++)
        {
            var a = g[j];
            var e = sk.GetBoneGlobalPose(j);
            var dp = (a.Origin - e.Origin).Length();
            var db = MathF.Max((a.Basis.X - e.Basis.X).Length(),
                     MathF.Max((a.Basis.Y - e.Basis.Y).Length(), (a.Basis.Z - e.Basis.Z).Length()));
            worst = MathF.Max(worst, MathF.Max(dp, db * boundR));
        }
        return worst;
    }

    /// <summary>
    /// The gated rest-pose socket checks, APEX on the drawn top and the ground sockets (BASE, the feet) on the ground,
    /// measured on the pose WITHOUT the idle layer (owner, review flg-entity-apex, 2026-10-01). WHY: both are claims
    /// about the REST pose, and an idle is motion on top of it by design (5.4a). entity_primordial's Writhe lifts its
    /// crown tendrils 0.103 tiles above APEX in the one-tick rest capture, and no data could pass that while 2.9 asks
    /// for a writhing crown; it is the same class as the two earlier rest-pose items, the titan's BASE that followed
    /// the HoverBob (fixed in the pose: BASE never rides the bob) and RestStrainIsZero, which already defines "the
    /// rest pose is the pose without the idle layer" and measures it the same way: the row's idle swapped for
    /// CorePulse, the one verb that moves no joint and no vertex (its only channel is emission, 5.4a).
    /// How: the shared recipe's idle is CorePulse for exactly one fresh body, posed by the same one idle tick at A0
    /// the rest views use, measured, freed, and the idle restored in a finally (the rest subject is hidden and not
    /// ticked meanwhile; its solver reads the recipe only when it ticks). The with-idle numbers stay in the record
    /// (apexTopIdle, groundSocketsIdle) and body_sheet prints them, so the idle's reach is reported, never hidden.
    /// </summary>
    private async Task RestWithoutIdle(Entry e, BodyRecipe r, Subject s, HashSet<BodySocket> groundSet, JsonObject rec, JsonArray errors)
    {
        var ground = new JsonObject();
        rec["groundSockets"] = ground;
        rec["restIdleVerb"] = r.Idle.ToString();
        var idle = r.Idle;
        Subject? m = null;
        s.Root.Visible = false;
        try
        {
            r.Idle = IdleVerb.CorePulse;
            m = Spawn(e.Def, Vector3.Zero, 0f, errors);
            if (m is null) { rec["apexTop"] = new JsonObject { ["err"] = null }; return; }
            Step(m, Input(m, Dt, 0f));
            foreach (var gs in Published(m.Body).Where(groundSet.Contains))
                ground[BodySockets.Name(gs)] = m.Body.SocketWorld(gs) is { } w ? Num(w.Y - 0f) : null;
            // Two drawn frames, as at turn_000, so the bone poses ApexTop reads have landed on the skeleton.
            await Shot(null);
            rec["apexTop"] = ApexTop(m.Body);
        }
        finally
        {
            r.Idle = idle;
            if (m is not null) Despawn(m);
            s.Root.Visible = true;
        }
    }

    /// <summary>
    /// APEX against the top of the body the engine drew: the highest vertex of the MeshInstance's current mesh
    /// (every surface, Flame included, as 3.8's ApexY counts them), skinned on the CPU with the Skeleton3D's own
    /// bone poses and the Skin's binds and carried to world by the skeleton's global transform. 6.1 defines APEX
    /// as the root axis at that height (ApexY - crouch), a nameplate anchor, so a body whose top is off the axis
    /// (golem pauldrons, a wolf's ears) holds it in the air and 9.2's in-mask rule cannot hold for it. This is
    /// the check APEX's own definition can pass or fail, and not by recomputing its formula (D41): it reads the
    /// drawn vertices, so a lost or doubled crouch, a stale ApexY or a mesh the socket was not built from all
    /// move it. Read by RestWithoutIdle on the pose without the idle layer, after two drawn frames, so the bone poses
    /// have landed (the turn_000 read of the idle-layer pose is kept as the reported apexTopIdle).
    /// </summary>
    private static JsonObject ApexTop(CreatureBody body)
    {
        var o = new JsonObject();
        if (body.Skeleton is not { } sk || body.MeshInstance is not { Mesh: ArrayMesh mesh, Skin: { } skin }
            || body.SocketWorld(BodySocket.Apex) is not { } apex)
        {
            o["err"] = null;
            return o;
        }
        var pose = new Transform3D[skin.GetBindCount()];
        for (var i = 0; i < pose.Length; i++) pose[i] = sk.GetBoneGlobalPose(skin.GetBindBone(i)) * skin.GetBindPose(i);
        var toWorld = sk.GlobalTransform;
        var top = float.NegativeInfinity;
        var n = 0;
        for (var si = 0; si < mesh.GetSurfaceCount(); si++)
        {
            var arr = mesh.SurfaceGetArrays(si);
            var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var bones = arr[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var weights = arr[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            for (var v = 0; v < verts.Length; v++)
            {
                var p = Vector3.Zero;
                for (var k = 0; k < 4; k++)
                {
                    var wk = weights[v * 4 + k];
                    if (wk != 0f) p += (pose[bones[v * 4 + k]] * verts[v]) * wk;
                }
                top = MathF.Max(top, (toWorld * p).Y);
                n++;
            }
        }
        o["apexY"] = Num(apex.Y);
        o["posedTopY"] = Num(top);
        o["err"] = Num(apex.Y - top);
        o["verts"] = n;
        return o;
    }

    /// <summary>
    /// The sockets 9.2 checks on the ground rather than in the mask: BASE, and every binding made with
    /// <c>foot: true</c>. A foot binding's rest point is its bone's foot (BodyResolver.Bind), which is how it
    /// is recognised here, because a SocketBinding carries no foot flag.
    /// </summary>
    private static HashSet<BodySocket> GroundSockets(BodyRecipe r)
    {
        var set = new HashSet<BodySocket> { BodySocket.Base };
        foreach (var b in r.Sockets)
        {
            if (!BodyRules.TryParseJoint(b.Joint, out var boneId, out _)) continue;
            var bone = r.Bones.FirstOrDefault(x => x.Id == boneId);
            if (bone?.Foot is { } f && (f - b.RestPoint).Length() < 1e-5f) set.Add(b.Socket);
        }
        return set;
    }

    private static IEnumerable<BodySocket> Published(CreatureBody b) =>
        Enum.GetValues<BodySocket>().Where(b.Publishes);

    private async void RunCaptures()
    {
        // Fact 13: the headless dummy renderer returns no image, so a headless capture run would write nothing and
        // could look like it passed. Refuse it up front.
        if (DisplayServer.GetName() == "headless")
        {
            const string msg = "[bodylab] REFUSED: BODY_SHOT needs a windowed run (the headless renderer returns no image)";
            GD.PushError(msg);
            GD.PrintErr(msg);
            GetTree().Quit(2);
            return;
        }
        var exit = 0;
        try
        {
            Directory.CreateDirectory(_shotDir);
            BuildCaptureViewport();
            // 6.4: SweptAttack draws in its parent's local space and a socket is a world point; the two agree
            // only because the parent is never transformed, which 6.4 says BodyLab asserts. The lab's parent is
            // the stage root; a transformed one would make every anchor check compare two different spaces.
            if (_stage.GlobalTransform != Transform3D.Identity)
                throw new InvalidOperationException("the stage root is transformed: SweptAttack's space is not world space (6.4)");

            _raw["version"] = 1;
            _raw["set"] = _setName;
            _raw["msaa"] = _colourMsaa == Viewport.Msaa.Msaa4X ? 4 : 0;
            _raw["px"] = Px;
            _raw["contentRoot"] = _root;
            _raw["configAvailable"] = BodyLibrary.Available;
            _raw["configWarning"] = BodyLibrary.Warning;
            _raw["species"] = _rawSpecies;

            // Every build starts on the library's worker pool (7.0 Prewarm) while the cube control is captured, so a
            // capture run goes through the path the game boots through - the pump threads, 8's per-species and
            // "built N species" lines, the hand-over of a running build to GetOrBuild and the main-thread meshes -
            // and not only GetOrBuild's synchronous one. GetOrBuild below waits for the build already running.
            BodyLibrary.Prewarm(_entries.Select(e => e.Def));
            await CubeControl();
            foreach (var e in _entries)
            {
                try { await CaptureSpecies(e); }
                catch (Exception ex)
                {
                    exit = 1;
                    var msg = $"[bodylab] {e.Id}: capture failed: {ex}";
                    Warn(msg);
                    if (_rawSpecies[e.Id] is JsonObject rec && rec["errors"] is JsonArray errs) Line(errs, msg);
                }
                WriteRaw();
            }
            _raw["warnings"] = new JsonArray(_warnings.Select(w => (JsonNode?)w).ToArray());
            WriteRaw();
            GD.Print($"[bodylab] wrote {_entries.Count} species to {_shotDir}; next: python tools/body_sheet.py \"{_shotDir}\"");
        }
        catch (Exception ex)
        {
            exit = 1;
            GD.PushError($"[bodylab] capture run failed: {ex}");
            GD.PrintErr($"[bodylab] capture run failed: {ex}");
        }
        GetTree().Quit(exit);
    }

    private void WriteRaw()
    {
        var path = Path.Combine(_shotDir, "metrics_raw.json");
        File.WriteAllText(path, _raw.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>The views every species is masked in (9.2): the 8 yaws, game 8 / 14, high 8 / 14, steep 14.</summary>
    private sealed record View(string Name, float Yaw, float Pitch, float Fov, float Dist);

    private static List<View> MaskViews(float boundR)
    {
        var v = TurnYaws.Select(y => new View($"turn_{y:000}", y, -20f, 75f, 2.2f * boundR)).ToList();
        // 9.2: game views use the player camera's default pitch (-18.3 deg, fact 24) at FOV 72 and yaw 20.
        v.Add(new View("game8", 20f, -18.3f, 72f, 8f));
        v.Add(new View("game14", 20f, -18.3f, 72f, 14f));
        v.Add(new View("high8", 20f, -55f, 72f, 8f));
        v.Add(new View("high14", 20f, -55f, 72f, 14f));
        v.Add(new View("steep14", 20f, -77f, 72f, 14f));
        return v;
    }

    private static View ThreeQuarter(float boundR) => new("turn_045", 45f, -20f, 75f, 2.2f * boundR);

    /// <summary>
    /// The metric's validity control (9.2): the BillboardCube core with no texture, masked in every view. If it
    /// scores under 0.50 the metric is broken and no body is judged. Its size is fixed so the core stays above
    /// the 40 px small-view floor at 14 tiles; the metric is scale-free, so the size changes nothing else.
    /// </summary>
    private async Task CubeControl()
    {
        var dir = Path.Combine(_shotDir, "_controls");
        Directory.CreateDirectory(dir);
        var holder = new Node3D { Name = "cube_control" };
        _stage.AddChild(holder);
        BillboardCube.Build(holder, BoxSize, Colors.White, null);
        foreach (var c in holder.GetChildren().OfType<MeshInstance3D>())
        {
            // The core box is the control; the ground-contact quad is not part of any silhouette.
            if (c.Mesh is BoxMesh) c.MaterialOverride = BodyShaders.Mask;
            else c.Visible = false;
        }
        const float core = BoxSize * 0.52f;
        var apex = 0.5f * BoxSize + 0.5f * core;
        var boundR = core * MathF.Sqrt(3f) * 0.5f;
        var target = new Vector3(0f, 0.45f * apex, 0f);
        SetMaskMode(true, null);
        foreach (var v in MaskViews(boundR))
        {
            Aim(target, v);
            await Shot(Path.Combine(dir, $"control_cube_{v.Name}.png"));
        }
        SetMaskMode(false, null);
        holder.QueueFree();
    }

    private async Task CaptureSpecies(Entry e)
    {
        var dir = Path.Combine(_shotDir, e.Id);
        Directory.CreateDirectory(dir);
        string P(string name) => Path.Combine(dir, name + ".png");
        var rec = new JsonObject();
        // errors: something the capture set is missing or got wrong (body_sheet gates on any); notes: facts a
        // reader should know that are not failures.
        var errors = new JsonArray();
        var notes = new JsonArray();
        _rawSpecies[e.Id] = rec;
        rec["errors"] = errors;
        rec["notes"] = notes;
        rec["shipped"] = e.Shipped;

        var buildWatch = Stopwatch.StartNew();
        var asset = BodyLibrary.GetOrBuild(e.Def);
        rec["getOrBuildMs"] = buildWatch.Elapsed.TotalMilliseconds;
        var r = asset.Recipe;
        FillRecipe(rec, e, asset);

        var s = Spawn(e.Def, Vector3.Zero, 0f, errors);
        if (s is null) return;
        var rest = asset.Rig.Rest;
        var bounds = rest.Bounds;
        var boundR = MathF.Max(0.25f, bounds.Size.Length() * 0.5f);
        var apex = s.Body.Apex;
        var target = new Vector3(0f, 0.45f * apex, 0f);
        rec["apex"] = apex;
        rec["boundR"] = boundR;

        // The rest pose: one idle tick at A0. Every rest view below shows this one pose (nothing ticks the body
        // between them), so the turntable, the game views and the masks describe the same body.
        Step(s, Input(s, Dt, 0f));
        var readback = new JsonObject();
        rec["readback"] = readback;
        var readbackMax = 0f;
        // Takes the body it reads: the gait, attack and death captures each pose a fresh body, and the rest
        // body is freed before they run.
        void Rb(string pose, CreatureBody body)
        {
            var err = Readback(body, boundR);
            readback[pose] = Num(err);
            readbackMax = float.IsNaN(err) ? float.PositiveInfinity : MathF.Max(readbackMax, err);
        }

        var sockets = new JsonObject();
        rec["sockets"] = sockets;
        sockets["rest"] = SocketWorlds(s.Body);
        // The ground sockets of the drawn rest pose, idle layer included: REPORTED only (groundSocketsIdle). The gated
        // groundSockets are measured by RestWithoutIdle below, on the pose without the idle layer.
        var groundIdle = new JsonObject();
        rec["groundSocketsIdle"] = groundIdle;
        var groundSet = GroundSockets(r);
        foreach (var gs in Published(s.Body).Where(groundSet.Contains))
            groundIdle[BodySockets.Name(gs)] = s.Body.SocketWorld(gs) is { } w ? Num(w.Y - 0f) : null;

        // Colour views at noon (9.2).
        SetSun(0.50f);
        foreach (var v in MaskViews(boundR))
        {
            Aim(target, v);
            await Shot(P(v.Name));
            if (v.Name == "turn_000")
            {
                Rb("rest", s.Body);
                rec["apexTopIdle"] = ApexTop(s.Body);
            }
        }
        await RestWithoutIdle(e, r, s, groundSet, rec, errors);
        var review = BodyLibrary.Config?.Species.GetValueOrDefault(e.Id)?.Review;
        View? match = null;
        // The rest bounds are the mesh's own; the posed body stands lowered by the rig's rest crouch (5.11).
        var matchTarget = bounds.GetCenter() - new Vector3(0f, asset.Rig.Crouch, 0f);
        if (review?.Camera is { } rc && rc.Fov > 0f)
        {
            // The art's own framing: its azimuth, pitch and lens, at the distance that fits the bounding sphere.
            var fitDist = boundR / MathF.Sin(Mathf.DegToRad(rc.Fov) * 0.5f) * 1.05f;
            match = new View("match", rc.Az, rc.Pitch, rc.Fov, fitDist);
            Aim(matchTarget, match);
            await Shot(P("match"));
        }
        else Line(notes, "no review.camera: match.png not captured (9.2: for comparison only, never a gate)");
        var tq = ThreeQuarter(boundR);
        foreach (var sun in new[] { 0.30f, 0.50f, 0.70f })
        {
            SetSun(sun);
            Aim(target, tq);
            await Shot(P($"sun_{Mathf.RoundToInt(sun * 100):000}"));
        }
        SetSun(0.50f);

        // Mask views, in the same rest pose: the silhouette metrics and the socket-in-mask check (9.2).
        var screen = new JsonObject();
        rec["socketScreen"] = screen;
        SetMaskMode(true, s.Body);
        foreach (var v in MaskViews(boundR))
        {
            Aim(target, v);
            var img = await Shot(P("mask_" + v.Name));
            screen[v.Name] = SocketScreen(s.Body, img, groundSet);
        }
        if (match is not null)
        {
            // Not a silhouette-metric view: hue drift needs the match view's body pixels (9.2).
            Aim(matchTarget, match);
            await Shot(P("mask_match"));
        }
        SetMaskMode(false, s.Body);

        // The falsification controls of 9.2 / 11 criterion 1: this species' own parts as their rest boxes.
        if (e.Id is "golem_stone" or "wolf_grey") await BoxControl(e.Id, asset, s, target, boundR, dir, errors);
        if (e.Id == "wolf_grey") await ProbeShadow(s, target, boundR, rec, errors, P);

        await Probes(e, asset, s, target, boundR, rec, errors, P);
        await LodViews(s, target, boundR, rec, P);
        await ArmViews(e, s, target, boundR, P);
        await StatusViews(s, target, boundR, rec, errors, P);
        Despawn(s);

        await Gait(e, target, boundR, rec, errors, P, Rb);
        await Attacks(e, asset, boundR, rec, errors, P, Rb);
        await Death(e, target, boundR, rec, P);

        rec["readbackMax"] = Num(readbackMax);
        GD.Print($"[bodylab] {e.Id}: route={r.Route} plan={r.Plan}{(r.IsMiss ? " MISS" : "")} readback={readbackMax:0.0e0} " +
                 $"lod0 {asset.Stats[0].Verts}v");
    }

    /// <summary>Appends a message to an errors or notes array as a JSON string node. JsonArray.Add(string) binds to
    /// the generic Add&lt;T&gt;, which wraps the string in a reflection-serialized value; Godot's runtime has
    /// reflection-based System.Text.Json disabled, so the first such node made WriteRaw throw ("must specify a
    /// TypeInfoResolver") and killed the whole capture run the moment any species had an error or a note (a
    /// no-config run: every MISS row notes its missing review camera). The cast picks the JsonNode overload.</summary>
    private static void Line(JsonArray list, string msg) => list.Add((JsonNode?)msg);

    private static JsonNode? Num(double v) => double.IsFinite(v) ? JsonValue.Create(Math.Round(v, 7)) : null;

    private static JsonArray Vec(Vector3 v) => new(Num(v.X), Num(v.Y), Num(v.Z));

    private static JsonObject Box(Aabb b) => new() { ["min"] = Vec(b.Position), ["max"] = Vec(b.End) };

    /// <summary>The largest horizontal distance of a box's corners from the root axis: overhang (9.2), reported
    /// against the hurtbox radius and never fixed (D26).</summary>
    private static float Horizontal(Aabb b)
    {
        var m = 0f;
        foreach (var x in new[] { b.Position.X, b.End.X })
            foreach (var z in new[] { b.Position.Z, b.End.Z })
                m = MathF.Max(m, MathF.Sqrt(x * x + z * z));
        return m;
    }

    private void FillRecipe(JsonObject rec, Entry e, BodyAsset asset)
    {
        var r = asset.Recipe;
        rec["route"] = r.Route;
        // The row this body's geometry was copied from (review flg-template-iou, the owner's 9.2 erratum: the pairwise
        // IoU rule covers bodies of DIFFERENT sources; a template or plan-default copy is exempt against its source).
        // template:X copies row X (2.10 layer 2); a species row is its own source; every other route builds the plan's
        // default body, whose source is the row its copy form names (plans.<plan>.default.from) or, for an explicit
        // {bones, parts} default, the plan itself. body_sheet reads this; it decides nothing here.
        var route = r.Route ?? "";
        rec["bodySource"] = route.StartsWith("template:", StringComparison.Ordinal) ? route["template:".Length..]
            : route == "species" ? e.Id
            : BodyLibrary.Config?.Plans.GetValueOrDefault(r.Plan)?.Default.From ?? "plan:" + r.Plan;
        rec["plan"] = r.Plan;
        rec["stance"] = r.Stance;
        rec["category"] = r.Category;
        rec["tier"] = r.Tier;
        rec["isMiss"] = r.IsMiss;
        rec["missReason"] = r.MissReason;
        rec["sentence"] = r.Sentence;
        rec["recipeHash"] = r.Hash.ToString("x16");
        rec["notices"] = new JsonArray(r.Notices.Select(n => (JsonNode?)n).ToArray());
        rec["clamps"] = new JsonArray(r.Clamps.Select(n => (JsonNode?)n).ToArray());
        rec["units"] = r.Units;
        rec["unit"] = r.Unit;
        rec["visualSize"] = r.VisualSize;
        rec["hurtboxRadius"] = r.HurtboxRadius;
        var rest = asset.Rig.Rest;
        rec["apexY"] = rest.ApexY;
        rec["crouch"] = asset.Rig.Crouch;
        rec["crouchFound"] = asset.Rig.CrouchFound;
        rec["stanceStrain"] = asset.Rig.StanceStrain;
        rec["bounds"] = Box(rest.Bounds);
        rec["massBounds"] = Box(rest.MassBounds);
        var hb = MathF.Max(1e-6f, r.HurtboxRadius);
        rec["overhangMass"] = Horizontal(rest.MassBounds) / hb;
        rec["overhangTotal"] = Horizontal(rest.Bounds) / hb;
        rec["joints"] = asset.Rig.JointCount;
        rec["rigNotices"] = new JsonArray(asset.Rig.Notices.Select(n => (JsonNode?)n).ToArray());
        var build = new JsonArray();
        for (var l = 0; l < asset.Stats.Length; l++)
        {
            var st = asset.Stats[l];
            build.Add(new JsonObject
            {
                ["lod"] = l, ["verts"] = st.Verts, ["tris"] = st.Tris, ["grid"] = st.Grid,
                ["massParts"] = st.MassParts, ["detailParts"] = st.DetailParts, ["flameParts"] = st.FlameParts,
                ["joints"] = st.Joints, ["buildMs"] = Num(st.BuildMs), ["apexVS"] = Num(st.ApexVS),
                ["reachHb"] = Num(st.ReachHb),
                ["clamps"] = new JsonArray(st.Clamps.Select(n => (JsonNode?)n).ToArray()),
                ["notices"] = new JsonArray(st.Notices.Select(n => (JsonNode?)n).ToArray()),
            });
        }
        rec["build"] = build;
        var row = BodyLibrary.Config?.Species.GetValueOrDefault(e.Id);
        rec["reviewFeatures"] = new JsonArray((row?.Review?.Features ?? new List<string>()).Select(f => (JsonNode?)f).ToArray());
        rec["artPath"] = ArtPath(e.Icon);
    }

    /// <summary>The art file IconCache would load for this icon path, for body_sheet's art column and hue lint
    /// only (D17: icons are never sampled by the body, only by an offline lint). Null when there is none.</summary>
    private string? ArtPath(string? icon)
    {
        if (string.IsNullOrEmpty(icon)) return null;
        var direct = new[] { "enemies/", "resources/", "skills/", "titles/", "npcs/", "quests/", "classes/" }
            .Any(p => icon.StartsWith(p, StringComparison.Ordinal));
        var full = direct ? Path.Combine(_root, "assets", icon) : Path.Combine(_root, "assets", "items", icon);
        return File.Exists(full) ? full : null;
    }

    private static JsonObject SocketWorlds(CreatureBody b)
    {
        var o = new JsonObject();
        foreach (var s in Published(b))
            o[BodySockets.Name(s)] = b.SocketWorld(s) is { } w ? Vec(w) : null;
        return o;
    }

    /// <summary>
    /// Each published socket projected into a mask capture, and its distance in pixels to the nearest mask
    /// pixel (0 when it lands inside; 9.2 allows 3). Ground sockets are listed with ground = true: 9.2 checks
    /// them on the ground instead, because they sit between or under the feet where no silhouette is.
    /// APEX is flagged too: 6.1 makes it a point on the root axis at the apex height, a nameplate anchor rather
    /// than a point on the body, so on a body whose highest part is off the axis it lies in the air (the wave-2
    /// probe run measured 12 to 82 px on all three probe bodies). body_sheet reports its distance and gates it
    /// instead against the drawn top (<see cref="ApexTop"/>), as 9.2 gates the ground sockets against the ground.
    /// <paramref name="only"/> restricts the record to one socket (an attack frame's socket choice).
    /// </summary>
    private JsonObject SocketScreen(CreatureBody b, Image img, HashSet<BodySocket> groundSet, BodySocket? only = null)
    {
        var grey = (Image)img.Duplicate();
        grey.Convert(Image.Format.L8);
        var data = grey.GetData();
        int w = grey.GetWidth(), h = grey.GetHeight();
        var o = new JsonObject();
        foreach (var s in Published(b))
        {
            if (only is { } want && s != want) continue;
            var entry = new JsonObject { ["ground"] = groundSet.Contains(s), ["apex"] = s == BodySocket.Apex };
            o[BodySockets.Name(s)] = entry;
            if (b.SocketWorld(s) is not { } world || _cam.IsPositionBehind(world))
            {
                entry["distPx"] = null;
                continue;
            }
            var p = _cam.UnprojectPosition(world);
            entry["px"] = new JsonArray(Num(p.X), Num(p.Y));
            var d = NearestMaskPx(data, w, h, p, 64);
            entry["distPx"] = Num(d);
            entry["inside"] = d <= SocketPx;
        }
        return o;
    }

    /// <summary>Distance from a screen point to the nearest pixel centre whose coverage is at least 0.5 (the
    /// sRGB-encoded byte <see cref="MaskHalfByte"/>), within <paramref name="radius"/> px; +inf beyond. 0 when the
    /// point's own pixel is covered.</summary>
    internal static float NearestMaskPx(byte[] l8, int w, int h, Vector2 p, int radius)
    {
        int cx = (int)MathF.Floor(p.X), cy = (int)MathF.Floor(p.Y);
        if (cx >= 0 && cy >= 0 && cx < w && cy < h && l8[cy * w + cx] >= MaskHalfByte) return 0f;
        var best = float.PositiveInfinity;
        for (var y = Math.Max(0, cy - radius); y <= Math.Min(h - 1, cy + radius); y++)
            for (var x = Math.Max(0, cx - radius); x <= Math.Min(w - 1, cx + radius); x++)
            {
                if (l8[y * w + x] < MaskHalfByte) continue;
                var dx = x + 0.5f - p.X;
                var dy = y + 0.5f - p.Y;
                best = MathF.Min(best, MathF.Sqrt(dx * dx + dy * dy));
            }
        return best;
    }

    /// <summary>
    /// The box control (9.2): the species' own parts replaced by their rest AABBs as BoxMesh, merged through
    /// SurfaceTool.AppendFrom - the naive accretion of the very same parts - lowered by the rig's rest crouch so
    /// it stands where the posed body stands, and masked in every view the body is. A subtract part removes
    /// material, so it contributes no box.
    /// </summary>
    private async Task BoxControl(string id, BodyAsset asset, Subject s, Vector3 target, float boundR, string dir, JsonArray errors)
    {
        var r = asset.Recipe;
        var splines = new Dictionary<string, BodyGeometry.BoneSpline>(StringComparer.Ordinal);
        foreach (var b in r.Bones) splines[b.Id] = new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var boxes = 0;
        foreach (var part in r.Parts)
        {
            if (part.Op == PartOp.Subtract) continue;
            Aabb bb;
            try { bb = BodyGeometry.Bake(part, splines, 0f, part.Fuse == Fuse.Detail).Bounds; }
            catch (Exception ex) { Line(errors, $"box control: part {part.Id}: {ex.Message}"); continue; }
            var size = bb.Size * r.Unit;
            if (!(size.X > 0f && size.Y > 0f && size.Z > 0f)) continue;
            var centre = bb.GetCenter() * r.Unit - new Vector3(0f, asset.Rig.Crouch, 0f);
            st.AppendFrom(new BoxMesh { Size = size }, 0, new Transform3D(Basis.Identity, centre));
            boxes++;
        }
        if (boxes == 0) { Line(errors, "box control: no part produced a box"); return; }
        var holder = new MeshInstance3D { Name = "box_control", Mesh = st.Commit(), MaterialOverride = BodyShaders.Mask };
        _stage.AddChild(holder);
        s.Body.Visible = false;
        SetMaskMode(true, s.Body);
        foreach (var v in MaskViews(boundR))
        {
            Aim(target, v);
            await Shot(Path.Combine(dir, $"control_box_{id}_{v.Name}.png"));
        }
        SetMaskMode(false, s.Body);
        s.Body.Visible = true;
        holder.QueueFree();
    }

    /// <summary>
    /// GolemProbe scope (11): the static wolf_grey "probe shadow", Appendix B built by BodyMesher alone with no
    /// rig, captured in the turntable, game and high views (and steep, so its straight-edge fraction averages
    /// over the same views as every body's). It measures the organic straight-edge fraction apart from the rig
    /// and the pose: reported at the GolemProbe, binding at Gate 2 on the full body. The arrays go through
    /// BodyAssets.ToArrayMesh (API2 decision 9 made it public for this) and are drawn with no Skin, so the mesh
    /// stands in its un-crouched rest geometry. Written as shadow_*.png and mask_shadow_*.png.
    /// </summary>
    private async Task ProbeShadow(Subject s, Vector3 target, float boundR, JsonObject rec, JsonArray errors,
                                   Func<string, string> P)
    {
        var cfg = BodyLibrary.Config;
        var recipe = s.Body.Recipe;
        if (cfg is null || recipe.IsMiss)
        {
            Line(errors, "probe shadow: not built (" + (cfg is null ? "no body config" : "MISS: " + recipe.MissReason) + ")");
            return;
        }
        BodyArrays arrays;
        try { arrays = BodyMesher.Build(recipe, cfg, 0, null); }
        catch (Exception ex)
        {
            Line(errors, $"probe shadow: BodyMesher.Build threw: {ex.Message}");
            return;
        }
        var mi = new MeshInstance3D { Name = "probe_shadow", Mesh = BodyAssets.ToArrayMesh(arrays) };
        _stage.AddChild(mi);
        s.Body.Visible = false;
        var views = MaskViews(boundR);
        foreach (var v in views)
        {
            Aim(target, v);
            await Shot(P("shadow_" + v.Name));
        }
        SetMaskMode(true, null);
        mi.MaterialOverride = BodyShaders.Mask;
        foreach (var v in views)
        {
            Aim(target, v);
            await Shot(P("mask_shadow_" + v.Name));
        }
        SetMaskMode(false, null);
        s.Body.Visible = true;
        mi.Visible = false;
        mi.QueueFree();
        rec["probeShadow"] = new JsonObject
        {
            ["verts"] = arrays.Stats.Verts, ["grid"] = arrays.Stats.Grid, ["apexY"] = Num(arrays.Rest.ApexY),
        };
    }

    /// <summary>
    /// The engine unknowns of GolemProbe criterion 9 that a still frame can answer: CUSTOM0 survives skinning
    /// (an emit debug view), one shared Skin serves two differently posed instances (a twin with its own
    /// readback), and a Flame surface casts no shadow (the ground outside the silhouette is identical with
    /// surface 1 shown and hidden, at sun 0.30, glow off so the aura's bloom cannot masquerade as a shadow).
    /// </summary>
    private async Task Probes(Entry e, BodyAsset asset, Subject s, Vector3 target, float boundR, JsonObject rec,
                              JsonArray errors, Func<string, string> P)
    {
        var probes = new JsonObject();
        rec["probes"] = probes;
        var tq = ThreeQuarter(boundR);
        var mi = s.Body.MeshInstance!;

        mi.MaterialOverride = EmitDebug.Value;
        Aim(target, tq);
        await Shot(P("probe_emit"));
        mi.MaterialOverride = null;

        // The twin: a second instance of the same species, walked a few ticks so its bones differ from the
        // first's, both on the one shared Skin.
        var twin = Spawn(e.Def, new Vector3(0f, 0f, 2.2f * boundR), 90f, errors);
        if (twin is not null)
        {
            for (var i = 0; i < 20; i++)
            {
                twin.Root.Position += new Vector3(0f, 0f, 0.5f * Dt);
                var inp = Input(twin, Dt, 0f);
                inp.Ai = BodyAiState.Chase;
                Step(twin, inp);
            }
            Aim(new Vector3(0f, target.Y, 1.1f * boundR), new View("probe_twin", 45f, -20f, 75f, 3.4f * boundR));
            await Shot(P("probe_twin"));
            probes["sharedSkin"] = ReferenceEquals(mi.Skin, asset.Skin) && ReferenceEquals(twin.Body.MeshInstance?.Skin, asset.Skin);
            probes["twinReadback"] = Num(Readback(twin.Body, boundR));
            probes["firstReadbackWithTwin"] = Num(Readback(s.Body, boundR));
            Despawn(twin);
        }

        if (mi.Mesh is { } mesh && mesh.GetSurfaceCount() > 1)
        {
            SetSun(0.30f);
            var glow = _env.GlowEnabled;
            _env.GlowEnabled = false;
            Aim(target, tq);
            var on = await Shot(P("probe_flame_on"));
            // The renderer's own frame-to-frame floor over the same pixels, nothing changed: two identical frames
            // should differ by 0, but if a shadow filter's noise moves between frames, "identical" (11) can only
            // mean "no more different than the scene is from itself", and the probe must say which it measured.
            var on2 = await Shot(null);
            mi.SetSurfaceOverrideMaterial(1, Hidden.Value);
            var off = await Shot(P("probe_flame_off"));
            mi.SetSurfaceOverrideMaterial(1, null);
            SetMaskMode(true, s.Body);
            var mask = await Shot(P("probe_flame_mask"));
            SetMaskMode(false, s.Body);
            _env.GlowEnabled = glow;
            SetSun(0.50f);
            probes["flameShadowMaxDiff"] = GroundDiff(on, off, mask);
            probes["flameShadowNoise"] = GroundDiff(on, on2, mask);
        }
    }

    /// <summary>Largest per-channel difference (0..255) between two colour captures over the pixels at least
    /// 2 px outside the mask: where only a shadow could differ.</summary>
    private static int GroundDiff(Image a, Image b, Image mask)
    {
        var ca = (Image)a.Duplicate(); ca.Convert(Image.Format.Rgb8);
        var cb = (Image)b.Duplicate(); cb.Convert(Image.Format.Rgb8);
        var cm = (Image)mask.Duplicate(); cm.Convert(Image.Format.L8);
        var da = ca.GetData(); var db = cb.GetData(); var dm = cm.GetData();
        int w = cm.GetWidth(), h = cm.GetHeight();
        var worst = 0;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var near = false;
                for (var oy = -2; oy <= 2 && !near; oy++)
                    for (var ox = -2; ox <= 2 && !near; ox++)
                    {
                        int yy = y + oy, xx = x + ox;
                        if (yy >= 0 && xx >= 0 && yy < h && xx < w && dm[yy * w + xx] >= MaskHalfByte) near = true;
                    }
                if (near) continue;
                var i = (y * w + x) * 3;
                for (var c = 0; c < 3; c++) worst = Math.Max(worst, Math.Abs(da[i + c] - db[i + c]));
            }
        return worst;
    }

    private static readonly Lazy<ShaderMaterial> EmitDebug = new(() => new ShaderMaterial
    {
        // CUSTOM0.r is the emit channel the mesher packs (3.8: emit, rough, spec, back). Shown as red over a dim
        // roughness grey, so an eye that lights reads at a glance and a lost channel reads as a flat body.
        // It declares BodyShaders' five instance uniforms, same names, types, defaults and ORDER (3.8: identical
        // across every variant), though it reads none: while a MaterialOverride is on, Godot rebuilds the
        // instance's uniform set from that one material and carries over only the names it declares, so an
        // override without them would drop the values CreatureBody wrote and the body would come back from
        // this probe at the shader defaults until the ledger next changed (5.12 writes only on change).
        Shader = new Shader
        {
            Code = """
                   shader_type spatial;
                   render_mode unshaded;
                   instance uniform vec4 lean = vec4(0.0);
                   instance uniform vec4 flash = vec4(0.0);
                   instance uniform vec4 rim = vec4(0.0);
                   instance uniform vec4 state = vec4(0.0);
                   instance uniform vec4 fx = vec4(1.0, 0.0, 0.0, 0.3);
                   varying vec4 m0;
                   void vertex() { m0 = CUSTOM0; }
                   void fragment() { ALBEDO = vec3(m0.r, 0.0, 0.0) + vec3(0.25) * m0.g; }
                   """,
        },
    });

    private static readonly Lazy<ShaderMaterial> Hidden = new(() => new ShaderMaterial
    {
        // Every fragment discarded, so the surface draws nothing and, because a discarding material is rendered
        // through its fragment stage in the shadow pass too, casts nothing either: the "hidden" arm.
        Shader = new Shader
        {
            Code = """
                   shader_type spatial;
                   render_mode unshaded;
                   void fragment() { discard; }
                   """,
        },
    });

    /// <summary>
    /// LOD1 and LOD2 up close (8, D28): the solver chooses the LOD from the camera distance it is handed, so the
    /// lab hands it a far distance while the camera stays at the 3/4 view. Each switch also checks that the
    /// instance uniforms the body cached were re-applied to the swapped mesh (11 criterion 9).
    /// </summary>
    private async Task LodViews(Subject s, Vector3 target, float boundR, JsonObject rec, Func<string, string> P)
    {
        var lods = new JsonObject();
        rec["lods"] = lods;
        var tq = ThreeQuarter(boundR);
        var cfg = BodyLibrary.Config;
        var boss = s.Body.Recipe.VisualSize >= 3f && cfg is not null ? cfg.Animation.Lod.BossScale : 1f;
        var a0 = cfg?.Animation.Lod.A0Tiles ?? 20f;
        var a1 = cfg?.Animation.Lod.A1Tiles ?? 48f;
        var a2 = cfg?.Animation.Lod.A2Tiles ?? 90f;
        // Midway between the thresholds, so the hysteresis band (+-10%) can neither hold nor skip a level.
        var dists = new[] { (0.5f * (a0 * boss + a1), 1), (0.5f * (a1 + a2), 2), (0f, 0) };
        foreach (var (d, want) in dists)
        {
            for (var i = 0; i < 8; i++) Step(s, Input(s, Dt, d));
            Aim(target, tq);
            await Shot(P($"lod_{want}"));
            lods[$"lod{want}"] = new JsonObject
            {
                ["distance"] = d,
                ["reached"] = s.Body.Lod.ToString(),
                ["uniformMaxDiff"] = Num(UniformDiff(s.Body)),
                ["verts"] = s.Body.MeshInstance?.Mesh is ArrayMesh am && am.GetSurfaceCount() > 0
                    ? (JsonNode?)am.SurfaceGetArrayLen(0) : null,
            };
        }
    }

    /// <summary>The largest component difference between each instance uniform on the MeshInstance3D and the
    /// solver's tint this tick. CreatureBody writes a uniform only when it moved more than 1/512 (5.12), so an
    /// honest body stays within that; an unset uniform after a mesh swap reads as +inf.</summary>
    private static float UniformDiff(CreatureBody b)
    {
        if (b.MeshInstance is not { } mi || b.Solver is not { } sv) return float.NaN;
        var t = sv.Tint;
        var worst = 0f;
        foreach (var (name, want) in new[] { (BodyShaders.PLean, t.Lean), (BodyShaders.PFlash, t.Flash),
                                             (BodyShaders.PRim, t.Rim), (BodyShaders.PState, t.State), (BodyShaders.PFx, t.Fx) })
        {
            var v = mi.GetInstanceShaderParameter(name);
            Vector4 got;
            switch (v.VariantType)
            {
                case Variant.Type.Vector4: got = v.AsVector4(); break;
                case Variant.Type.Color: { var c = v.AsColor(); got = new Vector4(c.R, c.G, c.B, c.A); break; }
                case Variant.Type.Quaternion: { var q = v.AsQuaternion(); got = new Vector4(q.X, q.Y, q.Z, q.W); break; }
                default: return float.PositiveInfinity;
            }
            var d = (got - want).Abs();
            worst = MathF.Max(worst, MathF.Max(MathF.Max(d.X, d.Y), MathF.Max(d.Z, d.W)));
        }
        return worst;
    }

    /// <summary>
    /// The three A/B arms at game8 (9.2, 7.3): the sprite (BillboardCube with its art, exactly as SpawnEnemy
    /// builds it), the mesh with the Portrait arm's portrait above it, and the mesh alone. An art-less species
    /// has no sprite arm - it gets the mesh in every arm (D24) - so its ab_sprite shows the mesh, which is what
    /// the game's Sprite arm shows for it. ab_sprite14 is the same at game14, for the blind naming (9.2).
    /// </summary>
    private async Task ArmViews(Entry e, Subject s, Vector3 target, float boundR, Func<string, string> P)
    {
        var game8 = MaskViews(boundR).First(v => v.Name == "game8");
        var game14 = MaskViews(boundR).First(v => v.Name == "game14");
        Aim(target, game8);
        await Shot(P("ab_mesh"));

        var tex = IconCache.Figure(e.Icon);
        Sprite3D? portrait = null;
        if (tex is not null)
        {
            // The game's own portrait (CreatureBody.MakePortrait, which CombatWorld.SyncPortrait uses), under the
            // root as the game hangs it, so this capture is the Portrait arm and not a second copy of it.
            portrait = s.Body.MakePortrait(tex);
            portrait.Visible = true;
            s.Root.AddChild(portrait);
            if (_rawSpecies[e.Id] is JsonObject rec)
            {
                // Facts a reader can check against 7.3 and the W6a polish; the sheet gates on none of them.
                // Read back from the texture the sprite actually draws, not from MakePortrait's own record of it.
                var mipped = portrait.Texture?.GetImage()?.HasMipmaps() == true;
                rec["portrait"] = new JsonObject
                {
                    ["mipmaps"] = mipped,
                    ["filter"] = portrait.TextureFilter.ToString(),
                    ["castShadow"] = portrait.CastShadow.ToString(),
                    ["heightTiles"] = Num(portrait.PixelSize * tex.GetHeight()),
                    ["centreAboveApex"] = Num(portrait.Position.Y - s.Body.Apex),
                };
                if (!mipped && rec["errors"] is JsonArray errs)
                    Line(errs, "portrait: the figure has no mipmaps (W6a polish lost: it will shimmer at game8)");
            }
        }
        await Shot(P("ab_portrait"));
        portrait?.QueueFree();

        Node3D? vis = null;
        if (tex is not null)
        {
            vis = new Node3D { Name = "vis" };
            s.Root.AddChild(vis);
            BillboardCube.Build(vis, (float)e.Def.VisualSize, CategoryColour(e.Def.Category), tex);
            s.Body.Visible = false;
        }
        await Shot(P("ab_sprite"));
        Aim(target, game14);
        await Shot(P("ab_sprite14"));
        s.Body.Visible = true;
        vis?.QueueFree();
    }

    // W6a: a shell must visibly coat the body. "Visibly" is a change of at least ShellDeltaByte in some channel of
    // a captured byte (about 5% of the range: well above the frame-to-frame noise of an unchanged scene, which is
    // 0 here because nothing animates between the two shots), and "coat" is at least ShellMinFrac of the body's
    // mask pixels (the push makes the shell slightly larger than the mask, and the pixels it adds outside count
    // too, so the fraction can exceed 1). The phase look is lines over a thin film, so it changes fewer pixels
    // than the frost film does; the floor is set below both measured looks and far above an absent shell (0).
    private const int ShellDeltaByte = 12;
    private const double ShellMinFrac = 0.20;

    /// <summary>
    /// The BodyShell captures (W6a, 5.9 and 3.8): the rest body posed Frozen and then Phased, each with its status
    /// row's hue at full strength, as the combat adapter hands them (7.1: the strongest status's linear row hue
    /// and its Remaining01). For each: status_&lt;key&gt; (3/4 view) and status_&lt;key&gt;_game8 in colour, the
    /// same 3/4 frame with the overlay lifted for one shot (status_&lt;key&gt;_noshell), and the mask. The shell's
    /// share of the body is the pixels the overlay changes over the mask's pixel count; the body must show the
    /// look the status asks for, and once the status clears the overlay must be gone. Every miss is an error the
    /// sheet gates on.
    /// </summary>
    private async Task StatusViews(Subject s, Vector3 target, float boundR, JsonObject rec, JsonArray errors,
                                   Func<string, string> P)
    {
        var tq = ThreeQuarter(boundR);
        var game8 = MaskViews(boundR).First(v => v.Name == "game8");
        var status = new JsonObject();
        rec["status"] = status;
        foreach (var (key, tag, want) in new[]
                 {
                     ("frozen", "freeze", BodyShellKind.Frost),
                     ("phased", "phase", BodyShellKind.Phase),
                 })
        {
            var hue = VisualTheme.ColorFor(tag).SrgbToLinear();
            // Three posed ticks: the tint is composed on a posed tick (5.12) and the shell follows it.
            for (var i = 0; i < 3; i++)
            {
                var inp = Input(s, Dt, 0f);
                inp.Frozen = key == "frozen";
                inp.Phased = key == "phased";
                inp.StatusHue = hue;
                inp.StatusStrength = 1f;
                Step(s, inp);
            }
            var row = new JsonObject { ["shell"] = s.Body.Shell.ToString() };
            status[key] = row;
            var mi = s.Body.MeshInstance;
            if (s.Body.Shell != want || mi?.MaterialOverlay is null)
            {
                Line(errors, $"status {key}: the body shows shell {s.Body.Shell} (overlay {(mi?.MaterialOverlay is null ? "null" : "set")}), expected {want}");
                continue;
            }

            Aim(target, game8);
            await Shot(P($"status_{key}_game8"));
            Aim(target, tq);
            var on = await Shot(P($"status_{key}"));
            var overlay = mi.MaterialOverlay;
            mi.MaterialOverlay = null;
            var off = await Shot(P($"status_{key}_noshell"));
            SetMaskMode(true, s.Body);
            var mask = await Shot(P($"mask_status_{key}"));
            SetMaskMode(false, s.Body);
            mi.MaterialOverlay = overlay;

            var (changed, maskPx) = ShellCoverage(on, off, mask);
            var frac = maskPx > 0 ? (double)changed / maskPx : 0.0;
            row["changedPx"] = changed;
            row["maskPx"] = maskPx;
            row["frac"] = Num(frac);
            if (maskPx == 0 || frac < ShellMinFrac)
                Line(errors, $"status {key}: the shell changes {changed} px over a {maskPx} px body ({frac:0.000} < {ShellMinFrac}); it does not coat the body");
        }

        // The status ends: the overlay must leave with it (an overlay left on would coat a healthy body forever).
        for (var i = 0; i < 3; i++) Step(s, Input(s, Dt, 0f));
        var cleared = s.Body.Shell == BodyShellKind.None && s.Body.MeshInstance?.MaterialOverlay is null;
        status["clearedAfter"] = cleared;
        if (!cleared) Line(errors, $"status: the shell {s.Body.Shell} is still on after the status cleared");
    }

    /// <summary>Pixels where the shell-on and shell-off captures differ by at least ShellDeltaByte in some
    /// channel, and the mask's pixel count (the half-coverage byte, as every mask metric here reads it).</summary>
    private static (int Changed, int MaskPx) ShellCoverage(Image on, Image off, Image mask)
    {
        var a = (Image)on.Duplicate(); a.Convert(Image.Format.Rgb8);
        var b = (Image)off.Duplicate(); b.Convert(Image.Format.Rgb8);
        var m = (Image)mask.Duplicate(); m.Convert(Image.Format.L8);
        var da = a.GetData(); var db = b.GetData(); var dm = m.GetData();
        var changed = 0;
        var maskPx = 0;
        for (var i = 0; i < dm.Length; i++)
        {
            if (dm[i] >= MaskHalfByte) maskPx++;
            var j = i * 3;
            if (Math.Abs(da[j] - db[j]) >= ShellDeltaByte || Math.Abs(da[j + 1] - db[j + 1]) >= ShellDeltaByte
                || Math.Abs(da[j + 2] - db[j + 2]) >= ShellDeltaByte)
                changed++;
        }
        return (changed, maskPx);
    }

    /// <summary>
    /// CombatWorld's category colour for the sprite arm's core box, read from CombatWorld itself: D25 keeps that
    /// table, and a copy here would be the second copy of one table this project keeps getting burned by. A
    /// missing table is loud magenta, not a plausible colour.
    /// </summary>
    private Color CategoryColour(string category)
    {
        var field = typeof(CombatWorld).GetField("CategoryColors", BindingFlags.NonPublic | BindingFlags.Static);
        if (field?.GetValue(null) is Dictionary<string, Color> table)
            return table.TryGetValue(category, out var c) ? c : new Color(0.8f, 0.3f, 0.3f);
        Warn("[bodylab] CombatWorld.CategoryColors not found; the sprite arm's core is magenta");
        return new Color(1f, 0f, 1f);
    }

    /// <summary>
    /// 9.2 gait_{0,1,2,3}: an A0 walk at nominal speed along +X, captured where the gait phase crosses .0, .25,
    /// .5 and .75, from the 3/4 view following the root. A gait with no leg phase (hop, slither, hover, none)
    /// is captured at quarter-second steps instead, and the record says so.
    /// </summary>
    private async Task Gait(Entry e, Vector3 target, float boundR, JsonObject rec, JsonArray errors,
                            Func<string, string> P, Action<string, CreatureBody> readback)
    {
        var s = Spawn(e.Def, new Vector3(-4f, 0f, 0f), 0f, errors);
        if (s is null) return;
        var gait = new JsonObject();
        rec["gait"] = gait;
        var speed = (float)(e.Def.Speed * 2.0);
        gait["speed"] = speed;
        void Walk()
        {
            s.Root.Position += new Vector3(speed * Dt, 0f, 0f);
            var inp = Input(s, Dt, 0f);
            inp.Ai = BodyAiState.Chase;
            Step(s, inp);
        }
        for (var i = 0; i < 90; i++) Walk();
        var phi0 = s.Body.Solver?.GaitPhase ?? 0.0;
        Walk();
        var phased = s.Body.Solver is { } sv0 && Math.Abs(sv0.GaitPhase - phi0) > 1e-9;
        gait["phased"] = phased;
        var tq = ThreeQuarter(boundR);
        var phases = new JsonArray();
        gait["captured"] = phases;
        var targets = new[] { 0.0, 0.25, 0.5, 0.75 };
        for (var k = 0; k < targets.Length; k++)
        {
            if (phased)
            {
                var ok = false;
                for (var guard = 0; guard < 600 && !ok; guard++)
                {
                    var before = Frac(s.Body.Solver!.GaitPhase);
                    Walk();
                    var after = Frac(s.Body.Solver!.GaitPhase);
                    ok = Crossed(before, after, targets[k]);
                }
                if (!ok) Line(errors, $"gait: phase {targets[k]:0.00} not reached in 600 ticks");
            }
            else for (var i = 0; i < 15; i++) Walk();
            Aim(s.Root.Position + target, tq);
            await Shot(P($"gait_{k}"));
            readback($"gait_{k}", s.Body);
            if (rec["sockets"] is JsonObject socketsByPose) socketsByPose[$"gait_{k}"] = SocketWorlds(s.Body);
            phases.Add(new JsonObject
            {
                ["file"] = $"gait_{k}", ["want"] = targets[k],
                ["phase"] = s.Body.Solver is { } sv ? Num(Frac(sv.GaitPhase)) : null,
                ["tick"] = s.Tick,
            });
        }
        Despawn(s);
    }

    private static double Frac(double x) => x - Math.Floor(x);

    /// <summary>True when a phase moving forward from <paramref name="a"/> to <paramref name="b"/> (both in
    /// [0, 1), wrapping) passed <paramref name="t"/>.</summary>
    internal static bool Crossed(double a, double b, double t)
    {
        var span = Frac(b - a);
        var need = Frac(t - a);
        return span > 0 && need <= span && (need > 0 || a == t);
    }

    /// <summary>
    /// One attack, driven the way CombatWorld drives it: the spec compiled as BeginEnemySweep compiles it (9.2,
    /// with the ATTACKFX probe's arc widening), the telegraph and the strike as separate SweptAttacks handed the
    /// body as their socket source, and every tick in 5.3's order - the body is posed (BodyPass) before the
    /// renderer draws (DrawPass). Time advances in 1/60 s steps, each clipped so that a capture target or a
    /// phase boundary is landed on exactly.
    /// </summary>
    private sealed class AttackRun
    {
        public required EnemyAttackDef Atk;
        public required SweepSpec Spec;
        public required List<string> Tags;
        public required double W, A, R;                // ms: windup, active, recovery, as the runtime scaled them
        public required double Reach;                  // tiles: the compiled radius, AttackRadius + 0.6
        public SweptAttack? Tell, Strike;
        public double T;                               // ms since the windup began
        public double End => W + A + R;
        public bool Done => T >= End;
    }

    /// <summary>
    /// 9.2: the spec compiled "exactly as BeginEnemySweep, with the identity built as there". BeginEnemySweep
    /// reads every number off the EnemyRuntime that chose the attack: the timings carry the definition's
    /// attackSpeed and the tier speed, the arc is the runtime's arc-or-360 choice, the key is AttackVerbId. So
    /// the lab runs that runtime instead of transcribing it (the ProvingGround catalogue's rule: one definition
    /// holding only this verb, so SelectAttack has exactly one thing to choose). 9.2's printed call passes the
    /// table's atk.Active; golem_stone (tier 3, attackSpeed 0.6) plays every phase 1.5x longer in the game, and
    /// the identity's ShippedWindupMs picks the heft band the body coils by (D12), so the table numbers would
    /// pose a blow the game never plays. The runtime is a throwaway: it is not the game's simulation, and only
    /// its attack fields are read. The distance re-split of the windup (ResplitWindupMs) needs a player the
    /// lab does not have, so the windup is the runtime's shipped one.
    /// </summary>
    private static AttackRun Compile(EnemyDefinition def, EnemyAttackDef atk)
    {
        var saved = def.Attacks;
        EnemyRuntime rt;
        try
        {
            def.Attacks = new List<EnemyAttackDef> { atk };
            rt = new EnemyRuntime(def, (0.0, 0.0), (0L, 0L), new PythonRandom(1));
            if (!rt.StartPhasedAttack((1.0, 0.0)))
                throw new InvalidOperationException($"{def.EnemyId}/{atk.AttackId}: a fresh EnemyRuntime refused StartPhasedAttack");
        }
        finally
        {
            def.Attacks = saved;
        }
        var reach = rt.AttackRadius + 0.6;
        var spec = SweepCompiler.FromFootprint(rt.AttackShape, reach, rt.AttackArcDegrees, 1.0, 0.5, reach, 0.0, 0.0,
                                               rt.AttackActiveMs, "bodylab", 0.0, 0.0, 0.0, 0.0);
        spec.Strike = new StrikeIdentity(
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
            Claimed: rt.AttackVerbId.Length > 0);
        // CombatWorld.EnemyAttackTags: the runtime's pending tags, physical when it carries none.
        var tags = rt.AttackPendingData?.TryGetValue("tags", out var tv) == true && tv is List<string> { Count: > 0 } t
            ? t : new List<string> { "physical" };
        return new AttackRun
        {
            Atk = atk, Spec = spec, Tags = tags, Reach = reach,
            W = rt.AttackShippedWindupMs, A = rt.AttackActiveMs, R = rt.AttackRecoveryMs,
        };
    }

    /// <summary>Advance an attack by <paramref name="dtMs"/> (already clipped by the caller): pose the body,
    /// then draw. Returns the phase the tick ended in.</summary>
    private BodyAttackPhase AttackTick(Subject s, AttackRun run, double dtMs, float? camDist)
    {
        var prev = run.T;
        run.T = Math.Min(run.End, run.T + dtMs);
        var t = run.T;
        var inp = Input(s, (float)(dtMs / 1000.0), camDist);
        inp.Ai = BodyAiState.Attack;
        inp.WindupMs = (float)run.W;
        inp.ActiveMs = (float)run.A;
        inp.RecoveryMs = (float)run.R;
        if (t <= run.W)
        {
            run.Tell ??= SweptAttack.Show(_stage, run.Spec, run.Tags, VfxBudget.Priority.Critical, 0.07f,
                                          new Color(1f, 0.38f, 0.30f), s.Body);
            inp.Phase = BodyAttackPhase.Windup;
            inp.Windup01 = (float)(t / Math.Max(run.W, 1e-6));
            inp.PhaseTimerMs = (float)(run.W - t);
            inp.Plan = run.Tell.Plan;
            inp.Force = run.Tell.Force;
            inp.Spec = run.Spec;
            Step(s, inp);
            run.Tell.Telegraph(inp.Windup01);
            return BodyAttackPhase.Windup;
        }
        if (prev <= run.W)
        {
            // active_start: the tell is spent and the strike replaces it (CombatWorld's order).
            run.Tell?.Finish();
            run.Strike = SweptAttack.Show(_stage, run.Spec, run.Tags, VfxBudget.Priority.Critical, 0.5f, null, s.Body);
        }
        var strike = run.Strike!;
        if (t <= run.W + run.A)
        {
            var u = (float)SweepTiming.Shape((t - run.W) / Math.Max(run.A, 1e-6), run.Spec.Ease);
            inp.Phase = BodyAttackPhase.Active;
            inp.PhaseTimerMs = (float)(run.W + run.A - t);
            inp.StrikeU = u;
            inp.Plan = strike.Plan;
            inp.Force = strike.Force;
            inp.Spec = strike.Spec;
            Step(s, inp);
            strike.Advance(u);
            return BodyAttackPhase.Active;
        }
        if (prev <= run.W + run.A)
        {
            // The carrier finished: its last pose is drawn and it starts its fade (DrawPass: Advance, Finish).
            strike.Advance(1.0);
            strike.Finish();
        }
        inp.Phase = BodyAttackPhase.Recovery;
        inp.PhaseTimerMs = (float)(run.End - t);
        // The finished instance is still the enemy's StrikeInst until the phase returns to idle (7.1).
        inp.StrikeU = 1f;
        inp.Plan = strike.Plan;
        inp.Force = strike.Force;
        inp.Spec = strike.Spec;
        Step(s, inp);
        return BodyAttackPhase.Recovery;
    }

    private void RunTo(Subject s, AttackRun run, double targetMs, float? camDist)
    {
        var bounds = new[] { run.W, run.W + run.A, run.End };
        while (run.T < targetMs - 1e-9)
        {
            var next = targetMs;
            foreach (var b in bounds) if (b > run.T + 1e-9 && b < next) next = b;
            AttackTick(s, run, Math.Min(Dt * 1000.0, next - run.T), camDist);
        }
    }

    /// <summary>The linear progress p with <c>SweepTiming.Shape(p, ease) == u</c>. Every ease is monotone on
    /// [0, 1], so bisection converges; 40 halvings is below float resolution.</summary>
    internal static double InverseEase(double u, SweepEase ease)
    {
        double lo = 0.0, hi = 1.0;
        for (var i = 0; i < 40; i++)
        {
            var mid = 0.5 * (lo + hi);
            if (SweepTiming.Shape(mid, ease) < u) lo = mid; else hi = mid;
        }
        return 0.5 * (lo + hi);
    }

    private static void EndAttack(AttackRun run)
    {
        // A finished carrier frees itself when its fade ends (SweptAttack._Process, 0.10-0.75 s of frames), and
        // the tell finishes at the start of the active phase, several captures before the lab is done with the
        // attack. QueueFree on a node that is already gone throws ObjectDisposedException.
        foreach (var v in new[] { run.Tell, run.Strike })
            if (v is not null && IsInstanceValid(v)) v.QueueFree();
    }

    private static string RootClass(RigPlan plan)
    {
        if (plan.IsNone || plan.Strokes.Length == 0) return "NONE";
        var (xMin, zero) = plan.PrimaryRoot();
        if (float.IsNaN(xMin)) return "FIELD";
        if (xMin <= 0.02f && zero) return "ROOTED";
        return xMin <= 0.4f ? "NEAR" : "FRONT";
    }

    private async Task Attacks(Entry e, BodyAsset asset, float boundR, JsonObject rec, JsonArray errors,
                               Func<string, string> P, Action<string, CreatureBody> readback)
    {
        var attacks = new JsonObject();
        rec["attacks"] = attacks;
        var anchors = new JsonObject();
        rec["anchors"] = anchors;
        var atkScreen = new JsonObject();
        rec["atkSocketScreen"] = atkScreen;
        foreach (var atk in AttackProfileGenerator.Generate(e.Def))
        {
            var key = atk.AttackId;
            var s = Spawn(e.Def, Vector3.Zero, 0f, errors);
            if (s is null) continue;
            for (var i = 0; i < 10; i++) Step(s, Input(s, Dt, 0f));
            var run = Compile(e.Def, atk);
            var reach = (float)run.Reach;
            // The frame holds the body and the carrier's reach: centred between them, 2.2 x the larger radius.
            var extent = MathF.Max(boundR, 0.5f * (reach + boundR));
            var target = new Vector3(0.5f * (reach - boundR), 0.35f * s.Body.Apex, 0f);
            var info = new JsonObject
            {
                ["shape"] = atk.Shape, ["reach"] = reach, ["windupMs"] = run.W, ["activeMs"] = run.A,
                ["recoveryMs"] = run.R, ["tableWindupMs"] = atk.Windup, ["tableActiveMs"] = atk.Active,
                ["tableRecoveryMs"] = atk.Recovery, ["verb"] = run.Spec.Strike?.Key,
            };
            attacks[key] = info;
            var sockets = rec["sockets"] as JsonObject;

            async Task Capture(string frame, SweptAttack? vis, bool gateAnchor)
            {
                var view = new View("atk", 45f, -35f, 75f, 2.2f * extent);
                Aim(target, view);
                await Shot(P($"atk_{key}_{frame}"));
                readback($"atk_{key}_{frame}", s.Body);
                if (sockets is not null) sockets[$"atk_{key}_{frame}"] = SocketWorlds(s.Body);
                if (vis is null || RootClass(vis.Plan) != "ROOTED") return;
                // 9.2: on a ROOTED row the drawn root IS the socket on the rendered body. The body's own
                // answer is compared, not the renderer's copy of it. From r050 on the drawn figure is the
                // afterimage frozen at u = 1 while the body retracts (6.5), so there it is compared with the
                // socket the renderer used instead.
                double err;
                if (vis.LastPrimaryAnchor is not { } anchor || vis.LastSocketChoice is not { } choice) err = double.PositiveInfinity;
                else if (gateAnchor) err = s.Body.SocketWorld(choice) is { } sw ? (anchor - sw).Length() : double.PositiveInfinity;
                else err = vis.LastSocket is { } ls ? (anchor - ls).Length() : double.PositiveInfinity;
                anchors[$"{key}_{frame}"] = Num(err);

                // "The drawn root is on the rendered body" (9.2) has a second half the anchor cannot show: that
                // the socket itself lies on the silhouette the player sees in THIS pose (11 criterion 4: HAND.R
                // inside the body mask within 3 px). The rest masks only see the rest pose, so a ROOTED row's
                // frame is masked as well, with the carriers hidden: they are additive and would light the
                // black background of the mask.
                if (vis.LastSocketChoice is not { } picked) return;
                var shown = new List<SweptAttack>();
                foreach (var a in new[] { run.Tell, run.Strike })
                    if (a is not null && IsInstanceValid(a) && a.Visible) { a.Visible = false; shown.Add(a); }
                SetMaskMode(true, s.Body);
                Aim(target, view);
                var img = await Shot(P($"mask_atk_{key}_{frame}"));
                SetMaskMode(false, s.Body);
                foreach (var a in shown)
                    if (IsInstanceValid(a)) a.Visible = true;
                atkScreen[$"{key}_{frame}"] = SocketScreen(s.Body, img, GroundSockets(s.Body.Recipe), picked);
            }

            foreach (var (f, w) in WindupFrames)
            {
                RunTo(s, run, w * run.W, 0f);
                await Capture(f, run.Tell, true);
            }
            foreach (var (f, u) in ActiveFrames)
            {
                // The frame names a UNow, the eased value the renderer is advanced with (fact 20), so the capture
                // lands at the linear progress whose eased value it is. Enemy sweeps compile Linear (fact 9) and the
                // two coincide; the inverse keeps the label true if that ever changes.
                RunTo(s, run, run.W + InverseEase(u, run.Spec.Ease) * run.A, 0f);
                await Capture(f, run.Strike, true);
            }
            RunTo(s, run, run.W + run.A + 0.5 * run.R, 0f);
            await Capture("r050", run.Strike, false);

            var plan = run.Strike?.Plan ?? run.Tell?.Plan;
            if (plan is not null)
            {
                info["rootClass"] = RootClass(plan);
                info["rigStyle"] = plan.Style.ToString();
                info["prefs"] = new JsonArray(plan.SocketPrefs.Select(p => (JsonNode?)BodySockets.Name(p)).ToArray());
                info["rigMiss"] = plan.IsMiss;
                info["rigNone"] = plan.IsNone;
            }
            info["socketChoice"] = run.Strike?.LastSocketChoice is { } sc ? BodySockets.Name(sc) : null;
            info["unpublishedPrefs"] = SweptAttack.Stats.UnpublishedPrefs;
            if (s.Body.Solver?.Substitutions is { Count: > 0 } subs)
                info["substitutions"] = new JsonArray(subs.Select(x => (JsonNode?)x).ToArray());
            EndAttack(run);
            Despawn(s);
        }
    }

    /// <summary>9.2 death_{02,06,20,54}: the corpse at 0.2, 0.6, 2.0 and 5.4 s - mid-fall, fallen, grey, and
    /// half-way through the dissolve (the default hold is 5.0 s and the dissolve 0.8 s, 5.10). The killer stands
    /// in front (+X), so a topple falls away from the camera's side of the creature.</summary>
    private async Task Death(Entry e, Vector3 target, float boundR, JsonObject rec, Func<string, string> P)
    {
        var s = Spawn(e.Def, Vector3.Zero, 0f, null);
        if (s is null) return;
        for (var i = 0; i < 10; i++) Step(s, Input(s, Dt, 0f));
        s.Body.BeginDeath(new Vector3(1f, 0f, 0f));
        var tq = ThreeQuarter(boundR);
        var t = 0.0;
        foreach (var (f, at) in DeathFrames)
        {
            while (t < at - 1e-9)
            {
                var dt = Math.Min(Dt, at - t);
                t += dt;
                var inp = Input(s, (float)dt, 0f);
                // 5.2: a dead body is handed no stale sim - Alive false, Phase Idle, no strike, no status.
                inp.Alive = false;
                inp.Ai = BodyAiState.Dead;
                inp.TimeSinceDeath = (float)t;
                inp.HpFrac = 0f;
                Step(s, inp);
            }
            Aim(target, tq);
            await Shot(P($"death_{f}"));
            // 9.2's "socket positions per pose": 6.6 answers the posed corpse too.
            if (rec["sockets"] is JsonObject socketsByPose) socketsByPose[$"death_{f}"] = SocketWorlds(s.Body);
        }
        Despawn(s);
    }

    private readonly List<Subject> _crowd = new();
    private bool _stressTicking;
    private double _poseMsSum;
    private long _poseTicks;
    private const float StressRadius = 0.5f;          // tiles: the circle each stress body walks in place

    /// <summary>
    /// n bodies of one species (BODY_SHOT_IDS' first id, else golem_stone) in a grid, every one forced to A0 by
    /// the camera distance it is handed and walking a small circle, so the gait, the plants and the IK all run.
    /// The same stage is measured empty first: emptyDraws is 8's emptyStage, the term the draw bound
    /// <c>emptyStage + sum(2 + 2 casts + flame)</c> is stated against.
    /// </summary>
    private async void RunStress(int n)
    {
        if (DisplayServer.GetName() == "headless")
        {
            // The dummy renderer draws nothing, so its frame rate and draw count would be numbers about nothing.
            GD.PrintErr("[bodystress] REFUSED: BODY_STRESS needs a windowed run");
            GetTree().Quit(2);
            return;
        }
        try
        {
            var e = _entries.FirstOrDefault(x => x.Id == "golem_stone") ?? _entries.First();
            var asset = BodyLibrary.GetOrBuild(e.Def);
            var boundR = MathF.Max(0.25f, asset.Rig.Rest.Bounds.Size.Length() * 0.5f);
            var spacing = MathF.Max(2.5f, 2.6f * boundR);
            var cols = (int)MathF.Ceiling(MathF.Sqrt(n));
            var rows = (n + cols - 1) / cols;
            var extent = MathF.Max(cols, rows) * spacing;
            BuildStage(this, MathF.Max(40f, extent + 20f));
            // Close enough that the far corner stays inside the bodies' 90-tile visibility range (8), or the draw
            // count would miss the bodies it culled; the second line reports how many are in range.
            var camDist = MathF.Max(12f, 0.85f * extent);
            Aim(Vector3.Zero, new View("stress", 20f, -35f, 72f, camDist));

            await Frames(120);
            var (emptyDraws, emptyVmem) = await Sample(60);

            for (var i = 0; i < n; i++)
            {
                var at = new Vector3((i % cols - 0.5f * (cols - 1)) * spacing, 0f, (i / cols - 0.5f * (rows - 1)) * spacing);
                var s = Spawn(e.Def, at, 0f, null);
                if (s is null) { GD.PrintErr("[bodystress] a body failed to attach"); GetTree().Quit(1); return; }
                s.Root.SetMeta("centre", at);
                // Each body starts its circle at its own angle, so the crowd is not one pose repeated.
                s.Clock = i * 0.37f;
                _crowd.Add(s);
            }
            _stressTicking = true;
            await Frames(120);
            _poseMsSum = 0;
            _poseTicks = 0;
            var watch = Stopwatch.StartNew();
            const int frames = 300;
            var (draws, vmem) = await Sample(frames);
            var secs = watch.Elapsed.TotalSeconds;
            var fps = frames / secs;
            var poseMs = _poseTicks > 0 ? _poseMsSum / _poseTicks : double.NaN;
            GD.Print($"[bodystress] n={n} fps={fps:0.0} frame={1000.0 / fps:0.00} pose={poseMs:0.000} " +
                     $"draws={draws:0} emptyDraws={emptyDraws:0}");
            var inRange = _crowd.Count(c => (c.Root.GlobalPosition - _cam.GlobalPosition).Length() <= 90f);
            // 8's bound, emptyStage + sum(2 + 2 casts + flame): casts is 1 for a shadow-casting body (every stress body
            // is A0) and 2 is the sun's split count, so a golem is 4 draws and a Flame body 5.
            var perBody = 2 + 2 * 1 + (asset.Stats[0].FlameParts > 0 ? 1 : 0);
            var bound = emptyDraws + (double)n * perBody;
            GD.Print($"[bodystress] species={e.Id} inRange={inRange}/{n} lod0={asset.Stats[0].Verts}v vmem={vmem / 1048576.0:0.0}MB " +
                     $"emptyVmem={emptyVmem / 1048576.0:0.0}MB perBodyPose={poseMs * 1000.0 / Math.Max(1, n):0.0}us " +
                     $"drawBound={bound:0} (emptyDraws+{n}x{perBody}) {(draws <= bound ? "within" : "OVER")}");
            GetTree().Quit(0);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[bodystress] failed: {ex}");
            GetTree().Quit(1);
        }
    }

    private async Task Frames(int n)
    {
        for (var i = 0; i < n; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    /// <summary>Mean draw calls and the largest video memory over <paramref name="frames"/> drawn frames.</summary>
    private async Task<(double Draws, double Vmem)> Sample(int frames)
    {
        double draws = 0, vmem = 0;
        for (var i = 0; i < frames; i++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            draws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            vmem = Math.Max(vmem, Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed));
        }
        return (draws / frames, vmem);
    }

    private void StressTick(float dt)
    {
        var w = Stopwatch.StartNew();
        foreach (var s in _crowd)
        {
            // Walking in place: a circle at the species' nominal speed about the grid cell, facing along the
            // path (sim degrees measured from +X toward +Z, fact 10's convention).
            var speed = (float)(s.Def.Speed * 2.0);
            var omega = speed / StressRadius;
            var a = s.Clock * omega;
            var centre = s.Root.GetMeta("centre").AsVector3();
            s.Root.Position = centre + new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)) * StressRadius;
            s.Facing = Mathf.RadToDeg(a) + 90f;
            var inp = Input(s, dt, 0f);
            inp.Ai = BodyAiState.Chase;
            Step(s, inp);
        }
        _poseMsSum += w.Elapsed.TotalMilliseconds;
        _poseTicks++;
    }

    private enum Play { Idle, Gait, Attack, Death }

    private int _index;
    private Subject? _subject;
    private Play _play = Play.Idle;
    private AttackRun? _run;
    private int _attackIndex;
    private double _deathT;
    private float _yaw = 45f, _pitch = -20f, _dist = 6f;
    private Label _hud = null!;

    private void StartInteractive()
    {
        if (_entries.Count == 0) { GD.PrintErr("[bodylab] nothing to show"); GetTree().Quit(2); return; }
        BuildStage(this, 40f);
        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(12, 10) };
        layer.AddChild(_hud);
        ShowSpecies(0);
    }

    private void ShowSpecies(int i)
    {
        if (_subject is not null) Despawn(_subject);
        if (_run is not null) EndAttack(_run);
        _run = null;
        _play = Play.Idle;
        _index = (i % _entries.Count + _entries.Count) % _entries.Count;
        var e = _entries[_index];
        BodyLibrary.GetOrBuild(e.Def);
        _subject = Spawn(e.Def, Vector3.Zero, 0f, null);
        if (_subject is not null)
            _dist = 2.2f * MathF.Max(0.25f, _subject.Body.Asset!.Rig.Rest.Bounds.Size.Length() * 0.5f);
        UpdateHud();
    }

    private void UpdateHud()
    {
        if (_subject is null) { _hud.Text = $"{_entries[_index].Id}: body failed to attach"; return; }
        var a = _subject.Body.Asset!;
        var r = a.Recipe;
        _hud.Text = $"{_index + 1}/{_entries.Count}  {r.EnemyId}  route={r.Route} plan={r.Plan}/{r.Stance}" +
                    $"{(r.IsMiss ? "  MISS: " + r.MissReason : "")}\n" +
                    $"lod0 {a.Stats[0].Verts}v  lod1 {a.Stats[1].Verts}v  lod2 {a.Stats[2].Verts}v  joints {a.Rig.JointCount}  " +
                    $"apex {_subject.Body.Apex:0.00}  play={_play}  lod={_subject.Body.Lod}\n" +
                    "LEFT/RIGHT species   drag orbit   wheel zoom   G gait   A attack   D death   ESC quit";
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_stressTicking) { StressTick((float)delta); return; }
        if (_subject is not { } s) return;
        var dt = (float)delta;
        switch (_play)
        {
            case Play.Idle:
                Step(s, Input(s, dt));
                break;
            case Play.Gait:
            {
                var speed = (float)(s.Def.Speed * 2.0);
                var a = s.Clock * speed / 1.5f;
                s.Root.Position = new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)) * 1.5f;
                s.Facing = Mathf.RadToDeg(a) + 90f;
                var inp = Input(s, dt);
                inp.Ai = BodyAiState.Chase;
                Step(s, inp);
                break;
            }
            case Play.Attack when _run is not null:
                AttackTick(s, _run, delta * 1000.0, null);
                if (_run.Done) { EndAttack(_run); _run = null; _play = Play.Idle; }
                break;
            case Play.Death:
            {
                _deathT += delta;
                var inp = Input(s, dt);
                inp.Alive = false;
                inp.Ai = BodyAiState.Dead;
                inp.TimeSinceDeath = (float)_deathT;
                Step(s, inp);
                // The corpse hides once dissolved (5.10); bring the species back for the next look.
                if (s.Body.Hidden || _deathT > 8.0) ShowSpecies(_index);
                break;
            }
        }
        var target = (_subject?.Root.Position ?? Vector3.Zero) + new Vector3(0f, 0.45f * (_subject?.Body.Apex ?? 1f), 0f);
        Aim(target, new View("viewer", _yaw, _pitch, 75f, _dist));
        if (Engine.GetPhysicsFrames() % 15 == 0) UpdateHud();
    }

    public override void _UnhandledInput(InputEvent ev)
    {
        if (_stressTicking || _shotDir.Length > 0) return;
        switch (ev)
        {
            case InputEventMouseMotion m when (m.ButtonMask & MouseButtonMask.Left) != 0:
                _yaw += m.Relative.X * 0.4f;
                _pitch = Math.Clamp(_pitch - m.Relative.Y * 0.3f, -85f, 10f);
                break;
            case InputEventMouseButton { Pressed: true } b when b.ButtonIndex == MouseButton.WheelUp:
                _dist = MathF.Max(0.5f, _dist * 0.9f);
                break;
            case InputEventMouseButton { Pressed: true } b when b.ButtonIndex == MouseButton.WheelDown:
                _dist = MathF.Min(80f, _dist * 1.1f);
                break;
            case InputEventKey { Pressed: true, Echo: false } k:
                switch (k.Keycode)
                {
                    case Key.Right: ShowSpecies(_index + 1); break;
                    case Key.Left: ShowSpecies(_index - 1); break;
                    case Key.G when _subject is not null:
                        _play = _play == Play.Gait ? Play.Idle : Play.Gait;
                        if (_play == Play.Idle) { _subject.Root.Position = Vector3.Zero; _subject.Facing = 0f; }
                        break;
                    case Key.A when _subject is not null && _play is Play.Idle or Play.Gait:
                    {
                        var atks = AttackProfileGenerator.Generate(_subject.Def);
                        if (atks.Count == 0) break;
                        _subject.Root.Position = Vector3.Zero;
                        _subject.Facing = 0f;
                        _run = Compile(_subject.Def, atks[_attackIndex++ % atks.Count]);
                        _play = Play.Attack;
                        break;
                    }
                    case Key.D when _subject is not null && _play != Play.Death:
                        if (_run is not null) { EndAttack(_run); _run = null; }
                        _subject.Body.BeginDeath(new Vector3(1f, 0f, 0f));
                        _deathT = 0;
                        _play = Play.Death;
                        break;
                    case Key.Escape: GetTree().Quit(); break;
                }
                UpdateHud();
                break;
        }
    }
}
