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
///
/// REVISION 4 SPLITS THE LAB BY OWNER (spec 14.1.2.4-14.1.2.5, D156, D180; task F1b). Armor and weapons are built in
/// parallel sandboxes, a file has one owner per step, and a merge refuses any change outside its task's globs, so the one
/// set table both tracks would have edited is now a registry (<see cref="LabSets"/>) that each partial fills through its
/// own hook: PeopleLab.Races.cs (the bases and races sets; lane C), PeopleLab.Armor.cs (families and materials; the armor
/// track), PeopleLab.Weapons.cs (the weapons track) and PeopleLab.Details.cs (the details set, F2e). This file keeps the
/// stage, the cameras, the capture loops, the figure machinery every set draws through and the examine driver, and does
/// not change when a track adds a set. A name registered twice is refused before anything is drawn. F1b also adds two
/// cameras: <b>eye4</b> (a first-person player 4 tiles from a person: the LOD-H rows and the gap close-ups) and
/// <b>fp42</b> (an item alone where first person holds it, 0.42 tiles out, in first person's 16:9 frame, until the
/// viewmodel exists, I1; an item the frame cuts is a warning). No set's captures change: the cameras are used only by
/// the sets that ask for them.
/// </summary>
public partial class PeopleLab : Node3D
{
    // The frame (spec 12): every pixel number of section 11 and 12 is at a 1080-px frame height (53.1 px per tile at
    // game14, 68.5 at eye14). A square frame of that height keeps the vertical scale of a 1920 x 1080 screen, which is
    // what a vertical FOV fixes, so the bases set is captured at the scale the later distance rows are.
    internal const int Px = 1080;

    // An item view's frame (fp42, F1b's second pass): first person's own screen, 16:9 at the same 1080-px height. The
    // camera keeps its height (Godot's KEEP_HEIGHT), so the eye lens of 58.72 degrees vertical is 90 degrees horizontal
    // only in a 16:9 frame. The square frame above would show just its centre square (58.72 degrees each way): the first
    // pass did that, and cut the hilt (guard, grip, pommel, where a tier's fittings are read) off at the right edge.
    // Only the item views use it, so no body set's captures change.
    internal const int ItemPxW = Px * 16 / 9;   // 1920
    private const float Dt = 1f / 60f;               // project.godot pins physics at 60 ticks/s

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

    // Every set name spec 12 defines lives in the registry (LabSets, below), filled by each partial's hook: a built set
    // with its figures, or a PENDING name with the task that builds it. A set that is not built yet is a loud refusal,
    // never a silently shorter run: a review that asked for "families" and got "bases" would read as if it had passed.
    private LabSets _sets = null!;
    private LabSet? _set;               // the set PEOPLE_SHOT_SET names; null for "all"
    private string? _setFilter;         // "<set>:<filter>" (examine:<source>); null without one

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
    // CT-1: the live WorldLook environment (the one the WorldEnvironment node draws), kept so a colour backdrop can be
    // copied from it at the moment of each colour pass (ColourBackdropEnv), never restated by hand.
    private global::Godot.Environment _worldEnv = null!;

    /// <summary>CT-1 (audit ledger S1-001; request CT-1-1, ruled 2026-12-10, which replaced the Q1 mid-grey default):
    /// the colour backdrop's flat LIGHT neutral grey. The game draws a figure against a bright noon sky and ground
    /// (displayed luminance about 225-230 of 255), and the game's glow carries a backdrop's brightness into the figure
    /// standing on it (see ColourBackdropEnv), so a figure reads as the game draws it only against a backdrop about as
    /// bright as the game's. The ruling's rule: the lowest flat grey between sRGB 0.85 and 0.9 that brings every valid
    /// S1-001 pair within 10% of its pre-CR6 sky capture and keeps a bright item legible beside a Nerrus steel one.
    /// 0.85, the floor of that range, already holds (11 of 11 pairs, 0.93 to 1.00 of the sky-lit luminance); through
    /// the copied filmic tone map and contrast adjustment it displays 230, the sky's own value (measured with the fog's
    /// sky affect zeroed: 0.50 displays 77, 0.61 displays 127, 0.75 displays 193). A mid-grey cannot hold: 0.61 (127
    /// displayed) left the figures 0.59 to 0.90 of the sky-lit capture. A retuned WorldLook tone map or glow moves
    /// the displayed value with it, so this is re-measured by CT-1's gate (ct1_luma.py), never re-guessed.</summary>
    private static readonly Color ColourBackdropGrey = new(0.85f, 0.85f, 0.85f);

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
    /// stand at <see cref="EyeY"/> (EyeHeight by default) and look level, as a first-person player standing
    /// <see cref="Dist"/> tiles away.
    /// <para><see cref="Item"/> (F1b, fp42): the camera frames an ITEM alone where first person holds it (the item's
    /// grip at its origin, its +X along its length: the held items' frame, spec 3.3's grip); Yaw and Pitch are then the
    /// rest pose's (viewmodel.json), Dist the anchor's depth (see <see cref="Fp42Item"/>).</para>
    /// <para><see cref="EyeY"/> (CR6): the height an Eye view stands at and looks level from, EyeHeight unless a
    /// view-builder asks for a different one (the catalog's leg-focused worn slots, PeopleLab.Weapons.cs's
    /// CatalogViews, so a leggings or boots capture is not cropped by a first-person player's own eye height).</para>
    /// <para><see cref="ItemTwist"/> (CR6): PeopleLab.Weapons.cs's PlaceSliceItem places a held item BROADSIDE TO
    /// THE CAMERA'S OWN AXES, so (unlike a figure, which stays put in world space while the camera orbits it) the
    /// camera's own <see cref="Yaw"/> alone can never turn a standalone held item to a three-quarter angle -- the
    /// item always re-faces the camera and reads identically from every yaw. ItemTwist is the one extra rotation
    /// (around the camera's own up axis, applied on top of its broadside basis) that actually turns the OBJECT for
    /// that path; 0 for every existing view (so "near", "eye8" and "game14" draw byte-for-byte as before), non-zero
    /// only for CatalogViews' new three-quarter row. A figure-based view (Aim's orbit branch) never reads it: there
    /// <see cref="Yaw"/> alone already turns the camera around the stationary body correctly.</para>
    /// </summary>
    /// <para><see cref="Pose"/> (CT-3): an item view's first-person rest pose (<see cref="Fp42Pose"/>): where the hand is
    /// and which viewmodel.json key put it there. Null on every body view; an item view with none is held at the anchor.</para>
    private sealed record View(string Name, float Yaw, float Pitch, float Fov, float Dist, bool Eye, bool Item = false,
                               float EyeY = EyeHeight, float ItemTwist = 0f, Fp42Pose? Pose = null);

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

        // The registry first (F1b, D180): every partial's sets, each name once. A duplicate, or a duplicate guard that no
        // longer refuses its fixture, stops the lab before anything is loaded or drawn: one set silently shadowing
        // another would capture a set nobody asked for under a name the review trusts.
        try
        {
            LabSets.SelfTest();
            _sets = BuildSets();
        }
        catch (InvalidOperationException e)
        {
            Refuse($"the set registry: {e.Message}");
            return;
        }
        GD.Print($"[peoplelab] registry: sets {string.Join(" ", _sets.Built.Select(x => x.Name))}; pending " +
                 $"{string.Join(" ", _sets.Pending.Select(x => $"{x.Name}({x.Owner})"))}; examination sources " +
                 $"{(_sets.Examine.Count == 0 ? "none" : string.Join(" ", _sets.Examine.Select(x => x.Source)))}; " +
                 "the duplicate fixture is refused");

