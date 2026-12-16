using System.Globalization;
using System.Text;
using Godot;

namespace Game1.Godot;

// Engine-free (spec 2.2): Godot math types only - no GD.* call, no Node, no SurfaceTool / ArrayMesh /
// Skeleton3D / Skin, no RNG, no clock, never string.GetHashCode. Linked into both visual test projects,
// where a single GD call would take the whole test host down with an uncatchable access violation.
//
// This file is the VOCABULARY every wave-1 task compiles against: the resolver writes these records,
// the mesher, the rig and the pose solver read them, and nothing else carries a body between them. The
// positional parameter order of every record is the spec's own (2.2) and is frozen for the wave.

public enum PartKind { Loft, Blob, Slab, Facet, Membrane }        // pinned: 5 (test)

/// <summary>
/// Spec 2.2's <c>GenKind</c>, renamed: scripts/tools/VisualSpec.cs already declares
/// <c>public enum GenKind { Circle, Beam, Arc, Point }</c> in this namespace for the skill grammar, so the
/// spec's name cannot compile here, and renaming a shipped skill type is out of this work's scope.
/// </summary>
public enum BodyGenKind { Clump, Radial, Scatter, Tines }         // pinned: 4 (test)
public enum FrameMode { Sagittal, Rmf }
public enum CapKind { Round, Point, Flat }
public enum Fuse { Auto, Mass, Detail }
public enum PartOp { Union, Subtract }                            // Subtract: MASS only (spec 3.3)

/// <summary>Leg roles are LegFore / LegMid / LegHind and Leg (<see cref="BodyRules.IsLegRole"/>): a
/// leg-role bone has exactly 3 joints, because its IK is two-bone (spec 2.4, 5.6).</summary>
public enum BoneRole
{
    Spine, Neck, Head, Jaw, Tail, LegFore, LegMid, LegHind, Leg, Arm,
    Wing, Antenna, Mandible, Tendril, Tentacle, Stinger, Core,
}

public enum GaitKind { None, Quad, Multipod6, Multipod8, Biped, Hop, Slither, Hover }
public enum IdleVerb { Breathe, Pulse, Twitch, CorePulse, Sway, HoverBob, Writhe, WeightShift, Wobble }
public enum DeathVerb { ToppleSide, ToppleBack, Melt, Curl, Crumble, Collapse, Disperse, Unravel, Shrink }

/// <summary>Flame is additive light (D37): only a Flame swatch routes a part to surface 1. Every other
/// class, emissive or not, is an opaque lit solid on surface 0.</summary>
public enum MatClass { Matte, Vinyl, Gloss, Gel, Metal, Membrane, Crystal, Flame }

public enum RegionKind { Set, Gradient, Band, Crack }

/// <summary>A resolved palette entry. <paramref name="Srgb"/> is the authored display colour (D17: the
/// shader converts to linear exactly once, never the CPU). <paramref name="Emit"/> is 0..1 of
/// shading.emitMax.</summary>
public sealed record SwatchDef(string Key, Color Srgb, MatClass Mat, float Rough, float Spec,
                               float Metal, float Back, float Emit /*0..1 of emitMax*/);

/// <summary>
/// A data bone: a spline through <paramref name="Ctrl"/> (plan units) whose skinning joints sit at the
/// control indices in <paramref name="Joints"/> (D4). Joint ids are "&lt;Id&gt;.&lt;ctrlIndex&gt;"
/// (<see cref="BodyRules.JointId"/>).
///
/// <paramref name="ScaleLen"/> contract (spec 2.2 declares the field, no section says who applies it): the
/// RESOLVER bakes every scaleBones / scaleLen factor into Ctrl and leaves ScaleLen as provenance. BoneSpline,
/// the rig and the mesher treat Ctrl as final and never apply ScaleLen, so a length is scaled exactly once.
/// </summary>
public sealed record BoneDef(string Id, BoneRole Role, string? Parent, int ParentJoint /*ctrl index on parent*/,
                             Vector3[] Ctrl, int[] Joints /*ctrl indices*/, FrameMode Frame, Vector3 RmfRef,
                             Vector3? Foot /*ground contact, rides the last joint; REQUIRED on leg roles unless the gait is Hover*/,
                             string? Module /*provenance tag, §2.10*/, JointLimit[]? Limits /*per-joint overrides, §2.4*/,
                             float ScaleLen = 1f);

/// <summary>A joint limit in degrees (spec 2.4 animation.limits). HingeAxis null means a swing cone plus a
/// twist range; non-null means rotation about that axis only, in [HingeLo, HingeHi] by the right-hand rule,
/// with Cone and Twist unused.</summary>
public sealed record JointLimit(float Cone, float Twist, Vector3? HingeAxis /*null: swing-twist*/, float HingeLo, float HingeHi);

/// <summary>One profile key: at arc fraction S the section half-axes are A (along N) and B (along B), plan units.</summary>
public readonly record struct ProfileKey(float S, float A, float B);

/// <summary>One sag key: at arc fraction S the centreline moves Off along N (spec 3.2).</summary>
public readonly record struct SagKey(float S, float Off);

/// <summary>
/// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC D174, revision 4; task F2c). One theta key of a loft section:
/// at the section angle <paramref name="Deg"/> (degrees, measured from the section's N axis toward its B axis, the
/// angle whose cosine the regions read as <c>cos</c>) the surface stands <paramref name="Dt"/> plan units further out
/// than the section's own (a, b) ellipse. Dt is never negative: a key only thickens, so the section's own half-axes stay
/// the part's minimum thickness and the classification (spec 3.1) cannot be undercut by a key.
/// </summary>
public readonly record struct ThetaKey(float Deg, float Dt);

/// <summary>
/// ADDED BY THE PEOPLE BUILD (D174; F2c). The theta keys of one loft section, at the loft's own arc fraction
/// <paramref name="S"/>: a periodic list read by linear interpolation round the section (the last key wraps to the first
/// through 360 degrees), and between two sections by linear interpolation in s (constant beyond the first and the last).
/// WHY a section, not a whole-part offset: a shell over a front-only breastplate must stand at the plate's height in
/// front and at its own small standoff behind, and that difference changes along the body (the plate ends at the
/// waist), so the offset is keyed in both s and theta. The JSON form is <c>"thetaT": [[s, [[deg, dt], ...]], ...]</c>.
/// </summary>
public sealed record ThetaSection(float S, ThetaKey[] Keys);

/// <summary>A colour rule (spec 3.7). Fields a kind does not use are 0 / null.</summary>
public sealed record RegionRule(RegionKind Kind, string Swatch, RegionWhen When, float Soft,
                                (float At, string Swatch)[]? Stops /*Gradient, ≥ 2*/, int Count /*Band*/, float Duty /*Band: painted fraction
                                of each period, default 0.5*/, float Freq, float Width /*Crack*/);

/// <summary>
/// The predicates of a Set rule (every non-null interval must hold) plus, for Gradient and Band, the axis
/// and its range. <paramref name="Axis"/> holds the authored JSON token, which is one of the when-key names
/// (s, v, cos, lx, ly, lz, rYZ, y, ny, absZ); spec 2.2's comment spells lx as "local.x", and
/// <see cref="BodyRules.Mirror(PartDef)"/> accepts both spellings.
/// </summary>
public sealed record RegionWhen(string? PartGlob, (float, float)? S, (float, float)? V, (float, float)? CosTheta,
                                (float, float)? LocalX, (float, float)? LocalY, (float, float)? LocalZ,
                                (float, float)? LocalRadialYZ, (float, float)? Y, (float, float)? Ny,
                                (float, float)? AbsZ, string? Axis /*Gradient/Band: "y"|"s"|"local.x"|...*/,
                                (float, float)? Range);

/// <summary>
/// One resolved part (generators already expanded, mirrors already applied). Positions are plan units in
/// body space. <paramref name="PieceHash"/> is <c>StableSeed.Hash01($"{EnemyId}:{Id}")</c> of the FINAL
/// (post-mirror) id, so the resolver sets it last. <paramref name="Group"/> is the id of the generator that
/// emitted the part ("" for authored parts): LOD1 thins clumps per group (spec 3.1).
/// </summary>
public abstract record PartDef(string Id, PartKind Kind, Fuse Fuse, PartOp Op, string? JoinPart, float JoinK,
                               string Swatch, RegionRule[] Regions, string? Rides /*joint id*/,
                               string? Bone /*loft follows bone*/, float Sway, bool KeepLod2, bool Skirt,
                               string? Module /*provenance tag, §2.10*/,
                               float PieceHash /*StableSeed.Hash01($"{EnemyId}:{Id}"), final (post-mirror) id*/,
                               string Group /*generator id or ""*/)
{
    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC D175, revision 4; task F2c): the levels this part is meshed
    /// at, as mask letters in the canonical order of <see cref="BodyRules.LevelLetters"/> (h LOD-H, v LOD-V and held V,
    /// 0, 1, 2), or null, the default, for "every level". The mesher honours it for DETAIL parts (DetailAt) and for MASS
    /// and subtract parts (the fused field), so a module's depth ladder is real geometry per level and a cut narrower
    /// than two cells of a level is a subtract masked out of that level (fact 168: before this a piece had one content
    /// at every level). Init-only and outside the positional list, so every existing constructor call, every `with` and
    /// BodyRecipeTests' positional census are untouched; it reaches the canonical text only when set, so no enemy text
    /// or hash moves (T16). <see cref="BodyRules.NormalizeLevels"/> is the one place a mask is validated and ordered.
    /// </summary>
    public string? Lods { get; init; }
}

