using System.Text;

namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// How one resolved value was made (VISUAL_ASSET_SYSTEM.md 4.7 item 1), e.g.
/// <c>horn.length = 1.27 [base 1.1 (horn.ram); x1.12 tier ...; +0.03 element ...]</c>: its base and owner, every
/// contribution with the row, effect, law and strength that made it, stage by stage, and every notice (clamped from
/// x, a cap that crossed a floor, toward scaled to towardMax, a soft range left).
/// </summary>
public sealed record ValueTrace(string Component, string Param, double Base, string BaseOwner, double Value,
                                IReadOnlyList<string> Steps, IReadOnlyList<string> Notices, bool IsColour = false)
{
    public bool Moved => !Value.Equals(Base);

    public override string ToString()
    {
        // A colour is three channels through its stages: its line names the swatch and how its base was made, then
        // every stage's contributions, then the result (the last notice), with no single number to print.
        if (IsColour) return $"{Component}.colour  [{string.Join("; ", Steps.Prepend(BaseOwner).Concat(Notices))}]";
        var body = new List<string> { $"base {Fold.N(Base)} ({BaseOwner})" };
        body.AddRange(Steps);
        body.AddRange(Notices);
        return $"{Component}.{Param} = {Fold.N(Value)}  [{string.Join("; ", body)}]";
    }
}

/// <summary>
/// The entity's sentence and the per-value trace (VAS 4.7, R9; FOLD_IN 3.3 item 3). The sentence lists the template
/// and permutation, each row that fired with the facts that triggered it, each row superseded and by which, each
/// presence change and veto, each design a presence add brought in and on which host, each fallback family, each
/// "no host" effect, each refusal of an effect on one component (a kind ban only the template could decide), each
/// MISS, and every input token with its class, the ones that moved nothing listed apart. Domain carriers
/// (BodyRecipe.Derivation, LookRecipe, ArmorSentence, HeldSentence) append <see cref="Lines"/>; none of it is hashed.
/// </summary>
public sealed class Provenance
{
    public string Template { get; init; } = "";
    public string? Permutation { get; init; }
    public List<string> Fired { get; } = new();
    public List<string> Superseded { get; } = new();
    public List<string> Presence { get; } = new();
    public List<string> Instantiated { get; } = new();
    public List<string> Fallbacks { get; } = new();
    public List<string> NoHost { get; } = new();
    public List<string> Refusals { get; } = new();
    public List<string> Misses { get; } = new();
    public List<string> Notices { get; } = new();
    public List<TokenClass> Tokens { get; } = new();
    public List<string> Unused { get; } = new();
    public List<ValueTrace> Values { get; } = new();
    public DependencyRecord Dependencies { get; init; } = new();

    /// <summary>The sentence, one line per fact, in a fixed order (deterministic text for logs and dumps).</summary>
    public IReadOnlyList<string> Lines()
    {
        var l = new List<string>
        {
            $"template {(Template.Length == 0 ? "(none)" : Template)}{(Permutation is null ? "" : " permutation " + Permutation)}",
        };
        l.AddRange(Fired.Select(x => "fired " + x));
        l.AddRange(Superseded.Select(x => "superseded " + x));
        l.AddRange(Presence.Select(x => "presence " + x));
        l.AddRange(Instantiated.Select(x => "brought in " + x));
        l.AddRange(Fallbacks.Select(x => "fallback family used " + x));
        l.AddRange(NoHost.Select(x => "no host " + x));
        l.AddRange(Refusals.Select(x => "refused " + x));
        l.AddRange(Misses.Select(x => "MISS " + x));
        l.AddRange(Notices.Select(x => "notice " + x));
        l.AddRange(Tokens.Select(t => $"token '{t.Token}' {t.Class}{(t.Fact is null ? "" : " -> " + t.Fact)}"));
        if (Unused.Count > 0) l.Add("moved nothing: " + string.Join(", ", Unused.Select(t => "'" + t + "'")));
        l.AddRange(Values.Where(v => v.Moved || v.Notices.Count > 0).Select(v => v.ToString()));
        l.Add("depends on " + Dependencies.Text());
        return l;
    }

    public override string ToString() => string.Join("\n", Lines());
}

/// <summary>
/// The dependency record of one resolution (VAS 4.7 item 4): the IDs of every design family (with its version),
/// template, L3 combination row and modifier row it used. Its canonical hash is what a cache registry may key on
/// (FOLD_IN 3.3 item 5), and the catalog-wide <see cref="DependencyIndex"/> inverts it into "who uses this".
/// </summary>
public sealed class DependencyRecord
{
    public SortedSet<string> Families { get; } = new(StringComparer.Ordinal);
    public List<string> Templates { get; } = new();
    public SortedSet<string> Combinations { get; } = new(StringComparer.Ordinal);
    public SortedSet<string> Rows { get; } = new(StringComparer.Ordinal);

    public string Text() =>
        "families=" + string.Join(",", Families) + "|templates=" + string.Join(",", Templates) +
        "|combinations=" + string.Join(",", Combinations) + "|rows=" + string.Join(",", Rows);

    public ulong Hash() => Seed.Fnv1a64(Text());
}

/// <summary>
/// The dependency index (FOLD_IN 3.3 item 3; VAS 7.4's one-change drill reads it): for every family, template,
/// combination row and modifier row, the entities whose resolution used it. Built by the catalog run over every
/// entity a domain resolves; deterministic (ordinal order throughout).
/// </summary>
public sealed class DependencyIndex
{
    private readonly SortedDictionary<string, SortedSet<string>> _users = new(StringComparer.Ordinal);

    public void Add(string entity, DependencyRecord r)
    {
        foreach (var f in r.Families) Use("family:" + f, entity);
        foreach (var t in r.Templates) Use("template:" + t, entity);
        foreach (var c in r.Combinations) Use("combination:" + c, entity);
        foreach (var row in r.Rows) Use("row:" + row, entity);
    }

    private void Use(string key, string entity)
    {
        if (!_users.TryGetValue(key, out var set)) _users[key] = set = new SortedSet<string>(StringComparer.Ordinal);
        set.Add(entity);
    }

    /// <summary>The users of one dependency key ("family:horn.ram@1", "row:element.frost", ...).</summary>
    public IReadOnlyCollection<string> UsersOf(string key) => _users.TryGetValue(key, out var s) ? s : Array.Empty<string>();

    public IEnumerable<string> Keys => _users.Keys;

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var (k, v) in _users) sb.Append(k).Append(": ").AppendJoin(", ", v).Append('\n');
        return sb.ToString();
    }
}
