using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

// THE LAYERED ARMOR'S CATALOG AND COMPOSER (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, section 4.8; D111, D123, D170, D171).
//
// The catalog is what LookContext.Layers holds: the loaded GearLayersConfig, seen by the engine-free Foundation only
// through its seam IGearLayers (F1c), so LookContext.cs and every Foundation file stay ignorant of the armor's types
// (D154: a track never edits a Foundation file, and the Foundation never waits for a track). Armor code that needs the
// whole config reads ctx.Layers as GearLayersCatalog and takes .Config.
//
// AR0 froze the records and signatures; AR1a wrote the row readers and the lints (GearLayersLint, below), and the
// layered look functions (AR1b) fill GearLayers.Compose, Resolve and ComposeWorn. Every stub throws NotImplementedException
// naming its filler, so an early caller fails loudly by name, never with a plausible default.
//
// WHY THE COMPOSERS ARE DECLARED HERE AND IMPLEMENTED IN StrataPlacer.cs. Spec 4.8 puts GearLayers.Compose in this file,
// which AR1a owns, while AR1b fills it, and AR1a and AR1b run in parallel from the same frozen tree: a body here would
// make two parallel writers edit one file. So GearLayers is a partial class whose public methods are DECLARED here (the
// signatures and contracts spec 4.8 prints, so a reader finds the composer where the spec says it is) and IMPLEMENTED in
// StrataPlacer.cs, a file AR1b owns: AR1b fills the bodies without touching this file, AR1a fills the catalog without
// touching the composer, and C# refuses to build if either half goes missing (an extended partial method must have
// exactly one implementation). No second public name exists, so no caller can bind to a forwarder that drifts.
//
// SC-A0 (RA's review of the API, fixes 2-8, 12, 13, 20, 21) added what the composed side could not carry: the edge-kit
// calls kept apart from the exposure-independent ones, the cowl's state and hide group, the hem parts, one typed
// thickness profile per instance, ONE structure for the whole look (LayeredLook, built by ONE function, Resolve), one
// builder for props and holster straps beside outfits (ComposeWorn), the trim stratum's delta resolved from the library,
// and the "no race fit" catalog for --fit none. Each is a place where the filling task would otherwise have invented a
// plausible default, the codebase's characteristic bug.

/// <summary>
/// One placed layer of a composed outfit (spec 4.8): one archetype at the outfit's weight row, at its stratum and ply,
/// over its resolved coverage, dressed by its own idiom at the outfit's tier. A <c>.X</c> archetype gives two instances,
/// <c>.R</c> and <c>.L</c>.
///
/// WHY THE SC-A0 MEMBERS ARE <c>required</c> (RA fixes 2, 3, 4). The positional record is spec 4.8's, unchanged; the
/// members below are what the coverage algebra, the hide rules and the edge modules need besides it. Each is required, so
/// the one producer (<see cref="GearLayers.Compose"/>, <see cref="GearLayers.ComposeWorn"/>) must set every one of them
/// explicitly, an empty list or a null included: a member that silently defaulted to "no edge kit", "no state" or "no hem"
/// would compose a plausible, wrong look (a roll that never builds, two cowls at once, a lame that takes a hem kit).
/// </summary>
/// <param name="PieceId"><c>&lt;slot&gt;.&lt;outfit&gt;.&lt;assetId&gt;</c>, side resolved (spec 4.8, GearLook.For): the
/// LookPiece's id. A prop or a holster strap is <c>worn.&lt;role&gt;.&lt;assetId&gt;</c>
/// (<see cref="GearLayers.ComposeWorn"/>). Per-part kit pieces of one instance are <c>&lt;PieceId&gt;/&lt;part&gt;</c>
/// (LayerForms, RA fix 16).</param>
/// <param name="AssetId">The archetype id, side resolved (<c>cop.shoulder.R</c>).</param>
/// <param name="Stratum">Its stratum word.</param>
/// <param name="Ord">The stratum's order (0-7), copied so the coverage algebra never looks it up per sample.</param>
/// <param name="Ply">Its ply inside the stratum (the wear entry's, else the archetype's, else 0; D170).</param>
/// <param name="Kind">Its layer kind.</param>
/// <param name="Weight">The weight row it was read at (<c>robes</c>, <c>light</c>, <c>medium</c>, <c>heavy</c>).</param>
/// <param name="Cover">Its compiled coverage on the canonical body (<see cref="LayerCoverage.Compile"/>); for a cowl, the
/// coverage of its <see cref="State"/>.</param>
/// <param name="Delta">Its scalar delta over what is under it, in plan units: the DEFAULT only. Where the archetype keys
/// its thickness (deltaKeys, relief, shape, crown, a band's d, a head shell's size) the effective t is
/// <see cref="StrataPlacer.TEff"/> over <see cref="Profile"/>, never this number (RA fix 4).</param>
/// <param name="Material">Its palette material (the material rule D18 resolved: family, item or a palette key).</param>
/// <param name="Surface">Its surface role (spec 3.7.4).</param>
/// <param name="Tier">The outfit's tier, 1-4 (the step), which every tier row reads.</param>
/// <param name="EquipSlot">The equipment slot whose outfit placed it (a chest-placed fallen hood says chestplate); for a
/// prop or a holster strap, <c>worn</c>.</param>
/// <param name="Idiom">The idiom that dresses it (D123: its own, else its stratum's map; the outfit's idiom only on the
/// outermost stratum).</param>
/// <param name="Details">Its EXPOSURE-INDEPENDENT detail calls at the tier: the idiom's surface calls, the bracket and
/// signature calls bound to it (<c>sil3</c>, <c>sig4</c>), at most one tag row, its archetype's children and a people's
/// dress, children included. Built into the asset's own pieces (spec 5.13.1 step 4). The idiom's EDGE-KIT calls are
/// never here: they are <see cref="EdgeKit"/> (RA fix 2).</param>
/// <param name="Params">The geometry it is built with: its archetype's row at the weight, with the wear entry's
/// placement keys and overrides applied.</param>
public sealed record LayerInstance(string PieceId, string AssetId, string Stratum, int Ord, int Ply, string Kind, string Weight,
                                   IReadOnlyList<CoverCell> Cover, double Delta, string Material, string Surface, int Tier,
                                   string EquipSlot, string Idiom, IReadOnlyList<DetailCall> Details, JsonObject Params)
{
    /// <summary>
    /// The idiom's EDGE-KIT calls (spec 3.8.10: "kits hold RELIEF and INK only"), resolved per edge class at the tier,
    /// each ALONG an EDGE of that class (its <see cref="DetailCall.Selector"/> names the class), the outfit's
    /// <c>idiomOverrides</c> applied. They are EXPOSURE-DEPENDENT (D177): the asset's own pieces never carry them
    /// (spec 5.13.1 step 4 builds <see cref="Details"/> only); <see cref="Game1.Core.Looks.LayerPlacement"/>'s
    /// <c>DetailHash</c> hashes both lists, and the engine's edge-module builder builds this list only, one piece per
    /// EXPOSED edge, so a covered edge keeps no roll and no kit is built twice (RA fix 2). No call is in both lists.
    /// </summary>
    public required IReadOnlyList<DetailCall> EdgeKit { get; init; }

    /// <summary>
    /// A head shell's resolved state (<c>up</c> or <c>down</c>, <see cref="GearLayersConfig.States"/>; the cowl), or null
    /// for every asset that has no state. Read by the semantic rule <c>asset:over.cowl@up</c> hides
    /// <c>asset:over.cowl@down</c> (RV4R-8: a robed figure in a hood wears ONE cowl) and by <see cref="Cover"/>'s choice
    /// between the archetype's per-state coverages (RA fix 4a).
    /// </summary>
    public required string? State { get; init; }

    /// <summary>
    /// The semantic hide group this instance belongs to, resolved by its <see cref="State"/> when the archetype keys it
    /// (<c>{ "up": "hood", "down": null }</c>: a cowl worn up is a hood and hides hair; worn down it hides nothing), or
    /// null. Read by the semantic hide rules only (D116; RA fix 4a).
    /// </summary>
    public required string? Group { get; init; }

    /// <summary>
    /// The side-resolved parts whose BOTTOM boundary is a hem (RA fix 3). Spec 3.8.4's hem is "the outfit's lowest edge",
    /// a fact of the whole outfit, which one asset's geometry cannot see, so the composer decides it in Core and carries
    /// it here; <see cref="LayerPlacement.Format"/> writes it into the piece's Param (own-outfit data, so it may enter the
    /// piece key without breaking D177) and the asset field hands it to the Foundation's edge classifier as
    /// <c>DetailBuilder.EdgeFlags.Lowest</c>. The rule SC-A0 recorded (RA fix 3; a spec erratum, API.md section 10): the
    /// bottom boundary of an asset of kind shell, patch, headShell or hang is a hem; a cop's rim and every lame's lower
    /// edge are <c>lower</c> (and <c>lower.last</c>). Empty for an asset with no hem.
    /// </summary>
    public required IReadOnlyList<string> HemParts { get; init; }

    /// <summary>
    /// Its typed thickness profile (RA fix 4b), filled ONCE by the composer from the weight row plus the outfit's
    /// overrides, so every reader of "how thick is this asset here" (TOut, the theta keys, Beneath and
    /// EnvelopeEstimate.StrataStack) reads one record through ONE formula, <see cref="StrataPlacer.TEff"/>.
    /// </summary>
    public required LayerProfile Profile { get; init; }

    /// <summary>
    /// THE FACE REACH (request AR/3, ARfix2): how far the asset's own proud FACE detail stands out over its outer surface,
    /// in plan units: the largest height of the geometry its <see cref="Details"/> calls bind over its outer face and that
    /// STANDS under a load (the plate's medial ridge and flutes, a helm's segment bands, a studded face's rivet heads; a
    /// flexible stratum's own-material relief, the gambeson's quilting ribs, gives under what lies on it and reaches
    /// nothing), 0 where it carries none. Measured ONCE by the composer, its last step, when every call is bound (tag rows included)
    /// and the tier is set (StrataPlacer's <c>LayeredComposer.Measured</c>, from the detail library's worn rows through the
    /// emitters' own size keys), and read by <see cref="StrataPlacer.TClear"/>, which stands every upper stratum on the
    /// asset's TEff PLUS this reach wherever the asset counts.
    ///
    /// WHY ON THE INSTANCE, NOT IN <see cref="Profile"/>. The profile is the asset's own thickness, which its own shell is
    /// built at (TEff); the reach is what stands OVER that shell, which only what lies above it must clear, so adding it
    /// to the profile would thicken the plate itself. WHY REQUIRED: a reach that silently defaulted to 0 would put a robe
    /// back inside the flutes it was measured to clear (the codebase's characteristic bug, a plausible default). Edge-kit
    /// calls never count (D177: an edge under an upper stratum is covered and takes no module), and neither does INK.
    /// </summary>
    public required double FaceReach { get; init; }

    /// <summary>
    /// The layer stack's resolved interface values for this piece (W7, VS3a; <see cref="LayerStack.Resolve"/>'s
    /// output for its own <see cref="PieceId"/>), by parameter name: <c>cutLine</c> is the tier outline channel's
    /// rung (<see cref="LayerStack.CutLineRungOf"/>), fed to W5's per-family cut-line ladder
    /// (<see cref="CutLines.At"/>); a purpose with a <c>bevel</c>, <c>step</c> or <c>crown</c> interface param
    /// carries those too, read the same way as held's terminal rung. Empty for every instance the composer built
    /// with no stack input (inert first), so a reader that never asks for it sees no change at all. An INIT-ONLY
    /// addition beside spec 4.8's positional record (the same pattern <see cref="GearLookResult.Layered"/> uses):
    /// every existing construction of this record is unaffected.
    /// </summary>
    public IReadOnlyDictionary<string, double> StackValues { get; init; } = EmptyStackValues;

    private static readonly IReadOnlyDictionary<string, double> EmptyStackValues = new Dictionary<string, double>(StringComparer.Ordinal);
}

/// <summary>
/// The thickness an asset stands at, typed (RA fix 4b; spec 3.8.3, 3.8.19.2): every key of an archetype row that moves
/// its effective t, side resolved (a <c>.X</c> key read as the instance's own side). A scalar <see cref="Delta"/> alone
/// would put a robe over a gambeson at 0.028 everywhere, inside its 0.034 belly: the poke-through the owner ruled out
/// ("visuals reflect hitboxes"). Pure data; <see cref="StrataPlacer.TEff"/> is the one formula that reads it.
/// </summary>
/// <param name="Delta">The scalar default delta (the archetype's, else its stratum's), plan units.</param>
/// <param name="DeltaKeys"><c>deltaKeys</c>: per part, (s, delta) keys in ascending s (the gambeson's torso
/// [[0, 0.028], [0.5, 0.034], [1, 0.030]]); interpolated in s, the scalar outside every keyed part.</param>
/// <param name="Relief"><c>relief</c>: per part, named extra-thickness keys (roll, puff, bell, billow, cuff), each (s, dt)
/// in ascending s, ADDED to the delta where they are keyed (worn from step 1, spec 3.8.3).</param>
/// <param name="Shape"><c>shape</c>: a patch's authored outer shape t_shape as (s, t) keys (the cuirass's V
/// 0.027-0.049); a patch stands at max(t_shape, t_out + delta). Empty for every other asset.</param>
/// <param name="Crown"><c>crown</c>: a cop's or patch's dome height over its delta (0: flat).</param>
/// <param name="CrownAt">Where the dome is centred: the cop's region or POINT (<c>region</c>), or null with no
/// dome.</param>
/// <param name="BandD">A band's thickness <c>d</c>, or null for every other kind (D170: a band counts with its own
/// t).</param>
/// <param name="Size">A head shell built as a bucket, <c>R+(dx,dy,dz)</c> (the great helm, the deep cowl, the gauntlet),
/// or null.</param>
public sealed record LayerProfile(double Delta, IReadOnlyDictionary<string, IReadOnlyList<(double S, double Delta)>> DeltaKeys,
                                  IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<(double S, double Dt)>>> Relief,
                                  IReadOnlyList<(double S, double T)> Shape, double Crown, string? CrownAt, double? BandD,
                                  (double R, double Dx, double Dy, double Dz)? Size);

