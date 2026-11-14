# The Visual Asset System

**Status:** governing architecture, revision 2 (2026-10-18). It comes from the owner's design of that day, quoted in §1. It was checked against six read-only audits of the code made the same day, covering creature bodies, people bodies, layered armor, held items, how tags reach visuals, and the effect maker. Three adversarial reviews then read revision 1: owner-intent fidelity, buildability against the code and data, and an expansion walk that ran five never-seen inputs through it. They returned 56 findings: 5 blockers, 33 majors and 18 minors. This revision fixes them in place, and Appendix C records each finding's disposition.

**What it governs:** every 3D visual asset in the game: creature bodies, people bodies, armor and held items. It also governs the effect maker, which is the model the rest copies. Where `CREATURE_BODIES_BUILD_SPEC.md`, `PEOPLE_AND_GEAR_BUILD_SPEC.md`, `MODULAR_VISUAL_THEORY.md` or any later spec conflicts with this document, **this document wins**. §8 lists the conflicts known today.

**Scope, amended 2026-11-14 (R0, row P0-6 of the second-pass plan; `docs/THIN_FINISH_PLAN.md` §14):** it also governs **every item in the game**: weapons, tools, armor, shields, accessories, crafting stations, engineering devices, consumables, materials as colour and as objects, the arrow, villager props, dropped loot, chests and invented (LLM) items. The owner, approving the thin, finished method on 2026-11-01: "This is near perfect. If you can maintain this for all items in game and ensure the system is as modular as possible for future permutations then we will have hit gold". Each category is rows on the existing builders; only the crafting-station billboard is replaced (THIN_FINISH_PLAN §11.2).

**Who it is for:** engineers and agents who build, review or tune visuals. A build plan, a data change or a review verdict that contradicts a rule here is wrong until this document is amended. Amending it means editing this file, with the owner's words or decision quoted.

**Amendments of 2026-11-14 (R0: the thin, finished method).** The owner's samurai case study of 2026-11-01 ("The armor in general is much to thick. I would much rather a more 2d style armor with only a bit of 3d"; "I would make them modular, but then have a post processor that smooths and finished the surface of the shape"), the method he approved that day, and the second-pass plan he approved that evening ("This plan is good ... if we can stick with this the whole way through then the end product will be quite nice") and set going on 2026-11-13 ("I approve everything", then "Go") are recorded in `docs/THIN_FINISH_PLAN.md` (**THIN**). R0 amended this document in place, append-only: nothing was deleted, each amendment is dated, and each superseded statement is marked with its replacement. The amended places: the scope line above; §2.1 (the conformal emitter, the kind rows and the element field's modes); §2.3 (the colour-role model and the `tint` rung); §2.4 (the keep-out rule); §2.5 (the finishing steps and the smoothing pass); §2.6 (the far rung); §4.2 scope 2, §4.6, §4.8 and §4.11 (the domains as data, the surface parameters and their kinds, `when.element: any`); §8.2 (the decision rows).

**Conventions:**
- `G/` is `Game-1-Godot/` and `M/` is `Game-1-modular/`.
- `file:line` citations were read on 2026-10-18 in the working tree of `godot-migration`. If a line has drifted, find it by the quoted symbol, which outranks the number.
- *(sandbox)* marks code or data that exists only in unmerged sandbox builds. At the time of writing that is the layered-armor builders, `gear-layers.json`, the outfit and people-fit files, and the held grammar with its `weapon-parts-*.json` files. None of these is in the repository yet.
- Content JSON (items, recipes, skills, hostiles, placements, progression, NPCs, tags) is **read-only**. Tags are read from it and never added to it. Everything this document asks for lives in system-config JSON or in code.
- Rules are numbered R1-R14 so that reviews can cite them.

---

## 0. The rules on one page

- **R1. A system, not models.** No data row describes one entity's geometry. An entity is a sentence: *a template, the permutation its words select, the modifiers its tags select, and a seed*. Deleting a shipped entity's row must lose nothing that the system cannot rebuild from that sentence.
- **R2. Three layers, one job each.**
  - L1, the asset maker, tunes **shape and style**. It makes every customizable part: bodies and torsos, necks, heads, arms, legs, paws and feet, tails, horns, wings, crests, digits, ears, and the parts of gear.
  - L2, the templates per species or type, tunes **assembly and overall style**.
  - L3, the detail combinations, tunes **decoration and details**, which is its primary job, and the **combination fine-tune**: finding the combinations of earlier-layer assets that look as wanted. Detail shapes (a rivet head, a rolled edge, an edge profile) are L3 rows built on the L1 substrate.
  - Every value has exactly one owning layer and exactly one base (§4.3).
- **R3. Relative below the root.**
  - A *root* template owns only a skeleton and a landmark layout: bone lengths, joint placement and the frame its body field is published in. The roots are the creature body plans, the general humanoid G, the armor strata over the body field, and the held chassis in their slot-box frame. This is the only place plan-unit coordinates are allowed.
  - The shape of every part comes from an L1 design family written in the part's own normalised frame.
  - Every derived template and every permutation is its parent plus relative modifiers and component choices. Neither supplies a base value (§4.3).
  - Every attachment lands on its host by role, landmark, surface or a word of the host vocabulary (§2.4).
- **R4. Share by purpose and design, never by name.** The substrate is always shared. A design family is shared only where the design is the same, proven by the duplicate lint or the look page, and declared. A shared word never causes sharing (§3).
- **R5. One modifier stack for every domain.**
  - Tags of every scope modify any layer: species, global, element, category, tier, material, grade, role, descriptor, status and the rest (§4.2).
  - A modifier **adds** or **multiplies**. That is the owner's default: "(base + all additions) × all multipliers".
  - Presence weights add or remove components. A weight of 0 removes a part, and a presence add can bring in a design the template does not declare (§4.4).
  - Two further forms carry today's mechanisms, and they are put to the owner at CP1, because they approved only add, multiply and presence: an add computed toward a referenced value (`toward`), and bounds applied after the multipliers (`floor` and `cap`).
  - Within each fold stage, every parameter resolves as `v = clamp(bound((b + Σ adds) × Π muls))` (§4.3).
- **R6. No modifier sets a value.** A row that sets, replaces or supplies a base is a load error. So is a `toward` row aimed at a literal constant, or one whose weight reaches 1 (§4.8).
- **R7. Nothing is immune.** Every route and every domain runs the stack: shipped creature species, people, villagers, worn gear, held gear and effects.
- **R8. Target by meaning, never by ID.** Modifiers, attachments and template picks address components and templates by purpose, role, region, stratum, slot, host word or noun. They never use a part ID, bone ID, archetype ID or entity ID.
- **R9. Every value explains itself.** Every resolved value can print its base and each modifier that moved it, with the tag that triggered it. Every input token is classified, and every token that moved nothing is listed. A silent plausible default is a defect.
- **R10. Derive, never store.** Anchors, landmarks, far LODs, hit numbers, gear scale, stature and rest-leg values are computed from the built result. A stored copy is a test expectation, not an input.
- **R11. Tune the system, not the model.** The review judges the catalog. Every visual gap becomes a change at one layer or in one scope row. A fix written into one entity's numbers is rejected (§6).
- **R12. The owner's standing rules hold everywhere:**
  - fidelity first: budgets are reported, never cut;
  - readability by every means: shape, colour, texture and coloured texture;
  - one great design plus permutations per species;
  - far LODs are automatic;
  - stylize for readability, as animators do;
  - shared layered assets, like the effect maker;
  - mail is a layer;
  - nothing floats;
  - it fits every body;
  - tier is quality, not bulk;
  - the read ladder by distance, with each rung gated at its own distance (§2.6).
- **R13. Presentation only, deterministic, engine-free core.**
  - Presentation scopes (element, material, tier, grade, role, descriptor, status, state and the seed) never move a hit or a gameplay number. Hit numbers derive from the body template and the build, so the hitbox mirrors the body, as the owner asked. Pauldrons, gauntlets, held items and shields stay exempt, as the width-envelope rule says.
  - There is no RNG and no clock. Variation comes from stable seeds of IDs, through one seed function in `Game1.Core` that is bit-equal to `StableSeed`.
  - The fold, the selectors, the validation, the provenance and the hash live in `Game1.Core`, which never references Godot. Domain resolvers and geometry (the creature resolver, the mesher, projection onto a host surface) stay engine-side and call it.
- **R14. One copy of every number.** The JSON holds the numbers. Specs describe templates, parameters and modifier rows by name and never restate their values.

---

## 1. The principle

### 1.1 The owner's words, verbatim

The governing design (2026-10-18):

> "Yes, they should be shared if similar. Not in name but in purpose/design. In the example for horns I would say separate. Because the horns of each species might be different. There a couple levels you need to understand. The layers of customization/complexity should be organized in this way.
> 1. A 3d asset maker, that makes assets that are cusstomizable. This is where you get things like legs/tails/horns/bodies/arms/heads/etc. The tuning you do here is in making the base layers. (The thing to tweak here is shapes/style)
> 2. Next is by species/type (i.e. sword, bow, etc.). You assemble the assets from 1 into templates that are modular and customizable. (Tweaking here is the assembly and overall style)
> 3. You handle the finetuning of previous assets to find the combinations that make it such that the compoenents from here look as wanted. (The primary thing to tune here is decorative/details)
> So in a working example. If a new wolf was introduced. I would want it to be able to go through the system and automatically have a new similar appearance modifeid by its tags. The tag modifications can be species specific, a glboal modifier, or even an element specific modfier. In other words they can modify at all layers (to make this modular the effects need to be additive/multiplicative not abosulte)."

Earlier the same day:

> "You aren't making individual 3d models, you should be making a system. The core of the game has to be infinite expansion with ease."

> "The system is the most crucial component, but that system needs to deliver the high quality visuals and that is where the manual tweaking should occur. Not on each individual model. Your thoughts shouldn't be on whats wrong with an individual model but how to change your system design with new aspects, altered components, and different combinations to achieve the desired visual."

The default for combining modifiers was put to the owner the same day: "each value comes out as (base + all additions) × all multipliers. A modifier can also add or remove a component through its weight, for example frost adds ice crystals, and a weight of zero removes a part". They were told it would be used unless they said otherwise, and they answered: "Go, lets try and enshirne this new understanding and fold in the existing work." §4 makes that default normative: add, multiply and presence. They approved nothing more. The two further forms §4.3 uses to carry today's mechanisms exactly, `toward` and the post-multiplier bounds, are proposals, and they are put to them at CP1.

### 1.2 What "a system, not individual models" means in practice

1. **The unit of work is never an entity.** It is a generator (L1), a template (L2), a combination rule (L3) or a modifier row (a scope). A task, a review finding or a commit that names one wolf, one sword or one people as the thing to change is framed wrongly. It should name the component, template, combination or scope that produced the result.
2. **A shipped entity is a sentence, not stored geometry.**
   - `wolf_grey` is the wolf template at its own facts: its words, its tags, its tier and its seed. It selects no permutation, because the wolf template is built from it. `wolf_dire` is the same template with the `dire` permutation, which its word "Dire" selects: a handful of relative values.
   - The Arval are the general humanoid G, the Arval race modifiers, and Arval choices among design families: G's own body-part families where the Arval part is the same design, and Arval-owned families where it differs, such as the head.
   - `steel_longsword` is the bladed chassis, the `sword_1h` class, the `longsword` form, the material `steel`, its tier and its seed.
3. **A new entity arrives as tags and comes out right with no authoring.** A never-seen wolf, frost sword, villager or outfit item resolves through the same path as a shipped one (§5).
4. **Expansion is cheap and bounded.**
   - A new species or type is one L2 template built from existing L1 assets, plus at most a few new design families when its parts truly differ (the owner's horns).
   - Elements, tiers, materials, grades, roles, statuses, far LODs, fits and budgets arrive with it, without being written for it.
   - Only genuinely new engine behaviour is code: a flail's chain, a crossbow's mechanism, a new mesher primitive.

### 1.3 What "tune the system, not the model" means in practice

1. **Manual tweaking is wanted, and it is where quality comes from.** The owner asks for the highest visual fidelity. It is spent on generators, templates, combinations and scope rows, never on one entity's numbers.
2. **The review question changes.** It is not "what is wrong with this wolf?" but "which layer and which shared piece made this, and what change there improves every user?" (§6).
3. **A change is judged on the catalog.** That is every entity that uses the changed piece, side by side, before and after. A fix that improves the target and breaks another user is not finished.

---

## 2. The three layers

The layers nest. L1 assets are assembled by L2 templates, then decorated and fine-tuned by L3 combinations. Modifiers (§4) reach into all three.

| Layer | Owner's words | What it is | What is tuned | Read rung it mainly serves |
|---|---|---|---|---|
| L1 asset maker | "assets that are cusstomizable ... legs/tails/horns/bodies/arms/heads"; "shapes/style" | Parametric generators and the design families built on them: every body part (torso, neck, head, arm, leg, paw, tail) and every appendage and gear part | Shape and style | All rungs (it builds everything) |
| L2 templates | "by species/type (i.e. sword, bow, etc.) ... templates that are modular and customizable"; "assembly and overall style" | Assemblies of L1 assets on a skeleton, with relations, proportions, attachment, pose and motion | Assembly and overall style | Far: silhouette, size and power bracket |
| L3 combinations | "the finetuning of previous assets to find the combinations that make it such that the compoenents ... look as wanted"; "decorative/details" | Detail modules and their shapes; finishes, surfaces, ornaments, palettes and flair, where and how much; the combination fine-tune | Decoration and details (primary), and the combinations | Mid (colour, large coloured texture) and close (detail, flair) |

### 2.1 L1: the asset maker

**What lives here.** There are two levels.

1. **The substrate.** It is shared by everything and carries no design of its own:
   - the fused SDF mesher;
   - the part kinds Loft, Blob, Slab, Facet and Membrane;
   - the repeat generators Clump, Radial, Scatter and Tines, and the path repeat along a body path or round a closed rim;
   - the effect generators Circle, Beam, Arc and Point, with the operators Deform and Echo;
   - the shading classes;
   - the far-outline rules.
2. **Design families.** Each is a parametric configuration of the substrate for one purpose and design:
   - bodies and limbs: a quadruped torso, a segmented beetle body, the humanoid torso; a neck; a head built from cranium, muzzle and jaw sections; a digitigrade leg, a plantigrade leg, a segmented insect leg; an arm; a paw, a hand, a foot;
   - creature appendages: a ram horn, a swept beast horn, a feathered wing, a leather membrane wing, a mane;
   - peoples' features: a Versyn blade crest, a Versyn digit row, an Arval ear, the Solteria angel wing;
   - armor: a cop, a lame cascade;
   - held items: a round grip, a sphere pommel.

   Detail shapes (a rivet head, a rolled edge, a scalloped edge profile) are not L1 families. They are L3 rows built on this substrate (§2.3).

**What every design family declares** (the schema is in §3.3):
- its purpose and design identity, and its owners;
- the substrate generator it uses;
- its parameters, each with a base, a range, a unit and a kind, and how it implements its purpose's interface (§3.3);
- what it consumes: a host role, a surface, an anchor type or a host word;
- what it publishes: named anchors, regions and roles;
- its read rung;
- its style defaults.

**Body-part families** are written in the part's normalised frame:
- a profile and a girth curve along the bone (`s` from 0 to 1, girth as a fraction of the bone's length);
- a cross-section;
- a joint shape at each end;
- style parameters such as digitigrade or plantigrade, knuckle or pad.

The root template's skeleton places them (§2.2). So a longer leg is a longer bone, and the leg's shape follows it.

**What is tuned here:**
- profile curves, girth curves, cross-sections, joint shapes, taper, curl and twist;
- tip sharpness laws, facet laws and strand shape;
- stylization gain for readability. This is the shape half of "readability by every means": exaggerate and embellish as animators do;
- mesher quality and shading-class response;
- far-outline rules.

**What may NOT be tuned here:**
- where the asset goes on a particular body;
- how big it is on a particular species. That is the template's relative rows on the family's base, or a `perTemplate` parameter the family declares (§4.3);
- the colours of a species;
- which decorations sit on it, and the shapes of those decorations (L3);
- any coordinate in one body's plan units;
- any species exception written inside a generator.

**Units.** Every L1 parameter is written in the asset's normalised frame: a fraction of the host's radius or length, a fraction of the bone's length, slot-box units, degrees, counts or ratios. One sphere pommel fits any class box, one horn fits any skull, and one leg family fits any bone length.

**Homes today:**

| Domain | What lives in L1 today | Home | Conformance |
|---|---|---|---|
| Shared substrate | Part kinds, repeat generators, mesher (grids, AO, fillet, LOD budgets), creature shading classes | `G/scripts/body/BodyGeometry.cs` (`LoftPart`, `BlobPart`, `SlabPart`, `FacetPart`, `MembranePart`, `Expand`, `ExpandScatter`), `BodyMesher.cs`, `BodyRecipe.cs` (`PartKind`, `BodyGenKind`); `M/Definitions.JSON/creature-bodies.json` `mesher`, `shading` | **Fits.** Already shared with people (`PeopleKit.cs` `ResolveRow`; `LookAssembler.cs` calls `BodyMesher.Build`) |
| Creatures | 43 modules. The structural ones are `wings.*`, `horns.*`, `tail.*`, `stinger`, `mandibles`, `antennae`, `beak` and `core.eye`. | `creature-bodies.json` `modules`; `BodyConfig.cs` `ModuleDef`; `BodyResolver.cs` `ApplyModule` | **Breaks.** Each module is a fixed block with one uniform scale lever. Hosts are named by part ID. Some modules are copies of one species' part: `horns.crescent` is beetle_titan's horn and `wings.membrane` is inferno_drake's wing. |
| Peoples | Kit forms (shell, band, cut, pad, tube, panel, studs); the place grammar (seat, anchor with `R.x/R.y/R.z` terms, joint, panelEdge); hair and beards | `M/Definitions.JSON/humanoid-kit.json` `metadata.forms`, `metadata.place`, `hair`, `beards`, `pieces`; `G/src/Game1.Core/Looks/KitCatalog.cs` | **Substrate fits; race features break.** Race feature pieces hold about 3,100 literal numbers. `gen:clump` and `gen:tines` are accepted in pieces but used zero times, and race `add` refuses generators (`KitCatalog.cs` `ReadRace`). |
| Armor | Layer kinds (shell, patch, cop, lames, hang, headShell, band, strap, drape); 51 shared archetypes; body regions | *(sandbox)* `gear-layers.json` `kinds`, `assets`, `regions`; `LayerBuilder.cs`, `AssetField.cs` | **Mixed.** Kinds are generic and body-relative (a shell grows from what lies beneath it). Archetype geometry is in absolute plan units, and weight rows replace whole values. |
| Held items | Part kinds (grip, guard, blank, point, edge, fuller, ricasso, pommel, wrap, sheath) in normalised slot-box units; the over law (a scabbard around its blade) | *(sandbox)* `weapon-parts-<chassis>.json` `kinds`; `HeldGrammar.cs` | **Partly fits.** Normalised units fit. Kinds are fixed part lists, not parametric, and are scoped to one chassis file. |
| Body parts | The plan default parts, and every species' own torso, neck, head, leg and paw parts (lofts and blobs); G's 12 parts | `creature-bodies.json` `plans`; `creature-species-*.json`; `humanoid-kit.json` `base` | **Breaks.** Every body part is an absolute part of one plan, species or race. No body-part family exists yet. |
| Effects | Generators, Deform, Echo, the derived anchor field; 26 shape words; glyph meshes; rig primitives | `G/scripts/tools/Scaffold.cs`, `VisualSpec.cs`; `M/Definitions.JSON/visual-rows.json` `shapes`; `G/scripts/DecorGlyphs.cs`; `G/scripts/AttackRig.cs` | **Fits.** The engine half is Godot-bound and unusable from Core, and the glyph table is C#. |
| Far LOD | Zigzag outlines of spike, fan and sheet features, found by shape alone | `G/src/Game1.Core/Looks/FeatureOutline.cs` | **Generic, but run only as an offline bake** that writes absolute `outline.N` parts into data (R10). |

**Amendment 2026-11-14 (R0; THIN §3 step 3, §4, §12): thin layers, built outward on a base suit.** The owner: "imagine a skin suit more than a shirt ... After adding on the curde shapes of the armored areas, they should still be pretty thin ... in general the goal is to always build outwards, its a matter of outward layers". The Armor row above ("Layer kinds (shell, patch, cop, lames, hang, headShell, band, strap, drape)", each a code path) is **superseded in part** by the following; the nine words stay valid.
- **The conformal emitter** (`G/scripts/people/ConformalLayer.cs`, built by the spike P1-1 and the task W1). The visible surface of a conformal layer (shell, patch, band, the covered cop, lames on a loft, helm shells) is the composed base body's own LOD mesh pushed out along its normals by `StrataPlacer.TEff` at each vertex, cut at the coverage edge, closed with a rim whose section is the edge rule (crisp, chamfer, roll, bead), and subdivided 1-2 levels near rims and crowns. It runs at every level from that level's body; a part a level's body lacks is built from the nearest finer level, with one notice. On a people other than Planoman it offsets the **fit surface** (the body with the people's keep-out cells removed). Today's formed layer stays the **logical layer** (coverage, masks of non-conformal pieces, inter-layer AO, anchors, seats, nothing-floats, the envelope) and the per-region **fallback**, meshed at the LOD-H cell. Checkpoint A chooses between this route (c) and the composed-field rework (a') on the spike's measurements.
- **Below about 0.002, a layer is paint;** it is never meshed. **Free plates** (hangs, straps, drapes, lames on a blob) keep the exact parametric DETAIL path.
- **The kind words are rows over four paths.** Each kind names one path, a seat mode and its defaults: the **conformal surface** (shell, patch, headShell, the covered cop, band; a continuous plate across parts is a coverage rule, and a companion it cannot cover gives a notice, never a silent skip); the **element echo** (lames, hang); the **ribbon** (strap, drape); and **paint** (the base suit in stratum `under`, inlays). No new layer builder is written; a new kind of plate, band or cascade is a design-family row.
- **The element field's modes,** inside the existing echo: an **axis** row (along the host's span, or around it); element **sections** (flat, bowed, tube); **per-element slots** as coverage or INK patterns, never geometry; and three **seats**: `wrap` round a part, `hang` from a host word's edge (`shoulder`, `hem`, `collar`) at a standoff and flare angle, and `apron` tiled on a face. Splints, tiles, scale, lamellar, brigandine plates and the sode and kusazuri cascades are design-family rows (`splints`, `tiles` and `cascade` are purposes in `visual-designs.json`). A non-finite result is a loud MISS.
- **Thickness is relative and thin.** Every step is a fraction of the host radius times the people's gear scale (THIN §4 holds the starting targets and the face-by-face totals); one armor-domain row thins every outfit (§4.6).
- **The profile vocabulary is L1 rows:** cut-line profiles (straight, scallop, tulip, crescent, notch, stepped) with a per-family cut-line ladder that the tier's `cutLine` rung indexes; for held parts a taper law, sweep, and terminal profiles (scroll, spatulate, faceted, lobed) on the lofts that already carry taper and sweep; an opt-in chamfer slab profile (round stays the default, byte-equal).

