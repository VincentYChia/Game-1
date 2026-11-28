using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

/// <summary>A point or offset in viewmodel rig space (the camera's space: x right, y up, z forward), in tiles.
/// Core never references Godot, so the viewmodel config carries its own three numbers.</summary>
public readonly record struct LookVec3(double X, double Y, double Z)
{
    public static LookVec3 Lerp(LookVec3 a, LookVec3 b, double t)
        => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
}

/// <summary>D3: the horizontal FOV slider (degrees, defined at <see cref="ReferenceAspect"/>), the third-person
/// vertical FOV, and the vertical first-person FOV capsule mode keeps (D61).</summary>
public sealed record FovRule(double MinH, double MaxH, double DefaultH, double Step, double ReferenceAspect,
                             double ThirdPersonV, double CapsuleFirstV);

/// <summary>D1: the captured-mouse look, radians per pixel and the pitch clamp in radians.</summary>
public sealed record LookRule(double Sensitivity, double PitchMin, double PitchMax);

/// <summary>One row of the anchor table (D2, section 6.4): at horizontal FOV <see cref="FovH"/>, both shoulders
/// move by <see cref="Rig"/> and the right hand rests at <see cref="Hand"/>.</summary>
public sealed record AnchorRow(double FovH, LookVec3 Rig, LookVec3 Hand);

/// <summary>The shoulder joints' rest points in rig space, before the anchor's rig offset.</summary>
public sealed record ShoulderRule(LookVec3 Right, LookVec3 Left);

/// <summary>An off-hand family's rest: an offset from the mirrored anchor hand, and the item's yaw in degrees.</summary>
public sealed record OffhandRow(LookVec3 Hand, double Yaw);

/// <summary>One keyframe of a pose class: the hand offset added to the anchor's rest hand, and the item's
/// orientation in rig space (degrees) where the keyframe sets one. A contact keyframe has none: in the active
/// window the blade's direction is the carrier's (D11).</summary>
public sealed record PoseKey(LookVec3 Hand, double? Pitch, double? Yaw, double? Roll);

/// <summary>
/// One entry of viewmodel.json poses (section 6.5), split by the JSON shape of each of its values, because the
/// classes are not uniform: a keyframe is an object (<see cref="Keys"/>: rest, windup, contact, follow, bowDraw,
/// gatherUp, ...), a reference is a string (<see cref="Refs"/>: toolSwing's "tool.rest", shieldMain's "unarmed"),
/// a timing or length is a number (<see cref="Numbers"/>: downMs, drawLength, ...) and a bare point is an array
/// (<see cref="Vectors"/>: cast.hand, equip.lower). A new class or key needs no code here.
/// </summary>
public sealed record PoseClass(IReadOnlyDictionary<string, PoseKey> Keys, IReadOnlyDictionary<string, string> Refs,
                               IReadOnlyDictionary<string, double> Numbers, IReadOnlyDictionary<string, LookVec3> Vectors);

/// <summary>D11: the windup mirrors when the carrier starts on the left; the share of the active window over which
/// the held item settles into the ribbon's plane.</summary>
public sealed record SwingRule(bool MirrorWhenStartLeft, double InPlaneBlend);

/// <summary>Section 6.7: bob, look lag, landing dip, sprint pose and hit flinch, all scaled by the comfort setting.
/// Tiles, degrees and milliseconds.</summary>
public sealed record MotionRule(double BobCycleTiles, double BobWalk, double BobSprint, double BobLateral,
                                double LagGain, double LagMax, double LagStiffness, double LagDamping,
                                double LandDip, double LandMs, LookVec3 SprintHand, double SprintRoll,
                                double FlinchPitch, double FlinchStiffness);

/// <summary>The motion-comfort scale's default (D13).</summary>
public sealed record ComfortRule(double Default);

