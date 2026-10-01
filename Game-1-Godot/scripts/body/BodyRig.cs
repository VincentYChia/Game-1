using Godot;

namespace Game1.Godot;

// Engine-free (spec 2.2): Godot math types only, no GD.* call, no Skeleton3D / Skin. The engine skeleton is
// built FROM this rig (BodyAssets, wave 2); nothing is ever read back from it (spec 5.2).
//
// Every quaternion here goes through BodyPoseMath rather than the Godot operators: GodotSharp's Quaternion
// operators throw on a denormalised operand in Debug builds, and a pose that drifted by 1e-7 must degrade to
// a renormalised pose, never to an exception inside a physics tick.

/// <summary>
/// The skeleton of one species (spec 5.1). Every quantity is in TILES (plan units × Unit), rest orientation
/// is identity for every joint, and joint i is <c>BodyRules.JointOrder(recipe)[i]</c> - the order the mesher's
/// skin indices use.
/// </summary>
public sealed class BodyRig
{
    /// <summary>Spec 5.1 joint budget, root included (golem_stone's 15 and wolf_grey's 23 both count root).</summary>
    internal const int MaxJoints = 48;

    private readonly string[] _jointIds;
    private readonly int[] _parents;
    private readonly Vector3[] _pivots;
    private readonly Vector3[] _restLocal;
    private readonly Transform3D[] _binds;
    private readonly JointLimit?[] _limits;
    private readonly BodyChain[] _chains;
    private readonly List<string> _notices = new();
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    // Per joint: the bone (index into Chains) that owns it, -1 for root; and the rest direction of the
    // segment it drives (to the next joint of its bone, else to the bone's tip), the twist axis of 5.7.3's
    // swing-twist clamp. Rest orientation is identity, so these body directions are also joint-local.
    private readonly int[] _chainOfJoint;
    private readonly Vector3[] _twistAxis;

    private BodyRig(BodyRecipe recipe, BodyRestGeometry rest, int n)
    {
        Recipe = recipe;
        Rest = rest;
        _jointIds = new string[n];
        _parents = new int[n];
        _pivots = new Vector3[n];
        _restLocal = new Vector3[n];
        _binds = new Transform3D[n];
        _limits = new JointLimit?[n];
        _chainOfJoint = new int[n];
        _twistAxis = new Vector3[n];
        _chains = new BodyChain[recipe.Bones.Length];
    }

    /// <summary>
    /// Builds the rig from a resolved recipe and the LOD0 build's rest geometry. Spec 5.1 writes the call as
    /// <c>BodyRig.Build(BodyRecipe, BodyRestGeometry)</c>, but the same section reads the config twice: joint
    /// limits come from animation.limits by role, then the plan's limits, then the bone's own; and the rest
    /// crouch is searched with feet.crouchMax, crouchStep and stanceStrain. Neither is in the recipe, so the
    /// config is a third parameter (reported as an API request by W1.0). Throws on a recipe over the 48-joint
    /// budget; the caller turns that into a MISS (spec 2.10, D19).
    /// </summary>
    public static BodyRig Build(BodyRecipe recipe, BodyRestGeometry rest, BodyConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(rest);
        ArgumentNullException.ThrowIfNull(cfg);

        var order = BodyRules.JointOrder(recipe);
        // 5.1: an authored recipe over budget is a MISS. The resolver thins derived recipes before this, so
        // reaching the throw means a species row, and the caller's MISS path names it.
        if (order.Count > MaxJoints)
            throw new InvalidOperationException(
                $"[body] {recipe.EnemyId}: {order.Count} joints exceed the {MaxJoints}-joint budget (spec 5.1)");

        var rig = new BodyRig(recipe, rest, order.Count);
        rig.Fill(order, cfg);
        return rig;
    }

