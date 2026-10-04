namespace Game1.Core.Combat;

/// <summary>
/// WHAT is striking, carried to where the renderer can see it.
///
/// Every attack in this game already names a verb in its own shipped data - bite, claw, lunge,
/// engulf, splash, dissolve, mandible, sting, charge, slam, sweep, smash, swipe, grab, rend, pulse,
/// blast, eruption, lash, warp_strike, devour, breath, tail_sweep, swing, thrust, overhead - and the
/// renderer read none of them. <see cref="AttackProfileGenerator"/> composes the key
/// "{category}_{verb}" on the last line of Generate, and <see cref="EnemyRuntime.StartPhasedAttack"/>
/// then copied shape, arc, range, the three timings, the shake flag and the damage multiplier off
/// the selected attack and dropped that key on the floor. By the time a carrier reached the renderer
/// the only thing it still knew about the creature was an angle in degrees, so nine categories and
/// twenty-seven verbs all arrived as the same sweep. This record is the channel that was missing.
///
/// It rides on <see cref="Sweep.SweepSpec.Strike"/> and never in DamageContext, for the reason
/// SweepSpec.VisualTags already gives at length: the tags damage resolves with must not be the place
/// identity is expressed, or making an attack LOOK like itself becomes a balance edit. Nothing in
/// the kernel reads this record, and nothing in Game1.Core reads it at all yet - it is carriage.
///
/// THREE LEGAL SHAPES. The distinction between the first two is the entire point of the Claimed
/// flag, and collapsing them is the defect class this codebase keeps paying for:
///
///   Claimed = false, Key = ""        Nothing claims a class or a verb here: an attack driven by a
///                                    SpecialAbility (which has no AttackId), a skill carrier, bare
///                                    hands. ABSENCE IS NOT A MISS. The right answer downstream is
///                                    to draw no rig and log once at info - never a marked failure,
///                                    because painting magenta over a working feature is how a team
///                                    learns to ignore magenta. Family, salt and the three timings
///                                    are still filled in truthfully in this shape, which is why
///                                    there is deliberately NO shared "None" instance to reach for:
///                                    a caller that grabbed one would throw away the very numbers
///                                    the fade length and the anticipation count are derived from.
///
///   Claimed = true,  Key resolves    The ordinary case. The renderer has a gesture for this verb.
///
///   Claimed = true,  Key unresolved  A content gap - a verb or weapon word that reached the
///                                    renderer with no gesture authored for it. This is the case
///                                    that must be LOUD: the marked-failure figure on screen and one
///                                    warning naming the key, its source and the table it should
///                                    have come from.
///
/// Claimed = true with an empty Key is a caller bug: it demands a marked failure while giving the
/// warning nothing to name. When Claimed is false the Key is not consulted at all, so leave it empty
/// rather than passing a word no lookup will ever be made against.
/// </summary>
/// <param name="Key">The exact shipped lookup key: "{category}_{verb}" for an enemy attack, or
/// "weapon:{class}" for a player strike. Empty when nothing is claimed. Matched exactly - a
/// verb-only fallback or a prefix strip would answer a plausible gesture for a verb the creature
/// does not have, which is worse than answering nothing.</param>
/// <param name="Family">EnemyDefinition.Category, or "player". Chooses what the limb is made OF
/// (segmented chitin, constant-width stone, fraying bone) independently of what it DOES.</param>
/// <param name="IdentitySalt">EnemyDefinition.EnemyId, or EquipmentItem.ItemId, or "unarmed".
/// Deliberately NOT spec.OwnerId, which is per-instance ("enemy_7_dire_wolf"): two wolves in one
/// pack must bite identically, a wolf and a dire wolf must not. Seeding off the live entity reads as
/// a glitch rather than as variety.</param>
/// <param name="BodyRadius">Where the limb STARTS - EnemyDefinition.HurtboxRadius for an enemy,
/// 0.35 for the player. Presentation only. The hit's own inner radius is SweepSpec.InnerRadius and
/// is never touched by anything that reads this.</param>
/// <param name="VisualSize">EnemyDefinition.VisualSize (1.0 to 8.0), or 1.0 for the player.</param>
/// <param name="Tier">EnemyDefinition.Tier, or the player's weapon tier.</param>
/// <param name="Weight">EnemyAttackDef.Weight of the attack that was actually selected (1 to 3);
/// 2 for the player. This is the roster weight the choice was made with, not a mass.</param>
/// <param name="DamageMult">EnemyAttackDef.DamageMultiplier of the selected attack. Read only as an
/// amplitude, once, at a single clamped application site - the profile generator already multiplies
/// its inputs up to four times and a grammar that compounds on top of an existing product is a
/// mistake this project has already made once.</param>
/// <param name="ShippedWindupMs">The windup as the attack ships it, BEFORE
/// <see cref="Sweep.SweepTiming.ResplitWindupMs"/> mutates EnemyRuntime.AttackWindupMs in place at
/// the moment the sweep is compiled. This is load-bearing, not a nicety: the re-split subtracts the
/// blade's travel time to the target so that time-to-contact stays invariant, which means the SAME
/// creature's SAME attack carries a different post-split windup at every engagement distance. Derive
/// how heavy an attack looks from the post-split number and an enemy attacking from range becomes a
/// different creature merely because it loaded faster. Use the post-split value only for the rate
/// the telegraph fills at, which is what it actually describes.</param>
/// <param name="ActiveMs">The active window, after the per-enemy speed and tier scaling.</param>
/// <param name="RecoveryMs">Recovery, after the same scaling.</param>
/// <param name="Claimed">True when a class or a verb was claimed - see the three shapes above.
/// False is a legitimate answer, not a failure.</param>
/// <param name="OrnamentBonus">The weapon's grade, as amplitude only (WEAPON_INTEGRATION_SPEC D18): extra
/// instances of an ornament the rig's material ALREADY sheds, from rarity and craft quality
/// (WeaponGrade.For, capped by weapon-fx.json's grades.maxOrnamentBonus). It never adds an ornament the
/// material does not shed and never changes a family, so the rig's StructureKey - which carries the
/// ornament family and not its count - is unchanged by it, and the "ten classes look distinct" gate keeps
/// meaning classes rather than grades. It is optional and last so every construction that predates it
/// compiles unchanged and means "no bonus". Nothing in the kernel reads it, like everything else here.</param>
public sealed record StrikeIdentity(
    string Key,
    string Family,
    string IdentitySalt,
    double BodyRadius,
    double VisualSize,
    long Tier,
    long Weight,
    double DamageMult,
    double ShippedWindupMs,
    double ActiveMs,
    double RecoveryMs,
    bool Claimed,
    int OrnamentBonus = 0)   // grade amplitude (D18): extra ornament instances on an ornament the rig already sheds; never structure
{
    /// <summary>
    /// The one string the deterministic micro-variation seed is taken over, defined here so its two
    /// halves cannot end up composed differently in two files - which is this codebase's named
    /// defect, three drifted copies of one table.
    ///
    /// Hash it with FNV-1a (the house pattern, SkillGrammar's Seed struct). NEVER with
    /// String.GetHashCode: that hash is randomised per process in .NET, so a seed taken from it
    /// would give the same creature a different silhouette in a replay, on another machine, and in a
    /// headless dump, while looking perfectly stable in any single session. The synthesised record
    /// GetHashCode on this type inherits exactly the same randomisation and is likewise not an
    /// identity - it is an equality helper.
    /// </summary>
    public string SeedKey => Key + ":" + IdentitySalt;
}
