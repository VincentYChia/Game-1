using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Data;

namespace Game1.Core.Looks;

// The shared detail library's data model (people spec 3.7.10, 3.8.19.3, 3.9.12.4; D118, D120, D121, D172, D173, D176).
// F1c froze the shapes below; F2a writes the loader, the lints and gear-details.json behind them (spec 14.1.3.1).
// Every record is immutable and every table that a result could depend on the order of carries that order explicitly
// (a list, or a word list beside a lookup), because T62 forbids any dictionary enumeration order from reaching a hash.

/// <summary>
/// <c>depthsByPx</c> (spec 3.7.1): what can be seen, and where. RELIEF earns vertices only at <see cref="ReliefMinPx"/>
/// or more at the nearest view that draws its level; an INK line is at least <see cref="InkLineMinPx"/> wide; an INK
/// periodic pattern draws from a period of <see cref="InkMinPeriodPx"/>, fully from <see cref="InkFullPeriodPx"/>, and
/// below that shows only its mean and its finish; a SIL elaboration is at least <see cref="SilMinPlan"/> plan deep, which
/// survives T4's 2x2 opening at game14.
/// </summary>
public sealed record DepthThresholds(double ReliefMinPx, double InkLineMinPx, double InkMinPeriodPx, double InkFullPeriodPx,
                                     double SilMinPlan);

/// <summary>
/// One row of the ONE tier table (spec 3.7.8, <c>tiers.&lt;row&gt;</c>; D120, RV4R-42): every tier number of the game's
/// gear lives in such a row, typed by its axis and its type, and is read only through TierQuality. An extension adds
/// rows under its own prefix (<c>w.tipWidth</c>), never a second row for a shared (axis, quantity).
/// </summary>
/// <param name="Id">The row's id as written (<c>bevel</c>, <c>tipRatio.crest</c>, <c>w.tipWidth</c>).</param>
/// <param name="Axis">One of <see cref="GearGrammar.TierAxes"/>.</param>
/// <param name="Type">lerp, rung or gated.</param>
/// <param name="Numbers">A lerp row's [t1, t4] or a numeric rung's [t1, t2, t3, t4]; null otherwise.</param>
/// <param name="Words">A word rung's [t1, t2, t3, t4] (<c>ornament</c>, <c>buckle</c>, <c>stamp</c>, <c>w.crease</c>);
/// null otherwise.</param>
/// <param name="From">A gated row's first tier; null for lerp and rung rows.</param>
/// <param name="Quantities">A gated row's named lerps, each [at From, at T4] (edgeHighlight's <c>width</c>,
/// <c>widthHeld</c> and <c>value</c>); empty when it has none.</param>
/// <param name="Owner">The file the row came from (its namespace).</param>
public sealed record TierRow(string Id, string Axis, GearGrammar.TierRowType Type, IReadOnlyList<double>? Numbers,
                             IReadOnlyList<string>? Words, int? From,
                             IReadOnlyDictionary<string, IReadOnlyList<double>> Quantities, GearGrammar.ModuleOwner Owner);

/// <summary>Roughness, specular and metal: the three finish bytes assembly writes into CUSTOM0.g, CUSTOM0.b and
/// CUSTOM1.a (spec 5.12.6).</summary>
public readonly record struct FinishTriple(float Rough, float Spec, float Metal);

/// <summary>
/// <c>finish.&lt;class&gt;</c> (D121): a shading class's finish at T1 (<see cref="Raw"/>) and T4 (<see cref="Polished"/>),
/// lerped by q in between. Tier is polish; the class baseline is structural; grade never reads it (C4).
/// </summary>
public sealed record FinishClassRow(string Class, FinishTriple Raw, FinishTriple Polished);

/// <summary>
/// FW1 (the joint window's item 4; spec 3.7.10 <c>finishByFamily</c>, 5.12.7): the finish of a SURFACE FAMILY whose
/// response is its own rather than its shading class's, at T1 and T4, lerped by q exactly as a class row. Shipped: mail
/// alone ("mail 0.45 plus mip variance, metal 0.85", spec 5.12.7): a field of rings is rough at every tier (its facets
/// face every way, so a polished ring still scatters), so its tier read is the ring density (Q4) and the riveted rung
/// (Q3's surface), never a polish that would make it a darker mirror. A family with no row takes its class's row.
/// </summary>
public sealed record FinishFamilyRow(string Family, FinishTriple Raw, FinishTriple Polished);

/// <summary>
/// <c>inkRoles</c> (spec 3.7.4): the value factor of each numeric ink role (every role of
/// <see cref="GearGrammar.InkRoles"/> but <c>ink.edge</c>), the tier row <c>ink.edge</c> reads its factor from
/// (<c>tiers.edgeHighlight</c>), the luma cap of the brightening roles and which roles it caps.
/// </summary>
public sealed record InkRoleTable(IReadOnlyDictionary<string, double> Factors, string EdgeRow, double BrightLumaCap,
                                  IReadOnlyList<string> BrightRoles)
{
    /// <summary>
    /// F4b (request F3-2, from F4-2 item 4 and P1-2-3): <c>inkRoles.roughness</c>, a ROUGHNESS factor per ink role in
    /// [0, 1] (0 = none, the identity), so an ink role can read by roughness instead of only by value: P1-2-3 measured
    /// that <c>ink.low</c> at x0.80 still draws a damask field as holes, and a role that roughens where it darkens less
    /// reads as a finish change, not a cut. A role with no entry is 0, so a library without the block draws exactly what
    /// it drew before (the shader's DetailTables.RoleRoughness is the identity at 0). Optional and an init member, so
    /// every positional record is unchanged; the values are the finish board's (F6) to tune, rows only.
    /// </summary>
    public IReadOnlyDictionary<string, double> Roughness { get; init; } = new Dictionary<string, double>(StringComparer.Ordinal);
}

/// <summary>
/// <c>patterns.&lt;id&gt;</c> (spec 3.7.6): a field pattern's period (plan units at density 1; every other period drawn on
/// the same asset is an integer ratio of it, spec 5.12.3), its contrast, its grain anisotropy if any, and whether it is
/// a layer of the detail atlas (<see cref="Atlas"/>) or analytic.
/// </summary>
public sealed record PatternRow(string Id, bool Atlas, double Period, double Contrast, double? Aniso)
{
    /// <summary>F4b: the row's CELL when its atlas layer is drawn by the parametric cellular generator
    /// (<see cref="CellPattern"/>); null for an analytic pattern and for a layer one of the atlas's own generators draws
    /// (DetailAtlas.BuiltInLayerIds). An init member, so every positional record is unchanged.</summary>
    public CellPattern? Cell { get; init; }
}

/// <summary>
/// F4b (PLAN row F4b; request F3-1): <c>motifRows.&lt;id&gt;</c>, what one ornament motif IS: its family (where it is drawn,
/// spec 3.7.6: along a border or band, over a field, or round a point), whether it is a layer of the detail atlas, and,
/// for a layer the parametric generator draws, its cell. Until F4b the family was the motif's INDEX range in a C# list
/// (<c>i &lt; 7</c> border, <c>i &lt; 11</c> field), so a new motif could only be a C# edit; now the word list
/// (<c>motifs</c>, the shader's code order) says where it sits and this row says what it is.
/// </summary>
public sealed record MotifRow(string Id, GearGrammar.MotifFamily Family, bool Atlas)
{
    /// <summary>The motif's cell when the parametric cellular generator draws its layer; null otherwise.</summary>
    public CellPattern? Cell { get; init; }
}

/// <summary>
/// F4b (PLAN row F4b, "a parametric cellular generator"; PROPOSAL 3.2 step 6 and 4.5): ONE figure of a cellular pattern's
/// cell, in the cell's own frame. A figure is a closed SHAPE (one of DetailAtlas.CellShapes: disc, ring, lozenge, scale,
/// n-lobed rosette, cross), centred at (<see cref="AtU"/>, <see cref="AtV"/>) as shares of the cell (0.5, 0.5 its middle),
/// <see cref="R"/> its radius as a share of the column pitch U, turned by <see cref="Turn"/> degrees. A rosette has
/// <see cref="Lobes"/> lobes, each <see cref="LobeDepth"/> of its radius deep; <see cref="Width"/> is a lozenge's minor
/// over major half-axis, a scale's flat top (the share of R above its centre it keeps) and a cross's arm half-width over
/// R; <see cref="Inner"/> cuts a round hole of that share of R at the figure's centre (a ring's opening, a flower's eye).
/// The figures of one cell UNION (their distances are min-combined), so a mon is a ring round a rosette round a dot, and
/// a brocade floret is a lobed flower with an eye: new motifs are rows of these, never a C# generator.
/// </summary>
public sealed record CellFigure(string Shape, double R, double AtU, double AtV, double Turn, int Lobes, double LobeDepth,
                                double Width, double Inner);

/// <summary>
/// F4b: a CELLULAR pattern, drawn into its atlas layer by the one parametric generator (DetailAtlas): figures repeated on a
/// lattice of columns <see cref="U"/> texels apart and rows <see cref="RowStep"/> texels apart, every other row shifted by
/// <see cref="Stagger"/> of U (0.5 a half-drop), each figure set off its lattice point by up to <see cref="Jitter"/> of U by
/// an integer hash of the wrapped cell (<see cref="Salt"/>), so the tile is seamless whatever the wander.
///
/// THE GROUND AND THE FIGURE are the texel's two materials (the atlas's A channel, spec 5.12.5): the figure is 255 and the
/// ground 0, so a painting row binds a colour role to each (W3's base suit: brocade {ground, figure}) and the INK roles act
/// on the figure alone. <see cref="Relief"/> says how the figure stands: <c>raised</c> (woven or cast work: the figure's
/// face is the top, height 1, stepping off a ground at <see cref="Ground"/> over a crisp bevel of <see cref="Bevel"/>
/// texels, with an optional outline groove <see cref="Line"/> texels wide) or <c>carved</c> (engraving: the ground is the
/// plate's own surface, height 1, the figure's outline is a groove <see cref="Line"/> wide and its face is sunk a touch,
/// as the carved motifs are). Thin and finished: every number is a texel or a share, the figure is colour and a shallow
/// relief, never bulk.
/// </summary>
public sealed record CellPattern(int U, int RowStep, double Stagger, double Jitter, string Relief, double Ground, double Bevel,
                                 double Line, uint Salt, IReadOnlyList<CellFigure> Figures)
{
    /// <summary>The pattern's period along v in texels: one row, or two where the rows are staggered (the shift repeats
    /// every second row). With <see cref="U"/> it is the layer's DetailAtlas.PeriodTexels entry.</summary>
    public int V => Stagger == 0 ? RowStep : 2 * RowStep;

    /// <summary>The canonical text of the cell (invariant culture, round-trip numbers, file order): what two readers of the
    /// same row compare, since a record holding a list compares the list by reference.</summary>
    public string Canonical =>
        FormattableString.Invariant($"{U}x{RowStep} st{Stagger:R} j{Jitter:R} {Relief} g{Ground:R} b{Bevel:R} l{Line:R} s{Salt}: ") +
        string.Join("; ", Figures.Select(f =>
            FormattableString.Invariant($"{f.Shape} r{f.R:R} at{f.AtU:R},{f.AtV:R} t{f.Turn:R} n{f.Lobes} d{f.LobeDepth:R} w{f.Width:R} i{f.Inner:R}")));
}

/// <summary>
/// A module's depth ladder over the five columns (D119, D173): each cell is one or more of
/// <see cref="GearGrammar.LadderWords"/> (a list such as <c>["crease", "ink"]</c> is a held bevel that is both
/// geometry and its highlight). The mesher honours it per level through each emitted part's <c>lods</c> mask (D175).
/// </summary>
public sealed record DepthLadder(IReadOnlyList<string> V, IReadOnlyList<string> LodH, IReadOnlyList<string> Lod0,
                                 IReadOnlyList<string> Lod1, IReadOnlyList<string> Lod2)
{
    /// <summary>The cell a level reads (<see cref="GearGrammar.LadderColumn"/>: LOD-H and LOD-V both read lodH).</summary>
    public IReadOnlyList<string> At(GearGrammar.DetailLevel level) => GearGrammar.LadderColumn(level) switch
    {
        "v" => V,
        "lodH" => LodH,
        "lod0" => Lod0,
        "lod1" => Lod1,
        _ => Lod2,
    };
}

/// <summary><c>budget</c> of a module row: the estimated vertices per instance at LOD0, LOD1 and LOD2 (F2b, AR4h and
/// WE2a measure them) and the cap of instances per look (spec 3.7.5's last column).</summary>
public sealed record ModuleBudget(int Lod0, int Lod1, int Lod2, int LookCap)
{
    /// <summary>
    /// FW1 (JF's flag 8; spec 3.7.10 <c>budget.held</c>): the estimated vertices per UNIT on a HELD host at V, LOD0, LOD1
    /// and LOD2, measured like the worn row (DetailBuilderTests.MeasuresTheSharedBudgets on the held fixture hosts, the
    /// median variant per unit, rounded up), or null for a module no held host draws (no <c>params.held</c>). WHY: a held
    /// size block is in tiles and a held host's levels are V and LOD0-LOD2, so one instance of a held rivet or roll meshes
    /// a different count than the worn row's (JF measured up to five times apart), and WE's budgets summed the worn
    /// numbers. DetailBuilder counts a held host's instances by this row. An init member, so every positional record is
    /// unchanged.
    /// </summary>
    public HeldModuleBudget? Held { get; init; }

    /// <summary>
    /// FW3a (the owner's answer "crest-ring-or-repeat", 2026-10-16; spec 3.7.10 <c>budget.repeatCap</c>): the ALLOWANCE
    /// of repeated copies per look for a module whose point forms repeat round a closed edge (a crown of points, a row of
    /// acorns: <c>"along": "repeat"</c>), counted apart from <see cref="LookCap"/> (the 12-crest cap of single crests) -
    /// each copy costs a whole instance (101 vertices close, 47 far), so a crowned helm and two cuffed bracers would blow
    /// a cap sized for single ornaments. A MEASUREMENT TO REPORT, never a gate that drops copies (the owner's rule 1,
    /// 2026-10-16: "the absolute highest fidelity possible ... we can always downgrade later"); the details sheet prints
    /// each rim's copies against it. Null for a module with no repeating variant. An init member, so every positional
    /// record is unchanged.
    /// </summary>
    public int? RepeatCap { get; init; }
}

/// <summary>FW1: a module's per-unit vertex estimate on a held host, at V, LOD0, LOD1 and LOD2 (<see cref="ModuleBudget.Held"/>).</summary>
public sealed record HeldModuleBudget(int V, int Lod0, int Lod1, int Lod2);

/// <summary>
/// One module row in THE one schema (D173), shared or from an extension: <c>bind</c>, <c>depth</c> over the five
/// columns, <c>axes</c>, <c>variants</c> (every variant a data row, D172: a revolve profile, a cross-section, a periodic
/// 1D profile or a CBS part template in normalised units), <c>params.worn</c> (plan units, times gearScale) and/or
/// <c>params.held</c> (tiles), <c>budget</c> and <c>role</c>. The kind's behaviour is one generic emitter in
/// DetailBuilder; nothing in this row is code.
/// </summary>
/// <param name="Id">The module kind (one of <see cref="GearGrammar.ModuleKinds"/>).</param>
/// <param name="Owner">Its file, by namespace.</param>
/// <param name="Bind">The anchor kinds it may bind to, in file order.</param>
/// <param name="Depth">Its depth ladder.</param>
/// <param name="Axes">The tier axes it reads; each must have a tier row (T54).</param>
/// <param name="VariantWords">The variant words in file order (the order a sentence or a sheet lists them in).</param>
/// <param name="Variants">Each variant's row, by word. A word with no row is a load error (T92).</param>
/// <param name="Worn">The worn size block (plan units), or null when the module never binds a worn host.</param>
/// <param name="Held">The held size block (tiles), or null when the module never binds a held host.</param>
/// <param name="Budget">Its vertex estimates and look cap.</param>
/// <param name="Role">Its default role: a surface role for SIL and RELIEF, an ink role for INK (spec 3.7.4).</param>
/// <param name="FirstPerson">The optional <c>firstPerson</c> key of spec 3.7.10's schema, kept as written.</param>
public sealed record ModuleRow(string Id, GearGrammar.ModuleOwner Owner, IReadOnlyList<GearGrammar.AnchorKind> Bind,
                               DepthLadder Depth, IReadOnlyList<string> Axes, IReadOnlyList<string> VariantWords,
                               IReadOnlyDictionary<string, JsonObject> Variants, JsonObject? Worn, JsonObject? Held,
                               ModuleBudget Budget, string Role, JsonNode? FirstPerson);

/// <summary>
/// <c>trimKits.&lt;id&gt;</c> (D173): a shared edge kit - <c>edge.metal</c>, <c>edge.metal.lower</c>, <c>edge.leather</c>,
/// <c>fitting.end</c>, or an extension's <c>a.edge.*</c> - as a material family and an ordered list of calls, RELIEF and
/// INK only. Each tier's kit is the previous tier's plus modules (prefix, additive, never substitutive), so one material
/// at one tier gives one edge manifest on a pauldron rim and on a shield rim (T93).
/// </summary>
public sealed record TrimKit(string Id, GearGrammar.ModuleOwner Owner, string Material, IReadOnlyList<ModuleCall> Calls);

/// <summary>One entry of an idiom's <c>sil3</c> or <c>sig4</c> list (spec 3.8.19.3): EITHER a module call
/// (<see cref="Call"/>) OR an asset entry <c>{ "asset", "slot", ...placement }</c> (<see cref="Asset"/>), never both.</summary>
public sealed record IdiomEntry(ModuleCall? Call, JsonObject? Asset);

/// <summary>
/// <c>idioms.&lt;id&gt;</c> (D123; armor's extension carries them): per edge class, the trim kit on that edge; the
/// surface calls (each with its <c>from</c>); the step-3 SIL bracket and the step-4 signature; and the <c>miss</c>
/// policy. An idiom resolves per asset (IdiomResolver).
/// </summary>
public sealed record IdiomRow(string Id, IReadOnlyDictionary<string, string> Edges, IReadOnlyList<ModuleCall> Surface,
                              IReadOnlyList<IdiomEntry> Sil3, IReadOnlyList<IdiomEntry> Sig4, string Miss);

/// <summary>
/// One row of <c>tagDetails</c> (D125; armor's extension, first match wins): a tag or name token that chooses one
/// close-range module (<see cref="Type"/> <c>module</c>, with <see cref="Call"/>) or shifts one parameter
/// (<c>paramShift</c>, with <see cref="Param"/> and <see cref="Add"/>) on its host.
/// </summary>
public sealed record TagDetailRow(string Match, string Type, (string Kind, string Value)? Host, ModuleCall? Call,
                                  string? Param, int Add);

