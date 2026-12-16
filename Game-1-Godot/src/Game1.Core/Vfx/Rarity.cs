namespace Game1.Core.Vfx;

/// <summary>
/// The ONE rarity vocabulary. SkillGrammar ranks skills by it (structure) and WeaponGrade scales weapons by
/// it (amplitude); weapon-fx.json's grades.rarity must carry exactly these words (test).
///
/// Why this lives in Core and not in SkillGrammar, where it was born: the weapon effects layer needs the
/// same words, and a second private switch in a second file is how "is mythic a rarity?" ends up with two
/// answers. SkillGrammar's private RarityRank delegates here (spec D18), so a skill and a weapon of the same
/// rarity word can never be ranked differently, and weapon-fx.json's grade table is tested against
/// <see cref="Words"/> rather than against a list someone typed into the test.
///
/// The two consumers deliberately use the rank for DIFFERENT channels - skills turn rarity into structure
/// (an extra bind layer at epic and above), weapons turn it into amplitude only (impact scale, ornament
/// count), because a weapon rig's StructureKey must stay grade-free for the "ten classes look distinct"
/// gate to mean classes rather than grades. Sharing the vocabulary does not share the channel.
/// </summary>
public static class Rarity
{
    /// <summary>Every rarity word the game knows, lowest first. Content ships common through legendary;
    /// mythic is known to SkillGrammar's rank and is kept so the two vocabularies stay one.</summary>
    public static readonly IReadOnlyList<string> Words =
        new[] { "common", "uncommon", "rare", "epic", "legendary", "mythic" };

    /// <summary>
    /// Moved verbatim from SkillGrammar.RarityRank (SkillGrammar.cs:218-221): exact, case-sensitive,
    /// uncommon 1 ... mythic 5, anything else 0. "Legendary" with a capital is NOT legendary here - that is
    /// the craft-quality word, a different vocabulary - and a null or unknown word ranks with common, which
    /// is the neutral answer a grade or a grammar can always draw.
    /// </summary>
    public static int Rank(string? rarity) => rarity switch
    {
        "uncommon" => 1, "rare" => 2, "epic" => 3, "legendary" => 4, "mythic" => 5, _ => 0,
    };
}
