using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Content;
using Game1.Core.Data;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The equipment database exactly as CombatWorld.Build boots it: items-tools-1 and items-smithing-2,
/// then every installed update through UpdateLoader.LoadAll (which is how inferno_blade, void_piercer,
/// frostbite_hammer, blood_reaver and lightning_chain_whip become equippable in play, fact 8).
///
/// Its own loader rather than BootedDatabases because that one is the Python-parity boot (it loads
/// items-testing-tags and no updates); the weapon announcement is about what the GAME can equip, so
/// it is checked against the database the game builds.
/// </summary>
internal static class GameEquipment
{
    public static readonly Lazy<EquipmentDatabase> Booted = new(() =>
    {
        var root = ContentPaths.TryGetContentRoot()
                   ?? throw new InvalidOperationException("Game-1-modular content root not found");
        var db = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = Path.Combine(root, "items.JSON", f);
            if (File.Exists(p)) db.LoadFromFile(p);
        }
        UpdateLoader.LoadAll(root, db, new SkillDatabase(), new MaterialDatabase(),
                             new RecipeDatabase(), new TitleDatabase());
        return db;
    });

    public static EquipmentItem Item(string id)
        => Booted.Value.CreateEquipmentFromId(id)
           ?? throw new InvalidOperationException($"'{id}' is not in the booted equipment database");

    /// <summary>The visual rows the game resolves looks (and therefore swing eases) through.</summary>
    public static readonly Lazy<VisualRows> Rows = new(() =>
    {
        var root = ContentPaths.TryGetContentRoot()
                   ?? throw new InvalidOperationException("Game-1-modular content root not found");
        var rows = new VisualRows();
        rows.Load(root);
        Assert.True(rows.Loaded, "visual-rows.json did not load from " + root);
        return rows;
    });
}

/// <summary>
/// THE ANNOUNCEMENT AS A TEST (WEAPON_INTEGRATION_SPEC sections 2.1, 2.4 and 6).
///
/// Every number a player can feel about a weapon - reach, arc, the four timings, the click gate, the
/// windup the re-split leaves, the band, and the damage per second that follows - is typed here from
/// the spec's tables and compared with what PlayerStrikes actually compiles. An unannounced re-tune
/// therefore fails here, never silently in play. Where a typed value and the code disagree, the cell is
/// reported, never edited to match.
///
/// Mutations that turn this file red (each was run at W1a): setting the sword_1h Radius to 2.1 in
/// CombatGen.WeaponProfiles fails EveryClassMatchesTheAnnouncedTable(sword_1h) and
/// ANewWeaponOfAnExistingClassNeedsNoCodeAndNoConfig, while DamagePerSecondMatchesTheAnnouncedTable
/// stays green (reach is not damage); writing the bow's gate as "+ SwingOffsetForward" fails
/// TheGateNeverAdmitsAClickTheCarrierCannotLand(bow), EveryClassMatchesTheAnnouncedTable(bow) and
/// ShippedBowsFireNonPiercingArrows; adding "piercing" to the arrow's tags fails
/// ShippedBowsFireNonPiercingArrows for both bows; compiling an arc class at reach + 0.1 fails
/// EveryClassMatchesTheAnnouncedTable for all nine arcs; making Unswapped return the resolved strike
/// fails TheUnswappedStrikeIsTodaysSwing for the three resolved items; making Unswapped drop its
/// carried Claimed/Resolved fails it for steel_sickle and bare hands (rows added at gate-W1A).
/// </summary>
public class PlayerStrikeTests
{
    private const double PlayerHurtboxRadius = 0.4;   // CombatWorld.PlayerHurtboxRadius
    private const long PlayerStrikeWeight = 2;        // CombatWorld.PlayerStrikeWeight

    // ---- the boot definition ----------------------------------------------------------------------

