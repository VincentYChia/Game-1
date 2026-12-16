<!-- v0.2 DRAFT — 2026-09-03. Design theory for a tag-driven modular visual system. Round-2 draft for designer
     feedback. Built from two 15-19-agent design/critique workflows (ground -> design panel -> judge -> synthesize ->
     adversarial critics; then modes -> catalog+trace coverage audit -> synthesize). v0.2 folds in the designer's
     three refinements: (1) modularity is a BACKEND principle, invisible to the player; (2) anchors are FIELDS
     (points/paths/surfaces), not just endpoints; (3) a second construction mode — spline-skeleton accretion — for 3D
     bodies. It carries an HONEST coverage audit (§10): the theory is largely real on the 2D crafting surface, aspira-
     tional on 3D bodies. The dedicated recognizability/budget critic round was cut by a session limit; §14 flags it.
     v0.4 — 2026-09-18. Reconciled against the source by a thirteen-sector audit-and-repair pass; §18 records the method,
     the shape of what it found, and what it did NOT repair. The version moves when the DOCUMENT's claims change, not
     when the code does. Several §12 backlog marks, §16.7's shipped/spec split, two rows of the §10 audit and §17.7's
     open list were wrong in BOTH directions — things called unbuilt that exist, things called shipped that are half
     shipped — and are corrected in place. Wrong claims are struck through, never deleted: this document's value is
     that it keeps the record of what it used to believe and what falsified it.
     v0.5 — 2026-09-30. The 3D creature bodies were built (CREATURE_BODIES_BUILD_SPEC.md, waves 0-5, gated). As that
     spec's section 10 asks, the claims it falsified are struck through and point at the as-built state: §4.2, the
     3D-body row of §10, §12 [2], [3] and [12], and §14's GolemProbe. The spec, not this document, is the reference
     for how bodies work; its Appendix D records where the build departed from it. -->

# Modular Visual Theory v0.2 — Scaffold → Accretion → Modulation, done invisibly

**Meta-principle (one line):**
> A Generator lays down a **SCAFFOLD** and — while drawing it — publishes the geometry it just built as an invisible
> **AnchorField**. Decorators **ACCRETE** onto that field (bind AT-point / ALONG-path / OVER-surface). Each accreted
> piece is **MODULATED** by the tag sentence's size/count/color/speed/intensity/duration axes. **All of this lives on
> the backend; the player reads one authored visual — never a body with parts stapled on, never a seam, never an
> endpoint marker.**

Two scaffold kinds publish the **same** AnchorField type, so one grammar runs over both:
- **base-MOTION** (2D / effect) — a motion path that lives ~0.3 s (a firework, a chain arc, a skill impact).
- **spline-SKELETON** (3D / body) — a persistent `Curve3D` frame clad in primitives (a golem, a beast, a boss).

This extends — never forks — the crafting minigames' **Tag Theme Dictionary** (`CRAFTING_MINIGAMES_MASTER_PLAN.md`
§2): *fire means the same thing everywhere; only its manifestation changes.*

---

## 0. Locked decisions (2026-09-03, designer round 2)

These resolve four of §13's forks and are now design constraints, not options:

- **D1 — 3D-body fidelity: fund non-cube primitives UP FRONT.** The first body pass is *not* cube-only. A bounded set
  of accretion solids (box + faceted prism + curved carapace plate + organic ellipsoid/wedge + metaball/soft-hull for
  oozes) lands before any creature ships, so beasts/insects/slimes read authored from day one — not just golems. *(Cost:
  higher up-front; discipline required so the primitive set stays bounded — see §14 critique.)*
- **D2 — Aura/effect layer is a GLOBAL, REUSABLE ASSET, 2D-billboard for now.** The render path is **not** enemy-specific:
  one global effect-overlay service drives enemy auras, **crafting-minigame effects, and full-screen / on-screen
  effects** alike. It ships as a 2D billboard/CanvasItem overlay now (can't conform to a 3D silhouette yet — freeze/
  shield stay ring+tint until the 3D decorator layer lands), but it is architected as the *one* place any decorator/
  effect binds, across every surface. This is the concrete realization of "one alphabet everywhere."
- **D3 — Build the FULL phase scheduler (Sequencer) now.** telegraph/contact/impact/decay + REPEAT + cross-fade +
  live-gameplay-state binding, up front — so recurrent tip-bursts, persistent hold-and-expire auras, and honest
  telegraphs work from the start rather than being retrofit.
- **D4 — Process order: FINISH THE CRITIQUE → POLISH THE THEORY → *only then* code.** No implementation begins until the
  adversarial critique is complete and the theory is at a settled version. "Methodical work runs smoothly."

> **Critique outcome (§14): D4 is VALIDATED and vindicated; D1/D2/D3 are all STRESSED by grounded, code-verified
> findings and need refinement before they're safe to build against.** D1 as written *deletes the sprite that actually
> makes creatures recognizable today* → refit as **sprite-floor + additive accretion + a three-strategy body split**
> (F2/F3). D2's "one binding target" is a coordinate-regime error → **split into one shared vocabulary + per-surface
> binders**, keep enemy auras 3D (F5). D3 binds to a boolean flag with no stacks/duration → **add a live-state channel
> first** (F4). And a **global VFX budget arbiter is a prerequisite (backlog [0])**, not a fork (F1). None is fatally
> wrong; all three are mis-specified in ways that would ship as defects. The "then code" gate opens only after v0.3
> folds F1–F5 in **and the GolemProbe (§14) returns a pass.**

**Final rulings (2026-09-04, round 3 — the "then code" gate is now OPEN, starting at backlog [0]):**
- **R1 (refits D1):** 3D bodies stay **PNG/sprite-based** for now. The accretion mode is **parked, not deleted** —
  shuffled aside to revisit later; the sprite is the recognizability floor. The GolemProbe becomes a *later* experiment,
  not a blocker.
- **R2:** first code = **`VfxBudget` arbiter (backlog [0])**.
- **R3 (resolves NF3 / refits D2):** **split** — one shared draw-vocabulary + hue source, **per-surface binders**;
  enemy auras stay on the 3D path.
- **R4 (resolves NF2):** **yes**, add the live-state channel — refactor `VisualEffects` (`ISet<string>`) into a rich
  per-status state dict; accepted as in-scope Core work.

---

## 1. The one honest idea

