# Crafting Minigames — AS-BUILT state (after 7 playtest rounds)

**Status:** 2026-09-13. This captures where the five crafting minigames actually landed after
7 rounds of playtest feedback (2026-08-20 → 2026-09-13). **For MECHANICS this supersedes the
pre-playtest per-discipline impl docs** (`REFINING_IMPLEMENTATION.md`, etc.), which describe the
original designs and are now stale. The tag-theme/consistency backbone in
`../CRAFTING_MINIGAMES_MASTER_PLAN.md` still holds.

Build is green (0 errors; the only warning is the pre-existing `InventionService.cs(68,53) CS8604`).
`Game1.Core` (`src/Game1.Core/`) is 0-diff — all minigame logic is Godot-side glue.

Fishing is intentionally OUT of scope (it's a gathering minigame, not crafting).

---

## Cross-cutting invariants (do not break)

- **The sacred seam:** each minigame extends `MinigameOverlay`, is entered via
  `Begin(points, tier, RecipeContext?, onComplete(perf 0..1), onAbandon)`, and MUST end by calling
  `Finish(perf)` (perf ∈ [0,1]) **exactly once**, or `FailCraft()` once for a degenerate/empty craft.
- **Discipline keys** (`protected override string Discipline`): `refining`, `engineering`,
  `adornments` (Enchanting), `smithing`, `alchemy`. Never rename.
- **Cannot run Godot here** — verify by `dotnet build "Game-1-Godot/Game1.Godot.csproj" -t:Rebuild`
  and by reasoning; the player playtests.
- **No custom shaders** — pure 2D immediate-mode drawing (`Draw*`, `CraftFx`, `CraftColor`). A shader
  silently fails to compile on some GPUs and renders garbage.
- **F1/F7 dev harness** (`MinigameDevLog`): F1 toggles the reaction log, F7 captures a feel-note to
  `res://playtest_logs/<discipline>_playtest.log`. Each overlay's `_Input` override MUST start with
  `if (!Running) return;` — overlays are PERSISTENT HIDDEN nodes whose `_Input` fires even when
  inactive; without the guard they steal F1 from the world's global debug handler.
- **Mouse clicks:** an overlay play-surface that needs clicks must be `MouseFilter = Stop` with a
  `GuiInput` handler (the Alchemy/Enchanting pattern) — routing clicks through `_UnhandledInput` lets a
  parent GUI panel swallow them (the original Refining click bug).
- **On-screen text is ASCII-only.** Godot's default font renders box-drawing/geometric glyphs (◱ ▭ ▸
  ★ ◆) as tofu. Also: non-ASCII separators (`·`, `—`) get DOUBLE-ENCODED to mojibake ("Â·", "â€”") if a
  file is merged with PowerShell `Get-Content` (CP1252 misread on PS 5.1). When merging an agent's file,
  use `[System.IO.File]::ReadAllText/WriteAllText` (UTF-8), not `Get-Content -Raw`. Keep rendered
  strings ASCII (`|`, `-`) to sidestep it entirely. (Remaining mojibake in this codebase is comments
  only — harmless, non-rendering.)
- **Shared instructions card:** `MinigameInstructions.Build(title, goal, controls[], tips[], accent)`
  builds one consistent ready-screen card (TITLE / GOAL / CONTROLS key-chip→action / TIPS). CONTROLS
  rows are HBoxes with an ExpandFill action label + a panel min-width floor (a GridContainer collapsed
  autowrap labels to one-char-per-line — do not revert to that). Fullscreen minigames center it with a
  full-rect `CenterContainer` (NOT build-time `SetAnchorsPreset(Center)`, which sizes at 0 and drifts).

---

