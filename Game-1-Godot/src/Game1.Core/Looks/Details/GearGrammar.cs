namespace Game1.Core.Looks;

/// <summary>
/// The CLOSED vocabularies of worn and held gear (people spec 3.7, 3.8.2-3.8.4, 3.9.3; D118, D172, D173): the one
/// grammar every gear file, every builder and every test reads its words from. Written by F1c and frozen with the
/// Foundation API (spec 14.1.3.1); a track never edits it (D154), it files a request (14.1.2.8).
///
/// WHY ONE FILE OF WORDS. The effect maker's own repair (MVT section 18, 2026-09-18) deleted three private C# shape
/// tables that had drifted until 8 of 26 shipped words fell through all of them. Revision 4's tenet is the same lesson
/// turned into a rule: shared assets, one source per table. So the words that are BEHAVIOUR (a stratum's order, a
/// module kind's emitter, an anchor's bind mode, an edge class's exposure rule) live here once, and everything that is
/// a VARIANT of a behaviour (a rivet head, a hem shape, a crest) is a data row of gear-details*.json (D172), never a
/// word of this file. A word missing here is a load error in the gear files (T54, D21: misses loud); a word missing
/// from the gear files is an absence (silent).
///
/// WHY STRINGS AND NOT ONLY ENUMS. The gear files are JSON and their words are what a designer types; the loaders
/// (F2a) validate a word against these lists and the builders (F2b) switch on it. The few vocabularies code branches on
/// by kind (anchor, bind, depth, level, size block, row type) also have an enum whose ORDINAL equals the word's index in
/// its list, so the two never drift (a list and an enum in one place, checked by F2a's lint).
///
/// Every list is in the spec's order and is iterated in that order wherever a result depends on order (T62: no
/// dictionary enumeration order ever reaches a hash). Words compare ordinally and case-sensitively, as every other
/// look config does; the case-INSENSITIVE disjointness lint against glyphs and shape words is T54's (F2a).
/// </summary>
public static class GearGrammar
{
    // ---- tiers -------------------------------------------------------------------------------------------------

    /// <summary>The first and last tier (spec 3.7.8). q(t) = (t - 1) / 3 runs 0 to 1 across them.</summary>
    public const int MinTier = 1, MaxTier = 4;

    // ---- strata (spec 3.8.2) -----------------------------------------------------------------------------------

    /// <summary>
    /// The eight strata, inner to outer; a stratum's index IS its ord (spec 3.8.2's "Ord" column), so t_out reads
    /// "every lower stratum" as "every lower index". <c>body</c> is the composed body itself; <c>worn</c> is the seats
    /// (amulets, emblems, worn props). Inside a stratum, assets order by ply (D170), never by a ninth stratum.
    /// </summary>
    public static readonly IReadOnlyList<string> Strata = ["body", "under", "soft", "mail", "rigid", "over", "trim", "worn"];

    /// <summary>The ord of a stratum word (0-7), or -1 for a word that is not a stratum.</summary>
    public static int StratumOrd(string stratum) => IndexOf(Strata, stratum);

    // ---- layer kinds (spec 3.8.3) ------------------------------------------------------------------------------