/// <summary>D43: the viewmodel shows below <see cref="ViewmodelShowBelow"/> of eased distance; the body is shadow
/// only below <see cref="BodyHiddenBelow"/> and fully drawn above <see cref="BodyOpaqueAbove"/> of real
/// camera-to-head distance.</summary>
public sealed record ViewSwitchRule(double ViewmodelShowBelow, double BodyHiddenBelow, double BodyOpaqueAbove);

/// <summary>D1, D47, D77: the capture switch variable; the variables that switch capture off; the dry-run subset;
/// the play switches that never change capture; and how far ahead a level-look skill aims, in tiles.</summary>
public sealed record CaptureRule(string Env, IReadOnlyList<string> AutomationEnv, IReadOnlyList<string> DryRunEnv,
                                 IReadOnlyList<string> OtherEnv, double SkillFallbackTiles);

/// <summary>D46: the crosshair, in pixels, and its alpha.</summary>
public sealed record CrosshairRule(int DotPx, int TickPx, int GapPx, double Alpha, int OutlinePx);

/// <summary>Section 6.3 and D42: the depth pull, and the near-plane rule's depth and frustum margin.</summary>
public sealed record ShaderRule(double DepthPull, double NearCut, double FrustumMargin);

/// <summary>D40: the player's swing ribbon draw height in mesh mode, first and third person, and the ceiling W4
/// may raise the first-person height to.</summary>
public sealed record RibbonRule(double DrawHeightFirst, double DrawHeightThird, double MaxFirst);

/// <summary>D41, D63: the arrow's draw height in mesh mode and its launch blend from the nock.</summary>
public sealed record ArrowRule(double DrawHeight, double LaunchBlendMs);

/// <summary>D39: the clamp on the rig pitch over the windup, degrees.</summary>
public sealed record StrikePitchRule(double Min, double Max);

/// <summary>
/// viewmodel.json: the first-person viewmodel (people spec 3.6). The FOV slider and its conversion, the anchor
/// table, the per-class poses, motion and comfort, the view switch, capture and the crosshair, the depth pull,
/// the ribbon and arrow draw heights and the strike pitch clamp.
///
/// THE POSTURE is gear-looks.json's (D54): <see cref="BuiltIn"/> is the shipped file as the build embedded it
/// (F0; LookConfigTests.ViewmodelDefaultsEqualTheFile); a missing or broken file is the built-in plus one warning;
/// wrong types throw from <see cref="Parse"/>; unknown keys, missing settings and broken rules are one notice
/// each. W4e tunes the anchors and poses in the file alone against the framing targets.
/// <see cref="Mirror"/> is reserved (D13): <c>true</c> is one notice and reads as false.
/// </summary>
public sealed class ViewmodelConfig
{
    public const string FileName = "viewmodel.json";

    public required FovRule Fov { get; init; }
    public required LookRule Look { get; init; }
    /// <summary>Sorted by <see cref="AnchorRow.FovH"/>, strictly rising, never empty.</summary>
    public required IReadOnlyList<AnchorRow> Anchors { get; init; }
    public required ShoulderRule Shoulders { get; init; }
    /// <summary>Off-hand family (buckler, kite, tower, prop) to its rest.</summary>
    public required IReadOnlyDictionary<string, OffhandRow> Offhand { get; init; }
    /// <summary>Pose class (a weapon class word, bow, tool, toolSwing, fishing_rod, shieldMain, cast, equip) to
    /// its keyframes, references, numbers and points.</summary>
    public required IReadOnlyDictionary<string, PoseClass> Poses { get; init; }
    public required SwingRule Swing { get; init; }
    public required MotionRule Motion { get; init; }
    public required ComfortRule Comfort { get; init; }
    public required ViewSwitchRule ViewSwitch { get; init; }
    public required CaptureRule Capture { get; init; }
    public required CrosshairRule Crosshair { get; init; }
    public required ShaderRule Shader { get; init; }
    public required RibbonRule Ribbon { get; init; }
    public required ArrowRule Arrow { get; init; }
    public required StrikePitchRule StrikePitch { get; init; }
    /// <summary>D50: how long after the last gather the tool stays out, milliseconds.</summary>
    public required double ToolHoldMs { get; init; }
    /// <summary>Always false in v1 (D13: right-handed only; the flag is reserved).</summary>
    public required bool Mirror { get; init; }

