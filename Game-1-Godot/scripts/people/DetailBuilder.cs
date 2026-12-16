using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 3.7, 5.13.1; D118, D119, D172, D173, D175, D176): Godot math types only, no
// GD.* call, no Node, no clock, no RNG (jitter is StableSeed.Hash01 of "<pieceId>:<module>:<i>", spec 3.7.3 item 8).
// Linked into both visual test projects by the scripts/people/*.cs wildcard.
//
// F1c froze the API below (spec 14.1.3.1: PlacedForm, Field, ModuleInstance, DetailOut, and the emitter hooks the two
// tracks' partials fill); F2b writes the placement grammar and the ten shared emitters into this file, AR2a the five
// armor emitters into DetailBuilder.Armor.cs and WE2a the five held ones into DetailBuilder.Weapons.cs. One builder,
// three files, one owner each (D156): the tracks never share a file and never copy an emitter.
//
// F2b's additions to the frozen shapes are all INIT-ONLY members beside the positional records (the precedent of
// ModuleInstance.Published and BudgetShare.LodH): PlacedForm.Rides and .Charts (what a DETAIL part rides and where an
// INK record sits in the host's chart), EmitInput.At, .Pitch and .Inset (the seated sample, the run's pitch and inset
// each emitter needs), DetailOut.Runs (the run manifest T93 compares), and EmitterTable's traits overload. Every
// positional constructor AR0 and WE0 wrote against frozen F1 still compiles unchanged.
//
// T92's source lint reads this file: no variant word of the library may appear in it as a string literal, so every
// JSON word the emitters write that is ALSO a variant word somewhere (the cap kinds "flat", "round" and "point", the
// region kinds "border", "band" and "field") is spelled through its enum or vocabulary (CapKind, GearGrammar).

/// <summary>
/// THE DETAIL BUILDER (spec 3.7.2-3.7.7, 5.13.1): the effect maker's decorator half, for gear. A placed form (a worn
/// asset or a held part) publishes its anchor <see cref="Field"/>, derived last from its own geometry (D112, MVT
/// section 16.1); the resolved calls of its idiom, kit, chassis or tag rows bind to those anchors by ONE placement
/// grammar - pitch not count, inset, seating on the outermost present surface, keep-outs, hash jitter, children to depth
/// 2, the depth ladder per level, the budget - and ONE generic emitter per module kind turns each placed instance into
/// geometry or ink by reading its variant's data row (D172). No variant word appears in code (T92), so a new rivet head,
/// hem shape or crest is a row of gear-details*.json and never C#.
///
/// What comes out (<see cref="DetailOut"/>): DETAIL part JSON for every SIL and RELIEF instance (parsed by the loaded
/// BodyConfig's ParsePart, so gear stays CBS data end to end), each part carrying its <c>lods</c> level mask (D175) so a
/// module's ladder is real per level - geometry close up, a painted record of the INK region table at LOD1 (D176) - and
/// the INK records themselves for SurfaceChart and LookAssembler (F2d).
///
/// The tenet in code: <b>degrade, never delete</b> (spec 3.7.7, D119). Over a budget share a module steps down its own
/// ladder and prints <c>[details] degraded &lt;module&gt;@&lt;anchor&gt; &lt;from&gt;-&gt;&lt;to&gt;</c>; nothing is ever
/// dropped silently, and a look still over is a gate failure (T52). Misses are loud: an unknown module, kind or anchor
/// draws the marked module (magenta) and prints one notice (D21, T54).
/// </summary>
public static partial class DetailBuilder
{
    // ---- what a placed form publishes (the anchor field) ------------------------------------------------------

    /// <summary>
    /// One sample of an anchor, in the piece's plan frame (worn) or the item frame in tiles (held): the position ON the
    /// outermost surface of the host at that spot, its outward normal, the anchor's running direction (along an edge,
    /// path, seam or ring; a FACE's chart u direction), the canonical (part, s, theta) the keep-outs are written in, and
    /// the arc length from the anchor's first sample (pitch runs are measured along it).
    ///
    /// F2b's conventions (one meaning per field, so every publisher writes the same thing): <c>Theta</c> is in DEGREES
    /// (the keep-outs and the glyph reserves are written in degrees, spec 3.7.9.2 C3); and an EDGE runs with its face on
    /// its LEFT seen from outside, so the edge's outward in-surface direction is <c>T x N</c> (the direction an inset
    /// moves against, and the one the edge classifier reads). <see cref="FieldOf"/> writes every derived anchor this way.
    /// </summary>
    public readonly record struct AnchorSample(Vector3 P, Vector3 N, Vector3 T, string Part, float S, float Theta, float Arc);

    /// <summary>
    /// One published anchor (spec 3.7.3, 3.8.4, 3.9.6): its kind, its dotted name without the kind
    /// (<c>lower.2</c>, <c>blade.L</c>, <c>meridian.3</c>, <c>apex</c>), its edge class for an EDGE (null otherwise),
    /// whether its samples close into a loop (a ring, a shield rim, a cuff), and its samples: one for a POINT; a polyline
    /// for an EDGE, PATH, SEAM or RING; a row-major grid of <see cref="Columns"/> columns for a FACE (a staggered rivet
    /// grid and a field record are both read from it).
    /// </summary>
    public sealed record FieldAnchor(GearGrammar.AnchorKind Kind, string Name, string? EdgeClass, bool Closed, int Columns,
                                     IReadOnlyList<AnchorSample> Samples);

    /// <summary>
    /// The anchor field of one placed form (the effect maker's AnchorField, MVT section 16.1, made data): every anchor it
    /// publishes, in a deterministic order (the publisher's own order, never a dictionary's). Sampled data rather than
    /// delegates, so a field is cacheable with its piece, equal across threads and processes, and testable without the
    /// geometry that made it. Published by AssetField (armor, AR2a) and by the held composer's anchors (weapons, WE2a).
    /// </summary>
    public sealed record Field(string HostId, IReadOnlyList<FieldAnchor> Anchors);

    /// <summary>
    /// The surface a RELIEF or SIL instance seats on (spec 3.7.3 item 5; D170): the OUTERMOST present surface at a
    /// spot, every lower stratum and every lower ply of the host's own stratum included (the same t_out as <c>@seat</c>).
    /// A signed distance in the host's frame (negative inside) and its outward normal; the builder seats every instance
    /// with standoff at least 0 and a gap of at most 0.002 plan (T45's relief-seat half: a fixture at +0.01 is red).
    /// </summary>
    public interface ISeatSurface
    {
        /// <summary>The signed distance from <paramref name="p"/> to the outermost present surface (plan units worn,
        /// tiles held), negative inside.</summary>
        float Distance(Vector3 p);
        /// <summary>The outward unit normal of that surface nearest <paramref name="p"/>.</summary>
        Vector3 Normal(Vector3 p);
    }

    /// <summary>
    /// A keep-out (spec 3.7.3 item 7, 3.7.9.2 C3, 3.8.16): an instance whose footprint enters it is SKIPPED AND COUNTED,
    /// never moved. Written in canonical (part, s, theta) so a glyph reserve, a race's name feature (with
    /// <c>keepouts.featurePad</c>) and a gap that must show the stratum beneath all use one test. <see cref="Reason"/>
    /// names it in the count (<c>glyph.chest</c>, <c>feature.crest</c>, <c>gap.axilla.R</c>).
    /// </summary>
    public sealed record KeepOut(string Reason, string Part, float S0, float S1, float Theta0, float Theta1);

    /// <summary>
    /// The joint a host's details ride (F2b; spec 5.2: every DETAIL part rides a joint, the loader requires it): on part
    /// <see cref="Part"/>, up to canonical s <see cref="S1"/>, the parts ride <see cref="Joint"/>. A host lists its spans
    /// per part in ascending <see cref="S1"/>; <c>"*"</c> as the part matches any part (a held item rides one joint).
    /// WHY ON THE HOST: the joint a point rides is the body's (PieceBuilder's <c>RidesAt(part, s)</c>), which the builder
    /// has no body to ask; the publisher that sampled the anchors knows it, so it writes it once beside them, as data.
    /// A geometry instance on a part with no span is a miss: one notice per run names the part, the instance's level
    /// mask is cleared (it draws nothing and costs no budget), never a guessed joint.
    /// </summary>
    public sealed record RideSpan(string Part, float S1, string Joint);

    /// <summary>
    /// A host part's surface chart scale (F2b; spec 5.12.3): chart v = S x <see cref="LengthTiles"/> and chart
    /// u = (theta / 360) x <see cref="TurnTiles"/> (TurnTiles = N x basePeriod, the one repeat count of the (asset, part),
    /// SurfaceChart.RepeatCount), and how many tiles one host unit is (<see cref="UnitTiles"/>: the plan-to-tiles factor of
    /// the build on a worn host, 1 on a held one). The INK records this builder emits are bounded in that chart (D176:
    /// <c>InkRegion</c>'s bounds are chart tiles), so the publisher hands the builder the very numbers SurfaceChart will
    /// use; a part with no chart cannot carry an INK record (one notice; the record is not emitted).
    /// </summary>
    public sealed record PartChart(string Part, float LengthTiles, float TurnTiles, float UnitTiles);

    /// <summary>
    /// A placed host, as the builder needs it (spec 3.8.4 for a worn asset, 3.9.6 for a held part): its id (the jitter
    /// seed's piece id), its layer or part kind, its stratum and ply (worn; "" and 0 held), its material family
    /// (<c>byMaterial</c>) and shading class (the finish row), its size block (D173: worn calls read
    /// <c>params.worn</c> x <see cref="Scale"/>, held calls <c>params.held</c> in tiles), its tier, whether it is a
    /// player's (ink.bright and the T4 signature are players only, C6), its published anchors, its seat surface and the
    /// keep-outs that apply to it.
    /// </summary>
    /// <param name="Scale">The race's gearScale on a worn host (detail is gear-sized, never body-stretched); 1 held.</param>
    public sealed record PlacedForm(string Id, string Kind, string Stratum, int Ply, string MaterialFamily, string ShadingClass,
                                    GearGrammar.SizeBlock Block, int Tier, bool Player, float Scale, Field Anchors,
                                    ISeatSurface Seat, IReadOnlyList<KeepOut> KeepOuts)
    {
        /// <summary>The joints the host's details ride, per part (<see cref="RideSpan"/>; F2b). Empty means "no joint is
        /// known": every geometry instance is then a miss, said in one notice per run (a publisher that builds the
        /// record positionally and forgets this member is told, never silently left with no relief).</summary>
        public IReadOnlyList<RideSpan> Rides { get; init; } = [];

        /// <summary>The chart scale of each host part (<see cref="PartChart"/>; F2b), for the INK records.</summary>
        public IReadOnlyList<PartChart> Charts { get; init; } = [];
    }

    // ---- what the builder places and emits --------------------------------------------------------------------

    /// <summary>
    /// One placed instance of a module (spec 3.7.3): which call made it, where, and what it became. The placement half
    /// (position, frame, size, index, parent) is the shared grammar's; the geometry half (<see cref="Parts"/>,
    /// <see cref="Ink"/>) is its kind's emitter's.
    /// </summary>
    /// <param name="Module">The module kind.</param>
    /// <param name="Variant">The variant word its call resolved to at the host's tier.</param>
    /// <param name="HostId">The placed form it sits on.</param>
    /// <param name="Anchor">The full selector of the anchor it bound to (<c>edge.lower.2</c>).</param>
    /// <param name="Index">Its index in its run (0-based; the jitter seed's i).</param>
    /// <param name="Parent">The index in <see cref="DetailOut.Instances"/> of its parent module, or -1 for a root call.</param>
    /// <param name="ChildDepth">0 for a root call, 1 or 2 for children (<see cref="GearGrammar.MaxChildDepth"/>).</param>
    /// <param name="P">Its seat point on the outermost present surface.</param>
    /// <param name="N">The outward normal there.</param>
    /// <param name="T">The anchor's running direction there.</param>
    /// <param name="Size">Its size in the host's units after the size block, the tier law and the jitter.</param>
    /// <param name="Role">Its role (surface role or ink role, spec 3.7.4), after any per-variant or per-call override.</param>
    /// <param name="Ladder">Its depth per ladder column (v, lodH, lod0, lod1, lod2), <c>byDepth</c> resolved and any
    /// degrade step applied; each cell one or more of the depth words.</param>
    /// <param name="Lods">The <c>lods</c> mask its geometry parts carry (letters of <see cref="GearGrammar.MaskLetters"/>):
    /// the levels at which it is SIL, RELIEF or crease.</param>
    /// <param name="Parts">Its DETAIL part objects (empty for a pure INK instance), each with <c>lods</c> set.</param>
    /// <param name="Ink">Its INK region records (empty for pure geometry).</param>
    public sealed record ModuleInstance(string Module, string Variant, string HostId, string Anchor, int Index, int Parent,
                                        int ChildDepth, Vector3 P, Vector3 N, Vector3 T, float Size, string Role,
                                        IReadOnlyList<IReadOnlyList<string>> Ladder, string Lods,
                                        IReadOnlyList<JsonObject> Parts, IReadOnlyList<InkRegion> Ink)
    {
        /// <summary>
        /// The anchors this instance PUBLISHES for its children (spec 3.7.3 item 6: "a module may bind children to its
        /// own anchors"), in the host's frame and in the same sampled form as a host's <see cref="Field"/>: an
        /// <c>a.segment</c>'s <c>seam.meridian.k</c> lines for its seam rivets, a roll's own edges for the stitch row
        /// beside it. Filled by the kind's EMITTER (only it knows the geometry it made, D112: derived last), in the
        /// emitter's own deterministic order; empty for a module that publishes none, which is most of them.
        ///
        /// WHY HERE. The resolved call carries its children (<see cref="DetailCall.Children"/>), and the shared grammar
        /// places them exactly as it places a root call, against an anchor list; this is that list, so children need
        /// no second placement path and no emitter ever places another module's instances. An init-only addition, so
        /// the positional record (and every placement that builds one) is unchanged.
        /// </summary>
        public IReadOnlyList<FieldAnchor> Published { get; init; } = [];

        /// <summary>
        /// How many of its row's budget units the instance is (F2b; spec 3.7.5's budget column): a roll's budget is "8
        /// per station" and an edge profile's "~6 per tab", so a roll along a 0.2-plan edge is its stations' worth, not
        /// one; every other kind's number is per instance (a rivet head, a flute, a strap assembly, a crest), 1. Filled
        /// by the kind's emitter (only it knows its stations or tabs); the vertex estimate and the degrade ladder read
        /// it, so a long roll costs what it meshes. Init-only, so the positional record is unchanged.
        /// </summary>
        public int Units { get; init; } = 1;

        /// <summary>
        /// W9 (request FW6-2: "records carry the levels they draw at"): the letters of <see cref="GearGrammar.MaskLetters"/>
        /// at which this instance's <see cref="Ink"/> records are DRAWN as INK - the levels whose ladder cell paints
        /// (<c>ink</c>, or <c>film</c>, the ink with a height profile) AND that carry a surface chart (worn LOD-H, LOD-V and
        /// LOD0; held V and LOD0: SurfaceChart.PrecisionOf, D168). Set by the shared grammar from the resolved ladder, so
        /// a relief level never draws a duplicate of the relief's own paint over it, and a level with no chart is never
        /// promised a record. Null (an instance built outside the grammar, before W9) reads as "every chart level", which
        /// is how every record was handed before.
        /// </summary>
        public string? InkLods { get; init; }

        /// <summary>
        /// W9: the letters (<c>1</c>, <c>2</c>) of the chartless levels whose ladder cell says <c>tint</c>: there the same
        /// records are BAKED into the covered vertices' colour, weighted by coverage, instead of drawn per pixel (plan
        /// section 3: "paint, inlays, role colours and patterned fields bake into the vertex colours"). Empty when no
        /// level tints.
        /// </summary>
        public string TintLods { get; init; } = "";

        /// <summary>
        /// W9 (rv-S2.W9 finding 1): the records the TINT levels bake (<see cref="TintLods"/>), kept apart from
        /// <see cref="Ink"/>, which holds only what a CHART level draws. An instance whose ladder tints at LOD1 and is relief
        /// at every chart level (the plate's ridges: relief, relief, relief, tint, none) writes its crest-line records for
        /// the bake; were they in <see cref="Ink"/>, DetailOut.Ink (the union LayeredMeshing.InkOf and HeldBuilder hand to
        /// LOD0 and the detail level) would draw them per pixel over the very relief they stand in for: FW6-2's ink.lift
        /// slab, back. So a record drawn at a chart level is in Ink, a record baked is here, and one that does both is in
        /// both (the same record list, shared). Empty when the instance tints nowhere.
        /// </summary>
        public IReadOnlyList<InkRegion> Tint { get; init; } = [];
    }

    /// <summary>A look's budget share for one host (spec 3.7.7, 13.1): vertices allowed at LOD0, LOD1 and LOD2, and at
    /// the two detail levels when a share applies there. Over it, modules step down their ladders in the spec's order
    /// until it fits.</summary>
    public sealed record BudgetShare(int Lod0, int Lod1, int Lod2)
    {
        /// <summary>
        /// The share at LOD-H (people; LOD-V reads the same ladder column), or null when no LOD-H share applies.
        ///
        /// WHY (RF's review). Probe 7's fallback chain (spec 5.12.10) names "the per-share degrade at LOD-H" as the lever
        /// after the LOD-H vertex gate, and F1c's API.md section 10 names this record as the member it touches, but the
        /// record held only the three shared levels: the lever had no field, and building it later would have been a
        /// joint window on a frozen file. The DETAIL emitters lift their caps on the <c>.h</c> variants (BlobMax,
        /// SlabMax, RingMax), so a host's LOD-H detail cost is its own number, not LOD0's. Init-only, so the positional
        /// record and every placement that builds one are unchanged; <see cref="DetailOut.Vertices"/> reports the same
        /// member (null when the host was not built at LOD-H).
        /// </summary>
        public int? LodH { get; init; }

        /// <summary>The share at held V (the viewmodel item; <c>budgets.V</c> of the held extension), or null when no V
        /// share applies. Held items degrade symmetrically or not at all (spec 3.7.7), and this is the level the held
        /// V budget (target 6,000, gate 8,000) is held at.</summary>
        public int? V { get; init; }
    }

    /// <summary>
    /// One run of the build, as T93's manifest reads it (F2b): one call bound to one anchor (or one echo line of a face)
    /// - the module, its variant at the host's tier, the anchor, the child depth, the placement rule the host's own size
    /// block chose (<c>pitch</c>, <c>even</c>, <c>count</c>, <c>span</c> or <c>single</c>), the pitch and inset in the
    /// host's units, how many instances it placed (keep-outs excluded), its ladder AS WRITTEN in the row (so a worn and
    /// a held host of one kit compare the law, not the byDepth outcome of two size blocks), its role and its first tier.
    /// </summary>
    public sealed record RunRecord(string Key, string Module, string Variant, string Anchor, int ChildDepth, string Rule,
                                   double Pitch, double Inset, int Count, string LadderAsWritten, string Role, int FromTier);

    /// <summary>
    /// What one host's details came to: every instance (in call order, then run order: deterministic, T53), the DETAIL
    /// parts and INK records flattened in that same order, how many instances the keep-outs skipped (typed by the
    /// tests), the degrade steps taken (each one <c>[details] degraded ...</c> line), the notices (one per miss), and the
    /// estimated vertices per level after degrading (LOD0-LOD2, plus <see cref="BudgetShare.LodH"/> or
    /// <see cref="BudgetShare.V"/> when the host was built at that level).
    /// </summary>
    public sealed record DetailOut(string HostId, IReadOnlyList<ModuleInstance> Instances, IReadOnlyList<JsonObject> Parts,
                                   IReadOnlyList<InkRegion> Ink, int SkippedByKeepOut, IReadOnlyList<string> Degraded,
                                   IReadOnlyList<string> Notices, BudgetShare Vertices)
    {
        /// <summary>Every run in build order (<see cref="RunRecord"/>; F2b): the manifest T93 compares across a worn and
        /// a held host, and the run list a degrade line names.</summary>
        public IReadOnlyList<RunRecord> Runs { get; init; } = [];

        /// <summary>The keep-out skips by reason (<see cref="KeepOut.Reason"/>), in first-skip order (F2b; typed by the
        /// tests: "the keep-out counts are typed").</summary>
        public IReadOnlyList<(string Reason, int Count)> SkippedByReason { get; init; } = [];

        /// <summary>
        /// W9 (request FW6-2): the INK records drawn at <paramref name="level"/>, in build order - each instance's records
        /// where its <see cref="ModuleInstance.InkLods"/> names the level (<see cref="InkOf"/>). <see cref="Ink"/> stays
        /// the union of the records drawn at SOME chart level (each instance's <see cref="ModuleInstance.Ink"/>, which never
        /// holds a tint-only record: those are <see cref="ModuleInstance.Tint"/>), what a caller that hands one list to
        /// every chart level reads; a caller that meshes a level hands it this list, so a module that is RELIEF at LOD0 and
        /// paint at LOD-H draws no paint over its own relief at LOD0 (plan section 3, records by level; the per-level
        /// hand-over on the layered path is W11's, request W9-1 item 3).
        /// </summary>
        public IReadOnlyList<InkRegion> InkAt(GearGrammar.DetailLevel level)
            => Instances.SelectMany(i => InkOf(i, level)).ToList();

        /// <summary>W9: the records baked as vertex TINT at a chartless <paramref name="level"/> (LOD1, LOD2), in build
        /// order: each instance whose <see cref="ModuleInstance.TintLods"/> names it. Empty at a chart level.</summary>
        public IReadOnlyList<InkRegion> TintAt(GearGrammar.DetailLevel level)
            => level is GearGrammar.DetailLevel.Lod1 or GearGrammar.DetailLevel.Lod2
                ? Instances.Where(i => i.TintLods.Contains(GearGrammar.MaskLetter(level))).SelectMany(i => i.Tint).ToList()
                : [];
    }

    // ---- the emitters: one per module kind, in three files ----------------------------------------------------

    /// <summary>
    /// What a kind's emitter is handed for one call on one anchor: the host, the resolved call, the module row and the
    /// variant's own row (D172), the size block its host reads (D173), the anchor, the child depth, the library, and the
    /// run the shared grammar already PLACED (positions, frames, sizes, indices; <see cref="ModuleInstance.Parts"/> and
    /// <see cref="ModuleInstance.Ink"/> still empty).
    ///
    /// <see cref="Anchor"/> is the PLACEMENT LINE: the bound anchor after the shared grammar's inset, window and seating
    /// (an EDGE moved <c>inset</c> onto its face and every sample seated on the outermost present surface; a face echo
    /// line synthesised as a PATH), so a line emitter (roll, ridge, strap, edge profile) draws along exactly what the
    /// grammar placed and never re-implements an inset or a seat.
    /// </summary>
    public sealed record EmitInput(PlacedForm Host, DetailCall Call, ModuleRow Row, JsonObject VariantRow, JsonObject SizeBlock,
                                   FieldAnchor Anchor, int ChildDepth, GearDetailsConfig Cfg, IReadOnlyList<ModuleInstance> Placed)
    {
        /// <summary>The seated sample of each placed instance, parallel to <see cref="Placed"/> (F2b): its canonical
        /// (part, s, theta), which the joint it rides (<see cref="RidesFor"/>) and its chart bounds read.</summary>
        public IReadOnlyList<AnchorSample> At { get; init; } = [];

        /// <summary>The run's pitch in host units (0 when the run is not pitched; F2b).</summary>
        public double Pitch { get; init; }

        /// <summary>The run's inset from its edge in host units (F2b), already applied to <see cref="Anchor"/>.</summary>
        public double Inset { get; init; }

        /// <summary>FW3a: whether the run is a point form's copies repeated round a closed line (<see cref="RepeatsAlong"/>):
        /// each placed instance is one copy at its own slot, drawn rigidly as at a point, never spanning the line.</summary>
        public bool Repeated { get; init; }
    }

    /// <summary>
    /// A module kind's generic emitter (spec 3.7.5: "a kind is behaviour"): returns <see cref="EmitInput.Placed"/>, in
    /// the same order and count, with each instance's parts and ink filled from the variant's data row, and, for a kind
    /// whose rows publish anchors, its <see cref="ModuleInstance.Published"/> anchors. It may not add, drop or move an
    /// instance (placement is the shared grammar's, so every kind places alike, children included: the builder places
    /// them on the published anchors); it may step an instance down its own ladder only through the degrade ladder's
    /// call, never on its own.
    /// </summary>
    public delegate IReadOnlyList<ModuleInstance> ModuleEmitter(EmitInput input);

    /// <summary>
    /// How a kind's instances are PLACED (F2b; spec 3.7.3 and 3.7.5 "a kind is behaviour"): as points (a rivet: one AT a
    /// POINT, a pitched or even-step run ALONG a line, a staggered grid OVER a face), as lines (a roll, a ridge, a strap,
    /// an edge profile, a crest: one instance spanning the line it binds, P at the line's middle; echo lines across a
    /// face when its block carries a pitch or a count law), or as regions (INK: one instance spanning what it binds).
    /// </summary>
    public enum InstanceForm { Point, Line, Region }

    /// <summary>
    /// A kind's placement traits (F2b): its <see cref="InstanceForm"/>, the size-block keys its instance size is read
    /// from in order (the first present wins; <c>a*b</c> multiplies two of them, <c>pitch</c> standing for the run's
    /// pitch: the rivet's <c>rOverPitch*pitch</c>, r = 0.28 x pitch), and whether its spacing is organic (golden-ratio
    /// stepping plus hash, spec 3.7.3 item 4: fur, fringe) rather than regular.
    /// </summary>
    public sealed record KindTraits(InstanceForm Form, IReadOnlyList<string> SizeKeys, bool Organic = false)
    {
        /// <summary>
        /// Whether the kind's size is a RADIUS (a rivet head's R, a setting's R) rather than a full extent (a strap's
        /// width, a roll's diameter, a crest's height): the keep-out test grows a reserve by the footprint's radius, so
        /// a head of radius R whose centre is 0.75 R from a glyph reserve is in it, not beside it (F2b). Init-only, so
        /// the positional record and every hook that registers through it are unchanged; a kind that leaves it false
        /// is read as an extent, the conservative half of the two only where its size really is a diameter.
        /// </summary>
        public bool SizeIsRadius { get; init; }
    }

    /// <summary>
    /// The emitter table: one emitter per module kind of <see cref="GearGrammar.ModuleKinds"/>. F2b registers the ten
    /// shared kinds; the armor and weapons partials register theirs through <see cref="RegisterArmorEmitters"/> and
    /// <see cref="RegisterWeaponEmitters"/>. Registering a word that is not a module kind, a kind of another owner, or a
    /// kind twice throws at registration (a programming error, caught by the first test that builds a detail), and a
    /// kind with no emitter is a load-time miss (the marked module plus one notice), never a silent skip.
    /// </summary>
    public sealed class EmitterTable
    {
        private readonly Dictionary<string, (ModuleEmitter Emitter, KindTraits Traits)> _byKind = new(StringComparer.Ordinal);
        private readonly List<string> _order = [];

        /// <summary>The owner whose hook is registering now (set by the table's builder around each hook), so a shared
        /// emitter registered from the armor file, or an armor one from the weapons file, throws (D156).</summary>
        internal GearGrammar.ModuleOwner? Registering { get; set; }

        /// <summary>The default traits of a kind registered without any (a point module sized by its call's or
        /// block's <c>size</c>). The armor and weapons hooks pass their own through the overload.</summary>
        public static readonly KindTraits DefaultTraits = new(InstanceForm.Point, ["size"]);

        /// <summary>Registers <paramref name="emitter"/> for <paramref name="moduleKind"/>.</summary>
        public void Add(string moduleKind, ModuleEmitter emitter) => Add(moduleKind, emitter, DefaultTraits);

        /// <summary>Registers <paramref name="emitter"/> for <paramref name="moduleKind"/> with its placement
        /// <paramref name="traits"/> (F2b's overload beside the frozen signature).</summary>
        public void Add(string moduleKind, ModuleEmitter emitter, KindTraits traits)
        {
            ArgumentNullException.ThrowIfNull(moduleKind);
            ArgumentNullException.ThrowIfNull(emitter);
            ArgumentNullException.ThrowIfNull(traits);
            var owner = GearGrammar.OwnerOfModule(moduleKind)
                ?? throw new ArgumentException($"'{moduleKind}' is not a module kind (GearGrammar.ModuleKinds, spec 3.7.5)", nameof(moduleKind));
            if (Registering is { } r && r != owner)
                throw new ArgumentException($"the {r} hook registered '{moduleKind}', a {owner} kind (one owner per emitter, D156)", nameof(moduleKind));
            if (_byKind.ContainsKey(moduleKind))
                throw new ArgumentException($"'{moduleKind}' has an emitter already (one emitter per kind, spec 3.7.5)", nameof(moduleKind));
            if (traits.SizeKeys.Count == 0)
                throw new ArgumentException($"'{moduleKind}' names no size key", nameof(traits));
            _byKind[moduleKind] = (emitter, traits);
            _order.Add(moduleKind);
        }

        /// <summary>The emitter of a kind, or null when none is registered.</summary>
        public ModuleEmitter? Get(string moduleKind)
            => _byKind.TryGetValue(moduleKind ?? "", out var e) ? e.Emitter : null;

        /// <summary>The placement traits of a kind, or null when none is registered (F2b).</summary>
        public KindTraits? TraitsOf(string moduleKind)
            => _byKind.TryGetValue(moduleKind ?? "", out var e) ? e.Traits : null;

        /// <summary>The registered kinds, in registration order (F2b).</summary>
        public IReadOnlyList<string> Kinds => _order;
    }

    /// <summary>The armor track's registration hook (DetailBuilder.Armor.cs; AR2a fills it with the five <c>a.</c>
    /// emitters and the lames' children). A partial method, so the Foundation compiles before either track exists.</summary>
    static partial void RegisterArmorEmitters(EmitterTable table);