/// <summary>
/// A glyph reserve (spec 3.7.9.2 C3): a keep-out in canonical (s, theta) on its part, where no RELIEF or SIL instance
/// goes and INK is limited to a T2 border, so the flair glyph stays the clearest thing in its area.
///
/// WHERE ITS PART COMES FROM: ONE RULE, NO TABLE. <see cref="Name"/> is the id of a coverage REGION of the scaffold
/// (spec 3.8.1; gear-layers.json <c>regions</c>), written without its side suffix, and the reserve lies on that
/// region's part, inside its span and arc: <c>chest</c> is the region <c>chest</c> (torso, s 0.55-0.93, theta
/// -75..75), so the reserve is on the torso; <c>forearm</c> is the sided region <c>forearm.X</c> (arm.X, s 0.52-0.86),
/// so the reserve applies on BOTH sides, once on arm.R and once on arm.L, with the same theta, because a limb's theta
/// is already mirrored for <c>.L</c> (spec 3.8.1: 90 is the outer face on either arm). The composer that builds a
/// worn host's <c>DetailBuilder.KeepOut</c> list (AR2a) applies this rule with the region table it owns, the Reason
/// being <c>glyph.&lt;name&gt;</c> (<c>glyph.forearm.L</c> on a sided region); AR1a's loader refuses a reserve whose
/// name is no region or whose s and theta leave it (the T91 posture). So the Foundation keeps no name-to-part map in
/// code, and a new reserve is a row naming a region, never C#.
/// </summary>
public sealed record GlyphReserve(string Name, double S0, double S1, double Theta0, double Theta1);

/// <summary><c>keepouts</c>: the glyph reserves (<c>chest</c>, <c>forearm</c>) and the pad round a race's name feature.</summary>
public sealed record KeepOutRows(IReadOnlyList<GlyphReserve> GlyphReserves, double FeaturePad);

/// <summary>
/// <c>levels</c> (spec 5.12.1, 5.12.9; RV4-R34): the people detail levels. LOD-H is resident for the player and the
/// nearest <see cref="HResident"/> - 1 people: a person enters the ranking within <see cref="HTiles"/>, leaves it beyond
/// <see cref="HLeaveTiles"/>, and loses a ranked slot only to a newcomer <see cref="HStealTiles"/> nearer (LodHRanking,
/// F2f). Its cell is LOD0's / <see cref="HCellDiv"/>; LOD-V's is LOD0's / <see cref="VArmCellDiv"/>. Here, not in
/// humanoid-kit.json, which lane C owns until JC1.
///
/// WHY THE HYSTERESIS IS IN THE FILE (RF's review, API.md section 9 item 11). Spec 5.12.9 gives the leave distance (7)
/// and the steal margin (0.5) in prose only; written at LodHRanking's call site they would be a second, hidden home
/// for the people levels' numbers (D53: every number in config; "one key per fact"), and the leave distance a literal
/// derived from <see cref="HTiles"/> that a tuned hTiles would silently drag along. F2a's lint: hLeaveTiles is at least
/// hTiles and hStealTiles is not negative (LodHRanking throws on both as well).
/// </summary>
public sealed record DetailLevels(double HTiles, int HCellDiv, int VArmCellDiv, int HResident, double HLeaveTiles,
                                  double HStealTiles)
{
    /// <summary>
    /// FW1 (the joint window's item 1; spec 5.12.2 <c>levels.sharpDeg</c>): the crease angle above which a lattice cell
    /// of a tiered (layered or held) recipe takes its FEATURE vertex (BodyRecipe.SharpDeg, BodyMesher.FeatureVertex), so
    /// a shell's rim is the corner itself at every level - no chamfer for a trim roll to float off at LOD0, no sawtooth
    /// round the rim at LOD-H. 35, the crease-loop emitter's split angle (spec 5.12.2): a corner a crease would split is a
    /// corner the lattice must keep. The builders of tiered recipes read it (AR2a's LayerBuilder, WE2a's HeldBuilder; the
    /// details sheet's hosts); an untiered (legacy) recipe never sets the switch. An init member: 0 where a record is
    /// built positionally (a test fake), the file's value wherever the library is loaded.
    /// </summary>
    public double SharpDeg { get; init; }
}

/// <summary><c>budgets</c> (D176): at most this many pattern evaluations per fragment (one border or band, one field)
/// and this many INK region records per look; and (FW4w, D187) <see cref="Mode"/>, what every BUDGET row does with a
/// number over its target.</summary>
public sealed record DetailBudgets(int PatternsPerFragment, int InkRegionsPerLook)
{
    /// <summary>The default mode: every budget is a printed measurement, never a cut (D187).</summary>
    public const string Report = "report";

    /// <summary>The downgrade: the budget gates as typed and the levers (D129's arbitration, D178's LOD-H levers) act.</summary>
    public const string Enforce = "enforce";

    /// <summary>The closed set of <c>budgets.mode</c> words, the default first.</summary>
    public static readonly IReadOnlyList<string> Modes = [Report, Enforce];

    /// <summary>
    /// FW4w (the owner's rule of 2026-10-16, "the absolute highest fidelity possible ... we can always downgrade later";
    /// D187, spec 13.2; SCANS-5 / ANS-14): <c>budgets.mode</c>, the ONE switch between a measurement and a downgrade.
    /// <see cref="Report"/> (the default, and the shipped file's word): every vertex, share, cap, level and cost budget
    /// prints its number against its target and former gate and an over-row is a flag, so nothing is cut, coarsened or
    /// stopped; the arbitration still computes and prints every step it WOULD take. <see cref="Enforce"/>: the gates
    /// return as typed and the levers act, for a downgrade the owner names later. WHY A ROW AND NOT A CONSTANT: the
    /// owner's "partially downgrade different aspects later" needs every lever kept and one switch to throw, read by the
    /// game and the tests alike (<see cref="ResolveMode"/>), so a downgrade is data, never a code edit. WHY IN THIS FILE:
    /// the budgets block is the detail library's (spec 3.7.10's key table), owned by the Foundation, so the mode sits
    /// beside the two layout limits it does NOT govern: patternsPerFragment and inkRegionsPerLook are data layouts,
    /// kept as gates in either mode (D187's kept list). An init member, so a record built positionally (a test fake, the
    /// built-in rows) is report-only by construction.
    /// </summary>
    public string Mode { get; init; } = Report;

    /// <summary>Whether the budget gates and levers act (the mode is <see cref="Enforce"/>).</summary>
    public bool Enforced => Mode == Enforce;

    /// <summary>
    /// The mode a reader acts on: the file's <paramref name="fileMode"/>, unless <paramref name="overrideMode"/> names a
    /// mode (the tests' <c>PEOPLE_BUDGETS</c>, spec 13.2: "PEOPLE_BUDGETS=enforce re-arms the gates for a downgrade
    /// study"). An override that is no mode word is ignored, so a typo can never silently arm or disarm a gate; it is
    /// returned as the second value so the caller can say so once.
    /// </summary>
    public static (string Mode, string? Ignored) ResolveMode(string fileMode, string? overrideMode)
    {
        var file = Modes.Contains(fileMode) ? fileMode : Report;
        if (string.IsNullOrWhiteSpace(overrideMode)) return (file, null);
        var o = overrideMode.Trim().ToLowerInvariant();
        return Modes.Contains(o) ? (o, null) : (file, overrideMode);
    }
}

/// <summary>The held extension's <c>budgets</c> (spec 3.9.12.4): vertices per held item at V, LOD0, LOD1 and LOD2.</summary>
public sealed record HeldBudgets(int V, int Lod0, int Lod1, int Lod2);

/// <summary>
/// The shared detail library (spec 3.7.10): <c>gear-details.json</c> plus its two namespaced extensions,
/// <c>gear-details.armor.json</c> (<c>a.</c>) and <c>gear-details.weapons.json</c> (<c>w.</c>), loaded into ONE library
/// (RV4-R4) so that both tracks read one table and never copy a row. Foundation-owned; F2a fills <see cref="Load"/>.
///
/// THE POSTURE is the strict one of spec 3.8.19.1 and 3.9.12 (D21: misses loud, absences silent): an id in a merged
/// block (<c>modules</c>, <c>patterns</c>, <c>tiers</c>, <c>trimKits</c>) carries its file's prefix or none; a missing
/// prefix, a prefix in the wrong file, a redefinition of a shared row, a variant word with no row, a selector that
/// binds nothing and a call in another shape are load errors (T54, T92); unknown keys are one notice each. Every
/// member is <c>required</c>, the extension blocks included, so a loader that forgets one fails to compile instead of
/// shipping a silent empty default.
/// </summary>
public sealed class GearDetailsConfig
{
    public const string FileName = "gear-details.json";
    public const string ArmorFileName = "gear-details.armor.json";
    public const string WeaponsFileName = "gear-details.weapons.json";

    /// <summary><c>metadata.detailVersion</c>: in every piece key, so a change of the library's meaning re-meshes.</summary>
    public required int DetailVersion { get; init; }
    public required DepthThresholds Depths { get; init; }
    /// <summary>The ONE tier table: the shared rows and both extensions' prefixed rows, by id.</summary>
    public required IReadOnlyDictionary<string, TierRow> Tiers { get; init; }
    /// <summary>The finish rows by shading class (metal, vinyl, matte, gloss, crystal in the shipped file).</summary>
    public required IReadOnlyDictionary<string, FinishClassRow> Finish { get; init; }
    /// <summary>FW1: the finish rows by surface family (<c>finishByFamily</c>; mail in the shipped file), which override
    /// their class's row for that family (FinishRow.For's family overload). Not required, so a library built in a test
    /// with no such block has none.</summary>
    public IReadOnlyDictionary<string, FinishFamilyRow> FinishByFamily { get; init; } = new Dictionary<string, FinishFamilyRow>(StringComparer.Ordinal);
    public required InkRoleTable InkRoles { get; init; }
    /// <summary>A material key to its surface family (<c>byMaterial</c>; a mail asset is <c>mail</c> whatever its metal).</summary>
    public required IReadOnlyDictionary<string, string> ByMaterial { get; init; }
    /// <summary>Q3's one substitutive row: a surface family to its field pattern at T1-T4 (<c>surfaces</c>).</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Surfaces { get; init; }
    public required IReadOnlyDictionary<string, PatternRow> Patterns { get; init; }
    /// <summary>The motifs as the file lists them, in the shader's code order (equal to <see cref="GearGrammar.Motifs"/>,
    /// the process's vocabulary: F4b).</summary>
    public required IReadOnlyList<string> Motifs { get; init; }
    /// <summary>F4b: each motif's row (<c>motifRows</c>: family, atlas flag, cell), by id. Not required, so a library
    /// built in a test with no such block has none.</summary>
    public IReadOnlyDictionary<string, MotifRow> MotifRows { get; init; } = new Dictionary<string, MotifRow>(StringComparer.Ordinal);
    /// <summary>Every module row, shared and extension, by id.</summary>
    public required IReadOnlyDictionary<string, ModuleRow> Modules { get; init; }
    /// <summary>Every trim kit, shared and extension, by id.</summary>
    public required IReadOnlyDictionary<string, TrimKit> TrimKits { get; init; }
    public required KeepOutRows KeepOuts { get; init; }
    public required DetailLevels Levels { get; init; }
    public required DetailBudgets Budgets { get; init; }
    /// <summary>The armor extension's idioms (empty when the extension has none).</summary>
    public required IReadOnlyDictionary<string, IdiomRow> Idioms { get; init; }
    /// <summary>The armor extension's tag rows, in file order (first match wins).</summary>
    public required IReadOnlyList<TagDetailRow> TagDetails { get; init; }
    /// <summary>The held extension's per-item vertex budgets, or null when the extension has none.</summary>
    public required HeldBudgets? HeldBudgets { get; init; }

    /// <summary>Unknown keys and broken rows, one line each, in file order. Empty for the shipped files.</summary>
    public required IReadOnlyList<string> Notices { get; init; }

    /// <summary>
    /// Loads <c>&lt;contentRoot&gt;/Definitions.JSON/gear-details.json</c> and its two extensions into one library
    /// (spec 4.8). Errors are returned, never thrown (spec 4.6): a load error yields a null config and the warning that
    /// names it; notices are listed. Pure: the same bytes give the same library.
    /// </summary>
    public static (GearDetailsConfig? Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
        => Load(contentRoot, null);

    /// <summary>
    /// <see cref="Load(string?)"/>, with the surface families the engine's channel layout can draw
    /// (<c>SurfaceChart.SubClasses</c>, RF's fix 1): every <c>surfaces</c> key and every <c>byMaterial</c> value must be
    /// one of them, or the family would pack as the marked sub-class and draw as a miss on every piece of it.
    ///
    /// WHY A PARAMETER AND NOT A COPY. The family list lives once, in <c>scripts/people/SurfaceChart.cs</c>, which
    /// Game1.Core cannot see (Core never references the engine side). A second list here would be the drifted copy the
    /// tenet forbids; so the engine-side holder, PeopleConfigs, passes the one list in, and the game's library is
    /// linted against exactly the words the shader packs. Core callers with no engine (the Core tests) pass null and
    /// get every other lint; the families half is then held by the game's load (PeopleConfigsTests on the shipped tree).
    /// </summary>
    public static (GearDetailsConfig? Config, string? Warning, IReadOnlyList<string> Notices) Load(
        string? contentRoot, IReadOnlyList<string>? surfaceFamilies)
    {
        if (contentRoot is null)
            return (null, $"[details] no content root: {FileName} could not be located, so layered armor and held items " +
                          "build without details (no modules; finish at the class baseline). The legacy kit is unaffected. " +
                          "Check GAME1_CONTENT_ROOT.", []);
        var defs = Path.Combine(contentRoot, "Definitions.JSON");
        var shared = ReadText(Path.Combine(defs, FileName));
        if (shared is null)
            return (null, $"[details] {Path.Combine(defs, FileName)} is missing or unreadable, so layered armor and held items " +
                          "build without details (no modules; finish at the class baseline). The legacy kit is unaffected.", []);
        var lint = DetailLintContext.FromRoot(contentRoot, surfaceFamilies);
        var (cfg, warning, notices) = Parse(shared, ReadText(Path.Combine(defs, ArmorFileName)),
                                            ReadText(Path.Combine(defs, WeaponsFileName)), lint);
        // The one-law and one-key lints read the OTHER gear files too (T54's shared half): their lines are notices of
        // the library, so a track file that grows a second tier constant is loud on every load, in the game's log and in
        // every test that holds the shipped tree to zero notices.
        var cross = LintGearFiles(contentRoot);
        return (cfg, warning, cross.Count == 0 ? notices : notices.Concat(cross).ToArray());
    }

    /// <summary>
    /// The library from file TEXTS (the loader's whole posture, with no file system): <paramref name="armorJson"/> or
    /// <paramref name="weaponsJson"/> null means that extension is missing. The posture, by file:
    /// <list type="bullet">
    /// <item><c>gear-details.json</c> is strict (spec 3.8.19.1): unparseable, or carrying any error, and there is NO
    ///   library (null) and one warning; layered armor and held items then build without details.</item>
    /// <item>an extension missing is one warning and its rows absent; unparseable, or carrying any error (a missing or
    ///   wrong prefix, a redefinition, a variant word with no row, a call that binds nothing ...), and it is REFUSED
    ///   WHOLE: one warning, every error listed, none of its rows merged. Half an extension could leave an idiom naming a
    ///   kit that was dropped, a plausible partial dress; refused whole, every layered asset draws its idiom's miss, which
    ///   is loud (spec 3.8.19.1's row).</item>
    /// <item>an unknown key is one notice and is ignored; prose keys (<c>metadata</c>, <c>why</c>, <c>_...</c>) are silent.</item>
    /// </list>
    /// An error line starts with <c>error: </c> and names its file and key path; the lines come out in file order
    /// (shared, armor, weapons), so two processes print the same lines.
    /// </summary>
    public static (GearDetailsConfig? Config, string? Warning, IReadOnlyList<string> Notices) Parse(
        string sharedJson, string? armorJson, string? weaponsJson, DetailLintContext lint)
    {
        ArgumentNullException.ThrowIfNull(sharedJson);
        ArgumentNullException.ThrowIfNull(lint);
        var notices = new List<string>();
        var warnings = new List<string>();

        var shared = new DetailFile(FileName, GearGrammar.ModuleOwner.Shared, lint);
        shared.ReadShared(sharedJson);
        shared.ValidateShared();
        notices.AddRange(shared.Lines);
        if (shared.ErrorCount > 0 || shared.Shared is null)
        {
            warnings.Add($"[details] {FileName} would not load ({shared.ErrorCount} error(s); the first: {shared.FirstError}), " +
                         "so layered armor and held items build without details (no modules; finish at the class baseline). " +
                         "The legacy kit is unaffected.");
            return (null, string.Join("\n", warnings), notices);
        }

        var accepted = new List<DetailFile>();
        foreach (var (name, owner, text) in new[]
                 {
                     (ArmorFileName, GearGrammar.ModuleOwner.Armor, armorJson),
                     (WeaponsFileName, GearGrammar.ModuleOwner.Held, weaponsJson),
                 })
        {
            if (text is null)
            {
                warnings.Add($"[details] {name} is missing, so its rows are absent: " +
                             (owner == GearGrammar.ModuleOwner.Armor
                                 ? "every layered asset draws its idiom's miss (a magenta-banded edge) and one notice per idiom."
                                 : "held items build with the shared rows only, and every held-only module is a miss."));
                continue;
            }
            var ext = new DetailFile(name, owner, lint);
            ext.ReadExtension(text);
            ext.ValidateExtension(shared, accepted);
            notices.AddRange(ext.Lines);
            if (ext.ErrorCount > 0)
            {
                warnings.Add($"[details] {name} was refused whole ({ext.ErrorCount} error(s); the first: {ext.FirstError}), " +
                             "so none of its rows are in the library and everything that names one draws its miss.");
                continue;
            }
            accepted.Add(ext);
        }

        var cfg = DetailFile.Assemble(shared, accepted, notices);
        return (cfg, warnings.Count == 0 ? null : string.Join("\n", warnings), notices);
    }

    /// <summary>
    /// T54's one-law and one-key half over the OTHER gear files of a content root (spec 3.7.8, 3.7.10; review RV4R-50):
    /// <c>weapon-models.json</c>, <c>gear-layers.json</c>, every <c>gear-outfits-*.json</c>, <c>gear-fit-*.json</c> and
    /// <c>weapon-parts-*.json</c> (each glob sorted by name), and the two extensions outside their own <c>tiers</c> blocks.
    /// Three rules, one error line each, in file order:
    /// <list type="number">
    /// <item><b>a tier row outside the one table:</b> an object carrying an <c>axis</c> that is a tier axis and a
    ///   <c>type</c> that is a row type ("a second constant on the same axis is a BUG", VTL:230);</item>
    /// <item><b>a second tier constant:</b> a key named like a shared tier row (<c>length</c>, <c>density</c>,
    ///   <c>ornament</c> ...) holding a tier law's shape, a 2- or 4-entry list of numbers or words (a weapon-models.json
    ///   that grew its own <c>length</c> ladder), anywhere but in the module schema's own sizes (below);</item>
    /// <item><b>one key per fact:</b> a number under one of the library's own fact keys (<see cref="OneKeyFacts"/>: the
    ///   levels, the depth thresholds, the budgets, the keep-out pad, the bright cap and <c>proudMin</c>, layered gear's
    ///   one <c>bandMin</c>) in any other gear file: a fact two files carry is a fact two files will disagree on.</item>
    /// </list>
    /// WHERE RULE 2 DOES NOT LOOK (review of F2a). A module row's size blocks and a call's <c>params</c> hold the module's
    /// own SIZES, in plan units or tiles, and their names may be a tier row's: the armor block's <c>a.fringe</c> carries
    /// <c>params.worn.length</c> [0.040, 0.070], a strand-length RANGE (spec 3.7.5: "T1 long, T4 shorter"; read as a [t1,
    /// t4] ladder it would say the opposite). "One law" forbids two rows of one name AND meaning; a size and a tier
    /// multiplier share only the name. So rule 2's shape test skips an extension's <c>modules</c> and <c>moduleVariants</c>
    /// blocks (the same module schema gear-details.json's own modules use, which this scan never reads, and which
    /// <see cref="DetailFile"/> lints row by row: every axis a module names is a typed row of the one table) and every
    /// <c>params</c> object in any gear file (a call's sizes, the same schema). Rules 1 and 3 still read them: a typed
    /// tier row or a library fact is unambiguous wherever it is written.
    ///
    /// humanoid-kit.json is not scanned: it is lane C's until JC1, and its <c>layering</c> numbers bind only the legacy
    /// kit's remaining pieces (spec 3.7.10). Zero lines on the shipped tree. An unreadable or unparseable file (a
    /// duplicate key included, <see cref="ParseWhole"/>) is skipped here: its own loader reports it.
    /// </summary>
    public static IReadOnlyList<string> LintGearFiles(string contentRoot)
    {
        var defs = Path.Combine(contentRoot, "Definitions.JSON");
        var files = new List<string> { "weapon-models.json", "gear-layers.json" };
        foreach (var pattern in new[] { "gear-outfits-*.json", "gear-fit-*.json", "weapon-parts-*.json" })
        {
            string[] found;
            try { found = Directory.Exists(defs) ? Directory.GetFiles(defs, pattern) : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { found = []; }
            files.AddRange(found.Select(Path.GetFileName).OfType<string>().OrderBy(n => n, StringComparer.Ordinal));
        }
        files.Add(ArmorFileName);
        files.Add(WeaponsFileName);
        var errors = new List<string>();
        foreach (var name in files)
        {
            if (ReadText(Path.Combine(defs, name)) is not { } text) continue;
            JsonNode? root;
            try { root = ParseWhole(text); }
            catch (JsonException) { continue; }
            var isExtension = name is ArmorFileName or WeaponsFileName;
            ScanForSecondLaws(name, root, "", isExtension, sizes: false, errors);
        }
        return errors;
    }

    /// <summary>
    /// Parses a gear file WHOLE: the text, then every object and array under it, so a key written twice in one object, at
    /// any depth, is a <see cref="JsonException"/> here and never later. WHY: on .NET 8 a parsed JsonObject fills its
    /// dictionary lazily, so <c>JsonNode.Parse</c> accepts a duplicate key and the FIRST READ of that object throws
    /// ArgumentException, past every <c>catch (JsonException)</c>, out of the loader and out of the game's boot (review of
    /// F2a). A duplicate key is an unparseable file (spec 3.8.19.1's strict posture), reported as such, never thrown
    /// (spec 4.6). The message keeps .NET's, which names the key.
    /// </summary>
    internal static JsonNode? ParseWhole(string json)
    {
        var root = JsonNode.Parse(json);
        try { Walk(root); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            throw new JsonException($"a key appears twice in one object ({e.Message})", e);
        }
        return root;

        static void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    foreach (var (_, v) in o) Walk(v);
                    break;
                case JsonArray a:
                    foreach (var v in a) Walk(v);
                    break;
            }
        }
    }