public sealed record LoftDef(string Id, PartKind Kind, Fuse Fuse, PartOp Op, string? JoinPart, float JoinK,
                             string Swatch, RegionRule[] Regions, string? Rides, string? Bone, float Sway,
                             bool KeepLod2, bool Skirt, string? Module, float PieceHash, string Group,
                             Vector3[] Ctrl, float T0, float T1, FrameMode Frame, Vector3 Ref,
                             ProfileKey[] Prof, SagKey[] Sag, float SuperN, CapKind CapStart, CapKind CapEnd,
                             float Flare)
    : PartDef(Id, Kind, Fuse, Op, JoinPart, JoinK, Swatch, Regions, Rides, Bone, Sway, KeepLod2, Skirt, Module, PieceHash, Group)
{
    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (D174; F2c): the theta-keyed thickness of this loft's sections, null by default. A shell
    /// over a stack whose outer surface varies round the body (a front-only breastplate under a robe) stands at the
    /// keyed height per angle instead of the thickest height all round, which a union of full-round shells could only
    /// give (fact 167). Read by the loft's distance (MASS) and its emitter (DETAIL) alike, so the field and the mesh
    /// agree. Init-only for the reason <see cref="PartDef.Lods"/> gives; canonical only when set.
    /// </summary>
    public ThetaSection[]? ThetaT { get; init; }
}

public sealed record BlobDef(string Id, PartKind Kind, Fuse Fuse, PartOp Op, string? JoinPart, float JoinK,
                             string Swatch, RegionRule[] Regions, string? Rides, string? Bone, float Sway,
                             bool KeepLod2, bool Skirt, string? Module, float PieceHash, string Group,
                             Vector3 Center, Vector3 Radii, Quaternion Rot, float E)
    : PartDef(Id, Kind, Fuse, Op, JoinPart, JoinK, Swatch, Regions, Rides, Bone, Sway, KeepLod2, Skirt, Module, PieceHash, Group);

public sealed record SlabDef(string Id, PartKind Kind, Fuse Fuse, PartOp Op, string? JoinPart, float JoinK,
                             string Swatch, RegionRule[] Regions, string? Rides, string? Bone, float Sway,
                             bool KeepLod2, bool Skirt, string? Module, float PieceHash, string Group,
                             Vector3 Center, Vector3 Half, Quaternion Rot, float Bevel, float Taper)
    : PartDef(Id, Kind, Fuse, Op, JoinPart, JoinK, Swatch, Regions, Rides, Bone, Sway, KeepLod2, Skirt, Module, PieceHash, Group)
{
    /// <summary>
    /// ADDED BY PLAN ROW H5 (request H5-1; the thin, finished method's edge rules, PROPOSAL 3.7 step 7 "crisp, chamfer,
    /// roll, bead"): the slab's EDGE PROFILE, a word of <see cref="BodyGeometry.SlabProfileWords"/> other than the default,
    /// or null, the default, for today's rounded box. WHY A ROW AND NOT A CALLER'S ARGUMENT: a new edge style is DATA (one
    /// plate-chamfer edit changes every plate edge that names it, the D5 drill), so a guard, a plate or a cross names it in
    /// its own part row and <see cref="BodyGeometry.Bake"/>
    /// reads it here. The loader writes null for an absent key AND for the spelled-out default ("round"), so a row that
    /// says what it already was is the same part, text and cache key. Init-only and outside the positional list for the
    /// reason <see cref="PartDef.Lods"/> gives (no constructor, `with` or positional census moves; `with` carries it, so
    /// the mirror and the generator's placement keep it); it reaches the canonical text only when set, so no enemy, people
    /// or held text or hash moves (T16).
    /// </summary>
    public string? Profile { get; init; }
}

public sealed record FacetDef(string Id, PartKind Kind, Fuse Fuse, PartOp Op, string? JoinPart, float JoinK,
                              string Swatch, RegionRule[] Regions, string? Rides, string? Bone, float Sway,
                              bool KeepLod2, bool Skirt, string? Module, float PieceHash, string Group,
                              Vector3 Center, Quaternion Rot, int Sides, float Radius, float HalfDepth,
                              float TipTop, float TipBottom, float Jitter)
    : PartDef(Id, Kind, Fuse, Op, JoinPart, JoinK, Swatch, Regions, Rides, Bone, Sway, KeepLod2, Skirt, Module, PieceHash, Group);

public sealed record MembraneDef(string Id, PartKind Kind, Fuse Fuse, PartOp Op, string? JoinPart, float JoinK,
                                 string Swatch, RegionRule[] Regions, string? Rides, string? Bone, float Sway,
                                 bool KeepLod2, bool Skirt, string? Module, float PieceHash, string Group,
                                 Vector3[][] Spars, float Thickness, int ScallopCount, float ScallopDepth,
                                 float Sag)
    : PartDef(Id, Kind, Fuse, Op, JoinPart, JoinK, Swatch, Regions, Rides, Bone, Sway, KeepLod2, Skirt, Module, PieceHash, Group);

/// <summary>A published socket: it rides <paramref name="Joint"/> ("root" for the origin) and sits at
/// <paramref name="RestPoint"/> in plan units when the body is at rest.</summary>
public sealed record SocketBinding(BodySocket Socket, string Joint, Vector3 RestPoint /*plan units*/);

/// <summary>
/// The gait the resolver latched for this body: the animation.gaits table of <paramref name="Kind"/> with the
/// species row's gait overrides applied (spec 2.5). Phases and TrotPhases are COMPLETE and final: one entry
/// per leg-role bone, keyed by its post-mirror id, for every legged kind. The resolver fills them from the
/// table's phases, or for Multipod8 (whose table has "wave", not phases) as wave × legIndex in spec 2.6's
/// order, legF.R 0, legF.L 1, legM1.R 2, ..., legH.L 7. So the solver reads one map and never re-derives a
/// table, and the recipe hash covers the phases actually used. TrotPhases is empty except on Quad.
/// </summary>
public sealed record GaitSpec(GaitKind Kind, float Stride, float Duty, float Lift, float TrotStride, float TrotDuty,
                              IReadOnlyDictionary<string, float> Phases, IReadOnlyDictionary<string, float> TrotPhases);

/// <summary>
/// ADDED BY W1.0 (not in spec 2.2; reported as an API request). A radial or clump generator written with
/// <c>grp=name:k</c> adds "all pairwise joins inside the group" (spec 3.3), and the three cloud rings of
/// storm_titan share one group across three generators. PartDef has one join slot and its Group field is the
/// emitting generator's id (which LOD1 thinning needs), so neither can carry a named group's k. The resolver
/// lists each group here with its FINAL (post-mirror) part ids; the mesher adds smin_k over every pair.
/// </summary>
public sealed record JoinGroup(string Name, float K, string[] Parts);

