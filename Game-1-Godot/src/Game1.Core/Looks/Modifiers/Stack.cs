using Game1.Core.Data;

namespace Game1.Core.Looks.Modifiers;

/// <summary>A swatch's resolved colour: HSV (hue in degrees), sRGB in [0, 1], the 8-bit hex when its stages end in
/// encode, and whether it differs from the DECLARED swatch (a row, or the inherit base rule, changed it).</summary>
public sealed record ColourResult(double H, double S, double V, double R, double G, double B, string? Hex, bool Moved);

/// <summary>One component after the fold: its presence and whether it is drawn, every parameter value beside its base,
/// its colour, and where it attaches (the record; projection is the caller's).</summary>
public sealed class ComponentResult
{
    public string Name { get; init; } = "";
    public string? Design { get; init; }
    public string? Purpose { get; init; }
    public bool Instantiated { get; init; }
    public bool Fallback { get; init; }
    public double BasePresence { get; init; }
    public double Presence { get; set; }
    public bool Drawn { get; set; }

    /// <summary>Whether it would be drawn with no row at all (base presence above 0, and the winner of its exclusive
    /// group at base presences): the canonical text prints a component only when this differs or a value moved.</summary>
    public bool BaseDrawn { get; set; }
    public Dictionary<string, double> Values { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> Bases { get; } = new(StringComparer.Ordinal);
    public ColourResult? Colour { get; set; }
    public List<Attachment> Attachments { get; } = new();
}

/// <summary>
/// What <see cref="Stack.Resolve"/> returns (FOLD_IN 3.1 Stack.cs): each component's presence and parameter values,
/// the designs brought in with their attachment records, the provenance, the canonical text of what moved, its hash,
/// and <see cref="Identity"/>, true when nothing differs from what the template declared: no row moved a value, a
/// presence or a colour, and no base rule (the swatch inherit) changed a colour (the inert check every domain wiring
/// starts from; a key without a segment must mean the declared look).
/// </summary>
public sealed class Resolution
{
    public IReadOnlyList<ComponentResult> Components { get; init; } = Array.Empty<ComponentResult>();
    public Provenance Provenance { get; init; } = new();
    public string CanonicalText { get; init; } = "";
    public ulong Hash { get; init; }
    public bool Identity { get; init; }

    /// <summary>Loud failures: a required exclusive slot left empty (VAS 4.3 "Exclusive groups").</summary>
    public IReadOnlyList<string> Misses => Provenance.Misses;

    public ComponentResult? this[string name] => Components.FirstOrDefault(c => c.Name == name);

    /// <summary>The components a presence add brought in for <paramref name="design"/>, one per host word, in the
    /// order the family's `consumes` lists the hosts.</summary>
    public IReadOnlyList<ComponentResult> Instances(string design) =>
        Components.Where(c => c.Instantiated && c.Design == design).ToList();
}

/// <summary>
/// THE MODIFIER STACK (VISUAL_ASSET_SYSTEM.md section 4; FOLD_IN 3.1): one entity's facts, its template chain's
/// components and the catalog in; every component's presence and values out, each explaining itself. Engine-free,
/// no RNG, no clock: variation enters only through <see cref="Seed"/> over the entity's stable key, so equal inputs
/// give equal bits in every process and on every thread.
///
/// The order (VAS 2.5, 5.1 steps 5-7 and 10; geometry is the caller's between them):
///   1. classify the input tokens;
///   2. collect every row whose `when` holds, at its largest trigger strength (a row contributes at most once);
///   3. apply supersession: a row superseded by an active row is removed for this entity, with its effects;
///   4. bring in the designs a presence add names that the template does not declare, on the host words their
///      family consumes, or the purpose's shared fallback family (flagged), or record "no host";
///   5. fold presence, the veto included ((b + adds) x 0 = 0), then decide each exclusive group;
///   6. fold every other parameter of every drawn component, stage by stage, and the colour channels through their
///      fixed stages (material, element, word, role, seed, encode);
///   7. write the canonical text of what moved, its hash, the dependency record and the sentence.
/// Projection onto a host, geometry and the post-stack lints are the domain's (R13).
/// </summary>
public static class Stack
{
    /// <summary>The name of the component a design brought in on one host word gets: `&lt;design&gt;@&lt;host&gt;`.</summary>
    public static string InstanceName(string design, string host) => design + "@" + host;

    private sealed record Fired(ModifierRow Row, double Strength, double ColourStrength, string? Element, WhenMatch Match);

