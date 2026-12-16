# Economy & Specialization — Design Doc

**Status:** 2026-09-23 · **DESIGN v1.2, FINAL** · no code yet.

**This document** holds the *what* and *why*.

**Build plans (both FINAL):**

- `ECONOMY_IMPLEMENTATION_PLAN.md`: pricing, value, simulation, shops, and the build order for both
  plans (§12).
- `SETTLEMENTS_PLAN.md`: placement, layout, masks, visuals and NPCs.

**Every price multiplier** lives in one place: implementation plan §0.1. This doc doesn't repeat those
tables.

**One sentence:**
> Every shop has an address (Nation > Region > Province > District). Each level adds or subtracts a
> percentage based on how common an item is there, compared with the level above. "How common" comes
> from simulating what one visit to the area yields: resources harvested plus hostiles killed. The shop
> states a plain price: **buy 100, sell 90.**

**Design constraint:** compose systems that already exist. New mechanics are enhancements only (§12).

## Locked decisions

**Foundations**

1. **The profile is permanent; worlds are disposable.** Growth comes from new content, not power creep,
   and the economy is the endgame.
2. **Specialization is pulled, not forced.** Doing everything yourself stays possible. The market
   rewards skill: a crafted item's value rises exponentially with craft quality.
3. **Deterministic and cheap.** No simulated NPC traders.
4. **Scope by permanence.** Capabilities belong to the profile; coin and goods belong to the world.
5. **Currency.** One soft coin, displayed as "Marks" (a placeholder name); the internal key is `gold`.

**Pricing**

6. **Stated prices only.** No merchant dialogue, mood or haggling. Buy 100 / Sell 90.
7. **Address pricing.** Additive, stacking percentages, one per address level.
8. **Material pools come from simulation.**
   - Resources: this world's placement is replayed exactly, checked against the terrain and capped per
     window, and the real loot roll is Monte-Carlo'd.
   - Hostiles: the real spawn rule is Monte-Carlo'd over the window lattice, then the real enemy loot
     roll.
9. **The smallest pricing region is the District:** about 420 chunks, 625 per world.
10. **Only extreme scarcity hides an item** (M > 1.50). Abundant goods stay buyable, at the 0.70 floor.
11. **Crafted value** = input values × a step markup × a step rarity factor, at **every crafting step**.
    - The step factors are the square roots of the agreed totals: tier 1.5–5× (geometric) and crafted
      rarity 1–2×. So a typical two-step item lands on those totals, and no single step pays absurdly.
    - Raw materials use their own 1–5× rarity scale.
12. **Quality** multiplies equipment value, from 20 bands of 5 points: 0.50× at 0, 1.00× at 30, 1.75×
    at 75, 3.00× at 95–100.
13. **Round prices.**
    - 1-digit amounts are whole numbers.
    - 2-digit amounts end in 0, 2, 5 or 8 (… 12, 15, 18, 20 …).
    - 3-digit amounts are multiples of 5.
    - Longer amounts keep `floor(digits/2) + 1` significant digits (88,912 → 88,900).
    - Buy prices round up and sell prices round down, so the gap never drops below 10%.
    - On a single cheap item the gap can reach 33% (2 digits) or 17% (3 digits). Totals are rounded
      once, so bulk trades stay close to 10%.

**Shops**

14. **Shops are pure sinks,** with rebuy for one hour in total: a free undo for 10 minutes, then the list
    price locked at the sale, then gone.
15. **No shop limits for now.** Purses and stock quantities are infinite, and daily sell caps are off.
    Shops still differ in how many kinds of goods they carry.
16. **Shops are open at all hours** for now, with a hook for vendors by time of day or time of year.

**Settlements**

17. **Settlements follow the address:** a Capital per nation, a City per region, a Town per province and
    a Village per district, where the land allows.
    - A settlement's prices look as wide as its rank (Village: its district … Capital: its nation), and
      its economy area grows with rank (§6).
    - Large settlements are the priority.
    - Fortress is the Town variant for dangerous provinces.
    - Capitals and Cities may terrace onto two levels.
18. **Settlements hold their space.**
    - The layout owns collision and masks.
    - Visuals are placeholder, behind a plug-and-play renderer interface.
    - NPCs use placeholder bodies until spline bodies exist.
