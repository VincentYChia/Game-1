using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;

namespace Game1.Godot;

/// <summary>
/// PEOPLELAB - the visual review stage for people and gear (PEOPLE_AND_GEAR_BUILD_SPEC 12), a sibling of BodyLab. Built
/// by task W1d with the <c>bases</c> set; each later wave adds its own set (families and materials W2c, weapons W3e, fp
/// W4e, roles, player, motion and flair W5e).
///
/// Run: <c>PEOPLE_SHOT=&lt;dir outside the project&gt; [PEOPLE_SHOT_SET=bases|all] python launch.py --scene PeopleLab
/// --config Release</c>, windowed (the headless dummy renderer returns no image, CBS fact 13), on Godot 4.4.1. Then
/// <c>python tools/people_sheet.py &lt;dir&gt;</c> turns the captures into sheets and <c>metrics.md</c>. Without
/// PEOPLE_SHOT it is an interactive viewer of the same figures (arrows cycle them, the mouse orbits).
///
/// THE STAGE IS BODYLAB'S (CBS 9.2, spec 12): WorldLook.Build's sun, sky and environment with the day/night cycle held
/// still (noon unless a row names another time), a ground plane in the terrain shader coloured with the terrain's own
/// grass albedo, and a mask pass against a black, unlit, linear environment. The lab never captures the mouse (D77:
/// PEOPLE_SHOT is an automation variable) and never reads or writes the simulation: it builds its own PoseInputs.
///
/// THE BASES SET (spec 12, W1d): the 9 bare base recipes (3 builds x 3 heads, PeopleKit.BaseRecipe exactly as the
/// game will build them) x the 5 skin tones, wearing only the painted underlayer. No LookAssembler or PersonBody
/// exists yet (W2a, W2b), so a figure is drawn the way BodyLab draws the wolf's probe shadow, through the body
/// system's own engine-free pieces: BodyMesher's LOD0 arrays, BodyAssets' mesh and Skin, the BodySolid material, a
/// Skeleton3D posed by the people solver with the people rest layer (the arms lowered from the A-pose bind, D78).
/// The keys are substituted in the recipe's PALETTE per shot (spec 12): <c>skin</c>, <c>under</c> and <c>shoe</c>
/// are three key colours nobody is meant to see (spec 3.1.1), and each figure replaces them with its tone, the
/// underlayer tint and the shoe leather before it is meshed. Assembly will substitute per vertex (spec 5.5); a
/// palette swap gives the same colours on a bare body, whose vertices each carry one key, apart from the blend at
/// a region's soft edge, which here blends the substituted colours instead of the keys.
/// </summary>
public partial class PeopleLab : Node3D
{
    // The frame (spec 12): every pixel number of section 11 and 12 is at a 1080-px frame height (53.1 px per tile at
    // game14, 68.5 at eye14). A square frame of that height keeps the vertical scale of a 1920 x 1080 screen, which is
    // what a vertical FOV fixes, so the bases set is captured at the scale the later distance rows are.
    internal const int Px = 1080;
    private const float Dt = 1f / 60f;                 // project.godot pins physics at 60 ticks/s

    // The rest pose: the solver's people rest layer lowers the arms from the bind (D78) on its first posed tick; a
    // few more ticks let anything the solver eases (the idle's weight shift starts from its phase) reach the same
    // state on every figure. Five, as PeoplePoseTests' rest-splay case, so the lab and the test pose one rest.
    private const int RestTicks = 5;

    // The bare body's rest splay. A base figure wears no chest family, and spec 3.1.1's own numbers for the base body
    // ("at rest with the light family's 6 degree splay") read it at the smallest family splay (robes and light, D31),
    // which is also PeoplePoseTests' default. The worn family's splay replaces it once looks exist (W2a).
    private const float BareSplayDeg = 6f;

    private const float NoonFraction = 0.50f;          // DayNightCycle fraction: noon (spec 12, T12a)
    private const float EyeHeight = 1.55f;             // a first-person player's eye, tiles above the ground (fact 3)
    private const float EyeFovH = 90f;                 // the FOV slider's default, horizontal degrees at 16:9 (D3)
    private const float GroundSize = 40f;

    private static readonly int[] TurnYaws = { 0, 45, 90, 135, 180, 225, 270, 315 };

    // Every set name spec 12 defines, and the task that builds it. A set that is not built yet is a loud refusal, never
    // a silently shorter run: a review that asked for "families" and got "bases" would read as if it had passed.
    private static readonly (string Name, string? Owner)[] Sets =
    {
        ("bases", null),
        ("families", "W2c"), ("materials", "W2c"), ("weapons", "W3e"), ("fp", "W4e"),
        ("roles", "W5e"), ("player", "W5e"), ("motion", "W5e"), ("flair", "W5e"),
    };