/// <summary>
/// One enemy's body, everything the mesher, rig and pose solver need and nothing they must recompute.
/// Built by <c>BodyResolver.Resolve</c> (every route) or <c>BodyResolver.Miss</c>.
///
/// <see cref="Hash"/> is FNV-1a 64 over <see cref="CanonicalText()"/> (spec 2.2): the resolver sets it with
/// <c>recipe.Hash = recipe.ComputeHash()</c> after every other field, and the mesher seeds its crack noise
/// with it (spec 3.7). Nothing writes a hashed field after that, so <c>Hash == ComputeHash()</c> holds for
/// the recipe's whole life.
///
/// <see cref="Rim"/> is the resolver's INPUT to the rim, never written back (spec 3.7 and 4.1 leave the owner
/// of a derived rim open). NaN, the default, means "no row set a rim": routes 3 and 4, the MISS body, and a
/// species row without "rim". The mesher then applies 3.7's dominant-swatch rule plus <see cref="TierGlow"/>,
/// clamped to [0, 1]; a finite value (routes 1 and 2, where the resolver bakes 4.1's rim + TierGlow delta) is
/// used as it stands. Either way the mesher reports the rim it used in <c>BodyRestGeometry.Rim</c>, which
/// the rig keeps from LOD0 and the pose solver writes to fx.w (spec 5.12's "Recipe.Rim"). The default is NaN
/// rather than 0 because 0 is a legal authored rim: a recipe nobody gave a rim must get the mesher's rule,
/// not a silent "no rim light".
/// </summary>
public sealed class BodyRecipe
{
    public string EnemyId = "", Plan = "", Stance = "", Route = "";   // Route: species|template:<id>|noun:<plan>|category|miss
    public string BodySwatch = "";                                    // the principal swatch (colour-word leans)
    public string Units = "BL"; public float Unit /* s, tiles per plan unit */; public float VisualSize, HurtboxRadius;
    public long Tier; public string Category = "";
    public BoneDef[] Bones = []; public PartDef[] Parts = [];         // generators already expanded
    public IReadOnlyDictionary<string, SwatchDef> Palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal);   // row keys, plus "role:<name>" for the 12 roles (D38)
    public SocketBinding[] Sockets = [];
    public GaitSpec Gait = new(GaitKind.None, 0f, 0f, 0f, 0f, 0f, EmptyPhases, EmptyPhases);
    public IdleVerb Idle; public DeathVerb Death; public float Rim = float.NaN;   // NaN: no row set a rim (see above)
    public float TierGlow;                                            // §4.1: 0 on species rows; read by §5.12 only
    public string Archetype = "";                                     // §2.10 step 6: scatter tilt jitter (§3.6)
    public bool Symmetric;                                            // derived, §2.10 step 6; never authored
    public bool IsMiss; public string? MissReason;
    public List<string> Provenance = new(), Notices = new(), Clamps = new();
    public BodyDerivation Derivation = new();                         // structured fields; Sentence is generated from them
    public string Sentence = "", StructureKey = ""; public ulong Hash;  // FNV-1a 64 over canonical text
    public JoinGroup[] JoinGroups = [];                               // W1.0 addition, see JoinGroup

    /// <summary>
    /// ADDED BY THE W1.0 REVIEW (not in spec 2.2). The kind of every generator a part's <c>Group</c> names,
    /// keyed by that final (post-mirror) generator id. Spec 3.1 thins "clumps at LOD1 ... to every second tuft
    /// in golden order", and a Group id alone cannot say which groups are clumps: a radial mane and a tines
    /// row also emit lofts. The resolver adds one entry per expanded generator (both sides of a mirrored one);
    /// the mesher thins exactly the Clump groups. Hashed, because it changes the LOD1 mesh.
    /// </summary>
    public IReadOnlyDictionary<string, BodyGenKind> GeneratorKinds = new Dictionary<string, BodyGenKind>(StringComparer.Ordinal);

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC 5.2 item 1, D27): piece mode. Null, the default, is
    /// every enemy: the mesher then picks its cell from the recipe's own extent and its budget loop, exactly as
    /// before. Set, it holds the cell (plan units) the mesher must use at LOD0, LOD1 and LOD2, one attempt each,
    /// no budget loop. A people piece (a shell, a pauldron, a helm) is a recipe far smaller than the body it sits
    /// on, so left to itself it would mesh at a finer cell on an unrelated lattice, and two surfaces a few
    /// hundredths apart tessellated on unrelated lattices interpenetrate (spec D27, COR-3). Hashed only when set
    /// (see CanonicalText), so no enemy's text, hash or disk-cache key moves (T16).
    ///
    /// A property where the spec writes a field, and the one departure in this pair: BodyRecipeTests' field census
    /// (EveryRecipeFieldIsEitherHashedOrADeclaredDiagnostic) fails on any new public field until that test file
    /// classifies it, and the people build may not edit the creature-body tests (W1a: "every existing body test
    /// green and unedited"). The census proves "every field reaches the hash, or is declared a diagnostic"; for
    /// these two the same proof is PieceModeTests.EachTokenIsAppendedOnlyWhenSet, which also proves the stronger
    /// half the census cannot state: that leaving them null reaches nothing.
    /// </summary>
    public float[]? PieceCells { get; set; }

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (spec 5.2 item 2): the lattice origin (plan units) per LOD, read only when
    /// <see cref="PieceCells"/> is also set. The mesher's grid then starts on the lattice point at or below the
    /// padded bounds' minimum, so the recipe is sampled at exactly the points of the lattice that starts here,
    /// wherever its own bounds lie: one build's base bodies (every head) and every piece of that build share one
    /// grid (spec 5.2 item 5). Null with PieceCells set is a held item, which has no body to share a lattice with.
    /// A property for the reason <see cref="PieceCells"/> gives.
    /// </summary>
    public Vector3[]? PieceOrigins { get; set; }

    // ---- the fidelity switches (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.1-5.12.2, D144, D175, revision 4; task F2c) ---------
    //
    // WHY recipe switches and not BodyConfig keys: the finer levels (LOD-H at cell / 2, LOD-V at cell / 4, held V at
    // 0.004 tiles) are the SAME recipes on the same lattice, meshed finer, and the mesher's ring and lattice caps were
    // literals tuned for LOD0 (fact 169). A config key would lift them for every body at once, so every enemy mesh,
    // every LOD0 people mesh and every [peoplehash] line would move; a switch on the recipe lifts them for exactly the
    // variant that sets it, and its token in the canonical text keeps that variant's cache entry apart. All are null on
    // every enemy and every LOD0-LOD2 people recipe, and each is appended to the canonical text only when set (the
    // PieceCells precedent), so T16 holds by construction. Properties for the reason PieceCells gives. The mesher
    // validates them together (CheckSwitches) and refuses a malformed one loudly.

    /// <summary>The DETAIL loft ring cap (vertices round a section); null reads <c>mesher.ringVerts.max</c> (22). Set on
    /// the .h and .v variants (the cap times the level's cell divisor) and on held V (48, D144).</summary>
    public int? RingMax { get; set; }

    /// <summary>A DETAIL loft's ring count rounded to a multiple of this (held blank lofts: 4), so a vertex sits on every
    /// corner of a diamond section and the crease can split there (D144). Null: no rounding.</summary>
    public int? RingSnap { get; set; }

    /// <summary>The crease-loop emitter (spec 5.12.2) on DETAIL slabs and lofts: two extra rows at every face edge and
    /// normals split where a dihedral exceeds this many degrees (35). Null: today's smooth emitters.</summary>
    public float? CreaseDeg { get; set; }

    /// <summary>
    /// SHARP RIMS on the MASS surface (FW1; PEOPLE_AND_GEAR_BUILD_SPEC 5.12.2, the joint window's item 1): a Surface Nets
    /// cell whose crossing normals spread by more than this many degrees takes its FEATURE vertex (the point that best
    /// fits every crossing's tangent plane, BodyMesher.FeatureVertex) instead of the mass point Newton then slides onto
    /// one face. Null, the default, is today's Surface Nets exactly.
    ///
    /// WHY. A flat-capped shell's rim is a 90 degree corner that the lattice almost never meets: each corner cell's mass
    /// point falls a different distance inside it, and Newton projects it onto whichever face is nearer, so the rim
    /// was cut by a chamfer of up to two cells at LOD0 that changed size round the loop (a sawtooth on the silhouette,
    /// 0.023 plan of spread at LOD0 and 0.007 at LOD-H on the details sheet's bracer), and a trim kit's roll, seated on
    /// the true rim, floated off it by up to 0.017 plan (JF's flag 3). With the feature vertex the rim is the corner
    /// itself at every level, so the shell's edge is crisp and the roll sits where its seat says. A recipe opts in (a
    /// tiered layered piece, a held part, the details sheet's hosts); every enemy and every legacy people recipe leaves
    /// it null, so their meshes and hashes cannot move (T16).
    /// </summary>
    public float? SharpDeg { get; set; }

    /// <summary>The DETAIL blob longitude cap; null reads today's literal <see cref="BodyGeometry.BlobMaxDefault"/>
    /// (24, fact 169).</summary>
    public int? BlobMax { get; set; }

    /// <summary>The DETAIL slab subdivision cap per face edge; null reads today's literal
    /// <see cref="BodyGeometry.SlabMaxDefault"/> (10, fact 169).</summary>
    public int? SlabMax { get; set; }

    /// <summary>
    /// FW5 (request WE2a-1, the F2c precedent): the DETAIL loft's station-spacing FLOOR (plan tiles) in place of the
    /// literal 0.02 (<see cref="BodyGeometry.SpacingMinDefault"/>); null reads the literal. Set by the held V recipe
    /// from <c>weapon-models.json</c>'s V cell (0.004: a station every max(1.4 cell, 0.8 minT) = 0.0056, so a grip's
    /// roll is a ring and a wire wrap a cord, not a hexagon and a zig-zag), and by a finer level that wants it. Only
    /// ever lowered (the mesher refuses one above the literal). Appended to the canonical text only when set, so every
    /// enemy and every legacy or LOD0-LOD2 recipe keeps its text and its hash (T16, every [peoplehash] line).
    /// </summary>
    public float? DetailSpacingMin { get; set; }

    /// <summary>
    /// FW5 (request WE2a-1): the half-extent FLOOR of DETAIL shapes (plan tiles: a loft's profile halves, a blob's
    /// radii, a slab's halves, a facet's radius and half depth) in place of the literal 0.002
    /// (<see cref="BodyGeometry.HalfMinDefault"/>); null reads the literal. At held V the literal is half a cell and
    /// above the held rows' own numbers (a fuller's 0.0015 ribs, a wrap's 0.0012 relief, a serration tooth thinner than
    /// the edge), so the V recipe sets a tenth of its cell (0.0004). Only ever lowered; appended to the canonical text
    /// only when set, by <see cref="DetailSpacingMin"/>'s rule.
    /// </summary>
    public float? DetailHalfMin { get; set; }

    /// <summary>
    /// A one-level variant (D175): the ONE level this recipe meshes, as its mask letter, "h" (LOD-H) or "v" (LOD-V and
    /// held V); null, the default, meshes LOD0, LOD1 and LOD2 as before. A one-level recipe has one PieceCells entry (and
    /// one PieceOrigins entry, when it has a lattice), is built as lod 0 and nothing else, and its parts' <c>lods</c>
    /// masks are read at this letter. WHY the letter and not a count of 1 (API.md listed <c>int?</c>; F2c owns the
    /// type): the mask a part carries is in letters, so the mesher must know WHICH level it is meshing, and a count
    /// would need a second field for the letter, a pairing that could be half set. One field, one meaning.
    /// </summary>
    public string? PieceLevels { get; set; }

    // Shared by every default GaitSpec, so it is a ReadOnlyDictionary: a caller that cast a plain Dictionary
    // back out and wrote to it would otherwise change the phases of every recipe at once.
    private static readonly IReadOnlyDictionary<string, float> EmptyPhases =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, float>(new Dictionary<string, float>(StringComparer.Ordinal));

    /// <summary>The canonical text with the shipped <see cref="BodyMesher.MesherVersion"/> appended (spec 2.2).</summary>
    public string CanonicalText() => CanonicalText(BodyMesher.MesherVersion);

    /// <summary>
    /// The canonical text (spec 2.2): every object's keys sorted ordinally, every float rounded to 1e-5 and
    /// written with "R" in the invariant culture, every array in authored order, then the mesher version.
    ///
    /// WHAT IS HASHED is the body, not the story of how it was reached: Route, MissReason, Derivation,
    /// Sentence, Provenance, Notices, Clamps, StructureKey and Hash itself are left out. Including Route would
    /// let BodyResolverTests' InjectedRowChangesTheBodyWithZeroCodeChanges pass on a route rename alone, and a
    /// reworded notice would invalidate a disk cache (W6b) whose geometry had not changed.
    ///
    /// Sockets are the one array that is sorted: they are authored as a JSON object keyed by socket name, so
    /// their order is key order, which "keys sorted ordinally" already excludes. Every other array is a
    /// sequence whose order the builders read (bones parents-first, parts in emission order).
    ///
    /// The version is a parameter so a test can prove the version reaches the hash without editing the
    /// constant; production code calls the parameterless overload.
    /// </summary>
    public string CanonicalText(int mesherVersion)
    {
        var sb = new StringBuilder(4096);
        sb.Append(Canon.Obj(
            ("Archetype", Canon.Str(Archetype)),
            ("Bones", Canon.Arr(Bones, Canon.Bone)),
            ("BodySwatch", Canon.Str(BodySwatch)),
            ("Category", Canon.Str(Category)),
            ("Death", Death.ToString()),
            ("EnemyId", Canon.Str(EnemyId)),
            ("Gait", Canon.Gait(Gait)),
            ("GeneratorKinds", Canon.Dict(GeneratorKinds, k => k.ToString())),
            ("HurtboxRadius", Canon.Num(HurtboxRadius)),
            ("Idle", Idle.ToString()),
            ("IsMiss", Canon.Bool(IsMiss)),
            ("JoinGroups", Canon.Arr(JoinGroups, Canon.Group)),
            ("Palette", Canon.Dict(Palette, Canon.Swatch)),
            ("Parts", Canon.Arr(Parts, Canon.Part)),
            ("Plan", Canon.Str(Plan)),
            ("Rim", Canon.Num(Rim)),
            ("Sockets", Canon.SortedArr(Sockets, Canon.Socket)),
            ("Stance", Canon.Str(Stance)),
            ("Symmetric", Canon.Bool(Symmetric)),
            ("Tier", Tier.ToString(CultureInfo.InvariantCulture)),
            ("TierGlow", Canon.Num(TierGlow)),
            ("Unit", Canon.Num(Unit)),
            ("Units", Canon.Str(Units)),
            ("VisualSize", Canon.Num(VisualSize))));
        sb.Append("|MesherVersion=").Append(mesherVersion.ToString(CultureInfo.InvariantCulture));
        // Piece mode (spec 5.2 item 1) changes the mesh, so a recipe that sets it must hash differently from the
        // same recipe meshed on its own lattice: that is what keeps a piece's disk-cache entry from answering for
        // another lattice. Each token is appended ONLY when its field is set, never as an empty or "null" token,
        // because every enemy leaves both null and its canonical text must stay byte-identical (T16, the
        // bodies-all diff). Numbers go through Canon.Num like every other float here.
        if (PieceCells is { } cells)
            sb.Append("|PieceCells=").Append(string.Join(",", cells.Select(c => Canon.Num(c))));
        if (PieceOrigins is { } origins)
            sb.Append("|PieceOrigins=").Append(string.Join(";", origins.Select(o =>
                Canon.Num(o.X) + "," + Canon.Num(o.Y) + "," + Canon.Num(o.Z))));
        // The fidelity switches (F2c), by the same rule and after the piece-mode pair, in a fixed order: each changes
        // the mesh only of the recipe that sets it, so each must reach that recipe's hash, and none may reach a recipe
        // that leaves it null (every enemy; every LOD0-LOD2 people recipe).
        if (RingMax is { } ringMax) sb.Append("|RingMax=").Append(ringMax.ToString(CultureInfo.InvariantCulture));
        if (RingSnap is { } ringSnap) sb.Append("|RingSnap=").Append(ringSnap.ToString(CultureInfo.InvariantCulture));
        if (CreaseDeg is { } crease) sb.Append("|CreaseDeg=").Append(Canon.Num(crease));
        if (BlobMax is { } blobMax) sb.Append("|BlobMax=").Append(blobMax.ToString(CultureInfo.InvariantCulture));
        if (SlabMax is { } slabMax) sb.Append("|SlabMax=").Append(slabMax.ToString(CultureInfo.InvariantCulture));
        if (PieceLevels is { } levels) sb.Append("|PieceLevels=").Append(Canon.Str(levels));
        // FW1's switch, last and by the same rule (null on every enemy and every legacy people recipe).
        if (SharpDeg is { } sharp) sb.Append("|SharpDeg=").Append(Canon.Num(sharp));
        // FW5's two floors (request WE2a-1), after FW1's and by the same rule: appended only when set, so no enemy
        // and no legacy or LOD0-LOD2 recipe sees a byte of them (T16).
        if (DetailSpacingMin is { } spacingMin) sb.Append("|DetailSpacingMin=").Append(Canon.Num(spacingMin));
        if (DetailHalfMin is { } halfMin) sb.Append("|DetailHalfMin=").Append(Canon.Num(halfMin));
        return sb.ToString();
    }

    /// <summary>FNV-1a 64 over <see cref="CanonicalText()"/>. The resolver stores it in <see cref="Hash"/>.</summary>
    public ulong ComputeHash() => Fnv1a64(CanonicalText());

    /// <summary>
    /// FNV-1a 64 over the UTF-16 code units of <paramref name="text"/> (spec 2.2): each whole 16-bit unit is
    /// XORed in, exactly as <see cref="StableSeed"/> does at 32 bits. For ASCII text that equals FNV-1a 64
    /// over the ASCII bytes, which is what lets the tests pin it against the published test vectors.
    /// Never string.GetHashCode, which .NET randomises per process.
    /// </summary>
    public static ulong Fnv1a64(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var h = 14695981039346656037UL;
        foreach (var ch in text) { h ^= ch; h *= 1099511628211UL; }
        return h;
    }
}

