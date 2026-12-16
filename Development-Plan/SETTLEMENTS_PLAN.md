# Settlements — Implementation Plan (FINAL)

**Status:** 2026-09-23 · **FINAL, implementation-ready** · no code yet. Road revamp and economy areas
defined 2026-09-23.

**Companion to** `ECONOMY_IMPLEMENTATION_PLAN.md` (FINAL). The economy depends on this plan for
settlement ranks, shop buildings and shopkeepers. The build order for both plans is in economy plan §12;
the task detail for S0–S3 is in §10 here.

**Grounding:**

- **Source.** A code recon of the active Godot game, re-verified on 2026-09-23.
- **Paths** are relative to `Game-1-Godot/` unless prefixed `modular:` (= `Game-1-modular/`).
- **Line numbers match the current working tree.**

**What this plan is for.** Settlements have one job now: **hold their space.**

- **Real and final:** placement, footprint, layout, collision, masks, doors, streets and NPC logic.
- **Placeholder, and plug and play (§4):** visuals and NPC bodies. They will be redone later and must
  swap in without touching anything else.

---

## 0. Why, and what changes

**The economy needs three things settlements don't provide today:**

- settlements that follow the address: a Capital per nation, a City per region, a Town per province,
  a Village per district;
- buildings that are shops;
- shopkeepers standing at them.

**Today's world is villages everywhere:**

- of 284 settlements, only 26 are large and 5 are fortresses;
- they are rolled by danger;
- laid out as unsorted boxes;
- populated by static capsules.

**This plan replaces all of that, in four parts:**

1. **Placement by address.** One seat per address unit, where the land allows (§2).
2. **Layout.** Walls with gates where the roads arrive, squares, streets, and typed buildings facing the
   streets. Large settlements look large (§3).
3. **Plug-and-play visuals.** Placeholder blocks behind a renderer interface (§4).
4. **People.** Role-based NPCs with homes, work spots and daily routines, on placeholder bodies behind a
   body interface (§6).

---

## 1. What exists today (recon)

| Area | Today | Why it is a problem |
|---|---|---|
| **Placement** | `VillageGenerator`: 2,500 candidates, tier rolled from danger, Manhattan spacing 8 (`VillageGenerator.cs:107-146, 196-259`). Godot keeps ~284 after terrain gates (`WorldBootstrap.ThinVillages`, `:562-665`). | No hierarchy; no Capitals or Cities; tier ≠ importance |
| **Record** | Anchor is the north-west corner, not the centre. Stores the nation *name* only, with no region/province/district ids (`VillageGenerator.cs:14-26`). Names come from 196 combinations, so duplicates are guaranteed (`:302-305`). `NameGenerator.NameAll` uses the *first* nation's flavour for every locality (`NameGenerator.cs:177`). | Shops can't be keyed by address |
| **Walls** | One mesh and one collider per wall tile; a gap wherever a road passes (`WorldBootstrap.cs:720-729, 1834-1849`) | Hundreds of draw calls; no gatehouses |
| **Buildings** | Perimeter tiles become one solid box ×1.5 with a 4-sided pyramid roof (`:731-762`). No type, door or street. They can overlap or nest, and are never tested against roads. | Nothing to attach a shop to |
| **Pads** | A disc per village: `SetVillagePads(List<(Cx, Cz, Radius, Level, Blend)>)` (`TerrainHeightField.cs:385`), centred on the wall-tile centroid (`WorldBootstrap.cs:667-694`) | Can't follow a wall outline or a terrace |
| **NPCs** | A capsule and a label at random spots inside the walls, which can land inside houses. No movement, collider or facing. State is lost on every recenter (`:771-855`; `CombatWorld.cs:845`). | No shopkeepers, no life |
| **Masks** | Only wall and perimeter tiles are reserved. Resources and scatter land in streets and inside buildings (`WorldContext.cs:186-220`). Enemies spawn inside villages (`CombatWorld.cs:867-909`). | Breaks "nothing inside settlements" |
| **Map** | Culled villages are still labelled, because `Localities` isn't filtered (`MapPage.cs:392-395, 237-251`). Districts are never shown. Glyphs are non-ASCII (★, ◆, ·; `:394-404`). | Wrong labels; breaks the ASCII rule |
| **Tests** | None for settlements; only the `G1_DEBUG` harness checks them | |

**Hard constraints:**

- **`VillageGenerator` output is pinned by golden tests** against the Python generator
  (`GeographyTests.Geography_Worlds_MatchPython`, `tests/Game1.Core.Tests/GeographyTests.cs:217-231`).
  `chunk_sha` includes each chunk's `LocalityId`; `village_sha`, `village_tiles` and `villages_head` pin
  the settlements themselves. So neither it nor `WorldMap.Localities` may change, and the new system is
  **a layer that runs after world generation.**
- **Protected hooks** from the world-gen remake. The signatures below don't change; new capability comes
  through **new methods beside them.**
  - `TerrainHeightField.H`, `HMesh`, `NaturalHeight`, `PadHeight` and `SetVillagePads`;
  - `WaterLevel = 0.2`;
  - the node names (Villages, Npcs, …);
  - the `BuildWindow` order.
- **The world-gen north star:**
  - one shared spatial model;
  - nothing inside settlements or on roads;
  - roads cut clean gaps in walls;
  - the frontier is built to the same quality as the core;
  - rendering is batched and frame rate stays stable;
  - heavy work goes in the stream queue. Today a recenter costs about 490 ms, synchronously
    (`docs/WORLDGEN_DEBUG_AND_REMAKE.md:183-185`).
- **Settlements belong on flat land.** Keep the existing gates:
  - steep flanks: at most 20% of the footprint steeper than 20°, and nothing steeper than 28°;
  - footprint relief of 13 or less;
  - not water-locked;
  - not mountain-locked.
- **Everything is deterministic from the seed.** On-screen text is ASCII only.

---

## 2. Placement: one seat per address unit

### 2.1 The ladder

| Rank | Seat of | Footprint (chunks) | Spacing (chunks) | Walls |
|---|---|---|---|---|
| **Capital** | Nation (5) | 6×6 | 30 | Stone curtain, corner towers, gatehouses |
| **City** | Region (24) | 5×5 | 30 | Stone |
| **Town** | Province (194) | 4×4 | 16 | Log palisade, stone gatehouse |
| **Village** | District (625) | 3×3 | 10 | Log palisade |

**Fortress** is a Town variant (§2.4).

