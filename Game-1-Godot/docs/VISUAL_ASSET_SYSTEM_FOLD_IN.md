# Folding the Existing Work into the Visual Asset System

**Status:** plan, revision 2 (2026-10-18). It is the companion of `VISUAL_ASSET_SYSTEM.md` (the architecture, abbreviated **VAS**). VAS says what the system is. This document says how the work already built becomes that system, and re-plans what remains. Where the two disagree, VAS wins and this plan is amended. Revision 2 folds in three adversarial reviews of revision 1; VAS Appendix C records every finding and its disposition. The main changes are the L1 body-part families, the creature template engine, a corrected task order, the machinery and in-flight requests the first plan missed, and an honest estimate.

**What it replaces:**
- every row of `PEOPLE_AND_GEAR_BUILD_SPEC.md` (**PGS**) §14.1 that has not run;
- the matching lines of `SP/w18/REVISION4_NOTES.md` §2.

§5.1 maps each replaced row to its new home. The rows already run stay as history, and their records are unchanged: F0 to JF, FW1 to FW4, AR0 to SC-AR1b, WE0 to WEfix1, LC1 to LC10, and JC1 to JC4.

**Conventions:**
- `G/`, `M/`, *(sandbox)* and the citation rule are those of VAS.
- `SP/` is this session's scratchpad, `C:/Users/vipVi/AppData/Local/Temp/claude/c--Users-vipVi-PycharmProjects-Game-1/40a0bcb1-c8d2-4aeb-bd37-09858d0006bf/scratchpad/`. Sandboxes are `SP/w19/sb/<name>/`.
- Task IDs:
  - Work in flight keeps its existing ID, and so do the slots its requests go to: `ARfix2`, `FW6` (the next Foundation joint window) and `WEdata2` (the next weapons data slot). `AR2-home` is the merge of the armor step-2 sandboxes into `a`.
  - New tasks are `VS<n>`, one sequence across the plan, with a letter where one step has several tasks (`VS3c`, `VS4b`). `VS0` is the machinery. `JH` is the early merge home. `VT<n>` are system tuning loops. `VS11` is the switch flip.
  - No new ID collides with an ID in PGS, `CREATURE_BODIES_BUILD_SPEC.md` (**CBS**), `MODULAR_VISUAL_THEORY.md` (**MVT**) or VAS.
- **Hours:**
  - Hours are agent-hours. Each includes the task's own checks and, for system code, its independent review.
  - They come from the observed pace (PGS §14.1.12.1): a task takes 40-90 min, a tuning task 2-3.5 h, a gate 1-2 h, a review 20-30 min.
  - Rework is counted on every task, at the observed base rate of one loop per three tasks at 0.75 h. Cold builds (0.15 h per clone) and captures (about 0.4 h each) are counted too, as PGS §14.1.12.1 prices them.
  - Every estimate is split three ways:
    - **S**, system work: code, schemas, generic checks;
    - **C**, content: data rows authored in batches through the system;
    - **I**, integration: merges, gates, cut-overs and the remaining W4-W6 rows.
- Verdicts on built work:
  - **KEEP**: unchanged; it already fits.
  - **KEEP+**: kept and extended (a new caller, a new field).
  - **CONVERT**: its purpose is kept, but its numbers move to relative form or its mechanism moves into the stack.
  - **RETIRE**: removed. The table says what replaces it.

---

## 0. The plan on one page

1. **Nothing good is thrown away.** Most of what is built is kept as it is:
   - the substrate and the mesher;
   - the Foundation's detail library, tier law and finish rows;
   - the armor strata and builders, and the held builder;
   - the levels of detail;
   - the rules FW1 to FW4 made;
   - the energy membrane and the angel unfurl;
   - the creature rig and pose.

   What changes is where the numbers live, how they combine, and that every part's shape, bodies included, comes from an L1 design family.
2. **Finish the step in flight (phase 0).**
   - The in-flight work completes: AR2a-fix, AR2b, FW5, ARfix2 (now with request AR/3) and WE2a.
   - The armor step-2 sandboxes merge into `a` before ARfix2 (AR2-home).
   - A new Foundation window, FW6, makes the INK table hold a heavy T4 figure.
   - A weapons data slot, WEdata2, lands the two open data requests before SC-WE2a.
   - The heavy slice runs as one content batch (AR3, now with request AR/data-1). Then AR4h, the slice captures and JC4's interrupted re-check.
   - WE2b splits: its code half becomes VS3w, its data half VS6h. WEdata1's rows go to VS6h.
3. **Build the machinery and the modifier stack (VS0, VS1),** in parallel with phase 0. VS1 is in `Game1.Core` and adds new files only.
4. **Bring the tracks home early (JH).** Sandboxes `a`, `b` and `c` merge into the real tree behind the existing strangler switches, which stay at `Legacy`. Every domain is then wired in one tree.
5. **Wire the stack into each domain (VS2-VS4)** in four steps:
   1. wire it in, inert and byte-identical;
   2. move each existing mechanism into rows that carry today's numbers, proven by the equivalence harness;
   3. make the changes that alter looks, behind a switch;
   4. flip the switch only by a recorded decision.

   The creature side gains its two missing system pieces: the L1 body-part families (VS4) and the template engine (VS4b). A shared helper lets armor and held items host shared families too (VS4g).
6. **Prove it (VS5-VS7):**
   - the scope library: the presentation element rows, tier as quality, one grade vocabulary, the descriptor vocabulary;
   - the wolf and beetle families re-expressed as templates with permutations, their parts from L1 families, judged against thresholds frozen before any fit;
   - the armor and weapon slices through the stack;
   - the drills, rung by rung.
7. **CP1 shows the system:**
   - the new-wolf, tagged-weapon and one-change drills, with the far-rung tier read;
   - the armor and weapon slices;
   - the re-expressed wolf and beetle families, with their thresholds;
   - the decisions to approve, the main one being the re-baselining of enemy looks.
8. **After CP1:**
   - content in batches: the other 10 creature species, the four races (their body-part families included), every outfit and people fit, every held class;
   - the effect tables as data;
   - two system tuning loops;
   - the cut-overs;
   - then the W4-W6 integration rows, as amended.
9. **The estimate,** re-issued after the reviews:
   - **about 97 agent-hours to CP1** (critical path about 33 h: CP1 on day 4-5 at the fast pace, day 7-10 at the slow one);
   - **about 175 in all: S 100, C 27, I 48.**
   - The old plan's scope now costs about 82 h of its own tasks. The 60-70 h given on 2026-10-18 had the gaps this review found: no rework on every task, an early merge sized low, and no cold builds or captures.
   - The governing design adds about 94 h: the machinery and the stack, the body-part families and the template engine, the creatures and peoples re-expressed, the drills, the effect tables, and the rework and overheads of phases 1-5 (§5.5).

---

## 1. The audit, condensed

Six read-only audits ran on 2026-10-18: creature bodies, people bodies, layered armor, held items, how tags reach visuals, and the effect maker. VAS Appendix A lists every finding. This section condenses what this plan acts on.

### 1.1 Every piece in its layer

| Domain | Piece | Home | Layer | Verdict |
|---|---|---|---|---|
| Creatures | Part kinds Loft, Blob, Slab, Facet, Membrane; generators Clump, Radial, Scatter, Tines; the fused SDF mesher; the 8 shading classes | `G/scripts/body/BodyGeometry.cs`, `BodyMesher.cs`, `BodyRecipe.cs`; `M/Definitions.JSON/creature-bodies.json` `mesher`, `shading` | L1 substrate | Fits. It is already shared with people (`LookAssembler.cs` calls `BodyMesher.Build`). |
| Creatures | The 43 modules: structural (`wings.*`, `horns.*`, `tail.*`, `stinger`, `mandibles`, `antennae`, `beak`, `core.eye`) and decorative (`crystal.studs`, `embers`, `plates.*`, `spines.back`, `bubbles`, `glow.core`, `eyes.glow`) | `creature-bodies.json` `modules`; `BodyConfig.cs` `ModuleDef`; `BodyResolver.cs` `ApplyModule` | L1 (structural); L3 (decorative) | Breaks. Each is a fixed block with one uniform scale, hosted by part ID. Anchors are fitted to wolf_grey's skull. |
| Creatures | 8 plans: units, gait, stances, sockets, required roles; animation | `plans`, `animation`; `BodyResolver.cs` `PlanOf`, `BuildFromPlan`; `BodyRig.cs`, `BodyPose.cs` | L2 root (the skeleton); L1 (the default parts) | The role fits, the data breaks: 5 plan defaults copy shipped species rows (`"from": "wolf_grey"` at `creature-bodies.json:231` and `:239`, and so on). The skeleton stays the plan's, and its default parts become L1 body-part families (VS4). |
| Creatures | 9 categories: role palette, tier ladder, archetype, default strike | `categories` | L2, with an L3 base palette | Mixed. The ladder runs on routes 3-4 only. |
| Creatures | 9 families | `families`; `BodyResolver.cs` `FindFamily` | L2 by intent | Breaks. The nearest-tier member's row is copied whole. |
| Creatures | 16 shipped species rows | `creature-species-{wolves,beetles,slimes,golems,void,elemental,drake}.json` | Per instance | Breaks. About 5,100 numeric literals in bones and parts, private palette keys, and per-row `rim`, gait and `fit`. No row uses a module. |
| Creatures | Lexicon (nouns, abilities, element shapes, negation, colour words); element lean; `tierModulation`; `tierGlow`; `scaleBones`; `set` blocks | `lexicon`, `tierModulation`, `shading.tierGlow`; `BodyResolver.cs` `Additive`, the palette pass, `ApplyTierProportion`, `ApplyScaleBones`, `SetPart` | Modifiers | Partly relative, but only on derived routes. The constants are in C#, tier acts as bulk, and `set` is absolute. |
| Creatures | `BodyShell` status overlay; resolver routing; `BodyLibrary`; the MISS body | `BodyShaders.cs`; `BodyResolver.cs` `Resolve`, `Execute`; `BodyLibrary.cs` | Runtime modifier; pipeline | Fits. The overlay constants move to config. |
| People | Kit forms (shell, band, cut, pad, tube, panel, studs); the place grammar with `R.x/R.y/R.z` terms; hair and beards | `M/Definitions.JSON/humanoid-kit.json` `metadata.forms`, `metadata.place`, `hair`, `beards`; `G/src/Game1.Core/Looks/KitCatalog.cs` | L1 | Fits |
| People | G (Planoman); root builds; root heads | `base`, `builds`, `heads`; `RaceTree.cs` `ApplyBuild`, `ApplyHead` | L2 root and modifiers | Builds fit, since they are multipliers. Heads replace radii: convert. |
| People | Race composition order (delta, hang, head, posture, build); canon map; motion scales; wing-unfurl timing | `RaceTree.cs` `Compose`, `Canon`, `MotionFor`; `motion.wingUnfurl`; `WingUnfurl.cs` | Pipeline; L2 | The order fits. `RaceTree.Merge` (`RaceTree.cs:828-833`) replaces whole fields, which breaks the model. |
| People | The four race blocks: set bones and parts, `hangCtrl`, `add`, builds, heads, tones | `races.versyn`, `.arval`, `.nerrus`, `.solteria` | Per instance | Breaks: 381, 238, 259 and 799 block numbers |
| People | Race feature pieces; 52 baked `outline.N` parts; the hand-made `cranium.far` | `pieces`; `FeatureOutline.cs` `Bake` | Per instance | Breaks: about 3,100 literals in feature pieces |
| People | Feature option tables; tone ramps | `races.*.features`, `tones`; `LookAssembler.cs` `Substitution` | L3 | The tables fit. The options and the absolute hex ramps break. |
| People | People resolve through a tagless stand-in | `BodyResolver.cs` `ResolveRow`, `StandIn` | Pipeline | Breaks R7 |
| People | Recipe and cache keys | `LookRecipe.cs` `MeshText`; `PeopleKit.cs` `BaseId`; `PieceBuilder.cs` `RecipeId` | Pipeline | The keys need a modifier segment |
| Armor *(sandbox `a`)* | The 8 strata; layering numbers | `gear-layers.json` `strata`, `layering`; `GearLayersConfig.cs` | L2 root | Fits |
| Armor | Regions; the nine layer kinds | `regions`, `kinds`; `LayerBuilder.cs` | L1 | Fits. The head `y` bands become fractions of the head. |
| Armor | 51 shared archetypes, plus 7 people-only ones; weight rows | `assets`; `Archetype.AtWeight`, `Overlay` | L1 | Mixed. Geometry is in plan units, and `byWeight` replaces whole values. |
| Armor | Outfits (empty files) and people fits (empty files) | `gear-outfits-*.json`, `gear-fit-*.json`; `StrataPlacer.cs` | L2; modifier | The design fits. Outfit overrides are absolute (`g[k] = value`). |
| Armor | Idioms, trim kits, `tagDetails` | `gear-details.armor.json` | L3 | Mixed. 38 calls are hosted by archetype ID, and tags are capped at close range. |
| Armor | `LayerBuilder`, `AssetField`, `InterLayerAo` | `G/scripts/people/` | Pipeline | Fits, except that `AssetField.LandmarkTable`, `LayerBuilder.LandmarkSeat` and the code fallbacks hold body facts in code |
| Armor (live) | Revision-3 kit | `humanoid-kit.json` `families`, `pieces` (304), `races.*.fit.replace` (49) | Per instance | Breaks. It retires at AR8. |
| Held *(sandbox `b`)* | Chassis rows | `weapon-models.json` `chassis.*` | L2 root | Fits. Four of the five chassis have no kinds yet. |
| Held | The class row (`sword_1h` only) and its forms | `weapon-parts-bladed.json` `classes`, `forms` | L2 | Fits |
| Held | Part kinds | `weapon-parts-<chassis>.json` `kinds` | L1 | Partly fits. The units are normalised, but the kinds are fixed part lists and each is scoped to one chassis file. |
| Held | Point and section law | `HeldGrammar.cs` (point law) | Modifier | Breaks: it overwrites the kind's own profile |
| Held | Over law (the scabbard around its blade) | `HeldGrammar.cs` | L1 | Fits |
| Held | Traits | `weapon-parts-bladed.json` `traits` | Modifier | Breaks R5: per chassis, exact word, at most two rows |
| Held | Details, ornament, sign, finish, flair | `chassis.*.details`, `ornament`; `gear-details.weapons.json`; `WeaponModelLook.cs` | L3 | The shape fits. Motifs are absolute, and the sign is the only element read. |
| Held | `HeldBuilder`, `DetailBuilder.Weapons` | `G/scripts/people/` | Pipeline | Fits. Grip and haft materials and some emitter constants are C#. |
| Held (live) | Legacy models: 156 parts, 21 focus shapes | `weapon-models.json` `weapons`, `shields`, `tools`, `focus` | Per instance | Breaks. They retire at WE9. |
| Shared details | Modules with variants as rows; trim kits; tier law Q1-Q7; finish; surfaces, patterns, motifs, ink roles; budgets | `M/Definitions.JSON/gear-details.json`; `G/src/Game1.Core/Looks/Details/*.cs`; `G/scripts/people/DetailBuilder.cs` | L3 detail shapes and combinations (on the L1 substrate); the tier modifier | Fits, and is the strongest relative system in the game. Some tier rows are absolute endpoints, Q7 `length` is unread, and the pattern vocabulary and style constants are C#. |
| Effects | Generators, `Deform`, `Echo`, the derived anchor field | `G/scripts/tools/Scaffold.cs`, `VisualSpec.cs` | L1 | Fits. It is Godot-bound, so Core cannot use it. |
| Effects | Element and status rows, shapes, aliases | `M/Definitions.JSON/visual-rows.json`; `G/src/Game1.Core/Data/VisualRows.cs` | L1 and the element modifier | Fits, except that `Resolve` is argmax and drops riders |
| Effects | Skill gestures and tables; attack gestures; attack materials | `SkillGrammar.cs`; `AttackRig.cs`; `attack-rigs.json` | L2 | The shape fits. The tables are C#. |
| Effects | Binds, push-downs, grades; glyphs; archetype and motion interpreters | `VisualSpec.cs`, `SkillGrammar.cs`, `weapon-fx.json`; `DecorGlyphs.cs`; 5 + 4 private switches | L3; L1/L2 | Binds and grades fit. The glyph table and the switches are C#. |