    private void Fill(IReadOnlyList<string> order, BodyConfig cfg)
    {
        var unit = Recipe.Unit;
        for (var i = 0; i < order.Count; i++) { _jointIds[i] = order[i]; _index[order[i]] = i; }

        _parents[0] = -1;
        _pivots[0] = Vector3.Zero;
        _restLocal[0] = Vector3.Zero;
        _binds[0] = Transform3D.Identity;
        _limits[0] = null;
        _chainOfJoint[0] = -1;
        _twistAxis[0] = Vector3.Up;

        var boneIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var planLimits = cfg.Plans.TryGetValue(Recipe.Plan, out var plan) ? plan.Limits : null;
        var legs = new List<LegChain>();
        var j = 1;
        for (var b = 0; b < Recipe.Bones.Length; b++)
        {
            var bone = Recipe.Bones[b];
            // Decision 6: the resolver emits bones parents-first and the rig is the one that rejects a recipe
            // that is not, because every joint's parent must already have a pivot when the joint is placed.
            if (bone.Parent is { } p && !boneIndex.ContainsKey(p))
                throw new InvalidOperationException(
                    $"[body] {Recipe.EnemyId}: bone '{bone.Id}' precedes its parent '{p}' (bones must be parents-first, spec 5.1)");
            if (boneIndex.ContainsKey(bone.Id))
                throw new InvalidOperationException($"[body] {Recipe.EnemyId}: duplicate bone id '{bone.Id}'");
            boneIndex[bone.Id] = b;

            var joints = new int[bone.Joints.Length];
            for (var k = 0; k < bone.Joints.Length; k++, j++)
            {
                var ctrlIdx = bone.Joints[k];
                if (ctrlIdx < 0 || ctrlIdx >= bone.Ctrl.Length)
                    throw new InvalidOperationException(
                        $"[body] {Recipe.EnemyId}: bone '{bone.Id}' joint index {ctrlIdx} is outside its {bone.Ctrl.Length} control points");
                joints[k] = j;
                _pivots[j] = bone.Ctrl[ctrlIdx] * unit;
                _parents[j] = k > 0 ? j - 1 : ParentJointOf(bone);
                _restLocal[j] = _pivots[j] - _pivots[_parents[j]];
                _binds[j] = Transform3D.Identity.Translated(-_pivots[j]);
                _limits[j] = LimitFor(bone, k, planLimits, cfg.Animation.Limits);
                _chainOfJoint[j] = b;
            }

            // The segment a joint drives runs to the next joint of its bone, the last one to the tip (spec 5.1
            // "the lower segment"). A zero segment (two joints on one control point) keeps +Y so the clamp's
            // swing-twist split stays defined.
            var tip = bone.Ctrl[^1] * unit;
            for (var k = 0; k < joints.Length; k++)
            {
                var to = k + 1 < joints.Length ? _pivots[joints[k + 1]] : tip;
                var d = to - _pivots[joints[k]];
                _twistAxis[joints[k]] = d.LengthSquared() > 1e-12f ? d.Normalized() : Vector3.Up;
            }

            var segs = new float[Math.Max(0, joints.Length - 1)];
            var total = 0f;
            for (var k = 0; k + 1 < joints.Length; k++)
            {
                segs[k] = (_pivots[joints[k + 1]] - _pivots[joints[k]]).Length();
                total += segs[k];
            }
            var lower = joints.Length > 0 ? tip - _pivots[joints[^1]] : Vector3.Zero;
            total += lower.Length();
            Vector3? foot = bone.Foot is { } f ? f * unit : null;
            _chains[b] = new BodyChain(bone.Id, bone.Role, joints, tip, foot, segs, lower, total);

            if (BodyRules.IsLegRole(bone.Role))
            {
                // Spec 2.4: a leg-role bone has exactly 3 joints and a foot unless its gait is Hover. A leg that
                // breaks that is not an IK leg; it is reported rather than half-solved.
                if (joints.Length != 3 || foot is null)
                {
                    if (Recipe.Gait.Kind != GaitKind.Hover)
                        _notices.Add($"[body] {Recipe.EnemyId}: leg '{bone.Id}' has {joints.Length} joints and " +
                                     $"{(foot is null ? "no" : "a")} foot; it is posed as a plain chain, not an IK leg");
                    continue;
                }
                var hip = _pivots[joints[0]];
                var knee = _pivots[joints[1]];
                var ankle = _pivots[joints[2]];
                var l1 = (knee - hip).Length();
                var l2 = (ankle - knee).Length();
                legs.Add(new LegChain(bone.Id, bone.Role, b, joints[0], joints[1], joints[2], l1, l2, l1 + l2,
                                      foot.Value, ankle - foot.Value));
            }

            int ParentJointOf(BoneDef bn)
            {
                if (bn.Parent is null) return 0;
                var want = BodyRules.JointId(bn.Parent, bn.ParentJoint);
                if (_index.TryGetValue(want, out var pj) && pj < j) return pj;
                // Spec 5.1 names <parent>.<ParentJoint>. When that control point carries no joint, the bone
                // rides the parent's last joint at or before it - 2.4's "@anchor" rule for the same question -
                // and says so, rather than silently hanging off the root.
                var parent = Recipe.Bones[boneIndex[bn.Parent]];
                var best = -1;
                foreach (var c in parent.Joints)
                    if (c <= bn.ParentJoint && (best < 0 || c > best)) best = c;
                if (best < 0 && parent.Joints.Length > 0) best = parent.Joints[0];
                _notices.Add($"[body] {Recipe.EnemyId}: bone '{bn.Id}' parent joint '{want}' is not a joint; it rides " +
                             (best < 0 ? "root" : $"'{BodyRules.JointId(bn.Parent, best)}'"));
                return best < 0 ? 0 : _index[BodyRules.JointId(bn.Parent, best)];
            }
        }
        _legsList = legs;
        FillLegs(cfg);
    }