    /// <summary>
    /// The library's own facts (spec 3.7.10): each of these numbers lives ONCE, in gear-details.json, and is read by
    /// reference everywhere else ("one key per fact", review RV4R-50). <c>proudMin</c> is the roll's, which spec 3.7.10
    /// makes the one <c>bandMin</c> of layered gear (gear-layers.json's <c>strata.trim.delta</c> names it by reference).
    /// </summary>
    public static readonly IReadOnlyList<string> OneKeyFacts =
    [
        "hTiles", "hCellDiv", "vArmCellDiv", "hResident", "hLeaveTiles", "hStealTiles",
        "reliefMinPx", "inkLineMinPx", "inkMinPeriodPx", "inkFullPeriodPx", "silMinPlan",
        "patternsPerFragment", "inkRegionsPerLook", "featurePad", "brightLumaCap", "proudMin",
    ];

    /// <summary>The shared tier rows' ids as the spec prints them (spec 3.7.10): a key named like one of these, holding a
    /// tier law's shape in another gear file, is a second constant on its axis.</summary>
    private static readonly IReadOnlyList<string> SharedTierIds =
    [
        "bevel", "cornerE", "tipRatio.crest", "edgeHighlight", "jitter", "density", "length", "ornament", "inkBright",
        "thread", "rowEdge", "eyelets", "buckle", "stamp",
    ];

    /// <summary>One node of the scan. <paramref name="sizes"/> is true inside the module schema's own sizes (an
    /// extension's module rows, any <c>params</c>), where rule 2's shape test is not applied (see
    /// <see cref="LintGearFiles"/>); rules 1 and 3 apply everywhere.</summary>
    private static void ScanForSecondLaws(string file, JsonNode? node, string path, bool isExtension, bool sizes, List<string> errors)
    {
        switch (node)
        {
            case JsonObject o:
                if (o.TryGetPropertyValue("axis", out var axis) && axis is JsonValue av && av.GetValueKind() == JsonValueKind.String
                    && GearGrammar.QNumber(av.GetValue<string>()) > 0
                    && o.TryGetPropertyValue("type", out var type) && type is JsonValue tv && tv.GetValueKind() == JsonValueKind.String
                    && GearGrammar.IndexOf(GearGrammar.TierRowTypes, tv.GetValue<string>()) >= 0)
                    errors.Add($"error: {file} {path}: a tier row outside gear-details.json tiers; every tier number lives " +
                               "in the one table (spec 3.7.8, VTL:230)");
                foreach (var (key, value) in o)
                {
                    if (SelectorParser.IsProse(key)) continue;
                    // An extension's own tiers block IS part of the one table (prefixed rows): not scanned here.
                    if (isExtension && path.Length == 0 && key == "tiers") continue;
                    var p = path.Length == 0 ? key : path + "." + key;
                    if (!sizes && GearGrammar.IndexOf(SharedTierIds, key) >= 0 && IsTierLawShape(value))
                        errors.Add($"error: {file} {p}: a second tier constant for the shared row '{key}'; read " +
                                   "gear-details.json tiers through TierQuality instead (spec 3.7.8)");
                    if (GearGrammar.IndexOf(OneKeyFacts, key) >= 0 && IsNumeric(value))
                        errors.Add($"error: {file} {p}: '{key}' is the detail library's fact (gear-details.json); one key per " +
                                   "fact, read it by reference (spec 3.7.10, RV4R-50)");
                    // Into the module schema's sizes: an extension's module rows (top-level modules and moduleVariants),
                    // or any params object (a call's sizes, or a module row's size blocks).
                    var intoSizes = sizes || key == "params"
                                    || isExtension && path.Length == 0 && key is "modules" or "moduleVariants";
                    ScanForSecondLaws(file, value, p, isExtension, intoSizes, errors);
                }
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) ScanForSecondLaws(file, a[i], $"{path}[{i}]", isExtension, sizes, errors);
                break;
        }
    }

    /// <summary>A tier law's shape: [t1, t4] or [t1, t2, t3, t4], numbers or words, or a typed row object.</summary>
    private static bool IsTierLawShape(JsonNode? value)
    {
        if (value is JsonObject o) return o.ContainsKey("axis") || o.ContainsKey("type");
        if (value is not JsonArray a || (a.Count != 2 && a.Count != 4)) return false;
        return a.All(e => e is JsonValue v && v.GetValueKind() == JsonValueKind.Number)
               || a.Count == 4 && a.All(e => e is JsonValue v && v.GetValueKind() == JsonValueKind.String);
    }

    private static bool IsNumeric(JsonNode? value)
        => value is JsonValue v && v.GetValueKind() == JsonValueKind.Number
           || value is JsonArray a && a.Count > 0 && a.All(e => e is JsonValue ev && ev.GetValueKind() == JsonValueKind.Number);

    /// <summary>A file's text, or null when it cannot be read (missing, locked, a directory): the caller turns null into
    /// its posture's one warning, never an exception at boot.</summary>
    internal static string? ReadText(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }
}

/// <summary>
/// What the detail library's load lints against that lives in OTHER files (T54): the palette's material keys and
/// shading classes (byMaterial is keyed by every palette key and only those, RV4R2-8; every class a palette material
/// uses has a finish row), the surface families the engine can pack (null in Core: see
/// <see cref="GearDetailsConfig.Load(string?, IReadOnlyList{string}?)"/>) and the words gear must never wear
/// (<see cref="DetailReservedWords"/>). Built from a content root by <see cref="FromRoot"/>, or by a test from fixtures.
/// </summary>
public sealed record DetailLintContext(IReadOnlyList<string> PaletteKeys, IReadOnlyList<string> ShadingClasses,
                                       IReadOnlyList<string>? SurfaceFamilies, DetailReservedWords Reserved)
{
    /// <summary>The context of a content root: material-palette.json, gear-looks.json, npc-looks.json and
    /// visual-rows.json through their own loaders (each falls back to its built-in on its own posture, never throwing).</summary>
    public static DetailLintContext FromRoot(string contentRoot, IReadOnlyList<string>? surfaceFamilies)
    {
        var palette = MaterialPaletteConfig.Load(contentRoot).Config;
        var gear = GearLooksConfig.Load(contentRoot).Config;
        var npc = NpcLooksConfig.Load(contentRoot).Config;
        var rows = new VisualRows();
        rows.Load(contentRoot);
        var keys = palette.Materials.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        var classes = palette.Materials.Values.Select(m => m.Mat).Distinct(StringComparer.Ordinal)
                             .OrderBy(k => k, StringComparer.Ordinal).ToArray();
        return new DetailLintContext(keys, classes, surfaceFamilies, DetailReservedWords.Of(gear, npc, rows));
    }
}

/// <summary>
/// T-D7, C2 (spec 3.7.6; RV4-R35, review RV4R-43): the words gear must never wear, because each already MEANS
/// something on screen: the 18 glyph silhouettes (the 17 enchantment glyphs and the miss glyph: a carved Chevron would
/// read as a damage enchantment), the 17 glyph-table families, the 8 faction emblem shapes, the element shape words and
/// the sibling words (a <c>wave</c> field would read as water). A motif, and every module kind and variant that reaches
/// SIL or RELIEF, is disjoint from all of them, case-insensitively.
///
/// WHY READ FROM THE FILES. Every list here is the shipped table itself (gear-looks.json's glyphs, npc-looks.json's
/// emblem shapes, visual-rows.json's shapes and siblings), never a typed copy: a glyph or a shape word added tomorrow is
/// reserved the same day. The 18 glyph names are the gear-looks glyph table's 17 values plus its miss glyph, which are
/// today exactly the engine's DecorGlyphs.Glyph names (Core cannot see that enum; GearDetailsConfigTests types the 18
/// and holds the table to them, so a glyph added to one side only goes red).
/// </summary>
public sealed record DetailReservedWords(IReadOnlyList<string> Glyphs, IReadOnlyList<string> GlyphFamilies,
                                         IReadOnlyList<string> EmblemShapes, IReadOnlyList<string> ShapeWords,
                                         IReadOnlyList<string> SiblingWords)
{
    /// <summary>The reserved words of the loaded tables, each list sorted (ordinal) so a notice reads the same everywhere.</summary>
    public static DetailReservedWords Of(GearLooksConfig gear, NpcLooksConfig npc, VisualRows rows)
    {
        static string[] Sorted(IEnumerable<string> words)
            => words.Where(w => !string.IsNullOrEmpty(w)).Distinct(StringComparer.Ordinal).OrderBy(w => w, StringComparer.Ordinal).ToArray();
        var siblings = new List<string> { rows.Miss.Sibling };
        foreach (var key in rows.Keys)
            if (rows.TryGet(key, out var row)) siblings.Add(row.Sibling);
        return new DetailReservedWords(Sorted(gear.Glyphs.Values.Append(gear.GlyphMiss)), Sorted(gear.Glyphs.Keys),
                                       Sorted(npc.Emblems.Shapes), Sorted(rows.Shapes.Keys), Sorted(siblings));
    }

    /// <summary>What a word collides with (<c>the emblem shape 'diamond'</c>), compared case-insensitively, the word
    /// itself and, for a prefixed word (<c>w.crescent</c>), the word without its prefix; null when it is free.</summary>
    public string? Collision(string word)
    {
        foreach (var w in new[] { word, Unprefixed(word) }.Distinct(StringComparer.Ordinal))
        {
            foreach (var (list, what) in new[]
                     {
                         (Glyphs, "the glyph"), (GlyphFamilies, "the glyph family"), (EmblemShapes, "the emblem shape"),
                         (ShapeWords, "the element shape word"), (SiblingWords, "the sibling word"),
                     })
                foreach (var reserved in list)
                    if (string.Equals(reserved, w, StringComparison.OrdinalIgnoreCase)) return $"{what} '{reserved}'";
        }
        return null;
    }

    private static string Unprefixed(string word)
        => word.StartsWith(GearGrammar.ArmorPrefix, StringComparison.Ordinal) || word.StartsWith(GearGrammar.HeldPrefix, StringComparison.Ordinal)
            ? word[2..]
            : word;
}

/// <summary>
/// One gear-details file read and linted (spec 3.7.10; T54's shared half): the loader behind
/// <see cref="GearDetailsConfig.Parse"/>. It reads a file into rows, then checks every row against the rows it may see
/// (the shared file sees itself; an extension sees the shared file and itself, never the other extension, because the
/// two namespaces never reference each other), writing one line per problem: <c>error: &lt;file&gt; &lt;path&gt;: ...</c>
/// for a broken law, <c>&lt;file&gt; &lt;path&gt;: unknown key, ignored</c> for a word nobody reads.
///
/// WHY EVERY CHECK IS HERE AND NOT IN THE BUILDERS. "Everything binds at load, or the load fails" (spec 3.7.3 item 9):
/// the effect maker's weaker posture, a runtime Unbound counter, is how 8 of 26 shape words fell through three tables
/// unseen. So a variant word with no row, a call in another shape, a selector no anchor kind can bind, a held call
/// reading the worn block, a tier number outside the one table, a namespace in the wrong file and a word that already
/// means an element or a faction are all refused HERE, at load, by name, before any builder runs.
/// </summary>
internal sealed class DetailFile
{
    public readonly string File;
    public readonly GearGrammar.ModuleOwner Owner;
    private readonly DetailLintContext _lint;

    /// <summary>Every error and notice line, in file order.</summary>
    public readonly List<string> Lines = new();
    public int ErrorCount { get; private set; }
    public string? FirstError { get; private set; }

    // Rows in file order (T62: no dictionary order reaches a result).
    public readonly List<(string Id, ModuleRow Row)> Modules = new();
    public readonly List<TierRow> Tiers = new();
    public readonly List<(TrimKit Kit, string Path)> Kits = new();
    public readonly List<(string Module, string Word, JsonObject Row, string Path)> ModuleVariants = new();
    public readonly List<(IdiomRow Row, string Path)> Idioms = new();
    public readonly List<(TagDetailRow Row, string Path)> TagDetails = new();
    public HeldBudgets? HeldBudgets;

    /// <summary>The shared file's own blocks (null for an extension, or when the shared file did not parse).</summary>
    public SharedBlocks? Shared;

    public DetailFile(string file, GearGrammar.ModuleOwner owner, DetailLintContext lint)
    {
        File = file;
        Owner = owner;
        _lint = lint;
    }

    /// <summary>The namespace of this file's ids in the merged blocks: none, <c>a.</c> or <c>w.</c>.</summary>
    public string Prefix => Owner switch
    {
        GearGrammar.ModuleOwner.Armor => GearGrammar.ArmorPrefix,
        GearGrammar.ModuleOwner.Held => GearGrammar.HeldPrefix,
        _ => "",
    };

    /// <summary>The shared file's blocks that no extension may carry.</summary>
    public sealed record SharedBlocks(int DetailVersion, DepthThresholds Depths, IReadOnlyList<FinishClassRow> Finish,
                                      InkRoleTable InkRoles, IReadOnlyList<(string Material, string Family)> ByMaterial,
                                      IReadOnlyList<(string Family, IReadOnlyList<string> Patterns)> Surfaces,
                                      IReadOnlyList<PatternRow> Patterns, IReadOnlyList<string> Motifs, KeepOutRows KeepOuts,
                                      DetailLevels Levels, DetailBudgets Budgets)
    {
        /// <summary>FW1: <c>finishByFamily</c>, in file order (empty when the file has none).</summary>
        public IReadOnlyList<FinishFamilyRow> FinishByFamily { get; init; } = [];
        /// <summary>F4b: <c>motifRows</c>, in file order (empty when the file has none, which the lint refuses).</summary>
        public IReadOnlyList<MotifRow> MotifRows { get; init; } = [];
    }

    // ---- lines -----------------------------------------------------------------------------------------------------

    private void Error(string path, string message)
    {
        var line = $"error: {File} {path}: {message}";
        Lines.Add(line);
        ErrorCount++;
        FirstError ??= $"{path}: {message}";
    }

    private void Notice(string path, string message) => Lines.Add($"{File} {path}: {message}");

    /// <summary>A row-level failure: the row is invalid (D21), its one error line names it, and reading moves on.</summary>
    private sealed class RowError(string path, string message) : Exception(message)
    {
        public string Path { get; } = path;
    }

    private static string Join(string path, string key) => path.Length == 0 ? key : path + "." + key;

    // ---- reading helpers (throw RowError; caught per row) ----------------------------------------------------------

    private static JsonObject Obj(JsonNode? n, string path)
        => n as JsonObject ?? throw new RowError(path, $"expected an object, got {KindOf(n)}");

    private static JsonArray Arr(JsonNode? n, string path)
        => n as JsonArray ?? throw new RowError(path, $"expected an array, got {KindOf(n)}");

    private static string Str(JsonNode? n, string path)
        => n is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is { Length: > 0 } s
            ? s
            : throw new RowError(path, $"expected a word, got {KindOf(n)}");

