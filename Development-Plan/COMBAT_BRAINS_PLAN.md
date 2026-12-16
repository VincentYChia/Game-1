# Combat Brains: Design and Implementation Plan

**Status:** v5.1, 2026-10-06. **HOLD:** no code until the user starts the first iteration. The user is reworking the
3D world and the combat engine first. **N1–N9 are answered** (§13); the inputs and the facing rule changed as a
result.

**What changed from v4:** the user's round-1 answers on the alignment page
(https://claude.ai/artifact/PzFHkgEMWQ5UwZGtC6dHQc). Change ids A1–A21 are cited inline. Questions N1–N9 are open
(§13).

**Home:** `Game-1/combat-foundry/`, the training host, tools and data. The brain module is written to be promoted
into `Game1.Core/Combat/Brain/` (§3).

**Compute:** the user's own laptop or desktop only. **Crux is not allowed** (A3).

---

## 1. Goals and non-goals

**Goals:**
1. **Hostiles fight in a way that is alive, adaptive and purposeful.** They don't pile on, don't run boss scripts,
   and adapt to what they can see: headcounts, health quartiles, who is in the fight.
2. **Behaviour is governed by a small set of readable combat parameters** (§5), the same for hostiles, players and
   NPC fighters. Intelligence is the same everywhere: no tier is smarter than another.
3. **Every brain's goal is to win, as convincingly as possible within the rules** (fast, with few losses, under the
   action cap). There is no success bar; a search stops after a fixed number of iterations (A2).
4. **Recreation means determinism** (A1). Any fight can be reproduced exactly from its **fight key**, and re-running
   it checks itself by hashing the event log. Recording a fight is just re-running its key.
5. **Generalisation.** The learned parameters carry across world seeds and terrain, to hostiles that have been
   renamed or newly invented, and to body frames added later. A light-ML model that predicts parameters from a
   description comes after the parameters themselves (§9).
6. **Built for the game.** Every piece runs identically in the game and in the trainer: one brain, two hosts.

**Non-goals for this version, with the user's marks:**
- engage, disengage, patrol, spotting and fleeing (the user owns these);
- learned movesets;
- memory within a fight, dodge or invulnerability frames, friendly fire, revive (not needed);
- species personality, the `packCoordination` flag, high-ground tactics, readable posture (later).

---

## 2. Outputs

| # | Output | Purpose |
|---|---|---|
| **A** | `hostile_patterns.jsonl` | Per hostile: description (descriptive info, never ids, §9), pattern (91 numbers), sensitivity per number, seed agreement, scores against the legacy AI and the neutral pattern, and the fight keys of its evaluation set |
| **B** | `player_patterns.jsonl` | The same per player build × tier × rules profile (boosted / normal) |
| **K** | `fight_keys/` | Every evaluation fight's key plus its event-log hash; `foundry replay <key>` reproduces and verifies it |
| **S** | `combat-pattern-schema.json` | Parameter names, bounds, neutral values, inputs and schema version. **Game configuration.** |
| **C** | `hostile-brain-model.json` and `player-brain-model.json`, plus `brain_validation.md` | The later light-ML step (§9): two files (D4). **Game configuration.** |
| **R** | Reports | Per hostile and per run: the pattern as sentences, sensitivity, scores by scenario, behaviour measures |

**A fight key** holds:
- the snapshot hash;
- the schema version;
- the scenario spec: world seed, arena location, start-distance band, the fighters and their kits, the seed;
- each fighter's pattern hash and personal-nudge seed.

The same key replays in the trainer, and in ProvingGround once the brain is in the game (A1).

---

## 3. Architecture: one brain, two hosts

```
                        Game1.Core/Combat/Brain/   (Godot-free, deterministic)
   ┌───────────────────────────────────────────────────────────────────────────────┐
   │ PatternSchema  CombatPattern  Situation  CombatBrain  CrowdAllocator  ActionLedger │
   │ FeatureEncoder PatternModel   CombatView (read-only)  →  Intent                 │
   └───────────────────────────────────────────────────────────────────────────────┘
          ▲ CombatView                                   │ Intent
          │                                              ▼
   ┌──────────────────────────────┐          ┌──────────────────────────────┐
   │ GAME host: CombatWorld        │          │ TRAINING host: FightLoop      │
   └──────────────────────────────┘          └──────────────────────────────┘
```