/// <summary>
/// One composed outfit (spec 4.8): what <see cref="GearLayers.Compose"/> returns for one slot. Its layers are in
/// (stratum ord, ply, asset id) order, so equal inputs give equal bytes; its <see cref="StructureKey"/> is seed-free
/// (D126, <see cref="ArmorSentence.Key"/>).
/// </summary>
/// <param name="Slot">The equipment slot.</param>
/// <param name="Outfit">The outfit id (a family word, or a race-only outfit).</param>
/// <param name="Weight">The outfit's weight (gear-looks.json <c>familyFor</c>, D171; never typed in the outfit; the
/// race-only rule is <see cref="GearLayers.Compose"/>'s).</param>
/// <param name="Step">The step 1-4 (the tier).</param>
/// <param name="Variant">The variant index.</param>
/// <param name="Material">The outfit's base material.</param>
/// <param name="Race">The race it was composed for (its fit's keep-outs, substitutes and dress applied).</param>
/// <param name="Layers">The placed layers.</param>
/// <param name="StructureKey">The seed-free structure key (D126).</param>
/// <param name="Notices">One per miss (an unknown archetype, an idiom call that binds nothing where it should, D186).</param>
public sealed record LayeredOutfit(string Slot, string Outfit, string Weight, int Step, int Variant, string Material, string Race,
                                   IReadOnlyList<LayerInstance> Layers, string StructureKey, IReadOnlyList<string> Notices)
{
    /// <summary>
    /// W7 (request AR3-7): this outfit's bracket or signature calls that name a host and bound nothing within this
    /// outfit alone (<see cref="StrataPlacer.BindBracket"/>'s PENDING list). <see cref="GearLayers.Resolve"/> retries
    /// each against the WHOLE FIGURE's layers (every other outfit's included) and either binds it silently there (the
    /// outfit that wears the host) or, only when no slot anywhere has it, adds the miss notice D186 always gave
    /// immediately before this row. Empty for a host-less call (D186's original, undeferred case) and for every
    /// outfit composed before this row (an init-only addition beside spec 4.8's positional record, the
    /// <see cref="GearLookResult.Layered"/> pattern: no existing construction of this record changes shape).
    /// </summary>
    public IReadOnlyList<PendingBracket> Pending { get; init; } = Array.Empty<PendingBracket>();
}

/// <summary>One bracket or signature call <see cref="StrataPlacer.BindBracket"/> could not bind within its own
/// outfit, carried into <see cref="LayeredOutfit.Pending"/> for <see cref="GearLayers.Resolve"/>'s whole-figure
/// retry (request AR3-7). <see cref="Where"/> is the outfit's own id (<c>&lt;slot&gt;.&lt;outfit&gt;</c>);
/// <see cref="MissLine"/> is the EXACT D186 notice <see cref="StrataPlacer.BindBracket"/> already added to that
/// outfit's own <see cref="LayeredOutfit.Notices"/> - the one line <see cref="GearLayers.Resolve"/> retracts when the
/// whole figure turns out to have the host after all.</summary>
public sealed record PendingBracket(ModuleCall Call, string Phase, int Step, string Where, string MissLine);

/// <summary>
/// THE WHOLE LOOK, ONCE (RA fix 6): every slot's composed outfit, and the one list of layers every reader of "what is
/// present" walks, built by ONE function (<see cref="GearLayers.Resolve"/>), so the theta keys (LookOutfit.Finish), the
/// exposure (the assembler), the envelope and what lies beneath can never each build their own list and drift.
/// <see cref="StrataPlacer.TOut"/>, <see cref="StrataPlacer.ThetaKeys"/>, <see cref="StrataPlacer.ExposedEdges"/> and
/// <see cref="StrataPlacer.Beneath"/> take it.
///
/// NOTE FOR AR1b (owns LookRecipe.cs): the recipe carries the LayeredLook as a NON-canonical, derived field (in no
/// FullText, MeshKey or Hash), and the engine reads each LookPiece's instance from it through <see cref="ByPiece"/>,
/// never by re-composing engine-side (a second producer).
/// </summary>
/// <param name="Outfits">Every slot's composed outfit, in <see cref="GearLook.ArmorSlots"/> order, props and holster
/// straps (<see cref="GearLayers.ComposeWorn"/>) carried in their layers.</param>
/// <param name="Layers">Every present layer of every slot, AFTER <see cref="StrataPlacer.ResolveSlots"/>, with every
/// hidden piece removed, in (ord, ply, asset id) order.</param>
/// <param name="Hidden">The piece ids <see cref="StrataPlacer.Hidden"/> removed (derived and semantic, D116).</param>
public sealed record LayeredLook(IReadOnlyList<LayeredOutfit> Outfits, IReadOnlyList<LayerInstance> Layers, IReadOnlySet<string> Hidden)
{
    /// <summary>The present instance a LookPiece id names (<see cref="LayerInstance.PieceId"/>, ordinal), or null when
    /// the piece is hidden or not in this look. A plain lookup over <see cref="Layers"/>: no second producer.</summary>
    public LayerInstance? ByPiece(string pieceId)
    {
        ArgumentNullException.ThrowIfNull(pieceId);
        foreach (var l in Layers)
            if (string.Equals(l.PieceId, pieceId, StringComparison.Ordinal))
                return l;
        return null;
    }
}

/// <summary>
/// The layered armor as the look functions and the Foundation see it (spec 4.8; review 2, RV4R2-10): the loaded
/// <see cref="Config"/> behind the Foundation's seam <see cref="IGearLayers"/>, which <see cref="LookContext.Layers"/>
/// holds.
///
/// WHY THE CATALOG, NOT THE CONFIG, IMPLEMENTS THE SEAM. F1c's API.md (departure 1) wrote that GearLayersConfig would
/// implement IGearLayers; the spec's AR0 row (review 2) and review-2 note "already met" put it on GearLayersCatalog (RA
/// confirmed, Q2; F1c's sentence amended at SC-A0). One implementing type, so <c>ctx.Layers as GearLayersCatalog</c> is
/// the one cast every armor reader makes and can never meet a second implementation that answers differently. The
/// config stays plain data (the loader's output); the catalog is the loaded thing a context carries, as KitCatalog and
/// WeaponModelsCatalog are.
/// </summary>
public sealed class GearLayersCatalog : IGearLayers
{
    private GearLayersCatalog(GearLayersConfig config, bool fitsOff)
    {
        Config = config;
        FitsOff = fitsOff;
    }

    /// <summary>The loaded files, as checked by <see cref="Create"/>.</summary>
    public GearLayersConfig Config { get; }

    /// <summary>True for the catalog of <see cref="WithoutFits"/>: no people's fit applies (K1, the conformal rule, only).
    /// A dump prints it, so a picture made with <c>--fit none</c> can never be mistaken for one with the race's rules.</summary>
    public bool FitsOff { get; }

    /// <summary>
    /// The catalog of a loaded config, checked against what it will be read with (spec 3.8.19.1):
    /// <list type="bullet">
    /// <item>RA fix 13 (one key per fact): every stratum <see cref="StratumRow.DeltaRef"/> (<c>trim</c>:
    /// <c>modules.roll.params.worn.proudMin</c>) is resolved against the detail library <paramref name="details"/>, so the
    /// number lives in ONE file. The reference must name a WORN size block (a stratum's delta is plan units; a held
    /// block is tiles, D173). Until resolved the row's <see cref="StratumRow.Delta"/> is NaN, never 0 (a 0 would sink a
    /// belt into the coat without a word); an unresolvable reference is one notice and the stratum is left out (an asset
    /// of it is then the composer's miss, a magenta placeholder, D21). A <see cref="StratumRow.DeltaMax"/> left NaN by
    /// the reader ("defaults to delta") takes the resolved value.</item>
    /// <item>A fit file whose <c>race</c> is not a race of humanoid-kit.json is one notice, and that people draws the
    /// revision-3 kit (its fit is left out of the catalog's view). The loader checked the file-name rule already
    /// (<see cref="GearLayersConfig.Load"/>); this is the half that needs the kit, so the loader never reads a second
    /// file. With no kit (it failed to load: capsule mode), every fit is kept and nothing is checked.</item>
    /// </list>
    /// <item>AR1a: every data lint (<see cref="GearLayersLint.Check"/>: T44, T48 a, T49's kit half, T54's armor rows,
    /// T91's references), each breach one notice. <paramref name="looks"/> (gear-looks.json, for <c>familyFor</c>: an
    /// outfit's weight) is optional, an addition beside SC-A0's signature: without it the rules that need a weight are
    /// skipped, never guessed.</item>
    /// </list>
    /// PeopleConfigs passes the library F2a loaded (<c>PeopleConfigSet.Details</c>) and gear-looks.json; a null library
    /// leaves every referenced delta unresolved, each one notice.
    /// </summary>
    public static (GearLayersCatalog Catalog, IReadOnlyList<string> Notices) Create(GearLayersConfig config, KitCatalog? kit,
                                                                                    GearDetailsConfig? details,
                                                                                    GearLooksConfig? looks = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var notices = new List<string>();

        var strata = new Dictionary<string, StratumRow>(StringComparer.Ordinal);
        var strataChanged = false;
        foreach (var (word, row) in config.Strata.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (row.DeltaRef is not { } reference)
            {
                strata[word] = row;
                continue;
            }
            strataChanged = true;
            if (ResolveWornNumber(reference, details, out var why) is { } value)
                strata[word] = row with { Delta = value, DeltaMax = double.IsNaN(row.DeltaMax) ? value : row.DeltaMax };
            else
                notices.Add($"{GearLayersConfig.LayersFile} strata.{word}.delta: \"{reference}\" does not resolve ({why}), " +
                            "so the stratum is invalid and the layered path leaves it out (one key per fact: the number " +
                            "is never copied here)");
        }

        var fits = new Dictionary<string, RaceLayerFit>(StringComparer.Ordinal);
        foreach (var (race, fit) in config.Fit.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (kit is null || kit.Races.ContainsKey(race)) fits[race] = fit;
            else notices.Add($"{fit.SourceFile} race: \"{race}\" is not a race of {KitCatalog.FileName} " +
                             $"({string.Join(", ", kit.Races.Keys.OrderBy(k => k, StringComparer.Ordinal))}), so the file " +
                             "is ignored");
        }

        var catalog = !strataChanged && fits.Count == config.Fit.Count
            ? new GearLayersCatalog(config, fitsOff: false)
            : new GearLayersCatalog(Copy(config, strataChanged ? strata : config.Strata, fits), fitsOff: false);
        // The data lints last, on what the catalog will serve (the resolved strata, the fits the kit knows), so a line
        // never blames a row the catalog already left out. The coverage half (GearLayersLint.Coverage) needs the
        // coverage compiler and is the tests' (T44, T91) until the compiler is in every build.
        notices.AddRange(GearLayersLint.Check(catalog.Config, details, looks?.FamilyFor));
        // K1 (request AR4h-2): a keep-out whose target compiles to no cell protected nothing and said nothing, so every
        // printed Versyn rule was inert. It needs the kit (a race feature is a kit group or an added part), so it runs
        // only when the kit loaded, like the race check above.
        if (kit is not null) notices.AddRange(GearLayersLint.KeepOutTargets(catalog.Config, kit));
        return (catalog, notices);
    }

    /// <summary>
    /// The same catalog with NO people's fit (RA fix 20): every race wears by the conformal rule K1 only, the
    /// <c>--fit none</c> mode of the headless probe and PeopleLab (AR3a's and AR3b's done-when; CP1's picture 2, a Nerrus
    /// in heavy with no race gear data). Passed as the context's layers through <c>LookContext.WithPaths</c>; never a
    /// "none" race sentinel, which would compose a body that is no people. A race-only outfit lives in its people's fit
    /// file, so it is absent here too (its item composes as the composer's miss).
    /// </summary>
    public GearLayersCatalog WithoutFits()
        => new(Copy(Config, Config.Strata, new Dictionary<string, RaceLayerFit>(StringComparer.Ordinal)), fitsOff: true);

    /// <summary>
    /// D123 through the seam: the idiom stratum <paramref name="stratum"/> gives an asset of SURFACE FAMILY
    /// <paramref name="materialFamily"/> (gear-details.json <c>surfaces.byMaterial[material]</c>: <c>quilted</c> for
    /// <c>cloth_padded</c>, <c>leather</c>, <c>cloth</c>, ...; never the palette material itself, RA fix 12) and layer kind
    /// <paramref name="kind"/>: the stratum's map at the family, else at the kind, else at <c>*</c> (the stated default,
    /// spec 3.8.19.2), else null. Null too for a stratum the config does not have. The printed maps key one space each
    /// (soft and rigid by family, over by kind), so the order between the two only matters for a map that mixes them,
    /// which AR1a's T91 lint refuses. A caller that passed <c>cloth_padded</c> would miss <c>quilted</c> and fall to
    /// <c>*</c>, dressing every arming coat as plain cloth: the parameter's name is the seam's (F1c, frozen), its meaning
    /// is this (request SC-A0-1 asks the Foundation to reword the seam's doc).
    /// </summary>
    public string? StratumIdiom(string stratum, string materialFamily, string kind)
    {
        if (!Config.Strata.TryGetValue(stratum, out var row)) return null;
        if (row.Idiom.TryGetValue(materialFamily, out var byFamily)) return byFamily;
        if (row.Idiom.TryGetValue(kind, out var byKind)) return byKind;
        return row.Idiom.TryGetValue("*", out var any) ? any : null;
    }

    /// <summary>
    /// A dotted reference to a WORN size-block number of the library, <c>modules.&lt;module&gt;.params.worn.&lt;key&gt;</c>
    /// (the one form spec 3.8.19.2 prints), read from <paramref name="details"/>; null with <paramref name="why"/> set
    /// otherwise. Only the worn block: a stratum's delta is plan units, and a held block is tiles (D173), so a held
    /// reference is refused here, not converted.
    /// </summary>
    internal static double? ResolveWornNumber(string reference, GearDetailsConfig? details, out string why)
    {
        var p = reference.Split('.');
        if (p.Length != 5 || p[0] != "modules" || p[2] != "params" || p[3] != "worn" || p[1].Length == 0 || p[4].Length == 0)
        {
            why = "not of the form modules.<module>.params.worn.<key>";
            return null;
        }
        if (details is null)
        {
            why = "the detail library did not load";
            return null;
        }
        if (!details.Modules.TryGetValue(p[1], out var module))
        {
            why = $"the library has no module '{p[1]}'";
            return null;
        }
        if (module.Worn is not { } worn || !worn.TryGetPropertyValue(p[4], out var node) || node is not JsonValue v
            || !v.TryGetValue<double>(out var d) || !double.IsFinite(d))
        {
            why = $"module '{p[1]}' has no number at params.worn.{p[4]}";
            return null;
        }
        why = "";
        return d;
    }

    /// <summary>A copy of <paramref name="c"/> with its strata and fits replaced. Every member is <c>required</c>, so a
    /// member AR1a adds to the config fails this copy's build until it is carried, never silently dropped.</summary>
    private static GearLayersConfig Copy(GearLayersConfig c, IReadOnlyDictionary<string, StratumRow> strata,
                                         IReadOnlyDictionary<string, RaceLayerFit> fit) => new()
    {
        LayersVersion = c.LayersVersion, Strata = strata, Layering = c.Layering, Regions = c.Regions, Groups = c.Groups,
        Kinds = c.Kinds, Assets = c.Assets, Outfits = c.Outfits, Fit = fit, Hide = c.Hide, Budgets = c.Budgets,
        Props = c.Props, HolsterWear = c.HolsterWear, Files = c.Files, Bulk = c.Bulk,
    };
}

