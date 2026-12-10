using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

// weapon-parts-<chassis>.json, parsed (people spec 3.9.12.2; D132, D159, D180, D181, D184, D185). WE0 scaffolded it from
// frozen F1 (spec 14.1.5): the row records, the file glob and the STRICT ENVELOPE loader, which is real code because T89's
// held half needs every matched file to load with zero warnings from the first day (review 2, RV4R2-9). The row parsers
// (classes, forms, traits, kinds, props, sign overrides) are WE1's; until WE1 lands them, a file that carries a row loads
// as a warning that names the parser's owner, never as a silently empty chassis (D21: misses loud).
//
// WHY ONE FILE PER CHASSIS, ONE GLOB. The fan-out (WE3a-WE3e) authors five chassis at once, each a content task that never
// touches C# (D159): five files with one owner each (D180) cannot collide in a merge, and one glob means a sixth chassis
// is a sixth file, never a code change (D132; the content-tree gate allows the family, review-2 note N12). No other
// loader globs a name like these (fact 86, re-run by ContentGlobsHeldTests): this loader is their only reader.
//
// DETERMINISM (T62). Files load in ordinal file-name order and rows keep their file order, so a notice, a merged table
// and anything hashed downstream never depend on the file system's enumeration order or a dictionary's.
//
// SC-WE0 (after JF) applied RW's review to these records before frozen/WE0: signature candidates that span slots or are
// module calls (fix 1), a class's ladder departures per CELL (fix 3), the class's standard form (fix 4), the style
// range's three forms (fix 6), one binding record for a kind's calls and kits (fix 7) and a box length that refuses a
// word it does not know (fix 22). No row parser exists yet (WE1's), so nothing constructs these records and the change
// moves no key.

/// <summary>
/// A slot's box in tiles (spec 3.9.12.2, 3.9.12.3): a kind's numbers are fractions of it, x of L, y of T, z of W. A grip's
/// L may differ by grip span (sword_1h one 0.165, two 0.21; D141); every other slot's <see cref="LOne"/> equals
/// <see cref="LTwo"/>. A grip span two's literal length is kept for readability but is DERIVED law (D141: the grip zone
/// reaches -(spacing + hand.width / 2 + hand.margin)); WE1's lint <c>GripSpanTwoIsDerived</c> holds the two within 0.001
/// (RW fix 16), so editing <c>spacing</c> cannot leave the off fist in the air.
/// </summary>
public sealed record HeldBox(double LOne, double LTwo, double W, double T)
{
    /// <summary>The box's length for a grip span (<see cref="HeldGrammar.GripSpans"/>). Any other word throws (RW fix
    /// 22): the legacy path's "" or a typo reading as one fist would be a plausible default (D21), the very silent
    /// shortening of a two-hand grip T74 exists to forbid.</summary>
    public double L(string gripSpan) => gripSpan switch
    {
        HeldGrammar.GripSpanOne => LOne,
        HeldGrammar.GripSpanTwo => LTwo,
        _ => throw new ArgumentException($"'{gripSpan}' is not a grip span ({string.Join(", ", HeldGrammar.GripSpans)})", nameof(gripSpan)),
    };
}

/// <summary>A class's two-hand mode (spec 3.9.12.2, 5.14.2; D141): <c>hilt</c> or <c>spaced</c> put the off fist on the
/// item axis at x = -<see cref="Spacing"/>; <c>bow</c> is D12's grip.</summary>
public sealed record HeldTwoHand(string Mode, double Spacing)
{
    /// <summary>Whether the row wrote a <c>spacing</c> (H3): a hold mode whose off grip lies on the item axis needs one,
    /// a mode with no axis grip (the bow's D12 grip) refuses one; the grammar lint judges it against the mode's row, so
    /// a new mode word is a row of <c>weapon-parts-shared.json</c> <c>holdModes</c>, never a word of this loader.</summary>
    public bool HasSpacing { get; init; } = true;
}

/// <summary>
/// One hold-mode row (H3; PLAN 2.4's "two-hand modes become row words"): <c>weapon-parts-shared.json</c>
/// <c>holdModes.&lt;word&gt;</c>. <see cref="OffGripOnAxis"/>: the off hand grips the item axis at x = -spacing (hilt,
/// spaced, a crossbow's stock), so <see cref="HeldGrammar.GripOffX"/> and the grip word carry the spacing; false: the
/// off grip is not on the axis (the bow, D12) and the grip word is the bare mode word. <see cref="Pose"/>: the body's
/// grip pose family the mode is drawn with (the engine's closed pose vocabulary, PeopleGrip), so a new mode is a row
/// naming an existing pose and a new pose family stays code (PLAN 6, permutation 4).
/// </summary>
public sealed record HeldHoldMode(string Id, bool OffGripOnAxis, string Pose);

/// <summary>
/// One mirror-plane row (H3; PLAN 2.4's "the mirror plane becomes a row word"): <c>weapon-parts-shared.json</c>
/// <c>mirrorPlanes.&lt;word&gt;</c>, the item-frame axis whose coordinate the reflection negates. The rotations follow
/// from it (a reflection M across the plane normal to axis a keeps the rotation about a and reverses the rotations
/// about the other two: M R_a M = R_a, M R_b M = R_b^-1), so every plane is one rule: <c>z</c> is the flat of the blade
/// (the quillon pair), <c>x</c> the plane across the item axis at the kind's own origin (the far end of a double-ended
/// part: its copy lands further ALONG the item axis; a double bit, mirrored across a plane that CONTAINS the item axis,
/// is the <c>z</c> or a <c>y</c> row, the hafted chassis's choice, H9a).
/// </summary>
public sealed record HeldMirrorPlane(string Id, int Axis);

/// <summary>
/// THE HELD JOINT'S CONTACT-SHADE STRENGTH (H4b; PLAN_DELTA row H4b, checkpoint B's call B3): one shared row,
/// <c>weapon-parts-shared.json</c> <c>jointShade</c> (an object, not a per-word table: there is one contact shade for
/// every held joint, never a family of them). <see cref="Strength"/> multiplies the shade's darkening fraction
/// (<c>1 - ao</c>, H4's inter-layer AO term, <see cref="HeldBuilder"/>'s <c>ContactShade</c>) before it is combined
/// with the mesher's own AO by min, so <c>1.0</c> is the floor (identity: today's bytes, unchanged) and a value above
/// it darkens every held joint alike, through the one row, never one kind (the method: a fix is a rule for every
/// item, never per item). Applied ONLY at V (<c>HeldBuilder.Channels</c> strengthens only
/// <see cref="GearGrammar.DetailLevel.V"/>), so LOD0 (and the Lite path, LOD1-LOD2) stay byte-equal, which is H4b's
/// own done-when: checkpoint B's B3 overruled the V-only fuse (review4's held spike: a geometric fuse fillets the
/// notch at V but is lumpy at LOD0) precisely because there is no notch to fillet, only a contact shade too faint at
/// V (H7's reading: the T4 guard's block-to-arm joint darkens 8.3% there, under H4's 10% floor). Bounded [1.0, 4.0]
/// (<see cref="WeaponPartsConfig.ParseFile"/>): 1.0 is the floor (a lower value would LIGHTEN a joint, against the
/// owner's "nothing floats"); 4.0 is an owner-set ceiling against a strength so high a joint reads as a black seam.
/// </summary>
public sealed record HeldJointShade(double Strength);

/// <summary>
/// One part of a signature candidate (spec 3.9.7; D139; RW fix 1): a slot and EXACTLY ONE of a kind word
/// (<c>guard.lunate</c> is slot <c>guard</c>, kind <c>lunate</c>) or a module call bound in that slot (the sickle's
/// <c>edge &lt;- w.serration</c>, the tower's <c>rim &lt;- edgeProfile(crenel)</c>). WE1's parser refuses both or
/// neither, and a slot the class's chassis lacks.
/// </summary>
public sealed record HeldSignaturePart(string Slot, string? Kind, ModuleCall? Call);

/// <summary>
/// One signature candidate (RW fix 1): every part it places at T4, which together CLAIM their slots. The JSON writes a
/// string as one kind key (<c>"guard.lunate"</c>), an array as several (<c>["guard.swept", "blank.waisted"]</c>, sword_1h's
/// O37 alternative) and an object as a slot with a call (<c>{ "slot": "edge", "call": { "m": "w.serration", ... } }</c>).
/// D139's displacement reads: a trait that claims ANY slot of the candidate passes the signature to the next candidate.
/// </summary>
public sealed record HeldSignature(IReadOnlyList<HeldSignaturePart> Parts);

/// <summary>
/// One class row (spec 3.9.12.2): its chassis (the file it is in), its standard form, hands (1 or 2, the <c>default</c>
/// hand tag's reading), two-hand mode, ladder length, style count (D140), distance word, slot boxes, ladder departures,
/// signature candidates in order, the surface role of each slot, an optional cartouche radius override, and whether it is
/// a presentation class (D181: a word combat leaves unmapped, such as <c>whip</c>; its PoseClass stays <c>unarmed</c>, so
/// combat is unchanged).
/// </summary>
/// <param name="Standard">The class's STANDARD form (RW fix 4; JSON <c>"standard": "sword"</c>): the form of a word with
/// no form row and of every preset (spec 4.9.1, D152), and the form T6 measures the ladder length at (3.9.10.1). A factor
/// of 1.00 does not name it (<c>battle_staff</c> and <c>staff</c> both are), so it is declared; WE1 lints that it names a
/// non-latent form of this class.</param>
/// <param name="Length">The ladder length at the standard form, T1, grip span one (D11 amended): a T6 TARGET, never an
/// input (RW fix 25). Compose never reads it; the boxes and the business end are the one length law, and a second one
/// here would drift.</param>
/// <param name="Ladder">The class's departures from its chassis's default ladder, PER CELL (RW fix 3): slot to tier (1-4)
/// to kind (JSON <c>"ladder": { "guard": { "2": "quillons" }, "blank": { "3": "clip" } }</c>, the tier-keyed shape of
/// <see cref="ModuleCall.VariantByTier"/>), so the dagger's two departures are two cells and WE1's lint counts cells (at
/// most 3 per class, spec 3.9.7).</param>
/// <param name="Signature">The signature candidates in order (RW fix 1).</param>
public sealed record HeldClassRow(string Id, string Chassis, string Standard, int Hands, HeldTwoHand? TwoHand, double Length,
                                  int Styles, string Distance, IReadOnlyDictionary<string, HeldBox> Boxes,
                                  IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> Ladder,
                                  IReadOnlyList<HeldSignature> Signature, IReadOnlyDictionary<string, string> Surfaces,
                                  double? CartoucheR, bool Presentation)
{
    /// <summary>
    /// The slots whose surface role is a STYLE CHOICE (WE1-fix; JSON <c>"sheath": { "of": ["leather", "haft"] }</c>, spec
    /// 3.9.7.2's "leather, or wood by style"; the role <c>haft</c> is the held items' wood): the composer draws one role per
    /// key by the style law (D140 amended, one hash key per parameter, the parameter named <c>surface</c>), so the choice
    /// is detail, never structure (T68). A slot is in exactly one of <see cref="Surfaces"/> and this; a choice holds at
    /// least two different roles. Init-only, default empty, so the positional record is unchanged.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> SurfaceChoices { get; init; }
        = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>The side the item's frame attaches to (H3; <see cref="WeaponPartsConfig.AttachSides"/>): <c>off</c> rides
    /// the left hand whatever hand draws it (the bow, D12). Required in the row; "main" only as the record default.</summary>
    public string Attach { get; init; } = "main";
}

