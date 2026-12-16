using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

// THE LAYERED ARMOR'S CONFIG (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, sections 3.8.19 and 4.8; D111, D170, D171, D180).
//
// Three kinds of system-config file make one config: gear-layers.json (the strata, the body regions and groups, the
// layer kinds and EVERY shared archetype with its weight rows, D171), the outfit files gear-outfits-<group>.json (one
// per slot group, so four agents author outfits at once without sharing a file) and the people files
// gear-fit-<race>.json (one per people, D180). The two families are GLOBS, never name lists, so a fifth slot group or a
// new people's fit file ships as data (review 2, N12: "this game needs to be able to scale to infinity").
//
// WHO WRITES WHAT. AR0 (this scaffold) froze the records, the closed vocabularies the files are read against, and the
// FILE-LEVEL loader: which files are read, which top-level keys each must carry, the posture when one is missing or
// broken (spec 3.8.19.1's table), the slot-group and race-file rules, and the notices. AR1a fills the ROW readers (every
// key of spec 3.8.19.2's tables; GearLayersLint in GearLayersCatalog.cs holds T44, T48 a, T49's kit half, T54's armor
// rows and T91). The game still draws the revision-3 kit everywhere behind LookContext.GearPath = Legacy (D127, D157):
// the rows only reach a picture when a caller asks for the layered path, so loading them moves no legacy byte.

/// <summary>
/// One stratum row (<c>strata.&lt;word&gt;</c>; spec 3.8.2 and 3.8.19.2). The eight words are closed
/// (<see cref="GearGrammar.Strata"/>; a ninth is an error) and <see cref="Ord"/> is the stack order, inner to outer.
/// </summary>
/// <param name="Word">The stratum word (<c>body</c> ... <c>worn</c>).</param>
/// <param name="Ord">0-7, unique; equal to the word's index in <see cref="GearGrammar.Strata"/>.</param>
/// <param name="Kinds">The layer kinds an asset of this stratum may use (spec 3.8.3).</param>
/// <param name="Delta">The stratum's default delta over what is under it, in plan units. For <c>trim</c> it is the value
/// of the ONE key that owns it (<see cref="DeltaRef"/>), read from the detail library, never copied here: the row reader
/// (AR1a) writes NaN, never 0, and <see cref="GearLayersCatalog.Create"/> resolves it against the library (RA fix 13), so
/// an unresolved reference can never pass for a thin stratum.</param>
/// <param name="DeltaRef">The dotted key that owns <see cref="Delta"/> when the file names one instead of a number
/// (<c>modules.roll.params.worn.proudMin</c>: one key per fact; a worn size block only), else null.</param>
/// <param name="DeltaMax">The largest delta an asset of this stratum may set (defaults to <see cref="Delta"/>; NaN with a
/// <see cref="DeltaRef"/> until the catalog resolves it).</param>
/// <param name="Flex">True: may cross flexion zones (soft, mail, over); false: must stop short (rigid, D114).</param>
/// <param name="Joints">D83's rule: <c>cross</c>, <c>stop</c> or <c>panelSplit</c> (<see cref="GearLayersConfig.JointRules"/>).</param>
/// <param name="Idiom">D123: the idiom that dresses this stratum's assets, keyed by surface family or layer kind, with
/// <c>*</c> the stated default. A file that writes a single idiom id is read as <c>{ "*": id }</c>, so every reader
/// sees one shape (an idiom id is a map with one key).</param>
/// <param name="Surface">The surface family whose ladder gives its assets' field pattern (<c>mail</c>: mail, whatever the
/// metal), or null when the material's <c>byMaterial</c> family decides.</param>
public sealed record StratumRow(string Word, int Ord, IReadOnlyList<string> Kinds, double Delta, string? DeltaRef,
                                double DeltaMax, bool Flex, string Joints, IReadOnlyDictionary<string, string> Idiom,
                                string? Surface);

/// <summary><c>layering.stackCap</c>: the torso and upper-arm stack caps for the envelope (spec 3.8.2).</summary>
public sealed record StackCapRow(double Torso, double UpperArm);

/// <summary><c>layering.noFloat</c>: the conformance numbers of C-1 to C-6 (spec 3.8.5, T45): the seal gap at rest and in
/// gait, the share of a footprint that must touch, the relief seat, a hang's tuck, inner gap and sealed top, and how deep
/// a free child roots in its host.</summary>
public sealed record NoFloatRow(double Rest, double Gait, double Contact, double Relief, double HangTuck, double HangInner,
                                double HangSealTop, double ChildRoot);

/// <summary><c>layering.sector</c>: the subtract fans (at most <see cref="MaxDeg"/> apart, one fan per
/// <see cref="SpanStep"/> of s) and the theta keys' step (D174: <see cref="ThetaStepDeg"/>, 36 keys at 10 degrees).</summary>
public sealed record SectorRow(double MaxDeg, double SpanStep, double ThetaStepDeg);

/// <summary><c>layering.hideGrow</c>: D116's growth of a piece's coverage before the derived-visibility test.</summary>
public sealed record HideGrowRow(double S, double ThetaDeg);

/// <summary>
/// <c>layering.interAo</c> (D130; RA's answer to AR0 Q11, by D53 "every number in config"): the inter-layer contact AO's
/// taps along each vertex normal, from <see cref="Near"/> to <see cref="Far"/> plan units into the occluding piece's
/// field. A config edit moves the people cache key (peopleConfigHash, F2f), so no stale pair is read;
/// InterLayerAo.InterAoVersion stays for RULE changes. A spec erratum: 3.8.19.2's layering table gains this key.
/// </summary>
public sealed record InterAoRow(int Taps, double Near, double Far);

/// <summary>
/// <c>layering</c> (spec 3.8.19.2): the layered build's own numbers. Every key has a stated default
/// (<see cref="Defaults"/>, the spec's Default column), so a file that omits one reads the default. The builder reads
/// these numbers and the tests type the same numbers (spec 3.8.19.1), so an edit that breaks a rule fails its test
/// instead of moving it.
/// </summary>
public sealed record LayeringRow(double DeltaMin, double MaskKappa, StackCapRow StackCap, NoFloatRow NoFloat, SectorRow Sector,
                                 HideGrowRow HideGrow, double OneOffCap, InterAoRow InterAo)
{
    /// <summary>The spec's Default column, exactly: deltaMin 0.008 (D117), maskKappa 0.5, stackCap 0.050 / 0.060,
    /// noFloat 0.006, 0.012, 0.70, 0.002, 0.010, 0.004, 0.03, 0.25, sector 20 / 0.10 / 10, hideGrow 0.010 / 3,
    /// oneOffCap 0.10 (D171); and D130's interAo 4 taps from 0.004 to 0.030 (added at SC-A0, RA Q11).</summary>
    public static readonly LayeringRow Defaults = new(
        DeltaMin: 0.008, MaskKappa: 0.5, StackCap: new StackCapRow(0.050, 0.060),
        NoFloat: new NoFloatRow(0.006, 0.012, 0.70, 0.002, 0.010, 0.004, 0.03, 0.25),
        Sector: new SectorRow(20, 0.10, 10), HideGrow: new HideGrowRow(0.010, 3), OneOffCap: 0.10,
        InterAo: new InterAoRow(4, 0.004, 0.030));

    /// <summary>
    /// <c>layering.gapSurface</c> (row W3, request AR2a-1; D175): the surface word a narrow cut paints where a level does
    /// not cut it (LayerBuilder.GapPaint), a row of material-palette.json <c>surfaceRoles</c> checked at load. The shipped
    /// word is <c>suit</c>, the base suit's colour role (<c>base</c>, the near-black cloth), so an armhole too narrow to
    /// cut at LOD1 reads as the suit beneath it instead of the miss magenta (PROPOSAL 3.2 step 2: "a cut too narrow to
    /// mesh shows the suit"). An init member beside the positional record, so every reader written before W3 is
    /// unchanged; a file that omits the key reads this default, which is the shipped word.
    /// </summary>
    public string GapSurface { get; init; } = "suit";

    /// <summary>
    /// <c>layering.armSplayCeilingDeg</c> (row FX-6; NOTES N-S2-61, the owner's "outline can be bulkier... be tasteful"):
    /// the most a chest's computed rest splay may ever reach, so clearing a bulkier heavy outline never poses the arms
    /// like an A-pose. <see cref="GearLook"/>'s computed splay (<c>weight splay, or the angle that clears the outfit's
    /// widest hanging piece plus <see cref="ArmSplayClearMarginDeg"/>, whichever is larger</c>) is capped here; where the
    /// clearing angle itself is over the ceiling, the arms stand at the ceiling and a notice names the outfit that still
    /// may cross (G4: a residual is said, never silently hidden). An init member beside the positional record, so a file
    /// without the key reads the plan's own ceiling (16 degrees, PROPOSAL rev 2 3.3's own number for "never an A-pose").
    /// </summary>
    public double ArmSplayCeilingDeg { get; init; } = 16.0;

    /// <summary>
    /// <c>layering.armSplayClearMarginDeg</c> (row FX-6): the computed splay's margin over the bare clearing angle, so the
    /// hand stands a little past the hanging piece's own edge, never flush against it. An init member; a file without the
    /// key reads 1 degree.
    /// </summary>
    public double ArmSplayClearMarginDeg { get; init; } = 1.0;

    /// <summary>
    /// <c>layering.tierAreaCap</c> (row FX-6; NOTES N-S2-61, audit S1-017): the T4-over-T1 silhouette area ratio a
    /// template may stand at, by WEIGHT word (<c>*</c> the stated default, the other weights' own bound when named). The
    /// owner's ruling keeps light and padded thin (the plan's own 1.03, "tier is quality, never bulk"), and lets a heavy
    /// template carry a fuller, tasteful outline (1.20, "the outline can be bulkier... be tasteful about it"): tier still
    /// never acts through a BIGGER base colour or a cruder shape, only through finish and, for heavy alone, a wider stand-off.
    /// Read by <c>people_sheet.py</c>'s T4/T1 silhouette check (made per weight, row FX-6) and reported there; no C# gate
    /// reads it yet (row W12 owns the shipped-content area test). An init member; a file without the key reads
    /// <c>{ "*": 1.03 }</c>, every weight at the plan's original bound.
    /// </summary>
    public IReadOnlyDictionary<string, double> TierAreaCap { get; init; } = DefaultTierAreaCap;

    private static readonly IReadOnlyDictionary<string, double> DefaultTierAreaCap =
        new Dictionary<string, double>(StringComparer.Ordinal) { ["*"] = 1.03 };

    /// <summary>The bound <see cref="TierAreaCap"/> states for a weight word: that word's own entry, else <c>*</c>,
    /// else the plan's 1.03 (a map with neither key, which <see cref="Defaults"/> never leaves true).</summary>
    public double TierAreaCapFor(string weight)
        => TierAreaCap.TryGetValue(weight, out var v) ? v : TierAreaCap.TryGetValue("*", out var star) ? star : 1.03;

    /// <summary>
    /// S2.FX-6-fix (RelativeBulkTests.TheRewriteResolvesToItsPlanUnitOriginal/APlanUnitFileIgnoresTheStep, a REAL
    /// regression this row's own first pass exposed, not a test or fixture bug): a record's compiler-synthesized
    /// equality compares <see cref="TierAreaCap"/> (an <c>IReadOnlyDictionary</c>) with the DEFAULT comparer, which has
    /// no value semantics for a dictionary and falls back to reference equality. Before any file carried an explicit
    /// <c>tierAreaCap</c> key, every <see cref="LayeringRow"/> shared the SAME <see cref="DefaultTierAreaCap"/> object
    /// (so two configs were trivially reference-equal here); the instant two files each carry their OWN parsed
    /// dictionary with IDENTICAL content, the synthesized equality reads them as different objects and says unequal,
    /// even though every key and value matches. This overrides the synthesized <c>Equals</c>/<c>GetHashCode</c> pair
    /// (the documented way to customize a record's equality: same signature, same meaning for every other field) so
    /// <see cref="TierAreaCap"/> compares by CONTENT (key and value, independent of insertion order) like every other
    /// field already does; nothing else about this record's equality changes.
    /// </summary>
    public bool Equals(LayeringRow? other)
        => other is not null && DeltaMin.Equals(other.DeltaMin) && MaskKappa.Equals(other.MaskKappa)
           && StackCap.Equals(other.StackCap) && NoFloat.Equals(other.NoFloat) && Sector.Equals(other.Sector)
           && HideGrow.Equals(other.HideGrow) && OneOffCap.Equals(other.OneOffCap) && InterAo.Equals(other.InterAo)
           && GapSurface == other.GapSurface && ArmSplayCeilingDeg.Equals(other.ArmSplayCeilingDeg)
           && ArmSplayClearMarginDeg.Equals(other.ArmSplayClearMarginDeg) && TierAreaCapEquals(TierAreaCap, other.TierAreaCap);

    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(DeltaMin); hc.Add(MaskKappa); hc.Add(StackCap); hc.Add(NoFloat); hc.Add(Sector); hc.Add(HideGrow);
        hc.Add(OneOffCap); hc.Add(InterAo); hc.Add(GapSurface); hc.Add(ArmSplayCeilingDeg);
        hc.Add(ArmSplayClearMarginDeg); hc.Add(TierAreaCap.Count);
        return hc.ToHashCode();
    }

    private static bool TierAreaCapEquals(IReadOnlyDictionary<string, double> a, IReadOnlyDictionary<string, double> b)
        => a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v.Equals(kv.Value));
}

/// <summary>
/// One end of a region's span. A part region's span is canonical bone s (a number); a blob region's is a height y on the
/// blob, which may be a landmark word instead of a number (<c>apex</c>, <c>bottom</c>): the word is kept, and the number
/// is 0, never a sentinel a comparison could mistake for a height.
/// </summary>
public readonly record struct RegionBound(double Value, string? Landmark);

/// <summary>A companion shelled with a region (<c>regions.&lt;id&gt;.with</c>; D110): the deltoid cap with the shoulder,
/// a span and arc of another part or blob.</summary>
public sealed record RegionCompanion(string Host, bool Blob, (double S0, double S1)? Span, (double Th0, double Th1)? Arc);

/// <summary>
/// One body region (spec 3.8.1; <c>regions.&lt;id&gt;</c>): a patch (part, bone s, theta) or (blob, y, phi) authored on the
/// CANONICAL body (D100) and carried to every body by the canonical maps. A <c>.X</c> region is authored right and
/// mirrored: the loaded table holds both <c>.R</c> and <c>.L</c> rows, so every reader asks for a real side.
/// </summary>
/// <param name="Id">The side-resolved id (<c>axilla.R</c>, <c>chest</c>).</param>
/// <param name="Host">The base part or blob id, side-resolved (<c>arm.R</c>, <c>head</c>).</param>
/// <param name="Blob">True for a blob region (y and phi), false for a part region (s and theta).</param>
/// <param name="Lo">The span's lower end (s, or y).</param>
/// <param name="Hi">The span's upper end.</param>
/// <param name="Arc">The arc in degrees (theta round the bone, or phi round the blob), or null for <c>"all"</c>. Spans past
/// 360 are allowed (<c>[225, 405]</c>); theta0 &gt; theta1 is an error.</param>
/// <param name="Rides">The joint a rigid patch on this region rides, or null.</param>
/// <param name="Flex">A flexion zone (D114): rigid coverage stops short of it.</param>
/// <param name="Opening">Headgear cuts it (the face).</param>
/// <param name="With">Companions shelled with it.</param>
public sealed record RegionRow(string Id, string Host, bool Blob, RegionBound Lo, RegionBound Hi, (double A0, double A1)? Arc,
                               string? Rides, bool Flex, bool Opening, IReadOnlyList<RegionCompanion> With);

/// <summary>
/// D171: one archetype, shared by every outfit that wears it (spec 4.8's positional record, unchanged). Its geometry is
/// one row (<see cref="Geometry"/>), or one row per weight (<see cref="ByWeight"/>: <c>robes</c>, <c>light</c>,
/// <c>medium</c>, <c>heavy</c>; an absent weight is an archetype that weight never wears, the spec table's em dash).
/// </summary>
/// <param name="Id">Global across every gear file (an id defined twice is an error, spec 3.8.19.1).</param>
/// <param name="Kind">A layer kind (<see cref="GearGrammar.LayerKinds"/>).</param>
/// <param name="Stratum">A stratum word whose <see cref="StratumRow.Kinds"/> admits <paramref name="Kind"/>.</param>
/// <param name="Ply">Its default ply inside the stratum (D170).</param>
/// <param name="Idiom">Its own idiom, or null for the stratum's map (the common case, D123).</param>
/// <param name="Cover">Its default coverage selectors (spec 3.8.1). Empty for a state-keyed cover: see
/// <see cref="CoverByState"/>.</param>
/// <param name="Geometry">Every other key of the row as written (placement defaults such as <c>region</c>, <c>span</c>,
/// <c>hanger</c>, <c>sides</c>; geometry such as <c>delta</c>, <c>deltaKeys</c>, <c>relief</c>, <c>shape</c>,
/// <c>crown</c>, <c>n1</c>, <c>flare</c>, <c>size</c>; and <c>material</c>, <c>surface</c>, <c>slot</c>,
/// <c>firstPerson</c>, <c>pattern</c>, <c>group</c>, <c>state</c>, <c>raise</c>, <c>cut</c>, <c>parts</c>,
/// <c>children</c>). WHY UNTYPED: the kinds read different keys, and a new kind's key must not need a new record; the
/// row readers (AR1a) and the builders (AR2a) read it through the kind, and T91 resolves every value.</param>
/// <param name="ByWeight">One set of the keys above per weight, laid over <paramref name="Geometry"/> at that weight.</param>
public sealed record Archetype(string Id, string Kind, string Stratum, int Ply, string? Idiom,
                               IReadOnlyList<string> Cover, JsonObject Geometry, IReadOnlyDictionary<string, JsonObject> ByWeight)
{
    /// <summary>A state-keyed default coverage (<c>over.cowl</c>: <c>{ "up": [...], "down": [...] }</c>), or empty for an
    /// archetype with one coverage. An init-only addition beside spec 4.8's positional record, because the printed
    /// record has one coverage list and the cowl has two (spec 3.8.19.2, review RV4R-8).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> CoverByState { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>
    /// The archetype's row at <paramref name="weight"/>: the <see cref="ByWeight"/> row's keys laid over
    /// <see cref="Geometry"/>, its <c>cover</c> replacing the default coverage and a <c>coverAdd</c> adding to it; null
    /// when the archetype has weight rows and none for this weight (it is not worn at that weight). AR1a fills it with
    /// the row readers, because the overlay is a reading of the keys (spec 3.8.19.2: "each a set of the keys above").
    /// </summary>
    /// <remarks>
    /// THE OVERLAY (AR1a), one rule for every key so no key is special-cased twice: a fresh copy of
    /// <see cref="Geometry"/>, then every key of the weight row replaces the same key (a whole value, never a merge
    /// inside it: a weight row's <c>flare</c> map is that weight's whole flare). <c>cover</c> is written into the result
    /// as the resolved coverage: the row's own <c>cover</c> when it has one, else <see cref="Cover"/> (or the
    /// state-keyed <see cref="CoverByState"/> as an object), with the row's <c>coverAdd</c> selectors appended after it,
    /// so a heavy boot's shaft (<c>coverAdd part:leg.X:0.74-0.90</c>) is the default foot and ankle plus the shaft. The
    /// result never carries <c>coverAdd</c>: one coverage list, so a reader can never apply the addition twice. An
    /// archetype with no weight rows answers its one row at every weight (it is worn the same by all of them). A fresh
    /// object each call, so a caller that edits it (an outfit's placement keys) never edits the shared archetype.
    /// </remarks>
    public JsonObject? AtWeight(string weight)
    {
        ArgumentNullException.ThrowIfNull(weight);
        JsonObject? row = null;
        if (ByWeight.Count > 0 && !ByWeight.TryGetValue(weight, out row)) return null;
        return Overlay(row);
    }

    /// <summary>
    /// The archetype's DEFAULT row: <see cref="Geometry"/> with its resolved coverage and no weight row laid over it, in
    /// the shape <see cref="AtWeight"/> answers. For a reader that has no weight to ask for (a race-only outfit, which
    /// no <c>familyFor</c> list holds, or a lint run without gear-looks.json): comparing such an outfit against
    /// whichever weight row happens to come first in the file (robes, say) would judge it against a weight it was
    /// never worn at, so the default row - the keys every weight shares - is the one honest answer.
    /// </summary>
    public JsonObject AtDefault() => Overlay(null);

    private JsonObject Overlay(JsonObject? row)
    {
        var o = (JsonObject)Geometry.DeepClone();
        JsonNode? cover = CoverByState.Count > 0
            ? new JsonObject(CoverByState.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)new JsonArray(kv.Value.Select(c => (JsonNode?)c).ToArray()))))
            : new JsonArray(Cover.Select(c => (JsonNode?)c).ToArray());
        if (row is not null)
        {
            foreach (var (key, value) in row)
            {
                if (key is "cover" or "coverAdd" || LookConfigReader.IsProse(key)) continue;
                o[key] = value?.DeepClone();
            }
            if (row["cover"] is { } own) cover = own.DeepClone();
            if (row["coverAdd"] is JsonArray add)
            {
                // The reader refuses a coverAdd on a state-keyed cover (which state would it add to?), so a list is
                // the only cover an addition can meet here; a record built around the reader is a caller's bug, and
                // it throws rather than drop the addition without a word.
                if (cover is not JsonArray list)
                    throw new InvalidOperationException($"{Id}: a weight row's coverAdd meets a state-keyed cover (refused at load)");
                foreach (var sel in add) list.Add(sel?.DeepClone());
            }
        }
        o["cover"] = cover;
        return o;
    }
}

