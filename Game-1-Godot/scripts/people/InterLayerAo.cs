using System.Globalization;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 5.12.8 and 5.13; D130): Godot math types only, no GD.* call, no
// Node, no clock, no RNG. Linked into both visual test projects by the scripts/people/*.cs wildcard. AR0 froze the
// entry points; AR2b filled them (spec 14.1.4).
//
// WHY IT EXISTS. Per-recipe AO never sees another piece (spec 5.5: a piece is its own recipe), so a surcoat hem casts no
// contact shade on the mail under it, and at 1-2 cm neither SSAO (radius one tile) nor the shadow map can supply it:
// without it, layers read as FLOATING, which is the one thing the owner ruled out ("visuals reflect hitboxes so it is
// necessary to not have floating gaps"). For each vertex of an inner piece Q and each present, unhidden outer piece P
// whose bounds contain it, layering.interAo's taps along the normal (by default four, from 0.004 to 0.030 plan units;
// a number in config, D53, RA's answer to AR0 Q11) into P's field, open air read as zero (AD-97); symmetrically an outer
// piece's hem vertices tap the inner pieces' fields (the dark underside of a skirt edge). The result is combined with
// the piece's own AO by min (order-free), and cached per (Q recipe hash, P recipe hash, LOD, InterAoVersion), one byte
// per Q vertex, in the piece cache's file family, exactly as masks are keyed; computed for LOD-H, LOD0 and LOD1 (LOD2
// skips it).
//
// THE TERM (AR2b). It is the mesher's own AO term (BodyMesher's bake, spec 3.7) at inter-layer scale, so the two bytes
// combined by min mean the same thing: a tap at height h along the normal reads the nearest occluder surface u there,
// and contributes (h - u) when the occluder is nearer than the tap's own height, nothing when it is not (an open tap
// reads u >= h). Here each tap's contribution is NORMALISED by its height, (h - u) / h clamped to [0, 1], and the taps
// are averaged, so the byte is the share of the hemisphere's normal line the occluder fills: 1 (byte 255) in open air,
// 0 deep inside an occluder, and about a quarter darker a hundredth of a plan unit from a plate's cut wall. Why
// normalised and not the mesher's gain: the mesher's gain (2.5) is calibrated for taps of 0.06-0.32 plan units on whole
// creatures; at 0.004-0.030 an un-normalised sum would be under 0.1 and the crease would vanish, while the per-tap
// share is scale-free, so the one rule reads the same at a gambeson's channel and a cuirass's edge. Its RULE is
// InterAoVersion; its numbers are layering.interAo (data, D53).

/// <summary>D130's inter-layer contact AO (spec 5.12.8; AR2b).</summary>
public static class InterLayerAo
{
    /// <summary>The version in every pair's cache key (spec 5.13.2): bumped whenever the bake's RULE changes, so no stale
    /// pair is ever read. Its NUMBERS are <c>layering.interAo</c>'s (config), and a config edit moves the people cache key
    /// (peopleConfigHash, F2f), so a number change needs no bump.</summary>
    public const int InterAoVersion = 1;

    /// <summary>The byte of a vertex nothing occludes: the piece AO's "open" value, so <see cref="ApplyMin"/> with it is
    /// the identity and open air can never darken a vertex (AD-97).</summary>
    public const byte Open = 255;

    /// <summary>
    /// One outer piece's field as the bake taps it: its bounds (a vertex of Q outside them is not tapped against it) and
    /// its signed distance in the look's plan frame, negative inside. Sampled from the outer piece's own recipe; open air
    /// (a tap that reaches no part) reads as zero occlusion (AD-97).
    /// </summary>
    public interface IOccluder
    {
        /// <summary>The piece's bounds in the look's plan frame.</summary>
        Aabb Bounds { get; }

        /// <summary>The signed distance from <paramref name="p"/> to the piece's surface, negative inside.</summary>
        float Distance(Vector3 p);
    }

    /// <summary>
    /// A people mesh's MASS field as an occluder in the look's PLAN frame (AR2b): positions in plan units are scaled by
    /// the recipe's Unit into the tiles <see cref="BodyMesher.MassField(BodyRecipe, BodyConfig, bool)"/> reads and the
    /// distance is scaled back, so the taps' heights (layering.interAo, plan units) mean the same on every build. The
    /// bounds are the mesh's own vertex bounds at the tapped level, in plan units. A field that reads the mesher's
    /// sentinel (no part reaches the point) is open air.
    /// </summary>
    public sealed class FieldOccluder : IOccluder
    {
        private readonly Func<Vector3, float> _field;
        private readonly float _unit;
        private readonly float _sentinel;

        public FieldOccluder(Func<Vector3, float> fieldTiles, float unit, Aabb boundsPlan, float sentinelTiles)
        {
            _field = fieldTiles ?? throw new ArgumentNullException(nameof(fieldTiles));
            if (!(unit > 0f)) throw new ArgumentOutOfRangeException(nameof(unit), unit, "a recipe's unit is positive");
            _unit = unit;
            Bounds = boundsPlan;
            _sentinel = sentinelTiles;
        }

        public Aabb Bounds { get; }

        public float Distance(Vector3 p)
        {
            var d = _field(p * _unit);
            return d >= _sentinel * 0.5f ? float.PositiveInfinity : d / _unit;
        }
    }

    /// <summary>The cache key of one (Q, P, level) pair (spec 5.13.2): the two recipe hashes, the level and
    /// <see cref="InterAoVersion"/>, and nothing else. Ordered: (Q, P) and (P, Q) are two bakes (who taps whom), so two
    /// keys.</summary>
    public static ulong PairKey(ulong innerRecipeHash, ulong outerRecipeHash, int lod)
        => LookHash.Fnv1a64(string.Create(CultureInfo.InvariantCulture,
               $"interao|{innerRecipeHash:x16}|{outerRecipeHash:x16}|lod={lod}|v={InterAoVersion}"));

