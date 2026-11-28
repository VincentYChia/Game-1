using Godot;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Content;
using Game1.Core.Data;
// The held item's working edge (people spec 5.14.3, D146), aliased rather than importing Game1.Core.Looks whole: that
// namespace carries the people and gear vocabulary, and this file names one record of it, so one name can collide
// with nothing here.
using HeldEdge = Game1.Core.Looks.HeldEdge;

namespace Game1.Godot;

// ---------------------------------------------------------------------------------------------
// THE ATTACK IS A BODY PART MOVING.
//
// Every attack in this game already names a verb in its own shipped data - bite, claw, lunge,
// engulf, splash, dissolve, mandible, sting, charge, slam, sweep, smash, swipe, grab, rend, pulse,
// blast, eruption, lash, warp_strike, devour, breath, tail_sweep, swing, thrust, overhead - and the
// renderer drew the same ribbon for all of them. StrikeIdentity carried the verb to the renderer;
// this file is what turns it into geometry.
//
// THE THREE SENTENCES THAT MUST NOT BE LOST:
//
//   1. THE RIG IS AUTHORED IN THE CARRIER'S OWN FRAME, NOT IN WORLD SPACE. A stroke is a set of
//      samples in a normalised limb frame (x along reach, z lateral, y up, s lag); the renderer maps
//      them through LiveCarrierField at a progress p that is itself a function of the kernel's u.
//      Following the blade is therefore not a feature that has to be maintained - it is what
//      evaluation MEANS. There is no second animation clock that could drift, for the same reason
//      the carrier has none.
//
//   2. NOTHING HERE CAN CHANGE A HIT. This file reads a SweepSpec and produces a description of
//      triangles. Game1.Core has no Godot reference and the kernel never reads SweepSpec.Strike.
//      Delete AttackRig.cs entirely and every attack in the game lands identically.
//
//   3. AN UNHANDLED VERB, AN UNKNOWN CATEGORY OR A MISSING ROW IS LOUD. The audit that motivated
//      this work found 68 verified defects in the visual system and almost none were crashes - they
//      were silent plausible defaults. Three drifted copies of one shape table. Eight shipped
//      vocabulary words present in none of them. A decorator channel shipped in data and read by
//      nothing. A tag family spelled damage_boost matched against the literal damage. So every
//      fallback below is either MARKED-AND-MAGENTA or DELIBERATELY NOTHING, never reasonable-looking.
//
// AND THE DISTINCTION THAT CARRIES ALL THREE: ABSENCE IS NOT A MISS. An ability, a skill carrier and
// a bare-handed player claim no verb. They draw NO RIG - not a magenta one. Painting magenta over a
// working feature is how a team learns to ignore magenta.
//
// NO GD.* CALL AND NO Node-DERIVED TYPE APPEARS IN THIS FILE, and that is a hard architectural
// constraint rather than a style choice: GD.PushWarning reaches ProjectSettings.LocalizePath, which
// outside the engine dies with an uncatchable AccessViolationException that takes the whole test
// host down (documented at length in tests/Game1.Visual.Tests/Headless/Game1.Visual.Headless.csproj).
// A rig that warned for itself could not be linked into Game1.Visual.Tests, which is where its 37
// rows and its coverage of the 27 shipped attack keys are actually held to account. So a plan comes
// back carrying IsMiss / MissReason / Notice / AbsenceReason and SweptAttack does the warning.
// Godot MATH types are fine - Vector3, Color and Mathf are managed types in GodotSharp.dll and work
// in a plain console process. Engine SERVICES are not.
// ---------------------------------------------------------------------------------------------

/// <summary>
/// Where a stroke is anchored. The names outlive the implementation on purpose: today PIVOT means
/// "the inner radius of a carrier", and when spline-skeleton bodies land it becomes a real socket on
/// a real silhouette - and every rig row follows for free, because no row names a position.
/// </summary>
public enum RigMount
{
    /// <summary>The limb itself, riding the live leading edge.</summary>
    Front,

    /// <summary>Trails laid THROUGH the swept span, behind the front by the stroke's own lag.</summary>
    Wake,

    /// <summary>Anchored at the body - a collar, a shoulder, a throat.</summary>
    Pivot,

    /// <summary>A rim placement at the stroke's own authored bearing. Published by Disc only.</summary>
    Field,
}

/// <summary>How the renderer turns a stroke's samples into geometry.</summary>
public enum RigStrokeKind
{
    /// <summary>An open polyline: a ribbon down its length.</summary>
    Curve,

    /// <summary>A closed ring: the ribbon wraps from the last sample back to the first.</summary>
    Ring,

    /// <summary>A single sample drawn as a mote of <see cref="RigStroke.PointRadius"/>.</summary>
    Point,
}

/// <summary>
/// WHICH QUANTITY a stroke's u-function drives. One channel per stroke, one line of arithmetic each.
///
/// Channels are not the closed vocabulary - <see cref="RigUFunc"/> is. A channel says where a curve's
/// value lands; the curve says what shape the value has over the swing. Keeping them apart is what
/// lets `gather` mean the same thing whether it is closing a pair of jaws in y (beast_bite) or
/// pulling three of them inward around the reach axis (aberration_devour).
/// </summary>
public enum RigChannel
{
    /// <summary>No modulation. This is the ABSENCE of a curve, deliberately distinct from inventing
    /// an eighth one - a stroke whose shape is entirely baked into its samples says so here.</summary>
    None,

    /// <summary>Multiplies x: a line that grows along the reach rather than sweeping.</summary>
    Extent,

    /// <summary>Multiplies z: rakes spreading apart laterally as they travel.</summary>
    Spread,

    /// <summary>Multiplies y: columns standing up out of the ground.</summary>
    Height,

    /// <summary>Multiplies y AND z together, leaving x alone: everything converging on, or fleeing
    /// from, the reach axis. This is what makes a radial maw read as three jaws closing inward
    /// around a point rather than two closing on it.</summary>
    Radial,

    /// <summary>Adds to y: a mass descending and stopping dead.</summary>
    Lift,

    /// <summary>Adds to x: a body driving forward along its own reach.</summary>
    Advance,

    /// <summary>Multiplies the stroke's authored (y, z) OFFSET and nothing else - the gap between two
    /// jaws, the spacing of a rake set - so the members keep their own shape while the set converges.
    /// The distinction from Radial is load-bearing: scaling samples closes a mouth, scaling offsets
    /// closes the distance between two mouths.</summary>
    Separate,

    /// <summary>Multiplies x, y and z together, and a Point's radius with them: a collar emptying, a
    /// ground ring growing out of a contact point.</summary>
    Scale,
}

/// <summary>
/// THE SEVEN u-FUNCTIONS. Nothing in the rig may invent an eighth.
///
/// They are all built on <see cref="SweepTiming.Shape"/> - THE SAME EASING FUNCTION THE CARRIER
/// ITSELF IS SHAPED BY. Not a second curve that happens to look similar: the same curve, shown on a
/// different quantity. That is what makes an attack feel honest rather than animated-then-tested,
/// and it is the reason a rig cannot drift out of step with the hit it decorates even in principle.
///
/// Pure, engine-free and total: every one of them answers a finite number for every finite u, and u
/// is clamped on entry rather than trusted, because a NaN here would present as missing geometry
/// somewhere else entirely.
/// </summary>
public static class RigU
{
    /// <summary>Two things converging; meets at u = 1.</summary>
    public static double Gather(double u, double k) => Math.Pow(1.0 - Clamp01(u), Math.Max(0.05, k));

    /// <summary>Strokes spreading (or closing, for a negative b) as they travel.</summary>
    public static double Splay(double u, double a, double b) => a + b * Clamp01(u);

    /// <summary>A mass falling and stopping dead. In-eased, so most of the drop happens late.</summary>
    public static double Descend(double u, double h) => h * (1.0 - SweepTiming.Shape(Clamp01(u), SweepEase.In));

    /// <summary>Columns standing up. Out-eased, so they are already most of the way up early.</summary>
    public static double Rise(double u, double h) => h * SweepTiming.Shape(Clamp01(u), SweepEase.Out);

    /// <summary>A line growing rather than sweeping.</summary>
    public static double Extend(double u, double e0, double e1)
        => e0 + (e1 - e0) * SweepTiming.Shape(Clamp01(u), SweepEase.Out);

    /// <summary>
    /// A sting arriving and withdrawing: out of <paramref name="lo"/> to <paramref name="hi"/> by
    /// <paramref name="tPeak"/>, then eased back to <paramref name="lo"/> by 1.
    ///
    /// It starts at lo rather than at zero on purpose. The rig's anticipation pose is drawn at p = 0
    /// and is its single most valuable frame - it is the one the player has time to read - so a
    /// function that answered zero there would make an insect's coiled sting invisible during exactly
    /// the window the tell exists for.
    /// </summary>
    public static double Spike(double u, double tPeak, double hi, double lo)
    {
        u = Clamp01(u);
        var peak = Math.Clamp(tPeak, 1e-3, 1.0 - 1e-3);
        return u <= peak
            ? lo + (hi - lo) * SweepTiming.Shape(u / peak, SweepEase.Out)
            : hi + (lo - hi) * SweepTiming.Shape((u - peak) / (1.0 - peak), SweepEase.Out);
    }

    /// <summary>A collar or a throat emptying as the limb leaves it.</summary>
    public static double Empty(double u) => 1.0 - Clamp01(u);

    private static double Clamp01(double u) => double.IsFinite(u) ? Math.Clamp(u, 0.0, 1.0) : 0.0;
}

/// <summary>The seven named curves of <see cref="RigU"/>, plus the absence of one.</summary>
public enum RigUFunc { None, Gather, Splay, Descend, Rise, Extend, Spike, Empty }

/// <summary>
/// One stroke's single modulation: which curve, which quantity, and the curve's own parameters.
///
/// One drive per stroke rather than a list, because a stroke that needs two behaviours is two
/// strokes - and saying so in the plan is what keeps the distinctness metric honest. beast_lunge is
/// a leading edge that EXTENDS and a collar that EMPTIES; drawing that as one stroke with two
/// drives would hide a structural fact behind a parameter.
/// </summary>
public readonly struct RigDrive
{
    public readonly RigUFunc Func;
    public readonly RigChannel Channel;
    public readonly float P0, P1, P2;

    public RigDrive(RigUFunc func, RigChannel channel, float p0 = 0f, float p1 = 0f, float p2 = 0f)
    {
        Func = func;
        Channel = channel;
        P0 = p0;
        P1 = p1;
        P2 = p2;
    }

    /// <summary>A stroke whose shape is entirely baked into its samples.</summary>
    public static readonly RigDrive None = new(RigUFunc.None, RigChannel.None);

    public bool Active => Func != RigUFunc.None && Channel != RigChannel.None;

    /// <summary>
    /// The curve's value at progress u. An unrecognised func answers the IDENTITY (1) rather than 0:
    /// a zero would silently erase the stroke, and a stroke that vanishes is indistinguishable on
    /// screen from a stroke that was never authored. The enum is closed and every member is handled,
    /// so this arm is unreachable by construction - it exists so that adding a member and forgetting
    /// this switch degrades to "unmodulated", which is visible, rather than to "gone", which is not.
    /// </summary>
    public double Evaluate(double u) => Func switch
    {
        RigUFunc.Gather => RigU.Gather(u, P0),
        RigUFunc.Splay => RigU.Splay(u, P0, P1),
        RigUFunc.Descend => RigU.Descend(u, P0),
        RigUFunc.Rise => RigU.Rise(u, P0),
        RigUFunc.Extend => RigU.Extend(u, P0, P1),
        RigUFunc.Spike => RigU.Spike(u, P0, P1, P2),
        RigUFunc.Empty => RigU.Empty(u),
        _ => 1.0,
    };
}

/// <summary>
/// One limb stroke: a span of samples in the flat array, where it is mounted, and how it moves.
///
/// A struct rather than a class, in an array rather than a list, because this is read every frame of
/// every attack on screen and the whole cost model of this feature is "nothing is rebuilt and nothing
/// is allocated while the attack runs".
/// </summary>
public readonly struct RigStroke
{
    /// <summary>Index of this stroke's first sample in <see cref="RigPlan.Samples"/> (sample index,
    /// not float index - the array has a stride of 4).</summary>
    public readonly int First;

    public readonly int Count;
    public readonly RigMount Mount;
    public readonly RigStrokeKind Kind;

    /// <summary>Multiplier on the carrier's own half-thickness. The carrier's thickness is the one
    /// size constant in the picture, so a needle's rig is needle-thin without a second constant to
    /// keep in step.</summary>
    public readonly float Width;

    /// <summary>Width falls from 1 at the root to (1 - Taper) at the free end. NEGATIVE taper BULGES,
    /// which is how an ooze's thrown arm reads as a blob of body rather than as a blade.</summary>
    public readonly float Taper;

    /// <summary>The one stroke that survives <see cref="RigPlan.PrimaryOnlyBeyond"/>. Exactly one
    /// stroke per plan carries it.</summary>
    public readonly bool Primary;

    /// <summary>Static offset in limb units, applied after the drive. OffY/OffZ are what
    /// <see cref="RigChannel.Separate"/> scales.</summary>
    public readonly float OffX, OffY, OffZ;

    /// <summary>Constant lag, in u, behind the live front.</summary>
    public readonly float LagBase;

    /// <summary>Additional lag weighted by each sample's own s. A construct's bar lags along its own
    /// length; a lash's tip lags hardest of all.</summary>
    public readonly float LagSpan;

    /// <summary>FIELD only: the bearing, in degrees off the carrier's facing, this stroke sits at.</summary>
    public readonly float BearingDeg;

    /// <summary>u below which this stroke is not drawn AT ALL, and the point its drive is re-based
    /// from. A ground ring that answers a slam at u = 0.85 is the same mechanism as a crack that
    /// forks at 0.80 and an ooze arm thrown late - one gate, so no row needs a curve of its own.</summary>
    public readonly float Appear;

    public readonly RigDrive Drive;

    /// <summary>Kind == Point only: the mote's radius in limb units.</summary>
    public readonly float PointRadius;

    /// <summary>How far this stroke's colour is lifted toward white - the same Ember heat the
    /// existing edge motes use, so a dagger's tip can be the hottest thing in its own rig without
    /// inventing a second palette.</summary>
    public readonly float Heat;

    public RigStroke(int first, int count, RigMount mount, RigStrokeKind kind, float width,
                     float taper, bool primary, float offX, float offY, float offZ,
                     float lagBase, float lagSpan, float bearingDeg, float appear,
                     RigDrive drive, float pointRadius, float heat)
    {
        First = first;
        Count = count;
        Mount = mount;
        Kind = kind;
        Width = width;
        Taper = taper;
        Primary = primary;
        OffX = offX;
        OffY = offY;
        OffZ = offZ;
        LagBase = lagBase;
        LagSpan = lagSpan;
        BearingDeg = bearingDeg;
        Appear = appear;
        Drive = drive;
        PointRadius = pointRadius;
        Heat = heat;
    }
}

/// <summary>
/// What the limb sheds, named in the vocabulary that already ships.
///
/// The word is <see cref="VisualRow.Sibling"/> verbatim - flame, crystal, drip, rot, bolt, vines,
/// stars, mist, bloom, hexshell, swirl, glow, wake, crack, dust, sediment, streak, ripple, wisp.
/// This file deliberately authors NO ornament vocabulary of its own: this codebase's named defect is
/// three drifted copies of one table, and a fourth ornament vocabulary is how a fourth is born. An
/// unknown word draws NOTHING, which is StatusDecor's published rule for the same field.
/// </summary>
public sealed class RigOrnament
{
    public string Word = "";
    public int Count;

    /// <summary>The category's own ornament rate, 0 to 1, for the renderer to pace emission with.</summary>
    public float Rate;

    /// <summary>Which stroke the ornament rides; -1 means the carrier's own live edge.</summary>
    public int AnchorStroke = -1;

    /// <summary>Where along that stroke, 0 to 1.</summary>
    public float AnchorT = 1f;

    /// <summary>
    /// THE HELD ITEM'S EDGE, ONE PLACE PER ORNAMENT (people spec 5.14.3, D62 as amended by D146; WE4). Empty - the
    /// default, and the only value an enemy, a skill or a capsule-mode rig ever carries - means today's single anchor:
    /// every instance is shed at <see cref="AnchorT"/>, which is what stacked a graded sword's glyphs within about 0.14
    /// tiles of its tip (WEAPON_INTEGRATION_SPEC A.4 item 1).
    ///
    /// With a <see cref="HeldEdge"/> passed, entry i is ornament i's place on <see cref="AnchorStroke"/> (the part that
    /// cuts) in <see cref="AnchorT"/>'s own unit - a FRACTIONAL SAMPLE INDEX divided by (stroke count - 1), so index =
    /// t * (Count - 1) for every stroke kind, rings included; on <see cref="AnchorStroke"/> -1, the carrier's own live
    /// edge, it is the fraction of that straight line from the grip to the reach - with Count entries, ordered from the grip outward. The
    /// places are spaced EVENLY BY RADIAL DISTANCE FROM THE GRIP over the stroke span that maps onto the model's
    /// [<see cref="EdgeFrom"/>, <see cref="EdgeTo"/>], never by fraction of the stroke: an axe's bit is an arc, and a
    /// fraction of an arc is not a fraction of the axe.
    /// </summary>
    public float[] EdgeT = Array.Empty<float>();

    /// <summary>The model span the places honour, in the held model's own fractions of grip-to-tip (D146). Zero and zero
    /// without an edge.</summary>
    public float EdgeFrom, EdgeTo;

    /// <summary>
    /// The shed glyph's HALF-SIZE in tiles, from the held model's length (D62: "sized by the class's model length").
    /// 0 - the default - means the renderer's own sizing (today's: the word's authored scale held inside the carrier's
    /// mote bounds). A longer item sheds larger glyphs and a knife smaller ones; tier never enters (D120: tier is
    /// quality, and an ornament grown by tier would be bulk), and grade still speaks only through <see cref="Count"/>.
    /// </summary>
    public float Size;

    /// <summary>True when the places came from a held edge (<see cref="EdgeT"/> is populated).</summary>
    public bool OnEdge => EdgeT.Length > 0;

    public bool Any => Count > 0 && Word.Length > 0;

    /// <summary>This limb sheds nothing. A fresh instance rather than a shared one, for the reason
    /// <see cref="RigPlan.None"/> gives: every field here is public and mutable.</summary>
    public static RigOrnament None => new();
}

