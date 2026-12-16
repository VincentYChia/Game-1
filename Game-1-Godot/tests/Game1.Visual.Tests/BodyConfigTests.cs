using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Data;
using Game1.Godot;
using Godot;
using Xunit;
using static Game1.Godot.BodyConfig;

namespace Game1.Visual.Tests;

/// <summary>
/// THE BODY CONFIG LOADER, HELD TO THE SPEC'S OWN TEXT (spec 2.3, 2.4, 9.1 BodyConfigTests).
///
/// The shipped JSON does not exist yet when this file is written (W1f authors it after the loader), so every
/// non-gate case writes its own files into a unique temporary directory: spec 2.4's global blocks, the
/// literal construct row, a biped plan transcribed from 2.6, Appendix A's golem_stone, Appendix B's wolf_grey
/// with spec 2.6's quadruped plan (the W1f fixture's shape) and spec 11's flame_probe. Every expected value
/// below is read off the spec by hand - hex channels, defaults, notice texts - never recomputed with the
/// loader, because a test that derives its expectation from the code under test is this project's named
/// defect. The data checks at the bottom (palette totality, role maps, feet, references, ...) are an
/// independent formulation run on the fixture AND on data broken on purpose, so each one is shown to fail.
///
/// [GATE] cases need a sibling's work (W1f's shipped JSON, W1e's resolver); [LIB] cases need wave-5 data.
/// </summary>
public sealed class BodyConfigTests : IDisposable
{
    // ---- fixture files ------------------------------------------------------------------------------

    /// <summary>creature-bodies.json: every global block of spec 2.4 with its shipped values, plans.biped
    /// (two of its five stances, the generic parts and the bone-relative sockets of 2.6), the construct row
    /// exactly as 2.4 prints it, small valid versions of its ladder modules, empty families and abilities,
    /// and a wave-1 lexicon (2.4: planVotes, planPrecedence, negation; the other lists empty).</summary>
    private const string BodiesJson = """
    {
      "metadata": { "version": "1.0", "purpose": "SYSTEM CONFIGURATION, not game content.", "degrade": "one warning",
                    "strict": "every key is consumed or it is a NOTICE", "units": "plan units" },
      "mesher": { "gridLod": [88, 44, 22], "gridFallback": [80, 72, 64, 56],
        "vertBudget": { "lod0": 12000, "lod0Boss": 18000, "lod1": 3500, "lod2": 1200 },
        "detailMinCells": 2.0, "newtonSteps": 3, "newtonMaxCell": 0.5, "sentinel": 1000.0,
        "ao": { "taps": 5, "h0": 0.012, "hSpan": 0.11, "decay": 0.8, "gain": 2.2, "strength": 0.85 },
        "fillet": { "normalLean": 0.85, "minCells": 1.5 }, "cullInsideMass": 0.004,
        "regionSoftCells": 1.5, "regionSoftParam": 0.04, "ringVerts": { "min": 7, "max": 22 },
        "lod1RingScale": 0.5, "lod2DropRadiusRef": 0.02, "skinBlendS": 0.08 },
      "shading": { "materials": {
          "matte":    { "rough": 0.86, "spec": 0.20, "metal": 0.0, "back": 0.00 },
          "vinyl":    { "rough": 0.62, "spec": 0.35, "metal": 0.0, "back": 0.00 },
          "gloss":    { "rough": 0.30, "spec": 0.55, "metal": 0.0, "back": 0.00 },
          "gel":      { "rough": 0.20, "spec": 0.62, "metal": 0.0, "back": 0.40 },
          "metal":    { "rough": 0.40, "spec": 0.50, "metal": 0.80, "back": 0.00 },
          "membrane": { "rough": 0.70, "spec": 0.25, "metal": 0.0, "back": 0.55 },
          "crystal":  { "rough": 0.15, "spec": 0.70, "metal": 0.0, "back": 0.20 },
          "flame":    { "rough": 1.00, "spec": 0.00, "metal": 0.0, "back": 0.00 } },
        "emitMax": 4.0, "rimBase": 0.30, "rimDark": 0.50, "rimTint": 0.50, "darkLuma": 0.10,
        "tierGlow": [0.0, 0.15, 0.35, 0.60], "thinPx": 1.2, "thinRadiusMax": 0.25,
        "telegraphLean": [1.0, 0.38, 0.30], "corpseGrey": [0.30, 0.30, 0.30], "leanMinSaturation": 0.15,
        "ledger": { "telegraph": 0.35, "status": 0.25, "corpse": 0.70, "recoveryDesat": 0.30 } },
      "animation": { "turn": { "degPerSec": 540, "minDegPerSec": 180, "windupLockAt": 0.6 },
        "heading": { "tau": 0.12, "moveFrac": 0.15 }, "slopeTiltMaxDeg": 10, "slopeTiltGain": 0.5,
        "lod": { "a0Tiles": 20, "bossScale": 1.5, "a1Tiles": 48, "a2Tiles": 90, "hysteresis": 0.10, "a1Every": 2, "a2Every": 4 },
        "gaits": {
          "quad":      { "stride": 0.55, "duty": 0.65, "lift": 0.08, "trotStride": 0.85, "trotDuty": 0.50,
                         "walkBelow": 0.55, "trotAbove": 0.75,
                         "phases":     { "legH.L": 0.00, "legF.L": 0.25, "legH.R": 0.50, "legF.R": 0.75 },
                         "trotPhases": { "legF.L": 0.00, "legH.R": 0.00, "legF.R": 0.50, "legH.L": 0.50 } },
          "multipod6": { "stride": 0.40, "duty": 0.55, "lift": 0.12,
                         "phases": { "legF.R": 0.0, "legM.L": 0.0, "legH.R": 0.0, "legF.L": 0.5, "legM.R": 0.5, "legH.L": 0.5 } },
          "multipod8": { "stride": 0.36, "duty": 0.60, "lift": 0.10, "wave": 0.125 },
          "biped":     { "stride": 0.34, "duty": 0.60, "lift": 0.06, "armSwingDeg": 18, "pelvisRollDeg": 4,
                         "phases": { "leg.L": 0.0, "leg.R": 0.5 } },
          "hop":       { "every": 0.5, "squash": [0.86, 1.07], "stretch": [1.08, 0.96], "height": 0.10 },
          "slither":   { "wavelength": 0.6, "amplitudeDeg": 16 },
          "hover":     { "leanDegPerUnit": 6, "leanMaxDeg": 12, "dangleDeg": 10 } },
        "feet": { "settleSec": 0.25, "settleStepSec": 0.15, "pelvisDropMax": 0.25, "pelvisRiseMax": 0.10, "pelvisGain": 0.6,
                  "resetJump": 1.0, "stepErr": 0.45, "settleErr": 0.10, "strainMax": 0.95, "stanceStrain": 0.80,
                  "crouchMax": 0.15, "crouchStep": 0.005, "swingMinTicks": 3, "catchUpLift": 0.5, "skidTiltDeg": 8 },
        "idle": {
          "Breathe":     { "spinePitchDeg": 1.5, "hz": 0.30, "breathScale": 0.012, "tailSwayDeg": 6, "tailHz": 0.5 },
          "Pulse":       { "scale": 0.03, "hz": 0.6 },
          "Twitch":      { "deg": 8, "everySec": 1.7, "chance": 0.35, "flickFrac": 0.25 },
          "CorePulse":   { "emit": 0.2, "hz": 0.4 },
          "Sway":        { "rollDeg": 3, "hz": 0.35 },
          "HoverBob":    { "amp": 0.03, "hz": 0.5 },
          "Writhe":      { "deg": 12, "hz": 0.4 },
          "WeightShift": { "shift": 0.02, "hz": 0.15 },
          "Wobble":      { "yawDeg": 15, "hz": 0.5 } },
        "coilDepth": { "Unclaimed": 0.5, "Flick": 0.35, "Swing": 0.60, "Heave": 0.85, "Commit": 1.0 },
        "hit": { "flashMs": 80, "critFlashMs": 160, "inSec": 0.05, "outSec": 0.14, "squash": [0.90, 1.05],
                 "critSquash": [0.85, 1.08], "offsetVS": [0.04, 0.10], "offsetInSec": 0.08, "offsetOutSec": 0.18,
                 "stingMs": 40, "critStingMs": 70, "dotFlashMs": 40, "shiverDeg": 3, "shiverHz": 30, "shiverSec": 0.12,
                 "flinchDeg": 8 },
        "death": { "fallSec": 0.6, "greySec": 1.0, "holdSec": 5.0, "dissolveSec": 0.8, "supportSamples": 48 },
        "deathVerbs": {
          "ToppleSide": { "sec": 0.6, "deg": 80, "kneeDeg": 20, "neckDeg": -20 },
          "ToppleBack": { "sec": 0.6, "deg": 75, "kneeDeg": 30 },
          "Melt":       { "sec": 0.8, "y": 0.35, "xz": 1.25 },
          "Curl":       { "sec": 0.7, "rollDeg": 180, "kneeDeg": 120 },
          "Crumble":    { "sec": 0.6, "pitchDeg": 20, "sink": 0.2 },
          "Collapse":   { "sec": 0.6, "kneeDeg": 60, "spinePitchDeg": 40, "dissolveAt": 2.0 },
          "Disperse":   { "sec": 0.6, "rise": 0.1, "dissolveAt": 0.3, "dissolveSec": 1.2 },
          "Unravel":    { "sec": 0.6, "tendrilPitchDeg": -60, "toppleDeg": 45 },
          "Shrink":     { "sec": 0.3 } },
        "spawn": { "materializeSec": 0.4, "riseRef": 0.1 },
        "status": { "invisibleGhost": 0.85, "phasedGhost": 0.5, "stunDroopDeg": 15 },
        "flee": { "tiltDeg": 10, "headDeg": -10, "tailDeg": -20 },
        "limits": {
          "Spine":    [ { "cone": 25, "twist": 15 } ],
          "Neck":     [ { "cone": 45, "twist": 30 } ],
          "Head":     [ { "cone": 50, "twist": 40 } ],
          "Jaw":      [ { "hinge": [0, 40], "axis": [0, 0, -1] } ],
          "Tail":     [ { "cone": 50, "twist": 20 } ],
          "LegFore":  [ { "cone": 70, "twist": 20 }, { "cone": 150, "twist": 10 }, { "cone": 40, "twist": 10 } ],
          "LegMid":   [ { "cone": 70, "twist": 20 }, { "cone": 150, "twist": 10 }, { "cone": 40, "twist": 10 } ],
          "LegHind":  [ { "cone": 70, "twist": 20 }, { "cone": 150, "twist": 10 }, { "cone": 40, "twist": 10 } ],
          "Leg":      [ { "cone": 70, "twist": 20 }, { "cone": 150, "twist": 10 }, { "cone": 40, "twist": 10 } ],
          "Arm":      [ { "cone": 110, "twist": 40 }, { "cone": 150, "twist": 10 }, { "cone": 50, "twist": 30 } ],
          "Wing":     [ { "cone": 80, "twist": 30 } ],
          "Antenna":  [ { "cone": 40, "twist": 20 } ],
          "Mandible": [ { "hinge": [0, 45], "axis": [0, -1, 0] } ],
          "Tendril":  [ { "cone": 80, "twist": 30 } ],
          "Tentacle": [ { "cone": 90, "twist": 30 } ],
          "Stinger":  [ { "cone": 70, "twist": 20 } ],
          "Core":     [ { "cone": 0, "twist": 0 } ] },
        "scaleClamp": [0.8, 1.25], "lungeTiles": [0.15, 0.55], "lungeVS": 0.3,
        "coilMinWindupMs": 150, "recoveryOvershootDegPerLag": 60 },
      "strikeStyles": {
        "Aim":      { "reachCocked": 0.55, "reachStruck": 1.0, "raise": 0.0, "coilPull": 0.12, "lean": 0.0, "jawOpenDeg": 0 },
        "AimBoth":  { "reachCocked": 0.55, "reachStruck": 1.0, "raise": 0.25, "coilPull": 0.12, "lean": 0.1, "gap": 0.35 },
        "WhipOver": { "curlDeg": 110, "upDeg": 25, "dipDeg": 20, "clearance": 0.06, "coilPull": 0.08, "lean": 0.1 },
        "Spin":     { "lagDeg": 25, "coilPull": 0.05, "lean": 0.0 },
        "Stomp":    { "lift": 0.10, "pitchDeg": 8, "landSquash": [0.92, 1.05], "landSec": 0.12, "lean": 0.0 },
        "Surge":    { "lift": 0.12, "drop": 0.3, "lean": 0.0 },
        "Brace":    { "leanBackDeg": 8, "thrustDeg": 6, "armSpreadDeg": 35, "emitPulse": 0.8, "lean": 0.0 },
        "Bulge":    { "xz": 0.22, "y": -0.12, "coilXZ": 0.05, "coilY": -0.10, "lean": 0.0 } },
      "verbs": {
        "beast_bite": { "lean": 0.4, "jawOpenDeg": 35 },      "beast_claw": { "lean": 0.2, "raise": 0.35 },
        "beast_lunge": { "lean": 1.0, "jawOpenDeg": 25 },     "ooze_engulf": { "xz": 0.22, "y": -0.12 },
        "ooze_splash": { "xz": 0.16, "y": -0.08 },            "ooze_dissolve": { "xz": 0.25, "y": -0.18 },
        "insect_mandible": { "lean": 0.3, "jawOpenDeg": 40 }, "insect_sting": { "lean": 0.2 },
        "insect_charge": { "lean": 1.0 },                     "construct_slam": { "raise": 0.45, "lean": 0.15 },
        "construct_sweep": { "raise": 0.10, "lean": 0.10 },   "construct_smash": { "raise": 0.55, "lean": 0.20, "gap": 0.15 },
        "undead_swipe": { "raise": 0.15, "lean": 0.15 },      "undead_grab": { "raise": 0.10, "lean": 0.25, "gap": 0.35 },
        "undead_rend": { "raise": 0.20, "lean": 0.20, "gap": 0.45 }, "elemental_pulse": {},
        "elemental_blast": { "raise": 0.10 },                 "elemental_eruption": { "lift": 0.10 },
        "aberration_lash": { "lean": 0.1 },                   "aberration_warp_strike": { "lift": 0.08 },
        "aberration_devour": { "lean": 0.6, "jawOpenDeg": 30 }, "dragon_bite": { "lean": 0.5, "jawOpenDeg": 40 },
        "dragon_breath": { "lean": 0.1, "jawOpenDeg": 30 },   "dragon_tail_sweep": {},
        "humanoid_swing": { "raise": 0.20 },                  "humanoid_thrust": { "lean": 0.40 },
        "humanoid_overhead": { "raise": 0.60, "lean": 0.15, "gap": 0.12 } },
      "caps": { "apexVS": 1.6, "reachHurtbox": 1.9, "skirtHurtbox": 1.1 },
      "tierModulation": { "limbThicknessPerTier": 0.12, "headRatioPerTier": -0.05, "stanceWidthPerTier": 0.08,
        "archetype": { "structure": { "rotJitterDeg": [8, 12] },
                       "deliberate":{ "rotJitterDeg": [8, 14] },
                       "pressure":  { "rotJitterDeg": [10, 16] },
                       "volatile":  { "rotJitterDeg": [14, 22] } },
        "countPerTier": 0.35 },
      "plans": {
        "biped": {
          "units": "H", "fit": 0.85, "gait": "biped", "idle": "WeightShift", "death": "ToppleBack",
          "stances": {
            "heavy": { "bones": [
                { "id": "spine", "role": "Spine", "ctrl": [[0,0.40,0],[0,0.56,0],[0,0.74,0],[0,0.86,0]], "joints": [0,1,2] },
                { "id": "neck", "role": "Neck", "parent": "spine", "parentJoint": 2, "ctrl": [[0,0.86,0],[0.02,0.92,0]], "joints": [0] },
                { "id": "head", "role": "Head", "parent": "neck", "parentJoint": 0, "ctrl": [[0.02,0.92,0],[0.08,1.04,0]], "joints": [0] },
                { "id": "jaw", "role": "Jaw", "parent": "head", "parentJoint": 0, "ctrl": [[0.06,0.94,0],[0.12,0.92,0]], "joints": [0] },
                { "id": "arm.R", "role": "Arm", "parent": "spine", "parentJoint": 2, "mirror": true, "joints": [0,1,2],
                  "ctrl": [[0,0.84,0.34],[0.02,0.58,0.42],[0.06,0.34,0.44],[0.08,0.24,0.44]] },
                { "id": "leg.R", "role": "Leg", "parent": "spine", "parentJoint": 0, "mirror": true, "joints": [0,1,2],
                  "ctrl": [[0,0.40,0.13],[0.02,0.24,0.16],[0,0.08,0.17],[0.09,0.03,0.17]], "foot": [0.05,0,0.17] } ],
              "thickness": { "Arm": 1.5, "Leg": 1.4 } },
            "upright": { "bones": [
                { "id": "spine", "role": "Spine", "ctrl": [[0,0.50,0],[0,0.64,0],[0.01,0.78,0],[0.02,0.90,0]], "joints": [0,1,2] },
                { "id": "neck", "role": "Neck", "parent": "spine", "parentJoint": 2, "ctrl": [[0.02,0.90,0],[0.03,0.98,0]], "joints": [0] },
                { "id": "head", "role": "Head", "parent": "neck", "parentJoint": 0, "ctrl": [[0.03,0.98,0],[0.06,1.20,0]], "joints": [0] },
                { "id": "jaw", "role": "Jaw", "parent": "head", "parentJoint": 0, "ctrl": [[0.06,1.04,0],[0.12,1.02,0]], "joints": [0] },
                { "id": "arm.R", "role": "Arm", "parent": "spine", "parentJoint": 2, "mirror": true, "joints": [0,1,2],
                  "ctrl": [[0,0.92,0.20],[0.01,0.72,0.24],[0.02,0.54,0.25],[0.04,0.46,0.25]] },
                { "id": "leg.R", "role": "Leg", "parent": "spine", "parentJoint": 0, "mirror": true, "joints": [0,1,2],
                  "ctrl": [[0,0.50,0.09],[0.02,0.27,0.10],[0,0.07,0.10],[0.07,0.02,0.10]], "foot": [0.03,0,0.10] } ],
              "thickness": {} } },
          "default": { "parts": [
            { "id": "torso", "kind": "loft", "bone": "spine", "prof": [[0,0.12,0.14],[0.5,0.13,0.17],[1,0.12,0.18]], "swatch": "body" },
            { "id": "neck", "kind": "loft", "bone": "neck", "prof": [[0,0.06,0.06],[1,0.055,0.055]], "join": { "part": "torso", "k": 0.04 }, "swatch": "body" },
            { "id": "head", "kind": "blob", "center": { "bone": "head", "s": 0.35 }, "radii": [0.09,0.10,0.09], "rides": "head.0",
              "join": { "part": "neck", "k": 0.04 }, "swatch": "body" },
            { "id": "jawlow", "kind": "loft", "bone": "jaw", "prof": [[0,0.04,0.035],[1,0.02,0.018]], "join": { "part": "head", "k": 0.02 }, "swatch": "body" },
            { "id": "eye.R", "kind": "blob", "fuse": "detail", "mirror": true, "center": { "bone": "head", "s": 0.6, "off": [0.06,0.02,0.04] },
              "radii": [0.015,0.015,0.015], "rides": "head.0", "swatch": "eye" },
            { "id": "arm.R", "kind": "loft", "bone": "arm.R", "mirror": true, "prof": [[0,0.06,0.06],[0.5,0.055,0.055],[1,0.05,0.05]],
              "join": { "part": "torso", "k": 0.04 }, "swatch": "body" },
            { "id": "hand.R", "kind": "blob", "mirror": true, "center": { "bone": "arm.R", "s": 1 }, "radii": [0.06,0.05,0.05], "rides": "arm.R.2",
              "join": { "part": "arm.R", "k": 0.02 }, "swatch": "body" },
            { "id": "leg.R", "kind": "loft", "bone": "leg.R", "mirror": true, "prof": [[0,0.08,0.08],[0.5,0.065,0.065],[1,0.055,0.055]],
              "join": { "part": "torso", "k": 0.05 }, "swatch": "body" },
            { "id": "foot.R", "kind": "blob", "mirror": true, "center": { "bone": "leg.R", "s": 1, "off": [0.03,-0.02,0] }, "radii": [0.08,0.035,0.05],
              "e": 2.4, "rides": "leg.R.2", "join": { "part": "leg.R", "k": 0.02 }, "swatch": "body" } ] },
          "sockets": {
            "MAW":    { "joint": "head.0", "bone": "head", "s": 0.9, "off": [0.04, -0.03, 0] },
            "HAND.R": { "bone": "arm.R", "tip": true },
            "HAND.L": { "bone": "arm.L", "tip": true },
            "LIMB.R": { "joint": "leg.R.2", "foot": true },
            "CORE":   { "joint": "spine.2", "off": [0.08, 0, 0] },
            "BASE":   { "joint": "root", "at": [0, 0, 0] } },
          "required": { "roles": ["Spine", "Neck", "Head", "Jaw", "Arm", "Arm", "Leg", "Leg"], "sockets": ["MAW", "CORE", "BASE"] } } },
      "modules": {
        "core.eye": { "plans": ["biped"], "anchor": { "socket": "CORE", "off": [0.1, 0, 0] }, "remove": ["head", "eye.R", "jawlow"],
          "parts": [ { "id": "coreeye", "kind": "blob", "center": [0,0,0], "radii": [0.22,0.22,0.22], "swatch": "body" },
                     { "id": "coreeyelens", "kind": "blob", "fuse": "detail", "center": [0.2,0,0], "radii": [0.02,0.06,0.06], "swatch": "glow" } ] },
        "plates.rock": { "plans": ["biped", "quadruped"], "anchor": { "bone": "Spine", "s": 0.8 },
          "parts": [ { "gen": "scatter", "id": "rock", "count": [6, 9], "host": "torso",
                       "template": { "kind": "facet", "sides": 5, "radius": 0.07, "halfDepth": 0.03, "jitter": 0.15 },
                       "sink": [0.2, 0.3], "swatch": "light" } ] },
        "pauldrons.slab": { "plans": ["biped"], "requires": ["Arm"], "anchor": { "bone": "Arm", "ctrl": 0 },
          "parts": [ { "id": "pauldron.R", "kind": "slab", "mirror": true, "center": [0,0.05,0.02], "half": [0.13,0.14,0.07],
                       "bevel": 0.03, "taper": 0.25, "rot": [28,0,-8], "join": { "part": "torso", "k": 0.03 }, "swatch": "light" } ] },
        "bracers.slab": { "plans": ["biped"], "requires": ["Arm"], "anchor": { "bone": "Arm", "ctrl": 2 },
          "parts": [ { "id": "bracer.R", "kind": "slab", "mirror": true, "center": [0,0,0], "half": [0.10,0.15,0.05],
                       "bevel": 0.03, "taper": 0.3, "swatch": "light" } ] },
        "crystal.studs": { "plans": ["biped", "quadruped"], "anchor": { "polyline": [ { "bone": "Spine", "s": 0.4 }, { "bone": "Spine", "s": 1.0 } ] },
          "parts": [ { "gen": "scatter", "id": "studs", "count": [5, 9], "host": "torso", "where": { "ny": [0.2, 1] },
                       "template": { "kind": "facet", "sides": 5, "radius": 0.04, "tip": [0.07, 0], "jitter": 0.2 }, "swatch": "glow" } ] },
        "eyes.glow": { "plans": ["biped", "quadruped"], "anchor": "none", "palette": { "eye": { "emit": 0.9 } } } },
      "categories": {
        "construct": {
          "plan": "biped", "stance": "heavy", "archetype": "structure", "idle": "CorePulse", "death": "Crumble",
          "palette": {
            "body":   { "hex": "#7E6E78", "mat": "matte" },
            "belly":  { "alias": "light" },
            "dark":   { "hex": "#3D3548", "mat": "matte" },
            "light":  { "hex": "#A8969A", "mat": "matte" },
            "accent": { "hex": "#B0A6AA", "mat": "metal" },
            "bone":   { "alias": "light" },
            "eye":    { "element": true, "mat": "gloss", "emit": 1.0 },
            "glow":   { "element": true },
            "flame":  { "element": true },
            "mane":   { "alias": "light" },
            "horn":   { "alias": "accent" },
            "nose":   { "alias": "dark" } },
          "ladder": { "1": ["core.eye"], "2": ["plates.rock"], "3": ["pauldrons.slab", "bracers.slab"], "4": ["crystal.studs"] },
          "defaultStrike": { "prefs": ["HAND.R", "CORE"], "style": "Aim" } } },
      "families": {},
      "lexicon": {
        "planVotes": { "name": 1.0, "id": 1.0, "tag": 0.75 },
        "planPrecedence": ["dragon", "serpent", "multipod8", "multipod6", "floater", "blob", "quadruped", "biped"],
        "planNouns": {}, "moduleNouns": {}, "virtualModules": { "wings": {} }, "elementShapes": {}, "colourWords": {},
        "negation": { "suffix": "less", "phrases": ["no", "without"] } },
      "abilities": {}
    }
    """;