Permutation beats authoring — **but the multiplier is not free.** The real currency is not "number of elements," it
is **the number of INDEPENDENT, PERCEPTUALLY-LEGIBLE axes** you actually build. 40 primitives give you the alphabet;
the axes give you the exponent. An axis only counts if two settings on it produce a look a player calls *different*
(a ±15% size nudge on a 0.3 s puff is below the just-noticeable-difference — it's polish, not variety). So the design
job is: **maximize independent legible axes, and keep every seam invisible so permutation never becomes a "permutation
tell."**

---

## 2. Five tag roles — the grammar (a tag set is a sentence)

Every tag resolves to **exactly one role per host-slot**:

1. **Generator** — the scaffold: base body/motion (2D) or spline skeleton (3D). The root **verb**.
2. **Decorator** — a small element **accreted at an anchor**. The **suffix**. *Theme-sibling-indexed*: swap the body's
   theme and the sibling swaps for free (fire→sparkler, life→bloom-bud, ice→frost-rime), bind-mode intact.
3. **Modulator** — bends an orthogonal scalar (speed/size/color/count/intensity/duration). Renders nothing alone.
4. **Sequencer** — splits the sentence into phases (telegraph→contact→impact→decay) or **repeats** it. Makes a tip-burst
   *recurrent* rather than one-shot.
5. **Gameplay-only** — a **first-class role, not a degradation case.** Context/equipment/armor/class/playstyle and
   phase-less triggers have no visual by design; they may gate *where* a sentence plays, not draw.

```
Sentence := Backdrop?  Clause  (Sequencer Clause)*
Clause   := Generator  Decorator@Anchor*  Modulator*
```

---

## 3. Anchors are FIELDS, not points (the invisible substrate)

The keystone of v0.2. **`AnchorField` is a returned value struct — never a Node, never drawn.** A Generator, while it
draws its body exactly as today, *also* publishes the geometry it already computed, in three kinds — each chosen to
match **what an effect means**:

| Kind | Represents | Bind mode | Examples |
|---|---|---|---|
| **POINTS** `{Name, P, Normal, Radius}` | an *event at a place* | **AT** — emit once, oriented by Normal | recurrent burst at a firework TIP; scorch at CONTACT; bud at TENDRIL-TIP |
| **PATHS** `{Name, Sample: t→(pos,tangent,normal), Length}` | a *phenomenon travelling a route* | **ALONG** — walk t=0..1 at chosen spacing, drop tangent-oriented instances | ripple/flower down a firework line; frost creeping along a beam; petals down a vine |
| **SURFACES** `{Contains, SamplePoisson, Bounds}` | a *condition covering a body* | **OVER** — scatter N Poisson-disc samples inside | rot over a fruit; flame-wrap over an elemental; moss over a golem hull |
| **LIVE-PATH** `{provider: Func<t→(pos,tangent)>, ttl}` *(F4)* | a *route on a MOVING entity, known only frame-by-frame* | **ALONG, re-sampled each frame at bind time** (not publish-time) | knockback wake behind a flung body; projectile-in-flight trail; chain-lightning tracking a fleeing target |

Three thin **binders** (`BindAt` / `BindAlong` / `BindOver`) are the *only* new readers — they compute raw coordinates
from the field and call the **existing dumb primitives** (CraftFx.Ring/Streak/Wisp/Burst, SkillVfx.Burst). ALONG
spacing = `clamp(baseSpacing / countMod, minGap, len/2)` with a hard particle cap → MultiMesh fallback. Anchor **names**
are a ratified enum `{LINE-END/TIP, CENTER/CORE, CONTACT, SPINE/PATH, TENDRIL-TIP, NODE, SURFACE, EDGE, RIM, APEX,
ORIGIN}`; ~~a bind to an unpublished name is a **build-time lint error** — no dangling decorator, no invisible seam.~~

**Built, and not as specified (2026-09-18).** All three bind modes exist — but not as three binder functions over the
dumb primitives. They are one `Targets(field, scaffold, bind)` switch inside the Assembler
(`scripts/tools/VisualSpec.cs`), over a field **derived** from the scaffold (`Scaffold.Field()`) rather than published
by a generator while it draws. That is §16.1's "derive last" model quietly winning over this section's "publish while
drawing" model, and it is the better answer: anchors follow a deform for free because nobody keeps them in sync.
Anchor **names are strings, not a ratified enum** — the published set is whatever the generators name their curves
(`RIM`, `SPINE`, `ARC-EDGE`) plus the derived `ORIGIN` / `TIP` / `CENTER` / `SURFACE`, and `*` matches any. A bind that
matches nothing is **not** a build-time lint error: it increments `Stats.Unbound` and pushes a runtime warning naming
the bind index, the mode, the anchor and the generator that failed to publish it. Strictly better than the silence it
replaced — the decorator simply was not there, and the caller discarded the stats — but it is a log line, and it only
helps someone who is reading the log.

**Grounding verdict (verified against source):** POINT and PATH are **low-risk re-exposes** — the parametric math
already runs and is thrown away today (`SkillVfx.Beam` computes `from.Lerp(to,t)` + endpoints; `StateVisual.Molten`
fans 4 veins `c→c+dir*R*0.82`; Wisp/Streak/Wake iterate `t=i/segs`). Publishing it is exposing existing geometry, not
writing new. **OVER-surface is genuinely NEW code** — no current primitive takes a `Contains` predicate; every
`StateVisual` draw is center-anchored. This is the single most load-bearing new primitive (see §12 [2]).

**Update (2026-09-18): it was written, and it is not what was specified.** What exists is a **disc**
(`AnchorSurface {Center, Normal, Radius}`, derived from any closed curve) scattered with a golden-angle spiral — not a
`Contains` predicate over an arbitrary region, and not Poisson. It covers a ring's interior and nothing else. And
**nothing in the game binds OVER**: `BindMode.Over` is written in exactly two places, the `switch` that implements it
and the `Describe()` that would print it. The Lab does draw an OVER scatter, but through its own older prototype
(`scripts/tools/AnchorField.cs`), not through this enum — so even the one demo of the mode does not exercise the code
that ships. So the keystone is half-paid, and the half that is missing is the load-bearing one — the *sampler* was
always the easy part; the *surface* was the point, and there is still no body, hull or item silhouette in the game
publishing one.

---

## 4. The two construction modes

### 4.1 base-MOTION scaffold (2D / effect)
Generator draws its body unchanged, returns an `AnchorField`. Binders staple decorators AT/ALONG/OVER. **This is
already the de-facto pattern on the crafting surface** (attack tell, projectiles, sigil ink-fill, rhythm token,
lights-out ripple, quality seal) — generators compute muzzle points / arc-path samples inline and consume them
immediately. That *is* the anchor-field pattern working without the formal abstraction, which is why 2D AT-point /
ALONG-path earns trust today.

### 4.2 spline-SKELETON scaffold (3D / body) — "Skeleton Accretion"
For any persistent, silhouette-legible 3D solid that must read as one authored creature from every angle. **Three
passes:**
1. **Scaffold** — `SplineLibrary.For(Category)` → a skeleton of named `Curve3D` bones (Humanoid / Quadruped / Hexapod /
   Blob; Dragon = Quadruped + wings + neck + tail), each `{tag, thickness, budgetWeight}`. Frame-scale (from
   `VisualSize`) sizes the whole frame.
2. **Accretion** — `totalPieces` (from Tier) split per-bone by `budgetWeight`; walk each bone t=0..1, ring K positions
   at `radius = thickness` → one `BoxMesh` per OVER-surface anchor; deterministic `Hash01(seed ^ bone ^ ring)`.
3. **Modulation** — per-piece **rotation-jitter / overlap / edge-length / frame-scale**, which are *literally the effect
   mode's SIZE/COUNT/INTENSITY axes re-bound to a static solid*: `construct=structure` → low-jitter/high-overlap clean
   hewn mass; `undead=high-jitter/low-overlap` → gappy exposed-bone; `ooze=volatile` → soft-overlap dissolve. Finish:
   MultiMesh batch → `SurfaceTool` merge → seam-AO.

~~It publishes the **identical AnchorField** (joints=Points, bones=Paths, swept tube=Surfaces), so the same
binders/decorators staple over it — proving the non-fork.~~ ~~**Honest status: 0% built** — `CombatWorld.SpawnEnemy`
renders every enemy as one `BillboardCube` keyed on Category/VisualSize (`CombatWorld.cs:568`); Tier only scales;
CombatTags are present-but-unused.~~ **Correction (F2/F3):** that BillboardCube is **not bare** — `BillboardCube.Build`
textures a hand-drawn `IconCache` sprite onto the quads (`BillboardCube.cs:41`), and *that sprite is the current
recognizability source.* So this mode is not just unbuilt, it must be **additive to the sprite, not a replacement**
(F2), and it is really **three body strategies** — merged-solid accretion (proven), profile-swept mesh (muscled
animals), implicit-surface (oozes) — not one grammar (F3). ~~Architecturally promising; today it exists only as design,
and its headline claim is **unverified until the GolemProbe (§14) passes.**~~

**Status (2026-09-30): built, as specified in `docs/CREATURE_BODIES_BUILD_SPEC.md`.** Read that document, not this section, for how
bodies work.

- **What is built.** Waves 0–5 are built and gated. All 16 shipped species have 3D bodies, in combat and in the
  proving ground.
- **The sprite floor (F2) holds.**
  - F12 cycles Sprite → Portrait → Mesh.
  - Sprite stays the default for species with art until the owner's blind naming (spec §12.3).
  - Art-less species get the mesh in every arm.
- **How the three passes were really built.** Not as `SplineLibrary` + one `BoxMesh` per anchor + `MultiMesh`.
  - **Scaffold:** bone splines (`BoneSpline`). The skeleton comes from data: eight plans plus species rows, in
    `creature-bodies.json` and `creature-species-*.json`.
  - **Accretion:** 5 part kinds and 4 generators (§12 [12]).
  - **Merge:** every MASS part is fused into one signed-distance field per body and meshed by Surface Nets at three
    LODs (`BodyMesher`). So a seam is never stitched; there is one surface.
  - **Animation:** a skinned rig and an engine-free pose solver (`BodyRig`, `BodyPose`).
  - **Sockets** tie the pose to §17's attack carrier.
  - **An unseen species** derives its body from its definition (`BodyResolver`).
- **F3's three strategies became one field.** Lofts are the profile sweeps, and blobs are the implicit surfaces.
  F3's testable invariant held at Gate 2: the wolf added data, not geometry code.
- **AnchorField publication is deferred (spec D31).** A body publishes sockets, not an AnchorField, because a field
  with no consumer would be a dead channel. `CreatureBody.Field()` is reserved (spec §6.8) and deliberately not
  stubbed.
- **Where to read more.** The GolemProbe's measured result is in spec §11. The places the build departed from the
  spec are in its Appendix D.

---

## 5. Modifier model — same six axes, re-bound

Six orthogonal axes: **SPEED, SIZE, COLOR, COUNT, INTENSITY, DURATION.** Additive-delta on legibility axes (size/count/
duration), multiplicative on intensity, then stack-factor, then **clamp** — opposing tags net out gracefully.
JND-gated: only ranges that cross a perceptual threshold count as variety. An element declares `acceptedAxes` (or infers
from family). **Archetype → axis-defaults** (`pressure/deliberate/structure/volatile`) seed spacing/scatter/jitter/
overlap *before* per-tag modulators fold — the enforced "fire feels like pressure" bridge, and the same seeding drives
3D per-piece modulation. **The key v0.2 unification:** a 3D body's rotation-jitter/overlap/edge-length/frame-scale ARE
these axes bound to a static solid, so a **Tier climb is pure modulation — no new asset.**

---

## 6. Invisibility — "One Body, No Seams" (an enforced gate, not a hope)

**Invariant:** for any assembled visual, a player given the final frame cannot point to (a) a seam between parts, (b) a
pasted-on decorator, (c) regular/mechanical spacing, (d) color muddied to grey, or (e) an endpoint/anchor marker. Any
pointable failure **does not ship.** Four machines + a reviewer checklist:

- **M1 Geometric fusion** (accretion time) — overlap floor (≥18–25% interpenetration; zero-gap abutment is the #1
  "assembled" tell), per-piece rotation(±8–14°)/edge-length(±20%)/frame-scale so no two pieces share a straight
  silhouette edge, edge-bevel on contact faces, ONE shared material, and a **seam-AO** dark band (generalizing the dark
  rim `StateVisual.Flame` *already* draws — the proof-of-concept).
- **M2 Decorator fusion** (bind time) — **DeMuddy hue inheritance** (decorator leans ~0.22 toward the body's winning
  hue with S/V floors, so a fire-spark is unmistakably *of* the fire), **per-anchor additive-alpha budget Σα≤1** +
  z-order ledger (two sparks on one point must not blow out to white — white blowout *is* popcorn), and **seat-in**
  (bind slightly inside the surface normal + soft contact-glow → a lit gradient, not a sprite edge).
- **M3 Organic sampling** — golden-ratio 0.618 increment (**already in `StateVisual.Plume`** — quasi-uniform, never
  periodic) + tag-seeded jitter via deterministic `CraftFx.Hash01(entityId ⊕ tags)` (verified, sin-hash, no RNG → same
  body every reload). **Forbid `i*spacing` modulo placement** (N at 360/N° is the canonical tell).
- **M4 Telegraph** ("a tell, never a betrayal") — phases **cross-fade, never cut**, share the winning hue + the same
  anchor field, and the telegraph is always a faint **subset of the impact's own footprint.**

**Honest strength:** M2 (DeMuddy is real) and M3 (golden-ratio + Hash01 are in-tree) are buildable today with zero new
primitives — the crafting **sigil ink-fill already implements the hardest guarantee** (backend endpoint tracking via
`_paceArc`, no visible cursor). **Honest weakness:** M1 needs the unbuilt scaffold; ~~M4 needs the unbuilt Sequencer~~
(the Sequencer is built — §12 [8] — and M4's "telegraph is a subset of the impact's own footprint" is now a *property*
of the swept attack rather than a discipline, §17); the Σα≤1 alpha ledger **still does not exist** (co-anchored
decorators *will* saturate until it lands — nothing in the tree accounts alpha at all, only instances); and ~~"shared
hue across 2D/3D" is **false today** (`SkillVfx.cs` fire = (1,0.5,0.15) ≠ `visual_colors.py` fire = (255,140,40))~~ —
that literal is deleted and the 3D path is unified, while the 2D Workshop diverges by decision (§7).

**M3 acquired its first measured failure this pass, one layer below where the rule is written.** The organic sampler
was fine; the ring it drew onto silently was not. A closed ring samples its rim wave at `t = i/n`, so the displacement
is *exactly* zero at every sample whenever `2f` is a multiple of `n` — and four shipped elements sat precisely on that
resonance (spike 12/12, radiant 24/12, forked 10/5, shattered 5/5). They did not ripple faintly. They drew as plain
regular polygons, losing the whole silhouette channel, and nothing anywhere reported it. The guard now lives at the
sink (`Deform.Wave`) rather than in the table, so no future row or JSON edit can re-arm it. Related, same layer:
`Deform.Twist` applied a ring's own plane normal as its twist axis, which is geometrically a no-op that carries the
last sample past the first — a doubled, folded lobe at the seam, which is an "assembled" tell of exactly the kind §6
says does not ship. A ring is now twisted about an axis in its plane by a periodic angle, so it warps into a saddle and
stays closed.

---

## 7. Consistency — extend the dictionary, one color source

Add a `Visual` cell to each Theme-Dictionary row (`FIRE → {generator: lick-flame, archetype: pressure, decorators:
[scorch, sparkler], color: heat}`), same row as the gameplay knobs, so the visual verb can't contradict the gameplay
verb. **All hue lookups dereference one palette** ~~(`rendering/visual_colors.py` / `visual-config.JSON`)~~. The source
turned out to be neither of those: it is `Definitions.JSON/visual-rows.json`, one row per semantic carrying hue **and**
shape, motion, archetype and sibling, parsed by `Game1.Core.Data.VisualRows` and reached from Godot through a single
accessor, `VisualTheme`. ~~*This is not unified yet*~~ — on the 3D path it now is: `SkillVfx`, `SkillGrammar`,
`ImpactBurst`, `StatusAura`, `SweptAttack`, `SkillDelivery`, `VfxDirector` and CombatWorld's damage numbers all resolve
through that one accessor; lookups are case-insensitive and alias-resolved (`ice`→`frost`, `regen`→`regeneration`);
the missing hues are rows. The `SkillVfx` literal is gone. A tag with no row resolves to a **magenta MISS row** on
purpose — a miss must be visible in a screenshot, never a plausible default.

**One boundary is real, deliberate, and recorded nowhere in code.** The 2D Workshop does not use these rows. It runs
`CraftStyle.All`, a palette keyed on **discipline** (forge orange, alchemy green, enchanter violet), because a
minigame's identity is its craft rather than the element of the thing being made. That is defensible, and it is the
single place "fire means the same thing everywhere" is suspended — but neither `CraftStyle.cs` nor `visual-rows.json`
says so, so the next person to notice the divergence will read it as drift and "fix" it.

**A second channel beyond hue:** theme collisions (green regen vs green poison) resolve by **motion direction**
(rise/bloom vs cling/downward) — already realized by existing primitive direction. A real accessibility channel, not
aspirational.

---

## 8. Worked examples

**(1) Fireworks — tip-burst AND along-line ripple, invisibly.** `{explode, fire, sparkler, ripple, fast, big, gold,
on_apex}`. `explode`→base-MOTION spawns N radial streaks, each drawn with the existing `CraftFx.Streak` but now also
returning `Points:[ORIGIN, TIP(Normal=outward)]` + `Paths:[SPINE sampler]`. `sparkler` binds **AT-TIP** (recurrent via
`on_apex` Sequencer → re-fires, not one-shot). `ripple` binds **ALONG-SPINE** (a ripple every ~R·0.4 down each line →
your "flower/ripple along the line"). `fast/big` fold speed/size; `gold` overrides hue on lines *and* propagates to the
bound decorators. Swap `fire→life` ⇒ `bloom-bud` sibling for a botanical firework, free. The player sees a firework;
the engine tracked LINE-END + SPINE anchors invisibly.

**(2) Golem — spline accretion.** `{golem, stone, tier3, construct}`. `SplineLibrary.For(golem)`→Humanoid skeleton;
`tier3`→~40 boxes split per-bone; walk bones, ring boxes at bone thickness; `construct=structure`→low rotation-jitter,
high overlap → clean hewn mass; `stone`→shared grey StandardMaterial3D; MultiMesh merge + seam-AO kills the cube-pile
tell. A `moss` decorator binds **OVER** the hull surface. Reads as *a golem*, not a box pile — *if* M1 fusion holds
(the open risk, §11/§14).

**(3) Crit — a non-animation effect.** `{critical}` on a heavy hit → `screen-shake` element (no geometry) + flips
`impact-flash@CONTACT` on the weapon's existing body. Produces an *effect*, not an animation. Immune target → muted
"blocked" variant.

**(4) Item icon.** `{metal, void, sharp, tier4, legendary}` → body-argmax → void body; metal demotes to a metallic-sheen
tint; `sharp`→`crack-vein@EDGE`; `void`→`corruption-wisp@EDGE`; tier4/legendary push brighter/bigger. *Needs* the EDGE
anchor + argmax resolver + void in the palette (all in the backlog).

---

## 9. Conflict-resolution rules (must be explicit or the grammar is undefined)

1. **Element-argmax** for two competing bodies (`[fire, frost]`, `[metal, void]`): pick by precedence weighting (1st
   tag=4pts, 2nd=3, 3rd=2); loser demotes to rider/decorator. ~~*Does not exist yet — only geometry has a resolver.*~~
   **Built** as `VisualRows.Resolve` — with rank **lexicographically dominant** over position, which the first version
   got wrong: multiplying rank by position weight let a rank-0.5 rider at index 0 outscore a rank-1.0 body at index 3,
   reintroducing the very `[physical, fire]`-renders-white bug the table was written to kill.
2. **Geometry is exclusive** (`resolve_geometry_conflict` returns ONE). Grammar must state the loser is dropped.
3. **Color precedence:** explicit output/quality override > body theme hue > rider sat/value. One `winning_hue(tags)`
   both Python & C# route through. ~~*Today both do first-tag-wins-by-loop-order — a bug (§12 [7]).*~~ Fixed in C#;
   the Python 2D build still does first-tag-wins and is out of scope (§7).
4. **Co-anchored decorators** are additive; enforce Σα≤1 + z-order, or one decorator per anchor.
5. **Dual-archetype tags** (`chaos` = pressure *and* volatile) need a rule keyed on the *other* tags present.

---

## 10. Coverage audit — does the procedure meet the need? (honest)

Cataloged **63 wanted effects across 6 surfaces**, each with *why / what-it-represents*, then traced through the two
modes with a strict verdict. Headline: **~28 reachable (24 MET + 4 with one new primitive), 20 PARTIAL, 15 GAP.**

| Surface | MET | PARTIAL | GAP | Honest read |
|---|:--:|:--:|:--:|---|
| **Crafting minigame** | 8 | 1 | 1 | **The 2D grammar is real and largely shipped** (just not formalized). This is the proof the theory works. |
| **Ambient & world** | 8 | 0 | 1 | **Split:** 7/10 already ship via purpose-built *non-modular* Godot code (particles, shaders, water). The modes are a **lens here, not a dependency** — forcing them would *regress* these. |
| **Status & auras** | 6 | 6 | 2 | **Moved (2026-09-18).** ~~*no enemy-aura render path exists at all*~~ — `StatusAura` renders statuses as pooled, shape-built, cross-faded ground rings on the **3D** path (a child of the entity, so occlusion and perspective come free), decorated from the row's `sibling` word and driven by live stacks/remaining rather than a boolean. Still GAP: silhouette-CONFORMING encasement (freeze, shield), which needs OVER bound to a body, and OVER has no body to bind to. |
| **Combat skill VFX** | 0 | 8 | 2 | **Moved (2026-09-18).** ~~PARTIAL until `void→AnchorField` + binders land~~ — they landed and they are on the shipped path: every skill assembles through `SkillGrammar` → `Assembler` → `SkillCast`, with AT-point and ALONG-path binds, deform, echo, recursion to depth 3 and a derived field. Radial patterning (the firework) is reachable now via echo+offset. Still GAP: surface-auras (no OVER caller). The 0/8/2 split itself is **stale, not corrected** — the 63 needs were not re-traced one by one this pass, so read the prose, not the numbers. |
| **Item sprites & icons** | 1 | 3 | 2 | Tier frame MET; element wash/core need SurfaceAnchor; family-silhouette + per-material identity are GAP (shape channel + theme-collapse). |
| **3D entity bodies** | ~~0~~ | ~~2~~ | ~~8~~ | ~~**GAP on the core 3D promise.** Spline scaffold + accretion + merge are ~0% built; every enemy is a **sprite-textured** `BillboardCube` (the current recognizability source — F2).~~ **Moved (2026-09-30): built.** The 16 shipped species have skinned, socketed 3D bodies, and unseen species derive one (see `docs/CREATURE_BODIES_BUILD_SPEC.md`). Sprite stays the default arm until the owner's blind naming. The 0/2/8 split is struck, not re-traced. Still GAP: silhouette-conforming encasement, because no body publishes a surface (§12 [2], spec D31). The 2D decorators also need a full 3D **port**, not reuse. |

**What this says plainly:** the theory is *earned* on the 2D crafting surface, *nearly earned* on combat VFX (blocked on
one keystone primitive), and *entirely aspirational* on 3D bodies (the biggest, highest-value build). The ambient layer
is best left alone.

**Re-read (2026-09-18):** the middle clause has moved and the outer two have not. Combat VFX is now *earned* — the
keystone landed and all 41 skills run through it. ~~3D bodies are exactly as aspirational as they were: no scaffold, no
accretion, no idle, walk or hurt motion; an enemy is still a sprite on billboard quads, improved this pass only in
that the quads are alpha-masked into a figure and the body box shrank to a core, so the silhouette is no longer a
square poster.~~ *(2026-09-30: no longer true. The 3D bodies are built, with idle, walk, hit, status, death and attack
motion; see the 3D-body row above and §4.2.)* And one row that the original audit did not have a column for has appeared underneath all of it: a
**screen-space** family — shake, damage direction, low-health wash — which is not PARTIAL or GAP but *absent*, with
no entry in this table at all. A table that cannot express "we never listed this" is its own small version of the
failure §18 is about.

---

## 11. Principles — carried, new, dropped

**Carried (verified true):** tag-set-is-a-sentence (5 roles); extend-don't-fork the dictionary *(caveat: false across
the 2D/3D color boundary until unified)*; archetype→axis-defaults; ~40 primitives + grammar beats per-visual authoring
*(only pays if invisibility is enforced)*.

