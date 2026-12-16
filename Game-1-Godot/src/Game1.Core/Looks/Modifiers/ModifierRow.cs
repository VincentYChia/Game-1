using System.Text.Json.Nodes;

namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// The kinds of fact that trigger a row (VISUAL_ASSET_SYSTEM.md 4.2). The number is the canonical sort order of the
/// fold (VAS 4.3 item 2): effects are summed scope by scope, then by row ID, then by effect index, so the result is
/// bit-stable however the files list their rows. A row never states its scope; it is derived from its `when` keys
/// (VAS 4.11 item 6).
/// </summary>
public enum Scope
{
    Global = 1, Domain = 2, Category = 3, Species = 4, Permutation = 5, Descriptor = 6, Material = 7, Build = 8,
    Element = 9, Compound = 10, Tier = 11, Grade = 12, Role = 13, Social = 14, Ability = 15, Status = 16, State = 17,
    Seed = 18,
}

/// <summary>The closed strength laws (VAS 4.3). A new law is an amendment to VAS, never a data row. TierDelta exists
/// only on migration rows (VAS 4.14), which only the test fixtures may hold.</summary>
public enum StrengthLaw { One, TierQ, AtTier, ElementShare, Grade, Remaining, Phase, TierDelta }

/// <summary>The five operations (VAS R5, R6). There is no set, no replace and no bare value: a modifier adds or
/// multiplies; `toward` is an add computed from data; floor and cap are bounds after the multipliers.</summary>
public enum OpKind { Add, Mul, Toward, Floor, Cap }

/// <summary>The three layers (VAS R2). An effect names its layer so provenance and the review sheet can say at which
/// layer a value moved.</summary>
public enum Layer { L1, L2, L3 }

/// <summary>
/// A reference an operation computes from (VAS 4.3 item 3): never a literal. The namespaces are closed:
/// <c>element</c> (the row's triggering element, else the primary; its visual-rows colour), <c>word</c> (the entity's
/// colour or material word swatch), <c>material</c> (the entity's material swatch) and <c>base</c> (the parameter's
/// own base). A colour reference names a channel (hue, saturation, value or rgb) that must match the parameter it
/// moves; <c>base</c> names none. <see cref="Scale"/> multiplies the referenced value (`{"to": "element.saturation",
/// "scale": 0.5}` is the creature saturation floor).
/// </summary>
public sealed record RefSpec(string Namespace, string? Channel, double Scale)
{
    public override string ToString() => (Channel is null ? Namespace : Namespace + "." + Channel) +
                                         (Scale == 1 ? "" : " x" + ParamDecl.Fmt(Scale));

    public static readonly IReadOnlyList<string> Namespaces = new[] { "element", "word", "material", "base" };
}

/// <summary>
/// One effect of a row (VAS 4.4): a layer, a selector, a parameter, a stage where the channel has several, and one
/// operation. Exactly one of the operation payloads is set: <see cref="Amount"/> (add, mul; or a seeded add),
/// <see cref="Toward"/> with <see cref="Factor"/>, or a bound (<see cref="Bound"/> reference, or the declared
/// <see cref="BoundName"/> of a scope).
/// </summary>
public sealed record Effect
{
    public int Index { get; init; }
    public Layer Layer { get; init; }
    public Selector Select { get; init; } = Selector.Empty;
    public string Param { get; init; } = "";
    public string Stage { get; init; } = ParamDecl.MainStage;
    public OpKind Op { get; init; }

    /// <summary>add's amount or mul's factor.</summary>
    public double Amount { get; init; }

    /// <summary>A SEEDED add (VAS 4.2 scope 18): the amount is <see cref="Seed.Range"/> over the entity's seed key
    /// plus ":" + this channel, inside [SeedLo, SeedHi]. The one way variation enters the fold: no RNG, no clock.</summary>
    public string? SeedChannel { get; init; }
    public double SeedLo { get; init; }
    public double SeedHi { get; init; }

    public RefSpec? Toward { get; init; }
    public double Factor { get; init; }

    public RefSpec? Bound { get; init; }
    public string? BoundName { get; init; }

    public bool Seeded => SeedChannel is not null;
}

/// <summary>
/// A modifier row (VAS 4.1, FOLD_IN 3.1 ModifierRow.cs): an ID, a `when`, a strength law, an optional supersedes
/// list, the migration flag and its effects. <see cref="Scopes"/> are derived from the `when` keys; a row with keys
/// from several scopes is a compound row, sorted at the latest of its scopes (<see cref="SortScope"/>) and limited to
/// the intersection of their permissions (VAS 4.6, 4.11 item 6). A row whose effects are seeded is a seed-scope row.
/// </summary>
public sealed record ModifierRow
{
    public string Id { get; init; } = "";
    public string Source { get; init; } = "";
    public When When { get; init; } = When.Always;
    public StrengthLaw Law { get; init; } = StrengthLaw.One;

