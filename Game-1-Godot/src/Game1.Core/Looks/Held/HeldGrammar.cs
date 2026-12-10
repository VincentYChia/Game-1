using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

// THE HELD GRAMMAR (people spec 3.9, 4.9; D132-D153, D181, D184, D185). WE0 scaffolded this file from frozen F1 (spec
// 14.1.5): the records of spec 3.9.5, the records of the chassis block weapon-models.json v2 carries (3.9.12.1), the few
// words the grammar itself is made of, and the composer's signatures. WE1 filled Compose, GripOffX, ParseSeat, the
// sentence and the grammar's lints (LintGrammar, LintLibrary); the fan-out (WE2b, WE3a-WE3e) only ever adds DATA rows.
// The one body still a stub (ArrowOf, WE3d's) throws NotImplementedException naming its owner, so an early caller fails
// loudly by name and never gets a plausible default (D21: misses loud).
//
// SC-WE0 (after JF) applied RW's review of the API (checkpoints/people/RW/RESULT.md) before frozen/WE0: one binding record
// for every module call or kit (fix 7), the style range's three forms and its per-parameter seed (fix 6), the separate
// pieces and their seats (fixes 8, 9), the arrow's entry (fix 10), the sign's profile in the spec (fix 11), the kind
// instance id (fix 13), the off grip's "none" (fix 15), the chassis's business end and sign bounds (fixes 5, 17), the
// key law HeldLook -> HeldKey (fix 19), the INK axis mapping (fix 18) and a required cartouche (fix 23). Each is a record,
// an init-only member or a stub signature with no caller, so every legacy key and [peoplehash] line stays byte-equal.
//
// WHY A GRAMMAR AND NOT A MODEL LIST. Today a held model is a hand-placed part list per family per step (facts 132-133):
// nothing is shared between a sword's guard and a dagger's, or between an axe's haft bands and a spear's collars, which
// is exactly what the owner called designing them one by one. The grammar is shaped like the effect maker (MVT 2, 16;
// SkillGrammar; AttackRig): a CHASSIS lays down the item axis and its named stations; PART KINDS accrete onto stations
// through declared interfaces, so every part is seated in the part it mounts on (nothing floats, T63); SHARED detail
// modules (the very rows armor uses) accrete onto the anchors the placed parts publish; and AXES, each owning exactly one
// thing (spec 3.9.4), modulate the result. One law per axis, read from one table: the tier and finish rows are the
// Foundation's (gear-details.json), and a tier constant written into a held file is a load error (WE1).
//
// WHAT IS CODE AND WHAT IS DATA. The five chassis are DATA rows of weapon-models.json (D132: a sixth chassis is a row,
// never C#), and so are every station, slot, ladder, kind, form, trait and sign override. What is code is only the
// grammar's own words: the layers a slot can live in, the grip spans, the distance words, the ladder's two reserved
// words, the three trait-row forms, the seat units, the box axes, the pieces and the id and key laws. They are closed
// here, in one place, for the reason GearGrammar gives (MVT 18: private tables drift); a missing word is a load error in
// the held files (WE1), a missing row an absence.
//
// DETERMINISM (T62). Compose iterates only lists in file order (a chassis's Slots and MountOrder, a class's signature
// candidates, a kind's parts) and dictionary keys sorted ordinally, never a dictionary's enumeration order; the style
// draw is LookHash over a per-parameter key, never an RNG; nothing reads a clock. Every list below is in the spec's order.

/// <summary>
/// What a held item is composed from (spec 3.9.5): the identity axes, the tier, the sign, the material, the style and
/// whether it is muted (a villager's). Every field comes from a field <c>WeaponModelLook.For</c> already reads (spec
/// 4.9.1), never from a new input. A composed <see cref="HeldLook"/> maps onto it by one law,
/// <see cref="HeldGrammar.KeyOf"/>.
/// </summary>
/// <param name="Family">The class word (<c>sword_1h</c>), a shield or tool family, a presentation class (<c>whip</c>,
/// D181) or a prop id.</param>
/// <param name="Form">The form row's id (spec 3.9.10.1).</param>
/// <param name="GripSpan"><see cref="HeldGrammar.GripSpanOne"/> or <see cref="HeldGrammar.GripSpanTwo"/> (D141).</param>
/// <param name="Tier">1-4 (<see cref="GearGrammar.MinTier"/>-<see cref="GearGrammar.MaxTier"/>): rungs, sharpness,
/// finish, density, ornament and length.</param>
/// <param name="Traits">The traits, sorted ordinally and comma-joined (<see cref="HeldGrammar.TraitsOf"/>).</param>
/// <param name="Sign">The sign word (D136): a shape word, "" (no sign) or <see cref="HeldGrammar.MissSign"/>.</param>
/// <param name="Material">The material key (albedo and the shading class's finish baseline, R4).</param>
/// <param name="Style">The style index, inside the class's <c>styles</c> (D140); presets 0.</param>
/// <param name="Muted">A villager's item (the muted transform; no flair, R6).</param>
public sealed record HeldKey(string Family, string Form, string GripSpan, int Tier, string Traits, string Sign,
                             string Material, int Style, bool Muted);

/// <summary>
/// The span of a held item's working edge (spec 5.14.3, D146): fractions of the grip-to-tip length. AttackRig spaces its
/// ornaments over the stroke span that maps onto [<see cref="EdgeFrom"/>, <see cref="EdgeTo"/>] and sizes them by
/// <see cref="Length"/>, so the swing effect and the solid object agree (D62's ornament float, replaced; WE4).
/// </summary>
public sealed record HeldEdge(float Length, float EdgeFrom, float EdgeTo);

/// <summary>
/// One placed part (spec 3.9.5): a CBS part object (the body system's own keys, fact 123) that the loaded
/// <c>BodyConfig.ParsePart</c> parses unchanged, so held geometry stays JSON end to end. One held key rides on a loft
/// beside them (WE1-fix): <c>"tipSec": [s0, superN]</c>, the point kind's own section from s0 to the tip (the needle's
/// diamond), which HeldBuilder reads and removes before parsing, because a CBS loft has one superN. <see cref="Id"/> is stable,
/// <see cref="HeldGrammar.PartId"/> (<c>&lt;slot&gt;.&lt;kind&gt;.r&lt;rung&gt;.&lt;n&gt;</c>), and starts with its kind
/// instance's id (<see cref="HeldGrammar.KindInstanceId"/>) and a '.'.
/// </summary>
/// <param name="Layer">One of <see cref="HeldGrammar.SlotLayers"/>: the chassis's <c>layers</c> home of the slot. Its reader
/// is WE1's lint <c>LayerOrderHolds</c> (RW fix 20): a kind consumes only anchors published by a kind of its own or an
/// inner layer, and a binding binds only after its host is placed, so the held "mail under plate" (bindings over
/// fittings over core) is a law of the data, not a habit of the author.</param>
public sealed record HeldPart(string Id, string Slot, string Kind, int Rung, string Layer, JsonObject Part);

/// <summary>
/// One record of the item's INK region table (D176; at most <see cref="InkRegions.MaxRecords"/>): a border, band or
/// field (<see cref="GearGrammar.InkRegionKinds"/>) on one part, in its PART-LOCAL fractions, with its pattern or motif,
/// ink role, period (tiles) and contrast. HeldBuilder turns these into the instance's <see cref="InkRegion"/> table
/// through <see cref="HeldGrammar.ToInkRegion"/>, the one conversion.
///
/// THE AXES (RW fix 18). <see cref="S0"/>/<see cref="S1"/> run ALONG the part (0 at its root, 1 at its far end) and
/// <see cref="V0"/>/<see cref="V1"/> run AROUND it (the part's theta / 2pi on a closed part, its lateral fraction on an
/// open one). The Foundation's <see cref="InkRegion"/> is in chart TILES with its V along the part (SurfaceChart: v = s x
/// part length) and its U around it (u = theta / 2pi x the part's wrap). So the two "V"s are different axes: HeldInk.S
/// becomes InkRegion.V (x the part's length) and HeldInk.V becomes InkRegion.U (x the part's wrap, or x its length on an
/// open part). Written here once, converted in one function, so no emitter swaps them by reading the names.
/// </summary>
public sealed record HeldInk(string PartId, string Kind, string PatternOrMotif, float S0, float S1, float V0, float V1,
                             string Role, float Period, float Contrast)
{
    /// <summary>A border's distance from its edge along the surface, in tiles (the bladed border's "inset 0.004", spec
    /// 3.9.9.2), carried straight into <see cref="InkRegion.Inset"/>. 0 for a band or a field. Init-only (RW fix 18), so
    /// the spec's positional record is unchanged.</summary>
    public float Inset { get; init; }
}

/// <summary>A seat with its axis (RW fix 9), in the item frame: where another object meets the item and which way it
/// points. A seat needs an axis, not only a point: a sheath's throat hangs ALONG the strap's frog, and the enarmes wrap
/// ROUND the forearm.</summary>
public sealed record HeldFrame((float X, float Y, float Z) At, (float X, float Y, float Z) Axis);

/// <summary>
/// What the engine needs from a composed item (spec 3.9.5): the off grip's x on the item axis (D141: x = -spacing, or
/// null when there is no off grip), the edge span (D146), the hum region in part-local s and its part, the glyph display
/// path, the cartouche (its part, s span and radius) and the named special anchors the engine reads (a bow's nocks).
///
/// <see cref="GripOffX"/> is NULL for an item of grip span one or of a class with no <c>twoHand</c> row (RW fix 15): any
/// number there would be a plausible default (0 puts the off fist on the main fist, D21), so "no off grip" is spelled as
/// an absence the engine must test. <see cref="Cartouche"/> is always present: every chassis declares one (3.9.7.1) and
/// every weapon carries a sign (D136), so a chassis row without one is a load error (RW fix 23). <see cref="HumPart"/> is
/// "" exactly when <see cref="Hum"/> is null (a board does not hum), and names the hum's part otherwise.
///
/// THE NAMED SPECIAL ANCHORS (review 2b, RV4R2-59; WE1 re-typed WE0's bow-only NockU and NockD): <see cref="Special"/> is
/// one list of (name, position), sorted ordinally by name, of the anchors a chassis row declares the ENGINE reads
/// (<c>special</c>: the bow's <c>nock.U</c> and <c>nock.D</c> today, the string's ends; WE5 reads them by name). The
/// next special anchor (a crossbow's lock, a flail's chain ring) is then a row and a name, never a new field: "a sixth
/// chassis is a row" holds for its anchors too. Names are written without their anchor kind (<c>point.nock.U</c> is
/// <c>nock.U</c>), as the spec writes them.
/// </summary>
public sealed record HeldAnchors(float? GripOffX, HeldEdge? Edge, (float S0, float S1)? Hum, string HumPart,
                                 IReadOnlyList<(float X, float Y, float Z)> DisplayPath,
                                 (string Part, float S0, float S1, float R) Cartouche,
                                 IReadOnlyList<(string Name, float X, float Y, float Z)> Special)
{
    /// <summary>The sheath's throat (D184; RW fix 9): where a holstered item's sheath seats, at standoff 0, on the worn
    /// strap's <c>point.holster.&lt;point&gt;</c> (WE5 seats the item by it; I0 wires the strap). Null on a chassis
    /// with no <c>sheath</c> slot (pole, limbed, board), and on a hafted head that hangs through the frog's loop.</summary>
    public HeldFrame? SheathThroat { get; init; }

    /// <summary>The enarmes' seat (spec 5.14.2; RW fix 9): where the shield's enarmes piece wraps the forearm's outermost
    /// present surface (I0). Null on every chassis but the board.</summary>
    public HeldFrame? Enarmes { get; init; }
}

/// <summary>
/// One SEPARATE piece of a held item (RW fix 8): the <see cref="HeldGrammar.PieceSheath"/> (a scabbard or edge cover,
/// shown only while the item is holstered, D184) or the <see cref="HeldGrammar.PieceEnarmes"/> (the buckler's arm straps,
/// keyed by the forearm's <c>t_out</c> step, spec 5.14.2). Not inside the item's own mesh, because <see cref="HeldLook"/>'s
/// mesh text leaves the hand out on purpose (one cached mesh whatever hand holds it): a sheath in the item's mesh would
/// either always show or split the cache by hand. Each piece is cached under its own <see cref="HeldLook.PieceKey"/>.
/// </summary>
/// <param name="Name">The slot word of a piece row (<see cref="WeaponPartsConfig.PieceOf"/>, request H4-1), never
/// <see cref="HeldGrammar.PieceItem"/> (the item's own parts are <see cref="HeldSpec.Parts"/>).</param>
/// <param name="Parts">The piece's placed parts, ids as <see cref="HeldGrammar.PartId"/>, seated through the same
/// interfaces; its overlap graph joins the item's explicitly (T63's item-and-sheath half, WE2a).</param>
/// <param name="Calls">The piece's bound modules (its locket and chape: the shared <c>fitting.end</c> kit), resolved as
/// <see cref="HeldSpec.Calls"/> are.</param>
public sealed record HeldPiece(string Name, IReadOnlyList<HeldPart> Parts, IReadOnlyList<DetailCall> Calls)
{
    /// <summary>When the piece is drawn (its row's <see cref="HeldPieceRow.Show"/>: <c>holster</c>, <c>hand</c> or
    /// <c>always</c>), for WE5's HeldItemNode. The composer always writes it from the row. It is not in the canonical
    /// text: it says WHEN the mesh shows, never what the mesh is, so it splits no cache key.</summary>
    public string Show { get; init; } = "";
}

/// <summary>
/// A composed held item (spec 3.9.5): its key, its placed parts in mount order, its INK records, its anchors, the
/// seed-free structure key (spec 4.9.3), the canonical text (the held recipe's hash input) and its notices.
/// </summary>
public sealed record HeldSpec(HeldKey Key, IReadOnlyList<HeldPart> Parts, IReadOnlyList<HeldInk> Ink, HeldAnchors Anchors,
                              string StructureKey, string CanonicalText, IReadOnlyList<string> Notices)
{
    /// <summary>
    /// The shared detail modules the composition bound (spec 3.9.5's "bind shared modules" stage), resolved at the
    /// item's tier into the Foundation's <see cref="DetailCall"/> (children included): the chassis's <c>details</c>,
    /// the kinds' own bindings, the trait module rows and the ornament; a kit placement arrives as the kit's own calls,
    /// resolved too, and every drawn style value of a binding is already written into its <see cref="DetailCall.Params"/>,
    /// so the builder never draws (RW, W1's conditions). WE0's addition to the spec's positional record (API.md
    /// departure W1, accepted by RW): Compose is Core and cannot run the engine-free DetailBuilder, so the calls ride the
    /// spec to HeldBuilder. Every <see cref="DetailCall.HostId"/> here is a KIND INSTANCE id
    /// (<see cref="HeldGrammar.KindInstanceId"/>, RW fix 13): the kind is the publisher (a mirrored quillon pair is two
    /// parts and publishes <c>point.quillon.L/R</c> together), so HeldBuilder builds ONE anchor field per kind instance
    /// over its parts and hands it to <c>DetailBuilder.Build</c>, and SurfaceChart's AssetId is the same id. Init-only,
    /// default empty, so the spec's positional shape is unchanged. The separate pieces' calls are in
    /// <see cref="Pieces"/>, never mixed in here.
    /// </summary>
    public IReadOnlyList<DetailCall> Calls { get; init; } = [];

    /// <summary>The item's separate pieces (RW fix 8): its sheath when its chassis has a <c>sheath</c> slot and its class
    /// a sheath kind, a board's enarmes; empty otherwise. Built and cached apart from the item
    /// (<c>HeldBuilder.BuildPiece</c>, <see cref="HeldLook.PieceKey"/>); shown by WE5's HeldItemNode (the sheath only
    /// when the hand is <c>holster</c>). Init-only, default empty.</summary>
    public IReadOnlyList<HeldPiece> Pieces { get; init; } = [];

    /// <summary>
    /// The sign word's <see cref="ShapeProfile"/> (RW fix 11; D136, D185): the profile <see cref="VisualRows.ShapeFor"/>
    /// gives for <see cref="HeldKey.Sign"/> (for <see cref="HeldGrammar.MissSign"/>, the <c>signs.missStamp</c> word's),
    /// null for "" (no sign). Compose writes its numbers into <see cref="CanonicalText"/>, so the profile reaches the
    /// recipe hash, the disk cache's file name and every mesh key BY CONSTRUCTION: <c>visual-rows.json</c> is not in
    /// <c>PeopleCacheKey</c>'s registry, and an emitter that read the profile at build time would serve a stale staff
    /// focus from the disk cache after a profile edit. The <c>sign</c> kind's emitter (WE2b) reads this, never the
    /// rows. Init-only, default null.
    /// </summary>
    public ShapeProfile? SignProfile { get; init; }

    /// <summary>
    /// What the composition decided, slot by slot, in the order the sentence prints it (inner to outer by layer, then
    /// mount order; RW fix 20): each placed slot's kind, rung, layer, seat and the shared numbers it read, and the module
    /// calls it owns, followed by the ornament, the sign and the finish. WE1's init-only addition: the sentence (D150) is
    /// a pure function of the spec, and these are the facts it prints that the parts' JSON no longer shows (the factors a
    /// length is the product of, the rows a section was read from). Every one is also implied by the canonical text, so
    /// they add no key of their own.
    /// </summary>
    public IReadOnlyList<HeldSlotFacts> Slots { get; init; } = [];

    /// <summary>The trait lines (spec 4.9.3; RW fix 27): <c>trait &lt;tag&gt; lost &lt;slot&gt; to &lt;winner&gt;</c>,
    /// <c>trait &lt;tag&gt; has no slot &lt;slot&gt;</c>, and the signature candidates a trait displaced (D139), in the
    /// order they were decided; and, first, the muted clamp's line when a villager's key asked for T4
    /// (<see cref="HeldGrammar.MutedLine"/>, C6).</summary>
    public IReadOnlyList<string> TraitLines { get; init; } = [];
}

/// <summary>
/// One line of the sentence (spec 3.9.5, D150): a placed slot (<see cref="Slot"/> and <see cref="Kind"/> at
/// <see cref="Rung"/>, in <see cref="Layer"/>, mounted <see cref="Mount"/>, with the numbers it read in
/// <see cref="Facts"/>) and the module calls it owns (<see cref="Modules"/>, one text each). The ornament, the sign and
/// the finish are lines of their own with <see cref="Kind"/> "" and the stage in <see cref="Layer"/>.
/// </summary>
public sealed record HeldSlotFacts(string Slot, string Kind, int Rung, string Layer, string Mount,
                                   IReadOnlyList<string> Facts, IReadOnlyList<string> Modules);

// ---- the chassis block of weapon-models.json v2 (spec 3.9.12.1; D132, D148) ------------------------------------
//
// These are the records WE1's WeaponModelsCatalog parse fills from each row of the "chassis" block (WE0 cannot edit
// WeaponModelsCatalog.cs: it is WE1's, behind HeldPath). They live here because they are the grammar's own shape: a
// chassis IS stations + slots + a mount order + layers + regions + a default ladder + default module bindings.

/// <summary>A region on a placed part (spec 3.9.7.1, 3.9.9.2): a part, optionally a face (<c>flat</c>), and an s span
/// in the part's own coordinates. The hum, the glyph display, the edge span, the ornament's band and field.</summary>
public sealed record HeldRegion(string Part, string? Face, double S0, double S1);

/// <summary>The cartouche (spec 3.9.9.1): where the sign is stamped, and its radius in tiles (a class may override the
/// radius, the dagger's 0.012; spec 3.9.12.2).</summary>
public sealed record HeldCartouche(string Part, string? Face, double S0, double S1, double R);

/// <summary>The ornament's three homes (spec 3.9.9.2): the border (an edge selector), then a band, then a field. The
/// shared <c>ornament</c> tier rung (none, border, band, field) says how many of them a tier draws (each tier keeps the
/// last tier's: border, then border and band, then all three).</summary>
public sealed record HeldOrnament(string Border, HeldRegion? Band, HeldRegion? Field)
{
    /// <summary>The border's motif (one of the 12, spec 3.7.6) and its ink role. WE1's additions, init-only: what the
    /// sentence prints as <c>engrave(border, line, ink.mid)</c>, as data of the chassis, never a literal in the composer.
    /// The border's INSET and the ornament's PERIOD are not here (WE1-fix, T54: one key per fact): they are the shared
    /// <c>engrave</c> row's <c>params.held</c> (inset 0.004, period), the one row armor's engraving reads too.</summary>
    public string BorderMotif { get; init; } = "line";
    public string BorderRole { get; init; } = "ink.mid";
    /// <summary>The band's motifs, one drawn by style (spec 3.9.7.2: <c>rope</c> or <c>runningScroll</c>), and its role.</summary>
    public IReadOnlyList<string> BandMotifs { get; init; } = [];
    public string BandRole { get; init; } = "";
    /// <summary>The field's motifs (one drawn by style) and its role.</summary>
    public IReadOnlyList<string> FieldMotifs { get; init; } = [];
    public string FieldRole { get; init; } = "";
}

/// <summary>
/// A style parameter's declared range (D140; RW fix 6), in exactly ONE of three forms, as the JSON writes it:
/// <c>[min, max]</c> (<see cref="Min"/> and <see cref="Max"/>: quillon droop 0-10), <c>{ "of": [8, 10] }</c>
/// (<see cref="Of"/>: a CHOICE, pommel facets 8 or 10, finial curl handedness -1 or 1; a range [8, 10] would draw 9
/// facets) or <c>{ "rel": 0.08 }</c> (<see cref="Rel"/>: a factor 1 +- rel on the part's own value, wrap pitch +-8%).
/// WE1's parser refuses any other shape.
///
/// THE DRAW (D140 amended, RW fix 6): each parameter draws from its OWN key,
/// <c>"{class}:{form}:{tier}:{style}:{slot}:{param}"</c>, through <see cref="LookHash"/>, so the value of one parameter
/// never depends on how many others the kind declares or the order a dictionary lists them in (T62), and a designer who
/// adds a parameter re-rolls nothing that already shipped ("scale to infinity").
/// </summary>
public sealed record HeldStyleRange(double? Min, double? Max, IReadOnlyList<double>? Of, double? Rel);

/// <summary>A placement of a shared trim kit (spec 3.9.12.1 <c>{ "kit", "at", "from" }</c>; RW fix 7): the kit's id (a
/// <see cref="GearDetailsConfig.TrimKits"/> row owned <c>shared</c>, WE1's lint), the anchor it is placed on, and the
/// first tier it applies at. The kit's own calls carry the rest.</summary>
public sealed record HeldKitPlacement(string Kit, string At, int From);