19. **Sellers.**
    - Each settlement's square is its economy area, holding:
      - a general store;
      - trade shops;
      - stalls for visiting merchants.
    - **Every seller stocks by a six-discipline hexagon:** Smith – Refining – Hunting/Gathering –
      Alchemy – Enchanter – Engineer. At least half its points go to one main discipline, and it spreads
      only to neighbours. So boundaries are soft, and bigger sellers stretch further.
    - **Merchants visit from other settlements in the region, priced at their home.** They never stock
      what the host sells.
    - **Every keeper in a settlement pays the same when you sell,** so there is no same-place arbitrage.
    - **Seller names are narrative,** from NPC records, and never the trade.
    - **No "cheap here / dear here" marker.**
20. **Roads are paths only.**
    - Four classes, by what they connect: Highway, Road, Lane, Path.
    - Every settlement has a road to its parent seat.
    - Signposts are the only wayfinding.
    - Roads have no effect on play.

---

## 1. Why an economy

Specialization needs three things:

- **buying beats making** outside your niche;
- **doing everything yourself costs something;**
- **an exchange with sinks.**

The friction comes from existing systems:

- **minigame skill,** which sets value exponentially through craft quality;
- **stats, stations and recipe access;**
- **geography:** what can drop where, from resources and from hostiles.

## 2. Starting point

**Missing entirely** (all built by the plans):

- economy code;
- a play clock;
- an item value;
- a kept quality score: the game discards the score and saves only the tier name, on equipment only.

**No event bus exists.** Trades use a plain C# event.

**Already live:**

- deterministic, hash-based resource placement;
- injectable resource and enemy loot rolls;
- a full address on every chunk (5 nations / 24 regions / 194 provinces / 625 districts);
- about 284 settlements from a danger-based generator. The settlements plan replaces this as a layer
  after world generation; the golden-pinned generator is untouched.

Enemy spawns can't be replayed, because they come from one shared random stream. That is why hostiles
get a real Monte Carlo.

## 3. Pricing

### 3.1 The shape

```
Price = Round( Value × clamp(M, 0.70, 1.50) × Side )
M     = 1 + Δ for each address level within the shop's reach
Δ     = clamp( −step × log2(density here ÷ density of the parent), ±cap )
```

- **The steps and caps weigh the big geographic identity most:** the Region level has the largest step
  and cap.
- **A material that is absent at a level** takes that level's full cap. So "absent from a whole nation"
  reaches the ceiling.
- **In advanced-tooltip mode** each price reads as one line of additions.

**Tables and rounding:** implementation plan §0.1 B–D.

### 3.2 What can be bought

| Case | Buy | Sell |
|---|---|---|
| In the shop's stock list and M ≤ 1.50 | Yes | Yes |
| M > 1.50 | **Not here** | Yes |
| M < 0.70 | Yes, at the 0.70 floor | Yes |

**Anything can be sold, anywhere,** because shops are sinks.

### 3.3 Why the District

- It is the finest level of the address, and has a name the player can learn.
- It gives a stable pool.
- Each district holds **at most** one Village seat, so it has at most one general store.
  - Districts whose land doesn't qualify have none.
  - Their prices still apply to any shop inside them.

### 3.4 The pool unit is one visit

Resources and hostiles add together because a recenter resets both: it re-rolls every enemy and
re-creates every resource node.

Only tier-1 and tier-2 enemies ever spawn, and they drop 9 materials. Hostile-heavy districts become
the cheap source of pelts, gels and carapaces.

### 3.5 What the simulation catches

- **Orphans:** materials no one can gather or hunt:
  - the T3/T4 fish scales;
  - `essence_blood`, `spectral_thread`, `golem_core`.
- **Recipes they block.** For example, `mithril_axe` needs `golem_core`.
- **Five enemy drops with no item definition.** They are excluded from trade.

## 4. Value

### 4.1 Raw and crafted

**Raw materials.** Anything gatherable or huntable, or with no recipe.

- Value = 10 × tier × rarity.
- If a raw material can also be crafted, it takes the cheaper value.

**Crafted items.** Input values × step markup × step rarity, at every step; then quality and durability
for equipment.

### 4.2 Why a square root at every step

Modelled over all 105 crafted items:

| Markup rule | Worst single craft | Items that lose money from bought inputs |
|---|---|---|
| Once, at the final step | 9× (T4 legendary refining) | 14 (refining took all the value) |
| Full markup every step | Compounds to 56× from raw | 0 |
| **Square root every step** | **2.84×** | **0** |

