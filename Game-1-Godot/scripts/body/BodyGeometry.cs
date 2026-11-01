using System.Globalization;
using Godot;

namespace Game1.Godot;

// Engine-free (spec 2.2): Godot math types only, no GD.* call, no RNG (every seed is a StableSeed).
//
// The public surface was written and frozen by W1.0: the mesher (W1c) bakes and meshes parts through it
// and the resolver (W1e) expands generators and reads bone splines through it. W1b wrote the bodies and
// the private part kinds below; nothing public was renamed, removed or re-signed.

/// <summary>
/// Splines, frames, per-part distance functions, DETAIL emitters and generators (spec 3.2, 3.3, 3.5, 3.6).
/// Everything is in plan units, body space, rest pose; the mesher multiplies by Unit at emit (spec 2.1).
/// </summary>
public static class BodyGeometry
{
    // The far value a distance falls back to when the arithmetic cannot produce a finite one (a NaN or
    // infinite query point). It is spec 3.3's P3 sentinel, the same far value the mesher gives a culled
    // part: "every SDF is finite everywhere, using the sentinel" (spec 9.1). It is a mechanism constant,
    // not shipped data, so D20 is not in play; the mesher's own copy is mesher.sentinel in the config.
    private const float FarValue = 1000f;

    // Spec 3.6: the clump's golden-order step and the golden angle in radians (2*pi*(1 - 0.618034)).
    private const float GoldenStep = 0.618034f;
    private const float GoldenAngle = 2.39996f;

    // Spec 3.1's LOD clause: "detail ring counts x lod1RingScale (minimum 5)". The 5 is a count of vertices
    // round one section ring - below a pentagon a tube reads as a flat ribbon from some side.
    internal const int LodRingFloor = 5;

    // The same 5-vertex floor stated as a slab's lattice steps per face edge: a section of the subdivided cube
    // round any axis crosses its four side faces, so it is a ring of 4n vertices, and 4n >= 5 needs n >= 2
    // (ceil(5 / 4)). n = 1 would leave a square ring, below the floor.
    internal const int SlabLodFloor = 2;

    /// <summary>
    /// The blob emitter's longitude cap (spec 3.5, fact 169): today's literal, now the default of the recipe switch
    /// <c>BlobMax</c> (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.1, task F2c). It is a constant, not config, because it is the
    /// tessellation every shipped body was tuned and hashed at; the finer people levels lift it per recipe, and their
    /// makers derive the lifted value from THIS number times the level's cell divisor, so the cap has one home.
    /// </summary>
    public const int BlobMaxDefault = 24;

    /// <summary>The slab emitter's per-face-edge subdivision cap (spec 3.5, fact 169): the default of the recipe switch
    /// <c>SlabMax</c>, by the same rule as <see cref="BlobMaxDefault"/>.</summary>
    public const int SlabMaxDefault = 10;

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (spec 5.12.1-5.12.2, D144, D175; task F2c): the emitter switches a recipe may set, read
    /// by the DETAIL emitters through <see cref="Shape.Emit(float, int, int, float, EmitSwitches)"/>. <see cref="Default"/>
    /// is exactly today's emitters (the literal caps, no ring snap, no crease), which is what every enemy and every
    /// LOD0-LOD2 people recipe gets, so the old four-argument Emit and the new one draw the same mesh for them.
    /// <paramref name="RingSnap"/> rounds a loft's ring count to a multiple of it; <paramref name="CreaseDeg"/> turns on
    /// the crease-loop emitter for lofts and slabs (null: off).
    /// </summary>
    public sealed record EmitSwitches(int BlobMax, int SlabMax, int? RingSnap, float? CreaseDeg)
    {
        public static readonly EmitSwitches Default = new(BlobMaxDefault, SlabMaxDefault, null, null);
    }

    /// <summary>The DETAIL loft's station-spacing floor (plan tiles): today's literal of the spec 3.2 resample
    /// (<c>spacing = max(0.02, max(1.4 cell, 0.8 minT))</c>), kept as the default by the same rule as
    /// <see cref="BlobMaxDefault"/>: a config key would move every body at once.</summary>
    public const float SpacingMinDefault = 0.02f;

    /// <summary>The half-extent floor of every shape (plan tiles): a loft's profile halves, a blob's radii, a slab's
    /// halves, a facet's radius and half depth are never read under it (spec 3.2's "0.002 floor"), the default by the
    /// same rule as <see cref="BlobMaxDefault"/>.</summary>
    public const float HalfMinDefault = 0.002f;

    /// <summary>
    /// FW5 (request WE2a-1; the F2c precedent of <see cref="EmitSwitches"/>, fact 169): the two floors a recipe may
    /// LOWER for its DETAIL parts. <paramref name="SpacingMin"/> stands in for the literal 0.02 of the DETAIL loft's
    /// station spacing, <paramref name="HalfMin"/> for the literal 0.002 of every DETAIL shape's half extent (loft
    /// profile halves, blob radii, slab halves, facet radius and half depth). <see cref="Default"/> is exactly today's
    /// literals, which is what every enemy, every legacy people recipe and every LOD0-LOD2 recipe gets, so their
    /// meshes are byte-identical (T16, every [peoplehash] line). WHY: at the held V level (cell 0.004, D144) the two
    /// literals, not the cell, set every small loft - a grip's roll meshed as a hexagon, a wire wrap as a pentagonal
    /// zig-zag, a fuller's 0.0015 ribs drawn 0.004 tall, a serration's teeth as rods - on the most-watched object in
    /// the game (first person, spec 3.9.0); the V recipe lowers both from <c>weapon-models.json</c>'s cell row, and a
    /// finer level may lower them too (LOD-H, LOD-V). A floor is only ever lowered: the mesher refuses one above the
    /// default (CheckSwitches), because a higher floor is a coarsening lever, which D187 forbids.
    /// </summary>
    public sealed record DetailFloors(float SpacingMin, float HalfMin)
    {
        public static readonly DetailFloors Default = new(SpacingMinDefault, HalfMinDefault);
    }

    /// <summary>
    /// Spec 3.1: a DETAIL emitter's ring count at a LOD, <paramref name="lod0Count"/> (the emitter's own spec 3.5
    /// count at this LOD's cell) times <paramref name="ringScale"/> (1 at LOD0, mesher.lod1RingScale at LOD1 and
    /// LOD2), rounded, never below <paramref name="floor"/>. Every emitter that has a ring count reads it here, so
    /// the clause cannot be honoured by one kind and forgotten by another: the wave-1 gate found the slab emitter
    /// ignoring ringScale, which left golem_stone's six capplates at their LOD0 tessellation at LOD1 and LOD2. A
    /// non-finite or non-positive scale reads as 1 (no thinning) rather than a zero or NaN count.
    /// </summary>
    private static int LodRingCount(int lod0Count, float ringScale, int floor)
        => Math.Max(floor, (int)MathF.Round(lod0Count * (float.IsFinite(ringScale) && ringScale > 0f ? ringScale : 1f)));