    /// <summary>creature-species-golems.json with Appendix A's golem_stone, verbatim.</summary>
    private const string GolemsJson = """
    {
      "metadata": { "version": "1.0", "purpose": "p", "degrade": "d", "strict": "s", "units": "u" },
      "species": {
        "golem_stone": {
          "plan": "biped", "stance": "heavy", "units": "H", "fit": 0.85,
          "idle": "CorePulse", "death": "Crumble", "rim": 0.30, "bodySwatch": "stone",
          "gait": { "stride": 0.30, "duty": 0.65, "lift": 0.05 },
          "review": {
            "features": ["sphere core with a glowing orange-yellow eye",
                         "oversized slab shoulders rising to head height",
                         "heavy bracer forearms over short legs with stubby hands hanging low",
                         "rock cap plates on top of the core"],
            "camera": { "az": 30, "pitch": -6, "fov": 38 } },
          "palette": {
            "stone":  { "hex": "#6E5E62", "mat": "matte", "_art": "#7E6E78" },
            "light":  { "hex": "#8E7D80", "mat": "matte", "_art": "#A8969A" },
            "joint":  { "hex": "#3D3548", "mat": "matte" },
            "bolt":   { "hex": "#B0A6AA", "mat": "metal" },
            "eye":    { "hex": "#FFE45A", "mat": "gloss", "emit": 1.0 },
            "eyerim": { "hex": "#FF6A2A", "mat": "gloss", "emit": 0.55 } },
          "bones": [
            { "id": "spine", "role": "Spine", "ctrl": [[0,0.40,0],[0,0.52,0],[0,0.68,0]], "joints": [0,1] },
            { "id": "arm.R", "role": "Arm", "parent": "spine", "parentJoint": 1, "mirror": true,
              "ctrl": [[0,0.80,0.31],[0.012,0.66,0.355],[0.03,0.54,0.375],[0.085,0.315,0.392],[0.10,0.265,0.40]], "joints": [0,2,3] },
            { "id": "leg.R", "role": "Leg", "parent": "spine", "parentJoint": 0, "mirror": true,
              "ctrl": [[0,0.40,0.10],[0.02,0.26,0.145],[0,0.10,0.165],[0.10,0.035,0.17]], "joints": [0,1,2], "foot": [0.035,0,0.17] } ],
          "parts": [
            { "id": "core", "kind": "blob", "center": [0,0.68,0], "radii": [0.225,0.225,0.225], "rides": "spine.1", "swatch": "stone",
              "regions": [ { "kind": "set", "swatch": "light", "when": { "ly": [0.72,1] } },
                           { "kind": "crack", "swatch": "joint", "freq": 9, "width": 0.012 } ] },
            { "gen": "scatter", "id": "capplates", "count": [5,6], "host": "core", "where": { "ly": [0.55,1] },
              "template": { "kind": "slab", "half": [0.09,0.022,0.11], "bevel": 0.012 }, "size": [0.8,1.2], "sink": [0.20,0.25], "swatch": "light",
              "module": "plates.rock" },
            { "id": "bezel", "kind": "facet", "center": [0.212,0.655,0], "rot": [0,0,-90], "sides": 8, "radius": 0.115, "halfDepth": 0.03, "rides": "spine.1", "swatch": "light" },
            { "id": "eye", "kind": "blob", "fuse": "detail", "center": [0.236,0.655,0], "radii": [0.02,0.066,0.066], "rides": "spine.1", "swatch": "eye",
              "regions": [ { "kind": "set", "swatch": "eyerim", "when": { "rYZ": [0.79,1] } } ] },
            { "id": "bolt0.R", "kind": "blob", "fuse": "detail", "mirror": true, "center": [0.245,0.715,0.06], "radii": [0.017,0.017,0.017], "rides": "spine.1", "swatch": "bolt" },
            { "id": "bolt1.R", "kind": "blob", "fuse": "detail", "mirror": true, "center": [0.245,0.595,0.06], "radii": [0.017,0.017,0.017], "rides": "spine.1", "swatch": "bolt" },
            { "id": "waist", "kind": "loft", "ctrl": [[0,0.52,0],[0,0.44,0]], "rides": "spine.0", "frame": "rmf", "ref": [1,0,0],
              "prof": [[0,0.14,0.15],[1,0.135,0.145]], "caps": ["flat","flat"], "join": { "part": "core", "k": 0.03 }, "swatch": "joint" },
            { "id": "skirt", "kind": "slab", "center": [0.01,0.385,0], "half": [0.12,0.085,0.185], "bevel": 0.025, "taper": -0.22, "rides": "spine.0",
              "join": { "part": "waist", "k": 0.02 }, "swatch": "stone",
              "regions": [ { "kind": "set", "swatch": "joint", "when": { "lx": [0.9,1], "lz": [-0.12,0.12], "ly": [-0.45,0.35] } } ] },
            { "id": "leg.R", "kind": "loft", "bone": "leg.R", "span": [0,0.72], "mirror": true, "prof": [[0,0.095,0.09],[0.5,0.088,0.082],[1,0.09,0.085]],
              "join": { "part": "skirt", "k": 0.03 }, "swatch": "stone" },
            { "id": "knee.R", "kind": "facet", "mirror": true, "center": [0.085,0.25,0.15], "rot": [0,0,-90], "sides": 6, "radius": 0.09, "halfDepth": 0.024, "rides": "leg.R.1", "swatch": "light" },
            { "id": "boot.R", "kind": "blob", "mirror": true, "center": [0.035,0.058,0.17], "radii": [0.125,0.062,0.08], "e": 2.6, "rides": "leg.R.2",
              "join": { "part": "leg.R", "k": 0.03 }, "swatch": "stone", "regions": [ { "kind": "set", "swatch": "light", "when": { "lx": [0.45,1] } } ] },
            { "id": "pauldron.R", "kind": "slab", "mirror": true, "center": [-0.01,0.86,0.28], "half": [0.13,0.16,0.07], "bevel": 0.035, "taper": 0.28, "rot": [28,0,-8],
              "rides": "spine.1", "join": { "part": "core", "k": 0.03 }, "swatch": "light", "module": "pauldrons.slab" },
            { "id": "pauldron2.R", "kind": "slab", "mirror": true, "center": [0,0.80,0.33], "half": [0.11,0.08,0.06], "bevel": 0.03, "taper": 0.2, "rot": [40,0,-5],
              "rides": "arm.R.0", "join": { "part": "pauldron.R", "k": 0.02 }, "swatch": "stone", "module": "pauldrons.slab" },
            { "id": "fin.R", "kind": "loft", "fuse": "detail", "mirror": true, "ctrl": [[-0.13,0.96,0.25],[-0.04,1.07,0.26],[0.08,0.98,0.25]], "rides": "spine.1",
              "frame": "rmf", "ref": [0,0,1], "prof": [[0,0.03,0.05],[1,0.026,0.045]], "superN": 4, "caps": ["flat","flat"], "swatch": "light",
              "module": "pauldrons.slab" },
            { "id": "arm.R", "kind": "loft", "bone": "arm.R", "mirror": true, "prof": [[0,0.078,0.078],[0.45,0.072,0.072],[0.55,0.078,0.078],[1,0.088,0.088]],
              "join": { "part": "pauldron.R", "k": 0.025 }, "swatch": "stone" },
            { "id": "bracer.R", "kind": "slab", "mirror": true, "center": [0.06,0.44,0.44], "half": [0.10,0.17,0.05], "bevel": 0.035, "taper": 0.35, "rot": [12,0,-12],
              "rides": "arm.R.2", "join": { "part": "arm.R", "k": 0.012 }, "swatch": "light", "module": "bracers.slab" },
            { "id": "palm.R", "kind": "blob", "mirror": true, "center": [0.10,0.265,0.40], "radii": [0.095,0.075,0.065], "rides": "arm.R.3",
              "join": { "part": "arm.R", "k": 0.02 }, "swatch": "stone" },
            { "id": "finger0.R", "kind": "loft", "fuse": "detail", "mirror": true, "ctrl": [[0.045,0.27,0.392],[0.057,0.205,0.39],[0.065,0.1595,0.362]], "rides": "arm.R.3",
              "frame": "rmf", "ref": [1,0,0], "prof": [[0,0.029,0.029],[1,0.025,0.025]], "join": { "part": "palm.R", "k": 0.02 }, "swatch": "stone" },
            { "id": "finger1.R", "kind": "loft", "fuse": "detail", "mirror": true, "ctrl": [[0.081,0.27,0.392],[0.093,0.205,0.39],[0.101,0.14,0.362]], "rides": "arm.R.3",
              "frame": "rmf", "ref": [1,0,0], "prof": [[0,0.029,0.029],[1,0.025,0.025]], "join": { "part": "palm.R", "k": 0.02 }, "swatch": "stone" },
            { "id": "finger2.R", "kind": "loft", "fuse": "detail", "mirror": true, "ctrl": [[0.117,0.27,0.392],[0.129,0.205,0.39],[0.137,0.14,0.362]], "rides": "arm.R.3",
              "frame": "rmf", "ref": [1,0,0], "prof": [[0,0.029,0.029],[1,0.025,0.025]], "join": { "part": "palm.R", "k": 0.02 }, "swatch": "stone" },
            { "id": "finger3.R", "kind": "loft", "fuse": "detail", "mirror": true, "ctrl": [[0.153,0.27,0.392],[0.165,0.205,0.39],[0.173,0.1595,0.362]], "rides": "arm.R.3",
              "frame": "rmf", "ref": [1,0,0], "prof": [[0,0.029,0.029],[1,0.025,0.025]], "join": { "part": "palm.R", "k": 0.02 }, "swatch": "stone" } ],
          "sockets": {
            "HAND.R": { "joint": "arm.R.3", "at": [0.10,0.265,0.40] },
            "HAND.L": { "joint": "arm.L.3", "at": [0.10,0.265,-0.40] },
            "MAW":    { "joint": "spine.1", "at": [0.26,0.655,0] },
            "CORE":   { "joint": "spine.1", "at": [0.12,0.66,0] },
            "LIMB.R": { "joint": "leg.R.2", "foot": true },
            "BASE":   { "joint": "root", "at": [0,0,0] } } } } }
    """;

    /// <summary>The W1f fixture's shape (spec 10): spec 2.6's quadruped plan with its roleMap, and Appendix B's
    /// wolf_grey, verbatim. Loaded as an extra file.</summary>
    private const string WolfJson = """
    {
      "plans": {
        "quadruped": {
          "units": "BL", "fit": 0.70, "gait": "quad", "idle": "Breathe", "death": "ToppleSide",
          "default": { "from": "wolf_grey",
                       "keep": ["torso", "neck", "skull", "snout", "jawlow", "nose", "eye.R", "pupil.R", "ear.R", "legF.R", "legH.R", "pawF.R", "pawH.R", "tail"],
                       "roleMap": { "body": "body", "dark": "dark", "white": "belly", "pink": "accent", "nose": "nose", "eye": "eye", "pupil": "nose", "tailtip": "light" } },
          "required": { "roles": ["Spine", "Neck", "Head", "Jaw", "Tail", "LegFore", "LegFore", "LegHind", "LegHind"], "sockets": ["MAW", "CORE", "BASE"] } } },
      "species": {
        "wolf_grey": {
          "plan": "quadruped", "units": "BL", "fit": 0.70, "idle": "Breathe", "death": "ToppleSide", "rim": 0.30, "bodySwatch": "body",
          "review": {
            "features": ["tall pointed ears with pink inner faces", "long tapered snout with a black nose",
                         "bushy drooping tail with a clumped tip", "white chest ruff", "white socks"],
            "camera": { "az": 35, "pitch": -8, "fov": 35 } },
          "palette": {
            "body":    { "hex": "#6B7682", "mat": "vinyl", "rough": 0.72, "spec": 0.28, "_art": "#66788A" },
            "dark":    { "hex": "#4E5760", "mat": "vinyl", "rough": 0.75 },
            "white":   { "hex": "#CFC8BA", "mat": "matte", "rough": 0.80, "spec": 0.22 },
            "pink":    { "hex": "#B06A6E", "mat": "vinyl" },
            "nose":    { "hex": "#221A1D", "mat": "gloss", "rough": 0.22, "spec": 0.60 },
            "eye":     { "hex": "#C9A24A", "mat": "gloss", "emit": 0.06 },
            "pupil":   { "hex": "#140F10", "mat": "gloss" },
            "tailtip": { "hex": "#6C7A88", "mat": "vinyl" } },
          "bones": [
            { "id": "spine", "role": "Spine", "ctrl": [[-0.34,0.78,0],[-0.16,0.775,0],[0.04,0.765,0],[0.20,0.77,0],[0.32,0.80,0]], "joints": [1,3] },
            { "id": "neck", "role": "Neck", "parent": "spine", "parentJoint": 3, "ctrl": [[0.22,0.86,0],[0.36,0.99,0],[0.46,1.11,0]], "joints": [0,1] },
            { "id": "head", "role": "Head", "parent": "neck", "parentJoint": 1, "ctrl": [[0.48,1.14,0],[0.93,1.08,0]], "joints": [0] },
            { "id": "jaw", "role": "Jaw", "parent": "head", "parentJoint": 0, "ctrl": [[0.64,1.10,0],[0.90,1.05,0]], "joints": [0] },
            { "id": "tail", "role": "Tail", "parent": "spine", "parentJoint": 1,
              "ctrl": [[-0.42,0.86,0],[-0.60,0.78,0],[-0.72,0.58,0],[-0.79,0.40,0],[-0.88,0.30,0]], "joints": [0,1,2,3] },
            { "id": "legF.R", "role": "LegFore", "parent": "spine", "parentJoint": 3, "mirror": true,
              "ctrl": [[0.22,0.72,0.125],[0.25,0.47,0.135],[0.24,0.24,0.14],[0.26,0.09,0.14]], "joints": [0,1,2], "foot": [0.30,0,0.14] },
            { "id": "legH.R", "role": "LegHind", "parent": "spine", "parentJoint": 1, "mirror": true,
              "ctrl": [[-0.24,0.74,0.12],[-0.12,0.50,0.135],[-0.27,0.27,0.14],[-0.235,0.09,0.14]], "joints": [0,1,2], "foot": [-0.20,0,0.14] } ],
          "parts": [
            { "id": "torso", "kind": "loft", "bone": "spine", "prof": [[0,0.175,0.16],[0.22,0.19,0.175],[0.5,0.172,0.152],[0.78,0.245,0.195],[1,0.22,0.18]],
              "sag": [[0,0],[0.5,0],[0.8,-0.035],[1,-0.02]], "swatch": "body",
              "regions": [ { "kind": "set", "swatch": "white", "when": { "s": [0.62,1], "cos": [-1,-0.2] } },
                           { "kind": "set", "swatch": "white", "when": { "s": [0.9,1], "cos": [-1,0.4] } },
                           { "kind": "set", "swatch": "white", "when": { "s": [0.28,0.62], "cos": [-1,-0.78] } },
                           { "kind": "set", "swatch": "dark", "when": { "s": [0,0.5], "cos": [0.6,1] } } ] },
            { "id": "neck", "kind": "loft", "bone": "neck", "prof": [[0,0.16,0.14],[1,0.14,0.13]], "join": { "part": "torso", "k": 0.10 }, "swatch": "body",
              "regions": [ { "kind": "set", "swatch": "white", "when": { "cos": [-1,-0.25] } } ] },
            { "id": "skull", "kind": "blob", "center": [0.55,1.25,0], "radii": [0.245,0.215,0.23], "rides": "head.0", "join": { "part": "neck", "k": 0.07 }, "swatch": "body",
              "regions": [ { "kind": "set", "swatch": "white", "when": { "ly": [-1,-0.28] } },
                           { "kind": "set", "swatch": "white", "when": { "lx": [0.5,1], "ly": [-1,0.12] } } ] },
            { "id": "snout", "kind": "loft", "ctrl": [[0.66,1.19,0],[0.79,1.135,0],[0.89,1.10,0]], "rides": "head.0", "frame": "sagittal",
              "prof": [[0,0.125,0.12],[0.55,0.095,0.088],[1,0.07,0.06]], "join": { "part": "skull", "k": 0.05 }, "swatch": "white",
              "regions": [ { "kind": "set", "swatch": "body", "when": { "cos": [0.55,1], "s": [0,0.85] } } ] },
            { "id": "jawlow", "kind": "loft", "ctrl": [[0.64,1.08,0],[0.78,1.05,0],[0.88,1.04,0]], "rides": "jaw.0", "frame": "sagittal",
              "prof": [[0,0.07,0.06],[1,0.035,0.03]], "join": { "part": "snout", "k": 0.03 }, "swatch": "white" },
            { "id": "nose", "kind": "blob", "fuse": "detail", "center": [0.945,1.115,0], "radii": [0.045,0.038,0.05], "rides": "head.0", "swatch": "nose" },
            { "id": "eye.R", "kind": "blob", "fuse": "detail", "mirror": true, "center": [0.715,1.30,0.12], "radii": [0.032,0.04,0.032], "rides": "head.0", "swatch": "eye" },
            { "id": "pupil.R", "kind": "blob", "fuse": "detail", "mirror": true, "center": [0.737,1.302,0.132], "radii": [0.017,0.026,0.017], "rides": "head.0", "swatch": "pupil" },
            { "id": "ear.R", "kind": "loft", "fuse": "detail", "mirror": true, "ctrl": [[0.50,1.37,0.115],[0.48,1.51,0.175],[0.46,1.64,0.23]], "rides": "head.0",
              "frame": "rmf", "ref": [1,0,0], "prof": [[0,0.05,0.13],[0.45,0.04,0.09],[1,0.004,0.006]], "caps": ["round","point"], "flare": 0.15, "swatch": "body",
              "regions": [ { "kind": "set", "swatch": "pink", "when": { "cos": [0.35,1], "s": [0.08,0.82] } } ] },
            { "id": "legF.R", "kind": "loft", "bone": "legF.R", "mirror": true, "prof": [[0,0.135,0.115],[0.3,0.112,0.095],[0.62,0.086,0.08],[1,0.08,0.075]],
              "join": { "part": "torso", "k": 0.09 }, "swatch": "body", "regions": [ { "kind": "set", "swatch": "white", "when": { "s": [0.72,1] } } ] },
            { "id": "legH.R", "kind": "loft", "bone": "legH.R", "mirror": true, "prof": [[0,0.17,0.14],[0.28,0.125,0.10],[0.55,0.088,0.08],[1,0.08,0.075]],
              "join": { "part": "torso", "k": 0.09 }, "swatch": "body", "regions": [ { "kind": "set", "swatch": "white", "when": { "s": [0.74,1] } } ] },
            { "id": "pawF.R", "kind": "blob", "mirror": true, "center": [0.30,0.06,0.14], "radii": [0.12,0.062,0.09], "rides": "legF.R.2",
              "join": { "part": "legF.R", "k": 0.05 }, "swatch": "white" },
            { "id": "pawH.R", "kind": "blob", "mirror": true, "center": [-0.20,0.06,0.14], "radii": [0.12,0.062,0.09], "rides": "legH.R.2",
              "join": { "part": "legH.R", "k": 0.05 }, "swatch": "white" },
            { "id": "tail", "kind": "loft", "bone": "tail", "prof": [[0,0.075,0.075],[0.3,0.115,0.105],[0.6,0.145,0.13],[0.85,0.125,0.11],[1,0.05,0.05]],
              "join": { "part": "torso", "k": 0.06 }, "swatch": "dark", "regions": [ { "kind": "set", "swatch": "tailtip", "when": { "s": [0.88,1] } } ] },
            { "gen": "clump", "id": "tailtuft", "count": 5, "anchor": [[-0.855,0.325,0]], "dir": [-0.62,-0.70,0], "spreadDeg": 30, "len": 0.15, "radius": 0.045,
              "flat": 0.5, "sag": 0.05, "rides": "tail.3", "swatch": "tailtip" },
            { "gen": "clump", "id": "ruff", "count": 9, "anchor": [[0.62,1.06,0],[0.40,0.68,0]], "lateral": 0.18, "dir": [0.40,-0.85,0], "fanZ": 1.4, "len": 0.17,
              "bump": 0.25, "falloff": 0.16, "radius": 0.10, "flat": 0.42, "sag": 0.15, "rides": "spine.3", "host": "torso", "swatch": "white", "lod2": true,
              "module": "ruff.chest" },
            { "gen": "clump", "id": "cheek.R", "mirror": true, "count": 4, "anchor": [[0.58,1.16,0.17],[0.47,1.00,0.19]], "lateral": 0.01, "dir": [-0.45,-0.35,0.85],
              "len": 0.13, "radius": 0.075, "rides": "head.0", "swatch": "white" },
            { "gen": "clump", "id": "neckside.R", "mirror": true, "count": 4, "anchor": [[0.44,0.98,0.14],[0.33,0.84,0.17]], "lateral": 0.01, "dir": [-0.35,-0.65,0.7],
              "len": 0.14, "radius": 0.08, "rides": "neck.0", "swatch": "white" } ],
          "sockets": {
            "MAW":    { "joint": "head.0", "at": [0.93,1.07,0] },
            "LIMB.F": { "joint": "legF.R.2", "foot": true },
            "LIMB.R": { "joint": "legH.R.2", "foot": true },
            "TAIL":   { "bone": "tail", "tip": true },
            "CORE":   { "joint": "spine.3", "at": [0.12,0.76,0] },
            "BASE":   { "joint": "root", "at": [0,0,0] } } } } }
    """;

