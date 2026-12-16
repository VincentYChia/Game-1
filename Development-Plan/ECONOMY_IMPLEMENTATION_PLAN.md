# Economy — Implementation Plan (FINAL)

**Status:** 2026-09-23 · **FINAL, implementation-ready** · no code yet. Merchant model and road revamp
defined 2026-09-23.

**Companion docs:**

- `ECONOMY_DESIGN.md`: the *what* and *why*.
- `SETTLEMENTS_PLAN.md`: settlement placement, layout, masks, NPCs and shop buildings. This plan depends
  on it for settlement ranks, shop buildings and shopkeepers.

**Build order:** the order for **both** plans is §12.

**Grounding:**

- **Source.** A code recon of the active Godot game, re-verified on 2026-09-23. 88 code references were
  checked; the 3 that had drifted are corrected here.
- **Line numbers match the current working tree,** which includes uncommitted work (`CombatWorld.cs` +879
  lines). If that work is reverted, `StreamEnemies` moves up about 63 lines.
- **Paths** are relative to `Game-1-Godot/` unless prefixed `modular:` (= `Game-1-modular/`).
- **Numbers** come from models run on the live content: all 40 resource nodes, all 16 hostile species and
  all 105 crafted items with recipes.

**Single source of truth:** every price multiplier is listed in §0.1. Other sections refer to it rather
than repeat it.

---

## 0. The model on one screen

```
A settlement has an ADDRESS   Nation > Region > Province > District (every chunk stores all four ids)
Each address unit has a POOL  what one visit there yields: resources harvested + hostiles killed (§2)

Price = Round( Value × clamp(M, 0.70, 1.50) × Side )

  Value   what the item is worth anywhere              (§4; raw, crafted, quality, durability)
  M       how common it is where the price comes from (§3; the settlement, or a merchant's home)
  Side    buy × 1.00, sell × 0.90                       (Buy 100 / Sell 90)
  Round   1 digit exact; 2 digits end in 0/2/5/8; 3 digits step 5; else floor(digits/2)+1 sig. digits;
          buy rounds up, sell rounds down (§0.1 D)

Sellers   general store + trade shops (priced here) + visiting merchants (priced at THEIR home) (§6)
Stock     a hexagon of six disciplines: >= 50% in a main one, spreading only to neighbours (§6.3)
Buyable   in the seller's stock list, and M ≤ 1.50
Sellable  anything, anywhere, at the settlement's one area price (§6.4)
Rebuy     free undo for 10 min, then the list price at the moment of sale, gone after 60 min
Limits    none for now: purses, stock quantities and daily caps are infinite / off
```

### 0.1 Price multiplier reference (the only copy)

#### A. Value: what an item is worth anywhere

**A1. Raw material**

Anything that appears in a resource-node or hostile drop table, or that has no recipe.

`Value = 10 × Tier × Raw rarity`

| Tier | T1 | T2 | T3 | T4 |
|---|---|---|---|---|
| Multiplier | 1 | 2 | 4 | 8 |

| Raw rarity | common | uncommon | rare | epic | legendary / mythical |
|---|---|---|---|---|---|
| Multiplier | 1.0 | 1.4 | 2.0 | 3.0 | 5.0 |

**A2. Crafted item**

Applied at **every** crafting step:

`Value = (Σ input value × qty ÷ output qty) × Step markup × Step rarity`

| Step markup (item tier) | T1 | T2 | T3 | T4 |
|---|---|---|---|---|
| Multiplier | 1.22 | 1.50 | 1.83 | 2.24 |

| Step rarity (item rarity) | common | uncommon | rare | epic | legendary / mythical |
|---|---|---|---|---|---|
| Multiplier | 1.00 | 1.12 | 1.22 | 1.32 | 1.41 |

- **Where these come from.** They are the square roots of the agreed totals. Two steps give tier ×1.49 /
  2.25 / 3.35 / 5.02 and rarity ×1.00–1.99. These 2-decimal values are what config stores and what tests
  check.
- **Gathered or crafted.** An item that can be both gathered and crafted takes the **cheaper** value.

**A3. Equipment instance**

`Value = crafted value × Quality band × Durability`

| Quality score | 0–4 | 5–9 | 10–14 | 15–19 | 20–24 | 25–29 | 30–34 | 35–39 | 40–44 | 45–49 |
|---|---|---|---|---|---|---|---|---|---|---|
| Multiplier | 0.50 | 0.60 | 0.70 | 0.75 | 0.85 | 0.95 | **1.00** | 1.05 | 1.15 | 1.20 |

| Quality score | 50–54 | 55–59 | 60–64 | 65–69 | 70–74 | 75–79 | 80–84 | 85–89 | 90–94 | 95–100 |
|---|---|---|---|---|---|---|---|---|---|---|
| Multiplier | 1.25 | 1.30 | 1.40 | 1.50 | 1.60 | **1.75** | 1.95 | 2.20 | 2.55 | **3.00** |

- **Band index** = `min(19, floor(score / 5))`.
- **Items without a quality score:** stackables (ingots, planks, potions) count as 1.00. The special
  cases are in §4.3.

| Durability (current ÷ max) | 50% or more | Below 50% | 0 (broken) |
|---|---|---|---|
| Multiplier | 1.00 | 1 − (0.5 − d) × 0.5, i.e. 0.75 just above zero | 0.50 |

This is the game's own `EquipmentItem.GetEffectiveness()` (`src/Game1.Core/Data/EquipmentItem.cs:62-68`).

**NPC-made stock:**

| Seller level | Quality score | Multiplier | Durability |
|---|---|---|---|
| 1 | 20 | 0.85 | 100% |
| 2 | 40 | 1.15 | 100% |
| 3 | 50 | 1.25 | 100% |
| 4 | 60 | 1.40 | 100% |

#### B. Address multiplier M: where the price comes from

**Per address level:**

`Δ = clamp( −step × log2( (density here + ε) ÷ (parent's density + ε) ), −cap, +cap )`

- **ε** = 1% of the material's world density.
- **Absent material:** if the material is absent at this level (density below ε), `Δ = +cap`.

| Level | Compared with | Step per doubling | Cap |
|---|---|---|---|
| Nation | World | 5% | ±10% |
| Region | Nation | 15% | ±30% |
| Province | Region | 8% | ±15% |
| District | Province | 5% | ±10% |

**Reach.** A settlement prices at the levels its rank reaches. Its general store and trade shops use
the settlement's own price; a **merchant uses its home's** (§6.4). Stock pools are in §6.1.

| Settlement rank | Priced at |
|---|---|
| Village | Nation + Region + Province + District |
| Town / Fortress | Nation + Region + Province |
| City | Nation + Region |
| Capital | Nation |

**How M is worked out:**

| Case | M |
|---|---|
| Raw material | `1 + Σ Δ` over the reach |
| Crafted item | `1 + 0.6 × Σ input share × (input M − 1)` |
| Material that never drops anywhere | 1 |
| Gather-or-craft item | Uses the M of whichever source set its value |

For crafted items:

- **Recursive.** An input that is itself crafted uses its own crafted M.
- **Inputs are clamped first,** to 0.70–1.50.
- **Share** is the input's share of the recipe's input value, using world values rather than local prices.

**The clamp:**

| M | Buyable? | Price |
|---|---|---|
| Above 1.50 | **No** | Sells here at 1.50 |
| 0.70–1.50 | Yes | Value × M |
| Below 0.70 | **Yes** | At 0.70 |

#### C. Side

| Side | Multiplier |
|---|---|
| Buy | × 1.00 of the seller's list price |
| Sell | × 0.90 of the settlement's **area price** |

The area price is the lowest list price an item has in that settlement: the settlement's own price, or
the price of any merchant on its rotation who stocks the item there (§6.4). Every keeper in a settlement
pays the same.

#### D. Rounding (only where an amount is shown or charged)

The digit count is taken from the unrounded amount.

| Amount | Allowed values | Examples |
|---|---|---|
| 1–9 | Whole numbers | 7 |
| 10–99 | Ending in **0, 2, 5 or 8** | 10, 12, 15, 18, 20, … 95, 98 |
| 100–999 | Multiples of **5** | 100, 105, … 995 |
| 1,000 and above | `floor(digits/2) + 1` significant digits | 4 and 5 digits keep 3; 6 and 7 keep 4; 8 keeps 5 |

- **Direction:** buy rounds **up** to the next allowed value, and sell rounds **down** to the previous
  one. Rounding up from 99.1 lands on 100, which is on the 3-digit grid.
- **The gap between buy and sell is never below 10%.** How far above 10% it can go depends on the size
  of the amount:

  | Amount | Gap | Average gap |
  |---|---|---|
  | 2 digits | 10–33% | ~16% |
  | 3 digits | 10–17% | ~11% |
  | 4+ digits | 10–11.5% | – |

  Totals are rounded once (below), so buying in bulk brings the gap back toward 10%.
- **Totals** are computed from the exact price, then rounded once.
- **Example:** at list price 88,912:
  - buy = 88,912, rounded up to 3 significant digits = **89,000**;
  - sell = 0.9 × 88,912 = 80,020.8, rounded down = **80,000**.

  The digit rule alone would show 88,912 as 88,900; buy and sell only choose which way to round.

#### E. Rebuy (per sale, in the settlement you sold in)

| Time since the sale | Rebuy price |
|---|---|
| 0–10 min | Exactly what you received |
| 10–60 min | `RoundUp(what you received ÷ 0.90)`, i.e. the list price at the moment of sale |
| After 60 min | Gone |