### 1.2 What already fits

These are kept, and the stack builds on them:
- The substrate.
- The Foundation's detail library with its tier law and finish rows.
- The armor strata and the conformal growth rule (t_out + δ).
- The held chassis grammar with its normalised kinds and the over law.
- The people kit forms, place grammar, composition order and canon map.
- Hair and beards.
- The builds' multipliers and the race motion scales.
- The wing-unfurl timing.
- `FeatureOutline`'s generic rules.
- The effect maker's operators, derived anchor fields and row-driven derivation.
- `StableSeed`.
- Every lint, determinism check and golden.

### 1.3 What breaks the model, and the relative form each becomes

| What breaks | How much | Relative form | Task |
|---|---|---|---|
| **The 16 shipped creature rows** | About 5,100 numbers; private palette keys even within a family; per-row `rim` (0.06-0.50), gait and `fit` | A species template: the plan's skeleton, L1 families for every part, and proportion handles. A permutation per shipped species, named by its words: handles, presence and relative part parameters. Element, tier, grade and ladder looks move out of the rows into scope rows. | VS4b, VS6w, VS8c |
| **Body parts** | Every plan default part, and every species' and race's torso, neck, head and limb parts | L1 body-part families in the part's normalised frame, placed by the root's skeleton. Per-species and per-race differences are rows, or an own family where the design differs. | VS4, VS8c, VS8p |
| Plan defaults copying species | 5 of 8 plans | Each plan owns its skeleton. It is a root template, so plan units are allowed there. Its default parts become body-part families. | VS3c, VS4 |
| Family = nearest-tier row copied | 9 families | Family = one species template. Members are permutations. Tier comes from the tier scope only. | VS6w, VS8c |
| **Fixed-block modules** | 43 modules; lifts like `horns.swept` at `(0,.22,0)` held by buried posts; hosts and removals by part ID | Design families with parameters; attachment by projection onto the host surface; hosts by role, region or host word; removal by role | VS2, VS4, VS4b |
| `set` blocks; `scaleBones` by bone ID | `feet.heavy`, `fists.heavy`, `legs.long`, `tail.long`, the dragon neck | `bulk` multipliers by role | VS3c |
| Creature colour constants in C# | 35% rotation, 0.5·S floor, 0.5 colour lerp, ±8° jitter, emission 0.9 and 1.0 | Element, material and seed rows in config | VS3c, VS5 |
| Tier as bulk | `tierModulation` limb and stance terms; tier rows made bulkier by hand | Tier rows on quality parameters only. The bulk terms are retired. A permutation that is bulkier by design keeps that bulk as its own, not as tier. | VS5, VS6w |
| **The four races' absolute keys** | 1,677 block numbers plus about 3,100 in feature pieces | G's skeleton × proportion handles, and G's body-part families with race rows (per-`s` curves where a race's profile differs), or race-owned families where the design differs. Features come from design families, one per people unless the duplicate lint proves a design shared, ported from the scratch generators that wrote them. Tones are a base colour on a shared ramp. Hit, rest leg, stature, feature apex and gear scale are derived. | VS3p, VS8p |
| Baked far outlines and a far twin | 52 `outline.N` parts; `cranium.far` | `FeatureOutline` at build time ("Option R", `FeatureOutline.cs:47`) | VS8p |
| Weight rows | `byWeight`, whole-value replacement | One base archetype plus weight-scope rows | VS3a |
| **Per-outfit numbers** | Outfit geometry overrides, up to 10% of placements | Adds and multipliers. AR3 and every later batch write no absolute pin. | VS3a, AR3 |
| Idiom calls by archetype ID | 38 calls | Host by role, kind or stratum | VS3a |
| Hang lengths; landmarks in builder code | Plan units; `LandmarkTable`, `LandmarkSeat`, fallbacks | Fractions of the composed body's spans; landmarks published by the body field | VS2, VS3a |
| The held rule set | The point law overwrites; kinds are per chassis; traits are per chassis and word; grip and haft materials are C#; cartouche and motif lists are absolute; a legacy-family gate (`WeaponModelLook.cs:58-72`) | Tier relative to the kind's own profile; kinds shared by purpose; traits as stack rows; material roles in data; fractions of host width; motif weights; the gate removed | VS3h |
| Live revision-3 armor and legacy held models | 304 + 49 pieces; 156 parts and 21 focus shapes | Retired | AR8, WE9 |
| Effects | Argmax element resolution; C# tables; world-unit glyph sizes | An element set with shares; data rows; sizes as fractions of the host | VS1, VS10 |

### 1.4 What a tag can do today

| Domain | A tag can | A tag cannot |
|---|---|---|
| Creatures (routes 2-4) | Pick a family or plan; add a whole module (by noun, ability or element shape: 7 of 26 shape words); remove one by negation; lean the palette with one global rule; recolour by a colour word | Change any L1 shape parameter, L2 proportion, stance or gait, or L3 detail parameter. Route 1, the 16 shipped species, ignores every tag (`BodyResolver.cs:2187`, `:1445`). |
| People | Pick a role (`roleRules`) and raise the gear step (`stepBonus`, veteran +1) | Touch the body at all. `StandIn` strips tags on purpose (`BodyResolver.cs:58-97`). |
| Armor | Pick a weight and family. Through `tagDetails`, add one close-range module or one `n1 +1`. Material picks the idiom. | Reach silhouette or assembly, or bring element. A fire chest looks like any chest. |
| Held | Through a per-chassis trait row keyed by exact word: claim a kind, scale a box axis, or add a module. Element: the sign stamp and the player-only hum. | Reach another chassis, or bring element to shape, assembly, finish or villagers |
| Effects | Bend echoes and add or strip binds (skills). Element picks one row by argmax. | Fold a rider. Use a species-scoped modifier. |

---

## 2. The work already built, and how it carries over

### 2.1 The rule

Nothing that works is thrown away, and nothing is re-authored to look the same.
- A piece that already fits is kept as it is.
- A piece whose numbers are absolute is re-expressed: first exactly, as the same geometry in relative form, then tuned.
- A piece is retired only when the system rebuilds what it held, and the rebuild is shown equal or better.

The build's state is recorded in `SP/OVERNIGHT.md` (top entries) and `SP/w18/REVISION4_NOTES.md`.
- **Committed:** 29 commits on `godot-migration`, `44732090..d6319a93`.
- **Merged, not committed:** FW4 (merge 033) and JC4 (merge 034), plus the spec folds. That is 21 files.

### 2.2 The People and Gear Foundation (real tree)

| Piece | Files | Layer | Verdict | What changes |
|---|---|---|---|---|
| Detail library: one module schema with variants as rows, and worn and held size blocks | `M/gear-details.json` `modules`; `Looks/Details/GearDetailsConfig.cs`, `GearGrammar.cs`, `SelectorParser.cs`, `IdiomResolver.cs` | L3 (detail shapes and combinations) | KEEP+ | Each module kind gets a purpose word from the vocabulary (VS1). The variants are owned as L3 design rows, and emitter style constants move into the module rows (VS9). |
| Trim kits (`edge.metal`, `edge.leather`, `fitting.end`) | `gear-details.json` `trimKits` | L3 | KEEP | Already shared by purpose: a shield rim and an armor rim use one kit |
| Tier law Q1-Q7 | `gear-details.json` `tiers`; `TierQuality.cs` | Tier scope | KEEP+ | It stays the gear evaluator of the tier scope, and its rows show in provenance (VS5). Its absolute endpoint rows (bevel, edge-highlight width, jitter) become multipliers on each module's base (VS9). Q7 `length` gets its readers (VS3a, VS3h). |
| Finish rows | `finish`, `finishByFamily`; `FinishRow.cs` | Tier lean (L3) | KEEP | Creatures read the same rows, behind the switch (VS9) |
| Surfaces, patterns, motifs, ink roles, `byMaterial`; the INK region table | `gear-details.json`; `InkRegions.cs`, `SurfaceChart.cs`, `DetailAtlas.cs` | L3 | KEEP+ | INK capacity is raised (note N19, FW5). The pattern and motif vocabularies become data (note N18, VS9). |
| Placement grammar and emitters | `G/scripts/people/DetailBuilder.cs`, `.Armor.cs`, `.Weapons.cs` | Pipeline; L1 | KEEP+ | FW3a's repeat is generalised to body paths (VS4) |
| Levels of detail: one-level variants (LOD-H, LOD-V, V), per-part `lods` masks (D175), the crease emitter, `PartLocal` | `scripts/body/BodyGeometry.cs`, `BodyRecipe.cs`, `BodyConfig.cs`, `BodyMesher.cs` (F2c) | L1 substrate | KEEP | The masks are the generic far rule that R12 asks for |
| LOD-H residency, disk cache, cache-key registry | `LodHRanking.cs`, `PeopleDiskCache.cs`, `PeopleCacheKey.cs`, `PeopleLibrary.cs` | Pipeline | KEEP+ | The keys gain the `mods` segment, and the registry gains the new config files (VS2m) |
| Channels and finish in assembly | `LookAssembler.cs`, `PeopleArrays.cs` | Pipeline | KEEP | |
| Shaders, uploads, material per LOD, the LOD-H rung | `PeopleShaders.cs`, `PeopleAssets.cs`, `PeopleAtlas.cs`, `PersonBody.cs` | Pipeline | KEEP | |
| Material palette: `pbr` families, `membranes`, ground reflection | `M/material-palette.json`; `MaterialPaletteConfig.cs` | L1 shading; L3 | KEEP+ | It becomes the one material table, and creature colour words read it (VS5) |
| `ChannelLint` (including `RaceGlowRefusal`) | `ChannelLint.cs` | Lint | KEEP | It runs after the stack |
| Pieces carry tier, stratum and ply | `LookRecipe.cs` `LookPiece` (F2d) | L2 | KEEP | |
| Lab, sheet and probe registries (`RegisterSets`, `RegisterPeopleModes`, `KNOWN_SETS`) | `PeopleLab*.cs`, `tools/people_sheet*.py`, `tests/Game1.Visual.Tests/Headless/Program*.cs` | Tools | KEEP+ | The catalog and the drills register here (VS7) |
| Strangler switches `GearPath`, `HeldPath` | `LookContext.cs:46`, `:51` | Pipeline | KEEP until I0 | Joined by `StackMode` (VS3c) |

### 2.3 The joint windows FW1-FW6

| Window | What it built | Layer | Verdict |
|---|---|---|---|
| FW1 (merge 020) | Nothing floats: `BodyRecipe.SharpDeg` and `levels.sharpDeg` (a feature vertex at sharp crossings). Crests bend with a curved edge when a rigid placement would float. Finish rows re-typed so value never falls with tier. Mail's own response (`finishByFamily.mail`, `cavityLight`). The thread role. Held budgets per module. | Substrate; the L1 attachment rule; tier lean; L3 surface | KEEP. The bend rule is the first form of VAS §2.4's "attachment projects onto the host", and VS2 generalises it. |
| FW2 (024) | The library's ownership pins: shared, `a.` and `w.` | Tests | KEEP |
| FW3a (merges 028-030, with FW3b) | Point ornaments repeat round a closed rim at the rivet density law. "Sharper, not bigger": `lengthBy` lengthens the height only. | L1 path-repeat; the tier law | KEEP+. VS4 generalises the repeat to any closed path on a body (the Arval ridge, creature plates and studs). |
| FW3b and its fix (merges 028-030) | Real metal with a gear-only ground reflection; mail's look (tint, cavity, grain); the energy-membrane material; the villager mute after the look; `RaceGlowRefusal` | Shading substrate; L3 surface; L1 membrane material | KEEP |
| FW4w and FW4 (033) | The bold stylized membrane; metal at night; `budgets.mode = report`; the muted film | L3; process | KEEP |
| FW5w and FW5 (planned; sandbox `fw5w` created) | N19: INK capacity raised toward its byte index. N20: sharpness as a shape ratio at a constant extent. N21: the held cache's levels. N22: the fp42 frame-edge rule. | Data layout; tier law; pipeline; lab | KEEP. It runs in phase 0. |
| FW6 (planned) | The INK table holds a heavy T4 figure: one record per distinct drawing, then per-piece tables, both inside the byte index. Past it is note N19's owner question. | Data layout | KEEP. It runs in phase 0, after FW5 (§5.3). |

### 2.4 Lane C and its joint gates (all landed)

| Task | Built | Verdict |
|---|---|---|
| LC1 (JC1) | The four races' numbers, ring counts, hit and rest leg | CONVERT. The race numbers are the baseline that VS8p re-expresses relative to G. Ring counts stay as substrate levels. |
| LC2-LC5 (in `c`, SC-C passed) | W4a input capture, W4c settings, W4f `NpcBody`, W5d inventory preview | KEEP. They merge home at JH. |
| LC6 and LC6b (JC1) | `FeatureOutline`, an engine-free far-outline builder; baked outlines; `cranium.far` | KEEP the builder. CONVERT the bake to build time (VS8p). RETIRE `cranium.far` when the generated outline draws the dome. |
| LC7 (JC2) | The Arval dome head | CONVERT. It becomes the cranium section of the Arval head family, written in head radii, with today's look as its baseline (VAS §6.3). Its script is `SP/w19/LC7/lc7.py`. |
| LC8 (JC3) | Nerrus accents; the same-build rule; race budgets report-only | KEEP the rules. CONVERT the accent hexes into a tone relation: accent = skin + a value offset. |
| LC9 (JC3) | The full-span outline rule (D193); the Solteria membrane | KEEP |
| LC10 and LC10-fix (JC4) | The angel unfurl: `motion.wingUnfurl` stages, `WingUnfurl.cs`, the staged unfurl in `BodyPose.People.cs`, five feather groups at staggered stations along the blade, `holdParent` turns | KEEP the motion, which is an L2 motion row shared by purpose. CONVERT the geometry: the literals that `SP/w19/LC10fix/kit_edit3.py` wrote from `params.v15.json` become the Solteria wing family, its own design on the shared membrane substrate, whose parameters are that file, generated at build time. The energy-membrane film stays the shared L3 surface. It is done when the regenerated parts equal today's. |

The kit freeze (PGS §14.1.6, from JC4 to J2) ends at JH, because there is then one tree. Lane C closes as a lane: its remaining race work is VS3p and VS8p.

### 2.5 Armor, steps 1-2 (sandboxes `a`, `a2a`, `a2b`)