/// <summary>
/// One wear entry of an outfit (<c>wear</c>, a step's <c>add</c>, a variant's <c>add</c>): the archetype it wears, its
/// placement keys (free; <see cref="GearLayersConfig.PlacementKeys"/>) and its geometry overrides
/// (<see cref="GearLayersConfig.GeometryKeys"/>), which count against <c>layering.oneOffCap</c> and are listed in the
/// outfit's sentence (D171, T44). Kept apart at load so the count can never miss one.
/// </summary>
public sealed record WearEntry(string Asset, JsonObject Placement, JsonObject Overrides);

/// <summary>One step of an outfit (<c>steps."2"</c>-<c>"4"</c>; cumulative, as revision 3's steps are): the entries it
/// adds, the assets it removes, and the placement or override keys it sets on worn assets (<c>coverAdd</c> among
/// them).</summary>
public sealed record OutfitStep(IReadOnlyList<WearEntry> Add, IReadOnlyList<string> Remove,
                                IReadOnlyDictionary<string, JsonObject> Set);

/// <summary>One variant of an outfit (<c>variants[i]</c>): its id, the first step it applies at, and its adds, removes
/// and sets; a <c>remove</c> may name a resolved idiom call (<c>sig4:&lt;module&gt;.&lt;variant&gt;@&lt;host&gt;</c>).</summary>
public sealed record OutfitVariant(string Id, int MinStep, IReadOnlyList<WearEntry> Add, IReadOnlyList<string> Remove,
                                   IReadOnlyDictionary<string, JsonObject> Set);

/// <summary>
/// One outfit (<c>outfits.&lt;slot&gt;.&lt;id&gt;</c> in a <c>gear-outfits-*.json</c> file, or in a people's fit file for a
/// race-only outfit). It names WHAT covers WHAT; the archetypes own the geometry, the idioms own every edge and module,
/// material owns colour (spec 3.8.9). It carries no weight (it is <c>familyFor</c>'s, D171) and no signature (the
/// idiom's resolved <c>sig4</c> is the signature).
/// </summary>
/// <param name="Slot">An armor equipment slot (<see cref="GearLook.ArmorSlots"/>).</param>
/// <param name="Id">A family word of gear-looks.json <c>familyFor</c>, or a race-only outfit's id.</param>
/// <param name="BaseMaterial">A palette key, or <c>item</c> (the item's own material).</param>
/// <param name="ArmSplayDeg">The chest outfit's arm splay (chest only; null elsewhere).</param>
/// <param name="Idiom">The idiom that dresses the outfit's OUTERMOST stratum (spec 3.8.10).</param>
/// <param name="Races">The races a race-only outfit is for, or null for every race.</param>
/// <param name="Wear">Its step-1 wear entries, in file order.</param>
/// <param name="Steps">Steps 2-4, keyed by step number.</param>
/// <param name="Variants">Its variants, in file order.</param>
/// <param name="IdiomOverrides"><c>{ edgeClass: { tier: kitId } }</c>, counted against the one-off cap.</param>
/// <param name="SourceFile">The file it was read from (a slot outfitted in two files names both).</param>
public sealed record OutfitRow(string Slot, string Id, string BaseMaterial, double? ArmSplayDeg, string Idiom,
                               IReadOnlyList<string>? Races, IReadOnlyList<WearEntry> Wear, IReadOnlyDictionary<int, OutfitStep> Steps,
                               IReadOnlyList<OutfitVariant> Variants,
                               IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> IdiomOverrides, string SourceFile);

/// <summary>K3 (spec 3.8.16): a people forbids (<see cref="To"/> null) or substitutes a STRATUM over some coverage, never
/// a piece; the substitute carries the idiom it replaces. <see cref="Place"/> is the substitute's placement keys.</summary>
public sealed record StratumSubstitute(string Stratum, IReadOnlyList<string> At, string? To, JsonObject? Place);

/// <summary>K2 (spec 3.8.16): a keep-out a people's anatomy declares: what (<c>part:</c>, <c>group:</c> or <c>piece:</c>,
/// as humanoid-kit.json names them), its pad, its mode (<see cref="GearLayersConfig.KeepOutModes"/>), the strata it
/// applies to (null: all) and, for <c>yield</c>, how far children turn (out, back) in degrees.</summary>
public sealed record FitKeepOut(string Of, double Pad, string Mode, IReadOnlyList<string>? Strata, (double Out, double Back)? YieldDeg);

/// <summary>K3 and K7 (D186): the calls that stand in on a substitute or under a keep-out for one idiom's bracket and
/// signature, each an idiom entry (a module call or an asset entry), so the read ladder holds on every people.</summary>
public sealed record IdiomDress(IReadOnlyList<IdiomEntry> Sil3, IReadOnlyList<IdiomEntry> Sig4);

/// <summary>
/// One people's fit (<c>gear-fit-&lt;race&gt;.json</c>; spec 3.8.16 and 3.8.19.2; D124, D180): what that people wears, by
/// RULES (keep-outs, stratum substitutes and their dressing, pattern and module swaps), never by a piece map; plus
/// revision 3's family map, as-built props, hide rules and holsters, moved unchanged, and the people's race-only outfits.
/// Planoman has no file.
/// </summary>
/// <param name="Race">A race key of humanoid-kit.json, equal to the file name's &lt;race&gt;.</param>
/// <param name="Family">Revision 3's family map, typed as revision 3 types it (<see cref="KitRaceFit.Family"/>:
/// <c>"&lt;slot&gt;.&lt;family&gt;"</c> both sides), so AR6 moves the block unchanged and one reader checks it (RA fix
/// 9; NOTE FOR AR1a: reuse KitCatalog's grammar checks for Family, AsBuilt and Holster, never a second reader).</param>
/// <param name="Substitute">K3's stratum rules, in file order.</param>
/// <param name="Reseat">Where a hang whose hanger was substituted hangs instead (<c>trim.harness:edge.hips</c>), or null.</param>
/// <param name="Dress">Per idiom, the stand-in calls (K3, K7).</param>
/// <param name="KeepOuts">K2's keep-outs, in file order; they resolve before the substitutes.</param>
/// <param name="FootCover"><c>whole</c> or <c>perToe</c> (<see cref="GearLayersConfig.FootCovers"/>).</param>
/// <param name="Hide">The people's semantic hide rules.</param>
/// <param name="AsBuilt">Revision 3's <c>asBuilt</c>: an ARRAY of worn-prop ids (<see cref="KitRaceFit.AsBuilt"/>); typed
/// as an object it would throw on the moved block and the whole fit file would become a warning, that people silently
/// drawing revision 3 (RA fix 9).</param>
/// <param name="Holster">Revision 3's <c>holster</c>, a string map (<see cref="KitRaceFit.Holster"/>).</param>
/// <param name="Details">The people's swaps, <c>pattern:&lt;id&gt;</c> or <c>module:&lt;id&gt;.&lt;variant&gt;</c> to
/// another, applied after the tier rung.</param>
/// <param name="Outfits">The people's race-only outfits, by slot then id.</param>
/// <param name="SourceFile">The file it was read from.</param>
public sealed record RaceLayerFit(string Race, IReadOnlyDictionary<string, string> Family, IReadOnlyList<StratumSubstitute> Substitute,
                                  string? Reseat, IReadOnlyDictionary<string, IdiomDress> Dress, IReadOnlyList<FitKeepOut> KeepOuts,
                                  string FootCover, IReadOnlyList<KitHideRule> Hide, IReadOnlyList<string> AsBuilt,
                                  IReadOnlyDictionary<string, string> Holster,
                                  IReadOnlyDictionary<string, string> Details,
                                  IReadOnlyDictionary<string, IReadOnlyDictionary<string, OutfitRow>> Outfits, string SourceFile);

/// <summary>A look's vertex shares, one list per level (spec 13.1): shells, relief and SIL.</summary>
public sealed record LookShare(IReadOnlyList<int> Shells, IReadOnlyList<int> Relief, IReadOnlyList<int> Sil);

/// <summary>
/// <c>budgets</c> (spec 3.8.19.2, 13.1): the look's shares at LOD0-LOD2 (<see cref="LookShare"/>), and at LOD-H
/// (<see cref="LookShareH"/>).
///
/// <c>budgets.lookShareH</c> IS NOT WRITTEN (RA fix 19; RV4R2-41). The LOD-H gates are typed by AR2b's LodHBudgetTests
/// from JF's <c>scratchpad/w19/budgets.json</c>, and AR2b owns no JSON, so a key written here would be a second home for
/// those numbers that nobody updates (the printed [28000, 8000, 4000] placeholder would load into a record and gate
/// nothing honestly). So the row reader (AR1a) reads an absent key as null, and a PRESENT <c>lookShareH</c> is one notice
/// ("not written: the LOD-H gates live in LodHBudgetTests") and is ignored. A spec erratum: 3.8.19.2's lookShareH row
/// and its JSON go.
/// </summary>
public sealed record LayerBudgets(LookShare LookShare, LookShare? LookShareH)
{
    /// <summary>The spec's Default column: shells [9500, 3000, 1150], relief [3000, 500, 0], sil [1500, 500, 250];
    /// LOD-H null (never written, RA fix 19).</summary>
    public static readonly LayerBudgets Defaults = new(
        new LookShare([9500, 3000, 1150], [3000, 500, 0], [1500, 500, 250]), null);
}

/// <summary>
/// <c>bulk</c> (row W6, relative bulk; PROPOSAL rev 2 3.3 and 3.10, VAS 2.1 "thickness is relative and thin"): the unit
/// every thickness literal of gear-layers.json is written in, and what the load resolved. A literal written <c>&lt;f&gt;r</c>
/// is f times its host's radius (<see cref="HostRadius"/>): an archetype value's host is the archetype's own <c>host</c>
/// (a <c>deltaKeys</c> or <c>relief</c> map's, its part key), a stratum, layering or kind row's the <see cref="Reference"/>.
/// The reader resolves each to plan units once, <c>round(f x radius x step, 6)</c>, so every builder and every lint reads
/// plan units exactly as before and a value-preserving rewrite moves no byte.
///
/// WHY ONE STEP AND NOT A NUMBER PER ROW. The owner's "everything should be more thin" is ONE knob (PROPOSAL 3.3: "one
/// armor-domain row scales the whole catalog"): visual-modifiers-armor.json's <c>armor.thin</c>, which selects every armor
/// purpose with one <c>mul</c>. <see cref="Step"/> is that row's value, handed to <see cref="GearLayersConfig.Load(string?, double)"/>
/// by whoever folds the stack (W7's LayerStack on the game path); 1 when nothing passes it. Every relative literal is a
/// step, so the one row multiplies every one of them, the step floor (<c>layering.deltaMin</c>) and the strata's ranges
/// with them, and an outfit's steps halve together instead of meeting an absolute floor half-way.
///
/// WHAT STAYS PLAN UNITS. Gate and sampler numbers (<c>layering.stackCap</c>, <c>noFloat</c>, <c>sector</c>,
/// <c>hideGrow</c>, <c>interAo</c>: what a layer is judged against, never what it is built at), extents (a hang's
/// <c>top</c>, <c>length</c>, <c>width</c>, a band's <c>w</c>, a drape's <c>width</c> and <c>ends</c>), and a free child's
/// <c>parts</c> and module <c>params</c>, which take the race's gearScale (D100 rule 4, K5). A plain number in a thickness
/// key is read as written (plan units), so a fixture or a probe may still set one; <see cref="Absolute"/> lists each such
/// literal for <see cref="GearLayersLint.AbsoluteBulk"/>, which holds the shipped file to none.
/// </summary>
/// <param name="Unit">The unit word, <c>hostRadius</c> (the one unit; another word is a load error).</param>
/// <param name="Reference">The host word of the strata, layering and kind rows (<c>torso</c>: the plan's own reference,
/// "% of torso r").</param>
/// <param name="HostRadius">Each host word's radius in plan units: Planoman's base body measured (a loft part's widest
/// section's smaller radius, a blob's smallest radius; RelativeBulkTests pins the table to humanoid-kit.json).</param>
/// <param name="Step">The one armor-domain row's multiplier this load applied (1 unless a caller passed one).</param>
/// <param name="Relative">How many relative literals the load resolved, in every file.</param>
/// <param name="Absolute">The path of every plain number left in a thickness key, in file order (0 is unit-free and never
/// listed).</param>
/// <param name="Hosts">Each archetype's host word, by archetype id (an archetype with no thickness key may name none).</param>
public sealed record BulkRow(string Unit, string Reference, IReadOnlyDictionary<string, double> HostRadius, double Step, int Relative,
                             IReadOnlyList<string> Absolute, IReadOnlyDictionary<string, string> Hosts);

/// <summary><c>holsterWear</c> (D184): the strap archetype a look wears for each holster point it uses.</summary>
public sealed record HolsterWearRow(string Back, string Hip)
{
    /// <summary>The spec's Default column: <c>trim.baldric</c> at the back, <c>trim.frog</c> at the hip.</summary>
    public static readonly HolsterWearRow Defaults = new("trim.baldric", "trim.frog");
}

/// <summary>
/// The layered armor's config (spec 4.8): gear-layers.json, every gear-outfits-*.json and every gear-fit-*.json, read
/// strictly (spec 3.8.19.1). Pure data, built once per content root and never mutated. The engine-free Foundation reads
/// it only through <see cref="IGearLayers"/> (on <see cref="GearLayersCatalog"/>), so no Foundation file names it (D154).
/// </summary>
public sealed class GearLayersConfig
{
    // ---- the files (one home for every name the loaders, the content-tree gate, the cache key and T89 read) --------

    /// <summary>The layer table: strata, regions, groups, kinds, every archetype, hide rules, budgets, props, holsters.</summary>
    public const string LayersFile = "gear-layers.json";

    /// <summary>The outfit files' glob (one file per slot group, D180). A glob, never a name list (review 2, N12).</summary>
    public const string OutfitsGlob = "gear-outfits-*.json";

    /// <summary>The people files' glob (one file per people, D180).</summary>
    public const string FitGlob = "gear-fit-*.json";

    /// <summary>The prefixes of the two families: the &lt;group&gt; or &lt;race&gt; word is the file name between the
    /// prefix and <c>.json</c>.</summary>
    public const string OutfitsPrefix = "gear-outfits-";
    public const string FitPrefix = "gear-fit-";

