using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks.Modifiers;

namespace Game1.Core.Looks;

/// <summary>
/// The held adapter of the modifier stack (VS3h; FOLD_IN 3.5's "Held" row; PLAN 2.4's <c>HeldStack</c> row, H3): it
/// folds the item's facts (tier, tags, lent elements, material, grade, role) into the held PURPOSES of a composition
/// and reads back, per placed kind, the purpose interface values the composer consumes. The composer calls it ONCE,
/// after the slots' kinds are chosen and before any part is placed (<see cref="HeldGrammar.Compose"/>).
///
/// WHY AN ADAPTER, NOT ROWS IN THE COMPOSER: tier, element and rarity act on finish and effects through ONE stack
/// (VAS 4; PROPOSAL 4.6), shared with armor and creatures, so a held guard's terminal rung moves by the same
/// <c>tier.finish.t3</c> row that moves a hem's cut line. The composer never reads a tier for a shape it can get from
/// the stack, and the stack never sees an item id for a look (PLAN_DELTA 3).
///
/// THE KINDS ARE L1 DESIGN FAMILIES (FOLD_IN 562): every kind row whose slot has a purpose in the shared slot table
/// (<see cref="WeaponPartsConfig.PurposeOf"/>) registers one family (<see cref="FamilyId"/>: <c>held.&lt;chassis&gt;.&lt;slot&gt;.&lt;kind&gt;</c>
/// for a chassis kind, <c>held.&lt;purpose&gt;.&lt;kind&gt;</c> for a kind shared by purpose), declaring its
/// purpose's interface (the guard's taper, terminal and bevel; the end cap's terminal and bevel; the blade's bevel) at
/// the IDENTITY base (a ratio 1, a count 0) and implementing it one to one. So a row written for a purpose reaches
/// every kind of that purpose on every chassis with no per-kind authoring, and a kind's own ladder (its
/// <c>terminals</c>) is what a rung count indexes: tier acts relative to the kind's own profile (VAS 4.3).
///
/// INERT FIRST (FOLD_IN VS3h's done-when): with no input (no catalog or no facts) the result is the identity, every
/// shipped kind has no terminal ladder, and the values are read only where a ladder exists, so the shipped
/// compositions and their typed sentences are byte-equal with or without the stack.
/// </summary>
public static class HeldStack
{
    /// <summary>
    /// The design-family id of a held kind row: <c>held.bladed.guard.quillons</c> for a chassis kind (its chassis, then
    /// its key), <c>held.end-cap.knob</c> for a kind shared by purpose (the shared file's key is already its purpose).
    ///
    /// WHY THE CHASSIS IS IN THE ID (H6; request MG-S2.H9b-2 fix 1, review2 N-S2-14 (2)): a kind key names a slot and a
    /// word, and two chassis may each author a row under the same key for two different designs (the hafted haft's
    /// plain butt and the pole shaft's plain butt): they are two rows, so two families. Named by key alone, the second
    /// was refused as a duplicate design family and every catalog loaded with the held registries carried that error.
    /// VAS shares by purpose and design, never by name: a design that IS shared is written once in the shared file and
    /// keeps one family by purpose, whichever chassis places it.
    /// </summary>
    public static string FamilyId(string chassis, string kindKey)
        => chassis == WeaponPartsConfig.SharedChassis ? "held." + kindKey : "held." + chassis + "." + kindKey;

    /// <summary>The family of the row the composer places for <paramref name="kindKey"/> on <paramref name="chassis"/>
    /// (<see cref="WeaponPartsConfig.KindOf"/>: the chassis's own row, else the shared row of the slot's purpose), or
    /// null when no row serves it.</summary>
    public static string? FamilyOf(WeaponPartsConfig parts, string chassis, string kindKey)
    {
        if (parts.KindOf(chassis, kindKey) is not { } row) return null;
        var own = parts.FileOf(chassis)?.Kinds.Any(k => ReferenceEquals(k, row)) == true;
        return FamilyId(own ? chassis : WeaponPartsConfig.SharedChassis, row.Key);
    }