- **Every specialist in a chain profits.**
- **Median returns** from crafting with bought inputs are about **1.10× at T1 and 2.7× at T4.** That
  sits in the same range as hauling, whose best route pays up to +93%.

### 4.3 Example buy prices (at M = 1)

| Item | Quality 1.00× (band 30–34) | Masterwork 1.75× (band 75–79) |
|---|---|---|
| Iron shortsword (T1) | 35 | 60 |
| Steel longsword (T2) | 445 | 775 |
| Mithril pickaxe (T4) | 3,520 | 6,160 |

The tier-4 forge is about 38,500. Crafting stations are never NPC stock.

### 4.4 Skill pays

- **With bought inputs, crafting pays from about band 25–29 (0.95×) upward at T1,** and at nearly any
  quality at T4.
- **Crafting with gathered inputs always pays.**
- **NPC stock is made at quality scores 20 / 40 / 60 and never 75+,** so Masterwork and Legendary goods
  come only from players.

### 4.5 Volume

Shops have no purse or stock limits for now. Volume is bounded only by crafting time, travel and pack
space. Saturation, which is off, is the ready brake if that proves too generous.

## 5. Worlds

**Personal, Co-op and Global worlds** all use the same settlement shops.

**The Global world adds:**

- a player listing board at City and Capital markets (Phase 4);
- the risk of hauling goods between regions.

**A world rewrite resets all economy state:** shop buyback lists and the clock. Coin belongs to the world
(decision 4), so the wallet will reset too once the save separates the profile from the world; until
then it persists.

## 6. Settlements and shops

**Every settlement's square is its economy area.** Its prices look as wide as its rank:

| Rank | Prices look at | General store | Trade shops | Merchant stalls |
|---|---|---|---|---|
| Village | The district (all four levels) | 1 | – | 1 |
| Town / Fortress | The province | 1 | 1 | 1 |
| City (the marketplace) | The region | 1 | 2 | 2 |
| Capital (the grand market) | The nation | 1 | 3 (in the hall) | 3 |

**The hexagon.** Each seller has a level (1–4), and each level has a number of points (6 / 10 / 14 /
20), one per item it stocks. At least half the points go to one main discipline. The rest spread only
to neighbouring disciplines on the ring:

```
              Smith
           /         \
     Engineer         Refining
        |                 |
     Enchanter      Hunting/Gathering
           \         /
              Alchemy
```

- **The general store's main discipline is always Hunting/Gathering** (raw goods), with a little
  refining and alchemy.
- **Trade shops take the settlement's strongest crafting disciplines.**
- **Merchants take their home's.**
- **So boundaries are soft:** a small seller strays a little, and only big ones reach across.

**Merchants:**

- Every settlement is home to as many merchants as it has stalls.
- A deterministic rotation moves them between stalls in their region every 2 in-game days. They are
  never at home, and never in two places at once.
- A merchant is **priced at its home's address,** not where it stands.
- It **never stocks what the host's own shops stock,** so merchants carry speciality goods.

**One sell price per settlement.**

- Every keeper pays the same when you sell: 90% of the lowest price the item has there, counting every
  merchant who visits.
- So buying anything in a settlement and selling it back there always loses, even after the merchant
  leaves.
- Within a region, merchants already bring their goods, so hauling pays mainly between regions.

**Names come from the World System.** Sellers are NPCs with narrative names, titles and a line of
narrative, recorded in the NPC JSON shape. The names never say what they trade. Placeholders are
generated until the World System furnishes them.

The wandering trader near spawn is a small general store, opened with a Trade button in its dialogue.

**Settlements are rebuilt around this** (`SETTLEMENTS_PLAN.md`):

- walls, with gates where the roads arrive;
- squares, streets, and typed buildings whose doors face the street;
- Capitals, Cities and Towns that read as large: outer quarters, several squares, landmark towers,
  taller and denser buildings;
- placeholder visuals behind a plug-and-play renderer interface. Collision and masks come from the
  layout, so a future visual pack can't change gameplay;
- NPCs with homes, work spots and daily routines, on placeholder bodies;
- keepers at their counters, and visiting merchants at their stalls;
- roads in four classes by what they connect (Highway, Road, Lane, Path). Every settlement links to its
  parent seat, and signposts are the only wayfinding. Roads are paths only, with no effect on play.