    /// <summary>
    /// The ten layer kinds: the generators that form every stratum (spec 3.8.3). The first nine compile to the existing
    /// kit forms (SH, PN, BD, L, CUT; fact 123), so no new SDF primitive and no new PartKind exist and MesherVersion stays
    /// 1. <c>strap</c> here is the LAYER kind (a trim strap through seats); the <c>strap</c> MODULE (a buckle's frame,
    /// a keeper) is a different vocabulary, <see cref="ModuleKinds"/>, and the two never share a lookup.
    /// <para>THE TENTH, <see cref="PaintKind"/> (row W3; PROPOSAL 3.2 step 2 and its fourth primitive): a layer with NO
    /// geometry, a coverage mask with a colour role (its <c>surface</c> word) and an optional pattern. It compiles to no
    /// form at all, so it adds 0 vertices and 0 to every stack (StrataPlacer leaves it out of the stack and the hide
    /// rule), and assembly paints it on the surface beneath (LookAssembler.SuitPaint: the base suit on the body). It is
    /// appended, so no shipped kind's index moves.</para>
    /// <para>ROW W8b ADDS NO TWELFTH WORD (VS1b's "splints" and "tiles" purposes; PLAN review4 2.1: "Each kind word
    /// becomes a row naming one of the existing paths"). <c>lames</c> grows two new ROWS instead: <c>axis</c> ("down",
    /// today's height-stacked bands, or "around", n elements side by side round the host instead, each spanning the
    /// field's whole span - "splints") and <c>section</c> ("bowed", "tube" or "flat", <see cref="ElementSections"/>);
    /// and a <c>seat</c> row that an asset may set to override its kind's own default seat - <c>lames</c> defaults to
    /// <c>span</c>, but an asset may say <c>apron</c> instead (<c>LayerBuilder.PathSeats</c>'s third echo seat,
    /// <c>LayerBuilder.Apron</c>: a grid of small plates tiled on a face - "tiles"), exactly the override
    /// <c>GearLayersConfig.ArchetypeKeys</c> already allows for <c>flare</c>. A design family that wants splints or a
    /// thigh apron is a content row of an existing kind, never a new word here.</para>
    /// </summary>
    public static readonly IReadOnlyList<string> LayerKinds = ["shell", "patch", "cop", "lames", "hang", "headShell", "band", "strap", "drape", "paint"];

    /// <summary>
    /// The element field's AXIS word (row W8b; PROPOSAL rev 2 3.2 step 3: "The field sets the axis (along or around the
    /// host)"): "down" lays its n elements in bands along the host's own span s, each the SAME full theta arc (today's
    /// lame stack, flare-tucked top to bottom - sode, kusazuri, the fauld); "around" lays them side by side round the
    /// host's circumference instead, each spanning the field's own WHOLE s-range (a forearm of n tube splints, VS1b's
    /// "splints" purpose: "tube elements laid along a limb" - laid ALONG its length, spread AROUND its girth), with a
    /// <c>gap</c> (degrees) between neighbours. Closed: a kind row or an asset's own override naming a word this
    /// list does not have is one load notice and "down" is used, never a silent kind-word-shaped guess (the 2026-09-18
    /// audit's SILENT PLAUSIBLE DEFAULT, MVT section 18).
    /// </summary>
    public static readonly IReadOnlyList<string> ElementAxes = ["down", "around"];

    /// <summary>
    /// The element field's SECTION word (row W8b; PROPOSAL rev 2 3.2 step 3: "Each element has an outline from the
    /// cut-line vocabulary and a section (flat, bowed or tube)"): "bowed" (today's one shape, an arc plate re-sampling
    /// the host's own curvature, cut to its element's theta range); "tube" (an around-axis element meant to read as a
    /// closed round section - VS1b's "splints": "round relief r 0.003-0.005, on a 0.002 base... no such shape" today;
    /// PROPOSAL 3.3 is explicit that the round read is the FINISHING PASS's own normal and bevel, never new vertices at
    /// this row, so this word is recorded on the element's own form for W9's detail ladder and W10's finishing pass to
    /// read, and changes no vertex here); "flat" (a plate with no curvature read, left to a future row: this build
    /// keeps "bowed" geometry under it too, since no done-when asks for a flat primitive yet). Closed, the same way as
    /// <see cref="ElementAxes"/>: an unknown word is one load notice and "bowed" is used.
    /// </summary>
    public static readonly IReadOnlyList<string> ElementSections = ["bowed", "tube", "flat"];

    /// <summary>The paint kind's word (see <see cref="LayerKinds"/>): the one kind every reader of "does this layer
    /// have thickness or a mesh" must ask about, so it is named once.</summary>
    public const string PaintKind = "paint";