    /// <summary>Unknown keys, missing settings and broken rules, one line each, in file order. Empty for the
    /// shipped file.</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();

    // ---- the conversions (T24) ---------------------------------------------------------------------

    /// <summary>The slider's range: a stored or typed horizontal FOV outside [MinH, MaxH] is read at the
    /// nearest end.</summary>
    public double ClampFovH(double fovH) => Math.Clamp(fovH, Fov.MinH, Fov.MaxH);

    /// <summary>
    /// D3: the slider's horizontal degrees, defined at the reference aspect (16:9), to the vertical degrees Godot's
    /// KEEP_HEIGHT camera takes: <c>v = 2 atan(tan(h/2) / referenceAspect)</c>. 90 h is 58.72 v. Converting once,
    /// at the reference aspect, is what makes a wider screen see more to the sides (Hor+) instead of less above
    /// and below.
    /// </summary>
    public double VerticalFov(double fovH)
    {
        var h = ClampFovH(fovH) * Math.PI / 180.0;
        return 2.0 * Math.Atan(Math.Tan(h / 2.0) / Fov.ReferenceAspect) * 180.0 / Math.PI;
    }

    /// <summary>The first-person vertical FOV the camera uses: the slider's conversion in mesh mode, today's
    /// capsule FOV (92 v) in capsule mode, so capsule mode stays today's game (D61).</summary>
    public double FirstFovV(bool meshMode, double fovH) => meshMode ? VerticalFov(fovH) : Fov.CapsuleFirstV;

    /// <summary>D2, section 6.4: the anchor table interpolated linearly in horizontal FOV; outside the table's
    /// range, its first or last row.</summary>
    public (LookVec3 Rig, LookVec3 Hand) AnchorAt(double fovH)
    {
        var rows = Anchors;
        if (fovH <= rows[0].FovH) return (rows[0].Rig, rows[0].Hand);
        for (var i = 1; i < rows.Count; i++)
        {
            if (fovH > rows[i].FovH) continue;
            var a = rows[i - 1];
            var b = rows[i];
            var t = (fovH - a.FovH) / (b.FovH - a.FovH);
            return (LookVec3.Lerp(a.Rig, b.Rig, t), LookVec3.Lerp(a.Hand, b.Hand, t));
        }
        var last = rows[^1];
        return (last.Rig, last.Hand);
    }

    // ---- the built-in copy --------------------------------------------------------------------------

    /// <summary>The shipped viewmodel.json AS THE BUILD EMBEDDED IT (F0, C3), parsed by <see cref="Parse(string)"/>'s
    /// own code on first use: there is no hand-typed twin, so a new row in the file is the built-in's row too after the
    /// next build, with no C# edit. LookConfigTests holds "the embedded copy equals the file". W4e tunes the anchors
    /// and poses in the file alone.</summary>
    public static ViewmodelConfig BuiltIn => EmbeddedCopy.Value;

    private static readonly Lazy<ViewmodelConfig> EmbeddedCopy =
        new(() => LookConfigFile.ParseEmbedded(FileName, json => Parse(json, null)));

    // ---- loading -----------------------------------------------------------------------------------