    private string _root = "";
    private BodyConfig _cfg = null!;
    private KitCatalog _kitCatalog = null!;
    private PeopleKit _kit = null!;
    private MaterialPaletteConfig _palette = null!;
    private PeopleMotion _motion = null!;
    private readonly ParallelOptions _par = new() { MaxDegreeOfParallelism = 8 };
    private readonly List<string> _warnings = new();

    private SubViewport? _vp;
    private Node3D _stage = null!;
    private Camera3D _cam = null!;
    private MeshInstance3D _ground = null!;
    private DayNightCycle? _day;
    private global::Godot.Environment _maskEnv = null!;

    private string _shotDir = "";
    private string _setName = "all";
    private readonly JsonObject _raw = new();
    private readonly JsonObject _rawFigures = new();

    /// <summary>One figure of a set: what it is (its id, set and the facts the sheet groups it by) and how to colour it.</summary>
    private sealed record FigureSpec(string Id, string Set, string Build, string Head, int Tone, string SkinHex,
                                     string UnderHex, string ShoeHex);

    /// <summary>A built, posed figure under its own root node, at the stage origin, facing +X (sim degrees 0).</summary>
    private sealed class Figure
    {
        public required Node3D Root;
        public required MeshInstance3D Mesh;
        public required BodyRecipe Recipe;
        public required BodyArrays Lod0;
        public required BodyRig Rig;
        public required float Apex;
        /// <summary>Every joint's world position in the rest pose (the solver's body-space globals under its
        /// BodyLocal), in the rig's joint order: what people_sheet's region crops are cut between (spec 11.1 T2).</summary>
        public required Vector3[] Joints;
    }

    /// <summary>A camera (spec 12's table). Orbit views sit on a sphere about the figure's mid-height target; eye views
    /// stand at EyeHeight and look level, as a first-person player standing <see cref="Dist"/> tiles away.</summary>
    private sealed record View(string Name, float Yaw, float Pitch, float Fov, float Dist, bool Eye);

    public override void _Ready()
    {
        var env = (string name) => global::System.Environment.GetEnvironmentVariable(name);
        // PEOPLE_CACHE_SELFTEST=1 (spec 5.5 "The engine check", W2b): the people disk cache's corrupt-reported-deleted-
        // rebuilt round trip and its config key, run through PeopleLibrary's own load path in a real engine (user:// and
        // BodyLibrary.ConfigHash exist only here), then quit with the verdict. Before everything else, so no set, shot or
        // viewer runs around it.
        if (env("PEOPLE_CACHE_SELFTEST") == "1")
        {
            var verdict = PeopleLibrary.CacheSelfTest();
            GD.Print(verdict);
            GetTree().Quit(verdict.EndsWith("RESULT PASS", StringComparison.Ordinal) ? 0 : 1);
            return;
        }
        var shot = env("PEOPLE_SHOT");
        // Refused BEFORE anything is loaded or drawn (BodyLab's rule, spec 12): a PNG written inside the project is
        // imported by the editor on its next scan and ends up in the game's resource set.
        if (!string.IsNullOrEmpty(shot))
        {
            var project = Path.GetFullPath(ProjectSettings.GlobalizePath("res://"));
            var full = Path.GetFullPath(shot);
            if (BodyLab.PathInside(full, project))
            {
                Refuse($"PEOPLE_SHOT='{shot}' resolves to '{full}', which is inside the Godot project '{project}'. " +
                       "Godot would import every capture as a game resource. Point PEOPLE_SHOT at a directory outside Game-1-Godot.");
                return;
            }
            _shotDir = full;
        }

        var setEnv = env("PEOPLE_SHOT_SET");
        _setName = string.IsNullOrEmpty(setEnv) ? "all" : setEnv;
        if (_setName != "all" && !Sets.Any(s => s.Name == _setName))
        {
            Refuse($"PEOPLE_SHOT_SET='{_setName}' is not one of {string.Join("|", Sets.Select(s => s.Name))}|all (spec 12)");
            return;
        }
        if (Sets.FirstOrDefault(s => s.Name == _setName).Owner is { } owner)
        {
            Refuse($"PEOPLE_SHOT_SET='{_setName}' is not built yet: task {owner} adds it to PeopleLab (spec 14)");
            return;
        }

        var root = ContentPaths.TryGetContentRoot();
        if (root is null) { Refuse("CONTENT ROOT NOT FOUND - set GAME1_CONTENT_ROOT"); return; }
        _root = root;
        if (!LoadConfigs()) return;

        if (_shotDir.Length > 0) RunCaptures();
        else StartInteractive();
    }