**New:** modularity is a backend invariant with a reviewer checklist; anchors are fields (points/paths/surfaces); two
scaffolds share one AnchorField grammar (prerequisites paid once); per-piece modulation = the same axes re-bound (Tier
climb = pure modulation); invisibility is an enforced gate (M1–M4); prove one bind end-to-end before authoring the
alphabet; motion-direction is a second channel beyond hue.

**Re-opened by the 2026-09-18 audit:** ~~"field auras are reachable in 2D today"~~ was struck for the right reason and
with the wrong prediction. Auras arrived — but on the **3D** path, as F5/R3 said they had to, not in 2D and not through
a global overlay service. The falsification stands; the remedy it implied (backlog [4]) does not. Two more principles
moved from "new" to "verified true": *anchors are fields* and *per-piece modulation = the same axes re-bound* are both
now running on the shipped skill path. One moved the other way: *invisibility is an enforced gate* is still a
**reviewer checklist and nothing else** — four of this pass's findings were invisibility failures that shipped, so the
gate is aspirational wherever it is not a test.

**Dropped / falsified by the audit:** ~~"field auras are reachable in 2D today"~~ (no aura render path exists);
~~"decorators reuse 2D StateVisual/CraftFx verbatim on 3D bodies"~~ (needs a 3D port; only SkillVfx is 3D);
~~"OVER-surface is a re-expose"~~ (it's genuinely new code); ~~"the modules are needed for ambient/world"~~ (7/10 ship
non-modular and would regress).

---

## 12. Build spine — the gap backlog, ordered by leverage

Nothing downstream works until these exist. **Order matters (dependency + leverage):**

