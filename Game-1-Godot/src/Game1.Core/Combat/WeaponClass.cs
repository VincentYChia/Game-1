namespace Game1.Core.Combat;

/// <summary>
/// WHICH weapon a player strike is made with, as one of the ten words
/// <see cref="CombatGen.WeaponProfiles"/> knows.
///
/// This asks TWO QUESTIONS, IN ORDER, and never collapses them:
///
///   1. Is a weapon class being CLAIMED at all? Bare hands, an empty slot and a torch claim nothing.
///      "unarmed" is the correct QUIET answer. No marked failure, no warning, no log noise.
///   2. A class IS claimed, but the word has no profile. That is a content gap and it must be LOUD:
///      Resolved comes back false so the renderer can draw its marked failure and warn once.
///
/// Conflating those two is exactly the failure class this project keeps shipping - a tag family
/// spelled damage_boost matched against the literal damage, a decorator channel shipped in data and
/// read by nothing. Both answer "unarmed"; only one of them means it.
///
/// Resolution NEVER DISARMS THE PLAYER. An unresolved claim still returns the unarmed profile word,
/// so the swing compiles and lands exactly as it does today. Only the rendering says "miss". A
/// rendering decision that could take a weapon out of a player's hands would be the inverse of this
/// whole architecture, which exists so the renderer cannot change what an attack does.
///
/// The map lives in C# rather than JSON because its CODOMAIN is C#: the key set of
/// <see cref="CombatGen.WeaponProfiles"/>. A map whose two halves live in different files is the
/// drift this codebase keeps paying for, so WeaponClassTests asserts the relationship in both
/// directions and a new profile added without a word fails the test run.
/// </summary>
public static class WeaponClass
{
    /// <summary>The profile every unresolved and every unclaimed answer falls through to.</summary>
    public const string Unarmed = "unarmed";

    /// <summary>
    /// A shipped content word -> a <see cref="CombatGen.WeaponProfiles"/> key.
    ///
    /// Verified against every weapon-shaped item in items.JSON. Two words in it ship in no item at
    /// all - pike and polearm to spear, maul to hammer_2h - and they are kept deliberately: they cost
    /// a line each and they close the most plausible next coinage, which is cheaper than discovering
    /// the gap the day a designer names a polearm.
    ///
    /// Three words that DO ship are deliberately absent: whip (lightning_chain_whip), buckler
    /// (iron_round_shield) and shield. They are real day-one content gaps, and adding them here
    /// pointing at some nearby profile would paper a gap over with a plausible default - the precise
    /// mistake this system exists to stop. They come back CLAIMED and UNRESOLVED, and a test pins
    /// them so the gap cannot drift closed by accident either.
    /// </summary>
    private static readonly Dictionary<string, string> Words = new()
    {
        ["shortsword"] = "sword_1h",
        ["longsword"] = "sword_1h",
        ["sword"] = "sword_1h",
        ["greatsword"] = "sword_2h",
        ["dagger"] = "dagger",
        ["battleaxe"] = "axe",
        ["battle_axe"] = "axe",
        ["axe"] = "axe",
        ["mace"] = "mace",
        ["warhammer"] = "hammer_2h",
        ["war_hammer"] = "hammer_2h",
        ["hammer"] = "hammer_2h",
        ["maul"] = "hammer_2h",
        ["spear"] = "spear",
        ["pike"] = "spear",
        ["polearm"] = "spear",
        ["staff"] = "staff",
        ["battle_staff"] = "staff",
        ["arcane_staff"] = "staff",
        ["longbow"] = "bow",
        ["shortbow"] = "bow",
        ["special_bow"] = "bow",
        ["bow"] = "bow",
    };

    /// <summary>The words that declare "this is a weapon" independently of what KIND it is.</summary>
    private static readonly HashSet<string> ClaimTags = new() { "melee", "ranged" };

    /// <summary>Read-only view of the word map, so a test can check it against the profile table
    /// rather than against a second copy of itself.</summary>
    public static IReadOnlyDictionary<string, string> WordMap => Words;

    /// <summary>
    /// Resolve an item's weapon class.
    /// </summary>
    /// <param name="itemType">The item's type. Consulted only when <paramref name="subtype"/> is
    /// empty. Note that an <c>EquipmentItem.ItemType</c> has already been folded to one of
    /// weapon/tool/armor/accessory/shield/station by the database, and none of those is a weapon
    /// WORD, so for that caller this parameter is effectively "there is no word here" - which is the
    /// honest answer, and why it must not be quietly promoted to one.</param>
    /// <param name="subtype">The item's subtype - the actual weapon word, and the key. A hand-type
    /// tag appears in zero shipped items while subtypes like greatsword and war_hammer do ship, so
    /// keying on tags would answer "unarmed" for real weapons, silently.</param>
    /// <param name="tags">The item's metadata tags, used ONLY as the claim gate.</param>
    /// <returns>Class: always a valid <see cref="CombatGen.WeaponProfiles"/> key, so gameplay can use
    /// it unconditionally. Claimed: whether anything here claims to be a weapon. Resolved: whether
    /// the claimed word had a profile. The rejected word is not returned because the caller passed it
    /// in and can name it in its own warning.</returns>
    public static (string Class, bool Claimed, bool Resolved) Resolve(
        string? itemType, string? subtype, IReadOnlyList<string>? tags)
    {
        var sub = Normalise(subtype);
        var type = Normalise(itemType);

        // QUESTION ONE. Nothing weapon-shaped is being claimed: no melee/ranged tag and no subtype
        // word at all. Bare hands, an empty slot, a torch. Resolved is true rather than false on this
        // branch on purpose - nothing failed to resolve, because nothing was asked. A caller that
        // tested only Resolved would otherwise paint its marked failure over empty hands, which is
        // the conflation this whole type exists to prevent.
        var claimed = sub.Length > 0 || Claims(tags);
        if (!claimed)
            return (Unarmed, false, true);

        // QUESTION TWO. The subtype is the word; itemType is consulted ONLY when there is no subtype.
        // An unmapped subtype deliberately does NOT cascade to itemType: a subtype "cutlass" on an
        // itemType "sword" would then resolve to sword_1h and the content gap would never be seen,
        // which is a plausible default wearing a fallback's clothes.
        var word = sub.Length > 0 ? sub : type;
        return Words.TryGetValue(word, out var cls)
            ? (cls, true, true)
            : (Unarmed, true, false);
    }

    private static bool Claims(IReadOnlyList<string>? tags)
    {
        if (tags is null) return false;
        for (var i = 0; i < tags.Count; i++)
            if (ClaimTags.Contains(Normalise(tags[i])))
                return true;
        return false;
    }

    /// <summary>
    /// Case and surrounding whitespace are the ONLY things normalised away, and they are normalised
    /// because "Greatsword" and "greatsword" are the same authored word rather than a content gap.
    /// Nothing else is: "great sword" stays unresolved and loud, because guessing at spacing is how a
    /// resolver starts inventing content words nobody wrote.
    /// </summary>
    private static string Normalise(string? s) => s is null ? "" : s.Trim().ToLowerInvariant();
}