    /// <summary>Bare hands are bit-identical to the definition the game bound at boot: the same cache
    /// key ("unarmed", 1.8, 1.0), therefore the very same object. Fails if the unarmed Radius moves or
    /// the arc gate gains arithmetic.</summary>
    [Fact]
    public void TheUnarmedStrikeIsTheBootDefinition()
    {
        var loader = new CombatDataLoader();
        var strike = PlayerStrikes.ForClass("unarmed", loader);
        Assert.Same(loader.GetWeaponAttack("unarmed", 0, 1.8, 1.0, null), strike.Attack);
        Assert.Equal(1.8, strike.Reach);
        Assert.Equal(1.8, strike.GateReach);
    }

    // ---- section 2.1, per class --------------------------------------------------------------------------

    /// <summary>section 2.1's row for one class, typed. Arc, re-split and band are null for the bow.</summary>
    private sealed record AnnouncedClass(
        string Class, double Radius, double OuterReach, double? SubtendedArc,
        double Windup, double Active, double Recovery, double Cooldown, double Cycle,
        double ClickGateAtH04, double ContactLimitAtH04, double? ResplitWindupAt15, WindupBand? Band);

    private static readonly Dictionary<string, AnnouncedClass> Announced = new[]
    {
        new AnnouncedClass("unarmed",   1.8,  2.60,  34.75, 200, 160, 200, 100,  660,  2.70,  3.00, 191.2, WindupBand.Flick),
        new AnnouncedClass("dagger",    1.8,  2.60,  17.32, 160, 120, 160, 100,  540,  2.70,  3.00, 160.0, WindupBand.Flick),
        new AnnouncedClass("sword_1h",  2.0,  2.80,  39.47, 300, 200, 240, 100,  840,  2.90,  3.20, 278.4, WindupBand.Swing),
        new AnnouncedClass("axe",       2.0,  2.80,  46.74, 400, 240, 360, 100, 1100,  2.90,  3.20, 359.4, WindupBand.Swing),
        new AnnouncedClass("mace",      2.0,  2.80,  35.85, 440, 260, 400, 100, 1200,  2.90,  3.20, 422.2, WindupBand.Swing),
        new AnnouncedClass("staff",     2.2,  3.00,  22.03, 400, 240, 320, 100, 1060,  3.10,  3.40, 400.0, WindupBand.Swing),
        new AnnouncedClass("sword_2h",  2.4,  3.20,  56.77, 500, 300, 400, 100, 1300,  3.30,  3.60, 431.7, WindupBand.Swing),
        new AnnouncedClass("hammer_2h", 2.4,  3.20,  56.77, 600, 360, 500, 100, 1560,  3.30,  3.60, 518.1, WindupBand.Heave),
        new AnnouncedClass("spear",     2.8,  3.60,  11.67, 360, 200, 300, 100,  960,  3.70,  4.00, 360.0, WindupBand.Swing),
        new AnnouncedClass("bow",      10.0, 10.30,   null, 600, 100, 400, 100, 1200, 10.40, 10.70,  null, null),
    }.ToDictionary(a => a.Class);

    public static IEnumerable<object[]> AllClasses()
        => CombatGen.WeaponProfiles.Keys.Select(k => new object[] { k });

    public static IEnumerable<object[]> ArcClasses()
        => CombatGen.WeaponProfiles.Where(kv => kv.Value.Shape == "arc").Select(kv => new object[] { kv.Key });

    /// <summary>The identity exactly as D14 builds it in StartMeleeSwing: the class attack's own
    /// numbers, pre-resplit. Band reads only ShippedWindupMs and Claimed, but every field is filled
    /// truthfully so the profile is the one the renderer would compute.</summary>
    private static StrikeIdentity IdentityFor(PlayerStrike strike) => new(
        Key: PlayerStrikes.RigKey(strike, null, null), Family: "player",
        IdentitySalt: strike.Class, BodyRadius: PlayerHurtboxRadius, VisualSize: 1.0,
        Tier: 1L, Weight: PlayerStrikeWeight,
        DamageMult: strike.Attack.DamageMultiplier,
        ShippedWindupMs: strike.Attack.WindupMs,
        ActiveMs: strike.Attack.ActiveMs,
        RecoveryMs: strike.Attack.RecoveryMs,
        Claimed: strike.Claimed);

