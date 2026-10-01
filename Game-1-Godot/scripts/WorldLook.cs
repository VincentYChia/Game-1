using System.Globalization;
using Godot;

namespace Game1.Godot;

/// <summary>
/// The shared game lighting: sun, procedural sky and environment. Creature palettes are
/// calibrated under exactly this light (spec D17), so anything that previews a body must
/// build it from here rather than from a hand-made copy of the numbers.
/// </summary>
public static class WorldLook
{
    /// <summary>The ground colour the terrain paints before biome blending. BodyLab builds its
    /// preview floor from it, so a creature is judged against the ground it will stand on.</summary>
    public static readonly Color GrassAlbedo = new(0.30f, 0.45f, 0.22f);

    /// <summary>
    /// Build the shared game light under <paramref name="parent"/>: the sun, then the world
    /// environment, then (if enabled) the day/night cycle, in that child order. Moved verbatim from
    /// WorldBootstrap.AddSun, which now only stores what this returns; WORLDLOOK_DUMP proves the two
    /// build the identical look, including the fog, SDFGI and day/night branches the default config
    /// never takes.
    /// </summary>
    public static (DirectionalLight3D Sun, ProceduralSkyMaterial Sky, global::Godot.Environment Env,
                   DayNightCycle? DayNight) Build(Node parent, float saturation, float contrast,
                                              float glow, bool volFog, bool sdfgi, bool dayNight)
    {
        var sun = new DirectionalLight3D
        {
            Name = "Sun",
            ShadowEnabled = true,
            // Shadows only in the near field (2 splits, ~180u) instead of the default 4-split
            // full-range cascade — far terrain + distant forests no longer pay for shadow passes,
            // a big win with the huge merged terrain mesh, and near shadows still read.
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowMaxDistance = 180f,
            LightColor = new Color(1f, 0.96f, 0.87f),
            LightEnergy = 1.25f,
            Rotation = new Vector3(Mathf.DegToRad(-48), Mathf.DegToRad(35), 0),
            LightVolumetricFogEnergy = 1.0f,
        };
        parent.AddChild(sun);

        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.28f, 0.48f, 0.78f),
            SkyHorizonColor = new Color(0.72f, 0.80f, 0.86f),
            GroundHorizonColor = new Color(0.68f, 0.72f, 0.74f),
            GroundBottomColor = new Color(0.30f, 0.33f, 0.35f),
            SunAngleMax = 12f,
        };

        var env = new global::Godot.Environment
        {
            BackgroundMode = global::Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky, ProcessMode = Sky.ProcessModeEnum.Realtime },
            AmbientLightSource = global::Godot.Environment.AmbientSource.Sky,
            AmbientLightEnergy = 0.6f,
            TonemapMode = global::Godot.Environment.ToneMapper.Filmic,
            TonemapExposure = 1.0f,

            FogEnabled = true,
            FogLightColor = new Color(0.76f, 0.83f, 0.90f),
            // Gentle distance haze only — was 0.00045 (~36% opaque by 1km), which buried
            // every mid/far vista in murk. At 0.00014 distant mountains read through a
            // soft atmospheric veil instead of a brown wall.
            FogDensity = 0.00014f,
            FogSkyAffect = 0.1f,

            AdjustmentEnabled = true,
            AdjustmentSaturation = saturation,
            AdjustmentContrast = contrast,
            AdjustmentBrightness = 1.0f,

            GlowEnabled = true,
            GlowIntensity = 0.9f,
            GlowStrength = glow,
            GlowBloom = 0.15f,
            GlowBlendMode = global::Godot.Environment.GlowBlendModeEnum.Softlight,
            GlowHdrThreshold = 1.0f,

            // SSAO kept but lighter (contact shadows without the full cost); SSIL (screen-space
            // indirect light) is very expensive for a subtle bounce, so it is OFF for speed.
            SsaoEnabled = true,
            SsaoRadius = 1.0f,
            SsaoIntensity = 1.2f,
            SsaoPower = 1.5f,
            SsilEnabled = false,
        };
        env.SetGlowLevel(0, 1.0f);
        env.SetGlowLevel(1, 1.0f);
        env.SetGlowLevel(2, 0.6f);

        if (volFog)
        {
            env.VolumetricFogEnabled = true;
            // Was 0.015 over 120u — ~83% extinction by 120u, i.e. a pea-soup wall that
            // hid the whole world past arm's reach. 0.0022 over 200u is a soft, godray-
            // carrying haze that adds depth without erasing the vista.
            env.VolumetricFogDensity = 0.0022f;
            env.VolumetricFogAlbedo = new Color(0.90f, 0.93f, 1f);
            env.VolumetricFogLength = 200f;
            env.VolumetricFogAnisotropy = 0.3f;
        }
        if (sdfgi)
        {
            env.SdfgiEnabled = true;
            env.SdfgiUseOcclusion = true;
        }

        parent.AddChild(new WorldEnvironment { Environment = env });

        DayNightCycle? cycle = null;
        if (dayNight)
        {
            cycle = new DayNightCycle(sun, sky, env) { Name = "DayNightCycle" };
            parent.AddChild(cycle);
        }

        return (sun, sky, env, cycle);
    }

    /// <summary>
    /// WORLDLOOK_DUMP support: every property of each node <paramref name="parent"/> gained at
    /// child index <paramref name="from"/> and later, followed into every Resource those nodes
    /// hold (environment, sky, sky material), one "tag|path = value" line each, sorted by name.
    /// It dumps the whole property list, not a hand-picked set, so a property the look build
    /// forgets or adds shows up without anyone having to remember to list it. A pixel capture
    /// cannot prove the build unchanged: the day/night clock and the TIME-driven terrain and
    /// water shaders make two captures of unchanged code differ.
    /// </summary>
    public static List<string> DescribeAdded(Node parent, int from, string tag)
    {
        var lines = new List<string>();
        var seen = new HashSet<GodotObject>(ReferenceEqualityComparer.Instance);
        for (var i = from; i < parent.GetChildCount(); i++)
        {
            var node = parent.GetChild(i);
            Describe(node, $"{tag}|n{i - from}:{node.GetType().Name}", lines, seen);
        }
        lines.Sort(string.CompareOrdinal);
        return lines;
    }

    private static void Describe(GodotObject obj, string path, List<string> lines, HashSet<GodotObject> seen)
    {
        if (!seen.Add(obj)) { lines.Add($"{path} = <seen {obj.GetClass()}>"); return; }
        foreach (var prop in obj.GetPropertyList())
        {
            var usage = (PropertyUsageFlags)prop["usage"].AsInt64();
            // Inspector headings are list entries with no value behind them.
            if ((usage & (PropertyUsageFlags.Category | PropertyUsageFlags.Group
                          | PropertyUsageFlags.Subgroup)) != 0) continue;
            var name = prop["name"].AsString();
            var v = obj.Get(name);
            if (v.VariantType == Variant.Type.Object)
            {
                var o = v.AsGodotObject();
                if (o is null) { lines.Add($"{path}.{name} = null"); continue; }
                // Only look-carrying Resources are followed. A Script's source text and a
                // node's MultiplayerAPI say nothing about the light and would print an
                // instance id, which is not stable across runs.
                if (o is Resource and not Script) Describe(o, $"{path}.{name}>{o.GetClass()}", lines, seen);
                else lines.Add($"{path}.{name} = <{o.GetClass()}>");
                continue;
            }
            lines.Add($"{path}.{name} = {Format(v)}");
        }
    }

    // Round-trip float formatting: Godot's own stringify rounds, which could hide a changed bit.
    private static string F(double d) => d.ToString("R", CultureInfo.InvariantCulture);

    private static string Format(Variant v)
    {
        switch (v.VariantType)
        {
            case Variant.Type.Nil: return "null";
            case Variant.Type.Bool: return v.AsBool() ? "true" : "false";
            case Variant.Type.Int: return v.AsInt64().ToString(CultureInfo.InvariantCulture);
            case Variant.Type.Float: return F(v.AsDouble());
            case Variant.Type.String:
            case Variant.Type.StringName:
            case Variant.Type.NodePath: return $"\"{v.AsString()}\"";
            case Variant.Type.Vector2: { var a = v.AsVector2(); return $"({F(a.X)}, {F(a.Y)})"; }
            case Variant.Type.Vector3: { var a = v.AsVector3(); return $"({F(a.X)}, {F(a.Y)}, {F(a.Z)})"; }
            case Variant.Type.Quaternion:
            { var a = v.AsQuaternion(); return $"({F(a.X)}, {F(a.Y)}, {F(a.Z)}, {F(a.W)})"; }
            case Variant.Type.Color: { var a = v.AsColor(); return $"({F(a.R)}, {F(a.G)}, {F(a.B)}, {F(a.A)})"; }
            case Variant.Type.Basis: return FormatBasis(v.AsBasis());
            case Variant.Type.Transform3D:
            {
                var t = v.AsTransform3D();
                return $"{FormatBasis(t.Basis)} @ ({F(t.Origin.X)}, {F(t.Origin.Y)}, {F(t.Origin.Z)})";
            }
            default: return v.ToString();
        }
    }

    private static string FormatBasis(Basis b) =>
        $"[({F(b.X.X)}, {F(b.X.Y)}, {F(b.X.Z)}), ({F(b.Y.X)}, {F(b.Y.Y)}, {F(b.Y.Z)}), " +
        $"({F(b.Z.X)}, {F(b.Z.Y)}, {F(b.Z.Z)})]";
}