### 2.2 L2: templates per species or type

**What lives here.** A template assembles L1 assets into a modular, customizable whole. Templates form a tree:

1. **Root templates** own a skeleton and a landmark layout in plan units: bone lengths, joint placement, sockets and the frame of the published body field.
   - The roots are the creature body plans, the general humanoid G (Planoman), the armor strata over the published body field, and the held chassis (bladed, hafted, pole, limbed, board) in their slot-box frame.
   - This is the only place absolute plan-unit coordinates are allowed (R3).
   - A root places a default L1 family on each of its bones and slots, and those families own the parts' shapes.
2. **Derived templates** are a parent plus relative modifiers plus component choices: creature categories, creature species (the wolf), peoples (the Versyn), weapon classes (`sword_1h`) and their forms, and outfits (a heavy chest).
3. **Permutations** are named variant rows on their template. Each is a small, relative modifier set, never a copy and never a base.
   - A permutation is selected by the entity's words, through the same token normalisation as every scope (§4.2). "Dire" selects the wolf template's `dire` permutation, and a never-seen "Dire Frost Wolf" gets it too.
   - A shipped ID is just an entity whose words select its variant.
   - A template may instead declare `hashPicked` permutations, chosen by the identity hash at the template pick (§5.1).
   - This is the owner's "one really good design + permutations for each species".

**What a template declares:**
- its parent;
- its components (slots). Each component has an L1 design-family reference, a base presence weight, an optional exclusive group and an attachment: a host role, landmark or host word, a surface fraction and a direction. A component supplies no parameter bases. The one exception is a parameter its family flags `perTemplate` (a placement, a host-relative size), which the template that places the component supplies once (§4.3);
- named proportion handles, for example leg spread, torso girth, neck pitch and head length. A root declares each handle with an identity base (×1 or +0), and derived templates and permutations move it only by rows;
- stance, posture, gait and motion style;
- layering order (for armor, the strata);
- what it publishes: roles, named landmarks, regions, surfaces, sockets and the host vocabulary (§2.4).

**What is tuned here:**
- which components are present and where they attach;
- relative proportions, stance, gait, posture and motion;
- the order of layers;
- the overall style of the species or type, including embellishing its silhouette for readability;
- the silhouette, which is the far rung of the read ladder.

**What may NOT be tuned here:**
- the inside shape of a component: that is L1, and a component that needs a new shape needs a new or changed design family;
- decoration and detail: that is L3;
- absolute coordinates outside a root template's skeleton;
- a base value of a component parameter, except a `perTemplate` one;
- any number copied from another entity.

**Homes today:**

| Domain | What lives in L2 today | Home | Conformance |
|---|---|---|---|
| Creatures | 8 body plans (units and fit, gait, idle and death verbs, stances, sockets, required roles); 9 categories (plan, stance, archetype, idle and death, a 12-role palette, a tier ladder, a default strike); 9 families; animation (gaits, joint limits by role, strike styles) | `creature-bodies.json` `plans`, `categories`, `families`, `animation`, `strikeStyles`, `verbs`; `BodyResolver.cs` `PlanOf`, `BuildFromPlan`, `FindFamily`; `BodyPose.cs`, `BodyRig.cs` | **Breaks.** 5 of the 8 plan defaults copy a shipped species row (`"from": "wolf_grey"` at `creature-bodies.json:231` and `:239`, `beetle_brown` at `:255` and `:260`, `slime_green` at `:284`), so L2 depends on an instance. A family copies its nearest-tier member wholesale (`BodyResolver.cs` `FindFamily`). The 16 shipped species rows are absolute: 5,147 numeric literals across `creature-species-*.json`. |
| Peoples | G (6 bones, 12 parts, sockets); root builds and heads; the race composition order (delta, hang, head, posture, build); the canonical frame; motion scales; wing-unfurl timing | `humanoid-kit.json` `base`, `builds`, `heads`, `races`, `canon`, `motion.wingUnfurl`; `RaceTree.cs` (`Compose`, `ApplyDelta`, `ApplyHang`, `ApplyHead`, `ApplyPosture`, `ApplyBuild`, `Canon`, `MotionFor`); `WingUnfurl.cs` | **The order fits; the race blocks break.** `RaceTree.Merge` (`RaceTree.cs:828-833`) replaces whole fields, so every race number is an absolute override. |
| Armor | The 8 strata (body, under, soft, mail, rigid, over, trim, worn), each with its order, delta over what lies beneath, flex rule and idiom map; outfits; people fits | *(sandbox)* `gear-layers.json` `strata`, `layering`; `gear-outfits-{chest,head,hands,legs}.json` and `gear-fit-<race>.json` (empty scaffolds); `StrataPlacer.cs`. The live path is `humanoid-kit.json` `families` and `pieces` (the revision-3 kit). | **Strata fit. No outfit or fit exists.** The live game draws 304 hand-placed pieces and 49 per-race replacements, because `LookContext.GearPath` defaults to `Legacy` (`LookContext.cs:46`). |
| Held items | Chassis rows (stations, slots, mount order, regions, the ladder per slot); class rows (boxes, hands, styles, signatures); forms | *(sandbox)* `weapon-models.json` `chassis.*`, `weapon-parts-bladed.json` `classes`, `forms`. The live path is `weapon-models.json` `weapons.*` (156 hand-placed parts). | **Chassis fit. Only `sword_1h` is typed.** The live game draws the legacy models, because `LookContext.HeldPath` defaults to `Legacy` (`LookContext.cs:51`). |
| Effects | Skill gestures per verb; attack gestures per `{category}_{verb}`; attack materials per creature family; sweep carriers compiled from footprints | `G/scripts/SkillGrammar.cs` `Gesture`; `AttackRig.cs` `Gestures`; `M/Definitions.JSON/attack-rigs.json` `materials`; `G/src/Game1.Core/Combat/Sweep/SweepCompiler.cs` | **Fits in shape.** The gestures are C# tables, not data. |

### 2.3 L3: detail combinations

**What lives here:**
- detail modules and their shapes: rivet, roll, ridge, edge profile, engrave, inlay, strap, stitch, crest and setting, and the armor and held variants. They are L3 design rows on the L1 substrate;
- which detail modules sit on which roles and regions, at what density;
- finishes;
- surfaces and coloured textures;
- ink roles;
- ornaments and motifs;
- palettes, tone ramps and the material table, which are the bases of colour and finish;
- trim kits and edge kits;
- flair: glyphs, glint and hum, which are for players only;
- the combination fine-tune: rows scoped to one combination of earlier-layer assets.

**What is tuned here:**
- decoration and details, the primary job: detail shapes, density, placement and ornament;
- the mid rung of the read ladder: colour, value steps and large coloured texture;
- the close rung: detail, ornament, finish polish and flair;
- the combinations: which earlier-layer assets look as wanted together. A combination fine-tune may move an earlier-layer value only through a relative row scoped to that combination, whose `when` names the combination (§4.11). It never edits an L1 or L2 base.

**Readability by every means.** L3 holds the colour, texture and coloured-texture means. The owner said: "don't forget you can color and you can texture and you can texture with color". The shape means of the same rule are L1 stylization and L2 embellishment of silhouette and proportion: "you can embellish more and draw for style not realism".

**What may NOT be tuned here:**
- **Silhouette.** A component that reads at distance is L2 presence, even when a tier rung or an idiom is what adds it. The armor idioms' `sil3` and `sig4` asset entries, which add whole archetypes by tier, are therefore L2 presence modifiers, and they are re-homed as such.
- An L1 or L2 base value, except through a relative row scoped to a combination.
- Per-entity colour edits.

**Homes today:**

| Domain | What lives in L3 today | Home | Conformance |
|---|---|---|---|
| Detail shapes | Module variant rows: rivet, roll, ridge, edgeProfile, engrave, inlay, strap, stitch, crest, setting; the armor variants `a.mail`, `a.quilt`, `a.lace`, `a.fringe`, `a.segment`; the held variants `w.*` | `M/Definitions.JSON/gear-details.json` `modules`; `gear-details.armor.json`, `gear-details.weapons.json`; `G/scripts/people/DetailBuilder.cs` | **Fits.** Some style constants are still in C# (`DetailBuilder.cs` `RivetRootFraction`, `RollRootFraction`, `TabRootFraction`). |
| Shared gear details | The tier law Q1-Q7; finish raw to polished per class; `finishByFamily`; ink roles; `byMaterial`; surfaces, patterns and motifs; trim kits | `gear-details.json`; `G/src/Game1.Core/Looks/Details/TierQuality.cs`, `FinishRow.cs`, `GearDetailsConfig.cs` | **Fits, and is the strongest relative system in the game.** The pattern and motif vocabularies are C# lists, and the Q7 `length` row is read by no code. |
| Armor | Idioms (an edge kit per edge class, surface calls, a `sil3` bracket, a `sig4` signature); armor trim kits; `tagDetails` | `gear-details.armor.json` `idioms`, `trimKits`, `tagDetails` (the repository copy is a stub; the full rows are *(sandbox)*) | **Mixed.** 38 calls are bound to a named archetype ID. `tagDetails` is parsed but consumed nowhere. |
| Held items | Chassis default details; kind bindings (`w.wrap`, `w.fuller`, `w.bevel`); ornament (border, then band, then field); the sign stamp; finish; flair | *(sandbox)* `weapon-models.json` `chassis.*.details`, `ornament`; `gear-details.weapons.json`; `G/src/Game1.Core/Looks/WeaponModelLook.cs` | **Fits in shape.** Motif lists are absolute per chassis. |
| Creatures | Category role palettes; region rules (Set, Gradient, Band, Crack); decorative modules (`crystal.studs`, `embers`, `plates.*`, `spines.back`, `bubbles`, `glow.core`, `eyes.glow`); hue jitter | `creature-bodies.json` `categories.*.palette`, `modules`; region rules inside species parts | **Breaks.** Most region rules are authored per species part. Decorative modules are hosted by part ID. Species palettes are literal hexes with private keys. |
| Peoples | Feature option tables and weights, with climate; tones and accent; hair and beards; the energy-membrane film | `humanoid-kit.json` `races.*.features`, `tones`, `palette`; `G/scripts/people/LookAssembler.cs` `Substitution`; `G/scripts/people/godot/PeopleShaders.cs` | **The tables fit; the options break.** Each option is a hand-authored piece, not a generator setting. Tones are absolute hex ramps. |
| Colour bake | Material hex, then `trimValue` and value band, then villager mute, then the emit gate | `M/Definitions.JSON/material-palette.json`; `G/scripts/people/PieceBuilder.cs`; `G/src/Game1.Core/Looks/RoleTints.cs` | **Fits.** It is an ordered chain of multipliers on a material base. |
| Effects | Decorator binds (AT, ALONG, OVER); push-down of silhouette and colour; ornament and shed; grades | `G/scripts/tools/VisualSpec.cs`; `SkillGrammar.cs` (`PushSilhouette`, `Recolour`); `M/Definitions.JSON/weapon-fx.json` `grades` | **Fits.** The binds are code. |

**Amendment 2026-11-14 (R0; THIN §3 steps 4-8, §5, decision A1): the colour-role model.** The owner: "the usage of diverse coloring and layers with different colors combined with non-monocolored individual elements/layers would be incredibly helpful in raising the fiedliy of the build", and the trim and gold plate "are really just color or super super thin layers". The "Colour bake" row above (one material hex per item, then `trimValue` and a value band) is **superseded in part**: the material table stays the base of the main role's colour, and an item now carries **colour roles** beyond its material.
- **Roles:** `base`, `field`, `second`, `cord`, `accentMetal`, `trim`, `tie`, `brocade.ground`, `brocade.figure`, `mail.ground`, `mail.rings`, and for other items `glass`, `liquid`, `gem`, `emitter`, `stone`, `plaque` (`visual-designs.json` `colourRoles`; swatch words, VS1 API decision 28).
- **A colourway** maps each role to a material or swatch, a ramp and a finish row, with inheritance; an item that names only a material gets a derived one (plate = the material, fittings = a contrasting metal, lacing = dark leather, base = near-black cloth). Faction, style or role selects it.
- **Each outward ply steps value or finish** by default (`plyStep`, which generalises `trimValue`); neighbouring roles differ in value or finish.
- **Ramps rotate hue across value** (the reference's red lacquer runs h32 at L\*28 to h19 at L\*67); today's bake multiplies value only.
- **A look is authored as a value plan first,** with colour on top by role, under a saturation hierarchy (one dominant field, neutral or C\* 45-55; accents by value under 5% of the area; highlights less saturated than their base; cool darks under a warm field) and lints on the resolved look (value spread at least about 0.6, accent area, neighbouring roles, the ply step).
- **Named finish rows** (polished, brushed, matte, lacquer, oxidized, blued, gilded, blackened) and metal `f0` (physical reflectance, with a stylized reflection environment for gear, THIN §9) sit beside the swatches in `material-palette.json`; the luma ceiling applies to diffuse albedo only.
- **The material keeps its read:** the main armored role takes the item's material by default; a lacquer may colour it while the metal shows at worn edges and fittings. **Tier never changes a base colour** (§4.6's bans).

