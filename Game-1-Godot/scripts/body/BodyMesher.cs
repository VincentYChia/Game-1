using System.Globalization;
using Godot;

namespace Game1.Godot;

// Engine-free (spec 2.2): Godot math types only, no GD.* call, no SurfaceTool / ArrayMesh, no RNG, no clock.
// It runs on worker threads, where the only safe engine contact is none at all. Every Parallel.For below
// writes disjoint indices and every list that reaches the output is filled sequentially, so the arrays are
// bit-identical at any thread count (spec 4.4).

/// <summary>Surface Nets over the fused MASS field plus DETAIL meshes, to engine-free arrays (spec 3).</summary>
public static class BodyMesher
{
    /// <summary>
    /// Appended to every recipe's canonical text (spec 2.2) and part of the disk-cache key (W6b): bumping it
    /// invalidates every cached mesh and every recipe hash, which is exactly what a change to the mesher's
    /// output must do.
    /// </summary>
    public const int MesherVersion = 1;

    /// <summary>The vertex-layout stamp of spec 3.8 ("BodyArrays (Version 1)"). It changes only when the
    /// meaning of an array changes, which is a different event from the mesher's output changing (API
    /// decision 20), so it is its own constant.</summary>
    internal const int LayoutVersion = 1;

    /// <summary>
    /// The MISS body's support-set size: spec 3.8's "48 extreme vertices along 48 fixed Fibonacci-sphere
    /// directions". Only BodyMissMesh reads it, because that body must build with no config at all (D19, D20).
    /// A configured build reads animation.death.supportSamples (spec 2.4, shipped 48), the one key that sizes
    /// this set: a constant here would leave that key loaded and read by nobody, so a designer's edit to it
    /// would silently change nothing.
    /// </summary>
    internal const int MissSupportCount = 48;

    /// <summary>
    /// The cull margin (plan units) of every distance the AO taps read. Spec 3.7 culls DETAIL for AO at +0.2,
    /// which lay beyond the farthest tap of the spec 2.4 revision-2 set (h0 + hSpan = 0.122); the MASS field's own
    /// margin, 3·cell + 1.5·kmax, is about 0.04 at LOD0, so reading AO through it would silently stop every part
    /// occluding past ~3 cells and leave most of hSpan dead. The AO field is the same field with the same +0.2
    /// margin (or the blend margin, when that is wider); the surface, the fillet and the cull still read the spec
    /// 3.3 margin.
    /// NO LONGER BEYOND THE FARTHEST TAP: the shipped mesher.ao (calibrated 2026-09-27: h0 .06, hSpan .26) reaches
    /// 0.32, so a tap can pass every part's grown bounds and reach no part at all. The AO loop reads such a tap as
    /// open air (U = h, a zero term; see there). Read raw, its sentinel term swamped the sum and the vertex baked no
    /// AO at all, which is what drew slime_green's box-edged noon patch (spec AD-97; the owner chose this fix,
    /// variant A, over widening this margin past the farthest tap, variant B). The margin itself is unchanged, so a
    /// part that reaches a tap still reads exactly what it read before.
    /// </summary>
    internal const float AoCullMargin = 0.2f;

    /// <summary>
    /// Builds one LOD (0, 1 or 2) of a resolved recipe (spec 3.1). Positions are in tiles (plan units × Unit),
    /// indices CCW-outward; the output is independent of <paramref name="par"/>'s thread count (spec 4.4).
    /// Not for the MISS recipe: that body is <see cref="BodyMissMesh.Build"/>.
    /// </summary>
    public static BodyArrays Build(BodyRecipe r, BodyConfig cfg, int lod, ParallelOptions? par)
        => Build(r, cfg, lod, par, new SplineBaker(r), out _);

    /// <summary>As <see cref="Build(BodyRecipe, BodyConfig, int, ParallelOptions?)"/>, also returning the
    /// per-vertex provenance the invariants of spec 9.1 are stated over (dominant part, seam distances, the
    /// MASS part set of P4). Tests and the Headless probe read it; nothing ships it.</summary>
    internal static BodyArrays Build(BodyRecipe r, BodyConfig cfg, int lod, ParallelOptions? par, out MeshReport report)
        => Build(r, cfg, lod, par, new SplineBaker(r), out report);

