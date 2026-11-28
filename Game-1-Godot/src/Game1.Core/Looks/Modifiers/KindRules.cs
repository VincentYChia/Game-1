namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// What may modify what (VISUAL_ASSET_SYSTEM.md 4.6), as a function so the loader and the fold apply ONE table. A
/// compound row gets the intersection of its scopes' permissions: every one of its scopes must be allowed.
///
/// Two checks need the component and so run in the fold rather than at load (the loader cannot see a template):
/// tier on the structure of a component (allowed only on a `rung` component or one whose family reads mid or close,
/// inside the template's envelope), and grade or role on a presence aimed by purpose or meaning rather than by design
/// (structure or flair depends on the family that answers). Each is refused PER COMPONENT, recorded in provenance as
/// a refusal, and the rest of the row still applies. Aimed by `design:` the family is known, so the loader refuses the
/// row outright.
///
/// The table can only be NARROWED, and only as data: a <see cref="KindBan"/> (visual-modifiers.json `bans`) forbids
/// more inside some entity domains, never less anywhere.
/// </summary>
public static class KindRules
{
    /// <summary>The runtime scopes (VAS 4.2, "Baked or runtime"). Everything else, the seed included, is baked.</summary>
    public static bool Runtime(Scope s) => s is Scope.Status or Scope.State;

    /// <summary>
    /// Null when <paramref name="scope"/> may modify a parameter of <paramref name="kind"/>, else why not.
    /// <paramref name="physique"/>: every descriptor word the row tests is a declared physique word (VAS 4.6: a
    /// descriptor may touch bulk only through those). The seed's jitter-range condition on shape and jitter is
    /// checked by the caller against the parameter's declared range.
    /// </summary>
    public static string? Refusal(Scope scope, ParamKind kind, bool physique = false)
    {
        var s = scope.ToString().ToLowerInvariant();
        var k = ParamDecl.Word(kind);
        switch (kind)
        {
            case ParamKind.Shape:
                if (scope is Scope.Grade or Scope.Role) return $"{s} may not modify shape: silhouettes ignore grade, tier carries shape, and villagers are the same parts muted (VAS 4.6)";
                if (Runtime(scope)) return $"{s} is a runtime scope and may not modify shape: no runtime change rebuilds geometry (VAS 4.6)";
                return null;
            case ParamKind.Bulk:
                // Domain is the house-style knob of one whole domain: the owner's "everything should be more thin" is
                // ONE armor-domain row that scales every layer step (THIN_FINISH method, PROPOSAL 3.3). VAS 4.6's
                // "may NOT" column names tier, grade, role and the runtime scopes; a domain row cannot tell one item's
                // tier, grade or wearer from another's, so it cannot make bulk carry quality or presentation (decision
                // 9.26 in API.md, a VAS 4.6 amendment for R0).
                if (scope is Scope.Species or Scope.Permutation or Scope.Build or Scope.Element or Scope.Ability or Scope.Domain) return null;
                if (scope == Scope.Descriptor) return physique ? null : "a descriptor may modify bulk only through a declared physique word (VAS 4.6)";
                if (scope == Scope.Tier) return "tier may not modify bulk: tier is quality, not bulk (R12, VAS 4.6)";
                return $"{s} may not modify bulk (VAS 4.6: domain, species or type, permutation, build or weight, element, ability, and physique descriptors only)";
            case ParamKind.HitBearing:
                return scope is Scope.Species or Scope.Permutation or Scope.Build
                    ? null
                    : $"{s} may not modify a hit-bearing parameter: hit numbers derive from the template and the build, and presentation never moves them (R13, VAS 4.6)";
            case ParamKind.Structure:
                if (scope is Scope.Grade or Scope.Role) return $"{s} may not modify structure: silhouette is decided at bake time, never by grade or role (VAS 4.6)";
                if (Runtime(scope) || scope == Scope.Seed) return $"{s} may not modify structure (VAS 4.6)";
                return null;
            case ParamKind.Flair:
                return Runtime(scope) || scope == Scope.Seed ? $"{s} may not modify flair (VAS 4.6)" : null;
            case ParamKind.Detail or ParamKind.Colour or ParamKind.Finish:
                return Runtime(scope) ? $"{s} is a runtime scope and may not modify {k}: runtime scopes reach emission, overlay and pose only (VAS 4.6, 5.1)" : null;
            case ParamKind.Emission or ParamKind.Overlay or ParamKind.Pose:
                return null;
            case ParamKind.Jitter:
                return scope == Scope.Seed ? null : $"only the seed may modify a jitter parameter (VAS 4.6); {s} may not";
        }
        return $"unknown kind {k}";
    }

    /// <summary>The first refusal over every scope of a row (the intersection of permissions), or null.</summary>
    public static string? Refusal(IEnumerable<Scope> scopes, ParamKind kind, bool physique = false)
    {
        foreach (var s in scopes)
            if (Refusal(s, kind, physique) is { } why) return why;
        return null;
    }