    /// <summary>
    /// The four slot groups and the slots each outfits (spec 3.8.19.2: chest: chestplate; head: helmet; hands: gauntlets;
    /// legs: leggings and boots). A file of a known group may outfit only its own slots; a file of another group word may
    /// outfit any armor slot no other file outfits (the family is open: N12), and a slot outfitted in two files is an
    /// error either way.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> SlotGroups =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["chest"] = ["chestplate"],
            ["head"] = ["helmet"],
            ["hands"] = ["gauntlets"],
            ["legs"] = ["leggings", "boots"],
        };

    // ---- the closed vocabularies the files are read against (the spec's tables; AR1a's lints read these) ------------

    /// <summary>The top-level keys of gear-layers.json, all required (spec 3.8.19.2), in the spec's order.</summary>
    public static readonly IReadOnlyList<string> LayersKeys =
        ["strata", "layering", "regions", "groups", "kinds", "assets", "hide", "budgets", "props", "holsterWear"];

    /// <summary>The top-level keys of gear-layers.json read when present (row W6): <c>bulk</c>, the unit of its thickness
    /// literals (<see cref="BulkRow"/>). Absent, every literal is plan units, as a frozen fixture copy writes them.</summary>
    public static readonly IReadOnlyList<string> OptionalLayersKeys = [BulkUnits.Key];

    /// <summary>The top-level keys of an outfit file (besides <c>metadata</c>): <c>outfits</c> only. An <c>assets</c>
    /// block there is an error (every archetype lives in gear-layers.json, D171).</summary>
    public static readonly IReadOnlyList<string> OutfitsKeys = ["outfits"];

    /// <summary>The top-level keys of a fit file (besides <c>metadata</c>), all required.</summary>
    public static readonly IReadOnlyList<string> FitKeys = ["race", "fit", "details", "outfits"];

    /// <summary>D171's placement keys: free in a wear entry, never counted.</summary>
    public static readonly IReadOnlyList<string> PlacementKeys =
        ["cover", "coverAdd", "region", "span", "hanger", "sides", "top", "length", "width", "split", "s", "part", "w",
         "seats", "material", "ply", "state"];

    /// <summary>D171's geometry keys: set in an outfit they are overrides, counted against <c>layering.oneOffCap</c> with
    /// <c>idiomOverrides</c> and listed in the outfit's sentence (T44). Row W6: an override's thickness keys
    /// (<see cref="BulkUnits.RowKeys"/>) are RELATIVE ROWS of the archetype they override, written as fractions of that
    /// archetype's own host radius and resolved through it (<see cref="BulkUnits.ResolveOverrides"/>), so the one armor
    /// row thins an override with everything else; a plan number there is <see cref="GearLayersLint.AbsoluteBulk"/>'s
    /// line.</summary>
    public static readonly IReadOnlyList<string> GeometryKeys =
        ["delta", "deltaKeys", "relief", "shape", "crown", "thick", "flare", "standoff", "n1", "size", "raise", "d"];

    /// <summary>The weight rows an archetype may carry (<c>byWeight</c>), which are gear-looks.json <c>familyFor</c>'s
    /// weight words. F9: the live lint reads this vocabulary from the tag library's <c>armor_type</c> category
    /// instead (<see cref="GearLayersFileReader"/>'s <c>_weightWords</c>, built in <see cref="Load(string?,double)"/>),
    /// so a weight word the library adds becomes a worn weight with no code change; this list is now only the
    /// FALLBACK a load that cannot reach tag-definitions.JSON keeps (today's four words, read apart so nothing that
    /// already names this field by its old, hand-kept meaning breaks).</summary>
    public static readonly IReadOnlyList<string> Weights = ["robes", "light", "medium", "heavy"];

    /// <summary>D83's joint rules per stratum.</summary>
    public static readonly IReadOnlyList<string> JointRules = ["cross", "stop", "panelSplit"];

    /// <summary>K2's keep-out modes (spec 3.8.16).</summary>
    public static readonly IReadOnlyList<string> KeepOutModes = ["slit", "trim", "ring", "yield", "stop"];

    /// <summary>A fit's <c>footCover</c> words.</summary>
    public static readonly IReadOnlyList<string> FootCovers = ["whole", "perToe"];

    /// <summary>A head shell's states (cowls only).</summary>
    public static readonly IReadOnlyList<string> States = ["up", "down"];

    // ---- the config ------------------------------------------------------------------------------------------------

    /// <summary><c>metadata.layersVersion</c> (1).</summary>
    public required int LayersVersion { get; init; }

    /// <summary>The eight stratum rows, by word (D123: each with its idiom map and surface family).</summary>
    public required IReadOnlyDictionary<string, StratumRow> Strata { get; init; }

    public required LayeringRow Layering { get; init; }

    /// <summary>Every region by side-resolved id (the mirrored <c>.L</c> rows added).</summary>
    public required IReadOnlyDictionary<string, RegionRow> Regions { get; init; }

    /// <summary>The region groups (<c>back</c>, <c>elbow.X</c>, <c>torso</c>, ...), as written.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Groups { get; init; }

    /// <summary>The layer kinds' defaults (<c>kinds.&lt;kind&gt;</c>), as written; the vocabulary itself is closed in
    /// code (<see cref="GearGrammar.LayerKinds"/>).</summary>
    public required IReadOnlyDictionary<string, JsonObject> Kinds { get; init; }

    /// <summary>Every archetype, by id; in gear-layers.json only (D171).</summary>
    public required IReadOnlyDictionary<string, Archetype> Assets { get; init; }

    /// <summary>The outfits, by slot, then by outfit id, from every gear-outfits-*.json.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, OutfitRow>> Outfits { get; init; }

    /// <summary>One fit per people, by race (one per gear-fit-&lt;race&gt;.json, D180).</summary>
    public required IReadOnlyDictionary<string, RaceLayerFit> Fit { get; init; }

    /// <summary>The semantic hide rules only (D116; <c>asset:&lt;id&gt;@&lt;state&gt;</c> targets).</summary>
    public required IReadOnlyList<KitHideRule> Hide { get; init; }

    public required LayerBudgets Budgets { get; init; }

    /// <summary>D183: every revision-3 worn-prop id a preset or a people's fit names, to its archetype.</summary>
    public required IReadOnlyDictionary<string, string> Props { get; init; }

    /// <summary>D184: the strap archetype per holster point.</summary>
    public required HolsterWearRow HolsterWear { get; init; }

    /// <summary>Row W6: the unit the thickness literals were written in and what the load resolved, or null for a file with
    /// no <c>bulk</c> block (every literal plan units). Init-only beside the required members, so a config built around
    /// the loader (a test's) needs no unit.</summary>
    public BulkRow? Bulk { get; init; }

    /// <summary>The file names read, in load order (gear-layers.json, then the outfit files, then the fit files, each
    /// glob sorted ordinally), so a dump and the tests can say exactly what the config was made of.</summary>
    public required IReadOnlyList<string> Files { get; init; }

    // ---- loading ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Loads &lt;contentRoot&gt;/Definitions.JSON/gear-layers.json, every gear-outfits-*.json and every gear-fit-*.json
    /// (spec 3.8.19.1). Never throws: these load while the game boots.
    ///
    /// THE POSTURE (spec 3.8.19.1's table, until AR8):
    /// - no content root, or gear-layers.json missing, unparseable, or of a <c>metadata.layersVersion</c> other than 1
    ///   (strict, as CBS D20: a file of a version this build does not know is never read by version 1's rules, RA fix
    ///   11): (null, one warning, no notices). The layered path is off and every armor slot runs the revision-3 kit
    ///   (D127). From AR8 the caller turns that into capsule mode.
    /// - an outfit or fit file missing a required key or unparseable: one warning line naming it; the rest loads, and
    ///   that file's slots (or that people) run the revision-3 path.
    /// - every other error is a notice, in file order, each prefixed with its file name: an unknown key (prose keys -
    ///   metadata, why, and anything starting with "_" - are silent at every level), an <c>assets</c> block in an
    ///   outfit file, a slot that is not an armor slot or not its group's, a fit file whose <c>race</c> is not its file
    ///   name's &lt;race&gt;.
    /// - A SLOT OUTFITTED IN TWO FILES (RA fix 10; spec 3.8.19.1: a duplicate definition invalidates both) is DROPPED FROM
    ///   BOTH, with one notice naming every claiming file, after the outfit files' own notices: the slot then runs the
    ///   revision-3 path (its placeholder after AR8). Never "first file wins": the files read in ordinal order, so an
    ///   open-family file that sorted earlier (gear-outfits-arms.json before gear-outfits-hands.json) would silently
    ///   pre-empt the slot's own group file.
    /// Several failing files give several warning lines, joined by "\n" in load order (PeopleConfigSet.Warnings holds
    /// one line per file).
    ///
    /// THE ROWS (AR1a): every key of spec 3.8.19.2's tables is read; a broken ROW is one notice and is left out (it is
    /// "invalid and draws the marked placeholder", spec 3.8.19.1), never a whole file turned off for one typo. The rules
    /// that need another file or the coverage compiler are <see cref="GearLayersLint"/>'s, run by
    /// <see cref="GearLayersCatalog.Create"/> (T44, T48 a, T49's kit half, T54's armor rows, T91).
    ///
    /// DEPARTURE from spec 4.8's <c>Load(string definitionsDir)</c>: it takes the content root, as every sibling people
    /// config does (KitCatalog.Load, GearLooksConfig.Load, and the Foundation's GearDetailsConfig.Load, F1c's departure
    /// 7), so PeopleConfigs hands every loader the one root it resolved (GAME1_CONTENT_ROOT first).
    /// </summary>
    public static (GearLayersConfig? Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
        => Load(contentRoot, ArmorThinStep(contentRoot));

    /// <summary>
    /// The armor-domain bulk step, folded from visual-modifiers-armor.json's <c>armor.thin</c> row ALONE (W6t;
    /// PROPOSAL rev 2 3.3, "the owner's 'everything should be more thin' as one knob"), for <see cref="Load(string?)"/>'s
    /// caller: PeopleConfigSet.Load (outside this lane's Files) calls that one-argument overload, so without this read
    /// a designer's edit to <c>armor.thin.mul</c> would be silently ignored by the running game -- exactly the gap W6t
    /// closes, and exactly why it is read HERE rather than asking every caller to fold it (one row, one reader).
    ///
    /// The row's own shape makes a direct read correct rather than a shortcut around the modifier stack:
    /// <c>armor.thin</c>'s <c>when</c> is <c>{"domain":"armor"}</c> alone and it carries exactly one effect with a flat
    /// <c>mul</c> (no per-tier, per-weight or per-purpose branch; VS3a). RelativeBulkTests' FoldedStep helper
    /// proves that folding this row through the full stack, against every armor purpose at every weight and tier,
    /// always returns the row's own <c>mul</c> unchanged (the other rows that also touch a component's <c>step</c>
    /// trait apply identically whether or not armor.thin's mul is 1, so they cancel out of the ratio): there is no
    /// second value a fuller fold could produce here, so reading the row's first effect's <c>mul</c> directly is the
    /// fold, not an approximation of it.
    ///
    /// A missing visual-modifiers-armor.json, a missing or malformed <c>armor.thin</c> row, or a <c>mul</c> outside
    /// <c>(0, +inf)</c> all resolve to 1.0 -- the row's own documented default ("ships at 1 because the families' bases
    /// are already the thin targets"), never a thrown error: the whole-catalog knob staying off is not a load failure,
    /// and <see cref="Load(string?, double)"/> already refuses a non-finite or non-positive step on its own.
    /// </summary>
    internal static double ArmorThinStep(string? contentRoot)
    {
        const double Default = 1.0;
        if (contentRoot is null) return Default;
        var path = Path.Combine(contentRoot, "Definitions.JSON", "visual-modifiers-armor.json");
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return Default;
            if (!doc.RootElement.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Object) return Default;
            if (!rows.TryGetProperty("armor.thin", out var row) || row.ValueKind != JsonValueKind.Object) return Default;
            if (!row.TryGetProperty("effects", out var effects) || effects.ValueKind != JsonValueKind.Array || effects.GetArrayLength() == 0) return Default;
            if (effects[0].ValueKind != JsonValueKind.Object || !effects[0].TryGetProperty("mul", out var mulEl)) return Default;
            if (!mulEl.TryGetDouble(out var mul) || !double.IsFinite(mul) || mul <= 0) return Default;
            return mul;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return Default;
        }
    }

    /// <summary>
    /// <see cref="Load(string?)"/> with the ONE armor-domain bulk row applied (row W6): every relative thickness literal of
    /// the layer, outfit and fit files resolves at <c>f x hostRadius x step</c> (<see cref="BulkRow"/>), so
    /// <c>armor.thin</c>'s <c>mul 0.5</c>, folded by its caller and passed here, halves every outfit's steps and moves
    /// nothing else. <paramref name="step"/> is the folded multiplier, finite and above 0 (a caller's bug otherwise, so it
    /// throws rather than load a config of zero-thickness armor). A file with no <c>bulk</c> block has no relative
    /// literal, so the step moves nothing there: the frozen fixtures read exactly as before.
    /// </summary>
    public static (GearLayersConfig? Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot, double step)
    {
        if (!double.IsFinite(step) || step <= 0)
            throw new ArgumentOutOfRangeException(nameof(step), step, "the armor bulk step is a multiplier above 0 (armor.thin's mul)");
        if (contentRoot is null)
            return (null, $"[looks] no content root: {LayersFile} could not be located, so the layered armor is off and " +
                          "every armor slot draws the revision-3 kit (D127). Check GAME1_CONTENT_ROOT.", Array.Empty<string>());

        var dir = Path.Combine(contentRoot, "Definitions.JSON");
        var layersPath = Path.Combine(dir, LayersFile);
        // F9: the byWeight vocabulary is read from the tag library's armor_type category, not copied by hand here; a
        // tag file that is missing or will not parse (a bare fixture that ships no tag-definitions.JSON) keeps the
        // reader's own fallback (GearLayersConfig.Weights), so a config that has never needed the tag file still loads.
        IReadOnlyList<string>? weightWords = null;
        try
        {
            weightWords = Game1.Core.Tags.TagRegistry.LoadFrom(contentRoot).Categories.GetValueOrDefault(ItemFacts.WeightCategory);
        }
        catch (Exception) { /* the fallback below covers it; this file's own notices stay about LayersFile alone. */ }
        var reader = new GearLayersFileReader(step, weightWords);
        JsonObject layersRoot;
        try
        {
            layersRoot = reader.ReadLayersFile(layersPath);
        }
        catch (Exception e)
        {
            // The notices of a file that failed are about a file that is not in use, so none are returned.
            return (null, $"[looks] {layersPath} is missing or would not load ({e.GetType().Name}: {e.Message}), so the " +
                          "layered armor is off and every armor slot draws the revision-3 kit (D127; it has no built-in " +
                          "copy, CBS D20).", Array.Empty<string>());
        }

        var warnings = new List<string>();
        foreach (var path in J.GlobSorted(dir, OutfitsGlob))
            reader.TryReadOutfitsFile(path, warnings);
        // Only once EVERY outfit file has read can a slot claimed by two files be seen whole (RA fix 10).
        reader.CommitSlots();
        foreach (var path in J.GlobSorted(dir, FitGlob))
            reader.TryReadFitFile(path, warnings);
        // Row FX-1: only once every outfit and every people's race-only outfit has read can a worn hang be checked for
        // the sides its archetype leaves to the outfit (GearLayersFileReader.CheckWornHangSides).
        reader.CheckWornHangSides();

        var cfg = reader.Build(layersRoot);
        return (cfg, warnings.Count == 0 ? null : string.Join("\n", warnings), reader.Notices);
    }
}

/// <summary>
/// The reader of the layered armor's files: one instance per <see cref="GearLayersConfig.Load"/>, so its notices are that
/// load's, in file order. AR0 wrote the file level (which files, which top-level keys, the slot and race bookkeeping the
/// cross-file rules need); AR1a wrote the ROW readers below (every key of spec 3.8.19.2's tables).
///
/// THE ROW POSTURE (spec 3.8.19.1: "an entry missing a required key is invalid and draws the marked placeholder, D21").
/// A row that is broken - a required key missing, a value of the wrong type, a word outside its closed vocabulary, a
/// selector that does not parse in the one grammar - is ONE notice naming its path and the row is left out, so the
/// composer meets an unknown id and draws the magenta placeholder (loud, D21). It never throws the whole file away: one
/// typo in one archetype must not turn off every armor slot in the game. A whole-file failure stays what AR0 made it
/// (unparseable, a required top-level key missing, a version this build does not know): the caller's one warning.
///
/// WHAT THE READER CHECKS AND WHAT IT LEAVES TO THE LINTS. A row is checked against its OWN file here (its keys, its
/// types, the closed words, the stratum that must admit its kind, the region and group names a group lists). Whatever
/// needs another file or the coverage compiler - an idiom that must exist in the detail library, a delta inside its
/// stratum's range, a wear entry inside its slot's regions, a selector that must compile against the region table - is
/// <see cref="GearLayersLint"/>'s (T44, T48 a, T49's kit half, T91), run by <see cref="GearLayersCatalog.Create"/> and the
/// tests, so each rule has one home and a reader never half-applies one.
/// </summary>
internal sealed class GearLayersFileReader(double step = 1.0, IReadOnlyList<string>? weightWords = null)
{
    public readonly List<string> Notices = new();

    // F9: the byWeight vocabulary a row's weight key is checked against, read from the tag library's armor_type
    // category by Load (Game1.Core.Tags.TagRegistry; GearLayersConfig.Weights is now only the fallback a load that
    // cannot reach the tag file keeps, so a weight word the library adds becomes a worn weight with no code change
    // here). Never empty: a caller that passes an empty list gets the fallback too (an empty closed vocabulary would
    // reject every byWeight row).
    private readonly IReadOnlyList<string> _weightWords = weightWords is { Count: > 0 } w ? w : GearLayersConfig.Weights;

    // Row W6: the unit pass of gear-layers.json (null until it has read, and for a file with no bulk block), which every
    // later file's geometry overrides resolve through, so an outfit's "0.5r" is a fraction of its archetype's own host.
    private BulkUnits? _bulk;

    private int _layersVersion;
    private readonly List<string> _files = new();
    private readonly Dictionary<string, Dictionary<string, OutfitRow>> _outfits = new(StringComparer.Ordinal);
    // Every claim on a slot, in read order (file, its rows): a slot is committed only by CommitSlots, once every outfit
    // file has read, so a slot two files claim is dropped from both (RA fix 10), whatever their names sort to.
    private readonly SortedDictionary<string, List<(string File, Dictionary<string, OutfitRow> Rows)>> _claims = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RaceLayerFit> _fits = new(StringComparer.Ordinal);

    // gear-layers.json's tables, filled by ReadLayersFile (empty, or the spec's stated defaults, until then).
    private readonly Dictionary<string, StratumRow> _strata = new(StringComparer.Ordinal);
    private LayeringRow _layering = LayeringRow.Defaults;
    private readonly Dictionary<string, RegionRow> _regions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonObject> _kinds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Archetype> _assets = new(StringComparer.Ordinal);
    private readonly List<KitHideRule> _hide = new();
    private LayerBudgets _budgets = LayerBudgets.Defaults;
    private readonly Dictionary<string, string> _props = new(StringComparer.Ordinal);
    private HolsterWearRow _holsterWear = HolsterWearRow.Defaults;

    /// <summary>
    /// The keys an archetype row may carry: spec 3.8.19.2's archetype table, plus the kind parameters of spec 3.8.3's
    /// table that the table's prose places on archetypes (a band's <c>part</c>, <c>s</c>, <c>w</c> and <c>d</c>; a
    /// strap's <c>seats</c>; a drape's <c>from</c>, <c>to</c>, <c>width</c> and <c>ends</c>), plus six keys the table's
    /// "Default coverage and placement" column prints as prose and AR1a typed (a spec erratum, recorded):
    /// <c>publishes</c> (the anchors the harness, the baldric and the frog publish, D184), <c>tint</c> (<c>faction</c>:
    /// the tabard's cloth in the faction's tint, revision 3's tabard surface), <c>tie</c> (the apron's tie, a
    /// <c>trim.band</c>), <c>straps</c> (the pack's straps, <c>trim.strap.X</c>), <c>mirror</c> (the harness's seats
    /// mirrored) and <c>crownAt</c> (where the pack's dome is centred). Every other key is one notice.
    /// </summary>
    internal static readonly IReadOnlyList<string> ArchetypeKeys =
    [
        "kind", "stratum", "ply", "idiom", "cover", "region", "span", "hanger", "sides", "top", "length", "width", "split",
        "thick", "flare", "standoff", "delta", "deltaKeys", "relief", "shape", "crown", "n1", "state", "raise", "cut",
        "size", "parts", "children", "byWeight", "material", "surface", "slot", "firstPerson", "pattern", "group",
        "part", "s", "w", "d", "seats", "from", "to", "ends",
        "publishes", "tint", "tie", "straps", "mirror", "crownAt", "patternPeriod",
        // Row W8b (the element field's missing modes): "axis" and "section" are the lames kind's two new rows
        // (GearGrammar.ElementAxes, ElementSections); "seat" lets an asset override its kind's own default seat
        // (lames defaults to "span"; an asset may say "apron" instead, LayerBuilder.PathSeats's third echo seat -
        // never "seats", the ribbon path's own plural seat-POINT list); "gap" is the around axis's and the apron's
        // own degree gap between neighbouring elements (never "slot", which an archetype already uses for the
        // EQUIPMENT slot it fills, GearLook.ArmorSlots); "cols" and "gapS" are the apron seat's own grid (its rows
        // reuse "n1" and the tier count law lames already has; its columns are "cols" with "gap" between them;
        // "gapS" is the extra gap between ROWS, a fraction of the field's own span, since "gap" alone is degrees and
        // a row needs a span-fraction instead).
        "axis", "section", "seat", "gap", "cols", "gapS",
    ];