**Seats nest.** A Capital is also its region's City, its province's Town and its district's Village. A
unit that already contains a higher seat gets no extra one.

**The land decides.** A unit with no suitable site (§2.2) gets no seat, and that is logged.

**Estimated count: about 400–550 settlements,** against 284 today:

- about one per district where the land allows, roughly 20 chunks apart;
- up to 5 Capitals, about 19 Cities and up to about 170 Towns;
- so a third to a half of all settlements are Town-sized or larger;
- the harness reports the real counts (§9.3).

**Why this fits the economy.** A settlement's rank sets how wide its prices look, and its economy area
grows with its rank (economy plan §6.1):

| Seat | Prices look at | Economy area |
|---|---|---|
| Village | The district (all four levels) | General store, 1 merchant stall |
| Town | The province | General store, 1 trade shop, 1 stall |
| City | The region | The marketplace: general store, 2 trade shops, 2 stalls |
| Capital | The nation | The grand market: general store, 3 trade shops, 3 stalls |

**Deferred (no phase):** Hamlets, Camps and peddlers. Road ranks 1–2 are reserved for them.

### 2.2 Choosing the site (deterministic)

Place top-down: Capitals, then Cities, Towns, Villages. Within a rank, place in ascending unit-id order.
For each unit:

1. **Candidates.** Chunks inside the unit, stepped every 2 chunks, whose footprint lies wholly inside
   the unit. A Capital only needs to be inside its nation.
2. **Hard gates.** These reuse the `ThinVillages` samplers, scaled to the footprint and sampled with
   `TerrainHeightField.NaturalHeight`:
   - the centre chunk is not an excluded type (`village-config.JSON` `excluded_chunk_types`);
   - the centre is above water;
   - footprint relief is 13 or less;
   - the steep-flank rule holds;
   - not water-locked;
   - not mountain-locked;
   - **spacing:** the new seat's centre is at least **its own rank's spacing** (§2.1) from the centre of
     every seat already placed. This is Euclidean distance in chunks. Because placement runs top-down,
     that is always the lower rank's spacing;
   - the footprint, plus a 1-chunk margin, overlaps no earlier footprint.
3. **Score.** Highest wins:

   ```
   score = 3.0 × flatness          (1 − relief/13)
         + 2.0 × centrality        (1 − distance to the unit's chunk centroid ÷ the unit's radius)
         + 1.0 × water             (1 if a lake or river chunk is within 3 chunks)
         + 1.0 × gentle ring       (1 − mean slope of the 2-chunk ring around the footprint ÷ 0.42)
         + 0.3 × Hash01(seed, unitId, candidate)
   ```

   The weights are in config (§8.3).
4. **Fallback chain.** If no candidate passes, try each of these in turn:
   1. terraced full size (Capital and City only; §2.5);
   2. one footprint smaller: Capital 5×5, City 4×4, Town 3×3, Village 2×2;
   3. terraced at the smaller size (Capital and City only);
   4. no seat.

   **The rank never changes;** only the footprint shrinks.

**Cost.**

- Height samples use `NaturalHeight`, which is pure and safe to run in parallel.
- That is about 10⁵–10⁶ samples, on a background thread at boot.
- Measured in S0. If it takes over 2 s, cache the registry per seed and content hash.

**No starter guarantee.** The spawn district gets a Village only if its land qualifies. The wandering
trader near spawn remains the first shop. A guarantee can be added later as a one-rule change: relax the
gates for the spawn district.

### 2.3 Identity, names, address

- **`SettlementId`** is the first 6 hex digits of `Hash(seed, rank, unitId)`.
  - The planner resolves collisions by appending a digit, in placement order.
  - It is stable, and doesn't depend on other settlements, unlike today's sequential `LocalityId`.
- **Shop ids** are `S{settlementId}:{index}` (economy plan §6.1).
- **Names** come from `NameGenerator.NameLocality` (`NameGenerator.cs:160-173, 212-222`, unused today),
  in **the settlement's own nation's** naming flavour. The planner keeps names unique in placement order:
  1. try up to 8 re-rolls, seeded by `Hash(seed, settlementId, k)`;
  2. if every re-roll collides, append a Roman numeral: `" II"`, `" III"`, and so on.
- **The record stores** the nation, region, province and district ids. The economy needs them.

### 2.4 Fortress

- **A province is dangerous** when the rounded mean of `ChunkData.Danger` over its land chunks is **5 or
  more.**
- **A Town seat in a dangerous province** becomes a **Fortress:**
  - stone walls instead of a palisade;
  - towers at every corner;
  - twice the guard slots;
  - no outer quarter (§3.4);
  - no fields.
- **If the province's Town is also a City or Capital,** the higher rank wins and there is no Fortress
  variant.
- **Shops are the same as a Town's.**

### 2.5 Terraced sites (Capital and City)

1. **The split.** Divide the footprint across its steepest axis into an upper and a lower half. The
   steepest axis is the one with the larger height difference between opposite edge midpoints.
2. **The pads.** Each half gets its own pad, at `NaturalHeight` of that half's centre. Each half must
   pass the relief limit of 13.
3. **The difference between the two levels** must be between 3 and 16.
4. **The ramp.**
   - The main street crosses the split as a graded ramp, with slope no steeper than 0.25.
   - The ramp is 4 × the level difference in tiles, centred on the split.
   - It is part of the street graph and the pad set.
5. **What goes where:**

   | Half | Contents |
   |---|---|
   | Upper | The keep or hall |
   | Lower | The central square and the market |

6. **The wall** follows the full outline, stepping down at the split.

### 2.6 What happens to `VillageGenerator`

- **It is kept unchanged,** for the golden test and for the Python 2D game.
- **The Godot game stops consuming its output.**
  - `ThinVillages` is retired; its gates move into the planner.
  - `WorldMap.Localities` is untouched.
  - Everything reads the new `SettlementRegistry` instead: map labels, the info bar, NPCs, roads and the
    economy.
- **The same change fixes the culled-village labels** and the first-nation naming.

---

## 3. Layout (per settlement, as data, computed at boot)

Gates come from roads, so the order matters:

1. Plan all settlements (§2).
2. Route the road network (§5).
3. Lay out each settlement from where its roads cross its wall line.

### 3.1 Elements

**Wall line.** A rectangle inset 2 tiles from the footprint, with 3-tile chamfered corners, so it reads
as an octagon.

| Rank | Wall |
|---|---|
| Village / Town | Log palisade |
| Fortress / City / Capital | Stone curtain wall with towers |