    /// <summary>atTier:N's N.</summary>
    public int LawTier { get; init; }

    public IReadOnlyList<string> Supersedes { get; init; } = Array.Empty<string>();
    public bool Migration { get; init; }
    public IReadOnlyList<Effect> Effects { get; init; } = Array.Empty<Effect>();

    /// <summary>The scopes of its `when` keys (Global when it has none), plus Seed for a seeded row.</summary>
    public IReadOnlyList<Scope> Scopes { get; init; } = new[] { Scope.Global };

    public bool IsCompound => Scopes.Count > 1;

    /// <summary>The latest of its scopes: the canonical sort position of its effects.</summary>
    public Scope SortScope => Scopes.Max();

    public string LawText => Law switch
    {
        StrengthLaw.One => "one", StrengthLaw.TierQ => "tierQ", StrengthLaw.AtTier => "atTier:" + LawTier,
        StrengthLaw.ElementShare => "elementShare", StrengthLaw.Grade => "grade", StrengthLaw.Remaining => "remaining",
        StrengthLaw.Phase => "phase", _ => "tierDelta",
    };

    public string ScopeText => IsCompound ? "compound(" + string.Join("x", Scopes.Select(s => s.ToString().ToLowerInvariant())) + ")"
                                          : SortScope.ToString().ToLowerInvariant();

    internal static readonly HashSet<string> RowKeys = new(StringComparer.Ordinal)
        { "when", "strength", "supersedes", "migration", "effects", "why" };

    internal static readonly HashSet<string> EffectKeys = new(StringComparer.Ordinal)
        { "layer", "select", "param", "stage", "add", "mul", "toward", "floor", "cap", "why" };

    internal static readonly string[] OpWords = { "add", "mul", "toward", "floor", "cap" };

    /// <summary>Parses a strength-law word; false for an unknown law (a load error of the row, VAS 4.8).</summary>
    public static bool TryLaw(string? word, out StrengthLaw law, out int tier)
    {
        law = StrengthLaw.One; tier = 0;
        switch (word)
        {
            case null or "one": return true;
            case "tierQ": law = StrengthLaw.TierQ; return true;
            case "elementShare": law = StrengthLaw.ElementShare; return true;
            case "grade": law = StrengthLaw.Grade; return true;
            case "remaining": law = StrengthLaw.Remaining; return true;
            case "phase": law = StrengthLaw.Phase; return true;
            case "tierDelta": law = StrengthLaw.TierDelta; return true;
        }
        if (word.StartsWith("atTier:", StringComparison.Ordinal) && int.TryParse(word.AsSpan(7), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1)
        {
            law = StrengthLaw.AtTier; tier = n; return true;
        }
        return false;
    }

    /// <summary>
    /// Parses a reference (`{"to": "element.hue", "scale": 0.5}` or, inside toward, `"f"` beside it). A literal
    /// (`{"to": 0.5}` or a bare number) is refused: the target of every computed operation is data (VAS 4.3 item 3).
    /// </summary>
    internal static RefSpec? ParseRef(JsonNode? toNode, double scale, out string? error)
    {
        error = null;
        if (toNode is JsonValue tv && tv.GetValueKind() == System.Text.Json.JsonValueKind.Number)
        {
            error = "a literal target is not allowed: toward, floor and cap compute from a reference (VAS 4.3, R6)";
            return null;
        }
        var text = toNode is JsonValue sv && sv.TryGetValue<string>(out var s) ? s : null;
        if (text is null) { error = "the reference 'to' is not a word"; return null; }
        var dot = text.IndexOf('.');
        var ns = dot < 0 ? text : text[..dot];
        var ch = dot < 0 ? null : text[(dot + 1)..];
        if (!RefSpec.Namespaces.Contains(ns)) { error = $"reference '{text}' names no reference namespace ({string.Join(", ", RefSpec.Namespaces)})"; return null; }
        if (ns == "base" && ch is not null) { error = $"reference '{text}': base takes no channel"; return null; }
        if (ns != "base" && (ch is null || !ParamDecl.IsColourChannel(ch)))
        {
            error = $"reference '{text}' needs a colour channel (hue, saturation, value or rgb)";
            return null;
        }
        if (!(scale > 0)) { error = $"reference '{text}' scale must be above 0"; return null; }
        // A hue is an angle on a circle, so "half the element's hue" names no colour: a scale there would be ignored
        // by the fold, and an accepted-then-ignored field is the silent plausible default R9 forbids.
        if (ch == "hue" && scale != 1) { error = $"reference '{text}' takes no scale: a hue is an angle, and a scaled angle names no colour"; return null; }
        return new RefSpec(ns, ch, scale);
    }
}
