using Godot;
using System.Collections.Generic;
using System.Text;

namespace Game1.Godot;

// ---------------------------------------------------------------------------------------------
// The "sentence" as a TREE. A VisualSpec is: generator → deforms → echo → binds, where each bind's
// decorator is ITSELF a VisualSpec (recursion). The Assembler evaluates the tree into one world-space
// Scaffold under hard caps, so echo × recursion can never blow the budget.
// ---------------------------------------------------------------------------------------------

public enum GenKind { Circle, Beam, Arc, Point }
public enum BindMode { At, Along, Over }

/// <summary>Accrete a child spec onto the parent's anchor field.</summary>
public sealed class BindSpec
{
    public BindMode Mode = BindMode.Along;
    public string Anchor = "RIM";      // "*" = every anchor of that kind
    public int Count = 6;              // ALONG / OVER sample count
    public VisualSpec Child = new() { Gen = GenKind.Point };
    public float Scale = 0.25f;        // child size relative to parent
    public bool Orbit;                 // ALONG only: child is a live orbiter travelling the path
    public float OrbitSpeed = 0.3f;    // laps per second
}

public sealed class VisualSpec
{
    public GenKind Gen = GenKind.Circle;
    public float Size = 1.5f;

    /// <summary>
    /// Ring resolution. 0 = smooth (48). Small values are the POINT, not a saving: six segments is a
    /// hexagon, seven is a chunk of rock, eight is a faceted crystal. This is what lets the elements'
    /// shipped "shape" word (hex, faceted, chunked, runic) mean something geometric instead of
    /// sitting unread in the JSON.
    /// </summary>
    public int Segments;

    // deform (applied in this order, then tilt)
    public float Bow;
    public float WaveAmp;
    public float WaveFreq = 2f;
    public float TwistDeg;
    public float TiltDeg;             // rigid rotation about X — stands a ground ring up

    // echo
    public int EchoCount = 1;
    public Vector3 EchoAxis = Vector3.Up;
    public float EchoStepDeg = 60f;
    public Vector3 EchoOffset;        // constant pre-rotation offset → radial patterns
    public Vector3 EchoStride;        // per-copy post-rotation offset → stacks / helices
    public float EchoScaleStep = 1f;
    public float EchoTimeStep;        // per-copy phase (stagger)

    public List<BindSpec> Binds = new();

    public string Colour = "arcane";
    public float Intensity = 0.9f;

    /// <summary>Tree "sentence" notation: generator[params] ▸ deforms ▸ echo, then indented binds.</summary>
    public string Describe(int indent = 0)
    {
        var pad = new string(' ', indent * 2);
        var sb = new StringBuilder();
        sb.Append(pad).Append(Gen.ToString().ToLowerInvariant()).Append($"[size={Size:0.0}, {Colour}");
        if (Segments > 2) sb.Append($", {Segments}-gon");
        sb.Append(']');
        if (!Mathf.IsZeroApprox(Bow)) sb.Append($" ▸ bow({Bow:0.0})");
        if (!Mathf.IsZeroApprox(WaveAmp)) sb.Append($" ▸ wave({WaveAmp:0.0}×{WaveFreq:0})");
        if (!Mathf.IsZeroApprox(TwistDeg)) sb.Append($" ▸ twist({TwistDeg:0}°)");
        if (!Mathf.IsZeroApprox(TiltDeg)) sb.Append($" ▸ tilt({TiltDeg:0}°)");
        if (EchoCount > 1)
        {
            sb.Append($" ▸ echo(×{EchoCount}, {AxisName(EchoAxis)} {EchoStepDeg:0}°");
            if (EchoOffset.LengthSquared() > 1e-6f) sb.Append($", offset {EchoOffset.Length():0.00}");
            if (EchoStride.LengthSquared() > 1e-6f) sb.Append($", stride {EchoStride.Length():0.00}");
            if (!Mathf.IsEqualApprox(EchoScaleStep, 1f)) sb.Append($", scale {EchoScaleStep:0.00}");
            if (!Mathf.IsZeroApprox(EchoTimeStep)) sb.Append($", Δt {EchoTimeStep:0.00}");
            sb.Append(')');
        }
        foreach (var b in Binds)
        {
            sb.Append('\n').Append(pad).Append("  · ");
            sb.Append(b.Mode switch { BindMode.At => "AT ", BindMode.Over => "OVER ", _ => "ALONG " });
            sb.Append(b.Anchor);
            if (b.Mode != BindMode.At) sb.Append($" ×{b.Count}");
            if (b.Orbit) sb.Append($" orbit@{b.OrbitSpeed:0.00}");
            sb.Append($" scale {b.Scale:0.00} →\n").Append(b.Child.Describe(indent + 2));
        }
        return sb.ToString();
    }

