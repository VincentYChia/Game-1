using System.Text.Json.Nodes;

namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// What a `when` matched for one entity: the elements and statuses that triggered it (positively, never under
/// `not`), which the strength laws read (a row fires at most once, at its LARGEST trigger strength, VAS 4.3
/// "Deduplication"), and the fact values it read, which provenance uses to say which input token moved something.
/// </summary>
public sealed class WhenMatch
{
    public List<string> Elements { get; } = new();
    public List<string> Statuses { get; } = new();
    public List<string> Facts { get; } = new();
}

/// <summary>
/// The vocabularies a `when` is parsed against (P0-3), handed in by the catalog so the grammar holds no word list of
/// its own:
///   * <see cref="Element"/> canonicalises one element word through visual-rows.json (null: no row, a load error);
///   * <see cref="AnyElement"/> is what `"element": "any"` names: every element of visual-rows.json's `elements`
///     block whose class is presentation, in declared order. So a new element is ONE row there and reaches every
///     `any` row with no other edit, and the damage family (physical and its subtypes, the substrate nearly every
///     weapon carries) never fires one, even on an effect, whose element set keeps the damage rows;
///   * <see cref="Domain"/> turns a domain word or a domain GROUP of visual-designs.json into the domain words it
///     stands for (null: neither, a load error, so a misspelt "armour" or "itme" never silently binds nothing);
///   * <see cref="Selector"/> parses `has`'s selector with the catalog's strictness.
/// </summary>
public sealed record WhenVocab(Func<string, string?> Element, IReadOnlyList<string> AnyElement,
                               Func<string, IReadOnlyList<string>?> Domain, Func<JsonNode?, (Selector?, string?)> Selector)
{
    /// <summary>The one word of `when.element` that is not an element: every presentation element (P0-3).</summary>
    public const string Any = "any";
}

/// <summary>
/// The `when` grammar (VISUAL_ASSET_SYSTEM.md 4.11). Fact keys are a closed list, one per scope of VAS 4.2, plus
/// `has`; the combinators are all, any and not, and a bare object is `all` of its keys. A species or type key matches
/// the named template and every descendant (the entity's ancestry), unless written `{"exact": ...}`. Tier and grade
/// compare with gt, gte, lt, lte and eq. `has` tests the template's DECLARED components at base presence, before the
/// fold, so it can never form a cycle with the fold it gates. An unknown key is a load error of the row.
/// </summary>
public abstract record When
{
    public static readonly When Always = new AllOf(Array.Empty<When>());

    /// <summary>True when this condition holds for the entity. Matches are recorded into <paramref name="m"/> only
    /// where they hold positively.</summary>
    public abstract bool Eval(EntityFacts f, ComponentSet c, WhenMatch? m);

    /// <summary>Every fact key in the tree, `not` branches included (the scope is derived from all of them).</summary>
    public abstract IEnumerable<string> Keys();

    public sealed record AllOf(IReadOnlyList<When> Parts) : When
    {
        public override bool Eval(EntityFacts f, ComponentSet c, WhenMatch? m)
        {
            // Evaluate into a scratch record first: a branch that matched before a later one failed must not leave
            // its triggers behind.
            var local = m is null ? null : new WhenMatch();
            foreach (var p in Parts) if (!p.Eval(f, c, local)) return false;
            Merge(local, m);
            return true;
        }
        public override IEnumerable<string> Keys() => Parts.SelectMany(p => p.Keys());
    }

    public sealed record AnyOf(IReadOnlyList<When> Parts) : When
    {
        public override bool Eval(EntityFacts f, ComponentSet c, WhenMatch? m)
        {
            // Every holding branch records its triggers: the strength is the largest over them (dedup).
            var any = false;
            foreach (var p in Parts)
            {
                var local = m is null ? null : new WhenMatch();
                if (p.Eval(f, c, local)) { any = true; Merge(local, m); }
            }
            return any;
        }
        public override IEnumerable<string> Keys() => Parts.SelectMany(p => p.Keys());
    }

    public sealed record NotOf(When Part) : When
    {
        public override bool Eval(EntityFacts f, ComponentSet c, WhenMatch? m) => !Part.Eval(f, c, null);
        public override IEnumerable<string> Keys() => Part.Keys();
    }