    private List<LegChain> _legsList = new();

    private void FillLegs(BodyConfig cfg)
    {
        Legs = _legsList;
        LegLength = _legsList.Count == 0 ? 0f : _legsList.Average(l => _pivots[l.Hip].Y);

        var gait = Recipe.Gait;
        var legged = IsLeggedGait(gait.Kind) && _legsList.Count > 0;
        if (!legged)
        {
            Crouch = 0f;
            CrouchFound = true;
            StanceStrain = 0f;
            return;
        }

        // 5.1: the stance excursions for each table of the body's gait (walk, and trot for Quad).
        var tables = new List<(float Stride, float Duty)> { (gait.Stride, gait.Duty) };
        if (gait.Kind == GaitKind.Quad) tables.Add((gait.TrotStride, gait.TrotDuty));
        var feet = cfg.Animation.Feet;
        var step = feet.CrouchStep * LegLength;
        var max = feet.CrouchMax * LegLength;
        // An integer step count, not a float accumulator: 30 additions of 0.005 do not land on 0.15 exactly,
        // and the last candidate must be crouchMax itself.
        var steps = feet.CrouchStep > 0f ? (int)Math.Round(feet.CrouchMax / feet.CrouchStep) : 0;
        var worstLeg = "";
        var worst = 0f;
        for (var i = 0; i <= steps; i++)
        {
            var c = feet.CrouchStep > 0f ? i * step : 0f;
            var (strain, leg) = WorstStanceStrain(c, tables);
            if (strain <= feet.StanceStrain)
            {
                Crouch = c;
                CrouchFound = true;
                StanceStrain = strain;
                return;
            }
            worst = strain; worstLeg = leg;
        }
        Crouch = max;
        CrouchFound = false;
        StanceStrain = worst;
        _notices.Add($"[body] {Recipe.EnemyId}: NOSLACK - no rest crouch up to {feet.CrouchMax:0.###} of leg length " +
                     $"keeps leg '{worstLeg}' within stanceStrain {feet.StanceStrain:0.###} (strain {worst:0.###} at the cap)");
    }

    /// <summary>Quad, Multipod6, Multipod8 and Biped: the gaits whose legs plant (spec 5.6).</summary>
    internal static bool IsLeggedGait(GaitKind k)
        => k is GaitKind.Quad or GaitKind.Multipod6 or GaitKind.Multipod8 or GaitKind.Biped;