**Separation of roles:**
- The brain reads a `CombatView` and returns an `Intent`: a target, a movement input, a facing change, and
  optionally an action.
- The host applies the Intent with the game's own code.
- In the game, the brain decides only while a hostile is in Chase or Attack; everything else stays with the
  existing state machine.

**Movement (N1, decided):** every brain-driven fighter moves with the **Core mover** in both hosts. That covers
hostiles (who already move with Core code in the game), player agents and NPC companions.
- It is not physics-based; it mimics the game's movement.
- The game and the trainer then give identical results for the same fight key.
- Only the human player keeps Godot physics.

**Seams: the only edits to existing code,** each scheduled with the owner of the file:

| Seam | Change |
|---|---|
| **S1** | `EnemyRuntime`: a public `TickTimers(dt)`, plus an `IEnemyDecider` consulted in Chase and Attack |
| **S2** | `CombatWorld`: one brain per enemy; build the view; apply the intent; a toggle between brain and legacy AI; an intent overlay |
| **S3** | Status effects applied on hit |
| **S4** | Enemy abilities fire, from Core |
| **S5** | Player facing and attack phase exposed |
| **S6** | Turrets as a Core entity, placed by a player action |

**Build-time review (A20):** before any code, re-survey the combat engine the user is reworking. The trainer
inherits whatever it does at that point: swing following the turn, abilities, status on hit, weapon timings,
attacks against terrain. Any seam still missing is fixed in the game first (D1).

**Build-time reminder for the user:** the user will add a **non-trivial out-of-combat regeneration** factor, so that
pulling back pays off. If it isn't in the game when coding starts, **remind the user.**
- It has to work **per fighter** while the fight goes on, e.g. not hit and not attacking for N seconds.
- A fight never leaves combat as a whole, so a fight-wide "out of combat" state would never trigger.

The foundry never edits `Game-1-Godot/` or `Game-1-modular/`. It builds from a frozen snapshot (§11), and brain code
is promoted into Core in one reviewed step (P6).

---

## 4. The spline system (mandatory)

- **The gate.** Every hostile goes through `BodyResolver.Resolve`. A generated hostile that comes out as MISS is
  re-rolled; a shipped one that does fails the run.
- **`FrameDescriptor`** (plain data, built by the glue in the game and by the linked resolver in the foundry):
  plan, stance, gait, bone-role counts, sockets, add-on parts, unit, apex, per-socket reach.
- **Move anatomy:** rig style, socket and force band. `heft` reads the force band.
- **What it doesn't change:** hit maths, the hurtbox and engagement distance all stay the game's.

---

## 5. The combat parameters (schema v1)

### 5.1 Inputs (6) and parameters (13)

**Formula:** `p = clamp( base_p + Σ_i shift_p,i · (input_i − 0.5), lo_p, hi_p )`. That makes 13 × (1 + 6) =
**91 numbers per pattern**. After the first iteration, shifts that never matter are pruned using the sensitivity
numbers.

**The six inputs** (0–1). Only what a fighter can actually observe moment to moment: no strength estimates and no
"is ranged" labels (N6). Never lists of known hostiles.

| Input | Meaning |
|---|---|
| `selfHp` | own HP quartile ÷ 3 |
| `targetHp` | the target's HP quartile ÷ 3 |
| `allies` | allies alive, min(n, 3) ÷ 3 |
| `opponents` | opponents alive, (min(n, 4) − 1) ÷ 3 |
| `alliesHp` | **absolute** ally health: the total current HP of my living allies, in units of my own max HP, capped at 3, ÷ 3 (*reading to confirm*) |
| `alliesInMelee` | allies **actively in melee** right now: those within melee distance of an opponent, min(n, 3) ÷ 3. It is dynamic: it falls when allies pull back to heal or recover cooldowns, and it never counts ranged fighters, without labelling anyone. |

`selfRank`, `alliesRanged` and `opponentsRanged` from v5 are **dropped**: a fighter wouldn't know an ally's strength
or whether it is ranged.

**The thirteen parameters** (`reach` = the reach of the action the brain intends to use next):

