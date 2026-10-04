<!-- Master plan. Source of record: docs/visual-catalog/master_plan.json (final synthesis, 2026-09-13),
     with docs/visual-catalog/templates.json the earlier 47-template consolidation it supersedes.
     Companions: VISUAL_NEEDS_CATALOG.md (the needs), MODULAR_VISUAL_THEORY.md (the grammar, §16-§17). -->
# Visual Template Library & Master Plan

**The designer's ask.** *"Compile ALL visual needs … cast the net wide … capture all possible TYPES of visual needs"*, then *"how can they be DETERMINISTICALLY made — a large majority should be deterministically MODIFIED based on a CUSTOM TEMPLATE"*, then *"the attack animation should be the exact same as the attack"*.

This is the answer after two adversarial passes. **Both passes overturned my own headline numbers**, and the corrected versions are below rather than the flattering ones.

---

## 0. Two corrections that change the shape of the answer

### 0.1 The net was one-dimensional

All ten original domains were cut by **game subject** (enemies, NPCs, weapons, UI, items, crafting, status, skills, ambient, movement). None was cut by **presentation apparatus**. A net cast along one axis cannot catch a category orthogonal to it — so the catalog is re-indexed as a **matrix**:

```
subjectDomain (25)  ×  surface {world, body, hud, screen, camera, document, capture, tooling}
                    ×  crossCutting {accessibility, performance, lifecycle, failure, verification}
```

**Camera, document and capture were empty columns.** That is the point of the matrix: emptiness is *mechanically detectable*, where a missing subject is not. Fifteen domains were added (~95 needs): Camera · Accessibility · Lifecycle · Cartography · Document/list · Generative resilience · Verification · Foundry-debug · Enclosure · Verticality · Refusal & error · Onboarding · Progression surfaces · Weather dynamics · and a **RESERVED register** (mounts, multiplayer, spectator, photo mode, cutscene, shop, storage, captions) each with a written reason — so *"we decided no"* stays distinguishable from *"we forgot"*.

### 0.2 The determinism headline is retired

I previously reported **306 TEMPLATE_MODIFIED / 92 DETERMINISTIC_FROM_TAGS / 10 CUSTOM**. That measured **the author, not the need**, and does not survive audit:

- Identical dependencies scored `DETERMINISTIC` in one domain and `TEMPLATE_MODIFIED` in another.
- The `DET` share ranged **10%–39%** across domains that all decompose into the same rings, bursts, labels and auras.
- **62 of the 92** `DET` entries reference an authored table in their own rule text; **49** name an *unbuilt* system in their own `missingCapability`. "Deterministic given a table I have not written" is not deterministic.

Replaced by **cost labels**, which can be checked:

| Label | Test it must pass | Share |
|---|---|---:|
| **FORMULA** | names an expression AND a field path that exists in shipped content (`arcDeg ← AttackDefinition.HitboxDefinition.ArcDegrees`) | ~1.4% (5–7 needs) |
| **ROW** | zero authoring per instance; one row per **enum value** over a **closed** vocabulary (must name the enum and its cardinality) | the bulk |
| **AUTHORED** | anything that can name neither | the remainder |

> **The real claim, and it is a better one than the original:** ~**155 rows over closed vocabularies buy roughly 55% of the game's visuals at zero per-instance cost.** The rows are the product; the grammar is only the delivery mechanism.

---

## 1. The library — 72 templates, 20 families

Up from the 47 of the first consolidation: the new domains added templates, and enumerated preset lists were **split** — an enumerated preset list is the tell that several scaffolds are sharing one heading (splitting one seven-preset entry revealed three genuinely different scaffolds).


### World (10)