/// <summary>
/// One form row (spec 3.9.10.1): the subtype words it serves, its class, the business-end length factor (within 12% of
/// 1, D11 amended) and its default kind per slot. <see cref="Words"/> defaults to the row's own key; it exists because one
/// word can name forms of two classes (<c>axe</c> is the weapon class <c>axe</c> through <c>WeaponClass.WordMap</c> and
/// the tool <c>axe_tool</c> through <c>gear-looks.json</c>'s <c>toolSubtypes</c>), and a form is looked up by (class,
/// word) after the class axis has resolved (API.md departure W3). A latent form (<c>double_axe</c>) has no shipped word.
/// </summary>
public sealed record HeldFormRow(string Id, string Class, IReadOnlyList<string> Words, double Factor,
                                 IReadOnlyDictionary<string, string> Kinds, bool Latent);

/// <summary>
/// One trait row (spec 3.9.10.2; D139): exactly one of the three <see cref="HeldGrammar.TraitRowForm"/>s, on one slot.
/// <see cref="Kind"/> (with <see cref="Mode"/> null or <see cref="HeldGrammar.FloorMode"/>), or <see cref="Module"/> (its
/// <c>at</c> a published anchor), or <see cref="Scale"/> (box axis to factor). Keyed by the exact tag word; a row whose tag
/// no loaded item ships is a notice, not an error (WES and the updates add items).
/// </summary>
public sealed record HeldTraitRow(string Tag, string Slot, HeldGrammar.TraitRowForm Form, string? Kind, string? Mode,
                                  ModuleCall? Module, IReadOnlyDictionary<string, double>? Scale);

/// <summary>
/// One part kind (spec 3.9.6, 3.9.12.2): its key (<see cref="HeldGrammar.KindKey"/>), the anchor it consumes and how deep
/// it seats there, the anchors it publishes (every name the shared grammar's, spec 3.7.3; every rung of a slot publishes
/// at least what the previous rung did, T96), its CBS parts in normalised slot-box units (spec 3.9.12.3), an optional
/// mirror axis and even-step echo, its style ranges (<c>"$name"</c> to a <see cref="HeldStyleRange"/>, D140; RW fix 6),
/// its elaboration count (T65's token count) and the shared modules it binds itself (RW fix 7: a ricasso's roll frame, a
/// rim's rivet echo, a socket's collars and a sheath's locket and chape, the last two as kit placements), each a
/// <see cref="HeldBinding"/> like a chassis's <c>details</c>.
/// </summary>
public sealed record HeldKindRow(string Key, string Slot, string Kind, string Consumes, HeldGrammar.HeldSeat Seat,
                                 IReadOnlyList<string> Publishes, IReadOnlyList<JsonObject> Parts, string? Mirror,
                                 JsonObject? Echo, IReadOnlyDictionary<string, HeldStyleRange> Style,
                                 int Elaboration, IReadOnlyList<HeldBinding> Bindings)
{
    /// <summary>
    /// Where the kind's POINT, RING and FACE anchors sit in its own frame, in the slot box's normalised units (x of L, y
    /// of T, z of W; JSON <c>"anchors": { "point.hilt": [0, 0, 0] }</c>). WE1's addition (init-only, so the positional
    /// record WE0 froze is unchanged): spec 3.9.6 says a placed part publishes anchors "derived from its own geometry",
    /// and a published POSITION is what the next kind is seated on, so it is written once here, in the kind's own frame,
    /// and moves with the kind's box, its scale and its seat. A PATH, EDGE or SEAM anchor has no single position (the
    /// builder derives it from the parts, WE2a), so it is named in <see cref="Publishes"/> only. Every key is one of
    /// <see cref="Publishes"/> (a load error otherwise), and every POINT, RING and FACE name a kind publishes has one.
    /// </summary>
    public IReadOnlyDictionary<string, (double X, double Y, double Z)> Anchors { get; init; }
        = new Dictionary<string, (double X, double Y, double Z)>(StringComparer.Ordinal);

    /// <summary>The point law's per-kind numbers (JSON <c>"point": { ... }</c>; spec 3.9.7.2's point slot), or null for a
    /// kind that is not a point. A point kind places no part: it REWRITES the stations of the loft it consumes the tip
    /// of, from the point start on, after the tier's rows (<c>w.pointStart</c>, <c>w.tipWidth</c>) have been read.</summary>
    public HeldPointLaw? Point { get; init; }

    /// <summary>The over law (WE1-fix; JSON <c>"over": { "slot", "offset", "past" }</c>), or null for a kind with its own
    /// profile. A covering kind (the scabbard, D184) is DERIVED from the loft of the kind placed in
    /// <see cref="HeldOverLaw.Slot"/>, after the point law, so it fits every blank a class or a later chassis task types
    /// (straight, curved, recurved, waved) and no profile, box or tier number of its own can drift from the blade it
    /// holds.</summary>
    public HeldOverLaw? Over { get; init; }

    /// <summary>
    /// The kind's own TERMINAL LADDER (H3; visual-designs.json's purpose interface "terminal: the rung on the family's own
    /// terminal ladder: 0 is its plainest end, each rung more elaborate"): rung r merges <see cref="HeldTerminals.Ladder"/>
    /// [r] into the named part, so the end changes by its family's design (a scroll, a spatulate end, a facet) and never
    /// by a number in the composer. The stack's <c>terminal</c> count indexes it (VS1b's tier.finish.t3 and t4 each add
    /// one); null for a kind with no ladder, which no terminal row then moves.
    /// </summary>
    public HeldTerminals? Terminals { get; init; }
}

/// <summary>A kind's terminal ladder (H3): the part whose end it shapes and one patch per rung, rung 0 the plainest
/// (often <c>{}</c>, the part as written). A patch sets part keys (caps, prof, half, ...), never the part's id or kind,
/// so a rung changes how the end is drawn, never what the part is.</summary>
public sealed record HeldTerminals(string Part, IReadOnlyList<JsonObject> Ladder);

/// <summary>
/// A covering kind's law (WE1-fix; spec 3.9.6 "its inner face 0.004 off the blade", 3.9.7.2 "a loft over the blank 0.004
/// off it; length = the blank's + 0.02", D184). The kind declares exactly two loft parts, in this order, which the
/// composer fills from the covered slot's placed loft:
/// <list type="number">
/// <item><b>body</b>: the covered loft's own centreline (its ctrl, exactly, so a bend or a wave is carried), every profile
///   station at the covered station's s with its half thickness and half width plus <see cref="Offset"/>, and a section
///   exponent of at least the covered loft's and at least 2 (a fuller superellipse holds a thinner one of smaller half
///   sizes). The breakpoints are the covered loft's and the offset is uniform, so the clearance holds between the
///   stations too: CBS's profile interpolant (monotone cubic, Fritsch-Carlson) reads only differences, and a uniform
///   offset moves it by exactly that offset;</item>
/// <item><b>end</b>: a straight loft along the covered loft's end tangent (the last control segment's direction, which
///   is the tangent CBS's spline has there: its mirrored phantom end point is collinear with the last two points),
///   starting <see cref="Offset"/> back inside the body, at the covered tip's section plus <see cref="Offset"/>, long
///   enough that its point reaches <see cref="Past"/> beyond the covered loft's point (both point caps included), and
///   never shorter than the covered loft's point cap, so the blade's point stays inside its constant section.</item>
/// </list>
/// The parts carry no <c>ctrl</c>, <c>prof</c> or <c>superN</c> (the law writes them); the kind's <c>seat</c> is 0 (the
/// body's root IS the covered loft's root, already seated in the guard) and its anchors lie on its centreline
/// (<c>[f, 0, 0]</c>, f an arc-length fraction of body and end together). No kind may consume an anchor an over kind
/// publishes (LintGrammar): an over kind is placed after the point law, so it can seat nothing.
/// </summary>
/// <param name="Slot">The covered slot (a slot of the chassis whose kind places a loft).</param>
/// <param name="Offset">The clearance in tiles, above 0.</param>
/// <param name="Past">How far beyond the covered point the covering one reaches, in tiles, 0 or more.</param>
public sealed record HeldOverLaw(string Slot, double Offset, double Past)
{
    /// <summary>The part ids the law fills, in order (the body, then the end). The body is required; the end is not
    /// (<see cref="HasEnd"/>).</summary>
    public static readonly IReadOnlyList<string> PartIds = ["body", "end"];

    /// <summary>
    /// Whether the row carries the <c>end</c> loft (request H4-1, N-S2-8). A scabbard has one: it runs on past the
    /// blade's point and closes it. An axe bit's leather EDGE COVER does not: it is a sleeve over the covered loft that
    /// stops where the loft stops. So a covering kind is the body alone or the body then the end, and its shape is still
    /// the covered loft's either way. A kind with no end reaches nothing past the covered point, so its <c>past</c> is 0
    /// (a load error otherwise: a number nothing reads is a silent default, VAS R9). Init-only and true by default, so
    /// the shipped scabbard's record, and every byte it composes, are unchanged.
    /// </summary>
    public bool HasEnd { get; init; } = true;

    /// <summary>
    /// Request H9a-2: the fraction of <see cref="Offset"/> kept at the covered loft's LAST station (and, with
    /// <see cref="HasEnd"/>, in the end loft's own template), linear from the second-to-last station (which keeps the
    /// full offset) to the last. A covering kind over a loft that tapers to a thin terminal (an axe bit's edge) adds the
    /// SAME uniform clearance to every station by default, so the covered edge's near-zero half thickness is blown up
    /// to the full offset there too, and the sleeve ends in a blunt rounded cap instead of following the taper (G7's
    /// "worst end/max section" cap). A row with a tapering free end sets this below 1; null (the default) keeps the
    /// uniform offset everywhere, so every row that does not set it, and every byte it composes, is unchanged. Above 0
    /// and at most 1 (a load error otherwise: VAS R9, a number nothing reads is a silent default).
    /// </summary>
    public double? EndClearance { get; init; }
}

/// <summary>
/// A SEPARATE PIECE of a held item, as a row (request H4-1, N-S2-8; RW fix 8, D184, spec 5.14.2): a slot whose kind is
/// built and cached apart from the item's own mesh, and the rule for when it is drawn. Before H4 the piece words were a
/// closed list in the composer (<c>sheath</c>, <c>enarmes</c>), so a quiver or a spear's head sheath needed a code edit;
/// now each is a row of <c>weapon-parts-shared.json</c> <c>pieces</c> (shared-only, one table for every chassis, as
/// <c>holdModes</c>), and the composer asks <see cref="WeaponPartsConfig.PieceOf"/>.
/// </summary>
/// <param name="Slot">The slot word (a slot of any chassis); never <c>item</c>, the item's own mesh.</param>
/// <param name="Show">When the piece is drawn, one of <see cref="WeaponPartsConfig.PieceShows"/>: <c>holster</c> (only
/// while the item is holstered: a scabbard, an edge cover), <c>hand</c> (only while the item is in hand: a buckler's
/// enarmes) or <c>always</c> (whatever the item does: a quiver worn on the back). WE5's HeldItemNode reads it.</param>
public sealed record HeldPieceRow(string Slot, string Show);

/// <summary>
/// A point kind's own numbers (spec 3.9.7.2: <c>standard</c> is the tier's point law; <c>needle</c>, <c>precision</c>'s
/// kind, "starts at s 0.65, tip width x 0.5, superN 1.0 over the last 35%"). They are the KIND's shape, never a tier:
/// the tier's tip width still comes from <c>w.tipWidth</c> and this scales it, and the tier's <c>w.pointStart</c> is
/// the start of a kind that names none. <see cref="Start"/> is the s the point starts at whatever the tier (the T66
/// needle decision, WEdata2: a kind's own start is kept, so tier sharpens a needle through its tip width alone; null:
/// the tier's start), <see cref="TipScale"/> multiplies the tier's tip width, and <see cref="SuperN"/> is the section
/// of the point stretch (null: the tier's <c>w.superN</c> over the whole blank).
/// </summary>
public sealed record HeldPointLaw(double? Start, double TipScale, double? SuperN);