    /// <summary>
    /// The largest stance-excursion strain of 5.1 with the body lowered by <paramref name="crouch"/>: for each
    /// leg the four points footRest ± H·x̂ and footRest ± H·t̂ (t̂ the horizontal tangent of footRest about the
    /// origin), H = duty·stride·Unit/2, each measured hip to ankle with the lower segment in its rest
    /// orientation (D44).
    /// </summary>
    private (float Strain, string Leg) WorstStanceStrain(float crouch, List<(float Stride, float Duty)> tables)
    {
        var worst = 0f;
        var leg = "";
        var ex = new Vector3[4];
        foreach (var l in _legsList)
        {
            var hip = _pivots[l.Hip] - new Vector3(0f, crouch, 0f);
            var d0 = (_pivots[l.Ankle] - hip).Length();
            var fr = l.FootRest;
            var hx = Mathf.Sqrt(fr.X * fr.X + fr.Z * fr.Z);
            // A foot directly under the origin has no turning tangent; a turn does not move it.
            var t = hx > 1e-6f ? new Vector3(-fr.Z / hx, 0f, fr.X / hx) : Vector3.Zero;
            foreach (var (stride, duty) in tables)
            {
                var h = duty * stride * Recipe.Unit * 0.5f;
                ex[0] = new Vector3(h, 0f, 0f); ex[1] = new Vector3(-h, 0f, 0f); ex[2] = t * h; ex[3] = -t * h;
                foreach (var e in ex)
                {
                    var d = (fr + e + l.AnkleOffset - hip).Length();
                    var s = StrainOf(d, d0, l.IkReach);
                    if (s > worst) { worst = s; leg = l.Bone; }
                }
            }
        }
        return (worst, leg);
    }

    /// <summary>
    /// Spec 5.6's strain: the fraction of a leg's extension slack in use, <c>max(0, d − d0)/(ikReach − d0)</c>.
    /// 0 at the rest crouch, 1 where the two-bone IK is fully extended. A leg with no slack at all (a straight
    /// leg at crouch 0) has infinite strain for any extension, which is what makes the crouch search move.
    /// </summary>
    internal static float StrainOf(float d, float d0, float ikReach)
    {
        var slack = ikReach - d0;
        var over = d - d0;
        if (over <= 0f) return 0f;
        return slack > 1e-7f ? over / slack : float.PositiveInfinity;
    }

    private static JointLimit? LimitFor(BoneDef bone, int k, Dictionary<BoneRole, JointLimit[]>? plan,
                                        Dictionary<BoneRole, JointLimit[]> anim)
    {
        // 5.1 / 2.4: the bone's own list overrides per joint (already mirrored by the resolver, decision 19);
        // otherwise the plan's role list, then animation.limits. The last entry of a list repeats.
        if (bone.Limits is { Length: > 0 } own) return own[Math.Min(k, own.Length - 1)];
        JointLimit[]? list = null;
        if (plan is not null && plan.TryGetValue(bone.Role, out var pl) && pl.Length > 0) list = pl;
        else if (anim.TryGetValue(bone.Role, out var al) && al.Length > 0) list = al;
        if (list is null) return null;
        var lim = list[Math.Min(k, list.Length - 1)];
        // Decision 19: role-level hinges are authored for the .R side; a left bone gets the mirrored axis so a
        // positive angle opens both sides outward.
        if (lim.HingeAxis is { } a && IsLeft(bone.Id)) lim = lim with { HingeAxis = BodyRules.MirrorAxis(a) };
        return lim;
    }

    private static bool IsLeft(string id)
    {
        foreach (var seg in id.Split('.'))
            if (seg == "L") return true;
        return false;
    }

    /// <summary>The recipe this rig was built from.</summary>
    internal BodyRecipe Recipe { get; }

    /// <summary>Number of joints, root included.</summary>
    public int JointCount => _jointIds.Length;

    /// <summary>Joint ids: [0] = "root", then "&lt;bone&gt;.&lt;ctrlIndex&gt;" (<see cref="BodyRules.JointOrder"/>).</summary>
    public IReadOnlyList<string> JointIds => _jointIds;

    /// <summary>Parent joint index per joint; -1 for the root.</summary>
    public IReadOnlyList<int> Parents => _parents;

    /// <summary>Rest pivot per joint, tiles, body space (the root at the origin).</summary>
    public IReadOnlyList<Vector3> Pivots => _pivots;

    /// <summary>Rest local translation per joint: pivot minus parent pivot.</summary>
    public IReadOnlyList<Vector3> RestLocal => _restLocal;