    /// <summary>The keys a <c>byWeight</c> row may carry: every archetype key but the four that are the archetype's
    /// identity (<c>kind</c>, <c>stratum</c>, <c>idiom</c>, <c>byWeight</c>), plus <c>coverAdd</c> (SC-A0, RA Q7: the
    /// boots' shaft adds to the default coverage; a spec erratum: 3.8.19.2's archetype table omits <c>cover</c> and
    /// <c>coverAdd</c> inside a weight row).</summary>
    internal static readonly IReadOnlyList<string> WeightRowKeys =
        [.. ArchetypeKeys.Where(k => k is not ("kind" or "stratum" or "idiom" or "byWeight")), "coverAdd"];

    /// <summary>The openings a head shell may cut (spec 3.8.19.2's <c>cut</c>).</summary>
    internal static readonly IReadOnlyList<string> Cuts = ["face", "brow", "jaw"];

    /// <summary>The prefixes of a semantic hide selector (spec 3.1.8's grammar, plus D153's <c>asset:</c> and
    /// <c>holster:</c>).</summary>
    internal static readonly IReadOnlyList<string> HidePrefixes = ["group:", "piece:", "asset:", "holster:"];

    /// <summary>The prefixes a keep-out's <c>of</c> may name (spec 3.8.19.2's race fit).</summary>
    internal static readonly IReadOnlyList<string> KeepOutPrefixes = ["part:", "group:", "piece:"];

    /// <summary>The two kinds of a people's swap (<c>details</c>): a field pattern or a module variant.</summary>
    internal static readonly IReadOnlyList<string> SwapPrefixes = ["pattern:", "module:"];

    /// <summary>gear-layers.json: the strict root, <c>metadata.layersVersion</c>, every top-level key, then every block's
    /// rows. Throws only when the file is unusable as a whole (the caller turns that into the one warning).</summary>
    public JsonObject ReadLayersFile(string path)
    {
        var file = Path.GetFileName(path);
        var r = new LookConfigReader(file);
        var root = r.Root(File.ReadAllText(path));
        var meta = r.Obj(r.Required(root, "metadata", ""), "metadata");
        _layersVersion = r.Int(r.Required(meta, "layersVersion", "metadata"), "metadata.layersVersion");
        // Strict, as CBS D20 (RA fix 11): a version this build does not know is never read by version 1's rules (a guess
        // that would compose a plausible look from keys that may mean something else). The whole layer table is then
        // unusable: the caller's one warning, a null config, and every armor slot on the revision-3 kit.
        if (_layersVersion != 1)
            throw new InvalidDataException($"metadata.layersVersion is {_layersVersion}; this build reads version 1 only");
        r.OnlyKnown(root, "", [.. GearLayersConfig.LayersKeys, .. GearLayersConfig.OptionalLayersKeys]);
        // Row W6, BEFORE every row reader: each relative thickness literal becomes its plan-unit number in place and each
        // archetype's host word is taken off its row, so the readers, the lints and the builders below see the very
        // shapes and numbers a plan-unit file gives them (one resolution, never a second reader per key).
        _bulk = BulkUnits.Read(r, root, step);
        foreach (var key in GearLayersConfig.LayersKeys)
            r.Required(root, key, "");
        // The blocks in dependency order (assets name strata; groups name regions), each block's rows in file order.
        ReadStrata(r, file, r.Obj(root["strata"], "strata"));
        _layering = Row(r, file, "layering", () => ReadLayering(r, r.Obj(root["layering"], "layering"))) ?? LayeringRow.Defaults;
        ReadRegions(r, file, r.Obj(root["regions"], "regions"));
        ReadGroups(r, file, r.Obj(root["groups"], "groups"));
        ReadKinds(r, r.Obj(root["kinds"], "kinds"));
        ReadAssets(r, file, r.Obj(root["assets"], "assets"));
        _hide.AddRange(ReadHide(r, file, r.Arr(root["hide"], "hide"), "hide"));
        _budgets = Row(r, file, "budgets", () => ReadBudgets(r, r.Obj(root["budgets"], "budgets"))) ?? LayerBudgets.Defaults;
        foreach (var (k, v) in Row(r, file, "props", () => r.StrMap(root["props"], "props")) ?? new Dictionary<string, string>())
            _props[k] = v;
        _holsterWear = Row(r, file, "holsterWear", () => ReadHolsterWear(r, r.Obj(root["holsterWear"], "holsterWear"))) ?? HolsterWearRow.Defaults;
        Collect(file, r);
        _files.Add(file);
        return root;
    }

    /// <summary>One gear-outfits-&lt;group&gt;.json. A missing or unparseable file, or one missing a required key, is one
    /// warning line and contributes nothing; its slots run the revision-3 path. A broken outfit inside it is one notice
    /// and that outfit is left out (its items compose as the composer's miss).</summary>
    public void TryReadOutfitsFile(string path, List<string> warnings)
    {
        var file = Path.GetFileName(path);
        var group = Word(file, GearLayersConfig.OutfitsPrefix);
        var r = new LookConfigReader(file);
        try
        {
            var root = r.Root(File.ReadAllText(path));
            r.Obj(r.Required(root, "metadata", ""), "metadata");
            var outfits = r.Obj(r.Required(root, "outfits", ""), "outfits");
            _bulk?.ResolveOverrides(r, file, outfits);
            if (root.ContainsKey("assets"))
                r.Notice("assets: an outfit file holds outfits only; every archetype lives in gear-layers.json (D171), " +
                         "so this block is ignored");
            r.OnlyKnown(root, "", [.. GearLayersConfig.OutfitsKeys, "assets"]);
            // The slots this file claims are staged and recorded as claims only once the whole file has read: a file that
            // throws half-way contributes nothing (its warning says so), never a slot claim that drops the slot of the
            // file that should have outfitted it. CommitSlots then commits each slot exactly one file claims.
            var claimed = new List<(string Slot, Dictionary<string, OutfitRow> Rows)>();
            foreach (var (slot, node) in r.Entries(outfits))
            {
                var p = "outfits." + slot;
                var rows = r.Obj(node, p);
                if (!GearLook.ArmorSlots.Contains(slot))
                {
                    r.Notice($"{p}: \"{slot}\" is not an armor slot ({string.Join(", ", GearLook.ArmorSlots)}), ignored");
                    continue;
                }
                if (GearLayersConfig.SlotGroups.TryGetValue(group, out var own) && !own.Contains(slot))
                {
                    r.Notice($"{p}: the {group} file outfits {string.Join(" and ", own)} only, so \"{slot}\" is ignored");
                    continue;
                }
                claimed.Add((slot, ReadOutfits(r, file, slot, rows, p, raceOnly: false)));
            }
            foreach (var (slot, rows) in claimed)
            {
                if (!_claims.TryGetValue(slot, out var list)) _claims[slot] = list = new();
                list.Add((file, rows));
            }
            Collect(file, r);
            _files.Add(file);
        }
        catch (Exception e)
        {
            warnings.Add($"[looks] {path} would not load ({e.GetType().Name}: {e.Message}), so its slots draw the " +
                         "revision-3 kit (D127).");
        }
    }

    /// <summary>One gear-fit-&lt;race&gt;.json. Its <c>race</c> must be the file name's &lt;race&gt; word, so two files can
    /// never claim one people (spec 3.8.19.1); whether that word is a race of humanoid-kit.json is checked where the kit
    /// is at hand (<see cref="GearLayersCatalog.Create"/>). A broken rule inside it is one notice and that rule is left
    /// out.</summary>
    public void TryReadFitFile(string path, List<string> warnings)
    {
        var file = Path.GetFileName(path);
        var word = Word(file, GearLayersConfig.FitPrefix);
        var r = new LookConfigReader(file);
        try
        {
            var root = r.Root(File.ReadAllText(path));
            r.Obj(r.Required(root, "metadata", ""), "metadata");
            var race = r.Str(r.Required(root, "race", ""), "race");
            r.OnlyKnown(root, "", [.. GearLayersConfig.FitKeys]);
            var fitNode = r.Obj(r.Required(root, "fit", ""), "fit");
            var details = r.Obj(r.Required(root, "details", ""), "details");
            var outfits = r.Obj(r.Required(root, "outfits", ""), "outfits");
            _bulk?.ResolveOverrides(r, file, outfits);
            var bySlot = new Dictionary<string, IReadOnlyDictionary<string, OutfitRow>>(StringComparer.Ordinal);
            foreach (var (slot, node) in r.Entries(outfits))
            {
                var p = "outfits." + slot;
                var rows = r.Obj(node, p);
                if (!GearLook.ArmorSlots.Contains(slot))
                {
                    r.Notice($"{p}: \"{slot}\" is not an armor slot ({string.Join(", ", GearLook.ArmorSlots)}), ignored");
                    continue;
                }
                bySlot[slot] = ReadOutfits(r, file, slot, rows, p, raceOnly: true);
            }
            var fit = ReadFit(r, file, race, fitNode, ReadSwaps(r, file, details), bySlot);
            if (!string.Equals(race, word, StringComparison.Ordinal))
                r.Notice($"race: \"{race}\" is not this file's people \"{word}\" (one file per people, named for it: " +
                         $"{GearLayersConfig.FitPrefix}<race>.json), so the file is ignored and that people draws the " +
                         "revision-3 kit");
            else
                _fits[race] = fit;
            Collect(file, r);
            _files.Add(file);
        }
        catch (Exception e)
        {
            warnings.Add($"[looks] {path} would not load ({e.GetType().Name}: {e.Message}), so that people draws the " +
                         "revision-3 kit (D127).");
        }
    }

    /// <summary>
    /// Commits every slot that exactly ONE outfit file claimed; a slot two or more files claimed is dropped from all of
    /// them with one notice naming every file (RA fix 10; spec 3.8.19.1: "a duplicate definition invalidates both"), so
    /// the slot runs the revision-3 path (its placeholder after AR8). Called once, after the last outfit file has read;
    /// the notice is prefixed with the LAST claiming file (the claim that made it a duplicate), in slot order.
    /// </summary>
    public void CommitSlots()
    {
        foreach (var (slot, claims) in _claims)
        {
            if (claims.Count == 1)
            {
                _outfits[slot] = claims[0].Rows;
                continue;
            }
            Notices.Add($"{claims[^1].File} outfits.{slot}: \"{slot}\" is outfitted by " +
                        $"{string.Join(" and ", claims.Select(c => c.File))}; a slot is outfitted in one file only (spec " +
                        "3.8.19.1: a duplicate invalidates both), so neither file's block is used and the slot draws the " +
                        "revision-3 kit (D127)");
        }
    }

