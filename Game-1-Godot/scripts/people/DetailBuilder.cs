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
                                    ISeatSurface Seat, IReadOnlyList<KeepOut> KeepOuts);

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
    /// What one host's details came to: every instance (in call order, then run order: deterministic, T53), the DETAIL
    /// parts and INK records flattened in that same order, how many instances the keep-outs skipped (typed by the
    /// tests), the degrade steps taken (each one <c>[details] degraded ...</c> line), the notices (one per miss), and the
    /// estimated vertices per level after degrading (LOD0-LOD2, plus <see cref="BudgetShare.LodH"/> or
    /// <see cref="BudgetShare.V"/> when the host was built at that level).
    /// </summary>
    public sealed record DetailOut(string HostId, IReadOnlyList<ModuleInstance> Instances, IReadOnlyList<JsonObject> Parts,
                                   IReadOnlyList<InkRegion> Ink, int SkippedByKeepOut, IReadOnlyList<string> Degraded,
                                   IReadOnlyList<string> Notices, BudgetShare Vertices);

    // ---- the emitters: one per module kind, in three files ----------------------------------------------------

    /// <summary>
    /// What a kind's emitter is handed for one call on one anchor: the host, the resolved call, the module row and the
    /// variant's own row (D172), the size block its host reads (D173), the anchor, the child depth, the library, and the
    /// run the shared grammar already PLACED (positions, frames, sizes, indices; <see cref="ModuleInstance.Parts"/> and
    /// <see cref="ModuleInstance.Ink"/> still empty).
    /// </summary>
    public sealed record EmitInput(PlacedForm Host, DetailCall Call, ModuleRow Row, JsonObject VariantRow, JsonObject SizeBlock,
                                   FieldAnchor Anchor, int ChildDepth, GearDetailsConfig Cfg, IReadOnlyList<ModuleInstance> Placed);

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
    /// The emitter table: one emitter per module kind of <see cref="GearGrammar.ModuleKinds"/>. F2b registers the ten
    /// shared kinds; the armor and weapons partials register theirs through <see cref="RegisterArmorEmitters"/> and
    /// <see cref="RegisterWeaponEmitters"/>. Registering a word that is not a module kind, a kind of another owner, or a
    /// kind twice throws at registration (a programming error, caught by the first test that builds a detail), and a
    /// kind with no emitter is a load-time miss (the marked module plus one notice), never a silent skip.
    /// </summary>
    public sealed class EmitterTable
    {
        /// <summary>Registers <paramref name="emitter"/> for <paramref name="moduleKind"/>.</summary>
        public void Add(string moduleKind, ModuleEmitter emitter)
            => throw new NotImplementedException("DetailBuilder.EmitterTable.Add is F2b's (people spec 14.1.3.1); F1c froze its signature");

        /// <summary>The emitter of a kind, or null when none is registered.</summary>
        public ModuleEmitter? Get(string moduleKind)
            => throw new NotImplementedException("DetailBuilder.EmitterTable.Get is F2b's (people spec 14.1.3.1); F1c froze its signature");
    }

    /// <summary>The armor track's registration hook (DetailBuilder.Armor.cs; AR2a fills it with the five <c>a.</c>
    /// emitters and the lames' children). A partial method, so the Foundation compiles before either track exists.</summary>
    static partial void RegisterArmorEmitters(EmitterTable table);

    /// <summary>The weapons track's registration hook (DetailBuilder.Weapons.cs; WE2a fills it with the five <c>w.</c>
    /// emitters).</summary>
    static partial void RegisterWeaponEmitters(EmitterTable table);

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
        => throw new NotImplementedException("DetailBuilder.Build is F2b's (people spec 14.1.3.1); F1c froze its signature");
}
