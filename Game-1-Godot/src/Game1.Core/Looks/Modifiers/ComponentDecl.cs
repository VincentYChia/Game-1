namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// The attachment RECORD (VISUAL_ASSET_SYSTEM.md 4.9 item 3, 2.4): where a component lands, by meaning: a host word,
/// a body role or a landmark; the latitude and longitude on that host's surface (degrees); an optional direction
/// word; and the depth as a fraction of the host radius. Projection onto the host surface is the domain's (R13): the
/// stack only carries the record, so "nothing floats" is a property of the projection the record feeds.
/// </summary>
public sealed record Attachment(string? Host, string? Role, string? Landmark, double Latitude, double Longitude,
                                string? Direction, double Depth)
{
    public override string ToString()
    {
        var on = Host is not null ? "host " + Host : Role is not null ? "role " + Role : "landmark " + Landmark;
        return $"{on} lat {ParamDecl.Fmt(Latitude)} lon {ParamDecl.Fmt(Longitude)} depth {ParamDecl.Fmt(Depth)}" +
               (Direction is null ? "" : " dir " + Direction);
    }
}

/// <summary>
/// A swatch's base colour (VAS 4.3 "the one base" for colour): the sRGB the template's palette or the material table
/// supplies, the stages its colour channels fold through, and the inherit flags of VAS 4.3 item 5: a NEUTRAL swatch
/// (saturation below the lean threshold) declares its hue `inherit`, and takes the primary element's hue as its base
/// when the entity has one with a non-zero colour share; an EMISSIVE swatch inherits hue and saturation. That is
/// today's "a near-grey swatch takes the element hue" written as a base rule, never as a full-weight toward.
/// </summary>
public sealed record SwatchDecl(double R, double G, double B, bool InheritHue, bool InheritSaturation, IReadOnlyList<string> Stages);

/// <summary>
/// One component of a template or combination (VAS 4.1 "Component"; FOLD_IN 3.1 ComponentDecl.cs): its design
/// family, its purpose, its base presence, its exclusive group, its attachment record and the values of the family
/// parameters flagged perTemplate. The meaning fields (role, region, stratum, slot, kind, hosts, swatch, swatch
/// class) are what selectors match; a component never has a parameter base of its own beyond its perTemplate values,
/// except the root template's skeleton handles (<see cref="Params"/>, the only place plan units are allowed), which
/// only a component with no design family may carry.
/// </summary>
public sealed record ComponentDecl
{
    public string Name { get; init; } = "";
    public string? Design { get; init; }
    public string? Purpose { get; init; }
    public string? Role { get; init; }
    public string? Region { get; init; }
    public string? Stratum { get; init; }
    public string? Slot { get; init; }
    public string? Kind { get; init; }

    /// <summary>The host words this component sits on (a `host:` selector matches them).</summary>
    public IReadOnlyList<string> Hosts { get; init; } = Array.Empty<string>();

    /// <summary>Part and bone IDs, matched only by a migration row's ID selector (VAS 4.14).</summary>
    public IReadOnlyList<string> Ids { get; init; } = Array.Empty<string>();

    public string? Swatch { get; init; }
    public string? SwatchClass { get; init; }
    public SwatchDecl? Colour { get; init; }

    /// <summary>0: available but off; 1: on (VAS 4.3 "Presence").</summary>
    public double BasePresence { get; init; } = 1;

    public string? Exclusive { get; init; }

    /// <summary>A ladder rung: tier may move its structure even when its family reads far (VAS 4.6).</summary>
    public bool Rung { get; init; }

    public Attachment? Attach { get; init; }

    /// <summary>The values of the family's perTemplate parameters, supplied once by the template that places it.</summary>
    public IReadOnlyDictionary<string, double> PerTemplate { get; init; } = new Dictionary<string, double>();

    /// <summary>Template-owned parameters with their bases: the root template's skeleton and proportion handles. Only
    /// on a root component with no <see cref="Design"/>, and never under its purpose's interface names.</summary>
    public IReadOnlyDictionary<string, ParamDecl> Params { get; init; } = new Dictionary<string, ParamDecl>();

    /// <summary>Set by the stack on a component a presence add brought in (VAS 4.4 item 4).</summary>
    public bool Instantiated { get; init; }