    /// <summary>Bind per joint: <c>Transform3D.Identity.Translated(-pivot)</c>.</summary>
    public IReadOnlyList<Transform3D> Binds => _binds;

    /// <summary>The limit each joint is clamped to once per posed tick; null for the root.</summary>
    public IReadOnlyList<JointLimit?> Limits => _limits;

    /// <summary>One chain per bone, in recipe order.</summary>
    public IReadOnlyList<BodyChain> Chains => _chains;

    /// <summary>The chains with a leg role (exactly 3 joints each).</summary>
    public IReadOnlyList<LegChain> Legs { get; private set; } = [];

    /// <summary>legLen: the mean hip height of the leg chains, tiles; 0 for a legless body.</summary>
    public float LegLength { get; private set; }

    /// <summary>The rest crouch, tiles (0 on non-legged gaits). APEX sits at Rest.ApexY − Crouch (spec 6.1).</summary>
    public float Crouch { get; private set; }

    /// <summary>False when no crouch up to crouchMax·legLen gave every stance excursion its slack: the build
    /// line prints NOSLACK and a shipped row fails LegsHaveStanceSlack (spec 5.1, 8).</summary>
    public bool CrouchFound { get; private set; }

    /// <summary>The largest stance-excursion strain at <see cref="Crouch"/> (the build line's "stance").</summary>
    public float StanceStrain { get; private set; }

    /// <summary>The LOD0 rest geometry the rig was built with (APEX, topple pivots, whip clearance, support
    /// samples, and the rim the pose solver writes to fx.w).</summary>
    public BodyRestGeometry Rest { get; }

    /// <summary>Rig notices (for example a crouch search that failed, naming the leg and its strain).</summary>
    public IReadOnlyList<string> Notices => _notices;

    /// <summary>The index of a joint id, or -1.</summary>
    public int IndexOf(string jointId) => jointId is not null && _index.TryGetValue(jointId, out var i) ? i : -1;

    /// <summary>The chain (index into <see cref="Chains"/>) owning joint <paramref name="joint"/>; -1 for root.</summary>
    internal int ChainOfJoint(int joint) => _chainOfJoint[joint];

    /// <summary>The rest direction of the segment joint <paramref name="joint"/> drives: the twist axis of its
    /// swing-twist limit (spec 5.7.3).</summary>
    internal Vector3 TwistAxis(int joint) => _twistAxis[joint];

    /// <summary><c>global[0] = identity; global[j] = global[parent] * new Transform3D(new Basis(local[j]), restLocal[j])</c> (spec 5.1).</summary>
    public void Fk(ReadOnlySpan<Quaternion> local, Span<Transform3D> global)
    {
        if (local.Length < JointCount || global.Length < JointCount)
            throw new ArgumentException($"Fk needs {JointCount} joints, got local {local.Length} / global {global.Length}");
        global[0] = Transform3D.Identity;
        for (var j = 1; j < JointCount; j++)
            global[j] = global[_parents[j]] * new Transform3D(new Basis(BodyPoseMath.Norm(local[j])), _restLocal[j]);
    }
}

/// <summary>
/// One bone's chain (spec 5.1): its joint indices, tip (last control point), foot, role, the segment lengths
/// between consecutive joints, the lower segment (tip − last joint) and L = the segment lengths plus the lower
/// segment's length, the reach an Aim target scales (spec 5.7.3). Tiles.
/// </summary>
public sealed record BodyChain(string Bone, BoneRole Role, int[] Joints, Vector3 Tip, Vector3? Foot,
                               float[] Segments, Vector3 LowerSegment, float L);

/// <summary>
/// A leg chain (spec 5.1): hip, knee and ankle joint indices; l1 = |knee − hip|, l2 = |ankle − knee|,
/// IkReach = l1 + l2; FootRest = the bone's Foot × Unit; AnkleOffset = ankle − FootRest. Tiles.
/// <see cref="Chain"/> indexes <see cref="BodyRig.Chains"/>.
/// </summary>
public sealed record LegChain(string Bone, BoneRole Role, int Chain, int Hip, int Knee, int Ankle,
                              float L1, float L2, float IkReach, Vector3 FootRest, Vector3 AnkleOffset);