    public static Resolution Resolve(EntityFacts facts, ComponentSet components, ModifierCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(catalog);

        var prov = new Provenance { Template = components.Template, Permutation = components.Permutation };
        var effects = facts.Domain == ModifierCatalog.EffectDomain;

        // 1. The entity's domain against the vocabulary (rv-VS1b F1; VAS 4.8 notices, 4.7 item 2). The groups are
        // expanded at load, so no parsed row ever holds the word `item`, and an adapter that writes the group, an
        // undeclared word ("armour", "weapon") or none at all gets no tier finish, no element film and no bans: a
        // plain, plausible look. That silence is the defect class this system exists to refuse, so it is said here.
        // A notice, not a refusal: the look stays what the rows give, and nothing hashed moves. A catalog with no
        // domains already carries its own load error, so it says nothing more per entity.
        if (catalog.Domains.Count > 0 && (string.IsNullOrEmpty(facts.Domain) || !catalog.Domains.ContainsKey(facts.Domain)))
            prov.Notices.Add(string.IsNullOrEmpty(facts.Domain)
                ? "entity has no domain: no row or ban that names a domain can reach it (visual-designs.json domains.words)"
                : catalog.DomainGroups.ContainsKey(facts.Domain)
                    ? $"entity domain '{facts.Domain}' is a domain group, not a domain: an entity is of exactly one domain word, so no row or ban that names a domain reaches it"
                    : $"entity domain '{facts.Domain}' is not a domain word of visual-designs.json: no row or ban that names a domain reaches it");

        // 2. Collect. Rows are visited in ordinal ID order (the catalog keeps them so), which only fixes the order
        // provenance prints; the fold itself is order-free.
        var fired = new List<Fired>();
        foreach (var row in catalog.Rows.Values)
        {
            var m = new WhenMatch();
            if (!row.When.Eval(facts, components, m)) continue;
            var (s, cs, el) = Strength(row, m, facts, effects);
            fired.Add(new Fired(row, s, cs, el, m));
        }

        // 3. Supersession (VAS 4.12). A row is active when no ACTIVE fired row supersedes it; the graph is acyclic
        // (the loader refused cycles), so the recursion terminates.
        var memo = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool Active(string id)
        {
            if (memo.TryGetValue(id, out var a)) return a;
            memo[id] = true;
            var by = fired.FirstOrDefault(f => f.Row.Supersedes.Contains(id) && Active(f.Row.Id));
            return memo[id] = by is null;
        }
        var active = new List<Fired>();
        foreach (var f in fired)
        {
            if (Active(f.Row.Id)) { active.Add(f); continue; }
            var by = fired.First(x => x.Row.Supersedes.Contains(f.Row.Id) && Active(x.Row.Id));
            prov.Superseded.Add($"{f.Row.Id} superseded by {by.Row.Id}");
        }

        // 4. Bring in undeclared designs (VAS 4.4 item 4).
        var comps = components.Declared.ToList();
        foreach (var f in active)
        {
            if (f.Strength <= 0) continue;
            foreach (var e in f.Row.Effects)
            {
                if (e.Param != ParamDecl.PresenceName || e.Op != OpKind.Add || e.Seeded || e.Amount <= 0) continue;
                if (e.Select.Terms.TryGetValue("design", out var designs))
                {
                    foreach (var d in designs)
                        if (!comps.Any(c => c.Design == d))
                            Instantiate(catalog.Families[d], fallback: false, f, e, components, comps, prov);
                }
                else if (e.Select.Terms.TryGetValue("purpose", out var purposes))
                {
                    foreach (var p in purposes)
                    {
                        if (comps.Any(c => c.Purpose == p)) continue;
                        if (catalog.Purposes[p].Fallback is { } fb && catalog.Families.TryGetValue(fb, out var fam))
                            Instantiate(fam, fallback: true, f, e, components, comps, prov);
                        else prov.NoHost.Add($"{f.Row.Id}#{e.Index}: purpose '{p}' has no family on this template and no fallback family");
                    }
                }
            }
        }

        // 5-6. Contributions per (component, parameter, stage).
        var contribs = new Dictionary<(string, string, string), List<Contribution>>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in active)
            foreach (var e in f.Row.Effects)
            {
                var reached = 0;
                foreach (var c in comps.Where(c => e.Select.Matches(c)))
                {
                    var target = Target(e, c, catalog, out var invert, out var why);
                    if (target is null) { if (why is not null) prov.Refusals.Add($"{f.Row.Id}#{e.Index} on {c.Name}: {why}"); continue; }
                    var decl = catalog.ParamOf(c, target)!;
                    if (ParamDecl.IsColourChannel(target) && !c.Colour!.Stages.Contains(e.Stage)) continue;
                    var refusal = KindRefusal(f.Row, e, c, decl, facts, catalog);
                    if (refusal is not null) { prov.Refusals.Add($"{f.Row.Id}#{e.Index} on {c.Name}: {refusal}"); reached++; continue; }
                    var strength = decl.Kind == ParamKind.Colour ? f.ColourStrength : f.Strength;
                    var built = Build(f, e, c, decl, invert, strength, facts, catalog, out var noRef);
                    reached++;
                    if (built is null) { prov.NoHost.Add($"{f.Row.Id}#{e.Index} on {c.Name}: {noRef}"); continue; }
                    foreach (var (stage, contribution) in built)
                    {
                        var key = (c.Name, target, stage);
                        if (!contribs.TryGetValue(key, out var list)) contribs[key] = list = new List<Contribution>();
                        list.Add(contribution);
                    }
                    if (strength > 0) used.Add(f.Row.Id);
                }
                if (reached == 0) prov.NoHost.Add($"{f.Row.Id}#{e.Index} {e.Select} .{e.Param}: nothing on this entity carries it");
            }