/// <summary>
/// ONE binding record for every shared-module use on a held item (RW fix 7): a chassis's default <c>details</c> and a
/// kind's own bindings (a ricasso's roll frame, a rim's rivet echo, the socket's collars, the sheath's locket and chape)
/// alike. EXACTLY ONE of <see cref="Call"/> (a <see cref="ModuleCall"/>, which carries its own <c>at</c> and
/// <c>from</c>) or <see cref="Kit"/> (a trim-kit placement); WE1's lint refuses both or neither. One home per fact: the
/// first draft's ChassisDetail kept <c>at</c> and <c>from</c> beside a call that already held them, two homes that could
/// disagree. There is no <c>until</c>: a module that changes form changes by a variant rung inside its own call, so
/// T(t+1)'s kit always contains T(t)'s (T96, the held prefix law).
/// </summary>
public sealed record HeldBinding(ModuleCall? Call, HeldKitPlacement? Kit)
{
    /// <summary>The binding's module-level style parameters (wrap pitch, engraving phase, finial curl; RW fix 6), drawn
    /// the way a kind's are (<see cref="HeldStyleRange"/>, one key per parameter; WE1 writes the binding's place into
    /// that key) and written into the resolved <see cref="DetailCall.Params"/> by Compose, so the builder never draws.
    /// Init-only, default empty.</summary>
    public IReadOnlyDictionary<string, HeldStyleRange> Style { get; init; } = new Dictionary<string, HeldStyleRange>();
}

/// <summary>Where first-person V detail is spent (spec 5.14.4): the anchors shown at rest and in the swing, and the
/// hidden ones (a <c>hide</c> face gets LOD0's detail at V).</summary>
public sealed record HeldFirstPerson(IReadOnlyList<string> Show, IReadOnlyList<string> Hide);

/// <summary>
/// The business end of a chassis (spec 3.9.10.1, 3.9.0 item 4; RW fix 5): what the form factor and the shared length row
/// scale. The boxes of <see cref="Slots"/> have their L multiplied; every part beyond <see cref="FromStation"/> translates
/// with them; the grip and the fittings never scale (WE1's lint: the grip slot and every <c>fittings</c>-layer slot are
/// never listed). Declared per chassis so the rule is data (D132), never a per-chassis branch in C#: bladed the blank and
/// its point from <c>root</c>; hafted and pole the haft beyond the main grip and the head; limbed the limb span.
/// </summary>
public sealed record HeldBusinessEnd(string FromStation, IReadOnlyList<string> Slots);

/// <summary>The bounds of a per-word override of the pole chassis's generic <c>sign</c> focus kind (D185; RW fix 17):
/// <c>depth</c> 0.5-1.5, <c>elong</c> 0.8-1.6, <c>inner</c> 0-0.6, at most <see cref="MaxPerWord"/> (3) overrides per
/// word. One home: <see cref="HeldSignOverride"/> rows are linted against these, as a class override is.</summary>
public sealed record HeldSignBounds((double Min, double Max) Depth, (double Min, double Max) Elong,
                                    (double Min, double Max) Inner, int MaxPerWord);

/// <summary>
/// One chassis (spec 3.9.7.1, 3.9.12.1): a DATA row (D132). Its stations along +X, its slots, the order parts mount in
/// (each part's interface consumes an anchor a part mounted before it publishes, so the overlap graph is built from the
/// root), each slot's layer, its regions (null where the chassis has none: a board does not hum), its cartouche
/// (required: every chassis has one, RW fix 23), its default ladder (slot to the kind word at T1-T4, with
/// <see cref="HeldGrammar.SignatureRung"/> and <see cref="HeldGrammar.NoKind"/>), its default bindings and its
/// first-person split. Compose iterates <see cref="Slots"/> and <see cref="MountOrder"/> (lists, file order) and the
/// dictionaries only by ordinally sorted keys (T62; RW fix 21).
/// </summary>
public sealed record ChassisRow(string Id, IReadOnlyList<string> Stations, IReadOnlyList<string> Slots,
                                IReadOnlyList<string> MountOrder, IReadOnlyDictionary<string, string> LayerOfSlot,
                                HeldRegion? Hum, HeldRegion? Display, HeldCartouche Cartouche, HeldOrnament? Ornament,
                                HeldRegion? Edge, IReadOnlyDictionary<string, IReadOnlyList<string>> Ladder,
                                IReadOnlyList<HeldBinding> Details, HeldFirstPerson FirstPerson)
{
    /// <summary>What the form factor and the length row scale (RW fix 5). Null only on a chassis whose length never
    /// scales (every form factor 1.00 and no length row read); WE1 makes a null on any other chassis a load
    /// error.</summary>
    public HeldBusinessEnd? BusinessEnd { get; init; }

    /// <summary>The bounds of the per-word <c>sign</c> overrides (D185; RW fix 17): the pole chassis's; null on every
    /// chassis with no <c>sign</c> kind (a <c>signs</c> row in such a chassis's file is a load error, WE1).</summary>
    public HeldSignBounds? SignBounds { get; init; }

    /// <summary>The parent chassis of a SUB-chassis (RW fix 10; D147): the arrow is a pole-shaped row with its own
    /// stations, slots and ladder whose rows live in its parent's file (<c>weapon-parts-limbed.json</c>, WE3d), so the
    /// five files keep five owners. Null for the five top-level chassis.</summary>
    public string? SubOf { get; init; }

    /// <summary>
    /// Where the ROOT kind (the first slot of <see cref="MountOrder"/>: the grip, the haft, the riser, the board) is
    /// placed (WE1; JSON <c>"root": { "anchor": "point.hilt", "x": "hand" }</c>): its anchor <see cref="HeldRoot.Anchor"/>
    /// goes to x = <see cref="HeldRoot.X"/> tiles on the item axis, or, with <see cref="HeldRoot.AtHand"/>, to D141's
    /// half fist and margin above the main fist (hand.width / 2 + hand.margin). Every other kind is seated by its own
    /// interface on an anchor a kind mounted before it published, so this is the one place the overlap graph meets the
    /// item frame. Required on every row (a chassis with no root has no frame).
    /// </summary>
    public HeldRoot Root { get; init; } = new("point.main", false, 0);

    /// <summary>The anchors of this chassis the ENGINE reads by name (RV4R2-59; JSON <c>"special"</c>), written with their
    /// kind (<c>point.nock.U</c>); <see cref="HeldAnchors.Special"/> carries their positions. Empty on most chassis.</summary>
    public IReadOnlyList<string> Special { get; init; } = [];
}

/// <summary>The root kind's placement (<see cref="ChassisRow.Root"/>): an anchor of the root kind and where on the item
/// axis it goes, in tiles, or (<see cref="AtHand"/>) a half fist and the margin above the main fist (D141).</summary>
public sealed record HeldRoot(string Anchor, bool AtHand, double X);

/// <summary>The V level's recipe switches (spec 3.9.12.1 <c>cellsV</c>; D144, D175): the cell in tiles, the ring cap,
/// the blade-ring snap and the crease angle. HeldBuilder sets them on the one-level V recipe (F2c's switches).</summary>
public sealed record HeldCellsV(double Cell, int RingMax, int RingSnap, double CreaseDeg);

/// <summary>The hand (spec 3.9.12.1 <c>hand</c>; D141): the fist's width and margin along the grip, which size grip
/// span two (the grip zone ends at -(spacing + width / 2 + margin)).</summary>
public sealed record HeldHand(double Width, double Margin);

/// <summary>
/// The held grammar (spec 3.9.5, 4.9): the composer, the grip law and the grammar's closed words. Partial: the sentence
/// lives in <c>HeldSentence.cs</c> (spec 3.9.5: "the sentence in Held/HeldSentence.cs").
/// </summary>
public static partial class HeldGrammar
{
    // ---- layers (spec 3.9.0 item 3) ----------------------------------------------------------------------------

    /// <summary>
    /// The held layers, inner to outer (spec 3.9.0 item 3): core (blank, haft, limbs, board), fittings (guard, pommel,
    /// socket, head, rim, boss, riser), bindings (wraps, cords, enarmes, servings, rivets), surface (fullers, bevels,
    /// engraving, the sign), finish, and flair (players only). Each layer consumes the anchors of the layers under it,
    /// and the lower ones show through the gaps of the upper (leather between a wire wrap's turns, wood between langets):
    /// the held form of the owner's "mail under plate, visible through the gaps".
    /// </summary>
    public static readonly IReadOnlyList<string> Layers = ["core", "fittings", "bindings", "surface", "finish", "flair"];

    /// <summary>The layers a SLOT can live in (a chassis's <c>layers</c> block, spec 3.9.12.1). Finish and flair are
    /// stages applied over every placed part, never a slot's home, so a slot named under them is a load error.</summary>
    public static readonly IReadOnlyList<string> SlotLayers = ["core", "fittings", "bindings", "surface"];

    // ---- pieces (RW fix 8; D184, spec 5.14.2) ------------------------------------------------------------------

    /// <summary>The item itself: <see cref="HeldSpec.Parts"/>, keyed by <see cref="HeldLook.MeshKey"/>.</summary>
    public const string PieceItem = "item";
    /// <summary>The sheath (a <c>scabbard</c> or an <c>edgeCover</c>, D184): shown only while the item is holstered.</summary>
    public const string PieceSheath = "sheath";
    /// <summary>The buckler's enarmes (spec 5.14.2): wraps the forearm's outermost present surface, keyed by its step.</summary>
    public const string PieceEnarmes = "enarmes";

    /// <summary>
    /// The piece words before request H4-1 (RW fix 8): the item and its two separate pieces. A sheath inside the item's
    /// mesh would either always show or split the cache by hand (<see cref="HeldLook.MeshText"/> leaves the hand out on
    /// purpose), so each separate piece has its own mesh and its own key, <see cref="HeldLook.PieceKey"/>. THE COMPOSER
    /// NO LONGER READS THIS LIST: which slots are pieces, and when each shows, are rows
    /// (<see cref="WeaponPartsConfig.PieceOf"/>; <see cref="WeaponPartsConfig.LegacyPieces"/> is this list's two pieces
    /// as rows), so a quiver or a spear's head sheath is data. It stays for <see cref="HeldLook.PieceKey"/>'s guard,
    /// which cannot see the catalog (request H4-8 moves that guard onto the rows).
    /// </summary>
    public static readonly IReadOnlyList<string> Pieces = [PieceItem, PieceSheath, PieceEnarmes];

    // ---- grip span (spec 3.9.4, 4.9.1; D141) -------------------------------------------------------------------

    /// <summary>One fist on the grip.</summary>
    public const string GripSpanOne = "one";
    /// <summary>Room for the second fist: the grip zone runs to -(spacing + hand.width / 2 + hand.margin).</summary>
    public const string GripSpanTwo = "two";
    /// <summary>The grip spans, in the spec's order.</summary>
    public static readonly IReadOnlyList<string> GripSpans = [GripSpanOne, GripSpanTwo];

    /// <summary>The hand tags an item may carry (<c>handType</c>, spec 4.9.1): the words <see cref="GripSpanOf"/>
    /// reads. A tag outside them reads as one fist there, and WE1's look path prints ONE notice naming the item and the
    /// tag (RW fix 22), so a typo in an item can never silently shorten a two-hand grip.</summary>
    public static readonly IReadOnlyList<string> HandTags = ["1H", "2H", "versatile", "default"];

    /// <summary>
    /// The grip span law (spec 3.9.4, 4.9.1): <see cref="GripSpanTwo"/> when the item's hand tag is <c>2H</c> or
    /// <c>versatile</c>, or <c>default</c> on a class whose <c>hands</c> is 2; else <see cref="GripSpanOne"/>.
    /// A property of the ITEM, never of the off hand: unlike <c>WeaponModelLook.GripOf</c>, it does not read whether the
    /// off hand is empty, because the grip is BUILT long enough for the second fist (a versatile sword's 0.21 grip) and a
    /// mesh cannot change length when a shield is picked up. So it is in the mesh key and the off fist always lands on a
    /// grip (T74). A tag outside <see cref="HandTags"/> is the look path's notice (RW fix 22), not this law's.
    /// </summary>
    public static string GripSpanOf(string handType, int classHands)
        => handType is "2H" or "versatile" || (handType == "default" && classHands == 2) ? GripSpanTwo : GripSpanOne;

    // ---- the distance read (spec 3.9.11.4; O36) ----------------------------------------------------------------

    /// <summary>
    /// A class's <c>distance</c> word: how its power bracket reads at game14. <c>outline</c> classes carry it in the
    /// dominant mass's outline (T71 gated); <c>thin</c> classes cannot without mass, so their in-play read of power is the
    /// swing's tier amplitude and their bracket row is a flag (O36).
    /// </summary>
    public static readonly IReadOnlyList<string> Distances = ["thin", "outline"];

    // ---- the ladder's reserved words (spec 3.9.12.1) -----------------------------------------------------------

    /// <summary>A ladder cell that takes the winning signature candidate's part in this slot (D139; RW fixes 1, 2). A
    /// <c>@signature</c> cell whose slot the winning candidate does not touch takes the slot's T3 kind, so every anchor
    /// carries up a rung (T96): sword_2h's winner is a blank kind, and its T4 guard is its T3 guard.</summary>
    public const string SignatureRung = "@signature";

    /// <summary>The ornament rung's empty word (tiers.ornament): no zone at that tier.</summary>
    public const string NoOrnament = "none";

    /// <summary>The ornament zones a chassis's ornament block can carry (its border selector, its band and field
    /// regions): what an ornament rung word names (H3: the zones drawn at a tier are the rung's words, rows).</summary>
    public static readonly IReadOnlyList<string> OrnamentZones = ["border", "band", "field"];
    /// <summary>A ladder cell or form kind that places nothing in that slot at that tier (the T1 fuller, the T1
    /// ricasso). An absence by design, never a miss.</summary>
    public const string NoKind = "none";

    // ---- the sign (spec 3.9.9.1; D136) -------------------------------------------------------------------------

    /// <summary>The sign of the MISS row: drawn as the marked stamp (weapon-models.json <c>signs.missStamp</c>) with one
    /// notice. "" is a different thing: an empty look (no damage tags, the buckler), which draws no sign, silently.</summary>
    public const string MissSign = "miss";

    // ---- traits (spec 3.9.10.2; D139) --------------------------------------------------------------------------

    /// <summary>The three typed forms of a trait row, one slot each (D139). A tag owns at most two rows and never a
    /// rung (T77): the tier sets the slot's rung, so a T2 armor-breaker has a plain beak and a T4 one a fluted one.</summary>
    public enum TraitRowForm
    {
        /// <summary><c>{ slot, kind }</c>, with <c>mode: floor</c> allowed (the later of the ladder's kind and this).</summary>
        Kind,
        /// <summary><c>{ slot, module, at }</c>: a shared or <c>w.</c> module call bound in that slot.</summary>
        Module,
        /// <summary><c>{ slot, scale }</c>: a factor on the slot's box (the <c>fast</c> dagger's W x 0.88).</summary>
        Scale,
    }

    /// <summary>The one mode word a <see cref="TraitRowForm.Kind"/> row may carry: the slot takes whichever of the
    /// ladder's kind at the tier and the row's kind comes LATER in the ladder (spec 3.9.10.2, <c>fast</c>'s fuller).</summary>
    public const string FloorMode = "floor";

    /// <summary>
    /// The traits of an item (spec 4.9.1): its tags that have a row in its chassis's <c>traits</c>, sorted ordinally and
    /// comma-joined; "" when none. Every other tag is gameplay-only and draws nothing, silently (D139), so it can never
    /// reach a key. Presets carry no item and so pass no tags.
    /// </summary>
    public static string TraitsOf(IEnumerable<string> itemTags, IReadOnlyCollection<string> chassisTraitTags)
        => string.Join(",", itemTags.Where(chassisTraitTags.Contains).Distinct(StringComparer.Ordinal)
                                    .OrderBy(t => t, StringComparer.Ordinal));

    // ---- interfaces and scaling (spec 3.9.6, 3.9.12.3) ---------------------------------------------------------

    /// <summary>
    /// The units a kind's <c>seat</c> may be written in (spec 3.9.6), besides a bare number in tiles (<c>0.004</c>, the
    /// tang shoulder): <c>R</c> a fraction of the part's own radius (<c>"0.2R"</c>, a pommel over the grip's end),
    /// <c>D</c> of its depth (a boss 0.3 of its depth into the face) and <c>L</c> of its length (a spear point's socket
    /// overlapping by 0.6 of its length). The seat is the overlap INTO the consumed anchor's host, so T63 can require
    /// each seat point at or below -0.0005 tiles in the host's own signed distance.
    /// </summary>
    public static readonly IReadOnlyList<string> SeatUnits = ["R", "D", "L"];

    /// <summary>A parsed seat: a value in tiles (<see cref="Unit"/> null) or a fraction of the part's radius, depth or
    /// length (<see cref="SeatUnits"/>).</summary>
    public sealed record HeldSeat(double Value, string? Unit);

    /// <summary>
    /// The slot box's three axes (spec 3.9.12.3): a kind's numbers are fractions of its slot's box, x of L, y of T, z of
    /// W. A scalar size is a fraction of min(T, W); a centreline scales isotropically by L. This is the whole of the
    /// geometry the composer adds: an affine place-and-scale, mirror, even-step echo, seat by interface, and the point
    /// law; everything else is CBS part data the body system already parses.
    /// </summary>
    public static readonly IReadOnlyList<string> BoxAxes = ["L", "T", "W"];

    /// <summary>The prefix of a style parameter inside a kind's part (<c>"$droop"</c>), drawn inside the kind's declared
    /// <c>style</c> range by the style index (D140; <see cref="HeldStyleRange"/>).</summary>
    public const char StyleToken = '$';

    /// <summary>The key of a part kind in a chassis's <c>kinds</c> block (spec 3.9.12.2): <c>&lt;slot&gt;.&lt;kind&gt;</c>
    /// (<c>guard.quillons</c>, <c>pommel.sphere</c>). A slot name never holds a '.', so the first '.' splits it back.</summary>
    public static string KindKey(string slot, string kind) => $"{slot}.{kind}";

    /// <summary>
    /// A placed KIND INSTANCE's id (RW fix 13): <c>&lt;slot&gt;.&lt;kind&gt;.r&lt;rung&gt;</c>, the part id without its
    /// <c>.n</c>. The kind is the publisher of anchors (spec 3.9.6): a mirrored quillon pair is two parts and publishes
    /// <c>point.quillon.L/R</c> together, so HeldBuilder builds one anchor field per kind instance over its parts, every
    /// <see cref="DetailCall.HostId"/> in <see cref="HeldSpec.Calls"/> is one of these, and SurfaceChart's AssetId is the
    /// same id. <see cref="PartId"/> is this id, a '.' and n.
    /// </summary>
    public static string KindInstanceId(string slot, string kind, int rung)
        => string.Create(CultureInfo.InvariantCulture, $"{slot}.{kind}.r{rung}");

    /// <summary>
    /// A placed part's stable id (spec 3.9.5): <c>&lt;slot&gt;.&lt;kind&gt;.r&lt;rung&gt;.&lt;n&gt;</c>, n counting the
    /// kind's own parts (a mirrored quillon pair is n 0 and 1). Stable across styles, so a style never renames a part and
    /// the sentence, the dumps and the tests address a part by its place in the grammar. It is
    /// <see cref="KindInstanceId"/> + "." + n.
    /// </summary>
    public static string PartId(string slot, string kind, int rung, int n)
        => string.Create(CultureInfo.InvariantCulture, $"{KindInstanceId(slot, kind, rung)}.{n}");

    // ---- the key law (RW fix 19) -------------------------------------------------------------------------------

    /// <summary>
    /// THE one law from a composed <see cref="HeldLook"/> to the <see cref="HeldKey"/> Compose reads (RW fix 19), so WE1,
    /// WE5, WE6 and the probe never map Step to Tier or Variant to Style each in its own way: Family, Form, GripSpan,
    /// Traits, Sign and Material as they are, Tier = Step, Style = Variant, Muted = <paramref name="muted"/>.
    ///
    /// The mesh key is a function of exactly this key on the grammar path: two composed looks of one grammar version
    /// have equal <see cref="HeldLook.MeshText"/> exactly when their keys are equal (<c>HeldScaffoldLawTests</c> pins
    /// both directions), so the cache can never serve one composition for another. A legacy look
    /// (<see cref="HeldLook.Grammar"/> 0) has no key, and a composed look with a <see cref="HeldLook.Focus"/> is a
    /// contradiction (spec 4.9.1: the focus is the sign at the staff's tip, so Focus is "" on the grammar path): both
    /// throw, never a plausible key (D21).
    /// </summary>
    public static HeldKey KeyOf(HeldLook look, bool muted)
    {
        ArgumentNullException.ThrowIfNull(look);
        if (look.Grammar <= 0)
            throw new ArgumentException($"a legacy held look (Grammar {look.Grammar}) has no HeldKey: only a composed look does", nameof(look));
        if (look.Focus.Length > 0)
            throw new ArgumentException($"a composed held look carries Focus '{look.Focus}': the grammar path's focus is its sign (spec 4.9.1)", nameof(look));
        return new HeldKey(look.Family, look.Form, look.GripSpan, look.Step, look.Traits, look.Sign, look.Material,
                           look.Variant, muted);
    }

    // ---- the INK axes (RW fix 18) ------------------------------------------------------------------------------

    /// <summary>
    /// One <see cref="HeldInk"/> as the Foundation's <see cref="InkRegion"/> on its part's chart (RW fix 18), the ONE
    /// conversion: HeldInk.S (along) becomes InkRegion.V x <paramref name="partLength"/>, HeldInk.V (around) becomes
    /// InkRegion.U x <paramref name="wrap"/> (the part's <c>SurfaceChart.WrapOf</c>), or x <paramref name="partLength"/> on an
    /// open part (wrap 0), exactly as SurfaceChart charts a vertex (v = s x length; u = theta / 2pi x wrap, or the open
    /// fraction x length); the record carries the wrap so a band across theta 0 draws on both sides of the seam (JF-2).
    /// Kind, pattern, role, period, contrast and inset pass through. Pure.
    /// </summary>
    public static InkRegion ToInkRegion(HeldInk ink, double partLength, double wrap)
    {
        ArgumentNullException.ThrowIfNull(ink);
        var around = wrap > 0 ? wrap : partLength;
        return new InkRegion((float)(ink.V0 * around), (float)(ink.V1 * around), (float)(ink.S0 * partLength),
                             (float)(ink.S1 * partLength), ink.Kind, ink.PatternOrMotif, ink.Role, ink.Period, ink.Contrast,
                             ink.Inset) { Wrap = wrap > 0 ? (float)wrap : 0f };
    }

    // ---- the villagers' tiers (spec 2.1's Tier row, 3.7.9.2 C6; WE1-fix) ----------------------------------------

    /// <summary>
    /// The highest tier a MUTED (villager's) item is drawn at (C6: villagers use steps 1-3, never a T4 signature and never
    /// <c>ink.bright</c>). A muted key above it composes as this tier (its rungs, length, sharpness, finish and ornament)
    /// and prints <see cref="MutedLine"/>; the key itself is kept, so the look and its canonical header still say what
    /// was asked. A villager carrying a T4 item is a legal state (a guard handed a fine sword), so this is a law of the
    /// drawing, never a refusal.
    /// </summary>
    public const int MutedMaxTier = 3;

