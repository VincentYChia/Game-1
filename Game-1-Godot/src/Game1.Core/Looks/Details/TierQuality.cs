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
        => throw new NotImplementedException("TierQuality.Number is F2a's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>
    /// A NAMED quantity of a gated row at a tier: edgeHighlight's <c>width</c>, <c>widthHeld</c> and <c>value</c>, each
    /// [at from, at T4] lerped from the row's <c>from</c> tier to T4 (T2 0.004 / T3 0.003 / T4 0.002), 0 below it. An
    /// overload beside spec 4.8's <see cref="Number(string, int, GearDetailsConfig)"/>, because a row id may itself be
    /// dotted (<c>tipRatio.crest</c>) and "row.quantity" in one string would be ambiguous.
    /// </summary>
    public static double Number(string row, string quantity, int tier, GearDetailsConfig cfg)
        => throw new NotImplementedException("TierQuality.Number(row, quantity) is F2a's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>A word rung at a tier: <c>ornament</c>, <c>buckle</c>, <c>stamp</c>, <c>w.crease</c>.</summary>
    public static string Word(string row, int tier, GearDetailsConfig cfg)
        => throw new NotImplementedException("TierQuality.Word is F2a's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>Whether a gated row is on at a tier (<c>thread</c>, <c>rowEdge</c>, <c>eyelets</c>, <c>inkBright</c>,
    /// <c>edgeHighlight</c>): on from its <c>from</c> and every tier after (it enters and stays).</summary>
    public static bool On(string row, int tier, GearDetailsConfig cfg)
        => throw new NotImplementedException("TierQuality.On is F2a's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>The density law's pitch: pitch1 / d(t), d the <c>density</c> row (spec 3.7.3 item 1: pitch, not count;
    /// a longer Nerrus forearm gets more rivets at the same pitch).</summary>
    public static double Pitch(double pitch1, int tier, GearDetailsConfig cfg)
        => throw new NotImplementedException("TierQuality.Pitch is F2a's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>The density law's echo count: round(n1 x d(t)), half up (spec 3.7.3 item 2: more lames means thinner
    /// lames over a fixed span, never a longer cascade or a thicker stack).</summary>
    public static int Count(int n1, int tier, GearDetailsConfig cfg)
        => throw new NotImplementedException("TierQuality.Count is F2a's (people spec 14.1.3.1); F1c froze its signature");
}