    /// <summary>
    /// Bakes one resolved part for a grid of cell size <paramref name="cell"/> (plan units). A loft follows
    /// <c>bones[part.Bone]</c> or its own Ctrl, sub-spanned [T0, T1], resampled at the spec 3.2 spacing, which
    /// depends on the cell and on whether the part is meshed as DETAIL (<paramref name="detail"/>). The
    /// resolver bakes generator hosts at cell 0, the finest spacing the formula allows, because it has no grid.
    /// </summary>
    public static Shape Bake(PartDef part, IReadOnlyDictionary<string, BoneSpline> bones, float cell, bool detail,
                             DetailFloors? floors = null)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(bones);
        // FW5 (request WE2a-1): the recipe's floors, which only the mesher's DETAIL bake passes; every other caller
        // (the MASS bake, the resolver's generator hosts, the probe) bakes at the literals.
        var fl = floors ?? DetailFloors.Default;
        // A negative or non-finite cell would make the spacing formula of spec 3.2 meaningless; the resolver's
        // cell 0 is legal and means "the finest spacing the formula allows".
        if (!float.IsFinite(cell) || cell < 0f)
            throw new ArgumentOutOfRangeException(nameof(cell), cell, "cell must be finite and >= 0 (spec 3.2)");
        return part switch
        {
            LoftDef l => new LoftPart(l, bones, cell, detail, fl),
            BlobDef b => new BlobPart(b, fl),
            SlabDef s => new SlabPart(s, fl),
            FacetDef f => new FacetPart(f, fl),
            MembraneDef m => new MembranePart(m, cell),
            _ => throw new ArgumentException($"part '{part.Id}' has no geometry kind (the five kinds are closed, spec 2.2)", nameof(part)),
        };
    }

    /// <summary>
    /// Expands one generator into resolved parts (and, for a bone-bearing radial template, bones), BEFORE
    /// mirroring (spec 2.4): a mirrored generator is expanded once, seeded by its authored id, and the resolver
    /// mirrors the result. <paramref name="count"/> is final (seed pick, tier modulation and module count
    /// already applied by the resolver; ignored by tines, which emit one tine per At value). Returned parts
    /// carry PieceHash 0 (the resolver sets it on the final id) and Group = the generator's id; the resolver
    /// records the generator's kind under that id in Recipe.GeneratorKinds. Template parts are converted with
    /// <see cref="BodyRules.ToDef"/> (the same conversion the resolver applies to authored parts) and then
    /// placed per copy.
    /// </summary>
    public static GenResult Expand(BodyConfig.GenSpec gen, int count, GenContext ctx)
    {
        ArgumentNullException.ThrowIfNull(gen);
        ArgumentNullException.ThrowIfNull(ctx);
        var res = new GenResult();
        switch (gen)
        {
            case BodyConfig.ClumpSpec c: ExpandClump(c, count, ctx, res); break;
            case BodyConfig.RadialSpec r: ExpandRadial(r, count, ctx, res); break;
            case BodyConfig.ScatterSpec s: ExpandScatter(s, count, ctx, res); break;
            case BodyConfig.TinesSpec t: ExpandTines(t, ctx, res); break;
            default: throw new ArgumentException($"generator '{gen.Id}' has no expansion (the four generators are closed, spec 2.2)", nameof(gen));
        }
        return res;
    }

    /// <summary>An orthonormal frame at a point of a spline: tangent, the section's a-axis N and b-axis B (spec 3.2).</summary>
    public readonly record struct Frame(Vector3 T, Vector3 N, Vector3 B);

    /// <summary>A loft's section at its own parameter s: centre (sag applied), frame, and half-axes a (along N) and b (along B).</summary>
    public readonly record struct LoftSection(Vector3 Center, Frame Frame, float A, float B);

    /// <summary>
    /// The part-relative coordinates regions and skin weights read (spec 3.7, 3.8): S is the part's own
    /// parameter in [0, 1] (a loft's arc fraction, a membrane's spar parameter); BoneS is the arc fraction on
    /// the bone a loft follows (equal to S when unspanned; NaN when it follows no bone); V is a membrane's
    /// global v; CosTheta is the loft angle's cosine (1 on the N side); L is the local x/y/z the lx/ly/lz
    /// predicates test; RadialYZ is rYZ.
    /// </summary>
    public readonly record struct PartLocal(float S, float BoneS, float V, float CosTheta, Vector3 L, float RadialYZ);

    /// <summary>
    /// A DETAIL mesh from one part (spec 3.5, the PartEmit family): positions in plan units, unit normals, one
    /// PartLocal per vertex, and triangles already oriented CCW-outward against the part's own gradient.
    /// <see cref="Flat"/> marks duplicated-vertex flat shading (Facet), which the shading fillet skips.
    /// </summary>
    public sealed class PartMesh
    {
        public List<Vector3> Positions = new();
        public List<Vector3> Normals = new();
        public List<PartLocal> Locals = new();
        public List<int> Indices = new();
        public bool Flat;
    }

    /// <summary>
    /// A centripetal Catmull-Rom bone spline (alpha 0.5, 32 samples per span, mirrored phantom end points),
    /// arc-length parameterised (D5, spec 3.2). Not Godot's Curve3D (tests cannot load it) and not Scaffold's
    /// index-parameterised PolyCurve. s is always an arc-length fraction in [0, 1].
    /// </summary>
    public sealed class BoneSpline
    {
        // Spec 3.2: 32 samples per span; a two-point spline is the straight segment at the same density.
        private const int SamplesPerSpan = 32;

        private readonly Vector3[] _ctrl;
        private readonly Vector3[] _pts;      // the dense samples
        private readonly float[] _cum;        // cumulative arc length at each dense sample
        private readonly Vector3[] _tan;      // unit tangent at each dense sample
        private readonly Vector3[]? _rmfN;    // the rotation-minimising N at each dense sample (null: sagittal)
        private readonly float _len;

        public BoneSpline(IReadOnlyList<Vector3> ctrl, FrameMode frame, Vector3 rmfRef)
        {
            ArgumentNullException.ThrowIfNull(ctrl);
            if (ctrl.Count < 2)
                throw new ArgumentException($"a spline needs at least 2 control points, got {ctrl.Count} (spec 2.4: ctrl >= 2)", nameof(ctrl));
            for (var i = 0; i < ctrl.Count; i++)
                if (!ctrl[i].IsFinite())
                    throw new ArgumentException($"control point {i} is not finite", nameof(ctrl));
            if (!rmfRef.IsFinite())
                throw new ArgumentException("the rmf reference is not finite", nameof(rmfRef));

            _ctrl = ctrl.ToArray();
            Mode = frame;
            Ref = rmfRef;
            _pts = Dense(_ctrl);
            var n = _pts.Length;
            _cum = new float[n];
            for (var i = 1; i < n; i++) _cum[i] = _cum[i - 1] + _pts[i - 1].DistanceTo(_pts[i]);
            _len = _cum[n - 1];
            _tan = DenseTangents(_pts, _ctrl);
            if (frame == FrameMode.Rmf) _rmfN = RotationMinimising(_pts, _tan, rmfRef);
        }

        /// <summary>The control points as authored (a loft whose own Frame or Ref differs from its bone's
        /// rebuilds the spline from them, spec 3.2 "a loft's a axis is N").</summary>
        internal IReadOnlyList<Vector3> Control => _ctrl;

        internal FrameMode Mode { get; }

        internal Vector3 Ref { get; }

        /// <summary>Total arc length, plan units.</summary>
        public float Length => _len;

        public Vector3 PointAt(float s)
        {
            var (k, f) = Locate(s);
            return _pts[k].Lerp(_pts[k + 1], f);
        }

        /// <summary>Unit tangent at s.</summary>
        public Vector3 TangentAt(float s)
        {
            var (k, f) = Locate(s);
            return Unit(_tan[k].Lerp(_tan[k + 1], f), _tan[k]);
        }

        /// <summary>The sagittal or rotation-minimising frame at s (spec 3.2).</summary>
        public Frame FrameAt(float s)
        {
            var (k, f) = Locate(s);
            var t = Unit(_tan[k].Lerp(_tan[k + 1], f), _tan[k]);
            Vector3 nrm;
            if (_rmfN is null)
            {
                // Sagittal: N = normalize(Z x T). It cannot drift and is exactly symmetric, because it is a
                // pointwise function of T. A tangent along +-Z (a lateral bone given a sagittal frame) has no
                // such N; there the up-projected direction stands in rather than returning NaN.
                nrm = new Vector3(0f, 0f, 1f).Cross(t);
                if (nrm.LengthSquared() < 1e-12f) nrm = new Vector3(0f, 1f, 0f) - t * t.Y;
            }
            else
            {
                // The RMF was propagated on the dense samples; interpolate and re-orthogonalise against the
                // interpolated tangent so the frame stays orthonormal between samples.
                nrm = _rmfN[k].Lerp(_rmfN[k + 1], f);
                nrm -= t * t.Dot(nrm);
            }
            nrm = Unit(nrm, Perpendicular(t));
            var b = Unit(t.Cross(nrm), Perpendicular(nrm));
            return new Frame(t, nrm, b);
        }

        /// <summary>The arc-length fraction of control point <paramref name="index"/>: where a joint sits
        /// along the bone, which the mesher's joint split band (spec 3.8) and module anchors read.</summary>
        public float CtrlS(int index)
        {
            if ((uint)index >= (uint)_ctrl.Length)
                throw new ArgumentOutOfRangeException(nameof(index), index, $"the spline has {_ctrl.Length} control points");
            if (_len <= 0f) return _ctrl.Length == 1 ? 0f : index / (float)(_ctrl.Length - 1);
            // Control point i is dense sample 32*i on both the curved and the two-point path: the curved path
            // emits 32 samples per span starting at each control point, the linear path 32 steps over one span.
            return Math.Clamp(_cum[index * SamplesPerSpan] / _len, 0f, 1f);
        }

        /// <summary>The sampled curve as a Scaffold PolyCurve, reserved for the AnchorField (D5, spec 6.8).</summary>
        public PolyCurve ToPolyCurve() => new() { Name = "BONE", Pts = _pts.ToList() };

        private (int K, float F) Locate(float s)
        {
            var last = _pts.Length - 2;
            if (!float.IsFinite(s) || _len <= 0f) return (0, 0f);
            var target = Math.Clamp(s, 0f, 1f) * _len;
            // Largest k with _cum[k] <= target, capped so k + 1 exists.
            int lo = 0, hi = last;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) >> 1;
                if (_cum[mid] <= target) lo = mid; else hi = mid - 1;
            }
            var seg = _cum[lo + 1] - _cum[lo];
            var f = seg > 1e-12f ? (target - _cum[lo]) / seg : 0f;
            return (lo, Math.Clamp(f, 0f, 1f));
        }

        // Exactly the prototype's M.Spline evaluation (spec 3.2): two control points are linear; otherwise
        // centripetal Catmull-Rom with mirrored phantom end points 2*c0 - c1 and 2*cn - cn-1.
        private static Vector3[] Dense(Vector3[] c)
        {
            var dense = new List<Vector3>();
            if (c.Length == 2)
            {
                for (var j = 0; j <= SamplesPerSpan; j++) dense.Add(c[0].Lerp(c[1], j / (float)SamplesPerSpan));
                return dense.ToArray();
            }
            var n = c.Length;
            for (var i = 0; i < n - 1; i++)
            {
                var p0 = i == 0 ? 2f * c[0] - c[1] : c[i - 1];
                var p3 = i == n - 2 ? 2f * c[n - 1] - c[n - 2] : c[i + 2];
                for (var j = 0; j < SamplesPerSpan; j++) dense.Add(CatmullRom(p0, c[i], c[i + 1], p3, j / (float)SamplesPerSpan));
            }
            dense.Add(c[^1]);
            return dense.ToArray();
        }

        // Centripetal (alpha 0.5) Barry-Goldman evaluation. The +1e-5 on each knot interval is the
        // prototype's guard against coincident control points dividing by zero.
        private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            const float t0 = 0f;
            var t1 = t0 + MathF.Sqrt(p0.DistanceTo(p1)) + 1e-5f;
            var t2 = t1 + MathF.Sqrt(p1.DistanceTo(p2)) + 1e-5f;
            var t3 = t2 + MathF.Sqrt(p2.DistanceTo(p3)) + 1e-5f;
            var u = t1 + (t2 - t1) * t;
            var a1 = (t1 - u) / (t1 - t0) * p0 + (u - t0) / (t1 - t0) * p1;
            var a2 = (t2 - u) / (t2 - t1) * p1 + (u - t1) / (t2 - t1) * p2;
            var a3 = (t3 - u) / (t3 - t2) * p2 + (u - t2) / (t3 - t2) * p3;
            var b1 = (t2 - u) / (t2 - t0) * a1 + (u - t0) / (t2 - t0) * a2;
            var b2 = (t3 - u) / (t3 - t1) * a2 + (u - t1) / (t3 - t1) * a3;
            return (t2 - u) / (t2 - t1) * b1 + (u - t1) / (t2 - t1) * b2;
        }

        // Central differences on the dense samples, one-sided at the ends. A zero difference (coincident
        // samples) borrows the nearest non-zero neighbour, then the end-to-end chord, then +X, so a tangent is
        // always a unit vector and nothing downstream divides by zero.
        private static Vector3[] DenseTangents(Vector3[] p, Vector3[] ctrl)
        {
            var n = p.Length;
            var t = new Vector3[n];
            var chord = ctrl[^1] - ctrl[0];
            var fallback = chord.LengthSquared() > 1e-20f ? chord.Normalized() : new Vector3(1f, 0f, 0f);
            for (var i = 0; i < n; i++)
            {
                var d = i == 0 ? p[1] - p[0] : i == n - 1 ? p[n - 1] - p[n - 2] : p[i + 1] - p[i - 1];
                t[i] = d.LengthSquared() > 1e-20f ? d.Normalized() : Vector3.Zero;
            }
            for (var i = 0; i < n; i++)
            {
                if (t[i] != Vector3.Zero) continue;
                var found = Vector3.Zero;
                for (var r = 1; r < n && found == Vector3.Zero; r++)
                {
                    if (i - r >= 0 && t[i - r] != Vector3.Zero) found = t[i - r];
                    else if (i + r < n && t[i + r] != Vector3.Zero) found = t[i + r];
                }
                t[i] = found != Vector3.Zero ? found : fallback;
            }
            return t;
        }

        // Double-reflection rotation-minimising frame (Wang et al. 2008), seeded with
        // N0 = normalize(Ref - T0 (Ref . T0)), falling back to UnitY if degenerate (spec 3.2), and to UnitZ if
        // the tangent is itself along Y and Ref along the tangent.
        private static Vector3[] RotationMinimising(Vector3[] p, Vector3[] t, Vector3 rf)
        {
            var n = p.Length;
            var nr = new Vector3[n];
            var r0 = rf - t[0] * rf.Dot(t[0]);
            if (r0.LengthSquared() < 1e-6f) r0 = new Vector3(0f, 1f, 0f) - t[0] * t[0].Y;
            if (r0.LengthSquared() < 1e-6f) r0 = new Vector3(0f, 0f, 1f) - t[0] * t[0].Z;
            nr[0] = r0.Normalized();
            for (var i = 0; i < n - 1; i++)
            {
                var v1 = p[i + 1] - p[i];
                var c1 = v1.Dot(v1);
                if (c1 < 1e-12f) { nr[i + 1] = nr[i]; continue; }
                var rl = nr[i] - (2f / c1) * v1.Dot(nr[i]) * v1;
                var tl = t[i] - (2f / c1) * v1.Dot(t[i]) * v1;
                var v2 = t[i + 1] - tl;
                var c2 = v2.Dot(v2);
                var next = c2 < 1e-12f ? rl : rl - (2f / c2) * v2.Dot(rl) * v2;
                nr[i + 1] = Unit(next, nr[i]);
            }
            return nr;
        }
    }

    /// <summary>
    /// One baked part (spec 3.3, 3.5). <see cref="Bounds"/>, <see cref="MinThickness"/> and
    /// <see cref="MaxRadius"/> do not depend on the cell, so the mesher can classify MASS and DETAIL (and size
    /// cell0 from the MASS extent) before it has chosen a grid (spec 3.1 step 3).
    /// </summary>
    public abstract class Shape
    {
        protected Shape(PartDef def)
        {
            ArgumentNullException.ThrowIfNull(def);
            Def = def;
        }

        public PartDef Def { get; }

        /// <summary>Curvature-guard and similar geometry notices raised while baking (spec 3.2).</summary>
        public List<string> Notices { get; } = new();

        /// <summary>Rest bounds of the surface, plan units.</summary>
        public abstract Aabb Bounds { get; }

        /// <summary>Loft: min over keys of min(a, b); blob: min radius; slab: min half (spec 3.1).</summary>
        public abstract float MinThickness { get; }

        /// <summary>The largest radius: the LOD2 drop test and the thin-part flag (spec 3.1, 3.8).</summary>
        public abstract float MaxRadius { get; }

        /// <summary>True for flat-shaded kinds (Facet).</summary>
        public abstract bool Flat { get; }

        /// <summary>The part's own signed distance, plan units, negative inside. Facet: the convex half-space
        /// max; Membrane: distance to its two-layer sheet (spec 3.3). Finite everywhere.</summary>
        public abstract float Distance(Vector3 p);

        /// <summary>The region / skin coordinates of <paramref name="p"/> relative to this part.</summary>
        public abstract PartLocal Local(Vector3 p);

        /// <summary>
        /// The part as a closed DETAIL mesh (spec 3.5) for a grid of cell <paramref name="cell"/>: ring counts
        /// clamp to [<paramref name="ringMin"/>, <paramref name="ringMax"/>] (mesher.ringVerts) and are scaled by
        /// <paramref name="ringScale"/> (1 at LOD0, mesher.lod1RingScale at LOD1, never below 5).
        /// </summary>
        public abstract PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale);

        /// <summary>
        /// ADDED BY THE PEOPLE BUILD (task F2c): <see cref="Emit(float, int, int, float)"/> with a recipe's emitter
        /// switches. Virtual, defaulting to the four-argument form, so a kind with no switch (facet, membrane) and every
        /// test stand-in that implements only the frozen signature keep working unchanged; loft, blob and slab override it,
        /// and their four-argument forms call it with <see cref="EmitSwitches.Default"/>, so there is one emitter per kind.
        /// </summary>
        public virtual PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale, EmitSwitches sw)
            => Emit(cell, ringMin, ringMax, ringScale);
    }

    /// <summary>A baked loft: the host a tines generator walks and the spine the root-placement rule checks (spec 3.5, 3.6).</summary>
    public abstract class LoftShape : Shape
    {
        protected LoftShape(LoftDef def) : base(def) { }

        /// <summary>The curve the loft follows (a bone's spline, or its own ctrl spline).</summary>
        public abstract BoneSpline Spine { get; }

        /// <summary>The section at the loft's own parameter s in [0, 1] (its [T0, T1] span mapped to [0, 1]).</summary>
        public abstract LoftSection SectionAt(float s);
    }

    /// <summary>
    /// What <see cref="Expand"/> needs besides the generator (spec 3.6). Built by the resolver. Offset is the
    /// module anchor point added to every authored coordinate (spec 2.4 modules; zero on a species row);
    /// AnchorJoint is what "@anchor" means in a rides; AnchorPolyline replaces a clump's anchor when it was the
    /// string "@anchor"; Joints are the rest joint pivots (plan units) a "nearest" rides chooses from.
    /// </summary>
    public sealed class GenContext
    {
        public string EnemyId = "";
        public IReadOnlyDictionary<string, BoneSpline> Bones = new Dictionary<string, BoneSpline>(StringComparer.Ordinal);
        /// <summary>A named host part baked at rest (null: not a part of this body).</summary>
        public Func<string, Shape?> Host = _ => null;
        public IReadOnlyList<(string Joint, Vector3 Pivot)> Joints = [];
        public Vector3 Offset;
        public string? AnchorJoint;
        public Vector3[]? AnchorPolyline;
        /// <summary>tierModulation.archetype[Recipe.Archetype].rotJitterDeg: the scatter tilt jitter (spec 3.6).</summary>
        public (float Lo, float Hi) ScatterTiltDeg;
    }

    /// <summary>The expansion of one generator: parts and template bones in emission order, plus notices
    /// (for example a scatter that found fewer candidates than its count).</summary>
    public sealed class GenResult
    {
        public List<PartDef> Parts = new();
        public List<BoneDef> Bones = new();
        public List<string> Notices = new();
    }

    // =====================================================================================================
    // Profiles (spec 3.2)
    // =====================================================================================================

    /// <summary>The monotone profile interpolant of spec 3.2, nested so the geometry tests can hold it to
    /// its no-overshoot guarantee directly as well as through a loft's sections.</summary>
    internal static class Profile
    {
        /// <summary>Monotone cubic (Fritsch-Carlson) through (xs, ys), constant outside the keys. It never
        /// overshoots, so a radius profile never bulges past its authored values or dips below zero between
        /// keys. Keys must be sorted by x; equal x values collapse to the later key.</summary>
        internal static float Monotone(float[] xs, float[] ys, float x)
        {
            var n = xs.Length;
            if (n == 0) return 0f;
            if (n == 1 || x <= xs[0]) return ys[0];
            if (x >= xs[n - 1]) return ys[n - 1];
            var d = new float[n - 1];
            var m = new float[n];
            for (var i = 0; i < n - 1; i++)
            {
                var h = xs[i + 1] - xs[i];
                d[i] = h > 1e-12f ? (ys[i + 1] - ys[i]) / h : 0f;
            }
            m[0] = d[0];
            m[n - 1] = d[n - 2];
            for (var i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0f ? 0f : (d[i - 1] + d[i]) * 0.5f;
            for (var i = 0; i < n - 1; i++)
            {
                if (MathF.Abs(d[i]) < 1e-9f) { m[i] = 0f; m[i + 1] = 0f; continue; }
                var a = m[i] / d[i];
                var b = m[i + 1] / d[i];
                var s = a * a + b * b;
                if (s > 9f)
                {
                    var t = 3f / MathF.Sqrt(s);
                    m[i] = t * a * d[i];
                    m[i + 1] = t * b * d[i];
                }
            }
            var k = 0;
            while (k < n - 2 && x > xs[k + 1]) k++;
            var hk = xs[k + 1] - xs[k];
            if (hk <= 1e-12f) return ys[k + 1];
            var u = (x - xs[k]) / hk;
            var h00 = 2 * u * u * u - 3 * u * u + 1;
            var h10 = u * u * u - 2 * u * u + u;
            var h01 = -2 * u * u * u + 3 * u * u;
            var h11 = u * u * u - u * u;
            return h00 * ys[k] + h10 * hk * m[k] + h01 * ys[k + 1] + h11 * hk * m[k + 1];
        }
    }

    // =====================================================================================================
    // Small maths
    // =====================================================================================================

    private static float Clamp01(float x) => x < 0f ? 0f : x > 1f ? 1f : x;

    private static float Smooth(float e0, float e1, float x)
    {
        var t = Clamp01((x - e0) / (e1 - e0));
        return t * t * (3f - 2f * t);
    }

    private static float SPow(float x, float p) => MathF.Sign(x) * MathF.Pow(MathF.Abs(x), p);

    private static float Frac(float x) => x - MathF.Floor(x);

    private static Vector3 Unit(Vector3 v, Vector3 fallback)
    {
        var l2 = v.LengthSquared();
        return l2 > 1e-20f && float.IsFinite(l2) ? v / MathF.Sqrt(l2) : fallback;
    }

    /// <summary>A unit vector perpendicular to <paramref name="v"/>: the up-projection, else the +X one.</summary>
    private static Vector3 Perpendicular(Vector3 v)
    {
        var u = Unit(v, new Vector3(1f, 0f, 0f));
        var p = new Vector3(0f, 1f, 0f) - u * u.Y;
        if (p.LengthSquared() < 1e-8f) p = new Vector3(1f, 0f, 0f) - u * u.X;
        return p.Normalized();
    }

    /// <summary>A distance as a float that is always finite: a non-finite computation takes the P3 far value,
    /// and so does anything beyond it, because a double far outside the float range would cast to infinity.
    /// Bodies are about one plan unit across, so no real distance comes near the clamp.</summary>
    private static float Finite(double d) => double.IsFinite(d) ? (float)Math.Clamp(d, -FarValue, FarValue) : FarValue;

    /// <summary>IQ's ellipse bound k0 (k0 - 1) / k1, in double so a query point far out cannot overflow.</summary>
    private static double Ellipse2(double u, double v, double a, double b)
    {
        double ua = u / a, vb = v / b;
        var k0 = Math.Sqrt(ua * ua + vb * vb);
        double ua2 = u / (a * a), vb2 = v / (b * b);
        var k1 = Math.Sqrt(ua2 * ua2 + vb2 * vb2);
        return k1 > 1e-9 ? k0 * (k0 - 1.0) / k1 : -Math.Min(a, b);
    }

    /// <summary>IQ's ellipsoid bound (spec 3.3): exact on the axes and for a sphere, a lower bound elsewhere,
    /// and its sign is exact (k0 &lt; 1 is inside). At the centre the bound is 0/0; <paramref name="centre"/> is
    /// the value taken there.</summary>
    private static double Ellipsoid(double x, double y, double z, double rx, double ry, double rz, double centre)
    {
        double a = x / rx, b = y / ry, c = z / rz;
        var k0 = Math.Sqrt(a * a + b * b + c * c);
        double a2 = x / (rx * rx), b2 = y / (ry * ry), c2 = z / (rz * rz);
        var k1 = Math.Sqrt(a2 * a2 + b2 * b2 + c2 * c2);
        return k1 > 1e-9 ? k0 * (k0 - 1.0) / k1 : centre;
    }

    /// <summary>Central-difference gradient of a shape's distance (not normalised).</summary>
    private static Vector3 Gradient(Shape s, Vector3 p, float h)
    {
        var hx = new Vector3(h, 0f, 0f);
        var hy = new Vector3(0f, h, 0f);
        var hz = new Vector3(0f, 0f, h);
        return new Vector3(s.Distance(p + hx) - s.Distance(p - hx),
                           s.Distance(p + hy) - s.Distance(p - hy),
                           s.Distance(p + hz) - s.Distance(p - hz)) / (2f * h);
    }

    /// <summary>The gradient step for a part: a twentieth of its thinnest dimension, so the difference never
    /// straddles the part, kept above float noise and below 1% of a plan unit.</summary>
    private static float GradStep(Shape s) => Math.Clamp(0.05f * s.MinThickness, 1e-5f, 1e-2f);

    private static Aabb Box(Vector3 min, Vector3 max) => new(min, max - min);

    /// <summary>The world-axis half extents of a rotated box with local half extents <paramref name="h"/>.</summary>
    private static Vector3 RotatedExtent(Basis r, Vector3 h)
        => new(MathF.Abs(r.X.X) * h.X + MathF.Abs(r.Y.X) * h.Y + MathF.Abs(r.Z.X) * h.Z,
               MathF.Abs(r.X.Y) * h.X + MathF.Abs(r.Y.Y) * h.Y + MathF.Abs(r.Z.Y) * h.Z,
               MathF.Abs(r.X.Z) * h.X + MathF.Abs(r.Y.Z) * h.Y + MathF.Abs(r.Z.Z) * h.Z);

    private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static PartLocal PointLocal(Vector3 l)
        => new(0f, float.NaN, 0f, 1f, l, MathF.Sqrt(l.Y * l.Y + l.Z * l.Z));

    // =====================================================================================================
    // Mesh assembly shared by the emitters (spec 3.5)
    // =====================================================================================================

    private sealed class MeshBuild
    {
        public readonly PartMesh Mesh = new();

        public int Add(Vector3 p, PartLocal l)
        {
            Mesh.Positions.Add(p);
            Mesh.Normals.Add(Vector3.Zero);
            Mesh.Locals.Add(l);
            return Mesh.Positions.Count - 1;
        }

        /// <summary>Adds a triangle unless two of its corners coincide exactly: the rows of a membrane whose
        /// spars share a root collapse to one point there, and a zero-area triangle has no orientation.</summary>
        public void Tri(int a, int b, int c)
        {
            var p = Mesh.Positions;
            if (p[a] == p[b] || p[b] == p[c] || p[a] == p[c]) return;
            Mesh.Indices.Add(a);
            Mesh.Indices.Add(b);
            Mesh.Indices.Add(c);
        }
    }

    /// <summary>
    /// Spec 3.5 "Orientation": triangles are flipped to agree with the part's own gradient at their centroids,
    /// which makes the result CCW-outward whatever a frame's handedness did (a mirrored loft's B axis is
    /// reversed, so its rings run the other way round). The emitters wind every connected piece consistently,
    /// so the gradient votes per connected piece, weighted by area, and the whole piece turns together. A
    /// triangle-by-triangle flip would break that consistency wherever the mesh and the field disagree
    /// locally - a superN 4 section's corners stand outside its elliptical field, and a flat cap's fan lies in
    /// the end plane, where the field has a crease - leaving an edge wound the same way on both sides. A
    /// facet's triangles own their vertices, so each is its own piece and the rule is literally per triangle.
    /// </summary>
    private static void Orient(Shape s, PartMesh m)
    {
        var h = GradStep(s);
        var ix = m.Indices;
        var parent = new int[m.Positions.Count];
        for (var i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int x)
        {
            while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
            return x;
        }
        for (var t = 0; t + 2 < ix.Count; t += 3)
        {
            var r = Find(ix[t]);
            parent[Find(ix[t + 1])] = r;
            parent[Find(ix[t + 2])] = Find(r);
        }
        var vote = new Dictionary<int, double>();
        for (var t = 0; t + 2 < ix.Count; t += 3)
        {
            var a = m.Positions[ix[t]];
            var b = m.Positions[ix[t + 1]];
            var c = m.Positions[ix[t + 2]];
            var n = (b - a).Cross(c - a);
            if (n.LengthSquared() <= 0f) continue;
            var g = Gradient(s, (a + b + c) / 3f, h);
            var len = g.Length();
            if (!(len > 0f) || !float.IsFinite(len)) continue;
            var root = Find(ix[t]);
            vote.TryGetValue(root, out var v);
            vote[root] = v + n.Dot(g) / len;
        }
        for (var t = 0; t + 2 < ix.Count; t += 3)
            if (vote.TryGetValue(Find(ix[t]), out var v) && v < 0) (ix[t + 1], ix[t + 2]) = (ix[t + 2], ix[t + 1]);
    }

    /// <summary>Area-weighted smooth normals over the (already oriented) triangles; a vertex with no area
    /// around it takes the part's gradient.</summary>
    private static void SmoothNormals(Shape s, PartMesh m, Func<int, bool>? includeTri = null)
    {
        var acc = new Vector3[m.Positions.Count];
        var ix = m.Indices;
        for (var t = 0; t + 2 < ix.Count; t += 3)
        {
            if (includeTri is not null && !includeTri(t / 3)) continue;
            var n = (m.Positions[ix[t + 1]] - m.Positions[ix[t]]).Cross(m.Positions[ix[t + 2]] - m.Positions[ix[t]]);
            acc[ix[t]] += n;
            acc[ix[t + 1]] += n;
            acc[ix[t + 2]] += n;
        }
        var h = GradStep(s);
        for (var i = 0; i < acc.Length; i++)
            m.Normals[i] = Unit(acc[i], Unit(Gradient(s, m.Positions[i], h), new Vector3(0f, 1f, 0f)));
    }

    /// <summary>
    /// The crease normals of the crease-loop emitter (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.2, D144; task F2c), over the
    /// already oriented triangles. Each triangle corner takes the area-weighted sum of the triangles round its vertex
    /// whose face normal lies within <paramref name="creaseDeg"/> of the corner's own triangle; corners of one vertex that
    /// gather different triangle sets get their own copy of the vertex (position and part-local copied), so a dihedral
    /// above the threshold is a hard normal break (a blade's edge, a sharp plate corner) and a rolled bevel below it stays
    /// one smooth highlight. WHY per corner and by triangle set: the set is exact (no tolerance decides which corners
    /// share a vertex), and the sums run in incident order, so equal sets give bit-equal normals and the output is a
    /// pure function of the mesh. A degenerate triangle (no normal) joins every non-degenerate one round its vertex, so
    /// a sliver can never isolate a corner. Copies are appended after the original vertices, in vertex then corner order.
    /// A vertex whose corners all agree is not a crease, and keeps the normal the kind's smooth emitter gives it: the
    /// part's exact gradient when <paramref name="gradientWhenSmooth"/> (the slab, whose smooth emitter reads it, so a
    /// rolled bevel shades by its true curvature row by row), else the same area-weighted sum (the loft's).
    /// </summary>
    private static void CreaseNormals(Shape s, PartMesh m, float creaseDeg, bool gradientWhenSmooth)
    {
        var ix = m.Indices;
        var nt = ix.Count / 3;
        var nv = m.Positions.Count;
        var area = new Vector3[nt];
        var unit = new Vector3[nt];
        for (var t = 0; t < nt; t++)
        {
            var a = m.Positions[ix[3 * t]];
            area[t] = (m.Positions[ix[3 * t + 1]] - a).Cross(m.Positions[ix[3 * t + 2]] - a);
            unit[t] = Unit(area[t], Vector3.Zero);
        }
        var incident = new List<(int Tri, int Slot)>[nv];
        for (var v = 0; v < nv; v++) incident[v] = new List<(int, int)>();
        for (var t = 0; t < nt; t++)
            for (var e = 0; e < 3; e++) incident[ix[3 * t + e]].Add((t, e));
        var cosLimit = MathF.Cos(creaseDeg * MathF.PI / 180f);
        var h = GradStep(s);
        var normals = new Vector3[nv];
        var split = new bool[nv];
        var extraPos = new List<Vector3>();
        var extraLocal = new List<PartLocal>();
        var extraNormal = new List<Vector3>();
        for (var v = 0; v < nv; v++)
        {
            var corners = incident[v];
            if (corners.Count == 0)
            {
                normals[v] = Unit(Gradient(s, m.Positions[v], h), new Vector3(0f, 1f, 0f));
                continue;
            }
            var groups = new List<List<int>>();
            var groupVertex = new List<int>();
            foreach (var (t, slot) in corners)
            {
                var own = unit[t];
                var set = new List<int>();
                foreach (var (u, _) in corners)
                {
                    var other = unit[u];
                    var join = own == Vector3.Zero ? other != Vector3.Zero || u == t
                             : u == t || (other != Vector3.Zero && own.Dot(other) >= cosLimit);
                    if (join) set.Add(u);
                }
                var g = groups.FindIndex(x => x.SequenceEqual(set));
                if (g < 0)
                {
                    groups.Add(set);
                    var sum = Vector3.Zero;
                    foreach (var u in set) sum += area[u];
                    var n = Unit(sum, Unit(Gradient(s, m.Positions[v], h), new Vector3(0f, 1f, 0f)));
                    if (groups.Count == 1)
                    {
                        normals[v] = n;
                        groupVertex.Add(v);
                    }
                    else
                    {
                        groupVertex.Add(nv + extraPos.Count);
                        extraPos.Add(m.Positions[v]);
                        extraLocal.Add(m.Locals[v]);
                        extraNormal.Add(n);
                    }
                    g = groups.Count - 1;
                }
                ix[3 * t + slot] = groupVertex[g];
            }
            split[v] = groups.Count > 1;
        }
        for (var v = 0; v < nv; v++)
        {
            // One group (every corner agreed): not a crease, so the smooth emitter's normal (see above).
            var smooth = gradientWhenSmooth && v < split.Length && !split[v];
            m.Normals[v] = smooth ? Unit(Gradient(s, m.Positions[v], h), new Vector3(0f, 1f, 0f)) : normals[v];
        }
        m.Positions.AddRange(extraPos);
        m.Locals.AddRange(extraLocal);
        m.Normals.AddRange(extraNormal);
    }

    /// <summary>
    /// The crease rows of the crease-loop emitter on one axis of a lattice in [-1, 1] (spec 5.12.2; F2c): the uniform
    /// coordinates plus two rows inside each end, at <paramref name="bevel"/> and at 0.3 x bevel from it in units of
    /// <paramref name="half"/>, sorted, rows closer than 1e-6 merged. A bevel of 0 adds nothing (the rows would sit on
    /// the ends), which leaves a hard-cornered lattice whose 90-degree edges the crease normals then split. The number of
    /// added rows does not depend on the uniform count, so a crease survives a LOD's ring scale.
    /// </summary>
    private static float[] CreaseAxis(int n, float bevel, float half)
    {
        var list = new List<float>(n + 5);
        for (var i = 0; i <= n; i++) list.Add(-1f + 2f * i / n);
        if (bevel > 0f && half > 0f)
            foreach (var d in new[] { bevel, 0.3f * bevel })
            {
                var c = 1f - d / half;
                if (c > -1f && c < 1f) { list.Add(c); list.Add(-c); }
            }
        list.Sort();
        var merged = new List<float>(list.Count);
        foreach (var c in list)
            if (merged.Count == 0 || c - merged[^1] > 1e-6f) merged.Add(c);
            else if (MathF.Abs(c) == 1f) merged[^1] = c;   // an end row keeps its exact +-1
        return merged.ToArray();
    }

    // =====================================================================================================
    // Loft (spec 3.2, 3.3, 3.5)
    // =====================================================================================================

    private sealed class LoftPart : LoftShape
    {
        private readonly LoftDef _d;
        private readonly BoneSpline _spine;
        private readonly bool _onBone;
        private readonly float _t0, _t1;
        private readonly Vector3[] _c;        // ring centres, sag applied
        private readonly Frame[] _fr;         // ring frames
        private readonly float[] _a, _b, _s;  // ring half-axes and the loft's own s
        private readonly float _capS, _capE;  // end-cap lengths (0 for a flat cap)
        // Per segment, for the distance loop.
        private readonly Vector3[] _mid;
        private readonly float[] _half, _rMax, _rho;
        private readonly bool[] _mustEval;
        private readonly Aabb _bounds;
        private readonly float _minT, _maxR;
        // D174 (F2c): the theta keys, sections sorted by s and keys by angle, and the largest dt. Null on every enemy, and
        // every expression below that reads them is guarded by that null, so an enemy loft runs today's arithmetic.
        private readonly ThetaSection[]? _tt;
        private readonly float _ttMax;

        /// <summary>FW5 (request WE2a-1): the half-extent floor this loft's profile is read at, the recipe's
        /// <see cref="DetailFloors.HalfMin"/> on a DETAIL bake and the literal 0.002 everywhere else.</summary>
        private readonly float _halfMin;

        public LoftPart(LoftDef d, IReadOnlyDictionary<string, BoneSpline> bones, float cell, bool detail, DetailFloors? floors = null) : base(d)
        {
            _d = d;
            var fl = floors ?? DetailFloors.Default;
            _halfMin = fl.HalfMin;
            if (d.ThetaT is { } tt)
            {
                // A recipe built in code (the piece builder, a test) never passed the loader, so the loader's rules are
                // checked again here, loudly: a NaN or negative dt would bend the field the wrong way silently.
                if (tt.Length == 0) throw new ArgumentException($"loft '{d.Id}' has an empty thetaT (D174)", nameof(d));
                foreach (var sec in tt)
                {
                    if (!float.IsFinite(sec.S) || sec.S < 0f || sec.S > 1f || sec.Keys.Length == 0)
                        throw new ArgumentException($"loft '{d.Id}' thetaT section at s {sec.S} needs s in [0, 1] and at least one key (D174)", nameof(d));
                    foreach (var k in sec.Keys)
                        if (!float.IsFinite(k.Deg) || !float.IsFinite(k.Dt) || k.Dt < 0f)
                            throw new ArgumentException($"loft '{d.Id}' thetaT key ({k.Deg}, {k.Dt}) needs a finite angle and a finite dt >= 0 (D174)", nameof(d));
                }
                _tt = tt.OrderBy(x => x.S)
                        .Select(x => x with { Keys = x.Keys.Select(k => k with { Deg = BodyRules.WrapDeg(k.Deg) }).OrderBy(k => k.Deg).ToArray() })
                        .ToArray();
                _ttMax = _tt.Max(x => x.Keys.Max(k => k.Dt));
            }
            if (d.Bone is not null)
            {
                if (!bones.TryGetValue(d.Bone, out var bs))
                    throw new ArgumentException($"loft '{d.Id}' follows bone '{d.Bone}', which is not in the bone set", nameof(bones));
                // The loft's own frame and ref (BodyRules.ToDef fills them from the bone when the part is
                // silent) decide which way its a axis points; a loft that overrides them gets the bone's curve
                // with its own frame, never the bone's frame under a different name.
                _spine = bs.Mode == d.Frame && bs.Ref == d.Ref ? bs : new BoneSpline(bs.Control, d.Frame, d.Ref);
                _onBone = true;
            }
            else
            {
                if (d.Ctrl.Length < 2)
                    throw new ArgumentException($"loft '{d.Id}' has {d.Ctrl.Length} control points and follows no bone", nameof(d));
                _spine = new BoneSpline(d.Ctrl, d.Frame, d.Ref);
            }
            if (!float.IsFinite(d.T0) || !float.IsFinite(d.T1))
                throw new ArgumentException($"loft '{d.Id}' has a non-finite span", nameof(d));
            _t0 = Clamp01(d.T0);
            _t1 = Clamp01(d.T1);
            if (_t0 != d.T0 || _t1 != d.T1)
                Notices.Add($"[body] loft '{d.Id}' span [{F(d.T0)}, {F(d.T1)}] clamped to [0, 1] (spec 3.2: arc-length fractions)");
            if (_t1 <= _t0)
                throw new ArgumentException($"loft '{d.Id}' span [{F(d.T0)}, {F(d.T1)}] is empty", nameof(d));

            var keys = d.Prof.OrderBy(k => k.S).ToArray();
            if (!keys.SequenceEqual(d.Prof))
                Notices.Add($"[body] loft '{d.Id}' profile keys are not in s order; read sorted");
            if (keys.Length == 0)
            {
                Notices.Add($"[body] loft '{d.Id}' has no profile keys; drawn at the {(_halfMin == HalfMinDefault ? "0.002" : _halfMin.ToString("0.#####", CultureInfo.InvariantCulture))} floor (spec 3.2)");
                keys = [new ProfileKey(0f, _halfMin, _halfMin)];
            }
            var ks = keys.Select(k => k.S).ToArray();
            var ka = keys.Select(k => k.A).ToArray();
            var kb = keys.Select(k => k.B).ToArray();
            var sags = d.Sag.OrderBy(k => k.S).ToArray();
            var ss = sags.Select(k => k.S).ToArray();
            var so = sags.Select(k => k.Off).ToArray();

            _minT = keys.Min(k => MathF.Min(k.A, k.B));
            _maxR = MathF.Max(0.002f, keys.Max(k => MathF.Max(k.A, k.B))) * (1f + MathF.Max(0f, d.Flare));
            // A theta key stands the surface further out, so the largest radius (the LOD2 drop, the thin flag) grows by
            // the largest key; the minimum thickness does not move (a key only thickens, ThetaKey).
            if (_tt is not null) _maxR += _ttMax;

            // Spec 3.2 arc-length resample. Spacing depends on the cell and the MASS/DETAIL fate.
            // FW5 (request WE2a-1): the DETAIL floor is the recipe's (the literal 0.02 unless a finer level lowered it:
            // at held V, cell 0.004, the literal and not the cell set every small loft's station count).
            var spacing = detail
                ? MathF.Max(fl.SpacingMin, MathF.Max(1.4f * cell, 0.8f * _minT))
                : MathF.Max(0.012f, MathF.Min(1.2f * cell, 0.9f * _minT + 0.01f));
            var span = _t1 - _t0;
            var len = _spine.Length * span;
            var rings = Math.Max(6, (int)MathF.Ceiling(len / spacing)) + 1;

            _c = new Vector3[rings];
            _fr = new Frame[rings];
            _a = new float[rings];
            _b = new float[rings];
            _s = new float[rings];
            for (var k = 0; k < rings; k++)
            {
                var s = k / (float)(rings - 1);
                var (c, fr, a, b) = Section(s, ks, ka, kb, ss, so);
                _s[k] = s;
                _c[k] = c;
                _fr[k] = fr;
                _a[k] = a;
                _b[k] = b;
            }

            // Curvature guard (spec 3.2): where max(a, b) * kappa > 0.9, kappa being the discrete turning angle
            // over the segment length, the radius shrinks to satisfy it; otherwise the inner side of a tight
            // bend folds through itself.
            int guarded = 0;
            var minFactor = 1f;
            for (var k = 1; k < rings - 1; k++)
            {
                var d1 = _c[k] - _c[k - 1];
                var d2 = _c[k + 1] - _c[k];
                var l1 = d1.Length();
                var l2 = d2.Length();
                if (l1 < 1e-9f || l2 < 1e-9f) continue;
                var ang = MathF.Atan2(d1.Cross(d2).Length(), d1.Dot(d2));
                var kappa = ang / (0.5f * (l1 + l2));
                var m = MathF.Max(_a[k], _b[k]);
                if (m * kappa <= 0.9f) continue;
                var f = 0.9f / (m * kappa);
                _a[k] = MathF.Max(_halfMin, _a[k] * f);
                _b[k] = MathF.Max(_halfMin, _b[k] * f);
                guarded++;
                minFactor = MathF.Min(minFactor, f);
            }
            if (guarded > 0)
                Notices.Add($"[body] curvature guard: loft '{d.Id}' radius reduced at {guarded} ring(s), down to x{F(minFactor)} (spec 3.2)");

            var last = rings - 1;
            _capS = d.CapStart == CapKind.Flat ? 0f : MathF.Min(_a[0], _b[0]);
            _capE = d.CapEnd == CapKind.Flat ? 0f : MathF.Min(_a[last], _b[last]);

            var segs = rings - 1;
            _mid = new Vector3[segs];
            _half = new float[segs];
            _rMax = new float[segs];
            _rho = new float[segs];
            _mustEval = new bool[segs];
            for (var i = 0; i < segs; i++)
            {
                var segLen = _c[i].DistanceTo(_c[i + 1]);
                _mid[i] = (_c[i] + _c[i + 1]) * 0.5f;
                _half[i] = segLen * 0.5f;
                _rMax[i] = MathF.Max(MathF.Max(_a[i], _b[i]), MathF.Max(_a[i + 1], _b[i + 1]));
                var ccLo = i == 0 ? _capS : MathF.Min(MathF.Min(_a[i], _b[i]), segLen);
                var ccHi = i == segs - 1 ? _capE : MathF.Min(MathF.Min(_a[i + 1], _b[i + 1]), segLen);
                var rMin = MathF.Min(MathF.Min(MathF.Min(_a[i], _b[i]), MathF.Min(_a[i + 1], _b[i + 1])),
                                     MathF.Min(MathF.Max(ccLo, 1e-4f), MathF.Max(ccHi, 1e-4f)));
                _rho[i] = rMin / _rMax[i];
                // A flat end is a max() of the section bound and the end plane, which the ellipsoid cull bound
                // below does not cover; those two segments are always evaluated.
                _mustEval[i] = (i == 0 && d.CapStart == CapKind.Flat) || (i == segs - 1 && d.CapEnd == CapKind.Flat);
            }

            _bounds = ContinuousBounds(ks, ka, kb, ss, so);
        }

        public override BoneSpline Spine => _spine;
        public override Aabb Bounds => _bounds;
        public override float MinThickness => _minT;
        public override float MaxRadius => _maxR;
        public override bool Flat => false;

        /// <summary>
        /// The continuous section at the loft's own s: the spine point and frame, the monotone profile clamped
        /// to 0.002, the root flare, and the sag offset along N (spec 3.2). The curvature guard is a property of
        /// the resampled rings and is applied to them, not here.
        /// </summary>
        private (Vector3 C, Frame Fr, float A, float B) Section(float s, float[] ks, float[] ka, float[] kb, float[] ss, float[] so)
        {
            var bs = _t0 + (_t1 - _t0) * s;
            var fr = _spine.FrameAt(bs);
            var c = _spine.PointAt(bs);
            var a = MathF.Max(_halfMin, Profile.Monotone(ks, ka, s));
            var b = MathF.Max(_halfMin, Profile.Monotone(ks, kb, s));
            if (_d.Flare != 0f)
            {
                var fl = 1f + _d.Flare * (1f - Smooth(0f, 0.12f, s));
                a *= fl;
                b *= fl;
            }
            if (ss.Length > 0) c += fr.N * Profile.Monotone(ss, so, s);
            return (c, fr, a, b);
        }

        // Spec 3.3 promises bounds that do not depend on the cell, while the rings do. So the bounds are taken
        // from a fixed 257-sample walk of the continuous section, each a sphere of its larger half-axis, which
        // holds the ellipse and also a rounded end cap (its length is min(a, b)), plus a small pad for what falls
        // between samples.
        private Aabb ContinuousBounds(float[] ks, float[] ka, float[] kb, float[] ss, float[] so)
        {
            const int n = 256;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = -min;
            for (var k = 0; k <= n; k++)
            {
                var (c, _, a, b) = Section(k / (float)n, ks, ka, kb, ss, so);
                var r = MathF.Max(a, b) + 0.002f + 0.01f * _maxR;
                if (_tt is not null) r += _ttMax;   // D174: the keyed surface stands up to _ttMax beyond the section
                var rv = new Vector3(r, r, r);
                min = min.Min(c - rv);
                max = max.Max(c + rv);
            }
            return Box(min, max);
        }

        public override LoftSection SectionAt(float s)
        {
            s = float.IsFinite(s) ? Clamp01(s) : 0f;
            var segs = _c.Length - 1;
            var x = s * segs;
            var k = Math.Min((int)MathF.Floor(x), segs - 1);
            var f = x - k;
            var fr = _spine.FrameAt(_t0 + (_t1 - _t0) * s);
            return new LoftSection(_c[k].Lerp(_c[k + 1], f), fr, _a[k] + (_a[k + 1] - _a[k]) * f, _b[k] + (_b[k + 1] - _b[k]) * f);
        }

        /// <summary>
        /// D174 (F2c): the theta key value at the loft's own s and section angle atan2(v, u) (degrees from N toward B):
        /// periodic linear interpolation round each section's keys, then linear between the two sections that bracket s
        /// (constant beyond the ends). Deterministic float arithmetic only; at the spine (u = v = 0) the angle reads 0.
        /// </summary>
        private float ThetaDt(float s, double u, double v)
        {
            var tt = _tt!;
            var deg = BodyRules.WrapDeg((float)(Math.Atan2(v, u) * (180.0 / Math.PI)));
            if (tt.Length == 1 || s <= tt[0].S) return KeyAt(tt[0].Keys, deg);
            if (s >= tt[^1].S) return KeyAt(tt[^1].Keys, deg);
            var i = 0;
            while (i + 2 < tt.Length && s >= tt[i + 1].S) i++;
            var f = (s - tt[i].S) / (tt[i + 1].S - tt[i].S);
            var lo = KeyAt(tt[i].Keys, deg);
            return lo + (KeyAt(tt[i + 1].Keys, deg) - lo) * f;
        }

        /// <summary>One section's periodic linear read at <paramref name="deg"/> in [0, 360): keys sorted by angle, the
        /// span from the last key to the first wrapping through 360.</summary>
        private static float KeyAt(ThetaKey[] k, float deg)
        {
            if (k.Length == 1) return k[0].Dt;
            var j = -1;
            for (var x = 0; x < k.Length; x++) if (k[x].Deg <= deg) j = x;
            ThetaKey lo, hi;
            float span, at;
            if (j < 0) { lo = k[^1]; hi = k[0]; span = hi.Deg + 360f - lo.Deg; at = deg + 360f - lo.Deg; }
            else if (j == k.Length - 1) { lo = k[j]; hi = k[0]; span = hi.Deg + 360f - lo.Deg; at = deg - lo.Deg; }
            else { lo = k[j]; hi = k[j + 1]; span = hi.Deg - lo.Deg; at = deg - lo.Deg; }
            return span > 0f ? lo.Dt + (hi.Dt - lo.Dt) * (at / span) : lo.Dt;
        }

        /// <summary>The emitter's read of the keys at a section point (x along N, y along B) of the ring at loft s.</summary>
        private float ThetaDtAt(float s, float x, float y) => _tt is null ? 0f : ThetaDt(s, x, y);

        /// <summary>
        /// The prototype's SegDist (spec 3.3): the IQ ellipsoid bound on the elliptical section interpolated
        /// between rings i and i + 1 in the segment's local (u, v, w). A point past the loft's own end takes that
        /// end's cap: Round and Point are ellipsoid caps of length min(a, b); Flat is the end plane itself,
        /// max(section bound, distance past the plane), so nothing lies below a flat base (P2). A point past an
        /// interior ring takes a ball joint no longer than min(a, b, segLen), which fills only the convex wedge
        /// of a bend and cannot reach past the loft's own end (P2).
        /// </summary>
        private double SegDist(int i, Vector3 p, out float t, out double u, out double v, out double a, out double b)
        {
            var ci = _c[i];
            var dv = _c[i + 1] - ci;
            double dx = dv.X, dy = dv.Y, dz = dv.Z;
            var l2 = dx * dx + dy * dy + dz * dz;
            double px = p.X - (double)ci.X, py = p.Y - (double)ci.Y, pz = p.Z - (double)ci.Z;
            t = l2 > 1e-12 ? (float)Math.Clamp((px * dx + py * dy + pz * dz) / l2, 0.0, 1.0) : 0f;
            double qx = px - dx * t, qy = py - dy * t, qz = pz - dz * t;
            var nn = Unit(_fr[i].N.Lerp(_fr[i + 1].N, t), _fr[i].N);
            var bb = Unit(_fr[i].B.Lerp(_fr[i + 1].B, t), _fr[i].B);
            a = _a[i] + (_a[i + 1] - _a[i]) * (double)t;
            b = _b[i] + (_b[i + 1] - _b[i]) * (double)t;
            double tx, ty, tz;
            if (l2 > 1e-12)
            {
                var l = Math.Sqrt(l2);
                tx = dx / l; ty = dy / l; tz = dz / l;
            }
            else
            {
                tx = _fr[i].T.X; ty = _fr[i].T.Y; tz = _fr[i].T.Z;
            }
            var w = qx * tx + qy * ty + qz * tz;
            u = qx * nn.X + qy * nn.Y + qz * nn.Z;
            v = qx * bb.X + qy * bb.Y + qz * bb.Z;
            // D174 (F2c): a keyed loft's section at this point's angle theta has its half-axes grown by dt(s, theta), so
            // every SECTION term below (the 2D ellipse bound, a round cap's or a ball joint's ellipsoid) reads the grown
            // axes, and a flat end's PLANE term does not: a keyed sleeve still ends at its hem plane. WHY grown axes and
            // not "distance less dt": the ellipsoid terms are lower bounds, loose off their axes, and a loose bound less
            // dt moves the zero set (a neighbouring ring's ball joint read 0.017 where the side read 0.04, so the surface
            // stood 0.026 too far out); a bound on grown axes still has its zero set exactly on the grown section. theta is
            // the angle of this point's (u, v), s the loft's own parameter here, the same function the emitter reads.
            // Every expression is untouched on an unkeyed loft (every enemy).
            if (_tt is not null)
            {
                var dt = ThetaDt(_s[i] + (_s[i + 1] - _s[i]) * t, u, v);
                a += dt;
                b += dt;
            }
            // Between the rings the point lies in the section plane (w is zero by construction, up to rounding),
            // so the section's own 2D bound applies. The ellipsoid form with w ~ 1e-9 would read a point on the
            // spine as the centre of a ball of length cc and return -cc instead of -min(a, b).
            var last = _c.Length - 2;
            if (t > 0f && t < 1f)
            {
                var sec = Ellipse2(u, v, a, b);
                // A Flat end is the half-space behind its end plane intersected with the section, so the plane
                // bounds the inside too: max(section, signed distance to the plane), where that distance is
                // -t*len behind the start plane and (t - 1)*len behind the end plane (q is perpendicular to the
                // segment, so t*len is the exact depth). Bounding only the outside (the |w| branch below) left the
                // field stepping from +eps just past the plane to the section's -min(a, b) just inside it: the
                // wave-1 gate measured +0.0001 against -0.0247 across golem_stone's waist base, a zero set Newton
                // cannot converge to (spec 3.4) and a Surface Nets vertex left 0.05 tiles off the surface. The
                // sign is unchanged everywhere (both terms are negative inside), so P2 and the brute-force section
                // test read exactly as before.
                if (i == 0 && _d.CapStart == CapKind.Flat) sec = Math.Max(sec, -t * Math.Sqrt(l2));
                if (i == last && _d.CapEnd == CapKind.Flat) sec = Math.Max(sec, (t - 1.0) * Math.Sqrt(l2));
                return sec;
            }
            var atStart = i == 0 && t <= 0f;
            var atEnd = i == last && t >= 1f;
            if ((atStart && _d.CapStart == CapKind.Flat) || (atEnd && _d.CapEnd == CapKind.Flat))
                return Math.Max(Ellipse2(u, v, a, b), Math.Abs(w));
            double cc = atStart ? _capS : atEnd ? _capE : Math.Min(Math.Min(a, b), Math.Sqrt(l2));
            cc = Math.Max(cc, 1e-4);
            // At a ring centre the loft is at least min(a, b) deep in the ring's own plane (the prototype's value).
            return Ellipsoid(u, v, w, a, b, cc, -Math.Min(a, b));
        }

        /// <summary>
        /// Walks the segments nearest-first and skips one only when a proven lower bound already exceeds the
        /// best value: outside a segment's bounding sphere the ellipsoid bound is at least
        /// rho * (|p - mid| - half - rMax) with rho = rMin / rMax (k1 &lt;= k0 / rMin and k0 &gt;= |q| / rMax), halved
        /// for the slightly non-orthogonal interpolated axes. So the cull never changes the minimum, and the field
        /// cannot depend on evaluation order.
        /// </summary>
        private int Nearest(Vector3 p, out double best, out float bt, out double bu, out double bv, out double ba, out double bb)
        {
            var segs = _mid.Length;
            // The segment walk runs once per grid cell of the mesher's narrow band; no heap allocation per call.
            Span<double> dm = segs <= 1024 ? stackalloc double[segs] : new double[segs];
            var first = 0;
            for (var i = 0; i < segs; i++)
            {
                double x = p.X - (double)_mid[i].X, y = p.Y - (double)_mid[i].Y, z = p.Z - (double)_mid[i].Z;
                dm[i] = Math.Sqrt(x * x + y * y + z * z) - _half[i] - _rMax[i];
                if (dm[i] < dm[first]) first = i;
            }
            best = SegDist(first, p, out bt, out bu, out bv, out ba, out bb);
            var arg = first;
            for (var i = 0; i < segs; i++)
            {
                if (i == first) continue;
                // A theta key lowers a segment's value by at most _ttMax (D174), so its lower bound drops by as much; the
                // subtraction runs only for a keyed loft, so an enemy's comparison is today's expression exactly.
                if (_tt is null)
                {
                    if (!_mustEval[i] && dm[i] > 0 && 0.5 * _rho[i] * dm[i] > best) continue;
                }
                else
                {
                    // Grown axes (up to _ttMax) widen the bounding sphere and can lower rMin / rMax, so a keyed loft's
                    // bound is the same proof on the grown sphere: rho' = rMin / (rMax + ttMax), dm' = dm - ttMax.
                    var dmT = dm[i] - _ttMax;
                    if (!_mustEval[i] && dmT > 0 && 0.5 * (_rho[i] * _rMax[i] / (_rMax[i] + _ttMax)) * dmT > best) continue;
                }
                var d = SegDist(i, p, out var t, out var u, out var v, out var a, out var b);
                if (d < best)
                {
                    best = d; arg = i; bt = t; bu = u; bv = v; ba = a; bb = b;
                }
            }
            return arg;
        }

        public override float Distance(Vector3 p)
        {
            if (!p.IsFinite()) return FarValue;
            Nearest(p, out var best, out _, out _, out _, out _, out _);
            return Finite(best);
        }

        public override PartLocal Local(Vector3 p)
        {
            if (!p.IsFinite()) return new PartLocal(0f, _onBone ? _t0 : float.NaN, 0f, 1f, Vector3.Zero, 0f);
            var i = Nearest(p, out _, out var t, out var u, out var v, out var a, out var b);
            var s = _s[i] + (_s[i + 1] - _s[i]) * t;
            return LoftLocal(s, u, v, a, b);
        }

        /// <summary>
        /// A loft's region coordinates: s, the bone's s (T0 + (T1 - T0) s when it follows a bone), and
        /// cos(theta) with theta = atan2(v, u) measured from N (spec 3.2). The local x/y/z of a loft are
        /// (2s - 1, u/a, v/b): x runs along the spine, y and z are the normalised section axes, so rYZ is the
        /// normalised section radius, as it is about a blob's x axis, and a mirror's negation of local z matches
        /// the reversed B axis of a mirrored loft.
        /// </summary>
        private PartLocal LoftLocal(float s, double u, double v, double a, double b)
        {
            var r = Math.Sqrt(u * u + v * v);
            var cos = r > 1e-12 ? (float)(u / r) : 1f;
            var ly = (float)(u / a);
            var lz = (float)(v / b);
            var bone = _onBone ? _t0 + (_t1 - _t0) * s : float.NaN;
            return new PartLocal(s, bone, 0f, cos, new Vector3(2f * s - 1f, ly, lz), MathF.Sqrt(ly * ly + lz * lz));
        }

        /// <summary>
        /// Spec 3.5 loft emitter: a ring grid of k = clamp(round(2 pi maxR / edge), ringMin, ringMax) vertices
        /// (edge = 1.6 cell), scaled by ringScale and never below 5, on the superellipse section
        /// (a spow(cos, 2/n), b spow(sin, 2/n)); Round caps shrink as sqrt(1 - u^2) over 4 rings, Point caps
        /// linearly over 2, Flat caps have none; a pole closes each end.
        /// </summary>
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale)
            => Emit(cell, ringMin, ringMax, ringScale, EmitSwitches.Default);

        /// <summary>
        /// The loft emitter with a recipe's switches (task F2c; spec 5.12.1-5.12.2, D144, D174). With
        /// <see cref="EmitSwitches.Default"/> and no theta keys every number below is today's, in today's order, so an
        /// enemy loft is byte-identical. The switches:
        /// <list type="bullet">
        /// <item><c>ringMax</c> arrives lifted on a finer level (the mesher passes the recipe's RingMax);</item>
        /// <item><c>RingSnap</c> rounds the ring count to a multiple (held blanks: 4), so a vertex sits on every corner
        ///   of a diamond section, at theta 0, 90, 180 and 270;</item>
        /// <item><c>CreaseDeg</c>, the crease-loop mode: at every face edge of the section (its four axis corners when
        ///   superN &lt; 2, its four diagonal corners when superN &gt; 2, none on an ellipse) the corner itself and two
        ///   rows each side at the crease band and 0.3 of it, by arc length; and two rings inside every flat end at the
        ///   same distances. The band is one cell of the level being meshed (a loft carries no bevel field), held under a
        ///   quarter of the section's smaller half-axis so the rows never cross a face. The added rows do not depend on
        ///   the ring count, so a crease survives LOD1's ring scale; normals are <see cref="CreaseNormals"/>;</item>
        /// <item>theta keys (D174): each ring vertex sits on its section with the half-axes grown by dt(s, theta) (a cap
        ///   ring by dt times its shrink), and a round or point cap is lengthened by the end's mean dt, which is what the
        ///   keyed field draws.</item>
        /// </list>
        /// </summary>
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale, EmitSwitches sw)
        {
            ArgumentNullException.ThrowIfNull(sw);
            var edge = 1.6f * cell;
            var maxR = 0f;
            for (var i = 0; i < _a.Length; i++) maxR = MathF.Max(maxR, MathF.Max(_a[i], _b[i]));
            var lo = Math.Min(ringMin, ringMax);
            var hi = Math.Max(ringMin, ringMax);
            var k0 = edge > 0f ? Math.Clamp((int)MathF.Round(MathF.Tau * maxR / edge), lo, hi) : hi;
            var k = LodRingCount(k0, ringScale, LodRingFloor);
            if (sw.RingSnap is { } snap && snap > 1) k = Math.Max(snap, (int)MathF.Round(k / (float)snap) * snap);
            var crease = sw.CreaseDeg is { } creaseDeg && creaseDeg > 0f;

            var e = 2f / (_d.SuperN > 0f && float.IsFinite(_d.SuperN) ? _d.SuperN : 2f);
            var n = _c.Length;
            // The crease band (see above), from the mean section, so the rows sit at one parameter on every ring and the
            // ring grid stays a grid.
            var aRep = 0f; var bRep = 0f;
            for (var i = 0; i < n; i++) { aRep += _a[i]; bRep += _b[i]; }
            aRep /= n; bRep /= n;
            var band = MathF.Min(cell, 0.25f * MathF.Min(aRep, bRep));

            float[] ths;
            if (!crease)
            {
                ths = new float[k];
                for (var j = 0; j < k; j++) ths[j] = MathF.Tau * j / k;
            }
            else ths = CreaseThetas(k, aRep, bRep, e, band);
            var kk = ths.Length;

            var rings = new List<(Vector3 C, Vector3 N, Vector3 B, float A, float Bb, float S, float Ra, float Rb, float Sc)>();
            float EndMeanDt(float s)
            {
                var sum = 0f;
                foreach (var th in ths) sum += ThetaDtAt(s, MathF.Cos(th), MathF.Sin(th));
                return sum / ths.Length;
            }
            void Cap(bool start)
            {
                var kind = start ? _d.CapStart : _d.CapEnd;
                if (kind == CapKind.Flat) return;
                var i = start ? 0 : n - 1;
                var dir = start ? -_fr[0].T : _fr[n - 1].T;
                var capLen = start ? _capS : _capE;
                if (_tt is not null) capLen += EndMeanDt(start ? 0f : 1f);
                var steps = kind == CapKind.Point ? 2 : 4;
                var list = new List<(Vector3, Vector3, Vector3, float, float, float, float, float, float)>();
                for (var st = 1; st <= steps; st++)
                {
                    var u = st / (float)steps * 0.96f;
                    var sc = kind == CapKind.Point ? 1f - u : MathF.Sqrt(MathF.Max(0f, 1f - u * u));
                    list.Add((_c[i] + dir * capLen * u, _fr[i].N, _fr[i].B, _a[i] * sc, _b[i] * sc, start ? 0f : 1f, _a[i], _b[i], sc));
                }
                if (start) { list.Reverse(); rings.InsertRange(0, list); }
                else rings.AddRange(list);
            }
            for (var i = 0; i < n; i++) rings.Add((_c[i], _fr[i].N, _fr[i].B, _a[i], _b[i], _s[i], _a[i], _b[i], 1f));
            if (crease) CreaseEndRings(rings, band);
            Cap(true);
            Cap(false);

            var mb = new MeshBuild();
            foreach (var r in rings)
                for (var j = 0; j < kk; j++)
                {
                    var th = ths[j];
                    var x = r.A * SPow(MathF.Cos(th), e);
                    var y = r.Bb * SPow(MathF.Sin(th), e);
                    if (_tt is not null) (x, y) = Grown(x, y, r.A, r.Bb, ThetaDtAt(r.S, x, y) * r.Sc);
                    mb.Add(r.C + r.N * x + r.B * y, LoftLocal(r.S, x, y, r.Ra, r.Rb));
                }
            var rc = rings.Count;
            for (var i = 0; i < rc - 1; i++)
                for (var j = 0; j < kk; j++)
                {
                    var j1 = (j + 1) % kk;
                    mb.Tri(i * kk + j, (i + 1) * kk + j, (i + 1) * kk + j1);
                    mb.Tri(i * kk + j, (i + 1) * kk + j1, i * kk + j1);
                }
            var first = rings[0];
            var lastR = rings[^1];
            var capS = _capS; var capE = _capE;
            if (_tt is not null)
            {
                if (_d.CapStart != CapKind.Flat) capS += EndMeanDt(0f);
                if (_d.CapEnd != CapKind.Flat) capE += EndMeanDt(1f);
            }
            var p0 = mb.Add(_d.CapStart == CapKind.Flat ? first.C : _c[0] - _fr[0].T * capS, LoftLocal(0f, 0, 0, 1, 1) with { L = new Vector3(-1f, 0f, 0f) });
            var p1 = mb.Add(_d.CapEnd == CapKind.Flat ? lastR.C : _c[n - 1] + _fr[n - 1].T * capE, LoftLocal(1f, 0, 0, 1, 1) with { L = new Vector3(1f, 0f, 0f) });
            for (var j = 0; j < kk; j++)
            {
                var j1 = (j + 1) % kk;
                // The ring grid walks ring 0 as j1 -> j and the last ring as j -> j1; each pole runs the other way.
                mb.Tri(p0, j, j1);
                mb.Tri(p1, (rc - 1) * kk + j1, (rc - 1) * kk + j);
            }
            Orient(this, mb.Mesh);
            if (crease) CreaseNormals(this, mb.Mesh, sw.CreaseDeg!.Value, gradientWhenSmooth: false);
            else SmoothNormals(this, mb.Mesh);
            return mb.Mesh;
        }

        /// <summary>A section point (x, y) of half-axes (a, b) moved onto the section whose half-axes are grown by
        /// <paramref name="dt"/>, the section the keyed field reads at that angle (D174).</summary>
        private static (float, float) Grown(float x, float y, float a, float b, float dt)
            => dt > 0f && a > 0f && b > 0f ? (x * (a + dt) / a, y * (b + dt) / b) : (x, y);

        /// <summary>
        /// The crease-loop section angles (spec 5.12.2; F2c): the k uniform parameters plus, at every face edge of the
        /// section, the corner and two parameters each side whose arc length from it is the band and 0.3 of the band,
        /// measured on the mean section by a fixed 4096-step march (deterministic), merged where closer than 1e-5 rad.
        /// </summary>
        private float[] CreaseThetas(int k, float a, float b, float e, float band)
        {
            var list = new List<float>(k + 20);
            for (var j = 0; j < k; j++) list.Add(MathF.Tau * j / k);
            var n = _d.SuperN > 0f && float.IsFinite(_d.SuperN) ? _d.SuperN : 2f;
            float[] corners = n < 2f - 1e-3f ? [0f, 0.5f * MathF.PI, MathF.PI, 1.5f * MathF.PI]
                            : n > 2f + 1e-3f ? [0.25f * MathF.PI, 0.75f * MathF.PI, 1.25f * MathF.PI, 1.75f * MathF.PI]
                            : [];
            Vector2 P(float th) => new(a * SPow(MathF.Cos(th), e), b * SPow(MathF.Sin(th), e));
            const int Steps = 4096;
            var step = MathF.Tau / Steps;
            float Along(float from, float dir, float target)
            {
                // Arc length from the corner, marched at most an eighth of a turn (half the way to the next corner).
                var acc = 0f;
                var prev = P(from);
                for (var i = 1; i <= Steps / 8; i++)
                {
                    var th = from + dir * step * i;
                    var cur = P(th);
                    var d = (cur - prev).Length();
                    if (acc + d >= target)
                        return th - dir * step * (1f - (d > 0f ? (target - acc) / d : 0f));
                    acc += d;
                    prev = cur;
                }
                return from + dir * step * (Steps / 8);
            }
            foreach (var c in corners)
            {
                list.Add(c);
                if (!(band > 0f)) continue;
                foreach (var dist in new[] { band, 0.3f * band })
                    foreach (var dir in new[] { 1f, -1f })
                    {
                        var th = Along(c, dir, dist) % MathF.Tau;
                        if (th < 0f) th += MathF.Tau;
                        list.Add(th);
                    }
            }
            list.Sort();
            var merged = new List<float>(list.Count);
            foreach (var th in list)
                if (merged.Count == 0 || th - merged[^1] > 1e-5f) merged.Add(th);
            if (merged.Count > 1 && merged[0] + MathF.Tau - merged[^1] <= 1e-5f) merged.RemoveAt(merged.Count - 1);
            return merged.ToArray();
        }

        /// <summary>
        /// The crease-loop rings inside each flat end (spec 5.12.2; F2c): two rings at the band and 0.3 of it from the end
        /// plane, read off the resampled rings by linear interpolation in s (the frame from the spine, as every ring's
        /// is), and only where they fall strictly between the end ring and its neighbour, so the ring order holds.
        /// </summary>
        private void CreaseEndRings(List<(Vector3 C, Vector3 N, Vector3 B, float A, float Bb, float S, float Ra, float Rb, float Sc)> rings, float band)
        {
            var len = _spine.Length * (_t1 - _t0);
            if (!(band > 0f) || !(len > 0f)) return;
            var n = _c.Length;
            (Vector3, Vector3, Vector3, float, float, float, float, float, float) At(float s)
            {
                var segs = n - 1;
                var x = s * segs;
                var kx = Math.Min((int)MathF.Floor(x), segs - 1);
                var f = x - kx;
                var fr = _spine.FrameAt(_t0 + (_t1 - _t0) * s);
                var a = _a[kx] + (_a[kx + 1] - _a[kx]) * f;
                var b = _b[kx] + (_b[kx + 1] - _b[kx]) * f;
                return (_c[kx].Lerp(_c[kx + 1], f), fr.N, fr.B, a, b, s, a, b, 1f);
            }
            // The end rings sit at the ring list's ends (the caps are added after this), so the start's are inserted at
            // index 1 (nearest the end first, then the farther one before it) and the end's before the last ring.
            if (_d.CapEnd == CapKind.Flat)
                foreach (var d in new[] { band, 0.3f * band })
                {
                    var s = 1f - d / len;
                    if (s > _s[n - 2] && s < 1f) rings.Insert(rings.Count - 1, At(s));
                }
            if (_d.CapStart == CapKind.Flat)
                foreach (var d in new[] { band, 0.3f * band })
                {
                    var s = d / len;
                    if (s > 0f && s < _s[1]) rings.Insert(1, At(s));
                }
        }
    }

    // =====================================================================================================
    // Blob (spec 3.3, 3.5)
    // =====================================================================================================

    private sealed class BlobPart : Shape
    {
        private readonly BlobDef _d;
        private readonly Basis _r, _rt;
        private readonly Vector3 _radii;
        private readonly bool _ellipsoid;
        private readonly Aabb _bounds;

        public BlobPart(BlobDef d, DetailFloors? floors = null) : base(d)
        {
            _d = d;
            if (!d.Center.IsFinite() || !d.Radii.IsFinite() || !float.IsFinite(d.E))
                throw new ArgumentException($"blob '{d.Id}' has a non-finite centre, radii or exponent", nameof(d));
            // A zero radius would divide by zero; the loft's 0.002 floor (spec 3.2) is the floor here too - the recipe's
            // on a DETAIL bake (FW5, request WE2a-1), the literal everywhere else.
            var hm = (floors ?? DetailFloors.Default).HalfMin;
            _radii = new Vector3(MathF.Max(hm, MathF.Abs(d.Radii.X)), MathF.Max(hm, MathF.Abs(d.Radii.Y)), MathF.Max(hm, MathF.Abs(d.Radii.Z)));
            if (_radii != d.Radii) Notices.Add($"[body] blob '{d.Id}' radii {d.Radii} read as {_radii} (positive, at least {(hm == HalfMinDefault ? "0.002" : hm.ToString("0.#####", CultureInfo.InvariantCulture))})");
            _r = new Basis(d.Rot.Normalized());
            _rt = _r.Transposed();
            _ellipsoid = MathF.Abs(d.E - 2f) < 1e-3f;
            // The superellipsoid lies inside its local box for every exponent, so the rotated box holds it.
            var ext = RotatedExtent(_r, _radii);
            _bounds = Box(d.Center - ext, d.Center + ext);
        }

        public override Aabb Bounds => _bounds;
        public override float MinThickness => MathF.Min(_radii.X, MathF.Min(_radii.Y, _radii.Z));
        public override float MaxRadius => MathF.Max(_radii.X, MathF.Max(_radii.Y, _radii.Z));
        public override bool Flat => false;

        private Vector3 ToLocal(Vector3 p) => _rt * (p - _d.Center);

        /// <summary>Spec 3.3: e = 2 is IQ's ellipsoid bound; otherwise (sum |q/R|^e)^(1/e) - 1 times the
        /// min radius. The power sum is taken relative to its largest term so a far point cannot overflow.</summary>
        public override float Distance(Vector3 p)
        {
            if (!p.IsFinite()) return FarValue;
            var q = ToLocal(p);
            if (_ellipsoid) return Finite(Ellipsoid(q.X, q.Y, q.Z, _radii.X, _radii.Y, _radii.Z, -MinThickness));
            double e = _d.E > 0f ? _d.E : 2.0;
            double x = Math.Abs(q.X / (double)_radii.X), y = Math.Abs(q.Y / (double)_radii.Y), z = Math.Abs(q.Z / (double)_radii.Z);
            var m = Math.Max(x, Math.Max(y, z));
            double norm;
            if (m <= 0) norm = 0;
            else norm = m * Math.Pow(Math.Pow(x / m, e) + Math.Pow(y / m, e) + Math.Pow(z / m, e), 1.0 / e);
            return Finite((norm - 1.0) * MinThickness);
        }

        public override PartLocal Local(Vector3 p)
        {
            var q = p.IsFinite() ? ToLocal(p) : Vector3.Zero;
            return PointLocal(q / _radii);
        }

        /// <summary>Spec 3.5 blob emitter: latitude/longitude, lon = clamp(round(2 pi R / edge), 8, 24) (the
        /// ring count ringScale acts on, never below 5), lat = max(4, lon/2), superellipsoid mapping.</summary>
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale)
            => Emit(cell, ringMin, ringMax, ringScale, EmitSwitches.Default);

        /// <summary>The blob emitter with a recipe's switches (F2c): the longitude cap is <c>sw.BlobMax</c>, today's 24
        /// unless a finer level lifted it (fact 169). Nothing else changes.</summary>
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale, EmitSwitches sw)
        {
            ArgumentNullException.ThrowIfNull(sw);
            var edge = 1.6f * cell;
            var r = MaxRadius;
            var lon0 = edge > 0f ? Math.Clamp((int)MathF.Round(MathF.Tau * r / edge), 8, sw.BlobMax) : sw.BlobMax;
            var lon = LodRingCount(lon0, ringScale, LodRingFloor);
            var lat = Math.Max(4, lon / 2);
            var e = 2f / (_d.E > 0f ? _d.E : 2f);
            var mb = new MeshBuild();
            Vector3 W(Vector3 l) => _d.Center + _r * l;
            for (var i = 1; i < lat; i++)
            {
                var phi = -MathF.PI / 2f + MathF.PI * i / lat;
                for (var j = 0; j < lon; j++)
                {
                    var lam = MathF.Tau * j / lon;
                    var l = new Vector3(_radii.X * SPow(MathF.Cos(phi), e) * SPow(MathF.Cos(lam), e),
                                        _radii.Y * SPow(MathF.Sin(phi), e),
                                        _radii.Z * SPow(MathF.Cos(phi), e) * SPow(MathF.Sin(lam), e));
                    mb.Add(W(l), PointLocal(l / _radii));
                }
            }
            var bot = mb.Add(W(new Vector3(0f, -_radii.Y, 0f)), PointLocal(new Vector3(0f, -1f, 0f)));
            var top = mb.Add(W(new Vector3(0f, _radii.Y, 0f)), PointLocal(new Vector3(0f, 1f, 0f)));
            for (var i = 0; i < lat - 2; i++)
                for (var j = 0; j < lon; j++)
                {
                    var j1 = (j + 1) % lon;
                    mb.Tri(i * lon + j, (i + 1) * lon + j, (i + 1) * lon + j1);
                    mb.Tri(i * lon + j, (i + 1) * lon + j1, i * lon + j1);
                }
            for (var j = 0; j < lon; j++)
            {
                var j1 = (j + 1) % lon;
                mb.Tri(bot, j, j1);
                mb.Tri(top, (lat - 2) * lon + j1, (lat - 2) * lon + j);
            }
            Orient(this, mb.Mesh);
            SmoothNormals(this, mb.Mesh);
            return mb.Mesh;
        }
    }

    // =====================================================================================================
    // Slab (spec 3.3, 3.5)
    // =====================================================================================================

    private sealed class SlabPart : Shape
    {
        private readonly SlabDef _d;
        private readonly Basis _r, _rt;
        private readonly Vector3 _half;
        private readonly float _bevel;
        private readonly Aabb _bounds;

        public SlabPart(SlabDef d, DetailFloors? floors = null) : base(d)
        {
            _d = d;
            if (!d.Center.IsFinite() || !d.Half.IsFinite() || !float.IsFinite(d.Bevel) || !float.IsFinite(d.Taper))
                throw new ArgumentException($"slab '{d.Id}' has a non-finite field", nameof(d));
            // The half-extent floor: the recipe's on a DETAIL bake (FW5, request WE2a-1), the literal 0.002 everywhere else.
            var hm = (floors ?? DetailFloors.Default).HalfMin;
            _half = new Vector3(MathF.Max(hm, MathF.Abs(d.Half.X)), MathF.Max(hm, MathF.Abs(d.Half.Y)), MathF.Max(hm, MathF.Abs(d.Half.Z)));
            if (_half != d.Half) Notices.Add($"[body] slab '{d.Id}' half {d.Half} read as {_half} (positive, at least {(hm == HalfMinDefault ? "0.002" : hm.ToString("0.#####", CultureInfo.InvariantCulture))})");
            // A bevel wider than the box would turn its inner box inside out; it is held to the thinnest half.
            _bevel = Math.Clamp(d.Bevel, 0f, MathF.Min(_half.X, MathF.Min(_half.Y, _half.Z)));
            if (_bevel != d.Bevel) Notices.Add($"[body] slab '{d.Id}' bevel {F(d.Bevel)} clamped to {F(_bevel)} (0 to its thinnest half)");
            _r = new Basis(d.Rot.Normalized());
            _rt = _r.Transposed();
            var t = 1f + MathF.Abs(d.Taper);
            var ext = RotatedExtent(_r, new Vector3(_half.X * t, _half.Y, _half.Z * t));
            _bounds = Box(d.Center - ext, d.Center + ext);
        }

        public override Aabb Bounds => _bounds;
        public override float MinThickness => MathF.Min(_half.X, MathF.Min(_half.Y, _half.Z));
        public override float MaxRadius => MathF.Max(_half.X, MathF.Max(_half.Y, _half.Z)) * (1f + MathF.Abs(_d.Taper));
        public override bool Flat => false;

        private Vector3 ToLocal(Vector3 p) => _rt * (p - _d.Center);

        /// <summary>The tapered half extents at local y: x and z scale by 1 - T at y = -h and 1 + T at y = +h.</summary>
        private Vector3 HalfAt(float y)
        {
            var f = 1f + _d.Taper * Clamp01((y / _half.Y + 1f) * 0.5f) * 2f - _d.Taper;
            return new Vector3(_half.X * f, _half.Y, _half.Z * f);
        }

        /// <summary>Spec 3.3: a rounded box with taper, outside + inside - bevel.</summary>
        public override float Distance(Vector3 p)
        {
            if (!p.IsFinite()) return FarValue;
            var q = ToLocal(p);
            var h = HalfAt(q.Y);
            double dx = Math.Abs((double)q.X) - Math.Max(0.0, h.X - _bevel);
            double dy = Math.Abs((double)q.Y) - Math.Max(0.0, h.Y - _bevel);
            double dz = Math.Abs((double)q.Z) - Math.Max(0.0, h.Z - _bevel);
            double ox = Math.Max(dx, 0), oy = Math.Max(dy, 0), oz = Math.Max(dz, 0);
            var outside = Math.Sqrt(ox * ox + oy * oy + oz * oz);
            var inside = Math.Min(Math.Max(dx, Math.Max(dy, dz)), 0.0);
            return Finite(outside + inside - _bevel);
        }

        public override PartLocal Local(Vector3 p)
        {
            var q = p.IsFinite() ? ToLocal(p) : Vector3.Zero;
            return PointLocal(q / _half);
        }

        /// <summary>
        /// Spec 3.5 slab emitter: a subdivided cube, n = clamp(round(2 |half| / edge), 3, 10) per face edge,
        /// projected onto the rounded tapered box, normals from the slab's own gradient. The six faces share
        /// their edge vertices (one vertex per surface lattice point), so the mesh is closed by index.
        ///
        /// n is the slab's ring count for spec 3.1's LOD clause ("detail ring counts x lod1RingScale (minimum
        /// 5)"): a section of the subdivided cube round any axis crosses the four side faces, n lattice steps
        /// each, so it is a ring of 4n vertices, and n is what the LOD scale thins. The 5-vertex floor on that
        /// ring is 4n >= 5, n >= <see cref="SlabLodFloor"/>. At LOD0 the scale is 1 and n is exactly the spec 3.5
        /// value (>= 3 > the floor), so LOD0 is untouched; the clause removes only LOD1/LOD2 lattice points.
        /// </summary>
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale)
            => Emit(cell, ringMin, ringMax, ringScale, EmitSwitches.Default);

        /// <summary>
        /// The slab emitter with a recipe's switches (task F2c; spec 5.12.2, fact 169). The subdivision cap is
        /// <c>sw.SlabMax</c> (today's 10 unless a finer level lifted it). With <c>CreaseDeg</c> set it is the crease-loop
        /// emitter: on every axis the lattice gains two rows inside each end, at <c>bevel</c> and at 0.3 x bevel from the
        /// face (<see cref="CreaseAxis"/>), so a rolled edge's curvature lives in a strip one bevel wide instead of one
        /// face quad wide; on the rounded box a row at bevel is the line where the flat face meets the roll, so the face
        /// stays flat to its edge. Normals are then the crease normals (<see cref="CreaseNormals"/>): a roll whose rows
        /// turn less than the threshold stays one smooth highlight, and a hard corner (bevel 0) splits. The added rows do
        /// not depend on n, so the crease survives LOD1's ring scale. Without the switch this is today's emitter, every
        /// statement as it was, so an enemy slab is byte-identical.
        /// </summary>
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale, EmitSwitches sw)
        {
            ArgumentNullException.ThrowIfNull(sw);
            var edge = 1.6f * cell;
            var n0 = edge > 0f ? Math.Clamp((int)MathF.Round(_half.Length() * 2f / edge), 3, sw.SlabMax) : sw.SlabMax;
            var n = LodRingCount(n0, ringScale, SlabLodFloor);
            if (sw.CreaseDeg is { } creaseDeg && creaseDeg > 0f) return EmitCrease(n, creaseDeg);
            var mb = new MeshBuild();
            var index = new Dictionary<(int, int, int), int>();
            int V(int ix, int iy, int iz)
            {
                if (index.TryGetValue((ix, iy, iz), out var at)) return at;
                var cube = new Vector3(-1f + 2f * ix / n, -1f + 2f * iy / n, -1f + 2f * iz / n);
                var h = HalfAt(cube.Y * _half.Y);
                var inner = new Vector3(MathF.Max(0f, h.X - _bevel), MathF.Max(0f, h.Y - _bevel), MathF.Max(0f, h.Z - _bevel));
                var pt = cube * h;
                var cl = pt.Clamp(-inner, inner);
                var dir = pt - cl;
                var q = cl + (dir.LengthSquared() > 1e-12f ? dir.Normalized() * _bevel : Vector3.Zero);
                at = mb.Add(_d.Center + _r * q, PointLocal(q / _half));
                index[(ix, iy, iz)] = at;
                return at;
            }
            for (var axis = 0; axis < 3; axis++)
                for (var side = 0; side <= n; side += n)
                    for (var i = 0; i < n; i++)
                        for (var j = 0; j < n; j++)
                        {
                            int Key(int di, int dj)
                            {
                                var c = new int[3];
                                c[axis] = side;
                                c[(axis + 1) % 3] = i + di;
                                c[(axis + 2) % 3] = j + dj;
                                return V(c[0], c[1], c[2]);
                            }
                            var a = Key(0, 0); var b = Key(0, 1); var c2 = Key(1, 0); var d = Key(1, 1);
                            // (axis, axis+1, axis+2) is right-handed, so (a, c2, d) faces +axis: the far face
                            // keeps it and the near face (side 0) takes the reverse.
                            if (side == n) { mb.Tri(a, c2, d); mb.Tri(a, d, b); }
                            else { mb.Tri(a, d, c2); mb.Tri(a, b, d); }
                        }
            Orient(this, mb.Mesh);
            var hg = GradStep(this);
            for (var i = 0; i < mb.Mesh.Positions.Count; i++)
                mb.Mesh.Normals[i] = Unit(Gradient(this, mb.Mesh.Positions[i], hg), new Vector3(0f, 1f, 0f));
            return mb.Mesh;
        }

        /// <summary>
        /// The crease-loop slab (spec 5.12.2; F2c): today's subdivided cube on per-axis row lists (the n uniform steps
        /// plus <see cref="CreaseAxis"/>'s rows), the same projection onto the rounded tapered box, the same face
        /// winding, then the crease normals. Under a taper the rows sit at the untapered half's fraction (the taper
        /// scales x and z by height, and a row is a lattice line, so it scales with them).
        /// </summary>
        private PartMesh EmitCrease(int n, float creaseDeg)
        {
            var rows = new[] { CreaseAxis(n, _bevel, _half.X), CreaseAxis(n, _bevel, _half.Y), CreaseAxis(n, _bevel, _half.Z) };
            var mb = new MeshBuild();
            var index = new Dictionary<(int, int, int), int>();
            int V(int ix, int iy, int iz)
            {
                if (index.TryGetValue((ix, iy, iz), out var at)) return at;
                var cube = new Vector3(rows[0][ix], rows[1][iy], rows[2][iz]);
                var h = HalfAt(cube.Y * _half.Y);
                var inner = new Vector3(MathF.Max(0f, h.X - _bevel), MathF.Max(0f, h.Y - _bevel), MathF.Max(0f, h.Z - _bevel));
                var pt = cube * h;
                var cl = pt.Clamp(-inner, inner);
                var dir = pt - cl;
                var q = cl + (dir.LengthSquared() > 1e-12f ? dir.Normalized() * _bevel : Vector3.Zero);
                at = mb.Add(_d.Center + _r * q, PointLocal(q / _half));
                index[(ix, iy, iz)] = at;
                return at;
            }
            for (var axis = 0; axis < 3; axis++)
            {
                var a1 = (axis + 1) % 3; var a2 = (axis + 2) % 3;
                var last = rows[axis].Length - 1;
                for (var side = 0; side <= last; side += last)
                    for (var i = 0; i < rows[a1].Length - 1; i++)
                        for (var j = 0; j < rows[a2].Length - 1; j++)
                        {
                            int Key(int di, int dj)
                            {
                                var c = new int[3];
                                c[axis] = side;
                                c[a1] = i + di;
                                c[a2] = j + dj;
                                return V(c[0], c[1], c[2]);
                            }
                            var a = Key(0, 0); var b = Key(0, 1); var c2 = Key(1, 0); var d = Key(1, 1);
                            if (side == last) { mb.Tri(a, c2, d); mb.Tri(a, d, b); }
                            else { mb.Tri(a, d, c2); mb.Tri(a, b, d); }
                        }
            }
            Orient(this, mb.Mesh);
            CreaseNormals(this, mb.Mesh, creaseDeg, gradientWhenSmooth: true);
            return mb.Mesh;
        }
    }

    // =====================================================================================================
    // Facet (spec 3.3, 3.5)
    // =====================================================================================================

    private sealed class FacetPart : Shape
    {
        private readonly FacetDef _d;
        private readonly Basis _r, _rt;
        private readonly int _n;
        private readonly Vector3[] _ring;                  // local ring vertices at y = 0 (radius jittered)
        private readonly float _hd, _tipTop, _tipBot;
        private readonly float _radius;                    // the authored radius at the half-extent floor (FW5, WE2a-1)
        private readonly (Vector3 N, float O)[] _planes;  // local half-spaces n . q <= o
        private readonly Aabb _bounds;
        private readonly float _maxRing;

        public FacetPart(FacetDef d, DetailFloors? floors = null) : base(d)
        {
            _d = d;
            if (!d.Center.IsFinite() || !float.IsFinite(d.Radius) || !float.IsFinite(d.HalfDepth) || !float.IsFinite(d.Jitter)
                || !float.IsFinite(d.TipTop) || !float.IsFinite(d.TipBottom))
                throw new ArgumentException($"facet '{d.Id}' has a non-finite field", nameof(d));
            _n = Math.Max(3, d.Sides);
            if (_n != d.Sides) Notices.Add($"[body] facet '{d.Id}' has {d.Sides} sides; drawn with 3");
            // The half-extent floor on the half depth and the radius: the recipe's on a DETAIL bake (FW5, request
            // WE2a-1: a serration's tooth is thinner than 0.002 at held V), the literal 0.002 everywhere else.
            var hm = (floors ?? DetailFloors.Default).HalfMin;
            _hd = MathF.Max(hm, MathF.Abs(d.HalfDepth));
            _tipTop = MathF.Max(0f, d.TipTop);
            _tipBot = MathF.Max(0f, d.TipBottom);
            _r = new Basis(d.Rot.Normalized());
            _rt = _r.Transposed();
            var radius = MathF.Max(hm, MathF.Abs(d.Radius));
            _radius = radius;

            // Per-vertex radius jitter 1 + Jitter (2 Hash01(id:i) - 1) (spec 3.5). The key is the AUTHORED id:
            // a mirrored twin (".L") hashes its ".R" id and reads vertex (n - i) mod n, because the mirror flips
            // local z and so maps ring angle theta_i onto -theta_i. The twin is then the exact mirror image,
            // which is what BodyRules.Mirror promises and what the resolver's symmetry rule assumes of a
            // mirrored pair (spec 2.10 step 6); a midline facet with jitter is asymmetric, as the rule says.
            var (key, mirrored) = AuthoredId(d.Id);
            _ring = new Vector3[_n];
            _maxRing = 0f;
            for (var i = 0; i < _n; i++)
            {
                var src = mirrored ? (_n - i) % _n : i;
                var jit = 1f + d.Jitter * (2f * StableSeed.Hash01($"{key}:{src.ToString(CultureInfo.InvariantCulture)}") - 1f);
                var ri = MathF.Max(hm, radius * jit);
                var th = MathF.Tau * i / _n;
                _ring[i] = new Vector3(ri * MathF.Cos(th), 0f, ri * MathF.Sin(th));
                _maxRing = MathF.Max(_maxRing, ri);
            }

            var planes = new List<(Vector3, float)>();
            var top = new Vector3(0f, _hd + _tipTop, 0f);
            var bot = new Vector3(0f, -_hd - _tipBot, 0f);
            for (var i = 0; i < _n; i++)
            {
                var a = _ring[i];
                var b = _ring[(i + 1) % _n];
                // Side plane: the edge's outward perpendicular in xz.
                var e = b - a;
                var nrm = new Vector3(e.Z, 0f, -e.X);
                if (nrm.Dot(a + b) < 0f) nrm = -nrm;
                nrm = Unit(nrm, new Vector3(1f, 0f, 0f));
                planes.Add((nrm, nrm.Dot(a)));
                if (_tipTop > 0f) planes.Add(PlaneThrough(a + new Vector3(0f, _hd, 0f), b + new Vector3(0f, _hd, 0f), top));
                if (_tipBot > 0f) planes.Add(PlaneThrough(a - new Vector3(0f, _hd, 0f), b - new Vector3(0f, _hd, 0f), bot));
            }
            if (_tipTop <= 0f) planes.Add((new Vector3(0f, 1f, 0f), _hd));
            if (_tipBot <= 0f) planes.Add((new Vector3(0f, -1f, 0f), _hd));
            _planes = planes.ToArray();

            var ext = RotatedExtent(_r, new Vector3(_maxRing, _hd + MathF.Max(_tipTop, _tipBot), _maxRing));
            _bounds = Box(d.Center - ext, d.Center + ext);
        }

        /// <summary>The plane through a, b and the apex, oriented away from the local origin.</summary>
        private static (Vector3, float) PlaneThrough(Vector3 a, Vector3 b, Vector3 apex)
        {
            var n = (b - a).Cross(apex - a);
            n = Unit(n, new Vector3(0f, 1f, 0f));
            if (n.Dot(a) < 0f) n = -n;
            return (n, n.Dot(a));
        }

        public override Aabb Bounds => _bounds;
        public override float MinThickness => MathF.Min(_radius, _hd);
        public override float MaxRadius => MathF.Max(_maxRing, _hd + MathF.Max(_tipTop, _tipBot));
        public override bool Flat => true;

        private Vector3 ToLocal(Vector3 p) => _rt * (p - _d.Center);

        /// <summary>Spec 3.3: the convex half-space max over the prism's side planes, its flat top and bottom
        /// (or the tip pyramids' faces).</summary>
        public override float Distance(Vector3 p)
        {
            if (!p.IsFinite()) return FarValue;
            var q = ToLocal(p);
            double best = double.NegativeInfinity;
            foreach (var (n, o) in _planes)
                best = Math.Max(best, n.X * (double)q.X + n.Y * (double)q.Y + n.Z * (double)q.Z - o);
            return Finite(best);
        }

        public override PartLocal Local(Vector3 p)
        {
            var q = p.IsFinite() ? ToLocal(p) : Vector3.Zero;
            var r = _radius;
            return PointLocal(new Vector3(q.X / r, q.Y / _hd, q.Z / r));
        }

        /// <summary>Spec 3.5 facet emitter: an n-gon prism, a pyramid on top and bottom when TipTop / TipBottom
        /// &gt; 0, duplicated vertices and flat normals (every triangle owns its three vertices).
        /// <paramref name="ringScale"/> is not applied, on purpose: a facet's n is its authored Sides, a shape
        /// parameter (a hexagonal knee plate, an octagonal bezel), not a tessellation of a smooth section. Spec
        /// 3.1's clause thins "ring counts", the counts an emitter derives from the cell; scaling Sides would turn
        /// a hexagon into a triangle at LOD1. A facet is thinned only by LOD2's radius drop.</summary>
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale)
        {
            var mb = new MeshBuild();
            var up = new Vector3(0f, _hd, 0f);
            var topApex = new Vector3(0f, _hd + _tipTop, 0f);
            var botApex = new Vector3(0f, -_hd - _tipBot, 0f);
            void T(Vector3 a, Vector3 b, Vector3 c)
            {
                var ia = mb.Add(_d.Center + _r * a, Local(_d.Center + _r * a));
                var ib = mb.Add(_d.Center + _r * b, Local(_d.Center + _r * b));
                var ic = mb.Add(_d.Center + _r * c, Local(_d.Center + _r * c));
                mb.Tri(ia, ib, ic);
            }
            for (var i = 0; i < _n; i++)
            {
                var a = _ring[i];
                var b = _ring[(i + 1) % _n];
                T(a - up, b - up, b + up);
                T(a - up, b + up, a + up);
                T(a + up, b + up, topApex);   // a flat fan to the top centre when there is no tip
                T(b - up, a - up, botApex);
            }
            Orient(this, mb.Mesh);
            var m = mb.Mesh;
            for (var t = 0; t + 2 < m.Indices.Count; t += 3)
            {
                var n = (m.Positions[m.Indices[t + 1]] - m.Positions[m.Indices[t]]).Cross(m.Positions[m.Indices[t + 2]] - m.Positions[m.Indices[t]]);
                n = Unit(n, new Vector3(0f, 1f, 0f));
                m.Normals[m.Indices[t]] = n;
                m.Normals[m.Indices[t + 1]] = n;
                m.Normals[m.Indices[t + 2]] = n;
            }
            m.Flat = true;
            return m;
        }
    }

    /// <summary>The authored (".R") form of a part id and whether the id was a mirrored twin (a whole "L"
    /// segment, the form BodyRules.MirrorId writes).</summary>
    private static (string Id, bool Mirrored) AuthoredId(string id)
    {
        var segs = id.Split('.');
        var mirrored = false;
        for (var i = 0; i < segs.Length; i++)
            if (segs[i] == "L") { segs[i] = "R"; mirrored = true; }
        return (string.Join('.', segs), mirrored);
    }

    // =====================================================================================================
    // Membrane (spec 3.3, 3.5)
    // =====================================================================================================

    private sealed class MembranePart : Shape
    {
        // Spec 3.5: each adjacent spar pair is lofted with V = 4 across.
        private const int VPerPair = 4;
        // A safety cap on the rows a very fine cell would ask for; 128 rows is far below any cell the grid uses.
        private const int MaxRows = 128;

        private readonly MembraneDef _d;
        private readonly int _rows, _cols;
        private readonly Vector3[] _mid;        // the deformed mid-sheet, row-major [row * cols + col]
        private readonly Vector3[] _nrm;        // its per-point sheet normal
        private readonly float _halfT;
        private readonly int[] _tris;           // mid-sheet triangles (the distance soup)
        private readonly Aabb[] _triBox;
        private readonly Aabb _bounds;
        private readonly float _maxR;

        public MembranePart(MembraneDef d, float cell) : base(d)
        {
            _d = d;
            if (d.Spars.Length < 2)
                throw new ArgumentException($"membrane '{d.Id}' needs at least 2 spars, got {d.Spars.Length}", nameof(d));
            if (!float.IsFinite(d.Thickness) || !float.IsFinite(d.Sag) || !float.IsFinite(d.ScallopDepth))
                throw new ArgumentException($"membrane '{d.Id}' has a non-finite field", nameof(d));
            var spars = new BoneSpline[d.Spars.Length];
            var maxLen = 0f;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = -min;
            for (var j = 0; j < d.Spars.Length; j++)
            {
                if (d.Spars[j] is null || d.Spars[j].Length < 2)
                    throw new ArgumentException($"membrane '{d.Id}' spar {j} needs at least 2 points", nameof(d));
                spars[j] = new BoneSpline(d.Spars[j], FrameMode.Rmf, new Vector3(0f, 1f, 0f));
                maxLen = MathF.Max(maxLen, spars[j].Length);
                foreach (var p in d.Spars[j]) { min = min.Min(p); max = max.Max(p); }
            }
            _halfT = MathF.Max(0.001f, MathF.Abs(d.Thickness)) * 0.5f;
            if (_halfT * 2f != d.Thickness) Notices.Add($"[body] membrane '{d.Id}' thickness {F(d.Thickness)} read as {F(_halfT * 2f)} (positive, at least 0.001)");

            // M = max(6, ceil(maxSparLen / edge)), edge = 1.6 cell (spec 3.5); the resolver's cell 0 samples at
            // the 0.02 DETAIL floor of spec 3.2 instead of dividing by zero.
            var edge = cell > 0f ? 1.6f * cell : 0.02f;
            _rows = Math.Clamp((int)MathF.Ceiling(maxLen / edge), 6, MaxRows);
            _cols = VPerPair * (d.Spars.Length - 1) + 1;

            var grid = new Vector3[_rows * _cols];
            for (var i = 0; i < _rows; i++)
            {
                var s = i / (float)(_rows - 1);
                for (var c = 0; c < _cols; c++)
                {
                    var pair = Math.Min(c / VPerPair, d.Spars.Length - 2);
                    var vl = (c - pair * VPerPair) / (float)VPerPair;
                    grid[i * _cols + c] = spars[pair].PointAt(s).Lerp(spars[pair + 1].PointAt(s), vl);
                }
            }

            // One reference orientation for the whole sheet: its area vector, turned to point DOWN (then -X,
            // then -Z on a tie). Positive Sag therefore droops, as a clump's positive sag does (spec 3.6), and
            // the choice is a polar vector under the z mirror, so a mirrored wing sags the mirrored way.
            var reference = Vector3.Zero;
            for (var i = 0; i < _rows - 1; i++)
                for (var c = 0; c < _cols - 1; c++)
                {
                    var p = grid[i * _cols + c];
                    reference += (grid[(i + 1) * _cols + c] - p).Cross(grid[i * _cols + c + 1] - p);
                }
            reference = Unit(reference, new Vector3(0f, -1f, 0f));
            if (MathF.Abs(reference.Y) > 1e-6f ? reference.Y > 0f : MathF.Abs(reference.X) > 1e-6f ? reference.X > 0f : reference.Z > 0f)
                reference = -reference;

            var n0 = Normals(grid, reference);
            // The v of spec 3.5's sag and scallop formulas is the PAIR's own vLocal in [0, 1], not the global v
            // it defines separately for regions: the paragraph lofts "each adjacent spar pair", and the scallop
            // lies "between spar tips". sin(pi vLocal) is zero on every spar, so the sheet stays on its spars
            // and every spar tip stays where it was authored. A global v would sag the sheet off each interior
            // spar and, with several pairs, drag spar tips toward the root.
            var vLocal = new float[_cols];
            for (var c = 0; c < _cols; c++)
            {
                var pair = Math.Min(c / VPerPair, d.Spars.Length - 2);
                vLocal[c] = (c - pair * VPerPair) / (float)VPerPair;
            }
            for (var i = 0; i < _rows; i++)
            {
                var sRow = i / (float)(_rows - 1);
                for (var c = 0; c < _cols; c++)
                {
                    // Spec 3.5: sag Sag sin(pi v) sin(pi i / (M - 1)) along the local sheet normal.
                    var idx = i * _cols + c;
                    grid[idx] += n0[idx] * (d.Sag * MathF.Sin(MathF.PI * vLocal[c]) * MathF.Sin(MathF.PI * sRow));
                }
            }
            if (d.ScallopDepth != 0f && d.ScallopCount > 0)
            {
                // One scallop per spar gap, so the authored count can only agree or disagree with the spars;
                // a disagreement is data the author should see (spec 2.3 "strict"), never a silent reshaping.
                var gaps = d.Spars.Length - 1;
                if (d.ScallopCount != gaps)
                    Notices.Add($"[body] membrane '{d.Id}' scallop count {d.ScallopCount.ToString(CultureInfo.InvariantCulture)} but {gaps.ToString(CultureInfo.InvariantCulture)} spar gaps; one scallop per gap (spec 3.5 'between spar tips')");
                // The trailing edge is pulled toward the root by ScallopDepth sin(pi vLocal). The pull ramps in
                // over the rows so the last row moves by the full depth without folding over the rows before it,
                // which a depth larger than one row spacing would otherwise do.
                for (var c = 0; c < _cols; c++)
                {
                    var root = grid[c];
                    var tip = grid[(_rows - 1) * _cols + c];
                    var toRoot = Unit(root - tip, Vector3.Zero);
                    var w = d.ScallopDepth * MathF.Sin(MathF.PI * vLocal[c]);
                    for (var i = 1; i < _rows; i++)
                        grid[i * _cols + c] += toRoot * (w * i / (_rows - 1));
                }
            }
            _mid = grid;
            _nrm = Normals(grid, reference);

            var tris = new List<int>();
            for (var i = 0; i < _rows - 1; i++)
                for (var c = 0; c < _cols - 1; c++)
                {
                    int a = i * _cols + c, b = (i + 1) * _cols + c, cc = (i + 1) * _cols + c + 1, dd = i * _cols + c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(cc);
                    tris.Add(a); tris.Add(cc); tris.Add(dd);
                }
            _tris = tris.ToArray();
            _triBox = new Aabb[_tris.Length / 3];
            for (var t = 0; t < _triBox.Length; t++)
            {
                var a = _mid[_tris[3 * t]];
                var b = _mid[_tris[3 * t + 1]];
                var c = _mid[_tris[3 * t + 2]];
                _triBox[t] = Box(a.Min(b).Min(c), a.Max(b).Max(c));
            }

            // Cell-independent bounds: the spar points, grown by everything that can move the sheet off their
            // hull (the sag, the scallop pull and the half thickness).
            var grow = MathF.Abs(d.Sag) + MathF.Abs(d.ScallopDepth) + _halfT + 0.002f;
            var gv = new Vector3(grow, grow, grow);
            _bounds = Box(min - gv, max + gv);
            var size = max - min;
            _maxR = 0.5f * MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        }

        /// <summary>Per-point sheet normals by central differences, turned to agree with the reference.</summary>
        private Vector3[] Normals(Vector3[] g, Vector3 reference)
        {
            var n = new Vector3[g.Length];
            for (var i = 0; i < _rows; i++)
                for (var c = 0; c < _cols; c++)
                {
                    var ds = g[Math.Min(i + 1, _rows - 1) * _cols + c] - g[Math.Max(i - 1, 0) * _cols + c];
                    var dv = g[i * _cols + Math.Min(c + 1, _cols - 1)] - g[i * _cols + Math.Max(c - 1, 0)];
                    var nn = Unit(ds.Cross(dv), reference);
                    n[i * _cols + c] = nn.Dot(reference) < 0f ? -nn : nn;
                }
            return n;
        }

        public override Aabb Bounds => _bounds;
        public override float MinThickness => _halfT;
        public override float MaxRadius => _maxR;
        public override bool Flat => false;

        /// <summary>Spec 3.3: the distance to the two-layer sheet, taken as the triangle-soup distance to its
        /// mid-surface less half the thickness (negative between the layers), with a per-triangle box cull
        /// that never skips a triangle that could be nearer.</summary>
        public override float Distance(Vector3 p)
        {
            if (!p.IsFinite()) return FarValue;
            var best = Nearest(p, out _, out _, out _);
            return Finite(best - _halfT);
        }

        private double Nearest(Vector3 p, out int tri, out double wb, out double wc)
        {
            var best = double.PositiveInfinity;
            tri = 0; wb = 0; wc = 0;
            for (var t = 0; t < _triBox.Length; t++)
            {
                var bx = _triBox[t];
                double ex = Math.Max(0, Math.Max(bx.Position.X - (double)p.X, p.X - (double)bx.End.X));
                double ey = Math.Max(0, Math.Max(bx.Position.Y - (double)p.Y, p.Y - (double)bx.End.Y));
                double ez = Math.Max(0, Math.Max(bx.Position.Z - (double)p.Z, p.Z - (double)bx.End.Z));
                if (ex * ex + ey * ey + ez * ez >= best * best) continue;
                var d = PointTriangle(p, _mid[_tris[3 * t]], _mid[_tris[3 * t + 1]], _mid[_tris[3 * t + 2]], out var b, out var c);
                if (d < best) { best = d; tri = t; wb = b; wc = c; }
            }
            return best;
        }

        public override PartLocal Local(Vector3 p)
        {
            if (!p.IsFinite()) return new PartLocal(0f, float.NaN, 0f, 1f, Vector3.Zero, 0f);
            Nearest(p, out var t, out var wb, out var wc);
            int ia = _tris[3 * t], ib = _tris[3 * t + 1], ic = _tris[3 * t + 2];
            var wa = 1.0 - wb - wc;
            double S(int idx) => (idx / _cols) / (double)(_rows - 1);
            double Vv(int idx) => (idx % _cols) / (double)(_cols - 1);
            var s = (float)(wa * S(ia) + wb * S(ib) + wc * S(ic));
            var v = (float)(wa * Vv(ia) + wb * Vv(ib) + wc * Vv(ic));
            var foot = _mid[ia] * (float)wa + _mid[ib] * (float)wb + _mid[ic] * (float)wc;
            var nrm = Unit(_nrm[ia] * (float)wa + _nrm[ib] * (float)wb + _nrm[ic] * (float)wc, _nrm[ia]);
            return MembraneLocal(s, v, (p - foot).Dot(nrm) / _halfT);
        }

        /// <summary>A membrane's region coordinates: s = i / (M - 1) along the spars, the global v across
        /// them (spec 3.5), and the local x/y/z (2s - 1, 2v - 1, offset / half thickness).</summary>
        private static PartLocal MembraneLocal(float s, float v, float off)
        {
            var l = new Vector3(2f * s - 1f, 2f * v - 1f, off);
            return new PartLocal(s, float.NaN, v, 1f, l, MathF.Sqrt(l.Y * l.Y + l.Z * l.Z));
        }

        /// <summary>
        /// Spec 3.5 membrane emitter: two layers at +-Thickness/2 along the sheet normal and a rim strip that
        /// closes every boundary. The rim reuses the layers' vertices (closed by index), and each layer's
        /// normals are its own face normals averaged (the rim's faces do not enter them).
        /// <paramref name="ringScale"/> is not applied, on purpose: a membrane has no section ring. Its rows
        /// (M = max(6, ceil(maxSparLen / edge))) are the along-spar samples, the counterpart of a loft's rings
        /// along its spine, and like those they already thin with the coarser LOD cell (the part is baked at each
        /// LOD's cell); its columns are spec 3.5's fixed V = 4 per spar pair, the minimum that shows the sag.
        /// </summary>
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale)
        {
            var mb = new MeshBuild();
            var count = _rows * _cols;
            for (var layer = 0; layer < 2; layer++)
            {
                var sign = layer == 0 ? 1f : -1f;
                for (var i = 0; i < count; i++)
                {
                    var s = (i / _cols) / (float)(_rows - 1);
                    var v = (i % _cols) / (float)(_cols - 1);
                    mb.Add(_mid[i] + _nrm[i] * (sign * _halfT), MembraneLocal(s, v, sign));
                }
            }
            var layerTris = 0;
            for (var layer = 0; layer < 2; layer++)
            {
                var o = layer * count;
                for (var i = 0; i < _rows - 1; i++)
                    for (var c = 0; c < _cols - 1; c++)
                    {
                        int a = o + i * _cols + c, b = o + (i + 1) * _cols + c, cc = o + (i + 1) * _cols + c + 1, dd = o + i * _cols + c + 1;
                        if (layer == 0) { mb.Tri(a, b, cc); mb.Tri(a, cc, dd); }
                        else { mb.Tri(a, cc, b); mb.Tri(a, dd, cc); }
                        layerTris += 2;
                    }
            }
            // The boundary loop of the grid, walked once around; each step is one quad of the rim strip.
            var loop = new List<int>();
            for (var c = 0; c < _cols - 1; c++) loop.Add(c);
            for (var i = 0; i < _rows - 1; i++) loop.Add(i * _cols + _cols - 1);
            for (var c = _cols - 1; c > 0; c--) loop.Add((_rows - 1) * _cols + c);
            for (var i = _rows - 1; i > 0; i--) loop.Add(i * _cols);
            for (var k = 0; k < loop.Count; k++)
            {
                var p = loop[k];
                var q = loop[(k + 1) % loop.Count];
                mb.Tri(p, q, q + count);
                mb.Tri(p, q + count, p + count);
            }
            Orient(this, mb.Mesh);
            SmoothNormals(this, mb.Mesh, t => t < layerTris);
            return mb.Mesh;
        }

        /// <summary>Closest point on a triangle (Ericson, Real-Time Collision Detection 5.1.5), in double; the
        /// barycentric weights of b and c are returned for the region coordinates.</summary>
        private static double PointTriangle(Vector3 pf, Vector3 af, Vector3 bf, Vector3 cf, out double wb, out double wc)
        {
            double px = pf.X, py = pf.Y, pz = pf.Z;
            double ax = af.X, ay = af.Y, az = af.Z;
            double abx = bf.X - ax, aby = bf.Y - ay, abz = bf.Z - az;
            double acx = cf.X - ax, acy = cf.Y - ay, acz = cf.Z - az;
            double apx = px - ax, apy = py - ay, apz = pz - az;
            var d1 = abx * apx + aby * apy + abz * apz;
            var d2 = acx * apx + acy * apy + acz * apz;
            double Dist(double u, double w)
            {
                double x = ax + abx * u + acx * w - px, y = ay + aby * u + acy * w - py, z = az + abz * u + acz * w - pz;
                return Math.Sqrt(x * x + y * y + z * z);
            }
            if (d1 <= 0 && d2 <= 0) { wb = 0; wc = 0; return Dist(0, 0); }
            double bpx = px - bf.X, bpy = py - bf.Y, bpz = pz - bf.Z;
            var d3 = abx * bpx + aby * bpy + abz * bpz;
            var d4 = acx * bpx + acy * bpy + acz * bpz;
            if (d3 >= 0 && d4 <= d3) { wb = 1; wc = 0; return Dist(1, 0); }
            var vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                var u = d1 / (d1 - d3);
                wb = u; wc = 0; return Dist(u, 0);
            }
            double cpx = px - cf.X, cpy = py - cf.Y, cpz = pz - cf.Z;
            var d5 = abx * cpx + aby * cpy + abz * cpz;
            var d6 = acx * cpx + acy * cpy + acz * cpz;
            if (d6 >= 0 && d5 <= d6) { wb = 0; wc = 1; return Dist(0, 1); }
            var vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                var w = d2 / (d2 - d6);
                wb = 0; wc = w; return Dist(0, w);
            }
            var va = d3 * d6 - d5 * d4;
            if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
            {
                var w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                wb = 1 - w; wc = w; return Dist(1 - w, w);
            }
            var denom = 1.0 / (va + vb + vc);
            wb = vb * denom;
            wc = vc * denom;
            if (!double.IsFinite(wb) || !double.IsFinite(wc)) { wb = 0; wc = 0; return Dist(0, 0); }
            return Dist(wb, wc);
        }
    }

    // =====================================================================================================
    // Generators (spec 3.6)
    // =====================================================================================================

    /// <summary>h(k) of spec 3.6: the first value of StableSeed($"{EnemyId}:{genId}:{k}").</summary>
    private static float H(GenContext ctx, string genId, int k)
        => StableSeed.Hash01($"{ctx.EnemyId}:{genId}:{k.ToString(CultureInfo.InvariantCulture)}");

    private static StableSeed Stream(GenContext ctx, string genId, int k)
        => new($"{ctx.EnemyId}:{genId}:{k.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>What a generator's rides means: "nearest" is the joint whose rest pivot is nearest the point
    /// (first in list order on a tie), "@anchor" and an absent rides are the module anchor's joint (spec 2.4),
    /// anything else is the joint id as written.</summary>
    private static string? RidesFor(string? rides, Vector3 at, GenContext ctx, GenResult res, string genId)
    {
        if (rides == "nearest")
        {
            string? best = null;
            var bd = float.MaxValue;
            foreach (var (joint, pivot) in ctx.Joints)
            {
                var d = pivot.DistanceSquaredTo(at);
                if (d < bd) { bd = d; best = joint; }
            }
            if (best is not null) return best;
            AddNotice(res, $"[body] generator '{genId}' rides the nearest joint, but the context lists no joints");
            return ctx.AnchorJoint;
        }
        if (rides is null || rides == "@anchor")
        {
            if (ctx.AnchorJoint is null) AddNotice(res, $"[body] generator '{genId}' has no rides and no module anchor joint");
            return ctx.AnchorJoint;
        }
        return rides;
    }

    private static void AddNotice(GenResult res, string notice)
    {
        if (!res.Notices.Contains(notice)) res.Notices.Add(notice);
    }

    /// <summary>The joint of a bone that holds bone parameter <paramref name="boneS"/>: the listed joint of
    /// that bone with the largest CtrlS not past it (the joint whose segment contains it, spec 3.8), else the
    /// bone's first listed joint.</summary>
    private static string? JointAt(string bone, float boneS, GenContext ctx)
    {
        if (!ctx.Bones.TryGetValue(bone, out var spline)) return null;
        string? best = null, first = null;
        var bestS = float.NegativeInfinity;
        var firstS = float.PositiveInfinity;
        foreach (var (joint, _) in ctx.Joints)
        {
            if (!BodyRules.TryParseJoint(joint, out var b, out var idx) || b != bone) continue;
            if (idx < 0 || idx >= spline.Control.Count) continue;
            var s = spline.CtrlS(idx);
            if (s < firstS) { firstS = s; first = joint; }
            if (s <= boneS + 1e-6f && s > bestS) { bestS = s; best = joint; }
        }
        return best ?? first;
    }

    /// <summary>The joint a piece on a host part rides (spec 3.6 "It rides the host's joint"): the host's own
    /// rides, or for a host loft that follows a bone, that bone's joint at the piece's bone parameter.</summary>
    private static string? HostJoint(Shape host, float boneS, GenContext ctx)
    {
        if (host.Def.Rides is { } r) return r == "@anchor" ? ctx.AnchorJoint : r;
        if (host.Def.Bone is { } b && float.IsFinite(boneS)) return JointAt(b, boneS, ctx) ?? ctx.AnchorJoint;
        return ctx.AnchorJoint;
    }

    /// <summary>A point at arc-length fraction u along an anchor polyline (one point: that point).</summary>
    private static Vector3 PolylineAt(Vector3[] pts, float u)
    {
        if (pts.Length == 1) return pts[0];
        var total = 0f;
        for (var i = 1; i < pts.Length; i++) total += pts[i - 1].DistanceTo(pts[i]);
        if (total <= 0f) return pts[0];
        var target = Clamp01(u) * total;
        for (var i = 1; i < pts.Length; i++)
        {
            var l = pts[i - 1].DistanceTo(pts[i]);
            if (target <= l || i == pts.Length - 1)
                return pts[i - 1].Lerp(pts[i], l > 0f ? Clamp01(target / l) : 0f);
            target -= l;
        }
        return pts[^1];
    }

    /// <summary>
    /// Spec 3.6 clump: tuft i sits at golden-order u = frac(0.5 + 0.618034 i) along the anchor polyline,
    /// laterally at v = (2 h(i) - 1) lat, points along dir -&gt; dirTo lerped by u plus the fan, optionally on a
    /// cone of half-angle spr at golden-angle azimuth, and is kept at least 50 degrees off its host's outward
    /// normal. Each tuft is a pointed, flattened DETAIL loft.
    /// </summary>
    private static void ExpandClump(BodyConfig.ClumpSpec g, int count, GenContext ctx, GenResult res)
    {
        if (count <= 0) return;
        Vector3[] anchor;
        if (g.AnchorFromModule)
        {
            // The resolved module polyline is already in body coordinates; the module Offset is the anchor
            // itself, so it is not added again.
            if (ctx.AnchorPolyline is not { Length: > 0 } poly)
            {
                AddNotice(res, $"[body] clump '{g.Id}' anchors on \"@anchor\" but the module resolved no polyline");
                return;
            }
            anchor = poly;
        }
        else
        {
            if (g.Anchor.Length == 0)
            {
                AddNotice(res, $"[body] clump '{g.Id}' has no anchor points");
                return;
            }
            anchor = g.Anchor.Select(p => p + ctx.Offset).ToArray();
        }
        Shape? host = null;
        if (g.Host is not null)
        {
            host = ctx.Host(g.Host);
            if (host is null) AddNotice(res, $"[body] clump '{g.Id}' names host '{g.Host}', which is not a part of this body; no anti-hedgehog");
        }
        var dirTo = g.DirTo ?? g.Dir;
        var lat = g.Lateral;
        var spr = Mathf.DegToRad(g.SpreadDeg);
        var f = g.Flat;
        for (var i = 0; i < count; i++)
        {
            var u = Frac(0.5f + GoldenStep * i);
            // "v terms use lat; when lat is 0 they are 0 (no division)" (spec 3.6).
            var v = lat != 0f ? (2f * H(ctx, g.Id, i) - 1f) * lat : 0f;
            var a = PolylineAt(anchor, u) + new Vector3(0f, 0f, v);
            var d = Unit(g.Dir.Lerp(dirTo, u) + new Vector3(0f, 0f, g.FanZ * v), new Vector3(1f, 0f, 0f));
            if (spr > 0f) d = OntoCone(d, spr, GoldenAngle * i);
            if (host is not null) d = AntiHedgehog(d, Gradient(host, a, GradStep(host)));
            var lenI = g.Len.A + (g.Len.B - g.Len.A) * u;
            var len = lenI
                      * (1f - g.Bump + g.Bump * MathF.Sin(MathF.PI * u))
                      * (lat != 0f ? 1f - g.Falloff * MathF.Abs(v) / MathF.Abs(lat) : 1f)
                      * (1f + 0.15f * (2f * H(ctx, g.Id, i + 31) - 1f));
            var r = g.Radius * len / 0.2f;
            var down = new Vector3(0f, -g.Sag * len, 0f);
            Vector3[] ctrl = [a - d * len * 0.28f, a + d * len * 0.40f + 0.3f * down, a + d * len + down];
            ProfileKey[] prof = [new(0f, 0.8f * r, 0.8f * r * f), new(0.3f, r, r * f), new(0.7f, 0.55f * r, 0.495f * r * f), new(1f, 0.003f, 0.002f)];
            var rides = RidesFor(g.Rides, a, ctx, res, g.Id);
            res.Parts.Add(new LoftDef($"{g.Id}.{i.ToString(CultureInfo.InvariantCulture)}", PartKind.Loft, Fuse.Detail, PartOp.Union,
                                      g.JoinPart, g.JoinK, g.Swatch, g.Regions.ToArray(), rides, null, g.Sway, g.Lod2, g.Skirt, g.Module, 0f, g.Id,
                                      ctrl, 0f, 1f, FrameMode.Rmf, g.Ref, prof, [], 2f, CapKind.Round, CapKind.Point, 0f));
        }
    }

    /// <summary>Rotates d onto the cone of half-angle <paramref name="half"/> about itself, at azimuth
    /// <paramref name="az"/> measured from the up-projected perpendicular.</summary>
    private static Vector3 OntoCone(Vector3 d, float half, float az)
    {
        var p = Perpendicular(d);
        var q = d.Cross(p);
        return Unit(MathF.Cos(half) * d + MathF.Sin(half) * (MathF.Cos(az) * p + MathF.Sin(az) * q), d);
    }

    /// <summary>Spec 3.6 anti-hedgehog: re-project d so the angle to the host's outward gradient is at least
    /// 50 degrees, keeping it in the plane of d and the gradient.</summary>
    private static Vector3 AntiHedgehog(Vector3 d, Vector3 grad)
    {
        if (grad.LengthSquared() < 1e-12f || !grad.IsFinite()) return d;
        var n = grad.Normalized();
        var cos50 = MathF.Cos(Mathf.DegToRad(50f));
        if (d.Dot(n) <= cos50) return d;
        var t = d - n * d.Dot(n);
        t = Unit(t, Perpendicular(n));
        return Unit(cos50 * n + MathF.Sin(Mathf.DegToRad(50f)) * t, d);
    }

    /// <summary>Places a template part (in its generator's local frame) in body space: points go through
    /// origin + basis (scale x), directions through the basis, rotations are pre-multiplied by the basis
    /// rotation, and every length scales. A template's ref is a local direction and turns with it (spec 3.2).</summary>
    private static PartDef Place(PartDef d, Vector3 origin, Basis basis, Quaternion q, float scale)
    {
        Vector3 P(Vector3 x) => origin + basis * (x * scale);
        Vector3 D(Vector3 x) => basis * x;
        return d switch
        {
            LoftDef l => l with
            {
                Ctrl = l.Ctrl.Select(P).ToArray(),
                Ref = D(l.Ref),
                Prof = l.Prof.Select(k => new ProfileKey(k.S, k.A * scale, k.B * scale)).ToArray(),
                Sag = l.Sag.Select(k => new SagKey(k.S, k.Off * scale)).ToArray(),
                // D174 (F2c): a theta key's dt is a length, so it scales with the copy; its angle and s do not.
                ThetaT = l.ThetaT?.Select(t => t with { Keys = t.Keys.Select(k => k with { Dt = k.Dt * scale }).ToArray() }).ToArray(),
            },
            BlobDef b => b with { Center = P(b.Center), Radii = b.Radii * scale, Rot = (q * b.Rot).Normalized() },
            SlabDef s => s with { Center = P(s.Center), Half = s.Half * scale, Rot = (q * s.Rot).Normalized(), Bevel = s.Bevel * scale },
            FacetDef f => f with
            {
                Center = P(f.Center), Rot = (q * f.Rot).Normalized(), Radius = f.Radius * scale, HalfDepth = f.HalfDepth * scale,
                TipTop = f.TipTop * scale, TipBottom = f.TipBottom * scale,
            },
            MembraneDef m => m with
            {
                Spars = m.Spars.Select(sp => sp.Select(P).ToArray()).ToArray(), Thickness = m.Thickness * scale,
                ScallopDepth = m.ScallopDepth * scale, Sag = m.Sag * scale,
            },
            _ => throw new ArgumentException($"template part '{d.Id}' has no geometry kind", nameof(d)),
        };
    }

    /// <summary>A template part takes the generator's swatch, joins, flags and regions where it says nothing
    /// itself (a generator's fields describe every piece it emits).</summary>
    private static PartDef Inherit(PartDef t, BodyConfig.GenSpec g, string id, string? rides, string? bone, string? joinPart)
        => t with
        {
            Id = id,
            Swatch = string.IsNullOrEmpty(t.Swatch) ? g.Swatch : t.Swatch,
            Regions = t.Regions.Concat(g.Regions).ToArray(),
            Rides = rides,
            Bone = bone,
            JoinPart = joinPart ?? g.JoinPart,
            JoinK = joinPart is not null ? t.JoinK : g.JoinK,
            Fuse = t.Fuse != Fuse.Auto ? t.Fuse : g.Fuse,
            Op = t.Op == PartOp.Subtract ? PartOp.Subtract : g.Op,
            Sway = t.Sway != 0f ? t.Sway : g.Sway,
            KeepLod2 = t.KeepLod2 || g.Lod2,
            Skirt = t.Skirt || g.Skirt,
            Module = g.Module ?? t.Module,
            PieceHash = 0f,
            Group = g.Id,
            // D175 (F2c): the level mask by the same rule as the flags above - the template's own when it says one, else
            // the generator's (a generator's fields describe every piece it emits).
            Lods = t.Lods ?? g.Lods,
        };

    /// <summary>The copy id of template item <paramref name="k"/> in copy <paramref name="i"/>: "&lt;gen&gt;.&lt;i&gt;"
    /// for a one-item template (spec 3.6 "template bones become &lt;id&gt;.&lt;i&gt;"), "&lt;gen&gt;.&lt;i&gt;.&lt;item&gt;" otherwise.</summary>
    private static string CopyId(string genId, int i, int items, string itemId, int k)
    {
        var baseId = $"{genId}.{i.ToString(CultureInfo.InvariantCulture)}";
        if (items == 1) return baseId;
        return $"{baseId}.{(string.IsNullOrEmpty(itemId) ? k.ToString(CultureInfo.InvariantCulture) : itemId)}";
    }

    /// <summary>
    /// Spec 3.6 radial: copy i sits on a ring of radius rad about ctr in the plane normal to ax, at bearing
    /// theta0 + 360 (i + jit (h(i) - 0.5)) / n (or across the arc), in a template frame whose +X is radial
    /// outward, +Y is ax and +Z = X x Y, scaled by its size and length jitter. Template bones become
    /// "&lt;gen&gt;.&lt;i&gt;", parented to the generator's joint.
    /// </summary>
    private static void ExpandRadial(BodyConfig.RadialSpec g, int count, GenContext ctx, GenResult res)
    {
        if (count <= 0) return;
        var ax = Unit(g.Axis, new Vector3(0f, 1f, 0f));
        // E1 = normalize(Up - (Up . ax) ax). When ax is parallel to Up, spec 3.6 falls back to X; the reference
        // used is -X, the body's back, because spec 2.9 states that entity_primordial's crown (ax (0,1,0),
        // arc (-120, 120)) measures its bearings "about +Y from the body's -X (back) direction", which is what
        // puts the crown behind the head. With E2 = ax x E1 the bearing still turns right-handed about ax.
        var up = new Vector3(0f, 1f, 0f);
        var e1 = up - ax * up.Dot(ax);
        if (e1.LengthSquared() < 1e-8f)
        {
            var back = new Vector3(-1f, 0f, 0f);
            e1 = back - ax * back.Dot(ax);
        }
        e1 = e1.Normalized();
        var e2 = ax.Cross(e1);
        var theta0 = 360f * StableSeed.Hash01($"{ctx.EnemyId}:{g.Id}:θ0");

        var tBones = g.Template.Bones.Select(b => b.Def).ToList();
        var tBoneById = tBones.ToDictionary(b => b.Id, StringComparer.Ordinal);
        var tSplines = tBones.ToDictionary(b => b.Id, b => new BoneSpline(b.Ctrl, b.Frame, b.RmfRef), StringComparer.Ordinal);
        var tParts = g.Template.Parts.Select(p => BodyRules.ToDef(p, id => tBoneById.GetValueOrDefault(id),
                                                                  (bone, s) => tSplines[bone].PointAt(s))).ToList();
        if (tParts.Count == 0 && tBones.Count == 0)
        {
            AddNotice(res, $"[body] radial '{g.Id}' has an empty template");
            return;
        }
        var nominal = NominalLength(tBones, tParts);
        if (g.LenJitter is not null && nominal <= 0f)
            AddNotice(res, $"[body] radial '{g.Id}' has lenJitter but its template has no length to jitter; ignored");

        for (var i = 0; i < count; i++)
        {
            var jit = g.Jitter * (H(ctx, g.Id, i) - 0.5f);
            var bearing = g.Arc is { } arc
                ? arc.A0 + (arc.A1 - arc.A0) * (i + 0.5f + jit) / count
                : theta0 + 360f * (i + jit) / count;
            var br = Mathf.DegToRad(bearing);
            var x = MathF.Cos(br) * e1 + MathF.Sin(br) * e2;
            var z = x.Cross(ax);
            var basis = new Basis(x, ax, z);
            var q = new Quaternion(basis).Normalized();
            var origin = g.Center + ctx.Offset + g.Radius * x + new Vector3(0f, g.Y, 0f);
            var scale = 1f + g.SizeJitter * (2f * H(ctx, g.Id, i + 50) - 1f);
            if (g.LenJitter is { } lj && nominal > 0f)
                scale *= (lj.Lo + (lj.Hi - lj.Lo) * H(ctx, g.Id, i + 70)) / nominal;

            var genJoint = RidesFor(g.Rides, origin, ctx, res, g.Id);
            string? parent = null;
            var parentJoint = 0;
            if (genJoint is not null && genJoint != BodyRules.RootJoint)
            {
                if (BodyRules.TryParseJoint(genJoint, out var pb, out var pj)) { parent = pb; parentJoint = pj; }
                else AddNotice(res, $"[body] radial '{g.Id}' rides '{genJoint}', which is not a joint id; its template bones hang from the root");
            }

            var boneMap = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var k = 0; k < tBones.Count; k++) boneMap[tBones[k].Id] = CopyId(g.Id, i, tBones.Count, tBones[k].Id, k);
            foreach (var tb in tBones)
            {
                var (p, pjoint) = tb.Parent is not null && boneMap.TryGetValue(tb.Parent, out var mapped)
                    ? (mapped, tb.ParentJoint)
                    : tb.Parent is null || tb.Parent == "@anchor" ? (parent, parentJoint) : (tb.Parent, tb.ParentJoint);
                res.Bones.Add(tb with
                {
                    Id = boneMap[tb.Id],
                    Parent = p,
                    ParentJoint = pjoint,
                    Ctrl = tb.Ctrl.Select(c => origin + basis * (c * scale)).ToArray(),
                    RmfRef = basis * tb.RmfRef,
                    Foot = tb.Foot is { } foot ? origin + basis * (foot * scale) : null,
                    Limits = tb.Limits?.Select(l => l with { HingeAxis = l.HingeAxis is { } h ? basis * h : null }).ToArray(),
                    Module = g.Module ?? tb.Module,
                });
            }

            var partMap = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var k = 0; k < tParts.Count; k++)
                if (!string.IsNullOrEmpty(tParts[k].Id)) partMap[tParts[k].Id] = CopyId(g.Id, i, tParts.Count, tParts[k].Id, k);
            for (var k = 0; k < tParts.Count; k++)
            {
                var t = tParts[k];
                var placed = Place(t, origin, basis, q, scale);
                string? bone = t.Bone is not null && boneMap.TryGetValue(t.Bone, out var mb) ? mb : t.Bone;
                string? rides = t.Rides;
                if (rides is not null && BodyRules.TryParseJoint(rides, out var rb, out var ri) && boneMap.TryGetValue(rb, out var rmapped))
                    rides = BodyRules.JointId(rmapped, ri);
                else if (rides == "@anchor") rides = ctx.AnchorJoint;
                else if (rides is null && bone is null) rides = genJoint;
                var join = t.JoinPart is not null && partMap.TryGetValue(t.JoinPart, out var jm) ? jm : t.JoinPart;
                res.Parts.Add(Inherit(placed, g, CopyId(g.Id, i, tParts.Count, t.Id, k), rides, bone, join));
            }
        }
    }

    /// <summary>
    /// The template's nominal length L for lenJitter (spec 3.6 "lenJit=[lo,hi]/L"; the JSON has only
    /// [lo, hi], W1.0 decision 28): the control-polygon length of the template's first bone
    /// (entity_primordial's crown: 0.156 + 0.200 + 0.228 = 0.584), else of its first loft's own ctrl.
    /// </summary>
    private static float NominalLength(List<BoneDef> bones, List<PartDef> parts)
    {
        static float Poly(Vector3[] c)
        {
            var l = 0f;
            for (var i = 1; i < c.Length; i++) l += c[i - 1].DistanceTo(c[i]);
            return l;
        }
        if (bones.Count > 0) return Poly(bones[0].Ctrl);
        var loft = parts.OfType<LoftDef>().FirstOrDefault(l => l.Ctrl.Length >= 2);
        return loft is null ? 0f : Poly(loft.Ctrl);
    }

    /// <summary>
    /// Spec 3.6 scatter: 8 count candidates on a golden spiral around the host centroid (sphere radius =
    /// the host's bounding radius), each projected onto the host by 3 Newton steps on its distance, kept when
    /// "where" holds at its host-local coordinates; the first count kept, in candidate order, are used. Each
    /// piece stands on the surface normal, spins by 360 h, tilts by the archetype's jitter, is sized by
    /// lerp(size) and sunk by lerp(sink) of its height.
    /// </summary>
    private static void ExpandScatter(BodyConfig.ScatterSpec g, int count, GenContext ctx, GenResult res)
    {
        if (count <= 0) return;
        var host = ctx.Host(g.Host);
        if (host is null)
        {
            AddNotice(res, $"[body] scatter '{g.Id}' names host '{g.Host}', which is not a part of this body");
            return;
        }
        if (g.Template.Bones.Count > 0)
            AddNotice(res, $"[body] scatter '{g.Id}' template carries bones; a scatter template is a single part, bones ignored");
        var tParts = g.Template.Parts.Select(p => BodyRules.ToDef(p, _ => null)).ToList();
        if (tParts.Count == 0)
        {
            AddNotice(res, $"[body] scatter '{g.Id}' has an empty template");
            return;
        }

        var box = host.Bounds;
        var centroid = box.GetCenter();
        var radius = 0.5f * box.Size.Length();
        var h = GradStep(host);
        var candidates = 8 * count;
        var kept = new List<(Vector3 P, Vector3 N, PartLocal L)>();
        for (var j = 0; j < candidates && kept.Count < count; j++)
        {
            var y = 1f - 2f * (j + 0.5f) / candidates;
            var r = MathF.Sqrt(MathF.Max(0f, 1f - y * y));
            var phi = GoldenAngle * j;
            var p = centroid + radius * new Vector3(r * MathF.Cos(phi), y, r * MathF.Sin(phi));
            for (var step = 0; step < 3; step++)
            {
                var gr = Gradient(host, p, h);
                var g2 = gr.LengthSquared();
                if (g2 < 1e-12f || !float.IsFinite(g2)) break;
                p -= gr * (host.Distance(p) / g2);
            }
            if (!p.IsFinite()) continue;
            var n = Unit(Gradient(host, p, h), new Vector3(0f, 1f, 0f));
            var loc = host.Local(p);
            if (g.Where is not null && !Holds(g.Where, loc, p, n)) continue;
            kept.Add((p, n, loc));
        }
        if (kept.Count < count)
            AddNotice(res, $"[body] scatter '{g.Id}' placed {kept.Count} of {count} pieces: too few candidates satisfy its where");

        var (tiltLo, tiltHi) = ctx.ScatterTiltDeg;
        for (var k = 0; k < kept.Count; k++)
        {
            var (p, n, loc) = kept[k];
            var seed = Stream(ctx, g.Id, k);
            var spin = MathF.Tau * seed.Next();
            var tilt = Mathf.DegToRad(tiltLo + (tiltHi - tiltLo) * seed.Next());
            var tiltAz = MathF.Tau * seed.Next();
            var size = g.Size.Lo + (g.Size.Hi - g.Size.Lo) * seed.Next();
            var sink = g.Sink.Lo + (g.Sink.Hi - g.Sink.Lo) * seed.Next();

            // +Y along the surface normal, spun about it, then tilted about a tangent axis at a hashed azimuth.
            var t0 = Perpendicular(n);
            var t1 = n.Cross(t0);
            var xAxis = MathF.Cos(spin) * t0 + MathF.Sin(spin) * t1;
            var tiltAxis = MathF.Cos(tiltAz) * t0 + MathF.Sin(tiltAz) * t1;
            var tq = new Quaternion(tiltAxis.Normalized(), tilt);
            var yAxis = (tq * n).Normalized();
            xAxis = (tq * xAxis).Normalized();
            var zAxis = xAxis.Cross(yAxis);
            var basis = new Basis(xAxis, yAxis, zAxis);
            var q = new Quaternion(basis).Normalized();
            var rides = HostJoint(host, loc.BoneS, ctx);
            for (var ti = 0; ti < tParts.Count; ti++)
            {
                // The height the sink is a fraction of: the sized template's own extent along its local Y.
                var sized = Place(tParts[ti], Vector3.Zero, Basis.Identity, Quaternion.Identity, size);
                var height = Bake(sized, ctx.Bones, 0f, true).Bounds.Size.Y;
                var origin = p - n * (sink * height);
                var placed = Place(tParts[ti], origin, basis, q, size);
                var tRides = tParts[ti].Rides is { } own && own != "@anchor" ? own : rides;
                res.Parts.Add(Inherit(placed, g, CopyId(g.Id, k, tParts.Count, tParts[ti].Id, ti), tRides, null, tParts[ti].JoinPart));
            }
        }
    }

    /// <summary>Whether every interval a scatter's where sets holds (closed intervals): the host-local s, v,
    /// cos and local x/y/z/rYZ, and the body y, normal y and |z| at the projected point.</summary>
    private static bool Holds(RegionWhen w, PartLocal l, Vector3 p, Vector3 n)
    {
        static bool In((float, float)? r, float x) => r is not { } iv || (x >= iv.Item1 && x <= iv.Item2);
        return In(w.S, l.S) && In(w.V, l.V) && In(w.CosTheta, l.CosTheta) && In(w.LocalX, l.L.X) && In(w.LocalY, l.L.Y)
               && In(w.LocalZ, l.L.Z) && In(w.LocalRadialYZ, l.RadialYZ) && In(w.Y, p.Y) && In(w.Ny, n.Y) && In(w.AbsZ, MathF.Abs(p.Z));
    }

    /// <summary>
    /// Spec 3.6 tines: for each s_i, base = the host loft's centre at s_i + side_perp 0.8 r(s_i), where
    /// side_perp is the side direction made perpendicular to the host tangent and r the section's radius in
    /// that direction; direction = normalize(side + 0.3 T(s_i)); a pointed DETAIL loft
    /// [base, base + dir len 0.6 + (0, .02, 0), base + dir len + (0, .05, 0)] with radius r0 -&gt; r1, riding the
    /// host's joint at s_i.
    /// </summary>
    private static void ExpandTines(BodyConfig.TinesSpec g, GenContext ctx, GenResult res)
    {
        var n = g.At.Length;
        if (n == 0) return;
        if (ctx.Host(g.Host) is not LoftShape host)
        {
            AddNotice(res, $"[body] tines '{g.Id}' host '{g.Host}' is not a loft of this body");
            return;
        }
        if (g.Len.Length == 0)
        {
            AddNotice(res, $"[body] tines '{g.Id}' has no len; no tines emitted");
            return;
        }
        if (g.Len.Length > n)
            AddNotice(res, $"[body] tines '{g.Id}' lists {g.Len.Length} lengths for {n} tines; the extra lengths are ignored");
        var hostLoft = (LoftDef)host.Def;
        for (var i = 0; i < n; i++)
        {
            var s = Clamp01(g.At[i]);
            var sec = host.SectionAt(s);
            var tan = sec.Frame.T;
            var side = Unit(g.Side - tan * g.Side.Dot(tan), sec.Frame.N);
            var cn = side.Dot(sec.Frame.N);
            var cb = side.Dot(sec.Frame.B);
            // The ellipse's radius along the side direction: ab / sqrt((b cos)^2 + (a sin)^2).
            var rr = sec.A * sec.B / MathF.Sqrt(MathF.Max(1e-12f, (sec.B * cn) * (sec.B * cn) + (sec.A * cb) * (sec.A * cb)));
            var bse = sec.Center + side * (0.8f * rr);
            var dir = Unit(g.Side + 0.3f * tan, side);
            var len = TineLength(g.Len, i, n);
            Vector3[] ctrl = [bse, bse + dir * len * 0.6f + new Vector3(0f, 0.02f, 0f), bse + dir * len + new Vector3(0f, 0.05f, 0f)];
            ProfileKey[] prof = [new(0f, g.Radius.R0, g.Radius.R0), new(1f, g.Radius.R1, g.Radius.R1)];
            var boneS = hostLoft.Bone is not null ? hostLoft.T0 + (hostLoft.T1 - hostLoft.T0) * s : float.NaN;
            var rides = HostJoint(host, boneS, ctx);
            res.Parts.Add(new LoftDef($"{g.Id}.{i.ToString(CultureInfo.InvariantCulture)}", PartKind.Loft, Fuse.Detail, PartOp.Union,
                                      g.JoinPart, g.JoinK, g.Swatch, g.Regions.ToArray(), rides, null, g.Sway, g.Lod2, g.Skirt, g.Module, 0f, g.Id,
                                      ctrl, 0f, 1f, FrameMode.Rmf, new Vector3(1f, 0f, 0f), prof, [], 2f, CapKind.Round, CapKind.Point, 0f));
        }
    }

    /// <summary>
    /// The tine length rule (W1.0 decision 27, stated here): one length per tine when the list is as long as
    /// the At list; a single length for every tine; otherwise the listed lengths are a ramp, evenly spaced over
    /// the tine index and linearly interpolated (inferno_drake's ridge, 6 tines with len=[.03, .02], runs
    /// .030, .028, .026, .024, .022, .020).
    /// </summary>
    private static float TineLength(float[] len, int i, int n)
    {
        if (len.Length >= n) return len[i];
        if (len.Length == 1 || n == 1) return len[0];
        var x = i / (float)(n - 1) * (len.Length - 1);
        var k = Math.Min((int)MathF.Floor(x), len.Length - 2);
        return len[k] + (len[k + 1] - len[k]) * (x - k);
    }
}