    /// <summary>Set when the family is its purpose's fallback (VAS 3.2 item 3), flagged on the review sheet.</summary>
    public bool Fallback { get; init; }

    /// <summary>The template that declared it (provenance and the owner lint).</summary>
    public string DeclaredBy { get; init; } = "";
}

/// <summary>
/// One base supply in a template chain: the template's value for a component's perTemplate parameter. It is the only
/// base a template may give a family parameter (VAS 4.3), and it is given once per chain.
/// </summary>
public sealed record BaseSupply(string Component, string Param, double Value);

/// <summary>
/// A template or a permutation as the stack sees it (VAS 2.2, 4.3): its parent (null for a root), the components it
/// declares, the bases it supplies, the exclusive groups it declares (name: required), the host words it publishes
/// (a root maps every host word to its own roles, regions or anchors, VAS 2.4) and the L3 combination rows it uses
/// (for the dependency index). A permutation is its template plus relative rows and component choices: it supplies no
/// base at all.
/// </summary>
public sealed record TemplateDecl
{
    public string Id { get; init; } = "";
    public string? Parent { get; init; }
    public bool IsPermutation { get; init; }
    public IReadOnlyList<ComponentDecl> Components { get; init; } = Array.Empty<ComponentDecl>();
    public IReadOnlyList<BaseSupply> Supplies { get; init; } = Array.Empty<BaseSupply>();
    public IReadOnlyDictionary<string, bool> Groups { get; init; } = new Dictionary<string, bool>();
    public IReadOnlyList<string> Hosts { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Combinations { get; init; } = Array.Empty<string>();
}

/// <summary>
/// The components one entity's template chain declares, validated (FOLD_IN 3.1 Stack.Resolve's ComponentSet).
/// Built only by <see cref="Build"/>, which runs the chain lints of VAS 4.8: an inheritance cycle; a family used by a
/// template that is not its owner or an owner's descendant; a base supplied by anything but its owner, by a
/// permutation, or twice in one chain; a plan-unit value on a derived template; a perTemplate parameter nobody
/// supplied. Each refuses only the offending component or supply; the rest of the set stands.
/// </summary>
public sealed class ComponentSet
{
    private ComponentSet(string template, IReadOnlyList<string> chain, string? permutation, IReadOnlyList<ComponentDecl> declared,
                         IReadOnlyDictionary<string, (bool Required, IReadOnlyList<string> Members)> groups,
                         IReadOnlyList<string> hosts, IReadOnlyList<string> combinations)
    {
        Template = template; Chain = chain; Permutation = permutation; Declared = declared; Groups = groups; Hosts = hosts;
        Combinations = combinations;
    }

    public static readonly ComponentSet Empty = new("", Array.Empty<string>(), null, Array.Empty<ComponentDecl>(),
        new Dictionary<string, (bool, IReadOnlyList<string>)>(), Array.Empty<string>(), Array.Empty<string>());

    /// <summary>The leaf template's ID ("" for a set with no template).</summary>
    public string Template { get; }

    /// <summary>Root first, leaf last (the permutation is not in it).</summary>
    public IReadOnlyList<string> Chain { get; }
    public string? Permutation { get; }
    public IReadOnlyList<ComponentDecl> Declared { get; }
    public IReadOnlyDictionary<string, (bool Required, IReadOnlyList<string> Members)> Groups { get; }

    /// <summary>The host words the root publishes (VAS 2.4 item 2).</summary>
    public IReadOnlyList<string> Hosts { get; }
    public IReadOnlyList<string> Combinations { get; }

    public static (ComponentSet Set, IReadOnlyList<LoadError> Errors) Build(string templateId, string? permutation,
        IReadOnlyDictionary<string, TemplateDecl> templates, ModifierCatalog catalog)
    {
        var errors = new List<LoadError>();
        void Err(string subject, string msg) => errors.Add(new LoadError("template", subject, msg));

        // The chain, leaf to root, with the cycle lint (VAS 4.8 "a cycle in template inheritance").
        var chain = new List<TemplateDecl>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var id = templateId; id is not null;)
        {
            if (!seen.Add(id)) { Err(templateId, $"template inheritance cycles through '{id}'"); return (Empty, errors); }
            if (!templates.TryGetValue(id, out var t)) { Err(templateId, $"template '{id}' is not declared"); return (Empty, errors); }
            if (t.IsPermutation) { Err(templateId, $"'{id}' is a permutation, not a template"); return (Empty, errors); }
            chain.Add(t);
            id = t.Parent;
        }
        chain.Reverse();
        var chainIds = chain.Select(t => t.Id).ToList();