    /// <summary>
    /// The mesher with its geometry source injected. Production passes <see cref="SplineBaker"/>, which is
    /// BodyGeometry (W1b); the tests pass analytic spheres and boxes so the mesher's own machinery - the fused
    /// field, Surface Nets, seam hiding, paint, weights, AO, LODs and assembly - is checked against fields
    /// whose every value is known by hand rather than against a sibling's code.
    /// </summary>
    internal static BodyArrays Build(BodyRecipe r, BodyConfig cfg, int lod, ParallelOptions? par, IPartBaker baker,
                                     out MeshReport report)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(baker);
        if (r.IsMiss)
            throw new ArgumentException($"recipe '{r.EnemyId}' is the MISS body: it is BodyMissMesh.Build, never meshed from a field (spec 3.8)", nameof(r));
        if (lod is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(lod), lod, "a body has LOD0, LOD1 and LOD2 (spec 3.1)");
        // A one-level variant (PEOPLE_AND_GEAR_BUILD_SPEC D175; F2c) has exactly one level, built as lod 0: asking it for
        // LOD1 or LOD2 would mesh a level it does not have at a cell it does not carry, so it is refused, not guessed.
        if (r.PieceLevels is not null && lod != 0)
            throw new ArgumentOutOfRangeException(nameof(lod), lod, $"recipe '{r.EnemyId}' is a one-level variant (PieceLevels '{r.PieceLevels}'): build it as lod 0 (D175)");
        return new Job(r, cfg, baker, par ?? new ParallelOptions()).Run(lod, out report);
    }

    /// <summary>The rest MASS field in tiles (negative inside), optionally without the parts that ride or
    /// follow a Tail-role bone (spec 3.8). Used by tests only (WhipClearsTheTorso's GATE variant).</summary>
    public static Func<Vector3, float> MassField(BodyRecipe r, BodyConfig cfg, bool excludeTail)
        => MassField(r, cfg, excludeTail, new SplineBaker(r));

    /// <summary>
    /// The field at the cell of the grid the LOD0 build keeps (spec 3.1's budget loop), built from exactly the
    /// MASS classification the mesh uses, so a test that asks "is this point inside the torso" asks the surface
    /// the rig's rest geometry was drawn from (the rig keeps LOD0's, spec 5.1). The cell is not cosmetic: loft
    /// ring spacing and the curvature guard are cell-dependent (spec 3.2), and golem_stone's legs sit 0.03
    /// tiles apart between cell0 and its kept fallback. The returned delegate allocates its own scratch per call
    /// and is safe to call from several threads.
    /// </summary>
    internal static Func<Vector3, float> MassField(BodyRecipe r, BodyConfig cfg, bool excludeTail, IPartBaker baker)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(baker);
        if (!(r.Unit > 0f))
            throw new ArgumentException($"recipe '{r.EnemyId}' has Unit {r.Unit}; the field is reported in tiles (spec 2.1)", nameof(r));
        var job = new Job(r, cfg, baker, new ParallelOptions());
        var field = job.BuildField(job.KeptLod0Cell(), excludeTail, BodyRules.LevelLetter(r, 0));
        var unit = r.Unit;
        return pTiles =>
        {
            var scratch = new float[Math.Max(1, field.UnionCount)];
            return field.Eval(pTiles / unit, scratch) * unit;
        };
    }

    // ---- geometry source ---------------------------------------------------------------------------------

    /// <summary>Where the mesher gets its parts. Kept to the two things it needs from W1b's geometry so a test
    /// can stand in for it.</summary>
    internal interface IPartBaker
    {
        /// <summary>The part baked for a grid of cell <paramref name="cell"/> (plan units) as MASS or DETAIL.</summary>
        BodyGeometry.Shape Bake(PartDef part, float cell, bool detail);

        /// <summary>FW5 (request WE2a-1): the part baked as DETAIL at the recipe's DETAIL floors (the literals unless a
        /// finer level lowered one). A DEFAULT member that ignores the floors, so a stand-in source (BodyMesherTests'
        /// analytic shapes, which have no profile or stations to floor) keeps compiling and meshing as it did; the
        /// production source overrides it.</summary>
        BodyGeometry.Shape Bake(PartDef part, float cell, bool detail, BodyGeometry.DetailFloors floors) => Bake(part, cell, detail);

        /// <summary>The arc fraction of control point <paramref name="ctrlIndex"/> on bone <paramref name="boneId"/>:
        /// where that joint's skin band is centred (spec 3.8).</summary>
        float JointS(string boneId, int ctrlIndex);
    }

    /// <summary>The production source: one BoneSpline per recipe bone, BodyGeometry.Bake per part.</summary>
    private sealed class SplineBaker : IPartBaker
    {
        private readonly Dictionary<string, BodyGeometry.BoneSpline> _splines = new(StringComparer.Ordinal);

        public SplineBaker(BodyRecipe r)
        {
            foreach (var b in r.Bones)
                _splines[b.Id] = new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef);
        }

        public BodyGeometry.Shape Bake(PartDef part, float cell, bool detail) => BodyGeometry.Bake(part, _splines, cell, detail);

        public BodyGeometry.Shape Bake(PartDef part, float cell, bool detail, BodyGeometry.DetailFloors floors)
            => BodyGeometry.Bake(part, _splines, cell, detail, floors);

        public float JointS(string boneId, int ctrlIndex)
            => _splines.TryGetValue(boneId, out var s)
                ? s.CtrlS(ctrlIndex)
                : throw new InvalidOperationException($"no bone '{boneId}' for a joint split band (spec 3.8)");
    }

    // ---- report ------------------------------------------------------------------------------------------

    /// <summary>What one build decided, per vertex and per part. Indices are into <c>Recipe.Parts</c>.</summary>
    internal sealed class MeshReport
    {
        public string[] MassPartIds = [];
        /// <summary>DETAIL parts emitted at this LOD that are not Flame, in recipe order.</summary>
        public string[] DetailPartIds = [];
        public string[] FlamePartIds = [];
        /// <summary>Vertices [0, MassVertexCount) are the Surface Nets surface; the rest are DETAIL.</summary>
        public int MassVertexCount;
        /// <summary>MASS: the dominant part (argmin d_i, spec 3.7); DETAIL: the emitting part.</summary>
        public int[] VertexPart = [];
        /// <summary>MASS: the second-nearest union part, or -1; DETAIL: -1.</summary>
        public int[] VertexSecond = [];
        /// <summary>MASS: d1 and d2 of spec 3.7 in plan units (+inf where culled); DETAIL: NaN.</summary>
        public float[] VertexD1 = [], VertexD2 = [];
        public float Cell;
        public int Grid;
        /// <summary>
        /// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC 5.2 item 3), plan units: the lattice point the
        /// sampled grid is counted from, so (GridOrigin + k * Cell) are exactly the points the field was sampled
        /// at. In piece mode with a lattice origin it is that origin (BodyRecipe.PieceOrigins[lod]); otherwise it
        /// is the grid's own first point, the padded MASS bounds' minimum in x and y and, in z, the bottom of the
        /// grid the mesher centres on z = 0 (Fill) - the same thing, read where the grid really starts, because
        /// that z is what a piece must reuse to land on this body's lattice. A recipe with no MASS samples no grid
        /// and reports NaN, so nobody can copy a lattice that does not exist. Reported, never hashed.
        /// </summary>
        public Vector3 GridOrigin;
        public string DominantSwatch = "";
        /// <summary>The declared MASS joins that entered the field (spec 3.3), as part-index pairs (low, high).</summary>
        public (int A, int B)[] Joins = [];
        /// <summary>
        /// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.3, fact 122; task F2c): every vertex's place on its
        /// part, one per vertex in vertex order - MASS: its dominant part's <c>Local</c> at the vertex (the coordinates
        /// its paint and skin were read at); DETAIL: the emitting part's own per-vertex local. The surface chart (F2d)
        /// builds the pattern coordinates and the tangent from it (u = theta / 2pi x N x basePeriod, v = S x length), so
        /// patterns run round a body and along a limb instead of sliding in model space. Reported, never hashed (the
        /// <see cref="GridOrigin"/> precedent): it is the paint loop's own values, written to disjoint slots, so it is
        /// equal at any thread count.
        /// </summary>
        public BodyGeometry.PartLocal[] PartLocal = [];
    }

    // ---- small maths -------------------------------------------------------------------------------------

    /// <summary>smin_k of spec 3.3. k ≤ 0 is the plain min (a join authored with no radius).</summary>
    internal static float SMin(float a, float b, float k)
    {
        if (!(k > 0f)) return Math.Min(a, b);
        var h = Math.Max(k - Math.Abs(a - b), 0f);
        return Math.Min(a, b) - h * h / (4f * k);
    }

    /// <summary>smax_k of spec 3.3, the subtract blend.</summary>
    internal static float SMax(float a, float b, float k)
    {
        if (!(k > 0f)) return Math.Max(a, b);
        var h = Math.Max(k - Math.Abs(a - b), 0f);
        return Math.Max(a, b) + h * h / (4f * k);
    }

    /// <summary>Hermite smoothstep. A zero-width edge is a hard step, so a region authored with soft 0 is a
    /// crisp half-open interval rather than a NaN.</summary>
    internal static float SmoothStep(float a, float b, float x)
    {
        if (!(b > a)) return x < a ? 0f : 1f;
        var t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>The soft interval membership of spec 3.7. A NaN coordinate (a part that has no such
    /// coordinate) is outside every interval rather than a NaN colour.</summary>
    internal static float Member(float x, float lo, float hi, float soft)
    {
        if (float.IsNaN(x)) return 0f;
        return SmoothStep(lo - soft, lo + soft, x) * (1f - SmoothStep(hi - soft, hi + soft, x));
    }

    /// <summary>
    /// The joint split of spec 3.8 for a loft that follows a bone: joint j+1 takes
    /// smoothstep(s_{j+1} − b, s_{j+1} + b, s) and joint j the rest; points past the last joint belong to it.
    /// The band is centred on the joint, so it is read from whichever boundary is nearest: evaluating the
    /// formula only inside segment j would drop from w to 1 the moment s crossed s_{j+1}, a crease at every
    /// joint. When two bands overlap (joints closer than 2b) the nearer boundary wins; ties go to the upper.
    /// Returns the two joint positions (indices into <paramref name="jointS"/>) and the weight on the upper.
    /// </summary>
    internal static (int Lower, int Upper, float WUpper) LoftSplit(float s, ReadOnlySpan<float> jointS, float b)
    {
        var n = jointS.Length;
        if (n == 0) throw new ArgumentException("a bone has at least one joint", nameof(jointS));
        if (n == 1 || float.IsNaN(s)) return (0, 0, 0f);
        var j = 0;
        for (var i = 0; i < n; i++) if (jointS[i] <= s) j = i;
        var upDist = j + 1 < n ? jointS[j + 1] - s : float.PositiveInfinity;
        var downDist = j >= 1 && s >= jointS[j] ? s - jointS[j] : float.PositiveInfinity;
        if (s < jointS[0]) { upDist = float.PositiveInfinity; downDist = float.PositiveInfinity; }
        if (upDist < b && upDist <= downDist)
            return (j, j + 1, SmoothStep(jointS[j + 1] - b, jointS[j + 1] + b, s));
        if (downDist < b)
            return (j - 1, j, SmoothStep(jointS[j] - b, jointS[j] + b, s));
        return (j, j, 0f);
    }

    /// <summary>
    /// Direction i of the 48 fixed Fibonacci-sphere directions (spec 3.8, 5.1): y = 1 − 2(i + ½)/n, azimuth
    /// i × the golden angle π(3 − √5). Deterministic and evenly spread, so the support set samples every
    /// side of the body including straight down, which is what keeps a corpse on the ground (spec 5.10).
    /// </summary>
    internal static Vector3 FibonacciDirection(int i, int n)
    {
        var y = 1.0 - 2.0 * (i + 0.5) / n;
        var rr = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
        var phi = i * Math.PI * (3.0 - Math.Sqrt(5.0));
        return new Vector3((float)(rr * Math.Cos(phi)), (float)y, (float)(rr * Math.Sin(phi)));
    }

    /// <summary>The extreme vertex along each of <paramref name="count"/> Fibonacci directions, with its skin
    /// (spec 3.8). Ties keep the lowest index so the choice is independent of anything but the arrays.</summary>
    internal static SupportSample[] SupportSet(Vector3[] pos, int[] bones, float[] weights, Func<int, bool> eligible, int count)
    {
        if (count <= 0)
            throw new InvalidOperationException($"animation.death.supportSamples is {count}; the support set needs at least one direction and the config carries no built-in copy (spec 2.4, D20)");
        var any = false;
        for (var v = 0; v < pos.Length && !any; v++) any = eligible(v);
        Func<int, bool> take = any ? eligible : _ => true;
        var result = new SupportSample[count];
        for (var i = 0; i < count; i++)
        {
            var d = FibonacciDirection(i, count);
            var best = -1;
            var bestDot = float.NegativeInfinity;
            for (var v = 0; v < pos.Length; v++)
            {
                if (!take(v)) continue;
                var dot = pos[v].Dot(d);
                if (dot > bestDot) { bestDot = dot; best = v; }
            }
            if (best < 0) throw new InvalidOperationException("a support set needs at least one vertex (spec 3.8)");
            var o = best * 4;
            result[i] = new SupportSample(pos[best], bones[o], bones[o + 1], bones[o + 2], bones[o + 3],
                                          weights[o], weights[o + 1], weights[o + 2], weights[o + 3]);
        }
        return result;
    }

    internal static Aabb BoundsOf(IEnumerable<Vector3> points)
    {
        var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        var any = false;
        foreach (var p in points) { min = min.Min(p); max = max.Max(p); any = true; }
        return any ? new Aabb(min, max - min) : new Aabb(Vector3.Zero, Vector3.Zero);
    }

    /// <summary>Linear Rec.709 luminance of an sRGB colour (spec 2.4 darkLuma is stated in linear light).</summary>
    internal static float LinearLuma(Color srgb)
    {
        static float Lin(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        return 0.2126f * Lin(srgb.R) + 0.7152f * Lin(srgb.G) + 0.0722f * Lin(srgb.B);
    }

    internal static byte Unorm8(float x)
    {
        if (float.IsNaN(x)) return 0;
        return (byte)Math.Clamp((int)MathF.Floor(Math.Clamp(x, 0f, 1f) * 255f + 0.5f), 0, 255);
    }

    // ---- crack noise -------------------------------------------------------------------------------------

    /// <summary>
    /// GeoNoise.Hash2D (Game1.Core, a port of noise.py) extended to 3D (spec 3.7): the same masked 32-bit
    /// mix with z folded in by a third odd multiplier before the avalanche. Seeded by the recipe hash, so a
    /// crack pattern belongs to one recipe and changes exactly when the recipe does.
    /// </summary>
    internal static double Hash3(int x, int y, int z, ulong seed)
    {
        unchecked
        {
            var h = seed;
            h = ((h ^ (ulong)(x * 374761393L)) + (ulong)(y * 668265263L) + (ulong)(z * 1440662683L)) & 0xFFFFFFFFUL;
            h = ((h ^ (h >> 13)) * 1274126177UL) & 0xFFFFFFFFUL;
            h = (h ^ (h >> 16)) & 0xFFFFFFFFUL;
            return (h & 0x7FFFFFFFUL) / (double)0x7FFFFFFF;
        }
    }

    /// <summary>
    /// Trilinear value noise with GeoNoise.ValueNoise2D's smoothstep weights, in [0, 1]. ValueNoise2D remaps
    /// its lattice to [−1, 1]; the crack rule reads |n − 0.5| (spec 3.7), whose isoline is the noise's median
    /// only on [0, 1], so the lattice values are used as hashed.
    /// </summary>
    internal static float ValueNoise3(Vector3 p, ulong seed)
    {
        double x = p.X, y = p.Y, z = p.Z;
        var ix = (int)Math.Floor(x); var iy = (int)Math.Floor(y); var iz = (int)Math.Floor(z);
        static double S(double t) => t * t * (3.0 - 2.0 * t);
        var sx = S(x - ix); var sy = S(y - iy); var sz = S(z - iz);
        double L(double a, double b, double t) => a + t * (b - a);
        var c00 = L(Hash3(ix, iy, iz, seed), Hash3(ix + 1, iy, iz, seed), sx);
        var c10 = L(Hash3(ix, iy + 1, iz, seed), Hash3(ix + 1, iy + 1, iz, seed), sx);
        var c01 = L(Hash3(ix, iy, iz + 1, seed), Hash3(ix + 1, iy, iz + 1, seed), sx);
        var c11 = L(Hash3(ix, iy + 1, iz + 1, seed), Hash3(ix + 1, iy + 1, iz + 1, seed), sx);
        return (float)L(L(c00, c10, sy), L(c01, c11, sy), sz);
    }

    // ---- the fused field ---------------------------------------------------------------------------------

    /// <summary>
    /// F(p) of spec 3.3: the min over unculled Union parts, smin_k over DECLARED joins whose two parts are both
    /// unculled, then smax_k against every unculled Subtract part. A part is culled at p when p lies outside its
    /// bounds grown by 3·cell + 1.5·kmax; a culled part reads the sentinel and never enters a blend (P1, P3).
    /// Culling is decided per point, so any candidate pre-filter can only save time, never change a value.
    /// </summary>
    internal sealed class FusedField
    {
        private readonly BodyGeometry.Shape[] _union;
        private readonly Vector3[] _uMin, _uMax;
        private readonly BodyGeometry.Shape[] _sub;
        private readonly Vector3[] _sMin, _sMax;
        private readonly float[] _sK;
        private readonly (int A, int B, float K)[] _joins;
        private readonly float _sentinel;

        public FusedField(BodyGeometry.Shape[] union, BodyGeometry.Shape[] sub, float[] subK,
                          (int A, int B, float K)[] joins, float grow, float sentinel)
        {
            _union = union; _sub = sub; _sK = subK; _joins = joins; _sentinel = sentinel;
            _uMin = new Vector3[union.Length]; _uMax = new Vector3[union.Length];
            for (var i = 0; i < union.Length; i++) Grow(union[i].Bounds, grow, out _uMin[i], out _uMax[i]);
            _sMin = new Vector3[sub.Length]; _sMax = new Vector3[sub.Length];
            for (var i = 0; i < sub.Length; i++) Grow(sub[i].Bounds, grow, out _sMin[i], out _sMax[i]);
        }

        public int UnionCount => _union.Length;
        public float Sentinel => _sentinel;

        private static void Grow(Aabb b, float g, out Vector3 min, out Vector3 max)
        {
            var e = new Vector3(g, g, g);
            min = b.Position - e;
            max = b.End + e;
        }

        private static bool Inside(Vector3 p, Vector3 min, Vector3 max)
            => p.X >= min.X && p.X <= max.X && p.Y >= min.Y && p.Y <= max.Y && p.Z >= min.Z && p.Z <= max.Z;

        /// <summary>F at p; <paramref name="d"/> receives every union part's d_i, +inf where culled.</summary>
        public float Eval(Vector3 p, Span<float> d)
        {
            var f = _sentinel;
            for (var i = 0; i < _union.Length; i++)
            {
                if (Inside(p, _uMin[i], _uMax[i]))
                {
                    var di = _union[i].Distance(p);
                    d[i] = di;
                    if (di < f) f = di;
                }
                else d[i] = float.PositiveInfinity;
            }
            foreach (var (a, b, k) in _joins)
            {
                var da = d[a]; var db = d[b];
                if (float.IsPositiveInfinity(da) || float.IsPositiveInfinity(db)) continue;
                var s = SMin(da, db, k);
                if (s < f) f = s;
            }
            for (var i = 0; i < _sub.Length; i++)
                if (Inside(p, _sMin[i], _sMax[i]))
                    f = SMax(f, -_sub[i].Distance(p), _sK[i]);
            return f;
        }

        /// <summary>Central-difference gradient at step h (spec 3.4).</summary>
        public Vector3 Gradient(Vector3 p, float h, Span<float> d)
        {
            var gx = Eval(p + new Vector3(h, 0, 0), d) - Eval(p - new Vector3(h, 0, 0), d);
            var gy = Eval(p + new Vector3(0, h, 0), d) - Eval(p - new Vector3(0, h, 0), d);
            var gz = Eval(p + new Vector3(0, 0, h), d) - Eval(p - new Vector3(0, 0, h), d);
            return new Vector3(gx, gy, gz) / (2f * h);
        }
    }

    // ---- one build ---------------------------------------------------------------------------------------

    private enum PartClass : byte { Mass, Detail, Dropped }

    /// <summary>A paint sample: sRGB colour plus the material channels, and which swatch "covers" it (the
    /// spec 3.7 dominant-swatch count reads the covering swatch, not the blended colour).</summary>
    private struct Paint
    {
        public Color Col;
        public float Emit, Rough, Spec, Back, Metal;
        public string Cover;

        public static Paint Of(SwatchDef s, string key)
            => new() { Col = new Color(s.Srgb.R, s.Srgb.G, s.Srgb.B, 1f), Emit = s.Emit, Rough = s.Rough, Spec = s.Spec,
                       Back = s.Back, Metal = s.Metal, Cover = key };

        public static Paint Lerp(in Paint a, in Paint b, float t)
            => new()
            {
                Col = new Color(Mathf.Lerp(a.Col.R, b.Col.R, t), Mathf.Lerp(a.Col.G, b.Col.G, t), Mathf.Lerp(a.Col.B, b.Col.B, t), 1f),
                Emit = Mathf.Lerp(a.Emit, b.Emit, t), Rough = Mathf.Lerp(a.Rough, b.Rough, t), Spec = Mathf.Lerp(a.Spec, b.Spec, t),
                Back = Mathf.Lerp(a.Back, b.Back, t), Metal = Mathf.Lerp(a.Metal, b.Metal, t), Cover = a.Cover,
            };
    }

    /// <summary>One grid attempt: the geometry before paint, weights and AO.</summary>
    private sealed class Geo
    {
        public int Grid;
        public float Cell;
        /// <summary>The lattice origin MeshReport.GridOrigin reports (see there); NaN until a grid is sampled.</summary>
        public Vector3 GridOrigin = new(float.NaN, float.NaN, float.NaN);
        public float Kmax;
        public required FusedField Field;
        public required FusedField AoField;
        public required BodyGeometry.Shape?[] Shapes;
        public readonly List<Vector3> P = new();
        public readonly List<Vector3> N = new();
        public readonly List<int> Solid = new();
        public readonly List<int> Flame = new();
        public readonly List<int> Part = new();
        public readonly List<int> Second = new();
        public readonly List<float> D1 = new();
        public readonly List<float> D2 = new();
        public readonly List<BodyGeometry.PartLocal> DetailLocal = new();
        public int MassCount;
        /// <summary>Over budget and not the last grid: counted, never meshed (see Run).</summary>
        public bool Aborted;
        public List<int> DetailParts = new();
        public List<int> MassParts = new();
        public readonly List<string> Notices = new();
        public Dictionary<(int, int), float> JoinK = new();
    }

    private sealed class Job
    {
        private readonly BodyRecipe _r;
        private readonly BodyConfig _cfg;
        private readonly IPartBaker _baker;
        private readonly ParallelOptions _par;
        private readonly List<string> _notices = new();
        private readonly PartClass[] _class;
        private readonly bool[] _flame;
        private readonly BodyGeometry.Shape[] _probe;
        private readonly float _extent;
        private readonly Dictionary<string, int> _partIndex = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BoneDef> _bones = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _joint = new(StringComparer.Ordinal);
        private readonly int _jointCount;

        public Job(BodyRecipe r, BodyConfig cfg, IPartBaker baker, ParallelOptions par)
        {
            _r = r; _cfg = cfg; _baker = baker; _par = par;
            var m = cfg.Mesher;
            if (m.GridLod.Length < 3 || m.GridLod.Any(g => g < 2))
                throw new InvalidOperationException("mesher.gridLod must hold three grid sizes (spec 2.4); the config carries no built-in copy (D20)");
            if (!(m.Sentinel > 0f))
                throw new InvalidOperationException("mesher.sentinel must be positive (spec 3.3 P3)");
            for (var i = 0; i < r.Parts.Length; i++) _partIndex.TryAdd(r.Parts[i].Id, i);
            foreach (var b in r.Bones) _bones[b.Id] = b;
            var order = BodyRules.JointOrder(r);
            for (var i = 0; i < order.Count; i++) _joint[order[i]] = i;
            _jointCount = order.Count;
            CheckPieceMode(r);
            CheckSwitches(r);
            _sw = new BodyGeometry.EmitSwitches(r.BlobMax ?? BodyGeometry.BlobMaxDefault, r.SlabMax ?? BodyGeometry.SlabMaxDefault,
                                                r.RingSnap, r.CreaseDeg);
            _floors = new BodyGeometry.DetailFloors(r.DetailSpacingMin ?? BodyGeometry.SpacingMinDefault,
                                                    r.DetailHalfMin ?? BodyGeometry.HalfMinDefault);

            (_class, _flame, _probe, _extent) = Classify();
        }

        /// <summary>The recipe's emitter switches (F2c), read once: every DETAIL emit of this build passes them.</summary>
        private readonly BodyGeometry.EmitSwitches _sw;
        /// <summary>FW5 (request WE2a-1): the recipe's DETAIL floors (the literals unless it lowered one), passed to the
        /// DETAIL bake only; the MASS bake and the classification probe bake at the literals.</summary>
        private readonly BodyGeometry.DetailFloors _floors;

        /// <summary>
        /// Piece mode's inputs (spec 5.2 items 1-2) are refused loudly when malformed rather than meshed at a
        /// plausible guess: a cell of 0 or NaN would divide the extent into an infinite grid, and a missing LOD's
        /// cell would mesh that LOD at whatever index happened to be there. Origins without cells mean nothing to
        /// the mesher (the origin positions a lattice whose spacing is the cell), so that pairing is refused too.
        /// </summary>
        private static void CheckPieceMode(BodyRecipe r)
        {
            if (r.PieceCells is null)
            {
                if (r.PieceOrigins is not null)
                    throw new InvalidOperationException($"recipe '{r.EnemyId}' sets PieceOrigins without PieceCells: a lattice origin needs its cell (spec 5.2)");
                return;
            }
            // A one-level variant (D175; F2c) carries one cell (and one origin): the level it meshes. Every other piece-mode
            // recipe carries three, LOD0 to LOD2, exactly as before.
            if (r.PieceLevels is not null)
            {
                if (r.PieceCells.Length != 1 || r.PieceCells.Any(c => !(c > 0f) || !float.IsFinite(c)))
                    throw new InvalidOperationException($"recipe '{r.EnemyId}' is a one-level variant: PieceCells must be one positive finite cell (D175)");
                if (r.PieceOrigins is { } o1 && (o1.Length != 1 || o1.Any(v => !float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z))))
                    throw new InvalidOperationException($"recipe '{r.EnemyId}' is a one-level variant: PieceOrigins must be one finite lattice origin (D175)");
                return;
            }
            if (r.PieceCells.Length != 3 || r.PieceCells.Any(c => !(c > 0f) || !float.IsFinite(c)))
                throw new InvalidOperationException($"recipe '{r.EnemyId}' PieceCells must be three positive finite cells, LOD0 to LOD2 (spec 5.2)");
            if (r.PieceOrigins is { } o && (o.Length != 3 || o.Any(v => !float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z))))
                throw new InvalidOperationException($"recipe '{r.EnemyId}' PieceOrigins must be three finite lattice origins, LOD0 to LOD2 (spec 5.2)");
        }

        /// <summary>
        /// The fidelity switches (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.1-5.12.2, D175; F2c) are refused loudly when malformed,
        /// as piece mode is: a one-level variant must be in piece mode and name one existing level; a cap must leave its
        /// emitter a valid range (the blob's floor is 8 longitudes, the slab's 3 subdivisions, a loft's the 5-vertex LOD
        /// floor); a snap must be at least 1; a crease angle must lie strictly between 0 and 180 degrees; every part's
        /// level mask must be in canonical form. None is set on any enemy, so this reads nothing for them.
        /// </summary>
        private static void CheckSwitches(BodyRecipe r)
        {
            if (r.PieceLevels is { } lv)
            {
                if (lv is not ("h" or "v"))
                    throw new InvalidOperationException($"recipe '{r.EnemyId}' PieceLevels '{lv}' must be 'h' (LOD-H) or 'v' (LOD-V and held V): a one-level variant is one of the finer levels (D175)");
                if (r.PieceCells is null)
                    throw new InvalidOperationException($"recipe '{r.EnemyId}' sets PieceLevels without PieceCells: a one-level variant is meshed in piece mode at its own cell (D175)");
            }
            if (r.RingMax is { } rm && rm < BodyGeometry.LodRingFloor)
                throw new InvalidOperationException($"recipe '{r.EnemyId}' RingMax {rm} is under the {BodyGeometry.LodRingFloor}-vertex ring floor (spec 3.1)");
            if (r.BlobMax is { } bm && bm < 8)
                throw new InvalidOperationException($"recipe '{r.EnemyId}' BlobMax {bm} is under the blob emitter's floor of 8 longitudes (spec 3.5)");
            if (r.SlabMax is { } sm && sm < 3)
                throw new InvalidOperationException($"recipe '{r.EnemyId}' SlabMax {sm} is under the slab emitter's floor of 3 subdivisions (spec 3.5)");
            if (r.RingSnap is { } snap && snap < 1)
                throw new InvalidOperationException($"recipe '{r.EnemyId}' RingSnap {snap} must be at least 1 (D144)");
            if (r.CreaseDeg is { } cd && !(cd > 0f && cd < 180f))
                throw new InvalidOperationException($"recipe '{r.EnemyId}' CreaseDeg {cd} must lie strictly between 0 and 180 degrees (spec 5.12.2)");
            if (r.SharpDeg is { } sd && !(sd > 0f && sd < 180f))
                throw new InvalidOperationException($"recipe '{r.EnemyId}' SharpDeg {sd} must lie strictly between 0 and 180 degrees (FW1, spec 5.12.2)");
            // FW5 (request WE2a-1): a floor is only ever LOWERED by a finer level; one above the literal would coarsen
            // every small DETAIL part of that recipe, a downgrade lever D187 forbids, so it is refused like a cap under
            // its emitter's floor.
            if (r.DetailSpacingMin is { } dsm && !(dsm > 0f && dsm <= BodyGeometry.SpacingMinDefault))
                throw new InvalidOperationException($"recipe '{r.EnemyId}' DetailSpacingMin {dsm} must lie in (0, {BodyGeometry.SpacingMinDefault}]: a DETAIL loft's station-spacing floor is only lowered (FW5, request WE2a-1)");
            if (r.DetailHalfMin is { } dhm && !(dhm > 0f && dhm <= BodyGeometry.HalfMinDefault))
                throw new InvalidOperationException($"recipe '{r.EnemyId}' DetailHalfMin {dhm} must lie in (0, {BodyGeometry.HalfMinDefault}]: a DETAIL shape's half-extent floor is only lowered (FW5, request WE2a-1)");
            foreach (var p in r.Parts)
                if (p.Lods is { } mask)
                {
                    string canon;
                    try { canon = BodyRules.NormalizeLevels(mask, $"recipe '{r.EnemyId}' part '{p.Id}' lods"); }
                    catch (FormatException e) { throw new InvalidOperationException(e.Message, e); }
                    if (canon != mask)
                        throw new InvalidOperationException($"recipe '{r.EnemyId}' part '{p.Id}' lods '{mask}' is not in canonical order ('{canon}'): one mask, one text, one hash (D175)");
                }
        }

        /// <summary>The mask letter this build meshes (D175): the one-level variant's letter, else the lod's digit.</summary>
        private char Letter(int lod) => BodyRules.LevelLetter(_r, lod);

        private string Tag => $"[body] {_r.EnemyId}";

        private SwatchDef Swatch(string key, string partId)
            => _r.Palette.TryGetValue(key, out var s)
                ? s
                : throw new InvalidOperationException($"part '{partId}' names swatch '{key}', which the recipe palette does not hold (spec 2.4)");

        /// <summary>
        /// Spec 3.1 step 3, decided once at the LOD0 grid and frozen for every LOD (P4). cell0 is the longest
        /// side of the non-forced-detail parts' bounds over gridLod[0]; demotion can only shrink that extent,
        /// so one pass is final. Subtract parts are left out of the extent (they can only remove surface, so
        /// they must not widen the grid), are always MASS, and a subtract that something forces to DETAIL is
        /// dropped with a notice because a carve has no DETAIL meaning.
        /// </summary>
        private (PartClass[], bool[], BodyGeometry.Shape[], float) Classify()
        {
            var parts = _r.Parts;
            var n = parts.Length;
            var cls = new PartClass[n];
            var flame = new bool[n];
            var forced = new bool[n];
            var probe = new BodyGeometry.Shape[n];
            for (var i = 0; i < n; i++)
            {
                var p = parts[i];
                flame[i] = Swatch(p.Swatch, p.Id).Mat == MatClass.Flame;
                forced[i] = p.Kind is PartKind.Facet or PartKind.Membrane || flame[i] || p.Fuse == Fuse.Detail;
                if (flame[i] && p.Fuse == Fuse.Mass)
                    _notices.Add($"{Tag}: part '{p.Id}' is fuse mass on a Flame swatch; Flame is always DETAIL (D37)");
                if (p.Op == PartOp.Subtract && forced[i])
                {
                    cls[i] = PartClass.Dropped;
                    _notices.Add($"{Tag}: subtract part '{p.Id}' cannot be DETAIL (spec 3.3: subtract is MASS only); dropped");
                    continue;
                }
                probe[i] = _baker.Bake(p, 0f, forced[i]);
            }

            var extentBox = BoundsOf(Enumerable.Range(0, n)
                .Where(i => parts[i].Op == PartOp.Union && !forced[i])
                .SelectMany(i => Corners(probe[i].Bounds)));
            if (extentBox.Size == Vector3.Zero)
                extentBox = BoundsOf(Enumerable.Range(0, n).Where(i => cls[i] != PartClass.Dropped).SelectMany(i => Corners(probe[i].Bounds)));
            var extent = Math.Max(extentBox.Size.X, Math.Max(extentBox.Size.Y, extentBox.Size.Z));
            if (!(extent > 0f))
                throw new InvalidOperationException($"recipe '{_r.EnemyId}' has no part with any extent to mesh (spec 3.1)");

            // cell0 is the cell of the FIRST LOD0 grid, so the classification is right for the grid a body is
            // meant to mesh at. That is why gridLod[0] is tuned to be accepted first time (see Grids): a body that
            // falls back is meshed coarser than it was classified, and a part just over 2 cells thick at cell0 is
            // under 2 cells where it is actually meshed (the old ladder meshed wolf_grey's tail at 1.9 cells).
            // Piece mode (spec 5.2 item 2) classifies at the cell it will actually mesh at: the build's LOD0 cell, not
            // this small recipe's own extent over gridLod[0], which would be several times finer and would keep a
            // thin shell MASS that the body's lattice can only resolve as DETAIL.
            var cell0 = _r.PieceCells is { } pieceCells ? pieceCells[0] : extent / _cfg.Mesher.GridLod[0];
            for (var i = 0; i < n; i++)
            {
                if (cls[i] == PartClass.Dropped) continue;
                var p = parts[i];
                if (p.Op == PartOp.Subtract) { cls[i] = PartClass.Mass; continue; }
                if (forced[i]) { cls[i] = PartClass.Detail; continue; }
                if (p.Fuse == Fuse.Mass) { cls[i] = PartClass.Mass; continue; }
                var t = probe[i].MinThickness;
                if (t < _cfg.Mesher.DetailMinCells * cell0)
                {
                    cls[i] = PartClass.Detail;
                    _notices.Add($"{Tag}: part '{p.Id}' demoted to DETAIL (min thickness {F(t)} < {F(_cfg.Mesher.DetailMinCells)} cells of {F(cell0)}, spec 3.1)");
                }
                else cls[i] = PartClass.Mass;
            }
            return (cls, flame, probe, extent);
        }

        private static IEnumerable<Vector3> Corners(Aabb b)
        {
            yield return b.Position;
            yield return b.End;
        }

        private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>Cell size for a grid of N: the classification extent over N, so LOD0's cell IS cell0.</summary>
        public float Cell(int grid) => _extent / grid;

        /// <summary>
        /// The cell a LOD meshes at. Outside piece mode it is <see cref="Cell"/> of the grid, exactly as before.
        /// In piece mode it is the recipe's own PieceCells[lod] (spec 5.2 item 2), carried by LOD rather than
        /// recovered from the grid count: max(4, round(extent / cell)) maps a small piece's three cells to the
        /// same grid count, so the count cannot say which cell it stood for.
        /// </summary>
        private float CellAt(int lod, int grid) => _r.PieceCells is { } pc ? pc[lod] : Cell(grid);

        /// <summary>Piece mode's one grid per LOD (spec 5.2 item 2): the cell spread over this recipe's own extent,
        /// never under 4, which is only the count the report and the stats print; the cell itself is exact.</summary>
        private int PieceGrid(int lod) => Math.Max(4, (int)Math.Round(_extent / _r.PieceCells![lod]));

        /// <summary>The cell of the grid the LOD0 budget loop keeps (MassField's field): Cell(KeptLod0Grid()) as
        /// before, or PieceCells[0] in piece mode, so a test's "is this point inside" asks the surface LOD0 drew.</summary>
        public float KeptLod0Cell() => CellAt(0, KeptLod0Grid());

        /// <summary>
        /// The DETAIL parts a LOD draws (spec 3.1): all of them at LOD0; at LOD1 and LOD2 each Clump
        /// generator's tufts thinned to every second one in emission (golden) order; at LOD2 also every part
        /// whose max radius is below lod2DropRadiusRef × refDim (refDim = 1 plan unit) unless it is flagged
        /// lod2. MASS is never thinned (P4).
        /// </summary>
        private bool[] DetailAt(int lod)
        {
            var parts = _r.Parts;
            var on = new bool[parts.Length];
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < parts.Length; i++)
            {
                if (_class[i] != PartClass.Detail) continue;
                var p = parts[i];
                // D175 (F2c): a part masked out of this level is not drawn at it, before any thinning rule. With no mask
                // (every enemy) this reads true and the rules below run exactly as before.
                if (!BodyRules.MeshedAt(p, Letter(lod))) continue;
                var keep = true;
                if (lod >= 1 && p.Group.Length > 0 &&
                    _r.GeneratorKinds.TryGetValue(p.Group, out var gk) && gk == BodyGenKind.Clump)
                {
                    seen.TryGetValue(p.Group, out var k);
                    seen[p.Group] = k + 1;
                    keep = k % 2 == 0;
                }
                if (keep && lod == 2 && !p.KeepLod2 && _probe[i].MaxRadius < _cfg.Mesher.Lod2DropRadiusRef * 1f)
                    keep = false;
                on[i] = keep;
            }
            return on;
        }

        private static bool Inside(Aabb b, Vector3 p, float grow)
            => p.X >= b.Position.X - grow && p.X <= b.End.X + grow && p.Y >= b.Position.Y - grow && p.Y <= b.End.Y + grow &&
               p.Z >= b.Position.Z - grow && p.Z <= b.End.Z + grow;

        private bool RidesOrFollowsTail(PartDef p)
        {
            if (p.Bone is not null && _bones.TryGetValue(p.Bone, out var fb) && fb.Role == BoneRole.Tail) return true;
            return p.Rides is not null && BodyRules.TryParseJoint(p.Rides, out var bone, out _) &&
                   _bones.TryGetValue(bone, out var rb) && rb.Role == BoneRole.Tail;
        }

        /// <summary>
        /// The MASS shapes for a cell and their fused field. Joins (spec 3.3) come from each Union MASS part's
        /// join and from every pair inside a JoinGroup (API decision 3); a pair is declared once, first
        /// declaration wins, and a join naming a DETAIL part is not a field join (that part is not in F). A
        /// Subtract part's join names the part it carves and supplies k_s; it never enters the smin term.
        /// </summary>
        public FusedField BuildField(float cell, bool excludeTail, char level)
            => BuildField(cell, excludeTail, level, out _, out _, out _, out _, out _);

        /// <summary>
        /// As above. <paramref name="level"/> is the mask letter being meshed (D175; F2c): a MASS or subtract part whose
        /// <c>lods</c> leaves it out never enters the field at that level, so a narrow cut is real where its level can
        /// resolve it and absent, bit for bit, where it cannot (T94: a subtract masked out of LOD1 leaves LOD1 equal to
        /// the uncut piece's). The classification above is per recipe and does not move (P4).
        /// </summary>
        private FusedField BuildField(float cell, bool excludeTail, char level, out BodyGeometry.Shape?[] shapes,
                                      out List<int> unionParts, out Dictionary<(int, int), float> joinK, out float kmaxOut,
                                      out FusedField aoField)
        {
            var parts = _r.Parts;
            shapes = new BodyGeometry.Shape?[parts.Length];
            unionParts = new List<int>();
            var subParts = new List<int>();
            for (var i = 0; i < parts.Length; i++)
            {
                if (_class[i] != PartClass.Mass) continue;
                if (!BodyRules.MeshedAt(parts[i], level)) continue;
                if (excludeTail && RidesOrFollowsTail(parts[i])) continue;
                shapes[i] = _baker.Bake(parts[i], cell, false);
                (parts[i].Op == PartOp.Subtract ? subParts : unionParts).Add(i);
            }
            var slot = new Dictionary<int, int>();
            for (var s = 0; s < unionParts.Count; s++) slot[unionParts[s]] = s;

            var joins = new List<(int, int, float)>();
            var declared = new Dictionary<(int, int), float>();
            joinK = declared;
            var kmax = 0f;
            void Declare(int a, int b, float k)
            {
                if (a == b) return;
                var key = a < b ? (a, b) : (b, a);
                if (declared.ContainsKey(key)) return;
                declared[key] = k;
                joins.Add((slot[a], slot[b], k));
                kmax = Math.Max(kmax, k);
            }
            foreach (var i in unionParts)
            {
                var jp = parts[i].JoinPart;
                if (jp is null || !_partIndex.TryGetValue(jp, out var j) || !slot.ContainsKey(j)) continue;
                Declare(i, j, parts[i].JoinK);
            }
            foreach (var g in _r.JoinGroups)
            {
                var members = g.Parts.Where(id => _partIndex.TryGetValue(id, out var ix) && slot.ContainsKey(ix))
                                     .Select(id => _partIndex[id]).ToArray();
                for (var a = 0; a < members.Length; a++)
                    for (var b = a + 1; b < members.Length; b++)
                        Declare(members[a], members[b], g.K);
            }
            var subK = new float[subParts.Count];
            for (var s = 0; s < subParts.Count; s++)
            {
                subK[s] = parts[subParts[s]].JoinK;
                kmax = Math.Max(kmax, subK[s]);
            }
            kmaxOut = kmax;
            var grow = 3f * cell + 1.5f * kmax;
            var sh = shapes;
            var u = unionParts.Select(i => sh[i]!).ToArray();
            var sb = subParts.Select(i => sh[i]!).ToArray();
            var jn = joins.ToArray();
            aoField = new FusedField(u, sb, subK, jn, Math.Max(grow, AoCullMargin), _cfg.Mesher.Sentinel);
            return new FusedField(u, sb, subK, jn, grow, _cfg.Mesher.Sentinel);
        }

        private int Budget(int lod)
        {
            var b = _cfg.Mesher.VertBudget;
            return lod switch { 0 => _r.VisualSize >= 3f ? b.Lod0Boss : b.Lod0, 1 => b.Lod1, _ => b.Lod2 };
        }

        /// <summary>
        /// The grids a LOD tries (spec 3.1): LOD0 gridLod[0] then each gridFallback while over budget; LOD1 and
        /// LOD2 their one grid. A grid N means N cells along THIS body's tight MASS extent (Cell), so a count is
        /// only meaningful against the extent it was tuned on.
        ///
        /// Why the shipped numbers are what they are (gate-W1 E1, 2026-09-23; creature-bodies.json mesher._gridLod
        /// carries the same derivation). Spec 2.4's [88,44,22] / [80,72,64,56] were tuned on the prototype, which
        /// took the extent from LOOSE part bounds: golem_stone 1.4494 plan units against the 1.0827 measured here,
        /// so at the same N this mesher's cell was 1.34x finer, golem_stone rejected four LOD0 grids (~140 ms of a
        /// ~300 ms build) and still missed 12,000. Fidelity is held in absolute terms: under spec 3.1's own loop the
        /// prototype golem's LOD0 was kept at grid 72 (15,067 v at 88, 12,760 at 80, 10,481 at 72, spec 8's "grid
        /// 72" build line), cell 1.4494 / 72 = 0.02013; on the tight extent that cell is 1.0827 / 0.02013 = 53.8
        /// cells. At 54 golem_stone is 297 vertices over (Appendix A's six capplates, absent from the prototype, are
        /// 2,181 of its LOD0 vertices), and this loop would then keep 53 anyway, so gridLod[0] = 53 (cell 0.02043,
        /// 1.5% coarser than the prototype's), which golem_stone and wolf_grey take first time. The fallbacks keep
        /// the spec's ladder ratios (0.91/0.82/0.73/0.64 of gridLod[0]). gridLod[1] = 24 and [2] = 11 are the finest
        /// at which every probe body meets 3,500 / 1,200 (flame_probe binds both).
        /// </summary>
        private int[] Grids(int lod)
        {
            var m = _cfg.Mesher;
            return lod == 0 ? new[] { m.GridLod[0] }.Concat(m.GridFallback).ToArray() : new[] { m.GridLod[lod] };
        }

        public BodyArrays Run(int lod, out MeshReport report)
        {
            var detailOn = DetailAt(lod);
            var ringScale = lod == 0 ? 1f : _cfg.Mesher.Lod1RingScale;
            var budget = Budget(lod);
            // Piece mode (spec 5.2 item 2) skips the budget loop: one attempt at the given cell, kept whatever its
            // count, because a piece meshed at any other cell would leave the lattice it shares with its body.
            var grids = _r.PieceCells is null ? Grids(lod) : new[] { PieceGrid(lod) };

            // Spec 3.1's loop - build, and while over budget rebuild at the next fallback - needs only each
            // attempt's vertex COUNT to choose, and the count is known exactly before the expensive half of a
            // build (one vertex per sign-changing cell; the DETAIL vertices its kept triangles use). So an
            // attempt that is over budget and not the last stops there; the grid chosen, and so the output, is
            // exactly the literal loop's. Measured on golem_stone: 843 ms for five full LOD0 builds, most of the
            // spec 8 budget, against about 90 ms for the one kept.
            Geo? geo = null;
            for (var i = 0; i < grids.Length; i++)
            {
                geo = Geometry(grids[i], CellAt(lod, grids[i]), lod, detailOn, ringScale, budget, finish: i == grids.Length - 1);
                if (!geo.Aborted) break;
            }
            // A one-level variant (F2c) has no row in mesher.vertBudget, whose three rows are a creature's LOD0-LOD2: its
            // budget is the people gates' (spec 13.1, AR2b's LodHBudgetTests), so the mesher prints no budget notice for it.
            if (geo!.P.Count > budget && _r.PieceLevels is null)
                geo.Notices.Add(_r.PieceCells is not null
                    ? $"{Tag}: LOD{lod} has {geo.P.Count} vertices in piece mode at cell {F(geo.Cell)}, over its budget {budget} (no fallback in piece mode, spec 5.2)"
                    : lod == 0
                    ? $"{Tag}: LOD0 has {geo.P.Count} vertices at grid {geo.Grid}, over its budget {budget} after every fallback (spec 3.1)"
                    : $"{Tag}: LOD{lod} has {geo.P.Count} vertices, over its budget {budget} (spec 8)");
            return Assemble(geo, out report);
        }

        /// <summary>The grid the LOD0 budget loop keeps, found by the same counting passes Run uses (nothing is
        /// meshed), so MassField reads the field of exactly the surface LOD0 drew.</summary>
        public int KeptLod0Grid()
        {
            // Piece mode keeps its one grid by construction (spec 5.2 item 2); there is no loop to replay.
            if (_r.PieceCells is not null) return PieceGrid(0);
            var grids = Grids(0);
            var detailOn = DetailAt(0);
            var budget = Budget(0);
            for (var i = 0; i < grids.Length - 1; i++)
                if (!Geometry(grids[i], Cell(grids[i]), 0, detailOn, 1f, budget, finish: false, countOnly: true).Aborted)
                    return grids[i];
            return grids[^1];
        }

        // ---- geometry ------------------------------------------------------------------------------------

        /// <summary>
        /// One grid attempt. The counting half (the fill, the sign-changing cells, the DETAIL emit and interior
        /// cull) always runs; the meshing half (vertices, quads, Newton, normals, dominance, the fillet) runs only
        /// when the count is within <paramref name="budget"/> or <paramref name="finish"/> says this attempt is
        /// kept whatever its count. An attempt that stops early is marked Aborted and never reaches the output.
        /// <paramref name="countOnly"/> stops after the count whatever it is (the grid choice of MassField).
        /// <paramref name="cell"/> is the caller's (Cell(grid), or PieceCells[lod] in piece mode, CellAt);
        /// <paramref name="lod"/> picks the piece-mode lattice origin, and nothing else reads it here.
        /// </summary>
        private Geo Geometry(int grid, float cell, int lod, bool[] detailOn, float ringScale, int budget, bool finish, bool countOnly = false)
        {
            var field = BuildField(cell, false, Letter(lod), out var shapes, out var unionParts, out var joinK, out var kmax, out var aoField);
            var geo = new Geo { Grid = grid, Cell = cell, Field = field, AoField = aoField, Shapes = shapes, JoinK = joinK, Kmax = kmax };
            // A lattice origin is reported even when no MASS part samples a grid: it is the lattice this recipe was
            // asked to sit on, which is what a caller comparing lattices (OneLatticePerBuild) asks about.
            Vector3? lattice = _r.PieceCells is not null && _r.PieceOrigins is { } origins ? origins[lod] : null;
            if (lattice is { } latticeOrigin) geo.GridOrigin = latticeOrigin;
            // The MASS parts this level meshes: a part masked out of the level (D175) is not one of them, so the report and
            // the stats name what the field actually held. With no mask this is every MASS part, as before.
            var letter = Letter(lod);
            geo.MassParts = Enumerable.Range(0, _r.Parts.Length)
                .Where(i => _class[i] == PartClass.Mass && BodyRules.MeshedAt(_r.Parts[i], letter)).ToList();
            foreach (var i in geo.MassParts)
                if (shapes[i] is { } s) geo.Notices.AddRange(s.Notices);

            // DETAIL only adds vertices, so a MASS count already over budget decides a non-final attempt by
            // itself: the fill stops as soon as its running count passes the budget, and the DETAIL emit is
            // skipped. Neither can change which grid the loop keeps.
            var gridState = unionParts.Count > 0 ? Fill(geo, unionParts, cell, lattice, finish ? int.MaxValue : budget) : null;
            var massCount = gridState?.Mixed ?? 0;
            if (!finish && massCount > budget)
            {
                geo.Aborted = true;
                return geo;
            }

            // Each DETAIL part is baked, emitted and cull-tested on its own (BoneSplines and shapes are immutable
            // after construction), so the parts run in parallel into their own slots and are then taken in
            // recipe order: the notices, the part list and the vertex numbering never see thread order.
            var detailIdx = Enumerable.Range(0, _r.Parts.Length).Where(i => detailOn[i]).ToArray();
            var prepared = new DetailPrep[detailIdx.Length];
            Parallel.For(0, detailIdx.Length, _par, j =>
            {
                var i = detailIdx[j];
                var shape = _baker.Bake(_r.Parts[i], cell, true, _floors);
                shapes[i] = shape;
                prepared[j] = PrepareDetail(geo, i, cell, ringScale);
            });
            if (_r.Symmetric) MirrorCulls(prepared);
            for (var j = 0; j < detailIdx.Length; j++)
            {
                geo.Notices.AddRange(shapes[detailIdx[j]]!.Notices);
                geo.DetailParts.Add(detailIdx[j]);
            }
            var total = massCount + prepared.Sum(d => d.KeptVertices);
            if (countOnly || (!finish && total > budget))
            {
                geo.Aborted = total > budget;
                return geo;
            }

            if (gridState is not null)
                SurfaceNets(geo, gridState, unionParts, cell);
            geo.MassCount = geo.P.Count;
            foreach (var d in prepared)
                Detail(geo, d, cell);
            if (geo.P.Count != total)
                throw new InvalidOperationException($"{Tag}: counted {total} vertices at grid {grid} but meshed {geo.P.Count}");
            return geo;
        }

        /// <summary>The sampled field on the grid of spec 3.4.</summary>
        private sealed class GridState
        {
            public Vector3 Lo;
            public float Z0;
            /// <summary>Piece mode's lattice index of grid point 0 per axis (spec 5.2 item 2): point x sits at
            /// Lo.X + (x + Ox) * cell, so its position is computed exactly as the body's own lattice computes
            /// lattice point (x + Ox) from the same origin, bit for bit. Zero outside piece mode, where the
            /// expressions reduce to today's term for term.</summary>
            public int Ox, Oy, Oz;
            public int Nx, Ny, Nz;
            public required float[] Vals;
            /// <summary>Sign-changing cells counted; a lower bound when the fill stopped early (Fill).</summary>
            public int Mixed;
        }

        /// <summary>
        /// Spec 3.4. The grid spans the MASS union bounds padded by 3·cell + kmax, with its z-extent symmetric
        /// about 0 (Zh = ceil(max|z| / cell)·cell, nz = 2·Zh/cell + 1), so a mirror-symmetric field meshes to a
        /// mirror-symmetric surface whatever the body's extent; no flag decides it. The fill is a narrow band
        /// in 4³ blocks, Parallel.For over z-blocks writing disjoint points. Vertices are one per sign-changing
        /// cell at the mean of its edge crossings, numbered sequentially in z, y, x order; quads come from each
        /// sign-changing +x/+y/+z grid edge in the same order. Newton refine and gradient normals are per
        /// vertex and independent; every triangle is then flipped to agree with its summed vertex normals.
        /// </summary>
        private GridState Fill(Geo geo, List<int> unionParts, float cell, Vector3? lattice, int stopAbove)
        {
            var field = geo.Field;
            var pad = 3f * cell + geo.Kmax;
            var mb = BoundsOf(unionParts.SelectMany(i => Corners(geo.Shapes[i]!.Bounds)));
            var lo = mb.Position - new Vector3(pad, pad, pad);
            var hi = mb.End + new Vector3(pad, pad, pad);
            int nx, ny, nz, ox = 0, oy = 0, oz = 0;
            float z0;
            if (lattice is { } o)
            {
                // Piece mode with a lattice origin (spec 5.2 item 2): the padded bounds snapped OUTWARD onto the
                // lattice O + k * cell, so this recipe is sampled at exactly the body's lattice points wherever its
                // own bounds lie (a pauldron or a crest outside the body's bounds included), never on a grid of its
                // own. Lo and Z0 become the origin itself and the integer offsets carry the snap, so a point's
                // position is O + (k) * cell computed exactly as the body computes it. The z-symmetric centring of
                // the path below is not needed here: a body's lattice origin is its own grid's bottom, -n * cell,
                // so the lattice's z points are whole multiples of the cell and already symmetric about z = 0.
                ox = LatticeFloor(lo.X - o.X, cell);
                oy = LatticeFloor(lo.Y - o.Y, cell);
                oz = LatticeFloor(lo.Z - o.Z, cell);
                nx = LatticeCeil(hi.X - o.X, cell) - ox + 1;
                ny = LatticeCeil(hi.Y - o.Y, cell) - oy + 1;
                nz = LatticeCeil(hi.Z - o.Z, cell) - oz + 1;
                lo = new Vector3(o.X, o.Y, o.Z);
                z0 = o.Z;
                geo.GridOrigin = o;
            }
            else
            {
                nx = (int)Math.Ceiling((hi.X - lo.X) / cell) + 1;
                ny = (int)Math.Ceiling((hi.Y - lo.Y) / cell) + 1;
                var zAbs = Math.Max(Math.Abs(lo.Z), Math.Abs(hi.Z));
                var nzHalf = (int)Math.Ceiling(zAbs / cell);
                nz = 2 * nzHalf + 1;
                z0 = -nzHalf * cell;
                // MeshReport.GridOrigin: this grid's point (0, 0, 0), which is where a piece of this body must
                // anchor its lattice (spec 5.2 items 3 and 5). Reading lo.Z here would be off the lattice by the
                // z-centring's snap.
                geo.GridOrigin = new Vector3(lo.X, lo.Y, z0);
            }
            Vector3 Pt(int x, int y, int z) => new(lo.X + (x + ox) * cell, lo.Y + (y + oy) * cell, z0 + (z + oz) * cell);

            var vals = new float[(long)nx * ny * nz];
            int Ix(int x, int y, int z) => x + nx * (y + ny * z);

            // Narrow band. A 4-point block spans 3 cells, but the half diagonal is taken over 4 cells: the
            // larger bound only widens the band, and the 1.5 factor is the spec's margin for fields (IQ bounds,
            // smin) that are only approximately 1-Lipschitz.
            var halfDiag = 2f * MathF.Sqrt(3f) * cell;
            var band = 1.5f * halfDiag + cell;
            var bx = (nx + 3) / 4; var by = (ny + 3) / 4; var bz = (nz + 3) / 4;
            var count = field.UnionCount;

            // The MASS vertex count (one per cell whose eight corners do not all share a sign) is taken slab by
            // slab as the fill goes: a z-block counts the cell layers between its own point layers as soon as it
            // is filled, and the one layer it shares with the next block is counted after the loop. The running
            // total is a lower bound on the final count, so once it passes stopAbove the attempt is over budget
            // whatever the unfilled blocks hold, and the loop stops; the kept grid, and so every output, is the
            // one the full count would pick (spec 3.1). Thread timing only decides how much work is skipped.
            var running = 0;
            var stopped = false;
            Parallel.For(0, bz, _par, (kz, state) =>
            {
                if (state.ShouldExitCurrentIteration) return;
                var d = new float[Math.Max(1, count)];
                var zA = kz * 4; var zB = Math.Min(zA + 4, nz);
                for (var ky = 0; ky < by; ky++)
                {
                    var yA = ky * 4; var yB = Math.Min(yA + 4, ny);
                    for (var kx = 0; kx < bx; kx++)
                    {
                        var xA = kx * 4; var xB = Math.Min(xA + 4, nx);
                        var centre = new Vector3(lo.X + (xA + xB - 1 + 2 * ox) * 0.5f * cell, lo.Y + (yA + yB - 1 + 2 * oy) * 0.5f * cell,
                                                 z0 + (zA + zB - 1 + 2 * oz) * 0.5f * cell);
                        var fc = field.Eval(centre, d);
                        var fine = Math.Abs(fc) < band;
                        for (var z = zA; z < zB; z++)
                            for (var y = yA; y < yB; y++)
                                for (var x = xA; x < xB; x++)
                                    vals[Ix(x, y, z)] = fine ? field.Eval(Pt(x, y, z), d) : fc;
                    }
                }
                var n = 0;
                for (var z = zA; z + 1 < zB; z++) n += MixedInLayer(vals, nx, ny, z);
                if (Interlocked.Add(ref running, n) > stopAbove)
                {
                    Volatile.Write(ref stopped, true);
                    state.Stop();
                }
            });
            if (!stopped)
            {
                var shared = new int[bz];
                Parallel.For(0, bz, _par, kz =>
                {
                    var z = Math.Min(kz * 4 + 4, nz) - 1;
                    if (z + 1 < nz) shared[kz] = MixedInLayer(vals, nx, ny, z);
                });
                running += shared.Sum();
            }
            return new GridState { Lo = lo, Z0 = z0, Ox = ox, Oy = oy, Oz = oz, Nx = nx, Ny = ny, Nz = nz, Vals = vals, Mixed = running };
        }

        /// <summary>The lattice index at or below <paramref name="offset"/> / <paramref name="cell"/> (spec 5.2 item
        /// 2's floor). In double, so a value a rounding error under a whole index still floors to the index below
        /// and the grid only grows by a cell; it never starts inside the padded bounds.</summary>
        private static int LatticeFloor(float offset, float cell) => (int)Math.Floor((double)offset / cell);

        /// <summary>The lattice index at or above <paramref name="offset"/> / <paramref name="cell"/>: the padded
        /// maximum snapped outward the same way.</summary>
        private static int LatticeCeil(float offset, float cell) => (int)Math.Ceiling((double)offset / cell);

        /// <summary>The sign-changing cells between point layers z and z + 1 (spec 3.4: one vertex each).</summary>
        private static int MixedInLayer(float[] vals, int nx, int ny, int z)
        {
            var n = 0;
            for (var y = 0; y < ny - 1; y++)
                for (var x = 0; x < nx - 1; x++)
                {
                    var inside = 0;
                    for (var k = 0; k < 8; k++)
                        if (vals[(x + (k & 1)) + nx * ((y + ((k >> 1) & 1)) + ny * (z + ((k >> 2) & 1)))] < 0f) inside++;
                    if (inside is > 0 and < 8) n++;
                }
            return n;
        }

        private void SurfaceNets(Geo geo, GridState g, List<int> unionParts, float cell)
        {
            var field = geo.Field;
            var lo = g.Lo; var z0 = g.Z0;
            int ox = g.Ox, oy = g.Oy, oz = g.Oz;
            int nx = g.Nx, ny = g.Ny, nz = g.Nz;
            var vals = g.Vals;
            var count = field.UnionCount;
            // The same lattice expression as Fill's (see GridState.Ox): with zero offsets it is today's term for term.
            Vector3 Pt(int x, int y, int z) => new(lo.X + (x + ox) * cell, lo.Y + (y + oy) * cell, z0 + (z + oz) * cell);
            int Ix(int x, int y, int z) => x + nx * (y + ny * z);

            // Vertices: positions per z-slab in parallel, numbered sequentially after, in z, y, x order.
            var cx = nx - 1; var cy = ny - 1; var cz = nz - 1;
            var cellVert = new int[(long)cx * cy * cz];
            Array.Fill(cellVert, -1);
            var slabs = new List<(int Cell, Vector3 P)>[cz];
            Parallel.For(0, cz, _par, z =>
            {
                var list = new List<(int, Vector3)>();
                Span<float> c = stackalloc float[8];
                for (var y = 0; y < cy; y++)
                    for (var x = 0; x < cx; x++)
                    {
                        var mask = 0;
                        for (var k = 0; k < 8; k++)
                        {
                            c[k] = vals[Ix(x + (k & 1), y + ((k >> 1) & 1), z + ((k >> 2) & 1))];
                            if (c[k] < 0f) mask |= 1 << k;
                        }
                        if (mask == 0 || mask == 255) continue;
                        var sum = Vector3.Zero; var n = 0;
                        for (var a = 0; a < 8; a++)
                            for (var bit = 1; bit <= 4; bit <<= 1)
                            {
                                if ((a & bit) != 0) continue;
                                var b = a | bit;
                                if (((mask >> a) & 1) == ((mask >> b) & 1)) continue;
                                var t = c[a] / (c[a] - c[b]);
                                var pa = new Vector3(a & 1, (a >> 1) & 1, (a >> 2) & 1);
                                var pb = new Vector3(b & 1, (b >> 1) & 1, (b >> 2) & 1);
                                sum += pa + (pb - pa) * t;
                                n++;
                            }
                        var local = sum / n;
                        list.Add((x + cx * (y + cy * z), Pt(x, y, z) + local * cell));
                    }
                slabs[z] = list;
            });
            var positions = geo.P;
            // FW1: with SharpDeg set, each vertex remembers its cell, so the refine below can rebuild the cell's crossings
            // and place a feature vertex (FeatureVertex); null keeps today's loop and allocates nothing more.
            var sharp = _r.SharpDeg;
            var vertexCell = sharp is null ? null : new List<int>();
            foreach (var slab in slabs)
                foreach (var (ci, p) in slab)
                {
                    cellVert[ci] = positions.Count;
                    positions.Add(p);
                    vertexCell?.Add(ci);
                }
            int CV(int x, int y, int z) => cellVert[x + cx * (y + cy * z)];

            // Quads from sign-changing grid edges, fixed order: points in z, y, x; edges x, y, z.
            var raw = new List<int>();
            void Quad(int a, int b, int c2, int d2, bool flip)
            {
                if (a < 0 || b < 0 || c2 < 0 || d2 < 0) return;
                if (flip) { raw.Add(a); raw.Add(c2); raw.Add(b); raw.Add(a); raw.Add(d2); raw.Add(c2); }
                else { raw.Add(a); raw.Add(b); raw.Add(c2); raw.Add(a); raw.Add(c2); raw.Add(d2); }
            }
            for (var z = 0; z < nz; z++)
                for (var y = 0; y < ny; y++)
                    for (var x = 0; x < nx; x++)
                    {
                        var v0 = vals[Ix(x, y, z)] < 0f;
                        if (x + 1 < nx && y >= 1 && z >= 1 && y < cy && z < cz && v0 != vals[Ix(x + 1, y, z)] < 0f)
                            Quad(CV(x, y - 1, z - 1), CV(x, y, z - 1), CV(x, y, z), CV(x, y - 1, z), !v0);
                        if (y + 1 < ny && x >= 1 && z >= 1 && x < cx && z < cz && v0 != vals[Ix(x, y + 1, z)] < 0f)
                            Quad(CV(x - 1, y, z - 1), CV(x - 1, y, z), CV(x, y, z), CV(x, y, z - 1), !v0);
                        if (z + 1 < nz && x >= 1 && y >= 1 && x < cx && y < cy && v0 != vals[Ix(x, y, z + 1)] < 0f)
                            Quad(CV(x - 1, y - 1, z), CV(x, y - 1, z), CV(x, y, z), CV(x - 1, y, z), !v0);
                    }

            // Newton refine and gradient normals, one independent job per vertex.
            var steps = _cfg.Mesher.NewtonSteps;
            var maxStep = _cfg.Mesher.NewtonMaxCell * cell;
            var pArr = positions.ToArray();
            var nArr = new Vector3[pArr.Length];
            var part = new int[pArr.Length]; var second = new int[pArr.Length];
            var d1 = new float[pArr.Length]; var d2 = new float[pArr.Length];
            var unionIdx = unionParts.ToArray();
            var cosSharp = sharp is { } sharpDeg ? MathF.Cos(sharpDeg * MathF.PI / 180f) : 2f;
            var cellArr = vertexCell?.ToArray();
            Parallel.For(0, pArr.Length, _par, () => new float[Math.Max(1, count)], (v, _, d) =>
            {
                var p = pArr[v];
                // A feature vertex sits ON the corner its crossings' planes meet at, so Newton (which slides a vertex onto
                // the nearer face) must not move it; every other vertex refines exactly as before.
                var featured = cellArr is not null
                               && FeatureVertex(field, vals, cellArr[v], cx, cy, nx, ny, lo, z0, ox, oy, oz, cell, cosSharp, d, out p);
                if (!featured) p = pArr[v];
                for (var s = 0; s < (featured ? 0 : steps); s++)
                {
                    var f = field.Eval(p, d);
                    var g = field.Gradient(p, 0.25f * cell, d);
                    var g2 = g.LengthSquared();
                    if (!(g2 > 1e-20f)) break;
                    var delta = g * (f / g2);
                    if (!float.IsFinite(delta.X) || !float.IsFinite(delta.Y) || !float.IsFinite(delta.Z)) break;
                    var len = delta.Length();
                    if (len > maxStep) delta *= maxStep / len;
                    p -= delta;
                }
                pArr[v] = p;
                var grad = field.Gradient(p, 0.5f * cell, d);
                var gl = grad.Length();
                nArr[v] = gl > 1e-12f && float.IsFinite(gl) ? grad / gl : Vector3.Up;

                // Dominant and second union part (spec 3.7), read at the refined position.
                field.Eval(p, d);
                int a = -1, b = -1;
                for (var s = 0; s < unionIdx.Length; s++)
                {
                    if (float.IsPositiveInfinity(d[s])) continue;
                    if (a < 0 || d[s] < d[a]) { b = a; a = s; }
                    else if (b < 0 || d[s] < d[b]) b = s;
                }
                if (a < 0)
                {
                    // Every part culled at a surface vertex cannot happen for a surface inside the grown bounds;
                    // if it ever does, the nearest part by its own distance still names the vertex.
                    var best = float.PositiveInfinity;
                    for (var s = 0; s < unionIdx.Length; s++)
                    {
                        var ds = geo.Shapes[unionIdx[s]]!.Distance(p);
                        if (a < 0 || ds < best) { a = s; best = ds; }
                    }
                    part[v] = unionIdx[a]; d1[v] = best; second[v] = -1; d2[v] = float.PositiveInfinity;
                }
                else
                {
                    part[v] = unionIdx[a]; d1[v] = d[a];
                    second[v] = b < 0 ? -1 : unionIdx[b]; d2[v] = b < 0 ? float.PositiveInfinity : d[b];
                }
                return d;
            }, _ => { });

            for (var t = 0; t < raw.Count; t += 3)
            {
                int a = raw[t], b = raw[t + 1], c2 = raw[t + 2];
                var ns = nArr[a] + nArr[b] + nArr[c2];
                var cr = (pArr[b] - pArr[a]).Cross(pArr[c2] - pArr[a]);
                if (cr.Dot(ns) < 0f) (b, c2) = (c2, b);
                geo.Solid.Add(a); geo.Solid.Add(b); geo.Solid.Add(c2);
            }
            positions.Clear();
            positions.AddRange(pArr);
            geo.N.AddRange(nArr);
            geo.Part.AddRange(part); geo.Second.AddRange(second);
            geo.D1.AddRange(d1); geo.D2.AddRange(d2);
        }

        /// <summary>
        /// FW1 (BodyRecipe.SharpDeg): the FEATURE vertex of one Surface Nets cell, or false to leave the cell its mass point
        /// (which Newton then refines as before). The cell's crossings are rebuilt from the same corner values and the same
        /// linear crossing rule as the vertex loop; each crossing takes the field's gradient there (a short step, 0.05 cell,
        /// so a crossing a little way from a corner reads its own face, not the corner's average). When two crossing normals
        /// differ by more than the switch's angle the cell straddles a crease or a corner, and the vertex is the point that
        /// best fits every crossing's tangent plane (the quadratic error function of Dual Contouring, Ju et al. 2002),
        /// solved about the mass point with the small eigenvalues of the normal matrix truncated (below 0.1 of the largest),
        /// so on a crease (two planes) it lies on the crease line nearest the mass point, and on a corner (three) at the
        /// corner. It is kept only if it stays inside the cell grown by a quarter cell (no fold-over into a neighbour's
        /// quad) and lies on the surface within a tenth of a cell (a thin wall whose two faces share a cell reads as two
        /// opposite normals and would solve to its midplane: that cell keeps its mass point). Pure per vertex: the same
        /// inputs give the same bits at any thread count.
        /// </summary>
        private static bool FeatureVertex(FusedField field, float[] vals, int ci, int cx, int cy, int nx, int ny, Vector3 lo, float z0,
                                          int ox, int oy, int oz, float cell, float cosSharp, Span<float> d, out Vector3 vertex)
        {
            vertex = default;
            var x = ci % cx;
            var y = (ci / cx) % cy;
            var z = ci / (cx * cy);
            var origin = new Vector3(lo.X + (x + ox) * cell, lo.Y + (y + oy) * cell, z0 + (z + oz) * cell);
            Span<float> c = stackalloc float[8];
            for (var k = 0; k < 8; k++)
                c[k] = vals[(x + (k & 1)) + nx * ((y + ((k >> 1) & 1)) + ny * (z + ((k >> 2) & 1)))];
            Span<Vector3> q = stackalloc Vector3[12];
            Span<Vector3> n = stackalloc Vector3[12];
            var m = 0;
            for (var a = 0; a < 8; a++)
                for (var bit = 1; bit <= 4; bit <<= 1)
                {
                    if ((a & bit) != 0) continue;
                    var b = a | bit;
                    if ((c[a] < 0f) == (c[b] < 0f)) continue;
                    var t = c[a] / (c[a] - c[b]);
                    var pa = new Vector3(a & 1, (a >> 1) & 1, (a >> 2) & 1);
                    var pb = new Vector3(b & 1, (b >> 1) & 1, (b >> 2) & 1);
                    var pt = origin + (pa + (pb - pa) * t) * cell;
                    var g = field.Gradient(pt, 0.05f * cell, d);
                    var gl = g.Length();
                    if (!(gl > 1e-12f) || !float.IsFinite(gl)) return false;
                    q[m] = pt;
                    n[m] = g / gl;
                    m++;
                }
            if (m < 2) return false;
            var spread = false;
            for (var i = 0; i < m && !spread; i++)
                for (var j = i + 1; j < m; j++)
                    if (n[i].Dot(n[j]) < cosSharp) { spread = true; break; }
            if (!spread) return false;

            // The normal matrix A = sum n n^T and the right side about the mass point, in double (a 3x3 eigen solve).
            var mass = Vector3.Zero;
            for (var i = 0; i < m; i++) mass += q[i];
            mass /= m;
            double a00 = 0, a01 = 0, a02 = 0, a11 = 0, a12 = 0, a22 = 0, r0 = 0, r1 = 0, r2 = 0;
            for (var i = 0; i < m; i++)
            {
                double nx0 = n[i].X, ny0 = n[i].Y, nz0 = n[i].Z;
                var off = nx0 * (q[i].X - mass.X) + ny0 * (q[i].Y - mass.Y) + nz0 * (q[i].Z - mass.Z);
                a00 += nx0 * nx0; a01 += nx0 * ny0; a02 += nx0 * nz0; a11 += ny0 * ny0; a12 += ny0 * nz0; a22 += nz0 * nz0;
                r0 += nx0 * off; r1 += ny0 * off; r2 += nz0 * off;
            }
            var (eig, vecs) = SymmetricEigen(a00, a01, a02, a11, a12, a22);
            var top = Math.Max(eig[0], Math.Max(eig[1], eig[2]));
            if (!(top > 1e-12)) return false;
            double sx = 0, sy = 0, sz = 0;
            for (var k = 0; k < 3; k++)
            {
                if (eig[k] < 0.1 * top) continue;
                var vx = vecs[0, k]; var vy = vecs[1, k]; var vz = vecs[2, k];
                var w = (vx * r0 + vy * r1 + vz * r2) / eig[k];
                sx += vx * w; sy += vy * w; sz += vz * w;
            }
            var candidate = new Vector3(mass.X + (float)sx, mass.Y + (float)sy, mass.Z + (float)sz);
            var slack = 0.25f * cell;
            var rel = candidate - origin;
            if (rel.X < -slack || rel.Y < -slack || rel.Z < -slack || rel.X > cell + slack || rel.Y > cell + slack || rel.Z > cell + slack)
                return false;
            var f = field.Eval(candidate, d);
            if (!(MathF.Abs(f) <= 0.1f * cell)) return false;
            vertex = candidate;
            return true;
        }

        /// <summary>The eigenvalues and unit eigenvectors (columns) of a symmetric 3x3 matrix by cyclic Jacobi rotations, a
        /// fixed number of sweeps (deterministic; a 3x3 converges long before the last).</summary>
        private static (double[] Values, double[,] Vectors) SymmetricEigen(double a00, double a01, double a02, double a11, double a12, double a22)
        {
            var a = new double[3, 3] { { a00, a01, a02 }, { a01, a11, a12 }, { a02, a12, a22 } };
            var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (var sweep = 0; sweep < 12; sweep++)
                for (var p = 0; p < 2; p++)
                    for (var r = p + 1; r < 3; r++)
                    {
                        if (Math.Abs(a[p, r]) < 1e-18) continue;
                        var theta = (a[r, r] - a[p, p]) / (2 * a[p, r]);
                        var t = theta == 0 ? 1.0 : Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        var cs = 1 / Math.Sqrt(t * t + 1);
                        var sn = t * cs;
                        for (var k = 0; k < 3; k++)
                        {
                            var akp = a[k, p]; var akr = a[k, r];
                            a[k, p] = cs * akp - sn * akr;
                            a[k, r] = sn * akp + cs * akr;
                        }
                        for (var k = 0; k < 3; k++)
                        {
                            var apk = a[p, k]; var ark = a[r, k];
                            a[p, k] = cs * apk - sn * ark;
                            a[r, k] = sn * apk + cs * ark;
                        }
                        for (var k = 0; k < 3; k++)
                        {
                            var vkp = v[k, p]; var vkr = v[k, r];
                            v[k, p] = cs * vkp - sn * vkr;
                            v[k, r] = sn * vkp + cs * vkr;
                        }
                    }
            return (new[] { a[0, 0], a[1, 1], a[2, 2] }, v);
        }

        /// <summary>One DETAIL part's emitted mesh, its F per vertex, and the triangles the interior cull keeps.</summary>
        private sealed class DetailPrep
        {
            public int Part;
            public required BodyGeometry.PartMesh Mesh;
            public required float[] F;
            public required List<int> Kept;
            public int KeptVertices;
        }

        private DetailPrep PrepareDetail(Geo geo, int pi, float cell, float ringScale)
        {
            var m = _cfg.Mesher;
            var shape = geo.Shapes[pi]!;
            // The recipe's switches (F2c): RingMax lifts the loft cap on a finer level, and the rest ride _sw. A recipe that
            // sets none passes today's ring cap and EmitSwitches.Default, which every emitter reads as today.
            var mesh = shape.Emit(cell, m.RingVerts.Min, _r.RingMax ?? m.RingVerts.Max, ringScale, _sw);
            var field = geo.Field;
            var nv = mesh.Positions.Count;
            var f = new float[nv];
            var count = field.UnionCount;
            var hasMass = count > 0;
            Parallel.For(0, nv, _par, () => new float[Math.Max(1, count)], (v, _, d) =>
            {
                f[v] = hasMass ? field.Eval(mesh.Positions[v], d) : field.Sentinel;
                return d;
            }, _ => { });

            var cull = -m.CullInsideMass;
            var kept = new List<int>();
            var used = new bool[nv];
            var idx = mesh.Indices;
            for (var t = 0; t + 2 < idx.Count; t += 3)
            {
                int a = idx[t], b = idx[t + 1], c = idx[t + 2];
                if (hasMass && f[a] < cull && f[b] < cull && f[c] < cull) continue;
                kept.Add(a); kept.Add(b); kept.Add(c);
                used[a] = used[b] = used[c] = true;
            }
            return new DetailPrep { Part = pi, Mesh = mesh, F = f, Kept = kept, KeptVertices = used.Count(u => u) };
        }

        /// <summary>
        /// Spec 9.1: a recipe the resolver marks Symmetric meshes mirror-symmetric. The interior cull of spec 3.5
        /// decides per triangle, and an emitter's quads are split along one index-space diagonal: a mirrored part's
        /// rings run the other way round (BodyGeometry.Orient), so its diagonals are the mirror of the other one's,
        /// and so are a midline part's two halves. The same all-deep test then keeps a different vertex set on each
        /// side (beetle_brown kept 44 LOD0 vertices, all inside the body, with no mirror twin). For every DETAIL
        /// pair (id, BodyRules.MirrorId(id)) and every midline DETAIL part (paired with itself), culled triangles
        /// are restored until each kept vertex's mirror twin is kept too. A restored triangle has all three
        /// vertices deeper than cullInsideMass, so the visible surface does not change; only interior vertices are
        /// added. Runs in recipe order on one thread, before the vertex count the budget loop reads.
        /// </summary>
        private void MirrorCulls(DetailPrep[] prepared)
        {
            var byId = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var j = 0; j < prepared.Length; j++) byId[_r.Parts[prepared[j].Part].Id] = j;
            var twinned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in byId.Keys)
            {
                var m = BodyRules.MirrorId(id);
                if (m != id) twinned.Add(m);
            }
            for (var j = 0; j < prepared.Length; j++)
            {
                var id = _r.Parts[prepared[j].Part].Id;
                var m = BodyRules.MirrorId(id);
                if (m != id)
                {
                    if (byId.TryGetValue(m, out var k)) MirrorClose(prepared[j], prepared[k]);
                }
                else if (!twinned.Contains(id)) MirrorClose(prepared[j], prepared[j]);
            }
        }

        private static void MirrorClose(DetailPrep a, DetailPrep b)
        {
            const float Tol = 1e-4f;   // plan units; twin positions agree to float noise, ring spacing is far wider
            static (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / Tol), (int)MathF.Floor(p.Y / Tol), (int)MathF.Floor(p.Z / Tol));
            var pa = a.Mesh.Positions; var pb = b.Mesh.Positions;
            var grid = new Dictionary<(int, int, int), List<int>>();
            for (var v = 0; v < pb.Count; v++)
            {
                var key = Key(pb[v]);
                if (!grid.TryGetValue(key, out var l)) grid[key] = l = new List<int>(1);
                l.Add(v);
            }
            // twin[v] = the vertex of b at mirror(pa[v]), nearest within Tol, or -1.
            var twin = new int[pa.Count];
            for (var v = 0; v < pa.Count; v++)
            {
                var q = new Vector3(pa[v].X, pa[v].Y, -pa[v].Z);
                var (kx, ky, kz) = Key(q);
                var best = -1; var bestD = Tol;
                for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                for (var dz = -1; dz <= 1; dz++)
                    if (grid.TryGetValue((kx + dx, ky + dy, kz + dz), out var l))
                        foreach (var w in l)
                        {
                            var d = (pb[w] - q).Length();
                            if (d <= bestD) { bestD = d; best = w; }
                        }
                twin[v] = best;
            }
            var (ka, ua, inA) = KeptState(a);
            var (kb, ub, inB) = b == a ? (ka, ua, inA) : KeptState(b);
            // An unused vertex whose twin is used gets ONE culled triangle back: the one around it that brings in the
            // fewest other unused vertices (ties: emission order). Across a mirrored quad the kept neighbour
            // triangle already uses the other two corners, so this is normally the vertex alone. Repeat until
            // nothing changes; only culled triangles are touched, so kept ones stay kept.
            bool Restore(bool[] keep, bool[] used, List<int>[] incident, List<int> idx, int v)
            {
                var best = -1; var bestNew = int.MaxValue;
                foreach (var t in incident[v])
                {
                    if (keep[t]) continue;
                    var fresh = 0;
                    for (var e = 0; e < 3; e++) { var u = idx[3 * t + e]; if (u != v && !used[u]) fresh++; }
                    if (fresh < bestNew) { bestNew = fresh; best = t; }
                }
                if (best < 0) return false;
                keep[best] = true;
                used[idx[3 * best]] = used[idx[3 * best + 1]] = used[idx[3 * best + 2]] = true;
                return true;
            }
            var changed = true;
            while (changed)
            {
                changed = false;
                for (var v = 0; v < pa.Count; v++)
                {
                    var w = twin[v];
                    if (w < 0 || ua[v] == ub[w]) continue;
                    changed |= ua[v] ? Restore(kb, ub, inB, b.Mesh.Indices, w) : Restore(ka, ua, inA, a.Mesh.Indices, v);
                }
            }
            Rebuild(a, ka, ua);
            if (b != a) Rebuild(b, kb, ub);
        }

        private static (bool[] Keep, bool[] Used, List<int>[] Incident) KeptState(DetailPrep d)
        {
            var idx = d.Mesh.Indices;
            var nt = idx.Count / 3;
            var keep = new bool[nt];
            var used = new bool[d.Mesh.Positions.Count];
            var incident = new List<int>[d.Mesh.Positions.Count];
            for (var v = 0; v < incident.Length; v++) incident[v] = new List<int>();
            for (var t = 0; t < nt; t++)
                for (var e = 0; e < 3; e++) incident[idx[3 * t + e]].Add(t);
            // Kept holds the kept triangles in emission order: walk both lists together.
            var kept = d.Kept;
            var ki = 0;
            for (var t = 0; t < nt && ki < kept.Count; t++)
                if (kept[ki] == idx[3 * t] && kept[ki + 1] == idx[3 * t + 1] && kept[ki + 2] == idx[3 * t + 2])
                {
                    keep[t] = true;
                    used[idx[3 * t]] = used[idx[3 * t + 1]] = used[idx[3 * t + 2]] = true;
                    ki += 3;
                }
            if (ki != kept.Count) throw new InvalidOperationException("MirrorCulls: the kept list is not in emission order");
            return (keep, used, incident);
        }

        private static void Rebuild(DetailPrep d, bool[] keep, bool[] used)
        {
            var idx = d.Mesh.Indices;
            d.Kept.Clear();
            for (var t = 0; t < keep.Length; t++)
                if (keep[t]) { d.Kept.Add(idx[3 * t]); d.Kept.Add(idx[3 * t + 1]); d.Kept.Add(idx[3 * t + 2]); }
            d.KeptVertices = used.Count(u => u);
        }

        /// <summary>
        /// Spec 3.5 for one DETAIL part: the emitter's closed mesh (already CCW-outward against the part's own
        /// gradient, W1b), the shading fillet toward ∇F within kb = max(joinK, fillet.minCells·cell) except on
        /// flat-shaded parts, the interior cull of triangles whose three vertices are all deeper than
        /// cullInsideMass inside the mass, and the root placement rule as a notice (Flame exempt). Vertices no
        /// kept triangle uses are compacted away.
        /// </summary>
        private void Detail(Geo geo, DetailPrep prep, float cell)
        {
            var m = _cfg.Mesher;
            var pi = prep.Part;
            var part = _r.Parts[pi];
            var shape = geo.Shapes[pi]!;
            var mesh = prep.Mesh;
            var field = geo.Field;
            var nv = mesh.Positions.Count;
            var f = prep.F;
            var normals = mesh.Normals.ToArray();
            var kb = Math.Max(part.JoinK, m.Fillet.MinCells * cell);
            var flat = mesh.Flat || shape.Flat;
            var count = field.UnionCount;
            var hasMass = count > 0;
            Parallel.For(0, nv, _par, () => new float[Math.Max(1, count)], (v, _, d) =>
            {
                var p = mesh.Positions[v];
                var af = Math.Abs(f[v]);
                if (!flat && hasMass && af < kb)
                {
                    var g = field.Gradient(p, 0.5f * cell, d);
                    var gl = g.Length();
                    if (gl > 1e-12f && float.IsFinite(gl))
                    {
                        var t = m.Fillet.NormalLean * (1f - af / kb) * (1f - af / kb);
                        var n = normals[v].Lerp(g / gl, t);
                        var nl = n.Length();
                        if (nl > 1e-6f) normals[v] = n / nl;
                    }
                }
                return d;
            }, _ => { });

            if (!_flame[pi] && hasMass && shape is BodyGeometry.LoftShape loft)
            {
                var root = loft.SectionAt(0f);
                var r0 = Math.Max(root.A, root.B);
                var fr = field.Eval(root.Center, new float[Math.Max(1, count)]);
                if (!(fr < -0.2f * r0))
                    geo.Notices.Add($"{Tag}: detail part '{part.Id}' root is not buried (F(root) = {F(fr)}, needs < {F(-0.2f * r0)}; spec 3.5)");
            }

            var remap = new int[nv];
            Array.Fill(remap, -1);
            var kept = prep.Kept;
            var target = _flame[pi] ? geo.Flame : geo.Solid;
            foreach (var v in kept)
            {
                if (remap[v] < 0)
                {
                    remap[v] = geo.P.Count;
                    geo.P.Add(mesh.Positions[v]);
                    geo.N.Add(normals[v]);
                    geo.Part.Add(pi); geo.Second.Add(-1);
                    geo.D1.Add(float.NaN); geo.D2.Add(float.NaN);
                    geo.DetailLocal.Add(mesh.Locals[v]);
                }
                target.Add(remap[v]);
            }
        }

        // ---- paint ---------------------------------------------------------------------------------------

        private readonly struct PaintCtx
        {
            public readonly PartDef Part;
            public readonly BodyGeometry.PartLocal Local;
            public readonly Vector3 P;
            public readonly Vector3 N;
            public readonly Aabb PartBounds;

            public PaintCtx(PartDef part, BodyGeometry.PartLocal local, Vector3 p, Vector3 n, Aabb bounds)
            { Part = part; Local = local; P = p; N = n; PartBounds = bounds; }
        }

        private float AxisValue(string axis, in PaintCtx c) => axis switch
        {
            "s" => c.Local.S,
            "v" => c.Local.V,
            "cos" => c.Local.CosTheta,
            "lx" or "local.x" => c.Local.L.X,
            "ly" or "local.y" => c.Local.L.Y,
            "lz" or "local.z" => c.Local.L.Z,
            "rYZ" => c.Local.RadialYZ,
            "y" => c.P.Y,
            "ny" => c.N.Y,
            "absZ" => Math.Abs(c.P.Z),
            _ => throw new InvalidOperationException($"part '{c.Part.Id}': unknown region axis '{axis}' (spec 2.4 when keys)"),
        };

        /// <summary>Spec 3.7's soft widths: regionSoftParam for s, v and cos (and ny, a cosine too); 0.06 for
        /// local coordinates; regionSoftCells·cell for y, absZ and rYZ. A rule's own authored soft replaces
        /// them all for that rule.</summary>
        private float AxisSoft(string axis, float cell, float ruleSoft)
        {
            if (ruleSoft > 0f) return ruleSoft;
            return axis switch
            {
                "s" or "v" or "cos" or "ny" => _cfg.Mesher.RegionSoftParam,
                "lx" or "ly" or "lz" or "local.x" or "local.y" or "local.z" => 0.06f,
                _ => _cfg.Mesher.RegionSoftCells * cell,
            };
        }

        /// <summary>Appendix A's band ranges: [0,1] on s and v, [−1,1] on local axes, the part's own extent on
        /// y. Cos and ny are cosines ([−1,1]); rYZ is a radial fraction ([0,1]); absZ runs from the midline to
        /// the part's own widest |z|.</summary>
        private static (float Lo, float Hi) DefaultRange(string axis, in PaintCtx c) => axis switch
        {
            "s" or "v" or "rYZ" => (0f, 1f),
            "y" => (c.PartBounds.Position.Y, c.PartBounds.End.Y),
            "absZ" => (0f, Math.Max(Math.Abs(c.PartBounds.Position.Z), Math.Abs(c.PartBounds.End.Z))),
            _ => (-1f, 1f),
        };

        private float When(RegionWhen? w, in PaintCtx c, float cell, float ruleSoft)
        {
            if (w is null) return 1f;
            if (w.PartGlob is not null && !Glob(w.PartGlob, c.Part.Id)) return 0f;
            var m = 1f;
            void Term((float, float)? iv, string axis, in PaintCtx cc)
            {
                if (iv is not { } r) return;
                m *= Member(AxisValue(axis, cc), r.Item1, r.Item2, AxisSoft(axis, cell, ruleSoft));
            }
            Term(w.S, "s", c); Term(w.V, "v", c); Term(w.CosTheta, "cos", c);
            Term(w.LocalX, "lx", c); Term(w.LocalY, "ly", c); Term(w.LocalZ, "lz", c);
            Term(w.LocalRadialYZ, "rYZ", c); Term(w.Y, "y", c); Term(w.Ny, "ny", c); Term(w.AbsZ, "absZ", c);
            return m;
        }

        internal static bool Glob(string pattern, string text)
        {
            int p = 0, t = 0, star = -1, mark = 0;
            while (t < text.Length)
            {
                if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == text[t])) { p++; t++; }
                else if (p < pattern.Length && pattern[p] == '*') { star = p++; mark = t; }
                else if (star >= 0) { p = star + 1; t = ++mark; }
                else return false;
            }
            while (p < pattern.Length && pattern[p] == '*') p++;
            return p == pattern.Length;
        }

        private Paint Blend(in Paint under, string key, float w, string partId)
        {
            if (!(w > 0f)) return under;
            var over = Paint.Of(Swatch(key, partId), key);
            var res = Paint.Lerp(under, over, Math.Min(w, 1f));
            res.Cover = w >= 0.5f ? key : under.Cover;
            return res;
        }

        /// <summary>Spec 3.7: the part swatch, then each rule in order - Set (lerp by the product of the soft
        /// memberships), Gradient (one rule, the whole ramp), Band (count periods over the axis range, the
        /// first duty of each painted, soft edges) and Crack (value noise seeded by the recipe hash).</summary>
        private Paint PaintPart(in PaintCtx c, float cell)
        {
            var part = c.Part;
            var paint = Paint.Of(Swatch(part.Swatch, part.Id), part.Swatch);
            foreach (var rule in part.Regions)
            {
                switch (rule.Kind)
                {
                    case RegionKind.Set:
                        paint = Blend(paint, rule.Swatch, When(rule.When, c, cell, rule.Soft), part.Id);
                        break;

                    case RegionKind.Gradient:
                    {
                        var stops = rule.Stops;
                        var axis = rule.When?.Axis
                            ?? throw new InvalidOperationException($"part '{part.Id}': a gradient needs an axis (App. A)");
                        if (stops is not { Length: > 0 })
                            throw new InvalidOperationException($"part '{part.Id}': a gradient needs stops (App. A)");
                        var x = AxisValue(axis, c);
                        var w = When(rule.When, c, cell, rule.Soft);
                        if (!(w > 0f) || float.IsNaN(x)) break;
                        Paint ramp; string cover;
                        if (x <= stops[0].At || stops.Length == 1)
                        { ramp = Paint.Of(Swatch(stops[0].Swatch, part.Id), stops[0].Swatch); cover = stops[0].Swatch; }
                        else if (x >= stops[^1].At)
                        { ramp = Paint.Of(Swatch(stops[^1].Swatch, part.Id), stops[^1].Swatch); cover = stops[^1].Swatch; }
                        else
                        {
                            var i = 0;
                            while (i + 1 < stops.Length - 1 && x > stops[i + 1].At) i++;
                            var t = SmoothStep(stops[i].At, stops[i + 1].At, x);
                            ramp = Paint.Lerp(Paint.Of(Swatch(stops[i].Swatch, part.Id), stops[i].Swatch),
                                              Paint.Of(Swatch(stops[i + 1].Swatch, part.Id), stops[i + 1].Swatch), t);
                            cover = t < 0.5f ? stops[i].Swatch : stops[i + 1].Swatch;
                        }
                        var res = Paint.Lerp(paint, ramp, Math.Min(w, 1f));
                        res.Cover = w >= 0.5f ? cover : paint.Cover;
                        paint = res;
                        break;
                    }

                    case RegionKind.Band:
                    {
                        var axis = rule.When?.Axis
                            ?? throw new InvalidOperationException($"part '{part.Id}': a band needs an axis (App. A)");
                        var x = AxisValue(axis, c);
                        var (lo, hi) = rule.When!.Range is { } rg ? (rg.Item1, rg.Item2) : DefaultRange(axis, c);
                        if (rule.Count <= 0 || !(hi > lo) || float.IsNaN(x)) break;
                        var period = (hi - lo) / rule.Count;
                        var duty = rule.Duty;
                        var painted = duty * period;
                        var soft = Math.Min(AxisSoft(axis, cell, rule.Soft), 0.5f * Math.Min(duty, 1f - duty) * period);
                        soft = Math.Max(soft, 0f);
                        var k = (int)Math.Floor((x - lo) / period);
                        var bw = 0f;
                        for (var j = k - 1; j <= k + 1; j++)
                        {
                            if (j < 0 || j >= rule.Count) continue;
                            var a = lo + j * period;
                            bw = Math.Max(bw, Member(x, a, a + painted, soft));
                        }
                        paint = Blend(paint, rule.Swatch, bw * When(rule.When, c, cell, rule.Soft), part.Id);
                        break;
                    }

                    case RegionKind.Crack:
                    {
                        var noise = ValueNoise3(c.P * rule.Freq, _r.Hash);
                        var cw = 1f - SmoothStep(0f, rule.Width, Math.Abs(noise - 0.5f));
                        paint = Blend(paint, rule.Swatch, cw * When(rule.When, c, cell, rule.Soft), part.Id);
                        break;
                    }
                }
            }
            return paint;
        }

        // ---- skin ----------------------------------------------------------------------------------------

        private int JointIndex(string id, string partId)
            => _joint.TryGetValue(id, out var j)
                ? j
                : throw new InvalidOperationException($"part '{partId}' rides joint '{id}', which the recipe's joint order does not hold (spec 5.1)");

        /// <summary>Spec 3.8: a loft that follows a bone splits across the bone's joints by its s; a part that
        /// rides a joint is rigid on it. A part with neither sits on the root.</summary>
        private void PartSkin(PartDef part, in BodyGeometry.PartLocal local, float scale, Span<float> acc)
        {
            if (part.Bone is not null && _bones.TryGetValue(part.Bone, out var bone) && bone.Joints.Length > 0)
            {
                Span<float> js = stackalloc float[bone.Joints.Length];
                for (var i = 0; i < js.Length; i++) js[i] = _baker.JointS(bone.Id, bone.Joints[i]);
                var (l, u, w) = LoftSplit(local.BoneS, js, _cfg.Mesher.SkinBlendS);
                acc[JointIndex(BodyRules.JointId(bone.Id, bone.Joints[l]), part.Id)] += scale * (1f - w);
                acc[JointIndex(BodyRules.JointId(bone.Id, bone.Joints[u]), part.Id)] += scale * w;
                return;
            }
            acc[part.Rides is null ? 0 : JointIndex(part.Rides, part.Id)] += scale;
        }

        /// <summary>Keep the top 4 influences and normalise (spec 3.8). Ordered by weight, then joint index, so
        /// equal weights resolve the same way every build.</summary>
        private static void TopFour(ReadOnlySpan<float> acc, Span<int> bones, Span<float> weights)
        {
            Span<int> best = stackalloc int[4] { -1, -1, -1, -1 };
            for (var j = 0; j < acc.Length; j++)
            {
                if (!(acc[j] > 0f)) continue;
                for (var s = 0; s < 4; s++)
                {
                    if (best[s] < 0 || acc[j] > acc[best[s]])
                    {
                        for (var t = 3; t > s; t--) best[t] = best[t - 1];
                        best[s] = j;
                        break;
                    }
                }
            }
            var sum = 0f;
            for (var s = 0; s < 4; s++) if (best[s] >= 0) sum += acc[best[s]];
            for (var s = 0; s < 4; s++)
            {
                if (best[s] >= 0 && sum > 0f) { bones[s] = best[s]; weights[s] = acc[best[s]] / sum; }
                else { bones[s] = 0; weights[s] = 0f; }
            }
            if (sum <= 0f) { bones[0] = 0; weights[0] = 1f; }
        }

        // ---- assembly ------------------------------------------------------------------------------------

        private BodyArrays Assemble(Geo geo, out MeshReport report)
        {
            var m = _cfg.Mesher;
            var sh = _cfg.Shading;
            var nv = geo.P.Count;
            var massCount = geo.MassCount;
            var cell = geo.Cell;
            var unit = _r.Unit;
            var cols = new Color[nv];
            var c0 = new byte[nv * 4];
            var c1 = new byte[nv * 4];
            var bones = new int[nv * 4];
            var weights = new float[nv * 4];
            var covers = new string[nv];
            var normals = geo.N.ToArray();
            var pos = geo.P.ToArray();
            var partArr = geo.Part.ToArray();
            var secondArr = geo.Second.ToArray();
            var d1 = geo.D1.ToArray(); var d2 = geo.D2.ToArray();
            var locals = geo.DetailLocal.ToArray();
            var shapes = geo.Shapes;
            var partLocal = new BodyGeometry.PartLocal[nv];   // MeshReport.PartLocal (F2c): filled below, slot per vertex

            var detailShapes = geo.DetailParts.Where(i => !_flame[i]).Select(i => shapes[i]!).ToArray();
            var detailBounds = detailShapes.Select(s => s.Bounds).ToArray();
            var field = geo.AoField;
            var count = field.UnionCount;
            var ao = m.Ao;
            var thinMax = sh.ThinRadiusMax;

            Parallel.For(0, nv, _par, () => (new float[Math.Max(1, count)], new float[_jointCount]), (v, _, st) =>
            {
                var (d, acc) = st;
                Array.Clear(acc);
                var pi = partArr[v];
                var part = _r.Parts[pi];
                var p = pos[v]; var n = normals[v];
                Paint paint;
                float thin = 0f;
                if (v < massCount)
                {
                    var shape = shapes[pi]!;
                    var la = shape.Local(p);
                    partLocal[v] = la;
                    paint = PaintPart(new PaintCtx(part, la, p, n, shape.Bounds), cell);
                    PartSkin(part, la, 1f, acc);
                    var sp = secondArr[v];
                    if (sp >= 0 && geo.JoinK.TryGetValue(pi < sp ? (pi, sp) : (sp, pi), out var k) && k > 0f)
                    {
                        // Spec 3.7 fillet blend: colour and material lerp toward the second part, and its skin is
                        // ADDED by the same w (spec 3.8), then normalised with the rest.
                        var w = 0.5f * Math.Clamp(1f - Math.Abs(d1[v] - d2[v]) / k, 0f, 1f);
                        if (w > 0f)
                        {
                            var second = shapes[sp]!;
                            var lb = second.Local(p);
                            var pb = PaintPart(new PaintCtx(_r.Parts[sp], lb, p, n, second.Bounds), cell);
                            var cover = paint.Cover;
                            paint = Paint.Lerp(paint, pb, w);
                            paint.Cover = cover;
                            PartSkin(_r.Parts[sp], lb, w, acc);
                        }
                    }
                }
                else
                {
                    var shape = shapes[pi]!;
                    var loc = locals[v - massCount];
                    partLocal[v] = loc;
                    paint = PaintPart(new PaintCtx(part, loc, p, n, shape.Bounds), cell);
                    PartSkin(part, loc, 1f, acc);
                    var rTiles = shape.MaxRadius * unit;
                    if (rTiles < thinMax && thinMax > 0f) thin = rTiles / thinMax;
                }
                covers[v] = paint.Cover;

                // AO (spec 3.7): taps along the normal into min(F_mass, F_detail), detail culled at +0.2 and MASS at
                // the AO field's margin (AoCullMargin, or the blend margin when that is wider).
                var a = 1f;
                if (!(v >= massCount && _flame[pi]))
                {
                    var occ = 0f; var decay = 1f;
                    for (var k = 1; k <= ao.Taps; k++)
                    {
                        var h = ao.H0 + ao.HSpan * k / ao.Taps;
                        var q = p + n * h;
                        var u = count > 0 ? field.Eval(q, d) : field.Sentinel;
                        for (var s = 0; s < detailShapes.Length; s++)
                            if (Inside(detailBounds[s], q, AoCullMargin)) u = Math.Min(u, detailShapes[s].Distance(q));
                        // A tap that NO part reaches (every part culled, so U is still the sentinel: no union part lowered
                        // it, a join needs both its parts and a subtract's smax cannot bring it down) is OPEN AIR (spec
                        // AD-97, the owner's variant A). p lies on the surface, so the nearest surface to q = p + n·h is
                        // never farther than h; with nothing nearer, U = h and the term (h - U) is exactly 0. That is
                        // also what a convex part reads from just inside its margin (its own surface, at h), so the
                        // term does not jump when a tap crosses the margin of the last part that reaches it. Read raw,
                        // the sentinel's (h - 1000)·decay^(k-1) swamped the sum: the vertex baked no AO at all, even
                        // where its first taps were occluded, and the margin's box faces drew straight-edged lit
                        // patches (slime_green's dome side at noon). The decay still advances past an open-air tap, so
                        // a tap beyond it that reaches a part again keeps its own weight.
                        occ += (u >= field.Sentinel ? 0f : h - u) * decay;
                        decay *= ao.Decay;
                    }
                    a = Math.Clamp(1f - ao.Gain * occ, 0f, 1f);
                }
                cols[v] = new Color(paint.Col.R, paint.Col.G, paint.Col.B, a);
                var o = v * 4;
                c0[o] = Unorm8(paint.Emit); c0[o + 1] = Unorm8(paint.Rough); c0[o + 2] = Unorm8(paint.Spec); c0[o + 3] = Unorm8(paint.Back);
                c1[o] = Unorm8(thin); c1[o + 1] = Unorm8(part.Sway); c1[o + 2] = Unorm8(part.PieceHash); c1[o + 3] = Unorm8(paint.Metal);
                TopFour(acc, bones.AsSpan(o, 4), weights.AsSpan(o, 4));
                return st;
            }, _ => { });

            // Dominant swatch and rim (spec 3.7, API decision 4).
            var tally = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (var v = 0; v < massCount; v++) tally[covers[v]] = tally.GetValueOrDefault(covers[v]) + 1;
            var dominant = "";
            var most = -1;
            foreach (var (key, c) in tally) if (c > most) { most = c; dominant = key; }
            float rim;
            if (float.IsFinite(_r.Rim)) rim = _r.Rim;
            else
            {
                var baseRim = dominant.Length > 0 && LinearLuma(_r.Palette[dominant].Srgb) < sh.DarkLuma ? sh.RimDark : sh.RimBase;
                rim = Math.Clamp(baseRim + _r.TierGlow, 0f, 1f);
            }

            var tiles = new Vector3[nv];
            for (var v = 0; v < nv; v++) tiles[v] = pos[v] * unit;

            var bounds = BoundsOf(tiles);
            var massBounds = BoundsOf(tiles.Take(massCount));
            var nonTailPts = Enumerable.Range(0, massCount).Where(v => !RidesOrFollowsTail(_r.Parts[partArr[v]])).Select(v => tiles[v]).ToList();
            // A body that is all tail has no non-tail mass; an empty box at the mass centre stays inside
            // MassBounds, which is the only promise the WhipOver clearance reads (spec 5.7.3).
            var nonTail = nonTailPts.Count > 0 ? BoundsOf(nonTailPts) : new Aabb(massBounds.GetCenter(), Vector3.Zero);
            var apexY = nv > 0 ? tiles.Max(t => t.Y) : 0f;
            var reach = nv > 0 ? tiles.Max(t => MathF.Sqrt(t.X * t.X + t.Z * t.Z)) : 0f;
            var support = nv > 0
                ? SupportSet(tiles, bones, weights, v => !(v >= massCount && _flame[partArr[v]]), _cfg.Animation.Death.SupportSamples)
                : [];

            var notices = new List<string>(_notices);
            notices.AddRange(geo.Notices.Distinct(StringComparer.Ordinal));
            var massParts = geo.MassParts.Count;
            var detailParts = geo.DetailParts.Count(i => !_flame[i]);
            var flameParts = geo.DetailParts.Count(i => _flame[i]);
            var stats = new BodyMeshStats(nv, (geo.Solid.Count + geo.Flame.Count) / 3, geo.Grid, massParts, detailParts, flameParts,
                                          _jointCount, 0f, _r.VisualSize > 0f ? apexY / _r.VisualSize : 0f,
                                          _r.HurtboxRadius > 0f ? reach / _r.HurtboxRadius : 0f, _r.Clamps.ToArray(), notices);

            report = new MeshReport
            {
                MassPartIds = geo.MassParts.Select(i => _r.Parts[i].Id).ToArray(),
                DetailPartIds = geo.DetailParts.Where(i => !_flame[i]).Select(i => _r.Parts[i].Id).ToArray(),
                FlamePartIds = geo.DetailParts.Where(i => _flame[i]).Select(i => _r.Parts[i].Id).ToArray(),
                MassVertexCount = massCount,
                VertexPart = partArr,
                VertexSecond = secondArr,
                VertexD1 = d1,
                VertexD2 = d2,
                Cell = cell,
                Grid = geo.Grid,
                GridOrigin = geo.GridOrigin,
                DominantSwatch = dominant,
                Joins = geo.JoinK.Keys.OrderBy(k => k.Item1).ThenBy(k => k.Item2).ToArray(),
                PartLocal = partLocal,
            };

            return new BodyArrays
            {
                Positions = tiles,
                Normals = normals,
                Colors = cols,
                Custom0 = c0,
                Custom1 = c1,
                Bones = bones,
                Weights = weights,
                IndicesCcw = geo.Solid.ToArray(),
                FlameIndicesCcw = geo.Flame.ToArray(),
                Version = LayoutVersion,
                Stats = stats,
                Rest = new BodyRestGeometry(apexY, bounds, massBounds, nonTail, support, rim),
            };
        }
    }
}