| # | Group | Parameter | Bounds | Definition |
|---|---|---|---|---|
| 1 | WHO | `focusWeak` | −2…2 | Target score += `focusWeak·(1 − hpFrac)` |
| 2 | WHO | `focusThreat` | −2…2 | Score += `focusThreat·threat`, where threat = the opponent's share of damage dealt to my group in the last 5 s |
| 3 | WHO | `focusSupport` | −2…2 | Score += `focusSupport·isSupport`. Support = a turret, or a fighter with ranged or area actions. |
| 4 | WHO | `crowdCap` | 1…4 | Group allocation, §5.2 |
| 5 | WHERE | `range` | 0.3…2.0 | Standoff radius = `range·reach` while not committing |
| 6 | WHERE | `flank` | 0…1 | Bearing from the target = its facing ± 180°·flank, on the side nearer to me |
| 7 | WHERE | `spread` | 0…3 tiles | Repulsion radius from allies |
| 8 | WHEN | `patience` | 0…1 | Opening required to commit |
| 9 | WHEN | `maxWait` | 0.5…6 s | The required opening falls linearly to 0 over this long since my last attack |
| 10 | WHAT | `heft` | −1…1 | Action value × `1 + heft·(band01 − 0.5)` |
| 11 | WHAT | `areaMin` | 1…4 | An area action needs ≥ `areaMin` opponents in its footprint. A gap-closer is used only beyond normal reach. |
| 12 | WHAT | `guardHp` | 0…1 | Defensive and self-buff actions only below this HP |
| 13 | WHAT | `deployForward` | 0…1 | Placement of deployables such as turrets, along the line from just behind me (0) to the target (1). Deploy is valued like any other action (A14). |

### 5.2 crowdCap: the group allocation (A15, the user's rule)

1. Each decision tick, gather the fighters whose WHO choice is the same target.
2. Sort them by `crowdCap`, highest first. Ties go by patience: **the less patient joins first** (N3, decided).
3. Walk the list, admitting each fighter while the number already on the target is below its own cap.
4. Stop at the first fighter that wouldn't accept that many.
5. Admitted fighters may commit. The rest hold at their `range` standoff, or re-pick from their remaining targets.

The same rule applies to player agents and NPC companions.

### 5.3 The fixed executor (designer constants, never learned)

- **The opening:**
  - 1.0 while the target recovers or casts;
  - otherwise the angle from its facing to me ÷ 180;
  - 0.7 when an ally's strike on the same target lands within ±0.3 s.
  - **Commit** when `opening ≥ patience·max(0, 1 − waited/maxWait)`, the action is ready and in reach, and the
    crowd allocation admits me.
- **Target switching:** a new target must beat the current score by 0.5. The distance weight is fixed at 1.
- **Movement:** the goal is a point on the `range·reach` circle at the `flank` bearing, pushed off allies by
  `spread`. When committing, it moves to reach. Steering is 8-way input or stop.
- **The action ledger:** a movement-input change counts as 1 action, and so does starting an attack, skill, ability
  or deploy. At most 10 per second and 150 per rolling 30 s; an action over the cap is dropped.
- **Facing for player agents** (A16, N2, decided):
  - A **turn** is a run of facing change in one direction with no pause longer than **0.1 s**.
  - Within a turn, each action buys **15°**, followed by **45° free**, so it repeats every 60°.
  - Reversing direction, or pausing longer than 0.1 s, ends the turn; the next facing change starts a new one, and
    every such change is still counted.
  - **The effect:** a smooth 180° turn costs 3 actions, where stuttering through it costs 12. Smooth turning tops
    out at about 600°/s and runs about 300°/s sustained under the 150-per-30 s budget.
- **Rates:** the brain runs every 6th tick of the 60 Hz loop.
- **Personal nudge:** ±5% of each parameter's range, seeded per individual.

**References:**
- **The legacy AI** is today's game behaviour, and the comparison in every score.
- **The neutral pattern** is the search's starting point.
- **Schema versioning:** any change to the parameters, inputs, bounds or executor rules bumps the version, and label
  sets never mix versions.

---

## 6. The fight (training host)

- **`FightLoop`** follows the game's combat-loop order at 60 Hz. Fighters move with the Core mover (N1).
- **Arenas from the real 3D world (A4):** generated worlds across many seeds; each arena is cut at a sampled
  location, with its height, slopes, water, cliffs, deposits, trees, buildings and roads.
  - One world per worker process, many arenas per world.
  - Attacks interact with terrain exactly as the game does (A6). Any gap goes to the game, never a trainer-only
    patch.
- **Start distance (A5, N5):**
  - close 4–8 tiles, mid 8–16, long 16–28, a third each;
  - the arena fits at least twice the start distance.