    /// <summary>The config from what was read. Every table a block did not fill is empty; every keyed default the spec
    /// states (<see cref="LayeringRow.Defaults"/>, <see cref="LayerBudgets.Defaults"/>,
    /// <see cref="HolsterWearRow.Defaults"/>) stands where its block left it unset.</summary>
    public GearLayersConfig Build(JsonObject layersRoot) => new()
    {
        LayersVersion = _layersVersion,
        Strata = new Dictionary<string, StratumRow>(_strata, StringComparer.Ordinal),
        Layering = _layering,
        Regions = new Dictionary<string, RegionRow>(_regions, StringComparer.Ordinal),
        Groups = new Dictionary<string, IReadOnlyList<string>>(_groups, StringComparer.Ordinal),
        Kinds = new Dictionary<string, JsonObject>(_kinds, StringComparer.Ordinal),
        Assets = new Dictionary<string, Archetype>(_assets, StringComparer.Ordinal),
        Outfits = _outfits.ToDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<string, OutfitRow>)kv.Value, StringComparer.Ordinal),
        Fit = new Dictionary<string, RaceLayerFit>(_fits, StringComparer.Ordinal),
        Hide = [.. _hide],
        Budgets = _budgets,
        Props = new Dictionary<string, string>(_props, StringComparer.Ordinal),
        HolsterWear = _holsterWear,
        Files = [.. _files],
        Bulk = _bulk?.Row(),
    };

    // ---- gear-layers.json: the blocks ------------------------------------------------------------------------------

    /// <summary>
    /// <c>strata</c>: the eight words of D111, closed (a ninth is one notice and ignored; a missing one is one notice, and
    /// every asset of it is then the composer's miss). Each row's <c>ord</c> must be its word's index in
    /// <see cref="GearGrammar.Strata"/>, so the file can never reorder the stack the code reasons about.
    /// </summary>
    private void ReadStrata(LookConfigReader r, string file, JsonObject o)
    {
        foreach (var (word, node) in r.Entries(o))
        {
            var p = "strata." + word;
            if (GearGrammar.IndexOf(GearGrammar.Strata, word) < 0)
            {
                r.Notice($"{p}: \"{word}\" is not one of the eight strata ({string.Join(", ", GearGrammar.Strata)}; D111), ignored");
                continue;
            }
            if (Row(r, file, p, () => ReadStratum(r, word, node, p)) is { } row) _strata[word] = row;
        }
        foreach (var word in GearGrammar.Strata)
            if (!o.ContainsKey(word))
                r.Notice($"strata.{word}: missing; every one of the eight strata has a row (D111), so an asset of it " +
                         "draws the marked placeholder");
    }

    private static StratumRow ReadStratum(LookConfigReader r, string word, JsonNode? n, string p)
    {
        var s = r.Obj(n, p);
        r.OnlyKnown(s, p, "ord", "kinds", "delta", "deltaMax", "flex", "joints", "idiom", "surface");
        var ord = r.Int(r.Required(s, "ord", p), p + ".ord");
        var expected = GearGrammar.IndexOf(GearGrammar.Strata, word);
        if (ord != expected)
            throw new FormatException($"{p}.ord: {ord} is not the stack order of \"{word}\" ({expected}; D111's order is closed in code)");
        var kinds = r.StrList(r.Required(s, "kinds", p), p + ".kinds");
        foreach (var k in kinds)
        {
            if (GearGrammar.IndexOf(GearGrammar.LayerKinds, k) < 0)
                throw new FormatException($"{p}.kinds: \"{k}\" is not a layer kind ({string.Join(", ", GearGrammar.LayerKinds)})");
            if (!GearGrammar.LayerKindStrata[k].Contains(word))
                throw new FormatException($"{p}.kinds: a {k} may form only {string.Join(", ", GearGrammar.LayerKindStrata[k])} " +
                                          "(spec 3.8.3), never this stratum");
        }
        // delta: a number, or the dotted key that owns it (trim's modules.roll.params.worn.proudMin: one key per fact).
        // A reference is NaN until GearLayersCatalog.Create resolves it against the library (RA fix 13): never 0, which
        // would sink a belt into the coat without a word.
        var dn = r.Required(s, "delta", p);
        string? deltaRef = null;
        double delta;
        if (dn is JsonValue dv && dv.GetValueKind() == System.Text.Json.JsonValueKind.String)
        {
            deltaRef = dv.GetValue<string>();
            delta = double.NaN;
        }
        else delta = NonNegative(r, dn, p + ".delta");
        var deltaMax = s.TryGetPropertyValue("deltaMax", out var mx) ? NonNegative(r, mx, p + ".deltaMax") : delta;
        if (!double.IsNaN(delta) && deltaMax < delta)
            throw new FormatException($"{p}.deltaMax: {LookConfigReader.F(deltaMax)} is below the stratum's own delta {LookConfigReader.F(delta)}");
        var flex = r.Bool(r.Required(s, "flex", p), p + ".flex");
        var joints = Closed(r, r.Required(s, "joints", p), p + ".joints", GearLayersConfig.JointRules);
        // One shape for every reader: a single idiom id is the map { "*": id } (an idiom id is a map with one key).
        IReadOnlyDictionary<string, string> idiom = new Dictionary<string, string>(StringComparer.Ordinal);
        if (s.TryGetPropertyValue("idiom", out var idn))
            idiom = idn is JsonObject ? r.StrMap(idn, p + ".idiom")
                  : new Dictionary<string, string>(StringComparer.Ordinal) { ["*"] = r.Str(idn, p + ".idiom") };
        var surface = s.TryGetPropertyValue("surface", out var sn) ? r.Str(sn, p + ".surface") : null;
        return new StratumRow(word, ord, kinds, delta, deltaRef, deltaMax, flex, joints, idiom, surface);
    }

    /// <summary><c>layering</c>: every key has the spec's stated default (<see cref="LayeringRow.Defaults"/>), so an
    /// absent key reads the default silently (it IS the default); a present key must be a positive number, and the
    /// AO's taps a whole number with near &lt; far.</summary>
    private static LayeringRow ReadLayering(LookConfigReader r, JsonObject o)
    {
        const string p = "layering";
        r.OnlyKnown(o, p, "deltaMin", "maskKappa", "stackCap", "noFloat", "sector", "hideGrow", "oneOffCap", "interAo", "gapSurface",
                   "armSplayCeilingDeg", "armSplayClearMarginDeg", "tierAreaCap");
        var d = LayeringRow.Defaults;
        // W3: the gap paint's surface word, closed against the palette's surfaceRoles (a word the piece builder cannot
        // bake would draw every masked armhole in the miss magenta again, the defect AR2a-1 named).
        var gapSurface = o.TryGetPropertyValue("gapSurface", out var gs) ? Closed(r, gs, p + ".gapSurface", GearGrammar.SurfaceRoles) : d.GapSurface;
        double N(JsonObject block, string key, string path, double fallback)
            => block.TryGetPropertyValue(key, out var v) ? Positive(r, v, LookConfigReader.Join(path, key)) : fallback;
        JsonObject Sub(string key, params string[] known)
        {
            if (!o.TryGetPropertyValue(key, out var v)) return new JsonObject();
            var sub = r.Obj(v, p + "." + key);
            r.OnlyKnown(sub, p + "." + key, known);
            return sub;
        }
        var sc = Sub("stackCap", "torso", "upperArm");
        var nf = Sub("noFloat", "rest", "gait", "contact", "relief", "hangTuck", "hangInner", "hangSealTop", "childRoot");
        var se = Sub("sector", "maxDeg", "spanStep", "thetaStepDeg");
        var hg = Sub("hideGrow", "s", "thetaDeg");
        var ao = Sub("interAo", "taps", "near", "far");
        var taps = ao.TryGetPropertyValue("taps", out var tn) ? r.Int(tn, p + ".interAo.taps") : d.InterAo.Taps;
        if (taps < 1) throw new FormatException($"{p}.interAo.taps: {taps} taps is no sample (1 or more)");
        var interAo = new InterAoRow(taps, N(ao, "near", p + ".interAo", d.InterAo.Near), N(ao, "far", p + ".interAo", d.InterAo.Far));
        if (interAo.Near >= interAo.Far)
            throw new FormatException($"{p}.interAo: near {LookConfigReader.F(interAo.Near)} must lie below far {LookConfigReader.F(interAo.Far)}");
        var contact = N(nf, "contact", p + ".noFloat", d.NoFloat.Contact);
        if (contact > 1) throw new FormatException($"{p}.noFloat.contact: {LookConfigReader.F(contact)} is a share, 0-1");
        // Row FX-6: the splay ceiling and its clear margin, each a positive number of degrees under 90 (a ceiling at or
        // past 90 would let the computed splay stand the arms out past horizontal, never the plan's "never an A-pose").
        var ceiling = N(o, "armSplayCeilingDeg", p, d.ArmSplayCeilingDeg);
        if (!(ceiling > 0) || ceiling >= 90) throw new FormatException($"{p}.armSplayCeilingDeg: {LookConfigReader.F(ceiling)} is no rest ceiling (degrees, over 0 and under 90)");
        var margin = N(o, "armSplayClearMarginDeg", p, d.ArmSplayClearMarginDeg);
        // Row FX-6: tierAreaCap, by weight word; every ratio is over 1 (a cap under 1 would shrink T4 below T1, which the
        // plan never asks for) and the map keeps "*" if the file wrote no bare default (every weight still resolves).
        var tierCap = d.TierAreaCap;
        if (o.TryGetPropertyValue("tierAreaCap", out var tcn))
        {
            var caps = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (weight, vn) in r.Entries(r.Obj(tcn, p + ".tierAreaCap")))
            {
                var v = r.Num(vn, $"{p}.tierAreaCap.{weight}");
                if (!(v >= 1) || !double.IsFinite(v))
                    throw new FormatException($"{p}.tierAreaCap.{weight}: {LookConfigReader.F(v)} is no area ratio (1 or more; T4 is never smaller than T1)");
                caps[weight] = v;
            }
            tierCap = caps.Count == 0 ? d.TierAreaCap : caps.ContainsKey("*") ? caps
                     : new Dictionary<string, double>(caps, StringComparer.Ordinal) { ["*"] = d.TierAreaCapFor("*") };
        }
        return new LayeringRow(
            N(o, "deltaMin", p, d.DeltaMin), N(o, "maskKappa", p, d.MaskKappa),
            new StackCapRow(N(sc, "torso", p + ".stackCap", d.StackCap.Torso), N(sc, "upperArm", p + ".stackCap", d.StackCap.UpperArm)),
            new NoFloatRow(N(nf, "rest", p + ".noFloat", d.NoFloat.Rest), N(nf, "gait", p + ".noFloat", d.NoFloat.Gait), contact,
                           N(nf, "relief", p + ".noFloat", d.NoFloat.Relief), N(nf, "hangTuck", p + ".noFloat", d.NoFloat.HangTuck),
                           N(nf, "hangInner", p + ".noFloat", d.NoFloat.HangInner), N(nf, "hangSealTop", p + ".noFloat", d.NoFloat.HangSealTop),
                           N(nf, "childRoot", p + ".noFloat", d.NoFloat.ChildRoot)),
            new SectorRow(N(se, "maxDeg", p + ".sector", d.Sector.MaxDeg), N(se, "spanStep", p + ".sector", d.Sector.SpanStep),
                          N(se, "thetaStepDeg", p + ".sector", d.Sector.ThetaStepDeg)),
            new HideGrowRow(N(hg, "s", p + ".hideGrow", d.HideGrow.S), N(hg, "thetaDeg", p + ".hideGrow", d.HideGrow.ThetaDeg)),
            N(o, "oneOffCap", p, d.OneOffCap), interAo)
        { GapSurface = gapSurface, ArmSplayCeilingDeg = ceiling, ArmSplayClearMarginDeg = margin, TierAreaCap = tierCap };
    }

    /// <summary>
    /// <c>regions</c> (spec 3.8.1): a <c>.X</c> region is authored right and MIRRORED, so the table holds its <c>.R</c>
    /// and <c>.L</c> rows and every reader asks for a real side. THE MIRROR: the host, the joint it rides and its
    /// companions take the side; the ARC is mirrored (theta to 360 - theta) only when the host is UNSIDED - the torso and
    /// the head, where 90 is the right and 270 the left (spec 3.8.1), so <c>flank.L</c> is 255..285 - and kept as written
    /// on a sided limb, whose theta is already mirrored for <c>.L</c> (90 is the outer face on either arm).
    /// </summary>
    private void ReadRegions(LookConfigReader r, string file, JsonObject o)
    {
        foreach (var (id, node) in r.Entries(o))
        {
            var p = "regions." + id;
            if (Row(r, file, p, () => ReadRegion(r, id, node, p)) is not { } rows) continue;
            foreach (var row in rows)
            {
                if (_regions.ContainsKey(row.Id))
                {
                    r.Notice($"{p}: the region \"{row.Id}\" is defined twice (ids are global, spec 3.8.19.1), so both are invalid");
                    _regions.Remove(row.Id);
                    continue;
                }
                _regions[row.Id] = row;
            }
        }
    }

    private static IReadOnlyList<RegionRow> ReadRegion(LookConfigReader r, string id, JsonNode? n, string p)
    {
        var o = r.Obj(n, p);
        r.OnlyKnown(o, p, "part", "blob", "s", "theta", "y", "phi", "rides", "flex", "opening", "with");
        var hasPart = o.ContainsKey("part");
        if (hasPart == o.ContainsKey("blob"))
            throw new FormatException($"{p}: a region names exactly one of part and blob");
        var host = r.Str(o[hasPart ? "part" : "blob"], p + (hasPart ? ".part" : ".blob"));
        RegionBound lo, hi;
        (double, double)? arc;
        if (hasPart)
        {
            foreach (var k in new[] { "y", "phi" })
                if (o.ContainsKey(k)) throw new FormatException($"{p}.{k}: a part region is placed by s and theta (y and phi are a blob's)");
            var span = Pair(r, r.Required(o, "s", p), p + ".s");
            if (span.A < 0 || span.B > 1 || span.A >= span.B)
                throw new FormatException($"{p}.s: [{LookConfigReader.F(span.A)}, {LookConfigReader.F(span.B)}] is not a span 0 <= s0 < s1 <= 1");
            (lo, hi) = (new RegionBound(span.A, null), new RegionBound(span.B, null));
            arc = Arc(r, r.Required(o, "theta", p), p + ".theta");
        }
        else
        {
            foreach (var k in new[] { "s", "theta" })
                if (o.ContainsKey(k)) throw new FormatException($"{p}.{k}: a blob region is placed by y and phi (s and theta are a part's)");
            // A blob region with no y is the whole blob (hand.X): bottom to apex, read as open ends by the compiler.
            (lo, hi) = o.TryGetPropertyValue("y", out var yn) ? Heights(r, yn, p + ".y") : (new RegionBound(0, "bottom"), new RegionBound(0, "apex"));
            arc = o.TryGetPropertyValue("phi", out var pn) ? Arc(r, pn, p + ".phi") : null;
        }
        var rides = o.TryGetPropertyValue("rides", out var rn) ? r.NullableStr(rn, p + ".rides") : null;
        var flex = o.TryGetPropertyValue("flex", out var fn) && r.Bool(fn, p + ".flex");
        var opening = o.TryGetPropertyValue("opening", out var on) && r.Bool(on, p + ".opening");
        var with = o.TryGetPropertyValue("with", out var wn)
            ? r.List(wn, p + ".with", (cn, cp) =>
            {
                var c = r.Obj(cn, cp);
                r.OnlyKnown(c, cp, "part", "blob", "s", "theta");
                var isPart = c.ContainsKey("part");
                if (isPart == c.ContainsKey("blob")) throw new FormatException($"{cp}: a companion names exactly one of part and blob");
                (double, double)? cs = c.TryGetPropertyValue("s", out var csn) ? Pair(r, csn, cp + ".s") : null;
                var ca = c.TryGetPropertyValue("theta", out var can) ? Arc(r, can, cp + ".theta") : null;
                return new RegionCompanion(r.Str(c[isPart ? "part" : "blob"], cp + (isPart ? ".part" : ".blob")), !isPart, cs, ca);
            })
            : new List<RegionCompanion>();
        if (!id.EndsWith(".X", StringComparison.Ordinal))
            return [new RegionRow(id, host, !hasPart, lo, hi, arc, rides, flex, opening, with)];
        var rows = new List<RegionRow>(2);
        foreach (var side in new[] { "R", "L" })
        {
            var left = side == "L";
            var sidedHost = SideOf(host, side);
            rows.Add(new RegionRow(id[..^1] + side, sidedHost, !hasPart, lo, hi,
                                   left && sidedHost == host ? Mirror(arc) : arc, rides is null ? null : SideOf(rides, side), flex, opening,
                                   with.Select(w =>
                                   {
                                       var wh = SideOf(w.Host, side);
                                       return w with { Host = wh, Arc = left && wh == w.Host ? Mirror(w.Arc) : w.Arc };
                                   }).ToArray()));
        }
        return rows;
    }

    /// <summary><c>groups</c> (spec 3.8.1): kept as written (a <c>.X</c> group is read for each side by the coverage
    /// compiler), each member checked here against the region table: a member that names no region on some side makes
    /// the group invalid (one notice), never a group that silently covers less.</summary>
    private void ReadGroups(LookConfigReader r, string file, JsonObject o)
    {
        foreach (var (id, node) in r.Entries(o))
        {
            var p = "groups." + id;
            if (Row(r, file, p, () => r.StrList(node, p)) is not { } members) continue;
            var sides = id.EndsWith(".X", StringComparison.Ordinal) ? new[] { "R", "L" } : new[] { "" };
            string? bad = null;
            foreach (var m in members)
                foreach (var side in sides)
                    foreach (var name in MemberIds(m, side))
                        if (!_regions.ContainsKey(name)) bad ??= $"\"{m}\" names \"{name}\", which is no region";
            if (bad is not null)
            {
                r.Notice($"{p}: {bad}, so the group is invalid and a selector naming it is a load error");
                continue;
            }
            _groups[id] = members;
        }
    }

    /// <summary><c>kinds</c>: the defaults per kind, kept as written. The vocabulary is closed in code
    /// (<see cref="GearGrammar.LayerKinds"/>): another word is one notice and ignored. Whether a row repeats a number
    /// another key owns (the hang's tuck is <c>noFloat.hangTuck</c>) is a lint (T54's one key per fact).</summary>
    private void ReadKinds(LookConfigReader r, JsonObject o)
    {
        foreach (var (kind, node) in r.Entries(o))
        {
            var p = "kinds." + kind;
            if (GearGrammar.IndexOf(GearGrammar.LayerKinds, kind) < 0)
            {
                r.Notice($"{p}: \"{kind}\" is not a layer kind ({string.Join(", ", GearGrammar.LayerKinds)}), ignored");
                continue;
            }
            if (node is not JsonObject row)
            {
                r.Notice($"{p}: expected an object, ignored");
                continue;
            }
            _kinds[kind] = (JsonObject)row.DeepClone();
        }
    }

    private void ReadAssets(LookConfigReader r, string file, JsonObject o)
    {
        foreach (var (id, node) in r.Entries(o))
        {
            var p = "assets." + id;
            if (Row(r, file, p, () => ReadArchetype(r, id, node, p)) is { } a) _assets[id] = a;
        }
    }

    /// <summary>
    /// One archetype (D171). Its identity keys are typed into the record (<c>kind</c>, <c>stratum</c> - which must admit
    /// the kind, in this file's own strata and in spec 3.8.3's kind table both - <c>ply</c>, <c>idiom</c>, the default
    /// <c>cover</c>); every other key stays in <see cref="Archetype.Geometry"/> as written, after its type is checked
    /// (<see cref="CheckGeometry"/>), and each weight row in <see cref="Archetype.ByWeight"/> the same way.
    /// </summary>
    private Archetype ReadArchetype(LookConfigReader r, string id, JsonNode? n, string p)
    {
        var o = r.Obj(n, p);
        r.OnlyKnown(o, p, [.. ArchetypeKeys]);
        var kind = Closed(r, r.Required(o, "kind", p), p + ".kind", GearGrammar.LayerKinds);
        var stratum = r.Str(r.Required(o, "stratum", p), p + ".stratum");
        if (!_strata.TryGetValue(stratum, out var srow))
            throw new FormatException($"{p}.stratum: \"{stratum}\" names no stratum of {GearLayersConfig.LayersFile}");
        if (!srow.Kinds.Contains(kind) || !GearGrammar.LayerKindStrata[kind].Contains(stratum))
            throw new FormatException($"{p}: the {stratum} stratum does not admit a {kind} (strata.{stratum}.kinds, spec 3.8.3)");
        if (kind == GearGrammar.PaintKind) PaintHasNoThickness(o, p);
        var ply = o.TryGetPropertyValue("ply", out var pn) ? r.Int(pn, p + ".ply") : 0;
        if (ply < 0) throw new FormatException($"{p}.ply: {ply} is below 0 (D170)");
        var idiom = o.TryGetPropertyValue("idiom", out var inode) ? r.Str(inode, p + ".idiom") : null;
        IReadOnlyList<string> cover = [];
        var byState = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (o.TryGetPropertyValue("cover", out var cn))
        {
            if (cn is JsonObject co)
                foreach (var (state, sn) in r.Entries(co))
                {
                    Closed(r, JsonValue.Create(state), $"{p}.cover", GearLayersConfig.States);
                    byState[state] = Selectors(r, sn, $"{p}.cover.{state}");
                }
            else cover = Selectors(r, cn, p + ".cover");
        }
        var geometry = new JsonObject();
        foreach (var (key, value) in o)
            if (!LookConfigReader.IsProse(key) && key is not ("kind" or "stratum" or "ply" or "idiom" or "cover" or "byWeight")
                && ArchetypeKeys.Contains(key))
                geometry[key] = value?.DeepClone();
        CheckGeometry(r, geometry, p, kind == GearGrammar.PaintKind);
        var byWeight = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (o.TryGetPropertyValue("byWeight", out var bw))
            foreach (var (weight, wn) in r.Entries(r.Obj(bw, p + ".byWeight")))
            {
                var wp = $"{p}.byWeight.{weight}";
                Closed(r, JsonValue.Create(weight), p + ".byWeight", _weightWords);
                var row = r.Obj(wn, wp);
                r.OnlyKnown(row, wp, [.. WeightRowKeys]);
                var clean = new JsonObject();
                foreach (var (key, value) in row)
                    if (!LookConfigReader.IsProse(key) && WeightRowKeys.Contains(key)) clean[key] = value?.DeepClone();
                if (clean.TryGetPropertyValue("cover", out var wc)) Selectors(r, wc, wp + ".cover");
                if (clean.TryGetPropertyValue("coverAdd", out var wa))
                {
                    Selectors(r, wa, wp + ".coverAdd");
                    // An addition to a state-keyed cover (the cowl's up and down) names no state to add to: the row is
                    // refused whole (one notice), never applied to a guessed state or dropped (AtWeight relies on it).
                    if (byState.Count > 0 && !clean.ContainsKey("cover"))
                        throw new FormatException($"{wp}.coverAdd: {id}'s cover is keyed by state ({string.Join(", ", byState.Keys)}), so an addition names no state to add to; give the weight row its own cover instead");
                }
                if (clean.TryGetPropertyValue("ply", out var wply) && r.Int(wply, wp + ".ply") < 0)
                    throw new FormatException($"{wp}.ply: below 0 (D170)");
                CheckGeometry(r, clean, wp, kind == GearGrammar.PaintKind);
                byWeight[weight] = clean;
            }
        if (kind == HangKind) HangSidesAtEveryWeight(id, p, geometry, byWeight);
        return new Archetype(id, kind, stratum, ply, idiom, cover, geometry, byWeight) { CoverByState = byState };
    }

    /// <summary>The layer kind whose panels are its <c>sides</c> (spec 3.8.3; <see cref="GearGrammar.LayerKinds"/>).</summary>
    private const string HangKind = "hang";

    /// <summary>Whether a row names a hang's sides: a <c>sides</c> list with at least one angle in it.</summary>
    private static bool NamesSides(JsonObject row) => row["sides"] is JsonArray { Count: > 0 };

    /// <summary>
    /// Row FX-1 (audit S1-002, S3-035; fix guideline G4): A HANG'S SIDES ARE A RULE, NEVER A SILENT EMPTY MESH. A hang is
    /// one panel per side (spec 3.8.3), so a hang that reaches the builder with no side meshes nothing, and the assembler
    /// then refuses the WHOLE look with "no mesh was handed in", the builder's own notice lost on the way: exactly how
    /// chestplate.light and chestplate.padded failed on every people and tier while every load passed clean. Two homes,
    /// each where its facts are known:
    /// <list type="bullet">
    /// <item>HERE, the archetype: a hang that names sides anywhere (its row, or any weight row) must resolve a non-empty
    /// list at EVERY weight row it has (the weight row's own <c>sides</c>, else the row's), because a weight row is
    /// worn by every outfit at that weight and none of them can know the row forgot. An empty list (<c>"sides": []</c>)
    /// names no side either. Either is a broken row: refused with one notice (the reader's row posture, D21), so the
    /// outfit draws the marked placeholder, loudly, never an empty hang.</item>
    /// <item><see cref="CheckWornHangSides"/>, after every outfit file has read: a hang whose archetype names no sides at
    /// all leaves them to the outfit that wears it (spec 3.8.19.2's archetype table, "hanger and sides by outfit"; the
    /// toy fixtures' skirt), so it is the wear entry that must name them.</item>
    /// </list>
    /// </summary>
    private static void HangSidesAtEveryWeight(string id, string p, JsonObject geometry, IReadOnlyDictionary<string, JsonObject> byWeight)
    {
        if (geometry["sides"] is JsonArray { Count: 0 })
            throw new FormatException($"{p}.sides: an empty list names no side, so the hang {id} would mesh nothing (spec 3.8.3; G4)");
        var named = NamesSides(geometry) || byWeight.Values.Any(NamesSides);
        if (!named) return;
        var missing = byWeight.Where(kv => !(kv.Value.ContainsKey("sides") ? NamesSides(kv.Value) : NamesSides(geometry)))
                              .Select(kv => kv.Key).ToList();
        if (missing.Count > 0)
            throw new FormatException($"{p}: the hang {id} names its sides, but its weight row(s) {string.Join(", ", missing)} " +
                                      "resolve none, so any outfit worn at that weight would mesh nothing (spec 3.8.3; G4); give each " +
                                      "weight row its sides, or the row its default");
    }

    /// <summary>
    /// Row FX-1 (see <see cref="HangSidesAtEveryWeight"/>): every wear entry of every outfit (step 1's wear, each step's
    /// and each variant's adds; the outfit files' and the peoples' race-only outfits) that wears a hang whose archetype
    /// names no sides anywhere must name them itself; one that does not is one notice naming the outfit, the entry and
    /// the asset. A notice, not a refusal: the builder then refuses that hang by name too (LayerBuilder's Hang), so the
    /// miss is said at load and again where the look is built, never as an empty mesh. A step's or variant's <c>set</c>
    /// cannot rescue step 1, which is worn without it, so only the entry's own keys count. An asset the layer file does
    /// not define is the composer's own miss (the placeholder), not this rule's.
    /// </summary>
    public void CheckWornHangSides()
    {
        void Check(string file, string where, OutfitRow row)
        {
            var entries = row.Wear.Select((e, i) => (e, $"wear[{i}]"))
                .Concat(row.Steps.OrderBy(kv => kv.Key).SelectMany(kv => kv.Value.Add.Select((e, i) => (e, $"steps.{kv.Key}.add[{i}]"))))
                .Concat(row.Variants.SelectMany(v => v.Add.Select((e, i) => (e, $"variants.{v.Id}.add[{i}]"))));
            foreach (var (e, at) in entries)
            {
                if (!_assets.TryGetValue(e.Asset, out var arch) && !_assets.TryGetValue(GearLayers.BaseOf(e.Asset), out arch)) continue;
                if (arch.Kind != HangKind || NamesSides(arch.Geometry) || arch.ByWeight.Values.Any(NamesSides)) continue;
                if (NamesSides(e.Placement)) continue;
                Notices.Add($"{file} {where}.{at}: wears the hang '{e.Asset}', whose archetype leaves its sides to the outfit, " +
                            "and this entry names none, so it would mesh nothing (spec 3.8.3; G4); name its sides here or in " +
                            "its archetype's row");
            }
        }
        foreach (var (slot, rows) in _outfits.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            foreach (var (id, row) in rows.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                Check(row.SourceFile, $"outfits.{slot}.{id}", row);
        foreach (var (_, fit) in _fits.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            foreach (var (slot, rows) in fit.Outfits.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                foreach (var (id, row) in rows.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    Check(fit.SourceFile, $"outfits.{slot}.{id}", row);
    }

    /// <summary>
    /// Row W3: a PAINT archetype (<see cref="GearGrammar.PaintKind"/>) has no geometry, so a thickness or shape key on it
    /// (<see cref="GearLayersConfig.GeometryKeys"/>: delta, deltaKeys, relief, shape, crown, thick, flare, standoff, n1,
    /// size, raise, d) or a part list (<c>parts</c>, <c>children</c>) is a LOAD ERROR, in its own row and in every weight
    /// row: "a suit row adds 0 vertices and 0 to every stack" holds by construction, never by a builder remembering to
    /// ignore a number. Its keys are its coverage, its <c>surface</c> word (the colour role it paints), its
    /// <c>material</c> (whose colourway resolves that role) and an optional <c>pattern</c> (the brocade).
    /// </summary>
    private static void PaintHasNoThickness(JsonObject o, string p)
    {
        static void Check(JsonObject row, string where)
        {
            foreach (var (key, _) in row)
                if (GearLayersConfig.GeometryKeys.Contains(key) || key is "parts" or "children")
                    throw new FormatException($"{where}.{key}: a paint layer has no geometry, so it takes no '{key}' (row W3: it adds 0 vertices and 0 to every stack)");
        }
        Check(o, p);
        if (o["byWeight"] is JsonObject bw)
            foreach (var (weight, wn) in bw)
                if (wn is JsonObject row) Check(row, $"{p}.byWeight.{weight}");
    }

    /// <summary>
    /// The value types of an archetype's untyped keys (spec 3.8.19.2's Type column), checked once at load so the builders
    /// (AR2a) can read them without guarding each one: a wrong type is the row's one notice, never a NaN in a mesh.
    /// Numbers that may be keyed by side angle (<c>flare</c>, <c>standoff</c>, <c>thick</c>, <c>length</c>,
    /// <c>width</c>) take a number or an angle-keyed map of numbers; a value whose closed vocabulary is the
    /// Foundation's (a surface role, a field pattern) is checked against it.
    /// </summary>
    private void CheckGeometry(LookConfigReader r, JsonObject g, string p, bool paint = false)
    {
        foreach (var (key, v) in g)
        {
            var kp = p + "." + key;
            switch (key)
            {
                case "delta" or "crown" or "raise" or "top" or "d" or "w":
                    if (key == "raise") r.Num(v, kp); else NonNegative(r, v, kp);
                    break;
                case "s":
                    if (r.Num(v, kp) is < 0 or > 1) throw new FormatException($"{kp}: s is canonical, 0-1");
                    break;
                case "n1" or "cols":
                    if (r.Int(v, kp) < 1) throw new FormatException($"{kp}: the tier-1 count is 1 or more (D120)");
                    break;
                case "gap" or "gapS":
                    // Row W8b: "gap" is the around axis's and the apron's own degree gap between neighbouring
                    // elements; "gapS" is the apron's extra gap between ROWS, a fraction of the field's own span. Both
                    // read as a real complement cut (LoftLame's own Fan, forced, never a silent overlap), so neither
                    // may be negative.
                    NonNegative(r, v, kp);
                    break;
                case "axis":
                    Closed(r, v, kp, GearGrammar.ElementAxes);
                    break;
                case "section":
                    Closed(r, v, kp, GearGrammar.ElementSections);
                    break;
                case "seat":
                    // Row W8b: a seat override's own vocabulary is its PATH's (LayerBuilder.PathSeats), which this
                    // row has no path to look up yet (the asset's "kind" names it, read only at build time) - so this
                    // checks only that it is a string; LayerBuilder.RouteOf's own override is where an unknown or a
                    // wrong-path word is the one load notice (D21), the same way "hanger"'s EDGE reference is a
                    // string here and a build-time lookup there.
                    r.Str(v, kp);
                    break;
                case "flare" or "standoff" or "thick" or "length" or "width":
                    if (v is JsonObject byAngle)
                        foreach (var (angle, an) in byAngle)
                        {
                            if (LookConfigReader.IsProse(angle)) continue;
                            if (!double.TryParse(angle, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
                                throw new FormatException($"{kp}.{angle}: a side angle in degrees");
                            NonNegative(r, an, $"{kp}.{angle}");
                        }
                    else NonNegative(r, v, kp);
                    break;
                case "sides":
                    r.List(v, kp, r.Num);
                    break;
                case "split" or "mirror":
                    r.Bool(v, kp);
                    break;
                case "deltaKeys":
                    foreach (var (part, keys) in r.Entries(r.Obj(v, kp))) Keys(r, keys, $"{kp}.{part}");
                    break;
                case "relief":
                    foreach (var (part, named) in r.Entries(r.Obj(v, kp)))
                        foreach (var (name, keys) in r.Entries(r.Obj(named, $"{kp}.{part}"))) Keys(r, keys, $"{kp}.{part}.{name}");
                    break;
                case "shape":
                    Keys(r, v, kp);
                    break;
                case "material" or "slot" or "region" or "part" or "from" or "to":
                    r.Str(v, kp);
                    break;
                case "hanger":
                    var h = r.Str(v, kp);
                    if (h.IndexOf(':') is var colon && (colon <= 0 || colon == h.Length - 1))
                        throw new FormatException($"{kp}: \"{h}\" is not an EDGE reference <assetId>:<selector>");
                    break;
                case "surface":
                    Closed(r, v, kp, GearGrammar.SurfaceRoles);
                    break;
                case "pattern":
                    // Row W3: a PAINT layer's pattern may also be a FIELD-family ornament motif (the heavy suit's brocade,
                    // gear-details.json motifRows.brocade), because paint is colour laid on a surface, as an inlay is;
                    // every other kind's pattern is what its surface IS, a field pattern only.
                    if (paint && GearGrammar.MotifFamilyOf(r.Str(v, kp)) == GearGrammar.MotifFamily.Field) break;
                    Closed(r, v, kp, GearGrammar.FieldPatterns);
                    break;
                case "patternPeriod":
                    // Row W3: a paint motif's period at T1 (plan units; the density law divides it by tier, as every INK
                    // period). Paint only: no other kind draws a motif of its own.
                    if (!paint) throw new FormatException($"{kp}: only a paint layer names a pattern period (row W3)");
                    if (r.Num(v, kp) is not > 0) throw new FormatException($"{kp}: a period is a positive length (plan units)");
                    break;
                case "state":
                    Closed(r, v, kp, GearLayersConfig.States);
                    break;
                case "firstPerson":
                    Closed(r, v, kp, ["show", "hide"]);
                    break;
                case "tint":
                    Closed(r, v, kp, ["faction"]);
                    break;
                case "cut":
                    foreach (var c in r.StrList(v, kp)) Closed(r, JsonValue.Create(c), kp, Cuts);
                    break;
                case "size":
                    if (ParseSize(r.Str(v, kp)) is null)
                        throw new FormatException($"{kp}: \"{v}\" is not a bucket size R+(dx,dy,dz)");
                    break;
                case "span":
                    var span = r.Arr(v, kp);
                    if (span.Count != 5) throw new FormatException($"{kp}: a span is [part, s0, s1, theta0, theta1] (or [blob, y0, y1, phi0, phi1])");
                    r.Str(span[0], kp + "[0]");
                    for (var i = 1; i < 5; i++) r.Num(span[i], $"{kp}[{i}]");
                    if (r.Num(span[1], kp) >= r.Num(span[2], kp) || r.Num(span[3], kp) >= r.Num(span[4], kp))
                        throw new FormatException($"{kp}: each pair of a span is ascending");
                    break;
                case "group":
                    if (v is JsonObject gs)
                        foreach (var (state, gv) in gs)
                        {
                            if (LookConfigReader.IsProse(state)) continue;
                            Closed(r, JsonValue.Create(state), kp, GearLayersConfig.States);
                            r.NullableStr(gv, $"{kp}.{state}");
                        }
                    else r.Str(v, kp);
                    break;
                case "children":
                    if (v is JsonObject cs)
                        foreach (var (state, list) in r.Entries(cs))
                        {
                            Closed(r, JsonValue.Create(state), kp, GearLayersConfig.States);
                            Calls(r, list, $"{kp}.{state}");
                        }
                    else Calls(r, v, kp);
                    break;
                case "parts":
                    r.List(v, kp, (pn, pp) =>
                    {
                        var part = r.Obj(pn, pp);
                        r.Str(r.Required(part, "id", pp), pp + ".id");
                        r.Str(r.Required(part, "kind", pp), pp + ".kind");
                        r.Str(r.Required(part, "at", pp), pp + ".at");
                        if (part.TryGetPropertyValue("surface", out var ps)) Closed(r, ps, pp + ".surface", GearGrammar.SurfaceRoles);
                        return 0;
                    });
                    break;
                case "seats":
                    if (v is JsonArray seats)
                        for (var i = 0; i < seats.Count; i++)
                        {
                            if (seats[i] is JsonObject) continue;
                            r.Str(seats[i], $"{kp}[{i}]");
                        }
                    else r.Obj(v, kp);
                    break;
                case "ends" or "publishes" or "tie" or "straps" or "crownAt":
                    r.Obj(v, kp);
                    break;
                case "coverAdd" or "cover" or "ply":
                    break; // read by the caller (a weight row's own coverage and ply)
            }
        }
    }

    /// <summary><c>hide</c>: the SEMANTIC rules only (D116), in spec 3.1.8's grammar plus <c>asset:&lt;id&gt;[@state]</c>
    /// and <c>holster:&lt;point&gt;</c> (D153). A rule whose selector is in no form is one notice and left out; whether an
    /// <c>asset:</c> names an archetype is the lint's (it reads the asset table).</summary>
    private static List<KitHideRule> ReadHide(LookConfigReader r, string file, JsonArray arr, string p)
    {
        var rules = new List<KitHideRule>();
        for (var i = 0; i < arr.Count; i++)
        {
            var rp = $"{p}[{i}]";
            var i0 = i;
            if (Row(r, file, rp, () =>
                {
                    var o = r.Obj(arr[i0], rp);
                    r.OnlyKnown(o, rp, "hider", "hides");
                    var hider = r.Str(r.Required(o, "hider", rp), rp + ".hider");
                    var hides = r.StrList(r.Required(o, "hides", rp), rp + ".hides");
                    if (hides.Count == 0) throw new FormatException($"{rp}.hides: a rule hides at least one selector");
                    foreach (var sel in hides.Prepend(hider))
                        if (HideSelectorError(sel) is { } why) throw new FormatException($"{rp}: {why}");
                    return new KitHideRule(hider, hides, null);
                }) is { } rule)
                rules.Add(rule);
        }
        return rules;
    }

    /// <summary>Why a hide selector is in no form, or null: <c>group:</c>, <c>piece:</c>, <c>holster:</c> (back or hip)
    /// or <c>asset:&lt;id&gt;[@up|@down]</c>.</summary>
    internal static string? HideSelectorError(string sel)
    {
        var prefix = HidePrefixes.FirstOrDefault(x => sel.StartsWith(x, StringComparison.Ordinal));
        if (prefix is null || sel.Length == prefix.Length)
            return $"'{sel}' is not group:<name>, piece:<id>, asset:<id>[@state] or holster:<point>";
        var rest = sel[prefix.Length..];
        if (prefix == "holster:" && rest is not ("back" or "hip")) return $"'{sel}': a holster point is back or hip";
        if (prefix == "asset:" && rest.IndexOf('@') is var at && at >= 0
            && (at == 0 || GearGrammar.IndexOf(GearLayersConfig.States, rest[(at + 1)..]) < 0))
            return $"'{sel}': an asset's state is @up or @down";
        return null;
    }

    private static LayerBudgets ReadBudgets(LookConfigReader r, JsonObject o)
    {
        const string p = "budgets";
        r.OnlyKnown(o, p, "lookShare", "lookShareH");
        if (o.ContainsKey("lookShareH"))
            r.Notice($"{p}.lookShareH: not written: the LOD-H gates live in LodHBudgetTests (AR2b, from JF's budgets.json; " +
                     "RA fix 19), so this key is ignored");
        var d = LayerBudgets.Defaults.LookShare;
        if (!o.TryGetPropertyValue("lookShare", out var ls)) return LayerBudgets.Defaults;
        var share = r.Obj(ls, p + ".lookShare");
        r.OnlyKnown(share, p + ".lookShare", "shells", "relief", "sil");
        IReadOnlyList<int> Levels(string key, IReadOnlyList<int> fallback)
        {
            if (!share.TryGetPropertyValue(key, out var n)) return fallback;
            var list = r.IntList(n, $"{p}.lookShare.{key}");
            if (list.Count != 3 || list.Any(x => x < 0))
                throw new FormatException($"{p}.lookShare.{key}: three vertex counts, LOD0, LOD1, LOD2, each 0 or more");
            return list;
        }
        return new LayerBudgets(new LookShare(Levels("shells", d.Shells), Levels("relief", d.Relief), Levels("sil", d.Sil)), null);
    }

    private static HolsterWearRow ReadHolsterWear(LookConfigReader r, JsonObject o)
    {
        r.OnlyKnown(o, "holsterWear", "back", "hip");
        var d = HolsterWearRow.Defaults;
        return new HolsterWearRow(o.TryGetPropertyValue("back", out var b) ? r.Str(b, "holsterWear.back") : d.Back,
                                  o.TryGetPropertyValue("hip", out var h) ? r.Str(h, "holsterWear.hip") : d.Hip);
    }

    // ---- the outfit files and the fit files ------------------------------------------------------------------------

    /// <summary>One slot's outfits, each read by <see cref="ReadOutfit"/>; a broken outfit is one notice and left out.</summary>
    private static Dictionary<string, OutfitRow> ReadOutfits(LookConfigReader r, string file, string slot, JsonObject rows, string p, bool raceOnly)
    {
        var outfits = new Dictionary<string, OutfitRow>(StringComparer.Ordinal);
        foreach (var (id, node) in r.Entries(rows))
            if (Row(r, file, $"{p}.{id}", () => ReadOutfit(r, file, slot, id, node, $"{p}.{id}", raceOnly)) is { } row)
                outfits[id] = row;
        return outfits;
    }

    /// <summary>
    /// One outfit (spec 3.8.19.2's outfit row). Wear entries keep D171's two key lists apart (placement free, geometry an
    /// override counted against the one-off cap), so the count can never miss one; a key in neither list is one notice
    /// and ignored. It carries no <c>weight</c> and no <c>signature</c>: either is an unknown key, loudly.
    /// </summary>
    private static OutfitRow ReadOutfit(LookConfigReader r, string file, string slot, string id, JsonNode? n, string p, bool raceOnly)
    {
        var o = r.Obj(n, p);
        r.OnlyKnown(o, p, "baseMaterial", "armSplayDeg", "idiom", "races", "wear", "steps", "variants", "idiomOverrides");
        var baseMaterial = r.Str(r.Required(o, "baseMaterial", p), p + ".baseMaterial");
        var idiom = r.Str(r.Required(o, "idiom", p), p + ".idiom");
        double? splay = null;
        if (o.TryGetPropertyValue("armSplayDeg", out var sn))
        {
            if (slot != "chestplate") throw new FormatException($"{p}.armSplayDeg: the arm splay is a chest outfit's only");
            splay = r.Num(sn, p + ".armSplayDeg");
            // Row FX-5 (audit S3-034): the splay is the arms' rest angle out from the torso, so it must be a pose a body can
            // take: never negative (the arm would rest inside the torso) and under 90 (at 90 the arm stands level, no
            // longer a rest). A number outside that is a broken outfit, refused by name like any other broken key; a
            // missing one is said where the outfit is composed (GearLook.ChestSplay), never read as 0.
            if (!double.IsFinite(splay.Value) || splay.Value is < 0 or >= 90)
                throw new FormatException($"{p}.armSplayDeg: {splay.Value} is no rest splay (degrees out from the torso, 0 to under 90)");
        }
        var races = o.TryGetPropertyValue("races", out var rn) ? r.StrList(rn, p + ".races") : null;
        if (races is not null && !raceOnly)
            throw new FormatException($"{p}.races: a race-only outfit lives in its people's fit file (D180)");
        var wear = o.TryGetPropertyValue("wear", out var wn) ? Wears(r, wn, p + ".wear") : [];
        var steps = new Dictionary<int, OutfitStep>();
        if (o.TryGetPropertyValue("steps", out var stn))
            foreach (var (key, step) in r.Entries(r.Obj(stn, p + ".steps")))
            {
                var sp = $"{p}.steps.{key}";
                if (key is not ("2" or "3" or "4")) throw new FormatException($"{sp}: a step is \"2\", \"3\" or \"4\" (step 1 is wear)");
                var so = r.Obj(step, sp);
                r.OnlyKnown(so, sp, "add", "remove", "set");
                steps[int.Parse(key, System.Globalization.CultureInfo.InvariantCulture)] = new OutfitStep(
                    so.TryGetPropertyValue("add", out var a) ? Wears(r, a, sp + ".add") : [],
                    so.TryGetPropertyValue("remove", out var rm) ? r.StrList(rm, sp + ".remove") : [],
                    so.TryGetPropertyValue("set", out var st) ? Sets(r, st, sp + ".set") : new Dictionary<string, JsonObject>(StringComparer.Ordinal));
            }
        var variants = new List<OutfitVariant>();
        if (o.TryGetPropertyValue("variants", out var vn))
            variants = r.List(vn, p + ".variants", (vv, vp) =>
            {
                var vo = r.Obj(vv, vp);
                r.OnlyKnown(vo, vp, "id", "minStep", "add", "remove", "set");
                var minStep = vo.TryGetPropertyValue("minStep", out var ms) ? r.Int(ms, vp + ".minStep") : 1;
                if (minStep is < GearGrammar.MinTier or > GearGrammar.MaxTier) throw new FormatException($"{vp}.minStep: a step 1-4");
                return new OutfitVariant(r.Str(r.Required(vo, "id", vp), vp + ".id"), minStep,
                    vo.TryGetPropertyValue("add", out var a) ? Wears(r, a, vp + ".add") : [],
                    vo.TryGetPropertyValue("remove", out var rm) ? r.StrList(rm, vp + ".remove") : [],
                    vo.TryGetPropertyValue("set", out var st) ? Sets(r, st, vp + ".set") : new Dictionary<string, JsonObject>(StringComparer.Ordinal));
            });
        var overrides = new Dictionary<string, IReadOnlyDictionary<int, string>>(StringComparer.Ordinal);
        if (o.TryGetPropertyValue("idiomOverrides", out var ion))
            foreach (var (edge, tiers) in r.Entries(r.Obj(ion, p + ".idiomOverrides")))
            {
                var ep = $"{p}.idiomOverrides.{edge}";
                if (!GearGrammar.EdgeTakesModules(edge)) throw new FormatException($"{ep}: \"{edge}\" is no edge class that takes a kit");
                var byTier = new Dictionary<int, string>();
                foreach (var (tier, kit) in r.Entries(r.Obj(tiers, ep)))
                {
                    if (!SelectorParser.TryTier(tier, out var t)) throw new FormatException($"{ep}.{tier}: a tier \"1\"-\"4\"");
                    byTier[t] = r.Str(kit, $"{ep}.{tier}");
                }
                overrides[edge] = byTier;
            }
        return new OutfitRow(slot, id, baseMaterial, splay, idiom, races, wear, steps, variants, overrides, file);
    }

    private static IReadOnlyList<WearEntry> Wears(LookConfigReader r, JsonNode? n, string p)
        => r.List(n, p, (en, ep) =>
        {
            var e = r.Obj(en, ep);
            var asset = r.Str(r.Required(e, "asset", ep), ep + ".asset");
            var (placement, geometry) = Split(r, e, ep, "asset");
            return new WearEntry(asset, placement, geometry);
        });

    private static IReadOnlyDictionary<string, JsonObject> Sets(LookConfigReader r, JsonNode? n, string p)
    {
        var sets = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var (asset, keys) in r.Entries(r.Obj(n, p)))
        {
            var (placement, geometry) = Split(r, r.Obj(keys, $"{p}.{asset}"), $"{p}.{asset}", null);
            var all = (JsonObject)placement.DeepClone();
            foreach (var (k, v) in geometry) all[k] = v?.DeepClone();
            sets[asset] = all;
        }
        return sets;
    }

    /// <summary>A wear entry's or a set's keys, split into D171's placement keys and geometry overrides; any other key
    /// is one notice and ignored. Coverage selectors are checked in the one grammar here.</summary>
    private static (JsonObject Placement, JsonObject Geometry) Split(LookConfigReader r, JsonObject e, string p, string? identity)
    {
        var placement = new JsonObject();
        var geometry = new JsonObject();
        foreach (var (key, value) in e)
        {
            if (LookConfigReader.IsProse(key) || key == identity) continue;
            if (GearLayersConfig.PlacementKeys.Contains(key))
            {
                if (key is "cover" or "coverAdd") Selectors(r, value, $"{p}.{key}");
                placement[key] = value?.DeepClone();
            }
            else if (GearLayersConfig.GeometryKeys.Contains(key)) geometry[key] = value?.DeepClone();
            else r.Notice($"{p}.{key}: unknown key (neither a placement key nor a geometry override, D171), ignored");
        }
        return (placement, geometry);
    }

    /// <summary>A people's swaps (<c>details</c>): <c>pattern:&lt;id&gt;</c> to <c>pattern:&lt;id&gt;</c>, or
    /// <c>module:&lt;id&gt;.&lt;variant&gt;</c> to the same form; a swap across the two kinds is one notice.</summary>
    private static Dictionary<string, string> ReadSwaps(LookConfigReader r, string file, JsonObject o)
    {
        var swaps = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (from, node) in r.Entries(o))
        {
            var p = "details." + from;
            if (Row(r, file, p, () =>
                {
                    var to = r.Str(node, p);
                    var kind = SwapPrefixes.FirstOrDefault(x => from.StartsWith(x, StringComparison.Ordinal));
                    if (kind is null || !to.StartsWith(kind, StringComparison.Ordinal) || from.Length == kind.Length || to.Length == kind.Length)
                        throw new FormatException($"{p}: a swap is pattern:<id> to pattern:<id>, or module:<id>.<variant> to module:<id>.<variant>");
                    return to;
                }) is { } to)
                swaps[from] = to;
        }
        return swaps;
    }

    /// <summary>
    /// A people's fit (spec 3.8.16, 3.8.19.2): by RULES, each rule read on its own, so one broken keep-out is one notice
    /// and that rule left out, never the whole people. Revision 3's <c>family</c>, <c>asBuilt</c> and <c>holster</c> are
    /// read as revision 3 types them (<see cref="KitRaceFit"/>; RA fix 9), with KitCatalog's own grammar rule for the
    /// holster (a point moves between back and hip only); the names they hold are checked by the kit's race lints,
    /// which already read the same blocks.
    /// </summary>
    private static RaceLayerFit ReadFit(LookConfigReader r, string file, string race, JsonObject o,
                                        IReadOnlyDictionary<string, string> swaps,
                                        IReadOnlyDictionary<string, IReadOnlyDictionary<string, OutfitRow>> outfits)
    {
        const string p = "fit";
        r.OnlyKnown(o, p, "family", "substitute", "reseat", "dress", "keepOuts", "footCover", "hide", "asBuilt", "holster");
        var family = Row(r, file, p + ".family", () =>
        {
            var map = o.TryGetPropertyValue("family", out var fn) ? r.StrMap(fn, p + ".family") : new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (k, v) in map)
                if (!k.Contains('.') || !v.Contains('.'))
                    throw new FormatException($"{p}.family: '{k}': '{v}' draws \"<slot>.<family>\" as \"<slot>.<family>\" (spec 3.1.12)");
            return map;
        }) ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var substitute = new List<StratumSubstitute>();
        if (o.TryGetPropertyValue("substitute", out var subn))
            for (var i = 0; i < r.Arr(subn, p + ".substitute").Count; i++)
            {
                var sp = $"{p}.substitute[{i}]";
                var node = subn!.AsArray()[i];
                if (Row(r, file, sp, () =>
                    {
                        var so = r.Obj(node, sp);
                        r.OnlyKnown(so, sp, "stratum", "at", "to", "place");
                        var stratum = Closed(r, r.Required(so, "stratum", sp), sp + ".stratum", GearGrammar.Strata);
                        return new StratumSubstitute(stratum, Selectors(r, r.Required(so, "at", sp), sp + ".at"),
                                                     r.NullableStr(r.RequiredKey(so, "to", sp), sp + ".to"),
                                                     so.TryGetPropertyValue("place", out var pl) ? (JsonObject)r.Obj(pl, sp + ".place").DeepClone() : null);
                    }) is { } s)
                    substitute.Add(s);
            }
        var reseat = o.TryGetPropertyValue("reseat", out var rsn) ? Row(r, file, p + ".reseat", () => r.Str(rsn, p + ".reseat")) : null;
        var dress = new Dictionary<string, IdiomDress>(StringComparer.Ordinal);
        if (o.TryGetPropertyValue("dress", out var dn))
            foreach (var (idiom, calls) in r.Entries(r.Obj(dn, p + ".dress")))
            {
                var dp = $"{p}.dress.{idiom}";
                if (Row(r, file, dp, () =>
                    {
                        var co = r.Obj(calls, dp);
                        r.OnlyKnown(co, dp, "sil3", "sig4");
                        return new IdiomDress(co.TryGetPropertyValue("sil3", out var s3) ? Entries(r, s3, dp + ".sil3") : [],
                                              co.TryGetPropertyValue("sig4", out var s4) ? Entries(r, s4, dp + ".sig4") : []);
                    }) is { } d)
                    dress[idiom] = d;
            }
        var keepOuts = new List<FitKeepOut>();
        if (o.TryGetPropertyValue("keepOuts", out var kn))
        {
            var arr = r.Arr(kn, p + ".keepOuts");
            for (var i = 0; i < arr.Count; i++)
            {
                var kp = $"{p}.keepOuts[{i}]";
                var node = arr[i];
                if (Row(r, file, kp, () =>
                    {
                        var ko = r.Obj(node, kp);
                        r.OnlyKnown(ko, kp, "of", "pad", "mode", "strata", "yieldDeg");
                        var of = r.Str(r.Required(ko, "of", kp), kp + ".of");
                        if (KeepOutPrefixes.FirstOrDefault(x => of.StartsWith(x, StringComparison.Ordinal)) is not { } px || of.Length == px.Length)
                            throw new FormatException($"{kp}.of: \"{of}\" is not part:<id>, group:<name> or piece:<id>");
                        var mode = Closed(r, r.Required(ko, "mode", kp), kp + ".mode", GearLayersConfig.KeepOutModes);
                        var strata = ko.TryGetPropertyValue("strata", out var stn) ? r.StrList(stn, kp + ".strata") : null;
                        foreach (var s in strata ?? []) Closed(r, JsonValue.Create(s), kp + ".strata", GearGrammar.Strata);
                        (double, double)? yd = null;
                        if (ko.TryGetPropertyValue("yieldDeg", out var yn))
                        {
                            if (mode != "yield") throw new FormatException($"{kp}.yieldDeg: only a yield keep-out turns children");
                            var pair = Pair(r, yn, kp + ".yieldDeg");
                            yd = (pair.A, pair.B);
                        }
                        else if (mode == "yield") throw new FormatException($"{kp}: a yield keep-out names its yieldDeg [out, back]");
                        return new FitKeepOut(of, NonNegative(r, r.Required(ko, "pad", kp), kp + ".pad"), mode, strata, yd);
                    }) is { } k)
                    keepOuts.Add(k);
            }
        }
        var footCover = o.TryGetPropertyValue("footCover", out var fcn)
            ? Row(r, file, p + ".footCover", () => Closed(r, fcn, p + ".footCover", GearLayersConfig.FootCovers)) ?? "whole"
            : "whole";
        var hide = o.TryGetPropertyValue("hide", out var hn) ? ReadHide(r, file, r.Arr(hn, p + ".hide"), p + ".hide") : [];
        var asBuilt = o.TryGetPropertyValue("asBuilt", out var abn) ? Row(r, file, p + ".asBuilt", () => r.StrList(abn, p + ".asBuilt")) ?? [] : [];
        var holster = Row(r, file, p + ".holster", () =>
        {
            var map = o.TryGetPropertyValue("holster", out var hon) ? r.StrMap(hon, p + ".holster") : new Dictionary<string, string>(StringComparer.Ordinal);
            // KitCatalog.ReadRaceFit's rule, kept word for word (the block moves from humanoid-kit.json unchanged, AR6).
            foreach (var (from, to) in map)
                if (from is not ("back" or "hip") || to is not ("back" or "hip"))
                    throw new FormatException($"{p}.holster: '{from}': '{to}' moves a holster point between back and hip only");
            return map;
        }) ?? new Dictionary<string, string>(StringComparer.Ordinal);
        return new RaceLayerFit(race, family, substitute, reseat, dress, keepOuts, footCover, hide, asBuilt, holster, swaps, outfits, file);
    }

    /// <summary>A list of idiom entries (an idiom's or a dress's <c>sil3</c>/<c>sig4</c>): each a ModuleCall in the one
    /// shape, or an asset entry <c>{ "asset", "slot", ...placement }</c>.</summary>
    private static IReadOnlyList<IdiomEntry> Entries(LookConfigReader r, JsonNode? n, string p)
        => r.List(n, p, (en, ep) =>
        {
            var e = r.Obj(en, ep);
            if (e.ContainsKey("asset"))
            {
                r.Str(e["asset"], ep + ".asset");
                return new IdiomEntry(null, (JsonObject)e.DeepClone());
            }
            return new IdiomEntry(SelectorParser.ParseCall(e, out var why) ?? throw new FormatException($"{ep}: {why}"), null);
        });

    // ---- small readers -----------------------------------------------------------------------------------------------

    /// <summary>Runs one row's reader; a broken row is ONE notice naming its path and null (the row left out, so the
    /// composer meets an unknown id and draws the marked placeholder, D21).</summary>
    private static T? Row<T>(LookConfigReader r, string file, string path, Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or InvalidOperationException)
        {
            var why = e.Message.StartsWith(file + " ", StringComparison.Ordinal) ? e.Message[(file.Length + 1)..] : e.Message;
            r.Notice($"{path}: invalid ({why}), so it is left out and what names it draws the marked placeholder (D21)");
            return null;
        }
    }

    private static string Closed(LookConfigReader r, JsonNode? n, string p, IReadOnlyList<string> words)
    {
        var w = r.Str(n, p);
        return GearGrammar.IndexOf(words, w) >= 0 ? w : throw new FormatException($"{p}: \"{w}\" is not one of {string.Join(", ", words)}");
    }

    private static double NonNegative(LookConfigReader r, JsonNode? n, string p)
        => r.Num(n, p) is var v && v >= 0 ? v : throw new FormatException($"{p}: a size is 0 or more");

    private static double Positive(LookConfigReader r, JsonNode? n, string p)
        => r.Num(n, p) is var v && v > 0 ? v : throw new FormatException($"{p}: a positive number");

    private static (double A, double B) Pair(LookConfigReader r, JsonNode? n, string p)
    {
        var a = r.Arr(n, p);
        if (a.Count != 2) throw new FormatException($"{p}: two numbers");
        return (r.Num(a[0], p + "[0]"), r.Num(a[1], p + "[1]"));
    }

    /// <summary>An arc: <c>"all"</c> (null) or [a0, a1] in degrees with a0 &lt; a1 and at most a full turn; spans past 360
    /// are kept as written (<c>[225, 405]</c>), and a0 &gt; a1 is an error (spec 3.8.19.2).</summary>
    private static (double, double)? Arc(LookConfigReader r, JsonNode? n, string p)
    {
        if (n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String)
            return r.Str(n, p) == "all" ? null : throw new FormatException($"{p}: an arc is \"all\" or [a0, a1] in degrees");
        var (a0, a1) = Pair(r, n, p);
        if (a0 >= a1 || a1 - a0 > 360) throw new FormatException($"{p}: [{LookConfigReader.F(a0)}, {LookConfigReader.F(a1)}] is not an ascending arc of at most 360 degrees");
        return (a0, a1);
    }

    /// <summary>A blob region's heights: numbers, or <c>"bottom"</c> first and <c>"apex"</c> last (a landmark word stays a
    /// word, never a sentinel number).</summary>
    private static (RegionBound, RegionBound) Heights(LookConfigReader r, JsonNode? n, string p)
    {
        var a = r.Arr(n, p);
        if (a.Count != 2) throw new FormatException($"{p}: [y0, y1]");
        RegionBound B(JsonNode? x, string word, string bp)
            => x is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String
                ? r.Str(x, bp) == word ? new RegionBound(0, word) : throw new FormatException($"{bp}: a height or \"{word}\"")
                : new RegionBound(r.Num(x, bp), null);
        var lo = B(a[0], "bottom", p + "[0]");
        var hi = B(a[1], "apex", p + "[1]");
        if (lo.Landmark is null && hi.Landmark is null && lo.Value >= hi.Value)
            throw new FormatException($"{p}: y0 must lie below y1");
        return (lo, hi);
    }

    /// <summary>(s, value) keys in ascending s, each s 0-1: a deltaKeys, relief or shape list.</summary>
    private static void Keys(LookConfigReader r, JsonNode? n, string p)
    {
        var keys = r.List(n, p, (kn, kp) => Pair(r, kn, kp));
        for (var i = 0; i < keys.Count; i++)
        {
            if (keys[i].A is < 0 or > 1) throw new FormatException($"{p}[{i}]: s is canonical, 0-1");
            if (i > 0 && keys[i].A <= keys[i - 1].A) throw new FormatException($"{p}[{i}]: keys run in ascending s");
        }
    }

    /// <summary>Coverage selectors, each parsed in the one grammar (<see cref="SelectorParser.ParseCover"/>); whether the
    /// name resolves and the span fits is the compiler's (T91).</summary>
    private static IReadOnlyList<string> Selectors(LookConfigReader r, JsonNode? n, string p)
    {
        var list = r.StrList(n, p);
        foreach (var sel in list)
            if (SelectorParser.ParseCover(sel, out var why) is null) throw new FormatException($"{p}: {why}");
        return list;
    }

    /// <summary>A list of ModuleCalls in the one shape (D172).</summary>
    private static void Calls(LookConfigReader r, JsonNode? n, string p)
        => r.List(n, p, (cn, cp) => SelectorParser.ParseCall(r.Obj(cn, cp), out var why) ?? throw new FormatException($"{cp}: {why}"));

    /// <summary>A bucket size <c>R+(dx,dy,dz)</c>, or null.</summary>
    internal static (double Dx, double Dy, double Dz)? ParseSize(string s)
    {
        if (!s.StartsWith("R+(", StringComparison.Ordinal) || !s.EndsWith(')')) return null;
        var parts = s[3..^1].Split(',');
        if (parts.Length != 3) return null;
        var v = new double[3];
        for (var i = 0; i < 3; i++)
            if (!double.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i]))
                return null;
        return (v[0], v[1], v[2]);
    }

    /// <summary>A name with its <c>.X</c> (a trailing segment, or a <c>.X.</c> inside a joint id such as <c>arm.X.0</c>)
    /// read as <paramref name="side"/>.</summary>
    internal static string SideOf(string name, string side)
    {
        if (name.EndsWith(".X", StringComparison.Ordinal)) return name[..^1] + side;
        var i = name.IndexOf(".X.", StringComparison.Ordinal);
        return i < 0 ? name : name[..(i + 1)] + side + name[(i + 2)..];
    }

    /// <summary>An arc mirrored left for right on an unsided host (theta to 360 - theta).</summary>
    private static (double, double)? Mirror((double A0, double A1)? arc)
        => arc is { } a ? (360 - a.A1, 360 - a.A0) : null;

    /// <summary>The region ids a group member names on one side: <c>.X</c> that side (both when the group is unsided),
    /// <c>.*</c> both, an unsided name itself.</summary>
    internal static IEnumerable<string> MemberIds(string member, string side)
    {
        if (member.EndsWith(".*", StringComparison.Ordinal))
            return [member[..^1] + "R", member[..^1] + "L"];
        if (member.EndsWith(".X", StringComparison.Ordinal))
            return side.Length == 0 ? [member[..^1] + "R", member[..^1] + "L"] : [member[..^1] + side];
        return [member];
    }

    /// <summary>The family word of a file name: what lies between the prefix and the extension
    /// (<c>gear-outfits-chest.json</c> gives <c>chest</c>).</summary>
    private static string Word(string file, string prefix)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        return stem.Length > prefix.Length ? stem[prefix.Length..] : "";
    }

    private void Collect(string file, LookConfigReader r)
    {
        foreach (var n in r.Notices) Notices.Add($"{file} {n}");
    }
}