/// <summary>
/// The MISS body's mesh, written directly in C# so it needs no config and survives a missing
/// creature-bodies.json (spec 3.8, D19, D20): a magenta/black striped octahedron on a stalk.
/// </summary>
public static class BodyMissMesh
{
    private static readonly Color Magenta = new(1f, 0f, 1f, 1f);
    private static readonly Color Black = new(16f / 255f, 16f / 255f, 16f / 255f, 1f);

    /// <summary>
    /// Spec 3.8: an octahedron centred at (0, 0.55·VS, 0) with radius 0.30·VS; a six-sided stalk from the
    /// ground to 0.30·VS, radius 0.05·VS at the bottom and 0.04·VS at the top, closed at both ends. Every
    /// triangle owns its three vertices (flat-shaded), so each can be coloured by its own centroid:
    /// floor((cx + cy + cz) / (0.1·VS)) even is #FF00FF, odd is #101010, which makes the stripes crisp and
    /// diagonal. AO 1, every vertex weighted 1 to the root joint, CCW-outward.
    /// </summary>
    public static BodyArrays Build(float visualSize)
    {
        if (!(visualSize > 0f) || !float.IsFinite(visualSize))
            throw new ArgumentOutOfRangeException(nameof(visualSize), visualSize, "the MISS body needs a positive visual size");
        var vs = visualSize;
        var tris = new List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Out)>();

