using Godot;
using System;
using System.Collections.Generic;

namespace Game1.Godot;

// ---------------------------------------------------------------------------------------------
// PROTOTYPE 3D SCAFFOLD ENGINE (Modular Visual Theory — the Echo / Recurse / Deform layer).
//
// Every generator produces a SCAFFOLD: sampled 3D polyline CURVES (open = beam/arc, closed = ring)
// plus POINTS. Because curves are just sample arrays:
//   • DEFORMERS act on the samples (bow / wave / twist / tilt) — a beam can be curved, and the
//     anchor field is re-DERIVED from the deformed geometry so anchors FOLLOW the bend.
//   • ECHO copies the whole scaffold under a transform sequence (rotate about an axis, offset,
//     stride, scale, time-phase) — this is what lifts a 2D ring into a 3D atom.
//   • The anchor field (POINTS / PATHS / SURFACES) is derived from the scaffold, never authored.
// Nothing here draws; TubeMesh renders curves as glow tubes, the Lab renders points/orbiters.
// ---------------------------------------------------------------------------------------------

/// <summary>A sampled 3D polyline. The unit of every scaffold.</summary>
public sealed class PolyCurve
{
    public string Name = "PATH";
    public List<Vector3> Pts = new();
    public bool Closed;
    public int EchoIndex;   // which echo copy (0 = original)
    public float Phase;     // time offset carried from echo (i * timeStep)
    public int Depth;       // recursion depth that produced it
    public Color Color = Colors.White;

    public int Count => Pts.Count;

    /// <summary>Position at t ∈ [0,1]. Wraps for closed curves, clamps for open.</summary>
    public Vector3 Sample(float t)
    {
        var n = Pts.Count;
        if (n == 0) return Vector3.Zero;
        if (n == 1) return Pts[0];
        if (Closed)
        {
            t -= Mathf.Floor(t);
            var f = t * n;
            var i = (int)Mathf.Floor(f);
            var frac = f - i;
            return Pts[i % n].Lerp(Pts[(i + 1) % n], frac);
        }
        t = Mathf.Clamp(t, 0f, 1f);
        var g = t * (n - 1);
        var k = (int)Mathf.Floor(g);
        if (k >= n - 1) return Pts[n - 1];
        return Pts[k].Lerp(Pts[k + 1], g - k);
    }

    /// <summary>Parameter of sample i (0..1), consistent with <see cref="Sample"/>.</summary>
    public float TOf(int i) => Closed ? (float)i / Mathf.Max(1, Count) : (float)i / Mathf.Max(1, Count - 1);

    public Vector3 Centroid()
    {
        if (Pts.Count == 0) return Vector3.Zero;
        var s = Vector3.Zero;
        foreach (var p in Pts) s += p;
        return s / Pts.Count;
    }

    public float Length()
    {
        var len = 0f;
        for (var i = 1; i < Pts.Count; i++) len += Pts[i - 1].DistanceTo(Pts[i]);
        if (Closed && Pts.Count > 1) len += Pts[^1].DistanceTo(Pts[0]);
        return len;
    }

    /// <summary>Principal axis: chord for open curves, plane normal for closed rings.</summary>
    public Vector3 Axis()
    {
        if (Pts.Count < 3) return Vector3.Right;
        if (!Closed)
        {
            var d = Pts[^1] - Pts[0];
            return d.LengthSquared() > 1e-8f ? d.Normalized() : Vector3.Right;
        }
        var c = Centroid();
        var a = Pts[0] - c;
        var b = Pts[Pts.Count / 3] - c;
        var n = a.Cross(b);
        return n.LengthSquared() > 1e-8f ? n.Normalized() : Vector3.Up;
    }

    public PolyCurve Clone() => new()
    {
        Name = Name, Pts = new List<Vector3>(Pts), Closed = Closed,
        EchoIndex = EchoIndex, Phase = Phase, Depth = Depth, Color = Color,
    };
}

/// <summary>A standalone point in a scaffold (a nucleus, a burst centre).</summary>
public sealed class ScaffoldPoint
{
    public string Name = "POINT";
    public Vector3 P;
    public float Radius = 0.14f;
    public int EchoIndex;
    public float Phase;
    public int Depth;
    public Color Color = Colors.White;

    public ScaffoldPoint Clone() => new()
    { Name = Name, P = P, Radius = Radius, EchoIndex = EchoIndex, Phase = Phase, Depth = Depth, Color = Color };
}

/// <summary>A live decorator that travels ALONG a path over time (the atom's electrons).</summary>
public sealed class Orbiter
{
    public PolyCurve Path = null!;   // references a curve already placed in world space
    public float Phase;
    public float Speed = 0.3f;
    public float Size = 0.08f;
    public int Depth;
    public Color Color = Colors.White;
}