    private static double Num(JsonNode? n, string path)
        => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var d) && double.IsFinite(d)
            ? d
            : throw new RowError(path, $"expected a number, got {KindOf(n)}");

    private static int Int(JsonNode? n, string path)
    {
        var d = Num(n, path);
        if (d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue) throw new RowError(path, "expected a whole number");
        return (int)d;
    }

    private static bool Bool(JsonNode? n, string path)
        => n is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False
            ? v.GetValue<bool>()
            : throw new RowError(path, $"expected true or false, got {KindOf(n)}");

    private static JsonNode? Required(JsonObject o, string key, string path)
        => o.TryGetPropertyValue(key, out var n) ? n : throw new RowError(Join(path, key), "missing (the row is invalid, D21)");

    private static IReadOnlyList<double> Nums(JsonNode? n, string path, int count)
    {
        var a = Arr(n, path);
        if (a.Count != count) throw new RowError(path, $"expected {count} numbers, got {a.Count}");
        return a.Select((e, i) => Num(e, $"{path}[{i}]")).ToArray();
    }

    private static IReadOnlyList<string> Words(JsonNode? n, string path)
    {
        var a = Arr(n, path);
        return a.Select((e, i) => Str(e, $"{path}[{i}]")).ToArray();
    }

    private static IEnumerable<(string Key, JsonNode? Value)> Entries(JsonObject o)
    {
        foreach (var (k, v) in o)
            if (!SelectorParser.IsProse(k)) yield return (k, v);
    }

    private void OnlyKnown(JsonObject o, string path, params string[] known)
    {
        foreach (var (k, _) in Entries(o))
            if (Array.IndexOf(known, k) < 0) Notice(Join(path, k), "unknown key, ignored");
    }

    private static string KindOf(JsonNode? n) => n switch
    {
        null => "null",
        JsonObject => "an object",
        JsonArray => "an array",
        _ => n.GetValueKind().ToString().ToLowerInvariant(),
    };

    /// <summary>Reads one row; a RowError becomes one error line naming the row's path, and the row is skipped.</summary>
    private T? Row<T>(Func<T> read) where T : class
    {
        try { return read(); }
        catch (RowError e)
        {
            Error(e.Path, e.Message);
            return null;
        }
    }

    /// <summary>The file's root object, parsed WHOLE (<see cref="GearDetailsConfig.ParseWhole"/>): a duplicate key at any
    /// depth is this one "not valid JSON" line (no library for the shared file; an extension refused whole), never an
    /// ArgumentException on a later first read.</summary>
    private JsonObject? Root(string json)
    {
        try
        {
            if (GearDetailsConfig.ParseWhole(json) is JsonObject o) return o;
            Error("(root)", "the file is not a JSON object");
        }
        catch (JsonException e)
        {
            Error("(root)", $"not valid JSON: {e.Message}");
        }
        return null;
    }

    // ---- the shared file -------------------------------------------------------------------------------------------

    private static readonly string[] SharedKeys =
    [
        "depthsByPx", "tiers", "finish", "finishByFamily", "inkRoles", "byMaterial", "surfaces", "patterns", "motifs", "motifRows",
        "modules", "trimKits", "keepouts", "levels", "budgets",
    ];

    public void ReadShared(string json)
    {
        if (Root(json) is not { } root) return;
        OnlyKnown(root, "", SharedKeys);
        try
        {
            // metadata is prose, but metadata.detailVersion is the one read key in it (spec 3.7.10): it enters every
            // piece key, so a change of the library's meaning re-meshes every cached piece.
            var meta = Obj(Required(root, "metadata", ""), "metadata");
            var version = Int(Required(meta, "detailVersion", "metadata"), "metadata.detailVersion");
            if (version < 1) throw new RowError("metadata.detailVersion", "must be 1 or more");

            var depthsNode = Obj(Required(root, "depthsByPx", ""), "depthsByPx");
            OnlyKnown(depthsNode, "depthsByPx", "reliefMinPx", "inkLineMinPx", "inkMinPeriodPx", "inkFullPeriodPx", "silMinPlan");
            double D(string k) => Num(Required(depthsNode, k, "depthsByPx"), "depthsByPx." + k);
            var depths = new DepthThresholds(D("reliefMinPx"), D("inkLineMinPx"), D("inkMinPeriodPx"), D("inkFullPeriodPx"), D("silMinPlan"));

            ReadTiers(Obj(Required(root, "tiers", ""), "tiers"));

            var finish = new List<FinishClassRow>();
            foreach (var (cls, node) in Entries(Obj(Required(root, "finish", ""), "finish")))
                if (Row(() => ReadFinish(cls, node, "finish." + cls)) is { } f) finish.Add(f);
            // FW1: the family rows (optional): the same raw/polished shape as a class row, keyed by surface family.
            var finishByFamily = new List<FinishFamilyRow>();
            if (root["finishByFamily"] is { } fbf)
                foreach (var (fam, node) in Entries(Obj(fbf, "finishByFamily")))
                    if (Row(() => ReadFinish(fam, node, "finishByFamily." + fam)) is { } f)
                        finishByFamily.Add(new FinishFamilyRow(fam, f.Raw, f.Polished));

            var ink = ReadInkRoles(Obj(Required(root, "inkRoles", ""), "inkRoles"));

            var byMaterial = new List<(string, string)>();
            foreach (var (mat, node) in Entries(Obj(Required(root, "byMaterial", ""), "byMaterial")))
                byMaterial.Add((mat, Str(node, "byMaterial." + mat)));

            var surfaces = new List<(string, IReadOnlyList<string>)>();
            foreach (var (fam, node) in Entries(Obj(Required(root, "surfaces", ""), "surfaces")))
            {
                var w = Words(node, "surfaces." + fam);
                if (w.Count != GearGrammar.MaxTier) throw new RowError("surfaces." + fam, $"a surface ladder has {GearGrammar.MaxTier} rungs, T1-T4");
                surfaces.Add((fam, w));
            }

            var patterns = new List<PatternRow>();
            foreach (var (id, node) in Entries(Obj(Required(root, "patterns", ""), "patterns")))
                if (Row(() => ReadPattern(id, node, "patterns." + id)) is { } pr) patterns.Add(pr);

            var motifs = Words(Required(root, "motifs", ""), "motifs");
            // F4b (request F3-1): what each motif IS - its family, its atlas flag, its cell - is its row; the word list above
            // stays the shader's code order. Required: a library with no rows could not say where any motif is drawn.
            var motifRows = new List<MotifRow>();
            foreach (var (id, node) in Entries(Obj(Required(root, "motifRows", ""), "motifRows")))
                if (Row(() => ReadMotif(id, node, "motifRows." + id)) is { } mr) motifRows.Add(mr);

            ReadModules(Obj(Required(root, "modules", ""), "modules"));
            ReadKits(Obj(Required(root, "trimKits", ""), "trimKits"));

            var keep = Obj(Required(root, "keepouts", ""), "keepouts");
            OnlyKnown(keep, "keepouts", "glyphReserve", "featurePad");
            var reserves = new List<GlyphReserve>();
            foreach (var (name, node) in Entries(Obj(Required(keep, "glyphReserve", "keepouts"), "keepouts.glyphReserve")))
            {
                var p = "keepouts.glyphReserve." + name;
                var o = Obj(node, p);
                OnlyKnown(o, p, "s", "theta");
                var s = Nums(Required(o, "s", p), p + ".s", 2);
                var t = Nums(Required(o, "theta", p), p + ".theta", 2);
                reserves.Add(new GlyphReserve(name, s[0], s[1], t[0], t[1]));
            }
            var keepOuts = new KeepOutRows(reserves, Num(Required(keep, "featurePad", "keepouts"), "keepouts.featurePad"));

            var lv = Obj(Required(root, "levels", ""), "levels");
            OnlyKnown(lv, "levels", "hTiles", "hCellDiv", "vArmCellDiv", "hResident", "hLeaveTiles", "hStealTiles", "sharpDeg");
            var levels = new DetailLevels(Num(Required(lv, "hTiles", "levels"), "levels.hTiles"),
                                          Int(Required(lv, "hCellDiv", "levels"), "levels.hCellDiv"),
                                          Int(Required(lv, "vArmCellDiv", "levels"), "levels.vArmCellDiv"),
                                          Int(Required(lv, "hResident", "levels"), "levels.hResident"),
                                          Num(Required(lv, "hLeaveTiles", "levels"), "levels.hLeaveTiles"),
                                          Num(Required(lv, "hStealTiles", "levels"), "levels.hStealTiles"))
            {
                SharpDeg = Num(Required(lv, "sharpDeg", "levels"), "levels.sharpDeg"),
            };

            var bu = Obj(Required(root, "budgets", ""), "budgets");
            OnlyKnown(bu, "budgets", "mode", "patternsPerFragment", "inkRegionsPerLook");
            // FW4w (D187): the mode is optional and defaults to report, so a library written before the row (a fixture,
            // an older checkout) is report-only by construction; a word outside the closed set is the lint below.
            var budgets = new DetailBudgets(Int(Required(bu, "patternsPerFragment", "budgets"), "budgets.patternsPerFragment"),
                                            Int(Required(bu, "inkRegionsPerLook", "budgets"), "budgets.inkRegionsPerLook"))
            {
                Mode = bu["mode"] is { } mode ? Str(mode, "budgets.mode") : DetailBudgets.Report,
            };

            Shared = new SharedBlocks(version, depths, finish, ink, byMaterial, surfaces, patterns, motifs, keepOuts, levels, budgets)
            {
                FinishByFamily = finishByFamily,
                MotifRows = motifRows,
            };
        }
        catch (RowError e)
        {
            // A block of the shared file that will not read leaves no library (strict, spec 3.8.19.1).
            Error(e.Path, e.Message);
        }
    }

    private FinishClassRow ReadFinish(string cls, JsonNode? node, string path)
    {
        var o = Obj(node, path);
        OnlyKnown(o, path, "raw", "polished");
        var raw = Nums(Required(o, "raw", path), path + ".raw", 3);
        var pol = Nums(Required(o, "polished", path), path + ".polished", 3);
        return new FinishClassRow(cls, new FinishTriple((float)raw[0], (float)raw[1], (float)raw[2]),
                                  new FinishTriple((float)pol[0], (float)pol[1], (float)pol[2]));
    }

    private InkRoleTable ReadInkRoles(JsonObject o)
    {
        var factors = new Dictionary<string, double>(StringComparer.Ordinal);
        string? edgeRow = null;
        double cap = 0;
        IReadOnlyList<string> bright = [];
        var roughness = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (k, v) in Entries(o))
        {
            var p = "inkRoles." + k;
            if (k == "brightLumaCap") cap = Num(v, p);
            else if (k == "brightRoles") bright = Words(v, p);
            else if (k == "roughness")
            {
                // F4b (request F3-2): the roughness factor per ink role, optional; a word that is not an ink role is a load
                // error exactly as a value factor's is (its range is ValidateInkRoles').
                foreach (var (role, rv) in Entries(Obj(v, p)))
                {
                    var rp = p + "." + role;
                    if (GearGrammar.IndexOf(GearGrammar.InkRoles, role) < 0)
                        Error(rp, $"'{role}' is not an ink role; every INK roughness factor is one of {string.Join(", ", GearGrammar.InkRoles)} (spec 3.7.4, T54)");
                    else roughness[role] = Num(rv, rp);
                }
            }
            else if (k == "ink.edge")
            {
                // ink.edge's factor is the tier's edge highlight: the file names the row, never a number, so the one
                // law of the sharpness axis cannot be typed twice (spec 3.7.4).
                var s = Str(v, p);
                if (!s.StartsWith("tiers.", StringComparison.Ordinal))
                    throw new RowError(p, "ink.edge names its tier row (\"tiers.<row>\"), never a number");
                edgeRow = s["tiers.".Length..];
            }
            else if (GearGrammar.IndexOf(GearGrammar.InkRoles, k) >= 0) factors[k] = Num(v, p);
            else Error(p, $"'{k}' is not an ink role; every INK value factor is one of {string.Join(", ", GearGrammar.InkRoles)} (spec 3.7.4, T54)");
        }
        foreach (var role in GearGrammar.InkRoles)
            if (role != "ink.edge" && !factors.ContainsKey(role)) Error("inkRoles." + role, "missing: every ink role has its factor");
        if (edgeRow is null) Error("inkRoles.ink.edge", "missing: ink.edge names its tier row");
        if (!o.ContainsKey("brightLumaCap")) Error("inkRoles.brightLumaCap", "missing");
        return new InkRoleTable(factors, edgeRow ?? "", cap, bright) { Roughness = roughness };
    }

    private static PatternRow ReadPattern(string id, JsonNode? node, string path)
    {
        var o = Obj(node, path);
        double? aniso = o.TryGetPropertyValue("aniso", out var an) ? Num(an, path + ".aniso") : null;
        foreach (var (k, _) in Entries(o))
            if (k is not ("atlas" or "period" or "contrast" or "aniso" or "cell")) throw new RowError(Join(path, k), "unknown key in a pattern row");
        return new PatternRow(id, Bool(Required(o, "atlas", path), path + ".atlas"), Num(Required(o, "period", path), path + ".period"),
                              Num(Required(o, "contrast", path), path + ".contrast"), aniso)
        {
            Cell = CellOf(id, o, path),
        };
    }

    /// <summary>F4b: a motif row (<c>motifRows.&lt;id&gt;</c>): its family, its atlas flag (default false: analytic) and its
    /// optional cell, read by the same reader the process's vocabulary uses (<see cref="PatternCells"/>).</summary>
    private static MotifRow ReadMotif(string id, JsonNode? node, string path)
    {
        var o = Obj(node, path);
        foreach (var (k, _) in Entries(o))
            if (k is not ("family" or "atlas" or "cell")) throw new RowError(Join(path, k), "unknown key in a motif row");
        var word = Str(Required(o, "family", path), path + ".family");
        var family = PatternCells.FamilyOf(word) ?? throw new RowError(path + ".family", $"'{word}' is not a motif family ({string.Join(", ", PatternCells.FamilyWords)})");
        return new MotifRow(id, family, o.TryGetPropertyValue("atlas", out var a) && Bool(a, path + ".atlas")) { Cell = CellOf(id, o, path) };
    }

    /// <summary>A row's <c>cell</c> block through the one cell reader, its errors as this file's row errors.</summary>
    private static CellPattern? CellOf(string id, JsonObject o, string path)
    {
        if (!o.TryGetPropertyValue("cell", out var c)) return null;
        try { return PatternCells.Read(id, c, path + ".cell"); }
        catch (PatternCells.CellError e) { throw new RowError(e.Path, e.Message); }
    }

    // ---- an extension ----------------------------------------------------------------------------------------------

    public void ReadExtension(string json)
    {
        if (Root(json) is not { } root) return;
        foreach (var (k, v) in Entries(root))
        {
            switch (k)
            {
                case "modules": Guarded(() => ReadModules(Obj(v, k))); break;
                case "tiers": Guarded(() => ReadTiers(Obj(v, k))); break;
                case "trimKits": Guarded(() => ReadKits(Obj(v, k))); break;
                case "moduleVariants": Guarded(() => ReadModuleVariants(Obj(v, k))); break;
                case "patterns":
                    // The field patterns are the shared file's rows (F4b: gear-details.json patterns is the process's
                    // vocabulary, GearGrammar.FieldPatterns, and the atlas's layers): an extension adds none, as it adds no
                    // motif, because the shader's one code space is the shared file's order. A new surface is a row there.
                    Guarded(() =>
                    {
                        foreach (var (id, _) in Entries(Obj(v, k)))
                            Error("patterns." + id, $"the field patterns are the shared file's rows ({GearGrammar.FieldPatterns.Count}, GearGrammar.FieldPatterns); an extension adds none");
                    });
                    break;
                case "idioms" when Owner == GearGrammar.ModuleOwner.Armor:
                    Guarded(() =>
                    {
                        foreach (var (id, node) in Entries(Obj(v, k)))
                            if (Row(() => ReadIdiom(id, node, "idioms." + id)) is { } idiom) Idioms.Add((idiom, "idioms." + id));
                    });
                    break;
                case "tagDetails" when Owner == GearGrammar.ModuleOwner.Armor:
                    Guarded(() =>
                    {
                        var a = Arr(v, k);
                        for (var i = 0; i < a.Count; i++)
                        {
                            var p = $"tagDetails[{i}]";
                            if (Row(() => ReadTagDetail(a[i], p)) is { } t) TagDetails.Add((t, p));
                        }
                    });
                    break;
                case "budgets" when Owner == GearGrammar.ModuleOwner.Held:
                    Guarded(() =>
                    {
                        var o = Obj(v, k);
                        OnlyKnown(o, k, "v", "lod0", "lod1", "lod2");
                        HeldBudgets = new HeldBudgets(Int(Required(o, "v", k), "budgets.v"), Int(Required(o, "lod0", k), "budgets.lod0"),
                                                      Int(Required(o, "lod1", k), "budgets.lod1"), Int(Required(o, "lod2", k), "budgets.lod2"));
                    });
                    break;
                case "idioms" or "tagDetails" or "budgets":
                    Error(k, Owner == GearGrammar.ModuleOwner.Armor
                        ? "budgets are the held file's block (spec 3.9.12.4)"
                        : "idioms and tagDetails are the armor file's blocks (spec 3.8.19.3)");
                    break;
                case "depthsByPx" or "finish" or "finishByFamily" or "inkRoles" or "byMaterial" or "surfaces" or "motifs" or "motifRows" or "keepouts" or "levels":
                    Error(k, "a shared-only block: the tier, finish, surface and level rows are the Foundation's, in gear-details.json; " +
                             "a track files a request instead (spec 14.1.2.8)");
                    break;
                default:
                    Notice(k, "unknown key, ignored");
                    break;
            }
        }
    }

    private void Guarded(Action read)
    {
        try { read(); }
        catch (RowError e) { Error(e.Path, e.Message); }
    }

    private void ReadModuleVariants(JsonObject o)
    {
        foreach (var (module, node) in Entries(o))
        {
            var p = "moduleVariants." + module;
            if (Row(() => Obj(node, p)) is not { } words) continue;
            foreach (var (word, row) in Entries(words))
            {
                if (row is JsonObject ro) ModuleVariants.Add((module, word, ro, Join(p, word)));
                else Error(Join(p, word), "a variant is a data row (an object), never a bare value (D172)");
            }
        }
    }

    // ---- blocks any file may carry ---------------------------------------------------------------------------------

    private void ReadTiers(JsonObject o)
    {
        foreach (var (id, node) in Entries(o))
            if (Row(() => ReadTier(id, node, "tiers." + id)) is { } t) Tiers.Add(t);
    }

    private TierRow ReadTier(string id, JsonNode? node, string path)
    {
        var o = Obj(node, path);
        if (!o.TryGetPropertyValue("axis", out var axisNode))
            throw new RowError(path, "a tier row with no axis: every tier row declares its axis and its type (spec 3.7.8, RV4R-42)");
        var axis = Str(axisNode, path + ".axis");
        if (GearGrammar.QNumber(axis) == 0)
            throw new RowError(path + ".axis", $"'{axis}' is not a tier axis ({string.Join(", ", GearGrammar.TierAxes)})");
        var typeWord = Str(Required(o, "type", path), path + ".type");
        var ti = GearGrammar.IndexOf(GearGrammar.TierRowTypes, typeWord);
        if (ti < 0) throw new RowError(path + ".type", $"'{typeWord}' is not a row type (lerp, rung, gated)");
        var type = (GearGrammar.TierRowType)ti;
        IReadOnlyList<double>? numbers = null;
        IReadOnlyList<string>? words = null;
        int? from = null;
        var quantities = new Dictionary<string, IReadOnlyList<double>>(StringComparer.Ordinal);
        switch (type)
        {
            case GearGrammar.TierRowType.Lerp:
                numbers = Nums(Required(o, "v", path), path + ".v", 2);
                foreach (var (k, _) in Entries(o))
                    if (k is not ("axis" or "type" or "v")) throw new RowError(Join(path, k), "a lerp row is { axis, type, v: [t1, t4] }");
                break;
            case GearGrammar.TierRowType.Rung:
            {
                var a = Arr(Required(o, "v", path), path + ".v");
                if (a.Count != GearGrammar.MaxTier) throw new RowError(path + ".v", "a rung has four entries, T1-T4");
                if (a.All(e => e is JsonValue v && v.GetValueKind() == JsonValueKind.Number))
                {
                    numbers = Nums(a, path + ".v", GearGrammar.MaxTier);
                    // "monotone in its axis's direction" (spec 3.7.8): a numeric rung only ever rises or only ever falls,
                    // so no tier reads LESS fine than the one below it on its own axis.
                    var up = numbers.Zip(numbers.Skip(1)).All(p => p.Second >= p.First);
                    var down = numbers.Zip(numbers.Skip(1)).All(p => p.Second <= p.First);
                    if (!up && !down) throw new RowError(path + ".v", "a numeric rung is monotone (it only rises or only falls, spec 3.7.8)");
                }
                else words = Words(a, path + ".v");
                foreach (var (k, _) in Entries(o))
                    if (k is not ("axis" or "type" or "v")) throw new RowError(Join(path, k), "a rung row is { axis, type, v: [t1, t2, t3, t4] }");
                break;
            }
            default:
                from = Int(Required(o, "from", path), path + ".from");
                if (from is < GearGrammar.MinTier or > GearGrammar.MaxTier) throw new RowError(path + ".from", "a gated row enters at a tier 1-4");
                foreach (var (k, v) in Entries(o))
                {
                    if (k is "axis" or "type" or "from") continue;
                    if (k == "v") numbers = [Num(v, path + ".v")];
                    else quantities[k] = Nums(v, Join(path, k), 2);
                }
                break;
        }
        return new TierRow(id, axis, type, numbers, words, from, quantities, Owner);
    }

    private static readonly string[] ModuleKeys = ["bind", "depth", "axes", "variants", "params", "budget", "role", "firstPerson"];

    private void ReadModules(JsonObject o)
    {
        foreach (var (id, node) in Entries(o))
            if (Row(() => ReadModule(id, node, "modules." + id)) is { } m) Modules.Add((id, m));
    }

    private ModuleRow ReadModule(string id, JsonNode? node, string path)
    {
        var o = Obj(node, path);
        OnlyKnown(o, path, ModuleKeys);
        var bind = new List<GearGrammar.AnchorKind>();
        var bindWords = Words(Required(o, "bind", path), path + ".bind");
        if (bindWords.Count == 0) throw new RowError(path + ".bind", "a module binds to at least one anchor kind");
        foreach (var w in bindWords)
            bind.Add(GearGrammar.AnchorOf(w) ?? throw new RowError(path + ".bind", $"'{w}' is not an anchor kind ({string.Join(", ", GearGrammar.AnchorWords)})"));

        // The ladder: all five columns, or the module has no LOD ladder and the mesher could not honour it per level
        // (D173, D175; T54's "a module with no LOD ladder").
        if (!o.TryGetPropertyValue("depth", out var depthNode))
            throw new RowError(path + ".depth", "a module with no LOD ladder (depth over v, lodH, lod0, lod1, lod2; D173)");
        var d = Obj(depthNode, path + ".depth");
        foreach (var (k, _) in Entries(d))
            if (GearGrammar.IndexOf(GearGrammar.LadderColumns, k) < 0)
                throw new RowError(Join(path + ".depth", k), $"'{k}' is not a ladder column ({string.Join(", ", GearGrammar.LadderColumns)})");
        IReadOnlyList<string> Cell(string col)
        {
            var p = path + ".depth." + col;
            if (!d.TryGetPropertyValue(col, out var c))
                throw new RowError(p, "a module with no LOD ladder: every column v, lodH, lod0, lod1, lod2 is written (D173)");
            var cell = c is JsonArray ? Words(c, p) : [Str(c, p)];
            if (cell.Count == 0) throw new RowError(p, "an empty ladder cell");
            foreach (var w in cell)
                if (GearGrammar.IndexOf(GearGrammar.LadderWords, w) < 0)
                    throw new RowError(p, $"'{w}' is not a depth ({string.Join(", ", GearGrammar.LadderWords)})");
            if (cell.Count > 1 && cell.Any(w => w is GearGrammar.DepthNone or GearGrammar.DepthByDepth))
                throw new RowError(p, "'none' and 'byDepth' stand alone in a cell, never in a list");
            // W9 (the plan's lint table: "a detail rung that says ink at a level without a chart is a load error"; D168).
            // LOD1 and LOD2 carry no surface chart, so a per-pixel record cannot draw there: a paint word in their cell
            // promises a detail nothing keeps, and the module would vanish at distance with nothing said. Its far form is
            // tint (the records baked into vertex colour) or none. And tint is ONLY that far form: at v, lodH or lod0 the
            // records draw themselves (ink, film), so a tint there would be a bake nobody reads.
            var chart = GearGrammar.IsChartColumn(col);
            if (!chart && cell.Contains(GearGrammar.DepthFilm))
                throw new RowError(p, $"a level with no surface chart (D168) cannot draw INK: '{GearGrammar.DepthFilm}' is a chart level's paint; its far rung is '{GearGrammar.DepthTint}' or 'none'");
            // Every file keeps the rule, the held one included: its two rows that wrote `"lod1": "ink"` (w.wrap,
            // w.lamination) write tint since request W9-3 (review2 N-S2-16 (5)), so the held exemption that kept the whole
            // held extension from being refused (spec 3.8.19.1) is gone.
            if (!chart && cell.Contains(GearGrammar.DepthWords[(int)GearGrammar.Depth.Ink]))
                throw new RowError(p, $"a level with no surface chart (D168) cannot draw INK: its far rung is '{GearGrammar.DepthTint}' or 'none'");
            if (chart && cell.Contains(GearGrammar.DepthTint))
                throw new RowError(p, $"'{GearGrammar.DepthTint}' is the chartless levels' form (lod1, lod2: the records baked into vertex colour); at {col} the records draw as 'ink' or '{GearGrammar.DepthFilm}'");
            return cell;
        }
        var ladder = new DepthLadder(Cell("v"), Cell("lodH"), Cell("lod0"), Cell("lod1"), Cell("lod2"));

        var axes = Words(Required(o, "axes", path), path + ".axes");
        foreach (var a in axes)
            if (GearGrammar.QNumber(a) == 0) throw new RowError(path + ".axes", $"'{a}' is not a tier axis ({string.Join(", ", GearGrammar.TierAxes)})");

        var variantsNode = Obj(Required(o, "variants", path), path + ".variants");
        var words = new List<string>();
        var variants = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var (w, v) in Entries(variantsNode))
        {
            if (v is not JsonObject vo) throw new RowError(Join(path + ".variants", w), "a variant is a data row (an object), never a bare value (D172)");
            words.Add(w);
            variants[w] = vo;
        }
        if (words.Count == 0) throw new RowError(path + ".variants", "a module has at least one variant (a kind with no form draws nothing)");

        var pr = Obj(Required(o, "params", path), path + ".params");
        foreach (var (k, _) in Entries(pr))
            if (GearGrammar.IndexOf(GearGrammar.SizeBlockWords, k) < 0)
                throw new RowError(Join(path + ".params", k), "params holds the size blocks worn and held only (D173)");
        JsonObject? worn = pr.TryGetPropertyValue("worn", out var wn) ? Obj(wn, path + ".params.worn") : null;
        JsonObject? held = pr.TryGetPropertyValue("held", out var hn) ? Obj(hn, path + ".params.held") : null;
        if (worn is null && held is null) throw new RowError(path + ".params", "a module has a worn or a held size block (D173)");

        var bu = Obj(Required(o, "budget", path), path + ".budget");
        foreach (var (k, _) in Entries(bu))
            if (k is not ("perInstance" or "lookCap" or "held" or "repeatCap")) throw new RowError(Join(path + ".budget", k), "a budget is { perInstance: [lod0, lod1, lod2], held: [v, lod0, lod1, lod2], lookCap, repeatCap }");
        var per = Nums(Required(bu, "perInstance", path + ".budget"), path + ".budget.perInstance", 3);
        if (per.Any(x => x < 0 || x != Math.Floor(x))) throw new RowError(path + ".budget.perInstance", "vertex estimates are whole numbers, 0 or more");
        var cap = Int(Required(bu, "lookCap", path + ".budget"), path + ".budget.lookCap");
        if (cap < 0) throw new RowError(path + ".budget.lookCap", "a look cap is 0 or more");
        // FW1 (JF's flag 8): the held per-unit row, required exactly where the module has a held size block (a held host
        // draws it, so its count must be the held one) and refused where it has none (a number no host reads).
        HeldModuleBudget? heldBudget = null;
        if (bu["held"] is { } hb)
        {
            if (held is null) throw new RowError(path + ".budget.held", "a held budget on a module with no params.held: no held host draws it");
            var hv = Nums(hb, path + ".budget.held", 4);
            if (hv.Any(x => x < 0 || x != Math.Floor(x))) throw new RowError(path + ".budget.held", "vertex estimates are whole numbers, 0 or more");
            heldBudget = new HeldModuleBudget((int)hv[0], (int)hv[1], (int)hv[2], (int)hv[3]);
        }
        else if (held is not null && Owner == GearGrammar.ModuleOwner.Shared)
            throw new RowError(path + ".budget", "a shared module with params.held carries budget.held [v, lod0, lod1, lod2], measured on a held host (FW1: a held instance is not a worn one's count)");

        // FW3a: a module whose own variants repeat along a closed edge ("along": "repeat") spaces them by its size blocks'
        // repeatPitch1 (copy footprints at T1, read through the density law) and reports them against its own allowance,
        // so both are required exactly there: a repeating form with no spacing would fall back to running along the
        // edge (a notice at build time), and an allowance on a module that never repeats is a number nothing reads.
        int? repeatCap = null;
        if (bu["repeatCap"] is { } rc)
        {
            repeatCap = Int(rc, path + ".budget.repeatCap");
            if (repeatCap < 0) throw new RowError(path + ".budget.repeatCap", "a repeat allowance is 0 or more");
        }
        var repeating = words.Where(w => variants[w]["along"] is not null).ToList();
        if (repeating.Count > 0)
        {
            if (repeatCap is null)
                throw new RowError(path + ".budget", $"variants {string.Join(", ", repeating)} repeat along a closed edge: the budget carries repeatCap, their allowance of copies per look (FW3a)");
            foreach (var (block, word) in new[] { (worn, "worn"), (held, "held") })
                if (block is not null && !(block["repeatPitch1"] is JsonValue pv && pv.TryGetValue<double>(out var pitch) && pitch > 0))
                    throw new RowError($"{path}.params.{word}", $"variants {string.Join(", ", repeating)} repeat along a closed edge: params.{word} carries repeatPitch1, their spacing at T1 in copy footprints, above 0 (FW3a)");
        }
        else if (repeatCap is not null)
            throw new RowError(path + ".budget.repeatCap", "a repeat allowance on a module with no variant that repeats (\"along\": \"repeat\")");

        var role = Str(Required(o, "role", path), path + ".role");
        o.TryGetPropertyValue("firstPerson", out var fp);
        return new ModuleRow(id, Owner, bind, ladder, axes, words, variants, worn, held,
                             new ModuleBudget((int)per[0], (int)per[1], (int)per[2], cap) { Held = heldBudget, RepeatCap = repeatCap }, role, fp);
    }

    private void ReadKits(JsonObject o)
    {
        foreach (var (id, node) in Entries(o))
        {
            var p = "trimKits." + id;
            if (Row(() => ReadKit(id, node, p)) is { } kit) Kits.Add((kit, p));
        }
    }

    private TrimKit ReadKit(string id, JsonNode? node, string path)
    {
        var o = Obj(node, path);
        OnlyKnown(o, path, "material", "calls");
        var material = Str(Required(o, "material", path), path + ".material");
        var a = Arr(Required(o, "calls", path), path + ".calls");
        if (a.Count == 0) throw new RowError(path + ".calls", "a kit has at least one call");
        var calls = new List<ModuleCall>();
        for (var i = 0; i < a.Count; i++) calls.Add(Call(a[i], $"{path}.calls[{i}]"));
        return new TrimKit(id, Owner, material, calls);
    }

    private static ModuleCall Call(JsonNode? node, string path)
        => SelectorParser.ParseCall(Obj(node, path), out var error) is { } call
            ? call
            : throw new RowError(path, $"a call in another shape: {error} (T-D1, D172)");

    private IdiomRow ReadIdiom(string id, JsonNode? node, string path)
    {
        var o = Obj(node, path);
        OnlyKnown(o, path, "edges", "surface", "sil3", "sig4", "miss");
        var edges = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (cls, k) in Entries(Obj(Required(o, "edges", path), path + ".edges")))
            edges[cls] = Str(k, path + ".edges." + cls);
        var surface = new List<ModuleCall>();
        if (o.TryGetPropertyValue("surface", out var sn))
        {
            var a = Arr(sn, path + ".surface");
            for (var i = 0; i < a.Count; i++) surface.Add(Call(a[i], $"{path}.surface[{i}]"));
        }
        IReadOnlyList<IdiomEntry> Entries3(string key)
        {
            var list = new List<IdiomEntry>();
            if (!o.TryGetPropertyValue(key, out var n)) return list;
            var a = Arr(n, path + "." + key);
            for (var i = 0; i < a.Count; i++)
            {
                var p = $"{path}.{key}[{i}]";
                var e = Obj(a[i], p);
                if (e.ContainsKey("asset"))
                {
                    // An asset entry { asset, slot, ...placement } (spec 3.8.19.3): the archetype and slot are AR1a's to
                    // resolve (T91); here only its shape, so a typo'd call never passes as an asset.
                    if (e.ContainsKey("m")) throw new RowError(p, "an idiom entry is a call or an asset entry, never both");
                    Str(e["asset"], p + ".asset");
                    Str(Required(e, "slot", p), p + ".slot");
                    list.Add(new IdiomEntry(null, e));
                }
                else list.Add(new IdiomEntry(Call(e, p), null));
            }
            return list;
        }
        var miss = Str(Required(o, "miss", path), path + ".miss");
        if (miss != "edge") throw new RowError(path + ".miss", "the one miss policy is 'edge' (a magenta-banded edge, D21)");
        return new IdiomRow(id, edges, surface, Entries3("sil3"), Entries3("sig4"), miss);
    }

    private static TagDetailRow ReadTagDetail(JsonNode? node, string path)
    {
        var o = Obj(node, path);
        var match = Str(Required(o, "match", path), path + ".match");
        if (!(match.StartsWith("tag:", StringComparison.Ordinal) || match.StartsWith("token:", StringComparison.Ordinal))
            || match.EndsWith(':'))
            throw new RowError(path + ".match", "a match is \"tag:<word>\" or \"token:<word>\" (D125)");
        var type = Str(Required(o, "type", path), path + ".type");
        var h = Obj(Required(o, "host", path), path + ".host");
        var he = h.Where(kv => !SelectorParser.IsProse(kv.Key)).ToList();
        if (he.Count != 1 || GearGrammar.IndexOf(GearGrammar.HostKinds, he[0].Key) < 0)
            throw new RowError(path + ".host", $"a host names exactly one of {string.Join(", ", GearGrammar.HostKinds)}");
        var host = (he[0].Key, Str(he[0].Value, path + ".host." + he[0].Key));
        switch (type)
        {
            case "module":
                foreach (var (k, _) in o)
                    if (!SelectorParser.IsProse(k) && k is not ("match" or "type" or "host" or "call"))
                        throw new RowError(Join(path, k), "a module row is { match, type, host, call }");
                return new TagDetailRow(match, type, host, Call(Required(o, "call", path), path + ".call"), null, 0);
            case "paramShift":
                foreach (var (k, _) in o)
                    if (!SelectorParser.IsProse(k) && k is not ("match" or "type" or "host" or "param" or "add"))
                        throw new RowError(Join(path, k), "a paramShift row is { match, type, host, param, add }");
                return new TagDetailRow(match, type, host, null, Str(Required(o, "param", path), path + ".param"),
                                        Int(Required(o, "add", path), path + ".add"));
            default:
                throw new RowError(path + ".type", "a tag row's type is module or paramShift (D125)");
        }
    }

    // ---- validation ------------------------------------------------------------------------------------------------

    /// <summary>What one file's rows may reference: the shared file's rows and, for an extension, its own.</summary>
    private sealed class View
    {
        public readonly Dictionary<string, ModuleRow> Modules = new(StringComparer.Ordinal);
        public readonly Dictionary<string, List<string>> Variants = new(StringComparer.Ordinal);
        public readonly Dictionary<string, TierRow> Tiers = new(StringComparer.Ordinal);
        public readonly Dictionary<string, TrimKit> Kits = new(StringComparer.Ordinal);
        public readonly HashSet<string> Families = new(StringComparer.Ordinal);
        public readonly HashSet<string> Patterns = new(StringComparer.Ordinal);

        public void Add(DetailFile f)
        {
            foreach (var (id, m) in f.Modules)
            {
                Modules.TryAdd(id, m);
                if (!Variants.ContainsKey(id)) Variants[id] = m.VariantWords.ToList();
            }
            foreach (var (module, word, _, _) in f.ModuleVariants)
                if (Variants.TryGetValue(module, out var list) && !list.Contains(word)) list.Add(word);
            foreach (var t in f.Tiers) Tiers.TryAdd(t.Id, t);
            foreach (var (k, _) in f.Kits) Kits.TryAdd(k.Id, k);
            if (f.Shared is { } s)
            {
                foreach (var (fam, _) in s.Surfaces) Families.Add(fam);
                foreach (var p in s.Patterns) Patterns.Add(p.Id);
            }
        }
    }

    /// <summary>Where a call is used, which decides what it may read (D173) and whether it must name an anchor.</summary>
    private enum CallPlace { Kit, Free, Child }

    public void ValidateShared()
    {
        if (Shared is not { } s) return;
        var view = new View();
        view.Add(this);

        if (s.DetailVersion < 1) Error("metadata.detailVersion", "must be 1 or more");
        var d = s.Depths;
        if (new[] { d.ReliefMinPx, d.InkLineMinPx, d.InkMinPeriodPx, d.InkFullPeriodPx, d.SilMinPlan }.Any(x => x <= 0))
            Error("depthsByPx", "every threshold is above 0 (spec 3.7.1)");
        if (d.InkMinPeriodPx > d.InkFullPeriodPx) Error("depthsByPx", "inkMinPeriodPx is at most inkFullPeriodPx (a pattern fades in, never out)");

        // The tier table's namespace: shared rows carry no prefix.
        foreach (var t in Tiers) NamespaceOf("tiers." + t.Id, t.Id);
        ValidateTierAxesCovered(view);

        foreach (var row in s.Finish)
        {
            var all = new[] { row.Raw.Rough, row.Raw.Spec, row.Raw.Metal, row.Polished.Rough, row.Polished.Spec, row.Polished.Metal };
            if (all.Any(x => x is < 0 or > 1)) Error("finish." + row.Class, "roughness, specular and metal are each 0-1");
        }
        foreach (var cls in _lint.ShadingClasses)
            if (s.Finish.All(f => f.Class != cls))
                Error("finish", $"the palette's shading class '{cls}' has no finish row: every surface of it would be unfinished (D121)");
        // FW1: a family row is 0-1 like a class row, and names a surface family (a key of `surfaces`), never a class.
        foreach (var row in s.FinishByFamily)
        {
            var all = new[] { row.Raw.Rough, row.Raw.Spec, row.Raw.Metal, row.Polished.Rough, row.Polished.Spec, row.Polished.Metal };
            if (all.Any(x => x is < 0 or > 1)) Error("finishByFamily." + row.Family, "roughness, specular and metal are each 0-1");
            if (s.Surfaces.All(x => x.Family != row.Family))
                Error("finishByFamily." + row.Family, $"'{row.Family}' is not a surface family (a key of surfaces): a family row overrides its class's row for that family only");
        }
        // FW1 (item 1): the sharp-rim angle is a crease angle, strictly between 0 and 180 degrees (BodyMesher refuses any other).
        if (!(s.Levels.SharpDeg > 0 && s.Levels.SharpDeg < 180)) Error("levels.sharpDeg", "the sharp-rim angle lies strictly between 0 and 180 degrees");

        ValidateInkRoles(s.InkRoles, view);

        // byMaterial: every palette key once, only palette keys (review 2, RV4R2-8), each to a family the surfaces
        // ladder knows and the engine packs (RF's fix 1).
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (mat, fam) in s.ByMaterial)
        {
            seen.Add(mat);
            if (!_lint.PaletteKeys.Contains(mat, StringComparer.Ordinal))
                Error("byMaterial." + mat, $"'{mat}' is not a material-palette.json key, so no item can ever reach this row (RV4R2-8)");
            if (!view.Families.Contains(fam))
                Error("byMaterial." + mat, $"'{fam}' is not a surface family of surfaces ({string.Join(", ", view.Families.OrderBy(x => x, StringComparer.Ordinal))})");
            else if (_lint.SurfaceFamilies is { } fams && !fams.Contains(fam, StringComparer.Ordinal))
                Error("byMaterial." + mat, $"'{fam}' is not a family the channel layout packs (SurfaceChart.SubClasses); it would draw as the miss");
        }
        foreach (var key in _lint.PaletteKeys)
            if (!seen.Contains(key))
                Error("byMaterial", $"the palette key '{key}' has no row: an item of that material would reach no surface family (RV4R2-8)");

        foreach (var (fam, ladder) in s.Surfaces)
        {
            if (_lint.SurfaceFamilies is { } fams && !fams.Contains(fam, StringComparer.Ordinal))
                Error("surfaces." + fam, $"'{fam}' is not a family the channel layout packs (SurfaceChart.SubClasses)");
            foreach (var p in ladder)
                if (!view.Patterns.Contains(p)) Error("surfaces." + fam, $"'{p}' is not a field pattern of patterns");
        }

        // patterns and motifs (F4b; API.md section 6): the file's rows ARE the vocabulary, but the process reads ONE copy
        // of it (PatternVocabulary.Shipped: the shader's pattern code space, the atlas's layers and every word list), so a
        // library is held to that copy: each row a word of it, in its order, its atlas flag the atlas's own layer list and
        // its cell the cell the atlas was built from. A library that differed would draw its words with another file's
        // codes and layers - the silent plausible default the 2026-09-18 audit found everywhere - so it is refused here.
        var vocab = PatternVocabulary.Shipped;
        foreach (var p in s.Patterns)
        {
            var path = "patterns." + p.Id;
            var layer = DetailAtlas.LayerIndex(p.Id);
            if (GearGrammar.IndexOf(GearGrammar.FieldPatterns, p.Id) < 0)
                Error(path, $"'{p.Id}' is not one of the {GearGrammar.FieldPatterns.Count} field patterns (GearGrammar.FieldPatterns, the process's vocabulary: {vocab.Source})");
            if (p.Atlas != layer >= 0)
                Error(path, $"atlas is {p.Atlas.ToString().ToLowerInvariant()}, but the detail atlas {(p.Atlas ? "has no" : "has a")} layer '{p.Id}' (DetailAtlas.LayerIds)");
            else if (layer >= 0 && (p.Cell?.Canonical ?? "") != (vocab.LayerCells[layer]?.Canonical ?? ""))
                Error(path, $"its cell is not the cell the detail atlas was built from ({vocab.Source})");
            if (p.Id != "plain" && p.Period <= 0) Error(path, "a pattern's period is above 0");
            if (p.Contrast is < 0 or > 1) Error(path, "a contrast is 0-1");
            if (p.Aniso is < 0 or > 1) Error(path, "an anisotropy is 0-1");
        }
        foreach (var id in GearGrammar.FieldPatterns)
            if (!view.Patterns.Contains(id)) Error("patterns", $"the field pattern '{id}' has no row");
        if (s.Patterns.Count == GearGrammar.FieldPatterns.Count && !s.Patterns.Select(p => p.Id).SequenceEqual(GearGrammar.FieldPatterns, StringComparer.Ordinal))
            Error("patterns", $"the field patterns are listed in the vocabulary's order (the shader's pattern codes): {string.Join(", ", GearGrammar.FieldPatterns)}");

        if (!s.Motifs.SequenceEqual(GearGrammar.Motifs, StringComparer.Ordinal))
            Error("motifs", $"the motifs are listed in the vocabulary's order (the shader's pattern codes): {string.Join(", ", GearGrammar.Motifs)}");
        foreach (var m in s.Motifs)
        {
            if (_lint.Reserved.Collision(m) is { } c) Error("motifs", $"the motif '{m}' is {c}, which already means something on screen (C2, T-D7)");
            if (s.MotifRows.All(r => r.Id != m)) Error("motifRows", $"the motif '{m}' has no row (its family and atlas flag)");
            if (GearGrammar.IndexOf(GearGrammar.FieldPatterns, m) >= 0) Error("motifs", $"'{m}' is a field pattern too: one code space names each word once");
        }
        foreach (var r in s.MotifRows)
        {
            var path = "motifRows." + r.Id;
            var layer = DetailAtlas.LayerIndex(r.Id);
            if (!s.Motifs.Contains(r.Id, StringComparer.Ordinal)) Error(path, $"'{r.Id}' is not in motifs (the word list is the code order; a row without a word is never drawn)");
            else if (GearGrammar.MotifFamilyOf(r.Id) is { } fam && fam != r.Family)
                Error(path, $"family {PatternCells.Word(r.Family)} differs from the process's vocabulary ({PatternCells.Word(fam)}, {vocab.Source})");
            if (r.Atlas != layer >= 0)
                Error(path, $"atlas is {r.Atlas.ToString().ToLowerInvariant()}, but the detail atlas {(r.Atlas ? "has no" : "has a")} layer '{r.Id}' (DetailAtlas.LayerIds)");
            else if (layer >= 0 && (r.Cell?.Canonical ?? "") != (vocab.LayerCells[layer]?.Canonical ?? ""))
                Error(path, $"its cell is not the cell the detail atlas was built from ({vocab.Source})");
        }

        foreach (var g in s.KeepOuts.GlyphReserves)
            if (g.S0 < 0 || g.S1 > 1 || g.S0 >= g.S1 || g.Theta0 >= g.Theta1)
                Error("keepouts.glyphReserve." + g.Name, "a reserve is s [s0, s1] with 0 <= s0 < s1 <= 1 and theta [th0, th1] with th0 < th1");
        if (s.KeepOuts.FeaturePad < 0) Error("keepouts.featurePad", "a pad is 0 or more");

        var lv = s.Levels;
        if (lv.HTiles <= 0) Error("levels.hTiles", "above 0");
        if (lv.HCellDiv < 1 || lv.VArmCellDiv < 1 || lv.HResident < 1) Error("levels", "hCellDiv, vArmCellDiv and hResident are 1 or more");
        // RF's fix 2: the hysteresis lives in the file, so it is linted here: a person must leave FARTHER than they
        // enter, or LOD-H would flicker at the edge (LodHRanking throws on both too).
        if (lv.HLeaveTiles < lv.HTiles) Error("levels.hLeaveTiles", $"hLeaveTiles {lv.HLeaveTiles} is below hTiles {lv.HTiles}: LOD-H would flicker at its edge");
        if (lv.HStealTiles < 0) Error("levels.hStealTiles", "the steal margin is 0 or more");

        if (s.Budgets.PatternsPerFragment is < 1 or > 2) Error("budgets.patternsPerFragment", "1 or 2: at most one border or band and one field per fragment (D176)");
        if (s.Budgets.InkRegionsPerLook < 1 || s.Budgets.InkRegionsPerLook > InkRegions.MaxRecords)
            Error("budgets.inkRegionsPerLook", $"1-{InkRegions.MaxRecords}: the region table's frozen size (D176)");
        // FW4w (D187): one closed word, because a misspelt "enforce" read as report (or the reverse) would arm or disarm
        // every budget gate without a word.
        if (!DetailBudgets.Modes.Contains(s.Budgets.Mode))
            Error("budgets.mode", $"'{s.Budgets.Mode}' is not a budgets mode ({string.Join(" or ", DetailBudgets.Modes)}; D187)");

        foreach (var (id, m) in Modules) ValidateModule(id, m, view);
        foreach (var (kit, path) in Kits) ValidateKit(kit, path, view);
        ValidateGlobalIds([this]);
    }

    public void ValidateExtension(DetailFile shared, IReadOnlyList<DetailFile> accepted)
    {
        var view = new View();
        view.Add(shared);
        view.Add(this);

        foreach (var t in Tiers)
        {
            NamespaceOf("tiers." + t.Id, t.Id);
            // An extension never redefines a shared tier row, under its own name or behind its prefix (spec 3.7.10):
            // a second row for a (axis, quantity) the shared table already holds is a second law.
            var bare = t.Id.StartsWith(Prefix, StringComparison.Ordinal) ? t.Id[Prefix.Length..] : t.Id;
            if (shared.Tiers.Any(s => s.Id == bare))
                Error("tiers." + t.Id, $"repeats the shared tier row '{bare}' (one law per axis and quantity, spec 3.7.8)");
        }
        ValidateTierAxesCovered(view);

        foreach (var (id, m) in Modules) ValidateModule(id, m, view);

        foreach (var (module, word, row, path) in ModuleVariants)
        {
            // D182: an extension ADDS a prefixed variant to a shared module, never redefines a shared word.
            var target = shared.Modules.FirstOrDefault(x => x.Id == module).Row;
            if (target is null)
            {
                Error(path, $"'{module}' is not a shared module of gear-details.json; an extension adds variants only to shared modules (D182)");
                continue;
            }
            if (!word.StartsWith(Prefix, StringComparison.Ordinal))
            {
                Error(path, target.VariantWords.Contains(word)
                    ? $"redefines the shared variant '{module}.{word}' (D182: an extension adds prefixed words, never a shared one)"
                    : $"the word '{word}' carries no '{Prefix}' prefix (an extension's variant words are namespaced, D182)");
                continue;
            }
            if (target.VariantWords.Contains(word) || ModuleVariants.Count(x => x.Module == module && x.Word == word) > 1)
                Error(path, $"the variant '{module}.{word}' is defined twice");
            ValidateVariantRow(path, row, view);
            if (ReachesShape(target.Depth) && _lint.Reserved.Collision(word) is { } c)
                Error(path, $"the variant '{word}' is {c}, which already means something on screen (C2, T-D7)");
        }

        foreach (var (kit, path) in Kits) ValidateKit(kit, path, view);

        foreach (var (idiom, path) in Idioms)
        {
            foreach (var (cls, kitId) in idiom.Edges)
            {
                var p = path + ".edges." + cls;
                if (GearGrammar.IndexOf(GearGrammar.EdgeClasses, cls) < 0)
                    Error(p, $"'{cls}' is not an edge class ({string.Join(", ", GearGrammar.EdgeClasses)})");
                else if (!GearGrammar.EdgeTakesModules(cls))
                    Error(p, $"an {cls} edge takes no module (spec 3.8.4), so a kit there binds nothing");
                if (!view.Kits.ContainsKey(kitId)) Error(p, $"no trim kit '{kitId}' (shared or {Prefix}-prefixed)");
            }
            for (var i = 0; i < idiom.Surface.Count; i++) ValidateCall(idiom.Surface[i], $"{path}.surface[{i}]", view, CallPlace.Free, 0);
            foreach (var (key, list) in new[] { ("sil3", idiom.Sil3), ("sig4", idiom.Sig4) })
                for (var i = 0; i < list.Count; i++)
                    if (list[i].Call is { } call) ValidateCall(call, $"{path}.{key}[{i}]", view, CallPlace.Free, 0);
        }
        foreach (var (row, path) in TagDetails)
        {
            if (row.Host is { } h) ValidateHost(h, path + ".host", view);
            if (row.Call is { } call)
            {
                if (call.Host is not null) Error(path + ".call.host", "a tag row's call takes the row's host, never its own");
                ValidateCall(call, path + ".call", view, CallPlace.Free, 0);
            }
        }
        if (HeldBudgets is { } hb && (hb.V < 0 || hb.Lod0 < 0 || hb.Lod1 < 0 || hb.Lod2 < 0))
            Error("budgets", "vertex budgets are 0 or more");

        var all = new List<DetailFile> { shared };
        all.AddRange(accepted);
        all.Add(this);
        ValidateGlobalIds(all);
    }

    /// <summary>Every module's axes name an axis that has a tier row this file can see (T54: "a module axis with no
    /// row"), so a kind can never claim a quality its tier law never moves.</summary>
    private void ValidateTierAxesCovered(View view)
    {
        foreach (var (id, m) in Modules)
            foreach (var axis in m.Axes)
                if (!view.Tiers.Values.Any(t => t.Axis == axis))
                    Error($"modules.{id}.axes", $"the axis '{axis}' has no tier row: every axis a module names has a typed row (spec 3.7.8)");
    }

    /// <summary>The namespace rule of a merged block's id (spec 3.7.10; T54): a shared id carries no prefix, an
    /// extension id its own file's and never the other's.</summary>
    private void NamespaceOf(string path, string id)
    {
        var armor = id.StartsWith(GearGrammar.ArmorPrefix, StringComparison.Ordinal);
        var held = id.StartsWith(GearGrammar.HeldPrefix, StringComparison.Ordinal);
        switch (Owner)
        {
            case GearGrammar.ModuleOwner.Shared when armor || held:
                Error(path, $"a shared row carries no prefix ('{id}' is namespaced like an extension's, spec 3.7.10)");
                break;
            case GearGrammar.ModuleOwner.Armor when !armor:
                Error(path, held ? $"'{id}' carries the held prefix in the armor file (spec 3.7.10)"
                                 : $"'{id}' carries no '{GearGrammar.ArmorPrefix}' prefix: every id of the armor file's merged blocks does (spec 3.7.10)");
                break;
            case GearGrammar.ModuleOwner.Held when !held:
                Error(path, armor ? $"'{id}' carries the armor prefix in the held file (spec 3.7.10)"
                                  : $"'{id}' carries no '{GearGrammar.HeldPrefix}' prefix: every id of the held file's merged blocks does (spec 3.7.10)");
                break;
        }
    }

    private void ValidateInkRoles(InkRoleTable ink, View view)
    {
        foreach (var (role, f) in ink.Factors)
            if (f <= 0) Error("inkRoles." + role, "a value factor is above 0");
        if (ink.EdgeRow.Length > 0)
        {
            if (!view.Tiers.TryGetValue(ink.EdgeRow, out var t))
                Error("inkRoles.ink.edge", $"names no tier row '{ink.EdgeRow}'");
            else if (t.Type != GearGrammar.TierRowType.Gated || !t.Quantities.ContainsKey("value"))
                Error("inkRoles.ink.edge", $"'{ink.EdgeRow}' is not a gated row with a value quantity (the edge highlight's factor)");
        }
        if (ink.BrightLumaCap is <= 0 or > 1) Error("inkRoles.brightLumaCap", "a luma cap is in (0, 1]");
        foreach (var r in ink.BrightRoles)
            if (GearGrammar.IndexOf(GearGrammar.InkRoles, r) < 0) Error("inkRoles.brightRoles", $"'{r}' is not an ink role");
        foreach (var (role, f) in ink.Roughness)
            if (f is < 0 or > 1) Error("inkRoles.roughness." + role, "a roughness factor is 0-1 (0 = none)");
    }

    /// <summary>A module row in the one schema (D173), in its namespace, its role a role, its size blocks the ones its
    /// owner's hosts read, its variants data rows that bind, and its words free of every reserved word (T-D7).</summary>
    private void ValidateModule(string id, ModuleRow m, View view)
    {
        var path = "modules." + id;
        // The namespace first (a missing or foreign prefix names the real problem), then the closed kind list: a kind
        // is behaviour, one generic emitter each, so a 21st kind is a Foundation request, never a row (D172).
        NamespaceOf(path, id);
        if (GearGrammar.OwnerOfModule(id) is null && GearGrammar.OwnerOfModule(Prefix + id) is null)
            Error(path, $"'{id}' is not one of the 20 module kinds (GearGrammar.ModuleKinds, closed: a kind is behaviour; a new form is a variant row, D172)");
        if (GearGrammar.IndexOf(GearGrammar.SurfaceRoles, m.Role) < 0 && GearGrammar.IndexOf(GearGrammar.InkRoles, m.Role) < 0)
            Error(path + ".role", $"'{m.Role}' is neither a surface role nor an ink role (spec 3.7.4)");
        // The size blocks a module's owner can bind (D173): a shared module serves worn and held hosts, so it has both;
        // an armor module never binds a held host and a held module never a worn one, so the other block is dead weight
        // a builder could one day read by mistake.
        switch (Owner)
        {
            case GearGrammar.ModuleOwner.Shared when m.Worn is null || m.Held is null:
                Error(path + ".params", "a shared module serves worn and held hosts: both size blocks, worn (plan) and held (tiles) (D173)");
                break;
            case GearGrammar.ModuleOwner.Armor when m.Worn is null || m.Held is not null:
                Error(path + ".params", "an armor module has a worn block and no held block (it never binds a held host, D173)");
                break;
            case GearGrammar.ModuleOwner.Held when m.Held is null || m.Worn is not null:
                Error(path + ".params", "a held module has a held block and no worn block (it never binds a worn host, D173)");
                break;
        }
        foreach (var (block, node) in new[] { ("worn", m.Worn), ("held", m.Held) })
            if (node is not null) ValidateValues($"{path}.params.{block}", node, view);
        foreach (var w in m.VariantWords)
        {
            var vp = $"{path}.variants.{w}";
            if (w.StartsWith('_')) Error(vp, "a variant word never starts with '_' (that is a prose key)");
            ValidateVariantRow(vp, m.Variants[w], view);
        }
        if (ReachesShape(m.Depth))
        {
            if (_lint.Reserved.Collision(id) is { } c) Error(path, $"the kind '{id}' is {c}, which already means something on screen (C2, T-D7)");
            foreach (var w in m.VariantWords)
                if (_lint.Reserved.Collision(w) is { } cw)
                    Error($"{path}.variants.{w}", $"the variant '{w}' is {cw}, which already means something on screen (C2, T-D7)");
        }
    }

    /// <summary>Whether a module's ladder ever draws SHAPE (SIL, RELIEF, a crease, or byDepth, which may resolve to
    /// either): T-D7 binds every kind name and variant that reaches SIL or RELIEF, because an outline reads as a word.</summary>
    private static bool ReachesShape(DepthLadder d)
        => new[] { d.V, d.LodH, d.Lod0, d.Lod1, d.Lod2 }.SelectMany(c => c)
               .Any(w => w is "sil" or "relief" or "crease" or GearGrammar.DepthByDepth);

    /// <summary>
    /// A variant's data row (D172): the keys that NAME something must name a real word, so a profile can never point at
    /// a role, a motif, a region or a tier row that is not there: <c>role</c>/<c>core</c> (a role), <c>roles</c>,
    /// <c>motif</c>, <c>region</c> (an INK region kind), <c>hOverR</c> and <c>lengthBy</c> (a number, or a tier row id),
    /// the 1D profiles (<c>revolve</c>, <c>profile</c>, a list <c>section</c>: pairs whose first coordinate never
    /// falls), the CBS templates (<c>parts</c>: objects with an <c>id</c> and a <c>kind</c>, ids unique) and a strand
    /// (an object with a <c>kind</c>). A value factor typed in a variant is refused: every INK value factor is an ink
    /// role (T54).
    /// </summary>
    private void ValidateVariantRow(string path, JsonObject row, View view)
    {
        foreach (var (k, v) in Entries(row))
        {
            var p = Join(path, k);
            try
            {
                switch (k)
                {
                    case "revolve" or "profile":
                        Pairs(v, p);
                        break;
                    case "section" when v is JsonArray:
                        Pairs(v, p);
                        break;
                    case "parts":
                    {
                        var a = Arr(v, p);
                        if (a.Count == 0) throw new RowError(p, "a template has at least one part");
                        var ids = new HashSet<string>(StringComparer.Ordinal);
                        for (var i = 0; i < a.Count; i++)
                        {
                            var po = Obj(a[i], $"{p}[{i}]");
                            if (!ids.Add(Str(Required(po, "id", $"{p}[{i}]"), $"{p}[{i}].id"))) throw new RowError($"{p}[{i}].id", "a part id appears twice in one template");
                            Str(Required(po, "kind", $"{p}[{i}]"), $"{p}[{i}].kind");
                        }
                        break;
                    }
                    case "strand":
                        Str(Required(Obj(v, p), "kind", p), p + ".kind");
                        break;
                    case "hOverR" or "lengthBy" when v is JsonValue sv && sv.GetValueKind() == JsonValueKind.String:
                        if (!view.Tiers.ContainsKey(sv.GetValue<string>())) throw new RowError(p, $"names no tier row '{sv.GetValue<string>()}'");
                        break;
                    case "hOverR":
                        Num(v, p);
                        break;
                    case "lengthBy":
                        throw new RowError(p, "lengthBy names a tier row");
                    case "along":
                        // FW3a: how a form goes along a line. One word, "repeat" (a point form repeats round a closed
                        // edge, like rivets); a form that RUNS along its line (a comb's fin) writes no key at all.
                        if (Str(v, p) != "repeat") throw new RowError(p, $"'{Str(v, p)}' is not how a form goes along a line (the one word is 'repeat'; a form that runs along the line writes no key)");
                        break;
                    default:
                        ValidateValue(p, k, v, view);
                        break;
                }
            }
            catch (RowError e) { Error(e.Path, e.Message); }
        }
    }

    /// <summary>Every key of a size block or a call's params that names something (role, motif) names a real word, and
    /// no key types an INK value factor (T54).</summary>
    private void ValidateValues(string path, JsonObject o, View view)
    {
        foreach (var (k, v) in Entries(o))
        {
            try { ValidateValue(Join(path, k), k, v, view); }
            catch (RowError e) { Error(e.Path, e.Message); }
        }
    }

    private static readonly string[] ValueFactorKeys = ["value", "factor", "valueFactor", "inkValue"];

    private void ValidateValue(string path, string key, JsonNode? v, View view)
    {
        if (SelectorParser.IsTierRung(v, out var rung))
        {
            foreach (var (t, rv) in rung!) ValidateValue($"{path}.{t}", key, rv, view);
            return;
        }
        switch (key)
        {
            case "role" or "core":
            {
                var w = Str(v, path);
                if (GearGrammar.IndexOf(GearGrammar.SurfaceRoles, w) < 0 && GearGrammar.IndexOf(GearGrammar.InkRoles, w) < 0)
                    throw new RowError(path, $"'{w}' is neither a surface role nor an ink role (spec 3.7.4)");
                break;
            }
            case "roles":
                foreach (var w in Words(v, path))
                    if (GearGrammar.IndexOf(GearGrammar.SurfaceRoles, w) < 0 && GearGrammar.IndexOf(GearGrammar.InkRoles, w) < 0)
                        throw new RowError(path, $"'{w}' is neither a surface role nor an ink role (spec 3.7.4)");
                break;
            case "motif":
            {
                var w = Str(v, path);
                if (GearGrammar.MotifFamilyOf(w) is null) throw new RowError(path, $"'{w}' is not one of the {GearGrammar.Motifs.Count} motifs (gear-details.json motifs, spec 3.7.6)");
                break;
            }
            case "region":
            {
                var w = Str(v, path);
                if (GearGrammar.IndexOf(GearGrammar.InkRegionKinds, w) < 0) throw new RowError(path, $"'{w}' is not an INK region kind (border, band, field)");
                break;
            }
            default:
                if (GearGrammar.IndexOf(ValueFactorKeys, key) >= 0 && v is JsonValue nv && nv.GetValueKind() == JsonValueKind.Number)
                    throw new RowError(path, "a value factor typed outside inkRoles: every INK value factor is an ink role (spec 3.7.4, T54)");
                break;
        }
    }

    private static void Pairs(JsonNode? v, string path)
    {
        var a = Arr(v, path);
        if (a.Count < 2) throw new RowError(path, "a profile has at least two points");
        double? last = null;
        for (var i = 0; i < a.Count; i++)
        {
            var pt = Nums(a[i], $"{path}[{i}]", 2);
            if (last is { } l && pt[0] < l) throw new RowError($"{path}[{i}]", "a profile's first coordinate never falls (a profile is a function of it)");
            last = pt[0];
        }
    }

    /// <summary>A trim kit (D173): a material family the surfaces ladder knows, then calls that are RELIEF and INK only
    /// and bind where the kit is placed (an edge or a ring), each in the one call shape.</summary>
    private void ValidateKit(TrimKit kit, string path, View view)
    {
        NamespaceOf(path, kit.Id);
        if (!view.Families.Contains(kit.Material))
            Error(path + ".material", $"'{kit.Material}' is not a surface family of surfaces");
        for (var i = 0; i < kit.Calls.Count; i++) ValidateCall(kit.Calls[i], $"{path}.calls[{i}]", view, CallPlace.Kit, 0);
    }

    /// <summary>
    /// One call, against the rows it may see (D172, D173; T-D1): its module a row of this file's view (never the other
    /// track's), every variant word it can draw a row of that module, its selector an anchor kind the module binds and
    /// an edge class that takes modules (else it binds nothing on any host), a kit call placed on an edge or a ring
    /// with no host of its own, a free call naming its anchor, no SIL in a kit, its named values real words, and its
    /// params read from its host's own size block: a call in the held file reading a key only <c>params.worn</c> has
    /// (or the reverse) would scale a held rivet by a worn pitch. Children recurse with the same rules.
    /// </summary>
    private void ValidateCall(ModuleCall call, string path, View view, CallPlace place, int depth)
    {
        if (!view.Modules.TryGetValue(call.Module, out var row))
        {
            var owner = GearGrammar.OwnerOfModule(call.Module);
            Error(path, owner is { } o && o != GearGrammar.ModuleOwner.Shared && o != Owner
                ? $"'{call.Module}' is the other track's module; a track never reads the other's rows (spec 14.1.2.5)"
                : $"no module '{call.Module}' in the library");
            return;
        }
        var words = view.Variants[call.Module];
        IEnumerable<string> drawn = call.Variant is not null ? new[] { call.Variant } : call.VariantByTier!.Values;
        foreach (var w in drawn)
            if (!words.Contains(w))
                Error(path, $"the variant word '{w}' has no row in '{call.Module}' (D172: every variant is a data row; a word with no row is a load error, T92)");

        if (call.At.Length == 0)
        {
            if (place != CallPlace.Kit)
                Error(path, "names no anchor ('at'): only a kit's calls bind where the kit is placed");
            else if (!row.Bind.Contains(GearGrammar.AnchorKind.Edge) && !row.Bind.Contains(GearGrammar.AnchorKind.Ring))
                Error(path, $"'{call.Module}' binds neither an edge nor a ring, so placed by a kit it binds nothing (T-D1)");
        }
        else if (SelectorParser.ParseAt(call.At, out _) is { } at)
        {
            var kind = GearGrammar.AnchorOf(at.Kind)!.Value;
            if (!row.Bind.Contains(kind))
                Error(path, $"at '{call.At}' binds nothing: '{call.Module}' binds {string.Join(", ", row.Bind.Select(GearGrammar.Word))}, never a {at.Kind} (T-D1)");
            if (kind == GearGrammar.AnchorKind.Edge && !GearGrammar.EdgeTakesModules(at.Name.Split('.')[0]))
                Error(path, $"at '{call.At}' binds nothing: an {at.Name.Split('.')[0]} edge takes no module (spec 3.8.4)");
        }

        if (call.Host is { } host)
        {
            if (place == CallPlace.Kit) Error(path + ".host", "a kit's call binds where the kit is placed; it names no host");
            else ValidateHost(host, path + ".host", view);
        }
        if (place == CallPlace.Kit && new[] { row.Depth.V, row.Depth.LodH, row.Depth.Lod0, row.Depth.Lod1, row.Depth.Lod2 }
                .Any(c => c.Contains("sil")))
            Error(path, $"'{call.Module}' draws SIL; a trim kit is RELIEF and INK only (D173)");

        ValidateValues(path + ".params", call.Params, view);
        // D173: which block the call's own params override is the host's. Shared kits serve both kinds of host, so
        // only the extensions have a side: the armor file dresses worn hosts, the held file held ones.
        var other = Owner switch
        {
            GearGrammar.ModuleOwner.Armor => (Mine: row.Worn, Theirs: row.Held, Name: "held"),
            GearGrammar.ModuleOwner.Held => (Mine: row.Held, Theirs: row.Worn, Name: "worn"),
            _ => (Mine: (JsonObject?)null, Theirs: (JsonObject?)null, Name: ""),
        };
        if (other.Theirs is { } theirs)
            foreach (var (k, _) in Entries(call.Params))
                if (theirs.ContainsKey(k) && !(other.Mine?.ContainsKey(k) ?? false))
                    Error($"{path}.params.{k}", $"a {(Owner == GearGrammar.ModuleOwner.Held ? "held" : "worn")} call reads params.{other.Name}: " +
                                                $"'{k}' is only in '{call.Module}''s {other.Name} block (D173)");

        for (var i = 0; i < call.Children.Count; i++)
            ValidateCall(call.Children[i], $"{path}.children[{i}]", view, CallPlace.Child, depth + 1);
    }

    /// <summary>A host names a real stratum, a surface family of the shared surfaces ladder (or a palette material) for a
    /// material host, and (in the armor file, where
    /// the layer kinds are the hosts) a real layer kind; asset ids and held part kinds are the tracks' data, bound by
    /// their own loaders (T91, T77).</summary>
    private void ValidateHost((string Kind, string Value) host, string path, View view)
    {
        switch (host.Kind)
        {
            case "stratum" when GearGrammar.StratumOrd(host.Value) < 0:
                Error(path, $"'{host.Value}' is not a stratum ({string.Join(", ", GearGrammar.Strata)})");
                break;
            case "kind" when Owner == GearGrammar.ModuleOwner.Armor && GearGrammar.IndexOf(GearGrammar.LayerKinds, host.Value) < 0:
                Error(path, $"'{host.Value}' is not a layer kind ({string.Join(", ", GearGrammar.LayerKinds)})");
                break;
            case "material" when !_lint.PaletteKeys.Contains(host.Value, StringComparer.Ordinal) && !view.Families.Contains(host.Value):
                Error(path, $"'{host.Value}' is neither a surface family nor a palette material");
                break;
        }
    }

    /// <summary>Ids are global across the gear-details files (spec 3.7.10): a module, tier row, kit or idiom id defined
    /// in two places is an error, so a name never resolves to the wrong file's row.</summary>
    private void ValidateGlobalIds(IReadOnlyList<DetailFile> files)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in files)
        {
            var ids = f.Modules.Select(x => ("modules", x.Id)).Concat(f.Tiers.Select(x => ("tiers", x.Id)))
                       .Concat(f.Kits.Select(x => ("trimKits", x.Kit.Id))).Concat(f.Idioms.Select(x => ("idioms", x.Row.Id)));
            foreach (var (block, id) in ids)
            {
                var where = $"{f.File} {block}.{id}";
                if (seen.TryGetValue(id, out var first))
                {
                    if (f == this) Error($"{block}.{id}", $"the id '{id}' is also {first}: ids are global across the gear files (spec 3.7.10)");
                }
                else seen[id] = where;
            }
        }
    }

    // ---- the merged library ----------------------------------------------------------------------------------------

    /// <summary>
    /// The one library (RV4-R4): the shared rows, then each accepted extension's, every table keyed by id. The
    /// extensions' <c>moduleVariants</c> are merged into their shared module's variants (D182), shared words first, then
    /// the armor file's, then the held file's, in file order, so the builders read one map. Every JSON node is
    /// materialised here, once, because a parsed JsonObject fills its own dictionary lazily on first read, and the
    /// builders read the rows from many threads at once (T53: equal bytes across 1 and 8 threads).
    /// </summary>
    public static GearDetailsConfig Assemble(DetailFile shared, IReadOnlyList<DetailFile> extensions, IReadOnlyList<string> notices)
    {
        var s = shared.Shared!;
        var tiers = new Dictionary<string, TierRow>(StringComparer.Ordinal);
        var modules = new Dictionary<string, ModuleRow>(StringComparer.Ordinal);
        var kits = new Dictionary<string, TrimKit>(StringComparer.Ordinal);
        var idioms = new Dictionary<string, IdiomRow>(StringComparer.Ordinal);
        var tags = new List<TagDetailRow>();
        HeldBudgets? held = null;
        foreach (var f in new[] { shared }.Concat(extensions))
        {
            foreach (var t in f.Tiers) tiers[t.Id] = t;
            foreach (var (id, m) in f.Modules) modules[id] = m;
            foreach (var (k, _) in f.Kits) kits[k.Id] = k;
            foreach (var (i, _) in f.Idioms) idioms[i.Id] = i;
            tags.AddRange(f.TagDetails.Select(x => x.Row));
            held ??= f.HeldBudgets;
        }
        foreach (var f in extensions)
            foreach (var (module, word, row, _) in f.ModuleVariants)
            {
                var m = modules[module];
                var variants = new Dictionary<string, JsonObject>(m.Variants, StringComparer.Ordinal) { [word] = row };
                modules[module] = m with { VariantWords = m.VariantWords.Append(word).ToArray(), Variants = variants };
            }
        foreach (var m in modules.Values)
        {
            foreach (var v in m.Variants.Values) Materialize(v);
            Materialize(m.Worn);
            Materialize(m.Held);
            Materialize(m.FirstPerson);
        }
        foreach (var k in kits.Values) foreach (var c in k.Calls) MaterializeCall(c);
        foreach (var i in idioms.Values)
        {
            foreach (var c in i.Surface) MaterializeCall(c);
            foreach (var e in i.Sil3.Concat(i.Sig4))
            {
                if (e.Call is { } c) MaterializeCall(c);
                Materialize(e.Asset);
            }
        }
        foreach (var t in tags) if (t.Call is { } c) MaterializeCall(c);

        return new GearDetailsConfig
        {
            DetailVersion = s.DetailVersion,
            Depths = s.Depths,
            Tiers = tiers,
            Finish = s.Finish.ToDictionary(f => f.Class, f => f, StringComparer.Ordinal),
            FinishByFamily = s.FinishByFamily.ToDictionary(f => f.Family, f => f, StringComparer.Ordinal),
            InkRoles = s.InkRoles,
            ByMaterial = s.ByMaterial.ToDictionary(x => x.Material, x => x.Family, StringComparer.Ordinal),
            Surfaces = s.Surfaces.ToDictionary(x => x.Family, x => x.Patterns, StringComparer.Ordinal),
            Patterns = s.Patterns.ToDictionary(p => p.Id, p => p, StringComparer.Ordinal),
            Motifs = s.Motifs,
            MotifRows = s.MotifRows.ToDictionary(m => m.Id, m => m, StringComparer.Ordinal),
            Modules = modules,
            TrimKits = kits,
            KeepOuts = s.KeepOuts,
            Levels = s.Levels,
            Budgets = s.Budgets,
            Idioms = idioms,
            TagDetails = tags,
            HeldBudgets = held,
            Notices = notices.ToArray(),
        };
    }

    private static void MaterializeCall(ModuleCall c)
    {
        Materialize(c.Params);
        foreach (var child in c.Children) MaterializeCall(child);
    }

    /// <summary>Forces every object and array under a node to build its own storage now (see <see cref="Assemble"/>).</summary>
    private static void Materialize(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (_, v) in o) Materialize(v);
                break;
            case JsonArray a:
                foreach (var v in a) Materialize(v);
                break;
        }
    }
}