#### F. Off for now (config switches)

- purses, stock quantities and daily sell caps: infinite / off;
- saturation: off.

There is no relative-price marker: none is shown, by decision (§6.7).

#### Worked examples

All three are real recipes. The address figures are illustrative.

**1. Iron ore at a Village general store in cavern country**

- Value 10.
- M = 1 − 1% − 26% − 2% − 1% = 0.70.
- L = 7.00 → **buy 7, sell 6**.

**2. Iron shortsword sold in a Town by a merchant visiting from that cavern Village**

- Value: 2 iron ingots (10 × 1.22 = 12.20 each) + 1 oak plank (2.50 × 1.22 = 3.05) = 27.45,
  × 1.22 × 1.00 = 33.49.
- Quality: a level-1 merchant's stock, score 20 → × 0.85.
- M:
  - the ingot's M is 1 + 0.6 × (0.70 − 1) = 0.82;
  - oak is scarce here, so the plank's M is 1.17;
  - so M = 1 + 0.6 × (0.889 × −0.18 + 0.111 × 0.17) = **0.92**.
- **Priced at the merchant's home** (the Village, all four levels), not at the Town.
- L = 26.19 → **buy 28.**
- **Selling one in that Town** pays at most 22, because this merchant's price caps the Town's area price:
  0.9 × 26.19 = 23.57, rounded down to the 2-digit grid.

**3. Steel longsword, Masterwork (score 77), 40% durability, in a City (priced at Nation + Region)**

- Value: 2 dire fang (28) + 1 maple plank (18.3) + 4 steel ingots (47.04) = 262.46, × 1.50 × 1.12 = 440.9.
- × 1.75 (quality) × 0.95 (durability).
- × M 1.14, because its inputs are scarce around this City.
- L = 835.7 → **buy 840, sell 750** (0.9 × 835.7 = 752.1, rounded down to a multiple of 5).

---

## 1. The smallest pricing region: the District

**Real counts** (live generator, `conformance/goldens/db_parity/geography.json`):

| Level | Count |
|---|---|
| Nation | 5 |
| Region | 24 |
| Province | 194 |
| District | 625 (~420 chunks each) |

**Why the District:**

- **It is the finest level of the address the game already has,** with ids, names and parent links.
- **Its pool is stable:** roughly 40–550 deposits.
- **There is at most one Village seat per district** (settlements plan). Districts where the land doesn't
  qualify have no settlement and no shop.
- **Smaller units carry no signal.** A land chunk grows one resource family and usually has no deposit;
  a 3×3 ecosystem cell holds about two.

---

## 2. Material pools (simulated once per world)

### 2.1 The unit: one visit

A recenter happens when you move 5 or more chunks. It rebuilds the whole window:

- it re-rolls every enemy (`CombatWorld.StreamEnemies`, `scripts/CombatWorld.cs:867-909`);
- it re-creates every resource node, un-depleted (`RecenterWorld`, `scripts/WorldBootstrap.cs:388-401`).

So the common unit is **one visit**: harvest every node once and kill every hostile once. In-place
respawn (30–300 s, `NaturalResourceRuntime.cs:168-180`) only matters if the player camps, and is ignored.

### 2.2 Resources

**R1 — Replay placement.** For all 262,144 chunks, call the placer's own decision functions from
`ResourcePlacementRules` (§8.2). These are the same functions `ResourcePlacer` calls:

- whether each deposit slot exists;
- its centre;
- which node it gets;
- its nominal node count;
- the per-node candidate positions (the `PlaceDeposit` fan-out).

For lake and river chunks, call `ChunkGenerator.Generate(cx, cy, chunkSeed, geoType, geoDanger)`, which
is pure (`scripts/ResourcePlacer.cs:110-116`). Keep the fishing spots.

**R2 — Terrain check (approximate).**

- **Tested points:** deposit centres and fishing spots.
- **Surface:** `TerrainHeightField.NaturalHeight` (`scripts/TerrainHeightField.cs:572`), which is pure and
  safe to run in parallel.
- **Units:** world units, where 1 tile = 1 unit.

| Rejected if | Threshold |
|---|---|
| Centre height below `WaterLevel` (`TerrainHeightField.cs:46`) | 0.2 |
| Slope (rise over run, by finite differences) above `MaxResourceSlope` (`ResourcePlacer.cs:38`) | 0.42, about 23° |
| Tree deposit height above | 210 |
| Fishing spot height at or above water level − | 0.2 |

**Also rejected:** deposit centres inside a settlement footprint (`SettlementRegistry.IsInsideFootprint`,
once settlements plan S1 exists; until then the mask is null).

**Why this is approximate.** The live gates read the road-graded, pad-flattened surface. They also
include road and station gates (`ResourcePlacer.cs:187-189`) and per-node spacing. R2 covers the rest with
a **per-family fill factor**: the share of nominal nodes that really land.

- It is fitted once per content version, with the `G1_DEBUG` harness running `DebugDryPlace` over at
  least 50 windows.
- It is stored in config, not per seed.

**R3 — Window caps.** The placer caps each window at **150 nodes of one type** and **1,700 in total**
(`ResourcePlacer.cs:32, 35`). The resource window is ±5 chunks, i.e. 11×11 (`WorldBootstrap.cs:50`).

1. Step over window centres every 5 chunks (the recenter spacing, `WorldBootstrap.cs:78`).
2. Apply both caps first-come, in row-major chunk order, the same as the placer.
3. Average over the windows that cover each chunk.

**R4 — Loot Monte Carlo.**

- Call the real `NaturalResourceRuntime.GetLoot(PythonRandom)` (`src/Game1.Core/World/NaturalResourceRuntime.cs:159-166`).
- Run it **100,000 times per node type,** with a fixed seed.
- Exclude player luck, Enrich and Fortune, which are applied after the roll (`GatheringSystem.cs:137-160`).

### 2.3 Hostiles

**H1 — Spawn Monte Carlo.** Enemy spawns can't be replayed per chunk: they draw from one random stream
shared across every window rebuild (`CombatWorld.cs:306`).

- **Extraction.** The spawn loop moves into `EnemySpawnRules.SimulateWindow` (§8.2). The game calls it
  with its live stream; the simulation calls it with a fixed seed per lattice window:
  `Hash(simSeed, centreX, centreY)`.
- **Lattice.** Run it over the same 5-chunk lattice, with enemy window radius 8 (17×17 chunks), and
  average spawns per chunk and species.
- **The rule it reproduces:**

  | Chunk danger | Spawns |
  |---|---|
  | 1–2 | Nothing |
  | 3–4 | Tier-1 enemies |
  | 5–6 | Tier-2 enemies |

  - count per chunk is uniform on {1, 2, 3};
  - species is uniform over that tier's pool;
  - position is `RandInt(2, 13)` on each axis;
  - positions within 26 tiles of (8, 8) are skipped;
  - **at most 150 per window.**
- **Why the cap matters:** a fully Lethal window would draw about 578 spawns and keep 150.

**H2 — Loot Monte Carlo.**

- Call the real `EnemyDefinition.GenerateLoot(PythonRandom)` (`src/Game1.Core/Combat/Enemies.cs:85-92`)
  100,000 times per species.
- There are no luck, level or boss modifiers on enemy loot.

### 2.4 The pool

For each address unit U, built bottom-up (district, province, region, nation, world):

```
pool_U[m]    = Σ chunks c in U of [ Σ nodes accepted(c,n) × meanLoot(n,m) + Σ species spawns(c,s) × meanLoot(s,m) ]
density_U[m] = pool_U[m] ÷ chunks(U)
inPool_U[m]  = pool_U[m] ≥ 1.0  AND  density_U[m] ≥ 0.002
```

- The density test stops one stray deposit from putting a material in a whole nation's pool.
- Pools are stored sparse: about 850 units × ~70 materials.

### 2.5 What the pools reveal (real data)

**Materials you can hunt: 9.** Only tier-1 and tier-2 enemies spawn in the live world.

- wolf_pelt, dire_fang (wolves);
- slime_gel, water_crystal (slimes);
- beetle_carapace, earth_crystal (beetles);
- living_ichor, shadow_core, iron_scales (tier-2 variants).

**Orphans: nobody can gather or hunt these.**

| Material | Why it has no source |
|---|---|
| `adamantine_scales`, `orichalcum_scales`, `primordial_scales`, `chaos_scales` | Tier-3/4 fishing spots never spawn |
| `essence_blood`, `spectral_thread`, `golem_core` | Tier-3/4 enemies never spawn |

**Blocked recipes.** Recipes that need an orphan. For example `mithril_axe` needs `golem_core`.

**Undefined drops.** Five enemy drop ids have no item definition: arcane_dust, drake_scale,
lightning_essence, shadow_crystal, storm_core. They are Update-1 test content, and are excluded from trade.

**Emergent regional identity.** Nobody authored these; they fall out of the pools:

- forest regions have no ore;
- fire and air crystals are densest in lakelands (from fishing);
- dangerous districts are the cheap source of pelts, gels and carapaces.

The report (§11.4) lists all of it.

### 2.6 Known gaps in the simulation (by design)