        // Presence, veto, exclusive groups.
        var results = new List<ComponentResult>();
        foreach (var c in comps)
        {
            var r = new ComponentResult
            {
                Name = c.Name, Design = c.Design, Purpose = c.Purpose, Instantiated = c.Instantiated, Fallback = c.Fallback,
                BasePresence = c.BasePresence,
            };
            if (c.Instantiated)
                r.Attachments.AddRange(c.Hosts.Select(h => new Attachment(h, null, null, 0, 0, null, 0)));
            else if (c.Attach is not null) r.Attachments.Add(c.Attach);
            var pdecl = catalog.ParamOf(c, ParamDecl.PresenceName)!;
            var v = FoldValue(c.Name, pdecl, c.BasePresence, OwnerOf(c), contribs, catalog, prov, out _);
            r.Presence = v;
            r.Drawn = v > 0;
            r.BaseDrawn = c.BasePresence > 0;
            // Every presence change and every veto is in the sentence (VAS 4.7 item 2), a veto even where the value
            // did not move (an add vetoed back to the base 0 is still a decision someone made).
            var veto = contribs.TryGetValue((c.Name, ParamDecl.PresenceName, ParamDecl.MainStage), out var pl)
                       && pl.Any(x => x.Op == OpKind.Mul && x.Operand == 0 && x.Strength > 0);
            if (!v.Equals(c.BasePresence) || veto)
                prov.Presence.Add($"{c.Name} {Fold.N(c.BasePresence)} -> {Fold.N(v)}{(veto ? " (veto)" : "")}");
            results.Add(r);
        }
        foreach (var (group, (required, members)) in components.Groups.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var cands = results.Where(r => members.Contains(r.Name)).ToList();
            ComponentResult? winner = null;
            foreach (var cand in cands) // declared order: ties go to the earlier candidate
                if (cand.Presence > 0 && (winner is null || cand.Presence > winner.Presence)) winner = cand;
            foreach (var cand in cands) cand.Drawn = ReferenceEquals(cand, winner);
            ComponentResult? baseWinner = null;
            foreach (var cand in cands)
                if (cand.BasePresence > 0 && (baseWinner is null || cand.BasePresence > baseWinner.BasePresence)) baseWinner = cand;
            foreach (var cand in cands) cand.BaseDrawn = ReferenceEquals(cand, baseWinner);
            prov.Presence.Add($"group {group}: " + string.Join(", ", cands.Select(x => x.Name + "=" + Fold.N(x.Presence))) +
                              " -> " + (winner?.Name ?? "empty"));
            if (winner is null && required) prov.Misses.Add($"required slot '{group}' is empty: no candidate has presence above 0");
        }

        // Every other parameter of every drawn component.
        foreach (var r in results.Where(r => r.Drawn))
        {
            var c = comps.First(x => x.Name == r.Name);
            foreach (var p in ParamsOf(c, catalog))
            {
                var b = p.Base!.Value;
                r.Bases[p.Name] = b;
                r.Values[p.Name] = FoldValue(c.Name, p, b, OwnerOf(c), contribs, catalog, prov, out _, r.Presence);
            }
            if (c.Colour is not null) r.Colour = FoldColour(c, facts, contribs, catalog, prov);
        }

