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
    public static ArrayMesh Build(IEnumerable<PolyCurve> curves, float radius, int ringVerts = 6)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var c in curves) AppendTube(st, c, radius, ringVerts);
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
