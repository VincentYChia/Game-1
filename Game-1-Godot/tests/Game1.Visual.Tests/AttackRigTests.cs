using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Data;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;
// The held grammar's records and loaders this suite reads for the held edge and the construction lint (WE4), aliased
// one by one rather than importing Game1.Core.Looks whole, so its people-and-gear vocabulary cannot collide with a name
// here.
using ChassisRow = Game1.Core.Looks.ChassisRow;
using GearDetailsConfig = Game1.Core.Looks.GearDetailsConfig;
using HeldEdge = Game1.Core.Looks.HeldEdge;
using HeldGrammar = Game1.Core.Looks.HeldGrammar;
using HeldKey = Game1.Core.Looks.HeldKey;
using MaterialPaletteConfig = Game1.Core.Looks.MaterialPaletteConfig;
using WeaponModelsCatalog = Game1.Core.Looks.WeaponModelsCatalog;

namespace Game1.Visual.Tests;

/// <summary>
/// THE GUARDS ON THE VERB TABLE, WRITTEN AGAINST THE DEFECT CLASS THAT ACTUALLY SHIPS HERE.
///
/// The audit that motivated this whole wave found 68 verified defects in the visual system and
/// almost none of them were crashes. They were SILENT PLAUSIBLE DEFAULTS: three drifted copies of
/// one shape table, eight shipped vocabulary words present in none of them, a decorator channel
/// shipped in data and read by nothing, a tag family spelled damage_boost matched against the
/// literal damage. Every one of those renders, ships, and reads as "the attack feels a bit flat".
///
/// So the assertions below are deliberately not "does For() return something". They are the four
/// shapes of question a plausible default can never survive:
///
///   BOTH DIRECTIONS. A table is checked against its counterpart table going each way, never one
///   way, because a one-way check is exactly what let the fourth shape table be born. A tenth
///   archetype, a renamed verb, or a material row for a category that no longer exists must fail
///   HERE, at a named key, rather than rendering as a marked failure in a play session.
///
///   THE GAP IS PINNED. Two shipped items resolve to no weapon class on purpose. A test that only
///   asserted "everything resolves" would be made green by papering them over, so the gap itself is
///   asserted - it cannot drift closed by accident either.
///
///   THE SEED CANNOT MOVE THE METRIC. This project shipped a distinctness metric measured over a
///   field that random jitter moved, so it could never fail. The structure key is asserted INVARIANT
///   under the identity seed while the limb it describes is asserted to move, which is the only
///   arrangement in which the distinctness number means anything.
///
///   A MOUNT RESOLVES TO A FRAME SOMETHING ACTUALLY PUBLISHES. Not "the enum member exists" - the
///   carrier the rig is riding is asked, at the progress the rig would ask at, and must answer.
///
/// WHAT IS DELIBERATELY NOT HERE. ForceProfile's own band pinning over shipped timings, and
/// WeaponClass's own resolution of every shipped item, are pure-Core facts and are already held to
/// account in tests/Game1.Core.Tests/ForceProfileTests.cs and WeaponClassTests.cs. Repeating them
/// would be a second copy of a table, which is the thing this suite exists to prevent. What is here
/// instead is the half those cannot reach: that the derived band actually ARRIVES in the plan as a
/// countable number of strokes, and that every class a shipped weapon resolves to has a gesture that
/// draws.
/// </summary>
public class AttackRigTests
{
    private readonly ITestOutputHelper _out;

    public AttackRigTests(ITestOutputHelper output) => _out = output;

    // ---- the shipped world, assembled the way production assembles it ---------------------------

    /// <summary>
    /// A probe enemy chosen so NO modifier fires: "territorial" is the one behaviour keyword whose
    /// windup and recovery multipliers are both 1.0, Defense 10 misses the tanky gate and Speed 1.0
    /// misses the agile gate. Tier 4 because the secondary and heavy slots are gated behind
    /// `Tier >= 2 || includeHeavy`, and all three slots are what the coverage claim is about. The
    /// timings that come out are therefore the archetype table's own numbers, so anything asserted
    /// about them is an assertion about SHIPPED CONTENT rather than about a modifier stack.
    /// </summary>
    private static EnemyDefinition Probe(string category, string salt) => new()
    {
        EnemyId = salt,
        Name = "Rig Probe",
        Tier = 4,
        Category = category,
        Behavior = "territorial",
        Defense = 10,
        Speed = 1.0,
        Ai = new AiPattern("wander", true, true, 0.0, 0.0, false, new List<string>()),
    };

    /// <summary>
    /// Compile an enemy attack's carrier exactly as CombatWorld.BeginEnemySweep does, and only that
    /// way: reach is the attack's range PLUS 0.6 and the forward offset is zero, which is what
    /// preserves the shipped arc through SubtendedArcDegrees and what leaves InnerRadius at 0 - the
    /// reason LiveCarrierField has to pin the limb's root at the body radius in the first place.
    /// </summary>
    private static SweepSpec EnemyCarrier(EnemyAttackDef a) => SweepCompiler.FromFootprint(
        a.Shape, a.Range + 0.6, a.Arc, 1.0, 0.5, a.Range + 0.6, 0.0, 0.0,
        a.Active, ownerId: "rig_probe",
        attackerX: 0.0, attackerY: 0.0, attackerZ: 0.0, facingDeg: 0.0);

    /// <summary>
    /// The player's carrier for a weapon class, compiled from the class's OWN attack - the one
    /// PlayerStrikes resolves from its WeaponProfiles row, with that row's arc, timing and reach
    /// (WEAPON_INTEGRATION_SPEC section 4.9). This used to compile every class from the unarmed
    /// profile at a hand-kept 1.8, because that is what every swing in the game did before the
    /// weapon-profile swap; a test that keeps its own reach is the drifted second copy the swap
    /// exists to retire, so the reach now comes from the same row the game reads and nowhere else.
    /// A claimed-but-unresolved word (whip, buckler, an invented cutlass) swings the whole unarmed
    /// row (D5), so its callers pass WeaponClass.Unarmed. The bow's attack is its 1.3-tile release
    /// stub: in play the arrow is a Point carrier that builds no identity and draws no rig (D6, D25),
    /// so the stub is the only carrier its authored gesture is ever measured on.
    /// </summary>
    private static SweepSpec PlayerCarrier(string cls) => SweepCompiler.FromAttack(
        PlayerStrikes.ForClass(cls, new CombatDataLoader()).Attack, "player",
        attackerX: 0.0, attackerY: 0.0, attackerZ: 0.0, facingDeg: 0.0);

    /// <summary>One derivation, with everything the assertions need to explain a failure.</summary>
    private sealed record Case(
        string Key, SweepSpec Carrier, StrikeIdentity Id, ForceProfile Force, RigPlan Plan);

    private static Case BuildEnemy(string category, EnemyAttackDef a, string salt,
                                   IReadOnlyList<string>? tags = null)
    {
        var def = Probe(category, salt);
        var carrier = EnemyCarrier(a);
        var id = new StrikeIdentity(
            Key: a.AttackId,
            Family: category,
            IdentitySalt: salt,
            BodyRadius: def.HurtboxRadius,
            VisualSize: def.VisualSize,
            Tier: def.Tier,
            Weight: a.Weight,
            DamageMult: a.DamageMultiplier,
            ShippedWindupMs: a.Windup,
            ActiveMs: a.Active,
            RecoveryMs: a.Recovery,
            Claimed: true);
        var force = ForceProfile.From(id, carrier, AttackRig.Tuning);
        var row = Env.Rows.Resolve(tags ?? a.Tags);
        return new Case(id.Key, carrier, id, force,
                        AttackRig.For(id, carrier, force, row, Env.Rows.ShapeFor(row.Shape)));
    }

    /// <summary>
    /// One weapon class's case on its own carrier. The identity's timings and damage multiplier are
    /// the class attack's own numbers, pre-resplit, which is what StartMeleeSwing builds since D14
    /// (they equal the profile row's at attack speed 1.0, so no band moved when this stopped reading
    /// the row directly).
    /// </summary>
    private static Case BuildWeapon(string weaponClass, string salt, IReadOnlyList<string>? tags = null)
    {
        var strike = PlayerStrikes.ForClass(weaponClass, new CombatDataLoader());
        var atk = strike.Attack;
        var carrier = PlayerCarrier(weaponClass);
        // The carrier must BE the class carrier (W2c's gap, named at gate-W2): no assertion in this file
        // read its reach or arc, so PlayerCarrier compiling the unarmed attack for every class passed them
        // all. An arc class reaches its Radius column past the 0.8 offset (section 2.1, "Outer reach") over
        // its own subtended arc - the arc catches the dagger, whose reach equals the fist's. The bow's attack
        // is its release stub (0.5 tiles at the same offset; the arrow builds no rig, D6).
        Assert.Equal(PlayerStrikes.SwingOffsetForward
                     + (strike.Projectile is null ? CombatGen.WeaponReach(weaponClass) : atk.HitboxParamsData.Radius!.Value),
                     carrier.Radius, 9);
        if (strike.Projectile is null)
            Assert.Equal(SweepCompiler.SubtendedArcDegrees(PlayerStrikes.SwingOffsetForward, CombatGen.WeaponReach(weaponClass),
                                                           CombatGen.WeaponProfiles[weaponClass].Arc),
                         carrier.ArcDegrees, 9);
        var id = new StrikeIdentity(
            Key: AttackRig.WeaponKey(weaponClass),
            Family: "player",
            IdentitySalt: salt,
            BodyRadius: 0.35,
            VisualSize: 1.0,
            Tier: 1,
            Weight: 2,
            DamageMult: atk.DamageMultiplier,
            ShippedWindupMs: atk.WindupMs,
            ActiveMs: atk.ActiveMs,
            RecoveryMs: atk.RecoveryMs,
            Claimed: true);
        var force = ForceProfile.From(id, carrier, AttackRig.Tuning);
        var row = Env.Rows.Resolve(tags ?? new[] { "physical" });
        return new Case(id.Key, carrier, id, force,
                        AttackRig.For(id, carrier, force, row, Env.Rows.ShapeFor(row.Shape)));
    }

    /// <summary>Every shipped enemy attack, one case each, at one salt per category.</summary>
    private static List<Case> EnemyCases(string saltSuffix = "probe")
    {
        var all = new List<Case>();
        foreach (var category in AttackProfileGenerator.Categories)
            foreach (var a in AttackProfileGenerator.Generate(Probe(category, "seed_" + saltSuffix)))
                all.Add(BuildEnemy(category, a, "seed_" + saltSuffix));
        return all;
    }

    private static List<Case> WeaponCases(string salt = "probe_item")
        => CombatGen.WeaponProfiles.Keys.Select(c => BuildWeapon(c, salt)).ToList();

    // ---- coverage, both directions --------------------------------------------------------------

    /// <summary>
    /// THE GUARD THE THREE DRIFTED SHAPE TABLES LACKED.
    ///
    /// Every key AttackProfileGenerator's own table can produce has a gesture, AND every gesture the
    /// rig authors corresponds to a key something can actually strike with. Both halves matter and
    /// neither is sufficient:
    ///
    ///   Forwards only, and a tenth archetype - or a renamed verb - reaches the renderer with no row,
    ///   draws the magenta marked failure in a play session, and the build stays green. That is
    ///   precisely how eight shipped shape words came to exist in none of the three tables that were
    ///   supposed to interpret them.
    ///
    ///   Backwards only, and a row can be authored for a verb nothing in the game has. Dead rows are
    ///   how a table starts describing a game that no longer exists, and they are invisible: nothing
    ///   renders wrongly, because nothing renders at all.
    ///
    /// The relationship is compile-time on both sides - AllAttackKeys() is read out of the archetype
    /// table itself and WeaponProfiles is the weapon codomain - so neither side can be satisfied by
    /// editing a list in this file.
    /// </summary>
    [Fact]
    public void EveryShippedAttackKeyHasAGestureAndEveryGestureHasAKey()
    {
        var authored = AttackRig.GestureKeys.ToHashSet(StringComparer.Ordinal);

        var enemyKeys = AttackProfileGenerator.AllAttackKeys().ToList();
        Assert.Equal(27, enemyKeys.Count);
        Assert.Equal(9, AttackProfileGenerator.Categories.Count);

        var weaponKeys = CombatGen.WeaponProfiles.Keys.Select(AttackRig.WeaponKey).ToList();
        Assert.Equal(10, weaponKeys.Count);

        var expected = enemyKeys.Concat(weaponKeys).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        var actual = authored.OrderBy(k => k, StringComparer.Ordinal).ToArray();

        var missing = expected.Except(actual, StringComparer.Ordinal).ToArray();
        var orphaned = actual.Except(expected, StringComparer.Ordinal).ToArray();

        Assert.True(missing.Length == 0,
            "an attack that ships has NO gesture authored for it, so it reaches the renderer as the "
            + "magenta marked failure instead of failing this build: "
            + string.Join(", ", missing));
        Assert.True(orphaned.Length == 0,
            "a gesture is authored for a key nothing in the game can strike with - dead rows are how "
            + "a table starts describing a game that no longer exists, and nothing on screen says so: "
            + string.Join(", ", orphaned));

        Assert.Equal(expected, actual);
    }

    // ---- materials, both directions -------------------------------------------------------------

    /// <summary>
    /// The material table and the archetype table are the same key set, plus the one extra key the
    /// player needs - checked against the SHIPPED FILE rather than against the loaded config.
    ///
    /// Reading AttackRig.Config here would prove nothing: its built-in defaults are identical to the
    /// file by contract, so a deleted or unparseable attack-rigs.json would answer every question
    /// correctly and this test would certify a file it never read. Asserting ConfigLoaded first, and
    /// then reading the JSON's own keys, is what makes this an assertion about shipped data.
    ///
    /// A row here with no archetype is dead data. An archetype with no row here is a creature family
    /// with no appearance, which draws the miss material in a play session - loud, but only to
    /// whoever is playing.
    /// </summary>
    [Fact]
    public void MaterialRowsAndArchetypeCategoriesAreTheSameSetBothWays()
    {
        var file = RigFile();

        var rows = file["materials"]!.AsObject()
            .Where(kv => !kv.Key.StartsWith('_'))
            .Select(kv => kv.Key)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToArray();

        // "player" is not an archetype - no enemy is ever categorised as one - but the player's
        // strikes need a material like everything else, so it is the single authored addition and it
        // is named here rather than being allowed in by a looser comparison.
        var expected = AttackProfileGenerator.Categories
            .Concat(new[] { "player" })
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToArray();

        var dead = rows.Except(expected, StringComparer.Ordinal).ToArray();
        var unclothed = expected.Except(rows, StringComparer.Ordinal).ToArray();

        Assert.True(dead.Length == 0,
            "attack-rigs.json carries a material row for a category nothing generates attacks for: "
            + string.Join(", ", dead));
        Assert.True(unclothed.Length == 0,
            "an archetype category has no material row, so every creature in it draws the miss "
            + "material with only a warning to say so: " + string.Join(", ", unclothed));

        Assert.Equal(expected, rows);

        // And the loader kept all of them. A row present in the file but dropped on the way in would
        // pass the set comparison above and still render that family as a content gap.
        foreach (var key in expected)
            Assert.True(AttackRig.MaterialFor(key) is not null,
                $"'{key}' has a row in attack-rigs.json but the loader does not answer one for it");
    }