/// <summary>
/// A FLATTENED LIMB. Built once at Show, read every frame, never rebuilt.
///
/// THE RENDERER'S CONTRACT, stated once here so it cannot be re-derived differently in two places.
/// For stroke k and sample i, with u the kernel's own progress (or WindupProgress for
/// <see cref="Bands"/>):
///
///     if (!plan.TryLocal(stroke, i, u, out x, out y, out z, out s)) skip this stroke entirely;
///     p     = plan.MountParam(stroke, u, s);
///     frame = LiveCarrierField.FrontFrame(spec, p, bodyRadius, stroke.BearingDeg);
///     if (!frame.Valid) skip;
///     r     = frame.R0 + (frame.R1 - frame.R0) * x;
///     lat   = z * plan.LateralK  * frame.R1;
///     up    = y * plan.VerticalK * frame.R1;
///     world = P(spec.OriginX + frame.Er.X * r + frame.Et.X * lat,
///               spec.OriginY + frame.Er.Y * r + frame.Et.Y * lat, up);
///
/// TryLocal does the appear gate, the drive and the channel arithmetic in one call precisely so a
/// consumer cannot get the channel switch subtly wrong - which, on the evidence of this codebase's
/// audit, is the failure that would actually happen.
///
/// LateralK and VerticalK are the SINGLE amplitude application site. They already carry the
/// ForceProfile's Splay/Rise heft and the row's own suppression; a consumer that re-scaled by weight
/// or damage multiplier a second time would be repeating the compounding defect ForceProfile's
/// remarks document at length.
/// </summary>
public sealed class RigPlan
{
    /// <summary>Flat samples, stride 4: x (along reach, 0..1), z (lateral), y (up), s (lag weight).
    /// One array for the whole plan so a rig is one allocation and one cache line walk.</summary>
    public float[] Samples = Array.Empty<float>();

    /// <summary>The limb. Thinnable under budget pressure, and the ONLY thing that is.</summary>
    public RigStroke[] Strokes = Array.Empty<RigStroke>();

    /// <summary>
    /// The anticipation strokes, drawn on the TELEGRAPH ONLY and driven by WindupProgress.
    ///
    /// A separate array because THE BAND COUNT MAY NEVER THIN. Dropping three gather strokes to two
    /// silently downgrades a Commit attack to a Heave one, which is a budget decision changing what
    /// the player reads as danger - the exact class of lie this system exists to prevent. Holding
    /// them apart from Strokes makes that structural rather than a promise in a comment.
    /// </summary>
    public RigStroke[] Bands = Array.Empty<RigStroke>();

    public RigOrnament Ornament = RigOrnament.None;

    /// <summary>A CLAIMED verb with no gesture, a category with no material row, or a degenerate
    /// force profile. Draw the marked failure and warn once per distinct key.</summary>
    public bool IsMiss;

    /// <summary>Nothing claimed a verb. Draw NO rig and log once at info. This is not a failure.</summary>
    public bool IsNone;

    /// <summary>
    /// The miss figure must be drawn in <see cref="VisualRows.Miss"/>'s magenta at full alpha and MUST
    /// IGNORE both the resolved element colour and any colourOverride. Otherwise a miss on an enemy
    /// telegraph - where the colour is forced to salmon - renders in salmon and is invisible, which is
    /// the failure mode hiding inside the alarm.
    /// </summary>
    public bool IgnoreColourOverride;

    /// <summary>Dash pattern from the family's material: how many segments a stroke is broken into
    /// and how much of each period is gap. 1/0 is continuous. This is what makes an insect's mandible
    /// read as chitin without costing a stroke per segment.</summary>
    public int Segments = 1;
    public float Gap;

    /// <summary>Lateral and vertical amplitude, decided once. 1.0 is "exactly as authored".</summary>
    public float LateralK = 1f;
    public float VerticalK = 1f;

    /// <summary>Family-wide multiplier on every stroke's width, from the material's `stroke`.</summary>
    public float StrokeWidthK = 1f;

    /// <summary>Beyond this camera distance in tiles, emit only the PRIMARY stroke. Carried on the
    /// plan so the renderer applies LOD without re-deriving anything.</summary>
    public float PrimaryOnlyBeyond = 22f;

    /// <summary>Beyond this, emit no rig at all.</summary>
    public float NoRigBeyond = 34f;

    public string Key = "";
    public string Family = "";

    /// <summary>The derived sentence, for ATTACKFX_DUMP. Presentation only.</summary>
    public string Sentence = "";

    /// <summary>
    /// The distinctness key: mount set, stroke kinds in order, declared echo axis and count, which
    /// u-function drives what, ornament family, band count.
    ///
    /// IT EXCLUDES THE IDENTITY SEED BY CONSTRUCTION - every token is appended by a row from an
    /// AUTHORED value, before the seed is consulted. That is not fastidiousness: this project shipped
    /// a distinctness metric measured over a field the seed jittered, so it could never fail, and it
    /// had to be rebuilt. A metric the seed can move is a metric that cannot fail.
    /// </summary>
    public string StructureKey = "";

    /// <summary>
    /// Where on a body this limb takes its root: an ordered preference list, first published wins,
    /// chosen by <see cref="BodySockets.Pick"/> - the one picker the body also calls, so the drawn
    /// limb and the posed chain can never choose different sockets (spec D9, 6.3).
    ///
    /// Empty on <see cref="None"/> and on every absence: nothing claimed a verb, so there is no limb
    /// to root. Every enemy list ends in a socket every body publishes, so an enemy with a body
    /// never falls back to the body radius; a player strike has no body and uses today's root.
    ///
    /// DELIBERATELY OUTSIDE <see cref="StructureKey"/>. The key measures what the limb IS, and where a
    /// creature grows it from is a property of the body, not of the figure - letting sockets in would
    /// make two identical figures on different anatomy count as distinct, and the distinctness metric
    /// would pass by inflating itself, which is the defect it was rebuilt to refuse.
    /// </summary>
    public BodySocket[] SocketPrefs = Array.Empty<BodySocket>();

    /// <summary>Which body degree of freedom carries this verb (spec D10, 5.7). None on absences,
    /// and on the miss rig, which declares [CORE] None so the body substitutes a Brace (5.7.4)
    /// rather than acting out a verb nobody authored.</summary>
    public StrikeStyle Style;

    /// <summary>
    /// The named shared constructions this row was built from (<c>Blade</c>, <c>Guard</c>, <c>Haft</c>, <c>Lance</c>,
    /// <c>GroundRing</c>), distinct and ordinally sorted; empty for a row that called none. The weapon rows are the
    /// one place the swing effect and the solid held item describe the same object, and these names are what
    /// <see cref="AttackRig.ConstructionParts"/> ties to the held grammar's chassis words, so a lint can hold the two
    /// together (<c>RigConstructionsHaveStations</c>, people spec 5.14.3). Presentation bookkeeping only: outside
    /// <see cref="StructureKey"/>, the sentence and the T34 golden, so recording it moved no rig.
    /// </summary>
    public string[] Constructions = Array.Empty<string>();

    /// <summary>
    /// The stroke that IS the part that cuts (D146: "ornaments shed from the part that cuts: the blank, the bit's span,
    /// the head, the point, the focus"), or -1 when the row declared none (bare hands, every creature row and
    /// humanoid_overhead). The two humanoid rows built from the shared Blade and Lance constructions, humanoid_swing and
    /// humanoid_thrust, mark theirs because the construction does; an enemy never reads it, since an enemy never takes
    /// an edge (For's gate). A held edge sheds from it; without an edge nothing reads it.
    /// </summary>
    public int CutStroke = -1;

    /// <summary>The held grammar's slot word for <see cref="CutStroke"/> (<c>blank</c>, <c>bit</c>, <c>head</c>,
    /// <c>point</c>, <c>focus</c>, <c>limbs</c>), "" when none: the word the construction lint checks on the class's
    /// chassis, so the effect cannot shed from a part the solid item does not have.</summary>
    public string CutPart = "";

    /// <summary>Non-null when the plan is a miss: what failed, in words a warning can print.</summary>
    public string? MissReason;

    /// <summary>Non-null when the plan draws but something is off - an over-budget stroke count, a
    /// config file that would not parse. Warn once per distinct key.</summary>
    public string? Notice;

    /// <summary>Non-null when nothing claimed a verb: why, for the info log.</summary>
    public string? AbsenceReason;

    /// <summary>
    /// Nothing claims a verb here.
    ///
    /// A fresh instance each time rather than a shared singleton, deliberately: every field on this
    /// type is public and mutable for the renderer's benefit, and a shared empty plan is one careless
    /// assignment away from teaching every unclaimed carrier in the game to draw something. Consumers
    /// test <see cref="IsNone"/>, never reference identity.
    /// </summary>
    public static RigPlan None => NoneBecause("no identity claimed for this carrier");

    public static RigPlan NoneBecause(string reason) => new() { IsNone = true, AbsenceReason = reason };

    public int SampleCount => Samples.Length / 4;

    /// <summary>True when this plan has a limb worth drawing at all.</summary>
    public bool Any => Strokes.Length > 0;

    /// <summary>
    /// The appear gate, the drive and the channel arithmetic, in one allocation-free call.
    ///
    /// Returns false when the stroke is not drawn yet - a ground ring before contact, a crack before
    /// the smash lands. A false here is a SKIP, never a zero-sized draw: a degenerate ribbon still
    /// costs its vertices and still writes into an additive surface.
    /// </summary>
    public bool TryLocal(in RigStroke stroke, int index, double u,
                         out float x, out float y, out float z, out float lag)
    {
        x = y = z = lag = 0f;
        if (index < 0 || index >= stroke.Count) return false;
        if (!TryRebase(stroke, u, out var uu)) return false;

        var o = (stroke.First + index) * 4;
        var sx = Samples[o];
        var sz = Samples[o + 1];
        var sy = Samples[o + 2];
        lag = Samples[o + 3];

        var d = stroke.Drive.Active ? (float)stroke.Drive.Evaluate(uu) : 1f;
        var ex = 1f; var sp = 1f; var hg = 1f; var rad = 1f; var sc = 1f; var sep = 1f;
        var adv = 0f; var lift = 0f;
        switch (stroke.Drive.Active ? stroke.Drive.Channel : RigChannel.None)
        {
            case RigChannel.Extent: ex = d; break;
            case RigChannel.Spread: sp = d; break;
            case RigChannel.Height: hg = d; break;
            case RigChannel.Radial: rad = d; break;
            case RigChannel.Lift: lift = d; break;
            case RigChannel.Advance: adv = d; break;
            case RigChannel.Separate: sep = d; break;
            case RigChannel.Scale: sc = d; break;
        }

        x = sx * ex * sc + adv + stroke.OffX;
        z = sz * sp * rad * sc + stroke.OffZ * sep;
        y = sy * hg * rad * sc + stroke.OffY * sep + lift;
        return true;
    }

    /// <summary>
    /// The appear gate and re-base, written once for <see cref="TryLocal"/> and <see cref="DriveAt"/>.
    /// The body poses from the drive the renderer applied; two copies of this arithmetic would agree
    /// the day they were written and let the jaw and the drawn jaws drift apart after (spec D11).
    /// Returns false while the stroke is gated off, with <paramref name="uu"/> at 0.
    /// </summary>
    private static bool TryRebase(in RigStroke stroke, double u, out double uu)
    {
        uu = double.IsFinite(u) ? Math.Clamp(u, 0.0, 1.0) : 0.0;
        if (stroke.Appear > 0f)
        {
            if (uu < stroke.Appear)
            {
                uu = 0.0;
                return false;
            }
            // Re-base rather than gate alone, so the seven curves cover every terminal event without
            // an eighth one shaped like (u - 0.85) / 0.15.
            uu = (uu - stroke.Appear) / Math.Max(1e-4, 1.0 - stroke.Appear);
        }
        return true;
    }

    /// <summary>
    /// The stroke's drive value at progress u, through the same appear re-base TryLocal applies:
    /// the number the body normalises its strike progress from (spec 5.7.2, D11), so the posed jaw
    /// opens and closes with the drawn one rather than with a curve of its own.
    ///
    /// NaN when the drive is inactive - a stroke with no drive has no progress to report, and a 0 or
    /// a 1 here would be a plausible number the body could not tell from a real one. Below the appear
    /// gate it answers the drive at the re-based origin (Evaluate(0)), where the stroke will start
    /// when it appears. No shipped primary has an appear gate today; this is the rule, not a fix.
    /// </summary>
    public double DriveAt(in RigStroke stroke, double u)
    {
        if (!stroke.Drive.Active) return double.NaN;
        TryRebase(stroke, u, out var uu);
        return stroke.Drive.Evaluate(uu);
    }

    /// <summary>
    /// Where the primary stroke's root sits at u = 0, in limb units: the least local x over its
    /// samples, and whether that sample has no lateral or vertical offset. This is what decides what
    /// a body socket can move (spec 6.4, D39): a primary starting at the root with no offset is
    /// ROOTED (the socket becomes its origin), one starting within 0.4 of the reach - or at the root
    /// but offset - is NEAR, and one living further out is a FRONT figure that stays on the carrier's
    /// front, because dragging two jaw arcs' ends back to the mouth would turn them into a loop.
    ///
    /// XMin is NaN when there is no root to move: no strokes, or a FIELD primary, which is a rim
    /// placement the socket mapping never corrects. A FIELD rim's own x runs negative, and reporting
    /// that as a root would class every ooze as ROOTED - a plausible answer that is wrong - so the
    /// caller tests the mount first and gets a NaN it cannot mistake for a position if it does not.
    /// The primary is the stroke flagged Primary, else Strokes[0] (the rule spec 5.7.2 also uses).
    /// </summary>
    public (float XMin, bool ZeroOffsetAtRoot) PrimaryRoot()
    {
        if (Strokes.Length == 0) return (float.NaN, false);
        var primary = Strokes[0];
        foreach (var s in Strokes)
            if (s.Primary) { primary = s; break; }
        if (primary.Mount == RigMount.Field) return (float.NaN, false);

        var xMin = float.NaN;
        var zero = false;
        for (var i = 0; i < primary.Count; i++)
        {
            if (!TryLocal(primary, i, 0.0, out var x, out var y, out var z, out _)) continue;
            // Strictly less, so a tie keeps the earlier sample: sample 0 is the root on every row
            // the rule classes as ROOTED.
            if (float.IsNaN(xMin) || x < xMin)
            {
                xMin = x;
                // A tolerance, not an exact zero: the aberration family twist rotates even a root
                // sample (by an angle of zero) about the curve's centroid, and that round trip
                // leaves ~1e-7 behind. The smallest real root offset a row authors is
                // dragon_breath's 0.027, so the two cannot be confused.
                zero = Math.Abs(y) <= RootOffsetEpsilon && Math.Abs(z) <= RootOffsetEpsilon;
            }
        }
        return (xMin, zero);
    }

    /// <summary>What counts as "no offset" at a root, in limb units. See <see cref="PrimaryRoot"/>.</summary>
    public const float RootOffsetEpsilon = 1e-4f;

    /// <summary>
    /// The one mount formula, for every mount.
    ///
    /// The four mounts in the design read as four different rules - FRONT rides u minus a per-sample
    /// lag, WAKE rides u minus a base plus a per-sample span, PIVOT and FIELD ride u itself. They are
    /// one rule with different authored constants, and writing it once is what stops an ooze's inner
    /// rim (a FIELD stroke that must trail by 0.18 so the pool reads as spreading rather than as a
    /// shockwave) from needing a fifth mount nobody else would ever use.
    /// </summary>
    public double MountParam(in RigStroke stroke, double u, float lag)
        => Math.Clamp(u - (stroke.LagBase + lag * stroke.LagSpan), 0.0, 1.0);

    /// <summary>A Point stroke's radius at progress u - Scale is the only channel that reaches it.</summary>
    public float PointRadiusAt(in RigStroke stroke, double u)
    {
        if (!stroke.Drive.Active || stroke.Drive.Channel != RigChannel.Scale) return stroke.PointRadius;
        var uu = stroke.Appear > 0f
            ? (Math.Clamp(u, 0.0, 1.0) - stroke.Appear) / Math.Max(1e-4, 1.0 - stroke.Appear)
            : u;
        return stroke.PointRadius * (float)stroke.Drive.Evaluate(uu);
    }
}

/// <summary>
/// WHAT A LIMB IS MADE OF, per creature category.
///
/// The verb chooses the skeleton; the family chooses the material. A beast's bite is organic and
/// torn, an insect's mandible is chitinous and segmented, a construct's is heavy stone with no fray
/// at all - and those are the SAME two-jaw skeleton. Separating them is what buys 27 verbs x 9
/// families of read out of 37 authored rows.
/// </summary>
/// <param name="Stroke">Width multiplier on every stroke in the family.</param>
/// <param name="Taper">Width falloff to the free end. Negative BULGES - an ooze throws blobs.</param>
/// <param name="Segments">Dash count along a stroke. 1 is continuous.</param>
/// <param name="Gap">Fraction of each dash period that is empty.</param>
/// <param name="Fray">Edge raggedness amplitude in limb units.</param>
/// <param name="FrayFreq">Fray frequency, used when the element's own shape word authors none.</param>
/// <param name="Teeth">Wave frequency along a closing jaw's edge. 0 = a smooth edge.</param>
/// <param name="Lag">The family's baseline lag behind the live front, in u.</param>
/// <param name="Twist">Degrees of Deform.Twist applied to EVERY stroke of EVERY verb in the family.
/// Non-zero for exactly one family, and that is the aberration read.</param>
/// <param name="Bow">How far a stroke bends out of a straight line.</param>
/// <param name="OrnamentRate">0 to 1; how much the limb sheds.</param>
/// <param name="IsMiss">The marked-failure material, for a category with no row.</param>
public sealed record RigMaterial(
    double Stroke, double Taper, int Segments, double Gap, double Fray, int FrayFreq,
    int Teeth, double Lag, double Twist, double Bow, double OrnamentRate, bool IsMiss = false)
{
    /// <summary>
    /// What a category with no row in a file that DID load gets: no taper, maximum fray, no ornament.
    /// A content gap, not a plausible default - the same posture VisualRows.ShapeFor takes for an
    /// unknown shape word, and for the same reason: eight shipped words went unnoticed for months
    /// because three switch statements each fell through to something reasonable-looking.
    /// </summary>
    public static readonly RigMaterial Miss =
        new(Stroke: 1.0, Taper: 0.0, Segments: 1, Gap: 0.0, Fray: 0.35, FrayFreq: 7, Teeth: 0,
            Lag: 0.0, Twist: 0.0, Bow: 0.0, OrnamentRate: 0.0, IsMiss: true);
}