    /// <summary>One fact test. <see cref="Values"/> is any-of; <see cref="Exact"/> stops descendant matching;
    /// <see cref="Compare"/> holds the numeric tests; <see cref="Has"/> the component selector of `has`.</summary>
    public sealed record Fact(string Key, IReadOnlyList<string> Values, bool Exact,
                              IReadOnlyList<(string Op, double Value)> Compare, Selector? Has) : When
    {
        public override IEnumerable<string> Keys() { yield return Key; }

        public override bool Eval(EntityFacts f, ComponentSet c, WhenMatch? m)
        {
            switch (Key)
            {
                case "has":
                    return c.Declared.Any(d => d.BasePresence > 0 && Has!.Matches(d));
                case "tier":
                    if (f.Tier is not { } t || !Compare.All(x => Cmp(x.Op, t, x.Value))) return false;
                    m?.Facts.Add("tier");
                    return true;
                case "grade":
                    if (f.GradeRung is not { } g || !Compare.All(x => Cmp(x.Op, g, x.Value))) return false;
                    m?.Facts.Add("grade");
                    return true;
                case "element":
                {
                    var hit = false;
                    foreach (var v in Values)
                        if (f.Elements.Find(v, f.Domain == ModifierCatalog.EffectDomain) is not null)
                        {
                            hit = true;
                            m?.Elements.Add(v);
                            m?.Facts.Add("element:" + v);
                        }
                    return hit;
                }
                case "status":
                {
                    var hit = false;
                    foreach (var v in Values)
                        if (f.Statuses.ContainsKey(v)) { hit = true; m?.Statuses.Add(v); m?.Facts.Add("status:" + v); }
                    return hit;
                }
            }

            var held = FactValues(f, Key, Exact);
            foreach (var v in Values)
                if (held.Contains(v, StringComparer.OrdinalIgnoreCase))
                {
                    m?.Facts.Add(Key + ":" + v);
                    return true;
                }
            return false;
        }
    }

    private static void Merge(WhenMatch? from, WhenMatch? into)
    {
        if (from is null || into is null) return;
        into.Elements.AddRange(from.Elements);
        into.Statuses.AddRange(from.Statuses);
        into.Facts.AddRange(from.Facts);
    }

    private static bool Cmp(string op, double a, double b) => op switch
    {
        "gt" => a > b, "gte" => a >= b, "lt" => a < b, "lte" => a <= b, _ => a == b,
    };

    /// <summary>The values an entity holds for a string fact key.</summary>
    private static IEnumerable<string> FactValues(EntityFacts f, string key, bool exact) => key switch
    {
        "domain" => One(f.Domain),
        "category" => One(f.Category),
        "species" or "type" => exact ? One(f.Species) : One(f.Species).Concat(f.Ancestry),
        "permutation" => One(f.Permutation),
        "descriptor" => f.Descriptors,
        "material" => One(f.Material).Concat(f.MaterialWords),
        "build" => One(f.Build),
        "weight" => One(f.Weight),
        "role" => One(f.Role),
        "faction" => One(f.Faction),
        "nation" => One(f.Nation),
        "place" => One(f.Place),
        "climate" => One(f.Climate),
        "ability" => f.Abilities,
        "state" => One(f.State),
        _ => Array.Empty<string>(),
    };

    private static IEnumerable<string> One(string? s) => string.IsNullOrEmpty(s) ? Array.Empty<string>() : new[] { s };

    /// <summary>The closed fact keys and the scope each belongs to (VAS 4.11 item 1, 4.2).</summary>
    public static readonly IReadOnlyDictionary<string, Scope?> FactScopes = new Dictionary<string, Scope?>(StringComparer.Ordinal)
    {
        ["domain"] = Scope.Domain, ["category"] = Scope.Category, ["species"] = Scope.Species, ["type"] = Scope.Species,
        ["permutation"] = Scope.Permutation, ["descriptor"] = Scope.Descriptor, ["material"] = Scope.Material,
        ["build"] = Scope.Build, ["weight"] = Scope.Build, ["element"] = Scope.Element, ["tier"] = Scope.Tier,
        ["grade"] = Scope.Grade, ["role"] = Scope.Role, ["faction"] = Scope.Social, ["nation"] = Scope.Social,
        ["place"] = Scope.Social, ["climate"] = Scope.Social, ["ability"] = Scope.Ability, ["status"] = Scope.Status,
        ["state"] = Scope.State,
        // `has` reads the template's declarations, not an entity fact of its own scope: it narrows a row
        // (VAS 3.2's "a frost beast with a mane") without making it compound.
        ["has"] = null,
    };

    private static readonly string[] CompareOps = { "gt", "gte", "lt", "lte", "eq" };