    /// <summary>The generator word every held kind family names (the composer is its generator: CBS parts in the slot
    /// box), so the duplicate lint compares held kinds only with held kinds.</summary>
    public const string Generator = "gen:heldKind";

    /// <summary>The template id of one composition's component set.</summary>
    public static string TemplateId(string family) => "held." + family;

    /// <summary>
    /// The domain registries (MG-S2.F1-1 item 2: the first domain vocabulary registered): one family per kind row whose
    /// slot has a purpose the stack declares. <paramref name="purposes"/> is a catalog's purpose table (load the
    /// catalog once without registries to read it, then again with these; the purposes come from
    /// <c>visual-designs.json</c>, which does not depend on the registries). A kind whose slot has no purpose registers
    /// nothing and is reached by no purpose row (the shared slot table names every slot a rule may reach).
    /// </summary>
    public static Registries RegistriesFor(WeaponPartsConfig parts, IReadOnlyDictionary<string, PurposeDecl> purposes)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(purposes);
        var reg = new Registries();
        foreach (var f in parts.Files)
            foreach (var k in f.Kinds)
            {
                // A shared kind (weapon-parts-shared.json, keyed <purpose>.<kind>) carries its PURPOSE where a chassis
                // kind carries its slot, so its purpose is its own key's first word, never a slot-table lookup (which
                // would find no slot named 'end-cap' and leave the shared end cap outside every purpose row, review
                // finding 1). It registers ONE family (held.end-cap.knob) and every slot of its purpose as a slot
                // word, because the composition places it under the slot's name (pommel, butt).
                var shared = f.Chassis == WeaponPartsConfig.SharedChassis;
                if ((shared ? k.Slot : parts.PurposeOf(k.Slot)) is not { } purpose || !purposes.TryGetValue(purpose, out var pd)) continue;
                var ps = new JsonObject();
                var impl = new JsonObject();
                foreach (var (name, ip) in pd.Interface.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    // Identity bases: a ratio relative to the kind's own (1), a rung count from its plainest end (0).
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
                    ["why"] = $"held kind {k.Key} of {f.FileName} as an L1 design family of purpose {purpose} (HeldStack, VS3h)",
                    ["purpose"] = purpose,
                    ["generator"] = Generator,
                    ["owner"] = "shared",
                    ["version"] = 1,
                    ["params"] = ps,
                    ["implements"] = impl,
                    ["read"] = "far",
                };
                reg.Families.Add((f.FileName, FamilyId(f.Chassis, k.Key), row));
                if (shared)
                    foreach (var slot in parts.SlotsOfPurpose(purpose)) reg.Slots.Add(slot);
                else
                    reg.Slots.Add(k.Slot);
                reg.Kinds.Add(k.Kind);
            }
        return reg;
    }

    /// <summary>The held stack's input: the catalog (loaded with <see cref="RegistriesFor"/>) and the item's facts
    /// (built from the item's fields per request F5-2).</summary>
    public sealed record Input(ModifierCatalog Catalog, EntityFacts Facts)
    {
        /// <summary>The parts rows whose shared slot table names the held host words the composition publishes (null:
        /// no host words, so no shared family can land).</summary>
        public WeaponPartsConfig? Parts { get; init; }
    }

    /// <summary>What the composer reads back: per placed (slot, kind), the resolved interface values by name, the
    /// resolution's canonical text and its misses. Empty values for the identity.</summary>
    public sealed record Output(IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> BySlot, string CanonicalText,
                                IReadOnlyList<string> Notices)
    {
        public static readonly Output Identity = new(new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal), "", []);

        /// <summary>The shared families the stack brought in, each with the host word it landed on
        /// (<c>crystal.accretion@guard</c>), drawn or not; empty for the identity.</summary>
        public IReadOnlyList<(string Instance, string Host, bool Drawn)> Landed { get; init; } = [];

        /// <summary>A slot's resolved value of one interface parameter, or <paramref name="identity"/> when the slot's
        /// kind has no family (no purpose) or the stack did not run.</summary>
        public double Of(string slot, string param, double identity)
            => BySlot.TryGetValue(slot, out var v) && v.TryGetValue(param, out var x) ? x : identity;
    }

    /// <summary>
    /// Resolves the stack over the chosen kinds of one composition (slot to kind, in the chassis's mount order). Pure.
    /// A kind whose family the catalog does not hold (no purpose, or a catalog loaded without
    /// <see cref="RegistriesFor"/>) is left out of the component set, so it reads the identity.
    /// <paramref name="chassis"/> and <paramref name="parts"/> (the composer passes both) resolve each chosen kind to
    /// the ROW the composer places, so a slot filled by a kind shared by purpose (<c>pommel.knob</c> served by the
    /// shared <c>end-cap.knob</c>) reads that row's family, the one <see cref="RegistriesFor"/> registered
    /// (<see cref="FamilyOf"/>). Without a chassis no chassis family can be named (a family id carries its chassis), so
    /// every slot reads the identity: the stack is resolved only over a placed composition.
    /// </summary>
    public static Output Resolve(string family, IReadOnlyList<(string Slot, string Kind)> chosen, Input? input,
                                 string? chassis = null, WeaponPartsConfig? parts = null)
    {
        if (input is null) return Output.Identity;
        var rows = parts ?? input.Parts;
        var comps = new List<ComponentDecl>();
        foreach (var (slot, kind) in chosen)
        {
            var key = HeldGrammar.KindKey(slot, kind);
            if (chassis is null || rows is null || FamilyOf(rows, chassis, key) is not { } id || !input.Catalog.Families.TryGetValue(id, out var fam)) continue;
            comps.Add(new ComponentDecl { Name = slot, Design = id, Purpose = fam.Purpose, Slot = slot, Kind = kind });
        }
        // The held host words (FOLD_IN VS3h: the composition publishes guard, tip, edge, rim, base, ...): every chosen
        // slot's hosts from the shared slotHosts table, so a shared family a row brings in lands on them.
        var hosts = chosen.SelectMany(c => input.Parts?.HostsOf(c.Slot) ?? []).Distinct(StringComparer.Ordinal)
                          .OrderBy(h => h, StringComparer.Ordinal).ToArray();
        if (comps.Count == 0 && hosts.Length == 0) return Output.Identity;
        var tid = TemplateId(family);
        var (set, errors) = ComponentSet.Build(tid, null,
            new Dictionary<string, TemplateDecl>(StringComparer.Ordinal) { [tid] = new TemplateDecl { Id = tid, Components = comps, Hosts = hosts } }, input.Catalog);
        var notices = errors.Select(e => $"[looks] {family}: held stack: {e}").ToList();
        var r = Stack.Resolve(input.Facts, set, input.Catalog);
        var by = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
        foreach (var c in r.Components)
            by[c.Name] = new Dictionary<string, double>(c.Values, StringComparer.Ordinal);
        notices.AddRange(r.Misses.Select(m => $"[looks] {family}: held stack: {m}"));
        var landed = r.Components.Where(c => c.Instantiated)
                      .Select(c => (c.Name, c.Attachments.FirstOrDefault()?.Host ?? "", c.Drawn)).ToList();
        return new Output(by, r.CanonicalText, notices) { Landed = landed };
    }

    /// <summary>The rung a count parameter names: its resolved value rounded half up (the fold works in reals; a
    /// ladder is indexed by whole rungs).</summary>
    public static int Rung(double value) => (int)Math.Floor(value + 0.5);

    /// <summary>One line for the sentence and the canonical text: the slot's resolved interface values in name order.</summary>
    public static string Line(IReadOnlyDictionary<string, double> values)
        => string.Join(" ", values.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                                  .Select(kv => kv.Key + "=" + kv.Value.ToString("0.###", CultureInfo.InvariantCulture)));
}
