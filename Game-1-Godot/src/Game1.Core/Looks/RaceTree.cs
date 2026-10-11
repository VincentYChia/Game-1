using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

// The race tree in Core (people spec 4.7, revision 3, task S1b): the one function that turns a race of
// humanoid-kit.json into a plain species row, and the readings every later people task takes from that row - the
// landmarks, the canonical frame's four maps (D100), the rest frame (D108), the race's motion, the mix preview
// (D93), the envelope's body (spec 9.1, 9.4) and the stored hit numbers (D95).
//
// WHY one composer, in Core, at the JSON level (D90): the engine's PeopleKit, Core's placer, the envelope estimate
// and the lints must all see the SAME body. The body system can patch a species row itself (set, add, remove,
// fact 95), but it does so inside the resolver, after the row's own bones - too late for Core, which cannot reach
// the resolver, and in the wrong order for the builds (the resolver would apply a race after the build). So the
// race is applied here to the row's JSON, in spec 3.1.10's order, and the engine parses the result exactly as it
// parsed revision 2's base (cfg.ParseSpeciesRow, D26). The steps are public so a test can run them in another
// order and watch the result go wrong (T42: the posture before the heads must fail the muzzle row).
//
// WHY Planoman's composition is provably inert (S1b's proof, EmptyDeltaIsTheRoot): G IS the Planoman and its
// block is an empty delta, so steps 2, 3 and 5 do nothing, and steps 4 and 6 perform exactly the node writes
// PeopleKit.BaseRow made before revision 3 - the same nodes reassigned with the same arithmetic in the same
// expressions - so the composed row serialises byte for byte as the saved revision-2 rows (fixtures/
// rev2-base-rows.json). Every revision-3 rule that could touch Planoman's row (a part riding a limb with absolute
// coordinates, a trapezius, a companion key) finds nothing to touch on revision 2's base.
//
// Engine-free and deterministic: doubles, no clock, no RNG, no static mutable state.

/// <summary>
/// A composed body's landmarks (people spec 3.1.5, D100), in plan units: CtrlS(1) and CtrlS(2) of the spine, the
/// right arm and the right leg (the arc-length fraction of each interior joint, fact 96), the ground-up height
/// ladder (ankle, knee, hip, waist, chest, neckBase, crown), and the head, hand and foot blob radii. Keyed exactly
/// as <see cref="KitCanon"/> is, so a body is compared with the canonical one key by key.
/// </summary>
public sealed record RaceLandmarks(IReadOnlyDictionary<string, (double Joint1, double Joint2)> BoneS,
                                   IReadOnlyDictionary<string, double> Heights, IReadOnlyDictionary<string, KitVec> Radii)
{
    /// <summary>Every landmark within <paramref name="tolerance"/> of the canonical block's (spec 3.1.5's
    /// inertness: a body that matches maps to itself bit for bit).</summary>
    public bool Matches(KitCanon canon, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(canon);
        static bool Close(double a, double b, double t) => Math.Abs(a - b) <= t;
        foreach (var key in KitCanon.BoneKeys)
        {
            if (!canon.BoneS.TryGetValue(key, out var c) || !BoneS.TryGetValue(key, out var a)) return false;
            if (!Close(c.Joint1, a.Joint1, tolerance) || !Close(c.Joint2, a.Joint2, tolerance)) return false;
        }
        foreach (var key in KitCanon.HeightKeys)
            if (!canon.Heights.TryGetValue(key, out var c) || !Heights.TryGetValue(key, out var a) || !Close(c, a, tolerance)) return false;
        foreach (var key in KitCanon.RadiiKeys)
        {
            if (!canon.Radii.TryGetValue(key, out var c) || !Radii.TryGetValue(key, out var a)) return false;
            if (!Close(c.X, a.X, tolerance) || !Close(c.Y, a.Y, tolerance) || !Close(c.Z, a.Z, tolerance)) return false;
        }
        return true;
    }
}

/// <summary>
/// D100's four maps from the canonical body (revision 2's row, every piece is authored on it) to one composed body
/// (spec 3.1.5): <see cref="BoneS"/> maps an s on spine, arm.X or leg.X piecewise-linearly through the interior
/// joints' CtrlS (any other bone, the neck included, is the identity); <see cref="Height"/> maps an absolute body y
/// piecewise-linearly through ground 0 and the height ladder; <see cref="AnchorScale"/> scales a vector of numeric
/// offset or R-term values on "head", "hand.X" or "foot.X" by the look's blob radii over the canonical ones, axis by
/// axis; <see cref="GearScale"/> is the race's factor on rigid gear sizes (rule 4). <see cref="IsIdentity"/> holds
/// when all four are the identity (no canon block, or a body whose landmarks match it within 1e-6 and whose gear
/// scale is 1). Race-owned pieces are never mapped: that is the caller's rule (a piece with a race owner skips the
/// map), not the map's.
/// </summary>
public sealed record CanonMap(Func<string, double, double> BoneS, Func<double, double> Height,
                              Func<string, KitVec, KitVec> AnchorScale, double GearScale, bool IsIdentity)
{
    /// <summary>The identity: every s, height and vector returned unchanged, gear scale exactly 1.</summary>
    public static readonly CanonMap Identity = new((_, s) => s, y => y, (_, v) => v, 1.0, true);
}

/// <summary>
/// A read-only view of a composed species row (a plain row with bones and parts, spec 3.1.10's output) through the
/// body system's own geometry rules, written once more in Core because Core cannot reference the engine-side
/// scripts: a bone is a centripetal Catmull-Rom spline through its controls, arc-length parameterised, with a
/// joint's s at CtrlS(k) (BodyGeometry.BoneSpline, fact 96), and a loft's profile is the monotone cubic through its
/// keys (Profile.Monotone). It reads the RIGHT side (".R" bones and parts; the left is their mirror). A missing bone
/// or part is an ArgumentException naming it, never a zero that would pass for a landmark.
/// </summary>
public sealed class RaceBody
{
    private readonly Dictionary<string, CoreSpline> _splines = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KitVec[]> _ctrl = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonObject> _parts = new(StringComparer.Ordinal);