/// <summary>
/// F4b (PLAN row F4b; requests F3-1 and F3-2): the ONE reader of a cellular pattern's <c>cell</c> block and of the motif
/// family words, shared by the library's loader (<see cref="DetailFile"/>) and the process's vocabulary
/// (<see cref="PatternVocabulary"/>), so the two can never read one row two ways. Everything here is a load error by name:
/// a cell shape outside <see cref="DetailAtlas.CellShapes"/>, a lattice that does not divide the tile at every mip, a
/// figure that would draw nothing. Pure: no clock, no RNG (the default salt is a hash of the row's own id).
/// </summary>
public static class PatternCells
{
    /// <summary>A cell block that will not read: its path and why (the loader turns it into one error line).</summary>
    public sealed class CellError(string path, string message) : Exception(message)
    {
        public string Path { get; } = path;
    }

    /// <summary>The motif family words as written in <c>motifRows.&lt;id&gt;.family</c>, in
    /// <see cref="GearGrammar.MotifFamily"/> order.</summary>
    public static readonly IReadOnlyList<string> FamilyWords = ["border", "field", "radial"];

    /// <summary>The family of a word, or null.</summary>
    public static GearGrammar.MotifFamily? FamilyOf(string word)
    {
        var i = GearGrammar.IndexOf(FamilyWords, word);
        return i < 0 ? null : (GearGrammar.MotifFamily)i;
    }