    /// <summary>
    /// Armor WEIGHT is not the body's build. `weight` shares the build scope (VAS 4.2's table puts "build or weight" in
    /// one row, and bulk lists both), but VAS 4.6 lets only "species or type, permutation, build" move a hit-bearing
    /// parameter, and R13 derives hit numbers from "the body template and the build": a heavy outfit may look bulkier,
    /// never change what a strike reaches. So a row that tests `weight` (anywhere in its `when`) may not move a
    /// hit-bearing parameter, whatever else it tests. Null when allowed.
    /// </summary>
    public static string? WeightOnHitBearing(IEnumerable<string> whenKeys, ParamKind kind) =>
        kind == ParamKind.HitBearing && whenKeys.Contains("weight", StringComparer.Ordinal)
            ? "armor weight may not modify a hit-bearing parameter: hit numbers derive from the body template and its build, never from what it wears (R13, VAS 4.6)"
            : null;

    /// <summary>
    /// Whether a row is caught by one word of a ban's `by` list. "seed" catches a seeded row. Any other word is a `when`
    /// key: it catches a row that tests it, or, for tier, grade, status and state, a row whose strength law carries that
    /// key's scope (tierQ, atTier, grade, remaining, phase), so moving a test from the `when` into the law slips past a
    /// ban no more than past the kind table (decision 9.4). A key that shares its scope with another (weight with
    /// build, type with species, the social keys) catches only through its own test, so a weight ban never binds the
    /// body's build.
    /// </summary>
    public static bool Catches(IReadOnlyList<Scope> scopes, IEnumerable<string> whenKeys, string word)
    {
        if (word == "seed") return scopes.Contains(Scope.Seed);
        if (whenKeys.Contains(word, StringComparer.Ordinal)) return true;
        return LawScopes.TryGetValue(word, out var s) && scopes.Contains(s);
    }

    private static readonly IReadOnlyDictionary<string, Scope> LawScopes = new Dictionary<string, Scope>(StringComparer.Ordinal)
    {
        ["tier"] = Scope.Tier, ["grade"] = Scope.Grade, ["status"] = Scope.Status, ["state"] = Scope.State,
    };

    /// <summary>
    /// The first ban that forbids this move for an entity of <paramref name="domain"/>, as its refusal, or null. Run in
    /// the fold, per component, where the entity's domain is known; the loader runs <see cref="BannedAtLoad"/>.
    /// </summary>
    public static string? Banned(IEnumerable<KindBan> bans, string? domain, IReadOnlyList<Scope> scopes,
                                 IReadOnlyList<string> whenKeys, ParamKind kind, string param)
    {
        foreach (var b in bans)
            if (b.InDomain(domain) && b.Covers(kind, param) && b.By.Any(w => Catches(scopes, whenKeys, w))) return b.Refusal(param);
        return null;
    }

    /// <summary>
    /// The load-time half: a row whose `when` PINS the entity domain (every entity it can match is of the pinned
    /// domains) and whose every pinned domain a ban covers is refused at load, a typed load error like the kind table's
    /// (VAS 4.8). A row that does not pin its domain loads, and the fold refuses its effect per entity.
    /// </summary>
    public static string? BannedAtLoad(IEnumerable<KindBan> bans, IReadOnlyCollection<string>? pinned, IReadOnlyList<Scope> scopes,
                                       IReadOnlyList<string> whenKeys, ParamKind kind, string param)
    {
        if (pinned is null || pinned.Count == 0) return null;
        foreach (var b in bans)
            if (pinned.All(b.InDomain) && b.Covers(kind, param) && b.By.Any(w => Catches(scopes, whenKeys, w))) return b.Refusal(param);
        return null;
    }

    /// <summary>The fold-time structure rule: tier may move a component's structure only when the component is a
    /// `rung` or its family reads mid or close (VAS 4.6).</summary>
    public static string? TierOnStructure(ComponentDecl c, DesignDecl? family) =>
        c.Rung || family?.Read is "mid" or "close"
            ? null
            : $"tier may not move the structure of '{c.Name}': it is not a rung and its family reads far (VAS 4.6)";
}

/// <summary>
/// A domain ban (visual-modifiers.json `bans`; THIN_FINISH method, PROPOSAL 3.5's "what it never moves" column): inside
/// the named entity domains, a row caught by a word of <see cref="By"/> (a `when` key, or "seed") may not move a
/// parameter of one of <see cref="Kinds"/> or named in <see cref="Params"/>. VAS 4.6's table is ONE table for every
/// domain; a ban only narrows it, inside some domains, for a rule that holds for items but not for every body: element
/// never thickens armor or a held item (frost may still thicken a beast's mane), tier and grade never change an
/// item's base colour, weight never colours, and the seed varies an item only through variation.phase. A ban can never
/// widen what the table allows, and an item rule written as data reaches every item, including one nobody has made yet.
/// </summary>
public sealed record KindBan(string Name, IReadOnlyList<string> Domains, IReadOnlyList<string> By,
                             IReadOnlyList<ParamKind> Kinds, IReadOnlyList<string> Params, string Why)
{
    public bool Covers(ParamKind kind, string param) => Kinds.Contains(kind) || Params.Contains(param, StringComparer.Ordinal);

    public bool InDomain(string? domain) => domain is not null && Domains.Contains(domain, StringComparer.OrdinalIgnoreCase);

    public string Refusal(string param) =>
        $"ban '{Name}' ({string.Join(", ", Domains)}): {string.Join(" or ", By)} may not move '{param}': {Why}";
}