    /// <summary>Loads &lt;contentRoot&gt;/Definitions.JSON/viewmodel.json. Never throws, never null: on any
    /// failure <see cref="BuiltIn"/> (the very instance) plus one warning.</summary>
    public static (ViewmodelConfig Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
        => LookConfigFile.Load(contentRoot, FileName, "viewmodel", () => BuiltIn, Parse, c => c.Notices);

    /// <summary>Strict on types: throws FormatException naming the key path. Everything else is a notice on
    /// the result.</summary>
    public static ViewmodelConfig Parse(string json) => Parse(json, () => BuiltIn);

    /// <summary>The one parser of the file and of its embedded copy. <paramref name="builtIn"/> is asked for only
    /// when a setting is missing; it is null while the embedded copy itself is parsed (<see cref="BuiltIn"/>), and
    /// the reader is then COMPLETE: a missing setting throws, because there is nothing beneath that copy to
    /// fall back to.</summary>
    private static ViewmodelConfig Parse(string json, Func<ViewmodelConfig>? builtIn)
    {
        var r = new LookConfigReader(FileName, complete: builtIn is null);
        var root = r.Root(json);
        ViewmodelConfig d() => builtIn!();
        r.OnlyKnown(root, "", "fov", "look", "anchors", "shoulders", "offhand", "poses", "swing", "motion", "comfort",
                    "viewSwitch", "capture", "crosshair", "shader", "ribbon", "arrow", "strikePitch", "toolHoldMs",
                    "mirror");

        // A broken anchor table falls back to the built-in's WHOLE table (a half-table would interpolate between
        // rows nobody framed together). The embedded copy has no built-in beneath it, so there the break throws.
        IReadOnlyList<AnchorRow> BuiltInAnchors(string p)
            => builtIn is not null
                ? d().Anchors
                : throw new FormatException($"{FileName} {p}: the embedded copy breaks the anchor rule, and has no " +
                                            "built-in table beneath it");

        LookVec3 Vec(JsonNode? n, string p)
        {
            var a = r.Arr(n, p);
            if (a.Count != 3) throw r.Bad(p, "an [x, y, z] array", n);
            return new LookVec3(r.Num(a[0], p + "[0]"), r.Num(a[1], p + "[1]"), r.Num(a[2], p + "[2]"));
        }

        var fov = r.Field(root, "fov", "", () => d().Fov, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "minH", "maxH", "defaultH", "step", "referenceAspect", "thirdPersonV", "capsuleFirstV");
            FovRule f() => d().Fov;
            return new FovRule(r.Field(o, "minH", p, () => f().MinH, r.Num), r.Field(o, "maxH", p, () => f().MaxH, r.Num),
                               r.Field(o, "defaultH", p, () => f().DefaultH, r.Num), r.Field(o, "step", p, () => f().Step, r.Num),
                               r.Field(o, "referenceAspect", p, () => f().ReferenceAspect, r.Num),
                               r.Field(o, "thirdPersonV", p, () => f().ThirdPersonV, r.Num),
                               r.Field(o, "capsuleFirstV", p, () => f().CapsuleFirstV, r.Num));
        });
        var look = r.Field(root, "look", "", () => d().Look, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "sensitivity", "pitchMin", "pitchMax");
            return new LookRule(r.Field(o, "sensitivity", p, () => d().Look.Sensitivity, r.Num),
                                r.Field(o, "pitchMin", p, () => d().Look.PitchMin, r.Num),
                                r.Field(o, "pitchMax", p, () => d().Look.PitchMax, r.Num));
        });
        var anchors = r.Field(root, "anchors", "", () => d().Anchors, (n, p) =>
        {
            IReadOnlyList<AnchorRow> rows = r.List(n, p, (e, ep) =>
            {
                var o = r.Obj(e, ep);
                r.OnlyKnown(o, ep, "fovH", "rig", "hand");
                return new AnchorRow(r.Num(r.Required(o, "fovH", ep), ep + ".fovH"), Vec(r.Required(o, "rig", ep), ep + ".rig"),
                                     Vec(r.Required(o, "hand", ep), ep + ".hand"));
            });
            // AnchorAt interpolates between neighbours, so the rows must rise strictly: an empty table has
            // nothing to read and a repeated FOV divides by zero. Either is a notice and the built-in table.
            for (var i = 1; i < rows.Count; i++)
                if (rows[i].FovH <= rows[i - 1].FovH)
                {
                    r.Notice($"{p}[{i}].fovH: {LookConfigReader.F(rows[i].FovH)} does not rise, using the built-in table");
                    return BuiltInAnchors(p);
                }
            if (rows.Count == 0)
            {
                r.Notice($"{p}: empty, using the built-in table");
                return BuiltInAnchors(p);
            }
            return rows;
        });
        var shoulders = r.Field(root, "shoulders", "", () => d().Shoulders, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "right", "left");
            return new ShoulderRule(r.Field(o, "right", p, () => d().Shoulders.Right, Vec), r.Field(o, "left", p, () => d().Shoulders.Left, Vec));
        });
        var offhand = r.Field(root, "offhand", "", () => d().Offhand, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "hand", "yaw");
            return new OffhandRow(Vec(r.Required(o, "hand", ep), ep + ".hand"), r.Num(r.Required(o, "yaw", ep), ep + ".yaw"));
        }));
        var poses = r.Field(root, "poses", "", () => d().Poses, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var keys = new Dictionary<string, PoseKey>(StringComparer.Ordinal);
            var refs = new Dictionary<string, string>(StringComparer.Ordinal);
            var numbers = new Dictionary<string, double>(StringComparer.Ordinal);
            var vectors = new Dictionary<string, LookVec3>(StringComparer.Ordinal);
            foreach (var (key, value) in r.Entries(r.Obj(e, ep)))
            {
                var kp = LookConfigReader.Join(ep, key);
                switch (value)
                {
                    case JsonObject ko:
                        r.OnlyKnown(ko, kp, "hand", "pitch", "yaw", "roll");
                        double? Opt(string k) => ko.TryGetPropertyValue(k, out var v) ? r.Num(v, kp + "." + k) : null;
                        keys[key] = new PoseKey(Vec(r.Required(ko, "hand", kp), kp + ".hand"), Opt("pitch"), Opt("yaw"), Opt("roll"));
                        break;
                    case JsonArray:
                        vectors[key] = Vec(value, kp);
                        break;
                    case JsonValue jv when jv.GetValueKind() == System.Text.Json.JsonValueKind.String:
                        refs[key] = r.Str(value, kp);
                        break;
                    default:
                        numbers[key] = r.Num(value, kp);
                        break;
                }
            }
            return new PoseClass(keys, refs, numbers, vectors);
        }));
        var swing = r.Field(root, "swing", "", () => d().Swing, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "mirrorWhenStartLeft", "inPlaneBlend");
            return new SwingRule(r.Field(o, "mirrorWhenStartLeft", p, () => d().Swing.MirrorWhenStartLeft, r.Bool),
                                 r.Field(o, "inPlaneBlend", p, () => d().Swing.InPlaneBlend, r.Num));
        });
        var motion = r.Field(root, "motion", "", () => d().Motion, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "bobCycleTiles", "bobWalk", "bobSprint", "bobLateral", "lagGain", "lagMax", "lagStiffness",
                        "lagDamping", "landDip", "landMs", "sprintHand", "sprintRoll", "flinchPitch", "flinchStiffness");
            MotionRule m() => d().Motion;
            return new MotionRule(r.Field(o, "bobCycleTiles", p, () => m().BobCycleTiles, r.Num), r.Field(o, "bobWalk", p, () => m().BobWalk, r.Num),
                                  r.Field(o, "bobSprint", p, () => m().BobSprint, r.Num), r.Field(o, "bobLateral", p, () => m().BobLateral, r.Num),
                                  r.Field(o, "lagGain", p, () => m().LagGain, r.Num), r.Field(o, "lagMax", p, () => m().LagMax, r.Num),
                                  r.Field(o, "lagStiffness", p, () => m().LagStiffness, r.Num),
                                  r.Field(o, "lagDamping", p, () => m().LagDamping, r.Num), r.Field(o, "landDip", p, () => m().LandDip, r.Num),
                                  r.Field(o, "landMs", p, () => m().LandMs, r.Num), r.Field(o, "sprintHand", p, () => m().SprintHand, Vec),
                                  r.Field(o, "sprintRoll", p, () => m().SprintRoll, r.Num),
                                  r.Field(o, "flinchPitch", p, () => m().FlinchPitch, r.Num),
                                  r.Field(o, "flinchStiffness", p, () => m().FlinchStiffness, r.Num));
        });
        var comfort = r.Field(root, "comfort", "", () => d().Comfort, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "default");
            return new ComfortRule(r.Field(o, "default", p, () => d().Comfort.Default, r.Num));
        });
        var viewSwitch = r.Field(root, "viewSwitch", "", () => d().ViewSwitch, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "viewmodelShowBelow", "bodyHiddenBelow", "bodyOpaqueAbove");
            ViewSwitchRule v() => d().ViewSwitch;
            return new ViewSwitchRule(r.Field(o, "viewmodelShowBelow", p, () => v().ViewmodelShowBelow, r.Num),
                                      r.Field(o, "bodyHiddenBelow", p, () => v().BodyHiddenBelow, r.Num),
                                      r.Field(o, "bodyOpaqueAbove", p, () => v().BodyOpaqueAbove, r.Num));
        });
        var capture = r.Field(root, "capture", "", () => d().Capture, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "env", "automationEnv", "dryRunEnv", "otherEnv", "skillFallbackTiles");
            CaptureRule c() => d().Capture;
            return new CaptureRule(r.Field(o, "env", p, () => c().Env, r.Str), r.Field(o, "automationEnv", p, () => c().AutomationEnv, r.StrList),
                                   r.Field(o, "dryRunEnv", p, () => c().DryRunEnv, r.StrList),
                                   r.Field(o, "otherEnv", p, () => c().OtherEnv, r.StrList),
                                   r.Field(o, "skillFallbackTiles", p, () => c().SkillFallbackTiles, r.Num));
        });
        var crosshair = r.Field(root, "crosshair", "", () => d().Crosshair, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "dotPx", "tickPx", "gapPx", "alpha", "outlinePx");
            CrosshairRule c() => d().Crosshair;
            return new CrosshairRule(r.Field(o, "dotPx", p, () => c().DotPx, r.Int), r.Field(o, "tickPx", p, () => c().TickPx, r.Int),
                                     r.Field(o, "gapPx", p, () => c().GapPx, r.Int), r.Field(o, "alpha", p, () => c().Alpha, r.Num),
                                     r.Field(o, "outlinePx", p, () => c().OutlinePx, r.Int));
        });
        var shader = r.Field(root, "shader", "", () => d().Shader, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "depthPull", "nearCut", "frustumMargin");
            return new ShaderRule(r.Field(o, "depthPull", p, () => d().Shader.DepthPull, r.Num),
                                  r.Field(o, "nearCut", p, () => d().Shader.NearCut, r.Num),
                                  r.Field(o, "frustumMargin", p, () => d().Shader.FrustumMargin, r.Num));
        });
        var ribbon = r.Field(root, "ribbon", "", () => d().Ribbon, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "drawHeightFirst", "drawHeightThird", "maxFirst");
            return new RibbonRule(r.Field(o, "drawHeightFirst", p, () => d().Ribbon.DrawHeightFirst, r.Num),
                                  r.Field(o, "drawHeightThird", p, () => d().Ribbon.DrawHeightThird, r.Num),
                                  r.Field(o, "maxFirst", p, () => d().Ribbon.MaxFirst, r.Num));
        });
        var arrow = r.Field(root, "arrow", "", () => d().Arrow, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "drawHeight", "launchBlendMs");
            return new ArrowRule(r.Field(o, "drawHeight", p, () => d().Arrow.DrawHeight, r.Num),
                                 r.Field(o, "launchBlendMs", p, () => d().Arrow.LaunchBlendMs, r.Num));
        });
        var strikePitch = r.Field(root, "strikePitch", "", () => d().StrikePitch, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "min", "max");
            return new StrikePitchRule(r.Field(o, "min", p, () => d().StrikePitch.Min, r.Num), r.Field(o, "max", p, () => d().StrikePitch.Max, r.Num));
        });
        var toolHoldMs = r.Field(root, "toolHoldMs", "", () => d().ToolHoldMs, r.Num);
        var mirror = r.Field(root, "mirror", "", () => d().Mirror, r.Bool);

        // ---- rules a value of the right type can still break (one notice each) ----

        // D13: right-handed only in v1. Honouring the flag would mirror poses no test has framed.
        if (mirror)
        {
            r.Notice("mirror: true is reserved (D13) and refused in v1, so the viewmodel stays right-handed (read as false)");
            mirror = false;
        }
        if (!(fov.MinH < fov.MaxH) || fov.DefaultH < fov.MinH || fov.DefaultH > fov.MaxH)
            r.Notice($"fov: the default {LookConfigReader.F(fov.DefaultH)} must lie in [minH, maxH] with minH < maxH");
        if (fov.ReferenceAspect <= 0)
            r.Notice($"fov.referenceAspect: {LookConfigReader.F(fov.ReferenceAspect)} is not > 0, so no FOV converts");
        // D77: a dry-run variable keeps the policy running without touching the cursor, which only means
        // something for a variable that would otherwise switch capture off.
        foreach (var name in capture.DryRunEnv.Where(v => !capture.AutomationEnv.Contains(v, StringComparer.Ordinal)))
            r.Notice($"capture.dryRunEnv: {name} is not in automationEnv");
        foreach (var name in capture.OtherEnv.Where(v => capture.AutomationEnv.Contains(v, StringComparer.Ordinal)))
            r.Notice($"capture.otherEnv: {name} is also in automationEnv, so it would both keep and switch off capture");
        if (ribbon.DrawHeightFirst > ribbon.MaxFirst)
            r.Notice($"ribbon.drawHeightFirst: {LookConfigReader.F(ribbon.DrawHeightFirst)} is above maxFirst {LookConfigReader.F(ribbon.MaxFirst)}");
        if (strikePitch.Min > strikePitch.Max)
            r.Notice($"strikePitch: min {LookConfigReader.F(strikePitch.Min)} is above max {LookConfigReader.F(strikePitch.Max)}");
        // A reference names another class's keyframe ("tool.rest") or a whole pose source ("unarmed", or the
        // "offhand" table): one that resolves to nothing would leave that hand with no pose at all.
        foreach (var (cls, pose) in poses)
            foreach (var (key, target) in pose.Refs)
            {
                var dot = target.IndexOf('.');
                var ok = dot < 0
                    ? target == "offhand" || poses.ContainsKey(target)
                    : poses.TryGetValue(target[..dot], out var tc) && tc.Keys.ContainsKey(target[(dot + 1)..]);
                if (!ok) r.Notice($"poses.{cls}.{key}: \"{target}\" names no pose class or keyframe");
            }

        return new ViewmodelConfig
        {
            Fov = fov, Look = look, Anchors = anchors, Shoulders = shoulders, Offhand = offhand, Poses = poses,
            Swing = swing, Motion = motion, Comfort = comfort, ViewSwitch = viewSwitch, Capture = capture,
            Crosshair = crosshair, Shader = shader, Ribbon = ribbon, Arrow = arrow, StrikePitch = strikePitch,
            ToolHoldMs = toolHoldMs, Mirror = mirror, Notices = r.Notices.ToArray(),
        };
    }
}