        var c = new Vector3(0f, 0.55f * vs, 0f);
        var rad = 0.30f * vs;
        foreach (var sx in new[] { 1f, -1f })
            foreach (var sy in new[] { 1f, -1f })
                foreach (var sz in new[] { 1f, -1f })
                    tris.Add((c + new Vector3(sx * rad, 0, 0), c + new Vector3(0, sy * rad, 0), c + new Vector3(0, 0, sz * rad),
                              new Vector3(sx, sy, sz)));

        var bottom = new Vector3[6];
        var top = new Vector3[6];
        for (var k = 0; k < 6; k++)
        {
            var a = k * Math.PI / 3.0;
            var ca = (float)Math.Cos(a); var sa = (float)Math.Sin(a);
            bottom[k] = new Vector3(0.05f * vs * ca, 0f, 0.05f * vs * sa);
            top[k] = new Vector3(0.04f * vs * ca, 0.30f * vs, 0.04f * vs * sa);
        }
        for (var k = 0; k < 6; k++)
        {
            var k1 = (k + 1) % 6;
            var mid = (bottom[k] + bottom[k1]) * 0.5f;
            var outward = new Vector3(mid.X, 0f, mid.Z);
            tris.Add((bottom[k], bottom[k1], top[k1], outward));
            tris.Add((bottom[k], top[k1], top[k], outward));
        }
        for (var k = 1; k < 5; k++)
        {
            tris.Add((bottom[0], bottom[k], bottom[k + 1], Vector3.Down));
            tris.Add((top[0], top[k], top[k + 1], Vector3.Up));
        }

