using System.Text.Json.Nodes;
using Game1.Core.Combat.Sweep;
using Game1.Core.Data;

namespace Game1.Core.Combat;

/// <summary>
/// What a player strike IS, resolved once from the equipped item. Every consumer - the swing, the click
/// gate, the static footprint, the strike identity, the rig key, ProvingGround, ATTACKFX, the tooltip -
/// reads this, so no consumer can hold a second copy of reach, arc or timing.
///
/// Why a record and not a handful of loose reads: before this type existed, the swing compiled from a
/// boot-time unarmed definition, the click gate added a hand-kept 1.8, ProvingGround kept its own 1.8,
/// and the tests kept three more. Nine copies of one number is how a weapon ends up gated at one reach,
/// swung at another and drawn at a third. One row (CombatGen.WeaponProfiles) feeds this record and this
/// record feeds everything (WEAPON_INTEGRATION_SPEC, "the three sentences", 1).
/// </summary>
/// <param name="Class">A <see cref="CombatGen.WeaponProfiles"/> key; "unarmed" for bare hands AND for
/// every claimed-but-unresolved item (D5), whose content range must never leak into a swing.</param>
/// <param name="Claimed">WeaponClass.Resolve's answer, carried through unchanged.</param>
/// <param name="Resolved">WeaponClass.Resolve's answer, carried through unchanged.</param>
/// <param name="Attack">The loader's SHARED definition: never mutate it (ResplitForSweep copies).</param>
/// <param name="Reach">CombatGen.WeaponReach(Class): the weaponRange <paramref name="Attack"/> compiled with.</param>
/// <param name="GateReach">OutOfSwingReach adds the target's hurtbox + 0.5 to this (D4).</param>
/// <param name="OuterReach">Where the carrier's contact region ends, before the target's hurtbox.</param>
/// <param name="Projectile">Non-null for a projectile class (the bow).</param>
/// <param name="Notice">Non-null when something could not be honoured; the caller warns once.</param>
public sealed record PlayerStrike(
    string Class,
    bool Claimed,
    bool Resolved,
    AttackDefinition Attack,
    double Reach,
    double GateReach,
    double OuterReach,
    ProjectileDefinition? Projectile,
    string? Notice);

/// <summary>
/// The one place a player strike is resolved and its derived quantities (rig key, damage tags, ease)
/// are computed. Engine-free, so the game and the tests run the same function rather than a test
/// asserting a re-derivation that cannot fail.
/// </summary>
public static class PlayerStrikes
{
    /// <summary>GenerateWeaponAttack's OffsetForward (CombatDataLoader.cs, the <c>new HitboxParams
    /// { OffsetForward = 0.8 }</c> line), named because the gate algebra uses it: the bow's gate is its
    /// contact limit minus this, which keeps it exactly 0.3 tiles inside what the arrow can touch, as
    /// every arc's gate is (fact 5).</summary>
    public const double SwingOffsetForward = 0.8;

    /// <summary>The air-swing bound (D4). An air click is never gated, so the carrier itself must be
    /// short: no arc class's OuterReach may exceed this. PlayerStrikeTests enforces it.</summary>
    public const double MaxMeleeOuterReach = 4.0;

    /// <summary>The base damage every player swing and arrow passes to the certified call (D13; was the
    /// literal 10.0 at the two swing sites in CombatWorld). Damage per hit is not part of the weapon
    /// change: the owner approved arc, timing and reach, not damage.</summary>
    public const double SwingBaseDamage = 10.0;

    /// <summary>The prefix of every weapon rig key. AttackRig.WeaponKey delegates to it (D30), so the
    /// renderer's lookup and the key the game builds cannot be spelled two ways.</summary>
    public const string WeaponKeyPrefix = "weapon:";

    /// <summary>The strike <paramref name="weapon"/> makes (null = bare hands). Reads the item's words
    /// (type, subtype, metadata tags) and nothing else: never <c>Range</c>, never attack speed (D1, D11).</summary>
    public static PlayerStrike Resolve(EquipmentItem? weapon, CombatDataLoader loader)
        => ResolveWords(weapon?.ItemType, weapon?.Subtype, weapon?.Tags, loader);