    /// <summary>The word of a family.</summary>
    public static string Word(GearGrammar.MotifFamily family) => FamilyWords[(int)family];

    private static readonly string[] CellKeys = ["texels", "stagger", "jitter", "relief", "ground", "bevel", "line", "salt", "figures"];
    private static readonly string[] FigureKeys = ["shape", "r", "at", "turn", "lobes", "lobeDepth", "width", "inner"];

    /// <summary>
    /// Reads one <c>cell</c> block. <c>texels</c> is [U, rowStep], each a power of two from 4 to 256 (a period that does
    /// not divide the tile shows a seam, and only a power of two keeps dividing every mip: R3, FP's probe 2), and a
    /// staggered lattice needs two rows to fit the tile, so its doubled period still divides it. <c>stagger</c> is 0-0.5
    /// of U, <c>jitter</c> 0-0.25 of U, <c>relief</c> raised or carved, <c>ground</c> the raised ground's height (0-0.9,
    /// default 0.4), <c>bevel</c> the raised step's width (0.5-8 texels, default 1.5), <c>line</c> the outline groove
    /// (0-6 texels; a carved cell needs one), <c>salt</c> an optional whole number (default: FNV-1a 32 of the id).
    /// <c>figures</c> is a list of 1-8 figures: <c>shape</c>, <c>r</c> in (0, 1] of U, <c>at</c> [u, v] in [0, 1]
    /// (default the middle), <c>turn</c> degrees, a rosette's <c>lobes</c> (3-16) and <c>lobeDepth</c> (0-0.9],
    /// <c>width</c> (lozenge, scale and cross; 0.05-1), <c>inner</c> a centred hole (0-0.95 of r; a ring needs one).
    /// </summary>
    public static CellPattern Read(string id, JsonNode? node, string path)
    {
        var o = node as JsonObject ?? throw new CellError(path, "a cell is an object");
        foreach (var (k, _) in o)
            if (!SelectorParser.IsProse(k) && Array.IndexOf(CellKeys, k) < 0) throw new CellError(path + "." + k, "unknown key in a cell");
        var tex = o["texels"] as JsonArray ?? throw new CellError(path + ".texels", "missing: [U, rowStep] in texels");
        if (tex.Count != 2) throw new CellError(path + ".texels", "[U, rowStep]: two numbers");
        var u = Whole(tex[0], path + ".texels[0]");
        var rowStep = Whole(tex[1], path + ".texels[1]");
        foreach (var (v, p) in new[] { (u, "[0]"), (rowStep, "[1]") })
            if (v < 4 || v > DetailAtlas.Size || (v & (v - 1)) != 0)
                throw new CellError(path + ".texels" + p, $"{v} is not a power of two from 4 to {DetailAtlas.Size}: it would not divide the tile at every mip (R3)");
        var stagger = Opt(o, "stagger", path, 0);
        if (stagger is < 0 or > 0.5) throw new CellError(path + ".stagger", "a stagger is 0-0.5 of the column pitch");
        if (stagger != 0 && 2 * rowStep > DetailAtlas.Size)
            throw new CellError(path + ".texels[1]", "a staggered lattice repeats every second row, so two rows must fit the tile");
        var jitter = Opt(o, "jitter", path, 0);
        if (jitter is < 0 or > 0.25) throw new CellError(path + ".jitter", "a jitter is 0-0.25 of the column pitch");
        var relief = o["relief"] is JsonValue rv && rv.GetValueKind() == JsonValueKind.String ? rv.GetValue<string>() : null;
        if (relief is null || GearGrammar.IndexOf(DetailAtlas.CellReliefs, relief) < 0)
            throw new CellError(path + ".relief", $"'{relief}' is not a relief ({string.Join(", ", DetailAtlas.CellReliefs)})");
        var ground = Opt(o, "ground", path, 0.4);
        if (ground is < 0 or > 0.9) throw new CellError(path + ".ground", "a ground height is 0-0.9 (the figure's face is 1)");
        var bevel = Opt(o, "bevel", path, 1.5);
        if (bevel is < 0.5 or > 8) throw new CellError(path + ".bevel", "a bevel is 0.5-8 texels");
        var line = Opt(o, "line", path, 0);
        if (line is < 0 or > 6) throw new CellError(path + ".line", "an outline is 0-6 texels");
        if (relief == "carved" && line <= 0) throw new CellError(path + ".line", "a carved cell is drawn by its outline groove: line above 0");
        var salt = o["salt"] is { } sn ? (uint)Whole(sn, path + ".salt", 0, int.MaxValue) : Fnv32(id);
        var figs = o["figures"] as JsonArray ?? throw new CellError(path + ".figures", "missing: a cell draws at least one figure");
        if (figs.Count is < 1 or > 8) throw new CellError(path + ".figures", "a cell has 1-8 figures");
        var figures = new List<CellFigure>();
        for (var i = 0; i < figs.Count; i++) figures.Add(ReadFigure(figs[i], $"{path}.figures[{i}]"));
        return new CellPattern(u, rowStep, stagger, jitter, relief, ground, bevel, line, salt, figures);
    }

