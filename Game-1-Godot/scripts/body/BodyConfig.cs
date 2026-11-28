using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Godot;

namespace Game1.Godot;

// Engine-free (spec 2.2): Godot math types only, no GD.* call. BodyConfig never warns for itself (spec 2.3):
// Load RETURNS its warning and notices and CombatWorld pushes them, because outside the engine a GD call
// kills the test process instead of failing a test.

/// <summary>
/// The parsed form of creature-bodies.json plus every creature-species-*.json (spec 2.3, 2.4, 2.5, App. A),
/// with the JSON's own field names in C# casing.
///
/// Every type is a plain class with public fields so a test can build a whole config in memory with object
/// initializers and never touch the loader (W1d, W1e). Two kinds of default live here, and only two:
///   * the optional-key defaults Appendix A states (fuse auto, superN 2, clump sag 0.15, facet sides 8, ...)
///     are the field initializers below, and the loader leaves an absent key at its initializer rather
///     than restating the number, so the schema default exists in exactly one place;
///   * every CONFIG number (mesher, shading, animation, strike styles, caps, tier modulation) starts at
///     zero or empty. D20 forbids a built-in C# copy of the shipped data: a missing file must degrade
///     loudly, never to a plausible hard-coded body. An in-memory config sets what its test reads.
///
/// Dictionaries keyed by data strings use ordinal comparison; anything that can reach an output or a hash
/// must be iterated in ordinal key order, never in insertion order.
/// </summary>
public sealed class BodyConfig
{
    /// <summary>Recipe palette keys for the 12 category roles are "role:&lt;name&gt;" (D38), so a template's
    /// own "light" can never collide with its category's role "light".</summary>
    public const string RolePrefix = "role:";

    /// <summary>The closed set of 12 palette roles (spec 2.4, D38), in the order spec 2.7's table lists them.</summary>
    public static readonly IReadOnlyList<string> PaletteRoles =
        Array.AsReadOnly(new[] { "body", "belly", "dark", "light", "accent", "bone", "eye", "glow", "flame", "mane", "horn", "nose" });

    public MetadataBlock Metadata = new();
    public MesherBlock Mesher = new();
    public ShadingBlock Shading = new();
    public AnimationBlock Animation = new();
    /// <summary>strikeStyles: the defaults of each style (spec 2.4). Every style defines lean.</summary>
    public Dictionary<StrikeStyle, StrikeParams> StrikeStyles = new();
    /// <summary>verbs: exactly the 27 enemy gesture keys; each entry overrides its declared style key by key (5.7.1).</summary>
    public Dictionary<string, StrikeParams> Verbs = new(StringComparer.Ordinal);
    public CapsBlock Caps = new();
    public TierModulationBlock TierModulation = new();
    public Dictionary<string, PlanDef> Plans = new(StringComparer.Ordinal);
    public Dictionary<string, ModuleDef> Modules = new(StringComparer.Ordinal);
    public Dictionary<string, CategoryDef> Categories = new(StringComparer.Ordinal);
    public Dictionary<string, FamilyDef> Families = new(StringComparer.Ordinal);
    public LexiconBlock Lexicon = new();
    /// <summary>abilities: ability id to a module id, the virtual module "wings", or null ("none": adds and prints nothing).</summary>
    public Dictionary<string, string?> Abilities = new(StringComparer.Ordinal);
    /// <summary>The scale lever an ability's reference carries (abilities.&lt;id&gt; = {module, scale}), by ability id;
    /// an ability written as a plain module id has none (1). See <see cref="ModuleDef.PlanScale"/>.</summary>
    public Dictionary<string, float> AbilityScale = new(StringComparer.Ordinal);
    /// <summary>Every species row of every creature-species-*.json (and of any extra file), keyed by EnemyId.</summary>
    public Dictionary<string, SpeciesRow> Species = new(StringComparer.Ordinal);

    /// <summary>
    /// Loads creature-bodies.json and globs creature-species-*.json under &lt;contentRoot&gt;/Definitions.JSON
    /// (spec 2.3, D21). Missing or unparseable: Cfg is null and Warning says why (D20). Every untaken key
    /// without a leading '_' is one notice naming its path; an entry missing a required key keeps its slot
    /// with InvalidReason set, so a dependent species resolves to MISS with that reason.
    /// </summary>
    public static (BodyConfig? Cfg, string? Warning, IReadOnlyList<string> Notices) Load(string contentRoot)
        => Load(contentRoot, Array.Empty<string>());

    /// <summary>As <see cref="Load(string)"/>, then each extra file, which may carry "plans" and "species"
    /// and is parsed with the same strictness (spec 10, W1a). Only tests and BodyLab pass extra files.</summary>
    public static (BodyConfig? Cfg, string? Warning, IReadOnlyList<string> Notices) Load(string contentRoot, IReadOnlyList<string> extraFiles)
    {
        // Never throws. CombatWorld calls this while the scene boots, and an exception there would take the
        // whole combat world down instead of degrading to sprites and MISS bodies (D20); anything the loader
        // did not foresee becomes the one warning, with the notices gathered up to that point.
        var loader = new Loader();
        try
        {
            return loader.Run(contentRoot, extraFiles ?? Array.Empty<string>());
        }
        catch (Exception ex)
        {
            return (null, Loader.Unavailable($"the loader failed: {ex.GetType().Name}: {ex.Message}"), loader.Notices);
        }
    }

    /// <summary>
    /// Applies a species or module "set" entry to a bone (spec 2.5: "field merge, strict"): every key the
    /// patch writes replaces that field of a copy of <paramref name="target"/>, parsed exactly as the loader
    /// parses a bone; an unknown key is a notice naming <paramref name="path"/>. It lives with the loader
    /// because it IS the loader's field parser, run against a base the loader could not see.
    /// </summary>
    /// <remarks>A malformed value (a string where a number belongs, a wrong-length array, a joint list the new
    /// ctrl no longer covers) throws <see cref="FormatException"/> naming every problem: the resolver turns any
    /// exception into a MISS carrying its message (D19), where a silently skipped field would draw the
    /// unpatched body as if the row had asked for it.</remarks>
    public static BoneSpec PatchBone(BoneSpec target, JsonObject patch, string path, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(notices);
        return new Loader().PatchBone(target, patch, path ?? "", notices);
    }