- **Players (A7–A10):**
  - **count mix** (N4): 1 player 55%, 2 players 25%, 3 players 12%, 4 players 8%;
  - **every player is its own fighter** with its own brain instance;
  - **kits:** a fixed weapon, gear and **10 skills** per build. The hotbar holds 5, but a real player swaps, so all
    10 are usable directly (N7). Gear is varied within the tier.
  - **turrets come only from engineer kits,** deployed during the fight;
  - **rules profiles:** boosted (half cooldowns, half mana) and normal, both trained.
- **Hostiles (A11):** packs of 1–5, mixed species included; each hostile runs its own brain. Allies of the hostile
  being searched use their latest patterns.
- **Matchups (A17):** about a third favour the player, a third are even, and a third favour the hostiles, judged
  by an up-front strength estimate (group HP × damage per second) and checked against baseline fights.
- **Start and end:** the fight starts already engaged and ends when one group is dead, or after 120 s. Nobody
  flees; kiting is allowed.
- **Reward (A18):** the group's score, shared by every member. Nobody gets credit for surviving alone.
  - Win: `2 + (1 − t/120) − L`.
  - Loss or time cap: `D − L`.
  - `L`: dead hostiles weighted by their share of the group's strength; a dead player counts 1; a destroyed turret ¼.
  - `D`: the share of the other group's HP removed (turrets ¼).
- **Measures** (logged, never rewarded):
  - win, time, losses, damage;
  - actions: total, peak and dropped;
  - hits thrown and landed;
  - the pile-on index;
  - the intent mix;
  - turret uptime.
- **Determinism:** one `PythonRandom` per fight, seeded from the key. Identical results for any thread count. Fight
  keys plus event-log hashes (output K).
- **Parity:** a scripted scenario run in both hosts must produce the same event-log hash.

---

## 7. Search and labels

- **CMA-ES** over the 91 numbers scaled to 0–1 (the diagonal variant if the full one is slow), population about 20.
  - It starts from the neutral pattern, and later from the model's prediction.
  - **It stops after a fixed number of generations,** set per run (A2).
- **The fight set:** 32 fights per evaluation, common random numbers, built as a pairwise-covering design over:
  - player count (with the A7 mix);
  - player builds and kits;
  - pack composition (size, mixed or same species);
  - start-distance band;
  - matchup third;
  - world seed and arena;
  - rules profile.
- **Labels:**
  - **Robust centre:** the top 20 are re-scored on 128 fresh fights; the centre is the mean of those within one
    standard error of the best.
  - **Sensitivity:** each number moved ±0.1, scored on 64 fights.
  - **Seed agreement:** two seeds for the shipped hostiles and for spot checks.
- **Final scores:** the centre, the best, the legacy AI and the neutral pattern, each on 256 held-out fights, broken
  down by scenario. Every one of those fights keeps its key and hash.
- **Co-adaptation:** rounds alternate between hostiles and players. Mixed-pack allies use the previous round's
  patterns.

---

## 8. The representative sample

- **Hostiles:** the 16 shipped, plus 128 generated (the iteration set), then 512 (the model set). 20% of the
  generated hostiles are held out.
  - Stratified over tier × the 8 plans, with categories, behaviours and ability counts rotated.
  - Stats from a Latin hypercube within the World System's per-tier bands.
  - Names come from the body lexicon. The `abilities` block is included. The spline gate applies.
- **Player builds:** 5 anchor personas (melee, ranged, caster, tank, engineer), plus random builds, across 4 tiers
  and 2 rules profiles. Gear is varied, never homogeneous.
- **Cost:** this is set by the generation budget per run. It will be re-measured once the 3D-world fight loop
  exists, because the 91 numbers and 3D arenas make each search heavier than v4's estimate.

---

## 9. Generalising the parameters (later, light ML)

- **Inputs:** the hostile's descriptive information, never its identity (A12, as clarified in N8):
  - stats scaled by the tier's band;
  - move anatomy (reach, arc, shape, timings, force band, style, socket);
  - abilities described by their parts;
  - the `FrameDescriptor`;
  - speed and hurtbox;
  - **category, behaviour and tags.**

  **No ids or names, and no checklists of specific hostiles.** The point is generalisation: a newly added wolf has
  the same kind of information as the existing wolves, so it fights like a wolf.
- **Candidates:** a nearest-neighbour blend, ridge regression and a small MLP, all sensitivity-weighted. Two model
  files, hostile and player; the player model takes the rules profile as an input.