/// <summary>
/// Everything Definitions.JSON/attack-rigs.json carries, in one object.
///
/// Held as a record rather than as consts scattered through the rig for the reason ForceTuning gives:
/// a const here plus a JSON row there is two copies of one table, which is the named defect this
/// codebase keeps paying for.
/// </summary>
public sealed record RigConfig(
    IReadOnlyDictionary<string, RigMaterial> Materials,
    ForceTuning Tuning,
    int PrimarySamples,
    int SecondarySamples,
    int RingSamples,
    int OrnamentMax,
    int MaxStrokes,
    float PrimaryOnlyBeyond,
    float NoRigBeyond);

/// <summary>
/// THE VERB TABLE, AND THE DERIVATION THAT FEEDS IT.
///
/// <see cref="For"/> is called ONCE, from SweptAttack.Show, and never per frame. The derivation order
/// is fixed and each stage may only read what precedes it:
///
///   1. CLAIM GATE      nothing claimed -> no rig, no magenta, one info log.
///   2. KEY -> GESTURE  the exact shipped "{category}_{verb}" or "weapon:{class}". No verb-only
///                      fallback, no nearest match, no prefix strip: answering a plausible gesture
///                      for a verb the creature does not have is worse than answering nothing.
///   3. FAMILY -> MATERIAL  what the limb is made of.
///   4. ELEMENT ROW -> facets, fray and the ornament word. The rig calls VisualRows.ShapeFor through
///                      the ShapeProfile it is HANDED and resolves no shape table of its own.
///   5. FORCE -> AMPLITUDE  the ForceProfile's heft against the ceilings, applied once.
///   6. SEED -> MICRO-VARIATION  stroke count inside the verb's range, uneven lengths, spacing
///                      jitter, crossing parity. NEVER mount, generator, echo axis, gather function,
///                      band count or ornament family.
///   7. FLATTEN         one float[], the Scaffold intermediates dropped.
/// </summary>
public static class AttackRig
{
    // The limb frame's three axes, named once. Godot's Vector3.Forward is -Z and Vector3.Back is +Z,
    // which is exactly the kind of thing that reads correctly and compiles wrong, so the rig names
    // its own axes by what they MEAN here rather than by the engine's screen-space words.
    private static readonly Vector3 Reach = new(1f, 0f, 0f);
    private static readonly Vector3 Up = new(0f, 1f, 0f);
    private static readonly Vector3 Lateral = new(0f, 0f, 1f);

    /// <summary>
    /// How much the element's own shape word modulates the family's fray.
    ///
    /// The shape word MODULATES the material; it does not multiply it. Twenty of the twenty-seven
    /// shipped archetype templates carry only ["physical"], whose row is `blunt` - and blunt ships
    /// ripple 0.0. Multiplying would therefore have zeroed the fray channel for three quarters of the
    /// enemy roster while looking perfectly reasonable in the two cases anyone would have tested,
    /// which is precisely the monoculture this whole wave exists to break.
    /// </summary>
    private const float FrayShapeGain = 3.0f;

    private static readonly object Gate = new();
    private static RigConfig? _config;
    private static string? _configWarning;

    /// <summary>The loaded (or built-in) configuration. Thread-safe and loaded once.</summary>
    public static RigConfig Config
    {
        get { EnsureConfig(); return _config!; }
    }

    /// <summary>
    /// The force thresholds this build is running on. SweptAttack MUST pass this to
    /// ForceProfile.From: without it the file's `bands`, `edgeSpeed`, `amplitude` and `fade` blocks
    /// are parsed, held and never consulted, which is a configuration file that lies.
    /// </summary>
    public static ForceTuning Tuning => Config.Tuning;

    /// <summary>
    /// Non-null when attack-rigs.json was missing or would not parse and the built-in defaults are in
    /// use. The caller pushes ONE warning; this file cannot, because GD.PushWarning kills a headless
    /// process. Same degrade posture as vfx-limits.json.
    /// </summary>
    public static string? ConfigWarning
    {
        get { EnsureConfig(); return _configWarning; }
    }

    /// <summary>True when the shipped file was actually read.</summary>
    public static bool ConfigLoaded
    {
        get { EnsureConfig(); return _configWarning is null; }
    }

    /// <summary>Drop the cached configuration so the next read re-reads the file. For tooling and
    /// tests; the game loads once and never calls this.</summary>
    public static void Reload()
    {
        lock (Gate) { _config = null; _configWarning = null; }
    }

    /// <summary>Every key this table answers - the 27 enemy verbs and the 10 weapon classes. Exposed
    /// so a coverage test can be checked in BOTH DIRECTIONS against AttackProfileGenerator and
    /// CombatGen.WeaponProfiles rather than against a hand-copied list, which is the guard the three
    /// drifted shape tables lacked.</summary>
    public static IReadOnlyCollection<string> GestureKeys => Gestures.Keys;

    /// <summary>The material for a creature category, or null when the loaded file has no row.</summary>
    public static RigMaterial? MaterialFor(string? family)
        => family is not null && Config.Materials.TryGetValue(family, out var m) ? m : null;

    /// <summary>The weapon-class lookup key for a resolved <see cref="WeaponClass"/> word. The prefix is
    /// Core's <see cref="PlayerStrikes.WeaponKeyPrefix"/> (WEAPON_INTEGRATION_SPEC D30), not a literal
    /// of its own: CombatWorld's strike key and ProvingGround's alarm probes are built by
    /// PlayerStrikes.RigKey from the same constant, so the key a swing carries and the key this table
    /// is indexed by cannot drift apart by one spelling. Same string as before ("weapon:" + class).</summary>
    public static string WeaponKey(string weaponClass) => PlayerStrikes.WeaponKeyPrefix + weaponClass;

    // ---- the derivation ------------------------------------------------------------------------

    /// <summary>
    /// Derive the limb for one carrier. Called once, at Show.
    ///
    /// <paramref name="edge"/> (people spec 5.14.3, D146, replacing D62's ornament float; WE4) is the composed held
    /// item's working edge. NULL - the default, and what every enemy, skill and capsule-mode caller passes by passing
    /// nothing - runs every statement exactly as before, byte for byte (T34, the ATTACKFX_DUMP and SKILLFX_DUMP
    /// captures): no field of the plan reads it. Only SweptAttack passes one, for a WeaponFx spec while
    /// PeopleMode.Enabled (WE6), and then it moves the ORNAMENT'S PLACES AND SIZE AND NOTHING ELSE: the strokes, the
    /// samples, the bands, the amplitudes, the structure key, the word, the count and the rate are the edge-less plan's,
    /// so a better sword still reads as more of the same ornament (D18) and a held item can never change what the
    /// limb IS. An edge handed to a rig that is not a player weapon's is ignored with a notice (the enemy rigs are
    /// byte-identical by contract, T34, whatever a caller does); an edge with impossible numbers is a marked failure,
    /// the rule this method already applies to a degenerate force profile.
    /// </summary>
    public static RigPlan For(StrikeIdentity? id, SweepSpec spec, ForceProfile force,
                              VisualRow row, ShapeProfile shape, HeldEdge? edge = null)
    {
        var cfg = Config;

        // STAGE 1 - THE CLAIM GATE. An ability has no AttackId, a skill carrier is not a limb, bare
        // hands claim no class. All three are legitimate and all three draw nothing.
        if (id is null) return Absence(cfg, "carrier claims no strike identity");
        if (!id.Claimed) return Absence(cfg, $"nothing claims a verb for {Describe(id)}");

        // A Rect carrier is a body volume translating along its facing. It publishes no leading edge,
        // so there is nothing for a limb to ride - the identical rule DrawMotes already applies, said
        // once here instead of twice by omission. This is an absence, not a miss: the carrier is
        // working exactly as designed and magenta over it would be magenta over a working feature.
        if (spec.Kind == SweepKind.Rect)
            return Absence(cfg, $"carrier kind Rect publishes no leading edge for {Describe(id)}");

        // Claimed with an empty key is a caller bug: it demands a marked failure while giving the
        // warning nothing to name. Loud, and named as the caller's fault rather than the table's.
        if (string.IsNullOrEmpty(id.Key))
            return Miss(cfg, id, force, shape,
                        $"strike identity for '{id.IdentitySalt}' is Claimed with an EMPTY key - " +
                        "the caller demanded a marked failure with nothing to look up");

        // STAGE 2 - KEY -> GESTURE, on the exact shipped id.
        if (!Gestures.TryGetValue(id.Key, out var gesture))
            return Miss(cfg, id, force, shape,
                        $"no gesture authored for attack key '{id.Key}' (source '{id.IdentitySalt}', " +
                        "family '" + id.Family + "'); it should have come from AttackRig.Gestures");

        // STAGE 3 - FAMILY -> MATERIAL.
        var material = MaterialFor(id.Family);
        if (material is null)
            return Miss(cfg, id, force, shape,
                        $"no material row for category '{id.Family}' in " +
                        "Definitions.JSON/attack-rigs.json (source '" + id.IdentitySalt + "')");

        // The only mechanism in the whole design that catches bad NUMBERS rather than bad names. A
        // degenerate profile is drawn at the miss hue with the Commit anticipation count, so bad
        // numbers look alarming instead of merely small.
        if (force.IsDegenerate)
            return Miss(cfg, id, force, shape,
                        $"degenerate force profile for '{id.Key}' (source '{id.IdentitySalt}'): " +
                        $"windup {id.ShippedWindupMs}ms active {id.ActiveMs}ms " +
                        $"recovery {id.RecoveryMs}ms damage x{id.DamageMult}");

        // THE HELD EDGE'S TWO GATES, after every check above so a miss for a bad name or bad timings still wins and
        // says what it always said. A rig that is not a player weapon's never takes an edge: the enemy rig golden
        // (T34) is a contract about the PLAN, so it must hold even against a caller that hands an enemy an edge by
        // mistake. That is not a failure of the rig - the limb is exactly the creature's - so it draws as authored and
        // says once what it dropped. Impossible numbers are the caller's bug and draw the marked failure, the same
        // posture as the degenerate force profile: a NaN or an inverted span silently clamped into "some span" would
        // place the glyphs plausibly and wrongly, which is the failure this file exists to refuse.
        string? edgeNotice = null;
        if (edge is not null && !id.Key.StartsWith(PlayerStrikes.WeaponKeyPrefix, StringComparison.Ordinal))
        {
            edgeNotice = $"[rig] '{id.Key}' was handed a held edge (length {edge.Length:0.###}, " +
                         $"{edge.EdgeFrom:0.###}-{edge.EdgeTo:0.###}); only a player weapon rig takes one (D146), " +
                         "so it was ignored and the rig is drawn as authored.";
            edge = null;
        }
        if (edge is not null && EdgeProblem(edge) is { } bad)
            return Miss(cfg, id, force, shape,
                        $"degenerate held edge for '{id.Key}' (source '{id.IdentitySalt}'): {bad} - " +
                        $"length {edge.Length} span {edge.EdgeFrom}-{edge.EdgeTo}");

        // STAGES 4-7 happen inside the builder, in that order.
        var build = new RigBuild(cfg, id, spec, force, row, shape, material, edge);
        gesture(build);

        // A mount no carrier kind publishes. FIELD is a rim placement and only a Disc has a rim; the
        // six rows that bind it are the six whose archetype template ships shape "circle". If a
        // content edit ever changes one of those shape words, the rig would otherwise draw a rim
        // fanned around a blade and look merely odd. It is a content gap and it is treated as one.
        if (build.BindsField && spec.Kind != SweepKind.Disc)
            return Miss(cfg, id, force, shape,
                        $"gesture '{id.Key}' binds the FIELD mount, which only a Disc carrier " +
                        $"publishes, but this carrier compiled as {spec.Kind} (source " +
                        $"'{id.IdentitySalt}')");

        var plan = build.Finish();
        if (edgeNotice is not null) plan.Notice = plan.Notice is null ? edgeNotice : plan.Notice + " " + edgeNotice;
        return plan;
    }

    // ---- the held edge (people spec 5.14.3, D146; WE4) ---------------------------------------------------------

    /// <summary>
    /// The glyph's half-size per tile of the held model's length (D62: ornaments "sized by the class's model length").
    /// 0.05 puts the shipped sword_1h (0.95 tiles) at a 0.0475-tile half - a glyph about a tenth of the blade across,
    /// inside the 0.025-0.16 band the renderer already holds its motes in - so the sword's glyphs read as the same
    /// size class they did before the edge existed, and only the knife and the greatsword move away from it, in the
    /// direction their silhouettes already say. One number for every class, because a per-class size table would be
    /// a second copy of the class lengths, which weapon-parts-*.json already owns.
    /// </summary>
    public const float EdgeOrnamentHalfPerLength = 0.05f;

    /// <summary>
    /// The smallest radial span, in limb units, over which ornaments are spread. Below it the edge maps onto a point of
    /// the cutting part (a bow's limbs sit on one radius from the grip; a span that misses the part leaves nothing), and
    /// spacing "evenly" over nothing would stack every glyph in one place - the very defect the edge exists to fix
    /// (WEAPON_INTEGRATION_SPEC A.4 item 1). Such a plan keeps today's anchor and says why.
    /// </summary>
    public const float MinEdgeSpan = 1e-3f;

    /// <summary>The slack on a held edge's bounds: HeldGrammar rounds its fractions to 1e-4 (HeldGrammar.Round), so an
    /// edge that reaches the tip may print 1.0001 and is still the tip.</summary>
    private const float EdgeSlack = 1e-3f;