/// <summary>
/// The quaternion arithmetic the rig and the pose solver share, written on the struct's fields. GodotSharp's
/// Quaternion constructor, operators and Slerp assert normalisation in Debug builds (they throw), so a pose
/// assembled from a dozen products would turn float drift into an exception mid-tick. Every function here
/// renormalises instead, and every one is total: a zero axis or a zero vector answers the identity.
/// </summary>
internal static class BodyPoseMath
{
    internal static readonly Quaternion Id = new(0f, 0f, 0f, 1f);

    internal static Quaternion Norm(Quaternion q)
    {
        var l = MathF.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
        if (!(l > 1e-12f) || !float.IsFinite(l)) return Id;
        return new Quaternion(q.X / l, q.Y / l, q.Z / l, q.W / l);
    }

    /// <summary>Rotation of <paramref name="rad"/> radians about <paramref name="axis"/> (right-hand rule).</summary>
    internal static Quaternion Axis(Vector3 axis, float rad)
    {
        var l = axis.Length();
        if (!(l > 1e-12f) || !float.IsFinite(rad)) return Id;
        var s = MathF.Sin(rad * 0.5f) / l;
        return new Quaternion(axis.X * s, axis.Y * s, axis.Z * s, MathF.Cos(rad * 0.5f));
    }

    internal static Quaternion AxisDeg(Vector3 axis, float deg) => Axis(axis, Mathf.DegToRad(deg));

    /// <summary>Hamilton product a·b (apply b first, then a).</summary>
    internal static Quaternion Mul(Quaternion a, Quaternion b) => new(
        a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
        a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
        a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
        a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

    internal static Quaternion Inv(Quaternion q) => new(-q.X, -q.Y, -q.Z, q.W);

    internal static Vector3 Rot(Quaternion q, Vector3 v)
    {
        var u = new Vector3(q.X, q.Y, q.Z);
        var t = 2f * u.Cross(v);
        return v + q.W * t + u.Cross(t);
    }

    /// <summary>Shortest-arc rotation carrying direction <paramref name="from"/> onto <paramref name="to"/>, with
    /// the 180-degree fallback axis perpendicular to the input (spec 5.7.3 FromTo).</summary>
    internal static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        var lf = from.Length();
        var lt = to.Length();
        if (!(lf > 1e-12f) || !(lt > 1e-12f)) return Id;
        var a = from / lf;
        var b = to / lt;
        var d = a.Dot(b);
        if (d >= 1f - 1e-7f) return Id;
        if (d <= -1f + 1e-7f)
        {
            var perp = MathF.Abs(a.X) < 0.9f ? a.Cross(Vector3.Right) : a.Cross(Vector3.Up);
            return Axis(perp, MathF.PI);
        }
        var c = a.Cross(b);
        return Norm(new Quaternion(c.X, c.Y, c.Z, 1f + d));
    }

    /// <summary>Spherical interpolation along the shorter arc; t is clamped to [0, 1].</summary>
    internal static Quaternion Slerp(Quaternion a, Quaternion b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        a = Norm(a); b = Norm(b);
        var dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
        if (dot < 0f) { b = new Quaternion(-b.X, -b.Y, -b.Z, -b.W); dot = -dot; }
        if (dot > 0.9995f)
            return Norm(new Quaternion(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.W + (b.W - a.W) * t));
        var th = MathF.Acos(Math.Clamp(dot, -1f, 1f));
        var s = MathF.Sin(th);
        var wa = MathF.Sin((1f - t) * th) / s;
        var wb = MathF.Sin(t * th) / s;
        return Norm(new Quaternion(a.X * wa + b.X * wb, a.Y * wa + b.Y * wb, a.Z * wa + b.Z * wb, a.W * wa + b.W * wb));
    }

    /// <summary>The rotation angle of a unit quaternion, radians in [0, π].</summary>
    internal static float Angle(Quaternion q)
    {
        q = Norm(q);
        var w = Math.Clamp(MathF.Abs(q.W), 0f, 1f);
        return 2f * MathF.Acos(w);
    }