- **Choosing:** by closed-loop fights on held-out hostiles. The recovery numbers are reported as diagnostics, not as
  a gate.
- **Iterative pass:** re-search each hostile from the model's guess and keep the better result.
- **Runtime:** evaluated once per spawn; outputs clamped; out-of-range inputs logged once.

---

## 10. The iteration workflow

| Level | What | Time |
|---|---|---|
| **1. Scenes** | Scripted unit scenes, one per parameter. Raising it must move its behaviour the right way; the crowd allocation's worked example is one of them. | seconds |
| **2. One hostile** | Search plus report | minutes |
| **3. Shipped 16** | Search plus reports | about an hour or two |
| **4. Sample** | The iteration set or the model set | overnight or a weekend |

After P6, ProvingGround gets the brain / legacy toggle, an intent overlay, and **`replay <key>`** to watch any
evaluated fight.

---

## 11. Build and repository hygiene

- **Layout:** `combat-foundry/{tools, src/Foundry, src/Brain, tests, reports, results}`.
  - `src/Brain` is Core-ready: namespace `Game1.Core.Combat.Brain`, no foundry dependencies.
  - `results/` and `snapshot/` are gitignored.
- **Snapshot:** taken from the live working tree. It holds:
  - the Core sources, excluding `bin/` and `obj/`;
  - the engine-free spline and rig file list from `Game1.Visual.Tests.csproj`;
  - **the terrain and world-generation code needed to build arenas** (it must be engine-free, or linkable the way
    the body files are; checked at build time);
  - the content JSON;
  - a SHA-256 manifest.
- **Build:** `--artifacts-path combat-foundry/artifacts`. Nothing is written under `Game-1-Godot/`. Read-only git uses
  `--no-optional-locks`.
- **Tests:**
  - determinism, independent of thread count;
  - fight-key replay;
  - the spline gate;
  - parity;
  - the action ledger, including the facing rule;
  - the crowd allocation (the worked example);
  - one scene per parameter;
  - the schema round-trip;
  - model clamping.

---

## 12. Phases

| Phase | Delivers | Done when |
|---|---|---|
| **P0 Foundations** | Build-time review (A20); snapshot; content boot; spline gate; `FrameDescriptor`; 3D-world arena sampler; determinism and fight keys | All 16 shipped hostiles resolve to spline bodies; arenas come from real worlds; any key replays bit-identically |
| **P1 Fight loop** | `FightLoop` with the Core mover, kits, deploys, group reward, measures; benchmark | Parity hash matches on the scripted scenario; legacy AI fights end to end |
| **P2 Brain** | Schema; executor; crowd allocator; ledger; unit scenes | Every scene passes |
| **P3 Search** | CMA-ES, fight sets, labels, reports on the shipped 16 | Labels and reports written; seeds agree on high-sensitivity numbers |
| **P4 Sample** | Generators, mixed packs, the iteration set, then the model set | Coverage met; labels for every hostile and build |
| **P5 Generalise** (later) | kNN, ridge and MLP; two model files; validation | Model chosen by closed-loop fights |
| **P6 In game** | Promote `src/Brain`; land the seams; toggle, overlay and replay in ProvingGround | Brain-driven fights in game; any fight key replays |

---

## 13. Decisions (all closed, 2026-10-06)

| # | Decision |
|---|---|
| **N1** | The Core mover for every brain-driven fighter in both hosts. Not physics-based; it mimics the game. |
| **N2** | Facing: 15° charged, then 45° free while the turn continues (no pause over 0.1 s); every change is still counted (§5.3) |
| **N3** | crowdCap ties: the less patient joins first |
| **N4** | Player count: 55 / 25 / 12 / 8 |
| **N5** | Start distance: 4–8 / 8–16 / 16–28 tiles, a third each |
| **N6** | Inputs: `alliesHp` (absolute) and `alliesInMelee` replace selfRank / alliesRanged / opponentsRanged. The out-of-combat regeneration is the user's (see the §3 reminder). |
| **N7** | 10 skills per kit |
| **N8** | Category, behaviour and tags stay as inputs; ids and names never. A new wolf fights like a wolf. |
| **N9** | `deployForward`, for now |
| **D1–D4** | Fix the game first; no success bar, stop by iterations; train the normal rules seriously; two model files |

**One reading still to confirm:** `alliesHp` is the allies' total current HP measured in my own max HP. The
alternative is their average health fraction.