    /// <summary>Spec 11's flame_probe, verbatim, as W1f's fixture holds it.</summary>
    private const string FlameJson = """
    {
      "species": {
        "flame_probe": {
          "plan": "biped", "stance": "heavy", "units": "H", "fit": 0.85,
          "idle": "CorePulse", "death": "Crumble", "rim": 0.30, "bodySwatch": "stone",
          "gait": { "kind": "none" },
          "review": { "features": ["pink flame aura rising behind a stone core"], "camera": { "az": 30, "pitch": -6, "fov": 38 } },
          "palette": {
            "stone": { "hex": "#6E5E62", "mat": "matte" },
            "aura":  { "hex": "#F883B5", "mat": "flame", "emit": 0.9 } },
          "bones": [ { "id": "spine", "role": "Spine", "ctrl": [[0,0.40,0],[0,0.52,0],[0,0.68,0]], "joints": [0,1] } ],
          "parts": [
            { "id": "core", "kind": "blob", "center": [0,0.55,0], "radii": [0.25,0.30,0.25], "rides": "spine.1", "swatch": "stone" },
            { "gen": "clump", "id": "aura", "count": 7, "anchor": [[-0.16,0.50,0]], "lateral": 0.36, "fanZ": 1.1, "dir": [-0.15,1,0],
              "len": 0.72, "falloff": 0.35, "radius": 0.09, "flat": 0.15, "sag": -0.1, "ref": [0,0,1], "rides": "spine.1",
              "swatch": "aura", "sway": 0.5, "lod2": true } ],
          "sockets": {
            "MAW":  { "joint": "spine.1", "at": [0.25,0.55,0] },
            "CORE": { "joint": "spine.1", "at": [0.12,0.55,0] },
            "BASE": { "joint": "root", "at": [0,0,0] } } } } }
    """;

    private readonly string _root;
    private JsonObject _bodies = Parse(BodiesJson);
    private JsonObject _golems = Parse(GolemsJson);
    private JsonObject _wolf = Parse(WolfJson);
    private JsonObject _flame = Parse(FlameJson);