/// <summary>Curves + points (+ live orbiters). Positions are whatever frame the builder put them in.</summary>
public sealed class Scaffold
{
    public readonly List<PolyCurve> Curves = new();
    public readonly List<ScaffoldPoint> Points = new();
    public readonly List<Orbiter> Orbiters = new();

    public void Append(Scaffold o)
    {
        Curves.AddRange(o.Curves);
        Points.AddRange(o.Points);
        Orbiters.AddRange(o.Orbiters);
    }

    /// <summary>Map every curve sample and point through <paramref name="f"/>. (Orbiters alias placed
    /// curves and are never mapped — they are only added after placement.)</summary>
    public void Map(Func<Vector3, Vector3> f)
    {
        foreach (var c in Curves)
            for (var i = 0; i < c.Pts.Count; i++) c.Pts[i] = f(c.Pts[i]);
        foreach (var p in Points) p.P = f(p.P);
    }

    public void Tag(int echoIndex, float phase)
    {
        foreach (var c in Curves) { c.EchoIndex = echoIndex; c.Phase = phase; }
        foreach (var p in Points) { p.EchoIndex = echoIndex; p.Phase = phase; }
    }

    public void SetDepth(int depth)
    {
        foreach (var c in Curves) c.Depth = depth;
        foreach (var p in Points) p.Depth = depth;
    }

    public Scaffold Clone()
    {
        var s = new Scaffold();
        foreach (var c in Curves) s.Curves.Add(c.Clone());
        foreach (var p in Points) s.Points.Add(p.Clone());
        return s;
    }

    public Vector3 Centroid()
    {
        var sum = Vector3.Zero;
        var n = 0;
        foreach (var c in Curves) foreach (var p in c.Pts) { sum += p; n++; }
        foreach (var p in Points) { sum += p.P; n++; }
        return n == 0 ? Vector3.Zero : sum / n;
    }

    /// <summary>
    /// DERIVE the anchor field from the geometry. Every curve → a PATH; open-curve ends → ORIGIN/TIP;
    /// closed curves → a SURFACE disc; the whole scaffold's centroid → CENTER; explicit points pass
    /// through. Because it is derived, deforming or echoing the scaffold automatically moves anchors.
    /// </summary>
    public AnchorField Field()
    {
        var f = new AnchorField();
        foreach (var c in Curves)
        {
            var cc = c;
            f.Paths.Add(new AnchorPath { Name = c.Name, Length = c.Length(), Sample = t => cc.Sample(t) });
            if (c.Pts.Count < 2) continue;
            if (!c.Closed)
            {
                f.Points.Add(new AnchorPoint { Name = "ORIGIN", P = c.Pts[0], Normal = (c.Pts[0] - c.Pts[1]).Normalized() });
                f.Points.Add(new AnchorPoint { Name = "TIP", P = c.Pts[^1], Normal = (c.Pts[^1] - c.Pts[^2]).Normalized() });
            }
            else
            {
                var ctr = c.Centroid();
                var r = 0f;
                foreach (var p in c.Pts) r += p.DistanceTo(ctr);
                r /= c.Pts.Count;
                f.Surfaces.Add(new AnchorSurface { Name = "SURFACE", Center = ctr, Normal = c.Axis(), Radius = r });
            }
        }
        foreach (var p in Points)
            f.Points.Add(new AnchorPoint { Name = p.Name, P = p.P, Normal = Vector3.Up });
        f.Points.Add(new AnchorPoint { Name = "CENTER", P = Centroid(), Normal = Vector3.Up });
        return f;
    }
}

/// <summary>Generators: each returns a scaffold centred on the origin in its natural plane.</summary>
public static class Gen
{
    /// <summary>Closed ring in the XZ (ground) plane. Path name RIM.</summary>
    public static Scaffold Circle(float r, int n = 48)
    {
        var s = new Scaffold();
        var c = new PolyCurve { Name = "RIM", Closed = true };
        for (var i = 0; i < n; i++)
        {
            var a = Mathf.Tau * i / n;
            c.Pts.Add(new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r));
        }
        s.Curves.Add(c);
        return s;
    }

    /// <summary>Open line along +X, centred. Path name SPINE.</summary>
    public static Scaffold Beam(float len, int n = 24)
    {
        var s = new Scaffold();
        var c = new PolyCurve { Name = "SPINE" };
        for (var i = 0; i < n; i++)
        {
            var t = (float)i / (n - 1);
            c.Pts.Add(new Vector3(-len * 0.5f + len * t, 0, 0));
        }
        s.Curves.Add(c);
        return s;
    }

    /// <summary>Open arc in the XZ plane about +X. Path name ARC-EDGE; APEX point at the origin.</summary>
    public static Scaffold Arc(float r, float halfAngleRad, int n = 24)
    {
        var s = new Scaffold();
        var c = new PolyCurve { Name = "ARC-EDGE" };
        for (var i = 0; i < n; i++)
        {
            var a = -halfAngleRad + 2f * halfAngleRad * i / (n - 1);
            c.Pts.Add(new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r));
        }
        s.Curves.Add(c);
        s.Points.Add(new ScaffoldPoint { Name = "APEX", P = Vector3.Zero, Radius = 0.1f });
        return s;
    }

    /// <summary>A single point.</summary>
    public static Scaffold Point(float radius = 0.14f)
    {
        var s = new Scaffold();
        s.Points.Add(new ScaffoldPoint { Name = "POINT", P = Vector3.Zero, Radius = radius });
        return s;
    }
}