/// <summary>
/// Every decision the resolver made, as structured fields (spec 2.10); the sentence is generated from them
/// by one formatter, <c>ToSentence()</c>, which the resolver task (W1e) writes in BodyResolver.cs as the
/// other half of this partial class. The fixtures of spec 2.10 pin these fields, then the formatter.
///
/// Three changes from spec 2.2's field list, each forced by a sentence the spec itself pins:
///   * <see cref="Removed"/> carries the removed BONES as well as the parts: F10 prints
///     "-wings.membrane (negation 'wingless' in name): bones wing.R, wing.L; parts wing.R, ... removed",
///     which 2.2's (Module, Source, Parts) could not produce;
///   * <see cref="RejectedFamilies"/> holds sentence piece 2 ("family 'titan' via 'giant' rejected (category
///     insect not in [elemental])", F15). 2.10 step 2 calls it a note, but the sentence prints it second and
///     the Notes last, so it needs a field of its own; it never also goes into Notes;
///   * <see cref="Collected"/> is piece 4's order. Piece 4 prints the collected modules "in collection order",
///     each as "+x (source)" (Added) or "x already present (source)" (AlreadyPresent), so the two lists
///     interleave and neither alone keeps that order.
/// </summary>
public sealed partial class BodyDerivation                            // pinned by the §2.10 fixtures
{
    public string Route = "", RouteReason = "", Plan = "", Stance = "";
    public List<(string Module, string Source)> Added = new();         // in collection order; merged sources end "; deduplicated"
    public List<(string Module, string Source, string Reason)> Dropped = new();
    public List<(string Module, string Source, string[] Bones, string[] Parts)> Removed = new();   // negation; ids after mirroring
    public List<(string Module, string Source)> AlreadyPresent = new(); // found on the base body (plan default or template) by module tag
    public (string Element, string Source)? Element; public (string Word, string Source)? Colour;
    public List<(string Word, string Source)> IgnoredColours = new(); public List<string> Notes = new();