    /// <summary>
    /// EVERY NUMBER THE FILE CARRIES IS ACTUALLY READ.
    ///
    /// A configuration file that parses a field and ignores it is worse than one that does not ship
    /// the field: a designer changes frontWidthFast, watches nothing happen, and concludes the
    /// channel does not work. The first draft of this loader did exactly that with five fields, and
    /// it was invisible because they happened to equal the built-in defaults.
    ///
    /// Comparing against the file's own text is the only version of this that can fail. Comparing
    /// Config against ForceTuning.Shipped would compare two copies of the same C# record.
    /// </summary>
    [Fact]
    public void TheLoaderReadsEveryNumberTheShippedFileCarries()
    {
        var file = RigFile();
        var cfg = AttackRig.Config;

        foreach (var (name, row) in file["materials"]!.AsObject())
        {
            if (name.StartsWith('_')) continue;
            var m = AttackRig.MaterialFor(name);
            Assert.True(m is not null, $"no material answered for '{name}'");
            var o = row!.AsObject();
            Assert.Equal(Num(o, "stroke"), m!.Stroke, 6);
            Assert.Equal(Num(o, "taper"), m.Taper, 6);
            Assert.Equal((int)Num(o, "segments"), m.Segments);
            Assert.Equal(Num(o, "gap"), m.Gap, 6);
            Assert.Equal(Num(o, "fray"), m.Fray, 6);
            Assert.Equal((int)Num(o, "frayFreq"), m.FrayFreq);
            Assert.Equal((int)Num(o, "teeth"), m.Teeth);
            Assert.Equal(Num(o, "lag"), m.Lag, 6);
            Assert.Equal(Num(o, "twist"), m.Twist, 6);
            Assert.Equal(Num(o, "bow"), m.Bow, 6);
            Assert.Equal(Num(o, "ornamentRate"), m.OrnamentRate, 6);
            Assert.False(m.IsMiss, $"'{name}' resolved to the marked-failure material");
        }

        var t = cfg.Tuning;
        Assert.Equal(Num(file, "bands", "flickMs"), t.FlickMs, 6);
        Assert.Equal(Num(file, "bands", "swingMs"), t.SwingMs, 6);
        Assert.Equal(Num(file, "bands", "heaveMs"), t.HeaveMs, 6);
        Assert.Equal(Num(file, "edgeSpeed", "slow"), t.EdgeSlow, 6);
        Assert.Equal(Num(file, "edgeSpeed", "fast"), t.EdgeFast, 6);
        Assert.Equal(Num(file, "edgeSpeed", "frontWidthSlow"), t.FrontWidthSlow, 6);
        Assert.Equal(Num(file, "edgeSpeed", "frontWidthFast"), t.FrontWidthFast, 6);
        Assert.Equal((int)Num(file, "edgeSpeed", "maxPersistSteps"), t.MaxPersistSteps);
        Assert.Equal(Num(file, "amplitude", "maxLag"), t.MaxLag, 6);
        Assert.Equal(Num(file, "amplitude", "maxSplay"), t.MaxSplay, 6);
        Assert.Equal(Num(file, "amplitude", "maxRise"), t.MaxRise, 6);
        Assert.Equal(Num(file, "amplitude", "weightK"), t.WeightK, 6);
        Assert.Equal(Num(file, "amplitude", "damageK"), t.DamageK, 6);
        Assert.Equal((long)Num(file, "amplitude", "heaviestSelectionWeight"), t.HeaviestSelectionWeight);
        Assert.Equal(Num(file, "fade", "minSeconds"), t.FadeMinSeconds, 6);
        Assert.Equal(Num(file, "fade", "maxSeconds"), t.FadeMaxSeconds, 6);
        Assert.Equal(Num(file, "fade", "neutralSeconds"), t.NeutralFadeSeconds, 6);

        Assert.Equal((int)Num(file, "samples", "primary"), cfg.PrimarySamples);
        Assert.Equal((int)Num(file, "samples", "secondary"), cfg.SecondarySamples);
        Assert.Equal((int)Num(file, "samples", "ring"), cfg.RingSamples);
        Assert.Equal((int)Num(file, "samples", "ornament"), cfg.OrnamentMax);
        Assert.Equal((int)Num(file, "samples", "maxStrokes"), cfg.MaxStrokes);
        Assert.Equal(Num(file, "lod", "primaryOnlyBeyond"), cfg.PrimaryOnlyBeyond, 4);
        Assert.Equal(Num(file, "lod", "noRigBeyond"), cfg.NoRigBeyond, 4);
    }

    // ---- weapons ---------------------------------------------------------------------------------

    /// <summary>
    /// Every shipped weapon reaches a gesture that DRAWS, and the two day-one gaps stay loud.
    ///
    /// WeaponClassTests already proves each shipped item resolves to a profile word; what it cannot
    /// see is whether that word has a limb authored for it, which is the half that decides what a
    /// player sees. A class could resolve perfectly and render as the marked failure, and the only
    /// place that would show up is a play session.
    ///
    /// The exclusions are asserted, not skipped. A whip and a buckler ship and map to nothing on
    /// purpose; a test that only checked "everything resolves" could be made green by pointing them
    /// at some nearby profile, which is the papering-over this design exists to refuse. Pinning them
    /// means the gap cannot drift closed by accident either - closing it properly fails this test and
    /// whoever closes it updates the pin deliberately.
    /// </summary>
    [Fact]
    public void EveryShippedWeaponReachesADrawableRigOrANamedGap()
    {
        var weapons = ShippedWeapons();
        Assert.True(weapons.Count >= 15,
            $"only {weapons.Count} weapon-shaped items found; the content root is probably wrong");

        var gaps = new List<string>();
        foreach (var w in weapons)
        {
            var (cls, claimed, resolved) = WeaponClass.Resolve(w.Type, w.Subtype, w.Tags);
            Assert.True(claimed, $"{w.ItemId} declares itself melee or ranged and claims nothing");

            if (!resolved)
            {
                gaps.Add(w.ItemId + ":" + w.Subtype);

                // The gap must be loud at the RIG too, not only at the resolver. Whatever key the
                // caller forms for an unresolved word, no gesture may exist for it - otherwise the
                // marked failure quietly becomes a drawing and the content gap is invisible again.
                var wouldBe = AttackRig.WeaponKey(w.Subtype.ToLowerInvariant());
                Assert.False(AttackRig.GestureKeys.Contains(wouldBe, StringComparer.Ordinal),
                    $"{w.ItemId} resolves to NO weapon class, yet a gesture '{wouldBe}' is authored. "
                    + "Half a gap closed is worse than a whole one: the rig draws a limb while the "
                    + "attack still falls through to unarmed, and nothing says the two disagree.");
                continue;
            }

            // The metadata tags stand in for the item's effectTags here. The claim under test is
            // that the resolved CLASS has a gesture that draws, and feeding real shipped content
            // words rather than a constant "physical" exercises more of the element path - a row
            // that only survived the monoculture row would fail here rather than in a play session.
            var plan = BuildWeapon(cls, w.ItemId, w.Tags).Plan;
            Assert.False(plan.IsMiss,
                $"{w.ItemId} resolves to '{cls}' and still draws the marked failure: {plan.MissReason}");
            Assert.False(plan.IsNone,
                $"{w.ItemId} resolves to '{cls}' and draws no rig at all: {plan.AbsenceReason}");
            Assert.True(plan.Any, $"{w.ItemId} -> '{cls}' produced a plan with no strokes");
        }

        gaps.Sort(StringComparer.Ordinal);
        Assert.Equal(
            new[] { "iron_round_shield:buckler", "lightning_chain_whip:whip" },
            gaps.ToArray());
    }

    /// <summary>
    /// A claimed word with no gesture draws the MARKED FAILURE, in a colour nothing can override.
    ///
    /// The colour rule is the part worth a test of its own. Every enemy telegraph in the game forces
    /// its colour to salmon; a miss that honoured that override would render salmon-on-salmon and be
    /// invisible - the alarm would be quietest exactly where it fires most. IgnoreColourOverride is
    /// how that is said to the renderer, and it is asserted here so a future "tidy up the colour
    /// flags" pass cannot remove it without a red test.
    /// </summary>
    [Theory]
    [InlineData("whip", "lightning_chain_whip")]
    [InlineData("buckler", "iron_round_shield")]
    [InlineData("cutlass", "invented_item_nobody_mapped")]
    public void AClaimedWordWithNoGestureDrawsTheMarkedFailure(string word, string salt)
    {
        var carrier = PlayerCarrier(WeaponClass.Unarmed);   // a claimed-unresolved word swings the whole unarmed row (D5)
        var id = new StrikeIdentity(
            Key: AttackRig.WeaponKey(word),
            Family: "player",
            IdentitySalt: salt,
            BodyRadius: 0.35,
            VisualSize: 1.0,
            Tier: 1,
            Weight: 2,
            DamageMult: 1.0,
            ShippedWindupMs: 300,
            ActiveMs: 200,
            RecoveryMs: 240,
            Claimed: true);
        var row = Env.Rows.Resolve(new[] { "physical" });
        var plan = AttackRig.For(id, carrier, ForceProfile.From(id, carrier, AttackRig.Tuning),
                                 row, Env.Rows.ShapeFor(row.Shape));

        Assert.True(plan.IsMiss, $"'{id.Key}' has no gesture and did not come back as a miss");
        Assert.False(plan.IsNone, "a claimed word is a content gap, not an absence");
        Assert.True(plan.IgnoreColourOverride,
            "the marked failure must ignore the element colour and the telegraph's salmon override, "
            + "or a miss on an enemy tell renders salmon-on-salmon and is invisible");
        Assert.True(plan.MissReason is not null && plan.MissReason.Contains(word, StringComparison.Ordinal),
            "the warning the caller will push must name the unresolved key: " + plan.MissReason);
        Assert.True(plan.Any, "the marked failure must actually draw something");
    }

    /// <summary>
    /// GRADE IS AMPLITUDE, NEVER STRUCTURE (WEAPON_INTEGRATION_SPEC D18, section 4.4 item 8).
    ///
    /// A weapon's rarity and craft quality reach the rig as StrikeIdentity.OrnamentBonus: more of the
    /// ornament the material already sheds, capped at the config's OrnamentMax. Three ways that can go
    /// wrong, each a plausible default that would still render:
    ///
    ///   The bonus is ignored (the line in BuildOrnament deleted): the sword stays at its material's
    ///   2 at every grade, and the 4 asserted below goes red.
    ///
    ///   The bonus is applied outside BuildOrnament's "sheds nothing" gates - for example added to the
    ///   built plan's ornament count after BuildOrnament returns: a dagger, whose row calls
    ///   NoOrnament(), then carries a non-zero count at a high grade, so grade has begun to manufacture
    ///   ornament where none is shed. The dagger assertions (count 0, no word) go red.
    ///
    ///   The cap is dropped or applied before the add: bonus 9 gives 11 instead of OrnamentMax, red.
    ///
    ///   The zero clamp is dropped: bonus -3 thins the sword to -1, red.
    ///
    /// The structure-key assertion is the reason the bonus is a COUNT and not a family: the key carries
    /// the ornament family and not its count, so "ten classes look distinct" (the ATTACKFX gate) keeps
    /// measuring classes rather than grades. A future key that took the count in would go red here.
    /// The expected numbers are not re-derived from the material table: physical's sibling is "dust",
    /// the player material's ornamentRate is 0.4 and OrnamentMax is 4, so the base is round(1.6) = 2,
    /// and the base assertion pins that, so a re-tuned material shows up as a named failure rather than
    /// as a silently re-meaning test.
    /// </summary>
    [Fact]
    public void OrnamentBonusAddsOnlyToAShedOrnament()
    {
        var max = AttackRig.Config.OrnamentMax;
        Assert.Equal(4, max);   // the cap the spec's numbers are written against

        var plain = GradedWeapon("sword_1h", 0);
        Assert.True(plain.Ornament.Any, "sword_1h on physical must shed an ornament for this test to mean anything");
        Assert.Equal("dust", plain.Ornament.Word);
        Assert.Equal(2, plain.Ornament.Count);

        var graded = GradedWeapon("sword_1h", 2);
        Assert.Equal(4, graded.Ornament.Count);
        Assert.Equal(plain.Ornament.Word, graded.Ornament.Word);

        var capped = GradedWeapon("sword_1h", 9);
        Assert.Equal(max, capped.Ornament.Count);

        // A negative bonus is clamped to zero (Math.Max in BuildOrnament), so a bad grade can never
        // thin a shipped rig below what its material sheds.
        Assert.Equal(2, GradedWeapon("sword_1h", -3).Ornament.Count);

        // NoOrnament() rows stay bare at any grade: the bonus never creates an ornament.
        var dagger = GradedWeapon("dagger", 2);
        Assert.False(dagger.Ornament.Any, $"a graded dagger grew an ornament: {dagger.Ornament.Word} x{dagger.Ornament.Count}");
        Assert.Equal(0, dagger.Ornament.Count);
        Assert.Equal("", dagger.Ornament.Word);

        Assert.Equal(plain.StructureKey, graded.StructureKey);
        Assert.Equal(plain.StructureKey, capped.StructureKey);
        Assert.Equal(GradedWeapon("dagger", 0).StructureKey, dagger.StructureKey);
    }