    [Theory]
    [MemberData(nameof(AllClasses))]
    public void EveryClassMatchesTheAnnouncedTable(string cls)
    {
        var a = Announced[cls];
        var strike = PlayerStrikes.ForClass(cls, new CombatDataLoader());
        var atk = strike.Attack;

        Assert.Equal(a.Radius, strike.Reach, 9);
        Assert.Equal(a.OuterReach, strike.OuterReach, 9);
        Assert.Equal(a.Windup, atk.WindupMs, 9);
        Assert.Equal(a.Active, atk.ActiveMs, 9);
        Assert.Equal(a.Recovery, atk.RecoveryMs, 9);
        Assert.Equal(a.Cooldown, atk.CooldownMs, 9);
        Assert.Equal(a.Cycle, atk.WindupMs + atk.ActiveMs + atk.RecoveryMs + atk.CooldownMs, 9);
        // The click gate is `dist > GateReach + h + 0.5` (OutOfSwingReach), so at h 0.4 it is GateReach + 0.9.
        Assert.Equal(a.ClickGateAtH04, strike.GateReach + 0.4 + 0.5, 9);
        Assert.Equal(a.ContactLimitAtH04, strike.OuterReach + 0.4, 9);

        if (cls == "bow")
        {
            // The arrow builds no identity in play (D6), so its section 2.1 arc and band cells describe the
            // release stub and are not asserted. What IS asserted is that it is an arrow.
            Assert.NotNull(strike.Projectile);
            Assert.Equal(10.0, strike.Projectile!.MaxRange, 9);
            Assert.Equal(10.30, strike.OuterReach, 9);
            Assert.Equal(9.50, strike.GateReach, 9);
            return;
        }

        Assert.Null(strike.Projectile);
        var spec = SweepCompiler.FromAttack(atk, "player", 0, 0, 0, 0);
        Assert.Equal(a.SubtendedArc!.Value, spec.ArcDegrees, 0.01);
        var swing = SweepCompiler.ResplitForSweep(atk, spec, 1.5, 0.4);
        Assert.Equal(a.ResplitWindupAt15!.Value, swing.WindupMs, 0.1);
        Assert.Equal(a.Band!.Value, ForceProfile.From(IdentityFor(strike), spec).Band);
    }

    // ---- the WEAPON_PROFILES=0 strike -------------------------------------------------------------

    /// <summary>D31: with the flag off every item swings today's swing - the cached bare-hand
    /// definition, its reach and gate, no arrow - while keeping its own claim and its own rig key.
    /// Fails if the flag-off strike keeps any class number, or if the rig key is taken from it.
    ///
    /// The last two rows exist so the claim half can fail too. The three resolved items all carry
    /// Claimed = Resolved = true, which is exactly what ForClass(unarmed) answers on its own, so an
    /// Unswapped that dropped its `with { Claimed, Resolved }` passed them unchanged (gate-W1A,
    /// mutation unswap_drop_with). steel_sickle is claimed but unresolved (Resolved must stay false)
    /// and bare hands claim nothing (Claimed must stay false): drop either half of the `with` and one
    /// of them turns red. The claim is not cosmetic - the strike identity's Claimed decides whether
    /// the rig draws a band at all (WindupBand.Unclaimed).</summary>
    [Theory]
    [InlineData("iron_shortsword", "weapon:sword_1h")]
    [InlineData("frostbite_hammer", "weapon:hammer_2h")]
    [InlineData("pine_shortbow", "weapon:bow")]
    [InlineData("steel_sickle", "weapon:sickle")]
    [InlineData("", "")]   // bare hands
    public void TheUnswappedStrikeIsTodaysSwing(string itemId, string rigKey)
    {
        var loader = new CombatDataLoader();
        var item = itemId.Length == 0 ? null : GameEquipment.Item(itemId);
        var resolved = PlayerStrikes.Resolve(item, loader);
        var flagOff = PlayerStrikes.Unswapped(resolved, loader);

        Assert.Same(loader.GetWeaponAttack("unarmed", 0, 1.8, 1.0, null), flagOff.Attack);
        Assert.Equal(1.8, flagOff.Reach);
        Assert.Equal(1.8, flagOff.GateReach);
        Assert.Null(flagOff.Projectile);
        Assert.Equal(resolved.Claimed, flagOff.Claimed);
        Assert.Equal(resolved.Resolved, flagOff.Resolved);
        Assert.Equal(rigKey, PlayerStrikes.RigKey(resolved, item?.ItemType, item?.Subtype));
    }