    /// <summary>Sentence piece 2, each entry its whole text: "family '&lt;f&gt;' via '&lt;token&gt;' rejected (category
    /// &lt;c&gt; not in [&lt;list&gt;])" (spec 2.10 step 2), in scan order.</summary>
    public List<string> RejectedFamilies = new();

    /// <summary>Every module of <see cref="Added"/> and <see cref="AlreadyPresent"/>, each once, in collection
    /// order: the order sentence piece 4 walks (spec 2.10 "The sentence", item 4).</summary>
    public List<string> Collected = new();
}

/// <summary>
/// The conventions of spec 2.4 and 5.1 that more than one wave-1 task must apply identically. Each lives
/// here ONCE because every one of them had at least two independent consumers (the mesher and the rig both
/// number joints; the resolver, the rig and the geometry tests all mirror), and two copies of one rule is
/// this project's named failure: they agree the day they are written and drift silently after.
/// </summary>
public static class BodyRules
{
    /// <summary>The origin joint every body has, index 0 of the rig (spec 5.1).</summary>
    public const string RootJoint = "root";

    /// <summary>"&lt;boneId&gt;.&lt;ctrlIndex&gt;" (spec 2.4), for example "arm.R.3".</summary>
    public static string JointId(string boneId, int ctrlIndex)
        => boneId + "." + ctrlIndex.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Splits a joint id at its LAST dot, because bone ids carry dots of their own ("arm.R.3" is bone "arm.R",
    /// control point 3). False for "root" and for anything whose suffix is not a plain non-negative integer,
    /// so a typo in data fails the lookup instead of parsing as some other joint.
    /// </summary>
    public static bool TryParseJoint(string jointId, out string boneId, out int ctrlIndex)
    {
        boneId = ""; ctrlIndex = -1;
        if (string.IsNullOrEmpty(jointId)) return false;
        var dot = jointId.LastIndexOf('.');
        if (dot <= 0 || dot == jointId.Length - 1) return false;
        if (!int.TryParse(jointId.AsSpan(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var idx)) return false;
        boneId = jointId[..dot]; ctrlIndex = idx;
        return true;
    }

    /// <summary>
    /// The rig's joint order (spec 5.1): "root", then for each bone in resolved order one joint per entry of
    /// its Joints. The mesher's skin indices "refer to BodyRig joint order" (3.8) and the rig builds its
    /// skeleton from the same list, so both call this rather than each re-deriving the order. It does not
    /// reorder: the resolver emits bones parents-first, and the rig is the one that rejects a recipe that is not.
    /// </summary>
    public static IReadOnlyList<string> JointOrder(BodyRecipe r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var ids = new List<string> { RootJoint };
        foreach (var b in r.Bones)
            foreach (var j in b.Joints)
                ids.Add(JointId(b.Id, j));
        return ids;
    }

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (D175; F2c): the level mask letters in their canonical order - h (LOD-H), v (LOD-V and
    /// held V), then LOD0, LOD1 and LOD2. The same string as Game1.Core's <c>GearGrammar.MaskLetters</c>, which this
    /// engine-side file cannot reference (Game1.Core is the look layer's, and the body system predates it);
    /// LevelMaskTests holds the two equal, so a sixth level added to one cannot silently miss the other.
    /// </summary>
    public const string LevelLetters = "hv012";

    /// <summary>
    /// A level mask in canonical form (D175): every letter one of <see cref="LevelLetters"/>, each at most once, at
    /// least one, written in canonical order, so "0h" and "h0" are one mask with one hash. Throws
    /// <see cref="FormatException"/> naming the problem otherwise: a mask that meshes a part at no level, or at a level
    /// that does not exist, is an authoring error the loader and the mesher refuse rather than draw (D19).
    /// </summary>
    public static string NormalizeLevels(IEnumerable<char> letters, string where)
    {
        ArgumentNullException.ThrowIfNull(letters);
        var seen = new bool[LevelLetters.Length];
        foreach (var c in letters)
        {
            var i = LevelLetters.IndexOf(c);
            if (i < 0) throw new FormatException($"{where}: level '{c}' is not one of {LevelLetters} (D175)");
            if (seen[i]) throw new FormatException($"{where}: level '{c}' is named twice (D175)");
            seen[i] = true;
        }
        var sb = new StringBuilder(LevelLetters.Length);
        for (var i = 0; i < seen.Length; i++) if (seen[i]) sb.Append(LevelLetters[i]);
        if (sb.Length == 0) throw new FormatException($"{where}: an empty level mask meshes the part at no level (D175)");
        return sb.ToString();
    }

    /// <summary>
    /// The mask letter a build of <paramref name="r"/> at <paramref name="lod"/> meshes (D175): a one-level variant's own
    /// letter (<see cref="BodyRecipe.PieceLevels"/>), else '0', '1' or '2'. The mesher and the tests read the level
    /// through this one function, so "which level is this build" has one answer.
    /// </summary>
    public static char LevelLetter(BodyRecipe r, int lod)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.PieceLevels is { Length: 1 } one) return one[0];
        return (char)('0' + lod);
    }

    /// <summary>True when a part's mask (null = every level) includes <paramref name="letter"/>.</summary>
    public static bool MeshedAt(PartDef p, char letter) => p.Lods is not { } mask || mask.IndexOf(letter) >= 0;

    /// <summary>LegFore, LegMid, LegHind and Leg: the roles that need a foot and exactly 3 joints (spec 2.4).</summary>
    public static bool IsLegRole(BoneRole role)
        => role is BoneRole.LegFore or BoneRole.LegMid or BoneRole.LegHind or BoneRole.Leg;

    /// <summary>
    /// Authored <c>rot</c> (Euler degrees) to a quaternion: X, then Y, then Z, <c>q = qZ(az)·qY(ay)·qX(ax)</c>
    /// (spec 2.4), each about a body axis by the right-hand rule. Spec 2.9 checks it in prose:
    /// <c>rot (60,0,0)</c> carries a facet's +Y tip to (0, 0.5, 0.87).
    /// </summary>
    public static Quaternion EulerDegrees(Vector3 deg)
    {
        var qx = new Quaternion(new Vector3(1f, 0f, 0f), Mathf.DegToRad(deg.X));
        var qy = new Quaternion(new Vector3(0f, 1f, 0f), Mathf.DegToRad(deg.Y));
        var qz = new Quaternion(new Vector3(0f, 0f, 1f), Mathf.DegToRad(deg.Z));
        return qz * qy * qx;
    }

    /// <summary>The mirror negates z of every point, centre, offset and direction (spec 2.4).</summary>
    public static Vector3 MirrorPoint(Vector3 p) => new(p.X, p.Y, -p.Z);

    /// <summary>(x, y, z, w) to (-x, -y, z, w) (spec 2.4): the reflection M = diag(1,1,-1) conjugates a
    /// rotation about axis a into one about (-a.x, -a.y, a.z) by the same angle.</summary>
    public static Quaternion MirrorRotation(Quaternion q) => new(-q.X, -q.Y, q.Z, q.W);

    /// <summary>A hinge axis "maps the same way as a rotation" (spec 2.4), so a positive hinge angle opens
    /// both sides of a mirrored pair outward.</summary>
    public static Vector3 MirrorAxis(Vector3 a) => new(-a.X, -a.Y, a.Z);

    /// <summary>
    /// ".R" to ".L" in an id or a joint / part reference (spec 2.4). Only a WHOLE dot-delimited segment "R"
    /// is rewritten: "arm.R.3" becomes "arm.L.3" and "legF.R" becomes "legF.L", while "foo.Root" is left
    /// alone. A plain substring replace would silently rename any id that merely contains ".R".
    /// </summary>
    public static string MirrorId(string id)
    {
        if (string.IsNullOrEmpty(id) || !id.Contains('.')) return id;
        var segs = id.Split('.');
        for (var i = 1; i < segs.Length; i++)
            if (segs[i] == "R") segs[i] = "L";
        return string.Join('.', segs);
    }

    /// <summary>The mirrored twin of a bone: id and parent renamed, every point mirrored, and each per-joint
    /// hinge axis mapped like a rotation. ParentJoint and the role are unchanged.</summary>
    public static BoneDef Mirror(BoneDef b)
    {
        ArgumentNullException.ThrowIfNull(b);
        return b with
        {
            Id = MirrorId(b.Id),
            Parent = b.Parent is null ? null : MirrorId(b.Parent),
            Ctrl = b.Ctrl.Select(MirrorPoint).ToArray(),
            RmfRef = MirrorPoint(b.RmfRef),
            Foot = b.Foot is { } f ? MirrorPoint(f) : null,
            Limits = b.Limits?.Select(l => l with { HingeAxis = l.HingeAxis is { } a ? MirrorAxis(a) : null }).ToArray(),
        };
    }

    /// <summary>
    /// The mirrored twin of a part: its id and every id it references (join, rides, bone, group, part glob)
    /// renamed, every point mirrored, every rotation mapped (spec 2.4). PieceHash is NOT recomputed - it hashes
    /// the enemy id with the final part id, and only the resolver knows the enemy.
    ///
    /// Region predicates on a part's LOCAL z are negated too ([lo, hi] becomes [-hi, -lo], and a gradient on
    /// that axis reverses its stops). The spec's mirror rule names points, centres and offsets but not these;
    /// local z IS a coordinate, and leaving it would paint the outer face on .R and the inner face on .L. The
    /// loft angle cos(theta) needs nothing: a mirrored rotation-minimising frame maps theta to -theta, and the
    /// cosine is even. A Band on local z keeps its period phase from the low end of the range; no shipped row
    /// has one, and the dump would show it.
    /// </summary>
    public static PartDef Mirror(PartDef p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var named = p with
        {
            Id = MirrorId(p.Id),
            JoinPart = p.JoinPart is null ? null : MirrorId(p.JoinPart),
            Rides = p.Rides is null ? null : MirrorId(p.Rides),
            Bone = p.Bone is null ? null : MirrorId(p.Bone),
            Group = MirrorId(p.Group),
            Regions = p.Regions.Select(MirrorRegion).ToArray(),
        };
        return named switch
        {
            // Theta keys (D174; F2c): the mirror maps N to M(N) and B to -M(B) (B = T x N, and a reflection reverses a
            // cross product), so a mirrored point's section angle is -theta. Without negating the keys a robe over a
            // breastplate keyed to the right side's front would stand out at the left side's back.
            LoftDef l => l with
            {
                Ctrl = l.Ctrl.Select(MirrorPoint).ToArray(), Ref = MirrorPoint(l.Ref),
                ThetaT = l.ThetaT?.Select(MirrorTheta).ToArray(),
            },
            BlobDef o => o with { Center = MirrorPoint(o.Center), Rot = MirrorRotation(o.Rot) },
            SlabDef s => s with { Center = MirrorPoint(s.Center), Rot = MirrorRotation(s.Rot) },
            FacetDef f => f with { Center = MirrorPoint(f.Center), Rot = MirrorRotation(f.Rot) },
            MembraneDef m => m with { Spars = m.Spars.Select(sp => sp.Select(MirrorPoint).ToArray()).ToArray() },
            _ => throw new ArgumentException($"no mirror rule for part type {p.GetType().Name}; the five part kinds are closed (spec 2.2)", nameof(p)),
        };
    }

    /// <summary>A theta section mirrored: every key's angle negated and written back in [0, 360), the keys re-sorted by
    /// angle so the periodic read walks them in order.</summary>
    private static ThetaSection MirrorTheta(ThetaSection t)
        => t with { Keys = t.Keys.Select(k => k with { Deg = WrapDeg(-k.Deg) }).OrderBy(k => k.Deg).ToArray() };

    /// <summary>An angle in degrees folded into [0, 360). Negative zero folds to zero, as the canonical writer does.</summary>
    internal static float WrapDeg(float deg)
    {
        var w = deg % 360f;
        if (w < 0f) w += 360f;
        if (w >= 360f || w == 0f) w = 0f;
        return w;
    }

    private static bool IsLocalZ(string? axis) => axis is "lz" or "local.z";

    private static (float, float) Negated((float Lo, float Hi) r) => (-r.Hi, -r.Lo);

    private static RegionRule MirrorRegion(RegionRule r)
    {
        var w = r.When;
        if (w is null) return r;
        var zAxis = IsLocalZ(w.Axis);
        var when = w with
        {
            PartGlob = w.PartGlob is null ? null : MirrorId(w.PartGlob),
            LocalZ = w.LocalZ is { } z ? Negated(z) : null,
            Range = zAxis && w.Range is { } rg ? Negated(rg) : w.Range,
        };
        var stops = zAxis && r.Stops is { } st
            ? st.Select(s => (At: -s.At, s.Swatch)).Reverse().ToArray()
            : r.Stops;
        return r with { When = when, Stops = stops };
    }

    /// <summary>
    /// THE conversion of one authored part (a PartSpec from a species row, a plan default, a module or a
    /// generator's template) into its recipe record, applying Appendix A's optional-key defaults exactly once.
    /// Two wave-1 tasks convert parts - the resolver (W1e, authored parts) and BodyGeometry.Expand (W1b,
    /// template parts) - and two copies of the loft-frame default would agree the day they were written and
    /// drift after. It does NOT do what depends on where the part lands: mirroring, module offsets, role
    /// rewriting, scaling, PieceHash (left 0) and Group (left ""); callers apply those to the record with `with`.
    ///
    /// Loft (App. A): Ctrl is the part's OWN control points and is empty when the loft follows Bone, whose
    /// spline the mesher reads; T0/T1 are span; Frame is the part's frame, else the followed bone's, else Rmf;
    /// Ref is the part's ref, else the followed bone's RmfRef, else (1,0,0) - Appendix A gives a loft's ref no
    /// default, and (1,0,0) is spec 2.4's bone default. Blob, slab and facet: rot is Euler degrees
    /// (<see cref="EulerDegrees"/>). A blob centre written {bone, s, off} is the bone's spline point at arc
    /// fraction s plus off; only a caller holding BoneSplines can sample it, so it passes
    /// <paramref name="pointOnBone"/> (bone id, s) to point.
    ///
    /// A loft with both or neither of bone and ctrl, a reference to an unknown bone, a {bone, s} centre with no
    /// sampler, and a generator all THROW: the resolver turns the exception into a MISS carrying the message
    /// (D19), where a quiet default would draw a plausible wrong body.
    /// </summary>
    public static PartDef ToDef(BodyConfig.PartSpec spec, Func<string, BoneDef?> boneById,
                                Func<string, float, Vector3>? pointOnBone = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        // The level mask (D175; F2c) rides every kind, so it is attached once here, after the kind's own conversion: a
        // second copy per case would be five places to forget it.
        var def = ToDefKind(spec, boneById, pointOnBone);
        return spec.Lods is null ? def : def with { Lods = spec.Lods };
    }

    private static PartDef ToDefKind(BodyConfig.PartSpec spec, Func<string, BoneDef?> boneById,
                                     Func<string, float, Vector3>? pointOnBone)
    {
        ArgumentNullException.ThrowIfNull(boneById);
        var regions = spec.Regions.ToArray();
        switch (spec)
        {
            case BodyConfig.GenSpec g:
                throw new ArgumentException($"part '{g.Id}' is a {g.Gen} generator: generators expand through BodyGeometry.Expand (spec 3.6), never ToDef", nameof(spec));

            case BodyConfig.LoftSpec l:
            {
                BoneDef? bone = null;
                if (l.Bone is not null)
                {
                    if (l.Ctrl is not null)
                        throw new ArgumentException($"loft '{l.Id}' names both bone '{l.Bone}' and its own ctrl (App. A: one or the other)", nameof(spec));
                    bone = boneById(l.Bone) ?? throw new ArgumentException($"loft '{l.Id}' follows unknown bone '{l.Bone}'", nameof(spec));
                }
                else if (l.Ctrl is null)
                {
                    throw new ArgumentException($"loft '{l.Id}' has neither a bone nor its own ctrl (App. A)", nameof(spec));
                }
                return new LoftDef(l.Id, PartKind.Loft, l.Fuse, l.Op, l.JoinPart, l.JoinK, l.Swatch, regions, l.Rides, l.Bone,
                                   l.Sway, l.Lod2, l.Skirt, l.Module, 0f, "",
                                   bone is null ? l.Ctrl!.ToArray() : Array.Empty<Vector3>(), l.Span.T0, l.Span.T1,
                                   l.Frame ?? bone?.Frame ?? FrameMode.Rmf,
                                   l.Ref ?? bone?.RmfRef ?? new Vector3(1f, 0f, 0f),
                                   l.Prof.ToArray(), l.Sag.ToArray(), l.SuperN, l.CapStart, l.CapEnd, l.Flare)
                {
                    // D174 (F2c): copied, never shared, so a caller's later edit of the spec cannot reach a built part.
                    ThetaT = l.ThetaT?.Select(t => t with { Keys = t.Keys.ToArray() }).ToArray(),
                };
            }

            case BodyConfig.BlobSpec o:
            {
                var centre = o.Center;
                if (o.CenterOn is { } on)
                {
                    if (boneById(on.Bone) is null)
                        throw new ArgumentException($"blob '{o.Id}' is centred on unknown bone '{on.Bone}'", nameof(spec));
                    if (pointOnBone is null)
                        throw new ArgumentException($"blob '{o.Id}' is centred on bone '{on.Bone}' and no spline sampler was given", nameof(pointOnBone));
                    centre = pointOnBone(on.Bone, on.S) + on.Off;
                }
                return new BlobDef(o.Id, PartKind.Blob, o.Fuse, o.Op, o.JoinPart, o.JoinK, o.Swatch, regions, o.Rides, null,
                                   o.Sway, o.Lod2, o.Skirt, o.Module, 0f, "",
                                   centre, o.Radii, EulerDegrees(o.Rot), o.E);
            }

            case BodyConfig.SlabSpec s:
                return new SlabDef(s.Id, PartKind.Slab, s.Fuse, s.Op, s.JoinPart, s.JoinK, s.Swatch, regions, s.Rides, null,
                                   s.Sway, s.Lod2, s.Skirt, s.Module, 0f, "",
                                   s.Center, s.Half, EulerDegrees(s.Rot), s.Bevel, s.Taper) { Profile = s.Profile };

            case BodyConfig.FacetSpec f:
                return new FacetDef(f.Id, PartKind.Facet, f.Fuse, f.Op, f.JoinPart, f.JoinK, f.Swatch, regions, f.Rides, null,
                                    f.Sway, f.Lod2, f.Skirt, f.Module, 0f, "",
                                    f.Center, EulerDegrees(f.Rot), f.Sides, f.Radius, f.HalfDepth, f.TipTop, f.TipBottom, f.Jitter);

            case BodyConfig.MembraneSpec m:
                return new MembraneDef(m.Id, PartKind.Membrane, m.Fuse, m.Op, m.JoinPart, m.JoinK, m.Swatch, regions, m.Rides, null,
                                       m.Sway, m.Lod2, m.Skirt, m.Module, 0f, "",
                                       m.Spars.Select(sp => sp.ToArray()).ToArray(), m.Thickness, m.ScallopCount, m.ScallopDepth, m.Sag);

            default:
                throw new ArgumentException($"no conversion for part type {spec.GetType().Name}; the five part kinds are closed (spec 2.2)", nameof(spec));
        }
    }

    /// <summary>
    /// Every swatch key a part references, each once, in first-seen order: its own swatch, each region's, each
    /// gradient stop's, and for a generator the same for every template part. This is the set a plan default's
    /// roleMap must cover (spec 2.4, PlanDefaultRoleMapsAreTotal) and the set the resolver rewrites to roles -
    /// one enumeration, so the loader can never accept a roleMap the resolver then finds a hole in. An empty
    /// string (a gradient rule's own swatch, a template part that takes its generator's) is not a key.
    /// </summary>
    public static IReadOnlyList<string> SwatchKeys(BodyConfig.PartSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? k) { if (!string.IsNullOrEmpty(k) && seen.Add(k)) keys.Add(k); }
        void Walk(BodyConfig.PartSpec p)
        {
            Add(p.Swatch);
            foreach (var r in p.Regions)
            {
                Add(r.Swatch);
                if (r.Stops is { } stops) foreach (var s in stops) Add(s.Swatch);
            }
            var template = p switch
            {
                BodyConfig.RadialSpec rs => rs.Template,
                BodyConfig.ScatterSpec ss => ss.Template,
                _ => null,
            };
            if (template is not null) foreach (var t in template.Parts) Walk(t);
        }
        Walk(spec);
        return keys;
    }