    /// <summary>The weapons track's registration hook (DetailBuilder.Weapons.cs; WE2a fills it with the five <c>w.</c>
    /// emitters).</summary>
    static partial void RegisterWeaponEmitters(EmitterTable table);

    /// <summary>
    /// The one emitter table of the process (F2b): the ten shared kinds, then the armor hook's, then the weapons hook's,
    /// each hook run with its owner set so a kind registered from the wrong file throws. Built once, lazily and
    /// thread-safely (Lazy's default mode), and never written after: Build reads it from any thread.
    /// </summary>
    public static EmitterTable Emitters => TableOnce.Value;

    private static readonly Lazy<EmitterTable> TableOnce = new(() =>
    {
        var t = new EmitterTable { Registering = GearGrammar.ModuleOwner.Shared };
        RegisterSharedEmitters(t);
        t.Registering = GearGrammar.ModuleOwner.Armor;
        RegisterArmorEmitters(t);
        t.Registering = GearGrammar.ModuleOwner.Held;
        RegisterWeaponEmitters(t);
        t.Registering = null;
        return t;
    });

    // ---- the entry point --------------------------------------------------------------------------------------

    /// <summary>
    /// Builds the details of one placed host: binds every call to the host's anchors (a selector that matches no
    /// anchor any layer or part kind publishes was a load error already; one that matches none on THIS host draws
    /// nothing, an absence), places each run by the grammar, skips and counts keep-outs, seats every RELIEF and SIL
    /// instance on <see cref="PlacedForm.Seat"/>, emits through the kinds' emitters, writes each part's level mask, and
    /// degrades to <paramref name="share"/> (null: no share, the ladder as written). Pure: the same inputs give the same
    /// bytes in every process and at every thread count (T53, T-D2).
    ///
    /// CHILDREN (spec 3.7.3 item 6). After a parent run is emitted, each of its <see cref="DetailCall.Children"/> binds,
    /// per parent instance, to that instance's <see cref="ModuleInstance.Published"/> anchors by the same grammar
    /// (pitch, inset, seating, keep-outs, jitter with the child's own module in the seed), with
    /// <see cref="ModuleInstance.Parent"/> the parent's index and <see cref="ModuleInstance.ChildDepth"/> one deeper,
    /// never past <see cref="GearGrammar.MaxChildDepth"/>. <see cref="DetailOut.Instances"/> lists each parent instance
    /// followed by its children, depth first, so a Parent index always points backwards and the order is a function
    /// of the calls alone. Children count in the parent's budget: when a degrade step takes the parent down its
    /// ladder, its children are counted and stepped with it, and a child of a parent that draws nothing at a level
    /// draws nothing there either (nothing floats on an absent module).
    /// </summary>
    public static DetailOut Build(PlacedForm host, IReadOnlyList<DetailCall> calls, GearDetailsConfig cfg, BudgetShare? share)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(cfg);
        if (host.Tier is < GearGrammar.MinTier or > GearGrammar.MaxTier)
            throw new ArgumentOutOfRangeException(nameof(host), host.Tier, "a placed host's tier is 1-4 (people spec 3.7.8)");
        if (CheckNamedWords() is { Count: > 0 } lost)
            throw new InvalidOperationException($"the detail emitters name {string.Join(", ", lost)}, which the loaded pattern vocabulary does not hold (requests F4b-5, F3-1: an emitter draws a word by name, never by its place)");