    // ---- the bounds the gate relies on ------------------------------------------------------------

    /// <summary>D4: an air click is never gated, so the carrier itself is the bound. Fails if someone
    /// sets staff to 8.</summary>
    [Fact]
    public void NoMeleeCarrierIsLongerThanTheBound()
    {
        var loader = new CombatDataLoader();
        foreach (var (cls, profile) in CombatGen.WeaponProfiles)
        {
            if (profile.Shape != "arc") continue;
            var strike = PlayerStrikes.ForClass(cls, loader);
            Assert.True(strike.OuterReach <= PlayerStrikes.MaxMeleeOuterReach,
                $"{cls}: outer reach {strike.OuterReach} exceeds the air-swing bound {PlayerStrikes.MaxMeleeOuterReach}");
        }
    }

    /// <summary>D4: a click the gate admits can always land, because the gate (plus its 0.5 grace) sits
    /// 0.3 tiles inside the contact limit for every class. Equality holds for all ten. Fails on a wrong
    /// gate formula, for example the bow's "- 0.8" written as "+ 0.8".</summary>
    [Theory]
    [MemberData(nameof(AllClasses))]
    public void TheGateNeverAdmitsAClickTheCarrierCannotLand(string cls)
    {
        var s = PlayerStrikes.ForClass(cls, new CombatDataLoader());
        Assert.True(s.GateReach + 0.5 <= s.OuterReach - 0.3 + 1e-9,
            $"{cls}: gate {s.GateReach} + 0.5 admits clicks beyond what the carrier ({s.OuterReach}) can land");
    }

    // ---- items --------------------------------------------------------------------------------------

    /// <summary>D5: a claimed-but-unresolved item swings the WHOLE unarmed row, reach included. Fails if
    /// item range leaks in (the fishing rods ship range 5-10). The seventh claimed-unresolved item, the
    /// buckler, is offHand-only and pinned by WeaponClassTests.</summary>
    [Theory]
    [InlineData("lightning_chain_whip")]
    [InlineData("steel_sickle")]
    [InlineData("bamboo_fishing_rod")]
    [InlineData("reinforced_fishing_rod")]
    [InlineData("mithril_fishing_rod")]
    [InlineData("worldtree_fishing_rod")]
    public void UnresolvedItemsSwingAsBareHandsAtBareHandReach(string itemId)
    {
        var s = PlayerStrikes.Resolve(GameEquipment.Item(itemId), new CombatDataLoader());
        Assert.Equal("unarmed", s.Class);
        Assert.Equal(1.8, s.Reach);
        Assert.True(s.Claimed, itemId + " claims a weapon word");
        Assert.False(s.Resolved, itemId + " must stay a named gap, not a quiet fist");
    }

    /// <summary>Fact 15: arrows are generated from METADATA tags. Both shipped bows carry `piercing` in
    /// their effectTags, so a strike fed those would pierce. Fails if effectTags are passed.</summary>
    [Theory]
    [InlineData("pine_shortbow")]
    [InlineData("composite_longbow")]
    public void ShippedBowsFireNonPiercingArrows(string itemId)
    {
        var s = PlayerStrikes.Resolve(GameEquipment.Item(itemId), new CombatDataLoader());
        Assert.NotNull(s.Projectile);
        var p = s.Projectile!;
        Assert.Equal(10.0, p.MaxRange, 9);
        Assert.Equal(12.0, p.Speed, 9);
        Assert.Equal(0.3, p.HitboxRadius, 9);
        Assert.False(p.Piercing, itemId + "'s arrow pierces: effectTags reached the projectile");
        Assert.Equal(9.5, s.GateReach, 9);
        Assert.Null(s.Notice);
    }