0. **`VfxBudget` global arbiter** *(F1 — prerequisite to everything measurable)* — **✅ first slice shipped
   (2026-09-04):** `scripts/VfxBudget.cs` autoload owning `LiveInstances`/`SpawnedThisFrame`, priority tiers
   (`PlayerTell/EnemyTell/BodyDetail/Ambient`), `TryReserve(cost, priority)` + `Release` (wired to `TreeExiting` so it
   can't leak), a bounded per-frame spill queue (`RequestSpawn`), and a `[vfx]` diagnostic line (`VFX_VERBOSE=1`).
   Degrades permissive if the autoload is absent (headless tests unaffected). **Wired:** the 3D combat hot paths —
   `SkillVfx.Circle/Beam/Wedge/Burst` (EnemyTell) + `FxManager.FloatText` (PlayerTell). **✅ [0] complete (2026-09-04):**
   added **per-scope sub-budgets** (Combat/Crafting/Screen, so the modal minigame overlay can't starve combat — the D2
   split), the **per-cast multiplicative decoration allocator** (`AllocateAcrossAnchors`), and a live debug readout via
   `Snapshot()`/`ScopeSnapshot()` (surfaced in the VFX Lab HUD, §15). `scope` defaults to Combat so the wired spawners
   needed no change. Build: 0 errors, warning-clean. **Deferred (not blocking):** `MultiMesh` pooling of the hot
   families (prototype the pattern in the Lab first), and wiring the 2D `CraftFx`/minigame spawners under the Crafting
   scope. *(R1 parked the accretion body mode, so the GolemProbe is deferred too — not a near-term blocker.)*
   **Re-verified 2026-09-18: the mark holds, the paragraph under it had gone stale, and the arbiter's own
   measurements had two defects of exactly the kind it exists to expose.** The Crafting scope is no longer deferred:
   `CraftFx` reserves against it, and it is the first caller the never-used `RequestSpawn` spill queue ever had. The
   ceilings are no longer literals — they load from `Definitions.JSON/vfx-limits.json` and fall back to the shipped
   numbers with one warning, which is the project's own standard and which this arbiter had been violating since it
   shipped. The two measurement defects: the never-refused `Critical` class (added for §17's telegraphs) was excluded
   from `LiveInstances` as well as from the ceilings, which are different questions — a class invisible to the leak
   check is a class whose leaks are never found — and the `[vfx]` refusal counter could not tell
   a new saturation from the same caller retrying next frame, so one refused effect and sixty of them printed the same
   shape of number. First-refusals and in-run retries are counted separately now. The wiring is also wider than the
   list above: `SkillCast` and `SkillDelivery` (PlayerTell), `ImpactBurst`, `StatusAura` and `StatusDecor` (BodyDetail),
   `SweptAttack` (Critical for an enemy tell, Ambient for its motes). Still deferred: `MultiMesh` pooling as a general
   pattern, though `StatusDecor` batches its glyphs that way and is the working example to copy.
*Completion marks re-verified against source on 2026-09-18. Several items were further along than this list said, and
one was marked done with half of it uncalled — so the marks below distinguish ✅ built-and-called, ◐ half, and ✖ not
started, and say which half is missing.*

1. **`AnchorField` + the three binders** (`BindAt/BindAlong/BindOver`). THE keystone — unblocks every AT-point/ALONG-path
   effect across combat + items and formalizes crafting. Low-risk re-expose. ~~**Prove on ONE bind (sparkler AT firework
   TIP) end-to-end before authoring the alphabet.**~~
   **✅ AT and ALONG are shipped and on the game path; ◐ OVER is shipped and uncalled.** Not built as three binder
   functions over the dumb primitives: as one `Targets()` switch in the Assembler over a field **derived** from the
   scaffold, which is §16.1's model rather than §3's. The proof was not one bind — it was all 41 skills at once. And
   ALONG only got the sampler §6 M3 always demanded **in this pass**: binds sat at exactly `360/n` around every rim —
   the canonical "this was generated" tell, explicitly forbidden two sections earlier and shipped anyway — until a
   per-bind hash seeded from the skill id was added.
2. **OVER-surface primitive** (`SurfaceAnchor`: Contains-predicate + Poisson sampler). Genuinely new; the single
   dependency shared by 4 top combat tells (freeze/fortify/shield/vulnerable) + golem moss/undead rot + item wash/core.
   **◐ Half-shipped, and the easy half.** A **disc** anchor derived from any closed curve, sampled by golden-angle
   spiral — no `Contains` predicate, no Poisson, no arbitrary region. **No in-game caller.** The four combat tells it
   was ordered for are still GAP, and will stay GAP until something publishes a surface worth covering.
   **The body surface sampler is reserved, not built (2026-09-30).** The creature bodies now exist, so a surface
   worth covering exists.
   - The sampler that would publish it is reserved API only: spec §6.8 names `CreatureBody.Field()`, whose surface is
     256 rest samples skinned through the pose.
   - The body spec defers it (D31).
   - So OVER still has no body to bind to, and freeze/shield encasement and golem moss/undead rot stay GAP.
3. **spline-SKELETON scaffold** + SplineLibrary + accretion driver + invisible merge/seam-AO. Unblocks the *entire* 3D
   surface. **Prove on ONE golem; verify the merge kills the cube-pile tell before authoring a library.** ~~**✖ 0% built**
   — parked by R1, and correctly parked until the sprite floor is beaten.~~
   **✅ Built (2026-09-30), under other names.** See `docs/CREATURE_BODIES_BUILD_SPEC.md`.
   - **The scaffold is `BoneSpline`:** centripetal Catmull-Rom bones with sagittal or rotation-minimising frames.
   - **There is no `SplineLibrary`.** The skeletons are data: eight plans and the species rows.
   - **The accretion driver and the merge are one piece, `BodyMesher`.** It fuses every MASS part into one
     signed-distance field and meshes it with Surface Nets, so no merge seam exists to hide. DETAIL parts are separate
     meshes, filleted and interior-culled.
   - **Seam AO is the union-field AO** (spec §3.7): it samples `min(F_mass, F_detail)` along the normal.
   - **The proof ran on one golem first, as asked.** The GolemProbe (spec §11) measured the golem at 0.099
     straight-edge against 0.205 for its own box control, so the cube-pile tell is gone.
4. **Global effect-overlay service** *(D2)* — one reusable 2D billboard/CanvasItem layer that any decorator/effect binds
   through, driving **enemy auras + minigame effects + screen-space effects** alike (reads `visual_effects`/frame).
   Gates all 14 status tells *and* unifies the minigame + on-screen effect surfaces; cheaper than [3]. Architected as a
   global service now; a 3D decorator layer for true silhouette-conforming encasement comes later (needs [3]+[9]).
   **✖ Superseded by R3/F5; read it as three items now.** Enemy auras shipped on the **3D** path (`StatusAura`, a child
   of the entity) exactly as the coordinate-regime finding said they must. The minigame surface got its own budget
   scope (`VfxBudget.Scope.Crafting`, wired through `CraftFx`) and keeps its own palette (§7). The **screen-space family
   does not exist at all** — no camera shake, no damage-direction indicator, no low-health wash; `Scope.Screen` has
   ceilings, a diagnostic line and zero callers. That third piece is all that is left of [4].
5. **Per-anchor Σα≤1 alpha budget + z-order** (kills popcorn/white-blowout). **✖ Not started.** Nothing in the tree
   accounts alpha; `VfxBudget` counts instances, which F1 correctly said is a different question — and the converse is
   equally true, so neither covers the other. Co-anchored additive decorators saturate today. Nobody has been bitten
   yet only because ALONG binds are spaced and AT binds are rarely doubled, which is luck, not a guarantee.
6. **Color-source unification** — seed `SkillVfx` from JSON, delete the literal; add missing palette hues. **✅ Done,
   and the target file changed.** The single source is `Definitions.JSON/visual-rows.json`, not `visual-config.JSON`;
   the literal is deleted; lookups are case-insensitive and alias-resolved; the missing hues are rows. NF4's ordering
   warning was honoured — the rows were authored complete *before* anything was pointed at them, so nothing regressed
   to white. Deliberately out of scope: the 2D Workshop palette (§7) and the Python 2D build.
7. **`winning_hue(tags)` / element-argmax** (~~both languages~~; both do first-tag-wins today). **✅ Done in C#**, and it
   took two attempts: the first scored rank × position, which let a rank-0.5 rider at index 0 beat a rank-1.0 body at
   index 3 and reintroduced the exact bug it was written to kill. Rank is lexicographically dominant now. Python 2D is
   untouched and still first-tag-wins.
8. **Sequencer / phase scheduler — FULL, now** *(D3)*: telegraph/contact/impact/decay + REPEAT + cross-fade + live-state
   binding. Unblocks recurrent tip-bursts, persistent hold-and-expire auras, and honest telegraphs from the start.
   **✅ Built, in `Game1.Core`** — engine-free, hand-stepped, testable. Phases, `Repeat`, `WhileHeld` + `Release`,
   cross-fade bounded by both neighbours, a hard TTL (the F1/D3 leak guard), and `CrossedThisStep` so a
   gameplay-bearing callback reads a boundary crossing instead of a weight threshold that a long frame steps over.
   Live-state binding arrived as F4 demanded but **not** by the refactor R4 authorised: `VisualEffects` stays a boolean
   set and `StatusVisualSnapshot` *derives* stacks / remaining / expiry from effects that were already carrying them —
   no Core contract change, no golden re-pin. NF2 is answered by that, not by the refactor it framed. Consumers:
   `StatusAura`, `ImpactBurst`, `SkillCast`, `CombatWorld`. **What bit:** `WeightOf` is a blend factor and was being
   read as a clock, so the impact bloom ran backwards on every hit in the game — it snapped inward at contact, held as
   a small hoop through the brightest part of its life, and opened outward only while fading. `ProgressOf` was added in
   this pass and is what anything with a SIZE must read.
9. **3D port of the 2D decorator vocabulary** (Flame/Rot/Crystals/… are CanvasItem draws). **◐ Started from the other
   end.** Nothing was ported. `StatusDecor` builds a closed set of 18 glyphs in 3D from the rows' `sibling` word, with
   four placement families (rise / fall / cling / travel) that carry more of the meaning than the glyphs do. An unknown
   word draws **nothing at all** — deliberately: a generic dot is precisely how the next dead channel would stay dead.
10. **Anchor-name enum + bind lint.** **◐ Half.** Anchor names are strings and `*` matches any, so there is no enum and
    no build-time lint. The runtime half exists: an unmatched bind increments `Stats.Unbound` and warns with the bind
    index, mode, anchor and generator. The silence is gone; the guarantee is not.
11. **Dynamic/moving PathAnchor** *(LIVE-PATH, F4)*. **✖ Not built.** Orbiters re-evaluate a placed curve every frame,
    which is the same idea on a STATIC assembly; nothing re-samples a path on a moving entity. The nearest thing that
    shipped is the enemy telegraph re-seating to the live pose each windup frame — a hand-written special case of this
    item, not the item.
12. **Non-cube accretion primitives — UP FRONT** *(D1)*: box + faceted prism + curved carapace plate + organic
    ellipsoid/wedge + metaball/soft-hull (ooze). Now a *co-prerequisite* of [3], not downstream — beasts/oozes read
    authored on the first body pass. **Keep the set bounded (≤~6)**; new creatures come from permutation, not new solids.
    ~~*(Parked with [3] by R1.)*~~
    **✅ Built (2026-09-30)** as **5 part kinds** and **4 generators** (spec D3; `PartKind` and `BodyGenKind`, each
    pinned by a test).
    - The part kinds are `Loft`, `Blob`, `Slab`, `Facet` and `Membrane`. A loft is a profile sweep, a blob a
      superellipsoid, a slab a rounded tapered box, a facet a jittered prism, and a membrane a wing.
    - The generators are `Clump`, `Radial`, `Scatter` and `Tines`.
    - The set stayed bounded: 16 species and every derived body are permutations of these, plus a MASS-only subtract.
    - Gate 2 tested the "new creature = new data" invariant. Moving the wolf into the shipped data needed no body code.
13. **WorldEmberBeacon.** **✖ Not built.**
14. **Shape / silhouette channel.** **✅ Built for effects, ✖ absent for item icons.** Every row ships a `shape` word and
    a `motion` word and both are read now: shape through one `shapes` block in `visual-rows.json` parsed into
    `ShapeProfile` (facets / ripple / streaks / serration / ribs / front width), motion as a direction signature.
    Consumers of `ShapeFor`, counted rather than remembered: `SkillGrammar` (skill silhouettes), `ImpactBurst` (impact
    rims), `SweptAttack` (blade profiles), `StatusAura` (status rings), and `VfxDirector`, which re-derives facets and
    ripple when a declared element repaints an assembly. Not `SkillDelivery` — the flight path reads hue only, so a
    lobbed bolt and a rushing one still differ in motion and colour but never in outline. Motion is read by five
    files, `sibling` by exactly one (`StatusAura`, through `StatusDecor`). This entered the
    pass as **three private C# tables over the same words** — and they had drifted far enough that eight of the 26
    shipped words (`cracked`, `drag`, `drooped`, `droplet`, `missing`, `rounded`, `starburst`, `tendril`) appeared in
    **none** of them, so six statuses and the MISS row itself carried a loud hue and no silhouette: §7's
    hue-is-the-only-channel failure, reintroduced one layer below where §7 forbids it. Item icons are untouched, so
    §13's fork 1 remains open for exactly the surface it named.

---

## 13. Forks — resolved and still-open

**Resolved (§0):** ~~3D-body fidelity floor~~ → **D1** (non-cube up front); ~~aura render form~~ → **D2** (global 2D-billboard
service now); ~~Sequencer scope~~ → **D3** (full scheduler now). Ambient posture → **keep non-modular** (recommended,
accepted as default).

**Still open — need a designer call:**
1. **Shape / silhouette channel** — build it at all? It's the only escape from item "theme collapse" (`eternity_stone`
   == `genesis_lattice` today). High cost, uncertain payoff. *(Related: D1 gives 3D bodies a silhouette; this fork is
   specifically about 2D item icons + family-signature silhouettes.)* **Half-answered by events rather than by a
   decision (2026-09-18):** the channel was built for *effects* — shape words are data and four renderers read them
   (§12 [14]) — because a dead channel turned up during repair and closing it was cheaper than arguing about it. Item
   icons were never touched. So the cost side of this fork now has a real measurement (one JSON block, one parser, one
   accessor) and the fork itself is unchanged for the surface it was actually about.
2. **Per-item identity vs shared tags** — accept theme-collapse for cheap items, add per-item override hooks, or enrich
   the tag vocabulary so identity is tag-derivable? Bounds how far the grammar goes before hand-authoring returns.
3. **Budget ceiling (now the binding constraint — see §14)** — with D1+D2+D3, a fight = N accreted bodies + M global
   auras + skill VFX + a live minigame overlay, all drawing at once. *(The arbiter itself is no longer optional — it's
   backlog [0]; this fork is just the target numbers on min-spec hardware.)*

**New forks surfaced by the completed panel (§14):**
4. **Three-strategy body split (NF1)** — do we fund the **profile-swept-mesh** path for muscled quadrupeds/insects now,
   or do structured animals stay **sprite-billboarded** until later, with accretion shipping first only for blocky/
   mineral/undead? The doc no longer pretends one grammar covers them.
5. ~~**Live-state channel scope (NF2)**~~ — **resolved, and the fork was a false dilemma.** Refactoring `VisualEffects`
   from `ISet<string>` to a rich per-status state dict would indeed have touched the Core combat contract and its
   golden pins — so nothing was refactored. `StatusVisualSnapshot` **derives** stacks / remaining / expiry from the
   `StatusEffect` objects that were already carrying all three; the boolean set is untouched and every existing
   consumer is unaffected. Neither horn of the fork was taken. Worth remembering: the signal was not missing, only
   unexposed, and the fork assumed otherwise for months.
6. **Coordinate-regime ownership (NF3)** — enemy auras on the 3D path (recommended: shared vocabulary + N binders), or
   one CanvasItem service + a per-frame `WorldAnchorProjector` (`UnprojectPosition` + depth-cull + distance-scale per
   enemy per frame, itself budgeted)? This decides what "one binding target" (D2) actually means.
7. ~~**Palette-completion ordering (NF4)**~~ — **resolved for the 3D path, and the warning was correct.** The order was
   honoured: a complete row table (`visual-rows.json`) was authored first, *then* the `SkillVfx` literal was deleted and
   every Godot-side consumer repointed. Nothing regressed to white; an unknown tag resolves to a visible magenta MISS
   row rather than a plausible default. Untouched, and now a recorded boundary rather than a fork: the 2D Workshop's
   per-discipline palette (§7) and the Python 2D build.

---

## 14. Critique — completed panel verdict (all three critics returned holds=false)

The independent panel (recognizability / budget / unreachable-effect) ran with D1–D3 baked in; **every load-bearing
claim below is verified against source.** They converge on one structural failure: *the theory measured itself against
2D-transient, amorphous-prop evidence and imported those tolerances onto persistent 3D bodies and a global effect
budget where they do not hold.* Five findings must land in the theory before D4's "then code" gate opens.

**F1 — A global VFX budget arbiter is a PREREQUISITE (backlog [0]), not a fork.** Per-anchor Σα≤1 (M2) is a
*color/legibility* fix; it says nothing about draw calls, node count, or lifetime. The real failure is unbounded
per-frame instance creation: every `SkillVfx`/`FxManager`/`CraftFx` spawn is `new Material + new MeshInstance + new
Tween` with **no pool, no cap, no MultiMesh** (verified — the "~400 cap → MultiMesh fallback" is fiction, grep finds
zero cap code), multiplied by (N bodies × ~60 boxes) + (chain/radial × per-sample × per-Poisson-point) + (D3
REPEAT/hold auras that never self-free) + (D2 folding the live minigame overlay into the same budget). **Fix:** a
`VfxBudget` autoload owning `LiveInstances`/`SpawnedThisFrame`, priority tiers (`PLAYER_TELL > ENEMY_TELL > BODY_DETAIL
> AMBIENT`), a `TryReserve(cost, priority)` gate, a per-frame spill queue, a `[vfx]` diagnostic line (mirror
`[worldbuild]`), and **per-cast multiplicative** decoration bounds (a fixed cast allowance split proportionally across
all anchors), not per-anchor clamps. Pool the hot paths (one `MultiMeshInstance3D` per primitive family).

**F2 — Keep the sprite as the recognizability FLOOR; accretion is ADDITIVE.** Enemies today are **not** "one
BillboardCube" — `BillboardCube.Build` staples a hand-drawn `IconCache.Get(IconPath)` **texture** onto the billboard
quads (`BillboardCube.cs:41`). That sprite is *why* a player names "wolf" from any angle. D1 as specced deletes it for
an unproven procedural mesh → a **net recognizability regression risk.** **Fix:** first 3D-body pass = existing sprite
**+** accreted primitives as silhouette-breaking detail (spines/plates/mass); A/B test sprite-only vs sprite+accretion
vs accretion-only on real hardware before ever removing the sprite.

**F3 — "One grammar / ≤6 primitives / new-creature-=-permutation" is FALSE for structured bodies.** The one accretion
system actually shipping (`ResourceArt.cs`) reads for a *rock* only because any lumpy mass is a valid rock; a *tree*
reads only via **bespoke per-species authoring** (hand-tuned cone tiers). "Ring K boxes at bone thickness" makes a
segmented tube — fine for golem/snake, wrong for a wolf (needs muscle-taper + muzzle wedge). Oozes are a marching-cubes
iso-surface sharing **no code path** with `SurfaceTool` merge. **Fix:** stop claiming one alphabet; name **three**
independently-budgeted body strategies — (a) **merged-solid accretion** (proven, blocky/mineral/undead), (b)
**profile-swept mesh** (per-bone radius curve → muscled quadrupeds/insects), (c) **implicit-surface** (oozes). Make the
invariant *testable*: "a new creature adds ZERO new C# geometry functions — only new DATA (skeleton JSON + primitive
selection + modulation)." The moment you write a muscle-taper function, the invariant has failed.

