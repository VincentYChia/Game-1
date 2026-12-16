using Game1.Core.Data;

namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// An input token and its class (VISUAL_ASSET_SYSTEM.md 5.1 step 2): template noun, permutation word, element,
/// material or colour word, grade word, descriptor word, ignored (classified, and deliberately moving nothing yet,
/// such as behaviour words pending the owner, FOLD_IN 7 Q3) or unclassified. Every token is printed with its class,
/// and every token that moved nothing is listed (R9), because unmatched creature words such as "glacier", "rare" and
/// "boss" leave no record today.
/// </summary>
public sealed record TokenClass(string Token, string? Class, string? Fact);

/// <summary>
/// The READ-ONLY inputs of one entity (FOLD_IN 3.1 EntityFacts.cs; VAS 5.1 step 1). The domain adapter builds it
/// from content fields (never from tags written into content) and the stack never changes it. Every field is
/// optional: an absent fact simply matches no row that tests it.
///
/// <see cref="Elements"/> comes from <see cref="VisualRows.ResolveSet"/>: every presentation element with its share,
/// riders included, damage rows kept apart for effects. <see cref="SeedKey"/> is the stable identity the seed stage
/// hashes (an enemy ID, an item ID, an NPC ID): variation is a function of identity, never of time or chance (R13).
/// </summary>
public sealed record EntityFacts
{
    /// <summary>One domain word of visual-designs.json `domains.words` (<see cref="ModifierCatalog.Domains"/>; P0-3).
    /// The domains are data, not a list here: a row or a ban may also name a domain group (`item`), which the catalog
    /// expands at load, but an entity is always of exactly one domain.</summary>
    public string Domain { get; init; } = "";
    public string? Category { get; init; }
    public string? Species { get; init; }

    /// <summary>The species' ancestors in the template tree, nearest first: a `{"species": "nerrus"}` row reaches a
    /// people derived from Nerrus (VAS 4.11 item 2).</summary>
    public IReadOnlyList<string> Ancestry { get; init; } = Array.Empty<string>();

    public string? Permutation { get; init; }
    public int? Tier { get; init; }

    /// <summary>The entity's tier minus its source member's (migration rows only, VAS 4.14); may be negative.</summary>
    public int? TierDelta { get; init; }

    /// <summary>The grade rung from the shared grade vocabulary (<see cref="ModifierCatalog.GradeOf"/>).</summary>
    public int? GradeRung { get; init; }

    /// <summary>Grade progress in [0, 1]: the `grade` strength law (VAS 4.3).</summary>
    public double GradeProgress { get; init; }

    /// <summary>Every input token (tags, name words, ability IDs, material and colour words), with the class the
    /// adapter already knows (template noun, permutation word) or null for the stack to classify.</summary>
    public IReadOnlyList<TokenClass> Tokens { get; init; } = Array.Empty<TokenClass>();

    public IReadOnlyList<string> Descriptors { get; init; } = Array.Empty<string>();
    public string? Material { get; init; }

    /// <summary>Material and colour words beyond the item's own material token (a creature's "copper", "bone").</summary>
    public IReadOnlyList<string> MaterialWords { get; init; } = Array.Empty<string>();

    public string? Build { get; init; }
    public string? Weight { get; init; }
    public ElementSet Elements { get; init; } = ElementSet.Empty;
    public string? Role { get; init; }
    public string? Faction { get; init; }
    public string? Nation { get; init; }
    public string? Place { get; init; }
    public string? Climate { get; init; }
    public IReadOnlyList<string> Abilities { get; init; } = Array.Empty<string>();

    /// <summary>Runtime statuses and their remaining fraction in [0, 1] (the `remaining` law).</summary>
    public IReadOnlyDictionary<string, double> Statuses { get; init; } = new Dictionary<string, double>();

    /// <summary>Runtime state (telegraph, recovery, corpse, dissolve) and its progress (the `phase` law).</summary>
    public string? State { get; init; }
    public double Phase { get; init; }

    /// <summary>The colour references the adapter resolved (VAS 4.3 item 3): "word" (the entity's colour or material
    /// word swatch, today's lexicon.colourWords, later the one material table) and "material" (its material swatch),
    /// in sRGB [0, 1]. An absent reference is a recorded "no reference", never a guessed colour.</summary>
    public IReadOnlyDictionary<string, (double R, double G, double B)> Refs { get; init; } =
        new Dictionary<string, (double R, double G, double B)>();

    public string SeedKey { get; init; } = "";
}