    private static string AxisName(Vector3 a)
    {
        var n = a.Normalized();
        if (Mathf.Abs(n.X) > 0.9f) return "X";
        if (Mathf.Abs(n.Z) > 0.9f) return "Z";
        return "Y";
    }
}

/// <summary>Evaluates a VisualSpec tree into one world-space Scaffold, under hard caps.</summary>
public static class Assembler
{
    // Hard caps: echo × recursion is geometric; these bound it regardless of the spec.
    public const int MaxDepth = 3;
    public const int MaxCurves = 140;
    public const int MaxPoints = 300;
    public const int MaxOrbiters = 120;

    public sealed class Stats
    {
        public int Curves, Points, Orbiters, Truncated;
    }

    public static Scaffold Build(VisualSpec spec, out Stats stats)
    {
        var acc = new Scaffold();
        stats = new Stats();
        BuildInto(spec, Vector3.Zero, 1f, 0, acc, stats);
        stats.Curves = acc.Curves.Count;
        stats.Points = acc.Points.Count;
        stats.Orbiters = acc.Orbiters.Count;
        return acc;
    }

    private static void BuildInto(VisualSpec spec, Vector3 at, float scale, int depth, Scaffold acc, Stats stats)
    {
        if (depth > MaxDepth) { stats.Truncated++; return; }

        // 1. generate (local frame)
        var s = spec.Gen switch
        {
            GenKind.Circle => Gen.Circle(spec.Size, spec.Segments > 2 ? spec.Segments : 48),
            GenKind.Beam => Gen.Beam(spec.Size * 2f),
            GenKind.Arc => Gen.Arc(spec.Size, 0.6f),
            _ => Gen.Point(0.5f * Mathf.Max(0.2f, spec.Size)),
        };

        // 2. deform — anchors are re-derived later, so they follow the bend
        Deform.Bow(s, spec.Bow, Vector3.Up);
        Deform.Wave(s, spec.WaveAmp, spec.WaveFreq, Vector3.Up);
        Deform.Twist(s, spec.TwistDeg);
        Deform.Rotate(s, Vector3.Right, spec.TiltDeg);

        // 3. echo — lifts 2D into 3D structure
        if (spec.EchoCount > 1)
            s = EchoOp.Echo(s, spec.EchoCount, spec.EchoAxis, spec.EchoStepDeg,
                            spec.EchoOffset, spec.EchoStride, spec.EchoScaleStep, spec.EchoTimeStep);

        // 4. place into the parent's frame; carry this node's colour on its geometry
        s.Map(p => p * scale + at);
        s.SetDepth(depth);
        var col = SkillVfx.ColorFor(new[] { spec.Colour });
        foreach (var c in s.Curves) c.Color = col;
        foreach (var p in s.Points) { p.Color = col; p.Radius *= scale; }

        // caps: degrade by dropping this whole sub-assembly (deepest first, since recursion goes depth-first)
        if (acc.Curves.Count + s.Curves.Count > MaxCurves || acc.Points.Count + s.Points.Count > MaxPoints)
        { stats.Truncated++; return; }
        acc.Append(s);

        // 5. binds (recursion)
        if (spec.Binds.Count == 0) return;
        var field = s.Field();
        foreach (var b in spec.Binds)
        {
            foreach (var (pos, path, phase) in Targets(field, s, b))
            {
                if (b.Orbit && path != null)
                {
                    if (acc.Orbiters.Count >= MaxOrbiters) { stats.Truncated++; continue; }
                    acc.Orbiters.Add(new Orbiter
                    {
                        Path = path, Phase = phase, Speed = b.OrbitSpeed,
                        Size = 0.09f * Mathf.Max(0.3f, b.Scale * 4f) * scale, Depth = depth + 1,
                        Color = SkillVfx.ColorFor(new[] { b.Child.Colour }),
                    });
                    continue;
                }
                BuildInto(b.Child, pos, scale * b.Scale, depth + 1, acc, stats);
            }
        }
    }