**F4 — D3's "live-gameplay-state binding" has no input signal.** `VisualEffects` is a boolean `ISet<string>`
(`StatusEffects.cs:46`); `OnTick` deals damage but publishes no stacks / remaining-duration / per-tick pulse. So
per-tick telegraphs (shock jolt, burn-stack intensify), expiry cues (freeze crack, shield shatter), and moving-path
wakes (knockback trail, chain-to-a-fleeing-target) are all **unreachable — and none are "identity from tags."** **Fix:**
change the contract to `IReadOnlyDictionary<string, StatusVisualState{stacks, remaining01, justTicked}>`, publish a
lightweight event in `OnTick`; promote **dynamic/moving PathAnchor to a first-class `LIVE-PATH{provider: Func<t→(pos,
tangent)>, ttl}` anchor kind** resolved at bind time each frame (not publish-time). Without these, delete the
"live-state binding" claim.

**F5 — D2's "one binding target" is a coordinate-regime category error that REGRESSES depth/perspective.** Combat is 3D
(`FxManager : Node3D`, `Label3D` billboard, nameplate deliberately depth-tests so terrain occludes it —
`CombatWorld.cs:588-590`); minigames are 2D (`CanvasLayer`+`Control`); full-screen is NDC. Forcing enemy auras onto a
2D CanvasItem overlay means re-implementing `UnprojectPosition` + depth-cull + perspective-scale per enemy per frame —
and until then "freeze/shield ring+tint" renders as a flat ring floating over hills it should hide behind. **Fix:**
split D2 into a shared **DRAW-VOCABULARY** (one primitive set + one hue source) and per-surface **BINDERS**; keep enemy
auras on the 3D path (a billboarded `Sprite3D`/`MeshInstance3D` child of the enemy). "One alphabet" = shared
vocabulary, **not** one coordinate space.

### The first proof to run — `GolemProbe` (before backlog [1])
A merged-solid seam-invisibility + budget harness ~~forked from `ResourceArt.Rock`, using only in-repo tech
(`SurfaceTool` + `OrbitCamera`, no AnchorField, no binders): ring `BoxMesh` on a straight `Curve3D`, merge, apply M1
overlap-floor(18–25%) + rotation-jitter + **real** vertex-AO seam-darkening~~, orbit under 3 light angles **held static**
(the true scrutiny condition, not a 0.3s transient), and instrument a `[vfx]` draw-call counter. **Binary pass/fail: if
you can't kill the "cube-pile" read here, M1 is falsified and D1 falls back to F2 (sprite floor).** One probe settles
recognizability + invisibility + body-budget at once — which is why it beats the old "sparkler-AT-TIP" first bind (a
low-risk re-expose that de-risks nothing structural). *Note: the M1 "proof" the doc previously cited — StateVisual.Flame's
dark rim — is a category error: a 2D CanvasItem arc, not 3D mesh seam-AO, which exists nowhere in the repo.*

**Re-specified and run (2026-09-30).** The probe was re-specified as §11 of `docs/CREATURE_BODIES_BUILD_SPEC.md`.
- **What changed.** It runs the real pipeline: resolve, mesh, rig, pose, sockets, combat. It judges the golem against
  a **box-accretion control** built from the golem's own parts. That replaces `BoxMesh` rings on a `Curve3D`.
- **Its measured result is recorded there.** In short:
  - **Not a cube pile:** 0.099 against the box control's 0.205; the cube control read 0.697.
  - **Invisible seams:** passed after one AO data round.
  - **Deterministic and presentation-only:** both passed.
  - **Affordable:** 150 golems at A0 hold 60 fps.
  - **Feet stay planted:** failed on the body spec's own airborne-foot rule, and passed after a rule change the owner
    must accept (spec Appendix D, AD-26).
  - **Recognisable:** the owner's naming is still pending.
- **The bottom line below did not come true.** The 3D promise did not collapse to "sprite + silhouette-breaking
  detail". The sprite remains the default arm only until that naming.

### Decisions: validated vs stressed
| Decision | Verdict | Why |
|---|---|---|
| **D4** (critique→polish→code) | **VALIDATED & vindicated** | Every finding is a design-time fix, far cheaper now than post-implementation. Tighten: theory is **not** settled until F1–F5 land + GolemProbe passes. |
| **D1** (non-cube up front) | **STRESSED — hardest hit** | Right *ambition*; as specced deletes the sprite floor (F2), is really 3 geometry paradigms not 1 (F3), invariant falsified on creature #2. Salvageable via F2+F3. Validated part: `SurfaceTool` merged accretion works for amorphous/blocky forms. |
| **D2** (global 2D service) | **STRESSED — split required** | "One alphabet / one place to bind" *principle* holds; conflating shared vocabulary with shared *coordinate space* regresses occlusion/perspective (F5). A funnel with no arbiter is just a chokepoint emitting unbounded work (F1). |
| **D3** (full scheduler now) | **STRESSED — sequencing + leak class** | Scheduler is fine but has no live-state input (F4), *increases* peak concurrency (cross-fade = telegraph+impact both alive), and REPEAT/hold auras have no self-free → leak. Needs owner-lifetime + hard TTL. |

**Bottom line:** the grammar is real and *earned* on 2D transient effects + amorphous props (crafting 8/1, ResourceArt
rock); it is *aspirational, with a recognizability-regression downside,* on the structured 3D bodies that are its
headline. If the GolemProbe fails, the 3D promise collapses to **"sprite + silhouette-breaking detail"** — still a
strict upgrade over today, and the correct floor to build from.

---

## 15. VFX Lab — the prototyping harness (surfaces assembly + backend outside the game)

`scenes/VfxLab.tscn` + `scripts/tools/VfxLab.cs` — a standalone stage that makes the normally-invisible machinery
inspectable, per the designer's ask to "see the assembly and backend outside the game." **Run it:**
`python launch.py --scene VfxLab` from the repo root (or open `scenes/VfxLab.tscn` in the editor and press *Play
Scene*, F6). Drag-left orbits, wheel zooms.

It surfaces:
- **Generators** — pick Circle / Beam / Wedge / Burst (the real `SkillVfx` primitives) and *Fire*.
- **The anchor field** (backlog [1] prototype, `scripts/tools/AnchorField.cs`) drawn as gizmos: **points** (yellow),
  **path samples** (cyan dots along the route), **surface** (magenta disc) — the geometry a generator publishes,
  normally invisible, made visible on purpose.
- **Accretion** — decorators bound AT a point / ALONG a path / OVER a surface, with the **per-cast allocator** splitting
  the count across anchors (ALONG:AT = 3:1).
- **Modulation** — live size / count / speed / intensity / colour(element) sliders re-fire the assembly.
- **The assembled "sentence"** — e.g. `circle[size=1.6][colour=fire] · spark×6 @RIM(ALONG) · spark×2 @CENTER(AT)`.
- **The `VfxBudget` arbiter live** — a HUD of per-scope counters, and a *Stress ×60* button that visibly trips the
  per-frame cap so you can watch reservations refuse / spill.

### 15.1 The 3D ASSEMBLY panel (right side) — deform · echo · recurse
Added after the designer tested the transient effects and asked for recursion/echo, deformation, and "the 2D circle →
a 3D atom via rotations." Generators here are **true 3D scaffolds** (`scripts/tools/Scaffold.cs`) — sampled curves,
rendered as glow tubes (`TubeMesh.cs`, one merged mesh per echo copy) — evaluated from a **spec tree**
(`VisualSpec.cs`). Structures **persist** so you can orbit and inspect them; electrons orbit live.
- **Deform** (anchors follow, because the field is *derived* from the deformed geometry): Bow · Wave · Twist · Tilt.
- **Echo** (repeat under a transform): Copies · Axis · Step° · **Offset** (radial → petals) · **Stride** (rise → helix)
  · Scale step · Time step (stagger).