    /// <summary>
    /// A local rotation clamped to its joint limit (spec 5.7.3 / 2.4). A hinge keeps only the rotation about
    /// its axis, clamped to [lo, hi] degrees by the right-hand rule. A cone splits the rotation into swing (the
    /// part that moves the segment's rest direction <paramref name="twistAxis"/>) and twist (about it), and
    /// clamps each: swing to <c>cone</c> degrees, twist to ±<c>twist</c>. A null limit leaves the joint free.
    /// </summary>
    internal static Quaternion Clamp(Quaternion q, JointLimit? lim, Vector3 twistAxis)
    {
        q = Norm(q);
        if (lim is null) return q;
        if (lim.HingeAxis is { } ha)
        {
            var axis = ha.Length() > 1e-12f ? ha.Normalized() : Vector3.Back;
            var proj = q.X * axis.X + q.Y * axis.Y + q.Z * axis.Z;
            var ang = 2f * MathF.Atan2(proj, q.W);
            if (ang > MathF.PI) ang -= 2f * MathF.PI;
            if (ang < -MathF.PI) ang += 2f * MathF.PI;
            var deg = Math.Clamp(Mathf.RadToDeg(ang), Math.Min(lim.HingeLo, lim.HingeHi), Math.Max(lim.HingeLo, lim.HingeHi));
            return AxisDeg(axis, deg);
        }
        var t = twistAxis.Length() > 1e-12f ? twistAxis.Normalized() : Vector3.Up;
        var p = q.X * t.X + q.Y * t.Y + q.Z * t.Z;
        var twist = new Quaternion(t.X * p, t.Y * p, t.Z * p, q.W);
        twist = twist.X * twist.X + twist.Y * twist.Y + twist.Z * twist.Z + twist.W * twist.W > 1e-16f ? Norm(twist) : Id;
        var swing = Norm(Mul(q, Inv(twist)));

        var twAng = 2f * MathF.Atan2(twist.X * t.X + twist.Y * t.Y + twist.Z * t.Z, twist.W);
        if (twAng > MathF.PI) twAng -= 2f * MathF.PI;
        if (twAng < -MathF.PI) twAng += 2f * MathF.PI;
        var twMax = Mathf.DegToRad(MathF.Max(0f, lim.Twist));
        var twC = Math.Clamp(twAng, -twMax, twMax);

        var swAng = Angle(swing);
        var coneMax = Mathf.DegToRad(MathF.Max(0f, lim.Cone));
        Quaternion swC;
        if (swAng <= coneMax) swC = swing;
        else
        {
            var sa = new Vector3(swing.X, swing.Y, swing.Z);
            if (swing.W < 0f) sa = -sa;
            swC = Axis(sa, coneMax);
        }
        return Norm(Mul(swC, Axis(t, twC)));
    }

    /// <summary>True when a (clamped) local sits on its limit, within 0.05°: a hinge at either bound, a cone's
    /// swing at the cone, or a twist at its range. The report behind 9.1's "clamped cases are listed".</summary>
    internal static bool OnLimit(Quaternion q, JointLimit? lim, Vector3 twistAxis)
    {
        if (lim is null) return false;
        const float eps = 0.05f * MathF.PI / 180f;
        q = Norm(q);
        if (lim.HingeAxis is { } ha)
        {
            var axis = ha.Length() > 1e-12f ? ha.Normalized() : Vector3.Back;
            var ang = 2f * MathF.Atan2(q.X * axis.X + q.Y * axis.Y + q.Z * axis.Z, q.W);
            var lo = Mathf.DegToRad(Math.Min(lim.HingeLo, lim.HingeHi)); var hi = Mathf.DegToRad(Math.Max(lim.HingeLo, lim.HingeHi));
            return ang <= lo + eps || ang >= hi - eps;
        }
        var t = twistAxis.Length() > 1e-12f ? twistAxis.Normalized() : Vector3.Up;
        var p = q.X * t.X + q.Y * t.Y + q.Z * t.Z;
        var twist = Norm(new Quaternion(t.X * p, t.Y * p, t.Z * p, q.W));
        var swing = Norm(Mul(q, Inv(twist)));
        var tw = MathF.Abs(2f * MathF.Atan2(twist.X * t.X + twist.Y * t.Y + twist.Z * t.Z, twist.W));
        if (tw > MathF.PI) tw = 2f * MathF.PI - tw;
        return Angle(swing) >= Mathf.DegToRad(lim.Cone) - eps || tw >= Mathf.DegToRad(lim.Twist) - eps;
    }