        TemplateDecl? perm = null;
        if (permutation is not null)
        {
            if (!templates.TryGetValue(permutation, out perm) || !perm.IsPermutation || perm.Parent is null || !chainIds.Contains(perm.Parent))
            {
                Err(templateId, $"permutation '{permutation}' is not a permutation of this template chain");
                perm = null;
            }
        }

        var layers = perm is null ? chain : chain.Append(perm).ToList();
        var comps = new Dictionary<string, ComponentDecl>(StringComparer.Ordinal);
        var order = new List<string>();
        var hosts = new List<string>();
        var combos = new List<string>();
        var groups = new Dictionary<string, bool>(StringComparer.Ordinal);

        foreach (var t in layers)
        {
            var derived = t.Parent is not null;
            foreach (var h in t.Hosts)
                if (!catalog.Hosts.ContainsKey(h)) Err(t.Id, $"publishes host word '{h}', which is not in the host vocabulary");
                else if (!hosts.Contains(h)) hosts.Add(h);
            combos.AddRange(t.Combinations.Where(c => !combos.Contains(c)));
            foreach (var (g, req) in t.Groups) groups[g] = groups.TryGetValue(g, out var r0) ? r0 || req : req;

            foreach (var c in t.Components)
            {
                var subject = t.Id + "." + c.Name;
                if (comps.ContainsKey(c.Name)) { Err(subject, "redeclares a component an ancestor declared: a derived template changes it only by relative rows (R3)"); continue; }
                if (derived && c.Params.Count > 0)
                {
                    Err(subject, t.IsPermutation ? "a base supplied by a permutation (VAS 4.3)" : "a base supplied by a derived template: only the root owns skeleton and handle bases (VAS 4.3, R3)");
                    continue;
                }
                if (c.Params.Values.Any(p => p.Unit == ParamUnit.Plan) && derived)
                {
                    Err(subject, "a plan-unit value on a derived template (VAS 4.8)");
                    continue;
                }
                // Handles belong to the root's BODY, never to an L1 part: a component that places a design family
                // takes every parameter base from that family (and its perTemplate supplies), so a handle on it
                // would be a second base the family does not own, and ParamOf would read it first (VAS 4.3 "the one
                // base", R2, 4.8 "a base supplied by anything but its owner"). A meaning-only component may carry
                // handles, but never under one of its purpose's interface names, or a purpose row would move a
                // template number while claiming to move the interface every family of the purpose shares.
                if (c.Params.Count > 0 && c.Design is not null)
                {
                    Err(subject, $"declares handle(s) {string.Join(", ", c.Params.Keys.OrderBy(k => k, StringComparer.Ordinal))} on a component of design '{c.Design}': a base supplied by anything but its owner; its parameters are the family's (VAS 4.3, 4.8)");
                    continue;
                }
                if (c.Purpose is not null && catalog.Purposes.TryGetValue(c.Purpose, out var ownPurpose)
                    && c.Params.Keys.FirstOrDefault(ownPurpose.Interface.ContainsKey) is { } clash)
                {
                    Err(subject, $"declares handle '{clash}', an interface parameter of its purpose '{c.Purpose}': the interface is the families' to implement, never a template base (VAS 3.3, 4.3)");
                    continue;
                }
                // Nor under a surface name: every swatch carries the surface with its one base, so a handle there would
                // be a second base that ParamOf reads first, and the shared finish would stop reaching this component.
                if (c.Params.Keys.FirstOrDefault(catalog.Surface.ContainsKey) is { } surfaceName)
                {
                    Err(subject, $"declares handle '{surfaceName}', a surface parameter every swatch carries (visual-designs.json surface): one declaration, one base (VAS 4.3)");
                    continue;
                }
                var resolved = c with { DeclaredBy = t.Id };
                if (c.Design is not null)
                {
                    if (!catalog.Families.TryGetValue(c.Design, out var fam)) { Err(subject, $"uses design family '{c.Design}', which is not registered (or was refused)"); continue; }
                    if (!fam.IsShared && !fam.Owners.Any(o => chainIds.Contains(o, StringComparer.Ordinal)))
                    {
                        Err(subject, $"uses family '{fam.Id}', whose owners ({string.Join(", ", fam.Owners)}) are not this template or its ancestors (VAS 3.4 item 1)");
                        continue;
                    }
                    resolved = resolved with { Purpose = fam.Purpose };
                    foreach (var (pn, _) in c.PerTemplate)
                        if (!fam.Params.TryGetValue(pn, out var fp) || !fp.PerTemplate)
                            Err(subject, $"supplies '{pn}' in place, which is not a perTemplate parameter of '{fam.Id}' (a base supplied by anything but its owner, VAS 4.3)");
                    resolved = resolved with { PerTemplate = c.PerTemplate.Where(kv => fam.Params.TryGetValue(kv.Key, out var fp) && fp.PerTemplate)
                                                                          .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal) };
                }
                else if (c.Purpose is not null && !catalog.Purposes.ContainsKey(c.Purpose)) { Err(subject, $"declares purpose '{c.Purpose}', which is not in the vocabulary"); continue; }
                if (c.SwatchClass is not null && !Selector.SwatchClasses.Contains(c.SwatchClass)) { Err(subject, $"swatch class '{c.SwatchClass}' is not neutral, saturated or emissive"); continue; }
                if (c.Colour is { } col && !ParamDecl.StagesValid(col.Stages, out var why)) { Err(subject, "colour stages: " + why); continue; }
                comps[c.Name] = resolved;
                order.Add(c.Name);
            }