        var n = tris.Count * 3;
        var pos = new Vector3[n];
        var nor = new Vector3[n];
        var col = new Color[n];
        var idx = new int[n];
        for (var t = 0; t < tris.Count; t++)
        {
            var (a, b, cc, o) = tris[t];
            var cr = (b - a).Cross(cc - a);
            if (cr.Dot(o) < 0f) { (b, cc) = (cc, b); cr = -cr; }
            var fn = cr.Normalized();
            var cen = (a + b + cc) / 3f;
            var band = (long)Math.Floor((cen.X + cen.Y + cen.Z) / (0.1f * vs));
            var colour = (band % 2 + 2) % 2 == 0 ? Magenta : Black;
            var v = t * 3;
            pos[v] = a; pos[v + 1] = b; pos[v + 2] = cc;
            for (var j = 0; j < 3; j++) { nor[v + j] = fn; col[v + j] = colour; idx[v + j] = v + j; }
        }

        var bones = new int[n * 4];
        var weights = new float[n * 4];
        for (var v = 0; v < n; v++) weights[v * 4] = 1f;
        var bounds = BodyMesher.BoundsOf(pos);
        var apex = c.Y + rad;
        return new BodyArrays
        {
            Positions = pos,
            Normals = nor,
            Colors = col,
            Custom0 = new byte[n * 4],
            Custom1 = new byte[n * 4],
            Bones = bones,
            Weights = weights,
            IndicesCcw = idx,
            FlameIndicesCcw = [],
            Version = BodyMesher.LayoutVersion,
            // No hurtbox reaches this call, so reach is reported as 0 ("not measured"); the MISS body is a
            // fixed marker and is never checked against the caps (D23).
            Stats = new BodyMeshStats(n, n / 3, 0, 0, 0, 0, 1, 0f, apex / vs, 0f, Array.Empty<string>(), Array.Empty<string>()),
            Rest = new BodyRestGeometry(apex, bounds, bounds, bounds,
                                        BodyMesher.SupportSet(pos, bones, weights, _ => true, BodyMesher.MissSupportCount), 0f),
        };
    }
}