| Gap | Why it is acceptable |
|---|---|
| **Potential, not realised, supply.** Kills by damage-over-time, and chain secondaries of single-target attacks, grant no loot (`EnemyRuntime.cs:749-751`; `TagAttackOrchestrator.cs:249`). | That is a combat bug, tracked separately. |
| **Area-skill kills over-grant loot,** a copied Python bug (`TagAttackOrchestrator.cs:333-336`). | Also a combat bug; the simulation uses one roll per kill. |
| **R2 is approximate** (§2.2). | Calibrated by the fill factors. |

---

## 3. The address multiplier

The tables are in §0.1 B. Rules not covered there:

- **Absence propagates.** A material absent at a level takes that level's full +cap.
  - Without this, a material absent from a *whole nation* would price lower (at most 1.10×) than one
    absent from a single region of a nation that has it (up to 1.55×).
  - With it, the first reaches the 1.50 ceiling as it should.
- **Every permanent seller in a settlement quotes the same M.** A visiting merchant quotes its home's.
- **Bigger settlements have smoother prices by design,** because fewer levels apply to them.

---

## 4. Value

The tables are in §0.1 A.

### 4.1 Raw materials

- **Raw** means it appears in any drop table, or it has no recipe.
- **If a raw material also has a recipe,** its value is `min(raw value, crafted value)`. Four exist
  today: `fire_crystal`, `essence_blood`, `adamantine_ingot`, `etherion_ingot`.

### 4.2 Crafted items

**The formula** is §0.1 A2, applied recursively through every recipe input.

**Recipe rules:**

- use the item's **cheapest** recipe;
- **skip** self-referential recipes (the refining "rarity upgrade" recipes, e.g. 4 iron ingots into 1);
- **skip** recipes whose output isn't an item (enchantments);
- use only the **live `RecipeDatabase`** (160 recipes), never the raw JSON, which includes test recipes;
- **memoise**, and guard against cycles.

**Special cases:**

| Case | How it is valued |
|---|---|
| **Invented (LLM) items** | Injected as materials plus recipes by `InventedRecipeStore`; valued by the same rules. A missing tier counts as T1, a missing rarity as common. |
| **Applied enchantments** | Add the value of the enchantment's recipe: `Σ input values × step markup of the recipe's station tier`, rarity 1.00. First pass; tune with the report. |
| **Equipment used as a recipe input** | Its catalog value at quality 1.00×, full durability. |
| **Item ids with no definition** | Not tradeable. Logged. |

### 4.3 Quality

**The curve.** The 20 bands in §0.1 A3 are read from a smooth cubic, fitted in log space through four
anchors: 0.5× at 0, 1× at 30, 1.75× at 75, 3× at 95.

- Single offset-exponential curves were tried first. None of them passes through all four anchors,
  because 0, 30 and 75 lie on a straight line.
- **The game reads the table, never the curve.**

**The score:**

- **Where it comes from.** `score = round(performance × 100)`, clamped to 0–100. Performance is the
  minigame's 0–1 result.
- **Where it is stored.** On the equipment item as `Bonuses["craft_quality_score"]` (int), next to the
  existing `Bonuses["craft_quality"]` (tier name). It is saved (§8.5).
- **Equipment crafted before the fix** has a tier name only, so it maps to the middle of that tier:

  | Tier | Score | Multiplier |
  |---|---|---|
  | Normal | 12 | 0.70× |
  | Fine | 37 | 1.05× |
  | Superior | 62 | 1.40× |
  | Masterwork | 82 | 1.95× |
  | Legendary | 95 | 3.00× |

- **Non-crafted equipment** (loot, starting gear, quest rewards) gets score 30, i.e. 1.00×.
- **Quick craft** records performance 0.0 (`scripts/CraftingScreen.cs:218`), so it gets score 0, i.e.
  0.50×. That is intended: the minigame is what adds value.

### 4.4 Why a square-root markup at every step

Modelled on all 105 crafted items, at 1.00× quality and M = 1.

- **Single craft:** buy the inputs, craft, sell back at 90%.
- **Raw → finished:** buy the raw materials, do every step, sell back at 90%.

| Rule | Single craft, median | Single craft, max | Raw → finished, median | Raw → finished, max | Items that lose money from bought inputs |
|---|---|---|---|---|---|
| Once: full markup on the raw bill, final step only | 1.46 | 9.0 | 2.5 | 9.0 | 14 |
| Full markup at every step | 2.52 | 9.0 | 4.1 | 55.6 | 0 |
| **Square root at every step (chosen)** | **1.51** | **2.84** | **1.9** | **6.5** | **0** |

**Why "once" was rejected:**

- refining T4 legendary material returned 9× in a single craft;
- refining captured all the value, so finishing goods from bought ingots lost money.

**Why full markup at every step was rejected:** it compounds. A two-step T4 item reaches 5 × 5 = 25× its
raw bill, and the worst case is 56×.

**What the square root achieves:**

- **Every step pays, and none pays absurdly.** Median single-craft return by tier:

  | Tier | T1 | T2 | T3 | T4 |
  |---|---|---|---|---|
  | Median return | 1.10 | 1.51 | 2.01 | 2.66 |

- **It sits in the same range as hauling,** whose best route pays +93%.

**Typical crafted value** (median, excluding crafting stations):

| Tier | T1 | T2 | T3 | T4 |
|---|---|---|---|---|
| Value | 45 | 179 | 1,310 | 3,473 |

**The most valuable items** are tier-4 crafting stations, at 18,000–38,000. They are endgame investments,
never stocked by NPCs.

### 4.5 Crafting to sell

Buy the inputs at list price, craft, sell the result back to a shop. Common-rarity output:

| Tier | Quality 1.00× | Band 40–44 (1.15×) | Masterwork 75–79 (1.75×) |
|---|---|---|---|
| T1 | 1.10× | 1.27× | 1.93× |
| T3 | 2.01× | 2.31× | 3.52× |
| T4 | 2.66× | 3.06× | 4.66× |

- **Low quality from bought inputs loses money.** At 0.85×, T1 returns 0.93×.
- **Gathering your own inputs always pays.**
- **Nothing at the shop limits volume for now** (§6.7). Crafting time, travel and pack space do.

---

## 5. Trading: spread, rounding, rebuy

**The spread and rounding** are in §0.1 C and D.

**Consequences:**

- **Buying and selling back in the same settlement always loses.** This covers any seller there,
  including every merchant on the rotation (§6.4). The property test covers every buy / sell / rebuy
  sequence within one settlement. Crafting is excluded because it is profitable by design.
- **A haul pays only when** `clamp(M_B) ÷ clamp(M_A) > 1.11`, before rounding. Cheap single items need a
  little more, because of the coarser 2- and 3-digit grids.
- **The best haul** pays about **+93%** (0.9 × 1.50 ÷ 0.70).

### 5.1 Unit prices vs totals

- **Rows** show rounded unit prices.
- **The confirm button** shows the **rounded total**, computed from the exact price. It may differ from
  unit × quantity by one rounding step.
- **Cheap stackables stay fair.** Example at list price 7.4:

  | Quantity | Buy | Sell |
  |---|---|---|
  | 1 | 8 | 6 |
  | 20 | 150 | 130 |
  | 200 | 1,480 | 1,330 |

  The larger the total, the closer buy and sell come to exactly 10% apart.

### 5.2 Rebuy details

Each sale adds an entry to that settlement's buyback list, which every keeper there shows:

`{ itemId, qty, paid (the rounded total received), soldAt (clock seconds), full item }`

The full item covers rarity, crafted stats, and the equipment serialisation: durability, quality score,
quality tier and enchantments.

**Partial rebuy of a stack:**

| Window | You pay |
|---|---|
| Undo | `RoundUp(paid × q ÷ qSold)` |
| Paid window | `RoundUp(paid × q ÷ qSold ÷ 0.90)` |

**A complete undo refunds exactly `paid`.**

**Other rules:**

- prices are locked at the sale, so waiting gains nothing;
- same settlement only (any keeper there);
- equipment comes back as the exact item;
- entries are saved and expire lazily, measured on the play clock.

---

## 6. Sellers

> **Defined 2026-09-23.** This section was a definition gate. The guiding principle is readability over
> realism: representative is enough.

### 6.1 The economy area

Every settlement has one **economy area:** its central square and the buildings facing it (settlements
plan §3.1). Three kinds of seller trade there:

| Seller | What it is | Priced at | Stocks from |
|---|---|---|---|
| **General store** | Permanent. The local basics. | The settlement's own address | Its district's pool |
| **Trade shop** | Permanent. A local specialist. | The settlement's own address | The pool at the settlement's own level (Town: province; City: region; Capital: nation) |
| **Merchant** | A visitor from another settlement. It keeps a stall for a while, then moves on (§6.4). | **Its home's address,** not the host's | Its home's pool, at the home's level |

**By rank:**

| Rank | Priced at (reach) | General store | Trade shops | Merchant stalls | Merchants based here |
|---|---|---|---|---|---|
| Village | Nation + Region + Province + District | 1 (level 1) | – | 1 | 1 (level 1) |
| Town / Fortress | Nation + Region + Province | 1 (level 1) | 1 (level 2) | 1 | 1 (level 2) |
| City | Nation + Region | 1 (level 2) | 2 (level 3) | 2 | 2 (level 3) |
| Capital | Nation | 1 (level 2) | 3 (level 4) | 3 | 3 (level 4) |

- **Permanent sellers share the settlement's price.** Every permanent seller in a settlement quotes
  the same local price for an item.
- **Big economy areas have names.** A City's is its marketplace. A Capital's is its grand market, whose
  hall houses the trade shops.
- **The wandering trader near spawn** (`modular:progression/npcs-3.JSON:146`):
  - it is a level-1 general store, priced at the district it stands in, and is its own economy area;
  - it opens through a **Trade** button added to its existing dialogue, because it has a speechbank,
    quests and other services;
  - settlement keepers, by contrast, open their shop directly.
- **Ids:**

  | Thing | Id |
  |---|---|
  | General store | `S{settlementId}:g` |
  | Trade shops | `S{settlementId}:t0`… |
  | Stalls | `S{settlementId}:m0`… |
  | Merchants | `M{homeSettlementId}:{k}` |
  | Wandering trader | `N{npcId}` |
  | Economy area | The settlement id |

- **Hamlets, Camps and peddlers are deferred.** They are not part of any current phase.

### 6.2 Identity: names come from the World System, not the trade

- **Every seller is an NPC** with a record in the World System's NPC shape, as in
  `modular:progression/npcs-3.JSON`: `npc_id`, `name`, `title`, `narrative`, `locality`, `faction`,
  `services`, `metadata`.
- **The name and title are narrative.** They never say what the seller trades.
- **Placeholder records.** Until the World System furnishes them, Settlements S1 generates them:

  | Field | Placeholder |
  |---|---|
  | `name` | From the home nation's naming flavour (a new `NameGenerator.NamePerson`) |
  | `title` | `of {home settlement}` |
  | `narrative` | One line from the home's region identity |
  | `locality` | The home settlement and its address ids |
  | `services.canTrade` | `true` |
  | `metadata.tags` | `["seller", kind]` |

- **The World System's NPC tool can later replace** the name, narrative and personality without
  touching the stock rules.

### 6.3 The hexagon: what a seller stocks

Every tradeable item belongs to one of six disciplines, arranged in a ring. Neighbours on the ring are
related trades.

```
              Smith
           /         \
     Engineer         Refining
        |                 |
     Enchanter      Hunting/Gathering
           \         /
              Alchemy