    /// <summary>D11: attack speed is not wired. A synthetic sword with attackSpeed 0.5 still compiles the
    /// profile's 300 ms windup. Fails if speed is threaded into the strike.</summary>
    [Fact]
    public void AttackSpeedIsNotWired()
    {
        var item = new EquipmentItem
        {
            ItemId = "test_slow_sword", Name = "Slow Sword", Tier = 1, Rarity = "common", Slot = "mainHand",
            Subtype = "shortsword", AttackSpeed = 0.5, Tags = new List<string> { "melee" },
        };
        var s = PlayerStrikes.Resolve(item, new CombatDataLoader());
        Assert.Equal("sword_1h", s.Class);
        Assert.Equal(CombatGen.WeaponProfiles["sword_1h"].Windup, s.Attack.WindupMs, 9);
    }

    /// <summary>The loader hands out ONE shared definition per class; resolving and re-splitting must
    /// never shorten it. Fails if Resolve or the re-split mutates the cached instance.</summary>
    [Fact]
    public void ResolveNeverMutatesTheSharedDefinition()
    {
        var loader = new CombatDataLoader();
        var item = GameEquipment.Item("iron_warhammer");
        var profileWindup = CombatGen.WeaponProfiles["hammer_2h"].Windup;
        for (var i = 0; i < 25; i++)
        {
            var s = PlayerStrikes.Resolve(item, loader);
            var spec = SweepCompiler.FromAttack(s.Attack, "player", 0, 0, 0, 0);
            var swing = SweepCompiler.ResplitForSweep(s.Attack, spec, 1.5, 0.4);
            Assert.True(swing.WindupMs < profileWindup);
            Assert.Equal(profileWindup, s.Attack.WindupMs, 9);
        }
        Assert.Equal(profileWindup, PlayerStrikes.Resolve(item, loader).Attack.WindupMs, 9);
    }

    /// <summary>D30: the three-branch rig key moved from StartMeleeSwing. Fails if the rule drifts from
    /// the block it replaced.</summary>
    [Fact]
    public void RigKeyHasThreeBranches()
    {
        var loader = new CombatDataLoader();

        var bare = PlayerStrikes.Resolve(null, loader);
        Assert.Equal("", PlayerStrikes.RigKey(bare, null, null));

        var sword = GameEquipment.Item("iron_shortsword");
        Assert.Equal("weapon:sword_1h",
            PlayerStrikes.RigKey(PlayerStrikes.Resolve(sword, loader), sword.ItemType, sword.Subtype));

        var whip = GameEquipment.Item("lightning_chain_whip");
        Assert.Equal("weapon:whip",
            PlayerStrikes.RigKey(PlayerStrikes.Resolve(whip, loader), whip.ItemType, whip.Subtype));

        // Claimed by a tag, no subtype, an unmapped type: the type is the rejected word.
        var flail = new EquipmentItem
        {
            ItemId = "test_flail", Name = "Flail", Tier = 1, Rarity = "common", Slot = "mainHand",
            ItemType = " Flail ", Subtype = "", Tags = new List<string> { "melee" },
        };
        var fs = PlayerStrikes.Resolve(flail, loader);
        Assert.True(fs.Claimed);
        Assert.False(fs.Resolved);
        Assert.Equal("weapon:flail", PlayerStrikes.RigKey(fs, flail.ItemType, flail.Subtype));
    }

    [Fact]
    public void DamageTagsAreEffectTagsElsePhysical()
    {
        Assert.Equal(new[] { "physical", "slashing", "single" },
                     PlayerStrikes.DamageTags(GameEquipment.Item("iron_shortsword")));
        Assert.Equal(new[] { "physical" }, PlayerStrikes.DamageTags(null));
        Assert.Equal(new[] { "physical" }, PlayerStrikes.DamageTags(GameEquipment.Item("iron_round_shield")));
    }