    /// <summary>What a plan default's "from" copy brings (spec 2.4); see <see cref="PlanCopy"/>.</summary>
    public sealed record PlanCopyResult(IReadOnlyList<BodyConfig.BoneSpec> Bones, IReadOnlyList<BodyConfig.PartSpec> Parts,
                                        IReadOnlyList<KeyValuePair<BodySocket, BodyConfig.SocketSpec>> Sockets,
                                        IReadOnlyList<string> MissingParts, IReadOnlyList<string> MissingBones);

    /// <summary>
    /// Spec 2.4's copy rule for a plan default {from, keep}: the kept parts; the bones a kept part rides or
    /// follows, with their ancestors; the bones the source row's sockets bind to, with their ancestors; and
    /// those sockets (every socket of the source row). It never copies a bone only because the row has one,
    /// which is why multipod6 brings no antenna.R from beetle_brown and multipod8 no legM.R (2.6). The loader
    /// (W1a) counts the copy's roles for required.roles at load and the resolver (W1e) builds the default from
    /// it: one rule, so the plan the loader accepted is the plan the resolver builds.
    ///
    /// Everything comes back as authored, in the source row's own order (so bones stay parents-first) and the
    /// sockets in BodySocket order. A reference to a mirrored twin ("arm.L.3", where the row authors arm.R with
    /// mirror) brings the authored .R bone. A blob centred {bone, s} counts as following that bone, because its
    /// centre cannot be placed without it. Kept ids the row lacks are MissingParts and referenced bones it lacks
    /// are MissingBones, both in first-seen order; a caller that proceeds past either is guessing. dropBones,
    /// addBones and addParts are the caller's next steps, not part of this rule.
    /// </summary>
    public static PlanCopyResult PlanCopy(BodyConfig.SpeciesRow source, IReadOnlyCollection<string> keep)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keep);
        var bones = source.Bones ?? new List<BodyConfig.BoneSpec>();
        var parts = source.Parts ?? new List<BodyConfig.PartSpec>();

        var byId = new Dictionary<string, BodyConfig.BoneSpec>(StringComparer.Ordinal);
        foreach (var b in bones) byId.TryAdd(b.Def.Id, b);

        string? Authored(string id)
        {
            if (byId.ContainsKey(id)) return id;
            var twin = UnmirrorId(id);
            return twin != id && byId.TryGetValue(twin, out var t) && t.Mirror ? twin : null;
        }

        var needed = new HashSet<string>(StringComparer.Ordinal);
        var missingBones = new List<string>();
        void Miss(string id) { if (!missingBones.Contains(id, StringComparer.Ordinal)) missingBones.Add(id); }
        void Need(string? boneId)
        {
            if (boneId is null) return;
            var id = Authored(boneId);
            if (id is null) { Miss(boneId); return; }
            while (needed.Add(id))
            {
                var parent = byId[id].Def.Parent;
                if (parent is null) return;
                var pid = Authored(parent);
                if (pid is null) { Miss(parent); return; }
                id = pid;
            }
        }
        void NeedJoint(string? joint)
        {
            // "nearest" (a clump's rides) and "@anchor" (inside a module) name no bone of the row.
            if (joint is null || joint is RootJoint or "nearest" or "@anchor") return;
            if (TryParseJoint(joint, out var bone, out _)) Need(bone);
            else Miss(joint);
        }

        var keepSet = new HashSet<string>(keep, StringComparer.Ordinal);
        var kept = parts.Where(p => keepSet.Contains(p.Id)).ToList();
        var have = new HashSet<string>(parts.Select(p => p.Id), StringComparer.Ordinal);
        var missingParts = keep.Where(k => !have.Contains(k)).Distinct(StringComparer.Ordinal).ToList();

        foreach (var p in kept)
        {
            NeedJoint(p.Rides);
            if (p is BodyConfig.LoftSpec l) Need(l.Bone);
            if (p is BodyConfig.BlobSpec { CenterOn: { } on }) Need(on.Bone);
        }
        var sockets = source.Sockets.OrderBy(kv => kv.Key).ToList();
        foreach (var (_, s) in sockets)
        {
            NeedJoint(s.Joint);
            Need(s.Bone);
        }

        return new PlanCopyResult(bones.Where(b => needed.Contains(b.Def.Id)).ToList(), kept, sockets, missingParts, missingBones);
    }

    /// <summary>The inverse of <see cref="MirrorId"/>: whole "L" segments to "R". Private because only
    /// <see cref="PlanCopy"/> needs it, to find the authored bone behind a mirrored reference.</summary>
    private static string UnmirrorId(string id)
    {
        if (string.IsNullOrEmpty(id) || !id.Contains('.')) return id;
        var segs = id.Split('.');
        for (var i = 1; i < segs.Length; i++)
            if (segs[i] == "L") segs[i] = "R";
        return string.Join('.', segs);
    }
}