    /// <summary>The sentence line of the muted clamp: <c>muted T4 drawn at T3 (C6)</c>.</summary>
    public static string MutedLine(int asked) => string.Create(CultureInfo.InvariantCulture, $"muted T{asked} drawn at T{MutedMaxTier} (C6)");

    // ---- the composer (spec 3.9.5; WE1) ------------------------------------------------------------------------

    /// <summary>
    /// Composes a held item (spec 3.9.5), evaluated left to right like MVT 16.3: chassis, stations (class, form, grip
    /// span, tier length), slots, rungs (tier), styles (declared ranges, one key per parameter), parts placed in mount
    /// order, seated through their interfaces, the point law, the covering kinds (the over law: the scabbard derived from
    /// the placed blank), anchors derived, shared modules bound (rung-gated, depth per level), the sign, the ornament, the
    /// finish, the canonical text. Pure: the same key, catalog, library, rows and palette give the same bytes on any
    /// thread. A kind, module or sign word with no row draws the marked placeholder (D21) and one notice, and so does a
    /// material with no palette or byMaterial row, a shading class with no finish row and an engrave row with no held
    /// inset or period; a selector that binds no published anchor is a load error caught at load, never here.
    ///
    /// MUTED (C6; WE1-fix): a villager's key draws at most <see cref="MutedMaxTier"/> (no T4 signature, no T4 rungs) and
    /// never an <c>ink.bright</c> call: every resolved call whose role is a player-only ink role
    /// (<see cref="GearGrammar.PlayerOnlyInkRoles"/>; its params' role, else its variant row's, else its module row's) is
    /// dropped with its children as it is bound, kit calls included, so no muted composition carries one into its calls,
    /// its structure key or its canonical text.
    ///
    /// THE SLOT'S KIND AT A TIER (RW fix 2; one law, in this order, which T96 reads):
    /// 1. a trait row <c>{slot, kind}</c> without <c>mode</c>, or a trait <c>{slot, module}</c>, CLAIMS its slot (the
    ///    trait rows in file order; a loser prints <see cref="LostTraitLine"/>); a kind row's kind (or, for a module
    ///    row, the kind steps 3-4 give) is the slot's kind at every tier;
    /// 2. else, at T4, if the winning signature candidate (the first whose slots no trait claimed: a trait that claims
    ///    ANY slot of a candidate passes the signature to the next, D139) has a part in this slot, that part;
    /// 3. else the base is the class's departure cell at the tier, or the chassis ladder's cell; a
    ///    <see cref="SignatureRung"/> cell whose slot the winner does not touch takes the slot's T3 kind;
    /// 4. the form's kind and any <see cref="FloorMode"/> trait kind are FLOORS over the base: the later of them in the
    ///    slot's ladder wins; a form kind absent from the slot's ladder (blank <c>leaf</c>, limbs <c>reflex</c>) replaces
    ///    the base at every tier; a floor trait kind absent from the ladder is a load error;
    /// 5. <c>{slot, scale}</c> rows never claim a slot.
    /// A form "from T1" (maul <c>face crowned</c>, pike <c>point lanceolate</c>) is therefore a floor, never a freeze: the
    /// ladder's later kinds still arrive.
    ///
    /// ITERATION (T62; RW fix 21): <see cref="ChassisRow.Slots"/> and <see cref="ChassisRow.MountOrder"/> in file order,
    /// signature candidates in order, every dictionary by ordinally sorted keys; never a dictionary's enumeration order.
    /// A class's <c>length</c> (<see cref="HeldClassRow.Length"/>) is a T6 target and is never read here (RW fix 25).
    /// </summary>
    /// <param name="weapons">The catalog, with WE1's v2 members (the chassis block, the cells, the signs and the
    /// <c>weapon-parts-*.json</c> rows as a <see cref="WeaponPartsConfig"/>).</param>
    /// <param name="details">The shared detail library (spec 3.7.10): the module rows, trim kits, tier and finish rows.</param>
    /// <param name="rows">The visual rows (RW fix 11): the sign word's <see cref="ShapeProfile"/> becomes
    /// <see cref="HeldSpec.SignProfile"/> and enters the canonical text. An amendment of spec 3.9.5's signature.</param>
    /// <param name="palette">The material palette (WE1-fix; a second amendment of the signature): the item material's
    /// SHADING CLASS (<c>MaterialSwatch.Mat</c>: metal, vinyl, matte, gloss, crystal) is the key of its finish row (D142,
    /// <see cref="FinishRow.For(string, int, GearDetailsConfig, string?)"/>), and only the palette knows it. WE1's first
    /// pass keyed the finish by the byMaterial FAMILY, which coincides for metals and silently found no row for a wooden
    /// haft or a leather grip (family <c>wood</c>, class <c>matte</c>).</param>
    public static HeldSpec Compose(HeldKey key, WeaponModelsCatalog weapons, GearDetailsConfig details, VisualRows rows,
                                   MaterialPaletteConfig palette, HeldStack.Input? stack = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(weapons);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(palette);
        if (!weapons.GrammarAvailable)
            throw new InvalidOperationException("HeldGrammar.Compose needs an available grammar (WeaponModelsCatalog.GrammarAvailable): "
                                                + (weapons.GrammarWarning ?? "the catalog carries no v2 blocks or no weapon-parts rows"));
        return new Composer(key, weapons, details, rows, palette, stack).Run();
    }

    /// <summary>
    /// The off grip's x on the item axis (D141): -<c>spacing</c> of the class's <c>twoHand</c> row, the same number the
    /// <c>Grip</c> word carries (<c>hilt:-0.10</c>), so the off hand's IK target and the key can never disagree (T74's
    /// derivation half). NULL for grip span one, a class with no <c>twoHand</c> row, a <c>bow</c> mode (D12's grip is
    /// not on the axis) or a family with no class row (a prop) (RW fix 15): there is no off grip, and no number may stand
    /// for that.
    /// </summary>
    public static float? GripOffX(string family, string form, string gripSpan, WeaponModelsCatalog weapons)
    {
        ArgumentNullException.ThrowIfNull(weapons);
        if (gripSpan != GripSpanTwo) return null;
        // The mode's ROW says whether its off grip lies on the item axis (H3: the bow's D12 grip does not); a mode
        // with no row has no off grip to place (the grammar lint has already refused such a class).
        if (weapons.Parts?.ClassOf(family) is not { TwoHand: { } th } || weapons.Parts.HoldModeOf(th.Mode) is not { OffGripOnAxis: true }) return null;
        return (float)-th.Spacing;
    }

    /// <summary>Parses a kind's <c>seat</c> (a number in tiles, or <c>"&lt;f&gt;R|D|L"</c>; <see cref="SeatUnits"/>).
    /// Null and an error for anything else (a negative overlap, a unit outside R, D, L, a string that is no number);
    /// WE1's strict loader turns that into the kind's load error.</summary>
    public static HeldSeat? ParseSeat(JsonNode? seat, out string? error)
    {
        error = null;
        if (seat is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number)
        {
            var d = v.GetValue<double>();
            if (double.IsFinite(d) && d >= 0) return new HeldSeat(d, null);
            error = $"{d}: a seat is an overlap of 0 or more tiles";
            return null;
        }
        if (seat is JsonValue sv && sv.GetValueKind() == System.Text.Json.JsonValueKind.String)
        {
            var text = sv.GetValue<string>();
            if (text.Length >= 2 && SeatUnits.Contains(text[^1..])
                && double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && double.IsFinite(f) && f >= 0)
                return new HeldSeat(f, text[^1..]);
            error = $"'{text}': a seat is a number of tiles or \"<f>R\", \"<f>D\" or \"<f>L\" (spec 3.9.6)";
            return null;
        }
        error = "a seat is a number of tiles or \"<f>R\", \"<f>D\" or \"<f>L\" (spec 3.9.6)";
        return null;
    }

    // ==== the composer =================================================================================================
    //
    // One instance per Compose call, never shared, never cached: every field below is written once per call and read
    // by the stages after it, left to right (MVT 16.3). Lists only; a dictionary here is a LOOKUP keyed by slot or
    // anchor name and is never enumerated (T62).

    /// <summary>A kind placed on the item: its slot, kind word, rung and row, its box in tiles after the business end and
    /// the trait scales, its parts in tiles in the item frame, and its anchors' positions in the item frame.</summary>
    private sealed record Placed(string Slot, string Kind, int Rung, HeldKindRow? Row, string Layer, double L, double W, double T,
                                 List<JsonObject> Parts, Dictionary<string, (double X, double Y, double Z)> At,
                                 IReadOnlyList<string> Publishes)
    {
        public string Instance => KindInstanceId(Slot, Kind, Rung);
        public double MinX => Parts.Count == 0 ? 0 : Parts.Min(p => XBounds(p).Min);
        public double MaxX => Parts.Count == 0 ? 0 : Parts.Max(p => XBounds(p).Max);
    }

    private sealed class Composer(HeldKey key, WeaponModelsCatalog weapons, GearDetailsConfig details, VisualRows rows,
                                  MaterialPaletteConfig palette, HeldStack.Input? stack = null)
    {
        /// <summary>The held stack's values for the chosen kinds (H3: the composer's ONE call, after step 1); the
        /// identity without a stack input.</summary>
        private HeldStack.Output _stack = HeldStack.Output.Identity;

        private readonly List<string> _notices = [];
        /// <summary>The tier the composition is drawn at: the key's, or <see cref="MutedMaxTier"/> for a muted key above
        /// it (C6). Every stage reads this, never key.Tier, so a clamped composition is the lower tier's exactly.</summary>
        private int _t;
        private readonly List<string> _traitLines = [];
        private readonly WeaponPartsConfig _parts = weapons.Parts!;

        /// <summary>Whether a slot is a SEPARATE piece: its row in the piece table (request H4-1), never a slot name
        /// the code knows.</summary>
        private bool IsPiece(string slot) => _parts.PieceOf(slot) is not null;
        private HeldClassRow? _cls;
        private HeldPropRow? _prop;
        private HeldFormRow? _form;
        private ChassisRow _ch = null!;

        public HeldSpec Run()
        {
            if (key.Tier is < GearGrammar.MinTier or > GearGrammar.MaxTier)
                throw new ArgumentOutOfRangeException(nameof(key), key.Tier, "a held tier is 1-4");
            _cls = _parts.ClassOf(key.Family);
            if (_cls is null && (_prop = _parts.PropOf(key.Family)) is null)
                throw new ArgumentException($"'{key.Family}' has no class or prop row in weapon-parts-*.json: the look path " +
                                            "composes only a family the grammar has (it draws the legacy model otherwise)", nameof(key));
            var chassisId = _cls?.Chassis ?? _prop!.Chassis;
            _ch = weapons.Chassis.TryGetValue(chassisId, out var ch)
                ? ch : throw new InvalidOperationException($"chassis '{chassisId}' has no row in {WeaponModelsCatalog.FileName}");
            if (_cls is not null)
            {
                _form = _parts.FormById(_cls.Id, key.Form);
                if (_form is null)
                {
                    _notices.Add($"[looks] {key.Family}: form '{key.Form}' has no row; composed as its standard form '{_cls.Standard}'");
                    _form = _parts.FormById(_cls.Id, _cls.Standard);
                }
                // A form that names a kind with no row refuses ONLY ITSELF (H3, FOLD_IN VS3h): the grammar lint lets it
                // load (FormsRefusedAlone), and its items draw the class's standard form with one notice, so one bad
                // form row never takes every held item of every chassis back to the legacy models.
                else if (MissingKindOf(_parts, _cls.Chassis, _form) is { } missing)
                {
                    _notices.Add($"[looks] {key.Family}: form '{key.Form}' names kind '{missing}', which has no row; the form is refused alone and composed as its standard form '{_cls.Standard}'");
                    _form = _parts.FormById(_cls.Id, _cls.Standard);
                }
            }
            if (key.GripSpan is not (GripSpanOne or GripSpanTwo))
                throw new ArgumentException($"'{key.GripSpan}' is not a grip span", nameof(key));
            _t = key.Muted ? Math.Min(key.Tier, MutedMaxTier) : key.Tier;
            if (_t != key.Tier) _traitLines.Add(MutedLine(key.Tier));

            // 1. Slots: the kind of each slot at the tier, by RW fix 2's law (claims, signature, base, floors).
            var traitRows = TraitRowsOfKey();
            var claims = Claim(traitRows);
            var winner = _cls is null || _t < GearGrammar.MaxTier ? null : SignatureWinner(claims);
            var chosen = new Dictionary<string, (string Kind, string? Cause)>(StringComparer.Ordinal);
            foreach (var slot in _ch.Slots)
                if (KindOf(slot, _t, claims, winner, traitRows) is { } k && k.Kind != NoKind)
                    chosen[slot] = k;

            // 1b. The held stack (H3, VS3h): the item's facts folded into the chosen kinds' purposes, once. Its values
            // reach the parts only through a kind's own ladder (the terminal rung), so a kind with no ladder, and every
            // composition with no stack input, is byte-equal to the composer without it (inert first).
            _stack = HeldStack.Resolve(key.Family, _ch.MountOrder.Where(chosen.ContainsKey).Select(s => (s, chosen[s].Kind)).ToList(), stack, _ch.Id, _parts);
            _notices.AddRange(_stack.Notices);

            // 2. The structure key, before any style draw (spec 4.9.3; RigBuild.Declare's rule): seed-free by construction.
            // 3. Place the kinds in mount order, each seated on an anchor a kind mounted before it published.
            var placed = new List<Placed>();
            var covering = new List<(string Slot, string Kind, HeldKindRow Row)>();
            foreach (var slot in _ch.MountOrder)
            {
                if (!chosen.TryGetValue(slot, out var c)) continue;
                // A covering kind (the over law) is derived from the loft it covers AFTER the point law has rewritten
                // that loft, so it waits for step 4b; the lint keeps any kind from consuming its anchors.
                if (_parts.KindOf(_ch.Id, KindKey(slot, c.Kind)) is { Over: not null } over) { covering.Add((slot, c.Kind, over)); continue; }
                if (Place(slot, c.Kind, placed) is { } p) placed.Add(p);
            }
            // 4. The point law (the tier's sharpness rows on the loft a point kind consumes the tip of).
            var pointFacts = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var p in placed)
                if (p.Row?.Point is { } law) pointFacts[p.Slot] = ApplyPointLaw(p, law, placed);
            // 4b. The covering kinds, each inserted at its own place in the mount order (the placed list stays in mount
            // order, which the sentence, the anchors and the canonical text read).
            var mount = _ch.MountOrder.ToList();
            foreach (var (slot, kind, row) in covering)
                if (PlaceOver(slot, kind, row, placed) is { } p)
                    placed.Insert(placed.Count(x => mount.IndexOf(x.Slot) < mount.IndexOf(slot)), p);

            // 5. Bind the shared modules: each kind's own bindings, the trait modules, the T4 signature's calls, the
            // chassis's default details; then the ornament and the sign. Every call resolved at the tier, hosted on the
            // kind instance that publishes its anchor.
            var owned = new Dictionary<string, List<(DetailCall Call, string Text)>>(StringComparer.Ordinal);
            var pieceCalls = new Dictionary<string, List<DetailCall>>(StringComparer.Ordinal);
            var calls = new List<DetailCall>();
            void Emit(string ownerSlot, DetailCall bound, string? selectorForText)
            {
                // C6: a villager never draws a player-only ink role; the call (and its children) is dropped here, the
                // one door every call goes through, so a kit's T4 bright engrave cannot slip past (WE1-fix).
                if ((key.Muted ? Unbright(bound) : bound) is not { } call) return;
                var isPiece = IsPiece(ownerSlot);
                if (isPiece) (pieceCalls.TryGetValue(ownerSlot, out var l) ? l : pieceCalls[ownerSlot] = []).Add(call);
                else calls.Add(call);
                (owned.TryGetValue(ownerSlot, out var o) ? o : owned[ownerSlot] = []).Add((call, CallText(call, selectorForText)));
            }
            foreach (var p in placed)
                foreach (var b in p.Row?.Bindings ?? [])
                    Bind(b, p.Slot, placed, Emit);
            // The trait module rows (a claim of its slot, step 1), in mount order: the claims are a lookup, never enumerated
            // in their own order (T62).
            foreach (var (slot, row) in claims.Where(kv => kv.Value.Row.Form == TraitRowForm.Module).Select(kv => (kv.Key, kv.Value.Row))
                                              .OrderBy(x => _ch.MountOrder.ToList().IndexOf(x.Key)))
                Bind(new HeldBinding(row.Module, null), slot, placed, Emit);
            if (winner is not null)
                foreach (var part in winner.Parts.Where(x => x.Call is not null))
                    Bind(new HeldBinding(part.Call, null), part.Slot, placed, Emit);
            foreach (var d in _ch.Details)
            {
                var at = d.Call?.At ?? d.Kit!.At;
                var host = HostOf(at, placed);
                Bind(d, host?.Slot ?? "", placed, Emit);
            }
            var ink = new List<HeldInk>();
            var ornamentLines = Ornament(placed, ink, Emit);

            // 6. The sign (D136): the word, its profile (one source: visual-rows.json shapes), the stamp rung.
            ShapeProfile? profile = null;
            string? stamp = null;
            if (key.Sign.Length > 0)
            {
                var word = key.Sign == MissSign ? weapons.MissStamp : key.Sign;
                profile = rows.ShapeFor(word);
                if (profile.IsFallback && key.Sign != MissSign)
                    _notices.Add($"[looks] {key.Family}: sign '{key.Sign}' has no shapes row in visual-rows.json; drawn as the marked stamp");
                stamp = TierQuality.Word("stamp", _t, details);
                // Bright-cut is a player signature (C6): a villager's T4 stamp stops at the relief frame.
                if (key.Muted && stamp == "brightcut") stamp = "frame";
            }

            // 7. The finish (D142): the shared row of the material's SHADING CLASS (the palette's), with its surface
            // family's own row where it has one (FW1: mail), read, never copied. Each miss is one notice (D21) and no
            // finish, never a plausible stand-in: a material outside the palette, a material with no byMaterial row, a
            // shading class with no finish row.
            string? matClass = null, family = null;
            (float R, float S, float M)? finish = null;
            if (!palette.Materials.TryGetValue(key.Material, out var swatch))
                _notices.Add($"[looks] {key.Family}: material '{key.Material}' is not a palette material; no finish row is read");
            else
            {
                matClass = swatch.Mat;
                if (details.ByMaterial.TryGetValue(key.Material, out var fam)) family = fam;
                else _notices.Add($"[looks] {key.Family}: material '{key.Material}' has no byMaterial row in gear-details.json; its surface family is unknown, so only its class's finish is read");
                if (details.Finish.ContainsKey(matClass)) finish = FinishRow.For(matClass, _t, details, family);
                else _notices.Add($"[looks] {key.Family}: shading class '{matClass}' of material '{key.Material}' has no finish row in gear-details.json; no finish is drawn");
            }

            // 8. Separate pieces (the sheath, D184), the anchors, the structure key, the canonical text.
            var itemParts = new List<HeldPart>();
            var pieces = new List<HeldPiece>();
            foreach (var p in placed)
            {
                var hp = ToHeldParts(p);
                if (_parts.PieceOf(p.Slot) is { } pr)
                    pieces.Add(new HeldPiece(p.Slot, hp, pieceCalls.TryGetValue(p.Slot, out var pc) ? pc : []) { Show = pr.Show });
                else itemParts.AddRange(hp);
            }
            var anchors = Anchors(placed);
            var structure = StructureKey(placed, calls, pieceCalls, stamp);
            var slots = SentenceSlots(placed, owned, pointFacts, ornamentLines, profile, stamp, matClass, finish);
            var spec = new HeldSpec(key, itemParts, ink, anchors, structure, "", _notices.ToArray())
            {
                Calls = calls, Pieces = pieces, SignProfile = profile, Slots = slots, TraitLines = _traitLines.ToArray(),
            };
            return spec with { CanonicalText = Canonical(spec, weapons.GrammarVersion) };
        }

        // ---- 1. the slot's kind at a tier (RW fix 2) ----------------------------------------------------------------

        private List<HeldTraitRow> TraitRowsOfKey()
        {
            var tags = key.Traits.Length == 0 ? [] : key.Traits.Split(',');
            var list = new List<HeldTraitRow>();
            if (_cls is null) return list;   // a prop carries no traits
            foreach (var row in _parts.TraitsOf(_cls.Chassis))
                if (tags.Contains(row.Tag)) list.Add(row);
            foreach (var tag in tags.Where(t => list.All(r => r.Tag != t)))
                _notices.Add($"[looks] {key.Family}: trait '{tag}' has no row in its chassis's traits; it draws nothing");
            return list;
        }

        /// <summary>Step 1: a trait <c>{slot, kind}</c> without mode, or a <c>{slot, module}</c>, claims its slot (rows in
        /// file order, first claim wins, a loser prints its line); a trait whose slot the chassis lacks prints that.</summary>
        private Dictionary<string, (string Tag, HeldTraitRow Row)> Claim(List<HeldTraitRow> traitRows)
        {
            var claims = new Dictionary<string, (string Tag, HeldTraitRow Row)>(StringComparer.Ordinal);
            foreach (var row in traitRows)
            {
                if (!_ch.Slots.Contains(row.Slot))
                {
                    _traitLines.Add($"trait {row.Tag} has no slot {row.Slot}");
                    continue;
                }
                var claimsSlot = (row.Form == TraitRowForm.Kind && row.Mode is null) || row.Form == TraitRowForm.Module;
                if (!claimsSlot) continue;
                if (claims.TryGetValue(row.Slot, out var held)) _traitLines.Add(LostTraitLine(row.Tag, row.Slot, held.Tag));
                else claims[row.Slot] = (row.Tag, row);
            }
            return claims;
        }

        /// <summary>Step 2's winner (D139): the first candidate none of whose slots a trait claimed.</summary>
        private HeldSignature? SignatureWinner(Dictionary<string, (string Tag, HeldTraitRow Row)> claims)
        {
            foreach (var cand in _cls!.Signature)
            {
                var taken = cand.Parts.FirstOrDefault(p => claims.ContainsKey(p.Slot));
                if (taken is null) return cand;
                _traitLines.Add($"signature {SignatureText(cand)} passed: {taken.Slot} claimed by trait {claims[taken.Slot].Tag}");
            }
            return null;
        }

        private static string SignatureText(HeldSignature s)
            => string.Join("+", s.Parts.Select(p => p.Kind is not null ? KindKey(p.Slot, p.Kind) : $"{p.Slot}<-{p.Call!.Module}"));

        /// <summary>The slot's effective ladder for this class (the chassis's cells with the class's departures).</summary>
        private string? Cell(string slot, int tier)
        {
            if (_cls is not null && _cls.Ladder.TryGetValue(slot, out var cells) && cells.TryGetValue(tier, out var k)) return k;
            return _ch.Ladder.TryGetValue(slot, out var lad) ? lad[tier - 1] : null;
        }