    /// <summary>Acceptance (a1): a new weapon of an existing class needs no code and no config. A
    /// synthetic shortsword gets the sword_1h numbers and the sword_1h rig key from its words alone.</summary>
    [Fact]
    public void ANewWeaponOfAnExistingClassNeedsNoCodeAndNoConfig()
    {
        var item = new EquipmentItem
        {
            ItemId = "test_new_shortsword", Name = "New Shortsword", Tier = 2, Rarity = "uncommon",
            Slot = "mainHand", Subtype = "shortsword",
            EffectTags = new JsonArray("physical", "slashing", "single"),
        };
        var s = PlayerStrikes.Resolve(item, new CombatDataLoader());
        var a = Announced["sword_1h"];
        Assert.Equal("sword_1h", s.Class);
        Assert.True(s.Claimed && s.Resolved);
        Assert.Equal(a.Radius, s.Reach, 9);
        Assert.Equal(a.OuterReach, s.OuterReach, 9);
        Assert.Equal(a.ClickGateAtH04, s.GateReach + 0.9, 9);
        Assert.Equal(a.Windup, s.Attack.WindupMs, 9);
        Assert.Equal(a.Active, s.Attack.ActiveMs, 9);
        Assert.Equal(a.Recovery, s.Attack.RecoveryMs, 9);
        Assert.Equal("weapon:sword_1h", PlayerStrikes.RigKey(s, item.ItemType, item.Subtype));
    }

    // ---- section 2.4, damage per second ------------------------------------------------------------------

    /// <summary>
    /// section 2.4, typed: per hit (SwingBaseDamage + the mean of GetActualDamage() x the hand multiplier, no
    /// offhand), the after-cycle (W + A + R + CD of the strike's attack) and damage per second after, each
    /// to +/-0.05. Damage per hit is not part of this change; damage per SECOND is, and the ranking it
    /// inverts is announced. Fails if a damage formula, a hand multiplier or a cycle moves without the
    /// announcement moving.
    /// </summary>
    [Theory]
    [InlineData("iron_shortsword",       19.4,  840,  23.0)]
    [InlineData("steel_longsword",       33.7,  840,  40.1)]
    [InlineData("blood_reaver",          93.5,  840, 111.3)]
    [InlineData("inferno_blade",        155.0, 1300, 119.2)]
    [InlineData("copper_dagger",         17.0,  540,  31.5)]
    [InlineData("mithril_dagger",        53.5,  540,  99.1)]
    [InlineData("steel_battleaxe",       35.9, 1100,  32.6)]
    [InlineData("iron_warhammer",        56.2, 1560,  36.0)]
    [InlineData("frostbite_hammer",      90.0, 1560,  57.7)]
    [InlineData("copper_spear",          20.5,  960,  21.3)]
    [InlineData("void_piercer",         101.5,  960, 105.7)]
    [InlineData("fire_crystal_staff",    43.6, 1060,  41.1)]
    [InlineData("pine_shortbow",         21.4, 1200,  17.8)]
    [InlineData("composite_longbow",     35.8, 1200,  29.8)]
    [InlineData("lightning_chain_whip",  50.0,  660,  75.8)]
    [InlineData("steel_sickle",          10.0,  660,  15.2)]
    public void DamagePerSecondMatchesTheAnnouncedTable(string itemId, double perHit, double cycleMs, double dps)
    {
        var item = GameEquipment.Item(itemId);
        var (min, max) = item.GetActualDamage();
        var hand = WeaponTagModifiers.GetDamageMultiplier(item.Tags, hasOffhand: false);
        var actualPerHit = PlayerStrikes.SwingBaseDamage + (min + max) / 2.0 * hand;

        var atk = PlayerStrikes.Resolve(item, new CombatDataLoader()).Attack;
        var actualCycle = atk.WindupMs + atk.ActiveMs + atk.RecoveryMs + atk.CooldownMs;
        var actualDps = actualPerHit / (actualCycle / 1000.0);

        Assert.True(Math.Abs(actualPerHit - perHit) <= 0.05 + 1e-9,
            $"{itemId}: per hit {actualPerHit:F3}, announced {perHit}");
        Assert.True(Math.Abs(actualCycle - cycleMs) <= 0.05 + 1e-9,
            $"{itemId}: cycle {actualCycle:F3} ms, announced {cycleMs}");
        Assert.True(Math.Abs(actualDps - dps) <= 0.05 + 1e-9,
            $"{itemId}: damage per second {actualDps:F3}, announced {dps}");
    }
}