/// <summary>
/// ROW W6: THE UNIT PASS OF THE LAYER FILES (relative bulk; PROPOSAL rev 2 3.3 "every step is a base fraction of the host
/// radius", 3.10, VAS 2.1). It runs on each file's parsed JSON BEFORE the row readers, so it is the one place a relative
/// literal exists: every thickness literal written <c>&lt;f&gt;r</c> (f times its host's radius) becomes its plan-unit
/// number, <c>round(f x radius x step, 6)</c>, in place, and each archetype's <c>host</c> word is taken off its row. The
/// readers, the lints, StrataPlacer and the builders then see the shapes and numbers a plan-unit file gives them, so a
/// value-preserving rewrite of the file moves no byte, and a new relative key needs no second reader anywhere.
///
/// WHY ROUND TO SIX DECIMALS. A fraction of a radius is not a short decimal (0.016 of a 0.0852 torso is 0.1878r), so the
/// product carries a few 1e-17 of binary noise; rounded to the micro-plan grid (1e-6 plan, about 1.5 micrometres at the
/// standard build, far under any LOD cell and under the W4 placement text's five decimals) it is the exact number the
/// plan-unit file wrote, and two machines read the same bits. The fractions are written with enough digits that the
/// rounded product is the plan number (RelativeBulkTests reads the whole file back against its plan-unit original).
///
/// WHAT IS A THICKNESS LITERAL (<see cref="RowKeys"/>, <see cref="StratumKeys"/>, <see cref="LayeringKeys"/>,
/// <see cref="KindKeys"/>): what a layer is BUILT at: an archetype's delta, deltaKeys, relief, shape, crown, thick,
/// standoff, raise and d, a lame's flare (a hang's flare is an angle and stays degrees), a head shell's <c>R+(...)</c>
/// terms; a stratum's delta and deltaMax, the step floor <c>layering.deltaMin</c>, the lame kind's flare bounds and the
/// drape kind's standoff. Everything else stays as written: gates and samplers (what a layer is JUDGED against: stackCap,
/// noFloat, sector, hideGrow, interAo; a gate that moved with the bulk could never fail), extents, and a free child's
/// parts and module params (gearScale's, D100 rule 4).
/// </summary>
internal sealed class BulkUnits
{
    /// <summary>The top-level key of gear-layers.json that declares the unit.</summary>
    public const string Key = "bulk";