    /// <summary>Resolve a bind to concrete targets: (position, path-if-ALONG, phase).</summary>
    private static List<(Vector3 pos, PolyCurve? path, float phase)> Targets(AnchorField f, Scaffold s, BindSpec b)
    {
        var list = new List<(Vector3, PolyCurve?, float)>();
        var any = b.Anchor == "*";
        switch (b.Mode)
        {
            case BindMode.At:
                foreach (var p in f.Points)
                    if (any || p.Name == b.Anchor) list.Add((p.P, null, 0f));
                break;

            case BindMode.Along:
                foreach (var c in s.Curves)
                {
                    if (!(any || c.Name == b.Anchor)) continue;
                    var k = Mathf.Max(1, b.Count);
                    for (var j = 0; j < k; j++)
                    {
                        var t = c.Closed ? (float)j / k : (k == 1 ? 0.5f : (float)j / (k - 1));
                        list.Add((c.Sample(t), c, t + c.Phase));
                    }
                }
                break;

            case BindMode.Over:
                foreach (var sf in f.Surfaces)
                {
                    if (!(any || sf.Name == b.Anchor || b.Anchor == "SURFACE")) continue;
                    var nrm = sf.Normal.LengthSquared() > 1e-8f ? sf.Normal.Normalized() : Vector3.Up;
                    var tan = Mathf.Abs(nrm.Dot(Vector3.Up)) < 0.9f ? nrm.Cross(Vector3.Up) : nrm.Cross(Vector3.Right);
                    tan = tan.Normalized();
                    var bit = nrm.Cross(tan).Normalized();
                    var k = Mathf.Max(1, b.Count);
                    for (var j = 0; j < k; j++)
                    {
                        // golden-angle spiral: quasi-uniform, never a mechanical grid (invisibility rule M3)
                        var rr = sf.Radius * Mathf.Sqrt((j + 0.5f) / k);
                        var a = j * 2.39996f;
                        list.Add((sf.Center + (tan * Mathf.Cos(a) + bit * Mathf.Sin(a)) * rr, null, 0f));
                    }
                }
                break;
        }
        return list;
    }
}

/// <summary>Ready-made assemblies that show what the operators unlock.</summary>
public static class Presets
{
    /// <summary>The atom: a ground ring stood up (tilt 90°) and echoed about Y by 60° → 3 orbital rings
    /// forming a 3D cage; electrons orbit each ring with per-ring phase; a nucleus at CENTER.</summary>
    public static VisualSpec Atom() => new()
    {
        Gen = GenKind.Circle, Size = 1.6f, TiltDeg = 90f,
        EchoCount = 3, EchoAxis = Vector3.Up, EchoStepDeg = 60f, EchoTimeStep = 0.33f,
        Colour = "arcane", Intensity = 0.9f,
        Binds =
        {
            new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = 2, Orbit = true, OrbitSpeed = 0.35f, Scale = 0.22f },
            new BindSpec { Mode = BindMode.At, Anchor = "CENTER", Scale = 0.45f,
                           Child = new VisualSpec { Gen = GenKind.Point, Size = 1f, Colour = "holy" } },
        },
    };

    /// <summary>Radial echo with a constant pre-rotation offset → petals.</summary>
    public static VisualSpec Flower() => new()
    {
        Gen = GenKind.Circle, Size = 0.55f,
        EchoCount = 8, EchoAxis = Vector3.Up, EchoStepDeg = 45f, EchoOffset = new Vector3(0.85f, 0, 0),
        Colour = "poison",
        Binds = { new BindSpec { Mode = BindMode.At, Anchor = "CENTER", Scale = 0.5f,
                                 Child = new VisualSpec { Gen = GenKind.Point, Colour = "holy" } } },
    };

    /// <summary>Stride echo → a rising helix of shrinking rings.</summary>
    public static VisualSpec Helix() => new()
    {
        Gen = GenKind.Circle, Size = 0.75f,
        EchoCount = 12, EchoAxis = Vector3.Up, EchoStepDeg = 30f, EchoStride = new Vector3(0, 0.22f, 0),
        EchoScaleStep = 0.96f, EchoTimeStep = 0.08f, Colour = "ice",
    };

    /// <summary>Deformation: a bowed beam whose sparks follow the bend, and a burst at the TIP.</summary>
    public static VisualSpec CurvedBeam() => new()
    {
        Gen = GenKind.Beam, Size = 1.6f, Bow = 0.9f, Colour = "fire",
        Binds =
        {
            new BindSpec { Mode = BindMode.Along, Anchor = "SPINE", Count = 7, Scale = 0.18f },
            new BindSpec { Mode = BindMode.At, Anchor = "TIP", Scale = 0.4f },
        },
    };

    /// <summary>Recursion: rings on the rim of a ring, each carrying its own sparks (depth 2).</summary>
    public static VisualSpec FractalRing() => new()
    {
        Gen = GenKind.Circle, Size = 1.5f, Colour = "lightning",
        Binds =
        {
            new BindSpec
            {
                Mode = BindMode.Along, Anchor = "RIM", Count = 6, Scale = 0.22f,
                Child = new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1.5f, Colour = "lightning",
                    Binds = { new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = 4, Scale = 0.3f } },
                },
            },
        },
    };
}