    public BodyConfigTests()
    {
        // Unique per test instance (xunit builds one per test), so parallel cases never share files.
        _root = Path.Combine(Path.GetTempPath(), "g1-bodyconfig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "Definitions.JSON"));
        Directory.CreateDirectory(Path.Combine(_root, "fixtures"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    private string DefPath(string name) => Path.Combine(_root, "Definitions.JSON", name);

    private void WriteText(string path, string text) => File.WriteAllText(path, text);

    private void WriteJson(string path, JsonObject o) => File.WriteAllText(path, o.ToJsonString());

    /// <summary>Writes the current fixture objects and loads them the way tests and BodyLab do (spec 10 W1f):
    /// the shipped pair from Definitions.JSON, the wolf and flame fixtures as extra files.</summary>
    private (BodyConfig? Cfg, string? Warning, IReadOnlyList<string> Notices) LoadAll(bool wolf = true, bool flame = true, bool writeBodies = true)
    {
        if (writeBodies) WriteJson(DefPath("creature-bodies.json"), _bodies);
        WriteJson(DefPath("creature-species-golems.json"), _golems);
        var extras = new List<string>();
        if (wolf)
        {
            var p = Path.Combine(_root, "fixtures", "wolf_grey.probe.json");
            WriteJson(p, _wolf);
            extras.Add(p);
        }
        if (flame)
        {
            var p = Path.Combine(_root, "fixtures", "flame_probe.json");
            WriteJson(p, _flame);
            extras.Add(p);
        }
        return BodyConfig.Load(_root, extras);
    }

    private static JsonObject Row(JsonObject file, string id) => file["species"]![id]!.AsObject();

    private static JsonObject PartNode(JsonObject row, string id)
        => row["parts"]!.AsArray().First(p => p!["id"]!.GetValue<string>() == id)!.AsObject();

    private static JsonObject BoneNode(JsonObject row, string id)
        => row["bones"]!.AsArray().First(p => p!["id"]!.GetValue<string>() == id)!.AsObject();

    private static string Dump(IEnumerable<string> lines) => "\n  " + string.Join("\n  ", lines);

    /// <summary>Every entry the loader marked invalid, as "kind id: reason".</summary>
    private static List<string> Invalid(BodyConfig cfg)
    {
        var list = new List<string>();
        list.AddRange(cfg.Plans.Where(kv => kv.Value.InvalidReason is not null).Select(kv => $"plans {kv.Key}: {kv.Value.InvalidReason}"));
        list.AddRange(cfg.Modules.Where(kv => kv.Value.InvalidReason is not null).Select(kv => $"modules {kv.Key}: {kv.Value.InvalidReason}"));
        list.AddRange(cfg.Categories.Where(kv => kv.Value.InvalidReason is not null).Select(kv => $"categories {kv.Key}: {kv.Value.InvalidReason}"));
        list.AddRange(cfg.Families.Where(kv => kv.Value.InvalidReason is not null).Select(kv => $"families {kv.Key}: {kv.Value.InvalidReason}"));
        list.AddRange(cfg.Species.Where(kv => kv.Value.InvalidReason is not null).Select(kv => $"species {kv.Key}: {kv.Value.InvalidReason}"));
        return list;
    }

    private static BodyConfig Loaded((BodyConfig? Cfg, string? Warning, IReadOnlyList<string> Notices) r)
    {
        Assert.True(r.Cfg is not null, $"config did not load: {r.Warning}{Dump(r.Notices)}");
        Assert.Null(r.Warning);
        return r.Cfg!;
    }

    private static Color Hex(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f, 1f);

    // ---- the fixture loads clean ------------------------------------------------------------------

    /// <summary>The whole fixture set (spec 2.4 blocks, Appendix A, Appendix B + the quadruped plan, spec 11)
    /// loads with zero notices and zero invalid entries: the literal JSON the spec prints is exactly what the
    /// loader accepts, key for key.</summary>
    [Fact]
    public void TheSpecsLiteralRowsLoadWithZeroNoticesAndZeroInvalidEntries()
    {
        var r = LoadAll();
        var cfg = Loaded(r);
        Assert.True(r.Notices.Count == 0, "notices:" + Dump(r.Notices));
        var invalid = Invalid(cfg);
        Assert.True(invalid.Count == 0, "invalid entries:" + Dump(invalid));
        Assert.Equal(new[] { "flame_probe", "golem_stone", "wolf_grey" }, cfg.Species.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new[] { "biped", "quadruped" }, cfg.Plans.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("creature-species-golems.json", cfg.Species["golem_stone"].SourceFile);
        Assert.Equal("wolf_grey.probe.json", cfg.Species["wolf_grey"].SourceFile);
    }

    /// <summary>Global blocks carry spec 2.4's numbers into the right fields, including the heterogeneous
    /// ones (a hop table has no stride, a Twitch has no hz) and the pairs (hop squash is (y, xz); the hit
    /// squash is (along, across)). Values are the spec's, read by hand.</summary>
    [Fact]
    public void GlobalBlocksCarryTheSpecsValues()
    {
        var cfg = Loaded(LoadAll());
        Assert.Equal(new[] { 88, 44, 22 }, cfg.Mesher.GridLod);
        Assert.Equal(new[] { 80, 72, 64, 56 }, cfg.Mesher.GridFallback);
        Assert.Equal(18000, cfg.Mesher.VertBudget.Lod0Boss);
        Assert.Equal(0.11f, cfg.Mesher.Ao.HSpan);
        Assert.Equal(22, cfg.Mesher.RingVerts.Max);
        Assert.Equal(0.08f, cfg.Mesher.SkinBlendS);

        Assert.Equal(8, cfg.Shading.Materials.Count);
        Assert.Equal(0.40f, cfg.Shading.Materials[MatClass.Gel].Back);
        Assert.Equal(0.80f, cfg.Shading.Materials[MatClass.Metal].Metal);
        Assert.Equal(new[] { 0f, 0.15f, 0.35f, 0.60f }, cfg.Shading.TierGlow);
        Assert.Equal(new Color(1.0f, 0.38f, 0.30f, 1f), cfg.Shading.TelegraphLean);
        Assert.Equal(0.30f, cfg.Shading.Ledger.RecoveryDesat);

        var a = cfg.Animation;
        Assert.Equal(540f, a.Turn.DegPerSec);
        Assert.Equal(4, a.Lod.A2Every);
        Assert.Equal(0.5f, a.Gaits[GaitKind.Quad].TrotPhases!["legF.R"]);
        Assert.Equal(0.25f, a.Gaits[GaitKind.Quad].Phases!["legF.L"]);
        Assert.Equal(0.125f, a.Gaits[GaitKind.Multipod8].Wave);
        Assert.Null(a.Gaits[GaitKind.Multipod8].Phases);
        Assert.Equal((0.86f, 1.07f), a.Gaits[GaitKind.Hop].Squash!.Value);
        Assert.Equal((1.08f, 0.96f), a.Gaits[GaitKind.Hop].Stretch!.Value);
        Assert.Null(a.Gaits[GaitKind.Hop].Stride);
        Assert.Equal(10f, a.Gaits[GaitKind.Hover].DangleDeg);
        Assert.Equal(3, a.Feet.SwingMinTicks);
        Assert.Equal(0.35f, a.Idle[IdleVerb.Twitch].Chance);
        Assert.Equal(0f, a.Idle[IdleVerb.Twitch].Hz);
        Assert.Equal(15f, a.Idle[IdleVerb.Wobble].YawDeg);
        Assert.Equal(0.85f, a.CoilDepth[WindupBand.Heave]);
        Assert.Equal(5, a.CoilDepth.Count);
        Assert.Equal((0.90f, 1.05f), a.Hit.Squash);
        Assert.Equal((0.04f, 0.10f), a.Hit.OffsetVS);
        Assert.Equal(48, a.Death.SupportSamples);
        Assert.Equal(1.2f, a.DeathVerbs[DeathVerb.Disperse].DissolveSec);
        Assert.Equal(0.3f, a.DeathVerbs[DeathVerb.Disperse].DissolveAt);
        Assert.Equal(2.0f, a.DeathVerbs[DeathVerb.Collapse].DissolveAt);
        Assert.Null(a.DeathVerbs[DeathVerb.Melt].DissolveAt);
        Assert.Equal(-60f, a.DeathVerbs[DeathVerb.Unravel].TendrilPitchDeg);
        Assert.Equal(-20f, a.Flee.TailDeg);
        Assert.Equal(17, a.Limits.Count);
        Assert.Equal(new JointLimit(0f, 0f, new Vector3(0f, 0f, -1f), 0f, 40f), a.Limits[BoneRole.Jaw].Single());
        Assert.Equal(new JointLimit(0f, 0f, new Vector3(0f, -1f, 0f), 0f, 45f), a.Limits[BoneRole.Mandible].Single());
        Assert.Equal(3, a.Limits[BoneRole.LegFore].Length);
        Assert.Equal(new JointLimit(150f, 10f, null, 0f, 0f), a.Limits[BoneRole.LegFore][1]);
        Assert.Equal((0.8f, 1.25f), a.ScaleClamp);
        Assert.Equal(60f, a.RecoveryOvershootDegPerLag);

        Assert.Equal(8, cfg.StrikeStyles.Count);
        Assert.Equal((0.92f, 1.05f), cfg.StrikeStyles[StrikeStyle.Stomp].LandSquash!.Value);
        Assert.Equal(0.12f, cfg.StrikeStyles[StrikeStyle.Stomp].LandSec);
        Assert.Null(cfg.StrikeStyles[StrikeStyle.Aim].Gap);
        Assert.Equal(-0.10f, cfg.StrikeStyles[StrikeStyle.Bulge].CoilY);
        Assert.Equal(27, cfg.Verbs.Count);
        Assert.Equal(new[] { "gap", "lean", "raise" }, cfg.Verbs["construct_smash"].DefinedKeys().OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(0.55f, cfg.Verbs["construct_smash"].Raise);
        Assert.Empty(cfg.Verbs["elemental_pulse"].DefinedKeys());

        Assert.Equal(1.1f, cfg.Caps.SkirtHurtbox);
        Assert.Equal((14f, 22f), cfg.TierModulation.Archetype["volatile"].RotJitterDeg);
        Assert.Equal(0.35f, cfg.TierModulation.CountPerTier);
        Assert.Equal(0.75f, cfg.Lexicon.PlanVotes.Tag);
        Assert.Equal("biped", cfg.Lexicon.PlanPrecedence[^1]);
        Assert.Equal("less", cfg.Lexicon.Negation.Suffix);
        Assert.Equal(new[] { "no", "without" }, cfg.Lexicon.Negation.Phrases);
        Assert.Empty(cfg.Lexicon.VirtualModules["wings"]);
        Assert.Equal("1.0", cfg.Metadata.Version);
    }

    /// <summary>Appendix A, field by field where the loader decides something: hex channels (#6E5E62 is
    /// 110/94/98), the role-driven frame default (Spine sagittal, Arm rmf), the joint lists, the scatter's
    /// template and ranges, the region forms, the facet and loft optional keys and their App. A defaults, the
    /// socket forms, and a gait override with no kind.</summary>
    [Fact]
    public void GolemStoneParsesAsAppendixAWritesIt()
    {
        var g = Loaded(LoadAll()).Species["golem_stone"];
        Assert.Equal("biped", g.Plan);
        Assert.Equal("heavy", g.Stance);
        Assert.Equal("H", g.Units);
        Assert.Equal(0.85f, g.Fit);
        Assert.Equal(IdleVerb.CorePulse, g.Idle);
        Assert.Equal(DeathVerb.Crumble, g.Death);
        Assert.Equal(0.30f, g.Rim);
        Assert.Equal("stone", g.BodySwatch);
        Assert.Equal(4, g.Review!.Features.Count);
        Assert.Equal((30f, -6f, 38f), (g.Review.Camera.Az, g.Review.Camera.Pitch, g.Review.Camera.Fov));

        Assert.Equal(new[] { "bolt", "eye", "eyerim", "joint", "light", "stone" }, g.Palette.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(Hex(110, 94, 98), g.Palette["stone"].Hex);
        Assert.Equal(MatClass.Matte, g.Palette["stone"].Mat);
        Assert.Null(g.Palette["stone"].Emit);
        Assert.Equal(Hex(255, 228, 90), g.Palette["eye"].Hex);
        Assert.Equal(1.0f, g.Palette["eye"].Emit);
        Assert.Equal(0.55f, g.Palette["eyerim"].Emit);
        Assert.Equal(MatClass.Metal, g.Palette["bolt"].Mat);

        Assert.Equal(3, g.Bones!.Count);
        var spine = g.Bones[0].Def;
        Assert.Equal(("spine", BoneRole.Spine, FrameMode.Sagittal), (spine.Id, spine.Role, spine.Frame));
        Assert.Null(spine.Parent);
        Assert.Equal(new[] { 0, 1 }, spine.Joints);
        Assert.Equal(new Vector3(1f, 0f, 0f), spine.RmfRef);
        var arm = g.Bones[1];
        Assert.True(arm.Mirror);
        Assert.Equal(("arm.R", FrameMode.Rmf, "spine", 1), (arm.Def.Id, arm.Def.Frame, arm.Def.Parent, arm.Def.ParentJoint));
        Assert.Equal(new[] { 0, 2, 3 }, arm.Def.Joints);
        Assert.Equal(5, arm.Def.Ctrl.Length);
        Assert.Equal(new Vector3(0.10f, 0.265f, 0.40f), arm.Def.Ctrl[4]);
        var leg = g.Bones[2].Def;
        Assert.Equal(new Vector3(0.035f, 0f, 0.17f), leg.Foot);
        Assert.Equal(1f, leg.ScaleLen);

        Assert.Equal(21, g.Parts!.Count);
        var core = Assert.IsType<BlobSpec>(g.Parts[0]);
        Assert.Equal(new Vector3(0f, 0.68f, 0f), core.Center);
        Assert.Null(core.CenterOn);
        Assert.Equal(2f, core.E);
        Assert.Equal(Vector3.Zero, core.Rot);
        Assert.Equal("spine.1", core.Rides);
        Assert.Equal(2, core.Regions.Count);
        Assert.Equal(RegionKind.Set, core.Regions[0].Kind);
        Assert.Equal("light", core.Regions[0].Swatch);
        Assert.Equal((0.72f, 1f), core.Regions[0].When.LocalY);
        Assert.Null(core.Regions[0].When.S);
        Assert.Equal(0f, core.Regions[0].Soft);
        Assert.Equal((RegionKind.Crack, "joint", 9f, 0.012f), (core.Regions[1].Kind, core.Regions[1].Swatch, core.Regions[1].Freq, core.Regions[1].Width));

        var plates = Assert.IsType<ScatterSpec>(g.Parts[1]);
        Assert.Equal((5, 6), plates.Count);
        Assert.Equal("core", plates.Host);
        Assert.Equal((0.55f, 1f), plates.Where!.LocalY);
        Assert.Equal((0.8f, 1.2f), plates.Size);
        Assert.Equal((0.20f, 0.25f), plates.Sink);
        Assert.Equal("plates.rock", plates.Module);
        Assert.Equal("light", plates.Swatch);
        var plate = Assert.IsType<SlabSpec>(Assert.Single(plates.Template.Parts));
        Assert.Equal(new Vector3(0.09f, 0.022f, 0.11f), plate.Half);
        Assert.Equal(0.012f, plate.Bevel);
        Assert.Equal("", plate.Swatch);
        Assert.Equal("", plate.Id);

        var bezel = Assert.IsType<FacetSpec>(g.Parts[2]);
        Assert.Equal((8, 0.115f, 0.03f, new Vector3(0f, 0f, -90f)), (bezel.Sides, bezel.Radius, bezel.HalfDepth, bezel.Rot));
        Assert.Equal((0f, 0f, 0f), (bezel.TipTop, bezel.TipBottom, bezel.Jitter));
        var eye = Assert.IsType<BlobSpec>(g.Parts[3]);
        Assert.Equal(Fuse.Detail, eye.Fuse);
        Assert.Equal((0.79f, 1f), eye.Regions[0].When.LocalRadialYZ);
        Assert.True(g.Parts[4].Mirror);
        var waist = Assert.IsType<LoftSpec>(g.Parts[6]);
        Assert.Equal((CapKind.Flat, CapKind.Flat), (waist.CapStart, waist.CapEnd));
        Assert.Equal(FrameMode.Rmf, waist.Frame);
        Assert.Equal(("core", 0.03f), (waist.JoinPart, waist.JoinK));
        Assert.Equal(2f, waist.SuperN);
        Assert.Equal(new ProfileKey(1f, 0.135f, 0.145f), waist.Prof[1]);
        var skirt = Assert.IsType<SlabSpec>(g.Parts[7]);
        Assert.Equal(-0.22f, skirt.Taper);
        Assert.Equal((0.9f, 1f), skirt.Regions[0].When.LocalX);
        Assert.Equal((-0.12f, 0.12f), skirt.Regions[0].When.LocalZ);
        var legLoft = Assert.IsType<LoftSpec>(g.Parts[8]);
        Assert.Equal(("leg.R", (0f, 0.72f)), (legLoft.Bone, legLoft.Span));
        Assert.Null(legLoft.Ctrl);
        Assert.Null(legLoft.Frame);
        Assert.Null(legLoft.Rides);
        Assert.Equal((CapKind.Round, CapKind.Round), (legLoft.CapStart, legLoft.CapEnd));
        Assert.Equal(2.6f, Assert.IsType<BlobSpec>(g.Parts[10]).E);
        Assert.Equal(4f, Assert.IsType<LoftSpec>(g.Parts[13]).SuperN);
        Assert.Equal(new Vector3(0f, 0f, 1f), Assert.IsType<LoftSpec>(g.Parts[13]).Ref);

        Assert.Equal(6, g.Sockets.Count);
        Assert.Equal("arm.R.3", g.Sockets[BodySocket.HandR].Joint);
        Assert.Equal(new Vector3(0.10f, 0.265f, 0.40f), g.Sockets[BodySocket.HandR].At);
        Assert.True(g.Sockets[BodySocket.LimbR].Foot);
        Assert.Null(g.Sockets[BodySocket.LimbR].At);
        Assert.Equal(("root", Vector3.Zero), (g.Sockets[BodySocket.Base].Joint, g.Sockets[BodySocket.Base].At!.Value));

        Assert.NotNull(g.Gait);
        Assert.Null(g.Gait!.Kind);
        Assert.Equal((0.30f, 0.65f, 0.05f), (g.Gait.Stride!.Value, g.Gait.Duty!.Value, g.Gait.Lift!.Value));
        Assert.Null(g.Gait.Phases);
        Assert.Empty(g.Add);
        Assert.Empty(g.Modules);
    }

    /// <summary>Appendix B's generators and the defaults E2 of Appendix C relies on: cheek.R and neckside.R
    /// set neither sag nor flat, so they take 0.15 and 0.6; a clump len of one number is the constant ramp
    /// (a, a); the tail tip socket is the {bone, tip} form; the quadruped plan's copy form keeps its roleMap.</summary>
    [Fact]
    public void WolfGreyAndTheQuadrupedPlanParseAsAppendixBAndSpec26WriteThem()
    {
        var cfg = Loaded(LoadAll());
        var w = cfg.Species["wolf_grey"];
        var tuft = Assert.IsType<ClumpSpec>(w.Parts!.Single(p => p.Id == "tailtuft"));
        Assert.Equal((5, 5), tuft.Count);
        Assert.Equal((0.15f, 0.15f), tuft.Len);
        Assert.Equal(new[] { new Vector3(-0.855f, 0.325f, 0f) }, tuft.Anchor);
        Assert.Equal((30f, 0.5f, 0.05f, 0f), (tuft.SpreadDeg, tuft.Flat, tuft.Sag, tuft.Lateral));
        Assert.Equal(new Vector3(0f, 1f, 0f), tuft.Ref);
        Assert.Null(tuft.DirTo);
        Assert.Null(tuft.Host);
        var ruff = Assert.IsType<ClumpSpec>(w.Parts!.Single(p => p.Id == "ruff"));
        Assert.True(ruff.Lod2);
        Assert.Equal(("torso", "ruff.chest", 1.4f, 0.16f), (ruff.Host, ruff.Module, ruff.FanZ, ruff.Falloff));
        var cheek = Assert.IsType<ClumpSpec>(w.Parts!.Single(p => p.Id == "cheek.R"));
        Assert.True(cheek.Mirror);
        Assert.Equal((0.15f, 0.6f), (cheek.Sag, cheek.Flat));
        var ear = Assert.IsType<LoftSpec>(w.Parts!.Single(p => p.Id == "ear.R"));
        Assert.Equal((CapKind.Round, CapKind.Point, 0.15f), (ear.CapStart, ear.CapEnd, ear.Flare));
        var torso = Assert.IsType<LoftSpec>(w.Parts!.Single(p => p.Id == "torso"));
        Assert.Equal(4, torso.Sag.Length);
        Assert.Equal(new SagKey(0.8f, -0.035f), torso.Sag[2]);
        Assert.Equal((-1f, -0.78f), torso.Regions[2].When.CosTheta);
        Assert.Equal(FrameMode.Sagittal, w.Bones!.Single(b => b.Def.Id == "jaw").Def.Frame);
        Assert.Equal(FrameMode.Rmf, w.Bones!.Single(b => b.Def.Id == "legF.R").Def.Frame);
        Assert.Equal(new[] { 0, 1, 2, 3 }, w.Bones!.Single(b => b.Def.Id == "tail").Def.Joints);
        var tail = w.Sockets[BodySocket.Tail];
        Assert.Equal(("tail", true, (string?)null), (tail.Bone, tail.Tip, tail.Joint));
        Assert.Equal(Hex(0xCF, 0xC8, 0xBA), w.Palette["white"].Hex);
        Assert.Equal(0.22f, w.Palette["white"].Spec);

        var q = cfg.Plans["quadruped"];
        Assert.Equal(("BL", 0.70f, GaitKind.Quad, IdleVerb.Breathe, DeathVerb.ToppleSide), (q.Units, q.Fit, q.Gait, q.Idle, q.Death));
        Assert.Equal("wolf_grey", q.Default.From);
        Assert.Equal(14, q.Default.Keep.Count);
        Assert.Equal("belly", q.Default.RoleMap["white"]);
        Assert.Equal(9, q.Required.Roles.Count);
        Assert.Equal(new[] { BodySocket.Maw, BodySocket.Core, BodySocket.Base }, q.Required.Sockets);
        Assert.Null(q.InvalidReason);
    }

    /// <summary>The biped plan: stances hold their own bones, the thickness map is keyed by role, the default is
    /// the explicit form, blob centres ride {bone, s, off}, and the sockets take the bone-relative forms of 2.6.</summary>
    [Fact]
    public void BipedPlanStancesDefaultAndSocketsParse()
    {
        var b = Loaded(LoadAll()).Plans["biped"];
        Assert.Equal(new[] { "heavy", "upright" }, b.Stances.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(6, b.Stances["heavy"].Bones.Count);
        Assert.Equal(1.5f, b.Stances["heavy"].Thickness[BoneRole.Arm]);
        Assert.Empty(b.Stances["upright"].Thickness);
        Assert.Null(b.Default.From);
        Assert.Equal(9, b.Default.Parts.Count);
        var head = Assert.IsType<BlobSpec>(b.Default.Parts.Single(p => p.Id == "head"));
        Assert.Equal(new BonePoint("head", 0.35f, Vector3.Zero), head.CenterOn);
        var foot = Assert.IsType<BlobSpec>(b.Default.Parts.Single(p => p.Id == "foot.R"));
        Assert.Equal(new BonePoint("leg.R", 1f, new Vector3(0.03f, -0.02f, 0f)), foot.CenterOn);
        var maw = b.Sockets[BodySocket.Maw];
        Assert.Equal(("head.0", "head", 0.9f, new Vector3(0.04f, -0.03f, 0f)), (maw.Joint, maw.Bone, maw.S!.Value, maw.Off!.Value));
        Assert.True(b.Sockets[BodySocket.HandL].Tip);
        Assert.Equal(new Vector3(0.08f, 0f, 0f), b.Sockets[BodySocket.Core].Off);
        Assert.Null(b.Sockets[BodySocket.Core].At);
    }

    // ---- notices --------------------------------------------------------------------------------------

    /// <summary>Spec 2.3's own example: an unknown key is exactly one notice, in exactly this text, and it does
    /// not invalidate the row. A '_' key is documentation and produces nothing.</summary>
    [Fact]
    public void AnUnknownKeyProducesExactlyOneNoticeNamingItsPath()
    {
        PartNode(Row(_wolf, "wolf_grey"), "ear.R")["tipRadus"] = 0.004;
        PartNode(Row(_wolf, "wolf_grey"), "ear.R")["_why"] = "documentation";
        var r = LoadAll();
        var cfg = Loaded(r);
        Assert.Equal(new[] { "[body] unknown key 'tipRadus' in species wolf_grey.parts[ear.R]" }, r.Notices);
        Assert.Null(cfg.Species["wolf_grey"].InvalidReason);
    }

    /// <summary>Unknown keys are reported at every depth, with the path the reader was at: a region's when, a
    /// global block, a plan socket, a file's top level. Five problems, five notices, nothing merged away.</summary>
    [Fact]
    public void UnknownKeysAreReportedAtEveryDepth()
    {
        ((JsonObject)PartNode(Row(_golems, "golem_stone"), "core")["regions"]![0]!["when"]!)["lyy"] = new JsonArray(0, 1);
        _bodies["mesher"]!["gridLOD"] = 1;
        _bodies["plans"]!["biped"]!["sockets"]!["CORE"]!["offset"] = new JsonArray(0, 0, 0);
        _bodies["colour"] = "#FFFFFF";
        _wolf["modules"] = new JsonObject();
        var r = LoadAll();
        Loaded(r);
        Assert.Equal(new[]
        {
            "[body] unknown key 'gridLOD' in mesher",
            "[body] unknown key 'offset' in plans biped.sockets.CORE",
            "[body] unknown key 'colour' in creature-bodies.json",
            "[body] unknown key 'lyy' in species golem_stone.parts[core].regions[0].when",
            "[body] unknown key 'modules' in wolf_grey.probe.json",
        }, r.Notices);
    }

    /// <summary>D20 forbids a built-in copy of the numbers, so a global key the spec ships is reported when it
    /// is absent rather than read as a silent zero.</summary>
    [Fact]
    public void AMissingGlobalKeyIsANoticeNotASilentZero()
    {
        _bodies["mesher"]!.AsObject().Remove("skinBlendS");
        _bodies["animation"]!["idle"]!.AsObject().Remove("Wobble");
        var r = LoadAll();
        Loaded(r);
        Assert.Equal(new[] { "[body] missing key 'skinBlendS' in mesher", "[body] missing key 'Wobble' in animation.idle" }, r.Notices);
    }

    /// <summary>Each idle and death verb reads only its own keys (spec 2.4, 5.4a), and each gait table only its
    /// own: hz belongs to eight idle verbs but not to Twitch, and wave is multipod8's, not quad's.</summary>
    [Fact]
    public void AKeyOfAnotherVerbOrGaitIsAnUnknownKey()
    {
        _bodies["animation"]!["idle"]!["Twitch"]!["hz"] = 1.0;
        _bodies["animation"]!["deathVerbs"]!["Shrink"]!["kneeDeg"] = 5;
        _bodies["animation"]!["gaits"]!["quad"]!["wave"] = 0.1;
        var r = LoadAll();
        var cfg = Loaded(r);
        Assert.Equal(new[]
        {
            "[body] unknown key 'wave' in animation.gaits.quad",
            "[body] unknown key 'hz' in animation.idle.Twitch",
            "[body] unknown key 'kneeDeg' in animation.deathVerbs.Shrink",
        }, r.Notices);
        Assert.Equal(0f, cfg.Animation.Idle[IdleVerb.Twitch].Hz);
        Assert.Null(cfg.Animation.Gaits[GaitKind.Quad].Wave);
    }

    /// <summary>Spec 2.5: a species gait override may set only keys of its own gait's table. golem_stone's
    /// kind comes from its plan (biped), which has no wave: reported and cleared, never carried silently.</summary>
    [Fact]
    public void ASpeciesGaitKeyOutsideItsGaitTableIsReportedAndCleared()
    {
        Row(_golems, "golem_stone")["gait"]!["wave"] = 0.2;
        var r = LoadAll();
        var cfg = Loaded(r);
        Assert.Equal(new[] { "[body] key 'wave' in species golem_stone.gait is not a key of the biped gait table (spec 2.5); ignored" }, r.Notices);
        Assert.Null(cfg.Species["golem_stone"].Gait!.Wave);
        Assert.Equal(0.30f, cfg.Species["golem_stone"].Gait!.Stride);
    }

    // ---- invalid entries ------------------------------------------------------------------------------

    /// <summary>A missing required key invalidates the entry that holds it - and only that entry - with a
    /// reason naming the key and its path, and one notice reports it.</summary>
    [Fact]
    public void AMissingRequiredKeyInvalidatesItsEntry()
    {
        PartNode(Row(_golems, "golem_stone"), "core").Remove("swatch");
        var r = LoadAll();
        var cfg = Loaded(r);
        var reason = cfg.Species["golem_stone"].InvalidReason;
        Assert.Equal("missing required key 'swatch' in species golem_stone.parts[core]", reason);
        Assert.Equal(new[] { "[body] invalid species golem_stone: missing required key 'swatch' in species golem_stone.parts[core]" }, r.Notices);
        Assert.Null(cfg.Species["wolf_grey"].InvalidReason);
        Assert.Null(cfg.Species["flame_probe"].InvalidReason);
        // The malformed part is kept, not dropped: the row is loaded-and-invalid, never silently thinner.
        Assert.Equal(21, cfg.Species["golem_stone"].Parts!.Count);
    }

    /// <summary>bodySwatch and review are required on every species row (spec 2.5); a part with no kind cannot
    /// be read at all, and its other keys are not piled on as unknown-key noise over the one real reason.</summary>
    [Fact]
    public void BodySwatchReviewAndKindAreRequired()
    {
        Row(_golems, "golem_stone").Remove("bodySwatch");
        Row(_flame, "flame_probe").Remove("review");
        PartNode(Row(_wolf, "wolf_grey"), "nose").Remove("kind");
        var r = LoadAll();
        var cfg = Loaded(r);
        Assert.Equal("missing required key 'bodySwatch' in species golem_stone", cfg.Species["golem_stone"].InvalidReason);
        Assert.Equal("missing required key 'review' in species flame_probe", cfg.Species["flame_probe"].InvalidReason);
        Assert.Equal("missing required key 'kind' in species wolf_grey.parts[nose]", cfg.Species["wolf_grey"].InvalidReason);
        // The quadruped plan copies from wolf_grey, so it cannot build its default either: a dependent entry is
        // invalid too, and says whose fault it is.
        Assert.Equal("plans quadruped.default.from names species row 'wolf_grey', which is invalid", cfg.Plans["quadruped"].InvalidReason);
        Assert.Equal(new[]
        {
            "[body] invalid plans quadruped: plans quadruped.default.from names species row 'wolf_grey', which is invalid",
            "[body] invalid species flame_probe: missing required key 'review' in species flame_probe",
            "[body] invalid species golem_stone: missing required key 'bodySwatch' in species golem_stone",
            "[body] invalid species wolf_grey: missing required key 'kind' in species wolf_grey.parts[nose]",
        }, r.Notices);
    }

    /// <summary>Spec 2.3: numbers must be finite and fixed-length arrays are length-checked. 1e39 is a finite
    /// double and an infinite float, so the check has to run after the narrowing.</summary>
    [Fact]
    public void NumbersMustBeFiniteAndFixedArraysLengthChecked()
    {
        PartNode(Row(_golems, "golem_stone"), "core")["radii"] = new JsonArray(0.225, 0.225);
        PartNode(Row(_wolf, "wolf_grey"), "nose")["center"] = new JsonArray(0.945, 1e39, 0);
        Row(_flame, "flame_probe")["fit"] = "0.85";
        var cfg = Loaded(LoadAll());
        Assert.Equal("species golem_stone.parts[core].radii must be an array of 3 numbers", cfg.Species["golem_stone"].InvalidReason);
        Assert.Equal("species wolf_grey.parts[nose].center[1] must be a finite number", cfg.Species["wolf_grey"].InvalidReason);
        Assert.Equal("species flame_probe.fit must be a number", cfg.Species["flame_probe"].InvalidReason);
    }

    /// <summary>An enum value outside its closed set is a malformed value, not a default: a role typo does not
    /// quietly become Spine, and a plan's gait typo does not become None.</summary>
    [Fact]
    public void AnEnumValueOutsideItsSetInvalidatesTheEntry()
    {
        BoneNode(Row(_golems, "golem_stone"), "arm.R")["role"] = "arm";
        _bodies["plans"]!["biped"]!["gait"] = "walk";
        var cfg = Loaded(LoadAll());
        Assert.StartsWith("species golem_stone.bones[arm.R].role 'arm' is not one of Spine|Neck|", cfg.Species["golem_stone"].InvalidReason);
        Assert.Equal("plans biped.gait 'walk' is not one of none|quad|multipod6|multipod8|biped|hop|slither|hover", cfg.Plans["biped"].InvalidReason);
    }

    /// <summary>Spec 2.3: a duplicate EnemyId across species files marks the row invalid, naming both files;
    /// the same holds between a species file and an extra file.</summary>
    [Fact]
    public void ADuplicateEnemyIdAcrossSpeciesFilesIsRejected()
    {
        var copy = new JsonObject { ["species"] = new JsonObject { ["golem_stone"] = Row(_golems, "golem_stone").DeepClone() } };
        copy["metadata"] = _golems["metadata"]!.DeepClone();
        WriteJson(DefPath("creature-species-void.json"), copy);
        var extra = new JsonObject { ["species"] = new JsonObject { ["flame_probe"] = Row(_flame, "flame_probe").DeepClone() } };
        var r = LoadAll();
        var cfg = Loaded(r);
        Assert.Equal("duplicate EnemyId 'golem_stone' in creature-species-golems.json and creature-species-void.json; both rows are invalid (spec 2.3)",
                     cfg.Species["golem_stone"].InvalidReason);
        Assert.Null(cfg.Species["wolf_grey"].InvalidReason);

        var p = Path.Combine(_root, "fixtures", "flame_again.json");
        WriteJson(p, extra);
        var flame = Path.Combine(_root, "fixtures", "flame_probe.json");
        var r2 = BodyConfig.Load(_root, new[] { flame, p });
        Assert.Equal("duplicate EnemyId 'flame_probe' in flame_probe.json and flame_again.json; both rows are invalid (spec 2.3)",
                     Loaded(r2).Species["flame_probe"].InvalidReason);
    }

    /// <summary>EveryLegBoneHasAFoot (spec 9.1, 2.4): a leg-role bone has a foot unless its row's gait is hover,
    /// and exactly 3 joints. The row's gait comes from the row's own gait.kind, else from its plan (golem_stone:
    /// biped). The independent checker passes on the spec's rows and names a foot removed in memory.</summary>
    [Fact]
    public void EveryLegBoneHasAFoot()
    {
        var clean = Loaded(LoadAll());
        Assert.Empty(FootProblems(clean));
        clean.Species["golem_stone"].Bones![2] = new BoneSpec { Def = clean.Species["golem_stone"].Bones![2].Def with { Foot = null }, Mirror = true };
        clean.Plans["biped"].Stances["upright"].Bones[5] = new BoneSpec { Def = clean.Plans["biped"].Stances["upright"].Bones[5].Def with { Joints = new[] { 0, 1 } }, Mirror = true };
        Assert.Equal(new[] { "species golem_stone: leg.R has no foot", "plans biped: leg.R has 2 joints" }, FootProblems(clean));

        BoneNode(Row(_golems, "golem_stone"), "leg.R").Remove("foot");
        var cfg = Loaded(LoadAll());
        Assert.Equal("species golem_stone.bones[leg.R] is a Leg bone with no foot (required unless the gait is hover, spec 2.4)",
                     cfg.Species["golem_stone"].InvalidReason);

        Row(_golems, "golem_stone")["gait"]!["kind"] = "hover";
        Row(_golems, "golem_stone")["gait"]!.AsObject().Remove("stride");
        Row(_golems, "golem_stone")["gait"]!.AsObject().Remove("duty");
        Row(_golems, "golem_stone")["gait"]!.AsObject().Remove("lift");
        var hover = LoadAll();
        Assert.Null(Loaded(hover).Species["golem_stone"].InvalidReason);
        Assert.Empty(hover.Notices);

        BoneNode(Row(_wolf, "wolf_grey"), "legF.R")["joints"] = new JsonArray(0, 1);
        Assert.Equal("species wolf_grey.bones[legF.R] is a LegFore bone with 2 joints; a leg has exactly 3 (hip, knee, ankle: its IK is two-bone, spec 2.4)",
                     Loaded(LoadAll()).Species["wolf_grey"].InvalidReason);
    }

    /// <summary>Spec 2.4 bone defaults: joints are every control index but the last; frame is sagittal for the
    /// midline roles and rmf otherwise; ref is (1, 0, 0). And joints must lie inside ctrl.</summary>
    [Fact]
    public void BoneDefaultsAndJointRanges()
    {
        BoneNode(Row(_wolf, "wolf_grey"), "tail").Remove("joints");
        BoneNode(Row(_golems, "golem_stone"), "arm.R")["joints"] = new JsonArray(0, 2, 5);
        var cfg = Loaded(LoadAll());
        Assert.Equal(new[] { 0, 1, 2, 3 }, cfg.Species["wolf_grey"].Bones!.Single(b => b.Def.Id == "tail").Def.Joints);
        Assert.Equal(FrameMode.Sagittal, cfg.Species["wolf_grey"].Bones!.Single(b => b.Def.Id == "tail").Def.Frame);
        Assert.Equal("species golem_stone.bones[arm.R].joints 5 is outside ctrl[0..4]", cfg.Species["golem_stone"].InvalidReason);
    }

    /// <summary>D38: species palette keys may not contain ':', because "role:&lt;name&gt;" is the namespace
    /// of the 12 category roles in the recipe palette.</summary>
    [Fact]
    public void PaletteKeysHaveNoColon()
    {
        var clean = Loaded(LoadAll());
        Assert.Empty(ColonProblems(clean));
        clean.Species["wolf_grey"].Palette["x:y"] = new PaletteEntry();
        Assert.Equal(new[] { "wolf_grey: x:y" }, ColonProblems(clean));

        Row(_golems, "golem_stone")["palette"]!["role:light"] = new JsonObject { ["hex"] = "#FFFFFF", ["mat"] = "matte" };
        Assert.Equal("species golem_stone.palette key 'role:light' contains ':' (reserved for role:<name>, D38)",
                     Loaded(LoadAll()).Species["golem_stone"].InvalidReason);
    }

    /// <summary>D37 / spec 2.4 / spec 3.1: every flame swatch must emit - a species swatch, and a category role
    /// that names mat "flame" (the flame role itself is fixed at emit 1.0) - and a part using one can never be
    /// MASS. flame_probe itself is valid (its aura is a clump of flame tufts, emit 0.9).</summary>
    [Fact]
    public void FlameSwatchesAreEmissiveAndNeverMass()
    {
        var clean = Loaded(LoadAll());
        Assert.Empty(FlameProblems(clean));
        clean.Species["flame_probe"].Palette["aura"].Emit = 0f;
        clean.Categories["construct"].Palette["accent"] = new PaletteEntry { Hex = Hex(1, 2, 3), Mat = MatClass.Flame };
        Assert.Equal(new[] { "flame_probe.aura: flame with emit 0", "categories construct.accent: flame with emit 0" }, FlameProblems(clean));

        Row(_flame, "flame_probe")["palette"]!["aura"]!["emit"] = 0;
        Assert.Equal("species flame_probe.palette.aura is a flame swatch with emit 0; a flame swatch must have emit > 0 (spec 2.4, D37)",
                     Loaded(LoadAll()).Species["flame_probe"].InvalidReason);

        _flame = Parse(FlameJson);
        PartNode(Row(_flame, "flame_probe"), "aura")["fuse"] = "mass";
        Assert.Equal("species flame_probe: part 'aura' uses the flame swatch 'aura' with fuse mass; a flame part is always DETAIL (D37, spec 3.1)",
                     Loaded(LoadAll()).Species["flame_probe"].InvalidReason);

        _flame = Parse(FlameJson);
        _bodies["categories"]!["construct"]!["palette"]!["accent"] = new JsonObject { ["hex"] = "#FF8800", ["mat"] = "flame" };
        Assert.Equal("categories construct.palette.accent is a flame swatch with emit 0; a flame swatch must have emit > 0 (spec 2.4, D37)",
                     Loaded(LoadAll()).Categories["construct"].InvalidReason);
        _bodies["categories"]!["construct"]!["palette"]!["accent"]!["emit"] = 0.6;
        Assert.Null(Loaded(LoadAll()).Categories["construct"].InvalidReason);
    }

    /// <summary>Subtract is MASS only (spec 2.2, D3): on a facet, which the mesher always meshes as DETAIL, it
    /// would silently do nothing, so it invalidates the row instead.</summary>
    [Fact]
    public void SubtractIsMassOnly()
    {
        PartNode(Row(_golems, "golem_stone"), "bezel")["op"] = "subtract";
        PartNode(Row(_golems, "golem_stone"), "bezel")["join"] = Parse("""{ "part": "core", "k": 0.01 }""");
        Assert.Equal("species golem_stone.parts[bezel] subtracts, and subtract is MASS only (spec 2.2); a facet part is never MASS",
                     Loaded(LoadAll()).Species["golem_stone"].InvalidReason);
    }

    /// <summary>Spec 3.3: "join is required on a Subtract part (validation)" - it names the part the subtract
    /// carves and its k. slime_green's eye dent (op=sub j=dome:.01 M) is the shape that loads; without its join
    /// the same blob is invalid.</summary>
    [Fact]
    public void ASubtractPartNeedsItsJoin()
    {
        var eye = PartNode(Row(_golems, "golem_stone"), "eye");
        eye["op"] = "subtract";
        eye["fuse"] = "mass";
        eye["join"] = Parse("""{ "part": "core", "k": 0.01 }""");
        Assert.Null(Loaded(LoadAll()).Species["golem_stone"].InvalidReason);

        eye.Remove("join");
        Assert.Equal("species golem_stone.parts[eye] subtracts but names no join {part, k}; a Subtract part's join is the part it carves (spec 3.3)",
                     Loaded(LoadAll()).Species["golem_stone"].InvalidReason);
    }

    /// <summary>Socket bindings are exactly one form (spec 2.4). {joint, at, off} and {bone, tip, joint} each
    /// name two, and a socket name outside the closed set is an unknown key.</summary>
    [Fact]
    public void SocketBindingsAreExactlyOneForm()
    {
        Row(_golems, "golem_stone")["sockets"]!["MAW"]!["off"] = new JsonArray(0, 0, 0);
        Row(_wolf, "wolf_grey")["sockets"]!["TAIL"]!["joint"] = "tail.3";
        Row(_flame, "flame_probe")["sockets"]!["MOUTH"] = new JsonObject { ["joint"] = "spine.1", ["at"] = new JsonArray(0, 0, 0) };
        var r = LoadAll();
        var cfg = Loaded(r);
        const string forms = " must be exactly one of {joint, at}, {joint, off}, {joint, bone, s, off}, {joint, foot: true} or {bone, tip: true}";
        Assert.Equal("species golem_stone.sockets.MAW" + forms, cfg.Species["golem_stone"].InvalidReason);
        Assert.Equal("species wolf_grey.sockets.TAIL" + forms, cfg.Species["wolf_grey"].InvalidReason);
        Assert.Null(cfg.Species["flame_probe"].InvalidReason);
        Assert.Contains("[body] unknown key 'MOUTH' in species flame_probe.sockets", r.Notices);
    }

    // ---- palettes, role maps, required roles ----------------------------------------------------------

    /// <summary>PaletteRolesAreTotal (spec 9.1), at the loader: all 12 roles, each one form, aliases inside the
    /// 12 and acyclic; glow/flame fix their material, so a mat there is reported, not honoured. Then the
    /// independent checker, which must pass on the spec's construct row and name exactly the broken roles.</summary>
    [Fact]
    public void PaletteRolesAreTotal()
    {
        var clean = Loaded(LoadAll());
        Assert.Empty(PaletteRoleProblems(clean));
        clean.Categories["construct"].Palette.Remove("nose");
        clean.Categories["construct"].Palette["bone"] = new PaletteEntry { Alias = "white" };
        Assert.Equal(new[] { "construct lacks roles nose", "construct.bone aliases 'white', not a role" }, PaletteRoleProblems(clean));

        var pal = _bodies["categories"]!["construct"]!["palette"]!.AsObject();
        pal.Remove("nose");
        Assert.Equal("categories construct.palette is missing roles nose (every category defines all 12, D38)",
                     Loaded(LoadAll()).Categories["construct"].InvalidReason);

        _bodies = Parse(BodiesJson);
        _bodies["categories"]!["construct"]!["palette"]!["bone"] = new JsonObject { ["alias"] = "white" };
        Assert.Equal("categories construct.palette.bone.alias 'white' is not one of the 12 palette roles",
                     Loaded(LoadAll()).Categories["construct"].InvalidReason);

        _bodies = Parse(BodiesJson);
        _bodies["categories"]!["construct"]!["palette"]!["light"] = new JsonObject { ["alias"] = "mane" };
        Assert.Equal("categories construct.palette has an alias cycle belly -> light -> mane -> light",
                     Loaded(LoadAll()).Categories["construct"].InvalidReason);

        _bodies = Parse(BodiesJson);
        _bodies["categories"]!["construct"]!["palette"]!["dark"] = new JsonObject { ["hex"] = "#000000", ["alias"] = "body" };
        Assert.Equal("categories construct.palette.dark must be exactly one of a literal {hex, mat}, an alias {alias} or an element {element: true} entry",
                     Loaded(LoadAll()).Categories["construct"].InvalidReason);

        _bodies = Parse(BodiesJson);
        _bodies["categories"]!["construct"]!["palette"]!["glow"]!["mat"] = "matte";
        var r = LoadAll();
        var cat = Loaded(r).Categories["construct"];
        Assert.Null(cat.InvalidReason);
        Assert.Null(cat.Palette["glow"].Mat);
        Assert.Equal(new[] { "[body] key 'mat' in categories construct.palette.glow is ignored: glow fixes its material and emission (spec 2.4)" }, r.Notices);
    }

    /// <summary>The construct row exactly as spec 2.4 prints it: its forms, its ladder, its default strike.</summary>
    [Fact]
    public void TheConstructRowParsesAsSpec24PrintsIt()
    {
        var c = Loaded(LoadAll()).Categories["construct"];
        Assert.Equal(("biped", "heavy", "structure", false), (c.Plan, c.Stance, c.Archetype.Name, c.Archetype.Element));
        Assert.Equal((IdleVerb.CorePulse, DeathVerb.Crumble), (c.Idle, c.Death));
        Assert.Equal(12, c.Palette.Count);
        Assert.Equal(Hex(0x7E, 0x6E, 0x78), c.Palette["body"].Hex);
        Assert.Equal("light", c.Palette["belly"].Alias);
        Assert.True(c.Palette["eye"].Element);
        Assert.Equal((MatClass.Gloss, 1.0f), (c.Palette["eye"].Mat!.Value, c.Palette["eye"].Emit!.Value));
        Assert.True(c.Palette["flame"].Element);
        Assert.Null(c.Palette["flame"].Mat);
        Assert.Equal(new[] { "pauldrons.slab", "bracers.slab" }, c.Ladder[3]);
        Assert.Equal(4, c.Ladder.Count);
        Assert.Equal(new[] { BodySocket.HandR, BodySocket.Core }, c.DefaultStrike.Prefs);
        Assert.Equal(StrikeStyle.Aim, c.DefaultStrike.Style);
    }

    /// <summary>
    /// The module size levers (owner, review flg-module-scale: "scaling levers as part of the modular design"), held
    /// to the loader's usual strictness. Every reference form parses: modules.&lt;id&gt;.planScale {plan: k}, a ladder
    /// entry {id, scale}, an ability {module, scale}, a row's (or plan's) modules entry {id, scale}; a plain id still
    /// means no lever. Each bad form fails its own entry with a reason that names it: a lever for a plan the module
    /// does not list (it would never act), a factor of 0 or below (it would collapse or mirror the module), a ladder
    /// object without its scale, and one module given two different levers on one ladder. A bad ability lever fails
    /// the config, like every other error in the abilities block (it has no entry of its own to invalidate).
    /// </summary>
    [Fact]
    public void ModuleScaleLeversParseAndBadOnesFail()
    {
        _bodies["modules"]!["pauldrons.slab"]!["planScale"] = new JsonObject { ["biped"] = 0.6 };
        _bodies["categories"]!["construct"]!["ladder"]!["3"]!.AsArray()[0] = new JsonObject { ["id"] = "pauldrons.slab", ["scale"] = 0.7 };
        _bodies["abilities"] = new JsonObject { ["ground_slam"] = new JsonObject { ["module"] = "bracers.slab", ["scale"] = 0.5 } };
        Row(_golems, "golem_stone")["modules"] = new JsonArray(new JsonObject { ["id"] = "bracers.slab", ["scale"] = 0.9 });
        var r = LoadAll();
        var cfg = Loaded(r);
        Assert.True(r.Notices.Count == 0, "notices:" + Dump(r.Notices));
        Assert.Empty(Invalid(cfg));
        Assert.Equal(0.6f, cfg.Modules["pauldrons.slab"].PlanScale["biped"]);
        Assert.Empty(cfg.Modules["bracers.slab"].PlanScale);
        Assert.Equal(new[] { "pauldrons.slab", "bracers.slab" }, cfg.Categories["construct"].Ladder[3]);
        Assert.Equal(0.7f, cfg.Categories["construct"].LadderScale["pauldrons.slab"]);
        Assert.False(cfg.Categories["construct"].LadderScale.ContainsKey("bracers.slab"));
        Assert.Equal("bracers.slab", cfg.Abilities["ground_slam"]);
        Assert.Equal(0.5f, cfg.AbilityScale["ground_slam"]);
        Assert.Equal(new ModuleRef("bracers.slab", null, 0.9f), cfg.Species["golem_stone"].Modules.Single());

        string? ModuleBad(JsonNode lever)
        {
            _bodies = Parse(BodiesJson);
            _bodies["modules"]!["pauldrons.slab"]!["planScale"] = lever;
            return Loaded(LoadAll()).Modules["pauldrons.slab"].InvalidReason;
        }
        Assert.Contains("do not include 'quadruped', so this lever would never act", ModuleBad(new JsonObject { ["quadruped"] = 0.5 }) ?? "valid");
        Assert.Contains("must be a number above 0", ModuleBad(new JsonObject { ["biped"] = 0 }) ?? "valid");
        Assert.Contains("must be a number above 0", ModuleBad(new JsonObject { ["biped"] = -0.5 }) ?? "valid");

        string? LadderBad(Action<JsonObject> edit)
        {
            _bodies = Parse(BodiesJson);
            edit(_bodies["categories"]!["construct"]!["ladder"]!.AsObject());
            return Loaded(LoadAll()).Categories["construct"].InvalidReason;
        }
        Assert.Contains("missing required key 'scale'",
            LadderBad(l => l["3"]!.AsArray()[0] = new JsonObject { ["id"] = "pauldrons.slab" }) ?? "valid");
        Assert.Contains("but an earlier entry gave it 0.7", LadderBad(l =>
        {
            l["3"]!.AsArray()[0] = new JsonObject { ["id"] = "pauldrons.slab", ["scale"] = 0.7 };
            l["4"]!.AsArray().Add(new JsonObject { ["id"] = "pauldrons.slab", ["scale"] = 0.5 });
        }) ?? "valid");

        _bodies = Parse(BodiesJson);
        _bodies["abilities"] = new JsonObject { ["ground_slam"] = new JsonObject { ["module"] = "bracers.slab", ["scale"] = 0 } };
        var bad = LoadAll();
        Assert.Null(bad.Cfg);
        Assert.Contains("abilities.ground_slam.scale must be a number above 0", bad.Warning ?? "");
    }

    /// <summary>PlanDefaultRoleMapsAreTotal (spec 9.1), at the loader: without tailtip mapped, wolf_grey's tail
    /// region has nowhere to go; a map onto "snow" names no role. Then the independent checker, which walks the
    /// kept parts itself (not through BodyRules.SwatchKeys) and must find exactly the hole.</summary>
    [Fact]
    public void PlanDefaultRoleMapsAreTotal()
    {
        var clean = Loaded(LoadAll());
        Assert.Empty(RoleMapProblems(clean));
        clean.Plans["quadruped"].Default.RoleMap.Remove("pupil");
        Assert.Equal(new[] { "quadruped: roleMap misses 'pupil'" }, RoleMapProblems(clean));
        clean.Plans["quadruped"].Default.RoleMap["pupil"] = "iris";
        Assert.Equal(new[] { "quadruped: roleMap maps 'pupil' to 'iris'" }, RoleMapProblems(clean));

        _wolf["plans"]!["quadruped"]!["default"]!["roleMap"]!.AsObject().Remove("tailtip");
        Assert.Equal("plans quadruped.default.roleMap does not map the swatch keys tailtip of the kept parts (spec 2.4)",
                     Loaded(LoadAll()).Plans["quadruped"].InvalidReason);

        _wolf = Parse(WolfJson);
        _wolf["plans"]!["quadruped"]!["default"]!["roleMap"]!["white"] = "snow";
        Assert.Equal("plans quadruped.default.roleMap maps 'white' to 'snow', which is not one of the 12 palette roles",
                     Loaded(LoadAll()).Plans["quadruped"].InvalidReason);

        _wolf = Parse(WolfJson);
        _wolf["plans"]!["quadruped"]!["default"]!.AsObject().Remove("roleMap");
        Assert.StartsWith("missing required key 'roleMap' in plans quadruped.default; ", Loaded(LoadAll()).Plans["quadruped"].InvalidReason);
    }

    /// <summary>
    /// PlanDefaultsHaveTheirRequiredRoles. Hand-derived: the quadruped copy brings the jaw bone only because
    /// jawlow rides jaw.0 and no socket binds it, so keeping everything but jawlow loses Jaw; mirrored legs count
    /// twice, so asking for three LegFore leaves one short; the biped's roles are counted per stance, from each
    /// stance's bones; and golem_stone, a biped species row with no Neck, Head or Jaw, is never checked.
    /// </summary>
    [Fact]
    public void PlanDefaultsHaveTheirRequiredRoles()
    {
        var keep = _wolf["plans"]!["quadruped"]!["default"]!["keep"]!.AsArray();
        keep.Remove(keep.First(n => n!.GetValue<string>() == "jawlow"));
        Assert.Equal("plans quadruped: the default lacks required roles Jaw (spec 2.4 required.roles)",
                     Loaded(LoadAll()).Plans["quadruped"].InvalidReason);

        _wolf = Parse(WolfJson);
        _wolf["plans"]!["quadruped"]!["required"]!["roles"]!.AsArray().Add("LegFore");
        Assert.Equal("plans quadruped: the default lacks required roles LegFore (spec 2.4 required.roles)",
                     Loaded(LoadAll()).Plans["quadruped"].InvalidReason);

        _wolf = Parse(WolfJson);
        _bodies["plans"]!["biped"]!["required"]!["roles"]!.AsArray().Add("Tail");
        var stances = _bodies["plans"]!["biped"]!["stances"]!["upright"]!["bones"]!.AsArray();
        stances.Add(new JsonObject { ["id"] = "tail", ["role"] = "Tail", ["parent"] = "spine", ["parentJoint"] = 0,
                                     ["ctrl"] = new JsonArray(new JsonArray(0, 0.5, 0), new JsonArray(-0.2, 0.4, 0)) });
        var r = LoadAll();
        Assert.Equal("plans biped: the default in stance 'heavy' lacks required roles Tail (spec 2.4 required.roles)",
                     Loaded(r).Plans["biped"].InvalidReason);
        Assert.Null(Loaded(r).Species["golem_stone"].InvalidReason);
    }

    /// <summary>Spec 2.4's copy steps after the roleMap: naming a bone the copy did not bring is a notice, and an
    /// added bone may reuse a dropped id but never a live one.</summary>
    [Fact]
    public void DropBonesAndAddBonesFollowTheCopyRule()
    {
        var d = _wolf["plans"]!["quadruped"]!["default"]!.AsObject();
        d["dropBones"] = new JsonArray("antenna.R");
        var r = LoadAll();
        Assert.Null(Loaded(r).Plans["quadruped"].InvalidReason);
        Assert.Equal(new[] { "[body] plans quadruped.default.dropBones names 'antenna.R', which the copy from 'wolf_grey' did not bring (spec 2.4)" }, r.Notices);

        d["dropBones"] = new JsonArray();
        d["addBones"] = new JsonArray(new JsonObject
        {
            ["id"] = "tail", ["role"] = "Tail", ["parent"] = "spine", ["parentJoint"] = 1,
            ["ctrl"] = new JsonArray(new JsonArray(-0.4, 0.8, 0), new JsonArray(-0.9, 0.3, 0)),
        });
        Assert.Equal("plans quadruped.default.addBones re-uses the live bone id 'tail' (only a dropped id may be reused)",
                     Loaded(LoadAll()).Plans["quadruped"].InvalidReason);

        d["dropBones"] = new JsonArray("tail");
        Assert.Null(Loaded(LoadAll()).Plans["quadruped"].InvalidReason);
    }

    /// <summary>A plan whose copy source is missing or invalid is itself invalid: it cannot build its default.</summary>
    [Fact]
    public void APlanWhoseSourceRowIsMissingOrInvalidIsInvalid()
    {
        Row(_wolf, "wolf_grey").Remove("review");
        var cfg = Loaded(LoadAll());
        Assert.Equal("plans quadruped.default.from names species row 'wolf_grey', which is invalid", cfg.Plans["quadruped"].InvalidReason);

        _wolf = Parse(WolfJson);
        _wolf["plans"]!["quadruped"]!["default"]!["from"] = "wolf_gray";
        Assert.Equal("plans quadruped.default.from names species row 'wolf_gray', which no species file defines",
                     Loaded(LoadAll()).Plans["quadruped"].InvalidReason);
    }

    // ---- families, modules, lexicon -------------------------------------------------------------------

    /// <summary>
    /// Spec 2.4: a family lists categories and nouns (at least one each), a noun belongs to one family only
    /// and is never also a plan noun (validation), and a noun that is not lower-case letters could never
    /// match a token. Every family sharing a noun is invalid - no silent tie-break on file order.
    /// </summary>
    [Fact]
    public void FamiliesDeclareCategories()
    {
        var fam = _bodies["families"]!.AsObject();
        fam["wolf"] = Parse("""{ "categories": ["beast"], "nouns": ["wolf", "hound"], "members": [ { "row": "wolf_grey", "tier": 1 } ] }""");
        fam["hellhound"] = Parse("""{ "categories": ["beast"], "nouns": ["hound"], "members": [ { "row": "wolf_grey", "tier": 1 } ] }""");
        fam["golem"] = Parse("""{ "categories": ["construct"], "nouns": ["golem", "Colossus"], "members": [ { "row": "golem_stone", "tier": 3 } ] }""");
        fam["drake"] = Parse("""{ "categories": [], "nouns": ["drake"], "members": [ { "row": "inferno_drake", "tier": 3 } ] }""");
        _bodies["lexicon"]!["planNouns"] = Parse("""{ "serpent": ["serpent", { "noun": "wolf", "note": "test" }] }""");
        var cfg = Loaded(LoadAll());
        Assert.Equal("families wolf: noun 'wolf' is also a plan noun (spec 2.4); families wolf: noun 'hound' belongs to families hellhound, wolf; a noun belongs to one family only (spec 2.4)",
                     cfg.Families["wolf"].InvalidReason);
        Assert.Equal("families hellhound: noun 'hound' belongs to families hellhound, wolf; a noun belongs to one family only (spec 2.4)",
                     cfg.Families["hellhound"].InvalidReason);
        Assert.Equal("families golem.nouns 'Colossus' must be lower-case letters only (it could never match a token)", cfg.Families["golem"].InvalidReason);
        Assert.Equal("families drake.categories must be an array of at least 1 strings", cfg.Families["drake"].InvalidReason);
        Assert.Equal(new FamilyMember("golem_stone", 3), cfg.Families["golem"].Members.Single());
        Assert.Equal("test", cfg.Lexicon.PlanNouns["serpent"][1].Note);
    }

    /// <summary>Modules: every anchor form, "@anchor" as the default rides, role-only swatches, and a palette
    /// edit that touches only what it names.</summary>
    [Fact]
    public void ModulesParseTheirAnchorsDefaultsAndRoleSwatches()
    {
        var cfg = Loaded(LoadAll());
        var eye = cfg.Modules["core.eye"];
        Assert.Equal((BodySocket.Core, new Vector3(0.1f, 0f, 0f)), (eye.Anchor.Socket!.Value, eye.Anchor.Off));
        Assert.Equal(new[] { "head", "eye.R", "jawlow" }, eye.Remove);
        Assert.All(eye.Parts, p => Assert.Equal("@anchor", p.Rides));
        var pauldron = cfg.Modules["pauldrons.slab"];
        Assert.Equal(("Arm", 0, (float?)null), (pauldron.Anchor.Bone, pauldron.Anchor.Ctrl!.Value, pauldron.Anchor.S));
        Assert.Equal(new[] { BoneRole.Arm }, pauldron.Requires);
        Assert.Equal(2, cfg.Modules["crystal.studs"].Anchor.Polyline!.Count);
        Assert.Equal(1.0f, cfg.Modules["crystal.studs"].Anchor.Polyline![1].S);
        Assert.Null(cfg.Modules["plates.rock"].Parts.Single().Rides);
        Assert.True(cfg.Modules["eyes.glow"].Anchor.None);
        var edit = cfg.Modules["eyes.glow"].Palette["eye"];
        Assert.Equal((0.9f, (MatClass?)null, (Color?)null), (edit.Emit!.Value, edit.Mat, edit.Hex));

        _bodies["modules"]!["bracers.slab"]!["parts"]![0]!["swatch"] = "stone";
        _bodies["modules"]!["pauldrons.slab"]!["anchor"] = Parse("""{ "bone": "Arm", "s": 0.5, "ctrl": 1 }""");
        cfg = Loaded(LoadAll());
        Assert.Equal("modules bracers.slab: part 'bracer.R' names swatch 'stone', which is not one of the 12 palette roles (spec 2.4, D38)",
                     cfg.Modules["bracers.slab"].InvalidReason);
        Assert.Equal("modules pauldrons.slab.anchor: a bone anchor names exactly one of 's' and 'ctrl'", cfg.Modules["pauldrons.slab"].InvalidReason);
    }

    /// <summary>A plan that lists a module needs that module to exist and be valid, and its bones count toward
    /// required roles (spec 2.4 "checked ... after its own modules").</summary>
    [Fact]
    public void APlansOwnModulesMustExistAndTheirBonesCount()
    {
        var q = _wolf["plans"]!["quadruped"]!.AsObject();
        q["modules"] = new JsonArray("wings.membrane");
        Assert.Equal("plans quadruped.modules names 'wings.membrane', which no module defines", Loaded(LoadAll()).Plans["quadruped"].InvalidReason);

        _bodies["modules"]!["wings.membrane"] = Parse("""
            { "plans": ["quadruped"], "anchor": { "bone": "spine", "ctrl": 3 },
              "bones": [ { "id": "wing.R", "role": "Wing", "mirror": true, "ctrl": [[0,0,0],[0,0.2,0.3],[-0.1,0.3,0.7]] } ] }
            """);
        q["required"]!["roles"]!.AsArray().Add("Wing");
        q["required"]!["roles"]!.AsArray().Add("Wing");
        var cfg = Loaded(LoadAll());
        Assert.Null(cfg.Plans["quadruped"].InvalidReason);
        var wing = cfg.Modules["wings.membrane"].Bones.Single().Def;
        Assert.Equal(("@anchor", FrameMode.Rmf), (wing.Parent, wing.Frame));
        Assert.Equal(new[] { 0, 1 }, wing.Joints);

        q["required"]!["roles"]!.AsArray().Add("Wing");
        Assert.Equal("plans quadruped: the default lacks required roles Wing (spec 2.4 required.roles)", Loaded(LoadAll()).Plans["quadruped"].InvalidReason);
    }

    /// <summary>Lexicon forms (spec 2.4): a plain module noun is stored as {"*": module}; the object form picks by
    /// plan; a virtual module's null (the plan drops it) and an ability's null ("none") are kept, not skipped.</summary>
    [Fact]
    public void LexiconAndAbilityFormsNormaliseWithoutLosingNulls()
    {
        var lex = _bodies["lexicon"]!.AsObject();
        lex["moduleNouns"] = Parse("""{ "horn": "horns.swept", "feather": { "biped": "wings.feather", "*": "ruff.chest" } }""");
        lex["virtualModules"] = Parse("""{ "wings": { "quadruped": "wings.membrane", "blob": null } }""");
        lex["elementShapes"] = Parse("""{ "faceted": "crystal.studs" }""");
        lex["colourWords"] = Parse("""{ "copper": "#B87333" }""");
        _bodies["abilities"] = Parse("""{ "howl_buff": "mane.radial", "split_on_damage": null, "wing_buffet": "wings" }""");
        var cfg = Loaded(LoadAll());
        Assert.Equal(new Dictionary<string, string> { ["*"] = "horns.swept" }, cfg.Lexicon.ModuleNouns["horn"]);
        Assert.Equal("ruff.chest", cfg.Lexicon.ModuleNouns["feather"]["*"]);
        Assert.Equal("wings.feather", cfg.Lexicon.ModuleNouns["feather"]["biped"]);
        Assert.True(cfg.Lexicon.VirtualModules["wings"].ContainsKey("blob"));
        Assert.Null(cfg.Lexicon.VirtualModules["wings"]["blob"]);
        Assert.Equal(Hex(0xB8, 0x73, 0x33), cfg.Lexicon.ColourWords["copper"]);
        Assert.Equal(3, cfg.Abilities.Count);
        Assert.True(cfg.Abilities.ContainsKey("split_on_damage"));
        Assert.Null(cfg.Abilities["split_on_damage"]);
        Assert.Equal("wings", cfg.Abilities["wing_buffet"]);
    }

    // ---- degrade paths --------------------------------------------------------------------------------

    /// <summary>D20: missing or unparseable body files give Cfg null and ONE warning, with no half-loaded config.</summary>
    [Fact]
    public void MissingOrUnparseableFilesDegradeToOneWarning()
    {
        var none = BodyConfig.Load(_root);
        Assert.Null(none.Cfg);
        Assert.Contains("creature-bodies.json not found", none.Warning);
        Assert.StartsWith("[body] creature-body config unavailable (", none.Warning);

        WriteText(DefPath("creature-bodies.json"), BodiesJson.Replace("\"abilities\": {}", "\"abilities\": {},", StringComparison.Ordinal));
        var trailing = LoadAll(writeBodies: false);
        Assert.Null(trailing.Cfg);
        Assert.Contains("creature-bodies.json unparseable", trailing.Warning);

        WriteJson(DefPath("creature-bodies.json"), _bodies);
        WriteText(DefPath("creature-species-slimes.json"), "{ \"species\": { \"slime_green\": { \"plan\": \"blob\", \"plan\": \"biped\" } } }");
        var dup = LoadAll(writeBodies: false);
        Assert.Null(dup.Cfg);
        Assert.Contains("duplicate key 'plan' in creature-species-slimes.json.species.slime_green", dup.Warning);

        File.Delete(DefPath("creature-species-slimes.json"));
        var ok = BodyConfig.Load(_root, new[] { Path.Combine(_root, "fixtures", "nope.json") });
        Assert.Null(ok.Cfg);
        Assert.Contains("nope.json not found", ok.Warning);
        Assert.Null(BodyConfig.Load("").Cfg);
    }

    /// <summary>The global blocks have no invalid slot, so a malformed value there (not a missing optional key)
    /// is the D20 degrade: the whole config is unusable and the warning names the path.</summary>
    [Fact]
    public void AMalformedGlobalValueDegradesTheWholeConfig()
    {
        _bodies["mesher"]!["gridLod"] = new JsonArray(88, 44);
        _bodies["lexicon"]!.AsObject().Remove("negation");
        var r = LoadAll();
        Assert.Null(r.Cfg);
        Assert.Equal("[body] creature-body config unavailable (mesher.gridLod must be an array of 3 integers; missing required key 'negation' in lexicon); "
                     + "every enemy with art stays on its sprite and every art-less enemy draws the MISS body", r.Warning);
    }

    /// <summary>Extra files carry plans and species with the same strictness; anything else at their top level
    /// is an unknown key, and their species rows report paths exactly as a species file's do.</summary>
    [Fact]
    public void ExtraFilesAreParsedWithTheSameStrictness()
    {
        _flame["categories"] = new JsonObject();
        Row(_flame, "flame_probe")["palette"]!["stone"]!["roughness"] = 0.5;
        var r = LoadAll();
        Loaded(r);
        Assert.Equal(new[]
        {
            "[body] unknown key 'roughness' in species flame_probe.palette.stone",
            "[body] unknown key 'categories' in flame_probe.json",
        }, r.Notices);
    }

    /// <summary>Two loads of the same broken data report the same notices in the same order: nothing in the
    /// loader walks a hash-ordered collection into its output.</summary>
    [Fact]
    public void NoticesAreDeterministic()
    {
        PartNode(Row(_golems, "golem_stone"), "core")["x"] = 1;
        PartNode(Row(_wolf, "wolf_grey"), "ear.R").Remove("swatch");
        _bodies["mesher"]!.AsObject().Remove("sentinel");
        _bodies["families"]!["a"] = Parse("""{ "categories": ["beast"], "nouns": ["x"], "members": [ { "row": "r", "tier": 1 } ] }""");
        _bodies["families"]!["b"] = Parse("""{ "categories": ["beast"], "nouns": ["x"], "members": [ { "row": "r", "tier": 1 } ] }""");
        var first = LoadAll().Notices;
        var second = LoadAll().Notices;
        Assert.Equal(first, second);
        Assert.Equal(new[]
        {
            "[body] missing key 'sentinel' in mesher",
            "[body] unknown key 'x' in species golem_stone.parts[core]",
            "[body] invalid plans quadruped: plans quadruped.default.from names species row 'wolf_grey', which is invalid",
            "[body] invalid families a: families a: noun 'x' belongs to families a, b; a noun belongs to one family only (spec 2.4)",
            "[body] invalid families b: families b: noun 'x' belongs to families a, b; a noun belongs to one family only (spec 2.4)",
            "[body] invalid species wolf_grey: missing required key 'swatch' in species wolf_grey.parts[ear.R]",
        }, first);
    }

    // ---- set patches ----------------------------------------------------------------------------------

    /// <summary>
    /// "set" is a strict field merge (spec 2.5). PatchBone replaces exactly the keys it names on a copy; the
    /// loaded row is untouched; an unknown key is a notice at the patch path; a value the new ctrl no longer
    /// covers throws, so the resolver MISSes with the reason instead of drawing a half-patched bone.
    /// </summary>
    [Fact]
    public void PatchBoneMergesFieldByFieldOnACopy()
    {
        var arm = Loaded(LoadAll()).Species["golem_stone"].Bones!.Single(b => b.Def.Id == "arm.R");
        var notices = new List<string>();
        var patched = PatchBone(arm, Parse("""{ "joints": [0, 1, 3], "limits": [ { "cone": 90, "twist": 20 } ], "stretch": 2 }"""), "species x.set.bones[arm.R]", notices);
        Assert.Equal(new[] { 0, 1, 3 }, patched.Def.Joints);
        Assert.Equal(new JointLimit(90f, 20f, null, 0f, 0f), patched.Def.Limits!.Single());
        Assert.Same(arm.Def.Ctrl, patched.Def.Ctrl);
        Assert.True(patched.Mirror);
        Assert.Equal(new[] { 0, 2, 3 }, arm.Def.Joints);
        Assert.Null(arm.Def.Limits);
        Assert.Equal(new[] { "[body] unknown key 'stretch' in species x.set.bones[arm.R]" }, notices);

        var ex = Assert.Throws<FormatException>(() =>
            PatchBone(arm, Parse("""{ "ctrl": [[0,0.8,0.3],[0.1,0.3,0.4]] }"""), "species x.set.bones[arm.R]", new List<string>()));
        Assert.Contains("species x.set.bones[arm.R].joints 2 is outside ctrl[0..1]", ex.Message);
    }

    /// <summary>PatchPart reads the patch against the target's own kind: a blob takes radii, and "half" (a slab
    /// key) is unknown on it; identity keys cannot be set; the loaded part is untouched.</summary>
    [Fact]
    public void PatchPartReadsKeysAgainstTheTargetsKind()
    {
        var core = Loaded(LoadAll()).Species["golem_stone"].Parts!.Single(p => p.Id == "core");
        var notices = new List<string>();
        var patched = Assert.IsType<BlobSpec>(PatchPart(core, Parse("""{ "radii": [0.3, 0.3, 0.3], "half": [1, 1, 1], "kind": "slab" }"""), "species x.set.parts[core]", notices));
        Assert.Equal(new Vector3(0.3f, 0.3f, 0.3f), patched.Radii);
        Assert.Equal(new Vector3(0f, 0.68f, 0f), patched.Center);
        Assert.Equal(2, patched.Regions.Count);
        Assert.NotSame(((BlobSpec)core).Regions, patched.Regions);
        Assert.Equal(new Vector3(0.225f, 0.225f, 0.225f), ((BlobSpec)core).Radii);
        Assert.Equal(new[]
        {
            "[body] key 'kind' cannot be set in species x.set.parts[core]: a set entry merges fields into the entry it names",
            "[body] unknown key 'half' in species x.set.parts[core]",
        }, notices);
        Assert.Throws<FormatException>(() => PatchPart(core, Parse("""{ "radii": "big" }"""), "p", new List<string>()));
    }

    /// <summary>A set block is kept as JSON for the resolver, but its keys are checked at load against every key
    /// the patch readers can take, so a typo in shipped data is a notice at boot, not a surprise at resolve.</summary>
    [Fact]
    public void SetBlockKeysAreCheckedAtLoad()
    {
        Row(_golems, "golem_stone")["set"] = Parse("""{ "parts": { "core": { "radi": [1,1,1], "radii": [0.3,0.3,0.3] } }, "bones": { "spine": { "joints": [0], "id": "x" } } }""");
        var r = LoadAll();
        var g = Loaded(r).Species["golem_stone"];
        Assert.Equal(new[]
        {
            "[body] key 'id' cannot be set in species golem_stone.set.bones[spine]: a set entry merges fields into the entry it names",
            "[body] unknown key 'radi' in species golem_stone.set.parts[core]",
        }, r.Notices);
        Assert.Equal(2, g.Set.Parts["core"].Count);
        Assert.Null(g.InvalidReason);
    }

    // ---- independent data checks: shown to pass on the spec's rows and to fail on broken ones ----------

    // The §9.1 data assertions below are each written independently of the loader (the checkers at the bottom
    // walk the parsed config themselves). Each runs on the spec's literal rows - where it must find nothing -
    // and then on a config broken in memory, where it must find exactly its defect: a checker that cannot fail
    // is not a check. The same checkers run on the shipped data at the wave gate.

    /// <summary>Spec 9.1: every module, plan, family and swatch role referenced exists.</summary>
    [Fact]
    public void EveryReferencedModulePlanFamilyAndRoleExists()
    {
        var cfg = Loaded(LoadAll());
        Assert.Empty(ReferenceProblems(cfg));
        cfg.Categories["construct"].Ladder[2] = new List<string> { "plates.rok" };
        cfg.Categories["construct"].Plan = "bipd";
        cfg.Species["golem_stone"].Parts![0].Swatch = "stoen";
        cfg.Families["golem"] = new FamilyDef { Categories = new List<string> { "constuct" }, Nouns = new List<string> { "golem" },
                                                Members = new List<FamilyMember> { new("golem_stone", 3) } };
        cfg.Plans["biped"].Default.Parts[0].Swatch = "stone";
        Assert.Equal(new[]
        {
            "categories construct names plan 'bipd'",
            "categories construct ladder names module 'plates.rok'",
            "plans biped: part torso names swatch 'stone'",
            "species golem_stone: part core names swatch 'stoen'",
            "families golem names category 'constuct'",
        }, ReferenceProblems(cfg));
    }

    /// <summary>Spec 9.1: every plan publishes MAW, CORE and BASE (its own sockets, the sockets its {from} copy
    /// brings, and its modules').</summary>
    [Fact]
    public void EveryPlanPublishesMawCoreAndBase()
    {
        var cfg = Loaded(LoadAll());
        Assert.Empty(PublishProblems(cfg));
        cfg.Plans["biped"].Sockets.Remove(BodySocket.Core);
        cfg.Species["wolf_grey"].Sockets.Remove(BodySocket.Maw);
        Assert.Equal(new[] { "biped does not publish CORE", "quadruped does not publish MAW" }, PublishProblems(cfg));
    }

    /// <summary>Spec 2.4 / 9.1: verbs holds exactly the 27 enemy gesture keys, in both directions.</summary>
    [Fact]
    public void VerbsKeysAreTheEnemyGestureKeys()
    {
        var cfg = Loaded(LoadAll());
        Assert.Empty(VerbKeyProblems(cfg));
        cfg.Verbs.Remove("beast_bite");
        cfg.Verbs["beast_nibble"] = new StrikeParams();
        Assert.Equal(new[] { "verbs lacks enemy key 'beast_bite'", "verbs has 'beast_nibble', which is no enemy gesture" }, VerbKeyProblems(cfg));
    }

    /// <summary>VerbKeysBelongToTheirStyle (spec 9.1, 2.4): every key of each verbs entry is a key of the style its
    /// rig row declares (read from AttackRig itself), and every style defines lean. On the spec's own tables
    /// this holds; construct_slam (an Aim row) naming xz, and a Spin with no lean, are each found.</summary>
    [Fact]
    public void VerbKeysBelongToTheirStyle()
    {
        var cfg = Loaded(LoadAll());
        Assert.Empty(VerbStyleProblems(cfg));
        cfg.Verbs["construct_slam"] = new StrikeParams { XZ = 0.1f };
        cfg.StrikeStyles[StrikeStyle.Spin] = new StrikeParams { LagDeg = 25f };
        Assert.Equal(new[] { "construct_slam: key 'xz' is not a key of its style Aim", "style Spin defines no lean" }, VerbStyleProblems(cfg));
    }

    /// <summary>The pinned vocabularies: 5 part kinds and 4 generator kinds (spec 2.2, D3).</summary>
    [Fact]
    public void PartKindAndGenKindCountsArePinned()
    {
        Assert.Equal(5, Enum.GetValues<PartKind>().Length);
        Assert.Equal(4, Enum.GetValues<BodyGenKind>().Length);
    }

    // ---- [GATE]: the shipped data (W1f) and the resolver (W1e) ------------------------------------------

    /// <summary>The shipped files, plus the W1f fixtures when they exist (spec 10: tests load the fixture when
    /// it exists and the shipped data otherwise).</summary>
    private static (BodyConfig? Cfg, string? Warning, IReadOnlyList<string> Notices) LoadShipped()
    {
        var fixtures = Path.Combine(BodyTestGates.GodotRoot, "tests", "Game1.Visual.Tests", "fixtures");
        var extras = new[] { "wolf_grey.probe.json", "flame_probe.json" }
            .Select(f => Path.Combine(fixtures, f))
            .Where(File.Exists)
            .ToList();
        return BodyConfig.Load(Env.Root, extras);
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void TheShippedFilesLoadWithZeroNoticesAndZeroInvalidEntries()
    {
        var r = LoadShipped();
        var cfg = Loaded(r);
        Assert.True(r.Notices.Count == 0, "notices:" + Dump(r.Notices));
        var invalid = Invalid(cfg);
        Assert.True(invalid.Count == 0, "invalid entries:" + Dump(invalid));
        Assert.Contains("golem_stone", cfg.Species.Keys);
        Assert.Contains("biped", cfg.Plans.Keys);
        Assert.Contains("construct", cfg.Categories.Keys);
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void TheShippedDataPassesEveryDataCheck()
    {
        var cfg = Loaded(LoadShipped());
        var problems = PaletteRoleProblems(cfg).Concat(RoleMapProblems(cfg)).Concat(FootProblems(cfg)).Concat(ColonProblems(cfg))
            .Concat(FlameProblems(cfg)).Concat(ReferenceProblems(cfg)).Concat(PublishProblems(cfg)).Concat(VerbKeyProblems(cfg))
            .Concat(VerbStyleProblems(cfg)).ToList();
        Assert.True(problems.Count == 0, "data problems:" + Dump(problems));
    }

    /// <summary>A missing required key invalidates its entry, and a dependent species resolves to MISS (spec 9.1).</summary>
    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void AMissingRequiredKeyMakesTheDependentSpeciesMiss()
    {
        PartNode(Row(_golems, "golem_stone"), "core").Remove("swatch");
        var cfg = Loaded(LoadAll());
        var recipe = BodyResolver.Resolve(BodyFixtures.Synthetic("construct", 3, "golem_stone"), cfg, Env.Rows);
        Assert.True(recipe.IsMiss);
        Assert.Contains("missing required key 'swatch'", recipe.MissReason);
    }

    /// <summary>golem_stone, a biped row with no Neck, Head or Jaw bone, loads AND resolves with no notice:
    /// required roles are never checked on a species row (spec 9.1 PlanDefaultsHaveTheirRequiredRoles).</summary>
    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void GolemStoneResolvesWithNoNotice()
    {
        var cfg = Loaded(LoadAll());
        var recipe = BodyResolver.Resolve(BodyFixtures.Synthetic("construct", 3, "golem_stone"), cfg, Env.Rows);
        Assert.False(recipe.IsMiss, recipe.MissReason);
        Assert.Equal("species", recipe.Route);
        Assert.True(recipe.Notices.Count == 0, "notices:" + Dump(recipe.Notices));
    }

    // ---- [LIB]: completeness of the wave-5 library ----------------------------------------------------

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void CategoriesEqualAttackProfileGeneratorCategories()
    {
        var cfg = Loaded(LoadShipped());
        Assert.Equal(AttackProfileGenerator.Categories.OrderBy(k => k, StringComparer.Ordinal),
                     cfg.Categories.Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    /// <summary>Every ability id the shipped hostiles files name - the file-level abilities[] library,
    /// aiPattern.specialAbilities and per-enemy specialAbilities[].abilityId - appears in "abilities", mapped
    /// to a module (or "wings") or to null (spec 9.1, 2.10 step 5d).</summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void EveryShippedAbilityIdIsMappedOrNone()
    {
        var cfg = Loaded(LoadShipped());
        var ids = ShippedHostileFiles().SelectMany(AbilityIds).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(ids.Count >= 30, $"expected the 30 shipped ability ids, read {ids.Count}");
        var missing = ids.Where(id => !cfg.Abilities.ContainsKey(id)).ToList();
        Assert.True(missing.Count == 0, "unmapped abilities:" + Dump(missing));
        foreach (var (id, module) in cfg.Abilities)
            Assert.True(module is null || module == "wings" || cfg.Modules.ContainsKey(module), $"ability {id} maps to unknown module '{module}'");
    }

    /// <summary>
    /// Every value of the closed vocabularies is used by at least one shipped row, plan, module or rig row
    /// (spec 9.1). A style only a substitution produces (Surge, spec 5.7.4) counts through
    /// SubstitutionTableIsTotal's outcomes in BodyPoseTests, which this file cannot reach; it is exempted here
    /// by name, and that test is the one that must produce it.
    /// </summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void EveryClosedVocabularyValueHasACaller()
    {
        var cfg = Loaded(LoadShipped());
        var parts = AllParts(cfg).ToList();
        var bones = AllBones(cfg).ToList();
        var regions = parts.SelectMany(p => p.Regions).ToList();
        var mats = cfg.Species.Values.SelectMany(r => r.Palette.Values).Concat(cfg.Categories.Values.SelectMany(c => c.Palette.Values))
            .Where(e => e.Mat is not null).Select(e => e.Mat!.Value).ToHashSet();
        mats.Add(MatClass.Flame);
        var unused = new List<string>();
        void Need<T>(IEnumerable<T> used, params T[] exempt) where T : struct, Enum
        {
            var set = used.ToHashSet();
            foreach (var v in Enum.GetValues<T>())
                if (!set.Contains(v) && !exempt.Contains(v)) unused.Add($"{typeof(T).Name}.{v}");
        }
        // Spec 9.1: "used by at least one shipped row, synthetic fixture or rig row". The synthetic fixtures are the 18
        // of spec 2.10, resolved on the shipped data; their four MISS recipes carry the MISS body's Wobble idle and
        // Shrink death (3.8), which no config row can name, so the recipe-level verbs count the fixtures too.
        var fixtures = BodyFixtures.Fixtures.Select(d => BodyResolver.Resolve(d, cfg, Env.Rows)).ToList();
        Need(cfg.Species.Values.Select(r => r.Idle).OfType<IdleVerb>().Concat(cfg.Plans.Values.Select(p => p.Idle)).Concat(cfg.Categories.Values.Select(c => c.Idle))
            .Concat(fixtures.Select(r => r.Idle)));
        Need(cfg.Species.Values.Select(r => r.Death).OfType<DeathVerb>().Concat(cfg.Plans.Values.Select(p => p.Death)).Concat(cfg.Categories.Values.Select(c => c.Death))
            .Concat(fixtures.Select(r => r.Death)));
        Need(cfg.Plans.Values.Select(p => p.Gait).Concat(cfg.Species.Values.Select(r => r.Gait?.Kind).OfType<GaitKind>())
            .Concat(fixtures.Select(r => r.Gait.Kind)), GaitKind.None);
        Need(parts.Where(p => p is not GenSpec).Select(KindOf));
        Need(parts.OfType<GenSpec>().Select(g => g.Gen));
        Need(mats);
        Need(bones.Select(b => b.Def.Role));
        Need(regions.Select(r => r.Kind));
        Need(parts.OfType<LoftSpec>().SelectMany(l => new[] { l.CapStart, l.CapEnd }));
        Need(bones.Select(b => b.Def.Frame).Concat(parts.OfType<LoftSpec>().Select(l => l.Frame).OfType<FrameMode>()));
        Need(parts.Select(p => p.Fuse));
        Need(parts.Select(p => p.Op));
        Need(AttackRig.GestureKeys.Select(StyleOf).Concat(cfg.Categories.Values.Select(c => c.DefaultStrike.Style)), StrikeStyle.None, StrikeStyle.Surge);
        Assert.True(unused.Count == 0, "values no shipped row uses:" + Dump(unused));
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void EveryModuleIsReachable()
    {
        var cfg = Loaded(LoadShipped());
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in cfg.Categories.Values) foreach (var rung in c.Ladder.Values) named.UnionWith(rung);
        foreach (var nouns in cfg.Lexicon.PlanNouns.Values) foreach (var n in nouns) named.UnionWith(n.Modules);
        foreach (var byPlan in cfg.Lexicon.ModuleNouns.Values) named.UnionWith(byPlan.Values);
        foreach (var byPlan in cfg.Lexicon.VirtualModules.Values) named.UnionWith(byPlan.Values.OfType<string>());
        named.UnionWith(cfg.Lexicon.ElementShapes.Values);
        named.UnionWith(cfg.Abilities.Values.OfType<string>());
        foreach (var p in cfg.Plans.Values) named.UnionWith(p.Modules.Select(m => m.Id));
        var unreachable = cfg.Modules.Keys.Where(m => !named.Contains(m)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(unreachable.Count == 0, "modules no route reaches:" + Dump(unreachable));
    }

    /// <summary>The lexicon and abilities hold every list of spec 2.10 (typed here from the spec, so the check
    /// runs against the spec rather than against a copy of the data).</summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void LexiconAndAbilitiesAreComplete()
    {
        var cfg = Loaded(LoadShipped());
        var lex = cfg.Lexicon;
        var planNouns = new Dictionary<string, string[]>
        {
            ["quadruped"] = new[] { "bear", "boar", "fox", "cat", "lynx", "panther", "tiger", "lion", "stag", "elk", "deer", "ram", "goat", "bull", "ox", "rat", "hog", "lizard", "salamander", "pony", "horse", "mare" },
            ["multipod6"] = new[] { "ant", "mantis", "roach", "cricket", "locust", "wasp" },
            ["multipod8"] = new[] { "spider", "scorpion", "crab", "tick", "mite" },
            ["serpent"] = new[] { "serpent", "snake", "eel", "worm", "wyrm", "viper", "adder", "python", "basilisk" },
            ["floater"] = new[] { "ghost", "specter", "spectre", "wisp", "phantom", "shade", "spirit", "banshee", "sprite" },
            ["biped"] = new[] { "knight", "ghoul", "zombie", "skeleton", "troll", "ogre", "orc", "goblin", "raider", "bandit", "cultist", "sentinel", "warden", "guard", "brute", "imp", "demon", "fiend", "rider", "cavalier" },
            ["dragon"] = new[] { "dragon", "hawk", "raven", "crow", "owl", "harpy", "griffin", "roc" },
        };
        foreach (var (plan, nouns) in planNouns)
            Assert.Equal(nouns.OrderBy(k => k, StringComparer.Ordinal), lex.PlanNouns[plan].Select(n => n.Noun).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new[] { "stinger" }, lex.PlanNouns["multipod8"].Single(n => n.Noun == "scorpion").Modules);
        // Spec 2.10 step 3: the bird nouns add module beak and the note "avian plan deferred"; rider and cavalier
        // add the note "mounted plan deferred" (D32: deferred plans are printed, never silent).
        foreach (var bird in new[] { "hawk", "raven", "crow", "owl", "harpy", "griffin", "roc" })
        {
            var n = lex.PlanNouns["dragon"].Single(x => x.Noun == bird);
            Assert.Equal(new[] { "beak" }, n.Modules);
            Assert.Equal("avian plan deferred", n.Note);
        }
        foreach (var mounted in new[] { "rider", "cavalier" })
            Assert.Equal("mounted plan deferred", lex.PlanNouns["biped"].Single(x => x.Noun == mounted).Note);
        // Spec 2.10's table less 'cloud' and 'storm': both named cloud.base, the ground-anchored cloud rings, which the
        // owner removed with every other piece of drawn ground (review 2026-10-01, dfy-base-socket comment). The count
        // assertion below is derived from this dictionary, so a stale shipped noun still fails it.
        var moduleNouns = new Dictionary<string, string>
        {
            ["wing"] = "wings", ["winged"] = "wings", ["horn"] = "horns.swept", ["horned"] = "horns.swept", ["antler"] = "antlers.tined",
            ["tusk"] = "tusks", ["tusked"] = "tusks", ["beak"] = "beak", ["mane"] = "mane.radial", ["crest"] = "crest.dorsal",
            ["shell"] = "plates.carapace", ["carapace"] = "plates.carapace", ["armored"] = "plates.carapace", ["armoured"] = "plates.carapace",
            ["crystal"] = "crystal.studs", ["stone"] = "plates.rock", ["rock"] = "plates.rock", ["spike"] = "spines.back", ["spiked"] = "spines.back",
            ["thorn"] = "spines.back", ["tentacle"] = "tentacles.skirt", ["eye"] = "eyes.extra", ["eyed"] = "eyes.extra", ["hood"] = "hood.cowl",
            ["cloak"] = "hood.cowl", ["robe"] = "hood.cowl", ["flame"] = "embers", ["ember"] = "embers",
            ["inferno"] = "embers", ["cinder"] = "embers", ["fire"] = "embers", ["sting"] = "stinger", ["stinger"] = "stinger", ["bone"] = "spines.back",
            ["beard"] = "beard", ["bearded"] = "beard", ["fin"] = "tail.fin", ["tail"] = "tail.long",
        };
        foreach (var (noun, module) in moduleNouns) Assert.Equal(module, lex.ModuleNouns[noun]["*"]);
        foreach (var feather in new[] { "feather", "feathered" })
        {
            Assert.Equal("wings.feather", lex.ModuleNouns[feather]["biped"]);
            Assert.Equal("wings.feather", lex.ModuleNouns[feather]["floater"]);
            Assert.Equal("ruff.chest", lex.ModuleNouns[feather]["*"]);
        }
        Assert.Equal(moduleNouns.Count + 2, lex.ModuleNouns.Count);
        var colours = new Dictionary<string, Color>
        {
            ["copper"] = Hex(0xB8, 0x73, 0x33), ["iron"] = Hex(0x6E, 0x70, 0x75), ["bone"] = Hex(0xE3, 0xDA, 0xC9), ["ash"] = Hex(0x6E, 0x6A, 0x66),
            ["blood"] = Hex(0x8A, 0x1C, 0x1C), ["moss"] = Hex(0x5D, 0x7A, 0x3A), ["frost"] = Hex(0xA8, 0xD8, 0xF0), ["ember"] = Hex(0xE0, 0x61, 0x2F),
            ["void"] = Hex(0x3A, 0x2A, 0x5A), ["gold"] = Hex(0xD6, 0xA6, 0x4A), ["salt"] = Hex(0xE8, 0xE4, 0xDC), ["rust"] = Hex(0x9A, 0x4A, 0x2A),
            ["obsidian"] = Hex(0x1E, 0x1A, 0x24),
        };
        Assert.Equal(colours.Count, lex.ColourWords.Count);
        foreach (var (word, c) in colours) Assert.Equal(c, lex.ColourWords[word]);
        var shapes = new Dictionary<string, string>
        {
            ["faceted"] = "crystal.studs", ["hex"] = "crystal.studs", ["chunked"] = "plates.rock", ["bubbled"] = "bubbles",
            ["jagged"] = "embers", ["radiant"] = "glow.core", ["wisp"] = "ghost.fringe",
        };
        Assert.Equal(shapes.OrderBy(k => k.Key, StringComparer.Ordinal), lex.ElementShapes.OrderBy(k => k.Key, StringComparer.Ordinal));
        var wings = new Dictionary<string, string?>
        {
            ["quadruped"] = "wings.membrane", ["dragon"] = "wings.membrane", ["serpent"] = "wings.membrane", ["biped"] = "wings.feather",
            ["floater"] = "wings.feather", ["multipod6"] = "wings.fan", ["multipod8"] = "wings.fan", ["blob"] = null,
        };
        Assert.Equal(wings.OrderBy(k => k.Key, StringComparer.Ordinal), lex.VirtualModules["wings"].OrderBy(k => k.Key, StringComparer.Ordinal));
        var abilities = new Dictionary<string, string?>
        {
            ["howl_buff"] = "mane.radial", ["leap_attack"] = "legs.long", ["acid_damage_over_time"] = "bubbles", ["split_on_damage"] = null,
            ["elemental_burst"] = "glow.core", ["charge_attack"] = "horns.ram", ["earthquake_stomp"] = "feet.heavy", ["shell_shield"] = "plates.carapace",
            ["rampage"] = null, ["ground_slam"] = "fists.heavy", ["stone_armor"] = "plates.rock", ["crystal_beam"] = "crystal.studs",
            ["refraction_shield"] = "crystal.studs", ["summon_shards"] = "crystal.studs", ["phase_shift"] = "ghost.fringe", ["life_drain"] = null,
            ["teleport"] = "ghost.fringe", ["reality_warp"] = "tendril.crown", ["void_rift"] = "tendril.crown", ["temporal_distortion"] = "eyes.extra",
            ["chaos_burst"] = "tendril.crown", ["void_beam"] = "core.gem", ["gravity_pull"] = null, ["void_explosion"] = null,
            ["chain_lightning"] = null, ["thunder_slam"] = "fists.heavy", ["static_field"] = null, ["fire_breath"] = "embers",
            ["wing_buffet"] = "wings", ["meteor_strike"] = null,
        };
        Assert.Equal(30, abilities.Count);
        foreach (var (id, module) in abilities)
        {
            Assert.True(cfg.Abilities.ContainsKey(id), $"abilities lacks '{id}'");
            Assert.Equal(module, cfg.Abilities[id]);
        }
    }

    /// <summary>FamiliesDeclareCategories on the shipped library: every member's category is among its family's
    /// and its tier equals the enemy definition's Tier (read from the hostiles files themselves).</summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void FamilyMembersMatchTheirEnemyDefinitions()
    {
        var cfg = Loaded(LoadShipped());
        var enemies = new Dictionary<string, (string Category, long Tier)>(StringComparer.Ordinal);
        foreach (var file in ShippedHostileFiles())
            foreach (var e in (JsonNode.Parse(File.ReadAllText(file))!["enemies"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                enemies[e["enemyId"]!.GetValue<string>()] = (e["category"]?.GetValue<string>() ?? "", e["tier"]!.GetValue<long>());
        Assert.NotEmpty(cfg.Families);
        foreach (var (id, fam) in cfg.Families)
        {
            Assert.NotEmpty(fam.Categories);
            foreach (var m in fam.Members)
            {
                Assert.True(enemies.TryGetValue(m.Row, out var def), $"family {id}: member '{m.Row}' is no shipped enemy");
                Assert.Contains(def.Category, fam.Categories);
                Assert.Equal(def.Tier, m.Tier);
            }
        }
    }

    // ---- the data checks (independent of the loader's own validation) ---------------------------------

    private static readonly HashSet<string> Roles = new(PaletteRoles, StringComparer.Ordinal);

    private static IEnumerable<string> PartSwatches(PartSpec p, string inherited = "")
    {
        var own = p.Swatch.Length > 0 ? p.Swatch : inherited;
        if (own.Length > 0) yield return own;
        foreach (var r in p.Regions)
        {
            if (r.Swatch.Length > 0) yield return r.Swatch;
            if (r.Stops is { } stops) foreach (var s in stops) yield return s.Swatch;
        }
        var template = p is RadialSpec rs ? rs.Template : p is ScatterSpec ss ? ss.Template : null;
        if (template is not null)
            foreach (var t in template.Parts)
                foreach (var k in PartSwatches(t, own))
                    yield return k;
    }

    private static IEnumerable<PartSpec> AllParts(BodyConfig cfg)
        => cfg.Species.Values.SelectMany(r => (r.Parts ?? new List<PartSpec>()).Concat(r.Add))
            .Concat(cfg.Plans.Values.SelectMany(p => p.Default.Parts.Concat(p.Default.AddParts)))
            .Concat(cfg.Modules.Values.SelectMany(m => m.Parts))
            .SelectMany(p => p is RadialSpec rs ? rs.Template.Parts.Prepend(p) : p is ScatterSpec ss ? ss.Template.Parts.Prepend(p) : new[] { p });

    private static IEnumerable<BoneSpec> AllBones(BodyConfig cfg)
        => cfg.Species.Values.SelectMany(r => r.Bones ?? new List<BoneSpec>())
            .Concat(cfg.Plans.Values.SelectMany(p => p.Default.Bones.Concat(p.Default.AddBones).Concat(p.Stances.Values.SelectMany(s => s.Bones))))
            .Concat(cfg.Modules.Values.SelectMany(m => m.Bones));

    private static PartKind KindOf(PartSpec p) => p switch
    {
        LoftSpec => PartKind.Loft,
        BlobSpec => PartKind.Blob,
        SlabSpec => PartKind.Slab,
        FacetSpec => PartKind.Facet,
        _ => PartKind.Membrane,
    };

    /// <summary>PaletteRolesAreTotal: every category palette defines all 12 roles and every alias names one.</summary>
    private static List<string> PaletteRoleProblems(BodyConfig cfg)
    {
        var problems = new List<string>();
        foreach (var (id, c) in cfg.Categories.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var lacking = PaletteRoles.Where(r => !c.Palette.ContainsKey(r)).ToList();
            if (lacking.Count > 0) problems.Add($"{id} lacks roles {string.Join(", ", lacking)}");
            foreach (var (role, e) in c.Palette.OrderBy(k => k.Key, StringComparer.Ordinal))
                if (e.Alias is { } a && !Roles.Contains(a)) problems.Add($"{id}.{role} aliases '{a}', not a role");
        }
        return problems;
    }

    /// <summary>PlanDefaultRoleMapsAreTotal: the kept parts of every {from} default, walked here without
    /// BodyRules.SwatchKeys, have every swatch key mapped, and only onto roles.</summary>
    private static List<string> RoleMapProblems(BodyConfig cfg)
    {
        var problems = new List<string>();
        foreach (var (id, p) in cfg.Plans.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (p.Default.From is not { } from) continue;
            if (!cfg.Species.TryGetValue(from, out var src)) continue;
            var keys = (src.Parts ?? new List<PartSpec>()).Where(part => p.Default.Keep.Contains(part.Id))
                .SelectMany(part => PartSwatches(part)).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);
            foreach (var k in keys)
                if (!p.Default.RoleMap.ContainsKey(k)) problems.Add($"{id}: roleMap misses '{k}'");
            foreach (var (k, role) in p.Default.RoleMap.OrderBy(k => k.Key, StringComparer.Ordinal))
                if (!Roles.Contains(role)) problems.Add($"{id}: roleMap maps '{k}' to '{role}'");
        }
        return problems;
    }

    /// <summary>EveryLegBoneHasAFoot: every leg-role bone of every plan and row has a foot (unless its gait is
    /// hover) and exactly 3 joints.</summary>
    private static List<string> FootProblems(BodyConfig cfg)
    {
        var problems = new List<string>();
        void Check(string where, IEnumerable<BoneSpec> bones, GaitKind? gait)
        {
            foreach (var b in bones)
            {
                if (b.Def.Role is not (BoneRole.LegFore or BoneRole.LegMid or BoneRole.LegHind or BoneRole.Leg)) continue;
                if (b.Def.Foot is null && gait != GaitKind.Hover) problems.Add($"{where}: {b.Def.Id} has no foot");
                if (b.Def.Joints.Length != 3) problems.Add($"{where}: {b.Def.Id} has {b.Def.Joints.Length} joints");
            }
        }
        foreach (var (id, r) in cfg.Species.OrderBy(k => k.Key, StringComparer.Ordinal))
            Check($"species {id}", r.Bones ?? new List<BoneSpec>(), r.Gait?.Kind ?? (r.Plan is { } pn && cfg.Plans.TryGetValue(pn, out var pl) ? pl.Gait : null));
        foreach (var (id, p) in cfg.Plans.OrderBy(k => k.Key, StringComparer.Ordinal))
            Check($"plans {id}", p.Default.Bones.Concat(p.Default.AddBones).Concat(p.Stances.Values.SelectMany(s => s.Bones)), p.Gait);
        foreach (var (id, m) in cfg.Modules.OrderBy(k => k.Key, StringComparer.Ordinal))
            Check($"modules {id}", m.Bones, null);
        return problems;
    }

    /// <summary>PaletteKeysHaveNoColon (D38).</summary>
    private static List<string> ColonProblems(BodyConfig cfg)
        => cfg.Species.OrderBy(k => k.Key, StringComparer.Ordinal)
            .SelectMany(kv => kv.Value.Palette.Keys.Where(k => k.Contains(':')).Select(k => $"{kv.Key}: {k}")).ToList();

    /// <summary>FlameSwatchesAreEmissiveAndNeverMass: every flame swatch emits, and no part using a flame swatch
    /// (a row's flame keys; the "flame" role in plans and modules) is fuse mass.</summary>
    private static List<string> FlameProblems(BodyConfig cfg)
    {
        var problems = new List<string>();
        foreach (var (id, r) in cfg.Species.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var flame = r.Palette.Where(kv => kv.Value.Mat == MatClass.Flame).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var key in flame.OrderBy(k => k, StringComparer.Ordinal))
                if (!(r.Palette[key].Emit > 0f)) problems.Add($"{id}.{key}: flame with emit {r.Palette[key].Emit ?? 0f}");
            foreach (var p in (r.Parts ?? new List<PartSpec>()).Concat(r.Add))
                if (p.Fuse == Fuse.Mass && flame.Contains(p.Swatch)) problems.Add($"{id}: part {p.Id} is flame and mass");
        }
        // A category role that names mat "flame" is a flame swatch too; the flame role itself carries no mat
        // (its material and emit 1.0 are fixed by spec 2.4), so it never appears here.
        foreach (var (id, c) in cfg.Categories.OrderBy(k => k.Key, StringComparer.Ordinal))
            foreach (var (role, e) in c.Palette.OrderBy(k => k.Key, StringComparer.Ordinal))
                if (e.Mat == MatClass.Flame && !(e.Emit > 0f)) problems.Add($"categories {id}.{role}: flame with emit {e.Emit ?? 0f}");
        foreach (var p in cfg.Plans.Values.SelectMany(pl => pl.Default.Parts.Concat(pl.Default.AddParts)).Concat(cfg.Modules.Values.SelectMany(m => m.Parts)))
            if (p.Fuse == Fuse.Mass && p.Swatch == "flame") problems.Add($"part {p.Id} is flame and mass");
        return problems;
    }

    /// <summary>Every module, plan, family and swatch role referenced exists (spec 9.1).</summary>
    private static List<string> ReferenceProblems(BodyConfig cfg)
    {
        var problems = new List<string>();
        void Module(string where, string id)
        {
            if (!cfg.Modules.ContainsKey(id)) problems.Add($"{where} names module '{id}'");
        }
        foreach (var (id, c) in cfg.Categories.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!cfg.Plans.ContainsKey(c.Plan)) problems.Add($"categories {id} names plan '{c.Plan}'");
            foreach (var rung in c.Ladder.OrderBy(k => k.Key)) foreach (var m in rung.Value) Module($"categories {id} ladder", m);
        }
        foreach (var (id, p) in cfg.Plans.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            foreach (var m in p.Modules) Module($"plans {id}", m.Id);
            if (p.Default.From is { } from && !cfg.Species.ContainsKey(from)) problems.Add($"plans {id} copies from '{from}'");
            foreach (var part in p.Default.Parts.Concat(p.Default.AddParts))
                foreach (var k in PartSwatches(part))
                    if (!Roles.Contains(k)) problems.Add($"plans {id}: part {part.Id} names swatch '{k}'");
        }
        foreach (var (id, m) in cfg.Modules.OrderBy(k => k.Key, StringComparer.Ordinal))
            foreach (var part in m.Parts)
                foreach (var k in PartSwatches(part))
                    if (!Roles.Contains(k)) problems.Add($"modules {id}: part {part.Id} names swatch '{k}'");
        foreach (var (id, r) in cfg.Species.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (r.Plan is { } plan && !cfg.Plans.ContainsKey(plan)) problems.Add($"species {id} names plan '{plan}'");
            foreach (var m in r.Modules) Module($"species {id}", m.Id);
            foreach (var part in (r.Parts ?? new List<PartSpec>()).Concat(r.Add))
                foreach (var k in PartSwatches(part))
                    if (!r.Palette.ContainsKey(k)) problems.Add($"species {id}: part {part.Id} names swatch '{k}'");
            if (r.Palette.Count > 0 && !r.Palette.ContainsKey(r.BodySwatch)) problems.Add($"species {id}: bodySwatch '{r.BodySwatch}'");
        }
        foreach (var (id, f) in cfg.Families.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            foreach (var c in f.Categories) if (!cfg.Categories.ContainsKey(c)) problems.Add($"families {id} names category '{c}'");
            foreach (var m in f.Members) if (!cfg.Species.ContainsKey(m.Row)) problems.Add($"families {id} names row '{m.Row}'");
        }
        foreach (var n in cfg.Lexicon.PlanNouns.Values.SelectMany(l => l)) foreach (var m in n.Modules) Module($"lexicon noun {n.Noun}", m);
        foreach (var (noun, byPlan) in cfg.Lexicon.ModuleNouns) foreach (var m in byPlan.Values) if (m != "wings") Module($"lexicon noun {noun}", m);
        foreach (var byPlan in cfg.Lexicon.VirtualModules.Values) foreach (var m in byPlan.Values.OfType<string>()) Module("lexicon.virtualModules", m);
        foreach (var m in cfg.Lexicon.ElementShapes.Values) Module("lexicon.elementShapes", m);
        foreach (var (id, m) in cfg.Abilities) if (m is not null && m != "wings") Module($"abilities {id}", m);
        return problems;
    }

    /// <summary>
    /// Every plan publishes MAW, CORE and BASE (spec 9.1): its own sockets, the sockets a {from} default copies
    /// (the source row's, less those on dropped bones), and its modules' sockets.
    /// </summary>
    private static List<string> PublishProblems(BodyConfig cfg)
    {
        var problems = new List<string>();
        foreach (var (id, p) in cfg.Plans.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var published = new HashSet<BodySocket>(p.Sockets.Keys);
            if (p.Default.From is { } from && cfg.Species.TryGetValue(from, out var src))
            {
                var dropped = p.Default.DropBones.SelectMany(b => new[] { b, BodyRules.MirrorId(b) }).ToHashSet(StringComparer.Ordinal);
                foreach (var (socket, s) in src.Sockets)
                {
                    var bone = s.Bone ?? (s.Joint is { } j && BodyRules.TryParseJoint(j, out var b, out _) ? b : null);
                    if (bone is null || !dropped.Contains(bone)) published.Add(socket);
                }
            }
            foreach (var m in p.Modules)
                if (cfg.Modules.TryGetValue(m.Id, out var module)) published.UnionWith(module.Sockets.Keys);
            foreach (var need in new[] { BodySocket.Maw, BodySocket.Core, BodySocket.Base })
                if (!published.Contains(need)) problems.Add($"{id} does not publish {BodySockets.Name(need)}");
        }
        return problems;
    }

    /// <summary>verbs keys equal the 27 enemy gesture keys, in both directions (spec 2.4, 9.1).</summary>
    private static List<string> VerbKeyProblems(BodyConfig cfg)
    {
        var enemy = AttackProfileGenerator.AllAttackKeys().ToHashSet(StringComparer.Ordinal);
        Assert.Equal(27, enemy.Count);
        Assert.True(enemy.IsSubsetOf(AttackRig.GestureKeys), "an enemy attack key has no gesture row");
        var problems = new List<string>();
        foreach (var k in enemy.OrderBy(k => k, StringComparer.Ordinal))
            if (!cfg.Verbs.ContainsKey(k)) problems.Add($"verbs lacks enemy key '{k}'");
        foreach (var k in cfg.Verbs.Keys.OrderBy(k => k, StringComparer.Ordinal))
            if (!enemy.Contains(k)) problems.Add($"verbs has '{k}', which is no enemy gesture");
        return problems;
    }

    /// <summary>VerbKeysBelongToTheirStyle: every key a verb names is defined by the style its rig row declares
    /// (read from the rig itself), and every style defines lean (spec 2.4).</summary>
    private static List<string> VerbStyleProblems(BodyConfig cfg)
    {
        var problems = new List<string>();
        foreach (var (key, verb) in cfg.Verbs.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!AttackRig.GestureKeys.Contains(key)) continue;
            var style = StyleOf(key);
            if (!cfg.StrikeStyles.TryGetValue(style, out var row))
            {
                problems.Add($"{key}: its style {style} has no strikeStyles row");
                continue;
            }
            foreach (var k in verb.DefinedKeys())
                if (!row.Defines(k)) problems.Add($"{key}: key '{k}' is not a key of its style {style}");
        }
        foreach (var (style, row) in cfg.StrikeStyles.OrderBy(k => k.Key))
            if (!row.Defines("lean")) problems.Add($"style {style} defines no lean");
        return problems;
    }

    /// <summary>The strike style a rig row declares, built exactly as AttackRigTests builds an enemy carrier
    /// (the private helper there, copied because it cannot be shared across test classes).</summary>
    private static StrikeStyle StyleOf(string key)
    {
        foreach (var category in AttackProfileGenerator.Categories)
        {
            var def = new EnemyDefinition
            {
                EnemyId = "style_probe", Name = "Style Probe", Tier = 4, Category = category, Behavior = "territorial",
                Defense = 10, Speed = 1.0, Ai = new AiPattern("wander", true, true, 0.0, 0.0, false, new List<string>()),
            };
            foreach (var a in AttackProfileGenerator.Generate(def))
            {
                if (a.AttackId != key) continue;
                var carrier = SweepCompiler.FromFootprint(a.Shape, a.Range + 0.6, a.Arc, 1.0, 0.5, a.Range + 0.6, 0.0, 0.0,
                                                          a.Active, ownerId: "style_probe", attackerX: 0.0, attackerY: 0.0, attackerZ: 0.0, facingDeg: 0.0);
                var id = new StrikeIdentity(Key: a.AttackId, Family: category, IdentitySalt: "style_probe", BodyRadius: def.HurtboxRadius,
                                            VisualSize: def.VisualSize, Tier: def.Tier, Weight: a.Weight, DamageMult: a.DamageMultiplier,
                                            ShippedWindupMs: a.Windup, ActiveMs: a.Active, RecoveryMs: a.Recovery, Claimed: true);
                var force = ForceProfile.From(id, carrier, AttackRig.Tuning);
                var row = Env.Rows.Resolve(a.Tags);
                return AttackRig.For(id, carrier, force, row, Env.Rows.ShapeFor(row.Shape)).Style;
            }
        }
        return StrikeStyle.None;
    }

    private static IEnumerable<string> ShippedHostileFiles()
    {
        var root = Env.Root;
        var files = Directory.GetFiles(Path.Combine(root, "Definitions.JSON"), "hostiles-*")
            .Concat(Directory.GetDirectories(root, "Update-*").SelectMany(d => Directory.GetFiles(d, "*hostiles*", SearchOption.AllDirectories)))
            .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        return files.OrderBy(f => f, StringComparer.Ordinal).ToList();
    }

    private static IEnumerable<string> AbilityIds(string file)
    {
        var root = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        foreach (var a in (root["abilities"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            if (a["abilityId"]?.GetValue<string>() is { } id) yield return id;
        foreach (var e in (root["enemies"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            foreach (var s in (e["aiPattern"]?["specialAbilities"] as JsonArray ?? new JsonArray()))
                if (s is not null && s.GetValueKind() == JsonValueKind.String) yield return s.GetValue<string>();
            foreach (var s in (e["specialAbilities"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                if (s["abilityId"]?.GetValue<string>() is { } id) yield return id;
        }
    }
}