/// <summary>
/// THE LAYERED ARMOR'S LINTS (AR1a; spec 11.4: T44, T48 a, T49's kit half, T54's armor rows, T91). Each rule is one
/// method returning one line per breach, so a test can show each one red on its own fixture and the catalog can run them
/// all at load.
///
/// TWO HALVES, BY WHAT THEY NEED. <see cref="Check"/> is pure data: the loaded config against itself, the detail library
/// and gear-looks.json's <c>familyFor</c>; <see cref="GearLayersCatalog.Create"/> runs it on every load, so a broken
/// reference is loud in the game's log and in every test that holds the shipped tree to zero notices.
/// <see cref="Coverage"/> needs the coverage compiler (<see cref="LayerCoverage.Compile"/>, the one compiler of the
/// one grammar, which the layered look functions fill): every selector compiles, no rigid asset covers a flexion zone,
/// two assets of one stratum share a cell only at different plies, every wear entry lies inside its slot's regions. It
/// is run by the tests (T44, T91) and is the catalog's to run at load once the compiler is in every build.
///
/// THRESHOLDS ARE THE SPEC'S, TYPED HERE, NEVER READ FROM THE FILE THEY JUDGE (spec 11's rule): the region tiling
/// tolerance, the slot ownership table of spec 3.8.18.3, the thickness keys R3b holds constant across tiers. So no edit
/// to a config can pass a gate by moving the gate.
/// </summary>
public static class GearLayersLint
{
    /// <summary>T44's tiling tolerance: a sliver narrower than this in s (0.001) or theta (0.5 degrees) is no hole and no
    /// overlap.</summary>
    public const double TileEpsS = 0.001, TileEpsDeg = 0.5;