**Nothing spawns inside settlements:** not enemies, not resources, not scatter.

**Hamlets, Camps and peddlers are deferred.**

## 7. Interaction

1. Click a keeper, or press F nearby. The keeper turns to face you.
2. The shop screen opens, with three tabs:
   - **Buy:** the seller's stock (buyable items only);
   - **Sell:** your pack, at the settlement's one sell price;
   - **Buyback:** timers such as `Undo 7:42` or `Rebuy 100 43:10`.

**The header** shows the seller's narrative name and title, "visiting from …" for a merchant, and a
small hexagon of its profile. No price is ever marked cheap or dear.

**The confirm button** shows the rounded total. It is disabled only by "Not enough Marks" or "No room in
pack", since shops have no limits for now.

**Rendered text is ASCII only.**

## 8. Currency, faucets and sinks

**Faucets:**

- selling to shops;
- quest gold, which is parsed today but never paid, and becomes live;
- a starting balance of 100.

**Sinks:**

- the 10% spread;
- the skill-unlock gold cost, which is parsed today but never charged, and becomes live;
- repair at repair-capable NPCs (Phase 3);
- the listing fee (Phase 4);
- world rewrites.

## 9. Prior art that still applies

| Game | What carries over |
|---|---|
| **Terraria** | Small, stacking geographic modifiers (the mechanism only) |
| **WoW and FFXIV** | A buyback tab |
| **Albion** | Location-bound markets |
| **OSRS and GW2** | A stated price and a one-click trade |
| **KCD and Skyrim** | A finite purse. Kept as a switch; off for now. |

**Excluded:** EVE-style depth, and talking merchants.

## 10. Risks

| Risk | Mitigation |
|---|---|
| The simulation drifting from the game | Spawn and placement rules are shared with the game, with parity tests |
| Simulation cost | Background thread; cached if over budget |
| Markups blowing up high tiers | The square-root step markup (decision 11) |
| T4 craft-to-sell returns with no shop limits | Bounded by crafting time and travel; the saturation switch is ready |
| `crystal_cavern` placing 0 nodes in the debug sample | Investigate before trusting cavern pools |
| Settlement rework cost | Phased S0–S3; visuals placeholder |

## 11. Phases

The implementation plan (§12) has the tasks and exit criteria.

1. **Economy P0:** foundations. Atomic inventory, clock, quality score, save fixes, and shared spawn and
   placement rules.
2. **Settlements S0:** placement by address.
3. **Economy P1:** simulation and pricing, with the report.
4. **Settlements S1:** layout, masks, road classes, static keepers and seller NPC records.
5. **Economy P2:** wallet, sellers (hexagon, merchant rotation, area sell price) and rebuy.
6. **Settlements S2 and S3:** visuals and people, alongside **Economy P3** (repair, saturation switch).
7. **Economy P4:** the shared-world listing board.

## 12. Enhancements (not core)

- per-recipe mastery;
- a focus budget;
- a drop box or hired delegate for selling while away;
- a commission board;
- visible caravans on the roads, and fairs;
- a mystery-lot sink;
- a hidden rare vendor;
- merchants from other regions (imports);
- reputation-priced access;
- a live depletion overlay;
- timed and seasonal vendors;
- Hamlets and Camps;
- a combat fix so that damage-over-time and chain kills grant loot, and area kills grant it once.

## 13. Decisions

**All settled.** Nothing blocks Phase 0.

- **The merchant model** (implementation plan §6) and **the road revamp** (settlements plan §5) were
  defined on 2026-09-23. Both follow readability over realism: representative is enough.
- **The dated log** is in implementation plan §13 and settlements plan §11.

| Version | Date | Change |
|---|---|---|
| v1.0 | 09-23 | Consolidated |
| **v1.1 FINAL** | 09-23 | Decisions renumbered in order. Tables moved to plan §0.1. The reach-by-shop-type table. Numbers updated to the final 2-decimal tables. Stale purse, "once" and sink references fixed. Settlement defaults resolved. Rounding grids for 2- and 3-digit amounts. |
| **v1.2** | 09-23 | Decisions 19 (sellers: economy areas, hexagon, visiting merchants priced at home, one sell price per settlement, narrative names, no price marker) and 20 (roads as four classes of path). |