**Gates.** One wherever a routed road crosses the wall polygon, at the exact point where they cross.

- **If fewer than 2 roads arrive** at a Town-or-larger, add a gate on the side facing the nearest
  settlement. That gate feeds an outer-quarter lane (§3.4).
- **Gatehouse:** Town and larger. A Village gets a plain opening.

**Squares.**

- The central square sits at the footprint centre, or on the lower half of a terrace.
- Size by rank:

  | Rank | Village | Town | City | Capital |
  |---|---|---|---|---|
  | Square (tiles) | 12×12 | 18×18 | 26×26 | 32×32 |

- Centrepiece: a well (Village, Town) or a fountain (City, Capital).

**Streets.**

- **Main streets** run from each gate to the square, bent by hash by up to ±15°.

  | Rank | Village | Town | City | Capital |
  |---|---|---|---|---|
  | Main street width (tiles) | 4 | 5 | 6 | 7 |

- **City and Capital** also get a ring street and cross lanes, 3 tiles wide.
- **Roads end at the gate.** Inside the walls, streets are the settlement's own paving.

**Lots.** Strips 8–14 tiles deep along each street edge, cut every 6–12 tiles by hash.

**Buildings.** Each is typed, and has:

- a footprint rectangle;
- a rotation;
- storeys;
- a roof axis;
- **a door on its street;**
- a work point for its NPC.

| Type | Where | Count by rank |
|---|---|---|
| General store | Facing the square | 1 |
| Trade shop | Facing the square (in a Capital, a counter inside the grand market hall) | Town/Fortress 1, City 2, Capital 3 |
| Merchant stall | In the square | Village 1, Town/Fortress 1, City 2, Capital 3 |
| Grand market hall | Edge of the square; houses the trade shops | Capital 1 |
| Guardhouse | Beside each gate | Town and larger |
| Keep / hall | End of the main axis (the upper half, if terraced) | City: hall; Capital: keep |
| Watchtower | End of the main axis | Town, Fortress |
| Houses | Remaining lots | Until the density target is met |
| Workshops (smithy, tannery or mill look) | Side lots | Village 1, Town 2, City 4, Capital 6; decorative, used as work points |
| Waystation | Outer quarter, beside the main gate | Town and larger |

**The economy area** (economy plan §6) is the central square and the buildings facing it:

| Rank | Sellers (ids `S{settlementId}:…`) |
|---|---|
| Village | General store `:g` · stall `:m0` |
| Town / Fortress | General store `:g` · trade shop `:t0` · stall `:m0` |
| City (the marketplace) | General store `:g` · trade shops `:t0`–`:t1` · stalls `:m0`–`:m1` |
| Capital (the grand market) | General store `:g` · trade shops `:t0`–`:t2` (in the hall) · stalls `:m0`–`:m2` |

- **The keepers of the general store and trade shops belong to the settlement.**
- **Each stall holds whichever merchant the economy's rotation places there.** That merchant comes from
  another settlement in the region.
- **Every settlement is also home to as many merchants as it has stalls.** They stand at other
  settlements' stalls, never at home.

**Props.** Each is hash-placed and reserves its own space:

- crates, barrels, carts, hay and benches;
- lanterns along the streets, every 12 tiles;
- banners in the nation's colour at gates and the square;
- fences and gardens around houses;
- fields just outside Village and Town walls.

**NPC slots.** One per role spot (§6.3).

### 3.2 Rules that keep it clean (all tested)

- **Nothing overlaps.** Buildings, streets, squares, props and NPC slots each reserve their own space,
  and buildings keep 1 tile clear of streets and of each other.
- **Every door opens onto a street or square,** and can be reached on the street graph.
- **Walls, buildings and outer quarters never sit in a road corridor.** This is checked with `RoadClear`.
- **Deterministic.** Every choice is a hash of (seed, settlementId, element index).

### 3.3 The settlement mask

**Owner:** Core `SettlementRegistry`. It is built once at boot, after layout.

**Shape.** Each settlement contributes up to three kinds of rectangle, in world tiles:

- its **footprint** rectangle, plus a margin of 4 tiles;
- its **outer-quarter** rectangles, each plus a margin of 2 tiles;
- its **field** rectangles.

**Index.** A dictionary from chunk to the rectangles that touch it.

**API:**

- `bool IsInsideFootprint(double x, double z)`: tests the chunk's rectangles;
- `bool ChunkTouchesSettlement(int cx, int cy)`.

**Consumers:**

| Consumer | How it uses the mask |
|---|---|
| `EnemySpawnRules` | Skips spawns inside it, but still consumes their draws (economy plan §8.2) |
| `ResourcePlacementRules` callers | Reject deposits inside it |
| `WorldContext` scatter | Rejects scatter inside it |
| The economy's `DropSimulation` | Receives it as `insideSettlement` |

`WorldContext` gains `SettlementRegistry? Settlements`, set by `WorldBootstrap` before the first window
builds.

### 3.4 Making large settlements read as large

Size has to show from outside the walls and from a distance, not only on the map.

**Outer quarters (Town, City, Capital; not Fortress):**

- **Along each road leaving a gate:** lots on both sides, 10 tiles deep, for a length set by rank.

  | Rank | Town | City | Capital |
  |---|---|---|---|
  | Length (tiles) | 24 | 32 | 40 |

- **Rules for each lot:**
  - kept only where the natural slope under it is 0.2 or less;
  - kept only outside the road corridor;
  - kept only inside the settlement's own unit.
- **Buildings there:** houses and workshops, plus the waystation.
  - They sit on natural ground, with their plinth extended down to the lowest corner.
  - So no extra pads are needed.
- **Part of the mask.**

**Several squares (City, Capital):**

- the central square;
- a 10×10 gate square inside each main gate;
- a ring street joining them.

**Landmarks** on the main axis, taller than anything around them. They double as a way to find your way.

| Rank | Landmark | Height (m) |
|---|---|---|
| Capital | Keep tower | 22 |
| City | Hall bell tower | 16 |
| Town / Fortress | Watchtower | 11 |

**Height and density:**

| Rank | Storeys |
|---|---|
| Village | 1 |
| Town | 1–2 |
| City / Capital | 2–3 |

- **Lot setbacks:** 2 tiles in Villages, 1 tile in Cities and Capitals.
- **Stone walls** have towers every 24 tiles.