    /// <summary>
    /// Why a held edge is unusable, or null when it is usable: every number finite, a positive length, and a span
    /// inside the model with its ends in order (D146's fractions of grip-to-tip).
    /// </summary>
    public static string? EdgeProblem(HeldEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);
        if (!float.IsFinite(edge.Length) || !float.IsFinite(edge.EdgeFrom) || !float.IsFinite(edge.EdgeTo))
            return "a number is not finite";
        if (edge.Length <= 0f) return "the length is not positive";
        if (edge.EdgeFrom < -EdgeSlack || edge.EdgeTo > 1f + EdgeSlack)
            return "the span leaves the model (fractions of grip-to-tip run 0 to 1)";
        if (edge.EdgeTo - edge.EdgeFrom <= 0f) return "the span is empty or inverted";
        return null;
    }

    /// <summary>
    /// WHAT EACH NAMED CONSTRUCTION IS ON THE HELD ITEM: the held grammar's chassis words (a station, a slot or a
    /// published anchor) it draws, as a list of requirements, each satisfied by ANY of its words. The weapon rows
    /// already share these constructions with the chassis's vocabulary (people spec fact 143), and this table is the
    /// one place that says so in code, so <c>RigConstructionsHaveStations</c> (spec 5.14.3, T77's moved case) can hold
    /// every <c>weapon:&lt;class&gt;</c> row to its class's chassis: rename a slot, or move a class to a chassis with no
    /// guard, and the swing that still draws one goes red instead of drifting from the object it decorates.
    ///
    /// <c>Haft</c> names two words because the grammar names one part two ways - <c>haft</c> on the hafted chassis,
    /// <c>shaft</c> on the pole (the staff) - and it is the same shaft in the hand. <c>Lance</c> is a shaft with a point
    /// riding its tip, so it requires both. <c>GroundRing</c> requires nothing: it draws the GROUND answering a landed
    /// mass, not a part of the item, and inventing a chassis word for it would be the fourth vocabulary this file
    /// refuses to author.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyList<string>>> ConstructionParts =
        new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>(StringComparer.Ordinal)
        {
            ["Blade"] = new[] { new[] { "blank" } },
            ["Guard"] = new[] { new[] { "guard" } },
            ["Haft"] = new[] { new[] { "haft", "shaft" } },
            ["Lance"] = new[] { new[] { "shaft" }, new[] { "point" } },
            ["GroundRing"] = Array.Empty<IReadOnlyList<string>>(),
        };

    // ---- loud answers --------------------------------------------------------------------------

    private static RigPlan Absence(RigConfig cfg, string reason)
    {
        var plan = RigPlan.NoneBecause(reason);
        plan.PrimaryOnlyBeyond = cfg.PrimaryOnlyBeyond;
        plan.NoRigBeyond = cfg.NoRigBeyond;
        return plan;
    }

    /// <summary>
    /// THE MISS RIG: three short strokes struck through the front as an X plus an upright bar,
    /// magenta at full alpha, no taper, no ornament, and drawn in NO other colour under any
    /// circumstance.
    ///
    /// The colour rule is the part that matters. Every enemy telegraph in the game forces its colour
    /// to salmon; a miss that honoured that override would render salmon-on-salmon and be invisible,
    /// so the alarm would be loudest exactly where it is least visible. IgnoreColourOverride is how
    /// that is said to the renderer.
    ///
    /// The anticipation strokes are still built, at whatever count the force profile decided, because
    /// a degenerate profile reports Commit and three converging strokes over a magenta X is a strictly
    /// louder answer than a bare X.
    /// </summary>
    private static RigPlan Miss(RigConfig cfg, StrikeIdentity id, ForceProfile force,
                                ShapeProfile shape, string reason)
    {
        var build = new RigBuild(cfg, id, null, force, null, shape, RigMaterial.Miss);
        build.MarkMiss(reason);
        build.Declare(RigGen.Beam, RigMount.Front, 3);

        // [CORE] with no style. The body turns that into its own [CORE] Brace substitution (5.7.4)
        // and prints it as one: a marked failure must not act out the verb it failed to find, and
        // CORE is published by every body, the MISS body included.
        build.Socket(StrikeStyle.None, BodySocket.Core);

        // Two crossed bars and one upright, all short, all through the front. Nothing about this
        // figure is derived from the attack: a marked failure that inherited the creature's own
        // proportions would start to look like a design.
        var slashA = Gen.Beam(0.34f, 4);
        Deform.Rotate(slashA, Up, 38f);
        Deform.Translate(slashA, Reach * 0.82f);
        build.Curve(slashA, RigMount.Front, primary: true, width: 1.6f, taper: 0f);

        var slashB = Gen.Beam(0.34f, 4);
        Deform.Rotate(slashB, Up, -38f);
        Deform.Translate(slashB, Reach * 0.82f);
        build.Curve(slashB, RigMount.Front, width: 1.6f, taper: 0f);

        var bar = Gen.Beam(0.30f, 4);
        Deform.Rotate(bar, Lateral, 90f);
        Deform.Translate(bar, Reach * 0.82f);
        build.Curve(bar, RigMount.Front, width: 1.6f, taper: 0f);

        build.NoOrnament();
        return build.Finish();
    }

    private static string Describe(StrikeIdentity id)
        => $"'{id.IdentitySalt}' (family '{id.Family}')";

    // ---- the configuration file ----------------------------------------------------------------

    /// <summary>
    /// The built-in defaults, which MUST stay identical to Definitions.JSON/attack-rigs.json. A
    /// missing or unparseable file then degrades to exactly what the file would have said, and the
    /// only difference the player could ever see is the one warning. Same contract as vfx-limits.json
    /// and as ForceTuning.Shipped.
    /// </summary>
    private static readonly Dictionary<string, RigMaterial> ShippedMaterials = new(StringComparer.OrdinalIgnoreCase)
    {
        ["beast"] = new(1.00, 0.85, 1, 0.00, 0.10, 3, 5, 0.10, 0, 0.18, 0.5),
        ["ooze"] = new(1.30, -0.25, 1, 0.00, 0.22, 2, 0, 0.18, 0, 0.10, 0.9),
        ["insect"] = new(0.70, 0.00, 4, 0.22, 0.04, 6, 3, 0.06, 0, 0.00, 0.3),
        ["construct"] = new(1.60, 0.00, 1, 0.00, 0.00, 0, 0, 0.22, 0, 0.00, 1.0),
        ["undead"] = new(0.55, 0.10, 1, 0.00, 0.26, 9, 0, 0.14, 0, 0.12, 0.6),
        ["elemental"] = new(1.00, 0.00, 1, 0.00, 0.14, 4, 0, 0.04, 0, 0.00, 0.8),
        ["aberration"] = new(0.85, 0.40, 1, 0.00, 0.18, 5, 0, 0.24, 22, 0.22, 0.7),
        ["dragon"] = new(1.45, 0.60, 1, 0.00, 0.12, 4, 7, 0.16, 0, 0.20, 0.8),
        ["humanoid"] = new(0.95, 0.30, 1, 0.00, 0.00, 0, 0, 0.08, 0, 0.05, 0.4),
        ["player"] = new(0.95, 0.35, 1, 0.00, 0.00, 0, 0, 0.08, 0, 0.05, 0.4),
    };

    /// <summary>
    /// The built-in sample budget, IDENTICAL to what attack-rigs.json ships.
    ///
    /// Identical is the whole contract, not a coincidence: a missing file must degrade to exactly
    /// what the file would have said, so the only difference anyone can ever observe is the one
    /// warning. A built-in that "improved on" the file would mean a machine with a broken content
    /// root drew a different game from one without, and nothing on screen would say so.
    ///
    /// That matters here because maxStrokes 6 is a number four authored rows exceed -
    /// elemental_eruption (a rim plus six to eight columns) and dragon_breath (a held mouth plus a
    /// six-ray spray) always, ooze_splash and construct_smash at the top of their seeded ranges. They
    /// are drawn WHOLE and raise a Notice; see RigBuild.Finish for why a cost ceiling does not get to
    /// edit a creature. Raising the file's maxStrokes to 9 silences it and costs, at the very worst,
    /// nine strokes of sixteen samples on one attack.
    /// </summary>
    private static RigConfig BuiltIn() => new(
        Materials: ShippedMaterials,
        Tuning: ForceTuning.Shipped,
        PrimarySamples: 10,
        SecondarySamples: 6,
        RingSamples: 16,
        OrnamentMax: 4,
        MaxStrokes: 6,
        PrimaryOnlyBeyond: 22f,
        NoRigBeyond: 34f);

    private static void EnsureConfig()
    {
        lock (Gate)
        {
            if (_config is not null) return;

            var root = ContentPaths.TryGetContentRoot();
            if (root is null)
            {
                _config = BuiltIn();
                _configWarning = "[rig] no content root: attack-rigs.json could not be located, so " +
                                 "every creature is drawn on the built-in material defaults. Check " +
                                 "GAME1_CONTENT_ROOT.";
                return;
            }

            var path = Path.Combine(root, "Definitions.JSON", "attack-rigs.json");
            try
            {
                var obj = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                _config = Parse(obj);
                _configWarning = null;
            }
            catch (Exception e)
            {
                _config = BuiltIn();
                _configWarning = $"[rig] {path} is missing or would not parse ({e.GetType().Name}), " +
                                 "so the built-in material defaults are in use. They are identical to " +
                                 "the shipped file, so nothing looks different - but nothing you edit " +
                                 "in that file takes effect either.";
            }
        }
    }

    private static RigConfig Parse(JsonObject root)
    {
        var defaults = BuiltIn();

        var materials = new Dictionary<string, RigMaterial>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetPropertyValue("materials", out var mnode) && mnode is JsonObject mats)
            foreach (var (key, value) in mats)
            {
                // A leading underscore is documentation for the next person, exactly as visual-rows
                // treats `_note`. It is not a category.
                if (key.StartsWith('_') || value is not JsonObject m) continue;

                // A field the row OMITS falls back to the shipped value for that same category, not
                // to a neutral zero. The neutral version reads well and is wrong: a designer deleting
                // the `fray` line from the undead row would have silently turned off the whole fray
                // channel for every skeleton in the game and nothing would have looked broken - which
                // is the failure mode this file exists to refuse. Only a category the shipped table
                // has never heard of falls back to neutral, and that is a NEW row, where neutral is
                // the honest answer to "we have no idea what this is made of".
                var d = ShippedMaterials.TryGetValue(key, out var known)
                    ? known
                    : new RigMaterial(1.0, 0.0, 1, 0.0, 0.0, 0, 0, 0.0, 0.0, 0.0, 0.0);

                materials[key] = new RigMaterial(
                    Stroke: N(m, "stroke", d.Stroke),
                    Taper: N(m, "taper", d.Taper),
                    Segments: (int)N(m, "segments", d.Segments),
                    Gap: N(m, "gap", d.Gap),
                    Fray: N(m, "fray", d.Fray),
                    FrayFreq: (int)N(m, "frayFreq", d.FrayFreq),
                    Teeth: (int)N(m, "teeth", d.Teeth),
                    Lag: N(m, "lag", d.Lag),
                    Twist: N(m, "twist", d.Twist),
                    Bow: N(m, "bow", d.Bow),
                    OrnamentRate: N(m, "ornamentRate", d.OrnamentRate));
            }

        // A file that loaded but carried no materials at all is not a content gap in one category, it
        // is a file that does not do its job; fall back whole rather than answering the miss material
        // for every creature in the game.
        if (materials.Count == 0)
            foreach (var (k, v) in ShippedMaterials) materials[k] = v;

        var bands = Obj(root, "bands");
        var edge = Obj(root, "edgeSpeed");
        var amp = Obj(root, "amplitude");
        var fade = Obj(root, "fade");
        var samples = Obj(root, "samples");
        var lod = Obj(root, "lod");

        // EVERY number the file carries is read, including the five the first draft of this loader
        // left on the floor - frontWidthSlow, frontWidthFast, maxPersistSteps, heaviestSelectionWeight
        // and neutralSeconds. They happen to equal ForceTuning's own defaults today, so dropping them
        // was invisible; it would have stayed invisible right up until a designer changed
        // frontWidthFast, watched nothing happen, and concluded the channel did not work. A config
        // file that parses a field and ignores it is a config file that lies, which is a worse defect
        // than not shipping the field at all.
        //
        // Anything the file does NOT name keeps ForceTuning's own default, field by field rather than
        // all-or-nothing, because the record's defaults ARE the shipped numbers.
        var t = ForceTuning.Shipped;
        var tuning = t with
        {
            FlickMs = N(bands, "flickMs", t.FlickMs),
            SwingMs = N(bands, "swingMs", t.SwingMs),
            HeaveMs = N(bands, "heaveMs", t.HeaveMs),
            EdgeSlow = N(edge, "slow", t.EdgeSlow),
            EdgeFast = N(edge, "fast", t.EdgeFast),
            FrontWidthSlow = N(edge, "frontWidthSlow", t.FrontWidthSlow),
            FrontWidthFast = N(edge, "frontWidthFast", t.FrontWidthFast),
            MaxPersistSteps = (int)N(edge, "maxPersistSteps", t.MaxPersistSteps),
            MaxLag = N(amp, "maxLag", t.MaxLag),
            MaxSplay = N(amp, "maxSplay", t.MaxSplay),
            MaxRise = N(amp, "maxRise", t.MaxRise),
            WeightK = N(amp, "weightK", t.WeightK),
            DamageK = N(amp, "damageK", t.DamageK),
            HeaviestSelectionWeight = (long)N(amp, "heaviestSelectionWeight", t.HeaviestSelectionWeight),
            FadeMinSeconds = N(fade, "minSeconds", t.FadeMinSeconds),
            FadeMaxSeconds = N(fade, "maxSeconds", t.FadeMaxSeconds),
            NeutralFadeSeconds = N(fade, "neutralSeconds", t.NeutralFadeSeconds),
        };

        return new RigConfig(
            Materials: materials,
            Tuning: tuning,
            PrimarySamples: Math.Max(2, (int)N(samples, "primary", defaults.PrimarySamples)),
            SecondarySamples: Math.Max(2, (int)N(samples, "secondary", defaults.SecondarySamples)),
            RingSamples: Math.Max(3, (int)N(samples, "ring", defaults.RingSamples)),
            OrnamentMax: Math.Max(0, (int)N(samples, "ornament", defaults.OrnamentMax)),
            MaxStrokes: Math.Max(1, (int)N(samples, "maxStrokes", defaults.MaxStrokes)),
            PrimaryOnlyBeyond: (float)N(lod, "primaryOnlyBeyond", defaults.PrimaryOnlyBeyond),
            NoRigBeyond: (float)N(lod, "noRigBeyond", defaults.NoRigBeyond));
    }

    private static JsonObject? Obj(JsonObject root, string key)
        => root.TryGetPropertyValue(key, out var v) ? v as JsonObject : null;

    private static double N(JsonObject? src, string key, double fallback)
        => src is not null && src.TryGetPropertyValue(key, out var v) && v is JsonValue jv
           && jv.TryGetValue<double>(out var d) && double.IsFinite(d)
            ? d : fallback;

    // ---- local deformers -------------------------------------------------------------------------

    /// <summary>
    /// A fray whose envelope is RE-BASED rather than centred.
    ///
    /// Deform.Wave pins both endpoints of an open curve with a sin(pi*t) envelope, which is exactly
    /// right for a jaw whose root must stay attached and exactly wrong for a free end that is
    /// supposed to be ragged, and for a whip whose displacement must grow toward the tip. Re-basing
    /// here rather than adding two parameters to the shared Deform keeps one caller's need out of a
    /// table four other systems read - which is how the three drifted shape tables started.
    ///
    /// Open curves only: a closed ring must go through Deform.Wave, whose RingFreq guard is the only
    /// thing standing between five shipped elements and an invisible ripple.
    /// </summary>
    private static void Fray(Scaffold s, float amp, float freq, Vector3 dir, float fromT, bool towardTip)
    {
        if (Mathf.IsZeroApprox(amp) || freq <= 0f) return;
        var d = dir.Normalized();
        var span = Mathf.Max(1e-3f, 1f - fromT);
        foreach (var c in s.Curves)
        {
            if (c.Closed) continue;
            for (var i = 0; i < c.Pts.Count; i++)
            {
                var t = c.TOf(i);
                if (t < fromT) continue;
                var w = towardTip ? t : (t - fromT) / span;
                c.Pts[i] += d * amp * w * Mathf.Sin(Mathf.Tau * freq * t);
            }
        }
    }

    // ---- the builder ------------------------------------------------------------------------------

    /// <summary>
    /// The generator a structural group was built from. A CLOSED vocabulary, because it feeds the
    /// distinctness key: the first cut of that key let each row declare its own structure as free
    /// prose, which meant every row was trivially distinct from every other and the metric could not
    /// fail - which is precisely the defect this project already shipped once, measured over a field
    /// containing random jitter, and had to rebuild. A row can no longer mint uniqueness out of
    /// words; it can only commit to what it actually built.
    /// </summary>
    private enum RigGen { Arc, Beam, Ring, Point }

    /// <summary>How a structural group was repeated. Flags, because an echo can carry a rotation and
    /// a time phase and a scale step at once - and an ooze's two-rim pool differs from an elemental
    /// pulse's two rims in exactly that.</summary>
    [Flags]
    private enum RigEcho
    {
        None = 0,
        Reach = 1,
        Up = 2,
        Lateral = 4,
        Bearing = 8,
        Phase = 16,
        Scale = 32,
    }

    /// <summary>Where a stroke's per-sample lag weight comes from. Baked at flatten time, so nothing
    /// is evaluated per frame that could have been decided once.</summary>
    private enum LagShape
    {
        /// <summary>The whole stroke rides at LagBase.</summary>
        None,

        /// <summary>s = x. A heavy bar dragged round: its outer end is further behind.</summary>
        AlongReach,

        /// <summary>s = x^1.6. The tip lags hardest - a whip.</summary>
        TipHeavy,

        /// <summary>s = 0 for the inner half, ramping to 1 at the tip. A two-hander's blade trails
        /// the hands but its grip does not.</summary>
        OuterHalf,
    }

    /// <summary>
    /// The build-time scratch space. Allocates freely - it runs once, at Show - and hands back a
    /// RigPlan holding one float[] with the PolyCurve intermediates dropped.
    /// </summary>
    private sealed class RigBuild
    {
        private readonly RigConfig _cfg;
        private readonly StrikeIdentity _id;
        private readonly SweepSpec? _spec;
        private readonly ForceProfile _force;
        private readonly VisualRow? _row;
        private readonly ShapeProfile _shape;
        private readonly RigMaterial _mat;

        /// <summary>
        /// FNV-1a over StrikeIdentity.SeedKey, then xorshift: THE shared StableSeed stream. This file
        /// used to carry a private byte-identical copy of it, and so did SkillGrammar; two copies of
        /// one algorithm is the defect this codebase keeps paying for, so both now point at the one
        /// type (spec D33), which StableSeedTests holds bit-identical to the old copy - every shipped
        /// strike keeps its silhouette. Never string.GetHashCode: it is randomised per process in
        /// .NET, so the same creature would draw a different limb in a replay and a headless dump.
        ///
        /// The salt is the DEFINITION id, never the live entity id - two wolves in one pack must bite
        /// identically, a wolf and a dire wolf must not. Not readonly: Next() advances it in place.
        /// </summary>
        private StableSeed _seed;

        private readonly List<float> _samples = new(192);
        private readonly List<RigStroke> _strokes = new(9);
        private readonly List<RigStroke> _bands = new(3);
        private readonly List<string> _declared = new(8);

        /// <summary>Which lag profiles this rig actually uses. In the distinctness key because HOW a
        /// limb trails is structure, not decoration: a construct's bar lags linearly along its own
        /// length and an aberration's whip lags as x^1.6, and without this they are the same figure.</summary>
        private readonly HashSet<LagShape> _lagKinds = new();

        private bool _hasPrimary;
        private bool _bindsField;
        private bool _miss;
        private string? _missReason;
        private bool _noOrnament;
        private float _lateralScale = 1f;
        private BodySocket[]? _socketPrefs;
        private StrikeStyle _style;

        /// <summary>The held item's edge (D146), null on every rig that is not a player weapon's in mesh mode. Read by
        /// BuildOrnament alone, and only after every stroke exists, so nothing a row builds can depend on it.</summary>
        private readonly HeldEdge? _edge;

        /// <summary>The named constructions the row called (see <see cref="RigPlan.Constructions"/>).</summary>
        private readonly SortedSet<string> _constructions = new(StringComparer.Ordinal);

        private int _cutStroke = -1;
        private string _cutPart = "";

        internal RigBuild(RigConfig cfg, StrikeIdentity id, SweepSpec? spec, ForceProfile force,
                          VisualRow? row, ShapeProfile shape, RigMaterial mat, HeldEdge? edge = null)
        {
            _cfg = cfg;
            _id = id;
            _spec = spec;
            _force = force;
            _row = row;
            _shape = shape;
            _mat = mat;
            _edge = edge;
            _seed = new StableSeed(id.SeedKey);
        }

        // ---- what a row may read -----------------------------------------------------------------

        internal RigMaterial Mat => _mat;
        internal ShapeProfile Shape => _shape;

        /// <summary>True once any stroke has bound the Disc-only FIELD mount.</summary>
        internal bool BindsField => _bindsField;

        /// <summary>The element row's own motion word, which decides direction everywhere it appears
        /// - the same vocabulary the motes and the impact burst already read.</summary>
        internal string Motion => _row is null || _row.Motion.Length == 0 ? "out" : _row.Motion;

        /// <summary>Which way the blade travels. Read for a weapon's mirrored guard so a combo's
        /// second swing is visibly the mirror of its first, and never for anything else.</summary>
        internal int SweepDir => _spec is null ? 1 : (_spec.SweepDir >= 0 ? 1 : -1);

        /// <summary>Ring resolution. `Facets > 2` is the table's own convention for a faceted shape
        /// and 0 means smooth, so a faceted element draws its own facet count and a smooth one draws
        /// the ring budget. Generating at the flatten count rather than at 48 and resampling matters:
        /// resampling a 12-gon to 16 points produces a 16-gon, which silently destroys the facet
        /// channel - the same class of loss as the rim-ripple resonance this codebase already paid
        /// for once.</summary>
        internal int RingN => _shape.Facets > 2
            ? Math.Min(_cfg.RingSamples, _shape.Facets)
            : _cfg.RingSamples;

        /// <summary>The family's fray, modulated - never multiplied - by the element's shape word.</summary>
        internal float FrayAmp => (float)(_mat.Fray * (1.0 + _shape.Ripple * FrayShapeGain));

        /// <summary>The element's own ripple frequency when it authored one, else the family's.</summary>
        internal float FrayFreq => _shape.RippleFreq > 0 ? _shape.RippleFreq : Math.Max(1, _mat.FrayFreq);

        internal float Bow => (float)_mat.Bow;

        // The seed's ENTIRE remit: how many strokes inside the verb's authored range, how uneven
        // their lengths are, how their lateral spacing jitters, and which way a crossing pair
        // crosses. It may never move a mount, a generator, an echo axis, a gather function, the band
        // count or the ornament family - because those are exactly what the distinctness metric
        // measures, and a metric the seed can move is a metric that cannot fail. That is not
        // hypothetical: this project shipped that metric and had to rebuild it.
        internal int NextInt(int lo, int hiInclusive) => _seed.Int(lo, hiInclusive);
        internal float NextRange(float lo, float hi) => _seed.Range(lo, hi);
        internal bool NextChance(float p) => _seed.Chance(p);

        /// <summary>Suppress this row's lateral amplitude - an overhead comes DOWN, and a splay that
        /// read correctly on a horizontal swing reads as a shrug on a vertical one.</summary>
        internal void LateralScale(float k) => _lateralScale = k;

        internal void NoOrnament() => _noOrnament = true;

        /// <summary>Record that the row is built from a named shared construction (<see cref="RigPlan.Constructions"/>).
        /// A name with no <see cref="ConstructionParts"/> row throws: the lint that holds the rows to the chassis can
        /// only see names the table knows, so an unlisted construction would be a part of the swing no check reads.
        /// The throw lands in the rig tests, which build all 37 rows.</summary>
        internal void Construction(string name)
        {
            if (!ConstructionParts.ContainsKey(name))
                throw new InvalidOperationException(
                    $"construction '{name}' (row '{_id.Key}') has no AttackRig.ConstructionParts row");
            _constructions.Add(name);
        }

        /// <summary>
        /// Mark the stroke just added as THE PART THAT CUTS (D146), named by its held-grammar slot word: the stroke a
        /// held edge sheds its ornaments from. It records a word and an index and draws nothing, so a row that calls it
        /// is byte-identical to one that does not. One per row: a second call throws, for the reason
        /// <see cref="Socket"/> gives - the edge would shed from whichever call ran last, and nobody reading the row
        /// could tell which.
        /// </summary>
        internal void Cuts(string part)
        {
            if (_strokes.Count == 0)
                throw new InvalidOperationException($"row '{_id.Key}' marks a cutting part before adding a stroke");
            if (_cutStroke >= 0)
                throw new InvalidOperationException(
                    $"row '{_id.Key}' marks its cutting part twice ('{_cutPart}', then '{part}'); each row marks one");
            _cutStroke = _strokes.Count - 1;
            _cutPart = part;
        }

        /// <summary>
        /// Declare where on a body this limb roots and which body degree of freedom carries it (spec
        /// 6.3): one call per gesture, ordered preferences first-published-wins, ending in a socket
        /// every body publishes.
        ///
        /// A second call THROWS rather than overwriting. A row that declared twice - a shared helper
        /// declaring on the row's behalf, say - would otherwise keep whichever call ran last, and the
        /// body would pose a socket nobody can find by reading the row. The throw lands in the rig
        /// tests, which build all 37 rows, not in a play session.
        /// </summary>
        internal void Socket(StrikeStyle style, params BodySocket[] prefs)
        {
            ArgumentNullException.ThrowIfNull(prefs);
            if (_socketPrefs is not null)
                throw new InvalidOperationException(
                    $"gesture '{_id.Key}' declares its socket list twice; each row declares exactly one");
            _socketPrefs = prefs;
            _style = style;
        }

        internal void MarkMiss(string reason)
        {
            _miss = true;
            _missReason = reason;
        }

        /// <summary>
        /// Commit one structural GROUP to the distinctness key.
        ///
        /// Called once per group - never once per stroke - and with the AUTHORED copy range rather
        /// than the realised count, so the seed picking four rakes instead of three cannot report two
        /// wolves as structurally different creatures. A row that adds strokes and declares nothing
        /// produces the literal token UNDECLARED, which a test can fail on: a silently empty
        /// structure key would make every undeclared row collide and the metric would report a
        /// distinctness collapse that was really a missing call.
        /// </summary>
        internal void Declare(RigGen gen, RigMount mount, int copiesLo, int copiesHi,
                              RigEcho echo = RigEcho.None)
        {
            var count = copiesLo == copiesHi ? $"{copiesLo}" : $"{copiesLo}-{copiesHi}";
            // A flags enum stringifies a combination as "Phase, Scale"; the comma is the separator
            // the finished key already uses between drives, so it is folded to a pipe here rather
            // than left to make one field look like two.
            var tail = echo == RigEcho.None ? "" : "/" + echo.ToString().Replace(", ", "|");
            _declared.Add($"{gen}@{mount}x{count}{tail}");
        }

        /// <summary>A group whose copy count the seed does not touch.</summary>
        internal void Declare(RigGen gen, RigMount mount, int copies, RigEcho echo = RigEcho.None)
            => Declare(gen, mount, copies, copies, echo);

        // ---- adding geometry ----------------------------------------------------------------------

        /// <summary>Add every curve of a scaffold as one stroke each. For a single-curve scaffold,
        /// which is what a Gen call produces before an Echo, this is just "add it".</summary>
        internal void Curve(Scaffold s, RigMount mount, bool primary = false, int budget = 0,
                            float width = 1f, float taper = float.NaN,
                            float offX = 0f, float offY = 0f, float offZ = 0f,
                            float lagBase = 0f, float lagSpan = 0f, LagShape lag = LagShape.None,
                            float bearingDeg = 0f, float appear = 0f,
                            RigUFunc func = RigUFunc.None, RigChannel channel = RigChannel.None,
                            float p0 = 0f, float p1 = 0f, float p2 = 0f, float heat = 0f)
        {
            foreach (var c in s.Curves)
                Curve(c, mount, primary, budget, width, taper, offX, offY, offZ, lagBase, lagSpan,
                      lag, bearingDeg, appear, func, channel, p0, p1, p2, heat);
            foreach (var p in s.Points)
                Dot(p, mount, primary, width, offX, offY, offZ, lagBase, appear,
                    func, channel, p0, p1, p2, heat);
        }

        /// <summary>Add one curve as one stroke.</summary>
        internal void Curve(PolyCurve c, RigMount mount, bool primary = false, int budget = 0,
                            float width = 1f, float taper = float.NaN,
                            float offX = 0f, float offY = 0f, float offZ = 0f,
                            float lagBase = 0f, float lagSpan = 0f, LagShape lag = LagShape.None,
                            float bearingDeg = 0f, float appear = 0f,
                            RigUFunc func = RigUFunc.None, RigChannel channel = RigChannel.None,
                            float p0 = 0f, float p1 = 0f, float p2 = 0f, float heat = 0f)
        {
            if (c.Count < 2) return;

            // THE FAMILY TWIST, applied to every stroke of every verb. Non-zero for exactly one
            // family; Deform.Twist leaves a straight open curve alone by construction (its samples
            // lie on its own axis), so a beam is unaffected and a ring gets the in-plane saddle,
            // which is the aberration read and not a spin.
            //
            // It twists a CLONE. Deform mutates samples in place, and several rows legitimately hand
            // the same PolyCurve in more than once - five rays of a blast, two fingers of a grab -
            // so twisting the argument would apply the family twist two, five, six times over on
            // exactly the family whose whole read is the twist. A bug that only bites one family and
            // only in proportion to how often a row reuses a curve is the kind that ships.
            if (!Mathf.IsZeroApprox((float)_mat.Twist))
            {
                c = c.Clone();
                var wrap = new Scaffold();
                wrap.Curves.Add(c);
                Deform.Twist(wrap, (float)_mat.Twist);
            }

            // A ring is sampled at its OWN resolution rather than resampled to the ring budget:
            // resampling a 12-gon to 16 points produces a 16-gon, which destroys the facet channel
            // silently - the same class of loss as the rim-ripple resonance this codebase has already
            // paid for once. RingN has already held the generated count under the budget.
            var n = budget > 0 ? budget
                  : c.Closed ? Math.Clamp(c.Count, 3, _cfg.RingSamples)
                  : primary ? _cfg.PrimarySamples
                  : _cfg.SecondarySamples;
            n = Math.Max(2, n);

            _lagKinds.Add(lag);
            var first = _samples.Count / 4;
            for (var i = 0; i < n; i++)
            {
                var t = c.Closed ? (float)i / n : (float)i / (n - 1);
                var v = c.Sample(t);
                _samples.Add(v.X);
                _samples.Add(v.Z);
                _samples.Add(v.Y);
                _samples.Add(LagWeight(lag, v.X));
            }

            AddStroke(new RigStroke(first, n, mount, c.Closed ? RigStrokeKind.Ring : RigStrokeKind.Curve,
                                    width, float.IsNaN(taper) ? (float)_mat.Taper : taper,
                                    primary, offX, offY, offZ, lagBase, lagSpan, bearingDeg, appear,
                                    new RigDrive(func, channel, p0, p1, p2), 0f, heat));
        }

        /// <summary>Add a scaffold point as a single-sample Point stroke. The rig stays inside the
        /// Scaffold vocabulary - PolyCurve and ScaffoldPoint - rather than inventing a private curve
        /// type, so a spline-skeleton body can compose with it on the day it arrives.</summary>
        internal void Dot(ScaffoldPoint p, RigMount mount, bool primary = false, float width = 1f,
                          float offX = 0f, float offY = 0f, float offZ = 0f,
                          float lagBase = 0f, float appear = 0f,
                          RigUFunc func = RigUFunc.None, RigChannel channel = RigChannel.None,
                          float p0 = 0f, float p1 = 0f, float p2 = 0f, float heat = 0f)
        {
            var first = _samples.Count / 4;
            _samples.Add(p.P.X);
            _samples.Add(p.P.Z);
            _samples.Add(p.P.Y);
            _samples.Add(0f);

            AddStroke(new RigStroke(first, 1, mount, RigStrokeKind.Point, width, 0f, primary,
                                    offX, offY, offZ, lagBase, 0f, 0f, appear,
                                    new RigDrive(func, channel, p0, p1, p2), p.Radius, heat));
        }

        private void AddStroke(RigStroke s)
        {
            if (s.Mount == RigMount.Field) _bindsField = true;
            if (s.Primary)
            {
                // Exactly one primary, and it is the first row to claim it. Distance LOD emits that
                // stroke alone, so two primaries would mean the LOD silently picked one.
                if (_hasPrimary) s = Demote(s);
                else _hasPrimary = true;
            }
            _strokes.Add(s);
        }

        private static RigStroke Demote(RigStroke s) =>
            new(s.First, s.Count, s.Mount, s.Kind, s.Width, s.Taper, false, s.OffX, s.OffY, s.OffZ,
                s.LagBase, s.LagSpan, s.BearingDeg, s.Appear, s.Drive, s.PointRadius, s.Heat);

        private static float LagWeight(LagShape shape, float x) => shape switch
        {
            LagShape.AlongReach => Mathf.Clamp(x, 0f, 1f),
            LagShape.TipHeavy => Mathf.Pow(Mathf.Clamp(x, 0f, 1f), 1.6f),
            LagShape.OuterHalf => Mathf.Clamp((Mathf.Clamp(x, 0f, 1f) - 0.5f) * 2f, 0f, 1f),
            _ => 0f,
        };

        // ---- the anticipation pose -----------------------------------------------------------------

        /// <summary>
        /// The gather strokes: a literal COUNT of 0 to 3, converging on the limb's anchor as the
        /// windup completes.
        ///
        /// Counting is the most reliable read a player has at gameplay distance. Brightness is the
        /// least: the material is additive with depth writes disabled and there is no alpha ledger, so
        /// six overlapping telegraphs sum to clipped white and the sector boundaries that carry the
        /// information vanish exactly when there are most of them to read. Shape and count survive
        /// that; hue does not - and on a telegraph hue is overridden to salmon anyway.
        ///
        /// Their positions are authored, not seeded, for the same reason the count may never thin:
        /// the player is being taught to count them.
        /// </summary>
        private void BuildBands()
        {
            var count = Math.Clamp(_force.GatherCount, 0, 3);
            if (count <= 0) return;

            for (var i = 0; i < count; i++)
            {
                var bar = Gen.Beam(0.34f, 4);
                Deform.Translate(bar, Reach * 0.34f);
                var z = (i - (count - 1) * 0.5f) * 0.52f;
                var y = 0.26f + (i % 2) * 0.14f;

                var first = _samples.Count / 4;
                var c = bar.Curves[0];
                for (var k = 0; k < 4; k++)
                {
                    var v = c.Sample((float)k / 3);
                    _samples.Add(v.X);
                    _samples.Add(v.Z);
                    _samples.Add(v.Y);
                    _samples.Add(0f);
                }

                // Fixed width, deliberately outside the family's stroke multiplier. A band is an
                // INFORMATION channel, not a limb: three of them must read as three whether the
                // creature is a construct at 1.60 stroke or a bone-thin undead at 0.55, or the player
                // learns to count danger differently per species.
                _bands.Add(new RigStroke(first, 4, RigMount.Pivot, RigStrokeKind.Curve,
                                         1.1f, 0f, false, 0f, y, z, 0f, 0f, 0f, 0f,
                                         new RigDrive(RigUFunc.Gather, RigChannel.Separate, 1.0f),
                                         0f, 0.15f));
            }
        }

        // ---- finishing ------------------------------------------------------------------------------

        internal RigPlan Finish()
        {
            BuildBands();

            var plan = new RigPlan
            {
                Samples = _samples.ToArray(),
                Strokes = _strokes.ToArray(),
                Bands = _bands.ToArray(),
                IsMiss = _miss,
                MissReason = _missReason,
                IgnoreColourOverride = _miss,
                Segments = Math.Max(1, _mat.Segments),
                Gap = (float)Math.Clamp(_mat.Gap, 0.0, 0.9),
                StrokeWidthK = (float)Math.Max(0.05, _mat.Stroke),
                PrimaryOnlyBeyond = _cfg.PrimaryOnlyBeyond,
                NoRigBeyond = _cfg.NoRigBeyond,
                Key = _id.Key,
                Family = _id.Family,
                // Empty when a row declared nothing, never a default list: a plausible [CORE] here
                // would root an undeclared row somewhere and hide the omission the rig tests look for.
                SocketPrefs = _socketPrefs ?? Array.Empty<BodySocket>(),
                Style = _style,
                Constructions = _constructions.ToArray(),
                CutStroke = _cutStroke,
                CutPart = _cutPart,
            };

            // AMPLITUDE IS APPLIED ONCE, HERE. ForceProfile already decided and clamped the heft; a
            // Heft of exactly 0 - which is what an ordinary primary attack has - must leave the rig at
            // the size the row authored, so these are 1 + K rather than K. A bare K would collapse
            // every bread-and-butter attack in the game laterally to nothing, which is the kind of
            // "reasonable-looking" arithmetic the audit kept finding.
            plan.LateralK = (float)(1.0 + _force.SplayK) * _lateralScale;
            plan.VerticalK = (float)(1.0 + _force.RiseK);

            // THE SINGLE LAG CLAMP. The material contributes the creature's own baseline (a construct
            // drags, an insect does not) and the force profile contributes the attack's heft; the sum
            // is held under the tuning ceiling here and nowhere else, because a lag past it puts a
            // trail behind a front that has already stopped.
            var lagCeiling = (float)_cfg.Tuning.MaxLag;
            for (var i = 0; i < plan.Strokes.Length; i++)
            {
                var s = plan.Strokes[i];

                // The family's baseline lag is added to WAKE strokes only. A FIELD stroke's LagBase
                // is an echo PHASE - the 0.18 of u that puts an ooze's inner rim behind its outer one
                // - and adding a creature's drag to a phase would quietly retune a figure whose whole
                // point is the interval between two copies of itself.
                var baseLag = s.Mount == RigMount.Wake
                    ? Mathf.Clamp(s.LagBase + (float)_mat.Lag, 0f, lagCeiling)
                    : s.LagBase;

                // Heft amplifies a lag GRADIENT but never creates one: a stroke that authored no
                // span is a rigid limb, and a heavy attack does not make a rigid limb bend.
                var span = Mathf.Clamp(s.LagSpan + (float)_force.LagK, 0f, lagCeiling);
                plan.Strokes[i] = new RigStroke(s.First, s.Count, s.Mount, s.Kind,
                                                s.Width * plan.StrokeWidthK, s.Taper, s.Primary,
                                                s.OffX, s.OffY, s.OffZ, baseLag,
                                                s.LagSpan <= 0f ? 0f : span,
                                                s.BearingDeg, s.Appear, s.Drive, s.PointRadius, s.Heat);
            }

            plan.Ornament = BuildOrnament();
            // The held edge moves the ornament's places and size and nothing else, so it runs on the finished
            // ornament, after every stroke is final (lag, width), and before the key and the sentence, which read the
            // ornament's word and count - never its places - so the structure key is the edge-less plan's by
            // construction. Its notice is held until the stroke budget below has had its say, then appended.
            var edgeNotice = _edge is null ? null : PlaceOnEdge(plan, _edge);
            plan.StructureKey = BuildStructureKey(plan);
            plan.Sentence = BuildSentence(plan);

            // The stroke budget is a COST ceiling, and cost does not get to edit a creature. A row
            // that needs more strokes than the file allows keeps every one of them and says so; the
            // alternative - trimming a rim plus six columns down to six - would silently turn an
            // eruption into a smaller eruption, which is the exact "reasonable-looking" degrade this
            // design exists to refuse. The seed's own ranges are the part that may be trimmed, and
            // they are trimmed where they are drawn.
            if (plan.Strokes.Length > _cfg.MaxStrokes)
                plan.Notice = $"[rig] '{_id.Key}' builds {plan.Strokes.Length} strokes against a " +
                              $"maxStrokes of {_cfg.MaxStrokes} in attack-rigs.json. The row is drawn " +
                              "whole rather than trimmed - raise maxStrokes or re-author the row.";
            else if (ConfigWarning is not null)
                plan.Notice = ConfigWarning;
            if (edgeNotice is not null)
                plan.Notice = plan.Notice is null ? edgeNotice : plan.Notice + " " + edgeNotice;

            return plan;
        }

        /// <summary>
        /// THE ORNAMENT ON THE HELD ITEM'S EDGE (people spec 5.14.3; D62 as amended by D146; WE4). Returns a notice when
        /// the edge cannot be honoured, else null; with no ornament to place (a NoOrnament row, a miss, a word with no
        /// glyph) it does nothing at all, because grade cannot invent a family (D18) and neither can a held item.
        ///
        /// THE MAPPING, said once. The limb frame is the held item's frame: the grip is its origin (every weapon row
        /// roots its strokes at x = 0, the socket the hand holds), and the item's TIP is the farthest the solid item
        /// reaches from it - the outermost radial distance of the part that cuts and of the primary stroke, measured
        /// at u = 1 (every drive at its terminal value: a spear's shaft fully extended), in the limb's own units,
        /// before the renderer's single amplitude application (LateralK / VerticalK, which scale every ornament's
        /// offset alike and so cannot reorder them). The model's fraction f of grip-to-tip is the radial distance
        /// f * tip. The ground ring, the guard and every other stroke are not the item's reach, so they never stretch
        /// the mapping.
        ///
        /// THE PLACES. The mapped span [EdgeFrom * tip, EdgeTo * tip] is clipped to the radial range the cutting
        /// part actually covers, and the ornaments are spread EVENLY BY RADIAL DISTANCE over what is left: ornament i
        /// at lo + (hi - lo) * (i + 0.5) / count, each half a step in from the span's ends so none sits on a boundary
        /// it could round across. Each distance is then found on the cutting part where the part CROSSES it, solved
        /// exactly on the segment rather than interpolated, so the point drawn is at that distance and not near it. A
        /// curved part crosses one radius more than once - the bit's two horns, the head's two flanks, both sides of a
        /// focus - and ornament i takes crossing (i mod crossings) in sample order, so the glyphs alternate across the
        /// swing line the way an animator spreads accents over a silhouette that is symmetric about its own axis,
        /// instead of piling every one onto whichever horn the samples reach first (the first picture of this placement
        /// showed exactly that pile, WE4). A straight blade crosses each radius once, so it is a plain run from grip to
        /// tip. Radial distance and not fraction of the stroke, because the two differ wherever
        /// the part is not a straight line out from the hand - the axe's bit, the mace's head, the staff's focus -
        /// which is exactly the case D146 was written for.
        ///
        /// When the edge maps onto less than <see cref="MinEdgeSpan"/> of the cutting part (it misses the part, or the
        /// part sits on one radius from the grip, like a bow's limbs), spreading over nothing would stack every glyph on
        /// one point, so the plan keeps TODAY'S anchor - never a plausible new one - and the notice says why.
        /// </summary>
        private string? PlaceOnEdge(RigPlan plan, HeldEdge edge)
        {
            var orn = plan.Ornament;
            if (!orn.Any) return null;

            // The part that cuts, else the primary stroke (a row with no declared cutting part still has a limb the
            // eye follows), else the carrier's own live edge, which is a straight radial line from the grip to the
            // reach: there radial distance and fraction coincide, so the places are the mapped fractions themselves.
            var anchor = plan.CutStroke;
            if (anchor < 0)
                for (var i = 0; i < plan.Strokes.Length; i++)
                    if (plan.Strokes[i].Primary) { anchor = i; break; }

            var count = orn.Count;
            var places = new float[count];
            var size = edge.Length * EdgeOrnamentHalfPerLength;
            if (anchor < 0)
            {
                var lo0 = Mathf.Clamp(edge.EdgeFrom, 0f, 1f);
                var hi0 = Mathf.Clamp(edge.EdgeTo, 0f, 1f);
                if (hi0 - lo0 < MinEdgeSpan)
                    return $"[rig] '{_id.Key}': the held edge {edge.EdgeFrom:0.###}-{edge.EdgeTo:0.###} spans " +
                           "nothing of the carrier's live edge; the ornament keeps its single anchor.";
                for (var i = 0; i < count; i++) places[i] = lo0 + (hi0 - lo0) * (i + 0.5f) / count;
                Commit(orn, -1, places, edge, size);
                return null;
            }

            var stroke = plan.Strokes[anchor];
            if (stroke.Count < 2)
                return $"[rig] '{_id.Key}': the cutting part '{PartName(plan, anchor)}' is a single point, so the held " +
                       "edge has no span to spread over; the ornament keeps its single anchor.";

            var pts = new Vector3[stroke.Count];
            var rhoMin = float.MaxValue;
            var rhoMax = 0f;
            for (var k = 0; k < stroke.Count; k++)
            {
                pts[k] = AtRest(plan, stroke, k);
                var r = pts[k].Length();
                rhoMin = Math.Min(rhoMin, r);
                rhoMax = Math.Max(rhoMax, r);
            }

            // The item's tip: the farthest reach of the cutting part and of the primary stroke.
            var tip = rhoMax;
            foreach (var s in plan.Strokes)
                if (s.Primary)
                    for (var k = 0; k < s.Count; k++) tip = Math.Max(tip, AtRest(plan, s, k).Length());

            var lo = Math.Max(edge.EdgeFrom * tip, rhoMin);
            var hi = Math.Min(edge.EdgeTo * tip, rhoMax);
            if (!(tip > 0f) || hi - lo < MinEdgeSpan)
                return $"[rig] '{_id.Key}': the held edge {edge.EdgeFrom:0.###}-{edge.EdgeTo:0.###} of a " +
                       $"{edge.Length:0.###}-tile item maps onto radial {edge.EdgeFrom * tip:0.###}-" +
                       $"{edge.EdgeTo * tip:0.###}, and the cutting part '{PartName(plan, anchor)}' covers " +
                       $"{rhoMin:0.###}-{rhoMax:0.###}: no span to spread over, so the ornament keeps its single anchor.";

            for (var i = 0; i < count; i++)
                places[i] = Crossing(pts, lo + (hi - lo) * (i + 0.5f) / count, i);
            Commit(orn, anchor, places, edge, size);
            return null;
        }

        private static void Commit(RigOrnament orn, int anchor, float[] places, HeldEdge edge, float size)
        {
            orn.AnchorStroke = anchor;
            orn.EdgeT = places;
            // AnchorT names the OUTERMOST place, so a consumer that reads the single anchor alone (today's renderer,
            // until WE6 reads EdgeT) still sheds from the cutting part, inside the edge, rather than from a tip the
            // edge has just said is not where the item cuts.
            orn.AnchorT = places[^1];
            orn.EdgeFrom = edge.EdgeFrom;
            orn.EdgeTo = edge.EdgeTo;
            orn.Size = size;
        }

        private static string PartName(RigPlan plan, int stroke)
            => stroke == plan.CutStroke && plan.CutPart.Length > 0 ? plan.CutPart : "primary stroke";

        /// <summary>A stroke's sample k in the limb frame at u = 1, through <see cref="RigPlan.TryLocal"/> - the
        /// renderer's own channel arithmetic, not a second copy of it. A stroke gated off at u = 1 cannot be (appear
        /// is below 1 by construction); if one ever were, its sample is the authored one plus its offsets.</summary>
        private static Vector3 AtRest(RigPlan plan, in RigStroke s, int k)
        {
            if (plan.TryLocal(s, k, 1.0, out var x, out var y, out var z, out _)) return new Vector3(x, y, z);
            var o = (s.First + k) * 4;
            return new Vector3(plan.Samples[o] + s.OffX, plan.Samples[o + 2] + s.OffY, plan.Samples[o + 1] + s.OffZ);
        }

        /// <summary>
        /// The place along the polyline (fractional sample index over Count - 1) of the polyline's crossing number
        /// (<paramref name="pick"/> mod the crossing count) of the radius <paramref name="rho"/> from the grip, crossings
        /// counted in sample order. A segment crosses when its ends straddle rho, or when its END sits on rho exactly
        /// (and the first segment's start too), so a crossing on a shared sample is counted once, never twice. The
        /// caller has clipped rho into the samples' own radial range, so at least one segment crosses and the distance
        /// is continuous along it: the root exists. It is solved exactly, |A + a(B - A)| = rho, a quadratic in a,
        /// taking the root nearest A, because the distance of an interpolated point is not the interpolated distance,
        /// and "inside the span" is a claim about the point that is drawn.
        /// </summary>
        private static float Crossing(Vector3[] pts, float rho, int pick)
        {
            var last = pts.Length - 1;
            var crossings = 0;
            for (var k = 0; k < last; k++)
                if (Crosses(pts, k, rho)) crossings++;
            if (crossings == 0) return 1f;   // unreachable by the clip; the outermost sample is the honest end
            var want = pick % crossings;
            for (var k = 0; k < last; k++)
            {
                if (!Crosses(pts, k, rho)) continue;
                if (want-- > 0) continue;
                var a = pts[k];
                var d = pts[k + 1] - a;
                var qa = d.Dot(d);
                float alpha;
                if (qa < 1e-12f) alpha = 0f;
                else
                {
                    var qb = 2f * a.Dot(d);
                    var qc = a.Dot(a) - rho * rho;
                    var disc = Math.Max(0f, qb * qb - 4f * qa * qc);
                    var sq = Mathf.Sqrt(disc);
                    var r1 = (-qb - sq) / (2f * qa);
                    var r2 = (-qb + sq) / (2f * qa);
                    alpha = r1 >= -1e-5f && r1 <= 1f + 1e-5f ? r1 : r2;
                    alpha = Mathf.Clamp(alpha, 0f, 1f);
                }
                return (k + alpha) / last;
            }
            return 1f;
        }

        private static bool Crosses(Vector3[] pts, int k, float rho)
        {
            var ra = pts[k].Length() - rho;
            var rb = pts[k + 1].Length() - rho;
            return ra * rb < 0f || rb == 0f || (k == 0 && ra == 0f);
        }

        private RigOrnament BuildOrnament()
        {
            if (_noOrnament || _miss || _cfg.OrnamentMax <= 0) return RigOrnament.None;

            // The word comes from the element row and nowhere else. An unknown word draws nothing,
            // which is StatusDecor's published rule for the same field: a plausible generic dot for
            // anything unrecognised is precisely what lets the next dead channel stay dead.
            var word = _row is null || _row.IsMiss ? "" : _row.Sibling;
            if (string.IsNullOrWhiteSpace(word) || word.Equals("none", StringComparison.OrdinalIgnoreCase))
                return RigOrnament.None;

            var rate = (float)Math.Clamp(_mat.OrnamentRate, 0.0, 1.0);
            var count = (int)Math.Round(rate * _cfg.OrnamentMax, MidpointRounding.AwayFromZero);
            if (rate > 0f) count = Math.Max(1, count);
            if (count <= 0) return RigOrnament.None;

            // Grade as amplitude (WEAPON_INTEGRATION_SPEC D18): a better weapon sheds MORE of the
            // ornament its material already sheds, never a new one. That is why the bonus lands after
            // the early return above and not before it: a material with no ornament (or a NoOrnament()
            // row - dagger, bare hands) stays bare at any grade, so grade cannot invent a family. The
            // StructureKey carries the ornament family and not its count, so the "ten classes look
            // distinct" gate still measures classes, not grades. A negative bonus is clamped to zero
            // rather than trusted, so a bad grade can never quietly thin a shipped rig; the cap below
            // (OrnamentMax) is unchanged and bounds the sum.
            count += Math.Max(0, _id.OrnamentBonus);

            // The ornament rides the primary stroke's free end - the point the eye is already
            // tracking - falling back to the carrier's own live edge when a row declared no primary.
            var anchor = -1;
            for (var i = 0; i < _strokes.Count; i++)
                if (_strokes[i].Primary) { anchor = i; break; }

            return new RigOrnament
            {
                Word = word,
                Count = Math.Min(count, _cfg.OrnamentMax),
                Rate = rate,
                AnchorStroke = anchor,
                AnchorT = 1f,
            };
        }

        /// <summary>
        /// The distinctness key, built ONLY out of quantities the seed cannot reach.
        ///
        /// Every field here is a SET or a bitmask, never a realised count, and that is the whole
        /// discipline: beast_claw draws three or four rakes depending on the identity seed, so a key
        /// that recorded "four Curve strokes" would report two wolves of different breeds as
        /// structurally different creatures and the metric would pass by inflating itself. What
        /// separates a claw from a bite is which mounts they ride, which generators they are made of,
        /// which u-function drives which channel, and what the row itself declared - not how many
        /// copies this particular wolf got.
        /// </summary>
        private string BuildStructureKey(RigPlan plan)
        {
            var mounts = 0;
            var kinds = 0;
            var drives = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var s in plan.Strokes)
            {
                mounts |= 1 << (int)s.Mount;
                kinds |= 1 << (int)s.Kind;
                if (s.Drive.Active) drives.Add($"{s.Drive.Func}>{s.Drive.Channel}");
            }

            // Does this limb reach BEHIND the pivot? Read out of the flattened samples rather than
            // declared, because it is the one claim dragon_tail_sweep makes that nothing else in the
            // table makes, and a claim worth measuring is worth measuring from what was built.
            var behind = false;
            for (var i = 0; i < _samples.Count; i += 4)
                if (_samples[i] < -0.02f) { behind = true; break; }

            // The groups are a MULTISET, sorted: two rows that built the same things in a different
            // order are the same structure, and saying so is the point.
            var groups = new List<string>(_declared);
            groups.Sort(StringComparer.Ordinal);
            var declared = groups.Count == 0 ? "UNDECLARED" : string.Join('+', groups);

            var lags = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var l in _lagKinds) lags.Add(l.ToString());

            var orn = plan.Ornament.Any ? plan.Ornament.Word : "none";
            return $"m{mounts}|k{kinds}|{declared}|{string.Join(',', drives)}|" +
                   $"{string.Join(',', lags)}|x{(behind ? 1 : 0)}|{orn}|b{plan.Bands.Length}";
        }

        private string BuildSentence(RigPlan plan)
        {
            if (_miss) return $"{_id.Key}/{_id.Family}: MISS - {_missReason}";

            var declared = _declared.Count == 0 ? "UNDECLARED" : string.Join(" + ", _declared);
            var orn = plan.Ornament.Any ? $"{plan.Ornament.Word} x{plan.Ornament.Count}" : "none";
            // Only a held edge adds to the sentence, and only an edge the plan honoured: the dump passes none, so its
            // lines are byte-identical (ATTACKFX_DUMP), and a sentence that named an edge the plan dropped would lie.
            if (plan.Ornament.OnEdge)
                orn += string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $" on {(plan.Ornament.AnchorStroke >= 0 ? PartName(plan, plan.Ornament.AnchorStroke) : "live edge")} " +
                    $"{plan.Ornament.EdgeFrom:0.00}-{plan.Ornament.EdgeTo:0.00} half {plan.Ornament.Size:0.000}");
            return $"{_id.Key}/{_id.Family}: {declared} | {plan.Strokes.Length} strokes, " +
                   $"{plan.SampleCount} samples | mat stroke {_mat.Stroke:0.00} taper {_mat.Taper:0.00} " +
                   $"seg {_mat.Segments} fray {FrayAmp:0.000}@{FrayFreq:0} | " +
                   $"band {plan.Bands.Length} ({_force.Band}) heft {_force.Heft:0.00} | orn {orn}";
        }
    }

    // ---- THE VERB TABLE ---------------------------------------------------------------------------
    //
    // 27 enemy keys (9 archetypes x 3 slots, read out of AttackProfileGenerator's own table) and 10
    // weapon classes (CombatGen.WeaponProfiles' own key set). Keyed on the EXACT shipped string.
    //
    // The rows are the authenticity. A bite is two jaws that actually converge as the sweep advances;
    // a claw is rakes that spread; a sting arrives fast and withdraws; a tail sweep originates behind
    // the body; a construct's slam descends and the ground answers. None of that is a parameter on a
    // shared ribbon - it is different geometry, which is why a rig channel made of silhouette
    // survives a telegraph that forces every colour to salmon.
    //
    // Two build rules that are easy to get wrong and expensive to debug:
    //   * Gen.Beam is CENTRED on the origin. A limb stroke running 0 -> 1 along reach must be
    //     translated by +len/2 on +X. Get it wrong and the rig pokes backwards out of the creature.
    //   * Gen.Arc publishes ARC-EDGE and an APEX point at the ORIGIN. The apex is a jaw's hinge, not
    //     the arc's midpoint, so rows that want only the edge take Curves[0] rather than the scaffold.
    //
    // Every row's FIRST line is its b.Socket(style, prefs...) declaration (spec 6.3): which body
    // socket the limb roots at, first published wins, and which body degree of freedom acts the verb
    // out. It sits in the row itself, never in a shared helper, so reading one row answers "where
    // does this attack come from" without chasing Blade or Lance. Enemy lists end in MAW, CORE or
    // BASE, which every body publishes; weapon lists end in CORE, and the player has no body, so for
    // weapons the list is inert until one exists.

    private static readonly Dictionary<string, Action<RigBuild>> Gestures = new(StringComparer.Ordinal)
    {
        // ---- beast ---------------------------------------------------------------------------------

        // Two jaws open at the windup and close on the point the blade is arriving at. The teeth are
        // a wave along the closing edge, at the family's own tooth frequency.
        ["beast_bite"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.Maw);
            b.Declare(RigGen.Arc, RigMount.Front, 2, RigEcho.Reach);
            var jaw = Gen.Arc(1.0f, 0.55f, 14);
            if (b.Mat.Teeth > 0) Deform.Wave(jaw, b.FrayAmp * 0.6f, b.Mat.Teeth, Up);
            var jaws = EchoOp.Echo(jaw, 2, Reach, 180f, Vector3.Zero, Vector3.Zero, 1f, 0f);
            var edges = CurvesOf(jaws);
            for (var i = 0; i < edges.Count; i++)
                b.Curve(edges[i], RigMount.Front, primary: i == 0,
                        offY: i == 0 ? 0.25f : -0.25f,
                        func: RigUFunc.Gather, channel: RigChannel.Separate, p0: 1.4f);
        },

        // Four parallel rakes that spread apart as they travel. The lag runs ACROSS the set rather
        // than along any one rake, so the outermost claw is furthest behind the front.
        ["beast_claw"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.LimbF, BodySocket.HandR, BodySocket.Maw);
            var n = b.NextInt(3, 4);
            b.Declare(RigGen.Beam, RigMount.Wake, 3, 4, RigEcho.Lateral);
            var rake = Gen.Beam(0.85f, 10);
            Deform.Translate(rake, Reach * (0.85f * 0.5f + 0.12f));
            Deform.Bow(rake, -b.Bow * 1.4f, Lateral);
            var stride = 0.30f;
            var set = EchoOp.Echo(rake, n, Up, 0f, Vector3.Zero, Lateral * stride, 1f, 0f);
            Deform.Translate(set, -Lateral * (stride * (n - 1) * 0.5f));
            var edges = CurvesOf(set);
            for (var i = 0; i < edges.Count; i++)
                b.Curve(edges[i], RigMount.Wake, primary: i == 0,
                        lagBase: edges.Count > 1 ? 0.12f * i / (edges.Count - 1) : 0f,
                        func: RigUFunc.Splay, channel: RigChannel.Spread, p0: 0.35f, p1: 0.65f);
        },

        // The body commits forward behind one leading edge; the collar at the shoulder collapses as
        // the limb leaves it.
        ["beast_lunge"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.Maw);
            b.Declare(RigGen.Beam, RigMount.Front, 1);
            b.Declare(RigGen.Arc, RigMount.Pivot, 1);
            var lead = Gen.Beam(1.0f, 12);
            Deform.Translate(lead, Reach * 0.5f);
            Deform.Bow(lead, -b.Bow, Lateral);
            b.Curve(lead, RigMount.Front, primary: true,
                    func: RigUFunc.Extend, channel: RigChannel.Extent, p0: 0.15f, p1: 1.0f);

            var collar = Gen.Arc(0.30f, 1.1f, 10);
            b.Curve(collar.Curves[0], RigMount.Pivot,
                    func: RigUFunc.Empty, channel: RigChannel.Scale);
        },

        // ---- ooze ------------------------------------------------------------------------------------

        // No limb at all: the body bulges outward in slow lobes. One rim, no echo - one body.
        ["ooze_engulf"] = b =>
        {
            b.Socket(StrikeStyle.Bulge, BodySocket.Base);
            b.Declare(RigGen.Ring, RigMount.Field, 1);
            var rim = Gen.Circle(1.0f, b.RingN);
            Deform.Wave(rim, 0.30f, 3, Up);
            b.Curve(rim.Curves[0], RigMount.Field, primary: true,
                    func: RigUFunc.Splay, channel: RigChannel.Height, p0: 0.60f, p1: 0.40f);
        },

        // The body throws arms of itself outward, LATE. The lateness is the gate rather than a curve
        // of its own: an appear threshold re-bases the drive, so `extend` covers it without an eighth
        // function shaped like u-squared.
        ["ooze_splash"] = b =>
        {
            b.Socket(StrikeStyle.Bulge, BodySocket.Core);
            var n = b.NextInt(5, 7);
            b.Declare(RigGen.Ring, RigMount.Field, 1);
            b.Declare(RigGen.Beam, RigMount.Field, 5, 7, RigEcho.Bearing);
            var rim = Gen.Circle(1.0f, b.RingN);
            Deform.Wave(rim, 0.26f, 3, Up);
            b.Curve(rim.Curves[0], RigMount.Field, primary: true);

            var arm = Gen.Beam(0.5f, 6);
            Deform.Translate(arm, Reach * 0.25f);
            for (var i = 0; i < n; i++)
                // The ooze material's negative taper bulges each free end instead of pointing it -
                // an arm of body, not a blade.
                b.Curve(arm.Curves[0], RigMount.Field, offX: 0.55f,
                        bearingDeg: 360f * i / n, appear: 0.35f,
                        func: RigUFunc.Extend, channel: RigChannel.Extent, p0: 0f, p1: 1f);
        },

        // A seething pool spreading, two rims out of step. The inner copy evaluates 0.18 of u behind
        // the outer one through the shared lag field, so the pair reads as spreading rather than as a
        // shockwave - which is what a second, in-phase ring would have looked like.
        ["ooze_dissolve"] = b =>
        {
            b.Socket(StrikeStyle.Bulge, BodySocket.Base);
            b.Declare(RigGen.Ring, RigMount.Field, 2, RigEcho.Phase | RigEcho.Scale);
            var rim = Gen.Circle(1.0f, b.RingN);
            Deform.Wave(rim, 0.20f, Math.Max(4f, b.FrayFreq), Up);
            var rims = EchoOp.Echo(rim, 2, Up, 0f, Vector3.Zero, Vector3.Zero, 0.72f, 0.18f);
            var edges = CurvesOf(rims);
            for (var i = 0; i < edges.Count; i++)
                b.Curve(edges[i], RigMount.Field, primary: i == 0, lagBase: edges[i].Phase);
        },

        // ---- insect ------------------------------------------------------------------------------------

        // The bite skeleton in chitin: two straight jaws that hold open for most of the swing and snap
        // shut at the last moment. The segmentation is the MATERIAL's dash pattern rather than a
        // stroke per segment - eight strokes for two mandibles would have cost the row its budget and
        // bought nothing the renderer cannot do with a gap.
        ["insect_mandible"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.Maw);
            b.Declare(RigGen.Arc, RigMount.Front, 2, RigEcho.Reach);
            var jaw = Gen.Arc(1.0f, 0.45f, 12);
            var jaws = EchoOp.Echo(jaw, 2, Reach, 180f, Vector3.Zero, Vector3.Zero, 1f, 0f);
            var edges = CurvesOf(jaws);
            for (var i = 0; i < edges.Count; i++)
                b.Curve(edges[i], RigMount.Front, primary: i == 0, taper: 0f,
                        offY: i == 0 ? 0.22f : -0.22f,
                        func: RigUFunc.Gather, channel: RigChannel.Separate, p0: 3.2f);
        },

        // A single point arrives fast and withdraws. THE RETRACTION IS THE IDENTITY, and it is
        // expressible only because length is a function of u rather than a baked shape.
        ["insect_sting"] = b =>
        {
            b.Socket(StrikeStyle.WhipOver, BodySocket.Tail, BodySocket.Maw);
            b.Declare(RigGen.Beam, RigMount.Front, 1);
            b.Declare(RigGen.Point, RigMount.Front, 1);
            var shaft = Gen.Beam(1.0f, 10);
            Deform.Translate(shaft, Reach * 0.5f);
            b.Curve(shaft, RigMount.Front, primary: true, taper: 0.7f,
                    func: RigUFunc.Spike, channel: RigChannel.Extent, p0: 0.30f, p1: 1.0f, p2: 0.45f);

            var tip = Gen.Point(0.09f);
            Deform.Translate(tip, Reach);
            b.Curve(tip, RigMount.Front, heat: 0.55f,
                    func: RigUFunc.Spike, channel: RigChannel.Extent, p0: 0.30f, p1: 1.0f, p2: 0.45f);
        },

        // A segmented body driving forward with two feelers held ahead of it.
        ["insect_charge"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.Maw);
            b.Declare(RigGen.Arc, RigMount.Pivot, 1);
            b.Declare(RigGen.Beam, RigMount.Front, 2, RigEcho.Lateral);
            var collar = Gen.Arc(0.35f, 1.2f, 10);
            b.Curve(collar.Curves[0], RigMount.Pivot, primary: true, taper: 0f,
                    func: RigUFunc.Splay, channel: RigChannel.Advance, p0: 0f, p1: 0.55f);

            var feeler = Gen.Beam(0.35f, 6);
            Deform.Translate(feeler, Reach * 0.88f);
            b.Curve(feeler.Curves[0], RigMount.Front, taper: 0f, offZ: 0.18f);
            b.Curve(feeler.Curves[0], RigMount.Front, taper: 0f, offZ: -0.18f);
        },

        // ---- construct ------------------------------------------------------------------------------------

        // A mass descends and stops dead on the ground; at contact the ground answers with a ring.
        ["construct_slam"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.LimbF, BodySocket.Core);
            b.Declare(RigGen.Arc, RigMount.Front, 1);
            var head = Gen.Arc(1.0f, 0.90f, 14);
            b.Curve(head.Curves[0], RigMount.Front, primary: true, width: 1.2f, taper: 0f,
                    func: RigUFunc.Descend, channel: RigChannel.Lift, p0: 0.60f);
            GroundRing(b, 0.85f);
        },

        // One long heavy bar dragged round, its far end bending back because it is heavy. The lag runs
        // along its OWN LENGTH, so the outer end evaluates at an earlier p than the grip. No echo: a
        // construct sweeps one thing.
        ["construct_sweep"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.LimbF, BodySocket.Core);
            b.Declare(RigGen.Beam, RigMount.Wake, 1);
            var bar = Gen.Beam(1.0f, 12);
            Deform.Translate(bar, Reach * 0.5f);
            b.Curve(bar, RigMount.Wake, primary: true, width: 1.3f, taper: 0f,
                    lagSpan: 0.22f, lag: LagShape.AlongReach);
        },

        // The slam landed harder, throwing cracks outward from the contact point. Highest ornament
        // rate in the table, by the construct material.
        ["construct_smash"] = b =>
        {
            b.Socket(StrikeStyle.AimBoth, BodySocket.HandR, BodySocket.LimbF, BodySocket.Core);
            var n = b.NextInt(4, 6);
            b.Declare(RigGen.Arc, RigMount.Front, 1);
            b.Declare(RigGen.Beam, RigMount.Front, 4, 6, RigEcho.Up);
            var head = Gen.Arc(1.0f, 0.95f, 14);
            b.Curve(head.Curves[0], RigMount.Front, primary: true, width: 1.35f, taper: 0f,
                    func: RigUFunc.Descend, channel: RigChannel.Lift, p0: 0.75f);
            GroundRing(b, 0.80f);

            var crack = Gen.Beam(0.34f, 6);
            Deform.Translate(crack, Reach * 0.17f);
            Deform.Wave(crack, 0.05f, 1, Lateral);
            var cracks = EchoOp.Echo(crack, n, Up, 360f / n, Reach * 0.10f, Vector3.Zero, 1f, 0f);
            foreach (var c in CurvesOf(cracks))
                // SCALE, not Extent. The echo has already rotated each crack about the contact point,
                // so a crack pointing sideways has almost no x left to multiply and Extent would have
                // grown two of six cracks and left the rest as stubs - a failure that looks like a
                // deliberately irregular fracture, which is why nobody would ever have filed it.
                b.Curve(c, RigMount.Front, width: 0.7f, taper: 0.5f, offX: 1.0f, appear: 0.80f,
                        func: RigUFunc.Extend, channel: RigChannel.Scale, p0: 0f, p1: 1f);
        },

        // ---- undead ------------------------------------------------------------------------------------

        // Two thin ragged trails, UNEVENLY spaced and of unequal length - the seed's whole remit.
        // The fray tears only the outer end, which is why it goes through the re-based envelope
        // rather than Deform.Wave's centred one.
        ["undead_swipe"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.LimbF, BodySocket.Maw);
            b.Declare(RigGen.Beam, RigMount.Wake, 2, RigEcho.Lateral);
            for (var i = 0; i < 2; i++)
            {
                var len = 0.9f * b.NextRange(0.76f, 1.0f);
                var trail = Gen.Beam(len, 10);
                Deform.Translate(trail, Reach * (len * 0.5f + (1f - len)));
                Fray(trail, b.FrayAmp, b.FrayFreq, Lateral, fromT: 0.66f, towardTip: false);
                b.Curve(trail, RigMount.Wake, primary: i == 0, width: 0.8f,
                        offZ: (i == 0 ? 0.20f : -0.20f) + b.NextRange(-0.10f, 0.10f),
                        lagBase: i == 0 ? 0f : 0.07f);
            }
        },

        // Fingers closing around you from BOTH SIDES, with a grip tightening at the centre. The
        // separation axis is the entire distinction from a bite: a bite converges in y, a grab in z.
        ["undead_grab"] = b =>
        {
            b.Socket(StrikeStyle.AimBoth, BodySocket.HandR, BodySocket.LimbF, BodySocket.Maw);
            b.Declare(RigGen.Arc, RigMount.Front, 2, RigEcho.Up);
            b.Declare(RigGen.Point, RigMount.Front, 1);
            var finger = Gen.Arc(1.0f, 0.50f, 12);
            for (var i = 0; i < 2; i++)
                b.Curve(finger.Curves[0], RigMount.Front, primary: i == 0,
                        offZ: i == 0 ? 0.275f : -0.275f,
                        func: RigUFunc.Gather, channel: RigChannel.Separate, p0: 1.0f);

            var grip = Gen.Point(0.13f);
            Deform.Translate(grip, Reach * 0.94f);
            b.Curve(grip, RigMount.Front, heat: 0.4f,
                    func: RigUFunc.Extend, channel: RigChannel.Scale, p0: 0.25f, p1: 1.0f);
        },

        // Two sets of rakes with OPPOSED lateral travel. They converge, cross at about u = 0.5 and
        // diverge - an X laid into the wake that no other verb in the table produces. The seed picks
        // only which group passes above the other.
        ["undead_rend"] = b =>
        {
            b.Socket(StrikeStyle.AimBoth, BodySocket.HandR, BodySocket.LimbF, BodySocket.Maw);
            var top = b.NextChance(0.5f) ? 0 : 1;
            var rake = Gen.Beam(0.85f, 10);
            Deform.Translate(rake, Reach * (0.85f * 0.5f + 0.12f));
            for (var g = 0; g < 2; g++)
            {
                // Declared per GROUP: two opposed pairs, which is what makes the crossing X a
                // different structure from a single ragged swipe rather than a wider one.
                b.Declare(RigGen.Beam, RigMount.Wake, 2, RigEcho.Lateral);
                var a = g == 0 ? 0.45f : -0.45f;
                for (var i = 0; i < 2; i++)
                    b.Curve(rake.Curves[0], RigMount.Wake, primary: g == 0 && i == 0, width: 0.8f,
                            offY: (g == top ? 0.06f : -0.06f),
                            offZ: i == 0 ? 0.5f : -0.5f,
                            lagBase: g == 0 ? 0f : 0.06f,
                            func: RigUFunc.Splay, channel: RigChannel.Separate, p0: a, p1: -2f * a);
            }
        },

        // ---- elemental ------------------------------------------------------------------------------------

        // A rim with no limbs behind it: the element itself arriving. Deliberately the plainest figure
        // in the catalogue, so eruption reads as its escalation rather than as a different creature.
        ["elemental_pulse"] = b =>
        {
            b.Socket(StrikeStyle.Brace, BodySocket.Core);
            b.Declare(RigGen.Ring, RigMount.Field, 2, RigEcho.Phase);
            var rim = Gen.Circle(1.0f, b.RingN);
            Deform.Wave(rim, b.FrayAmp, b.FrayFreq, Up);
            var rims = EchoOp.Echo(rim, 2, Up, 0f, Vector3.Zero, Vector3.Zero, 1f, 0.12f);
            var edges = CurvesOf(rims);
            for (var i = 0; i < edges.Count; i++)
                b.Curve(edges[i], RigMount.Field, primary: i == 0, taper: 0f, lagBase: edges[i].Phase);
        },

        // A wall of rays pushed ahead of a wide front. The comb's parity comes from the element's own
        // facet count, so a faceted element gives a spikier wall than a smooth one.
        ["elemental_blast"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            b.Declare(RigGen.Beam, RigMount.Front, 5, RigEcho.Lateral);
            var odd = (b.Shape.Facets & 1) == 1;
            var ray = Gen.Beam(1.0f, 8);
            Deform.Translate(ray, Reach * 0.5f);
            for (var i = 0; i < 5; i++)
            {
                var slot = i - 2 + (odd ? 0f : 0.5f);
                b.Curve(ray.Curves[0], RigMount.Front, primary: i == 2, taper: 0f,
                        offZ: slot * 0.24f,
                        func: RigUFunc.Extend, channel: RigChannel.Extent, p0: 0.4f, p1: 1.0f);
            }
        },

        // Columns standing out of the ground around an expanding rim - or descending into it, because
        // the element's MOTION word decides direction here exactly as it already does for the motes.
        ["elemental_eruption"] = b =>
        {
            b.Socket(StrikeStyle.Stomp, BodySocket.Base);
            var n = b.NextInt(6, 8);
            b.Declare(RigGen.Ring, RigMount.Field, 1);
            b.Declare(RigGen.Beam, RigMount.Field, 6, 8, RigEcho.Bearing);
            var rim = Gen.Circle(1.0f, b.RingN);
            Deform.Wave(rim, b.FrayAmp, b.FrayFreq, Up);
            b.Curve(rim.Curves[0], RigMount.Field, primary: true, taper: 0f);

            var column = Gen.Beam(1.0f, 8);
            Deform.Rotate(column, Lateral, 90f);
            Deform.Translate(column, Up * 0.5f);
            var down = b.Motion == "down";
            for (var i = 0; i < n; i++)
                b.Curve(column.Curves[0], RigMount.Field, taper: 0.3f, offX: 1.0f,
                        bearingDeg: 360f * i / n,
                        func: down ? RigUFunc.Descend : RigUFunc.Rise,
                        channel: RigChannel.Height, p0: 0.80f);
        },

        // ---- aberration ------------------------------------------------------------------------------------

        // A whip whose tip arrives last: the lag rises as x^1.6, so the tip is furthest behind the
        // front and the wave amplitude grows toward it. The design asked for the tip to overshoot past
        // u = 1; it deliberately does not, because drawing past the carrier's own extent would promise
        // reach the attack does not have. The overshoot lives in the carrier's Finish() fade instead.
        ["aberration_lash"] = b =>
        {
            b.Socket(StrikeStyle.WhipOver, BodySocket.Tail, BodySocket.HandR, BodySocket.Maw);
            b.Declare(RigGen.Beam, RigMount.Wake, 1);
            var whip = Gen.Beam(1.0f, 14);
            Deform.Translate(whip, Reach * 0.5f);
            Fray(whip, b.FrayAmp * 1.6f, Math.Max(2f, b.FrayFreq), Lateral, fromT: 0f, towardTip: true);
            b.Curve(whip, RigMount.Wake, primary: true, taper: 0.8f,
                    lagSpan: 0.26f, lag: LagShape.TipHeavy);
        },

        // A ring that is visibly NOT FLAT. Deform.Twist on a closed ring is the in-plane saddle - two
        // lobes up, two down, seam continuous - and not a spin, which on a ring would be geometrically
        // meaningless. The aberration material twists every other stroke in the family too.
        ["aberration_warp_strike"] = b =>
        {
            b.Socket(StrikeStyle.Stomp, BodySocket.Base);
            b.Declare(RigGen.Ring, RigMount.Field, 2, RigEcho.Phase | RigEcho.Scale);
            var rim = Gen.Circle(1.0f, b.RingN);
            var rims = EchoOp.Echo(rim, 2, Up, 0f, Vector3.Zero, Vector3.Zero, 0.88f, 0.14f);
            var edges = CurvesOf(rims);
            for (var i = 0; i < edges.Count; i++)
                b.Curve(edges[i], RigMount.Field, primary: i == 0, lagBase: edges[i].Phase);
        },

        // A radial maw: THREE jaws closing inward around a point, not two closing on it. Structurally
        // the bite with a different echo count and a radial gather, and it reads instantly as
        // not-an-animal.
        ["aberration_devour"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.Maw);
            b.Declare(RigGen.Arc, RigMount.Front, 3, RigEcho.Reach);
            var jaw = Gen.Arc(1.0f, 0.60f, 12);
            var jaws = EchoOp.Echo(jaw, 3, Reach, 120f, Vector3.Zero, Vector3.Zero, 1f, 0f);
            var edges = CurvesOf(jaws);
            for (var i = 0; i < edges.Count; i++)
                b.Curve(edges[i], RigMount.Front, primary: i == 0,
                        func: RigUFunc.Gather, channel: RigChannel.Radial, p0: 1.3f);
        },

        // ---- dragon (ships no enemies today - authored anyway, so a content edit cannot add one
        //      silently and have it render as the marked failure) --------------------------------------

        // A far larger mouth that stays open most of the swing, with structure inside it: two jaw
        // PAIRS about the reach axis rather than one, gathering more slowly. The design asked for the
        // mouth to be scaled by VisualSize; a limb frame normalised to reach cannot express absolute
        // size, and it does not need to - the carrier's own Radius already carries it. The larger read
        // is bought with a wider jaw and the dragon material's heavier stroke.
        ["dragon_bite"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.Maw);
            b.Declare(RigGen.Arc, RigMount.Front, 4, RigEcho.Reach);
            b.Declare(RigGen.Arc, RigMount.Front, 1);
            var jaw = Gen.Arc(1.0f, 0.70f, 14);
            if (b.Mat.Teeth > 0) Deform.Wave(jaw, b.FrayAmp * 0.7f, b.Mat.Teeth, Up);
            var jaws = EchoOp.Echo(jaw, 4, Reach, 90f, Vector3.Zero, Vector3.Zero, 1f, 0f);
            var edges = CurvesOf(jaws);
            for (var i = 0; i < edges.Count; i++)
                b.Curve(edges[i], RigMount.Front, primary: i == 0, width: 1.1f,
                        func: RigUFunc.Gather, channel: RigChannel.Radial, p0: 1.6f);

            var inner = Gen.Arc(0.72f, 0.70f, 10);
            b.Curve(inner.Curves[0], RigMount.Front, width: 0.7f, lagBase: 0.10f,
                    func: RigUFunc.Gather, channel: RigChannel.Radial, p0: 1.6f);
        },

        // A mouth held open at the root with a widening spray leaving it. The held arc is the SOURCE
        // and never moves; the spray widens over u. Its fire tag supplies the palette through the
        // unchanged element path, so nothing here names a colour.
        ["dragon_breath"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.Maw);
            b.Declare(RigGen.Arc, RigMount.Pivot, 1);
            b.Declare(RigGen.Beam, RigMount.Front, 6, RigEcho.Lateral);
            var mouth = Gen.Arc(0.35f, 1.0f, 12);
            b.Curve(mouth.Curves[0], RigMount.Pivot, taper: 0f);

            for (var i = 0; i < 6; i++)
            {
                var slot = i - 2.5f;
                // Longest down the middle of the spray, shortest at its edges - a cone of fire, not a
                // comb of equal rays.
                var len = 1.0f - Mathf.Abs(slot) * 0.14f;
                var ray = Gen.Beam(len, 8);
                Deform.Translate(ray, Reach * (len * 0.5f));
                Fray(ray, b.FrayAmp, b.FrayFreq, Up, fromT: 0.3f, towardTip: true);
                // SEPARATE, not Spread. A ray's own samples run down the reach with no lateral
                // extent at all, so Spread would have multiplied a column of zeroes and the spray
                // would have widened by exactly nothing while looking entirely plausible in the
                // source. What widens is the spacing between the rays, and that lives in the offset.
                b.Curve(ray.Curves[0], RigMount.Front, primary: i == 3, taper: -0.2f,
                        offZ: slot * 0.18f,
                        func: RigUFunc.Splay, channel: RigChannel.Separate, p0: 0.30f, p1: 0.70f);
            }
        },

        // One long mass pivoting from far BEHIND the body: the only verb whose limb-space x runs
        // negative, and therefore the only one that visibly originates on the far side of the
        // creature. Needs no echo at all.
        ["dragon_tail_sweep"] = b =>
        {
            b.Socket(StrikeStyle.Spin, BodySocket.Tail, BodySocket.Core);
            b.Declare(RigGen.Beam, RigMount.Wake, 1);
            var tail = Gen.Beam(1.35f, 14);
            Deform.Translate(tail, Reach * 0.325f);
            Deform.Bow(tail, -b.Bow * 2f, Lateral);
            b.Curve(tail, RigMount.Wake, primary: true, width: 1.3f, taper: 0.5f,
                    lagSpan: 0.24f, lag: LagShape.AlongReach);
        },

        // ---- humanoid (ships no enemies today; the player's rigs are built from these) ----------------

        // A held weapon coming through: a rigid line with a hand end. The humanoid material is exact
        // and unfrayed, which is what separates a wielded edge from a grown one.
        ["humanoid_swing"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.LimbF, BodySocket.Maw);
            Blade(b, from: 0.10f, to: 1.0f, lagSpan: 0f, lag: LagShape.None);
            Guard(b, 0.18f, 0.10f);
        },

        // A line that GROWS rather than sweeps. The carrier's 35 degrees of rotation is almost
        // invisible next to the extension, which is exactly the read.
        ["humanoid_thrust"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.LimbF, BodySocket.Maw);
            Lance(b, 0.25f, 1.0f, waveAmp: 0f);
        },

        // The blade comes down rather than across, so the lateral amplitude is suppressed and a short
        // bar is laid flat at the contact radius as it lands.
        ["humanoid_overhead"] = b =>
        {
            b.Socket(StrikeStyle.AimBoth, BodySocket.HandR, BodySocket.LimbF, BodySocket.Maw);
            b.Declare(RigGen.Beam, RigMount.Front, 1);
            b.LateralScale(0.15f);
            var blade = Gen.Beam(0.9f, 12);
            Deform.Translate(blade, Reach * (0.9f * 0.5f + 0.10f));
            b.Curve(blade, RigMount.Front, primary: true, taper: 0.6f,
                    func: RigUFunc.Descend, channel: RigChannel.Lift, p0: 0.70f);
            Guard(b, 0.20f, 0.10f);

            b.Declare(RigGen.Beam, RigMount.Front, 1);
            var bar = Gen.Beam(0.30f, 4);
            Deform.Rotate(bar, Up, 90f);
            b.Curve(bar.Curves[0], RigMount.Front, taper: 0f, offX: 0.98f, appear: 0.90f,
                    func: RigUFunc.Extend, channel: RigChannel.Scale, p0: 0.2f, p1: 1.0f);
        },

        // ---- weapon classes --------------------------------------------------------------------------

        // A clean blade with a guard, mirrored by combo parity. The parity is the carrier's own
        // SweepDir - the same number the kernel swings with - rather than a second copy of it.
        ["weapon:sword_1h"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            Blade(b, 0.10f, 1.0f, 0f, LagShape.None);
            Guard(b, 0.18f * b.SweepDir, 0.10f);
        },

        // A longer blade with real weight behind it: the same stroke reaching further back toward the
        // hands, a wider guard, and lag on the outer half only, so the tip trails the grip.
        ["weapon:sword_2h"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            Blade(b, 0.0f, 1.0f, 0.18f, LagShape.OuterHalf);
            Guard(b, 0.28f * b.SweepDir, 0.02f);
        },

        // A short fast point - the tip is the whole thing. Deliberately the smallest rig in the table,
        // so the difference from a greatsword is silhouette and not merely timing.
        ["weapon:dagger"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            b.Declare(RigGen.Beam, RigMount.Front, 1);
            b.Declare(RigGen.Point, RigMount.Front, 1);
            var blade = Gen.Beam(0.45f, 8);
            Deform.Translate(blade, Reach * (0.45f * 0.5f + 0.55f));
            b.Curve(blade, RigMount.Front, primary: true, width: 0.7f, taper: 0.8f);
            b.Cuts("blank");

            var tip = Gen.Point(0.08f);
            Deform.Translate(tip, Reach);
            b.Curve(tip, RigMount.Front, heat: 1.0f);
            b.NoOrnament();
        },

        // A haft with the mass all at the far end. The lag is on the BIT only, so the head whips round
        // after the haft rather than the whole weapon lagging as one piece.
        ["weapon:axe"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            b.Declare(RigGen.Arc, RigMount.Wake, 1);
            Haft(b, 0.80f);
            var bit = Gen.Arc(0.22f, 1.3f, 10);
            Deform.Translate(bit, Reach * 0.85f);
            b.Curve(bit.Curves[0], RigMount.Wake, width: 1.3f, taper: 0.2f, lagBase: 0.10f);
            b.Cuts("bit");
        },

        // The same skeleton as the axe with a different head generator - and `shape.Facets` is what
        // makes a chunked head read as lumpy and a faceted one as cut.
        ["weapon:mace"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            b.Declare(RigGen.Ring, RigMount.Wake, 1);
            Haft(b, 0.80f);
            var head = Gen.Circle(0.16f, b.RingN);
            b.Curve(head.Curves[0], RigMount.Wake, width: 1.2f, taper: 0f, offX: 0.85f, lagBase: 0.08f);
            b.Cuts("head");
        },

        // The heaviest thing in the game arriving and stopping. A broad face rather than a ball, the
        // largest lag in the table, and construct_slam's ground ring - the only weapon that borrows an
        // enemy verb's terminal, because it is the same physical event.
        ["weapon:hammer_2h"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            b.Declare(RigGen.Ring, RigMount.Wake, 2, RigEcho.Lateral);
            Haft(b, 0.80f);
            var head = Gen.Circle(0.15f, b.RingN);
            for (var i = 0; i < 2; i++)
            {
                b.Curve(head.Curves[0], RigMount.Wake, width: 1.3f, taper: 0f,
                        offX: 0.85f, offZ: i == 0 ? 0.11f : -0.11f, lagBase: 0.20f);
                // The leading face is the head that strikes; the trailing one is its echo.
                if (i == 0) b.Cuts("head");
            }
            GroundRing(b, 0.90f);
        },

        // A long line extending, barely rotating. The very low wave along the shaft is there so a
        // spear is not a dead line; anything more would start to read as a whip.
        ["weapon:spear"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            Lance(b, 0.35f, 1.0f, waveAmp: 0.022f);
        },

        // A haft that delivers a RING, not an edge. The ring is the payload, and it carries the
        // element's own ripple, so a frost staff and a fire staff differ in silhouette rather than
        // only in hue.
        ["weapon:staff"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            b.Declare(RigGen.Ring, RigMount.Front, 1);
            Haft(b, 0.75f);
            var ring = Gen.Circle(0.30f, b.RingN);
            Deform.Wave(ring, Mathf.Max(0.03f, b.Shape.Ripple * 0.5f),
                        Mathf.Max(2f, b.FrayFreq), Up);
            b.Curve(ring.Curves[0], RigMount.Front, width: 1.0f, taper: 0f, offX: 0.90f);
            b.Cuts("focus");
        },

        // Two limbs flexed at the draw, relaxing through the release. THE FLEX RELAXING IS THE
        // GESTURE, and it is the honest drawing of what a bow's footprint actually is: the shape
        // compiler discards weaponRange for a projectile and emits a 0.5-tile, 30-degree stub, so
        // this rig draws the DRAW and never the arrow.
        //
        // The design asked for two limbs echoed about UP. A bow's limbs are one continuous arc through
        // the riser; splitting them would draw a seam at the grip that a bow does not have, so the
        // limb is one curve in the vertical plane and the string is the second stroke.
        ["weapon:bow"] = b =>
        {
            b.Socket(StrikeStyle.AimBoth, BodySocket.HandR, BodySocket.Core);
            b.Declare(RigGen.Arc, RigMount.Front, 1);
            b.Declare(RigGen.Beam, RigMount.Front, 1);
            var limbs = Gen.Arc(1.0f, 0.80f, 14);
            Deform.Rotate(limbs, Reach, 90f);
            b.Curve(limbs.Curves[0], RigMount.Front, primary: true, taper: 0.4f,
                    func: RigUFunc.Splay, channel: RigChannel.Radial, p0: 1.0f, p1: -0.12f);
            b.Cuts("limbs");

            // The string's samples carry ONLY its bow depth in x, with its seat held in OffX - so the
            // Extent drive flattens the flex instead of dragging the whole string back to the body.
            //
            // It is stood up about the LATERAL axis, not about REACH: a beam generated along +X lies
            // ON the reach axis, so rotating it about that axis leaves every sample exactly where it
            // was. That is the silent kind of wrong - it compiles, it draws, and the bow simply has
            // no string.
            var str = Gen.Beam(1.44f, 10);
            Deform.Rotate(str, Lateral, 90f);
            Deform.Bow(str, -0.35f, Reach);
            b.Curve(str.Curves[0], RigMount.Front, width: 0.5f, taper: 0f, offX: 0.70f,
                    func: RigUFunc.Extend, channel: RigChannel.Extent, p0: 1.0f, p1: 0.0f);
        },

        // A fist arriving. One stroke and a point, no ornament - the same restraint SkillGrammar's
        // `basic` branch applies, so equipping anything at all reads as MORE.
        ["weapon:unarmed"] = b =>
        {
            b.Socket(StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
            b.Declare(RigGen.Beam, RigMount.Front, 1);
            b.Declare(RigGen.Point, RigMount.Front, 1);
            var arm = Gen.Beam(0.35f, 6);
            Deform.Translate(arm, Reach * (0.35f * 0.5f + 0.20f));
            b.Curve(arm, RigMount.Front, primary: true, width: 0.9f, taper: 0.2f);

            var fist = Gen.Point(0.11f);
            Deform.Translate(fist, Reach * 0.60f);
            b.Curve(fist, RigMount.Front, heat: 0.3f);
            b.NoOrnament();
        },
    };

    // ---- shared constructions ----------------------------------------------------------------------
    //
    // Named pieces the weapon rows share. A greatsword and a one-hander differ in reach, guard and lag
    // and in nothing else, and saying that once is what keeps the difference between them REAL rather
    // than an accident of two hand-authored rows drifting apart - which is how this codebase ended up
    // with three shape tables.

    /// <summary>
    /// A scaffold's curves, which is deliberately NOT the same as its contents: Gen.Arc also
    /// publishes an APEX point at the origin, and EchoOp.Echo copies it with every jaw. The apex is a
    /// jaw's hinge - a mount for something else to hang on later - and drawing it would put a bead at
    /// the centre of every echoed mouth in the game.
    /// </summary>
    private static List<PolyCurve> CurvesOf(Scaffold s) => s.Curves;

    /// <summary>The blade itself: a rigid line from just off the body out to the full reach.</summary>
    private static void Blade(RigBuild b, float from, float to, float lagSpan, LagShape lag)
    {
        b.Construction("Blade");
        b.Declare(RigGen.Beam, RigMount.Front, 1);
        var len = to - from;
        var blade = Gen.Beam(len, 12);
        Deform.Translate(blade, Reach * (len * 0.5f + from));
        b.Curve(blade, RigMount.Front, primary: true, taper: 0.6f, lagSpan: lagSpan, lag: lag);
        b.Cuts("blank");
    }

    /// <summary>
    /// The guard: a short bar laid across the tangent at the hand end.
    ///
    /// A centred bar is symmetric in z, so mirroring it is geometrically a no-op; what the combo
    /// parity actually flips is which side it is seated on, which is why the SIGN of
    /// <paramref name="width"/> lands on the seat rather than on the bar. The parity itself is the
    /// carrier's own SweepDir - the number the kernel swings with - rather than a second copy of it.
    /// </summary>
    private static void Guard(RigBuild b, float width, float at)
    {
        b.Construction("Guard");
        b.Declare(RigGen.Beam, RigMount.Front, 1);
        var guard = Gen.Beam(Mathf.Abs(width), 4);
        Deform.Rotate(guard, Up, 90f);
        b.Curve(guard.Curves[0], RigMount.Front, width: 0.8f, taper: 0f,
                offX: at, offZ: width * 0.08f);
    }

    /// <summary>A haft: a plain shaft with the mass mounted further out by the caller.</summary>
    private static void Haft(RigBuild b, float len)
    {
        b.Construction("Haft");
        b.Declare(RigGen.Beam, RigMount.Front, 1);
        var haft = Gen.Beam(len, 10);
        Deform.Translate(haft, Reach * (len * 0.5f + 0.06f));
        b.Curve(haft, RigMount.Front, primary: true, width: 0.75f, taper: 0.2f);
    }

    /// <summary>A line that grows along the reach, with a point riding its tip. The point shares the
    /// shaft's drive so it stays AT the tip instead of hovering where the tip will eventually be.</summary>
    private static void Lance(RigBuild b, float e0, float e1, float waveAmp)
    {
        b.Construction("Lance");
        b.Declare(RigGen.Beam, RigMount.Front, 1);
        b.Declare(RigGen.Point, RigMount.Front, 1);
        var shaft = Gen.Beam(1.0f, 12);
        Deform.Translate(shaft, Reach * 0.5f);
        if (waveAmp > 0f) Deform.Wave(shaft, waveAmp, 2, Lateral);
        b.Curve(shaft, RigMount.Front, primary: true, taper: 0.5f,
                func: RigUFunc.Extend, channel: RigChannel.Extent, p0: e0, p1: e1);
        // The shaft carries the edge: the point rides its tip as one sample, which has no span to spread over, and
        // the shaft's outer end IS the point's run, so the model's point span maps onto it by radial distance.
        b.Cuts("point");

        var tip = Gen.Point(0.09f);
        Deform.Translate(tip, Reach);
        b.Curve(tip, RigMount.Front, heat: 0.6f,
                func: RigUFunc.Extend, channel: RigChannel.Extent, p0: e0, p1: e1);
    }

    /// <summary>
    /// THE GROUND ANSWERING. A ring that appears at the contact radius when the mass lands and grows
    /// out of it.
    ///
    /// Its samples are a circle about the ORIGIN and its seat is held in OffX, so the Scale drive
    /// grows it about its own centre; scaling samples that already carried the seat would have
    /// dragged the ring back toward the creature as it expanded, which reads as a retreat rather than
    /// as an impact. Shared by construct_slam, construct_smash and weapon:hammer_2h because it is
    /// literally the same physical event in all three.
    /// </summary>
    private static void GroundRing(RigBuild b, float appear)
    {
        b.Construction("GroundRing");
        b.Declare(RigGen.Ring, RigMount.Front, 1);
        var ring = Gen.Circle(0.22f, b.RingN);
        b.Curve(ring.Curves[0], RigMount.Front, width: 0.9f, taper: 0f, offX: 1.0f, appear: appear,
                func: RigUFunc.Extend, channel: RigChannel.Scale, p0: 0.15f, p1: 1.0f);
    }
}
