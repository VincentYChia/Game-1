using Game1.Godot;
using Godot;

namespace Game1.Visual.Tests;

/// <summary>
/// Measurements the assertions share. Every one of them is a property of the RESULT - a distance, an
/// extent, a spacing - never a restatement of the formula that produced it. A test that recomputes
/// the implementation's arithmetic and compares it to itself passes on the day the implementation is
/// wrong, which is the only day it matters.
/// </summary>
internal static class Geometry
{
    /// <summary>Largest distance between neighbouring samples, ignoring the closing segment.</summary>
    internal static float WidestInteriorGap(PolyCurve c)
    {
        var worst = 0f;
        for (var i = 1; i < c.Pts.Count; i++) worst = Mathf.Max(worst, c.Pts[i - 1].DistanceTo(c.Pts[i]));
        return worst;
    }

    /// <summary>
    /// The closing gap of a curve measured against the WIDEST gap the deformer opened anywhere else
    /// along it. Judging the seam by the curve's own worst interior step is the claim that matters -
    /// the closing segment is just another segment - and it is scale-free, so it reads the same for a
    /// triangle and for a 48-gon, and for a ring a violent warp has already stretched.
    /// </summary>
    internal static float SeamRatio(PolyCurve c)
    {
        var widest = WidestInteriorGap(c);
        if (widest <= 0f) return 0f;
        return c.Pts[0].DistanceTo(c.Pts[^1]) / widest;
    }

    /// <summary>Largest distance any sample moved between two states of the same curve.</summary>
    internal static float MaxDisplacement(IReadOnlyList<Vector3> before, IReadOnlyList<Vector3> after)
    {
        var worst = 0f;
        for (var i = 0; i < before.Count; i++) worst = Mathf.Max(worst, before[i].DistanceTo(after[i]));
        return worst;
    }

    /// <summary>
    /// One-sided Hausdorff distance: the furthest any sample of <paramref name="a"/> sits from the
    /// whole of <paramref name="b"/>. Two echo copies that landed on the same plane measure ~0 here
    /// even though their samples are ordered differently, which is exactly the coincidence a
    /// per-sample comparison would miss.
    /// </summary>
    internal static float Apartness(PolyCurve a, PolyCurve b)
    {
        var worst = 0f;
        foreach (var p in a.Pts)
        {
            var near = float.MaxValue;
            foreach (var q in b.Pts) near = Mathf.Min(near, p.DistanceTo(q));
            worst = Mathf.Max(worst, near);
        }
        return worst;
    }

    /// <summary>Furthest any geometry at the given recursion depth sits from the assembly's origin.</summary>
    internal static float ExtentAtDepth(Scaffold s, int depth)
    {
        var worst = 0f;
        foreach (var c in s.Curves)
        {
            if (c.Depth != depth) continue;
            foreach (var p in c.Pts) worst = Mathf.Max(worst, p.Length());
        }
        foreach (var p in s.Points)
            if (p.Depth == depth) worst = Mathf.Max(worst, p.P.Length());
        return worst;
    }

    internal static IEnumerable<int> DepthsPresent(Scaffold s)
        => s.Curves.Select(c => c.Depth).Concat(s.Points.Select(p => p.Depth)).Distinct().OrderBy(d => d);

    /// <summary>
    /// A hash of everything a viewer could see: sample positions, point radii, orbiter phases. Used
    /// for the determinism claim, where "identical" has to mean identical and not "close enough".
    /// </summary>
    internal static string Fingerprint(Scaffold s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in s.Curves)
        {
            sb.Append(c.Name).Append('|').Append(c.Closed).Append('|').Append(c.Depth)
              .Append('|').Append(c.EchoIndex).Append('|').Append(c.Phase.ToString("R")).Append('|');
            foreach (var p in c.Pts)
                sb.Append(p.X.ToString("R")).Append(',').Append(p.Y.ToString("R")).Append(',')
                  .Append(p.Z.ToString("R")).Append(';');
            sb.Append('\n');
        }
        foreach (var p in s.Points)
            sb.Append("PT ").Append(p.Name).Append('|').Append(p.Depth).Append('|')
              .Append(p.Radius.ToString("R")).Append('|')
              .Append(p.P.X.ToString("R")).Append(',').Append(p.P.Y.ToString("R")).Append(',')
              .Append(p.P.Z.ToString("R")).Append('\n');
        foreach (var o in s.Orbiters)
            sb.Append("OR ").Append(o.Phase.ToString("R")).Append('|').Append(o.Speed.ToString("R"))
              .Append('|').Append(o.Size.ToString("R")).Append('\n');
        return sb.ToString();
    }

    /// <summary>The positions of every decorator the assembler placed below the root.</summary>
    internal static List<Vector3> DecoratorPositions(Scaffold s)
        => s.Curves.Where(c => c.Depth > 0).Select(c => c.Centroid())
            .Concat(s.Points.Where(p => p.Depth > 0).Select(p => p.P))
            .ToList();
}
