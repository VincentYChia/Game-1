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

    /// <summary>
    /// Deterministic spacing seed for ALONG.
    ///
    /// Decorators sat at exactly 360/n around every rim - the single most recognisable "this was
    /// generated" tell - while the quasi-uniform sampler that already existed was reachable only
    /// through OVER, which nothing uses. This seed perturbs each sample's parameter by a hash of
    /// (seed, bind index, sample index). Never an RNG: the same skill must look identical on every
    /// cast and across reloads. Never the ECHO index either, because echo copies are meant to stay in
    /// exact lockstep - symmetry is an operator, spacing is a sampler, and jittering the copies apart
    /// would destroy the very structure the echo was placed to build. 0 is a perfectly usable seed
    /// (it still breaks the grid); a caller feeds its own per-skill hash in so that two skills with
    /// the same gesture do not space their motes identically.
    /// </summary>
    public int Seed;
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

    /// <summary>
    /// Derive the echo step from the COUNT instead of reading <see cref="EchoStepDeg"/>, spreading
    /// the copies evenly across <see cref="EchoSpanDeg"/>.
    ///
    /// A fixed step plus an independent count is a coincidence waiting to happen. A ring and a beam
    /// are both plane-symmetric, so a copy rotated by 180 degrees lands exactly on the original:
    /// a gesture written as "3 copies at 60 degrees" that later picks up an echo bonus draws 4 or 5
    /// rings which resolve into 3 planes with one or two of them DOUBLED. The material is additive,
    /// so a doubled ring is visibly brighter than its neighbours and the cage reads as broken
    /// symmetry rather than as symmetry. Deriving the step from the count cannot produce that: n
    /// copies at span/n never repeat inside the span, whatever the count turns out to be.
    ///
    /// Off by default, so every spec already authored keeps exactly the step it was written with.
    /// </summary>
    public bool EchoEven;

    /// <summary>
    /// The span EVEN copies fill, exclusive of its far end. 180 is the default because it is the
    /// rotational PERIOD of a plane-symmetric body (ring, beam) - filling 360 with an even count
    /// would put half the copies back on top of the other half. A body made asymmetric by
    /// <see cref="EchoOffset"/> - petals around a centre - has a period of 360 and wants that here.
    /// </summary>
    public float EchoSpanDeg = 180f;

    public Vector3 EchoOffset;        // constant pre-rotation offset → radial patterns
    public Vector3 EchoStride;        // per-copy post-rotation offset → stacks / helices
    public float EchoScaleStep = 1f;
    public float EchoTimeStep;        // per-copy phase (stagger)

    public List<BindSpec> Binds = new();

    public string Colour = "arcane";
    public float Intensity = 0.9f;

    /// <summary>
    /// The step the echo operator will actually use, given the count AFTER the operator's own clamp.
    /// One function so the sentence and the geometry can never disagree about what was drawn - the
    /// clamp matters here, since deriving the step from an unclamped 20 and then drawing 12 copies
    /// would leave the assembly a third of a turn short of the symmetry it claims.
    /// </summary>
    public float EchoStepFor(int clampedCount)
        => EchoEven ? EchoSpanDeg / Mathf.Max(1, clampedCount) : EchoStepDeg;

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
            var copies = Mathf.Min(EchoCount, EchoOp.MaxCopies);
            sb.Append($" ▸ echo(×{EchoCount}, {AxisName(EchoAxis)} {EchoStepFor(copies):0}°");
            if (EchoEven) sb.Append($" even/{EchoSpanDeg:0}°");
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

    /// <summary>Spacing jitter as a fraction of the gap between ALONG samples. Big enough to kill the
    /// 360/n grid, small enough that four motes on a rim still read as a ring rather than as litter.</summary>
    private const float AlongJitter = 0.22f;

    public sealed class Stats
    {
        public int Curves, Points, Orbiters, Truncated;

        /// <summary>
        /// Binds whose anchor matched nothing. A decorator that binds to an anchor no generator
        /// publishes simply did not exist - no error, no missing-shape, nothing to notice - which is
        /// the exact failure mode this system keeps shipping. Counted here and warned about at the
        /// point of failure so it is loud in both a test and a play session.
        /// </summary>
        public int Unbound;

        /// <summary>
        /// Per-curve stroke multiplier, keyed by the curve instance, applied by the tube renderer on
        /// top of its base radius. It is the ACCUMULATED scale of the sub-assembly that produced the
        /// curve, damped: a constant tube radius drew a depth-2 child ring of world radius 0.07 with
        /// a stroke almost as thick as the ring itself - a blob, not a ring - while a tile-wide root
        /// ring came out hairline.
        ///
        /// This belongs on PolyCurve as a field; it lives here because Scaffold.cs is owned by
        /// another change this wave. A dictionary keyed by reference is exact (PolyCurve uses
        /// reference equality) and a curve the map does not know about simply renders at the base
        /// radius, so a caller that ignores it is unaffected.
        /// </summary>
        public readonly Dictionary<PolyCurve, float> Stroke = new();
    }

    /// <param name="rootScale">
    /// The world size of the effect, seeding the recursion chain. It exists because decorators did
    /// NOT scale with the effect: the recursion started at 1.0 and only the ROOT's Size had been
    /// pre-multiplied by the radius, so a child bound at Scale = 0.15 was 0.15 world units whether
    /// the parent ring spanned one tile or eight. Every large skill degraded to a bare hoop wearing
    /// motes too small to see - the ornament channel died exactly where the spectacle should peak.
    /// Passing the radius here instead keeps the spec in UNIT space and applies the size once, so
    /// the whole tree - geometry, point radii, orbiter sizes, stroke widths - scales together.
    /// A caller that pre-sized its spec must leave this at 1 or the size applies twice.
    /// </param>
    public static Scaffold Build(VisualSpec spec, out Stats stats, float rootScale = 1f)
    {
        var acc = new Scaffold();
        stats = new Stats();
        BuildInto(spec, Vector3.Zero, Mathf.Max(0.001f, rootScale), 0, acc, stats);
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

        // 3. echo — lifts 2D into 3D structure. EVEN specs derive their step from the copy count the
        // operator will actually honour, so no two copies can land on the same plane.
        if (spec.EchoCount > 1)
            s = EchoOp.Echo(s, spec.EchoCount, spec.EchoAxis,
                            spec.EchoStepFor(Mathf.Min(spec.EchoCount, EchoOp.MaxCopies)),
                            spec.EchoOffset, spec.EchoStride, spec.EchoScaleStep, spec.EchoTimeStep);

        // 4. place into the parent's frame at the accumulated scale
        s.Map(p => p * scale + at);
        s.SetDepth(depth);

        // caps: degrade by dropping this whole sub-assembly (deepest first, since recursion goes depth-first)
        if (acc.Curves.Count + s.Curves.Count > MaxCurves || acc.Points.Count + s.Points.Count > MaxPoints)
        { stats.Truncated++; return; }

        // Colour and stroke are stamped only on geometry that survived the caps, so the stroke map
        // never retains curves that were thrown away.
        var col = SkillVfx.ColorFor(new[] { spec.Colour });

        // Stroke follows the feature it draws, but sub-linearly: a straight proportion would take a
        // depth-3 mote's tube below a pixel and thicken a tile-wide root ring into a slab. The 3/4
        // power keeps both ends reading as a drawn line, and the clamp bounds the extremes for a
        // spec whose scales are wilder than anything shipped.
        var stroke = Mathf.Clamp(Mathf.Pow(Mathf.Max(0.01f, scale), 0.75f), 0.25f, 4f);
        foreach (var c in s.Curves) { c.Color = col; stats.Stroke[c] = stroke; }
        foreach (var p in s.Points) { p.Color = col; p.Radius *= scale; }
        acc.Append(s);

        // 5. binds (recursion)
        if (spec.Binds.Count == 0) return;
        var field = s.Field();
        for (var bi = 0; bi < spec.Binds.Count; bi++)
        {
            var b = spec.Binds[bi];
            var targets = Targets(field, s, b, bi);

            // A bind that matches nothing used to be perfectly silent: the decorator simply was not
            // there, and the caller discarded the stats. Say which anchor, and which generator failed
            // to publish it, because that pair is the whole diagnosis.
            if (targets.Count == 0)
            {
                stats.Unbound++;
                GD.PushWarning($"[assembler] bind {bi} ({b.Mode} on anchor '{b.Anchor}') matched nothing: " +
                               $"generator {spec.Gen} at depth {depth} publishes no such anchor - decorator dropped");
                continue;
            }

            foreach (var (pos, path, phase) in targets)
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
    private static List<(Vector3 pos, PolyCurve? path, float phase)> Targets(AnchorField f, Scaffold s, BindSpec b, int bindIndex)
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

                        // Break the 360/n grid. The hash deliberately omits the curve: every echo copy
                        // of this anchor is a separate curve with the same name, and hashing on the
                        // curve would jitter the copies apart and dissolve the symmetry the echo was
                        // there to build. Open curves clamp, so a jittered end walks inward rather than
                        // off the tip.
                        t += (Hash01(b.Seed, bindIndex, j) - 0.5f) * (AlongJitter / k);
                        if (!c.Closed) t = Mathf.Clamp(t, 0f, 1f);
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

    /// <summary>
    /// FNV-1a over three ints, avalanched, mapped to [0,1). A pure function of its inputs and nothing
    /// else - no RNG, no clock, no static state - so an assembly is byte-identical on every cast, in
    /// a headless test and after a reload. That is the whole reason this is a hash rather than a
    /// Random: a skill that spaced its motes differently each time would read as noise, not as craft.
    /// </summary>
    private static float Hash01(int a, int b, int c)
    {
        unchecked
        {
            var h = 2166136261u;
            h = (h ^ (uint)a) * 16777619u;
            h = (h ^ (uint)b) * 16777619u;
            h = (h ^ (uint)c) * 16777619u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return (h & 0xFFFFFFu) / (float)0x1000000;
        }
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
        // Even over the ring's own 180-degree period: 3 copies still land at 0/60/120 exactly as
        // before, but the cage stays coincidence-free if the count is ever raised.
        EchoCount = 3, EchoAxis = Vector3.Up, EchoEven = true, EchoTimeStep = 0.33f,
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
        // The offset makes the body asymmetric, so its period is the full turn: 8 petals at 45.
        EchoCount = 8, EchoAxis = Vector3.Up, EchoEven = true, EchoSpanDeg = 360f,
        EchoOffset = new Vector3(0.85f, 0, 0),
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