    /// <summary>As <see cref="PatchBone"/>, for a part (the patch's keys are read against the target's own kind).
    /// The target is never modified: the patch lands on a copy.</summary>
    public static PartSpec PatchPart(PartSpec target, JsonObject patch, string path, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(notices);
        return new Loader().PatchPart(target, patch, path ?? "", notices);
    }

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC 5.1, D26): parses ONE species row against THIS loaded
    /// config, with exactly the loader's strictness - the same field parser, the same per-row validation, and an
    /// invalid row marked as a whole-file load would mark it (InvalidReason holds every problem; one
    /// "[body] invalid species &lt;id&gt;: ..." notice). The people base body is a species row that lives in
    /// humanoid-kit.json, not in a creature-species-*.json, and it is injected into the resolver rather than
    /// added here, so <see cref="Species"/>, every other block, every species count and every config hash stay
    /// exactly as loaded (fact 21). It is an instance method because validation reads the loaded plans: a static
    /// parser could not tell a plan that exists from one that does not, so it could not set InvalidReason.
    /// Never throws for bad data: a malformed row comes back invalid, and the resolver turns that into a MISS.
    /// </summary>
    public SpeciesRow ParseSpeciesRow(JsonObject row, string id, string sourceFile, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(notices);
        var loader = new Loader(this);
        var parsed = loader.ParseOneSpecies(row, id, sourceFile ?? "");
        notices.AddRange(loader.Notices);
        return parsed;
    }

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (spec 5.1, 5.2 "A piece recipe"): parses one part as a species row's part list
    /// parses it (no module "@anchor" default, not inside a generator), against THIS loaded config. A people
    /// piece is a recipe of kit forms that never sat in a species file, and they must meet the loader's rules -
    /// a subtract part names the part it carves (fact 71), a join carries its k - or the mesher would draw what
    /// the loader would have refused. A part with any problem throws <see cref="FormatException"/> naming every
    /// problem, as <see cref="PatchPart"/> does: a part has no InvalidReason slot, and a silently skipped part
    /// would draw a piece with a hole where the form should be. Unknown keys are notices in
    /// <paramref name="notices"/>.
    /// </summary>
    public PartSpec ParsePart(JsonObject part, string path, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(notices);
        var loader = new Loader(this);
        return loader.ParseOnePart(part, path ?? "", notices);
    }

    // ---- metadata --------------------------------------------------------------------------------------

    /// <summary>The "metadata" object every body file carries (spec 2.3). Documentation, parsed so it is
    /// consumed rather than reported as unknown.</summary>
    public sealed class MetadataBlock
    {
        public string Version = "", Purpose = "", Degrade = "", Strict = "", Units = "";
    }

    // ---- mesher ----------------------------------------------------------------------------------------

    /// <summary>mesher (spec 2.4, 3). AO distances and the LOD2 drop radius are in plan units.</summary>
    public sealed class MesherBlock
    {
        public int[] GridLod = [];                 // [LOD0, LOD1, LOD2] grid resolution
        public int[] GridFallback = [];            // tried in order while LOD0 exceeds its vertex budget
        public VertBudgetParams VertBudget = new();
        public float DetailMinCells;
        public int NewtonSteps;
        public float NewtonMaxCell;
        public float Sentinel;
        public AoParams Ao = new();
        public FilletParams Fillet = new();
        public float CullInsideMass;
        public float RegionSoftCells;
        public float RegionSoftParam;              // the soft width for s, v and cos intervals
        public RingVertsParams RingVerts = new();
        public float Lod1RingScale;
        public float Lod2DropRadiusRef;
        public float SkinBlendS;                   // half-width, in s, of the joint split band
    }

    /// <summary>mesher.vertBudget. Boss means VS ≥ 3.</summary>
    public sealed class VertBudgetParams { public int Lod0, Lod0Boss, Lod1, Lod2; }

    /// <summary>mesher.ao (spec 3.7).</summary>
    public sealed class AoParams { public int Taps; public float H0, HSpan, Decay, Gain, Strength; }

    /// <summary>mesher.fillet (spec 3.5).</summary>
    public sealed class FilletParams { public float NormalLean, MinCells; }

    /// <summary>mesher.ringVerts (spec 3.5).</summary>
    public sealed class RingVertsParams { public int Min, Max; }

    // ---- shading ---------------------------------------------------------------------------------------

    /// <summary>shading (spec 2.4, 3.8, 5.12).</summary>
    public sealed class ShadingBlock
    {
        /// <summary>The class values each swatch starts from; a palette entry overrides them key by key.</summary>
        public Dictionary<MatClass, MaterialParams> Materials = new();
        public float EmitMax, RimBase, RimDark, RimTint, DarkLuma;
        public float[] TierGlow = [];              // indexed by tier − 1
        public float ThinPx, ThinRadiusMax;
        public Color TelegraphLean;                // sRGB as authored, alpha 1; srgb2lin at use (5.12)
        public Color CorpseGrey;                   // sRGB as authored, alpha 1
        public float LeanMinSaturation;            // the one lean predicate's threshold (BodyResolver.Leans)
        public LedgerParams Ledger = new();
    }

    /// <summary>shading.materials.&lt;class&gt;.</summary>
    public sealed class MaterialParams { public float Rough, Spec, Metal, Back; }

    /// <summary>shading.ledger: the tint-ledger weights of spec 5.12.</summary>
    public sealed class LedgerParams { public float Telegraph, Status, Corpse, RecoveryDesat; }

    // ---- animation -------------------------------------------------------------------------------------

    /// <summary>animation (spec 2.4, 5). Angles in degrees; times in seconds unless the name says Ms.</summary>
    public sealed class AnimationBlock
    {
        public TurnParams Turn = new();
        public HeadingParams Heading = new();
        public float SlopeTiltMaxDeg, SlopeTiltGain;
        public LodParams Lod = new();
        /// <summary>gaits: one table per kind (JSON keys quad, multipod6, multipod8, biped, hop, slither, hover).</summary>
        public Dictionary<GaitKind, GaitTable> Gaits = new();
        public FeetParams Feet = new();
        /// <summary>idle: one row per verb (spec 5.4a); a verb reads only its own keys.</summary>
        public Dictionary<IdleVerb, IdleParams> Idle = new();
        /// <summary>coilDepth, keyed by the ForceProfile band the rig already decided (D12).</summary>
        public Dictionary<WindupBand, float> CoilDepth = new();
        public HitParams Hit = new();
        public DeathParams Death = new();
        /// <summary>deathVerbs: one row per verb (spec 5.10); DissolveAt / DissolveSec replace the global hold and dissolve.</summary>
        public Dictionary<DeathVerb, DeathVerbParams> DeathVerbs = new();
        public SpawnParams Spawn = new();
        public StatusParams Status = new();
        public FleeParams Flee = new();
        /// <summary>limits: per role, one entry per chain joint; the last entry repeats (spec 2.4).</summary>
        public Dictionary<BoneRole, JointLimit[]> Limits = new();
        /// <summary>Binds the LIVE scale channels only (D6).</summary>
        public (float Lo, float Hi) ScaleClamp;
        public (float Lo, float Hi) LungeTiles;
        public float LungeVS;
        public float CoilMinWindupMs;
        public float RecoveryOvershootDegPerLag;
    }

    /// <summary>animation.turn (spec 5.5).</summary>
    public sealed class TurnParams { public float DegPerSec, MinDegPerSec, WindupLockAt; }

    /// <summary>animation.heading (spec 5.4).</summary>
    public sealed class HeadingParams { public float Tau, MoveFrac; }

    /// <summary>animation.lod (spec 8).</summary>
    public sealed class LodParams
    {
        public float A0Tiles, BossScale, A1Tiles, A2Tiles, Hysteresis;
        public int A1Every, A2Every;
    }

    /// <summary>
    /// One gait table (animation.gaits.&lt;kind&gt;) or a species row's "gait" override (spec 2.5). Every
    /// field is nullable because the tables are heterogeneous (hop has no stride, quad has no wave) and
    /// because an override replaces key by key: null means "this table does not have the key" or "the row
    /// does not override it". <see cref="Kind"/> is read only from a species row's "gait" object.
    /// Hop's squash and stretch are (y, xz) scale pairs (spec 5.6).
    /// </summary>
    public sealed class GaitTable
    {
        public GaitKind? Kind;
        public float? Stride, Duty, Lift, TrotStride, TrotDuty, WalkBelow, TrotAbove, Wave, ArmSwingDeg, PelvisRollDeg,
                      Every, Height, Wavelength, AmplitudeDeg, LeanDegPerUnit, LeanMaxDeg, DangleDeg;
        public (float Y, float XZ)? Squash, Stretch;
        public Dictionary<string, float>? Phases, TrotPhases;   // keyed by leg bone id
    }

    /// <summary>animation.feet (spec 5.1, 5.6). stepErr and settleErr are fractions of stride·Unit; strainMax
    /// and stanceStrain are fractions of a leg's extension slack; crouchMax and crouchStep of leg length.</summary>
    public sealed class FeetParams
    {
        public float SettleSec, SettleStepSec, PelvisDropMax, PelvisRiseMax, PelvisGain, ResetJump, StepErr, SettleErr,
                     StrainMax, StanceStrain, CrouchMax, CrouchStep;
        public int SwingMinTicks;
        public float CatchUpLift, SkidTiltDeg;
    }

    /// <summary>
    /// One animation.idle row. The rows are heterogeneous, so this is the union of their keys and a verb
    /// reads only its own (spec 2.4): Breathe {SpinePitchDeg, Hz, BreathScale, TailSwayDeg, TailHz},
    /// Pulse {Scale, Hz}, Twitch {Deg, EverySec, Chance, FlickFrac}, CorePulse {Emit, Hz}, Sway {RollDeg, Hz},
    /// HoverBob {Amp, Hz}, Writhe {Deg, Hz}, WeightShift {Shift, Hz}, Wobble {YawDeg, Hz}. The loader is what
    /// rejects a key that does not belong to its verb.
    /// </summary>
    public sealed class IdleParams
    {
        public float Hz, SpinePitchDeg, BreathScale, TailSwayDeg, TailHz, Scale, Deg, EverySec, Chance, FlickFrac,
                     Emit, RollDeg, Amp, Shift, YawDeg;
    }

    /// <summary>animation.hit (spec 5.8). Squash pairs are (along the hit axis, across it).</summary>
    public sealed class HitParams
    {
        public float FlashMs, CritFlashMs, InSec, OutSec;
        public (float Along, float Across) Squash, CritSquash;
        public (float Lo, float Hi) OffsetVS;
        public float OffsetInSec, OffsetOutSec, StingMs, CritStingMs, DotFlashMs, ShiverDeg, ShiverHz, ShiverSec, FlinchDeg;
    }

    /// <summary>animation.death (spec 5.10).</summary>
    public sealed class DeathParams
    {
        public float FallSec, GreySec, HoldSec, DissolveSec;
        public int SupportSamples;
    }

    /// <summary>
    /// One animation.deathVerbs row: the union of the rows' keys (spec 2.4). Sec is every verb's fall time.
    /// DissolveAt and DissolveSec are nullable because only some verbs set them, and when set they REPLACE
    /// death.holdSec and death.dissolveSec for that verb. Sink and Rise are ·refDim·Unit.
    /// </summary>
    public sealed class DeathVerbParams
    {
        public float Sec, Deg, KneeDeg, NeckDeg, Y, XZ, RollDeg, PitchDeg, Sink, SpinePitchDeg, Rise, TendrilPitchDeg, ToppleDeg;
        public float? DissolveAt, DissolveSec;
    }

    /// <summary>animation.spawn (spec 5.10).</summary>
    public sealed class SpawnParams { public float MaterializeSec, RiseRef; }

    /// <summary>animation.status (spec 5.9).</summary>
    public sealed class StatusParams { public float InvisibleGhost, PhasedGhost, StunDroopDeg; }

    /// <summary>animation.flee (spec 5.9).</summary>
    public sealed class FleeParams { public float TiltDeg, HeadDeg, TailDeg; }

    // ---- strike styles and verbs ------------------------------------------------------------------------

    /// <summary>
    /// A strikeStyles row or a verbs entry (spec 2.4, 5.7.1). Null means the style does not define the key
    /// (or the verb does not list it) - which is exactly what the merge needs to know, and why this is not a
    /// set of plain floats. LandSquash is Stomp's (y, xz) landing scale.
    ///
    /// The key table below is the ONE mapping between JSON key names and fields: the loader parses through
    /// it, the solver merges through it (<see cref="MergedWith"/>), and VerbKeysBelongToTheirStyle checks
    /// through it. Three hand-written copies of 25 names would be the named failure three times over.
    /// </summary>
    public sealed class StrikeParams
    {
        public float? ReachCocked, ReachStruck, Raise, CoilPull, Lean, JawOpenDeg, Gap, CurlDeg, UpDeg, DipDeg, Clearance,
                      LagDeg, Lift, PitchDeg, LandSec, Drop, LeanBackDeg, ThrustDeg, ArmSpreadDeg, EmitPulse, XZ, Y, CoilXZ, CoilY;
        public (float Y, float XZ)? LandSquash;

        private static readonly (string Key, Func<StrikeParams, bool> Has, Action<StrikeParams, StrikeParams> Copy)[] Table =
        {
            ("reachCocked", p => p.ReachCocked.HasValue, (d, s) => d.ReachCocked = s.ReachCocked),
            ("reachStruck", p => p.ReachStruck.HasValue, (d, s) => d.ReachStruck = s.ReachStruck),
            ("raise", p => p.Raise.HasValue, (d, s) => d.Raise = s.Raise),
            ("coilPull", p => p.CoilPull.HasValue, (d, s) => d.CoilPull = s.CoilPull),
            ("lean", p => p.Lean.HasValue, (d, s) => d.Lean = s.Lean),
            ("jawOpenDeg", p => p.JawOpenDeg.HasValue, (d, s) => d.JawOpenDeg = s.JawOpenDeg),
            ("gap", p => p.Gap.HasValue, (d, s) => d.Gap = s.Gap),
            ("curlDeg", p => p.CurlDeg.HasValue, (d, s) => d.CurlDeg = s.CurlDeg),
            ("upDeg", p => p.UpDeg.HasValue, (d, s) => d.UpDeg = s.UpDeg),
            ("dipDeg", p => p.DipDeg.HasValue, (d, s) => d.DipDeg = s.DipDeg),
            ("clearance", p => p.Clearance.HasValue, (d, s) => d.Clearance = s.Clearance),
            ("lagDeg", p => p.LagDeg.HasValue, (d, s) => d.LagDeg = s.LagDeg),
            ("lift", p => p.Lift.HasValue, (d, s) => d.Lift = s.Lift),
            ("pitchDeg", p => p.PitchDeg.HasValue, (d, s) => d.PitchDeg = s.PitchDeg),
            ("landSquash", p => p.LandSquash.HasValue, (d, s) => d.LandSquash = s.LandSquash),
            ("landSec", p => p.LandSec.HasValue, (d, s) => d.LandSec = s.LandSec),
            ("drop", p => p.Drop.HasValue, (d, s) => d.Drop = s.Drop),
            ("leanBackDeg", p => p.LeanBackDeg.HasValue, (d, s) => d.LeanBackDeg = s.LeanBackDeg),
            ("thrustDeg", p => p.ThrustDeg.HasValue, (d, s) => d.ThrustDeg = s.ThrustDeg),
            ("armSpreadDeg", p => p.ArmSpreadDeg.HasValue, (d, s) => d.ArmSpreadDeg = s.ArmSpreadDeg),
            ("emitPulse", p => p.EmitPulse.HasValue, (d, s) => d.EmitPulse = s.EmitPulse),
            ("xz", p => p.XZ.HasValue, (d, s) => d.XZ = s.XZ),
            ("y", p => p.Y.HasValue, (d, s) => d.Y = s.Y),
            ("coilXZ", p => p.CoilXZ.HasValue, (d, s) => d.CoilXZ = s.CoilXZ),
            ("coilY", p => p.CoilY.HasValue, (d, s) => d.CoilY = s.CoilY),
        };

        /// <summary>Every key a strike style or verb may name, as the JSON spells it, in table order.</summary>
        public static IReadOnlyList<string> Keys { get; } = Array.AsReadOnly(Table.Select(t => t.Key).ToArray());

        /// <summary>True when this row sets <paramref name="key"/> (a JSON key name). An unknown key is false.</summary>
        public bool Defines(string key)
        {
            foreach (var t in Table)
                if (t.Key == key) return t.Has(this);
            return false;
        }

        /// <summary>The JSON names of the keys this row sets, in table order.</summary>
        public IEnumerable<string> DefinedKeys() => Table.Where(t => t.Has(this)).Select(t => t.Key).ToArray();

        /// <summary>
        /// Spec 5.7.1's merge: a copy of this style row in which every key <paramref name="verb"/> lists AND
        /// this style defines takes the verb's value. A key the verb lists but this style does not define is
        /// ignored and appended to <paramref name="ignored"/> (BODY_DUMP's ignoredVerbKeys) - never silently
        /// dropped and never added. A null verb (no plan: defaultStrike or the MISS body) is the style alone.
        /// </summary>
        public StrikeParams MergedWith(StrikeParams? verb, ICollection<string> ignored)
        {
            ArgumentNullException.ThrowIfNull(ignored);
            var merged = new StrikeParams();
            foreach (var t in Table) t.Copy(merged, this);
            if (verb is null) return merged;
            foreach (var t in Table)
            {
                if (!t.Has(verb)) continue;
                if (t.Has(this)) t.Copy(merged, verb);
                else ignored.Add(t.Key);
            }
            return merged;
        }
    }

    // ---- caps and tier modulation -----------------------------------------------------------------------

    /// <summary>caps (spec 2.4, D23): skirtHurtbox is applied at resolve time; apexVS and reachHurtbox are
    /// measured by the mesher and only reported.</summary>
    public sealed class CapsBlock { public float ApexVS, ReachHurtbox, SkirtHurtbox; }

    /// <summary>tierModulation (spec 2.4, 4.1). Archetype is keyed by Recipe.Archetype
    /// ("structure", "deliberate", "pressure", "volatile").</summary>
    public sealed class TierModulationBlock
    {
        public float LimbThicknessPerTier, HeadRatioPerTier, StanceWidthPerTier;
        public Dictionary<string, ArchetypeParams> Archetype = new(StringComparer.Ordinal);
        public float CountPerTier;
    }

    /// <summary>tierModulation.archetype.&lt;a&gt;: the scatter tilt jitter range in degrees (spec 3.6).</summary>
    public sealed class ArchetypeParams { public (float Lo, float Hi) RotJitterDeg; }

    // ---- authored bones, parts and generators ---------------------------------------------------------

    /// <summary>
    /// An authored bone (spec 2.4 "Bone ... JSON"): the recipe record plus the one key a recipe no longer
    /// carries, <c>mirror</c>. The loader fills the optional keys' defaults into <see cref="Def"/> (joints:
    /// every control index but the last; frame: sagittal for Spine/Neck/Head/Jaw/Tail/Core roles, else rmf;
    /// ref: (1,0,0)); an in-memory bone states them. In a module, Parent may be "@anchor".
    /// </summary>
    public sealed class BoneSpec
    {
        public required BoneDef Def;
        public bool Mirror;
    }

    /// <summary>
    /// A point on a bone's spline (the "{bone, s, off}" form): the point at arc-length fraction S of
    /// <paramref name="Bone"/>, plus Off, plan units. Blob centres in plan defaults use it (spec 2.4).
    /// </summary>
    public sealed record BonePoint(string Bone, float S, Vector3 Off);

    /// <summary>
    /// One entry of a "parts" list: a part of one of the five kinds or a generator (spec 2.4, App. A). The
    /// runtime type is the kind. Swatch is a row key, or a role name in a plan default or module (the
    /// resolver stores roles as "role:&lt;name&gt;"). Rides is a joint id, "root", "@anchor" in a module, or
    /// "nearest" on a clump. Rotations are authored Euler degrees (<see cref="BodyRules.EulerDegrees"/>).
    /// </summary>
    public abstract class PartSpec
    {
        public string Id = "";
        public string Swatch = "";
        public string? Rides;
        public string? JoinPart;                   // join {part, k}
        public float JoinK;
        public Fuse Fuse = Fuse.Auto;
        public PartOp Op = PartOp.Union;
        public List<RegionRule> Regions = new();
        public bool Mirror;
        public float Sway;
        public bool Lod2;                          // C# KeepLod2 on the recipe record
        public bool Skirt;
        public string? Module;                     // provenance tag (spec 2.4, 2.10)
        /// <summary>ADDED BY THE PEOPLE BUILD (D175; F2c): JSON <c>lods</c>, the levels the part is meshed at, already in
        /// canonical form (<see cref="BodyRules.NormalizeLevels"/>); null when absent (every level). No shipped body file
        /// writes it; the detail builder and the piece builder do.</summary>
        public string? Lods;
    }

    /// <summary>A loft: <see cref="Bone"/> plus <see cref="Span"/>, or its own <see cref="Ctrl"/> plus Rides.
    /// A null Frame means "the bone's frame, else rmf" (App. A), which only the resolver can know.</summary>
    public sealed class LoftSpec : PartSpec
    {
        public string? Bone;
        public (float T0, float T1) Span = (0f, 1f);
        public Vector3[]? Ctrl;
        public ProfileKey[] Prof = [];
        public SagKey[] Sag = [];
        public CapKind CapStart = CapKind.Round, CapEnd = CapKind.Round;
        public float SuperN = 2f;
        public float Flare;
        public FrameMode? Frame;
        public Vector3? Ref;
        /// <summary>ADDED BY THE PEOPLE BUILD (D174; F2c): JSON <c>thetaT</c>, <c>[[s, [[deg, dt], ...]], ...]</c>, the
        /// theta-keyed thickness of the loft's sections (see <see cref="ThetaSection"/>); null when absent.</summary>
        public ThetaSection[]? ThetaT;
    }

    /// <summary>A superellipsoid. <see cref="CenterOn"/>, when set, replaces <see cref="Center"/> (the
    /// "{bone, s, off}" centre form).</summary>
    public sealed class BlobSpec : PartSpec
    {
        public Vector3 Center;
        public BonePoint? CenterOn;
        public Vector3 Radii;
        public float E = 2f;
        public Vector3 Rot;                        // Euler degrees
    }

    /// <summary>A rounded, tapered box.</summary>
    public sealed class SlabSpec : PartSpec
    {
        public Vector3 Center;
        public Vector3 Half;
        public float Bevel = 0.02f;
        public float Taper;
        public Vector3 Rot;                        // Euler degrees
        /// <summary>PLAN row H5 (request H5-1): JSON <c>profile</c>, the edge profile, a word of
        /// <see cref="BodyGeometry.SlabProfileWords"/>; null (the key absent, or the default "round" spelled out) is
        /// today's rounded box. See <see cref="SlabDef.Profile"/>.</summary>
        public string? Profile;
    }

    /// <summary>An n-gon prism with optional pyramid tips (JSON tip [top, bottom]).</summary>
    public sealed class FacetSpec : PartSpec
    {
        public Vector3 Center;
        public Vector3 Rot;                        // Euler degrees
        public int Sides = 8;
        public float Radius;
        public float HalfDepth = 0.02f;
        public float TipTop, TipBottom;
        public float Jitter;
    }

    /// <summary>A two-layer sheet between spars (JSON scallop [count, depth]).</summary>
    public sealed class MembraneSpec : PartSpec
    {
        public Vector3[][] Spars = [];
        public float Thickness;
        public int ScallopCount;
        public float ScallopDepth;
        public float Sag;
    }

    /// <summary>
    /// A generator (JSON "gen"). Count is (n, n) for an int, else the authored [lo, hi], picked by
    /// <c>StableSeed($"{EnemyId}:{genId}:count")</c>; tier modulation and a module's {id, count} act on it in
    /// the resolver, which hands BodyGeometry.Expand the final integer. Tines have no count: one tine per
    /// <see cref="TinesSpec.At"/> value, and Count stays (0, 0).
    /// </summary>
    public abstract class GenSpec : PartSpec
    {
        public abstract BodyGenKind Gen { get; }
        public (int Lo, int Hi) Count;
    }

    /// <summary>
    /// A clump (spec 3.6). Len is (a, a) for one length, else the ramp from a at u = 0 to b at u = 1 along the
    /// anchor polyline, never a random pick. A null DirTo is "= dir". <see cref="AnchorFromModule"/> is the
    /// string anchor "@anchor": the resolved module polyline replaces <see cref="Anchor"/>.
    /// </summary>
    public sealed class ClumpSpec : GenSpec
    {
        public override BodyGenKind Gen => BodyGenKind.Clump;
        public Vector3[] Anchor = [];
        public bool AnchorFromModule;
        public float Lateral;
        public Vector3 Dir;
        public Vector3? DirTo;
        public float FanZ;
        public float SpreadDeg;
        public (float A, float B) Len;
        public float Bump, Falloff;
        public float Radius;
        public float Flat = 0.6f;
        public float Sag = 0.15f;
        public Vector3 Ref = new(0f, 1f, 0f);
        public string? Host;
    }

    /// <summary>
    /// A radial ring (spec 3.6). A null Arc is the full circle. LenJitter is [lo, hi] against the template's
    /// nominal length L (compact <c>lenJit=[lo,hi]/L</c>); the JSON carries only [lo, hi] (App. A), so L is
    /// derived by BodyGeometry, not authored. The one shipped use, entity_primordial's crown
    /// (<c>lenJit=[.50,.64]/.58</c>), has L = 0.58 = the control-polygon length of its template Tendril bone
    /// (0.156 + 0.200 + 0.228 = 0.584), which is the check value for W1b's derivation. Axis defaults to +Y:
    /// the storm_titan cloud rings omit it, and Appendix A states no default (reported as spec errata by W1.0).
    /// </summary>
    public sealed class RadialSpec : GenSpec
    {
        public override BodyGenKind Gen => BodyGenKind.Radial;
        public Vector3 Center;
        public Vector3 Axis = new(0f, 1f, 0f);
        public float Radius;
        public float Y;
        public (float A0, float A1)? Arc;
        public float Jitter, SizeJitter;
        public (float Lo, float Hi)? LenJitter;
        public GenTemplate Template = new();
        public (string Name, float K)? Group;      // grp=name:k (recipe JoinGroups)
    }

    /// <summary>A scatter over a host's surface (spec 3.6). Where holds the host-local predicates.</summary>
    public sealed class ScatterSpec : GenSpec
    {
        public override BodyGenKind Gen => BodyGenKind.Scatter;
        public string Host = "";
        public RegionWhen? Where;
        public GenTemplate Template = new();
        public (float Lo, float Hi) Size = (1f, 1f);
        public (float Lo, float Hi) Sink = (0f, 0f);
    }

    /// <summary>
    /// Tines along a host loft (spec 3.6): one tine per At value (the host loft's own s), Radius from r0 at the
    /// base to r1 at the tip. Len holds one value per tine, or fewer values read as a ramp over the tine index
    /// (inferno_drake's ridge, spec 2.9, writes 6 tines with len=[.03,.02]); W1b states the rule. Appendix A's
    /// tines keys have no count, so the list form is the only form: spec 2.8's spines.back summary
    /// "at [.15..0.85 x6-9]" has no JSON spelling in the frozen keys, and W5a authors it as an explicit At list
    /// (reported as spec errata by the W1.0 review).
    /// </summary>
    public sealed class TinesSpec : GenSpec
    {
        public override BodyGenKind Gen => BodyGenKind.Tines;
        public string Host = "";
        public float[] At = [];
        public Vector3 Side;
        public float[] Len = [];
        public (float R0, float R1) Radius;
    }

    /// <summary>
    /// A generator's template, in the generator's local frame. A scatter template is a single part; a radial
    /// template may carry bones and the parts that follow them (spec 2.9 "T{B Tendril ... ; L b=&lt;bone&gt;}").
    /// JSON may give either one part object or {bones, parts}; both parse to this.
    /// </summary>
    public sealed class GenTemplate
    {
        public List<BoneSpec> Bones = new();
        public List<PartSpec> Parts = new();
    }

    /// <summary>
    /// A "set" block (spec 2.5): per bone or part id, a JSON object merged field by field onto the base
    /// body's bone or part. Kept as JSON because a merge needs to know WHICH keys were written and the
    /// target's kind is known only at resolve time; <see cref="PatchBone"/> and <see cref="PatchPart"/> are
    /// the loader-owned parsers that apply it.
    /// </summary>
    public sealed class SetBlock
    {
        public Dictionary<string, JsonObject> Bones = new(StringComparer.Ordinal);
        public Dictionary<string, JsonObject> Parts = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// A socket binding as authored (spec 2.4): {joint, at} | {joint, off} | {joint, bone, s, off} |
    /// {joint, foot: true} | {bone, tip: true}. Exactly one form is set; the resolver turns it into a
    /// SocketBinding with a rest point in plan units.
    /// </summary>
    public sealed class SocketSpec
    {
        public string? Joint;
        public Vector3? At;
        public Vector3? Off;
        public string? Bone;
        public float? S;
        public bool Foot;
        public bool Tip;
    }

    /// <summary>A module reference: an id, or {id, count?, scale?} where count replaces the module's generator count
    /// range and scale is this reference's lever on the module's size (1 when absent; see
    /// <see cref="ModuleDef.PlanScale"/> for how it combines).</summary>
    public sealed record ModuleRef(string Id, (int Lo, int Hi)? Count = null, float Scale = 1f);

    /// <summary>A palette entry (spec 2.4): literal {hex, mat, ...} | alias {alias, value?} | element
    /// {element: true, fallback?, desat?, mat?, emit?}. In a module "palette" it is a partial edit of a
    /// role swatch (only the set fields change). Hex and Fallback are sRGB as authored; "_art" is skipped.</summary>
    public sealed class PaletteEntry
    {
        public Color? Hex;
        public MatClass? Mat;
        public float? Emit, Rough, Spec, Metal, Back;
        public string? Alias;
        public float? Value;
        public bool Element;
        public Color? Fallback;
        public float? Desat;
    }

    // ---- plans --------------------------------------------------------------------------------------

    /// <summary>
    /// plans.&lt;id&gt; (spec 2.4, 2.6). <see cref="InvalidReason"/> is set by the loader when the plan
    /// cannot be used (a missing required key, a roleMap that misses a key, required.roles unmet on the
    /// resolved default); a species or derived body that needs this plan is then a MISS with that reason.
    /// </summary>
    public sealed class PlanDef
    {
        public string Units = "";
        public float Fit;
        public GaitKind Gait;
        public IdleVerb Idle;
        public DeathVerb Death;
        public Dictionary<BoneRole, JointLimit[]> Limits = new();
        /// <summary>Stance id to its bones (biped); empty for a plan with one stance.</summary>
        public Dictionary<string, StanceDef> Stances = new(StringComparer.Ordinal);
        public PlanDefault Default = new();
        public Dictionary<string, float> ScaleBones = new(StringComparer.Ordinal);
        public List<ModuleRef> Modules = new();
        public List<string> Remove = new();
        public Dictionary<BodySocket, SocketSpec> Sockets = new();
        public RequiredSpec Required = new();
        public string? InvalidReason;
    }

    /// <summary>plans.&lt;id&gt;.stances.&lt;stance&gt;: its bones, and the per-role profile thickness multipliers.</summary>
    public sealed class StanceDef
    {
        public List<BoneSpec> Bones = new();
        public Dictionary<BoneRole, float> Thickness = new();
    }

    /// <summary>
    /// A plan's default body (spec 2.4): either a copy {from, keep, roleMap, dropBones, addBones, addParts},
    /// when <see cref="From"/> is set, or explicit {bones, parts}. RoleMap maps the source row's swatch keys
    /// to roles and is required on the copy form.
    /// </summary>
    public sealed class PlanDefault
    {
        public string? From;
        public List<string> Keep = new();
        public Dictionary<string, string> RoleMap = new(StringComparer.Ordinal);
        public List<string> DropBones = new();
        public List<BoneSpec> AddBones = new();
        public List<PartSpec> AddParts = new();
        public List<BoneSpec> Bones = new();
        public List<PartSpec> Parts = new();
    }

    /// <summary>plans.&lt;id&gt;.required: Roles is a multiset checked once on the plan default at load;
    /// Sockets is checked on every route at spec 2.10 step 6.</summary>
    public sealed class RequiredSpec
    {
        public List<BoneRole> Roles = new();
        public List<BodySocket> Sockets = new();
    }

    // ---- modules ------------------------------------------------------------------------------------

    /// <summary>modules.&lt;id&gt; (spec 2.4, 2.8). Coordinates in Bones and Parts are relative to the anchor point.</summary>
    public sealed class ModuleDef
    {
        public List<string> Plans = new();
        public List<BoneRole> Requires = new();
        public ModuleAnchor Anchor = new();
        public List<BoneSpec> Bones = new();
        public List<PartSpec> Parts = new();
        /// <summary>Role name to a partial swatch edit; it changes "role:&lt;name&gt;" swatches only (D38).</summary>
        public Dictionary<string, PaletteEntry> Palette = new(StringComparer.Ordinal);
        public Dictionary<BodySocket, SocketSpec> Sockets = new();
        public Dictionary<string, float> ScaleBones = new(StringComparer.Ordinal);
        public List<string> Remove = new();
        public SetBlock Set = new();
        /// <summary>
        /// planScale: plan id to a positive factor, the module's size lever on that plan (owner, review
        /// flg-module-scale, 2026-10-01: "we should have scaling levers as part of the modular design, so we should
        /// always be able to scale them down if necessary"). WHY a per-plan lever: a module is authored once, in plan
        /// units, for every plan that lists it (2.8), and the plans' heads and bodies differ about 4x (a quadruped
        /// skull 0.23 BL, a biped head 0.10 H), so horns.swept sized to clear a dragon skull is two to three heads
        /// tall on a biped; the lever shrinks it there without touching the plans it fits. A reference to the module
        /// (a row's or plan's modules entry {id, scale}, a category ladder entry {id, scale}, an ability
        /// {module, scale}) may carry its own lever; the module is applied at planScale[plan] x the reference's
        /// scale, 1 when either is absent, so a module no lever names is applied exactly as before. The factor
        /// scales the module's own geometry about the point it hangs from - its anchor's bone, socket or ground point
        /// - including the anchor's off (a lifted horn comes down with it), its bones, its parts' points and sizes and
        /// its sockets; an element a generator places on a host surface or along an anchor polyline keeps its place
        /// and scales about its own root, so a smaller stud stays on the torso. A module with no anchor point
        /// (anchor "none", or a polyline) scales its parts about their own roots, and a lever on one that carries
        /// bones or sockets is a MISS (nothing to scale them about). Edits that act on the body (scaleBones, set,
        /// remove, palette) are not geometry of the module and do not scale.
        /// </summary>
        public Dictionary<string, float> PlanScale = new(StringComparer.Ordinal);
        public string? InvalidReason;
    }

    /// <summary>
    /// A module anchor (spec 2.4): {bone, s, off} | {bone, ctrl, off} | {socket, off} | {ground: true, off} |
    /// {polyline: [point anchors]} | "none" (<see cref="None"/>: an edit-only module). Bone names a role or a
    /// bone id; a role means the first bone of that role in resolved order (the .R one for mirrored roles).
    /// </summary>
    public sealed class ModuleAnchor
    {
        public bool None;
        public string? Bone;
        public float? S;
        public int? Ctrl;
        public BodySocket? Socket;
        public bool Ground;
        public Vector3 Off;
        public List<ModuleAnchor>? Polyline;
    }

    // ---- categories and families --------------------------------------------------------------------

    /// <summary>categories.&lt;id&gt; (spec 2.4, 2.7). Ladder is keyed by tier 1..4 and applied cumulatively.</summary>
    public sealed class CategoryDef
    {
        public string Plan = "";
        public string Stance = "";
        public CategoryArchetype Archetype = new();
        public IdleVerb Idle;
        public DeathVerb Death;
        /// <summary>All 12 roles (<see cref="PaletteRoles"/>), each in exactly one of the three entry forms.</summary>
        public Dictionary<string, PaletteEntry> Palette = new(StringComparer.Ordinal);
        public Dictionary<int, List<string>> Ladder = new();
        /// <summary>The scale lever a ladder entry carries ({id, scale} in a rung), by module id (one value per module
        /// across the four rungs); a plain id has none (1). See <see cref="ModuleDef.PlanScale"/>.</summary>
        public Dictionary<string, float> LadderScale = new(StringComparer.Ordinal);
        public StrikeDefault DefaultStrike = new();
        public string? InvalidReason;
    }

    /// <summary>A category's archetype: a fixed name, or the element form {element: true, fallback}, which
    /// takes the leaning element row's archetype and else Fallback (spec 2.10 step 6).</summary>
    public sealed class CategoryArchetype
    {
        public string? Name;
        public bool Element;
        public string? Fallback;
    }

    /// <summary>categories.&lt;id&gt;.defaultStrike: the strike when there is no rig plan (spec 5.7.1).</summary>
    public sealed class StrikeDefault
    {
        public BodySocket[] Prefs = [];
        public StrikeStyle Style;
    }

    /// <summary>families.&lt;id&gt; (spec 2.4, 2.10 step 2).</summary>
    public sealed class FamilyDef
    {
        public List<string> Categories = new();
        public List<string> Nouns = new();
        public List<FamilyMember> Members = new();
        public string? InvalidReason;
    }

    /// <summary>A family template candidate: a species row id and that enemy definition's Tier.</summary>
    public sealed record FamilyMember(string Row, long Tier);

    // ---- lexicon ------------------------------------------------------------------------------------

    /// <summary>
    /// lexicon (spec 2.4, 2.10 steps 3 and 5). ModuleNouns is normalised: the plain form "noun": "module" is
    /// stored as { "*": "module" }, so the resolver has one lookup (the plan's entry, else "*").
    /// </summary>
    public sealed class LexiconBlock
    {
        public PlanVotesParams PlanVotes = new();
        public List<string> PlanPrecedence = new();
        public Dictionary<string, List<PlanNoun>> PlanNouns = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, string>> ModuleNouns = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, string?>> VirtualModules = new(StringComparer.Ordinal);
        public Dictionary<string, string> ElementShapes = new(StringComparer.Ordinal);
        public Dictionary<string, Color> ColourWords = new(StringComparer.Ordinal);   // sRGB as authored
        public NegationParams Negation = new();
    }

    /// <summary>lexicon.planVotes: the step-3 vote weights (the narrative never votes).</summary>
    public sealed class PlanVotesParams { public float Name, Id, Tag; }

    /// <summary>A plan noun: plain, or {noun, modules?, note?} (modules added at step 5b, note printed).</summary>
    public sealed class PlanNoun
    {
        public string Noun = "";
        public List<string> Modules = new();
        public string? Note;
    }

    /// <summary>lexicon.negation: a token &lt;noun&gt;&lt;suffix&gt;, or a phrase word followed by a noun.</summary>
    public sealed class NegationParams
    {
        public string Suffix = "";
        public List<string> Phrases = new();
    }

    // ---- species rows -------------------------------------------------------------------------------

    /// <summary>
    /// species.&lt;EnemyId&gt; (spec 2.5, App. A). Null means "not authored: the plan decides". Bones and
    /// Parts present REPLACE the plan default wholesale. Review and BodySwatch are required on every row.
    /// SourceFile is filled by the loader (duplicate ids across files name both). Add holds parts; spec 2.5
    /// gives "add" no bone form.
    /// </summary>
    public sealed class SpeciesRow
    {
        public string? Plan, Stance, Units;
        public float? Fit;
        public IdleVerb? Idle;
        public DeathVerb? Death;
        public float? Rim;
        public string BodySwatch = "";
        public ReviewSpec? Review;
        public Dictionary<string, PaletteEntry> Palette = new(StringComparer.Ordinal);
        public List<BoneSpec>? Bones;
        public List<PartSpec>? Parts;
        public SetBlock Set = new();
        public List<PartSpec> Add = new();
        public List<string> Remove = new();
        public List<ModuleRef> Modules = new();
        public Dictionary<BodySocket, SocketSpec> Sockets = new();
        public GaitTable? Gait;
        public string SourceFile = "";
        public string? InvalidReason;
    }

    /// <summary>A species row's review block: the features BodyLab's agent review checks, and the art's own framing.</summary>
    public sealed class ReviewSpec
    {
        public List<string> Features = new();
        public ReviewCamera Camera = new();
    }

    /// <summary>review.camera, degrees.</summary>
    public sealed class ReviewCamera { public float Az, Pitch, Fov; }

    // ==== the loader (W1a, spec 2.3 and 2.4) =============================================================
    //
    // Three severities, and which one a problem gets is the whole contract:
    //   * an untaken key (not starting with '_') is a NOTICE naming its path (spec 2.3);
    //   * inside an ENTRY (plans.<id>, modules.<id>, categories.<id>, families.<id>, species.<id>) a missing
    //     required key, a malformed value or a failed validation marks that entry invalid - InvalidReason
    //     holds every problem found, the entry keeps its slot so a dependent species can MISS with that
    //     reason, and one "[body] invalid <kind> <id>: ..." notice reports it even if nothing ever uses it;
    //   * the global blocks (mesher, shading, animation, strikeStyles, verbs, caps, tierModulation, lexicon,
    //     abilities, metadata) have no invalid slot, so a malformed value there, or a missing key the spec
    //     marks R (lexicon), makes the config unusable: Cfg null and ONE warning (the D20 degrade). A global
    //     key the spec does not mark R but ships a value for is a notice when absent, because D20 forbids a
    //     built-in copy and the field would otherwise sit at a silent 0.
    // A malformed row is never dropped: it is either loaded, or loaded-and-invalid, or the whole config
    // degrades loudly. That is the failure class this project's audits keep finding (silent plausible defaults).

    private enum Need { Opt, Req, Exp }

    private enum Case { Lower, Pascal }

    private enum GVal { Num, Pair, Phases }

    /// <summary>Where a part or bone sits: in a module ("@anchor" defaults apply, spec 2.4) and/or inside a
    /// generator's template (no id, swatch, rides or centre of its own: the generator places it).</summary>
    private readonly record struct PartCtx(bool Module, bool Template);

    /// <summary>One error sink: an entry's, or the global one.</summary>
    private sealed class Entry
    {
        public readonly List<string> Errors = new();

        public bool Fail(string message)
        {
            Errors.Add(message);
            return false;
        }
    }

    /// <summary>
    /// A JSON object read with key-consumption tracking (spec 2.3 "Obj.Take"). <see cref="Done"/> reports
    /// every key nobody took; a key starting with '_' is documentation and is skipped.
    /// </summary>
    private sealed class Obj
    {
        private readonly Loader _loader;
        private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
        public readonly JsonObject Node;
        public readonly string Path;
        public readonly Entry E;

        public Obj(Loader loader, JsonObject node, string path, Entry e)
        {
            _loader = loader;
            Node = node;
            Path = path;
            E = e;
        }

        public string At(string key) => Path + "." + key;

        public JsonNode? Take(string key)
        {
            _taken.Add(key);
            return Node.TryGetPropertyValue(key, out var v) ? v : null;
        }

        /// <summary>True when the key carries a non-null value. Does not take it.</summary>
        public bool Present(string key) => Node.TryGetPropertyValue(key, out var v) && v is not null;

        public void Mark(string key) => _taken.Add(key);

        /// <summary>Takes every key without reading it: used once an entry is already invalid for a reason
        /// that makes its remaining keys unreadable (an unknown part kind), so they do not also pile up as
        /// "unknown key" notices that would bury the real reason.</summary>
        public void TakeAll()
        {
            foreach (var kv in Node) _taken.Add(kv.Key);
        }

        public IReadOnlyCollection<string> Taken => _taken;

        public void Done()
        {
            foreach (var kv in Node)
                if (!_taken.Contains(kv.Key) && !kv.Key.StartsWith('_'))
                    _loader.Notice($"[body] unknown key '{kv.Key}' in {Path}");
        }
    }

    /// <summary>An authored bone before its defaults are filled: every key is optional here, so the same
    /// reader serves a fresh bone (required keys checked after) and a "set" patch (absent keys keep the target's).</summary>
    private sealed class BoneDraft
    {
        public string? Id, Parent, Module;
        public BoneRole? Role;
        public int? ParentJoint;
        public Vector3[]? Ctrl;
        public int[]? Joints;
        public FrameMode? Frame;
        public Vector3? Ref, Foot;
        public JointLimit[]? Limits;
        public bool? Mirror;
        public float? ScaleLen;
    }

    private sealed class Loader
    {
        private const string BodiesFile = "creature-bodies.json";
        private const string SpeciesPrefix = "creature-species-";

        /// <summary>The plan units a species or plan may name (spec 2.1). "VS" is the MISS body's alone,
        /// and the MISS body is built in C# with no config (D19), so no row may claim it.</summary>
        private static readonly string[] UnitTokens = { "BL", "H", "D", "L" };

        /// <summary>The region predicate keys (App. A "when") and, the same tokens, the axes a gradient or band
        /// may run along (RegionWhen.Axis holds the authored token, API decision 12).</summary>
        private static readonly string[] WhenAxes = { "s", "v", "cos", "lx", "ly", "lz", "rYZ", "y", "ny", "absZ" };

        /// <summary>The one role whose MatClass is always Flame (spec 2.4 "flame always has material flame").</summary>
        private static readonly HashSet<string> FlameRoles = new(StringComparer.Ordinal) { "flame" };

        /// <summary>
        /// Every GaitTable field and the JSON key that writes it (spec 2.4 animation.gaits, 2.5 species "gait").
        /// Get returns the boxed value or null, so "has" and "clear" are one table rather than three switches.
        /// </summary>
        private static readonly (string Key, GVal Val, Func<GaitTable, object?> Get, Action<GaitTable, object?> Set)[] GaitKeyTable =
        {
            ("stride", GVal.Num, t => t.Stride, (t, v) => t.Stride = (float?)v),
            ("duty", GVal.Num, t => t.Duty, (t, v) => t.Duty = (float?)v),
            ("lift", GVal.Num, t => t.Lift, (t, v) => t.Lift = (float?)v),
            ("trotStride", GVal.Num, t => t.TrotStride, (t, v) => t.TrotStride = (float?)v),
            ("trotDuty", GVal.Num, t => t.TrotDuty, (t, v) => t.TrotDuty = (float?)v),
            ("walkBelow", GVal.Num, t => t.WalkBelow, (t, v) => t.WalkBelow = (float?)v),
            ("trotAbove", GVal.Num, t => t.TrotAbove, (t, v) => t.TrotAbove = (float?)v),
            ("wave", GVal.Num, t => t.Wave, (t, v) => t.Wave = (float?)v),
            ("armSwingDeg", GVal.Num, t => t.ArmSwingDeg, (t, v) => t.ArmSwingDeg = (float?)v),
            ("pelvisRollDeg", GVal.Num, t => t.PelvisRollDeg, (t, v) => t.PelvisRollDeg = (float?)v),
            ("every", GVal.Num, t => t.Every, (t, v) => t.Every = (float?)v),
            ("height", GVal.Num, t => t.Height, (t, v) => t.Height = (float?)v),
            ("wavelength", GVal.Num, t => t.Wavelength, (t, v) => t.Wavelength = (float?)v),
            ("amplitudeDeg", GVal.Num, t => t.AmplitudeDeg, (t, v) => t.AmplitudeDeg = (float?)v),
            ("leanDegPerUnit", GVal.Num, t => t.LeanDegPerUnit, (t, v) => t.LeanDegPerUnit = (float?)v),
            ("leanMaxDeg", GVal.Num, t => t.LeanMaxDeg, (t, v) => t.LeanMaxDeg = (float?)v),
            ("dangleDeg", GVal.Num, t => t.DangleDeg, (t, v) => t.DangleDeg = (float?)v),
            ("squash", GVal.Pair, t => t.Squash, (t, v) => t.Squash = ((float, float)?)v),
            ("stretch", GVal.Pair, t => t.Stretch, (t, v) => t.Stretch = ((float, float)?)v),
            ("phases", GVal.Phases, t => t.Phases, (t, v) => t.Phases = (Dictionary<string, float>?)v),
            ("trotPhases", GVal.Phases, t => t.TrotPhases, (t, v) => t.TrotPhases = (Dictionary<string, float>?)v),
        };

        /// <summary>
        /// The keys of each gait table as spec 2.4 ships it. The tables are heterogeneous (hop has no stride,
        /// quad has no wave), so a key of another kind's table is an unknown key here, and a species override
        /// may set only its own gait's keys (spec 2.5 "any key of that gait's animation.gaits table").
        /// </summary>
        private static readonly Dictionary<GaitKind, string[]> GaitTableKeys = new()
        {
            [GaitKind.Quad] = new[] { "stride", "duty", "lift", "trotStride", "trotDuty", "walkBelow", "trotAbove", "phases", "trotPhases" },
            [GaitKind.Multipod6] = new[] { "stride", "duty", "lift", "phases" },
            [GaitKind.Multipod8] = new[] { "stride", "duty", "lift", "wave" },
            [GaitKind.Biped] = new[] { "stride", "duty", "lift", "armSwingDeg", "pelvisRollDeg", "phases" },
            [GaitKind.Hop] = new[] { "every", "squash", "stretch", "height" },
            [GaitKind.Slither] = new[] { "wavelength", "amplitudeDeg" },
            [GaitKind.Hover] = new[] { "leanDegPerUnit", "leanMaxDeg", "dangleDeg" },
        };

        /// <summary>IdleParams is the union of the nine rows' keys; each verb reads only its own (spec 2.4,
        /// 5.4a), so the loader is what rejects a key that belongs to another verb.</summary>
        private static readonly Dictionary<string, Action<IdleParams, float>> IdleSetters = new(StringComparer.Ordinal)
        {
            ["hz"] = (p, v) => p.Hz = v, ["spinePitchDeg"] = (p, v) => p.SpinePitchDeg = v,
            ["breathScale"] = (p, v) => p.BreathScale = v, ["tailSwayDeg"] = (p, v) => p.TailSwayDeg = v,
            ["tailHz"] = (p, v) => p.TailHz = v, ["scale"] = (p, v) => p.Scale = v, ["deg"] = (p, v) => p.Deg = v,
            ["everySec"] = (p, v) => p.EverySec = v, ["chance"] = (p, v) => p.Chance = v, ["flickFrac"] = (p, v) => p.FlickFrac = v,
            ["emit"] = (p, v) => p.Emit = v, ["rollDeg"] = (p, v) => p.RollDeg = v, ["amp"] = (p, v) => p.Amp = v,
            ["shift"] = (p, v) => p.Shift = v, ["yawDeg"] = (p, v) => p.YawDeg = v,
        };

        private static readonly Dictionary<IdleVerb, string[]> IdleVerbKeys = new()
        {
            [IdleVerb.Breathe] = new[] { "spinePitchDeg", "hz", "breathScale", "tailSwayDeg", "tailHz" },
            [IdleVerb.Pulse] = new[] { "scale", "hz" },
            [IdleVerb.Twitch] = new[] { "deg", "everySec", "chance", "flickFrac" },
            [IdleVerb.CorePulse] = new[] { "emit", "hz" },
            [IdleVerb.Sway] = new[] { "rollDeg", "hz" },
            [IdleVerb.HoverBob] = new[] { "amp", "hz" },
            [IdleVerb.Writhe] = new[] { "deg", "hz" },
            [IdleVerb.WeightShift] = new[] { "shift", "hz" },
            [IdleVerb.Wobble] = new[] { "yawDeg", "hz" },
        };

        /// <summary>DeathVerbParams is likewise a union; each verb's geometry keys are its own. dissolveAt and
        /// dissolveSec may ride any verb (they replace death.holdSec / dissolveSec for it, spec 2.4).</summary>
        private static readonly Dictionary<DeathVerb, string[]> DeathVerbKeys = new()
        {
            [DeathVerb.ToppleSide] = new[] { "sec", "deg", "kneeDeg", "neckDeg" },
            [DeathVerb.ToppleBack] = new[] { "sec", "deg", "kneeDeg" },
            [DeathVerb.Melt] = new[] { "sec", "y", "xz" },
            [DeathVerb.Curl] = new[] { "sec", "rollDeg", "kneeDeg" },
            [DeathVerb.Crumble] = new[] { "sec", "pitchDeg", "sink" },
            [DeathVerb.Collapse] = new[] { "sec", "kneeDeg", "spinePitchDeg" },
            [DeathVerb.Disperse] = new[] { "sec", "rise" },
            [DeathVerb.Unravel] = new[] { "sec", "tendrilPitchDeg", "toppleDeg" },
            [DeathVerb.Shrink] = new[] { "sec" },
        };

        private static readonly Dictionary<string, Action<DeathVerbParams, float>> DeathSetters = new(StringComparer.Ordinal)
        {
            ["sec"] = (p, v) => p.Sec = v, ["deg"] = (p, v) => p.Deg = v, ["kneeDeg"] = (p, v) => p.KneeDeg = v,
            ["neckDeg"] = (p, v) => p.NeckDeg = v, ["y"] = (p, v) => p.Y = v, ["xz"] = (p, v) => p.XZ = v,
            ["rollDeg"] = (p, v) => p.RollDeg = v, ["pitchDeg"] = (p, v) => p.PitchDeg = v, ["sink"] = (p, v) => p.Sink = v,
            ["spinePitchDeg"] = (p, v) => p.SpinePitchDeg = v, ["rise"] = (p, v) => p.Rise = v,
            ["tendrilPitchDeg"] = (p, v) => p.TendrilPitchDeg = v, ["toppleDeg"] = (p, v) => p.ToppleDeg = v,
            ["dissolveAt"] = (p, v) => p.DissolveAt = v, ["dissolveSec"] = (p, v) => p.DissolveSec = v,
        };

        /// <summary>
        /// JSON key to StrikeParams field, built from <see cref="StrikeParams.Keys"/> (API "parse every key
        /// through StrikeParams.Keys; do not restate the 25 names"). Each field is matched by name and then
        /// PROVEN through the type's own table: setting it must define exactly that key and no other, so a
        /// field renamed out of step with its key fails here, loudly, instead of parsing into the wrong slot.
        /// Lazy, because a static initializer that threw would break every use of BodyConfig, not just Load.
        /// </summary>
        private static readonly Lazy<Dictionary<string, FieldInfo>> StrikeFields = new(() =>
        {
            var fields = typeof(StrikeParams).GetFields(BindingFlags.Public | BindingFlags.Instance);
            var map = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
            foreach (var key in StrikeParams.Keys)
            {
                var f = fields.Single(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
                var probe = new StrikeParams();
                f.SetValue(probe, f.FieldType == typeof(float?) ? (object)1f : (1f, 1f));
                var defined = probe.DefinedKeys().ToArray();
                if (defined.Length != 1 || defined[0] != key)
                    throw new InvalidOperationException($"StrikeParams field {f.Name} does not define exactly the key '{key}'");
                map[key] = f;
            }
            return map;
        });

        private static readonly MethodInfo CloneMethod =
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

        private readonly BodyConfig _cfg;
        private readonly List<string> _notices = new();
        private readonly HashSet<string> _noticeSet = new(StringComparer.Ordinal);
        private readonly Entry _global = new();
        private readonly Dictionary<string, Entry> _plans = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _planFiles = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Entry> _modules = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Entry> _categories = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Entry> _families = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Entry> _species = new(StringComparer.Ordinal);

        /// <summary>A whole-file load (Load, PatchBone, PatchPart): the loader builds the config it returns.</summary>
        public Loader() => _cfg = new BodyConfig();

        /// <summary>
        /// ADDED BY THE PEOPLE BUILD (spec 5.1, fact 74): a loader around an ALREADY LOADED config, for the
        /// one-row entry points (ParseOneSpecies, ParseOnePart). Validation reads the global blocks through
        /// _cfg - ValidateSpecies the plans, the gait tables and the palette - so they must be the loaded ones,
        /// not the empty config a fresh loader starts from. The entry dictionaries (_plans, _species, ...) stay
        /// empty: nothing a one-row parse runs reads them, and nothing here ever writes to _cfg's blocks or calls
        /// Seal, which would re-mark every entry of the loaded config.
        /// </summary>
        public Loader(BodyConfig loaded) => _cfg = loaded;

        public IReadOnlyList<string> Notices => _notices;

        /// <summary>Each distinct notice once, in the order found (spec 2.3: CombatWorld pushes each distinct
        /// notice exactly once; identical text twice would be one defect counted twice).</summary>
        public void Notice(string text)
        {
            if (_noticeSet.Add(text)) _notices.Add(text);
        }

        public static string Unavailable(string why)
            => $"[body] creature-body config unavailable ({why}); every enemy with art stays on its sprite and every art-less enemy draws the MISS body";

        // ---- files ------------------------------------------------------------------------------------------

        public (BodyConfig? Cfg, string? Warning, IReadOnlyList<string> Notices) Run(string contentRoot, IReadOnlyList<string> extras)
        {
            if (string.IsNullOrWhiteSpace(contentRoot)) return (null, Unavailable("no content root"), _notices);
            var dir = System.IO.Path.Combine(contentRoot, "Definitions.JSON");
            var bodiesPath = System.IO.Path.Combine(dir, BodiesFile);
            if (!System.IO.File.Exists(bodiesPath)) return (null, Unavailable($"{bodiesPath} not found"), _notices);

            // Ordinal by file name: the glob's own order is the file system's, and the order in which files
            // load decides which of two duplicate rows keeps the slot and the order notices come out in.
            var speciesPaths = System.IO.Directory.GetFiles(dir, SpeciesPrefix + "*")
                .Where(f => System.IO.Path.GetFileName(f).EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => System.IO.Path.GetFileName(f), StringComparer.Ordinal)
                .ToList();

            // Every file is read and syntax-checked before anything is parsed, so a typo in the last species
            // file degrades the whole config (D20: "missing or unparseable -> ONE warning") rather than
            // leaving a half-loaded one behind.
            if (!Read(bodiesPath, out var bodies, out var why)) return (null, Unavailable(why), _notices);
            var species = new List<(string Name, JsonObject Root)>();
            foreach (var p in speciesPaths)
            {
                if (!Read(p, out var root, out why)) return (null, Unavailable(why), _notices);
                species.Add((System.IO.Path.GetFileName(p), root));
            }
            var extra = new List<(string Name, JsonObject Root)>();
            foreach (var p in extras)
            {
                if (!System.IO.File.Exists(p)) return (null, Unavailable($"extra file {p} not found"), _notices);
                if (!Read(p, out var root, out why)) return (null, Unavailable(why), _notices);
                extra.Add((System.IO.Path.GetFileName(p), root));
            }

            ParseBodies(bodies);
            foreach (var (name, root) in species) ParseDataFile(root, name, isExtra: false);
            foreach (var (name, root) in extra) ParseDataFile(root, name, isExtra: true);
            if (_global.Errors.Count > 0) return (null, Unavailable(string.Join("; ", _global.Errors)), _notices);

            Validate();
            Seal();
            return (_cfg, null, _notices);
        }

        private static bool Read(string path, out JsonObject root, out string why)
        {
            root = null!;
            why = "";
            var name = System.IO.Path.GetFileName(path);
            string text;
            try
            {
                text = System.IO.File.ReadAllText(path);
            }
            catch (Exception ex)
            {
                why = $"{name} unreadable: {ex.Message}";
                return false;
            }
            try
            {
                // JsonNode keeps the first of two duplicate keys only until something indexes the object, then
                // throws; checking on a JsonDocument first names the key instead of failing somewhere later.
                using (var doc = JsonDocument.Parse(text))
                {
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        why = $"{name}: the root is not a JSON object";
                        return false;
                    }
                    var dup = FirstDuplicate(doc.RootElement, name);
                    if (dup is not null)
                    {
                        why = dup;
                        return false;
                    }
                }
                root = JsonNode.Parse(text)!.AsObject();
                return true;
            }
            catch (JsonException ex)
            {
                why = $"{name} unparseable: {ex.Message}";
                return false;
            }
        }

        private static string? FirstDuplicate(JsonElement el, string path)
        {
            if (el.ValueKind == JsonValueKind.Object)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var p in el.EnumerateObject())
                {
                    if (!seen.Add(p.Name)) return $"duplicate key '{p.Name}' in {path}";
                    var d = FirstDuplicate(p.Value, path + "." + p.Name);
                    if (d is not null) return d;
                }
            }
            else if (el.ValueKind == JsonValueKind.Array)
            {
                var i = 0;
                foreach (var item in el.EnumerateArray())
                {
                    var d = FirstDuplicate(item, $"{path}[{i}]");
                    if (d is not null) return d;
                    i++;
                }
            }
            return null;
        }

        private void ParseBodies(JsonObject root)
        {
            var o = new Obj(this, root, BodiesFile, _global);
            if (Block(o, "metadata") is { } md) ParseMetadata(md, _cfg.Metadata);
            if (Block(o, "mesher") is { } me) ParseMesher(me, _cfg.Mesher);
            if (Block(o, "shading") is { } sh) ParseShading(sh, _cfg.Shading);
            if (Block(o, "animation") is { } an) ParseAnimation(an, _cfg.Animation);
            if (Block(o, "strikeStyles") is { } ss) ParseStrikeStyles(ss);
            if (Block(o, "verbs") is { } vb) ParseVerbs(vb);
            if (Block(o, "caps") is { } ca) ParseCaps(ca, _cfg.Caps);
            if (Block(o, "tierModulation") is { } tm) ParseTierModulation(tm, _cfg.TierModulation);
            if (Block(o, "plans") is { } pl) ParsePlans(pl, BodiesFile);
            if (Block(o, "modules") is { } mo) ParseModules(mo);
            if (Block(o, "categories") is { } cg) ParseCategories(cg);
            if (Block(o, "families") is { } fa) ParseFamilies(fa);
            if (Block(o, "lexicon") is { } lx) ParseLexicon(lx, _cfg.Lexicon);
            if (Block(o, "abilities") is { } ab) ParseAbilities(ab);
            o.Done();
        }

        /// <summary>A top-level block of creature-bodies.json, named by its key alone ("mesher.gridLod", not
        /// "creature-bodies.json.mesher.gridLod"): there is one such file, and entry paths ("species x.parts[y]",
        /// spec 2.3's own example) carry no file name either.</summary>
        private Obj? Block(Obj file, string key)
        {
            if (Get(file, key, Need.Exp) is not { } n) return null;
            if (n is JsonObject jo) return new Obj(this, jo, key, file.E);
            file.E.Fail($"{key} must be an object");
            return null;
        }

        /// <summary>
        /// A creature-species-*.json ({metadata, species}) or an extra file ({metadata?, plans?, species?}).
        /// Extra files are parsed with exactly the same entry parsers (spec 10 W1a); only their top level is
        /// more permissive, because the W1f fixtures carry no metadata.
        /// </summary>
        private void ParseDataFile(JsonObject root, string name, bool isExtra)
        {
            var o = new Obj(this, root, name, _global);
            if (Child(o, "metadata", isExtra ? Need.Opt : Need.Exp) is { } md) ParseMetadata(md, new MetadataBlock());
            if (isExtra && Child(o, "plans", Need.Opt) is { } pl) ParsePlans(pl, name);
            if (Child(o, "species", isExtra ? Need.Opt : Need.Req) is { } sp) ParseSpeciesMap(sp, name);
            o.Done();
        }

        // ---- typed readers --------------------------------------------------------------------------------

        private void Missing(Obj o, string key, Need need)
        {
            if (need == Need.Req) o.E.Fail($"missing required key '{key}' in {o.Path}");
            else if (need == Need.Exp) Notice($"[body] missing key '{key}' in {o.Path}");
        }

        private JsonNode? Get(Obj o, string key, Need need)
        {
            var n = o.Take(key);
            if (n is null) Missing(o, key, need);
            return n;
        }

        private void UnknownKey(Obj o, string key) => Notice($"[body] unknown key '{key}' in {o.Path}");

        /// <summary>The (key, value) pairs of a map-shaped object, in document order, '_' keys skipped. Every key
        /// is marked taken: the caller decides what an unrecognised one means.</summary>
        private static List<(string Key, JsonNode? Node)> Entries(Obj o)
        {
            var list = new List<(string, JsonNode?)>();
            foreach (var kv in o.Node)
            {
                o.Mark(kv.Key);
                if (!kv.Key.StartsWith('_')) list.Add((kv.Key, kv.Value));
            }
            return list;
        }

        private static bool IsKind(JsonNode? n, JsonValueKind k) => n is JsonValue v && v.GetValueKind() == k;

        private static bool ToF(JsonNode n, string at, Entry e, out float v)
        {
            v = 0f;
            if (!IsKind(n, JsonValueKind.Number)) return e.Fail($"{at} must be a number");
            // Finite AFTER the narrowing: 1e39 is a finite double and an infinite float (spec 2.3 "finite").
            var f = (float)n.GetValue<double>();
            if (!float.IsFinite(f)) return e.Fail($"{at} must be a finite number");
            v = f;
            return true;
        }

        private static bool ToI(JsonNode n, string at, Entry e, out int v)
        {
            v = 0;
            if (!IsKind(n, JsonValueKind.Number)) return e.Fail($"{at} must be an integer");
            var d = n.GetValue<double>();
            if (d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue) return e.Fail($"{at} must be an integer");
            v = (int)d;
            return true;
        }

        private static bool ToB(JsonNode n, string at, Entry e, out bool v)
        {
            v = false;
            if (IsKind(n, JsonValueKind.True)) { v = true; return true; }
            if (IsKind(n, JsonValueKind.False)) return true;
            return e.Fail($"{at} must be true or false");
        }

        private static bool ToS(JsonNode n, string at, Entry e, out string v)
        {
            v = "";
            if (!IsKind(n, JsonValueKind.String)) return e.Fail($"{at} must be a string");
            v = n.GetValue<string>();
            return true;
        }

        private static bool ToFArr(JsonNode n, string at, Entry e, int exact, int min, out float[] v)
        {
            v = Array.Empty<float>();
            if (n is not JsonArray a || (exact >= 0 && a.Count != exact) || a.Count < min)
                return e.Fail(exact >= 0 ? $"{at} must be an array of {exact} numbers" : $"{at} must be an array of at least {min} numbers");
            var r = new float[a.Count];
            var ok = true;
            for (var i = 0; i < a.Count; i++)
                ok &= a[i] is { } x ? ToF(x, $"{at}[{i}]", e, out r[i]) : e.Fail($"{at}[{i}] must be a number");
            v = r;
            return ok;
        }

        private static bool ToIArr(JsonNode n, string at, Entry e, int exact, int min, out int[] v)
        {
            v = Array.Empty<int>();
            if (n is not JsonArray a || (exact >= 0 && a.Count != exact) || a.Count < min)
                return e.Fail(exact >= 0 ? $"{at} must be an array of {exact} integers" : $"{at} must be an array of at least {min} integers");
            var r = new int[a.Count];
            var ok = true;
            for (var i = 0; i < a.Count; i++)
                ok &= a[i] is { } x ? ToI(x, $"{at}[{i}]", e, out r[i]) : e.Fail($"{at}[{i}] must be an integer");
            v = r;
            return ok;
        }

        private static bool ToV3(JsonNode n, string at, Entry e, out Vector3 v)
        {
            v = Vector3.Zero;
            if (!ToFArr(n, at, e, 3, 0, out var f)) return false;
            v = new Vector3(f[0], f[1], f[2]);
            return true;
        }

        private static bool ToPair(JsonNode n, string at, Entry e, out (float, float) v)
        {
            v = default;
            if (!ToFArr(n, at, e, 2, 0, out var f)) return false;
            v = (f[0], f[1]);
            return true;
        }

        private static bool ToV3Arr(JsonNode n, string at, Entry e, int min, out Vector3[] v)
        {
            v = Array.Empty<Vector3>();
            if (n is not JsonArray a || a.Count < min) return e.Fail($"{at} must be an array of at least {min} [x, y, z] points");
            var r = new Vector3[a.Count];
            var ok = true;
            for (var i = 0; i < a.Count; i++)
                ok &= a[i] is { } x ? ToV3(x, $"{at}[{i}]", e, out r[i]) : e.Fail($"{at}[{i}] must be an [x, y, z] point");
            v = r;
            return ok;
        }

        /// <summary>"#RRGGBB", sRGB as authored (D17: converted to linear once, in the shader, never here).</summary>
        private static bool ToHex(JsonNode n, string at, Entry e, out Color v)
        {
            v = default;
            if (!IsKind(n, JsonValueKind.String)) return e.Fail($"{at} must be a \"#RRGGBB\" string");
            var s = n.GetValue<string>();
            if (s.Length != 7 || s[0] != '#' || !int.TryParse(s.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
                return e.Fail($"{at} '{s}' must be \"#RRGGBB\"");
            v = new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
            return true;
        }

        private static bool ToStrList(JsonNode n, string at, Entry e, int min, out List<string> v)
        {
            v = new List<string>();
            if (n is not JsonArray a || a.Count < min) return e.Fail($"{at} must be an array of at least {min} strings");
            var ok = true;
            for (var i = 0; i < a.Count; i++)
            {
                if (a[i] is { } x && ToS(x, $"{at}[{i}]", e, out var s)) v.Add(s);
                else ok = a[i] is null ? e.Fail($"{at}[{i}] must be a string") : false;
            }
            return ok;
        }

        private static bool TryEnum<T>(string token, Case c, out T value) where T : struct, Enum
        {
            foreach (var v in Enum.GetValues<T>())
            {
                var name = Enum.GetName(v)!;
                if (string.Equals(c == Case.Lower ? name.ToLowerInvariant() : name, token, StringComparison.Ordinal))
                {
                    value = v;
                    return true;
                }
            }
            value = default;
            return false;
        }

        private static string EnumNames<T>(Case c) where T : struct, Enum
            => string.Join("|", Enum.GetValues<T>().Select(v => c == Case.Lower ? Enum.GetName(v)!.ToLowerInvariant() : Enum.GetName(v)!));

        private static bool ToEnum<T>(JsonNode n, string at, Entry e, Case c, out T v) where T : struct, Enum
        {
            v = default;
            if (!ToS(n, at, e, out var s)) return false;
            return TryEnum(s, c, out v) || e.Fail($"{at} '{s}' is not one of {EnumNames<T>(c)}");
        }

        private float? F(Obj o, string key, Need need = Need.Opt)
            => Get(o, key, need) is { } n && ToF(n, o.At(key), o.E, out var v) ? v : null;

        private int? I(Obj o, string key, Need need = Need.Opt)
            => Get(o, key, need) is { } n && ToI(n, o.At(key), o.E, out var v) ? v : null;

        private bool? B(Obj o, string key, Need need = Need.Opt)
            => Get(o, key, need) is { } n && ToB(n, o.At(key), o.E, out var v) ? v : null;

        private string? S(Obj o, string key, Need need = Need.Opt)
            => Get(o, key, need) is { } n && ToS(n, o.At(key), o.E, out var v) ? v : null;

        private Vector3? V3(Obj o, string key, Need need = Need.Opt)
            => Get(o, key, need) is { } n && ToV3(n, o.At(key), o.E, out var v) ? v : null;

        private (float, float)? P2(Obj o, string key, Need need = Need.Opt)
            => Get(o, key, need) is { } n && ToPair(n, o.At(key), o.E, out var v) ? v : null;

        private float[]? FArr(Obj o, string key, Need need, int exact = -1, int min = 0)
            => Get(o, key, need) is { } n && ToFArr(n, o.At(key), o.E, exact, min, out var v) ? v : null;

        private int[]? IArr(Obj o, string key, Need need, int exact = -1, int min = 0)
            => Get(o, key, need) is { } n && ToIArr(n, o.At(key), o.E, exact, min, out var v) ? v : null;

        private Vector3[]? V3Arr(Obj o, string key, Need need, int min)
            => Get(o, key, need) is { } n && ToV3Arr(n, o.At(key), o.E, min, out var v) ? v : null;

        private Color? Hex(Obj o, string key, Need need = Need.Opt)
            => Get(o, key, need) is { } n && ToHex(n, o.At(key), o.E, out var v) ? v : null;

        /// <summary>An [r, g, b] colour (shading.telegraphLean, corpseGrey): sRGB as authored, alpha 1.</summary>
        private Color? Rgb(Obj o, string key, Need need)
            => Get(o, key, need) is { } n && ToFArr(n, o.At(key), o.E, 3, 0, out var f) ? new Color(f[0], f[1], f[2], 1f) : null;

        private List<string>? SList(Obj o, string key, Need need = Need.Opt, int min = 0)
            => Get(o, key, need) is { } n && ToStrList(n, o.At(key), o.E, min, out var v) ? v : null;

        private T? En<T>(Obj o, string key, Need need, Case c) where T : struct, Enum
            => Get(o, key, need) is { } n && ToEnum<T>(n, o.At(key), o.E, c, out var v) ? v : default(T?);

        private Obj? Child(Obj o, string key, Need need)
        {
            if (Get(o, key, need) is not { } n) return null;
            if (n is JsonObject jo) return new Obj(this, jo, o.At(key), o.E);
            o.E.Fail($"{o.At(key)} must be an object");
            return null;
        }

        private JsonArray? Arr(Obj o, string key, Need need, int min = 0)
        {
            if (Get(o, key, need) is not { } n) return null;
            if (n is JsonArray a && a.Count >= min) return a;
            o.E.Fail(min > 0 ? $"{o.At(key)} must be an array of at least {min} entries" : $"{o.At(key)} must be an array");
            return null;
        }

        private float G(Obj o, string key) => F(o, key, Need.Exp) ?? 0f;

        private int GI(Obj o, string key) => I(o, key, Need.Exp) ?? 0;

        private (float, float) GP(Obj o, string key) => P2(o, key, Need.Exp) ?? default;

        private Dictionary<string, float>? FloatMap(Obj o, string key, Need need = Need.Opt)
        {
            if (Child(o, key, need) is not { } m) return null;
            var map = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var (k, n) in Entries(m))
                if (n is not null && ToF(n, m.At(k), m.E, out var v)) map[k] = v;
                else if (n is null) m.E.Fail($"{m.At(k)} must be a number");
            return map;
        }

        private string? UnitsToken(Obj o, string key, Need need)
        {
            var s = S(o, key, need);
            if (s is null || UnitTokens.Contains(s)) return s;
            o.E.Fail($"{o.At(key)} '{s}' is not one of {string.Join("|", UnitTokens)} (spec 2.1)");
            return null;
        }

        /// <summary>An int, or [lo, hi] picked later by StableSeed (App. A). 1 &lt;= lo &lt;= hi: a generator that can
        /// emit nothing, or a range StableSeed.Int cannot draw from, is a defect, not a quiet empty clump.</summary>
        private (int Lo, int Hi)? CountRange(Obj o, string key, Need need)
        {
            if (Get(o, key, need) is not { } n) return null;
            (int, int) r;
            if (IsKind(n, JsonValueKind.Number))
            {
                if (!ToI(n, o.At(key), o.E, out var c)) return null;
                r = (c, c);
            }
            else if (ToIArr(n, o.At(key), o.E, 2, 0, out var a)) r = (a[0], a[1]);
            else return null;
            if (r.Item1 < 1 || r.Item2 < r.Item1)
            {
                o.E.Fail($"{o.At(key)} must be an integer >= 1 or [lo, hi] with 1 <= lo <= hi");
                return null;
            }
            return r;
        }

        // ---- global blocks ----------------------------------------------------------------------------------

        private void ParseMetadata(Obj o, MetadataBlock m)
        {
            m.Version = S(o, "version", Need.Exp) ?? "";
            m.Purpose = S(o, "purpose", Need.Exp) ?? "";
            m.Degrade = S(o, "degrade", Need.Exp) ?? "";
            m.Strict = S(o, "strict", Need.Exp) ?? "";
            m.Units = S(o, "units", Need.Exp) ?? "";
            o.Done();
        }

        private void ParseMesher(Obj o, MesherBlock m)
        {
            m.GridLod = IArr(o, "gridLod", Need.Exp, exact: 3) ?? Array.Empty<int>();
            m.GridFallback = IArr(o, "gridFallback", Need.Exp, min: 1) ?? Array.Empty<int>();
            if (Child(o, "vertBudget", Need.Exp) is { } vb)
            {
                m.VertBudget.Lod0 = GI(vb, "lod0");
                m.VertBudget.Lod0Boss = GI(vb, "lod0Boss");
                m.VertBudget.Lod1 = GI(vb, "lod1");
                m.VertBudget.Lod2 = GI(vb, "lod2");
                vb.Done();
            }
            m.DetailMinCells = G(o, "detailMinCells");
            m.NewtonSteps = GI(o, "newtonSteps");
            m.NewtonMaxCell = G(o, "newtonMaxCell");
            m.Sentinel = G(o, "sentinel");
            if (Child(o, "ao", Need.Exp) is { } ao)
            {
                m.Ao.Taps = GI(ao, "taps");
                m.Ao.H0 = G(ao, "h0");
                m.Ao.HSpan = G(ao, "hSpan");
                m.Ao.Decay = G(ao, "decay");
                m.Ao.Gain = G(ao, "gain");
                m.Ao.Strength = G(ao, "strength");
                ao.Done();
            }
            if (Child(o, "fillet", Need.Exp) is { } fi)
            {
                m.Fillet.NormalLean = G(fi, "normalLean");
                m.Fillet.MinCells = G(fi, "minCells");
                fi.Done();
            }
            m.CullInsideMass = G(o, "cullInsideMass");
            m.RegionSoftCells = G(o, "regionSoftCells");
            m.RegionSoftParam = G(o, "regionSoftParam");
            if (Child(o, "ringVerts", Need.Exp) is { } rv)
            {
                m.RingVerts.Min = GI(rv, "min");
                m.RingVerts.Max = GI(rv, "max");
                rv.Done();
            }
            m.Lod1RingScale = G(o, "lod1RingScale");
            m.Lod2DropRadiusRef = G(o, "lod2DropRadiusRef");
            m.SkinBlendS = G(o, "skinBlendS");
            o.Done();
        }

        private void ParseShading(Obj o, ShadingBlock s)
        {
            if (Child(o, "materials", Need.Exp) is { } mats)
            {
                foreach (var mc in Enum.GetValues<MatClass>())
                {
                    if (Child(mats, Enum.GetName(mc)!.ToLowerInvariant(), Need.Exp) is not { } mo) continue;
                    s.Materials[mc] = new MaterialParams { Rough = G(mo, "rough"), Spec = G(mo, "spec"), Metal = G(mo, "metal"), Back = G(mo, "back") };
                    mo.Done();
                }
                mats.Done();
            }
            s.EmitMax = G(o, "emitMax");
            s.RimBase = G(o, "rimBase");
            s.RimDark = G(o, "rimDark");
            s.RimTint = G(o, "rimTint");
            s.DarkLuma = G(o, "darkLuma");
            s.TierGlow = FArr(o, "tierGlow", Need.Exp, exact: 4) ?? Array.Empty<float>();
            s.ThinPx = G(o, "thinPx");
            s.ThinRadiusMax = G(o, "thinRadiusMax");
            s.TelegraphLean = Rgb(o, "telegraphLean", Need.Exp) ?? default;
            s.CorpseGrey = Rgb(o, "corpseGrey", Need.Exp) ?? default;
            s.LeanMinSaturation = G(o, "leanMinSaturation");
            if (Child(o, "ledger", Need.Exp) is { } le)
            {
                s.Ledger.Telegraph = G(le, "telegraph");
                s.Ledger.Status = G(le, "status");
                s.Ledger.Corpse = G(le, "corpse");
                s.Ledger.RecoveryDesat = G(le, "recoveryDesat");
                le.Done();
            }
            o.Done();
        }

        private void ParseAnimation(Obj o, AnimationBlock a)
        {
            if (Child(o, "turn", Need.Exp) is { } tu)
            {
                a.Turn.DegPerSec = G(tu, "degPerSec");
                a.Turn.MinDegPerSec = G(tu, "minDegPerSec");
                a.Turn.WindupLockAt = G(tu, "windupLockAt");
                tu.Done();
            }
            if (Child(o, "heading", Need.Exp) is { } he)
            {
                a.Heading.Tau = G(he, "tau");
                a.Heading.MoveFrac = G(he, "moveFrac");
                he.Done();
            }
            a.SlopeTiltMaxDeg = G(o, "slopeTiltMaxDeg");
            a.SlopeTiltGain = G(o, "slopeTiltGain");
            if (Child(o, "lod", Need.Exp) is { } lo)
            {
                a.Lod.A0Tiles = G(lo, "a0Tiles");
                a.Lod.BossScale = G(lo, "bossScale");
                a.Lod.A1Tiles = G(lo, "a1Tiles");
                a.Lod.A2Tiles = G(lo, "a2Tiles");
                a.Lod.Hysteresis = G(lo, "hysteresis");
                a.Lod.A1Every = GI(lo, "a1Every");
                a.Lod.A2Every = GI(lo, "a2Every");
                lo.Done();
            }
            if (Child(o, "gaits", Need.Exp) is { } ga)
            {
                foreach (var kind in Enum.GetValues<GaitKind>())
                {
                    if (kind == GaitKind.None) continue;
                    if (Child(ga, Enum.GetName(kind)!.ToLowerInvariant(), Need.Exp) is not { } go) continue;
                    var t = new GaitTable();
                    foreach (var key in GaitTableKeys[kind]) ReadGaitKey(go, t, key, Need.Exp);
                    go.Done();
                    a.Gaits[kind] = t;
                }
                ga.Done();
            }
            if (Child(o, "feet", Need.Exp) is { } fe)
            {
                var f = a.Feet;
                f.SettleSec = G(fe, "settleSec");
                f.SettleStepSec = G(fe, "settleStepSec");
                f.PelvisDropMax = G(fe, "pelvisDropMax");
                f.PelvisRiseMax = G(fe, "pelvisRiseMax");
                f.PelvisGain = G(fe, "pelvisGain");
                f.ResetJump = G(fe, "resetJump");
                f.StepErr = G(fe, "stepErr");
                f.SettleErr = G(fe, "settleErr");
                f.StrainMax = G(fe, "strainMax");
                f.StanceStrain = G(fe, "stanceStrain");
                f.CrouchMax = G(fe, "crouchMax");
                f.CrouchStep = G(fe, "crouchStep");
                f.SwingMinTicks = GI(fe, "swingMinTicks");
                f.CatchUpLift = G(fe, "catchUpLift");
                f.SkidTiltDeg = G(fe, "skidTiltDeg");
                fe.Done();
            }
            if (Child(o, "idle", Need.Exp) is { } id)
            {
                foreach (var verb in Enum.GetValues<IdleVerb>())
                {
                    if (Child(id, Enum.GetName(verb)!, Need.Exp) is not { } vo) continue;
                    var p = new IdleParams();
                    foreach (var key in IdleVerbKeys[verb])
                        if (F(vo, key, Need.Exp) is { } v) IdleSetters[key](p, v);
                    vo.Done();
                    a.Idle[verb] = p;
                }
                id.Done();
            }
            if (Child(o, "coilDepth", Need.Exp) is { } cd)
            {
                foreach (var band in Enum.GetValues<WindupBand>())
                    if (F(cd, Enum.GetName(band)!, Need.Exp) is { } v) a.CoilDepth[band] = v;
                cd.Done();
            }
            if (Child(o, "hit", Need.Exp) is { } hi)
            {
                var h = a.Hit;
                h.FlashMs = G(hi, "flashMs");
                h.CritFlashMs = G(hi, "critFlashMs");
                h.InSec = G(hi, "inSec");
                h.OutSec = G(hi, "outSec");
                h.Squash = GP(hi, "squash");
                h.CritSquash = GP(hi, "critSquash");
                h.OffsetVS = GP(hi, "offsetVS");
                h.OffsetInSec = G(hi, "offsetInSec");
                h.OffsetOutSec = G(hi, "offsetOutSec");
                h.StingMs = G(hi, "stingMs");
                h.CritStingMs = G(hi, "critStingMs");
                h.DotFlashMs = G(hi, "dotFlashMs");
                h.ShiverDeg = G(hi, "shiverDeg");
                h.ShiverHz = G(hi, "shiverHz");
                h.ShiverSec = G(hi, "shiverSec");
                h.FlinchDeg = G(hi, "flinchDeg");
                hi.Done();
            }
            if (Child(o, "death", Need.Exp) is { } de)
            {
                a.Death.FallSec = G(de, "fallSec");
                a.Death.GreySec = G(de, "greySec");
                a.Death.HoldSec = G(de, "holdSec");
                a.Death.DissolveSec = G(de, "dissolveSec");
                a.Death.SupportSamples = GI(de, "supportSamples");
                de.Done();
            }
            if (Child(o, "deathVerbs", Need.Exp) is { } dv)
            {
                foreach (var verb in Enum.GetValues<DeathVerb>())
                {
                    if (Child(dv, Enum.GetName(verb)!, Need.Exp) is not { } vo) continue;
                    var p = new DeathVerbParams();
                    foreach (var key in DeathVerbKeys[verb])
                        if (F(vo, key, Need.Exp) is { } v) DeathSetters[key](p, v);
                    if (F(vo, "dissolveAt") is { } at) p.DissolveAt = at;
                    if (F(vo, "dissolveSec") is { } ds) p.DissolveSec = ds;
                    vo.Done();
                    a.DeathVerbs[verb] = p;
                }
                dv.Done();
            }
            if (Child(o, "spawn", Need.Exp) is { } sp)
            {
                a.Spawn.MaterializeSec = G(sp, "materializeSec");
                a.Spawn.RiseRef = G(sp, "riseRef");
                sp.Done();
            }
            if (Child(o, "status", Need.Exp) is { } st)
            {
                a.Status.InvisibleGhost = G(st, "invisibleGhost");
                a.Status.PhasedGhost = G(st, "phasedGhost");
                a.Status.StunDroopDeg = G(st, "stunDroopDeg");
                st.Done();
            }
            if (Child(o, "flee", Need.Exp) is { } fl)
            {
                a.Flee.TiltDeg = G(fl, "tiltDeg");
                a.Flee.HeadDeg = G(fl, "headDeg");
                a.Flee.TailDeg = G(fl, "tailDeg");
                fl.Done();
            }
            if (Child(o, "limits", Need.Exp) is { } li) a.Limits = LimitMap(li, everyRole: true);
            a.ScaleClamp = GP(o, "scaleClamp");
            a.LungeTiles = GP(o, "lungeTiles");
            a.LungeVS = G(o, "lungeVS");
            a.CoilMinWindupMs = G(o, "coilMinWindupMs");
            a.RecoveryOvershootDegPerLag = G(o, "recoveryOvershootDegPerLag");
            o.Done();
        }

        private void ReadGaitKey(Obj o, GaitTable t, string key, Need need)
        {
            var d = GaitKeyTable.First(k => k.Key == key);
            switch (d.Val)
            {
                case GVal.Num:
                    if (F(o, key, need) is { } f) d.Set(t, f);
                    break;
                case GVal.Pair:
                    if (P2(o, key, need) is { } p) d.Set(t, p);
                    break;
                default:
                    if (Child(o, key, need) is { } ph) d.Set(t, Phases(ph));
                    break;
            }
        }

        /// <summary>A phases map {legBoneId: phase}. Keys are bone ids, so any string is legal here; whether
        /// each names a leg of the body is the resolver's to judge (it completes Phases per decision 25).</summary>
        private Dictionary<string, float> Phases(Obj o)
        {
            var map = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var (k, n) in Entries(o))
                if (n is not null && ToF(n, o.At(k), o.E, out var v)) map[k] = v;
                else if (n is null) o.E.Fail($"{o.At(k)} must be a number");
            return map;
        }

        /// <summary>{role: [limit, ...]} (animation.limits, a plan's limits). With everyRole, a role the map does
        /// not list is a missing-key notice: the rig would otherwise read "no limit" for it.</summary>
        private Dictionary<BoneRole, JointLimit[]> LimitMap(Obj o, bool everyRole)
        {
            var map = new Dictionary<BoneRole, JointLimit[]>();
            foreach (var (k, n) in Entries(o))
            {
                if (!TryEnum<BoneRole>(k, Case.Pascal, out var role))
                {
                    UnknownKey(o, k);
                    continue;
                }
                if (n is not null && LimitList(n, o.At(k), o.E) is { } list) map[role] = list;
                else if (n is null) o.E.Fail($"{o.At(k)} must be an array of limits");
            }
            if (everyRole)
                foreach (var role in Enum.GetValues<BoneRole>())
                    if (!o.Node.ContainsKey(Enum.GetName(role)!)) Missing(o, Enum.GetName(role)!, Need.Exp);
            return map;
        }

        /// <summary>A per-joint limit list: {cone, twist} or {hinge: [lo, hi], axis} (spec 2.4). Exactly one form,
        /// because a limit that carried both would leave the rig to guess which one the author meant.</summary>
        private JointLimit[]? LimitList(JsonNode n, string at, Entry e)
        {
            if (n is not JsonArray a || a.Count == 0)
            {
                e.Fail($"{at} must be a non-empty array of limits");
                return null;
            }
            var list = new List<JointLimit>();
            var ok = true;
            for (var i = 0; i < a.Count; i++)
            {
                var where = $"{at}[{i}]";
                if (a[i] is not JsonObject jo)
                {
                    ok = e.Fail($"{where} must be an object");
                    continue;
                }
                var o = new Obj(this, jo, where, e);
                var before = e.Errors.Count;
                JointLimit? limit = null;
                if (o.Present("hinge"))
                {
                    var hinge = P2(o, "hinge", Need.Req);
                    var axis = V3(o, "axis", Need.Req);
                    if (o.Present("cone") || o.Present("twist"))
                    {
                        o.Take("cone");
                        o.Take("twist");
                        e.Fail($"{where} mixes a hinge with cone/twist; a limit is one form or the other");
                    }
                    if (axis is { } ax && ax.LengthSquared() < 1e-12f) e.Fail($"{where}.axis is a zero vector");
                    if (hinge is { } h && h.Item1 > h.Item2) e.Fail($"{where}.hinge must be [lo, hi] with lo <= hi");
                    if (hinge is { } hh && axis is { } a2) limit = new JointLimit(0f, 0f, a2, hh.Item1, hh.Item2);
                }
                else
                {
                    var cone = F(o, "cone", Need.Req);
                    var twist = F(o, "twist", Need.Req);
                    if (o.Present("axis"))
                    {
                        o.Take("axis");
                        e.Fail($"{where} has an axis but no hinge");
                    }
                    if (cone is { } c && twist is { } t) limit = new JointLimit(c, t, null, 0f, 0f);
                }
                o.Done();
                if (limit is not null && e.Errors.Count == before) list.Add(limit);
                else ok = false;
            }
            return ok ? list.ToArray() : null;
        }

        private void ParseStrikeStyles(Obj o)
        {
            foreach (var style in Enum.GetValues<StrikeStyle>())
            {
                if (style == StrikeStyle.None) continue;
                if (Child(o, Enum.GetName(style)!, Need.Exp) is { } so) _cfg.StrikeStyles[style] = ParseStrike(so);
            }
            o.Done();
        }

        private void ParseVerbs(Obj o)
        {
            foreach (var (key, n) in Entries(o))
            {
                if (n is JsonObject jo) _cfg.Verbs[key] = ParseStrike(new Obj(this, jo, o.At(key), o.E));
                else o.E.Fail($"{o.At(key)} must be an object");
            }
        }

        private StrikeParams ParseStrike(Obj o)
        {
            var p = new StrikeParams();
            foreach (var key in StrikeParams.Keys)
            {
                var f = StrikeFields.Value[key];
                if (f.FieldType == typeof(float?))
                {
                    if (F(o, key) is { } v) f.SetValue(p, v);
                }
                else if (P2(o, key) is { } pair)
                {
                    f.SetValue(p, pair);
                }
            }
            o.Done();
            return p;
        }

        private void ParseCaps(Obj o, CapsBlock c)
        {
            c.ApexVS = G(o, "apexVS");
            c.ReachHurtbox = G(o, "reachHurtbox");
            c.SkirtHurtbox = G(o, "skirtHurtbox");
            o.Done();
        }

        private void ParseTierModulation(Obj o, TierModulationBlock t)
        {
            t.LimbThicknessPerTier = G(o, "limbThicknessPerTier");
            t.HeadRatioPerTier = G(o, "headRatioPerTier");
            t.StanceWidthPerTier = G(o, "stanceWidthPerTier");
            if (Child(o, "archetype", Need.Exp) is { } ar)
            {
                foreach (var (name, n) in Entries(ar))
                {
                    if (n is not JsonObject jo)
                    {
                        ar.E.Fail($"{ar.At(name)} must be an object");
                        continue;
                    }
                    var ao = new Obj(this, jo, ar.At(name), ar.E);
                    t.Archetype[name] = new ArchetypeParams { RotJitterDeg = GP(ao, "rotJitterDeg") };
                    ao.Done();
                }
            }
            t.CountPerTier = G(o, "countPerTier");
            o.Done();
        }

        private void ParseLexicon(Obj o, LexiconBlock l)
        {
            if (Child(o, "planVotes", Need.Req) is { } pv)
            {
                l.PlanVotes.Name = F(pv, "name", Need.Req) ?? 0f;
                l.PlanVotes.Id = F(pv, "id", Need.Req) ?? 0f;
                l.PlanVotes.Tag = F(pv, "tag", Need.Req) ?? 0f;
                pv.Done();
            }
            l.PlanPrecedence = SList(o, "planPrecedence", Need.Req) ?? new List<string>();
            // Spec 2.4: "all 8 non-MISS plans, each exactly once". The set of plan names is the plans block's
            // business, which may be only partly authored (wave 1 ships biped alone), so the loader checks the
            // shape it can check without a second copy of the plan list: 8 entries, none repeated.
            if (o.Node.ContainsKey("planPrecedence")
                && (l.PlanPrecedence.Count != 8 || l.PlanPrecedence.Distinct(StringComparer.Ordinal).Count() != l.PlanPrecedence.Count))
                Notice($"[body] lexicon.planPrecedence must name 8 distinct plans, each exactly once (got {string.Join(", ", l.PlanPrecedence)})");
            if (Child(o, "planNouns", Need.Req) is { } pn)
            {
                foreach (var (plan, n) in Entries(pn))
                {
                    var at = pn.At(plan);
                    if (n is not JsonArray arr)
                    {
                        pn.E.Fail($"{at} must be an array");
                        continue;
                    }
                    var nouns = new List<PlanNoun>();
                    for (var i = 0; i < arr.Count; i++)
                    {
                        var item = arr[i];
                        if (item is not null && IsKind(item, JsonValueKind.String))
                        {
                            nouns.Add(new PlanNoun { Noun = item.GetValue<string>() });
                        }
                        else if (item is JsonObject jo)
                        {
                            var no = new Obj(this, jo, $"{at}[{i}]", pn.E);
                            nouns.Add(new PlanNoun
                            {
                                Noun = S(no, "noun", Need.Req) ?? "",
                                Modules = SList(no, "modules") ?? new List<string>(),
                                Note = S(no, "note"),
                            });
                            no.Done();
                        }
                        else pn.E.Fail($"{at}[{i}] must be a noun or {{noun, modules?, note?}}");
                    }
                    l.PlanNouns[plan] = nouns;
                }
            }
            if (Child(o, "moduleNouns", Need.Req) is { } mn)
            {
                foreach (var (noun, n) in Entries(mn))
                {
                    if (n is not null && IsKind(n, JsonValueKind.String))
                    {
                        l.ModuleNouns[noun] = new Dictionary<string, string>(StringComparer.Ordinal) { ["*"] = n.GetValue<string>() };
                    }
                    else if (n is JsonObject jo)
                    {
                        var byPlan = new Dictionary<string, string>(StringComparer.Ordinal);
                        var po = new Obj(this, jo, mn.At(noun), mn.E);
                        foreach (var (plan, v) in Entries(po))
                            if (v is not null && ToS(v, po.At(plan), po.E, out var module)) byPlan[plan] = module;
                            else if (v is null) po.E.Fail($"{po.At(plan)} must be a module id");
                        l.ModuleNouns[noun] = byPlan;
                    }
                    else mn.E.Fail($"{mn.At(noun)} must be a module id or {{plan: module}}");
                }
            }
            if (Child(o, "virtualModules", Need.Req) is { } vm)
            {
                foreach (var (name, n) in Entries(vm))
                {
                    if (n is not JsonObject jo)
                    {
                        vm.E.Fail($"{vm.At(name)} must be an object {{plan: module or null}}");
                        continue;
                    }
                    var byPlan = new Dictionary<string, string?>(StringComparer.Ordinal);
                    var po = new Obj(this, jo, vm.At(name), vm.E);
                    // null is meaningful here (the plan drops the virtual module with a notice, spec 2.4), so
                    // the entries are read raw rather than through Take, which cannot tell null from absent.
                    foreach (var (plan, v) in Entries(po))
                        if (v is null) byPlan[plan] = null;
                        else if (ToS(v, po.At(plan), po.E, out var module)) byPlan[plan] = module;
                    l.VirtualModules[name] = byPlan;
                }
            }
            if (Child(o, "elementShapes", Need.Req) is { } es)
            {
                foreach (var (shape, n) in Entries(es))
                    if (n is not null && ToS(n, es.At(shape), es.E, out var module)) l.ElementShapes[shape] = module;
                    else if (n is null) es.E.Fail($"{es.At(shape)} must be a module id");
            }
            if (Child(o, "colourWords", Need.Req) is { } cw)
            {
                foreach (var (word, n) in Entries(cw))
                    if (n is not null && ToHex(n, cw.At(word), cw.E, out var c)) l.ColourWords[word] = c;
                    else if (n is null) cw.E.Fail($"{cw.At(word)} must be \"#RRGGBB\"");
            }
            if (Child(o, "negation", Need.Req) is { } ng)
            {
                l.Negation.Suffix = S(ng, "suffix", Need.Req) ?? "";
                l.Negation.Phrases = SList(ng, "phrases", Need.Req) ?? new List<string>();
                ng.Done();
            }
            o.Done();
        }

        private void ParseAbilities(Obj o)
        {
            // null is the table's "none" (adds nothing, prints nothing, spec 2.4), so it is stored, not skipped:
            // an id the object lists as null is mapped; an id it does not list is the resolver's counted notice.
            // {module, scale} is the reference form that carries a size lever (see ModuleDef.PlanScale).
            foreach (var (id, n) in Entries(o))
            {
                if (n is null) _cfg.Abilities[id] = null;
                else if (n is JsonObject jo)
                {
                    var ao = new Obj(this, jo, o.At(id), o.E);
                    var lever = S(ao, "module", Need.Req);
                    var scale = Lever(ao, "scale", Need.Req);
                    ao.Done();
                    if (lever is null) continue;
                    _cfg.Abilities[id] = lever;
                    if (scale is { } k) _cfg.AbilityScale[id] = k;
                }
                else if (ToS(n, o.At(id), o.E, out var module)) _cfg.Abilities[id] = module;
            }
        }

        /// <summary>A module size lever (see ModuleDef.PlanScale): a finite number above 0. 0 or a negative factor
        /// would collapse or mirror the module, so it fails the entry instead of drawing it.</summary>
        private float? Lever(Obj o, string key, Need need)
        {
            var k = F(o, key, need);
            if (k is null) return null;
            if (float.IsFinite(k.Value) && k.Value > 0f) return k;
            o.E.Fail($"{o.At(key)} must be a number above 0 (a module scale lever), got {k.Value.ToString(CultureInfo.InvariantCulture)}");
            return null;
        }

        /// <summary>A list of module references in the plain-or-lever form: each entry an id, or {id, scale}. The ids
        /// come back in order; each lever lands in <paramref name="scales"/> by id, and one id given two different
        /// levers in the same block fails (which one a body got would depend on the rung it came from).</summary>
        private List<string>? ModuleIdList(Obj o, string key, Need need, Dictionary<string, float> scales)
        {
            if (Arr(o, key, need) is not { } arr) return null;
            var list = new List<string>();
            for (var i = 0; i < arr.Count; i++)
            {
                var where = $"{o.At(key)}[{i}]";
                var n = arr[i];
                if (n is not null && IsKind(n, JsonValueKind.String)) { list.Add(n.GetValue<string>()); continue; }
                if (n is not JsonObject jo) { o.E.Fail($"{where} must be a module id or {{id, scale}}"); continue; }
                var mo = new Obj(this, jo, where, o.E);
                var id = S(mo, "id", Need.Req);
                var k = Lever(mo, "scale", Need.Req);
                mo.Done();
                if (id is null) continue;
                list.Add(id);
                if (k is not { } kv) continue;
                if (scales.TryGetValue(id, out var had) && had != kv)
                    o.E.Fail($"{where} gives module '{id}' scale {kv.ToString(CultureInfo.InvariantCulture)}, but an earlier entry gave it {had.ToString(CultureInfo.InvariantCulture)}");
                else scales[id] = kv;
            }
            return list;
        }

        // ---- entries ------------------------------------------------------------------------------------

        private void ParsePlans(Obj map, string file)
        {
            foreach (var (id, n) in Entries(map))
            {
                var e = new Entry();
                var plan = new PlanDef();
                if (n is JsonObject jo) ParsePlan(new Obj(this, jo, $"plans {id}", e), plan);
                else e.Fail($"plans {id} must be an object");
                // Both copies of a duplicated plan are wrong; the slot keeps the first, marked invalid with both
                // files named, so every body that needs the plan MISSes loudly instead of picking one silently.
                if (_cfg.Plans.ContainsKey(id))
                {
                    _plans[id].Fail($"duplicate plan id '{id}' in {_planFiles[id]} and {file}");
                    continue;
                }
                _cfg.Plans[id] = plan;
                _plans[id] = e;
                _planFiles[id] = file;
            }
        }

        private void ParsePlan(Obj o, PlanDef p)
        {
            var ctx = new PartCtx(false, false);
            p.Units = UnitsToken(o, "units", Need.Req) ?? "";
            p.Fit = F(o, "fit", Need.Req) ?? 0f;
            p.Gait = En<GaitKind>(o, "gait", Need.Req, Case.Lower) ?? GaitKind.None;
            p.Idle = En<IdleVerb>(o, "idle", Need.Req, Case.Pascal) ?? default;
            p.Death = En<DeathVerb>(o, "death", Need.Req, Case.Pascal) ?? default;
            if (Child(o, "limits", Need.Opt) is { } li) p.Limits = LimitMap(li, everyRole: false);
            if (Child(o, "stances", Need.Opt) is { } st)
            {
                foreach (var (name, n) in Entries(st))
                {
                    if (n is not JsonObject jo)
                    {
                        st.E.Fail($"{st.At(name)} must be an object");
                        continue;
                    }
                    var so = new Obj(this, jo, st.At(name), st.E);
                    var stance = new StanceDef { Bones = BoneList(so, "bones", Need.Req, ctx) ?? new List<BoneSpec>() };
                    if (Child(so, "thickness", Need.Opt) is { } th)
                    {
                        foreach (var (k, v) in Entries(th))
                        {
                            if (!TryEnum<BoneRole>(k, Case.Pascal, out var role)) UnknownKey(th, k);
                            else if (v is not null && ToF(v, th.At(k), th.E, out var f)) stance.Thickness[role] = f;
                            else if (v is null) th.E.Fail($"{th.At(k)} must be a number");
                        }
                    }
                    so.Done();
                    p.Stances[name] = stance;
                }
            }
            if (Child(o, "default", Need.Req) is { } d) p.Default = ParsePlanDefault(d);
            p.ScaleBones = FloatMap(o, "scaleBones") ?? new Dictionary<string, float>(StringComparer.Ordinal);
            p.Modules = ModuleRefs(o, "modules") ?? new List<ModuleRef>();
            p.Remove = SList(o, "remove") ?? new List<string>();
            p.Sockets = SocketMap(o, "sockets") ?? new Dictionary<BodySocket, SocketSpec>();
            if (Child(o, "required", Need.Req) is { } rq)
            {
                foreach (var name in SList(rq, "roles", Need.Req) ?? new List<string>())
                    if (TryEnum<BoneRole>(name, Case.Pascal, out var role)) p.Required.Roles.Add(role);
                    else rq.E.Fail($"{rq.At("roles")} '{name}' is not one of {EnumNames<BoneRole>(Case.Pascal)}");
                foreach (var name in SList(rq, "sockets", Need.Req) ?? new List<string>())
                    if (BodySockets.TryParse(name, out var s)) p.Required.Sockets.Add(s);
                    else rq.E.Fail($"{rq.At("sockets")} '{name}' is not a socket name");
                rq.Done();
            }
            o.Done();
        }

        /// <summary>
        /// A plan default: the copy form {from, keep, roleMap, dropBones?, addBones?, addParts?} or the explicit
        /// form {bones?, parts?} (spec 2.4). Every key of both forms is read, so a mixed default reports the mix
        /// once as its invalid reason instead of burying it under unknown-key notices.
        /// </summary>
        private PlanDefault ParsePlanDefault(Obj d)
        {
            var ctx = new PartCtx(false, false);
            var copyKeys = new[] { "from", "keep", "roleMap", "dropBones", "addBones", "addParts" }.Where(d.Present).ToList();
            var explicitKeys = new[] { "bones", "parts" }.Where(d.Present).ToList();
            var pd = new PlanDefault
            {
                From = S(d, "from"),
                Keep = SList(d, "keep") ?? new List<string>(),
                DropBones = SList(d, "dropBones") ?? new List<string>(),
            };
            if (Child(d, "roleMap", Need.Opt) is { } rm)
                foreach (var (k, n) in Entries(rm))
                    if (n is not null && ToS(n, rm.At(k), rm.E, out var role)) pd.RoleMap[k] = role;
                    else if (n is null) rm.E.Fail($"{rm.At(k)} must be a role name");
            pd.AddBones = BoneList(d, "addBones", Need.Opt, ctx) ?? new List<BoneSpec>();
            pd.AddParts = PartList(d, "addParts", Need.Opt, ctx) ?? new List<PartSpec>();
            pd.Bones = BoneList(d, "bones", Need.Opt, ctx) ?? new List<BoneSpec>();
            pd.Parts = PartList(d, "parts", Need.Opt, ctx) ?? new List<PartSpec>();
            if (copyKeys.Count > 0 && explicitKeys.Count > 0)
            {
                d.E.Fail($"{d.Path} mixes the copy form ({string.Join(", ", copyKeys)}) with the explicit form ({string.Join(", ", explicitKeys)})");
            }
            else if (copyKeys.Count > 0)
            {
                // "roleMap is required" (spec 2.4): without it the copied parts would reference a species' private
                // swatch keys (white, pink, pupil) that no category defines, and every derived body would MISS.
                foreach (var k in new[] { "from", "keep", "roleMap" })
                    if (!copyKeys.Contains(k)) d.E.Fail($"missing required key '{k}' in {d.Path}");
            }
            else if (explicitKeys.Count == 0)
            {
                d.E.Fail($"{d.Path} must be {{from, keep, roleMap, ...}} or {{bones, parts}}");
            }
            d.Done();
            return pd;
        }

        private void ParseModules(Obj map)
        {
            foreach (var (id, n) in Entries(map))
            {
                var e = new Entry();
                var m = new ModuleDef();
                if (n is JsonObject jo) ParseModule(new Obj(this, jo, $"modules {id}", e), m);
                else e.Fail($"modules {id} must be an object");
                _cfg.Modules[id] = m;
                _modules[id] = e;
            }
        }

        private void ParseModule(Obj o, ModuleDef m)
        {
            var ctx = new PartCtx(true, false);
            m.Plans = SList(o, "plans", Need.Req) ?? new List<string>();
            foreach (var name in SList(o, "requires") ?? new List<string>())
                if (TryEnum<BoneRole>(name, Case.Pascal, out var role)) m.Requires.Add(role);
                else o.E.Fail($"{o.At("requires")} '{name}' is not one of {EnumNames<BoneRole>(Case.Pascal)}");
            if (Get(o, "anchor", Need.Req) is { } an) m.Anchor = Anchor(an, o.At("anchor"), o.E, allowPolyline: true);
            m.Bones = BoneList(o, "bones", Need.Opt, ctx) ?? new List<BoneSpec>();
            m.Parts = PartList(o, "parts", Need.Opt, ctx) ?? new List<PartSpec>();
            if (Child(o, "palette", Need.Opt) is { } pal)
            {
                foreach (var (role, n) in Entries(pal))
                {
                    if (!PaletteRoles.Contains(role))
                    {
                        UnknownKey(pal, role);
                        continue;
                    }
                    if (n is JsonObject jo) m.Palette[role] = Swatch(new Obj(this, jo, pal.At(role), pal.E), literal: false);
                    else pal.E.Fail($"{pal.At(role)} must be an object");
                }
            }
            m.Sockets = SocketMap(o, "sockets") ?? new Dictionary<BodySocket, SocketSpec>();
            m.ScaleBones = FloatMap(o, "scaleBones") ?? new Dictionary<string, float>(StringComparer.Ordinal);
            m.Remove = SList(o, "remove") ?? new List<string>();
            if (Child(o, "set", Need.Opt) is { } set) m.Set = ParseSet(set);
            if (Child(o, "planScale", Need.Opt) is { } ps)
            {
                // A lever for a plan the module does not list would never act: a designer's edit that silently
                // changes nothing, so it fails the module instead.
                foreach (var (plan, _) in Entries(ps))
                {
                    if (Lever(ps, plan, Need.Req) is not { } k) continue;
                    if (!m.Plans.Contains(plan, StringComparer.Ordinal))
                        ps.E.Fail($"{ps.At(plan)}: the module's plans [{string.Join(", ", m.Plans)}] do not include '{plan}', so this lever would never act");
                    else m.PlanScale[plan] = k;
                }
                ps.Done();
            }
            o.Done();
        }

        /// <summary>
        /// A module anchor (spec 2.4): {bone, s|ctrl, off?} | {socket, off?} | {ground: true, off?} |
        /// {polyline: [point anchors]} | "none". Exactly one form; a bone anchor names exactly one of s and ctrl.
        /// </summary>
        private ModuleAnchor Anchor(JsonNode n, string at, Entry e, bool allowPolyline)
        {
            if (IsKind(n, JsonValueKind.String))
            {
                if (n.GetValue<string>() == "none") return new ModuleAnchor { None = true };
                e.Fail($"{at} must be an anchor object or \"none\"");
                return new ModuleAnchor();
            }
            if (n is not JsonObject jo)
            {
                e.Fail($"{at} must be an anchor object or \"none\"");
                return new ModuleAnchor();
            }
            var o = new Obj(this, jo, at, e);
            var a = new ModuleAnchor { Bone = S(o, "bone"), S = F(o, "s"), Ctrl = I(o, "ctrl") };
            var socket = S(o, "socket");
            if (socket is not null)
            {
                if (BodySockets.TryParse(socket, out var s)) a.Socket = s;
                else e.Fail($"{o.At("socket")} '{socket}' is not a socket name");
            }
            a.Ground = B(o, "ground") ?? false;
            var hasOff = o.Present("off");
            a.Off = V3(o, "off") ?? Vector3.Zero;
            var hasPolyline = false;
            if (Get(o, "polyline", Need.Opt) is { } pl)
            {
                hasPolyline = true;
                if (!allowPolyline) e.Fail($"{at}: a polyline point cannot itself be a polyline");
                else if (pl is not JsonArray arr || arr.Count == 0) e.Fail($"{at}.polyline must be a non-empty array of point anchors");
                else
                {
                    a.Polyline = new List<ModuleAnchor>();
                    for (var i = 0; i < arr.Count; i++)
                    {
                        var where = $"{at}.polyline[{i}]";
                        if (arr[i] is not { } pn)
                        {
                            e.Fail($"{where} must be a point anchor");
                            continue;
                        }
                        var point = Anchor(pn, where, e, allowPolyline: false);
                        if (point.None) e.Fail($"{where} must be a point anchor, not \"none\"");
                        a.Polyline.Add(point);
                    }
                }
            }
            var forms = (a.Bone is not null ? 1 : 0) + (socket is not null ? 1 : 0) + (a.Ground ? 1 : 0) + (hasPolyline ? 1 : 0);
            if (forms != 1)
                e.Fail($"{at} must be exactly one of {{bone, s|ctrl, off}}, {{socket, off}}, {{ground: true, off}}, {{polyline}} or \"none\"");
            if (a.Bone is not null && (a.S is null) == (a.Ctrl is null))
                e.Fail($"{at}: a bone anchor names exactly one of 's' and 'ctrl'");
            if (a.Bone is null && (a.S is not null || a.Ctrl is not null))
                e.Fail($"{at}: 's' and 'ctrl' belong to a bone anchor");
            if (hasPolyline && hasOff) e.Fail($"{at}: a polyline anchor takes no 'off' (each point carries its own)");
            o.Done();
            return a;
        }

        private void ParseCategories(Obj map)
        {
            foreach (var (id, n) in Entries(map))
            {
                var e = new Entry();
                var c = new CategoryDef();
                if (n is JsonObject jo) ParseCategory(new Obj(this, jo, $"categories {id}", e), c);
                else e.Fail($"categories {id} must be an object");
                _cfg.Categories[id] = c;
                _categories[id] = e;
            }
        }

        private void ParseCategory(Obj o, CategoryDef c)
        {
            c.Plan = S(o, "plan", Need.Req) ?? "";
            c.Stance = S(o, "stance", Need.Req) ?? "";
            if (Get(o, "archetype", Need.Req) is { } ar)
            {
                if (IsKind(ar, JsonValueKind.String)) c.Archetype.Name = ar.GetValue<string>();
                else if (ar is JsonObject jo)
                {
                    var ao = new Obj(this, jo, o.At("archetype"), o.E);
                    if (B(ao, "element", Need.Req) is { } el && !el) o.E.Fail($"{ao.At("element")} must be true (the element form)");
                    c.Archetype.Element = true;
                    c.Archetype.Fallback = S(ao, "fallback", Need.Req);
                    ao.Done();
                }
                else o.E.Fail($"{o.At("archetype")} must be an archetype name or {{element: true, fallback}}");
            }
            c.Idle = En<IdleVerb>(o, "idle", Need.Req, Case.Pascal) ?? default;
            c.Death = En<DeathVerb>(o, "death", Need.Req, Case.Pascal) ?? default;
            if (Child(o, "palette", Need.Req) is { } pal) CategoryPalette(pal, c.Palette);
            if (Child(o, "ladder", Need.Req) is { } la)
            {
                // Cumulative by tier (spec 2.4): all four rungs are required, because a missing "3" would give
                // every T3 enemy of the category a T2 body with no sign anything was skipped.
                // An entry is a module id or {id, scale} (the size lever, see ModuleDef.PlanScale).
                for (var t = 1; t <= 4; t++)
                    c.Ladder[t] = ModuleIdList(la, t.ToString(CultureInfo.InvariantCulture), Need.Req, c.LadderScale) ?? new List<string>();
                la.Done();
            }
            if (Child(o, "defaultStrike", Need.Req) is { } ds)
            {
                var prefs = new List<BodySocket>();
                foreach (var name in SList(ds, "prefs", Need.Req, min: 1) ?? new List<string>())
                    if (BodySockets.TryParse(name, out var s)) prefs.Add(s);
                    else ds.E.Fail($"{ds.At("prefs")} '{name}' is not a socket name");
                c.DefaultStrike.Prefs = prefs.ToArray();
                var style = En<StrikeStyle>(ds, "style", Need.Req, Case.Pascal);
                if (style == StrikeStyle.None) ds.E.Fail($"{ds.At("style")} cannot be None");
                c.DefaultStrike.Style = style ?? StrikeStyle.None;
                ds.Done();
            }
            o.Done();
        }

        /// <summary>
        /// A category palette: all 12 roles, each exactly one of the literal, alias and element forms (spec 2.4).
        /// An alias names a role; an alias chain that returns to where it started, or leaves the 12, invalidates
        /// the row (spec 2.4). glow and flame fix their material and emission, so an entry there sets only the
        /// colour, and a material key on one is reported, never silently honoured or silently dropped.
        /// </summary>
        private void CategoryPalette(Obj pal, Dictionary<string, PaletteEntry> dst)
        {
            foreach (var (role, n) in Entries(pal))
            {
                if (!PaletteRoles.Contains(role))
                {
                    UnknownKey(pal, role);
                    continue;
                }
                if (n is not JsonObject jo)
                {
                    pal.E.Fail($"{pal.At(role)} must be an object");
                    continue;
                }
                dst[role] = CategorySwatch(new Obj(this, jo, pal.At(role), pal.E), role);
            }
            var missing = PaletteRoles.Where(r => !pal.Node.ContainsKey(r)).ToList();
            if (missing.Count > 0)
                pal.E.Fail($"{pal.Path} is missing roles {string.Join(", ", missing)} (every category defines all 12, D38)");
            foreach (var role in PaletteRoles)
            {
                if (!dst.TryGetValue(role, out var cur)) continue;
                var chain = new List<string> { role };
                var cycle = false;
                while (cur.Alias is { } next && dst.ContainsKey(next))
                {
                    if (chain.Contains(next))
                    {
                        chain.Add(next);
                        cycle = true;
                        break;
                    }
                    chain.Add(next);
                    cur = dst[next];
                }
                if (cycle)
                {
                    pal.E.Fail($"{pal.Path} has an alias cycle {string.Join(" -> ", chain)}");
                    break;
                }
            }
        }

        private PaletteEntry CategorySwatch(Obj o, string role)
        {
            var p = new PaletteEntry();
            var literal = o.Present("hex");
            var alias = o.Present("alias");
            var element = o.Present("element");
            if ((literal ? 1 : 0) + (alias ? 1 : 0) + (element ? 1 : 0) != 1)
            {
                o.E.Fail($"{o.Path} must be exactly one of a literal {{hex, mat}}, an alias {{alias}} or an element {{element: true}} entry");
                o.TakeAll();
                return p;
            }
            var fixedMat = FixedMaterialRole(role);
            if (literal)
            {
                p.Hex = Hex(o, "hex", Need.Req);
                if (!fixedMat) ReadSwatchNumbers(o, p, matNeed: Need.Req);
            }
            else if (alias)
            {
                p.Alias = S(o, "alias", Need.Req);
                if (p.Alias is { } a && !PaletteRoles.Contains(a)) o.E.Fail($"{o.At("alias")} '{a}' is not one of the 12 palette roles");
                p.Value = F(o, "value");
            }
            else
            {
                if (B(o, "element", Need.Req) is { } el && !el) o.E.Fail($"{o.At("element")} must be true (the element form)");
                p.Element = true;
                p.Fallback = Hex(o, "fallback");
                p.Desat = F(o, "desat");
                if (!fixedMat)
                {
                    p.Mat = En<MatClass>(o, "mat", Need.Req, Case.Lower);
                    p.Emit = F(o, "emit");
                }
            }
            if (fixedMat)
            {
                foreach (var k in new[] { "mat", "emit", "rough", "spec", "metal", "back" })
                    if (o.Node.ContainsKey(k))
                    {
                        o.Take(k);
                        Notice($"[body] key '{k}' in {o.Path} is ignored: {role} fixes its material and emission (spec 2.4)");
                    }
            }
            else if (p.Mat == MatClass.Flame && !(p.Emit > 0f))
            {
                // Spec 2.4 shading: a flame swatch must have emit > 0 (validation). The flame role is fixed at emit
                // 1.0, but any other role may name mat "flame" in its literal or element form, and an additive
                // surface with zero emission draws nothing - the defect the species check rejects, category side.
                o.E.Fail($"{o.Path} is a flame swatch with emit {p.Emit ?? 0f}; a flame swatch must have emit > 0 (spec 2.4, D37)");
            }
            o.Done();
            return p;
        }

        private static bool FixedMaterialRole(string role) => role is "glow" or "flame";

        /// <summary>mat plus the optional per-swatch overrides of the class values (App. A "Palette entries").</summary>
        private void ReadSwatchNumbers(Obj o, PaletteEntry p, Need matNeed)
        {
            p.Mat = En<MatClass>(o, "mat", matNeed, Case.Lower);
            p.Emit = F(o, "emit");
            p.Rough = F(o, "rough");
            p.Spec = F(o, "spec");
            p.Metal = F(o, "metal");
            p.Back = F(o, "back");
        }

        /// <summary>A species palette swatch (literal: hex and mat required) or a module's role edit (literal:
        /// false, every key optional: "eye.emit = 0.9"). A Flame swatch must emit (spec 2.4 shading: "emit must
        /// be > 0 (validation)"): an additive surface with zero emission draws nothing at all.</summary>
        private PaletteEntry Swatch(Obj o, bool literal)
        {
            var p = new PaletteEntry { Hex = Hex(o, "hex", literal ? Need.Req : Need.Opt) };
            ReadSwatchNumbers(o, p, literal ? Need.Req : Need.Opt);
            // A module edit is partial (it may set mat alone and keep the role's emission), so only an edit that
            // names both a flame material and a non-positive emit is provably dark here.
            if (p.Mat == MatClass.Flame && (literal ? !(p.Emit > 0f) : p.Emit is { } edit && !(edit > 0f)))
                o.E.Fail($"{o.Path} is a flame swatch with emit {p.Emit ?? 0f}; a flame swatch must have emit > 0 (spec 2.4, D37)");
            o.Done();
            return p;
        }

        private void ParseFamilies(Obj map)
        {
            foreach (var (id, n) in Entries(map))
            {
                var e = new Entry();
                var f = new FamilyDef();
                if (n is JsonObject jo)
                {
                    var o = new Obj(this, jo, $"families {id}", e);
                    f.Categories = SList(o, "categories", Need.Req, min: 1) ?? new List<string>();
                    f.Nouns = SList(o, "nouns", Need.Req, min: 1) ?? new List<string>();
                    // The resolver's tokens are lower-cased letters (spec 2.10 "split on every character that is not
                    // a letter"), so a noun with any other character could never match: it is a defect, not a noun.
                    foreach (var noun in f.Nouns)
                        if (noun.Length == 0 || noun.Any(ch => ch < 'a' || ch > 'z'))
                            e.Fail($"{o.At("nouns")} '{noun}' must be lower-case letters only (it could never match a token)");
                    if (Arr(o, "members", Need.Req, min: 1) is { } members)
                    {
                        for (var i = 0; i < members.Count; i++)
                        {
                            var where = $"{o.At("members")}[{i}]";
                            if (members[i] is not JsonObject mo)
                            {
                                e.Fail($"{where} must be {{row, tier}}");
                                continue;
                            }
                            var mobj = new Obj(this, mo, where, e);
                            var row = S(mobj, "row", Need.Req);
                            var tier = I(mobj, "tier", Need.Req);
                            mobj.Done();
                            if (row is not null && tier is { } t) f.Members.Add(new FamilyMember(row, t));
                        }
                    }
                    o.Done();
                }
                else e.Fail($"families {id} must be an object");
                _cfg.Families[id] = f;
                _families[id] = e;
            }
        }

        private void ParseSpeciesMap(Obj map, string file)
        {
            foreach (var (id, n) in Entries(map))
            {
                var e = new Entry();
                var row = new SpeciesRow { SourceFile = file };
                if (n is JsonObject jo) ParseSpecies(new Obj(this, jo, $"species {id}", e), row);
                else e.Fail($"species {id} must be an object");
                // Spec 2.3: a duplicate EnemyId across species files marks BOTH invalid. The slot keeps the first
                // row with a reason naming both files; the second is never reachable, so it is invalid by absence.
                if (_cfg.Species.TryGetValue(id, out var first))
                {
                    _species[id].Fail($"duplicate EnemyId '{id}' in {first.SourceFile} and {file}; both rows are invalid (spec 2.3)");
                    continue;
                }
                _cfg.Species[id] = row;
                _species[id] = e;
            }
        }

        /// <summary>
        /// ADDED BY THE PEOPLE BUILD (spec 5.1): one row, parsed and validated exactly as ParseSpeciesMap and
        /// Validate treat a row of a species file - a fresh Entry, ParseSpecies, ValidateSpecies - then marked as
        /// Seal's Mark marks it (every distinct problem joined with "; ", one notice). Nothing is written to
        /// _cfg.Species or _species: the row belongs to its caller, which injects it into the resolver (D26).
        ///
        /// One check is added that a whole-file load leaves to the resolver: a plan this config does not define.
        /// From a species file such a row still loads valid and MISSes later in BodyResolver.PlanOf; here the
        /// caller (the people kit) is promised the row's verdict in InvalidReason (spec 5.1, ResolveRowTests), and
        /// a valid-looking row naming a plan that does not exist is exactly the silent plausible default this
        /// loader exists to refuse. It is checked first because it is the cause of anything ValidateSpecies then
        /// finds (an unknown plan leaves the gait kind unknown, so every leg bone needs a foot).
        /// </summary>
        public SpeciesRow ParseOneSpecies(JsonObject jo, string id, string sourceFile)
        {
            var e = new Entry();
            var row = new SpeciesRow { SourceFile = sourceFile };
            ParseSpecies(new Obj(this, jo, $"species {id}", e), row);
            if (row.Plan is { } plan && !_cfg.Plans.ContainsKey(plan))
                e.Fail($"species {id}.plan names '{plan}', which no plan defines");
            ValidateSpecies(id, row, e);
            if (e.Errors.Count > 0)
            {
                // Mark's own wording and join, so a people row's notice reads like every other invalid row's.
                var reason = string.Join("; ", e.Errors.Distinct(StringComparer.Ordinal));
                row.InvalidReason = reason;
                Notice($"[body] invalid species {id}: {reason}");
            }
            return row;
        }

        /// <summary>
        /// ADDED BY THE PEOPLE BUILD (spec 5.1, 5.2): one part, parsed as a species row's part list parses one
        /// (PartCtx: not a module, not a template), including CheckPart. Throws FormatException naming every
        /// problem, as PatchPart does; the notices go to the caller either way.
        /// </summary>
        public PartSpec ParseOnePart(JsonObject jo, string path, List<string> notices)
        {
            var e = new Entry();
            var spec = ParsePart(jo, path, new PartCtx(false, false), e);
            notices.AddRange(_notices);
            // ParsePart returns null only for a part with no readable kind, and records why; the fallback reason
            // exists so a null can never escape as a part that silently is not there.
            if (spec is null && e.Errors.Count == 0) e.Fail($"{path} has no part kind (kind or gen)");
            if (e.Errors.Count > 0 || spec is null) throw new FormatException(string.Join("; ", e.Errors.Distinct(StringComparer.Ordinal)));
            return spec;
        }

        private void ParseSpecies(Obj o, SpeciesRow r)
        {
            var ctx = new PartCtx(false, false);
            r.Plan = S(o, "plan");
            r.Stance = S(o, "stance");
            r.Units = UnitsToken(o, "units", Need.Opt);
            r.Fit = F(o, "fit");
            r.Idle = En<IdleVerb>(o, "idle", Need.Opt, Case.Pascal);
            r.Death = En<DeathVerb>(o, "death", Need.Opt, Case.Pascal);
            r.Rim = F(o, "rim");
            r.BodySwatch = S(o, "bodySwatch", Need.Req) ?? "";
            if (Child(o, "review", Need.Req) is { } rv)
            {
                var review = new ReviewSpec { Features = SList(rv, "features", Need.Req, min: 1) ?? new List<string>() };
                if (Child(rv, "camera", Need.Req) is { } cam)
                {
                    review.Camera.Az = F(cam, "az", Need.Req) ?? 0f;
                    review.Camera.Pitch = F(cam, "pitch", Need.Req) ?? 0f;
                    review.Camera.Fov = F(cam, "fov", Need.Req) ?? 0f;
                    cam.Done();
                }
                rv.Done();
                r.Review = review;
            }
            if (Child(o, "palette", Need.Opt) is { } pal)
            {
                foreach (var (key, n) in Entries(pal))
                {
                    // D38: "role:<name>" is the recipe's namespace for the 12 category roles, so a row key with a
                    // ':' could collide with one and silently share a swatch.
                    if (key.Contains(':')) pal.E.Fail($"{pal.Path} key '{key}' contains ':' (reserved for role:<name>, D38)");
                    if (n is JsonObject jo) r.Palette[key] = Swatch(new Obj(this, jo, pal.At(key), pal.E), literal: true);
                    else pal.E.Fail($"{pal.At(key)} must be an object");
                }
            }
            r.Bones = BoneList(o, "bones", Need.Opt, ctx);
            r.Parts = PartList(o, "parts", Need.Opt, ctx);
            if (Child(o, "set", Need.Opt) is { } set) r.Set = ParseSet(set);
            r.Add = PartList(o, "add", Need.Opt, ctx) ?? new List<PartSpec>();
            r.Remove = SList(o, "remove") ?? new List<string>();
            r.Modules = ModuleRefs(o, "modules") ?? new List<ModuleRef>();
            r.Sockets = SocketMap(o, "sockets") ?? new Dictionary<BodySocket, SocketSpec>();
            if (Child(o, "gait", Need.Opt) is { } g)
            {
                var t = new GaitTable { Kind = En<GaitKind>(g, "kind", Need.Opt, Case.Lower) };
                foreach (var d in GaitKeyTable) ReadGaitKey(g, t, d.Key, Need.Opt);
                g.Done();
                r.Gait = t;
            }
            o.Done();
        }

        private List<ModuleRef>? ModuleRefs(Obj o, string key)
        {
            if (Arr(o, key, Need.Opt) is not { } arr) return null;
            var list = new List<ModuleRef>();
            for (var i = 0; i < arr.Count; i++)
            {
                var where = $"{o.At(key)}[{i}]";
                var n = arr[i];
                if (n is not null && IsKind(n, JsonValueKind.String))
                {
                    list.Add(new ModuleRef(n.GetValue<string>()));
                }
                else if (n is JsonObject jo)
                {
                    var mo = new Obj(this, jo, where, o.E);
                    var id = S(mo, "id", Need.Req);
                    var count = CountRange(mo, "count", Need.Opt);
                    var scale = Lever(mo, "scale", Need.Opt);
                    mo.Done();
                    if (id is not null) list.Add(new ModuleRef(id, count, scale ?? 1f));
                }
                else o.E.Fail($"{where} must be a module id or {{id, count, scale}}");
            }
            return list;
        }

        private Dictionary<BodySocket, SocketSpec>? SocketMap(Obj o, string key)
        {
            if (Child(o, key, Need.Opt) is not { } m) return null;
            var map = new Dictionary<BodySocket, SocketSpec>();
            foreach (var (name, n) in Entries(m))
            {
                if (!BodySockets.TryParse(name, out var socket))
                {
                    UnknownKey(m, name);
                    continue;
                }
                if (n is JsonObject jo) map[socket] = Socket(new Obj(this, jo, m.At(name), m.E));
                else m.E.Fail($"{m.At(name)} must be an object");
            }
            return map;
        }

        /// <summary>
        /// A socket binding (spec 2.4): {joint, at} | {joint, off} | {joint, bone, s, off?} | {joint, foot: true}
        /// | {bone, tip: true}. Exactly one form, because a binding that carried two would leave the resolver
        /// to pick which point the author meant.
        /// </summary>
        private SocketSpec Socket(Obj o)
        {
            var s = new SocketSpec
            {
                Joint = S(o, "joint"),
                At = V3(o, "at"),
                Off = V3(o, "off"),
                Bone = S(o, "bone"),
                S = F(o, "s"),
                Foot = B(o, "foot") ?? false,
                Tip = B(o, "tip") ?? false,
            };
            var form = o.Path + " must be exactly one of {joint, at}, {joint, off}, {joint, bone, s, off}, {joint, foot: true} or {bone, tip: true}";
            if (s.Tip)
            {
                if (s.Bone is null) o.E.Fail($"missing required key 'bone' in {o.Path}");
                if (s.Joint is not null || s.At is not null || s.Off is not null || s.S is not null || s.Foot) o.E.Fail(form);
            }
            else
            {
                if (s.Joint is null) o.E.Fail($"missing required key 'joint' in {o.Path}");
                var bonePoint = s.Bone is not null || s.S is not null;
                var forms = (s.Foot ? 1 : 0) + (bonePoint ? 1 : 0) + (s.At is not null ? 1 : 0) + (s.Off is not null && !bonePoint ? 1 : 0);
                if (forms != 1 || (s.Foot && s.Off is not null) || (s.At is not null && s.Off is not null)) o.E.Fail(form);
                if (bonePoint && (s.Bone is null || s.S is null)) o.E.Fail($"{o.Path}: the bone form needs both 'bone' and 's'");
            }
            o.Done();
            return s;
        }

        /// <summary>
        /// A "set" block (spec 2.5): kept as raw JSON (the merge needs to know which keys were written, and a
        /// part's kind is known only against its target), but every key is checked now against the keys the
        /// patch parsers can read, so a typo in shipped data is a notice at load, not a surprise at resolve.
        /// The check runs the real readers on a throwaway copy, so it can never accept a key PatchPart rejects.
        /// </summary>
        private SetBlock ParseSet(Obj o)
        {
            var set = new SetBlock();
            if (Child(o, "bones", Need.Opt) is { } bones)
            {
                foreach (var (id, n) in Entries(bones))
                {
                    if (n is not JsonObject jo)
                    {
                        bones.E.Fail($"{bones.At(id)} must be an object");
                        continue;
                    }
                    var probe = new Obj(new Loader(), (JsonObject)jo.DeepClone(), "", new Entry());
                    ReadBoneKeys(probe, new BoneDraft(), readId: false);
                    ReportUnreadPatchKeys(jo, probe.Taken, $"{bones.Path}[{id}]", "id");
                    set.Bones[id] = (JsonObject)jo.DeepClone();
                }
            }
            if (Child(o, "parts", Need.Opt) is { } parts)
            {
                foreach (var (id, n) in Entries(parts))
                {
                    if (n is not JsonObject jo)
                    {
                        parts.E.Fail($"{parts.At(id)} must be an object");
                        continue;
                    }
                    var readable = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var blank in BlankParts())
                    {
                        var probe = new Obj(new Loader(), (JsonObject)jo.DeepClone(), "", new Entry());
                        ApplyPart(probe, blank, new PartCtx(false, false));
                        readable.UnionWith(probe.Taken);
                    }
                    ReportUnreadPatchKeys(jo, readable, $"{parts.Path}[{id}]", "id", "kind", "gen");
                    set.Parts[id] = (JsonObject)jo.DeepClone();
                }
            }
            o.Done();
            return set;
        }

        private void ReportUnreadPatchKeys(JsonObject patch, IReadOnlyCollection<string> readable, string where, params string[] identity)
        {
            foreach (var kv in patch)
            {
                if (kv.Key.StartsWith('_')) continue;
                if (identity.Contains(kv.Key)) Notice($"[body] key '{kv.Key}' cannot be set in {where}: a set entry merges fields into the entry it names");
                else if (!readable.Contains(kv.Key)) Notice($"[body] unknown key '{kv.Key}' in {where}");
            }
        }

        private static IEnumerable<PartSpec> BlankParts() => new PartSpec[]
        {
            new LoftSpec(), new BlobSpec(), new SlabSpec(), new FacetSpec(), new MembraneSpec(),
            new ClumpSpec(), new RadialSpec(), new ScatterSpec(), new TinesSpec(),
        };

        // ---- bones --------------------------------------------------------------------------------------

        private static string Label(JsonObject jo, int index)
            => jo.TryGetPropertyValue("id", out var v) && IsKind(v, JsonValueKind.String) && v!.GetValue<string>().Length > 0
                ? v.GetValue<string>()
                : index.ToString(CultureInfo.InvariantCulture);

        private List<BoneSpec>? BoneList(Obj o, string key, Need need, PartCtx ctx)
        {
            if (Arr(o, key, need) is not { } arr) return null;
            var list = new List<BoneSpec>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not JsonObject jo)
                {
                    o.E.Fail($"{o.At(key)}[{i}] must be an object");
                    continue;
                }
                var path = $"{o.At(key)}[{Label(jo, i)}]";
                var bo = new Obj(this, jo, path, o.E);
                var d = new BoneDraft();
                ReadBoneKeys(bo, d, readId: true);
                bo.Done();
                if (BuildBone(d, null, path, o.E, ctx) is not { } bone) continue;
                // A mirrored bone also claims its .L id, so an authored "leg.L" beside a mirrored "leg.R" collides.
                if (!ids.Add(bone.Def.Id) || (bone.Mirror && !ids.Add(BodyRules.MirrorId(bone.Def.Id))))
                    o.E.Fail($"{o.At(key)} has two bones with the id '{bone.Def.Id}' (counting mirror twins)");
                list.Add(bone);
            }
            return list;
        }

        private void ReadBoneKeys(Obj o, BoneDraft d, bool readId)
        {
            if (readId) d.Id = S(o, "id");
            d.Role = En<BoneRole>(o, "role", Need.Opt, Case.Pascal);
            d.Ctrl = V3Arr(o, "ctrl", Need.Opt, min: 2);
            d.Joints = IArr(o, "joints", Need.Opt, min: 1);
            d.Parent = S(o, "parent");
            d.ParentJoint = I(o, "parentJoint");
            d.Frame = En<FrameMode>(o, "frame", Need.Opt, Case.Lower);
            d.Ref = V3(o, "ref");
            d.Foot = V3(o, "foot");
            if (Get(o, "limits", Need.Opt) is { } ln) d.Limits = LimitList(ln, o.At("limits"), o.E);
            d.Mirror = B(o, "mirror");
            d.ScaleLen = F(o, "scaleLen");
            d.Module = S(o, "module");
        }

        /// <summary>
        /// A bone from a draft: fresh (target null: id, role and ctrl required, the App. A / spec 2.4 defaults
        /// filled) or patched (every absent key keeps the target's value). Then the checks spec 2.4 calls
        /// validation: joints inside ctrl and distinct, a leg-role bone has exactly 3 joints (its IK is two-bone),
        /// a parent names its joint, and a mirrored bone carries an ".R" segment to mirror.
        /// </summary>
        private static BoneSpec? BuildBone(BoneDraft d, BoneSpec? target, string path, Entry e, PartCtx ctx)
        {
            var t = target?.Def;
            if (t is null)
            {
                if (string.IsNullOrEmpty(d.Id)) e.Fail($"missing required key 'id' in {path}");
                if (d.Role is null) e.Fail($"missing required key 'role' in {path}");
                if (d.Ctrl is null) e.Fail($"missing required key 'ctrl' in {path}");
                if (string.IsNullOrEmpty(d.Id) || d.Role is null || d.Ctrl is null) return null;
            }
            var id = t?.Id ?? d.Id!;
            var role = d.Role ?? t!.Role;
            var ctrl = d.Ctrl ?? t!.Ctrl;
            // Default joints: every control index but the last (spec 2.4); the last point is the bone's tip.
            var joints = d.Joints ?? t?.Joints ?? Enumerable.Range(0, ctrl.Length - 1).ToArray();
            // In a module the default parent is the joint the anchor rides (spec 2.4 "@anchor"), which is a joint
            // reference in itself and so needs no parentJoint; a template bone is placed by its generator.
            var parent = d.Parent ?? t?.Parent ?? (ctx.Module && !ctx.Template ? "@anchor" : null);
            var parentJoint = d.ParentJoint ?? t?.ParentJoint ?? 0;
            if (t is null && parent is not null && parent != "@anchor" && d.ParentJoint is null)
                e.Fail($"{path} names parent '{parent}' but no parentJoint (the control index it hangs from)");
            if (parent is null && d.ParentJoint is not null)
                e.Fail($"{path} has a parentJoint but no parent");
            if (parentJoint < 0) e.Fail($"{path}.parentJoint must be >= 0");
            var seen = new HashSet<int>();
            foreach (var j in joints)
            {
                if (j < 0 || j >= ctrl.Length) e.Fail($"{path}.joints {j} is outside ctrl[0..{ctrl.Length - 1}]");
                if (!seen.Add(j)) e.Fail($"{path}.joints lists {j} twice (two joints would share one id)");
            }
            if (BodyRules.IsLegRole(role) && joints.Length != 3)
                e.Fail($"{path} is a {role} bone with {joints.Length} joints; a leg has exactly 3 (hip, knee, ankle: its IK is two-bone, spec 2.4)");
            var mirror = d.Mirror ?? target?.Mirror ?? false;
            if (mirror && BodyRules.MirrorId(id) == id)
                e.Fail($"{path} is mirrored but its id '{id}' has no '.R' segment to become '.L' (spec 2.4)");
            var frame = d.Frame ?? t?.Frame ?? DefaultFrame(role);
            var def = new BoneDef(id, role, parent, parentJoint, ctrl, joints, frame, d.Ref ?? t?.RmfRef ?? new Vector3(1f, 0f, 0f),
                                  d.Foot ?? t?.Foot, d.Module ?? t?.Module, d.Limits ?? t?.Limits, d.ScaleLen ?? t?.ScaleLen ?? 1f);
            return new BoneSpec { Def = def, Mirror = mirror };
        }

        /// <summary>Spec 2.4: sagittal for spine/neck/head/jaw/tail/core roles (midline bones, exactly symmetric,
        /// spec 3.2), otherwise rmf.</summary>
        private static FrameMode DefaultFrame(BoneRole role)
            => role is BoneRole.Spine or BoneRole.Neck or BoneRole.Head or BoneRole.Jaw or BoneRole.Tail or BoneRole.Core
                ? FrameMode.Sagittal
                : FrameMode.Rmf;

        // ---- parts --------------------------------------------------------------------------------------

        private List<PartSpec>? PartList(Obj o, string key, Need need, PartCtx ctx)
        {
            if (Arr(o, key, need) is not { } arr) return null;
            var list = new List<PartSpec>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not JsonObject jo)
                {
                    o.E.Fail($"{o.At(key)}[{i}] must be an object");
                    continue;
                }
                if (ParsePart(jo, $"{o.At(key)}[{Label(jo, i)}]", ctx, o.E) is not { } part) continue;
                if (part.Id.Length > 0 && (!ids.Add(part.Id) || (part.Mirror && !ids.Add(BodyRules.MirrorId(part.Id)))))
                    o.E.Fail($"{o.At(key)} has two parts with the id '{part.Id}' (counting mirror twins)");
                list.Add(part);
            }
            return list;
        }

        private PartSpec? ParsePart(JsonObject jo, string path, PartCtx ctx, Entry e)
        {
            var o = new Obj(this, jo, path, e);
            PartSpec? spec = null;
            if (o.Present("gen"))
            {
                if (o.Present("kind")) e.Fail($"{path} names both 'gen' and 'kind'");
                o.Mark("kind");
                spec = En<BodyGenKind>(o, "gen", Need.Req, Case.Lower) switch
                {
                    BodyGenKind.Clump => new ClumpSpec(),
                    BodyGenKind.Radial => new RadialSpec(),
                    BodyGenKind.Scatter => new ScatterSpec(),
                    BodyGenKind.Tines => new TinesSpec(),
                    _ => null,
                };
            }
            else
            {
                spec = En<PartKind>(o, "kind", Need.Req, Case.Lower) switch
                {
                    PartKind.Loft => new LoftSpec(),
                    PartKind.Blob => new BlobSpec(),
                    PartKind.Slab => new SlabSpec(),
                    PartKind.Facet => new FacetSpec(),
                    PartKind.Membrane => new MembraneSpec(),
                    _ => null,
                };
            }
            if (spec is null)
            {
                // No kind, no geometry: every other key would read as unknown and bury the one real reason.
                o.TakeAll();
                return null;
            }
            RequirePartKeys(o, spec, ctx);
            ApplyPart(o, spec, ctx);
            if (ctx.Module && spec.Rides is null && NeedsRides(spec)) spec.Rides = "@anchor";
            CheckPart(spec, path, e);
            o.Done();
            return spec;
        }

        /// <summary>Loft follows its bone, and scatter / tines sit on a host; every other part and generator
        /// rides a joint (App. A "rides (required unless bone)").</summary>
        private static bool NeedsRides(PartSpec s) => s switch
        {
            LoftSpec l => l.Bone is null,
            ScatterSpec or TinesSpec => false,
            _ => true,
        };

        /// <summary>
        /// The required keys of a fresh part (spec 2.4 "id R, kind R, swatch R, rides unless bone"; App. A lists
        /// each kind's geometry keys and states defaults only for the optional ones, so a geometry key with no
        /// stated default is required - a clump with no dir or a blob with no radii has nothing to draw).
        /// A generator template part is placed by its generator, so it needs no id, swatch, rides or centre.
        /// </summary>
        private void RequirePartKeys(Obj o, PartSpec s, PartCtx ctx)
        {
            void Need(string key)
            {
                if (!o.Present(key)) o.E.Fail($"missing required key '{key}' in {o.Path}");
            }
            if (!ctx.Template)
            {
                Need("id");
                Need("swatch");
            }
            var rides = !ctx.Template && !ctx.Module;
            switch (s)
            {
                case LoftSpec:
                    // bone XOR ctrl is CheckPart's (it must also hold after a patch), so it is reported once.
                    Need("prof");
                    if (rides && !o.Present("bone")) Need("rides");
                    break;
                case BlobSpec:
                    if (!ctx.Template) Need("center");
                    Need("radii");
                    if (rides) Need("rides");
                    break;
                case SlabSpec:
                    if (!ctx.Template) Need("center");
                    Need("half");
                    if (rides) Need("rides");
                    break;
                case FacetSpec:
                    if (!ctx.Template) Need("center");
                    Need("radius");
                    if (rides) Need("rides");
                    break;
                case MembraneSpec:
                    Need("spars");
                    Need("thickness");
                    if (rides) Need("rides");
                    break;
                case ClumpSpec:
                    foreach (var k in new[] { "count", "anchor", "dir", "len", "radius" }) Need(k);
                    if (rides) Need("rides");
                    break;
                case RadialSpec:
                    foreach (var k in new[] { "count", "center", "radius", "template" }) Need(k);
                    if (rides) Need("rides");
                    break;
                case ScatterSpec:
                    foreach (var k in new[] { "count", "host", "template" }) Need(k);
                    break;
                case TinesSpec:
                    foreach (var k in new[] { "host", "at", "side", "len", "radius" }) Need(k);
                    break;
            }
        }

        /// <summary>
        /// Reads every key a part of this kind can carry and assigns the ones present. The same reader serves a
        /// fresh part (after <see cref="RequirePartKeys"/>) and a "set" patch on a copy, so a patch can never
        /// accept a key the loader would reject or spell a value differently. An absent key leaves the field at
        /// its initializer, which is where App. A's defaults live (API decision 9).
        /// </summary>
        private void ApplyPart(Obj o, PartSpec s, PartCtx ctx)
        {
            if (S(o, "id") is { } id) s.Id = id;
            if (S(o, "swatch") is { } sw) s.Swatch = sw;
            if (S(o, "rides") is { } rd) s.Rides = rd;
            if (Child(o, "join", Need.Opt) is { } j)
            {
                var part = S(j, "part", Need.Req);
                var k = F(j, "k", Need.Req);
                j.Done();
                if (part is not null && k is { } kv)
                {
                    s.JoinPart = part;
                    s.JoinK = kv;
                }
            }
            if (En<Fuse>(o, "fuse", Need.Opt, Case.Lower) is { } fu) s.Fuse = fu;
            if (En<PartOp>(o, "op", Need.Opt, Case.Lower) is { } op) s.Op = op;
            if (Arr(o, "regions", Need.Opt) is { } regions)
            {
                var list = new List<RegionRule>();
                for (var i = 0; i < regions.Count; i++)
                    if (Region(regions[i], $"{o.At("regions")}[{i}]", o.E) is { } r) list.Add(r);
                s.Regions = list;
            }
            if (B(o, "mirror") is { } m) s.Mirror = m;
            if (F(o, "sway") is { } sway) s.Sway = sway;
            if (B(o, "lod2") is { } l2) s.Lod2 = l2;
            if (B(o, "skirt") is { } sk) s.Skirt = sk;
            if (S(o, "module") is { } mod) s.Module = mod;
            if (Get(o, "lods", Need.Opt) is { } lods && Levels(lods, o.At("lods"), o.E) is { } mask) s.Lods = mask;

            switch (s)
            {
                case LoftSpec l:
                    if (Get(o, "thetaT", Need.Opt) is { } tt && ThetaSections(tt, o.At("thetaT"), o.E) is { } sections)
                        l.ThetaT = sections;
                    if (S(o, "bone") is { } bone) l.Bone = bone;
                    if (P2(o, "span") is { } span) l.Span = span;
                    if (V3Arr(o, "ctrl", Need.Opt, min: 2) is { } ctrl) l.Ctrl = ctrl;
                    if (Get(o, "prof", Need.Opt) is { } prof && Keys(prof, o.At("prof"), o.E, 3) is { } pk)
                        l.Prof = pk.Select(k => new ProfileKey(k[0], k[1], k[2])).ToArray();
                    if (Get(o, "sag", Need.Opt) is { } sag && Keys(sag, o.At("sag"), o.E, 2) is { } sk2)
                        l.Sag = sk2.Select(k => new SagKey(k[0], k[1])).ToArray();
                    if (Get(o, "caps", Need.Opt) is { } caps)
                    {
                        if (caps is JsonArray ca && ca.Count == 2 && ca[0] is { } c0 && ca[1] is { } c1
                            && ToEnum<CapKind>(c0, o.At("caps") + "[0]", o.E, Case.Lower, out var start)
                            && ToEnum<CapKind>(c1, o.At("caps") + "[1]", o.E, Case.Lower, out var end))
                        {
                            l.CapStart = start;
                            l.CapEnd = end;
                        }
                        else if (caps is not JsonArray { Count: 2 }) o.E.Fail($"{o.At("caps")} must be [start, end] (round|point|flat)");
                    }
                    if (F(o, "superN") is { } n) l.SuperN = n;
                    if (F(o, "flare") is { } fl) l.Flare = fl;
                    if (En<FrameMode>(o, "frame", Need.Opt, Case.Lower) is { } fr) l.Frame = fr;
                    if (V3(o, "ref") is { } rf) l.Ref = rf;
                    break;

                case BlobSpec b:
                    if (Get(o, "center", Need.Opt) is { } cn)
                    {
                        if (cn is JsonObject co)
                        {
                            var bo = new Obj(this, co, o.At("center"), o.E);
                            var cb = S(bo, "bone", Need.Req);
                            var cs = F(bo, "s", Need.Req);
                            var off = V3(bo, "off") ?? Vector3.Zero;
                            bo.Done();
                            if (cb is not null && cs is { } sv)
                            {
                                b.CenterOn = new BonePoint(cb, sv, off);
                                b.Center = Vector3.Zero;
                            }
                        }
                        else if (ToV3(cn, o.At("center"), o.E, out var c))
                        {
                            b.Center = c;
                            b.CenterOn = null;
                        }
                    }
                    if (V3(o, "radii") is { } radii) b.Radii = radii;
                    if (F(o, "e") is { } ev) b.E = ev;
                    if (V3(o, "rot") is { } br) b.Rot = br;
                    break;

                case SlabSpec sl:
                    if (V3(o, "center") is { } slc) sl.Center = slc;
                    if (V3(o, "half") is { } half) sl.Half = half;
                    if (F(o, "bevel") is { } bev) sl.Bevel = bev;
                    if (F(o, "taper") is { } tap) sl.Taper = tap;
                    if (V3(o, "rot") is { } sr) sl.Rot = sr;
                    // H5 (request H5-1): the edge profile. A closed word list, so a misspelt or unbuilt profile is a load
                    // error (D21), never a silent rounded box that looks almost right; the default spelled out reads as
                    // null, so "profile": "round" is the same part, text and cache key as no key (T16). A "set" patch
                    // reads it here too, so it can turn a chamfer back to the default.
                    if (S(o, "profile") is { } pw)
                    {
                        if (BodyGeometry.SlabProfileOf(pw) is not { } pf)
                            o.E.Fail($"{o.At("profile")} '{pw}' is not one of {string.Join("|", BodyGeometry.SlabProfileWords)} (PLAN row H5)");
                        else sl.Profile = pf == BodyGeometry.SlabProfile.Round ? null : pw;
                    }
                    break;

                case FacetSpec f:
                    if (V3(o, "center") is { } fc) f.Center = fc;
                    if (V3(o, "rot") is { } fr2) f.Rot = fr2;
                    if (I(o, "sides") is { } sides) f.Sides = sides;
                    if (F(o, "radius") is { } rad) f.Radius = rad;
                    if (F(o, "halfDepth") is { } hd) f.HalfDepth = hd;
                    if (P2(o, "tip") is { } tip) (f.TipTop, f.TipBottom) = tip;
                    if (F(o, "jitter") is { } jit) f.Jitter = jit;
                    break;

                case MembraneSpec mb:
                    if (Arr(o, "spars", Need.Opt) is { } spars)
                    {
                        if (spars.Count < 2) o.E.Fail($"{o.At("spars")} must hold at least 2 spars");
                        var list = new List<Vector3[]>();
                        for (var i = 0; i < spars.Count; i++)
                            if (spars[i] is { } sp && ToV3Arr(sp, $"{o.At("spars")}[{i}]", o.E, 2, out var pts)) list.Add(pts);
                            else if (spars[i] is null) o.E.Fail($"{o.At("spars")}[{i}] must be an array of points");
                        mb.Spars = list.ToArray();
                    }
                    if (F(o, "thickness") is { } th) mb.Thickness = th;
                    if (Get(o, "scallop", Need.Opt) is { } sc)
                    {
                        if (sc is JsonArray { Count: 2 } sa && sa[0] is { } s0 && sa[1] is { } s1
                            && ToI(s0, o.At("scallop") + "[0]", o.E, out var count) && ToF(s1, o.At("scallop") + "[1]", o.E, out var depth))
                        {
                            mb.ScallopCount = count;
                            mb.ScallopDepth = depth;
                        }
                        else if (sc is not JsonArray { Count: 2 }) o.E.Fail($"{o.At("scallop")} must be [count, depth]");
                    }
                    if (F(o, "sag") is { } msag) mb.Sag = msag;
                    break;

                case ClumpSpec cl:
                    if (CountRange(o, "count", Need.Opt) is { } ccount) cl.Count = ccount;
                    if (Get(o, "anchor", Need.Opt) is { } anchor)
                    {
                        if (IsKind(anchor, JsonValueKind.String) && anchor.GetValue<string>() == "@anchor")
                        {
                            // "A clump whose anchor is the string @anchor takes the resolved polyline" (spec 2.4):
                            // only a module has a resolved anchor to take.
                            if (!ctx.Module) o.E.Fail($"{o.At("anchor")} \"@anchor\" is only meaningful inside a module");
                            cl.AnchorFromModule = true;
                            cl.Anchor = Array.Empty<Vector3>();
                        }
                        else if (ToV3Arr(anchor, o.At("anchor"), o.E, 1, out var pts))
                        {
                            cl.Anchor = pts;
                            cl.AnchorFromModule = false;
                        }
                    }
                    if (F(o, "lateral") is { } lat) cl.Lateral = lat;
                    if (V3(o, "dir") is { } dir) cl.Dir = dir;
                    if (V3(o, "dirTo") is { } dirTo) cl.DirTo = dirTo;
                    if (F(o, "fanZ") is { } fan) cl.FanZ = fan;
                    if (F(o, "spreadDeg") is { } spr) cl.SpreadDeg = spr;
                    if (Get(o, "len", Need.Opt) is { } len)
                    {
                        // One number is a constant length; [a, b] is ALWAYS the ramp from a at u = 0 to b at u = 1
                        // along the anchor polyline, never a random pick (spec 2.5).
                        if (IsKind(len, JsonValueKind.Number))
                        {
                            if (ToF(len, o.At("len"), o.E, out var lv)) cl.Len = (lv, lv);
                        }
                        else if (ToPair(len, o.At("len"), o.E, out var lr)) cl.Len = lr;
                    }
                    if (F(o, "bump") is { } bump) cl.Bump = bump;
                    if (F(o, "falloff") is { } fall) cl.Falloff = fall;
                    if (F(o, "radius") is { } crad) cl.Radius = crad;
                    if (F(o, "flat") is { } flat) cl.Flat = flat;
                    if (F(o, "sag") is { } csag) cl.Sag = csag;
                    if (V3(o, "ref") is { } cref) cl.Ref = cref;
                    if (S(o, "host") is { } chost) cl.Host = chost;
                    break;

                case RadialSpec ra:
                    if (CountRange(o, "count", Need.Opt) is { } rcount) ra.Count = rcount;
                    if (V3(o, "center") is { } rc) ra.Center = rc;
                    if (V3(o, "axis") is { } ax) ra.Axis = ax;
                    if (F(o, "radius") is { } rrad) ra.Radius = rrad;
                    if (F(o, "y") is { } ry) ra.Y = ry;
                    if (P2(o, "arc") is { } arc) ra.Arc = arc;
                    if (F(o, "jitter") is { } rjit) ra.Jitter = rjit;
                    if (F(o, "sizeJitter") is { } sj) ra.SizeJitter = sj;
                    if (P2(o, "lenJitter") is { } lj) ra.LenJitter = lj;
                    if (Get(o, "template", Need.Opt) is { } rt && Template(rt, o.At("template"), ctx, o.E) is { } rtemp) ra.Template = rtemp;
                    if (Child(o, "group", Need.Opt) is { } grp)
                    {
                        var name = S(grp, "name", Need.Req);
                        var k = F(grp, "k", Need.Req);
                        grp.Done();
                        if (name is not null && k is { } gk) ra.Group = (name, gk);
                    }
                    break;

                case ScatterSpec sc2:
                    if (CountRange(o, "count", Need.Opt) is { } scount) sc2.Count = scount;
                    if (S(o, "host") is { } shost) sc2.Host = shost;
                    if (Child(o, "where", Need.Opt) is { } where) sc2.Where = When(where);
                    if (Get(o, "template", Need.Opt) is { } st && Template(st, o.At("template"), ctx, o.E) is { } stemp) sc2.Template = stemp;
                    if (P2(o, "size") is { } size) sc2.Size = size;
                    if (P2(o, "sink") is { } sink) sc2.Sink = sink;
                    break;

                case TinesSpec ti:
                    if (S(o, "host") is { } thost) ti.Host = thost;
                    if (FArr(o, "at", Need.Opt, min: 1) is { } tat) ti.At = tat;
                    if (V3(o, "side") is { } side) ti.Side = side;
                    if (FArr(o, "len", Need.Opt, min: 1) is { } tlen) ti.Len = tlen;
                    if (P2(o, "radius") is { } trad) ti.Radius = trad;
                    break;
            }
        }

        /// <summary>
        /// Checks that hold after any write, fresh or patched: a loft follows a bone OR carries ctrl; a mirrored
        /// part has an ".R" to mirror; Subtract is MASS only (spec 2.2 PartOp, D3), so it cannot sit on a part the
        /// mesher always meshes as DETAIL (facet, membrane, fuse detail) or on a generator's copies; a facet has at
        /// least 3 sides; tines have at most one length per tine (fewer are a ramp, API decision 27).
        /// </summary>
        private static void CheckPart(PartSpec s, string path, Entry e)
        {
            if (s is LoftSpec l && (l.Bone is null) == (l.Ctrl is null))
                e.Fail($"{path} is a loft with {(l.Bone is null ? "neither 'bone' nor 'ctrl'" : "both 'bone' and 'ctrl'")} (App. A: one or the other)");
            if (s.Mirror && s.Id.Length > 0 && BodyRules.MirrorId(s.Id) == s.Id)
                e.Fail($"{path} is mirrored but its id '{s.Id}' has no '.R' segment to become '.L' (spec 2.4)");
            if (s.Op == PartOp.Subtract && (s.Fuse == Fuse.Detail || s is FacetSpec or MembraneSpec or GenSpec))
                e.Fail($"{path} subtracts, and subtract is MASS only (spec 2.2); a {(s is GenSpec g ? g.Gen.ToString().ToLowerInvariant() : s.Fuse == Fuse.Detail ? "detail" : s.GetType().Name.Replace("Spec", "").ToLowerInvariant())} part is never MASS");
            // Spec 3.3: a Subtract part's join names the part it carves and its k is the carve's k_s, so "join is
            // required on a Subtract part (validation)" - without it the mesher has nothing to carve and no k.
            if (s.Op == PartOp.Subtract && s.JoinPart is null)
                e.Fail($"{path} subtracts but names no join {{part, k}}; a Subtract part's join is the part it carves (spec 3.3)");
            if (s is FacetSpec f && f.Sides < 3) e.Fail($"{path}.sides must be >= 3");
            if (s is TinesSpec t && t.Len.Length > t.At.Length)
                e.Fail($"{path} has {t.Len.Length} lengths for {t.At.Length} tines (one per tine, or fewer as a ramp)");
        }

        /// <summary>
        /// ADDED BY THE PEOPLE BUILD (D175; F2c): a part's <c>lods</c> level mask. Two spellings are read, because the
        /// spec writes it both ways (T94's <c>lods: [h, 0]</c>, API.md's "a string of hv012 letters"): an array of
        /// one-letter strings or one string of letters. Both normalise to one canonical string, so they hash alike; any
        /// other letter, a repeat or an empty mask fails the part (a part meshed at no level is an authoring error).
        /// </summary>
        private static string? Levels(JsonNode n, string at, Entry e)
        {
            var letters = new List<char>();
            if (IsKind(n, JsonValueKind.String)) letters.AddRange(n.GetValue<string>());
            else if (n is JsonArray a)
            {
                for (var i = 0; i < a.Count; i++)
                {
                    if (a[i] is { } x && IsKind(x, JsonValueKind.String) && x.GetValue<string>() is { Length: 1 } one) letters.Add(one[0]);
                    else { e.Fail($"{at}[{i}] must be one level letter ({BodyRules.LevelLetters})"); return null; }
                }
            }
            else { e.Fail($"{at} must be a string of level letters or an array of them ({BodyRules.LevelLetters})"); return null; }
            try { return BodyRules.NormalizeLevels(letters, at); }
            catch (FormatException ex) { e.Fail(ex.Message); return null; }
        }

        /// <summary>
        /// ADDED BY THE PEOPLE BUILD (D174; F2c): a loft's <c>thetaT</c>, <c>[[s, [[deg, dt], ...]], ...]</c>. Each
        /// section's s is in [0, 1] and the sections strictly increase in s; each key's dt is finite and not negative (a
        /// key only thickens, see <see cref="ThetaKey"/>); the angles may be written in any range and are folded into
        /// [0, 360), then must be distinct per section, at least one key per section. Every failure fails the part.
        /// </summary>
        private static ThetaSection[]? ThetaSections(JsonNode n, string at, Entry e)
        {
            if (n is not JsonArray a || a.Count == 0) { e.Fail($"{at} must be a non-empty array of [s, [[deg, dt], ...]] sections"); return null; }
            var list = new ThetaSection[a.Count];
            var ok = true;
            for (var i = 0; i < a.Count; i++)
            {
                var where = $"{at}[{i}]";
                if (a[i] is not JsonArray { Count: 2 } sec || sec[0] is not { } s0 || sec[1] is not JsonArray keys || keys.Count == 0)
                { ok = e.Fail($"{where} must be [s, [[deg, dt], ...]] with at least one key"); continue; }
                if (!ToF(s0, where + "[0]", e, out var s)) { ok = false; continue; }
                if (s < 0f || s > 1f) ok = e.Fail($"{where}[0] s {s} must be in [0, 1]");
                if (i > 0 && list[i - 1] is { } prev && !(s > prev.S)) ok = e.Fail($"{where}[0] s {s} must be greater than the previous section's {prev.S}");
                var ks = new List<ThetaKey>();
                for (var j = 0; j < keys.Count; j++)
                {
                    if (keys[j] is not { } kn || !ToFArr(kn, $"{where}[1][{j}]", e, 2, 0, out var kv)) { ok = false; continue; }
                    if (kv[1] < 0f) { ok = e.Fail($"{where}[1][{j}] dt {kv[1]} must not be negative (a theta key only thickens)"); continue; }
                    ks.Add(new ThetaKey(BodyRules.WrapDeg(kv[0]), kv[1]));
                }
                var sorted = ks.OrderBy(k => k.Deg).ToArray();
                for (var j = 1; j < sorted.Length; j++)
                    if (sorted[j].Deg == sorted[j - 1].Deg) ok = e.Fail($"{where} names the angle {sorted[j].Deg} twice");
                list[i] = new ThetaSection(s, sorted);
            }
            return ok ? list : null;
        }

        /// <summary>[[s, a, b], ...] or [[s, off], ...]: fixed-width rows, at least one.</summary>
        private static float[][]? Keys(JsonNode n, string at, Entry e, int width)
        {
            if (n is not JsonArray a || a.Count == 0)
            {
                e.Fail($"{at} must be a non-empty array of [{(width == 3 ? "s, a, b" : "s, off")}] keys");
                return null;
            }
            var rows = new float[a.Count][];
            var ok = true;
            for (var i = 0; i < a.Count; i++)
            {
                if (a[i] is { } row && ToFArr(row, $"{at}[{i}]", e, width, 0, out var v)) rows[i] = v;
                else ok = a[i] is null ? e.Fail($"{at}[{i}] must be an array of {width} numbers") : false;
            }
            return ok ? rows : null;
        }

        /// <summary>
        /// A generator template: one part object, or {bones, parts} for a template that carries its own bones
        /// (spec 2.9 "T{B Tendril ... ; L b=&lt;bone&gt;}"). Its parts are placed by the generator.
        /// </summary>
        private GenTemplate? Template(JsonNode n, string at, PartCtx outer, Entry e)
        {
            if (n is not JsonObject jo)
            {
                e.Fail($"{at} must be a part object or {{bones, parts}}");
                return null;
            }
            var ctx = outer with { Template = true };
            var t = new GenTemplate();
            var before = e.Errors.Count;
            if (jo.ContainsKey("kind") || jo.ContainsKey("gen"))
            {
                if (ParsePart(jo, at, ctx, e) is { } p)
                {
                    if (p is GenSpec) e.Fail($"{at}: a template part cannot itself be a generator");
                    else t.Parts.Add(p);
                }
            }
            else
            {
                var o = new Obj(this, jo, at, e);
                t.Bones = BoneList(o, "bones", Need.Opt, ctx) ?? new List<BoneSpec>();
                t.Parts = PartList(o, "parts", Need.Req, ctx) ?? new List<PartSpec>();
                foreach (var p in t.Parts)
                    if (p is GenSpec) e.Fail($"{at}: a template part cannot itself be a generator");
                o.Done();
            }
            // An empty template is only worth its own reason when nothing above already explained why.
            if (t.Parts.Count == 0 && e.Errors.Count == before) e.Fail($"{at} has no part");
            return t;
        }

        // ---- regions ------------------------------------------------------------------------------------

        private static readonly RegionWhen NoWhen = new(null, null, null, null, null, null, null, null, null, null, null, null, null);

        /// <summary>
        /// A region rule (App. A "Regions"): set {swatch, when, soft?} | gradient {axis, stops (>= 2)} |
        /// band {axis, count, swatch, duty?, range?} | crack {swatch, freq, width}. A band's absent range stays
        /// null: App. A's default depends on the axis and, for y, on the part's own extent, which only the
        /// mesher knows, so null means "the axis default" rather than a number guessed here. An absent soft is
        /// 0, likewise "the mesher's regionSoft default" (spec 2.4 mesher.regionSoftCells / regionSoftParam).
        /// </summary>
        private RegionRule? Region(JsonNode? n, string at, Entry e)
        {
            if (n is not JsonObject jo)
            {
                e.Fail($"{at} must be an object");
                return null;
            }
            var o = new Obj(this, jo, at, e);
            RegionRule? r = null;
            switch (En<RegionKind>(o, "kind", Need.Req, Case.Lower))
            {
                case RegionKind.Set:
                {
                    var sw = S(o, "swatch", Need.Req);
                    var when = Child(o, "when", Need.Req) is { } w ? When(w) : null;
                    var soft = F(o, "soft") ?? 0f;
                    if (sw is not null && when is not null) r = new RegionRule(RegionKind.Set, sw, when, soft, null, 0, 0f, 0f, 0f);
                    break;
                }
                case RegionKind.Gradient:
                {
                    var axis = Axis(o);
                    var stops = Stops(o);
                    if (axis is not null && stops is not null)
                        r = new RegionRule(RegionKind.Gradient, "", NoWhen with { Axis = axis }, 0f, stops, 0, 0f, 0f, 0f);
                    break;
                }
                case RegionKind.Band:
                {
                    var axis = Axis(o);
                    var count = I(o, "count", Need.Req);
                    var sw = S(o, "swatch", Need.Req);
                    var duty = F(o, "duty") ?? 0.5f;
                    var range = P2(o, "range");
                    if (count is < 1) o.E.Fail($"{o.At("count")} must be >= 1");
                    if (axis is not null && count is { } c && sw is not null)
                        r = new RegionRule(RegionKind.Band, sw, NoWhen with { Axis = axis, Range = range }, 0f, null, c, duty, 0f, 0f);
                    break;
                }
                case RegionKind.Crack:
                {
                    var sw = S(o, "swatch", Need.Req);
                    var freq = F(o, "freq", Need.Req);
                    var width = F(o, "width", Need.Req);
                    if (sw is not null && freq is { } fq && width is { } wd) r = new RegionRule(RegionKind.Crack, sw, NoWhen, 0f, null, 0, 0f, fq, wd);
                    break;
                }
                default:
                    o.TakeAll();
                    break;
            }
            o.Done();
            return r;
        }

        private string? Axis(Obj o)
        {
            var axis = S(o, "axis", Need.Req);
            if (axis is null || WhenAxes.Contains(axis)) return axis;
            o.E.Fail($"{o.At("axis")} '{axis}' is not one of {string.Join("|", WhenAxes)}");
            return null;
        }

        private (float At, string Swatch)[]? Stops(Obj o)
        {
            if (Arr(o, "stops", Need.Req, min: 2) is not { } arr) return null;
            var stops = new List<(float, string)>();
            for (var i = 0; i < arr.Count; i++)
            {
                var where = $"{o.At("stops")}[{i}]";
                if (arr[i] is JsonArray { Count: 2 } pair && pair[0] is { } a && pair[1] is { } b
                    && ToF(a, where + "[0]", o.E, out var at) && ToS(b, where + "[1]", o.E, out var sw))
                    stops.Add((at, sw));
                else if (arr[i] is not JsonArray { Count: 2 }) o.E.Fail($"{where} must be [at, swatch]");
            }
            return stops.Count == arr.Count ? stops.ToArray() : null;
        }

        /// <summary>A region's (or a scatter's) predicates: every listed [lo, hi] must hold (App. A "when").</summary>
        private RegionWhen When(Obj w)
        {
            var when = new RegionWhen(S(w, "part"), P2(w, "s"), P2(w, "v"), P2(w, "cos"), P2(w, "lx"), P2(w, "ly"), P2(w, "lz"),
                                      P2(w, "rYZ"), P2(w, "y"), P2(w, "ny"), P2(w, "absZ"), null, null);
            w.Done();
            return when;
        }

        // ---- validation after every file is read --------------------------------------------------------

        private static IEnumerable<string> Sorted(IEnumerable<string> keys) => keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

        private void Validate()
        {
            // Species first (a plan's copy needs its source row's verdict), then modules (a plan's own modules
            // must be valid), then plans; families and categories need only the global blocks.
            foreach (var id in Sorted(_cfg.Species.Keys)) ValidateSpecies(id, _cfg.Species[id], _species[id]);
            foreach (var id in Sorted(_cfg.Modules.Keys)) ValidateModule(id, _cfg.Modules[id], _modules[id]);
            foreach (var id in Sorted(_cfg.Plans.Keys)) ValidatePlan(id, _cfg.Plans[id], _plans[id]);
            ValidateFamilies();
            foreach (var id in Sorted(_cfg.Categories.Keys)) ValidateCategory(id, _cfg.Categories[id], _categories[id]);
        }

        private void ValidateSpecies(string id, SpeciesRow row, Entry e)
        {
            var where = $"species {id}";
            // The foot rule reads "the row's gait kind" (spec 2.4): the row's own gait.kind, else its plan's gait.
            // An unknown plan leaves the kind unknown, and then a foot is required: the resolver MISSes that row
            // anyway, and assuming hover would have been the one guess that hides a missing foot.
            GaitKind? kind = row.Gait?.Kind
                ?? (row.Plan is { } pn && _cfg.Plans.TryGetValue(pn, out var plan) ? plan.Gait : null);
            if (row.Bones is { } bones) CheckFeet(bones, kind, where + ".bones", e);
            if (row.Gait is { } g && kind is { } k) CheckGaitOverride(g, k, where + ".gait");
            var flame = new HashSet<string>(row.Palette.Where(kv => kv.Value.Mat == MatClass.Flame).Select(kv => kv.Key), StringComparer.Ordinal);
            CheckFlameFuse((row.Parts ?? new List<PartSpec>()).Concat(row.Add), flame, where, e);
        }

        private void ValidateModule(string id, ModuleDef m, Entry e)
        {
            var where = $"modules {id}";
            CheckFeet(m.Bones, null, where + ".bones", e);
            CheckRoleSwatches(m.Parts, where, e);
            CheckFlameFuse(m.Parts, FlameRoles, where, e);
        }

        private void ValidatePlan(string id, PlanDef p, Entry e)
        {
            var where = $"plans {id}";
            var d = p.Default;
            CheckFeet(d.Bones.Concat(d.AddBones).Concat(p.Stances.OrderBy(kv => kv.Key, StringComparer.Ordinal).SelectMany(kv => kv.Value.Bones)),
                      p.Gait, where, e);
            CheckRoleSwatches(d.Parts.Concat(d.AddParts), where + ".default", e);
            CheckFlameFuse(d.Parts.Concat(d.AddParts), FlameRoles, where + ".default", e);

            var moduleBones = new List<BoneSpec>();
            foreach (var mr in p.Modules)
            {
                if (!_cfg.Modules.TryGetValue(mr.Id, out var module)) e.Fail($"{where}.modules names '{mr.Id}', which no module defines");
                else if (_modules[mr.Id].Errors.Count > 0) e.Fail($"{where}.modules names '{mr.Id}', which is invalid");
                else moduleBones.AddRange(module.Bones);
            }

            List<BoneSpec> baseBones;
            if (d.From is { } from)
            {
                if (!_cfg.Species.TryGetValue(from, out var src))
                {
                    e.Fail($"{where}.default.from names species row '{from}', which no species file defines");
                    return;
                }
                if (_species[from].Errors.Count > 0)
                {
                    e.Fail($"{where}.default.from names species row '{from}', which is invalid");
                    return;
                }
                var copy = BodyRules.PlanCopy(src, d.Keep);
                if (copy.MissingParts.Count > 0)
                    e.Fail($"{where}.default.keep names parts {string.Join(", ", copy.MissingParts)} that row '{from}' does not author");
                if (copy.MissingBones.Count > 0)
                    e.Fail($"{where}.default copies references to bones {string.Join(", ", copy.MissingBones)} that row '{from}' does not author");

                // roleMap totality (spec 2.4, PlanDefaultRoleMapsAreTotal): every swatch key a kept part or one of
                // its regions references is mapped, and only onto roles; the set comes from BodyRules.SwatchKeys,
                // the same enumeration the resolver rewrites, so the loader cannot accept a map it later finds a hole in.
                var needed = new List<string>();
                foreach (var part in copy.Parts)
                    foreach (var key in BodyRules.SwatchKeys(part))
                        if (!needed.Contains(key)) needed.Add(key);
                var unmapped = needed.Where(k => !d.RoleMap.ContainsKey(k)).ToList();
                if (unmapped.Count > 0)
                    e.Fail($"{where}.default.roleMap does not map the swatch keys {string.Join(", ", unmapped)} of the kept parts (spec 2.4)");
                foreach (var kv in d.RoleMap.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    if (!PaletteRoles.Contains(kv.Value))
                        e.Fail($"{where}.default.roleMap maps '{kv.Key}' to '{kv.Value}', which is not one of the 12 palette roles");

                var copied = new HashSet<string>(copy.Bones.Select(b => b.Def.Id), StringComparer.Ordinal);
                var dropped = new HashSet<string>(StringComparer.Ordinal);
                foreach (var b in d.DropBones)
                {
                    if (!copied.Contains(b)) Notice($"[body] {where}.default.dropBones names '{b}', which the copy from '{from}' did not bring (spec 2.4)");
                    else
                    {
                        dropped.Add(b);
                        dropped.Add(BodyRules.MirrorId(b));
                    }
                }
                var liveBones = copy.Bones.Where(b => !dropped.Contains(b.Def.Id)).ToList();
                var liveParts = copy.Parts.Where(part => !RidesOrFollows(part, dropped)).ToList();
                // "An added id may reuse a dropped id, never a live one" (spec 2.4).
                var liveBoneIds = IdsWithTwins(liveBones.Select(b => (b.Def.Id, b.Mirror)));
                foreach (var b in d.AddBones)
                    if (liveBoneIds.Contains(b.Def.Id) || (b.Mirror && liveBoneIds.Contains(BodyRules.MirrorId(b.Def.Id))))
                        e.Fail($"{where}.default.addBones re-uses the live bone id '{b.Def.Id}' (only a dropped id may be reused)");
                var livePartIds = IdsWithTwins(liveParts.Select(part => (part.Id, part.Mirror)));
                foreach (var part in d.AddParts)
                    if (livePartIds.Contains(part.Id) || (part.Mirror && livePartIds.Contains(BodyRules.MirrorId(part.Id))))
                        e.Fail($"{where}.default.addParts re-uses the live part id '{part.Id}' (only a dropped id may be reused)");
                if (e.Errors.Count > 0) return;
                baseBones = liveBones.Concat(d.AddBones).ToList();
            }
            else
            {
                baseBones = d.Bones;
            }

            // required.roles, checked once here on the default as resolved (spec 2.4): its bones, each stance's
            // bones (a biped's skeleton lives in its stances), and the bones of its own modules; a mirrored bone
            // counts twice. A multiset, so "LegFore, LegFore" needs two. Remove names parts, never bones.
            var variants = p.Stances.Count == 0
                ? new List<(string Name, List<BoneSpec> Bones)> { ("", new List<BoneSpec>()) }
                : p.Stances.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value.Bones)).ToList();
            foreach (var (stance, stanceBones) in variants)
            {
                var have = new Dictionary<BoneRole, int>();
                foreach (var b in baseBones.Concat(stanceBones).Concat(moduleBones))
                    have[b.Def.Role] = have.GetValueOrDefault(b.Def.Role) + (b.Mirror ? 2 : 1);
                var missing = new List<string>();
                foreach (var group in p.Required.Roles.GroupBy(r => r).OrderBy(g => g.Key))
                {
                    var lack = group.Count() - have.GetValueOrDefault(group.Key);
                    if (lack > 0) missing.Add(lack == 1 ? group.Key.ToString() : $"{group.Key} x{lack}");
                }
                if (missing.Count > 0)
                    e.Fail($"{where}: the default{(stance.Length == 0 ? "" : $" in stance '{stance}'")} lacks required roles {string.Join(", ", missing)} (spec 2.4 required.roles)");
            }
        }

        private static HashSet<string> IdsWithTwins(IEnumerable<(string Id, bool Mirror)> items)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (id, mirror) in items)
            {
                set.Add(id);
                if (mirror) set.Add(BodyRules.MirrorId(id));
            }
            return set;
        }

        /// <summary>Spec 2.4 dropBones: a dropped bone takes "every part and socket that rides or follows" it.</summary>
        private static bool RidesOrFollows(PartSpec p, HashSet<string> dropped)
        {
            if (p.Rides is { } r && BodyRules.TryParseJoint(r, out var bone, out _) && dropped.Contains(bone)) return true;
            if (p is LoftSpec { Bone: { } lb } && dropped.Contains(lb)) return true;
            return p is BlobSpec { CenterOn: { } on } && dropped.Contains(on.Bone);
        }

        /// <summary>Spec 2.4: a leg-role bone has a foot unless the gait kind is hover (a missing foot
        /// invalidates the entry). A null kind (unknown) requires one.</summary>
        private static void CheckFeet(IEnumerable<BoneSpec> bones, GaitKind? kind, string where, Entry e)
        {
            if (kind == GaitKind.Hover) return;
            foreach (var b in bones)
                if (BodyRules.IsLegRole(b.Def.Role) && b.Def.Foot is null)
                    e.Fail($"{where}[{b.Def.Id}] is a {b.Def.Role} bone with no foot (required unless the gait is hover, spec 2.4)");
        }

        /// <summary>Spec 2.5: a species gait override may set any key of ITS gait's table. A key of another
        /// table is reported and cleared, so the recipe never carries a wave on a quadruped.</summary>
        private void CheckGaitOverride(GaitTable g, GaitKind kind, string where)
        {
            var allowed = kind == GaitKind.None ? Array.Empty<string>() : GaitTableKeys[kind];
            foreach (var d in GaitKeyTable)
            {
                if (d.Get(g) is null || allowed.Contains(d.Key)) continue;
                Notice($"[body] key '{d.Key}' in {where} is not a key of the {Enum.GetName(kind)!.ToLowerInvariant()} gait table (spec 2.5); ignored");
                d.Set(g, null);
            }
        }

        /// <summary>Plan defaults and modules bind to the 12 roles (spec 2.4, D38): any other swatch key would
        /// reach a palette that has no such swatch on every route.</summary>
        private static void CheckRoleSwatches(IEnumerable<PartSpec> parts, string where, Entry e)
        {
            foreach (var p in parts)
                foreach (var key in BodyRules.SwatchKeys(p))
                    if (!PaletteRoles.Contains(key))
                        e.Fail($"{where}: part '{p.Id}' names swatch '{key}', which is not one of the 12 palette roles (spec 2.4, D38)");
        }

        /// <summary>
        /// D37 / spec 3.1: a part whose swatch is a Flame swatch is always DETAIL, and "fuse: mass on one
        /// invalidates the entry" - an additive light cannot be part of the fused solid. A template part with no
        /// swatch of its own takes its generator's.
        /// </summary>
        private static void CheckFlameFuse(IEnumerable<PartSpec> parts, ISet<string> flameKeys, string where, Entry e)
        {
            void Walk(PartSpec p, string inherited)
            {
                var swatch = p.Swatch.Length > 0 ? p.Swatch : inherited;
                if (p.Fuse == Fuse.Mass && flameKeys.Contains(swatch))
                    e.Fail($"{where}: part '{(p.Id.Length > 0 ? p.Id : "(template)")}' uses the flame swatch '{swatch}' with fuse mass; a flame part is always DETAIL (D37, spec 3.1)");
                var template = p switch
                {
                    RadialSpec r => r.Template,
                    ScatterSpec s => s.Template,
                    _ => null,
                };
                if (template is not null)
                    foreach (var t in template.Parts) Walk(t, swatch);
            }
            foreach (var p in parts) Walk(p, "");
        }

        private void ValidateFamilies()
        {
            // "A noun belongs to one family only and is never also a plan noun (validation)" (spec 2.4). Every
            // family sharing a noun is invalid - picking a winner would be a silent tie-break on file order.
            var planNouns = new HashSet<string>(_cfg.Lexicon.PlanNouns.Values.SelectMany(l => l).Select(n => n.Noun), StringComparer.Ordinal);
            var owners = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var id in Sorted(_cfg.Families.Keys))
            {
                foreach (var noun in _cfg.Families[id].Nouns.Distinct(StringComparer.Ordinal))
                {
                    if (!owners.TryGetValue(noun, out var list)) owners[noun] = list = new List<string>();
                    list.Add(id);
                    if (planNouns.Contains(noun))
                        _families[id].Fail($"families {id}: noun '{noun}' is also a plan noun (spec 2.4)");
                }
            }
            foreach (var (noun, fams) in owners)
                if (fams.Count > 1)
                    foreach (var f in fams)
                        _families[f].Fail($"families {f}: noun '{noun}' belongs to families {string.Join(", ", fams)}; a noun belongs to one family only (spec 2.4)");
        }

        private void ValidateCategory(string id, CategoryDef c, Entry e)
        {
            // An archetype name is only useful if tierModulation.archetype has its jitter row (spec 2.4, 3.6):
            // checked against that block, the one place the names are defined, rather than a copy of them.
            var known = _cfg.TierModulation.Archetype;
            if (c.Archetype.Name is { } name && !known.ContainsKey(name))
                e.Fail($"categories {id}.archetype '{name}' has no tierModulation.archetype row");
            if (c.Archetype.Fallback is { } fb && !known.ContainsKey(fb))
                e.Fail($"categories {id}.archetype.fallback '{fb}' has no tierModulation.archetype row");
        }

        /// <summary>Every entry with a problem gets InvalidReason (all of its problems) and one notice, in a
        /// fixed order, so an invalid module nobody uses is still reported at boot.</summary>
        private void Seal()
        {
            Mark("plans", _cfg.Plans, _plans, (x, r) => x.InvalidReason = r);
            Mark("modules", _cfg.Modules, _modules, (x, r) => x.InvalidReason = r);
            Mark("categories", _cfg.Categories, _categories, (x, r) => x.InvalidReason = r);
            Mark("families", _cfg.Families, _families, (x, r) => x.InvalidReason = r);
            Mark("species", _cfg.Species, _species, (x, r) => x.InvalidReason = r);
        }

        private void Mark<T>(string kind, Dictionary<string, T> items, Dictionary<string, Entry> entries, Action<T, string> set)
        {
            foreach (var id in Sorted(items.Keys))
            {
                var errors = entries[id].Errors;
                if (errors.Count == 0) continue;
                var reason = string.Join("; ", errors.Distinct(StringComparer.Ordinal));
                set(items[id], reason);
                Notice($"[body] invalid {kind} {id}: {reason}");
            }
        }

        // ---- set patches ------------------------------------------------------------------------------

        public BoneSpec PatchBone(BoneSpec target, JsonObject patch, string path, List<string> notices)
        {
            var e = new Entry();
            var o = new Obj(this, patch, path, e);
            if (o.Node.ContainsKey("id"))
            {
                o.Take("id");
                Notice($"[body] key 'id' cannot be set in {path}: a set entry merges fields into the entry it names");
            }
            var d = new BoneDraft();
            ReadBoneKeys(o, d, readId: false);
            o.Done();
            var bone = BuildBone(d, target, path, e, new PartCtx(false, false));
            notices.AddRange(_notices);
            if (e.Errors.Count > 0 || bone is null) throw new FormatException(string.Join("; ", e.Errors));
            return bone;
        }

        public PartSpec PatchPart(PartSpec target, JsonObject patch, string path, List<string> notices)
        {
            var e = new Entry();
            var o = new Obj(this, patch, path, e);
            foreach (var k in new[] { "id", "kind", "gen" })
                if (o.Node.ContainsKey(k))
                {
                    o.Take(k);
                    Notice($"[body] key '{k}' cannot be set in {path}: a set entry merges fields into the entry it names");
                }
            var copy = Clone(target);
            ApplyPart(o, copy, new PartCtx(false, false));
            o.Done();
            CheckPart(copy, path, e);
            notices.AddRange(_notices);
            if (e.Errors.Count > 0) throw new FormatException(string.Join("; ", e.Errors));
            return copy;
        }

        /// <summary>A copy whose mutable collections are its own, so a patch (or a later resolver edit) can never
        /// reach back into the loaded row it was taken from. Arrays are replaced wholesale, never written into.</summary>
        private static PartSpec Clone(PartSpec p)
        {
            var c = (PartSpec)CloneMethod.Invoke(p, null)!;
            c.Regions = new List<RegionRule>(p.Regions);
            switch (c)
            {
                case RadialSpec r:
                    r.Template = new GenTemplate { Bones = new List<BoneSpec>(r.Template.Bones), Parts = new List<PartSpec>(r.Template.Parts) };
                    break;
                case ScatterSpec s:
                    s.Template = new GenTemplate { Bones = new List<BoneSpec>(s.Template.Bones), Parts = new List<PartSpec>(s.Template.Parts) };
                    break;
            }
            return c;
        }
    }
}