| Task | Where | State | Verdict |
|---|---|---|---|
| AR0, RA, SC-A0 | `a` | Done | KEEP (the API) |
| AR1a | `a`, frozen as A1 | Merged | KEEP+. `gear-layers.json` and `gear-details.armor.json` keep their rows. CONVERT the `byWeight` rows and the 38 asset-hosted idiom calls (VS3a). `tagDetails` becomes stack rows. |
| AR1b, ARfix1, SC-AR1b | `a` | Merged | KEEP+: the layered `GearLook` composer, `StrataPlacer`, `LayerCoverage`, `ArmorSentence`, `EnvelopeEstimate`. CONVERT `StrataPlacer`'s absolute overrides and `TagDetails`' close-range bound, and remove the revision-3 `TryFamily` gate in front of the layered branch (VS3a). |
| AR2a | `a2a` | Done (checkpoint), not merged | KEEP: `LayerBuilder.cs` (2,113 lines), `AssetField.cs`, `DetailBuilder.Armor.cs`, the θ pass-through in `PieceBuilder.cs`. CONVERT `LandmarkTable` and `LandmarkSeat` to the body field (VS2), and the code fallbacks into `kinds{}` (VS3a). |
| AR2a-fix | `a2a` | In flight (review findings 1-7) | KEEP and finish. A scratch test, `ZzScratchAr2aFix.cs`, is still in the sandbox, and the resumed agent removes it. |
| AR2b | `a2b` | In flight (attempt 4, gate pre-check) | KEEP and finish: the layered maskers, κ·cell, exposure, inter-layer AO, shares, the look's INK report. T101's real-record case cannot go green at FW5: the real heavy T4 wants 724 INK records (`SP/w19/AR2b/gate1.log`), and FW5 raises the table to at most 252 (note N19). It is a named `Armor=Gate` case until FW6 (§5.3). |
| a2bx | `a2bx` | A throwaway clone of `a2b`, holding the diagnostic `ZzDiagAr2b.cs`; JC4's merge refreshed it | Destroyed after AR2b's gate pre-check. It never merges. |
| ARfix2 | `a` | Planned: request AR/2 (`WriterAgrees`) and request AR/3 (an upper stratum clears the lower assets' proud face relief) | KEEP. It runs after AR2a and AR2b have merged into `a` (AR2-home). |

### 2.6 Weapons, steps 1-2 (sandboxes `b`, `b2a`, `b2h`, `b4`)

| Task | Where | State | Verdict |
|---|---|---|---|
| WE0, RW, SC-WE0 | `b` | Done | KEEP |
| WE1, WEfix1 (merge 032) | `b`, frozen as WE1 | Merged | KEEP+: `HeldGrammar.cs`, `WeaponPartsConfig.cs`, `HeldSentence.cs`, `WeaponModelsCatalog` v2, the `weapon-models.json` chassis rows, `weapon-parts-bladed.json` (`sword_1h`), `gear-details.weapons.json`. CONVERT the point law, the trait rows, the `KindOf(chassis, key)` scope and the legacy-family gate (VS3h). |
| WE2a | `b2a` | In flight (mutations done; final checks next) | KEEP and finish. `HeldBuilder.cs` and `DetailBuilder.Weapons.cs` are generic. CONVERT `GripMaterial`, `HaftMaterial` and the emitter constants to data (VS3h, VS9). |
| WE2h | `b2h` | Done | KEEP: the `slice-held` set, its metrics, the held headless lines |
| WE4 | `b4` | Done | KEEP: `AttackRig` takes the `HeldEdge` |
| WE2b | Not started | | SPLIT. The code half becomes VS3w: the `HeldBuilder.cs` and `DetailBuilder.Weapons.cs` fixes, the `sign` focus kind's emitter (D185), the buckler's enarmes strap keyed by the forearm's `t_out` step (D184), the axe's `edgeCover` sheath, and the tests `HeldRepresentativesTests.cs` and `WeaponModelsTests.cs` (T6, T70's mesh half, T93's joint case). The data half, the four representatives, becomes VS6h. |
| WEdata1 | Not started | | RETIRED. Its O37 rows go into VS6h. Requests WE/data-2 and WE/data-3, raised later and needed before SC-WE2a, go to the new slot WEdata2 in phase 0, which owns `gear-details.weapons.json` (WEdata1's globs owned only `weapon-parts-bladed.json`). |

### 2.7 The creature system (committed)

| File | Verdict | What changes |
|---|---|---|
| `scripts/body/BodyGeometry.cs` | KEEP+ | VS2 publishes the body field from the built geometry. VS4 adds generic part parameters, the path-repeat on a closed body path, attachment by projection, and strands along a surface. |
| `BodyMesher.cs` | KEEP | `MesherVersion` is unchanged. The dominant-swatch rim rule stays. |
| `BodyRecipe.cs` | KEEP+ | `Derivation` and `Provenance` carry the stack's provenance (VS3c). The canonical text gains no `mods` segment, because it already prints every resolved value. |
| `BodyConfig.cs` | CONVERT | `ModuleDef` becomes design-family rows and components. It parses `designs`, `templates` and `permutations` (VS4b). `PatchBone` and `PatchPart` take add and multiply operations. The category ladder becomes tier rows. |
| `BodyResolver.cs` | CONVERT | Routing is kept. `Additive`, the palette lean and colour-word pass, the hue jitter, `ApplyTierProportion`, the tier term of `PickCount`, `TierGlow`, `ApplyScaleBones`, `SetPart` and `RemoveTagged` become one call to the stack (VS3c). The `Systemic` template route, hosting by role, region and host word, and designs brought in by presence adds are VS4b's. Route 1's immunity is removed behind `StackMode`. `StandIn` is replaced by person facts. |
| `BodyRig.cs`, `BodyPose.cs`, `BodyPose.People.cs` | KEEP | Per-species gait overrides become multipliers in data |
| `BodyShaders.cs` | KEEP+ | The `BodyShell` constants (`:329-331`) move to config |
| `BodyLibrary.cs` | KEEP+ | The cache key gains the `mods` hash |
| `CreatureBody.cs`, `BodySocket.cs`, `BodyAssets.cs` | KEEP | |
| `BodyFixtures.cs` | KEEP+ | F1-F18 become the equivalence harness's fixtures and drill baselines. New drill entities, such as the fire beetle and the "Glacier Wolf" of VAS §5.2, are JSON fixtures read by VS7's loader, not C#. |
| `creature-bodies.json` | CONVERT | `mesher`, `shading` and `animation` stay. Plans own their skeletons. Their default parts and the modules become design families in `designs` (the word `families` is already taken by resolver families). `categories.*.palette` stays as the L3 base. `ladder`, `lexicon`, `abilities`, `tierModulation` and `tierGlow` become rows. |
| `creature-species-*.json` | CONVERT | Each file holds its family's species template and its permutations |
| `src/Game1.Core/Data/VisualRows.cs`, `visual-rows.json` | KEEP+ | `ResolveSet`, an element set with shares, is added beside `Resolve`. Each row gains its class (presentation or damage), and the file gains the element precedence (VS1). |
| `src/Game1.Core/Combat/Enemies.cs` | KEEP | Gameplay. `VisualSize` is read, never changed. |

### 2.8 The effect maker

| Piece | Verdict | What changes |
|---|---|---|
| `Scaffold.cs`, `VisualSpec.cs` (operators, anchor field, `Assembler`) | KEEP, then CONVERT later | The engine-free half moves to Core after CP1 (VS10). Its caps move to `vfx-limits.json` in report mode. |
| `visual-rows.json`, `VisualRows.cs` | KEEP+ | The element set with shares (VS1) |
| `SkillGrammar.cs` tables; `ApplyTagModifiers` | CONVERT | They become data rows with the stack's operations (VS10). A removal becomes presence ×0 on a named role, never "the last bind". |
| `AttackRig.cs`, `attack-rigs.json` | KEEP | Already data-driven, and the model for the rest |
| `DecorGlyphs.cs` word table; the archetype (×5) and motion (×4) switches | CONVERT | One data row per word, as factors on each consumer's base (VS10) |
| `weapon-fx.json` grades; `Rarity.cs`; `GradeRung.cs` | CONVERT | One grade vocabulary and one law (VS5) |
| `VfxBudget`, `vfx-limits.json` | KEEP+ | Report mode by default, as `budgets.mode` is for people (VS10). A cut is only a named exception, with the owner's decision. |
| `Sequencer`, `StableSeed` | KEEP | `StableSeed` gains a bit-equal twin in Core (VS1) |

### 2.9 The machinery

| Piece | Verdict |
|---|---|
| `SP/w19/sandbox.py` (hash-checked merges), `runlock3.py`, `owners/*.globs` and `owners_lint.py`, the checkpoint discipline (`PROGRESS.md`, mutation logging, `1.patch`) | KEEP for system code |
| `SP/w19/content_tree_check.py` | KEEP+. VS0 adds the new system-config names, each with `--self-test` fixtures. `hostiles-*.JSON` and every content tree stay red. |
| `gen_owners.py`, `owners/tracks.json` | KEEP+. VS0 teaches `gen_owners.py` this plan's §5.3 Files column and adds a VS track |
| Per-task sub-sandboxes for content | RETIRE. One sandbox per content batch. |
| Examination sheets per content task | REPLACED by one catalog look page per batch (§6.2) |
| Step closes after every parallel step | Fewer: at JH, before CP1, and at J2 |
| `phase1.js` | REPLACED by a new build script, written by VS0 from §5.3. `memo_extract.py` and `memo_done.py` write the DONE skip set into it, so a resume replays the finished labels. |

---

## 3. The modifier stack as build work

### 3.1 Where it lives

The engine-free half lives in `G/src/Game1.Core/Looks/Modifiers/` (namespace `Game1.Core.Looks.Modifiers`). It never references Godot or `scripts/`. It has no RNG and no clock. The domain resolvers and all geometry, projection onto a host surface included, stay engine-side and call it (VAS R13, §4.9).

| File | Responsibility |
|---|---|
| `ParamDecl.cs` | A parameter: name, base (absent when `perTemplate`), hard range, soft range, unit, `kind` (VAS §4.6: shape, bulk, hitBearing, structure, flair, detail, colour, finish, emission, overlay, pose, jitter), its stage list, and the flags integer, circular, `scalesWithPresence` and `perTemplate`. Units are a closed list: fractions of host radius or length, fractions of bone length, slot-box units, degrees, counts, ratios, weights and colour channels, plus plan units, which are allowed only on a root template's skeleton. |
| `DesignDecl.cs` | A design family as the stack sees it: ID, purpose, owners (descendants admitted), `sameDesignAs`, version and migration map, parameters, the mapping of its purpose interface, `consumes` (host words, for a family that may arrive by modifier), `publishes`, and read rung |
| `ComponentDecl.cs` | A component: its design-family reference, purpose, base presence, exclusive group, attachment record (host role, landmark or host word; surface latitude and longitude; direction; depth as a fraction of host radius) and its `perTemplate` values. No other parameter base. |
| `ModifierRow.cs` | A row: ID, `when` (VAS §4.11), strength law (`one`, `tierQ`, `atTier:N`, `elementShare`, `grade`, `remaining`, `phase`; `tierDelta` on migration rows only), `supersedes`, the `migration` flag, and effects. Each effect is a layer, a selector, a parameter, a stage where the channel has several, and an operation: `add`, `mul`, `toward` (a target reference, a factor and an optional scale), `floor` or `cap` (a bound reference or a scope's declared bound). The scope is derived from the `when` keys. |
| `When.cs` | The `when` grammar: the closed fact keys; descendants, with `exact`; `all`, `any` and `not`; numeric comparisons; `has` on declared components before the fold; the intersection of permissions for compound rows |
| `Selector.cs` | Matching on `purpose`, `design`, `role`, `region`, `stratum`, `slot`, `kind`, `component`, `host`, `swatch` and `swatchClass`. It is strict: an unknown key, or a value that names nothing in any registry, is a load error. The set has no ID key, except on migration rows (VAS §4.14). |
| `EntityFacts.cs` | The read-only inputs: domain, category, species or type and its ancestry, permutation, tier, tags, name tokens and their classes, ability IDs, material token, rarity and quality, role, NPC facts and runtime statuses. `ElementSet` comes from `VisualRows.ResolveSet`: every presentation element with its share, the primary by rank then by the declared precedence, riders at their rank ratio times the rider factor, and the damage-class rows kept apart for effects. |
| `Fold.cs` | VAS §4.3: the one-base rule; stages in their spaces; adds and `toward` against the stage input, with `toward` scaled to towardMax; multipliers; floors and caps after the multipliers; one clamp. The canonical sort (scope order, row ID, effect index), in double precision. Circular hue with the +180° rule. Counts as `floor(v + 0.5)`. Presence, the zero-multiplier veto, exclusive groups (ties to declared order; an empty required slot is a MISS), designs brought in by presence adds, and fallback families. Each row once, at its largest trigger strength. Supersession before the fold. |
| `ModifierCatalog.cs` | The loader for `visual-designs.json` and `visual-modifiers*.json`; the purpose, host, grade and descriptor vocabularies; the registry of design families the domain loaders hand it (for the owner, duplicate, version and interface lints, and the dependency index). Migration rows are accepted only from the test fixtures. |
| `Provenance.cs` | The per-value trace; the entity sentence; token classes and the unclassified tokens; supersessions, instantiations, fallbacks and "no host" effects; the dependency record of every family (with its version), template, combination row and modifier row used |
| `ModifierHash.cs` | The canonical text of the values that moved, at the precision the existing canonical texts use (`LookRecipe`), and its hash; the canonical hash of the dependency record, for the cache registries |
| `Seed.cs` | The seed function, bit-equal to `StableSeed.Fnv1a64` and `Range` (`scripts/StableSeed.cs`, in namespace `Game1.Godot`, which Core cannot reach) |
| `Stack.cs` | `Resolution Stack.Resolve(EntityFacts facts, ComponentSet components, ModifierCatalog catalog)`. `Resolution` holds each component's presence and parameter values, the instantiated designs with their attachment records, the provenance, the canonical text, the hash and `Identity`, which is true when no row moved anything. Projection onto a host is the caller's. |
| `StackMode.cs` | `Legacy` or `Systemic`, the strangler switch for the two domains the game draws today through the stack's future path: creatures and effects. It is carried on the resolver inputs, the body resolver call and the effect director, and there is no static global. `Legacy` is today's code, untouched until VS11 deletes it. `Systemic` is the stack. People and gear need no new switch (§3.6). The equivalence harness's configuration (§3.6) is built only by tests and is not a mode the game can select. |

### 3.2 Its data files

All of these are system configuration (each has `metadata.purpose`). Content JSON stays read-only.

| File | Holds |
|---|---|
| `M/Definitions.JSON/visual-designs.json` | `purposes`: the closed purpose vocabulary, each word with its definition and its interface parameters. `hosts`: the host vocabulary. The shared design families (`owner: shared`), such as `crystal.accretion` and the strand generator configurations, and each purpose's fallback family. |
| `M/Definitions.JSON/visual-modifiers.json` | The grade vocabulary and its law; the descriptor vocabulary (each word mapped to rows, a handle or an alias); towardMax and the rider factor; the global, domain, category, tier, grade, role, material, descriptor, status and state rows |
| `M/Definitions.JSON/visual-modifiers-elements.json` | The element rows and the compound pairs (category × element, species × element) |
| `M/Definitions.JSON/visual-modifiers-creatures.json`, `-armor.json`, `-held.json` | Domain-only rows: creature nouns and abilities; armor descriptor words such as `studded`; held traits. Splitting the files lets the domain wirings run in parallel without sharing a file. A row needed by two domains moves to a shared file (R14: one copy). |
| `M/Definitions.JSON/visual-rows.json` (kept) | Each row gains its class, `presentation` or `damage`, and the file gains the element precedence that breaks equal ranks |
| Domain files, declarations only | `creature-bodies.json` `designs`; `creature-species-*.json` `templates`, `permutations`; `humanoid-kit.json` `races` (in the operation form) and `designs`; `gear-layers.json`; `gear-details*.json`; `weapon-parts-*.json`, including a new `weapon-parts-shared.json` for kinds shared across chassis. The existing glob reads it, but `WeaponPartsConfig` treats every file of the family as a chassis file today, so it special-cases this one: no chassis lint, and kinds keyed by purpose (VS3h). |

The loader opens `visual-modifiers*.json` by its own glob. Today's loaders open `visual-rows.json` and `visual-config.JSON` by exact name (`VisualRows.cs:123`, `VisualConfig.cs:18`), so nothing collides. VS0 extends the content-tree check over the new names (T89's rule).

Rows, illustrative (the names are fixed by VS1; the values are tuned in VS5 and VS6w):

```json
"element.frost": {
  "when": { "element": "frost" }, "strength": "elementShare",
  "effects": [
    { "layer": "L1", "select": { "purpose": "spike-cluster" }, "param": "tipSharpness", "mul": 1.15 },
    { "layer": "L3", "select": { "swatchClass": "saturated" }, "param": "hue", "stage": "element",
      "toward": { "to": "element.hue", "f": 0.35 } },
    { "layer": "L3", "select": { "swatchClass": ["neutral", "saturated"] }, "param": "saturation", "stage": "element",
      "floor": { "to": "element.saturation", "scale": 0.5 } }
  ]
},
"element.frost.accretion": {
  "when": { "element": "frost" }, "strength": "elementShare",
  "effects": [
    { "layer": "L2", "select": { "design": "crystal.accretion" }, "param": "presence", "add": 1 }
  ]
},
"beast.frost.mane": {
  "when": { "element": "frost", "category": "beast", "has": { "purpose": "mane" } },
  "strength": "elementShare", "supersedes": ["element.frost.accretion"],
  "effects": [
    { "layer": "L2", "select": { "design": "rime.tips" }, "param": "presence", "add": 1 }
  ]
}
```

- `crystal.accretion` is declared by no template. The presence add brings it in, and its `consumes` names host words (`dorsal`, `guard`, `tip`, `collar`), so it lands on a wolf, a sword or a chest alike (VAS §4.4). `rime.tips` consumes the `tip` host word of strands.
- Swatch classes (`neutral`, `saturated`, `emissive`) are published by the palette under the selector key `swatchClass`. Saturated swatches take the 35% `toward` and the floor. Neutral swatches inherit the element hue as their base and take the floor. Emissive swatches inherit hue and saturation (VAS §4.3). That is today's three-case lean, carrying the same numbers.
- The pair row reaches every maned beast, a future lion included, and replaces only the frost accretion row for them.

### 3.3 Parse, lint, provenance and hash

1. **Load.** The loader is strict. VAS §4.8's load errors refuse the offending row, or the offending family, never the grammar. An unknown key in a row is a load error of that row.
2. **Lint.** The stack runs before every existing lint, and those lints then read the resolved values. VAS §4.13 sorts each lint into "folded into the stack" or "review gate". The duplicate-family, version and interface lints run at load.
3. **Provenance.**
   - Every resolved value can print its base and each contribution with its trigger.
   - Every entity's sentence lists its template and permutation and how each was chosen, each row that fired or was superseded, each presence change, veto, instantiation and fallback, each "no host" effect, and every token with its class.
   - The sentence extends the existing carriers: `BodyRecipe` `Derivation`, `LookRecipe`, `ArmorSentence`, `HeldSentence`.
   - The catalog run writes the dependency index: the users of every family, template and row.
4. **Hash.**
   - A key whose text prints every resolved value needs no segment. `BodyRecipe`'s canonical text gains no `|mods=`, and its provenance goes into `Derivation`, which is not hashed.
   - The people and held keys gain `|mods=<hash>` only when `Identity` is false. So at zero rows every key, recipe text and golden is byte-equal. The same rule is used today by `BodyRecipe.SharpDeg` (null default) and `HeldLook`'s `Grammar > 0`.
5. **Registries.** `PeopleCacheKey.Registry` (VS2m) and `BodyLibrary`'s `configHash` (VS3c) list `visual-designs.json` and `visual-modifiers*.json`. A T27-style test checks that editing one shared family's base moves both keys.

### 3.4 Tests (each can fail)

The tests are in `G/tests/Game1.Core.Tests/Modifiers/`. Each class has at least one fixture or mutation that turns it red.

| Class | What it holds | Red on |
|---|---|---|
| `FoldTests` | The formula. Order-free inside a stage: shuffled row lists give equal bits. Stages in their fixed order and spaces. Adds and `toward` each against the stage input; `toward` scaled to towardMax. Floors and caps after the multipliers, commuting. One clamp. Circular hue with the +180° rule. A fire-and-frost pair at equal share gives a defined hue. Counts round. It reproduces `RoleTints.Mute` at saturation 0.3, 0.5 and 0.9 (×0.55, then the cap), and the creature palette pass for an element plus a colour word (`toward` and the floor in HSV, then the word's 0.5 blend in sRGB, then the jitter). | The canonical sort removed; a clamp per row; linear hue; bounds before the multipliers; one pooled stage |
| `PresenceTests` | The veto (×0 beats any add); exclusive groups; ties; a required empty slot is a MISS; a presence add on an undeclared design instantiates it with its host word; a purpose add with no family uses the fallback and flags it | A last-writer-wins presence; an undeclared design silently dropped |
| `DedupTests` | A row fires at most once, at its largest trigger strength | Strengths summed |
| `ValidationTests` | Every VAS §4.8 load error, one fixture each, among them an unknown selector key, a selector value that names nothing, a `toward` at a literal, a base supplied by a permutation, and a migration row in a shipped file. A refused row refuses only itself, and a family missing an interface parameter refuses only itself. | A grammar-wide refusal |
| `WhenTests` | Descendant matching and `exact`; `all`, `any` and `not`; tier and grade comparisons; `has` read before the fold; a compound row's intersected permissions | A descendant missed; `has` read after the fold |
| `SupersedeTests` | A superseding row removes the named rows' effects only for the entities it matches; a cycle is a load error; a component brought by a third row stays | A veto used in place of supersession |
| `ElementSetTests` | Shares from `visual-rows.json` ranks; equal ranks broken by the declared precedence, never by tag order; the rider factor; aliases (ice to frost); damage-class rows kept out of the shares; the lean gate as a colour share of 0; categorical channels by their declared owner | Argmax restored; tag order deciding a tie |
| `KindScopeTests` | Each of these is a load error: a tier row on a `bulk` parameter; a grade or role row on `shape`, `bulk` or `structure`; tier on the `structure` of a component that is neither `rung` nor mid or close; any presentation row on `hitBearing`. A grade row on `flair` loads. | The kind check removed |
| `PurposeInterfaceTests` | A `purpose:` row on a non-interface parameter is refused; a family that does not implement its interface is refused alone; a family version change without its migration is refused | An interface gap that switches off a global row |
| `ProvenanceTests` | The sentence for a typed fixture entity; every token classified or listed | A dropped token |
| `IdentityTests` | An empty catalog gives `Identity` true and adds no `mods` segment | A segment written at identity |
| `SeedTests` | `Seed` equals `StableSeed` bit for bit over a corpus of IDs and ranges | A changed hash |
| `DeterminismTests` | Equal hashes across two processes and across 1 and 8 threads | |

### 3.5 Wired once into each domain

Each domain gets one adapter. The adapter declares its components from its own rows, builds `EntityFacts` from its inputs, calls `Stack.Resolve` once, applies the result, and does the projection itself. No mechanism is wired separately. People, armor and held items receive the catalog through `LookContext.Mods` (VS2m).

| Domain | Adapter (new) | Called from | Facts from | Components from | What it replaces | Inert check |
|---|---|---|---|---|---|---|
| Creatures | `G/scripts/body/BodyStack.cs` | `BodyResolver.Execute`, after the template is chosen, under `Systemic` | `EnemyDefinition`: tags, `PresentationTags`, ability IDs, name, narrative, category, tier | The plan, the species template and permutation, `designs` | Under `Systemic`: `Additive`, the palette lean, the colour word and jitter, `ApplyTierProportion`, `PickCount`'s tier term, `TierGlow`, `ApplyScaleBones`, `SetPart`, `RemoveTagged`. `Legacy` keeps them until VS11. | `Legacy` unchanged: `bodies` and `bodies-all` equal W0's SHA-256, T17 (`EnemyPoseGoldenTests`), `BodyResolverTests`. The equivalence harness of §3.6 passes its three checks. |
| People | `G/src/Game1.Core/Looks/RaceStack.cs` | `RaceTree.Compose`; `PeopleKit.BaseRecipe` through `BodyResolver.ResolveRow`, which gains a person-facts argument | `NpcFacts` and `PlayerLook`: tags, role, climate, race and its ancestry | G, the race block, `designs` | `RaceTree.Merge`'s replace semantics (now operations); the climate pick (now a weight); `stepBonus` (now a descriptor row) | Every `[peoplehash]` line equal to `SP/w13/appendixB/JC4.peoplehash`; the Planoman inertness fixture `tests/Game1.Core.Tests/fixtures/rev2-base-rows.json` holds |
| Armor | `G/src/Game1.Core/Looks/Layers/LayerStack.cs` | `StrataPlacer` (the layered composer), `GearLayersCatalog` | The item (tags, tier, material token, weight, enchantments, rarity and quality) and the wearer (race, role) | Archetypes per stratum and slot; idioms; designs brought in on host words | `Archetype.AtWeight` and `Overlay`; outfit overrides; `TagDetails`; idiom hosts by asset | The toy and AR3 `armor-dump` sentences byte-equal; `[peoplehash]` legacy lines equal (T84) |
| Held | `G/src/Game1.Core/Looks/Held/HeldStack.cs` | `HeldGrammar.Compose` | The item (subtype, tier, tags, effect tags, lent elements, material, rarity and quality) and the holder's role | Chassis slots and kinds; designs brought in on host words | `TraitsOf` with its claims, scales and modules; the form factor; the point law's overwrite; the ornament motif pick; the sign being the only element read | The typed sentences of `iron_shortsword`, `steel_longsword` and `blood_reaver` byte-equal; T97 |
| Effects (VS10) | `G/scripts/VfxStack.cs` | `SkillGrammar.Derive`, `VfxDirector`, the enemy strike path | Skill fields, look tags, the body's element set | Gesture binds by role | `ApplyTagModifiers`; `VfxDirector.ElementTags`; `DeclaredElement`; enemy strikes taking their element from ability tags | `ATTACKFX_DUMP`, `SKILLFX_DUMP` and `PG_SELFTEST` byte-equal at `Legacy` |

### 3.6 Identity first, then rows, then switches

Where the stack goes in depends on whether the game draws the domain today:
- **Creatures and effects** are drawn today, so they take the strangler pattern that `GearPath` and `HeldPath` proved. `Legacy` is today's code and stays untouched. `Systemic` is the stack.
- **People** have one path. The stack is wired into it directly. Planoman must stay byte-equal, and race lines may move with recorded reasons, as the lane-C gates allowed. That is safe because no non-Planoman body is in play while `PEOPLE_RACE` is unset (a kept gate).
- **Armor and held items** are wired into the `Layered` and `Composed` paths, which the game does not use until AR8 and WE9.

Every wiring then runs in four steps, and each step has its own check:
1. **Inert.** Wire the adapter. With an empty catalog every golden, sentence and key is byte-equal, and `Legacy` is untouched.
2. **Mechanisms become rows.** Each existing mechanism is written as rows that carry today's constants: the ladder, the lexicon, the lean constants, `tierGlow`, the weight rows, the traits, the descriptor rows.
   - **The equivalence harness (creatures and effects).**
     - It runs the `Systemic` code path in a test-only configuration, `Equivalent`, which no game setting can select.
     - `Equivalent` switches on two legacy behaviours, route 1's immunity and hosts by part ID, and loads the legacy-equivalent catalog.
     - That catalog is a test fixture. It may hold migration-only rows (VAS §4.14) for what the normative rows cannot say: the signed `tierDelta` law, part-ID selectors and the derived routes' tier bulk. The palette pass needs none: its stages, the `toward`, the floor and the word blend reproduce it (VAS §4.3).
   - **Its three checks:**
     1. **Identity.** With an empty catalog everything is byte-equal.
     2. **Per mechanism.** Over F1-F18, the derived-route fixtures where the mechanisms run, `Equivalent`'s recipe texts (with any `mods` segment stripped) equal `Legacy`'s, number by number, each within one unit of its canonical precision (`Canon.Num`, 1e-5). Equal recipe texts imply equal meshes, because the mesher is a function of the recipe. Where a number differs by that one unit (single-precision `MathF` against the fold's double), the fixture is listed, and its mesh is compared within the mesher's vertex tolerance instead of by bytes.
     3. **The diff table.** Any mechanism that even migration rows cannot express is a row of a recorded diff table, with its reason. It should be empty, and each entry is a decision.
   - A larger difference is a defect in the row or the fold, never a reason to re-baseline.
   - The 16 shipped species are not judged by this harness. Route 1 runs none of these mechanisms, so it is trivially equal there. They are judged by the fitter's residuals at their real facts (§4.1).
   - **People, armor and held items** have no `Legacy` twin of the stack. Their check is the inert one, plus the re-expressed sentences: byte-equal, or each moved line recorded (§3.5).
3. **Changes that alter looks** stay off the game's path. Examples are hosts by role and host word, R7, tier as quality, new element effects, and permutations judged by thresholds.
   - For creatures and effects they apply only under `Systemic`.
   - For armor and held items they apply only on the unused paths.
   - For people, race lines may move with recorded reasons. Planoman's never move.
   - **The data of a converted creature species.** Until the flip, a shipped species' old row stays in its file, read-only, as `Legacy`'s input. Its template and permutation are `Systemic`'s input. That duplicate is migration state, counted by the conformance audit (VAS §7.5), and VS11 deletes it.
4. **The flip** (VS11, AR8, WE9). The default changes by a recorded decision, with a before-and-after page and the goldens re-baselined with their reasons (VAS §8.3). VS11 runs only when no template finding is open (§4.1), and it deletes the `Legacy` creature and effect code, the migration-only rows and the old species rows.

---

## 4. The conversions

### 4.1 The method

1. **Re-express in two levels, and finish at the second.**
   - **Level A, frame-relative, is an interim step.** An absolute part becomes the same part kind written in its host's frame and units, tagged with its purpose and role. It keeps the look within the canonical precision and satisfies R3 and R8, so proportion handles carry the part with its host. The template engine's identity check runs at this level (VS4b).
   - **Level B, from L1 families, is the done state.** Every part, body parts included, becomes an instance of a design family: a torso with its girth curve, a leg with its joint shapes and stance style, a horn with length, curl, sweep, taper and ridge count. Level B is not exact, and it is measured against the frozen thresholds. A task whose done-when is a re-expressed species is done only at Level B.
2. **Generic part parameters.** The substrate exposes parameters for every part kind, so any tagged part can be modified at L1 before a bespoke family exists:
   - loft: length, girth, tip taper, curl, twist;
   - blob: radii scale, exponent;
   - slab: extent, bevel;
   - generators: count, length, spread, splay.
3. **The base member defines the template.** In each family, one shipped species is the base member.
   - The fitter subtracts every baked scope at that species' own facts (item 4). What remains becomes the template's family choices, rows and handles.
   - The plan holds the skeleton once, and the species template adds only species rows and components. That is VAS §4.3's one base: the template is "plan plus identity", never a second copy of the geometry.
   - The other members become permutations: handles, presence and relative part parameters, named by their words.
4. **The fitter.**
   - It is a headless tool, `G/tests/Game1.Visual.Tests/Headless/Program.Fit.cs`, registered like the people modes. It has two modes, `measure` (VS4b) and `fit` (VS6w). It is a migration tool and never runs in the game.
   - **It fits only the residual.** It first evaluates the full scope library, every baked scope, at each shipped species' own facts: its template, category ladder, tier, grade, abilities, nouns, elements and seed. It fits only what remains into the permutation. So a hand-made fire look on `inferno_drake`, or the tier look already authored into `wolf_elder`'s row, is never applied twice.
   - Where a scope adds what the shipped row lacks (a category ladder rung on a T4 species, for example), the fitter proposes a template-scope row, a species ladder or a veto, and lists it for the flip decision.
   - **It measures, rung by rung:**
     - far: the silhouette IoU at front, side and three-quarter views;
     - shape: the mean and maximum surface distance as a fraction of body height;
     - mid: the ΔE per palette role;
     - close: the component count per purpose, and the detail density.
5. **The thresholds are frozen before any fit.**
   - The `measure` mode computes them on `Legacy` meshes from a stated basis, before VS6w fits anything. On each metric, a residual must be below one third of the measured distance between a family's base member and its farthest member (for the wolf, `wolf_grey` against `wolf_dire`). The close-rung counts must match within a tolerance frozen with them.
   - The races use the same basis, measured between Planoman and the nearest other race (VS8p).
   - The thresholds and their basis are shown to the owner at CP1.
6. **Match or beat.**
   - Base members pass the thresholds outright.
   - A permutation outside a threshold is a template finding: a missing handle, component or family. The fix is a system change, never per-row numbers. VS6w allows at most one finding per family. More is a template defect, fixed before CP1.
   - A template finding blocks that species' flip (VS11) until the template gains what it lacks and the rebuild matches or beats the shipped look. Accepting a loss is the owner's decision, per finding, with before-and-after pictures.
   - The look page shows shipped and re-expressed side by side, and CP1 or J2 judges them.
7. **Port the generators that wrote the literals.** Several people features were produced by scratch scripts from parameters:
   - `SP/w15/rev3/gen.py` and `feat.py` (revision-3 features);
   - `SP/w19/LC10fix/kit_edit3.py` with `params.v15.json` (the angel wing);
   - `SP/w19/LC7/lc7.py` (the Arval ridge plates at equal arc length along the head's mid-plane outline, and the dome).

   They move into the system as design families, and their parameter files become the family's parameters. A port is done when its regenerated parts equal today's literals within the print precision. Only then are the literals deleted.

### 4.2 The 16 creature species

| Family template | Plan | Base member | Permutations (by their words) | Element looks moved to rows | Notes |
|---|---|---|---|---|---|
| wolf | quadruped | `wolf_grey` (T1) | `dire` (`wolf_dire`, T2), `elder` (`wolf_elder`, T3) | none | Dire's collar, brow, toes and mane radials become wolf components with base presence 0. Dire's bulk is the dire permutation's (a `bulk` handle, permutation scope), never tier's. Mane, ruff and crest are presence plus parameters. The frost-beast-with-mane pair is the first pair row (VS6w). |
| beetle | multipod6 | `beetle_brown` (T1) | `armored` (`beetle_armored`, T2), `titan` (`beetle_titan`, T4) | fire, through the drill fixture only | The `shell` part publishes the `dorsal` and `upper-body` regions and the `dorsal` host word, so a fire beetle's embers land (the audit's zero-embers case). `horns.crescent`, a copy of beetle_titan's horn, becomes the beetle-owned family `horn.lyre`, per the horn rule. |
| slime | blob | `slime_green` (T1) | `acid` (`slime_acid`, T2), `crystal` (`slime_crystal`, T3) | poison and crystal, where the name words resolve to an element row | The word "Crystal" both selects the permutation and resolves to the crystal element. Both apply, and the fitter subtracts the element's rows. `slime_crystal`'s `beak` part keeps its own name (VAS §3.6). |
| golem | biped (heavy stance) | `golem_stone` (T3) | `crystal` (`golem_crystal`, T4) | crystal or earth | Whether golem_crystal's crystals share `crystal.accretion` is decided by the duplicate lint and the look page in VS8c. Gait overrides (stride 0.34, duty 0.7) become multipliers. |
| wraith | biped | `void_wraith` (T4) | none | void, shadow | |
| archon | biped | `void_archon` (T4) | none | void | |
| entity | biped | `entity_primordial` (T4) | none | chaos, arcane | |
| titan | biped | `storm_titan` (T4) | none | lightning | The `storm` and `cloud` nouns that are dead today are re-pointed or removed |
| drake | dragon | `inferno_drake` (T3) | none | fire | `wings.membrane`, a scaled copy of the drake's wing, becomes the drake-owned family `wing.membrane`, open to others only by declaration. The dragon neck's `scaleBones` becomes a role multiplier. |

None of the nine base members is byte-equal under `Systemic` any more. Their parts come from L1 families (Level B), and tier, grade and ladder rows apply at their real tiers: `golem_stone` at T3; `void_wraith`, `void_archon`, `entity_primordial` and `storm_titan` at T4. Each is judged by the fitter's residuals at its own facts against the frozen thresholds. So are the seven permutations: `wolf_dire`, `wolf_elder`, `beetle_armored`, `beetle_titan`, `slime_acid`, `slime_crystal` and `golem_crystal`. The baseline is each species' current recipe and mesh hash and its BodyLab pictures.

The shipped hostiles carry rarity and behaviour words (`common`, `rare`, `boss`, `mythical`, `passive`, `aggressive`). Whether these drive the grade and descriptor scopes on creatures is VAS §9.4's open point. Until it is decided they are classified "ignored, pending the owner", and listed.

### 4.3 The four races (Planoman is G)

| Race | Body and proportions | Head | Features (design families) | Tones | Ported generator |
|---|---|---|---|---|---|
| Planoman | G itself, the identity. Its skeleton is the root. Its 12 parts become G's body-part families (torso, neck, head, arm, leg, hand, foot), whose bases are G's parts, so they regenerate byte-equal. | Three root heads as rows on G's head family | Hair and beards, already relative | The root ramp | none; byte-equal by the inertness fixture |
| Versyn | G's skeleton × handles, and G's body-part families with Versyn rows: hip-height ratio 0.971 and arm girth ×1.07-1.14, as the audit measured. Per-`s` curves where the profile differs. Posture degrees kept; `pivotY` becomes the joint `spine.1`. | The Versyn head family: a muzzle section anchored on the head. `long` = `blunt` × 1.22 in length. | A Versyn spike-and-blade cluster family on `gen:clump` and `gen:tines`: crests spined and ridged, with `frilled` = spined × 0.7 length, the cheek, trailers. A Versyn digit-row family: 3 toes plus a heel spur, with claw caps. | Base hue on the shared ramp | `SP/w15/rev3/gen.py`, `feat.py` |
| Arval | G × handles: hip-height 0.903, torso `a` ×1.27-1.52, arm ×1.21-1.31 | The Arval head family, a change of the head design, with LC7's dome as its cranium section, written in head radii. Head handles as rows on G's head base (measured at ×[1.085, 0.868, 1.266]). Eyes and jaw placed by head-surface position. | The ridge: an Arval family on the path repeat along the head's mid-plane outline; `double` is a split permutation. An Arval ear family (swept, short). | Base hue on the shared ramp | `SP/w19/LC7/lc7.py` (the ridge and the dome) |
| Nerrus | G × handles, for example hand ×1.31 | Rows on G's head family | The crowns (circlet, spire, visor): a Nerrus blade-cluster family. A Nerrus digit-row family (toe blocks and nails). Ear fins. | Accent = skin + a value offset; LC8's nudge becomes the offset | `SP/w15/rev3/gen.py`, `feat.py` |
| Solteria | G × handles: hip-height 1.039, arm ×0.86-0.90, leg girth ×0.82-0.89 | Rows on G's head family | The Solteria wing family from `params.v15.json` (the five feather groups and the membranes), on the shared membrane substrate; the energy-membrane film is the shared L3 surface. Fins and veil fronds: a Solteria blade-cluster family. A Solteria ear family (long, short), which shares one family with the Arval ear only if the duplicate lint confirms the same design. A Solteria digit-row family. | Base hue on the shared ramp; the membrane from the material | `SP/w19/LC10fix/kit_edit3.py`, `mkparams.py`, `params.v15.json` |

The derived values are computed:
- hit radius by `RaceTree.HitRadius`;
- hit height from the composed crown;
- rest leg by the D108 rig solve;
- stature by D98's rule;
- feature apex from feature bounds;
- `gearScale` as the composed deltoid breadth over Planoman's.

The stored values become test expectations. That keeps T39, and the owner's stored Solteria unfurled hitboxes (0.78, 0.80, 0.84; D196) stay a gate that the derived spread must meet.

Race weights become relative and are normalised at load. The lab's per-race rung tables (`PeopleLab.Races.cs:80-97`) move to data.

### 4.4 Armor outfits

| Piece | Becomes |
|---|---|
| The 8 strata | The root template over the published body field, unchanged |
| The 51 shared archetypes and 7 people-only ones | L1 design families of purpose `shell`, `patch`, `cop`, `lames`, `hang`, `head-shell`, `band`, `strap` or `drape`. The people-only ones are owned by their people, per the horn rule. |
| `byWeight` rows | One base row plus weight-scope rows on `bulk` parameters (crown, coverage spans, thickness). A weight's material switch becomes a material-scope choice. |
| Outfits | L2 templates per slot and family, picked through the subtype map (`subtypeFamily`, `familyFor`, `subtypeWeight`; every fallback is a notice): archetypes per stratum, coverage, plies. Steps become tier presence rows (`atTier:N`) on `rung` components inside the envelope. Variants become permutations, named by words or `hashPicked` by the item's identity hash at the template pick, outside the fold, never seed jitter. There is no absolute geometry. |
| Idioms | L3 combinations hosted by role, kind or stratum. Their `sil3` and `sig4` asset entries become L2 presence rows by tier (VAS §2.3). |
| Trim kits, modules, tier law, finish, surfaces | L3, unchanged |
| `tagDetails` | Descriptor-scope rows at any layer, bounded by parameter ranges and kinds, not by the three-row cap |
| People fits | Species-scope rules: keep-outs, substitutes, reseat, dress. Descendants inherit them. The conformal rule K1 needs nothing. `gearScale` is derived. |
| Element on worn gear | Element rows: a facet law on edges (L1), rime or scorch brought in on host words such as `collar` and `rim` (L2), ink and finish leans (L3). Flair stays player-only. |

The heavy chest, its helmet, gauntlets and leggings (old AR3a and AR3b) are authored in phase 0 as one batch with no geometry override, so they already conform. Request AR/data-1's worn straps and hinge rivets are part of it. Every remaining outfit and the four people fits are one content batch after CP1 (VS8a). The rows are written once, against archetypes that AR1a already typed.

### 4.5 Weapon classes

| Piece | Becomes |
|---|---|
| Chassis (bladed, hafted, pole, limbed, board) | Root templates, unchanged. Each declares its slot-box handles with an identity base. |
| Class rows (boxes, hands, styles, signatures) | Derived templates, picked through the held subtype map. Their boxes are rows on the chassis's box handles. |
| Forms | Permutations. The business-end factor becomes a form-scope multiplier. A form's kinds become presence on exclusive candidates. |
| Kinds | L1 design families. A kind of one purpose and design is shared across chassis only where the design matches: the end cap (pommel, butt, ferrule, knob) and the shaft core (grip, haft, pole shaft, arrow shaft). Shared kinds live in `weapon-parts-shared.json`. |
| The ladder and signatures | Tier presence on exclusive candidates (`atTier:N`); the T4 signature is an exclusive group |
| Traits | Descriptor-scope rows targeted by purpose, so one row reaches every chassis |
| The point and section law | Tier multipliers on the kind's own profile, so a leaf blade stays a leaf at every tier. WEdata2's `w.pointStart` rows are the baseline the relative law starts from, and a kind with its own start (the needle) keeps it, as T66's recorded decision says. |
| Sign, ornament, finish, flair | L3. Motif lists become base weights that rows add to. The cartouche radius becomes a fraction of host width. |
| Element | Element rows at every layer: a facet law on edges and points; accretion brought in on the `guard` and `tip` host words; colour, ink and finish leans; motif weights. Flair stays player-only. |

### 4.6 Shared by purpose: now, later, never

| When | What is unified | Why only then |
|---|---|---|
| Before CP1 | One element row set, with classes and a precedence, across creatures, held items and armor. One tier scope with per-target laws (the creature bulk terms retired). One grade vocabulary and law. One material colour table (`lexicon.colourWords` reads `material-palette.json`). `crystal.accretion`, one shared family brought in on any host by host word (creature crystal growth, guard and rim rime). The path-repeat generator (FW3a's rim repeat, generalised to body paths). The body field and the host vocabulary. | The drills need them |
| After CP1 | The strand generator, with its families shared only where the lint confirms the design (armor `a.fringe`, creature mane, ruff and `ghost.fringe`, hair and beards). The spike-cluster substrate for people features, with one family per people. The digit-row generator, with one family per people and species. The ear generator; the Arval and Solteria ears share a family only if the lint confirms it. The energy-membrane film as a shared L3 surface that creature wings may adopt, while wing families stay per species. Creature finish from the shared `finish` and `pbr` rows. The shaft-core and end-cap generators across chassis, with families shared where the design matches. Motion words and tempo archetypes as rows. | They ride on the batches and change looks behind the switches |
| Not yet | A conformal plate on creatures needs a creature `t_out` field. The held over law and the armor strata are one law with two implementations; they unify when a third user appears. | No user needs them before Final |
| Owner decision | Humanoid enemies on the people kit (VAS §9.1) | It changes enemy looks |
| Never | Horn families (per species, on one horn generator), and the name-only pairs of VAS §3.6 | Different designs |

### 4.7 The scope library (VS5)

- **Element rows.** One row set for each **presentation** element in `visual-rows.json`, each reaching L1, L2 and L3 in the creature, held and armor domains:
  - **L1:** facet, serration and ripple laws on the interface parameters of the edge, point, spike-cluster and strand purposes, read from the element's shape word;
  - **L2:** accretion, film and fringe designs brought in by presence on host words, chosen by the element's sibling word (crystal, flame, drip, rot and so on). No template declares them (VAS §4.4);
  - **L3:** a hue `toward` and a saturation floor in the element stage, emission on the eye, glow and hum roles, ink and finish leans, and motif weights. Neutral and emissive swatches inherit the element hue as their base.

  The rows start from the creature lean constants that VS3c moved, and VS8c refines them against the shipped elemental species. The **damage-class** rows (physical, slashing, piercing, crushing) get effect rows only.
- **Pairs.** VS5 writes none. The one reference pair, a frost beast with a mane (`category` × `element`, `has: {purpose: mane}`), puts frost tips on the mane strands and supersedes the frost accretion row; VS6w writes it. More pairs are added only where a catalog review asks for them, at the most general scope that is true, and the lint "generalise this row?" watches species pairs.
- **Tier.**
  - Quality rows on every route: detail density, tip sharpness, glow, polish and elaboration, with the laws `tierQ` and `atTier`.
  - The far-rung bracket: profile sharpness, `rung` components inside the envelope, rim and glow (VAS §2.6).
  - Gear keeps `TierQuality` as its evaluator.
  - Creatures lose the `tierModulation` bulk terms. Size growth by tier stays where it is now, in gameplay's `VisualSize`.
- **Grade,** on the `flair` and `detail` kinds only.
  - **The vocabulary.** One vocabulary merges `Rarity.cs` and the `gear-looks.json` rungs with their aliases. `mythical` and `unique` alias `mythic`. Today `Rarity.Rank` has no aliases, so the hostile word `mythical` ranks 0 there.
  - **The law.** The strength `grade` follows the owner's q4 answer: quality first when set, else rarity. Glint is from rung 3.
  - **Swing amplitude.** `weapon-fx.json`'s rarity × quality product moves onto that law behind `StackMode` (VS10).
- **Material.** The one material table, which is also the base of gear albedo. Creature colour words become `word`-stage blends toward its swatches.
- **Role.** The villager mute as rows: role-stage ×0.55 and a cap at 0.45, emission ×0, flair presence ×0. The veteran step +1, as a descriptor row.
- **Descriptors.** The descriptor vocabulary's first rows: the shipped hostile and NPC tags that should move a look, each mapped to rows, a handle or an alias. Every other shipped tag is classified "ignored", with its reason, so drill 7.1 starts with no shipped tag unclassified. Behaviour words such as `aggressive` stay "ignored, pending the owner" (§7, question 3).

---

## 5. The re-planned task list

### 5.1 What replaces what in PGS §14.1

| Old row | New home |
|---|---|
| AR2a, AR2a-fix, AR2b, ARfix2, SC-AR2 | Kept, in phase 0. AR2a and AR2b merge into `a` (AR2-home) before ARfix2, and ARfix2 takes request AR/3. |
| AR3a, AR3b | One content batch, AR3, in phase 0, with no geometry override and with request AR/data-1 |
| AR4h, SC-AR3 | Kept, in phase 0 |
| (new) FW6 | A Foundation joint window in phase 0: the INK table holds a heavy T4 figure |
| AR5a-AR5d, MA | VS8a, one batch; MA's cross-slot checks are VS8a's gates |
| AR6v, AR6a, AR6n, AR6s, SC-AR6, AR6c | VS8a's people-fit half (rules, one batch). AR6a's one kit key (the Arval cranium's `shellWith`) moves into VS8p. |
| AR7a, AR7b, SC-AR7, AR7c | VT1 and VT2, system tuning loops on the catalog |
| AR8 | Kept (the cut-over) |
| GA, GB | Folded into J2 |
| WE2a, SC-WE2a; WE2h, WE4 (done) | Kept, in phase 0. SC-WE2 closes WE2a, WE2h and WE4. |
| WE2b | Split. The code half is VS3w; the data half (the four representatives) is VS6h. |
| WEdata1 | VS6h. Requests WE/data-2 and WE/data-3 go to the new slot WEdata2, in phase 0. |
| WE3a-WE3e, MB | VS8h, one batch |
| WE5, WE6, SC-WE5, WE7 | Kept, after CP1 |
| WE8 | VT1 and VT2 |
| WE9 | Kept (the cut-over) |
| JC4 | Its interrupted real-tree re-check, in phase 0 |
| Lane C | Closed. `c` merges at JH. Race work is VS3p and VS8p. |
| J2 | Split. JH is the early merge home with the switches at `Legacy`. J2 becomes the cut-over gate after the flips. |
| The FW after CP1 (notes N18 and N23, the family looks) | VS9 |
| CP1 | Moved and widened (§5.4) |
| CP2 | Retired. The catalog look pages replace it. |
| I0-I9, J3, J4, Final | Kept, as amended (§5.3, phase 6) |

### 5.2 Where the build resumes

1. **Before anything else:** run `python SP/w19/memo_extract.py && python SP/w19/memo_done.py`, restart the keep-awake, and check `runlock3.py --status`. Once VS0 has written the new build script, `memo_done.py` writes the DONE skip set into it.
2. **Resume in flight, from each `PROGRESS.md`:**
   - JC4's real-tree re-check;
   - AR2a-fix in `a2a` (remove `ZzScratchAr2aFix.cs` first);
   - AR2b in `a2b`;
   - WE2a in `b2a`;
   - FW5w in `fw5w`.
3. **Throwaway:** `a2bx`, a clone of `a2b` that holds the diagnostic `ZzDiagAr2b.cs` (JC4's merge refreshed it), is destroyed after AR2b's gate pre-check. It never merges.
4. **Kept, already done:** AR2a, WE2h and WE4, as checkpointed. AR2a merges into `a` with AR2b at AR2-home, before ARfix2. WE2h and WE4 merge at SC-WE2.
5. **Start at once, in parallel:** VS0, and VS1 in a new sandbox `vs1` cloned from the real tree. VS1 adds new files only.
6. **Record before SC-WE2a:** the T66 needle decision (WEdata2's row).
7. **No longer started:**
   - AR5, AR6, AR7, WE2b, WEdata1, WE3 and WE8 in their per-row form;
   - CP2.
8. **Offer the owner a commit** of FW4 and JC4 before JH, so JH merges onto a committed base. Nothing is committed without the owner's word.

### 5.3 The tasks in order

Hours are S / C / I. Dependencies are noted under each table. Each phase carries a rework line at the base rate, and phases 1-5 carry a line for cold builds and captures.

**Phase 0: close the step in flight (existing IDs, plus the slots its requests go to)**

| Task | Layer | Files | Done when | S | C | I |
|---|---|---|---|---|---|---|
| JC4 (re-check) | Gate | Its list (`SP/w19/JC4/`) | Its interrupted `a`, `b` and `c` checks re-run; its record written | | | 0.5 |
| AR2a-fix | Pipeline | `a2a`: `LayerBuilder.cs`, `NothingFloatsTests.cs` | The review's findings 1-7 closed; the scratch file gone; AR2a's done-when still met | 0.75 | | |
| AR2b | Pipeline | `a2b`: its row | Its row's done-when, except T101's real-record case: the real heavy T4 wants 724 records (`SP/w19/AR2b/gate1.log`), more than FW5's 252 can hold, so that case is carried as a named `Armor=Gate` case until FW6. `a2bx` is destroyed after the gate pre-check. | 1.0 | | |
| AR2-home | Merge | `a2a` and `a2b` into `a` | Both merged into `a`, hash-checked, so AR2a's `WriterAgrees` test is in `a`; `a`'s live sub-sandboxes refreshed | | | 0.5 |
| FW5w, FW5 | Tier law; data layout; pipeline; lab | `fw5w`: notes N19-N22 | Its row. It is merged into the real tree and refreshed into `a`, `b` and every live sub-sandbox. | 2.5 | | |
| FW6 | Data layout (a Foundation joint window) | `InkRegions.cs`; the detail shaders' INK block; `gear-details.json` `budgets.inkRegionsPerLook`; `InkRegionsTests`, `PeopleShaderSourceTests` | The heavy T4 figure's records fit with no ornament step. It tries, in order, one record per distinct drawing (deduplicated by kind, variant and tier), then per-piece tables. Both stay inside the byte index, with FW5's probe and uniform-size check. If neither fits, the 16-bit index is note N19's owner question, put on CP1 with the numbers, and T101's case stays a named gate case. | 2.5 | | |
| ARfix2 | Pipeline | `a`: `LookRecipe.cs`, `StrataPlacer.cs` | Request AR/2: `LayerBuilderTests.WriterAgrees` green at SC-AR2. Request AR/3: an upper stratum clears the lower assets' proud face relief (the robe over the plate's flutes on T95's fixture). | 1.25 | | |
| SC-AR2 | Close | `a` | Its row | 0.5 | | |
| WEdata2 | Data slot | `b`: `gear-details.weapons.json` (its owner globs written) | Request WE/data-2: the T1 grind and plain wrap are INK. Request WE/data-3's change 1: `w.pointStart` as the request gives it. WE/data-3's change 2 is decided as WE2a recommended: T66's "T4 ≤ 0.6 × T1" binds the tier's standard point law, and a point kind with its own start (the needle) holds "sharper at every step" and its tip width's narrowing. That matches VAS's rule that tier acts relative to a kind's own profile. `b2a` is refreshed. | | 0.5 | |
| WE2a, SC-WE2a | Pipeline | `b2a`; `b` | WE2a's row for `sword_1h`: every T1 build with no notice, and `TierSharpensThePoint` green; SC-WE2a | 1.25 | | |
| AR4h | Tools | Its row | Its row: the sets, the metrics, the mail readability row, the noon, dusk and night strip | 1.5 | | |
| AR3 | L2 content | The heavy rows of `gear-outfits-{chest,head,hands,legs}.json`, the worn-strap and hinge-rivet calls in `gear-details.armor.json`, and their four test files | AR3a's and AR3b's done-when, with T44's one-off count 0. Request AR/data-1: every enclosing plate shows how it is worn (T56). The great helm's rim rows are captured after FW5 (note N20). | | 1.5 | |
| SC-AR3, SC-WE2 | Close and capture | `a`; `b` | `slice-armor` and `slice-held` captured, the heavy T4 after FW6. SC-WE2 merges WE2a, WE2h and WE4; WE2b is no longer part of it. | 1.25 | | |
| Rework | | | One loop per three tasks at 0.75 h | 3.0 | | |

Dependencies:
- AR2a-fix and AR2b run in parallel, then AR2-home, then ARfix2, then SC-AR2.
- AR3 and AR4h run in parallel after SC-AR2. SC-AR3 closes them, its heavy T4 capture after FW6.
- WEdata2, then WE2a's final checks, then SC-WE2a, then SC-WE2.
- FW5, then FW6, in parallel with the armor chain.

**Phases 1-4: to CP1**

| Task | Layer | Files | Done when | S | C | I |
|---|---|---|---|---|---|---|
| VS0 | Machinery | `SP/w19/content_tree_check.py` (the exact names `visual-designs.json` and `creature-bodies.json`, the families `visual-modifiers*` and `creature-species-*` as system config, each with `--self-test` fixtures); `gen_owners.py` (reads this plan's §5.3 Files column); `owners/tracks.json` (a VS track); the new build script, which reuses the memo labels and the DONE skip set | The content-tree check is green on VS1's file list, and red on a fixture hostile file and on every content tree. Every VS, JH and VT task has globs. A dry run of the script replays the DONE set. | 1.5 | | |
| VS1 | The stack | `G/src/Game1.Core/Looks/Modifiers/*.cs` (new, `Seed.cs` and the attachment record among them); `M/Definitions.JSON/visual-designs.json` (purposes with their interfaces, the host vocabulary, fallback families), `visual-modifiers.json` (the grade and descriptor vocabularies, towardMax, the rider factor), `visual-modifiers-elements.json` (no rows yet); `visual-rows.json` (each row's class, the element precedence); `VisualRows.cs` (`ResolveSet` added; `Resolve` untouched); `G/tests/Game1.Core.Tests/Modifiers/*.cs`; `SP/w19/VS1/API.md` | §3.3-§3.4 green, and each class red on its fixture or mutation. The content-tree check holds. No other file in the tree changes. | 8.0 | | |
| VS1r | Review | `API.md` against VAS §4 | Independent review. Its findings are fixed by VS1, then the API is frozen. | 0.75 | | |
| JH | Merge | `sandbox.py merge` of `a`, `b`, `c` and `vs1` into the real tree, each dry-run first into a scratch clone | Every dry run passes its base check. The tracks' sandboxes then retire, and later tasks clone from the real tree. With the switches at `Legacy`: `[peoplehash]` equal to `JC4.peoplehash` (T84); `bodies`, `bodies-all` and the trace arms equal W0; the parity `FINAL 8f2e12f7e27871ca` unmoved; both suites unfiltered, with the parked gate cases named; the content tree; `owners_lint.py`; every live sandbox refreshed. PGS §14.1.2.4's ownership table ends here, and VS0's per-task globs replace it. Sized from JC4's observed cost: one 8-file merge and its re-check ran past 90 minutes over three attempts. | | | 3.5 |
| VS2m | The catalog carrier | `Looks/LookContext.cs` (a `Mods` property, `ModifierCatalog?`, carried by `AsPlayer` and `WithPaths`); `PeopleLibrary.cs` (`Context` loads it); `PeopleLab.cs`; `LookRecipe.cs` (the `mods` segment of `MeshText`); `PeopleCacheKey.cs` (the registry gains `visual-designs.json` and `visual-modifiers*.json`); tests | A context built by `PeopleLibrary.Context`, and its `AsPlayer` copy, both carry the catalog, and a test fails if `AsPlayer` drops it. With an empty catalog every `[peoplehash]` line equals `JC4.peoplehash`. Editing one shared family's base moves the people key (a T27-style test). | 0.75 | | |
| VS2 | Body field and host vocabulary | `scripts/body/BodyGeometry.cs` (the field, the host-vocabulary map, projection); `scripts/people/AssetField.cs` (the field, the host-vocabulary map, projection), `LayerBuilder.cs` (reads the field; `LandmarkTable` and `LandmarkSeat` deleted); tests | Creature bodies and people publish roles, landmarks, regions, surfaces, sockets and every host word, derived from built geometry. An attachment by (role or host word, latitude, longitude, depth fraction) lands on its host surface on every plan and every people. A body that lacks the host prints "no host". The `armor-dump` sentences on Planoman are unchanged within precision, or each moved anchor is listed with its reason. | 3.5 | | |
| VS3c | Creature wiring | `scripts/body/BodyResolver.cs`, `BodyConfig.cs`, `BodyLibrary.cs` (the `configHash` gains the new files), `BodyRecipe.cs` (provenance in `Derivation`, no `mods` segment), `BodyStack.cs` (new), `BodyShaders.cs` (constants); `creature-bodies.json`; `visual-modifiers-creatures.json`; `StackMode.cs`; the `Equivalent` configuration and the legacy-equivalent fixture catalog; tests | `Legacy` is byte-equal throughout. The equivalence harness passes its three checks (§3.6). The five plan defaults own their skeletons and default parts (the `from` inversion), byte-equal on every derived fixture in both modes. Under `Systemic` every route runs the stack, and a module that placed nothing is a notice. `ResolveRow` takes person facts, and with none it is byte-equal. | 5.5 | | |
| VS3h | Held wiring | `Looks/Held/*.cs`, `HeldStack.cs` (new), `HeldGrammar.cs` (publishes the held host words: guard, tip, edge, rim, base), `WeaponPartsConfig.cs` (kinds shared by purpose; `weapon-parts-shared.json` special-cased), `WeaponModelLook.cs` (no legacy-family gate), `NpcLook.Held.cs`, `HeldBuilder.cs` (material roles); `weapon-parts-bladed.json` (traits become rows in `visual-modifiers-held.json`); `weapon-parts-shared.json` (new); tests | Inert: the three sentences byte-equal. Then the point law acts relative to the kind's own profile, on the `Composed` path only, starting from WEdata2's rows; the sentences are re-typed and each moved line recorded, and no game byte moves. A form that names a missing kind refuses only itself. One trait row reaches a fixture kind on a second chassis by purpose. A fixture family lands on a held host word. | 4.5 | | |
| VS3w | Held builder (WE2b's code half) | `scripts/people/HeldBuilder.cs`, `DetailBuilder.Weapons.cs` (WE2b's fixes; the `sign` focus kind's emitter, D185; the buckler's enarmes as a `strap` loop keyed by the forearm's `t_out` step, D184; the axe's `edgeCover` sheath); `tests/Game1.Visual.Tests/HeldRepresentativesTests.cs` (new), `WeaponModelsTests.cs` (new: T6 amended, `Held=Gate`) | On fixture rows: the sign kind composes every shape word with no notice; T70's mesh half (`FocusFollowsTheProfile`) is green; T93's shipped half is written as a joint case for J2; T6 is typed | 2.0 | | |
| VS3a | Armor wiring | `Looks/Layers/*.cs`, `LayerStack.cs` (new), `GearLook.cs`; `LookRecipe.cs` (`LookOutfit.LayerPlacementOf`, after VS2m); `gear-layers.json` (`byWeight` as weight rows); `gear-details.armor.json` (idiom hosts by role, kind and stratum); `visual-modifiers-armor.json` (`tagDetails` as descriptor rows); `LayerBuilder.cs` (hang spans, `kinds{}` defaults, Q7 `length`); tests | Inert, then re-expressed: the toy and AR3 `armor-dump` sentences byte-equal, or each moved line listed and recorded. A layered-only family composes with no revision-3 family. A fixture frost row moves a value on the toy figure at L1, L2 and L3. | 4.0 | 0.75 | |
| VS3p | People wiring | `RaceTree.cs` (operations), `RaceStack.cs` (new), `KitCatalog.cs` (the race operation form; generators accepted in `add`), `PeopleKit.cs`, `PieceBuilder.cs`, `NpcLook.cs`, `PlayerLook.cs`; tests | Inert: every `[peoplehash]` line equal to `JC4.peoplehash`, and the Planoman fixture holds. A fixture race written with operations composes equal to its replace-form twin. A fixture people derived from Nerrus inherits Nerrus's rows. | 3.0 | | |
| VS4 | L1 design families and substrate (creature side) | `scripts/body/BodyGeometry.cs` (generic part parameters; body-part girth curves and joint shapes; the path repeat on a closed body path; strands along a surface); `creature-bodies.json` `designs`: the body-part families of the quadruped and multipod plans (torso, neck, head with cranium, muzzle and jaw sections, fore and hind legs, paw and foot, tail, the beetle's carapace body and segmented legs), and the wolf's and beetle's appendage families (a horn per species, mane and strand, claw and digit, ear); `visual-designs.json` (`crystal.accretion`, `rime.tips`, `strand.*`, the fallback families); tests | Each body-part family regenerates the part of its first user (wolf_grey's and beetle_brown's parts) within the frozen thresholds, measured at the geometry level and printed. Each appendage family reproduces its first user the same way. Every family implements its purpose interface. A family used outside its owners is a load error. The duplicate lint fires on a fixture. | 6.0 | | |
| VS4b | Creature template engine | `scripts/body/BodyConfig.cs` (parses `designs`, `templates` and `permutations`), `BodyResolver.cs` (the `Systemic` template route; handle operators written like `ApplyTierProportion`'s subtree transforms; hosts and removals by role, region and host word; Level-A part frames; designs brought in by presence adds); `Headless/Program.Fit.cs` (new, the `measure` mode); the frozen threshold config; tests | An identity permutation of `wolf_grey` at Level A rebuilds `Legacy`'s mesh. A fire beetle's embers land on its `dorsal` region. The `measure` mode prints the far, shape, mid and close metrics (§4.1) for every shipped species on `Legacy` meshes, and the thresholds are computed from the stated basis and frozen before VS6w fits anything. | 4.25 | | |
| VS4g | Shared families on gear | `scripts/people/DesignHost.cs` (new: expands a `visual-designs.json` family, generator plus template in normalised units, on a published held or armor host word, anchor or region), with small call hooks in `HeldBuilder.cs` and `LayerBuilder.cs`; tests | One row lands `crystal.accretion` on a sword's guard and tips, a toy chest's collar and a wolf's dorsal region, with nothing declared on any template (VAS §4.4). Nothing floats on any of them. | 2.5 | | |
| VS5 | The scope library | `visual-modifiers.json`, `visual-modifiers-elements.json` (§4.7); `Rarity.cs`, `GradeRung.cs`; the creature colour words moved to the material table; the descriptor vocabulary's first rows | Every presentation element has rows that reach L1, L2 and L3 in the creature, held and armor domains, checked once VS3a, VS3h, VS4 and VS4g have landed. Damage-class rows reach effects only. A tier row on a `bulk` parameter and a grade row on a `structure` parameter are typed load errors. There is one grade vocabulary (`mythical` ranks). The creature lean constants exist once, in the shared element rows. Every shipped tag is classified. | 1.5 | 3.5 | |
| VS6w | Wolf and beetle families; the fit | `creature-species-wolves.json`, `-beetles.json` (templates and permutations beside the old rows, which `Legacy` keeps reading; permutations named by their words); `Headless/Program.Fit.cs` (the `fit` mode); the frost-beast-with-mane pair row; fixtures | The fitter evaluates the full scope library at each species' own facts and fits only the residual (§4.1). Under `Systemic`, `wolf_grey` and `beetle_brown`, their parts from L1 families (Level B), pass the frozen thresholds outright. Of the four measured permutations, at most one per family is a listed template finding. A fixture fits `wolf_elder` with and without the tier rows, and the two permutations differ by exactly the tier contribution. `Legacy` is byte-equal. The residual table and the look page are written. | 2.0 | 2.0 | |
| VS6a | Armor slice through the stack | AR3's rows under VS3a; frost and fire heavy chests as test-fixture items, never content | Heavy T1-T4 through the stack. Each fixture chest differs from the plain one at L1, L2 and L3. The far-rung bracket and envelope checks of VAS §7.2 hold on the heavy outfit. T45, T46 and T86 green. | | 1.0 | |
| VS6h | Held slice | `weapon-parts-shared.json`; `weapon-parts-{hafted,pole,limbed,board}.json` (one representative each: axe, spear, bow, buckler, the data half of the old WE2b, with the staff's `sign` kind for every shape word); the second O37 candidate in `weapon-parts-bladed.json` (old WEdata1) | Each representative builds at V and LOD0-LOD2 with no notice. T63 and T72 printed. The end cap and shaft core are shared across chassis where the design matches. `slice-held` draws both O37 candidates. | | 2.0 | |
| VS7 | Drills, catalog, look page, audit | `G/tests/Game1.Visual.Tests/Drills/*.cs` (new); the JSON fixture-entity loader and its fixtures under the test tree; `Headless/Program.Drills.cs`; catalog sets in `PeopleLab` and `BodyLab`; `tools/catalog_page.py` | Drills 7.1, 7.2 (on the chassis typed so far), 7.4 and 7.5 run headless and deterministically, from data fixtures, and each prints what it measured, rung by rung. The look page builds from one command. | 4.5 | | |
| Rework | | | One loop per three tasks at 0.75 h | 4.75 | | |
| Cold builds and captures | | | 0.15 h per clone; about 0.4 h per capture | | | 4.5 |
| CP1 | Close and page | | §5.4 | | | 2.0 |

Dependencies:
- VS0 and VS1 run from hour 0, in parallel with phase 0. VS1r freezes VS1.
- JH waits for SC-AR3, SC-WE2 and VS1r.
- After JH, VS2m, VS2, VS3c and VS3h run in parallel.
- VS3a follows VS2 and VS2m: it shares `LayerBuilder.cs` with VS2 and `LookRecipe.cs` with VS2m.
- VS3p follows VS3c and VS2m. It is off CP1's path.
- VS3w follows VS3h.
- VS4 and VS4b both follow VS2 and VS3c, and run in parallel with each other. VS4 shares `BodyGeometry.cs` with VS2 and owns the geometry and the family data. VS4b shares `BodyConfig.cs` and `BodyResolver.cs` with VS3c and owns parsing, routing, hosting and the fitter's `measure` mode.
- VS4g follows VS4, VS3a and VS3w.
- VS5 follows VS3c, because the lean constants move once. Its rows are written in parallel with VS4, and its reach check runs when VS3a, VS3h, VS4 and VS4g have landed.
- VS6w follows VS4, VS4b and VS5's rows. VS6a follows VS3a, VS4g and VS5. VS6h follows VS3w, VS4g and VS5.
- VS7's harness runs from JH. Its drills run when VS5, VS6w, VS6a and VS6h are done.
- The wolf and beetle pair row is VS6w's alone. VS5 writes no pair row.

**Phase 5: after CP1**

Content batches never wait. VT1, VT2, VS11, AR8 and WE9 wait for CP1's answers, or for 12 hours after the page is published.

| Task | Layer | Files | Done when | S | C | I |
|---|---|---|---|---|---|---|
| VS8c | The other 10 creature species | `creature-species-{slimes,golems,void,elemental,drake}.json`; `creature-bodies.json` `designs` (the body-part families of the blob, biped and dragon plans); `BodyGeometry.cs` where those families need substrate | Templates and permutations as in §4.2, their parts from L1 families. The fitter fits the residual after the full scope library at each species' facts, so no element is applied twice. Base members pass the frozen thresholds. Template findings are listed, and each blocks that species' flip. A residual table and a look page. | 3.0 | 3.0 | |
| VS8p | The four races | `humanoid-kit.json` (races in the operation form; `designs`: G's body-part families for torso, neck, head sections, arm, leg, hand and foot, and the race families: spike clusters, digit rows, ears, the Arval ridge on the path repeat, the Arval head, the Solteria wing); the ported generators; `FeatureOutline.cs` (Option R called at build time); `RaceTree.cs` (derived values); `LookAssembler.cs` (tone ramps); `PeopleLab.Races.cs` (rungs from data); `Headless/Program.Fit.cs` (the people `measure` mode) | G's parts regenerate from its families byte-equal (the Planoman fixture). Each race's composed body passes thresholds computed from the stated basis before its fit, or is listed. The wing, the ridge and the revision-3 features regenerate equal to today's literals before those literals are deleted. `outline.N` and `cranium.far` are retired. The Arval and Solteria ears share one family only if the duplicate lint confirms it. The derived values equal the stored ones within T39's tolerance, and D196's unfurled hitboxes stay the owner's gate. | 6.5 | 3.0 | |
| VS8a | Armor batch | `gear-outfits-*.json`, `gear-fit-*.json`, the subtype map's rows | Every outfit × weight × tier × variant builds on every people with no notice. The generic gates pass: T44-T47, T50, T55, T58, T86, and the far-rung bracket and envelope. Fits are rules, with the 49 revision-3 replacements collapsed. One look page. | | 4.0 | |
| VS8h | Held batch | `weapon-parts-*.json`, the held subtype map's rows | Every class × form × trait × tier builds. T61, T63-T72, T77, T96, T69, T70 and `DetailModulesShared` pass. One look page. | | 3.5 | |
| WE5, WE6, SC-WE5, WE7 | Pipeline and tools | Their rows | Their rows. WE7's full set feeds the catalog. | 3.5 | | |
| VS9 | L3 shared rows | `gear-details.json` (the detail modules' variants owned as L3 design rows; N18's INK vocabularies as data; N23's surface families; the family looks; the tier endpoints as multipliers); `DetailBuilder*.cs` (style constants into module rows); creature shading reads `finish` and `pbr` under `Systemic`; the strand family shared with hair and `a.fringe` where the lint confirms the design | The done-when of the old post-CP1 FW. Drill 7.4 passes on the strand family. | 3.0 | | |
| VS10 | Effects onto the stack | `VfxStack.cs`; `SkillGrammar.cs`, `VfxDirector.cs`, `DecorGlyphs.cs`; the engine-free half of `VisualSpec.cs` moved into Core; caps into `vfx-limits.json` in report mode; the enemy strike path (`SweepSpec.VisualTags` takes the body's element set) | Under `Legacy`, `ATTACKFX_DUMP`, `SKILLFX_DUMP` and `PG_SELFTEST` are byte-equal. Under `Systemic`, riders fold, a frost wolf's bites draw frost, and the 41 skills still give 41 distinct effects. No cap cuts detail unless a named exception says so. | 3.5 | | |
| VT1, VT2 | System tuning | Rows, families and templates only | The catalog is judged. Every finding lands at one layer or in one scope row. Each change re-renders the users the dependency index lists. T82 (`TuningKeepsDetail`) holds. CP1's aesthetic answers are folded in. | 2.5 | 2.5 | |
| Rework | | | One loop per three tasks at 0.75 h | 4.0 | | |
| Cold builds and captures | | | | | | 4.0 |
| AR8, WE9 | Cut-over | Their rows | Their rows | | | 3.0 |
| VS11 | The flip | `StackMode` defaults to `Systemic`; the `Legacy` creature and effect code, the migration-only rows and the old species rows deleted; the enemy goldens re-baselined | A recorded decision from CP1's answer. It runs only when no template finding is open: each one is closed (the template gained the missing handle, component or family, and the rebuild matches or beats the shipped look) or accepted by the owner, per finding, with before-and-after pictures. A before-and-after page of all 16 species. `bodies`, `bodies-all` and the effect dumps re-baselined, each with its reason. No reference to the deleted code remains (a grep gate). | | | 1.5 |
| J2 | Cut-over gate | | The combined `[peoplehash]` re-baseline, across two processes and 1 against 8 threads, with every moved line explained. Drills 7.1-7.5 green. Every CP1 answer traced. | | | 2.0 |

**Phase 6: integration (kept rows, amended)**

| Task | Amendment | I |
|---|---|---|
| I0 | It also removes `StackMode`, with the switch grep covering it | 2.5 |
| I1-I9, J3, J4, Final | As PGS §14.1.7.2, with these changes. I7: the `roles` set shows villagers muted by the role rows. I9: W6a's fidelity ladder becomes the catalog look page and the drills, and W6b adds the VAS chapters and this plan's as-built record. | 20.5 |
| Rework | One loop per three tasks at 0.75 h | 3.25 |

### 5.4 CP1: where it sits and what it shows

- **When.** CP1 is published when drills 7.1, 7.2, 7.4 and 7.5 pass and the slices exist (SC-AR3, SC-WE2, VS6a, VS6h). That is about **33 hours of critical path** after the resume, and about 97 agent-hours of work: day 4-5 at the fast pace, day 7-10 at the slow one.
- **Why later.** The old CP1 sat about 10-12 hours away and showed two slices. This one shows the system, which the old plan did not build.
- **The build does not wait.** The content batches start as their wiring lands, and only the flips and the tuning loops hold.

| # | Picture | What the owner should look at |
|---|---|---|
| 1 | **The new-wolf drill.** The "Glacier Wolf" fixture at T1-T4, far, mid and close, each with its sentence, and the "Dire Frost Wolf" with its permutation. Beside it, today's result: route 2's copy of `wolf_elder`. The far-rung bracket and the envelope, measured. | One wolf at every tier, more elaborate as it rises and never bulkier, readable as low or high tier at distance, with every tag accounted for |
| 2 | **The element sweep.** The wolf template × every presentation element in `visual-rows.json` at T2, each row marked with what fired at L1, L2 and L3 | The tags reach every layer |
| 3 | **Global rows on every template.** Frost and fire on the wolf and the beetle (embers now placed), and on the golem and the slime as their old rows under `Systemic`, because their templates arrive in VS8c. The frost-beast-with-mane pair on every maned beast. | Global, species and pair rows working together |
| 4 | **The wolf and beetle families re-expressed.** Shipped against re-expressed, their parts from L1 families, with the residual numbers against the frozen thresholds; the thresholds and their basis; the permutations as sentences | Match or beat. This is the evidence for the creature flip. |
| 5 | **The tagged-weapon drill.** `sword_1h`, axe, spear, bow and buckler × plain, frost, fire, lent ice, and a fire-with-lightning rider, at T1 and T4. Player and villager copies. | Element at every layer on every chassis, from the same rows. Villagers muted, with no flair. |
| 6 | **The armor slice through the stack.** The old CP1 pictures 1-8: heavy T1-T4 on Planoman; on a Nerrus with `--fit none`; the gaps; the edges; the exploded strata; the bulk proof; the distance rows; before and after. Plus a frost and a fire heavy chest. The heavy T4's INK status: FW6 landed, or which ornaments draw the MISS colour and why. | The strata and mail as a layer, now with element on worn gear |
| 7 | **The weapon slice.** Old picture 9: `sword_1h` in steel at T1-T4 | The fancy knife |
| 8 | **One change improves all.** `crystal.accretion`'s tip law changed once. Every user (wolf, beetle, sword guard, armor rim), none of which declares it, shown before and after. The set of changed cells equals the dependency index. | The system improves everything that uses a part |
| 9 | **The conformance audit.** Counts today against counts now | What is still absolute |
| 10 | **The old CP1 choices still open:** picture 10 (a)-(h), picture 11 (the forearm), picture 12 (the 2026-10-16 answers as built) | As before |
| 11 | **Decisions to approve:** | Each with its recommendation |

The decisions in picture 11:
1. The creature flip: species routes run the stack, tier is quality, hosts go by role and host word. The evidence is pictures 1-4. A species with an open template finding does not flip until it is closed or the owner accepts the loss.
2. Element at every layer on worn and held gear, for players and villagers (this supersedes PGS §2.5.3).
3. Hostile rarity words driving the grade scope (VAS §9.4).
4. One humanoid system or two (VAS §9.1).
5. VAS §9.2-§9.3's defaults: HSV for the fold, and "drawn when above 0".
6. `toward` and the post-multiplier bounds as operations (VAS §4.3). They approved add, multiply and presence. These two forms carry today's element lean, saturation floor and villager cap exactly. The recommendation is to approve them, with towardMax below 1 and constant bounds only from a scope's declared range.
7. Only if FW6 cannot fit the heavy T4 inside the byte index: the 16-bit INK index (note N19), with the numbers.

### 5.5 The estimate

| Span | S | C | I | Total |
|---|---|---|---|---|
| Phase 0 (in flight) | 15.5 | 2.0 | 1.0 | 18.5 |
| Phases 1-4 (to CP1) | 59.0 | 9.25 | 10.0 | 78.25 |
| **By CP1** | **74.5** | **11.25** | **11.0** | **96.75** |
| Phase 5 (after CP1) | 26.0 | 16.0 | 10.5 | 52.5 |
| Phase 6 (integration) | | | 26.25 | 26.25 |
| **All** | **100.5** | **27.25** | **47.75** | **≈ 175** |

**The critical path:**
- **To CP1, about 33 h:** VS1 8.0 → VS1r 0.75 → JH 3.5 → VS3c 5.5 → VS4 6.0 → VS4g 2.5 → VS6h 2.0 → the drills' run and the rework on the path, about 2.5 → CP1 2.0.
  - Phase 0 (about 7 h of path) runs inside VS1's 8.75.
  - VS2, VS2m, VS3h, VS3w, VS3a, VS4b, VS5 and VS6w run in parallel and finish inside the path. VS6w (ending near 28 h) is within an hour of it.
- **After CP1, about 21 h:** the longest batch, VS8p at 9.5 → VT1 and VT2 at 5.0 → the flips at about 3.0 → J2 2.0, with its rework.
- **Integration, about 26 h,** mostly serial.
- **In all, about 80 hours of path.**

**In days:**
- **If the usage limit admits about 20-25 agent-hours a day,** the total decides: CP1 on day 4-5 and the end on day 7-9.
- **At 10-15 agent-hours a day:** CP1 on day 7-10 and the end on day 12-18.
- The owner's review time is not included. The CP1 hold costs nothing if they answer within about 12 hours, because the batches run meanwhile.

**Against the 60-70 hours given on 2026-10-18:**
- **The old scope's own tasks cost about 82 h now.** They are phase 0, the armor and held wiring (VS3a, VS3h, VS3w), the slices, two of the batches (VS8a, VS8h), WE5-WE7, the tuning loops, CP1, AR8, WE9, J2 and integration.
  - The 60-70 h figure had the gaps this review found: no rework on every task, an early merge sized low, no cold builds or captures, and missing work (the in-flight requests, FW6, WE2b's code half, the machinery).
  - By PGS §14.1.12's own sizes, the per-row ceremony of the replaced rows was about 52 h: AR5 ×4, MA, AR6 ×5, the AR7 trio, WE2b, WEdata1, WE3 ×5, MB, WE8, and their reviews and sheets. The wiring, slices, batches and tuning loops that replace it are cheaper, so the batching still saves time.
- **The governing design adds about 94 h:**
  - the machinery, the stack and the body field (VS0, VS1, VS1r, VS2m, VS2): 14.5;
  - the early merge (JH): 3.5;
  - the creatures (VS3c, VS4, VS4b, VS4g, VS6w, VS8c, VS11): 29.75;
  - the peoples (VS3p, VS8p): 12.5;
  - the scope library (VS5): 5.0;
  - the drills (VS7): 4.5;
  - the effect tables (VS10): 3.5;
  - the shared L3 rows (VS9): 3.0;
  - the rework and the cold builds and captures of phases 1-5: 17.25.
- In the owner's words, this is "the system": once it is built, the next wolf, sword, outfit or people is data in minutes (drill 7.3).

**How sure this is:**
- The system tasks are new code, at the scale where analogues have overrun: AR2a took three attempts over two days, AR2b is on its fourth and WE2a on its fifth. The rework line now covers every task.
- A direction change at CP1 costs 1-2 days, as PGS §14.1.12 said.
- The content figures hold only if the system does the geometry. A batch that runs past about an hour per domain is a system finding (§6.2), not a schedule entry.
- Each step close compares each task's hours with its estimate. A task past 1.5 times its estimate is reported with its reason, and this section is re-issued.

### 5.6 Risks and tripwires

| Risk | Tripwire |
|---|---|
| The fold does not reproduce today's numbers (single against double precision, the stages, the bounds) | The equivalence harness's three checks (§3.6). Each difference is listed. The tolerance is one unit of the canonical precision, recorded. |
| A permutation's residual is too large (dire loses its mane) | Thresholds frozen before any fit from a stated basis, with the close-rung counts. A residual is a template finding, shown on the look page, and the owner sees it at CP1. It blocks that species' flip; accepting a loss is the owner's decision, per finding. |
| An L1 body-part family cannot regenerate a shipped part | Level A stays as the interim form inside the task until the family passes the thresholds. A family that cannot is a template finding, never a reason to keep the literal. |
| Two parallel tasks edit one file | Per-task globs (VS0) and `owners_lint.py`. The split domain modifier files (§3.2). The dependencies of §5.3. |
| The stack's cost per entity | Measured and reported (fidelity first). Results are cached under the `mods` hash. |
| Every cache key churns | The `mods` segment is written only when not identity (§3.3) |
| A refused row silently drops a look | The refusal is loud, refuses only itself, and the conformance audit counts it |
| The early merge (JH) carries unfinished tracks into the real tree | Switches at `Legacy`; T84; the game bytes stay equal |
| A scratch generator cannot be ported exactly | The literal stays until the port reproduces it. A failing port is a finding, never a reason to keep both. |
| The INK table cannot hold a heavy T4 even with deduplication | FW6 asks the owner (note N19) with the numbers. T101 stays a named gate case. CP1's pictures name the ornaments in the MISS colour. |
| The owner rejects element on worn gear, the creature flip, or `toward` and the bounds | A domain or role veto row (data), and the switch stays `Legacy`. For `toward` and the bounds, each row becomes an add or a multiplier computed from data, and the equivalence fixtures show what moved. No new code. |
| The agent session limit (about 10 parallel agents hit it every 2.5-4 h) | The DONE skip set, and resume after the reset per the owner's rule for the run |
| The estimate overruns again | The step-close comparison of hours against estimates (§5.5) |

---

## 6. The process changes

### 6.1 System code

System code means the stack, the adapters, generators, builders, the fitter and the harness.
- One task per sandbox, cloned from the real tree after JH. A hash-checked merge (`sandbox.py`), owner globs and the standard checks:
  - clean Debug and Release builds;
  - both suites;
  - the cheap enemy subset (T17, T34, `ShaderSourceUnchanged`);
  - `[peoplehash]` equality;
  - the content-tree check.
- An independent read-only review per task, and at least one mutation that turns each new rule red.
- The order of §3.6: inert, then mechanisms into rows byte-equal, then look changes behind a switch, then a recorded flip.
- A task that changes a shared row's meaning records why, because every domain reads it.

### 6.2 Content

Content means the rows of templates, permutations, design-family parameter sets, outfits, fits, classes and scope rows.
- **Data only.** T81's content-only check applies, and content JSON stays read-only.
- **Batched.** One batch per domain, in one sandbox. There is no sub-sandbox, reviewer, fixer, mutation test or bespoke test per row.
- **Generic gates only:**
  - the stack's load errors and lints;
  - the existing generic gates: nothing floats (T45, T63, and the root-on-host check VS2 adds for creatures and people); fits every body (T47); slots and coverage (T44); gaps (T46); mail is one asset (T86); the outline span (D193); name features (D109); tier is quality (T48, T64); the weight ladder (T50); distinctness (T61, T69);
  - determinism across processes and threads;
  - budgets, printed;
  - the drills;
  - the conformance audit.
- **One look page per batch.** It shows every catalog cell the batch touched, at the far, mid and close rungs, each with its sentence, before and after.
- **A gap is never fixed in one row.** It becomes a system request (a family, template or scope-row change), served by the next system task or a fix slot. The fix slots `ARfix<n>` and `WEfix<n>` are kept, and the same rule now covers creatures and people.
- **A permutation edit is content** when VAS §6.2 allows it: relative only, and judged across that permutation's whole catalog row.
- **The expansion drill (7.3) is timed at each batch.** If content costs more than about an hour per domain per batch, fix the system or the process, not the schedule.

### 6.3 Reviews

- **System code:** the independent review, unchanged.
- **Content and tuning: a catalog review.**
  - One reviewer reads the look page, the dependency index and the conformance audit.
  - A finding names a layer, a shared piece (a family, template, combination rule or scope row) and the users the change would move.
  - A finding that names one entity's numbers is rejected (R11), except a permutation edit as VAS §6.2 allows it.
- **The tenet checklist** (PGS §14.1.2.6, items 1-11) gains VAS's rules as its first questions:
  - is this a system and not a model (R1, R11);
  - is every value at its one layer, with its one base (R2, §4.3);
  - is it relative below the root, and does every part's shape come from an L1 family (R3);
  - is sharing declared, and proven by design (R4);
  - do the modifiers only add or multiply, with `toward` and the bounds used only as VAS §4.3 allows (R5, R6);
  - is anything immune (R7);
  - is every target by meaning (R8);
  - does every value explain itself, and is every token classified (R9);
  - is anything stored that should be derived (R10);
  - does each rung of the read ladder pass at its own distance (R12, VAS §2.6).

  Items 1-11 stay, re-read through those rules.
- **The owner:**
  - CP1, and the final page at W6a;
  - a recorded decision for each golden re-baseline, and for each accepted template finding;
  - no decision pages beyond CP1, and CP2 is retired. The hourly report still adds 1-3 looked-at captures to the persistent gallery (https://claude.ai/artifact/RzPEpKhwMY11jdMQBPt6PX), as the owner asked on 2026-10-14. That gallery is not a review page.

### 6.4 Estimates and machinery

- Every estimate states S, C and I, and carries rework at the base rate and its cold builds and captures.
- Step closes run at JH, before CP1 and at J2. A fix slot runs alone in its sandbox, as before.
- VS0 writes the new build script from §5.3's order and dependencies. The DONE skip set and the resume procedure in `SP/OVERNIGHT.md` stay.

---

## 7. Questions this plan puts to the owner

These are asked at CP1, each with its default:
1. **The creature flip.** Approve shipped creatures running the stack: their tags apply, tier becomes quality, and hosts go by role and host word. The goldens are re-baselined once, with before-and-after pictures. Default: yes, after VS8c's look page, species by species, as each has no open template finding.
2. **Element on worn and held gear for villagers too, muted.** Default: yes. Flair stays player-only.
3. **Hostile rarity and behaviour words** (`rare`, `boss`, `mythical`, `aggressive`) as grade and descriptor scopes on creatures. Default: the grade scope reads rarity words; behaviour words stay classified "ignored, pending the owner".
4. **When a permutation cannot keep its shipped hand detail.** Where a shipped species' hand detail (the dire wolf's 13-petal mane) cannot be expressed by the wolf template yet, what happens? Default: **the detail is kept**. The gap is a template finding, and it blocks that species' flip until the template gains the missing handle, component or family and the rebuild matches or beats the shipped look. A loss is accepted only by the owner's decision, per finding, with before-and-after pictures.
5. **One humanoid system or two** (VAS §9.1). Default: two, until the owner decides.
6. **`toward` and the post-multiplier bounds** (VAS §4.3). They approved add, multiply and presence. These two forms carry today's element lean, saturation floor and villager cap exactly. Default: approve, with towardMax below 1 and constant bounds only from a scope's declared range.
7. **The INK index past the byte** (note N19), only if FW6's deduplication and per-piece tables cannot hold a heavy T4 figure. Default: widen it, because they asked for "the absolute highest fidelity possible", shown with the numbers.

---

*Record of sources:*
- the six audits of 2026-10-18, in this workflow's audit records;
- the three adversarial reviews of revision 1 (owner intent, buildability, the expansion walk), recorded in VAS Appendix C;
- `SP/OVERNIGHT.md` (the "NOW" entries of 2026-10-16 to 2026-10-18);
- `SP/w18/REVISION4_NOTES.md` §2 and §7, and `SP/w19/review2/NOTES.md` (N19);
- the open requests `SP/w19/requests/AR/3.md`, `AR/data-1.md`, `WE/data-2.md` and `WE/data-3.md`;
- PGS §14.1;
- the checkpoints under `SP/checkpoints/people/` (AR2a, AR2a-fix, AR2b, WE2a, WE2h, WE4, FW1-FW5w, LC10-fix, JC4), and `SP/w19/AR2b/gate1.log`;
- the owner's words in `SP/w12/owner_answers.md` and VAS §1.1.
