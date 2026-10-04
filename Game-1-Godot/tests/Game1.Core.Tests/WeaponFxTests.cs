using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Progression;
using Game1.Core.Vfx;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The weapon effects layer, engine-free (WEAPON_INTEGRATION_SPEC 3.2, 3.3, 4.3, and section 6's
/// WeaponFxTests list plus acceptance (a2), (b) and (c)).
///
/// What these hold, and the mutation that turns each red:
/// - weapon-fx.json and WeaponFxConfig.BuiltIn are one table (change a number in either: red), and the
///   file's prose keys are silent (make "why" a notice: red).
/// - The enchantments table covers every weapon-applicable effect type the game loads, both ways (delete
///   a row, or add one for a type nothing loads: red; make CoverageGaps stop reporting either direction:
///   red) - through WeaponFxChecks.CoverageGaps, the same helper acceptance (c) calls on a synthetic config.
/// - A lent element agrees with the proc the REAL orchestrator produces (flip chain_damage.lendsElement to
///   true in weapon-fx.json: LentElementAgreesWithTheObservedProc goes red naming lightning_strike, with
///   no status observed) - through WeaponFxChecks.Disagreements, the same helper acceptance (b) calls.
/// - Outcomes are observed, ordered, and match the orchestrator (make HitOutcome.Between skip refreshed
///   statuses, or reorder heal and knockback: red).
/// - Grade is bounded amplitude (raise a factor so the maxima multiply past 1.5, or drop the ornament
///   cap: red), and rarity is one vocabulary with SkillGrammar's (add a word to the file or to
///   Rarity.Words alone: red).
/// </summary>
public class WeaponFxTests
{
    private static string Root => ContentPaths.TryGetContentRoot()
                                  ?? throw new InvalidOperationException("Game-1-modular content root not found");

    private static string ShippedPath => Path.Combine(Root, "Definitions.JSON", "weapon-fx.json");

    private static JsonObject ShippedJson() => JsonNode.Parse(File.ReadAllText(ShippedPath))!.AsObject();

    /// <summary>
    /// The recipe database exactly as CombatWorld.Build loads it - LoadFromFiles, then UpdateLoader.LoadAll
    /// (fact 44: an update can add enchantments) - filtered to the enchantments whose applicableTo names
    /// weapon. Its own loader rather than BootedDatabases, which is the Python-parity boot and loads no
    /// updates' recipes.
    /// </summary>
    private static readonly Lazy<List<(string Id, JsonObject Effect)>> WeaponEnchantments = new(() =>
    {
        var recipes = new RecipeDatabase();
        recipes.LoadFromFiles(Root);
        UpdateLoader.LoadAll(Root, new EquipmentDatabase(), new SkillDatabase(), new MaterialDatabase(),
                             recipes, new TitleDatabase());
        return recipes.Recipes.Values
            .Where(r => r.IsEnchantment
                        && r.ApplicableTo is JsonArray a
                        && a.OfType<JsonValue>().Any(v => v.TryGetValue<string>(out var s) && s == "weapon"))
            .OrderBy(r => r.OutputId, StringComparer.Ordinal)
            .Select(r => (r.OutputId, (JsonObject)r.Effect.DeepClone()))
            .ToList();
    });

    private static readonly Lazy<HashSet<string>> LoadedEnchantmentIds = new(() =>
    {
        var recipes = new RecipeDatabase();
        recipes.LoadFromFiles(Root);
        UpdateLoader.LoadAll(Root, new EquipmentDatabase(), new SkillDatabase(), new MaterialDatabase(),
                             recipes, new TitleDatabase());
        return recipes.Recipes.Values.Where(r => r.IsEnchantment).Select(r => r.OutputId)
            .ToHashSet(StringComparer.Ordinal);
    });

    private static JsonObject EffectOf(string enchantmentId)
        => (JsonObject)WeaponEnchantments.Value.Single(e => e.Id == enchantmentId).Effect.DeepClone();

    /// <summary>A fresh booted item with the named shipped enchantments applied, in order, through the
    /// real ApplyEnchantment.</summary>
    private static EquipmentItem Enchanted(string itemId, params string[] enchantmentIds)
    {
        var item = GameEquipment.Item(itemId);
        foreach (var id in enchantmentIds)
        {
            var (ok, why) = item.ApplyEnchantment(id, id, EffectOf(id));
            Assert.True(ok, $"{id} on {itemId}: {why}");
        }
        return item;
    }

    private static List<string> LookOf(EquipmentItem item, WeaponFxConfig cfg)
        => WeaponLook.For(PlayerStrikes.DamageTags(item), item.Enchantments, cfg).Look;

    private static string Fmt(ProcOutcome o) => o.Word.Length > 0 ? $"{o.Kind}:{o.Word}" : o.Kind;

    private static void AssertSameConfig(WeaponFxConfig expected, WeaponFxConfig actual)
    {
        static void Dict<TK, TV>(IReadOnlyDictionary<TK, TV> e, IReadOnlyDictionary<TK, TV> a, string what)
            where TK : notnull
        {
            Assert.True(e.Count == a.Count, $"{what}: {e.Count} entries expected, {a.Count} found");
            foreach (var (k, v) in e)
            {
                Assert.True(a.TryGetValue(k, out var av), $"{what}: '{k}' missing");
                Assert.True(Equals(v, av), $"{what}.{k}: expected {v}, found {av}");
            }
        }

        Dict(expected.LendsElement, actual.LendsElement, "enchantments");
        Dict(expected.OverrideLends, actual.OverrideLends, "enchantmentOverrides");
        Dict(expected.Outcomes, actual.Outcomes, "outcomes");
        Assert.Equal(expected.MaxOutcomesPerHit, actual.MaxOutcomesPerHit);
        Assert.Equal(expected.ProcHeadroomLive, actual.ProcHeadroomLive);
        Assert.Equal(expected.ProcHeadroomPerFrame, actual.ProcHeadroomPerFrame);
        Dict(expected.TierScale, actual.TierScale, "grades.tier");
        Dict(expected.Rarity, actual.Rarity, "grades.rarity");
        Dict(expected.Quality, actual.Quality, "grades.quality");
        Assert.Equal(expected.MaxOrnamentBonus, actual.MaxOrnamentBonus);
        Assert.Equal(expected.PlayerArrowTrailMs, actual.PlayerArrowTrailMs);
        Assert.Equal(expected.PlayerArrowDrawHeight, actual.PlayerArrowDrawHeight);
    }

    // ---- the file and the built-in ----------------------------------------------------------------

    [Fact]
    public void BuiltInEqualsTheShippedFile()
    {
        // Parse the file directly as well as through Load: Load answers BuiltIn on ANY failure, so a
        // broken file would make "Load equals BuiltIn" pass for the wrong reason. Parse throws instead.
        var parsed = WeaponFxConfig.Parse(File.ReadAllText(ShippedPath));
        AssertSameConfig(WeaponFxConfig.BuiltIn, parsed);
        Assert.Empty(parsed.Notices);

        var loaded = WeaponFxConfig.Load(Root);
        Assert.NotSame(WeaponFxConfig.BuiltIn, loaded);
        AssertSameConfig(WeaponFxConfig.BuiltIn, loaded);
        Assert.Empty(loaded.Notices);   // the shipped metadata and why keys are silent (D26)

        Assert.Null(WeaponFxConfig.LoadWarning);
        AssertSameConfig(WeaponFxConfig.BuiltIn, WeaponFxConfig.Current);
    }

    [Fact]
    public void ProseKeysAreSilentUnknownKeysAreNot()
    {
        var json = ShippedJson();
        var status = json["outcomes"]!["status"]!.AsObject();
        status["why"] = "prose for the next person, never read";
        status["colour"] = "red";
        json["grades"]!["metadata"] = new JsonObject { ["note"] = "prose at a nested level" };

        var cfg = WeaponFxConfig.Parse(json.ToJsonString());
        var notice = Assert.Single(cfg.Notices);
        Assert.Contains("colour", notice);
        Assert.Equal(WeaponFxConfig.BuiltIn.Outcomes["status"], cfg.Outcomes["status"]);
    }

    [Fact]
    public void ATypeErrorThrowsWithItsPathAndLoadNeverThrows()
    {
        var json = ShippedJson();
        json["outcomes"]!["heal"]!["scale"] = "big";
        var e = Assert.Throws<FormatException>(() => WeaponFxConfig.Parse(json.ToJsonString()));
        Assert.Contains("outcomes.heal.scale", e.Message);

        // A wrong-typed file degrades to BuiltIn (the very instance), it does not throw.
        var dir = Path.Combine(Path.GetTempPath(), "weaponfx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Definitions.JSON"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "Definitions.JSON", "weapon-fx.json"), json.ToJsonString());
            Assert.Same(WeaponFxConfig.BuiltIn, WeaponFxConfig.Load(dir));
            Assert.Same(WeaponFxConfig.BuiltIn, WeaponFxConfig.Load(Path.Combine(dir, "no-such-root")));
            Assert.Same(WeaponFxConfig.BuiltIn, WeaponFxConfig.Load(null));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void BadValuesAreClampedWithANotice()
    {
        var json = ShippedJson();
        json["outcomes"]!["knockback"]!["delayMs"] = -5;
        json["procBudget"]!["live"] = -1;
        var cfg = WeaponFxConfig.Parse(json.ToJsonString());
        Assert.Equal(0, cfg.Outcomes["knockback"].DelayMs);
        Assert.Equal(0, cfg.ProcHeadroomLive);
        Assert.Equal(2, cfg.Notices.Count);
    }

    // ---- coverage and overrides -------------------------------------------------------------------

    [Fact]
    public void EnchantmentRowsCoverWeaponApplicableTypesBothWays()
    {
        var types = WeaponEnchantments.Value.Select(e => J(e.Effect, "type")).ToList();
        var (missing, stale) = WeaponFxChecks.CoverageGaps(types, WeaponFxConfig.Load(Root));
        Assert.True(missing.Count == 0, "effect types with no enchantments row: " + string.Join(", ", missing));
        Assert.True(stale.Count == 0, "enchantments rows no loaded weapon enchantment uses: " + string.Join(", ", stale));

        // The Stale direction, proven on a synthetic config through the same helper. On the shipped data
        // Stale is empty, so without this case a CoverageGaps that never reported a stale row would pass
        // every test here (the wave-1C gate's mutation "stale_blind" did exactly that); acceptance (c)
        // below proves the Missing direction the same way.
        var json = ShippedJson();
        json["enchantments"]!["made_up_type"] = new JsonObject { ["lendsElement"] = false };
        var (noneMissing, oneStale) = WeaponFxChecks.CoverageGaps(types, WeaponFxConfig.Parse(json.ToJsonString()));
        Assert.Empty(noneMissing);
        Assert.Equal(new[] { "made_up_type" }, oneStale);
    }

    [Fact]
    public void OverridesNameLoadedEnchantments()
    {
        // Vacuous for the shipped {}: every override names an enchantment the game loads.
        foreach (var id in WeaponFxConfig.Load(Root).OverrideLends.Keys)
            Assert.Contains(id, LoadedEnchantmentIds.Value);

        var json = ShippedJson();
        json["enchantmentOverrides"] = new JsonObject
        {
            ["fire_aspect"] = new JsonObject { ["lendsElement"] = false },
            ["no_such_enchantment"] = new JsonObject { ["lendsElement"] = false },
        };
        var cfg = WeaponFxConfig.Parse(json.ToJsonString(), LoadedEnchantmentIds.Value);
        var notice = Assert.Single(cfg.Notices);
        Assert.Contains("no_such_enchantment", notice);
    }

    [Fact]
    public void EveryLookWordAndStatusHasARow()
    {
        var rows = GameEquipment.Rows.Value;
        foreach (var (kind, row) in WeaponFxConfig.Load(Root).Outcomes)
        {
            if (row.Look == "$status") continue;
            Assert.True(rows.Canonical(row.Look) is not null,
                $"outcomes.{kind}.look '{row.Look}' has no row in visual-rows.json");
        }

        // "$status" draws a status by its own id, so every status the game can apply needs a row too.
        string[] statuses =
        {
            "burn", "bleed", "poison", "freeze", "slow", "stun", "root", "shock", "regeneration",
            "shield", "haste", "empower", "fortify", "phase", "invisible", "weaken", "vulnerable",
        };
        foreach (var s in statuses)
        {
            var created = StatusEffectFactory.Create(s, new JsonObject { ["duration"] = 5.0 });
            Assert.NotNull(created);
            Assert.True(rows.Canonical(created!.StatusId) is not null, $"status '{created.StatusId}' has no row");
        }
    }

    [Fact]
    public void RarityIsOneVocabulary()
    {
        var keys = WeaponFxConfig.Load(Root).Rarity.Keys.OrderBy(k => Rarity.Rank(k)).ToList();
        Assert.Equal(Rarity.Words.ToArray(), keys.ToArray());
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, Rarity.Words.Select(Rarity.Rank).ToArray());
        Assert.Equal(0, Rarity.Rank("Legendary"));   // the craft-quality word, not the rarity
        Assert.Equal(0, Rarity.Rank(null));
    }

    // ---- the look ---------------------------------------------------------------------------------

    [Fact]
    public void LookLendsOnlyWhatTheRowAllows()
    {
        var cfg = WeaponFxConfig.Load(Root);
        var plain = new[] { "physical", "slashing", "single" };
        Assert.Equal(plain, PlayerStrikes.DamageTags(GameEquipment.Item("iron_shortsword")));

        Assert.Equal(new[] { "physical", "slashing", "single", "fire" },
                     LookOf(Enchanted("iron_shortsword", "fire_aspect"), cfg));
        Assert.Equal(new[] { "physical", "slashing", "single", "ice" },
                     LookOf(Enchanted("iron_shortsword", "frost_touch"), cfg));
        Assert.Equal(plain, LookOf(Enchanted("iron_shortsword", "lightning_strike"), cfg));
        Assert.Equal(plain, LookOf(Enchanted("iron_shortsword", "knockback"), cfg));

        // A type with no row lends nothing and says so once.
        var madeUp = GameEquipment.Item("iron_shortsword");
        madeUp.ApplyEnchantment("made_up_edge", "made_up_edge",
            new JsonObject { ["type"] = "made_up", ["element"] = "fire" });
        var (look, lent, notices) = WeaponLook.For(PlayerStrikes.DamageTags(madeUp), madeUp.Enchantments, cfg);
        Assert.Equal(plain, look);
        Assert.Empty(lent);
        Assert.Contains("made_up", Assert.Single(notices));

        // An override row beats the type row.
        var json = ShippedJson();
        json["enchantmentOverrides"] = new JsonObject
        {
            ["fire_aspect"] = new JsonObject { ["lendsElement"] = false },
        };
        var overridden = WeaponFxConfig.Parse(json.ToJsonString());
        Assert.Equal(plain, LookOf(Enchanted("iron_shortsword", "fire_aspect"), overridden));
    }

    [Fact]
    public void ResolvedLookReadsTheEnchantment()
    {
        var cfg = WeaponFxConfig.Load(Root);
        var rows = GameEquipment.Rows.Value;
        Assert.Equal("fire", rows.Resolve(LookOf(Enchanted("iron_shortsword", "fire_aspect"), cfg)).Key);
        // A tie goes to the weapon (D15): the staff's own fire outranks the lent frost by position.
        Assert.Equal("fire", rows.Resolve(LookOf(Enchanted("fire_crystal_staff", "frost_touch"), cfg)).Key);
    }

    [Fact]
    public void ANewWeaponOfAnExistingClassNeedsNoConfigToLookRight()
    {
        // Acceptance (a2): an item nobody wrote a row for resolves to its own damage words.
        var item = new EquipmentItem
        {
            ItemId = "test_new_shortsword", Name = "Test Shortsword", Tier = 1, Rarity = "common",
            Slot = "mainHand", Damage = (10, 12), Subtype = "shortsword",
            EffectTags = new JsonArray("physical", "slashing", "single"),
        };
        var (look, lent, notices) = WeaponLook.For(PlayerStrikes.DamageTags(item), item.Enchantments,
                                                   WeaponFxConfig.Load(Root));
        Assert.Equal("slashing", GameEquipment.Rows.Value.Resolve(look).Key);
        Assert.Empty(lent);
        Assert.Empty(notices);
    }

    // ---- grade ------------------------------------------------------------------------------------

    [Fact]
    public void GradeIsBoundedAmplitude()
    {
        var cfg = WeaponFxConfig.Load(Root);

        var plain = WeaponGrade.For(1.0, "common", null, cfg);
        Assert.Equal(1.0, plain.ImpactScale);
        Assert.Equal(0, plain.OrnamentBonus);
        Assert.Empty(plain.Notices);

        var top = WeaponGrade.For(4.0, "legendary", "Legendary", cfg);
        Assert.Equal(1.18 * 1.12 * 1.10, top.ImpactScale, 12);
        Assert.Equal(2, top.OrnamentBonus);   // 2 + 1, capped at maxOrnamentBonus
        Assert.Empty(top.Notices);

        var mythic = WeaponGrade.For(2.0, "mythic", null, cfg);
        Assert.Empty(mythic.Notices);
        Assert.Equal(1.05 * 1.15, mythic.ImpactScale, 12);

        foreach (var badTier in new[] { 2.5, 0.0, double.NaN })
        {
            var g = WeaponGrade.For(badTier, "common", null, cfg);
            Assert.Equal(1.0, g.ImpactScale);
            Assert.Single(g.Notices);
        }

        var unknown = WeaponGrade.For(1.0, "shiny", "Sublime", cfg);
        Assert.Equal((1.0, 0), (unknown.ImpactScale, unknown.OrnamentBonus));
        Assert.Equal(2, unknown.Notices.Count);

        var maxProduct = cfg.TierScale.Values.Max() * cfg.Rarity.Values.Max(r => r.Scale)
                         * cfg.Quality.Values.Max(q => q.Scale);
        Assert.True(maxProduct <= 1.5, $"the largest impact scale {maxProduct} exceeds 1.5");
    }

    [Fact]
    public void OrnamentBonusIsOptionalOnTheIdentity()
    {
        // Every construction that predates the field still compiles and means "no bonus".
        var id = new StrikeIdentity(
            Key: "weapon:sword_1h", Family: "player", IdentitySalt: "iron_shortsword", BodyRadius: 0.35,
            VisualSize: 1.0, Tier: 1, Weight: 2, DamageMult: 1.0, ShippedWindupMs: 300, ActiveMs: 200,
            RecoveryMs: 240, Claimed: true);
        Assert.Equal(0, id.OrnamentBonus);
        Assert.Equal(id.SeedKey, (id with { OrnamentBonus = 2 }).SeedKey);   // grade never reseeds a rig
    }

    // ---- outcomes ---------------------------------------------------------------------------------

    private static StatusEffect Status(string id, double remaining, int stacks = 1)
    {
        var e = StatusEffectFactory.Create(id, new JsonObject { ["duration"] = 5.0 })!;
        e.DurationRemaining = remaining;
        e.Stacks = stacks;
        return e;
    }

    private static StatusVisualSnapshot Snap(params StatusEffect[] effects) => StatusVisualSnapshot.From(effects);

    [Fact]
    public void OutcomesAreObservedAndOrdered()
    {
        static List<string> Diff(StatusVisualSnapshot a, StatusVisualSnapshot b,
                                 double hp0 = 50, double hp1 = 50, double kb0 = 0, double kb1 = 0)
            => HitOutcome.Between(a, b, hp0, hp1, kb0, kb1).Select(Fmt).ToList();

        Assert.Equal(new[] { "status:burn" }, Diff(Snap(), Snap(Status("burn", 5))));
        Assert.Equal(new[] { "status:burn" }, Diff(Snap(Status("burn", 3)), Snap(Status("burn", 5))));
        Assert.Empty(Diff(Snap(Status("burn", 5)), Snap(Status("burn", 4.9))));
        Assert.Equal(new[] { "status:bleed" },
                     Diff(Snap(Status("bleed", 5, stacks: 1)), Snap(Status("bleed", 4.9, stacks: 2))));
        Assert.Equal(new[] { "status:burn", "status:poison" },
                     Diff(Snap(), Snap(Status("poison", 5), Status("burn", 5))));
        Assert.Equal(new[] { "heal" }, Diff(Snap(), Snap(), hp0: 50, hp1: 52));
        Assert.Empty(Diff(Snap(), Snap(), hp0: 50, hp1: 50 + 1e-12));
        Assert.Equal(new[] { "knockback" }, Diff(Snap(), Snap(), kb0: 0, kb1: 0.2));
        Assert.Equal(new[] { "status:burn", "status:slow", "heal", "knockback" },
                     Diff(Snap(), Snap(Status("slow", 3), Status("burn", 5)), hp0: 50, hp1: 51, kb0: 0, kb1: 0.2));
    }

    [Fact]
    public void OutcomesMatchTheOrchestrator()
    {
        var sword = Enchanted("iron_shortsword", "fire_aspect", "knockback", "lifesteal");
        Assert.Equal(new[] { "status:burn", "heal", "knockback" },
                     WeaponFxProbe.ObservedOutcomes(Root, sword).Select(Fmt).ToArray());
        // On a killing blow the orchestrator skips statuses and knockback; lifesteal heals before the
        // death check (fact 23).
        Assert.Equal(new[] { "heal" },
                     WeaponFxProbe.ObservedOutcomes(Root, sword, lethal: true).Select(Fmt).ToArray());
        // A plain weapon does nothing the layer would draw.
        Assert.Empty(WeaponFxProbe.ObservedOutcomes(Root, GameEquipment.Item("iron_shortsword")));
    }

    // ---- agreement (D16) and acceptance (b), (c) --------------------------------------------------

    [Fact]
    public void LentElementAgreesWithTheObservedProc()
    {
        var cfg = WeaponFxConfig.Load(Root);
        var enchantments = WeaponEnchantments.Value;

        var disagreements = WeaponFxChecks.Disagreements(Root, enchantments, cfg, GameEquipment.Rows.Value);
        Assert.True(disagreements.Count == 0, string.Join("\n", disagreements));

        // Not vacuous: the shipped lenders (fire_aspect, frost_touch, poison) really were checked. Asserted
        // AFTER the verdict, so a wrongly lending row fails with the agreement message naming it rather
        // than with this list.
        var lenders = enchantments
            .Where(e => WeaponLook.For(new[] { "physical" }, new[] { new JsonObject
                { ["enchantment_id"] = e.Id, ["effect"] = e.Effect.DeepClone() } }, cfg).Lent.Count > 0)
            .Select(e => e.Id).ToList();
        Assert.Equal(new[] { "fire_aspect", "frost_touch", "poison" }, lenders);
    }

    [Fact]
    public void ColourFamilyIsArchetypeAndNearHue()
    {
        var rows = GameEquipment.Rows.Value;
        VisualRow R(string w) { Assert.True(rows.TryGet(w, out var r), w); return r; }
        Assert.True(WeaponFxChecks.SameColourFamily(R("fire"), R("burn")));
        Assert.True(WeaponFxChecks.SameColourFamily(R("ice"), R("slow")));          // 55.9, both deliberate
        Assert.False(WeaponFxChecks.SameColourFamily(R("lightning"), R("burn")));   // 121.8
        Assert.False(WeaponFxChecks.SameColourFamily(R("holy"), R("burn")));        // 181.2 and another archetype
    }

    [Fact]
    public void ANewEnchantmentThatHonoursItsElementNeedsNothing()
    {
        // Acceptance (b1): a new damage_over_time of element poison lends poison, the mechanic really
        // poisons, and the agreement check is satisfied with no row added anywhere.
        var cfg = WeaponFxConfig.Load(Root);
        var effect = new JsonObject
        {
            ["type"] = "damage_over_time", ["element"] = "poison", ["duration"] = 6.0, ["damagePerSecond"] = 3.0,
        };
        Assert.Empty(WeaponFxChecks.Disagreements(Root, new[] { ("venom_edge", effect) }, cfg, GameEquipment.Rows.Value));

        var item = GameEquipment.Item("iron_shortsword");
        item.ApplyEnchantment("venom_edge", "venom_edge", effect);
        Assert.Equal(new[] { "poison" }, WeaponLook.For(PlayerStrikes.DamageTags(item), item.Enchantments, cfg).Lent);
        Assert.Contains("status:poison", WeaponFxProbe.ObservedOutcomes(Root, item).Select(Fmt));
    }

    [Fact]
    public void ANewEnchantmentThatDoesNotHonourItsElementNeedsExactlyOneOverrideRow()
    {
        // Acceptance (b2): a holy damage_over_time really burns (fact 23). Lending holy would be the lie
        // D16 forbids, so the check names holy and burn ...
        var cfg = WeaponFxConfig.Load(Root);
        var rows = GameEquipment.Rows.Value;
        var effect = new JsonObject
        {
            ["type"] = "damage_over_time", ["element"] = "holy", ["duration"] = 5.0, ["damagePerSecond"] = 4.0,
        };
        var message = Assert.Single(WeaponFxChecks.Disagreements(Root, new[] { ("holy_flame", effect) }, cfg, rows));
        Assert.Contains("holy_flame", message);
        Assert.Contains("'holy'", message);
        Assert.Contains("burn", message);
        Assert.Contains("enchantmentOverrides", message);

        // ... and ONE override row empties it.
        var json = ShippedJson();
        json["enchantmentOverrides"] = new JsonObject
        {
            ["holy_flame"] = new JsonObject { ["lendsElement"] = false },
        };
        var fixedCfg = WeaponFxConfig.Parse(json.ToJsonString());
        Assert.Empty(WeaponFxChecks.Disagreements(Root, new[] { ("holy_flame", effect) }, fixedCfg, rows));

        // The look stays unlent, and the burn the mechanic really applies is still drawn, from observation.
        var item = GameEquipment.Item("iron_shortsword");
        item.ApplyEnchantment("holy_flame", "holy_flame", effect);
        var (look, lent, _) = WeaponLook.For(PlayerStrikes.DamageTags(item), item.Enchantments, fixedCfg);
        Assert.Empty(lent);
        Assert.Equal(PlayerStrikes.DamageTags(item), look);
        Assert.Contains("status:burn", WeaponFxProbe.ObservedOutcomes(Root, item).Select(Fmt));
    }

    [Fact]
    public void ANewEffectTypeIsExactlyOneRow()
    {
        // Acceptance (c): the same helper the real coverage test calls, on a config without one row.
        var json = ShippedJson();
        json["enchantments"]!.AsObject().Remove("chain_damage");
        var cfg = WeaponFxConfig.Parse(json.ToJsonString());
        var types = WeaponEnchantments.Value.Select(e => J(e.Effect, "type")).ToList();
        var (missing, stale) = WeaponFxChecks.CoverageGaps(types, cfg);
        Assert.Equal(new[] { "chain_damage" }, missing);
        Assert.Empty(stale);
    }

    private static string J(JsonObject o, string key)
        => o.TryGetPropertyValue(key, out var n) && n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
}