**Amendment 2026-11-14 (R0; THIN §3 step 6, §12; the plan's smaller call 1): the `tint` rung.** Every detail module keeps its presence and its count at every level; only its form changes by distance: `relief` (at most 0.001, the closest level only), `film` near, `ink` far. LOD1 and LOD2 carry no surface chart (PGS D168), so each detail ladder's LOD1 and LOD2 rung says **`tint`** or `none`: paint, inlays, role colours and patterned fields bake into the vertex colours of the covered vertices, weighted by coverage. A rung that says `ink` at a level with no chart is a load error, so nothing silently draws nothing. INK records carry the levels their ladder paints, so a level that draws relief draws no duplicate ink.

### 2.4 What a template publishes, and why it makes assets fit every body

"Fits every body" and "nothing floats" are interface rules, not tuning goals.

1. **A template publishes its body field.** That is its roles, named landmarks, regions (canonical `s` and `θ` spans), surfaces and sockets. It is derived from the built geometry, never typed in a builder.
2. **Every root publishes the host vocabulary.**
   - The host vocabulary is a closed, cross-domain list of host words in system config: `tip`, `rim`, `edge`, `dorsal`, `crown`, `guard`, `collar`, `flank`, `base` and the rest.
   - Each root maps every word to its own roles, regions, strata or anchors. A creature's `dorsal` is its spine region, a sword's `guard` is its guard slot, and a chest's `collar` is the neck edge of its outer stratum.
   - A family that may arrive by modifier on any template names its hosts only in this vocabulary, so it lands on bodies, armor and held items alike (§4.4).
3. **An L1 asset consumes what it names.** Examples: "the Head role's surface at latitude 40°", "the hanger edge of the torso", "ring at 30% of the sleeve", "every `tip`". It lands there on any body that publishes the name. A body that lacks it gets a recorded "no host" notice. It never gets a silent zero, and never a default coordinate.
4. **Attachment projects onto the host.** A root is seated on the host surface, and its depth is a fraction of the host radius. A buried post that hides a gap is not an attachment.
5. **Builders never hold body facts.** A landmark table written in builder code is a defect. The audits found two: *(sandbox)* `AssetField.cs` `LandmarkTable` and `LayerBuilder.cs` `LandmarkSeat`.
6. **The keep-out rule (amendment 2026-11-14, R0; THIN §10; requests AR4h-2 and the plan's smaller call 5).** A people's keep-outs are written once, as rules, never as a piece map. The first worn layer offsets the people's fit surface (the body with its keep-out cells removed and its feature parts excluded: crests, trailers, crowns, blades, wing roots), and the base suit paints none of those cells. **A keep-out whose target compiles to nothing is a load notice** naming the target and the vocabulary it was looked up in, never a silent empty set. A race part (`crest.*`, `talon.*`, trailers) is a valid target: it resolves to the coverage cells of the part it rides, through the kit's attachment, rather than to new per-race groups in the coverage vocabulary. **Every people's keep-out cell set is non-empty**, its count printed, and the gates check it on every people (no notices, nothing floats, keep-outs clear). Every worn step and edge kit takes the people's gear scale.

### 2.5 Evaluation order

For one entity, in this order:
1. Read its inputs from content data.
2. Classify its tokens, and pick the template and the permutation (§5.1).
3. Collect the modifier rows, and apply supersession (§4.12).
4. Fold the L2 parameters: proportions, stance, presence, and exclusive choices.
5. Instantiate the present components, including designs a presence add brought in (§4.4), and fold their L1 parameters.
6. Build the geometry, then derive anchors, regions, surfaces and the host vocabulary from it ("derive last, never transform a field", as the effect maker does).
7. Fold the L3 weights and bind details to the derived anchors.
8. Fold colour and finish, stage by stage (§4.3).
9. Generate the far LODs.
10. Run the lints on the resolved values (§4.13).
11. Report the budgets.
12. Hash the result for the caches and print the provenance.

§5.1 gives the steps in full.

**Amendment 2026-11-14 (R0; THIN §3 step 7): the finishing steps and the smoothing pass.** The owner: "I would make them modular, but then have a post processor that smooths and finished the surface of the shape", and "the armor is assembled with post processing connectors to unify the piece. While gradients can be used, sometimes connectors should be visible to". For worn and held gear, steps 6-8 above run as follows. The finishing is configuration of mechanisms that already exist, plus one new pass; there is no finishing subsystem and no `gear-finish.json`.
- **6a. Finish each piece's surface, before anchors are derived.** A conformal piece smooths on `t`, draws its rim section by the edge rule and keeps creases by `levels.sharpDeg`. A piece still meshed on the lattice (helm and toe-cap blobs, lames on blobs, every fallback region) runs the **smoothing pass**: non-shrinking, crease-locked, with sliver repair; every move is clamped, kept within half a cell outward and re-projected onto the piece's field, so masks, anchors and nothing-floats stay valid; it is deterministic (1 and 8 threads give equal bytes). A faceting metric (the mean normal deviation across mesh edges at eye8, its bound set beforehand) gates it.
- **6b. Derive** as step 6 says, plus the **junction anchors** where two assets meet.
- **7a. Connectors.** The default connector is a gradient: a value or finish gradient plus the **contact shade** (the inter-layer AO, its taps retuned to 0.001-0.012) at every piece edge. Visible connectors (throat plates, toggles, a hinge pin and ring, eyelets, piping, a fringe, a sash) are declared by the template by host word and land on junction anchors. Every exposed conformal rim draws a 2-4 px step line at eye8. Tent walls under hangs are retired.
- **7b. Held items** are one piece by design: continuous lofts through the block (no root notch), the bevel by the tier law and the material, the taper and terminal rows instead of constant-section capsules, and a contact shade at kind joints. A V-only fuse is optional: it is built only if the measured joint metric (notch depth in px, the contact shade's darkening of the joint band) misses its threshold.
- **8a. Finish and small effects:** the colourway (§2.3), the named finish rows and metal `f0`, and the static terms each faded by footprint like the existing INK fade: variation per element, tarnish, edge wear, a glimmer line with sparkles, film tint and iridescence; clearcoat at any tier.

### 2.6 The read ladder, and which channels serve each rung

The owner: "If you see an explosion you know that it is stronger than a gun ... at a distance that must be made obvious, imagine a silhoutte of a bird". Each rung is gated by a check at its own distance (§7).

| Rung | What it must tell | The channels that carry it |
|---|---|---|
| Far: silhouette | Category, size, and the power bracket: low tier (T1-T2) against high (T3-T4), armor weight, weapon class | L2 silhouette and stance. Size by tier stays the gameplay `VisualSize`. Tier carries the bracket because "tier carries shape" (q4): by **profile sharpness** (tip and edge sharpness, crisper outlines), by **tier rungs** (components a tier adds by presence, kept inside the template's envelope, §7.1) and by **rim and glow**, which read at distance. Never by bulk. |
| Mid: colour | Element, material, faction, role | Hue, value steps and large coloured texture (L3); element films |
| Close: detail | Quality, grade, craft | Detail density and shape, ornament, finish polish and flair (L3) |

**Amendment 2026-11-14 (R0; THIN §7): the far rung under thin armor.** Thin armor removes bulk from the far read, so the Far row's channels are made precise; nothing in it is withdrawn, and **thickness is never a channel**.
- **Armor weight reads from coverage and outline families:** heavy is the flared hanging cascades at shoulder and hem (the trapezoid the reference shows at a 40 px figure); medium a mail hem below the waist with little shoulder flare; light no hanging line. The flare angle and hang length are weight-scope bulk of the `hang` seat (a 0.15 sode lame at a 20-degree flare stands about 4 px past the sleeve at game14). Hems stay inside the width envelope (T13).
- **The power bracket reads from outline profile, plus rim and value:** the cut-line and terminal rungs (scalloped or notched hems, crest and finial profiles, sharper corners and tips), a static rim or glint at the silhouette, and a wider value spread with a brighter fitting accent at high tier. The fallback is a tier rung by presence inside the template's envelope.
- **What the old gates keep, and what is retired:** kept, the T1-against-T4 outline IoU below 0.85 at game14 and eye14, the weight rows (below 0.85, padded against mail below 0.92), and the shoulder 4 px past the sleeve at game14, now met by flare; **superseded**, the gates written in pixels of geometry (PGS D17's 0.015 proud and T3's 0.032 deep, D82's crown heights, D89's 0.012 tiles² opened-area bracket, a detail roll read as 0.015 proud), replaced by these outline, value and finish gates (THIN §7; the gate task W12).
- **Every new shader term fades by footprint,** so the far rung rests on outline and value masses and never aliases.
- Drill F (THIN §13.6, D1) measures it at game14, eye14 and a 40 px figure before the samurai drills are judged.

---

## 3. Share by purpose and design, not by name

### 3.1 The rule

The owner: "Not in name but in purpose/design. In the example for horns I would say separate. Because the horns of each species might be different."

**The one decision rule:**
1. **The substrate is always shared.** Every horn, crest, spine, mane, leg and wing is built from the same part kinds, repeat generators, mesher and far-outline rules. Improving the substrate improves everything. That is intended, and §7.4 proves it.
2. **A design family is shared only when the design is the same.** Sameness is proven by the duplicate lint (§3.4) or by the look page, and it is declared: one family with several owners, or two families joined by `sameDesignAs`. A shared purpose or a shared word is never enough.
3. **Otherwise each species, people or type owns its own family** on the shared substrate. That is the default, and it is the owner's horns.

### 3.2 What follows from the rule

1. **Parameter bases are the family's.** Two templates that use one family differ only by template-scope rows (adds and muls on the family's base), or by a parameter the family flags `perTemplate` (§4.3).
2. **Modifiers reach by purpose or by design.**
   - A row that targets `purpose: horn` reaches every horn family, through the purpose's interface parameters (§3.3). That is how "tier sharpens every horn" or "frost frosts every crest" is written once.
   - A row that targets `design: horn.ram` reaches one family, and may also name that family's private parameters.
   - Purpose targeting is the default for global, element, tier and grade rows. It is how a never-seen family receives the existing modifiers with no new rows.
3. **Fallback families.** A purpose may declare one `shared` fallback family. It is used when a modifier adds that purpose to a template that has no family of it, for example frost asking for a crest on a creature that has none (§4.4). The review sheet flags every use as "fallback family used", so a person decides whether that species should get its own family.

### 3.3 How a design family declares its identity

Every design family is a data row with these fields:

| Field | Meaning |
|---|---|
| `id` | Unique, namespaced by purpose, e.g. `horn.ram`, `crest.blades.versyn`, `digit.row.versyn` |
| `purpose` | One word from the closed purpose vocabulary (`visual-designs.json` `purposes`): body, torso, neck, head, arm, leg, foot, paw, hand, horn, crest, spike-cluster, mane, strand, ear, digit, claw, tail, wing, membrane, plate, shell, head-companion, eye, end-cap, shaft, blade, point, guard, grip, wrap, rim-repeat, studs, fringe, film, accretion, and so on. Adding a purpose is a data row. |
| `generator` | The substrate generator it configures |
| `owner` | `shared`, or the species, peoples or types that may use it. A named owner admits its descendants in the template tree (§4.11). |
| `sameDesignAs` | Optional. Families it deliberately matches; read by the duplicate lint |
| `version` | Its schema version. A change to its parameters ships a migration map for the template and permutation rows that name them, and a fitter re-run (§3.4) |
| `params` | Each parameter's `base`, `range` (hard clamp), optional `soft` range (review lint), `unit` (from the normalised units of R3), `kind` (§4.6), and the optional flag `perTemplate`. A `perTemplate` parameter has no family base: the template that places the component supplies it once. |
| `implements` | How it maps each interface parameter of its purpose: to one of its own parameters, or to an expression of them |
| `consumes` | The host it needs: role, surface, anchor type or host word |
| `publishes` | The anchors, regions and roles it adds to the field |
| `read` | Its read rung: `far`, `mid` or `close` |

**Purpose interfaces.**
- Each purpose word declares, in `visual-designs.json` `purposes`, a one-line definition and its interface parameters: a name, a unit, a kind and a meaning. A horn has `length`, `tipSharpness` and `curl`. An accretion has `presence`, `density` and `tipSharpness`.
- Every family of that purpose must implement every interface parameter.
- A row that targets by `purpose:` may name only interface parameters.
- A family that leaves one unmapped is a load error that refuses that family, never the row. So one family's L1 change cannot switch off a global row for every other family of its purpose.

An example (field names fixed when the stack is built; the values are illustrative):

```json
"horn.ram": {
  "purpose": "horn",
  "generator": "loft",
  "owner": ["golem"],
  "version": 1,
  "params": {
    "length":   { "base": 1.10, "range": [0.30, 2.20], "soft": [0.60, 1.60], "unit": "hostRadius", "kind": "shape" },
    "curl":     { "base": 300,  "range": [0, 540],      "unit": "degrees",    "kind": "shape" },
    "taper":    { "base": 0.18, "range": [0.05, 0.60],  "unit": "ratio",      "kind": "shape" },
    "ridges":   { "base": 6,    "range": [0, 14],       "unit": "count",      "kind": "detail" },
    "seat":     { "unit": "degrees", "kind": "shape", "perTemplate": true },
    "presence": { "base": 1,    "range": [0, 2],        "unit": "weight",     "kind": "structure" }
  },
  "implements": { "length": "length", "curl": "curl", "tipSharpness": "1 / taper" },
  "consumes": { "role": "Head", "attach": "surface", "at": "seat" },
  "publishes": ["horn.tip", "horn.base.ring"],
  "read": "far"
}
```

### 3.4 Lints that keep sharing deliberate

1. **A template that references a design family it is not an `owner` of, or a descendant of an owner, is a load error.**
2. **Possible duplicates go to review.** Two families with the same generator and parameter values within tolerance, and no `sameDesignAs` between them, raise a review warning: "possible duplicate; share it or say why not".
3. **Names are never matched across domains.** A lookup is by design ID within declared owners. Words that collide across systems are listed in §3.6 so a reader does not assume sharing.
4. **A family's version moves only with its migration.** A parameter change without a migration map for the rows that name the old parameters is a load error. The fitter re-runs on the templates that use the family, and provenance records the version.

### 3.5 Share the substrate; share the family only where the design matches

Each row below came from the audits, and each was checked against §3.1's rule.

| Purpose | What is shared | What stays separate |
|---|---|---|
| Spike or blade cluster | The `gen:clump` and `gen:tines` substrate, and the generated outlines | One family per user: Versyn crests (spined, frilled, cheek) and trailers; Nerrus crown and visor blades; Solteria head fins and veil fronds; creature `crest.dorsal`, `spines.back`, `frills.forearm`, `mane.radial` |
| Repeat along a path, or round a closed rim | The path-repeat generator and the tier spacing law. The rim repeat for gear is one design (the owner's "like rivets"). | The Arval ridge (an Arval family on the path repeat); creature `plates.carapace` and `armor.plates` (per species) |
| Digits, claws and nails | The digit-row generator (count, spread, claw caps, spur) | One family per user: Versyn talons, toe talons and heel spur; Nerrus toe blocks and nails; Solteria toes and talons; creature `feet.heavy`, `fists.heavy`, `hooked.tip` |
| Ears | The tapered-loft ear generator | Families per people. The Arval swept and short ears and the Solteria long and short ears have the same form in the audit, so they are a **candidate** for one family. They share only if the duplicate lint or the look page confirms it at VS8p. Planoman's round ear is a different design, with its own family. |
| Wings and membranes | `MembranePart` and the spar generators. The `membranes.energy` material and the `PeopleShaders` film are one **L3 surface**. The unfurl motion (`motion.wingUnfurl`, `WingUnfurl.cs`) is stylized once. | Wing families per user: the Solteria angel wing, creature `wings.feather`, the drake's leather `wings.membrane`, the cobra `hood.cowl` |
| Head companion | The mechanism (`shellWith head`), the same one G's traps and deltoids use | The Arval cranium, which is a section of the Arval head family |
| Strands along an edge or surface | The strand generator | Families per use: armor `a.fringe` (fur, fringe, feather); creature `ghost.fringe`, `mane.radial`, `ruff.chest`; people hair and beards. They share only where the lint confirms the design. |
| Conformal plate over a host | The conformal growth rule (`t_out + δ`) | Armor `cop` and `patch`; creature `pauldrons.slab`, `bracers.slab`, `armor.plates` (today fixed slabs at absolute offsets) |
| Edge profile (scallop, dag, vandyke) | One L3 design row per profile across armor and held edges | Creature wing and membrane edges and the Solteria membrane edge share the generator. They share the design only where the lint confirms it. |
| Crystal accretion on a surface | One shared family, `crystal.accretion` (`owner: shared`), landing by host word: creature crystal growth, a frost rime on a weapon guard or an armor rim | Golem crystal growth joins it only if the lint confirms the design (VS8c) |
| Shaft core and end cap | The shaft and end-cap generators | Bladed `grip.round`; the planned haft, pole shaft, arrow shaft and whip handle; pommel, butt, ferrule and knob. Families are shared only where the design matches. |
| A layer around a host | One law: the held over law (a scabbard around its blank) and the armor strata over `t_out` | |
| Proportion modifier by role | One mechanism: people builds (`armZ`, `legZ`, `limb`); creature stance thickness, `scaleBones` and `tierModulation`; module `planScale` | |
| Finish and material response | One set of rows: creature `shading.materials`; gear `finish` and `finishByFamily`; `material-palette.json` `pbr` | |
| Material colour | One table: creature `lexicon.colourWords` and `material-palette.json` `materials`, which today hold different hexes for copper, iron and bone | |
| Element identity | One row set, `visual-rows.json`, read by effects, creature bodies, the people sign stamp and the gear reserved-word lint (§4.2) | |
| Tier, as quality | One scope: gear `tiers` (TierQuality); creature `tierModulation`, `tierGlow` and `countPerTier`; weapon-fx `grades.tier`; SkillGrammar's tier-4 structure rule | |
| Grade (rarity and quality) | One vocabulary and one law, in place of `Rarity.cs`, `gear-looks.json` `rungs` and `weapon-fx.json` `grades` (three vocabularies and two combine laws today) | |
| Landmark publishing | One mechanism: people `canon`; creature module anchors; *(sandbox)* `AssetField.LandmarkTable` and `LayerBuilder.LandmarkSeat` | |
| Humanoid bodies | Open (§9.1). The creature `humanoid` category (plan nouns bandit, raider, knight, orc, goblin) and the people kit with gear are two humanoid systems today. | |
| Motion words and tempo archetypes | One data row per word, in place of four C# motion switches (`ImpactBurst`, `StatusAura`, `SkillCast`, `SweptAttack`) and five archetype-envelope switches | |

### 3.6 Same word, different design: keep separate

| Word | The different designs that share it |
|---|---|
| horn | Creature `horns.swept`, `horns.crescent`, `horns.ram` and in-row horns (per species, by the owner's rule); the bow's horn nocks; the gear `crest.horn` ornament |
| crest | The Versyn anatomical crest; `crest.dorsal` (a clump); beetle_armored's `crest` (a glow-stud scatter); the gear `crest` detail module (helmet haute, quillon finial) |
| embers | The `embers` module (a facet scatter on the torso) and beetle_titan's in-row `embers` (a blob scatter on its shell) |
| shell | The beetle `shell` part; the `BodyShell` status overlay; the armor `shell` layer kind |
| beak, brow, beard, hood, skirt | The `beak` module and slime_crystal's `beak` part; the Versyn brow slab and the Arval brow mass; people beards and the creature beard module; creature `hood.cowl` and gear hoods; the ground-clamp `skirt` flag and golem_stone's `skirt` part |
| tail, fin | The Solteria wing tail (the arch's lower rib) and the Nerrus ear fin, versus creature `tail.long` and `tail.fin` |
| families | Creature resolver families versus armor piece families |
| ladder, tier | The creature tier ladder (adds modules), gear `tiers` (polish axes) and weapon `ladder.lengths`. These converge by purpose under §4 into one tier scope with per-target laws. |
| archetype | The tempo archetype (pressure, deliberate, structure, volatile); the attack archetype categories; the layered-armor archetypes |
| shape | `visual-rows` shape words (element silhouettes) versus body-part and gear-part shapes |
| materials | `attack-rigs.json` `materials` (limb stroke style), `material-palette.json` `materials` (substance colour) and `shading.materials` (PBR class) |
| lunate, face, point, head | Three lunate silhouettes; the hammer-face slot, the shield-face slot and the `face.*` anchor kind; the bladed point law versus the pole spearhead part; the mace head versus creature heads |
| band, strap, variant, glow | The armor `band` kind, the `a.segment` bands variant and the INK band; the `strap` module, the `trim.strap.X` archetype and the held `w.wrap`; kit variants, the NPC variation index and weapon hash variants; the glow swatch role, the glow ornament and the gear glint |
| skill gesture, attack gesture | Different frames and meanings. They share the primitives (generators, Deform, Echo, the rig u-functions), not the tables. `beast_bite` and `aberration_devour` share the Gather u-function, not a gesture: the horns rule applied to effects. |

---

## 4. The modifier stack

### 4.1 Terms

| Term | Meaning |
|---|---|
| **Parameter** | A named, typed, ranged number owned by an L1 design family, an L2 template or an L3 combination |
| **Base** | A parameter's one starting value, supplied only by its owner (§4.3) |
| **Component** | An optional part of a template or combination: a horn, a mane, a cop, a guard, a rivet row, a film. A template declares its components, and a presence add may bring in one it does not declare (§4.4). |
| **Presence** | Every component's weight parameter. The component is drawn when its resolved presence is above 0. |
| **Exclusive group** | A slot whose candidates compete, such as a guard slot with bar, quillons and recurved quillons. The candidate with the highest presence wins. |
| **Modifier row** | A data row: an ID, a `when` selector (§4.11), a strength law, an optional `supersedes` list (§4.12), and one or more effects. Each effect is a layer, a target selector, a parameter, an operation and, where the channel has several, a stage. A row's scope is derived from its `when` keys. |
| **Scope** | The kind of fact that triggers a row (§4.2) |
| **Strength** | A number in [0, 1] that scales a row's effects. It comes from a closed list of laws (§4.3). |
| **Stage** | One step of a channel's fixed fold order (§4.3) |
| **Host vocabulary** | The closed list of host words that every root publishes (§2.4) |

### 4.2 Scopes

Every scope reads its facts from existing content fields, never from new tags written into content. The order column is the canonical sort order of §4.3.

| Order | Scope | Read from (read-only) | Baked or runtime | Example of what it does |
|---|---|---|---|---|
| 1 | global | Always on | baked | House style: stylization gain for the read ladder |
| 2 | domain | Creature, person, armor, held, effect **(superseded 2026-11-14 by VS1 API decisions 31 and 35 (P0-3, VS1b-fix; request P0-3-2), recorded by R0: the domains are declared in `visual-designs.json` `domains`: words with definitions (creature, person, armor, held, placed, vessel, stock, effect) and one-level groups such as `item` (armor, held, placed, vessel, stock), expanded at load. An entity is of exactly one word; `effect` is the one word the code reads, and the loader requires it)** | baked | Effects read thinner lines than bodies |
| 3 | category | Creature category; weapon class group; armor slot; skill domain | baked | The beast palette and the beast tier rungs |
| 4 | species or type | Creature family or species; people race; weapon class and form; outfit family; skill verb. A key matches the named template and all its descendants (§4.11). | baked | Wolf proportions; Versyn crest rows; `sword_1h` boxes |
| 5 | permutation | A named variant row on the chosen template, selected by the entity's name and tag words (`dire`, `elder`, `armored`, `titan`), or `hashPicked` (§5.1) | baked | `dire`: torso girth ×1.10, leg spread ×1.12 (illustrative values) |
| 6 | descriptor | Content tags, `metadata.tags`, item tags and NPC tags that are not template nouns or element, material, grade or permutation words. They are read through the descriptor vocabulary in system config, which maps each word to rows, to a handle or to an alias. | baked | "pack-leader" raises the alpha handle; "scaled" adds a scale surface; "studded" adds rivet density |
| 7 | material | Item material token or recipe hint; creature material and colour words | baked | The albedo base from the material table; copper's `word` stage |
| 8 | build or weight | People build; armor weight tag | baked | A broad build widens the shoulders; heavy armor raises the crown. Bulk belongs here, never to tier. |
| 9 | element | Tags, ability tags, name words and enchantment-lent elements, resolved through `visual-rows.json` and its aliases into an element set with shares (below) | baked | Frost moves hue toward frost, sharpens facets and brings crystal accretion |
| 10 | compound | Facts of two or more scopes in one `when`: category × element, species × element | baked | A frost beast with a mane: frost tips on the mane strands |
| 11 | tier | Item tier, creature tier; strength `tierQ` = (t−1)/3 | baked | Sharper, more precise, denser, more polished, more elaborate; never bulkier |
| 12 | grade | Rarity and craft quality, through one vocabulary and one combine law | baked | Ornament +1, glint from rung 3 (on the `flair` and `detail` kinds only, §4.6) |
| 13 | role | Player or villager; NPC role through `npc-looks.json` | baked | Villagers: saturation ×0.55 capped at 0.45, flair presence ×0; gear step +1 for veterans |
| 14 | faction, nation, place, climate | NPC facts | baked | Tabard tint; climate weights on feature options |
| 15 | ability or behaviour | `specialAbilities`, `aiPattern.specialAbilities`, behaviour words | baked | `howl_buff` raises mane presence |
| 16 | status | The runtime status set | runtime | A frost film, a burn lean, a stun droop |
| 17 | state or phase | Telegraph, recovery, corpse, dissolve | runtime | The telegraph lean, the recovery desaturation, the corpse grey |
| 18 | instance seed | The seed function of R13, over IDs | baked, applied last | Bounded jitter. It can never change structure. |

**The element set.**
- Every element is kept with a share. The primary is the highest rank.
- Equal ranks are broken by a declared element precedence in `visual-rows.json`, never by tag order.
- A rider's share is its rank over the primary's, times a global rider factor below 1 (a row in `visual-modifiers.json`), so a rider never equals the primary.
- Each row of `visual-rows.json` has a class. Only **presentation**-class elements count for bodies and gear. **Damage**-class rows (physical, slashing, piercing, crushing) reach effects only, and they are left out of the share computation for bodies and gear. A plain sword or a plain wolf therefore looks plain.
- An element whose own saturation is below `shading.leanMinSaturation` (today's `Leans` predicate, `BodyResolver.cs:155`) contributes to colour channels at share 0. Its other rows still fire.

**One presentation identity per entity.** A creature's body and its strikes resolve the same element set. Today a frost-tagged wolf swings white "physical" bites, because enemy strike visuals read only damage tags inferred from ability tags (`AttackProfileGenerator.cs`; `CombatWorld.cs` `EnemyAttackTags`). The visual-only carrier field `SweepSpec.VisualTags` is the seam that fixes this. Damage tags never change.

### 4.3 The formula (normative)

**The one base.** Each parameter has exactly one base, supplied only by its owner:
- a component's shape and detail parameters: its L1 design family;
- a skeleton's parameters (bone lengths, joint placement) and the identity base of every proportion handle: the root template;
- colour and finish: the L3 palette, tone ramp or material table that the template names. For gear albedo it is the material table;
- a parameter the family flags `perTemplate`: the one template that places the component, once.

A derived template or a permutation never supplies a base. Its per-species or per-variant values are rows at its scope against the base. Supplying a base anywhere else, or supplying a `perTemplate` base a second time in one template chain, is a load error (§4.8).

**Fold stages.**
- A channel may declare an ordered list of stages. Each stage folds against the previous stage's output, in its own declared space. The schema fixes the order; a row never does.
- Most parameters have one stage.
- The colour channels have these stages, which are today's palette order:
  1. `material`: the base swatch from the palette or the material table;
  2. `element`: in HSV;
  3. `word`: a colour or material word, as an sRGB blend toward the material table's swatch;
  4. `role`: in HSV (the villager mute);
  5. `seed`: the hue jitter;
  6. `encode`: the 8-bit print, including `RoleTints`' rule that steps saturation down one level until the printed colour keeps its cap.
- Why: today's palette pass is sequential (the element lean in HSV, then the colour word in sRGB, then the jitter), and the villager cap applies after its multiplier. A single pooled fold cannot reproduce either.

For one numeric parameter `p` of one component on one entity, in one stage:

```
b_s       the stage's input: b for the first stage, else the previous stage's output
adds      a_i · s_i                         a literal amount a_i at strength s_i
toward    f_i · s_i · (t_i − b_s)            an add computed toward a reference t_i (0 < f_i < 1)
muls      k_i ^ s_i                         k_i > 0; k_i = 0 only on a presence parameter
floors    F_j          caps    C_j           bounds: a reference, a factor of a reference, or a scope's declared bound

pre       = b_s + Σ a_i·s_i + T · Σ f_i·s_i·(t_i − b_s)
            T = 1, or towardMax / Σ f_i·s_i when that sum exceeds towardMax (a global row below 1)
raw       = pre × Π k_i^(s_i)
out_s     = min(min_j C_j, max(max_j F_j, raw))       a cap wins over a floor it crosses (a notice)

v         = clamp(out of the last stage, p.range)
```

1. **Everything is computed against the stage's input, never against a running value.** Inside a stage the result does not depend on the order in which rows are written or found. Between stages the order is the schema's.
2. **The fold is evaluated in a canonical order for bit-stable results.** Floating-point addition is not associative, so effects are sorted by scope order (§4.2), then row ID, then effect index, and summed in double precision. Resolved values enter recipe text at the fixed precision the canonical texts already use.
3. **`toward` is an add computed from data.**
   - Its target is always a reference: an element row's channel, a material swatch, a palette role, or the base times a factor (`{"to": "element.saturation", "scale": 0.5}`). A literal target is a load error.
   - Each `toward` is computed against `b_s` on its own, and they are summed. towardMax keeps the sum below 1, so it never becomes a full replacement.
   - On hue, `t − b` is the shortest signed arc. An arc of exactly 180° resolves to +180°.
   - Because each target is taken on its own, two near-opposite targets (fire and frost) never form a degenerate mean.
4. **Floors and caps are bounds after the multipliers.** A bound never moves a value already inside it, and since max and min commute, bounds stay order-free. Two of today's mechanisms are bounds:
   - the creature saturation floor `max(S, 0.5·S_element)` is a floor at `{"to": "element.saturation", "scale": 0.5}` in the element stage;
   - the villager mute is ×0.55 and a cap at the role's declared 0.45, in the role stage. That is `RoleTints.Mute`'s `min(S × 0.55, 0.45)` exactly.
5. **A neutral swatch inherits its hue.** A swatch whose saturation is below `shading.leanMinSaturation` declares its hue `inherit` (`null`, §4.10). Its base hue is the primary element's, or its own when there is none. An emissive swatch inherits hue and saturation the same way. That is today's "a near-grey swatch takes the element hue", written as a base rule rather than as a full-weight `toward`.
6. **One clamp, at the end.** The parameter's own range is the only clamp. Scopes express their limits as floor and cap rows, which provenance names.
7. **Hue is circular.** It wraps instead of clamping. Other colour channels clamp as declared.
8. **Counts.** An integer parameter is rounded after the clamp, as `floor(v + 0.5)`.
9. **Use `(1 + Δ)` factors.** A multiplier that would zero a channel for most entities is a defect. `AttackRig` learned this: `FrayAmp = mat.Fray × (1 + ripple × 3)` (`AttackRig.cs:1273`), because multiplying by `ripple` alone would have erased the fray of every "physical" strike.

**`toward`, floors and caps are proposals.** The owner approved add, multiply and presence (§1.1). These three forms exist to carry today's mechanisms exactly, and they are put to them at CP1. Until they answer, the conformance audit counts every row that uses them (§7.5). If they decline them, each such row becomes an add or a multiplier computed from data, and the equivalence fixtures show what moved.

**Strength laws** (closed; a new law is an amendment to this document):

| Law | Value |
|---|---|
| `one` | 1 (the default) |
| `tierQ` | (t − 1) / 3 |
| `atTier:N` | 1 when t ≥ N, else 0. This is how ladder rungs and gated rows are written. |
| `elementShare` | The element's share in the element set (§4.2): the primary is 1, and a rider has its rank ratio times the rider factor. Riders contribute instead of being dropped. |
| `grade` | Grade progress in [0, 1] from the shared grade vocabulary |
| `remaining` | Runtime: a status's remaining fraction |
| `phase` | Runtime: progress through a state |

The law `tierDelta` exists only on migration-only rows (§4.14).

**Presence:**
- A component's `presence` resolves by the same formula. Its base comes from its template: 0 means available but off, 1 means on. A design brought in by a presence add starts at 0 (§4.4).
- **The component is drawn when the resolved presence is above 0.** A component that declares `scalesWithPresence` multiplies its declared amount parameter (a count, or coverage) by its resolved presence.
- A multiplier of 0 removes the component whatever was added, because `(b + Σa) × 0 = 0`. This is the veto. Negation ("hornless", "no mane") is written this way, and so are the villager's lack of flair and the "basic" skill tag stripping ornament.

**Exclusive groups:**
- The candidate with the highest resolved presence above 0 is drawn.
- Ties go to declared order.
- If no candidate is above 0, the slot is empty. A slot marked `required` gives a loud MISS instead.
- Ladders and kind claims are written as presence adds on candidates.
- Provenance prints every candidate's score.

**Categorical channels** (a gait kind, a delivery kind, a motion word) each declare one owner. A template-owned channel (gait, delivery) takes the template's choice. An element-owned channel (an effect's motion word) takes the primary element's. No channel has two owners, and an exclusive group can replace either. Numeric channels always fold.

**Deduplication:** a modifier row contributes **at most once** per entity. When several triggers match it (a `frost` tag and the name word "Frost" both resolve to frost), its strength is the largest trigger strength, not their sum.

### 4.4 Targeting

An effect names a layer, a selector and a parameter:

```json
{ "layer": "L1", "select": { "purpose": "ear" }, "param": "tipSharpness", "mul": 1.15 }
```

1. **Selector keys are a closed list:**
   - `purpose`, `design`, `role` (a body role), `region`, `stratum`, `slot`, `kind`, `component` (a template-local name);
   - `host` (a host word);
   - `swatch` (a palette swatch role, such as `glow`) and `swatchClass` (`neutral`, `saturated` or `emissive`, published by the palette).

   Body roles and swatch roles are different keys. A list value matches any of its members. A selector by part ID, bone ID or archetype ID cannot be written (R8).
2. **A selector is strict.** An unknown key is a load error. So is a value that names nothing in any registry (a design, purpose, role, region or host word that exists nowhere). A stale name or a typo is refused, never silently "no host".
3. **"No host" is for values that exist but are absent on this entity.** A frost row aimed at manes finds no mane on a beetle. Provenance records "no host", and nothing is drawn.
4. **A presence add can bring in a design the template does not declare.**
   - A presence add aimed at `design: X`, on a template that does not declare X, instantiates X at base presence 0 plus the add.
   - Its attachment comes from the family's `consumes`. A family that may arrive this way names its hosts only in the host vocabulary (§2.4).
   - So frost's `crystal.accretion` lands on a wolf's `dorsal`, a sword's `guard` and `tip`, and a chest's `collar`, with nothing declared on any of them.
   - A template adjusts or vetoes such an instance only by relative rows.
   - A presence add aimed at `purpose: P`, on a template that has no family of P, uses P's `shared` fallback family and flags it on the review sheet (§3.2). With no fallback it is "no host".
5. **An effect that names an undeclared parameter for the selected family or kind is a load error.** A `purpose:` effect may name only interface parameters (§3.3).

### 4.5 Conflicts and ranges

Inside a stage the fold is commutative, so a conflict is simply two rows pushing one parameter in opposite directions. They combine arithmetically. There is no priority and no last writer.

1. **Specialize by supersession.** A row may declare `supersedes: [rowId, ...]` (§4.12). For each entity it matches, the named rows' effects are removed before the fold, and provenance says so. That replaces one global effect without vetoing the component for every other contributor. A presence ×0 stays for genuine negation.
2. **Prefer general pairs.** A pair is written at the most general scope that is true. "A frost beast with a mane" is `category` × `element` plus `has: {purpose: mane}`, not "wolf × frost". It then reaches every maned beast, including a lion that does not exist yet. A species-scoped pair whose effects target only purposes that other templates also have raises the lint "generalise this row?".
3. **Ranges bound runaway stacks.** A clamp is recorded in provenance as "clamped from x".
4. **Lint the stacks.** A value outside its parameter's soft range, or one moved by more rows than its declared review limit, goes to the review sheet. It is a prompt for attention, not an error.
5. **If a parameter seems to need priority, it is scoped wrongly.** Split it into two parameters instead of adding precedence.

### 4.6 What may modify what

Each parameter declares a `kind`, and the kind limits which scopes may touch it. These limits enforce the owner's standing rules by structure, not by review. A compound row gets the intersection of its parts' permissions.

| Kind | May be modified by | May NOT be modified by | Why |
|---|---|---|---|
| `shape` | Every baked scope except grade and role | Grade; role; runtime scopes; the seed beyond its jitter range | Shape is baked. "Silhouettes ignore grade, tier carries shape" (q4). Villagers are the same parts, muted. |
| `bulk` (girth, crown height, overall size, stance width) | Species or type, permutation, build or weight, element, ability; descriptor only for declared physique words; **and, amended 2026-11-14 (VS1 API decision 26, recorded by R0), the domain scope: one domain row may scale a domain's bulk, as `armor.thin` scales every armor layer step (the owner: "Everything should be more thing"). A domain row cannot tell one item's tier, grade or wearer from another's, so it cannot make bulk carry quality. Inside the `item` domains, element never moves bulk (a domain ban, below)** | **Tier, grade**, role, runtime scopes | "Tier is quality not bulk." Creature size growth by tier stays where it is: the gameplay scale `VisualSize` (`Enemies.cs`), which the visual system reads but does not change. |
| `hitBearing` (body core girth and stature, which the derived hit numbers read) | Species or type, permutation, build | All presentation scopes (R13) | "Hitbox should mirror the visual representation." Hit numbers derive from template and build, and pauldrons, gauntlets, held items and shields stay exempt, as the width-envelope rule says. |
| `structure` (presence and exclusive choices of components that read far or mid) | Every baked scope except grade and role. Tier only on components flagged `rung`, or whose family reads mid or close, and only inside the template's envelope (§7.1). | Grade; role; runtime scopes; the seed | Silhouette is decided at bake time, never by grade, and tier adds no bulk |
| `flair` (presence and amount of close-rung decoration: glint, glyph, hum, ornament, and any component whose family reads close or whose purpose is ornament or flair) | Every baked scope, grade and role included | Runtime scopes; the seed | Grade and role act here: the glint from rung 3, the villager's flair ×0 |
| `detail`, `colour`, `finish` | Every baked scope | none | |
| `emission`, `overlay`, `pose` | Every scope, runtime included | none | Runtime scopes act only on these kinds, so no runtime change rebuilds geometry |
| `jitter` | The seed, within its declared range | none | |
| gameplay numbers | nothing | everything | Presentation only (R13). They are inputs to the visual system. |

**Amendment 2026-11-14 (R0; THIN §6; VS1 API decisions 25, 26 and 29): the surface parameters and their kinds.** The thin, finished method carries information in finish, film and small effects, so the stack declares one shared **surface** once, in `visual-designs.json` `surface`, carried by every component that has a swatch, in every domain. No family, purpose, template handle or domain may redeclare one (a second declaration is a second base, §4.3). None is in plan units, none is `perTemplate`, none is hit-bearing.

| Parameter | Kind | Who may move it |
|---|---|---|
| Layer steps, crown, standoff; hang flare angle and length | `bulk` | weight, species or type, build, and the domain row (above); never tier |
| Cut-line profile choice, taper, terminal profile, bevel profile | `shape` | tier, material, style; never grade or role |
| Tier rung presence (a T3 crest, an added cascade lame) | `structure` | tier, only inside the template's envelope (§7.1) |
| `finish.roughness`, `finish.clearcoat`, `finish.f0Lean` | `finish` | every baked scope |
| `film.tint`, `film.strength`, `film.iridescence` | `colour` | every baked scope; element by `toward` (a colour reference on a colour scalar, API decision 27) |
| `glimmer.width`, `glimmer.strength`, `glimmer.sparkleDensity`; `glimmer.sparkleFlair` on players | `finish`; the last `flair` | tier, material, grade |
| `wear.tarnish`, `wear.edge` | `finish` | tier, material, style |
| `variation.amount` (its range starts above 0: never zero, decision A3) | `finish` | tier, material, role, style |
| `variation.phase` | `jitter` | the seed only |
| Colour roles and `plyStep` | `colour` | style, faction, role, material |

Tier, element and rarity act on finish and effects, never on bulk; tier and grade never change a base colour, and element leans only film, accent and lacquer hue (`toward`). The **domain bans** in `visual-modifiers.json` `bans` hold that as data inside the `item` group (they narrow this table, never widen it): element never moves an item's bulk; tier and grade never its base colour; weight never colours; the seed moves only `variation.phase`. A row whose `when` pins a banned domain is refused at load; any other row is refused per entity in the fold, with a provenance refusal (API decision 29).

### 4.7 Provenance

1. **Every resolved value can print how it was made**, for example:
   `length = 1.27  [base 1.10 (horn.ram); ×1.12 tier 4 (tier.quality.sharpen, tierQ 1.0); +0.03 frost (element.frost.horn, elementShare 1.0)]`
2. **Every entity's sentence lists:**
   - the template and the permutation, how each was chosen, and any fallback;
   - each scope with the trigger that set it;
   - each row that fired, and each row superseded;
   - each presence change and veto, and each design brought in by a presence add, with its host;
   - each fallback family used;
   - each "no host" effect;
   - each input token with its class, and each token that moved nothing.

   The last item matters because unmatched creature tokens such as "glacier", "rare" and "boss" leave no record today (`BodyRecipe.cs` keeps only ignored colours and notes).
3. **The existing sentence carriers extend.** They are `BodyRecipe` `Derivation`, `Sentence` and `Provenance`; `LookRecipe`; *(sandbox)* `ArmorSentence` and `HeldSentence`; and `VisualSpec.Describe`.
4. **Every recipe also records the IDs of every design family (with its version), template, combination row and modifier row it used.** That is the dependency index, which the review and drill 4 need.

### 4.8 Validation

| Load errors: the row, or the named family, is refused loudly | Notices: recorded and shown on the review sheet |
|---|---|
| An operation other than `add`, `mul`, `toward`, `floor` or `cap`, which includes any `set`, `=`, bare value or replace | A selector value that exists but is absent on this entity ("no host") |
| A base supplied by anything but its owner (§4.3), or a `perTemplate` base supplied twice in one chain | A clamp engaged; a cap that crossed a floor; `toward` scaled to towardMax |
| A `toward` with a literal target or a weight of 1 or more; a floor or cap whose bound is neither a reference nor a scope's declared bound | A soft range exceeded, or a stack over its review limit |
| A negative multiplier, or a 0 multiplier on a non-presence parameter | An input token that no vocabulary classifies |
| An unknown selector key, or a selector value that names nothing in any registry | A component whose geometry came out empty (today a fire beetle's embers report "+embers" and place zero facets) |
| An undeclared parameter for the selected family or kind; a `purpose:` effect on a non-interface parameter | A fallback family used; a template pick that fell back (§5.1) |
| A family that leaves an interface parameter of its purpose unmapped (this refuses the family) | |
| A scope not allowed by the parameter's `kind` (§4.6): tier on `bulk`; grade or role on `shape`, `bulk` or `structure`; tier on the `structure` of a component that is neither `rung` nor mid or close; any presentation scope on `hitBearing`; a descriptor on `bulk` for a word not declared a physique word | |
| A `when` with an unknown fact key; a `supersedes` cycle or an unknown row ID | |
| An element selector that does not resolve through `visual-rows.json` | |
| A duplicate row ID; an unknown strength law; a cycle in template inheritance | |
| A design family used by a template that is not its owner or an owner's descendant; a family version change without its migration | |
| A plan-unit value on an L1 parameter or a derived-template parameter | |
| A migration-only row in any file outside the test fixtures (§4.14) | |
| **(Amended 2026-11-14, R0; VS1 API decisions 31, 32 and 35; request P0-3-2)** A `when.domain` or ban domain that names no declared word or group; a malformed domain group; a `domains` block that does not declare `effect`; `element: "any"` beside another element word | **(Amended 2026-11-14, R0; the same decisions)** An entity whose domain is a group name, an undeclared word or empty: no row or ban that names a domain can reach it, so its provenance says so ("entity domain '...' ..."). A notice, not a refusal: nothing hashed moves |
| **(Amended 2026-11-14, R0; THIN §3 step 6, §10)** A detail ladder rung that says `ink` at a level with no surface chart | **(Amended 2026-11-14, R0)** A keep-out whose target compiles to nothing; a detail call that places nothing; a conformal piece built from a finer level because its own level's body has no vertex under it |

**A refused row refuses only itself,** and a refused family refuses only itself. Neither takes the whole grammar down. Today one held form that names a missing kind refuses every held item (*(sandbox)* `HeldGrammar.cs` lint).

### 4.9 Data and code homes for the stack

1. **Parameter declarations live with their owners.** They go on the design-family, template and combination rows: `creature-bodies.json`, `humanoid-kit.json`, `gear-details*.json`, and *(sandbox)* `gear-layers.json` and `weapon-parts-*.json`. Purpose interfaces, shared families, fallback families and the host vocabulary live in `M/Definitions.JSON/visual-designs.json`.
2. **Modifier rows live in system-config JSON.**
   - The proposed names are `M/Definitions.JSON/visual-modifiers.json` and `M/Definitions.JSON/visual-modifiers-elements.json`.
   - `visual-modifiers.json` holds the global, domain, category, tier, grade, role, material, descriptor, status and state rows, with the grade vocabulary, the descriptor vocabulary, towardMax and the rider factor.
   - `visual-modifiers-elements.json` holds the element rows and the compound pairs.
   - Species, type and permutation rows live beside their templates: the creature species files become templates and permutations, and the people races stay in `humanoid-kit.json`.
   - The schema in §4.3-§4.8 and §4.11-§4.14 is normative. The file names are fixed when the stack is built.
3. **The engine-free half is one implementation in `Game1.Core`** (R13).
   - The proposed home is `G/src/Game1.Core/Looks/Modifiers/`. It holds the parameter declarations, the `when` grammar and selector matching, the fold, provenance, validation, the canonical hash, and the seed function bit-equal to `StableSeed` (`Fnv1a64`, `Range`).
   - It also holds the attachment *record* (the host word or role, latitude, longitude and depth fraction), but not the projection.
   - Every domain resolver calls it and keeps its own geometry: the creature resolver and `BodyGeometry` (projection onto a creature surface); `RaceTree` and the people look path; the layered-armor composer and `AssetField` (projection onto a body field); the held grammar; and the skill and attack grammars.
   - The effect maker's engine-free half (the spec tree, the anchor field and the deform maths) moves to Core after CP1. Today it lives under `using Godot` in `G/scripts/tools/VisualSpec.cs`, which is why Core re-declared `BindMode` and the bodies declared their own generators.
4. **Cache keys carry the stack.**
   - A key whose text already prints every resolved value needs nothing more. `BodyRecipe`'s canonical text is one, so it gains no `|mods=` segment.
   - Every other key gains the canonical hash of the resolved parameter set, only when a row moved a value: `PeopleKit.BaseId` (today race, build and head only), `PieceBuilder` `RecipeId`, `LookRecipe.MeshText` and the held key.
   - The cache-key registries gain the new files. `PeopleCacheKey.Registry` and `BodyLibrary`'s `configHash` list `visual-designs.json` and `visual-modifiers*.json`, or hash the dependency record's families and rows. Without that, an edit to a shared family that fires no row would serve stale meshes.

   Without these, two differently tagged entities could share one mesh.

### 4.10 The existing mechanisms, re-expressed

Most of the stack already exists in pieces. This table is the fold-in map.

| Existing mechanism | Where | Today | In the stack |
|---|---|---|---|
| Tier proportion, thickness and count | `creature-bodies.json` `tierModulation`; `BodyResolver` `ApplyTierProportion` | Relative, but bulk, and derived routes only | Tier rows on quality parameters (count density, sharpness, glow, finish) on every route. The bulk terms leave the shipped catalog (§4.6) and survive only as migration-only rows (§4.14). |
| Tier glow | `shading.tierGlow` | Additive; 0 on species rows | Tier add on rim and glow, every route |
| Element lean (35% rotation, saturation floor, grey takes the hue, emissive takes the hue) and ±8° jitter | `BodyResolver.cs:2189-2233`, constants in C# | Relative, global, one size for all | An element-stage `toward` on the hue of saturated swatches, a floor on saturation, and `inherit` on neutral and emissive swatches (§4.3), in config, per element and per pair. The jitter is the seed stage. |
| The lean gate | `BodyResolver.Leans` (`shading.leanMinSaturation`) | An element row below the threshold leans nothing | The element's colour share is 0 (§4.2) |
| Colour word (a 0.5 blend in sRGB) | `lexicon.colourWords` | A blend, with its own hex table | A `word`-stage blend toward the one material table's swatch |
| Module nouns, ability modules, element shapes (7 of 26 words) | `lexicon`, `abilities` | Presence +1, routes 2-4 | Presence adds from descriptor, ability and element scopes, for every presentation element and every route. Designs a template lacks are brought in by host word (§4.4). |
| Negation ("-less", "no", "without") | `lexicon.negation`; `BodyResolver` `RemoveTagged` | Presence 0 | Presence ×0 |
| Category ladder | `categories.*.ladder` | Presence +1 by tier, routes 3-4 only | Tier presence adds with `atTier:N` on every route, on `rung` components inside the envelope. Species-specific ladders are allowed. |
| `scaleBones`, module `planScale` | `BodyResolver` `ApplyScaleBones`, `ApplyModule` | Multipliers keyed by bone ID | Multipliers keyed by role |
| Module `set` blocks (`feet.heavy`, `fists.heavy`) | `BodyResolver` `SetPart` | Absolute radii written for the plan-default part IDs | A `bulk` multiplier on the Foot, Paw and Hand roles |
| Builds (`armZ`, `legZ`, `limb`) | `humanoid-kit.json` `builds`; `RaceTree.ApplyBuild` | Multipliers; `fit` absolute | Build-scope multipliers. Fit is the template stature times multipliers. |
| Race posture degrees, motion scales | `races.*.posture`, `RaceTree.MotionFor` | Additive and multiplicative | Race-scope adds and muls. The pivot names a joint, not a height. |
| `gearScale`, `hit`, `restLeg`, `stature`, `featureApex` | `races.*` | Stored | Derived (R10) |
| Tier law Q1-Q7 | `gear-details.json` `tiers`; `TierQuality.cs` | Partly multiplicative, partly absolute endpoint lerps | Tier rows with `tierQ` and `atTier` laws, as multipliers on each module's own base |
| Finish raw to polished | `gear-details.json` `finish`; `FinishRow.cs` | A lerp | The raw end is the base, and a tier add of the finish row's own span (polished − raw) at strength `tierQ` |
| Ink roles, `trimValue`, value bands | `gear-details.json`, `material-palette.json` | Multipliers | Stay as L3 base factors |
| Villager mute | `RoleTints.Mute` | Saturation ×0.55, cap 0.45, emissive 0, then the 8-bit step-down | Role-stage ×0.55 and a cap at the role's 0.45, emission ×0. The step-down is the encode stage. |
| `stepBonus` (veteran +1) | `npc-looks.json` | Additive | A descriptor-scope add on the gear step |
| `tagDetails` (module or `paramShift`) | `gear-details.armor.json` | Parsed, consumed nowhere, empty | Descriptor-scope rows at any layer |
| Weight rows | *(sandbox)* `gear-layers.json` `byWeight`; `Archetype.Overlay` | Whole-value replacement | Weight-scope adds and muls on one base archetype |
| Outfit geometry overrides | *(sandbox)* `StrataPlacer.cs` (`g[k] = value`), capped by `oneOffCap` | Absolute | Outfit-template entries written as adds and muls |
| Outfit variants | *(sandbox)* outfit rows | Picked by hash | `hashPicked` permutations at the template pick (§5.1), outside the fold |
| Trait rows (kind claim, box scale, module) | *(sandbox)* `weapon-parts-bladed.json` `traits` | Per chassis, exact word, at most two rows | Descriptor-scope rows targeted by purpose, so every chassis responds to one row |
| Form business-end factor | *(sandbox)* `weapon-parts-bladed.json` `forms` | A multiplier | A type-scope (form) multiplier |
| Point and section law | *(sandbox)* `HeldGrammar.cs` point law | Overwrites the kind's profile (absolute `superN`, thickness re-derived) | Tier multipliers on the kind's own profile, so a leaf blade stays a leaf at every tier |
| Weapon grade (tier × rarity × quality; ornament + capped) | `weapon-fx.json` `grades`; `WeaponFx.cs` `WeaponGrade.For` | Relative | The grade scope: one vocabulary and one combine law for all gear |
| Grade rung (quality first, else rarity) | `GradeRung.cs`; `gear-looks.json` `rungs` | Precedence | The same grade scope |
| Armor and held pickers | `gear-looks.json` `subtypeFamily`, `familyFor`, `subtypeWeight`; *(sandbox)* the held subtype map | A silent default for an unknown subtype | The template pick's first source, with every fallback a notice (§5.1) |
| Skill tag families | `SkillGrammar.cs` `ApplyTagModifiers` | Mostly relative, in C#, with ad hoc combine rules (`Max`, overwrite, `RemoveAt(last)`) | Descriptor-scope rows in data. A removal is a presence ×0 on a named role, never "the last bind". |
| Element resolution | `VisualRows.Resolve` (`VisualRows.cs:290-319`) | Argmax; riders dropped; ties by tag position | An element set with shares, classes and a declared precedence. Numeric channels fold. Element-owned categorical channels take the primary. |
| Tint ledger | `BodyPose.cs`; `shading.ledger` | Weighted blends with weights summing to 1 or less | Runtime `toward` rows in the same fold, under towardMax |
| `null` versus the `"arcane"` sentinel | `VisualSpec.cs:99`, `SkillGrammar.Recolour` | A real element doubles as "inherit" | `null` means inherit, for every inherited channel (colour, finish, material) |

### 4.11 The `when` grammar

1. **Fact keys are a closed list,** one per scope of §4.2: `domain`, `category`, `species` (or `type`), `permutation`, `descriptor`, `material`, `build`, `weight`, `element`, `tier`, `grade`, `role`, `faction`, `nation`, `place`, `climate`, `ability`, `status`, `state`, and `has` (item 5). An unknown key is a load error.
2. **A species or type key matches the named template and all its descendants.** `{"species": "nerrus"}` reaches a people derived from Nerrus, which therefore inherits Nerrus's rows, feature tables and fit rules. `{"species": {"exact": "nerrus"}}` matches Nerrus alone. A family's named `owner` admits descendants the same way.
3. **Combinators** are `all`, `any` and `not`. A bare object is `all` of its keys.
4. **Comparisons** for the numeric facts tier and grade: `{"tier": {"gte": 3}}`, with `gt`, `gte`, `lt`, `lte` and `eq`.
5. **`has`** tests the template's declared components at base presence, before the fold, so it can never form a cycle: `{"has": {"purpose": "mane"}}`.
6. **The scope is derived from the keys.** A row never states it. A row with keys from several scopes is a compound row. It is sorted at the latest of its scopes and limited to the intersection of their permissions (§4.6).
7. **`domain` and `element` gain two forms (amendment 2026-11-14, R0; VS1 API decisions 31 and 32, built by P0-3 and frozen by P0-4).**
   - `domain` accepts a declared domain word or a domain group (`item`), alone or in a list, expanded at load into the group's members in declared order. A misspelt word or group is a load error of the row.
   - `element` accepts `"any"`, which must stand alone and is expanded at load into every key of `visual-rows.json`'s `elements` block whose class is presentation, in declared order: never a status, and never the damage family (physical, slashing, piercing, crushing), even on an effect. So **a new element is one row** in `visual-rows.json` (class presentation, a hue, its place in `precedence`), and it reaches every `any` row with no other edit (THIN §15, the `radiant` drill). `element.film` is written on `any`, byte-equal to the fifteen names it replaced. Named element groups in `visual-rows.json` are allowed by the plan but not built until a row needs a subset (API decision 33).

### 4.12 Supersession

1. A row may name other rows in `supersedes`. For every entity it matches, those rows' effects are removed before the fold.
2. Supersession is acyclic, and a cycle is a load error. It is recorded in provenance as "superseded by".
3. It removes rows, never components. A component brought by another row stays.

### 4.13 Lints after the stack

Every existing lint reads resolved values. Each is one of two kinds:
1. **Folded into the stack,** as a parameter range or a kind ban, so that no modifier can break it. Examples:
   - the people saturation limits become ranges on the people tone parameters;
   - `ChannelLint.RaceGlowRefusal` becomes a people-domain ban on `emission` for body roles other than the declared glow roles (the energy membrane, D196).
2. **A review gate,** run after the stack. At runtime, a never-seen combination that trips one is clamped and noted, never a MISS. Examples are the armor slot and stratum lints and the held prefix law.

VS1 fixes the final list, and the conformance audit counts any lint of neither kind.

### 4.14 Migration-only rows

Some of today's mechanisms cannot be written as normative rows: the derived routes' tier bulk (`tierModulation`), route 2's signed tier delta, and module hosts by part ID. Migration-only rows exist only to prove that the stack reproduces today's output (FOLD_IN §3.6).
1. A row marked `migration` may use the strength law `tierDelta` (the entity's tier minus its source member's, which may be negative), a part-ID or bone-ID selector, and a tier effect on `bulk`.
2. The loader accepts migration rows **only** from files under the test fixtures. In any shipped `visual-modifiers*.json` they are a load error.
3. They are deleted with the `Legacy` creature code at the flip.

---

## 5. How a never-seen tagged entity flows through

### 5.1 The pipeline (normative)

1. **Read.** Take the entity's content fields: category, tier, tags, name, narrative, abilities, subtype, material token, enchantments, rarity and quality, role, and NPC facts. These are read-only.
2. **Normalise and classify.** Tokenise, and apply the aliases (`visual-rows.json` `aliases`, the descriptor vocabulary's aliases). Classify every token: a template noun, a permutation word of the chosen template, an element, a material or colour word, a grade word, a descriptor word, or unclassified. Resolve **every** presentation element with its share.
3. **Pick the template.** The sources are read in this order, and the first that matches wins:
   1. for gear, the subtype map: `gear-looks.json` `subtypeFamily`, `familyFor` and `subtypeWeight` for armor, and the held subtype map for held items;
   2. a template noun in the tags;
   3. a template noun in the name;
   4. the category template;
   5. otherwise, a loud MISS.

   Rules of the pick:
   - The match is the exact normalised token.
   - When two nouns of one source match, the deeper template in the tree wins (the more specific one), and then the declared template order.
   - When the pick passes a source that should have matched, such as a subtype that the map lacks, the review sheet gets "fell back from X to Y".
   - There is no table keyed by entity ID (R1, R8). A shipped entity resolves by its words, as a new one does, and a test pins that every shipped ID resolves to its intended template and permutation.
   - A new outfit family or weapon class needs exactly one picker row in system config, plus its template.
4. **Pick the permutation.** A permutation word of the chosen template selects that named variant: "Dire" selects `dire`. A template that declares `hashPicked` permutations takes one by the identity hash instead, here, outside the fold, recorded in provenance. With neither, there is no permutation. Picking never copies an instance.
5. **Collect.** Find every modifier row whose `when` matches, apply supersession, and record the unclassified tokens.
6. **L2 fold.** Resolve proportions, stance, gait, posture, presence and exclusive choices.
7. **L1 fold.** Instantiate the present components, including designs brought in by presence adds (§4.4), and resolve their parameters.
8. **Build and derive.** Build the geometry in the engine, then derive anchors, regions, surfaces, landmarks, sockets and the host vocabulary from it.
9. **L3 fold.** Resolve detail weights, densities and shapes, and bind them to the derived anchors.
10. **Colour and finish.** Fold each colour channel stage by stage (§4.3).
11. **Far LODs.** Generate outlines and LODs from the result (`FeatureOutline` at build time, not baked).
12. **Lint and report.** Run the lints on the resolved values (§4.13) and report budgets. They are never cut.
13. **Hash and explain.** Hash the result into the cache keys, and print the sentence.

**Runtime.** Status and state scopes apply per frame to the `emission`, `overlay` and `pose` kinds only.

### 5.2 A new wolf

The input is a hostile named "Glacier Wolf": category `beast`, tier 4, tags `[wolf, frost, rare, aggressive]`, ability `howl_buff`. Nobody authored anything for it. The values below are illustrative.

| Step | Today (audited) | Under this system |
|---|---|---|
| Template | Route 2: the family "wolf" picks the nearest-tier member, wolf_elder (tier 3), and **copies its whole row** (`BodyResolver.cs` `FindFamily`, `BuildFromRow`) | The wolf species template (the noun "wolf" in its tags), derived from the quadruped plan through the beast category. No instance is copied. "Glacier" selects no wolf permutation, so there is none. |
| Tier | Delta +1 against wolf_elder: thicker limbs (×1.12), wider stance, head ×0.95, counts ×1.35, glow +0.25. No ladder runs on this route, so the tier-4 wolf has no tier-4 rung. Crossing a tier boundary swaps the identity. | Tier 4 (`tierQ` 1) sharpens claws, ears and mane tips, raises detail density, adds glow and polish, and adds the wolf's own tier-4 rung by presence, inside the wolf's envelope. **No bulk.** At the far rung it reads as high tier by its sharper profile, its rung and its rim. The same wolf at every tier, more elaborate as it rises. |
| Element | Frost leans the palette 35%, and the element's shape word `faceted` adds `crystal.studs` on the torso. These are the same studs and the same lean a frost golem, beetle or slime gets. | Global frost rows: hue toward frost and a saturation floor; a facet law on the spike-cluster and strand tips (interface parameters); emission on the eyes; `crystal.accretion` brought in on `dorsal` hosts. The pair row "a frost beast with a mane" puts frost tips on the mane strands and supersedes the accretion row, so it reaches every maned beast, not only wolves. A baked frost coloured-texture film on the coat (the same surface family as the Frozen status film). |
| Ability | `howl_buff` maps to `mane.radial`, already present | Mane presence +1, which scales its amount |
| Grade | "rare" reaches nothing | Grade "rare" raises ornament density by one step: a `flair` row, never the silhouette |
| Unclassified | "glacier" and "aggressive" leave no record | Listed as unclassified tokens on the review sheet, each to be classified as an alias, a row, or ignored with a reason. An alias row (system config) can map "glacier" to frost, but never has to. |
| Strikes | Bites draw white and "physical": the element comes only from ability tags | The strikes carry the same presentation element set and draw frost. Damage tags are unchanged. |
| Authoring needed | Any look beyond "an existing row, whole modules, a recolour" needs a new hand-placed row of 300-450 numbers. A new row then ignores its tags forever (route 1). | None |

The resulting sentence (illustrative):
`template wolf (noun 'wolf' in tags) · no permutation · tier 4: sharpen ×1.20, density ×1.35, glow +0.25, +rung wolf.t4 · element frost (tag): hue toward 0.35, floor, facets, +crystal.accretion@dorsal, film · beast+frost+mane: +mane frost tips, supersedes element.frost.accretion · howl_buff: mane +1 · grade rare: ornament +1 · unclassified: glacier, aggressive`

A "Dire Frost Wolf" goes the same way, and also gets the wolf template's `dire` permutation from its word "Dire", with no edit.

### 5.3 A frost sword

The input is `steel_longsword`, tier 2, damage tag `slashing`, carrying the `frost_touch` enchantment (`{type: slow, element: ice}`). Enchantment-lent elements are already read (`WeaponFx.cs` `WeaponLook.For`), and `ice` aliases to frost. `slashing` is a damage-class row, so it reaches the swing effects only and takes no share of the sword's look.

| Step | Today (audited) | Under this system |
|---|---|---|
| Model | The live game draws the legacy `sword_1h` step-2 parts (`weapon-models.json`), identical to a plain sword. The composed path *(sandbox)* differs only by a 0.016-tile engraved sign near the guard. | Bladed chassis, `sword_1h` class, `longsword` form, `steel` material, tier 2 (`tierQ` 1/3) |
| L1 | Nothing | Frost facet law on the blade edge and point. Tier sharpens relative to the kind's own profile. |
| L2 | Nothing | `crystal.accretion`, the one shared family (`owner: shared`), is brought in by the frost row on the sword's `guard` and `tip` host words. The `sword_1h` template declares nothing for it (§4.4). |
| L3 | The sign stamp; the hum (players only) | A frost hue `toward` on trim and ink; the inlay motif weight shifts toward a crystalline motif; a finish lean toward gloss; the sign stamp; flair (hum, glyph) for players only |
| Villager | Nothing at all: pixel-identical to a plain steel longsword | The same L1, L2 and L3 contributions, muted by the role scope. Flair presence ×0. |
| Other chassis | A frost trait would have to be repeated in every chassis file | The frost rows target purposes and host words (edge, point, guard, rim), so an axe, spear or bow gets them from the same rows |

The people spec's limit that keeps element off worn gear and out of silhouette vocabularies is superseded (§8). The rule that flair is for players only stands.

### 5.4 A new people

The input is a new people, the "kethri" (lizard-folk), arriving with descriptive words such as scaled, cold-blooded and tail.

| Step | Today (audited) | Under this system |
|---|---|---|
| Body | With no `set` or `add`, a new race is a Planoman clone under a new name. Anything else means hand-authoring absolute literals: four bone rows, about eleven part rows, the hanging arm, anatomy parts (a tail would be literal lofts, since race `add` refuses generators), heads, tone hexes and feature pieces. | The race template is G plus relative rows on G's handles and G's body-part families: leg length, torso and limb girth, head proportions, and neck and posture degrees. That is a dozen or so numbers. Where a Kethri part differs in design, such as a tail-bearing pelvis, it is a Kethri family. |
| Anatomy | Literal parts at race-frame coordinates | Choices among design families: a Kethri digit-row family on the shared digit-row generator (count 3, claw caps on); a Kethri-owned tail family, seated at a pelvis landmark; a Kethri crest family on the spike-cluster substrate |
| Surface | Absolute hex ramps | A base hue plus the shared ramp shape. "scaled" is a descriptor word that adds the scale coloured-texture surface in L3. "cold-blooded" is unclassified until the descriptor vocabulary maps it. |
| Derived numbers | Hit radius and height, rest leg, stature and feature apex all measured and typed in | Derived (R10) |
| Far LOD | Re-run the offline outline bake, and author any far twin by hand | Generated |
| Population share | Edit the other races' weights so the total stays 1 | One relative weight, normalised at load |
| Gear | Each garment authored on the race's own body | Fits through the canonical map. Keep-out rules (the tail) are written as rules. |
| Lab | Per-race rung tables typed in `PeopleLab.Races.cs` | Read rungs from data |

A people derived from an existing one inherits it. A template whose parent is Nerrus receives every `species: nerrus` row, the Nerrus families (their `owner` admits descendants) and the Nerrus fit rules, and it adds only its own rows (§4.11).

Placing a people in the world still needs a race field in NPC data. That is a known content gap, recorded in the systems brief's gap register, and outside this document.

### 5.5 A new outfit

The input is a medium chest of subtype `scale`, item tags `[armor, chest, medium, frost]`.

1. **The picker chooses the template.** The subtype `scale` names the scale outfit family through the subtype map, which needs one row for it. A subtype the map lacks, such as "brigandine", falls back to `familyFor`'s default with the notice "fell back from brigandine to padded", never silently.
2. **The outfit template (L2) names what covers what.** Arming coat under, a scale coat on the rigid stratum, a belt as trim. The archetypes own the geometry, the idioms own the edges, and the material owns the colour.
3. **A new L1 archetype only if no shared one fits.** A scale coat may be the hauberk with the `mail.scale` field pattern, which already exists.
4. **The idiom (L3) hosts by role.** It uses `stratum: rigid` and `kind: shell`, never an archetype ID. So any archetype of that role inherits the scale idiom's edges and signature.
5. **Scopes apply automatically:**
   - weight medium (bulk);
   - tier (quality);
   - material (colour and finish class);
   - frost, at every layer: a facet law on lame edges (L1), rime brought in on the `collar` host word (L2), and frost ink and finish leans (L3);
   - people fits by rule;
   - villager muting.
6. **What blocks this today.** `GearLook.For` checks the revision-3 kit (`TryFamily`) before the layered branch, so a layered-only family draws the placeholder. All outfit files are empty. Element has no path into armor.

### 5.6 What authoring is ever needed

| What arrives | Authoring |
|---|---|
| A new instance of a known species or type, with any tags | None |
| A new species or type of a known category | None required. It resolves through the nearest or category template with all its tag modifiers. A species template, a few relative numbers plus component choices, improves it. |
| A new part that differs in design (the owner's horns) | One design-family row on existing substrate, data only |
| A new element, material word or grade word | One row in its vocabulary (`visual-rows.json` with its class, `material-palette.json`, the grade vocabulary) plus its modifier rows |
| A new descriptive tag word | One descriptor-vocabulary row, mapping it to rows, a handle or an alias. Until then it is listed as unclassified. |
| A new outfit family or weapon class | One picker row plus its template |
| A new engine behaviour (a chain, a mechanism, a new primitive) | Code, requested as such |

---

## 6. Where quality tuning happens: the review loop

### 6.1 The loop

1. **Build the catalog.** It covers:
   - every shipped entity;
   - the drill fixtures (§7);
   - the cross products that matter: each template × each element × tiers 1-4; each held class × materials × tiers; each people × builds × feature options; each outfit × each people, player and villager.

   Render it at the read-ladder distances (silhouette far, colour mid, detail close).
2. **Judge the catalog, not one model.** For each gap, ask who shares it:
   - **All users of one design family or substrate generator:** an L1 change.
   - **All members of one template:** an L2 change.
   - **One combination, wherever it appears:** an L3 change.
   - **Everything that matches one tag:** that scope's modifier row.
3. **Make the change at that layer.**
4. **Re-render every user the dependency index names**, before and after, side by side. A change that helps its target and hurts another user is not done.
5. **Record what moved.** Each change is written up as a system change, with the catalog cells it moved.

### 6.2 Forbidden fixes, and when a permutation edit is allowed

- Editing one entity's numbers, colours or rim value, other than a permutation edit as allowed below.
- A palette or role-map edit made to pass one fixture.
- A camera, scale or lighting hack for one model.
- A hand-authored far twin.
- A per-ID override row, except the effect maker's single test-gated hook (`weapon-fx.json` `enchantmentOverrides`, which is empty). That hook exists only where a drawing would otherwise lie about a mechanic.
- Moving a gate by editing its data. The existing rule that tests type their own copy of each gate number stays.

**Editing a permutation is legitimate L2 work** when it changes only handles, presence and relative component parameters. It is judged across that permutation's whole catalog row: every tier × element × rung, for player and villager. One-cell, absolute, camera and lighting fixes stay forbidden. A newly shipped entity may gain a permutation, written as relative rows, only when its words and tags cannot reach the intended design through the scopes.

### 6.3 Worked examples from the audits

| Gap | How it was fixed (per instance) | The layer it belongs to | The system change | Who else improves |
|---|---|---|---|---|
| **The Arval head** | Its head, jaw, eye and cranium numbers were rewritten, and a far twin (`cranium.far`) was authored by hand (`humanoid-kit.json` `races.arval.add`, the `_why` note) | L1, L2, engine | L1: the Arval head family, a change of the head design: cranium, muzzle and jaw sections written in head radii, with the dome as its cranium section. L2: the Arval template's head handles as rows on G's head-family base, with eyes and jaw placed by head-surface latitude and longitude, so they move with the head. Engine: the far twin is generated. | Every people with a domed head or a head companion, through the shared head-section substrate. Every head-proportion row now moves eyes and jaw together. |
| **The Versyn spikes** | `crest.spined` has 11 hand-placed spikes with an alternating 18° splay. `frilled` ("spined at 0.7 length") is stored as its own spikes. Thirty outline parts were baked. The heaviest combination ran over its mid budget. | L1, L2, engine | L1: a Versyn spike-and-blade cluster family on the shared `gen:clump` and `gen:tines` substrate, with count, length (× head radius), splay alternation, fan, tip taper and gradient. L2: `frilled` is a permutation (length ×0.7). The tier scope sharpens and densifies. Outlines are generated, keeping the full span of their parts. | Nerrus crowns, Solteria fins, Versyn trailers, creature `crest.dorsal` and `spines.back`, through the shared substrate. Their design families stay their own. |
| **Floating rims** | Module anchors are absolute lifts fitted to wolf_grey's skull and chest. Roots are kept grounded by buried posts (`horns.swept`'s post sits 0.20 below its anchor). Point ornaments round a rim were placed piece by piece. | L1, L3, checks | L1: attachment projects onto the host surface, with root depth a fraction of the host radius. L3: one path-repeat round a closed rim ("like rivets"), with spacing from the tier law, so higher tiers set copies closer and sharper, not bigger. Checks: the existing no-float gates run on every catalog cell. | Every component on every host and template |
| **The mail** | The owner: "The mail is not really visible ... don't forget you can color and you can texture and you can texture with color." | L2, L3 | L2: mail is a stratum under the rigid plates, exposed at gaps. That is already the strata design. L3: mail readability is the mail surface's coloured texture plus the per-stratum value step, tuned once. Not by darkening one outfit's mail. | Every mail-under-plate outfit on every people, with villagers muted |
| **The membrane** | The owner: "the soltera wings should gain energy membrane so they actually become wings not arches"; "the wings shouldn't unfurl like an insect but like an angel". The membranes and ten feathers were placed spar by spar in the Solteria block. | L1, L2, L3 | L1: the Solteria wing family, its own design on the shared `MembranePart` and spar generators, spanning named stations. L2: the wing seated at a spine seat, with arch span a fraction of shoulder width, and the shared unfurl motion (`WingUnfurl`) stylized as an animator would. L3: the energy-membrane material and film (`material-palette.json` `membranes.energy`, the `PeopleShaders` film), one shared surface. | Every wing that adopts the film, creature `wings.membrane` among them, and every future winged people or creature through the substrate. Their wing families stay their own. |
| **The wolf mane** | `wolf_dire`'s review rounds changed its mane petal count 22, then 16, then 13, and its rim .30 to .12, in its own row | L1, L3 | L1: the strand generator's density and the wolf mane family's base count. L3: the dominant-swatch rim rule (`BodyMesher.cs`). Judged on every maned beast. | Every maned or ruffed creature |
| **The Nerrus crowns** | The accent ramp was nudged hex by hex | L3 at the template | The tone relation ("accent = skin + a value offset") at the Nerrus template, judged across all five tones at every camera | Every tone and every future tone |

---

## 7. Acceptance drills

The drills prove the system rather than describe it.
- Each runs headless, is deterministic, and keeps its thresholds in the drill's own config.
- A threshold is set once, from a stated basis, before anything it judges is measured. It is never tuned per entity.
- Time targets are wall-clock on the development machine.
- Every drill reports what it measured, rung by rung, even when it passes.

### 7.1 The new-wolf drill

- **Setup.**
  - A test-fixture hostile definition: name, category, tier and tags only. It is a JSON data file under the test fixtures, read by the drill's loader, and it is never written into content JSON.
  - Run it at tiers 1-4, and for each presentation element in `visual-rows.json`. The "Glacier Wolf" of §5.2 is the reference case.
  - A second fixture, "Dire Frost Wolf", must resolve to the wolf template plus its `dire` permutation.
- **Pass criteria:**
  1. **Zero edits.** The git diff touches only the fixture files: no C#, and no template, design-family, combination or modifier data.
  2. **The right template and permutation** at every tier. The identity key (the template, the permutation, and the set of present components that are not tier rungs) is the same at every tier, so no tier boundary swaps the identity.
  3. **Every token accounted for.** Every input token appears in provenance as a contributor or in the unclassified list. The drill reports how many are still unclassified.
  4. **The tags reach the layers.** For each scope that has rows (species, element, compound, tier, grade, ability, descriptor), at least one contribution shows at each layer the rows target. For element, there is at least one L1 parameter, one L2 presence and one L3 value. Every presentation element row contributes at least once on a quadruped. An element that does not fails the drill and is named.
  5. **The read ladder, rung by rung:**
     - **far, the category:** the silhouette matches the untagged wolf's **at the same tier** within the silhouette threshold, so it reads as a wolf;
     - **far, the power bracket:** T1-T2 and T3-T4 are separable at the far distance by a tier-carried cue (profile sharpness, a tier rung, rim and glow), on the untagged wolf and on the tagged one;
     - **the envelope:** from T1 to T4, the far-rung bounding width, height and silhouette area grow only within the tier length allowance, tier rungs included;
     - **mid:** the colour distance and the texture contrast (a luminance-pattern or edge-density difference) from the untagged wolf are above their thresholds, so the frost reads by colour and by coloured texture;
     - **close:** detail density and the component counts per purpose rise from T1 to T4.
  6. **Generic checks pass:**
     - nothing floats: every attached root lies within the no-float tolerance of its host surface;
     - every spike, fan or sheet feature has a generated far outline at least as wide as its parts;
     - all lints pass;
     - budgets are reported.
  7. **Deterministic.** Two runs give identical recipe and mesh hashes, which differ from the untagged wolf's.
  8. **Fast.** From fixture to review sheet in 5 minutes or less.

### 7.2 The tagged-weapon drill

- **Setup.** Fixture items, as data files, on a sword, then an axe and a bow as their chassis are typed: tags and enchantments only (frost, fire, a lent element, a rider pair such as fire with lightning). Each is held by a player and by a villager.
- **Pass criteria:**
  1. **Zero edits.**
  2. **Element at every layer.** The element contributes at L1, L2 and L3 on every chassis, and **from the same row IDs** on every chassis. That includes the accretion brought in on host words that no chassis declares (§4.4). The provenance proves it.
  3. **Riders count.** The rider of a pair contributes at its share.
  4. **Villagers.** A villager's copy shows the same non-flair contributions, muted, with flair presence 0. A player's copy adds flair.
  5. **Tier is quality.** Between tier 1 and tier 4, slot-box width and thickness are unchanged, and length grows only by the tier length row (×1.00 to ×1.06). Sharpness, density, finish and ornament rise. At the far distance, T1-T2 and T3-T4 are separable by a tier-carried cue inside that envelope.
  6. **Mid rung.** Colour and texture contrast against the plain item, as in §7.1.
  7. **Deterministic, and 5 minutes or less.**

The armor slice (FOLD_IN VS6a) runs the same far-rung bracket and envelope checks on the heavy outfit, T1 to T4.

### 7.3 The new-family drill

- **Setup.** Add one new design family, or one new template, as data. Run each of these once, as it becomes buildable:
  - a horn design for a species that has none;
  - a curved blank for a "katana" form;
  - a "scale" outfit;
  - a new people's tail;
  - a people derived from Nerrus, which must inherit Nerrus's rows, families and fit rules (§4.11).
- **Pass criteria:**
  1. **Zero C#,** unless the family needs new engine behaviour. That case is reported as a code request and counted as a finding, not a pass.
  2. **The existing scopes reach it with no new rows.** Tier, element, material and grade rows contribute to it through purpose interfaces, host words and role targeting.
  3. **A bad row is contained.** A deliberately broken copy of the row refuses only itself, with a loud MISS, and the rest of the grammar keeps working. A family that leaves an interface parameter unmapped refuses only itself, and the global rows still reach the other families of its purpose.
  4. **Generic checks.** Lints, outlines and budgets pass, as in §7.1.
  5. **Fast to author.** Writing the family takes 30 minutes or less once its design is decided. Rendering the catalog cells that use it takes 5 minutes or less.

### 7.4 The one-change-improves-all drill

- **Setup.** Pick a substrate generator or design family used by at least three templates in at least two domains, for example:
  - the spike-cluster substrate;
  - the strand generator;
  - the rivet head profile;
  - the membrane film;
  - `crystal.accretion`.

  Change one style parameter.
- **Pass criteria:**
  1. **The diff equals the dependency.** The set of catalog cells whose mesh or material hash changed is **exactly** the dependency index's set of users. A missing user means a hidden copy. An extra cell means an accidental coupling.
  2. **Every changed cell is on the review sheet,** before and after.
  3. **Zero per-entity edits.**
  4. **The inverses hold.** Changing one template changes only its members. Changing one scope row changes only the entities its selector matches.
  5. **A base change moves every user.** Change one family's base, and every template that uses the family moves. The base is the family's alone (§4.3), so no template holds a hidden copy of it.

### 7.5 The standing conformance audit

This runs on every build and is reported rather than gated until the migration ends. It counts:
- modifier rows with an absolute operation, or a `toward` at a literal target. These are 0 by construction, since they are load errors;
- rows that use `toward`, `floor` or `cap`, until the owner's CP1 answer on them;
- targets by part, bone or archetype ID, and migration-only rows outside the test fixtures;
- L1 or derived-template parameters in plan units, and bases supplied by anything but their owner;
- stored derived values;
- per-instance geometry rows. These must reach 0. The audit lists them until then;
- C# tables that should be data (gestures, palettes, motion and archetype switches, the glyph table);
- design families used outside their declared owners, and fallback families in use;
- shipped tags still unclassified;
- lints that are neither folded into the stack nor a declared review gate (§4.13).

---

## 8. Relationship to the existing specs and the effect maker

### 8.1 Precedence

1. **This document governs.** `CREATURE_BODIES_BUILD_SPEC.md` (CBS), `PEOPLE_AND_GEAR_BUILD_SPEC.md` (PGS) and `MODULAR_VISUAL_THEORY.md` (MVT) remain the build references for every mechanic that does not conflict with it: the mesher, the rig, sockets, the strata algebra, the held pipeline and the detail library.
2. **Each conflicting section is struck through at that spec's next revision,** in its own convention of striking through and pointing to the new home, with a pointer to the section here.
3. **Until then, the table in §8.2 is authoritative.**

### 8.2 Known conflicts and their resolution

| Existing rule (where) | Resolution here |
|---|---|
| A species row is authoritative. Route 1 skips every tag, element, ability and tier modifier, returns the palette before any lean, and sets tier glow to 0. (CBS §2.10; `BodyResolver.cs:2187`, `:1445`, `:1752`, `:1782`) | R7. Every route runs the stack. Species rows become species templates and permutations. |
| Plan defaults copy shipped species (CBS §2.6) | Root templates own their geometry, and species derive from them |
| A family is the nearest-tier member copied wholesale (CBS §2.10) | A family is a species template. Its members are permutations. Tier comes only from the tier scope. |
| Tier on derived routes thickens limbs and widens stance; shipped rows are authored per tier (CBS §4.1) | Tier is quality on every route (§4.6). Size by tier stays the gameplay `VisualSize`. |
| The derived palette's constants are in C# (CBS §4.3; `BodyResolver.cs:2211`, `:2217`, `:2226`, `:2231`) | Element and seed rows in config, per element, per category and per species |
| Modules are fixed blocks hosted by part ID; `set` blocks replace fields (CBS §2.8) | Parametric design families hosted by role or region. Patches are adds and muls. |
| The lexicon (module nouns, element shapes, negation, colour words) | Selectors and rows in the stack. Negation is presence ×0. |
| Race blocks `set`/`add`, merged as whole-field replacement (PGS §3.1.10; `RaceTree.Merge`) | A race is G plus relative modifiers. Features come from design families. |
| People bodies resolve through a tagless stand-in, "so no tag, colour word or tier can lean a person's palette or add a module" (PGS §5.1; `BodyResolver.cs` `ResolveRow`) | People run the stack. The role scope governs villagers. At identity modifiers the result reproduces G exactly: the Planoman inertness proof and its fixture stay. |
| Builds restate fit, hit, rest leg, feature apex and stature per race; a weight-sum-to-1 lint (PGS §3.1.10) | Derived values (R10); relative weights normalised at load |
| The far outline is an offline bake; `cranium.far` is hand-authored (PGS §3.1.11) | Generated at build time |
| The race numbers are restated in the spec and have drifted from the JSON (PGS §3.1.10-§3.1.11) | R14 |
| Element on worn gear is the accessory hum only (PGS §2.5.3) | Element modifies every layer of worn and held gear. Flair (hum, glyph, glint) stays player-only, a role-scope presence. |
| Element-like words are kept out of silhouette and relief vocabularies (PGS §3.7.6) | Narrowed to naming. A gear kind, variant or motif may not be *named* with an element word for a non-element meaning. An element's own rows are how it is meant to reach silhouette and relief. |
| Tags are bounded to close range, at most three rows per item, never on bracket hosts (PGS §3.8.17) | Tags modify any layer through the stack. The bounds become parameter ranges, kinds and provenance. |
| Weight rows replace whole values; outfits may override geometry absolutely on 10% of placements (PGS §3.8.15, §3.8.19.2) | Weight-scope rows on one base archetype; outfit entries as adds and muls. Bulk still belongs to weight. |
| Idiom calls are bound to archetype IDs (PGS §3.8.10) | Host by role, kind or stratum |
| Landmarks are published by the body field (PGS §3.8.1), yet builder code types them | The spec's rule is enforced: the body publishes, and the builders read |
| Kinds are scoped per chassis file; traits are per chassis and exact word; the point law overwrites the kind; the sign is the only element read (PGS §3.9) | Design families cross chassis by purpose. Traits and element rows live in the shared stack. Tier acts relative to the kind's own profile. Element reaches every layer. |
| A new class needs a legacy `weapon-models.json` row before the composed path will draw it (`WeaponModelLook.cs`; `NpcLook.Held.cs`) | The composed path stops depending on the legacy rows |
| The MVT §5 modifier model (additive delta, multiplicative intensity, stack factor, clamp), only partly built | Realised by §4 |
| `VisualRows` argmax; riders "tint" in the docs but not in code (`VisualTheme.cs`) | Shares fold the numeric channels (§4.3) |
| Effect tables in C#: gestures, palette, archetype envelopes (five copies), motion words (four copies), the glyph table | Data rows in system config, with the same ops |
| **Rows added 2026-11-14 by R0 (the thin, finished method; THIN; decisions A1-A4 approved by the owner on 2026-11-01, the plan's calls approved with his go on 2026-11-13).** | |
| Baked albedo of a gear part = its material; colour carries material only (PGS D15, D18) | **Decision A1** (the owner: "the usage of diverse coloring and layers with different colors combined with non-monocolored individual elements/layers would be incredibly helpful"). An item carries colour roles beyond its material through a colourway (§2.3); superseded **for the non-main roles only**. Kept: the main armored role takes the item's material by default |
| Ornament and inlay are value-only; no second metal hue until O27 is answered (PGS D143, O27) | **Decision A1.** Gilt and a second metal are allowed, as roles (`accentMetal`, inlays as paint) |
| Tier never carries hue (PGS D70, D120, D121, D188) | **Decision A2** (the owner: "Say a blue-ish hue, a slight glimmer on the edge, etc."). Tier moves finish and film on named roles (F0 tint, gloss, glimmer, tarnish, temper film); superseded **for finish and film only**. Kept: tier never changes a base albedo, and never bulk |
| Precision jitter falls to 0 at T4 (`gear-details.json` `tiers.jitter`; PGS §3.7.8 Q5) | **Decision A3** (the owner: "slight variations in color, tarnish, and texture throughout will provide an aspect of realism"). Variation and tarnish at every tier; `variation.amount` falls to about 0.4 of T1's, never 0; `variation.phase` is the seed's |
| A minimum shell thickness `tMin` 0.014, bands 0.015 proud (PGS D80); layered strata at `deltaMin` 0.008 with the κ·cell masking (PGS D117) | **Decision A4** (the owner: "Everything should be more thing"; "a more 2d style armor with only a bit of 3d"). THIN §4's targets (steps 0.002-0.006, face-by-face totals, a suit of 0 thickness) on the conformal emitter (§2.1), which masks by coverage; below about 0.002 a layer is paint. D117's κ·cell rule, measured along the inner vertex's own normal (request AR2b-3), stays for lattice-meshed pieces and fallback regions. D80 keeps binding the revision-3 kit until the cut-over |
| Visibility gates in pixels of geometry: each tier step 0.015 proud and T3 0.032 deep (PGS D17); shoulder crown heights 0.030-0.060 (PGS D82); T2 against T3 by 0.012 tiles² of opened silhouette (PGS D89); a detail roll read as 0.015 proud | Retired; replaced by outline, value and finish gates (§2.6 amendment). Kept: D89's outline IoU signature, the weight rows, D82's 4 px past the sleeve met by flare |
| The nine layer kinds, each a code path (PGS §3.8.3); tent walls under hangs | Kind rows over four paths, the element field's modes and the paint kind (§2.1 amendment); tent walls retired (the finishing steps, §2.5 amendment) |
| A plate's `ridge medial` echoed by the pitch law into staves over a face (request ARfix2-1) | A `medial` ridge is **one keel**; fluting appears only where a row says `ridge flute` (the plan's smaller call, approved with the go: "I approve everything") |
| A bow's edge ornaments always fall back with a notice (request WE/3 item 2) | Decision (a), approved with the go: a limbed chassis passes no edge to `SweptAttack`, and a bow sheds from today's anchor by rule until a bow's ornaments are designed (PGS §5.14.3) |

### 8.3 What is kept, unchanged

- **Presentation only.** No model, pose, look or setting moves a hit or a number. The parity traces keep printing their recorded values.
- **Determinism.** No RNG, no clock, no frame index. Stable seeds of IDs. Seeds perturb and never change structure.
- **The miss posture.** An unknown word or a missing required piece is a loud MISS. Something that was never claimed is a silent absence. The missing-file and missing-row degrade rules of the effect maker's configs stay.
- **Derive last.** Anchor fields are derived after every operation, never transformed.
- **Budgets.** They are priced and reported, never used to cut detail. Named exceptions are recorded.
- **The substrate.** The mesher, the part kinds and the generators are kept as built. `MesherVersion` moves only by decision.
- **Lints.** Every existing lint runs on resolved values, after the stack.
- **Content JSON is read-only.**
- **Enemy goldens, changed only on purpose.**
  1. Moving the shipped creatures onto templates first **re-expresses** each one as a template and a permutation. Each is then judged by the fitter's residuals at its own facts (template, tier, grade, abilities, nouns, elements and seed), against thresholds frozen before any fit (FOLD_IN §4.1). Byte equality is required of the identity check and of the equivalence fixtures, not of the re-expressed species, whose parts now come from L1 families.
  2. A species whose residual is a template finding keeps its `Legacy` look until the template gains what it lacks and the rebuild matches or beats the shipped look. Accepting a loss is the owner's decision, per finding, with before-and-after pictures.
  3. Only then may tuning change a look.
  4. Each re-baseline of an enemy golden is a recorded decision.

  The Planoman fixture is stricter: it stays byte-equal through the whole migration.

### 8.4 The effect maker as the model

The effect maker already works the way this document asks. Every tuning point there is a row or a template, never a single skill. A dump confirms it: 41 skills give 41 distinct effects with no per-skill data. Each domain copies these habits from it:
1. **Axis ownership.** Each input owns one channel (`SkillGrammar.cs` header; weapon grades "never hue, shape, motion or structure").
2. **A fixed derivation order.** Each stage reads only earlier stages, and the push-down passes and seeding run last over the finished tree (`AttackRig.cs` derivation stages; `SkillGrammar.cs` `PushSilhouette`, `SeedBinds`).
3. **Unit space plus one root scale, applied once** (`VisualSpec.cs` `Assembler.Build`).
4. **Frame-relative authoring with named mounts,** never coordinates (`AttackRig.cs` `RigMount`). This is the direct cure for absolute species and race coordinates.
5. **A derived anchor field** (`Scaffold.cs` `Field()`).
6. **Measured quality.** Distinct-output counts, coverage tests in both directions, unbound-bind counters, and the tree sentence.
7. **Grades in miniature.** Weapon grades are a base times tier, rarity and quality, plus an additive capped ornament. That is already the owner's formula on a small scale.

The effect maker's own non-conformance is listed in Appendix A, and it migrates onto the same stack.

---

## 9. Open points this document does not decide

These are listed so they are not decided by accident:

1. **One humanoid system or two.** Should humanoid enemies (bandit, knight, orc) move to the people kit and gear? Sharing by purpose says yes. It needs the owner.
2. **The colour space of the fold.** HSV, as the creature lean pins today, or a perceptual space. The fold stages of §4.3 keep today's spaces until this is decided.
3. **The presence threshold.** Is "drawn when above 0", with optional amount scaling by presence, enough, or do some components need a declared threshold?
4. **Visuals for hostile rarity words.** Should rarity and behaviour words in hostile tags ("rare", "boss", "mythical", "aggressive") drive creature visuals through the grade and descriptor scopes? The table in §4.2 assumes yes for grade.
5. **`toward` and the post-multiplier bounds as operations** (§4.3). The owner approved add, multiply and presence. These two forms carry today's element lean, saturation floor and villager cap exactly. They are put to them at CP1.

---

## Appendix A. The conformance register (from the 2026-10-18 audits)

These are the absolute values and per-instance pieces that must become relative, grouped by domain. This register is where the migration plan starts.

**Creatures**

| Where | Absolute today | Relative form |
|---|---|---|
| `creature-species-*.json`, all 16 rows | Hand-placed bones and parts: 5,147 numbers. Each wolf re-authors the same topology with different numbers. | One template per species with named proportion handles. Each shipped species becomes a permutation (multipliers and additions). Manes, toes and crests become component references with weights. |
| `creature-bodies.json` `plans` default parts, and every species' torso, neck, head, leg and paw parts | Absolute lofts and blobs of one plan or species | L1 body-part families in the part's normalised frame (a girth curve along the bone, a cross-section, joint shapes, style), placed by the root's skeleton. Species differences are rows, or a species family where the design differs. |
| `creature-bodies.json:231-284` plan defaults | Copy wolf_grey, beetle_brown and slime_green | Each plan owns its geometry, and the dependency is inverted |
| Species palettes | Literal hexes with private keys, even within one family; 25 hand-calibrated `_art` swatches; per-row `rim` from 0.06 to 0.50 | Shared roles as offsets from the category palette; rim from the dominant-swatch rule plus a species add |
| Module anchors (`horns.swept` at `(0,.22,0)`, `crest.dorsal`, `ruff.chest`, `stinger`, `wings.fan`, `crystal.cap`) | Plan-unit lifts fitted to wolf_grey, held in place by buried posts | Projection onto the host surface by role, with depth as a fraction of the host radius |
| Module hosts and removals (`torso`, `elytron.R`, `pawF.R`, `foot.R`, `hand.R`, `legH.R`, `snout`, `nose`, `head`) | Bound to plan-default part and bone IDs. `CanHost` checks plan and roles only, so a fire beetle reports "+embers" and gets zero embers. | Hosts by role or region tag; removal by role |
| `eyes.glow`, `eyes.extra` palette | `emit: 0.9` set absolutely | An emission add on the eye role |
| Module geometry | Frozen copies of a species part with one uniform scale | Parametric design families with per-species parameter sets |
| Species gait, `fit` and `units` overrides | Absolute numbers (golem stride .34, duty .7, lift .05; drake stride .3) | Multipliers on the plan gait and fit; "heavy" and "swift" as gait modifiers |
| Category ladder | Routes 3-4 only | Tier presence rows on every route |
| `PickCount` cap, `BodyShell` constants | In C# | Config |

**Peoples**

| Where | Absolute today | Relative form |
|---|---|---|
| `races.<race>.set.bones` | Control points per race, about 30 numbers each | G's bones times leg, torso and neck length and stance width, over the canonical landmarks |
| `races.<race>.set.parts` (loft profiles, blob centres and radii) | About 150 numbers per race | G's body-part families with race rows (regional girth, an optional curve by `s`), or a race-owned family where the design differs. Centres in the parent blob's radii (the existing `R.x/R.y/R.z` grammar). Eyes and jaw by head-surface position. |
| `races.<race>.arms.hangCtrl` | A four-point hanging arm per race | G's hang times shoulder width and arm length |
| `races.<race>.builds` | `fit`, `hit`, `restLeg`, `featureApex` and `stature` restated for every race | Stature times a build multiplier; the rest derived |
| `races.versyn.posture.pivotY` | An absolute height | A joint reference |
| Versyn muzzle heads | Two absolute endpoint pairs | One muzzle anchored on the head; "long" is a length multiplier |
| Digits, claws, nails, Arval cranium, Solteria wing (about 570 numbers), crests, crowns, fins, ears, ridges | Literal parts at race-frame coordinates | Design families on the shared substrate (digit row, head section, wing, spike cluster, ear, path repeat), one family per people unless the duplicate lint proves a design shared, each with per-race rows |
| `outline.N` parts (52) | Baked far outlines | Generated |
| Tones and fixed swatches | Absolute hex ramps | A base colour plus the shared ramp, with HSV-relative rows bounded by the people saturation ranges (§4.13) |
| `weight`; `gearScale`; the lab's rung tables | Absolute shares that must sum to 1; a hand-set gear factor; rungs in code | Normalised weights; derived gear scale; rungs in data |

**Armor** (*sandbox* unless noted)

| Where | Absolute today | Relative form |
|---|---|---|
| `byWeight` rows | Whole-value replacement (crown 0.040, 0.030, 0.060) | One base archetype plus weight-scope rows |
| Archetype geometry (cuirass shape, crown, great-helm size) | Plan units | Profiles normalised to the body section; crown and size scaled by modifiers |
| Hang length, width, thickness and standoff | Plan units; only the top is canon-mapped | Fractions of the composed body's spans and girths |
| Outfit overrides | `g[k] = value` | Adds and muls |
| 38 idiom calls hosted by archetype ID; repeated literal bracket depths | Bound to one asset | Host by role, kind or stratum; module defaults that idioms scale |
| `LandmarkTable`, `LandmarkSeat`, builder fallbacks, emitter style constants | In code | Published by the body; `kinds{}` defaults; module `style` rows |
| Tier rows (bevel, edge highlight, jitter); Q7 `length` | Absolute endpoints; length unread | Multipliers on module bases; length wired |
| Live revision-3 kit (repository: `humanoid-kit.json` `families`, `pieces`) | 304 hand-placed pieces, 49 per-race replacements, bigger copies per tier | Retired in favour of archetypes, outfits and people rules |

**Held items** (*sandbox* unless noted)

| Where | Absolute today | Relative form |
|---|---|---|
| Legacy models (repository: `weapon-models.json` `weapons`, `focus.shapes`) | 156 hand-placed parts; 21 hand-drawn focus shapes | Chassis, class, form and kinds; a generic sign kind from the shape profile |
| Point and section law | Overwrites the kind's profile | Tier multipliers on the kind's own profile |
| Needle point | Absolute start and `superN` | Relative deltas that stack with tier |
| Grip and haft materials | C# constants (`HeldBuilder.cs`) | Material roles in data |
| Cartouche radius; motif lists | Absolute tiles; absolute lists | A fraction of host width; base motif weights that modifiers add to |
| Emitter constants (`DetailBuilder.Weapons.cs` channel fill, fuller width, tooth ratios) | In C# | Module variant rows |

**Tags and effects** (repository)

| Where | Absolute today | Relative form |
|---|---|---|
| `VisualRows.Resolve` | Winner takes all | Shares and a fold |
| `VfxDirector.cs` `ElementTags`; `SkillGrammar.DeclaredElement` | A hardcoded element list with first match; three words | Resolved through `VisualRows` |
| `SkillGrammar` palette, amplitude, timing, field and gesture tables | C# switches | System-config rows |
| `DecorGlyphs.Words` | C#, in world-unit sizes | Data, sized as a fraction of the host anchor |
| Archetype and motion interpreters | Five and four private switches | One row per word, as factors on each consumer's base |
| `VisualSpec.cs` caps | C# constants; the deepest sub-assembly dropped whole | `vfx-limits.json` in report mode, as `budgets.mode = report` is for people (R12). A cut is only ever a named exception, with the owner's decision. |
| Telegraph colour (`CombatWorld.cs`) | A code literal duplicating `shading.telegraphLean` | Read from config as a state-scope `toward` row |
| Rarity and grade | Three vocabularies; two combine laws; hostile "mythical" ranks 0 | One vocabulary, one law |
| UI tier and rarity colours (`UiTheme.cs`, `StatsPage.cs`, `EncyclopediaPage.cs`, `PlacementBoard.cs`) | Hardcoded | One grade and tier vocabulary table |
| `gear-looks.json` `materialOverrides` | Material per item ID | Material and element scopes |

## Appendix B. Glossary

| Term | Meaning |
|---|---|
| Substrate | The shared mesher, part kinds, repeat generators (the path repeat among them), effect generators and shading classes. It carries no design of its own. |
| Design family | An L1 asset: a parametric configuration of the substrate for one purpose and design, body parts included, with declared owners and a purpose interface |
| Body-part family | A design family for a torso, neck, head section, limb, paw, hand or foot, written along its bone in the part's normalised frame |
| Purpose interface | The parameters that every family of one purpose implements, and the only ones a purpose-targeted row may name |
| Fallback family | A purpose's `shared` family, used when a modifier adds that purpose to a template that has none of its own |
| Root template | An L2 template that owns a skeleton and landmark layout in plan units (bone lengths, joint placement, the body field's frame): a body plan, G, the armor strata over the body field, a held chassis |
| Derived template | An L2 template stated as its parent plus relative modifiers and component choices: a category, species, people, class, form or outfit |
| Permutation | A named variant row on one template, selected by the entity's words (or by identity hash where the template declares it), stated as a small relative modifier set |
| Body field | What a template publishes: roles, landmarks, regions, surfaces, sockets and host words, derived from built geometry |
| Host vocabulary | The closed, cross-domain list of host words (`tip`, `rim`, `edge`, `dorsal`, `crown`, `guard`, `collar` and the rest) that every root maps to its own anatomy |
| Scope | The kind of fact that triggers a modifier row (§4.2) |
| Descriptor | A content tag word that is not a template noun or an element, material, grade or permutation word, read through the descriptor vocabulary |
| Stage | One step of a channel's fixed fold order. Colour has material, element, word, role, seed and encode. |
| `toward` | An add computed toward a referenced value, at a weight below 1 (a proposal, §4.3) |
| Bound | A floor or a cap, applied after the multipliers (a proposal, §4.3) |
| Presence | A component's weight. Drawn when above 0; a multiplier of 0 removes it. |
| Share | An element's contribution strength: the primary is 1, and a rider's share is its rank ratio times the rider factor |
| Provenance | The printed record of a value's base and every contribution, with its trigger |
| Dependency index | The inverted record of which entities used which families, templates, combinations and rows |
| Catalog | The set of entities and fixture cross products that the review judges together |
| Migration-only row | A test-fixture row that may use what shipped rows may not (ID selectors, `tierDelta`, tier on bulk), only to prove that the stack reproduces today's output |
| Read ladder | Silhouette at distance (category, size, power bracket); colour at mid range; detail and flair close up and in use. Each rung is gated at its own distance. |

## Appendix C. Review findings and dispositions (revision 2, 2026-10-18)

Three adversarial reviews read revision 1 of this document and of `VISUAL_ASSET_SYSTEM_FOLD_IN.md` (**FOLD_IN**). Their lenses were owner-intent fidelity (**O**), buildability against the code and data (**B**), and the expansion walk (**X**), which ran a never-seen "Rime Stalker" wolf, a frost-enchanted steel longsword, a people derived from Nerrus, a "brigandine" outfit and one L1 horn change through the documented pipeline. Every blocker and major is fixed. One part of one finding is rejected, with its reason.

| Id | Severity | Finding, in short | Disposition | Where |
|---|---|---|---|---|
| O1 | blocker | The owner put bodies, legs, arms and heads in L1; revision 1 left L1 only appendages, with body shape in the root's plan-unit rest shape | Fixed. Body-part families (torso, neck, head sections, limbs, paws) are L1. A root owns only a skeleton and landmark layout. Level A is an interim step, and a re-expressed species is done only when its parts come from L1 families. The Arval head is an L1 head-family change plus L2 handle rows. | R2, R3, §2, §2.1, §2.2, §6.3, App. A, App. B; FOLD_IN §4.1, §4.3, VS4, VS6w, VS8c, VS8p |
| O2 | major | L3 shrank to "decoration"; detail shapes sat in L1; the combination fine-tune was banned | Fixed. L3 tunes decoration and details (primary) and the combinations. Detail shapes are L3 rows on the L1 substrate. A combination fine-tune moves earlier-layer values only by relative rows scoped to the combination. | R2, §2, §2.1, §2.3 |
| O3 | major | Templates and permutations could supply a base absolutely | Fixed. One base per parameter, from its owner only; `perTemplate` is the one named exception, supplied once; anything else is a load error | §2.2, §3.2, §3.3, §4.3, §4.8 |
| O4 | major | "Lean" was an unapproved third operation and, at weight 1, an absolute set | Fixed. `toward` must aim at a reference, is taken against the stage input, and its sum is held below 1 by towardMax. A neutral swatch's hue is an `inherit` base, not a full-weight lean. Constant limits are only post-multiplier bounds. Both forms are proposals put to the owner at CP1, and §1.1 no longer claims they approved more than add, multiply and presence. | R5, R6, §1.1, §4.3, §4.8, §7.5, §9; FOLD_IN §5.4, §7 |
| O5 | major | The grade scope could change shape and structure | Fixed. Grade and role may not touch `shape`, `bulk` or `structure`. A new `flair` kind holds glint, glyph, hum and ornament, which grade and role may move. A KindScopeTests fixture covers it. | §4.6, §4.8; FOLD_IN §3.4 |
| O6 | major | Permutations were keyed to shipped IDs, so a new "Dire Frost Wolf" would not look dire | Fixed. A permutation is a named variant row selected by words; a shipped ID is an entity whose words select it; a drill case covers it | §2.2, §4.2, §5.1, §5.2, §7.1 |
| O7 | major | The sharing rule was stated two ways; digits, ears and wings were shared by category word | Fixed. One decision rule: the substrate is always shared; a family is shared only when the design is proven the same and declared. Digits, ears and wings are per-user families; the energy-membrane film is a shared L3 surface; the Arval and Solteria ears are only a candidate. | §3.1, §3.2, §3.5, §5.4, §6.3; FOLD_IN §4.3, §4.6 |
| O8 | major | No drill tested the tier bracket at the far rung | Fixed. §2.6 names the tier channels that serve the far rung (profile sharpness, rungs inside the envelope, rim and glow). Drills 7.1 and 7.2 and the armor slice test T1-T2 against T3-T4 at the far distance, and compare "reads as a wolf" at the same tier. | §2.6, §7.1, §7.2; FOLD_IN VS6a |
| O9 | major | The default answer to FOLD_IN question 4 accepted losing shipped hand detail | Fixed. A template finding blocks that species' flip until the template gains what it lacks and the rebuild matches or beats. Accepting a loss is the owner's decision, per finding, with before-and-after pictures. | §8.3; FOLD_IN §4.1, VS11, §7 |
| O10 | minor | Tier could add bulk through `structure`; "structure key" was undefined | Fixed. Tier may change structure only on `rung` or mid- and close-reading components, inside the template's envelope. The envelope gate is in the drills. The identity key is defined. | §4.6, §7.1, §7.2 |
| O11 | minor | "Readability by every means" was confined to L3 colour; the mid-rung drill measured colour only | Fixed. The shape means are L1 stylization and L2 embellishment. The mid-rung check measures colour and texture contrast. | R12, §2.1, §2.3, §7.1, §7.2 |
| O12 | minor | R13 "a visual never moves a hit" read as the reverse of "the hitbox mirrors the visual" | Fixed. Presentation scopes never move a hit; hit numbers derive from the body template and build. | R13 |
| O13 | minor | The worked family example shared a horn across two species | Fixed. One owner. | §3.3 |
| O14 | minor | The effect caps were kept as thinning, a cut | Fixed. Report mode; a cut only as a named exception with the owner's decision. | App. A; FOLD_IN §2.8, VS10 |
| O15 | minor | The process dropped the owner's standing hourly gallery | Fixed. Decision pages stop after CP1; the persistent gallery continues. | FOLD_IN §6.3 |
| B1 | blocker | The legacy-equivalent catalog could not be written under the normative rules, and byte equality was unreachable | Fixed. A test-only `Equivalent` configuration and migration-only rows (`tierDelta`, ID selectors, tier on bulk) loadable only from test fixtures. Three checks: identity, per mechanism (recipe texts with the `mods` segment stripped, within one unit of canonical precision), and a recorded diff table. `BodyRecipe` carries no `mods` segment. | §4.9, §4.14; FOLD_IN §3.3, §3.5, §3.6, VS3c |
| B2 | blocker | No task built the creature template engine | Fixed. VS4b: parsing, the template route, handle operators, Level-A frames, hosting by role and host word, and the fitter's `measure` mode | FOLD_IN §2.7, §5.3, §5.5 |
| B3 | major | Parallel tasks edited the same files, and done-whens depended on later tasks | Fixed. `BodyRecipe.cs` goes to VS3c; hosting goes to VS4b; VS4 and VS4b follow VS2 and VS3c; VS5's reach check waits for VS3a, VS3h, VS4 and VS4g; the pair row is VS6w's alone. The path is recomputed: about 33 h, more than the review's 27 h because of the other work this revision adds. | FOLD_IN §5.3, §5.5 |
| B4 | major | The fitter subtracted only element looks, so tier, grade and ladder looks applied twice | Fixed. The fitter evaluates every baked scope at each species' own facts and fits only the residual. A `wolf_elder` fixture checks it. The "nine exact anchors" claim is withdrawn. | §8.3; FOLD_IN §4.1, §4.2, VS6w |
| B5 | major | Leans were taken before the multipliers, so the villager mute came out wrong | Fixed. Bounds apply after the multipliers, in the role stage. FoldTests reproduce `RoleTints.Mute` at saturation 0.3, 0.5 and 0.9. | §4.3, §4.10; FOLD_IN §3.4, §4.7 |
| B6 | major | FW5 cannot make T101 green: the real heavy T4 wants 724 INK records | Fixed. The claim is removed. FW6 tries dedup, then per-piece tables, inside the byte index. Past it is note N19's owner question, on CP1. T101 stays a named gate case meanwhile. | FOLD_IN §2.5, §5.3, §5.4, §7 |
| B7 | major | The re-plan dropped routed in-flight requests, and the merge order was wrong | Fixed. AR2-home merges `a2a` and `a2b` into `a` before ARfix2; AR/3 joins ARfix2; AR/data-1 joins AR3; WEdata2 lands WE/data-2 and WE/data-3's change 1 before SC-WE2a; the T66 needle decision is recorded. | FOLD_IN §2.5, §2.6, §5.1, §5.2, §5.3 |
| B8 | major | WE2b's code half was lost in a data-only batch | Fixed. VS3w | FOLD_IN §2.6, §5.1, §5.3 |
| B9 | major | The content-tree check refused the plan's own system-config files | Fixed. VS0 extends the allow-list with self-test fixtures; content trees stay red | FOLD_IN §2.9, §5.3 |
| B10 | major | No task wrote the ownership globs or the new build script | Fixed. VS0 | FOLD_IN §2.9, §5.3, §6.4 |
| B11 | major | No task gave the look functions the catalog | Fixed. VS2m adds `LookContext.Mods` (carried by `AsPlayer` and `WithPaths`), the `mods` segment and the cache registry. `LookRecipe.cs` goes to VS2m, then VS3a. | FOLD_IN §3.5, §5.3 |
| B12 | major | Nothing could host a shared family on armor or held items | Fixed. VS4g, one Godot-side helper used by both builders | §4.4; FOLD_IN §5.3 |
| B13 | major | R13 put resolution in Core, where geometry and `StableSeed` cannot go | Fixed. Core holds the fold, selectors, validation, provenance, hash, the attachment record and a seed bit-equal to `StableSeed`; resolvers and projection stay engine-side | R13, §4.9; FOLD_IN §3.1 |
| B14 | major | The estimates were optimistic and left out needed work | Fixed. Re-issued: about 97 agent-hours and a 33 h path to CP1, about 175 in all, with JH sized from JC4, rework on every task, and cold builds and captures counted | FOLD_IN §0, §5.3, §5.5 |
| B15 | minor | "The other 13 species" should be 10 | Fixed | FOLD_IN §0, VS8c |
| B16 | minor | CP1 picture 3 needed golem and slime templates that arrive after CP1 | Fixed. They are shown as their old rows under `Systemic`. | FOLD_IN §5.4 |
| B17 | minor | The example row used a selector key outside the closed list | Fixed. `swatch`, `swatchClass` and `host` join the list; targets are references with a scale | §4.3, §4.4; FOLD_IN §3.2 |
| B18 | minor | The circular weighted mean had no rule for a near-zero resultant | Fixed by design. Each `toward` is taken on its own, with a +180° rule, and a fixture covers it | §4.3; FOLD_IN §3.4 |
| B19 | minor | VS6w set its own thresholds, so it could not fail | Fixed. VS4b's `measure` mode freezes them from a stated basis before any fit; base members pass outright; at most one finding per family | FOLD_IN §4.1, VS4b, VS6w |
| B20 | minor | "No C#" failed by construction, because fixtures are C# | Fixed. A JSON fixture-entity loader (VS7) | §7.1; FOLD_IN §2.7, VS7 |
| B21 | minor | `a2bx`, the shared parts file and the ridge script were missing or misdescribed | Fixed | FOLD_IN §2.5, §3.2, §4.1, §4.3, §5.2 |
| X1 | blocker | A row could not bring in a component the template did not declare | Fixed. A presence add instantiates the design, attached through the host vocabulary that every root publishes; purposes declare fallback families; tests cover the wolf, the sword and the toy chest | §2.4, §3.2, §4.4; FOLD_IN VS1, VS2, VS4g |
| X2 | blocker | One pooled fold could not express post-multiplier caps or today's sequential colour passes | Fixed. Fixed fold stages per channel, each in its own space; post-multiplier bounds; reference-only targets; the material table named as the albedo base owner | §4.3; FOLD_IN §3.4 |
| X3 | major | A base had three owners with no precedence; L1 changes would not reach overriding templates | Fixed, with O3. A base member's template is "plan plus identity", and drill 7.4 checks that a family base change moves every user. | §4.3, §7.4; FOLD_IN §4.1 |
| X4 | major | Purpose-targeted rows assumed shared parameter names, unenforced | Fixed. Purpose interfaces; a non-conforming family refuses itself alone; family versions with migration maps and a fitter re-run | §3.3, §3.4, §4.8 |
| X5 | major | Tier, grade and ability looks applied twice to shipped higher-tier species | Fixed, with B4 | FOLD_IN §4.1, VS6w |
| X6 | major | Descriptive tags had no scope | Fixed. The descriptor scope and vocabulary; every token classified; drill 7.1 reports unclassified tokens | §4.2, §4.6, §5.1, §7.1; FOLD_IN §4.7 |
| X7 | major | `when` had no grammar, and inheritance was undefined | Fixed. §4.11: closed keys, descendants with `exact`, combinators, comparisons, `has`; owners admit descendants; a Nerrus-derived case in drill 7.3 | §3.3, §4.11, §5.4, §7.3 |
| X8 | major | Veto plus add was the only specialisation, and the reference pair was a species patch | Fixed. `supersedes`; general pairs preferred, with a lint; the reference pair is now "a frost beast with a mane" | §4.5, §4.12, §5.2; FOLD_IN §3.2, §4.7 |
| X9 | major | Selectors were not strict, and the reference veto named a merged design | Fixed. Unknown keys and unknown values are load errors; the example uses `crystal.accretion` | §4.4, §4.8; FOLD_IN §3.2, §3.3 |
| X10 | major | Damage-type rows would become the element of every plain item | Fixed. Rows have a class; damage-class rows reach effects only; the `Leans` gate is folded in as a colour share of 0 | §4.2, §4.10, §5.3, §7.1; FOLD_IN VS1, §4.7 |
| X11 | major | Grade could change silhouette | Fixed, with O5 | §4.6 |
| X12 | major | Permutation tuning was self-contradictory | Fixed. A permutation edit is legitimate L2 work when relative and judged across its whole catalog row; a newly shipped entity may gain one | §6.2 |
| X13 | major | The template pick was undefined, and the real gear pickers were missing | Fixed: ordered sources, match rule, tie-break, fallback notices, and the gear pickers brought in. **Rejected in part:** the proposed first source, an exact-ID table, is not adopted. A table keyed by entity ID is per-instance data (R1) and a target by ID (R8), and it would let a shipped entity resolve differently from a never-seen entity with the same words, against the owner's new-wolf rule ("go through the system and automatically have a new similar appearance modified by its tags"). A test pins each shipped ID's resolution instead. | §4.10, §5.1, §5.5 |
| X14 | major | The equivalence check contradicted what `Systemic` does | Fixed, with B1. A test-only configuration with the legacy behaviours; the 16 shipped species are judged by residuals | FOLD_IN §3.6 |
| X15 | major | Judging was self-graded, and the close rung was unmeasured | Fixed. Thresholds frozen from a stated basis before fitting; the same basis for the races; close-rung counts and density; thresholds shown at CP1 | FOLD_IN §4.1, VS4b, VS8p, §5.4 |
| X16 | minor | Tier-gated presence could add bulk | Fixed, with O10 | §4.6, §7.1 |
| X17 | minor | Equal-rank elements tied by tag order; the circular mean was ill-conditioned | Fixed. A declared element precedence, a rider factor below 1, one owner per categorical channel | §4.2, §4.3 |
| X18 | minor | The runtime outcome of a tripped lint was undefined | Fixed. §4.13 sorts lints into folded and review gates; a review gate clamps and notes, never a MISS | §4.13 |
| X19 | minor | The new files entered no cache key | Fixed. The registries gain them, with a T27-style test | §4.9; FOLD_IN §3.3, VS2m, VS3c |
| X20 | minor | Outfit variants by identity hash were a structural seed choice | Fixed. `hashPicked` permutations are chosen at the template pick, outside the fold | §2.2, §4.10, §5.1; FOLD_IN §4.4 |
