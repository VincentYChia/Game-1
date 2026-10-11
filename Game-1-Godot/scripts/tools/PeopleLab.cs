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
/// W4e, roles, player, motion and flair W5e). Revision 3 (task S6) adds the <c>races</c> set and re-captures <c>bases</c>
/// on the heroic body G (the base row is G since S7a; the set's code did not have to change for it).
///
/// Run: <c>PEOPLE_SHOT=&lt;dir outside the project&gt; [PEOPLE_SHOT_SET=bases|races|families|materials|all] [PEOPLE_RACE=&lt;race&gt;|mix] python
/// launch.py --scene PeopleLab --config Release</c>, windowed (the headless dummy renderer returns no image, CBS fact 13), on Godot 4.4.1. Then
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
///
/// THE RACES SET (spec 12 revision 3, S6): every figure is a look composed for a race (PlayerLook's preview steps with the
/// figure's build, head, tones and layer options) and drawn by a <c>PersonBody</c> of kind Preview through PeopleLibrary,
/// the game's own people path (S5's visible check). PEOPLE_RACE, read through <c>PeopleRace</c> (the one parser), narrows
/// it: a race draws that race alone, "mix" every race the mix can land on, unset every race the kit holds (D93).
///
/// THE FAMILIES AND MATERIALS SETS (spec 12, W2c) draw through the same PersonBody path, each figure a Planoman preview
/// look wearing families exactly as GearLook dresses a D66 preview item: every armor family at every step and variant
/// with the distance rows' REGION masks (the triangles weighted most to the slot's joints, T4's distance half), the
/// shoulder layouts' bare twins (T13), the chest families on the other builds (T11), and one plate figure per material
/// (T3, T5, T33). people_sheet.py turns them into T2, T4, T5, T13 and T33's rows and blind-naming sheet #1.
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
        ("bases", null), ("races", null),
        ("families", null), ("materials", null), ("weapons", "W3e"), ("fp", "W4e"),
        ("roles", "W5e"), ("player", "W5e"), ("motion", "W5e"), ("flair", "W5e"),
    };

    private string _root = "";
    private BodyConfig _cfg = null!;
    private KitCatalog _kitCatalog = null!;
    private PeopleKit _kit = null!;
    private MaterialPaletteConfig _palette = null!;
    private PeopleMotion _motion = null!;
    private LookContext? _ctx;          // PeopleLibrary's one context: the races set's looks (S6)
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
        // The races set draws through PeopleLibrary (the game's people path), so it needs the library open: the six
        // configs through PeopleConfigs and the one LookContext. A set that does not draw races never opens it, so the
        // bases set runs exactly as W1d built it. Unavailable is a refusal, never a stage of placeholders (D54, D61).
        if (_setName is "races" or "families" or "materials" or "all")
        {
            if (!PeopleLibrary.Available) { Refuse($"the people library is unavailable: {PeopleLibrary.Warning}"); return false; }
            _ctx = PeopleLibrary.Context;
        }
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
            var races = _ctx is not null && _setName is "races" or "all" ? RacesSet() : new List<RaceFig>();
            // W2c: the families and materials sets draw through the same PersonBody path as the races set (a Planoman
            // preview look, posed and swapped by the body itself), so they are captured by the same loop below.
            if (_ctx is not null && _setName is "families" or "all") races.AddRange(FamiliesSet());
            if (_ctx is not null && _setName is "materials" or "all") races.AddRange(MaterialsSet());
            if (_ctx is not null)
            {
                // What the races figures were drawn under: the override (D93) and the race-set cameras (the turntable's
                // distance is per figure, 2.6 x its height; the nominal 1.70 is listed).
                _raw["peopleRace"] = PeopleRace.Current ?? "unset";
                _raw["raceTargetY"] = RaceTargetY;
                var rv = new JsonObject();
                foreach (var set in new[] { "t37", "contrast", "lod0", "lod1", "lod2", "wing", "fam", "famlite", "mat" }) rv[set] = ViewsJson(RaceViews(set, 1.70f, 2.6f * 1.70f));
                _raw["raceViews"] = rv;
            }
            _raw["figures"] = _rawFigures;
            GD.Print($"[peoplelab] set={_setName} figures={figures.Count + races.Count} -> {_shotDir}");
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
            for (var i = 0; i < races.Count; i++)
            {
                var f = races[i];
                try { await CaptureRaceFigure(f); }
                catch (Exception ex)
                {
                    exit = 1;
                    var msg = $"[peoplelab] {f.Id}: capture failed: {ex}";
                    Warn(msg);
                    if (_rawFigures[f.Id] is JsonObject rec && rec["errors"] is JsonArray errs) Line(errs, msg);
                }
                if (_rawFigures[f.Id] is JsonObject r && r["errors"] is JsonArray e && e.Count > 0) exit = 1;
                // The record is rewritten every 25 figures and at the end: a run cut off part way keeps what it drew.
                if (i % 25 == 24 || i == races.Count - 1) WriteRaw();
            }
            _raw["warnings"] = new JsonArray(_warnings.Select(w => (JsonNode?)w).ToArray());
            WriteRaw();
            GD.Print($"[peoplelab] wrote {figures.Count + races.Count} figures to {_shotDir}; next: python tools/people_sheet.py \"{_shotDir}\"");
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
    // The races set (revision 3, task S6; spec 12, D90-D110, T36-T41)
    // =================================================================================================================

    // THE RACES SET draws every figure through the game's own people path - PeopleLibrary builds the look (base body,
    // pieces, masks, assembly) and a PersonBody(Preview) attaches it, poses it with the race's motion and wings and
    // swaps its LOD by camera distance - so what the sheets measure is what a preview villager is (S5's visible check: a
    // PersonBody of every race, drawn). The bases set above keeps W1d's raw-recipe path: it is the bare body before any
    // look, and its captures stay comparable with W1d's.

    /// <summary>The orbit target of every races-set game, high and eye-adjacent view: 0.45 of Planoman's 1.70, ONE point
    /// for every figure, so two races in one view are seen by the very same camera (a Nerrus is not looked at from a
    /// higher point than an Arval) and T37's masks differ only by the bodies. The turntable aims at 0.45 of each figure's
    /// own height, as the bases set does, because it frames one figure.</summary>
    private const float RaceTargetY = 0.45f * 1.70f;

    /// <summary>The camera distances at which spec 12 (D109) reads the name features at LOD0, LOD1 and LOD2.</summary>
    private static readonly int[] LodDistances = { 14, 28, 56 };

    /// <summary>The camera distance PersonBody is told while posing a figure at a forced LOD (spec 5.8's player ladder,
    /// which a Preview body reads: A0 to 20 tiles, A1 to 48, A2 to 90, 10% hysteresis): the middle of each band, so the
    /// body's own LOD logic, not a lab override, picks the mesh.</summary>
    private static readonly float[] LodPoseDistance = { 0f, 30f, 60f };

    /// <summary>
    /// T36's list (spec 11.2): per race, the detail layers whose rung is game14 or eye14 (spec 3.1.11's "first reads at"
    /// column, which no data key carries, so it is typed here from the spec, as RaceSilhouetteTests types it), whether
    /// Planoman's hair varies, and the look STATES that read at play distance besides the layers (the Nerrus visor, D105).
    /// Every race's head shapes vary too (the Versyn muzzle is a head). Planoman 12 x 3 builds = 36, Versyn 18 x 3 = 54,
    /// Arval 2 x 3 = 6, Nerrus 3 x 3 = 9, Solteria 8 x 3 = 24 (T37's counts).
    /// </summary>
    private static readonly Dictionary<string, (string[] Layers, bool Hair, string[] States)> Rungs = new(StringComparer.Ordinal)
    {
        ["planoman"] = (Array.Empty<string>(), true, Array.Empty<string>()),
        ["versyn"] = (new[] { "trailers", "crest" }, false, Array.Empty<string>()),
        ["arval"] = (new[] { "ears" }, false, Array.Empty<string>()),
        ["nerrus"] = (new[] { "crown" }, false, new[] { "nerrus.visor" }),
        ["solteria"] = (new[] { "head", "ears", "veil" }, false, Array.Empty<string>()),
    };

    /// <summary>The owner's lineup order (`Line up v3.png`, left to right), so the lab's lineup sits beside the art figure
    /// for figure.</summary>
    private static readonly string[] LineupOrder = { "versyn", "arval", "planoman", "solteria", "nerrus" };

    /// <summary>
    /// One races-set figure. <see cref="Features"/>: a detail layer's option by layer name (others at their default);
    /// <see cref="OmitGroups"/>: piece groups left out (a name feature removed for D109's with-minus-without area);
    /// <see cref="NoLayers"/>: every detail layer left out (T38's feature-free reference; the always-worn pieces stay);
    /// <see cref="States"/>: piece ids worn on top (the Nerrus visor, D105); <see cref="Lod"/>: the LOD the body is posed
    /// at (its PersonBody picks it from the camera distance); <see cref="ViewSet"/>: which cameras (see RaceViews);
    /// <see cref="Members"/>: a group shot (the lineup), each member a figure of its own placed at its offset.
    /// </summary>
    private sealed record RaceFig(string Id, string Group, string Race, string Build, string Head, int Tone, int Accent,
                                  IReadOnlyDictionary<string, string>? Features, IReadOnlyList<string> OmitGroups, bool NoLayers,
                                  string Hair, IReadOnlyList<string> States, float Spread, int Lod, string ViewSet, bool Colour,
                                  IReadOnlyList<(RaceFig Member, Vector3 Offset)>? Members = null, string Set = "races",
                                  IReadOnlyList<WornFamily>? Wear = null, string? ItemMaterial = null, string? RegionSlot = null);

    /// <summary>W2c: one family worn by a families- or materials-set figure: its equipment slot, family, step (1-4) and
    /// variant index into <c>KitFamily.VariantsAt(step)</c> (-1 where the step has none).</summary>
    private sealed record WornFamily(string Slot, string Family, int Step, int Variant);

    /// <summary>A spawned races-set body: its root (at the figure's offset), the PersonBody under it and its pose input.</summary>
    private sealed class RaceBody
    {
        public required RaceFig Fig;
        public required LookRecipe Look;
        public required Node3D Root;
        public required PersonBody Body;
        public PoseInput Input;
        public int Ticks;
    }

    /// <summary>The races the set draws (D93, spec 3.6 revision 3): unset PEOPLE_RACE draws every race the kit holds and
    /// did not refuse (Planoman first, then the races block's order); a race draws that race alone; "mix" every race the
    /// mix can land on (positive weight). Read through PeopleRace, the one parser, never the variable.</summary>
    private static List<string> RacesDrawn(KitCatalog kit)
    {
        if (PeopleRace.Current is { } mode) return PeopleRace.RacesOf(mode, kit).ToList();
        var races = kit.Races.Where(kv => kv.Value.InvalidReason is null).Select(kv => kv.Key).ToList();
        if (!races.Contains(KitCatalog.Planoman)) races.Insert(0, KitCatalog.Planoman);
        return races;
    }

    private static KitRace? BlockOf(KitCatalog kit, string race)
        => race != KitCatalog.Planoman && kit.Races.TryGetValue(race, out var r) && r.InvalidReason is null ? r : null;

    private static IReadOnlyList<string> SkinRamp(KitCatalog kit, string race) => BlockOf(kit, race)?.Tones?.Skin ?? kit.SkinTones;

    /// <summary>The accent tone a villager of this skin tone wears (NpcLook's rule, spec 3.1.10): "skin" pairs the accent
    /// with the skin index, "seed" draws one (the lab shows the first; T38's accent rows show every one), "none" is -1.</summary>
    private static int PairedAccent(KitRace? block, int skin)
        => block?.Tones is not { } t || t.Accent.Count == 0 ? -1
           : t.AccentFrom == "skin" ? Math.Min(skin, t.Accent.Count - 1) : t.AccentFrom == "seed" ? 0 : -1;

    /// <summary>The player's skin index clamped to the race's ramp (spec 4.4 revision 3): the tone a figure that does not
    /// vary tone is drawn in.</summary>
    private int RefTone(string race) => Math.Clamp(_kitCatalog.Player.Skin, 0, Math.Max(0, SkinRamp(_ctx!.Kit, race).Count - 1));

    private (string Build, string Head) PreviewIdentity(string race)
    {
        var kit = _ctx!.Kit;
        var builds = RaceTree.BuildsOf(kit, race);
        return (builds.ContainsKey(PlayerLook.PreviewBuild) ? PlayerLook.PreviewBuild : builds.Keys.First(), RaceTree.HeadsOf(kit, race)[0]);
    }

    private RaceFig Fig(string id, string group, string race, string? build = null, string? head = null, int? tone = null,
                        int? accent = null, IReadOnlyDictionary<string, string>? features = null, IReadOnlyList<string>? omit = null,
                        bool noLayers = false, string hair = "none", IReadOnlyList<string>? states = null, float spread = 0f,
                        int lod = 0, string views = "full", bool colour = true)
    {
        var (b, h) = PreviewIdentity(race);
        var t = tone ?? RefTone(race);
        return new RaceFig(id, group, race, build ?? b, head ?? h, t, accent ?? PairedAccent(BlockOf(_ctx!.Kit, race), t), features,
                           omit ?? Array.Empty<string>(), noLayers, hair, states ?? Array.Empty<string>(), spread, lod, views, colour);
    }

    /// <summary>
    /// Spec 12's races set, in the order it is captured:
    /// <list type="number">
    /// <item><b>tone</b>: every race x build x head x skin tone, bare (the painted underlayer only) with its default
    ///   features, its accent paired as a villager's (the turntable, game8, game14, high14, eye8, eye14 and masks): T38's
    ///   figures and the build and head strips;</item>
    /// <item><b>layer</b>: every detail layer option at the standard build (each other layer at its default), every head
    ///   shape and every state (the Nerrus visor), and Planoman's hair forms;</item>
    /// <item><b>combo</b>: T36's list on every build (T37's figures: Versyn 54, Nerrus 9, Solteria 24, Arval 6, Planoman
    ///   36), masks at game14 and eye14 from the front, three-quarter, side and back; colour at the standard build;</item>
    /// <item><b>accent</b>: every accent tone on the default features (game8, game14, high14), and one figure with no
    ///   detail layer, whose mask is subtracted to find where the features are (T38's accent rows);</item>
    /// <item><b>lod</b>: each race's default figure with and without its piece-borne name features, posed at LOD0, LOD1
    ///   and LOD2 and seen at 14, 28 and 56 tiles from four sides (D109, T40);</item>
    /// <item><b>wings</b>: the Solteria at WingSpread01 0 and 1, front and side (D94, T41);</item>
    /// <item><b>lineup</b>: the five side by side in the owner's order (eye14, game14 and the turntable).</item>
    /// </list>
    /// </summary>
    private List<RaceFig> RacesSet()
    {
        var kit = _ctx!.Kit;
        var races = RacesDrawn(kit);
        var list = new List<RaceFig>();

        foreach (var race in races)
            foreach (var build in RaceTree.BuildsOf(kit, race).Keys)
                foreach (var head in RaceTree.HeadsOf(kit, race))
                    for (var t = 0; t < SkinRamp(kit, race).Count; t++)
                        list.Add(Fig($"tone.{race}.{build}.{head}.t{t}", "tone", race, build, head, t));

        foreach (var race in races)
        {
            var block = BlockOf(kit, race);
            if (block is null)
            {
                foreach (var hair in kit.Hair.Keys) list.Add(Fig($"layer.{race}.hair={hair}", "layer", race, hair: hair));
                continue;
            }
            foreach (var (name, layer) in block.Features)
                foreach (var option in layer.Options.Keys)
                    list.Add(Fig($"layer.{race}.{name}={option}", "layer", race,
                                 features: new Dictionary<string, string>(StringComparer.Ordinal) { [name] = option }));
            var heads = RaceTree.HeadsOf(kit, race);
            if (heads.Count > 1)
                foreach (var head in heads) list.Add(Fig($"layer.{race}.head={head}", "layer", race, head: head));
            foreach (var state in Rungs.GetValueOrDefault(race).States ?? Array.Empty<string>())
                list.Add(Fig($"layer.{race}.state={state}", "layer", race, states: new[] { state }));
        }

        foreach (var race in races)
        {
            if (!Rungs.TryGetValue(race, out var rung)) rung = (Array.Empty<string>(), false, Array.Empty<string>());
            var block = BlockOf(kit, race);
            var axes = rung.Layers.Where(l => block is not null && block.Features.ContainsKey(l))
                                  .Select(l => (Name: l, Options: block!.Features[l].Options.Keys.ToArray())).ToList();
            foreach (var missing in rung.Layers.Where(l => block is null || !block.Features.ContainsKey(l)))
                Warn($"[peoplelab] races: race '{race}' has no detail layer '{missing}' (T36's list); its combinations leave it out");
            var hairs = rung.Hair ? kit.Hair.Keys.ToArray() : new[] { "none" };
            foreach (var build in RaceTree.BuildsOf(kit, race).Keys)
                foreach (var head in RaceTree.HeadsOf(kit, race))
                {
                    var colour = build == PreviewIdentity(race).Build;
                    foreach (var choice in Product(axes, 0))
                        foreach (var hair in hairs)
                        {
                            var label = $"combo.{race}.{build}.{head}" + string.Concat(choice.Select(c => $".{c.Key}={c.Value}"))
                                        + (rung.Hair ? $".hair={hair}" : "");
                            list.Add(Fig(label, "combo", race, build, head, features: choice, hair: hair, views: "t37", colour: colour));
                        }
                    foreach (var state in rung.States)
                        list.Add(Fig($"combo.{race}.{build}.{head}.state={state}", "combo", race, build, head,
                                     states: new[] { state }, views: "t37", colour: colour));
                }
        }

        foreach (var race in races)
        {
            var block = BlockOf(kit, race);
            if (block?.Tones is not { } tones || tones.Accent.Count == 0) continue;
            for (var a = 0; a < tones.Accent.Count; a++)
            {
                var skin = tones.AccentFrom == "skin" ? Math.Min(a, tones.Skin.Count - 1) : RefTone(race);
                list.Add(Fig($"accent.{race}.a{a}", "accent", race, tone: skin, accent: a, views: "contrast"));
            }
            list.Add(Fig($"accent.{race}.bare", "accent", race, noLayers: true, views: "contrast", colour: false));
        }

        foreach (var race in races.Where(r => BlockOf(kit, r) is not null))
        {
            var block = BlockOf(kit, race)!;
            var groups = block.NameFeature.SelectMany(set => set).Where(m => m.StartsWith("group:", StringComparison.Ordinal))
                                          .Select(m => m["group:".Length..]).Distinct(StringComparer.Ordinal).ToArray();
            for (var lod = 0; lod < 3; lod++)
            {
                list.Add(Fig($"lod.{race}.with.L{lod}", "lod", race, lod: lod, views: "lod" + lod));
                // A name feature that is base anatomy (the Arval teardrop, the Solteria blades: "part:" members) cannot be
                // taken off a shipped body (T40 removes it from a test-only row, never here), so only piece-borne name
                // features get a "without" figure; the sheet says which.
                if (groups.Length > 0)
                    list.Add(Fig($"lod.{race}.without.L{lod}", "lod", race, omit: groups, lod: lod, views: "lod" + lod, colour: false));
            }
        }

        if (races.Contains("solteria") && BlockOf(kit, "solteria") is not null)
            foreach (var s in new[] { 0f, 1f })
                list.Add(Fig($"wings.solteria.s{s:0}", "wings", "solteria", spread: s, views: "wing"));

        var lined = LineupOrder.Where(races.Contains).Concat(races.Where(r => !LineupOrder.Contains(r))).ToList();
        if (lined.Count > 1)
        {
            // Two group shots. Front: the members along z, every body facing +x; a camera on +x looking back at them has
            // -z on its right (its basis x is up x back = -z), so the first in the owner's order stands at the largest z
            // and reads leftmost, as in the art. Side: the members along x, every one in profile to a camera on +z, whose
            // right is +x, so the first stands at the smallest x. One body width and a little apart, never overlapping.
            const float gap = 1.25f;
            float At(int i) => gap * (i - 0.5f * (lined.Count - 1));
            var front = lined.Select((r, i) => (Fig($"lineup.{r}", "lineup", r), new Vector3(0f, 0f, -At(i)))).ToList();
            var side = lined.Select((r, i) => (Fig($"lineup.{r}", "lineup", r), new Vector3(At(i), 0f, 0f))).ToList();
            list.Add(new RaceFig("lineup", "lineup", "lineup", "", "", 0, -1, null, Array.Empty<string>(), false, "none",
                                 Array.Empty<string>(), 0f, 0, "lineup", true, front));
            list.Add(new RaceFig("lineup.side", "lineup", "lineup", "", "", 0, -1, null, Array.Empty<string>(), false, "none",
                                 Array.Empty<string>(), 0f, 0, "lineupSide", true, side));
        }
        return list;
    }

    // =================================================================================================================
    // The families and materials sets (task W2c; spec 12, T2, T3, T4, T5, T11, T13, T33)
    // =================================================================================================================

    /// <summary>
    /// The joint set of each armor slot's REGION mask (spec 11.1 T4's distance half, D37's arm-subset rule over another
    /// set): a region mask is the look's triangles whose three vertices are weighted most to one of these joints. Typed
    /// here from the spec, as StepVisibilityTests types them for its headless replica, so the captures and the replica cut
    /// one window.
    /// </summary>
    private static readonly Dictionary<string, string[]> RegionJoints = new(StringComparer.Ordinal)
    {
        ["chestplate"] = new[] { "spine.0", "spine.1", "spine.2", "neck.0", "arm.R.0", "arm.L.0", "leg.R.0", "leg.L.0" },
        ["helmet"] = new[] { "neck.0", "head.0", "jaw.0" },
        ["gauntlets"] = new[] { "arm.R.1", "arm.R.2", "arm.L.1", "arm.L.2" },
        ["leggings"] = new[] { "leg.R.0", "leg.R.1", "leg.R.2", "leg.L.0", "leg.L.1", "leg.L.2" },
        ["boots"] = new[] { "leg.R.1", "leg.R.2", "leg.L.1", "leg.L.2" },
    };

    /// <summary>The distance rows' views (spec 12: game14 and eye14, front and three-quarter, at the 1080-px frame); a
    /// figure with a region slot gets a region mask in each.</summary>
    private static readonly HashSet<string> DistanceViews = new(StringComparer.Ordinal) { "game14_front", "game14_tq", "eye14", "eye14_tq" };

    /// <summary>
    /// The families set (spec 12, W2c), every figure a Planoman preview look drawn by a PersonBody, bald (hair would
    /// stand in for a hood or cap), in the player's underlayer tint:
    /// <list type="number">
    /// <item><b>empty</b>: nothing worn (T2's empty-chest-slot rows, D88);</item>
    /// <item><b>family</b>: every family of every armor slot (a race-only family is W2e's), at every step and every
    ///   variant, standard build: the thirteen views of the bases set plus the distance rows, colour and masks, and the
    ///   region masks of the family's slot in the distance views (T2, T4 both halves, T1 sheet #1);</item>
    /// <item><b>shoulderbare</b>: each shoulder layout's twin with its shoulder pieces left out (the robe's T3 mantle without
    ///   its mantle), masks only: what T13's shoulder rows measure the layout against ("past the sleeve");</item>
    /// <item><b>build</b>: every chest family at every step on the slim and broad builds, masks only (T11's sheet, D23).</item>
    /// </list>
    /// </summary>
    private List<RaceFig> FamiliesSet()
    {
        var kit = _ctx!.Kit;
        var list = new List<RaceFig>();
        RaceFig Worn(string id, string group, IReadOnlyList<WornFamily> wear, string? region, string build = "standard",
                     string views = "fam", bool colour = true, IReadOnlyList<string>? omit = null)
            => Fig(id, group, KitCatalog.Planoman, build: build, omit: omit, views: views, colour: colour)
               with { Set = "families", Wear = wear, RegionSlot = region };

        list.Add(Worn("fam.empty", "empty", Array.Empty<WornFamily>(), "chestplate"));
        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, fam) in fams)
            {
                if (fam.Races.Count > 0) continue;
                for (var step = 1; step <= 4; step++)
                {
                    var n = fam.VariantsAt(step).Count;
                    for (var v = n == 0 ? -1 : 0; v < Math.Max(n, 0); v++)
                        list.Add(Worn($"fam.{slot}.{name}.s{step}.v{v}", "family", new[] { new WornFamily(slot, name, step, v) }, slot));
                }
            }

        // T13's shoulder layouts (spec 11.1): light v1 and v2 (one pad), padded and mail (two pads), heavy at step 1
        // (pauldrons) and step 4 (great pauldrons), the robe's step-3 mantle; light v0 is "none".
        (string Family, int Step, int Variant, string Group)[] layouts =
        {
            ("light", 1, 1, "shoulder"), ("light", 1, 2, "shoulder"), ("padded", 1, -1, "shoulder"), ("mail", 1, -1, "shoulder"),
            ("heavy", 1, 0, "shoulder"), ("heavy", 4, 0, "shoulder"), ("robes", 3, 0, "mantle"),
        };
        foreach (var (family, step, variant, group) in layouts)
            list.Add(Worn($"fam.shoulder.{family}.s{step}.v{variant}.bare", "shoulderbare",
                          new[] { new WornFamily("chestplate", family, step, variant) }, "chestplate", views: "famlite", colour: false,
                          omit: new[] { group }));

        foreach (var build in new[] { "slim", "broad" })
            foreach (var (name, fam) in kit.Families["chestplate"].Where(kv => kv.Value.Races.Count == 0))
                for (var step = 1; step <= 4; step++)
                {
                    var v = fam.VariantsAt(step).Count == 0 ? -1 : 0;
                    list.Add(Worn($"fam.build.{build}.{name}.s{step}", "build", new[] { new WornFamily("chestplate", name, step, v) },
                                  "chestplate", build: build, views: "famlite", colour: false));
                }
        return list;
    }

    /// <summary>
    /// The materials set (spec 12, W2c): one plate figure in every material of material-palette.json (the heavy family
    /// of every armor slot at step 1, every item-material surface in that material), seen in T5's contrast views at noon
    /// and up close (T3: the outline never changes; T5: every material passes edge contrast; T33's lit row: every two
    /// plate figures at least 10 apart in CIELAB at game14). A sword in every material is the held items' (W3e), whose
    /// models do not exist yet; the sheet says so.
    /// </summary>
    private List<RaceFig> MaterialsSet()
    {
        var kit = _ctx!.Kit;
        var plate = new[] { "helmet", "chestplate", "gauntlets", "leggings", "boots" }
            .Select(slot => new WornFamily(slot, "heavy", 1, kit.Families[slot]["heavy"].VariantsAt(1).Count == 0 ? -1 : 0)).ToArray();
        return _palette.Materials.Keys
            .Select(m => Fig($"mat.{m}", "material", KitCatalog.Planoman, views: "mat") with { Set = "materials", Wear = plate, ItemMaterial = m })
            .ToList();
    }

    /// <summary>
    /// A region mask's mesh (spec 11.1 T4, D37's subset rule): the look's LOD0 triangles whose three vertices are each
    /// weighted most to one of <paramref name="joints"/>, on the body's own skeleton and skin, drawn with the mask shader,
    /// as a sibling of the body's mesh. WHY from the uploaded LOD0 surface and the same skin: the region then rides exactly
    /// the pose the full mask was taken in, and is cut from what was drawn, not from a second assembly that could differ.
    /// </summary>
    private static MeshInstance3D RegionMesh(RaceBody b, IReadOnlyList<string> joints)
    {
        var asset = b.Body.Asset!;
        var body = b.Body.MeshInstance!;
        var arrays = asset.Lods[0].SurfaceGetArrays(0);
        var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        var perVertex = verts.Length == 0 ? 4 : bones.Length / verts.Length;
        var ids = asset.Rig.JointIds.ToList();
        var set = joints.Select(j => ids.IndexOf(j)).Where(j => j >= 0).ToHashSet();
        var inRegion = new bool[verts.Length];
        for (var v = 0; v < verts.Length; v++)
        {
            var best = -1;
            var w = -1f;
            for (var k = 0; k < perVertex; k++)
                if (weights[v * perVertex + k] > w) { w = weights[v * perVertex + k]; best = bones[v * perVertex + k]; }
            inRegion[v] = set.Contains(best);
        }
        var kept = new List<int>();
        for (var t = 0; t + 2 < index.Length; t += 3)
            if (inRegion[index[t]] && inRegion[index[t + 1]] && inRegion[index[t + 2]])
                kept.AddRange(new[] { index[t], index[t + 1], index[t + 2] });
        var mesh = new ArrayMesh();
        if (kept.Count > 0)
        {
            var outArrays = new global::Godot.Collections.Array();
            outArrays.Resize((int)Mesh.ArrayType.Max);
            outArrays[(int)Mesh.ArrayType.Vertex] = verts;
            outArrays[(int)Mesh.ArrayType.Normal] = arrays[(int)Mesh.ArrayType.Normal];
            outArrays[(int)Mesh.ArrayType.Bones] = bones;
            outArrays[(int)Mesh.ArrayType.Weights] = weights;
            outArrays[(int)Mesh.ArrayType.Index] = kept.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, outArrays, null, null,
                                      perVertex == 8 ? Mesh.ArrayFormat.FlagUse8BoneWeights : 0);
        }
        var mi = new MeshInstance3D { Name = "region", Mesh = mesh, Skin = asset.Skin, MaterialOverride = BodyShaders.Mask, Transform = body.Transform };
        body.GetParent().AddChild(mi);
        mi.Skeleton = mi.GetPathTo(b.Body.Skeleton!);
        return mi;
    }

    private static IEnumerable<Dictionary<string, string>> Product(List<(string Name, string[] Options)> axes, int i)
    {
        if (i == axes.Count) { yield return new Dictionary<string, string>(StringComparer.Ordinal); yield break; }
        foreach (var o in axes[i].Options)
            foreach (var rest in Product(axes, i + 1))
            {
                var d = new Dictionary<string, string>(StringComparer.Ordinal) { [axes[i].Name] = o };
                foreach (var kv in rest) d[kv.Key] = kv.Value;
                yield return d;
            }
    }

    /// <summary>
    /// The cameras of a view set (spec 12's table and T37's eight views). full: the bases set's thirteen (spec 12);
    /// t37: game14 (FOV 72, pitch -18.3) and eye14 (90 h, level, 1.55 up), each from the front (yaw 0, the figure's face),
    /// three-quarter (45), side (90) and back (180); contrast: T5's game8, game14 and high14; lodN: the game camera from
    /// the four sides at LOD N's distances (LOD0 at 14, 28 and 56, so LOD1 and LOD2 compare against LOD0 at their own
    /// scale, D109); wing: the turntable front and side and game14 and eye14 front and side; lineup: eye14 front,
    /// game14 (yaw 20) and front, and the turntable about the group; lineupSide: eye14 and game14 from the side, the
    /// members standing in a row across that camera.
    /// </summary>
    private static List<View> RaceViews(string set, float height, float turnDist)
    {
        var eye = VerticalFov(EyeFovH);
        (string Name, float Yaw)[] sides = { ("front", 0f), ("tq", 45f), ("side", 90f), ("back", 180f) };
        switch (set)
        {
            case "full": return Views(height);
            case "t37":
                return sides.Select(s => new View($"game14_{s.Name}", s.Yaw, -18.3f, 72f, 14f, false))
                            .Concat(sides.Select(s => new View($"eye14_{s.Name}", s.Yaw, 0f, eye, 14f, true))).ToList();
            case "contrast":
                return new List<View> { new("game8", 20f, -18.3f, 72f, 8f, false), new("game14", 20f, -18.3f, 72f, 14f, false),
                                        new("high14", 20f, -55f, 72f, 14f, false) };
            case "lod0": case "lod1": case "lod2":
            {
                var lod = set[3] - '0';
                var dists = lod == 0 ? LodDistances : new[] { LodDistances[lod] };
                return dists.SelectMany(d => sides.Select(s => new View($"lod{lod}_d{d}_{s.Name}", s.Yaw, -18.3f, 72f, d, false))).ToList();
            }
            case "wing":
                return new List<View>
                {
                    new("turn_000", 0f, -8f, 60f, turnDist, false), new("turn_090", 90f, -8f, 60f, turnDist, false),
                    new("game14_front", 0f, -18.3f, 72f, 14f, false), new("game14_side", 90f, -18.3f, 72f, 14f, false),
                    new("eye14_front", 0f, 0f, eye, 14f, true), new("eye14_side", 90f, 0f, eye, 14f, true),
                };
            case "lineup":
                return TurnYaws.Select(y => new View($"turn_{y:000}", y, -8f, 60f, turnDist, false))
                               .Concat(new View[]
                               {
                                   new("eye14_front", 0f, 0f, eye, 14f, true), new("game14", 20f, -18.3f, 72f, 14f, false),
                                   new("game14_front", 0f, -18.3f, 72f, 14f, false),
                               }).ToList();
            case "lineupSide":
                return new List<View> { new("eye14_side", 90f, 0f, eye, 14f, true), new("game14_side", 90f, -18.3f, 72f, 14f, false) };
            case "fam":
                // W2c (spec 12 families): the bases set's thirteen views, then the distance rows' front and three-quarter
                // views (eye14, yaw 0, is already among the thirteen).
                // The close half's eye8 is read from the three-quarter and the back as well: a step that adds a piece
                // on the back (the half-cape, a heel spur, an elbow cop) changes nothing a front view can see.
                return Views(height).Concat(new View[]
                {
                    new("game14_front", 0f, -18.3f, 72f, 14f, false), new("game14_tq", 45f, -18.3f, 72f, 14f, false),
                    new("eye14_tq", 45f, 0f, eye, 14f, true), new("eye8_tq", 45f, 0f, eye, 8f, true),
                    new("eye8_back", 180f, 0f, eye, 8f, true),
                }).ToList();
            case "famlite":
                // W2c: a figure measured, not reviewed in colour (the other builds' chests, the shoulder twins): T2's three
                // views and the distance rows.
                return new List<View>
                {
                    new("game14", 20f, -18.3f, 72f, 14f, false), new("game14_front", 0f, -18.3f, 72f, 14f, false),
                    new("game14_tq", 45f, -18.3f, 72f, 14f, false), new("eye14", 0f, 0f, eye, 14f, true),
                    new("eye14_tq", 45f, 0f, eye, 14f, true),
                };
            case "mat":
                // W2c (spec 12 materials, T5, T33): T5's three contrast views at noon and the close view.
                return new List<View>
                {
                    new("game8", 20f, -18.3f, 72f, 8f, false), new("game14", 20f, -18.3f, 72f, 14f, false),
                    new("high14", 20f, -55f, 72f, 14f, false), new("eye8", 0f, 0f, eye, 8f, true),
                };
            default: throw new ArgumentException($"no races view set '{set}'");
        }
    }

    /// <summary>
    /// The look of one figure, composed as PlayerLook composes a preview race (spec 4.4 revision 3) but with the build,
    /// head, tones and layer options the figure names: the race's identity pieces (Planoman's hair form; the other races
    /// wear none), each detail layer's option, the always-worn pieces and any state, then the race's replacements, hide
    /// rules, placement parameters and sort through LookOutfit.Finish (<see cref="CoreLookSteps"/>), the wings' yield, and
    /// the splay of a bare body plus the race's restSplayAddDeg. Unmuted, no flair, no mark: a preview of the race as a
    /// player would see one, the painted underlayer in the player's tint.
    /// </summary>
    private LookRecipe ComposeLook(RaceFig f)
    {
        var ctx = _ctx!;
        var kit = ctx.Kit;
        var block = BlockOf(kit, f.Race);
        var pieces = new List<LookPiece>();
        if (f.Hair != "none")
        {
            var table = block?.Hair ?? kit.Hair;
            if (!table.TryGetValue(f.Hair, out var hairIds)) throw new InvalidOperationException($"race '{f.Race}' has no hair '{f.Hair}'");
            // PlayerLook.IdentityPieces' rule: a hair piece takes the look's hair tone (material ""), no slot, no parameter.
            pieces.AddRange(hairIds.Select(id => KitPieceOf(kit, id, "")));
        }
        if (block is not null)
        {
            if (!f.NoLayers)
                foreach (var (name, layer) in block.Features)
                {
                    var option = f.Features is not null && f.Features.TryGetValue(name, out var chosen) ? chosen : layer.Default;
                    if (!layer.Options.TryGetValue(option, out var ids)) throw new InvalidOperationException($"race '{f.Race}' layer '{name}' has no option '{option}'");
                    pieces.AddRange(ids.SelectMany(KitCatalog.Expand).Select(id => KitPieceOf(kit, id, null)));
                }
            pieces.AddRange(block.Always.SelectMany(KitCatalog.Expand).Select(id => KitPieceOf(kit, id, null)));
        }
        pieces.AddRange(f.States.SelectMany(KitCatalog.Expand).Select(id => KitPieceOf(kit, id, null)));
        // W2c: the families a families- or materials-set figure wears, each family's pieces at its step and variant as
        // GearLook lists them for a D66 preview item (spec 4.2, D66): the item's material is the figure's, else the
        // family's base material (the preview default where the family is the item's own); a trim or hum surface bakes
        // the item's material, every other surface the family's body material, a piece's fixed material wins.
        float? chestSplay = null;
        foreach (var w in f.Wear ?? Array.Empty<WornFamily>())
        {
            var fam = kit.Families[w.Slot][w.Family];
            var item = f.ItemMaterial ?? (fam.BaseMaterial == "item" ? ctx.Gear.PreviewDefaults.ItemMaterial : fam.BaseMaterial);
            var body = fam.BaseMaterial == "item" ? item : fam.BaseMaterial;
            foreach (var id in kit.PiecesFor(fam, w.Step, w.Variant))
            {
                var kp = kit.Pieces[id];
                var material = kp.Material ?? (kp.Surface is "trim" or "hum" ? item : kp.Surface == "hair" ? "" : body);
                pieces.Add(new LookPiece(id, material, kp.Layer, kp.Slot, kp.Surface, kp.EquipSlot, ""));
            }
            if (w.Slot == "chestplate") chestSplay = (float)fam.ArmSplayDeg;
        }
        if (f.OmitGroups.Count > 0)
            pieces = pieces.Where(p => kit.Pieces[p.PieceId].Group is not { } g || !f.OmitGroups.Contains(g)).ToList();
        var finished = CoreLookSteps.Finish(pieces, f.Race, f.Build, f.Head, ctx);
        var (wingOut, wingBack) = CoreLookSteps.WingYield(block, finished);
        return new LookRecipe
        {
            KitVersion = kit.KitVersion, Race = f.Race, Build = f.Build, Head = f.Head, SkinTone = f.Tone, AccentTone = f.Accent,
            HairTone = kit.Player.HairTone, UnderlayerTint = kit.Player.Underlayer, Muted = false,
            ArmSplayDeg = (chestSplay ?? PlayerLook.DefaultSplayDeg) + (float)(block?.RestSplayAddDeg ?? 0), WingOutDeg = wingOut, WingBackDeg = wingBack,
            Pieces = finished, Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = false, DevMarker = false,
            Notices = Array.Empty<string>(),
        };
    }

    /// <summary>A kit piece as a look candidate (LookRace.Pieces' rule: its fixed material, else <paramref name="material"/>
    /// or "", no equipment slot, no parameter: Finish sets the parameters).</summary>
    private static LookPiece KitPieceOf(KitCatalog kit, string id, string? material)
    {
        if (!kit.Pieces.TryGetValue(id, out var kp)) throw new InvalidOperationException($"humanoid-kit.json has no piece '{id}'");
        return new LookPiece(id, material ?? kp.Material ?? "", kp.Layer, kp.Slot, kp.Surface, "", "");
    }

    /// <summary>
    /// The two look steps Core keeps internal (<c>LookOutfit.Finish</c> on a race, <c>LookRace.WingYield</c>), reached by
    /// name. WHY reflection rather than a copy: spec 4.4's rule is ONE implementation of the race's replacements, hide
    /// rules, placement parameters and sort, so a figure this lab draws is exactly a look the game would compose with
    /// those choices; a copy here could drift and the sheets would still look plausible. The visual suite (EnvelopeTests'
    /// CoreLooks) and the headless people mode reach the same two methods the same way; a renamed method throws, naming
    /// it, and the run fails loudly instead of drawing something else.
    /// </summary>
    private static class CoreLookSteps
    {
        private static readonly System.Reflection.Assembly Core = typeof(LookContext).Assembly;
        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                                                          | System.Reflection.BindingFlags.Static;

        private static System.Reflection.MethodInfo Method(string type, string name, int parameters)
            => Core.GetType(type, throwOnError: true)!.GetMethods(Any).SingleOrDefault(m => m.Name == name && m.GetParameters().Length == parameters)
               ?? throw new InvalidOperationException($"{type}.{name} with {parameters} parameters is gone; the race look steps have one implementation (spec 4.4)");

        private static readonly Lazy<System.Reflection.MethodInfo> FinishM = new(() => Method("Game1.Core.Looks.LookOutfit", "Finish", 6));
        private static readonly Lazy<System.Reflection.MethodInfo> WingYieldM = new(() => Method("Game1.Core.Looks.LookRace", "WingYield", 2));

        public static IReadOnlyList<LookPiece> Finish(IEnumerable<LookPiece> pieces, string race, string build, string head, LookContext ctx)
            => (IReadOnlyList<LookPiece>)FinishM.Value.Invoke(null, new object?[] { pieces.ToList(), race, build, ctx, head, null })!;

        public static (float Out, float Back) WingYield(KitRace? block, IReadOnlyList<LookPiece> finished)
        {
            var t = (ValueTuple<float, float>)WingYieldM.Value.Invoke(null, new object?[] { block, finished })!;
            return (t.Item1, t.Item2);
        }
    }

    /// <summary>Spawns a PersonBody(Preview) for one look under a root at <paramref name="offset"/>; it is not Ready until
    /// PeopleLibrary has built the look and a tick attaches it (<see cref="WaitReady"/>).</summary>
    private RaceBody SpawnRace(RaceFig f, LookRecipe look, Vector3 offset)
    {
        var root = new Node3D { Name = "race_" + f.Id.Replace('.', '_').Replace('=', '_'), Position = offset };
        _stage.AddChild(root);
        var body = PersonBody.Create(look, PersonKind.Preview, 0f);
        body.WingSpread01 = f.Spread;   // S5: the body's own unfurl reaches the solver, not PeopleInput's
        root.AddChild(body);
        return new RaceBody
        {
            Fig = f, Look = look, Root = root, Body = body,
            Input = new PoseInput
            {
                Dt = Dt, RootWorld = offset, CameraDistance = 0f, FacingDeg = 0f, AttackAngleDeg = 0f,
                Ai = BodyAiState.Idle, Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, Alive = true,
                SpeedNominal = 6f, HpFrac = 1f, StatusHue = Colors.White,
                // The race's motion and wings are lent by the body itself each tick (spec 5.8 revision 3); this input
                // carries only what a driver knows: the kit's one bind (D101) and the look's splay.
                People = new PeopleInput
                {
                    Motion = PeopleLibrary.MotionFor(look.Race) ?? _motion, BindSplayDeg = (float)_kitCatalog.BindSplayDeg,
                    ArmSplayDeg = look.ArmSplayDeg,
                },
            },
        };
    }

    /// <summary>
    /// One tick of one body. The tick number is the BODY's own count of posed ticks (1, 2, ... from its first Ready
    /// tick), never a lab-wide counter: how many frames a look takes to build is wall-clock work on the people pump, and
    /// a counter that ran on through the wait would hand the solver a different tick (and so a different idle phase and
    /// A1 schedule) on every run, so the same figure would be posed differently from capture to capture. Before Ready
    /// every call is tick 1: those that find the look unbuilt pose nothing, and the one that attaches the body is its
    /// first solve, so the body's ticks run 1, 2, 3 ... whatever the wait was.
    /// </summary>
    private static void TickRace(RaceBody b, float cameraDistance)
    {
        var ready = b.Body.Ready;
        b.Input.Tick = ready ? ++b.Ticks : 1;
        b.Input.CameraDistance = cameraDistance;
        b.Body.Tick(b.Input, new PersonFrame(null, FirstPersonCell.Show, 0f, 60));
        // The call that attached the body also solved it, as tick 1 (PersonBody.Tick attaches, then solves).
        if (!ready && b.Body.Ready) b.Ticks = 1;
    }

    /// <summary>Ticks every body once a frame until all are Ready (their looks built by the people pump and attached), at
    /// most <paramref name="seconds"/> of frames. False on a timeout or a failed build (the library logs why).</summary>
    private async Task<bool> WaitReady(IReadOnlyList<RaceBody> bodies, double seconds = 180)
    {
        var start = Time.GetTicksMsec();
        while (bodies.Any(b => !b.Body.Ready))
        {
            foreach (var b in bodies) TickRace(b, 0f);
            if (Time.GetTicksMsec() - start > seconds * 1000) return false;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return true;
    }

    /// <summary>
    /// One races-set figure (or the lineup): looks composed, PersonBodies spawned and waited for, posed at rest (the bases
    /// set's five ticks at LOD0, then three at the figure's LOD distance so the body's own ladder swaps the mesh), then
    /// every view in colour (noon) and as a mask, into <c>&lt;shot&gt;/races/&lt;id&gt;/</c>. The record carries what the sheet
    /// groups and scales by: the facts, the look's MeshKey and pieces, the LOD drawn, the vertex counts, the apex
    /// (wingless, spec 5.8), the stored crown (<c>hit.height</c>, the body's crown T37's B and C crop at), the joints'
    /// world positions and, per view, their projections, the ground point, the crown point and the pixel scale.
    /// </summary>
    private async Task CaptureRaceFigure(RaceFig f)
    {
        var dir = Path.Combine(_shotDir, f.Set, f.Id);
        Directory.CreateDirectory(dir);
        string P(string name) => Path.Combine(dir, name + ".png");
        var errors = new JsonArray();
        var rec = new JsonObject
        {
            ["set"] = f.Set, ["group"] = f.Group, ["race"] = f.Race, ["build"] = f.Build, ["head"] = f.Head, ["tone"] = f.Tone,
            ["accent"] = f.Accent, ["hair"] = f.Hair, ["spread"] = f.Spread, ["lod"] = f.Lod, ["viewSet"] = f.ViewSet,
            ["noLayers"] = f.NoLayers, ["errors"] = errors,
        };
        if (f.Features is not null)
        {
            var feats = new JsonObject();
            foreach (var (k, v) in f.Features.OrderBy(kv => kv.Key, StringComparer.Ordinal)) feats[k] = v;
            rec["features"] = feats;
        }
        rec["omit"] = new JsonArray(f.OmitGroups.Select(g => (JsonNode?)g).ToArray());
        rec["states"] = new JsonArray(f.States.Select(s => (JsonNode?)s).ToArray());
        if (f.Wear is not null)
        {
            // W2c: what the figure wears (each family's slot, step and variant), the item material and the joint set of
            // its region masks, so the sheet groups and windows by the record, never by parsing the id.
            rec["wear"] = new JsonArray(f.Wear.Select(w => (JsonNode?)new JsonObject
            {
                ["slot"] = w.Slot, ["family"] = w.Family, ["step"] = w.Step, ["variant"] = w.Variant,
            }).ToArray());
            rec["itemMaterial"] = f.ItemMaterial;
            rec["region"] = f.RegionSlot;
        }
        _rawFigures[f.Id] = rec;

        var kit = _ctx!.Kit;
        var members = f.Members ?? new List<(RaceFig, Vector3)> { (f, Vector3.Zero) };
        var bodies = new List<RaceBody>();
        try
        {
            foreach (var (m, offset) in members)
            {
                LookRecipe look;
                try { look = ComposeLook(m); }
                catch (Exception ex)
                {
                    Line(errors, $"{m.Id}: look not composed: {ex.GetType().Name}: {ex.Message}");
                    continue;
                }
                bodies.Add(SpawnRace(m, look, offset));
            }
            if (bodies.Count == 0) return;
            if (!await WaitReady(bodies))
            {
                foreach (var b in bodies.Where(b => !b.Body.Ready))
                    Line(errors, $"{b.Fig.Id}: the PersonBody never became Ready (look {b.Look.MeshKey:x16}; see the [people] warnings)");
                return;
            }
            for (var t = 0; t < RestTicks; t++) foreach (var b in bodies) TickRace(b, LodPoseDistance[0]);
            if (f.Lod > 0) for (var t = 0; t < 3; t++) foreach (var b in bodies) TickRace(b, LodPoseDistance[f.Lod]);
            foreach (var b in bodies)
            {
                // A Preview body shows the player's nameplate; a capture is of the body alone.
                b.Body.NameplateText = "";
                if ((int)b.Body.Lod != f.Lod) Line(errors, $"{b.Fig.Id}: posed at LOD {(int)b.Body.Lod}, wanted {f.Lod}");
            }

            var recMembers = new JsonArray();
            foreach (var b in bodies) recMembers.Add(MemberRecord(b));
            rec["members"] = recMembers;
            var first = bodies[0];
            var asset = first.Body.Asset!;
            rec["meshKey"] = first.Look.MeshKey.ToString("x16");
            rec["apex"] = first.Body.Apex;
            rec["crown"] = f.Members is null ? Num(RaceTree.HitOf(kit, f.Race, f.Build).Height) : null;
            rec["verts"] = new JsonArray(asset.Stats.Select(s => (JsonNode?)s.Verts).ToArray());
            rec["skinHex"] = f.Members is null ? SkinRamp(kit, f.Race)[f.Tone] : null;
            rec["accentHex"] = f.Members is null && f.Accent >= 0 && BlockOf(kit, f.Race)?.Tones is { } tn ? tn.Accent[f.Accent] : null;
            rec["joints"] = JointsJson(first);

            // The turntable frames the tallest thing drawn (the wings' arch and a crown included), 2.6 x its height as
            // spec 12 says; a group's turntable also fits its width.
            var top = bodies.Max(b => b.Body.Asset!.Rest.Bounds.End.Y - b.Body.Asset!.Rig.Crouch);
            var width = members.Count > 1 ? members.Max(m => MathF.Max(MathF.Abs(m.Item2.Z), MathF.Abs(m.Item2.X))) * 2f + 1.5f : 0f;
            // A square frame at FOV 60 is 1.15 x its distance across: the group's width fits at 0.95 x it.
            var turnDist = MathF.Max(2.6f * top, 0.95f * width);
            var views = RaceViews(f.ViewSet, top, turnDist);
            var shots = new JsonArray();
            var proj = new JsonObject();
            Vector3 Target(View v) => new(0f, v.Name.StartsWith("turn_", StringComparison.Ordinal) ? 0.45f * top : RaceTargetY, 0f);
            _day?.SetFraction(NoonFraction);
            SetMaskModeRace(false, bodies);
            foreach (var v in views)
            {
                Aim(Target(v), v);
                proj[v.Name] = ProjectRace(first, f.Members is null ? RaceTree.HitOf(kit, f.Race, f.Build).Height : 0.0);
                if (!f.Colour) continue;
                await Shot(P(v.Name));
                shots.Add((JsonNode?)v.Name);
            }
            rec["proj"] = proj;
            SetMaskModeRace(true, bodies);
            foreach (var v in views)
            {
                Aim(Target(v), v);
                await Shot(P("mask_" + v.Name));
                shots.Add((JsonNode?)("mask_" + v.Name));
            }
            if (f.RegionSlot is { } regionSlot && f.Members is null)
            {
                // T4's distance half (spec 11.1, 12): the REGION mask of the figure in the four distance views - only the
                // triangles whose three vertices are weighted most to a joint of the slot's set, drawn from the look's own
                // LOD0 arrays on the body's own skeleton, so the region rides exactly the pose the full mask was taken in.
                var region = RegionMesh(first, RegionJoints[regionSlot]);
                first.Body.MeshInstance!.Visible = false;
                foreach (var v in views.Where(v => DistanceViews.Contains(v.Name)))
                {
                    Aim(Target(v), v);
                    await Shot(P("rmask_" + v.Name));
                    shots.Add((JsonNode?)("rmask_" + v.Name));
                }
                first.Body.MeshInstance!.Visible = true;
                region.QueueFree();
            }
            SetMaskModeRace(false, bodies);
            rec["shots"] = shots;
            GD.Print($"[peoplelab] {f.Id}: {string.Join(" ", bodies.Select(b => $"{b.Look.Race}.{b.Look.Build}.{b.Look.Head} key={b.Look.MeshKey:x16} lod{(int)b.Body.Lod}"))}");
        }
        finally
        {
            foreach (var b in bodies)
            {
                b.Root.Visible = false;
                b.Root.QueueFree();
            }
        }
    }

    private static JsonObject MemberRecord(RaceBody b)
    {
        var a = b.Body.Asset!;
        return new JsonObject
        {
            ["id"] = b.Fig.Id, ["race"] = b.Look.Race, ["build"] = b.Look.Build, ["head"] = b.Look.Head,
            ["meshKey"] = b.Look.MeshKey.ToString("x16"), ["lod"] = (int)b.Body.Lod, ["apex"] = Num(b.Body.Apex),
            ["offset"] = Vec(b.Root.Position), ["pieces"] = new JsonArray(b.Look.Pieces.Select(p => (JsonNode?)(p.PieceId + (p.Param.Length > 0 ? "#" + p.Param : ""))).ToArray()),
            ["verts"] = new JsonArray(a.Stats.Select(s => (JsonNode?)s.Verts).ToArray()),
            ["boundsMax"] = Vec(a.Rest.Bounds.End), ["crouch"] = Num(a.Rig.Crouch),
        };
    }

    /// <summary>Every joint's world position: the solver's body-space globals under BodyLocal, under the figure's root
    /// (Spawn's rule for the bases set, from the PersonBody's own solver).</summary>
    private static Vector3[] JointWorld(RaceBody b)
    {
        var s = b.Body.Solver!;
        var g = s.JointGlobals;
        var w = new Vector3[g.Length];
        for (var j = 0; j < g.Length; j++) w[j] = b.Root.Transform * (s.BodyLocal * g[j].Origin);
        return w;
    }

    private static JsonObject JointsJson(RaceBody b)
    {
        var ids = b.Body.Asset!.Rig.JointIds;
        var w = JointWorld(b);
        var o = new JsonObject();
        for (var j = 0; j < w.Length; j++) o[ids[j]] = Vec(w[j]);
        return o;
    }

    /// <summary>Project's record for a races figure: the joints, the ground, the pixel scale, and the CROWN point - the
    /// stored drawn crown (hit.height, features excluded) above the figure's root, where T37's B and C crop and scale.</summary>
    private JsonObject ProjectRace(RaceBody b, double crown)
    {
        var o = new JsonObject();
        var ids = b.Body.Asset!.Rig.JointIds;
        var w = JointWorld(b);
        var joints = new JsonObject();
        for (var j = 0; j < w.Length; j++) joints[ids[j]] = Px2(_cam.UnprojectPosition(w[j]));
        o["joints"] = joints;
        var root = b.Root.Position;
        var ground = _cam.UnprojectPosition(root);
        o["ground"] = Px2(ground);
        o["pxPerTile"] = Num((_cam.UnprojectPosition(root + Vector3.Up) - ground).Length());
        if (crown > 0) o["crown"] = Px2(_cam.UnprojectPosition(root + new Vector3(0f, (float)crown, 0f)));
        return o;
    }

    private void SetMaskModeRace(bool on, IEnumerable<RaceBody> bodies)
    {
        SetMaskMode(on, null);
        foreach (var b in bodies)
            if (b.Body.MeshInstance is { } m) m.MaterialOverride = on ? BodyShaders.Mask : null;
    }

    // =================================================================================================================
    // Interactive viewer
    // =================================================================================================================

    private List<FigureSpec> _list = new();
    private int _index;
    private Figure? _shown;
    private float _yaw = 30f, _pitch = -12f, _dist = 4.5f;
    private Label _hud = null!;

    // The races set's viewer (S6): one figure's PersonBodies at a time, ticked every physics frame (a PersonBody attaches
    // and poses only when ticked), so the reviewer can orbit a race's layers, heads and the lineup live.
    private List<RaceFig> _raceList = new();
    private List<RaceBody> _raceShown = new();
    private bool InRaces => _raceList.Count > 0;
    private int ShownCount => InRaces ? _raceList.Count : _list.Count;

    private void StartInteractive()
    {
        if (_setName == "races" && _ctx is not null)
            _raceList = RacesSet().Where(f => f.Group is "layer" or "lineup" or "wings"
                                              || (f.Group == "tone" && f.Tone == RefTone(f.Race) && f.Build == PreviewIdentity(f.Race).Build)).ToList();
        else if (_setName == "families" && _ctx is not null) _raceList = FamiliesSet().Where(f => f.Colour).ToList();
        else if (_setName == "materials" && _ctx is not null) _raceList = MaterialsSet();
        else _list = Selected();
        if (ShownCount == 0) { Refuse("nothing to show"); return; }
        BuildStage(this);
        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(12, 10) };
        layer.AddChild(_hud);
        Show(0);
    }

    private void Show(int i)
    {
        if (!InRaces) { ShowFigure(i); return; }
        foreach (var b in _raceShown) { b.Root.Visible = false; b.Root.QueueFree(); }
        _raceShown.Clear();
        _index = (i % _raceList.Count + _raceList.Count) % _raceList.Count;
        var f = _raceList[_index];
        foreach (var (m, offset) in f.Members ?? new List<(RaceFig, Vector3)> { (f, Vector3.Zero) })
        {
            try { _raceShown.Add(SpawnRace(m, ComposeLook(m), offset)); }
            catch (Exception ex) { GD.PrintErr($"[peoplelab] {m.Id}: look not composed: {ex.Message}"); }
        }
        _hud.Text = $"{_index + 1}/{_raceList.Count}  races {f.Id}  (building...)\nLEFT/RIGHT figure   drag orbit   wheel zoom   ESC quit";
        Place();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!InRaces || _shotDir.Length > 0) return;
        foreach (var b in _raceShown)
        {
            var wasReady = b.Body.Ready;
            TickRace(b, _cam.GlobalPosition.DistanceTo(b.Root.Position));
            if (!wasReady && b.Body.Ready)
            {
                b.Body.NameplateText = "";
                var f = _raceList[_index];
                _hud.Text = $"{_index + 1}/{_raceList.Count}  races {f.Id}  key {b.Look.MeshKey:x16}  lod0 {b.Body.Asset!.Stats[0].Verts}v  " +
                            $"apex {b.Body.Apex:0.00}\nLEFT/RIGHT figure   drag orbit   wheel zoom   ESC quit";
            }
        }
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
        if (InRaces) target = new Vector3(0f, RaceTargetY, 0f);
        Aim(target, new View("free", _yaw, _pitch, 60f, _dist, false));
    }

    public override void _UnhandledInput(InputEvent ev)
    {
        if (_shotDir.Length > 0 || ShownCount == 0) return;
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
                    case Key.Right: Show(_index + 1); break;
                    case Key.Left: Show(_index - 1); break;
                    case Key.Escape: GetTree().Quit(); break;
                }
                break;
        }
    }
}
