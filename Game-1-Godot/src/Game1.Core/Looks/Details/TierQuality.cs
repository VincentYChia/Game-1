namespace Game1.Core.Looks;

/// <summary>
/// D120, the fancy knife: the ONLY tier arithmetic in the game's gear (people spec 3.7.8). The owner: "As they get
/// fancier they might get a bit longer, but more than anything they get more elaborate, appear sharper, more polished".
/// So one progress per tier, q(t) = (t - 1) / 3, and one law per (axis, quantity) - "a second constant on the same axis
/// is a BUG" (VTL:230) - read by armor and held items alike from gear-details.json's <c>tiers</c> table through these
/// functions and nothing else. Size is no axis (R3, R3b): no row here can make a tier bulkier.
///
/// Foundation-owned: F1c froze the signatures (spec 4.8), F2a fills the bodies. Every lookup of a row that does not
/// exist, or of the wrong type, throws: a tier number that silently fell back to a default is exactly the kind of
/// plausible miss the creature build's audit found 68 of (memory: "every finding was a SILENT PLAUSIBLE DEFAULT").
/// </summary>
public static class TierQuality
{
    /// <summary>q(t) = (t - 1) / 3: 0 at T1 ("serviceable"), 1 at T4 ("masterwork"). The law itself, so it is written
    /// here once and never again; a tier outside 1-4 is a caller's bug and throws.</summary>
    public static double Q(int tier)
    {
        if (tier is < GearGrammar.MinTier or > GearGrammar.MaxTier)
            throw new ArgumentOutOfRangeException(nameof(tier), tier, "a gear tier is 1-4 (people spec 3.7.8)");
        return (tier - 1) / 3.0;
    }

    /// <summary>A numeric row at a tier: a lerp row's [t1, t4] lerped by q, a numeric rung's entry, or a gated row's
    /// single number (0 below its <c>from</c>).</summary>
    public static double Number(string row, int tier, GearDetailsConfig cfg)
    {
        var r = Row(row, cfg);
        var q = Q(tier);
        switch (r.Type)
        {
            case GearGrammar.TierRowType.Lerp:
                return Lerp(r.Numbers![0], r.Numbers![1], q);
            case GearGrammar.TierRowType.Rung when r.Numbers is { } rung:
                return rung[tier - 1];
            case GearGrammar.TierRowType.Gated when r.Numbers is { Count: 1 } single:
                return tier >= r.From ? single[0] : 0.0;
            default:
                throw new InvalidOperationException($"tier row '{row}' is a {Kind(r)}, which has no single number " +
                                                    "(a word rung reads through Word, a gated row's quantities through Number(row, quantity))");
        }
    }

    /// <summary>
    /// A NAMED quantity of a gated row at a tier: edgeHighlight's <c>width</c>, <c>widthHeld</c> and <c>value</c>, each
    /// [at from, at T4] lerped from the row's <c>from</c> tier to T4 (T2 0.004 / T3 0.003 / T4 0.002), 0 below it. An
    /// overload beside spec 4.8's <see cref="Number(string, int, GearDetailsConfig)"/>, because a row id may itself be
    /// dotted (<c>tipRatio.crest</c>) and "row.quantity" in one string would be ambiguous.
    ///
    /// WHY ITS OWN PROGRESS. A gated row enters at <c>from</c> (the edge highlight at T2) and its numbers run from its
    /// first tier to the masterwork, so its progress is (t - from) / (4 - from), not q(t): with q the T2 edge line would
    /// already be a third of the way to T4's and the "fine" tier would lose its rung. A row gated at T4 is its T4 value.
    /// </summary>
    public static double Number(string row, string quantity, int tier, GearDetailsConfig cfg)
    {
        var r = Row(row, cfg);
        Q(tier);
        if (r.Type != GearGrammar.TierRowType.Gated)
            throw new InvalidOperationException($"tier row '{row}' is a {Kind(r)}; only a gated row has named quantities");
        if (!r.Quantities.TryGetValue(quantity, out var ends))
            throw new KeyNotFoundException($"tier row '{row}' has no quantity '{quantity}' " +
                                           $"(it has {string.Join(", ", r.Quantities.Keys.OrderBy(k => k, StringComparer.Ordinal))})");
        var from = r.From!.Value;
        if (tier < from) return 0.0;
        var p = from >= GearGrammar.MaxTier ? 1.0 : (tier - from) / (double)(GearGrammar.MaxTier - from);
        return Lerp(ends[0], ends[1], p);
    }

    /// <summary>A word rung at a tier: <c>ornament</c>, <c>buckle</c>, <c>stamp</c>, <c>w.crease</c>.</summary>
    public static string Word(string row, int tier, GearDetailsConfig cfg)
    {
        var r = Row(row, cfg);
        Q(tier);
        return r.Type == GearGrammar.TierRowType.Rung && r.Words is { } words
            ? words[tier - 1]
            : throw new InvalidOperationException($"tier row '{row}' is a {Kind(r)}, not a word rung");
    }

    /// <summary>Whether a gated row is on at a tier (<c>thread</c>, <c>rowEdge</c>, <c>eyelets</c>, <c>inkBright</c>,
    /// <c>edgeHighlight</c>): on from its <c>from</c> and every tier after (it enters and stays).</summary>
    public static bool On(string row, int tier, GearDetailsConfig cfg)
    {
        var r = Row(row, cfg);
        Q(tier);
        return r.Type == GearGrammar.TierRowType.Gated
            ? tier >= r.From!.Value
            : throw new InvalidOperationException($"tier row '{row}' is a {Kind(r)}, not a gated row");
    }

    /// <summary>The density law's pitch: pitch1 / d(t), d the <c>density</c> row (spec 3.7.3 item 1: pitch, not count;
    /// a longer Nerrus forearm gets more rivets at the same pitch).</summary>
    public static double Pitch(double pitch1, int tier, GearDetailsConfig cfg) => pitch1 / Number(DensityRow, tier, cfg);

    /// <summary>The density law's echo count: round(n1 x d(t)), half up (spec 3.7.3 item 2: more lames means thinner
    /// lames over a fixed span, never a longer cascade or a thicker stack).</summary>
    public static int Count(int n1, int tier, GearDetailsConfig cfg)
        => (int)Math.Floor(n1 * Number(DensityRow, tier, cfg) + 0.5);

    /// <summary>The one row the density law reads (Q4): pitch and echo count are its two readings, never two rows.</summary>
    public const string DensityRow = "density";

    /// <summary>
    /// The lerp of the tier law, written so its ends are EXACT: (1 - p) a + p b gives a at p = 0 and b at p = 1 bit for
    /// bit, where a + (b - a) p can miss b by an ulp (0.58 + (0.24 - 0.58) is not 0.24). The T1 and T4 rows the spec
    /// prints are then the numbers the game draws, and a typed test can hold them with no tolerance.
    /// </summary>
    public static double Lerp(double a, double b, double p) => (1.0 - p) * a + p * b;

    private static TierRow Row(string row, GearDetailsConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        return cfg.Tiers.TryGetValue(row, out var r)
            ? r
            : throw new KeyNotFoundException($"no tier row '{row}' in the detail library: every tier number lives in " +
                                             "gear-details*.json tiers (people spec 3.7.8); a row that is not there is a gap, not a default");
    }

    private static string Kind(TierRow r) => r.Type switch
    {
        GearGrammar.TierRowType.Lerp => "lerp row",
        GearGrammar.TierRowType.Rung => r.Words is null ? "numeric rung" : "word rung",
        _ => "gated row",
    };
}