    private static CellFigure ReadFigure(JsonNode? node, string path)
    {
        var o = node as JsonObject ?? throw new CellError(path, "a figure is an object");
        foreach (var (k, _) in o)
            if (!SelectorParser.IsProse(k) && Array.IndexOf(FigureKeys, k) < 0) throw new CellError(path + "." + k, "unknown key in a figure");
        var shape = o["shape"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.String ? sv.GetValue<string>() : null;
        if (shape is null || GearGrammar.IndexOf(DetailAtlas.CellShapes, shape) < 0)
            throw new CellError(path + ".shape", $"'{shape}' is not a cell shape ({string.Join(", ", DetailAtlas.CellShapes)}); a new shape is a generator in DetailAtlas");
        var r = Opt(o, "r", path, double.NaN);
        if (!(r > 0 && r <= 1)) throw new CellError(path + ".r", "a figure's radius is in (0, 1] of the column pitch");
        double au = 0.5, av = 0.5;
        if (o["at"] is { } at)
        {
            var a = at as JsonArray ?? throw new CellError(path + ".at", "[u, v] in shares of the cell");
            if (a.Count != 2) throw new CellError(path + ".at", "[u, v]: two numbers");
            au = Number(a[0], path + ".at[0]");
            av = Number(a[1], path + ".at[1]");
            if (au is < 0 or > 1 || av is < 0 or > 1) throw new CellError(path + ".at", "a figure sits inside its cell: u and v are 0-1");
        }
        var turn = Opt(o, "turn", path, 0);
        if (turn is < -360 or > 360) throw new CellError(path + ".turn", "a turn is -360 to 360 degrees");
        var lobes = o["lobes"] is { } ln ? Whole(ln, path + ".lobes", 3, 16) : 0;
        var lobeDepth = Opt(o, "lobeDepth", path, 0);
        if (shape == "rosette" && (lobes == 0 || !(lobeDepth > 0 && lobeDepth <= 0.9)))
            throw new CellError(path, "a rosette has lobes (3-16) and a lobeDepth in (0, 0.9]");
        if (shape != "rosette" && (lobes != 0 || lobeDepth != 0)) throw new CellError(path, "only a rosette has lobes");
        var widthed = shape is "lozenge" or "scale" or "cross";
        var width = Opt(o, "width", path, shape switch { "lozenge" => 0.6, "scale" => 0.3, "cross" => 0.3, _ => 0 });
        if (widthed && width is < 0.05 or > 1) throw new CellError(path + ".width", "a width is 0.05-1");
        if (!widthed && width != 0) throw new CellError(path + ".width", $"a {shape} has no width");
        var inner = Opt(o, "inner", path, 0);
        if (inner is < 0 or > 0.95) throw new CellError(path + ".inner", "a hole is 0-0.95 of the radius");
        if (shape == "ring" && inner <= 0) throw new CellError(path + ".inner", "a ring is open: inner above 0");
        return new CellFigure(shape, r, au, av, turn, lobes, lobeDepth, width, inner);
    }

    private static double Opt(JsonObject o, string key, string path, double fallback)
        => o.TryGetPropertyValue(key, out var n) ? Number(n, path + "." + key) : fallback;

    private static double Number(JsonNode? n, string path)
        => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var d) && double.IsFinite(d)
            ? d
            : throw new CellError(path, "expected a number");