- **Bind / Recurse**: AT / ALONG / OVER an anchor, Count, **Child** (Point / Circle / Beam — a full sub-assembly),
  Child scale, **Recursion depth** (1–3), **Orbit** (live, ALONG), plus Nucleus (AT CENTER) and Cap (AT TIP).
- **Presets** that show what the operators unlock: **Atom** (ring → tilt 90° → echo about Y by 60° ×3 → three orbital
  rings + phase-staggered orbiting electrons + nucleus), **Flower** (offset echo → petals), **Helix** (offset + stride
  + rotation → a true spiral), **Bowed beam** (sparks follow the bend, cap at the TIP), **Fractal** (rings on a ring,
  each with its own sparks — depth 2).
- The **tree sentence** readout (e.g. `circle[size=1.6, arcane] ▸ tilt(90°) ▸ echo(×3, Y 60°, Δt 0.33)` with indented
  `· ALONG RIM ×2 orbit@0.35 →` children) and a **stats** line (curves / points / orbiters / *TRUNCATED* when the caps
  bite — the caps are what keep echo × recursion from blowing the budget).

This is where new visual tech (anchor fields, the operator layer, pooling, the eventual 3D bodies) gets prototyped and
proven *before* it touches gameplay — exactly the "prove on a probe first" discipline the critique demanded.

---

## 16. The operator layer — Deform · Echo · Recurse (the patterning engine)

*Added 2026-09-05 after the designer asked for recursion/echo "for more patterning," deformation ("the beam might
need to be curved"), and "the 2D circle → a 3D atom via rotations." Designed by a 3-lens panel + 2 adversarial
critics + synthesis (both critics returned holds=false on the first draft; the corrections below are theirs). A first
implementation ships in the Lab (§15.1); the full spec is the target model.*

### 16.1 The carrier: an Assembly, with the field DERIVED
The thing operators act on is not "a scaffold + a field." It is an **Assembly** — an ordered list of labelled scaffold
**Instances** (curves + points + a placement Frame + a Forward axis + a Label `{echo-index-vector, phase, depth,
path}`) — and the **AnchorField is a derived value**, computed by one functor `Derive(Assembly) → Field` and never
stored, carried, or transformed on its own. **Derive last, never transform a field:** anchors follow a bend for free
because nobody keeps them in sync — they are simply computed after every deform, echo and placement.

### 16.2 The three operators
- **DEFORM** = *Affine* ∪ *Warp*, both Instance → Instance.
  *Affine* (tilt/rotate, uniform scale, move) write **only the Frame** — everything moves rigidly. Non-uniform scale is
  refused (breaks the laws below). *Warps* write **only curve samples**, with the direction in the instance basis and
  the amplitude **relative to the curve's chord** by default (`bow(0.4)` = 40% of chord; suffix `u` = absolute):
  `Bow: P += d·a·chord·sin(πt)` · `Wave: P += d·a·chord·sin(2πft+φ)·sin(πt)` (the envelope makes endpoints fixed for
  *any* f; closed rings use integer f so the seam is continuous) · `Twist` (about the curve's own chord; identity on a
  straight beam, a saddle on a ring) · `Roll` (frame-only twist) · `Ramp` · `Seam(φ)` (where a ring's t=0 sits — a
  bowed ring is a one-sided hump and the designer must choose the side). **Invariant, by construction:** every warp
  fixes the endpoints of open curves, so ORIGIN/TIP anchors of a bowed beam are exactly where the beam ends.
- **ECHO** = Instance → k Instances, a pure **fan-out**: copy i = `Rotate(axis, i·step) · (P·scale^i + offset) +
  i·stride`, with per-copy alpha step, a **time shift τ·i**, an explicit **pivot** (assembly origin by default, or the
  instance), and `link=cyclic|open` (which publishes LINK chord paths between copies for webs/cages). Index vectors
  **concatenate** and phases **add** under echo-of-echo; nothing is flattened. **Rotation alone lifts 2D into 3D** (a
  ring stood up and echoed about Y = an atom/cage); **offset** makes radial patterns (petals); **stride** makes stacks
  and helices; **τ** makes afterimages on a moving scaffold or staggered birth on a static one — the same op.
- **RECURSE** = a bind's decorator is a whole sub-assembly (`@name` / `@self`), instantiated at each target with
  `FrameAt` (AT: origin at the point, Forward ∥ its normal; ALONG: origin on the path, Forward ∥ tangent; OVER:
  Poisson/sunflower sample, Forward ∥ surface normal). **Binds resolve names only in their own node's field** —
  children are invisible upward and sideways. **Orbit is not a second time mechanism:** it is `FrameAt` re-evaluated
  each frame — i.e. the LIVE-PATH anchor kind from F4 (§3).

### 16.3 Canonical order and the two laws that make it predictable
The ops list is a **pipeline evaluated strictly left-to-right; the postfix order in the sentence IS the execution
order; there is no precedence flag.** For an *unordered* tag set the resolver emits the default:
`Gen ▷ Affine* ▷ Warp* ▷ Echo* ▷ Warp($i-dependent)* ▷ ~~assembly-scoped deform* ▷ Derive ▷ Bind*`.
Writing a different order *is* the opt-in reorder. Order **never matters** between curve-relative warps and affine/
echo — law **L2** (`Derive` commutes with affine maps) and **L3** (`W(M·S) = M·W(S)` for relative-amplitude warps) —
so `beam ~bow(0.3) ×4@Y(90, s=0.7)` ≡ `beam ×4@Y(90, s=0.7) ~bow(0.3)` even with a scale step. Order **always
matters** in exactly three cases, all explicit: a parameter references `$i`, an amplitude is absolute (`u`), or a
direction is in assembly/world space. **Local geometry, world placement:** samples live in instance space, warps write
only samples, affine/echo write only frames — the two cannot interact.

### 16.4 Budget posture: price the prototype, multiply by symmetry
An assembly's cost is a **pure function of the spec tree** (post-merge targets × echo counts × pieces), computed
*before* any allocation and shown beside the sentence; the arbiter is asked **once, whole-or-nothing**. Named caps
(first guesses, to be calibrated then promoted to `vfx-limits.json`): depth 3 · echo ≤8/node, product ≤24/path ·
meshes ≤12/assembly · pooled points ≤96 · animated samples per scope 512/256/0 · live orbiters 48/assembly ·
cast allowance by priority 128/96/64/32 pieces with depth share ρ=0.5 · `MinLegibleScale` 0.06 m · hard TTL 60 s on
anything held/orbiting. **Degradation is symmetric or not at all** — one strict ladder: thin ALONG decoration (÷2) →
shrink echoes **only to divisors** with the envelope preserved → collapse recursion to dots → freeze animation → drop
tessellation; **the root scaffold always draws.** A half-atom is a new way to fail the invisibility gate and is
impossible by construction.

### 16.5 Notation (the tree sentence, as the Lab prints it)
```
Clause := Gen Mod* Op*            Gen := circle|arc|beam|point|chain|group|@name|@self
Op     := ~warp(args)  |  ~~warp(args)  |  ×k@Axis(step°|even [,offset=(x,y,z)] [,stride=…] [,s=] [,α=] [,τ=] [,pivot=] [,link=])
Bind   := (AT|ALONG|OVER) Selector [×n] [opts] : Node      (indented under its parent)
```
e.g. the atom: `circle[size=1.6, arcane] ~tilt(X,90) ×3@Y(60, τ=0.33)` ⏎ `  ALONG RIM ×2 orbit@0.35 : point` ⏎
`  AT CENTER : point[holy, size=0.45]`.

### 16.6 Principles this layer adds to the theory
1. **Derive last, never transform a field.** 2. **Symmetry is an operator, spacing is a sampler** — echo steps are
exact by intent (a jittered pentagram reads as broken); decorator spacing is golden-ratio + hash-jittered by intent
(regular sparks read as fake); orbiting sets are exact because they move in lockstep — and jitter seeds never include
the echo index, so copies stay symmetric. 3. **Local geometry, world placement.** 4. **Price the prototype, multiply
by symmetry.** 5. **The scaffold is the tell; degradation is symmetric or not at all.** 6. **Time is a shift, not a
tween** — every τ-dependent thing reads one assembly-local clock; envelopes belong to the Sequencer, not generators.

### 16.7 Shipped vs. spec (honest)
*Re-verified 2026-09-18. The headline correction is the section title's own framing: this layer is no longer "in the
Lab". It is the shipped skill path — `SkillGrammar` builds a `VisualSpec` for every skill and `SkillCast` renders the
assembly in the world. The Lab is now a second consumer, not the only one.*

**Shipped, and reaching the player:** the tree (`VisualSpec`), the gen→deform→echo→place→derive→bind evaluator,
Bow/Wave/Twist/Tilt, echo with offset/stride/scale/τ, recursion to depth 3, the derived field, orbiters, and
vertex-coloured merged tubes per echo copy.

**Shipped in this repair pass, each because the absence was a silent defect rather than a missing feature:**
a **root scale** threaded through the recursion (decorators did not scale with the effect — a child bound at
`Scale = 0.15` was 0.15 world units whether its parent ring spanned one tile or eight, so every large skill degraded
to a bare hoop wearing motes too small to see, and the ornament channel died exactly where the spectacle should peak);
**per-curve stroke** scaled sub-linearly by depth (one constant radius drew a depth-2 child ring as a blob and a
tile-wide root ring as a hairline); an **even-step echo mode** that derives the step from the copy count (a fixed step
plus an independent count puts plane-symmetric copies on top of each other, and additively-blended doubles read as
broken symmetry, not as symmetry); the **ALONG spacing jitter** from a per-bind seed derived from the skill id; the
**unbound-bind warning**; the `Deform.Wave` **resonance guard**; and the ring **saddle twist** (§6).
`SkillCast` also now **prices the assembly before reserving** — §16.4's "price the prototype, ask once, whole or
nothing". It used to reserve a flat 1 *before building*, so a cast of 120 curves and 300 points cost the budget exactly
what a single mote did: the ceiling metered nodes rather than work, and the one effect capable of exhausting a frame
was the one it could not see.

**Spec, not yet built:** the Instance/Frame/Label model with relative amplitudes and an explicit echo pivot; index
*vectors* (echo-of-echo); `Roll/Ramp/Seam`; rotation-minimising frames + arc-length parametrisation; selectors
(`RIM[1]`, `first/last/even`, `LINK`, `ROOT`); the **symmetric degradation ladder** — pricing landed, the ladder did
not, so an over-budget assembly still degrades by dropping the deepest sub-assembly wholesale rather than thinning
symmetrically; `$i/$phase/$h` expressions; the `~~` assembly-scoped deform; SHELL/AXIS/LINK/NODE derived anchors. Open
forks unchanged: a **Dome** warp for shields/bowls, a **Fan/Wedge** curve kind vs macro, a **Ribbon** kind so a
straight beam can visibly twist, and shader-side animated warps.

## 17. Attack == animation — the Sweep (SHIPPED, and WIRED INTO COMBAT)

*The designer's ask #3: "for projectiles, skills, combat, swings — I want the attack animation to be the exact same as
the attack. If I swing, the hitbox should be along the visual distance, not instant or delayed. Treat every attack like
a projectile."*

### 17.1 The contract
An attack is **not** an animation that plays while a hitbox exists. It is **one object** — a `SweepSpec` — whose
time-parameterised carrier is simultaneously what the kernel tests and what the renderer draws, from the same progress
`u` on the same fixed tick. Five rules follow, and they are the player-facing promise:

1. **Telegraph = footprint.** Windup draws the region the front *will* pass through, derived from the same spec. "What
   you see is where it will hit" is a property of the code, not a discipline.
2. **Only the front hurts.** The live hit region each tick is what the carrier passed through between `u_prev` and
   `u_now`. What the blade has already passed is inert; what it has not reached cannot hurt you.
3. **One contact per target per sweep**, ordered by **first contact** (parametric order), never by hurtbox
   registration order.
4. **A contact is a place and a time** — `ContactEvent` carries the hit point, the contact param `u`, the front
   tangent and the outward normal, so knockback direction, spark bias and impact anchoring all read from geometry.
5. **Time-to-contact is invariant.** Converting an instant hitbox to a sweep must not change *when* a target is hit;
   travel time comes **out of** the windup, never on top of it.

### 17.2 Carrier kinds (derived from the shape already on the attack — no new authoring)
`Arc` a blade sweeping an angle · `Disc` an expanding rim (the circle telegraph's expansion **is** the hit; inner
targets first) · `Line` a thrust/beam growing from the origin · `Point` a projectile (the per-tick capsule is what
makes fast bolts tunnel-proof) · `Rect` a charge volume. Channels are the second kind of attack: a sustained
**overlap** rather than a travelling front (see 17.4).

### 17.3 The split that makes it safe to make pretty
**HIT scaffold** = `SweepSpec` in `Game1.Core` — pure doubles, no engine types, no tessellation, no colour, no budget.
**RENDER scaffold** = derived one-way on the Godot side (`Footprint` / `Swept` / `Front`).
~~The deriver is `scripts/tools/SweepVisual.cs`.~~ **It is not, and never was in the shipped game (verified
2026-09-18).** The live renderer is `scripts/SweptAttack.cs`, which implements the same one-way derivation from the
same `SweepSpec`; `SweepVisual.cs` has **zero callers** — one comment in `SweptAttack` points at it and nothing
executes it. The structural claim below is true of the file that runs; the file this section named is a parallel
bridge nobody crossed, and it is the kind of thing that stays plausible for months precisely because it compiles.
`Game1.Core` has **no Godot reference**, so the dependency arrow physically cannot point back: the VFX budget may
thin, degrade or drop every decoration and **the attack still lands identically**. That is a structural guarantee, not
a promise. (Budget correspondingly gained a never-refused `Priority.Critical` so a telegraph can't be dropped under
load — the fairness hazard the whole feature exists to remove.)

### 17.4 Two corrections the adversarial pass forced — both real bugs, both fixed
The first implementation was wrong in two ways that testing-by-order would never have caught:

- **The padding bug.** Reusing the certified sector test on a thin sub-sector *looks* like sound reuse, but
  `ArcCircle` grows capsules around the sector's edge rays — so the region actually tested is the sector
  **Minkowski-summed with the target's radius**, and contact fired while the drawn blade was still `asin(r/d)` short.
  Measured: **8.4° of lead at 1.0 tiles, contact landing on tick 1** — the sweep degenerating back into the instant
  hitbox it exists to replace. Fixed by solving contact in **closed form** (`SweepContact`): the blade touches a
  circle at bearing β when its angle is α = asin(rr/d) away, so there is exactly one contact angle θ* = β − dir·α.
  No bisection, no padding, exact contact param. Re-measured: **0.0° of lead**.
- **The balance bug.** The re-split rule assumed a centred target sits at `u = 0.5`. It does not — the blade touches
  the near edge *before* the centre bearing, so the true value is ~0.1–0.25. Subtracting `active·0.5` would have made
  every weapon 60–100 ms faster than the certified baseline: a silent DPS break. `CentreParamFor(distance, radius)`
  now **derives** it from the same geometry.
- **Channels vs fronts.** Closed-form first-touch correctly makes a swing hit once — which silently killed re-ticking
  channels. A held beam is a *sustained overlap*, so re-hits ask "is the carrier on the target **now**?"
  (`SweepContact.Overlaps`). Conflating the two is how channels stop ticking.

### 17.5 The compiler — what makes it affordable

Authoring a sweep per weapon, per enemy attack and per skill is exactly the per-instance cost this whole programme
exists to avoid, and it would rot the first time content was added. `SweepCompiler` instead turns the footprint the
game **already ships** (shape + radius + arc + offset, straight out of the attack definition) into a carrier,
deterministically. Add a weapon, get a sweep. Nothing to author.

Three of the four shapes convert **exactly**, because the static footprint is already the sweep's final frame:
`circle → Disc` expanding from its own centre, `line → Line` growing from its own origin, `rect → Rect` as a pose.
Only `arc` genuinely changes shape, and deliberately: a static arc hovers as a detached sector `offsetForward` in
front of the attacker, while a swing pivots at the **body**. Keeping the detached apex would make the blade appear to
orbit a point in mid-air. So the pivot moves to the attacker, reach dead-ahead is preserved exactly, and the spread
becomes the angle that sector actually **subtends** from the body — which is *narrower* than its own apex angle (a 90°
sector 0.8 tiles ahead subtends about 59°). Copying `arcDegrees` across would have silently widened every swing.

### 17.6 Parity is measured, not asserted

A rendering change that quietly alters what every weapon hits is a balance change in disguise, invisible until someone
notices the game got harder. So `SweepParityTests` runs a grid of target positions through **both** paths and counts
the disagreement:

| footprint | agreement | lost by sweep | gained |
|---|---|---|---|
| `circle` (r2.0 / r1.2 offset 0.8) | **100.0%** | 0 | 0 |
| `line` (len 2.0, offset 0.5) | **100.0%** | 0 | 0 |
| `rect` (offset 0.6) | **100.0%** | 0 | 0 |
| `arc` (r1.5, 90°, offset 0.8) | 73.1% | **3 of 1768** | 646 |

The arc's aggregate is low *by construction* and the aggregate is not the point; the two properties that matter are
asserted separately. **Lost must be ~zero** — an attack that used to connect and now whiffs betrays muscle memory.
**Gained is allowed but bounded** — the swing really does pass through space beside the player that a detached sector
never covered, but left unbounded it is indistinguishable from a bug.

That measurement immediately found two, both live in `SweepContact`, both invisible to the existing order-based tests:

- **Arc reached behind the player.** A negative contact parameter was clamped to 0, meaning "already touching when the
  swing begins". But the parameter comes through a wrapping angle difference, so a target 150° round the player's back
  solved to a large negative value *exactly* like one a hair inside the start angle. Both were admitted, making the
  swept region a two-thirds **annulus** — 3.1x the certified area. Fixed by asking the real question (is the blade
  touching at `u=0`?) on the blade's own segment.
- **Beams reached behind the caster.** The same bug in Cartesian form: the along-shaft projection is signed, so a
  target behind the caster gave a large negative contact distance that was clamped to 0. Four times the certified
  capsule's area, running backwards.

A third, quieter one: the compiled carrier inherited `SweepSpec`'s default 0.15 half-thickness, but the certified
footprints have none — they inflate by the *target's* radius and nothing else. That was a free 0.15 tiles of reach on
every attack in the game. Compiled carriers are now thickness-free; presentation draws its own width.

### 17.7 Status — wired

**Live in `CombatWorld` behind an F10 runtime toggle** (both paths are real code, so it is a genuine A/B, not a flag
over a deleted alternative):

- **Player melee** compiles at click, pays its travel time out of the windup, spawns on the active frame and draws
  itself from its own carrier. The old click-time arc is gone — it fired *before the windup elapsed*, so what the
  player saw was never the attack.
- **Enemy attacks** compile at commitment. The windup raises a **telegraph that is the carrier's own footprint**, and
  the strike sweeps the angle it committed to — so stepping around a swing now beats it. Reach is preserved to the
  tile (`AttackRadius + 0.6`, exactly what the instant check measured). This is the first real caller of the budget's
  never-refused `Critical` class, which is why that class exists.
- **Skill AoE** expands as a rim: near enemies are struck before far ones, and anything that leaves before the rim
  arrives is genuinely missed.
- **One applier.** Static and swept both land in `ApplyPlayerHit`, so they cannot drift into resolving the same blow
  differently.

**Verified in the engine, not only in tests.** `COMBAT_SELFTEST=1` runs the same swing through both paths at boot:
**swept 11.3 vs static 11.3, identical**, with zero carriers or renderers left behind. Timing measured end to end: a
swing lands at **200 ms**, exactly where the static path landed it.

**187/187 tests green** *(as of the sweep session; the Core suite has grown since and this document deliberately does
not restate a count it did not itself run)*. Re-reading the diff caught three more defects in this session's own work:
the renderer leaked its budget slot when freed mid-fade, a click during a windup discarded the armed carrier of the
swing already in flight (so mashing attack silently reverted to the old path), and a dead enemy's swing kept landing.

**Still open (re-verified 2026-09-18):** projectile (`Point`) carriers have no caller — no shipped skill spawns one
yet; `Rect` compiles but no content uses it — every shipped attack footprint in `AttackProfileGenerator` is `arc` or
`circle`, so the branch is reachable only from a test; and the enemy conversion is a real difficulty change in the
player's favour (an omnidirectional instant check became a directional sweep), which wants playtesting rather than
reasoning.

**And one more, which is the largest of them: the compiler's headline is unexercised.** "Add a weapon, get a sweep"
(§17.5) is not being tested by the game, because the player's swing footprint is `_unarmed` — a single
`AttackDefinition` fetched once at startup and passed to `SweepCompiler.FromAttack` on every click. Equipping a sword
changes the swing's **tags** (since the `mainHand` slot-key fix, they reach the hue, the blade profile, the damage
number and the damage resolution) but not one number of its **geometry**: same reach, same arc, same timing, bare
hands or greatsword. Nor is the weapon drawn at all — `ViewModelHands` is two boxes, an arm and a fist, and there is
no code path anywhere that renders an equipped item in the world. So the one claim in this section that content
authors would rely on is the one claim no shipped content exercises.


