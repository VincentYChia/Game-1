using Godot;
using System;
using System.Collections.Generic;

namespace Game1.Godot;

// ---------------------------------------------------------------------------------------------
// PROTOTYPE (Modular Visual Theory backlog [1], sandboxed under scripts/tools/ until promoted).
//
// An AnchorField is the invisible geometry a Generator publishes while it draws its body, so that
// Decorators can bind AT a point / ALONG a path / OVER a surface without hardcoding coordinates.
// The player never sees the field — only the VFX Lab surfaces it, as gizmos, on purpose.
//
// These types + VisualAssembly re-expose the geometry the real SkillVfx generators already compute
// and throw away (Beam's from.Lerp(to,t), the ring of a Circle, the arc of a Wedge). Nothing here
// draws anything; it only describes where things are.
// ---------------------------------------------------------------------------------------------

/// <summary>An event at a place: a burst at a TIP, a scorch at CONTACT, a bud at a TENDRIL-TIP.</summary>
public struct AnchorPoint
{
    public string Name;
    public Vector3 P;
    public Vector3 Normal;
}

/// <summary>A phenomenon travelling a route: sparks down a firework line, frost along a beam.</summary>
public sealed class AnchorPath
{
    public string Name = null!;
    /// <summary>t ∈ [0,1] → world position along the route.</summary>
    public Func<float, Vector3> Sample = null!;
    public float Length;
}

/// <summary>A condition covering a body: rot over a fruit, a flame-wrap over an elemental.</summary>
public struct AnchorSurface
{
    public string Name;
    public Vector3 Center;
    public Vector3 Normal;
    public float Radius;
}

/// <summary>What a Generator publishes. A returned value object — never a Node, never drawn.</summary>
public sealed class AnchorField
{
    public readonly List<AnchorPoint> Points = new();
    public readonly List<AnchorPath> Paths = new();
    public readonly List<AnchorSurface> Surfaces = new();
}

/// <summary>
/// Computes the AnchorField each real <see cref="SkillVfx"/> generator would publish. This is the
/// "publish the geometry you already built" half of the grammar, prototyped outside the game.
/// </summary>
public static class VisualAssembly
{
    public static AnchorField ForCircle(Vector3 pos, float radius)
    {
        var f = new AnchorField();
        var c = pos + new Vector3(0, 0.12f, 0);
        f.Points.Add(new AnchorPoint { Name = "CENTER", P = c, Normal = Vector3.Up });
        f.Paths.Add(new AnchorPath
        {
            Name = "RIM",
            Length = Mathf.Tau * radius,
            Sample = t =>
            {
                var a = Mathf.Tau * t;
                return c + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * radius;
            },
        });
        f.Surfaces.Add(new AnchorSurface { Name = "SURFACE", Center = c, Normal = Vector3.Up, Radius = radius });
        return f;
    }

    public static AnchorField ForBeam(Vector3 from, Vector3 to)
    {
        var f = new AnchorField();
        var dir = (to - from).Normalized();
        f.Points.Add(new AnchorPoint { Name = "ORIGIN", P = from, Normal = -dir });
        f.Points.Add(new AnchorPoint { Name = "TIP", P = to, Normal = dir });
        f.Paths.Add(new AnchorPath { Name = "SPINE", Length = from.DistanceTo(to), Sample = t => from.Lerp(to, t) });
        return f;
    }

    public static AnchorField ForWedge(Vector3 origin, float yawDeg, float halfAngleRad, float range)
    {
        var f = new AnchorField();
        var baseYaw = Mathf.DegToRad(yawDeg);
        var apex = origin + new Vector3(0, 0.9f, 0);
        f.Points.Add(new AnchorPoint { Name = "APEX", P = apex, Normal = Vector3.Up });
        f.Paths.Add(new AnchorPath
        {
            Name = "ARC-EDGE",
            Length = 2f * halfAngleRad * range,
            Sample = t =>
            {
                var a = baseYaw - halfAngleRad + 2f * halfAngleRad * t;
                return apex + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * range;
            },
        });
        return f;
    }

    public static AnchorField ForBurst(Vector3 pos)
    {
        var f = new AnchorField();
        f.Points.Add(new AnchorPoint { Name = "CENTER", P = pos + new Vector3(0, 0.9f, 0), Normal = Vector3.Up });
        return f;
    }
}
