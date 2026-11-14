# The thin, finished, modular method, and the second pass that builds it

**Status:** the approved method and the approved plan, written into the repository on 2026-11-14 by row R0 (P0-6) of the second-pass run. Nothing here is new design: it is the method the owner approved on 2026-11-01 (`PROPOSAL.md` revision 2, "the method") and the plan he approved the same evening and set going on 2026-11-13 (`PLAN.md` revision 2, "the plan"), with his words quoted. Where the plan reworked the method, the plan's form is given and the difference is named (§2.3).

**Where it sits:**
- `docs/VISUAL_ASSET_SYSTEM.md` (**VAS**) still governs every visual asset. R0 amended it on 2026-11-14 with this method (§18 lists each amendment). A conflict between this file and VAS is a defect in one of them; VAS wins until it is fixed.
- `docs/PEOPLE_AND_GEAR_BUILD_SPEC.md` (**PGS**) stays the build reference for every mechanic this method does not change. R0 put a dated mark on each PGS row the method supersedes, naming its replacement (§18).
- `docs/VISUAL_ASSET_SYSTEM_FOLD_IN.md` (**FOLD_IN**) keeps the creature lane and the cut-over tasks; the plan widens some of its gear tasks (§13).

**Sources** (outside the repository, in the build workspace `GW` = `C:/Users/vipVi/Game1Work`):

| Tag | File | What it is |
|---|---|---|
| OWNER | `GW/review3/OWNER_2026-11-01.md` | The owner's samurai case study, verbatim; photos `GW/reference/samurai_colorless.png` and `samurai_red.png` |
| METHOD | `GW/review3/PROPOSAL.md` (revision 2) | The approved method: five investigation units, a completeness review, 14 gaps closed. Its units' measurements and pictures are beside it: `GW/review3/{modularity,thickness,finish,postprocess,reference}/` |
| PLAN | `GW/review4/PLAN.md` (revision 2) | The approved second pass: three surveys (`GW/review4/{worn,held,items}.md`), a critic's 16 gaps closed. Its §4 is the task table the run executes, row for row (`GW/w24/tasks.json`) |
| GO | `GW/w24/decisions/GO.md` | The owner's go, verbatim, with the reading stated to him; later checkpoint decisions go beside it as `A.md` to `D.md` |
| API | `GW/w19/VS1/API.md` | The modifier stack's API, frozen 2026-11-14 (§10.5) |

**Conventions:** `G/` is `Game-1-Godot/`, `M/` is `Game-1-modular/`, `D/` is `M/Definitions.JSON/`. "Plan units" are the people's frame (1 plan unit = 1.475 tiles; read as a 1.75 m figure, 0.001 plan is about 1.5 mm). Screen sizes: 137 px per plan unit at eye8, 78 at game14. Content JSON stays read-only; every row this method adds lives in system-config JSON. Every number below is the method's or the plan's starting gate; the JSON holds the numbers once the rows exist (VAS R14).

---

## 1. The owner's words, verbatim

### 1.1 The direction (2026-11-01, the samurai case study)

The full message is in OWNER. The lines that set the method:

> "While I have not yet seen the complete work. From what I can see it seems you still don't quite understand what I want. Forget fidelity and actual shape, I first need you to verify the approch is indeed modular. Secondly, The armor in general is much to thick. I would much rather a more 2d style armor with only a bit of 3d. You still are not proficient on communicating information by using style, finish, and details. Taking the longsword for example, I would make the tier 4 version more eye catching, you might think larger, but this would change the hitbox. So instead you could make the shape a bit different, which you tried. The polish for the details on the handguard just aren't there. It looks like you are drawing with bubble letters. Regardless, I would have added small effects. Say a blue-ish hue, a slight glimmer on the edge, etc."

> "The details are not doing enough. You are too reliant on shape to do heavy lifting, but the heavy lifting of the shapes is also in bad form because the design is simply too grotesuque. While modularity is the right idea, your approach of overly thick armor, bulky shapes without polish, and general brutish methodology is lacking. I would make them modular, but then have a post processor that smooths and finished the surface of the shape."

> "The shape: the overall shape needs to first be decided decomposing the armor into chestpiece, pants, and gloves. The cutoffs in are elbows, neck, and hips to ankle."

> "The base shape of the chestpiece covering the entire elbow to neck to hip. First is to identify that area and decide on the base near 2d section, imagine a skin suit more than a shirt. In this case its near black, you can see it under the arms and in the armor gaps. ... After adding on the curde shapes of the armored areas, they should still be pretty thin. With the chestpiece, that next step would be adding the slight thickness and color change for the central chestpiece (in general the goal is to always build outwards, its a matter of outward layers). Then you add the rivets in a slight pattern, very very thing, mostly a color change if anything. Finally the details, the black pattern trim, the gold plate, etc. These are really just color or super super thin layers (so thin they don't need to be in the hitbox calculations, same for the rivets too)."

> "You pattern on the links, notice how the slightly irregularity adds flavor and visual here, so slight variations in color, tarnish, and texture throughout will provide an aspect of realism. ... Then the armor is assembled with post processing connectors to unify the piece. While gradients can be used, sometimes connectors should be visible to. ... In general, the usage of diverse coloring and layers with different colors combined with non-monocolored individual elements/layers would be incredibly helpful in raising the fiedliy of the build. All these non signifigant 3d elements add tons of fidelity and potential spots for visual information to be communicated (more sheen, different colors, perhaps a hologrpahic effect, etc.) Current armor is actually decent as a low fidelity, but I would say its overly bulky and reads like winter clothing"

> "The base layer of the black will help with allowing the discountiuity but also helping bridge the continuity of an armor piece. ... Work on sheen to so that so that its modular but also good, tuning is needed here. ... Everything should be more thing, just so it looks less bulky."

On colour: "It is colorless making it much harder to properly make. Color is another one of the details that are incredibly valuable. ... You should study how colors can be modeled and then built into the game to enhance vibrance and visual information." On scope: "we will focus on the armor excluding the helment. Although tthe philsophy should apply to helmet designs as well."

### 1.2 The approval of the method (2026-11-01)

> "This is near perfect. If you can maintain this for all items in game and ensure the system is as modular as possible for future permutations then we will have hit gold"

Read back to him, uncorrected: the method is approved; its four recorded decisions A1-A4 stand (§5, §6, §4); its recommendations to the open questions are accepted; the reading of the gloves and leggings holds; and **the scope is every item in the game**, not only armor and weapons (§14).

### 1.3 The plan (2026-11-01, evening)

> "Let's just arrive at a concrete plan first. I from my outside view, don't think a complete restart is needed. But a heavy second passthrough perhaps. That is the vibe I am getting. Surface the plan for me and I will give you go or no go if you are waiting on that"

> "This plan is good. I won't say go for a while. But this is much better, if we can stick with this the whole way through then the end product will be quite nice. For now, let's just set up the run perfectly. The next things I give you will just be: Go command, and how long to go for. Ensure that all work is easily resumable as well, touch back to the plans and philosphy, and prepare for a long stream of work without getting carried away."

### 1.4 The go (2026-11-13 23:36)

> "I approve everything. But before I say "Go". I want you to make a judgment call. Is Opus the right model for this? ..."

> "Go. I want you to work for this session and then the next one. Understood?"

The reading stated to him in the same turn (GO): the plan's nine recommendations are approved (§16.2), COMMIT3 runs before the merge home, auto-resume is limited to one resume, three agents at a time, and checkpoint A stays closed until he has looked at the two spikes.

### 1.5 The standing rules this method keeps

From VAS R12 and the owner's earlier answers: fidelity first (budgets are reported, never cut; a detail changes its form by distance, never its presence); readability by colour, texture and coloured texture; stylize for readability, as animators do; shared layered assets; mail is a layer; nothing floats; it fits every body; tier is quality, not bulk; the read ladder by distance, each rung gated at its own distance. To these the method adds the owner's own: **thin and finished, no "bubble letter" shapes**.

---

## 2. The method in one page

### 2.1 Seven principles

1. **Shape is outline, not thickness.** A piece's character comes from its cut shape, flare angle, scallop and crest profile, drawn on a thin surface. Bulk is kept for the few things that truly stand off: a cop's dome, a flared hanging plate.
2. **Build outward in thin steps on a base suit.** Each layer is a small step over the one beneath; each step also changes value or finish; a hidden layer costs nothing.
3. **Information lives in value, colour, finish and detail.** Shape carries the silhouette and the read of the construction (where plates begin and end), nothing more.
4. **Finish the whole after it is assembled.** Smoothing, edge rules, connectors and the contact shade are a stage of their own.
5. **Everything is relative and flows through the modifier stack.** Tier, element, rarity, material, style and weight act as additions and multipliers. Tier, element and rarity never touch bulk (VAS R5, R12).
6. **Share the substrate: few code paths, many design families** (VAS §3.5). A new style is rows, not a new code path.
7. **Keep the standing rules** (§1.5), on every people.

### 2.2 Why the old results were thick and brutish (the method's self-analysis)

Nine causes, each a choice the build had made (METHOD §2):

