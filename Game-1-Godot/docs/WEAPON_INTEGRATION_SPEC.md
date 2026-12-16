# Weapon Integration: Build Specification

**Status:** plan of record, revision 3 (round-1 and round-2 reviews applied; every finding is dispositioned in Appendix D). **Commit path:** `Game-1-Godot/docs/WEAPON_INTEGRATION_SPEC.md`.

**The owner's review of the build (2026-10-03) is recorded in place.** The owner marked no issue on the review page, so every recommendation on it stands. Where a decision or a reading changed, the old text is struck through where it stood (~~like this~~) with the new one beside it and the review item named. §7's Grade reading is amended (criterion I is met, §10). §12's playtest decisions keep their defaults pending the owner's A/B playtest. W2G1's arc fix is kept (Appendix D). The follow-up round fixed two findings: procs now face the camera (§4.4 item 6) and a cleared enemy's telegraph is retired (A.4 item 8). It also added the proc-stacking shot to §7. Appendix A records the round (A.1, A.2, A.3, A.4).

**What this is:** the build plan for the weapon-profile swap that the attack-anatomy build spec quarantined in its §16 ("QUARANTINED — the weapon-profile swap (do NOT bundle this)"; the session copy is `scratchpad/attack_spec.md`, which is not in the repo, so everything this build needs from it is restated here), plus the weapon half of the effects pipeline. It also closes, in part, the Phase 1 item "Wire the weapon-profile mapper" in `docs/VISUAL_TEMPLATE_LIBRARY.md:495`. Task W4b (§9) lists the edits that document receives.

**The owner's decision (2026-10-01, verbatim).** On the quarantined swap: *"Yes, and also wire the Radius column so reach changes too."* With the comment: *"We should see a weapon integration as well. Again using the modular visuals for effects. The weapon design can be skipped for now, but the effects should be much simpler and quicker to wire up. The weapon 3d models for now are exempt, we will do those after."*

**Scope, therefore:**
1. **Gameplay.** Every player swing compiles from the equipped weapon's own profile (arc, timing) and reach (the Radius column wired). The click gate is derived from the same source in the same change. Ranged weapons are handled honestly, with no 16-tile melee carriers. Dual wield is handled. The swap sits behind its own flag, `WEAPON_PROFILES` (D31), so a playtest can compare old and new swings in one build. The change is announced as a gameplay change, with exact numbers per weapon, including when each item's blow first lands (§2.2), what the player actually feels (damage per second per item, against Python's real cadence, §2.4) and what changes against enemies (§2.5).
2. **Effects.** Swing trails, hit effects, on-hit enchantment effects and element, tier and quality all run through the modular visual system. A new weapon of an existing class needs no code and no config. A new enchantment of an existing type needs nothing when the mechanic honours its element, and exactly one override row when it does not (D16; a test names it). A new enchantment effect type is one row.
3. **Out of scope.** 3D weapon models, and weapon design generally (new gestures, new classes).

**Baseline:** HEAD `6e75fd9d` (godot-migration) plus the uncommitted fold-in work. On 2026-10-01 git lists as modified: `scripts/CombatWorld.Bodies.cs` (with `DefaultArm = BodyMode.Mesh`), `scripts/body/BodyConfig.cs`, `BodyResolver.cs`, `BodyShaders.cs`, `scripts/tools/BodyLab.cs`, **`scripts/tools/ProvingGround.cs`**, `tests/Game1.Visual.Tests/BodyConfigTests.cs`, **`BodyPoseTests.cs`**, `BodyResolverTests.cs`, **`BodyStructureTests.cs`**, `tools/body_sheet.py` and four `creature-*.json` body-config files. Every `file:line` below was read on 2026-10-01; the `ProvingGround.cs`, `BodyPoseTests.cs` and `BodyStructureTests.cs` anchors come from those working-tree versions. `CombatWorld.cs`, `CombatWorld.Trace.cs`, every `src/Game1.Core` file and every other test named here are unmodified. Paths are relative to `Game-1-Godot/` unless they start with `Game-1-modular/`. If a line has drifted by the time a task runs, locate it by the quoted code, which is authoritative over the number. **Reconciled against HEAD `33506c8a`** (the fold-in, committed) on 2026-10-01: every `file:line` in §0 and every citation a §3-§9 row relies on was re-read at that commit and corrected in place; each change is one line in Appendix D, "Reconciliation with 33506c8a".

**Precondition (owner/orchestrator):** the fold-in run's tree is committed (or checkpointed) before wave 0 (met: `33506c8a`). W2a edits `CombatWorld.cs`, W2b edits `ProvingGround.cs`, and W2c edits `BodyPoseTests.cs` (and `BodyStructureTests.cs`, if its stripper must be extracted). Every weapon commit must be a reviewable diff against a settled body tree.

**The three sentences an implementer must not lose:**
1. **Reach, arc and timing come from ONE row.** `CombatGen.WeaponProfiles[class]` holds all of them, the swing, the click gate, the static footprint, the strike identity, the rig key, ProvingGround, ATTACKFX and the tooltip all read them through `PlayerStrikes`, and no second copy of any of them survives (§4.9).
2. **Bare hands do not change, bit for bit.** The parity trace's `FINAL 8f2e12f7e27871ca` must print after every wave. A weapon swing changes on exactly one commit (W2a-ii), behind its own flag (`WEAPON_PROFILES=0` swings every item as today, D31), and every effect after it is presentation that changes no `FINAL` (§5).
3. **Effects read the sim; they never re-derive it.** On-hit procs are drawn from what the hit actually did (statuses added, health gained, knockback started), not from a second copy of the orchestrator's rules (D17). A lent element must agree with the proc the mechanic really produces, which a test proves by running the real orchestrator (D16). Damage tags and the swing's ease are never touched by a look (D15).

---

## 0. Code facts that shape this spec

Each of these was verified in source. Several correct the research or the attack spec's §16.

1. **Every player swing compiles from `_unarmed`.** `_unarmed = _combatData.GetWeaponAttack("unarmed", weaponRange: 1.8)` is bound once at boot (`scripts/CombatWorld.cs:545`), and `StartMeleeSwing` (`:1776-1885`) compiles from it at `:1780`, `:1787` and `:1859`, whatever is equipped. Equipping a sword changes only the swing's tags (`MeleeTags()`, `:1919-1931`) and its strike identity. §16's line numbers (`:430`, `:188`, `:1614`, `:1631-1682`, `:1647`) have all moved; the current ones are used throughout this document.
2. **`WeaponProfiles.Radius` is 0 in all ten rows and nothing reads it** (`src/Game1.Core/Combat/CombatDataLoader.cs:11-24`). `GenerateWeaponAttack` takes reach only from its `weaponRange` argument: arc gives `Radius = weaponRange`, and projectile discards `weaponRange` for a 0.5-tile, 30° stub (`:78-94`). `OffsetForward` is always 0.8, and an unknown type silently becomes `unarmed` (`:70-71`). Python's `_WEAPON_PROFILES` has no radius key at all (`Game-1-modular/Combat/combat_data_loader.py:29-40`). The column therefore has no Python source, and its values are new Godot design data.
3. **The golden test pins `GenerateWeaponAttack`'s output, not the table.** `ActionCombatTests.DataLoader_WeaponAttacks_MatchPython` (`tests/Game1.Core.Tests/ActionCombatTests.cs:375-398`) runs every `WeaponProfiles` key × ranges (1.5, 3.25, 2.0) × speeds × 3 tag sets against `db_parity/action_combat.json`. Filling the Radius column cannot break it. Making `GenerateWeaponAttack` read the column would, and so would adding a profile row.
4. **The literal 1.8 has nine live copies.** `CombatWorld.cs:271` (`MeleeReach`), `:545` (the bind, which does not use the constant), `scripts/tools/ProvingGround.cs:162` (`PlayerMeleeReach`, used at `:761`, `:832`, `:1139`), `ProvingGround.cs:1631` (a bare literal), `tests/Game1.Core.Tests/SweptCombatIntegrationTests.cs:86`, `:185`, `:197`, `tests/Game1.Visual.Tests/AttackRigTests.cs:95` and `tests/Game1.Visual.Tests/BodyPoseTests.cs:407` (the copy the research missed). `SweptCombatIntegrationTests.cs:174` passes 1.8 as an *engagement distance*, which is a different quantity and stays. §4.9's table (13 rows, which also covers the readers of `_unarmed`) is the authoritative checklist, not this count.
5. **The click gate is `dist > MeleeReach + target.HurtboxRadius + 0.5`** (`CombatWorld.cs:1766-1767`), measured centre to centre. The carrier's outer reach is `0.8 + 1.8 = 2.6` (`SweepCompiler.cs:127-133`), so the gate sits 0.3 tiles inside what the carrier can touch. **A click on empty air bypasses the gate** (`:1752-1758`), and the carrier then hits whatever its footprint contains. A long carrier would therefore hit enemies many tiles away from an air click, whatever the gate says.
6. **The 16.8-tile longbow carrier of §16 cannot happen through `GenerateWeaponAttack`.** `WeaponClass` maps longbow and shortbow to `bow` (`src/Game1.Core/Combat/WeaponClass.cs:68-69`), and the bow's projectile shape discards `weaponRange` (fact 2). The real hazards are elsewhere: claimed-but-unresolved items (fishing rods, range 5-10; the whip, range 3) would swing the unarmed arc at their own range, and `fire_crystal_staff` (range 8) and `void_piercer` (range 10) would become 9.8- and 11.8-tile arcs, if reach came from `item.Range`.
7. **`EquipmentManager.GetWeaponRange` and `GetWeaponAttackSpeed` have no production caller** (`src/Game1.Core/Data/EquipmentManager.cs:92-108`). They are golden-tested (`tests/Game1.Core.Tests/EquipmentManagerTests.cs:103-121`) and return 1.0 for bare hands. Python's 2D action combat did call both. `GetWeaponAttackSpeed` is 1.0 for every shipped weapon, because `EquipmentDatabase` reads `stats.attackSpeed` (`src/Game1.Core/Data/EquipmentDatabase.cs:238`) while shipped weapons author `statMultipliers.attackSpeed` and have no `stats` block.
8. **The equippable weapon set is `items-tools-1` + `items-smithing-2` + `Update-1/items-testing-integration.JSON`.** `CombatWorld.cs:409-414` loads the first two, and `UpdateLoader.LoadAll` (`:441`; `src/Game1.Core/Data/UpdateLoader.cs:46-52`) loads `*items*.JSON` from every installed update (`Game-1-modular/updates_manifest.json`: Update-1, Update-2). So `inferno_blade`, `void_piercer`, `frostbite_hammer`, `blood_reaver` and `lightning_chain_whip` **are** equippable in play. One research note said otherwise; it is wrong. The `items-testing-tags.JSON` weapons are category `weapon` and load only as stackable materials, so they can never be swung.
9. **Only a shield can occupy `offHand`.** `iron_round_shield` has type `shield`, which is not in `EquipmentDatabase.WeaponTypes` (`:50-51`). It falls through to the tag branch, where its `shield` tag maps to `offHand` (`src/Game1.Core/Crafting/TagProcessors.cs:11-15`). Every shipped weapon declares `slot: mainHand`. Two-weapon wielding is impossible with shipped content.
10. **The swing and the damage disagree about which hand is held.** `CombatWorld.MainHandWeapon()` falls back to `offHand` when `mainHand` is empty (`:1905-1912`), so the swing's tags, identity and rig come from the shield. Base weapon damage, the hand multiplier and lifesteal come from `mainHand`, through `PlayerCharacter.SelectedSlot = "mainHand"` (`src/Game1.Core/Progression/PlayerCharacter.cs:120`; nothing assigns it again) and `TagAttackOrchestrator.EquippedWeapon()` (`src/Game1.Core/Combat/TagAttackOrchestrator.cs:95-101`, lifesteal at `:224-238`). **On-hit enchantments (damage over time, knockback, slow) come from BOTH hands**: `ApplyWeaponEnchantmentEffects` loops `foreach (var hand in new[] { "mainHand", "offHand" })` (`:350`). `EquipmentItem.ApplyEnchantment` (`:186-241`) never calls `CanApplyEnchantment` (`:166`), so nothing stops a weapon enchantment landing on a shield outside play. Only the left mouse button is bound (`CombatWorld.cs:1113-1114`); the right button orbits the camera (`scripts/OrbitCamera.cs:84`, `:111`). Python's X-key offhand attack is not ported.
11. **Damage per hit is `10.0 + weapon damage × hand multiplier`, then the certified chain.** The swing passes `baseDamage = 10.0` (`CombatWorld.cs:1792`; the static path at `:3061`). The orchestrator adds `Character.GetWeaponDamage() * handMult` (`TagAttackOrchestrator.cs:181`) and applies STR, titles, the enemy multiplier, INT elemental, crushing, skill buffs and crit. `AttackDefinition.DamageMultiplier` is never read on this path. Python used the weapon's own `effectParams.baseDamage` (30 for `iron_shortsword`) as the base. That divergence predates this work, and the owner did not approve changing damage (§12).
12. **Python locked the facing during a swing.** `game_engine.py:3907` sets `character._attack_facing_locked = True` when the attack starts, and `:3594-3597` clears it at recovery and idle. The lock stops *movement* from overriding the aim (`entities/character.py:855-858`). Every click, including one buffered during an attack, still writes `_ac_attack_angle` (`game_engine.py:3874-3877`), and the hitbox spawns at active start from that angle (`:3634`), so a click during the windup re-aims the swing. Python's hitbox was then static at the facing captured at spawn. In Godot, the owner-anchored carrier re-reads `_playerFacingDeg` every tick (`CombatWorld.cs:556-563`; `src/Game1.Core/Combat/Sweep/SweepSystem.cs:104-110`). That field is written on every click, including clicks the state machine refuses and clicks refused as out of reach (`CombatWorld.cs:1747-1750`), so clicking during the active window steers the blade already in flight.
13. **Python buffered some attack clicks; Godot drops them all.** Python buffered a click made during an attack for 200 ms (`Game-1-modular/Combat/player_actions.py:57` `BUFFER_WINDOW_MS = 200`; `game_engine.py:3920`), but only a click that had already passed the per-hand cooldown (fact 45; the `can_attack` return at `:3857-3858` comes first). It consumed the buffer on both the `cooldown` and the `idle` phase events (`:3595-3596`, `_ac_check_combo` at `:3667-3693`); at `cooldown` a weapon attack cannot start (it has no combo), so a click buffered before the 100 ms cooldown phase was consumed and lost. In practice only a click made during that last 100 ms fired, at Idle. `AttackStateMachine.StartAttack` accepts only from `Idle`, or from `Cooldown` inside a combo window (`src/Game1.Core/Combat/AttackStateMachine.cs:86-107`), and weapon attacks have no `ComboNext`. Every other click is silently dropped. No code cancels a player swing.
14. **A bow cannot fire in Godot today.** `ProjectileSystem`, `GetProjectile` and `GenerateProjectileFromTags` exist in Core (`CombatDataLoader.cs:260-318`; `ProjectileSystem.cs:7-194`), but nothing in `scripts/` calls them. The kernel already has the nearest carrier: **`SweepKind.Point`**, documented as "a projectile … the per-tick test is the capsule [p(u_prev), p(u_now)], which is what makes fast bolts tunnel-proof" (`src/Game1.Core/Combat/Sweep/SweepSpec.cs:32-33`). **That documentation is true only for a target that stands still.** `SweepSystem.Solve` routes Point to `SweepContact.Line` (`SweepSystem.cs:199`), which solves "the front reaches the near edge" against the target's CURRENT position (`contactDist = proj - back`) and rejects the hit when that solve lands before this tick's start (`if (u < uPrev - 1e-9 …) return SweepHit.None`, `SweepContact.cs:152-169`). A target walking toward the arrow can step from just ahead of the tip to just behind it within one tick, and is then never hit. Replicated at 60 Hz (12 tiles/s arrow, 60 start phases × 14 lateral offsets, target from 9 tiles): the Line solve loses **7.9%** of Python's hits at 1.0 tiles/s closing speed, **16.5%** at 2.4 (wolf_grey's chase), **18.8%** at 2.8 and **25.0%** at 4.0 (inferno_drake). Python's projectile (`ProjectileSystem.cs:120-147`, the port) tests the current point against `0.3 + h` after every move and loses none. The only existing Point test, `SweepTests.FastProjectileCannotTunnelThroughATarget` (`SweepTests.cs:160-172`), uses a stationary target. No production code spawns a Point carrier; `BodyPoseTests.FrontMatchesTheRenderer` (`:692`) uses one for presentation only and never solves a contact.
15. **Python's arrow numbers:** speed 12 tiles/s, range 10, hit radius 0.3, fixed whatever the item's range (`GenerateProjectileFromTags` defaults, `CombatDataLoader.cs:260-262`, `:309`). The projectile is piercing iff its **tags** contain `pierce` or `piercing` (`:314`). Python passed the weapon's **metadata** tags (`game_engine.py:3639-3640` → `attack_def.tags` = `weapon_tags`). Both shipped bows carry `piercing` in their **effectTags**, so feeding effectTags would silently make every arrow pierce.
16. **`MaxTargets` is honoured in hurtbox registration order, not contact order.** `CollectContacts` breaks out of its hurtbox loop once `ContactCount >= MaxTargets` (`SweepSystem.cs:140`), so with `MaxTargets = 1` the first registered hurtbox hit this tick wins. The contacts are sorted by `ContactParam` only afterwards (`:126-129`). Nothing sets `MaxTargets` today, which is the only reason this is harmless.
17. **The renderer draws a Point carrier as a beam.** `SweptAttack.Build` routes `SweepKind.Point` to `BuildLine` (`scripts/SweptAttack.cs:636-637`), which draws a quad from the origin to the tip (`:757-768`). `MotesLine` scatters motes from 0.35 × reach to the tip (`:1305-1328`). `LiveCarrierField` gives a Point carrier a frame whose reach grows with progress (`scripts/LiveCarrierField.cs:164-175`), so a weapon rig hung on a 10-tile arrow would be drawn 10 tiles long.
18. **The strike identity reads `_unarmed` by name.** `CombatWorld.cs:1846-1849` sets `DamageMult`, `ShippedWindupMs`, `ActiveMs` and `RecoveryMs` from `_unarmed`, while the comment at `:1833-1834` claims the site "needs no edit at all" once the swap lands. Left alone, every weapon's band would stay Flick. ATTACKFX (`:2605-2643`) and ProvingGround (`:761`, `:832`, `:1139`) measure the same unarmed swing.
19. **The look already has a presentation-only seam.** `SweepSpec.VisualTags` (`SweepSpec.cs:120`) is copied to every contact (`SweepSystem.cs:183`). `StepSweepKernel` uses it for the impact and the number while damage still composes from `DamageContext` tags (`CombatWorld.cs:2223`). The player swing never sets it today.
20. **Damage tags also drive the swing's timing.** `MeleeTags()` feeds `DamageContext` (damage), `EaseForArchetype(ArchetypeFor(tags))` (when contact happens inside the active window: `SweepCompiler.cs:54-60`) and the renderer, all at once (`CombatWorld.cs:1784-1792`, `:2996`). What that does to first contact is fact 47.
21. **Element rows resolve by argmax** (`src/Game1.Core/Data/VisualRows.cs:290-318`). Physical sits at rank 0.3, slashing, piercing and crushing at 0.4, the riders lightning, chaos and energy at 0.5, statuses at 0.6, and full elements at 1.0 (`Game-1-modular/Definitions.JSON/visual-rows.json`). A tie goes to the earlier tag. The file's own `metadata.rank` says "a fire sword must read as fire, and a lightning-enchanted blade as lightning". `aliases.ice = frost`. Rows exist for `heal` and `air`; none exists for lifesteal, knockback or chain.
22. **No enchantment can reach a weapon in normal play.** `EquipmentItem.ApplyEnchantment` (`src/Game1.Core/Data/EquipmentItem.cs:186`) has no caller outside `tests/Game1.Core.Tests/EquipmentTests.cs:164`. `CraftingSystem` defers enchant application to "the next parity tranche" (`src/Game1.Core/Progression/CraftingSystem.cs:15-17`). Enchantment recipes, with their `effect` blocks, are loaded into `RecipeDatabase.Recipes` (`IsEnchantment`, `Effect`; `src/Game1.Core/Data/RecipeDatabase.cs:50-57`, `:97`).
23. **On-hit enchantments in Core.** `damage_over_time`, `knockback` and `slow` apply only if the enemy is still alive after the hit (`TagAttackOrchestrator.cs:244`, `:348-397`). **The mechanic does not honour most elements:** `damage_over_time` maps fire → burn, poison → poison, bleed → bleed and **every other element → burn** (`:363-369`), and `slow` always applies the status `slow`, whatever its element (`:392`). So an enchantment's `effect.element` and the status it really applies can disagree (a holy or shadow DoT burns). `lifesteal` heals before the death check (`:222-238`). **`chain_damage` (Lightning Strike) is implemented nowhere in Core.** `TagAttackResult` carries only `TotalDamage`, `IsCrit` and `Loot` (`:39-44`). The golden `TagAttackTests.PlayerAttackEnemyWithTags_Scenarios_MatchPython` serialises named fields (`tests/Game1.Core.Tests/TagAttackTests.cs:253-263`).
24. **Weapon-applicable enchantment effect types** (`Game-1-modular/recipes.JSON/recipes-adornments-1.json`, recipes whose `applicableTo` contains `weapon`): `damage_multiplier` (sharpness 1-3), `durability_multiplier` (unbreaking 1-2), `damage_over_time` (fire_aspect: element fire; poison: element poison), `slow` (frost_touch: element ice), `chain_damage` (lightning_strike: element lightning), `weight_multiplier` (weightless), `durability_regeneration` (self_repair), `soulbound`, `knockback`, `lifesteal`. That is **10 types**. Only `damage_over_time`, `slow` and `chain_damage` carry an `element`.
25. **Status procs are already drawn persistently.** `StatusAura` and `StatusDecor` draw every live status from `StatusVisualSnapshot.From(rt.StatusManager.ActiveEffects)` each tick (`CombatWorld.cs:3082-3091`; `src/Game1.Core/Vfx/StatusVisualState.cs:79-93`). The snapshot is a pure function and carries `Stacks` and `Remaining` per status.
26. **The combat sandbox pins the player's health every tick** (`SandboxUpkeep`, `CombatWorld.cs:1377-1382`). A lifesteal heal therefore never shows in the sandbox: there is no missing health to restore.
27. **Grade data exists but nothing draws it.** `StrikeIdentity.Tier` is set from `weapon.Tier` (`CombatWorld.cs:1844`), and no renderer reads it. Rarity is `EquipmentItem.Rarity` (content: common, uncommon, rare, epic, legendary). Craft quality is the string `Bonuses["craft_quality"]`, stamped by `CraftingScreen.StampQuality` (`scripts/CraftingScreen.cs:591-604`) and read by `ItemTooltip.Quality` (`scripts/ItemTooltip.cs:20-21`). Its five values come from `RewardCalculator.QualityTier` (`src/Game1.Core/Crafting/RewardCalculator.cs:43-51`): Normal, Fine, Superior, Masterwork, Legendary.
28. **The rig's ornament count** is `round(ornamentRate × OrnamentMax)` = `round(0.4 × 4)` = 2 for the player material, capped at `OrnamentMax` (`scripts/AttackRig.cs:1596-1624`). `dagger` and `unarmed` call `NoOrnament()` (`:2233`, `:2342`). `RigPlan.StructureKey` includes the ornament *family*, not its count. `RigBuild` holds the identity as `_id` (`:1190`).
29. **`ImpactBurst.Play(parent, at, outward, tags, scale)` always reserves at `BodyDetail` and returns `void`** (`scripts/ImpactBurst.cs:63-83`); the grant is private (`n._drawing = n._hold.Granted`). It is one node and one draw call per hit. The priority enum is Ambient < BodyDetail < EnemyTell < PlayerTell < Critical (`scripts/VfxBudget.cs:48`), **but Ambient and BodyDetail get exactly the same ceilings**: `liveLimit = … : SoftLive[s] * 3 / 4` and `frameLimit = SoftPerFrame[s]` for both (`VfxBudget.cs:380-383`, repeated at `:444-446`), first come, first served, with no preemption. So there is no rung between them, whatever `vfx-limits.json`'s `metadata.softVsHard` prose says ("cosmetic sparkle thins first, then body detail"). For combat that shared ceiling is 105 live and 40 per frame (`softLive` 140, `softPerFrame` 40).
30. **The hands tween does not know the swing's timings.** `ViewModelHands.PlayAttack()` runs a fixed 0.12 s + 0.22 s tween at click time (`scripts/ViewModelHands.cs:65-76`), from `CombatWorld.cs:1873` (swing) and `:1556` (skill cast).
31. **The advanced tooltip prints content range** as "Range {eq.Range}" (`scripts/ItemTooltip.cs:41`). After this change that number no longer drives any swing.
32. **The equip path checks level and stat requirements** (`EquipmentItem.CanEquip`, `:145-160`). Most shipped weapons need levels 8-20 and stats a fresh character lacks, so a debug loadout must assign slots directly. `EquipmentManager.Changed` has no subscriber, so a direct slot write skips nothing.
33. **The parity trace** (`scripts/CombatWorld.Trace.cs`) resets deterministically, then for 1,200 ticks swings bare-handed every 45 ticks at the nearest live enemy through `OutOfSwingReach` and `StartMeleeSwing` (`:183-202`). It hashes player HP, every enemy's position, health, AI state, attack phase and phase timer, and every live carrier's `UNow` (`:214-233`). It never equips anything. The last verification printed `FINAL 8f2e12f7e27871ca` in Sprite, Portrait and Mesh, uncapped and at `--max-fps 30`. An unarmed cycle with re-split is about 620-660 ms and the trace swings every 750 ms, so **no trace swing is ever refused and no trace click ever lands inside an active window**.
34. **`SweepParityTests` certifies a footprint no attack uses.** It tests arc r1.5 / 90° / offset 0.8, which is `HitboxDefFromAttack`'s null-coalescing default, not the unarmed 1.8 / 50° the game swings (`tests/Game1.Core.Tests/SweepParityTests.cs:96-124`; comment at `:99`). Its grid is fixed at ±4 tiles (`:79-80`).
35. **ProvingGround drives its own `SweepSystem`** and hand-builds rows: `BuildWeaponCatalogue` (`ProvingGround.cs:759`, binding unarmed at `:761`), `BuildAlarmProbes` (`:830`, binding unarmed at `:832`; the whip, buckler and bare-hands probes, with a hand-copied strike-key block at `:836-848` whose own comment calls it "a liability") and `CompileEntry` (`:1131-1146`). `AttackEntry` (`:319-335`) carries `Id`, `Tags` and `IsWeapon` but **no weapon class**; for an alarm probe the only class-like datum is the key (`"weapon:whip"`, `"weapon:buckler"` or `""`). It has no orchestrator, so it cannot observe hit outcomes.
36. **Enemies have no reach to answer a long weapon with.** Every shipped enemy starts an attack only within a hard-coded `attackRange = 1.5` tiles centre to centre (`src/Game1.Core/Combat/EnemyRuntime.cs:348-353`, `:368-371`); no shipped hostile has a ranged attack (`hostiles-1.JSON` and `Update-1/hostiles-testing-integration.JSON`: no projectile). They chase at `Definition.Speed × 2` tiles/s (`:417`): from 1.0 (slime_green, golem_stone) to 4.0 (inferno_drake). A hit from the player puts an enemy in Chase (`aggroOnDamage`, `:184-188`), but Chase gives up the same AI tick when the player is beyond **`AggroRange × 2`** (`:355-361`), the leash. Three shipped enemies have a leash shorter than the bow's click gate (§2.5): slime_green (6), beetle_brown (8) and wolf_grey (10). Enemies commit their attack facing at windup start (`AttackAnimAngle`, `CombatWorld.cs:550-556`). `EnemyRuntime` is the port of `enemy.py` (its doc comments cite it), so Python behaved the same.
37. **The swing is aimed from the camera ray on an air click.** `aim = hitEnemy is not null ? enemy - player : dir`, where `dir = camera.ProjectRayNormal(mousePos)` (`CombatWorld.cs:1677-1678`, `:1747-1750`). The orbit camera starts in first person and zooms out to 16 tiles (`scripts/OrbitCamera.cs:15-17`). From a third-person camera about 6 tiles behind, a point 8 tiles ahead and 3 tiles to the side is mis-aimed by about 8.6°. That is harmless for a 2.6-tile swing and decisive for a 10-tile arrow, whose lateral tolerance at 8 tiles is about 0.7/8 ≈ 5°.
38. **The kernel's height gate is relative to the carrier's origin height.** `if (Math.Abs(t.WorldZ - spec.OriginZ) > spec.HeightGate) continue;` (`SweepSystem.cs:151`); enemy hurtbox Z is `TerrainHeightField.H` at the enemy (`CombatWorld.cs:2976-2979`); `CombatHeightGate = 2.0` (`:346`). Nothing tests terrain between the origin and the target.
39. **`SkillGrammar` makes rarity STRUCTURE, not amplitude.** "Epic and above earn a second layer of structure" adds a bind of 3-5 child rings at rank ≥ 3 or tier 4, and a tier-1 common loses one (`scripts/SkillGrammar.cs:806-830`). Its private `RarityRank` knows `mythic` (rank 5; `:218-221`).
40. **The parity trace prints the REQUESTED body mode, and "sprite" when none was requested.** `mode={(mode.Length > 0 ? mode : "sprite")}` (`scripts/CombatWorld.Trace.cs:80-82`), while the game now starts in Mesh: `DefaultArm = BodyMode.Mesh` (`CombatWorld.Bodies.cs:31`), `var start = BodyLibrary.Available ? DefaultArm : BodyMode.Sprite;` (`:118`) and `Mode = asked ?? start;` (`:122`), where `asked` is the parsed `BODY_MODE` (null when unset or unreadable; an unreadable value pushes one warning naming the start arm, `:119-121`). A body config that failed to load starts an unset request in Sprite with no second warning (`BodyLibrary.Init` already pushed the one, `:111-117`), and an explicit `portrait`/`mesh` request without one falls back to Sprite with one warning of its own (`:123-128`). So `Mode` is the arm that actually ran, and `ModeName(Mode)` is its upper-case name (`:141-146`). A default-arm log therefore says `mode=sprite` for a run that drew meshes. The trace's socket-lock verdict already keys on the arm that ran (`TraceSocketLockVerdict`, `:724-744`): when `Mode == BodyMode.Mesh` or `BODY_MODE=mesh` was asked, it prints `[trace] socket-lock checked=<n>` after `FINAL`, and it fails the trace (`TraceFail`, exit 1 under `COMBAT_TRACE_QUIT=1`) when a mesh run checked nothing or a mesh request ran in another arm. Every default-arm (Mesh) trace is therefore also a socket-lock check; only the header still reports the request.
41. **The quit-on-settle path knows four diagnostics.** `QuitWhenDiagnosticsSettle` (`CombatWorld.cs:2903-2923`) returns early unless `COMBAT_SELFTEST`, `SKILLFX_DUMP`, `ATTACKFX_DUMP` or `BODY_DUMP` was asked, waits `DiagnosticGraceSeconds = 10.0` (`:171`) after they settle, and exits with the combat verdict only.
42. **The combat sandbox restocks itself.** `SandboxUpkeep` (`CombatWorld.cs:1377-1391`) pins the player's health and calls `RestockSandbox` every 1.5 s, which spawns on a 6.5-tile ring (`SandboxSpawnRing`, `:240`) around the player. Sandbox AI draws from a stream whose state depends on frame pacing, which is why the trace needs its own deterministic reset (`CombatWorld.Trace.cs:15-24`, `:134-169`).
43. **Impact bursts and carrier fades age on the render clock.** `ImpactBurst._Process` advances its `Sequence` by the frame delta (`scripts/ImpactBurst.cs:170-172`); `SweptAttack`'s post-finish fade does the same. A frame captured "N ms after the hit" shows a burst at an age set by frame pacing.
44. **Updates can add enchantments.** `UpdateLoader.LoadAll` loads `*recipes*.JSON` from every installed update into the same `RecipeDatabase`, with `adornment`/`enchanting` files as the adornments station (`src/Game1.Core/Data/UpdateLoader.cs:81-93`). `recipes-adornments-1.json` is therefore not the whole set of enchantments the game can load.
45. **Python capped every swing at a per-hand cooldown; Godot never ported it.** Every Python click first had to pass `character.can_attack(hand)` (`game_engine.py:3857-3858`: `if not self.character.can_attack(hand): return`), which waits out `mainhand_cooldown`; the accepted attack then reset it (`:3908`, `reset_attack_cooldown`) to `(1.0 / weapon_attack_speed) / effective_speed` seconds (`entities/character.py:2523-2554`), where `effective_speed = 1 + 0.03·AGI + titles' attackSpeed + the quicken buff` (`:2363-2389`) plus 0.15 for a `fast` metadata tag (`:2540-2547`, `weapon_tag_calculator.py:40-54`). `weapon_attack_speed` is `stats.attackSpeed`, 1.0 for every shipped item (`data/databases/equipment_db.py:377`; shipped weapons author `statMultipliers`, fact 7). So at AGI 0 Python's floor was **1,000 ms for every shipped weapon and for bare hands, and 869.6 ms for the two `fast` daggers**, and its effective cycle was the longer of that floor and the profile cycle (W + A + R + 100 ms cooldown phase): unarmed, dagger, sword_1h and spear were capped by the floor, the slower classes were not. A click refused by the floor was dropped, not buffered (fact 13). That floor is the only reader of Python's `get_effective_attack_speed`, so AGI's +3% attack speed, title `attackSpeed` bonuses, the quicken buff and the `fast` tag all acted through it alone. Godot has no player-side cooldown anywhere in `scripts/` or `src/` (only `EnemyRuntime.CanAttack`, `:465-469`), so none of those reaches a player swing, and **today every item cycles at the unarmed 660 ms, faster than Python let any item swing.** This, not Python, is why the dagger dominates after the swap (§2.4).
46. **Some weapons damage far beyond their swing.** On every contact the orchestrator runs the item's effectTags through the certified executor with every live enemy available (`TagAttackOrchestrator.cs:153`, `:221`; `_orch.ActiveEnemies = _runtimes`, `CombatWorld.cs:428`), and the executor finds targets by the tags' geometry word (`EffectExecutor.cs:67`) at `tag-definitions.JSON`'s default ranges, because weapon `effectParams` are not threaded (D13): `inferno_blade` `[fire, cone, burn]` hits every enemy in an 8-tile, 60° cone from the player toward the struck target; `void_piercer` `[shadow, beam, weaken, pierce]` a 10-tile, 0.5-wide beam (`beam` outranks `pierce` in `geometry_priority`); `frostbite_hammer` `[ice, circle, freeze, knockback]` a 3-tile circle around the struck target; `lightning_chain_whip` `[lightning, chain, shock]` chains to 2 more targets, each within about 7.2 tiles of the last (the 5.0 default, raised 20% by each of the two lightning/chain synergy entries, `TagParser.cs:175-205`) (`TargetFinder.cs:92-124`). This is today's behaviour, gated on the swing first making contact, and this work does not change it. The authored values (`void_piercer` `beam_range` 12, `beam_width` 1.5; `frostbite_hammer` `circle_radius` 4; the whip's `chain_count` 3, `chain_range` 6) would change it again if O4 threads `effectParams`.
47. **The swing's ease moves first contact, and the re-split does not undo it.** `ResplitWindupMs` subtracts the travel time linearly, `windup − active × u` (`SweepSpec.cs:195-196`), while the player's swing is compiled with `EaseForArchetype(ArchetypeFor(tags))` (`CombatWorld.cs:1786-1788`), so the blade reaches `u` at `active × Shape⁻¹(u)`, not at `active × u` (`SweepTiming.Shape`, `:199-208`: In = u², Out = 1 − (1 − u)², InOut = smoothstep). **First contact equals the shipped windup only for the Linear ease** (the `physical`, `crushing`, `holy`, `arcane` and `earth` rows' `structure` archetype). The enemy path compiles with the default Linear ease (`CombatWorld.cs:2287-2289`) and keeps its contact time. `SweptCombatIntegrationTests.TheSwingStillLandsWhenItUsedTo` compiles with `FromAttack`'s default Linear (`:46`), so it cannot see this. Today, on the unarmed carrier, the drift is at most 28.7 ms (the In ease: daggers, `copper_spear`, `frostbite_hammer`); the swap's longer active windows raise it to as much as +89.8 ms (`frostbite_hammer`) and −31.9 ms (`inferno_blade`) at 1.5 tiles, and −45.5 ms for `inferno_blade` at 2.5 tiles. §2.2 announces it per item (D32).

---

## 1. Decisions

| # | Decision | Reason |
|---|---|---|
| D1 | **Reach source: the `WeaponProfiles` Radius column, one number per class.** It is read by a new function, `CombatGen.WeaponReach(class)`, and by nothing else. `item.Range`, `EquipmentManager.GetWeaponRange` and the `reach` tag are **not** read on the swing path. | This is the owner's instruction, read literally. Arc and timing live in the same row, so reach is balanced against them in one place, and a reach kept anywhere else would be the drifted second copy §16 warned about. `item.Range` was authored for 2D semantics, with no click gate, where staffs swung 9.8-tile arcs nobody balanced (fact 6). Content range would give 10-tile melee carriers. |
| D2 | **The values are the §2.1 table.** Unarmed stays at **1.8**. Dagger matches it at 1.8; sword_1h, axe and mace get 2.0; staff 2.2; sword_2h and hammer_2h 2.4; spear 2.8. Bow gets **10.0**, which is the arrow's travel. | Keeping 1.8 for bare hands keeps the parity trace bit-identical (fact 33). Python's 1.0 would shrink the punch from 2.60 to 1.80 tiles, an unannounced nerf the owner did not ask for (§12, O2). No weapon is shorter than a fist, so equipping one never costs reach. Spear is the longest melee because it was the only legitimate long melee in 2D. Bow 10.0 is Python's `baseRange`, unchanged. |
| D3 | **Additive path only.** `GenerateWeaponAttack`, `HitboxDefFromAttack`, `GetWeaponAttack`, `GetWeaponRange` and the orchestrator are not edited. The new code is `CombatGen.WeaponReach`, a new `PlayerStrike`/`PlayerStrikes` pair (§3.3), `SweepCompiler.FromProjectile`, a new `SweepContact.Point` (`SweepContact.Line` is not edited; only `Solve`'s routing of `SweepKind.Point` changes), the Core effect types, and additive kernel fields. | Python-parity goldens must stay green (fact 3, fact 23). A new behaviour is a new function. The kernel is not golden-tested against Python; its existing contacts are pinned instead by `UncappedCarriersAreUnchanged` (§6). **The arc kernel's rule, stated (W2-kernelfix, ~~decided on the owner's behalf pending review~~ owner: keep, review wpn-arc-kernel-tipfix, 2026-10-03; Appendix D, W2G1):** `SweepContact.Arc`'s first contact is the earliest u in [0, 1] at which the blade segment [inner, Radius] comes within rr (target radius + carrier radius) of the target's centre: u = 0 if the blade already does at the swing's first instant, otherwise the instant it reaches the near edge of the target's angular window, whose half-width is set by the part of the blade that touches first - its side, asin(rr / d), while the ray's tangent point lies on the blade; its tip, beyond that; the guard's inner end, inside it. `SweepTipContactTests` pins the rule against an independent closed-form reference; `UncappedCarriersAreUnchanged` was re-pinned on exactly the three arc lines the rule moved, and on nothing else. |
| D4 | **The click gate is built from the compiled strike:** `dist > strike.GateReach + target.HurtboxRadius + 0.5`. For an arc class `GateReach = Reach`, which is today's expression with `MeleeReach` replaced, bit-identical for bare hands. For the bow, `GateReach = MaxRange + HitboxRadius − 0.8`. **Air clicks stay ungated.** The air-swing hole is closed by bounding the carrier itself: no arc class may exceed `PlayerStrikes.MaxMeleeOuterReach = 4.0` tiles, which is a test. A second test pins the gate's purpose for every class: `GateReach + 0.5 ≤ OuterReach − 0.3` (a click the gate admits can always land). | A gate taken from the item (16 tiles for the longbow) would admit swings a 1.3-tile carrier can never land (fact 6). The bow's offset keeps its gate exactly 0.3 tiles inside its contact limit, as every arc's is today (fact 5). The arrow is the only long carrier, and it is meant to be long. |
| D5 | **Class resolution is `WeaponClass` as committed.** `warhammer` → `hammer_2h`; claimed-but-unresolved items (whip, buckler, fishing rods, sickle) → the **whole** unarmed row, reach included. | The resolver and the rig rows were authored together. Python sent warhammer to `mace` only because `hammer_2h` needed a `two_handed` tag that no content uses, so its `hammer_2h` and `sword_2h` were unreachable. An unresolved item swinging the unarmed arc at its own content range is the worst hazard in fact 6, so it takes unarmed reach too. |
| D6 | **The bow fires an arrow: a `SweepKind.Point` carrier compiled from Python's projectile numbers** (travel 10, speed 12, radius 0.3, 833.3 ms flight, non-piercing; fact 15). It is spawned at release from the player's position along the committed facing, in **both** F10 modes; if F10 cleared it mid-windup, nothing fires (never the 1.3-tile melee stub, §4.5 item 12). The projectile is generated from the item's **metadata** tags, so no shipped arrow pierces. The arrow carries **no strike identity** and draws no rig. The dormant `ProjectileSystem` stays unwired. **Its hit rule, stated:** an arrow hits only targets whose hurtbox height is within ±2.0 tiles (`CombatHeightGate`) of the archer's feet at release, and **terrain never blocks it** (fact 38): a target behind a ridge is hit, and a target more than 2 tiles up or down a slope is not, even when the click gate admitted the click. An air click aims at the ground point under the cursor (D27). | This is honest ranged combat on the kernel the game already trusts: the height gate, contact point and normal, the impact. It becomes tunnel-proof for moving targets too once the Point solve is corrected (D7c). The Python projectile is point-sampled, ignores height, and would be a second hit engine. Its coverage is certified against the Point carrier instead, for stationary AND approaching targets (§6). An arrow is not a limb (`LiveCarrierField` would draw a 10-tile bow, fact 17). The height rule is the melee rule, kept so one gate governs every player carrier; a terrain occlusion test would be new hit logic with no Python source (§11 item 2, O15). |
| D7 | **Three kernel rules, for Point and capped carriers.** (a) A carrier with `MaxTargets > 0` admits its remaining capacity in **contact order** (`ContactParam`, then `TargetId` ordinal), never registration order. (b) A `Point` carrier that has spent its capacity is **finished** that tick. (c) **A `Point` carrier hits a target whose circle overlaps the stretch the point swept this tick.** A new `SweepContact.Point` is `SweepContact.Line` verbatim except at one line: where Line returns no hit because its first-touch solve lies before `uPrev`, Point admits the target at `u = uPrev` when the far intersection `(proj + back) / Radius` is still `≥ uPrev − 1e-9`. `SweepSystem.Solve` routes `SweepKind.Point` to it; `SweepKind.Line` keeps `SweepContact.Line`. | (a) fixes fact 16 before anything depends on it: a non-piercing arrow must hit the nearer of two enemies. (b) An arrow that has hit stops flying. (c) fixes fact 14: the arrow is a point, not a shaft, so "the front passed the near edge last tick" is not a miss while the target still overlaps the stretch just flown. Replicated: 0 of Python's hits lost at closing speeds 1.0, 2.4 and 4.0 tiles/s (against 7.9-25.0% for the Line solve), and the stationary 0.05-tile grid gives results **identical to the Line solve in every cell**, so `SweepTests.FastProjectileCannotTunnelThroughATarget` and every existing contact are unchanged. None of the three rules can reach a carrier that existed before this work: nothing set `MaxTargets`, and no production code spawned a Point carrier (fact 14). Line skills (beams, thrusts) keep the Line solve on purpose: a Line carrier is a shaft from the caster, and its first-touch semantics are certified. |
| D8 | **The swing commits its facing at release.** A new `SweepSpec.HoldFacing` makes an owner-anchored carrier keep following the owner's **position** while keeping the **facing** it was re-seated with. The player's swing sets it. Clicks during the windup still re-aim the pending swing, as in Python. | This is Python parity (fact 12), and it closes the steering lever, which grows with active time (hammer 360 ms). The trace cannot see it, because no trace click lands in an active window (fact 33), so the bare-hand `FINAL` holds. |
| D9 | **One hand for the swing.** Class, reach, timing, tags, identity, rig, look, grade, base weapon damage, the hand multiplier and lifesteal all come from `mainHand`. `MainHandWeapon()` loses its `offHand` fallback. **No offhand attack is ported.** The orchestrator's on-hit enchantment loop still reads **both** hands (fact 10); it is golden-tested and is not edited. No play path can put an enchantment on an offhand item (enchanting does not exist in play, fact 22; only a shield fits `offHand`, fact 9), and the debug loadout refuses one (D23), so no build can produce an offhand proc the look does not show. | No shipped weapon can enter `offHand` (fact 9), so an offhand attack would have nothing to swing. The fallback made the swing and the damage disagree (fact 10). With a shield alone, the player now swings bare hands and draws no rig, which is what it hits as. `PlayerStrikes.Resolve` takes the item, not a slot, so an offhand attack later is one binding and one call. Procs are drawn from observation (D17), so even an offhand proc would draw honestly; only the blade's lent tint would miss it. |
| D10 | **A 200 ms input buffer on the click path only.** A click the state machine refuses is remembered for `BufferWindowMs = 200` (Python's constant). It fires on the first tick the machine is `Idle`, at the clicked enemy if it is still alive and inside the gate, otherwise at air along the remembered facing. A dead or out-of-reach target fires nothing. | The re-tune lengthens a cycle by up to 2.4× (hammer 1,560 ms), and silently dropped clicks then read as an unresponsive game. Python had a buffer with the same window (fact 13), narrower in practice than this one because its cooldown floor dropped earlier clicks (fact 45); this is a deliberate divergence (§11 item 12). It lives in `TryClickAction`, not `StartMeleeSwing`, so the trace, which scripts `StartMeleeSwing` directly and ignores input, cannot see it. Setting `BufferWindowMs = 0` disables it (§12, O6). |
| D11 | **Attack speed is not wired.** Every strike compiles with `attackSpeed = 1.0`. | It is 1.0 for every shipped weapon (fact 7). Wiring it would do nothing today and would quietly become a second re-tune the day the loader reads `statMultipliers`: the warhammer's `attackSpeed 0.75` scales all four phases including the cooldown (`CombatDataLoader.cs:101-104`), so its cycle would go from 1,560 to (600 + 360 + 500 + 100) / 0.75 = **2,080 ms**, the same cycle definition §2.1 uses (§12, O5). |
| D12 | **No tags go into the loader.** `GetWeaponAttack(class, 0, reach, 1.0, null)`, and the arrow is generated with `CombatGen.GenerateProjectileFromTags` directly, not through `GetProjectile`. | Both loader caches drop tags from the key, so the first caller's tags would win for every later weapon of the same class (`CombatDataLoader.cs:330-342`, `:393-403`). Nothing on the player path reads `AttackDefinition.Tags`, so passing none changes nothing and removes the trap. |
| D13 | **Damage per hit is unchanged; damage per SECOND is not, and that is announced.** `10.0` becomes one named constant in Core, `PlayerStrikes.SwingBaseDamage`, read at the two swing sites, the arrow, and the §2.4 test. Weapon `effectParams` (`baseDamage`, `cone_range`, `beam_range`, burn numbers) are still not threaded. Because per-hit damage stays `10 + weapon damage × hand` while the cycle now varies 540-1,560 ms with no cooldown floor under it, **the weapon ranking inverts**: a tier-3 dagger out-damages every tier-3 heavy weapon per second (§2.4). Python did not rank them so (§2.4, "Python, like for like"). That is stated in the announcement and the commit message, and O4 (damage base) and O16 (the cooldown floor) are explicit owner questions coupled to O1. | The owner approved arc, timing and reach, not damage. Python's timing table was balanced together with two things this port lacks: its per-weapon `effectParams.baseDamage` (18 for `copper_dagger`, 45 for `iron_warhammer`, 60 for `frostbite_hammer`), and a per-hand cooldown floor of 1,000 ms (870 ms for `fast` items) that capped every class whose cycle is shorter: unarmed, dagger, sword_1h and spear (fact 45). With both, Python's `frostbite_hammer` out-damaged `mithril_dagger` 116.7 to 98.3 per second. Shipping the timings without either is a decision, not a neutral default. Making that decision is outside this approval; announcing its consequence is not. |
| D14 | **The strike identity carries the class attack's own numbers:** `DamageMult`, `ShippedWindupMs` (pre-resplit), `ActiveMs` and `RecoveryMs` from `strike.Attack`. The false comment (fact 18) is replaced. | The band, edge speed, front width and fade then describe the swing that actually runs. |
| D15 | **Look = the weapon's damage tags + its enchantments' lent elements**, appended after the weapon's own tags, de-duplicated. It goes **only** to `SweepSpec.VisualTags`, to `SpawnSweep`'s tags and, in the static (F10) path, to the wedge's colour. `DamageContext` tags and the ease keep reading `MeleeTags()`. The damage number reads the look, as skill numbers already do. The static path shows the lent element on its wedge only: it has no contact point, so it draws no impact and no procs, as today (§11 item 13). | Enchantment words in the damage tags would auto-apply statuses (damage). In the ease, they would move contact timing (fact 20). Rank argmax then makes a fire-aspect iron sword read as fire, as `visual-rows.json` intends (fact 21). The weapon's own tags go first, so on a tie the weapon wins and the enchantment shows through its procs instead. The number's colour is §12, O8. |
| D16 | **`weapon-fx.json` has one row per weapon-applicable enchantment effect type, with one field, `lendsElement`, plus an `enchantmentOverrides` map keyed by enchantment id (shipped empty).** A test checks the type rows, in both directions, against every weapon-applicable enchantment the game can load (base recipes plus every installed update, fact 44). **A lent element must agree with the proc its mechanic really produces:** `LentElementAgreesWithTheObservedProc` runs every weapon-applicable enchantment through the real orchestrator (`WeaponFxProbe`, §3.3), reads the status it actually applied, and requires the lent element's visual row and that status's row to be one colour family (same `archetype`, and hue distance ≤ 64 in RGB). A mismatch fails naming both words; the fix is one `enchantmentOverrides.<id>.lendsElement: false` row, or a mechanic that honours the element. `chain_damage` lends nothing, because its mechanic does not exist in Core (fact 23). | This is the owner's "at most one data row": a new type is one row; a new enchantment of an existing type is nothing when the mechanic honours its element and one override row when it does not, and the test refuses to build until that row exists. Lending `effect.element` raw would be the exact lie D16 exists to prevent: the mechanic maps every element but fire, poison and bleed to burn (fact 23), so a holy DoT would read holy and proc orange. The shipped pairs pass: fire → burn (identical rows), poison → poison (identical), frost_touch's ice (`frost`) → slow (both `deliberate`, hue distance 55.9). Lightning → burn fails (hue distance 121.8), as it must. An override per enchantment, not an element allow-list per type, because an allow-list would be a second copy of the orchestrator's mapping that only content can check. |
| D17 | **On-hit procs are drawn from observed outcomes.** `HitOutcome.Between` compares the target's status snapshot, the attacker's health and the target's knockback timer before and after the certified call. It yields `status:<id>` (added, refreshed or stacked), `heal` and `knockback`, in that order, deterministically. A weapon hit draws up to `maxOutcomesPerHit` small bursts through `ImpactBurst` at Ambient priority, **where and when they cannot merge with the impact**: contact-kind bursts stack above the target's drawn top (its body apex, else the sprite's 1.9, the rule the damage number already uses), and each kind starts `delayMs` after the hit (90 ms, after the impact's flash phase). The heal burst plays at the player's hands, so it is in view in first person. Procs draw only while the shared Ambient/BodyDetail ceiling keeps `procBudget` headroom free for impacts (D28). | Re-deriving "DoT only if the target is still alive; lifesteal always" in a second place is the drifted-copy failure, and making the orchestrator report procs would edit a golden-tested function (fact 23). Observation is right by construction. It covers weapon effectTags (blood_reaver's bleed, frostbite_hammer's knockback) as well as enchantments, and it draws nothing for mechanics that do not exist (chain). |
| D18 | **Grade is amplitude only.** Impact scale = tier × rarity × quality factors. Ornament bonus = rarity + quality bonuses, capped at 2. The bonus is added only to an ornament the material already sheds, and the total never exceeds `OrnamentMax` (4). Grade never changes hue, shape, motion or structure. **One rarity vocabulary:** `SkillGrammar`'s private `RarityRank` moves into Core as `Game1.Core.Vfx.Rarity` (`Words`, `Rank`), `SkillGrammar` delegates to it unchanged, and `grades.rarity` must carry exactly `Rarity.Words` (common, uncommon, rare, epic, legendary, mythic; a test). | Element owns identity, and amplitude is the only channel left that does not fight it. **This deliberately differs from skills**: `SkillGrammar` makes rarity structure, adding a bind layer at epic and above (fact 39). A weapon rig cannot, because the rig's `StructureKey` must stay grade-free for the ATTACKFX ≥ 9 of 10 distinctness gate to mean "ten classes", not "ten grades". `StructureKey` excludes ornament count, so distinctness cannot move (fact 28). Sharing `Rank` means skills and weapons can never disagree about what a rarity word is. |
| D19 | **The player's arrow draws the last `playerArrow.trailMs` (150 ms) of its travel** as a streak at its **hit width** (0.6 tiles): 1.80 tiles long, an aspect of 3:1, not a shaft from the bow. Its motes ride that streak. The rule applies only to a Point carrier with `WeaponFx = true`; any other Point carrier (none exists) keeps today's drawing, and its trail belongs in its own system's config the day it exists. | The carrier is the hit; the renderer draws the hit region (theory §17). How much of the past to show is a presentation choice, so it lives in data. 75 ms gave 0.9 × 0.6 tiles, a 1.5:1 blob, not a streak. Scoping it to the weapon flag keeps a player-weapon config file from silently styling a future enemy or skill projectile. An arrow that looks like an arrow is the 3D model's job, which is exempt. |
| D20 | **The hands follow the swing's own timings:** wind up over the windup, strike over the active window, settle over the recovery. The skill-cast call keeps the fixed tween. | Fact 30. With a 600 ms windup the old tween finishes before the blade appears. |
| D21 | **The advanced tooltip shows the swing it describes:** reach, arc and cycle from `PlayerStrikes`, or the arrow's range and cycle for a bow, and a plain note for an item that swings as bare hands. "Range {eq.Range}" goes. | Fact 31. This is also the change's announcement to the player. |
| D22 | **`WEAPON_FX=0` disables the whole presentation layer:** look lending, procs and grade. The gameplay swap has its own, separate switch, `WEAPON_PROFILES=0` (D31). | It is the A/B that proves wave 3 is presentation only (§5). Keeping the two switches apart means a playtester can compare the old and new swings with or without the effects. |
| D23 | **Debug loadouts** (`WEAPON_LOADOUT`, `COMBAT_TRACE_WEAPON`) assign `mainHand`/`offHand` directly and apply enchantments from `RecipeDatabase`. They are the only production callers of `ApplyEnchantment`. They **refuse** an enchantment on an `off:` entry, and any enchantment whose recipe's `applicableTo` excludes the item (`CanApplyEnchantment(null, recipe.ApplicableTo)`), each with an error naming the entry. | Requirements block most weapons for a fresh character (fact 32), and enchanting does not exist in play (fact 22). Without a debug path, the effects would ship unverified by play. `ApplyEnchantment` has no applicability check (fact 10), so without the refusal the debug path could build a state play never produces (a burning shield the look cannot show). |
| D24 | **Wave order isolates the sim change.** Wave 1 (1A, 1B, 1C) is inert Core and renderer seams, so no `FINAL` moves. W2a-i is the hold, one hand, the buffer and the hands, so no `FINAL` moves. W2a-ii is the swap, so only the weapon arms move, and with `WEAPON_PROFILES=0` none does (D31). Wave 3 is the effects, so no `FINAL` moves. | Each claim is checked by the trace at its own commit (§5), so a surprise localises to one diff. |
| D25 | **No player windup visual.** The player still draws nothing until release. | That is weapon design (anticipation poses on screen for the player), which the owner deferred. One consequence: the authored `weapon:bow` draw gesture has no live carrier in play. It joins `weapon:unarmed`, which already has none (`ProvingGround.cs:784-789`), and is measured in ATTACKFX and browsed in ProvingGround (§11, item 3). |
| D26 | **`weapon-fx.json` follows the `attack-rigs.json` and `vfx-limits.json` posture.** Built-in defaults identical to the shipped file, one warning when the file is missing or unparseable, and a test that the defaults equal the file. The keys `metadata` and `why` are prose: ignored silently at every level, never a notice. | There are about 40 numbers, too few to justify a strict-load mode (contrast the body spec's D20), and the test removes the drift risk. A prose key that warned on every boot would teach everyone to ignore the warning channel. |
| D27 | **An air click with a projectile class aims at the ground point under the cursor:** the camera ray's intersection with the horizontal plane at the player's feet, `atan2` from the player to it. When the ray points at or above the horizon (`dir.Y > −1e-3`), the intersection is behind the camera, or it lies within 0.5 tiles of the player, the ray's heading is used, as today. Arc classes keep the ray's heading. | Fact 37: a 10-tile arrow needs the point the player meant, not the camera's heading. The plane at the archer's feet matches the arrow's own flight (a horizontal line at release height, D6), and it needs no terrain march. It is input mapping on the click path, which the trace ignores, so no `FINAL` can move. |
| D28 | **Procs keep headroom for impacts.** `WeaponProcFx` draws a proc burst only while `VfxBudget.Room(Priority.Ambient)` leaves more than `procBudget.live` (24) live slots and more than `procBudget.perFrame` (8) per-frame slots under the shared Ambient/BodyDetail ceiling. `Room` is a new read-only accessor computed from the same limit expression `ReserveImpl` (behind `Take`) and `RequestImpl` use (extracted into one private `Limits`). `ImpactBurst.Play` returns whether it was granted, so `WeaponProcFx.Play` returns the bursts actually drawn and refused. | Fact 29: there is no rung between Ambient and BodyDetail, so "procs are refused first" was untrue; first come, first served, a proc could take the slot a later impact needed. Headroom is the smallest change that makes the promise true without touching any existing reservation's semantics. A per-frame cap counted by `WeaponProcFx` itself would need a frame index; reading the arbiter's own per-frame room needs none. |
| D29 | **`WEAPON_SELFTEST` runs on an isolated arena.** It refuses to start with `COMBAT_TRACE=1` or `WEAPON_PROFILES=0`. Before its first arm it clears every carrier, static hitbox and streamed enemy, holds the sandbox restock, picks a probe heading whose terrain is flat within ±0.25 tiles out to 12 tiles, and spawns only its own probe targets. **Every probe target stands more than 1.5 tiles from the player**, beyond every enemy's hard-coded attack range (fact 36). At the start of every tick it re-pins each target's position and health, sets its AI state to `Idle` and holds its attack cooldown high; within the tick the AI may legitimately flip to `Chase` after a hit, but it can never reach `Attack`. It measures "damaged" inside `ApplyPlayerHit`, per probe target id, never by reading health after the pin. A probe target that dies or arms an attack (an attack phase other than idle, a pending enemy sweep, or a live carrier it owns), or a heading that cannot be found, is a FAIL, never a pass. | Fact 42: the live sandbox restocks, roams and pins health, so the checks could pass or fail for reasons unrelated to the code (a roaming enemy intercepting an arrow, another enemy's outcomes overwriting the proc probe's, a height miss posing as a reach miss). A pin cannot hold the AI for a whole tick: a hit sets `Chase` (`aggroOnDamage`, `EnemyRuntime.cs:184-188`), and the same tick's `UpdateAi` (`CombatWorld.cs:3074`, after the hook) turns `Chase` into `Attack` at ≤ 1.5 tiles (`EnemyRuntime.cs:346-352`), so distance is what keeps a probe target from swinging. |
| D30 | **The rig key is computed in Core, once.** `PlayerStrikes.RigKey(strike, itemType, subtype)` holds the three-branch rule now in `StartMeleeSwing` (`:1805-1822`): bare hands `""`, resolved `"weapon:" + Class`, claimed-unresolved `"weapon:" + rejectedWord`. `AttackRig.WeaponKey` delegates to `PlayerStrikes.WeaponKeyPrefix`. `CombatWorld` and ProvingGround's alarm probes both call `RigKey`. | ProvingGround's alarm probes hold a hand copy of the block that calls itself "a liability" (fact 35), and a test could otherwise only assert a re-derivation that cannot fail. One engine-free function is what the game and the tests both run. |
| D31 | **The swap has its own flag, beside `SweptAttacksEnabled`.** `public static bool WeaponProfilesEnabled = global::System.Environment.GetEnvironmentVariable("WEAPON_PROFILES") != "0";` sits next to `SweptAttacksEnabled` (`CombatWorld.cs:133`) and lands with the swap (W2a-ii). When it is false, play swings `PlayerStrikes.Unswapped(resolved, loader)`: the whole unarmed row (attack, reach 1.8, gate, no projectile) carrying the resolved strike's `Claimed` and `Resolved`. The rig key is still taken from the resolved strike, so every item, the bow included, swings, gates and draws exactly as it does before this change. `CurrentStrike()`, `StartMeleeSwing`, the air-click aim (D27) and the tooltip (W3c) honour it. ATTACKFX and ProvingGround browse the class rows regardless, because they are catalogues, not play. `WEAPON_SELFTEST` refuses to run with it off. It does not revert W2a-i (the hold, one hand, the buffer and the hands), which moves no `FINAL`. The trace header prints `profiles=<on\|off>` (§4.7 item 3). | Attack spec §16 required the swap to land "as its own commit, behind its own flag beside SweptAttacksEnabled, with its own parity test", and rev 2 dropped the flag without saying so. O1, O4, O14 and O16, and §11 items 1 and 14, all wait on a playtest, and a playtest needs old and new reach, arc and timing (and the melee bow against the arrow) in one build. Without the flag, a regression found in play could be backed out only by reverting W2a-ii, which W3a builds on. The flag is proved to revert the sim: §5.2 requires A1-A11 with `WEAPON_PROFILES=0` to equal W0. |
| D32 | **The ease keeps choosing where first contact falls inside the active window, and that is announced, not corrected.** The swing still compiles with its tags' ease, through one Core helper, `PlayerStrikes.SwingEase(tags, rows)`, which `StartMeleeSwing` and the tests both call, and the re-split stays linear. §2.2 types each shipped item's first contact at 1.5 tiles at its real ease, and `EveryShippedSwingLandsWhenAnnounced` asserts it (§6). | Fact 47. Restoring time-to-contact invariance by inverting the ease inside the re-split would be a second gameplay change. It would move every eased item's contact, including the unresolved whip and sickle that §2.2 promises are unchanged and the sickle's A9 trace arm, so it is offered as O17 instead. Announcing keeps this change to what the owner approved (arc, timing, reach) and makes the test certify the swings players actually make, not a Linear path that only `iron_warhammer` and bare hands swing. |

---

## 2. The gameplay change, announced

This is a balance change and is labelled as one. **Gameplay** means arc, reach, the four timings (and therefore swings per second and **damage per second**, §2.4), the per-weapon re-split and where each item's ease puts first contact (§2.2, D32), the bow becoming ranged (with its hit rule and its air-click aim, §2.3), the facing lock, the input buffer, and what all of that does against enemies that still reach only 1.5 tiles (§2.5). **Not gameplay:** damage per hit (fact 11), tags, defence, loot and EXP. A shield in `offHand` with an empty `mainHand` changes only what is drawn. **Unchanged, and stated so nobody reads the table as the whole story:** the tag-geometry reach some items already have on every contact (fact 46). **The lever:** `WEAPON_PROFILES=0` swings every item as it does before this change, in the same build (D31).

### 2.1 Per class

Before this change every class swings the unarmed row: **34.75° subtended, outer reach 2.60 tiles, 200/160/200 ms plus a 100 ms cooldown = 660 ms cycle, click gate 2.70 tiles at hurtbox 0.4.** After it:

| Class | Radius (new column value) | Outer reach (0.8 + r) | Subtended arc | Windup / active / recovery / cooldown (ms) | Cycle (ms) | Swings/s vs today | Click gate (h 0.4) | Contact limit dead ahead (h 0.4) | Windup after re-split at 1.5 tiles | Band |
|---|---|---|---|---|---|---|---|---|---|---|
| unarmed | 1.8 | 2.60 | 34.75° | 200/160/200/100 | 660 | 1.00× | 2.70 | 3.00 | 191.2 | Flick |
| dagger | 1.8 | 2.60 | 17.32° | 160/120/160/100 | 540 | 1.22× | 2.70 | 3.00 | 160.0 | Flick |
| sword_1h | 2.0 | 2.80 | 39.47° | 300/200/240/100 | 840 | 0.79× | 2.90 | 3.20 | 278.4 | Swing |
| axe | 2.0 | 2.80 | 46.74° | 400/240/360/100 | 1100 | 0.60× | 2.90 | 3.20 | 359.4 | Swing |
| mace | 2.0 | 2.80 | 35.85° | 440/260/400/100 | 1200 | 0.55× | 2.90 | 3.20 | 422.2 | Swing |
| staff | 2.2 | 3.00 | 22.03° | 400/240/320/100 | 1060 | 0.62× | 3.10 | 3.40 | 400.0 | Swing |
| sword_2h | 2.4 | 3.20 | 56.77° | 500/300/400/100 | 1300 | 0.51× | 3.30 | 3.60 | 431.7 | Swing |
| hammer_2h | 2.4 | 3.20 | 56.77° | 600/360/500/100 | 1560 | 0.42× | 3.30 | 3.60 | 518.1 | Heave |
| spear | 2.8 | 3.60 | 11.67° | 360/200/300/100 | 960 | 0.69× | 3.70 | 4.00 | 360.0 | Swing |
| **bow** | 10.0 (travel) | arrow, 10.00 travel (10.30 with its radius) | — (straight; its release stub, never in play, is 11.52°) | 600/100/400/100 | 1200, plus 833.3 ms flight | 0.55× | 10.40 | 10.70 | no re-split | Heave (stub rig only; the arrow carries no identity in play) |

- Inner radius is 0 for every arc class, because r ≥ 0.8.
- "Windup after re-split" is `SweepTiming.ResplitWindupMs` at a target 1.5 tiles away (centre) with hurtbox 0.4. Dagger, staff and spear get no shortening at 1.5 tiles: their arcs are narrow enough that the centre parameter is 0 (which is why `TheSharedAttackDefinitionIsNeverMutated` probes at 2.0 tiles with a 0.05 hurtbox instead, §6). The column, and the Band column for the nine arc classes, are asserted by `EveryClassMatchesTheAnnouncedTable`. The bow's two cells are not: its Band is that of `DumpAttackRigs`' stub identity (§4.5 item 14), and the arrow builds no identity (D6).
- **First contact is that re-split windup plus `active × Shape⁻¹(u)`**, which equals the class's shipped windup only for the Linear ease (fact 47). Each shipped item's real first contact, at its own ease, is in §2.2.
- The arrow is released at the end of the 600 ms windup, from the player's position, and reaches a target d tiles away (centre) `1000 × (d − 0.3 − h) / 12` ms later. **The bow's swing state machine is Idle 1,200 ms after the click, before an arrow fired at the edge of its range lands** (about 1,429 ms after the click at d = 10.65, h 0.4). The arrow is a carrier, not a phase: it keeps flying after the machine is Idle, and the next shot can be loosed while it does.
- Damage per hit is unchanged, so damage per second scales with the "Swings/s" column; §2.4 gives the result per shipped item. A 2-hander's hand multiplier (+20%, `WeaponTagModifiers`) still applies, as it does today.
- **"Contact limit dead ahead" is the kernel's exact limit, at every hurtbox size, since W2-kernelfix** (Appendix D, W2G1). Before that fix the column was false in the kernel for a target the blade's TIP reaches first: the arc solve took first contact from an infinite ray's tangent, and when that angle fell before the swing's start it answered "no hit" although the tip then swept through the target. Inside this column that cost the spear 3.75-3.93 tiles at h 0.4, and at h 0.8 the dagger (3.27-3.39), the staff (3.51-3.79) and the spear (4.30-4.39); inside the click gate it cost bare hands golem_stone (3.05-3.21) and every tier-4 size, and sword_1h, axe and mace the tier-4 sizes. `SweepTipContactTests.AClickTheGateAdmitsAlwaysLands` now runs D4 on the real kernel for every class and every shipped enemy size.
- Neither today's cycle nor the new ones has a cooldown floor under it. Python capped every click at 1,000 ms (870 ms for `fast` items, fact 45), which Godot never ported; O16 asks whether to port it.

### 2.2 Per shipped item

"First contact" is the ms from the accepted click to the first touch on a target 1.5 tiles away (centre) with hurtbox 0.4, at the item's own ease (fact 47, D32): the re-split windup plus `active × Shape⁻¹(u)`. The figure in brackets is its offset from the class's shipped windup, which is where Python landed every blow. "Today" is the same item on the unarmed carrier it swings now. `EveryShippedSwingLandsWhenAnnounced` asserts the "after" figures (§6).

| Item | File | Class | After | Ease (winning row) | First contact at 1.5 tiles: today → after (ms) |
|---|---|---|---|---|---|
| iron_shortsword, steel_longsword | smithing-2 | sword_1h | sword_1h row | Out (`slashing`) | 195.7 → **289.5** (−10.5) |
| blood_reaver | Update-1 | sword_1h | sword_1h row | InOut (`bleed`) | 214.0 → **319.2** (+19.2) |
| inferno_blade | Update-1 | sword_2h | sword_2h row (the only sword_2h item) | Out (`fire`) | 195.7 → **468.1** (−31.9; −45.5 at 2.5 tiles) |
| copper_dagger, mithril_dagger | smithing-2 | dagger | dagger row | In (`piercing`) | 228.7 → **160.0** (0.0) |
| steel_battleaxe | smithing-2 | axe | axe row | Out (`slashing`) | 195.7 → **380.6** (−19.4) |
| — | — | mace | **no shipped item reaches mace** (both mace-typed items are warhammers) | | |
| iron_warhammer | smithing-2 | hammer_2h | hammer_2h row (Python swung it as mace: 440/260/400, 2.5 range) | Linear (`crushing`) | 200.0 → **600.0** (0.0) |
| frostbite_hammer | Update-1 | hammer_2h | hammer_2h row | In (`frost`) | 228.7 → **689.8** (+89.8) |
| copper_spear | smithing-2 | spear | spear row (its `reach` tag is not read, D1) | In (`piercing`) | 228.7 → **360.0** (0.0) |
| void_piercer | Update-1 | spear | spear row (content range 10 is not read for the swing, D1; its beam reaches 10 tiles on contact anyway, fact 46) | InOut (`shadow`) | 214.0 → **360.0** (0.0) |
| fire_crystal_staff | smithing-2 | staff | staff row (content range 8 is not read, D1) | Out (`fire`) | 195.7 → **400.0** (0.0) |
| composite_longbow, pine_shortbow | smithing-2 | bow | arrow (content ranges 15 and 10 are not read; Python ignored them too, fact 15) | — (the arrow is Linear) | 228.7 → **666.7** (600 windup + 66.7 ms flight) |
| lightning_chain_whip | Update-1 | claimed, unresolved | **unchanged**: the unarmed row, magenta miss rig (pinned by `WeaponClassTests`) | Out (`shock`) | 195.7 → 195.7 |
| steel_sickle | smithing-2 | claimed, unresolved | **unchanged**: the unarmed row, magenta miss rig | Out (`slashing`) | 195.7 → 195.7 |
| bamboo/reinforced/mithril/worldtree fishing rods | smithing-2 | claimed, unresolved | **unchanged**: the unarmed row, magenta miss rig | Linear (`physical`) | 200.0 → 200.0 |
| (bare hands) | — | unarmed | unchanged | Linear (`physical`) | 200.0 → 200.0 |
| iron_round_shield | smithing-2 | (offHand) | never swung. With an empty mainHand the player swings bare hands: unchanged mechanically; it no longer draws the buckler miss rig (D9) | | |
| copper→mithril axes and pickaxes | tools-1 | (axe/pickaxe slots) | never swung, unchanged | | |

- Contact at 0.0 for the daggers, spears and staff is not the ease being harmless: at 1.5 tiles their narrow arcs put a dead-ahead target at `u = 0`, where every ease agrees. Further out the eased ones drift too (at 2.5 tiles `fire_crystal_staff` lands 9.6 ms early).
- **Reach beyond the carrier, unchanged by this work (fact 46).** On every contact `inferno_blade` also hits every enemy in an 8-tile, 60° cone from the player; `void_piercer`, along a 10-tile, 0.5-wide beam; `frostbite_hammer`, in a 3-tile circle around the struck target; `lightning_chain_whip` chains to 2 more targets, each within about 7.2 tiles of the last. For these four the "After" column is the carrier, which decides whether that first contact happens at all. It is not the whole of what they hit.

### 2.3 Facing, buffer, one hand, the arrow's rules

- **Facing lock (D8).** A click during the active window no longer steers the blade. A click during the windup still re-aims it (Python did the same, fact 12).
- **Input buffer (D10).** A click refused because a swing is in flight fires on the first Idle tick, if it was made within the last 200 ms.
- **One hand (D9).** The swing, its look and its base damage and lifesteal come from `mainHand`. The orchestrator's on-hit enchantments still read both hands (fact 10), which no play path can reach.
- **The arrow's hit rule (D6).** An arrow hits only targets within ±2.0 tiles of the archer's release height, and is not blocked by terrain. A click the gate admits on a target more than 2 tiles up or down a slope is loosed and misses.
- **Air-click aim (D27).** With a bow, a click on empty ground aims at the ground point under the cursor. Every other class keeps the camera ray's heading.

### 2.4 Damage per second per shipped item

**Damage per hit does not change, so the ranking by damage per second inverts.** Per hit below is `PlayerStrikes.SwingBaseDamage (10) + weapon damage × hand multiplier` (weapon damage is the mean of `EquipmentItem.GetActualDamage()` with `statMultipliers.damage` applied, `EquipmentDatabase.cs:66-86`; hand multiplier `WeaponTagModifiers.GetDamageMultiplier`: 2H ×1.2, versatile ×1.1 with no offhand). **The table is the neutral case:** STR 0, INT 0, no titles, no skill buffs, no crit, before the target's defence, against an enemy with Defense ≤ 10, and DPS against the primary target only. STR, titles, the enemy multiplier and skill buffs multiply every row alike, but four factors do not (`TagAttackOrchestrator.cs:164-202`): `precision` adds +10% crit chance to `copper_dagger`, `mithril_dagger` and `composite_longbow` (`WeaponTagModifiers.cs:29`); `crushing` adds +20% against an enemy with Defense > 10 and `armor_breaker` 25% armour penetration, both on `iron_warhammer` alone (`TagAttackOrchestrator.cs:176-177`, `:199-200`); INT multiplies only a swing with an elemental tag, which is `inferno_blade`, `fire_crystal_staff`, `frostbite_hammer`, `void_piercer` and `lightning_chain_whip` (`:191-197`); and the four items of fact 46 also hit other enemies in a crowd. So against armoured enemies `iron_warhammer`'s deficit is smaller than typed, and the daggers' lead is larger. Today every item swings the 660 ms unarmed cycle; after, the class cycle of §2.1. Cycles are nominal: at 1.5 tiles the re-split shortens a wide class's cycle by up to 82 ms, which raises its figure by at most 5.5%.

| Item | Tier | Class after | Per hit | DPS today (660 ms) | Cycle after (ms) | DPS after | Change | Python `effectParams.baseDamage` | DPS after, if O4 adopts Python's base |
|---|---|---|---|---|---|---|---|---|---|
| `iron_shortsword` | T1 | sword_1h | 19.4 | 29.3 | 840 | 23.0 | 0.79× | 30 | 46.8 |
| `steel_longsword` | T2 | sword_1h | 33.7 | 51.0 | 840 | 40.1 | 0.79× | 40 | 75.8 |
| `blood_reaver` | T4 | sword_1h | 93.5 | 141.7 | 840 | 111.3 | 0.79× | 42 | 149.4 |
| `inferno_blade` | T4 | sword_2h | 155.0 | 234.8 | 1300 | 119.2 | 0.51× | 50 | 150.0 |
| `copper_dagger` | T1 | dagger | 17.0 | 25.8 | 540 | 31.5 | **1.22×** | 18 | 46.3 |
| `mithril_dagger` | T3 | dagger | 53.5 | 81.1 | 540 | **99.1** | **1.22×** | 42 | 158.3 |
| `steel_battleaxe` | T2 | axe | 35.9 | 54.3 | 1100 | 32.6 | 0.60× | 50 | 69.0 |
| `iron_warhammer` | T2 | hammer_2h | 56.2 | 85.2 | 1560 | 36.0 | 0.42× | 45 | 58.5 |
| `frostbite_hammer` | T3 | hammer_2h | 90.0 | 136.4 | 1560 | **57.7** | 0.42× | 60 | 89.7 |
| `copper_spear` | T1 | spear | 20.5 | 31.0 | 960 | 21.3 | 0.69× | 25 | 36.9 |
| `void_piercer` | T4 | spear | 101.5 | 153.8 | 960 | 105.7 | 0.69× | 45 | 142.2 |
| `fire_crystal_staff` | T3 | staff | 43.6 | 66.0 | 1060 | **41.1** | 0.62× | 45 | 74.1 |
| `pine_shortbow` | T1 | bow | 21.4 | 32.4 | 1200 | 17.8 | 0.55× | 20 | 26.2 |
| `composite_longbow` | T2 | bow | 35.8 | 54.2 | 1200 | 29.8 | 0.55× | 35 | 50.7 |
| `lightning_chain_whip` | T3 | unarmed (unresolved) | 50.0 | 75.8 | 660 | 75.8 | 1.00× | 40 | n/a (swings as bare hands) |
| `steel_sickle` | T2 | unarmed (unresolved) | 10.0 | 15.2 | 660 | 15.2 | 1.00× | 22 | n/a (swings as bare hands) |

**The inversions, named.** After the change `mithril_dagger` (T3, 99.1) out-damages every other tier-3 weapon per second, `frostbite_hammer` (57.7) by 1.7× and `fire_crystal_staff` (41.1) by 2.4×, and comes within 7% of the tier-4 `void_piercer` (105.7). Every two-hander loses about half its damage per second (0.42-0.55×); the daggers gain 22%, and their `precision` tag widens the gap further. **Python's base damage alone would narrow the gap, not close it:** with it (last column) `mithril_dagger` is 158.3 against `frostbite_hammer` 89.7. `PlayerStrikeTests.DamagePerSecondMatchesTheAnnouncedTable` pins this table, and the W2a-ii commit message carries it beside §2.1.

**Python, like for like.** The comparison above leaves out Python's per-hand cooldown floor (fact 45), and that floor, not the base damage, is what kept Python's dagger in check. Python's effective cycle was the longer of the profile cycle and the floor (1,000 ms; 869.6 ms for the `fast` daggers), on Python's own class map (warhammers as mace, `inferno_blade`, the whip and the sickle as sword_1h, `game_engine.py:4042-4078`). Computed from the ported formulas, not measured in Python, at AGI 0. The last two columns are Godot after this change if the owner also ports the floor (O16), alone and together with O4. None of these columns is asserted by a test: they are reference, not behaviour.

| Item | Python class | Profile cycle | Floor | Python effective cycle | Python per hit (its base + weapon damage) | **Python DPS** | After + O16 (cycle) | After + O16 + O4 |
|---|---|---|---|---|---|---|---|---|
| `iron_shortsword` | sword_1h | 840 | 1000 | 1000 | 39.4 | 39.4 | 19.4 (1000) | 39.4 |
| `steel_longsword` | sword_1h | 840 | 1000 | 1000 | 63.7 | 63.7 | 33.7 (1000) | 63.7 |
| `blood_reaver` | sword_1h | 840 | 1000 | 1000 | 125.5 | 125.5 | 93.5 (1000) | 125.5 |
| `inferno_blade` | sword_1h | 840 | 1000 | 1000 | 195.0 | 195.0 | 119.2 (1300) | 150.0 |
| `copper_dagger` | dagger | 540 | 870 | 870 | 25.0 | 28.8 | 19.6 (870) | 28.8 |
| `mithril_dagger` | dagger | 540 | 870 | 870 | 85.5 | **98.3** | 61.5 (870) | 98.3 |
| `steel_battleaxe` | axe | 1100 | 1000 | 1100 | 75.9 | 69.0 | 32.6 (1100) | 69.0 |
| `iron_warhammer` | mace | 1200 | 1000 | 1200 | 91.2 | 76.0 | 36.0 (1560) | 58.5 |
| `frostbite_hammer` | mace | 1200 | 1000 | 1200 | 140.0 | **116.7** | 57.7 (1560) | 89.7 |
| `copper_spear` | spear | 960 | 1000 | 1000 | 35.5 | 35.5 | 20.5 (1000) | 35.5 |
| `void_piercer` | spear | 960 | 1000 | 1000 | 136.5 | 136.5 | 101.5 (1000) | 136.5 |
| `fire_crystal_staff` | staff | 1060 | 1000 | 1060 | 78.6 | 74.2 | 41.1 (1060) | 74.2 |
| `pine_shortbow` | bow | 1200 | 1000 | 1200 | 31.4 | 26.2 | 17.8 (1200) | 26.2 |
| `composite_longbow` | bow | 1200 | 1000 | 1200 | 60.8 | 50.7 | 29.8 (1200) | 50.7 |
| `lightning_chain_whip` | sword_1h | 840 | 1000 | 1000 | 80.0 | 80.0 | 50.0 (1000) | 80.0 |
| `steel_sickle` | sword_1h | 840 | 1000 | 1000 | 22.0 | 22.0 | 10.0 (1000) | 22.0 |

- **Python did not put the dagger first.** In Python `frostbite_hammer` (116.7) out-damaged `mithril_dagger` (98.3) per second by 1.19×. The dagger leads in Godot because Godot has no floor: today every item already cycles at 660 ms, and after the swap the dagger cycles at 540.
- **No single owner decision restores Python's order for that pair.** O4 alone leaves the dagger 1.76× ahead (158.3 against 89.7). O16 alone narrows the gap from 1.72× to 1.07× (61.5 against 57.7). O16 and O4 together leave it at 1.10× (98.3 against 89.7). Python's order returns only with O16, O4 and O3 (the warhammers as mace: `frostbite_hammer` 140 per 1,200 ms = 116.7).
- Bare hands cycled at 1,000 ms in Python, against Godot's 660 ms before and after this change.

Whether to ship the timings without Python's damage half and without its floor is owner decisions **O4** and **O16**, both coupled to O1.

### 2.5 Against enemies

Every shipped enemy starts an attack only within 1.5 tiles (centre to centre) and none has a ranged attack (fact 36), so reach beyond 1.5 tiles is ground where the player can hit and the enemy cannot. The free band below is `contact limit dead ahead − 1.5` at hurtbox 0.4 (larger enemies give more); the times are how long a closing enemy spends in it at the slowest (1.0 tiles/s: slime_green, golem_stone) and fastest (4.0 tiles/s: inferno_drake) shipped chase speeds.

| Class | Contact limit (h 0.4) | Free band (tiles) | Today (unarmed) | Seconds in band at 1.0 / 4.0 tiles/s |
|---|---|---|---|---|
| unarmed, dagger | 3.00 | 1.50 | 1.50 | 1.50 / 0.38 |
| sword_1h, axe, mace | 3.20 | 1.70 | 1.50 | 1.70 / 0.43 |
| staff | 3.40 | 1.90 | 1.50 | 1.90 / 0.48 |
| sword_2h, hammer_2h | 3.60 | 2.10 | 1.50 | 2.10 / 0.53 |
| spear | 4.00 | 2.50 | 1.50 | 2.50 / 0.63 |
| bow | 10.70 (click gate 10.40) | 8.90 from the gate | 1.50 | 8.9 s / 2.2 s: about **7 arrows / 2 arrows** before contact at a 1.2 s cycle |

- **The bow outranges three leashes.** An enemy hit from beyond `2 × aggroRange` enters Chase and gives up on the same AI tick (fact 36). slime_green (leash 6), beetle_brown (8) and wolf_grey (10, below the 10.4 gate) therefore never close on an archer standing beyond their leash: each is a risk-free kill from range. Python behaved identically (same AI, the same 10-tile arrow, and no click gate at all). This is the known weak point that most needs a playtest (§11 item 14, O14).
- **The facing commit is asymmetric, as in Python.** Enemies commit their attack's facing at windup start (`AttackAnimAngle`, fact 36). The player commits at release (D8) and may re-aim throughout the windup, which is what Python did (fact 12).
- **In a crowd, four items reach past their band** (fact 46, unchanged by this work): once the swing touches one enemy, `inferno_blade`'s cone reaches 8 tiles, `void_piercer`'s beam 10, `frostbite_hammer`'s circle 3 tiles around the struck enemy, and the whip's chain about 7.2 tiles per jump. The free band above is the distance at which the first contact can be made, not the distance at which these items deal damage.

---

## 3. Data model

### 3.1 The Radius column (`src/Game1.Core/Combat/CombatDataLoader.cs:11-24`, C#)

The tuple type does not change. Only the third element of each row changes, from 0 to the value below. The table's doc comment gains the paragraph quoted after the code block.

```csharp
["sword_1h"]  = ("arc", 55, 2.0, 300, 200, 240),
["sword_2h"]  = ("arc", 75, 2.4, 500, 300, 400),
["dagger"]    = ("arc", 25, 1.8, 160, 120, 160),
["axe"]       = ("arc", 65, 2.0, 400, 240, 360),
["mace"]      = ("arc", 50, 2.0, 440, 260, 400),
["hammer_2h"] = ("arc", 75, 2.4, 600, 360, 500),
["spear"]     = ("arc", 15, 2.8, 360, 200, 300),
["staff"]     = ("arc", 30, 2.2, 400, 240, 320),
["bow"]       = ("projectile", 0, 10.0, 600, 100, 400),
["unarmed"]   = ("arc", 50, 1.8, 200, 160, 200),
```

> RADIUS IS GODOT-ONLY DESIGN DATA. Python's `_WEAPON_PROFILES` has no radius key. `GenerateWeaponAttack` deliberately does not read this column (it takes reach from its `weaponRange` argument, as Python does), so the parity golden cannot see it. The one reader is `WeaponReach` below. For an arc class it is the hitbox radius the player's swing compiles with (outer reach = 0.8 + Radius). For the bow it is the arrow's travel. Arc, timing and reach live in one row on purpose: they are balanced against each other.

Immediately after the table, add:

```csharp
/// <summary>
/// The reach a player strike of <paramref name="weaponClass"/> compiles with: its WeaponProfiles Radius.
/// The ONE reader of that column. Throws KeyNotFoundException for a word that is not a profile key -
/// callers pass WeaponClass.Resolve's Class, which is always a key, so a throw is a caller bug and must
/// be loud rather than fall through to unarmed the way GenerateWeaponAttack does.
/// </summary>
public static double WeaponReach(string weaponClass) => WeaponProfiles[weaponClass].Radius;
```

### 3.2 `Game-1-modular/Definitions.JSON/weapon-fx.json` (new system-config file)

This is system configuration, not game content. It adds no content and edits no existing file.

| Key | Type | Default (built-in = shipped) | Meaning |
|---|---|---|---|
| `metadata`, and `why` at any level | prose | — | Never read, never a notice (D26). |
| `enchantments` | object: effect type → row | the 10 rows below | One row per **weapon-applicable** enchantment `effect.type` the game can load: base recipes plus every installed update (facts 24, 44). The key set must equal that set exactly (test). |
| `enchantments.<type>.lendsElement` | bool | per row | true: an enchantment of this type adds its `effect.element` to the weapon's look (D15), unless an override says otherwise. false: it adds nothing. An enchantment whose type has no row adds nothing, and one warning names it. |
| `enchantmentOverrides` | object: enchantment id → `{lendsElement}` | `{}` | Per-enchantment exceptions, keyed by the recipe's `outputId` (the id `ApplyEnchantment` stores). This is the one row a new enchantment of an existing type needs when its mechanic does not honour its element (D16); `LentElementAgreesWithTheObservedProc` names the id that needs it. An override for an id the game does not load is a load notice. |
| `outcomes` | object: kind → row | 3 rows | The closed set `status`, `heal`, `knockback` (D17). An unknown key is a load notice and is ignored; a missing key draws nothing for that kind, with one warning. |
| `outcomes.<kind>.look` | string | `$status`, `heal`, `air` | The visual-rows word the burst is drawn with. `$status` means the status id itself, whose row the statuses contract already guarantees. |
| `outcomes.<kind>.at` | string `target` \| `attacker` | `target`, `attacker`, `target` | `target`: stacked above the struck target's **drawn top** (its body's apex when a body is active, else the sprite top `FxManager.SpriteTopLift` = 1.9, the rule the damage number uses). `attacker`: at the player's hands (`ViewModelHands.PivotWorld` plus 0.6 tiles along the player's facing), so it is in view in first person. |
| `outcomes.<kind>.scale` | number > 0 | 0.6, 0.7, 0.6 | `ImpactBurst` scale before grade. |
| `outcomes.<kind>.lift` | number ≥ 0 | 0.35, 0.0, 0.35 | Tiles above the anchor. `target` bursts stack: the k-th target burst of a hit (1-based) sits `lift × k` above the drawn top. |
| `outcomes.<kind>.delayMs` | number ≥ 0 | 90, 90, 90 | The burst is reserved at the hit but starts drawing this long after it, past the impact's flash phase, so a proc reads as a consequence of the blow and never merges with its flash. |
| `maxOutcomesPerHit` | int ≥ 0 | 3 | Bursts per hit after which the rest are not drawn (always in outcome order). |
| `procBudget.live` | int ≥ 0 | 24 | A proc burst draws only while more than this many live slots remain under the shared Ambient/BodyDetail combat ceiling (105), so impacts and accretion always keep them (D28). |
| `procBudget.perFrame` | int ≥ 0 | 8 | The same, for the per-frame ceiling (40). |
| `grades.tier` | object `"1".."4"` → number | 1.00, 1.05, 1.10, 1.18 | Impact-scale factor by item tier. A tier that is not a whole number in 1..4: factor 1.0 and one notice. |
| `grades.rarity` | object → `{scale, ornament}` | common 1.00/0, uncommon 1.00/0, rare 1.04/1, epic 1.08/1, legendary 1.12/2, mythic 1.15/2 | Factor and ornament bonus by `EquipmentItem.Rarity` (exact, ordinal). The key set must equal `Game1.Core.Vfx.Rarity.Words`, the vocabulary `SkillGrammar` also ranks by (D18; test). Unknown: 1.0/0 and one warning. |
| `grades.quality` | object → `{scale, ornament}` | Normal 1.00/0, Fine 1.00/0, Superior 1.03/0, Masterwork 1.06/1, Legendary 1.10/1 | By `Bonuses["craft_quality"]` (exact). Absent (not crafted): 1.0/0 and silent. Unknown: 1.0/0 and one warning. |
| `grades.maxOrnamentBonus` | int ≥ 0 | 2 | Cap on rarity + quality ornament bonus. |
| `playerArrow.trailMs` | number > 0 | 150 | How much of its own travel the player's arrow draws as its streak (D19): 1.80 tiles at hit width 0.6, a 3:1 streak. Read only for a Point carrier with `WeaponFx = true`. |
| `playerArrow.drawHeight` | number | 0.9 | Height above the player's feet the arrow is drawn at (the swing draws at 0.45; the hands' shoulder pivot sits at 0.85). Drawing only: the hit rule is D6's. |

The shipped file, literally:

```json
{
  "metadata": {
    "version": "1.0",
    "created": "2026-10-01",
    "purpose": "SYSTEM CONFIGURATION, not game content. How a player weapon's effects are drawn through the modular visual system: which enchantments lend their element to the weapon's look, how the observed outcomes of a hit are drawn, and how tier, rarity and craft quality scale a hit's amplitude. Adds no content and modifies no existing file; same posture as attack-rigs.json and vfx-limits.json. See Game-1-Godot/docs/WEAPON_INTEGRATION_SPEC.md.",
    "degrade": "If this file is missing or will not parse, the built-in defaults (identical to the values below; a test asserts it) are used and ONE warning is pushed. Nothing throws. Keys named metadata or why are prose at every level and are never read.",
    "coverage": "enchantments carries exactly one row per weapon-applicable effect.type the game can load (base recipes and every installed update) - a test checks both directions, so a new effect type will not build until it has a row.",
    "agreement": "A lent element must read as the same colour family as the status the mechanic really applies (same archetype, hue distance <= 64). A test runs every weapon-applicable enchantment through the real orchestrator and names any that disagree; the fix is one enchantmentOverrides row (lendsElement false) or a mechanic that honours the element. A new enchantment whose mechanic honours its element needs nothing.",
    "outcomes": "Procs are drawn from what the hit was OBSERVED to do (a status added, refreshed or stacked; the attacker healed; knockback started), never from a second copy of the orchestrator's rules. The kinds are a closed set in code. Target bursts stack above the struck target's drawn top and start delayMs after the hit, so they never merge with the impact; the heal plays at the player's hands.",
    "procBudget": "Procs draw only while this much of the shared Ambient/BodyDetail ceiling stays free, so a crowd's procs can never take the slots its impacts need.",
    "grades": "Amplitude only: impact scale = tier x rarity x quality, ornament bonus = rarity + quality capped at maxOrnamentBonus, added only to an ornament the rig already sheds. Grade never changes hue, shape, motion or structure. The rarity words are Game1.Core.Vfx.Rarity.Words, shared with SkillGrammar."
  },
  "enchantments": {
    "damage_over_time":        { "lendsElement": true },
    "slow":                    { "lendsElement": true },
    "chain_damage":            { "lendsElement": false, "why": "Lightning Strike's chain is implemented nowhere in Game1.Core; a lightning-tinted blade would promise damage that never lands. The day the chain exists: add a chain outcome kind in code (observing other targets' health in the same call) and one outcomes.chain row, THEN flip this." },
    "knockback":               { "lendsElement": false },
    "lifesteal":               { "lendsElement": false },
    "damage_multiplier":       { "lendsElement": false },
    "durability_multiplier":   { "lendsElement": false },
    "weight_multiplier":       { "lendsElement": false },
    "durability_regeneration": { "lendsElement": false },
    "soulbound":               { "lendsElement": false }
  },
  "enchantmentOverrides": {},
  "outcomes": {
    "status":    { "look": "$status", "at": "target",   "scale": 0.6, "lift": 0.35, "delayMs": 90 },
    "heal":      { "look": "heal",    "at": "attacker", "scale": 0.7, "lift": 0.0,  "delayMs": 90 },
    "knockback": { "look": "air",     "at": "target",   "scale": 0.6, "lift": 0.35, "delayMs": 90 }
  },
  "maxOutcomesPerHit": 3,
  "procBudget": { "live": 24, "perFrame": 8 },
  "grades": {
    "tier": { "1": 1.00, "2": 1.05, "3": 1.10, "4": 1.18 },
    "rarity": {
      "common":    { "scale": 1.00, "ornament": 0 },
      "uncommon":  { "scale": 1.00, "ornament": 0 },
      "rare":      { "scale": 1.04, "ornament": 1 },
      "epic":      { "scale": 1.08, "ornament": 1 },
      "legendary": { "scale": 1.12, "ornament": 2 },
      "mythic":    { "scale": 1.15, "ornament": 2 }
    },
    "quality": {
      "Normal":     { "scale": 1.00, "ornament": 0 },
      "Fine":       { "scale": 1.00, "ornament": 0 },
      "Superior":   { "scale": 1.03, "ornament": 0 },
      "Masterwork": { "scale": 1.06, "ornament": 1 },
      "Legendary":  { "scale": 1.10, "ornament": 1 }
    },
    "maxOrnamentBonus": 2
  },
  "playerArrow": { "trailMs": 150, "drawHeight": 0.9 }
}
```

The largest impact scale is 1.18 × 1.15 × 1.10 = 1.4927 (a mythic tier-4 item of Legendary quality; the largest shipped combination is `inferno_blade` with Legendary quality, 1.18 × 1.12 × 1.10 = 1.4538). A test asserts the product of the three maxima is ≤ 1.5.

### 3.3 Engine-free types and fields

All of these live in `src/Game1.Core` and reference no Godot type.

**`src/Game1.Core/Combat/PlayerStrike.cs` (new):**

```csharp
namespace Game1.Core.Combat;

/// What a player strike IS, resolved once from the equipped item. Every consumer - the swing, the click
/// gate, the static footprint, the strike identity, the rig key, ProvingGround, ATTACKFX, the tooltip -
/// reads this, so no consumer can hold a second copy of reach, arc or timing.
public sealed record PlayerStrike(
    string Class,                     // a CombatGen.WeaponProfiles key; "unarmed" for bare hands AND every claimed-but-unresolved item (D5)
    bool Claimed,                     // WeaponClass.Resolve's answers, carried through unchanged
    bool Resolved,
    AttackDefinition Attack,          // the loader's SHARED definition: never mutate it (ResplitForSweep copies)
    double Reach,                     // CombatGen.WeaponReach(Class): the weaponRange Attack compiled with
    double GateReach,                 // OutOfSwingReach adds target hurtbox + 0.5 to this (D4)
    double OuterReach,                // where the carrier's contact region ends, before the target's hurtbox
    ProjectileDefinition? Projectile, // non-null for a projectile class (the bow)
    string? Notice);                  // non-null when something could not be honoured; the caller warns once

public static class PlayerStrikes
{
    /// GenerateWeaponAttack's OffsetForward (CombatDataLoader.cs:76), named because the gate algebra uses it.
    public const double SwingOffsetForward = 0.8;

    /// The air-swing bound (D4). No arc class's OuterReach may exceed it; PlayerStrikeTests enforces it.
    public const double MaxMeleeOuterReach = 4.0;

    /// The base damage every player swing and arrow passes to the certified call (D13; was the literal
    /// 10.0 at CombatWorld.cs:1792 and :3061). Damage per hit is not part of this change.
    public const double SwingBaseDamage = 10.0;

    /// The prefix of every weapon rig key. AttackRig.WeaponKey delegates to it (D30).
    public const string WeaponKeyPrefix = "weapon:";

    public static PlayerStrike Resolve(EquipmentItem? weapon, CombatDataLoader loader);
    public static PlayerStrike ResolveWords(string? itemType, string? subtype, IReadOnlyList<string>? metadataTags,
                                            CombatDataLoader loader);
    public static PlayerStrike ForClass(string weaponClass, CombatDataLoader loader,
                                        IReadOnlyList<string>? metadataTags = null);

    /// The three-branch rig key, moved verbatim from StartMeleeSwing (CombatWorld.cs:1805-1822) with its
    /// comments: "" for bare hands (nothing claimed), WeaponKeyPrefix + Class when resolved, and
    /// WeaponKeyPrefix + the rejected word (subtype, else item type, trimmed, lower-cased) when claimed but
    /// unresolved, so an unmapped weapon is drawn as the marked failure it is (D30).
    public static string RigKey(PlayerStrike strike, string? itemType, string? subtype);

    /// The swing's damage tags: the item's effectTags when it has any, else ["physical"]. Moved verbatim
    /// from CombatWorld.MeleeTags() (:1919-1931), which now delegates, so WeaponFxProbe and the game
    /// cannot disagree about what a swing hits as.
    public static List<string> DamageTags(EquipmentItem? weapon);

    /// The ease a player swing compiles with: SweepCompiler.EaseForArchetype(rows.Resolve(tags).Archetype),
    /// the chain StartMeleeSwing ran inline as EaseForArchetype(VisualTheme.ArchetypeFor(tags)). One home,
    /// so the game and EveryShippedSwingLandsWhenAnnounced compile every swing with the same ease (D32).
    public static SweepEase SwingEase(IEnumerable<string> tags, VisualRows rows);

    /// The WEAPON_PROFILES=0 strike (D31): the whole unarmed row - ForClass(WeaponClass.Unarmed, loader),
    /// the very definition bare hands swing - with `resolved`'s Claimed and Resolved carried over. Every
    /// item then swings, gates and reaches exactly as before the swap. The rig key is NOT taken from this
    /// (its Class is "unarmed"); callers compute it from `resolved`.
    public static PlayerStrike Unswapped(PlayerStrike resolved, CombatDataLoader loader);
}
```

`ForClass` does, in order:
1. `var profile = CombatGen.WeaponProfiles[weaponClass];` and `var reach = CombatGen.WeaponReach(weaponClass);`. Both throw on an unknown class, deliberately.
2. `var atk = loader.GetWeaponAttack(weaponClass, 0, reach, 1.0, null);` (D11, D12).
3. **Projectile class** (`profile.Shape == "projectile"`):
   - Tags, always a fresh list: `var tags = metadataTags is { Count: > 0 } ? new List<string>(metadataTags) : new List<string> { weaponClass };`. The copy is required twice over: `GenerateProjectileFromTags` takes a `List<string>?` (an `IReadOnlyList<string>?` does not convert, CS1503), and it stores the list it is given as `ProjectileDefinition.Tags` (`CombatDataLoader.cs:316`), so passing the item's own `EquipmentItem.Tags` would alias it.
   - `var proj = CombatGen.GenerateProjectileFromTags(weaponClass, tags, baseRange: reach);` (`baseSpeed` stays at its 12.0 default).
   - `Notice` = "projectile homing/gravity is not compiled; the arrow flies straight" when `proj.Homing != 0 || proj.Gravity != 0`, else null.
   - Return `GateReach = proj.MaxRange + proj.HitboxRadius - SwingOffsetForward` and `OuterReach = proj.MaxRange + proj.HitboxRadius`, with `Claimed = true, Resolved = true`.
4. **Arc class:** return `GateReach = reach` (no arithmetic, so bare hands are bit-identical), `OuterReach = SwingOffsetForward + reach`, `Projectile = null`, `Notice = null`, with `Claimed = true, Resolved = true`.

`ResolveWords(itemType, subtype, tags, loader)`:
1. `var (cls, claimed, resolved) = WeaponClass.Resolve(itemType, subtype, tags);`
2. `return ForClass(cls, loader, tags) with { Claimed = claimed, Resolved = resolved };`

`Resolve(weapon, loader)` is `ResolveWords(weapon?.ItemType, weapon?.Subtype, weapon?.Tags, loader)`. ProvingGround's alarm probes, which have words and no item, call `ResolveWords` directly.

`Unswapped(resolved, loader)` is `ForClass(WeaponClass.Unarmed, loader) with { Claimed = resolved.Claimed, Resolved = resolved.Resolved }`. Its `Attack` is the loader's cached unarmed definition, so with `WEAPON_PROFILES=0` the swing is bit-identical to today's.

Note: `EquipmentItem.Tags` is the item's metadata tags (`EquipmentDatabase.cs:130-135`), which is fact 15's piercing guard.

**`src/Game1.Core/Combat/Sweep/SweepSpec.cs`, two fields after `Strike` (`:139`):**

```csharp
/// <summary>Owner-anchored carriers re-read the owner's POSITION every tick; with HoldFacing they keep
/// the FACING the spawn (or the release re-seat) gave them. The player's swing sets it: Python froze the
/// swing at the facing captured at spawn (_attack_facing_locked), and a blade that turns with every click
/// during its active window is a steering lever, not an attack. False everywhere else.</summary>
public bool HoldFacing;

/// <summary>Presentation only: this carrier is a player weapon's swing or arrow, so its contacts play the
/// weapon on-hit layer (weapon-fx.json). Copied to ContactEvent.WeaponFx exactly as VisualTags is; the
/// kernel never reads it, and deleting every reader leaves every hit landing identically.</summary>
public bool WeaponFx;
```

The Point paragraph of `SweepKind`'s doc comment (`SweepSpec.cs:32-33`) gains one sentence: "Solved by SweepContact.Point, which also admits a target that moved onto the stretch swept this tick."

**`SweepSystem.cs`, `ContactEvent`:** add `public bool WeaponFx;` after `VisualTags`, with the same comment posture. **`SweepSystem.Solve` (`:194-205`):** the arm `SweepKind.Line or SweepKind.Point => SweepContact.Line(…)` splits into `SweepKind.Line => SweepContact.Line(…)` and `SweepKind.Point => SweepContact.Point(…)` (D7c).

**`SweepContact.cs`, new method after `Line` (D7c):**

```csharp
/// <summary>
/// A POINT travelling along facing (a projectile). Line's solve asks when the FRONT reaches the target's
/// near edge, which is right for a shaft but wrong for a point against a target that moves: a target
/// walking toward the arrow can step from just ahead of the tip to just behind it within one tick, and
/// Line then reports the touch as "before this tick" and drops it - measured 8-25% of Python's hits lost
/// at shipped chase speeds. A point has hit whatever now overlaps the stretch it flew this tick, so
/// when the first-touch solve lies before uPrev, admit the target at uPrev if its circle still reaches
/// that stretch (far intersection >= uPrev). Everything else is Line verbatim, so every stationary
/// target resolves exactly as Line resolves it.
/// </summary>
public static SweepHit Point(SweepSpec s, double uPrev, double uNow, double tx, double ty, double targetRadius)
```

Its body is `Line`'s body with one change. Line's line
`if (u < uPrev - 1e-9 || u > uNow + 1e-9) return SweepHit.None;` becomes:

```csharp
if (u > uNow + 1e-9) return SweepHit.None;
if (u < uPrev - 1e-9)
{
    // The point already flew past the near edge - but if the target's circle still reaches the
    // stretch [p(uPrev), p(uNow)], it walked onto the arrow this tick: a hit, at the start of the stretch.
    var far = (proj + back) / s.Radius;
    if (far < uPrev - 1e-9) return SweepHit.None;
    u = uPrev;
}
```

Everything before it (the `perp > rr` side test, `u > 1`, the signed `u < 0` origin-overlap rule) and after it (the clamp and the hit point at `Radius × u`) is copied unchanged.

**`SweepCompiler.cs`, new method after `FromAttack`:**

```csharp
/// <summary>
/// Compile a projectile into a Point carrier: a point travelling MaxRange along the facing at Speed,
/// tested per tick against the stretch it swept (SweepContact.Point), which is tunnel-proof for a
/// target standing still or walking into it, from a FIXED origin - an arrow does not follow the
/// archer. Non-piercing projectiles stop at their first target (MaxTargets 1; the kernel finishes a
/// Point carrier that has spent its capacity). Homing and gravity are NOT compiled; the caller is
/// told through PlayerStrike.Notice.
/// </summary>
public static SweepSpec FromProjectile(ProjectileDefinition p, string ownerId,
                                       double x, double y, double z, double facingDeg) => new()
{
    Kind = SweepKind.Point,
    Anchor = SweepAnchor.Fixed,
    Ease = SweepEase.Linear,
    OwnerId = ownerId,
    OriginX = x, OriginY = y, OriginZ = z,
    FacingDeg = facingDeg,
    Radius = p.MaxRange,
    CarrierRadius = p.HitboxRadius,
    DurationMs = Math.Max(1.0, 1000.0 * p.MaxRange / Math.Max(1e-6, p.Speed)),
    MaxTargets = p.Piercing ? 0 : 1,
    SweepDir = 1,
};
```

For the bow this gives Radius 10, CarrierRadius 0.3, DurationMs 833.33 and MaxTargets 1.

**`src/Game1.Core/Combat/StrikeIdentity.cs`:** append one optional positional parameter after `Claimed`:

```csharp
    bool Claimed,
    int OrnamentBonus = 0)   // grade amplitude (D18): extra ornament instances on an ornament the rig already sheds; never structure
```

Every existing construction uses named arguments and compiles unchanged.

**`src/Game1.Core/Vfx/Rarity.cs` (new), namespace `Game1.Core.Vfx` (D18):**

```csharp
/// The ONE rarity vocabulary. SkillGrammar ranks skills by it (structure) and WeaponGrade scales weapons by
/// it (amplitude); weapon-fx.json's grades.rarity must carry exactly these words (test).
public static class Rarity
{
    public static readonly IReadOnlyList<string> Words =
        new[] { "common", "uncommon", "rare", "epic", "legendary", "mythic" };

    /// Moved verbatim from SkillGrammar.RarityRank (SkillGrammar.cs:218-221): exact, case-sensitive,
    /// uncommon 1 ... mythic 5, anything else 0.
    public static int Rank(string? rarity) => rarity switch
    {
        "uncommon" => 1, "rare" => 2, "epic" => 3, "legendary" => 4, "mythic" => 5, _ => 0,
    };
}
```

**`src/Game1.Core/Vfx/WeaponFx.cs` (new), namespace `Game1.Core.Vfx`:**

```csharp
public sealed record OutcomeRow(string Look, string At, double Scale, double Lift, double DelayMs);  // At: "target" | "attacker"
public sealed record GradeRow(double Scale, int Ornament);

public sealed class WeaponFxConfig
{
    public required IReadOnlyDictionary<string, bool> LendsElement { get; init; }     // enchantments.<type>.lendsElement
    public required IReadOnlyDictionary<string, bool> OverrideLends { get; init; }    // enchantmentOverrides.<id>.lendsElement
    public required IReadOnlyDictionary<string, OutcomeRow> Outcomes { get; init; }   // status | heal | knockback
    public required int MaxOutcomesPerHit { get; init; }
    public required int ProcHeadroomLive { get; init; }                               // procBudget.live
    public required int ProcHeadroomPerFrame { get; init; }                           // procBudget.perFrame
    public required IReadOnlyDictionary<long, double> TierScale { get; init; }
    public required IReadOnlyDictionary<string, GradeRow> Rarity { get; init; }       // StringComparer.Ordinal
    public required IReadOnlyDictionary<string, GradeRow> Quality { get; init; }      // StringComparer.Ordinal
    public required int MaxOrnamentBonus { get; init; }
    public required double PlayerArrowTrailMs { get; init; }
    public required double PlayerArrowDrawHeight { get; init; }
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();      // unknown keys, bad values (clamped); never "metadata"/"why"

    public static WeaponFxConfig BuiltIn { get; }          // identical to the shipped file (test)
    public static WeaponFxConfig Current { get; }          // lazy: Load(ContentPaths.TryGetContentRoot()) on first read; BuiltIn if no root
    public static string? LoadWarning { get; }             // non-null when Current fell back to BuiltIn
    public static WeaponFxConfig Parse(string json);       // strict on types; throws FormatException with the key path
    public static WeaponFxConfig Load(string? contentRoot); // never throws: BuiltIn + LoadWarning on any failure
}

public static class WeaponLook
{
    /// damageTags first (the weapon's own, from PlayerStrikes.DamageTags), then each enchantment's
    /// effect.element when it lends - OverrideLends[enchantment_id] if present, else LendsElement[effect.type] -
    /// in enchantment order, de-duplicated (ordinal). Notices: one string per enchantment type with no row.
    /// Pure; no Godot, no VisualRows.
    public static (List<string> Look, List<string> Lent, List<string> Notices) For(
        IReadOnlyList<string> damageTags, IEnumerable<JsonObject> enchantments, WeaponFxConfig cfg);
}

public static class WeaponGrade
{
    /// ImpactScale = tier x rarity x quality; OrnamentBonus = min(MaxOrnamentBonus, rarity + quality).
    /// Takes EquipmentItem.Tier as it is stored (a double, EquipmentItem.cs:19): a whole number in 1..4 looks
    /// up TierScale[(long)tier]; anything else (fractional, out of range, NaN) is factor 1.0 + one notice.
    /// quality null = not crafted = neutral and silent. Unknown rarity/quality = neutral + one notice each.
    public static (double ImpactScale, int OrnamentBonus, List<string> Notices) For(
        double tier, string? rarity, string? quality, WeaponFxConfig cfg);
}

public readonly record struct ProcOutcome(string Kind, string Word);   // ("status","burn") | ("heal","") | ("knockback","")

public static class HitOutcome
{
    public const string Status = "status", Heal = "heal", Knockback = "knockback";

    /// What one certified call DID, read from state before and after it. Statuses, ordinal by id, where the id
    /// is absent before, or its Stacks rose, or its Remaining rose by more than 1e-9; then Heal when
    /// attackerHpAfter > attackerHpBefore + 1e-9; then Knockback when knockbackAfter > knockbackBefore + 1e-9.
    public static List<ProcOutcome> Between(StatusVisualSnapshot before, StatusVisualSnapshot after,
                                            double attackerHpBefore, double attackerHpAfter,
                                            double knockbackBefore, double knockbackAfter);
}

/// The two checks D16 runs, as pure functions of their inputs, so the loaded-data tests and the
/// synthetic acceptance cases (§6 (b2), (c)) call the SAME code rather than a second copy.
public static class WeaponFxChecks
{
    /// Coverage, both ways: effect types in `weaponEffectTypes` with no enchantments row (Missing), then
    /// rows naming a type not in the set (Stale). Each list ordinal-sorted.
    public static (List<string> Missing, List<string> Stale) CoverageGaps(
        IEnumerable<string> weaponEffectTypes, WeaponFxConfig cfg);

    /// Agreement: each enchantment applied ALONE to a fresh `baseItemId` through EquipmentItem.ApplyEnchantment;
    /// for every element WeaponLook.For lends it, WeaponFxProbe.ObservedOutcomes must contain a status
    /// whose row is that element's colour family (SameColourFamily). One message per disagreement, naming
    /// the enchantment id, the lent word, the observed status words (or "none"), and the fix: one
    /// enchantmentOverrides row, or a mechanic that honours the element.
    public static List<string> Disagreements(string contentRoot,
        IEnumerable<(string Id, JsonObject Effect)> enchantments, WeaponFxConfig cfg, VisualRows rows,
        string baseItemId = "iron_shortsword");

    /// One colour family: the same archetype, and a distance <= 64 between the two rows' `hue` RGB
    /// triples (Euclidean, 0-255 components; frost/slow 55.9, lightning/burn 121.8, holy/burn 181.2).
    public static bool SameColourFamily(VisualRow a, VisualRow b);
}
```

`WeaponLook.For` reads `effect.type` and `effect.element` through `J.Obj(enchantment, "effect")`, the same keys the orchestrator reads (`TagAttackOrchestrator.cs:357-362`), and the override key through `J.Str(enchantment, "enchantment_id")`, the key `ApplyEnchantment` stores (`EquipmentItem.cs:229-233`).

**`src/Game1.Core/Vfx/WeaponFxProbe.cs` (new), namespace `Game1.Core.Vfx`:** the one harness that asks the real orchestrator what an enchanted hit does. The agreement test, the orchestrator test and ProvingGround's enchant rows all call it, so none of them holds a hand-written list of what an enchantment procs (D16, D17).

```csharp
public static class WeaponFxProbe
{
    /// ONE real TagAttackOrchestrator.PlayerAttackEnemyWithTags with `weapon` assigned directly to mainHand
    /// (offHand empty), against a fresh EnemyRuntime of `enemyId` standing 1.2 tiles ahead, and
    /// HitOutcome.Between around it. The player is built as CombatWorld.Build builds it (MaxHealthValue 100)
    /// at Health 50, so a heal is observable. The enemy is at full health, or at 1 when `lethal`. Tags are
    /// PlayerStrikes.DamageTags(weapon), base damage PlayerStrikes.SwingBaseDamage. RNGs are seeded
    /// (PythonRandom 9000 manager, 13000 global), and the registry, stat scaling, combat config and enemy
    /// database (base + UpdateLoader.LoadEnemyUpdates) load from `contentRoot` and are cached per root.
    public static List<ProcOutcome> ObservedOutcomes(string contentRoot, EquipmentItem weapon,
                                                     string enemyId = "wolf_elder", bool lethal = false);
}
```

---

## 4. Code changes, exact

Each item names the file, the anchor (line and quoted code) and the change. "Delete" means delete, not comment out.

### 4.1 Core: reach and strike (W1a)

1. **`CombatDataLoader.cs`:** §3.1, the Radius values and the doc paragraph; `WeaponReach` immediately after the table. Nothing else in the file changes.
2. **`src/Game1.Core/Combat/PlayerStrike.cs` (new):** §3.3, including `SwingBaseDamage`, `WeaponKeyPrefix`, `ResolveWords`, `RigKey`, `DamageTags`, `SwingEase` and `Unswapped`. Nothing calls `RigKey`, `DamageTags`, `SwingEase` or `Unswapped` until W1e and W2a; their behaviour is pinned by `PlayerStrikeTests` and `SweptCombatIntegrationTests` from this task.

### 4.2 Core: kernel (W1b)

1. **`SweepSpec.cs`:** add `HoldFacing` and `WeaponFx` (§3.3).
2. **`SweepSystem.cs` `Step` (`:94-131`):**
   - Replace the owner-pose block at `:104-110`:
     ```csharp
     if (s.Spec.Anchor == SweepAnchor.Owner && Poses is not null &&
         Poses(s.Spec.OwnerId, out var ox, out var oy, out var of))
     {
         s.Spec.OriginX = ox;
         s.Spec.OriginY = oy;
         if (!s.Spec.HoldFacing) s.Spec.FacingDeg = of;   // D8: position follows, a held facing does not
     }
     ```
   - After `CollectContacts(s, hurtboxes, contacts);`, add:
     ```csharp
     // D7(b): an arrow that has spent its targets is gone. Contacts are unaffected - CollectContacts
     // already admits nothing past capacity - so this changes only how long the carrier is drawn.
     if (!s.Finished && s.Spec.Kind == SweepKind.Point && s.Spec.MaxTargets > 0
         && s.ContactCount >= s.Spec.MaxTargets)
     { s.Finished = true; done.Add(s); }
     ```
3. **`SweepSystem.cs` `CollectContacts` (`:133-191`), D7(a):**
   - Keep the early `break` at `:140` for an already-full carrier.
   - When `spec.MaxTargets > 0`, solved contacts are collected into a local `List<ContactEvent> capped` **without touching `s.Ledger` or `s.ContactCount`**.
   - After the hurtbox loop, sort `capped` by `ContactParam`, then `TargetId` (ordinal). Take the first `spec.MaxTargets - s.ContactCount`. For each, write `s.Ledger[TargetId] = s.ElapsedMs`, increment `s.ContactCount` and add it to `outList`.
   - When `MaxTargets == 0` the loop is byte-for-byte today's.
   - Every new `ContactEvent` also sets `WeaponFx = spec.WeaponFx`.
4. **`SweepCompiler.cs`:** `FromProjectile` (§3.3), after `FromAttack` (`:205-217`).
5. **`SweepContact.cs`:** `Point` (§3.3), after `Line` (`:136-173`), and the `SweepSystem.Solve` split (§3.3), D7(c). The Point paragraph of `SweepKind`'s doc comment gains its one sentence.

### 4.3 Core: effects and identity (W1c)

1. **`src/Game1.Core/Vfx/WeaponFx.cs` (new):** §3.3.
2. **`src/Game1.Core/Vfx/Rarity.cs` (new):** §3.3. Nothing calls it until W1c's own `WeaponGrade` and W1e's `SkillGrammar` delegation.
3. **`src/Game1.Core/Vfx/WeaponFxProbe.cs` (new):** §3.3.
4. **`StrikeIdentity.cs`:** `OrnamentBonus = 0` (§3.3).
5. **`Game-1-modular/Definitions.JSON/weapon-fx.json` (new):** §3.2, literally.

### 4.4 Renderer seams (W1d, W1e; Wave 1C), all inert until called

1. **`scripts/SweptAttack.cs`, `BuildLine` (`:757-768`):** the tail of the player's arrow follows the tip:
   ```csharp
   var reach = _spec.Radius * u;
   // D19: the player's arrow is a moving point, not a growing shaft - draw only the stretch it covered
   // in the last playerArrow.trailMs, so it is never drawn as a beam out of the bow. Any other Point
   // carrier (none exists) keeps today's drawing until its own system gives it a trail.
   var tailAt = PointTailAt(reach);
   ...
   var tail = Polar(_spec.FacingDeg, tailAt);
   ```
   with
   ```csharp
   private double PointTailAt(double reach) =>
       _spec.Kind == SweepKind.Point && _spec.WeaponFx && _spec.DurationMs > 0
           ? Math.Max(0.0, reach - _spec.Radius * WeaponFxConfig.Current.PlayerArrowTrailMs / _spec.DurationMs)
           : 0.0;
   ```
   (the arrow: 10 × 150 / 833.3 = 1.80 tiles, drawn 0.6 wide).
2. **`SweptAttack.cs`, `MotesLine` (`:1305-1328`):** for a carrier where `PointTailAt` is non-zero, place motes along `[PointTailAt(reach), reach]` instead of `[0.35·reach, reach]`. Both sites call the one helper, so there is no second formula. Line carriers and every other Point carrier are unchanged.
3. **`SweptAttack.cs`, the fade:** the body of `_Process` (`:536-551`) moves into `private void StepFade(double seconds)`; `_Process(delta)` calls `StepFade(delta)`, and a new `public void AdvanceForShot(double ms) => StepFade(ms / 1000.0);` lets a frozen screenshot path age a fading carrier by an exact amount (fact 43). No caller in play.
4. **`scripts/ImpactBurst.cs`, `Play` (`:63-83`):**
   - Signature: `public static bool Play(Node parent, Vector3 at, Vector3 outward, IReadOnlyList<string> tags, float scale = 1f, VfxBudget.Priority priority = VfxBudget.Priority.BodyDetail, double delayMs = 0.0)`. It reserves at `priority` (`:80`) and **returns `n._drawing`** (whether the reservation was granted). Existing calls are statements and compile unchanged.
   - `delayMs`: the node is created and its slot reserved at once, but it draws nothing until `delayMs` has elapsed; its `Sequence` starts then. `_mi.Visible` starts as `_drawing && delayMs <= 0`.
   - The body of `_Process` (`:170-180`) moves into `private void Step(double ms)`, which first consumes the remaining delay and then advances the `Sequence` by what is left; `_Process(delta)` calls `Step(delta * 1000.0)`, and `public void AdvanceForShot(double ms) => Step(ms);` is the frozen-clock entry for screenshots (fact 43). With `delayMs` 0 the per-frame behaviour is today's exactly.
   - **How a screenshot reaches a burst it did not create by name.** `Play` stays static and keeps returning only the grant; it creates the node and parents it to `parent` itself (`:68-82`), so the caller never holds it. A frozen-clock caller therefore passes a parent of its own: a `Node3D` with `ProcessMode = ProcessModeEnum.Disabled`. `ImpactBurst` and `SweptAttack` never set their own `ProcessMode`, so every child inherits Disabled and its `_Process` never runs, while `_Ready` still builds it. Before each capture the caller ages them with `foreach (var b in root.GetChildren().OfType<ImpactBurst>()) b.AdvanceForShot(ms);`, and the same for `SweptAttack`. Freeing the root's children after a capture releases their budget holds through `_ExitTree` (`:182`; `SweptAttack.cs:553`). No overload that returns the node is added. §4.8 item 2 is the one caller.
5. **`scripts/VfxBudget.cs` (D28):**
   - The two copies of the ceiling expression (`:380-383` in `ReserveImpl`, which `Take` calls at `:221-225`; `:444-446` in `RequestImpl`) become one `private static (int Live, int Frame) Limits(Priority prio, int s)`, called by both; behaviour unchanged. `Limits`' body is the removed expression token for token (the two copies differ only in line order and wrapping), which the diff shows.
   - New read-only accessor: `public static (int Live, int Frame) Room(Priority prio, Scope scope = Scope.Combat)`, returning `Limits(prio, s)` minus the current `_live[s]` and `_frame[s]`, floored at 0. For `Critical`, and when there is no arbiter instance (as `Take` grants everything then, `:223`), it returns `int.MaxValue` for both. It reserves nothing and changes no counter.
6. **`scripts/WeaponProcFx.cs` (new):**
   ```csharp
   public static class WeaponProcFx
   {
       /// Draw up to cfg.MaxOutcomesPerHit bursts, in outcome order, at Ambient priority, each delayed by its
       /// row's delayMs. A burst is skipped (counted as refused) while VfxBudget.Room(Ambient) leaves no more
       /// than cfg.ProcHeadroomLive live or cfg.ProcHeadroomPerFrame per-frame slots (D28), or when
       /// ImpactBurst.Play reports the reservation refused. Returns what was drawn and refused.
       public static (int Drawn, int Refused) Play(Node parent, Vector3 targetTop, Vector3 attackerAnchor,
                                                   IReadOnlyList<ProcOutcome> outcomes, double gradeScale,
                                                   WeaponFxConfig cfg);

       /// Running totals since boot, for acceptance J and the VFX_VERBOSE line only. Never read by gameplay.
       public static long DrawnTotal { get; private set; }
       public static long RefusedTotal { get; private set; }
   }
   ```
   For each outcome, in order, until `MaxOutcomesPerHit` have been considered:
   - Look up the row. A missing row gets one `GD.PushWarning` per kind and is skipped.
   - `look = row.Look == "$status" ? o.Word : row.Look`.
   - Anchor: `attacker` → `attackerAnchor + Vector3.Up * row.Lift`. `target` → `targetTop + Vector3.Up * row.Lift * k`, where k counts this hit's `target` bursts so far, starting at 1.
   - Headroom check (D28), then `ImpactBurst.Play(parent, anchor,` ~~`Vector3.Up,`~~ `facing, new[] { look }, (float)(row.Scale * gradeScale), VfxBudget.Priority.Ambient, row.DelayMs)`, counting its return value.
   - **The facing (fixed in the follow-up round, review wpn-proc-legibility, 2026-10-03; A.2, F3).** `facing` is the active camera's backward axis, read once per hit from the parent's viewport (`ViewerFacing`), so every burst of a hit opens toward the viewer and its disc and bloom ring lie in the image plane. With no camera it falls back to `Vector3.Up`. With world Up as the outward, each target proc was a ring lying flat on the ground plane. From the game camera's -18.3 degree pitch that ring is seen almost edge-on, a thin line above the target (W4a). The facing changes orientation only: anchors, stacking, scale, colour, delay and the D28 rule are as above, and the sim reads none of it.
   - The WEAPON_SELFTEST probe is NOT here (it was a static "last outcomes" that any other hit could overwrite); it is keyed by target id in `CombatWorld` (§4.7 item 4).
7. **`scripts/ViewModelHands.cs`:** add an overload. `PlayAttack()` stays, for skill casts.
   ```csharp
   /// The swing's own timing (D20): wind up over the windup, strike over the active window, settle over
   /// the recovery. Presentation only; nothing reads it back.
   public void PlayAttack(double windupMs, double activeMs, double recoveryMs)
   {
       _tween?.Kill();
       _tween = CreateTween();
       _tween.TweenProperty(_pivot, "rotation_degrees", new Vector3(-60, 0, 0),
                            (float)Math.Max(0.04, windupMs / 1000.0))
             .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
       _tween.TweenProperty(_pivot, "rotation_degrees", new Vector3(35, 0, 0),
                            (float)Math.Max(0.04, activeMs / 1000.0))
             .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
       _tween.TweenProperty(_pivot, "rotation_degrees", new Vector3(-28, 0, 0),
                            (float)Math.Max(0.06, recoveryMs / 1000.0))
             .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
   }
   ```
   And one read-only property for the heal anchor (§3.2 `at: attacker`): `public Vector3 PivotWorld => _pivot.GlobalPosition;`.
8. **`scripts/AttackRig.cs`:**
   - `RigBuild.BuildOrnament` (`:1596-1624`): after the existing `if (count <= 0) return RigOrnament.None;`, add `count += Math.Max(0, _id.OrnamentBonus);`. The `Count = Math.Min(count, _cfg.OrnamentMax)` that follows is unchanged. So a bonus never creates an ornament the material does not shed, and `NoOrnament()` rows stay bare.
   - `WeaponKey` (`:791`): `=> PlayerStrikes.WeaponKeyPrefix + weaponClass;` (D30). Same string.
9. **`scripts/SkillGrammar.cs`, `RarityRank` (`:218-221`):** the body becomes `=> Game1.Core.Vfx.Rarity.Rank(rarity);` (D18). Same mapping, so `SKILLFX_DUMP` is byte-identical.

### 4.5 CombatWorld: gameplay (W2a; two commits)

New partial file `scripts/CombatWorld.Weapons.cs` holds the new members (W0 created it). `CombatWorld.cs` is edited only at the anchors listed. Anchors were read on 2026-10-01 against an unmodified `CombatWorld.cs`; the quoted code is authoritative over the number.

**Commit W2a-i: hold, one hand, buffer, hands (no `FINAL` may change).**

1. **`MainHandWeapon()` (`:1905-1912`):** replace the body with `{ var eq = _pc?.Equipment.Slots; return eq is not null && eq.TryGetValue("mainHand", out var main) ? main : null; }`. Rewrite the doc comment: one hand for the swing (D9), why the offHand fallback was removed (fact 10), and that the orchestrator's on-hit enchantments still read both hands. The method keeps its name.
2. **`MeleeTags()` (`:1919-1931`):** the body becomes `=> PlayerStrikes.DamageTags(MainHandWeapon());` (§3.3). Same list for every item, so no `FINAL` moves.
3. **The base damage:** `:1792` becomes `["baseDamage"] = PlayerStrikes.SwingBaseDamage` and `:3061` becomes `ApplyPlayerHit(hit.TargetId, MeleeTags(), PlayerStrikes.SwingBaseDamage, null)` (D13). The skill sites `:489`, `:512` and the kernel fallback `:2209` are not swing sites and keep their literal.
4. **`StartMeleeSwing`, swept branch:** after `spec.HeightGate = CombatHeightGate;` (`:1790`), add `spec.HoldFacing = true;`.
5. **`StartMeleeSwing` returns `bool`:** true exactly when `_playerAttack.StartAttack` accepted the swing; false on the early return and on refusal. `TraceSwing` and `RunCombatSelfTest` discard the result unchanged.
6. **Hands:** `_hands?.PlayAttack();` at `:1873` becomes `_hands?.PlayAttack(swing.WindupMs, swing.ActiveMs, swing.RecoveryMs);`. `swing` is the definition that was accepted, post-resplit on the swept path.
7. **Input buffer (D10), in `CombatWorld.Weapons.cs`:**
   ```csharp
   /// Python's InputBuffer.BUFFER_WINDOW_MS (Combat/player_actions.py:57). 0 disables the buffer.
   private const double BufferWindowMs = 200.0;
   private (LiveEnemy? Target, double FacingDeg, double ExpiresAt)? _bufferedClick;

   private void BufferClick(LiveEnemy? target)
   {
       if (BufferWindowMs <= 0) return;
       _bufferedClick = (target, _playerFacingDeg, _now + BufferWindowMs / 1000.0);
   }

   /// Called once per physics tick, right after the player attack-phase loop.
   private void PumpBufferedClick((double X, double Y) playerSim)
   {
       if (_bufferedClick is not { } b) return;
       if (_now > b.ExpiresAt) { _bufferedClick = null; return; }
       if (_playerAttack.Phase != AttackPhase.Idle) return;
       _bufferedClick = null;
       if (b.Target is { } t)
       {
           if (!t.Runtime.IsAlive || OutOfSwingReach(t, playerSim)) return;   // gone or out of reach: no swing at where it stood
           _playerFacingDeg = PyMath.Degrees(Math.Atan2(t.Runtime.Position[1] - playerSim.Y,
                                                        t.Runtime.Position[0] - playerSim.X));
       }
       else _playerFacingDeg = b.FacingDeg;
       StartMeleeSwing(b.Target, playerSim);
   }

   /// The click's last step: swing now, or remember the click for BufferWindowMs. True when a swing started now.
   private bool QueueOrSwing(LiveEnemy? hitEnemy, (double X, double Y) playerSim)
   {
       if (StartMeleeSwing(hitEnemy, playerSim)) return true;
       BufferClick(hitEnemy);
       return false;
   }

   /// Everything a click does after the pick: face the target (or the air aim), refuse out-of-reach
   /// targets, then swing or buffer. TryClickAction calls it, and so does WEAPON_SELFTEST, so the self-test
   /// exercises exactly what a click does (the gate included). True when a swing started now.
   private bool ClickAt(LiveEnemy? hitEnemy, Vector3 airAim, (double X, double Y) playerSim)
   {
       var aim = hitEnemy is not null ? hitEnemy.Node.GlobalPosition - _player!.GlobalPosition : airAim;
       _playerFacingDeg = PyMath.Degrees(Math.Atan2(aim.Z, aim.X));
       if (hitEnemy is not null && OutOfSwingReach(hitEnemy, playerSim))
       {
           _lastEvent = $"{hitEnemy.Runtime.Definition.Name}: out of reach";
           return false;
       }
       return QueueOrSwing(hitEnemy, playerSim);
   }
   ```
   - **`TryClickAction` (`:1745-1757`):** the block from `// Enemy or air: face the click…` through `StartMeleeSwing(hitEnemy, playerSim);` becomes `var playerSim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z); ClickAt(hitEnemy, dir, playerSim);`. The statements are the same, in the same order, plus the buffer.
   - **`_PhysicsProcess`:** call `PumpBufferedClick(playerSim);` once per tick, **after the `foreach (var ev in _playerAttack.Update(dtMs))` loop closes (its closing brace is `:3009`; `:3008` closes the inner `if`) and before `StepSweepKernel(dtMs);` (`:3013`)**. Not inside the loop: there it would run once per attack event.
   - **`TraceReset` (`scripts/CombatWorld.Trace.cs`, `:134-169`):** add `_bufferedClick = null;` beside the Idle assertion, as for the other per-run state. The trace ignores input (`TraceIgnores`), so nothing should ever be buffered at a reset; this makes it true by construction rather than by assumption, now that `WEAPON_SELFTEST` is a second caller of the buffer (§4.7 item 4, which also refuses to run with `COMBAT_TRACE=1`).

**Commit W2a-ii: the swap (the only commit that moves a weapon `FINAL`).**

8. **Delete** `MeleeReach` (`:271`), the `_unarmed` field (`:247`) and its bind (`:545`). The guards at `:1673` (`TryClickAction`) and `:1778` (`StartMeleeSwing`) drop `_unarmed is null`.
9. **The flag, `PlayStrike`, `CurrentStrike()` and `WarnOnce`** (D31):
   - In `CombatWorld.cs`, immediately after `public static bool SweptAttacksEnabled = true;` (`:133`): `public static bool WeaponProfilesEnabled = global::System.Environment.GetEnvironmentVariable("WEAPON_PROFILES") != "0";` with a doc comment naming D31 and attack spec §16.
   - In `CombatWorld.Weapons.cs`: `WarnOnce(string text)` pushes `GD.PushWarning(text)` the first time a given text is seen (a `HashSet<string>`; the same posture as `SweptAttack.SayOnce`). `private PlayerStrike PlayStrike(PlayerStrike resolved) => WeaponProfilesEnabled ? resolved : PlayerStrikes.Unswapped(resolved, _combatData);` is the one place the flag is read on the play path. `private PlayerStrike CurrentStrike() { var s = PlayStrike(PlayerStrikes.Resolve(MainHandWeapon(), _combatData)); if (s.Notice is { } n) WarnOnce("[weapon] " + n); return s; }`. `StartMeleeSwing` warns the same way for the strike it plays.
10. **`OutOfSwingReach` (`:1766-1767`)** becomes an instance method, with its doc comment updated to D4:
    ```csharp
    private bool OutOfSwingReach(LiveEnemy target, (double X, double Y) playerSim)
        => target.Runtime.DistanceTo(playerSim) > CurrentStrike().GateReach + target.Runtime.HurtboxRadius + 0.5;
    ```
    The expression keeps today's operand order, so for bare hands it is bit-identical.
11. **`StartMeleeSwing` (`:1776-1885`)** is restructured as follows. The strike-key block (`:1805-1822`) is replaced by one call to `PlayerStrikes.RigKey` (D30); its comments move into `RigKey`'s doc comment in W1a.
    ```csharp
    private bool StartMeleeSwing(LiveEnemy? hitEnemy, (double X, double Y) playerSim)
    {
        if (_player is null || _pc is null) return false;
        var weapon = MainHandWeapon();
        var resolved = PlayerStrikes.Resolve(weapon, _combatData);   // the item's own class: the rig key
        var strike = PlayStrike(resolved);                          // what play swings (D31)
        if (strike.Notice is { } note) WarnOnce("[weapon] " + note);
        var tags = MeleeTags();
        var swing = strike.Attack;
        SweepSpec? compiled = null;

        if (strike.Projectile is { } proj)
        {
            // D6: compiled now, re-seated at release, in BOTH F10 modes. An arrow is not a limb: no Strike.
            var arrow = SweepCompiler.FromProjectile(proj, "player", playerSim.X, playerSim.Y,
                                                     _player.Position.Y, _playerFacingDeg);
            arrow.HeightGate = CombatHeightGate;
            arrow.DamageContext = new Dictionary<string, object?>
            { ["tags"] = tags, ["baseDamage"] = PlayerStrikes.SwingBaseDamage };
            arrow.VisualTags = new List<string>(tags);
            arrow.WeaponFx = true;
            compiled = arrow;
        }
        else if (SweptAttacksEnabled)
        {
            var pz = TerrainHeightField.H(playerSim.X, playerSim.Y);
            var spec = SweepCompiler.FromAttack(
                strike.Attack, "player", playerSim.X, playerSim.Y, pz, _playerFacingDeg,
                PlayerStrikes.SwingEase(tags, VisualTheme.Rows), sweepDir: _swingParity);   // D32: same chain, one home
            spec.HeightGate = CombatHeightGate;
            spec.HoldFacing = true;
            spec.DamageContext = new Dictionary<string, object?>
            { ["tags"] = tags, ["baseDamage"] = PlayerStrikes.SwingBaseDamage };
            spec.VisualTags = new List<string>(tags);
            spec.WeaponFx = true;
            spec.Strike = new StrikeIdentity(
                Key: PlayerStrikes.RigKey(resolved, weapon?.ItemType, weapon?.Subtype), Family: "player",
                IdentitySalt: weapon?.ItemId ?? WeaponClass.Unarmed,
                BodyRadius: PlayerHurtboxRadius, VisualSize: 1.0,
                Tier: weapon is null ? 1L : (long)weapon.Tier, Weight: PlayerStrikeWeight,
                DamageMult: strike.Attack.DamageMultiplier,          // D14: the class attack's own numbers,
                ShippedWindupMs: strike.Attack.WindupMs,             // PRE-resplit (ResplitForSweep copies)
                ActiveMs: strike.Attack.ActiveMs,
                RecoveryMs: strike.Attack.RecoveryMs,
                Claimed: strike.Claimed);
            var engage = hitEnemy is not null ? hitEnemy.Runtime.DistanceTo(playerSim) : strike.Reach;
            swing = SweepCompiler.ResplitForSweep(strike.Attack, spec, engage,
                                                  hitEnemy?.Runtime.HurtboxRadius ?? 0.4);
            compiled = spec;
        }

        if (!_playerAttack.StartAttack(swing, new Dictionary<string, object?>())) return false;
        _lastEvent = strike.Projectile is null ? "swing!" : "loose!";
        _hands?.PlayAttack(swing.WindupMs, swing.ActiveMs, swing.RecoveryMs);
        _swingParity = -_swingParity;
        _pendingPlayerSweep = compiled;
        if (!SweptAttacksEnabled && strike.Projectile is null)
            _skillVfx?.Wedge(_player.GlobalPosition, -(float)_playerFacingDeg,
                Mathf.DegToRad((float)(SweepCompiler.SubtendedArcDegrees(
                    PlayerStrikes.SwingOffsetForward, strike.Reach, strike.Attack.HitboxArcDegrees) / 2.0)),
                (float)strike.OuterReach, VisualTheme.ColorFor(tags));
        return true;
    }
    ```
    The comment blocks at `:1794-1856` that are still true move with their code. The paragraph claiming the timing site "needs no edit at all" (`:1824-1837`) is replaced by D14's reason. `spec.VisualTags` and `spec.WeaponFx` are set here because the spec is the object handed to the strike at release. Their values are identical to today's look until wave 3. The rig key reads `resolved`, never `strike`, so `WEAPON_PROFILES=0` keeps every item's rig (D31); with the flag on the two are the same object.
12. **The release block (`:2987-3008`).** The condition `if (SweptAttacksEnabled && _pendingPlayerSweep is { } pending)` becomes `if (_pendingPlayerSweep is { } pending && (SweptAttacksEnabled || pending.Kind == SweepKind.Point))`. Inside it:
    - The re-seat lines stay. For the swing, the re-seat is the facing it now holds (D8).
    - The `SpawnSweep` call becomes:
      ```csharp
      SpawnSweep(pending, pending.VisualTags.Count > 0 ? pending.VisualTags : MeleeTags(),
                 VfxBudget.Priority.PlayerTell,
                 pending.Kind == SweepKind.Point
                     ? _player.Position.Y + (float)WeaponFxConfig.Current.PlayerArrowDrawHeight
                     : _player.Position.Y + 0.45f);
      ```
    - The static `else` branch (`:3000-3007`) now builds the class's own footprint through `HitboxDefFromAttack(atk)`, because `atk` is the class attack, **except for a projectile attack**: it is wrapped in `if (atk.ProjectileId is null) { … }`, with the comment "a bow whose arrow was cleared mid-windup (F10 calls ClearSweeps, which nulls the pending sweep) fires nothing - as any F10 mid-windup loses its carrier - never the 0.5-tile/30° projectile stub, which would be a 1.3-tile melee poke". (`RunCombatSelfTest` flips `SweptAttacksEnabled` without clearing; the arrow is unaffected, because the Point arm of the condition fires it regardless.)
13. **Air-click aim for a projectile class (D27), in `CombatWorld.Weapons.cs`:**
    ```csharp
    /// D27: with a bow, an air click aims at the ground point under the cursor (the ray meets the
    /// horizontal plane at the player's feet), not along the camera's heading. Arc classes, and any ray
    /// that cannot meet that plane ahead of the camera, keep the ray's own heading.
    private Vector3 AirAim(Vector3 rayOrigin, Vector3 rayDir)
    {
        if (CurrentStrike().Projectile is null || rayDir.Y > -1e-3f) return rayDir;
        var t = (_player!.GlobalPosition.Y - rayOrigin.Y) / rayDir.Y;
        if (t <= 0f) return rayDir;
        var flat = rayOrigin + rayDir * t - _player.GlobalPosition;
        flat.Y = 0f;
        return flat.Length() < 0.5f ? rayDir : flat;
    }
    ```
    `TryClickAction`'s call becomes `ClickAt(hitEnemy, AirAim(origin, dir), playerSim);`. Input mapping only: the trace scripts `StartMeleeSwing` and ignores input, so no `FINAL` can see it.
14. **`DumpAttackRigs` weapon half (`:2605-2666`):**
    - Delete the `_unarmed` skip block and the "EVERY WEAPON CLASS IS MEASURED ON THE SAME CARRIER" comment.
    - For each class: `var strike = PlayerStrikes.ForClass(cls, _combatData);`, then `spec = SweepCompiler.FromAttack(strike.Attack, "attackfx_probe", 0, 0, 0, 0, ease)` and the identity from `strike.Attack`'s numbers (D14). The dump measures the class rows whatever `WEAPON_PROFILES` says (D31).
    - Print `[attackfx] weapon:<cls> <shape> arc <spec.ArcDegrees:0.00> reach <spec.Radius:0.00> <W>/<A>/<R>ms band <force.Band> root <...>` followed by the sentence.
    - For the bow, also print `[attackfx]   bow: in play the arrow is a Point carrier (travel <MaxRange:0.00>, speed <Speed:0.0>, radius <HitboxRadius:0.00>, flight <ms:0> ms, MaxTargets <n>); this rig is its release stub and is not drawn in play (spec D25)`.
    - The threshold (≥ 9 of 10) and the collision printing are unchanged. The existing summary line prints the actual count against the threshold (`:2662`, `{weaponStructures.Count} DISTINCT STRUCTURES - threshold {weaponThreshold} of 10`); the gate reads that line's count as ≥ 9 and its PASS. The bow's rig is measured on its own stub carrier (outer 1.30, 11.52°).
15. **`ApplyPlayerHit`'s self-test probe:** when `AskedWeaponSelfTest` (§4.7 item 4), `ApplyPlayerHit` adds the hit's `dealt` (`:2079`, the health delta it already computes) to `_weaponProbeDealt[targetId]`. That is the only measure of "damaged" the self-test uses (D29). Nothing else reads it, and it is written only when the variable is set.
16. **`QuitWhenDiagnosticsSettle` (`:2903-2923`):** the early return becomes `if (!AskedCombatSelfTest && !AskedSkillDump && !AskedAttackDump && !AskedBodyDump && !AskedWeaponSelfTest) return;`, `settled` gains `&& (!AskedWeaponSelfTest || _weaponSelfTestDone)`, and `failed` becomes `(AskedCombatSelfTest && !(_selfTestCompared && _selfTestHealthy)) || (AskedWeaponSelfTest && !_weaponSelfTestPassed)`. The quit line names which verdict failed. Without this, `WEAPON_SELFTEST` alone never quits, and with `COMBAT_SELFTEST` it is cut short 10 s after the combat self-test settles (fact 41).

### 4.6 CombatWorld: effects (W3a; one commit, no `FINAL` may change)

1. **The kill switch:** `private static readonly bool WeaponFxOn = global::System.Environment.GetEnvironmentVariable("WEAPON_FX") != "0";` in `CombatWorld.Weapons.cs`.
2. **The config at Build:** in `Build`, after `UpdateLoader.LoadAll` (`:441`), read `WeaponFxConfig.Current` once. If `WeaponFxConfig.LoadWarning` is non-null, push it as one warning, and push each of `Current.Notices` once (prose keys never produce one, D26).
3. **`WarnOnce`** already exists (W2a-ii, item 9). Every warning below goes through it.
4. **`StartMeleeSwing`, both branches.** Compute once, before the branch:
   ```csharp
   var cfg = WeaponFxConfig.Current;
   var (look, lent, notes) = WeaponFxOn
       ? WeaponLook.For(tags, weapon?.Enchantments ?? (IEnumerable<JsonObject>)Array.Empty<JsonObject>(), cfg)
       : (new List<string>(tags), new List<string>(), new List<string>());
   foreach (var n in notes) WarnOnce("[weaponfx] " + n);
   foreach (var w in lent) if (!VisualTheme.Rows.TryGet(w, out _))
       WarnOnce($"[weaponfx] enchantment element '{w}' on '{weapon?.ItemId}' has no visual row");
   var grade = WeaponFxOn && weapon is not null
       ? WeaponGrade.For(weapon.Tier, weapon.Rarity, ItemTooltip.Quality(weapon), cfg)   // Tier is a double; For takes one (§3.3)
       : (1.0, 0, new List<string>());
   foreach (var n in grade.Notices) WarnOnce("[weaponfx] " + n);
   ```
   Then set `arrow.VisualTags = look` and `spec.VisualTags = look` (replacing `new List<string>(tags)`), add `OrnamentBonus: grade.OrnamentBonus` to the `StrikeIdentity`, and give the static (F10) wedge `VisualTheme.ColorFor(look)` in place of `VisualTheme.ColorFor(tags)` (D15). **`DamageContext["tags"]` and the ease keep `tags`** (D15).
5. **`ApplyPlayerHit` (`:2050`)** gains a trailing parameter `bool weaponFx = false`. `ApplyPlayerHit` already has a local `hpBefore` (the target's health, `:2062`), so the new locals use other names.
   - In `CombatWorld.Weapons.cs`, add:
     ```csharp
     /// The equipped weapon's impact scale for THIS hit (spec D18; read at hit time, §11 item 9). 1.0 with
     /// nothing in hand or with WEAPON_FX=0.
     private double GradeScaleNow()
     {
         var w = MainHandWeapon();
         if (!WeaponFxOn || w is null) return 1.0;
         return WeaponGrade.For(w.Tier, w.Rarity, ItemTooltip.Quality(w), WeaponFxConfig.Current).ImpactScale;
     }

     /// Where target-anchored procs stack from (D17): the drawn top - a body's apex, else the sprite top
     /// FloatText already lifts its number to. One rule with the damage number's.
     private static Vector3 DrawnTop(LiveEnemy target) => target.Node.GlobalPosition + Vector3.Up *
         (target.BodyActive ? target.Body!.Apex : FxManager.SpriteTopLift);

     /// Where attacker-anchored procs play (D17): at the player's hands, 0.6 tiles along the facing, so a
     /// heal is in view in first person and at the chest in third person.
     private Vector3 HandsAnchor()
     {
         var r = Mathf.DegToRad((float)_playerFacingDeg);
         var fwd = new Vector3(Mathf.Cos(r), 0f, Mathf.Sin(r)) * 0.6f;
         return (_hands?.PivotWorld ?? _player!.GlobalPosition + Vector3.Up * 0.85f) + fwd;
     }
     ```
   - **`scripts/FxManager.cs` (`:17-18`):** the literal becomes `public const float SpriteTopLift = 1.9f;`, and `FloatText` lifts by it. Same number; one copy.
   - Immediately before `var res = _orch.PlayerAttackEnemyWithTags(` (`:2063`; `hpBefore` is the line above it, `:2062`), insert:
     ```csharp
     // Spec D17: what this hit DOES is read from state before and after the certified call, never re-derived.
     var observeProcs = weaponFx && WeaponFxOn && at is not null && _pc is not null;
     var stBefore = observeProcs ? StatusVisualSnapshot.From(target.Runtime.StatusManager.ActiveEffects) : null;
     var playerHpBefore = observeProcs ? _pc!.Health : 0.0;
     var knockBefore = observeProcs ? target.Runtime.KnockbackDurationRemaining : 0.0;
     ```
   - `:2111`, `if (at is { } pt) ImpactBurst.Play(this, pt, outward, look);`, becomes:
     ```csharp
     if (at is { } pt)
     {
         var gradeScale = weaponFx ? GradeScaleNow() : 1.0;
         ImpactBurst.Play(this, pt, outward, look, (float)gradeScale);
         if (stBefore is not null)
         {
             var outcomes = HitOutcome.Between(
                 stBefore, StatusVisualSnapshot.From(target.Runtime.StatusManager.ActiveEffects),
                 playerHpBefore, _pc!.Health, knockBefore, target.Runtime.KnockbackDurationRemaining);
             if (AskedWeaponSelfTest) _weaponProbeOutcomes[targetId] = outcomes;   // §4.7 item 4, keyed by target
             if (outcomes.Count > 0)
                 WeaponProcFx.Play(this, DrawnTop(target), HandsAnchor(), outcomes, gradeScale, WeaponFxConfig.Current);
         }
     }
     ```
   - The status, health and knockback reads are reads only. The certified call and everything after `:2111` are untouched.
6. **`StepSweepKernel` (`:2225`):** `ApplyPlayerHit(c.TargetId, tags, baseDamage, at, outward, look);` becomes `ApplyPlayerHit(c.TargetId, tags, baseDamage, at, outward, look, c.WeaponFx);`. The static path at `:3061` passes nothing: it has no contact point and draws neither an impact nor procs, as today.
7. **The proc tally for acceptance J:** when `VFX_VERBOSE=1` (read once), `CombatWorld` prints `[weaponfx] procs drawn=<WeaponProcFx.DrawnTotal> refused=<WeaponProcFx.RefusedTotal>` on the arbiter's diagnostic cadence (`vfx-limits.json` `diagnostics.windowSeconds`).

### 4.7 Trace arms, loadouts and the weapon self-test

1. **Loadout grammar (W0, `CombatWorld.Weapons.cs`):** `<entry>[;<entry>]`, where each entry is `[main:|off:]<itemId>[+<enchantmentId>...]` and the slot defaults to `main`. For example `iron_shortsword+fire_aspect+knockback+lifesteal`, or `off:iron_round_shield`. **The empty spec `""` (and its alias `none`) is valid and means bare hands:** both slots cleared, no enchantments. `ApplyLoadout(string spec, out string error) → bool`:
   - Set `mainHand` and `offHand` to null. For `""` or `none` (after `Trim()`), stop here and succeed.
   - For each entry: `EquipDb.CreateEquipmentFromId(id)`, or fail naming the id. An `off:` entry with any `+<enchantmentId>` fails ("enchantments on the offhand are not drawn by the look and cannot happen in play", D9, D23). For each enchantment, find the `RecipeDatabase.Recipes` value with `IsEnchantment && OutputId == enchId`, or fail. Then `item.CanApplyEnchantment(null, recipe.ApplicableTo as JsonArray)` must be `Ok`, or fail with its `Reason` (D23). Call `item.ApplyEnchantment(enchId, recipe.EnchantmentName, (JsonObject)recipe.Effect.DeepClone())`, and fail on `Ok == false` with its `Reason`.
   - Assign `_pc.Equipment.Slots[slot] = item` directly (D23; fact 32).
   - Print `[weapon] loadout <spec> -> main=<id|empty> off=<id|empty> enchantments=<n>`.
2. **`WEAPON_LOADOUT=<spec>` (W0):** applied once, by one line `ApplyLoadoutFromEnv();` added immediately after `InitBodies(contentRoot, enemyDb);` (`scripts/CombatWorld.cs:610`), the last statement of `Build` (which starts at `:382`); the method lives in `CombatWorld.Weapons.cs`. An unset or empty (after `Trim()`) variable is unset: nothing is applied and no slot is touched. On failure: one `GD.PushError` and the slots stay empty.
3. **`COMBAT_TRACE_WEAPON=<spec>` (W0, `CombatWorld.Trace.cs`):** in `TraceReset`, after the health reset and the Idle assertion, and only when the variable is set to a non-empty value (after `Trim()`; empty is unset, so A0 stays untouched), call `ApplyLoadout`. A failure is `TraceFail("loadout: <error>")`. The first trace line (`:80-82`) becomes, literally, `GD.Print($"[trace] seed={_worldSeed} mode={ModeName(Mode).ToLowerInvariant()} requested={requested} weapon={weapon}")`, where `requested` is `BODY_MODE` trimmed and lower-cased, or `unset`, and `weapon` is the trimmed `COMBAT_TRACE_WEAPON`, or `none`. `ModeName` returns `SPRITE`/`PORTRAIT`/`MESH` (`CombatWorld.Bodies.cs:141-146`), so the lower-casing is what makes the header read `mode=mesh`, the exact string every gate and Appendix B cell requires. It prints the arm that actually ran, not "sprite" for an unset request (fact 40). W2a-ii appends ` profiles={(WeaponProfilesEnabled ? "on" : "off")}` to the same line (D31). With the variable unset, `TraceReset` touches no slot, so the bare arm is unchanged.
4. **`WEAPON_SELFTEST=1` (W2a-ii; the proc probe is added at W3a).** Flags in `CombatWorld.Weapons.cs`: `AskedWeaponSelfTest` (read once), `_weaponSelfTestDone`, `_weaponSelfTestPassed`, `_weaponProbeDealt` and `_weaponProbeOutcomes` (both `Dictionary<string, …>` keyed by target id; W2a-ii item 15, §4.6 item 5). Quit and exit code: W2a-ii item 16.
   - **Refusals.** With `COMBAT_TRACE=1` it refuses to start, with one `GD.PushError` and `RESULT FAIL trace-conflict`; with `WEAPON_PROFILES=0`, likewise, with `RESULT FAIL profiles-off` (its expectations are the class rows, D31). It waits for `COMBAT_SELFTEST` to finish when both are set.
   - **The arena (D29).** It enters the sandbox the way the trace does (`ToggleCombatSandbox()` at t = 3 s, then 30 floor ticks and streaming idle). Then, once: `ClearSweeps(); _hitboxes.Clear(); ClearStreamedEnemies();` and `_sandboxRestockIn = double.PositiveInfinity` for the rest of the run (`SandboxUpkeep` returns while it is positive, `:1387-1388`). It picks the probe heading: the first of 0°, 45°, …, 315° along which `TerrainHeightField.H` stays within ±0.25 tiles of the player's height at every 0.25-tile sample out to 12 tiles; none → `RESULT FAIL no-flat-heading`. Every target below is pinned on that heading, "dead ahead" means along it, and every swing faces it.
   - **Probe targets** are `wolf_elder` (600 HP, hurtbox 0.8; every arm's largest hit, `inferno_blade` 155 × 2 on a crit before STR and titles, is under its health), spawned through the spawn call `RestockSandbox` uses, and only for the probe that needs them. **Every probe target is pinned more than 1.5 tiles from the player** (the nearest is the procs probe at 2.0), beyond every enemy's hard-coded `attackRange` (fact 36).
   - **The probe hook** runs every tick immediately after `if (_sandbox) SandboxUpkeep(delta);` (`:2965`), before the pose pass, so a pin reaches the hurtbox the same tick. It pins each probe target's sim position and full health, sets `Runtime.State = AiState.Idle`, sets `Runtime.AttackCooldown = 3600.0` (so `CanAttack()`, `EnemyRuntime.cs:465-469`, is false whatever the state), and, for the proc probe only, sets the player's health to 50% (fact 26). **The pin does not hold the AI for the whole tick, and nothing depends on it doing so:** a hit sets `Chase` (`aggroOnDamage`, `EnemyRuntime.cs:184-188`) and the same tick's `UpdateAi` (`:3074`) runs `AiChase`, which turns `Attack` only at ≤ 1.5 tiles (`EnemyRuntime.cs:346-352`) and otherwise steps the target at most `Speed × 2 / 60` ≈ 0.05 tiles toward the player; the next tick's pin puts it back. Distance and the cooldown are what keep a probe target from swinging. **"Probe invalid"** is a probe target that dies, or that has armed an attack: `Runtime.AttackPhase != "idle"`, a non-null `PendingSweep`, or a live carrier in the kernel whose `OwnerId` is its entity id. It fails the arm, never passes it. The AI state is not part of the rule, because it legitimately reads `Chase` after every hit.
   - **Measures.** "Damaged" is `_weaponProbeDealt[targetId] > 0`, recorded inside `ApplyPlayerHit` (W2a-ii item 15), cleared before each probe. Never health read after the pin.
   - **Arms, in order:** none (bare), `iron_shortsword`, `inferno_blade`, `copper_dagger`, `steel_battleaxe`, `iron_warhammer`, `copper_spear`, `fire_crystal_staff`, `pine_shortbow`, `steel_sickle`. Each arm starts with `ApplyLoadout(<its spec>)`; the bare arm's spec is `""`, which clears both hands. That matters because `COMBAT_SELFTEST`, which this test waits for, leaves `iron_shortsword` in `mainHand` (`CombatWorld.cs:2798-2804`), and the bare arm would otherwise measure a sword against bare-hand expectations. Each arm prints one line, `[weapontest] <arm> class=<c> gate=<P|F> in=<P|F> out=<P|F> hold=<P|F|-> [bow=<P|F>] contact=<ms> [predicted=<ms>]`, and the run ends with `[weapontest] RESULT PASS <n>/<n>` or `RESULT FAIL <list>`.
   - **The observation window.** For an arc class, a probe watches until the attack state machine returns to Idle. **For the projectile class it watches until no player-owned Point carrier is live, plus one tick** (the arrow outlives the swing: the bow is Idle 1,200 ms after the click, and an arrow at the edge of its range lands at about 1,429 ms, §2.1).
   - **gate:** a **gated click**, `ClickAt(target, …)`, with the target pinned dead ahead at `g − 0.05`, where `g = strike.GateReach + target.HurtboxRadius + 0.5`, must start a swing (return true) **and** damage the target within the window. At `g + 0.05`, `ClickAt` must return false, start no swing and fill no buffer. (The first half is what makes this check able to fail on a wrong `GateReach`: a gate that admits a click the carrier cannot land fails it.)
   - **in:** with the target pinned dead ahead at `strike.OuterReach + target.HurtboxRadius − 0.05` (the bow: `MaxRange + HitboxRadius + h − 0.05`), an **air** swing (`ClickAt(null, aim along the heading, …)`) damages it within the window.
   - **out:** the same at `+ 0.10` further (0.05 beyond the contact limit), with no damage within the window.
   - **hold:** during the **in** swing, at the hook, on every tick where `_playerAttack.Phase == AttackPhase.Active` (read at the hook): first, if no release value is recorded yet, record the live player-owned Arc carrier's `FacingDeg` as the release value; then add 90° to `_playerFacingDeg`. On every such tick the carrier's `FacingDeg` must equal the release value. **The ordering is the point.** The hook runs before the attack-phase loop (`:2982-2998`) that turns the phase to Active and re-seats `pending.FacingDeg = _playerFacingDeg` on the release tick. At the hook on the release tick the phase still reads Windup, so the re-seat captures the unrotated aim, and the rotation starts the tick after, when the carrier already exists. Arc classes only; the bow prints `hold=-`.
   - **contact (asserted for the bow).** Printed for every arm: the ms from the accepted click to the first damage, and from release to the first damage. For the bow's **in** probe it is also asserted: `|contact − predicted| ≤ 2 ticks (33.4 ms)`, where `predicted = 600 + 1000 × (d − 0.3 − h) / 12` with `d` the pinned distance (≈ 1,429 ms at h 0.8). The two ticks are the release tick's quantisation and the kernel stepping the arrow on its spawn tick. A wrong speed, windup or travel moves contact by 100 ms or more, and an arrow cut short never reaches `d`.
   - **bow** (pine_shortbow only): two targets pinned dead ahead at 4.0 and 6.0 tiles. One arrow damages the 4.0 one and not the 6.0 one, and no player-owned Point carrier is live on the tick after the hit.
   - **buffer** (iron_shortsword only; one extra line): a `QueueOrSwing(null, playerSim)` made 150 ms before the cycle ends starts a second swing within one tick of Idle. One made 400 ms before the cycle ends starts none.
   - **procs** (W3a): loadout `iron_shortsword+fire_aspect+knockback+lifesteal`, a gated click `ClickAt(target, …)` at a target pinned dead ahead at **2.0 tiles** (inside sword_1h's 2.80 + 0.8 contact limit and its 3.3-tile gate at hurtbox 0.8, outside the enemy's 1.5), `_weaponProbeOutcomes` cleared before the swing. After the hit, `_weaponProbeOutcomes[targetId]` is exactly `[status:burn, heal, knockback]`. Keyed by the probe target's id, so no other hit can overwrite it. Run with `WEAPON_FX=0`, there is no entry for the target after the hit (nothing was observed) and the line prints `procs=off`; an entry under `WEAPON_FX=0` is a FAIL.

### 4.8 ProvingGround (W2b, W3b), tooltip (W3c)

1. **W2b, `scripts/tools/ProvingGround.cs`:**
   - Delete `PlayerMeleeReach` (`:162`).
   - `AttackEntry` (`:319-335`) gains `public PlayerStrike? Strike;`, set on every weapon row and null on enemy rows. A weapon row's class is `Strike.Class`, never something parsed back out of its key (an alarm probe's key is `"weapon:whip"`, and `ForClass("whip")` throws by design, §3.1).
   - `BuildWeaponCatalogue` (`:759`): each class row takes `var strike = PlayerStrikes.ForClass(cls, loader)` and builds its identity's timings and its printed `(W/A/R ms)` from `strike.Attack` (D14); `Strike = strike`.
   - `BuildAlarmProbes` (`:830`, the whip, buckler and bare-hands probes; not a second catalogue): each probe takes `var strike = PlayerStrikes.ResolveWords(null, subtype, tags, loader)`, its key from `PlayerStrikes.RigKey(strike, null, subtype)` (which replaces the hand copy at `:836-848` and its "liability" comment, D30), its timings from `strike.Attack`, and `Strike = strike`. For all three the class is `unarmed`, so the carrier is unchanged.
   - `CompileEntry` (`:1131-1146`): a weapon row compiles from `e.Strike!.Attack`, not from a fresh unarmed bind. Its doc comment changes from "the carrier is _unarmed's" to "the carrier is the row's own class attack".
   - `:1631` becomes `GetWeaponAttack("unarmed", weaponRange: CombatGen.WeaponReach(WeaponClass.Unarmed))`.
   - Add one catalogue row, **`arrow`**, with `Strike = PlayerStrikes.ForClass("bow", loader)`:
     - `AttackEntry` gains `public bool IsArrow => Strike?.Projectile is not null;`. Only this row is true.
     - **Its `Id` is a display-only identity**, never handed to a rig: `Key: ""`, `Family: "player"`, `IdentitySalt: "arrow"`, `BodyRadius: PlayerBodyRadius`, `VisualSize: 1.0`, `Tier: 1`, `Weight: PlayerStrikeWeight`, and `DamageMult`, `ShippedWindupMs`, `ActiveMs` and `RecoveryMs` from `Strike.Attack`, with `Claimed: false`. It exists because `AttackEntry.Id` is non-nullable and dereferenced on every row (`:321`; `StartAttack` reads `e.Id.BodyRadius` and `e.Id.RecoveryMs`, `:1356`, `:1372`), and `PG_SELFTEST` walks every row through `ShowRigSentence` and `PlayAttack` (`:1761-1774`). A null `Id` would throw there.
     - `DeriveRig` (`:1179-1187`) returns `(RigPlan.NoneBecause("an arrow is not a limb (spec D6)"), ForceProfile.Neutral(AttackRig.Tuning))` for an arrow row, before it calls `ForceProfile.From` or `AttackRig.For`, so no rig is ever derived on the 10-tile Point spec (fact 17).
     - It is `IsWeapon = true` (it is played at the dummy, like the class rows), so `CompileEntry` tests `IsArrow` **before** its `IsWeapon` branch and gives it **its own branch** (it is not an arc): `SweepCompiler.FromProjectile(e.Strike.Projectile!, ownerId, 0, 0, 0, facing)` aimed at the dummy, with `WeaponFx = true` (so it draws the player-arrow streak, D19), no `Strike` identity on the spec, and drawn at `PlayerArrowDrawHeight`.
     - It is appended **after `BuildAlarmProbes` has set `_alarmCount` (`:874`)**, so `_weaponKeyCount` (`:819`) still counts 10 classes and the alarm count is unchanged; the three count lines (`:384`, `:967`, `:1839`) gain `+ 1 arrow`.
   - The `weapon:bow` row keeps its rig on the release stub and gets the remark "the draw gesture; not drawn in play until a player windup visual exists (spec D25)".
   - `PG_SELFTEST` must stay green.
2. **W3b, `ProvingGround.cs`:**
   - **Enchant rows**, each on `iron_shortsword` with the look from `WeaponLook.For` and real recipe effects (load `RecipeDatabase` the way `CombatWorld.Build` does, base plus `UpdateLoader.LoadAll`): `fire_aspect`, `frost_touch`, `poison`, `lightning_strike`, `lifesteal`, `knockback`. Each row's impact plays `WeaponProcFx.Play` with **`WeaponFxProbe.ObservedOutcomes(contentRoot, item)`**: the outcomes the real orchestrator produces for that enchanted weapon, not a hand-written list (D16, D17). The heal row's anchor is the caster's hands-equivalent point (`caster + Up × 0.85 + 0.6 along the facing`).
   - **Grade rows (D18), one class and one element, differing only in grade:** three `sword_1h` rows with `iron_shortsword`'s look (`physical, slashing, single`; slashing row, sibling `streak`, base ornament count 2), whose identities carry the grade of: (a) tier 1, common, no quality → scale 1.000, ornament bonus 0 → **count 2**; (b) tier 2, uncommon, `Masterwork` (the `steel_longsword` combination) → 1.05 × 1.00 × 1.06 = **1.113**, bonus 1 → **count 3**; (c) tier 4, legendary, `Legendary` (the `inferno_blade` combination) → 1.18 × 1.12 × 1.10 = **1.454**, bonus 2 → **count 4**. The grades come from `WeaponGrade.For`, which the row prints; only the grade differs between the rows, so any visible difference is grade.
   - **Stacking row (added in the follow-up round, review wpn-proc-stacking-unshown, 2026-10-03):** one row, `stack` / `fire_aspect_knockback_lifesteal`, on `iron_shortsword` enchanted with `fire_aspect`, `knockback` and `lifesteal`. That is the `WEAPON_SELFTEST` proc probe's loadout (`CombatWorld.ProcProbeLoadout`) and acceptance J's. Every enchant row carries one outcome, so none of them shows item 6's stacking index; this row's one hit carries three outcomes from `WeaponFxProbe` (`status:burn`, `heal`, `knockback`). It is captured as one game frame at the enchant rows' proc age, `seqMs` 160. Its swing and its `seqMs` 30 impact would only repeat the enchant rows' frames. The row is placed after the enchant rows. Every other PNG and manifest entry stays byte-identical, so the row is additive.
   - **Miss rows:** `lightning_chain_whip`, `iron_round_shield`, `steel_sickle`.
   - **`PG_WEAPON_SHOT=<dir>`** (windowed; the dummy renderer saves nothing, so a headless run refuses loudly, as does a `<dir>` inside the Godot project, both following BodyLab's `BODY_SHOT` rules). It draws a floor ruler: thin quads every 0.5 tile along +X from the caster to 4.0 tiles (to 11.0 for the arrow shots), whole tiles twice as long and labelled with `Label3D`. It then captures the §7 list with the caster at the origin facing +X, stepping ProvingGround's own `SweepSystem` by fixed 1/60 s ticks. **The render clock is frozen too (fact 43), by parent, not by handle:** the shot path owns one `Node3D _shotRoot = new() { ProcessMode = ProcessModeEnum.Disabled }` and passes it as `parent` to every `SweptAttack.Show`, `ImpactBurst.Play` and `WeaponProcFx.Play` it makes, so every carrier and burst it creates inherits Disabled (§4.4 item 4). Before each capture it calls `AdvanceForShot(seqMs)` on every `ImpactBurst` and `SweptAttack` among `_shotRoot.GetChildren()`, all by the same amount; saving happens after `RenderingServer.FramePostDraw`; after the save it frees `_shotRoot`'s children. It writes `<dir>/manifest.json`: one object per PNG with `id`, `row`, `u` or `ms`, `seqMs` (the age every burst in the frame was advanced to), `expectOuterReach`, `expectArcDeg`, `expectLook` (the resolved row key), `expectOutcomes` (from `WeaponFxProbe`), and for grade rows `expectImpactScale` and `expectOrnamentCount`; for the arrow `expectStreakTiles` (1.80) and `expectAspect` (3.0). The stacking row also gets a `stack` block (`ShotStack`):
     - `expectTargetStack` (2).
     - `expectProcAnchors`: each outcome's anchor, k and lift, stated from item 6's rule rather than from `WeaponProcFx`.
     - `procsAt`: where the bursts actually sit, read off `_shotRoot`'s children. The impact is played first, so every later burst is a proc.

     The run fails if the two disagree by more than 0.001 tiles, if fewer than two target procs stack, if two target procs share one point, or if a proc does not draw.
3. **W3c, `scripts/ItemTooltip.cs` (`:41`):** for an equipment item whose slot is `mainHand`, the line
   `Attack speed … · Weight … · Range {eq.Range}` becomes `Reach {OuterReach:0.0} tiles · Arc {sub:0}° · Cycle {W+A+R+CD:0} ms · Weight {eq.Weight:0.##}`. `sub` is `SweepCompiler.SubtendedArcDegrees(0.8, Reach, Attack.HitboxArcDegrees)`, from the strike play swings: `var r = PlayerStrikes.Resolve(eq, Loader); var s = CombatWorld.WeaponProfilesEnabled ? r : PlayerStrikes.Unswapped(r, Loader);` with `private static readonly CombatDataLoader Loader = new();`. The tooltip is in wave 3, not wave 2, because it reads the flag W2a-ii adds (a task calls only earlier waves).
   - For a bow: `Arrow {OuterReach:0.0} tiles · Cycle {…} ms · Weight …`.
   - For a claimed-but-unresolved item, append ` (no weapon class: swings as bare hands)`.
   - Other slots keep today's line minus `Range`.

### 4.9 Every site of the old reach, after the change

| Site | Before | After |
|---|---|---|
| `CombatWorld.cs:247` | `private AttackDefinition? _unarmed;` | deleted |
| `CombatWorld.cs:271` | `MeleeReach = 1.8` | deleted |
| `CombatWorld.cs:545` | `_unarmed = …("unarmed", weaponRange: 1.8)` | deleted |
| `CombatWorld.cs:1767` | `MeleeReach + …` | `CurrentStrike().GateReach + …` |
| `CombatWorld.cs:1857` | `: MeleeReach` | `: strike.Reach` |
| `CombatWorld.cs:1846-1849` | `_unarmed.*` | `strike.Attack.*` |
| `CombatWorld.cs:2605-2643` | `_unarmed` for all ten | `PlayerStrikes.ForClass(cls, …)` |
| `ProvingGround.cs:162` | `PlayerMeleeReach = 1.8` | deleted |
| `ProvingGround.cs:761`, `:832`, `:1139` | `weaponRange: PlayerMeleeReach` | `PlayerStrikes.ForClass(cls, loader)` / `ResolveWords(…)` / `e.Strike!.Attack` |
| `ProvingGround.cs:1631` | `weaponRange: 1.8` | `weaponRange: CombatGen.WeaponReach(WeaponClass.Unarmed)` |
| `SweptCombatIntegrationTests.cs:86`, `:185`, `:197` | `weaponRange: 1.8` | `PlayerStrikes.ForClass(WeaponClass.Unarmed, loader).Attack` / `CombatGen.WeaponReach(WeaponClass.Unarmed)` |
| `AttackRigTests.cs:93-96` | unarmed at 1.8 for every class | `PlayerCarrier(cls)` from `PlayerStrikes.ForClass(cls, new CombatDataLoader()).Attack` |
| `BodyPoseTests.cs:407` | unarmed at 1.8 | the class's own attack, as above |

**Other second copies retired in the same change:**

| Site | Before | After |
|---|---|---|
| `CombatWorld.cs:1805-1822` (strike key) | inline three-branch rule | `PlayerStrikes.RigKey` (W2a-ii) |
| `ProvingGround.cs:836-848` (alarm-probe key) | a hand copy of the above | `PlayerStrikes.RigKey` (W2b) |
| `AttackRig.cs:791` | `"weapon:" + weaponClass` | `PlayerStrikes.WeaponKeyPrefix + weaponClass` (W1e) |
| `CombatWorld.cs:1919-1931` (`MeleeTags`) | inline effectTags-or-physical rule | `PlayerStrikes.DamageTags` (W2a-i) |
| `CombatWorld.cs:1792`, `:3061` | literal `10.0` | `PlayerStrikes.SwingBaseDamage` (W2a-i) |
| `CombatWorld.cs:1788` (the swing's ease) | inline `EaseForArchetype(VisualTheme.ArchetypeFor(tags))` | `PlayerStrikes.SwingEase(tags, VisualTheme.Rows)` (W2a-ii; D32) |
| `SkillGrammar.cs:218-221` | private `RarityRank` | `Rarity.Rank` (W1e) |
| `FxManager.cs:18` | literal `1.9f` | `FxManager.SpriteTopLift` (W3a) |

`WeaponStructureTests` (§6) greps for the old reach forms, so a missed site fails the build.

---

## 5. Determinism and parity

**Deterministic visuals.** Everything new is a pure function of data and sim state: the look, the grade, the outcomes (ordered statuses by ordinal id, then heal, then knockback), the burst positions (the target's drawn top plus `lift × k`; the hands anchor), the arrow's streak (its own `Radius`, `DurationMs` and `trailMs`), the proc budget check (the arbiter's own counters, D28). There is no RNG, no clock and no frame index. The only clocks are render-clock presentation: the existing post-sim fades (`ImpactBurst`'s `Sequence`, `SweptAttack`'s fade) and the procs' `delayMs`, which counts down inside `ImpactBurst` on the same clock. `PG_WEAPON_SHOT` freezes all three and ages them by exact amounts through `AdvanceForShot` (§4.8), so a screenshot is a pure function of its manifest entry. The rig's micro-variation seed is unchanged (`Key + ":" + IdentitySalt`), and `OrnamentBonus` changes a count the structure key excludes.

**Presentation never touches the sim, except where it IS the change.** The gameplay change is W2a-ii, and nothing else, and `WEAPON_PROFILES=0` reverts it at runtime (D31). The arrow, the hold and the buffer are gameplay too, landed where the trace can see them separately. The two kernel edits that are sim (D7: the capped admission order, the Point solve) land inert at W1b: nothing before W2a-ii sets `MaxTargets` or spawns a Point carrier, so every Wave-1 `FINAL` equals W0, and `UncappedCarriersAreUnchanged` proves byte-identity for the carriers that do exist. A third kernel edit is sim and is NOT behind `WEAPON_PROFILES`: the arc first-contact rule (D3; Appendix D, W2G1), which landed after W2a-ii, moved no trace `FINAL` (every W2 and profiles-off cell held), and changes what every arc carrier, the enemies' included, touches at the rim of its reach; `WEAPON_PROFILES=0` therefore gives today's swings on the corrected solve, not the pre-fix one.

### 5.1 Trace arms

`COMBAT_TRACE=1 COMBAT_TRACE_QUIT=1 [COMBAT_TRACE_WEAPON=<spec>] [BODY_MODE=<m>] [WEAPON_FX=0] [WEAPON_PROFILES=0]`. It runs the Godot console binary that `python launch.py --dry-run` prints, with `--path Game-1-Godot`, optionally `--headless` and `--max-fps 30`, and holds the heavy-run lock as previous waves did. From W0 on the header prints the arm that actually ran, `[trace] seed=<seed> mode=<sprite|portrait|mesh> requested=<…|unset> weapon=<spec|none>` in lower case (fact 40, §4.7 item 3), and from W2a-ii it ends ` profiles=<on|off>`. **An Appendix B cell is valid only from a log whose header says `mode=mesh`**; a cross-mode cell at the final gate is valid only from a log whose header names that mode; a cell in the `WEAPON_PROFILES=0` column is valid only from a log whose header also says `profiles=off`. That column takes one uncapped run per arm, with no control pair: its prediction is equality with W0, whose own control pair was equal, and a frame-paced difference could only break that equality, never fake it.

| Arm | `COMBAT_TRACE_WEAPON` | Class after | Purpose |
|---|---|---|---|
| A0 | (unset) | unarmed | the existing bare-hand trace; `FINAL 8f2e12f7e27871ca` |
| A1 | `iron_shortsword` | sword_1h | |
| A2 | `inferno_blade` | sword_2h | |
| A3 | `copper_dagger` | dagger | |
| A4 | `steel_battleaxe` | axe | |
| A5 | `iron_warhammer` | hammer_2h | |
| A6 | `copper_spear` | spear | |
| A7 | `fire_crystal_staff` | staff | |
| A8 | `pine_shortbow` | bow | the arrow |
| A9 | `steel_sickle` | unarmed (claimed, unresolved) | proves unresolved items are unchanged |
| A10 | `off:iron_round_shield` | unarmed (one hand) | proves the offhand-fallback removal is presentation only |
| A11 | `iron_shortsword+fire_aspect+knockback+lifesteal` | sword_1h | enchantments in the sim; the WEAPON_FX on/off pair |

There is no mace arm: no shipped item reaches mace (§2.2).

### 5.2 Predictions, each one a gate

| After | Must hold |
|---|---|
| **W0** (harness only) | Every arm's control pair is equal: uncapped against `--max-fps 30`, in the default arm (Mesh; the header reads `mode=mesh requested=unset weapon=<the arm's spec, or none>`). A0 prints `8f2e12f7e27871ca`. The twelve `FINAL`s are recorded in Appendix B, column "W0". |
| **Wave 1A, Wave 1C** (inert seams; Wave 1B runs no trace, §9) | All twelve `FINAL`s equal W0. |
| **W2a-i** (hold, one hand, buffer, hands) | All twelve `FINAL`s equal W0. Why: every arm still swings the unarmed attack; no trace click lands in an active window (fact 33), so the hold changes nothing; the buffer and `ClickAt` live on the input path the trace ignores, and `TraceReset` clears the buffer; `PlayerStrikes.DamageTags` and `SwingBaseDamage` return what `MeleeTags()` and the literal did; and A10's tags and damage are identical with or without the fallback. |
| **W2a-ii** (the swap) | A0, A9 and A10 equal W0. A1-A8 and A11 **differ** from W0, and each one's control pair is equal. The new `FINAL`s are recorded in Appendix B, column "W2". **With `WEAPON_PROFILES=0`, A1-A11 equal their W0 values** (column "W2a-ii, profiles off"): the flag really reverts the sim (D31). Why: `Unswapped` hands back the cached unarmed definition, `PlayStrike` feeds it to the gate, the swing and the identity, the rig key is presentation, and W2a-i moved no `FINAL`. The commit message carries §2.1's, §2.2's and §2.4's tables and names this as the deliberate re-baseline. |
| **Wave 3** (effects) | All twelve equal their W2 values. A11 with `WEAPON_FX=0` equals A11 without it. |
| **Final gate** | All twelve equal W2. A0, A1, A8 and A11 are equal across `BODY_MODE` sprite, portrait and mesh. A1-A11 with `WEAPON_PROFILES=0` still equal W0. |

If an arm changes where the table says it must not, or stays the same where it must change, the gate fails. For example, A1 equal to W0 after W2a-ii means the swap did not reach the swing.

**Why the bare hash cannot move.** `PlayerStrikes.ForClass("unarmed")` asks the same loader for the same cache key `("unarmed", 1.8, 1.0)` and gets the very object `_unarmed` held. The gate is `1.8 + h + 0.5` in today's operand order. The air-swing engagement is the same 1.8. `PlayerStrikes.DamageTags` returns the same list `MeleeTags()` built, `PlayerStrikes.SwingEase` runs the same two calls the inline ease did, and `SwingBaseDamage` is the same double `10.0`. The hold applies the same double the re-seat wrote, because nothing writes the facing between re-seat and expiry in the trace. The trace never spawns a Point carrier or a capped one in A0. `VisualTags`, `WeaponFx` and every look are presentation. The outcome reads are reads.

---

## 6. Tests

Every test states what it asserts and how it can fail. A test that cannot fail is not counted. Each new test file names, in its header comment, the mutation that turns it red. Core tests are in `tests/Game1.Core.Tests/`, visual tests in `tests/Game1.Visual.Tests/`. **Where a test types the spec's numbers (§2.1, §2.4) and the code disagrees, the task stops and reports the cell; it never edits the typed value to match.**

**`PlayerStrikeTests.cs` (new, W1a)**
- *`TheUnarmedStrikeIsTheBootDefinition`:* `ForClass("unarmed", loader).Attack` is reference-equal to `loader.GetWeaponAttack("unarmed", 0, 1.8, 1.0, null)`, and its `Reach == 1.8` and `GateReach == 1.8` exactly. Fails if the unarmed row's Radius or the gate algebra changes.
- *`EveryClassMatchesTheAnnouncedTable` [Theory × 10]:* for all ten, Reach, OuterReach (±1e-9), the four timings and GateReach against §2.1, typed into the test. **For the nine arc classes** also the subtended arc (±0.01°), the **"Windup after re-split at 1.5 tiles"** column (±0.1 ms; `ResplitForSweep(strike.Attack, FromAttack(strike.Attack, …), 1.5, 0.4)`) and the **Band** column (`ForceProfile.From(identity, spec).Band`, with the identity built exactly as D14 builds it in `StartMeleeSwing`). **For the bow** it asserts no arc and no band (the arrow builds no identity in play, D6; its §2.1 cells describe the release stub) and asserts instead `Projectile` non-null, `MaxRange` 10, `OuterReach` 10.30 and `GateReach` 9.50. This is the announcement as a test, so an unannounced re-tune fails here.
- *`TheUnswappedStrikeIsTodaysSwing`* (D31): for `iron_shortsword`, `frostbite_hammer` and `pine_shortbow`, `Unswapped(Resolve(item), loader).Attack` is reference-equal to the bare-hand definition, its `Reach` and `GateReach` are 1.8, its `Projectile` is null, and its `Claimed`/`Resolved` equal the resolved strike's; `RigKey(Resolve(item), …)` is still `weapon:sword_1h`, `weapon:hammer_2h` and `weapon:bow`. Fails if the flag-off strike keeps any class number, or if the rig key is taken from the unswapped strike.
- *`NoMeleeCarrierIsLongerThanTheBound`:* every arc class has `OuterReach <= MaxMeleeOuterReach`. Fails if someone sets staff to 8.
- *`TheGateNeverAdmitsAClickTheCarrierCannotLand` [Theory × 10]:* `GateReach + 0.5 <= OuterReach − 0.3 + 1e-9` for every class (equality holds for all ten today). Fails on a wrong gate formula, for example the bow's `− 0.8` written as `+ 0.8`.
- *`UnresolvedItemsSwingAsBareHandsAtBareHandReach` [Theory over the 6 shipped claimed-unresolved mainHand items, loaded from content: `lightning_chain_whip`, `steel_sickle` and the four fishing rods]:* `Class == "unarmed"`, `Reach == 1.8`, `!Resolved`. Fails if `item.Range` leaks in (the fishing rods have range 5-10). The seventh claimed-unresolved item, `iron_round_shield` (subtype `buckler`), is offHand-only, never swung (D9), and pinned by `WeaponClassTests`.
- *`ShippedBowsFireNonPiercingArrows`:* for both bows, `Projectile` is non-null, MaxRange 10, Speed 12, HitboxRadius 0.3, `!Piercing`, GateReach 9.5. Fails if effectTags are passed (fact 15).
- *`AttackSpeedIsNotWired`:* for a synthetic item with `stats.attackSpeed = 0.5`, the strike's WindupMs equals the profile's. Fails if speed is threaded (D11).
- *`ResolveNeverMutatesTheSharedDefinition`:* 25 resolves + resplits leave `Attack.WindupMs` equal to the profile.
- *`RigKeyHasThreeBranches`:* bare hands → `""`; `iron_shortsword` → `"weapon:sword_1h"`; `lightning_chain_whip` → `"weapon:whip"`; a synthetic claimed item with an empty subtype and an unmapped type → `"weapon:" + type`. Fails if the rule drifts from the block it replaced (D30).
- *`DamageTagsAreEffectTagsElsePhysical`:* `iron_shortsword` → its three effectTags; bare hands and the shield → `["physical"]`.
- *(a1) `ANewWeaponOfAnExistingClassNeedsNoCodeAndNoConfig`:* a synthetic `EquipmentItem` (`subtype: shortsword`, `effectTags [physical, slashing, single]`) resolves to sword_1h with the §2.1 numbers, and `RigKey` gives `weapon:sword_1h`.
- *`DamagePerSecondMatchesTheAnnouncedTable` [Theory × the 16 items of §2.4]:* per hit (`SwingBaseDamage` + the mean of `CreateEquipmentFromId(id).GetActualDamage()` × `WeaponTagModifiers.GetDamageMultiplier(item.Tags, hasOffhand: false)`), the after-cycle (`W + A + R + CD` of `Resolve(item).Attack`) and DPS after, each ±0.05 against §2.4's typed values, from the booted equipment database (base + Update-1). Fails if a damage formula, a hand multiplier or a cycle moves without the announcement moving.

**`SweepParityTests.cs` (edited, W1a)**
- Rename the existing fact `TheUnarmedSwingCoversWhatItsStaticFootprintCovered` → `TheLoaderDefaultFootprintStaysCertified`, and correct the comment at `:99`: r1.5 / 90° is `HitboxDefFromAttack`'s default, used by no attack. Floors are unchanged.
- `Compare` gains an optional `halfWidth` parameter (default 4.0, so the renamed fact's numbers do not move), and **an overload that takes an `AttackDefinition`**: the static region from `CombatDataLoader.HitboxDefFromAttack(atk)`'s shape, radius, arc and offset, and the swept region from `SweepCompiler.FromAttack(atk, …)`. That is exactly what the game's two paths compile (§4.5 items 11-12), so the theory certifies the footprint the game swings, not a hand-assembled one.
- New *`EveryShippedArcClassCoversWhatItsStaticFootprintCovered` [Theory × the 9 arc classes]*, driven by `PlayerStrikes.ForClass(cls, new CombatDataLoader()).Attack` through the overload, with `halfWidth = Math.Ceiling((0.8 + r + 0.4 + 0.5) * 20) / 20` (the next 0.05 at or above the reach plus target plus grace), under the same three floors (lost < 1% of both, region < 1.5×, agreement > 0.70). It also asserts `atk.HitboxParamsData.Radius == WeaponReach(cls)` and `atk.HitboxParamsData.ArcDegrees == profile.Arc`, so a `ForClass` that passed the wrong range fails here. Predicted (python replica of both regions): lost 0, region ×1.23-1.32, agreement 75.5-81.2%. The bow is excluded by name, because it is not an arc (D6).
- Mutation: setting a row's Radius to 0.5 gives agreement of about 59% and turns that case red.

**`SweptCombatIntegrationTests.cs` (edited, W1a)**
- Literals per §4.9.
- `RunSwing` gains a trailing `SweepEase ease = SweepEase.Linear` parameter, passed to `FromAttack`. Every existing call is unchanged.
- *`TheSwingStillLandsWhenItUsedTo`* becomes a Theory over the 9 arc classes **at the Linear ease**: at 1.5 tiles with hurtbox 0.4, `|firstContactMs − attack.WindupMs| ≤ one tick`, where `attack.WindupMs` is the class's shipped (pre-re-split) windup. Its comment says what it certifies and what it does not: that `ResplitWindupMs` and the kernel agree on every class geometry. It is not the shipped-item balance guarantee, because only `iron_warhammer` and bare hands swing Linear (fact 47).
- *`EveryShippedSwingLandsWhenAnnounced` [Theory × 16]* (D32): the 12 resolved arc-class items of §2.2, `lightning_chain_whip`, `steel_sickle`, `bamboo_fishing_rod` and bare hands, each built exactly as `StartMeleeSwing` builds it: `PlayerStrikes.Resolve(item, loader)`, compiled with `PlayerStrikes.SwingEase(PlayerStrikes.DamageTags(item), rows)` (`rows` a `VisualRows` loaded from the content root) and re-split at 1.5 tiles, hurtbox 0.4. Asserts `|firstContactMs − announced| ≤ one tick`, with `announced` typed from §2.2's "after" column. Items from the booted equipment database (base + Update-1). Mutation: making `SwingEase` return Linear moves `frostbite_hammer` from 689.8 to 600.0 ms and turns it red, which is exactly the path the class theory above cannot see.
- *`TheSharedAttackDefinitionIsNeverMutated`* becomes a Theory over the 9 arc classes, probed at **2.0 tiles with a 0.05 target radius**, where every class's centre parameter is 0.38-0.48 (dagger 0.417, spear 0.377; at 1.5 tiles with 0.4 it is 0 for dagger, staff and spear, which would make the copy check unable to fail). For all nine: `Assert.True(swing.WindupMs < original)` (the re-split really shortened it) and `Assert.Equal(original, attack.WindupMs, 9)` (on a copy), 25 times, then the loader's cached instance is still pristine.
- *`SwingingAtAirDoesNotReachAnEnemyBeyondTheWeaponsRange`* becomes a Theory: dead ahead at `OuterReach + 0.4 + 0.05` gives 0 contacts, and at `− 0.05` gives 1.

**`SweepCarrierRulesTests.cs` (new, W1b)**
- *`HoldFacingFollowsPositionNotFacing`:* an owner-anchored carrier whose pose provider rotates 10° and moves 0.1 tile per tick keeps `FacingDeg` and tracks `OriginX/Y`. With `HoldFacing = false`, both track (today's rule).
- *`ACappedCarrierAdmitsByContactOrder`:* `MaxTargets = 1`, two targets on the ray at 3.0 and 3.15 that both fall inside one tick's capsule, registered far one first. The near one is hit. Fails on today's `break`.
- *`AnArrowAtCapacityIsFinished`:* after the first contact the instance is `Finished` and gone from `Active` that tick. A piercing one (`MaxTargets 0`) flies to `DurationMs`.
- *`UncappedCarriersAreUnchanged`:* a fixed set of arc, disc, line **and uncapped Point** sweeps over 12 stationary targets gives contacts (ids, `ContactParam` bits, order) identical to a reference list captured from the current kernel and committed with the test, generated before the edit. The Point cases prove the new solve is the Line solve on every stationary target.
- *`ArrowCoversWhatThePythonProjectileCovered`:* a 0.05-tile grid of stationary target centres (radius 0.4) over x ∈ [−1.5, 12], y ∈ [−1.5, 1.5], run through the Core `ProjectileSystem` (the Python port; 60 Hz, speed 12, range 10, radius 0.3) and through `FromProjectile` + `SweepSystem`. Floors: lost < 1% of both, region < 1.10×, agreement > 0.90. Predicted: lost 0; agreement 95.8-98.2% (gained 109-259 cells) depending on whether the replica tests the spawn tick, from the start overlap and the last step Python never tests. The measured numbers go to Appendix A.
- *`ArrowHitsAnApproachingTarget`:* a target of radius 0.4, and one of 0.8, starts 9 tiles dead ahead and closes head-on at 1.0, 2.4, 2.8 and 4.0 tiles/s (the shipped chase speeds' range, fact 36), over 60 start phases (fractions of one tick's relative travel) × lateral offsets 0, 0.05, …, 0.65; the target is moved between `Step` calls, the same motion feeds the Core `ProjectileSystem`. **Every case the Python port hits, the kernel hits** (replicated: 0 lost of 840 per speed). Mutation: routing `SweepKind.Point` back to `SweepContact.Line` loses 66-210 of 840 per speed (7.9-25.0%) and turns it red.
- *`FromProjectileCompilesThePythonNumbers`:* Radius, CarrierRadius, DurationMs (833.33), Kind, Anchor and MaxTargets.
- `SweepTests.FastProjectileCannotTunnelThroughATarget` (stationary) stays green and unedited.

**`WeaponFxTests.cs` (new, W1c)**
- *`BuiltInEqualsTheShippedFile`:* `Load(contentRoot)` and `BuiltIn` are equal field for field, `LoadWarning` is null, **and `Load(contentRoot).Notices` is empty** (the shipped `why` and `metadata` keys are silent, D26). Fails if either side drifts or a prose key starts warning.
- *`ProseKeysAreSilentUnknownKeysAreNot`:* a parsed config with `why` inside an outcome row and an unknown key `colour` gives exactly one notice, naming `colour`.
- *`EnchantmentRowsCoverWeaponApplicableTypesBothWays`:* `WeaponFxChecks.CoverageGaps(types, Load(contentRoot))` returns two empty lists, where `types` is the set of `effect.type` over the enchantments the game loads, from a `RecipeDatabase` loaded as `CombatWorld.Build` loads it (`LoadFromFiles`, then `UpdateLoader.LoadAll`, fact 44), filtered to `IsEnchantment` with `applicableTo` containing `weapon`. Fails on a new type without a row, from the base file or an update, and on a stale row.
- *`OverridesNameLoadedEnchantments`:* every `enchantmentOverrides` key is a loaded enchantment id (vacuous for the shipped `{}`; a parsed config with a bogus id gives one notice).
- *`EveryLookWordAndStatusHasARow`:* each outcome `look` other than `$status` resolves in `visual-rows.json`.
- *`RarityIsOneVocabulary`:* `grades.rarity`'s keys equal `Rarity.Words`, and `Rarity.Rank` gives 0, 1, 2, 3, 4, 5 for them, 0 for `"Legendary"` and for null (SkillGrammar's exact, case-sensitive mapping, D18).
- *`LookLendsOnlyWhatTheRowAllows`:* iron_shortsword tags + fire_aspect → `[physical, slashing, single, fire]`; + frost_touch → `…, ice`; + lightning_strike → unchanged; + knockback → unchanged. An enchantment of type `made_up` → unchanged plus one notice. With a parsed config whose `enchantmentOverrides.fire_aspect.lendsElement` is false, fire_aspect → unchanged.
- *`ResolvedLookReadsTheEnchantment`* (uses `VisualRows`): the fire-aspect sword resolves to `fire`; fire_crystal_staff + frost_touch resolves to `fire` (the tie goes to the weapon, D15).
- *`GradeIsBoundedAmplitude`:* tier passed as `double`. T1 common with no quality → (1.0, 0). T4 legendary Legendary → (1.18 × 1.12 × 1.10, 2). Mythic is a known word. Tier 2.5, tier 0 and NaN → factor 1.0 plus a notice each. Unknown rarity → neutral plus a notice. The product of the maxima ≤ 1.5.
- *`OutcomesAreObservedAndOrdered`:* snapshots built from real `StatusEffect`s. Burn added → `status:burn`. Burn refreshed (remaining up) → `status:burn`. Burn ticking down → nothing. Two statuses → ordinal order. HP up → `heal`. Knockback up → `knockback`. The combined order is `[status…, heal, knockback]`.
- *`OutcomesMatchTheOrchestrator`:* `WeaponFxProbe.ObservedOutcomes` for iron_shortsword enchanted with fire_aspect + knockback + lifesteal against `wolf_elder` is `[status:burn, heal, knockback]` on a non-lethal hit and `[heal]` on a lethal one (statuses and knockback are skipped on death, fact 23). This is the test that would catch a future orchestrator rule the observation misses.
- *`LentElementAgreesWithTheObservedProc`* (D16): `WeaponFxChecks.Disagreements(contentRoot, enchantments, Load(contentRoot), rows)` is empty, where `enchantments` is every weapon-applicable enchantment the game loads (base + updates). Each is applied alone to iron_shortsword; for each element `WeaponLook.For` lends, `WeaponFxProbe.ObservedOutcomes` must contain a `status` whose visual row is the lent element's colour family (`SameColourFamily`: the same `archetype`, and the rows' `hue` triples within 64). A lent element with no observed status at all also fails. Each message names the enchantment id, the lent word and the observed word, and says the fix is one `enchantmentOverrides` row or a mechanic that honours the element. Shipped pairs pass (fire → burn 0.0, poison → poison 0.0, ice/frost → slow 55.9). Mutation: setting `chain_damage.lendsElement` true turns it red (lightning lent, no status observed).

**Acceptance (a)-(c) of "simpler to wire"**
- *(a) A new weapon of an existing class needs no code and no config.* (a1) class, numbers and rig key: `PlayerStrikeTests`, above (W1a). (a2) look: in `WeaponFxTests`, the same synthetic item's `WeaponLook.For` resolves to `slashing` (W1c). (a3) rig: in `AttackRigTests` (W2c), `AttackRig.For` on the identity built for it (key from `PlayerStrikes.RigKey`) is not a miss and is the sword_1h gesture.
- *(b) A new enchantment of an existing type needs nothing when its mechanic honours its element, and exactly one override row when it does not* (`WeaponFxTests`). Both cases call `WeaponFxChecks.Disagreements`, the helper the loaded-data test calls, on a synthetic `(id, effect)` list. (b1) a synthetic `damage_over_time` with element `poison` lends poison, the probe observes poison, and `Disagreements` is empty with no row added. (b2) a synthetic `damage_over_time` with element `holy` gives one message naming holy and burn (red); passing a parsed config with one `enchantmentOverrides.<id>.lendsElement: false` row empties it, the look stays unlent, and `ObservedOutcomes` still contains `status:burn`, so it is still drawn.
- *(c) A new type is exactly one row:* `WeaponFxChecks.CoverageGaps(the loaded types, a parsed config without chain_damage)` returns `Missing == ["chain_damage"]`, through the same helper that raises the real test's red.

**`AttackRigTests.cs` (W1e, W2c)**
- W1e adds *`OrnamentBonusAddsOnlyToAShedOrnament`*: sword_1h with bonus 2 → count 4. Bonus 9 → 4 (`OrnamentMax`). Dagger with bonus 2 → `RigOrnament.None`. `StructureKey` is equal with and without the bonus. And *`WeaponKeyIsTheCorePrefix`*: `AttackRig.WeaponKey("sword_1h") == PlayerStrikes.WeaponKeyPrefix + "sword_1h"`.
- W2c changes `PlayerCarrier()` → `PlayerCarrier(string cls)` (§4.9). `BuildWeapon` uses the class attack. Every existing weapon assertion, including ≥ 9 of 10 distinct structures, stays green. W2c also adds acceptance (a3).

**`BodyPoseTests.cs` (W2c):** `AllRows` builds weapon rows on their class carrier. Assertions unchanged.

**`WeaponStructureTests.cs` (new, W2c; walks up to `Game-1-Godot/` like `BodyStructureTests`)**
- **What it walks:** every `*.cs` under `scripts/`, `src/` and `tests/`, skipping any path with a `bin` or `obj` segment, and skipping `WeaponStructureTests.cs` itself by name. Its forbidden tokens are built by concatenation (`"Melee" + "Reach"`, `"_un" + "armed"`, …), so its own source holds none of them as a literal either way.
- **How it reads:** `//` comments are stripped and string literals are code, exactly `BodyStructureTests`' rule (`:94-109`). If that stripper is private, W2c extracts it unchanged into `tests/Game1.Visual.Tests/CodeScan.cs` (new) and both tests call it; `BodyStructureTests`' assertions do not change.
- **Rules:** (1) no `weaponRange: 1.8`, `MeleeReach`, `PlayerMeleeReach` or `_unarmed` anywhere. (2) No file other than `EquipmentManager.cs` and `EquipmentManagerTests.cs` contains `GetWeaponRange(` or `GetWeaponAttackSpeed(`. (3) `src/Game1.Core/Combat/PlayerStrike.cs` and `scripts/CombatWorld.Weapons.cs` contain no `.Range` at all; `scripts/CombatWorld.cs` and `scripts/CombatWorld.Trace.cs` contain no match of `\b(weapon|eq|item|main|w)\??\.Range\b` (an `EquipmentItem` receiver). The enemy reads `atk.Range + 0.6` (`CombatWorld.cs:2528`, `CombatWorld.Bodies.cs:940`) are legitimate and do not match.
- *`TheGuardCanFail`* (the precedent's planted-source fact): planted texts, one per forbidden token, one `GetWeaponRange(` in a planted `CombatWorld.cs`, one `weapon.Range` in a planted `CombatWorld.cs` and one `.Range` in a planted `CombatWorld.Weapons.cs`, are each reported; the same tokens inside a `//` comment are not.
- **The repository scan is parked until its siblings land.** The repository-scanning fact cannot be green inside W2c: the old sites it forbids are removed by W2a-ii and W2b, which run beside it. So it carries `[Fact(Skip = WeaponStructureGate.ScanSkip)]`, with `public const string? ScanSkip = "red until W2a-ii and W2b land (spec §9 W2c)";` in the same file, the precedent being `BodyTestGates.LibrarySkip`. **The wave-2 gate sets it to `null`** in a one-line gate commit, after W2a-ii and W2b have landed, and from then on it is a verdict. `TheGuardCanFail` (planted text, no repository) is never skipped, so W2c's own run is green with the guard's logic already proven.
- **Falsification (W2c):** run once with `ScanSkip` set to `null` locally, against the wave-1C tree, it must report the real old sites (`CombatWorld.cs:247`, `:271`, `:545`, `:1767`, …, `ProvingGround.cs:162`, `:1631`, `AttackRigTests.cs:95`, `BodyPoseTests.cs:407`) and **never a line of `WeaponStructureTests.cs`**. The task records the hit list and restores the skip before committing. Green at the wave-2 gate, after the gate commit.

**Goldens that must stay untouched and green:** `ActionCombatTests` (fact 3), `EquipmentManagerTests` (fact 7), `TagAttackTests` (fact 23), `WeaponClassTests`.

---

## 7. Visual review

**Run:** `PG_WEAPON_SHOT=<dir outside the project> python launch.py --scene ProvingGround` (windowed). Two cameras per shot where noted. **top** is pitch −70°, centred 2 tiles ahead of the caster, framing 0-4.5 tiles (0-11 for the arrow), so reach and arc can be read off the ruler. **game** is the player camera's default −18.3° pitch (body spec fact 24). Every burst and fading carrier in a shot is aged to the manifest's `seqMs` by `AdvanceForShot` (§4.8), so two shots compared side by side are compared at the same age.

| Set | Shots | Looks right means |
|---|---|---|
| Classes | 10 classes × u ∈ {0.25, 0.5, 0.75} × top; u 0.5 × game | The wake's outer edge ends at the class's OuterReach on the ruler (within one 0.5-tile tick). At u 0.5 (top) the visible spans order as hammer_2h = sword_2h > axe > sword_1h > mace > unarmed > staff > dagger > spear. Each class's rig sits inside its own carrier. Dagger and spear read as thin and fast, hammer as broad and slow. |
| Arrow | 30% and 60% of flight, and 60 ms after the hit (top + game); the `arrow` catalogue row (§4.8 item 1) | A streak about 1.8 tiles long and 0.6 wide (`expectStreakTiles`, `expectAspect` 3.0) at the travelled distance, detached from the caster (its tail at 1.2 and 4.2 tiles on the ruler), never a line from the caster. An impact at the dummy. Nothing beyond the dummy after the hit. |
| Enchant | 6 rows × swing at u 0.5 (game) + two impact frames (game): `seqMs` 30 (impact alone, procs still in their delay) and `seqMs` 160 (procs 70 ms into their own sequence) | fire_aspect: orange with flame ornaments. frost_touch: blue and faceted. poison: green. lightning_strike: **unchanged white** (D16). lifesteal and knockback: blade unchanged. At `seqMs` 30: the impact alone, no proc. At `seqMs` 160: each proc burst is a separate figure **above the dummy's drawn top**, stacked 0.35 tiles apart (orange burn, pale-blue slow, green poison, pale streaked knockback), clear of the impact at the contact point; the heal is at the caster's hands, in front of the chest. The outcomes drawn are the manifest's `expectOutcomes` (from `WeaponFxProbe`), so lightning_strike shows none. |
| Stacking (added 2026-10-03, review wpn-proc-stacking-unshown) | 1 row (`iron_shortsword` + fire_aspect + knockback + lifesteal, §4.8 item 2) × impact frame (game) at `seqMs` 160 | One hit, three procs: `expectOutcomes` lists `status:burn`, `heal`, `knockback`, and `procsDrawn` is 3. The two target procs are separate figures above the dummy's drawn top at §4.4 item 6's stacking index: burn at k = 1 (+0.35), knockback at k = 2 (+0.70). The heal is at the caster's hands. The manifest's `stack.procsAt` equals `stack.expectProcAnchors`, and the run checks that. Whether the figures stay clear of each other on screen is a soft reading. At the shipped 0.35 lift they do not (A.4 item 4; O13). |
| Grade | 3 sword_1h rows × impact frame (game) at equal `seqMs`, + swing at u 0.5 (game) | One blade, one element; only grade differs (§4.8). Impact scale reads 1.000 < 1.113 < 1.454 (`expectImpactScale`), the third visibly larger than the first and the second between them. ~~Ornament counts read **2 / 3 / 4** (`expectOrnamentCount`).~~ **Grade is read on screen by impact scale. The ornament count, 2 / 3 / 4, is read from the manifest's `expectOrnamentCount`** (owner, review wpn-grade-ornament-count, 2026-10-03, option 1). The count is the renderer's own `RigFor` count. Two things pin it: the derivation (a count that drifts from §4.8's 2 / 3 / 4 fails the shot run) and the `OrnamentBonus` mutation, which turns the run red (gate-W3's M3: with the bonus set to 0 the run printed `RESULT FAIL`, "the rig sheds 2 ornaments, spec 4.8 says 3/4"). The u 0.5 frame cannot show the count. The shed paces instance i to `edge >= (1 - rate) * (i + 0.5) / count`, so count 4's fourth instance appears only at u 0.525, and the shed glyphs stack within about 0.14 tiles of the tip (A.4 item 1). Hue, silhouette and motion are identical across the three. |
| Miss | 3 rows × u 0.5 (game) | whip, buckler and sickle draw the magenta miss rig. **Nothing else in any shot is magenta.** |

The reviewer (W4a) reads every PNG against its manifest entry and writes one line per shot, `PASS`/`FAIL` plus a reason, to `<dir>/review.md`. A FAIL on reach, arrow, ~~grade counts~~ grade (impact scale on screen, ornament count in the manifest) or magenta blocks the final gate. A FAIL on the softer readings (ordering at a glance, proc legibility, procs stacking clear of each other) is a flag for the owner, not a blocker.

**Manual windowed checks** (soft; a flag if wrong), each in the open world:
- **Hands:** `WEAPON_LOADOUT=iron_warhammer python launch.py`. The arm is still wound up when the blade appears and strikes during it.
- **Heal in first person** (owner, in play; review wpn-heal-firstperson-manual, 2026-10-03): `WEAPON_LOADOUT=iron_shortsword+lifesteal`, camera at its first-person start, take a hit, then swing at an enemy. The heal burst is visible at the lower edge of view, in front of the hands, not inside the camera.
- **Bow aim from third person:** `WEAPON_LOADOUT=pine_shortbow`, zoom the camera out to about 6 tiles, click empty ground 8 tiles ahead and 3 to the side. The arrow flies at the clicked point (D27), not along the camera's heading.

---

## 8. Cost

| Item | Cost |
|---|---|
| Per swing (CPU) | `PlayerStrikes.Resolve`: `WeaponClass.Resolve`, two dictionary lookups and a loader cache hit. For a bow, add `GenerateProjectileFromTags` (~10 small allocations). Then `WeaponLook.For` (one list) and `WeaponGrade.For` (three lookups). Well under 10 µs. |
| `OutOfSwingReach` | Resolves the strike per call: one per click and one per trace swing. Negligible. |
| Per player weapon hit | Two `StatusVisualSnapshot.From` (≤ 17 entries each) and a diff, then for each proc one `VfxBudget.Room` read (two subtractions) and 0-3 extra `ImpactBurst` nodes at **Ambient** (one node, one draw call each). Typical: 0, or 1 with an enchanted weapon. |
| The arrow | One `SweptAttack` node for ≤ 833 ms + 0.18 s fade: one quad plus ≤ 7 motes, about 48 verts (a swing is about 186). At most one per 1.2 s cycle. |
| Budget | Procs draw only while `procBudget` headroom (24 live, 8 per frame) stays free under the shared Ambient/BodyDetail ceiling of 105 live and 40 per frame (fact 29, D28): in a crowd, procs stop before impacts or the swing's accretion are refused, which is the only ordering the arbiter can actually give, since it has no rung between those two priorities. The arrow ribbon takes the swing's `PlayerTell`. Critical is untouched. Grade changes no count except the rig ornament, which is ≤ 2 more Glyphlets on an already-open surface: zero nodes, zero draw calls. |
| Allocation per frame | None added in `SweptAttack` (the trail is one double from one helper). |

---

## 9. File plan and build waves

**Rules** (as the body spec's §10)
- Within a wave, tasks own disjoint files. A task may call only earlier waves. A test that needs a sibling task's implementation is an integration test. It runs at the wave gate, not inside the task (here: `WeaponStructureTests`' repository scan, which needs W2a-ii and W2b and is parked by `ScanSkip` until the wave-2 gate commit clears it, §6).
- Every task ends with a clean `dotnet build` of the game and both test projects, its own tests green, and its commit. Under a no-commit run, a checkpoint diff stands in for the commit.
- No task edits a file another task in the same wave owns.
- Nobody reverts, reformats or re-derives the attack-anatomy or body work beyond the seams named here.
- Engine-free files under `scripts/` that tests link (`AttackRig.cs`, `SkillGrammar.cs`) keep linking; both now also reference Core types (`PlayerStrikes`, `Rarity`), which the Visual test project already references. `WeaponFx.cs`, `Rarity.cs`, `WeaponFxProbe.cs` and `PlayerStrike.cs` are in `Game1.Core`, so no project file changes. `WeaponProcFx.cs` is engine-side and is not linked.

**Wave −1 (orchestrator).** The fold-in tree is committed (the precondition at the top of this document).

**Wave 0** (alone)

| Task | Files | Content | Done when |
|---|---|---|---|
| W0 | `scripts/CombatWorld.Trace.cs`, `scripts/CombatWorld.Weapons.cs` (new), `scripts/CombatWorld.cs` (one line: `ApplyLoadoutFromEnv();` immediately after `InitBodies(contentRoot, enemyDb);`, the last statement of `Build`) | §4.7 items 1-3: the loadout grammar and `ApplyLoadout` (with its empty-spec bare hands and its offhand and `applicableTo` refusals), `WEAPON_LOADOUT`, `COMBAT_TRACE_WEAPON`, and the trace header printing the resolved arm in lower case and ` weapon=`. | The A0 control pair prints `8f2e12f7e27871ca`. Every arm A0-A11 has an equal control pair (uncapped against `--max-fps 30`), each from a log whose header says `mode=mesh requested=unset`, literally (a header that says `mode=MESH` fails the gate: the lower-casing is the task's). `COMBAT_TRACE_WEAPON=` (set but empty) prints A0's `FINAL`. The twelve `FINAL`s are written into Appendix B column W0. `COMBAT_SELFTEST` is clean. `WEAPON_LOADOUT=off:iron_round_shield+fire_aspect` (an enchantment on the offhand) and `WEAPON_LOADOUT=iron_shortsword+protection_1` (`applicableTo: [armor]`) are each refused with one error naming the entry. |

**Wave 1A** (parallel; Core)

| Task | Files | Content | Done when |
|---|---|---|---|
| W1a | `src/Game1.Core/Combat/CombatDataLoader.cs`, `src/Game1.Core/Combat/PlayerStrike.cs` (new), `tests/Game1.Core.Tests/PlayerStrikeTests.cs` (new), `SweepParityTests.cs`, `SweptCombatIntegrationTests.cs` | §3.1, §3.3 (PlayerStrike, with `SwingEase` and `Unswapped`), §4.1, the §6 tests for those files | Its tests green, `EveryShippedSwingLandsWhenAnnounced` included. `ActionCombatTests` green and unedited. |
| W1b | `src/Game1.Core/Combat/Sweep/SweepSpec.cs`, `SweepSystem.cs`, `SweepContact.cs`, `SweepCompiler.cs`, `tests/Game1.Core.Tests/SweepCarrierRulesTests.cs` (new) | §4.2. The reference list for `UncappedCarriersAreUnchanged` is captured **before** the kernel edit, as its own first commit. | Its tests green, `ArrowHitsAnApproachingTarget` included. `SweepTests` (with `FastProjectileCannotTunnelThroughATarget` unedited) and `SweepParityTests` (as of W1a's base) green. |

**Wave 1A gate:** all Core and Visual suites green. All twelve trace `FINAL`s equal W0.

**Wave 1B** (alone; Core effects). It follows Wave 1A because `WeaponFxProbe` calls `PlayerStrikes.DamageTags` and `SwingBaseDamage` (W1a); in rev 1 it ran beside W1a, which broke the rule that a task calls only earlier waves.

| Task | Files | Content | Done when |
|---|---|---|---|
| W1c | `src/Game1.Core/Vfx/WeaponFx.cs` (new), `src/Game1.Core/Vfx/Rarity.cs` (new), `src/Game1.Core/Vfx/WeaponFxProbe.cs` (new), `src/Game1.Core/Combat/StrikeIdentity.cs`, `Game-1-modular/Definitions.JSON/weapon-fx.json` (new), `tests/Game1.Core.Tests/WeaponFxTests.cs` (new) | §3.2, §3.3 (FX types, `WeaponFxChecks`, Rarity, WeaponFxProbe, OrnamentBonus), §4.3 | Its tests green, `LentElementAgreesWithTheObservedProc` and acceptance (b) and (c) included, all through `WeaponFxChecks`. Every existing `StrikeIdentity` construction compiles unchanged. |

**Wave 1B gate:** all Core and Visual suites green. W1c changes no code path the game runs (nothing reads `weapon-fx.json` or `OrnamentBonus` yet), so the trace check is taken once, at the Wave 1C gate.

**Wave 1C** (parallel; renderer seams, inert)

| Task | Files | Content | Done when |
|---|---|---|---|
| W1d | `scripts/SweptAttack.cs`, `scripts/ImpactBurst.cs`, `scripts/VfxBudget.cs`, `scripts/WeaponProcFx.cs` (new) | §4.4 items 1-6 | Builds. With no Point carrier and no new caller, `COMBAT_SELFTEST` and `PG_SELFTEST` are clean. The `Limits` extraction is checked in the diff, not by a fight: its body must be the removed expression, token for token (the three-way live ternary and the two-way frame ternary, the same in both former copies), and both former sites must call it (a sandbox fight under `VFX_VERBOSE=1` is frame-paced and has no recorded baseline, so it could not fail). |
| W1e | `scripts/ViewModelHands.cs`, `scripts/AttackRig.cs`, `scripts/SkillGrammar.cs`, `tests/Game1.Visual.Tests/AttackRigTests.cs` (the ornament and key tests only) | §4.4 items 7-9 | `OrnamentBonusAddsOnlyToAShedOrnament` and `WeaponKeyIsTheCorePrefix` green. The headless `bound`/`unbound` outputs are unchanged. |

**Wave 1C gate:** suites green. The twelve `FINAL`s equal W0. `ATTACKFX_DUMP` and `SKILLFX_DUMP` output byte-identical to wave 0.

**Wave 2** (parallel; gameplay)

| Task | Files | Content | Done when |
|---|---|---|---|
| W2a | `scripts/CombatWorld.cs`, `scripts/CombatWorld.Weapons.cs`, `scripts/CombatWorld.Trace.cs` (two lines: the `_bufferedClick` reset in `TraceReset`, W2a-i; the header's ` profiles=` suffix, W2a-ii) | Two commits, in order. **(i)** §4.5 items 1-7. **(ii)** §4.5 items 8-16 (the `WEAPON_PROFILES` flag included, D31), and §4.7 item 4 without the proc probe. | **(i)** all twelve `FINAL`s equal W0, and `COMBAT_SELFTEST` is IDENTICAL. **(ii)** A0, A9 and A10 equal W0; A1-A8 and A11 differ, each with an equal control pair; Appendix B column W2 is filled. **A1-A11 with `WEAPON_PROFILES=0` equal W0**, each from a log whose header says `profiles=off` (Appendix B column "W2a-ii, profiles off"). `WEAPON_SELFTEST` RESULT PASS 10/10 + buffer, with the bow's `contact` inside its asserted window, and `RESULT FAIL profiles-off` under `WEAPON_PROFILES=0`. With `SELFTEST_QUIT=1` it quits with its own verdict, both alone and together with `COMBAT_SELFTEST` (exit 1 when either fails). `COMBAT_SELFTEST` IDENTICAL. `ATTACKFX_DUMP` prints §2.1's numbers and a WEAPON summary line with **≥ 9** DISTINCT STRUCTURES and PASS. The commit message carries §2.1, §2.2 and §2.4 and names `WEAPON_PROFILES=0` as the way back. |
| W2b | `scripts/tools/ProvingGround.cs` | §4.8 item 1 | `PG_SELFTEST` green, the `arrow` row walked with no exception and no rig. The catalogue prints each class's own timings, the header still counts 10 weapon classes (`+ 1 arrow`), and the alarm probes print the keys `PlayerStrikes.RigKey` gives. |
| W2c | `tests/Game1.Visual.Tests/AttackRigTests.cs`, `tests/Game1.Visual.Tests/BodyPoseTests.cs`, `tests/Game1.Visual.Tests/WeaponStructureTests.cs` (new); if the stripper must be extracted, `tests/Game1.Visual.Tests/CodeScan.cs` (new) and `BodyStructureTests.cs` (extraction only) | §6 for those files, acceptance (a3) | Its own run green with the repository scan parked (`ScanSkip` non-null) and `TheGuardCanFail` running. The falsification run (scan un-parked locally, against the wave-1C tree) reports the real old sites and never its own file; the task records the hit list and commits with the skip in place. |

**Wave 2 gate:** one gate commit sets `WeaponStructureGate.ScanSkip` to `null` (§6). Then every suite is green, `WeaponStructureTests`' scan included, every self-test is clean, and the §5.2 W2a-ii row holds, the `WEAPON_PROFILES=0` column included.

**Wave 3** (parallel; effects)

| Task | Files | Content | Done when |
|---|---|---|---|
| W3a | `scripts/CombatWorld.cs`, `scripts/CombatWorld.Weapons.cs`, `scripts/FxManager.cs` | §4.6, and the §4.7 item 4 proc probe | All twelve `FINAL`s equal W2. A11 with `WEAPON_FX=0` equals A11 without it. `WEAPON_SELFTEST` PASS including `procs`, and `procs=off` under `WEAPON_FX=0`. |
| W3b | `scripts/tools/ProvingGround.cs` | §4.8 item 2 | `PG_SELFTEST` green. A `PG_WEAPON_SHOT` run writes every §7 PNG and `manifest.json` (with `seqMs`, and the grade and arrow expectations), every burst and carrier in it parented to the disabled `_shotRoot`. A headless run and an in-project dir are both refused. |
| W3c | `scripts/ItemTooltip.cs` | §4.8 item 3 (moved from wave 2 in rev 3: it reads the flag W2a-ii adds) | Builds. A manual hover over a bow and over a sickle shows the §4.8 lines; with `WEAPON_PROFILES=0`, the bow shows the bare-hand reach, arc and cycle. |

**Wave 3 gate:** the §5.2 wave-3 row holds. Every suite and self-test is green.

**Wave 4** (final)

| Task | Files | Content |
|---|---|---|
| W4a | `<shot dir>/review.md` (outside the repo) | §7: the full review, one line per shot, plus the three manual checks |
| W4b | this document, `docs/VISUAL_TEMPLATE_LIBRARY.md` | Appendix A (as built: departures, measured values) and Appendix B (final column). On `VISUAL_TEMPLATE_LIBRARY.md:495`, strike through (never delete) "Wire the weapon-profile mapper (subtype -> WeaponProfiles …)" and add a status line: done here for arc, timing and reach; "real baseDamage and tags" is not done and is owner decision O4. |

**Final gate:** every §10 criterion holds, and the §5.2 final row holds.

---

## 10. Acceptance criteria

| | Criterion | Evidence |
|---|---|---|
| A | **Order held:** W0's baselines were recorded before any other change, and waves ran in order. | Appendix B; commit log |
| B | **The announcement is the code:** `PlayerStrikeTests.EveryClassMatchesTheAnnouncedTable` (with the re-split and Band columns), `DamagePerSecondMatchesTheAnnouncedTable` and `SweptCombatIntegrationTests.EveryShippedSwingLandsWhenAnnounced` are green, `ATTACKFX_DUMP` prints §2.1, and the W2a-ii commit message carries §2.1, §2.2 and §2.4. | tests; dump; commit |
| C | **Parity:** every §5.2 row held at its wave, from logs whose header names the arm that ran. Bare hands still print `8f2e12f7e27871ca`. With `WEAPON_PROFILES=0`, A1-A11 print their W0 values, so the swap can be switched off in play (D31). | Appendix B |
| D | **Goldens untouched:** `ActionCombatTests`, `EquipmentManagerTests`, `TagAttackTests` and `WeaponClassTests` are green with no diff. `Game1.Core` references no Godot assembly. | `git diff --stat` on those files; build |
| E | **Self-tests:** `COMBAT_SELFTEST` IDENTICAL in sprite, portrait and mesh. `WEAPON_SELFTEST` RESULT PASS, with the bow's contact inside its asserted window, quitting with its own verdict under `SELFTEST_QUIT=1`. `PG_SELFTEST` green. ATTACKFX weapon ≥ 9 of 10 PASS. | logs |
| F | **No long melee, honest arrows:** no arc class exceeds 4.0 tiles, and every class's gate admits only clicks its carrier can land. The bow is a Point carrier that loses none of Python's hits on stationary or approaching targets. No swing-path file reads `item.Range`, `GetWeaponRange` or `GetWeaponAttackSpeed` (`PlayerStrike.cs` and `CombatWorld.Weapons.cs` contain no `.Range`; `CombatWorld.cs` and `CombatWorld.Trace.cs` contain no `.Range` on an item receiver). | `PlayerStrikeTests`, `SweepCarrierRulesTests`, `WeaponStructureTests` |
| G | **One source of reach:** no old reach site survives (§4.9), and the rig key, damage tags and base damage each have one home (§4.9's second table). | `WeaponStructureTests`; review of the diff |
| H | **Simpler to wire:** acceptance (a)-(c) are green as §6 defines them, `LentElementAgreesWithTheObservedProc` is green on every loaded enchantment, and (d) a new element or status is one `visual-rows.json` row, as before. The one deliberate code step remains: a new subtype word is one `WeaponClass.Words` line, and a new class is one profile row plus one gesture row (attack spec §1). | `PlayerStrikeTests`, `WeaponFxTests`, `AttackRigTests` |
| I | **Reads right:** §7 review with no blocking FAIL. **Met (2026-10-03).** W4a's one blocking-category FAIL was Grade's ornament count, which cannot be read on the u 0.5 frame. The owner answered it: §7's Grade reading is amended (option 1, review wpn-grade-ornament-count) so that grade is read on screen by impact scale (1.000 / 1.109 / 1.443 measured against 1.000 / 1.113 / 1.454) and the count from the manifest. Its 2 / 3 / 4 is pinned by the derivation and the `OrnamentBonus` mutation. Every other reading W4a flagged is soft (A.4 item 4). | `review.md`; §7 as amended; A.4 item 1 |
| J | **Budget:** after a 60 s windowed sandbox fight with `WEAPON_LOADOUT=iron_shortsword+fire_aspect+knockback+lifesteal` and `VFX_VERBOSE=1`, the combat budget's live readout returns to its pre-fight value (no leak), the last `[weaponfx] procs drawn=<n> refused=<m>` line has n > 0 (bursts that actually drew, not calls), and m is reported. | `VFX_VERBOSE` readout; log |
| K | **Record:** Appendix A and B filled, and `VISUAL_TEMPLATE_LIBRARY.md` annotated. | docs commit |
| L | **Consequences put to the owner:** §2.4's inversion and its Python comparison (O4 and O16, coupled to O1), §2.2's first-contact drift (O17) and §2.5's leash finding (O14) are in the W2a-ii commit message and the final report, as questions, not as defaults. | commit; report |

---

## 11. Known weak points

1. **Slow weapons will feel slow, and damage per second inverts.** Hammer is 0.42× today's swings per second at the same damage per hit, and spear is 11.67° wide. A tier-3 dagger out-damages every tier-3 heavy weapon per second (§2.4). These are the profile table's timings, ported from Python without Python's per-weapon base damage (O4) or its per-hand cooldown floor (O16, fact 45), and never felt in 3D. In Python the hammer out-damaged the dagger. **This needs a playtest**, and `WEAPON_PROFILES=0` gives the before-and-after in one build (D31). Retuning means editing one row.
2. **The arrow's hit rule is the melee rule, and terrain does not block it** (D6). It hits only targets within ±2.0 tiles of the archer's release height, so a target far up or down a slope is loosed at and missed, even though the click gate admitted the click; and a target behind a ridge is hit. A terrain occlusion test would be new hit logic with no Python source (O15). It is drawn as a 1.8 × 0.6-tile streak at a constant height above the release point, so on rolling terrain the streak can pass through a hill. Making it look like an arrow is the 3D model's job, which is exempt.
3. **The bow's authored draw gesture is never seen in play** (D25), and neither is `weapon:unarmed`'s. Both wait for a player windup visual.
4. **Enchantment effects cannot be seen in normal play** until enchanting exists (fact 22). Until then they are verified through `WEAPON_LOADOUT`, ProvingGround and `WEAPON_SELFTEST`.
5. **Lifesteal's heal never shows in the sandbox,** because health is pinned (fact 26). It shows in the open world (§7's manual check).
6. **Proc bursts are additive with the impact and the aura,** and there is still no Σα ≤ 1 ledger. The delay and the drawn-top anchor keep a proc from merging with its own impact, and the headroom (D28) keeps procs from starving impacts of budget; neither cures additive clipping. Six attackers, each with procs, can still clip to white.
7. **Lightning Strike lends nothing and procs nothing,** because its mechanic does not exist. An item enchanted with it looks unenchanted. That is honest, and it may read as a bug. The day the chain exists, flipping `lendsElement` is the last of three steps, not the first: add a `chain` outcome kind in code that observes other targets' health in the same call, add one `outcomes.chain` row, then flip the flag (and `LentElementAgreesWithTheObservedProc` will need the chain kind to count as the agreeing proc).
8. **Statuses applied by an enemy-side or tick source during the same call** would also read as procs. Inside `ApplyPlayerHit` there is none today, but the observation is "what changed during this call", not "what this enchantment did".
9. **Grade is read at hit time from the hand,** not carried on the carrier. Swapping weapons while an arrow is in flight would scale its impact by the new weapon.
10. **The rarity and quality vocabularies are matched exactly.** Rarity now has one vocabulary with skills, `mythic` included (D18). A quality word outside the five (an LLM-invented "Perfect") gets neutral amplitude and one warning (by design, loud).
11. **The hands tween runs on the render clock,** so it drifts a frame or two against the physics-tick windup on a loaded machine. It is presentation only.
12. **Python divergences, stated:** **no per-hand cooldown floor** (Python's 1,000 ms, 870 ms for `fast` items, capped unarmed, dagger, sword_1h and spear; with it Python's bare hands cycled at 1,000 ms against Godot's 660, and AGI, title and quicken attack speed and the `fast` tag acted through it; fact 45, O16), the largest divergence and the one behind §2.4's inversion; reach per class, not per item; warhammer as hammer_2h; bare hands 1.8 against 1.0; attack speed unwired; first contact moved by the ease where Python landed every blow at its windup (fact 47, O17); a click gate Python never had; the arrow height-gated, terrain-blind and tested against the stretch it flew (replicated: identical to Python's coverage within 95.8-98.2% agreement on stationary targets, and no Python hit lost on stationary or approaching ones; Appendix A records the measured numbers); air-click arrows aimed at the ground point; the input buffer firing on Idle rather than Python's consume-at-cooldown; damage base 10.0 against the weapon's `baseDamage`.
13. **The static (F10) path shows the lent element on its wedge only.** It has no contact point, so it draws no impact and no procs, exactly as today (D15).
14. **The bow outranges three enemies' leashes** (§2.5): slime_green, beetle_brown and wolf_grey never close on an archer standing beyond `2 × aggroRange`, so each is a risk-free kill from range. Python behaved the same. Fixing it is an AI change outside this approval (O14). **This needs a playtest**; `WEAPON_PROFILES=0` puts today's melee bow beside the arrow in the same build (D31).
15. **The bow's air aim uses the plane at the archer's feet** (D27), not the terrain: on a slope the aimed point is where the cursor ray meets the archer's own height. That matches the arrow's flat flight, and it is never worse than today's camera heading.
16. **The orchestrator would apply an offhand weapon's on-hit enchantments** (fact 10) without the blade showing the tint. No play path can build that state, and the debug loadout refuses it (D9, D23); the procs would still draw honestly, by observation.
17. **`WEAPON_SELFTEST` needs a flat probe heading** within ±0.25 tiles out to 12 tiles. An arena without one fails the run loudly rather than passing it.
18. **The ease moves first contact, and that is announced rather than fixed** (fact 47, D32). `frostbite_hammer` lands 89.8 ms after its shipped windup at 1.5 tiles, and `inferno_blade` 31.9 ms before it (45.5 ms at 2.5 tiles). The re-split's own doc comment calls time-to-contact invariant; for eased player swings it was already not, by up to 28.7 ms, before this change. O17 offers the fix.
19. **Some items hit far past their swing** (fact 46): `inferno_blade`'s 8-tile cone, `void_piercer`'s 10-tile beam, `frostbite_hammer`'s 3-tile circle and the whip's chain run on every contact. This work does not change them, and §2.4's DPS counts the primary target only.

---

## 12. Owner decisions still open

The default applies until the owner decides. **The playtest lever for every decision below that waits on a playtest (O1, O4, O14, O16, O17) is `WEAPON_PROFILES=0`** (D31): in the same build it swings every item as it did before this change, while `WEAPON_FX=0` separately switches the effects off. **The owner's answer (2026-10-03), marked in each row it covers:** O3, O4, O14, O16 and O17 keep their defaults until the owner has run that A/B playtest. Then O16 comes first if the playtest confirms the dagger runaway, O17 is taken (if at all) as the contained Core helper it describes, and the bow is dealt with through the AI, not its range.

| # | Decision | Default |
|---|---|---|
| O1 | The §2.1 reach values (and, separately, any arc or timing edits after a playtest). **Coupled to O4 and O16:** the timings were balanced in Python together with per-weapon base damage and a per-hand cooldown floor (fact 45). | as tabled |
| O2 | Bare-hand reach: keep Godot's 1.8, or adopt Python's 1.0 (2.60 → 1.80 tiles; moves the bare trace) | 1.8 |
| O3 | `iron_warhammer` / `frostbite_hammer`: hammer_2h (Godot map) or mace (Python's behaviour) | hammer_2h. **Owner: keep the defaults pending the A/B playtest (2026-10-03, review wpn-dps-inversion).** |
| O4 | **An explicit question, not a default the change can hide behind.** Damage base: `10.0 + weapon damage` (today) or Python's weapon `effectParams.baseDamage` plus weapon damage, and whether weapon `effectParams` (cone, beam, burn numbers) reach the executor. §2.4 gives both columns: today's base inverts the ranking (mithril_dagger 99.1 against frostbite_hammer 57.7); Python's base alone narrows the gap but does not close it (158.3 against 89.7). **Python did not lead with the dagger:** with its cooldown floor (fact 45), its own base and its own class map, `frostbite_hammer` out-damaged `mithril_dagger` 116.7 to 98.3 (§2.4, "Python, like for like"). Restoring that order for this pair takes O4 together with O16 and O3. | unchanged (a damage change is not in this approval); the W2a-ii commit and the final report present §2.4 and ask. **Owner: keep the defaults pending the A/B playtest (2026-10-03, review wpn-dps-inversion).** |
| O5 | Wire attack speed (and fix the loader to read `statMultipliers.attackSpeed`), a second re-tune (warhammer to 2,080 ms) | not wired |
| O6 | The 200 ms input buffer | on (`BufferWindowMs = 0` turns it off) |
| O7 | A player windup visual (the rig's anticipation pose and the bow's draw during the windup) | none |
| O8 | Damage numbers read the enchanted look (a fire-aspect sword's physical hit shows orange) or keep the hit's own element | look (the skill precedent) |
| O9 | The knockback proc's look word (`air`), or a dedicated row | `air` |
| O10 | Enchanting in play (CraftingSystem's next parity tranche) | out of scope |
| O11 | Fishing rods and the sickle: keep the magenta miss rig, or claim a `tool` class that draws no rig | magenta (pinned) |
| O12 | Read the content `reach` tag (copper_spear) as a per-item reach bonus on top of the class | not read |
| O13 | The grade tables' numbers, the proc anchors, `delayMs` and `procBudget` headroom (§3.2) | as shipped. The stacking shot (§7, added 2026-10-03) shows the two target procs of one hit overlapping at the shipped 0.35 lift step (A.4 item 4); `outcomes.*.lift` and `scale` are the levers. |
| O14 | The bow against short leashes (§2.5): leave it (Python's behaviour), keep a player-damaged enemy chasing beyond its leash for a while, or shorten the bow's reach | leave it; playtest. **Owner: keep the defaults pending the A/B playtest (2026-10-03, review wpn-bow-leash).** If it needs fixing, fix it in the AI (a player-damaged enemy keeps chasing beyond its leash), not by shortening the bow's reach. |
| O15 | Terrain occlusion for arrows (a ridge between archer and target blocks the shot) | none (D6) |
| O16 | **Port Python's per-hand cooldown floor** (fact 45) as an additive gate: a swing may start only `1000 / (attackSpeed × (1 + 0.03·AGI + titles' attackSpeed + quicken + (0.15 if fast)))` ms after the last accepted one (Python's `(1 / weapon_attack_speed) / effective_speed`, with the `fast` bonus added to `effective_speed`); at AGI 0 that is 1,000 ms, and 869.6 ms for the daggers. Damage is untouched; it changes only how often a swing may start. On its own it narrows the tier-3 gap from 1.72× to 1.07× (`mithril_dagger` 61.5 against `frostbite_hammer` 57.7) but does not reverse it (§2.4). It would also give AGI, title and quicken attack speed and the `fast` tag their first effect on a player swing in Godot. It lengthens the bare-hand cycle from 660 to 1,000 ms. Placed in `StartMeleeSwing`, it refuses every other trace swing (the trace swings every 750 ms) and moves A0. Placed on the click path, A0 stays, but the trace no longer swings at play's cadence. Either way it is its own commit with a deliberate re-baseline, which is why it is not a default here. | not ported. **Owner: keep the defaults pending the A/B playtest (2026-10-03, review wpn-dps-inversion).** If the playtest confirms the dagger runaway, this is the first decision to take. |
| O17 | **Restore time-to-contact invariance for eased player swings** (fact 47): an additive Core helper inverts the ease (the linear progress `p` with `Shape(p, ease) = u`; In: √u, Out: 1 − √(1 − u), InOut: 0.5 − sin(asin(1 − 2u) / 3)) and feeds `p` to `ResplitWindupMs`, so every item lands at its shipped windup, as Python did and as the enemies already do. Linear returns `u` exactly, so bare hands, A0 and `iron_warhammer` are bit-identical. It moves every eased item's contact: `frostbite_hammer` −89.8 ms (windup 518.1 → 428.3 at 1.5 tiles), `inferno_blade` +31.9 ms, and also the unresolved whip and sickle (+4.3 ms at 1.5 tiles), so the A9 arm moves and §2.2's "unchanged" for those two would no longer hold. | not adopted: the drift is announced (D32). **Owner: keep the defaults pending the A/B playtest (2026-10-03, review wpn-first-contact-drift).** If taken, it is the contained additive Core helper described here. |

---

## Appendix A. As built

Written at W4b (2026-10-03), from the task and gate reports of the build (session scratchpad, `checkpoints/weapons/<task>/RESULT.md`; each figure below names its source). The build ran as a no-commit run: every task left a checkpoint diff, and the owner commits. At the end of wave 3 the tree builds with 0 errors (1 pre-existing warning, `InventionService.cs:68` CS8604), Core passes 473/473 and Visual 753/753 with `WeaponStructureTests`' repository scan executing, the four Python-parity goldens have no diff, and bare hands still print `8f2e12f7e27871ca`.

### A.1 Order of the build

Reconcile (citations against `33506c8a`; Appendix D, RC1-RC15), W0, Wave 1A (W1a, W1b) and its gate, Wave 1B (W1c), Wave 1C (W1d, W1e) and its gate, Wave 2 (W2a-i, W2a-ii, W2b, W2c), the wave-2 gate's first attempt (it failed: W2G1), **W2-kernelfix** (not in section 9: the arc first-contact fix, decided on the owner's behalf ~~pending review~~, owner: keep, 2026-10-03), the wave-2 gate's re-run, Wave 3 (W3a, W3b, W3c) and its gate, W4a (the section 7 review) and W4b (this record). Commit order for the owner: W0, W1a, W1b (its reference-list checkpoint first, then the kernel), gate-W1A's test fix-up, W1c, W1d, W1e, gate-W1C's test fix-up and Wave 1C column, W2a-i, W2a-ii (message `W2a/commit-ii.txt`), W2b, W2c, W2-kernelfix (with gate-W2-r2's two spec lines), the wave-2 gate commit (`ScanSkip = null`), W3a, W3b, W3c, then this document.

**The review follow-up round (2026-10-03)** came after the owner's review of the build. Three of its tasks touched this build: F3 made the procs face the camera (`scripts/WeaponProcFx.cs`), F4 fixed the telegraph leak (`scripts/CombatWorld.cs`), and F5 added the stacking shot (`scripts/tools/ProvingGround.cs`) and recorded the owner's answers in this document. F1 and F2 were the creature build's. Each task left its own checkpoint (`checkpoints/followups/<task>/`) and is its own commit, after this document's W4b commit.

### A.2 Departures from this document, with their reasons

None of these changes behaviour a test or a trace pins, except where marked **(sim)**.

| Task | Departure | Reason |
|---|---|---|
| W0 | The bare-hands spec (`""`, `none`) prints no `[weapon] loadout` line. | Section 4.7 item 1 says to stop and succeed before the print. |
| W0 | Extra refusals, each naming its entry: a hand named twice, an empty item id, an empty enchantment id after `+`, databases not yet built. Every entry is built before any slot is assigned. | A later entry would otherwise overwrite an earlier one silently; building first is what makes "on failure the slots stay empty" true. |
| W0 | The "headless bound/unbound outputs" are the `Game1.Visual.Headless` probe's modes (`tests/Game1.Visual.Tests/Headless/Program.cs`, which exercise `Assembler.Build`, not `AttackRig`); its `skills` mode was captured too. | The W1e done-when names them without defining them. |
| W1a | `WeaponProfiles` had no doc comment, so one was created to hold section 3.1's paragraph. `SwingOffsetForward` moved from `CombatDataLoader.cs:76` to `:101`. | Section 3.1 said the comment "gains" a paragraph. |
| W1a | `EveryClassMatchesTheAnnouncedTable` asserts, for the bow, the projectile, `OuterReach` 10.30 and `GateReach` 9.50, and not its stub's arc and band cells. | The stub is not in play (R2-G6). |
| W1b | `ACappedCarrierAdmitsByContactOrder` uses a carrier travelling 1 tile per tick. | At the shipped arrow's 0.2 tiles per tick, targets at 3.0 and 3.15 straddle a tick boundary (near edges 2.30 and 2.45), so they never share one tick's capsule. |
| W1b | The `MaxTargets == 0` loop builds its `ContactEvent` into a local before the ledger write. | One construction serves both paths; `UncappedCarriersAreUnchanged` pins the 88 contacts bit for bit. |
| W1b | `ArrowHitsAnApproachingTarget` also asserts no phantom hit (a target invulnerable until the tip passes 5 tiles, then standing at 2). | Without it D7(c)'s far-intersection test could be deleted with every section 6 test green. |
| W1c | A second `WeaponFxConfig.Parse(json, knownEnchantmentIds)` overload. `ProbeContent` also loads materials, equipment, recipes, skills and titles. The probe sets `DebugInfiniteDurability`. The probe enemy draws its construction roll from the 13000 global stream. Missing-key rules beyond the spec's one case (a missing setting takes its built-in value with a notice; a missing row stays absent; a missing table is every row absent with one notice; a missing `enchantmentOverrides` is `{}` silently; an incomplete row throws naming the key path). `WeaponLook.For` keeps the weapon's own tags as they are and lists an element the weapon already carries under `Lent`. `WeaponGrade.For` treats a null rarity as an unknown word. | The override-id notice needs the loaded ids; the probe must run `UpdateLoader.LoadAll` and loot as `CombatWorld.Build` does; asking what an item does must not wear it; the golden `TagAttackTests` harness uses that stream. |
| W1d | `PointTailAt` names `Game1.Core.Vfx.WeaponFxConfig` in full. `MotesLine` keeps the old expression on a zero tail rather than one span formula. The proc stacking index counts every outcome that has a row, refused bursts included. | Avoids importing `Sequence`/`Ease` into `SweptAttack.cs`; one span formula is not bit-identical for Line carriers; positions must depend only on the outcome list (section 5). |
| W1e | "Dagger with bonus 2 -> `RigOrnament.None`" is asserted by meaning (`!Any`, `Count` 0, empty `Word`); a bonus of -3 is asserted to clamp to 2. | `None` returns a fresh instance; nothing else could catch the clamp being dropped. |
| W2a-i | The buffer guard is wrapped in `#pragma warning disable/restore CS0162`. | The literal `const` guard is unreachable code to the compiler; `static readonly` would have changed the spec's text. |
| W2a-ii | `WEAPON_SELFTEST`'s probe targets get 1e6 health (pinned). | The test enters the sandbox, which grants STR and INT 30; inferno_blade killed a 600 HP wolf_elder on the first hit. |
| W2a-ii | The hold check compares on every Active tick with a live Arc carrier and requires at least one. | The machine's last Active tick can outlive the carrier by one tick; the literal rule was a false red on every arm. `no_hold` still turns it red. |
| W2a-ii | `_weaponProbeOutcomes` was declared by W3a, its only writer. The `[weapontest]` line adds `fromRelease=<ms>`, and the bow's adds `(P|F)` after `predicted=`. The buffer probe times its clicks with a cloned `AttackStateMachine` (9 and 24 ticks before the Idle tick). | An unused private field is a compiler warning; the spec asks for both timings. |
| W2b | `AttackEntry.IsArrow` is a plain field set only on the arrow row, not `Strike?.Projectile is not null`. One `GD.Print` per player row (`PrintPlayerRow`). The arrow's `SweepSpec` gets `HeightGate = 4.0` like every other `CompileEntry` branch. | `ForClass("bow")` has a non-null `Projectile`, so the computed form would make the bow class row an arrow too; `Say` writes only to an on-screen label, so a headless run could not show the done-when. |
| W2c | `ScanSkip`'s text reads "(spec section 9, W2c)". Rule (1) matches `weaponRange\s*:\s*1\.80*(?![0-9])`. Rules (2) and (3) key on repository-relative paths; the repository fact also asserts that it walked the files its rules key on. | ASCII-only strings; a strict superset of the literal; the scan must not pass vacuously on a wrong root. |
| W2-kernelfix | **(sim)** The arc first-contact rule (D3, Appendix D W2G1), outside `WEAPON_PROFILES`. `SweepCarrierRulesTests.UncappedCarriersAreUnchanged` re-pinned on three arc lines (each checked by closed form). `AttackRigTests.BuildWeapon` asserts that `PlayerCarrier(cls)` is the class carrier. | The old solve broke D4 in the kernel (`WEAPON_SELFTEST` in=F for dagger, spear and staff; gated clicks whiffing). The three re-pinned lines were the defect itself. Moved no trace `FINAL`. |
| W3a | The no-grade branch is a named tuple literal `(ImpactScale: 1.0, OrnamentBonus: 0, Notices: ...)`. The proc tally reads `diagnostics.windowSeconds` from `vfx-limits.json` (fallback 2.0) and steps on the physics clock. The proc probe prints `[weapontest] procs=<P|F|off> loadout=... landed=<P|F> observed=[...] expected=[...]`, and RESULT reads `PASS 12/12 (10 arms + buffer + procs)`. | Section 4.6 item 4's unnamed literal gives CS1061; `VfxBudget.DiagWindow` is private and `VfxBudget.cs` was not a W3a file; the line was not typed. A second `1.9f` (a non-enemy float-text anchor near `CombatWorld.cs:3583`) was left, because item 5 names only FxManager's copy. |
| W3b | The game camera is 4.2 tiles out, 30 degrees to the caster's -Z side (pitch -18.3, FOV 72). "u" is the kernel's eased progress, so the manifest records both u and ms. | At the first try's 6 tiles on the +Z side the contact (z = -0.48) was hidden behind the dummy. |
| W3c | The separator is "|" and the arc unit "deg"; the line uses `PlayerStrikes.SwingOffsetForward` for 0.8 and `TotalDurationMs` for W+A+R+CD. | ASCII-only rendered strings; the same numbers. |
| gate-W1A | Two rows added to `TheUnswappedStrikeIsTodaysSwing`: `steel_sickle` (claimed, unresolved) and bare hands. | With only the spec's three items, an `Unswapped` that dropped `Claimed`/`Resolved` passed. |
| gate-W1C | `EnchantmentRowsCoverWeaponApplicableTypesBothWays` gains a synthetic stale row (`made_up_type`). | On shipped data Stale is empty, so a `CoverageGaps` blind to stale rows passed every test. |
| gate-W2 | The `Co-Authored-By` trailer appended to `W2a/commit-ii.txt`. | It was missing. |
| gate-W2-r2 | W2G1's enemy delay corrected to 49.1 ms at the real scaled active time (42.9 ms kept as the unscaled figure); one sentence in section 5 on the arc rule being sim outside `WEAPON_PROFILES`. | The first measurement used shipped, unscaled active times; section 5 said the gameplay change was W2a-ii alone. |
| F3 (follow-up) | section 4.4 item 6's outward ~~`Vector3.Up`~~ is the active camera's backward axis (`WeaponProcFx.ViewerFacing`), read once per hit. With no camera it falls back to `Vector3.Up`. | Owner, review wpn-proc-legibility. From the game camera an Up-facing ring is seen edge-on. Presentation only: no `FINAL` moved. |
| F4 (follow-up) | **(sim, at a clear only)** `ClearStreamedEnemies` now does what a kill does to each cleared enemy: it finishes the telegraph, drops the pending sweep, cancels the enemy's carriers by owner id and drops its strike handles. `COMBAT_SELFTEST` gains a telegraph-leak stage with two rounds (windup and strike). | Owner, review wpn-telegraph-leak (A.4 item 8). A strike carrier left in flight could resolve against the respawned enemy that reuses its id. No `FINAL` moved, because `TraceReset` clears every carrier before the roster. |
| F5 (follow-up) | `PG_WEAPON_SHOT` gains the stacking row and its `ShotStack` check (section 4.8 item 2, section 7). The capture's two proc anchors (the drawn top and the hands) are now computed once per capture, before the swing, not inside the hit branch. | Review wpn-proc-stacking-unshown. The check states each proc's place from the same two points the procs are played at. They are the same numbers, so the other 73 PNGs are byte-identical. |

### A.3 Measured values

**`WEAPON_SELFTEST`** (gate-W3 final binary, headless, Mesh; identical at W3a and gate-W2-r2). Arena at (8.00, 8.00), heading 0, probe target wolf_elder (hurtbox 0.8). `contact` is click-to-first-damage for the in-probe at `OuterReach + h - 0.05`, inside the tip-first band; `fromRelease` is from the end of the windup. The pre-fix column is W2a-ii's run on the old arc solve, kept to show what W2G1 moved.

| Item | Class | gate / in / out / hold | contact (ms) | fromRelease (ms) | pre-fix contact (ms) |
|---|---|---|---|---|---|
| (bare hands) | unarmed | P / P / P / P | 216.7 | 50.0 | 166.7 |
| iron_shortsword | sword_1h | P / P / P / P | 283.3 | 33.3 | 266.7 |
| inferno_blade | sword_2h | P / P / P / P | 466.7 | 66.7 | 433.3 |
| copper_dagger | dagger | P / P / P / P | 200.0 | 50.0 | none (in=F) |
| steel_battleaxe | axe | P / P / P / P | 383.3 | 50.0 | 350.0 |
| iron_warhammer | hammer_2h | P / P / P / P | 616.7 | 150.0 | 566.7 |
| copper_spear | spear | P / P / P / P | 416.7 | 66.7 | none (in=F) |
| fire_crystal_staff | staff | P / P / P / P | 416.7 | 33.3 | none (in=F) |
| pine_shortbow | bow | P / P / P / - | **1400.0** against the predicted **1429.2** (window +/-33.4, P) | 816.7 | 1400.0 |
| steel_sickle | unarmed | P / P / P / P | 183.3 | 16.7 | 166.7 |

Buffer: `early(150ms)=P fired=True late(400ms)=P fired=False`. Procs: `observed=[status:burn, heal, knockback]`, equal to the typed expectation; `procs=off` under `WEAPON_FX=0`. RESULT `PASS 12/12 (10 arms + buffer + procs)`, exit 0. **The bow lands 29.2 ms early, about 4 ms inside its window**: the release comes one tick early (the click tick's update counts) and the kernel steps the arrow on its spawn tick. A full-range arrow expires on its 51st tick, not its 50th (fifty 1000/60 ms steps sum to just under 833.33 ms in doubles).

**`EveryShippedSwingLandsWhenAnnounced`** (W1a; unchanged by W2-kernelfix, because every section 2.2 contact at 1.5 tiles is a side contact). The measured first contact lands on the 16.67 ms tick grid, inside the test's one-tick tolerance; the test therefore cannot see drifts smaller than a tick.

| Item | Measured (ms) | Section 2.2 (ms) |
|---|---|---|
| iron_shortsword, steel_longsword | 283.3 | 289.5 |
| blood_reaver | 316.7 | 319.2 |
| inferno_blade | 466.7 | 468.1 |
| copper_dagger, mithril_dagger | 166.7 | 160.0 |
| steel_battleaxe | 383.3 | 380.6 |
| iron_warhammer | 600.0 | 600.0 |
| frostbite_hammer | 700.0 | 689.8 |
| copper_spear, void_piercer | 366.7 | 360.0 |
| fire_crystal_staff | 400.0 | 400.0 |
| lightning_chain_whip, steel_sickle | 200.0 | 195.7 |
| bamboo_fishing_rod, bare hands | 200.0 | 200.0 |

`TheSwingStillLandsWhenItUsedTo` (Linear arithmetic check): 0.0 ms drift for unarmed, sword_1h, axe, staff, sword_2h and hammer_2h; +6.7 ms for dagger and spear; +10.0 ms for mace.

**`SweepParityTests.EveryShippedArcClassCoversWhatItsStaticFootprintCovered`** (W1a; 0.4 target, facing 0). Predicted: lost 0, region x1.23-1.32, agreement 75.5-81.2%. **Missed on two counts, every floor held** (lost < 1%, region < 1.5x, agreement > 70%): lost is 6-13 grid cells per class at the rim (grid quantisation, the same kind as the loader-default fact's 3 cells), and the dagger's agreement is below the predicted band.

| Class | lost | region | agreement |
|---|---|---|---|
| unarmed | 9/1584 | x1.320 | 75.0% |
| dagger | 11/1168 | x1.326 | 74.2% |
| sword_1h | 7/1909 | x1.294 | 76.8% |
| axe | 7/2101 | x1.298 | 76.6% |
| mace | 8/1802 | x1.301 | 76.3% |
| staff | 13/1584 | x1.272 | 77.5% |
| sword_2h | 6/2971 | x1.261 | 79.0% |
| hammer_2h | 6/2971 | x1.261 | 79.0% |
| spear | 11/1609 | x1.231 | 80.2% |

**`ArrowCoversWhatThePythonProjectileCovered`** (W1b): both 6002, **lost 0**, gained 411, region x1.068, **agreement 93.6%**. Predicted: agreement 95.8-98.2%, gained 109-259, lost 0. **The agreement prediction missed; every floor held** (lost < 1%, region < 1.10, agreement > 0.90). The gain is 140 cells at the spawn tick (Python never tests the arrow's first position), 31 on the last stretch (Python despawns before testing it) and 240 on the grazing grid row at |y| = 0.70, which lies exactly at rr = 0.7: the capsule admits the whole row, Python's point samples only the cells a sample lands on. Section 11 item 12's "95.8-98.2%" is the replication's figure; the kernel's is 93.6% with no Python hit lost.

**`ArrowHitsAnApproachingTarget`** (W1b): the Python port hits 840/840 at every speed and radius; the kernel loses **0** at 1.0, 2.4, 2.8 and 4.0 tiles/s for radius 0.4 and 0.8, and gains 0. With the Point carrier routed back to `SweepContact.Line` (the mutation), it loses, per 840:

| Radius | 1.0 tiles/s | 2.4 tiles/s | 2.8 tiles/s | 4.0 tiles/s |
|---|---|---|---|---|
| 0.4 | 66 | 139 | 161 | 210 |
| 0.8 | 67 | 139 | 160 | 210 |

That is 7.9-25.0%, the replication's figures (fact 14).

**`WeaponStructureTests` falsification** (W2c; scan un-parked locally against the wave-1C tree plus the new file): `NoOldReachSiteSurvives` failed with 23 hits while `TheGuardCanFail` passed, and no hit was in the test's own file. The list matched a plain grep hit for hit, minus the comment lines the stripper drops (CombatWorld.cs:1828, :1836, :2617; ProvingGround.cs:641, :1128; PlayerStrike.cs:126). Rules (2) and (3) had no hits outside their exemptions; the enemy read `atk.Range + 0.6` (CombatWorld.cs:2529) was correctly not matched. At the wave-2 gate, with W2a-ii and W2b in, the scan executes and passes.

```
scripts/CombatWorld.cs:247: _unarmed
scripts/CombatWorld.cs:271: MeleeReach
scripts/CombatWorld.cs:545: _unarmed
scripts/CombatWorld.cs:545: weaponRange: 1.8
scripts/CombatWorld.cs:1674: _unarmed
scripts/CombatWorld.cs:1768: MeleeReach
scripts/CombatWorld.cs:1779: _unarmed
scripts/CombatWorld.cs:1781: _unarmed
scripts/CombatWorld.cs:1788: _unarmed
scripts/CombatWorld.cs:1847: _unarmed
scripts/CombatWorld.cs:1848: _unarmed
scripts/CombatWorld.cs:1849: _unarmed
scripts/CombatWorld.cs:1850: _unarmed
scripts/CombatWorld.cs:1858: MeleeReach
scripts/CombatWorld.cs:1860: _unarmed
scripts/CombatWorld.cs:2606: _unarmed
scripts/tools/ProvingGround.cs:162: PlayerMeleeReach
scripts/tools/ProvingGround.cs:761: PlayerMeleeReach
scripts/tools/ProvingGround.cs:832: PlayerMeleeReach
scripts/tools/ProvingGround.cs:1139: PlayerMeleeReach
scripts/tools/ProvingGround.cs:1631: weaponRange: 1.8
tests/Game1.Visual.Tests/AttackRigTests.cs:95: weaponRange: 1.8
tests/Game1.Visual.Tests/BodyPoseTests.cs:407: weaponRange: 1.8
```

The CombatWorld lines are one below section 6's citations (`:1768` for `:1767`, `:1858` for `:1857`, `:1847-1850` for `:1846-1849`): W0's one-line insert shifted them.

**Acceptance J: not met by W4a's attempt; met at the final gate (next paragraph).** The 60 s windowed sandbox fight with `WEAPON_LOADOUT=iron_shortsword+fire_aspect+knockback+lifesteal` and `VFX_VERBOSE=1` was attempted once by automation (W4a): the synthetic swings never connected, so the last line read `procs drawn=0`, and leaving the sandbox left a budget residual (combat=3, critical=3 against 0 before). A bare-hand control run left a residual too (combat=1, critical=1), so the residual predates this build, but it means "returns to its pre-fight value" cannot be judged across a sandbox exit. Headless, the tally works: an A11 trace under `VFX_VERBOSE=1` prints `[weaponfx] procs drawn=18 refused=0` and keeps its `FINAL` `4c46be1e25cbbe06`; `WEAPON_SELFTEST` prints `procs drawn=7 refused=0`. Nothing was ever refused. J is left to the owner, by hand.

**Acceptance J at the final gate (2026-10-03, `checkpoints/weapons/gate-final-weapons/J/`).** Two 60 s windowed sandbox fights on the real game (1600x1000, Warrior, `WEAPON_LOADOUT=iron_shortsword+fire_aspect+knockback+lifesteal`, `VFX_VERBOSE=1`), clicking every 370 ms at a point inside the orbit camera's edge-glide band, so the view turned about once every 21 s and the air swings swept every side of the player (W4a's fixed centre click only ever faced one way). Before the sandbox the readout was `live=0`. The procs tally rose through the fight to a last line of `[weaponfx] procs drawn=50 refused=0` in the first fight and `drawn=73 refused=0` in the second: n > 0, m = 0. Ending the first fight with F10 (whose `ClearSweeps` finishes every enemy telegraph) and then F11, the readout fell to `live=0 budgeted C/K/S=0/0/0 crit=0/0/0`, its pre-fight value, and held there for 20 s: no proc or impact leaks. Ending the second with F11 alone left `budgeted 1 + crit 1` for the whole 20 s, the same 1:1 pattern as W4a's runs (3 + 3, and 1 + 1 bare-handed). That residual is enemy telegraphs: each holds one Critical slot and one EnemyTell rig slot (`SweptAttack.Show`), and `ClearStreamedEnemies` (`CombatWorld.cs:969`, unchanged from HEAD) frees an enemy's node without finishing its `Telegraph`, which is parented to `CombatWorld`, so an enemy removed mid-windup leaves its telegraph holding both slots for good. It is a pre-existing enemy-path leak, not this build's (A.4 item 8). It was fixed in the follow-up round (F4). The follow-up round's gate (`checkpoints/followups/gate-followups/J/`) re-ran the second fight on the fixed tree, the same loadout and clicks, ending with F11 alone: at the moment of the exit the readout held `live=9` with `crit=2/0/0` (two enemies mid-windup), and straight after it read `live=0 budgeted C/K/S=0/0/0 crit=0/0/0` and held there for all 20 s; the last tally line was `procs drawn=72 refused=0`. So J now holds on a plain F11 exit too.

**Appendix B's Final columns** were measured at W4b on the wave-3 tree (byte-identical to gate-W3's snapshot): one uncapped headless run per arm, every header `mode=mesh requested=unset weapon=<spec|none>` with `profiles=on` (12 arms, each equal to W2) or `profiles=off` (A1-A11, each equal to W0), 21 running hashes each, socket-lock checked 187-950, exit 0. The final gate's cross-mode check (A0, A1, A8 and A11 in sprite and portrait) is the final gate's own. The final gate re-ran every column fresh on the same tree (53 headless runs): the twelve profiles-on arms uncapped and at `--max-fps 30` (each pair equal on all 21 running hashes, each equal to W2), A1-A11 with `WEAPON_PROFILES=0` (each equal to W0), A11 with `WEAPON_FX=0` (equal to A11, both paces), and A0, A1, A8 and A11 under `BODY_MODE=sprite` and `BODY_MODE=portrait`, both paces, each header naming its own arm (`mode=sprite requested=sprite`, `mode=portrait requested=portrait`) and each identical to its Mesh run on all 21 running hashes.

**Other measured values.** `ATTACKFX_DUMP`: 10 classes, 10 drew a rig, 9 DISTINCT STRUCTURES, PASS (dagger and unarmed share a structure, as before); every class prints section 2.1's arc, reach and timings. `COMBAT_SELFTEST`: `swept=37.9 vs static=37.9 - IDENTICAL` in sprite, portrait and mesh. `PG_SELFTEST`: 368 contacts (52 before socket-lock), socket-lock PASS over 25 subjects, budget clean, identical before and after W2G1. `PG_WEAPON_SHOT`: ~~73 PNGs (40 class, 6 arrow, 18 enchant, 6 grade, 3 miss)~~ 74 PNGs since the follow-up round (40 class, 6 arrow, 18 enchant, 1 stack, 6 grade, 3 miss) and the manifest, byte-identical across two captures at 1280x720; grade impact widths measured 1.000 / 1.109 / 1.443 against 1.000 / 1.113 / 1.454. Tooltip hovers: bow "Arrow 10.3 tiles | Cycle 1200 ms | Weight 1"; sickle "Reach 2.6 tiles | Arc 35 deg | Cycle 660 ms | Weight 1 (no weapon class: swings as bare hands)"; bow with `WEAPON_PROFILES=0` "Reach 2.6 tiles | Arc 35 deg | Cycle 660 ms | Weight 1". The arc fix's player and enemy measurements are in Appendix D, W2G1.

**The follow-up round (2026-10-03, `checkpoints/followups/F3-procs-face-camera/`, `F4-telegraph-leak/`, `F5-stacking-shot-and-spec/`).**

- **F3, procs face the camera.** These are pixels in the band above the dummy at `seqMs` 160, measured against the same band at `seqMs` 30.
  - Burn went from 326 to 2,835 px, poison from 256 to 2,496 and knockback from 359 to 3,099. The on-screen height/width rose from 0.08-0.09 to 0.72-0.81.
  - The heal at the hands went from 3,151 to 4,506 px. lightning_strike, which has no outcome, stays at 0.
  - Only the five enchant `impact160` frames that draw a proc changed. The other 68 and the manifest are byte-identical.
  - With the outward reverted to `Vector3.Up`, the facing check fails 3 target procs (aspect 0.08-0.09).
  - All twelve arms' `FINAL`s and every running hash equal the final gate. `WEAPON_SELFTEST` gives PASS 12/12.
- **F4, telegraph leak.** `COMBAT_SELFTEST`'s new telegraph-leak stage ran in mesh, sprite and portrait.
  - Windup round (a dire wolf winding up) and strike round (an inferno drake mid-strike): the budget reads live 0 -> 0 and crit 0 -> 0, and no carrier still wears a cleared id.
  - With the fix reverted, the windup round leaks live 0 -> 2 and crit 0 -> 1, the strike round leaves 1 stale carrier, and the run exits 1.
  - With only the carrier-cancel line removed, the strike round alone leaks.
  - Every `FINAL` and running hash equals the final gate.
- **F5, stacking shot.** `stack_fire_aspect_knockback_lifesteal_impact160_game`: `expectOutcomes` `[status:burn, heal, knockback]`, `procsDrawn` 3, 4 bursts.
  - `procsAt` equals `expectProcAnchors`: burn at k = 1 is at (2, 1.85, 0), the dummy's 1.5-tile top plus 0.35. Knockback at k = 2 is at (2, 2.20, 0). The heal is at the hands, (0.6, 0.85, 0).
  - The check can fail. With `WeaponProcFx` forced to k = 1 the run printed `RESULT FAIL` ("proc 3 (knockback) sits at (2, 1.85, 0), the stacking rule puts it at (2, 2.2, 0)"). With the row's knockback removed it printed `RESULT FAIL` ("stacks 1 target proc(s) above the dummy, spec 7 asks for 2").
  - The row is additive. The other 73 PNGs and their manifest entries are byte-identical to F3's capture, and a recapture after a `--no-incremental` rebuild is 75/75 byte-identical.
  - On screen the two target procs are played 0.35 tiles (about 44 px) apart. Each figure is about 134-146 px (about 1.1 tiles) across at this age, so the knockback ring overlaps the burn star over 100 of the star's 113 rows (A.4 item 4).
  - `PG_SELFTEST`: socket-lock PASS over 25 subjects, no errors, budget clean. Core 473/473, Visual 755/755.

### A.4 Open at the end of the build

Each item is marked with the owner's answer of 2026-10-03, given on the review page, and with what the follow-up round did about it. Items 5 and 6 drew no decision and stand as recorded.

1. **Section 7 Grade, a blocking-category FAIL (W4a, flag `wpn-grade-ornament-count`).** "Ornament counts read 2 / 3 / 4" cannot be read on the u 0.5 frame section 7 prescribes: `SweptAttack.ShedFromLimb` paces instance i to `edge >= (1 - rate) * (i + 0.5) / count`, so at the slashing rate 0.4 count 4's fourth instance appears only at u 0.525, and the shed glyphs stack within about 0.14 tiles of the tip (a u 0.75 frame differs by 5 px). The counts are right in data: the manifest's 2/3/4 comes from the renderer's own `RigFor`, and a mutation turns the shot run red. ~~The owner decides: accept the manifest count, or space the shed instances and add a later or closer frame. Criterion I waits on that decision.~~ **Answered (owner, review wpn-grade-ornament-count, 2026-10-03): option 1.** section 7's Grade reading is amended: grade is read on screen by impact scale, and the ornament count from the manifest, pinned by the derivation and the `OrnamentBonus` mutation (gate-W3's M3). Criterion I is met (section 10).
2. **The arc first-contact fix (W2G1)** ~~was decided on the owner's behalf: keep it, revert it with its three re-pinned reference lines, or take the narrower patch (`gate-W2/experiment/SweepContact.tipfix.patch`, which fails the no-false-hit and first-touch tests)~~ **is kept** (owner: keep, review wpn-arc-kernel-tipfix, 2026-10-03).
3. **Manual check left to the owner:** the first-person heal (lifesteal needs missing health; the sandbox pins it, and automation could not get the player hit in the open world). **Owner, in play** (review wpn-heal-firstperson-manual, 2026-10-03). Acceptance J was met at the final gate (A.3).
4. **Soft flags from the review**, each answered on 2026-10-03:
   - ~~Target procs are horizontal rings (`outward = Vector3.Up`) seen nearly edge-on from the -18.3 degree camera.~~ **Fixed** (review wpn-proc-legibility, follow-up F3; section 4.4 item 6, A.3): procs face the camera.
   - Rig ornaments overhang the carrier (the staff's ring is about twice the carrier's width, the hammer's trailing shed ring), and fire's flame ornaments are small. **Accepted, waits for the 3D weapon models** (reviews wpn-rig-overhang and wpn-enchant-detail). That later workstream redraws the ornaments.
   - ~~Proc stacking is never shown (every enchant row carries one outcome; a three-enchant row would show it).~~ **Shown** by section 7's stacking row (review wpn-proc-stacking-unshown, follow-up F5). The procs are played at the stacking index, which the run checks. **New soft flag from that frame:** at `seqMs` 160 the two target procs overlap. The knockback ring (k = 2) sits over the burn star (k = 1) for 100 of its 113 rows, because each figure is about 1.1 tiles across while the stack step is 0.35. Colour and shape still tell them apart. F3's camera facing made the figures full circles, which is what makes the step too short. The levers are weapon-fx.json `outcomes.*.lift` (about 1.1 would clear them at this age) or `scale`. That is the owner's call under O13, and the follow-up round changed no config.
5. **Section 7 wording:** the run line opens at 1920x1080 (the gates captured at 1280x720); "zoom the camera out" is SHIFT+wheel only (`OrbitCamera.cs:115-116`); the arrow streak reads 2.1 tiles on screen, not 1.8, because the drawn region is the hit region and includes the 0.3-tile tip cap (the tail positions match exactly).
6. **Harness gaps found and not changed:** `PG_SELFTEST`'s summary line is unconditional and the process exits 0 on an exception, so green is judged by zero ERROR lines, socket-lock PASS and a clean budget. A trace run with `WEAPON_LOADOUT` set and `COMBAT_TRACE_WEAPON` unset hashes the loadout under a `weapon=none` header, so every gate harness unsets `WEAPON_LOADOUT`. `GameEquipment.Item` (a W1a test helper) calls `CreateEquipmentFromId` on a shared, lazily built database without a lock, which parallel test classes could race; every run was green. W3a's notices would print a double prefix, `[weaponfx] [weapon-fx]` (none printed). `none` in the loadout grammar is case-sensitive (`None` is refused, loudly).
7. **Owner decisions O1-O17** keep their section 12 defaults. **Owner (2026-10-03): keep them pending the A/B playtest with `WEAPON_PROFILES=0`** (reviews wpn-dps-inversion, wpn-first-contact-drift, wpn-bow-leash). Afterwards O16 comes first if the dagger runaway is confirmed, O17 would be the contained Core helper, and the bow is dealt with through the AI, not its range. The W2a-ii commit message puts section 2.4's inversion (O4 and O16, coupled to O1 and O3), section 2.2's first-contact drift (O17) and section 2.5's leash finding (O14) as questions.
8. **A pre-existing enemy telegraph leak, outside this build (found at the final gate).** `ClearStreamedEnemies` (`CombatWorld.cs:969`, identical at HEAD `33506c8a`) unregisters and frees each enemy's node but never calls `e.Telegraph?.Finish()`, which `ClearSweeps` and every other telegraph exit do. A telegraph is parented to `CombatWorld`, not the enemy, so leaving the sandbox (or any re-stream) while an enemy is in its windup leaves that telegraph alive, holding one Critical slot and one EnemyTell rig slot for the rest of the session. It is the residual W4a and the final gate saw after F11, with bare hands as with a weapon; it is not a proc. ~~The candidate fix is one loop of `Finish()` calls in `ClearStreamedEnemies`; it is enemy presentation, so it is left to the owner rather than folded into this build.~~ **Fixed** (owner, review wpn-telegraph-leak, 2026-10-03; follow-up F4, A.2, A.3). `ClearStreamedEnemies` finishes each cleared enemy's telegraph, drops its pending sweep, cancels its carriers by owner id and drops its strike handles, as a kill does. A strike in flight had the same leak one step later, and its carrier could resolve against the respawned enemy that reuses its id. `COMBAT_SELFTEST`'s telegraph-leak stage pins it and can fail.

## Appendix B. Trace baselines

Filled by the gates. Every cell is a `FINAL` hash in the default arm (Mesh), **taken from a log whose header reads `mode=mesh`** (fact 40; W0 makes the header print the arm that ran, in lower case). A control-pair mismatch is written as `CONTROL FAIL` and blocks. Wave 1B (W1c) runs no trace (§9); its column is Wave 1C's. The two `WEAPON_PROFILES=0` columns are valid only from logs whose header also reads `profiles=off`; they take one uncapped run per arm (§5.1), and A0 needs none (no item, nothing to unswap).

| Arm | `COMBAT_TRACE_WEAPON` | W0 | Wave 1A | Wave 1C | W2a-i | W2a-ii (= W2) | W2a-ii, `WEAPON_PROFILES=0` | Wave 3 | Wave 3, `WEAPON_FX=0` | Final | Final, `WEAPON_PROFILES=0` |
|---|---|---|---|---|---|---|---|---|---|---|---|
| A0 | (unset) | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | — | `8f2e12f7e27871ca` | — | `8f2e12f7e27871ca` | — |
| A1 | iron_shortsword | `2f8bf06b31b6e668` | `2f8bf06b31b6e668` | `2f8bf06b31b6e668` | `2f8bf06b31b6e668` | `44a536957ce96a41` | `2f8bf06b31b6e668` | `44a536957ce96a41` | — | `44a536957ce96a41` | `2f8bf06b31b6e668` |
| A2 | inferno_blade | `3e82583193f6a94b` | `3e82583193f6a94b` | `3e82583193f6a94b` | `3e82583193f6a94b` | `984779be87038d2e` | `3e82583193f6a94b` | `984779be87038d2e` | — | `984779be87038d2e` | `3e82583193f6a94b` |
| A3 | copper_dagger | `0bef6d523b5ba40d` | `0bef6d523b5ba40d` | `0bef6d523b5ba40d` | `0bef6d523b5ba40d` | `2bae41f9e1dc0df1` | `0bef6d523b5ba40d` | `2bae41f9e1dc0df1` | — | `2bae41f9e1dc0df1` | `0bef6d523b5ba40d` |
| A4 | steel_battleaxe | `b0ced7defbff5fce` | `b0ced7defbff5fce` | `b0ced7defbff5fce` | `b0ced7defbff5fce` | `86b3accb934244fb` | `b0ced7defbff5fce` | `86b3accb934244fb` | — | `86b3accb934244fb` | `b0ced7defbff5fce` |
| A5 | iron_warhammer | `83a6ebb1fbc87954` | `83a6ebb1fbc87954` | `83a6ebb1fbc87954` | `83a6ebb1fbc87954` | `0cf0ce049cc8be3b` | `83a6ebb1fbc87954` | `0cf0ce049cc8be3b` | — | `0cf0ce049cc8be3b` | `83a6ebb1fbc87954` |
| A6 | copper_spear | `21fa60e672746b03` | `21fa60e672746b03` | `21fa60e672746b03` | `21fa60e672746b03` | `b1302cce4adf07c7` | `21fa60e672746b03` | `b1302cce4adf07c7` | — | `b1302cce4adf07c7` | `21fa60e672746b03` |
| A7 | fire_crystal_staff | `4f4d27a33ed900d5` | `4f4d27a33ed900d5` | `4f4d27a33ed900d5` | `4f4d27a33ed900d5` | `198730cc57952d87` | `4f4d27a33ed900d5` | `198730cc57952d87` | — | `198730cc57952d87` | `4f4d27a33ed900d5` |
| A8 | pine_shortbow | `1fa3544be30cff8b` | `1fa3544be30cff8b` | `1fa3544be30cff8b` | `1fa3544be30cff8b` | `59d03b42aefa4d4b` | `1fa3544be30cff8b` | `59d03b42aefa4d4b` | — | `59d03b42aefa4d4b` | `1fa3544be30cff8b` |
| A9 | steel_sickle | `62c7a2c641c332bb` | `62c7a2c641c332bb` | `62c7a2c641c332bb` | `62c7a2c641c332bb` | `62c7a2c641c332bb` | `62c7a2c641c332bb` | `62c7a2c641c332bb` | — | `62c7a2c641c332bb` | `62c7a2c641c332bb` |
| A10 | off:iron_round_shield | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` | — | `8f2e12f7e27871ca` | `8f2e12f7e27871ca` |
| A11 | iron_shortsword+fire_aspect+knockback+lifesteal | `dc0129c5241d22be` | `dc0129c5241d22be` | `dc0129c5241d22be` | `dc0129c5241d22be` | `4c46be1e25cbbe06` | `dc0129c5241d22be` | `4c46be1e25cbbe06` | `4c46be1e25cbbe06` | `4c46be1e25cbbe06` | `dc0129c5241d22be` |

## Appendix C. Research disposition

Where the research was corrected, or extended, by re-reading the source:

| Research claim | Disposition |
|---|---|
| "void_piercer, lightning_chain_whip, inferno_blade … cannot be loaded in play" | **Wrong.** `Update-1/items-testing-integration.JSON` is category `equipment` and is loaded by `UpdateLoader.LoadAll` (fact 8). Only the `items-testing-tags` weapons are unloadable. |
| "1.8 has four live copies" | **Incomplete.** There are nine, including `BodyPoseTests.cs:407` (fact 4); §4.9's table is the checklist. |
| Bow arrows (new) | Feeding effectTags would make every shipped arrow pierce; the metadata tags must be used (fact 15). |
| "The Point carrier is tunnel-proof" (`SweepSpec.cs:32-33`) | **True only for stationary targets.** Routed to the Line solve, it loses 8-25% of Python's hits on approaching targets (fact 14); fixed by `SweepContact.Point` (D7c). |
| `MaxTargets` (new) | It is honoured in registration order, not contact order (fact 16); fixed before the arrow depends on it (D7). |
| Facing steer | Python **locked** the facing against movement (`_attack_facing_locked`) and spawned a static hitbox at active start from the last click (fact 12), which settles the open question as a parity fix. |
| Lifesteal visibility (new) | The sandbox pins player health, so no heal can be observed there (fact 26). |
| Equipping test weapons (new) | Level and stat requirements block most weapons for a fresh character; debug loadouts assign directly (fact 32). |
| Tooltip (new) | It shows content `Range`, which stops meaning anything after the swap (fact 31). |
| "Spec §16: 16.8-tile longbow carrier" | Unreachable through the generator (fact 6). The real hazards are the unresolved items and the long-range melee content. Both are closed by D1 and D5. |
| "ProvingGround … :1139 (named copy), :1631" and the stale §16 line numbers | Confirmed; the current numbers are used throughout. |
| "Procs are refused first, at Ambient" (rev 1) | **Wrong.** Ambient and BodyDetail share one ceiling with no preemption (fact 29); replaced by explicit headroom (D28). |
| "The SkillGrammar precedent" for amplitude-only grade (rev 1) | **Wrong citation.** SkillGrammar makes rarity structure (fact 39); weapons differ deliberately (D18). |
| "Python itself put the dagger first" (rev 2) | **Wrong.** It left out Python's per-hand cooldown floor (fact 45). With it, Python's `frostbite_hammer` out-damaged `mithril_dagger` 116.7 to 98.3 (§2.4). |
| "Python buffered a click made during an attack" (rev 2) | **Incomplete.** Only a click that had passed the cooldown floor was buffered, and one buffered before the 100 ms cooldown phase was consumed and lost (fact 13). |
| "The per-class balance guarantee" (rev 2's `TheSwingStillLandsWhenItUsedTo` theory) | **Overclaimed.** It compiles at the Linear ease, which only `iron_warhammer` and bare hands swing; the ease moves every other item's first contact (fact 47). The shipped-item guarantee is `EveryShippedSwingLandsWhenAnnounced` (D32). |

## Appendix D. Critique disposition

### Round 1

One row per finding, in the order the four review lenses reported them. **G** = gameplay and balance, **C** = code facts and buildability, **T** = determinism, parity and tests, **V** = the modular-visual effect path. Every claim a disposition rests on was re-read in source on 2026-10-01; the replications are in the session scratchpad (`wspec_r2/arrow.py`, `dps.py`, `resplit.py`).

| # | Sev. | Finding | Disposition | Where |
|---|---|---|---|---|
| G1 | major | The arrow tunnels through an approaching target (Point is solved by `SweepContact.Line` at the target's current position); "tunnel-proof" and "never loses a Python hit" hold only for stationary targets. | **Accepted.** Confirmed in source and replicated: the Line solve loses 7.9% / 16.5% / 18.8% / 25.0% of Python's hits at 1.0 / 2.4 / 2.8 / 4.0 tiles/s. New `SweepContact.Point` (Line verbatim except that a target still overlapping the stretch flown this tick is admitted at `uPrev`): 0 lost at every speed, and identical to Line on every stationary cell. The claims are rewritten. | Fact 14, D6, D7(c), §3.3, §4.2 item 5, §6 `ArrowHitsAnApproachingTarget` and `UncappedCarriersAreUnchanged`, §11 item 12, App. C |
| G2 | major | The bow's "in" probe cannot pass and "out" cannot fail: the arrow lands (~1,429 ms) after the machine is Idle (1,200 ms). | **Accepted.** The projectile class observes until no player-owned Point carrier is live, plus one tick, and its contact is asserted against `600 + 1000·(d − 0.3 − h)/12` within 2 ticks (the reviewer's ±1 tick is too tight: the release tick and the spawn-tick step each quantise one tick). | §2.1 bullet 2, §4.7 item 4 ("observation window", "contact") |
| G3 | major | The announcement omits damage per second; the weapon ranking inverts because per-hit damage is unchanged. | **Accepted.** Every number re-derived from source (`dps.py`) and matches the review. Added §2.4 with both today's and an O4 column, named the inversions, noted that Python's base would narrow but not close the gap (and that Python led with the dagger too), raised O4 to an explicit question coupled to O1, pinned the table as a test, and put it in the W2a-ii commit message. | §2.4, D13, O1, O4, §6 `DamagePerSecondMatchesTheAnnouncedTable`, §10 B and L, §11 item 1 |
| G4 | minor | `TheSharedAttackDefinitionIsNeverMutated` cannot fail for dagger, staff and spear (centre parameter 0 at 1.5 tiles). | **Accepted, with a different probe point.** The suggested 3.0 tiles does not work for every class: with hurtbox 0.4 the spear's centre parameter stays 0 until 3.93 tiles. The theory probes at 2.0 tiles with a 0.05 target radius, where every class sits at 0.377-0.475, and asserts `<` for all nine plus the copy check. | §6 `SweptCombatIntegrationTests`, §2.1 bullet 1 |
| G5 | minor | The player-versus-enemy consequence of the new reaches (enemies reach 1.5; facing commit asymmetry) is unannounced. | **Accepted, and extended.** §2.5 gives each class's free band and the seconds in it at the slowest and fastest chase speeds, the bow's arrows before contact, and the facing asymmetry. Re-reading `EnemyRuntime` found more: three enemies' leash (2 × aggroRange) is shorter than the bow's gate, so they never close (O14, weak point 14). | Fact 36, §2.5, §11 item 14, O14 |
| G6 | minor | The arrow's height gate and terrain blindness are a hit rule, framed as a drawing problem; the bow probes can flake on terrain. | **Accepted**, except the optional `projectile.heightGate` key: rejected, because `weapon-fx.json` is presentation that `WEAPON_FX=0` switches off (D22), and a hit rule must not live there; the arrow keeps the one `CombatHeightGate` every player carrier uses. The rule is stated; the self-test picks a heading flat within ±0.25 tiles or fails loudly. | Fact 38, D6, §2.3, §4.7 item 4 ("arena"), §11 items 2 and 17, O15 |
| G7 | minor | Air-click arrows are aimed along the camera's heading, not at the clicked point. | **Accepted.** For the projectile class, an air click aims at the cursor ray's intersection with the plane at the archer's feet (the arrow's own flight plane), falling back to the ray heading. Input mapping only; the trace cannot see it. A manual third-person check is added. | Fact 37, D27, §2.3, §4.5 item 13, §7, §11 item 15 |
| G8 | minor | On-hit enchantments apply from BOTH hands, so "nothing comes from offHand" is wrong, and the loadout grammar can build an offhand enchantment. | **Accepted.** Fact 10 and D9 corrected (base damage, hand multiplier and lifesteal from mainHand; DoT, knockback and slow from both). `ApplyLoadout` refuses any enchantment on an `off:` entry and any enchantment whose `applicableTo` excludes the item. The orchestrator (golden) is not edited. | Fact 10, D9, D23, §4.7 item 1, W0 done-when, §11 item 16 |
| C1 | blocker | Same as G2 (bow in/out windows; the W2a-ii gate cannot be met). | **Accepted**; see G2. The `contact` print also gives the release-to-hit time. | §4.7 item 4, §9 W2a |
| C2 | major | Same as G1, with a 1/2/3 tiles/s simulation. | **Accepted**; see G1. The kernel change lands at W1b and reaches no existing carrier, so no `FINAL` moves. | D7(c), §5 |
| C3 | major | `WEAPON_SELFTEST`'s exit is not wired: `QuitWhenDiagnosticsSettle` cuts it short beside `COMBAT_SELFTEST` and never quits it alone. | **Accepted.** `AskedWeaponSelfTest`, `_weaponSelfTestDone` and `_weaponSelfTestPassed` join the early return, `settled` and `failed`. (The method is at `:2903` in the unmodified tree, not `:2898`.) | Fact 41, §4.5 item 16, §9 W2a, §10 E |
| C4 | major | `WeaponGrade.For(long tier, …)` is called with `EquipmentItem.Tier`, a `double`: CS1503. | **Accepted.** `For` takes `double tier`; a whole number in 1..4 looks up `TierScale[(long)tier]`, anything else is neutral plus a notice; the test passes doubles, fractional and NaN included. | §3.2 `grades.tier`, §3.3 `WeaponGrade`, §6 `GradeIsBoundedAmplitude` |
| C5 | major | `WeaponStructureTests` scans `tests/`, which contains its own forbidden literals, so it is red forever; it would also walk `obj/`. | **Accepted.** It skips itself by name and every `bin`/`obj` path, builds its tokens by concatenation, and gains the precedent's planted-source fact `TheGuardCanFail`. | §6 `WeaponStructureTests` |
| C6 | major | W0 must edit `CombatWorld.cs` (`Build` is not partial) but does not own it. | **Accepted.** W0 owns `CombatWorld.cs` for one line, `ApplyLoadoutFromEnv();` at the end of `Build`; W0 runs alone. | §4.7 item 2, §9 W0 |
| C7 | major | Acceptance (a) needs a same-wave sibling (`PlayerStrikes`) and symbols Core.Tests cannot see (`AttackRig.WeaponKey`, `RigKeyFor`). | **Accepted.** The rig key moved into Core (`PlayerStrikes.RigKey`, D30); (a) is split into (a1) PlayerStrikeTests, (a2) WeaponFxTests, (a3) AttackRigTests at W2c. Checking the rest of W1c found the same violation in `WeaponFxProbe` (it calls W1a), so W1c now runs alone in its own wave after Wave 1A. ProvingGround's alarm probes call `RigKey` too, which retires the copy at `ProvingGround.cs:836-848`. | D30, §3.3, §4.9 second table, §6 acceptance, §9 Waves 1A-1C |
| C8 | major | `:832` is `BuildAlarmProbes`, not a second catalogue; `CompileEntry` cannot derive a class from an alarm key without throwing. | **Accepted.** `AttackEntry` carries `PlayerStrike? Strike`; `BuildAlarmProbes` is named and resolves through `ResolveWords`; `CompileEntry` compiles `e.Strike!.Attack`; the `arrow` row has its own branch. | Fact 35, §4.8 item 1 |
| C9 | minor | Anchor drift: the pump would sit inside the event loop (`:3008` vs `:3009`); `hpBefore`/`res` are one line high; the click-path swing is `:1763`, not `:1757`. | **Partly accepted.** `:3009` (and the "after the foreach closes" wording) and `:2062`/`:2063` are fixed. **`:1757` is rejected**: re-read, `StartMeleeSwing(hitEnemy, playerSim);` is at `:1757`; `:1763` is a line of `OutOfSwingReach`'s doc comment. | §4.5 item 7, §4.6 item 5 |
| C10 | minor | The shipped `why` key would be an "unknown key" notice on every boot and could break `BuiltInEqualsTheShippedFile`. | **Accepted.** `metadata` and `why` are prose at every level, never read and never a notice; the equality test asserts `Notices` is empty, and a new test proves an unknown key still warns. | D26, §3.2, §4.6 item 2, §6 |
| C11 | minor | F10 mid-windup nulls the pending arrow, and the static branch then spawns the bow's 1.3-tile melee stub. | **Accepted.** The static branch skips projectile attacks: an arrow cleared mid-windup fires nothing, as any F10 mid-windup loses its carrier. The self-test's own toggle cannot drop an arrow (the Point arm of the release condition fires it regardless). | D6, §4.5 item 12 |
| C12 | minor | "Ornament counts 2 / 3 / 4" cannot be read: two of the three grade rows are daggers, which shed nothing. | **Accepted**; see V4 for the replacement rows. | §4.8 item 2, §7 Grade |
| C13 | minor | Counts: nine copies, not eight; D11's cycle omits cooldown (2,080 ms); the gate wants "≥ 9", not "9"; 6 vs 7 unresolved items. | **Accepted, all four.** | Fact 4, App. C, D11, O5, §4.5 item 14, §9 W2a, §6 `UnresolvedItems…` |
| C14 | minor | The trace header prints `mode=sprite` for a default run that draws meshes. | **Accepted.** W0's header prints the resolved arm and the request; Appendix B cells are valid only from `mode=mesh` logs. | Fact 40, §4.7 item 3, §5.1, §5.2, App. B |
| T1 | major | `WEAPON_SELFTEST` runs in the live, self-restocking sandbox: the proc probe's static list can be overwritten, roaming enemies can intercept arrows, and "damaged" is read after a health pin. | **Accepted.** It refuses with `COMBAT_TRACE=1`, clears carriers, hitboxes and the roster, holds the restock, spawns only its own targets with AI held Idle, measures damage inside `ApplyPlayerHit` per target id, keys proc outcomes by target id (the static `LastOutcomes` is gone), and fails on a dead or attacking probe target. | D29, §4.4 item 6, §4.5 item 15, §4.6 item 5, §4.7 item 4 |
| T2 | major | Same as C5 (structure guard matches itself; its falsification is red for the wrong reason). | **Accepted**; see C5. The falsification must now report the real sites and never the test's own file. | §6, §9 W2c |
| T3 | major | The "gate" check only proves `OutOfSwingReach` calls `CurrentStrike()`; nothing asserts that an admitted click can land. | **Accepted.** New unit theory `TheGateNeverAdmitsAClickTheCarrierCannotLand` (× 10); the self-test's gate is now a gated click through the extracted `ClickAt`, which must both start a swing and damage the target at `g − 0.05`, and start nothing at `g + 0.05`. | D4, §4.5 item 7 (`ClickAt`), §4.7 item 4 ("gate"), §6 |
| T4 | minor | Same as C14. | **Accepted**; see C14. | §4.7 item 3, App. B |
| T5 | minor | Same as C12. | **Accepted**; see V4. | §4.8 item 2 |
| T6 | minor | Impact frames are not deterministic: bursts and fades age by the render delta. | **Accepted.** `ImpactBurst` and `SweptAttack` gain `AdvanceForShot(ms)` (the same step their `_Process` calls); the shot path disables their processing and ages each by a fixed amount, written to the manifest as `seqMs`; grade bursts are compared only at equal `seqMs`. | Fact 43, §4.4 items 3-4, §4.8 item 2, §5, §7 |
| T7 | minor | The new parity theory certifies a hand-assembled footprint, not the one the game swings. | **Accepted.** `Compare` gains an `AttackDefinition` overload (static region from `HitboxDefFromAttack`, swept from `FromAttack`), the theory is driven by `PlayerStrikes.ForClass(cls).Attack`, and it asserts the attack's radius and arc. | §6 `SweepParityTests` |
| T8 | minor | The re-split and Band columns are announced but never asserted; the balance guarantee is unarmed-only. | **Accepted.** `EveryClassMatchesTheAnnouncedTable` asserts both columns; `TheSwingStillLandsWhenItUsedTo` becomes a theory over the nine arc classes. | §2.1, §6 |
| T9 | minor | Criterion F's `.Range` evidence covers only `PlayerStrike.cs`. | **Accepted.** `CombatWorld.Weapons.cs` must hold no `.Range`; `CombatWorld.cs` and `CombatWorld.Trace.cs` no `.Range` on an item receiver (the enemy reads do not match), with planted cases. | §6, §10 F |
| T10 | minor | `TraceReset` does not clear the new buffer, and `WEAPON_SELFTEST` is a second writer. | **Accepted.** `TraceReset` clears `_bufferedClick` (landed by W2a-i, which introduces the field, so W2a owns that one line of `CombatWorld.Trace.cs`), and the self-test refuses to run with `COMBAT_TRACE=1`. | §4.5 item 7, §4.7 item 4, §9 W2a |
| T11 | minor | Same as C13's first item (nine copies). | **Accepted**; see C13. | Fact 4, App. C |
| V1 | major | "Procs are refused first, at Ambient" is false: Ambient and BodyDetail share one ceiling; `ImpactBurst.Play` returns `void`, so "procs were drawn" cannot be measured. | **Accepted, option (a).** Procs keep `procBudget` headroom (24 live, 8 per frame) under the shared ceiling, read through a new read-only `VfxBudget.Room` built on the existing expression (extracted once into `Limits`); the per-frame half reads the arbiter's own frame counter, so no frame index is introduced (a separate per-frame cap, option (b), would have needed one). `ImpactBurst.Play` returns its grant; `WeaponProcFx.Play` returns drawn and refused; J asserts drawn > 0 and reports refusals. The false sentence is removed. | Fact 29, D28, §3.2, §4.4 items 4-6, §4.6 item 7, §8, §10 J, §11 item 6 |
| V2 | major | `lendsElement` lends the raw element although the mechanic maps most elements to burn, so acceptance (b) certifies the lie D16 forbids. | **Accepted; the proposed check is adjusted.** Exact hue equality would fail shipped content: `frost_touch` lends ice (`frost`) and applies `slow`, whose hues differ (distance 55.9). The agreement test requires one colour family (same archetype and hue distance ≤ 64): the three shipped pairs pass and lightning → burn (121.8) and holy → burn (181.2) fail. The fix for a failing enchantment is one per-enchantment `enchantmentOverrides` row, because flipping the type row would also unlend `fire_aspect`. Acceptance (b) is split into an honoured element (needs nothing) and the red holy case (needs one row). Scope and D16 reworded. | Fact 23, D16, §3.2, §3.3 `WeaponFxProbe`, §6 `LentElementAgreesWithTheObservedProc` and acceptance (b), Scope item 2 |
| V3 | major | Proc geometry cannot meet §7: bursts 0.22-0.66 above the contact sit inside the impact's bloom on the same frame, inside large bodies, and the heal rings the first-person camera. | **Accepted, with the reviewer's second anchor.** Contact-kind procs stack from the target's drawn top (body apex, else the sprite's 1.9, the damage number's rule, now one constant) 0.35 apart, and start `delayMs` 90 after the hit; the heal plays at the hands' pivot, 0.6 along the facing, so it is in view in first person. The first anchor offered (along the contact normal by ~1.1 × grade) is rejected: for a melee hit at 1.5 tiles it puts the burst at the attacker's face. §7 checks both impact-only and proc frames and adds a first-person check. | D17, §3.2 `outcomes`, §4.4 items 4 and 7, §4.6 item 5, §7 |
| V4 | major | The grade review cannot pass and cannot isolate grade (daggers shed nothing; dagger vs fire greatsword differ in element and shape). | **Accepted.** Three `sword_1h` rows with one look, differing only in grade (T1 common → 1.000 / count 2; T2 uncommon Masterwork → 1.113 / 3; T4 legendary Legendary → 1.454 / 4), with `expectImpactScale` and `expectOrnamentCount` in the manifest; a FAIL on the counts blocks. | §4.8 item 2, §7 Grade |
| V5 | minor | D18 cites SkillGrammar as the amplitude-only precedent, but SkillGrammar adds structure; two rarity vocabularies (mythic). | **Accepted.** The citation is corrected (SkillGrammar is the counter-example, and why weapons differ is stated); `RarityRank` moves into Core as `Rarity.Rank`, SkillGrammar delegates (byte-identical dump), and `grades.rarity` gains `mythic` and must equal `Rarity.Words`. | Fact 39, D18, §3.2, §3.3 `Rarity`, §4.4 item 9, §6 `RarityIsOneVocabulary`, §11 item 10 |
| V6 | minor | Acceptance (a)'s rig-key half cannot run in Core.Tests and would degrade into a re-derivation. | **Accepted**; see C7 (`PlayerStrikes.RigKey` in Core, three branches tested; `AttackRig.WeaponKey` delegates to the Core prefix). | D30, §6 |
| V7 | minor | Same as C4 (`long` tier). | **Accepted**; see C4. | §3.3 |
| V8 | minor | ProvingGround's enchant rows hand-list the orchestrator's outcomes. | **Accepted.** One Core harness, `WeaponFxProbe.ObservedOutcomes`, feeds the orchestrator test, the agreement test and ProvingGround's rows; the manifest's `expectOutcomes` comes from it. | §3.3, §4.8 item 2, §6 |
| V9 | minor | Enchantment coverage reads only `recipes-adornments-1.json`, but updates can add enchantments. | **Accepted.** The coverage and agreement tests load recipes as `CombatWorld.Build` does (base plus `UpdateLoader.LoadAll`). | Fact 44, §3.2, §6 |
| V10 | minor | The `projectile` block would style every future Point carrier from a player-weapon file, and 75 ms draws a 1.5:1 blob. | **Accepted, by scoping rather than moving.** The block is renamed `playerArrow` and read only for a Point carrier with `WeaponFx = true`; every other Point carrier keeps today's drawing. Moving it to `attack-rigs.json` was not taken: that file's loader and BuiltIn test belong to the rig system, and the trail is a player-weapon look. `trailMs` 150 gives a 1.8-tile streak, 3:1 at hit width, asserted from the manifest. | D19, §3.2, §4.4 items 1-2, §7 Arrow |
| V11 | minor | The static (F10) wedge is coloured from damage tags, not the look, and nothing says the static path shows no lent element. | **Accepted.** The wedge takes `ColorFor(look)` at W3a; D15 and weak point 13 state that the static path shows the lent element on the wedge only. | D15, §4.6 item 4, §11 item 13 |
| V12 | minor | "Flip this the day the mechanic exists" understates the work: a chain's effect is outside the closed outcome set. | **Accepted.** The `why` and weak point 7 now list the three steps: a `chain` outcome kind in code, one `outcomes.chain` row, then the flip. | §3.2, §11 item 7 |

### Round 2

One row per finding, in the order the two review lenses reported them. **R2-G** = gameplay and balance, **R2-C** = code facts and buildability. Every claim a disposition rests on was re-read in source on 2026-10-01; the round-2 replications are in the session scratchpad (`wspec_r3/contact.py` for first contact per item and ease, `wspec_r3/pycd.py` for Python's cooldown-floor DPS).

| # | Sev. | Finding | Disposition | Where |
|---|---|---|---|---|
| R2-G1 | major | §2.4, D13 and O4 leave out Python's per-hand attack cooldown, which capped every click at about 1 s; with it, Python's `frostbite_hammer` out-damaged `mithril_dagger`, so "Python itself put the dagger first" is wrong, and §11's divergence list omits the biggest one. | **Accepted, with one correction.** Confirmed (`game_engine.py:3857-3858`, `:3907`; `character.py:2523-2554`, `:2363-2389`; `fast` +0.15), and every number reproduced: Python 116.7 against 98.3. New fact 45; §2.4's paragraph corrected and a "Python, like for like" table added (effective cycle, Python DPS, and Godot with O16 alone and with O4); D13, O4 and §11 item 12 corrected; new **O16** (port the floor as an additive gate, with its A0 consequence stated both ways). **Corrected:** the review says O16 "restores Python's ranking without touching damage". It does not: on Godot's class map O16 alone narrows the tier-3 gap from 1.72× to 1.07× (61.5 against 57.7), O16 with O4 leaves it at 1.10×, and Python's order for that pair returns only with O16, O4 and O3. **Extended:** the same code shows Python's buffer only ever held a click that had passed the floor, and lost one buffered before the cooldown phase, so fact 13 and D10's reason are corrected too. | Facts 13, 45; D10, D13; §2.1 bullet; §2.4; §11 items 1, 12; O1, O4, O16; App. C |
| R2-G2 | major | Attack spec §16 required the swap "behind its own flag beside SweptAttacksEnabled"; rev 2 delivers no gameplay flag and does not say why, so a playtest cannot A/B old and new swings in one build. | **Accepted.** The omission was not deliberate. New **D31**: `WeaponProfilesEnabled` (`WEAPON_PROFILES=0`) beside `SweptAttacksEnabled`. With the flag off, play swings `PlayerStrikes.Unswapped(resolved)`, the whole cached unarmed row carrying `Claimed`/`Resolved`. The review's sketch kept the rig key on the swapped-out strike, which would have produced `weapon:unarmed` for every resolved item, so the rig key is taken from the resolved strike instead (`TheUnswappedStrikeIsTodaysSwing` pins it). §5.2 predicts A1-A11 = W0 with the flag off at W2a-ii and at the final gate, read from headers that say `profiles=off`; `WEAPON_SELFTEST` refuses to run with it off. **Consequence:** the tooltip must honour the flag, and a wave-2 task cannot read a symbol its sibling adds, so the tooltip moved from W2d to **W3c**. | D22, D24, D31; §3.3; §4.5 items 9, 11, 14; §4.7 items 3-4; §4.8 item 3; §5; §6; §9 W2a, wave-2 gate, W3c; §10 C; §11 items 1, 14; §12 intro; App. B |
| R2-G3 | major | The re-split removes travel time linearly but the swing compiles with an eased progress, so first contact drifts by up to about 90 ms per item, unannounced; the replacement "per-class balance guarantee" compiles at Linear, a path only two shipped swings use. | **Accepted, option (a): announce and test at the real ease.** Replicated to 0.1 ms: `frostbite_hammer` 689.8 (+89.8), `inferno_blade` 468.1 (−31.9; −45.5 at 2.5 tiles), `steel_battleaxe` 380.6, `iron_shortsword` 289.5, `blood_reaver` 319.2, `iron_warhammer` 600.0. New fact 47 and **D32**. §2.2 gains an ease column and a "first contact at 1.5 tiles, today → after" column for every shipped item. The swing's ease gets one Core home, `PlayerStrikes.SwingEase`, which `StartMeleeSwing` and the new theory `EveryShippedSwingLandsWhenAnnounced` (16 cases) both call; the class theory is kept and relabelled as the Linear arithmetic check it is. **Option (b) is offered as O17, not taken**, because it is a second gameplay change: it moves the unresolved whip and sickle (+4.3 ms) and the A9 trace arm, which §2.2 and §5.2 promise are unchanged. | Facts 20, 47; D32; §2 intro; §2.1 bullet; §2.2; §3.3; §4.5 item 11; §5.2 "why"; §6; §9 W1a; §10 B, L; §11 items 12, 18; O17; App. C |
| R2-G4 | minor | Some items' effectTags hit far beyond their carrier on every contact (8-tile cone, 10-tile beam, 3-tile circle, chain); §2.2 and §2.5 present per-class reach as the whole story. | **Accepted, with one correction.** Confirmed: the orchestrator hands the executor every live enemy (`TagAttackOrchestrator.cs:153`, `:221`; `CombatWorld.cs:428`), and the geometry defaults come from `tag-definitions.JSON`. **Corrected:** the whip chains about 7.2 tiles per jump, not 5, because both the `chain` and the `lightning` definitions carry a +20% `chain_range` synergy and `ApplySynergies` applies each (`TagParser.cs:175-205`). New fact 46, noted as unchanged by this work, with the authored values O4 would thread. | Fact 46; §2 intro; §2.2 note and `void_piercer` row; §2.4; §2.5 bullet; §11 item 19 |
| R2-G5 | minor | §2.4 says STR, titles, INT, crushing, skill buffs and crit multiply every row alike; precision, crushing and armour breaking, and INT are item-dependent. | **Accepted.** §2.4 now defines the table as the neutral case (STR 0, INT 0, no titles, buffs or crit, before defence, Defense ≤ 10, primary target only), lists the four item-dependent factors with their items and lines, and says which way each moves the comparison. `DamagePerSecondMatchesTheAnnouncedTable` already computes that neutral per-hit and stays pinned to it. | §2.4 |
| R2-G6 | minor | The class theory asserts a subtended arc for the bow, whose §2.1 cell is "— (straight)"; a literal builder must stop or invent a number. | **Accepted, both halves.** The theory asserts no arc and no band for the bow, and asserts `Projectile`, `MaxRange` 10, `OuterReach` 10.30 and `GateReach` 9.50 instead; the §2.1 cells name the 11.52° release stub and say it is not in play. | §2.1 bow row and bullet; §6 |
| R2-C1 | major | The procs probe cannot pass: at 1.2 tiles the hit sets Chase and the same tick's AI turns it into Attack, so the next tick's hook sees an armed enemy, which the spec defines as "probe invalid". | **Accepted.** Confirmed (`EnemyRuntime.cs:184-188`, `:346-352`; hook at `:2965` before `:3074` and `:3176`). Every probe target now sits beyond 1.5 tiles (the procs probe at 2.0, inside sword_1h's contact limit and gate); the pin holds `AttackCooldown` at 3600; "invalid" is defined by what the target armed (attack phase, pending sweep, owned carrier) or its death, never by its AI state. D29's "AI held Idle every tick" is rewritten. `WeaponFxProbe` keeps 1.2 (Core, no AI). | D29; §4.7 item 4 |
| R2-C2 | major | `PG_WEAPON_SHOT` cannot freeze bursts it never gets a handle to: `ImpactBurst.Play` is static and parents the node itself. | **Accepted, the first option (a disabled parent).** `ImpactBurst` and `SweptAttack` never set their own `ProcessMode`, so every child of a `ProcessMode = Disabled` root inherits it. The shot path parents everything to `_shotRoot`, ages its children through `AdvanceForShot` before each capture and frees them after, which releases their holds in `_ExitTree`. No node-returning overload is added. | §4.4 item 4; §4.8 item 2; §9 W3b |
| R2-C3 | major | `ModeName` returns `MESH`, so the prescribed header can never read `mode=mesh`, the string every gate requires. | **Accepted.** The header is given literally with `ModeName(Mode).ToLowerInvariant()`, and W0's done-when says a `mode=MESH` header fails its gate. | §4.7 item 3; §5.1; §5.2 W0; §9 W0; App. B |
| R2-C4 | minor | The `arrow` row is under-specified: a null `Id` throws in `PG_SELFTEST`, the bow identity derives the 10-tile rig, and the row inflates `_weaponKeyCount`. | **Accepted.** `IsArrow` (computed from `Strike.Projectile`); a display-only `Claimed: false` identity carrying the bow attack's numbers, so `StartAttack`'s two reads stay valid without a branch; `DeriveRig` returns `RigPlan.NoneBecause` and `ForceProfile.Neutral` for an arrow; `CompileEntry` tests `IsArrow` before `IsWeapon`; the row is appended after `_alarmCount`, so the header still counts 10 classes. | §4.8 item 1; §9 W2b |
| R2-C5 | minor | The bare arm cannot clear the hands, and `COMBAT_SELFTEST` leaves `iron_shortsword` equipped. | **Accepted.** `ApplyLoadout("")` (alias `none`) clears both hands; every arm starts with its `ApplyLoadout`; empty `WEAPON_LOADOUT` and `COMBAT_TRACE_WEAPON` count as unset, and W0 checks that `COMBAT_TRACE_WEAPON=` prints A0's `FINAL`. | §4.7 items 1-4; §9 W0 |
| R2-C6 | minor | The hold check is ambiguous on the release tick: rotating in the hook before the re-seat would rotate the swing itself. | **Accepted.** The rotation is keyed on `Phase == Active` read at the hook, which excludes the release tick; the release value is recorded at the hook from the live carrier before rotating; the ordering and the reason are stated. | §4.7 item 4 ("hold") |
| R2-C7 | minor | `ForClass` passes an `IReadOnlyList<string>?` where `List<string>?` is required (CS1503), and would alias the item's tag list. | **Accepted.** A fresh `List<string>` copy, with both reasons stated. | §3.3 `ForClass` step 3 |
| R2-C8 | minor | W2c's "green" cannot hold while `WeaponStructureTests` waits on W2a-ii and W2b; W1d's sandbox-fight check cannot fail. | **Accepted, both.** (1) The repository scan is parked by a `ScanSkip` constant (the `BodyTestGates.LibrarySkip` precedent), cleared by a one-line wave-2 gate commit; `TheGuardCanFail` always runs. A `Trait` filter was not used, because it would leave a plain `dotnet test` red between W2c and the gate. (2) The fight clause is dropped, and the `Limits` extraction is checked in the diff. The suggested unit assertion on `Limits` is not possible without a project change: `VfxBudget.cs` is engine-side and not linked into the Visual tests. | §4.4 item 5; §6 `WeaponStructureTests`; §9 rules, W1d, W2c, wave-2 gate |
| R2-C9 | minor | Acceptance (b2) and (c) need the agreement and coverage checks on synthetic input, but both are defined only as theories over loaded data. | **Accepted.** `WeaponFxChecks.CoverageGaps`, `Disagreements` and `SameColourFamily` (Core, pure) are named in §3.3; the loaded-data tests and the acceptance cases call the same helpers. `SameColourFamily`'s metric is now stated exactly (Euclidean on the rows' `hue` triples). | §3.3; §6; §9 W1c |
| R2-C10 | minor | The Band column cannot be built for the bow: the arrow builds no identity. | **Accepted**; see R2-G6. The band is asserted for the nine arc classes, and the §2.1 cell says "stub rig only". | §2.1; §6 |
| R2-C11 | minor | Three code facts are slightly wrong: `BodyStructureTests.cs` and `ProvingGround.cs` are modified, the first ceiling copy is in `ReserveImpl`, and `:382` is `Build`'s signature. | **Accepted, all three.** The baseline lists every modified file (and the precondition now covers W2b's `ProvingGround.cs`); `ReserveImpl` (behind `Take`) is named in D28 and §4.4; W0's line goes immediately after `InitBodies(contentRoot, enemyDb);` (`:610`). | Baseline; precondition; D28; §4.4 item 5; §4.7 item 2; §9 W0 |

### Reconciliation with 33506c8a

Revision 3 was drafted while the creature-body fold-in was still uncommitted. It is now committed as `33506c8a`, whose gate edited `scripts/CombatWorld.Bodies.cs` after the spec's citations were taken. Every `file:line` in §0 and every citation a §3-§9 row relies on (bare `:NNN` continuations included) was re-opened at `33506c8a` on 2026-10-01. Of the files cited, `33506c8a` changed only `CombatWorld.Bodies.cs`, `ProvingGround.cs` (every hunk after `:2579`, below every cited anchor), `BodyPoseTests.cs` and `BodyStructureTests.cs`; `CombatWorld.cs`, `CombatWorld.Trace.cs`, every `src/Game1.Core` file and every other test and script are byte-identical to `6e75fd9d`. The rows below are every citation that did not say what the spec said at HEAD. Rows marked *pre-existing* were already off at `6e75fd9d`, not moved by the fold-in. No decision, row or acceptance criterion changed.

| # | Where | Was | Now | Why |
|---|---|---|---|---|
| RC1 | Fact 40 | `CombatWorld.Bodies.cs` `:113` `Mode = asked ?? DefaultArm` | `:118` `var start = BodyLibrary.Available ? DefaultArm : BodyMode.Sprite;`, `:122` `Mode = asked ?? start;`, the two fallback warnings (`:119-121`, `:123-128`), `ModeName` `:141-146`, and the trace's socket-lock verdict on the arm that ran (`TraceSocketLockVerdict`, `:724-744`) | Substance changed at `33506c8a`. Rewritten to the code. The rows that rest on it still hold: `Mode` is the arm that ran (fallback included), so §4.7 item 3's `ModeName(Mode).ToLowerInvariant()` header prints it, and §5.1, §5.2's W0 row, §9 W0's `mode=mesh requested=unset` and Appendix B's `mode=mesh` rule are unchanged. The header fix stays W0's (`CombatWorld.Trace.cs:80-82` still prints the request). |
| RC2 | §4.7 item 3 | `ModeName` at `CombatWorld.Bodies.cs:130-135` | `:141-146` | Moved by `33506c8a`; same body (`SPRITE`/`PORTRAIT`/`MESH`). |
| RC3 | §6 `WeaponStructureTests` rule (3) | enemy read `atk.Range + 0.6` at `CombatWorld.Bodies.cs:917` | `:940` | Moved by `33506c8a`; same code (`ProbeAttack`), and it still does not match the item-receiver pattern (Bodies.cs is not in rule (3)'s scan anyway). |
| RC4 | §6 `WeaponStructureTests`, "How it reads" | `BodyStructureTests`' rule at `:95-106` | `:94-109` | The fact `LineCommentsAreStrippedButStringsAndCodeAreNot` spans `:94-109` (same span at `6e75fd9d`; *pre-existing*). Note for W2c, not a row change: the stripper is `internal static StripLineComment` (`:168`), with `ScanText` at `:146`, so the conditional extraction into `CodeScan.cs` is not triggered; `WeaponStructureTests` can call it directly. |
| RC5 | Fact 37 | camera ray at `CombatWorld.cs:1676-1677` | `:1677-1678` | *Pre-existing*: `origin` is `:1677`, `dir = camera.ProjectRayNormal(mousePos)` is `:1678`. |
| RC6 | Fact 41; §4.5 item 16 | `QuitWhenDiagnosticsSettle` at `CombatWorld.cs:2903-2925` | `:2903-2923` | *Pre-existing*: the method closes at `:2923`. |
| RC7 | Fact 42; §4.5 item 7 (`TraceReset`) | `CombatWorld.Trace.cs:135-171` | `:134-169` | *Pre-existing*: `TraceReset` runs `:134-169`. |
| RC8 | §4.5 item 15 | `dealt` at `CombatWorld.cs:2078` | `:2079` | *Pre-existing*: `:2078` is a comment; `var dealt = …` is `:2079`. |
| RC9 | D11 | the four scaled phases at `CombatDataLoader.cs:103-106` | `:101-104` | *Pre-existing*: `WindupMs`, `ActiveMs`, `RecoveryMs`, `CooldownMs` are `:101-104`. |
| RC10 | §2.4 | `crushing`/`armor_breaker` at `:194-195` (a bare continuation that, after `WeaponTagModifiers.cs:29`, pointed past that 49-line file) | `TagAttackOrchestrator.cs:176-177` (read), `:199-200` (crushing applied) | *Pre-existing*: `:194-195` is the INT multiply. The file name is now explicit. |
| RC11 | §2.4 | INT elemental at `:187-192` | `:191-197` | *Pre-existing*: the INT block is `:191-197` (`:187-190` are titles and the enemy multiplier). |
| RC12 | Fact 45 | `reset_attack_cooldown` at `game_engine.py:3907` | `:3908` | *Pre-existing*: `:3907` sets `_attack_facing_locked` (fact 12's citation, correct), `:3908` resets the cooldown. |
| RC13 | §3.3 | `SweepSystem.Solve` at `:195-207` | `:194-205` | *Pre-existing*: the expression-bodied `Solve` runs `:194-205`; the `Line or Point` arm is still `:199`. |
| RC14 | §4.2 item 5 | `SweepContact.Line` at `:136-170` | `:136-173` | *Pre-existing*: `Line` closes at `:173`; the reject line D7(c) replaces is still `:168`. |
| RC15 | Baseline; precondition | baseline `6e75fd9d` plus the uncommitted fold-in | a reconciliation note naming `33506c8a`; the precondition marked met | The anchors now describe HEAD. |

Every other citation was confirmed at `33506c8a` as written, including every `ProvingGround.cs` anchor (`:162`, `:319-335`, `:321`, `:384`, `:759`, `:761`, `:784-789`, `:819`, `:830`, `:832`, `:836-848`, `:874`, `:967`, `:1131-1146`, `:1139`, `:1179-1187`, `:1356`, `:1372`, `:1631`, `:1761-1774`, `:1839`) and `BodyPoseTests.cs:407` and `:692`. One consequence of RC1 for the gates, not a change to them: since `33506c8a` every default-arm (Mesh) trace ends with `[trace] socket-lock checked=<n>` after `FINAL` and fails (exit 1 under `COMBAT_TRACE_QUIT=1`) if `n` is 0, so each weapon arm's run is also a socket-lock check. W0 is the first gate that runs it on the weapon arms.

### Wave-2 gate

One row: the defect the wave-2 gate's first attempt found (`checkpoints/weapons/gate-W2/RESULT.md`), and its fix, which was **decided on the owner's behalf** ~~**pending review**~~ so the gate could be re-run, **and kept by the owner** (review wpn-arc-kernel-tipfix, 2026-10-03) (task W2-kernelfix, `checkpoints/weapons/W2-kernelfix/RESULT.md`).

| # | Sev. | Finding | Disposition | Where |
|---|---|---|---|---|
| W2G1 | blocker | `SweepContact.Arc` took first contact from an infinite ray's tangent, asin(rr/d), for every target. When the ray's tangent point lies beyond the blade's tip that angle is wrong both ways: falling before the swing's start, it returned no hit although the TIP then entered the target inside the span (`WEAPON_SELFTEST` in=F for `copper_dagger`, `copper_spear` and `fire_crystal_staff`; dead-ahead clicks the gate admits whiffing for bare hands on golem_stone at 3.05-3.21 tiles and on every tier-4 size, and for sword_1h, axe and mace on the tier-4 sizes; the spear at 3.75-3.93 inside §2.1's 4.00); falling inside the span, it reported contact early, or at all for a target the tip never reached before the swing ended. D4 and acceptance F held only in algebra. Bare hands' share predates this work. | **Fixed,** ~~**decided on the owner's behalf pending review.**~~ **owner: keep (review wpn-arc-kernel-tipfix, 2026-10-03).** The arc solve now takes the earliest u at which the blade SEGMENT touches: u = 0 if already touching, else the near edge of the target's angular window, whose half-width comes from the blade's side (the old asin(rr/d), kept bit for bit), its tip (law of cosines) or the guard's inner end, by where the ray's tangent point falls (D3). The radial band test now uses rr like every other arc test (identical for every compiled carrier, whose carrier radius is 0). Tests: `SweepTipContactTests` (the named bands; D4 over every class x every shipped enemy size x every distance to the gate, dead ahead and across the span, four eases, both directions; exactly-the-overlapping-targets and first-touch theories against an independent closed form checked by dense sampling), 68 of its 84 cases red on the old solve; `AttackRigTests.BuildWeapon` gains W2c's missing guard that `PlayerCarrier(cls)` is the class carrier. `UncappedCarriersAreUnchanged` was re-pinned on its three moved arc lines (one contact the old solve placed 0.671 tiles from a target of contact radius 0.6, two tip entries it never reported), each checked by closed form; every other line is unchanged. **Measured:** all twelve profiles-on `FINAL`s equal column W2, with equal control pairs, and the profiles-off column equals W0, so no trace moved. **Enemy side** (every shipped enemy arc attack, compiled as `BeginEnemySweep` compiles it, against the player's 0.4 hurtbox on a 0.02-tile grid; circle attacks are a different solve and do not change): the ground an enemy swing can land on goes from 355.39 to 355.55 tiles squared (+0.04%). It gains 0.96 tiles squared of tip entries at the far rim of reach (1.89-4.75 tiles from the enemy's centre) and 0.16 where the player's centre is within 0.6 tiles of the enemy's (inside its body, the wide arcs only), and loses 0.96 of false hits at the far corners of reach (1.96-4.75 tiles). Inside 1.5 tiles, where every enemy starts its attack, nothing changes but the inside-the-body case. Where the tip touches first (14.8% of the hit region, from 1.84 tiles out) the enemy's contact lands later, never earlier, by at most 9.7 degrees of its swing: 49.1 ms at the active time `EnemyRuntime` really gives the attack (beetle_armored's insect_sting, 184 ms scaled by 1 / attack speed 0.8 and tier 2's 0.95 to 218.5 ms), 42.9 ms at the shipped, unscaled active times the measurement used (gate-W2-r2 re-measured both). | `SweepContact.cs`; D3; §2.1; `SweepTipContactTests.cs` (new); `SweepCarrierRulesTests.cs` (three reference lines); `AttackRigTests.cs` |