    /// <summary>
    /// The rig table's weapon key is built from Core's prefix (D30), the same constant
    /// PlayerStrikes.RigKey uses for the key a swing carries. Mutation: any other spelling in
    /// AttackRig.WeaponKey (for example "weapon_" + class) turns this red. Restoring the literal
    /// "weapon:" would still pass - it is the same string, and equal strings are all a key lookup can
    /// see - so the second assertion pins the string both sides must keep producing; that the prefix has
    /// one home is a review item (spec section 4.9, second table), which no assertion on a returned
    /// string can see.
    /// </summary>
    [Fact]
    public void WeaponKeyIsTheCorePrefix()
    {
        Assert.Equal(PlayerStrikes.WeaponKeyPrefix + "sword_1h", AttackRig.WeaponKey("sword_1h"));
        Assert.Equal("weapon:sword_1h", AttackRig.WeaponKey("sword_1h"));
    }

    /// <summary>
    /// ACCEPTANCE (a3): A NEW WEAPON OF AN EXISTING CLASS NEEDS NO CODE AND NO CONFIG - the rig half
    /// (WEAPON_INTEGRATION_SPEC section 6; (a1) in PlayerStrikeTests pins its class, numbers and key,
    /// (a2) in WeaponFxTests its look).
    ///
    /// The item is the same synthetic shortsword (a)'s other two halves use: no content row, no rig
    /// row, no weapon-fx row names it. It is assembled exactly the way StartMeleeSwing assembles a
    /// swing - PlayerStrikes.Resolve for the strike, PlayerStrikes.RigKey for the key, the class
    /// attack's own numbers for the identity (D14), its damage tags for the row - and the rig must
    /// come back as the sword_1h gesture rather than the marked failure: the authored row, and the
    /// same structure a sword_1h case built directly from the class gets.
    ///
    /// Mutation: RigKey answering the rejected word for a resolved item ("weapon:shortsword", which no
    /// gesture authors) turns it red, and so does dropping "shortsword" from WeaponClass.Words.
    /// </summary>
    [Fact]
    public void ANewWeaponOfAnExistingClassDrawsItsClassGesture()
    {
        var item = new EquipmentItem
        {
            ItemId = "test_new_shortsword", Name = "New Shortsword", Tier = 2, Rarity = "uncommon",
            Slot = "mainHand", Subtype = "shortsword",
            EffectTags = new JsonArray("physical", "slashing", "single"),
        };
        var strike = PlayerStrikes.Resolve(item, new CombatDataLoader());
        var key = PlayerStrikes.RigKey(strike, item.ItemType, item.Subtype);
        Assert.Equal("weapon:sword_1h", key);

        var carrier = SweepCompiler.FromAttack(strike.Attack, "player",
            attackerX: 0.0, attackerY: 0.0, attackerZ: 0.0, facingDeg: 0.0);
        var id = new StrikeIdentity(
            Key: key, Family: "player", IdentitySalt: item.ItemId,
            BodyRadius: 0.35, VisualSize: 1.0, Tier: (long)item.Tier, Weight: 2,
            DamageMult: strike.Attack.DamageMultiplier,
            ShippedWindupMs: strike.Attack.WindupMs,
            ActiveMs: strike.Attack.ActiveMs,
            RecoveryMs: strike.Attack.RecoveryMs,
            Claimed: strike.Claimed);
        var tags = PlayerStrikes.DamageTags(item);
        var row = Env.Rows.Resolve(tags);
        var plan = AttackRig.For(id, carrier, ForceProfile.From(id, carrier, AttackRig.Tuning),
                                 row, Env.Rows.ShapeFor(row.Shape));

        Assert.False(plan.IsMiss, $"a new shortsword drew the marked failure: {plan.MissReason}");
        Assert.False(plan.IsNone, $"a new shortsword drew no rig at all: {plan.AbsenceReason}");
        Assert.True(plan.Any, "a new shortsword produced a plan with no strokes");
        Assert.Equal("weapon:sword_1h", plan.Key);
        // The same limb, field for field, as the sword_1h class case with the same salt and tags: the new item
        // draws exactly what its class draws, not merely something of the same structure. (The plan does not
        // read the carrier's reach or arc - the renderer applies those at draw time - so neither this nor any
        // other plan assertion here can tell one class's carrier from another's; the reach copy PlayerCarrier
        // used to keep is held out by WeaponStructureTests instead.)
        var reference = BuildWeapon("sword_1h", item.ItemId, tags).Plan;
        Assert.Equal(reference.StructureKey, plan.StructureKey);
        Assert.Equal(Fingerprint(reference), Fingerprint(plan));
    }

    /// <summary>The sword_1h/dagger rig on its class carrier with a given grade bonus. Built from
    /// BuildWeapon's own case so the identity is the one every other weapon assertion here uses, with
    /// only OrnamentBonus changed; the force profile is re-derived from the graded identity exactly as
    /// production would derive it, even though the bonus does not enter it.</summary>
    private static RigPlan GradedWeapon(string weaponClass, int bonus)
    {
        var c = BuildWeapon(weaponClass, "grade_probe");
        var id = c.Id with { OrnamentBonus = bonus };
        var row = Env.Rows.Resolve(new[] { "physical" });
        return AttackRig.For(id, c.Carrier, ForceProfile.From(id, c.Carrier, AttackRig.Tuning),
                             row, Env.Rows.ShapeFor(row.Shape));
    }

    // ---- the band arrives as a count -------------------------------------------------------------

    /// <summary>
    /// THE ANTICIPATION COUNT REACHES THE PLAN, for every attack that ships.
    ///
    /// ForceProfileTests pins which band each shipped windup falls in; that is a statement about
    /// milliseconds. This is the statement about the picture: the band the profile decided is the
    /// number of strokes the player can actually count during the telegraph. The two are joined by
    /// exactly one line of code, and if that line ever reads GatherCount from the wrong profile - or
    /// clamps it, or thins it - the band table stays green while every telegraph in the game teaches
    /// the wrong thing.
    ///
    /// Bands are asserted to live in their OWN array, apart from Strokes. That separation is the
    /// mechanism behind "the band count may never thin": budget pressure may only reach Strokes, so
    /// dropping three gather strokes to two - which silently downgrades a Commit attack to a Heave
    /// one - is structurally impossible rather than promised in a comment.
    /// </summary>
    [Fact]
    public void TheAnticipationCountReachesThePlanForEveryShippedAttack()
    {
        var seen = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in EnemyCases())
        {
            Assert.False(c.Plan.IsMiss, $"{c.Key}: {c.Plan.MissReason}");
            Assert.Equal(c.Force.GatherCount, c.Plan.Bands.Length);
            Assert.Equal(ForceProfile.GatherCountFor(c.Force.Band), c.Plan.Bands.Length);

            // A band stroke is never also a limb stroke. If the two arrays ever shared entries, a
            // thinning pass over Strokes would take the count with it.
            foreach (var band in c.Plan.Bands)
                Assert.DoesNotContain(band, c.Plan.Strokes);

            seen[c.Key] = $"{c.Force.Band}/{c.Plan.Bands.Length}";
        }

        Assert.Equal(27, seen.Count);
        _out.WriteLine("anticipation counts: "
                       + string.Join(", ", seen.Select(kv => $"{kv.Key}={kv.Value}")));