        var state = new DegradeState();
        var pass = Pass.Run(host, calls, cfg, state);
        var degraded = new List<string>();
        if (share is not null)
        {
            // Degrade, never delete (spec 3.7.7, D119): each step moves eligible runs one rung down their OWN ladder (a
            // relief edge becomes ink, a rivet row takes the next coarser pitch), re-builds, and stops as soon as the
            // host fits. Every step is printed; a host still over after the last step is a gate failure (T52), said in
            // a notice, never a silent drop.
            foreach (var step in DegradeSteps(host))
            {
                if (Fits(pass.Vertices, share, host)) break;
                var lines = step(pass, state);
                if (lines.Count == 0) continue;
                degraded.AddRange(lines);
                pass = Pass.Run(host, calls, cfg, state);
            }
            if (!Fits(pass.Vertices, share, host))
                pass.Notices.Add($"[details] {host.Id}: still over its share after the degrade ladder ({Over(pass.Vertices, share, host)}); a gate failure (T52)");
        }

        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        foreach (var i in pass.Instances)
        {
            parts.AddRange(i.Parts);
            ink.AddRange(i.Ink);
        }
        return new DetailOut(host.Id, pass.Instances, parts, ink, pass.Skipped, degraded, pass.Notices, pass.Vertices)
        {
            Runs = pass.Runs.Select(r => r.Record).ToList(),
            SkippedByReason = pass.SkippedByReason.ToList(),
        };
    }

    // ---- the pass: bind, place, emit, recurse ------------------------------------------------------------------

    /// <summary>One run (a call on one anchor, or one face echo line) as the degrade ladder sees it.</summary>
    private sealed class RunInfo
    {
        public required RunRecord Record { get; init; }
        public required FieldAnchor Bound { get; init; }
        public required ModuleRow Row { get; init; }
        public required bool HasRelief { get; init; }
        public required int Tier { get; init; }
    }

    /// <summary>The degrade ladder's overrides, by run key; rebuilt passes read them (pure: no other state).</summary>
    private sealed class DegradeState
    {
        public readonly HashSet<string> Demote = new(StringComparer.Ordinal);       // RELIEF -> INK at every level
        public readonly Dictionary<string, int> Coarser = new(StringComparer.Ordinal); // density tier steps down
        public readonly HashSet<string> HalveLod0 = new(StringComparer.Ordinal);    // every other instance off LOD0
        public readonly Dictionary<string, int> Halve = new(StringComparer.Ordinal);   // held echo halvings (to a divisor)
    }

    private sealed class Pass
    {
        public readonly List<ModuleInstance> Instances = [];
        public readonly List<string> Notices = [];
        public readonly List<RunInfo> Runs = [];
        public readonly List<(string Reason, int Count)> SkippedByReason = [];
        public int Skipped;
        /// <summary>W9: how many instances the pass has placed (keep-out skips excluded), so a call that places nothing
        /// is told apart from one whose instances were all skipped and counted.</summary>
        public int Placed;
        public BudgetShare Vertices = new(0, 0, 0);
        private readonly int[] _verts = new int[5];   // h, v, 0, 1, 2 (GearGrammar.MaskLetters order)
        private readonly HashSet<string> _noticed = new(StringComparer.Ordinal);

        private PlacedForm _host = null!;
        private GearDetailsConfig _cfg = null!;
        private DegradeState _state = null!;

        public static Pass Run(PlacedForm host, IReadOnlyList<DetailCall> calls, GearDetailsConfig cfg, DegradeState state)
        {
            var p = new Pass { _host = host, _cfg = cfg, _state = state };
            for (var ci = 0; ci < calls.Count; ci++)
                p.Bind(calls[ci], ci.ToString(CultureInfo.InvariantCulture), 0, -1, host.Anchors.Anchors, isChild: false, parentLods: null);
            p.Vertices = new BudgetShare(p._verts[2], p._verts[3], p._verts[4])
            {
                LodH = host.Block == GearGrammar.SizeBlock.Worn ? p._verts[0] : null,
                V = host.Block == GearGrammar.SizeBlock.Held ? p._verts[1] : null,
            };
            return p;
        }

        private void Notice(string text)
        {
            if (_noticed.Add(text)) Notices.Add(text);
        }

        /// <summary>Binds one call (root or child) to the anchors it may see, places, emits and recurses.</summary>
        private void Bind(DetailCall call, string key, int depth, int parentIndex, IReadOnlyList<FieldAnchor> anchors, bool isChild,
                          string? parentLods)
        {
            var host = _host;
            var where = $"{call.Module}@{(call.Selector.Length > 0 ? call.Selector : "(parent)")}";
            if (depth > GearGrammar.MaxChildDepth)
            {
                Notice($"[details] {host.Id}: {where} is a child deeper than {GearGrammar.MaxChildDepth} (spec 3.7.3 item 6); not placed");
                return;
            }
            // An absence, not a miss: a call whose first tier is above the host's draws nothing (the resolvers leave it
            // out already; this keeps a hand-built call list honest too).
            if (call.FromTier > host.Tier) return;

            if (!_cfg.Modules.TryGetValue(call.Module, out var row))
            {
                Marked(host, anchors, call, key, depth, parentIndex, $"module '{call.Module}' is no row of the library (spec 3.7.5, T54)");
                return;
            }
            var table = Emitters;
            var emitter = table.Get(row.Id);
            var traits = table.TraitsOf(row.Id);
            if (emitter is null || traits is null)
            {
                Marked(host, anchors, call, key, depth, parentIndex, $"module kind '{row.Id}' has no emitter (spec 3.7.5)");
                return;
            }
            if (!row.Variants.TryGetValue(call.Variant, out var variantRow))
            {
                Marked(host, anchors, call, key, depth, parentIndex, $"variant '{call.Variant}' of '{row.Id}' has no row (D172, T92)");
                return;
            }
            var block = host.Block == GearGrammar.SizeBlock.Worn ? row.Worn : row.Held;
            if (block is null)
            {
                Marked(host, anchors, call, key, depth, parentIndex,
                       $"'{row.Id}' has no params.{GearGrammar.SizeBlockWords[(int)host.Block]} block, and this host reads only that one (D173)");
                return;
            }

            IReadOnlyList<FieldAnchor> bound;
            if (call.Selector.Length == 0)
            {
                if (!isChild)
                {
                    Marked(host, anchors, call, key, depth, parentIndex, "a root call with no selector binds nothing (spec 3.7.3)");
                    return;
                }
                bound = anchors;   // a child with no 'at' binds every anchor its parent published
            }
            else
            {
                var (ok, matched, error) = Match(call.Selector, anchors);
                if (!ok)
                {
                    Marked(host, anchors, call, key, depth, parentIndex, error!);
                    return;
                }
                bound = matched;
            }

            var p = new ParamView(call.Params, block, host.Tier) { Cfg = _cfg };
            var (placedBefore, skippedBefore, tried) = (Placed, Skipped, 0);
            for (var ai = 0; ai < bound.Count; ai++)
            {
                var anchor = bound[ai];
                var full = FullName(anchor);
                // The exposure rule (spec 3.8.4): an inner or covered edge takes nothing - an absence, not a miss.
                if (anchor.Kind == GearGrammar.AnchorKind.Edge && !GearGrammar.EdgeTakesModules(EdgeClassOf(anchor))) continue;
                if (!row.Bind.Contains(anchor.Kind))
                {
                    Notice($"[details] {host.Id}: {row.Id} cannot bind a {GearGrammar.Word(anchor.Kind)} ({full}); its row binds {string.Join(", ", row.Bind.Select(GearGrammar.Word))} (spec 3.7.5)");
                    continue;
                }
                tried++;
                if (anchor.Samples.Count == 0) continue;
                PlaceRuns(call, row, variantRow, block, traits, emitter, anchor, full, p, $"{key}@{full}", depth, parentIndex, parentLods);
            }
            // W9 (the plan's lint table: "a detail call that places nothing gives a notice"): a call that bound anchors it
            // may take and placed no instance on any of them, with none skipped by a keep-out (those are counted and
            // typed), would draw nothing with nothing said - an empty anchor, a run too short for one slot, an echo of no
            // line. Said once. An ABSENCE stays silent (D21): a selector this host does not publish, an exposure-rule edge,
            // a call above the host's tier never reach here with an anchor to try.
            if (tried > 0 && Placed == placedBefore && Skipped == skippedBefore)
                Notice($"[details] {host.Id}: {call.Module}/{call.Variant}@{(call.Selector.Length > 0 ? call.Selector : "(parent)")} bound {tried} anchor(s) and placed nothing (W9: a call that places nothing is said)");
        }

        /// <summary>Places the runs of one call on one bound anchor (one run, or one per face echo line) and emits them.</summary>
        private void PlaceRuns(DetailCall call, ModuleRow row, JsonObject variantRow, JsonObject block, KindTraits traits,
                               ModuleEmitter emitter, FieldAnchor anchor, string full, ParamView p, string runKey, int depth, int parentIndex,
                               string? parentLods)
        {
            var host = _host;
            var tier = host.Tier - (_state.Coarser.TryGetValue(runKey, out var c) ? c : 0);
            tier = Math.Max(GearGrammar.MinTier, tier);
            var scale = host.Block == GearGrammar.SizeBlock.Worn ? host.Scale : 1f;
            var inset = anchor.Kind == GearGrammar.AnchorKind.Edge ? (p.Num("inset") ?? 0) * scale : 0;
            var window = WindowOf(call.Selector);
            var line = PlacementLine(host, anchor, inset, window);

            var pitch1 = p.Num("pitch1");
            var pitch = pitch1 is { } p1 ? TierQuality.Pitch(p1, tier, _cfg) * scale : 0;
            // W9 (request ARfix2-1 item 2; PGS D206: "a medial ridge is one keel"): a VARIANT may carry its own count, the
            // same exact echo a call's n is, so a variant that IS one line (medial) is one line wherever it is called,
            // and the call's own n, when written, still wins.
            var even = (p.Num("n") ?? NumOf(variantRow["n"], tier)) is { } nn ? (int)Math.Round(nn) : 0;
            if (even > 0 && _state.Halve.TryGetValue(runKey, out var halvings))
                for (var h = 0; h < halvings && even % 2 == 0 && even > 2; h++) even /= 2;
            var countLaw = p.Num("n1") is { } n1 ? TierQuality.Count((int)Math.Round(n1), tier, _cfg) : 0;
            // An explicit count is the caller's echo (a held rim's n rivets, an exact even step, spec 3.7.3 item 10) and
            // wins over the block's pitch law; a run is one rule, never two.
            if (even > 0) pitch = 0;
            var rule = pitch > 0 ? "pitch" : even > 0 ? "even" : countLaw > 0 ? "count" : "single";

            // A repeated point module whose law is a pitch (its worn block carries pitch1) meeting a line or a face on a
            // HELD host whose block carries none, with no count in the call: the run can only be one instance, where
            // spec 3.7.3 items 1 and 10 mean an even-step echo (a shield rim's kit rivets). Never silently one: a
            // notice names the missing held law, so the gap is a data row to add, not a sparse rim nobody notices.
            if (rule == "single" && traits.Form == InstanceForm.Point && host.Block == GearGrammar.SizeBlock.Held
                && anchor.Kind != GearGrammar.AnchorKind.Point && row.Worn?["pitch1"] is not null && block["pitch1"] is null)
                Notice($"[details] {host.Id}: {row.Id}@{full} has no held pitch law (params.held carries no pitch1) and its call gives no n; one instance is placed where an even-step echo is meant (spec 3.7.3 items 1 and 10)");

            // FW3a (the owner's answer "crest-ring-or-repeat", 2026-10-16): a POINT form of a line kind (a crest variant
            // whose row says "along": "repeat" - a finial, a point, a horn, a plume) bound along a whole CLOSED line
            // repeats at a spacing round it, like rivets, instead of one instance swept into a generic ring (FW1's
            // flag 1). Each copy is a point instance at its own slot, so it keeps its own template exactly; the spacing
            // is the rivets' density law, pitch1 / d(t) (TierQuality.Pitch), with pitch1 the block's repeatPitch1 copy
            // footprints (the copy's own extent along the line, CopyFoot): a higher tier sets the copies closer, never
            // bigger. The worn degrade ladder never thins a repeated run - its coarser-pitch step takes rivet rows only
            // (DegradeSteps, spec 3.7.7) - which is what the owner's rule 1 of 2026-10-16 asks of a silhouette ornament:
            // the copies are reported against budget.repeatCap, never dropped. A call's n is the caller's exact even echo
            // and wins, as it does for a rivet row; on a held host the held ladder halves that echo symmetrically like
            // any other (8 -> 4 -> 2). An open line, or a closed one windowed or cut open, keeps the form running along
            // it as before.
            if (traits.Form == InstanceForm.Line && anchor.Kind is not (GearGrammar.AnchorKind.Point or GearGrammar.AnchorKind.Face)
                && line.Closed && RepeatsAlong(variantRow))
            {
                var copySize = SizeOf(traits, p, scale, 0, variantRow, host.Tier);
                var foot = CopyFoot(variantRow, p, scale, copySize);
                var perFoot = p.Num(RepeatPitchKey) ?? 0;
                if (foot > 0 && (perFoot > 0 || even > 0))
                {
                    var repeatPitch = even > 0 ? 0 : TierQuality.Pitch(perFoot * foot, tier, _cfg);
                    EmitRun(call, row, variantRow, block, traits, emitter, anchor, full, line, p, runKey, depth, parentIndex,
                            LineRun(line, repeatPitch, even, 0, 0), even > 0 ? "even" : "pitch", repeatPitch, inset, tier, parentLods,
                            repeated: true);
                    return;
                }
                Notice($"[details] {host.Id}: {row.Id}/{call.Variant}@{full} repeats along a closed line but {(foot > 0 ? $"its params.{GearGrammar.SizeBlockWords[(int)host.Block]} block gives no {RepeatPitchKey}" : "its template has no extent along the line")}; it runs along the line instead (FW3a)");
            }

            // Line-form kinds over a face with a pitch or a count law echo as parallel lines along the face's v (flutes,
            // ribs, gores): each line is its own run of one instance, so the emitter draws along exactly that line.
            if (traits.Form == InstanceForm.Line && anchor.Kind == GearGrammar.AnchorKind.Face && rule != "single")
            {
                var lines = FaceEchoLines(host, line, pitch, even, countLaw);
                var echoSize = SizeOf(traits, p, scale, pitch, variantRow, host.Tier);
                for (var k = 0; k < lines.Count; k++)
                {
                    // An echo line through a keep-out is cut round it, as any line is (a flute stops at the glyph
                    // reserve and resumes past it); each piece keeps the line's echo index.
                    var pieces = Unkept(host, lines[k], Footprint(traits, echoSize), out var cutBy);
                    foreach (var reason in cutBy) CountSkip(reason);
                    for (var q = 0; q < pieces.Count; q++)
                        EmitRun(call, row, variantRow, block, traits, emitter, anchor, full, pieces[q], p,
                                cutBy.Count > 0 ? $"{runKey}#{k}.cut{q}" : $"{runKey}#{k}", depth,
                                parentIndex, [(pieces[q].Samples[pieces[q].Samples.Count / 2], k, (float)pitch)],
                                rule, pitch, inset, tier, parentLods, cutBy: cutBy);
                }
                return;
            }

            List<(AnchorSample At, int Index, float Spacing)> slots;
            Func<int, double, AnchorSample>? shift = null;
            if (anchor.Kind == GearGrammar.AnchorKind.Point)
            {
                slots = [(line.Samples[0], 0, 0f)];
                rule = "single";
            }
            else if (traits.Form != InstanceForm.Point)
            {
                // A line or region instance spans its whole (placed) line; its seat point is the line's middle. A
                // keep-out across the line CUTS it (spec 3.7.3 item 7, applied per piece: a roll along a cuirass's
                // upper edge keeps its two ends either side of the chest glyph reserve, a stitched seam its run below
                // and above it): each piece outside every keep-out is its own run, and each cut is counted once.
                if (anchor.Kind != GearGrammar.AnchorKind.Face && host.KeepOuts.Count > 0)
                {
                    var size0 = SizeOf(traits, p, scale, pitch, variantRow, host.Tier);
                    var pieces = Unkept(host, line, Footprint(traits, size0), out var cutBy);
                    if (cutBy.Count > 0)
                    {
                        foreach (var reason in cutBy) CountSkip(reason);
                        for (var k = 0; k < pieces.Count; k++)
                            EmitRun(call, row, variantRow, block, traits, emitter, anchor, full, pieces[k], p, $"{runKey}#cut{k}", depth,
                                    parentIndex, [(Middle(pieces[k]), k, 0f)], "span", pitch, inset, tier, parentLods, cutBy: cutBy);
                        return;
                    }
                }
                slots = [(Middle(line), 0, 0f)];
                rule = "span";
            }
            else if (anchor.Kind == GearGrammar.AnchorKind.Face)
                slots = FaceGrid(line, pitch, even, countLaw, out shift);
            else
                slots = LineRun(line, pitch, even, countLaw, p.Num("margin") is { } m ? m * scale : 0);

            EmitRun(call, row, variantRow, block, traits, emitter, anchor, full, line, p, runKey, depth, parentIndex, slots,
                    rule, pitch, inset, tier, parentLods, shift);
        }

        /// <summary>Jitter, keep-outs, sizes and ladders for one run's slots; then the emitter; then the children.</summary>
        private void EmitRun(DetailCall call, ModuleRow row, JsonObject variantRow, JsonObject block, KindTraits traits,
                             ModuleEmitter emitter, FieldAnchor bound, string full, FieldAnchor line, ParamView p, string runKey,
                             int depth, int parentIndex, List<(AnchorSample At, int Index, float Spacing)> slots,
                             string rule, double pitch, double inset, int densityTier, string? parentLods,
                             Func<int, double, AnchorSample>? shift = null, IReadOnlyList<string>? cutBy = null,
                             bool repeated = false)
        {
            var host = _host;
            var scale = host.Block == GearGrammar.SizeBlock.Worn ? host.Scale : 1f;
            var seedPiece = SeedPieceId(host.Id);
            var regular = row.Axes.Contains("precision") && rule is "pitch" or "even" or "count";
            var jitter = regular || traits.Organic ? TierQuality.Number("jitter", host.Tier, _cfg) : 0;
            var role = p.Word("role") ?? WordOf(variantRow["role"], host.Tier) ?? row.Role;

            var placed = new List<ModuleInstance>();
            var at = new List<AnchorSample>();
            var demote = _state.Demote.Contains(runKey);
            var halveLod0 = _state.HalveLod0.Contains(runKey);
            // Where a slot moves when it jitters: along the placed line by arc, or, over a face, along the face's chart
            // u by arc (the stagger's own direction, FaceGrid's shift). Points never move.
            // A closed line WRAPS (SampleAtArc reads its arc round the loop): slot 0 of a rim jittered backwards is just
            // before the start, never clamped onto it, so a ring's jitter is the same at every slot and a mirrored
            // twin's slot 0, jittered forwards, is its mirror.
            shift ??= line.Kind is GearGrammar.AnchorKind.Point or GearGrammar.AnchorKind.Face ? null
                    : (j, off) => SampleAtArc(line, line.Closed ? slots[j].At.Arc + (float)off
                                                                : Math.Clamp(slots[j].At.Arc + (float)off, 0, TotalArc(line)));
            for (var j = 0; j < slots.Count; j++)
            {
                var (s0, index, spacing) = slots[j];
                var s = s0;
                // The seed's i and the offset's sign are read through the mirror (MirrorSlot): a .L host's EDGE runs
                // reversed against its .R twin's mirror (every edge runs with its face on its left, and a reflection
                // turns that round), so its slot k draws the numbers of its twin's slot n-1-k, moved the opposite
                // way along its own line - the same place, mirrored (spec 3.7.3 item 4).
                var (seedIndex, sign) = MirrorSlot(host.Id, line, index, slots.Count);
                var seed = new StableSeed($"{seedPiece}:{call.Module}:{seedIndex}");
                var hPos = seed.Next();
                var hSize = seed.Next();
                if (jitter > 0 && spacing > 0 && shift is not null)
                {
                    // Regular modules jitter by the precision row only (Q5: T1 0.12 of the spacing, T4 none; a stud
                    // grid's stagger as much as a rivet row: Q5 is about the craft, not the anchor kind); organic ones
                    // add golden-ratio stepping. The seed's piece id is read without its side, so a mirrored copy
                    // stays the mirror of its twin.
                    var offset = (2 * hPos - 1) * jitter * spacing;
                    if (traits.Organic) offset += ((seedIndex * GoldenRatio) % 1.0 - 0.5) * jitter * spacing;
                    s = shift(j, sign * offset);
                }
                s = SeatSample(host.Seat, s);
                var size = SizeOf(traits, p, scale, pitch, variantRow, host.Tier);
                // W9 (request AR3-4): a worn call with no size of its own reads the block's HOST-RELATIVE size, a fraction of
                // the host's own girth at the seat (HostRadiusAt), the scale the held crests take through beadR. So every
                // worn crest call (the plate idiom's elbow and knee wings, toe points, gadlings, the great helm's horns) has
                // a size with no per-call number, the same at every tier (FW5's N20 shape ratio narrows its base from it).
                if (size <= 0 && p.Num(HostSizeKey) is { } ofHost && ofHost > 0 && HostRadiusAt(host, s) is { } radius)
                    size = (float)(ofHost * radius);
                if (jitter > 0 && (regular || traits.Organic)) size *= (float)(1 + (2 * hSize - 1) * jitter);

                // Keep-outs: skipped AND counted, never moved (spec 3.7.3 item 7). A point instance is tested at its
                // seat with its own radius; a line instance's footprint is its (already cut, PlaceRuns) line; an INK
                // region over a face is never skipped whole for a reserve inside it - its records are clipped round the
                // reserve instead (ClipInk), so a T4 field keeps its ornament everywhere but the glyph's own rectangle.
                var regionOverFace = traits.Form == InstanceForm.Region && line.Kind == GearGrammar.AnchorKind.Face;
                // FW3a: a repeated copy of a point form is a point instance, tested at its own seat like a rivet head
                // (a glyph reserve on a rim skips the copies inside it, the rest of the ring stays).
                var hit = regionOverFace ? null : KeepOutHit(host, traits.Form == InstanceForm.Point || repeated ? [s] : line.Samples,
                                                             Footprint(traits, size));
                if (hit is not null)
                {
                    CountSkip(hit);
                    continue;
                }

                var ladder = ResolveLadder(row, p, variantRow, size, host, demote);
                var lods = LodsOf(ladder, host.Block);
                // A geometry instance with no size (no size key in its call or its host's block: a crest with no
                // height, a worn setting with no R) would carry a level mask and draw nothing - an instance the
                // budget counts and the eye never sees. Said once, never silent (D21).
                if (size <= 0 && lods.Length > 0)
                    Notice($"[details] {host.Id}: {row.Id}/{call.Variant}@{full} is geometry ({lods}) but has no size: its call and its params.{GearGrammar.SizeBlockWords[(int)host.Block]} block give none of {string.Join(", ", traits.SizeKeys)}");
                if (halveLod0 && index % 2 == 1) lods = lods.Replace("0", "", StringComparison.Ordinal);
                // A child draws only where its parent does (spec 3.7.3 item 6: nothing floats on an absent module).
                if (parentLods is not null) lods = new string(lods.Where(parentLods.Contains).ToArray());
                // W9 (request FW6-2): the levels its records DRAW at ride the instance, read from the same resolved ladder
                // as its level mask, so the hand-over per level (DetailOut.InkAt) never paints a relief level over itself.
                placed.Add(new ModuleInstance(call.Module, call.Variant, host.Id, full, index, parentIndex, depth, s.P, s.N, s.T,
                                              size, role, ladder, lods, [], [])
                {
                    InkLods = InkLodsOf(ladder, host.Block), TintLods = TintLodsOf(ladder),
                });
                at.Add(s);
            }

            var record = new RunRecord(runKey, call.Module, call.Variant, full, depth, rule, pitch, inset, placed.Count,
                                       LadderText(row.Depth), role, call.FromTier);
            Runs.Add(new RunInfo
            {
                Record = record, Bound = bound, Row = row, Tier = densityTier,
                HasRelief = placed.Any(i => i.Ladder.Any(cell => cell.Contains(DepthWord(GearGrammar.Depth.Relief)))),
            });
            if (placed.Count == 0) return;
            Placed += placed.Count;
            // W9: a paint rung the ROW writes at a level with no surface chart (LOD1, LOD2; D168) promises what nothing
            // can draw there. That is a fact of the library, not of a placement, so it is refused where the library is
            // read (GearDetailsConfig's load error; the held file's two routed rows by ChartlessPaintRows), never said
            // once per host and call here.

            var input = new EmitInput(host, call, row, variantRow, p.Block, line, depth, _cfg, placed)
            {
                At = at, Pitch = pitch, Inset = inset, Repeated = repeated,
            };
            var emitted = emitter(input);
            if (emitted.Count != placed.Count)
                throw new InvalidOperationException($"the {row.Id} emitter returned {emitted.Count} instances for {placed.Count} placed (an emitter never adds or drops one, spec 3.7.5)");

            // Geometry that drew nothing, by cause, counted per run: said once after the loop (D21, T54).
            var unridden = new List<string>();
            var undrawn = 0;
            for (var k = 0; k < emitted.Count; k++)
            {
                var inst = emitted[k];
                var was = placed[k];
                if (inst.Index != was.Index || inst.P != was.P || inst.Lods != was.Lods || inst.Parent != was.Parent)
                    throw new InvalidOperationException($"the {row.Id} emitter moved or re-masked instance {was.Index} (placement is the shared grammar's, spec 3.7.5)");
                // Every part is meshed at some of the instance's levels and, together, the parts cover all of them
                // (D175): an emitter may draw a level-specific form (an edge profile's far-level tabs), never a level
                // the ladder does not name, never leave a named level empty.
                if (inst.Parts.Count > 0)
                {
                    var union = new HashSet<char>();
                    foreach (var part in inst.Parts)
                    {
                        var mask = part["lods"]?.GetValue<string>() ?? "";
                        if (mask.Length == 0 || mask.Any(ch => !inst.Lods.Contains(ch)))
                            throw new InvalidOperationException($"the {row.Id} emitter wrote a part masked '{mask}' outside the instance's level mask '{inst.Lods}' (D175)");
                        union.UnionWith(mask);
                    }
                    if (union.Count != inst.Lods.Length)
                        throw new InvalidOperationException($"the {row.Id} emitter's parts cover '{new string(union.OrderBy(GearGrammar.MaskLetters.IndexOf).ToArray())}' of the instance's level mask '{inst.Lods}' (D175)");
                }
                else if (inst.Lods.Length > 0)
                {
                    // A level mask and no part: geometry the ladder names that nobody will see. Its two causes are a
                    // host that rides no joint where the instance sits (PlacedForm.Rides is init-only and defaults to
                    // empty, so a publisher that forgets it would lose every RELIEF and SIL detail on the host) and a
                    // variant row that draws nothing here (a revolve or profile of fewer than two keys, a template
                    // with no parts, a run of no width). Either is SAID, once per run with its count, and the mask is
                    // cleared, so the budget never counts vertices nobody meshes and a child never floats on it. A
                    // geometry instance with no size was said already where it was placed.
                    if (RidesFor(host, at[k]) is null)
                    {
                        if (!unridden.Contains(at[k].Part)) unridden.Add(at[k].Part);
                    }
                    else if (was.Size > 0) undrawn++;
                    inst = inst with { Lods = "" };
                }
                // A value-only kind (its row's role is an ink role: engraving, inlay, stitching) called in a SURFACE
                // role. FW1 (request F2b-3): a FIXED surface role (thread, fur_dark, fur_light: material-palette.json
                // `fixed`) rides the record itself (InkRegion.Surface), so edge.leather's T3 contrast stitching draws in
                // the thread swatch where the dash is on, over the stitch holes' ink.dark; nothing is lost and nothing is
                // said. Any other surface role (a material's, body, trim, leather) has no swatch a record can carry, so
                // its records keep their ink role and the swap is said once per host, module and role, never silent.
                if (GearGrammar.IndexOf(GearGrammar.InkRoles, row.Role) >= 0 && GearGrammar.IndexOf(GearGrammar.InkRoles, inst.Role) < 0
                    && inst.Ink.FirstOrDefault(r => r.Role != inst.Role && r.Surface != inst.Role) is { } swapped)
                    Notice($"[details] {host.Id}: {row.Id} is called in the surface role '{inst.Role}', but an INK record carries value only and a fixed swatch ({string.Join(", ", MaterialPaletteConfig.FixedRoles)}) at most (spec 3.7.4, D176): it draws in '{swapped.Role}' and the role's hue is not drawn");
                var ink = ClipInk(CheckInk(inst, full), line.Samples.Count > 0 ? line.Samples[0].Part : "", cutBy);
                var idx = Instances.Count;
                // The checked and clipped records replace the emitter's whenever they differ in any record, not only in
                // number: a record clipped to the one rectangle below a reserve is as many records as before. W9
                // (rv-S2.W9 finding 1): they are then split by what reads them. Drawn at a chart level (InkLods names one,
                // or null: built before W9) they are Ink; baked at a tint level they are Tint; a record no chart level
                // draws never enters Ink, so no union of Ink can paint it over its own relief.
                IReadOnlyList<InkRegion> drawn = inst.InkLods is "" ? [] : ink;
                IReadOnlyList<InkRegion> baked = inst.TintLods.Length > 0 ? ink : [];
                Instances.Add(drawn.SequenceEqual(inst.Ink) && baked.Count == 0 ? inst : inst with { Ink = drawn, Tint = baked });
                AddVerts(row, inst);
                // Children (spec 3.7.3 item 6): bound per parent instance, on what THAT instance published, by the same
                // grammar; a child of a parent drawing nothing at a level draws nothing there (their masks intersect).
                for (var ci = 0; ci < call.Children.Count; ci++)
                    Bind(call.Children[ci], $"{runKey}/{k}.{ci}", depth + 1, idx, inst.Published, isChild: true, parentLods: inst.Lods);
            }
            if (unridden.Count > 0)
                Notice($"[details] {host.Id}: {row.Id}/{call.Variant}@{full} is geometry but rides no joint on part {string.Join(", ", unridden)} (PlacedForm.Rides has no span there; spec 5.2: every DETAIL part rides a joint); those instances draw nothing");
            if (undrawn > 0)
                Notice($"[details] {host.Id}: {row.Id}/{call.Variant}@{full} is geometry but its emitter drew no part for {undrawn} of {placed.Count} instance(s) (its variant row draws no geometry here); they draw nothing");
        }

        /// <summary>Counts one keep-out skip (or cut) under its reason, in first-skip order.</summary>
        private void CountSkip(string reason)
        {
            Skipped++;
            var j = SkippedByReason.FindIndex(x => x.Reason == reason);
            if (j < 0) SkippedByReason.Add((reason, 1));
            else SkippedByReason[j] = (reason, SkippedByReason[j].Count + 1);
        }

        /// <summary>
        /// The INK records of one instance with every keep-out of their part cut out of them (spec 3.7.9.2 C3: no
        /// ornament over a glyph reserve but a T2 border): a record overlapping a keep-out's chart rectangle becomes the
        /// up to four rectangles round it (left and right full height, below and above between them), and the cut is
        /// counted; a record the keep-out covers whole leaves nothing, counted the same. The T2 border (<see cref="IsT2Border"/>)
        /// is the one record allowed through. The keep-out is moved by whole turns into the record's own u frame.
        /// <paramref name="cutBy"/> names the keep-outs that already cut the run's line (counted there).
        /// </summary>
        private List<InkRegion> ClipInk(List<InkRegion> records, string part, IReadOnlyList<string>? cutBy)
        {
            var host = _host;
            if (host.KeepOuts.Count == 0 || records.Count == 0) return records;
            var chart = ChartFor(host, part);
            if (chart is null || chart.TurnTiles <= 0) return records;
            var output = records;
            var turn = chart.TurnTiles;
            foreach (var k in host.KeepOuts)
            {
                if (k.Part != "*" && !string.Equals(k.Part, part, StringComparison.Ordinal)) continue;
                var width = (k.Theta1 - k.Theta0) / 360.0 * turn;
                var cut = false;
                // The keep-out at every whole-turn shift that can meet a record (a record may run past one turn's end,
                // and a full-turn record meets a reserve that straddles theta 0 at both of its ends).
                for (var m = -1; m <= 2; m++)
                {
                    var ku0 = k.Theta0 / 360.0 * turn + m * turn;
                    var next = new List<InkRegion>(output.Count);
                    foreach (var r in output)
                    {
                        if (IsT2Border(r))
                        {
                            next.Add(r);
                            continue;
                        }
                        var (hu0, hu1) = (Math.Max(r.U0, ku0), Math.Min(r.U1, ku0 + width));
                        var (hv0, hv1) = (Math.Max(r.V0, k.S0 * chart.LengthTiles), Math.Min(r.V1, k.S1 * chart.LengthTiles));
                        if (!(hu1 - hu0 > 1e-6) || !(hv1 - hv0 > 1e-6))
                        {
                            next.Add(r);
                            continue;
                        }
                        cut = true;
                        void Piece(double u0, double u1, double v0, double v1)
                        {
                            if (u1 - u0 > 1e-6 && v1 - v0 > 1e-6)
                                next.Add(r with { U0 = (float)u0, U1 = (float)u1, V0 = (float)v0, V1 = (float)v1 });
                        }
                        Piece(r.U0, hu0, r.V0, r.V1);
                        Piece(hu1, r.U1, r.V0, r.V1);
                        Piece(hu0, hu1, r.V0, hv0);
                        Piece(hu0, hu1, hv1, r.V1);
                    }
                    output = next;
                }
                // One crossing, one count: a piece of a line the keep-out already CUT (PlaceRuns, Unkept) ends at the
                // reserve's edge, and its record's half-width pad trimmed off here is the same cut, not a second one.
                if (cut && (cutBy is null || !cutBy.Contains(k.Reason))) CountSkip(k.Reason);
            }
            return output;
        }

        /// <summary>Drops (with a notice) INK records the look table cannot carry, and gates the players-only role.</summary>
        private List<InkRegion> CheckInk(ModuleInstance inst, string full)
        {
            var host = _host;
            var kept = new List<InkRegion>(inst.Ink.Count);
            foreach (var r in inst.Ink)
            {
                if (float.IsNaN(r.U0) || float.IsNaN(r.V0))
                {
                    Notice($"[details] {host.Id}: {inst.Module}@{full} draws INK on a part with no chart (PlacedForm.Charts); the record is not emitted");
                    continue;
                }
                if (!(r.U1 > r.U0) || !(r.V1 > r.V0))
                {
                    // A record with no extent paints nothing: a point call with no radius, a line with no width.
                    Notice($"[details] {host.Id}: {inst.Module}@{full} draws an INK {r.Kind} with no extent (u {r.U0}..{r.U1}, v {r.V0}..{r.V1}); the record is not emitted");
                    continue;
                }
                if (GearGrammar.IndexOf(GearGrammar.InkRoles, r.Role) < 0)
                {
                    Notice($"[details] {host.Id}: {inst.Module}@{full} asks for INK role '{r.Role}', which is no ink role (spec 3.7.4: INK carries value only); the record is not emitted");
                    continue;
                }
                if (GearGrammar.IndexOf(GearGrammar.InkRegionKinds, r.Kind) < 0 || InkRegions.PatternCode(r.PatternOrMotif) < 0)
                {
                    Notice($"[details] {host.Id}: {inst.Module}@{full} draws '{r.Kind}' with '{r.PatternOrMotif}', which the region table cannot encode (D176); the record is not emitted");
                    continue;
                }
                // ink.bright is the players' and T4's only (C6, tiers.inkBright): an absence elsewhere, never a stand-in.
                if (GearGrammar.IndexOf(GearGrammar.PlayerOnlyInkRoles, r.Role) >= 0
                    && (!host.Player || !TierQuality.On("inkBright", host.Tier, _cfg))) continue;
                kept.Add(r);
            }
            return kept;
        }

        private void AddVerts(ModuleRow row, ModuleInstance inst)
        {
            // Estimated vertices per level (spec 3.7.5's budget column; F2b re-measures): a DETAIL instance costs its
            // row's per-instance LOD0 number at LOD0 and at the detail levels (DETAIL meshes are emitted at their own
            // ring density, spec 3.7.2, not the lattice's), and its LOD1/LOD2 numbers there.
            var b = row.Budget;
            var u = Math.Max(1, inst.Units);
            // FW1 (JF's flag 8): a HELD host counts by the row's held numbers (budget.held: V, LOD0, LOD1, LOD2, measured on
            // held hosts), since a held instance meshes another count than a worn one (JF: up to five times apart); a
            // module with no held row (an extension's, worn-only) keeps the worn numbers it always had.
            if (_host.Block == GearGrammar.SizeBlock.Held && b.Held is { } hb)
            {
                if (inst.Lods.Contains('h')) _verts[0] += hb.Lod0 * u;
                if (inst.Lods.Contains('v')) _verts[1] += hb.V * u;
                if (inst.Lods.Contains('0')) _verts[2] += hb.Lod0 * u;
                if (inst.Lods.Contains('1')) _verts[3] += hb.Lod1 * u;
                if (inst.Lods.Contains('2')) _verts[4] += hb.Lod2 * u;
                return;
            }
            if (inst.Lods.Contains('h')) _verts[0] += b.Lod0 * u;
            if (inst.Lods.Contains('v')) _verts[1] += b.Lod0 * u;
            if (inst.Lods.Contains('0')) _verts[2] += b.Lod0 * u;
            if (inst.Lods.Contains('1')) _verts[3] += b.Lod1 * u;
            if (inst.Lods.Contains('2')) _verts[4] += b.Lod2 * u;
        }

        /// <summary>A miss: one notice, and the marked module (magenta, the MISS swatch) where the call would have sat.</summary>
        private void Marked(PlacedForm host, IReadOnlyList<FieldAnchor> anchors, DetailCall call, string key, int depth,
                            int parentIndex, string why)
        {
            var anchor = anchors.FirstOrDefault(a => a.Samples.Count > 0);
            var s = anchor is null ? default : SeatSample(host.Seat, anchor.Samples[0]);
            var rides = anchor is null ? null : RidesFor(host, s);
            // The marked bead is a DETAIL part like any other and rides a joint; where the host knows none (or has no
            // anchor to sit the bead on) the one notice says so too, and the instance carries no level mask: the miss
            // is never quieter than the call it marks.
            var where = anchor is null ? "; the host publishes no anchor to sit the marked module on"
                      : rides is null ? $"; the host rides no joint on part {s.Part}, so not even the marked module draws" : "";
            Notice($"[details] {host.Id}: {call.Module}/{call.Variant}@{call.Selector}: {why}; drawn as the marked module (D21){where}");
            if (anchor is null) return;
            var lods = rides is null ? "" : host.Block == GearGrammar.SizeBlock.Worn ? "hv012" : "v012";
            var r = MarkedRadius * (host.Block == GearGrammar.SizeBlock.Worn ? host.Scale : 1f);
            var parts = new List<JsonObject>();
            if (rides is not null)
                parts.Add(Finish(new JsonObject
                {
                    ["kind"] = "blob", ["center"] = V3(s.P), ["radii"] = new JsonArray(R6(r), R6(r), R6(r)), ["e"] = 2.0,
                }, $"{host.Id}.miss.{key.Replace('@', '.')}", rides, MissSwatch, lods));
            var none = new IReadOnlyList<string>[] { [GearGrammar.DepthNone], [GearGrammar.DepthNone], [GearGrammar.DepthNone], [GearGrammar.DepthNone], [GearGrammar.DepthNone] };
            Instances.Add(new ModuleInstance(call.Module, call.Variant, host.Id, FullName(anchor), 0, parentIndex, depth, s.P, s.N, s.T,
                                             r, MissSwatch, none, lods, parts, []));
            Runs.Add(new RunInfo
            {
                Record = new RunRecord(key, call.Module, call.Variant, FullName(anchor), depth, "miss", 0, 0, 1, "", MissSwatch, call.FromTier),
                Bound = anchor, Row = null!, Tier = host.Tier, HasRelief = false,
            });
        }
    }

    /// <summary>
    /// The extent the keep-out test grows a reserve by for one instance (its footprint's full width; KeepOutHit halves
    /// it): a point kind's head is twice its radius where its size IS a radius (<see cref="KindTraits.SizeIsRadius"/>), a
    /// line's its width or height, and an INK region's nothing - its records are clipped round the reserve to the
    /// rectangle instead (ClipInk). ONE rule for the cut of a line (Unkept), the skip of an instance and the bisection
    /// of a cut's end, so a piece cut to the reserve's edge is never then skipped whole for touching it.
    /// </summary>
    private static float Footprint(KindTraits traits, float size)
        => traits.Form == InstanceForm.Region ? 0f : traits.SizeIsRadius ? 2 * size : size;

    /// <summary>The marked module's radius in host units (a visible magenta bead; D21's MISS swatch, never a shape).</summary>
    private const float MarkedRadius = 0.010f;

    /// <summary>The MISS swatch every people miss draws in (PieceBuilder.MissSwatch).</summary>
    private const string MissSwatch = PieceBuilder.MissSwatch;

    private const double GoldenRatio = 0.6180339887498949;

    /// <summary>The piece id a jitter seed reads: the host id without a trailing side segment, so a mirrored .L copy
    /// draws the very numbers of its .R twin (at the mirrored slot, <see cref="MirrorSlot"/>) and stays its mirror
    /// (spec 3.7.3 item 4).</summary>
    public static string SeedPieceId(string hostId)
        => hostId.EndsWith(".L", StringComparison.Ordinal) || hostId.EndsWith(".R", StringComparison.Ordinal) ? hostId[..^2] : hostId;

    /// <summary>
    /// The jitter seed's slot index and the sign its offset is applied with (F2b; spec 3.7.3 items 4 and 8), so that a
    /// .L host built on its own draws the exact mirror of its .R twin.
    ///
    /// WHY ONLY EDGES, AND ONLY ON .L. A reflection reverses orientation, and every EDGE runs with its face on its left
    /// (<see cref="AnchorSample"/>), so the .L edge runs AGAINST the mirror of its .R twin: its slot k is the mirror of
    /// the twin's slot n-1-k on an open edge (pitched and even runs are centred, so the slot sets coincide) and of slot
    /// (n-k) mod n round a closed one (both start at the grid's first column, <see cref="Boundary"/>). So the .L slot
    /// reads that twin slot's seed and moves the opposite way along its own line, which is the same way in the mirror.
    /// Lines, loops and paths run in their canonical (s, theta) order, which the mirror keeps wherever theta is mirrored
    /// for .L (the limbs, spec 3.8.1), and a face grid is indexed in that order too, so their slots need nothing. The
    /// contract that holds everywhere, torso pieces included, is the piece system's own: a .L piece is the CBS mirror
    /// of its .R piece (spec 3.8, "authored for the right side and mirrored to .L"), its DETAIL parts with it, so the
    /// builder is run once per mirrored pair; this rule keeps a .L host built separately honest where it can be.
    /// </summary>
    public static (int SeedIndex, int Sign) MirrorSlot(string hostId, FieldAnchor line, int index, int count)
    {
        if (!hostId.EndsWith(".L", StringComparison.Ordinal) || line.Kind != GearGrammar.AnchorKind.Edge || count < 1) return (index, 1);
        return (line.Closed ? (count - index) % count : count - 1 - index, -1);
    }

    /// <summary>
    /// The one INK record a glyph reserve lets through (spec 3.7.9.2 C3: "INK there is limited to a T2 border"): the T2
    /// rung of the ornament ladder exactly (Q6: a <c>line</c> border in <c>ink.mid</c>), never any border in the line
    /// motif - a roll's <c>ink.edge</c> line or a T4 engraved border in <c>ink.bright</c> stays out of the reserve, so the
    /// glyph is the clearest thing in its area. Spelled through the vocabularies (T92: no variant word is code).
    /// </summary>
    private static bool IsT2Border(InkRegion r)
        => r.Kind == Region(0) && r.PatternOrMotif == MotifLine && r.Role == T2BorderRole;

    /// <summary>The ink role of the T2 border (spec 3.7.8 Q6: <c>ink.mid</c>, the second of the closed ink roles).</summary>
    private static readonly string T2BorderRole = GearGrammar.InkRoles[1];

    // ---- selectors -------------------------------------------------------------------------------------------

    /// <summary>The full selector of an anchor: its kind word and its name (<c>edge.lower.2</c>).</summary>
    public static string FullName(FieldAnchor a) => $"{GearGrammar.Word(a.Kind)}.{a.Name}";

    /// <summary>An EDGE's class: the one it carries, else its name's first segment.</summary>
    public static string EdgeClassOf(FieldAnchor a)
        => a.EdgeClass ?? (a.Name.IndexOf('.') is var i and >= 0 ? a.Name[..i] : a.Name);

    /// <summary>
    /// Binds a selector (spec 3.7.3's grammar, validated by the one <see cref="SelectorParser"/>) to a host's anchors.
    /// The match rule (F2b): the kind words agree; then the selector's dotted name, token by token, against the anchor's
    /// (<c>*</c> matches any one token, <c>last</c> the highest index among the anchors that share the tokens before it),
    /// and any tokens the anchor has beyond the selector's must be indices or sides (<c>edge.lower</c> binds
    /// <c>lower.0</c>, <c>lower.1</c>; <c>point.end</c> binds <c>end.2.L</c>; <c>edge.rim</c> binds <c>rim</c> but not
    /// <c>rim.inner</c>, a separate edge). An unparsable selector, or an EDGE selector naming no edge class, is an
    /// error (a selector that names nothing ANY publisher could publish, T54); a valid one matching nothing on this host
    /// is an absence.
    /// </summary>
    public static (bool Ok, IReadOnlyList<FieldAnchor> Matched, string? Error) Match(string selector, IReadOnlyList<FieldAnchor> anchors)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(anchors);
        if (SelectorParser.ParseAt(selector, out var error) is null)
            return (false, [], $"selector '{selector}' does not parse ({error})");
        var head = selector.IndexOf('[') is var b and >= 0 ? selector[..b] : selector;
        var tokens = head.Split('.');
        var kind = GearGrammar.AnchorOf(tokens[0]);
        if (kind is null || tokens.Length < 2)
            return (false, [], $"selector '{selector}' names no anchor kind (spec 3.7.3)");
        var want = tokens[1..];
        if (kind == GearGrammar.AnchorKind.Edge && GearGrammar.IndexOf(GearGrammar.EdgeClasses, want[0]) < 0)
            return (false, [], $"selector '{selector}' names no edge class (spec 3.8.4: {string.Join(", ", GearGrammar.EdgeClasses)})");

        var sameKind = anchors.Where(a => a.Kind == kind).ToList();
        var matched = new List<FieldAnchor>();
        foreach (var a in sameKind)
        {
            var have = a.Name.Split('.');
            if (have.Length < want.Length) continue;
            var ok = true;
            for (var i = 0; i < want.Length && ok; i++)
            {
                if (want[i] == "*") continue;
                if (want[i] == "last")
                {
                    ok = int.TryParse(have[i], NumberStyles.None, CultureInfo.InvariantCulture, out var idx)
                         && idx == LastIndex(sameKind, have, i);
                    continue;
                }
                ok = string.Equals(want[i], have[i], StringComparison.Ordinal);
            }
            for (var i = want.Length; i < have.Length && ok; i++)
                ok = IsIndexOrSide(have[i]);
            if (ok) matched.Add(a);
        }
        return (true, matched, null);
    }

    private static bool IsIndexOrSide(string token)
        => token is "L" or "R" || (token.Length > 0 && token.All(char.IsAsciiDigit));

    private static int LastIndex(List<FieldAnchor> anchors, string[] like, int position)
    {
        var best = -1;
        foreach (var a in anchors)
        {
            var t = a.Name.Split('.');
            if (t.Length <= position) continue;
            var same = true;
            for (var i = 0; i < position && same; i++) same = t[i] == like[i];
            if (same && int.TryParse(t[position], NumberStyles.None, CultureInfo.InvariantCulture, out var v)) best = Math.Max(best, v);
        }
        return best;
    }

    /// <summary>A selector's chart window as fractions (u along a line or a face's columns, v a face's rows), or null.</summary>
    private static (double U0, double U1, double V0, double V1)? WindowOf(string selector)
    {
        if (selector.Length == 0 || selector.IndexOf('[') < 0) return null;
        return SelectorParser.ParseAt(selector, out _)?.Window;
    }

    // ---- placement --------------------------------------------------------------------------------------------

    /// <summary>
    /// The placement line of a bound anchor (spec 3.7.3 items 3 and 5): its window applied, an EDGE moved <c>inset</c>
    /// onto its face (against the outward direction T x N), and every sample seated on the outermost present surface.
    /// </summary>
    private static FieldAnchor PlacementLine(PlacedForm host, FieldAnchor a, double inset, (double U0, double U1, double V0, double V1)? window)
    {
        var samples = a.Samples.ToList();
        var columns = a.Columns;
        if (window is { } w && a.Kind != GearGrammar.AnchorKind.Point)
        {
            if (a.Kind == GearGrammar.AnchorKind.Face && columns > 0)
                (samples, columns) = FaceWindow(samples, columns, w);
            else
                samples = LineWindow(a, w.U0, w.U1);
        }
        var seated = new List<AnchorSample>(samples.Count);
        foreach (var s0 in samples)
        {
            var s = s0;
            if (inset != 0)
            {
                var o = Outward(s);
                s = s with { P = s.P - o * (float)inset };
            }
            seated.Add(SeatSample(host.Seat, s));
        }
        return a with { Samples = Rearc(seated), Columns = columns, Closed = a.Closed && window is null };
    }

    /// <summary>An EDGE sample's outward in-surface direction, T x N (the face is on the edge's left, seen from outside).</summary>
    public static Vector3 Outward(AnchorSample s) => Unit(s.T.Cross(s.N), PerpendicularTo(s.N));

    /// <summary>
    /// Seats one sample on the outermost present surface (spec 3.7.3 item 5, D170): moved along the surface's own normal
    /// until its signed distance is 0 (a few Newton steps on a distance field), its normal the surface's, its running
    /// direction re-squared to it. Every RELIEF and SIL instance stands on what it seats on: standoff at least 0, gap at
    /// most 0.002 (T45's relief-seat half).
    /// </summary>
    public static AnchorSample SeatSample(ISeatSurface seat, AnchorSample s)
    {
        var p = s.P;
        for (var i = 0; i < SeatSteps; i++)
        {
            var d = seat.Distance(p);
            if (Math.Abs(d) < 1e-7f) break;
            p -= seat.Normal(p) * d;
        }
        var n = Unit(seat.Normal(p), s.N);
        var t = Unit(s.T - n * s.T.Dot(n), PerpendicularTo(n));
        return s with { P = p, N = n, T = t };
    }

    private const int SeatSteps = 6;

    /// <summary>
    /// The T45 relief-seat check (spec 3.8.5 C-5's rule for details, D118): every instance that is geometry at some
    /// level stands on its seat with standoff at least 0 and a gap of at most <paramref name="maxGap"/> (0.002 plan).
    /// Returns one line per failing instance, so a test prints them. Public so the armor and held tracks run the same
    /// check on their own hosts (T45's shipped half).
    /// </summary>
    public static IReadOnlyList<string> SeatProblems(DetailOut o, ISeatSurface seat, float maxGap = 0.002f)
    {
        var problems = new List<string>();
        foreach (var i in o.Instances)
        {
            if (i.Lods.Length == 0 || i.Role == MissSwatch) continue;
            var d = seat.Distance(i.P);
            if (d < -maxGap || d > maxGap)
                problems.Add($"{i.Module}@{i.Anchor}#{i.Index}: base {d:0.0000} off its seat (allowed 0..{maxGap})");
        }
        return problems;
    }

    /// <summary>Points along a line (spec 3.7.3 items 1-2): pitched (count floor((L - 2m)/p) + 1 at exactly the pitch,
    /// centred with equal margins; a closed loop takes round(L/p) at L/n), an even step of n, or the count law's n.</summary>
    private static List<(AnchorSample, int, float)> LineRun(FieldAnchor line, double pitch, int even, int countLaw, double margin)
    {
        var L = TotalArc(line);
        var slots = new List<(AnchorSample, int, float)>();
        if (pitch > 0)
        {
            if (line.Closed)
            {
                var n = Math.Max(1, (int)Math.Round(L / pitch));
                var step = L / n;
                for (var k = 0; k < n; k++) slots.Add((SampleAtArc(line, (float)(k * step)), k, (float)step));
            }
            else
            {
                var usable = L - 2 * margin;
                var n = usable < 0 ? 1 : (int)Math.Floor(usable / pitch + 1e-6) + 1;
                var span = (n - 1) * pitch;
                var start = (L - span) / 2;
                for (var k = 0; k < n; k++) slots.Add((SampleAtArc(line, (float)(start + k * pitch)), k, (float)pitch));
            }
            return slots;
        }
        var count = even > 0 ? even : countLaw;
        if (count > 0)
        {
            var step = L / count;
            for (var k = 0; k < count; k++)
                slots.Add((SampleAtArc(line, (float)(line.Closed ? k * step : (k + 0.5) * step)), k, (float)step));
            return slots;
        }
        slots.Add((Middle(line), 0, 0f));
        return slots;
    }

    /// <summary>Points over a face (spec 3.7.5: a staggered grid): rows at the pitch along v, centred; the even rows
    /// at the pitch along u, centred (floor(Lu / p) + 1 of them); the odd rows half a pitch over, BETWEEN the even rows'
    /// points (one fewer), so the grid is a true stagger and mirror-symmetric about the face's middle. An even step or
    /// the count law places that many along the centre row. <paramref name="shift"/> moves slot j by an arc along the
    /// face's u from its own place (the precision jitter's direction over a face: along the stagger's rows, re-sampled
    /// on the face so its canonical (s, theta) and normal stay true).</summary>
    private static List<(AnchorSample, int, float)> FaceGrid(FieldAnchor face, double pitch, int even, int countLaw,
                                                             out Func<int, double, AnchorSample>? shift)
    {
        var slots = new List<(AnchorSample, int, float)>();
        shift = null;
        var cols = Math.Max(1, face.Columns);
        var rows = face.Samples.Count / cols;
        if (rows < 1) return slots;
        var uv = new List<(double U, double V)>();   // per slot: its arc along u, its fraction along v
        var colArc = CumulativeArc(Enumerable.Range(0, cols).Select(c => face.Samples[(rows / 2) * cols + c].P).ToList());
        var rowArc = CumulativeArc(Enumerable.Range(0, rows).Select(r => face.Samples[r * cols + cols / 2].P).ToList());
        var Lu = colArc[^1];
        var Lv = rowArc[^1];
        if (pitch > 0)
        {
            var nv = (int)Math.Floor(Lv / pitch + 1e-6) + 1;
            var v0 = (Lv - (nv - 1) * pitch) / 2;
            var nuEven = (int)Math.Floor(Lu / pitch + 1e-6) + 1;
            var u0 = (Lu - (nuEven - 1) * pitch) / 2;
            var index = 0;
            for (var r = 0; r < nv; r++)
            {
                var odd = r % 2 == 1;
                var nu = odd ? nuEven - 1 : nuEven;
                var first = odd ? u0 + pitch / 2 : u0;
                for (var c = 0; c < nu; c++)
                {
                    var (u, fv) = (first + c * pitch, FractionAt(rowArc, v0 + r * pitch));
                    slots.Add((FaceAt(face, FractionAt(colArc, u), fv), index++, (float)pitch));
                    uv.Add((u, fv));
                }
            }
        }
        else
        {
            var count = even > 0 ? even : countLaw;
            if (count > 0)
                for (var k = 0; k < count; k++)
                {
                    slots.Add((FaceAt(face, (k + 0.5) / count, 0.5), k, (float)(Lu / count)));
                    uv.Add((ArcAtFraction(colArc, (k + 0.5) / count), 0.5));
                }
            else
            {
                slots.Add((FaceAt(face, 0.5, 0.5), 0, 0f));
                uv.Add((ArcAtFraction(colArc, 0.5), 0.5));
            }
        }
        shift = (j, off) => FaceAt(face, FractionAt(colArc, Math.Clamp(uv[j].U + off, 0, Lu)), uv[j].V);
        return slots;
    }

    /// <summary>The arc at a fraction (0..1 over the table's samples) of a cumulative-arc table: FractionAt's inverse.</summary>
    private static double ArcAtFraction(float[] arc, double f)
    {
        if (arc.Length < 2) return 0;
        var x = Math.Clamp(f, 0, 1) * (arc.Length - 1);
        var i = Math.Min((int)Math.Floor(x), arc.Length - 2);
        return arc[i] + (arc[i + 1] - arc[i]) * (x - i);
    }

    /// <summary>Echo lines over a face (a line kind with a pitch or a count law): parallel lines along v at the pitch
    /// across u (centred), or n at (k + 0.5)/n; each a PATH the emitter draws along.</summary>
    private static List<FieldAnchor> FaceEchoLines(PlacedForm host, FieldAnchor face, double pitch, int even, int countLaw)
    {
        var lines = new List<FieldAnchor>();
        var cols = Math.Max(1, face.Columns);
        var rows = face.Samples.Count / cols;
        if (rows < 2) return lines;
        var colArc = CumulativeArc(Enumerable.Range(0, cols).Select(c => face.Samples[(rows / 2) * cols + c].P).ToList());
        var Lu = colArc[^1];
        var fractions = new List<double>();
        if (pitch > 0)
        {
            var n = (int)Math.Floor(Lu / pitch + 1e-6) + 1;
            var u0 = (Lu - (n - 1) * pitch) / 2;
            for (var k = 0; k < n; k++) fractions.Add(FractionAt(colArc, u0 + k * pitch));
        }
        else
        {
            var n = even > 0 ? even : countLaw;
            for (var k = 0; k < n; k++) fractions.Add((k + 0.5) / n);
        }
        for (var k = 0; k < fractions.Count; k++)
        {
            var samples = new List<AnchorSample>(rows);
            for (var r = 0; r < rows; r++)
            {
                var s = FaceAt(face, fractions[k], rows == 1 ? 0 : (double)r / (rows - 1));
                var along = r + 1 < rows ? FaceAt(face, fractions[k], (double)(r + 1) / (rows - 1)).P - s.P
                                         : s.P - FaceAt(face, fractions[k], (double)(r - 1) / (rows - 1)).P;
                samples.Add(SeatSample(host.Seat, s with { T = Unit(along, s.T) }));
            }
            lines.Add(new FieldAnchor(GearGrammar.AnchorKind.Path, $"{face.Name}.{k}", null, false, 0, Rearc(samples)));
        }
        return lines;
    }

    private static float[] CumulativeArc(IReadOnlyList<Vector3> pts)
    {
        var a = new float[pts.Count];
        for (var i = 1; i < pts.Count; i++) a[i] = a[i - 1] + (pts[i] - pts[i - 1]).Length();
        return a;
    }

    /// <summary>The fraction (0..1 over the table's samples) at an arc length, by linear inversion of the table.</summary>
    private static double FractionAt(float[] arc, double at)
    {
        if (arc.Length < 2) return 0.5;
        if (at <= 0) return 0;
        if (at >= arc[^1]) return 1;
        for (var i = 1; i < arc.Length; i++)
            if (at <= arc[i])
            {
                var seg = arc[i] - arc[i - 1];
                var f = seg > 0 ? (at - arc[i - 1]) / seg : 0;
                return (i - 1 + f) / (arc.Length - 1);
            }
        return 1;
    }

    /// <summary>A face sample at fractional (u, v) over its grid (bilinear; theta unwrapped across the cell).</summary>
    private static AnchorSample FaceAt(FieldAnchor face, double u, double v)
    {
        var cols = Math.Max(1, face.Columns);
        var rows = face.Samples.Count / cols;
        var fu = Math.Clamp(u, 0, 1) * (cols - 1);
        var fv = Math.Clamp(v, 0, 1) * (rows - 1);
        var c0 = Math.Min((int)Math.Floor(fu), Math.Max(0, cols - 2));
        var r0 = Math.Min((int)Math.Floor(fv), Math.Max(0, rows - 2));
        var c1 = Math.Min(c0 + 1, cols - 1);
        var r1 = Math.Min(r0 + 1, rows - 1);
        var tu = (float)(fu - c0);
        var tv = (float)(fv - r0);
        var a = face.Samples[r0 * cols + c0];
        var b = face.Samples[r0 * cols + c1];
        var c = face.Samples[r1 * cols + c0];
        var d = face.Samples[r1 * cols + c1];
        var top = Lerp(a, b, tu);
        var bottom = Lerp(c, d, tu);
        return Lerp(top, bottom, tv);
    }

    private static (List<AnchorSample>, int) FaceWindow(List<AnchorSample> samples, int cols, (double U0, double U1, double V0, double V1) w)
    {
        var rows = samples.Count / cols;
        int C(double f) => (int)Math.Round(Math.Clamp(f, 0, 1) * (cols - 1));
        int R(double f) => (int)Math.Round(Math.Clamp(f, 0, 1) * (rows - 1));
        var (ca, cb) = (C(Math.Min(w.U0, w.U1)), C(Math.Max(w.U0, w.U1)));
        var (ra, rb) = (R(Math.Min(w.V0, w.V1)), R(Math.Max(w.V0, w.V1)));
        var list = new List<AnchorSample>();
        for (var r = ra; r <= rb; r++)
            for (var c = ca; c <= cb; c++) list.Add(samples[r * cols + c]);
        return (list, cb - ca + 1);
    }

    private static List<AnchorSample> LineWindow(FieldAnchor a, double u0, double u1)
    {
        var L = TotalArc(a);
        var (from, to) = (Math.Clamp(Math.Min(u0, u1), 0, 1) * L, Math.Clamp(Math.Max(u0, u1), 0, 1) * L);
        var list = new List<AnchorSample> { SampleAtArc(a, (float)from) };
        foreach (var s in a.Samples)
            if (s.Arc > from && s.Arc < to) list.Add(s);
        list.Add(SampleAtArc(a, (float)to));
        return list;
    }

    /// <summary>The total arc of a line (a closed one includes its closing segment).</summary>
    public static float TotalArc(FieldAnchor a)
    {
        if (a.Samples.Count == 0) return 0;
        var last = a.Samples[^1];
        return a.Closed && a.Samples.Count > 1 ? last.Arc + (a.Samples[0].P - last.P).Length() : last.Arc;
    }

    /// <summary>The sample at an arc length along a line (interpolated; a closed line wraps).</summary>
    public static AnchorSample SampleAtArc(FieldAnchor a, float arc)
    {
        var s = a.Samples;
        if (s.Count == 1) return s[0];
        var total = TotalArc(a);
        if (a.Closed && total > 0) arc = ((arc % total) + total) % total;
        for (var i = 1; i < s.Count; i++)
            if (arc <= s[i].Arc)
            {
                var seg = s[i].Arc - s[i - 1].Arc;
                return Lerp(s[i - 1], s[i], seg > 0 ? (arc - s[i - 1].Arc) / seg : 0) with { Arc = arc };
            }
        if (a.Closed)
        {
            var seg = total - s[^1].Arc;
            return Lerp(s[^1], s[0], seg > 0 ? (arc - s[^1].Arc) / seg : 0) with { Arc = arc };
        }
        return s[^1];
    }

    private static AnchorSample Middle(FieldAnchor a)
        => a.Kind == GearGrammar.AnchorKind.Face && a.Columns > 0 ? FaceAt(a, 0.5, 0.5) : SampleAtArc(a, TotalArc(a) / 2);

    private static AnchorSample Lerp(AnchorSample a, AnchorSample b, float t)
    {
        var dth = b.Theta - a.Theta;
        if (dth > 180) dth -= 360;
        if (dth < -180) dth += 360;
        return new AnchorSample(a.P.Lerp(b.P, t), Unit(a.N.Lerp(b.N, t), a.N), Unit(a.T.Lerp(b.T, t), a.T),
                                t < 0.5f ? a.Part : b.Part, a.S + (b.S - a.S) * t, a.Theta + dth * t, a.Arc + (b.Arc - a.Arc) * t);
    }

    /// <summary>Re-measures a polyline's arc lengths from its own points (after an inset or a seat moved them).</summary>
    private static List<AnchorSample> Rearc(List<AnchorSample> samples)
    {
        var arc = 0f;
        for (var i = 0; i < samples.Count; i++)
        {
            if (i > 0) arc += (samples[i].P - samples[i - 1].P).Length();
            samples[i] = samples[i] with { Arc = arc };
        }
        return samples;
    }

    /// <summary>
    /// A keep-out test on canonical (part, s, theta) with the footprint's radius converted through the part's chart
    /// (a part with no chart is tested at its sample point): the reason of the first keep-out entered, or null.
    /// </summary>
    private static string? KeepOutHit(PlacedForm host, IReadOnlyList<AnchorSample> footprint, float size)
    {
        if (host.KeepOuts.Count == 0) return null;
        foreach (var s in footprint)
            foreach (var k in host.KeepOuts)
            {
                if (k.Part != "*" && !string.Equals(k.Part, s.Part, StringComparison.Ordinal)) continue;
                var chart = ChartFor(host, s.Part);
                var r = size / 2;
                var ds = chart is { LengthTiles: > 0 } c ? r * c.UnitTiles / c.LengthTiles : 0;
                var dth = chart is { TurnTiles: > 0 } c2 ? r * c2.UnitTiles / c2.TurnTiles * 360 : 0;
                if (s.S < k.S0 - ds || s.S > k.S1 + ds) continue;
                var mid = (k.Theta0 + k.Theta1) / 2;
                var half = Math.Abs(k.Theta1 - k.Theta0) / 2;
                var off = ((s.Theta - mid) % 360 + 540) % 360 - 180;
                if (Math.Abs(off) <= half + dth) return k.Reason;
            }
        return null;
    }

    /// <summary>
    /// The pieces of a line outside every keep-out (each at least two samples), with the reasons that cut it (once per
    /// keep-out). A line no keep-out touches is returned whole, its samples untouched, and <paramref name="cutBy"/> is
    /// empty. Each sample's footprint is the instance's half size, as for a point instance.
    ///
    /// WHY RESAMPLED. A line is tested along its length, not only at the samples its publisher happened to write: a
    /// strap PATH between two points has two samples, and across the chest reserve neither falls inside it, so a test
    /// of the samples alone would lay the strap straight over the glyph (C3). The line is first re-sampled at most
    /// <see cref="KeepOutStep"/> apart (each new sample seated on the host, so a chord between two far samples is laid
    /// on the surface it crosses), and where a piece meets a reserve its end is found by bisection to within
    /// <see cref="KeepOutBisections"/> halvings of one step: a cut stops AT the reserve's edge, never a step short of
    /// it. A closed line is opened right after a cut first, so a piece never wraps across one.
    /// </summary>
    private static List<FieldAnchor> Unkept(PlacedForm host, FieldAnchor line, float size, out List<string> cutBy)
    {
        cutBy = [];
        if (host.KeepOuts.Count == 0 || line.Samples.Count == 0) return [line];
        var dense = Densify(host, line, size);
        var samples = dense.Samples;
        var hits = samples.Select(s => KeepOutHit(host, [s], size)).ToList();
        if (hits.All(h => h is null)) return [line];
        foreach (var h in hits)
            if (h is not null && !cutBy.Contains(h)) cutBy.Add(h);
        var n = samples.Count;
        var order = Enumerable.Range(0, n).ToList();
        if (dense.Closed)
        {
            var start = hits.FindIndex(h => h is not null);
            order = Enumerable.Range(0, n).Select(i => (start + i) % n).ToList();
        }
        var pieces = new List<FieldAnchor>();
        var run = new List<AnchorSample>();
        void Flush()
        {
            if (run.Count >= 2)
                pieces.Add(line with { Name = $"{line.Name}.cut{pieces.Count}", Closed = false, Samples = Rearc([.. run]) });
            run.Clear();
        }
        for (var q = 0; q < order.Count; q++)
        {
            var i = order[q];
            var inside = hits[i] is not null;
            if (q > 0 && inside != (hits[order[q - 1]] is not null))
            {
                // A crossing between two neighbouring samples: the piece ends (or starts) at the reserve's edge.
                var (a, b) = (samples[order[q - 1]], samples[i]);
                run.Add(inside ? EdgeOfKeepOut(host, a, b, size) : EdgeOfKeepOut(host, b, a, size));
                if (inside) Flush();
            }
            if (!inside) run.Add(samples[i]);
        }
        // A closed line's last piece runs on to the first hit (where the order started).
        if (dense.Closed && hits[order[^1]] is null) run.Add(EdgeOfKeepOut(host, samples[order[^1]], samples[order[0]], size));
        Flush();
        return pieces;
    }

    /// <summary>The share of a keep-out's smaller extent a line is re-sampled at for the keep-out test (a quarter: a
    /// reserve is always met by several samples, whatever the line's own spacing).</summary>
    private const double KeepOutStepFraction = 0.25;

    /// <summary>How many halvings find a cut's end between two samples (1/1024 of a step: far below any footprint).</summary>
    private const int KeepOutBisections = 10;

    /// <summary>The most samples one line is re-sampled to (a bound, so a tiny footprint never explodes a long line).</summary>
    private const int KeepOutMaxSamples = 4096;

    /// <summary>
    /// The re-sampling step of a line's keep-out test, in host units: the instance's own size (its footprint), and a
    /// quarter of the smaller extent of every keep-out that can meet the line, converted through the part's chart (s
    /// by its length, theta by its turn, over the tiles per host unit); infinite when neither is known (no size, no
    /// chart), and then the line's own samples are the test.
    /// </summary>
    private static double KeepOutStep(PlacedForm host, FieldAnchor line, float size)
    {
        var step = size > 0 ? size : double.PositiveInfinity;
        var parts = line.Samples.Select(s => s.Part).Distinct(StringComparer.Ordinal).ToList();
        foreach (var k in host.KeepOuts)
            foreach (var part in parts)
            {
                if (k.Part != "*" && !string.Equals(k.Part, part, StringComparison.Ordinal)) continue;
                if (ChartFor(host, part) is not { LengthTiles: > 0, TurnTiles: > 0, UnitTiles: > 0 } c) continue;
                var alongS = Math.Abs(k.S1 - k.S0) * c.LengthTiles / c.UnitTiles;
                var round = Math.Abs(k.Theta1 - k.Theta0) / 360.0 * c.TurnTiles / c.UnitTiles;
                var extent = Math.Min(alongS, round);
                if (extent > 0) step = Math.Min(step, extent * KeepOutStepFraction);
            }
        return step;
    }

    /// <summary>A line re-sampled at most <see cref="KeepOutStep"/> apart, each new sample seated on the host (the
    /// line itself when no step applies or it is that fine already).</summary>
    private static FieldAnchor Densify(PlacedForm host, FieldAnchor line, float size)
    {
        var count = line.Samples.Count;
        if (count < 2) return line;
        var step = Math.Max(KeepOutStep(host, line, size), TotalArc(line) / KeepOutMaxSamples);
        if (double.IsInfinity(step) || !(step > 0)) return line;
        var list = new List<AnchorSample>(count);
        var segments = line.Closed ? count : count - 1;
        for (var i = 0; i < segments; i++)
        {
            var (a, b) = (line.Samples[i], line.Samples[(i + 1) % count]);
            list.Add(a);
            var m = (int)Math.Ceiling((b.P - a.P).Length() / step - 1e-6);
            for (var j = 1; j < m; j++) list.Add(SeatSample(host.Seat, Lerp(a, b, (float)j / m)));
        }
        if (!line.Closed) list.Add(line.Samples[^1]);
        return list.Count == count ? line : line with { Samples = Rearc(list) };
    }

    /// <summary>The last point outside every keep-out between <paramref name="outside"/> and <paramref name="inside"/>
    /// (neighbouring samples of a re-sampled line), found by bisection and seated on the host.</summary>
    private static AnchorSample EdgeOfKeepOut(PlacedForm host, AnchorSample outside, AnchorSample inside, float size)
    {
        var (lo, hi) = (0f, 1f);
        for (var i = 0; i < KeepOutBisections; i++)
        {
            var mid = (lo + hi) / 2;
            if (KeepOutHit(host, [Lerp(outside, inside, mid)], size) is null) lo = mid;
            else hi = mid;
        }
        return SeatSample(host.Seat, Lerp(outside, inside, lo));
    }

    // ---- sizes, ladders, masks --------------------------------------------------------------------------------

    /// <summary>
    /// An instance's size (spec 3.7.5's key parameters): the first of the kind's size keys present in the call's params
    /// or its host's size block (a call value is clamped into a block range; a range with no call value reads its first
    /// end), times gearScale on a worn host (pitches are scaled already), times the variant row's <c>scale</c> (the boss).
    /// </summary>
    private static float SizeOf(KindTraits traits, ParamView p, float scale, double pitch, JsonObject variantRow, int tier)
    {
        double size = 0;
        foreach (var key in traits.SizeKeys)
        {
            var star = key.IndexOf('*');
            if (star > 0)
            {
                // A product: a ratio times the run's pitch (already gear-scaled), or a block number times a factor.
                var (a, b) = (key[..star], key[(star + 1)..]);
                double? Factor(string f) => f == "pitch" ? (pitch > 0 ? pitch : null)
                    : double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out var lit) ? lit : p.Num(f);
                if (Factor(a) is { } x && Factor(b) is { } y)
                {
                    size = x * y * (a == "pitch" || b == "pitch" ? 1 : scale);
                    break;
                }
                continue;
            }
            if (p.Num(key) is { } v) { size = v * scale; break; }
        }
        if (variantRow["scale"] is JsonValue sv && sv.TryGetValue<double>(out var vs)) size *= vs;
        return (float)size;
    }

    /// <summary>
    /// The depth per column (v, lodH, lod0, lod1, lod2) with <c>byDepth</c> resolved by the instance's size against the
    /// block's <c>silDepthMin</c> (else the library's <c>silMinPlan</c>) and <c>reliefMin</c> (spec 3.7.10's modules
    /// row), a held child under the block's <c>silLod1Min</c> kept as relief at LOD1 and LOD2 (spec 3.7.5's crest row), a
    /// variant row marked <c>ink</c> drawn as INK wherever its kind would be geometry (the pinked edge), and a degrade
    /// step's demotion (RELIEF to INK; SIL never steps down, spec 3.7.7).
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<string>> ResolveLadder(ModuleRow row, ParamView p, JsonObject variantRow, float size,
                                                                     PlacedForm host, bool demote)
    {
        var sil = DepthWord(GearGrammar.Depth.Sil);
        var relief = DepthWord(GearGrammar.Depth.Relief);
        var inkW = DepthWord(GearGrammar.Depth.Ink);
        var scale = host.Block == GearGrammar.SizeBlock.Worn ? host.Scale : 1f;
        var silMin = (p.Num("silDepthMin") ?? p.Cfg.Depths.SilMinPlan) * scale;
        var reliefMin = (p.Num("reliefMin") ?? 0) * scale;
        var silLod1Min = p.Num("silLod1Min") * scale;
        var inkOnly = variantRow["ink"] is JsonValue iv && iv.TryGetValue<bool>(out var b) && b;
        var cells = new[] { row.Depth.V, row.Depth.LodH, row.Depth.Lod0, row.Depth.Lod1, row.Depth.Lod2 };
        var outCells = new IReadOnlyList<string>[5];
        for (var c = 0; c < 5; c++)
        {
            var words = new List<string>();
            foreach (var w0 in cells[c])
            {
                var w = w0 == GearGrammar.DepthByDepth ? (size >= silMin ? sil : size >= reliefMin ? relief : inkW) : w0;
                if (c >= 3 && w == sil && silLod1Min is { } m && size < m) w = relief;
                if (inkOnly && (w == sil || w == relief || w == DepthWord(GearGrammar.Depth.Crease))) w = inkW;
                if (demote && w == relief) w = inkW;
                // W9: a level with no surface chart (LOD1, LOD2; D168) cannot draw INK. Where the row itself wrote a
                // geometry or byDepth word, the paint it RESOLVED to there (a small byDepth, the pinked edge's ink
                // marker, a degrade demotion) takes the far form of paint, tint: its records are baked into the covered
                // vertices' colour (ModuleInstance.Tint), never drawn per pixel, so the detail keeps its presence as
                // colour at distance and no look's drawn records move. A paint word the ROW wrote there is refused by the
                // reader (GearDetailsConfig, the plan's load error), but for the held file's two routed rows, which
                // the library lint names (ChartlessPaintRows) and which draw nothing there, as before W9.
                if (c >= 3 && w == inkW && w0 != inkW) w = TintWord;
                if (!words.Contains(w)) words.Add(w);
            }
            if (words.Count > 1) words.Remove(GearGrammar.DepthNone);
            outCells[c] = words;
        }
        return outCells;
    }

    /// <summary>The level mask of a resolved ladder (D175): the levels at which it is geometry. A worn host is meshed at
    /// LOD-H (<c>h</c>, the lodH column), LOD-V (<c>v</c>, which reads the same lodH column, API.md 9 item 9), and LOD0-2;
    /// a held host at V (<c>v</c>, the v column) and LOD0-2.</summary>
    public static string LodsOf(IReadOnlyList<IReadOnlyList<string>> ladder, GearGrammar.SizeBlock block)
    {
        static bool Geo(IReadOnlyList<string> cell)
            => cell.Any(w => w == DepthWord(GearGrammar.Depth.Sil) || w == DepthWord(GearGrammar.Depth.Relief)
                             || w == DepthWord(GearGrammar.Depth.Crease));
        var sb = new StringBuilder();
        if (block == GearGrammar.SizeBlock.Worn)
        {
            if (Geo(ladder[1])) sb.Append("hv");
        }
        else if (Geo(ladder[0])) sb.Append('v');
        if (Geo(ladder[2])) sb.Append('0');
        if (Geo(ladder[3])) sb.Append('1');
        if (Geo(ladder[4])) sb.Append('2');
        return sb.ToString();
    }

    // ---- W9: the pattern words the emitters draw, by NAME (requests F4b-5, F3-1) -----------------------------------

    // WHY NAMES. After F4b the pattern vocabulary is gear-details.json's rows (patterns, then motifs, in file order), so
    // an emitter that read a word by its POSITION in that list would silently draw another motif the day a row
    // is inserted or reordered, and the library lint cannot see it (the vocabulary and the library are one file). Each
    // emitter names the word it means; CheckNamedWords holds every name against the loaded vocabulary once, so a word
    // the vocabulary lost is an error naming it, never another word drawn in its place.

    /// <summary>A border motif: one line (the T2 border, a roll's edge line, a ridge's crest, a stud's outline).</summary>
    public const string MotifLine = "line";
    /// <summary>A border motif: two lines (straight lacing rungs).</summary>
    public const string MotifDoubleLine = "doubleLine";
    /// <summary>A border motif: beads (a rivet row painted, a mail row edge, a strap's stitch holes).</summary>
    public const string MotifPearl = "pearl";
    /// <summary>A border motif: interlace (crossed lacing).</summary>
    public const string MotifInterlace = "interlace";
    /// <summary>A field motif: hatching (quilt ribs and segment ridges painted).</summary>
    public const string MotifHatch = "hatch";
    /// <summary>A radial motif: a fan (a ridge radiating from a point painted, a polar engraving).</summary>
    public const string MotifFan = "fan";
    /// <summary>A field pattern: the stitch row.</summary>
    public const string PatternStitchRow = "stitch.row";

    private static readonly string[] NamedMotifs = [MotifLine, MotifDoubleLine, MotifPearl, MotifInterlace, MotifHatch, MotifFan];
    private static readonly string[] NamedPatterns = [PatternStitchRow];

    /// <summary>
    /// Every pattern word an emitter names, missing from the loaded vocabulary (GearGrammar.Motifs, GearGrammar.FieldPatterns):
    /// empty on the shipped library. <see cref="Build"/> refuses to run while it is not (the error names the word), so a
    /// vocabulary that lost one is said at the first build, never drawn as its neighbour. Checked ONCE per loaded
    /// vocabulary (the shipped one is a single process-wide instance, PatternVocabulary.Shipped): the answer is cached on
    /// that instance, so a build pays one reference compare, never a list walk.
    /// </summary>
    public static IReadOnlyList<string> CheckNamedWords()
    {
        var vocab = PatternVocabulary.Shipped;
        var cached = _namedWordsChecked;
        if (cached is not null && ReferenceEquals(cached.Vocab, vocab)) return cached.Lost;
        var lost = NamedMotifs.Where(w => GearGrammar.IndexOf(vocab.Motifs, w) < 0).Select(w => $"motif '{w}'")
                              .Concat(NamedPatterns.Where(w => GearGrammar.IndexOf(vocab.FieldPatterns, w) < 0).Select(w => $"field pattern '{w}'"))
                              .ToList();
        _namedWordsChecked = new NamedWordsCheck(vocab, lost);
        return lost;
    }

    /// <summary>The last vocabulary <see cref="CheckNamedWords"/> held the names against, and what it found missing. One
    /// immutable record swapped whole, so a racing build reads either the old answer or the new one, never half of each.</summary>
    private sealed record NamedWordsCheck(PatternVocabulary Vocab, IReadOnlyList<string> Lost);

    private static NamedWordsCheck? _namedWordsChecked;

    // ---- W9: the ladder by level (film, tint, and the records each level draws) -----------------------------------

    /// <summary>W9: <c>film</c>, INK WITH A HEIGHT PROFILE (GearGrammar.DepthFilm: a detail that stood as relief, drawn per
    /// pixel as colour plus its shape's normal and cavity, outside the hitbox). Read as <c>ink</c> for what is drawn where;
    /// the reader refuses it at a chartless level.</summary>
    public const string FilmWord = GearGrammar.DepthFilm;

    /// <summary>W9: <c>tint</c>, the far form of a painted detail at a level with no surface chart (GearGrammar.DepthTint:
    /// LOD1, LOD2, D168), its records baked into the covered vertices' colour (<see cref="ModuleInstance.Tint"/>,
    /// <see cref="DetailOut.TintAt"/>; the bake itself is assembly's, request W9-1 item 3).</summary>
    public const string TintWord = GearGrammar.DepthTint;

    /// <summary>Whether a ladder cell paints per pixel: <c>ink</c> or <c>film</c>.</summary>
    public static bool Paints(IReadOnlyList<string> cell)
        => cell.Contains(DepthWord(GearGrammar.Depth.Ink)) || cell.Contains(FilmWord);

    /// <summary>
    /// Whether an instance's emitter writes its INK records: its ladder paints (ink or film) at a level the host is built
    /// at AND that carries a chart (worn LOD-H, LOD-V and LOD0; held V and LOD0), or tints at a chartless one (the tint is
    /// baked from the same records). W9 (request FW6-2): before, ANY painting column counted, so a ridge whose ladder says
    /// relief at LOD0 and ink at LOD1 wrote its crest-line record, which was then drawn at LOD0 and LOD-H on top of the very
    /// relief it stands in for (the heavy T4's ink.lift slab) and never at LOD1, which has no chart. Now a paint rung at a
    /// chartless level writes nothing (and the library lint says so, <see cref="ChartlessPaintRows"/>), and where a
    /// record is written <see cref="InkLodsOf"/> says at which levels it draws.
    /// </summary>
    public static bool HasInk(IReadOnlyList<IReadOnlyList<string>> ladder, GearGrammar.SizeBlock block)
        => InkLodsOf(ladder, block).Length > 0 || TintLodsOf(ladder).Length > 0;

    /// <summary>The <c>lods</c> letters at which a resolved ladder's records are DRAWN as INK (W9): worn <c>hv</c> where
    /// the lodH column paints and <c>0</c> where lod0 does; held <c>v</c> where the v column paints and <c>0</c>.</summary>
    public static string InkLodsOf(IReadOnlyList<IReadOnlyList<string>> ladder, GearGrammar.SizeBlock block)
    {
        var sb = new StringBuilder();
        if (block == GearGrammar.SizeBlock.Worn)
        {
            if (Paints(ladder[1])) sb.Append("hv");
        }
        else if (Paints(ladder[0])) sb.Append('v');
        if (Paints(ladder[2])) sb.Append('0');
        return sb.ToString();
    }

    /// <summary>The chartless levels (<c>1</c>, <c>2</c>) whose cell says <c>tint</c> (W9).</summary>
    public static string TintLodsOf(IReadOnlyList<IReadOnlyList<string>> ladder)
        => (ladder[3].Contains(TintWord) ? "1" : "") + (ladder[4].Contains(TintWord) ? "2" : "");

    /// <summary>
    /// The columns whose cell paints per pixel at a level with no chart (lod1, lod2): a rung that promises INK where
    /// nothing can draw it. The library's reader refuses it (GearDetailsConfig, the plan's load error); the held file's
    /// routed rows, which it still reads, are listed by <see cref="ChartlessPaintRows"/>, so none is silently empty.
    /// </summary>
    public static IReadOnlyList<string> ChartlessPaint(IReadOnlyList<IReadOnlyList<string>> ladder)
    {
        var cols = new List<string>();
        for (var c = 3; c < 5; c++)
            if (Paints(ladder[c])) cols.Add(GearGrammar.LadderColumns[c]);
        return cols;
    }

    /// <summary>
    /// W9 (the plan's lint table: "a detail rung that says ink at a level without a chart is a load error"): every module
    /// row of the loaded library whose ladder, AS WRITTEN, paints at LOD1 or LOD2, as <c>row: lod1, lod2</c> in row-id
    /// order. The load error itself is the library's reader's (GearDetailsConfig.ReadModule), which refuses such a row in
    /// every file (the held file's w.wrap and w.lamination write <c>lod1: tint</c> since request W9-3, review2 N-S2-16 (5));
    /// this lint reads a library built past the reader (a test's hand-made config) and is empty on every library the
    /// reader accepts, which the tests pin.
    /// </summary>
    public static IReadOnlyList<string> ChartlessPaintRows(GearDetailsConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        var found = new List<string>();
        foreach (var (id, row) in cfg.Modules.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            var d = row.Depth;
            if (ChartlessPaint([d.V, d.LodH, d.Lod0, d.Lod1, d.Lod2]) is { Count: > 0 } cols)
                found.Add($"{id}: {string.Join(", ", cols)}");
        }
        return found;
    }

    /// <summary>
    /// The INK records <paramref name="i"/> draws at <paramref name="level"/> (W9, request FW6-2): its records where its
    /// <see cref="ModuleInstance.InkLods"/> names the level's mask letter, none at a chartless level. An instance built
    /// outside the grammar (InkLods null) draws them at every chart level, as every record was handed before W9.
    /// </summary>
    public static IReadOnlyList<InkRegion> InkOf(ModuleInstance i, GearGrammar.DetailLevel level)
    {
        if (level is GearGrammar.DetailLevel.Lod1 or GearGrammar.DetailLevel.Lod2) return [];
        if (i.InkLods is not { } lods) return i.Ink;
        return lods.Contains(GearGrammar.MaskLetter(level)) ? i.Ink : [];
    }

    private static string DepthWord(GearGrammar.Depth d) => GearGrammar.DepthWords[(int)d];

    private static string LadderText(DepthLadder d)
        => string.Join("/", new[] { d.V, d.LodH, d.Lod0, d.Lod1, d.Lod2 }.Select(c => string.Join("+", c)));

    // ---- the degrade ladder (spec 3.7.7) ----------------------------------------------------------------------

    private delegate List<string> DegradeStep(Pass pass, DegradeState state);

    /// <summary>
    /// The ladder in the spec's order. Worn: (1) RELIEF on back- and side-facing edges becomes INK; (2) <c>a.lace</c>
    /// eyelets become INK; (3) rivet rows take the next coarser pitch (the count only; the module stays); (4)
    /// <c>a.fringe</c> tufts are halved at LOD0; (5) rolls on secondary edges become the <c>ink.edge</c> highlight. (6),
    /// ornament records past the look's 16, is the look's (InkRegions.Build at assembly). Held items step symmetrically or
    /// not at all: an even-step echo halves only to a divisor (8 -> 4 -> 2), then RELIEF steps to INK, never one side.
    /// No step touches SIL: the bracket and the signature never step down.
    /// </summary>
    private static IEnumerable<DegradeStep> DegradeSteps(PlacedForm host)
    {
        if (host.Block == GearGrammar.SizeBlock.Held)
        {
            // Halve every even echo to its next divisor, as often as the share needs (8 -> 4 -> 2; an odd count or 2
            // never halves), before any relief steps down: the echo stays symmetric at every rung (MVT 16.4).
            for (var h = 0; h < MaxHalvings; h++)
                yield return (pass, state) => Each(pass, r => r.Record.Rule == "even" && r.Record.Count > 2 && r.Record.Count % 2 == 0,
                    r => { state.Halve[r.Record.Key] = state.Halve.GetValueOrDefault(r.Record.Key) + 1; return $"n {r.Record.Count}->{r.Record.Count / 2}"; });
            yield return (pass, state) => Each(pass, r => r.HasRelief && state.Demote.Add(r.Record.Key), _ => "relief->ink");
            yield break;
        }
        yield return (pass, state) => Each(pass,
            r => r.HasRelief && r.Bound.Kind == GearGrammar.AnchorKind.Edge && FacesBackOrSide(r.Bound) && state.Demote.Add(r.Record.Key),
            _ => "relief->ink");
        yield return (pass, state) => Each(pass, r => r.HasRelief && r.Record.Module == "a.lace" && state.Demote.Add(r.Record.Key), _ => "relief->ink");
        yield return (pass, state) => Each(pass,
            r => r.Record.Module == "rivet" && r.Record.Rule == "pitch" && r.Tier > GearGrammar.MinTier && !state.Coarser.ContainsKey(r.Record.Key),
            r => { state.Coarser[r.Record.Key] = 1; return $"pitch T{r.Tier}->T{r.Tier - 1}"; });
        yield return (pass, state) => Each(pass, r => r.Record.Module == "a.fringe" && state.HalveLod0.Add(r.Record.Key),
            r => $"lod0 {r.Record.Count}->{(r.Record.Count + 1) / 2}");
        yield return (pass, state) => Each(pass,
            r => r.HasRelief && r.Record.Module == "roll" && r.Bound.Kind == GearGrammar.AnchorKind.Edge
                 && IsSecondaryEdge(EdgeClassOf(r.Bound)) && state.Demote.Add(r.Record.Key),
            _ => "relief->ink.edge");
    }

    /// <summary>How many times the held ladder may halve an echo (64 -> 2 is five halvings; a sixth finds nothing).</summary>
    private const int MaxHalvings = 6;

    private static List<string> Each(Pass pass, Func<RunInfo, bool> take, Func<RunInfo, string> text)
    {
        var lines = new List<string>();
        foreach (var r in pass.Runs)
            if (r.Row is not null && take(r)) lines.Add($"[details] degraded {r.Record.Module}@{r.Record.Anchor} {text(r)}");
        return lines;
    }

    /// <summary>An edge faces back or to the side when its mean outward direction is neither within 45 degrees of the
    /// front (+x) nor of up or down (the body frame: +y up, +x front).</summary>
    private static bool FacesBackOrSide(FieldAnchor a)
    {
        var o = Vector3.Zero;
        foreach (var s in a.Samples) o += Outward(s);
        if (o.LengthSquared() < 1e-12f) return false;
        o = o.Normalized();
        return o.X < Cos45 && Math.Abs(o.Y) < Cos45;
    }

    /// <summary>A secondary edge (spec 3.7.7 step 5): one that does not draw the outfit's outline at distance. The
    /// outline edges - the hem, the collar, the cuff, a held rim and a blade - keep their rolls longest.</summary>
    private static bool IsSecondaryEdge(string edgeClass) => edgeClass is not ("hem" or "collar" or "cuff" or "rim" or "blade");

    private static bool Fits(BudgetShare v, BudgetShare share, PlacedForm host) => Over(v, share, host).Length == 0;

    private static string Over(BudgetShare v, BudgetShare share, PlacedForm host)
    {
        var over = new List<string>();
        if (v.Lod0 > share.Lod0) over.Add($"LOD0 {v.Lod0} > {share.Lod0}");
        if (v.Lod1 > share.Lod1) over.Add($"LOD1 {v.Lod1} > {share.Lod1}");
        if (v.Lod2 > share.Lod2) over.Add($"LOD2 {v.Lod2} > {share.Lod2}");
        if (share.LodH is { } h && v.LodH is { } vh && vh > h) over.Add($"LOD-H {vh} > {h}");
        if (share.V is { } sv && v.V is { } vv && vv > sv) over.Add($"V {vv} > {sv}");
        return string.Join(", ", over);
    }

    // ---- parameters ------------------------------------------------------------------------------------------

    /// <summary>
    /// A call's params over its host's size block (D173: a worn host reads <c>params.worn</c>, a held one
    /// <c>params.held</c>; the call's own params win). Numbers: a call value clamped into a block range
    /// <c>[lo, hi]</c>; a range with no call value reads its first end; a tier rung <c>{ "2": v, "3": w }</c> reads the
    /// entry of the highest tier at or below the host's (the rung law of spec 3.7.3).
    /// </summary>
    private sealed class ParamView(JsonObject call, JsonObject block, int tier)
    {
        public JsonObject Block => block;
        public GearDetailsConfig Cfg { get; init; } = null!;

        public double? Num(string key)
        {
            var c = NumOf(call[key], tier);
            var b = block[key];
            if (b is JsonArray range && range.Count == 2 && NumOf(range[0], tier) is { } lo && NumOf(range[1], tier) is { } hi)
                return c is { } v ? Math.Clamp(v, Math.Min(lo, hi), Math.Max(lo, hi)) : lo;
            return c ?? NumOf(b, tier);
        }

        public string? Word(string key) => WordOf(call[key], tier) ?? WordOf(block[key], tier);
    }

    private static double? NumOf(JsonNode? n, int tier)
    {
        switch (n)
        {
            case JsonValue v when v.TryGetValue<double>(out var d): return d;
            case JsonValue v when v.TryGetValue<int>(out var i): return i;
            case JsonObject rung: return RungOf(rung, tier) is { } r ? NumOf(r, tier) : null;
            default: return null;
        }
    }

    private static string? WordOf(JsonNode? n, int tier)
    {
        switch (n)
        {
            case JsonValue v when v.TryGetValue<string>(out var s): return s;
            case JsonObject rung: return RungOf(rung, tier) is { } r ? WordOf(r, tier) : null;
            default: return null;
        }
    }

    /// <summary>The rung law (spec 3.7.3, 3.8.10): the entry of the highest tier key at or below the host's tier.</summary>
    private static JsonNode? RungOf(JsonObject rung, int tier)
    {
        JsonNode? best = null;
        var bestTier = 0;
        foreach (var (k, v) in rung)
            if (int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out var t) && t <= tier && t > bestTier)
            {
                best = v;
                bestTier = t;
            }
        return best;
    }

    /// <summary>A variant-row number that may name a tier row instead (<c>"hOverR": "tipRatio.crest"</c>, the rivet
    /// point's height by sharpness): a row id is read through the one tier law, never copied.</summary>
    private static double? NumOrTierRow(JsonNode? n, int tier, GearDetailsConfig cfg)
        => n is JsonValue v && v.TryGetValue<string>(out var row) ? TierQuality.Number(row, tier, cfg) : NumOf(n, tier);

    /// <summary>FW5 (N20): the tier row a variant's shape key names (<c>"lengthBy": "tipRatio.crest"</c>,
    /// <c>"hOverR": "tipRatio.crest"</c>), or null for a plain number or no key. A named row is a SHAPE ratio across the
    /// tiers (the point's tip ratio), never a length (<see cref="EmitCrest"/>, <see cref="EmitRivet"/>).</summary>
    private static string? SharpnessRow(JsonNode? n)
        => n is JsonValue v && v.TryGetValue<string>(out var row) ? row : null;

    /// <summary>FW5 (N20): the one tier row that may lengthen a form (Q7, spec 3.7.8; D120's 1 + 0.06 q): the row a
    /// point form's outward height follows across the tiers.</summary>
    public const string LengthRow = "length";

    /// <summary>W9 (request AR3-4): the size-block key of a host-relative size, a fraction of the host's girth radius at
    /// the instance's seat (<see cref="HostRadiusAt"/>), read only when the call and the block give no size of their own.</summary>
    public const string HostSizeKey = "sizeOfHost";

    /// <summary>
    /// The host's girth radius at a seated sample, in host units: its part's chart turn (one full turn of the part's
    /// surface, <see cref="PartChart.TurnTiles"/>) back in host units, over 2 pi. The host's OWN extent at the anchor
    /// (an elbow cop's, a knuckle's, a helm's), so a size read from it fits every body and every part without a number per
    /// call. Null where the part has no chart.
    /// </summary>
    public static double? HostRadiusAt(PlacedForm host, AnchorSample s)
        => ChartFor(host, s.Part) is { TurnTiles: > 0, UnitTiles: > 0 } chart ? chart.TurnTiles / chart.UnitTiles / Math.Tau : null;

    // ---- the joint and the chart -----------------------------------------------------------------------------

    /// <summary>The joint a sample's DETAIL part rides (<see cref="RideSpan"/>), or null when the host knows none.</summary>
    public static string? RidesFor(PlacedForm host, AnchorSample s)
    {
        RideSpan? last = null;
        foreach (var r in host.Rides)
        {
            if (r.Part != "*" && !string.Equals(r.Part, s.Part, StringComparison.Ordinal)) continue;
            if (s.S <= r.S1 + 1e-6f) return r.Joint;
            last = r;
        }
        return last?.Joint;
    }

    /// <summary>The chart of a host part (<see cref="PartChart"/>), or null.</summary>
    public static PartChart? ChartFor(PlacedForm host, string part)
    {
        foreach (var c in host.Charts)
            if (c.Part == "*" || string.Equals(c.Part, part, StringComparison.Ordinal)) return c;
        return null;
    }

    // ---- INK records (D176): what the emitters write -----------------------------------------------------------

    /// <summary>
    /// An INK region record over a run's placed line, in the host chart (spec 5.12.3: u = theta / 360 x turn, v = s x
    /// length, in tiles): a border along an EDGE (drawn round z = <paramref name="inset"/>), a band along a ring, seam or
    /// path (<paramref name="halfWidth"/> either side of it), or a field over a face. Widths, periods and insets are host
    /// units, converted through the chart's UnitTiles. A part with no chart gives NaN bounds, which the builder turns into
    /// one notice. Public so the armor and held emitters write the same records.
    /// </summary>
    public static InkRegion InkAlong(EmitInput input, string kind, string patternOrMotif, string role, double period,
                                     double contrast, double inset, double halfWidth)
    {
        var line = input.Anchor;
        var chart = line.Samples.Count > 0 ? ChartFor(input.Host, line.Samples[0].Part) : null;
        if (chart is null) return new InkRegion(float.NaN, float.NaN, float.NaN, float.NaN, kind, patternOrMotif, role, 0, 0, 0);
        // A face's samples are a row-major grid, not a polyline: its theta range is one row's (the columns).
        var (th0, th1) = ThetaRange(line.Kind == GearGrammar.AnchorKind.Face && line.Columns > 0 && line.Samples.Count >= line.Columns
                                        ? line.Samples.Take(line.Columns).ToList() : line.Samples);
        var (s0, s1) = (line.Samples.Min(s => s.S), line.Samples.Max(s => s.S));
        var pad = halfWidth * chart.UnitTiles;
        double u0, u1;
        if (line.Closed || th1 - th0 >= 360) (u0, u1) = (0, chart.TurnTiles);
        else (u0, u1) = (th0 / 360.0 * chart.TurnTiles - pad, th1 / 360.0 * chart.TurnTiles + pad);
        var (v0, v1) = (s0 * chart.LengthTiles - pad, s1 * chart.LengthTiles + pad);
        return new InkRegion((float)u0, (float)u1, (float)v0, (float)v1, kind, patternOrMotif, role,
                             (float)(period * chart.UnitTiles), (float)contrast, (float)(inset * chart.UnitTiles))
        {
            Wrap = WrapOf(chart),
        };
    }

    /// <summary>A record's wrap (InkRegion.Wrap; JF): the chart's one turn in tiles, so a record written in this unwrapped
    /// frame (u0 below 0, or u1 past one turn: a seam band across theta 0) is drawn on both sides of the chart's seam.
    /// The publisher's TurnTiles must be the chart's own wrap (SurfaceChart.WrapOf of the meshed part) for the INK to land
    /// where the builder placed it; 0 (an open chart) draws without wrapping.</summary>
    private static float WrapOf(PartChart chart) => chart.TurnTiles > 0 ? (float)chart.TurnTiles : 0f;

    /// <summary>An INK record round a point (a radial field: a rosette of engraving, an inlaid pommel face), radius in
    /// host units.</summary>
    public static InkRegion InkAround(EmitInput input, AnchorSample at, string kind, string patternOrMotif, string role,
                                      double period, double contrast, double radius)
    {
        var chart = ChartFor(input.Host, at.Part);
        if (chart is null) return new InkRegion(float.NaN, float.NaN, float.NaN, float.NaN, kind, patternOrMotif, role, 0, 0, 0);
        var r = radius * chart.UnitTiles;
        var u = Wrap360(at.Theta) / 360.0 * chart.TurnTiles;
        var v = at.S * chart.LengthTiles;
        return new InkRegion((float)(u - r), (float)(u + r), (float)(v - r), (float)(v + r), kind, patternOrMotif, role,
                             (float)(period * chart.UnitTiles), (float)contrast, 0f)
        {
            Wrap = WrapOf(chart),
        };
    }

    /// <summary>The theta range of a run, unwrapped from its first sample (degrees; u0 in [0, 360), u1 may pass 360).</summary>
    private static (double Th0, double Th1) ThetaRange(IReadOnlyList<AnchorSample> samples)
    {
        var start = Wrap360(samples[0].Theta);
        double lo = start, hi = start, prev = start;
        for (var i = 1; i < samples.Count; i++)
        {
            var d = samples[i].Theta - samples[i - 1].Theta;
            d = ((d % 360) + 540) % 360 - 180;
            prev += d;
            lo = Math.Min(lo, prev);
            hi = Math.Max(hi, prev);
        }
        if (lo < 0) { hi -= lo - Wrap360(lo); lo = Wrap360(lo); }
        return (lo, hi);
    }

    private static double Wrap360(double deg) => ((deg % 360) + 360) % 360;

    // ---- part JSON (what the mesher reads; BodyConfig.ParsePart validates every part) --------------------------

    /// <summary>
    /// Finishes a DETAIL part (spec 5.2's part keys): its id, the joint it rides, its swatch (the surface role it takes
    /// its albedo from, spec 3.7.4), <c>fuse: detail</c> (RELIEF and SIL modules are DETAIL meshes, spec 3.7.2) and the
    /// level mask (D175). Public so the armor and held emitters finish their parts the same way.
    /// </summary>
    public static JsonObject Finish(JsonObject geometry, string id, string rides, string swatch, string lods)
    {
        var o = new JsonObject { ["id"] = id };
        foreach (var (k, v) in geometry) o[k] = v?.DeepClone();
        o["rides"] = rides;
        o["swatch"] = swatch;
        o["fuse"] = Lower(Fuse.Detail);
        o["lods"] = lods;
        // A part its ladder keeps at LOD2 says so to the mesher too: BodyMesher drops a DETAIL part under its LOD2 radius
        // unless the part is flagged lod2 (spec 3.1, 3.7.2), so without the flag a crest or an edge profile the row
        // keeps at LOD2 would carry the letter and draw nothing there. The mask stays the one authority (D175).
        if (lods.Contains('2')) o["lod2"] = true;
        return o;
    }

    private static string Lower<TEnum>(TEnum e) where TEnum : struct, Enum => e.ToString().ToLowerInvariant();

    /// <summary>Every computed number is written at 1e-6 host units (PieceBuilder's rule): far below the canonical
    /// text's 1e-5, and it keeps the last bits of a float sum out of the recipe.</summary>
    public static double R6(double v)
    {
        var r = Math.Round(v, 6, MidpointRounding.AwayFromZero);
        return r == 0 ? 0 : r;
    }

    public static JsonArray V3(Vector3 v) => new(R6(v.X), R6(v.Y), R6(v.Z));

    /// <summary>The Euler degrees (the body system's convention, through PieceRotation) of the frame whose columns are
    /// the images of local x, y and z.</summary>
    public static JsonArray Euler(Vector3 x, Vector3 y, Vector3 z)
    {
        var (a, b, c) = PieceRotation.FromColumns(x, y, z).ToEulerDegrees();
        return new JsonArray(R6(a), R6(b), R6(c));
    }

    private static Vector3 Unit(Vector3 v, Vector3 fallback)
        => v.LengthSquared() > 1e-16f ? v.Normalized() : fallback;

    /// <summary>Any unit vector perpendicular to <paramref name="n"/> (deterministic).</summary>
    public static Vector3 PerpendicularTo(Vector3 n)
    {
        var a = Math.Abs(n.X) < 0.9f ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0);
        return Unit(a - n * a.Dot(n), new Vector3(0, 0, 1));
    }

    private const float Cos45 = 0.70710677f;

    // ---- the canonical text (T53's bytes) ---------------------------------------------------------------------

    /// <summary>
    /// The canonical text of a build (T53, T-D2): every instance's placement half, every part's JSON as written, every
    /// INK record, the skip and degrade counts, the notices and the vertices, in output order with invariant numbers.
    /// Equal bytes in two processes and at 1 and 8 threads, or the build is not pure. Public: a cache key may read it.
    /// </summary>
    public static string CanonicalText(DetailOut o)
    {
        var sb = new StringBuilder();
        string F(double v) => R6(v).ToString("R", CultureInfo.InvariantCulture);
        string V(Vector3 v) => $"{F(v.X)},{F(v.Y)},{F(v.Z)}";
        sb.Append("host=").Append(o.HostId).Append('\n');
        foreach (var i in o.Instances)
        {
            sb.Append("i ").Append(i.Module).Append('/').Append(i.Variant).Append('@').Append(i.Anchor).Append('#').Append(i.Index)
              .Append(" parent=").Append(i.Parent).Append(" depth=").Append(i.ChildDepth)
              .Append(" p=").Append(V(i.P)).Append(" n=").Append(V(i.N)).Append(" t=").Append(V(i.T))
              .Append(" size=").Append(F(i.Size)).Append(" role=").Append(i.Role)
              .Append(" ladder=").Append(string.Join("/", i.Ladder.Select(c => string.Join("+", c)))).Append(" lods=").Append(i.Lods)
              .Append(" units=").Append(i.Units);
            foreach (var pub in i.Published) sb.Append(" pub=").Append(FullName(pub)).Append(':').Append(pub.Samples.Count);
            sb.Append('\n');
            foreach (var part in i.Parts) sb.Append("  part ").Append(part.ToJsonString()).Append('\n');
            foreach (var r in i.Ink)
                sb.Append("  ink ").Append(r.Kind).Append(' ').Append(r.PatternOrMotif).Append(' ').Append(r.Role)
                  .Append(' ').Append(F(r.U0)).Append(' ').Append(F(r.U1)).Append(' ').Append(F(r.V0)).Append(' ').Append(F(r.V1))
                  .Append(' ').Append(F(r.Period)).Append(' ').Append(F(r.Contrast)).Append(' ').Append(F(r.Inset)).Append('\n');
        }
        sb.Append("skipped=").Append(o.SkippedByKeepOut);
        foreach (var (reason, count) in o.SkippedByReason) sb.Append(' ').Append(reason).Append('=').Append(count);
        sb.Append('\n');
        foreach (var d in o.Degraded) sb.Append(d).Append('\n');
        foreach (var n in o.Notices) sb.Append(n).Append('\n');
        sb.Append("verts=").Append(o.Vertices.LodH?.ToString(CultureInfo.InvariantCulture) ?? "-").Append(',')
          .Append(o.Vertices.V?.ToString(CultureInfo.InvariantCulture) ?? "-").Append(',')
          .Append(o.Vertices.Lod0).Append(',').Append(o.Vertices.Lod1).Append(',').Append(o.Vertices.Lod2).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// T93's manifest of a build (spec 11.4.5 "OneEdgeLaw"): one line per run - module, variant, first tier, the
    /// placement rule its host's own size block chose, the inset as the call states it (in the host's own units: the
    /// kit's number, not its scaled result), the ladder as the row writes it and the role. One shared kit at one
    /// material and tier gives the same manifest on a worn host and a held host, each in its own size block.
    /// </summary>
    public static IReadOnlyList<string> Manifest(DetailOut o, PlacedForm host)
    {
        var scale = host.Block == GearGrammar.SizeBlock.Worn && host.Scale > 0 ? host.Scale : 1f;
        return o.Runs.Select(r => $"{r.Module}/{r.Variant} from={r.FromTier} rule={r.Rule} inset={(r.Inset / scale).ToString("0.######", CultureInfo.InvariantCulture)} depth={r.LadderAsWritten} role={r.Role}").ToList();
    }

    // ==== the anchor field: what a placed form publishes, derived from its own geometry (spec 3.7.3, 3.8.4) ====

    /// <summary>
    /// A placed form's outer surface sampled on its canonical (s, theta) grid (F2b): rows ascending in s, columns
    /// ascending in theta (degrees); <see cref="P"/> and <see cref="N"/> row-major. <see cref="ClosedTheta"/>: the last
    /// column is followed by the first (a full-round shell, a ring, a rim). Sampled on the BUILT geometry (D112: derived
    /// last), in the host's frame - the body frame for worn gear (+y up, +x front, +z right; torso theta 0 front and 90
    /// right, limbs theta 0 front and 90 outer, spec 3.8.1), the item frame for a held part.
    /// </summary>
    public sealed record SurfaceGrid(string Part, IReadOnlyList<float> S, IReadOnlyList<float> Theta,
                                     IReadOnlyList<Vector3> P, IReadOnlyList<Vector3> N, bool ClosedTheta);

    /// <summary>A boundary of a <see cref="SurfaceGrid"/>: its first or last row (s), or its first or last column (theta).</summary>
    public enum GridSide { S0, S1, Theta0, Theta1 }

    /// <summary>
    /// What the classifier cannot see in one asset's geometry, given by the publisher (F2b; spec 3.8.4): whether this is
    /// the outfit's lowest edge (a hem), whether a present outer stratum or ply covers it (D116's coverage test, AR's
    /// coverage algebra), whether it faces the body (inner) or bounds a cut (an opening), whether it lies in the axilla
    /// band (the armhole test) or round the neck (a collar) - each read from the publisher's own region table, never a
    /// number here - and, for a held part, the class its part kind DECLARES (blade, rim, cartouche; review-2 note N8).
    /// <see cref="Suffix"/> is the name's own suffix where the publisher names it (spec 3.8.4: <c>.inner</c> and
    /// <c>.outer</c> are <c>[.&lt;k&gt;]</c> suffixes of the class, and a held blade's two edges are <c>blade.L</c> and
    /// <c>blade.R</c>, 3.9.6): the edge is then <c>&lt;class&gt;.&lt;suffix&gt;</c> whatever else shares its class, so
    /// the name a held chassis row selects is the name the publisher wrote, never an index the order happened to give.
    /// </summary>
    public sealed record EdgeFlags(bool Lowest = false, bool Covered = false, bool Inner = false, bool Cut = false,
                                   bool AtAxilla = false, bool AtNeck = false, string? Declared = null, string? Suffix = null);

    /// <summary>One edge as the classifier reads it: its part, whether it closes, its mean outward in-surface direction
    /// in the body frame, its mean canonical s, and the publisher's flags.</summary>
    public sealed record EdgeFacts(string Part, bool Closed, Vector3 Outward, float MeanS, EdgeFlags Flags);

    /// <summary>
    /// THE EDGE CLASSIFIER (spec 3.8.4; review-2 note N8): an asset's boundary classified by geometry in the body frame,
    /// first rule that holds: <c>covered</c>; <c>inner</c>; <c>opening</c> (a cut); a closed loop round the neck is a
    /// <c>collar</c>, on a limb a <c>cuff</c>; a torso edge in the axilla band whose outward direction lies within 45
    /// degrees of theta +-90 (+-z) is an <c>armhole</c>; an edge pointing down (within 45 degrees) is the <c>hem</c> when it
    /// is the outfit's lowest, else <c>lower</c>; pointing up, <c>upper</c>; any other free edge (facing front, back or
    /// to the side) is a <c>lead</c>. A held part's class is DECLARED by its part kind (<c>blade</c>, <c>rim</c>,
    /// <c>cartouche</c>), never classified: a held host has no body frame. One rule, here, so AssetField (AR2a) and the
    /// held composer (WE2a) name edges alike.
    /// </summary>
    public static string ClassifyEdge(EdgeFacts f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var flags = f.Flags;
        if (flags.Declared is { } declared)
        {
            if (GearGrammar.IndexOf(GearGrammar.DeclaredEdgeClasses, declared) < 0)
                throw new ArgumentException($"'{declared}' is not a declared edge class ({string.Join(", ", GearGrammar.DeclaredEdgeClasses)}; N8)", nameof(f));
            return declared;
        }
        if (flags.Covered) return "covered";
        if (flags.Inner) return "inner";
        if (flags.Cut) return "opening";
        var limb = f.Part.StartsWith("arm.", StringComparison.Ordinal) || f.Part.StartsWith("leg.", StringComparison.Ordinal);
        if (f.Closed && (flags.AtNeck || f.Part == "neck")) return "collar";
        if (f.Closed && limb) return "cuff";
        var o = f.Outward.LengthSquared() > 1e-12f ? f.Outward.Normalized() : Vector3.Zero;
        if (f.Part == "torso" && flags.AtAxilla && Math.Abs(o.Z) >= Cos45) return "armhole";
        if (-o.Y >= Cos45) return flags.Lowest ? "hem" : "lower";
        if (o.Y >= Cos45) return "upper";
        return "lead";
    }

    /// <summary>A line of a grid at a fixed theta (along s): a SEAM (<c>closure</c>, <c>side.R</c>, <c>meridian.3</c>), a
    /// PATH (a spine, a grip) or a declared EDGE (<c>blade.L</c>), running toward +s.</summary>
    public sealed record GridLine(GearGrammar.AnchorKind Kind, string Name, float Theta, string? EdgeClass = null);

    /// <summary>A loop of a grid at a fixed s (round theta): a RING (<c>s0.18</c>, <c>grip.top</c>) or a declared EDGE
    /// (<c>rim.inner</c>).</summary>
    public sealed record GridLoop(GearGrammar.AnchorKind Kind, string Name, float S, string? EdgeClass = null);

    /// <summary>A POINT of a grid at (s, theta) (<c>apex</c>, <c>sternum</c>, <c>tip</c>).</summary>
    public sealed record GridPoint(string Name, float S, float Theta);

    /// <summary>
    /// What to publish from a grid (F2b): the flags of each boundary that is an edge (a boundary not listed publishes no
    /// EDGE: it is where the asset meets its own other part), the lines, loops and points, and the FACE's name (null: no
    /// face).
    /// </summary>
    public sealed record FieldSpec(IReadOnlyList<(GridSide Side, EdgeFlags Flags)> Edges, IReadOnlyList<GridLine> Lines,
                                   IReadOnlyList<GridLoop> Loops, IReadOnlyList<GridPoint> Points, string? Face = "outer");

    /// <summary>
    /// THE ANCHOR FIELD OF A PLACED FORM (spec 3.7.3, 3.8.4; D112): the six kinds derived from its sampled outer
    /// surface, named by the one grammar - each listed boundary as an EDGE (classified, or declared on a held part;
    /// several edges of one class are <c>&lt;class&gt;.0</c>, <c>.1</c>, ... in the order S0, S1, Theta0, Theta1, one is
    /// the bare class), each line and loop, each point, and the FACE (the grid itself, its chart u along theta). Every
    /// EDGE runs with its face on its left (T x N outward, <see cref="AnchorSample"/>). Deterministic: the order is the
    /// spec's, never a dictionary's.
    /// </summary>
    public static Field FieldOf(string hostId, SurfaceGrid grid, FieldSpec spec)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(spec);
        var rows = grid.S.Count;
        var cols = grid.Theta.Count;
        if (rows < 2 || cols < 2 || grid.P.Count != rows * cols || grid.N.Count != rows * cols)
            throw new ArgumentException($"a surface grid of {rows} x {cols} needs {rows * cols} positions and normals", nameof(grid));

        var anchors = new List<FieldAnchor>();
        var edges = new List<(string Class, string? Suffix, List<AnchorSample> Samples, bool Closed)>();
        foreach (var (side, flags) in spec.Edges)
        {
            var (samples, closed) = Boundary(grid, side);
            var outward = Vector3.Zero;
            foreach (var s in samples) outward += Outward(s);
            var cls = ClassifyEdge(new EdgeFacts(grid.Part, closed, outward, samples.Average(s => s.S), flags));
            edges.Add((cls, flags.Suffix, samples, closed));
        }
        foreach (var e in edges)
        {
            // A named suffix wins (blade.L, rim.inner); otherwise the unnamed edges of one class are numbered in the
            // spec's side order, and a class met once is the bare class (edge.hem, edge.lower).
            var same = edges.Where(x => x.Class == e.Class && x.Suffix is null).ToList();
            var name = e.Suffix is { } suffix ? $"{e.Class}.{suffix}"
                     : same.Count == 1 ? e.Class : $"{e.Class}.{same.IndexOf(e)}";
            anchors.Add(new FieldAnchor(GearGrammar.AnchorKind.Edge, name, e.Class, e.Closed, 0, Rearc(e.Samples)));
        }
        foreach (var l in spec.Lines)
        {
            var samples = new List<AnchorSample>(rows);
            for (var r = 0; r < rows; r++) samples.Add(GridAt(grid, grid.S[r], l.Theta));
            for (var r = 0; r < rows; r++)
            {
                var d = r + 1 < rows ? samples[r + 1].P - samples[r].P : samples[r].P - samples[r - 1].P;
                samples[r] = samples[r] with { T = Unit(d - samples[r].N * d.Dot(samples[r].N), PerpendicularTo(samples[r].N)) };
            }
            anchors.Add(new FieldAnchor(l.Kind, l.Name, l.Kind == GearGrammar.AnchorKind.Edge ? l.EdgeClass : null, false, 0, Rearc(samples)));
        }
        foreach (var l in spec.Loops)
        {
            var samples = new List<AnchorSample>(cols);
            for (var c = 0; c < cols; c++) samples.Add(GridAt(grid, l.S, grid.Theta[c]));
            for (var c = 0; c < cols; c++)
            {
                var next = c + 1 < cols ? samples[c + 1].P : grid.ClosedTheta ? samples[0].P : samples[c].P + (samples[c].P - samples[c - 1].P);
                var d = next - samples[c].P;
                samples[c] = samples[c] with { T = Unit(d - samples[c].N * d.Dot(samples[c].N), PerpendicularTo(samples[c].N)) };
            }
            anchors.Add(new FieldAnchor(l.Kind, l.Name, l.Kind == GearGrammar.AnchorKind.Edge ? l.EdgeClass : null, grid.ClosedTheta, 0, Rearc(samples)));
        }
        foreach (var pt in spec.Points)
        {
            var s = GridAt(grid, pt.S, pt.Theta);
            var along = GridAt(grid, pt.S, pt.Theta + 1f).P - s.P;
            s = s with { T = Unit(along - s.N * along.Dot(s.N), PerpendicularTo(s.N)) };
            anchors.Add(new FieldAnchor(GearGrammar.AnchorKind.Point, pt.Name, null, false, 0, [s]));
        }
        if (spec.Face is { } faceName)
        {
            var samples = new List<AnchorSample>(rows * cols);
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++)
                {
                    var i = r * cols + c;
                    var next = c + 1 < cols ? grid.P[i + 1] : grid.P[i] + (grid.P[i] - grid.P[i - 1]);
                    var d = next - grid.P[i];
                    var n = Unit(grid.N[i], new Vector3(0, 1, 0));
                    samples.Add(new AnchorSample(grid.P[i], n, Unit(d - n * d.Dot(n), PerpendicularTo(n)), grid.Part, grid.S[r], grid.Theta[c], 0));
                }
            anchors.Add(new FieldAnchor(GearGrammar.AnchorKind.Face, faceName, null, false, cols, samples));
        }
        return new Field(hostId, anchors);
    }

    /// <summary>One boundary of a grid, ordered so it runs with the face on its left (T x N points away from the face).</summary>
    private static (List<AnchorSample> Samples, bool Closed) Boundary(SurfaceGrid g, GridSide side)
    {
        var rows = g.S.Count;
        var cols = g.Theta.Count;
        var list = new List<AnchorSample>();
        bool closed;
        int Idx(int r, int c) => r * cols + c;
        if (side is GridSide.S0 or GridSide.S1)
        {
            var r = side == GridSide.S0 ? 0 : rows - 1;
            var inward = side == GridSide.S0 ? 1 : rows - 2;
            for (var c = 0; c < cols; c++)
            {
                var n = Unit(g.N[Idx(r, c)], new Vector3(0, 1, 0));
                var o = g.P[Idx(r, c)] - g.P[Idx(inward, c)];
                o = Unit(o - n * o.Dot(n), PerpendicularTo(n));
                list.Add(new AnchorSample(g.P[Idx(r, c)], n, Unit(n.Cross(o), PerpendicularTo(n)), g.Part, g.S[r], g.Theta[c], 0));
            }
            closed = g.ClosedTheta;
        }
        else
        {
            var c = side == GridSide.Theta0 ? 0 : cols - 1;
            var inward = side == GridSide.Theta0 ? 1 : cols - 2;
            for (var r = 0; r < rows; r++)
            {
                var n = Unit(g.N[Idx(r, c)], new Vector3(0, 1, 0));
                var o = g.P[Idx(r, c)] - g.P[Idx(r, inward)];
                o = Unit(o - n * o.Dot(n), PerpendicularTo(n));
                list.Add(new AnchorSample(g.P[Idx(r, c)], n, Unit(n.Cross(o), PerpendicularTo(n)), g.Part, g.S[r], g.Theta[c], 0));
            }
            closed = false;
        }
        // The samples must run along T: reverse when they were collected against it. A closed loop reversed still
        // STARTS at the grid's first column (c0, c(n-1), ..., c1): a loop's start is where its pitched run lays its
        // first slot, so a mirrored twin's loop, which runs the other way, starts at the mirror of this one's start and
        // their slots coincide (MirrorSlot).
        if (list.Count > 1 && (list[1].P - list[0].P).Dot(list[0].T) < 0)
        {
            list.Reverse();
            if (closed)
            {
                var first = list[^1];
                list.RemoveAt(list.Count - 1);
                list.Insert(0, first);
            }
        }
        return (list, closed);
    }

    /// <summary>A grid sample at (s, theta) by bilinear interpolation (theta wraps on a closed grid).</summary>
    private static AnchorSample GridAt(SurfaceGrid g, float s, float theta)
    {
        var rows = g.S.Count;
        var cols = g.Theta.Count;
        var r0 = 0;
        while (r0 < rows - 2 && s > g.S[r0 + 1]) r0++;
        var r1 = r0 + 1;
        var tr = Math.Clamp((s - g.S[r0]) / Math.Max(1e-9f, g.S[r1] - g.S[r0]), 0f, 1f);
        var th = theta;
        if (g.ClosedTheta)
        {
            var lo = g.Theta[0];
            th = (float)(lo + Wrap360(th - lo));
        }
        int c0, c1;
        float tc;
        if (g.ClosedTheta && th > g.Theta[cols - 1])
        {
            (c0, c1) = (cols - 1, 0);
            var span = 360 - (g.Theta[cols - 1] - g.Theta[0]);
            tc = Math.Clamp((th - g.Theta[cols - 1]) / Math.Max(1e-9f, span), 0f, 1f);
        }
        else
        {
            c0 = 0;
            while (c0 < cols - 2 && th > g.Theta[c0 + 1]) c0++;
            c1 = c0 + 1;
            tc = Math.Clamp((th - g.Theta[c0]) / Math.Max(1e-9f, g.Theta[c1] - g.Theta[c0]), 0f, 1f);
        }
        Vector3 P(int r, int c) => g.P[r * cols + c];
        Vector3 N(int r, int c) => g.N[r * cols + c];
        var p = P(r0, c0).Lerp(P(r0, c1), tc).Lerp(P(r1, c0).Lerp(P(r1, c1), tc), tr);
        var n = Unit(N(r0, c0).Lerp(N(r0, c1), tc).Lerp(N(r1, c0).Lerp(N(r1, c1), tc), tr), new Vector3(0, 1, 0));
        return new AnchorSample(p, n, PerpendicularTo(n), g.Part, s, (float)Wrap360(th), 0);
    }

    // ==== the ten shared emitters (spec 3.7.5; D172: a kind is behaviour, its variants are rows) ==============

    /// <summary>Registers the ten shared kinds' generic emitters, each with its placement traits.</summary>
    private static void RegisterSharedEmitters(EmitterTable t)
    {
        // The kinds by their place in the closed vocabulary (GearGrammar.ModuleKinds, spec 3.7.5's order), never as
        // literals: the strap kind shares its word with its own band variant, and T92 forbids a variant word here.
        var k = GearGrammar.ModuleKinds;
        t.Add(k[0], EmitRivet, new KindTraits(InstanceForm.Point, ["R", "rOverPitch*pitch", "size"]) { SizeIsRadius = true });
        t.Add(k[1], EmitRoll, new KindTraits(InstanceForm.Line, ["d", "size"]));
        t.Add(k[2], EmitRidge, new KindTraits(InstanceForm.Line, ["height", "proud", "fluteHeight", "size"]));
        t.Add(k[3], EmitEdgeProfile, new KindTraits(InstanceForm.Line, ["depth", "silDepthMin", "size"]));
        t.Add(k[4], EmitEngrave, new KindTraits(InstanceForm.Region, ["line", "size"]));
        t.Add(k[5], EmitInlay, new KindTraits(InstanceForm.Region, ["wire", "size", "line"]));
        t.Add(k[6], EmitStrap, new KindTraits(InstanceForm.Line, ["width", "size"]));
        t.Add(k[7], EmitStitch, new KindTraits(InstanceForm.Region, ["dash", "size"]));
        t.Add(k[8], EmitCrest, new KindTraits(InstanceForm.Line, ["height", "size", "beadR*2"]));
        t.Add(k[9], EmitSetting, new KindTraits(InstanceForm.Point, ["R", "rMin", "size"]) { SizeIsRadius = true });
    }

    /// <summary>What every emitter reads from its input: the params view, the scale, the tier, the parts' id prefix.</summary>
    private sealed class EmitCtx
    {
        public readonly EmitInput In;
        public readonly ParamView P;
        public readonly float Scale;
        public readonly int Tier;

        public EmitCtx(EmitInput input)
        {
            In = input;
            P = new ParamView(input.Call.Params, input.SizeBlock, input.Host.Tier) { Cfg = input.Cfg };
            Scale = input.Host.Block == GearGrammar.SizeBlock.Worn ? input.Host.Scale : 1f;
            Tier = input.Host.Tier;
        }

        public string Id(ModuleInstance i, string part)
            => $"{In.Host.Id}.{i.Module}.{i.Anchor}.{In.ChildDepth}.{i.Index}{(part.Length > 0 ? "." + part : "")}";

        public string? Rides(int k) => k < In.At.Count ? RidesFor(In.Host, In.At[k]) : null;

        /// <summary>The budget units of the instance being emitted (<see cref="ModuleInstance.Units"/>), reset to 1 for
        /// each instance; a per-station or per-tab kind sets it.</summary>
        public int Units = 1;

        public double Num(JsonNode? n) => NumOrTierRow(n, Tier, In.Cfg) ?? 0;
    }

    /// <summary>Applies an emitter body to every placed instance (the one loop every emitter shares).</summary>
    private static IReadOnlyList<ModuleInstance> EachInstance(EmitInput input,
        Func<EmitCtx, ModuleInstance, int, (List<JsonObject> Parts, List<InkRegion> Ink, List<FieldAnchor> Published)> body)
    {
        var ctx = new EmitCtx(input);
        var list = new List<ModuleInstance>(input.Placed.Count);
        for (var k = 0; k < input.Placed.Count; k++)
        {
            var inst = input.Placed[k];
            ctx.Units = 1;
            var (parts, ink, pub) = body(ctx, inst, k);
            list.Add(inst with { Parts = parts, Ink = ink, Published = pub, Units = ctx.Units });
        }
        return list;
    }

    /// <summary>A part, finished, or nothing when the instance is geometry at no level or rides no known joint. The
    /// builder then finds an instance with a level mask and no parts after its emitter returns, says it in one notice per
    /// run (naming the part with no joint, or the variant row that drew nothing) and clears its mask: never silent.</summary>
    private static void AddPart(List<JsonObject> parts, EmitCtx c, ModuleInstance i, int k, string part, JsonObject geometry, string swatch)
        => AddPart(parts, c, i, k, part, geometry, swatch, i.Lods);

    /// <summary>A part meshed at only some of its instance's levels (<paramref name="lods"/>, a subset of the instance's
    /// mask, in canonical order): a level-specific form of one instance.</summary>
    private static void AddPart(List<JsonObject> parts, EmitCtx c, ModuleInstance i, int k, string part, JsonObject geometry,
                                string swatch, string lods)
    {
        if (lods.Length == 0) return;
        var rides = c.Rides(k);
        if (rides is null) return;
        parts.Add(Finish(geometry, c.Id(i, part), rides, swatch, lods));
    }

    private static string Cap(CapKind k) => Lower(k);

    /// <summary>A loft along a polyline: ctrl, a constant section (a along the frame's reference, b across), its
    /// superellipse exponent, the frame seeded by <paramref name="refVec"/>, and its caps.</summary>
    private static JsonObject LoftAlong(IReadOnlyList<Vector3> ctrl, double a, double b, double? superN, Vector3 refVec, CapKind start, CapKind end)
    {
        var o = new JsonObject
        {
            ["kind"] = "loft",
            ["ctrl"] = new JsonArray(ctrl.Select(p => (JsonNode)V3(p)).ToArray()),
            ["prof"] = new JsonArray(new JsonArray(0.0, R6(a), R6(b)), new JsonArray(1.0, R6(a), R6(b))),
            ["caps"] = new JsonArray(Cap(start), Cap(end)),
            ["frame"] = Lower(FrameMode.Rmf),
            ["ref"] = V3(refVec),
        };
        if (superN is { } n) o["superN"] = R6(n);
        return o;
    }

    /// <summary>The sampled points of a placed line, resampled at most <paramref name="step"/> apart (a closed line repeats
    /// its first two points, so the loft's ends overlap by one station and the loop never shows a seam).</summary>
    private static List<AnchorSample> Stations(FieldAnchor line, double step, double turnDeg)
    {
        var total = TotalArc(line);
        var list = new List<AnchorSample>();
        if (line.Samples.Count == 1 || total <= 1e-6f)
        {
            list.Add(line.Samples[0]);
            return list;
        }
        // The ceiling forgives a float sum's last bits (a 0.2 edge at a 0.02 step is 10 steps, not 11).
        var n = Math.Max(line.Closed ? 8 : 2, (int)Math.Ceiling(total / Math.Max(step, 1e-4) - 1e-4) + (line.Closed ? 0 : 1));
        // Turning: never more than turnDeg between two stations (a roll round a tight curve keeps its section).
        if (turnDeg > 0)
        {
            var turn = 0.0;
            for (var i = 1; i < line.Samples.Count; i++)
                turn += Math.Acos(Math.Clamp(line.Samples[i - 1].T.Dot(line.Samples[i].T), -1f, 1f)) * 180 / Math.PI;
            n = Math.Max(n, (int)Math.Ceiling(turn / turnDeg) + 1);
        }
        for (var k = 0; k < n; k++)
            list.Add(SampleAtArc(line, (float)(line.Closed ? total * k / n : total * k / (n - 1))));
        if (line.Closed)
        {
            list.Add(list[0]);
            list.Add(list[1]);
        }
        return list;
    }

    // ---- rivet: a revolve profile seated AT a point (rows: dome, flat, pyramid, ...; D172) -------------------

    /// <summary>
    /// The rivet head (spec 3.7.5): the variant's revolve profile <c>[[r, h], ...]</c> (r a fraction of the head radius R,
    /// h of its height H = <c>hOverR</c> x R, a number or a tier row such as <c>tipRatio.crest</c>), rooted 0.4 R inside
    /// its seat (spec 3.9.6's interface rule). A profile whose innermost radius is above 0 is a RING (an eyelet, a
    /// breath): a torus-section loft round the axis, with the variant's <c>core</c> role (a void) as a flush disc inside;
    /// <c>facets</c> makes it a faceted pyramid; <c>petals</c> adds that many lobes round the head (a rosette), lower by
    /// <c>petalDepth</c>. Painted, it is a dot row (the <c>pearl</c> motif) in the dark ink role.
    ///
    /// FW5 (review-2 note N20; D190, D120): WHEN <c>hOverR</c> NAMES A TIER ROW, THE ROW IS A SHAPE RATIO AT A CONSTANT
    /// HEIGHT. The <c>point</c> head's row (<c>tipRatio.crest</c>, T1 1.0 -> T4 2.0) used to multiply the height - a T4
    /// point twice as tall on the same base, so every point on a rim grew outward with tier, against the owner's "closer
    /// and sharper, not bigger" and D120's length law (a free child grows at most 10%). Now the head keeps the height of
    /// its T1 shape for its placed size (H = R0 x row[T1], R0 the placed size the density law and the seat read: a worn
    /// rivet's is rOverPitch x the pitch, already smaller as a higher tier sets the rows closer) and the tier narrows its
    /// base: R = H / row[t], so H / R IS the row at every tier and H / R0 never moves. A numeric <c>hOverR</c> (dome, flat, stud) is a shape
    /// as before, byte for byte.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitRivet(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var v = input.VariantRow;
        var R = (double)i.Size;
        double H;
        if (SharpnessRow(v["hOverR"]) is { } sharpRow)
        {
            H = TierQuality.Number(sharpRow, GearGrammar.MinTier, input.Cfg) * R;
            R = H / TierQuality.Number(sharpRow, c.Tier, input.Cfg);
        }
        else H = c.Num(v["hOverR"]) * R;
        // QUESTIONS 10 (b) stop-gap: the size block's reliefMax caps the standing height (ReliefCap), never the footprint.
        if (ReliefCap(c) is { } capH) H = Math.Min(H, capH);
        var root = RivetRootFraction * R;
        var n = i.N;
        var t = i.T;
        var x = t.Cross(n);
        var rows = (v["revolve"] as JsonArray ?? []).OfType<JsonArray>()
            .Select(a => (r: NumOf(a[0], c.Tier) ?? 0, h: NumOf(a[1], c.Tier) ?? 0)).ToList();
        if (i.Lods.Length > 0 && rows.Count >= 2 && R > 0)
        {
            var facets = NumOf(v["facets"], c.Tier);
            var rIn = rows.Min(q => q.r);
            if (facets is { } f && f >= 3)
            {
                AddPart(parts, c, i, k, "", new JsonObject
                {
                    ["kind"] = "facet", ["center"] = V3(i.P - n * (float)(root / 2)), ["rot"] = Euler(t, n, t.Cross(n)),
                    ["sides"] = Math.Round(f), ["radius"] = R6(R), ["halfDepth"] = R6(root / 2), ["tip"] = new JsonArray(R6(H), 0.0),
                }, i.Role);
            }
            else if (rIn > 0)
            {
                // A ring head: the section's centre circle at the mean radius, its half-height covering root to H.
                var rho = R * (1 + rIn) / 2;
                var ctrl = new List<Vector3>();
                const int stations = 16;
                for (var q = 0; q <= stations + 1; q++)
                {
                    var ang = Math.Tau * q / stations;
                    ctrl.Add(i.P + n * (float)((H - root) / 2) + (t * (float)Math.Cos(ang) + x * (float)Math.Sin(ang)) * (float)rho);
                }
                AddPart(parts, c, i, k, "", LoftAlong(ctrl, (H + root) / 2, R * (1 - rIn) / 2, null, n, CapKind.Flat, CapKind.Flat), i.Role);
                if (WordOf(v["core"], c.Tier) is { } core)
                    AddPart(parts, c, i, k, "core", new JsonObject
                    {
                        ["kind"] = "blob", ["center"] = V3(i.P - n * (float)(root / 2)),
                        ["radii"] = new JsonArray(R6(R * rIn), R6(root / 2 + root * CoreProud), R6(R * rIn)), ["e"] = 2.0,
                        ["rot"] = Euler(t, n, t.Cross(n)),
                    }, core);
            }
            else
            {
                // A solid head: the profile, by height, as loft keys from the buried root to the top.
                var byH = rows.GroupBy(q => q.h).Select(g => (h: g.Key, r: g.Max(q => q.r))).OrderBy(q => q.h).ToList();
                var len = root + H;
                var prof = new JsonArray(new JsonArray(0.0, R6(byH[0].r * R), R6(byH[0].r * R)));
                foreach (var (h, r) in byH)
                {
                    var tt = (root + h * H) / len;
                    var rr = Math.Max(r, TipFloor) * R;
                    prof.Add(new JsonArray(R6(tt), R6(rr), R6(rr)));
                }
                var tip = byH[^1].r <= 0 ? CapKind.Point : CapKind.Flat;
                AddPart(parts, c, i, k, "", new JsonObject
                {
                    ["kind"] = "loft", ["ctrl"] = new JsonArray(V3(i.P - n * (float)root), V3(i.P + n * (float)H)),
                    ["prof"] = prof, ["caps"] = new JsonArray(Cap(CapKind.Flat), Cap(tip)), ["frame"] = Lower(FrameMode.Rmf), ["ref"] = V3(t),
                }, i.Role);
            }
            if (NumOf(v["petals"], c.Tier) is { } petals && petals >= 2)
            {
                var depth = NumOf(v["petalDepth"], c.Tier) ?? 0;
                var lobes = (int)Math.Round(petals);
                var across = R * Math.Sin(Math.PI / lobes);
                for (var q = 0; q < lobes; q++)
                {
                    var ang = Math.Tau * q / lobes;
                    var dir = (t * (float)Math.Cos(ang) + x * (float)Math.Sin(ang)).Normalized();
                    AddPart(parts, c, i, k, $"petal{q}", new JsonObject
                    {
                        ["kind"] = "blob", ["center"] = V3(i.P + dir * (float)(R * PetalCentre)),
                        ["radii"] = new JsonArray(R6(R * (1 - PetalCentre)), R6(H * (1 - depth)), R6(across)), ["e"] = 2.0,
                        ["rot"] = Euler(dir, n, dir.Cross(n)),
                    }, i.Role);
                }
            }
        }
        if (k == 0 && HasInk(i.Ladder, input.Host.Block))
        {
            var kind = RegionFor(input.Anchor.Kind);
            ink.Add(input.Anchor.Kind == GearGrammar.AnchorKind.Point
                ? InkAround(input, input.At[k], Region(2), MotifPearl, "ink.dark", Math.Max(input.Pitch, 2 * R), 1, R)
                : InkAlong(input, kind, MotifPearl, "ink.dark", Math.Max(input.Pitch, 2 * R), 1, 0, R));
        }
        return (parts, ink, []);
    });

    /// <summary>Spec 3.9.6's interface rules: a rivet sits 0.4 R inside its seat, a roll 0.3 of its radius, a finial
    /// and a crest 0.25 (their rows carry <c>rootIn</c>).</summary>
    private const double RivetRootFraction = 0.4, RollRootFraction = 0.3;

    /// <summary>
    /// A DATED STOP-GAP (the owner, 2026-11-28, QUESTIONS 10 (b); review2 N-S2-24 (3)): the standing height a relief
    /// emitter may not pass on this host - its size block's <c>reliefMax</c> times the gear scale (detail is gear-sized,
    /// D173) - or null where the block sets none. W9's law is "relief at most 0.001, and only at the closest level", and the
    /// film rung that replaces relief draws nothing visible yet (no film shader term, no dot motif: request W9-5), so the
    /// heavy figure's rivets, roll bands and straps vanished at eye4. Until film draws, the shared rows of exactly those
    /// three modules stand relief again at LOD-H, capped at the mesher's DETAIL floor (BodyGeometry.HalfMinDefault, 0.002:
    /// the least relief a DETAIL part can stand, request W9-1 item 6), so a detail changes its form by distance and never
    /// its presence. It is a SIZE-BLOCK KEY, not a module list: any row's worn or held block may carry it, and the held
    /// blocks set none (held V relief is the held lane's). Read by EmitRivet (a head's H), EmitRoll (its proud) and
    /// EmitStrap (a band's thickness). W11 makes film draw (N-S2-24 (5)), then deletes the three rows' reliefMax and their
    /// LOD-H relief; DetailLevelsTests.TheStopGapReliefSitsAtTheMesherFloorOnExactlyThreeRows holds the key to the floor and
    /// to those rows meanwhile.
    /// </summary>
    private static double? ReliefCap(EmitCtx c) => c.P.Num(ReliefMaxKey) is { } m ? m * c.Scale : null;

    /// <summary>The size-block key of the stop-gap relief cap (<see cref="ReliefCap"/>).</summary>
    public const string ReliefMaxKey = "reliefMax";

    /// <summary>A revolve profile's tip is never a zero radius (the loft's last key): this fraction of R, under a point cap.</summary>
    private const double TipFloor = 0.02;

    /// <summary>A rivet's void core stands this fraction of its root above the seat, so the dark disc shows flush.</summary>
    private const double CoreProud = 0.1;

    /// <summary>A rosette's lobes sit at this fraction of the head radius (their radius the rest of it).</summary>
    private const double PetalCentre = 0.6;

    /// <summary>An INK region kind by index (border 0, band 1, field 2): spelled through the vocabulary, because the
    /// engrave variants carry the same three words and T92 forbids a variant word as a literal here.</summary>
    private static string Region(int index) => GearGrammar.InkRegionKinds[index];

    /// <summary>The region kind INK takes on an anchor kind: a border along an EDGE, a field over a FACE or round a
    /// POINT, a band along a ring, seam or path.</summary>
    private static string RegionFor(GearGrammar.AnchorKind kind) => kind switch
    {
        GearGrammar.AnchorKind.Edge => Region(0),
        GearGrammar.AnchorKind.Face or GearGrammar.AnchorKind.Point => Region(2),
        _ => Region(1),
    };

    // ---- roll: a cross-section ALONG an edge or ring ---------------------------------------------------------

    /// <summary>
    /// A roll (spec 3.7.5): the variant's superellipse section (<c>superN</c>, <c>aspect</c>; <c>count</c> rolls side by
    /// side <c>gap</c> apart) swept along the placed line at stations every <c>stationPlan</c> or
    /// <c>stationTurnDeg</c>, d across, standing at least <c>proudMin</c> proud (the layered gear's one bandMin) and rooted
    /// 0.3 of its radius into its seat. A <c>motif</c> on the variant (roped) is an INK border along it; where the ladder
    /// paints it, it is the <c>ink.edge</c> line. It publishes the line beside its inner side for its children (the
    /// stitch row, spec 3.7.5's stitch: "a child of roll").
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitRoll(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var v = input.VariantRow;
        var d = (double)i.Size;
        var aspect = NumOf(v["aspect"], c.Tier) ?? 1;
        var superN = NumOf(v["superN"], c.Tier);
        var count = Math.Max(1, (int)Math.Round(NumOf(v["count"], c.Tier) ?? 1));
        var gap = NumOf(v["gap"], c.Tier) ?? 0;
        var proud = Math.Max(d * aspect, (c.P.Num("proudMin") ?? 0) * c.Scale);
        // QUESTIONS 10 (b) stop-gap: the size block's reliefMax caps the standing height (ReliefCap), never the footprint: the roll keeps its width d as its painted band.
        var cap = ReliefCap(c);
        var capped = cap is not null;
        if (cap is { } capP) proud = Math.Min(proud, capP);
        var w = d / (count + gap * (count - 1));
        var root = RollRootFraction * w / 2;
        var line = input.Anchor;
        var step = (c.P.Num("stationPlan") ?? d * 2) * c.Scale;
        var stations = Stations(line, step, c.P.Num("stationTurnDeg") ?? 0);
        if (stations.Count < 2) stations = [stations[0] with { P = stations[0].P - stations[0].T * (float)w }, stations[0] with { P = stations[0].P + stations[0].T * (float)w }];
        c.Units = stations.Count * count;   // "8 per station" (spec 3.7.5), each roll of a double row its own
        for (var q = 0; q < count; q++)
        {
            var across = (q - (count - 1) / 2.0) * w * (1 + gap);
            var ctrl = stations.Select(s => s.P + s.N * (float)((proud - root) / 2) + Outward(s) * (float)across).ToList();
            // Capped, the roll's section is ROUND, its across radius its standing one: a flat section that a closed
            // rim's frame turns on its edge would stand its width d instead of its proud (S2.W9 pass 1's measure), and the
            // width d stays the band the film rung paints at LOD0.
            AddPart(parts, c, i, k, count > 1 ? $"r{q}" : "",
                    LoftAlong(ctrl, (proud + root) / 2, capped ? (proud + root) / 2 : w / 2, superN, stations[0].N,
                              line.Closed ? CapKind.Flat : CapKind.Round, line.Closed ? CapKind.Flat : CapKind.Round), i.Role);
        }
        var kind = RegionFor(line.Kind);
        if (WordOf(v["motif"], c.Tier) is { } motif)
            ink.Add(InkAlong(input, kind, motif, "ink.dark", d, 1, input.Inset, d / 2));
        if (HasInk(i.Ladder, input.Host.Block))
            ink.Add(InkAlong(input, kind, MotifLine, "ink.edge", 0, 1, input.Inset, d / 2));
        // The line beside the roll's inner side (toward the face), seated: its children's anchor.
        var inner = line.Samples.Select(s => SeatSample(input.Host.Seat, s with { P = s.P - Outward(s) * (float)(d / 2) })).ToList();
        var cls = line.Kind == GearGrammar.AnchorKind.Edge ? line.EdgeClass ?? EdgeClassOf(line) : null;
        var pub = new FieldAnchor(cls is null ? GearGrammar.AnchorKind.Path : GearGrammar.AnchorKind.Edge,
                                  $"{cls ?? line.Name}.inner", cls, line.Closed, 0, Rearc(inner));
        return (parts, ink, [pub]);
    });

    // ---- ridge: a cross-section ALONG a path, OVER a face (echo lines) or radiating from a point --------------

    /// <summary>
    /// A ridge (spec 3.7.5): the variant's section <c>[[x, h], ...]</c> (x across in -1..1, h up in 0..1) cut into its
    /// humps (between zeros of h), each hump a loft along the line with a superellipse of the same fill (a triangle is
    /// superN 1, a flat top higher), centred on the seat so its lower half roots in it. Width: the variant's
    /// <c>width</c> in the worn block's units x gearScale; a held host keeps the section's proportion, scaling it by its
    /// own height over the worn block's (<c>proud</c> / <c>fluteHeight</c>). From a POINT it radiates: <c>n</c> lines
    /// (else the pitch law round the mid circle) of <c>length</c>, each seated.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitRidge(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var v = input.VariantRow;
        var H = (double)i.Size;
        var widthScale = input.Host.Block == GearGrammar.SizeBlock.Worn
            ? c.Scale
            : (NumOf(input.SizeBlock["proud"], c.Tier) is { } hp && input.Row.Worn is { } worn && NumOf(worn["fluteHeight"], c.Tier) is { } wh && wh > 0 ? hp / wh : 1);
        var W = (NumOf(v["width"], c.Tier) ?? 0) * widthScale;
        var section = (v["section"] as JsonArray ?? []).OfType<JsonArray>()
            .Select(a => (x: NumOf(a[0], c.Tier) ?? 0, h: NumOf(a[1], c.Tier) ?? 0)).ToList();
        var humps = Humps(section);
        List<FieldAnchor> lines;
        if (input.Anchor.Kind == GearGrammar.AnchorKind.Point)
        {
            var len = c.P.Num("length") is { } given ? given * c.Scale : Math.Max(input.Pitch, W) * 2;
            var n = c.P.Num("n") is { } nn ? (int)Math.Round(nn)
                  : input.Pitch > 0 ? Math.Max(3, (int)Math.Floor(Math.PI * len / input.Pitch)) : RadiateDefault;
            lines = Radiate(input.Host, input.At[k], n, len);
        }
        else lines = [input.Anchor];
        if (i.Lods.Length > 0 && W > 0 && H > 0)
            for (var li = 0; li < lines.Count; li++)
            {
                var stations = Stations(lines[li], Math.Max(W, H) * 2, 0);
                if (stations.Count < 2) continue;
                for (var hi = 0; hi < humps.Count; hi++)
                {
                    var (xc, half, peak, superN) = humps[hi];
                    // W9 (request ARfix2-1 item 1): THE SECTION FOLLOWS ITS HOST. Each hump's centre line is seated on the
                    // host (a flute off the line stands on the plate, not in the line's tangent plane), and its flat
                    // half-width is capped where the host falls away beneath it (HostFollowingHalf): a 0.16-wide keel laid
                    // flat on a torso of radius 0.12 stood its flanks 0.023 off the plate, the staves of ARfix2's pictures.
                    var ctrlSeats = stations.Select(s => SeatSample(input.Host.Seat, s with { P = s.P + Outward(s) * (float)(xc * W / 2) })).ToList();
                    var b = HostFollowingHalf(input.Host.Seat, ctrlSeats, half * W / 2);
                    if (b <= 0) continue;
                    AddPart(parts, c, i, k, $"l{li}h{hi}",
                            LoftAlong(ctrlSeats.Select(s => s.P).ToList(), peak * H, b, superN, stations[0].N,
                                      lines[li].Closed ? CapKind.Flat : CapKind.Round, lines[li].Closed ? CapKind.Flat : CapKind.Round), i.Role);
                }
            }
        if (HasInk(i.Ladder, input.Host.Block))
        {
            // Painted, a ridge is its light crest line (ink.lift); radiating from a point it is the radial fan motif
            // over the disc its arms cover, so the far read keeps the star.
            if (input.Anchor.Kind == GearGrammar.AnchorKind.Point)
                ink.Add(InkAround(input, input.At[k], Region(2), MotifFan, "ink.lift", 0, 1,
                                  lines.Count > 0 ? TotalArc(lines[0]) : W));
            else
            {
                // W9 (request FW6-2 item 2): each hump paints ITS CREST - a band centred on the hump's own crest line and
                // as wide as the hump is above half its peak (CrestShare of its half-width), never the whole flute: the
                // flute-wide bands overlapped four neighbours at the T4 pitch and read as one ink.lift slab.
                foreach (var (xc, half, _, superN) in humps)
                {
                    var crest = half * W / 2 * CrestShare(superN);
                    if (crest <= 0) continue;
                    var along = Math.Abs(xc) < 1e-9 ? input
                              : input with { Anchor = input.Anchor with { Samples = Rearc(input.Anchor.Samples.Select(s => SeatSample(input.Host.Seat, s with { P = s.P + Outward(s) * (float)(xc * W / 2) })).ToList()) } };
                    ink.Add(InkAlong(along, RegionFor(input.Anchor.Kind), MotifLine, "ink.lift", 0, 1, 0, crest));
                }
            }
        }
        return (parts, ink, []);
    });

    /// <summary>
    /// W9 (request FW6-2 item 2): the share of a superellipse hump's half-width that stands above half its peak - its
    /// CREST, the light line a painted ridge draws: (1 - 0.5^n)^(1/n) (a triangle, n 1, is one half; a flat top, n 10,
    /// nearly all of it). Read from the hump's own exponent, so a row's section decides its painted width too.
    /// </summary>
    public static double CrestShare(double superN)
        => superN > 0 ? Math.Pow(1 - Math.Pow(0.5, superN), 1 / superN) : 0.5;

    /// <summary>
    /// W9 (request ARfix2-1 item 1, its option "cap the section's flat width by the host's curvature"): the largest
    /// half-width, at most <paramref name="half"/>, at which a flat section laid across each seated station departs from
    /// the host by no more than <see cref="SweepSeatGap"/> at its flanks (the seat gap every placed relief stands within;
    /// the host's own signed distance at the flank points, so the curvature is read, never assumed). A flat face keeps the
    /// full width; a curved torso narrows a wide keel to what lies on it. Bisection in a fixed number of steps:
    /// deterministic.
    /// </summary>
    private static double HostFollowingHalf(ISeatSurface seat, IReadOnlyList<AnchorSample> stations, double half)
    {
        bool Lies(double b)
        {
            foreach (var s in stations)
            {
                var side = Outward(s) * (float)b;
                if (seat.Distance(s.P + side) > SweepSeatGap || seat.Distance(s.P - side) > SweepSeatGap) return false;
            }
            return true;
        }
        if (half <= 0 || Lies(half)) return half;
        double lo = 0, hi = half;
        for (var step = 0; step < HostFollowSteps; step++)
        {
            var mid = (lo + hi) / 2;
            if (Lies(mid)) lo = mid;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>The bisection steps of <see cref="HostFollowingHalf"/>: 12 halvings put the cap within 1/4096 of the
    /// section's half-width.</summary>
    private const int HostFollowSteps = 12;


    /// <summary>A radiating ridge with no count and no pitch is a cross of this many arms (the smallest symmetric
    /// star; a call that wants another writes <c>n</c>).</summary>
    private const int RadiateDefault = 4;

    /// <summary>The humps of a section: (centre x, half-width, peak h, superN of the same fill), in x order.</summary>
    private static List<(double Xc, double Half, double Peak, double SuperN)> Humps(List<(double x, double h)> section)
    {
        var humps = new List<(double, double, double, double)>();
        var sorted = section.OrderBy(p => p.x).ToList();
        var start = -1;
        for (var i = 0; i < sorted.Count; i++)
        {
            var zero = sorted[i].h <= 1e-9;
            if (start < 0 && !zero) start = Math.Max(0, i - 1);
            if (start >= 0 && (zero || i == sorted.Count - 1))
            {
                var seg = sorted.GetRange(start, i - start + 1);
                var (x0, x1) = (seg[0].x, seg[^1].x);
                var peak = seg.Max(p => p.h);
                double area = 0;
                for (var j = 1; j < seg.Count; j++) area += (seg[j].x - seg[j - 1].x) * (seg[j].h + seg[j - 1].h) / 2;
                var width = x1 - x0;
                if (width > 1e-9 && peak > 1e-9)
                    humps.Add(((x0 + x1) / 2, width / 2, peak, SuperNOfFill(area / (width * peak))));
                start = zero ? -1 : start;
                if (zero && i < sorted.Count - 1 && sorted[i + 1].h > 1e-9) start = i;
            }
        }
        return humps;
    }

    /// <summary>
    /// The superellipse exponent whose upper half fills <paramref name="fill"/> of its bounding box: f(n) =
    /// Gamma(1 + 1/n)^2 / Gamma(1 + 2/n), tabulated (f(1) = 1/2, the triangle; f(2) = pi/4; f(10) = 0.986, a flat top) and
    /// inverted by linear interpolation, so a cross-section row reads as the loft that has its area. No transcendental at
    /// run time: the bytes are the same everywhere.
    /// </summary>
    private static double SuperNOfFill(double fill)
    {
        (double F, double N)[] table =
        [
            (0.353328, 0.75), (0.5, 1), (0.606786, 1.25), (0.684463, 1.5), (0.785398, 2), (0.845234, 2.5),
            (0.883319, 3), (0.927037, 4), (0.963811, 6), (0.985732, 10),
        ];
        if (fill <= table[0].F) return table[0].N;
        for (var i = 1; i < table.Length; i++)
            if (fill <= table[i].F)
                return table[i - 1].N + (table[i].N - table[i - 1].N) * (fill - table[i - 1].F) / (table[i].F - table[i - 1].F);
        return table[^1].N;
    }

    /// <summary>n lines radiating from a seated point across its surface, each <paramref name="length"/> long, seated.</summary>
    private static List<FieldAnchor> Radiate(PlacedForm host, AnchorSample at, int n, double length)
    {
        var lines = new List<FieldAnchor>(n);
        var x = at.T.Cross(at.N);
        const int steps = 6;
        for (var q = 0; q < n; q++)
        {
            var ang = Math.Tau * q / n;
            var dir = (at.T * (float)Math.Cos(ang) + x * (float)Math.Sin(ang)).Normalized();
            var samples = new List<AnchorSample>(steps + 1);
            for (var s = 0; s <= steps; s++)
                samples.Add(SeatSample(host.Seat, at with { P = at.P + dir * (float)(length * s / steps), T = dir }));
            lines.Add(new FieldAnchor(GearGrammar.AnchorKind.Path, $"radial.{q}", null, false, 0, Rearc(samples)));
        }
        return lines;
    }

    // ---- edgeProfile: a periodic 1D profile ALONG an edge ----------------------------------------------------

    /// <summary>
    /// An edge profile (spec 3.7.5): the variant's periodic profile <c>[[u, depth], ...]</c> repeated a whole number of
    /// times along the edge (the period: the call's <c>pitch</c>, else the block's - a hanging panel's
    /// <c>panelPitch</c>, any other worn asset's <c>shellPitchMin</c>, a held rim twice its depth), each tab tapered by
    /// <c>taper</c> toward the run's ends (the side seams), drawn as one membrane of spars from 0.25 of the depth inside
    /// the edge out to depth x profile beyond it. SIL or RELIEF by depth (byDepth); a variant row marked <c>ink</c>
    /// (pinked) is a painted border at the period.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitEdgeProfile(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var v = input.VariantRow;
        var depth = (double)i.Size;
        var line = input.Anchor;
        var L = TotalArc(line);
        double pitch;
        if (c.P.Num("pitch") is { } cp) pitch = cp * c.Scale;
        else if (input.Host.Block == GearGrammar.SizeBlock.Worn)
            pitch = (input.Host.Kind == "hang" ? c.P.Num("panelPitch") : c.P.Num("shellPitchMin")) * c.Scale ?? depth * 2;
        else pitch = depth * 2;
        var periods = Math.Max(1, (int)Math.Round(L / Math.Max(pitch, 1e-6)));
        var p = L / periods;
        c.Units = periods;   // "~6 per tab" (spec 3.7.5)
        var taper = line.Closed ? 0 : c.P.Num("taper") ?? 0;
        var profile = (v["profile"] as JsonArray ?? []).OfType<JsonArray>()
            .Select(a => (u: NumOf(a[0], c.Tier) ?? 0, d: NumOf(a[1], c.Tier) ?? 0)).OrderBy(q => q.u).ToList();
        if (i.Lods.Length > 0 && profile.Count >= 2 && depth > 0)
        {
            // One membrane PER TAB, its spars the profile's keys over that period: neighbouring tabs share their
            // boundary spar, so the edge is one sealed strip. A single membrane over the whole edge would be one sheet
            // whose distance the mesher scans triangle by triangle for every sample (MembranePart.Distance), so its
            // cost grows with the square of the edge's length: F2b measured a shield rim's scallop at 8-30 s per level
            // as one sheet. Per tab, each sheet is small and the whole edge costs what its tabs do.
            var root = depth * TabRootFraction;
            // Near levels (LOD-H, V, LOD0) draw every key of the profile; the far levels (LOD1, LOD2) draw only its
            // turning points (the ends and every key where the depth turns: a scallop's 7 keys become 3), the same
            // outline at a third of the membrane columns. A membrane is at least 6 rows of 4 columns per spar pair
            // on two layers, so a tab costs about 300 vertices at full keys whatever the level: a buckler's 19-tab rim
            // would spend 5,700 at LOD2 (F2b's measure), against a whole look's 1,400 there.
            var near = new string(i.Lods.Where(ch => ch is 'h' or 'v' or '0').ToArray());
            var far = new string(i.Lods.Where(ch => ch is '1' or '2').ToArray());
            var turning = TurningKeys(profile);
            var forms = turning.Count < profile.Count && near.Length > 0 && far.Length > 0
                ? new[] { (Keys: profile, Lods: near, Tag: ""), (Keys: turning, Lods: far, Tag: "f") }
                : [(Keys: profile, Lods: i.Lods, Tag: "")];
            foreach (var form in forms)
                for (var j = 0; j < periods; j++)
                {
                    var spars = new JsonArray();
                    foreach (var key in form.Keys)
                    {
                        var arc = (j + key.u) * p;
                        var s = SampleAtArc(line, (float)Math.Min(arc, L - (line.Closed ? 1e-5 : 0)));
                        var o = Outward(s);
                        var tf = L > 0 ? 1 - taper * Math.Abs(2 * Math.Min(arc, L) / L - 1) : 1;
                        var reach = Math.Max(depth * key.d * tf, MinSpar * depth);
                        spars.Add(new JsonArray(V3(s.P - o * (float)root), V3(s.P + o * (float)reach)));
                    }
                    AddPart(parts, c, i, k, $"t{form.Tag}{j}", new JsonObject
                    {
                        ["kind"] = "membrane", ["spars"] = spars, ["thickness"] = R6(Math.Max(depth * TabThickFraction, MinSpar * depth)),
                    }, i.Role, form.Lods);
                }
        }
        if (HasInk(i.Ladder, input.Host.Block))
            ink.Add(InkAlong(input, Region(0), MotifLine, "ink.dark", p, 1, 0, depth));
        return (parts, ink, []);
    });

    /// <summary>The turning keys of a periodic profile: both ends and every key where the depth stops rising or
    /// falling (a plateau keeps its two ends), so the far-level tab keeps the outline's every corner.</summary>
    private static List<(double u, double d)> TurningKeys(List<(double u, double d)> profile)
    {
        var keep = new List<(double u, double d)> { profile[0] };
        for (var q = 1; q < profile.Count - 1; q++)
        {
            var before = Math.Sign(profile[q].d - profile[q - 1].d);
            var after = Math.Sign(profile[q + 1].d - profile[q].d);
            if (before != after) keep.Add(profile[q]);
        }
        keep.Add(profile[^1]);
        return keep;
    }

    /// <summary>An edge profile's tab roots this fraction of its depth inside its edge, is this fraction of its depth
    /// thick, and never draws a spar shorter than the last fraction of it (a zero-depth key still seals the strip).</summary>
    private const double TabRootFraction = 0.25, TabThickFraction = 0.25, MinSpar = 0.05;

    // ---- engrave: INK borders, bands, fields and radials ------------------------------------------------------

    /// <summary>
    /// Engraving (spec 3.7.5, 3.7.6): INK only. The variant row names its region kind (<c>region</c>; <c>polar</c> a
    /// radial field round a point); the call names its motif (else <c>line</c>, or <c>fan</c> when polar), its role
    /// (else the row's <c>ink.dark</c>) and its inset. The period is the block's (<c>borderPeriod</c> for borders and
    /// bands, <c>fieldPeriod</c> for fields; a held block's <c>period</c>) under the density law (pitch1 / d(t)), so
    /// "every INK period follows d(t)" (T49).
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitEngrave(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var ink = new List<InkRegion>();
        if (!HasInk(i.Ladder, input.Host.Block)) return ([], ink, []);
        var v = input.VariantRow;
        var region = WordOf(v["region"], c.Tier) ?? Region(0);
        var polar = v["polar"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && pb;
        // W9: a VARIANT may name its motif (a.cordRow's rope), as a roll's roped variant does; the call's own wins.
        var motif = c.P.Word("motif") ?? WordOf(v["motif"], c.Tier) ?? (polar ? MotifFan : MotifLine);
        var key = region == Region(2) ? "fieldPeriod" : "borderPeriod";
        var basePeriod = (c.P.Num(key) ?? c.P.Num("period") ?? 0) * c.Scale;
        var period = basePeriod > 0 ? TierQuality.Pitch(basePeriod, c.Tier, input.Cfg) : 0;
        var inset = input.Anchor.Kind == GearGrammar.AnchorKind.Edge ? input.Inset : 0;
        if (input.Anchor.Kind == GearGrammar.AnchorKind.Point)
            ink.Add(InkAround(input, input.At[k], region, motif, i.Role, period, 1, Math.Max(period, i.Size) * 2));
        else
            ink.Add(InkAlong(input, region, motif, i.Role, period, 1, inset, input.Anchor.Kind == GearGrammar.AnchorKind.Face ? 0 : Math.Max(period, i.Size) / 2));
        return ([], ink, []);
    });

    // ---- inlay: INK fields and points; a relief wire at V ----------------------------------------------------

    /// <summary>
    /// Inlay (spec 3.7.5): the variant row names its ink role (<c>niello</c> dark, <c>bright</c> the players' bright-cut);
    /// INK over a face or round a point in the call's motif. Where the ladder makes it geometry (held V: "relief wire"),
    /// it is a wire of the block's <c>wire</c> thickness round the point (radius the call's <c>R</c>, else eight wires) or
    /// round the face's border.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitInlay(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var wire = (double)i.Size;
        var role = c.P.Word("role") ?? WordOf(input.VariantRow["role"], c.Tier) ?? i.Role;
        var motif = c.P.Word("motif") ?? MotifLine;
        var radius = (c.P.Num("R") is { } rr ? rr * c.Scale : wire * InlayRadiusWires);
        if (i.Lods.Length > 0 && wire > 0)
        {
            List<Vector3> ring;
            Vector3 refN;
            if (input.Anchor.Kind == GearGrammar.AnchorKind.Point)
            {
                var at = input.At[k];
                var x = at.T.Cross(at.N);
                ring = [];
                for (var q = 0; q <= 17; q++)
                {
                    var ang = Math.Tau * q / 16;
                    ring.Add(SeatSample(input.Host.Seat, at with { P = at.P + (at.T * (float)Math.Cos(ang) + x * (float)Math.Sin(ang)) * (float)radius }).P);
                }
                refN = at.N;
            }
            else
            {
                ring = FaceBorder(input.Anchor).Select(s => s.P).ToList();
                refN = input.Anchor.Samples[0].N;
            }
            if (ring.Count >= 2)
                AddPart(parts, c, i, k, "", LoftAlong(ring, wire / 2, wire / 2, null, refN, CapKind.Flat, CapKind.Flat), role);
        }
        if (HasInk(i.Ladder, input.Host.Block))
            ink.Add(input.Anchor.Kind == GearGrammar.AnchorKind.Point
                ? InkAround(input, input.At[k], Region(2), motif, role, 0, 1, radius)
                : InkAlong(input, Region(2), motif, role, 0, 1, 0, 0));
        return (parts, ink, []);
    });

    /// <summary>An inlaid point's wire ring, with no radius in its call, is this many wires across.</summary>
    private const double InlayRadiusWires = 8;

    /// <summary>A face's border loop (its grid's outer samples, in order round it, closed).</summary>
    private static List<AnchorSample> FaceBorder(FieldAnchor face)
    {
        var cols = Math.Max(1, face.Columns);
        var rows = face.Samples.Count / cols;
        var list = new List<AnchorSample>();
        if (rows < 2 || cols < 2) return list;
        for (var c = 0; c < cols; c++) list.Add(face.Samples[c]);
        for (var r = 1; r < rows; r++) list.Add(face.Samples[r * cols + cols - 1]);
        for (var c = cols - 2; c >= 0; c--) list.Add(face.Samples[(rows - 1) * cols + c]);
        for (var r = rows - 2; r >= 0; r--) list.Add(face.Samples[r * cols]);
        return list;
    }

    // ---- strap: a band along a path, or a buckle/chape/keeper template at a point ----------------------------

    /// <summary>
    /// A strap (spec 3.7.5): a variant row with a <c>section</c> is the band itself (superN and aspect; the block's
    /// <c>width</c>, and its <c>thick</c> or width x aspect), laid along the placed line, 0.3 of its half-thickness rooted
    /// in its seat, with its holes as an INK dot row at <c>holePitch</c>; a variant row with <c>parts</c> (the buckle
    /// frames, the chape, the keeper) is a CBS template placed at the run's middle or the point, in the strap's frame
    /// (x along, y across, z out), sized so its across extent is the strap's width (the strap passes through the frame).
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitStrap(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var v = input.VariantRow;
        var width = (double)i.Size;
        if (v["section"] is JsonObject section)
        {
            var aspect = NumOf(section["aspect"], c.Tier) ?? 1;
            var thick = (c.P.Num("thick") is { } th ? th * c.Scale : width * aspect);
            // QUESTIONS 10 (b) stop-gap: the size block's reliefMax caps the standing height (ReliefCap), never the footprint: the strap keeps its width.
            if (ReliefCap(c) is { } capT) thick = Math.Min(thick, capT);
            var a = thick / 2;
            var line = input.Anchor;
            List<AnchorSample> stations;
            if (line.Kind == GearGrammar.AnchorKind.Point)
            {
                var at = input.At[k];
                stations = [at with { P = at.P - at.T * (float)width }, at with { P = at.P + at.T * (float)width }];
            }
            else stations = Stations(line, width * 2, 0);
            if (i.Lods.Length > 0 && stations.Count >= 2 && width > 0)
            {
                var ctrl = stations.Select(s => s.P + s.N * (float)(a * (1 - 2 * RollRootFraction))).ToList();
                AddPart(parts, c, i, k, "", LoftAlong(ctrl, a, width / 2, NumOf(section["superN"], c.Tier), stations[0].N,
                                                       CapKind.Flat, CapKind.Flat), i.Role);
            }
            if (line.Kind != GearGrammar.AnchorKind.Point && c.P.Num("holePitch") is { } hp && HasAnyInkOrRelief(i))
                ink.Add(InkAlong(input, Region(1), MotifPearl, "ink.dark", hp * c.Scale, 1, 0, width / 2));
        }
        else if (v["parts"] is JsonArray template && i.Lods.Length > 0 && width > 0)
        {
            var at = input.At[k];
            var x = at.T;
            var y = at.T.Cross(at.N) * -1f;
            var box = width / Math.Max(1e-6, 2 * TemplateHalfExtent(template, 1));
            PlaceTemplate(parts, c, i, k, template, at.P, x, y, at.N, (box, box, box));
        }
        if (HasInk(i.Ladder, input.Host.Block))
        {
            // Painted (LOD1), a strap or a fitting is a darker band of its own width: along its line, or round its
            // point for a buckle or a strap stub placed at one.
            if (input.Anchor.Kind == GearGrammar.AnchorKind.Point)
                ink.Add(InkAround(input, input.At[k], Region(2), MotifLine, "ink.low", 0, 1, width / 2));
            else if (v["section"] is null || c.P.Num("holePitch") is null)
                ink.Add(InkAlong(input, Region(1), MotifLine, "ink.low", 0, 1, 0, width / 2));
        }
        return (parts, ink, []);
    });

    private static bool HasAnyInkOrRelief(ModuleInstance i) => i.Lods.Length > 0 || i.Ladder.Any(Paints);

    /// <summary>The largest |coordinate| a template reaches along one of its axes (0 x, 1 y, 2 z), parts' extents
    /// included (a loft's section, a slab's half, a blob's radii).</summary>
    private static double TemplateHalfExtent(JsonArray template, int axis)
    {
        double best = 0;
        foreach (var p in template.OfType<JsonObject>())
        {
            double C(JsonNode? n) => n is JsonArray a && a.Count > axis ? NumOf(a[axis], 1) ?? 0 : 0;
            if (p["ctrl"] is JsonArray ctrl)
            {
                var section = p["prof"] is JsonArray prof ? prof.OfType<JsonArray>().Max(k => Math.Max(NumOf(k[1], 1) ?? 0, NumOf(k[2], 1) ?? 0)) : 0;
                foreach (var pt in ctrl) best = Math.Max(best, Math.Abs(C(pt)) + section);
            }
            var centre = Math.Abs(C(p["center"]));
            if (p["half"] is JsonArray) best = Math.Max(best, centre + Math.Abs(C(p["half"])));
            if (p["radii"] is JsonArray) best = Math.Max(best, centre + Math.Abs(C(p["radii"])));
            if (p["radius"] is JsonValue rv && rv.TryGetValue<double>(out var r)) best = Math.Max(best, centre + r);
        }
        return best;
    }

    /// <summary>
    /// Places a CBS part template (spec 3.9.12.3's one scaling rule, the same for a held kind and a worn crest): template
    /// axes x, y and z map to the frame axes <paramref name="ex"/>, <paramref name="ey"/>, <paramref name="ez"/> and
    /// scale by <paramref name="box"/>; a centreline scales isotropically by the x size; a loft's <c>a</c> by the y size
    /// and <c>b</c> by the z size (its reference the y axis); a scalar (a facet's radius, a slab's bevel) by the smaller
    /// of the y and z sizes; a facet points along x. Every other key (e, caps, superN, sides, taper) is copied as
    /// written, so a key the mesher does not know is the parser's notice, never dropped here.
    /// </summary>
    private static void PlaceTemplate(List<JsonObject> parts, EmitCtx c, ModuleInstance i, int k, JsonArray template,
                                      Vector3 origin, Vector3 ex, Vector3 ey, Vector3 ez, (double X, double Y, double Z) box)
    {
        Vector3 Map(JsonNode? n, double sx, double sy, double sz)
        {
            if (n is not JsonArray a || a.Count < 3) return origin;
            return origin + ex * (float)((NumOf(a[0], 1) ?? 0) * sx) + ey * (float)((NumOf(a[1], 1) ?? 0) * sy) + ez * (float)((NumOf(a[2], 1) ?? 0) * sz);
        }
        JsonArray Scale3(JsonNode? n) => n is JsonArray a && a.Count >= 3
            ? new JsonArray(R6((NumOf(a[0], 1) ?? 0) * box.X), R6((NumOf(a[1], 1) ?? 0) * box.Y), R6((NumOf(a[2], 1) ?? 0) * box.Z))
            : new JsonArray(0.0, 0.0, 0.0);
        var scalar = Math.Min(box.Y, box.Z);
        foreach (var t in template.OfType<JsonObject>())
        {
            var kind = t["kind"]?.GetValue<string>() ?? "";
            var o = new JsonObject { ["kind"] = kind };
            foreach (var (key, value) in t)
            {
                switch (key)
                {
                    case "id" or "kind": break;
                    case "center": o["center"] = V3(Map(value, box.X, box.Y, box.Z)); break;
                    case "radii" or "half": o[key] = Scale3(value); break;
                    case "ctrl":
                        o["ctrl"] = new JsonArray((value as JsonArray ?? []).Select(pt => (JsonNode)V3(Map(pt, box.X, box.X, box.X))).ToArray());
                        break;
                    case "prof":
                        o["prof"] = new JsonArray((value as JsonArray ?? []).OfType<JsonArray>()
                            .Select(q => (JsonNode)new JsonArray(R6(NumOf(q[0], 1) ?? 0), R6((NumOf(q[1], 1) ?? 0) * box.Y), R6((NumOf(q[2], 1) ?? 0) * box.Z))).ToArray());
                        break;
                    case "radius" or "bevel": o[key] = R6((NumOf(value, 1) ?? 0) * scalar); break;
                    case "halfDepth": o[key] = R6((NumOf(value, 1) ?? 0) * box.X); break;
                    case "tip":
                        o["tip"] = value is JsonArray tip && tip.Count == 2
                            ? new JsonArray(R6((NumOf(tip[0], 1) ?? 0) * box.X), R6((NumOf(tip[1], 1) ?? 0) * box.X)) : value?.DeepClone();
                        break;
                    default: o[key] = value?.DeepClone(); break;
                }
            }
            if (kind == "loft")
            {
                o["frame"] ??= Lower(FrameMode.Rmf);
                o["ref"] ??= V3(ey);
            }
            else if (kind == "facet") o["rot"] = Euler(ey, ex, -ez);   // a facet's axis (local y) along template x
            else o["rot"] = Euler(ex, ey, ez);
            AddPart(parts, c, i, k, t["id"]?.GetValue<string>() ?? $"t{parts.Count}", o, i.Role);
        }
    }

    // ---- stitch: an INK row ALONG an edge, seam or path -------------------------------------------------------

    /// <summary>
    /// Stitching (spec 3.7.5): INK only - the <c>stitch.row</c> pattern along the placed line at the block's
    /// <c>inset</c> (beside a roll or binding, as its child), its period the dash plus the variant's gap (dash and gap
    /// in dash units), a <c>double</c> row a second record two dashes further in; its role from the call (the
    /// <c>thread</c> rung from T3) or the row's <c>ink.dark</c>.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitStitch(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var ink = new List<InkRegion>();
        if (!HasInk(i.Ladder, input.Host.Block)) return ([], ink, []);
        var v = input.VariantRow;
        var dash = (double)i.Size;
        var period = dash * ((NumOf(v["dash"], c.Tier) ?? 1) + (NumOf(v["gap"], c.Tier) ?? 0));
        var kind = RegionFor(input.Anchor.Kind);
        var pattern = PatternStitchRow;
        // The row's value role. A stitch called in a SURFACE role (edge.leather's contrast stitching from T3, the
        // fixed `thread` swatch, spec 3.7.4-3.7.5) keeps that role on the instance; its record's role code is an ink
        // role (D176), the stitch holes' ink.dark, the value every stitch row has. FW1 (request F2b-3): a FIXED role
        // rides the record as its surface (InkRegion.Surface), and the detail shader draws the dash in that swatch
        // where it is on, so the T3 leather edge shows its contrast thread at eye4 and in first person; a role with no
        // fixed swatch stays value-only (said once by the pass).
        var role = GearGrammar.IndexOf(GearGrammar.InkRoles, i.Role) >= 0 ? i.Role : StitchHoleRole;
        var surface = GearGrammar.IndexOf(MaterialPaletteConfig.FixedRoles, i.Role) >= 0 ? i.Role : null;
        ink.Add(InkAlong(input, kind, pattern, role, period, 1, input.Inset, dash) with { Surface = surface });
        if (v["double"] is JsonValue dv && dv.TryGetValue<bool>(out var twice) && twice)
            ink.Add(InkAlong(input, kind, pattern, role, period, 1, input.Inset + 2 * dash, dash) with { Surface = surface });
        return ([], ink, []);
    });

    /// <summary>The ink role of a stitch row's holes (spec 3.7.4: <c>ink.dark</c>, "engraving lines, stitch holes").</summary>
    private const string StitchHoleRole = "ink.dark";

    /// <summary>FW3a: the variant key that says how a form goes along a line, and its one word (<c>"along":
    /// "repeat"</c>: a POINT form - a finial, a point, a horn - repeats at a spacing round a closed edge, like rivets;
    /// absent, the form RUNS along the line, a comb's fin). The vocabulary is closed by the library's loader.</summary>
    public const string AlongKey = "along";

    /// <inheritdoc cref="AlongKey"/>
    public const string AlongRepeat = "repeat";

    /// <summary>FW3a: whether a variant row is a point form that repeats along a closed edge (<see cref="AlongKey"/>).</summary>
    public static bool RepeatsAlong(JsonObject variantRow)
        => variantRow[AlongKey] is JsonValue v && v.TryGetValue<string>(out var w) && w == AlongRepeat;

    // ---- crest: a CBS template at a point, or spanning an edge or path -----------------------------------------

    /// <summary>
    /// A crest (spec 3.7.5): the variant's CBS template in the crest box - x along the anchor's outward normal (the
    /// height L: the call's height L0, times <c>length</c>[t] for a form with a sharpness row - its <c>lengthBy</c> -
    /// whose ratio narrows the base instead of lengthening it, FW5 below; L0 itself for every other form), y across (W,
    /// the call's <c>width</c>, else L0, divided by that ratio), z along the edge or path (the run's length when it spans
    /// one, else - at a point, or for one copy of a repeated point form - the call's <c>length</c>, else L0, divided by
    /// the same ratio) - rooted the block's <c>rootIn</c> of L inside its host (C-4: a free child roots at least 25%), and
    /// scaled by spec 3.9.12.3's one rule.
    ///
    /// FW1 (JF's flag 4): ON A LINE THE BOX BENDS WITH THE LINE. The box's z is the run's ARC, so every station of a part
    /// takes the frame of the line at its own arc (its own normal, across and running direction), never the middle
    /// sample's. A part that, placed rigidly on the middle sample's tangent, would FLOAT somewhere along its span - its
    /// root lifted off the host by more than the root is sunk into it (<see cref="RigidDeparture"/>'s component along the
    /// normal over rootIn x L plus <see cref="SweepSeatGap"/>), or its footprint carried off the line sideways by more than
    /// its own half-width - is swept along it (<see cref="SweepPart"/>: a comb along a helm's meridian or round a brow band
    /// is a fin that follows the curve); every other part, and every part at a POINT, is placed rigidly exactly as before,
    /// so a straight run, a tab or plate thin along the run (a haute, a cheekplate, a wing) and a point keep their exact
    /// template shape, taper and bevel, and the bytes they always had.
    /// Before FW1 every part took the middle sample's frame and the run's whole length along its tangent: a comb on a
    /// curved rim was a straight plank standing off the curve at both ends.
    ///
    /// FW3a: A POINT FORM ROUND A CLOSED LINE IS COPIES (<see cref="EmitInput.Repeated"/>): each copy is placed rigidly at
    /// its own slot exactly as at a point - its own template, in its own box, never swept - so the ring reads as a crown
    /// of points, a row of acorns, a ring of horns.
    ///
    /// FW5 (review-2 note N20; D190, D120): SHARPER IS A SHAPE RATIO AT A CONSTANT EXTENT. FW3a read the crest row's
    /// tip ratio (spec 3.7.5: "tip ratio ... by sharpness", T1 1.0 -> T4 2.0, the <c>lengthBy</c> row) as a LENGTH: the
    /// height L0 x ratio on an unchanged base, so a T4 point stood twice as tall - 16-39 copies on a helm rim each twice
    /// as far out, against D120's length law (1 + 0.06 q along hangs and lames; a free child grows at most 10%) and the
    /// owner's "closer and sharper, not bigger" (D190). Now a point form's height is L0 x <c>length</c>[t] (Q7's gentle
    /// law, 1.00-1.06, the one tier row that may lengthen a form at all), and the tip ratio r = row[t] / row[T1] NARROWS
    /// THE BASE: the box's y (W, the call's <c>width</c>, else L0) and its z (the copy's own length along the line: the
    /// call's <c>length</c>, else L0) are divided by r, so the template's base half (0.5 of the box) reads 0.5 L0 at T1
    /// and 0.25 L0 at T4 under a tip 1.06 L0 out. The copy's footprint for the repeat spacing (<see cref="CopyFoot"/>)
    /// still reads the call's own numbers, so the rim's pitch is the density law's as before: a higher tier is copies
    /// closer and sharper on the same rim, at the same height. A crest variant with no sharpness row (comb, haute, the
    /// bead and acorn finials, the plume, the horn, the gadling) is unchanged, byte for byte. The row's key keeps FW3a's
    /// spelling, <c>lengthBy</c>, which the loader and the config tests pin; what it names is the sharpness row.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitCrest(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var v = input.VariantRow;
        if (v["parts"] is not JsonArray template || i.Lods.Length == 0 || i.Size <= 0) return (parts, [], []);
        var L0 = (double)i.Size;
        var L = L0;
        var sharpen = 1.0;
        if (SharpnessRow(v["lengthBy"]) is { } sharpRow)
        {
            L = L0 * TierQuality.Number(LengthRow, c.Tier, input.Cfg);
            sharpen = TierQuality.Number(sharpRow, c.Tier, input.Cfg) / TierQuality.Number(sharpRow, GearGrammar.MinTier, input.Cfg);
        }
        var W = (c.P.Num("width") is { } w ? w * c.Scale : L0) / sharpen;
        // A copy stands as a point does: its own length along the line, never the run's arc.
        var single = input.Anchor.Kind == GearGrammar.AnchorKind.Point || input.Repeated;
        var T = single ? (c.P.Num("length") is { } l ? l * c.Scale : L0) / sharpen : TotalArc(input.Anchor);
        var rootIn = c.P.Num("rootIn") ?? 0;
        var at = input.At[k];
        var across = at.T.Cross(at.N);   // x (out) cross y (across) = z (along): a right-handed crest box
        var box = (L, W, Math.Max(T, 1e-6));
        foreach (var part in template.OfType<JsonObject>())
        {
            var one = new JsonArray(part.DeepClone());
            if (!single && input.Anchor.Samples.Count > 1 && SweepPart(parts, c, i, k, part, input.Anchor, at.Arc, rootIn * L, box))
                continue;
            PlaceTemplate(parts, c, i, k, one, at.P - at.N * (float)(rootIn * L), at.N, across, at.T, box);
        }
        return (parts, [], []);
    });

    /// <summary>FW3a: the size-block key of a repeating point form's spacing at T1, in COPY FOOTPRINTS (<see cref="CopyFoot"/>):
    /// pitch(t) = repeatPitch1 x foot / d(t), the rivets' density law read in the copy's own size, so a bracer's small
    /// finials and a helmet's large ones set alike, and the gap between copies stays a fraction of the copies themselves
    /// (3.0 in the shipped rows: two footprints of gap at T1, a fifth of one at T4, where d = 2.5).</summary>
    public const string RepeatPitchKey = "repeatPitch1";

    /// <summary>
    /// FW3a: a copy's footprint along its line (host units): the extent of its template's parts along the crest box's
    /// z (<see cref="ZSpan"/>; a facet - a gadling - by its radius, which <see cref="PlaceTemplate"/> scales by the smaller
    /// of the box's y and z), in the box a copy is placed in (EmitCrest: z the call's <c>length</c>, else its height
    /// before the sharpness law, y its <c>width</c>, else the same). 0 for a template with no extent along z.
    /// </summary>
    private static double CopyFoot(JsonObject variantRow, ParamView p, float scale, float size)
    {
        if (variantRow["parts"] is not JsonArray template) return 0;
        var lz = p.Num("length") is { } l ? l * scale : size;
        var wy = p.Num("width") is { } w ? w * scale : size;
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var part in template.OfType<JsonObject>())
        {
            double z0, z1;
            if (part["kind"]?.GetValue<string>() == "facet")
            {
                var cz = part["center"] is JsonArray ca && ca.Count > 2 ? NumOf(ca[2], 1) ?? 0 : 0;
                var r = Math.Abs(NumOf(part["radius"], 1) ?? 0) * Math.Min(wy, lz);
                (z0, z1) = (cz * lz - r, cz * lz + r);
            }
            else
            {
                var (a, b) = ZSpan(part);
                (z0, z1) = (a * lz, b * lz);
            }
            if (!(z1 > z0)) continue;
            lo = Math.Min(lo, z0);
            hi = Math.Max(hi, z1);
        }
        return hi > lo ? hi - lo : 0;
    }

    /// <summary>
    /// A crest part bends with its line once its rigid placement would open a gap wider than this between its root and
    /// its host, in the host's units: the seat gap every placed relief stands within (<see cref="SeatProblems"/>' maxGap,
    /// 0.002 plan; T45's relief-seat half). WHY a gap and not an angle: what the eye reads is the gap, and the departure
    /// grows with the square of the span (span^2 / 2r). WHY the root depth counts: a crest is sunk rootIn x L into its
    /// host (C-4), so a departure smaller than that leaves the root inside the host and nothing floats: a long comb on a
    /// forearm rim stands off by a centimetre and must bend, while a haute, a cheekplate or a wing - plates thin along
    /// the run, hanging from it - depart by a few thousandths, stay rooted, and keep the exact template they were drawn
    /// as (their taper and bevel are a slab's, which a swept superellipse section can only average). FW1's first pass
    /// bent every part whose span turned the line by 3 degrees, and its second every part past the bare gap: on a
    /// bracer rim the three tabs then came out as one identical block (FW1's picture crest_rows_tabs.png).
    /// </summary>
    private const double SweepSeatGap = 0.002;

    /// <summary>A swept blob's or loft's stations at the least (its profile along the run - a bead's round ends, a point's
    /// taper - needs them whatever the line's turning); a slab's constant section needs only the turning's.</summary>
    private const int SweepProfileStations = 9;

    /// <summary>A swept part's stations: at most this many degrees of the line's turning apart (a crest follows a tight
    /// rim as a roll does, stationTurnDeg 30, and finer: a crest is SIL, read in outline).</summary>
    private const double SweepTurnDeg = 10.0;

    /// <summary>
    /// FW1: sweeps one crest template part along the run it spans, or returns false to leave it to the rigid placement.
    /// The part's extent along the box's z (template units, times the run's arc <c>box.Z</c>) is measured
    /// (<see cref="ZSpan"/>); when its rigid placement would float (<see cref="RigidDeparture"/>: its root lifted by more
    /// than <paramref name="root"/> plus <see cref="SweepSeatGap"/>, or its footprint carried sideways by more than its own
    /// half-width; a part that spans a closed line's whole loop always sweeps), it becomes ONE loft whose
    /// stations follow the line: station k sits at arc <c>mid + z_k x box.Z</c>, in the line's own frame there (x along its
    /// normal, y across), at the centre of the part's slice at z_k (<see cref="Slice"/>), with that slice's half-extents
    /// as its section (a along the normal, b across) and the part's own superellipse exponent. A slab is its constant box
    /// section (its taper, a wedge across its thickness, is held at its mean: a loft section is a superellipse), a blob its
    /// ellipsoid's slices, a loft its own slices (a point crest spanning a rim is a fin highest at the middle). A part that
    /// spans a closed line's whole loop closes on itself (its first two stations repeated, as a roll's loop), never a
    /// seam. A facet (a gadling) is never swept: it is a point form. The station's root is the crest's (rootIn x L inside
    /// the seat) at every station, so a bent comb roots along its whole length, never only at its middle.
    /// </summary>
    private static bool SweepPart(List<JsonObject> parts, EmitCtx c, ModuleInstance i, int k, JsonObject part, FieldAnchor line,
                                  float midArc, double root, (double X, double Y, double Z) box)
    {
        var kind = part["kind"]?.GetValue<string>() ?? "";
        if (kind is not ("slab" or "blob" or "loft")) return false;
        var (z0, z1) = ZSpan(part);
        if (!(z1 > z0)) return false;
        var total = TotalArc(line);
        var a0 = midArc + z0 * box.Z;
        var a1 = midArc + z1 * box.Z;
        var closedLoop = line.Closed && a1 - a0 >= 0.99 * total;
        if (closedLoop) { a0 = midArc - 0.5 * total; a1 = a0 + total; }
        else if (!line.Closed) { a0 = Math.Max(a0, 0); a1 = Math.Min(a1, total); }
        if (!(a1 > a0)) return false;
        if (!closedLoop)
        {
            // Floats only if the root lifts off by more than it is sunk, or the footprint slides off the line sideways by
            // more than the part's own half-width at its middle (its slice there, in host units): else it stays rigid.
            var (lift, side) = RigidDeparture(line, midArc, a0, a1);
            var halfAcross = Slice(part, 0.5 * (z0 + z1)) is { } mid ? mid.Hy * box.Y : 0.0;
            if (lift <= root + SweepSeatGap && side <= halfAcross + SweepSeatGap) return false;
        }
        var turn = TurningDeg(line, a0, a1);

        var n = Math.Max(kind == "slab" ? 4 : SweepProfileStations, (int)Math.Ceiling(turn / SweepTurnDeg) + 1);
        var ctrl = new List<Vector3>();
        var halves = new List<(double A, double B)>();
        Vector3? firstN = null;
        for (var q = 0; q < n; q++)
        {
            var f = closedLoop ? q / (double)n : q / (double)(n - 1);
            var arc = a0 + (a1 - a0) * f;
            var z = closedLoop ? 0.0 : (arc - midArc) / box.Z;
            var sl = Slice(part, z);
            if (sl is not { } sv) continue;
            var st = SampleAtArc(line, (float)arc);
            var acrossK = st.T.Cross(st.N);
            ctrl.Add(st.P - st.N * (float)root + st.N * (float)(sv.Cx * box.X) + acrossK * (float)(sv.Cy * box.Y));
            halves.Add((Math.Max(sv.Hx * box.X, TipFloor * box.X), Math.Max(sv.Hy * box.Y, TipFloor * box.Y)));
            firstN ??= st.N;
        }
        if (ctrl.Count < 2) return false;
        if (closedLoop)
        {
            ctrl.Add(ctrl[0]); halves.Add(halves[0]);
            ctrl.Add(ctrl[1]); halves.Add(halves[1]);
        }
        var arcs = CumulativeArc(ctrl);
        var len = Math.Max(arcs[^1], 1e-9f);
        var prof = new JsonArray();
        for (var q = 0; q < ctrl.Count; q++)
            prof.Add(new JsonArray(R6(arcs[q] / len), R6(halves[q].A), R6(halves[q].B)));
        var (start, end) = closedLoop ? (CapKind.Flat, CapKind.Flat) : SweepCaps(part);
        var o = new JsonObject
        {
            ["kind"] = "loft",
            ["ctrl"] = new JsonArray(ctrl.Select(p => (JsonNode)V3(p)).ToArray()),
            ["prof"] = prof,
            ["caps"] = new JsonArray(Cap(start), Cap(end)),
            ["frame"] = Lower(FrameMode.Rmf),
            ["ref"] = V3(firstN!.Value),
            ["superN"] = R6(SweepSuperN(part, box)),
        };
        AddPart(parts, c, i, k, part["id"]?.GetValue<string>() ?? $"t{parts.Count}", o, i.Role);
        return true;
    }

    /// <summary>
    /// How far a part placed RIGIDLY at <paramref name="midArc"/> (the middle sample's point and tangent, as
    /// <see cref="PlaceTemplate"/> places it) would stand from its line over the arcs it spans, over 33 stations, between
    /// the line's point at arc s and the rigid part's point at the same run length (the middle sample's point plus its
    /// tangent times s - midArc), in the host's units: the largest component along the middle sample's normal (the root
    /// lifted off or sunk into the host: a rim curving round a limb) and across it (the footprint carried sideways: a rim
    /// curving within its face). Both 0 on a straight run.
    /// </summary>
    private static (double Lift, double Side) RigidDeparture(FieldAnchor line, float midArc, double a0, double a1)
    {
        const int stations = 33;
        var mid = SampleAtArc(line, midArc);
        var across = mid.T.Cross(mid.N);
        double lift = 0, side = 0;
        for (var q = 0; q < stations; q++)
        {
            var s = a0 + (a1 - a0) * q / (stations - 1);
            var off = SampleAtArc(line, (float)s).P - (mid.P + mid.T * (float)(s - midArc));
            lift = Math.Max(lift, Math.Abs(off.Dot(mid.N)));
            side = Math.Max(side, Math.Abs(off.Dot(across)));
        }
        return (lift, side);
    }

    /// <summary>The line's turning, in degrees, between two arcs (its tangent's angle summed over 2-degree-or-finer steps;
    /// a closed line's arcs wrap).</summary>
    private static double TurningDeg(FieldAnchor line, double a0, double a1)
    {
        const int steps = 48;
        var turn = 0.0;
        var prev = SampleAtArc(line, (float)a0).T;
        for (var q = 1; q <= steps; q++)
        {
            var t = SampleAtArc(line, (float)(a0 + (a1 - a0) * q / steps)).T;
            turn += Math.Acos(Math.Clamp(prev.Dot(t), -1f, 1f)) * 180 / Math.PI;
            prev = t;
        }
        return turn;
    }

    /// <summary>A template part's extent along the crest box's z, in template units (a slab's half at its mean taper, a blob's z
    /// radius, a loft's control points widened by its largest section).</summary>
    private static (double Z0, double Z1) ZSpan(JsonObject part)
    {
        double C(JsonNode? node, int axis) => node is JsonArray a && a.Count > axis ? NumOf(a[axis], 1) ?? 0 : 0;
        switch (part["kind"]?.GetValue<string>())
        {
            case "slab":
            {
                var hz = Math.Abs(C(part["half"], 2));
                return (C(part["center"], 2) - hz, C(part["center"], 2) + hz);
            }
            case "blob":
                return (C(part["center"], 2) - Math.Abs(C(part["radii"], 2)), C(part["center"], 2) + Math.Abs(C(part["radii"], 2)));
            case "loft":
            {
                var ctrl = (part["ctrl"] as JsonArray ?? []).Select(pt => C(pt, 2)).ToList();
                var b = (part["prof"] as JsonArray ?? []).OfType<JsonArray>().Select(q => Math.Abs(NumOf(q[2], 1) ?? 0)).DefaultIfEmpty(0).Max();
                return ctrl.Count == 0 ? (0, 0) : (ctrl.Min() - b, ctrl.Max() + b);
            }
            default:
                return (0, 0);
        }
    }

    /// <summary>
    /// A template part's slice at box z (template units): the centre (x, y) and half-extents (x, y) of its cross-section
    /// in the x-y plane, or null where the slice is empty. A slab's is its box (constant; its taper held at its mean), a
    /// blob's its superellipsoid's (e) slice, a loft's the bound of every station of its centreline whose section reaches
    /// z (sampled at 33 stations along the control polyline, its a and b keys interpolated): a loft running out along x
    /// (a point, a horn) is cut into a fin as tall as its stations that reach that z.
    /// </summary>
    private static (double Cx, double Cy, double Hx, double Hy)? Slice(JsonObject part, double z)
    {
        double C(JsonNode? node, int axis) => node is JsonArray a && a.Count > axis ? NumOf(a[axis], 1) ?? 0 : 0;
        switch (part["kind"]?.GetValue<string>())
        {
            case "slab":
            {
                var cz = C(part["center"], 2);
                var hz = Math.Abs(C(part["half"], 2));
                if (Math.Abs(z - cz) > hz + 1e-9) return null;
                return (C(part["center"], 0), C(part["center"], 1), Math.Abs(C(part["half"], 0)), Math.Abs(C(part["half"], 1)));
            }
            case "blob":
            {
                var rz = Math.Abs(C(part["radii"], 2));
                var u = rz > 0 ? Math.Abs(z - C(part["center"], 2)) / rz : 2;
                if (u >= 1) return null;
                var e = NumOf(part["e"], 1) ?? 2;
                var f = Math.Pow(1 - Math.Pow(u, e), 1 / e);
                return (C(part["center"], 0), C(part["center"], 1), Math.Abs(C(part["radii"], 0)) * f, Math.Abs(C(part["radii"], 1)) * f);
            }
            case "loft":
            {
                var ctrl = (part["ctrl"] as JsonArray ?? []).Select(pt => (X: C(pt, 0), Y: C(pt, 1), Z: C(pt, 2))).ToList();
                var keys = (part["prof"] as JsonArray ?? []).OfType<JsonArray>()
                    .Select(q => (S: NumOf(q[0], 1) ?? 0, A: Math.Abs(NumOf(q[1], 1) ?? 0), B: Math.Abs(NumOf(q[2], 1) ?? 0))).OrderBy(q => q.S).ToList();
                if (ctrl.Count < 2 || keys.Count == 0) return null;
                var seg = new double[ctrl.Count];
                for (var q = 1; q < ctrl.Count; q++)
                    seg[q] = seg[q - 1] + Math.Sqrt(Math.Pow(ctrl[q].X - ctrl[q - 1].X, 2) + Math.Pow(ctrl[q].Y - ctrl[q - 1].Y, 2) + Math.Pow(ctrl[q].Z - ctrl[q - 1].Z, 2));
                var len = Math.Max(seg[^1], 1e-12);
                double xmin = double.MaxValue, xmax = double.MinValue, ymin = double.MaxValue, ymax = double.MinValue;
                const int samples = 33;
                for (var q = 0; q < samples; q++)
                {
                    var s = q / (double)(samples - 1);
                    var at = s * len;
                    var j = 1;
                    while (j < ctrl.Count - 1 && seg[j] < at) j++;
                    var t = seg[j] > seg[j - 1] ? (at - seg[j - 1]) / (seg[j] - seg[j - 1]) : 0;
                    var x = ctrl[j - 1].X + (ctrl[j].X - ctrl[j - 1].X) * t;
                    var y = ctrl[j - 1].Y + (ctrl[j].Y - ctrl[j - 1].Y) * t;
                    var cz = ctrl[j - 1].Z + (ctrl[j].Z - ctrl[j - 1].Z) * t;
                    var (a, b) = KeyAt(keys, s);
                    var dz = Math.Abs(z - cz);
                    if (b <= 0 || dz > b) continue;
                    var ay = a * Math.Sqrt(1 - dz / b * (dz / b));
                    xmin = Math.Min(xmin, x); xmax = Math.Max(xmax, x);
                    ymin = Math.Min(ymin, y - ay); ymax = Math.Max(ymax, y + ay);
                }
                if (xmin > xmax) return null;
                // A loft's x thickness at a station is its section's (it runs along x), so the fin keeps its root half.
                var root = KeyAt(keys, 0).A;
                return ((xmin + xmax) / 2, (ymin + ymax) / 2, Math.Max((xmax - xmin) / 2, 0.5 * root), Math.Max((ymax - ymin) / 2, 1e-4));
            }
            default:
                return null;
        }
    }

    /// <summary>A loft's (a, b) at arc fraction s, its keys interpolated linearly (clamped at the ends).</summary>
    private static (double A, double B) KeyAt(List<(double S, double A, double B)> keys, double s)
    {
        if (s <= keys[0].S) return (keys[0].A, keys[0].B);
        for (var q = 1; q < keys.Count; q++)
            if (s <= keys[q].S)
            {
                var t = keys[q].S > keys[q - 1].S ? (s - keys[q - 1].S) / (keys[q].S - keys[q - 1].S) : 0;
                return (keys[q - 1].A + (keys[q].A - keys[q - 1].A) * t, keys[q - 1].B + (keys[q].B - keys[q - 1].B) * t);
            }
        return (keys[^1].A, keys[^1].B);
    }

    /// <summary>
    /// A swept part's superellipse exponent: a blob's own <c>e</c>; a loft's <c>superN</c> (2, round, when it has none); a
    /// slab's from its bevel - the exponent whose corner lies where the rounded box's does: a box of half h with a bevel r
    /// has its corner (h - r) sqrt 2 + r from the centre along the diagonal, and a superellipse of exponent n has it at
    /// h 2^(1/2 - 1/n), so n = -ln 2 / ln(1 - (r / h)(1 - 1/sqrt 2)), h the section's thinner half (a bevel of the whole
    /// half is round, n 2; a small bevel is boxy). The bevel is the template's, scaled by the box as PlaceTemplate scales
    /// it (by the smaller of the y and z sizes).
    /// </summary>
    private static double SweepSuperN(JsonObject part, (double X, double Y, double Z) box)
    {
        switch (part["kind"]?.GetValue<string>())
        {
            case "blob": return NumOf(part["e"], 1) ?? 2;
            case "loft": return NumOf(part["superN"], 1) ?? 2;
            default:
            {
                double C(JsonNode? node, int axis) => node is JsonArray a && a.Count > axis ? NumOf(a[axis], 1) ?? 0 : 0;
                var h = Math.Min(Math.Abs(C(part["half"], 0)) * box.X, Math.Abs(C(part["half"], 1)) * box.Y);
                var r = Math.Clamp((NumOf(part["bevel"], 1) ?? 0) * Math.Min(box.Y, box.Z), 0, h);
                if (!(h > 0) || !(r > 0)) return 8;
                return Math.Clamp(-Math.Log(2) / Math.Log(1 - r / h * (1 - 1 / Math.Sqrt(2))), 2, 8);
            }
        }
    }

    /// <summary>A swept open part's caps: a slab's flat ends, a blob's round ones, a loft's own.</summary>
    private static (CapKind Start, CapKind End) SweepCaps(JsonObject part)
    {
        switch (part["kind"]?.GetValue<string>())
        {
            case "slab": return (CapKind.Flat, CapKind.Flat);
            case "blob": return (CapKind.Round, CapKind.Round);
            default:
                return (CapKind.Round, CapKind.Round);
        }
    }

    // ---- setting: a bezel or cabochon template AT a point ------------------------------------------------------

    /// <summary>
    /// A setting (spec 3.7.5): the variant's CBS template (a bezel ring and its stone, a cabochon) at the point, in its
    /// own frame (x along, y across, z out of the surface: the stone sits on the template's z), sized 2 R in every axis
    /// (R the call's, else the held block's <c>rMin</c>); the stone takes the <c>trim</c> role (no second hue, D18).
    /// Where the ladder PAINTS (W9, request H4-4: relief only at the closest level, so the held cabochon is relief at V and
    /// paint at LOD0, and a worn setting paints at LOD-H and LOD0), the stone is one bright pearl the stone's own size
    /// round the point: the same presence and count, its form a catch of light instead of a solid (PROPOSAL 3.9 step 6:
    /// "only its form changes by distance"). The pearl is the gem's read, not a second hue, so it takes the LIFT role over
    /// the host's own colour (D18 holds): lift, never ink.bright, because ink.bright is the players' and T4's only (C6,
    /// GearGrammar.PlayerOnlyInkRoles) and a T1-T3 setting must keep its presence.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitSetting(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        if (input.VariantRow["parts"] is not JsonArray template || i.Size <= 0) return (parts, ink, []);
        var at = input.At[k];
        var d = 2.0 * i.Size;
        if (i.Lods.Length > 0) PlaceTemplate(parts, c, i, k, template, at.P, at.T, at.T.Cross(at.N) * -1f, at.N, (d, d, d));
        if (HasInk(i.Ladder, input.Host.Block))
            ink.Add(InkAround(input, at, Region(2), MotifPearl, SettingInkRole, d, 1, i.Size));
        return (parts, ink, []);
    });

    /// <summary>A painted setting's role: the stone read as a catch of light (gear-details.json inkRoles), at every tier.</summary>
    public const string SettingInkRole = "ink.lift";
}