    /// <summary>
    /// The strike for an item's words. ProvingGround's alarm probes have words and no item, so they call
    /// this directly; <see cref="Resolve"/> is this with the words read off the item.
    /// </summary>
    public static PlayerStrike ResolveWords(string? itemType, string? subtype,
                                            IReadOnlyList<string>? metadataTags, CombatDataLoader loader)
    {
        var (cls, claimed, resolved) = WeaponClass.Resolve(itemType, subtype, metadataTags);
        return ForClass(cls, loader, metadataTags) with { Claimed = claimed, Resolved = resolved };
    }

    /// <summary>
    /// The strike a class swings, built from its one WeaponProfiles row.
    ///
    /// Throws KeyNotFoundException for a word that is not a profile key, deliberately: GenerateWeaponAttack
    /// silently turns an unknown type into unarmed, and a strike that did the same would hide a caller
    /// bug behind a plausible swing.
    /// </summary>
    /// <param name="metadataTags">The item's METADATA tags, read only by a projectile class. Never its
    /// effectTags: both shipped bows carry <c>piercing</c> in their effectTags, so feeding those would
    /// silently make every arrow pierce (fact 15).</param>
    public static PlayerStrike ForClass(string weaponClass, CombatDataLoader loader,
                                        IReadOnlyList<string>? metadataTags = null)
    {
        var profile = CombatGen.WeaponProfiles[weaponClass];
        var reach = CombatGen.WeaponReach(weaponClass);

        // attackSpeed 1.0 (D11: it is 1.0 for every shipped weapon, and wiring it would become a second
        // re-tune the day the loader reads statMultipliers) and NO tags (D12: the loader's cache key drops
        // tags, so the first caller's tags would win for every later weapon of the same class). Nothing
        // on the player path reads AttackDefinition.Tags, so passing none changes nothing.
        var atk = loader.GetWeaponAttack(weaponClass, 0, reach, 1.0, null);

        if (profile.Shape == "projectile")
        {
            // A fresh list, always. GenerateProjectileFromTags takes a List<string>? (an IReadOnlyList
            // does not convert) and STORES the list it is given as ProjectileDefinition.Tags, so handing
            // it the item's own EquipmentItem.Tags would alias the item's metadata.
            var tags = metadataTags is { Count: > 0 }
                ? new List<string>(metadataTags)
                : new List<string> { weaponClass };
            var proj = CombatGen.GenerateProjectileFromTags(weaponClass, tags, baseRange: reach);
            var notice = proj.Homing != 0 || proj.Gravity != 0
                ? "projectile homing/gravity is not compiled; the arrow flies straight"
                : null;

            // The arrow's contact limit is its travel plus its own radius; the gate sits SwingOffsetForward
            // inside that, which is 0.3 tiles inside what the arrow can touch once the 0.5 grace is added -
            // the same margin every arc class keeps (D4).
            return new PlayerStrike(weaponClass, Claimed: true, Resolved: true, atk, reach,
                GateReach: proj.MaxRange + proj.HitboxRadius - SwingOffsetForward,
                OuterReach: proj.MaxRange + proj.HitboxRadius,
                Projectile: proj, Notice: notice);
        }

        // GateReach is `reach` with no arithmetic on it, so the bare-hand gate is bit-identical to the
        // old `MeleeReach + h + 0.5` in the same operand order.
        return new PlayerStrike(weaponClass, Claimed: true, Resolved: true, atk, reach,
            GateReach: reach,
            OuterReach: SwingOffsetForward + reach,
            Projectile: null, Notice: null);
    }