    /// <summary>
    /// The configs the bases set reads, loaded once, directly from their files. PeopleConfigs (W2b) becomes the one
    /// holder later; until it exists the lab reads the same loaders the tests read. A strict kit that fails to load
    /// is a refusal, never a stage full of placeholders: there is no capsule fallback to review here (D54, D61).
    /// </summary>
    private bool LoadConfigs()
    {
        var (cfg, cfgWarning, _) = BodyConfig.Load(_root);
        if (cfg is null) { Refuse($"creature-bodies config unavailable: {cfgWarning}"); return false; }
        var (kit, kitWarning, kitNotices) = KitCatalog.Load(_root);
        if (kit is null) { Refuse($"{KitCatalog.FileName} unavailable: {kitWarning}"); return false; }
        foreach (var n in kitNotices) Warn($"[peoplelab] {KitCatalog.FileName}: {n}");
        var (palette, paletteWarning, _) = MaterialPaletteConfig.Load(_root);
        if (paletteWarning is not null) Warn($"[peoplelab] {MaterialPaletteConfig.FileName}: {paletteWarning} (the built-in defaults run)");
        _cfg = cfg;
        _kitCatalog = kit;
        _palette = palette;
        _kit = new PeopleKit(kit, cfg, VisualTheme.Rows, _par);
        _motion = PeopleMotion.From(kit.Motion);
        // The shared body shader constants (emitMax, AO strength, thin and rim numbers) from the loaded config, as
        // BodyLibrary.Init sets them for the game; the lab never initialises BodyLibrary (no enemy is drawn here).
        BodyShaders.Configure(cfg);
        return true;
    }

    private void Refuse(string what)
    {
        var msg = "[peoplelab] REFUSED: " + what;
        GD.PushError(msg);
        GD.PrintErr(msg);
        GetTree().Quit(2);
    }

    private void Warn(string msg)
    {
        _warnings.Add(msg);
        GD.PushWarning(msg);
    }

    // =================================================================================================================
    // The sets
    // =================================================================================================================

    /// <summary>
    /// The bases set (spec 12): 3 builds x 3 heads x 5 skin tones, in the kit's canonical orders, wearing only the
    /// painted underlayer. The underlayer tint is the player's (<c>player.underlayer</c>): roles bring their own tints in
    /// W5e, and the bare figure is the player's body until then. The shoe is <c>material-palette.json leather</c>, the
    /// leather spec 5.5 substitutes for a bare foot.
    /// </summary>
    private List<FigureSpec> BasesSet()
    {
        var list = new List<FigureSpec>();
        var under = _kitCatalog.Player.Underlayer;
        var shoe = _palette.Materials.TryGetValue("leather", out var leather) ? leather.Hex : null;
        if (shoe is null)
        {
            // A missing leather is a visible miss (D21), never a plausible stand-in colour.
            Warn("[peoplelab] material-palette.json has no 'leather'; the shoe is drawn in the MISS magenta");
            shoe = _palette.Flair.Miss;
        }
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
                for (var t = 0; t < _kitCatalog.SkinTones.Count; t++)
                    list.Add(new FigureSpec($"{build}.{head}.t{t}", "bases", build, head, t, _kitCatalog.SkinTones[t], under, shoe));
        return list;
    }

    private List<FigureSpec> Selected() => _setName switch
    {
        "bases" or "all" => BasesSet(),
        _ => new List<FigureSpec>(),
    };

    // =================================================================================================================
    // Figures
    // =================================================================================================================

    /// <summary>
    /// The value band of each key's region (D19, <c>material-palette.json valueBands</c>), applied to the substituted
    /// colour. A key covers whole regions here, so one band per key: the shoe paints only the feet (FEET); the skin is
    /// TORSO-banded (1.00) on the forearms, hands and every bare body region, the head and neck's HEAD band (0.95)
    /// being the one place it differs; the underlayer paints the torso, the upper arms and the legs, banded at the
    /// torso's 1.00 (the legs' 0.88 arrives with assembly's per-vertex band, spec 5.5).
    /// </summary>
    private string Banded(string hex, string band)
        => _palette.ValueBands.TryGetValue(band, out var v) ? LookColor.FromHex(hex).ScaleValue(v).ToHex() : hex;