    /// <summary>
    /// The contact AO of one piece's vertices against the pieces that occlude them: one byte per vertex, in the piece
    /// AO's own byte convention (the one the mesher's AO writes, so <see cref="ApplyMin"/> compares like with like),
    /// <paramref name="row"/>'s taps (<c>layering.interAo</c>: <c>Taps</c> from <c>Near</c> to <c>Far</c>) along each
    /// vertex normal into each occluder whose bounds contain the vertex, open air zero. <paramref name="tap"/> selects the
    /// vertices that tap (all of an inner piece's; an outer piece's hem vertices), or null for all. Deterministic and
    /// equal across 1 and 8 threads (T59). The row argument was added at SC-A0 (RA's answer to AR0 Q11).
    /// </summary>
    public static byte[] Bake(IReadOnlyList<Vector3> positions, IReadOnlyList<Vector3> normals, IReadOnlyList<bool>? tap,
                              IReadOnlyList<IOccluder> occluders, InterAoRow row)
        => Bake(positions, normals, tap, occluders, row, null);

    /// <summary>
    /// As above, on <paramref name="par"/> (the assembler's own options; null: the default). Every vertex's byte is a
    /// function of that vertex alone (its position, its normal, the occluders), written to its own slot, so the thread
    /// count changes how fast the bake runs and never a byte (T59: equal across 1 and 8 threads).
    ///
    /// THE RULE (the header's term): for tap k of n, h_k = near + (far - near) k / (n - 1) (near alone when n is 1); u_k
    /// the least distance at p + n h_k over the occluders whose bounds, grown by far, contain p; the tap's share
    /// clamp((h_k - u_k) / h_k, 0, 1); the vertex's AO 1 minus the mean share, as a byte rounded to nearest. A vertex no
    /// occluder's bounds contain, a vertex whose every tap is open, and a vertex the mask leaves out of the tap set are
    /// <see cref="Open"/>. A zero normal (a degenerate vertex) cannot point anywhere and is left open, never guessed.
    /// </summary>
    public static byte[] Bake(IReadOnlyList<Vector3> positions, IReadOnlyList<Vector3> normals, IReadOnlyList<bool>? tap,
                              IReadOnlyList<IOccluder> occluders, InterAoRow row, ParallelOptions? par)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(normals);
        ArgumentNullException.ThrowIfNull(occluders);
        ArgumentNullException.ThrowIfNull(row);
        if (normals.Count != positions.Count)
            throw new ArgumentException($"one normal per position ({normals.Count} for {positions.Count})", nameof(normals));
        if (tap is not null && tap.Count != positions.Count)
            throw new ArgumentException($"one tap flag per position ({tap.Count} for {positions.Count})", nameof(tap));
        if (row.Taps < 1 || !(row.Near > 0) || !(row.Far >= row.Near))
            throw new ArgumentException($"layering.interAo needs taps >= 1 and 0 < near <= far (got {row.Taps}, {row.Near}, {row.Far})", nameof(row));
        var n = positions.Count;
        var result = new byte[n];
        Array.Fill(result, Open);
        if (occluders.Count == 0 || n == 0) return result;

        var heights = new float[row.Taps];
        for (var k = 0; k < row.Taps; k++)
            heights[k] = (float)(row.Taps == 1 ? row.Near : row.Near + (row.Far - row.Near) * k / (row.Taps - 1));
        var reach = (float)row.Far;
        // Each occluder's bounds grown by the farthest tap, once: a vertex outside them cannot reach the occluder with
        // any tap, so it is never tapped against it (the "bounds contain it" rule, with the taps' own reach).
        var boxes = occluders.Select(o => (Lo: o.Bounds.Position - new Vector3(reach, reach, reach),
                                           Hi: o.Bounds.Position + o.Bounds.Size + new Vector3(reach, reach, reach))).ToArray();

        Parallel.For(0, n, par ?? new ParallelOptions(), v =>
        {
            if (tap is not null && !tap[v]) return;
            var p = positions[v];
            var nn = normals[v];
            var len = nn.Length();
            if (!(len > 1e-12f)) return;
            nn /= len;
            var share = 0f;
            var any = false;
            for (var k = 0; k < heights.Length; k++)
            {
                var h = heights[k];
                var q = p + nn * h;
                var u = float.PositiveInfinity;
                for (var o = 0; o < occluders.Count; o++)
                {
                    var (lo, hi) = boxes[o];
                    if (p.X < lo.X || p.Y < lo.Y || p.Z < lo.Z || p.X > hi.X || p.Y > hi.Y || p.Z > hi.Z) continue;
                    any = true;
                    u = Math.Min(u, occluders[o].Distance(q));
                }
                if (!any) return;   // no occluder's bounds contain the vertex: open air, every tap
                if (u < h) share += Math.Clamp((h - u) / h, 0f, 1f);
            }
            var ao = 1f - share / heights.Length;
            result[v] = (byte)Math.Clamp((int)MathF.Round(ao * 255f), 0, 255);
        });
        return result;
    }

    /// <summary>Combines a baked inter-layer AO with the piece's own AO by min, in place on <paramref name="own"/>
    /// (order-free, so the pairs can be applied in any order and give the same bytes).</summary>
    public static void ApplyMin(byte[] own, byte[] interLayer)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(interLayer);
        if (own.Length != interLayer.Length)
            throw new ArgumentException($"one inter-layer byte per vertex ({interLayer.Length} for {own.Length})", nameof(interLayer));
        for (var i = 0; i < own.Length; i++)
            if (interLayer[i] < own[i]) own[i] = interLayer[i];
    }
}