**Paving:** cobble for City and Capital streets, dirt for Villages. Towns use packed earth with a cobble
main street.

### 3.5 Terrain

- **New method: `SetSettlementPads(IReadOnlyList<SettlementPad> pads)`.**
  - It sits beside `SetVillagePads`, whose signature stays.
  - `SettlementPad` is `(Kind {Disc, RoundedRect}, Cx, Cz, HalfX, HalfZ, Rotation, CornerRadius, Level, Blend)`.
  - Discs keep today's behaviour.
  - Both calls fill the same internal pad list.
  - **`PadHeight`'s signature is unchanged; only its internals learn the rounded rectangle.**
- **One pad per settlement,** following the wall outline plus a 6-tile margin:
  - its level is `NaturalHeight` at the centre;
  - blend distance 10, today's value;
  - terraced sites add one pad per half, plus the ramp as a thin rectangle graded between them. The ramp
    is handled as a `RoundedRect` with a linear level: `Level` at one end and `Level2` at the other, an
    extra field that is used only when set.
- **Streets and squares are paved onto the pad** with the road ribbon builders. Those are private today
  (`BuildDeck`, `Resample`, `WorldBootstrap.cs:1332-1456`) and move into a shared `RibbonBuilder`.

---

## 4. Visuals: placeholder now, plug and play

The layout (§3) owns everything that matters to gameplay: footprints, heights, doors, streets, gates,
collision and the mask. The visuals only draw it.

### 4.0 The renderer contract

`ISettlementVisuals.Build(SettlementLayout layout, VisualContext ctx, Node3D parent)` is called once per
settlement per streaming window, as its own stream-queue step.

**What it receives:**

| Element | Data |
|---|---|
| Wall runs | Path, height, style: palisade or stone |
| Towers and gatehouses | Position, radius, height |
| Buildings | Type, footprint rectangle, rotation, storeys, roof axis, door position and side, base height (from the plinth) |
| Props | Kind, position, rotation |
| Streets and squares | Polylines, widths, paving style |
| Landmark | Position, height |
| `VisualContext` | Region identity, nation colour, rank, variant, and the clock's night factor |

**`VisualProviderRegistry`** maps each element type to a provider. A future pack can:

- replace everything at once;
- or replace one type at a time, e.g. hand-made `.glb` shop models while everything else stays
  placeholder. `EnvironmentArt` only *documents* a `.glb` swap point (a comment at `EnvironmentArt.cs:19`);
  that pack would add the loader.

**Rules every pack must follow**, so a swap can never change gameplay:

- **Collision and masks never come from visuals.** `SettlementBuilder` builds one `StaticBody3D` per
  settlement, with box shapes from `SettlementLayout.CollisionVolumes()`, *before* calling the pack.
- **Visuals stay inside** the footprints and heights they are given.
- **Budget:** at most 12 draw calls for a Village and 25 for a Capital. Mesh building happens inside the
  stream-queue step (§4.2).
- **Rendered text is ASCII only.**

### 4.1 The placeholder pack (built now): `PlaceholderSettlementVisuals`

**Buildings:** a merged box per building, with a gabled roof wedge, coloured by type.

| Type | Body | Roof |
|---|---|---|
| General store | `#C98B4F` warm ochre | `#7A3E22` |
| Trade shop | `#D4AF37` gold | `#6B4A1E` |
| Merchant stall | nation colour (cloth) | – (flat awning) |
| Grand market hall | `#9A9A94` stone | `#D4AF37` |
| Guardhouse | `#5E5E5A` dark stone | `#3A3A38` |
| Keep / hall / watchtower | `#8C8C86` stone grey | `#4A4A48` |
| House | `#E3D9C3` plaster | `#8A4B32` |
| Workshop | `#8B6A45` timber | `#5A4030` |
| Waystation | `#CFC2A0` pale plaster | `#6B5A3E` |

**Everything else:**

| Element | Placeholder |
|---|---|
| Walls | Merged blocks (palisade `#6E5236`; stone `#8C8C86`) |
| Towers | Cylinders |
| Streets | Flat ribbons (dirt `#8A7355`; cobble `#77736B`) |
| Shops | The existing `BillboardCube` item-icon sign, showing an item from the seller's main discipline via `IconCache.Figure`, so shops can be found. Crafting stations already use this pattern (`WorldBootstrap.cs:897-898`). |

- **Colours are shared materials,** so everything batches.
- **Colours live in `settlement-config.json`,** not in code.

### 4.2 Batching budget (per settlement)

| Element | How it's drawn | Draw calls |
|---|---|---|
| Walls, towers, building bodies, roofs, paving | One merged mesh per material | ~6–8 |
| Props (placeholder: crates and barrels only) | One MultiMesh per kind present | ~2–4 |
| Colliders | **One `StaticBody3D` per settlement,** with a box per building, wall run and tower | – |
| Labels | Shop signs only; NPC labels appear on hover or when close | – |

- **Targets:** at most 12 draw calls for a Village and 25 for a Capital. Today there is one per wall tile
  and per building.
- **Build cost:**
  - layout data is computed at boot, in the background;
  - each settlement's mesh build is its own stream-queue step, colliders first;
  - so a recenter no longer pays for settlements synchronously.

### 4.3 Map

**ASCII glyphs and label tiers, from the registry:**

| Rank | Glyph | Size | Label shows at |
|---|---|---|---|
| Capital | `[@]` | 18 | Every zoom level |
| City | `[#]` | 16 | Every zoom level |
| Town / Fortress | `*` / `[+]` | 14 | Mid zoom and closer |
| Village | `o` | 12 | Close zoom |

- **The `·` separators** in the info bar and hint text (`MapPage.cs:82, 245-254`) become `|`.
- **Province and district names** show at close zoom.

### 4.4 Reference style for a future pack (not built now)

This is a target the contract must support, not work to do now.

- **Body.** Box on a stone plinth, with half-timber trim (corner posts, storey beams, braces) merged
  into one mesh.
- **Roof.** Gabled with an overhang. Halls get hipped roofs, towers conical ones, and some houses a
  chimney.
- **Doors and windows.** Recessed doors. Windows with sills and shutters, which **glow at night**.
- **Regional materials:**

  | Region type | Walls |
  |---|---|
  | Plains / lowlands | Plaster |
  | Forest | Timber |
  | Mountains / highlands / caverns | Stone |
  | Marsh | Wattle and daub |

  Roofs are tinted toward the nation's colour (`NationData.Color`, `GeoModels.cs:130-138`). At most
  about 6 shared materials world-wide.