        /// <summary>The order of the slot's kinds in its ladder (first occurrence), the floors' measure.</summary>
        private int LadderIndex(string slot, string kind)
        {
            for (var t = GearGrammar.MinTier; t <= GearGrammar.MaxTier; t++)
                if (Cell(slot, t) == kind) return t;
            return -1;
        }

        private (string Kind, string? Cause)? KindOf(string slot, int tier, Dictionary<string, (string Tag, HeldTraitRow Row)> claims,
                                                     HeldSignature? winner, List<HeldTraitRow> traitRows)
        {
            if (_prop is not null)
                return _prop.Kinds.TryGetValue(slot, out var pk) ? (pk, "prop") : null;
            // 1. a kind claim is the slot's kind at every tier.
            if (claims.TryGetValue(slot, out var claim) && claim.Row.Form == TraitRowForm.Kind)
                return (claim.Row.Kind!, "trait " + claim.Tag);
            // 2. the T4 signature.
            if (winner is not null && winner.Parts.FirstOrDefault(p => p.Slot == slot) is { Kind: { } sk })
                return (sk, "signature");
            // 3. the base: the class's cell or the chassis ladder's; a signature cell the winner does not touch keeps T3.
            var baseKind = Cell(slot, tier);
            if (baseKind is null) return null;
            if (baseKind == SignatureRung) baseKind = Cell(slot, GearGrammar.MaxTier - 1);
            if (baseKind is null || baseKind == SignatureRung) return null;
            string? cause = null;
            // 4. floors: the form's kind and every floor trait's kind; the later in the ladder wins. A form kind absent
            // from the ladder (blank leaf) replaces the base at every tier.
            if (_form is not null && _form.Kinds.TryGetValue(slot, out var fk))
            {
                // A form's 'none' is the slot's ABSENCE at every tier, never a T1 floor (H6; request H9b-1, review2
                // N-S2-14): a form row says what its subtype CARRIES, so the spear's "cage: none" takes the shared pole
                // ladder's T2+ cage off the spear, as the sickle's "sheath: none" takes the scabbard off a tool. Read as
                // a floor, 'none' (index 0 of every ladder) never removed anything, and the class, with no box for the
                // slot, said "no box; nothing drawn" once per slot per composition. A trait's kind claim and the T4
                // signature (steps 1-2) still win: they are explicit rows for this slot.
                //
                // PRECEDENCE over a FLOOR TRAIT ROW (request H6r-3, H6c-3): a form's 'none' beats a floor row for the
                // same slot, by the same reason as above (the form says what the subtype carries); the drop is never
                // silent (VAS R9), so a loud notice names the floor row it took the slot from. No shipped row meets
                // this (bladed's only floor row, 'fast' on 'fuller', is never named 'none' by a form), so nothing
                // shipped prints the new line.
                if (fk == NoKind)
                {
                    foreach (var row in traitRows.Where(r => r.Slot == slot && r.Form == TraitRowForm.Kind && r.Mode == FloorMode))
                        _notices.Add($"[looks] {key.Family}: form '{_form.Id}' names '{slot}: none', dropping floor trait '{row.Tag}' (kind '{row.Kind}') for that slot");
                    return (NoKind, "form " + _form.Id);
                }
                var fi = LadderIndex(slot, fk);
                if (fi < 0) { baseKind = fk; cause = "form " + _form.Id; }
                else if (fi > LadderIndex(slot, baseKind)) { baseKind = fk; cause = "form " + _form.Id; }
            }
            foreach (var row in traitRows.Where(r => r.Slot == slot && r.Form == TraitRowForm.Kind && r.Mode == FloorMode))
            {
                var ti = LadderIndex(slot, row.Kind!);
                if (ti > LadderIndex(slot, baseKind)) { baseKind = row.Kind!; cause = "trait " + row.Tag + " (floor)"; }
            }
            return (baseKind, cause);
        }

        // ---- 3. placing a kind ----------------------------------------------------------------------------------------