---

## 18. Audit-and-repair pass — 2026-09-18

*This section exists because the document had drifted from the code in BOTH directions, which is the worse of the two
failure modes: things it called unbuilt existed, and things it called shipped were half shipped. A design doc that
misreports the code is worse than no doc, because the next person plans against it and their plan is wrong in a way
nobody can see. Everything above has been reconciled against source; this records how, what the reconciliation found,
and — at greater length, because it is the part that ages worst — what it did not fix.*

### 18.1 Method

Thirteen sector agents read the code, one sector each, every claim grounded in a file and a line rather than in this
document. Each finding was then put through two adversarial verification lenses: the first tried to **reproduce the
evidence** (does the cited line actually say that; does the defect actually occur), and the second attacked the
**significance and the proposed remedy** (does a player ever see it; would the fix cause a worse problem). A finding
had to survive both. **68 did — 5 critical, 38 major.** The ones that did not survive are as instructive as the ones
that did: most died on the second lens, as accurate observations about code no player will ever be positioned to see.

### 18.2 The shape of the findings, which is the durable part

**Almost none were crashes.** Across sixty-eight surviving findings the count of "this throws" is close to zero. They
were **silent fallbacks and dead channels**: code that ran, returned a legal value, drew something plausible, and was
wrong.

Five, in five different layers, to make the pattern concrete:

- **A hue resolved and then discarded.** An enemy's strike ribbon resolved the element's row hue *on the very line
  that dropped it* and drew the tell's salmon instead — so a poison ooze's dissolve, a golem's arcane eruption and a
  drake's fire breath were colour-identical at the one moment that could have distinguished them
  (`CombatWorld.cs`, the pending-sweep spawn).
- **A ripple that evaluated to exactly zero.** A closed ring samples its rim wave at `t = i/n`, so the displacement is
  identically zero whenever `2f` is a multiple of `n` — and four shipped elements sat precisely on that resonance.
  They did not ripple faintly; they drew as plain regular polygons, and nothing reported it (§6).
- **A bind that matched nothing.** A decorator bound to an anchor no generator publishes simply was not there. No
  error, no missing-shape placeholder, no log line, and the caller discarded the stats (§3, §12 [10]).
- **A vocabulary parsed by the loader and read by no one.** Every row shipped a `sibling` word; the loader parsed it
  into a field; nothing in the game had ever read that field. The same had been true of `shape` and `motion`, until
  three private C# tables grew over those words and drifted out of agreement with them (§12 [14], [9]).