## Refining — "Impurity Folds" (rhythm)  · `RefiningMinigame.cs`
- **Concept:** two-to-five-lane rhythm. Tokens (small BOXES with the lane's letter on top) scroll
  right→left down a fold rail; hit each as its box crosses the hit line. Perfect/Close/Okay/Miss.
- **Controls:** keyboard only. Primary lanes = **W, A, S, D** (grown in that order by tier;
  `PrimaryKeysFor`) with **Arrow keys** as equivalents (`ArrowFor`); **Space** = the accent downbeat
  (a filled box, no letter — a sparse "spine" note). Lane count = clamp(1+tier,2,5).
- **Scoring→perf:** sum of graded strikes × streak multiplier × Rich, normalized. Impurity drains on
  good hits / grows on misses.
- **Feel notes:** gates ENTER FROM THE FAR RIGHT (`BreatherBeats = RailScrollBeats + 0.5` = full
  runway). Ghost-beat grid (faint bars at every integer beat) + motion trails + combo-heat hit line.
- **Tuning:** `WindowBase` (0.105s hit window), `_bps0`=Interp(2.0,3.0), `RailScrollBeats`,
  `BreatherBeats`, `AccentPeriodBeats`, `PrimaryLaneCols`.

## Engineering — "Circuit Lights" (lights-out)  · `EngineeringMinigame.cs`
- **Concept:** flip tiles until the board matches the goal; each tile's rule spreads the flip.
- **Controls:** click a tile (or arrows + Enter) to queue flips in PLAN; Space / POWER ON to run the
  clock + move budget; Z = undo.
- **Rules:** ripple (default, UNMARKED), single, spread, locked (immovable), blast (5x5), wild. Only
  the TOP 1–2 side-effect rules appear per board (`CapComplexRules`); special-tile density is low
  (`nonPlusChance` 0.08–0.26). Only SPECIAL tiles are badged (default ripple tiles are bare).
- **Goal readout:** RED border on every misfit cell (the only per-tile mark); easy boards often roll a
  UNIFORM all-ON/all-OFF goal shown via a top BANNER (no red clutter). Reserved TopBand (banner) +
  LegendBand (bottom): a persistent rule KEY with large colored-block symbols (`DrawRuleChip`) and
  HOVER TOOLTIPS (`DrawTooltip`, shows only the rules on THIS board).
- **Scoring→perf:** coverage (match fraction) + move-elegance + time-elegance; elegance only pays off
  on a full solve.
- **Placement board (crafting UI, not the minigame):** `crafting/EngineeringBoard.cs` — typed
  component lanes (FRAME/FUNCTION/POWER/MODIFIER/UTILITY) as content-height, top-anchored bins.

## Smithing — "Forge Rush" (SC2 projectile micro-battle)  · `SmithingMinigame.cs`
- **Concept:** tag-derived ally squad vs enemy waves; projectiles with travel time; win with your
  squad intact.
- **Controls:** left-click / drag-box select, **Shift** = add to selection AND **queue commands**;
  right-click = move (or focus-fire an enemy); **A** then click = attack-move; Q/W/E = abilities.
  Movement is INSTANT (no drift): `IntegrateUnit` sets `Vel = desired`; separation is a clamped
  POSITION nudge (hard de-overlap), never velocity.
- **Readability:** allies (teal) vs enemies (red-orange) via `TeamTint` + team markers + hero crown;
  focus target gets an amber TARGET reticle; every unit shows an always-visible HP bar + a role glyph
  (melee = filled blade-triangle, ranged = hollow ring+pip; from `Range >= 100`).
- **Scoring→perf (`ComputePerf`):** `waveClearedFrac * (0.12 + 0.88 * squadHealthFrac)`, ×0.5 if the
  hero died. Legendary ≈ near-perfect (wave cleared + full squad). `squadHealthFrac` = current HP over
  the starting squad's total (`_squadHpMaxTotal`).

## Enchanting — "Sigil Tapping" (osu!-style)  · `EnchantingMinigame.cs` (discipline `adornments`)
- **Concept:** a clean, SYMMETRIC, 45°-angle-snapped, length-quantised sigil laid out static & fit to
  screen. A playhead travels the stroke; tap each node as its shrinking APPROACH RING closes.
- **Controls:** LEFT-CLICK normal nodes; SPACE on a glowing color-coded SPECIAL node to fire its
  effect. Mouse via `_surf` Stop + `GuiInput` (K/Enter fallbacks).
- **Dynamics:** timing follows the line at a real linear SPEED (`_playDist` arc-length via
  `ComputeNodeDistances`) — short segments come much sooner than long ones. Speed accelerates on good
  hits / decelerates on misses; the moving guide/comet is a speed-colored trace (cool→gold→hot→white).
- **Scoring→perf:** accuracy (Perfect/Good/Miss) + combo + effect richness. Run ends after the last
  node; a miss just passes (never soft-locks). Single `Finish`.
- **Tuning:** base speed = clamp(avgSeg/`_nodeInterval`,120..900); `MIN_SPEED_MUL 0.55`,
  `MAX_SPEED_MUL 3.20`, `ACCEL_PERFECT 1.30`, `ACCEL_GOOD 1.18`, `DECEL_MISS 0.55`; `_specialFraction`,
  approach-ring lead, `PERFECT_FRAC`.
- **Note:** `RecipeContext` carries no placement geometry today, so the sigil is a deterministic
  themed lattice rune; the `ExtractPatternPoints` seam is ready for real placement geometry later.

## Alchemy — chemistry sandbox (the stability reference)  · `AlchemyMinigame.cs`
- **Concept:** drag ingredient "marbles" into a chamber; MERGE reacts them; the live brew evolves;
  scored by Potency × Volatility toward a target band. THE ONLY minigame that shows hard numbers
  (P/V bars) — that's the sanctioned exception to the numeric-UI house rule.
- **Controls:** drag to merge; hover a reagent to PREVIEW its P/V on the side bars; click the well /
  Enter to cast; **G** opens a concise narrative guide (2 gauges / 6 essences / how-to). F1/F7 dev.
- **Scoring→perf:** closeness-to-target-volatility × resisted-potency (`CommitScore`). Unchanged /
  byte-stable through the playtest rounds — treat as the reference implementation.

---

## Result ceremony (shared) — `CraftResultOverlay.cs` / `CraftingScreen.Present`
- The banner shows the **item's RARITY** (common..legendary, from `EquipDb`/`MaterialDb` by OutputId)
  so it matches the item as seen in inventory; the performance **craft quality** (Normal/Fine/Superior/
  Masterwork/Legendary, from Core `RewardCalculator.QualityTier`) rides along as the detail subline.
  `CraftFx.QualityColorByName` resolves both quality-band and rarity names.
- **OPEN FLAG:** rarity is fixed per item; quality reflects performance. The banner was switched to
  rarity per playtest feedback ("labels match with rarity only"). If the celebration should instead
  headline the performance tier, flip `Present`/`ShowResult` back to `result.Quality`.

## Known open items / next
- **Feel constants are first-pass** on every minigame (all named consts) — tune from F1/F7 notes.
- **Result-banner rarity-vs-quality** flag above — confirm the intended headline.
- **Pre-playtest impl docs** (`REFINING_IMPLEMENTATION.md` etc.) are stale for mechanics — this file
  is the current reference.
- **Fishing** has no `if(!Running) return;` F1 guard — out of scope; leave unless fishing is revived.