    /// <summary>The one unit word.</summary>
    public const string Unit = "hostRadius";

    /// <summary>The micro-plan grid a resolved literal is rounded to (see the class remarks).</summary>
    public const int Decimals = 6;

    /// <summary>The thickness keys of an archetype row, a weight row and an outfit's geometry override (a subset of
    /// <see cref="GearLayersConfig.GeometryKeys"/>: <c>n1</c> is a count; <c>flare</c> is a thickness on a lame only).</summary>
    public static readonly IReadOnlyList<string> RowKeys =
        ["delta", "deltaKeys", "relief", "shape", "crown", "thick", "standoff", "raise", "d", "size", "flare"];

    /// <summary>A stratum row's thickness keys.</summary>
    public static readonly IReadOnlyList<string> StratumKeys = ["delta", "deltaMax"];

    /// <summary><c>layering</c>'s thickness key: the step floor (D117's, now a fraction like the steps it bounds).</summary>
    public static readonly IReadOnlyList<string> LayeringKeys = ["deltaMin"];

    /// <summary>The kind rows' thickness keys, by kind.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> KindKeys = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["lames"] = ["flareMin", "flareMax"],
        ["drape"] = ["standoff"],
    };

    private static readonly System.Text.RegularExpressions.Regex Relative =
        new(@"^-?(\d+(\.\d*)?|\.\d+)r$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private readonly string _reference;
    private readonly Dictionary<string, double> _radius;
    private readonly double _step;
    private readonly Dictionary<string, string> _hosts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _kinds = new(StringComparer.Ordinal);
    private readonly List<string> _absolute = new();
    private int _relative;

    private BulkUnits(string reference, Dictionary<string, double> radius, double step)
    {
        _reference = reference;
        _radius = radius;
        _step = step;
    }

    /// <summary>What this load resolved, for <see cref="GearLayersConfig.Bulk"/>.</summary>
    public BulkRow Row() => new(Unit, _reference, new Dictionary<string, double>(_radius, StringComparer.Ordinal), _step, _relative,
                                [.. _absolute], new Dictionary<string, string>(_hosts, StringComparer.Ordinal));

    /// <summary>
    /// gear-layers.json's pass: null for a file with no <c>bulk</c> block (its literals are plan units, as written). A
    /// broken block (another unit word, a reference with no radius, a radius that is no positive number) leaves EVERY
    /// literal unreadable, so it throws, and the loader turns it into the file's one warning (the layered armor off): a
    /// guessed unit would build every layer at a plausible wrong thickness. A broken literal or host is one notice on its
    /// row; the row reader then meets a word where it wants a number and leaves the row out (D21).
    /// </summary>
    public static BulkUnits? Read(LookConfigReader r, JsonObject root, double step)
    {
        if (!root.TryGetPropertyValue(Key, out var node)) return null;
        var o = r.Obj(node, Key);
        r.OnlyKnown(o, Key, "unit", "reference", "hostRadius");
        var unit = r.Str(r.Required(o, "unit", Key), Key + ".unit");
        if (unit != Unit) throw new InvalidDataException($"{Key}.unit: \"{unit}\" is not a unit this build reads ({Unit})");
        var radius = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (host, rn) in r.Entries(r.Obj(r.Required(o, "hostRadius", Key), Key + ".hostRadius")))
        {
            var v = r.Num(rn, $"{Key}.hostRadius.{host}");
            if (!(v > 0) || !double.IsFinite(v)) throw new InvalidDataException($"{Key}.hostRadius.{host}: a radius is a positive number");
            radius[host] = v;
        }
        var reference = r.Str(r.Required(o, "reference", Key), Key + ".reference");
        if (!radius.ContainsKey(reference)) throw new InvalidDataException($"{Key}.reference: \"{reference}\" has no hostRadius");
        var u = new BulkUnits(reference, radius, step);
        u.Rows(r, root);
        return u;
    }

    private void Rows(LookConfigReader r, JsonObject root)
    {
        if (root["strata"] is JsonObject strata)
            foreach (var (word, sn) in strata)
                if (!LookConfigReader.IsProse(word) && sn is JsonObject s)
                    foreach (var key in StratumKeys)
                        if (s.ContainsKey(key)) Put(s, key, Value(r, s[key], _reference, $"strata.{word}.{key}"));
        if (root["layering"] is JsonObject layering)
            foreach (var key in LayeringKeys)
                if (layering.ContainsKey(key)) Put(layering, key, Value(r, layering[key], _reference, $"layering.{key}"));
        if (root["kinds"] is JsonObject kinds)
            foreach (var (kind, keys) in KindKeys)
                if (kinds[kind] is JsonObject k)
                    foreach (var key in keys)
                        if (k.ContainsKey(key)) Put(k, key, Value(r, k[key], _reference, $"kinds.{kind}.{key}"));
        if (root["assets"] is not JsonObject assets) return;
        foreach (var (id, an) in assets)
        {
            if (LookConfigReader.IsProse(id) || an is not JsonObject a) continue;
            var p = "assets." + id;
            var kind = a["kind"] is JsonValue kv && kv.TryGetValue<string>(out var kw) ? kw : "";
            _kinds[id] = kind;
            string? host = null;
            if (a.TryGetPropertyValue("host", out var hn))
            {
                a.Remove("host");
                if (hn is JsonValue hv && hv.TryGetValue<string>(out var hw) && _radius.ContainsKey(hw)) host = hw;
                else r.Notice($"{p}.host: {hn?.ToJsonString() ?? "null"} is no host word of {Key}.hostRadius ({string.Join(", ", _radius.Keys)}), so its relative literals cannot resolve");
            }
            if (host is not null) _hosts[id] = host;
            Row(r, a, host, kind, p);
            if (a["byWeight"] is JsonObject bw)
                foreach (var (weight, wn) in bw)
                    if (!LookConfigReader.IsProse(weight) && wn is JsonObject w) Row(r, w, host, kind, $"{p}.byWeight.{weight}");
        }
    }

    /// <summary>
    /// The geometry overrides of an outfit or fit file's outfits (<c>outfits.&lt;slot&gt;.&lt;id&gt;</c>: wear entries,
    /// each step's and variant's adds and sets): each thickness key of an entry resolves through its ARCHETYPE's host,
    /// so an override is a relative row of the archetype it overrides ("overrides are relative rows", PLAN 2.1). A
    /// relative literal on an archetype that names no host is one notice (it cannot resolve, so the reader refuses it).
    /// </summary>
    public void ResolveOverrides(LookConfigReader r, string file, JsonObject outfits)
    {
        foreach (var (slot, sn) in outfits)
        {
            if (LookConfigReader.IsProse(slot) || sn is not JsonObject rows) continue;
            foreach (var (id, on) in rows)
            {
                if (LookConfigReader.IsProse(id) || on is not JsonObject o) continue;
                var p = $"{file} outfits.{slot}.{id}";
                void Entries(JsonNode? list, string lp)
                {
                    if (list is not JsonArray arr) return;
                    for (var i = 0; i < arr.Count; i++)
                        if (arr[i] is JsonObject e && e["asset"] is JsonValue av && av.TryGetValue<string>(out var asset))
                            Override(r, e, asset, $"{lp}[{i}]");
                }
                void Sets(JsonNode? sets, string sp)
                {
                    if (sets is not JsonObject so) return;
                    foreach (var (asset, en) in so)
                        if (!LookConfigReader.IsProse(asset) && en is JsonObject e) Override(r, e, asset, $"{sp}.{asset}");
                }
                Entries(o["wear"], p + ".wear");
                if (o["steps"] is JsonObject steps)
                    foreach (var (n, st) in steps)
                    {
                        if (st is not JsonObject step) continue;
                        Entries(step["add"], $"{p}.steps.{n}.add");
                        Sets(step["set"], $"{p}.steps.{n}.set");
                    }
                if (o["variants"] is JsonArray variants)
                    for (var i = 0; i < variants.Count; i++)
                        if (variants[i] is JsonObject v)
                        {
                            Entries(v["add"], $"{p}.variants[{i}].add");
                            Sets(v["set"], $"{p}.variants[{i}].set");
                        }
            }
        }
    }

    private void Override(LookConfigReader r, JsonObject entry, string asset, string p)
    {
        // The archetype by its id, or its .X row for a sided entry (cop.shoulder.R wears cop.shoulder.X).
        var key = _kinds.ContainsKey(asset) ? asset : GearLayersLint.ToX(asset);
        Row(r, entry, _hosts.GetValueOrDefault(key), _kinds.GetValueOrDefault(key) ?? "", p);
    }

    /// <summary>One row's thickness keys, resolved in place through <paramref name="host"/> (a keyed map's part key
    /// gives its own host).</summary>
    private void Row(LookConfigReader r, JsonObject row, string? host, string kind, string p)
    {
        foreach (var key in RowKeys)
        {
            if (!row.TryGetPropertyValue(key, out var v) || v is null) continue;
            var kp = p + "." + key;
            switch (key)
            {
                case "flare" when kind != "lames":
                    // A hang's flare is its angle off the host edge, in degrees: never a fraction of a radius.
                    if (IsRelative(v) || v is JsonObject fa && fa.Any(kv => IsRelative(kv.Value)))
                        r.Notice($"{kp}: a {kind}'s flare is an angle in degrees, never a fraction of a radius; it cannot resolve");
                    break;
                case "deltaKeys":
                    if (v is JsonObject dk)
                        foreach (var (part, keys) in dk)
                            if (!LookConfigReader.IsProse(part)) Keyed(r, keys, HostOfPart(r, part, kp), $"{kp}.{part}");
                    break;
                case "relief":
                    if (v is JsonObject rl)
                        foreach (var (part, named) in rl)
                            if (!LookConfigReader.IsProse(part) && named is JsonObject byName)
                            {
                                var ph = HostOfPart(r, part, kp);
                                foreach (var (name, keys) in byName)
                                    if (!LookConfigReader.IsProse(name)) Keyed(r, keys, ph, $"{kp}.{part}.{name}");
                            }
                    break;
                case "shape":
                    Keyed(r, v, host, kp);
                    break;
                case "size":
                    if (v is JsonValue sv && sv.TryGetValue<string>(out var text)) Put(row, key, Size(r, text, host, kp));
                    break;
                default:
                    if (v is JsonObject byAngle)
                    {
                        foreach (var angle in byAngle.Select(kv => kv.Key).ToList())
                            if (!LookConfigReader.IsProse(angle)) Put(byAngle, angle, Value(r, byAngle[angle], host, $"{kp}.{angle}"));
                    }
                    else Put(row, key, Value(r, v, host, kp));
                    break;
            }
        }
    }

    /// <summary>An (s, value) key list's values, resolved in place.</summary>
    private void Keyed(LookConfigReader r, JsonNode? keys, string? host, string p)
    {
        if (keys is not JsonArray arr) return;
        for (var i = 0; i < arr.Count; i++)
            if (arr[i] is JsonArray k && k.Count == 2 && Value(r, k[1], host, $"{p}[{i}]") is var nv && !ReferenceEquals(nv, k[1])) k[1] = nv;
    }

    /// <summary>A head shell's <c>R+(dx,dy,dz)</c>, each term resolved; written back with at least three decimals so a
    /// plan-unit size reads back as its own text (<c>R+(0.040,0.050,0.050)</c>).</summary>
    private JsonNode Size(LookConfigReader r, string text, string? host, string p)
    {
        var t = text.Replace(" ", "", StringComparison.Ordinal);
        if (!t.StartsWith("R+(", StringComparison.Ordinal) || !t.EndsWith(')')) return JsonValue.Create(text)!;
        var terms = t[3..^1].Split(',');
        if (!terms.Any(x => Relative.IsMatch(x)))
        {
            if (terms.Any(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d != 0))
                _absolute.Add(p);
            return JsonValue.Create(text)!;
        }
        var outTerms = new string[terms.Length];
        for (var i = 0; i < terms.Length; i++)
        {
            var node = Value(r, JsonValue.Create(terms[i]), host, $"{p}[{i}]");
            outTerms[i] = node is JsonValue nv && nv.TryGetValue<double>(out var d)
                ? d.ToString("0.000######", System.Globalization.CultureInfo.InvariantCulture) : terms[i];
        }
        return JsonValue.Create("R+(" + string.Join(",", outTerms) + ")")!;
    }

    /// <summary>Writes a resolved literal back, only when it IS a new node: the kept node is already its row's child, and
    /// System.Text.Json refuses a node a second parent (even its own slot).</summary>
    private static void Put(JsonObject o, string key, JsonNode? value)
    {
        if (!ReferenceEquals(o[key], value)) o[key] = value;
    }

    private static bool IsRelative(JsonNode? v) => v is JsonValue jv && jv.TryGetValue<string>(out var s) && Relative.IsMatch(s);

    /// <summary>
    /// One literal: a relative word becomes <c>round(f x radius x step, 6)</c> (a negative one, a shape, is not stepped:
    /// see the body); a plain number is kept (plan units, read
    /// as written) and, unless it is 0 (unit-free), listed for the lint; anything else is kept for the row reader to
    /// judge. A relative word with no host is one notice and kept as written, so the row reader refuses the row loudly.
    /// </summary>
    private JsonNode? Value(LookConfigReader r, JsonNode? v, string? host, string p)
    {
        if (v is not JsonValue jv) return v;
        if (jv.TryGetValue<string>(out var s) && Relative.IsMatch(s))
        {
            if (host is null || !_radius.TryGetValue(host, out var radius))
            {
                r.Notice($"{p}: \"{s}\" is a fraction of a host radius, but its row names no host of {Key}.hostRadius, so it cannot resolve");
                return v;
            }
            var f = double.Parse(s[..^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
            _relative++;
            // A NEGATIVE literal is a shape, never a step: it pulls a shell in or down (the straw hat's flat crown,
            // R+(..,-1.139r,..); the great helm's raise, sat on the gorget). A step is a thickness added outward, so only it
            // takes the bulk row; scaled too, a thinned catalog would raise the great helm and swell the hat's crown.
            var scale = f < 0 ? 1.0 : _step;
            return JsonValue.Create(Math.Round(f * radius * scale, Decimals, MidpointRounding.AwayFromZero));
        }
        if (jv.GetValueKind() == System.Text.Json.JsonValueKind.Number && jv.TryGetValue<double>(out var d) && d != 0)
            _absolute.Add(p);
        return v;
    }

    /// <summary>A keyed map's part key as its host word: the part with its side taken off (<c>arm.X</c> is <c>arm</c>,
    /// <c>leg.R</c> is <c>leg</c>), or null (one notice) when no radius is declared for it.</summary>
    private string? HostOfPart(LookConfigReader r, string part, string p)
    {
        var host = part;
        foreach (var side in new[] { ".X", ".R", ".L", ".*" })
            if (host.EndsWith(side, StringComparison.Ordinal)) host = host[..^side.Length];
        if (_radius.ContainsKey(host)) return host;
        r.Notice($"{p}.{part}: the part's host \"{host}\" has no {Key}.hostRadius, so its relative literals cannot resolve");
        return null;
    }
}