- **A metric that measured the wrong thing.** The distinct-assembly guard — the counter whose entire job is to catch
  another silent collapse — scored fields that do not change an assembly's drawn geometry, so it would have reported
  healthy variety straight through the collapse it exists to detect. A guard that over-reports is worse than no guard.

**This codebase's characteristic failure is a plausible default.** Every one of the above is a legal value standing in
for a missing one: an unarmed footprint where a weapon's should be, a boolean where a stack count should be, a generic
shape where a word's own geometry should be, the tell's red where the element's hue should be. The failure is
structural rather than incidental — it comes from a system built out of lookups with sensible fallbacks, which is the
right architecture and which therefore cannot report its own gaps. The lesson is not "choose defaults more carefully."
It is that **wherever a lookup can miss, the miss must be visible**: the magenta MISS row (§7), the unbound-bind
warning (§3), `StatusDecor` drawing *nothing at all* for a word it does not know rather than a generic dot
(§12 [9]). Those three are the pattern to copy, and at the time of writing there is no fourth.

A subsidiary lesson, from four of the five: **the data layer had been right for months while the code layer was
wrong.** The rows already carried shape, motion and sibling; the stacks and remaining-duration that the "live-state
channel" fork (NF2) spent months debating were already on the `StatusEffect` objects. Nothing needed inventing. It
needed reading.

### 18.3 What was repaired

Grouped by layer. Each is written up where it belongs, above; this is the index, not the account.

- **Data.** The shape vocabulary became data: a `shapes` block in `visual-rows.json` parsed into `ShapeProfile`,
  replacing three private C# tables which between them held no geometry at all for eight of the 26 shipped shape words
  (§12 [14]). The VFX ceilings became data too (`vfx-limits.json`) — the project's own standard, which this arbiter
  had been violating since it shipped (§12 [0]).
- **Geometry kernel.** `Deform.Wave`'s resonance guard and `Deform.Twist`'s saddle, both placed at the sink so no
  future row or JSON edit can re-arm them (§6).
- **Assembler.** A root scale threaded through the recursion so ornament scales with the effect; stroke width scaled
  by depth; an even-step echo mode; hash-jittered ALONG spacing from a per-skill seed; the unbound-bind counter and
  warning (§16.7, §12 [1]).
- **Sequencer.** `ProgressOf`, because `WeightOf` is a blend factor and was being read as a clock — the impact bloom
  ran backwards on every hit in the game (§12 [8]).
- **Grammar and its consumers.** `SkillCast` prices its reservation from the built assembly and shapes its envelope by
  archetype; `SkillGrammar` normalises the `_boost` tag family, gives three verbs an Arc generator and lets a
  descriptive tag override the domain palette; `StatusAura` keys rings by tag and draws decorators through the new
  `StatusDecor`, the `sibling` channel's first reader ever.
- **Combat presentation.** The strike takes its row hue while the tell stays red on purpose; the telegraph re-seats to
  the live pose each windup frame; the terminal tick of every sweep is drawn; the hit punch moved to the body rather
  than the nameplate and status rings; damage the player takes is coloured by the attacker's element; the self-test's
  status probe actually runs.
- **Budget.** `Critical` counted in `LiveInstances` so the leak check can see it; first-refusals split from
  per-frame retries in the diagnostic (§12 [0]).
- **Entity art.** A soft elliptical alpha mask on the figure, a body box shrunk to a core, a contact shadow, and
  depth-prepass transparency — an enemy is no longer an opaque square poster. This is presentation on the sprite
  floor (R1); it is not a step toward §4.2.

### 18.4 What was NOT repaired, and why

Deliberately longer than 18.3.

- **The 47-template library and the 408-need catalog in `docs/visual-catalog/` are opened by no code.** Verified:
  nothing in the repo — C#, Python, test or tool — reads `templates.json`, `catalog_raw.json` or `derived.json`. Only
  `render_catalog.py` touches them, and it renders them back into Markdown. The derivation model those files describe
  is *documentation of an intention*, and `SkillGrammar` hand-rolls a parallel derivation in C# that references none
  of it. Two derivation models now exist, one running and one written down, and they have never been compared. Not
  repaired because reconciling them is a design decision rather than a defect fix — and because the wrong way to close
  the gap would be to make the running one cite the written one for appearances.
- **There is no screen-space family at all.** No camera shake, no damage-direction indicator, no low-health wash.
  `VfxBudget.Scope.Screen` has ceilings in `vfx-limits.json`, a slot in the diagnostic line and **zero callers**. The
  minigames do shake their own 2D panels, which is a `Control` nudge sharing no code with any of this. That absence is
  the last surviving third of backlog [4] (§12), and it is the row §10's table has no column for.
- **The equipped weapon is never rendered, and the player's swing is compiled from the unarmed footprint.** Tags reach
  the swing; geometry does not. So `SweepCompiler`'s headline — "add a weapon, get a sweep" (§17.5) — is unexercised
  by any shipped content, which means it is also untested by play (§17.7).
- **`scripts/tools/SweepVisual.cs` still has zero callers.** It is a complete, plausible, compiling implementation of
  exactly the bridge §17.3 described, while `SweptAttack` is the file that actually runs. Left in place rather than
  deleted, because deleting a file this pass does not own is not this pass's call — but it is now labelled in §17.3,
  which is the minimum a dead file owes the next reader.
- **OVER-surface has no in-game consumer**, and will not until something publishes a surface worth covering — a body,
  a hull, an item silhouette. The sampler is finished, and the sampler was always the easy half (§3, §12 [2]).
- **The per-anchor Σα≤1 alpha ledger does not exist** (§12 [5]). Nothing in the tree accounts alpha at all.
  Co-anchored additive decorators will saturate; nobody has been bitten yet only because ALONG binds are spaced and AT
  binds are rarely doubled, which is luck rather than a guarantee.
- **The 2D crafting surface runs a parallel palette by deliberate decision, and that boundary is recorded nowhere in
  code.** `CraftStyle.All` keys on discipline rather than element for a defensible reason (§7) — but neither
  `CraftStyle.cs` nor `visual-rows.json` says so, so the next person to notice the divergence will read it as drift
  and "fix" it. Writing that comment is a two-line change in files this pass did not own.
- **Enemies still have no idle, walk or hurt motion.** They have a hit-flash tint and a hit punch; they do not
  breathe, step or flinch. §10's 3D-bodies row is exactly as aspirational as it was.
- **The invisibility gate (§6) is still a reviewer checklist and nothing else.** Four of this pass's findings were
  invisibility failures that had shipped. A gate that is not a test is a hope. *(A headless visual-assertion suite was
  being built alongside this pass under `tests/Game1.Visual.Tests/`; it is not part of this reconciliation and this
  document does not count it until it is in the solution and green.)*

### 18.5 The repair pass was audited too, and it had broken things

The finished repair was put through the same treatment it had just applied: six adversarial lenses over the working
diff -- did anything that worked stop working, did presentation leak into gameplay, are the new reservations balanced,
what happens at the boundaries, do the new comments tell the truth, and can any of the new tests actually fail. Every
non-minor finding was then independently reproduced before it counted. **Thirty findings survived, two of them
critical, and both criticals were defects this pass had introduced while fixing something else.** That is the honest
headline, and it is the reason this subsection exists rather than a clean summary:

- **The resonance guard traded an invisible failure for a confident one.** The first version noticed that a ring's
  ripple can evaluate to exactly zero and stepped the frequency by one to escape it. But a ring of *n* samples cannot
  distinguish *f* from *n-f*, so stepping `spike` (12 facets, frequency 12) to 11 delivered a frequency that aliases
  to **one lobe** -- the element authored as the spikiest in the game drawing the least spiky silhouette available.
  Nobody files a bug about a shape that looks deliberate. The guard now *folds* the authored frequency into the band
  the ring can resolve and clamps below Nyquist, so spike draws 5 lobes on 12 facets and radiant draws 11 on 24.
- **Metering a fixture as if it were a spike killed it.** Crafting-scope reservations were taken where the emitter was
  *constructed*. Every minigame overlay builds its ember layer once at bootstrap and keeps it forever, so the overlays
  reserved in construction order, the last one was refused by a ceiling the earlier ones held permanently, and the
  fishing minigame's embers were dead in every session with nothing logged. A budget is for things that come and go; a
  fixture created once and never freed is a constant, and metering it by arrival order just picks a loser. The
  reservation now spans the window the embers actually emit in.

Three more were repairs that changed things they claimed not to. Folding the swept-blade serration table into the
impact-rim table and reconciling them with one guessed multiplier changed ten of eighteen words and turned `crescent`
-- authored at exactly zero so the classic slash reads clean -- into a ragged edge; a single factor provably cannot
express "burst 0.08, blade 0.00", so the shapes block now carries a second authored `edgeSerration` column and the
claim of invariance is true. Moving the effect radius from the spec into the Assembler's root scale also made the root's
bow and ripple amplitudes radius-proportional, which nothing said; that behaviour is kept (a fraction means the same
thing at every size, which is what §16.2 specifies and what the authored numbers read as) and is now stated where the
change lives. And the carrier's element and the drawn assembly's element were resolved by two different functions, so
two shipped skills would have swept an orange ring through a shadow-coloured assembly -- the exact lie the field was
added to close, reintroduced one line below the fix.

**The generalisation, which is the only part worth carrying forward:** a repair pass is an unusually good way to
introduce this codebase's characteristic bug. Every one of the five above compiled, passed every test, and ran both
headless scenes without a single error, because a plausible default is invisible to all three. Nothing but a reader
looking for it found them.

### 18.6 What to distrust least, and most

**Least: §17 and §16.7's "shipped" list.** Both are measured rather than asserted — the sweep has a parity grid and an
in-engine self-test, and the operator layer's shipped half is the code path every skill in the game runs through.
§12's completion marks are next, because each one was re-checked against a *caller* rather than against a memory of
having built it; the ✅ / ◐ / ✖ distinction exists precisely because "built" and "called" turned out to be different
questions for three separate items.

**Most: the numbers.** §10's per-surface MET/PARTIAL/GAP counts were computed once, against a 63-effect catalog that
has not been re-traced since; two of its rows have moved and the prose says so, but the digits underneath them are
stale and were left stale rather than re-guessed. The same caution applies to every test count quoted above — they
record what was green on the day they were written, not today — and to §16.4's named caps, which are explicitly first
guesses that were never calibrated.

**The aspirational sections are trustworthy as aspiration, which is how they are labelled:** §4.2 (spline accretion),
§14's GolemProbe, §12 [3] and [12]. Nothing in them is built, R1 parked them deliberately, and nothing here changed
that.

**And keep reading the struck-through text.** Every ~~strikethrough~~ above is a claim this document once made and
something later falsified. They are not clutter and they are not deleted: the pattern in 18.2 is only visible because
the record of being wrong was kept, and a reader who skips them will re-derive the same plausible defaults from
scratch.

---

*Status: **v0.4 — reconciled against source, 2026-09-18.** Rulings R1-R4 locked (§0). What moved to v0.4 is the
DOCUMENT's claims, not the code: §12's completion marks, §16.7's shipped/spec split, two rows of §10's audit and
§17.7's open list were wrong in both directions and are corrected in place, the wrong versions struck through rather
than deleted. **Shipped and reaching the player:** the `VfxBudget` arbiter with data-driven ceilings (backlog [0]);
the operator layer (§16), which is no longer "in the Lab" but the path every skill assembles through; the
shape/silhouette channel for effects (§12 [14]); status auras on the 3D path (§12 [4], as F5/R3 required); and the
"attack == animation" sweep wired into player swings, enemy strikes and skill AoEs (§17.7). **Still aspirational and
labelled so:** every 3D body claim (§4.2, §12 [3]/[12]), OVER-surface's missing consumer (§12 [2]), the per-anchor
alpha ledger (§12 [5]), and the entire screen-space family (§12 [4]). §2-§9 remain the durable proposal; §10 the
honest audit, now with corrected prose over stale digits; §12 the build order; §13 the open forks; §18 the audit that
produced this version, the shape of what it found, the two critical defects the audit of the REPAIR found in the
repair itself (§18.5), and the list of what was deliberately left alone.*