        private Placed? Place(string slot, string kind, List<Placed> placed)
        {
            var rung = _t;
            var layer = _ch.LayerOfSlot.TryGetValue(slot, out var ly) ? ly : "core";
            var row = _parts.KindOf(_ch.Id, KindKey(slot, kind));
            if (row is null)
            {
                // D21: a kind with no row draws the marked placeholder at the slot and says so; the item still composes.
                _notices.Add($"[looks] {key.Family}: kind '{KindKey(slot, kind)}' has no row in weapon-parts-{_ch.Id}.json; drawn as the marked placeholder");
                var host = placed.Count > 0 ? placed[^1] : null;
                var at = host is null ? (0.0, 0.0, 0.0) : (host.MaxX, 0.0, 0.0);
                var marker = new JsonObject
                {
                    ["id"] = "miss", ["kind"] = "blob", ["center"] = Vec(at.Item1, 0, 0), ["radii"] = Vec(0.01, 0.01, 0.01), ["swatch"] = "miss",
                };
                return new Placed(slot, kind, rung, null, layer, 0, 0, 0, [marker], new(StringComparer.Ordinal), []);
            }
            var boxes = _cls?.Boxes ?? _prop!.Boxes;
            if (row.Parts.Count > 0 && !boxes.ContainsKey(slot))
            {
                // A separate piece the class has no box for (a sword with no scabbard yet) is an absence; any other slot
                // whose kind has geometry and no box is a gap, said once.
                if (!IsPiece(slot))
                    _notices.Add($"[looks] {key.Family}: slot '{slot}' places '{KindKey(slot, kind)}' but the class has no box for it; nothing drawn");
                return null;
            }
            double l = 0, w = 0, t = 0;
            if (boxes.TryGetValue(slot, out var box))
            {
                l = box.L(key.GripSpan);
                w = box.W;
                t = box.T;
                if (_ch.BusinessEnd is { } be && be.Slots.Contains(slot))
                    l *= (_form?.Factor ?? 1.0) * TierQuality.Number("length", _t, details);
                if (_cls is not null)
                    foreach (var tr in _parts.TraitsOf(_cls.Chassis).Where(r => r.Slot == slot && r.Form == TraitRowForm.Scale
                                                                                && key.Traits.Split(',').Contains(r.Tag)))
                        foreach (var (axis, f) in tr.Scale!.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                            switch (axis) { case "L": l *= f; break; case "W": w *= f; break; default: t *= f; break; }
            }
            // Scale every part into tiles, draw its styles, mirror and echo it (spec 3.9.12.3).
            var parts = new List<JsonObject>();
            var terminal = TerminalRung(slot, row);
            foreach (var src in row.Parts)
            {
                var pj = Styled(src, row, slot);
                if (terminal is { } tr && (string?)src["id"] == row.Terminals!.Part)
                    foreach (var (k, v) in row.Terminals.Ladder[tr]) pj[k] = v?.DeepClone();
                var scaled = ScalePart(pj, l, t, w, TierQuality.Number("bevel", _t, details));
                parts.Add(scaled);
                if (row.Echo is { } echo && echo["parts"]!.AsArray().Any(x => (string?)x == (string?)src["id"]))
                {
                    var n = (int)echo["count"]!.GetValue<double>();
                    for (var k = 1; k < n; k++) parts.Add(EchoX(scaled, 360.0 * k / n));
                }
                // The mirror is a plane ROW (H3): the shipped "z" (the flat of the blade) and any other plane the
                // shared file declares (an "x" across the item axis at the kind's origin: a double head).
                if (row.Mirror is { } plane && _parts.MirrorPlaneOf(plane) is { } mp && !OnMirrorPlane(scaled, mp.Axis))
                    parts.Add(Mirror(scaled, mp.Axis));
            }
            // The anchors in the kind's frame, scaled like centres.
            var at2 = new Dictionary<string, (double X, double Y, double Z)>(StringComparer.Ordinal);
            foreach (var (name, v) in row.Anchors.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                at2[name] = (v.X * l, v.Y * t, v.Z * w);
            // Seat it: the root at the chassis's root rule, every other kind with geometry on its consumed anchor.
            var off = (X: 0.0, Y: 0.0, Z: 0.0);
            if (parts.Count > 0)
            {
                if (placed.Count == 0)
                {
                    var rootAt = _ch.Root.AtHand ? weapons.Hand!.Width / 2 + weapons.Hand.Margin : _ch.Root.X;
                    var local = at2.TryGetValue(_ch.Root.Anchor, out var ra) ? ra.X : 0.0;
                    off = (rootAt - local, 0, 0);
                }
                else if (HostOf(row.Consumes, placed) is { } host && FirstBound(row.Consumes, host) is { } name
                         && host.At.TryGetValue(name, out var P))
                {
                    var seat = SeatTiles(row.Seat, l, w, t);
                    // The seat is measured on the parts that stand on the line through the anchor (the guard's block,
                    // not its drooped quillons, whose tips reach lower): the consumed end must sit inside the part it
                    // meets, which is the part on that line (spec 3.9.6).
                    var (mn, mx) = AxisBounds(parts, P.Y, P.Z);
                    var below = StationIndex(name) < StationIndex("point.main");
                    off = below ? (P.X + seat - mx, P.Y, P.Z) : (P.X - seat - mn, P.Y, P.Z);
                }
                else
                {
                    _notices.Add($"[looks] {key.Family}: kind '{KindKey(slot, kind)}' consumes '{row.Consumes}', which no kind mounted before it publishes; placed at the origin");
                }
            }
            var moved = parts.Select(p => Translate(p, off)).ToList();
            var movedAt = new Dictionary<string, (double X, double Y, double Z)>(StringComparer.Ordinal);
            foreach (var (name, v) in at2) movedAt[name] = (Round(v.X + off.X), Round(v.Y + off.Y), Round(v.Z + off.Z));
            var swatch = SurfaceOf(slot);
            foreach (var p in moved) if (!p.ContainsKey("swatch")) p["swatch"] = swatch;
            return new Placed(slot, kind, rung, row, layer, l, w, t, moved, movedAt, row.Publishes);
        }

        /// <summary>The surface role of a slot's parts: the class's (or prop's) role, or, where the class declares a
        /// style CHOICE (<see cref="HeldClassRow.SurfaceChoices"/>: the scabbard's leather or wood), the role drawn by the
        /// style law under its own key (D140 amended: one key per parameter, this one named <c>surface</c>).</summary>
        private string SurfaceOf(string slot)
        {
            if (_cls?.SurfaceChoices.TryGetValue(slot, out var choice) == true)
            {
                var h = LookHash.Hash01(string.Create(CultureInfo.InvariantCulture, $"{key.Family}:{key.Form}:{_t}:{key.Style}:{slot}:surface"));
                return choice[Math.Min(choice.Count - 1, (int)Math.Floor(h * choice.Count))];
            }
            var surfaces = _cls?.Surfaces ?? _prop!.Surfaces;
            return surfaces.TryGetValue(slot, out var sw) ? sw : "body";
        }

        // ---- 4b. the over law (WE1-fix; spec 3.9.6, 3.9.7.2, D184) ----------------------------------------------------

        /// <summary>The over law's facts per covering slot, for the sentence (its reach against the covered one's).</summary>
        private readonly Dictionary<string, List<string>> _overFacts = new(StringComparer.Ordinal);

        /// <summary>
        /// A covering kind (<see cref="HeldOverLaw"/>) derived from the placed loft of its covered slot: the BODY on the
        /// covered loft's own centreline with every station plus the offset (same breakpoints, so the clearance holds
        /// between them), and the END straight on along the end tangent, reaching <c>past</c> beyond the covered point.
        /// A kind with no end (<see cref="HeldOverLaw.HasEnd"/> false, request H4-1: an axe bit's edge cover) is the body
        /// alone, a sleeve whose reach is the covered loft's own plus the clearance at its cap; the end's numbers are
        /// never computed for it, so it cannot read a second part the row does not have.
        /// Absent, with one notice, when the covered slot placed no loft (a covering piece over nothing would float).
        /// </summary>
        private Placed? PlaceOver(string slot, string kind, HeldKindRow row, List<Placed> placed)
        {
            var law = row.Over!;
            var covered = placed.FirstOrDefault(p => p.Slot == law.Slot);
            var loft = covered?.Parts.FirstOrDefault(p => (string?)p["kind"] == "loft" && p["ctrl"] is JsonArray && p["prof"] is JsonArray);
            if (covered is null || loft is null)
            {
                _notices.Add($"[looks] {key.Family}: kind '{KindKey(slot, kind)}' covers slot '{law.Slot}', which placed no loft; nothing drawn");
                return null;
            }
            var ctrl = loft["ctrl"]!.AsArray().Select(Num3).ToList();
            var prof = loft["prof"]!.AsArray().Select(st => (S: st![0]!.GetValue<double>(), A: st[1]!.GetValue<double>(), B: st[2]!.GetValue<double>())).ToList();
            var coveredN = loft["superN"] is JsonValue nv ? nv.GetValue<double>() : 2.0;
            // A fuller superellipse of larger half sizes holds a thinner one, so the section exponent is never below the
            // covered loft's (a T1 blank's 2.6 is boxier than an ellipse) and never below an ellipse's.
            var superN = Math.Max(2.0, coveredN);
            var off = law.Offset;
            // Request H9a-2: the last station alone (CBS's profile interpolant is linear in the offset between
            // breakpoints, so ramping only the final one is already "linear from the last full station") takes
            // EndClearance's fraction of the offset, so a covering kind over a loft that tapers to a thin terminal
            // (an axe bit's edge) ends in a sleeve that tapers with it instead of blowing the edge up to the full
            // clearance. Null (no row asks for it) keeps every station at the full offset, byte-equal.
            var endOff = off * (law.EndClearance ?? 1.0);
            var body = (JsonObject)row.Parts[0].DeepClone();
            body["ctrl"] = new JsonArray(ctrl.Select(c => (JsonNode)Vec(c[0], c[1], c[2])).ToArray());
            body["prof"] = new JsonArray(prof.Select((st, i) => (JsonNode)Vec(st.S, st.A + (i == prof.Count - 1 ? endOff : off), st.B + (i == prof.Count - 1 ? endOff : off))).ToArray());
            body["superN"] = Round(superN);
            // The covered loft's last station and its cap, which both the end (EndOver) and a sleeve's own reach read.
            var (aT, bT) = (prof[^1].A, prof[^1].B);
            // CBS caps: a point or round cap reaches min(a, b) of its end station past it; a flat one does not.
            var caps = loft["caps"] as JsonArray;
            var coveredCap = (string?)caps?[1] == "flat" ? 0.0 : Math.Min(aT, bT);
            var parts = new List<JsonObject> { body };
            List<double[]> line = [.. ctrl];
            double endCap;
            if (law.HasEnd)
            {
                if (EndOver(slot, kind, row, law, ctrl, aT, bT, endOff, superN, coveredCap) is not { } end) return null;
                parts.Add(end.Part);
                line.Add(end.Tip);
                endCap = end.Cap;
            }
            else
            {
                // The sleeve's own cap past its last station (its row's caps, at the clearance's section): the covered
                // cap plus the clearance for a round or point cap, nothing for a flat one. EndClearance's fraction
                // (H9a-2), not the full offset, so a tapering free end tapers the sleeve's cap with it.
                endCap = (string?)(body["caps"] as JsonArray)?[1] == "flat" ? 0.0 : Math.Min(aT + endOff, bT + endOff);
            }
            var swatch = SurfaceOf(slot);
            foreach (var p in parts) p["swatch"] = swatch;
            // The anchors: arc-length fractions of the centreline (body, then the end beyond the covered tip when the kind
            // has one), placed on the control polyline (exact on a straight blank, at the control points on a curved one).
            var cum = new double[line.Count];
            for (var i = 1; i < line.Count; i++) cum[i] = cum[i - 1] + Dist(line[i - 1], line[i]);
            double[] At(double f)
            {
                var target = f * cum[^1];
                for (var i = 1; i < line.Count; i++)
                    if (target <= cum[i] + 1e-12)
                    {
                        var u = (target - cum[i - 1]) / Math.Max(1e-12, cum[i] - cum[i - 1]);
                        return [line[i - 1][0] + u * (line[i][0] - line[i - 1][0]), line[i - 1][1] + u * (line[i][1] - line[i - 1][1]),
                                line[i - 1][2] + u * (line[i][2] - line[i - 1][2])];
                    }
                return line[^1];
            }
            var at = new Dictionary<string, (double X, double Y, double Z)>(StringComparer.Ordinal);
            foreach (var (name, v) in row.Anchors.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var q = At(v.X);
                at[name] = (Round(q[0]), Round(q[1]), Round(q[2]));
            }
            var reach = cum[^1] + endCap;
            var coveredReach = cum[ctrl.Count - 1] + coveredCap;
            var (aMax, bMax) = (prof.Max(st => st.A) + off, prof.Max(st => st.B) + off);
            _overFacts[slot] =
            [
                string.Create(CultureInfo.InvariantCulture, $"L={reach:0.000} ({law.Slot} {coveredReach:0.000}+{reach - coveredReach:0.000})"),
                string.Create(CultureInfo.InvariantCulture, $"W={2 * bMax:0.000} T={2 * aMax:0.000} sec={superN:0.0#}"),
                "surface=" + swatch,
            ];
            var layer = _ch.LayerOfSlot.TryGetValue(slot, out var ly) ? ly : "core";
            return new Placed(slot, kind, _t, row, layer, reach, 2 * bMax, 2 * aMax, parts, at, row.Publishes);
        }

        /// <summary>
        /// The covering kind's END (<see cref="PlaceOver"/>; its row's second part): straight on along the covered loft's
        /// last control segment (CBS's spline mirrors a phantom end point through the last one, so its end tangent is that
        /// segment's direction), from <c>off</c> back inside the body to <c>past</c> beyond the covered point. Null, with
        /// one notice, when that segment has no length (no tangent to run along).
        /// </summary>
        private (JsonObject Part, double[] Tip, double Cap)? EndOver(string slot, string kind, HeldKindRow row, HeldOverLaw law,
                                                                     List<double[]> ctrl, double aT, double bT, double off,
                                                                     double superN, double coveredCap)
        {
            var (cn, cp) = (ctrl[^1], ctrl[^2]);
            var d = new[] { cn[0] - cp[0], cn[1] - cp[1], cn[2] - cp[2] };
            var dl = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
            if (dl < 1e-12)
            {
                _notices.Add($"[looks] {key.Family}: kind '{KindKey(slot, kind)}' covers a loft whose last control segment has no length; nothing drawn");
                return null;
            }
            d = [d[0] / dl, d[1] / dl, d[2] / dl];
            var endTemplate = (JsonObject)row.Parts[1].DeepClone();
            var endCap = (string?)(endTemplate["caps"] as JsonArray)?[1] == "flat" ? 0.0 : Math.Min(aT + off, bT + off);
            // Its own point reaches `past` beyond the covered point; never shorter than the covered cap, so the blade's
            // point lies inside the end's constant section, not only inside its tapering cap.
            var reachOn = Math.Max(coveredCap, coveredCap + law.Past - endCap);
            endTemplate["ctrl"] = new JsonArray(Vec(cn[0] - d[0] * off, cn[1] - d[1] * off, cn[2] - d[2] * off),
                                                Vec(cn[0] + d[0] * reachOn, cn[1] + d[1] * reachOn, cn[2] + d[2] * reachOn));
            endTemplate["prof"] = new JsonArray(Vec(0, aT + off, bT + off), Vec(1, aT + off, bT + off));
            endTemplate["superN"] = Round(superN);
            return (endTemplate, [cn[0] + d[0] * reachOn, cn[1] + d[1] * reachOn, cn[2] + d[2] * reachOn], endCap);
        }

        private static double Dist(double[] p, double[] q)
            => Math.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]) + (p[2] - q[2]) * (p[2] - q[2]));

        /// <summary>
        /// C6's filter (WE1-fix): a call whose role is a player-only ink role is dropped (null) with its children; any
        /// other call keeps its children that are not. The role is the call's resolved <c>params.role</c>, else its variant
        /// row's <c>role</c>, else its module row's default (the order DetailBuilder reads them in).
        /// </summary>
        private DetailCall? Unbright(DetailCall c)
        {
            if (GearGrammar.IndexOf(GearGrammar.PlayerOnlyInkRoles, RoleOf(c)) >= 0) return null;
            if (c.Children.Count == 0) return c;
            var kept = c.Children.Select(Unbright).Where(x => x is not null).Select(x => x!).ToArray();
            return kept.Length == c.Children.Count ? c : c with { Children = kept };
        }

        private string RoleOf(DetailCall c)
        {
            if (c.Params["role"] is JsonValue pv && pv.GetValueKind() == System.Text.Json.JsonValueKind.String) return pv.GetValue<string>();
            if (!details.Modules.TryGetValue(c.Module, out var row)) return "";
            if (row.Variants.TryGetValue(c.Variant, out var vr) && vr["role"] is JsonValue rv
                && rv.GetValueKind() == System.Text.Json.JsonValueKind.String) return rv.GetValue<string>();
            return row.Role;
        }

        private int StationIndex(string anchor)
        {
            var station = anchor[(anchor.IndexOf('.') + 1)..];
            for (var i = 0; i < _ch.Stations.Count; i++)
                if (_ch.Stations[i] == station) return i;
            return int.MaxValue;
        }

        private JsonObject Styled(JsonObject src, HeldKindRow row, string slot)
        {
            var clone = (JsonObject)src.DeepClone();
            ReplaceStyles(clone, row, slot);
            return clone;
        }

        private void ReplaceStyles(JsonNode node, HeldKindRow row, string slot)
        {
            if (node is JsonObject o)
            {
                foreach (var k in o.Select(kv => kv.Key).ToList())
                {
                    if (o[k] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String && v.GetValue<string>() is { } s && s.StartsWith(StyleToken))
                        o[k] = Draw(s[1..], row, slot);
                    else if (o[k] is { } child) ReplaceStyles(child, row, slot);
                }
            }
            else if (node is JsonArray a)
            {
                for (var i = 0; i < a.Count; i++)
                {
                    if (a[i] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String && v.GetValue<string>() is { } s && s.StartsWith(StyleToken))
                        a[i] = Draw(s[1..], row, slot);
                    else if (a[i] is { } child) ReplaceStyles(child, row, slot);
                }
            }
        }

        /// <summary>D140 amended (RW fix 6): one draw per PARAMETER, keyed by class, form, tier, style, slot and
        /// parameter, so adding a parameter re-rolls nothing that shipped. A draw outside the kind's declared range is
        /// impossible by construction.</summary>
        private double Draw(string name, HeldKindRow row, string slot)
        {
            if (!row.Style.TryGetValue(name, out var range))
                throw new InvalidOperationException($"kind '{row.Key}' uses ${name} with no style range (the loader's lint)");
            var h = LookHash.Hash01(string.Create(CultureInfo.InvariantCulture,
                $"{key.Family}:{key.Form}:{_t}:{key.Style}:{slot}:{name}"));
            if (range.Of is { } of) return of[Math.Min(of.Count - 1, (int)Math.Floor(h * of.Count))];
            if (range.Rel is { } rel) return Round(1 + (2 * h - 1) * rel);
            return Round(range.Min!.Value + h * (range.Max!.Value - range.Min.Value));
        }

        /// <summary>
        /// The kind's terminal rung (H3): the stack's <c>terminal</c> count for the slot (0 without a stack), rounded,
        /// indexing the kind's own ladder; null for a kind with no ladder. A count past the ladder's last rung draws the
        /// last and says so once (a tier asked for more elaboration than the family has: a row or a ladder to extend,
        /// never a silent clamp).
        /// </summary>
        private int? TerminalRung(string slot, HeldKindRow row)
        {
            if (row.Terminals is not { } t) return null;
            var rung = HeldStack.Rung(_stack.Of(slot, "terminal", 0));
            if (rung < 0) rung = 0;
            if (rung >= t.Ladder.Count)
            {
                _notices.Add($"[looks] {key.Family}: kind '{row.Key}' asks terminal rung {rung} and its ladder has {t.Ladder.Count} (0-{t.Ladder.Count - 1}); drawn at its last rung");
                rung = t.Ladder.Count - 1;
            }
            _terminalFacts[slot] = "terminal=" + rung.ToString(CultureInfo.InvariantCulture);
            return rung;
        }

        private readonly Dictionary<string, string> _terminalFacts = new(StringComparer.Ordinal);

        // ---- 4. the point law -----------------------------------------------------------------------------------------

        /// <summary>
        /// The tier's sharpness rows on the loft whose tip the point kind consumes (spec 3.9.11.2): the stations before
        /// the point start are kept (the kind's own width profile), the stretch from the start to the tip is rewritten
        /// so its width falls linearly to <c>w.tipWidth</c> of the root width, the thickness runs from the root
        /// (T x <c>w.rootThick</c>) down by <c>w.distal</c> at the tip, and the section is <c>w.superN</c>. At least nine
        /// stations (spec 3.9.7.2). A length never reads it: the point lengthens and narrows within the tier's length.
        /// </summary>
        private List<string> ApplyPointLaw(Placed point, HeldPointLaw law, List<Placed> placed)
        {
            var host = HostOf(point.Row!.Consumes, placed);
            var loft = host?.Parts.FirstOrDefault(p => (string?)p["kind"] == "loft" && p["prof"] is JsonArray);
            if (host is null || loft is null)
            {
                _notices.Add($"[looks] {key.Family}: point '{point.Kind}' consumes '{point.Row.Consumes}', which no loft publishes; the point law is not applied");
                return [];
            }
            var tierStart = TierQuality.Number("w.pointStart", _t, details);
            // A point kind with its own start keeps it at every tier (the T66 needle decision, WEdata2 2026-10-31; VAS
            // 4.3: tier acts relative to a kind's own profile and never moves a kind onto an absolute tier value). The
            // tier's start shapes only a kind that names none (point.standard); the needle sharpens with tier through its
            // tip width alone (law.TipScale x w.tipWidth). While every tier start lay past the needle's 0.65 the old
            // "earlier of the two" rule drew the same needle; on w.pointStart [0.82, 0.75, 0.68, 0.62] it slid T4's needle
            // onto the tier's 0.62, a tier value overwriting the kind's shape.
            var start = law.Start ?? tierStart;
            var tipRatio = TierQuality.Number("w.tipWidth", _t, details) * law.TipScale;
            var rootThick = TierQuality.Number("w.rootThick", _t, details);
            var distal = TierQuality.Number("w.distal", _t, details);
            var superN = TierQuality.Number("w.superN", _t, details);
            var crease = TierQuality.Word("w.crease", _t, details);
            var prof = loft["prof"]!.AsArray().Select(st => (S: st![0]!.GetValue<double>(), B: st[2]!.GetValue<double>())).ToList();
            var b0 = prof[0].B;
            double BAt(double s)
            {
                for (var i = 1; i < prof.Count; i++)
                    if (s <= prof[i].S)
                    {
                        var u = (s - prof[i - 1].S) / Math.Max(1e-12, prof[i].S - prof[i - 1].S);
                        return prof[i - 1].B + u * (prof[i].B - prof[i - 1].B);
                    }
                return prof[^1].B;
            }
            var bStart = BAt(start);
            var stations = prof.Where(st => st.S < start - 1e-9).Select(st => (st.S, st.B)).ToList();
            const int PointStations = 4;
            for (var k = 0; k <= PointStations; k++)
            {
                var u = k / (double)PointStations;
                stations.Add((start + (1 - start) * u, bStart + (tipRatio * b0 - bStart) * u));
            }
            // At least nine profile stations (spec 3.9.7.2): split the longest root interval until there are.
            while (stations.Count < 9)
            {
                var gi = 0;
                for (var i = 1; i < stations.Count; i++)
                    if (stations[i].S - stations[i - 1].S > stations[gi + 1].S - stations[gi].S && stations[i].S <= start + 1e-9) gi = i - 1;
                var mid = (stations[gi].S + stations[gi + 1].S) / 2;
                stations.Insert(gi + 1, (mid, (stations[gi].B + stations[gi + 1].B) / 2));
            }
            var aRoot = host.T * rootThick / 2;
            var newProf = new JsonArray();
            foreach (var (s, b) in stations)
                newProf.Add(Vec(s, aRoot * (1 - (1 - distal) * s), b));
            loft["prof"] = newProf;
            loft["superN"] = superN;
            // The point kind's own section over the point stretch (the needle's diamond, superN 1.0 from the start): a CBS
            // loft has ONE superN, so the composer writes the stretch as data, "tipSec": [s0, superN], on the loft it
            // rewrote (WE1-fix). HeldBuilder (WE2a) reads it verbatim and removes it before BodyConfig.ParsePart (which
            // would print an unknown key), meshing the loft from s0 at that section: the law has this one reader, the
            // builder never re-reads the kind row, and the number reaches the canonical text with the part.
            if (law.SuperN is { } tipN) loft["tipSec"] = new JsonArray(Round(start), Round(tipN));
            var facts = new List<string>
            {
                string.Create(CultureInfo.InvariantCulture, $"start={start:0.00}"),
                string.Create(CultureInfo.InvariantCulture, $"tip={tipRatio:0.000}W"),
            };
            if (law.SuperN is { } pn) facts.Add(string.Create(CultureInfo.InvariantCulture, $"tipSec={pn:0.0#}"));
            _sectionFacts[host.Slot] = [
                string.Create(CultureInfo.InvariantCulture, $"T={host.T * rootThick:0.000}"),
                string.Create(CultureInfo.InvariantCulture, $"sec={superN:0.0#}"),
                string.Create(CultureInfo.InvariantCulture, $"distal={distal:0.00}"),
                $"crease={crease}",
            ];
            return facts;
        }

        private readonly Dictionary<string, List<string>> _sectionFacts = new(StringComparer.Ordinal);

        // ---- 5. binding the shared modules ----------------------------------------------------------------------------

        private Placed? HostOf(string selector, List<Placed> placed)
        {
            foreach (var p in placed)
                if (SelectorParser.Bind(selector, p.Publishes, out _) is { Count: > 0 }) return p;
            return null;
        }

        private static string? FirstBound(string selector, Placed host)
            => SelectorParser.Bind(selector, host.Publishes, out _) is { Count: > 0 } names
                ? names.FirstOrDefault(host.At.ContainsKey) ?? names[0]
                : null;

        private void Bind(HeldBinding b, string ownerSlot, List<Placed> placed, Action<string, DetailCall, string?> emit)
        {
            if (b.Call is { } call)
            {
                if (call.FromTier > _t) return;
                var host = HostOf(call.At, placed);
                if (host is null)
                {
                    _notices.Add($"[looks] {key.Family}: module '{call.Module}' at '{call.At}' binds no published anchor; not drawn");
                    return;
                }
                if (!details.Modules.ContainsKey(call.Module))
                    _notices.Add($"[looks] {key.Family}: module '{call.Module}' has no row in the detail library; drawn as the marked module");
                if (call.ResolveAt(_t, host.Instance, call.At) is { } dc)
                    emit(ownerSlot, WithStyle(dc, b, ownerSlot), null);
                return;
            }
            var kit = b.Kit!;
            if (kit.From > _t) return;
            var khost = HostOf(kit.At, placed);
            if (khost is null)
            {
                _notices.Add($"[looks] {key.Family}: kit '{kit.Kit}' at '{kit.At}' binds no published anchor; not drawn");
                return;
            }
            if (!details.TrimKits.TryGetValue(kit.Kit, out var tk))
            {
                _notices.Add($"[looks] {key.Family}: trim kit '{kit.Kit}' has no row in the detail library; not drawn");
                return;
            }
            // A kit placement arrives as the kit's own calls, resolved (RW fix 7): the T(t+1) kit contains T(t)'s (T96).
            foreach (var c in tk.Calls)
                if (c.ResolveAt(_t, khost.Instance, kit.At) is { } dc)
                    emit(ownerSlot, dc, $"{kit.Kit}@{kit.At}");
        }

        /// <summary>A binding's module-level styles drawn (RW fix 6) and written into the resolved params, so the
        /// builder never draws.</summary>
        private DetailCall WithStyle(DetailCall dc, HeldBinding b, string ownerSlot)
        {
            if (b.Style.Count == 0) return dc;
            var ps = (JsonObject)dc.Params.DeepClone();
            foreach (var (name, range) in b.Style.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var h = LookHash.Hash01(string.Create(CultureInfo.InvariantCulture,
                    $"{key.Family}:{key.Form}:{_t}:{key.Style}:{ownerSlot}:{dc.Module}.{name}"));
                ps[name] = range.Of is { } of ? of[Math.Min(of.Count - 1, (int)Math.Floor(h * of.Count))]
                         : range.Rel is { } rel ? Round(1 + (2 * h - 1) * rel)
                         : Round(range.Min!.Value + h * (range.Max!.Value - range.Min.Value));
            }
            return dc with { Params = ps };
        }

        /// <summary>
        /// The ornament (spec 3.9.9.2, the shared <c>ornament</c> rung): border, then band, then field, each a shared
        /// <c>engrave</c> call on its region and one INK record (D176). The band and field motifs are drawn by style; a
        /// T4 player item adds the bright-cut border (<c>inkBright</c>, players only: C6).
        /// </summary>
        private List<string> Ornament(List<Placed> placed, List<HeldInk> ink, Action<string, DetailCall, string?> emit)
        {
            var lines = new List<string>();
            if (_ch.Ornament is not { } orn || _cls is null) return lines;
            // The zones are the ROWS' words (H3; PLAN 2.4's ornament row): the ornament rung's words at T1.._t, in
            // ladder order and without the empty rung, are the zones drawn (the shipped ladder none, border, band,
            // field draws the border from T2, the band from T3 and the field at T4, as the old fixed index did). A
            // rung word that names no zone of the chassis's ornament block is one notice and draws nothing.
            var zones = new List<string>();
            for (var t = GearGrammar.MinTier; t <= _t; t++)
                if (TierQuality.Word("ornament", t, details) is var w && w != NoOrnament && !zones.Contains(w)) zones.Add(w);
            foreach (var z in zones.Where(z => !OrnamentZones.Contains(z)))
                _notices.Add($"[looks] {key.Family}: ornament rung word '{z}' names no ornament zone ({string.Join(", ", OrnamentZones)}); it draws nothing");
            if (!zones.Any(OrnamentZones.Contains)) return lines;
            // The border's inset and the INK period are the shared engrave row's params.held (T54: one key per fact, the row
            // armor reads too); a library with no such numbers is one notice and no ornament, never a stand-in (D21).
            var held = details.Modules.TryGetValue("engrave", out var er) ? er.Held : null;
            var inset = held?["inset"] is JsonValue iv && iv.GetValueKind() == System.Text.Json.JsonValueKind.Number ? iv.GetValue<double>() : (double?)null;
            // The period is the row's [finest, coarsest] range (or one number); the held ornament draws at the finest.
            var period = held?["period"] switch
            {
                JsonArray pa when pa.Count > 0 && pa[0] is JsonValue p0 && p0.GetValueKind() == System.Text.Json.JsonValueKind.Number => p0.GetValue<double>(),
                JsonValue pv when pv.GetValueKind() == System.Text.Json.JsonValueKind.Number => pv.GetValue<double>(),
                _ => (double?)null,
            };
            if (inset is null || period is null)
            {
                _notices.Add($"[looks] {key.Family}: the detail library's engrave row has no held {(inset is null ? "inset" : "period")} (params.held); the ornament is not drawn");
                return lines;
            }
            void Add(string kind, string motif, string role, string selector, HeldRegion? region, double inset)
            {
                var host = region is null ? HostOf(selector, placed) : placed.FirstOrDefault(p => p.Slot == region.Part);
                if (host is null) return;
                // D137 (the owner's QUESTIONS 9, review2 N-S2-24 (4)): a band or field on the sign's part gives way to the
                // cartouche, so the row keeps spec 3.9.9.2's site ("the socket's band") and the sign still owns its own
                // surface. Read here, once, so every chassis written later partitions without an author's numbers.
                if (region is not null)
                {
                    var free = YieldToSign(region, _ch.Cartouche);
                    if (free is null)
                    {
                        _notices.Add(FormattableString.Invariant(
                            $"[looks] {key.Family}: the ornament {kind} on {region.Part} s {region.S0:0.00}-{region.S1:0.00} lies wholly under the sign's cartouche (D137); it is not drawn"));
                        return;
                    }
                    region = free;
                }
                var ps = new JsonObject { ["motif"] = motif, ["role"] = role };
                if (inset > 0) ps["inset"] = inset;
                if (region is not null) ps["s"] = new JsonArray(region.S0, region.S1);
                var at = region is null ? selector : $"face.{region.Face ?? "flat"}.*";
                var dc = new DetailCall("engrave", kind, host.Instance, at, _t, ps);
                emit("ornament", dc, null);
                var partId = PartId(host.Slot, host.Kind, host.Rung, 0);
                // The period follows the density law (H3; spec 3.7.3 item 1, TierQuality.Pitch): the engrave row's
                // finest period at T1, divided by the density row's d(t) after it, so a higher tier's ornament is a
                // finer pattern on the same region, never a larger one (tier is quality, not bulk).
                ink.Add(new HeldInk(partId, kind, motif, (float)(region?.S0 ?? 0), (float)(region?.S1 ?? 1), 0f, 1f, role,
                                    (float)TierQuality.Pitch(period.Value, _t, details), 1f) { Inset = (float)inset });
                lines.Add($"{kind}: engrave({kind}, {motif}, {role}) {BindWord(at)} {at}"
                          + (region is null ? "" : FormattableString.Invariant($" s {region.S0:0.00}-{region.S1:0.00}"))
                          + (inset > 0 ? FormattableString.Invariant($" inset {inset:0.000}") : ""));
            }
            if (zones.Contains("border")) Add("border", orn.BorderMotif, orn.BorderRole, orn.Border, null, inset.Value);
            if (zones.Contains("band") && orn.Band is { } band && orn.BandMotifs.Count > 0)
                Add("band", PickMotif(orn.BandMotifs, "band"), orn.BandRole, "", band, 0);
            if (zones.Contains("field") && orn.Field is { } field && orn.FieldMotifs.Count > 0)
                Add("field", PickMotif(orn.FieldMotifs, "field"), orn.FieldRole, "", field, 0);
            if (!key.Muted && TierQuality.On("inkBright", _t, details))
                Add("border", orn.BorderMotif, "ink.bright", orn.Border, null, inset.Value);
            return lines;
        }

        private string PickMotif(IReadOnlyList<string> motifs, string zone)
        {
            var h = LookHash.Hash01(string.Create(CultureInfo.InvariantCulture, $"{key.Family}:{key.Form}:{_t}:{key.Style}:ornament:{zone}"));
            return motifs[Math.Min(motifs.Count - 1, (int)Math.Floor(h * motifs.Count))];
        }

        // ---- 8. the outputs -----------------------------------------------------------------------------------------

        private List<HeldPart> ToHeldParts(Placed p)
        {
            var list = new List<HeldPart>(p.Parts.Count);
            for (var n = 0; n < p.Parts.Count; n++)
            {
                var id = PartId(p.Slot, p.Kind, p.Rung, n);
                // Keys sorted ordinally (T62): the part reaches the canonical text and the builder in one order whatever
                // order its kind's author wrote the keys in.
                var o = (JsonObject)Sorted(p.Parts[n]);
                o["id"] = id;
                list.Add(new HeldPart(id, p.Slot, p.Kind, p.Rung, p.Layer, o));
            }
            return list;
        }

        private HeldAnchors Anchors(List<Placed> placed)
        {
            var item = placed.Where(p => !IsPiece(p.Slot)).ToList();
            var tipX = item.Count == 0 ? 0 : item.Max(p => p.MaxX);
            HeldEdge? edge = null;
            if (_ch.Edge is { } er && item.FirstOrDefault(p => p.Slot == er.Part) is { } ep && tipX > 0)
            {
                var x0 = ep.MinX + er.S0 * (ep.MaxX - ep.MinX);
                var x1 = ep.MinX + er.S1 * (ep.MaxX - ep.MinX);
                edge = new HeldEdge((float)Round(tipX), (float)Round(x0 / tipX), (float)Round(x1 / tipX));
            }
            (float, float)? hum = null;
            var humPart = "";
            if (_ch.Hum is { } hr && item.FirstOrDefault(p => p.Slot == hr.Part) is { } hp)
            {
                hum = ((float)hr.S0, (float)hr.S1);
                humPart = PartId(hp.Slot, hp.Kind, hp.Rung, 0);
            }
            var display = new List<(float, float, float)>();
            if (_ch.Display is { } dr && item.FirstOrDefault(p => p.Slot == dr.Part) is { } dp)
                for (var k = 0; k <= 4; k++)
                {
                    var s = dr.S0 + (dr.S1 - dr.S0) * k / 4.0;
                    display.Add(((float)Round(dp.MinX + s * (dp.MaxX - dp.MinX)), 0f, 0f));
                }
            var cart = _ch.Cartouche;
            var cartPart = item.FirstOrDefault(p => p.Slot == cart.Part) is { } cp ? PartId(cp.Slot, cp.Kind, cp.Rung, 0) : "";
            var special = new List<(string, float, float, float)>();
            foreach (var name in _ch.Special.OrderBy(n => n, StringComparer.Ordinal))
                foreach (var p in item)
                    if (p.At.TryGetValue(name, out var v))
                    {
                        special.Add((name[(name.IndexOf('.') + 1)..], (float)v.X, (float)v.Y, (float)v.Z));
                        break;
                    }
            HeldFrame? throat = null;
            if (placed.FirstOrDefault(p => p.Slot == PieceSheath) is { } sh)
                foreach (var (name, v) in sh.At)
                    if (name.StartsWith("point.sheath.throat", StringComparison.Ordinal))
                    {
                        throat = new HeldFrame(((float)v.X, (float)v.Y, (float)v.Z), (1f, 0f, 0f));
                        break;
                    }
            return new HeldAnchors(GripOffX(key.Family, key.Form, key.GripSpan, weapons), edge, hum, humPart, display,
                                   (cartPart, (float)cart.S0, (float)cart.S1, (float)(_cls?.CartoucheR ?? cart.R)),
                                   special.OrderBy(x => x.Item1, StringComparer.Ordinal).ToArray())
            {
                SheathThroat = throat,
            };
        }

        private string StructureKey(List<Placed> placed, List<DetailCall> calls, Dictionary<string, List<DetailCall>> pieceCalls, string? stamp)
        {
            var tokens = new List<string>
            {
                "class=" + key.Family, "form=" + key.Form, string.Create(CultureInfo.InvariantCulture, $"tier={_t}"),
                "traits=" + key.Traits,
            };
            foreach (var p in placed) tokens.Add(p.Instance);
            void Calls(IEnumerable<DetailCall> list)
            {
                foreach (var c in list)
                {
                    tokens.Add($"{c.Module}({c.Variant})@{c.Selector}#1");
                    Calls(c.Children);
                }
            }
            Calls(calls);
            foreach (var slot in pieceCalls.Keys.OrderBy(k => k, StringComparer.Ordinal)) Calls(pieceCalls[slot]);
            if (stamp is not null) tokens.Add("stamp(" + stamp + ")@cartouche");
            tokens.Sort(StringComparer.Ordinal);
            return string.Join(' ', tokens);
        }

        private List<HeldSlotFacts> SentenceSlots(List<Placed> placed, Dictionary<string, List<(DetailCall Call, string Text)>> owned,
                                                  Dictionary<string, List<string>> pointFacts, List<string> ornamentLines,
                                                  ShapeProfile? profile, string? stamp, string? matClass, (float R, float S, float M)? finish)
        {
            var list = new List<HeldSlotFacts>();
            var order = Layers.Take(SlotLayers.Count).ToList();
            foreach (var p in placed.OrderBy(p => order.IndexOf(p.Layer)).ThenBy(p => _ch.MountOrder.ToList().IndexOf(p.Slot)))
            {
                var facts = new List<string>();
                if (_ch.BusinessEnd is { } be && be.Slots.Contains(p.Slot) && _cls is not null && _cls.Boxes.TryGetValue(p.Slot, out var bx))
                {
                    var len = TierQuality.Number("length", _t, details);
                    facts.Add(string.Create(CultureInfo.InvariantCulture,
                        $"L={p.L:0.000} ({bx.L(key.GripSpan):0.00}x{_form?.Factor ?? 1:0.00}x{len:0.00})"));
                }
                else if (p.Slot == _ch.MountOrder[0] && p.Parts.Count > 0)
                {
                    // The root: its length by grip span (D141) and where its root anchor sits on the item axis.
                    facts.Add(string.Create(CultureInfo.InvariantCulture, $"L={p.L:0.000} ({key.GripSpan})"));
                    if (p.At.TryGetValue(_ch.Root.Anchor, out var ra))
                        facts.Add(string.Create(CultureInfo.InvariantCulture, $"{_ch.Root.Anchor}@{ra.X:0.000}"));
                }
                else if (_overFacts.TryGetValue(p.Slot, out var of))
                    facts.AddRange(of);
                else if (p.Parts.Count > 0 && p.Row is not null && (_cls?.Boxes ?? _prop!.Boxes).ContainsKey(p.Slot))
                    // Every other kind with geometry prints its box length (the ricasso's 0.030 of spec 3.9.5's sentence).
                    facts.Add(string.Create(CultureInfo.InvariantCulture, $"L={p.L:0.000}"));
                if (p.Row?.Point is null && _sectionFacts.TryGetValue(p.Slot, out var sec))
                {
                    facts.Add(string.Create(CultureInfo.InvariantCulture, $"W={p.W:0.000}"));
                    facts.AddRange(sec);
                }
                if (pointFacts.TryGetValue(p.Slot, out var pf)) facts.AddRange(pf);
                if (p.Row?.Mirror is { } m) facts.Add("mirror " + m);
                if (_terminalFacts.TryGetValue(p.Slot, out var tf)) facts.Add(tf);   // H3: a kind with a terminal ladder prints its rung
                if (p.Row?.Echo is { } e) facts.Add(string.Create(CultureInfo.InvariantCulture, $"echo x{(int)e["count"]!.GetValue<double>()}"));
                foreach (var (name, _) in p.Row?.Style.OrderBy(kv => kv.Key, StringComparer.Ordinal) ?? Enumerable.Empty<KeyValuePair<string, HeldStyleRange>>())
                    facts.Add(string.Create(CultureInfo.InvariantCulture, $"{name}={Draw(name, p.Row!, p.Slot):0.0##}"));
                var mount = p.Row is null ? "(no row)"
                    : p.Row.Over is { } ov ? string.Create(CultureInfo.InvariantCulture, $"OVER {ov.Slot} +{ov.Offset:0.000} past {ov.Past:0.000}")
                    : $"ON {p.Row.Consumes}" + (p.Row.Seat.Value > 0 ? " seat " + SeatText(p.Row.Seat) : "");
                var mods = owned.TryGetValue(p.Slot, out var o) ? o.Select(x => x.Text).ToList() : [];
                list.Add(new HeldSlotFacts(p.Slot, p.Kind, p.Rung, p.Layer, mount, facts, mods));
            }
            foreach (var slot in owned.Keys.Where(k => k.Length == 0).ToList())
                list.Add(new HeldSlotFacts("", "", _t, "details", "", [], owned[slot].Select(x => x.Text).ToList()));
            if (ornamentLines.Count > 0)
                list.Add(new HeldSlotFacts("ornament", "", _t, "surface", "", ornamentLines, []));
            if (stamp is not null && profile is not null)
            {
                var cart = _ch.Cartouche;
                list.Add(new HeldSlotFacts("sign", key.Sign, _t, "surface", "",
                    [string.Create(CultureInfo.InvariantCulture,
                        $"stamp({stamp}) OVER face.{cart.Face ?? "flat"}.* on {cart.Part} s {cart.S0:0.00}-{cart.S1:0.00} R {(_cls?.CartoucheR ?? cart.R):0.000}")
                        + (profile.IsFallback ? " (marked)" : "")], []));
            }
            list.Add(new HeldSlotFacts("finish", matClass ?? "none", _t, "finish", "",
                [finish is { } f
                    ? string.Create(CultureInfo.InvariantCulture, $"rough {f.R:0.00} spec {f.S:0.00} metal {f.M:0.00}")
                    : "no finish row (see the notices)"], []));
            return list;
        }

        /// <summary>A module call as the sentence prints it: module(variant), its bind word and selector, its resolved
        /// params, the module row's held numbers it reads, and the ink.edge highlight a role-<c>ink.edge</c> module
        /// takes from the shared edgeHighlight row.</summary>
        private string CallText(DetailCall c, string? kitPlacement)
        {
            var sb = new System.Text.StringBuilder();
            if (kitPlacement is not null) sb.Append(kitPlacement).Append(": ");
            sb.Append(c.Module).Append('(').Append(c.Variant).Append(") ").Append(BindWord(c.Selector)).Append(' ').Append(c.Selector);
            foreach (var (k, v) in c.Params) sb.Append(' ').Append(k).Append('=').Append(v?.ToJsonString() ?? "null");
            if (details.Modules.TryGetValue(c.Module, out var row))
            {
                if (row.Variants.TryGetValue(c.Variant, out var vr))
                    foreach (var (k, v) in vr)
                        if (!SelectorParser.IsProse(k) && v is JsonValue) sb.Append(' ').Append(k).Append('=').Append(v.ToJsonString());
                if (row.Role == "ink.edge")
                {
                    var edgeRow = details.InkRoles.EdgeRow.StartsWith("tiers.", StringComparison.Ordinal) ? details.InkRoles.EdgeRow[6..] : details.InkRoles.EdgeRow;
                    sb.Append(TierQuality.On(edgeRow, _t, details)
                        ? string.Create(CultureInfo.InvariantCulture,
                            $" ink.edge {TierQuality.Number(edgeRow, "widthHeld", _t, details):0.000#} x{TierQuality.Number(edgeRow, "value", _t, details):0.00}")
                        : " ink.edge none");
                }
            }
            foreach (var ch in c.Children) sb.Append(" { ").Append(CallText(ch, null)).Append(" }");
            return sb.ToString();
        }
    }

    /// <summary>The bind word of a selector's anchor kind (D118: AT a point, ALONG an edge, path, seam or ring, OVER a face).</summary>
    internal static string BindWord(string selector)
        => GearGrammar.AnchorOf(selector.Split('.')[0]) is { } k ? GearGrammar.BindWords[(int)GearGrammar.BindOf(k)] : "AT";

    private static string SeatText(HeldSeat s)
        => string.Create(CultureInfo.InvariantCulture, $"{s.Value:0.###}{s.Unit}");

    /// <summary>A seat in tiles (spec 3.9.6): a number is tiles; R a fraction of the part's own radius (half of
    /// min(T, W), the scalar rule of 3.9.12.3), D of its depth (T), L of its length.</summary>
    private static double SeatTiles(HeldSeat s, double l, double w, double t) => s.Unit switch
    {
        null => s.Value,
        "R" => s.Value * Math.Min(t, w) / 2,
        "D" => s.Value * t,
        _ => s.Value * l,
    };

    // ---- the one geometric operation (spec 3.9.12.3): place and scale, mirror, echo ----------------------------------

    /// <summary>Six decimals (a micron of a tile), and never a negative zero, so a mirrored 0 prints as 0 and the
    /// canonical text of a mirrored part cannot differ from an equal unmirrored one by a sign that means nothing.</summary>
    private static double Round(double v) => Math.Round(v, 6, MidpointRounding.AwayFromZero) + 0.0;

    /// <summary>
    /// The x-extent of the parts that stand on the line (y, z) parallel to the item axis: a part whose rotated footprint
    /// contains the point (a loft whose centreline and profile do). The seat rule's measure; all parts when none does.
    /// </summary>
    private static (double Min, double Max) AxisBounds(List<JsonObject> parts, double y, double z)
    {
        var on = parts.Where(p => OnLine(p, y, z)).ToList();
        if (on.Count == 0) on = parts;
        return (on.Min(p => XBounds(p).Min), on.Max(p => XBounds(p).Max));
    }

    private static bool OnLine(JsonObject p, double y, double z)
    {
        if ((string?)p["kind"] == "loft" && p["ctrl"] is JsonArray ctrl && p["prof"] is JsonArray prof)
        {
            var a = prof.Max(st => Math.Abs(st![1]!.GetValue<double>()));
            var b = prof.Max(st => Math.Abs(st![2]!.GetValue<double>()));
            return ctrl.All(c => Math.Abs(Num3(c)[1] - y) <= a + 1e-9 && Math.Abs(Num3(c)[2] - z) <= b + 1e-9);
        }
        var c0 = Num3(p["center"]);
        var r = Rotation(p["rot"] is JsonArray ? Num3(p["rot"]) : [0, 0, 0]);
        double ey, ez;
        if ((string?)p["kind"] == "facet")
        {
            var rad = p["radius"]?.GetValue<double>() ?? 0;
            var hd = p["halfDepth"]?.GetValue<double>() ?? 0;
            ey = Math.Abs(r[1, 0]) * rad + Math.Abs(r[1, 1]) * hd + Math.Abs(r[1, 2]) * rad;
            ez = Math.Abs(r[2, 0]) * rad + Math.Abs(r[2, 1]) * hd + Math.Abs(r[2, 2]) * rad;
        }
        else
        {
            var h = Num3(p["half"] ?? p["radii"]);
            ey = Math.Abs(r[1, 0]) * h[0] + Math.Abs(r[1, 1]) * h[1] + Math.Abs(r[1, 2]) * h[2];
            ez = Math.Abs(r[2, 0]) * h[0] + Math.Abs(r[2, 1]) * h[1] + Math.Abs(r[2, 2]) * h[2];
        }
        return Math.Abs(c0[1] - y) <= ey + 1e-9 && Math.Abs(c0[2] - z) <= ez + 1e-9;
    }

    private static JsonArray Vec(double x, double y, double z) => new(Round(x), Round(y), Round(z));

    private static double[] Num3(JsonNode? n)
        => n is JsonArray a && a.Count == 3 ? [a[0]!.GetValue<double>(), a[1]!.GetValue<double>(), a[2]!.GetValue<double>()] : [0, 0, 0];

    /// <summary>The rotation of a part's Euler degrees, applied X, then Y, then Z (R = Rz Ry Rx).</summary>
    private static double[,] Rotation(double[] rotDeg)
    {
        var (a, b, c) = (rotDeg[0] * Math.PI / 180, rotDeg[1] * Math.PI / 180, rotDeg[2] * Math.PI / 180);
        double[,] rx = { { 1, 0, 0 }, { 0, Math.Cos(a), -Math.Sin(a) }, { 0, Math.Sin(a), Math.Cos(a) } };
        double[,] ry = { { Math.Cos(b), 0, Math.Sin(b) }, { 0, 1, 0 }, { -Math.Sin(b), 0, Math.Cos(b) } };
        double[,] rz = { { Math.Cos(c), -Math.Sin(c), 0 }, { Math.Sin(c), Math.Cos(c), 0 }, { 0, 0, 1 } };
        return Mul(rz, Mul(ry, rx));
    }

    private static double[,] Mul(double[,] p, double[,] q)
    {
        var r = new double[3, 3];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                for (var k = 0; k < 3; k++) r[i, j] += p[i, k] * q[k, j];
        return r;
    }

    /// <summary>The slot axis (0 L/x, 1 T/y, 2 W/z) a part's local axis lies closest to after its rotation.</summary>
    private static int ClosestAxis(double[,] r, int local)
    {
        var best = 0;
        for (var i = 1; i < 3; i++)
            if (Math.Abs(r[i, local]) > Math.Abs(r[best, local])) best = i;
        return best;
    }

    /// <summary>
    /// The scaling rule (spec 3.9.12.3), the whole of the geometry a kind gets from its slot: centres x of L, y of T, z
    /// of W; a half-size or radius on each LOCAL axis by the factor of the slot axis it lies closest to after the part's
    /// rotation; a scalar size (bevel, a facet's radius) by min(T, W); a centreline isotropically by L; a loft's profile a
    /// by T and b by W; a facet's depth by its local Y axis's factor. Every other key is copied unchanged.
    ///
    /// THE TIER BEVEL LAW (H3; PROPOSAL 3.5 "bevel 0.45 to 0.15 of the thin half"; PLAN 2.4's <c>ScalePart</c> row): a
    /// part that writes <c>"bevelLaw": f</c> instead of a <c>bevel</c> number takes its bevel from the tier law
    /// (<c>gear-details.json</c> <c>tiers.bevel</c>, read through <see cref="TierQuality"/>, <paramref name="tierBevel"/>)
    /// times its own relative base f, MEASURED ON ITS OWN THINNEST HALF after the slot scaling (the smallest of its
    /// scaled <c>half</c> or <c>radii</c>): a standard slab (f 1) is 0.45 of its thin half at T1 and 0.15 at T4, so a
    /// round fillet leaves 55-85% of the thinnest face flat and tier reads as a crisper edge, never as bulk. The old
    /// fraction-of-min(T, W) is wrong for that purpose because a thin quillon arm in a thick slot box got a bevel wider
    /// than its own half (0.35-0.94 of it, PROPOSAL 3.8's guard sections: the "bubble letter" read). The key is opt-in
    /// so every shipped row keeps its bytes until its own row moves it (H6 writes the sword_1h guards at the law); the
    /// absolute <c>bevel</c> the builder reads is written here and <c>bevelLaw</c> removed, so the builder, the
    /// canonical text and the mesh key see one number and the law has this one reader. A part that writes both keys is
    /// refused at load (<see cref="WeaponPartsConfig"/>), never silently resolved one way.
    /// </summary>
    private static JsonObject ScalePart(JsonObject src, double l, double t, double w, double tierBevel)
    {
        var f = new[] { l, t, w };
        var minTW = Math.Min(t, w);
        var o = (JsonObject)src.DeepClone();
        var rot = o["rot"] is JsonArray ? Num3(o["rot"]) : [0, 0, 0];
        var r = Rotation(rot);
        if (o["center"] is JsonArray) { var c = Num3(o["center"]); o["center"] = Vec(c[0] * l, c[1] * t, c[2] * w); }
        foreach (var k in new[] { "half", "radii" })
            if (o[k] is JsonArray)
            {
                var h = Num3(o[k]);
                o[k] = Vec(h[0] * f[ClosestAxis(r, 0)], h[1] * f[ClosestAxis(r, 1)], h[2] * f[ClosestAxis(r, 2)]);
            }
        foreach (var k in new[] { "bevel", "radius" })
            if (o[k] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number) o[k] = Round(v.GetValue<double>() * minTW);
        if (o["halfDepth"] is JsonValue hd && hd.GetValueKind() == System.Text.Json.JsonValueKind.Number)
            o["halfDepth"] = Round(hd.GetValue<double>() * f[ClosestAxis(r, 1)]);
        if (o["ctrl"] is JsonArray ctrl)
            o["ctrl"] = new JsonArray(ctrl.Select(p => (JsonNode)Vec(Num3(p)[0] * l, Num3(p)[1] * l, Num3(p)[2] * l)).ToArray());
        if (o["prof"] is JsonArray prof)
            o["prof"] = new JsonArray(prof.Select(p => (JsonNode)Vec(p![0]!.GetValue<double>(), p[1]!.GetValue<double>() * t, p[2]!.GetValue<double>() * w)).ToArray());
        if (o["bevelLaw"] is JsonValue bl && bl.GetValueKind() == System.Text.Json.JsonValueKind.Number)
        {
            o.Remove("bevelLaw");
            if (ThinnestHalf(o) is { } thin) o["bevel"] = Round(tierBevel * bl.GetValue<double>() * thin);
        }
        return o;
    }

    /// <summary>A scaled part's thinnest half-size in tiles (the bevel law's measure): the smallest of its <c>half</c>
    /// or <c>radii</c> components; null for a part with neither (a loft or a facet, which carry no slab bevel; the
    /// loader refuses <c>bevelLaw</c> on them, so null is never reached from a valid row).</summary>
    public static double? ThinnestHalf(JsonObject scaled)
        => (scaled["half"] ?? scaled["radii"]) is JsonArray h ? Num3(h).Min() : null;

    /// <summary>A part's extent along the item axis (x), in its own frame, from its rotated half-sizes: the seat rule's
    /// measure of where a kind's root face is. For a loft, its centreline's span.</summary>
    private static (double Min, double Max) XBounds(JsonObject p)
    {
        var kind = (string?)p["kind"];
        if (kind == "loft" && p["ctrl"] is JsonArray ctrl)
        {
            var xs = ctrl.Select(c => Num3(c)[0]).ToArray();
            return (xs.Min(), xs.Max());
        }
        var c0 = Num3(p["center"]);
        var r = Rotation(p["rot"] is JsonArray ? Num3(p["rot"]) : [0, 0, 0]);
        double ext;
        if (kind == "facet")
        {
            var rad = p["radius"]?.GetValue<double>() ?? 0;
            var hd = p["halfDepth"]?.GetValue<double>() ?? 0;
            ext = Math.Abs(r[0, 0]) * rad + Math.Abs(r[0, 1]) * hd + Math.Abs(r[0, 2]) * rad;
        }
        else
        {
            var h = Num3(p["half"] ?? p["radii"]);
            ext = Math.Abs(r[0, 0]) * h[0] + Math.Abs(r[0, 1]) * h[1] + Math.Abs(r[0, 2]) * h[2];
        }
        return (c0[0] - ext, c0[0] + ext);
    }

    private static JsonObject Translate(JsonObject src, (double X, double Y, double Z) d)
    {
        var o = (JsonObject)src.DeepClone();
        if (o["center"] is JsonArray) { var c = Num3(o["center"]); o["center"] = Vec(c[0] + d.X, c[1] + d.Y, c[2] + d.Z); }
        if (o["ctrl"] is JsonArray ctrl)
            o["ctrl"] = new JsonArray(ctrl.Select(p => { var v = Num3(p); return (JsonNode)Vec(v[0] + d.X, v[1] + d.Y, v[2] + d.Z); }).ToArray());
        return o;
    }

    /// <summary>A part on the mirror plane (centre and centreline at 0 on the plane's axis) is its own mirror and is
    /// not doubled.</summary>
    private static bool OnMirrorPlane(JsonObject p, int axis)
    {
        if (p["ctrl"] is JsonArray ctrl) return ctrl.All(c => Math.Abs(Num3(c)[axis]) < 1e-12);
        return Math.Abs(Num3(p["center"])[axis]) < 1e-12;
    }

    /// <summary>The mirror across the plane whose normal is item-frame axis <paramref name="axis"/> (H3: one rule for
    /// every plane row): that coordinate negated on the centre and the centreline, and the rotations about the two
    /// OTHER axes negated (M R_a M = R_a about the normal; M R_b M = R_b^-1 for b in the plane). For z this is exactly
    /// the shipped flat-of-the-blade mirror (rot x and y negated, z kept), byte for byte.</summary>
    private static JsonObject Mirror(JsonObject src, int axis)
    {
        var o = (JsonObject)src.DeepClone();
        o["id"] = (string?)src["id"] + ".m";
        double[] Flip(double[] v) { var w = (double[])v.Clone(); w[axis] = -w[axis]; return w; }
        if (o["center"] is JsonArray) { var c = Flip(Num3(o["center"])); o["center"] = Vec(c[0], c[1], c[2]); }
        if (o["rot"] is JsonArray)
        {
            var rr = Num3(o["rot"]);
            for (var i = 0; i < 3; i++) if (i != axis) rr[i] = -rr[i];
            o["rot"] = Vec(rr[0], rr[1], rr[2]);
        }
        if (o["ctrl"] is JsonArray ctrl)
            o["ctrl"] = new JsonArray(ctrl.Select(p => { var v = Flip(Num3(p)); return (JsonNode)Vec(v[0], v[1], v[2]); }).ToArray());
        return o;
    }

    /// <summary>An even-step echo about the item axis (symmetry is an operator, spec 3.7.3 item 10): the centre turned by
    /// <paramref name="deg"/> about X and the part's own rotation about X advanced with it.</summary>
    private static JsonObject EchoX(JsonObject src, double deg)
    {
        var o = (JsonObject)src.DeepClone();
        var a = deg * Math.PI / 180;
        o["id"] = string.Create(CultureInfo.InvariantCulture, $"{(string?)src["id"]}.e{deg:0}");
        var c = Num3(o["center"]);
        o["center"] = Vec(c[0], c[1] * Math.Cos(a) - c[2] * Math.Sin(a), c[1] * Math.Sin(a) + c[2] * Math.Cos(a));
        var rr = o["rot"] is JsonArray ? Num3(o["rot"]) : [0, 0, 0];
        o["rot"] = Vec(rr[0] + deg, rr[1], rr[2]);
        return o;
    }

    /// <summary>
    /// The canonical text (spec 3.9.5): the held recipe's hash input, a pure function of the composition. Every placed
    /// part's JSON in mount order, every resolved call (children nested), every INK record, the anchors, the sign's profile
    /// numbers (RW fix 11: visual-rows.json is not in the cache key's registry, so the profile reaches every key through
    /// this text), the separate pieces, the structure key and the finish; invariant culture throughout.
    /// </summary>
    private static string Canonical(HeldSpec spec, int grammarVersion)
    {
        var sb = new System.Text.StringBuilder();
        var k = spec.Key;
        sb.Append(CultureInfo.InvariantCulture, $"held g={grammarVersion} {k.Family}|{k.Form}|{k.GripSpan}|T{k.Tier}|{k.Traits}|{k.Sign}|{k.Material}|s{k.Style}|m{(k.Muted ? 1 : 0)}\n");
        foreach (var p in spec.Parts) sb.Append("part ").Append(p.Layer).Append(' ').Append(Sorted(p.Part).ToJsonString()).Append('\n');
        void Calls(IEnumerable<DetailCall> list, string indent)
        {
            foreach (var c in list)
            {
                sb.Append(indent).Append("call ").Append(c.HostId).Append(' ').Append(c.Module).Append(' ').Append(c.Variant)
                  .Append(' ').Append(c.Selector).Append(CultureInfo.InvariantCulture, $" from={c.FromTier} ").Append(Sorted(c.Params).ToJsonString()).Append('\n');
                Calls(c.Children, indent + "  ");
            }
        }
        Calls(spec.Calls, "");
        foreach (var i in spec.Ink)
            sb.Append(CultureInfo.InvariantCulture, $"ink {i.PartId} {i.Kind} {i.PatternOrMotif} {i.S0:R} {i.S1:R} {i.V0:R} {i.V1:R} {i.Role} {i.Period:R} {i.Contrast:R} {i.Inset:R}\n");
        var a = spec.Anchors;
        sb.Append(CultureInfo.InvariantCulture, $"anchors off={(a.GripOffX is { } g ? g.ToString("R", CultureInfo.InvariantCulture) : "none")}");
        sb.Append(CultureInfo.InvariantCulture, $" edge={(a.Edge is { } e ? $"{e.Length:R},{e.EdgeFrom:R},{e.EdgeTo:R}" : "none")}");
        sb.Append(CultureInfo.InvariantCulture, $" hum={(a.Hum is { } h ? $"{h.S0:R},{h.S1:R}@{a.HumPart}" : "none")}");
        sb.Append(" display=").Append(string.Join(";", a.DisplayPath.Select(d => string.Create(CultureInfo.InvariantCulture, $"{d.X:R},{d.Y:R},{d.Z:R}"))));
        sb.Append(CultureInfo.InvariantCulture, $" cartouche={a.Cartouche.Part},{a.Cartouche.S0:R},{a.Cartouche.S1:R},{a.Cartouche.R:R}");
        sb.Append(" special=").Append(string.Join(";", a.Special.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Name}:{x.X:R},{x.Y:R},{x.Z:R}"))));
        if (a.SheathThroat is { } st) sb.Append(CultureInfo.InvariantCulture, $" throat={st.At.X:R},{st.At.Y:R},{st.At.Z:R}");
        sb.Append('\n');
        if (spec.SignProfile is { } sp)
            sb.Append(CultureInfo.InvariantCulture,
                $"sign {sp.Name} facets={sp.Facets} ripple={sp.Ripple:R} rippleFreq={sp.RippleFreq} streaks={sp.Streaks} serration={sp.Serration:R} edgeSerration={sp.EdgeSerration:R} ribs={sp.Ribs} frontWidth={sp.FrontWidth:R} fallback={(sp.IsFallback ? 1 : 0)}\n");
        foreach (var piece in spec.Pieces)
        {
            sb.Append("piece ").Append(piece.Name).Append('\n');
            foreach (var p in piece.Parts) sb.Append("  part ").Append(Sorted(p.Part).ToJsonString()).Append('\n');
            Calls(piece.Calls, "  ");
        }
        foreach (var s in spec.Slots.Where(s => s.Slot is "finish" or "sign")) sb.Append(s.Slot).Append(' ').Append(string.Join(' ', s.Facts)).Append('\n');
        sb.Append("struct ").Append(spec.StructureKey).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// A deep copy with every object's keys in ordinal order (arrays keep their order: a list is ordered data). The one
    /// normaliser of a JSON value that reaches a key or a hash (T62): a kind's author may write <c>center</c> before or
    /// after <c>half</c>, and the composition must not know.
    /// </summary>
    internal static JsonNode Sorted(JsonNode node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                                        .Select(kv => KeyValuePair.Create(kv.Key, kv.Value is null ? null : Sorted(kv.Value)))),
        JsonArray a => new JsonArray(a.Select(x => x is null ? null : Sorted(x)).ToArray()),
        _ => node.DeepClone(),
    };

    /// <summary>The short hash the sentence prints for the structure key: the low 32 bits of its FNV-1a 64.</summary>
    public static uint StructHash(HeldSpec spec) => (uint)(LookHash.Fnv1a64(spec.StructureKey) & 0xFFFFFFFFu);


    /// <summary>
    /// The arrow a bow shoots (D147; RW fix 10): a look of its own, composed from the bow's: Family and Form <c>arrow</c>,
    /// the bow's <see cref="HeldLook.Grammar"/> and <see cref="HeldLook.Step"/>, the bow's traits that have a row in the
    /// arrow sub-chassis's <c>traits</c> (<c>precision</c> gives the bodkin), Sign "", Variant 0, and its material from the
    /// arrow class row (configuration names its own, as a prop does, DAT-11). Its own <see cref="HeldLook.MeshKey"/> is
    /// the arrow's key: there is no second spelling ("the bow's key with |arrow", spec 5.14.5, amended). WE3d's.
    /// </summary>
    public static HeldLook ArrowOf(HeldLook bow, WeaponModelsCatalog weapons)
        => throw new NotImplementedException("HeldGrammar.ArrowOf is WE3d's (people spec 14.1.5, D147); SC-WE0 froze its signature (RW fix 10)");

    // ==== the grammar's lints (T77, RW's [WE1] items; spec 3.9.12, 11.4.2) ============================================

    /// <summary>
    /// The grammar's cross-checks over weapon-models.json's chassis rows and the weapon-parts rows together (the catalog
    /// runs them at load; any error refuses the composed path, the legacy models unaffected). One line per breach,
    /// naming the row:
    /// <list type="bullet">
    /// <item>every chassis row is WELL FORMED (T77; D132: the chassis are data, so a sixth is a row): stations, slots and
    ///   mount order (each slot once, the same set), every slot in one layer, a four-cell ladder for every slot, its
    ///   regions on its slots, a root anchor, <c>firstPerson</c>; a business end that names no grip and no fittings slot
    ///   of the item (RW fix 5; a separate piece covering the business end, the sheath, follows it) and is present
    ///   wherever a form factor other than 1 exists;</item>
    /// <item>the files against the chassis rows (RW's answer 5): a chassis row with no parts file, a parts file with no
    ///   chassis row (and no subOf parent);</item>
    /// <item>the cross-file rules (<see cref="WeaponPartsConfig.LintRows"/>);</item>
    /// <item>classes: a known chassis, boxes on its slots, at most 3 ladder CELLS of departure (RW fix 3), signature parts
    ///   on its slots (RW fix 1), <c>standard</c> a non-latent form of the class (RW fix 4), a presentation class never a
    ///   combat class (W5);</item>
    /// <item>forms and traits: a known class, slots of the chassis, kind rows that exist, a floor kind inside the slot's
    ///   ladder (RW fix 2 step 4);</item>
    /// <item>kinds: a slot of the chassis; a seat on an anchor a kind mounted EARLIER publishes, or the root's on the
    ///   chassis frame, and a kind with geometry seated on a station anchor (LayerOrderHolds, RW fix 20, as amended:
    ///   mount order for parts, and every binding of a kind on an anchor published by a kind of its own or an inner layer);
    ///   every <c>$style</c> with a range (RW fix 6); no part rotated within 5 degrees of 45 between two slot axes of
    ///   different factors on any class box (<c>KindRotationsKeepAxes</c>);</item>
    /// <item>the held prefix law's data half (T96): along a slot's ladder each rung's kind publishes every anchor the
    ///   previous rung's kind published, and no <c>until</c> exists (the bindings have no such key by construction);</item>
    /// <item>every chassis <c>details</c> call binds an anchor some kind of the chassis publishes (load error otherwise),
    ///   when the chassis has kinds;</item>
    /// <item><c>GripSpanTwoIsDerived</c> (RW fix 16): a grip span two's grip reaches -(spacing + hand.width / 2 +
    ///   hand.margin) within 0.001;</item>
    /// <item>the sign overrides (W4, RW fix 17) inside the chassis's bounds, and only on a chassis with bounds.</item>
    /// </list>
    /// Pure; the shipped files give an empty list.
    /// </summary>
    public static IReadOnlyList<string> LintGrammar(WeaponModelsCatalog cat)
    {
        ArgumentNullException.ThrowIfNull(cat);
        var e = new List<string>();
        var parts = cat.Parts;
        if (parts is null) return ["no weapon-parts rows are loaded"];
        e.AddRange(parts.LintRows());
        foreach (var ch in cat.ChassisRows) LintChassis(ch, parts, e);
        // RW's answer 5: files against chassis rows.
        foreach (var ch in cat.ChassisRows.Where(c => c.SubOf is null))
            if (parts.FileOf(ch.Id) is null)
                e.Add($"chassis.{ch.Id}: no {WeaponPartsConfig.FilePrefix}{ch.Id}{WeaponPartsConfig.FileSuffix} (every chassis row has its file)");
        // The shared file (H3) is the one file of the family with no chassis row: it holds the slot purposes and the
        // kinds shared by purpose, which every chassis reads, so it is never an orphan.
        foreach (var f in parts.Files.Where(f => f.Chassis != WeaponPartsConfig.SharedChassis))
            if (!cat.Chassis.ContainsKey(f.Chassis) && cat.ChassisRows.All(c => c.SubOf != f.Chassis))
                e.Add($"{f.FileName}: no chassis row '{f.Chassis}' in {WeaponModelsCatalog.FileName} (orphan rows are never read)");
        foreach (var f in parts.Files)
        {
            // The chassis-free rules of a kind row (its parts' surface roles, its mirror plane) hold for every file,
            // the shared one included; they are judged once per row, wherever the row is written.
            foreach (var k in f.Kinds) LintKindRow(cat, f, k, e);
            // A kind shared by purpose must be reachable: some chassis slot serves its purpose (an orphan row is never
            // read). Its seat, anchors, bindings and mount order are judged below, in each chassis slot it fills.
            if (f.Chassis == WeaponPartsConfig.SharedChassis)
            {
                foreach (var k in f.Kinds.Where(k => parts.SlotsOfPurpose(k.Slot).Count == 0))
                    e.Add($"{f.FileName} kinds.{k.Key}: no slot of any chassis serves the purpose '{k.Slot}' (slotPurposes), so the kind is never read");
                continue;
            }
            if (!cat.Chassis.TryGetValue(f.Chassis, out var ch)) continue;
            var shared = SharedKindsIn(parts, ch, f);
            var reach = f.Kinds.Concat(shared.Select(s => s.At)).ToArray();
            foreach (var c in f.Classes) LintClass(cat, ch, f, c, reach, e);
            foreach (var form in f.Forms.Concat(f.LatentForms)) LintForm(parts, ch, f, form, e);
            foreach (var t in f.Traits) LintTrait(parts, ch, f, t, e);
            foreach (var k in f.Kinds) LintKind(ch, f, k, reach, $"{f.FileName} kinds.{k.Key}", e);
            // Review finding 2: a shared kind is linted as the row the composer places in each slot it fills (its key and
            // slot the slot's), against this chassis's own kinds, so its seat must find an anchor a kind mounted before
            // it publishes HERE, on every chassis of its purpose, exactly as a chassis's own row must.
            foreach (var (row, at) in shared)
                LintKind(ch, f, at, reach, $"{WeaponPartsConfig.FilePrefix}{WeaponPartsConfig.SharedChassis}{WeaponPartsConfig.FileSuffix} kinds.{row.Key} (as {ch.Id} {at.Key})", e);
            LintPrefix(parts, ch, f, e);
            if (f.Kinds.Count > 0)
            {
                var published = f.Kinds.SelectMany(k => k.Publishes).Distinct(StringComparer.Ordinal).ToArray();
                foreach (var (d, i) in ch.Details.Select((d, i) => (d, i)))
                {
                    var at = d.Call?.At ?? d.Kit!.At;
                    if (SelectorParser.Bind(at, published, out var err) is not { Count: > 0 })
                        e.Add($"chassis.{ch.Id}.details[{i}]: '{at}' binds no anchor a kind of {f.FileName} publishes{(err is null ? "" : " (" + err + ")")}");
                }
            }
            foreach (var s in f.Signs)
            {
                if (ch.SignBounds is not { } b) { e.Add($"{f.FileName} signs.{s.Word}: chassis '{ch.Id}' has no sign bounds, so it takes no sign override (W4)"); continue; }
                void In(double? v, (double Min, double Max) r, string name)
                {
                    if (v is { } x && (x < r.Min - 1e-9 || x > r.Max + 1e-9))
                        e.Add($"{f.FileName} signs.{s.Word}.{name}: {x.ToString(CultureInfo.InvariantCulture)} is outside {r.Min.ToString(CultureInfo.InvariantCulture)}-{r.Max.ToString(CultureInfo.InvariantCulture)} (D185)");
                }
                In(s.Depth, b.Depth, "depth");
                In(s.Elong, b.Elong, "elong");
                In(s.Inner, b.Inner, "inner");
            }
        }
        return e;
    }

    private static void LintChassis(ChassisRow ch, WeaponPartsConfig parts, List<string> e)
    {
        var p = "chassis." + ch.Id;
        if (ch.Stations.Count == 0 || ch.Stations.Distinct(StringComparer.Ordinal).Count() != ch.Stations.Count)
            e.Add($"{p}.stations: at least one, each once");
        if (!ch.Stations.Contains("main") && ch.Root.Anchor != "point.board")
            e.Add($"{p}.stations: no 'main' station (the main fist is the item frame's origin)");
        if (ch.Slots.Distinct(StringComparer.Ordinal).Count() != ch.Slots.Count) e.Add($"{p}.slots: a slot named twice");
        if (!ch.MountOrder.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(ch.Slots.OrderBy(x => x, StringComparer.Ordinal)))
            e.Add($"{p}.mountOrder: it must hold every slot exactly once");
        foreach (var s in ch.Slots)
        {
            if (!ch.LayerOfSlot.ContainsKey(s)) e.Add($"{p}.layers: slot '{s}' has no layer");
            if (!ch.Ladder.ContainsKey(s)) e.Add($"{p}.ladder: slot '{s}' has no ladder");
        }
        foreach (var s in ch.LayerOfSlot.Keys.Concat(ch.Ladder.Keys).Where(s => !ch.Slots.Contains(s)).Distinct(StringComparer.Ordinal))
            e.Add($"{p}: '{s}' is not one of its slots");
        foreach (var (name, r) in new[] { ("hum", ch.Hum), ("display", ch.Display), ("edge", ch.Edge), ("ornament.band", ch.Ornament?.Band), ("ornament.field", ch.Ornament?.Field) })
            if (r is not null && !ch.Slots.Contains(r.Part)) e.Add($"{p}.{name}.part: '{r.Part}' is not one of its slots");
        if (!ch.Slots.Contains(ch.Cartouche.Part)) e.Add($"{p}.cartouche.part: '{ch.Cartouche.Part}' is not one of its slots");
        if (SelectorParser.ParseAt(ch.Root.Anchor, out var rerr) is null) e.Add($"{p}.root.anchor: {rerr}");
        if (ch.BusinessEnd is { } be)
        {
            if (!ch.Stations.Contains(be.FromStation)) e.Add($"{p}.businessEnd.fromStation: '{be.FromStation}' is not a station");
            foreach (var s in be.Slots)
            {
                if (!ch.Slots.Contains(s)) { e.Add($"{p}.businessEnd: '{s}' is not one of its slots"); continue; }
                // RW fix 5: the grip and the item's fittings never scale; a separate piece that covers the business end
                // (the sheath, D184) must follow it, or the blade would leave its scabbard at T4.
                if (s == ch.MountOrder[0] && ch.Root.AtHand) e.Add($"{p}.businessEnd: the grip '{s}' never scales (RW fix 5)");
                if (ch.LayerOfSlot.TryGetValue(s, out var ly) && ly == "fittings" && parts.PieceOf(s) is null)
                    e.Add($"{p}.businessEnd: the fittings slot '{s}' never scales (RW fix 5)");
            }
        }
        foreach (var w in ch.Special)
            if (SelectorParser.ParseAt(w, out var serr) is null) e.Add($"{p}.special: {serr}");
    }

    /// <summary>
    /// The kinds shared by purpose that a chassis file reaches (H3; review finding 2): for every slot of the chassis whose
    /// purpose has a shared kind the file does not override with its own row, AND whose rows can name that kind word
    /// there (<see cref="SlotNames"/>), the shared row (<c>end-cap.knob</c>) and the row as the composer places it in
    /// that slot (<c>pommel.knob</c>, slot <c>pommel</c>). Empty for a chassis file with no classes and no kinds: nothing
    /// composes there yet (its rows are a later row's), so there is no mount order to seat a shared kind against.
    ///
    /// WHY ONLY WHERE A SLOT CAN NAME IT (H6; requests H6-3, H9a-5 item 1, H9b-4; review2 N-S2-12/13): a kind shared
    /// by purpose is shared WHERE IT IS USED (VAS: share by purpose and design, not by name). The composer places a kind
    /// in a slot only when that slot's chassis ladder, a class departure or signature part, a form or a trait row names
    /// its word, so a shared end cap that no hafted or pole row names is never placed on a hafted butt, and judging its
    /// seat there refused a valid catalog the moment those chassis gained rows (a bladed-seated knob has no pommelSeat on
    /// a haft). A slot that DOES name it is linted exactly as before (seat, anchors, bindings, mount order), so a real
    /// end cap shared by the pole butt and the bladed pommel is still judged on both. The chassis-free rules of the
    /// shared row (its surfaces, its mirror plane) and the orphan rule are judged once per row, outside this list.
    /// </summary>
    internal static IReadOnlyList<(HeldKindRow Row, HeldKindRow At)> SharedKindsIn(WeaponPartsConfig parts, ChassisRow ch, WeaponPartsFile f)
    {
        if ((f.Classes.Count == 0 && f.Kinds.Count == 0) || parts.FileOf(WeaponPartsConfig.SharedChassis) is not { } sf) return [];
        var list = new List<(HeldKindRow, HeldKindRow)>();
        foreach (var slot in ch.Slots)
        {
            if (parts.PurposeOf(slot) is not { } purpose) continue;
            foreach (var k in sf.Kinds.Where(k => k.Slot == purpose))
                if (f.Kinds.All(x => x.Key != KindKey(slot, k.Kind)) && SlotNames(ch, f, slot, k.Kind))
                    list.Add((k, k with { Key = KindKey(slot, k.Kind), Slot = slot }));
        }
        return list;
    }

    /// <summary>Whether a chassis file's rows can name <paramref name="kind"/> in <paramref name="slot"/>: the chassis's
    /// default ladder at that slot, a class's ladder departure or signature part in that slot, a form's kind for that
    /// slot (latent forms included), a trait row's kind on that slot, or a prop's kind on that slot. These are every
    /// place the composer reads a kind word from (<see cref="Compose"/>'s steps 1-4; <see cref="KindOf"/> reads a prop's
    /// kinds FIRST), so a kind no row names there can never be placed there. Request H6r-2: this list was a hand copy
    /// that omitted the prop branch, so a shared kind only a prop named went unjudged by <see cref="SharedKindsIn"/>
    /// (its seat, anchors, bindings and mount order never linted); no shipped row meets it today (every parts file has 0
    /// props), so nothing shipped moves.</summary>
    internal static bool SlotNames(ChassisRow ch, WeaponPartsFile f, string slot, string kind)
        => (ch.Ladder.TryGetValue(slot, out var rungs) && rungs.Contains(kind, StringComparer.Ordinal))
           || f.Classes.Any(c => (c.Ladder.TryGetValue(slot, out var dep) && dep.Values.Contains(kind, StringComparer.Ordinal))
                                 || c.Signature.SelectMany(s => s.Parts).Any(p => p.Slot == slot && p.Kind == kind))
           || f.Forms.Concat(f.LatentForms).Any(m => m.Kinds.TryGetValue(slot, out var w) && w == kind)
           || f.Traits.Any(t => t.Slot == slot && t.Kind == kind)
           || f.Props.Any(pr => pr.Kinds.TryGetValue(slot, out var pk) && pk == kind);

    private static void LintClass(WeaponModelsCatalog cat, ChassisRow ch, WeaponPartsFile f, HeldClassRow c, IReadOnlyList<HeldKindRow> kinds, List<string> e)
    {
        var p = $"{f.FileName} classes.{c.Id}";
        foreach (var s in c.Boxes.Keys.Concat(c.Surfaces.Keys).Concat(c.SurfaceChoices.Keys).Concat(c.Ladder.Keys).Where(s => !ch.Slots.Contains(s)).Distinct(StringComparer.Ordinal))
            e.Add($"{p}: slot '{s}' is not a slot of chassis {ch.Id}");
        var cells = c.Ladder.Values.Sum(x => x.Count);
        if (cells > 3) e.Add($"{p}.ladder: {cells} departure cells; at most 3 per class (spec 3.9.7, RW fix 3)");
        foreach (var (sig, i) in c.Signature.Select((s, i) => (s, i)))
            foreach (var part in sig.Parts)
            {
                if (!ch.Slots.Contains(part.Slot)) e.Add($"{p}.signature[{i}]: slot '{part.Slot}' is not a slot of chassis {ch.Id} (RW fix 1)");
                else if (part.Kind is { } k && cat.Parts!.KindOf(f.Chassis, KindKey(part.Slot, k)) is null)
                    e.Add($"{p}.signature[{i}]: kind '{KindKey(part.Slot, k)}' has no row");
            }
        if (f.Forms.All(x => x.Class != c.Id || x.Id != c.Standard))
            e.Add($"{p}.standard: '{c.Standard}' is not a non-latent form of {c.Id} (RW fix 4)");
        if (c.Presentation && Game1.Core.Combat.WeaponClass.WordMap.Values.Contains(c.Id))
            e.Add($"{p}.presentation: '{c.Id}' is a combat class; a presentation class names a word combat leaves unmapped (D181, W5)");
        // RW fix 16, GripSpanTwoIsDerived: the grip zone of grip span two reaches -(spacing + hand.width/2 + hand.margin).
        // The hold mode is a row (H3): it must exist, an axis mode must write its spacing and an off-axis mode none.
        if (c.TwoHand is { } tm)
        {
            if (cat.Parts!.HoldModeOf(tm.Mode) is not { } modeRow)
                e.Add($"{p}.twoHand.mode: '{tm.Mode}' has no holdModes row in {WeaponPartsConfig.FilePrefix}{WeaponPartsConfig.SharedChassis}{WeaponPartsConfig.FileSuffix}");
            else if (modeRow.OffGripOnAxis != tm.HasSpacing)
                e.Add($"{p}.twoHand: mode '{tm.Mode}' {(modeRow.OffGripOnAxis ? "grips the item axis and needs a spacing" : "has no axis grip and takes no spacing")}");
        }
        if (c.TwoHand is { } th && cat.Parts!.HoldModeOf(th.Mode) is { OffGripOnAxis: true } && cat.Hand is { } hand && ch.Root.AtHand
            && c.Boxes.TryGetValue(ch.MountOrder[0], out var grip))
        {
            var top = hand.Width / 2 + hand.Margin;
            var want = -(th.Spacing + hand.Width / 2 + hand.Margin);
            var got = top - grip.LTwo;
            if (Math.Abs(got - want) > 0.001 + 1e-9)
                e.Add($"{p}.boxes.{ch.MountOrder[0]}.L.two: the grip's end at {got.ToString("0.###", CultureInfo.InvariantCulture)} is not -(spacing + hand.width/2 + hand.margin) = {want.ToString("0.###", CultureInfo.InvariantCulture)} within 0.001 (GripSpanTwoIsDerived, RW fix 16)");
        }
        // KindRotationsKeepAxes (T77): on this class's boxes.
        foreach (var k in kinds.Where(k => c.Boxes.ContainsKey(k.Slot)))
        {
            var b = c.Boxes[k.Slot];
            var fac = new[] { b.LOne, b.T, b.W };
            foreach (var (part, pi) in k.Parts.Select((x, i) => (x, i)))
            {
                if (part["rot"] is not JsonArray rot || rot.Count != 3) continue;
                for (var axis = 0; axis < 3; axis++)
                {
                    foreach (var deg in RotValues(rot[axis], k))
                    {
                        var m = Math.Abs(deg) % 90.0;
                        if (Math.Abs(m - 45.0) >= 5.0) continue;
                        var (a1, a2) = axis switch { 0 => (1, 2), 1 => (0, 2), _ => (0, 1) };
                        if (Math.Abs(fac[a1] - fac[a2]) > 1e-12)
                            e.Add($"{p}: kind {k.Key} part {pi} turns {deg.ToString("0.#", CultureInfo.InvariantCulture)} deg about {"xyz"[axis]}, within 5 of 45 between two slot axes of different factors (KindRotationsKeepAxes)");
                    }
                }
            }
        }
    }

    /// <summary>A rotation component's values to lint: a number, or a style's range ends and choices.</summary>
    private static IEnumerable<double> RotValues(JsonNode? n, HeldKindRow k)
    {
        if (n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number) { yield return v.GetValue<double>(); yield break; }
        if (n is JsonValue s && s.GetValueKind() == System.Text.Json.JsonValueKind.String && k.Style.TryGetValue(s.GetValue<string>().TrimStart(StyleToken), out var r))
        {
            if (r.Min is { } lo) yield return lo;
            if (r.Max is { } hi) yield return hi;
            foreach (var x in r.Of ?? []) yield return x;
        }
    }

    private static void LintForm(WeaponPartsConfig parts, ChassisRow ch, WeaponPartsFile f, HeldFormRow form, List<string> e)
    {
        var p = $"{f.FileName} {(form.Latent ? "latentForms" : "forms")}.{form.Id}";
        if (parts.ClassOf(form.Class) is not { } cls) { e.Add($"{p}.class: '{form.Class}' has no class row"); return; }
        if (cls.Chassis != f.Chassis) e.Add($"{p}.class: '{form.Class}' is a class of chassis {cls.Chassis}, not {f.Chassis}");
        foreach (var (slot, kind) in form.Kinds)
        {
            if (!ch.Slots.Contains(slot)) e.Add($"{p}.kinds.{slot}: not a slot of chassis {ch.Id}");
            // A missing kind refuses the form alone (H3): only the class's STANDARD form, which every refused form
            // falls back to, is a grammar error, since without it the class cannot compose at all.
            else if (kind != NoKind && parts.KindOf(f.Chassis, KindKey(slot, kind)) is null && (form.Latent || form.Id == cls.Standard))
                e.Add($"{p}.kinds.{slot}: kind '{KindKey(slot, kind)}' has no row");
        }
        if (Math.Abs(form.Factor - 1.0) > 1e-9 && ch.BusinessEnd is null)
            e.Add($"{p}.factor: chassis {ch.Id} has no businessEnd, so a factor other than 1 has nothing to scale (RW fix 5)");
    }

    /// <summary>The first kind a form names that its chassis file has no row for (<c>slot.kind</c>), or null.</summary>
    internal static string? MissingKindOf(WeaponPartsConfig parts, string chassis, HeldFormRow form)
    {
        foreach (var (slot, kind) in form.Kinds.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (kind != NoKind && parts.KindOf(chassis, KindKey(slot, kind)) is null) return KindKey(slot, kind);
        return null;
    }

    /// <summary>The forms refused alone (H3): every non-standard, non-latent form naming a kind with no row, one line
    /// each (a refused form is a finding to fix, never a silent fallback). Pure, and not yet called by a report: the
    /// composer prints the per-item notice for each refused form today; the slice-held sheet or the grammar lint report
    /// (H6/H7) prints this list beside the capsule and pattern-contrast lints.</summary>
    public static IReadOnlyList<string> FormsRefusedAlone(WeaponModelsCatalog cat)
    {
        ArgumentNullException.ThrowIfNull(cat);
        var e = new List<string>();
        foreach (var f in cat.Parts?.Files ?? [])
            foreach (var form in f.Forms)
                if (cat.Parts!.ClassOf(form.Class) is { } cls && form.Id != cls.Standard && MissingKindOf(cat.Parts, cls.Chassis, form) is { } k)
                    e.Add($"{f.FileName} forms.{form.Id}: kind '{k}' has no row; the form is refused alone (its items draw the standard form '{cls.Standard}')");
        return e;
    }

    private static void LintTrait(WeaponPartsConfig parts, ChassisRow ch, WeaponPartsFile f, HeldTraitRow t, List<string> e)
    {
        var p = $"{f.FileName} traits.{t.Tag}";
        if (!ch.Slots.Contains(t.Slot)) return;   // RW fix 27: legal, printed in the sentence ("has no slot")
        if (t.Form == TraitRowForm.Kind && t.Kind != NoKind && parts.KindOf(f.Chassis, KindKey(t.Slot, t.Kind!)) is null)
            e.Add($"{p}: kind '{KindKey(t.Slot, t.Kind!)}' has no row");
        if (t.Mode == FloorMode && ch.Ladder.TryGetValue(t.Slot, out var lad) && !lad.Contains(t.Kind!))
            e.Add($"{p}: the floor kind '{t.Kind}' is not in the {t.Slot} ladder, so 'the later of the two' means nothing (RW fix 2)");
    }

    /// <summary>The chassis-free rules of one kind row (H3): each part's own surface role is a role some held class
    /// draws, and a mirror names a declared plane. Judged once per row, in any file.</summary>
    private static void LintKindRow(WeaponModelsCatalog cat, WeaponPartsFile f, HeldKindRow k, List<string> e)
    {
        // A part's own surface role (H3) is a role some class of the family already draws (its classes' surfaces and
        // surface choices), so the builder maps it to a material; any other word would bake the MISS swatch.
        var roles = cat.Parts!.Files.SelectMany(x => x.Classes)
            .SelectMany(c => c.Surfaces.Values.Concat(c.SurfaceChoices.Values.SelectMany(v => v)))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var (part, i) in k.Parts.Select((x, i) => (x, i)))
            if ((string?)part["swatch"] is { } role && !roles.Contains(role))
                e.Add($"{f.FileName} kinds.{k.Key}.parts[{i}].swatch: '{role}' is not a surface role any held class draws ({string.Join(", ", roles.OrderBy(x => x, StringComparer.Ordinal))})");
        // The mirror is a plane row (H3): a kind naming a plane the shared file does not declare mirrors nothing, which
        // would be a silent half guard, so it is a load error.
        if (k.Mirror is { } plane && cat.Parts!.MirrorPlaneOf(plane) is null)
            e.Add($"{f.FileName} kinds.{k.Key}.mirror: '{plane}' has no mirrorPlanes row in {WeaponPartsConfig.FilePrefix}{WeaponPartsConfig.SharedChassis}{WeaponPartsConfig.FileSuffix}");
    }

    /// <summary>The chassis rules of one kind as placed in a chassis slot (seat, mount order, over, stations, root,
    /// bindings, styles, echo), judged against <paramref name="kinds"/>: the chassis file's own kinds and the shared kinds
    /// it reaches, as placed (<see cref="SharedKindsIn"/>). <paramref name="p"/> names the row in its own file.</summary>
    private static void LintKind(ChassisRow ch, WeaponPartsFile f, HeldKindRow k, IReadOnlyList<HeldKindRow> kinds, string p, List<string> e)
    {
        if (!ch.Slots.Contains(k.Slot)) { e.Add($"{p}: slot '{k.Slot}' is not a slot of chassis {ch.Id}"); return; }
        var mo = ch.MountOrder.ToList();
        var at = mo.IndexOf(k.Slot);
        var isRoot = at == 0;
        // LayerOrderHolds (RW fix 20, as amended): a kind is seated on an anchor a kind EARLIER in the mount order
        // publishes (the overlap graph is built from the root), and the root on the chassis frame. A covering kind (the
        // over law) is placed after the point law, so its anchors seat nothing: they are not "earlier" for anyone.
        var earlier = kinds.Where(x => x.Over is null && mo.IndexOf(x.Slot) >= 0 && mo.IndexOf(x.Slot) < at).SelectMany(x => x.Publishes).ToArray();
        if (!isRoot && SelectorParser.Bind(k.Consumes, earlier, out _) is not { Count: > 0 })
            e.Add($"{p}.consumes: '{k.Consumes}' is published by no kind mounted before slot {k.Slot} (LayerOrderHolds: the overlap graph is built from the root; a covering kind seats nothing)");
        // The over law (WE1-fix): the covered slot is a slot mounted earlier, and some kind of it places a loft.
        if (k.Over is { } ov)
        {
            if (!ch.Slots.Contains(ov.Slot) || mo.IndexOf(ov.Slot) >= at)
                e.Add($"{p}.over.slot: '{ov.Slot}' is not a slot of {ch.Id} mounted before {k.Slot}");
            else if (!kinds.Any(x => x.Slot == ov.Slot && x.Parts.Any(pt => (string?)pt["kind"] == "loft")))
                e.Add($"{p}.over.slot: no kind of slot '{ov.Slot}' places a loft, so there is nothing to cover");
        }
        if (k.Parts.Count > 0)
        {
            var station = k.Consumes[(k.Consumes.IndexOf('.') + 1)..];
            if (!ch.Stations.Contains(station))
                e.Add($"{p}.consumes: a kind with geometry is seated on a STATION anchor (point.<station>, face.<station>); '{station}' is not a station of {ch.Id}");
        }
        if (isRoot && !k.Anchors.ContainsKey(ch.Root.Anchor) && k.Parts.Count > 0)
            e.Add($"{p}.anchors: the root kind does not place the chassis's root anchor '{ch.Root.Anchor}'");
        // A binding binds only anchors of kinds in its own or an inner layer (bindings over fittings over core).
        var layerIndex = SlotLayers.ToList();
        var mine = ch.LayerOfSlot.TryGetValue(k.Slot, out var ml) ? layerIndex.IndexOf(ml) : 0;
        foreach (var b in k.Bindings)
        {
            var sel = b.Call?.At ?? b.Kit!.At;
            var hosts = kinds.Where(x => SelectorParser.Bind(sel, x.Publishes, out _) is { Count: > 0 }).ToList();
            if (hosts.Count == 0) { e.Add($"{p}.bindings: '{sel}' binds no anchor a kind of {f.FileName} publishes"); continue; }
            if (hosts.All(h => (ch.LayerOfSlot.TryGetValue(h.Slot, out var hl) ? layerIndex.IndexOf(hl) : 0) > mine))
                e.Add($"{p}.bindings: '{sel}' is published only by an OUTER layer than {k.Slot}'s (LayerOrderHolds: a binding sits over what it binds)");
        }
        // Every $style has a range (RW fix 6, T77).
        foreach (var token in StyleTokens(k.Parts))
            if (!k.Style.ContainsKey(token)) e.Add($"{p}: ${token} has no style range");
        foreach (var name in k.Style.Keys.Where(n => !StyleTokens(k.Parts).Contains(n)))
            e.Add($"{p}.style.{name}: a range no part draws");
        if (k.Echo is { } echo && f.Classes.Any(c => c.Boxes.TryGetValue(k.Slot, out var b) && Math.Abs(b.W - b.T) > 1e-12))
            e.Add($"{p}.echo: an echo about X needs W == T on its slot (spec 3.9.12.3)");
    }

    private static List<string> StyleTokens(IEnumerable<JsonNode?> nodes)
    {
        var list = new List<string>();
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o: foreach (var (_, v) in o) Walk(v); break;
                case JsonArray a: foreach (var v in a) Walk(v); break;
                case JsonValue v when v.GetValueKind() == System.Text.Json.JsonValueKind.String:
                    var s = v.GetValue<string>();
                    if (s.Length > 1 && s[0] == StyleToken && !list.Contains(s[1..])) list.Add(s[1..]);
                    break;
            }
        }
        foreach (var n in nodes) Walk(n);
        return list;
    }

    /// <summary>T96's data half: along each slot's chassis ladder, a rung's kind publishes every anchor the previous
    /// rung's kind published, so a bound module carries up a rung.</summary>
    private static void LintPrefix(WeaponPartsConfig parts, ChassisRow ch, WeaponPartsFile f, List<string> e)
    {
        if (f.Kinds.Count == 0) return;
        foreach (var slot in ch.Slots)
        {
            if (!ch.Ladder.TryGetValue(slot, out var lad)) continue;
            HeldKindRow? prev = null;
            foreach (var cell in lad)
            {
                var kind = cell == SignatureRung ? null : cell;
                if (kind is null || kind == NoKind) continue;
                // The row the composer places (a shared kind by purpose included), so the prefix law holds across a
                // ladder that mixes a chassis's own kinds with shared ones.
                var row = parts.KindOf(f.Chassis, KindKey(slot, kind));
                if (row is null) continue;
                if (prev is not null)
                    foreach (var a in prev.Publishes.Where(a => !row.Publishes.Contains(a)))
                        e.Add($"{f.FileName} kinds.{row.Key}: does not publish '{a}', which {prev.Key} (the rung before it) publishes (T96: a bound module carries up)");
                prev = row;
            }
            // The class signatures that take a @signature cell publish what the T3 kind does.
            foreach (var c in f.Classes)
                foreach (var sig in c.Signature)
                    foreach (var part in sig.Parts.Where(x => x.Slot == slot && x.Kind is not null))
                        if (prev is not null && parts.KindOf(f.Chassis, KindKey(slot, part.Kind!)) is { } srow)
                            foreach (var a in prev.Publishes.Where(a => !srow.Publishes.Contains(a)))
                                e.Add($"{f.FileName} kinds.{srow.Key}: the signature does not publish '{a}', which {prev.Key} publishes (T96)");
        }
    }

    /// <summary>
    /// The pattern-contrast floor (H3; PLAN 6's lint "a fine pattern reads as surface, never as holes"): the INK value
    /// factor of a FILL pattern's role (an ornament band or field: a motif repeated over an area, never the border's
    /// line) is at least this, so a fine pattern darkens its ground by at most a quarter. Fixed before measuring, from
    /// the shipped role table: <c>ink.low</c> (x0.80), <c>ink.channel</c>, <c>ink.lift</c> and <c>ink.bright</c> pass;
    /// <c>ink.mid</c> (x0.60) and <c>ink.dark</c> (x0.55) are line roles, and as a fill they print the cells as holes
    /// (SPIKE-H's G5: the T4 damask field at p5 0.306 against the plain blade's 0.420). Request P1-2-3 measured that
    /// even <c>ink.low</c> leaves the cells 16% darker (0.624 against 0.745); the floor is not moved for that: the
    /// roughness-led role (F4b, request F3-2) is the fix it names, and the lint reads that role once it exists.
    /// </summary>
    public const double PatternValueFloor = 0.75;

    /// <summary>
    /// The sign partition RULE (D137; the owner's QUESTIONS 9, 2026-11-28, review2 N-S2-24 (4)): the sign and the ornament
    /// never share a site, so an ornament region (the band or the field) on the cartouche's part keeps only what the
    /// sign's span leaves free. Of the two free pieces, [region s0, sign s0) and [sign s1, region s1), it keeps the
    /// LONGER, so the ornament stays one region and one INK record (the 252-record table never grows for this rule); a
    /// tie keeps the root piece (s 0, the end nearest the hand: the ferrule end of a socket, the lower riser), a fixed
    /// order so the reading is deterministic. A region off the sign's part, or one the span does not reach (half-open
    /// spans, the partition lint's reading), is returned as it is; a region wholly under the sign is null (the zone is
    /// not drawn and the composer leaves one notice). Faces are not compared: the partition is by part and span, the
    /// same site T76 reads. Pure, and public so the partition lint reads the region the composer draws.
    /// </summary>
    public static HeldRegion? YieldToSign(HeldRegion region, HeldCartouche sign)
    {
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(sign);
        const double eps = 1e-9;
        if (region.Part != sign.Part || !(region.S0 < sign.S1 - eps && sign.S0 < region.S1 - eps)) return region;
        var root = sign.S0 - region.S0;
        var tip = region.S1 - sign.S1;
        if (root <= eps && tip <= eps) return null;
        return root >= tip - eps ? region with { S1 = sign.S0 } : region with { S0 = sign.S1 };
    }

    /// <summary>
    /// The pattern-contrast lint (H3): every chassis ornament's band and field role, as a value factor of the shared
    /// role table (<see cref="InkRoleTable.Factors"/>), at or above <see cref="PatternValueFloor"/>; one line per breach
    /// naming the chassis, the zone, its motifs, its role and the factor. A role outside the table is a breach too (it
    /// has no factor to judge). Pure; the shipped damask in <c>ink.dark</c> is its first finding, H6's row fixes it.
    /// </summary>
    public static IReadOnlyList<string> LintPatternContrast(WeaponModelsCatalog cat, GearDetailsConfig details)
    {
        ArgumentNullException.ThrowIfNull(cat);
        ArgumentNullException.ThrowIfNull(details);
        var e = new List<string>();
        foreach (var ch in cat.ChassisRows)
        {
            if (ch.Ornament is not { } orn) continue;
            foreach (var (zone, motifs, role, region) in new[] { ("band", orn.BandMotifs, orn.BandRole, orn.Band), ("field", orn.FieldMotifs, orn.FieldRole, orn.Field) })
            {
                if (region is null || motifs.Count == 0) continue;
                var text = $"chassis.{ch.Id}.ornament.{zone}: {string.Join("/", motifs)} in '{role}'";
                if (!details.InkRoles.Factors.TryGetValue(role, out var f))
                    e.Add($"{text}: the role has no value factor in inkRoles, so its contrast cannot be judged");
                else if (f < PatternValueFloor)
                    e.Add(FormattableString.Invariant($"{text} (value x{f:0.00}) reads as holes: a fill pattern darkens its ground by at most x{PatternValueFloor:0.00} (ink.low or lighter)"));
            }
        }
        return e;
    }

    /// <summary>The tier at and above which a guard or end cap may carry no constant-section capsule (PROPOSAL 3.6:
    /// "no part at T3 or T4 is a constant-section capsule"; the T3-T4 bracket reads in the outline).</summary>
    public const int CapsuleFreeTier = 3;

    /// <summary>The purposes the capsule lint covers (PLAN 6: "No constant-section capsule on a T3+ guard or end
    /// cap"), as <c>visual-designs.json</c> purpose words reached through the shared slot table.</summary>
    public static readonly IReadOnlyList<string> CapsulePurposes = ["guard", "end-cap"];

    /// <summary>
    /// The capsule lint (H3) on one composition: at <see cref="CapsuleFreeTier"/> and above, every part of a slot whose
    /// purpose (<see cref="WeaponPartsConfig.PurposeOf"/>) is a <see cref="CapsulePurposes"/> word must not be a
    /// CONSTANT-SECTION CAPSULE, the "bubble letter" part. Two shapes are one (thresholds fixed before measuring):
    /// <list type="bullet">
    /// <item>a slab with no taper whose bevel is wider than the tier law allows at its tier
    ///   (<c>bevel / thinnest half &gt; tiers.bevel</c> + 1e-6): a box with fillets past the law reads as a pill; a slab
    ///   at the law or crisper is a machined bar and passes (the guard block of PROPOSAL 3.8);</item>
    /// <item>a loft whose section is constant (every station's a and b within 5% of the first's) and that ends in a
    ///   <c>round</c> cap: a tube with a ball end. A tapered loft (the swept arm with its terminal) passes.</item>
    /// </list>
    /// Blobs and facets are never capsules (a ball pommel is not constant-section). One line per breach, naming the key,
    /// the part and the measured number. Pure.
    /// </summary>
    public static IReadOnlyList<string> LintCapsules(HeldSpec spec, WeaponPartsConfig parts, GearDetailsConfig details)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(details);
        var e = new List<string>();
        var tier = spec.Key.Muted ? Math.Min(spec.Key.Tier, MutedMaxTier) : spec.Key.Tier;
        if (tier < CapsuleFreeTier) return e;
        var law = TierQuality.Number("bevel", tier, details);
        var who = $"{spec.Key.Family}/{spec.Key.Form} T{tier}";
        foreach (var hp in spec.Parts.Concat(spec.Pieces.SelectMany(x => x.Parts)))
        {
            if (parts.PurposeOf(hp.Slot) is not { } purpose || !CapsulePurposes.Contains(purpose)) continue;
            var p = hp.Part;
            var kind = (string?)p["kind"];
            if (kind == "slab")
            {
                var taper = p["taper"] is JsonValue tv && tv.GetValueKind() == System.Text.Json.JsonValueKind.Number ? tv.GetValue<double>() : 0;
                var bevel = p["bevel"] is JsonValue bv && bv.GetValueKind() == System.Text.Json.JsonValueKind.Number ? bv.GetValue<double>() : 0;
                if (taper == 0 && ThinnestHalf(p) is { } thin && thin > 0 && bevel / thin > law + 1e-6)
                    e.Add(FormattableString.Invariant($"{who} {hp.Id} ({purpose}): a constant-section slab with bevel {bevel / thin:0.000} of its thin half, past the T{tier} law {law:0.00}: a capsule"));
            }
            else if (kind == "loft" && p["prof"] is JsonArray prof && prof.Count > 0)
            {
                var a = prof.Select(st => st![1]!.GetValue<double>()).ToArray();
                var b = prof.Select(st => st![2]!.GetValue<double>()).ToArray();
                static bool Constant(double[] v) => v.Min() > 0 && v.Max() / v.Min() <= 1.05;
                var round = p["caps"] is JsonArray caps && caps.Any(c => (string?)c == "round");
                if (Constant(a) && Constant(b) && round)
                    e.Add(FormattableString.Invariant($"{who} {hp.Id} ({purpose}): a constant-section loft (a and b within 5%) with a round cap: a capsule"));
            }
        }
        return e;
    }

    /// <summary>
    /// The grammar's checks against the shared library (T77; RW fix 7): every module a binding, trait, signature or chassis
    /// detail names is a library row and its variant a row of that module (or a variant rung whose words are); every kit
    /// is a library trim kit owned <c>shared</c> (a held item dresses with the one kit armor uses, T93); and
    /// <c>EveryHeldSurfaceClassHasAFinishRow</c>: every shading class a palette material names (the classes a held part can
    /// be finished as) has a finish row. Pure.
    /// </summary>
    public static IReadOnlyList<string> LintLibrary(WeaponModelsCatalog cat, GearDetailsConfig details, MaterialPaletteConfig? palette)
    {
        ArgumentNullException.ThrowIfNull(cat);
        ArgumentNullException.ThrowIfNull(details);
        var e = new List<string>();
        void Call(ModuleCall c, string p)
        {
            if (!details.Modules.TryGetValue(c.Module, out var row)) { e.Add($"{p}: module '{c.Module}' is not a library row"); return; }
            var words = c.Variant is not null ? [c.Variant] : c.VariantByTier?.Values.ToArray() ?? [];
            foreach (var w in words)
                if (!row.Variants.ContainsKey(w)) e.Add($"{p}: '{w}' is not a variant of {c.Module} ({string.Join(", ", row.VariantWords)})");
            foreach (var ch in c.Children) Call(ch, p + ".children");
        }
        void Binding(HeldBinding b, string p)
        {
            if (b.Call is { } c) Call(c, p);
            else if (!details.TrimKits.TryGetValue(b.Kit!.Kit, out var kit)) e.Add($"{p}: kit '{b.Kit.Kit}' is not a library trim kit");
            else if (kit.Owner != GearGrammar.ModuleOwner.Shared) e.Add($"{p}: kit '{b.Kit.Kit}' is not a SHARED kit (RW fix 7; T93)");
        }
        foreach (var ch in cat.ChassisRows)
            foreach (var (d, i) in ch.Details.Select((d, i) => (d, i))) Binding(d, $"chassis.{ch.Id}.details[{i}]");
        foreach (var f in cat.Parts?.Files ?? [])
        {
            foreach (var k in f.Kinds)
                foreach (var (b, i) in k.Bindings.Select((b, i) => (b, i))) Binding(b, $"{f.FileName} kinds.{k.Key}.bindings[{i}]");
            foreach (var t in f.Traits.Where(t => t.Module is not null)) Call(t.Module!, $"{f.FileName} traits.{t.Tag}");
            foreach (var c in f.Classes)
                foreach (var part in c.Signature.SelectMany(s => s.Parts).Where(x => x.Call is not null))
                    Call(part.Call!, $"{f.FileName} classes.{c.Id}.signature");
        }
        foreach (var row in new[] { "length", "edgeHighlight", "stamp", "ornament", "inkBright", "w.pointStart", "w.tipWidth", "w.rootThick", "w.distal", "w.superN", "w.crease" })
            if (!details.Tiers.ContainsKey(row)) e.Add($"tiers.{row}: the held grammar reads this tier row and the library has none");
        if (palette is not null)
            foreach (var (mat, sw) in palette.Materials.Concat(palette.Fixed).OrderBy(kv => kv.Key, StringComparer.Ordinal))
                if (!details.Finish.ContainsKey(sw.Mat))
                    e.Add($"material '{mat}': its shading class '{sw.Mat}' has no finish row (EveryHeldSurfaceClassHasAFinishRow)");
        return e;
    }
}