    /// <summary>
    /// The WEAPON_PROFILES=0 strike (D31): the whole unarmed row - ForClass(WeaponClass.Unarmed, loader),
    /// the very definition bare hands swing - with <paramref name="resolved"/>'s Claimed and Resolved
    /// carried over. Every item then swings, gates and reaches exactly as before the swap, because its
    /// Attack is the loader's cached unarmed instance. The rig key is NOT taken from this (its Class is
    /// "unarmed"); callers compute it from <paramref name="resolved"/>, so the flag reverts the sim and
    /// keeps every item's look.
    /// </summary>
    public static PlayerStrike Unswapped(PlayerStrike resolved, CombatDataLoader loader)
        => ForClass(WeaponClass.Unarmed, loader) with { Claimed = resolved.Claimed, Resolved = resolved.Resolved };

    /// <summary>
    /// The key the renderer looks a gesture up by, which is NOT always the resolved class (D30; moved
    /// from StartMeleeSwing with its reasoning):
    ///
    /// <list type="bullet">
    /// <item>Bare hands: nothing claimed, so the key is "" - no rig and one info log. That is not a
    /// miss and must never be drawn as one.</item>
    /// <item>Resolved: <see cref="WeaponKeyPrefix"/> + Class.</item>
    /// <item>Claimed but unresolved: <see cref="WeaponKeyPrefix"/> + the rejected word (the subtype, else
    /// the item type, trimmed and lower-cased).</item>
    /// </list>
    ///
    /// Why the third branch hands back the rejected word: WeaponClass.Resolve answers "unarmed" for a
    /// CLAIMED-but-unmapped word - a whip, a buckler, both of which ship - so that a rendering decision
    /// can never disarm the player. But "weapon:unarmed" has an authored gesture, so passing the
    /// resolved class on would draw a tidy fist for a weapon nobody wrote a profile for and the content
    /// gap would never be seen again. The rejected word is handed back instead, exactly as WeaponClass's
    /// own remarks invite the caller to do (it does not return the word because the caller already has
    /// it), so an unmapped weapon arrives as an unresolvable key and is drawn as the marked failure it
    /// is. The swing itself is identical on every branch.
    /// </summary>
    public static string RigKey(PlayerStrike strike, string? itemType, string? subtype)
    {
        var rejectedWord = (subtype ?? "").Trim().ToLowerInvariant();
        if (rejectedWord.Length == 0) rejectedWord = (itemType ?? "").Trim().ToLowerInvariant();
        return !strike.Claimed ? ""
             : strike.Resolved ? WeaponKeyPrefix + strike.Class
             : WeaponKeyPrefix + rejectedWord;
    }

    /// <summary>
    /// The swing's damage tags: the item's effectTags when it has any, else ["physical"]. Moved verbatim
    /// from CombatWorld.MeleeTags(), which delegates to it, so WeaponFxProbe and the game cannot disagree
    /// about what a swing hits as. One source for the arc's colour, the damage resolution and the damage
    /// number, so those three can never disagree about the element.
    /// </summary>
    public static List<string> DamageTags(EquipmentItem? weapon)
    {
        if (weapon?.EffectTags is JsonArray arr)
        {
            var tags = arr
                .Select(n => n?.GetValue<string>() ?? "")
                .Where(t => t.Length > 0)
                .ToList();
            if (tags.Count > 0) return tags;
        }
        return new List<string> { "physical" };
    }

    /// <summary>
    /// The ease a player swing compiles with: SweepCompiler.EaseForArchetype(rows.Resolve(tags).Archetype),
    /// the chain StartMeleeSwing ran inline as EaseForArchetype(VisualTheme.ArchetypeFor(tags)). One home,
    /// so the game and EveryShippedSwingLandsWhenAnnounced compile every swing with the same ease (D32).
    /// The ease decides WHERE inside the active window first contact falls; the re-split stays linear,
    /// so an eased item lands off its shipped windup by the amount the spec announces per item (fact 47).
    /// </summary>
    public static SweepEase SwingEase(IEnumerable<string> tags, VisualRows rows)
        => SweepCompiler.EaseForArchetype(rows.Resolve(tags).Archetype);
}