/// <summary>Deformers act on curve samples in place. Anchors are re-derived afterwards, so they follow.</summary>
public static class Deform
{
    /// <summary>Bow: p += dir · amount · sin(πt). Endpoints stay fixed (sin 0 = sin π = 0), so a beam bends
    /// into an arc while ORIGIN/TIP stay put; a ring gets one hump.</summary>
    public static void Bow(Scaffold s, float amount, Vector3 dir)
    {
        if (Mathf.IsZeroApprox(amount)) return;
        var d = dir.Normalized();
        foreach (var c in s.Curves)
            for (var i = 0; i < c.Pts.Count; i++)
                c.Pts[i] += d * amount * Mathf.Sin(Mathf.Pi * c.TOf(i));
    }

    /// <summary>Wave: p += dir · amp · sin(2π·freq·t). Integer freq keeps rings continuous.</summary>
    public static void Wave(Scaffold s, float amp, float freq, Vector3 dir)
    {
        if (Mathf.IsZeroApprox(amp)) return;
        var d = dir.Normalized();
        foreach (var c in s.Curves)
        {
            var f = c.Closed ? RingFreq((int)Mathf.Max(1f, Mathf.Round(freq)), c.Count) : freq;
            for (var i = 0; i < c.Pts.Count; i++)
            {
                var t = c.TOf(i);
                // open curves get a sin(πt) envelope so endpoints stay fixed for ANY frequency/phase (§16.2);
                // closed rings use an integer frequency instead, so the seam at t=0 is continuous
                var env = c.Closed ? 1f : Mathf.Sin(Mathf.Pi * t);
                c.Pts[i] += d * amp * env * Mathf.Sin(Mathf.Tau * f * t);
            }
        }
    }

    /// <summary>
    /// RESONANCE GUARD for the rim ripple. A closed ring samples the wave at t = i/n, so sample i is
    /// displaced by sin(2π·f·i/n) — and that is EXACTLY zero at EVERY sample whenever 2f is a multiple
    /// of n. The ripple does not get small, it vanishes: the ring draws as a plain regular polygon and
    /// nothing anywhere reports it. Four shipped elements sat precisely on that resonance — spike
    /// (12 facets, freq 12), radiant (24/12), forked (10/5), shattered (5/5) — and silently lost their
    /// whole silhouette channel, which is the exact class of lie this system exists to kill. Guarding
    /// here at the sink rather than in the table means no future row or JSON edit can rearm it.
    /// The guard folds rather than nudges - see RingFreq. Five shipped rows sit on or past what
    /// their own facet count can resolve: spike (12 facets / freq 12), radiant (24/12), forked
    /// (10/5), shattered (5/5), and starburst (16/16), which this system's own shapes block authored
    /// while the guard was being written. Four of the five were live before that block existed.
    /// </summary>
    private static int RingFreq(int freq, int n)
    {
        if (n < 4) return freq;                   // under four samples a ring resolves no lobe pattern at all

        // A ring of n samples cannot tell f from f+n, nor f from n-f: both land on identical points.
        // So fold the authored frequency into the half it CAN resolve, rather than stepping away from
        // the zero and hoping. The first version of this guard only tested for the zero and nudged by
        // one, which walked spike (12 facets, freq 12) to 11 - and 11 aliases to 1 on a 12-gon, so the
        // element authored as the spikiest in the game drew a single lobe. That traded an invisible
        // failure for a confidently wrong one, which is worse: nobody files a bug about a shape that
        // looks deliberate.
        var f = ((freq % n) + n) % n;
        if (f > n / 2) f = n - f;

        // Nyquist, exclusive. At exactly n/2 every sample lands on a zero crossing of the sine, which
        // is the resonance itself; one below is the finest rim the ring can actually draw.
        var finest = (n - 1) / 2;

        // f == 0 means the author asked for a whole number of lobes per sample - "as many as there
        // are facets", i.e. as serrated as this shape gets. Read it as that rather than as one lobe.
        if (f == 0) f = finest;

        return Mathf.Clamp(f, 1, Mathf.Max(1, finest));
    }