    /// <summary>
    /// The strata each layer kind may form (spec 3.8.3's "Strata" column, with review 2's D183 folded in). A cop is
    /// rigid, or soft for a roll (the padded collar); a hang can be any flexible or rigid hanging thing. AR1a's loader
    /// refuses an archetype whose stratum is not in its kind's list, so a "rigid shell" can never sneak a plate past
    /// the rigid rules (C-2).
    ///
    /// WHY A PATCH MAY BE WORN. D183 makes the worn props layered assets, and the pack is one: <c>worn.pack</c> is a
    /// <c>patch</c> in stratum <c>worn</c> (spec 3.8.19.2: <c>back.upper@140..220</c> and <c>back.lower@140..220</c>,
    /// a crowned bag grown over whatever is under it), so a pack sits ON a cuirass or a tunic instead of floating
    /// 0.020 off the bare back. 3.8.3's table predates D183 and still lists a patch as rigid only; without
    /// <c>worn</c> here the loader would refuse a shipped archetype. The pack's STRAPS are not a worn strap: they are
    /// <c>trim.strap.X</c> assets (3.8.19.2), stratum <c>trim</c>, so <c>strap</c> stays trim-only and 3.8.2's
    /// "the pack: patch and strap" names the two archetypes the pack is drawn with, not a worn strap kind.
    ///
    /// WHERE PAINT GOES. <c>under</c> is the base suit (the near-black cloth that shows in every gap, PROPOSAL 3.2 step 2;
    /// <c>under</c> had no kind before W3), and <c>worn</c> and <c>over</c> hold paint laid on a surface above it (the
    /// gold plate, the mon, a decal: PROPOSAL 3.2's table, "inlays"). Never a body, mail, rigid or trim stratum: those
    /// strata ARE their geometry, and a painted mail ring or plate would be a mesh the paint kind promises not to make.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> LayerKindStrata =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["shell"] = ["soft", "mail", "over"],
            ["patch"] = ["rigid", "worn"],
            ["cop"] = ["rigid", "soft"],
            ["lames"] = ["rigid"],
            ["hang"] = ["soft", "mail", "rigid", "over"],
            ["headShell"] = ["soft", "mail", "rigid", "over"],
            ["band"] = ["trim"],
            ["strap"] = ["trim"],
            ["drape"] = ["over"],
            [PaintKind] = ["under", "worn", "over"],
        };

    // ---- module kinds (spec 3.7.5) -----------------------------------------------------------------------------

    /// <summary>Who owns a module kind's rows: the shared file, the armor extension (<c>a.</c>) or the held
    /// extension (<c>w.</c>) (spec 3.7.10).</summary>
    public enum ModuleOwner { Shared, Armor, Held }

    /// <summary>The namespace of an armor-only id in gear-details.armor.json (spec 3.7.10).</summary>
    public const string ArmorPrefix = "a.";
    /// <summary>The namespace of a held-only id in gear-details.weapons.json (spec 3.7.10).</summary>
    public const string HeldPrefix = "w.";

    /// <summary>
    /// The twenty module kinds, CLOSED (spec 3.7.5): ten shared, five armor-only, five held-only. A kind is
    /// BEHAVIOUR - one generic emitter in DetailBuilder that places, seats, echoes and steps down its ladder - and its
    /// variants are DATA rows of its module (D172): a new rivet head, hem shape or crest is a row, never a word here.
    /// The prefixed ids are the kinds' real ids (prose drops the prefix). A kind needed by both tracks is promoted to
    /// the shared file at I0, never copied (spec 14.1.2.5).
    /// </summary>
    public static readonly IReadOnlyList<string> ModuleKinds =
    [
        "rivet", "roll", "ridge", "edgeProfile", "engrave", "inlay", "strap", "stitch", "crest", "setting",
        "a.lace", "a.quilt", "a.mail", "a.fringe", "a.segment",
        "w.wrap", "w.fuller", "w.bevel", "w.serration", "w.lamination",
    ];

    /// <summary>The owner of a module kind by its namespace, or null for a word that is not one of the twenty.</summary>
    public static ModuleOwner? OwnerOfModule(string kind)
    {
        if (IndexOf(ModuleKinds, kind) < 0) return null;
        if (kind.StartsWith(ArmorPrefix, StringComparison.Ordinal)) return ModuleOwner.Armor;
        if (kind.StartsWith(HeldPrefix, StringComparison.Ordinal)) return ModuleOwner.Held;
        return ModuleOwner.Shared;
    }

    /// <summary>The deepest a module may nest children on its own anchors (spec 3.7.3 item 6): a lame stack's roll
    /// and its end rivets are depth 1 and 2; children count in the parent's budget.</summary>
    public const int MaxChildDepth = 2;

    // ---- anchors and binds (spec 3.7.3, 3.8.4, 3.9.6) ----------------------------------------------------------

    /// <summary>The six anchor kinds (RV4-R11). Ordinal = index in <see cref="AnchorWords"/>.</summary>
    public enum AnchorKind { Point, Edge, Path, Seam, Ring, Face }

    /// <summary>
    /// The anchor kinds as written: the first segment of every selector (<c>point.apex</c>, <c>edge.lower.2</c>,
    /// <c>ring.arm.X.s0.18</c>) and the words of a module row's <c>bind</c> list. POINT is a landmark, an end or a
    /// tip; EDGE a classified boundary of a placed asset or part; PATH a free line (a spine, a grip, a haft, a limb, a
    /// body landmark path); SEAM a chart seam (closure, side, back, a helm's meridians); RING a cross-section at s;
    /// FACE a surface with its chart.
    /// </summary>
    public static readonly IReadOnlyList<string> AnchorWords = ["point", "edge", "path", "seam", "ring", "face"];

    /// <summary>The anchor kind of a word, or null.</summary>
    public static AnchorKind? AnchorOf(string word)
    {
        var i = IndexOf(AnchorWords, word);
        return i < 0 ? null : (AnchorKind)i;
    }

    /// <summary>The word of an anchor kind.</summary>
    public static string Word(AnchorKind kind) => AnchorWords[(int)kind];

    /// <summary>The three bind modes of the effect maker (fact 130; D118): a module binds AT a point, ALONG a line, or
    /// OVER a surface.</summary>
    public enum BindMode { At, Along, Over }

    /// <summary>The bind modes as the sentences print them (spec 3.9.5's held sentence: "ALONG edge.blade.+-").</summary>
    public static readonly IReadOnlyList<string> BindWords = ["AT", "ALONG", "OVER"];

    /// <summary>
    /// The one bind mode of each anchor kind (D118): AT a POINT; ALONG an EDGE, a PATH, a SEAM or a RING; OVER a FACE.
    /// The mode is a property of the anchor, never of the call, so two calls on one anchor can never disagree about
    /// how they bind.
    /// </summary>
    public static BindMode BindOf(AnchorKind kind) => kind switch
    {
        AnchorKind.Point => BindMode.At,
        AnchorKind.Face => BindMode.Over,
        _ => BindMode.Along,
    };

    /// <summary>
    /// The thirteen edge classes (spec 3.8.4; review-2 note N8, RV4R2-34), in the spec's order. Ten are assigned by
    /// GEOMETRY in the body frame on a worn asset, never by hand: <c>hem</c> (the outfit's lowest edge), <c>lower</c>
    /// (any other downward free edge; a lame stack publishes edge.lower.k and edge.lower.last), <c>upper</c>,
    /// <c>cuff</c>, <c>collar</c>, <c>lead</c> (a free edge facing front), <c>armhole</c>, <c>opening</c> (a cut: the
    /// face, a slit), <c>inner</c> (facing the body) and <c>covered</c> (under a present outer stratum or ply). Three
    /// are the held grammar's, DECLARED by the publishing part kind (<see cref="DeclaredEdgeClasses"/>), because a held
    /// host has no body frame to classify in: <c>blade</c> (a blade loft's cutting edges, <c>edge.blade.L/R</c>, spec
    /// 3.9.6), <c>rim</c> (a closed outline loop of a held board or face: a shield's rim, a boss's ring) and
    /// <c>cartouche</c> (a held frame edge). A trailing <c>.inner</c> or <c>.outer</c> (<c>edge.rim.inner</c>) is a
    /// <c>[.&lt;k&gt;]</c> suffix of the class, as <c>edge.lower.2</c> is, never a class of its own; so the one edge
    /// kit <c>edge.metal</c> binds a pauldron's hem and a shield's rim alike (T93).
    /// </summary>
    public static readonly IReadOnlyList<string> EdgeClasses =
        ["hem", "lower", "upper", "cuff", "collar", "lead", "armhole", "opening", "blade", "inner", "covered", "rim", "cartouche"];

    /// <summary>
    /// The edge classes a held part kind DECLARES on the edges it publishes, instead of the geometric classification
    /// of a worn asset's coverage (review-2 note N8, extended to <c>blade</c> by F1c's second pass). N8's reason holds
    /// for the blade as much as for the rim: "down", "front" and "facing the body" mean nothing in a held item's frame,
    /// which turns with the swing, so the blade loft names its two cutting edges itself. The geometric classifier
    /// (F2b) never assigns one of these to a worn edge; an edge of one of these classes exists only because a held
    /// part kind declared it.
    /// </summary>
    public static readonly IReadOnlyList<string> DeclaredEdgeClasses = ["blade", "rim", "cartouche"];

    /// <summary>
    /// The exposure rule (spec 3.8.4): an <c>inner</c> or <c>covered</c> edge takes no module, every other class may
    /// (the two declared held classes included). A plate's lower edge over mail gets its roll; the same edge under a
    /// surcoat gets nothing. Exposure itself is resolved at assembly (D177); this answers only what a class allows.
    /// </summary>
    public static bool EdgeTakesModules(string edgeClass)
        => IndexOf(EdgeClasses, edgeClass) >= 0 && edgeClass is not ("inner" or "covered");

    /// <summary>
    /// The host kinds a ModuleCall's <c>host</c> may name (spec 3.7.3): one asset by id, every asset of a stratum,
    /// every asset or part of a layer or part kind, or every surface of a material class.
    /// </summary>
    /// <summary><c>encloses</c> (W7; requests AR3-1, F2-1(b): "port the encloses reading to StrataPlacer.HostMatches"):
    /// a limb tube the asset's own coverage wraps more than 180 degrees round some station of it
    /// (<see cref="StrataPlacer.EnclosesLimb"/>, mirroring the engine-side derived host word
    /// <c>AssetField.PeopleField.Encloses</c>), value <c>limb</c> today (the plate idiom's generic strap and rivet
    /// rows: a rerebrace, a cuisse, a bracer or a greave, a shipped archetype or a new one, with no per-asset host).</summary>
    public static readonly IReadOnlyList<string> HostKinds = ["asset", "stratum", "kind", "material", "encloses"];

    /// <summary>The selector side words (spec 3.7.3): left, right, or both (a mirrored pair).</summary>
    public static readonly IReadOnlyList<string> SideWords = ["L", "R", "*"];

    // ---- depths and levels (spec 3.7.2, 5.12.1; D119, D173, D175) ----------------------------------------------

    /// <summary>The four depths and the crease (D119). Ordinal = index in <see cref="DepthWords"/>.</summary>
    public enum Depth { Sil, Relief, Ink, Finish, Crease }

    /// <summary>
    /// The depths as written in a module's ladder: SIL changes the outline (geometry at least 0.032 plan deep); RELIEF
    /// is raised geometry inside it (DETAIL meshes); INK is a per-pixel surface pattern, value only; FINISH is polish
    /// (roughness, specular, metal, written at assembly); <c>crease</c> is the crease-loop emitter's crisp edge on a
    /// DETAIL slab or loft (spec 5.12.2), the held bevel's geometry.
    /// </summary>
    public static readonly IReadOnlyList<string> DepthWords = ["sil", "relief", "ink", "finish", "crease"];

    /// <summary>A ladder cell that draws nothing at that level (the module is absent there by design, not missed).</summary>
    public const string DepthNone = "none";
    /// <summary>A ladder cell resolved per call by the call's size against the module's <c>reliefMin</c> and the
    /// file's <c>silMinPlan</c> (spec 3.7.10's <c>modules</c> row).</summary>
    public const string DepthByDepth = "byDepth";

    /// <summary>
    /// W9 (the approved method, PROPOSAL rev 2 section 3.9; plan section 3): <c>film</c> is INK WITH A HEIGHT PROFILE - a
    /// detail that used to stand as relief (a rivet, a roll, a strap, a quilt rib, a stone) drawn per pixel as colour plus
    /// the normal and cavity of its shape (the people detail shader's pattern gradient and cavity terms), outside the
    /// hitbox, never geometry. A paint form like <c>ink</c>: it draws only where a level carries a surface chart (worn
    /// LOD-H, LOD-V and LOD0; held V and LOD0, D168), so the reader refuses it at <c>lod1</c> and <c>lod2</c>.
    /// </summary>
    public const string DepthFilm = "film";

    /// <summary>
    /// W9: <c>tint</c> is the far form of a painted detail at a level that carries NO surface chart (LOD1 and LOD2,
    /// D168): its records are baked into the covered vertices' colour, weighted by coverage, so a rivet row, a quilt or a
    /// role colour keeps its presence as colour where no per-pixel record can draw (plan section 3: "paint, inlays, role
    /// colours and patterned fields bake into the vertex colours"). The chartless levels' word only: the reader refuses
    /// it at <c>v</c>, <c>lodH</c> and <c>lod0</c>, which draw the records themselves.
    /// </summary>
    public const string DepthTint = "tint";

    /// <summary>Every word a ladder cell may hold (D173): the five depths, <c>none</c>, <c>byDepth</c>, and W9's paint
    /// forms <c>film</c> and <c>tint</c> (appended, so no earlier word moves its place). A cell may also be a LIST of
    /// these (<c>["crease", "ink"]</c>: the held bevel is geometry and its highlight at once).</summary>
    public static readonly IReadOnlyList<string> LadderWords = ["sil", "relief", "ink", "finish", "crease", DepthNone, DepthByDepth, DepthFilm, DepthTint];

    /// <summary>The ladder columns that carry a surface chart (D168: worn LOD-H/LOD-V read <c>lodH</c>; held V reads
    /// <c>v</c>; both read <c>lod0</c>): the only columns a paint word (<c>ink</c>, <c>film</c>) may name, and the
    /// columns <c>tint</c> may never name (W9).</summary>
    public static bool IsChartColumn(string column) => column is "v" or "lodH" or "lod0";

    /// <summary>
    /// The six meshed levels (spec 5.12.1): held V (the viewmodel item, 0.004 tiles), LOD-H (people close, cell / 2),
    /// LOD-V (first-person arms, cell / 4), then today's LOD0, LOD1 and LOD2.
    /// </summary>
    public enum DetailLevel { V, LodH, LodV, Lod0, Lod1, Lod2 }

    /// <summary>A module row's five ladder columns, in the file's order (D173): <c>v</c> is read by held items at V,
    /// <c>lodH</c> by people at LOD-H and LOD-V, then the three shared levels.</summary>
    public static readonly IReadOnlyList<string> LadderColumns = ["v", "lodH", "lod0", "lod1", "lod2"];

    /// <summary>
    /// The ladder column a level reads. Held V reads <c>v</c>; people's LOD-H AND LOD-V both read <c>lodH</c>, because
    /// LOD-V is the same worn piece meshed at a finer cell for your own forearm (D178) and a worn module whose ladder
    /// says "relief close up" must not vanish in the one view that is closest of all (the armor rows write
    /// <c>"v": "none"</c>, meaning "not on a held item"). F1c's reading of D173 + D178; recorded in API.md for RF.
    /// </summary>
    public static string LadderColumn(DetailLevel level) => level switch
    {
        DetailLevel.V => "v",
        DetailLevel.LodH or DetailLevel.LodV => "lodH",
        DetailLevel.Lod0 => "lod0",
        DetailLevel.Lod1 => "lod1",
        _ => "lod2",
    };

    /// <summary>The letters of a part's <c>lods</c> level mask (D175): h (LOD-H), v (LOD-V and held V, which share the
    /// <c>.v</c> recipe segment), 0, 1 and 2.</summary>
    public const string MaskLetters = "hv012";

    /// <summary>The <c>lods</c> letter of a level (D175).</summary>
    public static char MaskLetter(DetailLevel level) => level switch
    {
        DetailLevel.LodH => 'h',
        DetailLevel.V or DetailLevel.LodV => 'v',
        DetailLevel.Lod0 => '0',
        DetailLevel.Lod1 => '1',
        _ => '2',
    };

    /// <summary>The two size blocks of a module row (D173): <c>worn</c> in plan units (times the race's gearScale) and
    /// <c>held</c> in tiles. A call reads only the block of its host; reading the other is a load error (T54).</summary>
    public enum SizeBlock { Worn, Held }

    /// <summary>The size blocks as written (<c>params.worn</c>, <c>params.held</c>). Ordinal = enum value.</summary>
    public static readonly IReadOnlyList<string> SizeBlockWords = ["worn", "held"];

    // ---- roles (spec 3.7.4; RV4R-48) ---------------------------------------------------------------------------

    /// <summary>
    /// The surface roles: where a surface's albedo comes from. F3 (PLAN row F3, "roles ... move to data"; PROPOSAL 4.3):
    /// the vocabulary and its meaning are now material-palette.json's <c>surfaceRoles</c> table, in file order (index 0,
    /// <c>body</c>, is the default role a held part falls to), read from the copy the build embeds (F0), so a new surface
    /// word is a row, never an edit here. Each row names the COLOUR ROLE it bakes from (body the field, trim the trim, grip
    /// and leather the strap, haft the haft; MaterialPaletteConfig.ColourwayFor resolves them) or the fixed identity
    /// colour it draws (void, thread, fur_dark, fur_light). The old rule "no role adds a second hue to an item" (D18) is
    /// RETIRED (the owner's A1; PROPOSAL 3.4: one reference chest uses at least seven materials): a look has as many hues
    /// as its roles. <c>hum</c> is still a REGION a held chassis publishes, never a role. The nine words code switches on
    /// (body, trim, grip, haft, void, leather, thread, fur_dark, fur_light) must stay rows: ColourModelTests
    /// .TheSurfaceRolesAreData holds it. A grip is the strap role (the palette's leather), the same colour the held path
    /// bakes every grip in; F9 (request F9-2) retired the held path's own copy (HeldBuilder's old <c>GripMaterial</c>
    /// constant) in favour of the ONE resolver both paths now call (<see cref="SurfaceColour.Resolve"/>, through
    /// HeldBuilder.RoleColourOf), so the held path reads this very table today, not a parallel one
    /// (ColourRoleBakeTests.EverySurfaceWordBakesFromTheColourModel pins the two equal).
    /// </summary>
    public static IReadOnlyList<string> SurfaceRoles => MaterialPaletteConfig.BuiltIn.SurfaceRoleWords;

    /// <summary>The glint mask of a surface role (spec 3.7.4): its row's <c>glint</c> (true on <c>body</c> and
    /// <c>trim</c>, false on every other shipped role), so the grade's moving band never runs over a grip, a haft, a slit or
    /// a cloth binding. F3: read from the role's row, so a new role says whether it glints.</summary>
    public static bool GlintMask(string surfaceRole)
        => MaterialPaletteConfig.BuiltIn.SurfaceRoles.TryGetValue(surfaceRole, out var row) && row.Glint;

    /// <summary>
    /// The seven ink roles: the VALUE factors INK applies (spec 3.7.4). <c>ink.dark</c> (niello, x0.55),
    /// <c>ink.mid</c> (x0.60), <c>ink.low</c> (x0.80), <c>ink.channel</c> (x0.88), <c>ink.lift</c> (x1.15),
    /// <c>ink.edge</c> (the tier's edge highlight) and <c>ink.bright</c> (bright-cut, x1.25, players only). The factors
    /// themselves are gear-details.json's <c>inkRoles</c>; this list is the closed set they key. Value only, so the
    /// villager muted transform applies unchanged and R6 holds by construction.
    /// </summary>
    public static readonly IReadOnlyList<string> InkRoles =
        ["ink.dark", "ink.mid", "ink.low", "ink.channel", "ink.lift", "ink.edge", "ink.bright"];

    /// <summary>The ink roles a villager never draws (C6): bright-cut is a T4 player signature.</summary>
    public static readonly IReadOnlyList<string> PlayerOnlyInkRoles = ["ink.bright"];

    // ---- INK vocabularies (spec 3.7.6; D176) -------------------------------------------------------------------

    /// <summary>The three kinds of an INK region record (D176): a <c>border</c> drawn round z = inset along a cut edge,
    /// a <c>band</c> between two chart lines, and a <c>field</c> over a whole surface. Ordinal = the kind code in the
    /// packed region table (InkRegions).</summary>
    public static readonly IReadOnlyList<string> InkRegionKinds = ["border", "band", "field"];

    /// <summary>
    /// The field patterns (spec 3.7.6): what a stratum's surface IS. A field's pattern is its asset's <c>pattern</c> key
    /// alone, by default the surface ladder of its material family at its tier. The cellular ones are layers of the detail
    /// atlas (DetailAtlas.LayerIds); <c>plain</c>, the quilting channels and the stitch row are analytic.
    ///
    /// F4b (PLAN row F4b; request F3-1): DATA, no longer a closed C# list. The words are gear-details.json's
    /// <c>patterns</c> rows in file order, read once per process (PatternVocabulary.Shipped), and their order IS the
    /// shader's pattern code (InkRegions.PatternCode), so every reader - the loaders' word checks, the shader's tables, the
    /// INK packer - sees one list. The shipped 17 are the same words in the same order as the list this replaced.
    /// </summary>
    public static IReadOnlyList<string> FieldPatterns => PatternVocabulary.Shipped.FieldPatterns;

    /// <summary>
    /// The ornament motifs of engraving and inlay (spec 3.7.6): the shipped twelve are seven borders, four fields and one
    /// radial. Disjoint, case-insensitively, from every glyph, emblem shape, element shape word and sibling word (T54): a
    /// carved chevron would read as a damage enchantment. Extensions add none (spec 3.7.10): a motif is the shared file's.
    ///
    /// F4b (request F3-1): DATA. The words are gear-details.json's <c>motifs</c> list (the shader's code order: append a
    /// new motif, so no existing code moves) and what each IS is its <c>motifRows</c> row, so a brocade figure or a mon is
    /// rows. The builders that name a motif by its index (DetailBuilder's <c>Motifs[0]</c> for the line, <c>[11]</c> for
    /// the fan) keep reading the shipped first twelve, which an appended motif never moves; naming them is W9's.
    /// </summary>
    public static IReadOnlyList<string> Motifs => PatternVocabulary.Shipped.Motifs;

    /// <summary>Where a motif is drawn (spec 3.7.6): along a border or band, over a field, or radially round a point.
    /// Ordinal = index in PatternCells.FamilyWords (<c>border</c>, <c>field</c>, <c>radial</c>), the words a motif row's
    /// <c>family</c> takes.</summary>
    public enum MotifFamily { Border, Field, Radial }

    /// <summary>The family of a motif, or null for a word that is not a motif. F4b: the motif's own row says it (its
    /// <c>motifRows.&lt;id&gt;.family</c>); until F4b it was the motif's index range in the C# list, so a new motif could
    /// not say where it is drawn.</summary>
    public static MotifFamily? MotifFamilyOf(string motif)
    {
        var v = PatternVocabulary.Shipped;
        var i = IndexOf(v.Motifs, motif);
        return i < 0 ? null : v.MotifFamilies[i];
    }

    // ---- the tier law (spec 3.7.8; D120) -----------------------------------------------------------------------

    /// <summary>
    /// The seven tier axes, CLOSED; the index + 1 is the axis's Q number (Q1 elaboration ... Q7 length), the names the
    /// owner's own words map to ("more elaborate": Q1 and Q6; "sharper": Q2; "more polished": Q3; "finer": Q4 and Q5;
    /// "a bit longer": Q7). Size is not an axis (R3, R3b): no tier row may scale bulk. Every tier row names one of
    /// these and every module's <c>axes</c> must name axes that have rows (T54).
    /// </summary>
    public static readonly IReadOnlyList<string> TierAxes =
        ["elaboration", "sharpness", "finish", "density", "precision", "ornament", "length"];

    /// <summary>The Q number of an axis (1-7), or 0 for a word that is not an axis.</summary>
    public static int QNumber(string axis) => IndexOf(TierAxes, axis) + 1;

    /// <summary>The three tier row types (RV4R-42). Ordinal = index in <see cref="TierRowTypes"/>.</summary>
    public enum TierRowType { Lerp, Rung, Gated }

    /// <summary>
    /// The row types as written: <c>lerp</c> is [t1, t4] lerped by q; <c>rung</c> is [t1, t2, t3, t4], numbers or
    /// named forms, monotone in its axis's direction; <c>gated</c> is { from, ... }, a module or role that enters at a
    /// tier and stays (its named quantities, if any, lerp from <c>from</c> to T4: edgeHighlight's widths and value).
    /// </summary>
    public static readonly IReadOnlyList<string> TierRowTypes = ["lerp", "rung", "gated"];

    // ---- helpers -----------------------------------------------------------------------------------------------

    /// <summary>The ordinal index of <paramref name="word"/> in a vocabulary, or -1. A linear scan on purpose: the
    /// lists are at most twenty words, and a scan has no hash order to leak into a result.</summary>
    public static int IndexOf(IReadOnlyList<string> vocabulary, string word)
    {
        for (var i = 0; i < vocabulary.Count; i++)
            if (string.Equals(vocabulary[i], word, StringComparison.Ordinal)) return i;
        return -1;
    }
}