```

| Discipline | Items | How an item is assigned |
|---|---|---|
| Smith | Weapons, armour, tools | Its cheapest recipe comes from the smithing recipes |
| Refining | Ingots, planks, refined stone | …from the refining recipes |
| Hunting/Gathering | Every raw material: ore, logs, stone, herbs, fish, monster drops | It is raw (§4.1) |
| Alchemy | Potions and other consumables | …from the alchemy recipes |
| Enchanter | Accessories | …from the adornment recipes |
| Engineer | Devices: turrets, bombs, traps | …from the engineering recipes |

A recipe's discipline is the `stationType` its file was loaded with (`RecipeDatabase.LoadFile(path,
stationType)`, `src/Game1.Core/Data/RecipeDatabase.cs:43, 91`). The refining recipes carry no
`stationType` field of their own.

**Points.** A seller's level gives it points, and one point is one distinct item in stock.

| Level | 1 | 2 | 3 | 4 |
|---|---|---|---|---|
| Points | 6 | 10 | 14 | 20 |
| NPC stock quality score | 20 (0.85×) | 40 (1.15×) | 50 (1.25×) | 60 (1.40×) |

**Two rules keep sellers focused, with soft edges:**

1. **Main discipline:** at least half the points, rounded up.
2. **Adjacency:** points spread outward along the ring. A discipline may hold points only if its
   neighbour one step closer to the main holds at least as many. The opposite discipline compares
   against the larger of its two closer neighbours.

So a small seller strays a little into its neighbours, and only large sellers reach across the hexagon.

| Seller | Main | Profile |
|---|---|---|
| Level 1 (6 points) | Hunting/Gathering | Gathering 3 · Refining 2 · Alchemy 1 |
| Level 2 (10 points) | Smith | Smith 5 · Refining 3 · Engineer 1 · Gathering 1 |
| Level 4 (20 points) | Smith | Smith 10 · Refining 4 · Engineer 3 · Gathering 2 · Enchanter 1 |

**Choosing the main discipline:**

| Seller | Main |
|---|---|
| General store | Always Hunting/Gathering |
| Trade shops | The settlement's strongest crafting disciplines (all but Hunting/Gathering) by weight in its stock pool. One per shop, no repeats; ties go by ring order. |
| Merchants | The home's strongest disciplines by weight, all six eligible. One per merchant based there, no repeats. |

**Allocating the points** (deterministic):

1. The main gets `ceil(P / 2)`.
2. Each remaining point goes to the discipline with the highest `weight ÷ (points + 1)`, among those
   that still have unpicked candidates and would still satisfy the adjacency rule. Ties go to the
   discipline closer to the main, then by ring order.
3. If no discipline qualifies, the point goes to the main. If the main has no candidates left either,
   the point goes unspent, and the seller stocks fewer items.

**Candidates** (per discipline):

- **Raw material:** it is in the seller's stock pool and buyable at the seller's price (M ≤ 1.50).
- **Crafted item:** all of these hold:
  - it is buyable;
  - its **main raw ingredient** is in that pool (the raw material with the largest share, by value, of
    the item's flattened raw bill);
  - its tier is no higher than the highest raw tier in the pool.
- **Never stocked:** crafting stations, quest items, enchantments, undefined ids.
- **Merchants only:** never an item the host's general store or trade shops stock (§6.4).

**Weights:**

- a raw material weighs its share of the pool's total value (units × value);
- a crafted item weighs its main raw ingredient's share;
- a discipline weighs the sum of its candidates.

**Picking:** within each discipline, the top `points` candidates by `u^(1/w)`, where
`u = Hash(worldSeed, sellerId, itemId)` in (0, 1).

- **The Buy tab lists exactly the picked items.**
- **Adding content never reshuffles a seller,** except to insert a new item where it scores higher.

**NPC stock** has the quality score of the seller's level, at 100% durability.

### 6.4 Merchants

**Home.** Every settlement is home to merchants (§6.1). A merchant's level is its home's: Village 1,
Town 2, City 3, Capital 4.

**Priced at home.** A merchant quotes its home's prices: the home's address, at the reach of the home's
rank. It does not use the address of the town it is standing in.

**No overlap with the host.**

- A merchant never stocks anything the host's permanent sellers stock.
- It brings speciality goods the host can't otherwise buy.
- So what a merchant carries depends on where it is standing.

**The rotation** (deterministic, nothing simulated):

1. **Merchants travel within their region.**
2. **Two lists per region.** List the region's stalls (by settlement id, then stall index) and its
   merchants (by home settlement id, then index). Both lists have the same length n, because each
   settlement has as many stalls as merchants based there.
3. **Time comes in slots.** A slot is **2 in-game days**: 20 minutes of play at the 600-second day.
4. **The rule.** In slot t, merchant i stands at stall `(i + k_t) mod n`, where:
   - `k_t = c + Hash(seed, regionId, t) mod (n − 2c + 1)`;
   - `c` = the most stalls any settlement in the region has (at most 3).

**Why this works:**

- Each settlement's stalls and merchants form matching consecutive blocks of at most c.
- The shift k_t always lies between c and n − c.
- So no merchant ever stands in its own home, and every stall has exactly one visitor.
- A region with n < 2c leaves a stall empty in any slot that would bring a merchant home.

**Between stalls merchants are simply away.** They are not simulated on the roads; visible caravans are
deferred.

**When a slot turns over, the visitor changes:**

- before Settlements S3, the keeper is swapped in place;
- from S3, the leaving merchant walks out through the nearest gate and the next one walks in.

**One settlement, one sell price.** You sell to the settlement, not to a stall, so every keeper in an
economy area pays the same:

```
area price(item) = the lowest list price the item has in this settlement:
                   the settlement's own price, or the price of any merchant who visits it
                   (the region's rotation, minus the merchants based here) and stocks the item here
sell             = RoundDown(0.90 × area price × qty)
```

- **Buying anything here and selling it back here always loses.** That includes buying from a merchant
  and waiting for it to leave: the area price counts every merchant on the rotation, not only the one
  present.
- **The area price is fixed per settlement and item.** It doesn't flicker with who is present.
- **Consequence:** goods that merchants carry within a region are not worth hauling within that region,
  because the merchant already brings them. Hauling between regions, where the largest price gaps are
  (the Region level is ±30%), is unaffected.

**Cost.** A settlement's area prices are computed once, on first open: n merchants × at most 20 items
each.

### 6.5 Opening hours

- **Everything is open all the time** for now. Merchants are present whenever the rotation places them.
- **A `schedule` field** on each seller defaults to `always`, as a hook for vendors who trade at certain
  hours or seasons. Seasons will need a day-of-year on the clock.

### 6.6 State

- **A settlement's only economy state is its buyback list** (§5.2).
- **Where merchants are** is computed from the clock, never stored.
- **Unvisited settlements** store nothing and cost nothing.

### 6.7 Limits (all off for now)

| Limit | Current | If switched back on |
|---|---|---|
| Purse | Infinite | Items per day by seller level (3 / 8 / 25 / 60) × the typical crafted value of the tier band (T1 45, T2 179, T3 1,310, T4 3,473) |
| Stock quantity | Infinite | Finite, with restock over in-game days |
| Daily sell cap | Off | Per item per day, per settlement |
| Saturation | Off | Spec below |

**Saturation spec** (Phase 3, behind a flag):

- tracked per settlement and item, as `sat` between 0.80 and 1.00;
- **at day rollover:** `sat = max(0.80, sat − 0.5 × unitsSoldYesterday ÷ 10)`;
- **then** it recovers toward 1 by a factor of 0.7 per day;
- **it scales the settlement's list prices,** so buy and sell stay exactly 10% apart;
- **it never changes during a visit.**

**No relative-price marker.** Prices are never tagged "cheap here" or "dear here" (decided 2026-09-23).

---

## 7. The shop screen

**Opening:**

- click a keeper, or press F near one;
- the keeper turns to face you;
- the shop opens directly: no dialogue, no mood text, ASCII only.

**Header:**

- the seller's name and title, from its NPC record;
- for a merchant, `visiting from {home}`;
- the settlement and its address;
- your Marks;
- **a small hexagon drawing of the seller's profile:** six axes, each filled by its points. It is a drawn
  shape, not text.

**Tabs:**

- **Buy:** the seller's picked items, showing icon, name in its rarity colour, tier and unit price.
  Equipment also shows its quality tier.
- **Sell:** everything in your pack, at the settlement's area price, which is the same at every keeper
  here.
- **Buyback:** your sales in this settlement, with the time left, e.g. `Undo 7:42` or `Rebuy 100 43:10`.

**Quantity picker:** 1 / 5 / 10 / Max. The confirm button shows the rounded total, e.g. "Buy 10 for 70".
While limits are off it can only be disabled by "Not enough Marks" or "No room in pack".

**Advanced tooltips** (`UiPrefs.AdvancedTooltips`) show the price as a line of additions, e.g.
`base 10 | Ashvale -1% | Deepholm -26% | Greyfold -2% | Millbrook -1% = 70% -> 7`. For a merchant the line
shows its home's address levels.

**Screen pattern:** copies `CraftingScreen` (`scripts/CraftingScreen.cs:62-108, 435-449`):

- `CanvasLayer` Layer 10;
- a balanced `UiHub.OpenScreens` counter (`UiHub.cs:7-11`);
- Esc handled, then `SetInputAsHandled`.

---

## 8. Code plan

### 8.1 New Core modules (`src/Game1.Core/Economy/`, pure, databases passed in)

| File | Responsibility | Key API |
|---|---|---|
| `EconomyConfig.cs` | Loads §8.4 (the `GeoConfig.Load` pattern) | `static EconomyConfig Load(string contentRoot)` |
| `ItemCatalog.cs` | One lookup for material and equipment databases, including invented and Update-N items; raw/crafted classification; recipes by output; each item's hexagon discipline (§6.3) | `bool TryGet(string id, out ItemInfo i)` where `ItemInfo(Id, Kind {Material, Equipment}, Tier, Rarity, Category, IsRaw, Discipline)`; `IReadOnlyList<Recipe> RecipesFor(string id)`; `IEnumerable<ItemInfo> Tradeables` |
| `ValueCalculator.cs` | §4 and §0.1 A | `double Value(string id)`; `double InstanceValue(ItemStack s)`; `ValueTrace Explain(string id)` |
| `DropSimulation.cs` | §2 R1–R4, H1–H2. Terrain sampler and mask are passed in as delegates. Cancellable. | `static DropWorld Run(WorldMap map, ResourceNodeDatabase nodes, EnemyDatabase enemies, ChunkGenerator chunkGen, BiomeGenerator biomeGen, long seed, Func<double,double,double> naturalHeight, Func<int,int,bool>? insideSettlement, EconomyConfig cfg, CancellationToken ct)` |
| `LootProfile.cs` | Loot statistics per node and per species | `double Mean(string sourceId, string materialId)`; `double Presence(...)` |
| `MaterialPools.cs` | §2.4 | `double Density(AddressLevel lvl, int unitId, string m)`; `bool InPool(...)`; `IReadOnlyList<string> Orphans`; `IReadOnlyList<string> BlockedRecipes` |
| `AddressPricing.cs` | §3 and §0.1 B. Settlement price, merchant (home) price, and the area price (§6.4) | `PriceInfo Price(SellerSpec seller, string itemId, ItemStack? instance)` returning `{ Value, M, Clamped, L, Buyable, Breakdown }`; `double AreaPrice(string settlementId, string itemId)` |
| `SellerDirectory.cs` | §6.1–6.3: seller specs from `SettlementRegistry` plus the canonical `canTrade` NPCs; mains; stock picks (merchants per host) | `SellerSpec? Get(string sellerId)`; `IReadOnlyList<SellerSpec> SellersAt(string settlementId, double now)`; `IReadOnlyList<string> Stock(SellerSpec s, string hostSettlementId)` |
| `SellerProfile.cs` | §6.3: the ring, distance, point allocation | `enum Discipline { Smith, Refining, Gathering, Alchemy, Enchanter, Engineer }`; `static int Distance(Discipline a, Discipline b)`; `static Profile Allocate(int points, Discipline main, IReadOnlyDictionary<Discipline, double> weight, Func<Discipline, int> available)` |
| `MerchantRotation.cs` | §6.4: the per-region timetable | `string? VisitorAt(string stallId, double now)`; `string? LocationOf(string merchantId, double now)`; `IReadOnlyList<string> VisitorsOf(string settlementId)` (the whole rotation) |
| `ShopLedger.cs` | Buyback lists per settlement (§5.2); sparse JSON | `IReadOnlyList<BuybackEntry> Buyback(string settlementId, double now)`; `ToJson()`; `FromJson(...)` |
| `Wallet.cs` | Coin | `long Marks`; `bool TrySpend(long)`; `void Add(long)` |
| `PriceRounding.cs` | §0.1 D | `long Up(double x)`; `long Down(double x)` |
| `TradeService.cs` | Quotes and atomic trades; sells at the area price | `Quote QuoteBuy(seller, itemId, qty)`; `Quote QuoteSell(settlementId, slot, qty)`; `TradeResult TryBuy / TrySell / TryRebuy(...)`; `event Action<TradeRecord> TradeCompleted` (a plain C# event: there is no event bus) |
| `../World/WorldClock.cs` | Play clock (§8.3) | `double TotalSeconds`; `double DayLength`; `int Day`; `double DayFraction`; `void Advance(double dt)` |

### 8.2 Shared rules extracted into Core

Game and simulation run the same code.

**`src/Game1.Core/World/ResourcePlacementRules.cs`**

Takes over the constants and decisions that are private in `scripts/ResourcePlacer.cs` today:

- lines 32-48 (constants);
- 137-151 (`BiomeProfile`, `TierRange`);
- 153-207 (`PlaceLand`);
- **213-241 (`PlaceDeposit`)**;
- 244-255 (`PickByRarity`).

```csharp
public static class ResourcePlacementRules {
  public const int ResourceCap = 1700, TypeWindowCap = 150, MaxDepositsPerChunk = 2;
  public const float DepositsPerDensity = 0.7f, MaxResourceSlope = 0.42f, TreeMaxHeight = 210f, OnRoadReject = 0.04f;
  public static (string Family, float Density) BiomeProfile(string chunkType);
  public static (int Min, int Max) TierRange(int danger);
  public static bool IsWaterPath(string chunkType);                       // lake/river/flooded
  public static float ExpectedDeposits(float density);                    // clamp(D*0.7, 0, 2)
  public static bool DepositSlotExists(int cx, int cy, int slot, long seed, float expected);
  public static (double X, double Z) DepositCentre(int cx, int cy, int slot, long seed, int chunkSize);
  public static ResourceNodeDefinition PickNode(IReadOnlyList<ResourceNodeDefinition> eligible, int cx, int cy, int slot, long seed);
  public static int NodeCount(string family, float density, int cx, int cy, int slot, long seed);
  public static IEnumerable<(double X, double Z)> DepositNodeCandidates(string family, double cx, double cz, int nodes,
                                                                         float reach, int chx, int chy, int slot, long seed);
  public static (float MinDist, float Edge) Spacing(string family);
}
```

- **Rounding must match exactly.** Godot's `Mathf.RoundToInt` rounds half to even (`Math.Round`
  default), and Core must use the same.
- **`ResourcePlacer` becomes a thin caller.**
- **Acceptance:** `DebugDryPlace` output is byte-identical before and after.

**`src/Game1.Core/Combat/EnemySpawnRules.cs`**

Takes over the body of `CombatWorld.StreamEnemies` (`scripts/CombatWorld.cs:867-909`).

```csharp
public readonly record struct EnemySpawn(EnemyDefinition Def, int TileX, int TileY, int ChunkX, int ChunkY);
public static class EnemySpawnRules {
  public static void SimulateWindow(WorldMap? map, BiomeGenerator biomeGen, EnemyDatabase db,
      int centreCX, int centreCY, int radius /*8*/, PythonRandom rng,
      (double X, double Y) safeOrigin /*(8,8)*/, double safeRadius /*26*/, int windowCap /*150*/,
      Func<int,int,bool>? insideSettlement, Action<EnemySpawn> emit);
}
```

**Parity rules.** Each must match the current code draw for draw:

1. Row-major order: `cy` outer, `cx` inner.
2. The count draw happens for **every** eligible chunk, even after the cap is reached.
3. A skipped spawn still consumes its three draws (species, x, y). That applies to safe-zone skips **and**
   settlement-mask skips, so the mask removes spawns without shifting later draws.
4. With no geography, the chunk-type string decides the tier (`CombatWorld.cs:883-889`).
5. An empty tier-2 pool falls back to tier 1 (`:890-891`).

**Callers:**

- `CombatWorld` passes its live `_spawnRng` and `emit = SpawnEnemy`;
- the simulation passes a seeded stream and a counter.

**Acceptance:** the boot window at (0,0) with seed 12345 spawns exactly the same list before and after.

### 8.3 Other changes

| File | Change |
|---|---|
| `src/Game1.Core/Data/Inventory.cs` | New methods, listed below the table. |
| `src/Game1.Core/Progression/CraftingSystem.cs` | `CraftResult` gains `int Score` (`round(performance × 100)`), next to the quality tier name (`:19-20`). |
| `scripts/CraftingScreen.cs` | `StampQuality` (`:591-604`) writes both `Bonuses["craft_quality"]` and `Bonuses["craft_quality_score"]`. |
| `scripts/SaveSystem.cs` | Details below the table. |
| `scripts/DayNightCycle.cs` | Stop advancing its own `_frac` (`:90-92`); each frame call `SetFraction(clock.DayFraction)`. |
| `scripts/CombatWorld.cs` | Call `EnemySpawnRules`; advance `WorldClock` in `_PhysicsProcess`; the keeper routing hook (§8.6). |
| `src/Game1.Core/Progression/QuestRuntime.cs` | Quest gold goes to the wallet instead of being a no-op (`:230-231`). |
| `src/Game1.Core/Data/SkillUnlockDatabase.cs` consumer | `UnlockCost.Gold` (parsed, never charged) is charged to the wallet. A new sink. |
| `scripts/economy/EconomyService.cs` (new) | Composition root; runs `DropSimulation` on a background thread after world generation, terrain init and databases |
| `scripts/economy/ShopScreen.cs` (new) | §7 |
| `scripts/InventoryPage.cs` | Marks in the header |

**New `Inventory` methods:**

- `bool CanAdd(string id, int qty, EquipmentItem? eq)`: a dry run of `AddItem`'s own stacking rules
  (same id, rarity and crafted stats; `MaxStack`), with no changes made;
- `bool TryAddAtomic(...)`: adds only if `CanAdd` holds, and never partially;
- `int RemoveFromSlot(int slot, int qty)`: removes up to `qty` and returns how many were removed; the
  slot is cleared at 0;
- `int RealCount(string id)`: counts real slot contents, ignoring the debug infinite-materials flag
  (`:153-154`).

**`SaveSystem` changes:**

- **The real seed.** It writes a hard-coded `"seed": 12345` (`:100`) that is never read. Write
  `WorldBootstrap.WorldSeed` instead. On load, if it differs from the running world's seed, drop the
  economy's world state (buyback lists) and log it.
- **Equipment** gains `qualityScore`, `qualityTier` and `enchantments`. Today they are lost on load
  (`:195-216`).
- **A new `economy` root key** (§8.5).

**`WorldClock` specification:**

- **Unit:** seconds of play.
- **Advances** in `CombatWorld._PhysicsProcess` by `delta`, while the scene tree is not paused. The pause
  menu stops it; the shop and other screens don't.
- **Day length:** 600 s, from config. That is today's `DayNightCycle` length.
- **Starts** at day fraction 0.35, where `DayNightCycle` starts today.
- **Saved** as `clockSeconds`.
- **Resets** on a new world (seed mismatch).
- **Used by:** rebuy timers, the day index, and NPC routines (settlements plan S3).

### 8.4 Config: `modular:Definitions.JSON/economy-config.json` (new system config, complete)

```json
{
  "version": 1,
  "currency": { "displayName": "Marks", "saveKey": "gold", "startingBalance": 100 },
  "value": {
    "raw": { "unit": 10,
             "tierMult": { "1": 1, "2": 2, "3": 4, "4": 8 },
             "rarity": { "common": 1.0, "uncommon": 1.4, "rare": 2.0, "epic": 3.0, "legendary": 5.0, "mythical": 5.0 } },
    "crafted": { "markupMode": "perStepSqrt",
                 "stepMarkup": { "1": 1.22, "2": 1.50, "3": 1.83, "4": 2.24 },
                 "stepRarity": { "common": 1.00, "uncommon": 1.12, "rare": 1.22, "epic": 1.32, "legendary": 1.41, "mythical": 1.41 },
                 "gatherOrCraft": "cheaper", "missingTier": 1, "missingRarity": "common" },
    "quality": { "bandSize": 5,
                 "bands": [0.50, 0.60, 0.70, 0.75, 0.85, 0.95, 1.00, 1.05, 1.15, 1.20,
                           1.25, 1.30, 1.40, 1.50, 1.60, 1.75, 1.95, 2.20, 2.55, 3.00],
                 "legacyTierScore": { "Normal": 12, "Fine": 37, "Superior": 62, "Masterwork": 82, "Legendary": 95 },
                 "nonCraftedScore": 30,
                 "npcStockScoreByLevel": { "1": 20, "2": 40, "3": 50, "4": 60 },
                 "npcStockDurability": 1.0 },
    "enchantment": { "valueFromRecipe": true, "rarity": "common" }
  },
  "address": {
    "levels": { "nation":   { "step": 0.05, "cap": 0.10 }, "region":   { "step": 0.15, "cap": 0.30 },
                "province": { "step": 0.08, "cap": 0.15 }, "district": { "step": 0.05, "cap": 0.10 } },
    "epsilonWorldFraction": 0.01, "absentTakesCap": true,
    "craftedDamping": 0.6, "clampInputsFirst": true,
    "reachByRank": { "village": ["nation", "region", "province", "district"], "town": ["nation", "region", "province"],
                     "city": ["nation", "region"], "capital": ["nation"] },
    "merchantPricedAt": "home"
  },
  "buyability": { "floor": 0.70, "ceiling": 1.50, "hideAboveCeiling": true, "hideBelowFloor": false,
                  "presenceMinUnits": 1.0, "presenceMinDensity": 0.002 },
  "trade": { "sellFactor": 0.90 },
  "rounding": { "oneDigit": "integer", "twoDigitEndings": [0, 2, 5, 8], "threeDigitStep": 5,
                "fourPlusDigits": "halfDigitsPlusOne", "buy": "up", "sell": "down" },
  "rebuy": { "freeSeconds": 600, "totalSeconds": 3600, "paidPriceRounding": "up" },
  "sellers": {
    "ring": ["smith", "refining", "gathering", "alchemy", "enchanter", "engineer"],
    "disciplineByStation": { "smithing": "smith", "refining": "refining", "alchemy": "alchemy",
                             "enchanting": "enchanter", "engineering": "engineer", "raw": "gathering" },
    "pointsByLevel": { "1": 6, "2": 10, "3": 14, "4": 20 },
    "mainShareMin": 0.5, "adjacency": "nonIncreasingFromMain",
    "areas": {
      "village": { "general": 1, "generalLevel": 1, "trade": 0, "tradeLevel": null, "stalls": 1, "merchantsHome": 1, "merchantLevel": 1 },
      "town":    { "general": 1, "generalLevel": 1, "trade": 1, "tradeLevel": 2,    "stalls": 1, "merchantsHome": 1, "merchantLevel": 2 },
      "city":    { "general": 1, "generalLevel": 2, "trade": 2, "tradeLevel": 3,    "stalls": 2, "merchantsHome": 2, "merchantLevel": 3 },
      "capital": { "general": 1, "generalLevel": 2, "trade": 3, "tradeLevel": 4,    "stalls": 3, "merchantsHome": 3, "merchantLevel": 4 }
    },
    "generalMain": "gathering", "tradeMainsExclude": ["gathering"],
    "stockPool": { "general": "district", "trade": "ownLevel", "merchant": "homeLevel" },
    "neverStock": ["station", "quest", "enchantment"],
    "merchants": { "rotation": "region", "slotDays": 2, "excludeHostPermanentStock": true },
    "areaSellPrice": "lowestOfferIncludingRotation",
    "relativePriceMarker": false,
    "infiniteStock": true, "infinitePurse": true, "dailySellCaps": false, "defaultSchedule": "always",
    "canTradeNpc": { "kind": "general", "level": 1, "reach": "district", "openVia": "dialogueTradeButton" }
  },
  "clock": { "dayLengthSeconds": 600, "startDayFraction": 0.35, "runsWhilePaused": false },
  "simulation": {
    "unit": "perVisit", "seed": 3779, "latticeStepChunks": 5,
    "resourceWindowRadius": 5, "enemyWindowRadius": 8,
    "resourceCapPerWindow": 1700, "resourceTypeCapPerWindow": 150, "enemyCapPerWindow": 150,
    "spawnSafeOrigin": [8, 8], "spawnSafeRadiusTiles": 26,
    "lootSamplesPerNode": 100000, "lootSamplesPerSpecies": 100000,
    "terrainCheck": true, "waterLevel": 0.2, "maxSlope": 0.42, "treeMaxHeight": 210,
    "fillFactor": { "tree": 1.0, "ore": 1.0, "stone": 1.0, "fishing": 1.0 },
    "cache": { "mode": "ifOverBudget", "budgetSeconds": 3 }
  },
  "sinks": { "skillUnlockGold": true, "repair": { "enabled": false, "rate": 0.2 } },
  "saturation": { "enabled": false, "floor": 0.80, "kappa": 0.5, "referenceUnits": 10, "recoveryPerDay": 0.7 }
}
```

- **`fillFactor` values** are placeholders until the Phase 1 calibration writes the fitted ones.
- **`halfDigitsPlusOne`** means `floor(digits/2) + 1`.

### 8.5 Save format

This is a new root key. Its version is 1, since it has never shipped.

```json
"economy": {
  "v": 1,
  "worldSeed": 12345,
  "clockSeconds": 184233.5,
  "wallet": 1240,
  "areas": {
    "S9f31c2": { "buyback": [
      { "itemId": "iron_shortsword", "qty": 1, "paid": 43, "soldAt": 184100.0,
        "item": { "rarity": "common", "craftedStats": null,
                  "equipment": { "durability": 88.0, "qualityScore": 52, "qualityTier": "Superior",
                                 "enchantments": [] } } } ] }
  }
}
```

**Equipment entries elsewhere in the save** gain the same fields: `qualityScore`, `qualityTier` and
`enchantments`.

**On load:**

- a mismatched `worldSeed` drops `areas`;
- expired buyback entries are dropped;
- unknown item ids are dropped and logged.

The wallet persists for now. It resets on a world rewrite once the profile/world save split exists.

### 8.6 Who owns what (this plan vs the settlements plan)

| Concern | Owner | Hand-off |
|---|---|---|
| `ResourcePlacementRules`, `EnemySpawnRules` extraction | **Economy P0** | Both take a nullable `insideSettlement` mask |
| The settlement mask (data and `IsInsideFootprint`) | **Settlements S1** | Passed to spawns, resources, scatter and `DropSimulation` |
| `WorldClock` | **Economy P0** | NPC routines read it in Settlements S3 |
| Settlement records, shop buildings, stalls, keeper slots | **Settlements S0 / S1** | `SellerDirectory` reads `SettlementRegistry` |
| Seller NPC records (keepers and merchants; §6.2) and `NameGenerator.NamePerson` | **Settlements S1** | Economy reads them for the shop header |
| Spawning keepers and setting `LiveNpc.NpcId`, `SettlementId`, `SellerId` | **Settlements S1** | Keepers are static placeholder NPCs until S3 adds routines. Stalls stay empty until P2. |
| Who stands at each stall (`MerchantRotation`) and what every seller stocks | **Economy P2** | Settlements spawns the current visitor at each stall |
| Routing: a click on a keeper opens `ShopScreen.Open(sellerId, settlementId)` | **Economy P2** | In `CombatWorld.TryClickAction` (`:1619-1630`) and `TalkToNearestNpc` (`:1024-1042`) |
| The "Trade" button in the `DialogueScreen` of canonical `canTrade` NPCs | **Economy P2** | – |

### 8.7 Boot and runtime flow

```
BOOT   worldgen (all chunks) -> terrain init -> databases -> SettlementRegistry (S0/S1)
       EconomyService, main thread:  config, ItemCatalog, ValueCalculator, SellerDirectory, MerchantRotation, ShopLedger/Wallet/Clock from save
       EconomyService, background:   DropSimulation (R1-R4, H1-H2) -> MaterialPools     (a shop opened early shows "Taking stock...")
PLAY   clock advances each physics frame (not while paused)
       click keeper -> ShopScreen.Open(sellerId, settlementId) -> stock + area prices on first open -> quotes -> atomic trade -> TradeCompleted
SAVE   economy root key; equipment quality fields
```

---

## 9. Performance budget

| Work | When | Cost |
|---|---|---|
| R1 replay | Boot, background | 262k chunks of hash math, plus `ChunkGenerator.Generate` on lake and river chunks |
| R2 terrain check | Boot, background | About 3 `NaturalHeight` samples per deposit (~10⁵ deposits); parallel |
| R3 caps | Boot, background | About 10,500 windows × 121 chunks of counting |
| H1 spawns | Boot, background | About 10,500 windows × 289 chunks (~10M draws) |
| R4 + H2 loot | Boot, background | 5.6M loot rolls |
| Pools | Boot, background | About 850 unit sums |

- **Target:** 3 s or less in the background.
- **If over budget:** cache the pools in `user://economy_pools_{seed}_{contentHash}.json`.
  - `contentHash` = SHA-256 of the sorted content-file paths, sizes and modification times, plus the
    config version.
  - The cache is **only a speed-up**. Pools are derived data, and nothing is saved as game state.
- **At runtime:** a price costs O(4 levels), a trade O(1) and a rotation lookup O(1). A settlement's area
  prices are computed once, on first open: n merchants × at most 20 items.

---

## 10. Content growth and world rewrites

- **Derived data is rebuilt for each world.** That covers value tables, pools and stock picks. New
  content is picked up on the next boot. There is no content-reload event in Godot today;
  `EconomyService.Rebuild()` is ready for one.
- **Adding content that changes the world** changes the replay, so prices move only where the land or
  its hostiles actually changed.
- **Stock picks stay put** (hashed keys).
- **A new seed** drops shop state, the clock, and later the wallet.
- **Content that never spawns is reported, not priced.** Examples: tier-3/4 enemies and fishing, new
  fishing ids, WES output folders the game doesn't read.

---

## 11. Tests and validation

### 11.1 Unit tests (`tests/Game1.Core.Tests/Economy*.cs`, xunit)

**Foundations:**

- `CanAdd` agrees with `AddItem` for every mixed-stack case;
- `TryAddAtomic` never adds partially;
- `RealCount` ignores the debug flag;
- the clock advances, pauses and serialises;
- the quality score survives craft → stamp → save → load;
- the legacy tier-name mapping works.

**Parity:**

- `ResourcePlacementRules` reproduces `DebugDryPlace` exactly;
- `EnemySpawnRules` reproduces the boot window draw for draw, including cap and mask skips.

**Simulation:**

- loot Monte Carlo is within 1% of chance × mean quantity, for every node and species;
- runs are reproducible;
- district pools add up to their province, and so on;
- window caps are honoured;
- presence rules hold;
- the orphan, blocked-recipe and undefined-id lists are correct.

**Value:**

- step tables, and the price table of §4.4;
- no item loses money from bought inputs at 1.00×;
- the largest single craft is at most 2.85 (2.84 today);
- gather-or-craft items take the cheaper value;
- the quality band index for score 100 is 19;
- enchantment and invented-item rules.

**Address:**

- equal densities give Δ = 0;
- absent at a level gives +cap;
- absent from a nation reaches the 1.50 ceiling;
- caps hold;
- crafted M is recursive, with inputs clamped first;
- the breakdown line matches M.

**Buyability:** above 1.50 is hidden but sellable; below 0.70 is buyable at 0.70; only the picked items
are listed.

**Sellers:**

- every profile gives the main at least half its points;
- every profile obeys the adjacency rule;
- the §6.3 example profiles come out exactly;
- mains are distinct within a settlement;
- the general store's main is Hunting/Gathering;
- every item's discipline matches its cheapest recipe's file, and raw items are Hunting/Gathering;
- a merchant's list never overlaps its host's permanent lists;
- a merchant is priced at its home's address.

**Rotation:**

- over 1,000 slots in every region of the seed-12345 world:
  - no merchant stands in its home;
  - no merchant stands at two stalls at once;
  - every stall has one visitor whenever n ≥ 2c;
- the lookup is a pure function of the clock.

**Rounding:**

- list price 88,912 gives buy 89,000 and sell 80,000;
- 2-digit amounts land on 0/2/5/8 endings (26.19 → 28 up, 23.57 → 22 down);
- 3-digit amounts land on multiples of 5 (835.7 → 840 up, 752.1 → 750 down);
- 99.1 rounds up to 100; 1-digit amounts are whole numbers;
- **property test:** rounded totals are never less than 10% apart, and sell is always strictly below buy,
  for every quantity from 1 to 999 and every list price from 1 to 10⁷.

**Rebuy:**

- at 9:59, undo refunds exactly;
- at 10:01, the locked list price applies, rounded up;
- at 60:01, the entry is gone;
- partial stacks are pro-rated;
- the exact item comes back;
- entries survive save and load.

**Trade:**

- **property test:** no trade-only sequence within one settlement ever profits, for any settlement, seller
  and item in the seed-12345 world, at any slot. That includes buying from a merchant and selling after it
  has left;
- the area price equals the minimum over the settlement's price and its rotation's offers;
- trades are atomic;
- the debug flag blocks selling;
- any quantity can be traded while limits are off.

### 11.2 Determinism snapshot

A golden file of the quotes, profiles and stock lists of 5 fixed sellers in seed 12345, including 2
merchants at fixed slots. It is regenerated only on purpose.

### 11.3 Calibration

Fit the fill factors from `DebugDryPlace` over at least 50 windows, and write them to config.

**Before trusting cavern pools, investigate `crystal_cavern`:** it placed 0.0 nodes per chunk in the
5-window sample (`worldgen_debug_report.txt:202`).

### 11.4 `ECONOMY_REPORT=1`

A dev report, in the style of `G1_STATS` and `G1_DEBUG`. It prints:

- pools per unit, split into resources and hostiles;
- per seller: its profile, its stock list, and what it hides (M above 1.50);
- one region's rotation over a day of slots;
- the distribution of M;
- the top 20 hauling routes;
- the value table for every item;
- orphans, blocked recipes and undefined ids;
- simulation timing.

This is where the steps, caps and fill factors get tuned.

---

## 12. Build order (both plans)

Settlement tasks are detailed in `SETTLEMENTS_PLAN.md` §10.

**Definition gates.** Both are now defined (2026-09-23). The guiding principle for both is readability
over realism.

| Design | Where it is | Needed by | Status |
|---|---|---|---|
| **Merchant model** | §6 | Settlements S1 and Economy P2 | Defined |
| **Road revamp** | Settlements plan §5 | Settlements S1 | Defined |

| # | Phase | Tasks | Exit criteria |
|---|---|---|---|
| 1 | **Economy P0: foundations** | 1. Atomic inventory. 2. `ItemCatalog`. 3. `WorldClock`, with `DayNightCycle` following it, and save. 4. Save fixes: real seed; equipment quality score, tier and enchantments. 5. `CraftResult.Score` and `StampQuality`. 6. Extract `ResourcePlacementRules`. 7. Extract `EnemySpawnRules`. | All existing tests green. `DebugDryPlace` and boot-window enemies identical before and after. Quality survives save and load. |
| 2 | **Settlements S0: placement** | Settlements plan §10 | Settlements plan §10 |
| 3 | **Economy P1: simulation and pricing** | 1. `EconomyConfig`. 2. `ValueCalculator`. 3. `DropSimulation`. 4. `LootProfile`. 5. `MaterialPools`. 6. `AddressPricing`. 7. `ECONOMY_REPORT`. 8. Fill-factor calibration. 9. Timing (and the cache if over budget). | Parity and Monte Carlo tests pass. Report reviewed. Steps, caps and fill factors tuned. Within budget. |
| 4 | **Settlements S1: layout and masks** | Settlements plan §10, including static placeholder keepers with seller ids, stalls, and seller NPC records | Settlements plan §10 |
| 5 | **Economy P2: sellers** | 1. `Wallet` and its save. 2. Quest gold. 3. Skill-unlock gold sink. 4. Disciplines in `ItemCatalog`. 5. `SellerProfile`. 6. `SellerDirectory` and stock picks. 7. `MerchantRotation`, with visitors spawned at stalls. 8. Area price. 9. `ShopLedger` (buyback per settlement). 10. `PriceRounding`. 11. `TradeService`. 12. `ShopScreen`, with the hexagon drawing. 13. Keeper routing and the canonical-NPC Trade button. 14. Determinism snapshot. | Buy, sell and rebuy work with every seller and the wandering trader. Merchants rotate. All §11.1 tests green. |
| 6 | **Settlements S2 + S3, alongside Economy P3** | S2 visuals; S3 NPC logic. Economy P3: repair sink at `canRepair` NPCs (`cost = (1 − durability) × value × 0.2`, rounded up); saturation behind a flag. | Settlements plan §10. Playtest pass. |
| 7 | **Economy P4: shared worlds** (needs multiplayer) | A player listing board at City and Capital markets, over the same price function; a listing fee; world-scoped wallet and transfer gate | Two clients trade through a market |

---

## 13. Decisions log

**All decided.** Nothing blocks Phase 0. Both definition gates (merchant model, road revamp) were closed
on 2026-09-23.

| Date | Decision |
|---|---|
| 09-18 | Profile permanent, worlds disposable; the economy is the endgame; soft specialization; deterministic and cheap, with no NPC economic agents |
| 09-22 | Stated prices, no talking merchants; Buy 100 / Sell 90; address pricing, additive per level; District is the smallest region |
| 09-22 | Material pools simulated from placement replay, hostile Monte Carlo and real loot rolls |
| 09-22 | Only scarcity hides an item; rebuy lasts one hour in total |
| 09-22 | 20 quality bands of 5 points; round prices (`floor(digits/2)+1`, buy up, sell down); geometric tier markup; raw rarity 1–5× separate from crafted |
| 09-23 | **Square-root markup at every crafting step**; infinite purses and stock with daily caps off, for now |
| 09-23 | Finalised with defaults: absence takes the level's full cap; crafted M recursive with inputs clamped first; quality score storage and legacy mapping; stock categories and pick rules; the wandering trader opens through a Trade button; Hamlets, Camps and peddlers deferred |
| 09-23 | **Rounding grids:** 2-digit amounts end in 0/2/5/8, 3-digit amounts in multiples of 5; buy rounds up, sell rounds down |
| 09-23 | **Merchant model:** every settlement has an economy area with a general store, trade shops and merchant stalls. A settlement prices at its rank's reach. A six-discipline hexagon (Smith – Refining – Hunting/Gathering – Alchemy – Enchanter – Engineer): points by level, at least 50% in the main, spreading only by adjacency. Merchants visit from other settlements in the region on a deterministic rotation, priced at home, and never stock what the host stocks. One area sell price per settlement closes same-place arbitrage. Seller names are narrative, from NPC records, never the trade. No relative-price marker. |

**Deferred** (not in any phase):

- per-recipe mastery;
- a focus budget;
- a drop box or delegate for selling while away;
- a commission board;
- visible caravans on the roads, and fairs;
- a mystery-lot sink;
- a hidden rare vendor;
- merchants from other regions (imports);
- reputation-priced access;
- a live depletion overlay;
- Hamlets and Camps;
- timed and seasonal vendors (the hook exists).

---

## Appendix A — Touchpoints

Verified on 2026-09-23 against the working tree.

| Area | File:line |
|---|---|
| Placement decisions | `scripts/ResourcePlacer.cs` 32-48, 104-122, 137-151, 153-207, **213-241 (`PlaceDeposit`)**, 244-255, 315-318; `DebugDryPlace` 345-360 |
| Node loot and respawn | `src/Game1.Core/World/NaturalResourceRuntime.cs` 159-166, 168-180; respawn times `Models.cs` 289-295 |
| Chance words | nodes `Models.cs` 256-261 ("high" = 0.8); enemies `Enemies.cs` 97-101 ("high" = 0.75) |
| Enemy spawn | `scripts/CombatWorld.cs` 267 (safe radius), 306 (`_spawnRng`), 867-909 (`StreamEnemies`); `EcosystemGenerator.cs` 37-40, 87 |
| Enemy loot | `src/Game1.Core/Combat/Enemies.cs` 85-92, 108-122, 160-168, 214-231; `tests/Game1.Core.Tests/EnemyTests.cs` 97-124 |
| Kill paths | No loot: `EnemyRuntime.cs` 749-751, `TagAttackOrchestrator.cs` 249. **Loot granted several times over** (copied Python bug): `TagAttackOrchestrator.cs` 333-336 |
| Fishing | `src/Game1.Core/World/ChunkGenerator.cs` 60-73, 370-400 |
| Terrain | `scripts/TerrainHeightField.cs` 46 (`WaterLevel`), 572 (`NaturalHeight`) |
| Window sizes | `scripts/WorldBootstrap.cs` 29 (`ChunkRadius` 8), 50 (`ResourceRadius` 5), 78 (`StreamThreshold` 5), 388-401 (`RecenterWorld`) |
| Address | `GeoModels.cs` 117-171; `WorldGeneratorPipeline.cs` 91-94; `conformance/goldens/db_parity/geography.json` |
| Crafting quality | **`src/Game1.Core/Progression/CraftingSystem.cs`** 19-20 (`CraftResult`), 49-80; `scripts/CraftingScreen.cs` 218 (quick craft = 0.0), 574, 591-604 (`StampQuality`); `RewardCalculator.cs` 43-51; `ItemTooltip.cs` 20-21 |
| Durability | `src/Game1.Core/Data/EquipmentItem.cs` 62-68 |
| Inventory | `src/Game1.Core/Data/Inventory.cs` 100-140, 150-159, 217-240 |
| Save | `scripts/SaveSystem.cs` 22-144 (`Save`; seed at 100), 149-276 (`Load`; equipment 195-216) |
| Clock | `scripts/DayNightCycle.cs` 15, 34, 38, 90-92 |
| Quest gold | `src/Game1.Core/Progression/QuestRuntime.cs` 184, 230-231 |
| Interaction | `scripts/CombatWorld.cs` 22-32 (`LiveNpc`), 1024-1042, 1563-1635 (NPC branch 1619-1630), 3086-3134 |
| Screens | `scripts/CraftingScreen.cs` 62-108, 435-449; `UiHub.cs` 7-11 |
| Trader | `modular:progression/npcs-3.JSON:146` |
| Recipe discipline | `src/Game1.Core/Data/RecipeDatabase.cs` 43 (`LoadFile(path, stationType)`), 91, 100 |
| NPC record shape | `modular:progression/npcs-3.JSON` (`npc_id`, `name`, `title`, `narrative`, `personality`, `locality`, `faction`, `services`, `metadata`) |
| Names | `src/Game1.Core/World/Geography/NameGenerator.cs` (place names only; no person names yet) |

## Appendix B — Changelog

| Version | Date | Change |
|---|---|---|
| v1 | 09-22 | Shops, statistical catchments |
| v2 | 09-22 | Address pricing, placement replay and Monte Carlo |
| v3 | 09-22 | Hostiles, new value formula, settlements plan split out |
| v4 | 09-22 | Markup once, quality bands, rounding |
| v5 | 09-22 | Square root per step proposed, purses scaled to item value |
| v6 | 09-23 | Square root confirmed, limits off, §0.1 reference |
| **FINAL** | 09-23 | Consistency review applied. Gaps filled: clock, mask, stocking, enchantments, invented items, quality legacy, ownership, full config and save. The absence rule. References re-verified. Rounding grids for 2- and 3-digit amounts. |
| **FINAL + sellers** | 09-23 | Merchant model defined (economy areas, hexagon, rotation, area price, narrative names). Road revamp defined (settlements plan §5). |