| id | base sentence | deterministic axes |
|---|---|---|
| **T38** | AirEmitter: group[PlayerBox] OVER BOX x amount(row, precip, altitude, night, intensity, shelteredFrac) : point[hue,glow,size,motion,stretch-along-v, shear=windVec] over rows rain/snow/mist/spray/motes/leaves/fireflies/pollen/spores/ash/dust/embers/bubbles ; PointPlume rising column with shear | theme row -> emitter kind; chunkType/danger/resource_pressure -> amount + tint; WeatherField precip/cloud/wind -> amount + shear; intensity -> COUNT/SPEED/glow; SHELTEREDFRAC (upward raycast or chunk roof flag) IS A REQUIRED INPUT — without it the spec guarantees indoor rain; Fade(target) 1.4s on ch |
| **T39** | AT APEX : flame billboard (3-frame flicker(clock+hash)) + OmniLight[hue, energy=e0+0.2*tier, pooled nearest-16, 1/f flicker 0.8..1.2] + PointPlume[embers] + AT ROOT : ground glow decal ; presets fire/lantern/brazier/campfire/crystal/door-spill/station | preset row -> size/scorch/energy; tier -> energy; theme -> hue; night01/dusk01 -> energy gate; proximity<6u -> x1.6; clock+Hash2D -> phase (zero timers); flicker is 1/f noise, not a square pulse, so it never enters the flash band. |
| **T40** | binding rule for static objects: theme row generator + decorators AT APEX / OVER TOP (fire->Plume+heat quad ; earth->Mist ; poison->rise+CoreGlow ; lightning->spark+beam ; arcane->orbit rings) ; amount = idle 0.3 \| in-use 1.0*(1+0.15 sin) ; activation bloom = T13a + punch ; device rows + progress r | stationType/discipline/device element -> theme row; tier -> INTENSITY/COUNT laws + T4 emission; in-use -> x1.6 + core glow; time_remaining -> ring SIZE; stunned/frozen -> overlay; result quality -> ring hue + legendary x2. |
| **T41** | decal[shape, size, hue=darken(GroundSample\|theme), a, ttl(material), yaw, noise-alpha fBm] AT point CONFORMING TO H(x,z), budgeted pool (cap, oldest fades) ; persistent forms: blob shadow, lobbed-body ground shadow, valley fog quad, ooze pools, road ruts | ground band -> hue/ttl row (snow 8s); bleed stacks -> splat rate ~ \|v\|*stacks; lightning -> scorch r1.2 60s; damageFrac -> crack COUNT; height -> shadow alpha; chunkType -> fog tint. Snow accumulation buries the pool and melt restores it (T65). |
| **T42** | beam[len,hue,width, orientation] @point (+~wave/~bow seed=hash) ; ALONG SPINE xk : point ; AT TIP : point/plume/foam ; rows: lightning, waterfall, beacon/pillar, slam/execute, summon column, loot beam, ridge streamer, aurora curtain, level-up column ; shaft form: wedge fan SURFACE additive ~tilt(tow | row -> length/width/lifetime; element/rarity/tier -> hue + SIZE laws; drop height -> len; wind -> len + tilt; sunElev window 15-40 x (1-cloud) -> shaft alpha; canopy density -> COUNT; thunder wait = dist/340. |
| **T43** | a named row written into the WorldAtmosphere compositor (ORDER: base keys x zone x weather x state): keys[night,dawn,day,dusk] lerp(Fraction) + moon + stars + golden-hour windows ; storm ; zone(category, DangerLevel) ; cave lerp ; submerged ; cross-fade 2s on CHUNK_ENTERED | worldTime (SAVED, not wall clock) -> key lerp; WeatherField precip/cloud -> storm smoothstep; ChunkTemplate.Category + DangerLevel -> zone row; chunkType -> ZoneSignature; depthK -> submerged; cameraAlt -> fog. SINGLE OWNER of Environment — DayNightCycle writing Environment directly is deleted. |
| **T44** | four shaders on global uniforms (wind_dir, wind_strength, gust, world_clock, player_pos, snow_amount, cloud_shadow, cloud, caustic): WindShader (+ away(player) push) · WaterShader (palette, flow, foam, rain_ripple, glints) · TerrainShader (closed-form snow, cloud shadow, crack term, caustic) · SkyDo | WeatherField -> wind/gust/precip/cloud; storm -> strength x2 + hf; altitude -> snow line; chunkType -> water palette + crack mask; time -> sun/moon/stars; forge tier -> shimmer. Every uniform is closed-form in worldTime — no per-frame integrals, so save/load and the trainer agree. |
| **T47** | clock-driven fauna rows keyed on tags: bird(colour row, flapRate, orbit r) · crow (danger>=4) · butterfly/dragonfly (gate wetland) · bat (AT GrottoMouth x6 ALONG Helix, dusk) · deer (T45 composer + Sequencer idle->flee) · startle: birds within 8u of an attack jump +6u then re-orbit | biome/chunk tags -> species rows; danger -> swap songbirds->crows + amount x(1-0.12*danger); resource_pressure -> amount; time -> gate; attack event -> startle; hash -> phase. |
| **T64** | NEW. edge[polyline sampled from H(x,z) where \|grad\|>k or dh>fallThreshold] ~ground() a=0.25 + ALONG EDGE x n : chevron[down] ; drop preview: T42 dashed column from foot to landing + T18 predicted-damage label ; step-up: T11 rim at the reachable lip ; height-gate band: T12 disc at \|dy\|<=CombatHei | local relief sampler -> edge extraction; fall damage threshold -> chevron colour ramp; step height vs climb limit -> reachable/blocked row; CombatHeightGate (2.0, now sweep DATA) -> band radius; gap distance vs jump reach -> chevron count. Closes the catalog's own 'fall-through rescue' known failure |
| **T65** | NEW. weather transition = Sequencer cross-fade over T38/T43/T44 targets (1.4-8s by row) + state marks: wetness uniform ramp (surface spec + puddle decals into the T41 pool), drying ramp, snow_amount accumulate/melt burying and revealing decals, storm build/break | WeatherField cellId crossing -> transition row {duration, order}; precip integral -> wetness (closed form in worldTime); temperature -> melt sign; coupling rows: rain -> torch/campfire/forge amount x(1-precip) + steam sibling; wind -> trail shear + projectile trail bend; shelteredFrac gates all of i |

### Signal (7)

| id | base sentence | deterministic axes |
|---|---|---|
| **T18** | text[value,colour,size,rim,outline,prefix,glyph@TIP] AT anchor(+1.9) ~move(dir, 1.3u, 1.2s cubic-out) ~fade(quad-in) ; slot = golden(hitIndex)+Hash01 within 250ms ; aggregate window (DoT 0.5s, regen 1.0s) ; crit: back-out bounce x1.8 + '!' | element -> hue + glyph row (R16 second channel); kind row (crit\|tick\|execute\|heal\|absorbed\|miss\|block\|dodge\|immune\|resist\|xp\|kill\|prompt) -> scale/motion/colour/text; tier -> 1+0.05*(tier-1); stacks -> 'xs' suffix; binder {world billboard, screen, prompt}. Anchors at ContactEvent.hitPoin |
| **T19** | AT APEX\|CORNER[i]\|SIDE\|nameplate.RIM[right,i]\|MAP(pos) : glyph\|chip\|pip\|pill\|bubble[row(enum),colour,badge] ~pop(0.15s) [hold \| REPEAT breathe 1.2s \| bob] | enum -> glyph+colour row (AI state, quest state, emote valence, service, kind); tier -> pip COUNT + TierMetal; stacks -> pips<=5 else numeral; rarity -> beacon hue; lootable -> pulse 1Hz (4Hz last 10% — capped by the flash governor to 3Hz). |
| **T20** | group[card\|line\|micro\|banner\|title-card] AT SCREEN.TR[queue, cap 8]\|TC\|Control.TOP SEQ enter(move -12/-24 + fade 120ms \| scale 0.6->1 back-out) hold(T) exit(fade 0.8s) ; rule[semantic colour 3px] + glyph ; ALONG RULE x1 : glint ; debounce | kind row (success\|fail\|info\|debug\|quest\|title\|skill\|zone\|POI\|WES\|chest\|save) -> colour+glyph+hold; tier/rarity -> border + glint gate; danger -> rule colour; cascade -> ' xn'. Also hosts the persistent objective tracker as a pinned card. |
| **T21** | billboard[name, a=fade(9..16u), depthTest] + UNDER : T22 bar[hp, ghost lag 0.25s, shield overlay, tier border] + AT RIM[left] : state dot + ALONG RIM[right] x<=4 : T19 chips + UNDER : affinity underline ; boss variant rebinds the same stack to SCREEN.TOP with ability pips at healthThresholds | hpFrac -> fill + colour ramp; tier -> border/glow/size laws; WindupProgress -> border lerp to red; AI state -> dot row; affinity -> step5 underline; distance -> alpha; boss+Chase -> screen rebind. Unbounded WES names go through the T59 elide contract. |
| **T28** | icon[itemId] (Sprite3D\|screen chip) + AT : point[rarityCol] ; xn@self(petal(Hash01(i)), tau=0.06*i) born AT project(source) ; PATH parabola(0.5s ease-in, SIZE->0) -> moving target ; arrive: ring[0.3] + text['+Qty Name'] ; idle beacon: bob + T11 rim pulse | rarity -> hue/glow/stars/beam len via the rarity ladder; qty -> text; crit/Fortune/LCK -> gold hue + '+1'; drop order i -> tau + stride; legendary -> T10 twinkle. |
| **T62** | NEW. refusal[cause] = RIM flash[red] + ~move(x +-3px, 0.2s) + T18 micro-label[causeRow.text] + causeRow.decorator AT the refusing anchor ; interrupted variant: the in-flight assembly DECAY-branches instead of cutting | cause enum (13 rows: no mana, cooldown, no target, out of range, wrong tool, tier too low, requirement unmet, inventory full, slot occupied, craft output blocked, station wrong tier, durability zero, insufficient materials) -> {text, glyph, decorator, anchor}. One row per cause; refusal was catalogu |
| **T66** | NEW. spotlight[mask = screen quad minus target rect/disc, dim 0.55] + T19 hint chip AT target + T20 micro card ; key-press highlight = Control RIM pulse on the bound key glyph ; fires once per firstTimeFlag | firstTime event enum (first craft, first invention, first death, first level, first WES arrival, first dodge) -> row {target anchor, text, chip glyph}; input device -> keyboard vs gamepad glyph swap (D12); dismissed flag persists in save. |

### Crafting (6)

| id | base sentence | deterministic axes |
|---|---|---|
| **T37a** | MARBLE: body radialGrad ~move jitter(TurbT) + AT CENTER core ~scale(HeatT) gate>0.05 + AT TOP steam gate Boiling + OVER SHELL specular + ALONG RIM halo ~scale(1+0.14*sin6t) gate Reacting + [Reson>0.7] x6 orbit gold | SPLIT FROM T37 (6 different live objects, not presets). Live scalars HeatT/TurbT/Boiling/Reson -> gates + T24 axes; dominant element -> hue; state rows are T15 signatures; gauges are T22 with target band + preview. |
| **T37b** | WORKPIECE: ingot[col=DeMuddy(family), brighten 0.3*purity] + ALONG SPINE x gateIdx : lines + AT CENTER glow ~scale(purity) + OVER SURFACE x missCount : slag flecks | SPLIT FROM T37. purity/impurity/missCount/gateIdx -> axes; material family -> hue row; grade -> flourish. |
| **T37c** | SIGIL: chain[nodes] ~~tilt(X, 90->0 by flip) a 0.35->1 + AT NODE[i] : state row + approach ring size=nodeR+R0*approach + special family halo/core/glyph ; fired -> T25 | SPLIT FROM T37. approach/flip -> axes; grade -> node state row; special family -> NodeColor/glyph row; node count from the placement grid. |
| **T37d** | RAIL: beam SPINE = scroll axis ; ALONG every beat : ghost lines ; AT HIT : beam+glow + REPEAT metronome ring synced to BEAT ; tokens AT beat with LIVE-PATH wake ; lane chips | SPLIT FROM T37. bps -> REPEAT period + ghost spacing; lane -> colour row; streak -> T24 COMBO_ESCALATION. NOTE: with no audio shipped, the ghost-beat grid and metronome ring carry the entire beat — they are PlayerTell, not decoration. |
| **T37e** | RIPPLE-GRID: group[cells] ; AT CELL[k] : ring tau=0.05*manhattan(k,origin) ; match pulse ; misfit border breathing ; lit glow | SPLIT FROM T37. tau as f(distance) is R11's $d law; board dims from the placement JSON; reserved-band legend rows with hover tooltips. |
| **T37f** | BUSY-VEIL: veil + T10 x5 wisps hold-until(condition) ; signature tags -> hue | SPLIT FROM T37. hold-until is a Sequencer condition, not a TTL — the 'while state holds' budget class (R13) exempts it from the 60s cap. |

### Ring (5)

| id | base sentence | deterministic axes |
|---|---|---|
| **T11** | circle[size=r (A GAMEPLAY RADIUS), hue] ~tilt(X,90) ~ground(H(x,z)) ~ramp(scale a->b, a->0, T) xk@tau ; converging variant ~scale(1.4->1.0 by phase) + pool + '!' ; water variant plane-snaps to WaterLevel | radius = FORMULA from the call/aoe/aggro/trigger/pick radius; element\|state\|band\|tier -> hue; k from the rarity ladder; dir=-1 for band-down; boss spawn -> width 3, x3 tau=0.33. GroundBinder conforms per vertex — rings never float on slopes. Gated by groundVisibility (see T51). |
| **T12** | circle[size=r, hue, a=0.08*remaining01] ~tilt(X,90) ~ground() hold=owner TTL ; OVER DISC x(6+r) : row.zone_decor REPEAT(tick) ; ALONG RIM[0->remaining01] : point (countdown) ; ~twist(120)+inward drift = vortex | status/element -> decor row + hue; duration/remaining01 -> alpha + rim length; pull_strength -> orbit/drift rate; tick_rate -> REPEAT; dps -> spawn rate; membership pulse on justTicked; expiry tell ALONG RIM x8. |
| **T13a** | circle[size,hue] ~tilt(X,90) @socket(FEET\|CENTER) xk@Y(step, stride=(0,dy,0), tau, s) — the STACKED-RING ECHO; sign(dy) selects rise\|collapse, k selects single\|twin\|bloom; collapse = reverse playback | SPLIT FROM T13's 7 'presets' — 4 of them were sign and count on ONE scaffold. tier -> SIZE law; rarity -> COUNT law; element\|category\|effect.type -> hue; archetype -> rise/decay envelope; mana cost -> inner echo alpha; trigger enum selects sign. |
| **T13b** | circle[size,hue] ~tilt(X,90) @socket hold\|~ramp ; ALONG RIM x(2+tier) : point[glyph] ; AT CENTER : point[intensity] — the single stood HALO | SPLIT FROM T13. tier -> COUNT law on rim glyphs; effect.type -> glyph row; rarity -> centre intensity; used for title/class/aura-base where no vertical motion exists. |
| **T13c** | circle[size,hue] ~tilt(X,90) x3@Y(60, tau=0.33) + ALONG RIM x2 orbit@0.35 : point + AT CENTER : point — the ATOM/CAGE (echo about Y lifts 2D to 3D) | SPLIT FROM T13. echo step 180/k; tier -> k; rarity -> orbiter count; the only template where R11's rotation-about-Y law is the generator rather than a modifier. |

### Body (4)

| id | base sentence | deterministic axes |
|---|---|---|
| **T04** | body ~flash(white->hue, 80ms) ~squash(axis=-hitDir, 0.90/1.18, 0.05s->0.14s) ~offset(normal * lerp(0.15,0.35, dmg/maxHP), 80->180ms) ; STING: the RENDER clock holds at p_c for 40+10*clamp(w-1,0,3) ms then catches up — the hit clock never pauses | element -> flash hue; crit -> dur x2 + punch 1.30; dmg/maxHP -> offset FORMULA; weapon weight -> hold ms; archetype -> squash vs chip; knockback present -> suppressed. STING is the ONE sanctioned visual-clock remap and is render-only by rule. |
| **T05** | body.material <\| Tint ledger {flash, hue-lean(k), desaturate(k), alpha, rim(hue,i), freeze-pose} with Sum(a)<=1, COMPOSED never swapped ; BodyClock rate = current_speed/base_speed | status row -> lean hue + k; remaining01 -> alpha law; tier -> rim = GLOW(tier); iframes -> a0.6 + ice rim; invisible 0.15; phase 0.5; recovery -> desaturate 0.3; telegraph -> lean toward telegraph colour by p_w; freeze 0 / slow 1-p / haste 1+b. |
| **T06** | body ~scale(1+k*p) ~move(-facing*d*p) ~tilt(theta) ~bob(amp,period) ~roll(hinge=pivot, th0->th1, T, ease) over archetype/category pose rows (coil, settle, flee, idle life, nod, hinge topple) | archetype {pressure,volatile,structure,deliberate} -> pose row; creature category (9) -> idle verb + amp; weight -> recovery tilt; p_w -> coil; AI state FLEE -> tilt 10deg + clock x2; hinge dir = away(player); freeze input from T05. |
| **T36** | MATERIALIZE: body ~alphaIn(400ms) + AT ROOT : point[tierColors] ~rise + circle[1.6*size] ~ground() ~scale(->footprint) + category entrance row ; DISSOLVE: ~rotate(Z,15) ~scale(->0.3) ~desaturate(600ms) + burst + category death verb + T30 ; BLINK = DISSOLVE(80ms) + dashed T09 chord + MATERIALIZE | creature category (9) -> entrance/death verb rows; tier -> COUNT/SIZE laws + shake magnitude; drop tags -> hue; SpawnReason=streamed -> silent; summon -> owner element + tether; boss -> x1.5 staging + banner; corpse hold 5000ms -> loot badge -> fade. |

### Flow (4)

| id | base sentence | deterministic axes |
|---|---|---|
| **T07** | @body xk@none(tau, a-step, stride=-v*d, hueShift=(-h,+h)) ALONG LIVE-PATH re-sampled per frame (sprite snapshot echo) ; cap afterimageMaxCount | haste b -> tau = 0.08/(1+b); dash_ms -> k = min(10, ms/25); phase -> chromatic +-0.15 + wave; teleport -> ALONG(depart->arrive); summon split -> copies become bodies. |
| **T08** | ALONG LIVE-PATH(mover, ttl) x(rate ~ \|v\|/vmax) golden : point[dust\|streak, a ramp] ; on stop : T03[dust, s ~ dist] ; on clamp : circle[grey] ; V-wake variant: beam[foam] ~bow x2@Y(+-20, pivot=body) | \|v\| -> COUNT; source element -> hue else GroundSample; knockback_distance -> count/landing size; pull -> flow reversed; water -> foam + plane snap; category -> dust hue; shelteredFrac gates spray. |
| **T09** | beam[from=A.anchor, to=B.anchor (both LIVE), hue, a] ~bow(a) ; ALONG SPINE xk travel(0->1,T) : point ; AT TIP : point ; variants contract\|rope\|lock-line\|dashed chord\|pulsing wire\|screen chord | heal/lifesteal_pct -> k = 4+8*pct; direction -> travel sign; element -> hue gradient; cost/max -> width; chain hop i -> tau=0.06*i, a=falloff^i; LOS block -> stop at obstacle + grey ring. |
| **T10** | ALONG RIM\|SPINE\|DIAG\|rounded-rect-RIM xn orbit@v (tau per copy) : point[hue,size] (+wake len) — the single moving element on any closed path | rarity index -> gating (glint at i>=3) + SPEED law; tier -> COUNT law; resonance/hold -> gate; boss -> n=3 @0.10; pending -> x5 wisps @0.2; counter-rotation by sign($i). One moving element per slot per layer (R13). |

### Screen (4)

| id | base sentence | deterministic axes |
|---|---|---|
| **T29** | screenwash[mask=radial\|edge\|flat, colour, a, shader{desaturate, blur, uv-wobble}] attack(80ms) decay(400ms) \| REPEAT heartbeat(period=lerp(1.4,0.7,(0.25-hpFrac)/0.20)) while hpFrac<0.25 \| hold(depthK) ; corner/edge decorators by CC family | damage kind/element -> colour row; dmg/maxHP -> a = clamp(0.08,0.45); hpFrac -> period + desaturate; status family -> edge decorator; depth -> a 0.35+0.4*depthK; reducedMotion tier halves every alpha and freezes the heartbeat to a static vignette (D12). |
| **T30** | shake[amt = clamp(magnitude/reference * maxOffset, 2, 12) * falloff(dist), decay 0.88/frame, cap 12px, noise=Hash01(frame\|normal), stack=MAX, dir=none\|from(impactPoint)\|facing] BIND camera VISUAL-OFFSET node only | ONE model — the per-event T(event)xG(grade) literal table is DELETED; each event class contributes a `reference` magnitude as data. weight -> +0.15*(w-3) on magnitude; shape -> directional vs radial; screen_shake flag gates. The shake node is split from the aim-ray source so a kick can never re-aim  |
| **T31** | arc\|wedge[span 40-60, r=SCREEN.RING(0.3h)\|SCREEN.EDGE(bearing), colour, width=2+10*dmgFrac] AT SCREEN.CENTER ~rotate(Z, bearing-cameraYaw) ~fade(0.6s) \| REPEAT pulse while !inFrustum && (windup\|chase) ; xk@self one per attacker | bearing -> rotation (aspect-ratio-safe per D11); dmg/maxHP -> width; boss -> size x(1+WindupProgress); aggro dist -> alpha. Pulse frequency is governed: with k attackers the flash budget caps concurrent >3Hz elements and degrades the surplus to static arcs. |
| **T32** | Control envelopes: PanelEnter · SlotPulse(punch 1.06-1.12 + border glow \| refuse -> T62) · Invite(AT every legal target : glow a=0.18+0.07*sin3t) · DragGhost · Glint(ALONG DIAG x1, hash phase, REPEAT 4s) · HudPulse(RIM ring + stretch + edge pulse) | screen kind -> variant row; validity -> Accent/red + mode; rarity/quality/tier -> glow hue + glint gate; reason enum -> T62 micro text; slot index -> hash phase. Focus ring and gamepad glyph swap are T55. |

### Camera (4)

| id | base sentence | deterministic axes |
|---|---|---|
| **T48** | NEW. camera mode assembly: on zoom01 crossing the first-person threshold, cross-fade the mode row {ViewModelHands in/out, torso ring off, blob shadow off, nameplate scale, aim reticle in} over 180ms ; never cut | zoom01 (SpringLength eased) + Fov lerp (ThirdFov 72 -> FirstFov 92) -> row selection with hysteresis; every element declares a firstPerson visibility cell in its template row. Answers the 11 'first-person' mentions that had exactly one modulator between them. |
| **T49** | NEW. occluder[nodes on the camera->player ray] ~dither(a -> 0.25, 120ms) + ~desaturate(0.3) held while occluding, restored 200ms after clear — instead of shoving the SpringArm through geometry | ray hit set -> per-instance uniform (requires the T-improvement-9 instance-uniform path on shared LeafMat/TrunkMat/RockColor); distance to camera -> dither floor; material family -> fade vs dissolve row. |
| **T50** | NEW. framing beat: fov ~ramp(+dFov, attack 60ms, decay 300ms) + optional ~move(rig offset) + ~tilt(roll) on an event row ; target-lock adds a T19 reticle AT the locked APEX and a soft yaw ease; ceremony/dialogue/death beats push a named rig pose | event row (sprint, dash, charge release, heavy hit taken, boss phase beat, ceremony, dialogue, death) -> {dFov, duration, roll, rig pose}; magnitude feeds the ONE shake law, never a second table. All of it binds the visual-offset node; the aim ray is a separate source by rule. |
| **T51** | NEW. GROUND-TELL FALLBACK — the fairness keystone. When groundVisibility < threshold, the SAME footprint is drawn as a screen-space projected outline (wedge/ring/lane) at SCREEN, plus a T31 bearing arc if the origin is off-screen; the ground decal keeps drawing underneath | groundVisibility = f(camera pitch, zoom01, occlusion raycast) is a REQUIRED modulator input to every telegraph in T01/T11/T12/T41; threshold + outline weight in camera-feel-config.json. Without this template the 'telegraph is a subset of the footprint' invariant is TRUE and INVISIBLE in first person |

### Contact (3)

| id | base sentence | deterministic axes |
|---|---|---|
| **T03** | AT CONTACT(hitPoint, normal from ContactEvent) : point[hue,size] xn burst(v biased along normal, g, drag, ttl, golden+Hash01 jitter) + circle[r] ~ramp(0.2s) ; ground variant: flat circle + OVER DISC x(8+8*energy) : point kin(g) | element -> hue row; magnitude -> COUNT via the one burst law; crit -> x2 + star x6 about normal; target material -> splatter row {hue,g,drag,n}; ground band -> GroundSample hue; energy = clamp(drop/SafeFall); status proc -> T15 FamilyImpact sibling; immune -> intensity 0.3 grey. |
| **T16** | AT SHELL\|CENTER : point[hue] xk@Y(even, offset=1.05R, stride=(0,-g,0), a-step, tau=0.02) + flash[white, 0.06s] ; dir +1 outward (break/expiry/interrupt) \| -1 inward (departure) ; crack variant: crack[len,segs] x5@Z(jitter=Hash01) + dark plume + red ring | cause row -> shards\|steam\|cracks; tier -> COUNT law; element -> hue; intensity 0.5 for dud/refuse; boil-over -> ripple + gravity burst; magnitude of loss -> crack len. |
| **T17** | AT anchor : plume[steam\|smoke\|mist\|dust\|haze, darkFlag] xn ~decay(0.3s) ; footstep form: point[size=0.10, hue=GroundSample(FOOT)] x3@none(tau=0.02, s=0.9, a-step) + material row decorator | ground band -> hue/count/life row; status family expiry -> element hue + dark flag; stride cadence -> REPEAT period; haste/chill -> rate; shelteredFrac gates outdoor variants; device expiry -> shrink+puff. |

### Aura (3)

| id | base sentence | deterministic axes |
|---|---|---|
| **T14** | persistent body-bound assembly hold=owner :expire(cross-fade): circle[size*body,hue] ~tilt(X,90) @slot xk@Y(step,stride,tau) [cage\|halo\|orbit band\|dome + OVER SHELL a=0.15+0.35*fill\|spike ring] ; one echo copy per live buff, hue by $i ; WARN(remaining<3s) -> COLLAPSE = T13a reversed | nActiveBuffs -> copies by stride; effect.type -> hue/glyph row; magnitudeIdx -> orbiters; shield fill -> alpha; remaining01 -> warn; tier -> SIZE + halo; reflect -> hue-stepped copies; haste -> orbit SPEED law. |
| **T15** | per-status ROW {decorator sibling, bind (OVER SHELL[band]\|AT APEX\|ALONG RIM[ground]\|AT TIP), hue, shapeGlyph, motion dir} driven by the LIVE-STATE dict ; on-apply = T03 cross-fading in ; expiry = RemovalSig(family, cause) | status tag (18) -> row; stacks -> COUNT/SIZE/INTENSITY stack laws; remaining01 -> alpha, blink <0.2 at <=3Hz; justTicked -> flare; AddStack -> pulse x1.4; family {DoT,CC,buff} -> SlotRule; cause {expiry,exclusion,cleanse,death,break} -> Puff\|Snap\|Wash\|Shatter; source -> decorator swap. The 17 alc |
| **T35** | AT TIP\|APEX\|MUZZLE : point[hue, size=0.12*f] hold(while state) + REPEAT(archetype period +- hash) : idle sibling ; ALONG SPINE x(3..4+stacks) orbit@0.2-0.4 : point[a0.4] ; per-enchant embers under Sum(a)<=1 | element\|enchant\|status -> hue + sibling + direction row; tier -> SIZE + GLOW laws; level/stacks -> stack COUNT law; charge c -> size 0.1+0.3c, count 1+floor(4c); fuse -> blink f capped at 3Hz by the flash governor; buff remaining -> intensity. |

### Gauge (3)

| id | base sentence | deterministic axes |
|---|---|---|
| **T22** | bar[axis, len, fill=fill01, bands(5) OVER TRACK, ghost=lag(0.25s), colour ramp, ticks] ; AT TIP : glow ~sweep on dFill>0 ; ALONG SPINE x1 orbit : wisp (regen) ; OVER TOP : overlay beam (shield) ; preview modulator (hatch a0.35) ; arc form: arc[r,span,fill] modes gauge\|wipe\|indeterminate | value source -> fill01 (hp/mp/xp/quality/impurity/time/durability/cooldown/respawn/tension); bands -> segment colours; fraction vs warnAt -> hue lerp white->yellow->red PLUS a tick-density second channel (R16); lag -> ghost; refusal -> T62. |
| **T23** | on threshold/band-index change (dir +-1): AT TIP\|edge : T11 ring x1 ~scale(1->1.7, 0.7s)[newBand] + label[newBand.Name] punch(1.18) + AT TICK : line flash ; dir=-1: alpha step 0.5, label omitted ; ready-edge: ring + burst[n=4] + slot pulse 1.1 | band/threshold table -> edge detector; direction -> intensity + label presence; band colour -> hue; skill tier -> ring hue; milestone (kind, band) -> phrase row. |
| **T24** | persistent monotone modulator bound to ONE live scalar h in [0,1]: {width=w0+w1*h, alpha, count=+floor(k*h), hue=lerp(base,hot,h), period=lerp(p0,p1,h)} on a beam/glow/label/aura ; collapse: ~ramp(h->0, 0.3s) + grey puff + cracks | scalar source (streak/14, combo i, charge c, intensity, hpFrac, windup01, purity, HeatT) -> axes; presets COMBO_ESCALATION, TIER_SHEEN, CHARGE, HEAT; JND gate drops sub-threshold steps; monotonicity lint forbids step discontinuities; PERIOD IS CAPPED at 3Hz by the flash governor — urgency rides radi |

### Ceremony (3)

| id | base sentence | deterministic axes |
|---|---|---|
| **T25** | shared beat-class table -> CUE(ring x2 + glow) · COMMIT(burst AT target; contact-merge = lerp a,b -> midpoint + family ring + burst -> child body) · JUDGMENT[grade] · PRAISE(phrase(kind,band)) · WARN · HIT-FAIL · REJECT · DRAIN · SUCCESS · FAIL(streak whip) | grade -> magnitude (feeding the ONE shake law, not a bespoke amt table); band -> phrase row + size 24+2*band; rarity -> drop hue; mass -> COUNT; discipline -> accent hue row; lane -> colour. Carries 100% of the feedback load while audio is unshipped (see Open Fork 2), so every beat is PlayerTell-pri |
| **T26** | INTRO[discipline, focal]: telegraph 0.35s -> contact (AT FOCAL : ring ~scale(1->2.2) + label[BIG_TEXT,40]) -> decay 0.75s ; SETTLE[band, win, path=PRIMARY_PATH]: ALONG PATH xN tau=0.04 : seal + AT FOCAL : burst x36 + ring + label[BANNER] + shake -> hand off to T27 | discipline (6) -> {FocalAnchor, PRIMARY_PATH provider, BIG_TEXT/BANNER, rider}; band -> hue + COUNT ladder; win/lose -> variant row; Esc-once -> T62 warn. |
| **T27** | Screen scope: dim[0.72] ; panel[border=bandCol] ; AT CENTER : label['<QUALITY>!',40] + icon ~scale(0.2->1, 0.45s back-out) + glow REPEAT breathe ; LADDER(i) = prefix([glow, burst, ring, shower, fireworks], i+1) ; discipline decorator ; failure row | band/rarity index i -> the ONE rarity ladder (LAYERS prefix, COUNT=n0*(1+i), SPEED=s0*(1+0.2i), SIZE=1+0.125i); E = 3 legendary / 1 masterwork; discipline -> glyph row; invented -> epic hue; win/lose -> row. Variants (discovery, level-up, title, class select, skill learned, boss banner) are ROWS, no |

### Structure (3)

| id | base sentence | deterministic axes |
|---|---|---|
| **T34** | item[subtype, len=0.6*clamp(range,0.5,2), tint=TierMetal(tier)] = solid macro (blade+guard+grip \| haft+head \| bow rig \| shield \| device) ~socket(hand, pose) persistent ; publishes ORIGIN/SPINE/TIP/EDGE/RIM ; POSE IS SOLVED from T01's ARC-EDGE at u(t) each tick — attack == animation | subtype -> macro row (~14 authored); range -> len FORMULA; tier -> TierMetal albedo/emission; quality -> frame tint; durability -> albedo x(1-0.35*(1-d)) + cracks ALONG RIM; hand -> socket; 2H -> two frames. |
| **T45** | hashed recipes over a bounded prim set (<=8 prims) with occupancy negotiation: LanternPost, Signpost, Milestone ALONG RoadPath/64u, Bridge, PassCut+Cairn AT summit, Well, Stalls OVER CentreDisc, Chimney, RuinCluster, TimberFrame, DungeonArch, Shrine, ReedBed, Stump/Rubble, Deer | Hash01(chunk\|building\|i) -> placement/variant (zero timers, zero RNG state); tier -> material + stall COUNT law; nation -> banner hue row; road tier -> deck albedo; chunkType -> cluster row; danger -> ruin density; rarity -> arch hue. |
| **T46** | resource node lifecycle over a published field (ROOT, trunk SPINE, canopy, lump SHELL): HIT = T03 preset + tag riders ; DAMAGE = T41 cracks + host ~tilt ; DEPLETE = wood hinge roll away(player) + leaf shower + T03 + shake \| stone lumps echo + grit ; STUB ; REGROW SIZE ramp + bloom ring at p=1 ; ref | node category -> variant row; material/ore -> hue row; tier -> COUNT + emission laws; dmgFrac -> crack COUNT = ceil(f*4); respawn p -> SIZE/emission; CanHarvest false -> T62 with the cause; tool effectiveness -> COUNT x0.3 + 'weak'. |

### Lifecycle (3)

| id | base sentence | deterministic axes |
|---|---|---|
| **T56** | NEW. session beat = T20 title-card scope at SCREEN with a named phase row: title -> continue\|new -> boot -> first playable -> (session) -> quit -> credits ; each beat is a cross-fade with a hold-until-ready condition, never a fixed timer | phase row -> {backdrop, label, hold condition, exit}; readiness source (world build ms, stream count) -> progress; first-playable is a CONDITION (streamed chunks >= n), so a 298ms build shows nothing and a slow one shows the cue — the trigger is defined instead of undefined. |
| **T57** | NEW. persistence state = T20 micro + T19 badge over a cause row: saving(spinner, indeterminate T22 arc) · saved · SAVE FAILED(danger rule + cause text + retry chip) · corrupt detected(warn) · restored from .bak(info + slot name) · overwrite confirm · autosave pip | SaveResult enum -> row {colour, glyph, hold, action chip}. Atomic-save + .bak are shipped behaviour; write-failure, corrupt-load and .bak-fallback are REACHABLE states that had no visual at all. Silence on a failed save is the single worst uncovered state in the catalog. |
| **T58** | NEW. stream mask = per-chunk ~alphaIn(dither 250ms) + fog-in on arrival + silhouette hold across LOD swap ; world rebuild (F6) = T29 flat wash + hold-until-ready ; teleport/tour = departure T36 BLINK + gap mask + arrival ring ; dungeon threshold = directional wipe | chunk arrival event -> dither row; LOD level delta -> hold duration; rebuild/teleport/dungeon -> mask row. Pop-in is currently unmasked and is the most-seen visual defect in the build. |

### Strike (2)

| id | base sentence | deterministic axes |
|---|---|---|
| **T01** | root[kind, params=FootprintFor(SweepSpec), hue=winning(tags)] @Frame(anchor) SEQ telegraph(p_w: full-footprint ghost a->0.35) -> active(~reveal by u(t); THE DRAWN FRONT IS THE TESTED CARRIER) -> decay(~bow, a->0) \| miss-branch; + ALONG ARC-EDGE xN@tau : point (trail); AT CONTACT : T03 | DISCRIMINATORS (declared, not axes): kind {arc,fan,beam,ring,point,chain,body} from HitboxDefinition.Shape; renderMode {preview,telegraph,live,debug-wire}; anchor {WORLD,ATTACKER}. AXES: reach/arcDeg/width FORMULA from the hitbox profile only (weapon_visuals.arc deleted); phase_ms = profile_ms / att |
| **T02** | point[shape row, hue] @follow(LIVE-PATH, forward=v) ; AT ORIGIN : flash ; ALONG LIVE-PATH(history,n) xN@tau : point[element motion row] ; arrival -> T03 + nested ring sweep for splash ; despawn(reason) -> fizzle(~scale->0 + x3 tau ghosts) | visual.shape -> macro row (arrow\|shard\|orb\|bolt); element -> hue + trail motion row; tier -> SIZE law; homing -> LIVE-PATH + lock reticle; gravity -> T41 ground shadow + landing telegraph; pierce -> rehitIntervalMs + shell flash, trail continues; aoe_on_hit -> nested ring; speed -> trail spacing  |

### Cartography (2)

| id | base sentence | deterministic axes |
|---|---|---|
| **T52** | NEW. map surface = quad[hillshade(H, sunAz) * categoryFill(chunkType) * exploredMask] + roads ALONG PATH by tier LOD + water/coast band + weather/danger overlay + day/night grade | elevation -> value ramp row (the purest R10 problem in the game); chunkType -> fill hue + the legend row; road tier -> width/colour/LOD fade threshold; explored bitmask -> reveal ~ramp; DangerLevel -> overlay alpha; worldTime -> grade. Re-uses T43's rows so the map and the world cannot disagree. |
| **T53** | NEW. marker field = group[MapItem[]] AT MAP(pos) : T19 marker row + label[name, weight=TierRow] with importance-ordered de-collision (cap 60) ; skipped labels leave a dim pip ; cluster collapse at zoom; player arrow + frustum wedge + bottom context bar | MapItem.Tier (0-4: nation/region/city/town/hamlet) -> label weight/size/priority row; marker kind (waypoint, POI, quest, death chest, hunted) -> glyph row; zoom -> 1/zoom scale + cluster threshold; unbounded WES names go through the T59 elide contract before de-collision runs. |

### Document (2)

| id | base sentence | deterministic axes |
|---|---|---|
| **T54** | NEW. page list = group[rows] with rhythm(height, gutter, separator row) publishing ROW[i].RIM/CENTER ; states: normal \| disabled(a0.45 + lock glyph) \| locked(requirement text) \| selected(RIM accent) ; EMPTY STATE row (glyph + one-line reason + optional action chip) ; scroll affordance = edge fade | page kind (8) -> density + separator row; row state enum -> style row; item count 0 -> empty-state row (QuestsPage builds an explicit 'empty' Label today and nothing covered it); overflow -> truncation via T59; number formatting row (damage, gold, XP, stacks). Rebinds to SCREEN for the persistent ob |
| **T55** | NEW. focus/nav = focus ring[Control.RIM, accent, 2px] ~pop(0.12s) following the focus index + tab bar state (active underline, unread pip) + page transition ~move(direction = sign(dIndex)) + input-device glyph swap | focus index -> ring anchor; input device (kb/mouse/gamepad) -> glyph row + hover-equivalent selection; tab unread count -> T19 pip/numeral; dIndex sign -> transition direction. Accessibility requirement, not polish: there is no keyboard/controller affordance in the game today. |

### Verification (2)

| id | base sentence | deterministic axes |
|---|---|---|
| **T60** | NEW. golden frame = a headless capture scene that instantiates every template at fixed u, fixed seed, forced noon light, and captures PNGs through the existing G1_SHOT harness ; a second pass re-captures at each budget rung ; a third pass captures the naked TELL INVENTORY (every live PlayerTell/Enem | (template, content id, u, rung) -> deterministic image; assertions: image diff vs golden; PERCEPTUAL gate (telegraph-vs-ground dL*, adjacent element hue dE, label-vs-backdrop contrast ratio); degradation proof (the tell still exceeds the contrast floor at every rung). This is what converts 'determin |
| **T61** | NEW. sim overlay (F12/F-key) = swept hull per tick vs hurtbox circles vs rendered silhouette, ContactEvent hitPoint + normal, u readout, row provenance ('this hue came from ElementRow[frost]'), obs-encoder view (bearing to blade, ticks to arrival), ContactLog replay scrub | live sweep set -> hull draw; ContactLog -> replay timeline; the visual is the HIT scaffold rendered naked, so 'visual == hit' is checkable by eye. Ships in the SAME COMMIT as the first sweep, not at the end — without it the honesty claim is unfalsifiable. |

### Slot (1)

| id | base sentence | deterministic axes |
|---|---|---|
| **T33** | rrect[slot, r=6, rarity, width] publishing RIM(arc-length)/CORNER[i]/SIDE/CENTER/SURFACE ; RARITY_LADDER accreted cumulatively ; mask[icon]=ICON_MASK (alpha Contains + Poisson + EDGE + AXIS) with WASH · SWEEP · GEM · cracks OVER SURFACE · glyph rows ALONG SIDE\|AXIS · PIP_ROW · BADGE · RIM_ARC(durab | rarity idx -> ladder rung; quality band -> sweep/gem; tier -> pips + TierMetal; durability pct -> arc sweep + desaturate 0.6+0.4*pct + crack count; element -> wash hue (argmax); enchant type/level -> glyph row (17) + COUNT; material category -> row (12); requirement -> lock; state -> rung. <=3 anima |

### Resilience (1)

| id | base sentence | deterministic axes |
|---|---|---|
| **T59** | NEW. unknown-row contract: lookup(row, key) miss -> DEBUG: magenta wire + the literal key string AT the anchor + F12 log line ; RELEASE: nearest-family fallback + a once-per-session toast ; plus the NAME LAYOUT contract (max glyphs, elide rule, wrap rule, Unicode fallback font) applied to nameplate, | key + row id -> marker; content source (shipped vs WES-runtime) -> debug vs release behaviour. A BUILD LINT CANNOT COVER A TAG INVENTED AFTER BUILD — this template is the runtime half of that argument and is stated next to the lint so nobody relies on the lint alone. Silent defaulting is exactly wha |

---

## 2. The derivation model

WHAT "DETERMINISTICALLY MODIFIED FROM A CUSTOM TEMPLATE" MEANS, EXACTLY. A visual = TEMPLATE (one of 72) + ROWS (dereferenced from ~155 closed-vocabulary enum rows) + AXES (closed-form functions of numbers the content already carries) + SEQUENCER PHASES (driven by sim scalars, never by a Tween). Nothing else is legal. A need that cannot be expressed that way is AUTHORED and goes on the custom list, by name, with a reason.

THE COST LABELS (replacing DET/TM/CUSTOM). FORMULA: a closed form over a field path that exists in shipped content; the claim must name BOTH (e.g. "arcDeg <- AttackDefinition.HitboxDefinition.ArcDegrees"). ROW: zero authoring per instance, one row per enum value, over a CLOSED vocabulary of stated cardinality. AUTHORED: real per-need design. Anything that can name neither an expression+path nor a key enum+cardinality is AUTHORED. A counting script publishes the split next to derived.json so the number is reproducible.

=== THE EXACT FUNCTIONS (one law per axis; a second constant on the same axis is a BUG, caught by lint) ===

TIER (T1..T4 -> t in 1..4):
  SIZE(t)      = 1 + 0.25*(t-1)              -> 1.00, 1.25, 1.50, 1.75
  COUNT(n0,t)  = round(n0 * (1 + 0.5*(t-1))) -> n0, 1.5n0, 2n0, 2.5n0
  GLOW(t)      = 0.20 * t                    -> 0.2, 0.4, 0.6, 0.8
  WIDTH(w0,t)  = w0 * (1 + 0.15*(t-1))
  LIGHT(e0,t)  = e0 + 0.2*t
  TIER NEVER CHANGES TIMING. Not one millisecond.
  (This deletes 20 competing tier fragments found in the library, including the T13 "1+0.25*tier" that made T1 25% larger than baseline, T40's 0.35 coefficient and T18's 0.05.)

QUALITY / RARITY (i = 0..4 over Normal|Fine|Superior|Masterwork|Legendary and Common..Legendary — ONE ladder serves both):
  LAYERS(i) = prefix([glow, burst, ring, shower, fireworks], i+1)   // ADDITIVE, never substitutive
  COUNT(n0,i) = n0 * (1 + i)
  SPEED(s0,i) = s0 * (1 + 0.2*i)
  SIZE(i)     = 1 + 0.125*i
  HUE(i)      = RarityRow[i].hue   AND   SHAPE(i) = RarityRow[i].shapeChannel   (R16 — both, always)
  E (firework echoes) = 3 at i=4, 1 at i=3, 0 below.
  (This deletes COUNT 12+12i vs 20+8i, SPEED 260+50i, rarityMult 1.0..2.5 and the parallel "band" scalars.)

ELEMENT -> HUE / ARCHETYPE / DECORATOR:
  canonical(tag) = AliasMap[tag] ?? tag                      // ice->frost, cold->frost, magic->arcane
  winning(tags)  = argmax over { ElementRow[canonical(t)].priority : t in tags ∩ damage_type }
                   ties broken lexicographically (deterministic; NEVER first-tag-wins)
  ElementRow[e]  = { hue, shapeGlyph, motionSignature{dir in up|down|in|out, period}, siblingDecorator,
                     archetype in {pressure, deliberate, structure, volatile}, ttl,
                     impactDecor, zoneDecor, trailDecor, laneDecor, decayRow }
  DOMAIN = the 13 shipped damage_type values [physical, slashing, piercing, crushing, fire, frost,
           lightning, poison, holy, shadow, arcane, chaos, energy]. All 13 rows exist or the build fails.
  MISS   = T59 UNKNOWN-ROW (magenta wire + key in debug; nearest-family + one toast in release).
  archetype seeds the axis DEFAULTS (ease, envelope, drift, tempo) BEFORE per-tag modulators fold.
  complement(hue) supplies the legendary second trail. DeMuddy leans toward winning(tags) or GroundSample.
  ONE SOURCE: visual-rows.json is dereferenced by SkillVfx, UiTheme, CraftFx, StateVisual, CraftStyle,
  MinigameTagEffects, visual-config.JSON typeColors and rendering/visual_colors.py. The 9-entry C# literal
  at SkillVfx.cs:16-24 (which keys a nonexistent "ice" and misses 5 of 13 types) is deleted, not extended.

SPEED / TIME:
  phase_ms(kind) = WeaponProfile[kind].ms / attackSpeed      // attackSpeed from item stats; haste folds in here
  u(t)           = ease_a(1 - PhaseTimer / ActiveMs)         // ease_a from archetype: pressure=out,
                                                             // deliberate=in, structure=linear, volatile=inOut
  trailTau       = 0.08 / (1 + hasteBonus)
  afterimageK    = min(10, dash_ms / 25)
  BodyClock rate = current_speed / base_speed                // freeze 0, slow 1-p, haste 1+b, stun hold+roll
  period(h)      = lerp(p0, p1, h), then CLAMPED by the flash governor (below)
  Every phase driver is a SIM SCALAR (u, p_w, windup01, approach, flip, remaining01, flight_progress,
  fill01, purity, HeatT), never a wall clock. Exactly ONE sanctioned visual-clock remap exists: T04 STING,
  and it is render-only.

STACKS (s = current, S = maxStacks):
  COUNT(s)     = base + step*(s-1)
  SIZE(s)      = 1 + 0.15*(s-1)
  INTENSITY(s) = (s/S)^k       // k declared per family in the status row; default 0.7
  ALPHA        = 0.6 + 0.4*remaining01
  BLINK        when remaining01 < 0.2, at <= 3 Hz
  FLARE        on justTicked;  PULSE x1.4 on AddStack
  STACKS MODULATE, THEY NEVER ACCRETE. Adding a decorator on stack 3 is a bug.

SHAKE (one model; the per-event amt table is deleted):
  amt = clamp(magnitude / reference * maxOffset, 2, 12) * falloff(dist)
  stack = MAX (never sum); decay 0.88/frame; cap 12px; noise = Hash01(frame | contactNormal)
  Each event class contributes only a `reference` magnitude as DATA. Grade, tier and damage feed
  `magnitude`. Nothing feeds `amt` directly. (Deletes "Perfect 6 / solved 13 / crit 3 / boss 0.6".)

BURST COUNT:  n = round(lerp(n_lo, n_hi, magnitude / reference)) * (crit ? 2 : 1)
GROUND ENERGY: e = clamp(drop / SafeFallTiles, 0, 1) -> ring size 0.6+0.8e, chips 8+8e

=== THE 19 RULE FAMILIES ===
R1 GEOMETRY -> GENERATOR. ONE FootprintFor(SweepSpec | ProjectileDef | ability params) feeds telegraph,
   strike ribbon, debug wire AND the sim carrier. The hitbox profile is the ONLY place shape lives;
   weapon_visuals.arc is deleted. single->beam+TIP; chain->ordered links; cone->wedge macro; circle->disc;
   beam->held line; projectile->T02; pierce->narrow beam + pass-through; splash->nested ring AT CONTACT.
   STATUS: has no input on shipped skills (1/30 carry a geometry tag) — blocked on Open Fork 1.
R2 ELEMENT -> HUE/ARCHETYPE/DECORATOR. As above. STATUS: has no input on shipped skills (0/30 carry an
   element tag) and the one existing table is mis-keyed. Fixed by Improvement 1 + Rollout Phase 0.
R3 TIER -> SIZE/INTENSITY/COUNT. The four functions above, and nothing else.
R4 QUALITY/RARITY -> LADDER. The one additive ladder above.
R5 WEAPON PROFILE -> SWEEP TIMING & TRAIL. phase ms from profile/attackSpeed; arc span, radius, length,
   width, offset_forward from the hitbox profile ONLY; weight -> recovery bow + camera kick + STING hold;
   trail N/alpha/width = weapon row x TIER x attackSpeed; hand -> pivot + SweepDir sign.
R6 STATUS -> ROW + STACK/DECAY/SLOT/REMOVAL. StackMod, DecayMod, SlotRule (feet/SHELL/APEX/TIP/outer with
   Sum(alpha)<=1 per slot, collisions resolved by motion direction), RemovalSig by cause, FamilyImpact,
   GlyphRule, category fallback when a tag-def row is missing.
R7 TRIGGER/PHASE -> SEQUENCER. on_hit/on_contact/on_kill/on_crit/passive/windup/active/recovery/miss/
   interrupt/justTicked/threshold-crossing/removal-cause. Gameplay callbacks bind to a phase (contact
   fires TakeDamage at the contact frame). Coalescing windows: 250ms hit stack, 0.5s DoT, 1.0s regen.
R8 LIVE-SCALAR -> AXIS. h in [0,1] -> width/alpha/count/hue/period/saturation, with gated binds,
   presets (COMBO_ESCALATION, TIER_SHEEN, CHARGE, HEAT), a JND gate and a monotonicity lint.
R9 EVENT MAGNITUDE -> SHAKE/COUNT/SIZE. The single shake law + the burst law + the ground-energy law.
R10 CATEGORY ROWS. creature category (9), target material splatter (7), ground band (9), discipline (6),
   NPC role (5), nation, emotion (11), biome/chunkType. Authored once, dereferenced per instance.
R11 ECHO LAWS. copy i = Rotate(axis, i*step)*(P*s^i + offset) + i*stride, alpha-step, tau*i, pivot,
   link cyclic|open; tau as f(distance) $d; per-copy $i expressions; temporal echo re-sampled per frame
   on a LIVE-PATH = trail/afterimage; echo about a contact normal = SYMMETRIC_STAR.
R12 ANCHOR/BIND MAP. Fixed 2D<->3D rebind (SIDE/AXIS->SPINE, CENTER->TIP, SURFACE->SHELL, RIM->RIM) so
   ONE glyph row serves the bag icon and the blade aura. Synthetic fields from visual_size for PNG bodies;
   ICON_MASK from sprite alpha; world-data anchors; HUD anchor registry.
R13 SCOPE/PRIORITY/BUDGET. Scopes {Combat, Crafting, Screen, World}. Priorities {Ambient, BodyDetail,
   EnemyTell, PlayerTell, CRITICAL}. CRITICAL bypasses reservation and is accounted post-hoc: the player
   strike root and the enemy telegraph root live there and can never be refused. Spec-tree pricing,
   whole-or-nothing reservation, a "while state holds" class exempt from the 60s TTL, and a SYMMETRIC
   degradation ladder (thin ALONG -> echo to divisors -> recursion to dots -> freeze -> tessellation).
R14 ENVIRONMENT/ZONE ROWS. All closed-form in a SAVED worldTime; AmbientClock + Hash2D(position, seed)
   drives every persistent pulse, flicker, drip and ripple — zero timers anywhere.
R15 SEMANTIC COLOUR/TEXT ROWS. outcome, damage source, success/fail/info/debug, danger, quest state,
   AI state, tone, title tier, discovery state, milestone phrase, grade.
R16 REDUNDANT CHANNEL  [NEW — from the completeness critique]. Every semantic that resolves to a hue MUST
   also resolve to exactly one non-hue channel in the SAME row: shapeGlyph, motionSignature (direction +
   period), or pattern/period. Applies to element, outcome, danger, rarity, tier, quest state, AI state,
   faction and tone — nine systems that are colour-only today. Cost: one JSON column, not a new system.
   LINT: a row with a hue cell and no shape cell fails the build.
R17 CAMERA/VISIBILITY  [NEW]. groundVisibility = f(camera pitch, zoom01, occlusion raycast) is a REQUIRED
   modulator input to every ground telegraph; below threshold the tell rebinds to T51's screen-space
   outline. shelteredFrac (upward raycast or chunk roof flag) is a REQUIRED input to T38/T41/T65.
   All camera rows live in camera-feel-config.json. The shake node is split from the aim-ray source.
R18 FLASH / MOTION GOVERNOR  [NEW]. A global cap on concurrently visible elements pulsing above 3 Hz;
   a per-need maximum frequency; a reducedMotion tier that collapses REPEAT pulses to static and halves
   screen-wash alpha. URGENCY IS NOT A FREQUENCY AXIS — it rides radius and alpha ramp, which is the
   honest p_w channel anyway. The specified 10 Hz telegraph dot (14 Hz at volatile tempo) is re-derived
   to a 3 Hz cap plus a radius ramp. This is the one missed category with legal and store-compliance teeth.
R19 UNKNOWN VOCABULARY  [NEW]. Row misses are VISIBLE, never silently defaulted (T59). A build lint covers
   shipped content; it cannot cover a tag WES invents at runtime, and that limit is stated in the doc next
   to the lint so nobody relies on it.

---

## 3. Authored one-offs

- CHROME — non-themed authored UI marks deliberately outside the assembly system: SC2 selection/reload arc/ping/drag box/reticle/kill bar, engineering rule badges + legend + plan ghosts + undo, ready/instructions card + stage header + Esc warning, hotbar/inventory frames. JUSTIFIED: PlayerTell readability marks with authored glyphs; theming them would cost legibility. The only structural debts are echo tau on chrome elements and routing pings through T23.

- SLIME_SPLIT (slime_crystal mitosis) — squash -> x summonCount sprite copies ALONG a bowed beam -> T36 materialize at TIP -> parent ~scale(->healthPercent). JUSTIFIED: a PNG body has no tearable shell; needs a one-off SplitSprite node. Everything around it is T36/T13a.

- DEATH_RESPAWN choreography — screenwash desaturate->darken -> 'YOU DIED' banner ~scale(1->1.06, 3s) -> map death-chest marker -> black -> respawn wash + holy ring rising at spawn. JUSTIFIED: a one-off heterogeneous timeline (T29+T20+T19+T13a) whose beats are authored, not derived. Also gated on death/respawn not existing in the Godot build.

- DISCOVERED reveal timeline — silhouette ~reveal(radial 0.6s) -> glyph; behind it T13c atom + orbiters + nucleus; 'DISCOVERED' banner + typewriter name; completion -> T27 at rarity index. JUSTIFIED: every part is a template instance; only the ordered timeline and the typewriter pacing are hand-authored, and invention is the game's signature moment.

- MACRO_EVENT (raid | festival | disaster) — three village-scale composites keyed by (WES domain x tone), modulated by thread_stage (intensity 0.4->1.0, 30s resolution decay). JUSTIFIED: minute-scale phases exceed the 60s TTL cap and the domain x tone table is itself authored. NOTE: thread_stage as a world-wide modulator is now a catalogued need (D16) independent of this entry.

- FOLIAGE_PUSH shader-side warp — ShaderLib.Wind extension with player_pos/push_radius; bend = normalize(world.xz - player.xz) * smoothstep(0.9,0,d) * VERTEX.y, 0.6s ease-back, plus leaf flick on sprint contact. JUSTIFIED: the one deform that must live outside the Assembly (world-space direction in a vertex shader; MultiMesh has no per-instance query).

- INFRASTRUCTURE SINGLETONS (code, not visuals): WorldAtmosphere hub (the single owner of Environment/sky/global uniforms, with an explicit compositing order), WeatherField (closed-form noise), AmbientClock (saved worldTime + global uniform + Hash2D phase; the degradation ladder's freeze step holds it), CameraDirector (new — the home for R17), FlashGovernor (new — the home for R18). JUSTIFIED: hand-written once; every ambient and tell template reads them.

- AUTHORED ASSET/ROW FLOOR — honestly counted at ~150 artefacts, not 1 line item: badge/glyph atlas (~20 marks), ITEM_MODEL macros (~14), SILHOUETTE macros (~15), PrimComposer recipes (~18 over <=8 prims), NPC role sprites (5) + accessories (4) + guard_hostile frame, per-icon eye offsets, emote rows (11), ENCHANT(17)/MATERIAL(12)/DISCIPLINE(6 — Fishing included, correcting an off-by-one) glyph tables, station-type -> theme map, creature-material splatter rows (7), creature category rows (9), tone -> wash and nation -> colour tables, MinigameBeats class table, FocalAnchor + PRIMARY_PATH per discipline, and the R16 shape-channel cell for every hue row. JUSTIFIED: silhouettes and glyphs are the shape channel no grammar derives, and R16 makes that channel load-bearing rather than decorative. Each is a ROW that every template dereferences, so per-instance cost stays zero — but the programme must budget ~150 authored artefacts, not '9 custom entries, 2.2%'.


---

## 4. Improvements, ranked by needs unblocked

1. 1. THEME DICTIONARY + visual-rows.json (~155 rows) + the row-coverage test — unblocks ~230 needs and is the precondition for EVERY ROW-cost claim in the catalog; touches all 20 families, hardest on T01/T02/T03/T11/T15/T18/T33/T35 and the Skills, Status, Enemies and Items domains. Promoted from #5 because the existing partial version is not merely unbuilt, it is WRONG: SkillVfx.cs:17 keys 'ice' which is not in the vocabulary, and the table misses slashing, piercing, crushing, frost and energy — 5 of 13 damage types silently return magic-blue. Ships with the R16 shape-channel cell, the alias map, argmax winning_hue in both languages, and the T59 unknown-row marker. Cost: days. Everything else is weeks or months.

2. 2. LIVE-STATE CHANNEL + typed event contract — ~300 needs, ~140 of them HARD-blocked. Replace ISet<string> VisualEffects with StatusVisualState{stacks, maxStacks, remaining01, justTicked, nextTick01, fill01, sourceKind}; add status lifecycle events WITH CAUSE; the attack live-state struct; HitEvent with hitPoint + normal + tangent + outcome + damage kind + tags; proc/AI/threshold/quest/cooldown/band/streak events; HUD, item, minigame-scalar and Python->Godot bridges. Unblocks T04/T05/T12/T14/T15/T21/T22/T23/T24/T35 and the whole Status and Enemies domains. Without it every need degrades to today's disconnected tweens.

3. 3. SEQUENCER ENGINE — ~330 needs use at least one of: sim-scalar-driven phases, REPEAT, cross-fade (never cut), hold with owner lifetime + TTL + the 'while state holds' exemption, hold-until-condition, reverse playback, DECAY branch on interrupt/miss/removal cause, phase-bound gameplay callbacks, coalescing windows, debounce, a shared assembly clock and :freeze. Every family depends on it. Today every envelope is a hand-rolled Tween or _Process phase across SkillVfx, FxManager, CombatWorld, CraftFx and five minigames.

4. 4. PER-SURFACE BINDERS + ANCHOR PUBLICATION — ~280 needs. (a) 3D entity binder with per-frame derived fields, LIVE-PATH anchors and synthetic sockets for PNG bodies; (b) 2D CanvasItem binder with the HUD anchor registry and a WorldAnchorProjector; (c) GroundBinder sampling TerrainHeightField.H per vertex — every telegraph, zone and ring FLOATS ON SLOPES today; (d) ScreenBinder (VfxBudget.Scope.Screen has no consumer at all); (e) a world-space persistent host with chunk lifetime and hashed placement. Unblocks T11/T12/T13a-c/T14/T33/T41/T45/T46 and D14/D15.

5. 5. SWEEP + FootprintFor + ContactPoint — the designer's ask #3. ~48 needs directly, but the keystone that makes T01 deterministic and T51's fairness argument real; unblocks T01/T02/T03/T31/T34/T61 and the Weapons, Skills and Enemies domains. Includes the analytic SweptArcContact, the ContactEvent stream into Core, the hurtbox<->silhouette parity fix and the tick-order hoist. Detailed in attackEqualsAnimation.

6. 6. VisualSpec GENERATOR/SELECTOR/OP COMPLETION — ~200 needs. chain with LIVE endpoints, wedge macro + fan SURFACE, rect/rrect with arc-length RIM, group with LINK across independent instances, explode, text/icon/mesh/token/meter nodes, filled disc/fan with radial alpha; selectors NODE[i]/LINK/ROOT/CELL[k]/RIM[a->b]/ARC-EDGE[leading]; echo alpha-step, per-copy $i expressions, arbitrary rotation axis, tau as f(distance), temporal echo; ops ~sweep/~reveal, signed ~ramp, ~roll on external nodes, ~ground(), ALONG linear travel (only orbit loops exist today), orbiting beams, Dome + SHELL, plane-snap, Look bind mode.

7. 7. POOLED 3D DECORATOR VOCABULARY + kinematic points + surface samplers — ~180 needs. Port the 2D CanvasItem decorator set (Flame, Molten, Crystals, Vines, Rot, Spore, Swirl, RippleOut, CoreGlow, Plume, Mist, Dust, Sediment, Scorch, Crack, Wisp, Streak, Wake, Stars) as MultiMesh-pooled 3D siblings; add the kinematic point kind (velocity, gravity, drag, turbulence, ttl, normal bias, ground/water callbacks, glyph variants); add the OVER-surface Poisson sampler with Contains predicates and the ICON_MASK derivation; add the Ribbon/TubeMesh scrolling-alpha kind. Unblocks T03/T15/T17/T35/T38/T42/T46.

8. 8. VfxBudget COMPLETION + Priority.Critical + the flash governor (R18) — ~150 persistent/stacked needs plus the entire fairness floor. VERIFIED: VfxBudget.cs:29 tops out at PlayerTell and still passes through ReserveImpl, so 'the root always draws' is currently unimplementable and a refused enemy telegraph under pack load is exactly the hazard the programme is justified by. Add Scope.World, spec-tree pricing, whole-or-nothing reservation, the held class, the symmetric ladder, the per-anchor Sum(alpha)<=1 ledger, per-slot animated allowance with SubViewport caching, the JND gate, and the >3Hz concurrency cap.

9. 9. BODY/MATERIAL MODULATOR PATH — ~120 needs. The Tint compose ledger replacing the boolean FlashUntil swap; BodyClock (needs EnemyRuntime.HasSpeed so slow/haste produce a real ratio); the bounded body-op set on sprite roots; a visual root split from the sim node; instance uniforms on shared LeafMat/TrunkMat/RockColor (also the precondition for T49 occluder fade); MaterialMod; ShaderLib Fresnel/outline/refraction. Unblocks T04/T05/T06/T36/T49.

10. 10. RENDER-PATH PRIMITIVES THE VOCABULARY LACKS — ~110 needs. Filled ground disc/fan with radial alpha (the telegraph READ is the fill; SkillVfx.Circle is a torus), a Godot Decal pool with cap/recycle, a 3D bar/arc gauge on a billboard, Sprite3D icon billboards, CanvasItem PunchScale, a camera-shake node whose offset never touches the aim ray, a screenwash fullscreen shader (none exists), an OmniLight pool with 1/f flicker, moon + star dome, hatch overlay, x-ray material, wire mode, glyph row / speech bubble / toast queue / typewriter / radial-wipe primitives, and a per-icon overlay pass.

11. 11. CAMERA SURFACE (camera-feel-config.json + CameraDirector + groundVisibility + T48-T51) — ~40 new needs AND the rescue of ~40 existing telegraph needs. VERIFIED: OrbitCamera runs a continuous third->first-person zoom (Fov 72->92) and a SpringArm that pulls into geometry, so the catalog's dominant fairness mechanism — the ground-projected telegraph — is unreadable in the game's own first-person mode and occluded at will. Until T51 ships, the Sweep contract's 'telegraph is a subset of the footprint' invariant can be perfectly true and perfectly invisible.

12. 12. REDUNDANT-CHANNEL CELL (R16) across all rows — ~90 semantic needs across every domain, at the cost of one JSON column and a lint. Nine semantic systems (element, outcome, danger, rarity, tier, quest state, AI state, faction, tone) are colour-only today; 'colour-blind' appears twice in 3,848 lines and never as a requirement. Cheap, systemic, and it makes the authored glyph floor load-bearing instead of decorative.

13. 13. VERIFICATION GATE ON G1_SHOT (T60 + T61) — proves or disproves essentially the whole programme, and costs little because WorldBootstrap.cs:116-120,405-426 already implements a headless env-gated capture harness with forced noon light. Golden images per (template, content id, u, rung); a perceptual pass (telegraph-vs-ground dL*, adjacent element dE, label contrast); a degradation-rung pass asserting the tell survives; a naked tell-inventory frame for pack-clutter review. For a programme whose entire claim is determinism, having no image-level golden is the credibility hole at the centre of it.

14. 14. GAMEPLAY PREREQUISITES THAT GATE VISUALS — ~95 needs blocked UPSTREAM of the grammar; flagged, not built under this programme. Armed/per-hand dispatch (only _unarmed dispatches), projectile runtime (Core ProjectileSystem is never instantiated), dodge/dash/i-frames (VERIFIED: Hurtbox.Invulnerable is declared and read in Core and ASSIGNED NOWHERE in Godot, so every 'i-frames become real' claim currently has no producer), block/parry, hold-charge, summon, devices, player status manager, consumables, death/respawn, dungeons/waypoints/loot chests, repair UI, encyclopedia registry, NPC schedules, fishing stage/tension events, WorldSystemService.

15. 15. CARTOGRAPHY + DOCUMENT SURFACES (T52-T55) — ~25 needs. MapPage is a 590-line cartographic system (hillshaded relief from the real height field, importance-ordered label de-collision, tiered road LOD) that the catalog gave two needs and no grammar; MenuBook's eight pages got five needs and an escape hatch. Cartography is the purest R10 category-row problem in the game and none of the 47 original templates could draw a map.

16. 16. LIFECYCLE + PERSISTENCE + STREAMING (T56-T58) — ~15 needs, one of which is disproportionately important: SAVE FAILED / corrupt detected / restored from .bak. Atomic saves and .bak fallback are shipped behaviour; the catalog covered only 'saved to slot 1'. Silence on a failed save is the worst uncovered state in the programme. Chunk pop-in masking is the most-seen visual defect in the build.

17. 17. GENERATIVE RESILIENCE (T59) — ~10 needs, production-critical. WES generates NPCs, quests, chunks and items at runtime with LLM-authored names and tags while every rule is a row lookup, and the dead-API-key state is a documented recurring reality. A build-time lint CANNOT cover a tag invented after build; say so in the doc next to the lint. Ships the unknown-row marker, the name-layout contract (nameplate, toast, tooltip, map de-collision) and the backend-state rows.

18. 18. WorldAtmosphere + WeatherField + AmbientClock + global uniforms + world-data anchors — ~40 needs (the whole ambient domain). A single owner of Environment with an explicit compositing order (DayNightCycle writes it directly today and AmbientLife bakes tints at construction); closed-form weather and snow in a SAVED worldTime (Time.GetTicksMsec is wall-clock); the nine global shader parameters (zero exist today); world-data anchor kinds; CHUNK_ENTERED / AREA_DISCOVERED / WaterLevel-crossing / footstep-cadence events. Blocks T38/T39/T41/T42/T43/T44/T47/T65.

19. 19. LINTS + DATA HYGIENE + THE COUNTING SCRIPT — correctness of ~60 needs and the honesty of every number in this plan. Bind-to-unpublished-anchor and hue-row-missing as build errors; the monotonicity lint; the ONE-LAW-PER-AXIS lint (no numeric literal may multiply or add to a variable named tier/rarity/rarityIdx/stacks/band anywhere under Game-1-Godot/scripts/ — without it 'the rule' reverts to 20 fragments within a month); the render-reads-snapshots-only lint; the no-Godot-reference-in-Core gate; the rule-coverage test; the FORMULA/ROW/AUTHORED counting script; fixing the tag-definition <-> code param drift (burn damage_per_tick, chill slow_amount, haste speed_increase, empower damage_increase, weaken stat_reduction, stun stacking, missing conflicts_with); resolving the tier-hue conflict; hud-vfx-config.json + vfx-tables.json + vfx-laws.json so no timing, threshold or table literal lives in code.

20. 20. AUTHORED ASSET/ROW FLOOR — ~50 needs, ~150 artefacts (see customList). Small, bounded, and the only hand art the grammar cannot derive. Budget it explicitly as 150 items of work, not as '2.2% custom'.

21. 21. REFACTOR PROOFS — ~30 needs, and the way the library earns trust: CraftResultOverlay's hand-tuned constants become a T27 spec (which then also serves equip-landing, discovery, level-up and class select); the six minigames' duplicated judgment/heat/shake literals become T25/T24/T30 tables; three separate Label3D nameplate builders become T21; FxManager.FloatText becomes T18 with stacking and aggregation; SkillVfx legacy calls become T01/T11/T03 under the Sequencer; and the VfxLab Assembler/Scaffold/TubeMesh engine is promoted out of scripts/tools/ into the game path — the entire library is unreachable while the engine lives only in the Lab.


---

## 5. Attack == animation (see also MODULAR_VISUAL_THEORY.md §17, which is SHIPPED)

THE CONTRACT. An attack is not an animation that plays while a hitbox exists. It is ONE object — a SWEEP — whose time-parameterised scaffold is simultaneously what the renderer draws and what the collision test solves. Melee, thrust, slam, beam, ring, chain, dash and projectile are all the same object with a different carrier kind. "Never instant, never delayed" stops being a tuning goal and becomes unrepresentable to violate, because there is no second geometry that could be early or late.

=== THE SPLIT, AND THE WALL BETWEEN THE HALVES ===
HIT SCAFFOLD = SweepSpec (Game1.Core/Combat, pure C#, doubles, fixed tick, zero Godot types, zero budget, zero tessellation). Fields: Kind {arc, fan, beam, ring, point, chain, body}, Anchor {WORLD, ATTACKER, SELF}, Origin, FacingDeg, Reach, ArcDeg, Width, OffsetForward, BladeRadius, DurationMs (= ActiveMs), SweepDir (+-1), Ease, HeightGate (2.0 default, now DATA not glue), RehitIntervalMs, MaxTargets, TargetFilter, DamageContext. Its only discretisation is TIME: u = ease(1 - PhaseTimer/ActiveMs).
RENDER SCAFFOLD = VisualSpec -> Assembler -> Scaffold -> TubeMesh, compiled ONE-WAY by RenderScaffoldFor(SweepSpec, tags, archetype) — the FootprintFor of R1. Arc -> Gen.Arc with ~reveal(u) plus a blade beam ORIGIN->ARC-EDGE.Sample(u); ring -> Gen.Circle(R*u); beam -> Gen.Beam(reach*u); point -> point + LIVE-PATH trail. Its clock is the sim's u, never a Tween.
ENFORCEMENT, not etiquette: Game1.Core.csproj carries no Godot reference (the dependency arrow physically cannot point from hits to render); a grep gate fails the build on VfxBudget or Godot types inside Core, and on any _Process-driven clock feeding a carrier. Core needs Godot-free curve maths: SweepCurve lives in Core and the Lab's PolyCurve becomes an adapter over it from day one, or the renderer and the collision geometry stop being one thing.

=== Scaffold(t) ===
Frame(t) = origin + facing, re-read per tick under ATTACKER (turn-rate capped) or frozen at active-start under WORLD. DEFAULT IS WORLD for melee: it is today's certified semantics, it keeps exactly ONE Godot-derived position sample per sweep, and it leaves rollback and replay implementable. ATTACKER is opt-in per weapon profile, and if it ships, the sweep's full state (u, origin history, HitLedger) enters the determinism snapshot and RESOLUTE_BACKEND_CONTRACT section 3 gains the row. (Under ATTACKER, one Godot sample per swing becomes 10-22 — that is a decision that is cheap now and expensive later.)
Carriers = the subset of the derived AnchorField that carries a hit volume. arc: the leading-edge ray at theta(u) = facing + SweepDir*(-arc/2 + arc*u), from apex+offsetForward to reach, radius bladeRadius. fan: the rim-front at radius reach*u. beam: spine [origin, origin + reach*u*d], the TIP is what arrives. ring: rim at R*u. point: p(u) integrated per tick (LIVE-PATH under homing). chain: link k is a beam from contact_{k-1}.hitPoint to NODE_k, resolved AT CONTACT TIME. body: the owner's real hurtbox moving along the Godot-actuated path — the carrier reads the truth, so a terrain-stopped dash hits where the body actually is. Decorators carry hit=false. A sub-assembly bound AT CONTACT (splash ring, chain link) is a NESTED sweep started by the ContactEvent, recursion depth <= 3, same as the visual grammar.

=== CONTACT IS SOLVED, NOT SAMPLED — the correction that saves the whole feature ===
All three drafts mandated re-running CollidesArcCircle on the per-tick sub-sector. That is wrong, and it is wrong by a measurable amount: that function's edge-overlap branch builds capsules around edge rays of the FULL weapon radius, so the tested region is the sector Minkowski-summed with the target radius — an angular pad of +-asin(r_target/d) that GROWS as the target closes. Measured on the real code: unarmed vs a 0.4 hurtbox at 1.8 tiles contacts a dead-ahead target on tick 1 with the blade drawn at -20 degrees (4 ticks / 67 ms early); a 140-degree construct sweep leads by 44 degrees (127 ms); a T3 dragon by 10.9 ticks. At the 1.2-1.8 tile range melee actually happens, 6 to 8 of 11 bearings resolve on TICK ONE — the sweep degenerates into the instant hitbox it exists to replace, and the dagger becomes behaviourally indistinguishable from today. Worse, 93.7% of swept contacts would flow through the edge-ray branch, which the golden matrix (ArcDegrees 55 and 90 only) barely exercises: "we call the certified primitives" would be certification in a domain the sweep never visits.
RULING: SweptArcContact(origin, offsetForward, reach, bladeRadius, theta_prev, theta_now, hurtbox) -> (bool, u*, contactPoint, normal). Compute the target bearing beta and half-subtense alpha = asin(clamp((r_target + bladeRadius)/d, 0, 1)); the single contact angle is theta* = beta - sign(SweepDir)*alpha; hit iff theta* lies in [theta_prev, theta_now]. No bisection, no sqrt loop, no per-tick shape test, exactly one contact per target, u* analytic, contactPoint = closest point on the blade segment. Linear and radial carriers get the same closed-form treatment (beam: tip-arrival gate with a u=0 apexOffset test so a body-hugging target is not skipped; ring: annulus band; point: capsule [p(u_prev), p(u_now)], which also fixes projectile tunnelling).
CollidesArcCircle, CollidesLineCircle and CollidesRectCircle stay BYTE-UNTOUCHED for the instant limit case, so Hitbox_Matrix_WorldPos_And_Flow_MatchPython and Projectiles_MatchPython remain green. The sweep is additive. Any "cleanup" that edits those functions instead of adding beside them breaks certification.
And the pad becomes VISIBLE instead of emergent: the blade is drawn with half-width bladeRadius and the target's contact circle is drawn in the T61 overlay, shipped in the same commit. The honesty invariant is then a NUMBER, asserted per contact: HONESTY_LEAD = |theta(u*) - beta| <= the target's angular radius, for every profile at d in {0.8, 1.2, 1.8, 3.0}. That replaces the unfalsifiable "the wedge you see IS the sector that was tested".

=== ContactEvent (additive to CombatEvents.cs) ===
record ContactEvent(long Tick, string SweepId, string AttackerId, string TargetId, string CarrierId, string HitGroup, int HitIndex, double SampleU, (double X, double Y, double Z) ContactPoint, (double X, double Y, double Z) ContactNormal, (double X, double Y, double Z) Tangent, string Kind, string Phase, string[] Tags, Dictionary<string, object?> DamageContext).
ContactPoint and ContactNormal are a PREREQUISITE, not a later payload: today HitEvent.hitPosition is set to the hurtbox centre (HitboxSystem.cs:155), so every AT CONTACT decorator, knockback direction and impact flash would spawn 0.4-0.8 tiles past where the blade is, and a geometrically perfect sweep would still look wrong. They ship in the same change.
Core stays the combat authority. SweepSystem.Update(dtMs, hurtboxes) -> List<ContactEvent> -> ContactResolver, which calls the CERTIFIED functions with identical arguments and geometry tags stripped: player melee -> TagAttackOrchestrator.PlayerAttackEnemyWithTags(target, tags minus geometry + ["single"], {baseDamage, hitIndex}); skill -> EffectExecutor.ExecuteEffect(ch, target, tags minus geometry, {_hitIndex}, [target]); enemy -> EnemyAttackResolver.Resolve. DamageComposition, DefenseReduction, CritChance, crit-last ordering, enchants, lifesteal, EXP and loot are untouched. The sweep decides only WHEN and WHETHER a contact exists. hitPoint and normal are visual payload Core ignores. Contacts are resolved IN THE EMITTING TICK, or the multiplier is snapshotted into DamageContext — EnemyAttackResolver reads live AttackPendingData which is nulled at idle, so a deferred resolve silently applies damage_multiplier 1.0. That rule is a test.
HitLedger keyed (targetId, hitGroup): all carriers of one macro (wedge = arc + 2 radial beams + fan surface) share a hitGroup, so one hit per swing per target (today's HitsThisSwing). Echo copies and chain links are distinct hitGroups. RehitIntervalMs (0 = once) REPLACES melee Piercing — today HitboxSystem.cs:149 lets a pierce-tagged melee attack resolve a FULL certified hit every tick, so a 22-tick hammer sweep is 22 resolutions at 60 Hz and 11 at 30 Hz and the headless trainer sees half the damage of the game. Definition.Piercing survives for projectile-death semantics only. Test: pierce-tagged melee damage identical at 30 and 60 Hz.
A target is added to the ledger ONLY when a contact is actually RESOLVED. Today the height gate is applied in Godot glue (CombatWorld.cs:1294-1302) AFTER Hits.Add, so a target failing the gate is burned for the whole swing — one spurious consumption per swing today, 10-22 chances per swing under a sweep. HeightGate moves into the test as SweepSpec data.

=== DURATION AND REACH — derived, no content JSON touched ===
Player melee: profile = CombatGen.WeaponProfiles[weaponType] (shape, arcDeg, windup, active, recovery); speedFactor = 1/max(0.3, attackSpeed); phases = profile x speedFactor; reach = item range; offsetForward 0.8; bladeRadius per weaponType from sweep-config.json. Tier changes NO timing.
Enemy: AttackProfileGenerator template x tierRangeMult (1/1.15/1.3/1.5) x behaviour mults -> StartPhasedAttack x 1/attackSpeed x tierSpeed; reach = AttackRadius; apexOffset = visualSize*0.6; shape arc -> angular, circle -> ring, cone -> fan.
Skills: geometry params from tag-definitions.JSON; activeMs = clamp(reach / propagationSpeed[kind] * 1000, minMs, maxMs) with propagation speeds (ring 12 t/s, beam 30 t/s, fan 20 t/s, angular 360 deg/s) in sweep-config as SYSTEM configuration; windup from a castMs-by-tier table; modulators fast/slow x0.7/x1.4; `instant` => activeMs = one tick, the explicit legacy escape hatch a designer can choose per skill.
Projectile: duration = max_range/speed; splash = nested ring at contact; bow = a windup-only sweep that spawns the point carrier at active-start.
LATENCY — and the correction that keeps balance. A naive sweep adds active*u_centre to every centred hit and will read as input lag. But the proposed re-split constant is wrong by 2-6x: measured u_centre (fraction of active elapsed before a dead-ahead target is contacted) is unarmed 0.100, sword_1h 0.083, dagger 0.125, hammer_2h 0.227 — not 0.5. Applying 0.5 would make attacks land 64-98 ms EARLIER than today's certified baseline: a balance break AND a fairness break, in the opposite direction from the one the rule was written to prevent. RULING: keep the re-split, kill the constant. windup' = max(60 ms, windup - active * u_centre(profile)), with u_centre computed in the SAME closed form as the contact solver at a nominal engagement distance, written into sweep-config.json, and a test that recomputes it and fails on drift. Golden: a stationary centred target's first-contact tick equals today's active-start tick within one tick, for every WeaponProfile. Net effect on the hammer: still 600 ms to centre, but the player now SEES 360 ms of blade travel instead of a 600 ms static pose.

=== ENEMY TELEGRAPH = THE SWEEP ===
WINDUP renders the SAME SweepSpec at u=0 with a faint full-footprint ghost ramped by WindupProgress — "a tell, never a betrayal" by construction, for player and enemy alike. ACTIVE sweeps. Contact routes to EnemyAttackResolver. The distance-only check at CombatWorld.cs:1390 is deleted. The START gate at CombatWorld.cs:1383 — a hardcoded `DistanceTo(playerSim) <= 1.5` — is ALSO changed, to `<= rt.AttackRadius + rt.HurtboxRadius`; every draft deleted the resolve check and left the start gate, which would have shipped the fan and ring carriers as dead code, because AttackRadius reaches 3.0 (dragon breath) and no cone attack can currently start. Start gate and contact geometry read the same number. Special abilities leap/charge/pounce become body sweeps; howl/eruption become ring sweeps.
This is a deliberate DIFFICULTY CHANGE: today's check has no arc test and never consults Invulnerable, so enemies become dodgeable and telegraphs become honest. Tune it through sweep-config and AttackProfileGenerator arcs after playtest — never by editing hostiles JSON, never by touching a damage formula.
HONESTY IS CAMERA-DEPENDENT. A ground-projected telegraph is unreadable at FirstFov and occluded whenever the SpringArm pulls into a canopy. groundVisibility is therefore a required input (R17), and T51's screen-space projected outline is the fallback rung — not polish, but the failure mode of the fairness contract itself.
AND IT IS BUDGET-DEPENDENT. VfxBudget's top priority is PlayerTell and it still passes through ReserveImpl, so under load the enemy telegraph can be refused while the hit still lands. Priority.Critical is added: it bypasses reservation and is accounted post-hoc, so the budget still sees the cost and can never refuse it. The player strike root and the enemy telegraph root reserve there; decorators and echoes stay on the symmetric ladder.

=== DETERMINISM ON THE FIXED TICK ===
Frozen tick order, identical in game and headless: (1) decisions; (2) movement actuation; (3) ALL hurtbox poses refreshed in ONE pass; (4) attack phase machines advance by TickMs, active-start spawns sweeps; (5) SweepSystem.Step emits ContactEvents ordered by (u*, hurtbox insertion order); (6) contacts resolved this tick; (7) SweepSnapshot ring published for render and obs.
Step 3 is a BUG FIX, not bookkeeping: today the player hurtbox is updated at CombatWorld.cs:1275, the contact test runs at :1292, and enemy hurtboxes are updated at :1406 — inside the enemy loop, AFTER. The player's hitbox is tested against last tick's enemy positions, an asymmetric stale-geometry lag inside a single node. Fixing it silently changes every contact tick, so it happens BEFORE any sweep golden is pinned.
project.godot has NO [physics] section at all — no tick rate, no engine pinned, despite the foundry contract assuming Jolt. Add `[physics] common/physics_ticks_per_second = 60` plus the engine selection, pin ProcessPhysicsPriority so PlayerController runs before CombatWorld, and boot-assert Engine.PhysicsTicksPerSecond == SimClock.Hz. Also extract SimStepper.Step(actions) so the headless host runs the identical sequence rather than a similar one.
Determinism guarantees: same seed + same action log => bit-identical ContactLog on the same platform. No RNG in the sweep (crit and loot stay in the orchestrator's seeded PythonRandom). No wall clock. Single-threaded by rule (the ledger's only historical jitter was async). Analytic u* means results are FPS-independent; at 30 or 120 Hz the contact SET and ORDER are preserved and only the contact TIME quantises. Replay = action log + ContactLog, and the renderer can replay from the log alone because every visual is a function of (SweepSpec, u).
HIT-STOP IS RENDER-ONLY. The two drafts contradicted each other and the mechanical version is self-defeating: while your blade's clock is frozen the world keeps ticking, so a target can walk into a stationary armed blade — hit-stop would become a damage source and would violate "only the front hurts". Hit-stop replays the SweepSnapshot ring slower and never touches the sim clock, never Engine.TimeScale. Stun during ACTIVE gets its own verb, CancelSweep, so one clock never has two pausers with incompatible resume semantics.
BOTH OPERANDS ARE VISUAL. Enemies.cs:81 HurtboxRadius = max(0.4, VisualSize*0.4) is a circle; BillboardCube.cs:21 renders a BoxMesh with half-width 0.5 and plan-corner 0.707. Corner-on, the blade passes through ~0.3 tiles of silhouette with no contact. Today's 160 ms static footprint hides that; a sweep pins contact to one frame and makes it the most visible thing on screen. RULING: HurtboxRadius = VisualSize * 0.5 with the 0.4 floor removed, or the body becomes a cylinder — one of the two, pinned by a test HurtboxRadius_MatchesRenderedSilhouette over every enemy definition, BEFORE any sweep lands.
AIM-SNAP IS CAPPED. CombatWorld.cs:1134-1139 sets facing from the enemy's centre before StartAttack, so a clicked target is perfectly centred and (with the pad) resolves on tick 1 essentially always — the skill-expression argument would apply only to incidental targets. The swing faces the CLICK RAY, with at most 10 degrees of assist yaw, capped so it can never rotate onto a target the footprint did not show.
I-FRAMES ARE NOT CLAIMED YET. Hurtbox.Invulnerable is declared and read in Core and assigned nowhere in the Godot build, and no dodge exists there. Every "i-frames become real" sentence is struck from the contract until dodge lands (Rollout Phase 6); the test for it is written now and marked skipped.
PYTHON PARITY IS DECLARED, NOT ASSUMED. Python has no sweep and hitbox_system.py steps on the Pygame RENDER clock, so it is itself frame-rate dependent and "bit-identical to Python" is undefined for any time-parameterised test. RULING: Godot combat timing is a SUPERSET; parity is claimed and tested only at the instant one-tick limit, where the existing goldens live. Sweep goldens are C#-authored (sweep_contacts.json). If the 2D game is ever brought along, it gets the same additive Swept field and dump_databases.py gains swept cases — a separate decision, not a blocker.
FEEL TUNING IS BLOCKED UNTIL THE WEAPON MAPPER LANDS. CombatWorld.cs:1311 still hardcodes baseDamage 10.0 and tags ["physical"], and the player always swings _unarmed. No sweep can be tuned against real weapon numbers until subtype -> WeaponProfiles is wired. That is Phase 1, not Phase 4.

=== INVARIANTS (each is a test, not a hope) ===
I1 ONE GEOMETRY, MEASURED. The renderer draws Sweep.Sample(u); HONESTY_LEAD <= the target's angular radius, asserted per contact across all profiles and distances.
I2 MONOTONE. Carriers arm only during ACTIVE. A body that steps in behind the front after it passed is never hit; a body ahead of the front is hit when the front arrives.
I3 TELEGRAPH SUBSET OF FOOTPRINT, AND VISIBLE. Windup renders the same field at u=0; if groundVisibility is below threshold the tell rebinds to screen space (T51).
I4 LIMIT PARITY. As ActiveMs approaches one tick, the union of swept volumes equals today's static footprint and the ledger equals HitsThisSwing — action_combat.json goldens stay green.
I5 CORE AUTHORITY. Godot never reads or writes damage. Every contact resolves through the certified pipeline, in the emitting tick.
I6 DETERMINISM. Fixed dtMs, integer tick, analytic u*, contacts ordered by (u*, insertion), no RNG, no wall clock, single-threaded.
I7 THE TELL IS NEVER REFUSABLE. Priority.Critical for the strike root and the enemy telegraph root; everything else degrades symmetrically.
I8 BOTH OPERANDS MATCH. Hurtbox radius equals the rendered silhouette half-width within epsilon, for every definition.
I9 RENDER READS SNAPSHOTS ONLY. Enforced by lint, not by comment — at 144 Hz someone will otherwise animate the blade in _Process with its own clock and recreate the exact bug this contract exists to kill.

---

## 6. Rollout

Note the gate: **M0's three measurements come before any infrastructure spend**, and Phase 0 is ~20 lines.

1. M0 — THE THREE MEASUREMENTS (one week, gates all infrastructure spend). No binder, Sequencer, decorator-port or budget rework is authorized until these three numbers exist. M1 ROW COVERAGE: a test that loads every skill in skills-skills-1.JSON, every item in items.JSON/*, every enemy in hostiles-1.JSON and every AttackDefinition, resolves every row lookup the grammar needs, and fails the build on a miss. It fails TODAY on 29/30 skills for geometry and 30/30 for element — that failure IS the scope discovery, and it costs an afternoon instead of six weeks. PASS = the test exists and reports a number; there is no failing-is-bad here, only not-knowing-is-bad. M2 HOLD-OUT BOUNDEDNESS: 35-40 needs deliberately excluded from the catalog (dungeon run states, fishing stages, vendor UI, death/respawn, fast travel, loot containers, weather transitions) expressed by ONE author using only the 72 templates plus declared axes; count templates that must be added. PRE-REGISTERED THRESHOLD: <5 new = bounded, ship the claim; 5-15 = bounded-ish, publish the growth rate honestly; >15 = it is a catalog index and not a grammar, and the plan says so in the doc. M3 SWEEP HONESTY: compute HONESTY_LEAD for every WeaponProfile and enemy archetype at d in {0.8, 1.2, 1.8, 3.0} under the analytic solver and under the old primitive, side by side. PASS = analytic lead <= the target's angular radius everywhere; the old-primitive column is kept in the doc as the reason the solver exists.

2. PHASE 0 — THE HUE ROW, SHIPPED (~20 lines of code, days). Move the 9-entry literal out of SkillVfx.cs:16-24 into visual-rows.json with all 13 damage_type keys (canonical `frost`, alias `ice`, plus slashing/piercing/crushing/energy/chaos), each row carrying hue AND the R16 shape channel. Make ColorFor an argmax over row priority, not first-match. Point visual-config.JSON damageNumbers.typeColors at the same file. Add the T59 unknown-row marker. Add a test asserting every damage_type in tag-definitions.JSON resolves in both languages. EXIT: the programme's most-cited prerequisite stops being a promise and becomes shipped data, and the catalog makes its first honest ROW claim.

3. PHASE 1 — GROUND TRUTH (no new visuals, all additive, all testable). Hoist every hurtbox pose into one pass at the top of _PhysicsProcess (fixing the player-tested-against-stale-enemies bug at CombatWorld.cs:1275 vs :1406). Pin ProcessPhysicsPriority. Add [physics] physics_ticks_per_second = 60 + the engine selection to project.godot (there is no [physics] section today) and a boot assert. Add Priority.Critical to VfxBudget. Set HurtboxRadius = VisualSize*0.5 (or cylinder bodies) + the silhouette-parity test. Add ContactPoint/ContactNormal/Tangent to HitEvent and re-anchor the flash, punch and float text there. ~~Wire the weapon-profile mapper (subtype -> WeaponProfiles, real baseDamage and tags, replacing the hardcoded unarmed/10).~~ Change the enemy start gate from 1.5 to AttackRadius + HurtboxRadius. EXIT: all existing goldens green; the silhouette test green; the tick order pinned BEFORE any sweep golden is written.
   STATUS (2026-10-03, weapon integration build, `docs/WEAPON_INTEGRATION_SPEC.md`): the mapper is done here for arc, timing and reach -- every player swing compiles from the equipped weapon's subtype through `PlayerStrikes.ForClass` (the WeaponProfiles row plus the wired Radius column), and the click gate is derived from the same strike (`WEAPON_PROFILES=0` swings today's bare-hand row for A/B). "Real baseDamage and tags" is NOT done: the swing still uses 10 + weapon damage and the item's effect tags as before, and that is owner decision O4 in the spec's section 12.

4. PHASE 2 — CORE SWEEP + THE PROOF OF CONCEPT. Add Combat/Sweep/{SweepDefinition, ActiveSweep, SweepCurve, Carrier, HitLedger, ContactEvent, ContactLog, SweepSystem, ContactResolver, SweptArcContact}, pure C#, angular kind first. Add SimClock, ActiveProgress on AttackStateMachine and EnemyRuntime, sweep-config.json, HitboxSystem.RemoveByOwner, and the Swept nullable field (null = today's byte-identical path). THE POC, which gates everything after it: SweepTests.UnarmedArc_IsHonest_Deterministic_And_UnionEqualsFootprint — attacker at origin facing 0, unarmed profile (arc 50, reach 1.8, offset 0.8, active 160 ms), 60 Hz; five stationary 0.4-radius dummies at bearings -35, -10, 0, +10, +35 at 1.5 tiles; one mover crossing BEHIND the blade; a second run with the attacker strafing at 1 tile/s. PASS requires all four: (a) two identical runs produce bit-identical ContactLogs (tick, target, u*, contactPoint), and a 120 Hz run produces the same target set and order with contact times within one 60 Hz tick; (b) UNION INVARIANT — the static-target contact SET equals the whole-footprint contact set, with order by blade arrival (balance unchanged for stationary targets, and the symmetric difference is printed, not assumed); (c) HONESTY — every contact satisfies HONESTY_LEAD <= the target's angular radius, the behind-the-blade mover records zero contacts, and the trailing-edge dummy is hit on the expiring tick (the sweep must test at u=1 before removal, or the trailing edge of every arc is unreachable); (d) ActionCombatTests still green. FAIL = any golden drift, any non-identical log, any contact violating (c). IN THE SAME COMMIT, the in-engine half: the T61 debug overlay drawing the per-tick sub-sector, the blade at half-width bladeRadius, the target contact circles and the contact point — swing at a dummy while strafing and the hit must land the tick the blade visibly crosses it. If the overlay ships at the end instead of here, the honesty claim is unfalsifiable for the whole build.

5. PHASE 3 — PLAYER MELEE, ONE WEAPON, BEHIND SWEEP_HITS=1. CombatWorld starts a sweep at active instead of SpawnHitbox; contacts route to the player ContactResolver calling PlayerAttackEnemyWithTags unchanged. SweepRenderer on the Lab scaffold engine: telegraph ghost at u=0 during windup, revealed ARC-EDGE + blade ray during active, tau afterimage echo during recovery, T03 bound AT CONTACT. ViewModelHands pivot = theta(u), replacing the 0.12+0.22 s tween. Retire the StartAttack-time SkillVfx.Wedge, which today fires 200 ms BEFORE the hitbox exists with a half-angle and range that do not even match the hitbox. EXIT: POC green, eye check green, grep gate confirms no VfxBudget or Godot type in Core.

6. PHASE 4 — ALL WEAPONS. Read the equipped weapon through the Phase 1 mapper for all 10 profiles; sweep-config gives kind overrides (spear -> line thrust), SweepDir alternation by combo parity, and per-archetype RENDER defaults (ribbon width, echo, tau — never hit geometry). u_centre computed per profile and pinned. EXIT: a parametrised test over all 10 profiles asserting the union invariant, honesty and determinism; DataLoader_WeaponAttacks_MatchPython green; the re-split golden (first-contact tick equals today's active-start tick within one tick) green for every profile.

7. PHASE 5 — ENEMY ATTACKS. StartPhasedAttack builds the sweep (shape, radius, arcDeg, active ms, AttackAnimAngle frozen at windup start); the ground telegraph scaffold replaces the tint-only tell; contact routes to EnemyAttackResolver; the distance-only resolve check is deleted; LungeEnemy body offset is driven by u instead of tweened after the damage already resolved. Ship T51's groundVisibility fallback IN THIS PHASE — an enemy telegraph that only works in third person is not a telegraph. EXIT: the headless full-fight integration test (spawn -> UpdateAi -> telegraph -> sweep -> ContactEvent -> resolve -> player damage) reproducible across seeds 1, 2, 1; the difficulty delta measured with the crux-foundry battery and re-tuned through config only.

8. PHASE 6 — DODGE, I-FRAMES, GUARD. Port player_actions.py, assign Hurtbox.Invulnerable per tick (it is assigned nowhere today), then make guard a contact-time rule using the contact normal (block succeeds iff guard is up at contact and the normal lies inside the ~120-degree guard arc; parry iff guard was raised within the window). Keep the 75% cap and the shield math untouched. EXIT: goldens for block-in-arc, block-out-of-arc, parry-in-window and parry-late against arc, line and ring fronts; and only now does the i-frame sentence go back into the contract.

9. PHASE 7 — PROJECTILES. Instantiate ProjectileSystem (it is never instantiated in scripts/ today); bow spawns the point carrier at active-start; the per-tick capsule replaces the point overlap; aoe_on_hit becomes a nested ring sweep; homing reads the target pose at tick. EXIT: Projectiles_MatchPython green on the legacy path, plus a tunnelling test (60 tiles/s arrow vs 0.7 combined radius at 60 Hz) that FAILS under legacy and PASSES under swept.

10. PHASE 8 — SKILLS (blocked on Open Fork 1). Split EffectExecutor into PlanSweep(tags, params) -> SweepSpec and ResolveContact(contact); geometry tags map to kinds; cast windup from config; per-geometry feature flags so the instant path remains the documented fallback and `instant` stays available per skill. EXIT: a parity test proving that with sweep_ms = 0 every geometry reproduces TargetFinder's target SET for stationary fixtures — only order and timing change, so skill balance is provably identical.

11. PHASE 9 — BUDGET, DEGRADATION AND THE VERIFICATION GATE. Price sweep assemblies; enemy telegraph and player strike roots at Priority.Critical; the symmetric ladder replaces append-time truncation; the flash governor (R18) lands with the >3 Hz concurrency cap and the reducedMotion tier. Then wire T60: the G1_SHOT harness captures every template at fixed u, seed and light; the perceptual pass asserts telegraph-vs-ground contrast, adjacent element separation and label contrast; the degradation pass re-captures at every rung and asserts the tell still clears the floor. EXIT: determinism is a test, not a claim.

12. PHASE 10 — THE TEMPLATE PROGRAMME PROPER (runs in parallel from Phase 1 onward, gated only by M0). Improvements 1-4 first (rows, live-state, Sequencer, binders), then 6-10, then the new-domain templates T48-T66 in the order the improvements unblock them. Refactor proofs (Improvement 21) are interleaved as each template lands, so the library earns trust by DELETING hand-tuned code with zero visual regression rather than by adding a parallel system.

13. PHASE 11 — FOUNDRY SURFACE + DOC CLOSE-OUT. Expose ActiveSweep (phase, u, carriers, footprint, timeToActive/End) through the queryable state surface; add the obs-encoder features (bearing to blade, ticks-to-arrival at my bearing, radius, SweepDir — the learnable tell); fitness reads ContactLog; the determinism self-check is ContactLog hash equality for seeds 1, 2, 1; replay renders from the log alone at any FPS. Remove the flags, pin sweep_contacts.json. Write MODULAR_VISUAL_THEORY section 17 (this contract) and section 18 (the 19 rule families and the cost labels), mark ROADMAP 1.5/2.3/2.4 sweep-delivered, add the RESOLUTE_BACKEND_CONTRACT row for kernel-owned sweep contact resolution, and record every Open Fork below with its ruling or its owner.


---

## 7. Principles

- P1 TWO AXES, ALWAYS. Every need is indexed by (subject domain x surface x cross-cutter). A net cast along one axis cannot catch a category orthogonal to it — camera, document and capture were empty columns, and emptiness in a matrix is mechanically detectable where emptiness in a list is invisible.

- P2 ABSENCE MUST BE DECLARED. A wide net is only verifiable if 'we decided no' is distinguishable from 'we forgot'. Everything out of scope goes in the RESERVED register with one line of reason.

- P3 COST LABELS, NOT METHOD LABELS. FORMULA (expression + field path), ROW (key enum + cardinality), AUTHORED. A claim that can name neither an expression and a path nor an enum and a count is AUTHORED, whatever it calls itself. 'Deterministic given a table I have not written' is a promise, not a method.

- P4 THE ROWS ARE THE PRODUCT; THE GRAMMAR IS ONLY THE DELIVERY MECHANISM. ~155 rows over closed vocabularies buy roughly 55% of the game's visuals at zero per-instance cost. That is the real claim, and it survives contact with the content.

- P5 ONE LAW PER AXIS. A second constant on the same axis is a bug, not a variation. Enforced by a lint that forbids any numeric literal multiplying or adding to a variable named tier, rarity, rarityIdx, stacks or band. Without the lint the rule reverts to twenty fragments within a month — it already did once.

- P6 EVERY SEMANTIC CARRIES TWO CHANNELS. Hue plus one of shape, motion signature, or period. Nine semantic systems were colour-only; the fix costs one JSON column and a lint, and it makes the authored glyph floor load-bearing instead of decorative.

- P7 FREQUENCY IS NOT AN INTENSITY AXIS. Urgency rides radius and alpha ramp, which is the honest progress channel anyway. Pulsing above 3 Hz is governed globally, and the most-used element in the game was specified at 10-14 Hz.

- P8 THE HONESTY INVARIANT IS A NUMBER, NOT AN ASSERTION. 'The visual is the hitbox' must be stated as a measurable lead angle and tested per contact, or it is decoration on a claim that was false by 20-44 degrees.

- P9 CERTIFICATION DOES NOT TRANSFER ACROSS REGIMES. Reusing a golden-pinned primitive in a domain its goldens never exercise is not certification. Measure which branch decides the outcome before leaning on a test.

- P10 BOTH OPERANDS OF AN INTERSECTION ARE VISUAL. Auditing the blade and never the body it strikes leaves a silhouette mismatch that the old static footprint hid and a sweep makes unmissable.

- P11 RENDER READS THE SIM; THE SIM NEVER READS RENDER. Enforced structurally (no engine reference in the kernel) and by lint (no independent clock feeding a carrier), because a comment will not survive the first 144 Hz smoothness request.

- P12 THE TELL IS NEVER REFUSABLE. A budget that can drop the telegraph under load has deleted the fairness argument the whole programme rests on. Everything else degrades symmetrically; the root always draws and always hits.

- P13 A TELL MUST BE VISIBLE FROM THE ACTUAL CAMERA. Telegraph-is-a-subset-of-footprint can be perfectly true and perfectly invisible in first person or behind a canopy. Camera visibility is a required modulator input, not a polish item.

- P14 A MISS MUST BE VISIBLE. A missing row renders a marked failure, never a plausible default. Silent defaulting is exactly what let a mis-keyed hue table survive in shipped code, and it is what will rot the dictionary after it is written.

- P15 A BUILD LINT CANNOT COVER A RUNTIME-INVENTED VOCABULARY. In a game whose content is generated at runtime, the lint and the runtime fallback are two different obligations, and the doc must say so where the lint is proposed.

- P16 BOUNDEDNESS IS MEASURED, NOT ASSERTED. Pre-register the hold-out threshold before running it. Ten parallel authors can produce zero cross-domain reuse by construction, so a post-hoc textual merge proves nothing about whether the library closes.

- P17 AN ENUMERATED PRESET LIST IS THE TELL THAT N TEMPLATES SHARE ONE HEADING. Split anything a continuous parameter or a two-value enum cannot produce, and report the honest post-split count. Splitting T13's seven presets revealed three real scaffolds — the analysis is worth more than the number.

- P18 DERIVE FROM WHAT THE CONTENT ACTUALLY CARRIES. Thirty skills carry ten effect verbs and four targets, and almost no geometry or element tags. Deriving from the tag DICTIONARY instead of the tag DATA produced a domain of unfounded claims. The content JSON is sacred; the rules bend to it.

- P19 THE CHEAP MEASUREMENT COMES BEFORE THE EXPENSIVE BUILD. An afternoon of row-coverage testing and one session of hold-out work retire the two load-bearing unmeasured claims in this plan. Spending six weeks of infrastructure first is how the discovery arrives in the worst possible place.

- P20 SOLE-CHANNEL FEEDBACK CHANGES PRIORITY, NOT JUST POLISH. With no audio shipped, the visual carries 100% of hit confirm, refusal, low HP, cooldown-ready and the refining beat. A rhythm minigame whose beat is a stubbed PlayHitSfx makes its ghost-beat grid a PlayerTell, not decoration.


---

## 8. Open forks

- FORK 1 (BLOCKING, designer ruling required before Rollout Phase 8) — WHERE DOES SKILL GEOMETRY COME FROM? R1 has no input: 29 of 30 shipped skills carry no geometry tag and 0 carry an element tag; what they carry is effect.type (10 verbs) and effect.target (self on 24 of 30). Options: (i) DERIVE from effect.type x effect.target (devastate+area -> circle, pierce -> beam, quicken/empower/fortify/regenerate+self -> aura, restore+self -> pillar) — zero content edits, covers 30/30 today, consistent with the sacred boundary; (ii) ADD a geometry field to Skills/skills-skills-1.JSON — a content-JSON change the project has declared off limits, so it needs written approval as a schema addition; (iii) RULE that HitboxDefinition is the only geometry source and self-buff skills get aura templates, never strike templates. Until one is chosen, all 40 Skills needs are marked UNFOUNDED rather than 11 DET / 29 TM. My recommendation: (i), with (iii) as the combat-side corollary.

- FORK 2 — IS AUDIO SHIPPING? Zero .ogg/.wav/.mp3 files exist; the only audio reference in the codebase is a stubbed PlayHitSfx in a rhythm minigame. If the answer is no, a soleChannel flag is added and every FEEDBACK-class need is audited for legibility without sound, starting with Refining (its beat must be carried entirely by the ghost-beat grid and metronome ring, which reclassifies them as PlayerTell). Need 9.37 is retitled to 'AmbientClock (infrastructure)' either way, because its audio-sync title has been masking this question.

- FORK 3 — ATTACKER vs WORLD anchor as the melee default. WORLD is today's semantics, one Godot position sample per sweep, rollback-implementable. ATTACKER is what 'the blade is attached to my hands' means and multiplies the nondeterministic surface by the active tick count (10-22 samples per swing) on a build that has not pinned its physics. Shipping as WORLD default, ATTACKER opt-in per profile. The fork is whether the designer wants the strafing-drag feel enough to pay the determinism and rollback cost, and it is cheap to decide now and expensive to reverse later.

- FORK 4 — MECHANICAL HIT-STOP. Ruled render-only (snapshot replay) because a frozen armed blade becomes a damage source and because it would alter foundry fitness. If the designer wants mechanical bite, the only safe form is freezing the WHOLE tick (all sweeps, all movement), never one sweep's clock. Open because it is a feel decision, not a correctness one.

- FORK 5 — DOES THE 2D PYGAME GAME COME ALONG? Declared today as: Godot combat timing is a superset; parity is claimed only at the instant limit; sweeps get C#-authored goldens. Bringing the 2D sim along means the same additive Swept field in hitbox_system.py plus swept cases in dump_databases.py — and its own frame-rate dependence fixed first, since it steps on the render clock.

- FORK 6 — AIM-SNAP. Capped at 10 degrees of assist yaw in this plan, because uncapped centre-snapping makes the sweep theatre for exactly the target the player aimed at. The alternative is to keep full snap and stop claiming sweeps add positional skill expression to targeted attacks. One or the other, stated in the doc.

- FORK 7 — ENEMY DIFFICULTY REBALANCE. Promoting enemy melee to real swept arcs with i-frames honoured makes fights measurably easier for a skilled player, and the existing balance (including the LCK 0.12 retune) was tuned against a distance-only check with no arc test. Re-run the crux-foundry battery and tune via config and windup only. The fork is how much of the difficulty delta the designer wants back.

- FORK 8 — COLOURBLIND PALETTE VARIANTS. R16 gives every semantic a second non-hue channel, which is the structural fix. Full protan/deutan/tritan palette swaps are a further step that costs one more column per row plus a validator. Ship R16 now; decide the palette variants after the T60 perceptual gate can measure them.

- FORK 9 — THE SPRITE FLOOR. Bodies stay PNG/sprite-based and silhouettes remain the authored shape channel the grammar cannot derive. Whether 3D body accretion is ever unparked (every enemy is one BillboardCube today) changes T05/T06/T36 and the R12 synthetic-field rules substantially. Not a pre-release decision, but the schema should leave room.

- FORK 10 — TRAINER TICK RATE. The plan pins 60 Hz for the game and asserts set-and-order invariance at 30 and 120. If the foundry runs at 30 for throughput, every sweep golden is generated at both rates and the 3-tick floor is expressed in milliseconds, not ticks. Cheap if decided now.

- FORK 11 — IS CARTOGRAPHY INSIDE THE GRAMMAR? T52/T53 bring MapPage's hillshade, label ladder and de-collision under R10 rows so the map and the world cannot disagree. The alternative is to declare the map CHROME like the book's frames. I recommend inside, because tier -> label weight and chunkType -> fill are the purest row problems in the game — but it is real work and the designer may prefer to spend it elsewhere.

- FORK 12 — MACRO_EVENT AUTHORING. The (WES domain x tone) table is declared authored and has never been written, and thread_stage is now also a catalogued world-wide modulator (D16) independent of it. Either the table gets authored or macro events degrade to thread_stage modulation of existing templates. Designer's call on whether village-scale set pieces are a pre-release feature at all.

- FORK 13 — ROLLBACK / NETCODE POSTURE. The HitLedger is stateful across ticks, so any future rollback must re-simulate a sweep with corrected positions and restore its per-sweep hit set. Nothing in the plan forecloses it, but ATTACKER anchoring (Fork 3) makes it substantially harder. Worth a one-line position in RESOLUTE_BACKEND_CONTRACT now rather than a rewrite later.

- FORK 14 — WHAT COUNTS AS 'LESS ACCURATE THAN TODAY'. Today's static footprint is a superset in time; the sweep is a subset in time and (via the target-radius pad) a superset in space. The POC prints the symmetric difference rather than assuming it away. The fork is whether the designer accepts a set difference at all, or wants the sweep constrained to a strict subset of today's hits — which would change the balance argument from 'unchanged for stationary targets' to 'strictly weaker'.