    /// <summary>
    /// A base recipe with its three keys substituted in the palette (spec 12). Only <c>Srgb</c> changes: the key's
    /// material class and shading numbers stay, as assembly substitutes RGB only (spec 5.5 step 2). The hash is
    /// recomputed because the palette is in the canonical text; the geometry, and so the lattice, are untouched.
    /// </summary>
    private BodyRecipe Substituted(FigureSpec f, List<string> errors)
    {
        var r = _kit.BaseRecipe(f.Build, f.Head, out var notices);
        foreach (var n in notices) errors.Add($"parse notice: {n}");
        if (r.IsMiss) return r;
        var pal = new Dictionary<string, SwatchDef>(r.Palette, StringComparer.Ordinal);
        foreach (var (key, hex) in new[]
                 {
                     ("skin", Banded(f.SkinHex, "TORSO")), ("under", Banded(f.UnderHex, "TORSO")), ("shoe", Banded(f.ShoeHex, "FEET")),
                 })
        {
            if (!pal.TryGetValue(key, out var sw)) { errors.Add($"the base palette has no key swatch '{key}'"); continue; }
            var c = LookColor.FromHex(hex);
            // byte / 255, as the body loader parses a hex, so the drawn colour is exactly the authored one.
            static float B(double v) => (float)Math.Round(v * 255.0) / 255f;
            pal[key] = sw with { Srgb = new Color(B(c.R), B(c.G), B(c.B), 1f) };
        }
        r.Palette = pal;
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>
    /// Meshes, rigs and poses one figure at the origin. The node layout is CreatureBody's (a root, under it the body
    /// node carrying the solver's BodyLocal, under that the Skeleton3D and the skinned MeshInstance3D), with its rest
    /// and pose transforms composed exactly as CreatureBody composes them, so the skeleton's globals are the solver's.
    /// </summary>
    private Figure? Spawn(FigureSpec f, JsonArray errors)
    {
        var errs = new List<string>();
        var r = Substituted(f, errs);
        foreach (var e in errs) Line(errors, e);
        if (r.IsMiss)
        {
            Line(errors, $"{BodyLibraryId(f)} resolved to MISS: {r.MissReason}");
            return null;
        }
        BodyArrays lod0;
        BodyRig rig;
        BodyPoseSolver solver;
        try
        {
            lod0 = BodyMesher.Build(r, _cfg, 0, _par);
            rig = BodyRig.Build(r, lod0.Rest, _cfg);
            solver = new BodyPoseSolver(rig, r, _cfg, 0f, SpawnReason.Streamed);
        }
        catch (Exception ex)
        {
            Line(errors, $"build failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }

        var root = new Node3D { Name = "figure_" + f.Id.Replace('.', '_') };
        var body = new Node3D { Name = "Body" };
        var skeleton = new Skeleton3D { Name = "Skeleton" };
        for (var j = 0; j < rig.JointCount; j++) skeleton.AddBone(rig.JointIds[j]);
        for (var j = 0; j < rig.JointCount; j++)
        {
            if (rig.Parents[j] >= 0) skeleton.SetBoneParent(j, rig.Parents[j]);
            skeleton.SetBoneRest(j, j == 0 ? Transform3D.Identity : new Transform3D(Basis.Identity, rig.RestLocal[j]));
        }
        var mesh = new MeshInstance3D
        {
            Name = "Mesh",
            Mesh = BodyAssets.ToArrayMesh(lod0),
            Skin = BodyAssets.ToSkin(rig),
            Skeleton = new NodePath(".."),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        skeleton.AddChild(mesh);
        body.AddChild(skeleton);
        root.AddChild(body);
        _stage.AddChild(root);

        // The rest pose: an idle, alive, standing body at A0 (camera distance 0), facing +X, with the people rest
        // layer on (D78: the arms lowered from the 40-degree bind to the bare body's splay).
        var input = new PoseInput
        {
            Dt = Dt, RootWorld = Vector3.Zero, CameraDistance = 0f, FacingDeg = 0f, AttackAngleDeg = 0f,
            Ai = BodyAiState.Idle, Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, Alive = true,
            SpeedNominal = 6f, HpFrac = 1f, StatusHue = Colors.White,
            People = new PeopleInput
            {
                Motion = _motion, BindSplayDeg = (float)_kitCatalog.BindSplayDeg, ArmSplayDeg = BareSplayDeg,
            },
        };
        for (var t = 1; t <= RestTicks; t++)
        {
            input.Tick = t;
            solver.Solve(input, static (_, _) => 0f);
        }
        body.Transform = solver.BodyLocal;
        var locals = solver.LocalRotations;
        for (var j = 1; j < rig.JointCount; j++)
            skeleton.SetBonePose(j, new Transform3D(new Basis(BodyPoseMath.Norm(locals[j])), rig.RestLocal[j]));
        var tint = solver.Tint;
        mesh.SetInstanceShaderParameter(BodyShaders.PLean, tint.Lean);
        mesh.SetInstanceShaderParameter(BodyShaders.PFlash, tint.Flash);
        mesh.SetInstanceShaderParameter(BodyShaders.PRim, tint.Rim);
        mesh.SetInstanceShaderParameter(BodyShaders.PState, tint.State);
        mesh.SetInstanceShaderParameter(BodyShaders.PFx, tint.Fx);

        // The joints where the drawn skeleton has them: the root sits at the stage origin, so body space under
        // BodyLocal is world space. The same globals the Skeleton3D was posed from, so a crop row cut at a joint's
        // projection is cut where the drawn joint is.
        var g = solver.JointGlobals;
        var joints = new Vector3[g.Length];
        for (var j = 0; j < g.Length; j++) joints[j] = solver.BodyLocal * g[j].Origin;

        return new Figure
        {
            Root = root, Mesh = mesh, Recipe = r, Lod0 = lod0, Rig = rig, Apex = rig.Rest.ApexY - rig.Crouch, Joints = joints,
        };
    }

    private static string BodyLibraryId(FigureSpec f) => PeopleKit.BaseId(f.Build, f.Head);

    /// <summary>Hidden at once and freed at the end of the frame, so the next capture (two frames later) never shows it.</summary>
    private static void Despawn(Figure f)
    {
        f.Root.Visible = false;
        f.Root.QueueFree();
    }

    // =================================================================================================================
    // The stage and the cameras
    // =================================================================================================================

    /// <summary>
    /// BodyLab's stage (CBS 9.2), rebuilt here because BodyLab's is private to it: the shared game light (WorldLook,
    /// whose three look numbers are read from a WorldBootstrap instance rather than restated, so a tuned world is the
    /// world the lab shows), the day/night cycle held still, the grass ground, the camera and the mask environment.
    /// </summary>
    private void BuildStage(Node parent)
    {
        _stage = new Node3D { Name = "Stage" };
        parent.AddChild(_stage);

        var wb = new WorldBootstrap();
        var (sat, con, glow, fog, sdfgi) = (wb.Saturation, wb.Contrast, wb.GlowStrength, wb.EnableVolumetricFog, wb.EnableSdfgi);
        wb.Free();
        var look = WorldLook.Build(_stage, sat, con, glow, fog, sdfgi, dayNight: true);
        _day = look.DayNight;
        if (_day is not null)
        {
            _day.ProcessMode = ProcessModeEnum.Disabled;
            _day.SetFraction(NoonFraction);
        }

        var plane = new PlaneMesh { Size = new Vector2(GroundSize, GroundSize), SubdivideWidth = 8, SubdivideDepth = 8 };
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

        _cam = new Camera3D { Name = "Cam", Fov = 60f };
        _stage.AddChild(_cam);
        _cam.Current = true;

        // The mask pass renders against this, not the world environment: a black background and a linear tone map,
        // so an unshaded white body reads 1.0 and the MSAA resolve is the coverage (BodyLab's mask pass).
        _maskEnv = new global::Godot.Environment
        {
            BackgroundMode = global::Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black,
            AmbientLightSource = global::Godot.Environment.AmbientSource.Disabled,
            TonemapMode = global::Godot.Environment.ToneMapper.Linear,
        };
    }

    /// <summary>The vertical FOV of a horizontal one defined at 16:9 (D3: <c>v = 2 atan(tan(h/2) / (16/9))</c>):
    /// 90 h is 58.72 v, the eye cameras' lens (spec 12).</summary>
    internal static float VerticalFov(float hDeg)
        => Mathf.RadToDeg(2f * MathF.Atan(MathF.Tan(Mathf.DegToRad(hDeg) * 0.5f) / (16f / 9f)));

    /// <summary>
    /// Spec 12's cameras for a figure of the given height. turn_&lt;yaw&gt;: FOV 60, pitch -8, 2.6 x the figure's
    /// height, 8 yaws. game8 and game14: the player camera's default (FOV 72, pitch -18.3, fact 3) at yaw 20, as
    /// BodyLab's. high14: pitch -55. eye8 and eye14 (new, fact 45): the FOV slider's default (90 h = 58.72 v), level,
    /// from 1.55 above the ground, front-on (yaw 0, the figure's face): a first-person player looking at a person.
    /// game14, high14 and eye14 are not on the bases row's shot list; game14 and high14 are T5's other two views (the
    /// wave-1 gate prints every tone's T5), and eye14 is the distance the read ladder is judged at (D89).
    /// </summary>
    private static List<View> Views(float height)
    {
        var v = TurnYaws.Select(y => new View($"turn_{y:000}", y, -8f, 60f, 2.6f * height, false)).ToList();
        v.Add(new View("game8", 20f, -18.3f, 72f, 8f, false));
        v.Add(new View("game14", 20f, -18.3f, 72f, 14f, false));
        v.Add(new View("high14", 20f, -55f, 72f, 14f, false));
        var eye = VerticalFov(EyeFovH);
        v.Add(new View("eye8", 0f, 0f, eye, 8f, true));
        v.Add(new View("eye14", 0f, 0f, eye, 14f, true));
        return v;
    }

    /// <summary>
    /// Places the camera. Orbit: on a sphere about <paramref name="target"/>, yaw 0 the figure's front (a body faces +X
    /// at facing 0), a negative pitch looking down (BodyLab's Aim). Eye: at EyeHeight, <c>Dist</c> tiles out along the
    /// yaw, looking level at the figure's axis.
    /// </summary>
    private void Aim(Vector3 target, View v)
    {
        var y = Mathf.DegToRad(v.Yaw);
        _cam.Fov = v.Fov;
        if (v.Eye)
        {
            var flat = new Vector3(MathF.Cos(y), 0f, MathF.Sin(y));
            _cam.Position = flat * v.Dist + new Vector3(0f, EyeHeight, 0f);
            _cam.LookAt(new Vector3(0f, EyeHeight, 0f), Vector3.Up);
            return;
        }
        var p = Mathf.DegToRad(v.Pitch);
        var dir = new Vector3(MathF.Cos(p) * MathF.Cos(y), -MathF.Sin(p), MathF.Cos(p) * MathF.Sin(y));
        _cam.Position = target + dir * v.Dist;
        _cam.LookAt(target, Vector3.Up);
    }

    private void BuildCaptureViewport()
    {
        _vp = new SubViewport
        {
            Name = "PeopleLabViewport",
            Size = new Vector2I(Px, Px),
            OwnWorld3D = true,
            // The game's own setting: MSAA off for colour shots; the mask pass turns 4x on for coverage.
            Msaa3D = Viewport.Msaa.Disabled,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        AddChild(_vp);
        BuildStage(_vp);
        // The operator sees what is being captured, at half size; the capture reads the viewport texture, not this.
        var layer = new CanvasLayer();
        AddChild(layer);
        layer.AddChild(new TextureRect
        {
            Texture = _vp.GetTexture(), Position = Vector2.Zero, Size = new Vector2(Px / 2f, Px / 2f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
        });
    }

    /// <summary>Two FramePostDraw signals, then the viewport's image (BodyLab's Shot): the first frame after a change can
    /// still show the previous state, so the second is the frame that drew this one.</summary>
    private async Task<Image> Shot(string? path)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = _vp!.GetTexture().GetImage()
                  ?? throw new InvalidOperationException("the viewport returned no image (is the run windowed?)");
        if (path is not null)
        {
            var err = img.SavePng(path);
            if (err != Error.Ok) Warn($"[peoplelab] could not write {path}: {err}");
        }
        return img;
    }

    private void SetMaskMode(bool on, Figure? f)
    {
        _ground.Visible = !on;
        _cam.Environment = on ? _maskEnv : null;
        _vp!.Msaa3D = on ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Disabled;
        if (f is not null) f.Mesh.MaterialOverride = on ? BodyShaders.Mask : null;
    }

    // =================================================================================================================
    // The capture run
    // =================================================================================================================

    private async void RunCaptures()
    {
        // The headless dummy renderer returns no image, so a headless capture run would write nothing and could look
        // like it passed. Refused up front (BodyLab's rule).
        if (DisplayServer.GetName() == "headless")
        {
            Refuse("PEOPLE_SHOT needs a windowed run (the headless renderer returns no image)");
            return;
        }
        var exit = 0;
        try
        {
            Directory.CreateDirectory(_shotDir);
            BuildCaptureViewport();
            var figures = Selected();
            _raw["version"] = 1;
            _raw["set"] = _setName;
            _raw["px"] = Px;
            _raw["contentRoot"] = _root;
            _raw["kitVersion"] = _kitCatalog.KitVersion;
            _raw["restTicks"] = RestTicks;
            _raw["bareSplayDeg"] = BareSplayDeg;
            _raw["sunFraction"] = NoonFraction;
            _raw["eyeHeight"] = EyeHeight;
            _raw["views"] = ViewsJson(Views(1.70f));
            _raw["figures"] = _rawFigures;
            GD.Print($"[peoplelab] set={_setName} figures={figures.Count} -> {_shotDir}");
            foreach (var f in figures)
            {
                try { await CaptureFigure(f); }
                catch (Exception ex)
                {
                    exit = 1;
                    var msg = $"[peoplelab] {f.Id}: capture failed: {ex}";
                    Warn(msg);
                    if (_rawFigures[f.Id] is JsonObject rec && rec["errors"] is JsonArray errs) Line(errs, msg);
                }
                if (_rawFigures[f.Id] is JsonObject r && r["errors"] is JsonArray e && e.Count > 0) exit = 1;
                WriteRaw();
            }
            _raw["warnings"] = new JsonArray(_warnings.Select(w => (JsonNode?)w).ToArray());
            WriteRaw();
            GD.Print($"[peoplelab] wrote {figures.Count} figures to {_shotDir}; next: python tools/people_sheet.py \"{_shotDir}\"");
        }
        catch (Exception ex)
        {
            exit = 1;
            GD.PushError($"[peoplelab] capture run failed: {ex}");
            GD.PrintErr($"[peoplelab] capture run failed: {ex}");
        }
        GetTree().Quit(exit);
    }

    /// <summary>
    /// One figure: its colour views at noon, then the same views as masks (white coverage on black, MSAA 4x), in the
    /// one rest pose, into <c>&lt;shot&gt;/&lt;set&gt;/&lt;id&gt;/</c>. The record names every file it wrote, the recipe
    /// it drew and the numbers people_sheet scales by.
    /// </summary>
    private async Task CaptureFigure(FigureSpec f)
    {
        var dir = Path.Combine(_shotDir, f.Set, f.Id);
        Directory.CreateDirectory(dir);
        string P(string name) => Path.Combine(dir, name + ".png");
        var errors = new JsonArray();
        var rec = new JsonObject
        {
            ["set"] = f.Set, ["build"] = f.Build, ["head"] = f.Head, ["tone"] = f.Tone,
            ["skinHex"] = f.SkinHex, ["underHex"] = f.UnderHex, ["shoeHex"] = f.ShoeHex,
            ["baseId"] = BodyLibraryId(f), ["errors"] = errors,
        };
        _rawFigures[f.Id] = rec;

        var fig = Spawn(f, errors);
        if (fig is null) return;
        var r = fig.Recipe;
        rec["recipeHash"] = r.Hash.ToString("x16");
        rec["route"] = r.Route;
        rec["pieceMode"] = r.PieceCells is not null;
        rec["unit"] = r.Unit;
        rec["verts"] = fig.Lod0.Stats.Verts;
        rec["tris"] = fig.Lod0.Stats.Tris;
        rec["apex"] = fig.Apex;
        rec["crouch"] = fig.Rig.Crouch;
        rec["bounds"] = new JsonObject { ["min"] = Vec(fig.Lod0.Rest.Bounds.Position), ["max"] = Vec(fig.Lod0.Rest.Bounds.End) };
        rec["palette"] = new JsonObject
        {
            ["skin"] = Hex(r.Palette["skin"].Srgb), ["under"] = Hex(r.Palette["under"].Srgb), ["shoe"] = Hex(r.Palette["shoe"].Srgb),
        };
        var jointsWorld = new JsonObject();
        for (var j = 0; j < fig.Joints.Length; j++) jointsWorld[fig.Rig.JointIds[j]] = Vec(fig.Joints[j]);
        rec["joints"] = jointsWorld;

        // Orbit views aim at 0.45 of the figure's height, BodyLab's target, so a figure sits in the same place in
        // every orbit frame whatever its build.
        var target = new Vector3(0f, 0.45f * fig.Apex, 0f);
        var views = Views(fig.Apex);
        var shots = new JsonArray();
        var projections = new JsonObject();
        SetMaskMode(false, fig);
        _day?.SetFraction(NoonFraction);
        foreach (var v in views)
        {
            Aim(target, v);
            projections[v.Name] = Project(fig);
            await Shot(P(v.Name));
            shots.Add((JsonNode?)v.Name);
        }
        rec["proj"] = projections;
        SetMaskMode(true, fig);
        foreach (var v in views)
        {
            Aim(target, v);
            await Shot(P("mask_" + v.Name));
            shots.Add((JsonNode?)("mask_" + v.Name));
        }
        SetMaskMode(false, fig);
        rec["shots"] = shots;
        Despawn(fig);
        GD.Print($"[peoplelab] {f.Id}: {BodyLibraryId(f)} hash={r.Hash:x16} lod0 {fig.Lod0.Stats.Verts}v apex {fig.Apex:0.000}");
    }

    /// <summary>
    /// Where this view draws each joint and the ground under the figure, in pixels of the 1080-px frame (x right,
    /// y down, the PNG's own axes), plus the view's scale at the figure: <c>pxPerTile</c> is the projected length of
    /// one tile standing upright on the figure's axis. people_sheet cuts T2's region crops between these rows
    /// (HEAD neck to apex, CHEST shoulder line to mid-thigh, ...) instead of guessing them from the silhouette, so a
    /// helmet or a skirt can never move the band it is measured in. The mask and colour shots of a view share one
    /// camera, so one projection serves both.
    /// </summary>
    private JsonObject Project(Figure fig)
    {
        var o = new JsonObject();
        var joints = new JsonObject();
        for (var j = 0; j < fig.Joints.Length; j++) joints[fig.Rig.JointIds[j]] = Px2(_cam.UnprojectPosition(fig.Joints[j]));
        o["joints"] = joints;
        var ground = _cam.UnprojectPosition(Vector3.Zero);
        o["ground"] = Px2(ground);
        o["pxPerTile"] = Num((_cam.UnprojectPosition(Vector3.Up) - ground).Length());
        return o;
    }

    private static JsonArray Px2(Vector2 p) => new(Num(Math.Round(p.X, 2)), Num(Math.Round(p.Y, 2)));

    private static JsonObject ViewsJson(IEnumerable<View> views)
    {
        var o = new JsonObject();
        foreach (var v in views)
            o[v.Name] = new JsonObject
            {
                ["yaw"] = v.Yaw, ["pitch"] = v.Pitch, ["fov"] = Num(v.Fov), ["dist"] = v.Name.StartsWith("turn_") ? (JsonNode?)"2.6 x apex" : Num(v.Dist),
                ["eye"] = v.Eye,
            };
        return o;
    }

    private void WriteRaw()
        => File.WriteAllText(Path.Combine(_shotDir, "metrics_raw.json"), _raw.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>Appends a message as a JSON string node (BodyLab's Line: the generic Add&lt;T&gt; would need reflection
    /// serialization, which Godot's runtime disables, and would kill the run at the first error).</summary>
    private static void Line(JsonArray list, string msg) => list.Add((JsonNode?)msg);

    private static JsonNode? Num(double v) => double.IsFinite(v) ? JsonValue.Create(Math.Round(v, 7)) : null;

    private static JsonArray Vec(Vector3 v) => new(Num(v.X), Num(v.Y), Num(v.Z));

    private static string Hex(Color c) => $"#{(int)Math.Round(c.R * 255):X2}{(int)Math.Round(c.G * 255):X2}{(int)Math.Round(c.B * 255):X2}";

    // =================================================================================================================
    // Interactive viewer
    // =================================================================================================================

    private List<FigureSpec> _list = new();
    private int _index;
    private Figure? _shown;
    private float _yaw = 30f, _pitch = -12f, _dist = 4.5f;
    private Label _hud = null!;

    private void StartInteractive()
    {
        _list = Selected();
        if (_list.Count == 0) { Refuse("nothing to show"); return; }
        BuildStage(this);
        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(12, 10) };
        layer.AddChild(_hud);
        ShowFigure(0);
    }

    private void ShowFigure(int i)
    {
        if (_shown is not null) Despawn(_shown);
        _index = (i % _list.Count + _list.Count) % _list.Count;
        var f = _list[_index];
        var errors = new JsonArray();
        _shown = Spawn(f, errors);
        foreach (var e in errors) GD.PrintErr($"[peoplelab] {f.Id}: {e}");
        _hud.Text = $"{_index + 1}/{_list.Count}  {f.Set} {f.Id}  ({BodyLibraryId(f)}, skin {f.SkinHex})" +
                    (_shown is null ? "  FAILED (see the log)" : $"  lod0 {_shown.Lod0.Stats.Verts}v  apex {_shown.Apex:0.00}") +
                    "\nLEFT/RIGHT figure   drag orbit   wheel zoom   ESC quit";
        Place();
    }

    private void Place()
    {
        var target = new Vector3(0f, 0.45f * (_shown?.Apex ?? 1.7f), 0f);
        Aim(target, new View("free", _yaw, _pitch, 60f, _dist, false));
    }

    public override void _UnhandledInput(InputEvent ev)
    {
        if (_shotDir.Length > 0 || _list.Count == 0) return;
        switch (ev)
        {
            case InputEventMouseMotion m when (m.ButtonMask & MouseButtonMask.Left) != 0:
                _yaw += m.Relative.X * 0.4f;
                _pitch = Math.Clamp(_pitch - m.Relative.Y * 0.3f, -85f, 10f);
                Place();
                break;
            case InputEventMouseButton { Pressed: true } b when b.ButtonIndex == MouseButton.WheelUp:
                _dist = MathF.Max(0.5f, _dist * 0.9f);
                Place();
                break;
            case InputEventMouseButton { Pressed: true } b when b.ButtonIndex == MouseButton.WheelDown:
                _dist = MathF.Min(40f, _dist * 1.1f);
                Place();
                break;
            case InputEventKey { Pressed: true, Echo: false } k:
                switch (k.Keycode)
                {
                    case Key.Right: ShowFigure(_index + 1); break;
                    case Key.Left: ShowFigure(_index - 1); break;
                    case Key.Escape: GetTree().Quit(); break;
                }
                break;
        }
    }
}
