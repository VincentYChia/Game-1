using System.Text.Json.Nodes;
using Game1.Core.Looks.Modifiers;

namespace Game1.Core.Looks;

/// <summary>
/// The worn (armor) adapter of the modifier stack (VS3a; FOLD_IN 3.5's "Armor wiring" row; PLAN row W7, 2.6's
/// <c>LayerStack</c> ledger entry): it folds the item's facts (tier, grade, lent elements, weight) into the LAYERED
/// outfit's purposes and reads back, per placed instance, the purpose interface values the composer and the detail
/// evaluators consume. The composer calls it ONCE per outfit, after every layer is placed and sealed
/// (<see cref="GearLayers.Compose"/>'s implementing half, <c>LayeredComposer.Outfit</c>), mirroring H3's
/// <see cref="Held.HeldStack"/>, which this file is modelled on line for line so the two domains never drift apart
/// (the audit's "worn and held keep two copies ... W7's LayerStack would be the third" is why F9 built the ONE
/// <see cref="Game1.Core.Looks.ItemFacts"/> reading both now share).
///
/// WHY AN ADAPTER, NOT ROWS IN THE COMPOSER: tier, grade and element act on finish and effects through ONE stack
/// (VAS 4; PROPOSAL 4.6), shared with held and creatures, so a plate's cut-line rung moves by the SAME
/// <c>tier.finish.t3</c> row that moves a held guard's terminal rung. The composer never reads a tier for a shape it
/// can get from the stack, and the stack never sees an item id for a look (PLAN_DELTA 3).
///
/// THE KINDS ARE L1 DESIGN FAMILIES, ONE PER ARCHETYPE (FOLD_IN 562; VAS 3.1): every archetype of
/// <c>gear-layers.json</c> registers one family (<see cref="FamilyId"/>: <c>layer.&lt;archetypeId&gt;</c>, the
/// archetype's own id, global across every gear file per spec 3.8.19.1), declaring its PURPOSE's interface at the
/// IDENTITY base (a count 0, a ratio or bulk fraction 1) and implementing it one to one. So a row written for a
/// purpose (<c>offset-plate</c>, <c>cop</c>, <c>lames</c>, ...) reaches every archetype of that purpose with no
/// per-archetype authoring, and the archetype's own row is what a rung count indexes: tier acts relative to the
/// family's own profile (VAS 4.3), never on bulk (<c>step</c>, <c>crown</c> stay the weight row's and the one
/// armor-domain row's alone, PLAN_DELTA row F3's "tier never does").
///
/// THE PURPOSE, BY DEFAULT BY KIND, OVERRIDABLE BY DATA (<see cref="PurposeOf"/>): most archetypes need no authoring
/// at all, because their <see cref="GearGrammar.LayerKinds"/> word already names a purpose one to one (a
/// <c>lames</c> archetype is the <c>lames</c> purpose); an archetype that wants a DIFFERENT purpose of the same kind
/// (a forearm splint band, <c>splints</c> rather than plain <c>lames</c>; a thigh tile apron, <c>tiles</c> rather
/// than plain <c>hang</c>) names it with one key, <c>"purpose"</c>, in its own row (<see cref="Archetype.Geometry"/>
/// already carries arbitrary untyped keys for exactly this: "a new kind's key must not need a new record"). No C#
/// change ever reaches a future permutation (PLAN_DELTA section 3, the owner's modularity rule).
///
/// INERT FIRST (FOLD_IN VS3a's done-when): with no input (no catalog or no facts) the result is the identity, every
/// shipped archetype has no cut-line ladder entry of its own stack reading, and the composer's instances carry no
/// <see cref="LayerInstance.StackValues"/> at all, so the shipped outfits and their typed <c>armor-dump</c> sentences
/// are byte-equal with or without the stack.
/// </summary>
public static class LayerStack
{
    /// <summary>The purpose a layer kind implies when the archetype names none of its own (VAS's purposes table,
    /// <c>visual-designs.json</c>): the ten kinds (<see cref="GearGrammar.LayerKinds"/>) in order, each to the one
    /// purpose it draws by default. <c>shell</c> and <c>patch</c> are both the body's thin offset plate; the rest are
    /// one to one with the kind's own word.</summary>
    private static readonly IReadOnlyDictionary<string, string> DefaultPurpose = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["shell"] = "offset-plate",
        ["patch"] = "offset-plate",
        ["cop"] = "cop",
        ["lames"] = "lames",
        ["hang"] = "cascade",
        ["headShell"] = "head-shell",
        ["band"] = "band",
        ["strap"] = "strap",
        ["drape"] = "drape",
        [GearGrammar.PaintKind] = "suit",
    };

    /// <summary>The key an archetype's own row names its purpose with, when it wants one other than
    /// <see cref="DefaultPurpose"/>'s (a splint band, a tile apron, a plaque or a connector: VAS's purposes beyond the
    /// ten kind words). Read from <see cref="Archetype.Geometry"/>, never from a weight row (the purpose is the
    /// archetype's own design, never a per-weight choice).</summary>
    public const string PurposeKey = "purpose";

    /// <summary>The purpose <paramref name="a"/> implements: its own <see cref="PurposeKey"/> row when it has one,
    /// else its kind's default. Null for a kind with no default and no override (none today: every
    /// <see cref="GearGrammar.LayerKinds"/> word has one).</summary>
    public static string? PurposeOf(Archetype a)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (a.Geometry[PurposeKey] is JsonValue v && v.TryGetValue<string>(out var own) && own.Length > 0) return own;
        return DefaultPurpose.TryGetValue(a.Kind, out var byKind) ? byKind : null;
    }

    /// <summary>The design-family id of one archetype: <c>layer.&lt;archetypeId&gt;</c>. The archetype id is already
    /// global (spec 3.8.19.1: "an id defined twice is an error"), so no chassis or namespace split is needed the way
    /// held's shared-kind id needs one (H3; request MG-S2.H9b-2).</summary>
    public static string FamilyId(string archetypeId) => "layer." + archetypeId;

    /// <summary>The generator word every layer-kind family names, so the duplicate lint compares layer families only
    /// with layer families.</summary>
    public const string Generator = "gen:layerKind";

    /// <summary>The template id of one outfit's component set.</summary>
    public static string TemplateId(string lookKey) => "layer." + lookKey;

    /// <summary>
    /// The domain registry (mirrors <see cref="Held.HeldStack.RegistriesFor"/>): one family per archetype whose
    /// purpose (<see cref="PurposeOf"/>) the catalog's purpose table declares. <paramref name="purposes"/> is a
    /// catalog's purpose table (load the catalog once without registries to read it, then again with these; the
    /// purposes come from <c>visual-designs.json</c>, which does not depend on the registries). An archetype whose
    /// purpose the table does not carry registers nothing and is reached by no purpose row.
    /// </summary>
    public static Registries RegistriesFor(GearLayersConfig cfg, IReadOnlyDictionary<string, PurposeDecl> purposes)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(purposes);
        var reg = new Registries();
        foreach (var (id, a) in cfg.Assets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (PurposeOf(a) is not { } purpose || !purposes.TryGetValue(purpose, out var pd)) continue;
            var ps = new JsonObject();
            var impl = new JsonObject();
            foreach (var (name, ip) in pd.Interface.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                // Identity bases: a count rung from the family's plainest rung (0), a bulk or shape ratio relative to
                // the family's own (1) - the SAME convention HeldStack's RegistriesFor uses, so a reader of either
                // domain's identity base never has to ask which one it is in.
                var count = ip.Unit == ParamUnit.Count;
                ps[name] = new JsonObject
                {
                    ["base"] = count ? 0 : 1,
                    ["range"] = count ? new JsonArray(0, 8) : new JsonArray(0.05, 4),
                    ["unit"] = ParamDecl.Word(ip.Unit),
                    ["kind"] = ParamDecl.Word(ip.Kind),
                };
                impl[name] = name;
            }
            var row = new JsonObject
            {
                ["why"] = $"layer archetype {id} as an L1 design family of purpose {purpose} (LayerStack, VS3a)",
                ["purpose"] = purpose,
                ["generator"] = Generator,
                ["owner"] = "shared",
                ["version"] = 1,
                ["params"] = ps,
                ["implements"] = impl,
                ["read"] = "far",
            };
            reg.Families.Add((GearLayersConfig.LayersFile, FamilyId(id), row));
            reg.Kinds.Add(a.Kind);
        }
        return reg;
    }

    /// <summary>The layer stack's input: the catalog (loaded with <see cref="RegistriesFor"/>) and the item's facts
    /// (built from the item's fields through <see cref="Game1.Core.Looks.ItemFacts"/>, domain <c>"armor"</c>).</summary>
    public sealed record Input(ModifierCatalog Catalog, EntityFacts Facts);

    /// <summary>What the composer reads back: per placed piece id, the resolved interface values by name, the
    /// resolution's canonical text and its misses. Empty values for the identity.</summary>
    public sealed record Output(IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> ByPiece, string CanonicalText,
                                IReadOnlyList<string> Notices)
    {
        public static readonly Output Identity = new(new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal), "", []);

        /// <summary>A piece's resolved value of one interface parameter, or <paramref name="identity"/> when the
        /// piece's archetype has no family (no purpose) or the stack did not run.</summary>
        public double Of(string pieceId, string param, double identity)
            => ByPiece.TryGetValue(pieceId, out var v) && v.TryGetValue(param, out var x) ? x : identity;
    }

    /// <summary>
    /// Resolves the stack over one outfit's already-placed instances. Pure. An instance whose family the catalog does
    /// not hold (no purpose, or a catalog loaded without <see cref="RegistriesFor"/>) is left out of the component
    /// set, so it reads the identity. <paramref name="chosen"/> is (piece id, archetype id) in placement order; the
    /// piece id is the component name (it is globally unique per outfit, spec 4.8), the archetype id resolves the
    /// family through <paramref name="cfg"/> (the composer passes it so a side-resolved asset id, <c>cop.shoulder.R</c>,
    /// reads its unsided archetype row, <see cref="GearLayers.BaseOf"/>). Without a config no family can be named
    /// (a family id carries the archetype id the config owns), so every piece reads the identity.
    /// </summary>
    public static Output Resolve(string lookKey, IReadOnlyList<(string PieceId, string ArchetypeId)> chosen, Input? input,
                                 GearLayersConfig? cfg = null)
    {
        if (input is null) return Output.Identity;
        var comps = new List<ComponentDecl>();
        foreach (var (pieceId, archetypeId) in chosen)
        {
            if (cfg is null || !cfg.Assets.TryGetValue(archetypeId, out var arch)) continue;
            var id = FamilyId(archetypeId);
            if (!input.Catalog.Families.TryGetValue(id, out var fam)) continue;
            comps.Add(new ComponentDecl { Name = pieceId, Design = id, Purpose = fam.Purpose, Kind = arch.Kind });
        }
        if (comps.Count == 0) return Output.Identity;
        var tid = TemplateId(lookKey);
        var (set, errors) = ComponentSet.Build(tid, null,
            new Dictionary<string, TemplateDecl>(StringComparer.Ordinal) { [tid] = new TemplateDecl { Id = tid, Components = comps } }, input.Catalog);
        var notices = errors.Select(e => $"[looks] {lookKey}: layer stack: {e}").ToList();
        var r = Stack.Resolve(input.Facts, set, input.Catalog);
        var by = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
        foreach (var c in r.Components)
            by[c.Name] = new Dictionary<string, double>(c.Values, StringComparer.Ordinal);
        notices.AddRange(r.Misses.Select(m => $"[looks] {lookKey}: layer stack: {m}"));
        return new Output(by, r.CanonicalText, notices);
    }

    /// <summary>The rung a count parameter names: its resolved value rounded half up (the fold works in reals; a
    /// ladder is indexed by whole rungs). Shared with <see cref="Held.HeldStack.Rung"/>'s rule.</summary>
    public static int Rung(double value) => (int)Math.Floor(value + 0.5);

    /// <summary>The tier outline channel (the row's own name): the resolved <c>cutLine</c> rung of one piece, or 0 for
    /// a piece the stack did not reach (the identity rung, W5's plainest).</summary>
    public static int CutLineRungOf(Output output, string pieceId) => Rung(output.Of(pieceId, "cutLine", 0));

    /// <summary>
    /// The channel's far end (the row's own phrase, "feeds the cutLine rung to W5's ladder"): one piece's cut-line
    /// edge on its own KIND's ladder (<c>gear-layers.json kinds.&lt;kind&gt;.cutLines</c>, read by
    /// <see cref="CutLines.Ladders"/>), at the resolved rung. The ladder's own KIND of family (one ladder shared by
    /// every archetype of that kind) is deliberately a different "family" than the modifier stack's own, per-archetype
    /// one (<see cref="FamilyId"/>): the stack gives the NUMBER, the kind's ladder gives the SHAPE. Null for a kind
    /// with no ladder (<see cref="CutLines.At"/>'s own rule; a straight edge).
    /// </summary>
    public static CutEdge? CutEdgeOf(Output output, LayerInstance instance, IReadOnlyDictionary<string, CutLineLadder> ladders,
                                     List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return CutLines.At(ladders, instance.Kind, CutLineRungOf(output, instance.PieceId), notices);
    }
}