    /// <summary>Twist: rotate each sample about an axis through the curve's centroid.
    ///
    /// OPEN curves keep the original rule — rotate about the chord by totalDeg · t, so straight lines
    /// are unchanged (their samples lie on the axis) and bowed/offset curves spiral.
    ///
    /// CLOSED rings cannot use that rule. A ring's principal axis IS its plane normal, so rotating
    /// sample i about it by totalDeg · t merely advances that sample's angle around the same circle:
    /// the shape does not change at all, and the last sample is carried PAST the first, so the closing
    /// segment runs backwards and the tube renderer draws a doubled, folded lobe at the seam — an
    /// "assembled" tell, and a reachable one (SkillGrammar's critical/precision/finisher family adds
    /// TwistDeg to Circle specs). A rigid in-plane spin of a ring is geometrically meaningless, so a
    /// ring is instead twisted about an axis lying IN its plane, by an angle that is PERIODIC over the
    /// loop (cos, so the angle at t=1 equals the angle at t=0 and sample n-1 stays adjacent to sample
    /// 0 — the ring stays closed). Lift then goes as sin(2πt)·cos(2πt): two lobes up, two lobes down.
    /// That is the saddle the design doc means by "a twist on a ring".</summary>
    public static void Twist(Scaffold s, float totalDeg, Vector3? axisOverride = null)
    {
        if (Mathf.IsZeroApprox(totalDeg)) return;
        var rad = Mathf.DegToRad(totalDeg);
        foreach (var c in s.Curves)
        {
            var ctr = c.Centroid();
            if (c.Closed)
            {
                var nrm = c.Axis();
                if (nrm.LengthSquared() < 1e-8f) continue;
                nrm = nrm.Normalized();
                // the in-plane axis, derived and never random: an override flattened into the ring's
                // plane if one was supplied, otherwise the ring's own first spoke.
                var u = axisOverride ?? (c.Pts.Count > 0 ? c.Pts[0] - ctr : Vector3.Right);
                u -= nrm * u.Dot(nrm);
                if (u.LengthSquared() < 1e-8f) continue;
                u = u.Normalized();
                for (var i = 0; i < c.Pts.Count; i++)
                    c.Pts[i] = ctr + (c.Pts[i] - ctr).Rotated(u, rad * Mathf.Cos(Mathf.Tau * c.TOf(i)));
                continue;
            }

            var axis = axisOverride ?? c.Axis();
            if (axis.LengthSquared() < 1e-8f) continue;
            axis = axis.Normalized();
            for (var i = 0; i < c.Pts.Count; i++)
                c.Pts[i] = ctr + (c.Pts[i] - ctr).Rotated(axis, rad * c.TOf(i));
        }
    }

    /// <summary>Rigid rotation about the origin (a "tilt"). Used to stand a ground ring up before echoing it.</summary>
    public static void Rotate(Scaffold s, Vector3 axis, float deg)
    {
        if (Mathf.IsZeroApprox(deg) || axis.LengthSquared() < 1e-8f) return;
        var ax = axis.Normalized();
        var ang = Mathf.DegToRad(deg);
        s.Map(p => p.Rotated(ax, ang));
    }

    public static void Scale(Scaffold s, float k) => s.Map(p => p * k);
    public static void Translate(Scaffold s, Vector3 d) => s.Map(p => p + d);
}

/// <summary>
/// ECHO: repeat a scaffold under a transform sequence. Copy i is
///   p' = Rotate(axis, i·stepDeg) · (p · scaleStep^i + offset) + i · stride
/// OFFSET (constant, pre-rotation) makes RADIAL patterns (petals around a centre);
/// STRIDE (i·, post-rotation) makes STACKS / HELICES; ROTATION alone lifts a 2D ring into a 3D cage (atom).
/// Every copy carries EchoIndex + Phase = i·timeStep so binds can stagger in time.
/// </summary>
public static class EchoOp
{
    public const int MaxCopies = 12;

    public static Scaffold Echo(Scaffold s, int count, Vector3 axis, float stepDeg,
                                Vector3 offset, Vector3 stride, float scaleStep, float timeStep)
    {
        count = Mathf.Clamp(count, 1, MaxCopies);
        if (count <= 1) return s;
        var ax = axis.LengthSquared() > 1e-8f ? axis.Normalized() : Vector3.Up;
        var result = new Scaffold();
        for (var i = 0; i < count; i++)
        {
            var copy = s.Clone();
            var k = Mathf.Pow(Mathf.Max(0.05f, scaleStep), i);
            var ang = Mathf.DegToRad(stepDeg * i);
            var ii = i;
            copy.Map(p => (p * k + offset).Rotated(ax, ang) + stride * ii);
            copy.Tag(i, i * timeStep);
            result.Append(copy);
        }
        return result;
    }
}