/// <summary>
/// One LOD of a body as engine-free arrays (spec 3.8, layout Version 1). Colors.rgb is sRGB albedo 0..1 and
/// .a the AO; Custom0 is RGBA8 (emit, rough, spec, back) and Custom1 RGBA8 (thin radius / thinRadiusMax,
/// sway, pieceHash, metal), 4 bytes per vertex; Bones and Weights are 4 per vertex, indices into
/// <see cref="BodyRules.JointOrder"/>. IndicesCcw is surface 0 (solid); FlameIndicesCcw is surface 1 (parts
/// whose swatch is MatClass Flame, D37). BodyAssets reverses the winding once, to Godot's clockwise front faces.
/// The rim the build used is <c>Rest.Rim</c>.
/// </summary>
public sealed class BodyArrays
{
    public Vector3[] Positions = [];
    public Vector3[] Normals = [];
    public Color[] Colors = [];
    public byte[] Custom0 = [];
    public byte[] Custom1 = [];
    public int[] Bones = [];
    public float[] Weights = [];
    public int[] IndicesCcw = [];
    public int[] FlameIndicesCcw = [];
    public int Version;
    public required BodyMeshStats Stats;
    public required BodyRestGeometry Rest;

    /// <summary>
    /// The mesh hash of spec 4.4: FNV-1a 64 over the bits of every array, in the order Positions, Normals,
    /// Colors, Custom0, Custom1, Bones, Weights, IndicesCcw, FlameIndicesCcw. Exact for the same runtime and
    /// CPU class (D34). BodyDeterminismTests and the Headless probe's [bodyhash] line both print it, so it is
    /// one method rather than two loops that could hash in different orders. A float enters as its IEEE bit
    /// pattern and every 32-bit value as four bytes, least significant first; array lengths are not hashed
    /// (spec 4.4 names the bits of the arrays and nothing else).
    /// </summary>
    public ulong ComputeHash()
    {
        var h = 14695981039346656037UL;
        void Byte(byte b) { h ^= b; h *= 1099511628211UL; }
        void Int(int x) { Byte((byte)x); Byte((byte)(x >> 8)); Byte((byte)(x >> 16)); Byte((byte)(x >> 24)); }
        void Float(float f) => Int(BitConverter.SingleToInt32Bits(f));
        foreach (var v in Positions) { Float(v.X); Float(v.Y); Float(v.Z); }
        foreach (var v in Normals) { Float(v.X); Float(v.Y); Float(v.Z); }
        foreach (var c in Colors) { Float(c.R); Float(c.G); Float(c.B); Float(c.A); }
        foreach (var b in Custom0) Byte(b);
        foreach (var b in Custom1) Byte(b);
        foreach (var i in Bones) Int(i);
        foreach (var w in Weights) Float(w);
        foreach (var i in IndicesCcw) Int(i);
        foreach (var i in FlameIndicesCcw) Int(i);
        return h;
    }
}