    private static int Whole(JsonNode? n, string path, int lo = int.MinValue, int hi = int.MaxValue)
    {
        var d = Number(n, path);
        if (d != Math.Floor(d) || d < lo || d > hi)
            throw new CellError(path, lo == int.MinValue ? "expected a whole number" : $"expected a whole number {lo}-{hi}");
        return (int)d;
    }

    /// <summary>FNV-1a 32 over the id's UTF-8 bytes: the default salt, so two cellular rows never share a hash stream and
    /// the stream is the row's own (renaming a row re-rolls its jitter, the honest reading of a new pattern).</summary>
    public static uint Fnv32(string id)
    {
        var h = 2166136261u;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(id))
        {
            h ^= b;
            h *= 16777619u;
        }
        return h;
    }
}

/// <summary>
/// F4b (PLAN row F4b, "LayerIds read from gear-details.json patterns"; request F3-1): the PATTERN VOCABULARY of the
/// process - the field patterns, the motifs and their families, and the detail atlas's layers with their cells - read
/// from the shipped gear-details.json (<c>patterns</c>, <c>motifs</c>, <c>motifRows</c>) once, and shared by every reader
/// that needs a word list without a library in hand: GearGrammar.FieldPatterns / Motifs / MotifFamilyOf, the shader's
/// pattern code space (InkRegions.PatternCode, PeopleShaders' pattern tables) and DetailAtlas.LayerIds. Until F4b these
/// were C# lists (17 patterns, 12 motifs with their family by index range, 21 layer ids), so a new brocade or mon was a
/// C# edit in three files; now it is a row.
///
/// THE LAYER ORDER is the atlas rows in file order, the field patterns first and then the motifs in their word order, so
/// a new motif appended to <c>motifs</c> appends a layer and every existing layer keeps its index and its bytes. A row
/// with <c>atlas: true</c> and a <c>cell</c> is drawn by the parametric cellular generator; one without a cell must be a
/// layer the atlas has its own generator for (DetailAtlas.BuiltInLayerIds: the mail, leather, weave, fur, metal and wood
/// fields and the eight carved motifs); either way a layer past DetailAtlas.MaxLayers is refused loudly.
///
/// THE CODE ORDER is the file's: field pattern i is code i, motif j is code FieldPatterns.Count + j (InkRegions). So a new
/// motif appended to the word list keeps every existing code, and a new MOTIF is rows only. A new FIELD pattern is NOT a
/// row yet, and is refused here (<see cref="ShaderFieldPatterns"/>): the people detail shader still splits the code space
/// with literals - <c>pd_pc &lt; 17</c> (PeopleShaders.cs: per-element variation, holes, gradient, slope variance, field
/// value, cavity and aniso) and <c>pd_pc &gt; 0</c> (code 0 is plain, no element) - so an 18th field pattern would load
/// clean, take code 17 and draw silently as a motif (an ink-role value factor only), and every motif after it would shift
/// by one. Until the shader composes that split from the vocabulary (request F4b-4: a PD_FIELD_PATTERNS define from
/// FieldPatterns.Count, as PD_PATTERNS is), the field patterns are exactly 17 with plain first, and a file that says
/// otherwise is a load error naming the shader line, never a plausible wrong draw.
///
/// WHY READ FROM THE CONTENT ROOT. Every other look config's process copy is the file the build embeds (F0's BuiltIn), and
/// this one should be too: gear-details.json is not embedded yet and Game1.Core.csproj is not this row's file, so the
/// vocabulary is read where the game reads the library itself (ContentPaths: GAME1_CONTENT_ROOT, else the walk up to
/// Game-1-modular), and request F4b-1 asks for the one EmbeddedResource line. A missing or broken file is a loud
/// exception naming the file on first use, never a silent closed list: with no vocabulary there is no word any gear could
/// draw.
/// </summary>
public sealed class PatternVocabulary
{
    /// <summary>The field patterns in the shader's code order (codes 0 to Count - 1).</summary>
    public required IReadOnlyList<string> FieldPatterns { get; init; }
    /// <summary>The motifs in the shader's code order (codes FieldPatterns.Count + i).</summary>
    public required IReadOnlyList<string> Motifs { get; init; }
    /// <summary>Each motif's family, in <see cref="Motifs"/> order.</summary>
    public required IReadOnlyList<GearGrammar.MotifFamily> MotifFamilies { get; init; }
    /// <summary>The detail atlas's layer ids in layer order.</summary>
    public required IReadOnlyList<string> LayerIds { get; init; }
    /// <summary>Each layer's cell (the parametric generator's), or null for a layer the atlas's own generator draws.</summary>
    public required IReadOnlyList<CellPattern?> LayerCells { get; init; }
    /// <summary>Where the vocabulary was read from (a path, or the caller's label): every lint that holds a library to it
    /// names it.</summary>
    public required string Source { get; init; }

    /// <summary>
    /// The number of field patterns the people detail shader can tell from motifs: its split is the literal
    /// <c>pd_pc &lt; 17</c> (PeopleShaders.cs, four sites) with <c>pd_pc &gt; 0</c> for plain, so the vocabulary refuses any
    /// other count, and a first field pattern other than <see cref="ShaderPlainPattern"/>, by name (request F4b-4 makes the
    /// split a define composed from the count; then this pin goes).
    /// </summary>
    public const int ShaderFieldPatterns = 17;

    /// <summary>The field pattern the shader treats as code 0 (no element, no atlas sample: <c>pd_pc &gt; 0</c>).</summary>
    public const string ShaderPlainPattern = "plain";

    /// <summary>The process's vocabulary, read once on first use (thread-safe) from the content root's gear-details.json.
    /// A failure is re-thrown to every reader with the file's name and every error.</summary>
    public static PatternVocabulary Shipped => ShippedCopy.Value;

    private static readonly Lazy<PatternVocabulary> ShippedCopy = new(LoadShipped, LazyThreadSafetyMode.ExecutionAndPublication);

    private static PatternVocabulary LoadShipped()
    {
        const string rel = "Definitions.JSON/" + GearDetailsConfig.FileName;
        var path = ContentPaths.TryGetResource(rel)
                   ?? throw new InvalidOperationException($"[details] the pattern vocabulary ({rel}: patterns, motifs, motifRows) could not be located, " +
                                                          "so no field pattern, motif or atlas layer exists. Check GAME1_CONTENT_ROOT.");
        return Parse(File.ReadAllText(path), path.Replace('\\', '/'));
    }

    /// <summary>
    /// The vocabulary of one gear-details.json text (its <c>patterns</c>, <c>motifs</c> and <c>motifRows</c>; every other
    /// block is the library's loader's). Every problem is collected and thrown as ONE InvalidDataException listing them
    /// all, because a half-read vocabulary would renumber every pattern code after the first bad row.
    /// </summary>
    public static PatternVocabulary Parse(string json, string source)
    {
        ArgumentNullException.ThrowIfNull(json);
        var errors = new List<string>();
        JsonObject root;
        try { root = GearDetailsConfig.ParseWhole(json) as JsonObject ?? throw new JsonException("the file is not a JSON object"); }
        catch (JsonException e) { throw new InvalidDataException($"[details] {source}: not valid JSON: {e.Message}"); }

        var fields = new List<string>();
        var layers = new List<(string Id, CellPattern? Cell)>();
        var motifLayers = new List<(string Id, CellPattern? Cell)>();
        void Layer(List<(string, CellPattern?)> into, string id, JsonObject row, string path)
        {
            var atlas = row["atlas"] is JsonValue av && av.GetValueKind() is JsonValueKind.True;
            CellPattern? cell = null;
            if (row.ContainsKey("cell"))
            {
                try { cell = PatternCells.Read(id, row["cell"], path + ".cell"); }
                catch (PatternCells.CellError e) { errors.Add($"{e.Path}: {e.Message}"); return; }
            }
            var builtIn = GearGrammar.IndexOf(DetailAtlas.BuiltInLayerIds, id) >= 0;
            if (cell is not null && !atlas) errors.Add($"{path}: a cell is drawn into the detail atlas, so its row says atlas: true");
            else if (cell is not null && builtIn) errors.Add($"{path}: '{id}' is drawn by the atlas's own generator; a cell would be a second drawing of it");
            else if (atlas && cell is null && !builtIn)
                errors.Add($"{path}: atlas: true but no cell, and the atlas has no generator of its own for '{id}' (a new layer is a cell row)");
            else if (atlas) into.Add((id, cell));
        }

        if (root["patterns"] is JsonObject patterns)
        {
            foreach (var (id, node) in patterns)
            {
                if (SelectorParser.IsProse(id)) continue;
                fields.Add(id);
                if (node is JsonObject row) Layer(layers, id, row, "patterns." + id);
                else errors.Add($"patterns.{id}: a pattern row is an object");
            }
        }
        else errors.Add("patterns: missing (an object of field pattern rows)");
        // The shader's split (ShaderFieldPatterns): counted on the words, so a 17th pattern renamed or reordered off code 0
        // is caught as well as an 18th added. Collected with the rest, so the file's other problems still print.
        if (root["patterns"] is JsonObject && fields.Count != ShaderFieldPatterns)
            errors.Add($"patterns: {fields.Count} field patterns, but the people detail shader splits field patterns from motifs at code " +
                       $"{ShaderFieldPatterns} (PeopleShaders.cs pd_pc < {ShaderFieldPatterns}), so pattern {ShaderFieldPatterns} and on would draw as a motif: " +
                       "a new field pattern waits for the shader to read the count (request F4b-4); a new motif is a motifs word and its motifRows row");
        else if (fields.Count > 0 && fields[0] != ShaderPlainPattern)
            errors.Add($"patterns: the first field pattern is '{fields[0]}', but the people detail shader treats code 0 as '{ShaderPlainPattern}' " +
                       "(PeopleShaders.cs pd_pc > 0: no element variation), so plain stays first (request F4b-4)");

        var motifs = new List<string>();
        if (root["motifs"] is JsonArray words)
        {
            for (var i = 0; i < words.Count; i++)
            {
                if (words[i] is JsonValue wv && wv.GetValueKind() == JsonValueKind.String && wv.GetValue<string>() is { Length: > 0 } w) motifs.Add(w);
                else errors.Add($"motifs[{i}]: expected a word");
            }
        }
        else errors.Add("motifs: missing (the motif words in code order)");

        var families = new List<GearGrammar.MotifFamily>();
        var rows = root["motifRows"] as JsonObject;
        if (rows is null) errors.Add("motifRows: missing (each motif's family and atlas flag)");
        foreach (var m in motifs)
        {
            if (rows?[m] is not JsonObject row)
            {
                if (rows is not null) errors.Add($"motifRows.{m}: the motif '{m}' has no row");
                families.Add(GearGrammar.MotifFamily.Border);
                continue;
            }
            var word = row["family"] is JsonValue fv && fv.GetValueKind() == JsonValueKind.String ? fv.GetValue<string>() : "";
            if (PatternCells.FamilyOf(word) is { } fam) families.Add(fam);
            else
            {
                errors.Add($"motifRows.{m}.family: '{word}' is not a motif family ({string.Join(", ", PatternCells.FamilyWords)})");
                families.Add(GearGrammar.MotifFamily.Border);
            }
            Layer(motifLayers, m, row, "motifRows." + m);
        }

        foreach (var dup in fields.Concat(motifs).GroupBy(w => w, StringComparer.Ordinal).Where(g => g.Count() > 1))
            errors.Add($"'{dup.Key}' is named twice in patterns and motifs: one code space names each word once");
        layers.AddRange(motifLayers);
        if (layers.Count > DetailAtlas.MaxLayers)
            errors.Add($"the detail atlas would hold {layers.Count} layers, past its {DetailAtlas.MaxLayers} " +
                       $"({DetailAtlas.MaxLayers} x {DetailAtlas.BytesPerLayer} B, DetailAtlas.MaxLayers): a wider atlas is a recorded decision, never a row");
        if (errors.Count > 0)
            throw new InvalidDataException($"[details] {source}: the pattern vocabulary will not read ({errors.Count} error(s)):\n  " + string.Join("\n  ", errors));
        return new PatternVocabulary
        {
            FieldPatterns = fields,
            Motifs = motifs,
            MotifFamilies = families,
            LayerIds = layers.Select(l => l.Id).ToArray(),
            LayerCells = layers.Select(l => l.Cell).ToArray(),
            Source = source,
        };
    }
}