        // The axis has to be populated at both ends or the count is not information. Nothing an enemy
        // ships is a Flick - that band exists for the player's dagger and bare hands - so the enemy
        // roster must still span at least Swing through Commit.
        var counts = seen.Values.Select(v => v.Split('/')[1]).Distinct().ToArray();
        Assert.True(counts.Length >= 3,
            "every shipped enemy attack draws the same number of anticipation strokes, so the count "
            + "carries no information at all: " + string.Join(", ", counts));
    }

    // ---- degenerate numbers ----------------------------------------------------------------------

    /// <summary>
    /// BAD NUMBERS LOOK ALARMING, NOT MERELY SMALL.
    ///
    /// This is the only mechanism in the whole design that catches bad NUMBERS rather than bad names,
    /// and its failure mode is the quietest one available: a NaN reach clamps to zero, which presents
    /// as a broad dim trail-less front - which is to say as a slow attack, which is to say as nothing
    /// wrong at all. So the assertion is not "it did not throw". It is that the plan is FLAGGED, is
    /// drawn in the colour nothing can override, still draws, and still carries the loudest
    /// anticipation count there is.
    /// </summary>
    [Theory]
    [InlineData(double.NaN, 200.0, 350.0, 1.0, "a windup that is not a number")]
    [InlineData(0.0, 200.0, 350.0, 1.0, "a zero windup")]
    [InlineData(-500.0, 200.0, 350.0, 1.0, "a negative windup")]
    [InlineData(500.0, 0.0, 350.0, 1.0, "a zero active window - nothing to divide the edge speed by")]
    [InlineData(500.0, double.NaN, 350.0, 1.0, "an active window that is not a number")]
    [InlineData(500.0, 200.0, 350.0, double.NaN, "a damage multiplier that is not a number")]
    [InlineData(500.0, 200.0, 350.0, double.PositiveInfinity, "an infinite damage multiplier")]
    [InlineData(500.0, 200.0, double.NaN, 1.0, "a recovery that is not a number, which becomes the fade")]
    public void DegenerateTimingsDrawTheMarkedFailureAndStayUsable(
        double windup, double active, double recovery, double damage, string why)
    {
        var carrier = EnemyCarrier(new EnemyAttackDef
        { AttackId = "beast_bite", Shape = "arc", Arc = 55, Range = 1.4, Active = 200 });

        var id = new StrikeIdentity(
            Key: "beast_bite",
            Family: "beast",
            IdentitySalt: "degenerate_probe",
            BodyRadius: 0.4,
            VisualSize: 1.0,
            Tier: 1,
            Weight: 3,
            DamageMult: damage,
            ShippedWindupMs: windup,
            ActiveMs: active,
            RecoveryMs: recovery,
            Claimed: true);

        var force = ForceProfile.From(id, carrier, AttackRig.Tuning);
        Assert.True(force.IsDegenerate, why + " was not flagged");

        var row = Env.Rows.Resolve(new[] { "physical" });
        var plan = AttackRig.For(id, carrier, force, row, Env.Rows.ShapeFor(row.Shape));

        Assert.True(plan.IsMiss, why + " drew an ordinary bite");
        Assert.True(plan.IgnoreColourOverride, why + " drew in the creature's own colour");
        Assert.True(plan.Any, why + " drew nothing at all, which is indistinguishable from working");
        Assert.Equal(3, plan.Bands.Length);
        Assert.True(plan.MissReason is not null && plan.MissReason.Contains("degenerate", StringComparison.OrdinalIgnoreCase),
            "the warning must say the numbers were bad, not that the verb was missing: " + plan.MissReason);

        // Usable means usable: every value the renderer will multiply must still be finite, or the
        // alarm itself becomes the NaN that presents as a hole somewhere else entirely.
        AssertEveryValueFinite(plan, why);
        Assert.True(double.IsFinite(force.FadeSeconds) && force.FadeSeconds > 0.0,
            why + " produced a fade the carrier can never finish");
    }

    // ---- mounts ----------------------------------------------------------------------------------

    /// <summary>
    /// EVERY STROKE MOUNTS ON A FRAME ITS CARRIER ACTUALLY PUBLISHES.
    ///
    /// Not "the mount enum has that member" - the carrier this rig is riding is asked, at the
    /// progress the rig itself would ask at, and it must answer a frame. A mount that resolves to
    /// Frame.None draws nothing: zero vectors, a zero span, a limb that silently is not there. That
    /// is the failure this codebase specialises in, and by construction it produces no error of any
    /// kind - the samples exist, the loop runs, and the creature simply has no jaws.
    ///
    /// The per-frame arithmetic is taken verbatim from RigPlan's own doc comment, so this test
    /// exercises the contract the renderer is told to implement rather than a paraphrase of it.
    /// </summary>
    [Fact]
    public void EveryStrokeMountsOnAFrameItsCarrierActuallyPublishes()
    {
        var drawn = 0;
        foreach (var c in EnemyCases().Concat(WeaponCases()))
        {
            Assert.False(c.Plan.IsMiss, $"{c.Key}: {c.Plan.MissReason}");

            foreach (var stroke in c.Plan.Strokes.Concat(c.Plan.Bands))
            {
                // FIELD is a rim placement and only a Disc has a rim. Stated as its own assertion so
                // a row that binds it on a blade fails by NAME rather than by a vanished stroke.
                if (stroke.Mount == RigMount.Field)
                    Assert.True(c.Carrier.Kind == SweepKind.Disc,
                        $"{c.Key} binds the FIELD mount on a {c.Carrier.Kind} carrier, which "
                        + "publishes no rim for it to sit on");

                foreach (var u in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
                    for (var i = 0; i < stroke.Count; i++)
                    {
                        if (!c.Plan.TryLocal(stroke, i, u, out var x, out var y, out var z, out var lag))
                            continue;   // an appear gate, not a failure: a ground ring before contact
                        var p = c.Plan.MountParam(stroke, u, lag);
                        var frame = LiveCarrierField.FrontFrame(c.Carrier, p, c.Id.BodyRadius,
                                                                stroke.BearingDeg);
                        Assert.True(frame.Valid,
                            $"{c.Key}: a {stroke.Mount} stroke asked its {c.Carrier.Kind} carrier for "
                            + $"a frame at p={p:0.###} and got none, so it would draw nothing at all");
                        Assert.True(frame.R1 >= frame.R0,
                            $"{c.Key}: the frame's span is inverted at p={p:0.###} (R0 {frame.R0:0.###} "
                            + $"> R1 {frame.R1:0.###}), which draws the limb backwards through the body");
                        Assert.True(double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(z),
                            $"{c.Key}: non-finite limb sample at u={u}");
                        drawn++;
                    }
            }

            Assert.True(c.Plan.Any, $"{c.Key} produced no strokes at all");
        }

        Assert.True(drawn > 0, "not one sample in the whole catalogue resolved to a frame");
        _out.WriteLine($"{drawn} mounted samples resolved across 37 rows");
    }

    /// <summary>
    /// THE CONVERSE, which is the half that can actually fail today.
    ///
    /// Six rows bind FIELD, and they are the six whose archetype template ships shape "circle". If a
    /// content edit ever changed one of those shape words, the carrier would compile as an Arc and
    /// the rig would otherwise draw a rim fanned around a blade - geometry the kernel never tests,
    /// presented to the player as though it did. It is a content gap and it is answered as one.
    ///
    /// Note what this asserts about the miss itself: a mount the carrier does not publish is a MISS,
    /// not an absence. The carrier is working; the pairing is wrong, and someone has to be told.
    /// </summary>
    [Fact]
    public void AFieldBindingRowOnAnArcCarrierIsAMiss()
    {
        var arc = SweepCompiler.FromFootprint(
            "arc", 2.0, 90, 1.0, 0.5, 2.0, 0.0, 0.0, 300,
            ownerId: "rig_probe", attackerX: 0, attackerY: 0, attackerZ: 0, facingDeg: 0);

        var fieldRows = new List<string>();
        foreach (var c in EnemyCases())
        {
            if (!c.Plan.Strokes.Any(s => s.Mount == RigMount.Field)) continue;
            fieldRows.Add(c.Key);

            var row = Env.Rows.Resolve(new[] { "physical" });
            var plan = AttackRig.For(c.Id, arc, ForceProfile.From(c.Id, arc, AttackRig.Tuning),
                                     row, Env.Rows.ShapeFor(row.Shape));

            Assert.True(plan.IsMiss,
                $"{c.Key} binds FIELD and drew happily on an Arc carrier, which has no rim: the rig "
                + "would be describing geometry the kernel never tests");
            Assert.True(plan.MissReason is not null
                        && plan.MissReason.Contains("FIELD", StringComparison.Ordinal),
                "the warning must name the mount: " + plan.MissReason);
        }

        fieldRows.Sort(StringComparer.Ordinal);
        _out.WriteLine("FIELD-binding rows: " + string.Join(", ", fieldRows));

        // Pinned, because the set is derived from content: these are exactly the archetype templates
        // shipping shape "circle". A template whose shape word changes moves this list, and that is a
        // decision someone should make on purpose rather than discover on screen.
        Assert.Equal(
            new[] { "aberration_warp_strike", "elemental_eruption", "elemental_pulse",
                    "ooze_dissolve", "ooze_engulf", "ooze_splash" },
            fieldRows.ToArray());
    }

    /// <summary>
    /// A Rect carrier is an ABSENCE, not a miss - and that distinction is the whole design.
    ///
    /// A Rect is a body volume translating along its facing; it has no leading edge for a limb to
    /// ride. The carrier is working exactly as designed, so magenta over it would be magenta over a
    /// working feature, which is how a team learns to ignore magenta. The same rule covers an
    /// unclaimed identity: an ability has no AttackId and a skill carrier is not a limb.
    /// </summary>
    [Fact]
    public void AbsenceIsNotAMiss()
    {
        var row = Env.Rows.Resolve(new[] { "physical" });
        var shape = Env.Rows.ShapeFor(row.Shape);

        var rect = SweepCompiler.FromFootprint(
            "rect", 2.0, 90, 1.5, 0.5, 2.0, 0.0, 0.0, 300,
            ownerId: "rig_probe", attackerX: 0, attackerY: 0, attackerZ: 0, facingDeg: 0);
        Assert.Equal(SweepKind.Rect, rect.Kind);

        var claimedOnRect = new StrikeIdentity(
            Key: "beast_bite", Family: "beast", IdentitySalt: "wolf",
            BodyRadius: 0.4, VisualSize: 1.0, Tier: 1, Weight: 3, DamageMult: 1.0,
            ShippedWindupMs: 500, ActiveMs: 200, RecoveryMs: 350, Claimed: true);

        var onRect = AttackRig.For(claimedOnRect, rect,
                                   ForceProfile.From(claimedOnRect, rect, AttackRig.Tuning),
                                   row, shape);
        Assert.True(onRect.IsNone, "a Rect carrier publishes no leading edge; that is an absence");
        Assert.False(onRect.IsMiss, "a working carrier kind must never be painted as a failure");
        Assert.False(onRect.Any);
        Assert.True(onRect.AbsenceReason is not null, "an absence must still say why, at info level");

        var arc = SweepCompiler.FromFootprint(
            "arc", 2.0, 90, 1.0, 0.5, 2.0, 0.0, 0.0, 300,
            ownerId: "rig_probe", attackerX: 0, attackerY: 0, attackerZ: 0, facingDeg: 0);

        // The ability branch and the skill-carrier branch: Claimed false, key deliberately empty.
        // Everything else on the record is still filled in truthfully, because the fade length and
        // the anticipation count are derived from those numbers.
        var unclaimed = new StrikeIdentity(
            Key: "", Family: "beast", IdentitySalt: "wolf",
            BodyRadius: 0.4, VisualSize: 1.0, Tier: 1, Weight: 3, DamageMult: 1.0,
            ShippedWindupMs: 500, ActiveMs: 200, RecoveryMs: 350, Claimed: false);
        var none = AttackRig.For(unclaimed, arc,
                                 ForceProfile.From(unclaimed, arc, AttackRig.Tuning), row, shape);
        Assert.True(none.IsNone);
        Assert.False(none.IsMiss);
        Assert.False(none.Any);

        // A null identity is the same answer: a carrier that was never given one.
        var nullId = AttackRig.For(null, arc, ForceProfile.Neutral(AttackRig.Tuning), row, shape);
        Assert.True(nullId.IsNone);
        Assert.False(nullId.IsMiss);

        // And the caller bug, which is neither: Claimed with nothing to look up. It demands a marked
        // failure while giving the warning no name, so it must be loud AND blamed on the caller.
        var contradiction = new StrikeIdentity(
            Key: "", Family: "beast", IdentitySalt: "wolf",
            BodyRadius: 0.4, VisualSize: 1.0, Tier: 1, Weight: 3, DamageMult: 1.0,
            ShippedWindupMs: 500, ActiveMs: 200, RecoveryMs: 350, Claimed: true);
        var bug = AttackRig.For(contradiction, arc,
                                ForceProfile.From(contradiction, arc, AttackRig.Tuning), row, shape);
        Assert.True(bug.IsMiss, "Claimed with an empty key must not be quietly treated as an absence");
        Assert.False(bug.IsNone);
    }

    // ---- determinism -------------------------------------------------------------------------------

    /// <summary>
    /// The same identity derives a byte-identical plan every time it is asked.
    ///
    /// No RNG, no clock, no frame index, no String.GetHashCode - that last one is randomised per
    /// process in .NET, so a seed taken from it would give the same creature a different silhouette
    /// in a replay, on another machine and in a headless dump, while looking perfectly stable inside
    /// any one session. That is the defect shape this asserts against, and it is one a single-run
    /// eyeball test cannot see.
    /// </summary>
    [Fact]
    public void ThePlanIsIdenticalForTheSameIdentityTwice()
    {
        foreach (var key in AttackRig.GestureKeys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var a = Fingerprint(BuildKey(key, "same_salt").Plan);
            var b = Fingerprint(BuildKey(key, "same_salt").Plan);
            Assert.True(a == b, $"'{key}' derived two different plans from one identity");
        }
    }

    /// <summary>
    /// THE ASSERTION THAT MAKES THE DISTINCTNESS NUMBER MEAN ANYTHING.
    ///
    /// This project shipped a distinctness metric measured over a field the identity seed jittered,
    /// so the metric could never fail and had to be rebuilt. The arrangement that fixes it has two
    /// halves and BOTH are asserted here, because either alone is satisfiable by a broken system:
    ///
    ///   The seed MOVES the limb. Without this, a seed that did nothing would pass the half below
    ///   trivially and every wolf in the game would be identical to every other.
    ///
    ///   The seed NEVER moves the structure key. Without this, a row that declared its realised
    ///   stroke count instead of its authored range would report two wolves of different breeds as
    ///   structurally different creatures, and the distinctness metric would pass by inflating
    ///   itself - which is exactly what happened last time.
    /// </summary>
    [Fact]
    public void TheSeedMovesTheLimbButNeverTheStructureKey()
    {
        var salts = Enumerable.Range(0, 24).Select(i => "salt_" + i).ToArray();

        foreach (var key in AttackRig.GestureKeys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var keys = salts.Select(s => BuildKey(key, s).Plan.StructureKey)
                            .Distinct(StringComparer.Ordinal)
                            .ToArray();
            Assert.True(keys.Length == 1,
                $"'{key}' reports {keys.Length} different structures across {salts.Length} identity "
                + "salts. The seed may only move stroke counts inside an authored range, stroke "
                + "lengths, spacing jitter and crossing parity - never a mount, a generator, an echo "
                + "axis, a gather function, the band count or the ornament family, because those are "
                + "exactly what the metric measures:\n  " + string.Join("\n  ", keys));
        }

        // undead_swipe seeds both of its stroke lengths and both of its lateral offsets, so any salt
        // change must reach the samples. A rig that answered one silhouette for every skeleton in the
        // game would otherwise sail through the invariance half above.
        var variants = salts.Select(s => Fingerprint(BuildKey("undead_swipe", s).Plan))
                            .Distinct(StringComparer.Ordinal)
                            .Count();
        Assert.True(variants > 1,
            "undead_swipe drew the identical limb for all " + salts.Length + " identity salts, so "
            + "the micro-variation seed is not reaching the geometry at all");
        _out.WriteLine($"undead_swipe: {variants} distinct limbs over {salts.Length} salts");

        // Two wolves in one pack must bite identically; a wolf and a dire wolf must not. The salt is
        // the DEFINITION id, never the live entity id, and this is what that buys.
        Assert.Equal(Fingerprint(BuildKey("beast_claw", "dire_wolf").Plan),
                     Fingerprint(BuildKey("beast_claw", "dire_wolf").Plan));
    }

    // ---- distinctness --------------------------------------------------------------------------------

    /// <summary>
    /// HOW MANY OF THE 27 ENEMY VERBS ARE ACTUALLY DIFFERENT FIGURES - measured, with the threshold
    /// stated up front and the number printed even when it disappoints.
    ///
    /// The characteristic failure of a grammar is COLLAPSE: every input deriving the same output
    /// while the source reads as though it varies. It has happened in this codebase for real - thirty
    /// skills once drew the identical effect because the director keyed on a tag family no shipped
    /// skill carries - and it is undetectable by inspection, because each individual derivation looks
    /// perfectly reasonable.
    ///
    /// The structure key excludes the identity seed BY CONSTRUCTION (see the test above), so this
    /// number cannot be inflated by jitter. Collisions are printed in full: a threshold that is met
    /// while two verbs quietly share a figure is still worth knowing about, and the spec names the
    /// ones it expects to lose.
    /// </summary>
    [Fact]
    public void EnemyVerbsDeriveDistinctStructures()
    {
        var byStructure = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var c in EnemyCases())
        {
            Assert.False(c.Plan.IsMiss, $"{c.Key}: {c.Plan.MissReason}");
            Assert.NotEqual("", c.Plan.StructureKey);
            Assert.DoesNotContain("UNDECLARED", c.Plan.StructureKey, StringComparison.Ordinal);
            if (!byStructure.TryGetValue(c.Plan.StructureKey, out var list))
                byStructure[c.Plan.StructureKey] = list = new List<string>();
            list.Add(c.Key);
        }

        Report("enemy", 27, byStructure);
        Assert.True(byStructure.Count >= 24,
            $"only {byStructure.Count} of 27 enemy verbs derive a distinct structure; the threshold "
            + "is 24. " + Collisions(byStructure));
    }

    /// <summary>
    /// The same measurement over the ten weapon classes, at the stated threshold of 9.
    ///
    /// The threshold allows exactly one collision, deliberately: weapon:unarmed and weapon:dagger are
    /// a point and a short beam twice over, and the design named them in advance as the likeliest
    /// structural pair. Allowing one is an admission, not a loophole - if the collision lands
    /// somewhere unexpected instead, the printed groups say so.
    ///
    /// Note that all ten are measured on the SAME arc, because that is what ships: every swing in the
    /// game compiles from the unarmed profile until the quarantined footprint swap lands. Ten
    /// silhouettes on one arc is the claim, and it is the claim being tested.
    /// </summary>
    [Fact]
    public void WeaponClassesDeriveDistinctStructures()
    {
        var byStructure = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var c in WeaponCases())
        {
            Assert.False(c.Plan.IsMiss, $"{c.Key}: {c.Plan.MissReason}");
            Assert.DoesNotContain("UNDECLARED", c.Plan.StructureKey, StringComparison.Ordinal);
            if (!byStructure.TryGetValue(c.Plan.StructureKey, out var list))
                byStructure[c.Plan.StructureKey] = list = new List<string>();
            list.Add(c.Key);
        }

        Report("weapon", 10, byStructure);
        Assert.True(byStructure.Count >= 9,
            $"only {byStructure.Count} of 10 weapon classes derive a distinct structure; the "
            + "threshold is 9. " + Collisions(byStructure));
    }

    // ---- hygiene -------------------------------------------------------------------------------------

    /// <summary>
    /// Not one sample, width, offset or lag in the entire catalogue is non-finite.
    ///
    /// A NaN here does not fail here. It fails somewhere else entirely - in a mesh, as a hole or a
    /// spike - which is the expensive kind of defect to chase back to its source, and the rig is
    /// built from trigonometry, divisions and powers over authored constants, so it is a live risk
    /// rather than a theoretical one.
    /// </summary>
    [Fact]
    public void NoRowEmitsANonFiniteValue()
    {
        foreach (var key in AttackRig.GestureKeys.OrderBy(k => k, StringComparer.Ordinal))
            AssertEveryValueFinite(BuildKey(key, "finite_probe").Plan, key);
    }

    /// <summary>
    /// Exactly one stroke per plan is PRIMARY, and the distance LOD is carried on the plan.
    ///
    /// Beyond primaryOnlyBeyond the renderer emits that stroke alone, so two primaries would mean the
    /// LOD silently picked one of them and a pack at the edge of the screen would draw a different
    /// creature from the same pack up close. Zero primaries is worse: the whole rig vanishes at
    /// distance while looking correct in every screenshot anyone takes of it.
    /// </summary>
    [Fact]
    public void ExactlyOneStrokeCarriesTheDistanceLod()
    {
        foreach (var key in AttackRig.GestureKeys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var plan = BuildKey(key, "lod_probe").Plan;
            var primaries = plan.Strokes.Count(s => s.Primary);
            Assert.True(primaries == 1,
                $"'{key}' declares {primaries} primary strokes; the distance LOD emits the primary "
                + "alone, so anything but exactly one changes what the creature is at range");
            Assert.True(plan.PrimaryOnlyBeyond > 0f && plan.NoRigBeyond > plan.PrimaryOnlyBeyond,
                $"'{key}' carries an LOD ladder that does not descend: "
                + $"{plan.PrimaryOnlyBeyond} then {plan.NoRigBeyond}");

            // Bands are an information channel, never the limb, so none of them may be the one
            // stroke that survives distance thinning.
            Assert.DoesNotContain(plan.Bands, s => s.Primary);
        }
    }

    // ---- body sockets (spec 6.3, 6.4) -------------------------------------------------------------------

    /// <summary>
    /// EVERY ROW SAYS WHERE ON A BODY IT COMES FROM, AND WHICH BODY DEGREE OF FREEDOM ACTS IT OUT.
    ///
    /// A row with no list would reach a body with nothing to root at and fall back to the body radius
    /// - the limb drawn from a point on a circle while the creature's jaw sits somewhere else, which
    /// renders, ships, and reads as "the attack looks a bit detached". A style of None would leave the
    /// body with no verb to pose. "Exactly one" is enforced where it is declared: RigBuild.Socket
    /// throws on a second call, so a row that declared twice fails here as an exception naming its key
    /// rather than passing with whichever list happened to run last.
    /// </summary>
    [Fact]
    public void EveryGestureDeclaresExactlyOneSocketListAndStyle()
    {
        var rows = 0;
        foreach (var key in AttackRig.GestureKeys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var plan = BuildKey(key, "socket_probe").Plan;
            Assert.False(plan.IsMiss, $"{key}: {plan.MissReason}");
            Assert.True(plan.SocketPrefs.Length > 0,
                $"'{key}' declares no socket list, so a body would root it at the body radius and "
                + "the drawn limb would leave from nowhere the creature has anatomy");
            Assert.True(plan.Style != StrikeStyle.None,
                $"'{key}' declares no strike style, so the body has no degree of freedom to act it out");
            rows++;
        }
        Assert.Equal(37, rows);
    }

    /// <summary>
    /// Every enemy list ENDS in a socket every body publishes, and every weapon list ends in CORE.
    ///
    /// The tail of the list is the guarantee that the renderer's "no preferred socket published"
    /// warning never fires for an enemy that has a body (spec 6.3, 6.5). A list ending in HAND.R would
    /// resolve on a golem and fall through on a slime, and the slime would silently draw from its body
    /// radius. Checked against AllAttackKeys and WeaponProfiles rather than a list typed here, for the
    /// same both-directions reason as the coverage test.
    /// </summary>
    [Fact]
    public void EnemySocketListsEndInAUniversalSocket()
    {
        var enemyKeys = AttackProfileGenerator.AllAttackKeys().ToList();
        Assert.Equal(27, enemyKeys.Count);
        foreach (var key in enemyKeys)
        {
            var prefs = BuildKey(key, "socket_probe").Plan.SocketPrefs;
            Assert.True(prefs.Length > 0 && BodySockets.Universal.Contains(prefs[^1]),
                $"'{key}' ends its socket list in {Names(prefs)}, which not every body publishes; "
                + "an enemy whose plan lacks it would fall back to the body radius");
        }

        Assert.Equal(10, CombatGen.WeaponProfiles.Count);
        foreach (var cls in CombatGen.WeaponProfiles.Keys)
        {
            var prefs = BuildWeapon(cls, "socket_probe").Plan.SocketPrefs;
            Assert.True(prefs.Length > 0 && prefs[^1] == BodySocket.Core,
                $"weapon '{cls}' ends its socket list in {Names(prefs)} rather than CORE");
        }
    }

    /// <summary>APEX is body-only: it carries the nameplate and the float text, and a strike rooted at
    /// the top of a creature's head is not an anatomy any row describes (spec 6.1).</summary>
    [Fact]
    public void NoRowNamesApex()
    {
        foreach (var key in AttackRig.GestureKeys.OrderBy(k => k, StringComparer.Ordinal))
            Assert.DoesNotContain(BodySocket.Apex, BuildKey(key, "socket_probe").Plan.SocketPrefs);
        Assert.DoesNotContain(BodySocket.Apex, MissPlan().SocketPrefs);
    }

    /// <summary>
    /// SOCKETS ARE NOT STRUCTURE. The distinctness key measures what the limb IS; where a creature
    /// grows it from is a property of the body. A key that carried the socket list would count one
    /// figure on two anatomies as two structures, and the metric would pass by inflating itself -
    /// the defect it was rebuilt to refuse. The socket spellings are uppercase and dotted, and no
    /// structure token is, so their absence from every key is a real check rather than a pun.
    /// </summary>
    [Fact]
    public void SocketDeclarationsDoNotEnterTheStructureKey()
    {
        var words = new[] { "MAW", "HAND", "CORE", "BASE", "TAIL", "LIMB" };
        foreach (var key in AttackRig.GestureKeys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var plan = BuildKey(key, "socket_probe").Plan;
            Assert.True(plan.SocketPrefs.Length > 0, $"'{key}' declares no sockets, so this proves nothing");
            foreach (var w in words)
                Assert.False(plan.StructureKey.Contains(w, StringComparison.Ordinal),
                    $"'{key}' structure key carries the socket word {w}: {plan.StructureKey}");
        }
    }

    /// <summary>
    /// The marked failure declares [CORE] and NO style; an absence declares nothing at all.
    ///
    /// CORE because every body publishes it, the MISS body included. No style because the miss rig
    /// must not act out the verb it failed to find: the body substitutes its own [CORE] Brace and
    /// prints it as a substitution (spec 5.7.4). An absence is not a limb, so it roots nowhere - a
    /// plausible default list there would give an ability a socket it never claimed.
    /// </summary>
    [Fact]
    public void MissRigDeclaresCore()
    {
        var misses = new List<(string Why, RigPlan Plan)> { ("a claimed word with no gesture", MissPlan()) };

        var degenerateCarrier = EnemyCarrier(new EnemyAttackDef
        { AttackId = "beast_bite", Shape = "arc", Arc = 55, Range = 1.4, Active = 200 });
        var degenerate = new StrikeIdentity(
            Key: "beast_bite", Family: "beast", IdentitySalt: "degenerate_probe",
            BodyRadius: 0.4, VisualSize: 1.0, Tier: 1, Weight: 3, DamageMult: 1.0,
            ShippedWindupMs: 0.0, ActiveMs: 200, RecoveryMs: 350, Claimed: true);
        var physical = Env.Rows.Resolve(new[] { "physical" });
        misses.Add(("degenerate numbers", AttackRig.For(
            degenerate, degenerateCarrier, ForceProfile.From(degenerate, degenerateCarrier, AttackRig.Tuning),
            physical, Env.Rows.ShapeFor(physical.Shape))));

        foreach (var (why, plan) in misses)
        {
            Assert.True(plan.IsMiss, why + " did not come back as the marked failure");
            Assert.Equal(new[] { BodySocket.Core }, plan.SocketPrefs);
            Assert.Equal(StrikeStyle.None, plan.Style);
        }

        var absent = RigPlan.None;
        Assert.Empty(absent.SocketPrefs);
        Assert.Equal(StrikeStyle.None, absent.Style);

        var rect = SweepCompiler.FromFootprint(
            "rect", 2.0, 90, 1.5, 0.5, 2.0, 0.0, 0.0, 300,
            ownerId: "rig_probe", attackerX: 0, attackerY: 0, attackerZ: 0, facingDeg: 0);
        var onRect = new StrikeIdentity(
            Key: "beast_bite", Family: "beast", IdentitySalt: "wolf",
            BodyRadius: 0.4, VisualSize: 1.0, Tier: 1, Weight: 3, DamageMult: 1.0,
            ShippedWindupMs: 500, ActiveMs: 200, RecoveryMs: 350, Claimed: true);
        var rectPlan = AttackRig.For(onRect, rect, ForceProfile.From(onRect, rect, AttackRig.Tuning),
                                     physical, Env.Rows.ShapeFor(physical.Shape));
        Assert.True(rectPlan.IsNone);
        Assert.Empty(rectPlan.SocketPrefs);
        Assert.Equal(StrikeStyle.None, rectPlan.Style);
    }

    /// <summary>
    /// WHAT A SOCKET CAN MOVE, PINNED PER ROW (spec 6.4, D39).
    ///
    /// Only a primary that starts at its own root can be re-rooted on a body; a jaw pair drawn at the
    /// reach stays on the carrier's front, where the hit is. The class is measured from what each row
    /// BUILT (PrimaryRoot, at u = 0), not declared, so a row edit that moves a root - a blade that
    /// starts at 0.5 instead of 0.1 - moves a row between classes here, on purpose, instead of quietly
    /// changing whether the body can carry it. elemental_blast is the one row whose class is decided
    /// by content: its comb's parity follows the element's facet count, so it is checked on one odd
    /// and one even element, each asserted to still have that parity so the check cannot go vacuous.
    /// </summary>
    [Fact]
    public void PrimaryRootClassesArePinned()
    {
        var byClass = new SortedDictionary<string, List<string>>(StringComparer.Ordinal)
        {
            ["ROOTED"] = new(), ["NEAR"] = new(), ["FRONT"] = new(), ["FIELD"] = new(),
        };
        foreach (var c in EnemyCases())
        {
            if (c.Key == "elemental_blast") continue;
            Assert.False(c.Plan.IsMiss, $"{c.Key}: {c.Plan.MissReason}");
            byClass[RootClass(c.Plan, c.Key)].Add(c.Key);
        }
        foreach (var list in byClass.Values) list.Sort(StringComparer.Ordinal);
        foreach (var (cls, members) in byClass)
            _out.WriteLine($"{cls}: {string.Join(", ", members)}");

        Assert.Equal(new[] { "aberration_lash", "beast_lunge", "construct_sweep", "dragon_tail_sweep",
                             "humanoid_thrust", "insect_sting" }, byClass["ROOTED"].ToArray());
        Assert.Equal(new[] { "beast_claw", "dragon_breath", "humanoid_overhead", "humanoid_swing",
                             "insect_charge", "undead_rend", "undead_swipe" }, byClass["NEAR"].ToArray());
        Assert.Equal(new[] { "aberration_devour", "beast_bite", "construct_slam", "construct_smash",
                             "dragon_bite", "insect_mandible", "undead_grab" }, byClass["FRONT"].ToArray());
        Assert.Equal(new[] { "aberration_warp_strike", "elemental_eruption", "elemental_pulse",
                             "ooze_dissolve", "ooze_engulf", "ooze_splash" }, byClass["FIELD"].ToArray());

        // The one row whose root lies BEHIND the pivot: the beam that SocketRoot collapses onto the
        // TAIL socket instead of running it back through the body.
        var tail = BuildKey("dragon_tail_sweep", "socket_probe").Plan.PrimaryRoot();
        Assert.True(Math.Abs(tail.XMin - (-0.35f)) < 1e-3f,
            $"dragon_tail_sweep's primary should start 0.35 behind the root, not at {tail.XMin}");

        // A FIELD primary has no root at all, and says so with a value no comparison mistakes for one.
        Assert.True(float.IsNaN(BuildKey("ooze_engulf", "socket_probe").Plan.PrimaryRoot().XMin));

        var blast = AttackProfileGenerator.Generate(Probe("elemental", "seed_socket"))
            .Single(a => a.AttackId == "elemental_blast");
        foreach (var (tags, odd, expected) in new[]
                 {
                     (new[] { "arcane" }, true, "ROOTED"),
                     (new[] { "frost" }, false, "NEAR"),
                 })
        {
            var facets = Env.Rows.ShapeFor(Env.Rows.Resolve(tags).Shape).Facets;
            Assert.True(((facets & 1) == 1) == odd,
                $"'{tags[0]}' now resolves to {facets} facets, so it no longer exercises the "
                + (odd ? "odd" : "even") + " comb; pick another element");
            var plan = BuildEnemy("elemental", blast, "seed_socket", tags).Plan;
            Assert.Equal(expected, RootClass(plan, "elemental_blast/" + tags[0]));
        }
    }

    /// <summary>
    /// DriveAt answers the drive TryLocal actually applied, appear gate and re-base included.
    ///
    /// The body normalises its strike progress from this number (spec 5.7.2), so it must be the
    /// renderer's own: a re-base written twice would open the body's jaw on a different schedule from
    /// the drawn one the first time anyone gated a primary. The comparison against TryLocal is the
    /// half that can fail - a sample of (1, 0, 0) on the Scale channel makes TryLocal's x the applied
    /// drive itself, so the two are compared bit for bit rather than re-derived by formula.
    /// </summary>
    [Fact]
    public void DriveAtAppliesTheAppearRebase()
    {
        var drive = new RigDrive(RigUFunc.Extend, RigChannel.Scale, 0.2f, 1.0f);
        var stroke = new RigStroke(0, 1, RigMount.Front, RigStrokeKind.Curve, 1f, 0f, true,
                                   0f, 0f, 0f, 0f, 0f, 0f, 0.8f, drive, 0f, 0f);
        var plan = new RigPlan { Samples = new[] { 1f, 0f, 0f, 0f }, Strokes = new[] { stroke } };

        foreach (var u in new[] { 0.0, 0.25, 0.5, 0.79 })
        {
            Assert.Equal(drive.Evaluate(0.0), plan.DriveAt(stroke, u), 12);
            Assert.False(plan.TryLocal(stroke, 0, u, out _, out _, out _, out _),
                $"the stroke is gated off below appear 0.8 and drew at u={u}");
        }

        foreach (var u in new[] { 0.81, 0.85, 0.9, 0.95, 1.0 })
        {
            var d = plan.DriveAt(stroke, u);
            Assert.True(Math.Abs(d - drive.Evaluate((u - 0.8) / 0.2)) < 1e-5,
                $"DriveAt({u}) = {d} is not the drive re-based from the appear gate");
            Assert.True(plan.TryLocal(stroke, 0, u, out var x, out _, out _, out _));
            Assert.Equal((float)d, x);
        }

        // A non-finite progress is progress 0, exactly as TryLocal reads it.
        Assert.Equal(drive.Evaluate(0.0), plan.DriveAt(stroke, double.NaN), 12);

        // An ungated stroke is the identity re-base.
        var open = new RigStroke(0, 1, RigMount.Front, RigStrokeKind.Curve, 1f, 0f, true,
                                 0f, 0f, 0f, 0f, 0f, 0f, 0f, drive, 0f, 0f);
        foreach (var u in new[] { 0.0, 0.3, 0.7, 1.0 })
            Assert.Equal(drive.Evaluate(u), plan.DriveAt(open, u), 12);

        // No drive, no progress: NaN, never a plausible 0 or 1 the body could mistake for a stroke.
        var still = new RigStroke(0, 1, RigMount.Front, RigStrokeKind.Curve, 1f, 0f, true,
                                  0f, 0f, 0f, 0f, 0f, 0f, 0f, RigDrive.None, 0f, 0f);
        Assert.True(double.IsNaN(plan.DriveAt(still, 0.5)));
    }

    // ---- the held edge (people spec 5.14.3, D62 as amended by D146; T73, RigConstructionsHaveStations; WE4) ----------
    //
    // A graded sword used to shed every glyph within about 0.14 tiles of its tip (WEAPON_INTEGRATION_SPEC A.4 item 1),
    // and D62's fixed "outer 60%" would have shed an axe's from its haft. The composed held item now says where it cuts
    // (HeldEdge: its length and the cutting span in fractions of grip-to-tip), and AttackRig spreads the ornaments
    // evenly BY RADIAL DISTANCE FROM THE GRIP over the part of the rig that maps onto that span, sized by the length.
    // These cases hold the four claims that make that safe: no edge is today's rig to the bit; an edge moves only the
    // ornament; every ornament lies inside the mapped span, evenly by radial distance; and the swing's named parts are
    // words the held item's chassis actually has.

    /// <summary>The fixture edges, one per class that sheds, from D146's own numbers (a sword cuts over 0.08-1.0 of its
    /// length, an axe's bit over 0.80-0.95, a mace's head is a ball at the end) and the classes' shipped lengths
    /// (weapon-parts-*.json's scale). Fixtures, not the composed items: only sword_1h is composed before WE3, and the law
    /// is the same for every class, which is what these exercise; the composed sword_1h rides on top
    /// (<see cref="ComposedSwordEdges"/>).</summary>
    private static readonly (string Class, HeldEdge Edge)[] FixtureEdges =
    {
        ("sword_1h", new HeldEdge(0.95f, 0.08f, 1.00f)),
        ("sword_2h", new HeldEdge(1.30f, 0.06f, 1.00f)),
        ("axe", new HeldEdge(0.90f, 0.80f, 0.95f)),
        ("mace", new HeldEdge(0.85f, 0.82f, 1.00f)),
        ("hammer_2h", new HeldEdge(1.20f, 0.82f, 1.00f)),
        ("spear", new HeldEdge(1.60f, 0.88f, 1.00f)),
        ("staff", new HeldEdge(1.50f, 0.80f, 1.00f)),
        // A narrow span inside a long blade: the case where "fraction of the stroke" and "radial distance" part ways
        // most on a straight part, because the blade starts 0.10 off the grip.
        ("sword_1h", new HeldEdge(0.95f, 0.30f, 0.55f)),
    };

    /// <summary>The shipped sword_1h composed through the held grammar at T1-T4 (WE1's rows), each with the edge the
    /// grammar publishes (HeldAnchors.Edge): the edge WE6 will hand the rig.</summary>
    private static IEnumerable<(string Class, HeldEdge Edge)> ComposedSwordEdges()
    {
        var root = Env.Root;
        var weapons = WeaponModelsCatalog.Load(root).Config;
        Assert.True(weapons is { GrammarAvailable: true }, weapons?.GrammarWarning ?? "weapon-models.json did not load");
        var (details, warning, _) = GearDetailsConfig.Load(root);
        Assert.True(details is not null, warning);
        var palette = MaterialPaletteConfig.Load(root).Config;
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            var spec = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", tier, "", "", "iron", 0, false),
                                                weapons!, details!, Env.Rows, palette);
            Assert.True(spec.Anchors.Edge is not null, $"the composed sword_1h at T{tier} publishes no edge");
            yield return ("sword_1h", spec.Anchors.Edge!);
        }
    }

    /// <summary>One weapon class's plan with a held edge: BuildWeapon's own case, re-derived with the edge, so the only
    /// difference from the edge-less plan is the argument.</summary>
    private static RigPlan WithEdge(Case c, HeldEdge? edge, int bonus = 0)
    {
        var id = c.Id with { OrnamentBonus = bonus };
        var row = Env.Rows.Resolve(new[] { "physical" });
        return AttackRig.For(id, c.Carrier, ForceProfile.From(id, c.Carrier, AttackRig.Tuning), row,
                             Env.Rows.ShapeFor(row.Shape), edge);
    }

    /// <summary>A stroke's sample k at u = 1 in the limb frame, through the plan's own TryLocal: the test's independent
    /// reading of where the drawn point is.</summary>
    private static (float X, float Y, float Z) At(RigPlan p, RigStroke s, int k)
    {
        Assert.True(p.TryLocal(s, k, 1.0, out var x, out var y, out var z, out _), $"sample {k} is gated off at u = 1");
        return (x, y, z);
    }

    private static float Rho((float X, float Y, float Z) v) => MathF.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

    /// <summary>The radial distance from the grip of the point at fractional place t (index t * (Count - 1)) on a stroke,
    /// linearly between its two samples: what the renderer draws there.</summary>
    private static float RhoAt(RigPlan p, RigStroke s, float t)
    {
        var f = t * (s.Count - 1);
        var k = Math.Clamp((int)MathF.Floor(f), 0, s.Count - 2);
        var a = f - k;
        var p0 = At(p, s, k);
        var p1 = At(p, s, k + 1);
        return Rho((p0.X + (p1.X - p0.X) * a, p0.Y + (p1.Y - p0.Y) * a, p0.Z + (p1.Z - p0.Z) * a));
    }

    /// <summary>
    /// T73's first half: WITH NO EDGE, EVERY PLAYER WEAPON RIG IS TODAY'S (T34's method, AttackRigGoldenTests.Hash, and
    /// beyond it). The call that names <c>edge: null</c> and the call that names nothing hash equal, carry no edge
    /// places, no edge size and no edge span, and keep the sentence, the structure key and the notice. HOW IT FAILS: a
    /// non-null default (an <c>edge ??= ...</c> in For, the only way C# lets a record parameter default to something)
    /// gives the ornament places, so EdgeT is no longer empty - red here and, through AnchorT and AnchorStroke, red in
    /// T34's own table.
    /// </summary>
    [Fact]
    public void WithNoEdgeEveryWeaponRigIsTodays()
    {
        foreach (var c in WeaponCases())
        {
            var named = WithEdge(c, null);
            Assert.Equal(AttackRigGoldenTests.Hash(c.Plan), AttackRigGoldenTests.Hash(named));
            foreach (var p in new[] { c.Plan, named })
            {
                Assert.False(p.Ornament.OnEdge, $"{c.Key}: an edge-less rig carries {p.Ornament.EdgeT.Length} edge places");
                Assert.Empty(p.Ornament.EdgeT);
                Assert.Equal(0f, p.Ornament.Size);
                Assert.Equal(0f, p.Ornament.EdgeFrom);
                Assert.Equal(0f, p.Ornament.EdgeTo);
                Assert.Equal(1f, p.Ornament.AnchorT);
            }
            Assert.Equal(c.Plan.Sentence, named.Sentence);
            Assert.Equal(c.Plan.StructureKey, named.StructureKey);
            Assert.Equal(c.Plan.Notice, named.Notice);
            Assert.DoesNotContain(" on ", c.Plan.Sentence.Split("| orn ")[^1]);
        }
    }

    /// <summary>
    /// THE NEW PLAN FIELDS AT THEIR DEFAULTS ON EVERY ENEMY RIG (review 2, N26). T34's hash was written before the held
    /// edge and reads only today's ornament fields (AttackRigGoldenTests.Hash), so a regression that gave an enemy rig
    /// edge places, an edge span or a glyph size - or a cutting part it never declared - would pass T34 untouched and
    /// reach WE6's renderer, which draws one copy per <c>EdgeT</c> place at <c>Size</c>. This case reads those fields
    /// directly for all 27 enemy keys with no edge: no places, a zero span, a zero size, and the cutting part only where
    /// a shared construction marks one. Exactly two enemy keys do - humanoid_swing (the Blade construction, "blank")
    /// and humanoid_thrust (the Lance construction, "point") - because the humanoid rows ARE the shared constructions
    /// the player's rigs are built from (the humanoid category ships no enemy today); every creature row and
    /// humanoid_overhead marks none. Pinning both sides means a construction that started marking a cut on a creature
    /// row, or a humanoid row that lost its mark, is red here rather than discovered when an edge first meets it.
    /// HOW IT FAILS: an edge defaulted inside the builder, past For's player-weapon gate (the gate strips a default
    /// set in For, so WithNoEdgeEveryWeaponRigIsTodays is the case that sees that one), gives every enemy rig places
    /// and a size (red on EdgeT); <c>Cuts</c> moved out of the Blade construction into the sword rows drops
    /// humanoid_swing's mark (red on the pinned table).
    /// </summary>
    [Fact]
    public void EveryEnemyRigCarriesTheEdgeFieldsAtTheirDefaults()
    {
        var marked = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["humanoid_swing"] = "blank",
            ["humanoid_thrust"] = "point",
        };
        var cases = EnemyCases();
        Assert.Equal(27, cases.Count);
        var seenMarked = 0;
        foreach (var c in cases)
        {
            var o = c.Plan.Ornament;
            Assert.False(o.OnEdge, $"{c.Key}: an edge-less enemy rig carries {o.EdgeT.Length} edge places");
            Assert.Empty(o.EdgeT);
            Assert.Equal(0f, o.EdgeFrom);
            Assert.Equal(0f, o.EdgeTo);
            Assert.Equal(0f, o.Size);
            if (marked.TryGetValue(c.Key, out var part))
            {
                seenMarked++;
                Assert.True(c.Plan.CutStroke >= 0 && c.Plan.CutStroke < c.Plan.Strokes.Length,
                            $"{c.Key}: its shared construction marks no cutting stroke (CutStroke {c.Plan.CutStroke})");
                Assert.Equal(part, c.Plan.CutPart);
            }
            else
            {
                Assert.True(c.Plan.CutStroke == -1,
                            $"{c.Key}: a row with no shared construction marks cutting stroke {c.Plan.CutStroke} " +
                            $"('{c.Plan.CutPart}')");
                Assert.Equal("", c.Plan.CutPart);
            }
        }
        Assert.Equal(marked.Count, seenMarked);
    }

    /// <summary>
    /// T73's second half: WITH AN EDGE, EVERY ORNAMENT LIES INSIDE THE MAPPED SPAN, SPREAD EVENLY BY RADIAL DISTANCE FROM
    /// THE GRIP, on the part that cuts, sized by the length - and NOTHING ELSE MOVES. Read back independently of the
    /// placement code: each place is turned into the point the renderer would draw (TryLocal at u = 1, linear between
    /// samples), its distance from the grip measured, and held to the span [EdgeFrom, EdgeTo] times the item's tip
    /// (the farthest reach of the cutting part and the primary stroke) clipped to the part's own radial range, at the
    /// even radial steps lo + (hi - lo)(i + 0.5)/n. HOW IT FAILS: the span mapped by FRACTION OF THE STROKE instead
    /// of radial distance (places = the fractions themselves, or the stroke parameter solved linearly) puts the axe's
    /// glyphs off its bit's span and every blade's off the even radial steps, because the blade starts 0.10 off the
    /// grip and the bit is an arc; a size from the tier instead of the length, or an edge that thinned the count,
    /// re-ordered a stroke or reached the structure key, is red on its own line.
    /// </summary>
    [Fact]
    public void WithAnEdgeEveryOrnamentLiesInsideTheMappedSpan()
    {
        var checkedPlaces = 0;
        foreach (var (cls, edge) in FixtureEdges.Concat(ComposedSwordEdges()))
            foreach (var bonus in new[] { 0, 1, 2 })
            {
                var c = BuildWeapon(cls, "edge_probe");
                var bare = WithEdge(c, null, bonus);
                var plan = WithEdge(c, edge, bonus);
                var what = $"{cls} edge {edge.Length}/{edge.EdgeFrom}-{edge.EdgeTo} bonus {bonus}";
                _out.WriteLine($"{what}: {plan.Sentence}");

                // Nothing but the ornament's places and size moves: the limb, the bands, the amplitudes, the key, and
                // the ornament's word, count and rate are the edge-less plan's (D18: grade speaks through the count).
                Assert.Equal(bare.Samples, plan.Samples);
                Assert.Equal(bare.Strokes, plan.Strokes);
                Assert.Equal(bare.Bands, plan.Bands);
                Assert.Equal(bare.StructureKey, plan.StructureKey);
                Assert.Equal((bare.LateralK, bare.VerticalK, bare.StrokeWidthK), (plan.LateralK, plan.VerticalK, plan.StrokeWidthK));
                Assert.Equal((bare.Ornament.Word, bare.Ornament.Count, bare.Ornament.Rate),
                             (plan.Ornament.Word, plan.Ornament.Count, plan.Ornament.Rate));
                Assert.True(plan.Ornament.Any, $"{what}: the class sheds nothing, so this fixture tests nothing");
                Assert.Null(plan.Notice);

                // On the part that cuts, named by the row (D146), with one place per ornament.
                Assert.True(plan.CutStroke >= 0, $"{what}: the row declares no cutting part");
                Assert.Equal(plan.CutStroke, plan.Ornament.AnchorStroke);
                var orn = plan.Ornament;
                Assert.True(orn.OnEdge, $"{what}: the edge was dropped: {plan.Notice}");
                Assert.Equal(orn.Count, orn.EdgeT.Length);
                Assert.Equal((edge.EdgeFrom, edge.EdgeTo), (orn.EdgeFrom, orn.EdgeTo));
                Assert.Equal(orn.EdgeT[^1], orn.AnchorT);

                // Sized by the length, and by nothing else (the bonus and the tier never enter).
                Assert.Equal(edge.Length * AttackRig.EdgeOrnamentHalfPerLength, orn.Size, 6);

                // The span, mapped by radial distance onto the item and clipped to the part.
                var s = plan.Strokes[orn.AnchorStroke];
                var tip = 0f;
                var rmin = float.MaxValue;
                var rmax = 0f;
                for (var k = 0; k < s.Count; k++)
                {
                    var r = Rho(At(plan, s, k));
                    rmin = Math.Min(rmin, r);
                    rmax = Math.Max(rmax, r);
                }
                tip = rmax;
                foreach (var ps in plan.Strokes.Where(x => x.Primary))
                    for (var k = 0; k < ps.Count; k++) tip = Math.Max(tip, Rho(At(plan, ps, k)));
                var lo = Math.Max(edge.EdgeFrom * tip, rmin);
                var hi = Math.Min(edge.EdgeTo * tip, rmax);
                Assert.True(hi - lo >= AttackRig.MinEdgeSpan, $"{what}: the fixture maps onto no span ({lo}-{hi})");

                for (var i = 0; i < orn.Count; i++)
                {
                    var t = orn.EdgeT[i];
                    Assert.InRange(t, 0f, 1f);
                    var rho = RhoAt(plan, s, t);
                    Assert.True(rho >= edge.EdgeFrom * tip - 1e-4f && rho <= edge.EdgeTo * tip + 1e-4f,
                        $"{what}: ornament {i} at t={t} sits at radial {rho}, outside the mapped span " +
                        $"{edge.EdgeFrom * tip}-{edge.EdgeTo * tip}");
                    var want = lo + (hi - lo) * (i + 0.5f) / orn.Count;
                    Assert.True(Math.Abs(rho - want) < 2e-4f,
                        $"{what}: ornament {i} at radial {rho}, the even radial step is {want} (span {lo}-{hi})");
                    checkedPlaces++;
                }
            }
        Assert.True(checkedPlaces >= 60, $"only {checkedPlaces} places were checked");
    }

    /// <summary>
    /// A CURVED CUTTING PART CARRIES ITS GLYPHS ON BOTH SIDES OF THE SWING LINE, and a straight one runs them grip to tip.
    /// An axe's bit, a mace's head, a hammer's face and a staff's focus each cross one radius from the grip twice, and
    /// the places alternate between the crossings, so a graded axe sheds from both horns rather than piling four glyphs
    /// on the one its samples reach first (the first examination picture of this placement showed that pile). A blade
    /// crosses each radius once: its places climb strictly outward. HOW IT FAILS: every place taken at the first
    /// crossing (the pick ignored) leaves every glyph on one side, red; places that do not climb on a blade, red.
    /// </summary>
    [Fact]
    public void ACurvedCuttingPartCarriesItsGlyphsOnBothSides()
    {
        foreach (var (cls, edge) in FixtureEdges.Where(f => f.Class is "axe" or "mace" or "hammer_2h" or "staff"))
        {
            var plan = WithEdge(BuildWeapon(cls, "edge_probe"), edge, bonus: 2);
            var s = plan.Strokes[plan.Ornament.AnchorStroke];
            // The lateral side of each glyph relative to the part's own centre line (the hammer's face is seated off
            // the swing line by its offZ, so "both sides" is about the part, not about z = 0).
            var mid = 0f;
            for (var k = 0; k < s.Count; k++) mid += At(plan, s, k).Z / s.Count;
            var sides = plan.Ornament.EdgeT.Select(t =>
            {
                var f = t * (s.Count - 1);
                var k = Math.Clamp((int)MathF.Floor(f), 0, s.Count - 2);
                var a = f - k;
                return MathF.Sign(At(plan, s, k).Z + (At(plan, s, k + 1).Z - At(plan, s, k).Z) * a - mid);
            }).ToList();
            Assert.True(sides.Contains(1) && sides.Contains(-1),
                $"{cls}: every glyph sits on one side of the part ({string.Join(",", sides)}) - {plan.Sentence}");
        }
        foreach (var cls in new[] { "sword_1h", "sword_2h", "spear" })
        {
            var edge = FixtureEdges.First(f => f.Class == cls).Edge;
            var plan = WithEdge(BuildWeapon(cls, "edge_probe"), edge, bonus: 2);
            var t = plan.Ornament.EdgeT;
            for (var i = 1; i < t.Length; i++)
                Assert.True(t[i] > t[i - 1], $"{cls}: the places along a straight part do not climb: {string.Join(",", t)}");
        }
    }

    /// <summary>
    /// A LONGER ITEM SHEDS LARGER GLYPHS, AND THE SAME ITEM THE SAME ONES (D62 as amended). The size is the length
    /// times one shared constant, so a knife's glyphs are smaller than a greatsword's on the same rig, and two equal
    /// edges give byte-equal plans. HOW IT FAILS: a size read from anything but the length (the tier, the class's carrier,
    /// the count) breaks the proportion; a place that depended on anything but the edge and the rig breaks the equality.
    /// </summary>
    [Fact]
    public void EdgeOrnamentsSizeWithTheItemLengthAndAreDeterministic()
    {
        var c = BuildWeapon("sword_1h", "edge_probe");
        var shortItem = WithEdge(c, new HeldEdge(0.40f, 0.08f, 1.0f));
        var longItem = WithEdge(c, new HeldEdge(1.40f, 0.08f, 1.0f));
        Assert.Equal(1.40f / 0.40f, longItem.Ornament.Size / shortItem.Ornament.Size, 4);
        Assert.Equal(shortItem.Ornament.EdgeT, longItem.Ornament.EdgeT);

        var again = WithEdge(BuildWeapon("sword_1h", "edge_probe"), new HeldEdge(1.40f, 0.08f, 1.0f));
        Assert.Equal(longItem.Ornament.EdgeT, again.Ornament.EdgeT);
        Assert.Equal(longItem.Ornament.Size, again.Ornament.Size);
        Assert.Equal(longItem.Sentence, again.Sentence);
    }

    /// <summary>
    /// AN EDGE NEVER REACHES AN ENEMY RIG (T34's contract, held against a caller's mistake). Every one of the 27 enemy
    /// keys handed an edge hashes equal to its edge-less self, carries no edge places, and says once what it dropped.
    /// HOW IT FAILS: the player-weapon gate in For removed, and the enemy blades (humanoid_swing, humanoid_thrust) shed
    /// along the edge, red on the hash.
    /// </summary>
    [Fact]
    public void AnEdgeNeverReachesAnEnemyRig()
    {
        var edge = new HeldEdge(0.95f, 0.08f, 1.0f);
        var n = 0;
        foreach (var category in AttackProfileGenerator.Categories)
            foreach (var a in AttackProfileGenerator.Generate(Probe(category, "seed_probe")))
            {
                // BuildEnemy's own derivation, with the edge the only difference.
                var c = BuildEnemy(category, a, "seed_probe");
                var row = Env.Rows.Resolve(a.Tags);
                var handed = AttackRig.For(c.Id, c.Carrier, c.Force, row, Env.Rows.ShapeFor(row.Shape), edge);
                Assert.Equal(AttackRigGoldenTests.Hash(c.Plan), AttackRigGoldenTests.Hash(handed));
                Assert.False(handed.Ornament.OnEdge, $"{c.Key} shed along a held edge");
                Assert.Equal(c.Plan.Sentence, handed.Sentence);
                Assert.NotNull(handed.Notice);
                Assert.Contains("only a player weapon rig takes one", handed.Notice);
                n++;
            }
        Assert.Equal(27, n);
    }

    /// <summary>
    /// IMPOSSIBLE EDGE NUMBERS ARE A MARKED FAILURE, the posture For already takes for a degenerate force profile: a NaN,
    /// a non-positive length, an inverted or empty span and a span outside the model each draw the magenta miss and say
    /// which. HOW IT FAILS: a clamp in place of the check would place the glyphs somewhere plausible - the defect class
    /// this file exists to refuse - and leave IsMiss false.
    /// </summary>
    [Fact]
    public void AnImpossibleEdgeIsAMarkedFailure()
    {
        var c = BuildWeapon("sword_1h", "edge_probe");
        var bad = new (HeldEdge Edge, string Says)[]
        {
            (new HeldEdge(float.NaN, 0.08f, 1.0f), "not finite"),
            (new HeldEdge(0.95f, float.PositiveInfinity, 1.0f), "not finite"),
            (new HeldEdge(0f, 0.08f, 1.0f), "length is not positive"),
            (new HeldEdge(-1f, 0.08f, 1.0f), "length is not positive"),
            (new HeldEdge(0.95f, 0.60f, 0.40f), "empty or inverted"),
            (new HeldEdge(0.95f, 0.50f, 0.50f), "empty or inverted"),
            (new HeldEdge(0.95f, -0.20f, 1.0f), "leaves the model"),
            (new HeldEdge(0.95f, 0.08f, 1.20f), "leaves the model"),
        };
        foreach (var (edge, says) in bad)
        {
            var plan = WithEdge(c, edge);
            Assert.True(plan.IsMiss, $"edge {edge} drew as {plan.Sentence}");
            Assert.True(plan.IgnoreColourOverride);
            Assert.Contains(says, plan.MissReason);
            Assert.Contains(says, AttackRig.EdgeProblem(edge));
        }
        // HeldGrammar rounds its fractions to 1e-4, so the tip may print a hair over 1: still the tip, never a miss.
        Assert.False(WithEdge(c, new HeldEdge(0.95f, 0.08f, 1.0001f)).IsMiss);
        Assert.Null(AttackRig.EdgeProblem(new HeldEdge(0.95f, 0.0f, 1.0f)));
    }

    /// <summary>
    /// AN EDGE THE CUTTING PART CANNOT CARRY KEEPS TODAY'S ANCHOR, LOUDLY. A span that misses the part (a sword edge over
    /// the first 5% of the item, where the rig's blade has not begun) and a part that sits on one radius from the grip
    /// (the bow's limbs: an arc about the hand) leave nothing to spread over; spreading "evenly" over nothing would stack
    /// every glyph on one point, which is the defect the edge was made to fix. So the plan is the edge-less plan to the
    /// bit and carries a notice naming the part and both spans. HOW IT FAILS: the MinEdgeSpan gate removed, and the
    /// sword's glyphs collapse onto the blade's root (a populated EdgeT), red; the notice dropped, red.
    /// </summary>
    [Fact]
    public void AnEdgeTheCuttingPartCannotCarryKeepsTodaysAnchorLoudly()
    {
        foreach (var (cls, edge, part) in new[]
                 {
                     ("sword_1h", new HeldEdge(0.95f, 0.0f, 0.05f), "blank"),
                     ("bow", new HeldEdge(1.20f, 0.10f, 0.90f), "limbs"),
                 })
        {
            var c = BuildWeapon(cls, "edge_probe");
            var plan = WithEdge(c, edge);
            Assert.True(c.Plan.Ornament.Any, $"{cls} sheds nothing, so this case tests nothing");
            Assert.False(plan.Ornament.OnEdge, $"{cls}: {plan.Sentence}");
            Assert.Equal(AttackRigGoldenTests.Hash(c.Plan), AttackRigGoldenTests.Hash(plan));
            Assert.NotNull(plan.Notice);
            Assert.Contains($"cutting part '{part}'", plan.Notice);
            Assert.Contains("keeps its single anchor", plan.Notice);
        }

        // A row that sheds nothing stays bare with an edge, as it does at any grade (D18): a held item cannot invent
        // an ornament family either.
        var dagger = WithEdge(BuildWeapon("dagger", "edge_probe"), new HeldEdge(0.40f, 0.30f, 1.0f), bonus: 2);
        Assert.False(dagger.Ornament.Any);
        Assert.Empty(dagger.Ornament.EdgeT);
        Assert.Null(dagger.Notice);
    }

    // ---- the swing's parts are the held item's parts (people spec 5.14.3; T77's RigConstructionsHaveStations) ------

    /// <summary>The words a chassis publishes for a construction to name: its stations, its slots, its special anchors
    /// (with and without their kind prefix, <c>point.nock.U</c> and <c>nock.U</c>) and its root anchor.</summary>
    private static HashSet<string> ChassisWords(ChassisRow ch)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        words.UnionWith(ch.Stations);
        words.UnionWith(ch.Slots);
        foreach (var a in ch.Special.Append(ch.Root.Anchor))
        {
            words.Add(a);
            var dot = a.IndexOf('.');
            if (dot > 0) words.Add(a[(dot + 1)..]);
        }
        return words;
    }

    /// <summary>
    /// The construction lint for one weapon class's row against its chassis (null: the class has no held item, which
    /// only bare hands may be): every construction the row calls has a table row and each of its requirements names a
    /// word the chassis publishes; the part that cuts names a word the chassis publishes; a class with a held item
    /// declares the part that cuts (D146); a class with no held item draws no construction that names a part.
    /// </summary>
    private static List<string> ConstructionProblems(string cls, RigPlan plan, ChassisRow? chassis)
    {
        var problems = new List<string>();
        if (chassis is null)
        {
            foreach (var name in plan.Constructions)
                if (AttackRig.ConstructionParts.TryGetValue(name, out var req) && req.Count > 0)
                    problems.Add($"{cls}: has no chassis, yet its swing draws the construction {name}");
            if (plan.CutPart.Length > 0)
                problems.Add($"{cls}: has no chassis, yet its swing names the cutting part '{plan.CutPart}'");
            return problems;
        }
        var words = ChassisWords(chassis);
        foreach (var name in plan.Constructions)
        {
            if (!AttackRig.ConstructionParts.TryGetValue(name, out var req))
            {
                problems.Add($"{cls}: construction {name} has no AttackRig.ConstructionParts row");
                continue;
            }
            foreach (var anyOf in req)
                if (!anyOf.Any(words.Contains))
                    problems.Add($"{cls}: construction {name} draws '{string.Join("|", anyOf)}', and chassis " +
                                 $"'{chassis.Id}' publishes no such station, slot or anchor");
        }
        if (plan.CutPart.Length == 0)
            problems.Add($"{cls}: the swing declares no cutting part, so a held edge has nothing to shed from (D146)");
        else if (!words.Contains(plan.CutPart))
            problems.Add($"{cls}: the swing cuts with '{plan.CutPart}', and chassis '{chassis.Id}' has no such part");
        return problems;
    }

    /// <summary>
    /// THE TABLE AND THE ROWS AGREE, BOTH DIRECTIONS (runs in every sandbox; the chassis half is
    /// <see cref="RigConstructionsHaveStations"/>'s). Every construction any of the 37 rows calls has a table row (the
    /// builder throws otherwise, which this would surface as a crash naming the row), and every table row is called by
    /// some row, so the table cannot describe a construction nothing draws. And the lint can fail: the sword's row
    /// against a bladed chassis with no <c>guard</c> slot, and against one whose blade slot is renamed, is red twice;
    /// a class handed no chassis while drawing a blade is red. HOW IT FAILS: a construction renamed in the rows only
    /// (an orphan table row), or ConstructionProblems reduced to "no problems", is red here.
    /// </summary>
    [Fact]
    public void EveryConstructionHasATableRowAndTheLintCanFail()
    {
        var plans = EnemyCases().Concat(WeaponCases()).Select(c => c.Plan).ToList();
        var used = plans.SelectMany(p => p.Constructions).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(AttackRig.ConstructionParts.Keys.OrderBy(k => k, StringComparer.Ordinal),
                     used.OrderBy(k => k, StringComparer.Ordinal));

        var sword = BuildWeapon("sword_1h", "lint_probe").Plan;
        Assert.Equal(new[] { "Blade", "Guard" }, sword.Constructions);
        Assert.Equal("blank", sword.CutPart);
        var weapons = WeaponModelsCatalog.Load(Env.Root).Config!;
        var bladed = weapons.Chassis["bladed"];
        Assert.Empty(ConstructionProblems("sword_1h", sword, bladed));

        var noGuard = bladed with { Slots = bladed.Slots.Where(s => s != "guard").ToList(), Stations = bladed.Stations.Where(s => s != "guard").ToList() };
        Assert.Single(ConstructionProblems("sword_1h", sword, noGuard), p => p.Contains("construction Guard"));

        var renamed = bladed with { Slots = bladed.Slots.Select(s => s == "blank" ? "blade" : s).ToList() };
        var two = ConstructionProblems("sword_1h", sword, renamed);
        Assert.Equal(2, two.Count);
        Assert.Contains(two, p => p.Contains("construction Blade"));
        Assert.Contains(two, p => p.Contains("cuts with 'blank'"));

        Assert.NotEmpty(ConstructionProblems("sword_1h", sword, null));
        Assert.Empty(ConstructionProblems("unarmed", BuildWeapon("unarmed", "lint_probe").Plan, null));
    }

    /// <summary>
    /// RigConstructionsHaveStations (people spec 5.14.3; T77's case, moved here by review 2 because this suite links
    /// AttackRig.cs). Every <c>weapon:&lt;class&gt;</c> row's named constructions and its cutting part are words its
    /// class's chassis publishes, for every class the swing table answers - so the effect and the solid object cannot
    /// drift apart. Held=Gate: it needs every class's chassis row, which the five chassis tasks (WE3a-WE3e) author in
    /// parallel; MB runs it. Until then only sword_1h has a class row, and every other class is red by design.
    /// </summary>
    [Fact]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void RigConstructionsHaveStations()
    {
        var weapons = WeaponModelsCatalog.Load(Env.Root).Config;
        Assert.True(weapons is { GrammarAvailable: true }, weapons?.GrammarWarning ?? "weapon-models.json did not load");
        var problems = new List<string>();
        foreach (var c in WeaponCases())
        {
            var cls = c.Key[PlayerStrikes.WeaponKeyPrefix.Length..];
            var row = weapons!.Parts!.ClassOf(cls);
            if (row is null)
            {
                // Bare hands are the one class with no held item; every other class must have a class row, and one
                // line says so rather than one per construction the swing draws.
                if (cls == WeaponClass.Unarmed) problems.AddRange(ConstructionProblems(cls, c.Plan, null));
                else problems.Add($"{cls}: no weapon-parts-*.json class row, so its swing has no held item to agree with");
                continue;
            }
            if (!weapons.Chassis.TryGetValue(row.Chassis, out var chassis))
            {
                problems.Add($"{cls}: class row names chassis '{row.Chassis}', which weapon-models.json does not have");
                continue;
            }
            problems.AddRange(ConstructionProblems(cls, c.Plan, chassis));
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// The spec 6.4 classification, over what PrimaryRoot measured. FIELD is decided by the mount
    /// first: a rim has no root, and PrimaryRoot answers NaN there precisely so this order matters.
    /// </summary>
    private static string RootClass(RigPlan plan, string what)
    {
        var primaries = plan.Strokes.Where(s => s.Primary).ToArray();
        Assert.True(primaries.Length == 1, $"{what} has {primaries.Length} primary strokes");
        if (primaries[0].Mount == RigMount.Field) return "FIELD";

        var (xMin, zero) = plan.PrimaryRoot();
        Assert.False(float.IsNaN(xMin), $"{what}: a non-FIELD primary reported no root");
        if (xMin <= 0.02f && zero) return "ROOTED";
        return xMin <= 0.4f ? "NEAR" : "FRONT";
    }

    /// <summary>The marked failure for a claimed weapon word nothing authors.</summary>
    private static RigPlan MissPlan()
    {
        var carrier = PlayerCarrier(WeaponClass.Unarmed);   // a claimed-unresolved word swings the whole unarmed row (D5)
        var id = new StrikeIdentity(
            Key: AttackRig.WeaponKey("cutlass"), Family: "player", IdentitySalt: "socket_probe",
            BodyRadius: 0.35, VisualSize: 1.0, Tier: 1, Weight: 2, DamageMult: 1.0,
            ShippedWindupMs: 300, ActiveMs: 200, RecoveryMs: 240, Claimed: true);
        var row = Env.Rows.Resolve(new[] { "physical" });
        return AttackRig.For(id, carrier, ForceProfile.From(id, carrier, AttackRig.Tuning),
                             row, Env.Rows.ShapeFor(row.Shape));
    }

    private static string Names(BodySocket[] prefs)
        => prefs.Length == 0 ? "(nothing)" : "[" + string.Join(", ", prefs.Select(BodySockets.Name)) + "]";

    // ---- shared machinery ------------------------------------------------------------------------------

    /// <summary>Build any of the 37 rows on the carrier its own source would compile.</summary>
    private static Case BuildKey(string key, string salt)
    {
        if (key.StartsWith("weapon:", StringComparison.Ordinal))
            return BuildWeapon(key["weapon:".Length..], salt);

        foreach (var category in AttackProfileGenerator.Categories)
            foreach (var a in AttackProfileGenerator.Generate(Probe(category, salt)))
                if (a.AttackId == key)
                    return BuildEnemy(category, a, salt);

        throw new InvalidOperationException(
            $"'{key}' is authored in AttackRig.Gestures but nothing in the shipped tables produces "
            + "it. EveryShippedAttackKeyHasAGestureAndEveryGestureHasAKey is the test that names it.");
    }

    /// <summary>
    /// A total description of a derived limb, for comparing two derivations.
    ///
    /// Every field of every stroke and every sample, because the claim being tested is byte
    /// identity: a fingerprint that summarised would pass on the day a field it dropped started
    /// wandering. The structure key is deliberately NOT the fingerprint - it is designed to be
    /// invariant under the seed, which is the opposite of what this is for.
    /// </summary>
    private static string Fingerprint(RigPlan p)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(p.Key).Append('|').Append(p.Family).Append('|').Append(p.StructureKey)
          .Append("|miss=").Append(p.IsMiss).Append(" none=").Append(p.IsNone)
          .Append(" seg=").Append(p.Segments).Append(" gap=").Append(F(p.Gap))
          .Append(" lat=").Append(F(p.LateralK)).Append(" ver=").Append(F(p.VerticalK))
          .Append(" wid=").Append(F(p.StrokeWidthK))
          .Append(" orn=").Append(p.Ornament.Word).Append('x').Append(p.Ornament.Count)
          .Append('@').Append(p.Ornament.AnchorStroke).Append('/').Append(F(p.Ornament.Rate));

        foreach (var s in p.Strokes.Concat(p.Bands))
            sb.Append("\n  ").Append(s.Mount).Append('/').Append(s.Kind)
              .Append(" [").Append(s.First).Append('+').Append(s.Count).Append(']')
              .Append(" w=").Append(F(s.Width)).Append(" t=").Append(F(s.Taper))
              .Append(" pri=").Append(s.Primary)
              .Append(" off=").Append(F(s.OffX)).Append(',').Append(F(s.OffY)).Append(',').Append(F(s.OffZ))
              .Append(" lag=").Append(F(s.LagBase)).Append('/').Append(F(s.LagSpan))
              .Append(" bear=").Append(F(s.BearingDeg)).Append(" app=").Append(F(s.Appear))
              .Append(" drive=").Append(s.Drive.Func).Append('>').Append(s.Drive.Channel)
              .Append('(').Append(F(s.Drive.P0)).Append(',').Append(F(s.Drive.P1)).Append(',').Append(F(s.Drive.P2)).Append(')')
              .Append(" pr=").Append(F(s.PointRadius)).Append(" heat=").Append(F(s.Heat));

        sb.Append("\n  samples");
        foreach (var v in p.Samples) sb.Append(' ').Append(F(v));
        return sb.ToString();
    }

    /// <summary>Round-trippable, culture-invariant, and identical for +0 and -0 - which a raw float
    /// format is not, and which would make an otherwise identical plan compare different.</summary>
    private static string F(float v) => (v == 0f ? 0f : v).ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static void AssertEveryValueFinite(RigPlan p, string what)
    {
        for (var i = 0; i < p.Samples.Length; i++)
            Assert.True(float.IsFinite(p.Samples[i]),
                $"{what}: sample {i} is {p.Samples[i]} - a non-finite vertex presents as a hole or a "
                + "spike somewhere else entirely, never here");

        Assert.True(float.IsFinite(p.LateralK) && float.IsFinite(p.VerticalK)
                    && float.IsFinite(p.StrokeWidthK) && float.IsFinite(p.Gap),
            what + ": a non-finite amplitude or width on the plan itself");

        foreach (var s in p.Strokes.Concat(p.Bands))
        {
            Assert.True(float.IsFinite(s.Width) && float.IsFinite(s.Taper), what + ": stroke width/taper");
            Assert.True(float.IsFinite(s.OffX) && float.IsFinite(s.OffY) && float.IsFinite(s.OffZ),
                what + ": stroke offset");
            Assert.True(float.IsFinite(s.LagBase) && float.IsFinite(s.LagSpan), what + ": stroke lag");
            Assert.True(float.IsFinite(s.BearingDeg) && float.IsFinite(s.Appear), what + ": bearing/appear");
            Assert.True(float.IsFinite(s.PointRadius) && float.IsFinite(s.Heat), what + ": radius/heat");
            Assert.True(s.First >= 0 && s.Count > 0 && (s.First + s.Count) * 4 <= p.Samples.Length,
                $"{what}: a stroke's sample span [{s.First}+{s.Count}] runs outside the flat array");
        }
    }

    private void Report(string what, int rows, SortedDictionary<string, List<string>> byStructure)
    {
        _out.WriteLine($"{what}: {byStructure.Count} distinct structures over {rows} rows");
        foreach (var (structure, members) in byStructure)
            _out.WriteLine($"  [{string.Join(", ", members)}] {structure}");
    }

    private static string Collisions(SortedDictionary<string, List<string>> byStructure)
    {
        var shared = byStructure.Values.Where(v => v.Count > 1)
            .Select(v => "{" + string.Join(" = ", v) + "}")
            .ToArray();
        return shared.Length == 0
            ? "No two rows collide, so the shortfall is a missing row rather than a duplicate one."
            : "Rows sharing one figure: " + string.Join(", ", shared);
    }

    // ---- shipped content -------------------------------------------------------------------------------

    private static JsonObject RigFile()
    {
        Assert.True(AttackRig.ConfigLoaded,
            "attack-rigs.json did not load, so the config under test is the built-in fallback and "
            + "every assertion about the shipped file would be vacuous: " + AttackRig.ConfigWarning);
        var path = Path.Combine(Env.Root, "Definitions.JSON", "attack-rigs.json");
        Assert.True(File.Exists(path), path + " does not exist");
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

    /// <summary>A number the file MUST carry. A missing key is a failure rather than a default,
    /// because the whole point of these comparisons is that the file's own text is the source.</summary>
    private static double Num(JsonObject o, string key)
    {
        var ok = o.TryGetPropertyValue(key, out var v) && v is JsonValue jv
                 && jv.TryGetValue<double>(out _);
        Assert.True(ok, $"attack-rigs.json is missing the number '{key}'");
        return ((JsonValue)o[key]!).GetValue<double>();
    }

    private static double Num(JsonObject root, string block, string key)
    {
        var ok = root.TryGetPropertyValue(block, out var b) && b is JsonObject;
        Assert.True(ok, $"attack-rigs.json is missing the '{block}' block");
        return Num((JsonObject)root[block]!, key);
    }

    private sealed record ShippedItem(string ItemId, string Type, string Subtype, List<string> Tags);

    /// <summary>
    /// Every shipped item that DECLARES itself a weapon, by carrying melee or ranged in its metadata
    /// tags. That declaration is the content's own claim gate, so this reads what designers actually
    /// authored rather than how the equipment loader maps slots.
    /// </summary>
    private static List<ShippedItem> ShippedWeapons()
    {
        var dir = Path.Combine(Env.Root, "items.JSON");
        Assert.True(Directory.Exists(dir), "items.JSON not found under " + Env.Root);

        var found = new List<ShippedItem>();
        foreach (var path in Directory.GetFiles(dir, "*.JSON").OrderBy(p => p, StringComparer.Ordinal))
        {
            var data = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            foreach (var (section, node) in data)
            {
                if (section == "metadata" || node is not JsonArray items) continue;
                foreach (var entry in items)
                {
                    if (entry is not JsonObject item) continue;
                    var itemId = Str(item, "itemId");
                    if (itemId.Length == 0) continue;

                    var tags = new List<string>();
                    if (item.TryGetPropertyValue("metadata", out var meta) && meta is JsonObject mo
                        && mo.TryGetPropertyValue("tags", out var tg) && tg is JsonArray tga)
                        foreach (var t in tga)
                            if (t is JsonValue tv && tv.TryGetValue<string>(out var ts))
                                tags.Add(ts);

                    if (!tags.Contains("melee") && !tags.Contains("ranged")) continue;
                    found.Add(new ShippedItem(itemId, Str(item, "type"), Str(item, "subtype"), tags));
                }
            }
        }
        return found;
    }

    private static string Str(JsonObject o, string key)
        => o.TryGetPropertyValue(key, out var v) && v is JsonValue jv
           && jv.TryGetValue<string>(out var s) ? s : "";
}