        // Tokens: every input token with its class; the ones that moved nothing listed apart (R9).
        var facts2 = active.Where(f => used.Contains(f.Row.Id)).SelectMany(f => f.Match.Facts).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var t in facts.Tokens)
        {
            var cls = t.Class ?? catalog.Classify(t.Token);
            var fact = t.Fact ?? cls switch
            {
                "element" => "element:" + catalog.VisualRows.Canonical(t.Token),
                "descriptor" => "descriptor:" + t.Token,
                "grade" => "grade",
                "material" => "material:" + t.Token,
                _ => null,
            };
            prov.Tokens.Add(new TokenClass(t.Token, cls, fact));
            var moved = cls is "template" or "permutation" || (fact is not null && facts2.Contains(fact));
            if (!moved) prov.Unused.Add(t.Token);
        }

        foreach (var f in active)
            prov.Fired.Add($"{f.Row.Id} [{f.Row.ScopeText}] {f.Row.LawText} {Fold.N(f.Strength)}" +
                           (f.Match.Facts.Count == 0 ? "" : " on " + string.Join(", ", f.Match.Facts.Distinct())));

        var deps = prov.Dependencies;
        foreach (var c in comps)
            if (c.Design is not null && catalog.Families.TryGetValue(c.Design, out var fam)) deps.Families.Add(fam.DependencyId);
        deps.Templates.AddRange(components.Chain);
        if (components.Permutation is not null) deps.Templates.Add(components.Permutation);
        foreach (var cb in components.Combinations) deps.Combinations.Add(cb);
        foreach (var id in used) deps.Rows.Add(id);