    /// <summary>
    /// Parses a `when` object against the catalog's vocabularies (<see cref="WhenVocab"/>). Groups and `any` are
    /// expanded HERE, at load, into the words they stand for, so the parsed condition is exactly the one a row
    /// listing those words would give (same matches, same recorded facts, same pins): writing `item` or `any` can
    /// never change a look by itself. Any error refuses the row only.
    /// </summary>
    public static When? Parse(JsonNode? node, WhenVocab vocab, out string? error)
    {
        error = null;
        if (node is null) return Always;
        if (node is not JsonObject o) { error = "when is not an object"; return null; }
        var parts = new List<When>();
        foreach (var (k, v) in o)
        {
            When? part;
            switch (k)
            {
                case "all" or "any":
                {
                    if (v is not JsonArray arr) { error = $"when.{k} is not a list"; return null; }
                    var subs = new List<When>();
                    foreach (var s in arr)
                    {
                        var sub = Parse(s, vocab, out error);
                        if (sub is null) return null;
                        subs.Add(sub);
                    }
                    part = k == "all" ? new AllOf(subs) : new AnyOf(subs);
                    break;
                }
                case "not":
                {
                    var sub = Parse(v, vocab, out error);
                    if (sub is null) return null;
                    part = new NotOf(sub);
                    break;
                }
                default:
                    part = ParseFact(k, v, vocab, out error);
                    if (part is null) return null;
                    break;
            }
            parts.Add(part);
        }
        return parts.Count == 1 ? parts[0] : new AllOf(parts);
    }

    private static When? ParseFact(string key, JsonNode? v, WhenVocab vocab, out string? error)
    {
        error = null;
        if (!FactScopes.ContainsKey(key)) { error = $"when has unknown fact key '{key}' (VAS 4.11)"; return null; }

        if (key == "has")
        {
            var (sel, why) = vocab.Selector(v);
            if (sel is null) { error = "when.has: " + why; return null; }
            return new Fact(key, Array.Empty<string>(), false, Array.Empty<(string, double)>(), sel);
        }

        if (key is "tier" or "grade")
        {
            var cmp = new List<(string, double)>();
            if (ParamDecl.Num(v) is { } eq) cmp.Add(("eq", eq));
            else if (v is JsonObject co && co.Count > 0)
                foreach (var (op, n) in co)
                {
                    if (!CompareOps.Contains(op)) { error = $"when.{key} has unknown comparison '{op}'"; return null; }
                    if (ParamDecl.Num(n) is not { } d) { error = $"when.{key}.{op} is not a number"; return null; }
                    cmp.Add((op, d));
                }
            else { error = $"when.{key} is neither a number nor a comparison object"; return null; }
            return new Fact(key, Array.Empty<string>(), false, cmp, null);
        }

        var exact = false;
        var raw = v;
        if (v is JsonObject eo)
        {
            if (key is not ("species" or "type") || eo.Count != 1 || !eo.ContainsKey("exact"))
            {
                error = $"when.{key} object form is only {{\"exact\": ...}} on species or type";
                return null;
            }
            exact = true;
            raw = eo["exact"];
        }
        var values = Words(raw);
        if (values is null || values.Count == 0) { error = $"when.{key} is not a word or a non-empty list of words"; return null; }
        if (key == "element")
        {
            if (values.Contains(WhenVocab.Any, StringComparer.Ordinal))
            {
                // `any` stands alone: beside a named element it would either repeat it or read as a narrowing it
                // is not, and a row author must be able to tell from the file which of the two a row means.
                if (values.Count != 1) { error = "when.element 'any' stands alone: it already names every presentation element"; return null; }
                if (vocab.AnyElement.Count == 0) { error = "when.element 'any' names no element: visual-rows.json declares no presentation element"; return null; }
                values = vocab.AnyElement.ToList();
            }
            else
                for (var i = 0; i < values.Count; i++)
                {
                    var canon = vocab.Element(values[i]);
                    if (canon is null) { error = $"when.element '{values[i]}' does not resolve through visual-rows.json (VAS 4.8)"; return null; }
                    values[i] = canon;
                }
        }
        else if (key == "domain")
        {
            // A group stands for its members, in the group's declared order, each word once.
            var words = new List<string>();
            foreach (var d in values)
            {
                if (vocab.Domain(d) is not { } members) { error = $"when.domain '{d}' is neither a domain nor a domain group of visual-designs.json (VAS 4.2)"; return null; }
                foreach (var w in members) if (!words.Contains(w, StringComparer.Ordinal)) words.Add(w);
            }
            values = words;
        }
        return new Fact(key, values, exact, Array.Empty<(string, double)>(), null);
    }

    internal static List<string>? Words(JsonNode? n)
    {
        if (n is JsonValue v && v.TryGetValue<string>(out var s)) return new List<string> { s };
        if (n is not JsonArray a) return null;
        var list = new List<string>();
        foreach (var e in a)
        {
            if (e is not JsonValue ev || !ev.TryGetValue<string>(out var w)) return null;
            list.Add(w);
        }
        return list;
    }
}