    /// <summary>
    /// Spec 5.7.3's analytic two-bone IK. Positions are in one space (joint space); <paramref name="a"/> is
    /// joint 0's posed position, <paramref name="j0"/>..<paramref name="j2"/> the rest pivots, <paramref name="pole"/>
    /// the bend direction. Returns the GLOBAL rotations R0 (joint 0) and R1 (joint 1) and the clamped reach d.
    /// Finite for every finite target, including T at A (ê falls back to the rest direction) and T far beyond
    /// reach (d clamps to l1 + l2 − 1e−4).
    /// </summary>
    internal static (Quaternion R0, Quaternion R1, float D) TwoBone(Vector3 a, Vector3 target, Vector3 pole,
                                                                   Vector3 j0, Vector3 j1, Vector3 j2)
    {
        var l1 = (j1 - j0).Length();
        var l2 = (j2 - j1).Length();
        var toT = target - a;
        var dist = toT.Length();
        var e = dist > 1e-9f && float.IsFinite(dist) ? toT / dist : SafeDir(j2 - j0);
        var lo = MathF.Abs(l1 - l2) + 1e-4f;
        var hi = l1 + l2 - 1e-4f;
        var d = hi > lo ? Math.Clamp(float.IsFinite(dist) ? dist : hi, lo, hi) : MathF.Max(hi, 1e-4f);
        var pp = pole - pole.Dot(e) * e;
        if (pp.LengthSquared() < 1e-12f)
        {
            // A pole parallel to the reach names no bend plane; any perpendicular gives a finite knee.
            pp = MathF.Abs(e.Y) < 0.9f ? e.Cross(Vector3.Up) : e.Cross(Vector3.Right);
        }
        var ph = pp.Normalized();
        var cosA = l1 > 1e-9f && d > 1e-9f ? Math.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f) : 1f;
        var alpha = MathF.Acos(cosA);
        var k = a + l1 * (MathF.Cos(alpha) * e + MathF.Sin(alpha) * ph);
        var r0 = FromTo(j1 - j0, k - a);
        var tp = a + e * d;
        var r1 = Norm(Mul(FromTo(Rot(r0, j2 - j1), tp - k), r0));
        return (r0, r1, d);
    }

    /// <summary>
    /// The rotation of an (orthonormal, possibly drifted) basis as a unit quaternion, by Shepperd's method.
    /// Godot's Quaternion(Basis) throws in Debug when the basis is not a rotation to its tolerance; a global
    /// built from a dozen products is a rotation to float precision, and must read as one.
    /// </summary>
    internal static Quaternion RotOf(Basis b)
    {
        // Columns are the images of X, Y, Z: m[row, col].
        var cx = b.Column0; var cy = b.Column1; var cz = b.Column2;
        float m00 = cx.X, m10 = cx.Y, m20 = cx.Z, m01 = cy.X, m11 = cy.Y, m21 = cy.Z, m02 = cz.X, m12 = cz.Y, m22 = cz.Z;
        var tr = m00 + m11 + m22;
        Quaternion q;
        if (tr > 0f)
        {
            var s = MathF.Sqrt(tr + 1f) * 2f;
            q = new Quaternion((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25f * s);
        }
        else if (m00 > m11 && m00 > m22)
        {
            var s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
            q = new Quaternion(0.25f * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
        }
        else if (m11 > m22)
        {
            var s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
            q = new Quaternion((m01 + m10) / s, 0.25f * s, (m12 + m21) / s, (m02 - m20) / s);
        }
        else
        {
            var s = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
            q = new Quaternion((m02 + m20) / s, (m12 + m21) / s, 0.25f * s, (m10 - m01) / s);
        }
        return Norm(q);
    }

    internal static Vector3 SafeDir(Vector3 v)
        => v.LengthSquared() > 1e-18f ? v.Normalized() : Vector3.Right;
}