- **Shops.** A hanging icon sign, an awning in the nation's colour, and crates by the door.
- **Stalls.** Posts, a cloth roof, a counter, and goods boxes.
- **Walls.**
  - Palisade: a MultiMesh of pointed logs.
  - Stone: crenellated blocks.
  - Towers: cylinders with conical roofs.
  - Gatehouses: two towers and an arch. `CaveSystem.BuildArch` is private today
    (`CaveSystem.cs:140-172`) and would move into shared code.
- **Props** join `EnvironmentArt`'s MultiMesh palette (`EnvironmentArt.cs:6-23, 162-180`):
  - cart, bench, lantern post, fence, hay, well, fountain, banner;
  - banners use `ShaderLib.Wind` (`ShaderLib.cs:47`).
- **Night.** One shared window-glow material and lantern emission, driven by the clock's night factor.

---

## 5. Roads

> **Defined 2026-09-23.** This section was a definition gate.
>
> - **Roads are paths only.** They have no effect on play: no speed bonus, no safety.
> - **Their job is to be readable:** a road's look tells you what it connects.
> - **Representative is enough.**

### 5.1 Four classes, defined by what they connect

Each class looks the same everywhere. The four classes are today's four road tiers, with their existing
looks, so the per-tier tables in `WorldBootstrap`, `WorldContext`, `MapPage` and `RoadRouter` don't
change. The map legend uses the same colours as the ground.

| Class | Tier | Connects |
|---|---|---|
| **Highway** | 3 | A Capital to each City of its nation; a Capital to the Capital of each bordering nation |
| **Road** | 2 | A City to each Town of its region |
| **Lane** | 1 | A Town to each Village of its province |
| **Path** | 0 | Minimum-spanning-tree edges not already covered, so that every settlement is reachable |

**Every settlement has a road to its parent seat:**