| Cause | In short | What the method does instead |
|---|---|---|
| RC1 | Colour was locked to material and value (D15, D18, D143, `InkRegions` "value only", a luma ceiling of 0.40), and steel's diffuse swatch was used as its metal reflectance (0.085 against real steel's about 0.57): shape was the only free channel, and steel read as blue plastic | Colour roles and colourways (§5); physical metal with a stylized reflection environment (§9) |
| RC2 | Visibility was written in pixels of geometry (D17's 0.015 proud, D82's crowns, D89's area bracket, a relief roll at 0.015): a 0.004 plate step is 0.55 px at eye8, so thin armor failed by construction | Outline, value and finish gates (§7) |
| RC3 | Every worn layer was its own SDF solid on a 0.022 lattice, with floors (`tMin` 0.014, `deltaMin` 0.008, two-cell bands): thin was impossible | The conformal emitter (§12); paint below 0.002 |
| RC4 | Layers stacked like an onion: hidden strata added steps, face reach counted as clearance, the hinge scanned the whole leg. The layered chest was 0.045 thick at T1; tassets stood 0.133 off the thigh; the armpit and thigh gaps closed ("winter clothing") | `StrataPlacer` fixes and relative bulk (W4, W6); face rules (§4) |
| RC5 | Detail was built as geometry: the heavy T4 figure was 3,330 separate solids and 445,482 faces, its pieces' own shells 25.3% of the surface; a T1 rivet 0.034 across against the reference's 0.008 | Details as film and ink by level; relief at most 0.001, closest level only (W9) |
| RC6 | Nothing finished the surface; the guard's "bubble letters" were three overlapping rounded slabs with bevels 0.35-0.94 of their thin half, while the data's dead tier law asked 0.15 | The finishing pass (§3 step 7); the bevel law wired (H3) |
| RC7 | Tier was carried as bulk: the layered heavy silhouette grew from +56% at T1 to +85% at T4; the T4 blade differed from T1's by a hex step | Tier on finish and effects; T4 area at most 1.03 times T1's (§6) |
| RC8 | Reviews could not see finish: armor pictures came from a flat-shaded scratch renderer with no INK | Every capture through the real people shader with INK wired; a prototype is labelled (§19) |
| RC9 | The owner judged the live revision-3 kit, not what was built in the sandboxes | The merge home (JH), then the drills; the cut-over after them (AR8, WE9, I1) |

### 2.3 Where the plan reworked the method

The plan is a heavy second pass, not a restart (§1.3). It keeps the layered armor builder and its placement algebra, the held composer and builder, the detail system, the shared shader, the modifier stack, the four merged foundation windows (FW4, JC4, FW5, FW6) and the closed armor step 2, and teaches them the method. Where the method rebuilt, the plan reworks, because a probe or spike showed rework reaches the goal:

1. **One new emitter, not a new substrate.** The method's "four primitives" (offset surface, element field, ribbon, paint) are kept as **four paths** over the code `LayerBuilder` already has. No `ElementField.cs` or `Ribbon.cs` is written; the nine kind words stay valid and become rows naming a path (§3 step 3).
2. **No finishing subsystem.** The method's post-processor FIN-1 to FIN-3 and its `gear-finish.json` become configuration of mechanisms that already exist (the edge distance, `ink.edge`, the inter-layer AO as the contact shade, the detail depth ladders, the finish rows) plus **one smoothing pass** for pieces still meshed on the lattice (W10).
3. **No held fuse stage.** The held guard becomes one piece by design (continuous lofts) and a contact shade; a V-only fuse is optional and a measured joint decides it (H4, H4b). The spike built the crisp, tapered, swept guard from data alone, and the fuse was lumpy at LOD0.
4. **Tapers, sweeps and terminals are content rows,** not system code; only an opt-in chamfer slab profile is added (H5).
5. **Every item category is rows on the existing builders.** In code the plan replaces only three components, each with its evidence (§11.2).

---

## 3. The pipeline, in the owner's order

This is VAS §2.5's evaluation order for gear, with the method's steps between "fold L1" and "far LODs". The samurai chest runs through each step.

**Step 1. Decompose by cutoffs (L2 root).** Chest: neck to elbow to hip, plus everything that hangs from it. Gloves: elbow to fingertips. Legs: hip to ankle. Boots: ankle down. Head: separate, same philosophy. Ownership of the borders (the owner approved these four readings with the go, decision 8): the elbow mail belongs to the chest; the skirt belongs to the chest and sits outside the thigh panels; the leggings own their waist band; the boots start at the ankle.

**Step 2. The base suit (the paint kind).** A zero-thickness repaint inside the slot's coverage: a `base` colour role, plus an optional pattern (a brocade, as `ground` and `figure` roles). No geometry, nothing in the hitbox. It shows in every gap; a cut too narrow to mesh shows the suit instead of the magenta miss swatch (request AR2a-1). It leaves each people's keep-outs and feature parts untouched, and inside its coverage replaces the skin pattern as any garment does. Samurai: a near-black brocade (L\*4-6 ground) with gold and silver flowers up close. (W3)

**Step 3. The armored areas: rough shape, kept thin (L1 paths and design families, placed by L2).**
- **The visible surface of a conformal layer** (shell, patch, band, the covered cop, lames on a loft, and helm shells) is made by one new emitter, `ConformalLayer`: it pushes the composed base body's own LOD mesh out along its normals by `StrataPlacer.TEff` at each vertex (one formula, so the stack and the mesh agree to the bit), cuts at the coverage edge, closes the edge with a rim whose section is the edge rule (crisp, chamfer, roll or bead), and subdivides its own copy 1-2 levels near rims and crowns. Today's formed layer stays as the **logical layer** (coverage, masks of non-conformal pieces, inter-layer AO occluders, anchors, seats, nothing-floats, the envelope tests) and as the per-region **fallback** (§12).
- **A layer thinner than about 0.002 is paint;** it is never meshed.
- **Free plates** (hangs, straps, drapes, lames on a blob) keep today's exact parametric DETAIL path, which has no lattice.
- **The kind words become rows.** Each of the nine kinds (shell, patch, cop, lames, hang, headShell, band, strap, drape) names one of four paths, a seat mode and its defaults:

| Path | What it is | Kinds | New shapes it serves |
|---|---|---|---|
| Conformal surface | A coverage region of the surface beneath, offset by `t`, with an optional crown, a cut-line profile on its edge and an edge rule. A continuous plate across parts is a **coverage rule** (cover torso plus traps), never a silent skip (a companion it cannot cover gives a notice) | shell, patch, headShell, cop (covered), band | the tank-top do, the tekko, the tulip knee plate, the throat crescent |
| Element echo (the element field) | N elements on a host. **Axis:** along the host's span, or around it. **Sections:** flat, bowed, tube. **Per-element slots** as coverage or INK patterns, never geometry. **Seats:** `wrap` round a part; `hang` from a host word's edge (`shoulder`, `hem`, `collar`) at a standoff and flare angle; `apron` tiled on a face. A non-finite result is a loud MISS | lames, hang | sode and kusazuri cascades, splint bands, forearm splints, thigh tiles, scale, lamellar, brigandine plates (W8, W8b) |
| Ribbon | A strip along a path, with a section and an edge profile | strap, drape (band where it runs free) | cord rows, piping, ties, the sash |
| Paint | No geometry: a coverage mask with colour roles, pattern and finish | the suit (`under`), inlays | the base suit, the gold plate, the mon, decals, cuts under a cell |

  Lames, splints, tiles, scale, lamellar and the cascades are **design-family rows** of the element field (`splints`, `tiles` match the stack's purposes). Plate outlines are rows of the conformal path. The next style is rows (Drill 2b and the brigandine prove it).
- **The profile vocabulary (L1 rows).** Cut-line profiles for plate edges and hems: straight, scallop, tulip, crescent, notch, stepped, with a **per-family cut-line ladder** the tier rung indexes (W5). Held parts: a taper law (tip section over root section), sweep and curvature, and terminal profiles (scroll, spatulate, faceted, lobed) as rows on the lofts that already carry taper and sweep (H6).

**Step 4. Outward layers.** The raised upper plate, the lames and the throat lames are each a thin step (0.002-0.003) over what lies beneath; a sode lame steps 0.004-0.006 (§4). **Each outward step is also a value or finish step by default:** the colourway gives each ply a value step (`plyStep`, generalising today's `trimValue` 0.78) or a finish change. Layers are masked and ordered by coverage, not by distance. A hidden layer contributes 0. The reference's 2-4 px dark step line with a soft shadow comes from the edge rule and the contact shade (step 7), not from thickness.

**Step 5. Subtractive patterning (L3 on the stratum).** Openings let the layer underneath show through: mail is a ring field whose holes show the base suit; splints carry slots; lacing holes. They are coverage patterns and atlas layers, not geometry. Irregularity per element enters here: ring size, a tarnish value per ring, a tone per splint.

**Step 6. Details as colour or film, outside the hitbox (L3).** Rivets as a `dot` ink (a disc in a role colour, a dome normal, a dark contact ring; about 0.008 across, a quarter of today's T1; the reference measures 2.9% of the plate's width). The lacing band as a cord-row band in the cord role. Gold plates as an inlay (the paint kind) with its own material and finish. Trim as a pattern in role colours. Stamps, mon and engraving as film with a height profile. None enters the thickness stack; relief is at most 0.001, and only at the closest level. **Every detail module keeps its presence and its count;** only its form changes by distance: `film` near, `ink` far, and at LOD1-LOD2, which carry no surface chart (PGS D168), the **`tint` rung**: paint, inlays, role colours and patterned fields bake into the vertex colours of the covered vertices, weighted by coverage. A ladder rung that says `ink` at a level with no chart is a load error, so nothing silently draws nothing (W9).

**Step 7. The finishing pass (on existing mechanisms, plus one smoothing pass).**
- **Conformal pieces:** smoothing on `t`, the rim section by the edge rule, creases by `levels.sharpDeg` (inside `ConformalLayer`).
- **Lattice-meshed pieces** (helm and toe-cap blobs, lames on blobs, every fallback region): a non-shrinking, crease-locked smoothing pass with sliver repair; every move is clamped, kept within half a cell outward, and re-projected onto the piece's field, so masks, anchors and nothing-floats stay valid. A faceting metric (mean normal deviation across mesh edges at eye8, its bound set beforehand) is red before the pass and green after (W10).
- **Connectors:** the default connector is a gradient: a value or finish gradient plus the **contact shade** (the inter-layer AO, its taps retuned toward 0.001-0.012) at every piece edge. Visible connectors (throat plates, toggles, the hinge pin and ring, eyelets, piping, the fringe, the sash) are declared by the template by host word and land on **junction anchors** that `AssetField` publishes where two assets meet. Every exposed conformal rim draws a 2-4 px step line at eye8. Tent walls under hangs are retired: a thin hang with a standoff of 0.004 or less needs none.
- **Held items:** the guard and every multi-part slot are one piece by design (continuous lofts through the block, so no root notch), with a contact shade at kind joints; bevels follow the tier law and the material; constant-section capsules give way to the taper and terminal rows. The joint metric (notch depth in px; the contact shade's darkening of the joint band) decides whether the optional V-only fuse is built (H4, H4b).
- Everything is deterministic, driven by rows, keyed into the caches, and runs at every level.

**Step 8. Finish, colour and small effects (L3 and the shader).** A colourway maps each role to a swatch, a ramp and a finish (§5). Metals get physical reflectance, tuned and stylized (§9). Named finish rows: polished, brushed, matte, lacquer, oxidized, blued, gilded, blackened. Static terms, each faded by footprint like the existing INK fade: variation per element (per mail ring, lame and splint), tarnish, edge wear, a glimmer line with sparkles, film tint and iridescence. Clearcoat at any tier. (F3, F4)

**Step 9. Modifiers** (the stack, every scope; §6).

**Step 10. Gates and capture.** Thickness face by face (§4); the bare-body gaps stay open (§4); the far rung (§7); the close rung: no less detail than today (§10); the T4 silhouette area at most 1.03 times T1's; the envelope and length checks, the only geometric checks the hitbox implies (§8); the value, saturation and pattern-contrast lints (§5); every capture through the real people shader with INK wired.

---

## 4. Thickness targets (decision A4)

**A4, recorded (the owner: "Everything should be more thin", "a more 2d style armor with only a bit of 3d"):** these targets are the starting gates, tuned later only by system rows. In data every step is a fraction of the host radius times the people's gear scale; the plan numbers are Planoman's.

| Layer class | Step over the layer beneath (plan) | About | Built as | Before |
|---|---|---|---|---|
| Base suit | 0 | 0 | paint | no kind (`under: kinds []`) |
| Exposed soft (coat, gambeson) | 0.003-0.006 | 5-9 mm | conformal | soft 0.014 (up to 0.034) |
| Mail | 0-0.002 | 0-3 mm | ring texture, optional offset | 0.010 |
| Plate | 0.003-0.005 | 5-7 mm | conformal plus an edge rule | rigid 0.012; cuirass shape 0.027-0.049 |
| Lame or raised-plate step | 0.002-0.003 | 3-5 mm | element echo (wrap) or conformal | lame flare 0.011-0.020 |
| Splint or tube | round relief r 0.003-0.005 on a 0.002 base | 5-7 mm | element echo, tube section, slots | none |
| Sode lame step | 0.004-0.006 per lame | 7-9 mm | element echo (hang) | lame flare 0.011-0.020 |
| Cop dome (total) | 0.010-0.020 | 15-30 mm | crown on a 0.003 conformal plate | crowns 0.030-0.060 |
| Hanging plate (sode, tasset) | 0.003 thick; standoff ≤ 0.004; hinge ≤ 0.025-0.030 off the host; width from the flare angle | - | element echo (hang) | tasset hem 0.124-0.133 off the thigh |
| Trim, band, piping | 0-0.002 | ≤ 3 mm | ribbon, film or ink | relief roll 0.015 proud; bands 0.044 wide |
| Rivets, knots, stamps, gold, lacing | 0 geometry (≤ 0.001 at the closest level only) | - | dot ink or film | rivet radius 0.0168 at T1 |
| Helm shell | R + 0.010-0.015, relative to the head | - | conformal with a shape t-field (bucket, cone, sallet) | R + 0.040-0.050 |

**Totals, face by face** (an L1 coverage rule: placements already take θ keys, so "an inward face carries suit or mail only" is a θ row):

| Face | Total over the skin | Why |
|---|---|---|
| Torso front and back | ≤ 0.015 | the plate area |
| Torso sides under the arm (s 0.60-0.75) | ≤ 0.002 (suit or mail only) | it looks into the armpit gap |
| Shoulder top | ≤ 0.025 | cop plus pad seat |
| Outer and front of the limbs | 0.008-0.012 | splints, plates, cops |
| Inner upper arm, inner forearm | ≤ 0.002 | the armpit gap |
| Inner thigh | 0 (suit only) | the reference's thigh guard is a front apron |
| Inner shin | ≤ 0.004 | the reference's shin guard is a front guard |
| Hangs | ≤ 0.030 at the hinge, only where the design flares them | width comes from the flare angle |

**The gap gate:** "at least 60% open" means the armor on both faces together takes at most 40% of the bare gap (measured LOD0, bind pose): armpit 0.0310 (allowed 0.0124; the face rule gives 0.004), chest side 0.0904 (0.0362; 0.004), between thighs 0.0109 (0.0044; 0), between shins 0.0438 (0.0175; 0.008). The thigh gap is half a LOD0 cell, so it is gated at LOD-H and reported at LOD0, and every gap is re-measured at rest before Drill 1 is judged: the face rule, not the number, is what the method fixes.

![thickness today against the target band](thin_finish/img/05_growth_vs_target.png)
*Measured growth over the bare skin (LOD0 meshes, one ray per region) against the proposed near-2D band. A measurement chart by the method's thickness unit, not a render.*

---

## 5. The colour model (decision A1)

**A1, recorded (the owner: "the usage of diverse coloring and layers with different colors combined with non-monocolored individual elements/layers would be incredibly helpful", and the trim and gold plate "are really just color or super super thin layers"):** an item carries colour roles beyond its material: black lacing, gold fittings and mon, navy piping, red lacquer over steel. This supersedes PGS D18 and D15's "baked albedo of a gear part = its material" for the non-main roles, and D143 and O27: gilt and a second metal are allowed, as roles. **Kept:** the main armored role takes the item's material by default, so the material still reads.

1. **Value plan first.** The red suit in value alone has nearly the same structure as the colourless one (dark lacing bars, a mid field, bright accents in the same places). A look is authored as a value plan, with colour assigned on top by role. A colourless look uses a 5-step neutral ladder, about L\*6/19/35/55/90.
2. **Roles, not one material.** `base`, `field` (the main plate), `second` (pads, shin), `cord` (lacing), `accentMetal` (fittings), `trim`, `tie` (piping and ties), `brocade.ground`, `brocade.figure`, `mail.ground`, `mail.rings`; for other items, `glass`, `liquid`, `gem`, `emitter`, `stone`, `plaque`. The stack declares these seventeen in `visual-designs.json` `colourRoles` (API decision 28: they are `swatch:` words). One reference chest uses at least seven materials.
3. **A colourway** maps each role to a material or swatch, a ramp and a finish, with inheritance. An item that names only a material gets a derived colourway: plate = the material, fittings = a contrasting metal, lacing = dark leather, base = near-black cloth.
4. **Each outward ply steps value or finish by default** (`plyStep`); neighbouring roles must differ in value or finish (a lint).
5. **Ramps rotate hue.** Over the red lacquer, hue runs from h32 at L\*28 to h19 at L\*67, chroma peaking near L\*37. Today's bake only multiplies value; F3's fixture is red under it.
6. **A saturation hierarchy:** one dominant field, neutral or C\* 45-55; accents by value, under 5% of the area; highlights less saturated than their base; cool darks under a warm field.
7. **Finish is part of each role's identity:** stippled with sparkle, mail glint, matte cord, satin fabric, smooth lacquer. In the colourless suit, finish does the work hue does in the red one.
8. **The material keeps its read.** A lacquer finish may colour the main role (red lacquer over steel) while the metal reads at worn edges, rims and fittings through the edge-wear term. **Tier never changes a base colour.**
9. **Lints on the resolved look:** value spread at least about 0.6; accent area at most 5%; neighbouring roles differ in value or finish; the ply step; the saturation hierarchy. Each is red on a fixture (F3).
10. **Scopes:** faction, style or role selects the colourway; element leans the accent, film and lacquer hue (`toward`); tier moves the finish; the seed varies each element; villagers are muted, as today.

On the shader side a per-look **role table** replaces `ink_surface[3]` and a **finish table** sits beside `family_pbr`; INK surface codes index the role table (F4).

![palette by role](thin_finish/img/04_palette_roles.png)
*The two reference suits measured by role (median sRGB of named boxes; L\* C\* h). A reference analysis by the method's reference unit, from the owner's photos.*

---

## 6. How tier, element, rarity and the other scopes act (decisions A2, A3)

**A2, recorded (the owner, for the T4 longsword: "Say a blue-ish hue, a slight glimmer on the edge, etc."):** tier moves finish and film on named roles: F0 tint, gloss, glimmer, tarnish and temper film. This supersedes PGS D70, and D120, D121 and D188's "tier never carries hue", **for finish and film only**. **Kept:** tier never changes a base albedo, and never bulk.

**A3, recorded (the owner: "notice how the slightly irregularity adds flavor and visual here, so slight variations in color, tarnish, and texture throughout will provide an aspect of realism"):** variation and tarnish exist at every tier. A higher tier refines them (`variation.amount` falls to about 0.4 of T1's) but never to zero. This supersedes `tiers.jitter` falling to 0 at T4 (`D/gear-details.json`).

| Scope | What it moves | First rows | What it never moves |
|---|---|---|---|
| Tier | finish, small effects, profile sharpness, outline profile | per step T1-T4: roughness 0.6 / 0.45 / 0.3 / 0.12; tarnish 0.6 / 0.35 / 0.15 / 0.05; `variation.amount` ×1.0 / 0.75 / 0.5 / 0.4; glimmer none / faint / line / line plus sparkles; film tint on fittings and edges at T4; inlay colour from T3; bevel 0.45 to 0.15 of the thin half; the cut-line and terminal rungs (straight, notched, scalloped); tier rungs by presence only inside the template's envelope and with no thickness | bulk, base colour |
| Element | film tint; accent and lacquer hue (`toward`); glimmer tint; small presence effects | frost: film toward pale blue, a gloss lean | hit numbers, bulk on items |
| Rarity / grade | glimmer and sparkle density; flair (glint, hum), players only | - | shape and structure |
| Material | base swatch, metal reflectance, default finish, tarnish colour | - | - |
| Style / faction / role | colourway, finish row, connector kind | villager: mute, no sparkles | - |
| Weight | bulk: layer steps, coverage, flare angle and hang length | - | colour |
| Seed | `variation.phase` | - | anything else |

**The surface parameters and their kinds** (declared once, in `visual-designs.json` `surface`; carried by every component that has a swatch; never plan units, never hit-bearing; API decision 25):

| Parameter | Kind | Who may move it |
|---|---|---|
| Layer steps, crown, standoff; hang flare angle and length | bulk | weight, species or type, build, and one domain row (API decision 26: `armor.thin` scales every layer step); never tier |
| Cut-line profile choice, taper, terminal profile, bevel profile | shape | tier, material, style; never grade or role |
| Tier rung presence (a T3 crest, an added cascade lame) | structure | tier, inside the template's envelope |
| `finish.roughness`, `finish.clearcoat`, `finish.f0Lean` | finish | every baked scope |
| `film.tint`, `film.strength`, `film.iridescence` | colour | every baked scope; element by `toward` |
| `glimmer.width`, `glimmer.strength`, `glimmer.sparkleDensity` (`glimmer.sparkleFlair` on players) | finish (flair) | tier, material, grade |
| `wear.tarnish`, `wear.edge` | finish | tier, material, style |
| `variation.amount` | finish (range starts above 0) | tier, material, role, style |
| `variation.phase` | jitter | the seed only |
| Colour roles and `plyStep` | colour | style, faction, role, material |

The variation parameter is split in two because the stack lets only the seed move a jitter-kind parameter: a tier row on the amount is accepted, and the seed still decides which link is darker. The stack's domain bans hold the "never" column as data: element never moves an item's bulk, tier and grade never its base colour, weight never colours, and the seed moves only `variation.phase` (API decision 29).

**A new tag is one row.** `when.element: "any"` names every presentation-class element of `visual-rows.json`, never a status or the damage family (physical, slashing, piercing, crushing); `element.film` is written on `any`, so a new element is one row in `visual-rows.json` and reaches the film on armor, held and placed items with no other edit (P0-3; F5's `radiant` drill). The domains are data: `visual-designs.json` `domains` declares eight words (creature, person, armor, held, placed, vessel, stock, effect) and the group `item` (armor, held, placed, vessel, stock), expanded at load; a misspelt word or group is a load error (API decision 31).

---

## 7. The far rung under thin armor

The rule is VAS §2.6: the far rung tells category, size, armor weight and the power bracket (T1-T2 against T3-T4) from silhouette alone, never by bulk. The reference shows how (picture below, at a 40 px figure): the colourless suit is a bright torso block, dark shoulder flanks, the orange hip band and the wide trapezoid of the skirt and thigh panels; neither read comes from plate thickness.

- **Weight from coverage and outline families:** heavy is the flared hanging cascades at shoulder and hem (the trapezoid); medium a mail hem or skirt line below the waist with little shoulder flare; light no hanging line. Flare angle and hang length are the weight-scope bulk of the hang seat. A sode lame of length 0.15 at a 20-degree flare stands 0.051 plan (about 4 px at game14) past the sleeve: D82's 4 px, met by flare instead of crown height. Hems stay inside the D10 envelope (T13 gates them; the heavy hem's exception is asked only if Drill F needs it).
- **The tier bracket from outline profile, plus rim and value:** scalloped or notched hems and crest and finial profiles (the cut-line and terminal rungs, W5, W7, H3); sharper corners and tips; a static rim or glint at the silhouette; a wider value spread and brighter fitting accent at high tier. **Fallback:** a tier rung by presence inside the template's envelope. **Thickness is never the fallback.**
- **New terms fade by footprint,** like the existing INK fade, so at the far rung they never alias or shimmer.

| Old rule | Kept or retired |
|---|---|
| D89's signature: T1 against T4 outline IoU below 0.85 at game14 and eye14 | Kept (outline, not area) |
| T2's weight rows: different weights below 0.85 IoU, padded against mail below 0.92 | Kept |
| D82: the shoulder at least 4 px past the sleeve at game14 | Kept as an outline gate, met by flare; its crown heights 0.030-0.060 retired |
| D89's bracket: T2 against T3 differ by 0.012 tiles² of opened silhouette | Retired: thin, flat outline changes add almost no area |
| D17: each tier step 0.015 proud; T3 at least 0.032 deep | Retired |
| A detail roll read as 0.015 proud (`reliefMinPx 2`) | Retired: details are film |

Not yet measured: whether thin outline profiles alone clear 0.85 IoU at game14. Drill F decides it (D1) before the samurai drills are judged.

![the read ladder on the reference](thin_finish/img/01_read_ladder.png)
*The owner's two reference photos downsampled to the four rungs (40 px, 140 px, 420 px figures, and a chest crop). A reference analysis by the method's reference unit, not a render.*

---

## 8. The hitbox: what moves it, and what does not

- **No rendered geometry feeds a gameplay hitbox today.** Player reach is the per-class radius in `CombatDataLoader` (`sword_1h` 2.0 tiles); the player's hurtbox is a fixed 0.4-tile circle; enemy hurtboxes come from category and tier.
- **What binds the look is honesty:** VAS R13 (the hitbox mirrors the body); D10 (body and torso shells inside the 0.4-tile hit radius, pauldrons, gauntlets, held items and shields exempt by slot; T13 gates player-wearable families at a body radius of at most 0.405); D11 (a weapon's drawn length from its class ladder; tier lengthens it by ×1.00-1.06 only).
- So a bigger T4 sword would not change the gameplay hitbox, but it would break D11 and the tier envelope: the drawn blade would claim reach the swing does not have. The owner's instinct is the rule. Thinner plates, the suit, film and ink details, smoothing, chamfers, connectors, colour, sheen, glimmer and iridescent film are gameplay-neutral. No combat number changes; the parity trace `FINAL 8f2e12f7e27871ca` never moves.

---

## 9. Sheen: a tuning method, not only mechanisms

- **Physical metal reflectance is the base** (steel F0 about `#C4C7CA`, as palette data): dark metal is what made steel read as blue plastic.
- **Gear sees a stylized reflection environment:** the sky's radiance is clamped above the horizon for gear in `people_ground`, so a polished plate keeps a dark side and never mirrors a white sky; it works beside the existing ground reflection for gear (D195).
- **Edge and rim glints are exaggerated:** a thin bright line on chamfers and declared edges, and the glimmer row.
- **Tuned only through rows,** never per item.
- **The finish board (Drill 5, F6):** every finish row × material on a sphere, a chamfered plate and the T4 guard, in the lab's five light states (noon, dawn, dusk, lastlight, night), through the real shader; highlight peak, lobe width, value spread and sparkle density within bands set beforehand from the reference's fingerprints; a no-washout gate (a metal's mean value under the noon sky capped, its p5 below a floor); at night nothing brighter than cloth.

The owner chose physical metal with the stylized environment when he approved the method; checkpoint A shows a prototype of the clamp, and checkpoint B tunes it.

![what two data facts do to the longsword](thin_finish/img/09_longsword_T4_A_vs_B_REALSHADER.png)
*Real game shader (`PeopleHeldDetail`), the T4 longsword. A: as shipped (dark "blue plastic" steel, rounded guard bars). B: physical steel F0 and the dead tier bevel law, both applied as data by hand: crisper and steel-like, but washing toward the noon sky, which is why the reflection environment is tuned beside the physical base. From the method's finish unit (`GW/review3/finish/pictures/real_longsword_T4_A_vs_B.png`).*

---

## 10. Fidelity is kept, and it fits every body

**Fidelity first.** Thinning armor is not a fidelity cut: it moves information from thickness into finish, colour and film. Every detail module keeps its presence and count; only its form changes by rung (`relief` at the closest level only, `film` near and mid, `ink` far, `tint` at LOD1-LOD2). Budgets stay report-only. **The close-rung gate:** for the same look at eye8, at least today's count of INK and film records and today's normal relief.

**Every body, by rule** (PGS D180: rules, never a piece map):
- The first conformal layer offsets each people's **fit surface**: the body with the people's keep-out cells removed and its feature parts excluded (crests, trailers, crowns, blades, wing roots). It never follows the raw body.
- Every step is a fraction of the host radius times the people's gear scale; edge kits take the people's gear scale too (W0).
- The suit respects the keep-outs.
- **The keep-out rule.** A keep-out whose target compiles to nothing is a load notice naming the target and the vocabulary it was looked up in, never silent (today `AssetField.TargetCells` returns no cell with no notice, so the printed Versyn fit's crest, trailer and talon keep-outs are inert). A race part (`crest.*`, `talon.*`, trailers) resolves to the coverage cells of the part it rides, through the kit's attachment, instead of new per-race groups in the coverage vocabulary. **Every people's keep-out cell set is non-empty** (its count printed), and the gates check it (P1-1, K1, W3, W12, D0).
- The spike and Drill 1 run on Planoman, Arval, Nerrus, Solteria and Versyn with zero per-outfit race rows: no notices, nothing floats, keep-outs clear, the face totals met as fractions of each people's host radius.

![the base suit as a bridge](thin_finish/img/06_suit_bridge_MOCKUP.png)
*OFFLINE MOCK-UP, not the game shader. Today's (still thick) plates on today's base and on a near-black suit with a contact-shade gradient. The point is the base: on the suit, the gaps at neck, elbow and ankle read as intentional. From the method's postprocess unit.*

---

## 11. The second pass: what is kept, reworked, replaced and new

### 11.1 The ledger, in short

The full ledger, with file and line evidence per row, is PLAN §2.

| Area | Verdict | What changes |
|---|---|---|
| `LayerBuilder` (worn) | REWORK | Kind words become rows over four paths (§3 step 3); the companion skip gives a notice; each lame sits on its own base; hangs seat by host word and cascade; the paint kind; the element field's axis, sections, slots and `apron` seat; tent walls retired; the band's two-cell floor goes; edge kits at gear scale |
| The visible surface of a conformal layer | **REPLACE** (this role only) | `ConformalLayer` (§3, §12); the inflated solid stays as the logical layer and the fallback |
| The layered meshing chain (three copies) | REWORK | One `LayeredMeshing` function the bench, the probe and the lab all call (W0) |
| `StrataPlacer` | REWORK (algebra kept) | A hidden layer counts 0; face reach leaves the clearance; the hinge scans only its own span and host; landmarks from the host words (W4) |
| `AssetField` | KEEP + rework | Keep-outs that can fail (K1); junction anchors for connectors (W10) |
| `InterLayerAo` | KEEP | Retuned; it is the contact shade for armor and held |
| `LayerCoverage` | KEEP + extend | Cut-line profiles, the per-family ladder, inward-face θ rules, a signed-distance evaluator (W5) |
| `GearLayersConfig`, `gear-layers.json` | REWORK | About 367 absolute literals over 61 archetypes become relative thin bases; kind rows; T49 becomes "never less elaborate" (W6) |
| `LookAssembler`, `PieceBuilder`, `SurfaceChart` | REWORK / extend | Conformal pieces per level; masks by coverage; the colourway in `Substitution`; INK inputs on the game path (W1, W11, F3) |
| `BodyMesher` | KEEP | Its per-vertex report is what `ConformalLayer` reads |
| `BodyGeometry` | KEEP + extend | An opt-in chamfer slab profile, the default byte-equal (H5) |
| `DetailBuilder` | KEEP + extend | `film` and `tint` rungs; INK records carry their levels; the ridge's band as wide as its crest; a ridge over a face follows its host; new emitters dot, cord-row band, pin, toggle, piping; a call that places nothing gives a notice (W9) |
| `InkRegions`, `DetailAtlas` | REWORK | A per-look role table; a `dot` shape; patterns as rows from a parametric cellular generator; atlas capacity 24 to 48 layers (F4, F4b) |
| `GearGrammar` closed lists, `FinishRow`, the palette | REWORK / extend | Roles and vocabularies to data; named finish rows; colourways, ramps, `f0`, `plyStep`, the item roles; a swatch for every content material (F3, F7) |
| `PeopleShaders` | REWORK in place | Role and finish tables; physical F0; the reflection clamp; variation, tarnish, edge wear, glimmer, film and iridescence, each faded by footprint; clearcoat at any tier (F4) |
| Config copies in C# | REWORK | The shipped JSON embedded as the fallback; "embedded equals file" (F0) |
| Held composer, `HeldBuilder`, `WeaponPartsConfig` | KEEP + rework | The bevel law per part; the point law relative to the kind; closed lists (hold modes, covering shape, mirror plane, a part's colour role) become row words; role to material by colourway; creases on any loft; the contact shade at joints (H3, H4, H5) |
| `HeldStack`, `LayerStack` | NEW (as planned) | The stack's held and armor adapters (H3, W7) |
| Held routing (a closed if-chain), slot lists in code | REWORK | An item route table in data, a route-coverage lint, slot order from `gear-looks.json` (IT2) |
| Material token = first underscore token | REWORK | Longest-prefix match (`fire_steel_x` finds `fire_steel`) (F7) |
| Accessory kit pieces | REWORK | Jewellery families seated by host word (IT6) |
| **Crafting-station billboard cubes** | **REPLACE** | Station templates on the held grammar in a placed frame, tier by finish in a fixed footprint (IT7) |
| Gates in pixels of geometry; scratch renders as evidence | **REPLACE** | Outline, value and finish gates (W12); real-shader captures only |
| About 20 armor test files with absolute tolerances | REWORK | Re-based relative to each layer's step or the cell; each keeps a mutation that turns it red (W12) |
| `DecorGlyphs`, the sim's word maps | KEEP (code-bound) | Surfaced as the owner's decisions (§15.3) |

There is no new layer builder, no `ElementField.cs` or `Ribbon.cs`, no finishing subsystem and no `gear-finish.json`.

### 11.2 The three replacements, with their evidence

1. **How a thin conformal layer's visible surface is made.** Every lattice route is lumpy at LOD0 and cannot draw a crisp rim or scallop; smoothing it by a finer cell costs 3-4 times the vertices at the LOD-H cell and 12-17 times at the quarter cell, with 1.4-3.4 times the build time; and inflating one part leaves the composed body's join standing through the layer (15.0-16.4% of the body vertices under the arming coat poke through it at the fine cells). The third reason holds only for inflating a single part, so the spike also measures inflating the composed field (arm a').
2. **The crafting-station billboard.** There is no geometry system to evolve, and it writes tier as size and collision (`size = 1.1 + 0.12 × tier`), which the method forbids.
3. **The tent walls under hangs.** They run from the hang to the body through the mail skirt and read as a ladder of rungs at the hip (request SC-AR2-1); a thin hang with a standoff of 0.004 or less needs no wall.

---

## 12. The thin-layer route: (c), the hybrid

**The choice.** Today's layer forms stay as the logical layer. `ConformalLayer` makes the visible surface of the conformal kinds (§3 step 3), at every level (LOD0-2, LOD-H, LOD-V), from that level's body. Where a level's body has no vertex under a covered part (at LOD2 the base body has no forearm, so the heavy gauntlets meshed nothing: request AR3-5), it builds that piece from the nearest finer level that has one, and says so once. On other peoples it offsets the fit surface (§10).

**The probe** (an offline mock, the toy heavy chest at T1, review3's thin settings):

| Measure | Lattice, LOD0 cell 0.0221 | LOD-H cell 0.0111 | Quarter cell 0.0055 | Conformal (offline mock) |
|---|---|---|---|---|
| Body vertices under the arming coat that poke through it | 1.3%, max 0.0020 | **15.0%, max 0.0155** | **16.4%, max 0.0169** | 1.1%, max 0.0016 (the mock's own approximation) |
| Arming coat under the hauberk | 0.1% | 0.1% | 0.0% | 1.1%, max 0.0032 |
| Hauberk under shoulder cop | 1.9% | 1.2% | 0.3% | 3.8%, max 0.0016 |
| Vertices: arming / hauberk / cuirass | 3,114 / 1,290 / 582 | 7,341 / 5,338 / 2,498 | 22,039 / 21,492 / 10,594 | 1,116 / 1,106 / 528 |
| Chest and body build time | 4.2 s | 5.8 s | 14.3 s | not timed |

The mock's leftover pokes come from its own two approximations (its coverage test and its `t` formula disagreed on 3.4% of the vertices covered twice); in code both read one function, and the spike gates exactly that. **Arm (a'),** the formed shell built from every body part under its coverage, each inflated by the same `t` in the body's join groups (the composed field's offset), is measured beside (c) with the same metrics, and checkpoint A chooses.

**The fallback, per region, not a second system.** A region that fails the spike's gates on some people switches to its formed layer meshed at the LOD-H cell (arm a' if it measured better, else today's), with the `k/4 + 0.004` join floor where it applies; the switch is a flag with its picture, and the smoothing pass runs on it.

**Detail above and below the layer.** At LOD0, LOD-H, LOD-V and V the layer carries the chart, so INK draws there. LOD1 and LOD2 carry no chart (D168, kept to save bytes); each ladder's LOD1-LOD2 rung says `tint` or `none` (§3 step 6). Small marks are below a pixel there anyway (a 0.008 rivet is 0.6 px at game14).

![four routes, front](thin_finish/img/08_chest_routes_OFFLINE.png)
*OFFLINE MOCK with smooth normals, not the game shader. The same thin settings: today's lattice at 0.022, 0.011 and 0.0055, then the conformal offset. The lattice versions stay lumpy at the cops and show the hip skin through the mail; the conformal version reads as thin plates on the body. From PLAN's worn probe (`GW/review4/worn_probe/pics/front_chest_routes.png`).*

---

## 13. The phases and the task rows

Hours are agent-hours (S system, C content, I integration). The binding text of every row (its Files and its full Done when) is PLAN §4; the run executes it row for row. Every done-when can fail; thresholds are fixed before anything is measured (VAS §7); every capture goes through the real people shader with INK wired, and a prototype is labelled as one.

### 13.1 Phase 0: close what is in flight, route the requests, write the docs, commit, merge home

| ID | What | Done when, in short | After |
|---|---|---|---|
| P0-1 | SC-WE2 close (merges 042-044, capture c1; the spec fold and checkpoint) | the fold check passes on the real spec; c1 kept (36 items, 0 errors) | - |
| P0-2 | AR4h finish (lab and probe INK, metrics), then merge into `a` | the armor capture through the real shader with INK; `[peoplethick]`, `[peoplegap]`, `[peopleclose]` print; WeightLadder and T82 green with their mutations red; the flat-shaded sheets gone | - |
| P0-3 | VS1b finish: the `item` domain group and `when.element: any` | a row on `item` binds a placed fixture; `element.film` on `any` byte-equal on all 15 elements; the damage class never fires it; misspellings are load errors | - |
| P0-4 | VS1br: independent review, fix and freeze | every finding closed or accepted; API frozen | P0-3 |
| P0-5 | AR3 paused; every open request routed | each request file ends in a dated status line naming its task | - |
| P0-6 | R0: these docs | only documentation changes; each superseded row carries a dated mark naming its replacement; the decisions quote the owner | - |
| P0-7 | COMMIT3, on the owner's word | a straight line from `d6319a93`: FW4, JC4, FW5, FW6, the VAS docs, the thin-finish docs; the four economy, settlement and combat-brain plan docs in no commit; each code commit builds | P0-6 |
| P0-8 | JH: the merge home of `a` (without `a3`), `b` and `vs1`, switches at `Legacy` | dry runs pass; `[peoplehash]` equals JC4's; enemy bodies and the parity `FINAL 8f2e12f7e27871ca` unmoved; every red a named, carried case | P0-1, P0-2, P0-4, P0-7, P0-9 |
| P0-9 | FX0: the merge refresh rule and T48 (a) over every SIL module | each self-test red before, green after | - |

### 13.2 Phase 1: the first proofs (throwaways; checkpoint A)

| ID | What | Done when, in short | After |
|---|---|---|---|
| P1-1 | **SPIKE-W:** thin layers on the suit, on every body, against the composed-field rework (a clone of `a`, never merged; on the owner's go its `ConformalLayer.cs`, keep-out fix and fit rows seed W1, K1 and D0) | on all five peoples at LOD0, LOD1 and LOD-H: (1) no inner surface pokes through an outer conformal layer by more than 0.0005 where the outer coverage holds it at least 0.012 in; (2) outer t minus inner t at least the step floor on every vertex covered twice, the coverage test agreeing with the stack formula; (3) the face totals as fractions of each host radius; (4) the four gaps at least 60% open, re-measured at rest; (5) masks, AO and NothingFloats run, failures listed; (6) a scalloped cut-line clean at LOD0 (an edge-length metric plus a picture); (7) a non-empty keep-out cell set per people, a failed keep-out a notice, the Versyn crest clear at eye4; (8) arm (a') measured beside (c). Captures through the real shader | - |
| P1-2 | **SPIKE-H:** the T4 longsword by data and finish (a clone of `b`, never merged): one continuous loft guard, bevels at the T4 law, the ornament field on `ink.low`, a `brushed` T4 surface, physical steel F0; a labelled prototype of the glimmer line, a blue-ish film and the reflection clamp | 0 compose notices and 0 capture errors at fp42 and near, noon, dusk and night; T4 area at most 1.03 times T1's; guard tip-to-root at most 0.6; no constant-section capsule on the T4 guard; no dark holes in the ornament field. Reported with the clamp on and off | P0-1 |
| P1-3 | Checkpoint A page | every gate of P1-1 and P1-2 with pass or fail and its picture, each captioned "real shader" or "prototype" | P1-1, P1-2 |

### 13.3 Phase 2: shared foundations (real tree, after JH)

| ID | What | After |
|---|---|---|
| F0 | The C# config copies come from the embedded file; "embedded equals file" | JH |
| F1, F2 | VS2m (the catalog carrier) and VS2 (the body field and host words), plus the item host words `finger` and a derived `encloses` | JH |
| F3 | The colour model and finish rows (§5): derived colourways, the ply step, hue-rotating ramps, the lints, physical steel F0 that still passes the read-apart lint, the strap's `leather` role baked from the colourway (request AR3-3) | JH, F0 |
| F4 | The shader terms and tables (§3 step 8): uniform block at most 16,384 B; each term faded by footprint with a test that fails without it; irregularity per element non-zero at T4 (at least 0.4 times T1's) | JH |
| F4b | Patterns as rows: a parametric cellular generator; a brocade motif and a mon added with an empty `*.cs` diff; the atlas pinned at 48 layers (16.8 MB) | F4 |
| F5 | Stack rows for gear; the new-tag drill (one `radiant` row moves the film on armor, held and placed fixtures, no C#) | P0-4, JH |
| F6 | The finish board (Drill 5) and the sheen tuning (§9) | F3, F4 |
| F7 | Every material as a palette row (77 materials, `etherion` included), alloys as base metal plus film, longest-prefix tokens | F0, F3, F5 |
| F8 | The seam split, jointly (requests AR2b-1, FW5-3) | JH |

### 13.4 Phase 3: the worn substrate in place (W1 onward after the owner's go at checkpoint A)

| ID | What | After |
|---|---|---|
| W0 | One layered meshing chain; edge kits at the people's gear scale (request AR4h-1) | JH |
| K1 | Keep-outs that can fail (request AR4h-2) | W0 |
| W1 | `ConformalLayer` in production: the spike's gates (1), (2), (7) on all five peoples at every level; the LOD2 gauntlets draw (AR3-5); 1 and 8 threads equal; game bytes unchanged at `Legacy` | checkpoint A, P1-1, W0, K1 |
| W2 | `LayerBuilder` routing, kind words kept; a 0.004 band builds with no floor; belt and neck band at plan width (AR3-8) | W1 |
| W3 | The paint kind and the base suit (AR2a-1 closed) | JH, K1 |
| W4 | `StrataPlacer`: keep the algebra, stop the onion | JH, F2 |
| W5 | Coverage cut-lines, the per-family ladder, face rules, the evaluator | JH |
| W6 | Relative bulk: one row (`mul 0.5`) halves every outfit's steps; no absolute thickness literal left; the cap's bill roots in its cap (AR/data-2) | W4 |
| W7 | VS3a, plus the tier outline rung (VS1b's `tier.finish.t3` notches a fixture hem; T4 area at most 1.03 times T1's) and purpose hosting (requests AR3-1, AR3-7, AR/data-1) | F1, F2, W5, W6 |
| W8 | The element field in place: sode and kusazuri cascades on every people; tent walls retired (SC-AR2-1); tassets follow the thigh, mail hangs follow the hip (AR3-6) | W2, F2 |
| W8b | The element field's modes: axis, sections, slots, `apron`; splints and tiles from rows with an empty `*.cs` diff | W8, F2 |
| W9 | Details as film and tint; INK records by level (FW6-2); a ridge over a face follows its host, relief at most 0.001 (ARfix2-1); the crest's worn size (AR3-4) | JH, F4 |
| W10 | The finishing pass for armor plus the smoothing pass (§3 step 7) | W1, W8, W9 |
| W11 | Assembly of finish on the game path; INK on `PeopleLibrary` figures; per-mesh record counts (FW6-1) | W10, F3 |
| W12 | Gates and tests re-based, retired (D17, D82's crowns, D89's area, the band's two-cell rule) and added (thickness by face, gaps at rest, the conformal step floor, every people) | W1-W8b; final pass after W11 |

### 13.5 Phase 4: held wiring, the longsword, the other chassis (checkpoint B)

| ID | What | After |
|---|---|---|
| H3 | VS3h widened: `HeldStack`; the bevel law per part (T4 0.15, T1 0.45 of its thinnest half); the terminal rung; closed lists opened with fixtures (a crossbow-stock hold mode, an `x` mirror); the capsule and pattern-contrast lints | JH, P0-4 |
| H4 | VS3w widened: roles through colourways; creases on any loft with an edge; a non-loft covering; held details on the shared depth ladder, the cartouche on its stamp; `windings` read; the joint metric printed | H3 |
| H5 | The held share of finish: f0 and the static film per role; the opt-in chamfer | H4, F3, F4 |
| H6 | `sword_1h` rows in the method's style (continuous tapered swept guards with terminals; O37's second candidate; `crisscross` windings) | H3, H4 |
| H7 | Drill 3: the T4 longsword at the same size (area at most 1.03 times T1's, length ×1.00-1.06; a blue-ish temper film and an edge glimmer at near; guard faces at least 80% flat; taper at most 0.6; value spread at least 0.5; night contrast at game14 at least 1.35, today 1.07); the hilt reads | H5, H6, F6 |
| H4b | Optional: the V-only fuse, only if H7 reports the joint metric past its threshold | H7 |
| H8 | Drill 4: a new guard family and a rapier form as rows, timed | H6 |
| H9 | VS6h widened: axe, spear, bow, buckler, pickaxe, fishing rod; the heater-shield drill; the edge-ornament spacing ratio measured (WE/3 item 1) | H4, F5 |
| CP-B | Checkpoint B page | H7, H8, H9, F6 |

### 13.6 Phase 5: the gear drills (checkpoint C, which is CP1a)

| ID | What | After |
|---|---|---|
| D0 | Each people's keep-out rules, final | W1, K1 |
| D1 | Light and medium outfits, then Drill F (the far rung): weights below 0.85 IoU (padded against mail below 0.92); T1 against T4 below 0.85 at game14 and eye14, carried by outline profile, rim and value; T4 area at most 1.03 times T1's; 2-3 value masses in the reference's places; T13 | W5, W6, W7, W8, W12, F3 |
| D2 | Drill 1: the colourless samurai chest (zero code, rows in 30 min or less, timed; all five peoples; the face totals and gaps; the armhole open at rest; splint bands with mail rows; all 7 roles; the mid rung at 140 px; close-rung counts at least today's; beside the reference crops at equal scale) | W5, W8b, W10, W11, W12, F4b, F5, D0 |
| D3 | Drill 1b, and the whole suit worn together (gloves and leggings; the seams owned as decision 8 reads them; fp42 captures) | D2, W8b |
| D3b | The helmet by the same philosophy (a shape t-field; a bucket helm with a flat crown and straight sides, request AR3-6 item 1) | W8, W10, W12 |
| D4 | Drill 2 and 2b: the red suit from colour alone (every mesh hash equal), its different parts as rows; a brigandine chest as rows | D2, W8b, F4b |
| D5 | The standing drills: one armor row thins every outfit; one plate-chamfer edit changes every plate edge; one metal-finish edit moves every metal item; every user's hash changes and nothing else | D2, H7 |
| CP-C | Checkpoint C page | D1-D5, D3b |

### 13.7 Phase 6: every item (checkpoint D)

| ID | What | After |
|---|---|---|
| IT2 | The item route table (each of the 182 content ids drawn or declared "not drawn"; the steel-shovel drill; a synthetic invented "frost cleaver" routes to a hafted family with a frost film, no C#) | H3, H9, F0 |
| IT6 | Accessories as jewellery families; the circlet drill | F2, W2, F3 |
| IT7 | The placed frame and the station templates (all 20 stations, T1-T4 by finish, collision equal across tiers; the loom drill); step 1 is a go/no-go spike | H4, F3, IT2 |
| IT0 | The all-items sheet and its lints | IT2, F7, IT7 |
| IT8d | Lab drill: a mana potion (a vessel, a `glass` membrane row, `liquid` from an effect row) | IT2, F3 |
| IT9d | Lab drill: a frost turret T3 (one class row plus the item's tags; a fixed footprint) | IT7 |
| CP-D | Checkpoint D page | IT0, IT6, IT8d, IT9d |

**After the checkpoints** (already in FOLD_IN, widened): VS8a (every outfit × weight × tier × variant on every people, AR3's heavy rows re-authored on relative bases); VS8h (every class, tool, shield and prop, the arrow composer and the shepherd's crook); VS9, VT1, VT2; WE5-WE7 (engine draw; WE6 fixes WE/3 item 1); the cut-over AR8 and WE9; J2; I0-I9. **Players see the new look only after AR8, WE9 and I1.** The creature lane (VS3c, VS3p, VS4, VS4b, VS4g, VS5's creature half, VS6w, VS8c, VS8p, VS10, VS11, CP1b) starts after checkpoint C (decision 4).

**Totals** (PLAN §8.1): about 212 agent-hours to checkpoint D (142 S, 41 C, 28.75 I), about 189 to checkpoint C; about 27 of them were already in FOLD_IN. By dependencies checkpoint C is about 57 agent-hours away; the three-agent limit, not the dependencies, sets the date. A task past 1.5 times its estimate is reported with its reason.

---

## 14. Every item in the game

182 unique item ids in 10 categories. Today the game draws almost none of them in 3D (capsule mode, a box arm in first person, stations as icon billboards). Priority follows what players see most: the game starts in first person, so the held item and the forearms come first, then the palette, which colours everything.

| Category (count) | Treatment | Task | Data-only drill | Priority |
|---|---|---|---|---|
| Weapons (10 shipped + 5 test weapons; 9 classes and the unresolved whip) | Chassis rows per class; the bevel law and terminal rows; roles (blade `field`, fittings `accentMetal`, grip `cord`, haft `second`, the hum as film); tier through finish, film, glimmer and the terminal rung inside the slot box; hilt details film near, ink far | H3-H8, H9, VS8h | A rapier: a `forms` row plus a swept, tapering guard family (H8) | P1 |
| Tools (13) | Hafted (pickaxe, axe), pole (fishing rod), bladed (sickle) rows; tier through finish; no hum | H9, VS8h | A steel shovel: a hafted class row plus a tool route (IT2) | P1 |
| Armor, 5 slots (6 items) | The worn route: cutoffs at neck, elbow, hip, ankle; weight moves coverage, flare and hang length only; tier moves finish and the cut-line rung; helmets by the same method | Phase 3, D1-D4, D3b, VS8a | A medium brigandine chest (D4) | P1 gauntlets and sleeves, villager chests; P2 head and legs; P3 feet |
| Materials as colour (77; 17 swatches today) | A swatch, finish and tarnish colour for every material; alloys as base metal plus element film; longest-prefix tokens | F7 | Etherion: one palette row plus one token row (F7) | P1 |
| Shields (1) | The board chassis: face board, rim ribbon with a cut-line at T3-T4, boss dome, bands, heraldry as paint | H9, VS8h | A heater shield: one `forms` row (H9) | P2 |
| Crafting stations (20) | **Replace** the billboard: templates on the held grammar in a placed frame; tier through finish inside a fixed footprint | IT7 | A loom: one template, 4 tier rows, one placement row | P2 |
| The arrow (1) | Composed from its bow on the limbed chassis | VS8h | A broadhead | P2 |
| Accessories (3) | Jewellery families: a band or cord, the `setting` module, a `gem` role, seated by host word | IT6 | A circlet round `brow` | P3 |
| Villager props (4 held, 6 worn) | Pole and board prop rows; worn props stay layered; villagers muted | VS8h, VS8a | A shepherd's crook | P3 |
| Invented (LLM) items (unbounded) | Category, subtype synonyms and tags route an invented item to an existing family, with tier, material and element by rows | IT2 | A synthetic "frost cleaver" | P3 |
| Engineering devices (16) | Rows on the held grammar: a `device` chassis with a ground root; the jetpack a worn back family | IT9d; the catalog when gameplay places devices | A frost turret T3 | P4 |
| Consumables (16) | A `vessel` chassis; glass as a membrane row over an opaque liquid core | IT8d; the catalog when a use or drop feature exists | A mana potion | P5 |
| Materials as objects, dropped loot, chests | Deferred: `stock` rows, a bundle template, a container template, each when a feature draws it | when needed | An ingot of a new metal | P5 |
| Placeholder | Kept: the loud miss | - | - | - |

Resource nodes are not items; they stay procedural (an optional table could read ore colour from the palette, so one material row colours the ore, the ingot and the sword).

---

## 15. Modularity guarantees

### 15.1 The drills

Each is judged by an empty `git diff -- '*.cs'` across the drill, with authoring timed (30 min or less once the design is decided) and rendering at 5 min or less. A deliberately broken copy must refuse only itself, loudly.

| What it proves | Drill | Task |
|---|---|---|
| A new style | The red suit from colour alone; its laced scale-lame chest as rows; the brigandine; the splint and tile families | D4, W8b |
| A new weapon | A new guard family and a rapier form; the heater shield; the steel shovel | H8, H9, IT2 |
| A new member of a category | The circlet, the loom station, the frost turret, the mana potion, etherion, an invented frost cleaver | IT6, IT7, IT9d, IT8d, F7, IT2 |
| A new pattern | A brocade motif and a mon as pattern rows | F4b |
| A new tag | One `radiant` element row moves the film on armor, held and placed fixtures | P0-3, F5 |
| One change improves everything | One armor row thins every outfit; one chamfer edit changes every plate edge; one metal-finish edit moves every metal item | D5 |
| Every body | Drill 1 and the full suit on all five peoples with zero per-outfit race rows | D0, D2, D3 |

### 15.2 The lints that keep it so (each red on a fixture, green on the shipped data)

Every content item resolves to a drawn family or a declared "not drawn" row (IT2, IT0) · every material token is a palette key (F7) · the embedded config copy equals the file (F0) · no absolute thickness literal (W6) · a tier row on bulk and a grade row on structure are load errors (VS1) · a misspelt element, domain or group is a load error (P0-3) · a keep-out whose target compiles to nothing is a notice, and every people's keep-out set is non-empty (K1, W12) · a detail rung `ink` at a level without a chart is a load error (W9) · a cut-line rung past its family's ladder is a notice (W5) · a pattern row naming an unknown cell shape is a load error, and the atlas refuses a 49th layer (F4b) · the T4 silhouette area at most 1.03 times T1's for every item class (W12, H7, IT0) · T13 (W12, D1, D2) · a placed item's footprint constant across tiers (IT7) · the pattern-contrast lint: a fine pattern reads as surface, never as holes (H3) · no constant-section capsule on a T3+ guard or end cap (H3) · value spread, accent area, neighbouring roles, the ply step and the saturation hierarchy (F3) · a detail call that places nothing gives a notice (W9) · the conformal step floor (W12) · on every people: no notices, nothing floats, keep-outs clear (W12) · no content JSON edited (every task).

### 15.3 What still needs code after this plan (the owner's decisions)

1. A new weapon class or subtype word, or a new gathering-tool slot: the sim's word maps, profile table and tool slots are C# gameplay code (decision 6: a separate gameplay task, later).
2. A new shed glyph (`DecorGlyphs`, the effects lane): a new enchantment that reuses a glyph is a row; a new glyph shape is C#.
3. A seventh pattern cell shape (after F4b, a new motif is rows over six shapes).
4. A new chassis anchor meaning or grip family beyond H3's row words (rare).

---

## 16. Checkpoints and decisions

### 16.1 What the owner sees, and decides

| Checkpoint | What he sees | What he decides |
|---|---|---|
| **A: first proofs** (about 9 hours of running, day 1) | The toy chest thin on a near-black suit on all five peoples, front, side and back at far, mid and near; today's chest, arm (a') and route (c) side by side with their poke, vertex and time numbers; the bare shells; the thickness and gap numbers; the Versyn crest clear of rivets at eye4. The T4 longsword guard from data, T1 against T4 at fp42 and near, noon, dusk and night, plus a labelled prototype of the glimmer, film and clamp | Route (c), (a') or which regions take the fallback; whether thin reads as he meant; the metal direction. **The worn substrate (W1 onward) waits for this go.** |
| **B: finish** (about 85 agent-hours) | The finish board; Drill 3 with the hilt's details beside c1's crops; Drill 4; the six held representatives and the heater shield | The sheen tuning; the held style; whether the V fuse is needed |
| **C: the gear drills** (CP1a; about 190 agent-hours) | Drill F; Drill 1 on five peoples beside the reference crops; the full suit with the seams up close and first person; the helmet; Drills 2 and 2b and the brigandine; the standing drills with the thickness, gap and close-rung tables | The far read under thin armor; the seams; the outfit and held batches; whether the creature lane resumes; style corrections, as system rows |
| **D: every item** (about 212 agent-hours) | The all-items sheet at near, eye8 and game14; the 20 stations; the jewellery; the potion and turret drills; the shovel and invented-item drills | The catalog scope for devices, consumables and stock; when to cut over; whether the sim word maps move to data |

Every checkpoint page lists every gate of its drills with pass or fail and its picture, and is done only when no gate is unreported. His words at each are recorded verbatim in `GW/w24/decisions/` (`A.md` to `D.md`, one per checkpoint, written when it opens) and govern later rows.

### 16.2 The nine decisions, approved with the go ("I approve everything", 2026-11-13)

1. Go on this plan as a heavy second pass: the thin-layer spike first against the composed-field rework, checkpoint A gating the worn substrate; one new emitter; the kind words kept as rows; no held fuse stage; the station billboard replaced.
2. COMMIT3 before JH (never the four economy, settlement and combat-brain plan docs).
3. AR3 stays paused; its heavy rows are re-authored on relative bases in VS8a.
4. The creature lane waits until checkpoint C.
5. Items no game feature draws yet get one lab drill each now (a device and a vessel); their catalogs wait.
6. The sim's word maps, profile table and tool slots move to data later, as a separate gameplay task.
7. Auto-resume and parallelism: three agents at a time; one resume for the go's two sessions.
8. Four readings: the elbow mail belongs to the chest; the skirt belongs to the chest, outside the thigh panels; the leggings own their waist band; the boots start at the ankle.
9. The smaller calls: LOD1 and LOD2 get the `tint` rung, not a reduced chart; patterns become rows now (the atlas grows from 24 to 48 layers); the shed glyph vocabulary stays C# for now; **a `medial` ridge is one keel, and fluting appears only where a row says `ridge flute`** (request ARfix2-1's look call); race features as keep-out targets resolve to the coverage cells of the part they ride; helmets go through the conformal emitter with a shape field, the blob path as fallback.

Also recorded under the go, from PLAN §4.1: **a limbed chassis passes no edge to `SweptAttack`; a bow sheds from today's anchor, by rule, until a bow's ornaments are designed** (request WE/3 item 2, decision (a)).

---

## 17. Where the open requests go

PLAN §4.1 routes every open request in `GW/w19/requests/` to a row, and P0-5 wrote a dated status line into each file. In short: AR2a-1 → W3; SC-AR2-1 → W8; SC-AR2-2 and AR3-2 → W12; ARfix2-1 → W9 (and its look call recorded by R0); AR/data-1 → W7, F3, W12; AR/data-2 → W6; AR3-1 → F2, W7; AR3-3 → F3; AR3-4 → W9; AR3-5 → W1; AR3-6 → D3b, W8, D1; AR3-7 → W7; AR3-8 → W2; AR4h-1 → W0; AR4h-2 → P1-1, K1; AR2b-1 and FW5-3 → F8; AR2b-2 → D2; AR2b-3 → R0 (the spec's D117, §18) and W1; FW5-2 and FW5-4 → P0-9; FW6-1 → W11; FW6-2 → W9; WE/2 → H7; WE/3 → H9 and WE6 (item 2 recorded by R0); WE/data-1 → H6; WE/data-3 → H3; WE/data-4 → H6, H4. Served before the plan: AR/3, AR/4, FW5-1, WE/1, WE/data-2, WE2a-1, AR2-home-1. Raised after the plan: P0-3-2 (the VAS domain text) → R0 (§18); P0-1-1 (SC-WE2a's and SC-AR2's staged spec folds, the ERRATA marks, five merged-out sandboxes) → the owner, since no row names it.

---

## 18. What R0 changed in VAS, PGS and CLAUDE.md (2026-11-14)

Every change is append-only: no existing word was deleted or rewritten; each mark is dated and names its replacement.

**VAS** (`docs/VISUAL_ASSET_SYSTEM.md`):
- the scope line: every item in the game (§1.2's approval);
- §2.1: the conformal emitter, the kind rows over four paths, the paint kind, and the element field's modes;
- §2.3: the colour-role model and the `tint` rung;
- §2.4: the keep-out rule;
- §2.5: the finishing steps and the smoothing pass in the evaluation order;
- §2.6: the far rung under thin armor;
- §4.2 scope 2: the domains as data, with groups (API decision 31; request P0-3-2);
- §4.6: a domain row may move bulk (API decision 26); the surface parameters and their kinds;
- §4.8: the notice for an entity domain that is a group, undeclared or empty (request P0-3-2);
- §4.11: `when.element: any` and `when.domain` groups;
- §8.2: decision rows for A1-A4 and the superseded PGS rows.

**PGS** (`docs/PEOPLE_AND_GEAR_BUILD_SPEC.md`): dated marks on D15, D17, D18, D70, D82's crowns, D89's area bracket, D117 (the directional κ·cell rule, request AR2b-3) and RV4-14, D120, D121, D143, D188, O27, the tier law's `jitter` row (§3.7.8 Q5), the ridge module's `medial` variant (§3.7.5), and §5.14.3's bow edge; new decision rows D201-D207 recording A1-A4, the far rung, the medial keel and the bow edge; an Appendix D section, "R0: the thin, finished method (2026-11-14)".

**CLAUDE.md:** a few lines in the governing visual design section.

---

## 19. The pictures

Ten key pictures are in `docs/thin_finish/img/` (2.13 MB in all), each looked at and captioned with its provenance. Only one is a game render, through the real people shader (09); the reference analyses (01-04) are from the owner's photos; 05 is a measurement chart; 06, 07, 08 and 10 are offline renders and are **labelled as such: none of them is evidence of a look**.

| File | Provenance | Source in `GW` |
|---|---|---|
| `01_read_ladder.png` | Reference analysis (the owner's photos at four rungs) | `review3/reference/read_ladder.png` |
| `02_layer_cake.png` | Reference analysis (the owner's decomposition as layers) | `review3/reference/layer_cake.png` |
| `03_thinness.png` | Reference analysis (pixel zooms of the colourless photo) | `review3/reference/thinness.png` |
| `04_palette_roles.png` | Reference analysis (palette by role) | `review3/reference/palette_roles.png` |
| `05_growth_vs_target.png` | Measurement chart | `review3/thickness/pics/growth_vs_target.png` |
| `06_suit_bridge_MOCKUP.png` | OFFLINE MOCK-UP, not the game shader | `review3/postprocess/pics/demo_suit_bridge.png` |
| `07_relief_vs_film_MOCKUP.png` | OFFLINE MOCK-UP, not the game shader | `review3/postprocess/pics/demo_relief_vs_film.png` |
| `08_chest_routes_OFFLINE.png` | OFFLINE MOCK, smooth normals, not the game shader | `review4/worn_probe/pics/front_chest_routes.png` |
| `09_longsword_T4_A_vs_B_REALSHADER.png` | **Real game shader** (`PeopleHeldDetail`) | `review3/finish/pictures/real_longsword_T4_A_vs_B.png` |
| `10_guard_data_only_OFFLINE.png` | OFFLINE RENDER with the mesher's normals, not the game shader | `review4/held_spike/guard_before_after.png` |

![the owner's decomposition as layer cakes](thin_finish/img/02_layer_cake.png)
*The owner's decomposition of the colourless suit, read bottom-up: base first, each row one layer further out. A reference analysis by the method's reference unit, swatches cut from the owner's photo.*

![how thin plates read](thin_finish/img/03_thinness.png)
*How thin plates read on the reference: rim lines and step lines, not rounded volume (sode lame edges 2 px bright with a 10-15 px step; a knee-plate rim 1-2 px; a rivet head about 17 px). Pixel zooms of the owner's colourless photo.*

![relief against film](thin_finish/img/07_relief_vs_film_MOCKUP.png)
*OFFLINE MOCK-UP, not the game shader. Left: today's cuirass at LOD0, one shell plus 123 relief solids. Right: the same shell with flutes, trim, a gold line, rivets and tarnish as film.*

![the T4 guard from data](thin_finish/img/10_guard_data_only_OFFLINE.png)
*OFFLINE RENDER with the mesher's own normals, NOT the game shader. Left: the T4 lunate guard as shipped (five slabs, capsule ends, no join). Right: the same slot by data only: a block plus a tapered, swept loft arm with a spatulate end. From PLAN's held spike; P1-2 re-captures it through `PeopleHeldDetail`.*

**Cited, not copied** (all in `GW`): the owner's photos `reference/samurai_colorless.png` and `samurai_red.png`; the reference unit's `review3/reference/{ann_chest,ann_gloves,ann_gloves_red,ann_legs,modular_compare,value_hue_maps,red_ramp,finish_fingerprint,palette_colorless,palette_red}.png`; the modularity drill `review3/modularity/pictures/{drill_chest_compare,drill_vs_reference_chest}.png` (flat-shaded, geometry only); thickness `review3/thickness/pics/{sections_heavy,thin_masked_heavy_t4_front_side,arm_closeup_current_vs_thin,layered_heavy_t4_front_side}.png`; postprocess `review3/postprocess/pics/{t4_torso_all_vs_shells,cuirass_components_ranked}.png`; finish `review3/finish/pictures/{fig1_guard_bevel_sections,fig2_value_saturation,fig3_palette_and_roles,fig4_finish_vocabulary_ILLUSTRATION,real_longsword_T1_vs_T4}.png`; the worn probe `review4/worn_probe/pics/{side_routes,hip_routes,shoulder_routes,scallop_sub,conformal_lods_scallop}.png`; the held spike `review4/held_spike/held_fuse_spike.png`; SC-WE2's c1 crops `checkpoints/people/SC-WE2/pictures/sign_*.png`.

---

## Appendix A. What was not verified when the plan was written

From PLAN Appendix A; the spikes (P1-1, P1-2) and checkpoint A exist to settle the first items:
- The conformal route ran only as an offline mock (Planoman, the toy chest, T1). Skinning, LOD-H and LOD-V, the cache, the real shader and the other four peoples wait for P1-1.
- Arm (a') was never built; at joins it is an approximation of the composed field's offset.
- The helm's shape t-field on a head blob is untested (D3b's fallback is the blob path with the smoothing pass).
- How the `tint` rung looks at LOD1 is untested.
- The loft guard was seen only through the mesher's own normals, never through `PeopleHeldDetail`; its outline numbers (T4/T1 area 0.985, IoU 0.881) are broadside, without bound modules, not at game14.
- Whether superellipse lofts meet "80% flat" was not measured.
- A placed object through the held composer at world scale, and glass as a membrane over liquid, are unproven (IT7 step 1, IT8d).
- Whole-figure vertex counts and build times on the conformal route were not measured.
- Whether thin outline profiles alone clear 0.85 IoU at game14 (Drill F decides).
- All hours are estimates; history says they run over, which is why the rework line and the 1.5x report rule exist.
