using System.Text.Json.Nodes;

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
/// <c>inkRoles</c> (spec 3.7.4): the value factor of each numeric ink role (every role of
/// <see cref="GearGrammar.InkRoles"/> but <c>ink.edge</c>), the tier row <c>ink.edge</c> reads its factor from
/// (<c>tiers.edgeHighlight</c>), the luma cap of the brightening roles and which roles it caps.
/// </summary>
public sealed record InkRoleTable(IReadOnlyDictionary<string, double> Factors, string EdgeRow, double BrightLumaCap,
                                  IReadOnlyList<string> BrightRoles);

/// <summary>
/// <c>patterns.&lt;id&gt;</c> (spec 3.7.6): a field pattern's period (plan units at density 1; every other period drawn on
/// the same asset is an integer ratio of it, spec 5.12.3), its contrast, its grain anisotropy if any, and whether it is
/// a layer of the detail atlas (<see cref="Atlas"/>) or analytic.
/// </summary>
public sealed record PatternRow(string Id, bool Atlas, double Period, double Contrast, double? Aniso);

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
public sealed record ModuleBudget(int Lod0, int Lod1, int Lod2, int LookCap);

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
                                  double HStealTiles);

/// <summary><c>budgets</c> (D176): at most this many pattern evaluations per fragment (one border or band, one field)
/// and this many INK region records per look.</summary>
public sealed record DetailBudgets(int PatternsPerFragment, int InkRegionsPerLook);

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
    public required InkRoleTable InkRoles { get; init; }
    /// <summary>A material key to its surface family (<c>byMaterial</c>; a mail asset is <c>mail</c> whatever its metal).</summary>
    public required IReadOnlyDictionary<string, string> ByMaterial { get; init; }
    /// <summary>Q3's one substitutive row: a surface family to its field pattern at T1-T4 (<c>surfaces</c>).</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Surfaces { get; init; }
    public required IReadOnlyDictionary<string, PatternRow> Patterns { get; init; }
    /// <summary>The 12 motifs as the file lists them (closed: equal to <see cref="GearGrammar.Motifs"/>).</summary>
    public required IReadOnlyList<string> Motifs { get; init; }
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
        => throw new NotImplementedException("GearDetailsConfig.Load is F2a's (people spec 14.1.3.1); F1c froze its signature");
}