/// <summary>A rest support sample: an extreme vertex (tiles) with its skin weights (spec 3.8, 5.1, 5.10).</summary>
public sealed record SupportSample(Vector3 Pos /*tiles, rest*/, int B0, int B1, int B2, int B3, float W0, float W1, float W2, float W3);

/// <summary>
/// What the rig and the solver need from the mesh; filled on every build from that build's own vertices, and
/// the rig keeps LOD0's (spec 3.8, 5.1).
///
/// <paramref name="Rim"/> is ADDED BY THE W1.0 REVIEW: the rim this build used - the recipe's own when it is
/// finite, else spec 3.7's dominant-swatch rule plus Recipe.TierGlow, clamped to [0, 1] (4.1). It is what the
/// pose solver writes to fx.w (spec 5.12's "Recipe.Rim"). Only the mesh can decide a derived rim (the dominant
/// swatch is a MASS vertex count), and this record is spec 3.8's channel from the mesh to the rig and solver,
/// so the rim rides it instead of being written back into an already-hashed recipe. The rig keeps LOD0's, so a
/// LOD switch whose coarser mesh counted a different dominant swatch never changes the rim. BodyMissMesh sets 0.
/// </summary>
public sealed record BodyRestGeometry(
    float ApexY,                 // tiles: max y over every vertex (MASS, DETAIL and Flame)
    Aabb Bounds,                 // every vertex; the CustomAabb (§8) grows it
    Aabb MassBounds,             // MASS surface vertices only (legless topple pivots, §5.10)
    Aabb NonTailMassBounds,      // MASS vertices whose dominant part neither rides nor follows a Tail-role bone (WhipOver clearance, §5.7.3)
    SupportSample[] Support,     // the 48 extreme vertices along 48 fixed Fibonacci-sphere directions, with their skin weights (§5.1, §5.10)
    float Rim);                  // the rim this build used, [0, 1] (W1.0 review addition, see above)

/// <summary>
/// One build's statistics (spec 7.0). BuildMs: the engine-free mesher reads no clock, so it reports 0 and the
/// caller that times the call (BodyLibrary, the Headless probe) fills it with <c>stats with { BuildMs = ms }</c>.
/// </summary>
public sealed record BodyMeshStats(int Verts, int Tris, int Grid, int MassParts, int DetailParts, int FlameParts, int Joints,
                                   float BuildMs, float ApexVS, float ReachHb, IReadOnlyList<string> Clamps,
                                   IReadOnlyList<string> Notices);