        var setEnv = env("PEOPLE_SHOT_SET");
        _setName = string.IsNullOrEmpty(setEnv) ? "all" : setEnv;
        if (_setName != "all")
        {
            // "<set>[:<filter>]": only a set that declares a filter takes one (examine:<source>), so a set name can never
            // be half-matched and run something else.
            var colon = _setName.IndexOf(':');
            var name = colon < 0 ? _setName : _setName[..colon];
            _setFilter = colon < 0 ? null : _setName[(colon + 1)..];
            _set = _sets.Built.FirstOrDefault(x => x.Name == name);
            if (_set is null)
            {
                if (_sets.Pending.FirstOrDefault(x => x.Name == name) is { } pending)
                    Refuse($"PEOPLE_SHOT_SET='{_setName}' is not built yet: task {pending.Owner} adds it to PeopleLab (spec 14)");
                else
                    Refuse($"PEOPLE_SHOT_SET='{_setName}' is not one of {string.Join("|", _sets.Names)}|all (spec 12)");
                return;
            }
            if (_setFilter is not null && _set.Filter is null)
            {
                Refuse($"PEOPLE_SHOT_SET='{_setName}': the set '{name}' takes no ':<filter>'");
                return;
            }
            if (_set.Filter?.Invoke(_setFilter) is { } filterError)
            {
                Refuse($"PEOPLE_SHOT_SET='{_setName}': {filterError}");
                return;
            }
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
        // Which sets need it is each set's own registration (UsesLibrary); "all" opens it when any of its sets does.
        if (Drawn().Any(x => x.UsesLibrary))
        {
            if (!PeopleLibrary.Available) { Refuse($"the people library is unavailable: {PeopleLibrary.Warning}"); return false; }
            // The library's one context, the modifier catalog (LookContext.Mods, VS2m) included: every set's
            // WithPaths copy carries it, so a lab figure resolves against the very catalog the game's looks do.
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

    /// <summary>The sets this run draws, in registration order: the one PEOPLE_SHOT_SET names, or every set registered
    /// <see cref="LabSet.InAll"/> for "all" (W1d's bases, S6's races, W2c's families and materials, as before the
    /// registry: the races partial registers before the armor partial, so "all" keeps its order).</summary>
    private IEnumerable<LabSet> Drawn() => _set is not null ? new[] { _set } : _sets.Built.Where(x => x.InAll);

    /// <summary>The bare base-body figures of the drawn sets (the bases set's raw-recipe path).</summary>
    private List<FigureSpec> Selected() => Drawn().Where(x => x.Bases is not null).SelectMany(x => x.Bases!()).ToList();

    // =================================================================================================================
    // The set registry (people spec 14.1.2.5, D156, D180; task F1b)
    // =================================================================================================================

    // C# allows one implementation per partial method, so each partial file has a hook of its own (the spec's single
    // `RegisterSets(...)` is these four), each declared here and implemented in its file. The hooks run in this order,
    // which is the order of "all" (bases, races, families, materials) and of metrics_raw.json's raceViews.
    partial void RegisterRacesSets(LabSets sets);
    partial void RegisterArmorSets(LabSets sets);
    partial void RegisterWeaponsSets(LabSets sets);
    partial void RegisterDetailsSets(LabSets sets);

    /// <summary>
    /// The registry as this build ships it. Here: the names spec 12 and 12.1 define whose task has not built them yet
    /// (pending: a loud refusal naming the task, superseded when that task registers the set in its partial, so no task
    /// has to edit this file to build its set), the "full" view set every figure may use, and the examine driver (F1b's,
    /// fed by every track's examination rows). Then each partial's hook. Throws InvalidOperationException on a duplicate.
    /// </summary>
    private LabSets BuildSets()
    {
        var sets = new LabSets();
        const string here = "PeopleLab.cs";
        foreach (var (name, task) in new[]
                 {
                     ("details", "F2e"), ("layers", "AR4h"), ("slice-armor", "AR4h"), ("slice-held", "WE2h"), ("weapons", "WE7"),
                     ("fp", "I2 (W4e)"), ("roles", "I7 (W5e)"), ("player", "I7 (W5e)"), ("motion", "I7 (W5e)"), ("flair", "I7 (W5e)"),
                 })
            sets.AddPending(name, task, here);
        sets.ViewSet("full", here + " (W1d)", (height, _) => Views(height));
        sets.ViewSet(ExamineWorn, here + " (F1b)", (_, _) => ExamineViews(held: false));
        sets.ViewSet(ExamineHeld, here + " (F1b)", (_, _) => ExamineViews(held: true));
        sets.Add(new LabSet
        {
            Name = "examine", Owner = here + " (F1b)", UsesLibrary = true, Figures = ExamineSet, Filter = ExamineFilter,
            // Not in "all": an examination sheet is a task's own review (D160), never part of a whole-lab capture, so a
            // track's rows never lengthen another task's "all" run.
            InAll = false,
        });
        RegisterRacesSets(sets);
        RegisterArmorSets(sets);
        RegisterWeaponsSets(sets);
        RegisterDetailsSets(sets);
        return sets;
    }

    /// <summary>One registered set. <see cref="Bases"/>: bare base-body figures (the raw-recipe path, the bases set);
    /// <see cref="Figures"/>: looks drawn by PersonBody; <see cref="Viewer"/>: the interactive viewer's list (null: the
    /// figures); <see cref="UsesLibrary"/>: opens PeopleLibrary; <see cref="InAll"/>: drawn by "all";
    /// <see cref="Filter"/>: checks "&lt;set&gt;:&lt;filter&gt;" (its argument is null without one) and returns an error or
    /// null, or is null when the set takes no filter.</summary>
    private sealed class LabSet
    {
        public required string Name { get; init; }
        public required string Owner { get; init; }
        public bool InAll { get; init; }
        public bool UsesLibrary { get; init; }
        public Func<List<FigureSpec>>? Bases { get; init; }
        public Func<List<RaceFig>>? Figures { get; init; }
        public Func<List<RaceFig>>? Viewer { get; init; }
        public Func<string?, string?>? Filter { get; init; }
        /// <summary>A set's OWN stage builder (review 2, RV4R2-13; F2e): a capture that draws no figure (the details set's
        /// synthetic channel mesh) runs here, on the capture viewport after the figures, writing under
        /// <c>&lt;shot&gt;/&lt;set&gt;/</c> and returning its errors (empty: clean). Null for a set of figures.</summary>
        public Func<Task<IReadOnlyList<string>>>? Stage { get; init; }
    }

    /// <summary>A set name spec 12 defines whose task (<see cref="Owner"/>) has not built it yet.</summary>
    private sealed record PendingSet(string Name, string Owner, string RegisteredBy);

    /// <summary>A named list of cameras, built for a figure's height and turntable distance. <see cref="Record"/>: listed in
    /// metrics_raw.json's raceViews (the races and armor figures' sets, as before the registry).</summary>
    private sealed record ViewSetRow(string Name, string Owner, Func<float, float, List<View>> Build, bool Record);

    /// <summary>
    /// One examination row (spec 12.1, D160; the examine driver's input): a <see cref="Subject"/> (an outfit, a family, a
    /// held class) at one <see cref="Tier"/>, its whole <see cref="Look"/>, composed by the track's own look functions, and
    /// its composed <see cref="Sentence"/> (`people armor-dump` / `held-dump`'s, D126, D150), shown beside every picture
    /// so the reviewer sees which shared assets the item is made of. <see cref="Item"/>: for a held subject, a spawner of
    /// the item alone in the held frame (grip at the origin, +X along the item), captured at fp42.
    /// </summary>
    private sealed record ExamineRow(string Subject, int Tier, Func<LookContext, LookRecipe> Look,
                                     Func<LookContext, LookRecipe, string> Sentence, Func<Node3D>? Item = null);

    /// <summary>A content task's examination rows, registered by its partial (PeopleLab.Armor.cs, PeopleLab.Weapons.cs).</summary>
    private sealed record ExamineSourceRow(string Source, string Owner, Func<LookContext, IReadOnlyList<ExamineRow>> Rows);

    /// <summary>
    /// The registry the partials fill. Every name is claimed once per table (sets with pending names, view sets,
    /// examination sources); a second claim throws InvalidOperationException naming both owners, so two tracks can never
    /// both register one set (revision 4's first plan gave `slice` to both, RV4R-58) and have one capture silently stand
    /// in for the other. A real registration supersedes a pending name: that is how a task builds a set spec 12 already
    /// named, without editing this file. Registration order is kept everywhere.
    /// </summary>
    private sealed class LabSets
    {
        private readonly List<LabSet> _built = new();
        private readonly List<PendingSet> _pending = new();
        private readonly List<ViewSetRow> _views = new();
        private readonly List<ExamineSourceRow> _examine = new();

        public IReadOnlyList<LabSet> Built => _built;
        public IReadOnlyList<PendingSet> Pending => _pending;
        public IReadOnlyList<ViewSetRow> Views => _views;
        public IReadOnlyList<ExamineSourceRow> Examine => _examine;
        public IEnumerable<string> Names => _built.Select(x => x.Name).Concat(_pending.Select(x => x.Name));

        private static InvalidOperationException Twice(string what, string name, string first, string second)
            => new($"{what} '{name}' is registered twice: by {first} and by {second} (spec 14.1.2.5: one name, one owner)");

        public void Add(LabSet set)
        {
            if (_built.FirstOrDefault(x => x.Name == set.Name) is { } prior) throw Twice("set", set.Name, prior.Owner, set.Owner);
            _pending.RemoveAll(x => x.Name == set.Name);
            _built.Add(set);
        }

        public void AddPending(string name, string task, string registeredBy)
        {
            if (_built.FirstOrDefault(x => x.Name == name) is { } built) throw Twice("set", name, built.Owner, registeredBy);
            if (_pending.FirstOrDefault(x => x.Name == name) is { } pending) throw Twice("set", name, pending.RegisteredBy, registeredBy);
            _pending.Add(new PendingSet(name, task, registeredBy));
        }

        public void ViewSet(string name, string owner, Func<float, float, List<View>> build, bool record = false)
        {
            if (_views.FirstOrDefault(x => x.Name == name) is { } prior) throw Twice("view set", name, prior.Owner, owner);
            _views.Add(new ViewSetRow(name, owner, build, record));
        }

        public void ExamineSource(string source, string owner, Func<LookContext, IReadOnlyList<ExamineRow>> rows)
        {
            if (_examine.FirstOrDefault(x => x.Source == source) is { } prior) throw Twice("examination source", source, prior.Owner, owner);
            _examine.Add(new ExamineSourceRow(source, owner, rows));
        }

        public List<View> ViewsOf(string name, float height, float turnDist)
            => (_views.FirstOrDefault(x => x.Name == name) ?? throw new ArgumentException($"no races view set '{name}'")).Build(height, turnDist);

        /// <summary>
        /// The duplicate guard's own test, run before every registry is built (D180's duplicate-name test): a fixture
        /// registry is given one set name by two owners, and the second claim must be refused naming both. If the guard
        /// ever stops refusing, the lab refuses to start: a guard that only looks like one is worse than none.
        /// </summary>
        public static void SelfTest()
        {
            var fixture = new LabSets();
            fixture.Add(new LabSet { Name = "slice", Owner = "armor (fixture)" });
            try
            {
                fixture.Add(new LabSet { Name = "slice", Owner = "weapons (fixture)" });
            }
            catch (InvalidOperationException e) when (e.Message.Contains("armor (fixture)", StringComparison.Ordinal)
                                                      && e.Message.Contains("weapons (fixture)", StringComparison.Ordinal))
            {
                return;
            }
            throw new InvalidOperationException("the duplicate guard accepted the fixture set 'slice' registered by two owners (or refused it without naming both)");
        }
    }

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
        _worldEnv = look.Env;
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

    // =================================================================================================================
    // Revision 4's two cameras and the examine driver (spec 12.1, D160; task F1b)
    // =================================================================================================================

    private const string ExamineWorn = "examine";       // the examine view sets' names (registered in BuildSets)
    private const string ExamineHeld = "examineHeld";

    /// <summary>The sides an examination row is read from (spec 12.1: front, three-quarter and back).</summary>
    private static readonly (string Name, float Yaw)[] ExamineSides = { ("front", 0f), ("tq", 45f), ("back", 180f) };

    /// <summary>
    /// <b>eye4</b> (spec 12.1, F1b): the eye cameras' lens (90 h = 58.72 v, level, from 1.55 above the ground) at 4 tiles,
    /// a first-person player inspecting another person up close: the LOD-H rows and the gap close-ups. At 4 tiles the
    /// frame is 4.5 tiles tall, so a standing figure is whole in it, feet to crown, from any side.
    /// </summary>
    private static View Eye4(string side, float yaw) => new($"eye4_{side}", yaw, 0f, VerticalFov(EyeFovH), 4f, true);

    /// <summary>
    /// The examination sheet's cameras (spec 12.1: "each family or class it owns at tiers 1-4, at eye4, eye8, game14 and
    /// eye14, front, three-quarter and back (held items also at fp42)"): the read ladder from the close read (eye4) to
    /// play distance (game14, eye14), so one sheet shows the detail up close and the bracket at distance.
    /// </summary>
    private List<View> ExamineViews(bool held)
    {
        var eye = VerticalFov(EyeFovH);
        var v = new List<View>();
        v.AddRange(ExamineSides.Select(s => Eye4(s.Name, s.Yaw)));
        v.AddRange(ExamineSides.Select(s => new View($"eye8_{s.Name}", s.Yaw, 0f, eye, 8f, true)));
        v.AddRange(ExamineSides.Select(s => new View($"game14_{s.Name}", s.Yaw, -18.3f, 72f, 14f, false)));
        v.AddRange(ExamineSides.Select(s => new View($"eye14_{s.Name}", s.Yaw, 0f, eye, 14f, true)));
        if (held) v.Add(Fp42());
        return v;
    }

    /// <summary>
    /// CT-3 (audit S2-008): one item's first-person rest pose, read from viewmodel.json for the item's OWN pose class.
    /// <see cref="Key"/> names the key that posed it (<c>poses.sword_2h.rest</c>, <c>poses.toolSwing.rest -&gt;
    /// poses.tool.rest</c>, <c>poses.bow.bowRest</c>) or <c>none</c>, and <see cref="Note"/> says why when it is none or
    /// when the off hand was mirrored, so a record never shows a pose without saying where it came from (before CT-3
    /// every item was held at sword_1h's rest, silently). <see cref="Anchor"/> is the anchor's rest hand before any class
    /// offset (framing target 1's point), <see cref="Hand"/> the grip after it (target 1b's); both in rig space (x right,
    /// y up, z forward, tiles). Pitch, yaw and roll are the key's orientation in rig space, degrees, 0 where it sets none.
    /// </summary>
    /// <para><see cref="OffHand"/> (CT-3, request CT-3-2, NOTES N-S2-50): the pose came from viewmodel.json's off-hand
    /// table (<c>offhand.&lt;family&gt;</c>), so the item is judged by spec 6.4 target 5 (the lower-left quadrant and the
    /// family's coverage cap, <see cref="Target5"/>) instead of the main hand's grip-inside rule: a shield at arm's length is
    /// "mostly off screen in every first-person game" (FPV-10), its grip under the frame's bottom edge by design.</para>
    private sealed record Fp42Pose(string Key, string Note, Vector3 Anchor, Vector3 Hand, float Pitch, float Yaw, float Roll,
                                   bool Left, string Family = "", bool OffHand = false)
    {
        /// <summary>
        /// An UPRIGHT hold (spec 6.4 target 2: "off the top is allowed for the upright holds: sword_2h, hammer_2h, staff
        /// and the bow's upper limb"): a rest whose item axis rises more than it reaches, pitch over 45 degrees. Read from
        /// the pose's own number, never from a class word, so a re-tuned or new class is classified by its data: today
        /// sword_2h 62, hammer_2h 70 and staff 75 are upright and every other rest (fishing_rod's 45 included) is not.
        /// The bow's upper limb needs no allowance: its tip is along the aim, inside the frame, and the limb above it
        /// is an edge the rule already excuses.
        /// </summary>
        public bool Upright => Pitch > UprightPitch;
    }

    /// <summary>The pitch over which a rest is an upright hold (see <see cref="Fp42Pose.Upright"/>): 45 degrees, the
    /// angle where an axis is as much up as out, so "upright" means nearer vertical than level.</summary>
    private const float UprightPitch = 45f;

    /// <summary>The keys of a pose class that are its rest, in order (spec 6.5): <c>rest</c>, then the bow's
    /// <c>bowRest</c>. A new class with either key is posed with no edit here.</summary>
    private static readonly string[] Fp42RestKeys = { "rest", "bowRest" };

    /// <summary>
    /// Spec 6.4 framing target 5's coverage caps, by off-hand family: "covering at most 25% of the screen (tower), 15%
    /// (kite) or 8% (buckler)". The spec's own numbers, keyed by the family word the held look carries (the same word
    /// viewmodel.json's off-hand table is keyed by); a family with no cap here is judged by the quadrant alone, and its
    /// record says so.
    /// </summary>
    private static readonly Dictionary<string, float> Target5Caps = new(StringComparer.Ordinal)
    {
        ["buckler"] = 0.08f, ["kite"] = 0.15f, ["tower"] = 0.25f,
    };

    private ViewmodelConfig? _viewmodel;
    private View? _fp42;

    /// <summary>viewmodel.json, read once, lazily (only a set with an item view loads it), so a tuned file is the frame the
    /// sheet shows; a missing file warns and the built-in copy runs.</summary>
    private ViewmodelConfig Viewmodel()
    {
        if (_viewmodel is not null) return _viewmodel;
        var (vm, warning, _) = ViewmodelConfig.Load(_root);
        if (warning is not null) Warn($"[peoplelab] {ViewmodelConfig.FileName}: {warning} (fp42 uses the built-in copy)");
        return _viewmodel = vm;
    }

    /// <summary>
    /// <b>fp42</b> (spec 12.1, F1b): an item alone where first person holds it, until the viewmodel exists (I1 replaces it
    /// with the real viewmodel frame). 90 horizontal (the FOV slider's default, D3: 58.72 vertical, rendered into the 16:9
    /// frame <see cref="ItemPxW"/> x <see cref="Px"/>, first person's own screen). This is the view a SET lists (its name
    /// and lens); every item it frames is re-posed by its own class (<see cref="Fp42View"/>), so the pose here is only the
    /// anchor's rest hand, level and straight, said as <c>none</c> on any item that names no pose class (CT-3: never a
    /// silent sword_1h).
    /// </summary>
    private View Fp42()
        => _fp42 ??= Fp42View(Fp42PoseOf("", false) with
        {
            Note = "the view names no pose class: fp42 holds the item at the anchor's rest hand, level and straight",
        });

    /// <summary>The fp42 view of one pose: the pose's pitch and yaw, at the hand's depth (CT-3).</summary>
    private View Fp42View(Fp42Pose pose)
        => new("fp42", pose.Yaw, pose.Pitch, VerticalFov(EyeFovH), pose.Hand.Z, false, Item: true, Pose: pose);

    /// <summary>
    /// CT-3 (audit S2-008): the rest pose of <paramref name="poseClass"/> (HeldLook.PoseClass: the class word, "tool",
    /// "toolSwing", "offhand", "unarmed"), from viewmodel.json's anchor table at 90 (0.21 right, 0.146 down, 0.42
    /// forward: "0.42 tiles") plus the class's rest key: the first of <see cref="Fp42RestKeys"/> the class carries, as
    /// a keyframe, or as a reference the file resolves (toolSwing's <c>"tool.rest"</c>; a bare class word names that
    /// class's key of the same name). <paramref name="left"/> (HeldLook.AttachLeft: the bow, D12, and every off-hand
    /// item) mirrors the anchor's x, spec 3.6: "hand offsets are added to the anchor's rest hand (the off hand mirrors
    /// x)", and the key's own offset and orientation are added as written, in rig space. A class with no rest key
    /// (an off-hand shield's "offhand", a class viewmodel.json has no row for) is held at the anchor, level and
    /// straight, and the pose's Key is <c>none</c> with the reason in its Note.
    /// </summary>
    private Fp42Pose Fp42PoseOf(string poseClass, bool left, string family = "")
    {
        var vm = Viewmodel();
        var (rig, hand) = vm.AnchorAt(EyeFovH);
        var anchor = new Vector3((float)(rig.X + (left ? -hand.X : hand.X)), (float)(rig.Y + hand.Y), (float)(rig.Z + hand.Z));
        // CT-3-2 (NOTES N-S2-50): an item in the left hand whose FAMILY has a row in viewmodel.json's off-hand table rests
        // there (spec 3.6: "the off hand's rest point as an offset from the mirrored anchor hand ... and the item's yaw"),
        // before any pose class: an off-hand shield's pose class ("offhand") names no keyframe, and its table row is its
        // rest. The bow is left-handed too, but has no table row, so it falls through to its own pose class (bowRest).
        if (left && family.Length > 0 && vm.Offhand.TryGetValue(family, out var oh))
            return new Fp42Pose($"offhand.{family}",
                                "the off hand's rest (viewmodel.json offhand table; the anchor's x mirrored, spec 3.6); judged by spec 6.4 target 5",
                                anchor, anchor + new Vector3((float)oh.Hand.X, (float)oh.Hand.Y, (float)oh.Hand.Z),
                                0f, (float)oh.Yaw, 0f, true, family, OffHand: true);
        PoseKey? rest = null;
        var key = "none";
        var note = "";
        if (!vm.Poses.TryGetValue(poseClass, out var cls))
            note = $"pose class '{poseClass}' has no entry in {ViewmodelConfig.FileName} poses: held at the anchor's rest hand, level and straight";
        else
        {
            foreach (var name in Fp42RestKeys)
            {
                if (cls.Keys.TryGetValue(name, out var k)) { (rest, key) = (k, $"poses.{poseClass}.{name}"); break; }
                if (!cls.Refs.TryGetValue(name, out var target)) continue;
                var dot = target.IndexOf('.');
                var (tc, tk) = dot < 0 ? (target, name) : (target[..dot], target[(dot + 1)..]);
                if (vm.Poses.TryGetValue(tc, out var tcls) && tcls.Keys.TryGetValue(tk, out var tkey))
                {
                    (rest, key) = (tkey, $"poses.{poseClass}.{name} -> poses.{tc}.{tk}");
                    break;
                }
                note = $"poses.{poseClass}.{name} names '{target}', which is not a keyframe in {ViewmodelConfig.FileName}: ";
            }
            if (rest is null)
                note += $"pose class '{poseClass}' has no rest key ({string.Join(" or ", Fp42RestKeys)}): held at the anchor's rest hand, level and straight";
        }
        if (rest is not null && left) note = "the off hand: the anchor's x mirrored (spec 3.6)";
        var o = rest?.Hand ?? default;
        return new Fp42Pose(key, note, anchor, anchor + new Vector3((float)o.X, (float)o.Y, (float)o.Z),
                            (float)(rest?.Pitch ?? 0), (float)(rest?.Yaw ?? 0), (float)(rest?.Roll ?? 0), left, family);
    }

    /// <summary>
    /// Spec 6.4 framing target 5 on an fp42 mask (CT-3-2): "the off-hand item in the lower-left quadrant (x_h &lt; 0, y &lt; 0),
    /// covering at most" its family's cap (<see cref="Target5Caps"/>). Read from the coverage mask itself, the pixels the
    /// item covers (red over half, as <see cref="EdgesTouched"/> reads them): <c>coverage</c> is their share of the whole
    /// frame, <c>outside</c> the share of them outside the lower-left quadrant (right of the frame's vertical centre line or
    /// above its horizontal one). Passes when the item covers some pixel, none lies outside the quadrant, and the coverage
    /// is within the family's cap (no cap: the quadrant alone, said in <c>cap</c>).
    /// </summary>
    private static JsonObject Target5(Image mask, Fp42Pose pose, out bool pass)
    {
        var w = mask.GetWidth();
        var h = mask.GetHeight();
        var red = (Image)mask.Duplicate();
        red.Convert(Image.Format.R8);
        var data = red.GetData();
        long covered = 0, outside = 0;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (data[y * w + x] <= 127) continue;
                covered++;
                if (x >= w / 2 || y < h / 2) outside++;
            }
        var coverage = covered / (double)(w * h);
        var capped = Target5Caps.TryGetValue(pose.Family, out var cap);
        pass = covered > 0 && outside == 0 && (!capped || coverage <= cap);
        return new JsonObject
        {
            // fp42 is first person's default view only (EyeFovH); the spec measures target 5 at FOV 60, 90 and 120, so
            // the record says which one this is and no reader takes it for the full check (review rv-S2.CT-3 #4).
            ["target"] = $"spec 6.4 target 5 at FOV {EyeFovH:0} only (the spec also measures 60 and 120)", ["family"] = pose.Family, ["coverage"] = Num(coverage),
            ["cap"] = capped ? Num(cap) : $"none for family '{pose.Family}' (the quadrant alone)",
            ["outside"] = Num(covered == 0 ? 0 : outside / (double)covered), ["pass"] = pass,
        };
    }

    /// <summary>The fp42 pose's record fields (CT-3): the key that posed the item, why (when it is none or mirrored), and
    /// the orientation it was held at, so a sheet labels each fp42 picture with its own rest.</summary>
    private static JsonObject Fp42PoseJson(Fp42Pose p) => new()
    {
        ["restKey"] = p.Key, ["restNote"] = p.Note, ["pitch"] = Num(p.Pitch), ["yaw"] = Num(p.Yaw), ["roll"] = Num(p.Roll),
        ["left"] = p.Left, ["upright"] = p.Upright, ["hand"] = new JsonArray(Num(p.Hand.X), Num(p.Hand.Y), Num(p.Hand.Z)),
        ["family"] = p.Family, ["offHand"] = p.OffHand,
    };

    /// <summary>
    /// The camera of an item view: a first-person eye, level, 1.55 tiles over the stage origin (fact 3), looking down
    /// world -Z. The camera stays level and the ITEM is turned, as in play (the first capture turned the camera instead,
    /// which tilted the horizon by the rest pitch, and stood it on the ground).
    /// </summary>
    private static Transform3D Fp42Camera => new(Basis.Identity, new Vector3(0f, EyeHeight, 0f));

    /// <summary>
    /// Where first person holds the item, in the world: <see cref="Fp42Camera"/> times the item's frame in the camera. In
    /// the rig's frame (viewmodel.json, spec 3.6: x right, y up, z forward) the grip sits at the rest hand and the item's
    /// +X points up by the rest pitch and out to the right by the rest yaw: d = (sin yaw cos pitch, sin pitch,
    /// cos yaw cos pitch). Godot's camera looks down its own -Z, so a rig point (x, y, z) is camera-local (x, y, -z). The
    /// item's +Y is the camera's up made square to +X, so the blade's flat faces the player as a held sword's does.
    /// CT-3: the hand and the roll are the view's own pose's (<see cref="Fp42PoseOf"/>); the roll turns the item about its
    /// own +X (right-handed, so a positive roll carries +Y toward +Z), and is applied only when the key sets one, so every
    /// rest with no roll is placed exactly as before.
    /// </summary>
    private Transform3D Fp42Item(View v)
    {
        var pose = v.Pose ?? Fp42().Pose!;
        var hand = pose.Hand;
        var p = Mathf.DegToRad(v.Pitch);
        var y = Mathf.DegToRad(v.Yaw);
        var x = new Vector3(MathF.Sin(y) * MathF.Cos(p), MathF.Sin(p), -MathF.Cos(y) * MathF.Cos(p));
        var up = (Vector3.Up - x * x.Dot(Vector3.Up)).Normalized();
        var basis = new Basis(x, up, x.Cross(up));
        if (pose.Roll != 0f) basis = basis.Rotated(x, Mathf.DegToRad(pose.Roll));
        return Fp42Camera * new Transform3D(basis, new Vector3(hand.X, hand.Y, -hand.Z));
    }

    /// <summary>Places the camera for an item view (fp42): the level eye of <see cref="Fp42Camera"/>, at the view's lens.
    /// The item itself is placed by <see cref="CaptureItemViews"/> at <see cref="Fp42Item"/>.</summary>
    private void AimItem(View v)
    {
        _cam.Fov = v.Fov;
        _cam.GlobalTransform = Fp42Camera;
    }

    /// <summary>
    /// Where an item view draws the grip, beside framing targets 1 and 1b (spec 6.4: the anchor's rest hand, before any
    /// class offset, within 0.05 of height-normalised (0.50, -0.62); each class's rest hand, after its offset, within
    /// 0.15 of it; CT-3: the off hand's target mirrored in x, as its anchor is). The item views render into the 16:9 frame (<see cref="ItemPxW"/> x <see cref="Px"/>), where a
    /// height-normalised x is NDC x itself (x_h = NDC_x * aspect / (16/9), spec 6.4) and y is NDC y (screen down), so a
    /// pixel is (1 + NDC) W / 2 across and (1 + NDC) H / 2 down: target 1 is (1440, 874.8). A grip more than 0.05 from the
    /// target (target 1's own tolerance) warns: the camera is not where first person's would be, and the sheet's fp42 row
    /// would mislead. The record carries the frame, so a sheet never has to guess which frame a pixel is in.
    /// </summary>
    private JsonObject ProjectItem(string figure, View v)
    {
        var pose = v.Pose ?? Fp42().Pose!;
        var grip = _cam.UnprojectPosition(Fp42Item(v).Origin);
        var anchor = _cam.UnprojectPosition(Fp42Camera * new Vector3(pose.Anchor.X, pose.Anchor.Y, -pose.Anchor.Z));
        var target = new Vector2((1f + (pose.Left ? -0.50f : 0.50f)) * ItemPxW / 2f, (1f + 0.62f) * Px / 2f);
        float Off(Vector2 at)
        {
            var dxh = (at.X - target.X) / (ItemPxW / 2f);
            var dy = (at.Y - target.Y) / (Px / 2f);
            return MathF.Sqrt(dxh * dxh + dy * dy);
        }
        var anchorOff = Off(anchor);
        var off = Off(grip);
        if (!pose.OffHand && anchorOff > 0.05f) Warn($"[peoplelab] {figure}: fp42's anchor hand projects {anchorOff:0.000} (height-normalised) from framing target 1, over 0.05");
        if (!pose.OffHand && off > 0.15f) Warn($"[peoplelab] {figure}: fp42's grip ({pose.Key}) projects {off:0.000} (height-normalised) from framing target 1, over target 1b's 0.15");
        var o = new JsonObject
        {
            ["frame"] = new JsonArray(ItemPxW, Px), ["grip"] = Px2(grip), ["gripTarget"] = Px2(target), ["gripOff"] = Num(off),
            ["anchor"] = Px2(anchor), ["anchorOff"] = Num(anchorOff),
        };
        foreach (var (k, n) in Fp42PoseJson(pose).ToList()) o[k] = n?.DeepClone();
        return o;
    }

    /// <summary>
    /// CT-3: how a world point sits against the frame the viewport renders now: "" inside, "top" when it is in front
    /// of the camera and leaves through the top edge alone (above the frame, within its width), "out" otherwise. The
    /// upright holds' allowance (spec 6.4 target 2, <see cref="Fp42Pose.Upright"/>) excuses "top" and nothing else.
    /// </summary>
    private string FrameExit(Vector3 world)
    {
        if (_cam.IsPositionBehind(world)) return "out";
        var p = _cam.UnprojectPosition(world);
        var size = _vp!.Size;
        if (p.X < 0f || p.X >= size.X || p.Y >= size.Y) return "out";
        return p.Y < 0f ? "top" : "";
    }

    /// <summary>
    /// Which edges of an item view's frame its mask touches (the item's coverage over half in a pixel of the outermost row
    /// or column). WHY: the grip check above passes whenever the hand is in place, even with half the item outside the
    /// frame, and the first pass's square frame did exactly that silently: the guard and the grip ran off the right edge
    /// while the grip sat 0.002 from its target. An item cut by the frame cannot be examined (the hilt is where a tier's
    /// fittings read: "more elaborate fittings", spec 12.1, CP1 #9), so the miss is a warning, which people_sheet.py
    /// prints as a metrics.md problem. Returns the touched edges in a fixed order (left, top, right, bottom); empty when
    /// the item lies wholly inside the frame.
    /// </summary>
    private static List<string> EdgesTouched(Image mask)
    {
        var w = mask.GetWidth();
        var h = mask.GetHeight();
        bool Hit(int x, int y) => mask.GetPixel(x, y).R > 0.5f;
        bool Column(int x) { for (var y = 0; y < h; y++) if (Hit(x, y)) return true; return false; }
        bool Row(int y) { for (var x = 0; x < w; x++) if (Hit(x, y)) return true; return false; }
        var edges = new List<string>();
        if (Column(0)) edges.Add("left");
        if (Row(0)) edges.Add("top");
        if (Column(w - 1)) edges.Add("right");
        if (Row(h - 1)) edges.Add("bottom");
        return edges;
    }

    /// <summary>
    /// FW5 (note N22): how far an item's TIP lies along its own +X from its grip (the held items' frame, spec 3.3: the
    /// grip at the origin, +X along the item), read from its meshes' bounds in the item's frame - the farthest corner of
    /// any mesh's AABB along +X. Measured once per item, before the views, because the item's extent does not move with
    /// the pose. 0 for an item with no mesh (its tip is then its grip, and the grip check stands alone).
    /// </summary>
    private static float ItemTipAlong(Node3D item, IReadOnlyList<MeshInstance3D> meshes)
    {
        var toItem = item.GlobalTransform.AffineInverse();
        var along = 0f;
        foreach (var m in meshes)
        {
            var local = toItem * m.GlobalTransform;
            var box = m.GetAabb();
            for (var corner = 0; corner < 8; corner++)
                along = MathF.Max(along, (local * box.GetEndpoint(corner)).X);
        }
        return along;
    }

    /// <summary>
    /// FW5 (note N22; the review of FW5w): every vertex of an item's meshes that lies AHEAD OF ITS GRIP - at or past the
    /// grip along the item's own +X (spec 3.3's held frame) - in the item's frame, each once. N22 excuses the part behind
    /// the grip (the handle running on under the fist past the bottom edge, which first person draws, spec 5.14.4), and
    /// names the F1b case it was written for as staying red: a frame cutting the GUARD at the side edge. The guard's
    /// quillons stand across the item near the grip, where neither the grip point nor the tip sees them, so the check
    /// reads the item's own geometry ahead of the grip rather than one more chosen point: whatever is ahead of the fist -
    /// guard, blade, head, tip - is what the sheet examines, and none of it may leave the frame. Measured once per item,
    /// before the views, like the tip: the item's shape does not move with the pose.
    /// </summary>
    private static Vector3[] ItemFrontPoints(Node3D item, IReadOnlyList<MeshInstance3D> meshes)
    {
        var toItem = item.GlobalTransform.AffineInverse();
        var front = new HashSet<Vector3>();
        foreach (var m in meshes)
        {
            if (m.Mesh is not { } mesh) continue;
            var local = toItem * m.GlobalTransform;
            for (var surface = 0; surface < mesh.GetSurfaceCount(); surface++)
                foreach (var v in mesh.SurfaceGetArrays(surface)[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                {
                    var p = local * v;
                    if (p.X >= 0f) front.Add(p);
                }
        }
        return front.ToArray();
    }

    /// <summary>
    /// FW5 (note N22): whether a world point is inside the item views' frame: in front of the camera and projecting
    /// into the 16:9 frame (<see cref="ItemPxW"/> x <see cref="Px"/>) the item views render into (the viewport is that
    /// size while they are captured, so UnprojectPosition speaks in its pixels).
    /// </summary>
    private bool PointInFrame(Vector3 world)
    {
        if (_cam.IsPositionBehind(world)) return false;
        var p = _cam.UnprojectPosition(world);
        return p.X >= 0f && p.X < ItemPxW && p.Y >= 0f && p.Y < Px;
    }

    /// <summary>
    /// "examine" and "examine:&lt;source&gt;": the registered examination sources (spec 12.1). None registered, or an
    /// unknown source, is a refusal before anything is drawn: an examination run that drew nothing would read as a
    /// review that passed.
    /// </summary>
    private string? ExamineFilter(string? filter)
    {
        if (_sets.Examine.Count == 0)
            return "no examination source is registered yet: each content task registers its rows in its partial (spec 12.1, D160)";
        if (filter is not null && _sets.Examine.All(x => x.Source != filter))
            return $"no examination source '{filter}' (registered: {string.Join(", ", _sets.Examine.Select(x => x.Source))})";
        return null;
    }

    /// <summary>
    /// The examine set (D160, spec 12.1; F1b's driver): every row of every registered source (or of the one source the
    /// filter names), each a figure wearing the row's look, named <c>exam.&lt;source&gt;.&lt;subject&gt;.t&lt;tier&gt;</c>,
    /// with the composed sentence, the source, subject and tier and its views in its record, for people_sheet.py's
    /// examine sheet (one row per tier, the sentence beside the pictures). A row whose look or sentence cannot be made is
    /// still a figure, carrying its error: a row that vanished would read as one examined.
    /// </summary>
    private List<RaceFig> ExamineSet()
    {
        var ctx = _ctx!;
        var list = new List<RaceFig>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in _sets.Examine.Where(x => _setFilter is null || x.Source == _setFilter))
        {
            IReadOnlyList<ExamineRow> rows;
            try { rows = source.Rows(ctx); }
            catch (Exception e)
            {
                Warn($"[peoplelab] examine: source '{source.Source}' ({source.Owner}) gave no rows: {e.GetType().Name}: {e.Message}");
                continue;
            }
            foreach (var row in rows)
            {
                var id = $"exam.{source.Source}.{row.Subject}.t{row.Tier}";
                if (!seen.Add(id))
                {
                    Warn($"[peoplelab] examine: '{id}' is registered twice by {source.Owner}; the second is not drawn");
                    continue;
                }
                var viewSet = row.Item is null ? ExamineWorn : ExamineHeld;
                LookRecipe? look = null;
                string sentence;
                try
                {
                    look = row.Look(ctx);
                    sentence = row.Sentence(ctx, look);
                }
                catch (Exception e)
                {
                    sentence = "";
                    Warn($"[peoplelab] examine: {id}: {(look is null ? "look" : "sentence")} not composed: {e.GetType().Name}: {e.Message}");
                }
                var record = new JsonObject
                {
                    ["source"] = source.Source, ["subject"] = row.Subject, ["tier"] = row.Tier, ["sentence"] = sentence,
                    ["views"] = new JsonArray(RaceViews(viewSet, 1.70f, 2.6f * 1.70f).Select(v => (JsonNode?)v.Name).ToArray()),
                };
                var composed = look;
                var fig = composed is null
                    ? Fig(id, "examine", KitCatalog.Planoman, views: viewSet)
                      with { Look = _ => throw new InvalidOperationException("the row's look was not composed (see the warnings)") }
                    : new RaceFig(id, "examine", composed.Race, composed.Build, composed.Head, composed.SkinTone, composed.AccentTone,
                                  null, Array.Empty<string>(), false, "none", Array.Empty<string>(), 0f, 0, viewSet, true)
                      with { Look = _ => composed };
                list.Add(fig with { Set = "examine", Record = record, Item = row.Item });
            }
        }
        return list;
    }

    /// <summary>
    /// A figure's item views (fp42): the bodies hidden, the item spawned alone where first person holds it (Fp42Item), each
    /// view in colour and as a mask (the item's meshes drawn with the mask material) in the 16:9 frame (ItemPxW x Px), each
    /// mask's touched edges recorded (EdgesTouched) and the item's grip and tip checked against the frame (FW5, N22: a
    /// warning only when one of them leaves it), then the item freed, the square frame restored and the bodies shown
    /// again. After the body's own views, so a set without an item view captures what it did before F1b.
    /// </summary>
    private async Task CaptureItemViews(RaceFig f, List<RaceBody> bodies, List<View> views, JsonArray shots, JsonObject proj,
                                        JsonArray errors, Func<string, string> path)
    {
        if (f.Item is null)
        {
            Line(errors, $"{f.Id}: view set '{f.ViewSet}' frames an item, and the figure names none");
            return;
        }
        Node3D item;
        try { item = f.Item(); }
        catch (Exception e)
        {
            Line(errors, $"{f.Id}: the item was not built: {e.GetType().Name}: {e.Message}");
            return;
        }
        // CT-3: the figure's own first-person rest (Fp42PoseOf), so a spear is held as a spear is; a figure that names
        // none keeps the set's view, which says "none" in its record.
        if (f.Pose is { } fp) views = views.Select(v => v.Item ? Fp42View(fp) : v).ToList();
        _stage.AddChild(item);
        foreach (var b in bodies) b.Root.Visible = false;
        var meshes = item.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().ToList();
        if (item is MeshInstance3D self) meshes.Add(self);
        var own = meshes.ToDictionary(m => m, m => m.MaterialOverride);
        var tipAlong = ItemTipAlong(item, meshes);
        var front = ItemFrontPoints(item, meshes);
        // First person's own screen for the item views (ItemPxW: 16:9, so the lens is 90 degrees horizontal); the body
        // views' square frame comes back in the finally below, before the next figure draws.
        _vp!.Size = new Vector2I(ItemPxW, Px);
        try
        {
            SetMaskMode(false, null);
            foreach (var v in views)
            {
                item.Transform = Fp42Item(v);
                Aim(Vector3.Zero, v);
                proj[v.Name] = ProjectItem(f.Id, v);
                if (!f.Colour) continue;
                await Shot(path(v.Name));
                shots.Add((JsonNode?)v.Name);
            }
            SetMaskMode(true, null);
            foreach (var m in meshes) m.MaterialOverride = BodyShaders.Mask;
            foreach (var v in views)
            {
                item.Transform = Fp42Item(v);
                Aim(Vector3.Zero, v);
                var mask = await Shot(path("mask_" + v.Name));
                shots.Add((JsonNode?)("mask_" + v.Name));
                var edges = EdgesTouched(mask);
                // CT-3-2: an off-hand rest is judged by spec 6.4 target 5, never by the main hand's grip-inside rule.
                if ((v.Pose ?? Fp42().Pose!) is { OffHand: true } offPose)
                {
                    var t5 = Target5(mask, offPose, out var t5Pass);
                    if (proj[v.Name] is JsonObject r5)
                    {
                        r5["edges"] = new JsonArray(edges.Select(e => (JsonNode?)e).ToArray());
                        r5["target5"] = t5;
                    }
                    if (!t5Pass) Warn($"[peoplelab] {f.Id}: {v.Name}'s off-hand item ({offPose.Key}) misses spec 6.4 target 5: {t5.ToJsonString()}");
                    continue;
                }
                // FW5 (review-2 note N22; request WE2h-1): the warning is for an item whose TIP or GRIP point leaves the
                // frame. A real sword's grip runs on under the fist past the bottom edge, which first person draws
                // (spec 5.14.4), so a mask touching the bottom edge alone is the item held as it is held, not a frame
                // cutting what the sheet examines. The edges still go in the record (a sheet may read them); the
                // F1b case this was written for - a square frame cutting the guard at the right edge - still warns:
                // through the tip when the blade runs out past it, and through the points ahead of the grip
                // (ItemFrontPoints) when only the guard's quillon is cut.
                var grip = item.GlobalTransform.Origin;
                var tip = item.GlobalTransform * new Vector3(tipAlong, 0f, 0f);
                var gripIn = PointInFrame(grip);
                // CT-3 (spec 6.4 target 2): an upright hold's tip and blade may leave through the top edge alone.
                var upright = (v.Pose ?? Fp42().Pose!).Upright;
                bool Seen(Vector3 world) => PointInFrame(world) || (upright && FrameExit(world) == "top");
                var tipIn = Seen(tip);
                var xf = item.GlobalTransform;
                var frontOut = front.Count(p => !Seen(xf * p));
                if (proj[v.Name] is JsonObject rec)
                {
                    rec["edges"] = new JsonArray(edges.Select(e => (JsonNode?)e).ToArray());
                    rec["tipAlong"] = Num(tipAlong);
                    rec["tip"] = Px2(_cam.UnprojectPosition(tip));
                    rec["gripIn"] = gripIn;
                    rec["tipIn"] = tipIn;
                    rec["front"] = front.Length;
                    rec["frontOut"] = frontOut;
                }
                var outside = new List<string>();
                if (!gripIn) outside.Add("the grip");
                if (!tipIn) outside.Add("the tip");
                if (frontOut > 0) outside.Add($"{frontOut} of the {front.Length} points ahead of the grip");
                // The sentence names the edges the mask touches when it touches any; a point can also leave with no
                // edge touched (behind the camera, or past an edge no drawn pixel reaches), and then it says only that.
                if (outside.Count > 0)
                    Warn($"[peoplelab] {f.Id}: {v.Name}'s item " +
                         (edges.Count > 0 ? $"runs off the frame at the {string.Join(", ", edges)} edge{(edges.Count > 1 ? "s" : "")}" : "leaves the frame") +
                         $" (outside it: {string.Join(", ", outside)}); part of the item cannot be examined (the hilt reads a tier's fittings, spec 12.1)");
            }
        }
        finally
        {
            _vp!.Size = new Vector2I(Px, Px);
            foreach (var (m, material) in own) m.MaterialOverride = material;
            SetMaskMode(false, null);
            item.Visible = false;
            item.QueueFree();
            foreach (var b in bodies) b.Root.Visible = true;
        }
    }
    /// <summary>
    /// Places the camera. Orbit: on a sphere about <paramref name="target"/>, yaw 0 the figure's front (a body faces +X
    /// at facing 0), a negative pitch looking down (BodyLab's Aim). Eye: at the view's own <see cref="View.EyeY"/>
    /// (EyeHeight unless the view asks for another, CR6), <c>Dist</c> tiles out along the yaw, looking level at that
    /// same height -- <paramref name="target"/> is the orbit branch's target only; an Eye view names its own height
    /// on the view itself so a catalog slot's camera can differ without every other Eye view's target changing.
    /// </summary>
    private void Aim(Vector3 target, View v)
    {
        if (v.Item)
        {
            AimItem(v);
            return;
        }
        var y = Mathf.DegToRad(v.Yaw);
        _cam.Fov = v.Fov;
        if (v.Eye)
        {
            var flat = new Vector3(MathF.Cos(y), 0f, MathF.Sin(y));
            _cam.Position = flat * v.Dist + new Vector3(0f, v.EyeY, 0f);
            _cam.LookAt(new Vector3(0f, v.EyeY, 0f), Vector3.Up);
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

    /// <summary>
    /// CR6: a COLOUR capture's backdrop, for the catalog's non-mask shots -- ground hidden and a flat background in
    /// place of the live gameplay sky/ground WorldLook draws through SetMaskMode's "off" state. Unlike SetMaskMode this
    /// never swaps MSAA to the mask's 4x or any mesh's material: it only answers "what sits behind the item", for a
    /// shot that still draws the item's own real material. Called right after the colour pass's own
    /// SetMaskMode(false, ...) / SetMaskModeRace(false, ...) and after the pass has set its hour, which already put
    /// every other piece of state (ground, material, MSAA, the sun) back to the ordinary game look that call expects.
    /// <para>CT-1 (audit ledger S1-001): CR6 drew this backdrop with <c>_maskEnv</c> itself -- ambient light off and a
    /// linear tone map -- so every catalog colour image came out 2 to 7 times darker than the game draws the same
    /// item, its hues pulled toward the material's darkest channel. The backdrop now comes from ColourBackdropEnv, a
    /// copy of the game's own environment with only the background changed; the mask pass (SetMaskMode,
    /// SetMaskModeRace) still renders against <c>_maskEnv</c>'s black, so the coverage reading is untouched.</para>
    /// </summary>
    private void SetPlainBackdrop(bool on)
    {
        _ground.Visible = !on;
        _cam.Environment = on ? ColourBackdropEnv() : null;
    }

    /// <summary>
    /// CT-1: the colour backdrop's environment -- a copy of the live WorldLook environment (WorldLook.cs, read only)
    /// with <c>BackgroundMode = Color</c> and the flat neutral grey, so ONLY the background pixels differ from the
    /// game's: the sky still lights the figure (<c>AmbientLightSource = Sky</c>, as WorldLook sets it) and still shows
    /// in its sheen (<c>ReflectedLightSource = Sky</c>, set explicitly because WorldLook leaves it at its default,
    /// Background, which under a Color background would reflect the flat grey instead of the sky the game reflects);
    /// the filmic tone map, exposure, adjustments, glow, fog and SSAO ride along unchanged in the copy (the fog's
    /// sky affect excepted, below: it tints only the background).
    /// <para>What this cannot hold: the game's glow has a bloom term (every pixel feeds the glow at
    /// <c>GlowBloom</c>, not only the over-threshold ones) and its soft-light blend lays that glow back over the
    /// figure, so the figure's displayed brightness follows how bright its backdrop is. That is why the grey is a
    /// LIGHT one matched to the sky's displayed brightness (ColourBackdropGrey): against a mid-grey a figure read up
    /// to about 40% darker than against the noon sky (ledger S1-001's pairs; request CT-1-1). Glow is kept rather
    /// than switched off because without it the figure reads darker still (0.46 to 0.74 of the sky-lit capture), so
    /// dropping it would move further from the game, not closer.</para>
    /// <para>Copied at every call rather than once at stage build: the day/night cycle writes the live environment's
    /// ambient energy and fog colour for the hour a pass sets (DayNightCycle, held still between sets but moved by the
    /// time-of-day sheets), so a copy taken now is the light this pass's hour has, never a stale noon. The copy is
    /// shallow: the Sky resource (and so its already-computed radiance) is shared with the world, not rebuilt.</para>
    /// </summary>
    private global::Godot.Environment ColourBackdropEnv()
    {
        var env = (global::Godot.Environment)_worldEnv.Duplicate(false);
        env.BackgroundMode = global::Godot.Environment.BGMode.Color;
        env.BackgroundColor = ColourBackdropGrey;
        env.AmbientLightSource = global::Godot.Environment.AmbientSource.Sky;
        env.ReflectedLightSource = global::Godot.Environment.ReflectionSource.Sky;
        // The fog's sky affect is the one copied term that acts ONLY on the background: kept, it lays the world's
        // blue fog light over the grey (measured (124,134,144) instead of a neutral grey), so it is zeroed; the fog
        // itself, which is what touches the figure, is left exactly as the game has it.
        env.FogSkyAffect = 0f;
        return env;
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
            // Every drawn set's PersonBody figures, in registration order (races, then W2c's families and materials, which
            // draw through the same PersonBody path as the races set: a Planoman preview look, posed and swapped by the
            // body itself), so they are captured by the same loop below.
            var races = new List<RaceFig>();
            if (_ctx is not null)
                foreach (var set in Drawn())
                    if (set.Figures is { } figuresOf) races.AddRange(figuresOf());
            if (_ctx is not null)
            {
                // What the races figures were drawn under: the override (D93) and the race-set cameras (the turntable's
                // distance is per figure, 2.6 x its height; the nominal 1.70 is listed).
                _raw["peopleRace"] = PeopleRace.Current ?? "unset";
                _raw["raceTargetY"] = RaceTargetY;
                var rv = new JsonObject();
                foreach (var set in _sets.Views.Where(v => v.Record)) rv[set.Name] = ViewsJson(RaceViews(set.Name, 1.70f, 2.6f * 1.70f));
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
            // A set's own stage (no figure to draw: the details set's synthetic mesh), after every figure, so the figure sets
            // of the same run capture exactly as before. Its errors fail the run, as a figure's do.
            foreach (var set in Drawn())
            {
                if (set.Stage is not { } stage) continue;
                IReadOnlyList<string> errors;
                try { errors = await stage(); }
                catch (Exception ex) { errors = new[] { $"[peoplelab] {set.Name}: stage failed: {ex}" }; }
                foreach (var e in errors) Warn(e);
                if (errors.Count > 0) exit = 1;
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
        {
            var row = new JsonObject
            {
                ["yaw"] = v.Yaw, ["pitch"] = v.Pitch, ["fov"] = Num(v.Fov), ["dist"] = v.Name.StartsWith("turn_") ? (JsonNode?)"2.6 x apex" : Num(v.Dist),
                ["eye"] = v.Eye,
            };
            if (v.Item) row["item"] = true;   // fp42 (F1b) says so; no other view's record changes
            o[v.Name] = row;
        }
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
    // Looks drawn by PersonBody (revision 3, task S6, for the races set; every set after the bases draws this way)
    // =================================================================================================================

    // THE RACES SET (PeopleLab.Races.cs) draws every figure through the game's own people path - PeopleLibrary builds the
    // look (base body, pieces, masks, assembly) and a PersonBody(Preview) attaches it, poses it with the race's motion and
    // wings and swaps its LOD by camera distance - so what the sheets measure is what a preview villager is (S5's visible
    // check: a PersonBody of every race, drawn). The families, materials and examine sets draw through the same machinery
    // below. The bases set keeps W1d's raw-recipe path: it is the bare body before any look, and its captures stay
    // comparable with W1d's.

    /// <summary>The orbit target of every races-set game, high and eye-adjacent view: 0.45 of Planoman's 1.70, ONE point
    /// for every figure, so two races in one view are seen by the very same camera (a Nerrus is not looked at from a
    /// higher point than an Arval) and T37's masks differ only by the bodies. The turntable aims at 0.45 of each figure's
    /// own height, as the bases set does, because it frames one figure.</summary>
    private const float RaceTargetY = 0.45f * 1.70f;

    /// <summary>The camera distance PersonBody is told while posing a figure at a forced LOD (spec 5.8's player ladder,
    /// which a Preview body reads: A0 to 20 tiles, A1 to 48, A2 to 90, 10% hysteresis): the middle of each band, so the
    /// body's own LOD logic, not a lab override, picks the mesh.</summary>
    private static readonly float[] LodPoseDistance = { 0f, 30f, 60f };

    /// <summary>
    /// One races-set figure. <see cref="Features"/>: a detail layer's option by layer name (others at their default);
    /// <see cref="OmitGroups"/>: piece groups left out (a name feature removed for D109's with-minus-without area);
    /// <see cref="NoLayers"/>: every detail layer left out (T38's feature-free reference; the always-worn pieces stay);
    /// <see cref="States"/>: piece ids worn on top (the Nerrus visor, D105); <see cref="Lod"/>: the LOD the body is posed
    /// at (its PersonBody picks it from the camera distance); <see cref="ViewSet"/>: which cameras (see RaceViews);
    /// <see cref="Members"/>: a group shot (the lineup), each member a figure of its own placed at its offset.
    /// <para>What a set adds, through generic fields so this file names no set's own types (F1b, spec 14.1.2.5):
    /// <see cref="Worn"/>: pieces the set dresses the figure in (and the chest's splay), added after the race's own
    /// pieces and states; <see cref="Record"/>: keys copied into the figure's metrics_raw.json record after its states;
    /// <see cref="Region"/>: a REGION mask (T4's distance half) cut in some of its views; <see cref="Look"/>: the whole
    /// look, composed by the set (an examination row's); <see cref="Item"/>: the held item a view with
    /// <see cref="View.Item"/> frames alone (fp42); <see cref="PlainBackdrop"/> (CR6): the colour pass draws a plain
    /// backdrop (SetPlainBackdrop) instead of the live gameplay sky/ground, for a catalog figure.</para>
    /// </summary>
    private sealed record RaceFig(string Id, string Group, string Race, string Build, string Head, int Tone, int Accent,
                                  IReadOnlyDictionary<string, string>? Features, IReadOnlyList<string> OmitGroups, bool NoLayers,
                                  string Hair, IReadOnlyList<string> States, float Spread, int Lod, string ViewSet, bool Colour,
                                  IReadOnlyList<(RaceFig Member, Vector3 Offset)>? Members = null, string Set = "races",
                                  Func<LookContext, WornGear>? Worn = null, JsonObject? Record = null, RegionMask? Region = null,
                                  Func<LookContext, LookRecipe>? Look = null, Func<Node3D>? Item = null,
                                  string? GearSpec = null, string? HeldSpec = null,
                                  GearPathMode GearPath = GearPathMode.Legacy, HeldPathMode HeldPath = HeldPathMode.Legacy,
                                  bool PlainBackdrop = false, Fp42Pose? Pose = null);

    // THE FIGURE HOOKS (review 2, RV4R2-13; task F2e). Before them every figure was composed in one private method with no
    // gear path and no held slot (fact 179), so the armor track (layered outfits) and the weapons track (composed held
    // items) would each have had to edit this frozen file to dress a figure. Now a figure says WHAT it wears as data
    // (GearSpec, HeldSpec: strings the owning partial reads, e.g. an outfit or a held key) and WHICH path composes it
    // (GearPath, HeldPath: the strangler switches, D157, both Legacy by default), and ComposeLook composes it on
    // ctx.WithPaths(...) through two partial methods, each declared here, called once from ComposeLook, and implemented
    // in its track's partial: ComposeWorn in PeopleLab.Armor.cs (today's worn-family loop, moved there unchanged by F2e),
    // ComposeHeld in PeopleLab.Weapons.cs (empty until WE2h; C# then removes the call). PeopleHookSourceTests holds both.

    /// <summary>Adds the figure's worn pieces to <paramref name="pieces"/> (after the race's own pieces and states) and may
    /// set the chest's splay; implemented by the armor partial (PeopleLab.Armor.cs).</summary>
    partial void ComposeWorn(RaceFig f, LookContext ctx, List<LookPiece> pieces, ref float? chestSplay);

    /// <summary>Adds the figure's held items to <paramref name="held"/>; implemented by the weapons partial
    /// (PeopleLab.Weapons.cs, WE2h).</summary>
    partial void ComposeHeld(RaceFig f, LookContext ctx, List<HeldLook> held);

    /// <summary>What a set dresses a figure in: its pieces (each a look candidate, finished with the race's own) and the
    /// chest's splay, or null to keep the bare one.</summary>
    private sealed record WornGear(IReadOnlyList<LookPiece> Pieces, float? ChestSplay);

    /// <summary>A REGION mask (spec 11.1 T4's distance half): the look's triangles weighted most to <see cref="Joints"/>,
    /// captured in each of <see cref="Views"/> after the figure's own masks.</summary>
    private sealed record RegionMask(IReadOnlyList<string> Joints, IReadOnlySet<string> Views);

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

    // =================================================================================================================
    // Region masks and view sets (the families and materials sets themselves are in PeopleLab.Armor.cs since F1b)
    // =================================================================================================================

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

    /// <summary>
    /// The cameras of a view set, by name, from the registry (F1b): "full" (the bases set's thirteen, spec 12) and the
    /// examine sets' are registered here, the races figures' in PeopleLab.Races.cs (t37, contrast, lod0-2, wing, lineup,
    /// lineupSide) and the armor figures' in PeopleLab.Armor.cs (fam, famlite, mat), each case unchanged. An unknown
    /// name throws, naming it, as the old switch's default did.
    /// </summary>
    private List<View> RaceViews(string set, float height, float turnDist) => _sets.ViewsOf(set, height, turnDist);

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
        // Every figure composes on its OWN paths (the strangler switches, D157; spec 14.1.2.7: "PeopleLab sets choose a
        // path explicitly"), with the library's Details and Layers carried through, so a set that asks for the layered
        // kit or the composed held items gets them and every other figure runs the legacy path it always ran.
        var ctx = _ctx!.WithPaths(f.GearPath, f.HeldPath, _ctx.Details, _ctx.Layers);
        // An examination row (spec 12.1) composes its whole look itself, through the track's own look functions: the
        // lab draws exactly what the row's sentence describes.
        if (f.Look is { } compose) return compose(ctx);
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
        // What the figure's set dresses it in, after the race's own pieces and states, and the chest's splay in place of the
        // bare one: the armor partial's hook (W2c's families and materials since F2e moved the loop there), then the
        // weapons partial's held items.
        float? chestSplay = null;
        ComposeWorn(f, ctx, pieces, ref chestSplay);
        var held = new List<HeldLook>();
        ComposeHeld(f, ctx, held);
        if (f.OmitGroups.Count > 0)
            pieces = pieces.Where(p => kit.Pieces[p.PieceId].Group is not { } g || !f.OmitGroups.Contains(g)).ToList();
        var finished = CoreLookSteps.Finish(pieces, f.Race, f.Build, f.Head, ctx);
        var (wingOut, wingBack) = CoreLookSteps.WingYield(block, finished);
        return new LookRecipe
        {
            KitVersion = kit.KitVersion, Race = f.Race, Build = f.Build, Head = f.Head, SkinTone = f.Tone, AccentTone = f.Accent,
            HairTone = kit.Player.HairTone, UnderlayerTint = kit.Player.Underlayer, Muted = false,
            ArmSplayDeg = (chestSplay ?? PlayerLook.DefaultSplayDeg) + (float)(block?.RestSplayAddDeg ?? 0), WingOutDeg = wingOut, WingBackDeg = wingBack,
            Pieces = finished, Held = held.Count == 0 ? Array.Empty<HeldLook>() : held.ToArray(), Flair = Array.Empty<FlairItem>(), Mark = false, DevMarker = false,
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

    /// <summary>
    /// Ticks every body that is not yet Ready once a frame until all are (their looks built by the people pump and
    /// attached), at most <paramref name="seconds"/> of frames. False on a timeout or a failed build (the library logs
    /// why). A body that is already Ready is NOT ticked while it waits for the others: its tick count must not depend on
    /// how long its neighbours' looks take to build. That build time is wall-clock work, and it also depends on whether
    /// the shared people disk cache (user://people_cache, one directory for every sandbox and the real tree, with an
    /// eviction cap) holds each look, so a group figure (the races lineup) whose members kept ticking through the wait
    /// posed its first member at a different idle phase from run to run. F2e measured it: the same code posed F1b's
    /// lineup Versyn 0.00044 tiles off its own single figure (tone.versyn.standard.blunt.t0) and F2e's on it, so the
    /// lineup's 23 pictures differed while every single figure stayed byte-equal. Every body now enters the rest ticks
    /// at tick 1, whatever the wait was, so a group member poses exactly as the same figure alone (a cache-off capture,
    /// every look built cold, gives the same bytes as a warm one).
    /// </summary>
    private async Task<bool> WaitReady(IReadOnlyList<RaceBody> bodies, double seconds = 180)
    {
        var start = Time.GetTicksMsec();
        while (bodies.Any(b => !b.Body.Ready))
        {
            foreach (var b in bodies)
                if (!b.Body.Ready) TickRace(b, 0f);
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
        // The set's own keys (W2c: what the figure wears, its item material and region slot; examine: the source,
        // subject, tier, sentence and views), so the sheet groups and windows by the record, never by parsing the id.
        // Cloned: a node has one parent, and the figure's record template may be captured again (the viewer).
        foreach (var (key, value) in f.Record ?? new JsonObject()) rec[key] = value?.DeepClone();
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
            var all = RaceViews(f.ViewSet, top, turnDist);
            // The body's views; the item views (fp42) frame the held item alone and are captured after them, so a set
            // without one captures exactly what it did before F1b.
            var views = all.Where(v => !v.Item).ToList();
            var shots = new JsonArray();
            var proj = new JsonObject();
            Vector3 Target(View v) => new(0f, v.Name.StartsWith("turn_", StringComparison.Ordinal) ? 0.45f * top : RaceTargetY, 0f);
            _day?.SetFraction(NoonFraction);
            SetMaskModeRace(false, bodies);
            // CR6: a catalog figure's colour shots draw a plain backdrop, never the live gameplay sky/ground this
            // call just put back; SetMaskModeRace(false, ...) above already restored every other piece of state
            // (ground visible, real material, MSAA off) this only overrides the one thing CR6 asks to change. CT-1:
            // that backdrop keeps the game's light (ColourBackdropEnv), so only the background pixels change.
            if (f.PlainBackdrop) SetPlainBackdrop(true);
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
            if (f.Region is { } regionMask && f.Members is null)
            {
                // T4's distance half (spec 11.1, 12): the REGION mask of the figure in the four distance views - only the
                // triangles whose three vertices are weighted most to a joint of the slot's set, drawn from the look's own
                // LOD0 arrays on the body's own skeleton, so the region rides exactly the pose the full mask was taken in.
                var region = RegionMesh(first, regionMask.Joints);
                first.Body.MeshInstance!.Visible = false;
                foreach (var v in views.Where(v => regionMask.Views.Contains(v.Name)))
                {
                    Aim(Target(v), v);
                    await Shot(P("rmask_" + v.Name));
                    shots.Add((JsonNode?)("rmask_" + v.Name));
                }
                first.Body.MeshInstance!.Visible = true;
                region.QueueFree();
            }
            SetMaskModeRace(false, bodies);
            if (all.Where(v => v.Item).ToList() is { Count: > 0 } itemViews)
                await CaptureItemViews(f, bodies, itemViews, shots, proj, errors, P);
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
        // The named set's viewer list (races: its layers, lineup, wings and reference tones; families: its colour figures),
        // else its figures; "all" and the bases set show the bases, as before the registry.
        if (_set?.Viewer is { } viewer && _ctx is not null) _raceList = viewer();
        else if (_set?.Figures is { } figures && _ctx is not null) _raceList = figures();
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