    /// <summary>
    /// Spec 3.8.18.3's slot ownership, as coverage selectors: what each armor slot may cover. The chest's soft, mail and
    /// over sleeves may run down the elbow and forearm (<see cref="ChestSleeveRegions"/>); a chest-owned rigid couter may
    /// not (T44's "a chest-owned couter"). A hang's footprint is its hanger's, not a coverage, so hangs are not checked
    /// here (they hang over the thighs from the chest's belt by design).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> SlotRegions =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["chestplate"] = ["hips", "waist", "belly", "chest", "flank.*", "axilla.*", "back", "gorget", "traps.*",
                              "shoulderCap.*", "armpit.*", "upperArm.*"],
            ["helmet"] = ["head", "nape", "throat", "gorget", "traps.*"],
            ["gauntlets"] = ["elbow.out.*", "forearm.*", "wrist.*", "hand.*"],
            ["leggings"] = ["hips:0.00-0.12", "groin.*", "thigh.*", "thigh.inner.*", "knee.*", "knee.pit.*", "shin.*", "ankle.*"],
            ["boots"] = ["shin.*:0.62-0.80", "ankle.*", "foot.*"],
        };

    /// <summary>The chest's sleeve allowance (spec 3.8.18.3: "soft, mail and over sleeves on elbow.* and forearm.*"), and
    /// <c>wrist.*</c>: the robes' bell cuff (3.8.19.2's <c>over.bellcuff.X</c>, <c>part:arm.X:0.75-1.00</c>) falls to the
    /// end of the arm, over the wrist, by the spec's own archetype table (an erratum of 3.8.18.3's list, recorded).</summary>
    public static readonly IReadOnlyList<string> ChestSleeveRegions = ["elbow.*", "forearm.*", "wrist.*"];

    /// <summary>The strata a chest sleeve may be (never rigid: a couter is the gauntlets').</summary>
    public static readonly IReadOnlyList<string> SleeveStrata = ["soft", "mail", "over"];

    /// <summary>R3b's thickness sources (spec 11.4 T48 a): a step may never change one on a worn asset. <c>length</c> and
    /// <c>n1</c> are not here: Q7's length may grow, and the count law adds lames, never thickness.</summary>
    public static readonly IReadOnlyList<string> ThicknessKeys =
        ["delta", "deltaKeys", "relief", "shape", "crown", "thick", "flare", "standoff", "size", "raise", "d"];

    /// <summary>
    /// One key per fact (T54's armor row "kinds.hang.tuck beside noFloat.hangTuck"): a number a <c>kinds</c> row may
    /// never carry, because another key owns it, with that key. A kind's own parameters (spec 3.8.3: the lames' overlap
    /// and flare bounds, the drape's width and standoff, the shell's caps) are not here.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> OwnedKindKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["tuck"] = "layering.noFloat.hangTuck", ["hangTuck"] = "layering.noFloat.hangTuck",
        ["inner"] = "layering.noFloat.hangInner", ["sealTop"] = "layering.noFloat.hangSealTop",
        ["childRoot"] = "layering.noFloat.childRoot", ["deltaMin"] = "layering.deltaMin", ["maskKappa"] = "layering.maskKappa",
        ["thetaStepDeg"] = "layering.sector.thetaStepDeg", ["thick"] = "modules.strap.params.worn.thick",
        ["buckle"] = "modules.strap's buckle", ["proudMin"] = "modules.roll.params.worn.proudMin",
    };

    /// <summary>
    /// Every data lint, in a fixed order (so two processes print the same lines): T44's tiling, delta ranges, one-off
    /// budget and race-only ids; T91's references; T54's one key per fact and tag rows; T48 a's data half; T49's kit
    /// half. <paramref name="details"/> null skips the rules that read the library (its own warning already says it is
    /// missing); <paramref name="familyFor"/> null skips the rules that need an outfit's weight.
    /// </summary>
    public static IReadOnlyList<string> Check(GearLayersConfig cfg, GearDetailsConfig? details,
                                              IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>? familyFor)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        var n = new List<string>();
        n.AddRange(Tiling(cfg));
        n.AddRange(DeltaRanges(cfg));
        n.AddRange(References(cfg, details, familyFor));
        n.AddRange(OneKeyPerFact(cfg, details));
        n.AddRange(OneOffBudget(cfg, familyFor));
        n.AddRange(TierIsQuality(cfg));
        if (details is not null)
        {
            n.AddRange(StrataIdiomMaps(cfg, details));
            n.AddRange(IdiomBindings(cfg, details));
            n.AddRange(TagRows(details));
            n.AddRange(KitLadder(details));
            n.AddRange(OverrideLadder(cfg, details));
        }
        return n;
    }

    // ---- row W6: no absolute thickness literal -------------------------------------------------------------------------

    /// <summary>
    /// ROW W6's lint ("no absolute thickness literal; overrides counted as relative rows", PLAN section 6): every
    /// thickness literal of the layer files is a fraction of its host radius (<see cref="BulkRow"/>), so one armor row and
    /// one radius re-scale every layer they reach. A file with no <c>bulk</c> block is one line (all its literals are
    /// plan units); otherwise each plain number the unit pass found in a thickness key is one line naming its path (an
    /// outfit's override among them: an override is a relative row of its archetype, never a second plan number).
    ///
    /// WHY THE TESTS RUN IT, NOT THE LOAD. A plain number is still READ correctly (plan units, as written), so it is a
    /// breach of the method, never a misread: the frozen fixtures (gear-layers-toy.json) and the probes that paste plan
    /// numbers into a copy of the shipped file (review3's thin settings) must keep loading with no notice, while the
    /// shipped files are held to none by the test that calls this (RelativeBulkTests), as <see cref="Coverage"/> is.
    /// </summary>
    public static IReadOnlyList<string> AbsoluteBulk(GearLayersConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        if (cfg.Bulk is not { } bulk)
            return [$"{GearLayersConfig.LayersFile}: no {BulkUnits.Key} block, so every thickness literal is an absolute plan number (row W6: each is a fraction of its host radius)"];
        return bulk.Absolute.Select(path => (path.Contains(' ') ? path : $"{GearLayersConfig.LayersFile} {path}") +
                                            ": an absolute thickness literal; write it as a fraction of its host radius (<f>r, row W6)").ToList();
    }

    // ---- K1: keep-outs that can fail (request AR4h-2) --------------------------------------------------------------

    /// <summary>
    /// One part of a race FEATURE a keep-out names (K1): <see cref="Part"/> is the part's label (an added base part's id,
    /// <c>talon.R.0</c>, or a kit piece's id and part index, <c>versyn.crest.spined[3]</c>), <see cref="Side"/> the side it
    /// is on (<c>R</c>, <c>L</c> or ""), <see cref="Rides"/> the joint the kit attaches it to, side-resolved
    /// (<c>arm.L.2</c>), and <see cref="Authored"/> the kit piece's part row as authored (its right side; a left part
    /// mirrors it), or null for an added base part, which the composed body holds under <see cref="Part"/>.
    /// </summary>
    public sealed record KeepOutFeature(string Part, string Side, string Rides, JsonObject? Authored);

    /// <summary>
    /// THE RACE-FEATURE VOCABULARY OF A KEEP-OUT TARGET (K1). A target that is no coverage selector may name a feature of
    /// the people's own anatomy, as humanoid-kit.json names it: <c>group:&lt;g&gt;</c> is every kit piece the race owns in
    /// group g (the Versyn <c>crest</c> and <c>trailers</c>, D99's name features), and <c>part:&lt;glob&gt;</c> (a <c>*</c>
    /// matching any run of characters, <c>.X</c> both sides) is every part the race's block ADDS to the base body (the
    /// talons, the spurs). Each part keeps the joint the kit attaches it by (its <c>rides</c>), which is how
    /// <c>AssetField.KeepOutCells</c> finds the coverage cells it rides. Empty, with <paramref name="vocabulary"/> naming
    /// what was looked in, when the target names no such part. Pure; equal inputs give equal lists, in file order.
    /// </summary>
    public static IReadOnlyList<KeepOutFeature> FeatureParts(string of, string race, KitCatalog kit, out string vocabulary)
    {
        ArgumentNullException.ThrowIfNull(of);
        ArgumentNullException.ThrowIfNull(kit);
        var list = new List<KeepOutFeature>();
        var groups = kit.Pieces.Values.Where(p => p.Race == race && p.Group is not null).Select(p => p.Group!).Distinct(StringComparer.Ordinal).ToList();
        var added = new List<(string Id, string Side, string? Rides)>();
        if (kit.Races.TryGetValue(race, out var r))
            foreach (var o in r.Add.OfType<JsonObject>())
            {
                if (o["id"] is not JsonValue iv || iv.GetValueKind() != System.Text.Json.JsonValueKind.String) continue;
                var id = iv.GetValue<string>();
                var rides = o["rides"] is JsonValue rv && rv.GetValueKind() == System.Text.Json.JsonValueKind.String ? rv.GetValue<string>() : null;
                var mirror = o["mirror"] is JsonValue mv && mv.GetValueKind() == System.Text.Json.JsonValueKind.True;
                var side = id.Contains(".R", StringComparison.Ordinal) ? "R" : "";
                added.Add((id, side, rides));
                // The kit's own mirror rule (KitCatalog.Sides): a mirrored row's left twin swaps ".R" for ".L".
                if (mirror && side == "R")
                    added.Add((id.Replace(".R", ".L", StringComparison.Ordinal), "L", rides?.Replace(".R", ".L", StringComparison.Ordinal)));
            }
        vocabulary = $"no region, group or part span of {GearLayersConfig.LayersFile}, and no kit group or added part of race '{race}' " +
                     $"(kit groups: {(groups.Count == 0 ? "none" : string.Join(", ", groups.OrderBy(g => g, StringComparer.Ordinal)))}; " +
                     $"added parts: {(added.Count == 0 ? "none" : string.Join(", ", added.Select(a => a.Id)))})";
        if (of.StartsWith("group:", StringComparison.Ordinal))
        {
            var g = of["group:".Length..];
            foreach (var piece in kit.Pieces.Values.Where(p => p.Race == race && p.Group == g))
                for (var i = 0; i < piece.Parts.Count; i++)
                {
                    if (piece.Parts[i] is not JsonObject part) continue;
                    var rides = part["rides"] is JsonValue rv && rv.GetValueKind() == System.Text.Json.JsonValueKind.String ? rv.GetValue<string>() : null;
                    // A part placed by a seat or a bone carries no rides of its own; it rides what its seat rides, which
                    // only the builder knows, so it is listed with no joint and the lint names it.
                    var side = piece.Side.Length == 0 ? "R" : piece.Side;
                    list.Add(new KeepOutFeature($"{piece.Id}[{i}]", piece.Side, rides?.Replace(".X", "." + side, StringComparison.Ordinal) ?? "", part));
                }
        }
        else if (of.StartsWith("part:", StringComparison.Ordinal))
        {
            var glob = of["part:".Length..].Replace(".X", ".*", StringComparison.Ordinal);
            var rx = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(glob).Replace(@"\*", ".*", StringComparison.Ordinal) + "$");
            foreach (var (id, side, rides) in added.Where(a => rx.IsMatch(a.Id)))
                list.Add(new KeepOutFeature(id, side, rides ?? "", null));
        }
        return list;
    }

    /// <summary>The most parent steps <see cref="RiddenJoint"/> walks (a guard against a malformed, cyclic bone table; the
    /// kit's deepest chain, a wing tip to the spine, is under ten).</summary>
    public const int MaxParentSteps = 32;

    /// <summary>
    /// THE JOINT A FEATURE PART IS READ ON (request D0-4, one home for the rule): <paramref name="joint"/> itself when some
    /// region of gear-layers.json rides it, else the first joint up its parent chain (<see cref="ParentJoint"/>) that one
    /// rides, else null (the chain reaches its root, or a joint the kit does not name, with no region on the way). WHY:
    /// a part whose own joint no region rides (a Solteria wing part rides a WING joint) still grows from a surface that
    /// armour covers (wing.R.1 -> wing.R.0 -> spine.2, where the back and the chest ride), so the keep-out protects it
    /// there. The resolver (AssetField.FeatureCells) and the load lint (<see cref="KeepOutTargets"/>) both call this, so
    /// the loud line and the cells can never disagree. An empty joint (a part placed by a seat) is never ridden. Pure.
    /// </summary>
    public static string? RiddenJoint(GearLayersConfig cfg, KitCatalog kit, string race, string joint)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(kit);
        for (var step = 0; joint.Length > 0 && step <= MaxParentSteps; step++)
        {
            var at = joint;
            if (cfg.Regions.Values.Any(r => string.Equals(r.Rides, at, StringComparison.Ordinal))) return joint;
            joint = ParentJoint(kit, race, joint) ?? "";
        }
        return null;
    }

    /// <summary>
    /// The joint a skeleton joint hangs from (request D0-2, moved here from AssetField by D0-4 so Core's lint and the
    /// script's resolver read one copy), from the kit's own bone rows (base.bones, then the race's addBones; a mirrored
    /// row's left twin swaps ".R" for ".L" in its own id and its parent's, KitCatalog.Sides): joint k of a bone hangs from
    /// the bone's previous joint, and its first joint from <c>parent.parentJoint</c>. Null for a root joint (the spine's
    /// first), a joint the kit does not name, or a malformed id. Pure.
    /// </summary>
    public static string? ParentJoint(KitCatalog kit, string race, string joint)
    {
        ArgumentNullException.ThrowIfNull(kit);
        ArgumentNullException.ThrowIfNull(joint);
        var dot = joint.LastIndexOf('.');
        if (dot <= 0 || !int.TryParse(joint[(dot + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var k)) return null;
        var bone = joint[..dot];
        var rows = (kit.Base["bones"] as JsonArray ?? []).Concat(kit.Races.TryGetValue(race, out var r) ? r.AddBones : []).OfType<JsonObject>();
        foreach (var o in rows)
        {
            var id = (string?)o["id"];
            if (id is null) continue;
            var mirror = o["mirror"] is JsonValue mv && mv.GetValueKind() == System.Text.Json.JsonValueKind.True;
            var left = mirror && id.Contains(".R", StringComparison.Ordinal) && bone == id.Replace(".R", ".L", StringComparison.Ordinal);
            if (bone != id && !left) continue;
            var joints = (o["joints"] as JsonArray ?? []).Select(j => j is JsonValue v && v.TryGetValue<int>(out var n) ? n : int.MinValue).ToList();
            var at = joints.IndexOf(k);
            if (at < 0) return null;
            if (at > 0) return $"{bone}.{joints[at - 1]}";
            var parent = (string?)o["parent"];
            if (parent is null || o["parentJoint"] is not JsonValue pj || !pj.TryGetValue<int>(out var pjn)) return null;
            return $"{(left ? parent.Replace(".R", ".L", StringComparison.Ordinal) : parent)}.{pjn}";
        }
        return null;
    }

    /// <summary>
    /// K1's lint (request AR4h-2): every keep-out of every loaded fit must compile to cells. A target compiles when it is a
    /// coverage selector (<see cref="LayerCoverage.Compile(IEnumerable{string}, GearLayersConfig, out IReadOnlyList{string})"/>)
    /// or names a race feature (<see cref="FeatureParts"/>) every part of which rides a joint some region of
    /// gear-layers.json rides, itself or up its parent chain (<see cref="RiddenJoint"/>, the one rule the resolver,
    /// AssetField.FeatureCells, reads: request D0-4), the cells the builder resolves it to. Each breach is one notice naming the target, the
    /// fit file and the vocabulary it was looked up in. A <c>piece:</c> target is the assembler's feature keep-out, whose
    /// volume is no coverage by design (spec 3.8.16), so it is not judged here. WHY A LOAD NOTICE: a keep-out that
    /// compiles to nothing reads in the file as if it protects the crest; only a loud line says it protects nothing.
    /// </summary>
    public static IReadOnlyList<string> KeepOutTargets(GearLayersConfig cfg, KitCatalog kit)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(kit);
        var n = new List<string>();
        foreach (var (race, fit) in cfg.Fit.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            for (var i = 0; i < fit.KeepOuts.Count; i++)
            {
                var of = fit.KeepOuts[i].Of;
                if (of.StartsWith("piece:", StringComparison.Ordinal)) continue;
                var word = of.StartsWith("group:", StringComparison.Ordinal) ? of["group:".Length..] : of;
                LayerCoverage.Compile([word], cfg, out var errors);
                if (errors.Count == 0) continue;
                var at = $"{fit.SourceFile} fit.keepOuts[{i}]";
                var parts = FeatureParts(of, race, kit, out var vocabulary);
                if (parts.Count == 0)
                {
                    n.Add($"{at}: '{of}' compiles to no cell: it is {vocabulary}, so the keep-out protects nothing");
                    continue;
                }
                // D0-4: a part is loose only when no joint up its whole parent chain is ridden (a Solteria wing part rides
                // wing.R.1, and its chain reaches spine.2, where the back rides), so the lint says what the resolver does.
                var loose = parts.Where(p => RiddenJoint(cfg, kit, race, p.Rides) is null).ToList();
                if (loose.Count > 0)
                    n.Add($"{at}: '{of}' names {parts.Count} part(s) of race '{race}', but {loose.Count} ride a joint no region of " +
                          $"{GearLayersConfig.LayersFile} rides ({string.Join(", ", loose.Take(4).Select(p => $"{p.Part} rides '{(p.Rides.Length == 0 ? "nothing" : p.Rides)}'"))}), " +
                          "so the keep-out protects none of them");
            }
        return n;
    }

    // ---- T44: the scaffold tiles ---------------------------------------------------------------------------------

    /// <summary>
    /// T44: the regions tile each part and blob with no overlap and no hole (within <see cref="TileEpsS"/> and
    /// <see cref="TileEpsDeg"/>). A host's cells are its regions' and its companions'; the test points are the centres
    /// of the grid every cell boundary makes, so a hole or an overlap wider than the tolerance is always sampled and the
    /// answer needs no step to tune. The flexion zones are tiles like any other (they are where the rigid strata stop).
    /// </summary>
    public static IReadOnlyList<string> Tiling(GearLayersConfig cfg)
    {
        var cells = new SortedDictionary<string, List<(string Region, double S0, double S1, double A0, double A1)>>(StringComparer.Ordinal);
        void Add(string host, string region, double s0, double s1, (double, double)? arc)
        {
            if (!cells.TryGetValue(host, out var list)) cells[host] = list = new();
            var (a0, a1) = arc ?? (0, 360);
            list.Add((region, s0, s1, a0, a1));
        }
        foreach (var r in cfg.Regions.Values.OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            Add(r.Host, r.Id, Lo(r.Lo), Hi(r.Hi), r.Arc);
            // A companion with no span is its whole part (s 0-1) or its whole blob (open at both ends).
            foreach (var w in r.With)
                Add(w.Host, r.Id + "/with", w.Span?.S0 ?? (w.Blob ? double.NegativeInfinity : 0), w.Span?.S1 ?? (w.Blob ? double.PositiveInfinity : 1), w.Arc);
        }
        var notices = new List<string>();
        foreach (var (host, list) in cells)
        {
            var ss = list.SelectMany(c => new[] { c.S0, c.S1 }).Where(double.IsFinite).Distinct().OrderBy(x => x).ToList();
            var isBlob = cfg.Regions.Values.Any(r => r.Host == host && r.Blob) || list.Any(c => double.IsInfinity(c.S0) || double.IsInfinity(c.S1));
            // A part spans s 0-1; a blob is open at both ends, so a probe just past its outermost bounds tests the ends.
            var lo = isBlob ? (ss.Count > 0 ? ss[0] - 1 : -1) : 0;
            var hi = isBlob ? (ss.Count > 0 ? ss[^1] + 1 : 1) : 1;
            var sCuts = ss.Where(x => x > lo && x < hi).Prepend(lo).Append(hi).Distinct().OrderBy(x => x).ToList();
            var aCuts = list.SelectMany(c => new[] { Mod(c.A0), Mod(c.A1) }).Append(0).Append(360).Distinct().OrderBy(x => x).ToList();
            string? first = null;
            for (var i = 0; i + 1 < sCuts.Count && first is null; i++)
            {
                if (sCuts[i + 1] - sCuts[i] <= TileEpsS) continue;
                var s = (sCuts[i] + sCuts[i + 1]) / 2;
                for (var j = 0; j + 1 < aCuts.Count && first is null; j++)
                {
                    if (aCuts[j + 1] - aCuts[j] <= TileEpsDeg) continue;
                    var a = (aCuts[j] + aCuts[j + 1]) / 2;
                    var hits = list.Where(c => s > c.S0 && s < c.S1 && InArc(a, c.A0, c.A1)).Select(c => c.Region).ToList();
                    if (hits.Count == 1) continue;
                    first = hits.Count == 0
                        ? Fmt($"{host}: a hole at s {s:0.###}, theta {a:0.#} (no region covers it)")
                        : Fmt($"{host}: {string.Join(" and ", hits)} overlap at s {s:0.###}, theta {a:0.#}");
                }
            }
            if (first is not null)
                notices.Add($"{GearLayersConfig.LayersFile} regions: the regions do not tile {first} (T44: every part and the head " +
                            "are tiled with no overlap and no hole)");
        }
        return notices;
    }

    /// <summary>T44 and T91: every delta an archetype or a weight row writes (and every deltaKeys value) lies inside
    /// [<c>layering.deltaMin</c>, its stratum's <c>deltaMax</c>]. A stratum's own default is not judged here: on the
    /// band and strap strata it is no stand-off at all (a band's thickness is its <c>d</c>).</summary>
    public static IReadOnlyList<string> DeltaRanges(GearLayersConfig cfg)
    {
        var notices = new List<string>();
        foreach (var a in cfg.Assets.Values.OrderBy(a => a.Id, StringComparer.Ordinal))
        {
            if (!cfg.Strata.TryGetValue(a.Stratum, out var s) || double.IsNaN(s.DeltaMax)) continue;
            foreach (var (where, row) in Rows(a))
                foreach (var (key, d) in Deltas(row))
                    if (d < cfg.Layering.DeltaMin - 1e-9 || d > s.DeltaMax + 1e-9)
                        notices.Add(Fmt($"{GearLayersConfig.LayersFile} assets.{a.Id}{where}.{key}: delta {d} lies outside the {a.Stratum} stratum's range [{cfg.Layering.DeltaMin}, {s.DeltaMax}] (T44, D117)"));
        }
        return notices;
    }

    // ---- T91: every id resolves -----------------------------------------------------------------------------------

    /// <summary>
    /// T91 (data half): every id the layer files name resolves. An archetype's idiom; its material (<c>family</c>,
    /// <c>item</c> or a palette key, which the library's <c>byMaterial</c> keys one for one); its hanger's asset; its
    /// relief and deltaKeys parts; a cop's region or POINT; the hide rules' assets; <c>props</c> and
    /// <c>holsterWear</c>; every outfit's idiom, wear assets, weight rows and removal tokens; every fit's substitutes,
    /// reseat, dress and swaps. Each miss is one line naming its path.
    /// </summary>
    public static IReadOnlyList<string> References(GearLayersConfig cfg, GearDetailsConfig? details,
                                                   IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>? familyFor)
    {
        var n = new List<string>();
        var file = GearLayersConfig.LayersFile;
        var hosts = new HashSet<string>(cfg.Regions.Values.SelectMany(r => r.With.Select(w => w.Host).Prepend(r.Host)), StringComparer.Ordinal);
        bool Asset(string id) => cfg.Assets.ContainsKey(id) || cfg.Assets.ContainsKey(ToX(id));
        void Idiom(string? id, string path)
        {
            if (id is not null && details is not null && !details.Idioms.ContainsKey(id))
                n.Add($"{path}: the idiom \"{id}\" is not in {GearDetailsConfig.ArmorFileName} (T91)");
        }
        void Material(JsonNode? m, string path)
        {
            if (m is JsonValue v && v.TryGetValue<string>(out var word) && word is not ("family" or "item")
                && details is not null && !details.ByMaterial.ContainsKey(word))
                n.Add($"{path}: \"{word}\" is neither family, item nor a palette key (D18; T91)");
        }
        foreach (var a in cfg.Assets.Values.OrderBy(a => a.Id, StringComparer.Ordinal))
        {
            var p = $"{file} assets.{a.Id}";
            Idiom(a.Idiom, p + ".idiom");
            foreach (var (where, row) in Rows(a))
            {
                Material(row["material"], $"{p}{where}.material");
                if (row["hanger"] is JsonValue hv && hv.TryGetValue<string>(out var hanger))
                {
                    var colon = hanger.IndexOf(':');
                    if (!Asset(hanger[..colon]))
                        n.Add($"{p}{where}.hanger: \"{hanger[..colon]}\" is no archetype (T91)");
                    else if (SelectorParser.ParseAt(hanger[(colon + 1)..], out var why) is null)
                        n.Add($"{p}{where}.hanger: {why} (T91)");
                }
                foreach (var key in new[] { "relief", "deltaKeys" })
                    if (row[key] is JsonObject byPart)
                        foreach (var (part, _) in byPart)
                            if (!LookConfigReader.IsProse(part) && !hosts.Contains(GearLayersFileReader.SideOf(part, "R")))
                                n.Add($"{p}{where}.{key}.{part}: \"{part}\" is no part or blob of a region (T91)");
                if (row["region"] is JsonValue rv && rv.TryGetValue<string>(out var region)
                    && !cfg.Regions.ContainsKey(GearLayersFileReader.SideOf(region, "R")) && !IsPoint(region))
                    n.Add($"{p}{where}.region: \"{region}\" is no region and no landmark POINT (spec 3.8.1; T91)");
                if (row["span"] is JsonArray span && span[0] is JsonValue sv && sv.TryGetValue<string>(out var spanHost)
                    && !hosts.Contains(GearLayersFileReader.SideOf(spanHost, "R")))
                    n.Add($"{p}{where}.span: \"{spanHost}\" is no part or blob of a region (T91)");
            }
        }
        for (var i = 0; i < cfg.Hide.Count; i++)
            foreach (var sel in cfg.Hide[i].Hides.Prepend(cfg.Hide[i].Hider))
                if (sel.StartsWith("asset:", StringComparison.Ordinal) && !Asset(sel[6..].Split('@')[0]))
                    n.Add($"{file} hide[{i}]: \"{sel}\" names no archetype (T91)");
        foreach (var (prop, id) in cfg.Props)
            if (!Asset(id)) n.Add($"{file} props.{prop}: \"{id}\" is no archetype (D183; T91)");
        foreach (var (point, id) in new[] { ("back", cfg.HolsterWear.Back), ("hip", cfg.HolsterWear.Hip) })
            if (!Asset(id)) n.Add($"{file} holsterWear.{point}: \"{id}\" is no archetype (D184; T91)");

        var families = familyFor ?? new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>();
        IEnumerable<(OutfitRow Outfit, string Path, string? Weight)> AllOutfits()
        {
            foreach (var (slot, rows) in cfg.Outfits.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                foreach (var (id, o) in rows.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    yield return (o, $"{o.SourceFile} outfits.{slot}.{id}", WeightOf(families, slot, id));
            foreach (var (race, fit) in cfg.Fit.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                foreach (var (slot, rows) in fit.Outfits.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    foreach (var (id, o) in rows.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    {
                        // Fix 7: a race-only outfit may never take a family word of its slot ("ids are global").
                        if (familyFor is not null && WeightOf(families, slot, id) is not null)
                            n.Add($"{fit.SourceFile} outfits.{slot}.{id}: a race-only outfit may not take the family word \"{id}\" of {slot} (ids are global, spec 3.8.19.1; T44)");
                        yield return (o, $"{fit.SourceFile} outfits.{slot}.{id}", null);
                    }
        }
        foreach (var (o, p, weight) in AllOutfits().ToList())
        {
            Idiom(o.Idiom, p + ".idiom");
            if (o.BaseMaterial is not "item") Material(JsonValue.Create(o.BaseMaterial), p + ".baseMaterial");
            foreach (var (entry, ep) in Entries(o, p))
            {
                if (!Asset(entry.Asset))
                {
                    n.Add($"{ep}: \"{entry.Asset}\" is no archetype of {file} (T91)");
                    continue;
                }
                var a = cfg.Assets.GetValueOrDefault(entry.Asset) ?? cfg.Assets[ToX(entry.Asset)];
                if (weight is not null && a.AtWeight(weight) is null)
                    n.Add($"{ep}: {a.Id} has no {weight} row (the spec table's em dash), so this outfit cannot wear it (SC-A0 fix 21; T44)");
                Material(entry.Placement["material"], ep + ".material");
            }
            foreach (var (stepNo, step) in o.Steps)
            {
                foreach (var asset in step.Remove.Concat(step.Set.Keys))
                    if (!Asset(asset)) n.Add($"{p}.steps.{stepNo}: \"{asset}\" is no archetype (T91)");
            }
            foreach (var v in o.Variants)
                foreach (var token in v.Remove)
                    if (RemovalError(token, cfg, details) is { } why) n.Add($"{p}.variants.{v.Id}: {why} (T91)");
            foreach (var (edge, tiers) in o.IdiomOverrides)
                foreach (var (tier, kit) in tiers)
                    if (details is not null && !details.TrimKits.ContainsKey(kit))
                        n.Add($"{p}.idiomOverrides.{edge}.{tier}: \"{kit}\" is no trim kit (T91)");
        }
        foreach (var (race, fit) in cfg.Fit.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var p = $"{fit.SourceFile} fit";
            for (var i = 0; i < fit.Substitute.Count; i++)
                if (fit.Substitute[i].To is { } to && !Asset(to)) n.Add($"{p}.substitute[{i}].to: \"{to}\" is no archetype (T91)");
            if (fit.Reseat is { } reseat && !Asset(reseat.Split(':')[0])) n.Add($"{p}.reseat: \"{reseat}\" names no archetype (T91)");
            foreach (var (idiom, dress) in fit.Dress)
            {
                Idiom(idiom, $"{p}.dress.{idiom}");
                foreach (var e in dress.Sil3.Concat(dress.Sig4))
                    if (e.Asset?["asset"] is JsonValue av && av.TryGetValue<string>(out var id) && !Asset(id))
                        n.Add($"{p}.dress.{idiom}: \"{id}\" is no archetype (T91)");
            }
            foreach (var (from, to) in fit.Details)
                foreach (var swap in new[] { from, to })
                    if (details is not null && SwapError(swap, details) is { } why) n.Add($"{fit.SourceFile} details.{from}: {why} (T91)");
        }
        return n;
    }

    // ---- T54: one key per fact, the tag rows -------------------------------------------------------------------------

    /// <summary>T54's armor row "<c>kinds.hang.tuck</c> beside <c>noFloat.hangTuck</c>": a kind row never carries a number
    /// another key owns (<see cref="OwnedKindKeys"/>), and a strap kind never restates the strap module's own size keys.</summary>
    public static IReadOnlyList<string> OneKeyPerFact(GearLayersConfig cfg, GearDetailsConfig? details)
    {
        var n = new List<string>();
        var strapKeys = details?.Modules.GetValueOrDefault("strap")?.Worn?.Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal)
                        ?? new HashSet<string>(StringComparer.Ordinal);
        foreach (var (kind, row) in cfg.Kinds.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            foreach (var (key, _) in row)
            {
                if (LookConfigReader.IsProse(key)) continue;
                if (OwnedKindKeys.TryGetValue(key, out var owner))
                    n.Add($"{GearLayersConfig.LayersFile} kinds.{kind}.{key}: a second home for {owner} (one key per fact; T54)");
                else if (kind == "strap" && strapKeys.Contains(key))
                    n.Add($"{GearLayersConfig.LayersFile} kinds.strap.{key}: a second home for modules.strap.params.worn.{key} (one key per fact; T54)");
            }
        return n;
    }

    /// <summary>
    /// T54's tag rows (D125): a <c>tagDetails</c> row speaks at CLOSE range only, so a <c>module</c> row never draws a
    /// module whose LOD0 depth is SIL (a <c>studded</c> row adding a <c>vandyke</c> would change the outline, which is
    /// the idioms' <c>sil3</c>), and never repeats a call an idiom's <c>sil3</c> or <c>sig4</c> already makes; a
    /// <c>paramShift</c> row never touches a host a <c>sil3</c>/<c>sig4</c> call names.
    /// </summary>
    public static IReadOnlyList<string> TagRows(GearDetailsConfig details)
    {
        var n = new List<string>();
        var bracket = details.Idioms.Values.SelectMany(i => i.Sil3.Concat(i.Sig4)).Where(e => e.Call is not null).Select(e => e.Call!).ToList();
        for (var i = 0; i < details.TagDetails.Count; i++)
        {
            var t = details.TagDetails[i];
            var p = $"{GearDetailsConfig.ArmorFileName} tagDetails[{i}] ({t.Match})";
            if (t.Call is { } call)
            {
                // SIL at LOD0, or a byDepth module that can REACH SIL (its worn block names a silDepthMin: an edge
                // profile cut deep enough is an outline) in a variant that is not INK-only: either changes the outline,
                // which is the idioms' sil3 and sig4 (the read ladder's bracket), never a tag's. A byDepth rivet steps
                // between relief and INK by pixel size only, so a studded row stays a close-range read.
                if (details.Modules.TryGetValue(call.Module, out var m)
                    && (m.Depth.Lod0.Contains("sil")
                        || m.Depth.Lod0.Contains(GearGrammar.DepthByDepth) && m.Worn?["silDepthMin"] is not null
                           && !(m.Variants.TryGetValue(call.VariantAt(GearGrammar.MaxTier) ?? "", out var vr) && vr["ink"] is JsonValue iv && iv.GetValue<bool>())))
                    n.Add($"{p}: '{call.Module}.{call.VariantAt(GearGrammar.MaxTier)}' changes the outline at LOD0, and a tag row speaks at close range only (D125; T54)");
                if (bracket.Any(b => b.Module == call.Module && b.VariantAt(GearGrammar.MaxTier) == call.VariantAt(GearGrammar.MaxTier)))
                    n.Add($"{p}: '{call.Module}.{call.VariantAt(GearGrammar.MaxTier)}' is an idiom's sil3 or sig4 call, never a tag row's (T54)");
            }
            else if (t.Host is { } host && bracket.Any(b => b.Host == host))
                n.Add($"{p}: a paramShift on {host.Kind} {host.Value}, which a sil3 or sig4 call dresses (T54)");
        }
        return n;
    }

    // ---- T91: the strata maps and the idioms' bindings -----------------------------------------------------------------

    /// <summary>
    /// T91 (review 2) and SC-A0's Q9: every stratum's idiom map names idioms of the library; every surface family
    /// <c>byMaterial</c> gives is mapped by it or falls to its <c>*</c> (a stated default, never a silent miss); and a map
    /// keys ONE space, surface families or layer kinds (plus <c>*</c>), never both, because the lookup
    /// (<see cref="GearLayersCatalog.StratumIdiom"/>) reads the family first and a mixed map would answer by an order no
    /// one wrote down.
    /// </summary>
    public static IReadOnlyList<string> StrataIdiomMaps(GearLayersConfig cfg, GearDetailsConfig details)
    {
        var n = new List<string>();
        var families = details.ByMaterial.Values.Distinct(StringComparer.Ordinal).OrderBy(f => f, StringComparer.Ordinal).ToList();
        foreach (var s in cfg.Strata.Values.OrderBy(s => s.Ord))
        {
            if (s.Idiom.Count == 0) continue;
            var p = $"{GearLayersConfig.LayersFile} strata.{s.Word}.idiom";
            foreach (var (key, idiom) in s.Idiom)
                if (!details.Idioms.ContainsKey(idiom)) n.Add($"{p}.{key}: the idiom \"{idiom}\" is not in {GearDetailsConfig.ArmorFileName} (T91)");
            var byKind = s.Idiom.Keys.Count(k => GearGrammar.IndexOf(GearGrammar.LayerKinds, k) >= 0);
            var byFamily = s.Idiom.Keys.Count(k => k != "*" && GearGrammar.IndexOf(GearGrammar.LayerKinds, k) < 0);
            if (byKind > 0 && byFamily > 0)
                n.Add($"{p}: the map keys both surface families and layer kinds; it keys one space (SC-A0 Q9; T91)");
            foreach (var k in s.Idiom.Keys.Where(k => k != "*" && GearGrammar.IndexOf(GearGrammar.LayerKinds, k) < 0))
                if (!details.Surfaces.ContainsKey(k)) n.Add($"{p}.{k}: \"{k}\" is no surface family (T91)");
            if (byKind == 0 && !s.Idiom.ContainsKey("*"))
                foreach (var f in families.Where(f => !s.Idiom.ContainsKey(f)))
                    n.Add($"{p}: the surface family \"{f}\" is mapped by neither the map nor its \"*\" (T91, review 2)");
        }
        return n;
    }

    /// <summary>
    /// T91 over the armor extension (the half the library's own loader cannot see, because it does not read the layer
    /// file): every idiom's <c>sil3</c>/<c>sig4</c> asset entry names an archetype and an armor slot, and every call's
    /// <c>host</c> names a real archetype, stratum or layer kind (a material host is the library's own check); a tag
    /// row's host the same.
    /// </summary>
    public static IReadOnlyList<string> IdiomBindings(GearLayersConfig cfg, GearDetailsConfig details)
    {
        var n = new List<string>();
        bool Asset(string id) => cfg.Assets.ContainsKey(id) || cfg.Assets.ContainsKey(ToX(id));
        void Host((string Kind, string Value)? host, string p)
        {
            if (host is not { } h) return;
            var ok = h.Kind switch
            {
                "asset" => Asset(h.Value),
                "stratum" => cfg.Strata.ContainsKey(h.Value),
                "kind" => GearGrammar.IndexOf(GearGrammar.LayerKinds, h.Value) >= 0,
                _ => true,
            };
            if (!ok) n.Add($"{p}: the host {h.Kind} \"{h.Value}\" is in no layer file (T91)");
        }
        foreach (var (id, idiom) in details.Idioms.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var p = $"{GearDetailsConfig.ArmorFileName} idioms.{id}";
            foreach (var c in idiom.Surface) Host(c.Host, p + ".surface");
            foreach (var (list, name) in new[] { (idiom.Sil3, "sil3"), (idiom.Sig4, "sig4") })
                foreach (var e in list)
                {
                    if (e.Call is { } c) Host(c.Host, $"{p}.{name}");
                    else if (e.Asset is { } a)
                    {
                        var asset = a["asset"]?.GetValue<string>() ?? "";
                        if (!Asset(asset)) n.Add($"{p}.{name}: \"{asset}\" is no archetype of {GearLayersConfig.LayersFile} (T91)");
                        if (a["slot"] is not JsonValue sv || !sv.TryGetValue<string>(out var slot) || !GearLook.ArmorSlots.Contains(slot))
                            n.Add($"{p}.{name}: the asset entry \"{asset}\" names no armor slot (spec 3.8.19.3; T91)");
                    }
                }
        }
        for (var i = 0; i < details.TagDetails.Count; i++)
            Host(details.TagDetails[i].Host, $"{GearDetailsConfig.ArmorFileName} tagDetails[{i}]");
        return n;
    }

    // ---- T44: the one-off budget ------------------------------------------------------------------------------------

    /// <summary>
    /// T44 and D171: geometry keys set in an outfit are overrides; with <c>idiomOverrides</c> they are counted against
    /// <c>layering.oneOffCap</c> (the share of the outfit's placements that may carry one), and an override that sets a
    /// key to the value its archetype's row already gives is an error (D182: it is no override, only a second home for
    /// the number). The weight row is <c>familyFor</c>'s; without it the archetype's default row
    /// (<see cref="Archetype.AtDefault"/>) is compared.
    /// </summary>
    public static IReadOnlyList<string> OneOffBudget(GearLayersConfig cfg,
                                                     IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>? familyFor)
    {
        var n = new List<string>();
        var families = familyFor ?? new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>();
        foreach (var (o, p) in AllOutfits(cfg))
        {
            var weight = WeightOf(families, o.Slot, o.Id);
            var placements = 0;
            var withOverride = 0;
            foreach (var (entry, ep) in Entries(o, p))
            {
                placements++;
                if (entry.Overrides.Count > 0) withOverride++;
                var a = cfg.Assets.GetValueOrDefault(entry.Asset) ?? cfg.Assets.GetValueOrDefault(ToX(entry.Asset));
                // Without a weight (a race-only outfit, or no familyFor) the archetype's DEFAULT row is compared, never
                // whichever weight row comes first in the file: an override must not be judged against a weight it is
                // never worn at.
                var row = a is null ? null : weight is not null ? a.AtWeight(weight) : a.AtDefault();
                foreach (var (key, value) in entry.Overrides)
                    if (row is not null && row.TryGetPropertyValue(key, out var given) && Same(given, value))
                        n.Add($"{ep}.{key}: sets the value {a!.Id}'s row already gives ({value?.ToJsonString()}): no override, a second home for the number (D182; T44)");
            }
            foreach (var (_, set) in o.Steps.Values.SelectMany(s => s.Set))
                if (set.Any(kv => GearLayersConfig.GeometryKeys.Contains(kv.Key))) withOverride++;
            withOverride += o.IdiomOverrides.Count;
            if (placements > 0 && withOverride > cfg.Layering.OneOffCap * placements + 1e-9)
                n.Add(Fmt($"{p}: {withOverride} of {placements} placements carry an override ({100.0 * withOverride / placements:0}%), over the one-off cap {cfg.Layering.OneOffCap:0.##} (D171; T44)"));
        }
        return n;
    }

    // ---- T48 a: tier is quality, the data half ----------------------------------------------------------------------

    /// <summary>
    /// T48 (a), the data half of R3b: across steps 2-4 no thickness source of a worn asset changes (a step's <c>set</c>
    /// carrying a <see cref="ThicknessKeys"/> key is red: "a delta grown at step 3", "a tier relief bump"); a step never
    /// adds a second tier of a hang already hung from the same hanger ("an added standoff tier at step 3"); and an
    /// added <c>drape</c> stands at its kind row's standoff (<c>kinds.drape.standoff</c>, 0.002 as shipped; row W6: the lint
    /// reads its floor from the config, so the one armor row that thins the drape thins what it is judged against) with a
    /// thickness at most <c>deltaMin</c>. The sampled half (the outermost
    /// t_eff over each step-1 region) is the composer's and runs at AR4h and AR7b.
    /// </summary>
    public static IReadOnlyList<string> TierIsQuality(GearLayersConfig cfg)
    {
        var n = new List<string>();
        foreach (var (o, p) in AllOutfits(cfg))
        {
            var hangers = new Dictionary<string, string>(StringComparer.Ordinal);
            void Hang(WearEntry e)
            {
                var a = cfg.Assets.GetValueOrDefault(e.Asset) ?? cfg.Assets.GetValueOrDefault(ToX(e.Asset));
                if (a is null || a.Kind != "hang") return;
                var hanger = (e.Placement["hanger"] ?? a.Geometry["hanger"])?.GetValue<string>();
                if (hanger is not null) hangers.TryAdd($"{a.Stratum}|{hanger}", e.Asset);
            }
            foreach (var e in o.Wear) Hang(e);
            foreach (var (stepNo, step) in o.Steps.OrderBy(kv => kv.Key))
            {
                var sp = $"{p}.steps.{stepNo}";
                foreach (var (asset, keys) in step.Set)
                    foreach (var key in keys.Select(kv => kv.Key).Where(ThicknessKeys.Contains))
                        n.Add($"{sp}.set.{asset}.{key}: a thickness source changes with tier; a tier adds quality, never bulk (R3b; T48 a)");
                foreach (var e in step.Add)
                {
                    var a = cfg.Assets.GetValueOrDefault(e.Asset) ?? cfg.Assets.GetValueOrDefault(ToX(e.Asset));
                    if (a is null) continue;
                    foreach (var key in e.Overrides.Select(kv => kv.Key).Where(ThicknessKeys.Contains))
                        n.Add($"{sp}.add {e.Asset}.{key}: a step-added asset takes its archetype's thickness, never its own (R3b; T48 a)");
                    if (a.Kind == "hang")
                    {
                        var hanger = (e.Placement["hanger"] ?? a.Geometry["hanger"])?.GetValue<string>();
                        if (hanger is not null && hangers.TryGetValue($"{a.Stratum}|{hanger}", out var under))
                            n.Add($"{sp}.add {e.Asset}: a second {a.Stratum} tier hung from {hanger} over {under}: an added standoff tier is bulk (R3b; T48 a)");
                        Hang(e);
                    }
                    if (a.Kind == "drape")
                    {
                        var standoff = (e.Overrides["standoff"] ?? a.Geometry["standoff"] ?? cfg.Kinds.GetValueOrDefault("drape")?["standoff"]) is JsonValue sv ? sv.GetValue<double>() : double.NaN;
                        var thick = (e.Overrides["thick"] ?? a.Geometry["thick"]) is JsonValue tv ? tv.GetValue<double>() : 0;
                        var kindStandoff = cfg.Kinds.GetValueOrDefault("drape")?["standoff"] is JsonValue kv ? kv.GetValue<double>() : double.NaN;
                        if (!(Math.Abs(standoff - kindStandoff) <= 1e-9) || thick > cfg.Layering.DeltaMin + 1e-9)
                            n.Add(Fmt($"{sp}.add {e.Asset}: an added drape stands at {kindStandoff} (the drape kind's standoff) and is at most deltaMin thick (R3b; T48 a)"));
                    }
                }
            }
        }
        return n;
    }

    // ---- T49: the kit ladder -------------------------------------------------------------------------------------------

    /// <summary>
    /// T49's kit half, "NEVER LESS ELABORATE" (row W6; PROPOSAL rev 2 4.3: "T49 relaxed to never less elaborate"): for every
    /// idiom and every edge class it dresses, its kit's module multiset at tier t+1 CONTAINS tier t's (a module may change
    /// form only by a variant rung of its own call, spec 3.8.10), so a higher tier never drops what a lower one drew. An
    /// equal multiset is accepted: a one-tier kit (the meander trim, black at every tier) reads its tier in FINISH, through
    /// the modifier stack's tier rows (polish, crispness, glimmer, the cut-line rung), which is the method's tier channel;
    /// the old "strictly larger to T3" made such a kit a load notice and pushed tier back into added geometry
    /// (review3/modularity/logs/run1.log: a.edge.tosei refused).
    /// THIS HALF IS A STRUCTURAL ASSERTION, NOT A DATA GATE (rv-S2.W6 finding 2): <see cref="KitAt"/> takes the calls whose
    /// <c>from</c> is at or below the tier, so a kit's call set only grows with tier, and <see cref="Dropped"/> compares
    /// module ids with the variant stripped, so no trim-kit row the schema can express makes this return a line. It stays
    /// because it states the law next to the shape that makes it true: a schema change that lets a call LEAVE at a tier (a
    /// "to" rung) would make it live, and Core's TierLadderTests pins it on the shipped library. The half data CAN break,
    /// and the one that refuses, is <see cref="OverrideLadder"/>; the accept case is judged on the full load
    /// (RelativeBulkTests.T49AcceptsAOneTierTrimKit reads <see cref="GearLayersCatalog.Create"/>'s notices).
    /// </summary>
    public static IReadOnlyList<string> KitLadder(GearDetailsConfig details)
    {
        var n = new List<string>();
        foreach (var (kitId, kit) in KitsOfIdioms(details))
            for (var t = GearGrammar.MinTier; t < GearGrammar.MaxTier; t++)
                if (Dropped(KitAt(kit, t), KitAt(kit, t + 1)) is { Count: > 0 } lost)
                    n.Add($"{OwnerFile(kit)} trimKits.{kitId}: its tier-{t + 1} kit drops {string.Join(", ", lost)} of tier {t}'s; a higher tier is never less elaborate (T49)");
        return n;
    }

    /// <summary>
    /// T49 on an outfit's <c>idiomOverrides</c> (row W6): the kit an edge class actually draws at each tier, the outfit's
    /// override at the highest override tier at or below it (StrataPlacer.OverrideKit's rule) else its idiom's own, holds
    /// every module the tier below drew. This is where a higher tier CAN be less elaborate in data: an override that
    /// swaps a T4 rim to a kit without the T3 engrave and rivets ("a T3 kit that drops T2's roll", spec 11.4's named
    /// mutation). An override that names no kit or an idiom the library lacks is T91's line, not this one.
    /// </summary>
    public static IReadOnlyList<string> OverrideLadder(GearLayersConfig cfg, GearDetailsConfig details)
    {
        var n = new List<string>();
        foreach (var (o, p) in AllOutfits(cfg))
        {
            if (o.IdiomOverrides.Count == 0) continue;
            details.Idioms.TryGetValue(o.Idiom, out var idiom);
            foreach (var (cls, byTier) in o.IdiomOverrides.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                IReadOnlyList<string>? At(int t)
                {
                    string? kitId = null;
                    foreach (var k in byTier.Keys.OrderBy(k => k))
                        if (k <= t) kitId = byTier[k];
                    kitId ??= idiom is not null && idiom.Edges.TryGetValue(cls, out var own) ? own : null;
                    return kitId is not null && details.TrimKits.TryGetValue(kitId, out var kit) ? KitAt(kit, t) : kitId is null ? [] : null;
                }
                for (var t = GearGrammar.MinTier; t < GearGrammar.MaxTier; t++)
                    if (At(t) is { } lo && At(t + 1) is { } hi && Dropped(lo, hi) is { Count: > 0 } lost)
                        n.Add($"{p}.idiomOverrides.{cls}: at tier {t + 1} the edge draws {(hi.Count == 0 ? "nothing" : string.Join(", ", hi))}, dropping {string.Join(", ", lost)} of tier {t}'s; a higher tier is never less elaborate (T49)");
            }
        }
        return n;
    }

    /// <summary>The modules of <paramref name="lower"/> that <paramref name="higher"/> lacks, by module id and count (a
    /// variant change inside a call is a change of form, never a drop), in the lower kit's order.</summary>
    internal static List<string> Dropped(IReadOnlyList<string> lower, IReadOnlyList<string> higher)
    {
        static string Module(string word) => word[..word.LastIndexOf('.')];
        var left = higher.Select(Module).GroupBy(m => m, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var lost = new List<string>();
        foreach (var m in lower.Select(Module))
            if (left.TryGetValue(m, out var c) && c > 0) left[m] = c - 1;
            else lost.Add(m);
        return lost;
    }

    /// <summary>A kit's module multiset at <paramref name="tier"/>, as <c>module.variant</c> words in call order.</summary>
    public static IReadOnlyList<string> KitAt(TrimKit kit, int tier)
        => kit.Calls.Where(c => c.FromTier <= tier).Select(c => $"{c.Module}.{c.VariantAt(tier)}").ToList();

    /// <summary>Every kit an idiom names on some edge class, once, ordinally.</summary>
    public static IEnumerable<(string Id, TrimKit Kit)> KitsOfIdioms(GearDetailsConfig details)
        => details.Idioms.Values.SelectMany(i => i.Edges.Values).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal)
                  .Where(details.TrimKits.ContainsKey).Select(k => (k, details.TrimKits[k]));

    // ---- the coverage half (needs LayerCoverage.Compile) ----------------------------------------------------------------

    /// <summary>
    /// The coverage lints (T44, T91), through the one compiler: every coverage selector the layer files hold compiles
    /// (the archetypes' and their weight rows', every wear entry's and set's, every substitute's); no rigid asset covers
    /// a flexion region (a lame stack may span <c>waist</c>; a head shell built as a bucket, <c>size</c>, stands clear of
    /// the throat its rim rests above, so it is not a conforming cover there); two assets of one stratum in one outfit
    /// at one step share a cell only at different plies (D170); and every wear entry lies inside its slot's regions
    /// (<see cref="SlotRegions"/>). Membership is sampled every <paramref name="stepS"/> of s and
    /// <paramref name="stepDeg"/> degrees at cell interiors through <see cref="LayerCoverage.Contains"/>, the public test.
    /// </summary>
    public static IReadOnlyList<string> Coverage(GearLayersConfig cfg,
                                                 IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>? familyFor,
                                                 double stepS = 0.02, double stepDeg = 5)
    {
        var n = new List<string>();
        var families = familyFor ?? new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>();
        IReadOnlyList<CoverCell> Compile(IEnumerable<string> selectors, string p)
        {
            var cells = LayerCoverage.Compile(selectors, cfg, out var errors);
            foreach (var e in errors) n.Add($"{p}: {e} (T91)");
            return cells;
        }
        var flex = cfg.Regions.Values.Where(r => r.Flex).OrderBy(r => r.Id, StringComparer.Ordinal)
                      .Select(r => (r.Id, Cells: LayerCoverage.Compile([r.Id], cfg, out _))).ToList();
        foreach (var a in cfg.Assets.Values.OrderBy(a => a.Id, StringComparer.Ordinal))
            foreach (var (where, row) in Rows(a))
            {
                var p = $"{GearLayersConfig.LayersFile} assets.{a.Id}{where}";
                var covers = row["cover"] switch
                {
                    JsonArray arr => [arr.Select(x => x!.GetValue<string>()).ToList()],
                    JsonObject byState => byState.Where(kv => !LookConfigReader.IsProse(kv.Key)).Select(kv => kv.Value!.AsArray().Select(x => x!.GetValue<string>()).ToList()).ToList(),
                    _ => new List<List<string>>(),
                };
                foreach (var cover in covers)
                {
                    var cells = Compile(cover, p + ".cover");
                    if (a.Stratum == "rigid" && row["size"] is null)
                        foreach (var (fid, fcells) in flex)
                            if (a.Kind == "lames" && fid == "waist") continue;
                            else if (Meets(cells, fcells, stepS, stepDeg))
                                n.Add($"{p}: a rigid {a.Kind} covers the flexion zone {fid}; plates stop short of it (D114; T44)");
                }
            }
        foreach (var (o, p) in AllOutfits(cfg))
        {
            var weight = WeightOf(families, o.Slot, o.Id);
            var worn = new List<(string Asset, string Stratum, int Ply, IReadOnlyList<CoverCell> Cells, string Path)>();
            void Wear(WearEntry e, string ep)
            {
                var a = cfg.Assets.GetValueOrDefault(e.Asset) ?? cfg.Assets.GetValueOrDefault(ToX(e.Asset));
                if (a is null || a.Kind is "hang" or "band" or "strap" or "drape" or "lames" or "cop") return;
                var row = weight is not null ? a.AtWeight(weight) : a.AtDefault();
                if (row is null) return;
                // A state-keyed default (the cowl) is read at the entry's state, else the archetype's own.
                var cover = row["cover"] is JsonObject byState
                    ? byState[(e.Placement["state"] ?? row["state"])?.GetValue<string>() ?? "up"]
                    : row["cover"];
                var selectors = e.Placement["cover"] is JsonArray own ? own.Select(x => x!.GetValue<string>()).ToList()
                              : cover is JsonArray def ? def.Select(x => x!.GetValue<string>()).ToList() : new List<string>();
                if (e.Placement["coverAdd"] is JsonArray add) selectors.AddRange(add.Select(x => x!.GetValue<string>()));
                var cells = Compile(selectors, ep + ".cover");
                var ply = e.Placement["ply"] is JsonValue pv ? pv.GetValue<int>() : a.Ply;
                worn.Add((e.Asset, a.Stratum, ply, cells, ep));
                var allowed = SlotRegions.TryGetValue(o.Slot, out var own2) ? own2.ToList() : new List<string>();
                if (o.Slot == "chestplate" && SleeveStrata.Contains(a.Stratum)) allowed.AddRange(ChestSleeveRegions);
                var slotCells = LayerCoverage.Compile(allowed, cfg, out _);
                if (!Inside(cells, slotCells, stepS, stepDeg))
                    n.Add($"{ep}: {e.Asset}'s coverage leaves the {o.Slot}'s regions (spec 3.8.18.3; T44, T91)");
            }
            var i = 0;
            foreach (var e in o.Wear) Wear(e, $"{p}.wear[{i++}]");
            foreach (var (stepNo, step) in o.Steps.OrderBy(kv => kv.Key))
            {
                i = 0;
                foreach (var e in step.Add) Wear(e, $"{p}.steps.{stepNo}.add[{i++}]");
            }
            for (var x = 0; x < worn.Count; x++)
                for (var y = x + 1; y < worn.Count; y++)
                    if (worn[x].Stratum == worn[y].Stratum && worn[x].Ply == worn[y].Ply && Meets(worn[x].Cells, worn[y].Cells, stepS, stepDeg))
                        n.Add($"{worn[y].Path}: {worn[y].Asset} shares a cover cell with {worn[x].Asset} in the {worn[x].Stratum} stratum at ply {worn[x].Ply}; one cell, one asset per ply (D170; T44)");
        }
        foreach (var (race, fit) in cfg.Fit.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            for (var k = 0; k < fit.Substitute.Count; k++)
                Compile(fit.Substitute[k].At, $"{fit.SourceFile} fit.substitute[{k}].at");
        return n;
    }

    // ---- SignatureBudget (T91's budget half; review 2b, RV4R2-51) ------------------------------------------------------

    /// <summary>
    /// The strata whose assets are an outfit's GARMENT, the surface the bracket elaborates (spec 3.8.2's table): soft,
    /// mail, rigid and over. <c>body</c> and <c>under</c> are paint; <c>trim</c> (belts, bands, straps) and
    /// <c>worn</c> (the pack, the accessories) lie over any outfit and are dressed by their own stratum's map, so
    /// "the outfit's own idiom dresses the assets of its OUTERMOST stratum" (spec 3.8.10) reads as the outermost of
    /// these four. Without the restriction a belt (trim, ord 6) would be every plate chest's outermost stratum and the
    /// plate bracket, on <c>{ "stratum": "rigid" }</c>, would find no host at all.
    /// </summary>
    public static readonly IReadOnlyList<string> GarmentStrata = ["soft", "mail", "rigid", "over"];

    /// <summary>
    /// The knuckle POINTs a gauntlet publishes (<c>point.knuckle.&lt;k&gt;</c>, spec 3.8.4) on the reference hand: three,
    /// as spec 3.8.10's plate row prints them (<c>crest.gadling</c> x 3). The estimate's one anchor count no data row
    /// carries; a people with more digits gets more, which only raises its own look's count.
    /// </summary>
    public const int KnucklesPerHand = 3;

    /// <summary>
    /// T91's budget half, a FLAG at AR1a (AR2b types the SIL share from it; review 2b, RV4R2-51). Three kinds of line:
    /// <list type="bullet">
    /// <item><c>[signature] &lt;idiom&gt; T&lt;t&gt; per call</c>: each <c>sil3</c> and <c>sig4</c> call's <c>perInstance</c>
    /// cost summed ONCE (one host, one anchor), per level and per module kind: a per-call reference, never a look's
    /// cost.</item>
    /// <item><c>[signature] figure &lt;slot&gt;.&lt;outfit&gt; T&lt;t&gt;</c>, one per outfit of <paramref name="figure"/> (3.8.18's
    /// heaviest in every slot; the toy head-to-toe heavy figure until the shipped outfit files exist): every PLACED
    /// instance of the outfit idiom's bracket (T3) and signature (T4) on that outfit as worn at the tier; and
    /// <c>[signature] figure T&lt;t&gt; total</c>, their sum. This is the number the SIL share is typed against.</item>
    /// <item><c>[signature] figure T&lt;t&gt; ink</c>: the look's INK record estimate.</item>
    /// </list>
    /// HOW AN INSTANCE IS COUNTED (<see cref="Bracket"/>): a call is resolved against every worn asset that matches its
    /// host (an asset id anywhere in the outfit, inner strata included, spec 3.8.10's "a SIL call reaches an
    /// inner-stratum asset only when it names that asset as its host"; a stratum, kind or material only among the
    /// outfit's outermost garment stratum), times the host's sides (<c>.X</c>), times the anchors the call names on it
    /// (<see cref="Anchors"/>). The worn set is the outfit at the tier (<see cref="WornAt"/>): step 1, every step up to
    /// the tier, and the idiom's own asset entries (D74's rerebraces and tassets, the stole, the standard), which are
    /// hosts like any other. Exposure is ignored (a covered edge still counts), so the figure is an UPPER estimate of
    /// what assembly will place; AR2b's measured gate replaces it.
    /// </summary>
    public static IReadOnlyList<string> SignatureBudget(GearLayersConfig cfg, GearDetailsConfig details,
                                                        IEnumerable<(OutfitRow Outfit, string Weight)> figure)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(details);
        var lines = new List<string>();
        foreach (var (id, idiom) in details.Idioms.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            foreach (var tier in new[] { 3, 4 })
            {
                var cost = new int[3];
                var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var assets = new List<string>();
                foreach (var e in idiom.Sil3.Concat(tier >= 4 ? idiom.Sig4 : []))
                {
                    if (e.Asset is { } a)
                    {
                        assets.Add(a["asset"]!.GetValue<string>());
                        continue;
                    }
                    var c = e.Call!;
                    if (c.FromTier > tier || !details.Modules.TryGetValue(c.Module, out var m)) continue;
                    Charge(cost, kinds, c, m, 1, details);
                }
                lines.Add($"[signature] {id} T{tier} per call: sil={cost[0]}/{cost[1]}/{cost[2]} " +
                          $"kinds={Kinds(kinds)}{(assets.Count == 0 ? "" : " assets=" + string.Join(",", assets))}");
            }
        var outfits = figure.ToList();
        foreach (var tier in new[] { 3, 4 })
        {
            var total = new int[3];
            var totalKinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var (o, weight) in outfits)
            {
                var (cost, kinds, instances) = Bracket(cfg, details, o, weight, tier);
                for (var l = 0; l < 3; l++) total[l] += cost[l];
                foreach (var (k, v) in kinds) totalKinds[k] = totalKinds.GetValueOrDefault(k) + v;
                lines.Add($"[signature] figure {o.Slot}.{o.Id} T{tier} idiom={o.Idiom} sil={cost[0]}/{cost[1]}/{cost[2]} " +
                          $"kinds={Kinds(kinds)} instances={instances}");
            }
            var caps = string.Join(",", totalKinds.Keys.Where(details.Modules.ContainsKey).Select(k => $"{k}={details.Modules[k].Budget.LookCap}"));
            lines.Add($"[signature] figure T{tier} total sil={total[0]}/{total[1]}/{total[2]} kinds={Kinds(totalKinds)} " +
                      $"(placed instances, exposure ignored: an upper estimate; the kinds' lookCaps, which never cap a bracket: {(caps.Length == 0 ? "-" : caps)})");
        }
        foreach (var tier in new[] { 3, 4 })
        {
            var fields = 0;
            var ornaments = 0;
            foreach (var (o, weight) in outfits)
                foreach (var w in WornAt(cfg, details, o, weight, tier))
                {
                    var (_, family) = MaterialOf(o, w.Row, w.Placement, details);
                    var surface = cfg.Strata.GetValueOrDefault(w.Archetype.Stratum)?.Surface ?? family;
                    if (surface is not null && details.Surfaces.TryGetValue(surface, out var ladder) && ladder[tier - 1] != "plain") fields += w.Sides;
                    var idiomId = w.Archetype.Idiom ?? (cfg.Strata.TryGetValue(w.Archetype.Stratum, out var s) ? Pick(s.Idiom, family ?? "", w.Archetype.Kind) : null);
                    if (idiomId is null || !details.Idioms.TryGetValue(idiomId, out var idiom)) continue;
                    ornaments += w.Sides * idiom.Surface.Count(c => c.FromTier <= tier && c.Module is "engrave" or "inlay" && HostIs(c.Host, w.Archetype));
                    ornaments += w.Sides * idiom.Edges.Values.Distinct(StringComparer.Ordinal).Where(details.TrimKits.ContainsKey)
                                                   .Sum(k => details.TrimKits[k].Calls.Count(c => c.FromTier <= tier && c.Module is "engrave" or "inlay"));
                }
            // The ornament term charges every worn asset each engrave or inlay call of every kit its idiom names, ONCE
            // per kit, whatever edge classes the asset actually publishes: an edge it lacks over-counts, and one kit on
            // several of its edges under-counts. With exposure also ignored it is an order-of-magnitude figure, not a
            // bound, and the line says so, so the INK table (N16) is sized on an honestly labelled number.
            lines.Add($"[signature] figure T{tier} ink: fields={fields} ornaments={ornaments} records={fields + ornaments} " +
                      $"(cap inkRegionsPerLook={details.Budgets.InkRegionsPerLook}; exposure ignored, kit ornaments charged once per kit per asset whatever edges it publishes: an estimate, not a bound)");
        }
        return lines;
    }

    /// <summary>
    /// The placed bracket (T3: <c>sil3</c>) and signature (T4: plus <c>sig4</c>) of <paramref name="o"/>'s idiom on
    /// <paramref name="o"/> as worn at <paramref name="tier"/>: the vertex cost per level, the instance count per module
    /// kind, and the instance total (<see cref="SignatureBudget"/> states the counting rule).
    /// </summary>
    public static (int[] Cost, IReadOnlyDictionary<string, int> Kinds, int Instances) Bracket(
        GearLayersConfig cfg, GearDetailsConfig details, OutfitRow o, string? weight, int tier)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(o);
        var cost = new int[3];
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var instances = 0;
        if (tier < 3 || !details.Idioms.TryGetValue(o.Idiom, out var idiom)) return (cost, kinds, 0);
        var worn = WornAt(cfg, details, o, weight, tier);
        int Ord(WornAsset w) => cfg.Strata.GetValueOrDefault(w.Archetype.Stratum)?.Ord ?? -1;
        var outermost = worn.Where(w => GarmentStrata.Contains(w.Archetype.Stratum)).Select(Ord).DefaultIfEmpty(-1).Max();
        foreach (var e in idiom.Sil3.Concat(tier >= 4 ? idiom.Sig4 : []))
        {
            if (e.Call is not { } c || c.FromTier > tier || !details.Modules.TryGetValue(c.Module, out var m)) continue;
            var hosts = worn.Where(w => c.Host is { Kind: "asset" } h
                                        ? ToX(w.Id) == ToX(h.Value)
                                        : GarmentStrata.Contains(w.Archetype.Stratum) && Ord(w) == outermost && Matches(c.Host, w, o, details))
                            .ToList();
            if (hosts.Count == 0) continue;
            // A hem is "the outfit's lowest edge" (spec 3.8.4), not every asset's: a call on edge.hem through a stratum,
            // kind or material is placed once on each lowest edge - the most panels and sides any one matching host
            // hangs (a tasset pair's four panels, a leg pair's two) - never once per matching asset.
            var n = c.At.StartsWith("edge.hem", StringComparison.Ordinal) && c.Host is not { Kind: "asset" }
                ? hosts.Max(w => w.Sides * Anchors(c.At, w, tier, details))
                : hosts.Sum(w => w.Sides * Anchors(c.At, w, tier, details));
            Charge(cost, kinds, c, m, n, details);
            instances += n;
        }
        return (cost, kinds, instances);
    }

    /// <summary>
    /// How many anchors a call's <c>at</c> names on one host side (spec 3.8.4's anchors, counted from data where the data
    /// holds them): a lame stack's lower edges are its lames, by the count law at the tier (<see cref="TierQuality.Count"/>
    /// of its <c>n1</c>); a hang's edges are one per panel (its <c>sides</c>); a <c>.*</c> over a POINT is the sided pair
    /// (cheeks, temples), except a gauntlet's knuckles (<see cref="KnucklesPerHand"/>); an <c>.X</c> inside a ring or
    /// part anchor on an unsided host is both arms or legs (the gambeson's sleeve rings); anything else is one.
    /// </summary>
    public static int Anchors(string at, WornAsset w, int tier, GearDetailsConfig details)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(w);
        int Int(string key, int fallback) => (w.Placement[key] ?? w.Row[key]) is JsonValue v && v.TryGetValue<int>(out var i) ? i : fallback;
        var both = w.Sides == 1 && (at.Contains(".X.", StringComparison.Ordinal) || at.EndsWith(".X", StringComparison.Ordinal)) ? 2 : 1;
        if (at.StartsWith("edge.", StringComparison.Ordinal))
        {
            if (w.Archetype.Kind == "lames" && at.StartsWith("edge.lower", StringComparison.Ordinal))
                return both * TierQuality.Count(Int("n1", 1), tier, details);
            if (w.Archetype.Kind == "hang")
                return both * ((w.Placement["sides"] ?? w.Row["sides"]) is JsonArray panels && panels.Count > 0 ? panels.Count : 1);
            return both;
        }
        if (at.EndsWith(".*", StringComparison.Ordinal))
            return both * (at.StartsWith("point.knuckle", StringComparison.Ordinal) ? KnucklesPerHand : 2);
        return both;
    }

    /// <summary>One worn asset of an outfit at a tier: its id as worn (<c>.X</c> for a pair), its archetype, its row at the
    /// outfit's weight, its placement keys, and its sides (2 for a pair).</summary>
    public sealed record WornAsset(string Id, Archetype Archetype, JsonObject Row, JsonObject Placement, int Sides);

    /// <summary>
    /// The outfit as worn at <paramref name="tier"/>: step 1's entries, then each step up to the tier in order (its
    /// <c>remove</c> first, then its <c>add</c>), then the outfit idiom's own asset entries (<c>sil3</c> from T3,
    /// <c>sig4</c> from T4; one qualified by a <c>slot</c> only on that slot's outfit). Variants are not applied (the
    /// heaviest reading is the base). An archetype not worn at <paramref name="weight"/> is left out; without a weight
    /// the default row is read (<see cref="Archetype.AtDefault"/>).
    /// </summary>
    public static IReadOnlyList<WornAsset> WornAt(GearLayersConfig cfg, GearDetailsConfig details, OutfitRow o, string? weight, int tier)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(o);
        var worn = new List<WornAsset>();
        void Add(string asset, JsonObject placement)
        {
            var a = cfg.Assets.GetValueOrDefault(asset) ?? cfg.Assets.GetValueOrDefault(ToX(asset));
            var row = a is null ? null : weight is not null ? a.AtWeight(weight) : a.AtDefault();
            if (a is null || row is null) return;
            worn.Add(new WornAsset(asset, a, row, placement, asset.EndsWith(".X", StringComparison.Ordinal) ? 2 : 1));
        }
        foreach (var e in o.Wear) Add(e.Asset, e.Placement);
        foreach (var (_, step) in o.Steps.Where(kv => kv.Key <= tier).OrderBy(kv => kv.Key))
        {
            worn.RemoveAll(w => step.Remove.Any(r => ToX(r) == ToX(w.Id)));
            foreach (var e in step.Add) Add(e.Asset, e.Placement);
        }
        if (tier >= 3 && details.Idioms.TryGetValue(o.Idiom, out var idiom))
            foreach (var e in idiom.Sil3.Concat(tier >= 4 ? idiom.Sig4 : []))
                if (e.Asset is { } entry && (entry["slot"]?.GetValue<string>() is not { } slot || slot == o.Slot))
                    Add(entry["asset"]!.GetValue<string>(), entry);
        return worn;
    }

    /// <summary>A worn asset's material: its palette key (an <c>item</c> or <c>family</c> material read as the outfit's
    /// base material, and an <c>item</c> base as iron, the toy figure's stand-in for an item's own metal) and that key's
    /// surface family (<c>byMaterial</c>).</summary>
    private static (string Key, string? Family) MaterialOf(OutfitRow o, JsonObject row, JsonObject placement, GearDetailsConfig details)
    {
        var material = (placement["material"] ?? row["material"])?.GetValue<string>() ?? "family";
        var key = material is "family" or "item" ? o.BaseMaterial is "item" ? "iron" : o.BaseMaterial : material;
        return (key, details.ByMaterial.GetValueOrDefault(key));
    }

    /// <summary>Whether a worn asset is the host a stratum, kind or material names (an asset host is matched by id).</summary>
    private static bool Matches((string Kind, string Value)? host, WornAsset w, OutfitRow o, GearDetailsConfig details)
    {
        if (host is not { Kind: "material" } h) return HostIs(host, w.Archetype);
        var (key, family) = MaterialOf(o, w.Row, w.Placement, details);
        return key == h.Value || family == h.Value;
    }

    /// <summary>Adds <paramref name="n"/> instances of a call (and of its children, one each per instance) to the cost per
    /// level and the count per module kind.</summary>
    private static void Charge(int[] cost, SortedDictionary<string, int> kinds, ModuleCall c, ModuleRow m, int n, GearDetailsConfig details)
    {
        if (n <= 0) return;
        cost[0] += m.Budget.Lod0 * n;
        cost[1] += m.Budget.Lod1 * n;
        cost[2] += m.Budget.Lod2 * n;
        kinds[c.Module] = kinds.GetValueOrDefault(c.Module) + n;
        foreach (var child in c.Children)
            if (details.Modules.TryGetValue(child.Module, out var cm)) Charge(cost, kinds, child, cm, n, details);
    }

    private static string Kinds(IReadOnlyDictionary<string, int> kinds)
        => kinds.Count == 0 ? "-" : string.Join(",", kinds.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}x{kv.Value}"));

    // ---- shared helpers ------------------------------------------------------------------------------------------------

    /// <summary>An archetype's rows with their paths: its default row, then each weight row (laid over it).</summary>
    internal static IEnumerable<(string Where, JsonObject Row)> Rows(Archetype a)
    {
        if (a.ByWeight.Count == 0)
        {
            yield return ("", a.AtDefault());
            yield break;
        }
        foreach (var w in GearLayersConfig.Weights)
            if (a.AtWeight(w) is { } row) yield return ($".byWeight.{w}", row);
    }

    private static IEnumerable<(string Key, double Delta)> Deltas(JsonObject row)
    {
        if (row["delta"] is JsonValue d && d.TryGetValue<double>(out var v)) yield return ("delta", v);
        if (row["deltaKeys"] is JsonObject keys)
            foreach (var (part, list) in keys)
                if (!LookConfigReader.IsProse(part) && list is JsonArray arr)
                    foreach (var k in arr.OfType<JsonArray>())
                        yield return ($"deltaKeys.{part}", k[1]!.GetValue<double>());
    }

    private static IEnumerable<(OutfitRow Outfit, string Path)> AllOutfits(GearLayersConfig cfg)
    {
        foreach (var (slot, rows) in cfg.Outfits.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            foreach (var (id, o) in rows.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                yield return (o, $"{o.SourceFile} outfits.{slot}.{id}");
        foreach (var (_, fit) in cfg.Fit.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            foreach (var (slot, rows) in fit.Outfits.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                foreach (var (id, o) in rows.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    yield return (o, $"{fit.SourceFile} outfits.{slot}.{id}");
    }

    /// <summary>Every wear entry of an outfit (step 1, each step's adds, each variant's adds) with its path.</summary>
    private static IEnumerable<(WearEntry Entry, string Path)> Entries(OutfitRow o, string p)
    {
        for (var i = 0; i < o.Wear.Count; i++) yield return (o.Wear[i], $"{p}.wear[{i}]");
        foreach (var (stepNo, step) in o.Steps.OrderBy(kv => kv.Key))
            for (var i = 0; i < step.Add.Count; i++) yield return (step.Add[i], $"{p}.steps.{stepNo}.add[{i}]");
        foreach (var v in o.Variants)
            for (var i = 0; i < v.Add.Count; i++) yield return (v.Add[i], $"{p}.variants.{v.Id}.add[{i}]");
    }

    /// <summary>The <c>familyFor</c> weight whose list holds <paramref name="outfit"/> for <paramref name="slot"/>, or
    /// null (a race-only outfit, or no gear-looks table).</summary>
    public static string? WeightOf(IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> familyFor,
                                   string slot, string outfit)
        => familyFor.TryGetValue(slot, out var byWeight)
            ? byWeight.Where(kv => kv.Value.Contains(outfit)).Select(kv => kv.Key).OrderBy(w => w, StringComparer.Ordinal).FirstOrDefault()
            : null;

    /// <summary>A removal token (<c>sig4:&lt;module&gt;.&lt;variant&gt;@&lt;host&gt;</c>, or an archetype id): why it names
    /// nothing, or null.</summary>
    private static string? RemovalError(string token, GearLayersConfig cfg, GearDetailsConfig? details)
    {
        if (!token.StartsWith("sig4:", StringComparison.Ordinal) && !token.StartsWith("sil3:", StringComparison.Ordinal))
            return cfg.Assets.ContainsKey(token) || cfg.Assets.ContainsKey(ToX(token)) ? null : $"\"{token}\" is no archetype";
        var body = token[5..];
        var at = body.IndexOf('@');
        var dot = at < 0 ? -1 : body.LastIndexOf('.', at);
        if (at < 0 || dot <= 0) return $"\"{token}\" is not {token[..4]}:<module>.<variant>@<host>";
        var (module, variant, host) = (body[..dot], body[(dot + 1)..at], body[(at + 1)..]);
        if (details is not null && (!details.Modules.TryGetValue(module, out var m) || !m.Variants.ContainsKey(variant)))
            return $"\"{token}\": the library has no {module}.{variant}";
        return cfg.Assets.ContainsKey(host) || cfg.Assets.ContainsKey(ToX(host)) ? null : $"\"{token}\": \"{host}\" is no archetype";
    }

    /// <summary>A people's swap side: why it names nothing in the library, or null.</summary>
    private static string? SwapError(string swap, GearDetailsConfig details)
    {
        if (swap.StartsWith("pattern:", StringComparison.Ordinal))
            return details.Patterns.ContainsKey(swap[8..]) ? null : $"\"{swap}\" is no field pattern";
        var body = swap[7..];
        var dot = body.LastIndexOf('.');
        return dot > 0 && details.Modules.TryGetValue(body[..dot], out var m) && m.Variants.ContainsKey(body[(dot + 1)..])
            ? null : $"\"{swap}\" is no module variant";
    }

    /// <summary>A side-resolved id read as its <c>.X</c> archetype (<c>cop.shoulder.R</c> is <c>cop.shoulder.X</c>).</summary>
    internal static string ToX(string id)
        => id.EndsWith(".R", StringComparison.Ordinal) || id.EndsWith(".L", StringComparison.Ordinal) ? id[..^1] + "X" : id;

    /// <summary>A landmark POINT of spec 3.8.1 (upper case: <c>TOE.X</c>, <c>TOE.X.k</c>, <c>KNEE.X</c>).</summary>
    private static bool IsPoint(string id) => id.Length > 0 && char.IsUpper(id[0]) && id.Split('.')[0].All(c => char.IsUpper(c) || c == '-');

    private static string? Pick(IReadOnlyDictionary<string, string> map, string family, string kind)
        => map.TryGetValue(family, out var f) ? f : map.TryGetValue(kind, out var k) ? k : map.GetValueOrDefault("*");

    private static bool HostIs((string Kind, string Value)? host, Archetype a) => host switch
    {
        null => true,
        { Kind: "asset" } h => h.Value == a.Id,
        { Kind: "stratum" } h => h.Value == a.Stratum,
        { Kind: "kind" } h => h.Value == a.Kind,
        _ => true,
    };

    private static string OwnerFile(TrimKit kit) => kit.Owner == GearGrammar.ModuleOwner.Shared ? GearDetailsConfig.FileName : GearDetailsConfig.ArmorFileName;

    private static double Lo(RegionBound b) => b.Landmark is not null ? double.NegativeInfinity : b.Value;

    private static double Hi(RegionBound b) => b.Landmark is not null ? double.PositiveInfinity : b.Value;

    private static double Mod(double a) => ((a % 360) + 360) % 360;

    private static bool InArc(double a, double a0, double a1)
    {
        if (a1 - a0 >= 360) return true;
        var d = ((a - a0) % 360 + 360) % 360;
        return d > 0 && d < a1 - a0;
    }

    /// <summary>Whether two compiled coverages share interior points (sampled at cell interiors).</summary>
    private static bool Meets(IReadOnlyList<CoverCell> a, IReadOnlyList<CoverCell> b, double stepS, double stepDeg)
        => Samples(a, stepS, stepDeg).Any(x => LayerCoverage.Contains(b, x.Part, x.S, x.Th));

    /// <summary>Whether every interior sample of <paramref name="inner"/> lies inside <paramref name="outer"/>.</summary>
    private static bool Inside(IReadOnlyList<CoverCell> inner, IReadOnlyList<CoverCell> outer, double stepS, double stepDeg)
        => Samples(inner, stepS, stepDeg).All(x => LayerCoverage.Contains(outer, x.Part, x.S, x.Th));

    /// <summary>Interior sample points of cells: half a step in from each edge, every step across (an open blob end is
    /// sampled over the finite part the other cells bound, or a unit band).</summary>
    private static IEnumerable<(string Part, double S, double Th)> Samples(IReadOnlyList<CoverCell> cells, double stepS, double stepDeg)
    {
        foreach (var c in cells)
        {
            var s0 = double.IsFinite(c.S0) ? c.S0 : (double.IsFinite(c.S1) ? c.S1 - 0.2 : -0.2);
            var s1 = double.IsFinite(c.S1) ? c.S1 : s0 + 0.4;
            var ns = Math.Max(1, (int)Math.Ceiling((s1 - s0) / stepS));
            var na = Math.Max(1, (int)Math.Ceiling((c.Th1 - c.Th0) / stepDeg));
            for (var i = 0; i < ns; i++)
                for (var j = 0; j < na; j++)
                    yield return (c.Part, s0 + (i + 0.5) * (s1 - s0) / ns, c.Th0 + (j + 0.5) * (c.Th1 - c.Th0) / na);
        }
    }

    private static string Fmt(FormattableString s) => s.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>JSON equality with numbers compared by VALUE (0.060 and 0.06 are one number), recursively; the file text
    /// a value was written in never decides whether an override repeats its archetype.</summary>
    internal static bool Same(JsonNode? a, JsonNode? b) => (a, b) switch
    {
        (null, null) => true,
        (JsonValue x, JsonValue y) when x.TryGetValue<double>(out var dx) && y.TryGetValue<double>(out var dy) => dx == dy,
        (JsonArray x, JsonArray y) => x.Count == y.Count && x.Zip(y).All(p => Same(p.First, p.Second)),
        (JsonObject x, JsonObject y) => x.Count == y.Count && x.All(kv => y.TryGetPropertyValue(kv.Key, out var v) && Same(kv.Value, v)),
        _ => JsonNode.DeepEquals(a, b),
    };
}

/// <summary>The layered composer (spec 4.8). Declared here; the bodies live in StrataPlacer.cs (AR1b's file; see the
/// header for why).</summary>
public static partial class GearLayers
{
    /// <summary>
    /// Outfit -&gt; its weight (<c>familyFor</c>, D171) -&gt; each archetype at that weight row -&gt; steps 1..step -&gt;
    /// variant -&gt; the race's keep-outs, substitutes and dress (K2, K3) -&gt; each asset's own idiom by tier (D123) -&gt;
    /// tag rows (D125). Pure: equal inputs give an equal outfit, layers in (ord, ply, asset) order. Reads the layered
    /// config from <c>ctx.Layers</c> (a <see cref="GearLayersCatalog"/>) and the library from <c>ctx.Details</c>.
    /// Filled by the layered look functions (AR1b), in the implementing half in StrataPlacer.cs.
    ///
    /// THE CONTRACT SC-A0 FIXED (RA fixes 2, 3, 4, 7, 21):
    /// <list type="bullet">
    /// <item>WEIGHT (fix 7): the <c>familyFor</c> weight whose list holds <paramref name="outfit"/> when it is a family
    /// word of <paramref name="equipSlot"/>; otherwise (a race-only outfit) the weight of the ITEM's own family
    /// (GearLook.MapFamily(item), BEFORE the fit's family map). So a Versyn heavy item the fit draws as <c>mail</c> reads
    /// the medium rows, and a race-only outfit reads its item's weight. A non-family id is looked up in
    /// <c>Fit[race].Outfits[equipSlot]</c> only. Race-only outfit ids may never equal a family word of their slot ("ids
    /// are global", spec 3.8.19.1): AR1a's T44 refuses one at load, so a fit can never shadow a shared outfit by
    /// name.</item>
    /// <item>A MISSING WEIGHT ROW (fix 21): an archetype worn at a weight it has no row for (<see cref="Archetype.AtWeight"/>
    /// null, the spec table's em dash) is one notice and the marked placeholder (D21), never a skipped wear entry; AR1a's
    /// T44 refuses such a wear entry at load.</item>
    /// <item>EVERY <see cref="LayerInstance"/> member is set (they are required): the idiom's edge-kit calls in
    /// <see cref="LayerInstance.EdgeKit"/> and every other call in <see cref="LayerInstance.Details"/>, never one call in
    /// both (fix 2); the cowl's state and group (fix 4a); the hem parts by SC-A0's rule (fix 3); the typed thickness
    /// profile (fix 4b).</item>
    /// </list>
    /// <paramref name="stack"/> is the layer modifier stack's input (W7, VS3a): null (the default, and every
    /// production call today, AR8's cut-over not yet landed) resolves nothing, so every instance's
    /// <see cref="LayerInstance.StackValues"/> is empty and the outfit is byte-equal to before the stack existed
    /// (inert first, mirroring <see cref="Held.HeldGrammar.Compose"/>'s own <c>stack</c> parameter).
    /// </summary>
    public static partial LayeredOutfit Compose(EquipmentItem item, string equipSlot, string outfit, int step, int variant,
                                                string material, string race, LookContext ctx, LayerStack.Input? stack = null);

    /// <summary>
    /// THE ONE BUILDER OF THE WHOLE LOOK (RA fix 6): every slot's outfit (props and holster straps included) -&gt;
    /// <see cref="StrataPlacer.ResolveSlots"/> -&gt; <see cref="StrataPlacer.Hidden"/> -&gt; the present layers in (ord,
    /// ply, asset id) order. Pure. Every reader of the look takes its output; nobody builds a list of their own. AR1b, in
    /// the implementing half in StrataPlacer.cs.
    /// </summary>
    /// <paramref name="details"/> (W7, request AR3-7; optional, default null): when given, every outfit's
    /// <see cref="LayeredOutfit.Pending"/> bracket calls are retried against the WHOLE FIGURE's layers (every other
    /// outfit's included); one that binds elsewhere has its detail added there and its D186 miss notice retracted
    /// from the outfit that named it, silent in every outfit that is not the one wearing the host. Left at its
    /// default, every existing caller is byte-equal to before this row (the miss notices D186 always gave stand
    /// exactly as they did).
    public static partial LayeredLook Resolve(IEnumerable<LayeredOutfit> outfits, GearLayersConfig cfg, GearDetailsConfig? details = null);

    /// <summary>
    /// THE ONE BUILDER OF A WORN PROP OR A HOLSTER STRAP (RA fix 8; D183, D184): <paramref name="archetypeId"/> (a
    /// <c>props</c> mapping's archetype, or <c>holsterWear</c>'s back or hip strap) composed as a layered instance by the
    /// same rules an outfit's wear entry is (its idiom by tier, the race's keep-outs, substitutes and dress, so the
    /// Solteria's tabard keeps her wing-mount keep-out wherever it is worn), with piece id
    /// <c>worn.&lt;role&gt;.&lt;assetId&gt;</c> and equipment slot <c>worn</c>. <paramref name="role"/> is <c>prop</c> or
    /// <c>holster</c>; <paramref name="placement"/> the caller's placement keys (a holster point's), or null. AR1b (the
    /// preset's props, NpcLook) and I0 (the holster straps) call it; neither writes an instance builder of its own. AR1b,
    /// in the implementing half in StrataPlacer.cs.
    /// </summary>
    public static partial LayerInstance ComposeWorn(string archetypeId, string role, string material, int tier, string race,
                                                    JsonObject? placement, LookContext ctx);
}