/// <summary>A held villager prop composed through the grammar (spec 3.9.7.4, 3.9.7.6): <c>prop.pitchfork</c>,
/// <c>prop.broom</c>, <c>prop.ledger</c>, <c>prop.book</c>. Configuration, never an item, so it names its own hand and
/// material (DAT-11), and it composes at its preset's step.</summary>
public sealed record HeldPropRow(string Id, string Chassis, string Hand, string Material,
                                 IReadOnlyDictionary<string, HeldBox> Boxes, IReadOnlyDictionary<string, string> Kinds,
                                 IReadOnlyDictionary<string, string> Surfaces);

/// <summary>A bounded per-word override of the generic <c>sign</c> focus kind (D185; review 2): only <c>depth</c>,
/// <c>elong</c> and <c>inner</c>, each inside the pole chassis's declared bounds (<see cref="ChassisRow.SignBounds"/>, RW
/// fix 17), at most its <c>MaxPerWord</c> per word, and only where a word's <c>ShapeProfile</c> alone does not read at the
/// staff's tip. A shape word needs no row to have a focus.</summary>
public sealed record HeldSignOverride(string Word, double? Depth, double? Elong, double? Inner);

/// <summary>
/// One <c>weapon-parts-&lt;chassis&gt;.json</c>, as loaded: its file name, its chassis word (the file's own suffix, and
/// <c>metadata.chassis</c> must say the same), its schema version and its rows, every block in file order.
/// </summary>
public sealed record WeaponPartsFile(string FileName, string Chassis, int Version,
                                     IReadOnlyList<HeldClassRow> Classes, IReadOnlyList<HeldFormRow> Forms,
                                     IReadOnlyList<HeldFormRow> LatentForms, IReadOnlyList<HeldTraitRow> Traits,
                                     IReadOnlyList<HeldKindRow> Kinds, IReadOnlyList<HeldPropRow> Props,
                                     IReadOnlyList<HeldSignOverride> Signs)
{
    /// <summary>
    /// The held slots' PURPOSES (H3, VS3h; FOLD_IN 562: "kinds of one purpose and design are shared across chassis"):
    /// slot word to a purpose word of <c>visual-designs.json</c> <c>purposes</c> (guard, end-cap, shaft, blade, point,
    /// ...). Only the shared file (<see cref="WeaponPartsConfig.SharedChassis"/>) carries the block, so a purpose is
    /// declared once for every chassis: the bladed pommel and the hafted butt are both <c>end-cap</c>, and a rule or a
    /// stack row written for the purpose reaches both with no per-chassis row. Empty for a chassis file.
    /// </summary>
    public IReadOnlyDictionary<string, string> SlotPurposes { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The host words each slot publishes (H3), the shared file's alone; empty for a chassis file.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> SlotHosts { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>The hold-mode rows (H3), the shared file's alone; empty for a chassis file.</summary>
    public IReadOnlyDictionary<string, HeldHoldMode> HoldModes { get; init; } = new Dictionary<string, HeldHoldMode>(StringComparer.Ordinal);

    /// <summary>The mirror-plane rows (H3), the shared file's alone; empty for a chassis file.</summary>
    public IReadOnlyDictionary<string, HeldMirrorPlane> MirrorPlanes { get; init; } = new Dictionary<string, HeldMirrorPlane>(StringComparer.Ordinal);

    /// <summary>The separate-piece rows (request H4-1), the shared file's alone; null when the file carries no
    /// <c>pieces</c> block (see <see cref="WeaponPartsConfig.PieceTable"/> for what the catalog then reads), and always
    /// null for a chassis file.</summary>
    public IReadOnlyDictionary<string, HeldPieceRow>? Pieces { get; init; }

    /// <summary>The held joints' shared contact-shade strength row (H4b), the shared file's alone; null when no file
    /// declares it (<see cref="WeaponPartsConfig.JointShadeStrength"/> then reads 1.0, today's bytes).</summary>
    public HeldJointShade? JointShade { get; init; }
}

/// <summary>
/// Every <c>weapon-parts-*.json</c> of the content root (spec 3.9.12.2): the held grammar's classes, forms, traits, kinds,
/// props and sign overrides, one file per chassis. WE1 adds the merged lookups the composer reads (class by id, form by
/// (class, word), a chassis's traits and kinds) and the cross-file lints (ids global across the gear files; a class in two
/// chassis files is an error, spec 3.8.19.2's posture); WE0 froze the records and the envelope.
///
/// THE POSTURE is strict (CBS D20, spec 3.8.19.1, 3.9.12): a file that will not parse, has no <c>metadata</c>, names a
/// chassis other than its own suffix, carries an unsupported version or a block of the wrong type is ONE warning and no
/// config (the composed path is unavailable; the legacy path, which never reads these files, is unaffected); an unknown
/// key is one notice naming its file and path; prose keys (<c>metadata</c>, <c>why</c>, <c>_...</c>) are silent.
///
/// FILES AGAINST CHASSIS ROWS (RW's answer 5; WE1's catalog lint, which can see weapon-models.json): a chassis row with
/// no <c>weapon-parts-&lt;chassis&gt;.json</c> is ONE warning and the composed path off; a parts file with no chassis row
/// (and no <see cref="ChassisRow.SubOf"/> parent naming it) is ONE warning too, because orphan data that is never read is
/// a silent miss. An existing file with no rows is valid; each item of that chassis then draws the marked placeholder
/// with one notice.
/// </summary>
public sealed class WeaponPartsConfig
{
    /// <summary>The one glob (spec 3.9.12.2, fact 86): every file of the family is a chassis file, and nothing else
    /// matches it.</summary>
    public const string FileGlob = "weapon-parts-*.json";
    /// <summary>The family's prefix; the chassis word is what follows it, up to <see cref="FileSuffix"/>.</summary>
    public const string FilePrefix = "weapon-parts-";
    public const string FileSuffix = ".json";
    /// <summary>The schema version this loader reads (<c>metadata.version</c>, spec 3.9.12.2).</summary>
    public const int SupportedVersion = 1;

    /// <summary>The row blocks a file must carry (each an object, empty allowed), in the spec's order (3.9.12.2).</summary>
    public static readonly IReadOnlyList<string> RequiredBlocks = ["classes", "forms", "latentForms", "traits", "kinds", "props"];
    /// <summary>The blocks a file may carry: the per-word sign overrides of D185 (a pole file's; review 2).</summary>
    public static readonly IReadOnlyList<string> OptionalBlocks = ["signs", "slotPurposes", "slotHosts", "holdModes", "mirrorPlanes", "pieces", "jointShade"];

    /// <summary>The blocks only the shared file may carry (one table each for every chassis).</summary>
    public static readonly IReadOnlyList<string> SharedOnlyBlocks = ["slotPurposes", "slotHosts", "holdModes", "mirrorPlanes", "pieces", "jointShade"];

    /// <summary>The host words a held slot publishes (the shared file's <c>slotHosts</c>; visual-designs.json hosts:
    /// guard, grip, pommel, tip, edge, rim, face, ...), so a shared design family that consumes a host word (a crystal
    /// accretion on the guard) lands on a held item with no row naming the item. Empty for a slot with no row.</summary>
    public IReadOnlyList<string> HostsOf(string slot)
    {
        foreach (var f in Files)
            if (f.SlotHosts.TryGetValue(slot, out var h)) return h;
        return [];
    }

    /// <summary>The hand side words a class row's <c>attach</c> names (H3: the attach side comes from the class row,
    /// never from a family word in code): <c>main</c> attaches the item's frame to the drawn hand, <c>off</c> to the left
    /// hand whatever hand draws it (the bow, D12).</summary>
    public static readonly IReadOnlyList<string> AttachSides = ["main", "off"];

    /// <summary>The body's grip pose families a hold mode may name (the engine's PeopleGrip, code-bound: a new pose is
    /// rig work, PLAN 6 permutation 4).</summary>
    public static readonly IReadOnlyList<string> HoldPoses = ["hilt", "spaced", "bow"];

    /// <summary>A hold-mode row by word, from the shared file, or null (the grammar lint refuses a class whose mode has
    /// no row).</summary>
    public HeldHoldMode? HoldModeOf(string mode)
    {
        foreach (var f in Files)
            if (f.HoldModes.TryGetValue(mode, out var m)) return m;
        return null;
    }

    /// <summary>A mirror-plane row by word, from the shared file, or null (the grammar lint refuses a kind whose plane
    /// has no row).</summary>
    public HeldMirrorPlane? MirrorPlaneOf(string plane)
    {
        foreach (var f in Files)
            if (f.MirrorPlanes.TryGetValue(plane, out var m)) return m;
        return null;
    }

    /// <summary>The words a piece row's <c>show</c> may name: the states WE5's HeldItemNode can draw a piece in (in
    /// hand, holstered, or both). Code-bound like <see cref="HoldPoses"/>: a new state is node work, never a row.</summary>
    public static readonly IReadOnlyList<string> PieceShows = ["hand", "holster", "always"];

    /// <summary>The item's own mesh (<c>HeldGrammar.PieceItem</c>): never a piece row's slot.</summary>
    public const string PieceItemWord = "item";

    /// <summary>
    /// The piece table a catalog reads when NO file carries a <c>pieces</c> block: exactly the closed list the composer
    /// held before request H4-1 (the scabbard shown in the holster, the buckler's enarmes in hand), so a catalog written
    /// before the block existed composes byte-equal. It is the old behaviour, named and pinned by a test, never a guess:
    /// the shipped <c>weapon-parts-shared.json</c> gains the block in its owner's row (request H4-8), and from the moment
    /// any file declares the block, that block alone is the table (a slot it leaves out is part of the item).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, HeldPieceRow> LegacyPieces = new Dictionary<string, HeldPieceRow>(StringComparer.Ordinal)
    {
        ["sheath"] = new("sheath", "holster"),
        ["enarmes"] = new("enarmes", "hand"),
    };

    /// <summary>The piece table in force: the one file's <c>pieces</c> block (only the shared file may carry it), or
    /// <see cref="LegacyPieces"/> when no file does.</summary>
    public IReadOnlyDictionary<string, HeldPieceRow> PieceTable
        => Files.Select(f => f.Pieces).FirstOrDefault(p => p is not null) ?? LegacyPieces;

    /// <summary>The piece row of a slot (request H4-1): non-null when the slot is a SEPARATE piece, built and cached
    /// apart from the item (<c>HeldBuilder.BuildPiece</c>), null when its parts are the item's own.</summary>
    public HeldPieceRow? PieceOf(string slot) => PieceTable.TryGetValue(slot, out var p) ? p : null;

    /// <summary>
    /// The held joints' shared contact-shade strength (H4b): the shared file's <c>jointShade.strength</c>, or
    /// <c>1.0</c> (the floor, today's bytes) when no file declares the row. One number for every held joint and
    /// every chassis (<see cref="HeldJointShade"/>'s own doc), read by <c>HeldBuilder.ContactShade</c> and applied
    /// only at V.
    /// </summary>
    public double JointShadeStrength => Files.Select(f => f.JointShade).FirstOrDefault(j => j is not null)?.Strength ?? 1.0;

    /// <summary>
    /// The shared file's chassis word (FOLD_IN 346: "a new weapon-parts-shared.json for kinds shared across chassis. The
    /// existing glob reads it, but WeaponPartsConfig treats every file of the family as a chassis file today, so it
    /// special-cases this one"). It keeps the family's envelope (so the one glob, the strict rows and T89's loader
    /// posture hold for it unchanged), carries no chassis row in weapon-models.json (the grammar lint skips its orphan
    /// check), and alone may carry <c>slotPurposes</c>.
    /// </summary>
    public const string SharedChassis = "shared";

    /// <summary>The purpose a held slot serves (<see cref="WeaponPartsFile.SlotPurposes"/> of the shared file), or null
    /// when no file declares one (a slot with no purpose is reached by no purpose-scoped rule, which the purpose lint
    /// of the shared file reports).</summary>
    public string? PurposeOf(string slot)
    {
        foreach (var f in Files)
            if (f.SlotPurposes.TryGetValue(slot, out var p)) return p;
        return null;
    }

    /// <summary>Every slot whose purpose is <paramref name="purpose"/>, ordinally (the slots a kind shared by that
    /// purpose can fill, on any chassis). Empty when no slot serves it.</summary>
    public IReadOnlyList<string> SlotsOfPurpose(string purpose)
        => Files.SelectMany(f => f.SlotPurposes).Where(kv => kv.Value == purpose).Select(kv => kv.Key)
                .Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();

    /// <summary>Every loaded file, in ordinal file-name order.</summary>
    public required IReadOnlyList<WeaponPartsFile> Files { get; init; }

    /// <summary>Unknown keys and the like, one line each, prefixed by the file, in file order. Empty for the shipped
    /// files (T89).</summary>
    public required IReadOnlyList<string> Notices { get; init; }

    /// <summary>The file of a chassis, or null when no file declares it.</summary>
    public WeaponPartsFile? FileOf(string chassis) => Files.FirstOrDefault(f => f.Chassis == chassis);

    // ---- the merged lookups the composer reads (WE1) ---------------------------------------------------------------
    //
    // Linear scans over the files in ordinal order and the rows in file order, on purpose: the tables are tens of rows,
    // and a scan has no hash order to leak into a composition (T62). The cross-file uniqueness that makes "the first
    // match" the ONLY match is LintRows's, run at load.

    /// <summary>A class row by id, in any chassis file (a class id names one class in one file, <see cref="LintRows"/>).</summary>
    public HeldClassRow? ClassOf(string id)
    {
        foreach (var f in Files)
            foreach (var c in f.Classes)
                if (c.Id == id) return c;
        return null;
    }

    /// <summary>
    /// The form row of a WORD for a class (API.md departure W3): the non-latent form of <paramref name="cls"/> whose
    /// <c>words</c> hold the word. A word can name forms of two classes (<c>axe</c>: the weapon class axe and the tool
    /// axe_tool), so the class axis resolves first and the form is looked up inside it; a (class, word) pair in two rows
    /// is a load error. Null when the class has no form for the word.
    /// </summary>
    public HeldFormRow? FormOf(string cls, string word)
    {
        foreach (var f in Files)
            foreach (var form in f.Forms)
                if (form.Class == cls && form.Words.Contains(word)) return form;
        return null;
    }

    /// <summary>A form row by its id (non-latent or latent) inside a class: the class's standard form, a preset's.</summary>
    public HeldFormRow? FormById(string cls, string id)
    {
        foreach (var f in Files)
            foreach (var form in f.Forms.Concat(f.LatentForms))
                if (form.Class == cls && form.Id == id) return form;
        return null;
    }

    /// <summary>A form row whose words hold <paramref name="word"/> and which declares a PRESENTATION class (D181: a
    /// word combat leaves unmapped, such as <c>whip</c>), or null.</summary>
    public HeldFormRow? PresentationFormOf(string word)
    {
        foreach (var f in Files)
            foreach (var form in f.Forms)
                if (form.Words.Contains(word) && ClassOf(form.Class) is { Presentation: true }) return form;
        return null;
    }

    /// <summary>The trait rows of a chassis, in file order (the tag's rows together, in the order the tag lists them).</summary>
    public IReadOnlyList<HeldTraitRow> TraitsOf(string chassis) => FileOf(chassis)?.Traits ?? [];

    /// <summary>The distinct trait tags of a chassis, sorted ordinally (what <see cref="HeldGrammar.TraitsOf"/> intersects
    /// an item's tags with).</summary>
    public IReadOnlyList<string> TraitTagsOf(string chassis)
        => TraitsOf(chassis).Select(t => t.Tag).Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// A kind row of a chassis by its key (<c>guard.quillons</c>), or null. A kind the chassis file does not declare is
    /// looked up in the SHARED file under its slot's purpose (H3; FOLD_IN 562: "a kind of one purpose and design is
    /// shared across chassis"): <c>pommel.knob</c> on bladed and <c>butt.knob</c> on pole both find the shared
    /// <c>end-cap.knob</c>, so an end cap or a shaft core is authored once. The chassis's own row wins (a chassis may keep
    /// its own design of a purpose).
    /// </summary>
    public HeldKindRow? KindOf(string chassis, string key)
    {
        if (FileOf(chassis) is { } file)
            foreach (var k in file.Kinds)
                if (k.Key == key) return k;
        var dot = key.IndexOf('.');
        if (chassis == SharedChassis || dot <= 0 || PurposeOf(key[..dot]) is not { } purpose || FileOf(SharedChassis) is not { } shared) return null;
        var sharedKey = purpose + key[dot..];
        foreach (var k in shared.Kinds)
            if (k.Key == sharedKey) return k;
        return null;
    }

    /// <summary>A held prop row by id, in any chassis file, or null.</summary>
    public HeldPropRow? PropOf(string id)
    {
        foreach (var f in Files)
            foreach (var p in f.Props)
                if (p.Id == id) return p;
        return null;
    }

    /// <summary>
    /// The cross-file rules (spec 3.8.19.2's posture; API.md section 8): a class id in one file only; a (class, word) pair
    /// in one form row only (W3's condition); a prop id in one file only. Each breach is one error line naming both files.
    /// Pure; the catalog's grammar lint (HeldGrammar.LintGrammar) runs it with the chassis rows in hand.
    /// </summary>
    public IReadOnlyList<string> LintRows()
    {
        var errors = new List<string>();
        var classAt = new Dictionary<string, string>(StringComparer.Ordinal);
        var propAt = new Dictionary<string, string>(StringComparer.Ordinal);
        var wordAt = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in Files)
        {
            // The shared file holds tables and kinds shared by purpose, never a class, form, trait, prop or sign: those
            // belong to a chassis (a class written here would be reached by ClassOf with the chassis 'shared', which
            // has no chassis row and no slots, so it would compose nothing and say nothing; review finding 2). The
            // blocks stay REQUIRED (one envelope for the family, T89), so each must be empty.
            if (f.Chassis == SharedChassis)
                foreach (var (block, n) in new[] { ("classes", f.Classes.Count), ("forms", f.Forms.Count), ("latentForms", f.LatentForms.Count),
                                                   ("traits", f.Traits.Count), ("props", f.Props.Count), ("signs", f.Signs.Count) })
                    if (n > 0)
                        errors.Add($"{f.FileName} {block}: {n} row(s); the shared file holds only slot tables and kinds shared by purpose (a {block} row belongs in a chassis file)");
            foreach (var c in f.Classes)
                if (!classAt.TryAdd(c.Id, f.FileName))
                    errors.Add($"{f.FileName} classes.{c.Id}: the class is already declared in {classAt[c.Id]} (a class lives in one chassis file)");
            foreach (var p in f.Props)
                if (!propAt.TryAdd(p.Id, f.FileName))
                    errors.Add($"{f.FileName} props.{p.Id}: the prop is already declared in {propAt[p.Id]}");
            foreach (var form in f.Forms)
                foreach (var w in form.Words)
                    if (!wordAt.TryAdd(form.Class + "|" + w, $"{f.FileName} forms.{form.Id}"))
                        errors.Add($"{f.FileName} forms.{form.Id}: the word '{w}' of class {form.Class} is already a word of {wordAt[form.Class + "|" + w]} (one form per (class, word), W3)");
        }
        return errors;
    }

    /// <summary>
    /// The chassis word a file name declares (spec 3.9.12.2): the text between <see cref="FilePrefix"/> and
    /// <see cref="FileSuffix"/>, when it is a lowercase ASCII word (a letter, then letters, digits or '_'), else null. The
    /// file system matches the glob case-insensitively on Windows, so a <c>weapon-parts-Bladed.JSON</c> would be found;
    /// it is refused here, because a chassis word is an id every other file and test compares ordinally.
    /// </summary>
    public static string? ChassisOfFileName(string fileName)
    {
        if (!fileName.StartsWith(FilePrefix, StringComparison.Ordinal) || !fileName.EndsWith(FileSuffix, StringComparison.Ordinal))
            return null;
        var word = fileName[FilePrefix.Length..^FileSuffix.Length];
        if (word.Length == 0 || word[0] is < 'a' or > 'z') return null;
        foreach (var c in word)
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '_')) return null;
        return word;
    }

    /// <summary>
    /// Loads every <c>&lt;contentRoot&gt;/Definitions.JSON/weapon-parts-*.json</c> (spec 3.9.12.2). Never throws (spec
    /// 4.6): a broken file yields a null config and the ONE warning that names it; notices are listed. Pure: the same
    /// bytes give the same config. No file at all is a valid, empty config (the chassis rows of weapon-models.json say
    /// which files must exist; that lint is WE1's).
    /// </summary>
    public static (WeaponPartsConfig? Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
    {
        if (contentRoot is null)
            return (null, $"[looks] no content root: the {FileGlob} files could not be located, so the composed held items " +
                          "are unavailable. Check GAME1_CONTENT_ROOT.", Array.Empty<string>());
        var dir = Path.Combine(contentRoot, "Definitions.JSON");
        string[] paths;
        try
        {
            paths = Directory.GetFiles(dir, FileGlob);
        }
        catch (Exception e)
        {
            return (null, $"[looks] {dir} could not be listed ({e.GetType().Name}: {e.Message}), so the composed held items " +
                          "are unavailable.", Array.Empty<string>());
        }
        // Ordinal by file name: the glob's own order is the file system's.
        Array.Sort(paths, (a, b) => string.CompareOrdinal(Path.GetFileName(a), Path.GetFileName(b)));

        var files = new List<WeaponPartsFile>(paths.Length);
        var notices = new List<string>();
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            try
            {
                var (file, fileNotices) = ParseFile(name, File.ReadAllText(path));
                files.Add(file);
                notices.AddRange(fileNotices);
            }
            catch (Exception e)
            {
                // The notices of the files that loaded are about a config that is not in use: the warning is the story.
                return (null, $"[looks] {path} would not load ({e.GetType().Name}: {e.Message}), so the composed held items " +
                              "are unavailable (the legacy held models are unaffected).", Array.Empty<string>());
            }
        }
        var cfg = new WeaponPartsConfig { Files = files, Notices = notices };
        return (cfg, null, cfg.Notices);
    }

    /// <summary>
    /// One file's envelope (spec 3.9.12.2): the root an object; <c>metadata</c> an object whose <c>chassis</c> equals the
    /// file name's word and whose <c>version</c> is <see cref="SupportedVersion"/>; every <see cref="RequiredBlocks"/>
    /// block present and an object, every <see cref="OptionalBlocks"/> block an object when present; any other non-prose
    /// key one notice. A broken envelope throws a <see cref="FormatException"/> naming the file and path, which
    /// <see cref="Load"/> turns into its warning.
    /// </summary>
    public static (WeaponPartsFile File, IReadOnlyList<string> Notices) ParseFile(string fileName, string json)
    {
        var chassis = ChassisOfFileName(fileName)
                      ?? throw new FormatException($"{fileName}: the name is not {FilePrefix}<chassis>{FileSuffix} with a lowercase chassis word");
        var r = new LookConfigReader(fileName);
        var root = r.Root(json);
        r.OnlyKnown(root, "", [.. RequiredBlocks, .. OptionalBlocks]);

        // metadata is prose to OnlyKnown (spec 3.0), but two of its keys are the file's identity, so they are read here.
        var meta = r.Obj(r.Required(root, "metadata", ""), "metadata");
        var declared = r.Str(r.Required(meta, "chassis", "metadata"), "metadata.chassis");
        if (declared != chassis)
            throw new FormatException($"{fileName} metadata.chassis: '{declared}' is not the file's own chassis '{chassis}' (one file per chassis)");
        var version = r.Int(r.Required(meta, "version", "metadata"), "metadata.version");
        if (version != SupportedVersion)
            throw new FormatException($"{fileName} metadata.version: {version} is not {SupportedVersion}, the version this loader reads");

        var blocks = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var b in RequiredBlocks) blocks[b] = r.Obj(r.Required(root, b, ""), b);
        foreach (var b in OptionalBlocks)
            if (root.TryGetPropertyValue(b, out var n)) blocks[b] = r.Obj(n, b);

        // slotPurposes (H3): only the shared file declares them, each a slot word to a purpose word (lowercase letters
        // and '-', the visual-designs.json purpose spelling); a chassis file that carried one would split the one table.
        foreach (var b in SharedOnlyBlocks)
            if (chassis != SharedChassis && blocks.ContainsKey(b))
                throw new FormatException($"{fileName} {b}: only {FilePrefix}{SharedChassis}{FileSuffix} declares {(b == "slotPurposes" ? "slot purposes" : b)} (one table for every chassis)");
        var modes = new Dictionary<string, HeldHoldMode>(StringComparer.Ordinal);
        if (blocks.Remove("holdModes", out var hm))
            foreach (var (word, n) in r.Entries(hm))
            {
                var mp = "holdModes." + word;
                var mo = r.Obj(n, mp);
                Strict(fileName, mo, mp, "offGrip", "pose");
                var off = r.Str(r.Required(mo, "offGrip", mp), mp + ".offGrip");
                if (off is not ("axis" or "none")) throw new FormatException($"{fileName} {mp}.offGrip: '{off}' is not axis or none");
                var pose = r.Str(r.Required(mo, "pose", mp), mp + ".pose");
                if (!HoldPoses.Contains(pose)) throw new FormatException($"{fileName} {mp}.pose: '{pose}' is not a body grip pose ({string.Join(", ", HoldPoses)})");
                modes[Word(fileName, word, mp)] = new HeldHoldMode(word, off == "axis", pose);
            }
        var planes = new Dictionary<string, HeldMirrorPlane>(StringComparer.Ordinal);
        if (blocks.Remove("mirrorPlanes", out var mpl))
            foreach (var (word, n) in r.Entries(mpl))
            {
                var pp = "mirrorPlanes." + word;
                var po = r.Obj(n, pp);
                Strict(fileName, po, pp, "negate");
                var axisWord = r.Str(r.Required(po, "negate", pp), pp + ".negate");
                var axis = axisWord switch { "x" => 0, "y" => 1, "z" => 2, _ => -1 };
                if (axis < 0) throw new FormatException($"{fileName} {pp}.negate: '{axisWord}' is not an item-frame axis (x, y or z)");
                planes[Word(fileName, word, pp)] = new HeldMirrorPlane(word, axis);
            }
        // pieces (request H4-1): slot word to { show }; the item's own word is refused (its mesh is never a piece).
        Dictionary<string, HeldPieceRow>? pieceRows = null;
        if (blocks.Remove("pieces", out var pcs))
        {
            pieceRows = new Dictionary<string, HeldPieceRow>(StringComparer.Ordinal);
            foreach (var (slot, n) in r.Entries(pcs))
            {
                var pp = "pieces." + slot;
                if (slot == PieceItemWord)
                    throw new FormatException($"{fileName} {pp}: '{PieceItemWord}' is the item's own mesh, never a separate piece");
                var po = r.Obj(n, pp);
                Strict(fileName, po, pp, "show");
                var show = r.Str(r.Required(po, "show", pp), pp + ".show");
                if (!PieceShows.Contains(show))
                    throw new FormatException($"{fileName} {pp}.show: '{show}' is not a piece state ({string.Join(", ", PieceShows)})");
                pieceRows[Slot(fileName, slot, "pieces")] = new HeldPieceRow(slot, show);
            }
        }
        // jointShade (H4b; checkpoint B's B3): ONE object, never a per-word table (HeldJointShade's own doc). strength
        // is bounded [1.0, 4.0] here, before HeldBuilder.ContactShade ever reads it, so a broken row is a load error
        // at the file, never a silent clamp at the builder.
        HeldJointShade? jointShade = null;
        if (blocks.Remove("jointShade", out var js))
        {
            const string jp = "jointShade";
            Strict(fileName, js, jp, "strength");
            var strength = r.Num(r.Required(js, "strength", jp), jp + ".strength");
            if (!(strength >= 1.0) || !(strength <= 4.0))
                throw new FormatException($"{fileName} {jp}.strength: {strength} is not in [1.0, 4.0] (1.0 is the floor: a lower value would lighten a joint; 4.0 is the owner's ceiling against a black seam)");
            jointShade = new HeldJointShade(strength);
        }
        var slotHosts = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (blocks.Remove("slotHosts", out var sh))
            foreach (var (slot, n) in r.Entries(sh))
                slotHosts[Slot(fileName, slot, "slotHosts")] = r.StrList(n, "slotHosts." + slot);
        var purposes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (blocks.Remove("slotPurposes", out var sp))
        {
            foreach (var (slot, n) in r.Entries(sp))
            {
                var word = r.Str(n, "slotPurposes." + slot);
                if (word.Length == 0 || word[0] is < 'a' or > 'z' || word.Any(c => c is not ((>= 'a' and <= 'z') or '-')))
                    throw new FormatException($"{fileName} slotPurposes.{slot}: '{word}' is not a purpose word (lowercase letters and '-')");
                purposes[Slot(fileName, slot, "slotPurposes")] = word;
            }
        }
        var rowCount = blocks.Values.Sum(o => r.Entries(o).Count());
        var file = rowCount == 0
            ? new WeaponPartsFile(fileName, chassis, version, [], [], [], [], [], [], [])
            : ParseRows(fileName, chassis, version, blocks, r);
        return (file with { SlotPurposes = purposes, SlotHosts = slotHosts, HoldModes = modes, MirrorPlanes = planes, Pieces = pieceRows, JointShade = jointShade }, r.Notices.Select(t => $"{fileName}: {t}").ToArray());
    }

    /// <summary>
    /// The row parsers (spec 3.9.10, 3.9.12.2; WE1): classes (with <c>standard</c>, tier-keyed ladder cells and signature
    /// candidates, RW fixes 1, 3, 4), forms (with <c>words</c>, departure W3), latent forms, traits (the three typed forms,
    /// D139), kinds (consumes, seat, publishes, anchors, CBS parts in normalised units, mirror, echo, style ranges in their
    /// three forms, elaboration, bindings, the point law; RW fixes 6, 7), props and the sign overrides (D185).
    ///
    /// EVERY ROW IS STRICT: a missing key, a value of the wrong type, an unknown key inside a row, a word outside the
    /// grammar's (fix 24: ids match <c>[a-z][a-z0-9_.]*</c>, a slot name holds no '.') or a row in a shape the grammar
    /// does not have (a trait row that sets a rung; a third row for one tag; a style range in a fourth shape) throws a
    /// <see cref="FormatException"/> naming the file and the path, which <see cref="Load"/> turns into its ONE warning: a
    /// held row is never half-read, because a half-read kind is a plausible wrong sword (D21). Unknown keys at the
    /// ENVELOPE stay notices (WE0's posture), because there they are a typo beside the data, not inside it.
    /// </summary>
    internal static WeaponPartsFile ParseRows(string fileName, string chassis, int version,
                                              IReadOnlyDictionary<string, JsonObject> blocks, LookConfigReader r)
    {
        var classes = new List<HeldClassRow>();
        foreach (var (id, n) in r.Entries(blocks["classes"]))
            classes.Add(ParseClass(fileName, chassis, id, r.Obj(n, "classes." + id), "classes." + id, r));
        var forms = new List<HeldFormRow>();
        foreach (var (id, n) in r.Entries(blocks["forms"]))
            forms.Add(ParseForm(fileName, id, r.Obj(n, "forms." + id), "forms." + id, latent: false, r));
        var latent = new List<HeldFormRow>();
        foreach (var (id, n) in r.Entries(blocks["latentForms"]))
            latent.Add(ParseForm(fileName, id, r.Obj(n, "latentForms." + id), "latentForms." + id, latent: true, r));
        var traits = new List<HeldTraitRow>();
        foreach (var (tag, n) in r.Entries(blocks["traits"]))
        {
            var p = "traits." + tag;
            var rows = r.Arr(n, p);
            // D139: a tag owns at most two rows (fast's scale and floor), one slot each; a third is a second law hiding
            // in one tag (T77).
            if (rows.Count is < 1 or > 2)
                throw new FormatException($"{fileName} {p}: a tag owns one or two trait rows, never {rows.Count} (D139)");
            for (var i = 0; i < rows.Count; i++)
                traits.Add(ParseTrait(fileName, tag, r.Obj(rows[i], $"{p}[{i}]"), $"{p}[{i}]", r));
        }
        var kinds = new List<HeldKindRow>();
        foreach (var (key, n) in r.Entries(blocks["kinds"]))
            kinds.Add(ParseKind(fileName, key, r.Obj(n, "kinds." + key), "kinds." + key, r, byPurpose: chassis == SharedChassis));
        var props = new List<HeldPropRow>();
        foreach (var (id, n) in r.Entries(blocks["props"]))
            props.Add(ParseProp(fileName, chassis, id, r.Obj(n, "props." + id), "props." + id, r));
        var signs = new List<HeldSignOverride>();
        if (blocks.TryGetValue("signs", out var signBlock))
            foreach (var (word, n) in r.Entries(signBlock))
            {
                var p = "signs." + word;
                var o = r.Obj(n, p);
                Strict(fileName, o, p, "depth", "elong", "inner");
                double? Opt(string k) => o.TryGetPropertyValue(k, out var v) ? r.Num(v, p + "." + k) : null;
                signs.Add(new HeldSignOverride(Id(fileName, word, p), Opt("depth"), Opt("elong"), Opt("inner")));
            }
        return new WeaponPartsFile(fileName, chassis, version, classes, forms, latent, traits, kinds, props, signs);
    }

    /// <summary>The held part key of the sign focus (D185; H4): the builder's DetailBuilder.SignFocusKey, spelled here
    /// for the load rule (Core never references the engine-side builder).</summary>
    public const string SignPartKey = "sign";

    /// <summary>
    /// The keys a sign part's row may carry (rv-S2.H4 finding 7; VAS R9): the ones the lens the builder raises from it
    /// keeps or reads (DetailBuilder.SignFocusPart). Its place (<c>center</c>, <c>rot</c>), its size (<c>radius</c> and
    /// <c>halfDepth</c>, the lens's depth unit), its <c>swatch</c>, <c>fuse</c> and <c>lod2</c>, the facet's
    /// <c>sides</c> (a CBS facet needs it to parse; the lens's own polygon is the sign word's <c>facets</c>) and the mark
    /// itself. Any other key (a facet's <c>tip</c>, <c>regions</c>, <c>jitter</c>, <c>bone</c>, <c>sway</c>, an
    /// <c>op</c> or <c>join</c>) would vanish when the part is rebuilt, so it is a load error naming it, never a silent
    /// drop. A key the lens learns to carry is one more word here and in SignFocusPart's keep list.
    /// </summary>
    public static readonly IReadOnlyList<string> SignPartKeys =
        ["id", "kind", "center", "rot", "sides", "radius", "halfDepth", "swatch", "fuse", "lod2", SignPartKey];

    /// <summary>
    /// Whether a word may stand as a held SURFACE (a class slot's surface, a style choice's entry): a surface word of
    /// material-palette.json <c>surfaceRoles</c> (body, trim, grip, ...), or, from H4 (PLAN 2.4's fourth closed list: "a
    /// part naming a colour role"), a COLOUR ROLE of its <c>roles</c> table (<c>accentMetal</c>, <c>second</c>,
    /// <c>stone</c>, ...), which the held builder colours from the item's colourway exactly as a worn piece's role is
    /// coloured (HeldBuilder.RoleColourOf). So a guard and a pommel can name the fittings' contrasting metal while the
    /// blade keeps the field: they differ by role, not by darkness. Read from the build's embedded palette (F0), so a new
    /// role is a row of the palette, never an edit here.
    /// </summary>
    public static bool IsHeldSurface(string word)
        => GearGrammar.IndexOf(GearGrammar.SurfaceRoles, word) >= 0 || MaterialPaletteConfig.BuiltIn.Roles.ContainsKey(word);

    // ---- one row each ------------------------------------------------------------------------------------------------

    private static HeldClassRow ParseClass(string file, string chassis, string id, JsonObject o, string p, LookConfigReader r)
    {
        Strict(file, o, p, "standard", "hands", "twoHand", "length", "styles", "distance", "boxes", "ladder", "signature",
               "surfaces", "cartouche", "presentation", "attach");
        // The attach side (H3): the class row says which hand's frame the item rides, so no code rule names a family
        // (the bow's D12 left-hand attach was `family == "bow"` in WeaponModelLook and NpcLook.Held).
        var attach = r.Str(r.Required(o, "attach", p), p + ".attach");
        if (!AttachSides.Contains(attach))
            throw new FormatException($"{file} {p}.attach: '{attach}' is not {string.Join(" or ", AttachSides)}");
        Id(file, id, p);
        var hands = r.Int(r.Required(o, "hands", p), p + ".hands");
        if (hands is not (1 or 2)) throw new FormatException($"{file} {p}.hands: {hands} hands (1 or 2)");
        HeldTwoHand? twoHand = null;
        if (o.TryGetPropertyValue("twoHand", out var thn) && thn is not null)
        {
            var th = r.Obj(thn, p + ".twoHand");
            Strict(file, th, p + ".twoHand", "mode", "spacing");
            // The mode is a ROW WORD (H3): any word here, judged against weapon-parts-shared.json holdModes by the
            // grammar lint (a mode with no row, an axis mode with no spacing, an off-axis mode with one), because the
            // rows of another file are not known while one file parses.
            var mode = Word(file, r.Str(r.Required(th, "mode", p + ".twoHand"), p + ".twoHand.mode"), p + ".twoHand.mode");
            var hasSpacing = th.ContainsKey("spacing");
            var spacing = hasSpacing ? r.Num(th["spacing"], p + ".twoHand.spacing") : 0.0;
            if (spacing < 0) throw new FormatException($"{file} {p}.twoHand.spacing: a spacing is a distance, never negative");
            twoHand = new HeldTwoHand(mode, spacing) { HasSpacing = hasSpacing };
        }
        var styles = r.Int(r.Required(o, "styles", p), p + ".styles");
        if (styles < 1) throw new FormatException($"{file} {p}.styles: at least one style (D140)");
        var distance = r.Str(r.Required(o, "distance", p), p + ".distance");
        if (!HeldGrammar.Distances.Contains(distance))
            throw new FormatException($"{file} {p}.distance: '{distance}' is not {string.Join(" or ", HeldGrammar.Distances)} (O36)");
        var boxes = new Dictionary<string, HeldBox>(StringComparer.Ordinal);
        foreach (var (slot, bn) in r.Entries(r.Obj(r.Required(o, "boxes", p), p + ".boxes")))
            boxes[Slot(file, slot, p + ".boxes")] = ParseBox(file, r.Obj(bn, $"{p}.boxes.{slot}"), $"{p}.boxes.{slot}", r);
        // RW fix 3: the class's departures from its chassis's default ladder, PER CELL (slot -> tier -> kind).
        var ladder = new Dictionary<string, IReadOnlyDictionary<int, string>>(StringComparer.Ordinal);
        foreach (var (slot, ln) in r.Entries(r.Obj(r.Required(o, "ladder", p), p + ".ladder")))
        {
            var lp = $"{p}.ladder.{slot}";
            var cells = new Dictionary<int, string>();
            foreach (var (t, kn) in r.Entries(r.Obj(ln, lp)))
            {
                if (!SelectorParser.TryTier(t, out var tier)) throw new FormatException($"{file} {lp}.{t}: a ladder cell is keyed by a tier 1-4");
                cells[tier] = Word(file, r.Str(kn, $"{lp}.{t}"), $"{lp}.{t}");
            }
            ladder[Slot(file, slot, p + ".ladder")] = cells;
        }
        var signature = new List<HeldSignature>();
        var sigArr = r.Arr(r.Required(o, "signature", p), p + ".signature");
        for (var i = 0; i < sigArr.Count; i++)
            signature.Add(ParseSignature(file, sigArr[i], $"{p}.signature[{i}]", r));
        var surfaces = new Dictionary<string, string>(StringComparer.Ordinal);
        var choices = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        string Role(JsonNode? rn, string rp)
        {
            var role = r.Str(rn, rp);
            return IsHeldSurface(role) ? role
                : throw new FormatException($"{file} {rp}: '{role}' is neither a surface role ({string.Join(", ", GearGrammar.SurfaceRoles)}) nor a colour role of {MaterialPaletteConfig.FileName} ({string.Join(", ", MaterialPaletteConfig.BuiltIn.Roles.Keys.OrderBy(k => k, StringComparer.Ordinal))})");
        }
        foreach (var (slot, sn) in r.Entries(r.Obj(r.Required(o, "surfaces", p), p + ".surfaces")))
        {
            var sp = $"{p}.surfaces.{slot}";
            if (sn is JsonObject so)
            {
                // A style choice (WE1-fix): { "of": [role, role, ...] }, at least two different surface roles.
                Strict(file, so, sp, "of");
                var list = r.Arr(r.Required(so, "of", sp), sp + ".of").Select((x, i) => Role(x, $"{sp}.of[{i}]")).ToArray();
                if (list.Length < 2 || list.Distinct(StringComparer.Ordinal).Count() != list.Length)
                    throw new FormatException($"{file} {sp}.of: a surface choice is at least two different roles");
                choices[Slot(file, slot, p + ".surfaces")] = list;
            }
            else surfaces[Slot(file, slot, p + ".surfaces")] = Role(sn, sp);
        }
        double? cartoucheR = null;
        if (o.TryGetPropertyValue("cartouche", out var cn))
        {
            var co = r.Obj(cn, p + ".cartouche");
            Strict(file, co, p + ".cartouche", "R");
            cartoucheR = r.Num(r.Required(co, "R", p + ".cartouche"), p + ".cartouche.R");
            if (cartoucheR <= 0) throw new FormatException($"{file} {p}.cartouche.R: a radius is positive");
        }
        var presentation = o.TryGetPropertyValue("presentation", out var pn) && r.Bool(pn, p + ".presentation");
        return new HeldClassRow(id, chassis, Word(file, r.Str(r.Required(o, "standard", p), p + ".standard"), p + ".standard"),
                                hands, twoHand, r.Num(r.Required(o, "length", p), p + ".length"), styles, distance, boxes,
                                ladder, signature, surfaces, cartoucheR, presentation) { SurfaceChoices = choices, Attach = attach };
    }

    private static HeldBox ParseBox(string file, JsonObject o, string p, LookConfigReader r)
    {
        Strict(file, o, p, "L", "W", "T");
        double lOne, lTwo;
        var ln = r.Required(o, "L", p);
        if (ln is JsonObject lo)
        {
            // A grip's L by grip span (D141); every other slot writes one number.
            Strict(file, lo, p + ".L", HeldGrammar.GripSpans.ToArray());
            lOne = r.Num(r.Required(lo, HeldGrammar.GripSpanOne, p + ".L"), p + ".L.one");
            lTwo = r.Num(r.Required(lo, HeldGrammar.GripSpanTwo, p + ".L"), p + ".L.two");
        }
        else lOne = lTwo = r.Num(ln, p + ".L");
        var w = r.Num(r.Required(o, "W", p), p + ".W");
        var t = r.Num(r.Required(o, "T", p), p + ".T");
        if (lOne <= 0 || lTwo <= 0 || w <= 0 || t <= 0) throw new FormatException($"{file} {p}: a box's L, W and T are positive (tiles)");
        return new HeldBox(lOne, lTwo, w, t);
    }

    /// <summary>RW fix 1: a string is one kind key, an array several kind keys, an object one slot with a module call.</summary>
    private static HeldSignature ParseSignature(string file, JsonNode? n, string p, LookConfigReader r)
    {
        HeldSignaturePart KindKey(string key, string kp)
        {
            var dot = key.IndexOf('.');
            if (dot <= 0 || dot == key.Length - 1) throw new FormatException($"{file} {kp}: '{key}' is not <slot>.<kind>");
            return new HeldSignaturePart(Slot(file, key[..dot], kp), Word(file, key[(dot + 1)..], kp), null);
        }
        switch (n)
        {
            case JsonValue:
                return new HeldSignature([KindKey(r.Str(n, p), p)]);
            case JsonArray a:
                if (a.Count == 0) throw new FormatException($"{file} {p}: a signature candidate places at least one part");
                return new HeldSignature(a.Select((x, i) => KindKey(r.Str(x, $"{p}[{i}]"), $"{p}[{i}]")).ToArray());
            case JsonObject o:
                Strict(file, o, p, "slot", "call");
                var call = SelectorParser.ParseCall(r.Obj(r.Required(o, "call", p), p + ".call"), out var err)
                           ?? throw new FormatException($"{file} {p}.call: {err}");
                return new HeldSignature([new HeldSignaturePart(Slot(file, r.Str(r.Required(o, "slot", p), p + ".slot"), p + ".slot"), null, call)]);
            default:
                throw r.Bad(p, "a kind key, a list of kind keys or { slot, call }", n);
        }
    }

    private static HeldFormRow ParseForm(string file, string id, JsonObject o, string p, bool latent, LookConfigReader r)
    {
        Strict(file, o, p, "class", "factor", "kinds", "words");
        Id(file, id, p);
        var factor = r.Num(r.Required(o, "factor", p), p + ".factor");
        // D11 amended: a form's business end stays within 12% of its class's.
        if (factor < 0.88 - 1e-9 || factor > 1.12 + 1e-9)
            throw new FormatException($"{file} {p}.factor: {LookConfigReader.F(factor)} is outside 0.88-1.12 (D11 amended)");
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slot, kn) in r.Entries(r.Obj(r.Required(o, "kinds", p), p + ".kinds")))
            kinds[Slot(file, slot, p + ".kinds")] = Word(file, r.Str(kn, $"{p}.kinds.{slot}"), $"{p}.kinds.{slot}");
        // A form's words default to its own id; a latent form ships no word (spec 3.9.10.1).
        IReadOnlyList<string> words = o.TryGetPropertyValue("words", out var wn)
            ? r.StrList(wn, p + ".words").Select((w, i) => Word(file, w, $"{p}.words[{i}]")).ToArray()
            : latent ? [] : [id];
        if (latent && words.Count > 0) throw new FormatException($"{file} {p}.words: a latent form ships no word (spec 3.9.10.1)");
        return new HeldFormRow(id, Word(file, r.Str(r.Required(o, "class", p), p + ".class"), p + ".class"), words, factor, kinds, latent);
    }

    /// <summary>D139: one of three typed forms, one slot each; a key outside the form's (a "rung") is a load error.</summary>
    private static HeldTraitRow ParseTrait(string file, string tag, JsonObject o, string p, LookConfigReader r)
    {
        var slot = Slot(file, r.Str(r.Required(o, "slot", p), p + ".slot"), p + ".slot");
        var forms = (o.ContainsKey("kind") ? 1 : 0) + (o.ContainsKey("module") ? 1 : 0) + (o.ContainsKey("scale") ? 1 : 0);
        if (forms != 1)
            throw new FormatException($"{file} {p}: a trait row is exactly one of {{ slot, kind }}, {{ slot, module }} or {{ slot, scale }} (D139)");
        if (o.ContainsKey("kind"))
        {
            Strict(file, o, p, "slot", "kind", "mode");
            string? mode = null;
            if (o.TryGetPropertyValue("mode", out var mn))
            {
                mode = r.Str(mn, p + ".mode");
                if (mode != HeldGrammar.FloorMode) throw new FormatException($"{file} {p}.mode: '{mode}' is not '{HeldGrammar.FloorMode}'");
            }
            return new HeldTraitRow(tag, slot, HeldGrammar.TraitRowForm.Kind, Word(file, r.Str(o["kind"], p + ".kind"), p + ".kind"), mode, null, null);
        }
        if (o.ContainsKey("module"))
        {
            Strict(file, o, p, "slot", "module");
            var call = SelectorParser.ParseCall(r.Obj(o["module"], p + ".module"), out var err)
                       ?? throw new FormatException($"{file} {p}.module: {err}");
            if (call.At.Length == 0) throw new FormatException($"{file} {p}.module: a trait's module names the anchor it binds ('at')");
            return new HeldTraitRow(tag, slot, HeldGrammar.TraitRowForm.Module, null, null, call, null);
        }
        Strict(file, o, p, "slot", "scale");
        var scale = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (axis, an) in r.Entries(r.Obj(o["scale"], p + ".scale")))
        {
            if (!HeldGrammar.BoxAxes.Contains(axis)) throw new FormatException($"{file} {p}.scale.{axis}: a box axis is L, T or W");
            var f = r.Num(an, $"{p}.scale.{axis}");
            if (f <= 0) throw new FormatException($"{file} {p}.scale.{axis}: a scale is positive");
            scale[axis] = f;
        }
        if (scale.Count == 0) throw new FormatException($"{file} {p}.scale: at least one axis");
        return new HeldTraitRow(tag, slot, HeldGrammar.TraitRowForm.Scale, null, null, null, scale);
    }

    private static HeldKindRow ParseKind(string file, string key, JsonObject o, string p, LookConfigReader r, bool byPurpose = false)
    {
        Strict(file, o, p, "consumes", "seat", "publishes", "anchors", "parts", "mirror", "echo", "style", "elaboration",
               "bindings", "point", "over", "terminals");
        var dot = key.IndexOf('.');
        if (dot <= 0 || dot == key.Length - 1) throw new FormatException($"{file} {p}: a kind key is <slot>.<kind>");
        // A shared kind is keyed by its PURPOSE (end-cap.knob, shaft.round), a visual-designs.json purpose word
        // (lowercase letters and '-'); a chassis kind by its slot.
        var slot = byPurpose
            ? (key[..dot] is var pw && pw.Length > 0 && pw[0] is >= 'a' and <= 'z' && pw.All(c => c is (>= 'a' and <= 'z') or '-')
                ? pw : throw new FormatException($"{file} {p}: '{key[..dot]}' is not a purpose word (a shared kind is keyed <purpose>.<kind>)"))
            : Slot(file, key[..dot], p);
        var kind = Word(file, key[(dot + 1)..], p);
        var consumes = r.Str(r.Required(o, "consumes", p), p + ".consumes");
        if (SelectorParser.ParseAt(consumes, out var cerr) is null) throw new FormatException($"{file} {p}.consumes: {cerr}");
        var seat = HeldGrammar.ParseSeat(r.Required(o, "seat", p), out var serr)
                   ?? throw new FormatException($"{file} {p}.seat: {serr}");
        var publishes = r.StrList(r.Required(o, "publishes", p), p + ".publishes");
        foreach (var (name, i) in publishes.Select((x, i) => (x, i)))
            if (SelectorParser.ParseAt(name, out var perr) is null) throw new FormatException($"{file} {p}.publishes[{i}]: {perr}");
        if (publishes.Distinct(StringComparer.Ordinal).Count() != publishes.Count)
            throw new FormatException($"{file} {p}.publishes: an anchor named twice");
        var anchors = new Dictionary<string, (double, double, double)>(StringComparer.Ordinal);
        if (o.TryGetPropertyValue("anchors", out var an))
            foreach (var (name, vn) in r.Entries(r.Obj(an, p + ".anchors")))
            {
                if (!publishes.Contains(name))
                    throw new FormatException($"{file} {p}.anchors.{name}: an anchor placed but not published");
                var v = r.Arr(vn, $"{p}.anchors.{name}");
                if (v.Count != 3) throw r.Bad($"{p}.anchors.{name}", "an [x, y, z] triple", vn);
                anchors[name] = (r.Num(v[0], $"{p}.anchors.{name}[0]"), r.Num(v[1], $"{p}.anchors.{name}[1]"), r.Num(v[2], $"{p}.anchors.{name}[2]"));
            }
        // A POINT, RING or FACE anchor is a position the next kind is seated on, so it must be placed (spec 3.9.6).
        foreach (var name in publishes)
            if (name.Split('.')[0] is "point" or "ring" or "face" && !anchors.ContainsKey(name))
                throw new FormatException($"{file} {p}.anchors: the published '{name}' has no position in the kind's frame");
        var partsArr = r.Arr(r.Required(o, "parts", p), p + ".parts");
        var parts = new List<JsonObject>(partsArr.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < partsArr.Count; i++)
        {
            var po = r.Obj(partsArr[i], $"{p}.parts[{i}]");
            var pid = r.Str(r.Required(po, "id", $"{p}.parts[{i}]"), $"{p}.parts[{i}].id");
            if (!ids.Add(pid)) throw new FormatException($"{file} {p}.parts: '{pid}' defined twice");
            // Request H9a-3 was attempted here (a lint refusing any loft whose first control segment leaves +X with no
            // 'ref') and REVERTED: H6's shipped guard.quillons loft also leaves +X along Z (a crossbar, by design) with
            // no 'ref', and reads correctly without one (checkpoint B's G6/G7 and the real-shader sheets never flagged
            // it). So "leaves +X" alone is not the defect's real condition; the mixed-kind guard crossbar and the
            // blade-continuation lofts (a sickle's hook, an axe bit, a pick) are different shape families that must be
            // told apart before a lint can refuse one and not the other, and this row cannot tell them apart safely.
            // Left open for the request's own named owner (MOD-F / the Foundation; see this task's RESULT.md).
            // A part may name its own surface ROLE (H3; PLAN 2.4's fourth closed list): a guard arm wrapped in grip
            // leather, a pommel inlay in the trim role. The word is judged by the grammar lint against the roles the
            // family's classes draw (HeldGrammar.LintKind), so the builder always has a material for it; a part that
            // names none takes its class's slot surface, as before.
            if (po.TryGetPropertyValue("swatch", out var swn))
                Word(file, r.Str(swn, $"{p}.parts[{i}].swatch"), $"{p}.parts[{i}].swatch");
            // The sign focus (D185; H4): "sign": true marks the ONE part the held builder rebuilds from the item's sign
            // word's profile (DetailBuilder.SignFocusPart). It is a facet row, because the lens is raised from a facet's
            // radius and half depth as the composer placed them; any other value or kind, or a second sign part, is a
            // load error naming its key (a sign mark the builder could not read would silently draw the row's own shape).
            if (po.TryGetPropertyValue(SignPartKey, out var sgn))
            {
                if (sgn is not JsonValue sv || !sv.TryGetValue<bool>(out var isSign) || !isSign)
                    throw new FormatException($"{file} {p}.parts[{i}].{SignPartKey}: a sign mark is the value true");
                if ((string?)po["kind"] != "facet" || !po.ContainsKey("radius") || !po.ContainsKey("halfDepth"))
                    throw new FormatException($"{file} {p}.parts[{i}].{SignPartKey}: the sign part is a facet with a radius and a half depth (the lens is raised from them)");
                if (parts.Any(x => x.ContainsKey(SignPartKey)))
                    throw new FormatException($"{file} {p}.parts[{i}].{SignPartKey}: a kind carries one sign part");
                var dropped = po.Select(kv => kv.Key).Where(k => !SignPartKeys.Contains(k)).ToList();
                if (dropped.Count > 0)
                    throw new FormatException($"{file} {p}.parts[{i}].{SignPartKey}: the lens is rebuilt from the sign word and does not carry {string.Join(", ", dropped.Select(k => "'" + k + "'"))} (a sign part carries only {string.Join(", ", SignPartKeys)})");
            }
            // The tier bevel law (H3, HeldGrammar.ScalePart): "bevelLaw" is the part's base RELATIVE to the law (1 = the
            // law's own 0.45-0.15 of its thinnest half), so it is a positive number, it needs a half or radii to measure
            // the thin half on, and it never stands beside an absolute "bevel" (two bevels on one part would leave the
            // reader to pick one silently).
            if (po.TryGetPropertyValue("bevelLaw", out var bln))
            {
                var f = r.Num(bln, $"{p}.parts[{i}].bevelLaw");
                if (!(f > 0)) throw new FormatException($"{file} {p}.parts[{i}].bevelLaw: {f} is a base relative to the tier law, above 0");
                if (po.ContainsKey("bevel"))
                    throw new FormatException($"{file} {p}.parts[{i}]: 'bevel' and 'bevelLaw' both set; a part takes its bevel from the tier law or from a fraction of min(T, W), never both");
                if (!po.ContainsKey("half") && !po.ContainsKey("radii"))
                    throw new FormatException($"{file} {p}.parts[{i}].bevelLaw: the law is measured on the part's own thinnest half, and the part has no half or radii");
            }
            parts.Add(po);
        }
        string? mirror = null;
        if (o.TryGetPropertyValue("mirror", out var mn))
        {
            // A ROW WORD (H3): judged against weapon-parts-shared.json mirrorPlanes by the grammar lint.
            mirror = Word(file, r.Str(mn, p + ".mirror"), p + ".mirror");
        }
        JsonObject? echo = null;
        if (o.TryGetPropertyValue("echo", out var en))
        {
            echo = r.Obj(en, p + ".echo");
            Strict(file, echo, p + ".echo", "parts", "count");
            var count = r.Int(r.Required(echo, "count", p + ".echo"), p + ".echo.count");
            if (count < 2) throw new FormatException($"{file} {p}.echo.count: an echo has at least two copies");
            foreach (var (eid, i) in r.StrList(r.Required(echo, "parts", p + ".echo"), p + ".echo.parts").Select((x, i) => (x, i)))
                if (!ids.Contains(eid)) throw new FormatException($"{file} {p}.echo.parts[{i}]: '{eid}' is not one of the kind's parts");
        }
        var style = new Dictionary<string, HeldStyleRange>(StringComparer.Ordinal);
        if (o.TryGetPropertyValue("style", out var stn))
            foreach (var (name, sn) in r.Entries(r.Obj(stn, p + ".style")))
                style[name] = ParseStyle(file, sn, $"{p}.style.{name}", r);
        var elaboration = r.Int(r.Required(o, "elaboration", p), p + ".elaboration");
        if (elaboration < 1) throw new FormatException($"{file} {p}.elaboration: at least 1");
        var bindings = new List<HeldBinding>();
        if (o.TryGetPropertyValue("bindings", out var bn))
        {
            var ba = r.Arr(bn, p + ".bindings");
            for (var i = 0; i < ba.Count; i++)
                bindings.Add(ParseBinding(file, r.Obj(ba[i], $"{p}.bindings[{i}]"), $"{p}.bindings[{i}]", r));
        }
        HeldPointLaw? point = null;
        if (o.TryGetPropertyValue("point", out var ptn))
        {
            var po = r.Obj(ptn, p + ".point");
            Strict(file, po, p + ".point", "start", "tipScale", "superN");
            double? Opt(string k) => po.TryGetPropertyValue(k, out var v) ? r.Num(v, $"{p}.point.{k}") : null;
            point = new HeldPointLaw(Opt("start"), Opt("tipScale") ?? 1.0, Opt("superN"));
            if (parts.Count > 0) throw new FormatException($"{file} {p}.point: a point kind places no part (it rewrites the loft it consumes the tip of)");
        }
        HeldOverLaw? over = null;
        if (o.TryGetPropertyValue("over", out var ovn))
            over = ParseOver(file, r.Obj(ovn, p + ".over"), p, seat, anchors, parts, mirror, echo, style, point, r);
        // The terminal ladder (H3): a part of this kind and at least two rungs, each an object that sets no id or kind.
        HeldTerminals? terminals = null;
        if (o.TryGetPropertyValue("terminals", out var tn))
        {
            var to = r.Obj(tn, p + ".terminals");
            Strict(file, to, p + ".terminals", "part", "ladder");
            var tpart = r.Str(r.Required(to, "part", p + ".terminals"), p + ".terminals.part");
            if (!ids.Contains(tpart)) throw new FormatException($"{file} {p}.terminals.part: '{tpart}' is not one of the kind's parts");
            var la = r.Arr(r.Required(to, "ladder", p + ".terminals"), p + ".terminals.ladder");
            if (la.Count < 2) throw new FormatException($"{file} {p}.terminals.ladder: a ladder has at least two rungs (rung 0 is the plainest end)");
            var rungs = new List<JsonObject>(la.Count);
            for (var i = 0; i < la.Count; i++)
            {
                var ro = r.Obj(la[i], $"{p}.terminals.ladder[{i}]");
                if (ro.ContainsKey("id") || ro.ContainsKey("kind"))
                    throw new FormatException($"{file} {p}.terminals.ladder[{i}]: a terminal rung changes how the end is drawn, never the part's id or kind");
                rungs.Add(ro);
            }
            terminals = new HeldTerminals(tpart, rungs);
        }
        return new HeldKindRow(key, slot, kind, consumes, seat, publishes, parts, mirror, echo, style, elaboration, bindings)
        {
            Anchors = anchors,
            Point = point,
            Over = over,
            Terminals = terminals,
        };
    }

    /// <summary>
    /// The over law's row rules (<see cref="HeldOverLaw"/>): a covered slot, an offset above 0 and a past of 0 or more;
    /// seat 0; exactly the two loft parts <c>body</c> and <c>end</c> with no <c>ctrl</c>, <c>prof</c> or <c>superN</c>; no
    /// mirror, echo, style or point law; every anchor on the centreline. Each breach is a load error naming its key,
    /// because a covering piece that kept a number of its own is the fixed-profile scabbard that let the leaf blade out.
    /// </summary>
    private static HeldOverLaw ParseOver(string file, JsonObject ov, string p, HeldGrammar.HeldSeat seat,
                                         IReadOnlyDictionary<string, (double X, double Y, double Z)> anchors, List<JsonObject> parts,
                                         string? mirror, JsonObject? echo, Dictionary<string, HeldStyleRange> style,
                                         HeldPointLaw? point, LookConfigReader r)
    {
        Strict(file, ov, p + ".over", "slot", "offset", "past", "endClearance");
        var covered = Slot(file, r.Str(r.Required(ov, "slot", p + ".over"), p + ".over.slot"), p + ".over.slot");
        var offset = r.Num(r.Required(ov, "offset", p + ".over"), p + ".over.offset");
        var past = r.Num(r.Required(ov, "past", p + ".over"), p + ".over.past");
        if (!(offset > 0)) throw new FormatException($"{file} {p}.over.offset: a clearance above 0 tiles");
        if (!(past >= 0)) throw new FormatException($"{file} {p}.over.past: a reach of 0 or more tiles");
        // Request H9a-2: optional, the fraction of the offset kept at the covered loft's last station. Absent (null)
        // keeps today's uniform offset, so a row that does not write it is byte-equal.
        double? endClearance = null;
        if (ov.TryGetPropertyValue("endClearance", out var ecNode) && ecNode is not null)
        {
            endClearance = r.Num(ecNode, p + ".over.endClearance");
            if (!(endClearance > 0 && endClearance <= 1))
                throw new FormatException($"{file} {p}.over.endClearance: a fraction above 0 and at most 1 of the offset");
        }
        if (seat.Value != 0 || seat.Unit is not null)
            throw new FormatException($"{file} {p}.seat: a covering kind's root is the covered loft's root, already seated; its seat is 0");
        if (mirror is not null || echo is not null || style.Count > 0 || point is not null)
            throw new FormatException($"{file} {p}: a covering kind carries no mirror, echo, style or point law (its shape is the covered loft's)");
        // Request H4-1: the body loft first, then the end loft if the kind has one (an edge cover is a sleeve with no
        // end), and nothing else; the law writes both from the covered loft, so a third part would be a shape of its own.
        if (parts.Count is < 1 or > 2
            || parts.Where((x, i) => (string?)x["id"] != HeldOverLaw.PartIds[i] || (string?)x["kind"] != "loft").Any())
            throw new FormatException($"{file} {p}.parts: a covering kind is the loft {HeldOverLaw.PartIds[0]}, then optionally the loft {HeldOverLaw.PartIds[1]}, in that order");
        var hasEnd = parts.Count == 2;
        foreach (var (part, i) in parts.Select((x, i) => (x, i)))
            foreach (var k in new[] { "ctrl", "prof", "superN" })
                if (part.ContainsKey(k)) throw new FormatException($"{file} {p}.parts[{i}].{k}: the over law writes it from the covered loft");
        foreach (var (name, v) in anchors.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (v.Y != 0 || v.Z != 0 || v.X is < 0 or > 1)
                throw new FormatException($"{file} {p}.anchors.{name}: a covering kind's anchor lies on its centreline, [f, 0, 0] with f in 0-1");
        if (!hasEnd && past != 0)
            throw new FormatException($"{file} {p}.over.past: a covering kind with no '{HeldOverLaw.PartIds[1]}' reaches nothing past the covered point, so its past is 0");
        return new HeldOverLaw(covered, offset, past) { HasEnd = hasEnd, EndClearance = endClearance };
    }

    /// <summary>RW fix 6: <c>[min, max]</c>, <c>{ "of": [...] }</c> or <c>{ "rel": f }</c>, and nothing else.</summary>
    internal static HeldStyleRange ParseStyle(string file, JsonNode? n, string p, LookConfigReader r)
    {
        if (n is JsonArray a)
        {
            if (a.Count != 2) throw new FormatException($"{file} {p}: a range is [min, max]");
            var lo = r.Num(a[0], p + "[0]");
            var hi = r.Num(a[1], p + "[1]");
            if (hi < lo) throw new FormatException($"{file} {p}: max below min");
            return new HeldStyleRange(lo, hi, null, null);
        }
        if (n is JsonObject o && o.Count == 1 && o.ContainsKey("of"))
        {
            var of = r.List(o["of"], p + ".of", r.Num);
            if (of.Count < 2) throw new FormatException($"{file} {p}.of: a choice of at least two values");
            return new HeldStyleRange(null, null, of, null);
        }
        if (n is JsonObject ro && ro.Count == 1 && ro.ContainsKey("rel"))
        {
            var rel = r.Num(ro["rel"], p + ".rel");
            if (rel is < 0 or >= 1) throw new FormatException($"{file} {p}.rel: a relative range is in [0, 1)");
            return new HeldStyleRange(null, null, null, rel);
        }
        throw new FormatException($"{file} {p}: a style range is [min, max], {{ \"of\": [...] }} or {{ \"rel\": f }} (D140)");
    }

    /// <summary>RW fix 7: exactly one of a ModuleCall (the call grammar's keys) or a kit placement { kit, at, from }.</summary>
    internal static HeldBinding ParseBinding(string file, JsonObject o, string p, LookConfigReader r)
    {
        if (o.ContainsKey("kit"))
        {
            if (o.ContainsKey("m")) throw new FormatException($"{file} {p}: a binding is a module call OR a kit placement, never both");
            Strict(file, o, p, "kit", "at", "from");
            var from = o.TryGetPropertyValue("from", out var fn) ? r.Int(fn, p + ".from") : GearGrammar.MinTier;
            if (from is < GearGrammar.MinTier or > GearGrammar.MaxTier) throw new FormatException($"{file} {p}.from: a tier 1-4");
            var at = r.Str(r.Required(o, "at", p), p + ".at");
            if (SelectorParser.ParseAt(at, out var aerr) is null) throw new FormatException($"{file} {p}.at: {aerr}");
            return new HeldBinding(null, new HeldKitPlacement(r.Str(o["kit"], p + ".kit"), at, from));
        }
        if (!o.ContainsKey("m")) throw new FormatException($"{file} {p}: a binding is a module call (m) or a kit placement (kit)");
        var call = SelectorParser.ParseCall(o, out var err) ?? throw new FormatException($"{file} {p}: {err}");
        if (call.At.Length == 0) throw new FormatException($"{file} {p}: a held binding names the anchor it binds ('at')");
        return new HeldBinding(call, null);
    }

    private static HeldPropRow ParseProp(string file, string chassis, string id, JsonObject o, string p, LookConfigReader r)
    {
        Strict(file, o, p, "hand", "material", "boxes", "kinds", "surfaces");
        if (!id.StartsWith("prop.", StringComparison.Ordinal)) throw new FormatException($"{file} {p}: a prop id starts with 'prop.'");
        var hand = r.Str(r.Required(o, "hand", p), p + ".hand");
        if (hand is not ("main" or "off")) throw new FormatException($"{file} {p}.hand: '{hand}' is not main|off");
        var boxes = new Dictionary<string, HeldBox>(StringComparer.Ordinal);
        foreach (var (slot, bn) in r.Entries(r.Obj(r.Required(o, "boxes", p), p + ".boxes")))
            boxes[Slot(file, slot, p + ".boxes")] = ParseBox(file, r.Obj(bn, $"{p}.boxes.{slot}"), $"{p}.boxes.{slot}", r);
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slot, kn) in r.Entries(r.Obj(r.Required(o, "kinds", p), p + ".kinds")))
            kinds[Slot(file, slot, p + ".kinds")] = Word(file, r.Str(kn, $"{p}.kinds.{slot}"), $"{p}.kinds.{slot}");
        var surfaces = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slot, sn) in r.Entries(r.Obj(r.Required(o, "surfaces", p), p + ".surfaces")))
            surfaces[Slot(file, slot, p + ".surfaces")] = r.Str(sn, $"{p}.surfaces.{slot}");
        return new HeldPropRow(id, chassis, hand, r.Str(r.Required(o, "material", p), p + ".material"), boxes, kinds, surfaces);
    }

    // ---- the words (RW fix 24) ----------------------------------------------------------------------------------------

    /// <summary>
    /// RW fix 24 (W2's condition): a grammar word (a form, class, kind or sign word) starts with a lowercase ASCII letter and
    /// holds only ASCII letters, digits, '_' and '.', so no value <see cref="HeldLook.KeyText"/> writes can hold ':', ',',
    /// '|', '+' or '=' and make a key ambiguous. A slot name is the same without the '.', so a kind key <c>slot.kind</c>
    /// splits back at its first '.'. Fix 24 printed <c>[a-z][a-z0-9_.]*</c>; the spec's own words are camelCase after the
    /// first letter (<c>edgeCover</c>, <c>hornBelly</c>, <c>pommelSeat</c>), and capitals cannot break a key, so they are
    /// admitted (WE1's erratum of fix 24; the separators stay out, which is the fix's point).
    /// </summary>
    public static bool IsWord(string s, bool allowDot = true)
    {
        if (s.Length == 0 || s[0] is < 'a' or > 'z') return false;
        foreach (var c in s)
            if (c is not ((>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_') && !(allowDot && c == '.')) return false;
        return true;
    }

    private static string Word(string file, string s, string p)
        => IsWord(s) ? s : throw new FormatException($"{file} {p}: '{s}' is not a grammar word (a lowercase letter, then letters, digits, '_' or '.'; RW fix 24)");

    private static string Id(string file, string s, string p) => Word(file, s, p);

    private static string Slot(string file, string s, string p)
        => IsWord(s, allowDot: false) ? s : throw new FormatException($"{file} {p}: '{s}' is not a slot name (a lowercase letter, then letters, digits or '_'; no '.')");

    /// <summary>Inside a row every key is known or prose; anything else is a load error (the rows are strict).</summary>
    private static void Strict(string file, JsonObject o, string p, params string[] known)
    {
        foreach (var (k, _) in o)
            if (!LookConfigReader.IsProse(k) && Array.IndexOf(known, k) < 0)
                throw new FormatException($"{file} {LookConfigReader.Join(p, k)}: an unknown key inside a row (the held rows are strict; known: {string.Join(", ", known)})");
    }
}