            foreach (var s in t.Supplies)
            {
                var subject = t.Id + "." + s.Component + "." + s.Param;
                if (t.IsPermutation) { Err(subject, "a base supplied by a permutation (VAS 4.3): a permutation is relative rows and component choices only"); continue; }
                if (!comps.TryGetValue(s.Component, out var c) || c.Design is null || !catalog.Families.TryGetValue(c.Design, out var fam))
                {
                    Err(subject, "supplies a base for a component this chain does not declare");
                    continue;
                }
                if (!fam.Params.TryGetValue(s.Param, out var p) || !p.PerTemplate)
                {
                    Err(subject, $"a base supplied by anything but its owner: '{s.Param}' is {(p is null ? "not a parameter" : "not perTemplate")} of '{fam.Id}' (VAS 4.3)");
                    continue;
                }
                if (c.PerTemplate.ContainsKey(s.Param)) { Err(subject, "a perTemplate base supplied twice in one template chain (VAS 4.3)"); continue; }
                comps[s.Component] = c with { PerTemplate = new Dictionary<string, double>(c.PerTemplate, StringComparer.Ordinal) { [s.Param] = s.Value } };
            }
        }

        // Every perTemplate parameter must have its one base by the end of the chain; a component without one is
        // refused (drawing it at a guessed number would be the silent plausible default R9 forbids).
        foreach (var name in order.ToList())
        {
            var c = comps[name];
            if (c.Design is null || !catalog.Families.TryGetValue(c.Design, out var fam)) continue;
            var missing = fam.Params.Values.Where(p => p.PerTemplate && !c.PerTemplate.ContainsKey(p.Name)).Select(p => p.Name).ToList();
            if (missing.Count == 0) continue;
            Err(c.DeclaredBy + "." + name, $"perTemplate parameter(s) {string.Join(", ", missing)} of '{fam.Id}' were never supplied in this chain");
            comps.Remove(name);
            order.Remove(name);
        }

        var groupMap = new Dictionary<string, (bool, IReadOnlyList<string>)>(StringComparer.Ordinal);
        foreach (var (g, req) in groups)
            groupMap[g] = (req, order.Where(n => comps[n].Exclusive == g).ToList());
        foreach (var name in order)
            if (comps[name].Exclusive is { } g && !groups.ContainsKey(g))
                groupMap[g] = (false, order.Where(n => comps[n].Exclusive == g).ToList());

        return (new ComponentSet(templateId, chainIds, perm?.Id, order.Select(n => comps[n]).ToList(), groupMap, hosts, combos), errors);
    }
}