        var text = ModifierHash.CanonicalText(results);
        var identity = text.Length == 0;
        return new Resolution
        {
            Components = results, Provenance = prov, CanonicalText = text, Hash = ModifierHash.Hash(text), Identity = identity,
        };
    }

    private static (double Strength, double Colour, string? Element) Strength(ModifierRow row, WhenMatch m, EntityFacts f, bool effects)
    {
        switch (row.Law)
        {
            case StrengthLaw.TierQ:
                return Same(f.Tier is { } t ? Math.Clamp((t - 1) / 3.0, 0, 1) : 0);
            case StrengthLaw.AtTier:
                return Same(f.Tier is { } t2 && t2 >= row.LawTier ? 1 : 0);
            case StrengthLaw.ElementShare:
            {
                // At most once, at the largest trigger strength (dedup): the max share over the triggering elements.
                ElementShare? best = null; double colour = 0;
                foreach (var key in m.Elements.Distinct(StringComparer.OrdinalIgnoreCase))
                    if (f.Elements.Find(key, effects) is { } e)
                    {
                        if (best is null || e.Share > best.Share) best = e;
                        colour = Math.Max(colour, e.ColourShare);
                    }
                return (best?.Share ?? 0, colour, best?.Key);
            }
            case StrengthLaw.Grade:
                return Same(Math.Clamp(f.GradeProgress, 0, 1));
            case StrengthLaw.Remaining:
                return Same(m.Statuses.Select(s => f.Statuses.TryGetValue(s, out var r) ? Math.Clamp(r, 0, 1) : 0).DefaultIfEmpty(0).Max());
            case StrengthLaw.Phase:
                return Same(Math.Clamp(f.Phase, 0, 1));
            case StrengthLaw.TierDelta:
                return Same(f.TierDelta ?? 0);
            default:
                return Same(1);
        }

        // The LEAN GATE for every other law (VAS 4.2: an element whose hue cannot lean "contributes to colour
        // channels at share 0"). A row that an element triggers moves colour only when at least one of its
        // triggering elements leans (colour share above 0); its law still sets the strength of every other channel.
        // Without this a near-white element (air) would lean a palette through any row whose law is not
        // elementShare. A row no element triggers is not gated.
        (double, double, string?) Same(double s)
        {
            var keys = m.Elements.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var leans = keys.Count == 0 || keys.Any(k => f.Elements.Find(k, effects) is { ColourShare: > 0 });
            return (s, leans ? s : 0, m.Elements.FirstOrDefault());
        }
    }

    private static string OwnerOf(ComponentDecl c) => c.Design ?? c.DeclaredBy;

    /// <summary>The parameters a component folds besides presence and colour: its family's (perTemplate bases
    /// supplied) and its own.</summary>
    private static IEnumerable<ParamDecl> ParamsOf(ComponentDecl c, ModifierCatalog catalog)
    {
        if (c.Design is not null && catalog.Families.TryGetValue(c.Design, out var f))
            foreach (var name in f.Params.Keys.OrderBy(k => k, StringComparer.Ordinal))
                yield return catalog.ParamOf(c, name)!;
        foreach (var name in c.Params.Keys.OrderBy(k => k, StringComparer.Ordinal))
            yield return c.Params[name];
        // The shared surface, on every component with a swatch. Its bases are printed in Bases like any other, and
        // the canonical text prints only a value that moved, so carrying them changes no key at identity.
        if (ModifierCatalog.CarriesSurface(c))
            foreach (var name in catalog.Surface.Keys.OrderBy(k => k, StringComparer.Ordinal))
                yield return catalog.Surface[name];
    }

    /// <summary>The parameter an effect moves on this component: itself, or through the purpose interface map. Null
    /// with no reason when the component simply lacks it (counted as "no host" by the caller); null with a reason when
    /// the interface mapping cannot express the operation.</summary>
    private static string? Target(Effect e, ComponentDecl c, ModifierCatalog catalog, out bool invert, out string? why)
    {
        invert = false; why = null;
        if (e.Param == ParamDecl.PresenceName) return e.Param;
        if (ParamDecl.IsColourChannel(e.Param)) return c.Colour is null ? null : e.Param;
        // A surface parameter is no purpose's interface: a purpose selector only says WHICH components, and every
        // swatch among them carries the parameter under its own name.
        if (catalog.Surface.ContainsKey(e.Param)) return catalog.ParamOf(c, e.Param) is null ? null : e.Param;
        if (!e.Select.Terms.ContainsKey("design") && e.Select.Terms.ContainsKey("purpose")
            && c.Design is not null && catalog.Families.TryGetValue(c.Design, out var fam))
        {
            if (!fam.Implements.TryGetValue(e.Param, out var map)) return null;
            invert = map.Invert;
            if (invert && e.Op is OpKind.Add or OpKind.Toward)
            {
                why = $"'{e.Param}' reaches '{fam.Id}' as 1/{map.Param}, where an {e.Op.ToString().ToLowerInvariant()} has no exact image";
                return null;
            }
            return map.Param;
        }
        return catalog.ParamOf(c, e.Param) is null ? null : e.Param;
    }

    /// <summary>The fold-time kind checks (<see cref="KindRules"/>): the parameter's own kind on this component, tier
    /// on structure, the seed's jitter range, and the domain bans for this entity's domain.</summary>
    private static string? KindRefusal(ModifierRow row, Effect e, ComponentDecl c, ParamDecl decl, EntityFacts facts, ModifierCatalog catalog)
    {
        // A descriptor row may move bulk only through physique words (VAS 4.6); a migration row may put tier on bulk
        // (VAS 4.14). The loader ran the same table where the kind was knowable; this is the per-component pass.
        var physique = ModifierCatalog.DescriptorValues(row.When)
            .All(w => catalog.Descriptors.Physique.Contains(w, StringComparer.OrdinalIgnoreCase));
        var scopes = row.Migration && decl.Kind == ParamKind.Bulk ? row.Scopes.Where(s => s != Scope.Tier) : row.Scopes;
        if (KindRules.Refusal(scopes, decl.Kind, physique) is { } why) return why;
        if (KindRules.WeightOnHitBearing(row.When.Keys(), decl.Kind) is { } heavy) return heavy;
        if (decl.Kind == ParamKind.Structure && row.Scopes.Contains(Scope.Tier))
            return KindRules.TierOnStructure(c, c.Design is null ? null : catalog.Families.GetValueOrDefault(c.Design));
        if (e.Seeded && decl.Kind is ParamKind.Shape or ParamKind.Jitter && (decl.Jitter is not { } j || e.SeedLo < j.Lo || e.SeedHi > j.Hi))
            return $"the seed's range is outside '{decl.Name}''s declared jitter range";
        // A ban needs the entity's domain, so a row that does not pin its domain is refused here, per entity: the same
        // frost row may thicken a beast's mane and is refused on a breastplate.
        if (KindRules.Banned(catalog.Bans.Values, facts.Domain, row.Scopes, row.When.Keys().ToList(), decl.Kind, decl.Name) is { } banned)
            return banned;
        return null;
    }

    /// <summary>The contributions of one effect on one component, keyed by stage (the rgb channel expands to three).
    /// Null when a reference the operation needs is absent on this entity.</summary>
    private static List<(string Stage, Contribution C)>? Build(Fired f, Effect e, ComponentDecl c, ParamDecl decl, bool invert,
        double strength, EntityFacts facts, ModifierCatalog catalog, out string? noRef)
    {
        noRef = null;
        var stage = e.Stage;
        var op = e.Op;
        var outList = new List<(string, Contribution)>();

        if (e.Param == ParamDecl.RgbChannel)
        {
            var reference = Rgb(e.Toward ?? e.Bound, f, facts, catalog);
            if (reference is null) { noRef = $"reference '{e.Toward ?? e.Bound}' is absent"; return null; }
            var (r, g, b) = reference.Value;
            var scale = (e.Toward ?? e.Bound)!.Scale;
            foreach (var (ch, val) in new[] { ("r", r), ("g", g), ("b", b) })
                outList.Add(("rgb." + ch + "@" + stage, new Contribution(f.Row, e, strength, op, val * scale, " -> " + (e.Toward ?? e.Bound))));
            return outList;
        }

        double operand;
        var note = "";
        switch (op)
        {
            case OpKind.Add:
                operand = e.Seeded ? Seed.Range(facts.SeedKey + ":" + e.SeedChannel, (float)e.SeedLo, (float)e.SeedHi) : e.Amount;
                if (e.Seeded) note = $" seed {e.SeedChannel}";
                break;
            case OpKind.Mul:
                operand = invert ? 1 / e.Amount : e.Amount;
                if (invert) note = " (inverted interface)";
                break;
            default:
            {
                var spec = e.Toward ?? e.Bound;
                double? t;
                if (e.BoundName is { } bn) { t = catalog.Bounds[bn].Value; note = " bound " + bn; }
                else
                {
                    t = Scalar(spec!, f, decl, facts, catalog);
                    note = " -> " + spec;
                }
                if (t is null) { noRef = $"reference '{spec}' is absent"; return null; }
                operand = t.Value;
                if (invert)
                {
                    // A bound on 1/x is the opposite bound on x.
                    operand = 1 / operand;
                    op = op == OpKind.Floor ? OpKind.Cap : OpKind.Floor;
                    note += " (inverted interface)";
                }
                break;
            }
        }
        outList.Add((stage, new Contribution(f.Row, e, strength, op, operand, note)));
        return outList;
    }

    private static (double R, double G, double B)? Colour(RefSpec spec, Fired f, EntityFacts facts)
    {
        if (spec.Namespace == "element")
        {
            var key = f.Element;
            var el = key is null ? facts.Elements.Primary : facts.Elements.Find(key, facts.Domain == ModifierCatalog.EffectDomain) ?? facts.Elements.Primary;
            if (el is null) return null;
            return (el.Row.Hue.R / 255.0, el.Row.Hue.G / 255.0, el.Row.Hue.B / 255.0);
        }
        return facts.Refs.TryGetValue(spec.Namespace, out var c) ? c : null;
    }

    private static (double R, double G, double B)? Rgb(RefSpec? spec, Fired f, EntityFacts facts, ModifierCatalog catalog) =>
        spec is null ? null : Colour(spec, f, facts);

    private static double? Scalar(RefSpec spec, Fired f, ParamDecl decl, EntityFacts facts, ModifierCatalog catalog)
    {
        if (spec.Namespace == "base") return decl.Base * spec.Scale;
        var c = Colour(spec, f, facts);
        if (c is null) return null;
        var (h, s, v) = new LookColor(c.Value.R, c.Value.G, c.Value.B).ToHsv();
        var val = spec.Channel switch { "hue" => h, "saturation" => s, _ => v };
        return spec.Channel == "hue" ? val : val * spec.Scale;
    }

    /// <summary>One scalar parameter through its stages, then the one clamp (and the presence scale for an amount
    /// that scales with presence), with its trace.</summary>
    private static double FoldValue(string comp, ParamDecl p, double b, string owner,
        Dictionary<(string, string, string), List<Contribution>> contribs, ModifierCatalog catalog, Provenance prov,
        out ValueTrace trace, double presence = 1)
    {
        var v = b;
        var steps = new List<string>();
        var notices = new List<string>();
        var rows = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stage in p.Stages)
        {
            if (!contribs.TryGetValue((comp, p.Name, stage), out var list) || list.Count == 0) continue;
            var res = Fold.Stage(v, list, p.Circular, catalog.TowardMax);
            v = res.Output;
            steps.AddRange(res.Trace.Select(t => p.Stages.Count > 1 ? stage + ": " + t : t));
            notices.AddRange(res.Notices);
            foreach (var x in list) rows.Add(x.Row.Id);
        }
        if (p.ScalesWithPresence && p.Name != ParamDecl.PresenceName && presence != 1)
        {
            v *= presence;
            steps.Add("x" + Fold.N(presence) + " presence");
        }
        v = Fold.Finish(v, p, out var clamp);
        if (clamp is not null) notices.Add(clamp);
        if (p.Soft is { } soft && (v < soft.Lo || v > soft.Hi)) notices.Add($"outside the soft range [{Fold.N(soft.Lo)}, {Fold.N(soft.Hi)}]");
        if (p.ReviewLimit is { } lim && rows.Count > lim) notices.Add($"moved by {rows.Count} rows, over its review limit {lim}");
        trace = new ValueTrace(comp, p.Name, b, owner, v, steps, notices);
        if (steps.Count > 0 || notices.Count > 0) prov.Values.Add(trace);
        foreach (var n in notices) prov.Notices.Add($"{comp}.{p.Name}: {n}");
        return v;
    }

    /// <summary>The colour channels of one swatch through their declared stages (VAS 4.3).</summary>
    private static ColourResult FoldColour(ComponentDecl c, EntityFacts facts,
        Dictionary<(string, string, string), List<Contribution>> contribs, ModifierCatalog catalog, Provenance prov)
    {
        var sw = c.Colour!;
        var (h, s, v) = new LookColor(sw.R, sw.G, sw.B).ToHsv();
        // The DECLARED swatch: what "moved" is measured against, so a colour that differs from the template's
        // palette for any reason, inheritance included, is printed in the canonical text and breaks identity. A key
        // that does not print every value (the people base ID, the look recipe's mesh text, the held key) would
        // otherwise share one mesh between two entities of different colour (VAS 4.9 item 4).
        var (dh, ds, dv) = (h, s, v);
        var baseNotes = new List<string>();
        // VAS 4.3 item 5: a neutral swatch inherits the primary's hue, an emissive one its hue and saturation, when
        // the primary leans (colour share above 0). It is the palette mechanism VAS 4.10 moves into config, so it is
        // a catalog setting (visual-modifiers.json `inheritBase`), off in an empty catalog and in the shipped one
        // until the domain whose palette pass becomes rows switches it on: wiring a domain stays inert (FOLD_IN 3.6
        // step 1) and nothing moves a colour unless the catalog says so.
        if (catalog.InheritBase && facts.Elements.Primary is { ColourShare: > 0 } pe && (sw.InheritHue || sw.InheritSaturation))
        {
            var (eh, es, _) = new LookColor(pe.Row.Hue.R / 255.0, pe.Row.Hue.G / 255.0, pe.Row.Hue.B / 255.0).ToHsv();
            if (sw.InheritHue) { h = eh; baseNotes.Add("hue inherited from " + pe.Key); }
            if (sw.InheritSaturation) { s = es; baseNotes.Add("saturation inherited from " + pe.Key); }
        }
        var (bh, bs, bv) = (h, s, v);
        double? satCap = null;
        string? hex = null;
        var steps = new List<string>();
        var notices = new List<string>();

        foreach (var stage in sw.Stages)
        {
            if (stage == "encode")
            {
                hex = ColourFold.Encode(h, Math.Clamp(s, 0, 1), Math.Clamp(v, 0, 1), satCap, out var printed);
                if (satCap is not null && printed < Math.Clamp(s, 0, 1)) steps.Add($"encode stepped saturation to {Fold.N(printed)} to keep the cap");
                continue;
            }
            if (ParamDecl.IsSrgbStage(stage))
            {
                if (!contribs.ContainsKey((c.Name, ParamDecl.RgbChannel, "rgb.r@" + stage))) continue;
                var (r0, g0, b0) = ColourFold.ToRgb(h, s, v);
                double Channel(string ch, double input)
                {
                    var list = contribs.GetValueOrDefault((c.Name, ParamDecl.RgbChannel, "rgb." + ch + "@" + stage)) ?? new List<Contribution>();
                    var res = Fold.Stage(input, list, false, catalog.TowardMax);
                    if (ch == "r") steps.AddRange(res.Trace.Select(t => stage + ": " + t));
                    notices.AddRange(res.Notices.Select(n => stage + "." + ch + ": " + n));
                    return res.Output;
                }
                var (r1, g1, b1) = (Channel("r", r0), Channel("g", g0), Channel("b", b0));
                (h, s, v) = ColourFold.ToHsv(r1, g1, b1);
                continue;
            }
            foreach (var ch in ParamDecl.HsvChannels)
            {
                if (!contribs.TryGetValue((c.Name, ch, stage), out var list) || list.Count == 0) continue;
                var input = ch == "hue" ? h : ch == "saturation" ? s : v;
                var res = Fold.Stage(input, list, ch == "hue", catalog.TowardMax);
                steps.AddRange(res.Trace.Select(t => $"{stage}.{ch}: {t}"));
                notices.AddRange(res.Notices.Select(n => $"{stage}.{ch}: {n}"));
                if (ch == "saturation" && res.Cap is { } cap) satCap = satCap is null ? cap : Math.Min(satCap.Value, cap);
                if (ch == "hue") h = res.Output; else if (ch == "saturation") s = res.Output; else v = res.Output;
            }
        }

        // The one clamp: hue wraps, saturation and value clamp to [0, 1].
        h = Fold.Wrap(h);
        if (s < 0 || s > 1) { notices.Add("saturation clamped from " + Fold.N(s)); s = Math.Clamp(s, 0, 1); }
        if (v < 0 || v > 1) { notices.Add("value clamped from " + Fold.N(v)); v = Math.Clamp(v, 0, 1); }
        var (fr, fg, fb) = ColourFold.ToRgb(h, s, v);
        var baseHex = sw.Stages.Contains("encode") ? ColourFold.Encode(dh, Math.Clamp(ds, 0, 1), Math.Clamp(dv, 0, 1), null, out _) : null;
        var moved = hex is not null ? hex != baseHex : !(h.Equals(dh) && s.Equals(ds) && v.Equals(dv));
        if (steps.Count > 0 || notices.Count > 0 || baseNotes.Count > 0)
            prov.Values.Add(new ValueTrace(c.Name, "colour", 0,
                string.Join(", ", baseNotes.Prepend($"swatch {c.Swatch ?? c.Name} base h {Fold.N(bh)} s {Fold.N(bs)} v {Fold.N(bv)}")), 0,
                steps, notices.Append($"-> h {Fold.N(h)} s {Fold.N(s)} v {Fold.N(v)}{(hex is null ? "" : " " + hex)}").ToList(), IsColour: true));
        foreach (var n in notices) prov.Notices.Add($"{c.Name}.colour: {n}");
        return new ColourResult(h, s, v, fr, fg, fb, hex, moved);
    }

    /// <summary>
    /// Brings in one design a presence add names (VAS 4.4 item 4): ONE component per host word the family consumes
    /// and the root publishes, named `&lt;design&gt;@&lt;host&gt;`, so a template adjusts or vetoes the instance on one
    /// host by a relative `host:` row ("no crystal on the crown, keep the dorsal line") while a `design:` row still
    /// reaches every instance. Refused, with a provenance line, when the family is not shared and no owner is in this
    /// template chain (R4, VAS 3.4 item 1: a modifier never spreads a per-species design to another body), when it
    /// needs perTemplate bases nobody supplies, or when tier would bring in a far-reading structure.
    /// </summary>
    private static void Instantiate(DesignDecl fam, bool fallback, Fired f, Effect e, ComponentSet set, List<ComponentDecl> comps, Provenance prov)
    {
        // The owner lint of ComponentSet.Build, for a design that arrives by modifier: owners admit their
        // descendants, so the family's owner must be this template or one of its ancestors.
        if (!fam.IsShared && !fam.Owners.Any(o => set.Chain.Contains(o, StringComparer.Ordinal)))
        {
            prov.Refusals.Add($"{f.Row.Id}#{e.Index}: '{fam.Id}' belongs to {string.Join(", ", fam.Owners)}, not to this template or its ancestors; only a shared family arrives on any body (VAS 3.4 item 1, R4)");
            return;
        }
        if (fam.Params.Values.Any(p => p.PerTemplate))
        {
            prov.Refusals.Add($"{f.Row.Id}#{e.Index}: '{fam.Id}' has perTemplate parameters, which no template supplies for a design brought in by a modifier");
            return;
        }
        if (f.Row.Scopes.Contains(Scope.Tier) && fam.PresenceKind == ParamKind.Structure && fam.Read == "far")
        {
            prov.Refusals.Add($"{f.Row.Id}#{e.Index}: tier may not bring in '{fam.Id}', whose family reads far (VAS 4.6)");
            return;
        }
        var hosts = fam.Consumes.Hosts.Where(h => set.Hosts.Contains(h)).ToList();
        if (hosts.Count == 0)
        {
            prov.NoHost.Add($"{f.Row.Id}#{e.Index}: '{fam.Id}' consumes [{string.Join(", ", fam.Consumes.Hosts)}], none of which this template publishes");
            return;
        }
        foreach (var h in hosts)
            comps.Add(new ComponentDecl
            {
                Name = InstanceName(fam.Id, h), Design = fam.Id, Purpose = fam.Purpose, Hosts = new[] { h }, BasePresence = 0,
                Instantiated = true, Fallback = fallback, DeclaredBy = f.Row.Id,
            });
        prov.Instantiated.Add($"{fam.Id} by {f.Row.Id} on {string.Join(", ", hosts)}");
        if (fallback) prov.Fallbacks.Add($"{fam.Id} for purpose {fam.Purpose} (by {f.Row.Id}); decide whether this template should get its own family");
    }
}
