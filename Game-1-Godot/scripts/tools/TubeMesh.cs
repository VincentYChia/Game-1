using Godot;
using System.Collections.Generic;

namespace Game1.Godot;

/// <summary>
/// Procedural glow-tube renderer for scaffold curves. Sweeps a small ring of vertices along each
/// polyline with a parallel-transport frame (so tubes don't flip/pinch on bends), and merges every
/// curve handed to it into ONE ArrayMesh — one draw call per group. This is what makes a bowed
/// beam or an echoed ring render as real 3D geometry you can orbit around.
/// </summary>
public static class TubeMesh
{
    /// <param name="radius">The BASE stroke, in world units. Per-curve thickness multiplies it.</param>
    /// <param name="stroke">
    /// Optional per-curve thickness multipliers, keyed by curve instance (the Assembler's
    /// <c>Stats.Stroke</c>). Without it every curve is swept at the same radius, which is a
    /// compile-time constant pretending to be a style decision: a depth-2 child ring 0.07 units
    /// across came out with a stroke nearly as thick as the ring itself - a blob - while a tile-wide
    /// root ring came out hairline. A curve missing from the map renders at the base radius, so the
    /// two-argument call is unchanged.
    /// </param>
    public static ArrayMesh Build(IEnumerable<PolyCurve> curves, float radius, int ringVerts = 6,
                                  IReadOnlyDictionary<PolyCurve, float>? stroke = null)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var c in curves)
        {
            var k = 1f;
            if (stroke is not null && stroke.TryGetValue(c, out var m)) k = m;
            // A tube thinner than this is sub-pixel at any sane camera distance and only costs
            // triangles to draw nothing, so it is floored rather than allowed to vanish.
            AppendTube(st, c, Mathf.Max(0.002f, radius * k), ringVerts);
        }
        return st.Commit();
    }

    private static void AppendTube(SurfaceTool st, PolyCurve c, float r, int k)
    {
        var pts = c.Pts;
        var n = pts.Count;
        if (n < 2) return;
        var segs = c.Closed ? n : n - 1;
        st.SetColor(c.Color);   // per-curve colour rides on the vertices → one multi-colour mesh

        var rings = new Vector3[n][];
        var norms = new Vector3[n][];
        var prevN = Vector3.Zero;

        for (var i = 0; i < n; i++)
        {
            Vector3 t;
            if (c.Closed) t = pts[(i + 1) % n] - pts[(i - 1 + n) % n];
            else if (i == 0) t = pts[1] - pts[0];
            else if (i == n - 1) t = pts[n - 1] - pts[n - 2];
            else t = pts[i + 1] - pts[i - 1];
            if (t.LengthSquared() < 1e-10f) t = Vector3.Right;
            t = t.Normalized();

            Vector3 nrm;
            if (prevN.LengthSquared() < 1e-8f)
            {
                var up = Mathf.Abs(t.Dot(Vector3.Up)) < 0.9f ? Vector3.Up : Vector3.Right;
                nrm = t.Cross(up).Normalized();
            }
            else
            {
                // parallel transport: keep the previous normal, drop its component along the new tangent
                nrm = prevN - t * prevN.Dot(t);
                if (nrm.LengthSquared() < 1e-8f) nrm = t.Cross(Vector3.Up).Normalized();
                nrm = nrm.Normalized();
            }
            prevN = nrm;
            var bin = t.Cross(nrm).Normalized();

            rings[i] = new Vector3[k];
            norms[i] = new Vector3[k];
            for (var j = 0; j < k; j++)
            {
                var a = Mathf.Tau * j / k;
                var dir = nrm * Mathf.Cos(a) + bin * Mathf.Sin(a);
                rings[i][j] = pts[i] + dir * r;
                norms[i][j] = dir;
            }
        }

        for (var s = 0; s < segs; s++)
        {
            var i0 = s;
            var i1 = (s + 1) % n;
            for (var j = 0; j < k; j++)
            {
                var j1 = (j + 1) % k;
                st.SetNormal(norms[i0][j]);  st.AddVertex(rings[i0][j]);
                st.SetNormal(norms[i1][j]);  st.AddVertex(rings[i1][j]);
                st.SetNormal(norms[i1][j1]); st.AddVertex(rings[i1][j1]);

                st.SetNormal(norms[i0][j]);  st.AddVertex(rings[i0][j]);
                st.SetNormal(norms[i1][j1]); st.AddVertex(rings[i1][j1]);
                st.SetNormal(norms[i0][j1]); st.AddVertex(rings[i0][j1]);
            }
        }
    }
}