- the chain is Village → its province's Town → its region's City → its nation's Capital;
- so following the bigger road always leads to a bigger place;
- **if a parent seat is missing** (its land didn't qualify), the link goes to the next seat up the chain
  instead, at the class of the link it replaces;
- **two nations border each other** if any of their chunks are edge-adjacent.

### 5.2 Building the network

`RoadNetwork` keeps its merged router (`RoadNetwork.cs:149-213`). It changes in four ways:

1. **Points and ranks come from the registry.** Each point is the centre of a settlement's central
   square. Today it is the centre of the north-west anchor chunk, and rank comes from the tier string
   (`RoadNetwork.cs:47-73`).

   | Rank | Capital | City | Town / Fortress | Village | *(reserved: Hamlet, Camp)* |
   |---|---|---|---|---|---|
   | Value | 6 | 5 | 4 | 3 | *2, 1* |

   `TierOf` (`:56-58`) gains ranks 5 and 6.
2. **The edge list is the class links (§5.1), then the minimum spanning tree.** The tree is the existing
   one: Delaunay candidates, weighted by terrain. A tree edge whose two ends the class links already
   connect is dropped.
3. **Routes are laid in class order:** highways, then roads, lanes, paths. Each one merges into the
   network built so far, so smaller roads join bigger ones.
   - **A stretch shared by several routes** takes the highest class among them.
   - **The steep-scar check** (`:215-231`) applies to paths only.
4. **Today's extra loops are dropped:** the world-wide nearest-neighbour loops for rank 4 and above
   (`:316-343`), and the capital loops. Highways between bordering Capitals replace them.

**Shape rules** (readable over realistic):

- keep the router's smoothing and its bridges where a route crosses water;
- junctions closer than 12 tiles to each other merge into one.

### 5.3 Signposts (the only wayfinding)

- **Where:** at each gate, and at each junction where a Lane or bigger meets another road.
- **What:** one arm per branch, naming the next settlement that branch leads to, with its map glyph
  (§4.3), e.g. `[@] Ashgard`. The text is ASCII.
- **Placeholder look:** a post with text arms, built by the settlement builder and batched with the
  props.
- **No milestones and no road names.**

### 5.4 Roads and settlements

- **Routes still end at the settlement centre.**
- **The layout turns each route's wall crossing into a gate** (§3.1).
- **From the gate inward,** the main street carries the route.

---

## 6. NPCs: spawning and animation

### 6.1 Identity and lifetime

- **Stable ids.** Each NPC's id is `{settlementId}:{slotIndex}`. Its role, home, work point, template
  and look seed come from the layout, so it is identical after every rebuild.
- **`NpcRegistry`** (held by `CombatWorld`) keeps each NPC's runtime state by id across recenters:
  dialogue progress and interaction flags.
- **Routine position is never stored;** it is computed from the clock (§6.5).
- **Saving the registry is deferred.**
- **NPC records.** Every settlement NPC has a record in the World System's NPC shape, as in
  `modular:progression/npcs-3.JSON`: `npc_id`, `name`, `title`, `narrative`, `locality`, `faction`,
  `services`, `metadata`.
  - **Names are narrative,** never labels of a trade.
  - **Placeholders are generated for now:**
    - the name from `NameGenerator.NamePerson` (new), in the settlement's nation's flavour;
    - the title `of {settlement}`;
    - a one-line narrative from the region's identity.
  - **Keepers and merchants** get `services.canTrade = true` (economy plan §6.2).
  - **The World System's NPC tool** can later replace the name, narrative and personality.
- **Merchants based here** each have a record whose home is this settlement. They stand at other
  settlements' stalls, following the economy's rotation (economy plan §6.4).

### 6.2 Bodies: placeholder now, spline bodies later

**The placeholder:**

- today's capsule, tinted from the template's `sprite_color`, which is ignored today
  (`WorldBootstrap.cs:829`), with hash variation;
- **one role marker:**

  | Role | Marker |
  |---|---|
  | Keeper | Apron band |
  | Merchant | Pack on the back |
  | Guard | Helmet disc |
  | Farmer | Straw hat |
  | Other residents | None |

**Everything else is real:** roles, slots, routines, pathing, facing, level of detail, colliders and
interaction.

**The seam is `INpcBody`.** Each frame it receives a pose:

| Field | Meaning |
|---|---|
| `position`, `facing` | Where it stands and which way it looks |
| `speed`, `walkPhase` | How fast it moves, and where it is in its stride |
| `activity` | idle, walk, work or talk |
| `gesture` | The current role gesture, if any |
| `lookTarget` | The player, during interaction |

- **The placeholder** slides, turns and bobs.
- **The future spline-skeleton body** (`docs/MODULAR_VISUAL_THEORY.md`) implements the same interface,
  so no NPC logic changes when it arrives.

### 6.3 Roles and counts

| Role | Slots | Behaviour |
|---|---|---|
| Keeper | One per general store and trade shop | At the counter; **clicking opens the shop screen directly** |
| Merchant (visitor) | One per stall, chosen by the economy's rotation | At the stall; changes every 2 in-game days; **clicking opens the shop screen directly** |
| Guard | 2 per gate (Town and larger), plus 2 on wall walks (City and larger); doubled in a Fortress | Stand at the gate; the wall-walk pair loops the ring street |
| Resident | 1–2 per house | Home → work point → square → home |
| Crowd | City 6, Capital 10 | Wander the square |
| Farmer | 2 per field block (Village, Town) | Work the field rows by day |

**Population per settlement:**

| Settlement | Village | Town | Fortress | City | Capital |
|---|---|---|---|---|---|
| NPCs | 6–10 | 12–18 | 12–16 | 20–30 | 30–45 |

Only NPCs near the player are built (§6.6).

### 6.4 Movement: a street graph, not a navmesh

- **Each layout produces a waypoint graph:** gates, street polyline points, square corners, doors and
  work points. That is tens of nodes.
- **Pathing:** A\* on that graph, then steering along the edges. No navmesh exists or is needed.
- **Collision:** each NPC has a kinematic capsule. NPCs pause, then step 1 tile aside, when the player
  blocks their path.

### 6.5 Routines (deterministic, from `WorldClock`)

`WorldClock` is built in economy P0; its day fraction also drives `DayNightCycle`.

| Day fraction | What happens |
|---|---|
| 0.25–0.35 (morning) | Residents go to their work points; keepers go to their counters |
| 0.45–0.60 (midday) | 30% of residents, chosen by hash, visit the square |
| 0.70–0.80 (evening) | Residents walk home; the night factor rises |
| 0.80–0.25 (night) | Residents are indoors (despawned at their door); guards stay out; **keepers and merchants stay at their counters and stalls**, because trade is open all night for now |

**Merchants follow the rotation, not the day.** When a slot turns over (every 2 in-game days):

- **before S3,** the stall's keeper is swapped in place;
- **from S3,** the leaving merchant walks to the nearest gate and the arriving one walks in from it.

**Position is a pure function** `Position(npc, clock.TotalSeconds)`. It works out where along the
routine's path the NPC is, the way `AmbientLife` moves its creatures from the clock alone
(`AmbientLife.cs:122-152`). So nothing is simulated off-screen: when a window builds, each NPC appears
wherever its routine says it is.

### 6.6 Animation and level of detail

**Now:**

- smooth movement along the graph;
- a walk bob;
- NPCs **turn to face the player** within interaction range and during dialogue or shopping. Today
  nothing faces the player.

**Later, with spline bodies:** walk cycles, idle look-arounds and role gestures, all driven from the same
pose.

| Distance from player | Treatment |
|---|---|
| Within ~40 tiles | Full update |
| 40–80 tiles | Updated at 5–10 Hz, no bob |
| Beyond ~80 tiles, or outside the window | Not built |

**Budget:** at most 40 fully updated NPCs.

### 6.7 Interaction

| Who | What clicking does |
|---|---|
| **Keepers and merchants** | "click to trade" opens `ShopScreen` directly. The economy plan (P2) owns this routing. |
| **Everyone else** | "click to talk" opens `DialogueScreen` with the template's `dialogue_lines` (ignored today, `DialogueScreen.cs:123-133`), plus a line naming the settlement or district |
| **Canonical NPCs** | Unchanged. The wandering trader gets a Trade button (economy plan §6.1). |

---

## 7. Enemies, resources, scatter

Every placer checks the mask (§3.3):

- no enemy spawns inside a footprint or its margin;
- no resource deposits there;
- no scatter there.

The economy's drop simulation calls the same functions with the same mask, so its pools pick this up
automatically.

---

## 8. Code plan

### 8.1 Core (new, pure: `src/Game1.Core/Settlements/`)

| File | Responsibility |
|---|---|
| `SettlementRecord.cs` | `Id`, `Rank`, `Variant` (None / Fortress / Terraced), `Name`, `NationId`, `RegionId`, `ProvinceId`, `DistrictId`, `Footprint` (chunk rectangle), `Centre` (world tiles), `Layout` |
| `SettlementPlanner.cs` | §2. Candidates, gates (a terrain sampler is passed in), scoring, the fallback chain, spacing, nesting, Fortress, terraces, ids and names |
| `SettlementRegistry.cs` | All settlements. Look up by id, by address unit, and by chunk. **The mask** (§3.3). |
| `SettlementLayout.cs` | §3. Wall line, gates (from road paths), squares, streets, lots, typed buildings, outer quarters, props, NPC slots, `CollisionVolumes()`, pads |
| `StreetGraph.cs` | Waypoint graph and A\* |
| `NpcRoutine.cs` | §6.5. Role schedules and `Position(npc, t)` |
| `NpcAgent.cs` | State (idle, walk, work, face) and path following |
| `SettlementNpcRecords.cs` | §6.1: placeholder NPC records for every settlement NPC, keeper and home merchant |
| `RoadLinks.cs` | §5.1: the class links from the registry (parent chain, fallbacks, bordering Capitals). Pure and testable. |
| `../World/Geography/NameGenerator.cs` | New `NamePerson(NationData nation, long seed)`, with per-flavour given-name banks. Existing outputs are unchanged. |

### 8.2 Glue (`scripts/`)

| File | Change |
|---|---|
| `settlements/SettlementBuilder.cs` (new) | One stream-queue step per settlement: colliders from `CollisionVolumes()`, then the active `ISettlementVisuals` |
| `settlements/ISettlementVisuals.cs`, `VisualProviderRegistry.cs` (new) | §4.0 |
| `settlements/PlaceholderSettlementVisuals.cs` (new) | §4.1 |
| `settlements/INpcBody.cs`, `PlaceholderNpcBody.cs` (new) | §6.2, plus level of detail |
| `settlements/LegacyVillageAdapter.cs` (new; S0 only) | Turns registry records into the inputs today's renderer takes: a wall-tile ring around the footprint, a tier string (Capital or City → `large`; Fortress → `fortress`; Town → `medium`; Village → `small`) and an anchor. So S0 runs with no layout code. Deleted in S2. |
| `WorldBootstrap.cs` | S0: registry, then the legacy adapter. S1: replace `ThinVillages`, `BuildVillagePads`, `BuildVillages` and `BuildNpcs` (`:562-855`) with planner → roads → layout → builder, and pads through `SetSettlementPads` |
| `TerrainHeightField.cs` | `SetSettlementPads` and the `SettlementPad` record; internals of `PadHeight` |
| `RoadNetwork.cs` | Registry points and ranks; `TierOf` for ranks 5 and 6; the edge list from `RoadLinks` plus the tree; routing in class order; shared stretches take the higher class; the extra loops dropped; junction merge (§5.2) |
| `settlements/Signposts.cs` (new) | §5.3: placeholder signposts at gates and junctions |
| `WorldContext.cs` | The `Settlements` reference; scatter consults the mask |
| `CombatWorld.cs` | Pass the mask to `EnemySpawnRules`. `LiveNpc` gains `NpcId`, `SettlementId`, `SellerId`. Keepers spawn as static NPCs in S1; stalls stay empty until economy P2 supplies the visitor. Holds `NpcRegistry`. |
| `MapPage.cs` | Registry glyphs and labels (§4.3); ASCII separators; province and district labels |
| `DialogueScreen.cs` | Template dialogue lines |
| `EnvironmentArt.cs`, `CaveSystem.cs`, the `WorldBootstrap` road builders | `RibbonBuilder` moves into shared code (S1). The arch and props move only when a future pack needs them. |

### 8.3 Config: `modular:Definitions.JSON/settlement-config.json` (new system config)

```json
{
  "version": 1,
  "ranks": {
    "capital": { "footprint": 6, "fallback": 5, "spacing": 30, "wall": "stone",     "square": 32, "street": 7, "storeys": [2,3], "terrace": true,  "outerQuarter": 40 },
    "city":    { "footprint": 5, "fallback": 4, "spacing": 30, "wall": "stone",     "square": 26, "street": 6, "storeys": [2,3], "terrace": true,  "outerQuarter": 32 },
    "town":    { "footprint": 4, "fallback": 3, "spacing": 16, "wall": "palisade",  "square": 18, "street": 5, "storeys": [1,2], "terrace": false, "outerQuarter": 24 },
    "village": { "footprint": 3, "fallback": 2, "spacing": 10, "wall": "palisade",  "square": 12, "street": 4, "storeys": [1,1], "terrace": false, "outerQuarter": 0 }
  },
  "fortress": { "provinceMeanDangerAtLeast": 5, "wall": "stone", "guardMultiplier": 2, "outerQuarter": false, "fields": false },
  "placement": { "candidateStep": 2, "reliefMax": 13, "steepFrac": 0.2, "steepDeg": 20, "maxDeg": 28, "footprintMarginChunks": 1,
                 "score": { "flatness": 3.0, "centrality": 2.0, "water": 1.0, "waterRadius": 3, "gentleRing": 1.0, "jitter": 0.3 } },
  "terrace": { "minStep": 3, "maxStep": 16, "rampSlope": 0.25, "rampLengthPerUnit": 4 },
  "layout": { "wallInset": 2, "chamfer": 3, "lotDepth": [8,14], "lotWidth": [6,12], "buildingGap": 1, "lanternEvery": 12, "towerEvery": 24, "gateSquare": 10, "ringStreet": 3, "streetBend": 15 },
  "mask": { "footprintMargin": 4, "outerMargin": 2, "outerSlopeMax": 0.2 },
  "pads": { "margin": 6, "blend": 10 },
  "buildings": { "tradeShops": { "village": 0, "town": 1, "city": 2, "capital": 3 },
                 "stalls": { "village": 1, "town": 1, "city": 2, "capital": 3 }, "grandHall": { "capital": 1 },
                 "workshops": { "village": 1, "town": 2, "city": 4, "capital": 6 } },
  "roads": { "classes": { "highway": 3, "road": 2, "lane": 1, "path": 0 },
             "links": { "capitalToCity": "highway", "capitalToBorderingCapital": "highway", "cityToTown": "road", "townToVillage": "lane" },
             "parentFallback": "nextSeatUp", "routeOrder": ["highway", "road", "lane", "path"], "sharedStretch": "highestClass",
             "dropExtraLoops": true, "steepScarCheck": ["path"], "junctionMergeTiles": 12,
             "signposts": { "atGates": true, "atJunctionsFromClass": "lane", "milestones": false, "roadNames": false },
             "gameplayEffect": "none" },
  "npcs": { "guardsPerGate": 2, "wallWalkPairs": { "city": 1, "capital": 1 }, "residentsPerHouse": [1,2],
            "crowd": { "city": 6, "capital": 10 }, "farmersPerField": 2,
            "schedule": { "morning": [0.25,0.35], "midday": [0.45,0.60], "middayVisitShare": 0.3, "evening": [0.70,0.80] },
            "lod": { "full": 40, "reduced": 80, "reducedHz": 8, "maxFull": 40 } },
  "visuals": { "provider": "placeholder",
               "tints": { "shop": ["#C98B4F","#7A3E22"], "trade": ["#D4AF37","#6B4A1E"], "stall": "nationColour", "grandHall": ["#9A9A94","#D4AF37"],
                          "guardhouse": ["#5E5E5A","#3A3A38"], "keep": ["#8C8C86","#4A4A48"], "house": ["#E3D9C3","#8A4B32"],
                          "workshop": ["#8B6A45","#5A4030"], "waystation": ["#CFC2A0","#6B5A3E"],
                          "palisade": "#6E5236", "stone": "#8C8C86", "dirt": "#8A7355", "cobble": "#77736B" },
               "drawCallBudget": { "village": 12, "capital": 25 } },
  "names": { "rerolls": 8, "suffix": "roman" }
}
```

`village-config.JSON` is still read, for NPC templates and excluded chunk types. It is not edited.

---

## 9. Tests and the debug harness

### 9.1 Core (`tests/Game1.Core.Tests/Settlement*.cs`)

- **Determinism:** the same seed gives an identical registry and layouts.
- **Hierarchy:**
  - at most 1 Capital per nation, 1 City per region, 1 Town per province and 1 Village per district;
  - seats nest;
  - spacing holds;
  - no footprints overlap;
  - Fortress only where the province's mean danger is 5 or more.
- **Every seat passes the land gates.** Terraced halves each pass, and the level difference is within
  bounds.
- **Ids and names:** unique, and stable when unrelated settlements are removed.
- **Layout:**
  - nothing overlaps;
  - every door is on a street and reachable on the graph;
  - gates sit on road crossings;
  - the footprint lies inside the pad;
  - outer quarters stay out of road corridors.
- **Mask:**
  - a point-in-mask test for every building, street and field;
  - with the mask on, `EnemySpawnRules` spawns nothing inside it and later draws are not shifted.
- **NPCs:**
  - every slot is valid;
  - every routine position is on the graph at every day fraction;
  - every settlement NPC and every home merchant has a complete record with a unique id.
- **Roads (`RoadLinks`):**
  - every settlement has its parent link, or the documented fallback;
  - every Capital links to each bordering Capital;
  - each link has its class;
  - a shared stretch carries the highest class;
  - the network is connected.

### 9.2 Godot-side (`tests/Game1.Visual.Tests`, linked sources and headless shims)

- **Swapping the pack changes nothing else.** Build one settlement with the placeholder pack and again
  with an empty stub pack. The collider shapes and the mask must be byte-identical.
- **Pads:** `PadHeight` with disc pads equals today's values, and rounded-rectangle pads are flat inside
  the outline.

### 9.3 Golden

The `VillageGenerator` golden is untouched and stays green.

### 9.4 `G1_DEBUG` harness additions

- counts per rank and variant;
- units without a seat, and why;
- relief and steep-flank results;
- terraced sites;
- road service: every settlement reached, gates aligned with roads, the length of each class, signpost count;
- **mask violations, which must be 0;**
- draw calls and build time per settlement;
- NPC path reachability;
- the ASCII network map.

---

## 10. Phases and tasks

The order across both plans is in economy plan §12: P0 → S0 → P1 → S1 → P2 → S2 + S3 alongside P3 → P4.

**Gates before S1** (the road revamp, §5, and the merchant model, economy plan §6) were both closed on
2026-09-23.

| Phase | Tasks | Exit criteria |
|---|---|---|
| **S0 Registry and placement** | 1. `SettlementRecord` and `SettlementRegistry`. 2. `SettlementPlanner`: gates, scoring, fallback chain, spacing, nesting, Fortress. Terraces are decided here but built in S1. 3. Ids and unique names. 4. `LegacyVillageAdapter`, so today's renderer draws the new settlements. 5. `RoadNetwork` reads registry points and ranks. 6. `MapPage` registry labels and ASCII glyphs. 7. Harness counts. | Sensible counts and coverage in the harness. Map labels correct. Golden green. Planner under 2 s, or cached. |
| **S1 Layout and integration** | 1. `SettlementLayout` for Capitals, Cities and Towns first, then Villages: walls, gates from routes, squares, streets, lots, typed buildings, outer quarters, landmarks, terraces, props, NPC slots, collision volumes. 2. `StreetGraph`. 3. Road classes (§5): `RoadLinks`, routing in class order, the extra loops dropped, junction merge, signposts. 4. `SetSettlementPads`, and pads from the layout. 5. Shared `RibbonBuilder` for paving. 6. The mask and its three consumers. 7. **Static placeholder keepers at their counters, with `SellerId`s,** plus empty stalls and the NPC records for keepers and home merchants (needed by economy P2). 8. Retire `ThinVillages` and the old builders. | Layout and mask tests green. 0 mask violations. Roads reach the gates, and every settlement has its parent link. Large settlements visibly larger in harness screenshots. |
| **S2 Plug-and-play visuals** | 1. `ISettlementVisuals` and `VisualProviderRegistry`. 2. `SettlementBuilder`, with colliders from the layout. 3. `PlaceholderSettlementVisuals` (§4.1), batched. 4. Stream-queued builds. 5. Delete `LegacyVillageAdapter`. 6. The Godot-side swap test. | Draw-call budget met. Recenter no slower than today. The swap test passes. |
| **S3 People** | 1. `INpcBody` and `PlaceholderNpcBody` with role markers. 2. Roles and slots filled. 3. `NpcRoutine` from `WorldClock`. 4. Street-graph pathing and steering. 5. Facing. 6. Level of detail. 7. Kinematic colliders. 8. Template dialogue lines. 9. `NpcRegistry`. | Budgets met. No NPC inside walls or buildings. Keepers at their counters at all hours. |

---

## 11. Decisions log

**All decided.** Nothing blocks S0. The road revamp and the economy areas were defined on 2026-09-23;
both follow readability over realism.

| Date | Decision |
|---|---|
| 09-22 | One seat per address unit (about 400–550). Large settlements are the priority. |
| 09-22 | NPCs get placeholder bodies now and spline bodies later, behind `INpcBody` |
| 09-22 | Settlements hold their space; visuals are placeholder and plug and play. No starter Village. Shops open at night. |
| 09-23 | **Fortress** = the Town variant for provinces with a mean danger of 5 or more |
| 09-23 | **Terraced two-level sites** for Capitals and Cities; they are tried before shrinking |
| 09-23 | **Hamlets, Camps and peddlers are deferred** (road ranks 1–2 reserved) |
| 09-23 | A Capital's economy area is its grand market, whose hall houses its trade shops |
| 09-23 | Outer quarters sit on natural ground, with no extra pads |
| 09-23 | New pad shapes come through a new `SetSettlementPads` method; the protected signatures are unchanged |
| 09-23 | ASCII map glyphs; the mask is owned by Core `SettlementRegistry` |
| 09-23 | **Roads:** four classes by what they connect (Highway, Road, Lane, Path); every settlement links to its parent seat; routed in class order; the extra loops dropped; signposts only; no effect on play |
| 09-23 | **Economy areas:** general store, trade shops and merchant stalls by rank (economy plan §6). Every settlement NPC has a narrative NPC record; names never label a trade. |

**Changelog:**

| Version | Date | Change |
|---|---|---|
| v1 | 09-22 | First plan |
| v2 | 09-22 | Seats by address, large settlements, `INpcBody` |
| v3 | 09-22 | Plug-and-play visuals, no starter Village |
| **FINAL** | 09-23 | Review applied. The open decisions are resolved. Full specs for the mask, pads, terrace, Fortress, fallback, spacing, names, outer quarters, shop mapping and tints. Config written out. Godot-side tests. Per-phase tasks. |
| **FINAL + roads** | 09-23 | Road revamp defined (§5). Economy areas and seller NPC records (with economy plan §6). |