    public RaceBody(JsonObject row)
    {
        Row = row ?? throw new ArgumentNullException(nameof(row));
        foreach (var bone in (row["bones"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            if (RaceTree.IdOf(bone) is not { } id || bone["ctrl"] is not JsonArray ctrl) continue;
            var pts = ctrl.OfType<JsonArray>().Select(RaceTree.Vec).ToArray();
            _ctrl[id] = pts;
            if (pts.Length >= 2) _splines[id] = new CoreSpline(pts);
        }
        foreach (var part in (row["parts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            if (RaceTree.IdOf(part) is { } id) _parts.TryAdd(id, part);
    }

    /// <summary>The row this view reads (not copied: the view is for reading).</summary>
    public JsonObject Row { get; }

    public bool HasBone(string id) => _ctrl.ContainsKey(id);
    public bool HasPart(string id) => _parts.ContainsKey(id);

    /// <summary>The part's JSON as the row holds it, or null.</summary>
    public JsonObject? Part(string id) => _parts.TryGetValue(id, out var p) ? p : null;

    /// <summary>Control point k of a bone, as written.</summary>
    public KitVec Ctrl(string bone, int k)
    {
        var pts = Controls(bone);
        if ((uint)k >= (uint)pts.Length) throw new ArgumentOutOfRangeException(nameof(k), k, $"bone '{bone}' has {pts.Length} controls");
        return pts[k];
    }

    /// <summary>The number of control points of a bone.</summary>
    public int CtrlCount(string bone) => Controls(bone).Length;

    /// <summary>Where control point k sits along the bone, as an arc-length fraction (fact 96: a joint's s).</summary>
    public double CtrlS(string bone, int k) => Spline(bone).CtrlS(k);

    /// <summary>The bone's point at arc-length fraction s (clamped to [0, 1], as the body system clamps).</summary>
    public KitVec BonePoint(string bone, double s) => Spline(bone).PointAt(s);

    /// <summary>The bone's arc length, plan units.</summary>
    public double BoneLength(string bone) => Spline(bone).Length;

    /// <summary>A blob's (or slab's) centre: its absolute "center", or a "{bone, s, off}" point (the bone's point at
    /// s plus off, in body space, as BodyRecipe resolves it).</summary>
    public KitVec Center(string partId)
    {
        var part = Part(partId) ?? throw new ArgumentException($"the row has no part '{partId}'", nameof(partId));
        switch (part["center"])
        {
            case JsonArray a:
                return RaceTree.Vec(a);
            case JsonObject o when RaceTree.Str(o["bone"]) is { } bone:
                var s = RaceTree.Num(o["s"], $"{partId}.center.s");
                var off = o["off"] is JsonArray oa ? RaceTree.Vec(oa) : KitVec.Zero;
                return BonePoint(bone, s) + off;
            default:
                throw new ArgumentException($"part '{partId}' has no centre this view can read", nameof(partId));
        }
    }

    /// <summary>A blob's radii, as written.</summary>
    public KitVec Radii(string partId)
    {
        var part = Part(partId) ?? throw new ArgumentException($"the row has no part '{partId}'", nameof(partId));
        return part["radii"] is JsonArray r ? RaceTree.Vec(r) : throw new ArgumentException($"part '{partId}' has no radii", nameof(partId));
    }

    /// <summary>A loft's half-depth a (x) and half-width b (z) at its own s (spec 3.1.1's profile axes), by the
    /// body system's monotone cubic through the keys.</summary>
    public (double A, double B) Profile(string partId, double s)
    {
        var part = Part(partId) ?? throw new ArgumentException($"the row has no part '{partId}'", nameof(partId));
        if (part["prof"] is not JsonArray prof) throw new ArgumentException($"part '{partId}' has no profile", nameof(partId));
        var keys = prof.OfType<JsonArray>().Select(k => (S: RaceTree.Num(k[0], partId), A: RaceTree.Num(k[1], partId), B: RaceTree.Num(k[2], partId)))
                       .OrderBy(k => k.S).ToArray();
        var xs = keys.Select(k => k.S).ToArray();
        return (CoreCurves.Monotone(xs, keys.Select(k => k.A).ToArray(), s), CoreCurves.Monotone(xs, keys.Select(k => k.B).ToArray(), s));
    }

    private KitVec[] Controls(string bone)
        => _ctrl.TryGetValue(bone, out var pts) ? pts : throw new ArgumentException($"the row has no bone '{bone}'", nameof(bone));

    private CoreSpline Spline(string bone)
        => _splines.TryGetValue(bone, out var sp) ? sp : throw new ArgumentException($"the row has no bone '{bone}' with two or more controls", nameof(bone));
}

/// <summary>
/// Where an absolute, authored point lands on a race's composed body (spec 3.1.5's hanging and posture frames,
/// D78, D106), so the piece builder, the placer and Compose itself move a form exactly as the body's own controls
/// move. An arm-chain form whose coordinates are absolute (a trailer's root, a talon) is written in the race's
/// unpostured hanging frame, relative to its arms.hangCtrl[0]: <see cref="ArmPoint"/> turns it into the bind about
/// that shoulder, carries it by the posture's displacement of the shoulder, and shifts it by the build's armZ, in
/// that order (steps 3, 5 and 6 of the composition). A form riding spine.2, neck.0, head.0 or jaw.0 is authored
/// upright: <see cref="PosturePoint"/> turns it with the posture's rotations. Points are the authored RIGHT side;
/// a ".L" piece is mirrored after the frame, as every piece is.
/// </summary>
public sealed class RaceFrame
{
    private readonly BindTurn _bind;
    private readonly PostureTurns? _posture;
    private readonly Dictionary<string, RaceTree.Carry> _boneCarry;

    private RaceFrame(BindTurn bind, PostureTurns? posture, Dictionary<string, RaceTree.Carry> boneCarry, double armShift, double legShift)
    {
        _bind = bind;
        _posture = posture;
        _boneCarry = boneCarry;
        ArmShift = armShift;
        LegShift = legShift;
    }

    /// <summary>The build's armZ shift of the shoulder (shoulder z x (armZ - 1)), plan units.</summary>
    public double ArmShift { get; }

    /// <summary>The build's legZ shift of the hip (hip z x (legZ - 1)), plan units.</summary>
    public double LegShift { get; }

    /// <summary>The posture's displacement of the shoulder (zero without a posture).</summary>
    public KitVec ShoulderShift => _posture?.ShoulderShift ?? KitVec.Zero;

    /// <summary>The frame of one race at one build. Read from the race's delta and hang applied to G (the posture's
    /// pivots and the shoulder do not depend on the head, and the build only shifts the limbs afterwards).</summary>
    public static RaceFrame For(KitCatalog kit, string race, string build)
    {
        var r = RaceTree.RaceOf(kit, race);
        var b = RaceTree.BuildOf(kit, race, build);
        var row = kit.BaseCopy();
        RaceTree.ApplyDelta(row, kit, race);
        RaceTree.ApplyHang(row, kit, race);
        var hang = r?.HangCtrl ?? kit.HangCtrl;
        var bind = new BindTurn(hang.Count > 0 ? hang[0] : KitVec.Zero, kit.BindSplayDeg);
        var posture = PostureTurns.From(row, r?.Posture);
        var body = new RaceBody(row);
        var armShift = body.HasBone("arm.R") ? body.Ctrl("arm.R", 0).Z * (b.ArmZ - 1.0) : 0.0;
        var legShift = body.HasBone("leg.R") ? body.Ctrl("leg.R", 0).Z * (b.LegZ - 1.0) : 0.0;
        return new RaceFrame(bind, posture, RaceTree.BoneCarries(row["bones"] as JsonArray ?? new JsonArray()), armShift, legShift);
    }

    /// <summary>An absolute arm-chain point written in the race's hanging frame, on the composed body: the bind turn
    /// about hangCtrl[0], then the posture's shoulder displacement, then the armZ shift (spec 3.1.5, RV3R-13).</summary>
    public KitVec ArmPoint(KitVec hangPoint)
    {
        var p = _bind.Point(hangPoint);
        if (_posture is not null) p += _posture.ShoulderShift;
        return new KitVec(p.X, p.Y, p.Z + ArmShift);
    }

    /// <summary>An upright point riding <paramref name="joint"/>, turned with the posture as Compose turns that
    /// joint's riders (spine.2: the upper body; neck.0: and the neck; head.0 and jaw.0: and the head; an arm joint:
    /// carried by the shoulder's displacement; anything else unmoved). The identity without a posture.</summary>
    public KitVec PosturePoint(string joint, KitVec p)
        => _posture is null ? p : _posture.Point(RaceTree.CarryOfJoint(joint, _boneCarry), p);

    /// <summary>The posture's total forward turn of a joint's riders, degrees (0 for a joint the posture only
    /// translates or leaves).</summary>
    public double PostureTurnDeg(string joint)
        => _posture is null ? 0.0 : _posture.TurnDeg(RaceTree.CarryOfJoint(joint, _boneCarry));

    /// <summary>An authored Euler rotation (degrees, X then Y then Z, the body system's convention) of a form riding
    /// <paramref name="joint"/>, turned with the posture.</summary>
    public KitVec PostureRot(string joint, KitVec rotDeg)
    {
        if (_posture is null) return rotDeg;
        var m = _posture.Rotation(RaceTree.CarryOfJoint(joint, _boneCarry));
        return m.IsIdentity ? rotDeg : Mat3.Mul(m, Mat3.Euler(rotDeg)).ToEuler();
    }

    /// <summary>An authored Euler rotation of an arm-chain form written in the hanging frame, turned into the bind.</summary>
    public KitVec BindRot(KitVec rotDeg) => Mat3.Mul(_bind.Rotation, Mat3.Euler(rotDeg)).ToEuler();
}

/// <summary>
/// People spec 4.7: the race tree in Core. See the file's header for why it composes at the JSON level and why
/// Planoman's composition is inert.
/// </summary>
public static class RaceTree
{
    // ---- the tables a race reads (its own, else the root's: D90's inheritance) --------------------------------

    /// <summary>
    /// The race's block, or null for Planoman on a kit that has none (a revision-2 kit, which S1b composes as its
    /// proof). An unknown race is an ArgumentException naming the valid ones; a block the catalog refused is an
    /// InvalidOperationException naming its reason, never a body composed from half a block.
    /// </summary>
    public static KitRace? RaceOf(KitCatalog kit, string race)
    {
        ArgumentNullException.ThrowIfNull(kit);
        ArgumentNullException.ThrowIfNull(race);
        if (kit.Races.TryGetValue(race, out var r))
            return r.InvalidReason is null ? r
                : throw new InvalidOperationException($"races.{race} did not load ({r.InvalidReason}), so it cannot be composed (spec 3.1.10)");
        if (race == KitCatalog.Planoman) return null;
        throw new ArgumentException($"'{race}' is not a race of {KitCatalog.FileName} (races: {string.Join(", ", kit.Races.Keys)}; spec 3.1.10)", nameof(race));
    }

    /// <summary>The race's builds: its own (every race but Planoman restates them, each with its hit) or the root's.</summary>
    public static IReadOnlyDictionary<string, KitBuild> BuildsOf(KitCatalog kit, string race) => RaceOf(kit, race)?.Builds ?? kit.Builds;

    /// <summary>One build of the race; an ArgumentException naming the race's builds when it has no such build.</summary>
    public static KitBuild BuildOf(KitCatalog kit, string race, string build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var builds = BuildsOf(kit, race);
        return builds.TryGetValue(build, out var b) ? b
            : throw new ArgumentException($"'{build}' is not a build of race '{race}' (builds: {string.Join(", ", builds.Keys)}; spec 3.1.2, 3.1.10)", nameof(build));
    }

    /// <summary>The race's head shapes, in file order: its own, or the root's (Planoman's round, long, square).</summary>
    public static IReadOnlyList<string> HeadsOf(KitCatalog kit, string race)
        => (RaceOf(kit, race)?.Heads?.Keys ?? kit.Heads.Keys).ToArray();

    // ---- the composition (spec 3.1.10, D90) ---------------------------------------------------------------------

    /// <summary>
    /// D90, spec 3.1.10: G deep-copied, then (2) the race's set, remove, add and addBones and its palette, (3) the
    /// race's hang turned into the bind, with its arm-riding added parts, (4) the head, (5) the posture, carrying the
    /// arm and its riders with the shoulder, (6) the build. A plain species row with no set, add or remove left in it
    /// and no kit-only key (<c>shellWith</c>, which the body system's species parser would report as unknown), for
    /// cfg.ParseSpeciesRow. Planoman's equals revision 2's PeopleKit.BaseRow byte for byte on the same base.
    /// </summary>
    public static JsonObject Compose(KitCatalog kit, string race, string build, string head)
    {
        ArgumentNullException.ThrowIfNull(head);
        BuildOf(kit, race, build);
        if (!HeadsOf(kit, race).Contains(head, StringComparer.Ordinal))
            throw new ArgumentException($"'{head}' is not a head shape of race '{race}' (heads: {string.Join(", ", HeadsOf(kit, race))}; spec 3.1.2, 3.1.10)", nameof(head));
        var row = kit.BaseCopy();
        ApplyDelta(row, kit, race);
        ApplyHang(row, kit, race);
        ApplyHead(row, kit, race, head);
        ApplyPosture(row, kit, race);
        ApplyBuild(row, kit, race, build);
        StripKitKeys(row);
        return row;
    }

    /// <summary>
    /// Step 2: the race's <c>set</c> (a field replaces the field, bones and parts by id), then <c>remove</c>, then
    /// <c>add</c> and <c>addBones</c> appended after G's in their order, then the race palette merged over the
    /// row's (a swatch replaces the swatch of that name). Keys starting with '_' are prose and skipped (spec 3.0).
    /// A set or remove naming nothing is an InvalidOperationException (the catalog's lints refuse such a kit).
    /// Planoman: nothing.
    /// </summary>
    public static void ApplyDelta(JsonObject row, KitCatalog kit, string race)
    {
        var r = RaceOf(kit, race);
        if (r is null) return;
        var bones = ArrayOf(row, "bones");
        var parts = ArrayOf(row, "parts");
        if (r.Set is { } set)
        {
            if (set["bones"] is JsonObject sb)
                foreach (var (id, fields) in sb)
                    if (!id.StartsWith('_')) Merge(Find(bones, id, $"races.{race}.set.bones"), fields, $"races.{race}.set.bones.{id}");
            if (set["parts"] is JsonObject sp)
                foreach (var (id, fields) in sp)
                    if (!id.StartsWith('_')) Merge(Find(parts, id, $"races.{race}.set.parts"), fields, $"races.{race}.set.parts.{id}");
        }
        foreach (var id in r.Remove) parts.Remove(Find(parts, id, $"races.{race}.remove"));
        foreach (var part in r.Add.OfType<JsonObject>()) parts.Add(part.DeepClone());
        foreach (var bone in r.AddBones.OfType<JsonObject>()) bones.Add(bone.DeepClone());
        if (r.Json["palette"] is JsonObject palette && palette.Count > 0)
        {
            if (row["palette"] is not JsonObject target)
            {
                target = new JsonObject();
                row["palette"] = target;
            }
            foreach (var (name, swatch) in palette)
                if (!name.StartsWith('_')) target[name] = swatch?.DeepClone();
        }
    }

    /// <summary>
    /// Step 3: when the race restates <c>arms.hangCtrl</c>, its arm.R controls become that hang turned
    /// bindSplayDeg outward about its first point (the root's bind, D101: one bind for every race); otherwise G's
    /// stored controls stay, so no rounding moves Planoman's arm. Every ADDED part riding an arm joint is written in
    /// the race's hanging frame (relative to its hangCtrl[0], spec 3.1.5) and is turned by the same rotation about
    /// the same shoulder, its absolute points, its offset and its rotation alike.
    /// </summary>
    public static void ApplyHang(JsonObject row, KitCatalog kit, string race)
    {
        var r = RaceOf(kit, race);
        if (r is null) return;
        var hang = r.HangCtrl ?? kit.HangCtrl;
        if (hang.Count == 0) return;
        var bind = new BindTurn(hang[0], kit.BindSplayDeg);
        if (r.HangCtrl is { } own)
        {
            var arm = Find(ArrayOf(row, "bones"), "arm.R", $"races.{race}.arms.hangCtrl");
            arm["ctrl"] = new JsonArray(own.Select(p => (JsonNode?)Json(bind.Point(p))).ToArray());
        }
        var added = r.Add.OfType<JsonObject>().Select(IdOf).Where(id => id is not null).ToHashSet(StringComparer.Ordinal);
        foreach (var part in ArrayOf(row, "parts").OfType<JsonObject>())
            if (IdOf(part) is { } id && added.Contains(id) && LimbOf(Str(part["rides"])) == "arm.R")
                MovePart(part, bind.Point, bind.Rotation);
    }

    /// <summary>
    /// Step 4: the head shape. A race with its own <c>heads</c> sets the head blob's radii and e where the shape
    /// writes them and merges its head-part overrides (the Versyn muzzle), all written upright (the posture turns
    /// them next); a race without them takes the root's shape, whose radii and e replace the head blob's exactly as
    /// PeopleKit.BaseRow did.
    /// </summary>
    public static void ApplyHead(JsonObject row, KitCatalog kit, string race, string head)
    {
        var r = RaceOf(kit, race);
        var parts = ArrayOf(row, "parts");
        var headPart = parts.OfType<JsonObject>().FirstOrDefault(p => IdOf(p) == "head");
        if (r?.Heads is { } heads)
        {
            if (!heads.TryGetValue(head, out var rh))
                throw new ArgumentException($"'{head}' is not a head shape of race '{race}' (spec 3.1.10)", nameof(head));
            if (headPart is not null)
            {
                if (rh.Radii is { } radii) headPart["radii"] = new JsonArray(radii.X, radii.Y, radii.Z);
                if (rh.E is { } e) headPart["e"] = e;
            }
            if (rh.Parts is { } over)
                foreach (var (id, fields) in over)
                    if (!id.StartsWith('_')) Merge(Find(parts, id, $"races.{race}.heads.{head}.parts"), fields, $"races.{race}.heads.{head}.parts.{id}");
            return;
        }
        if (!kit.Heads.TryGetValue(head, out var h))
            throw new ArgumentException($"'{head}' is not a head shape of {KitCatalog.FileName} (spec 3.1.2)", nameof(head));
        if (headPart is null) return;
        headPart["radii"] = new JsonArray(h.Radii.X, h.Radii.Y, h.Radii.Z);
        headPart["e"] = h.E;
    }

    /// <summary>
    /// Step 5 (D106): the posture. The upper body turns upperDeg forward ("forward" tips +y toward +x) about the
    /// horizontal axis through (0, pivotY, 0): every spine control above the pivot, and every bone and part riding
    /// the upper body; the neck turns neckDeg further about its (turned) first control point; the head and jaw
    /// headDeg further about the head bone's (turned) first control point, the head-part overrides with them (so the
    /// Versyn muzzle turns with its head, RV3R-13). The arm and every part riding an arm joint are TRANSLATED by the
    /// shoulder's displacement (the arms still hang). A turned part's absolute points, its "{bone, s, off}" offset,
    /// its rmf reference and its Euler rotation turn together, so it stays rigid with what it rides. Legs, and the
    /// spine below the pivot, are not moved: the solver's rest crouch bends every knee alike (fact 109).
    /// </summary>
    public static void ApplyPosture(JsonObject row, KitCatalog kit, string race)
    {
        var r = RaceOf(kit, race);
        if (PostureTurns.From(row, r?.Posture) is not { } turns) return;
        var bones = ArrayOf(row, "bones");
        var carries = BoneCarries(bones);
        foreach (var bone in bones.OfType<JsonObject>())
        {
            if (IdOf(bone) is not { } id || bone["ctrl"] is not JsonArray ctrl) continue;
            for (var i = 0; i < ctrl.Count; i++)
            {
                if (ctrl[i] is not JsonArray pa) continue;
                var p = Vec(pa);
                if (id == "spine")
                {
                    // Only the upper body turns: the spine below the pivot carries the hips and the legs.
                    if (p.Y > turns.PivotY) ctrl[i] = Json(turns.Point(Carry.Upper, p));
                }
                else if (carries.TryGetValue(id, out var c) && c != Carry.None)
                    ctrl[i] = Json(turns.Point(c, p));
            }
        }
        foreach (var part in ArrayOf(row, "parts").OfType<JsonObject>())
        {
            var c = CarryOfJoint(Str(part["rides"]), carries);
            if (c != Carry.None) MovePart(part, p => turns.Point(c, p), turns.Rotation(c));
        }
    }

    /// <summary>
    /// Step 6: the build, by spec 3.1.2's rules with the row's own shoulder and hip: fit replaced; every arm control
    /// z shifted by shoulderZ x (armZ - 1) and every leg control and the foot by hipZ x (legZ - 1) (the whole limb
    /// moves with its root); a and b of the arm and leg loft keys and the radii of the hand, the foot and every other
    /// blob riding an arm or leg joint multiplied by limb (facets and lofts riding a limb keep their size); a part
    /// riding a limb with absolute coordinates (a talon, a toe block) shifted with its limb; the outer control of a
    /// trapezius shifted with the shoulder. The first four writes are PeopleKit.BaseRow's own, node for node and in
    /// the same expressions, which is what keeps Planoman's row byte-identical; the revision-3 shifts are skipped at
    /// a zero shift, so they never rewrite a number they do not move.
    /// </summary>
    public static void ApplyBuild(JsonObject row, KitCatalog kit, string race, string build)
    {
        var b = BuildOf(kit, race, build);
        row["fit"] = b.Fit;
        double armShift = 0, legShift = 0;
        foreach (var bone in ArrayOf(row, "bones").OfType<JsonObject>())
        {
            var id = IdOf(bone);
            if (id is not ("arm.R" or "leg.R") || bone["ctrl"] is not JsonArray ctrl || ctrl.Count == 0) continue;
            var rootZ = Num(ctrl[0]![2], $"{id}.ctrl[0]");
            var shift = rootZ * ((id == "arm.R" ? b.ArmZ : b.LegZ) - 1.0);
            foreach (var c in ctrl.OfType<JsonArray>()) c[2] = Num(c[2], id) + shift;
            if (bone["foot"] is JsonArray foot) foot[2] = Num(foot[2], id) + shift;
            if (id == "arm.R") armShift = shift; else legShift = shift;
        }
        foreach (var part in ArrayOf(row, "parts").OfType<JsonObject>())
        {
            var id = IdOf(part) ?? "";
            var limb = LimbOf(Str(part["rides"]));
            if (id is "arm.R" or "leg.R" && part["prof"] is JsonArray prof)
            {
                foreach (var k in prof.OfType<JsonArray>())
                {
                    k[1] = Num(k[1], id) * b.Limb;
                    k[2] = Num(k[2], id) * b.Limb;
                }
            }
            else if (part["radii"] is JsonArray radii && (id is "hand.R" or "foot.R" || Str(part["kind"]) == "blob" && limb is not null))
            {
                for (var i = 0; i < 3; i++) radii[i] = Num(radii[i], id) * b.Limb;
            }
            var limbShift = limb == "arm.R" ? armShift : limb == "leg.R" ? legShift : 0.0;
            if (limbShift != 0.0) MovePart(part, p => new KitVec(p.X, p.Y, p.Z + limbShift), Mat3.Identity);
            if (armShift != 0.0 && id.StartsWith("traps.", StringComparison.Ordinal) && part["ctrl"] is JsonArray tc && tc.Count > 0 && tc[^1] is JsonArray outer)
                outer[2] = Num(outer[2], id) + armShift;
        }
    }

    /// <summary>The kit-only part keys a species row must not carry: <c>shellWith</c> (D110) is the piece builder's,
    /// read from the catalog, and the body system's species parser would report it as an unknown key.</summary>
    public static void StripKitKeys(JsonObject row)
    {
        foreach (var part in ArrayOf(row, "parts").OfType<JsonObject>()) part.Remove("shellWith");
    }

    // ---- the readings -------------------------------------------------------------------------------------------

    /// <summary>
    /// The composed row's landmarks (spec 3.1.5): CtrlS(1), CtrlS(2) of spine, arm.R and leg.R by the body system's
    /// spline (fact 96, written once more in Core beside LegGeometry), the heights of rule 2 (ankle = leg control 2,
    /// knee = control 1, hip = control 0, waist, chest and neck base = spine controls 1, 2 and 3, crown = the head
    /// blob's centre plus its y radius), and the head, hand and foot radii.
    /// </summary>
    public static RaceLandmarks Landmarks(JsonObject composedRow)
    {
        var body = new RaceBody(composedRow);
        var boneS = new Dictionary<string, (double, double)>(StringComparer.Ordinal)
        {
            ["spine"] = (body.CtrlS("spine", 1), body.CtrlS("spine", 2)),
            ["arm"] = (body.CtrlS("arm.R", 1), body.CtrlS("arm.R", 2)),
            ["leg"] = (body.CtrlS("leg.R", 1), body.CtrlS("leg.R", 2)),
        };
        var heights = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["ankle"] = body.Ctrl("leg.R", 2).Y,
            ["knee"] = body.Ctrl("leg.R", 1).Y,
            ["hip"] = body.Ctrl("leg.R", 0).Y,
            ["waist"] = body.Ctrl("spine", 1).Y,
            ["chest"] = body.Ctrl("spine", 2).Y,
            ["neckBase"] = body.Ctrl("spine", 3).Y,
            ["crown"] = body.Center("head").Y + body.Radii("head").Y,
        };
        var radii = new Dictionary<string, KitVec>(StringComparer.Ordinal)
        {
            ["head"] = body.Radii("head"),
            ["hand"] = body.Radii("hand.R"),
            ["foot"] = body.Radii("foot.R"),
        };
        return new RaceLandmarks(boneS, heights, radii);
    }

    /// <summary>
    /// D100: the four maps from kit.Canon to this body. The identity when kit.Canon is null (the frame is inert
    /// until S7a writes its data) or when the body's landmarks match the canonical ones within 1e-6 (revision 2's
    /// row with its round head maps to itself bit for bit); otherwise piecewise-linear bone-s and height maps and an
    /// axis-wise anchor scale, with the race's gear scale. Race-owned pieces are never mapped (the caller's rule).
    /// </summary>
    public static CanonMap Canon(KitCatalog kit, string race, string build, string head)
    {
        if (kit.Canon is not { } canon) return CanonMap.Identity;
        var gear = RaceOf(kit, race)?.GearScale ?? 1.0;
        var lm = Landmarks(Compose(kit, race, build, head));
        if (lm.Matches(canon, 1e-6))
            return gear == 1.0 ? CanonMap.Identity : CanonMap.Identity with { GearScale = gear, IsIdentity = false };

        var heightFrom = new double[KitCanon.HeightKeys.Count + 1];
        var heightTo = new double[KitCanon.HeightKeys.Count + 1];
        for (var i = 0; i < KitCanon.HeightKeys.Count; i++)
        {
            heightFrom[i + 1] = canon.Heights[KitCanon.HeightKeys[i]];
            heightTo[i + 1] = lm.Heights[KitCanon.HeightKeys[i]];
        }
        double BoneS(string bone, double s)
        {
            if (BoneKey(bone) is not { } key) return s;
            var (c1, c2) = canon.BoneS[key];
            var (a1, a2) = lm.BoneS[key];
            return CoreCurves.Piecewise(new[] { 0.0, c1, c2, 1.0 }, new[] { 0.0, a1, a2, 1.0 }, s);
        }
        double Height(double y) => CoreCurves.Piecewise(heightFrom, heightTo, y);
        KitVec Anchor(string anchor, KitVec v)
        {
            var key = AnchorKey(anchor) ?? throw new ArgumentException($"'{anchor}' is not a named anchor (head, hand.X, foot.X; spec 3.1.5)", nameof(anchor));
            var c = canon.Radii[key];
            var a = lm.Radii[key];
            return new KitVec(v.X * a.X / c.X, v.Y * a.Y / c.Y, v.Z * a.Z / c.Z);
        }
        return new CanonMap(BoneS, Height, Anchor, gear, false);
    }

    /// <summary>D108: the hip's and the knee's rest rotations of one build (restLeg), or null while the kit has
    /// none, which makes the rest frame the identity. Read by PieceBuilder and by LookOutfit's placer alike.</summary>
    public static KitRestLeg? RestLeg(KitCatalog kit, string race, string build) => BuildOf(kit, race, build).RestLeg;

    /// <summary>
    /// D108's rest frame applied to one vector of a leg panel (an offset from its joint's bind pivot, or a
    /// direction). The joint's rest rotation is R_hip = Out(hip.out) x Fwd(hip.fwd) for a panel riding leg.X.0 and
    /// R_hip x R_knee for one riding leg.X.1 (the knee's turn in body space, "restLeg.hip then restLeg.knee"), where
    /// Fwd(a) turns the hanging -y toward +x (forward) by a degrees and Out(a) turns it toward the leg's own side (+z
    /// for the right leg, -z for the left) by a degrees. <paramref name="undo"/> applies the inverse: what the piece
    /// builder does to a panel so that, posed at rest by R, it hangs at its flare from the vertical. A null restLeg
    /// is the identity (the frame is off until S7a and S7b write the data). S7a measures restLeg from the rig in
    /// exactly this convention, and T39 holds it there.
    /// </summary>
    public static KitVec RestTurn(KitRestLeg? restLeg, string joint, KitVec v, bool undo)
    {
        if (restLeg is null) return v;
        var (side, knee) = LegJoint(joint);
        var hip = Mat3.Mul(Mat3.RotX(-side * restLeg.HipOutDeg), Mat3.RotZ(restLeg.HipFwdDeg));
        var m = knee ? Mat3.Mul(hip, Mat3.Mul(Mat3.RotX(-side * restLeg.KneeOutDeg), Mat3.RotZ(restLeg.KneeFwdDeg))) : hip;
        return (undo ? m.Transposed() : m).Apply(v);
    }

    /// <summary>The root motion with the race's scales applied (stride, the walk's arm swing and the run's pump) and
    /// its run lean added (spec 3.1.10 motion). Planoman, whose scales are the identity, gets the root motion itself.
    /// The wing spread is <see cref="WingsFor"/>: KitMotion is the root's record and carries no wings.</summary>
    public static KitMotion MotionFor(KitCatalog kit, string race)
    {
        var m = RaceOf(kit, race)?.Motion ?? KitRaceMotion.Identity;
        if (m.StrideScale == 1.0 && m.ArmSwingScale == 1.0 && m.RunLeanAddDeg == 0.0) return kit.Motion;
        var root = kit.Motion;
        return root with
        {
            Walk = root.Walk with { ArmSwingDeg = root.Walk.ArmSwingDeg * m.ArmSwingScale },
            Run = root.Run with
            {
                Stride = root.Run.Stride * m.StrideScale,
                ArmPumpDeg = root.Run.ArmPumpDeg * m.ArmSwingScale,
                LeanDeg = root.Run.LeanDeg + m.RunLeanAddDeg,
                LeanSprintDeg = root.Run.LeanSprintDeg + m.RunLeanAddDeg,
            },
        };
    }

    /// <summary>The race's unfurled wing pose per wing joint (D94; "wing.X.0" names both sides), empty for a race
    /// without wings. Read with <see cref="MotionFor"/>.</summary>
    public static IReadOnlyDictionary<string, KitWingSpread> WingsFor(KitCatalog kit, string race)
        => (RaceOf(kit, race)?.Motion ?? KitRaceMotion.Identity).Wings;

    /// <summary>
    /// D93: the engine's preview. <paramref name="mode"/> is a race id (that race) or "mix": the race whose
    /// cumulative weight, in races key order, first exceeds Hash01(lookSeed + ":race"), so the living world's shares
    /// (world:116) come out per look seed, the same on every machine. Pure; never called with mode null. A kit with
    /// no races (revision 2) mixes to Planoman. An unknown race id is an ArgumentException: the one parser of the
    /// override (PeopleRace, S5) validates against the kit, so reaching here with a stray word is a bug to surface.
    /// </summary>
    public static string ForPreview(string lookSeed, string mode, KitCatalog kit)
    {
        ArgumentNullException.ThrowIfNull(lookSeed);
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(kit);
        if (mode != "mix")
            return kit.Races.ContainsKey(mode) || mode == KitCatalog.Planoman ? mode
                : throw new ArgumentException($"'{mode}' is neither a race of {KitCatalog.FileName} nor \"mix\" (D93)", nameof(mode));
        if (kit.Races.Count == 0) return KitCatalog.Planoman;
        var u = LookHash.Hash01(lookSeed + ":race");
        var cumulative = 0.0;
        foreach (var (id, r) in kit.Races)
        {
            cumulative += r.Weight;
            if (cumulative > u) return id;
        }
        // The weights sum to 1 (a lint), so only a last-ulp shortfall of the running sum reaches here.
        return kit.Races.Keys.Last();
    }

    /// <summary>
    /// Spec 9.1, 9.4: the arm lever and body numbers EnvelopeEstimate reads, from the race's row composed at this
    /// build (its first head; the arm and legs do not depend on it), returned in the estimate's convention, UNBUILT:
    /// the estimate multiplies by armZ and limb itself, so the built row's shoulder z is divided by armZ and its radii
    /// by limb. The shoulder is the composed arm's root (bound, postured, shifted); the drop and the fist's forward
    /// offset come from the race's hang (rigid under the bind and the posture), the forward offset measured from the
    /// body axis, so a postured shoulder that sits forward lengthens it. Revision 2's kit at the standard build gives
    /// <see cref="EnvelopeBody.Revision2"/> exactly.
    /// </summary>
    public static EnvelopeBody EnvelopeBodyOf(KitCatalog kit, string race, string build)
    {
        var b = BuildOf(kit, race, build);
        var hang = RaceOf(kit, race)?.HangCtrl ?? kit.HangCtrl;
        if (hang.Count < 4) throw new InvalidOperationException($"race '{race}': arms.hangCtrl has {hang.Count} points, not 4 (spec 3.1.2)");
        var body = new RaceBody(Compose(kit, race, build, HeadsOf(kit, race)[0]));
        var shoulder = body.Ctrl("arm.R", 0);
        var arm = ProfileKeys(body, "arm.R");
        var leg = ProfileKeys(body, "leg.R");
        return new EnvelopeBody(
            shoulder.Z / b.ArmZ,
            hang[0].Y - hang[3].Y,
            shoulder.X + (hang[3].X - hang[0].X),
            body.Radii("hand.R").Z / b.Limb,
            arm.Select(k => k.S).ToArray(), arm.Select(k => k.B / b.Limb).ToArray(),
            leg.Select(k => k.S).ToArray(), leg.Select(k => k.B / b.Limb).ToArray());
    }

    /// <summary>
    /// D95: 0.40 x rRef / rRefPlanomanStandard, rounded UP to 0.02 (spec 9.2's growth rule). The Planoman player's
    /// build (rRef equal to the reference) returns exactly 0.40, the sim's PlayerHurtboxRadius. A ratio that lands on
    /// a step within 1e-9 is that step (0.40 x 1.05 is 0.42, not 0.44 by a last-bit ceiling).
    /// </summary>
    public static double HitRadius(double rRef, double rRefPlanomanStandard)
    {
        if (!(rRefPlanomanStandard > 0) || !double.IsFinite(rRefPlanomanStandard))
            throw new ArgumentOutOfRangeException(nameof(rRefPlanomanStandard), rRefPlanomanStandard, "the reference reach must be positive and finite");
        if (!(rRef >= 0) || !double.IsFinite(rRef))
            throw new ArgumentOutOfRangeException(nameof(rRef), rRef, "a reach must be non-negative and finite");
        if (rRef == rRefPlanomanStandard) return 0.40;
        var steps = 0.40 * rRef / rRefPlanomanStandard / 0.02;
        var nearest = Math.Round(steps);
        var n = Math.Abs(steps - nearest) < 1e-9 ? nearest : Math.Ceiling(steps);
        return Math.Round(n * 0.02, 2);
    }

    /// <summary>D95: the stored hit of one build (the root builds' for Planoman, races.&lt;id&gt;.builds.&lt;b&gt;.hit
    /// otherwise). A build with none is an InvalidOperationException; the race lints refuse such a kit.</summary>
    public static KitHit HitOf(KitCatalog kit, string race, string build)
        => BuildOf(kit, race, build).Hit
           ?? throw new InvalidOperationException($"race '{race}' build '{build}' stores no hit (D95; the race lints refuse that kit)");

    // ---- shared pieces of the composition (internal: RaceFrame reads them) --------------------------------------

    /// <summary>How the posture carries a bone or a part: not at all, with the upper body, with the neck, with the
    /// head, or translated with the shoulder (the arm).</summary>
    internal enum Carry { None, Upper, Neck, Head, Arm }

    /// <summary>
    /// Each bone's carry under a posture, in bone order: the neck, the head and the jaw by name, the arm translated,
    /// the leg left; any other bone (an added wing) by its parent: a child of spine.2 or above rides the upper body,
    /// of a lower spine joint nothing, of another bone that bone's carry. The spine itself is special (only its
    /// controls above the pivot turn) and is reported as None here.
    /// </summary>
    internal static Dictionary<string, Carry> BoneCarries(JsonArray bones)
    {
        var map = new Dictionary<string, Carry>(StringComparer.Ordinal);
        foreach (var bone in bones.OfType<JsonObject>())
        {
            if (IdOf(bone) is not { } id) continue;
            map[id] = id switch
            {
                "spine" or "leg.R" => Carry.None,
                "neck" => Carry.Neck,
                "head" or "jaw" => Carry.Head,
                "arm.R" => Carry.Arm,
                _ => Str(bone["parent"]) is { } parent
                    ? parent == "spine"
                        ? bone["parentJoint"] is JsonValue pj && pj.TryGetValue<int>(out var j) && j >= 2 ? Carry.Upper : Carry.None
                        : map.TryGetValue(parent, out var pc) ? pc : Carry.None
                    : Carry.None,
            };
        }
        return map;
    }

    /// <summary>The carry of a part riding <paramref name="joint"/> ("spine.2", "head.0", "wing.R.1", "arm.L.2"): the
    /// upper body from spine.2 up, else its bone's carry (a ".L" bone reads as its ".R" mirror); root and unknown
    /// joints are not carried.</summary>
    internal static Carry CarryOfJoint(string? joint, IReadOnlyDictionary<string, Carry> carries)
    {
        if (joint is null || joint == "root") return Carry.None;
        var dot = joint.LastIndexOf('.');
        if (dot <= 0 || !int.TryParse(joint[(dot + 1)..], out var k)) return Carry.None;
        var bone = joint[..dot];
        if (bone == "spine") return k >= 2 ? Carry.Upper : Carry.None;
        if (carries.TryGetValue(bone, out var c)) return c;
        return bone.EndsWith(".L", StringComparison.Ordinal) && carries.TryGetValue(bone[..^1] + "R", out var m) ? m : Carry.None;
    }

    /// <summary>"arm.R" or "leg.R" for a joint on either side's arm or leg chain, else null.</summary>
    internal static string? LimbOf(string? joint)
    {
        if (joint is null) return null;
        if (joint.StartsWith("arm.R.", StringComparison.Ordinal) || joint.StartsWith("arm.L.", StringComparison.Ordinal) || joint.StartsWith("arm.X.", StringComparison.Ordinal)) return "arm.R";
        if (joint.StartsWith("leg.R.", StringComparison.Ordinal) || joint.StartsWith("leg.L.", StringComparison.Ordinal) || joint.StartsWith("leg.X.", StringComparison.Ordinal)) return "leg.R";
        return null;
    }

    /// <summary>
    /// Moves one part rigidly: its absolute control points and absolute centre by <paramref name="point"/>, and,
    /// when the motion turns, its "{bone, s, off}" offset (body space, as BodyRecipe adds it), its rmf reference and
    /// its Euler rotation by <paramref name="rot"/> (a blob, slab or facet with no rotation gains one, because a
    /// turned ellipsoid is no longer axis-aligned). A centre on a bone needs no move: the bone itself moved. A seat
    /// object among a loft's controls (a piece's grammar, never a base row's) is left for the builder.
    /// </summary>
    private static void MovePart(JsonObject part, Func<KitVec, KitVec> point, Mat3 rot)
    {
        if (part["ctrl"] is JsonArray ctrl)
            for (var i = 0; i < ctrl.Count; i++)
                if (ctrl[i] is JsonArray pa && pa.Count == 3) ctrl[i] = Json(point(Vec(pa)));
        if (part["center"] is JsonArray ca) part["center"] = Json(point(Vec(ca)));
        if (rot.IsIdentity) return;
        if (part["center"] is JsonObject co && co["off"] is JsonArray off) co["off"] = Json(rot.Apply(Vec(off)));
        if (part["ref"] is JsonArray rf) part["ref"] = Json(rot.Apply(Vec(rf)));
        if (part["rot"] is JsonArray ro) part["rot"] = Json(Mat3.Mul(rot, Mat3.Euler(Vec(ro))).ToEuler());
        else if (Str(part["kind"]) is "blob" or "slab" or "facet") part["rot"] = Json(rot.ToEuler());
    }

    private static IReadOnlyList<(double S, double B)> ProfileKeys(RaceBody body, string partId)
    {
        var part = body.Part(partId) ?? throw new InvalidOperationException($"the composed row has no part '{partId}'");
        return part["prof"] is JsonArray prof
            ? prof.OfType<JsonArray>().Select(k => (Num(k[0], partId), Num(k[2], partId))).OrderBy(k => k.Item1).ToArray()
            : throw new InvalidOperationException($"part '{partId}' has no profile");
    }

    private static string? BoneKey(string bone)
        => bone == "spine" ? "spine"
         : bone == "arm" || bone.StartsWith("arm.", StringComparison.Ordinal) ? "arm"
         : bone == "leg" || bone.StartsWith("leg.", StringComparison.Ordinal) ? "leg"
         : null;

    private static string? AnchorKey(string anchor)
        => anchor == "head" ? "head"
         : anchor == "hand" || anchor.StartsWith("hand.", StringComparison.Ordinal) ? "hand"
         : anchor == "foot" || anchor.StartsWith("foot.", StringComparison.Ordinal) ? "foot"
         : null;

    private static (double Side, bool Knee) LegJoint(string joint)
    {
        var side = joint.StartsWith("leg.L.", StringComparison.Ordinal) ? -1.0
                 : joint.StartsWith("leg.R.", StringComparison.Ordinal) || joint.StartsWith("leg.X.", StringComparison.Ordinal) ? 1.0
                 : throw new ArgumentException($"'{joint}' is not a leg joint (leg.X.0 or leg.X.1; D108)", nameof(joint));
        return joint[^1] switch
        {
            '0' => (side, false),
            '1' => (side, true),
            _ => throw new ArgumentException($"'{joint}': only the hip (leg.X.0) and knee (leg.X.1) carry panels (D108)", nameof(joint)),
        };
    }

    private static void Merge(JsonObject target, JsonNode? fields, string path)
    {
        if (fields is not JsonObject o) throw new InvalidOperationException($"{path}: expected an object of fields");
        foreach (var (key, value) in o)
            if (!key.StartsWith('_')) target[key] = value?.DeepClone();
    }

    private static JsonObject Find(JsonArray list, string id, string path)
        => list.OfType<JsonObject>().FirstOrDefault(o => IdOf(o) == id)
           ?? throw new InvalidOperationException($"{path} names '{id}', which the row does not have (spec 3.1.10; the race lints refuse that kit)");

    private static JsonArray ArrayOf(JsonObject row, string key)
        => row[key] as JsonArray ?? throw new InvalidOperationException($"the base row has no '{key}' array");

    internal static string? IdOf(JsonObject o) => Str(o["id"]);

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    internal static double Num(JsonNode? n, string path)
        => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.GetValue<double>()
           : throw new FormatException($"{KitCatalog.FileName}: {path}: a number is missing");

    internal static KitVec Vec(JsonArray a) => new(Num(a[0], "point"), Num(a[1], "point"), Num(a[2], "point"));

    internal static JsonArray Json(KitVec v) => new(v.X, v.Y, v.Z);
}

/// <summary>D78's bind turn: a hanging-frame point turned bindSplayDeg outward (toward +z on the right) about the
/// body's forward axis through the shoulder, by exactly the arithmetic KitLints.BindIsTheRotatedHang checks.</summary>
internal readonly struct BindTurn
{
    private readonly KitVec _pivot;
    private readonly double _c, _s;

    public BindTurn(KitVec pivot, double bindSplayDeg)
    {
        _pivot = pivot;
        var a = bindSplayDeg * Math.PI / 180.0;
        _c = Math.Cos(a);
        _s = Math.Sin(a);
    }

    public KitVec Point(KitVec p)
    {
        var d = p - _pivot;
        return _pivot + new KitVec(d.X, d.Y * _c + d.Z * _s, -d.Y * _s + d.Z * _c);
    }

    /// <summary>The same turn as a matrix (a rotation of -bind about +x).</summary>
    public Mat3 Rotation => new(1, 0, 0, 0, _c, _s, 0, -_s, _c);
}

/// <summary>D106's posture as three rigid turns about z (forward tips +y toward +x): T1 the upper body about
/// (0, pivotY, 0), T2 the neck about its first control after T1, T3 the head about the head bone's first control
/// after T1 and T2; and the shoulder's displacement under T1, which carries the arm.</summary>
internal sealed class PostureTurns
{
    private readonly KitVec _pivot, _neckPivot, _headPivot;
    private readonly double _upper, _neck, _head;
    private readonly Mat3 _r1, _r2, _r3;

    private PostureTurns(KitPosture po, KitVec neck0, KitVec head0, KitVec shoulder)
    {
        _upper = po.UpperDeg;
        _neck = po.NeckDeg;
        _head = po.HeadDeg;
        _pivot = new KitVec(0, po.PivotY, 0);
        _r1 = Mat3.RotZ(-_upper);
        _r2 = Mat3.RotZ(-_neck);
        _r3 = Mat3.RotZ(-_head);
        _neckPivot = T1(neck0);
        _headPivot = T2(T1(head0));
        ShoulderShift = T1(shoulder) - shoulder;
    }

    public double PivotY => _pivot.Y;
    public KitVec ShoulderShift { get; }

    /// <summary>The turns of a row whose bones are set (after steps 2 and 3), or null without a posture.</summary>
    public static PostureTurns? From(JsonObject row, KitPosture? posture)
    {
        if (posture is null) return null;
        var body = new RaceBody(row);
        return new PostureTurns(posture, body.Ctrl("neck", 0), body.Ctrl("head", 0), body.Ctrl("arm.R", 0));
    }

    public KitVec Point(RaceTree.Carry c, KitVec p) => c switch
    {
        RaceTree.Carry.Upper => T1(p),
        RaceTree.Carry.Neck => T2(T1(p)),
        RaceTree.Carry.Head => T3(T2(T1(p))),
        RaceTree.Carry.Arm => p + ShoulderShift,
        _ => p,
    };

    public Mat3 Rotation(RaceTree.Carry c) => c switch
    {
        RaceTree.Carry.Upper => _r1,
        RaceTree.Carry.Neck => Mat3.Mul(_r2, _r1),
        RaceTree.Carry.Head => Mat3.Mul(_r3, Mat3.Mul(_r2, _r1)),
        _ => Mat3.Identity,
    };

    public double TurnDeg(RaceTree.Carry c) => c switch
    {
        RaceTree.Carry.Upper => _upper,
        RaceTree.Carry.Neck => _upper + _neck,
        RaceTree.Carry.Head => _upper + _neck + _head,
        _ => 0.0,
    };

    private KitVec T1(KitVec p) => _pivot + _r1.Apply(p - _pivot);
    private KitVec T2(KitVec p) => _neckPivot + _r2.Apply(p - _neckPivot);
    private KitVec T3(KitVec p) => _headPivot + _r3.Apply(p - _headPivot);
}

/// <summary>A 3x3 rotation in doubles (row-major), with the body system's Euler convention: degrees, applied X, then
/// Y, then Z (q = qZ qY qX, BodyRules.EulerDegrees; KitVec.Rotated), so Euler(r).Apply(v) == v.Rotated(r).</summary>
internal readonly record struct Mat3(double M00, double M01, double M02, double M10, double M11, double M12,
                                     double M20, double M21, double M22)
{
    public static readonly Mat3 Identity = new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    public bool IsIdentity => this == Identity;

    public static Mat3 RotX(double deg)
    {
        var a = deg * Math.PI / 180.0;
        double c = Math.Cos(a), s = Math.Sin(a);
        return new Mat3(1, 0, 0, 0, c, -s, 0, s, c);
    }

    public static Mat3 RotY(double deg)
    {
        var a = deg * Math.PI / 180.0;
        double c = Math.Cos(a), s = Math.Sin(a);
        return new Mat3(c, 0, s, 0, 1, 0, -s, 0, c);
    }

    public static Mat3 RotZ(double deg)
    {
        var a = deg * Math.PI / 180.0;
        double c = Math.Cos(a), s = Math.Sin(a);
        return new Mat3(c, -s, 0, s, c, 0, 0, 0, 1);
    }

    public static Mat3 Euler(KitVec deg) => Mul(RotZ(deg.Z), Mul(RotY(deg.Y), RotX(deg.X)));

    public static Mat3 Mul(Mat3 a, Mat3 b) => new(
        a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20, a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21, a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
        a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20, a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21, a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
        a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20, a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21, a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22);

    public Mat3 Transposed() => new(M00, M10, M20, M01, M11, M21, M02, M12, M22);

    public KitVec Apply(KitVec v) => new(M00 * v.X + M01 * v.Y + M02 * v.Z, M10 * v.X + M11 * v.Y + M12 * v.Z, M20 * v.X + M21 * v.Y + M22 * v.Z);

    /// <summary>The Euler degrees (X, Y, Z) of this rotation in the body system's convention, the inverse of
    /// <see cref="Euler"/> (Y kept in [-90, 90]; at the pole X takes the whole turn about the shared axis).</summary>
    public KitVec ToEuler()
    {
        const double deg = 180.0 / Math.PI;
        var sy = Math.Clamp(-M20, -1.0, 1.0);
        var y = Math.Asin(sy);
        double x, z;
        if (Math.Abs(sy) < 1 - 1e-12)
        {
            x = Math.Atan2(M21, M22);
            z = Math.Atan2(M10, M00);
        }
        else
        {
            x = Math.Atan2(-M12, M11);
            z = 0;
        }
        return new KitVec(x * deg, y * deg, z * deg);
    }
}

/// <summary>The body system's curve rules in Core: the monotone cubic a loft profile is drawn with (Fritsch-
/// Carlson, BodyGeometry's Profile.Monotone, as LegGeometry repeats it) and a piecewise-linear map with its end
/// segments extended (the canonical frame's maps).</summary>
internal static class CoreCurves
{
    public static double Monotone(IReadOnlyList<double> xs, IReadOnlyList<double> ys, double x)
    {
        var n = xs.Count;
        if (n == 0) return 0;
        if (n == 1 || x <= xs[0]) return ys[0];
        if (x >= xs[n - 1]) return ys[n - 1];
        var d = new double[n - 1];
        var m = new double[n];
        for (var i = 0; i < n - 1; i++)
        {
            var h = xs[i + 1] - xs[i];
            d[i] = h > 1e-12 ? (ys[i + 1] - ys[i]) / h : 0;
        }
        m[0] = d[0];
        m[n - 1] = d[n - 2];
        for (var i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) * 0.5;
        for (var i = 0; i < n - 1; i++)
        {
            if (Math.Abs(d[i]) < 1e-9) { m[i] = 0; m[i + 1] = 0; continue; }
            var a = m[i] / d[i];
            var b = m[i + 1] / d[i];
            var s = a * a + b * b;
            if (s > 9)
            {
                var t = 3 / Math.Sqrt(s);
                m[i] = t * a * d[i];
                m[i + 1] = t * b * d[i];
            }
        }
        var k = 0;
        while (k < n - 2 && x > xs[k + 1]) k++;
        var hk = xs[k + 1] - xs[k];
        if (hk <= 1e-12) return ys[k + 1];
        var u = (x - xs[k]) / hk;
        var h00 = 2 * u * u * u - 3 * u * u + 1;
        var h10 = u * u * u - 2 * u * u + u;
        var h01 = -2 * u * u * u + 3 * u * u;
        var h11 = u * u * u - u * u;
        return h00 * ys[k] + h10 * hk * m[k] + h01 * ys[k + 1] + h11 * hk * m[k + 1];
    }

    /// <summary>Piecewise-linear through (xs[i], ys[i]) with xs increasing; a knot maps to its y exactly, and a value
    /// past either end continues the end segment's slope (a band whose half-width reaches past s 0, a helmet crest
    /// above the crown).</summary>
    public static double Piecewise(IReadOnlyList<double> xs, IReadOnlyList<double> ys, double x)
    {
        var last = xs.Count - 2;
        var k = 0;
        while (k < last && x > xs[k + 1]) k++;
        var h = xs[k + 1] - xs[k];
        if (h <= 1e-12) return ys[k];
        return ys[k] + (ys[k + 1] - ys[k]) * ((x - xs[k]) / h);
    }
}

/// <summary>
/// The body system's bone spline in doubles (BodyGeometry.BoneSpline, fact 96): centripetal Catmull-Rom (alpha
/// 0.5, 32 samples per span, mirrored phantom end points; a two-point bone the straight segment at the same density),
/// arc-length parameterised, control point i at dense sample 32 i. The engine samples in floats; the landmarks this
/// feeds are compared at 1e-6, far coarser than the two copies differ.
/// </summary>
internal sealed class CoreSpline
{
    private const int SamplesPerSpan = 32;
    private readonly KitVec[] _ctrl;
    private readonly KitVec[] _pts;
    private readonly double[] _cum;

    public CoreSpline(KitVec[] ctrl)
    {
        _ctrl = ctrl;
        _pts = Dense(ctrl);
        _cum = new double[_pts.Length];
        for (var i = 1; i < _pts.Length; i++) _cum[i] = _cum[i - 1] + (_pts[i] - _pts[i - 1]).Length;
        Length = _cum[^1];
    }

    public double Length { get; }

    public double CtrlS(int index)
    {
        if ((uint)index >= (uint)_ctrl.Length) throw new ArgumentOutOfRangeException(nameof(index), index, $"the spline has {_ctrl.Length} control points");
        if (Length <= 0) return _ctrl.Length == 1 ? 0 : index / (double)(_ctrl.Length - 1);
        return Math.Clamp(_cum[index * SamplesPerSpan] / Length, 0, 1);
    }

    public KitVec PointAt(double s)
    {
        if (!double.IsFinite(s) || Length <= 0) return _pts[0];
        var target = Math.Clamp(s, 0, 1) * Length;
        int lo = 0, hi = _pts.Length - 2;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) >> 1;
            if (_cum[mid] <= target) lo = mid; else hi = mid - 1;
        }
        var seg = _cum[lo + 1] - _cum[lo];
        var f = seg > 1e-12 ? Math.Clamp((target - _cum[lo]) / seg, 0, 1) : 0;
        return _pts[lo] + (_pts[lo + 1] - _pts[lo]) * f;
    }

    private static KitVec[] Dense(KitVec[] c)
    {
        var dense = new List<KitVec>();
        if (c.Length == 2)
        {
            for (var j = 0; j <= SamplesPerSpan; j++) dense.Add(c[0] + (c[1] - c[0]) * (j / (double)SamplesPerSpan));
            return dense.ToArray();
        }
        var n = c.Length;
        for (var i = 0; i < n - 1; i++)
        {
            var p0 = i == 0 ? c[0] * 2 - c[1] : c[i - 1];
            var p3 = i == n - 2 ? c[n - 1] * 2 - c[n - 2] : c[i + 2];
            for (var j = 0; j < SamplesPerSpan; j++) dense.Add(CatmullRom(p0, c[i], c[i + 1], p3, j / (double)SamplesPerSpan));
        }
        dense.Add(c[^1]);
        return dense.ToArray();
    }

    private static KitVec CatmullRom(KitVec p0, KitVec p1, KitVec p2, KitVec p3, double t)
    {
        const double t0 = 0;
        var t1 = t0 + Math.Sqrt((p1 - p0).Length) + 1e-5;
        var t2 = t1 + Math.Sqrt((p2 - p1).Length) + 1e-5;
        var t3 = t2 + Math.Sqrt((p3 - p2).Length) + 1e-5;
        var u = t1 + (t2 - t1) * t;
        var a1 = p0 * ((t1 - u) / (t1 - t0)) + p1 * ((u - t0) / (t1 - t0));
        var a2 = p1 * ((t2 - u) / (t2 - t1)) + p2 * ((u - t1) / (t2 - t1));
        var a3 = p2 * ((t3 - u) / (t3 - t2)) + p3 * ((u - t2) / (t3 - t2));
        var b1 = a1 * ((t2 - u) / (t2 - t0)) + a2 * ((u - t0) / (t2 - t0));
        var b2 = a2 * ((t3 - u) / (t3 - t1)) + a3 * ((u - t1) / (t3 - t1));
        return b1 * ((t2 - u) / (t2 - t1)) + b2 * ((u - t1) / (t2 - t1));
    }
}