/// <summary>
/// The canonical-text writer (spec 2.2). File-local on purpose: the FORMAT is pinned by BodyRecipeTests'
/// golden, and nothing outside this file may grow a second writer that drifts from it.
/// </summary>
file static class Canon
{
    /// <summary>
    /// A number rounded to 1e-5 (half to even on the scaled value) and written with "R" in the invariant
    /// culture. Rounding goes through double: widening a float is exact, and k / 1e5 is the double nearest
    /// the short decimal, so "R" prints "0.3", not the float's 0.30000001. Negative zero folds to zero: the
    /// mirror negates z, and a midline 0 must not hash differently from its own mirror.
    /// </summary>
    internal static string Num(double v)
    {
        var r = Math.Round(v * 1e5, MidpointRounding.ToEven) / 1e5;
        if (r == 0) r = 0;
        return r.ToString("R", CultureInfo.InvariantCulture);
    }

    internal static string Bool(bool b) => b ? "true" : "false";

    /// <summary>JSON-style quoting, so a string holding "," or "}" can never be read as structure.</summary>
    internal static string Str(string? s)
    {
        if (s is null) return "null";
        var sb = new StringBuilder(s.Length + 2).Append('"');
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                default:
                    if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(ch);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    internal static string Obj(params (string Key, string Value)[] fields)
        => "{" + string.Join(",", fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + ":" + f.Value)) + "}";

    internal static string Arr<T>(IEnumerable<T>? items, Func<T, string> write)
        => items is null ? "null" : "[" + string.Join(",", items.Select(write)) + "]";

    internal static string SortedArr<T>(IEnumerable<T>? items, Func<T, string> write)
        => items is null ? "null" : "[" + string.Join(",", items.Select(write).OrderBy(s => s, StringComparer.Ordinal)) + "]";

    internal static string Dict<T>(IReadOnlyDictionary<string, T>? d, Func<T, string> write)
        => d is null ? "null" : "{" + string.Join(",", d.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => Str(kv.Key) + ":" + write(kv.Value))) + "}";

    internal static string V3(Vector3 v) => "[" + Num(v.X) + "," + Num(v.Y) + "," + Num(v.Z) + "]";

    internal static string V3(Vector3? v) => v is { } x ? V3(x) : "null";

    internal static string Q(Quaternion q) => "[" + Num(q.X) + "," + Num(q.Y) + "," + Num(q.Z) + "," + Num(q.W) + "]";

    internal static string Col(Color c) => "[" + Num(c.R) + "," + Num(c.G) + "," + Num(c.B) + "," + Num(c.A) + "]";

    internal static string Pair((float, float)? p) => p is { } x ? "[" + Num(x.Item1) + "," + Num(x.Item2) + "]" : "null";

    internal static string Ints(int[]? a) => a is null ? "null" : "[" + string.Join(",", a.Select(i => i.ToString(CultureInfo.InvariantCulture))) + "]";

    internal static string Swatch(SwatchDef? s) => s is null ? "null" : Obj(
        ("Back", Num(s.Back)), ("Emit", Num(s.Emit)), ("Key", Str(s.Key)), ("Mat", s.Mat.ToString()),
        ("Metal", Num(s.Metal)), ("Rough", Num(s.Rough)), ("Spec", Num(s.Spec)), ("Srgb", Col(s.Srgb)));

    internal static string Limit(JointLimit? l) => l is null ? "null" : Obj(
        ("Cone", Num(l.Cone)), ("HingeAxis", V3(l.HingeAxis)), ("HingeHi", Num(l.HingeHi)),
        ("HingeLo", Num(l.HingeLo)), ("Twist", Num(l.Twist)));

    internal static string Bone(BoneDef? b) => b is null ? "null" : Obj(
        ("Ctrl", Arr(b.Ctrl, V3)), ("Foot", V3(b.Foot)), ("Frame", b.Frame.ToString()), ("Id", Str(b.Id)),
        ("Joints", Ints(b.Joints)), ("Limits", Arr(b.Limits, Limit)), ("Module", Str(b.Module)),
        ("Parent", Str(b.Parent)), ("ParentJoint", b.ParentJoint.ToString(CultureInfo.InvariantCulture)),
        ("RmfRef", V3(b.RmfRef)), ("Role", b.Role.ToString()), ("ScaleLen", Num(b.ScaleLen)));

    internal static string When(RegionWhen? w) => w is null ? "null" : Obj(
        ("AbsZ", Pair(w.AbsZ)), ("Axis", Str(w.Axis)), ("CosTheta", Pair(w.CosTheta)),
        ("LocalRadialYZ", Pair(w.LocalRadialYZ)), ("LocalX", Pair(w.LocalX)), ("LocalY", Pair(w.LocalY)),
        ("LocalZ", Pair(w.LocalZ)), ("Ny", Pair(w.Ny)), ("PartGlob", Str(w.PartGlob)), ("Range", Pair(w.Range)),
        ("S", Pair(w.S)), ("V", Pair(w.V)), ("Y", Pair(w.Y)));

    internal static string Region(RegionRule? r) => r is null ? "null" : Obj(
        ("Count", r.Count.ToString(CultureInfo.InvariantCulture)), ("Duty", Num(r.Duty)), ("Freq", Num(r.Freq)),
        ("Kind", r.Kind.ToString()), ("Soft", Num(r.Soft)),
        ("Stops", Arr(r.Stops, s => "[" + Num(s.At) + "," + Str(s.Swatch) + "]")),
        ("Swatch", Str(r.Swatch)), ("When", When(r.When)), ("Width", Num(r.Width)));

    internal static string Part(PartDef? p)
    {
        if (p is null) return "null";
        var f = new List<(string, string)>
        {
            ("Bone", Str(p.Bone)), ("Fuse", p.Fuse.ToString()), ("Group", Str(p.Group)), ("Id", Str(p.Id)),
            ("JoinK", Num(p.JoinK)), ("JoinPart", Str(p.JoinPart)), ("KeepLod2", Bool(p.KeepLod2)),
            ("Kind", p.Kind.ToString()), ("Module", Str(p.Module)), ("Op", p.Op.ToString()),
            ("PieceHash", Num(p.PieceHash)), ("Regions", Arr(p.Regions, Region)), ("Rides", Str(p.Rides)),
            ("Skirt", Bool(p.Skirt)), ("Sway", Num(p.Sway)), ("Swatch", Str(p.Swatch)),
        };
        // D175 (F2c): the level mask, a key of the part's object ONLY when set, so every enemy part's object, and so
        // every enemy recipe's text and hash, is byte-identical (T16). Obj sorts the keys, so its place is fixed.
        if (p.Lods is { } lods) f.Add(("Lods", Str(lods)));
        switch (p)
        {
            case LoftDef l:
                f.Add(("CapEnd", l.CapEnd.ToString())); f.Add(("CapStart", l.CapStart.ToString()));
                f.Add(("Ctrl", Arr(l.Ctrl, V3))); f.Add(("Flare", Num(l.Flare))); f.Add(("Frame", l.Frame.ToString()));
                f.Add(("Prof", Arr(l.Prof, k => Obj(("A", Num(k.A)), ("B", Num(k.B)), ("S", Num(k.S))))));
                f.Add(("Ref", V3(l.Ref))); f.Add(("Sag", Arr(l.Sag, k => Obj(("Off", Num(k.Off)), ("S", Num(k.S))))));
                f.Add(("SuperN", Num(l.SuperN))); f.Add(("T0", Num(l.T0))); f.Add(("T1", Num(l.T1)));
                // D174 (F2c): the theta keys, by the same only-when-set rule, in authored order (the loft reads them
                // sorted, and a reordering that reads the same is still a different text: the PieceCells precedent).
                if (l.ThetaT is { } tt)
                    f.Add(("ThetaT", Arr(tt, t => Obj(("Keys", Arr(t.Keys, k => "[" + Num(k.Deg) + "," + Num(k.Dt) + "]")),
                                                      ("S", Num(t.S))))));
                break;
            case BlobDef o:
                f.Add(("Center", V3(o.Center))); f.Add(("E", Num(o.E))); f.Add(("Radii", V3(o.Radii))); f.Add(("Rot", Q(o.Rot)));
                break;
            case SlabDef s:
                f.Add(("Bevel", Num(s.Bevel))); f.Add(("Center", V3(s.Center))); f.Add(("Half", V3(s.Half)));
                f.Add(("Rot", Q(s.Rot))); f.Add(("Taper", Num(s.Taper)));
                // H5 (request H5-1): the edge profile, by the Lods rule: a key ONLY when set, so every slab that names
                // none (every enemy, people and held slab today) keeps its object, its recipe text and its hash (T16),
                // and a chamfered slab is a different recipe, so no cache can hand it the rounded mesh.
                if (s.Profile is { } profile) f.Add(("Profile", Str(profile)));
                break;
            case FacetDef c:
                f.Add(("Center", V3(c.Center))); f.Add(("HalfDepth", Num(c.HalfDepth))); f.Add(("Jitter", Num(c.Jitter)));
                f.Add(("Radius", Num(c.Radius))); f.Add(("Rot", Q(c.Rot))); f.Add(("Sides", c.Sides.ToString(CultureInfo.InvariantCulture)));
                f.Add(("TipBottom", Num(c.TipBottom))); f.Add(("TipTop", Num(c.TipTop)));
                break;
            case MembraneDef m:
                f.Add(("Sag", Num(m.Sag))); f.Add(("ScallopCount", m.ScallopCount.ToString(CultureInfo.InvariantCulture)));
                f.Add(("ScallopDepth", Num(m.ScallopDepth))); f.Add(("Spars", Arr(m.Spars, sp => Arr(sp, V3))));
                f.Add(("Thickness", Num(m.Thickness)));
                break;
            default:
                // A sixth part type would be hashed as if it had no geometry: loud instead (the resolver turns
                // the exception into a MISS with this reason).
                throw new InvalidOperationException($"canonical text has no writer for part type {p.GetType().Name}");
        }
        return Obj(f.ToArray());
    }

    internal static string Socket(SocketBinding? s) => s is null ? "null" : Obj(
        ("Joint", Str(s.Joint)), ("RestPoint", V3(s.RestPoint)), ("Socket", s.Socket.ToString()));

    internal static string Gait(GaitSpec? g) => g is null ? "null" : Obj(
        ("Duty", Num(g.Duty)), ("Kind", g.Kind.ToString()), ("Lift", Num(g.Lift)),
        ("Phases", Dict(g.Phases, v => Num(v))), ("Stride", Num(g.Stride)), ("TrotDuty", Num(g.TrotDuty)),
        ("TrotPhases", Dict(g.TrotPhases, v => Num(v))), ("TrotStride", Num(g.TrotStride)));

    internal static string Group(JoinGroup? g) => g is null ? "null" : Obj(
        ("K", Num(g.K)), ("Name", Str(g.Name)), ("Parts", Arr(g.Parts, Str)));
}
