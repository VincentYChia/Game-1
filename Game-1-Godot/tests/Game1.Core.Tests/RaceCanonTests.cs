using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// T43 (people spec 11.2, revision 3's review RV3R-7): the bodies keep the owner's proportions and the lore's order,
/// measured on composed rows (RaceTree.Compose, the standard build unless named) and on what a race can wear. This
/// file is the MACHINERY and its fixtures (task S1b); the shipped rows wait for their data behind two skips, which
/// the data tasks themselves clear and which stay cleared through W2c's and W2e's tuning, which is their point:
/// <see cref="GCanonSkip"/> (S7a writes G) and <see cref="RaceCanonSkip"/> (S7c writes the races' fit).
///
/// The rows (each a function returning one line per failure, so a red run names what broke):
/// - G (<see cref="GRowFailures"/>): heads tall (stature over crown-to-chin) 7.3-7.7; the hip joint at 0.50-0.53 of
///   the stature; a deltoid, and the deltoid-to-deltoid breadth 0.55 +- 0.02 tiles and at least 0.31 of the stature;
///   chest half-width over waist half-width at least 1.25; the thigh's radius at the hip at least 0.055 of the
///   stature; the foot at least 1.05 head heights long; the eye within 0.06 of the 1.55 first-person pivot.
/// - Size order (<see cref="OrderFailures"/>, drawn crowns): Arval &lt; Planoman, Versyn &lt; Planoman, Planoman &lt;
///   Solteria &lt; Nerrus slim, and Nerrus standard - Planoman in [0.30, 0.61] tiles (the lore's one to two feet).
/// - Build (<see cref="BuildFailures"/>): the Arval's deltoid breadth at least Planoman's + 0.06; the Versyn's hand
///   lateral radius at least 1.15 x G's, in tiles.
/// - Colour (<see cref="ColourFailures"/>): every Solteria skin hue in 235-275 degrees (blue-violet); the Arval rich
///   and richer than Planoman by D103's rule.
/// - Versyn garb (<see cref="GarbFailures"/>, D97): in every look a Versyn can resolve (every family its fit admits,
///   every step and variant, every worn prop, its always and feature pieces) no SH on torso, on arm.X from below s
///   0.55 (a sleeve), on leg.X, hand.X or foot.X, and no heavy-weight family.
///
/// The green fixtures are the spec's own bodies typed here (spec 3.1.1a's G on the saved revision-2 kit, and spec
/// 3.1.10's four race bodies on it, with a fixture fit for the Versyn that strips every shell revision 2's families
/// put on a forbidden part), so the machinery is shown green on the bodies it will guard before S7a and S7b ship them.
///
/// The red fixtures (each must fail, spec T43): revision 2's base row fails the G rows (5.9 heads, the hip at 0.434,
/// no deltoid); a kit whose Arval stands 1.75 fails the order; a Solteria tone at hue 120 (the lore's superseded
/// green) fails the colour row; the Versyn fit with robe.sleeve.X left in fails the garb row; G with its arm's radii
/// (the arm loft and its deltoid cap) scaled by 0.8 fails the breadth row. Mutations that turn the machinery red: make
/// the heads-tall row read the head blob's own bottom instead of the chin (G reads 8.5 heads), drop the
/// "no deltoid" failure, or let the garb row skip arm shells: each is caught by a green or red fixture above.
/// </summary>
public class RaceCanonTests
{
    /// <summary>Parks the shipped G rows until S7a writes G (spec 14, S7a sets this to null, its one edit here).</summary>
    public const string? GCanonSkip = null;

    /// <summary>Parks the shipped race rows until S7c writes the races' fit (S7c sets this to null).</summary>
    public const string? RaceCanonSkip = null;

    private readonly ITestOutputHelper _out;

    public RaceCanonTests(ITestOutputHelper output) => _out = output;

    // ---- the fixtures: spec 3.1.1a's G and spec 3.1.10's race bodies, typed ------------------------------------

    /// <summary>Spec 3.1.1a's base row, literally (S7a writes the same into the shipped kit), except the arm.R controls:
    /// FX-2S binds the arms at 45 degrees, not D101's 55 (at 55 the shoulder's limit cone, measured from the bind,
    /// stopped the third-person bow draw 0.047 tiles short of the nock), so they are the hang turned 45 degrees,
    /// rounded to 0.0001.</summary>
    internal const string GBaseJson = """
    {
      "plan": "biped", "stance": "upright", "units": "H", "fit": 1.475,
      "idle": "WeightShift", "death": "ToppleBack", "rim": 0.0, "bodySwatch": "skin",
      "review": { "features": ["round head", "jaw", "trapezius", "deltoid caps", "mitten fists", "upright stance"], "camera": { "az": 20, "pitch": -8, "fov": 60 } },
      "palette": { "skin":  { "hex": "#B34D4D", "mat": "matte" },
                   "under": { "hex": "#4DB34D", "mat": "matte" },
                   "shoe":  { "hex": "#4D4DB3", "mat": "vinyl" },
                   "eye":   { "hex": "#2A1E18", "mat": "gloss" } },
      "bones": [
        { "id": "spine", "role": "Spine", "ctrl": [[0,0.5933,0],[0,0.7027,0],[0.008,0.8467,0],[0.012,0.9389,0]], "joints": [0,1,2] },
        { "id": "neck", "role": "Neck", "parent": "spine", "parentJoint": 2, "ctrl": [[0.012,0.9389,0],[0.018,1.0253,0]], "joints": [0] },
        { "id": "head", "role": "Head", "parent": "neck", "parentJoint": 0, "ctrl": [[0.018,1.0253,0],[0.018,1.2000,0]], "joints": [0] },
        { "id": "jaw", "role": "Jaw", "parent": "head", "parentJoint": 0, "ctrl": [[0.026,1.0320,0],[0.066,1.0120,0]], "joints": [0] },
        { "id": "arm.R", "role": "Arm", "parent": "spine", "parentJoint": 2, "mirror": true, "joints": [0,1,2],
          "ctrl": [[0,0.9216,0.1359],[0.008,0.7790,0.2785],[0.016,0.6569,0.4006],[0.023,0.6243,0.4332]] },
        { "id": "leg.R", "role": "Leg", "parent": "spine", "parentJoint": 0, "mirror": true, "joints": [0,1,2],
          "ctrl": [[0,0.5933,0.0645],[0.014,0.3226,0.0622],[0,0.0518,0.0645],[0.081,0.0080,0.0668]], "foot": [0.025,0,0.0645] }
      ],
      "parts": [
        { "id": "torso", "kind": "loft", "bone": "spine",
          "prof": [[0,0.0783,0.1129],[0.3164,0.0714,0.0945],[0.5498,0.0783,0.1106],[0.7333,0.0852,0.1244],[0.9000,0.0806,0.1198],[1,0.0691,0.1014]],
          "swatch": "skin", "regions": [ { "kind": "set", "swatch": "under", "when": { "s": [0, 1] } } ] },
        { "id": "neck", "kind": "loft", "bone": "neck", "prof": [[0,0.0426,0.0426],[1,0.0380,0.0380]], "join": { "part": "torso", "k": 0.03 }, "swatch": "skin" },
        { "id": "traps.R", "kind": "loft", "mirror": true, "fuse": "mass", "shellWith": "torso", "ctrl": [[-0.0115,0.9976,0.0380],[-0.0115,0.9539,0.1210]],
          "prof": [[0,0.0259,0.0259],[1,0.0207,0.0207]], "rides": "spine.2", "join": { "part": "torso", "k": 0.02 }, "swatch": "under" },
        { "id": "head", "kind": "blob", "center": [0,1.0783,0], "radii": [0.0645,0.0737,0.0553], "rides": "head.0", "join": { "part": "neck", "k": 0.03 }, "swatch": "skin" },
        { "id": "jaw", "kind": "blob", "fuse": "mass", "center": [0.0230,1.0184,0], "radii": [0.0392,0.0219,0.0415], "e": 2.4, "rides": "head.0", "join": { "part": "head", "k": 0.02 }, "swatch": "skin" },
        { "id": "eye.R", "kind": "blob", "fuse": "detail", "mirror": true, "center": [0.0576,1.0771,0.0219], "radii": [0.0092,0.0092,0.0092], "rides": "head.0", "swatch": "eye" },
        { "id": "ear.R", "kind": "blob", "fuse": "detail", "mirror": true, "center": [-0.0046,1.0737,0.0599], "radii": [0.0138,0.0207,0.0069], "rides": "head.0", "swatch": "skin" },
        { "id": "arm.R", "kind": "loft", "bone": "arm.R", "mirror": true, "fuse": "detail",
          "prof": [[0,0.0438,0.0438],[0.1957,0.0415,0.0415],[0.4788,0.0334,0.0334],[0.5781,0.0369,0.0369],[0.8894,0.0242,0.0242],[1,0.0242,0.0242]],
          "join": { "part": "torso", "k": 0.012 }, "swatch": "skin",
          "regions": [ { "kind": "set", "swatch": "under", "when": { "s": [0, 0.426] }, "soft": 0.02 } ] },
        { "id": "deltoid.R", "kind": "blob", "mirror": true, "fuse": "detail", "shellWith": "arm.R", "center": { "bone": "arm.R", "s": 0, "off": [0,-0.0058,0.0058] }, "radii": [0.0438,0.0438,0.0438],
          "rides": "arm.R.0", "join": { "part": "arm.R", "k": 0.015 }, "swatch": "under" },
        { "id": "hand.R", "kind": "blob", "mirror": true, "fuse": "detail", "center": { "bone": "arm.R", "s": 1 }, "radii": [0.0415,0.0438,0.0369], "e": 2.6, "rides": "arm.R.2", "join": { "part": "arm.R", "k": 0.015 }, "swatch": "skin" },
        { "id": "leg.R", "kind": "loft", "bone": "leg.R", "mirror": true,
          "prof": [[0,0.0691,0.0691],[0.2122,0.0599,0.0599],[0.3608,0.0426,0.0426],[0.4244,0.0392,0.0392],[0.5694,0.0449,0.0449],[0.8526,0.0253,0.0253],[1,0.0253,0.0253]],
          "join": { "part": "torso", "k": 0.04 }, "swatch": "skin",
          "regions": [ { "kind": "set", "swatch": "under", "when": { "s": [0, 0.881] }, "soft": 0.02 } ] },
        { "id": "foot.R", "kind": "blob", "mirror": true, "center": { "bone": "leg.R", "s": 1, "off": [-0.0407,0.0150,0] }, "radii": [0.0876,0.0230,0.0369], "e": 2.4,
          "rides": "leg.R.2", "join": { "part": "leg.R", "k": 0.015 }, "swatch": "shoe" }
      ],
      "sockets": {
        "MAW": { "joint": "head.0", "bone": "jaw", "s": 0.6, "off": [0,0,0] },
        "HAND.R": { "bone": "arm.R", "tip": true }, "HAND.L": { "bone": "arm.L", "tip": true },
        "LIMB.R": { "joint": "leg.R.2", "foot": true },
        "CORE": { "joint": "spine.2", "off": [0.08,0,0] },
        "BASE": { "joint": "root", "at": [0,0,0] }
      }
    }
    """;

    /// <summary>Spec 3.1.2's revision-3 arms (the bind 45, FX-2S's departure from D101's 55: see GBaseJson) and heads
    /// (revision 2's three shapes scaled to G's).</summary>
    internal const string GArmsJson = """{ "bindSplayDeg": 45, "hangCtrl": [[0,0.9216,0.1359],[0.008,0.7200,0.1359],[0.016,0.5472,0.1359],[0.023,0.5011,0.1359]] }""";

    internal const string GHeadsJson = """
    { "round":  { "radii": [0.0645,0.0737,0.0553], "e": 2.0 },
      "long":   { "radii": [0.0599,0.0818,0.0518], "e": 2.0 },
      "square": { "radii": [0.0657,0.0714,0.0576], "e": 3.0 } }
    """;

    /// <summary>Spec 3.1.10's four race bodies (their stature, builds with hit, set, remove, the anatomy their heads
    /// and crowns need, posture, hang, heads, tones and palette), and a FIXTURE fit for the Versyn over revision 2's
    /// families: the spec's maps where both ends exist in revision 2's kit (heavy chest to mail, heavy gauntlets to
    /// medium), heavy to medium for the slots whose race-only families S7c writes, and every shell revision 2 puts on a
    /// forbidden part replaced by nothing. Features, the other fits and the wings are S7b's and S7c's, not needed by
    /// T43's rows.</summary>
    internal const string RacesJson = """
    {
      "planoman": { "weight": 0.40, "player": true, "stature": 1.70, "gearScale": 1.00, "restSplayAddDeg": 0, "nameFeature": [] },
      "versyn": {
        "weight": 0.20, "stature": 1.62, "gearScale": 1.04, "restSplayAddDeg": 0, "nameFeature": [],
        "palette": { "skin": { "hex": "#B34D4D", "mat": "gloss" }, "eye": { "hex": "#88704F", "mat": "gloss" }, "claw": { "hex": "#787268", "mat": "metal" } },
        "set": {
          "bones": {
            "spine": { "ctrl": [[0,0.5760,0],[0,0.6912,0],[0.008,0.8352,0],[0.012,0.9216,0]] },
            "neck":  { "ctrl": [[0.012,0.9216,0],[0.018,1.0195,0]] },
            "head":  { "ctrl": [[0.018,1.0195,0],[0.018,1.2000,0]] },
            "leg.R": { "ctrl": [[0,0.5760,0.0714],[0.014,0.3110,0.0899],[0,0.0691,0.0991],[0.061,0.0080,0.1014]], "foot": [0.025,0,0.0991] }
          },
          "parts": {
            "torso":     { "prof": [[0,0.0760,0.1083],[0.3330,0.0714,0.0922],[0.5665,0.0806,0.1129],[0.7500,0.0899,0.1290],[0.9167,0.0852,0.1244],[1,0.0737,0.1037]],
                           "regions": [ { "kind": "set", "swatch": "under", "when": { "s": [0, 0.10] } } ] },
            "neck":      { "prof": [[0,0.0484,0.0484],[1,0.0438,0.0438]] },
            "traps.R":   { "ctrl": [[-0.0115,0.9884,0.0438],[-0.0115,0.9389,0.1244]], "prof": [[0,0.0288,0.0288],[1,0.0230,0.0230]], "swatch": "skin" },
            "head":      { "center": [-0.0058,1.0725,0], "radii": [0.0599,0.0668,0.0530], "e": 2.2 },
            "jaw":       { "center": [0.0461,1.0241,0], "radii": [0.0576,0.0219,0.0369] },
            "eye.R":     { "center": [0.0461,1.0771,0.0369] },
            "arm.R":     { "prof": [[0,0.0472,0.0472],[0.1941,0.0449,0.0449],[0.4670,0.0357,0.0357],[0.5735,0.0403,0.0403],[0.8823,0.0276,0.0276],[1,0.0276,0.0276]], "regions": [] },
            "deltoid.R": { "center": { "bone": "arm.R", "s": 0, "off": [0,-0.0046,0.0058] }, "radii": [0.0484,0.0484,0.0484], "swatch": "skin" },
            "hand.R":    { "radii": [0.0461,0.0495,0.0461] },
            "leg.R":     { "prof": [[0,0.0726,0.0726],[0.2226,0.0634,0.0634],[0.3784,0.0449,0.0449],[0.4452,0.0415,0.0415],[0.5948,0.0472,0.0472],[0.8534,0.0276,0.0276],[1,0.0276,0.0276]],
                           "regions": [ { "kind": "set", "swatch": "under", "when": { "s": [0, 0.20] }, "soft": 0.02 } ] },
            "foot.R":    { "center": { "bone": "leg.R", "s": 1, "off": [-0.0149,0.0173,0] }, "radii": [0.0691,0.0253,0.0461], "swatch": "skin" }
          }
        },
        "remove": ["ear.R"],
        "add": [ { "id": "muzzle", "kind": "loft", "ctrl": [[0.0346,1.0518,0],[0.1405,1.0368,0]], "prof": [[0,0.0392,0.0392],[1,0.0230,0.0230]],
                   "caps": ["flat", "round"], "rides": "head.0", "join": { "part": "head", "k": 0.02 }, "swatch": "skin", "fuse": "mass" } ],
        "posture": { "pivotY": 0.6912, "upperDeg": 10, "neckDeg": 16, "headDeg": -24 },
        "arms": { "hangCtrl": [[0,0.9043,0.1382],[0.008,0.6970,0.1382],[0.016,0.5126,0.1382],[0.023,0.4608,0.1382]] },
        "builds": { "slim":     { "fit": 1.354, "armZ": 0.97, "legZ": 0.97, "limb": 0.94, "weight": 0.30, "hit": { "radius": 0.38, "height": 1.51, "featureApex": 1.62 } },
                    "standard": { "fit": 1.406, "armZ": 1.00, "legZ": 1.00, "limb": 1.00, "weight": 0.45, "hit": { "radius": 0.40, "height": 1.57, "featureApex": 1.68 } },
                    "broad":    { "fit": 1.450, "armZ": 1.03, "legZ": 1.03, "limb": 1.07, "weight": 0.25, "hit": { "radius": 0.44, "height": 1.62, "featureApex": 1.73 } } },
        "heads": { "blunt": { "weight": 0.6, "parts": { "muzzle": { "ctrl": [[0.0346,1.0518,0],[0.1405,1.0368,0]] } } },
                   "long":  { "weight": 0.4, "parts": { "muzzle": { "ctrl": [[0.0346,1.0518,0],[0.1636,1.0345,0]] } } } },
        "hair": { "none": [] }, "beards": { "none": [] },
        "tones": { "skin": ["#63605D","#524E4B","#443F3C","#34302D","#272321"], "accent": ["#80614A","#68493C","#51352F"], "accentFrom": "seed" },
        "motion": { "strideScale": 1.10, "armSwingScale": 0.90, "runLeanAddDeg": 6 },
        "fit": {
          "family": { "chestplate.padded": "chestplate.mail", "chestplate.heavy": "chestplate.mail", "helmet.heavy": "helmet.medium",
                      "gauntlets.heavy": "gauntlets.medium", "leggings.heavy": "leggings.medium", "boots.heavy": "boots.medium" },
          "replace": { "robe.torso": null, "robe.sleeve.X": null, "robe.mantle": null, "tunic.torso": null, "tunic.sleeve.X": null,
                       "padded.torso": null, "padded.sleeve.X": null, "mail.torso": null, "mail.sleeve.X": null, "plate.torso": null,
                       "arming.sleeve.X": null, "plate.sleeve.X": null, "hood.mantle": null, "wraps.hand.X": null, "glove.X": null,
                       "glove.cuffed.X": null, "trousers.loose.X": null, "trousers.billow.X": null, "trousers.X": null, "legs.padded.X": null,
                       "legs.padded.puff.X": null, "cuisse.X": null, "shoe.X": null, "boot.X": null, "boot.shaft.X": null, "boot.tall.X": null },
          "asBuilt": ["prop.pack", "prop.apron", "prop.strawhat", "prop.softcap"]
        }
      },
      "arval": {
        "weight": 0.20, "stature": 1.56, "gearScale": 1.26, "restSplayAddDeg": 5, "nameFeature": [["part:cranium"]],
        "palette": { "eye": { "hex": "#7C6248", "mat": "gloss" } },
        "set": {
          "bones": {
            "spine": { "ctrl": [[0,0.5357,0],[0,0.6624,0],[0.008,0.8064,0],[0.012,0.9043,0]] },
            "neck":  { "ctrl": [[0.012,0.9043,0],[0.018,0.9907,0]] },
            "head":  { "ctrl": [[0.018,0.9907,0],[0.018,1.2000,0]] },
            "leg.R": { "ctrl": [[0,0.5357,0.0806],[0.014,0.2880,0.0829],[0,0.0518,0.0876],[0.070,0.0080,0.0899]], "foot": [0.025,0,0.0876] }
          },
          "parts": {
            "torso":     { "prof": [[0,0.0991,0.1405],[0.3435,0.1083,0.1359],[0.5623,0.1129,0.1428],[0.7344,0.1164,0.1463],[0.8906,0.1106,0.1371],[1,0.0945,0.1198]] },
            "neck":      { "prof": [[0,0.0576,0.0576],[1,0.0530,0.0530]] },
            "traps.R":   { "ctrl": [[-0.0115,0.9700,0.0530],[-0.0115,0.9216,0.1498]], "prof": [[0,0.0334,0.0334],[1,0.0267,0.0267]] },
            "head":      { "center": [0.0046,1.0426,0], "radii": [0.0622,0.0576,0.0576] },
            "jaw":       { "center": [0.0253,0.9953,0], "radii": [0.0415,0.0230,0.0507] },
            "eye.R":     { "center": [0.0601,1.0417,0.0228], "radii": [0.0085,0.0085,0.0085] },
            "arm.R":     { "prof": [[0,0.0530,0.0530],[0.1898,0.0507,0.0507],[0.4540,0.0415,0.0415],[0.5608,0.0484,0.0484],[0.8627,0.0311,0.0311],[1,0.0311,0.0311]],
                           "regions": [ { "kind": "set", "swatch": "under", "when": { "s": [0, 0.404] }, "soft": 0.02 } ] },
            "deltoid.R": { "center": { "bone": "arm.R", "s": 0, "off": [0,-0.0058,0.0046] }, "radii": [0.0541,0.0541,0.0541] },
            "hand.R":    { "radii": [0.0472,0.0495,0.0426] },
            "leg.R":     { "prof": [[0,0.0829,0.0829],[0.2173,0.0760,0.0760],[0.3693,0.0518,0.0518],[0.4345,0.0472,0.0472],[0.5794,0.0541,0.0541],[0.8524,0.0323,0.0323],[1,0.0323,0.0323]] },
            "foot.R":    { "center": { "bone": "leg.R", "s": 1, "off": [-0.0308,0.0173,0] }, "radii": [0.0852,0.0253,0.0461] }
          }
        },
        "remove": ["ear.R"],
        "add": [ { "id": "cranium", "kind": "loft", "ctrl": [[0,1.0656,0],[-0.0599,1.1313,0]], "prof": [[0,0.0576,0.0576],[1,0.0276,0.0276]],
                   "caps": ["flat", "round"], "rides": "head.0", "join": { "part": "head", "k": 0.03 }, "swatch": "skin", "fuse": "mass", "lod2": true } ],
        "arms": { "hangCtrl": [[0,0.8870,0.1751],[0.008,0.7142,0.1751],[0.016,0.5587,0.1751],[0.023,0.5069,0.1751]] },
        "builds": { "slim":     { "fit": 1.319, "armZ": 0.98, "legZ": 0.98, "limb": 0.96, "weight": 0.30, "hit": { "radius": 0.46, "height": 1.52 } },
                    "standard": { "fit": 1.354, "armZ": 1.00, "legZ": 1.00, "limb": 1.00, "weight": 0.45, "hit": { "radius": 0.48, "height": 1.56 } },
                    "broad":    { "fit": 1.389, "armZ": 1.05, "legZ": 1.05, "limb": 1.10, "weight": 0.25, "hit": { "radius": 0.50, "height": 1.60 } } },
        "heads": { "teardrop": {} },
        "hair": { "none": [] }, "beards": { "none": [] },
        "tones": { "skin": ["#A17D56","#97664E","#825742","#684335","#442C23"], "accent": ["#97664E","#825742","#684335","#442C23","#2F1E18"], "accentFrom": "skin", "rich": true },
        "motion": { "strideScale": 0.90, "armSwingScale": 0.80, "runLeanAddDeg": 0 }
      },
      "nerrus": {
        "weight": 0.10, "stature": 2.15, "gearScale": 1.10, "restSplayAddDeg": 0, "nameFeature": [],
        "palette": { "skin": { "hex": "#B34D4D", "mat": "gloss" }, "eye": { "hex": "#8D9BA6", "mat": "gloss" }, "nail": { "hex": "#8F8C85", "mat": "gloss" } },
        "set": {
          "bones": {
            "spine": { "ctrl": [[0,0.5933,0],[0,0.7027,0],[0.008,0.8467,0],[0.012,0.9331,0]] },
            "neck":  { "ctrl": [[0.012,0.9331,0],[0.018,1.0253,0]] },
            "head":  { "ctrl": [[0.018,1.0253,0],[0.018,1.2100,0]] },
            "leg.R": { "ctrl": [[0,0.5933,0.0737],[0.014,0.3226,0.0760],[0,0.0576,0.0806],[0.076,0.0080,0.0829]], "foot": [0.025,0,0.0806] }
          },
          "parts": {
            "torso":     { "prof": [[0,0.0899,0.1244],[0.3217,0.0922,0.1175],[0.5591,0.0945,0.1244],[0.7457,0.0968,0.1313],[0.9152,0.0922,0.1290],[1,0.0806,0.1129]] },
            "neck":      { "prof": [[0,0.0599,0.0599],[1,0.0530,0.0530]] },
            "traps.R":   { "ctrl": [[-0.0115,1.0195,0.0507],[-0.0115,0.9631,0.1382]], "prof": [[0,0.0369,0.0369],[1,0.0295,0.0295]] },
            "head":      { "center": [0.0046,1.0800,0], "radii": [0.0576,0.0720,0.0495], "e": 2.2 },
            "jaw":       { "center": [0.0253,1.0253,0], "radii": [0.0392,0.0253,0.0415] },
            "eye.R":     { "center": [0.0560,1.0788,0.0196] },
            "arm.R":     { "prof": [[0,0.0507,0.0507],[0.1954,0.0472,0.0472],[0.4686,0.0392,0.0392],[0.5772,0.0438,0.0438],[0.8880,0.0300,0.0300],[1,0.0300,0.0300]],
                           "regions": [ { "kind": "set", "swatch": "under", "when": { "s": [0, 0.417] }, "soft": 0.02 } ] },
            "deltoid.R": { "center": { "bone": "arm.R", "s": 0, "off": [0,-0.0046,0.0058] }, "radii": [0.0530,0.0530,0.0530] },
            "hand.R":    { "radii": [0.0484,0.0507,0.0438] },
            "leg.R":     { "prof": [[0,0.0760,0.0760],[0.2148,0.0680,0.0680],[0.3651,0.0484,0.0484],[0.4295,0.0449,0.0449],[0.5763,0.0530,0.0530],[0.8534,0.0346,0.0346],[1,0.0346,0.0346]] },
            "foot.R":    { "center": { "bone": "leg.R", "s": 1, "off": [-0.0414,0.0196,0] }, "radii": [0.0668,0.0276,0.0530], "swatch": "skin" }
          }
        },
        "remove": ["ear.R"],
        "arms": { "hangCtrl": [[0,0.9216,0.1452],[0.008,0.7027,0.1452],[0.016,0.5069,0.1452],[0.023,0.4550,0.1452]] },
        "builds": { "slim":     { "fit": 1.736, "armZ": 0.97, "legZ": 0.97, "limb": 0.94, "weight": 0.30, "hit": { "radius": 0.52, "height": 2.00, "featureApex": 2.16 } },
                    "standard": { "fit": 1.866, "armZ": 1.00, "legZ": 1.00, "limb": 1.00, "weight": 0.45, "hit": { "radius": 0.56, "height": 2.15, "featureApex": 2.32 } },
                    "broad":    { "fit": 1.997, "armZ": 1.03, "legZ": 1.03, "limb": 1.07, "weight": 0.25, "hit": { "radius": 0.62, "height": 2.30, "featureApex": 2.48 } } },
        "heads": { "stone": {} },
        "hair": { "none": [] }, "beards": { "none": [] },
        "tones": { "skin": ["#8F8C85","#67727E","#605E5C","#464A50","#2E333F"], "accent": ["#A4A199","#768391","#6E6C6A","#50555C","#353B48"], "accentFrom": "skin" },
        "motion": { "strideScale": 1.00, "armSwingScale": 0.70, "runLeanAddDeg": 0 }
      },
      "solteria": {
        "weight": 0.10, "stature": 1.86, "gearScale": 0.93, "restSplayAddDeg": 0, "nameFeature": [],
        "palette": { "eye": { "hex": "#88A1C3", "mat": "gloss" }, "armature": { "hex": "#A29E95", "mat": "metal" },
                     "gilt": { "hex": "#8A7A52", "mat": "metal" }, "veil": { "hex": "#52476F", "mat": "matte" }, "nail": { "hex": "#A29E95", "mat": "metal" } },
        "set": {
          "bones": {
            "spine": { "ctrl": [[0,0.6163,0],[0,0.7200,0],[0.008,0.8582,0],[0.012,0.9389,0]] },
            "neck":  { "ctrl": [[0.012,0.9389,0],[0.018,1.0253,0]] },
            "head":  { "ctrl": [[0.018,1.0253,0],[0.018,1.2000,0]] },
            "leg.R": { "ctrl": [[0,0.6163,0.0599],[0.014,0.3341,0.0576],[0,0.0634,0.0599],[0.076,0.0080,0.0622]], "foot": [0.025,0,0.0599] }
          },
          "parts": {
            "torso":     { "prof": [[0,0.0691,0.1014],[0.3211,0.0622,0.0806],[0.5533,0.0714,0.0991],[0.7500,0.0760,0.1129],[0.9107,0.0726,0.1094],[1,0.0645,0.0922]] },
            "neck":      { "prof": [[0,0.0346,0.0346],[1,0.0311,0.0311]] },
            "traps.R":   { "ctrl": [[-0.0115,0.9907,0.0346],[-0.0115,0.9504,0.1129]], "prof": [[0,0.0230,0.0230],[1,0.0184,0.0184]] },
            "head":      { "center": [-0.0046,1.0823,0], "radii": [0.0576,0.0697,0.0461] },
            "jaw":       { "center": [0.0230,1.0287,0], "radii": [0.0323,0.0207,0.0323] },
            "eye.R":     { "center": [0.0468,1.0812,0.0183], "radii": [0.0087,0.0087,0.0087] },
            "arm.R":     { "prof": [[0,0.0392,0.0392],[0.2016,0.0357,0.0357],[0.4922,0.0288,0.0288],[0.5956,0.0323,0.0323],[0.9163,0.0207,0.0207],[1,0.0207,0.0207]],
                           "regions": [ { "kind": "set", "swatch": "under", "when": { "s": [0, 0.438] }, "soft": 0.02 } ] },
            "deltoid.R": { "center": { "bone": "arm.R", "s": 0, "off": [0,-0.0046,0.0046] }, "radii": [0.0415,0.0415,0.0415] },
            "hand.R":    { "radii": [0.0392,0.0380,0.0311] },
            "leg.R":     { "prof": [[0,0.0599,0.0599],[0.2169,0.0530,0.0530],[0.3687,0.0369,0.0369],[0.4338,0.0346,0.0346],[0.5810,0.0392,0.0392],[0.8530,0.0207,0.0207],[1,0.0207,0.0207]] },
            "foot.R":    { "center": { "bone": "leg.R", "s": 1, "off": [-0.0322,0.0127,0] }, "radii": [0.0645,0.0207,0.0346], "swatch": "skin" }
          }
        },
        "remove": ["ear.R"],
        "arms": { "hangCtrl": [[0,0.9274,0.1267],[0.008,0.7200,0.1267],[0.016,0.5414,0.1267],[0.023,0.5069,0.1267]] },
        "builds": { "slim":     { "fit": 1.563, "armZ": 0.97, "legZ": 0.97, "limb": 0.94, "weight": 0.30, "hit": { "radius": 0.40, "height": 1.80, "featureApex": 2.10, "unfurled": { "radius": 0.90 } } },
                    "standard": { "fit": 1.615, "armZ": 1.00, "legZ": 1.00, "limb": 1.00, "weight": 0.45, "hit": { "radius": 0.42, "height": 1.86, "featureApex": 2.16, "unfurled": { "radius": 0.94 } } },
                    "broad":    { "fit": 1.667, "armZ": 1.03, "legZ": 1.03, "limb": 1.07, "weight": 0.25, "hit": { "radius": 0.44, "height": 1.92, "featureApex": 2.24, "unfurled": { "radius": 0.98 } } } },
        "heads": { "dome": {} },
        "hair": { "none": [] }, "beards": { "none": [] },
        "tones": { "skin": ["#817C9B","#6F6A93","#5C5885","#494675","#343357"], "accent": [], "accentFrom": "none" },
        "motion": { "strideScale": 1.05, "armSwingScale": 0.60, "runLeanAddDeg": 0 }
      }
    }
    """;

    /// <summary>The worn props the role presets name today (npc-looks.json's props), for the fixture's garb row. The
    /// shipped row reads them from the shipped presets instead.</summary>
    internal static readonly IReadOnlyList<string> FixtureWornProps = new[] { "prop.pack", "prop.strawhat", "prop.apron", "prop.softcap" };

    /// <summary>The saved revision-2 kit (S1a's fixture) with spec 3.1.1a's G as base, arms and heads and the
    /// schema keys a revision-3 kit carries (player.race, playerBuilds, the root builds' hit), and the races block
    /// given (Planoman alone when null).</summary>
    internal static JsonObject GKitJson(string? races = null)
    {
        var kit = JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath("humanoid-kit-rev2.json")))!.AsObject();
        kit["base"] = JsonNode.Parse(GBaseJson);
        kit["arms"] = JsonNode.Parse(GArmsJson);
        kit["heads"] = JsonNode.Parse(GHeadsJson);
        kit["player"]!["race"] = KitCatalog.Planoman;
        kit["envelope"]!["playerBuilds"] = new JsonArray("standard");
        var hits = new Dictionary<string, (double R, double H)> { ["slim"] = (0.38, 1.62), ["standard"] = (0.40, 1.70), ["broad"] = (0.44, 1.76) };
        foreach (var (b, (r, h)) in hits) kit["builds"]![b]!["hit"] = new JsonObject { ["radius"] = r, ["height"] = h };
        kit["races"] = JsonNode.Parse(races ?? """{ "planoman": { "weight": 1.00, "player": true, "stature": 1.70, "gearScale": 1.00, "restSplayAddDeg": 0, "nameFeature": [] } }""");
        return kit;
    }

    /// <summary>G with the four race bodies of spec 3.1.10 (and the Versyn's fixture fit).</summary>
    internal static JsonObject FiveRaceKitJson() => GKitJson(RacesJson);

    internal static KitCatalog Parse(JsonObject json) => KitCatalog.Parse(json.ToJsonString());

    private static KitCatalog Shipped
    {
        get
        {
            var (kit, warning, _) = KitCatalog.Load(LookConfigTests.Root);
            Assert.Null(warning);
            return kit!;
        }
    }

    private void Report(IReadOnlyList<string> lines, string what)
    {
        _out.WriteLine($"{what}: {lines.Count} failure(s)");
        foreach (var l in lines) _out.WriteLine("  " + l);
    }

    // ---- the machinery ------------------------------------------------------------------------------------------

    /// <summary>One composed body's T43 measures, plan units unless named, at its build's fit.</summary>
    internal sealed record Measures(double Fit, double CrownPlan, double ChinPlan, double HeadsTall, double HipFraction,
                                    bool HasDeltoid, double DeltoidBreadthTiles, double ChestOverWaist, double ThighFraction,
                                    double FootOverHead, double EyeTiles, double HandLateralTiles)
    {
        public double StatureTiles => CrownPlan * Fit;
    }

    /// <summary>The y half-extent of a blob turned by its Euler rot (exact for an ellipsoid: sqrt of the summed
    /// squares of each radius's turned y component); a blob with no rot is its y radius.</summary>
    private static double BlobYExtent(JsonObject part, KitVec radii)
    {
        if (part["rot"] is not JsonArray ro) return radii.Y;
        var rot = new KitVec((double)ro[0]!, (double)ro[1]!, (double)ro[2]!);
        var ex = new KitVec(1, 0, 0).Rotated(rot).Y * radii.X;
        var ey = new KitVec(0, 1, 0).Rotated(rot).Y * radii.Y;
        var ez = new KitVec(0, 0, 1).Rotated(rot).Y * radii.Z;
        return Math.Sqrt(ex * ex + ey * ey + ez * ez);
    }

    /// <summary>
    /// The drawn crown of a composed body (plan units): the highest point of any key-swatch part riding the head
    /// (the head blob, the Arval cranium, a muzzle; a claw, nail or eye is not the body's outline), a blob by its
    /// turned extent, a loft by its end controls plus the profile's larger half-axis there. Features (pieces) are
    /// never in a composed row, so they are excluded by construction, as D95's hit height asks.
    /// </summary>
    internal static double DrawnCrown(RaceBody body)
    {
        var best = double.NegativeInfinity;
        foreach (var part in (body.Row["parts"] as JsonArray)!.OfType<JsonObject>())
        {
            var id = (string?)part["id"];
            var swatch = (string?)part["swatch"];
            if (id is null || (string?)part["rides"] != "head.0" && id != "head") continue;
            if (swatch is null || !KitCatalog.KeySwatches.Contains(swatch)) continue;
            switch ((string?)part["kind"])
            {
                case "blob":
                    best = Math.Max(best, body.Center(id).Y + BlobYExtent(part, body.Radii(id)));
                    break;
                case "loft" when part["ctrl"] is JsonArray ctrl && ctrl.Count >= 2:
                {
                    var first = (JsonArray)ctrl[0]!;
                    var last = (JsonArray)ctrl[^1]!;
                    var (a0, b0) = body.Profile(id, 0);
                    var (a1, b1) = body.Profile(id, 1);
                    best = Math.Max(best, Math.Max((double)first[1]! + Math.Max(a0, b0), (double)last[1]! + Math.Max(a1, b1)));
                    break;
                }
            }
        }
        return best;
    }

    /// <summary>The chin: the lowest point of the head blob and the jaw (the face's bottom; spec 3.1.1a's chin).</summary>
    internal static double Chin(RaceBody body)
    {
        var low = double.PositiveInfinity;
        foreach (var id in new[] { "head", "jaw" })
            if (body.Part(id) is { } part)
                low = Math.Min(low, body.Center(id).Y - BlobYExtent(part, body.Radii(id)));
        return low;
    }

    internal static Measures Measure(KitCatalog kit, string race, string build)
    {
        var row = RaceTree.Compose(kit, race, build, RaceTree.HeadsOf(kit, race)[0]);
        var body = new RaceBody(row);
        var fit = RaceTree.BuildOf(kit, race, build).Fit;
        var crown = DrawnCrown(body);
        var chin = Chin(body);
        var hasDeltoid = body.HasPart("deltoid.R");
        // The deltoid-to-deltoid breadth: each cap's outer surface (its centre's z plus its z radius); a body with
        // no cap (revision 2's) reads its arm's root surface instead, and fails the deltoid row by having none.
        var halfBreadth = hasDeltoid
            ? body.Center("deltoid.R").Z + body.Radii("deltoid.R").Z
            : body.Ctrl("arm.R", 0).Z + body.Profile("arm.R", 0).B;
        var chest = body.Profile("torso", body.CtrlS("spine", 2)).B;
        var waist = body.Profile("torso", body.CtrlS("spine", 1)).B;
        return new Measures(
            fit, crown, chin, crown / (crown - chin), body.Ctrl("leg.R", 0).Y / crown,
            hasDeltoid, 2 * halfBreadth * fit, chest / waist, body.Profile("leg.R", 0).B / crown,
            2 * body.Radii("foot.R").X / (crown - chin), body.Center("eye.R").Y * fit, body.Radii("hand.R").Z * fit);
    }

    /// <summary>T43's G rows on Planoman at the standard build.</summary>
    internal static IReadOnlyList<string> GRowFailures(KitCatalog kit)
    {
        var m = Measure(kit, KitCatalog.Planoman, "standard");
        var lines = new List<string>();
        if (m.HeadsTall is < 7.3 or > 7.7) lines.Add($"heads tall {m.HeadsTall:0.00}, outside 7.3-7.7 (D91)");
        if (m.HipFraction is < 0.50 or > 0.53) lines.Add($"hip joint at {m.HipFraction:0.000} of the stature, outside 0.50-0.53 (D91)");
        if (!m.HasDeltoid) lines.Add("no deltoid cap (D91)");
        if (Math.Abs(m.DeltoidBreadthTiles - 0.55) > 0.02) lines.Add($"deltoid breadth {m.DeltoidBreadthTiles:0.000} tiles, outside 0.55 +- 0.02 (D91)");
        if (m.DeltoidBreadthTiles < 0.31 * m.StatureTiles) lines.Add($"deltoid breadth {m.DeltoidBreadthTiles:0.000} under 0.31 of the stature {m.StatureTiles:0.000} (D91)");
        if (m.ChestOverWaist < 1.25) lines.Add($"chest over waist {m.ChestOverWaist:0.000}, under 1.25 (D91)");
        if (m.ThighFraction < 0.055) lines.Add($"thigh radius {m.ThighFraction:0.0000} of the stature, under 0.055 (D91)");
        if (m.FootOverHead < 1.05) lines.Add($"foot {m.FootOverHead:0.000} head heights long, under 1.05 (D91)");
        if (Math.Abs(m.EyeTiles - 1.55) > 0.06) lines.Add($"eye at {m.EyeTiles:0.000} tiles, more than 0.06 from the 1.55 pivot (D91, fact 3)");
        return lines;
    }

    /// <summary>T43's size order (drawn crowns, tiles).</summary>
    internal static IReadOnlyList<string> OrderFailures(KitCatalog kit)
    {
        double Crown(string race, string build) => Measure(kit, race, build).StatureTiles;
        var p = Crown("planoman", "standard");
        var a = Crown("arval", "standard");
        var v = Crown("versyn", "standard");
        var s = Crown("solteria", "standard");
        var ns = Crown("nerrus", "slim");
        var n = Crown("nerrus", "standard");
        var lines = new List<string>();
        if (!(a < p)) lines.Add($"Arval {a:0.000} is not shorter than Planoman {p:0.000} (world:160)");
        if (!(v < p)) lines.Add($"Versyn {v:0.000} is not shorter than Planoman {p:0.000} (world:134)");
        if (!(p < s)) lines.Add($"Solteria {s:0.000} is not taller than Planoman {p:0.000} (world:176)");
        if (!(s < ns)) lines.Add($"Solteria {s:0.000} is not shorter than a slim Nerrus {ns:0.000} (world:176)");
        if (n - p is < 0.30 or > 0.61) lines.Add($"Nerrus {n:0.000} - Planoman {p:0.000} = {n - p:0.000}, outside the lore's one to two feet [0.30, 0.61] (world:146)");
        return lines;
    }

    /// <summary>T43's build rows (tiles, the standard build).</summary>
    internal static IReadOnlyList<string> BuildFailures(KitCatalog kit)
    {
        var p = Measure(kit, "planoman", "standard");
        var a = Measure(kit, "arval", "standard");
        var v = Measure(kit, "versyn", "standard");
        var lines = new List<string>();
        if (a.DeltoidBreadthTiles < p.DeltoidBreadthTiles + 0.06)
            lines.Add($"Arval deltoid breadth {a.DeltoidBreadthTiles:0.000} under Planoman's {p.DeltoidBreadthTiles:0.000} + 0.06 (world:160)");
        if (v.HandLateralTiles < 1.15 * p.HandLateralTiles)
            lines.Add($"Versyn hand lateral radius {v.HandLateralTiles:0.0000} under 1.15 x G's {p.HandLateralTiles:0.0000} (world:134)");
        return lines;
    }

    /// <summary>T43's colour rows.</summary>
    internal static IReadOnlyList<string> ColourFailures(KitCatalog kit)
    {
        var lines = new List<string>();
        var sol = kit.Races["solteria"].Tones!.Skin;
        for (var i = 0; i < sol.Count; i++)
        {
            var h = LookColor.FromHex(sol[i]).ToHsv().H;
            if (h is < 235 or > 275) lines.Add($"Solteria skin[{i}] {sol[i]} has hue {h:0.0}, outside the owner's blue-violet 235-275 (D94)");
        }
        var arval = kit.Races["arval"].Tones!;
        if (!arval.Rich) lines.Add("the Arval is not marked rich (D103, world:160)");
        lines.AddRange(KitLints.RicherThanPlanoman(arval.Skin, kit.SkinTones, "races.arval.tones.skin"));
        return lines;
    }

    /// <summary>
    /// T43's Versyn garb row (D97) over every look the race can resolve: each family every body may wear, drawn
    /// through the race's fit.family map (a heavy family drawn is a failure), at every step 1-4 and every variant (and
    /// none), each piece worn as fit.replace makes it; every worn prop; the race's always and feature pieces. A shell
    /// on the torso, on an arm from below s 0.55, or on a leg, hand or foot is a garment the lore forbids (bands and
    /// tubes are straps and rings; a bracer from s 0.55 is the art's).
    /// </summary>
    internal static IReadOnlyList<string> GarbFailures(KitCatalog kit, string race, IEnumerable<string> wornProps)
    {
        var r = kit.Races[race];
        var fit = r.Fit;
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        void Check(string pieceId, string where)
        {
            if (!kit.Pieces.TryGetValue(pieceId, out var p)) return;
            foreach (var f in p.Forms.Where(f => f.Kind == KitFormKind.Shell))
            {
                var b = f.Base;
                var forbidden = b == "torso" || b.StartsWith("leg.", StringComparison.Ordinal) || b.StartsWith("hand.", StringComparison.Ordinal)
                                || b.StartsWith("foot.", StringComparison.Ordinal) || b.StartsWith("arm.", StringComparison.Ordinal) && f.S0 < 0.55 - 1e-9;
                if (forbidden) lines.Add($"{pieceId} ({where}): SH on {b} over [{f.S0:0.###}, {f.S1:0.###}] (D97: no shell sleeve, trouser, boot, glove or torso)");
            }
        }
        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null && kv.Value.Races.Count == 0))
            {
                var key = $"{slot}.{name}";
                var drawnKey = fit is not null && fit.Family.TryGetValue(key, out var to) ? to : key;
                var drawn = KitLints.FamilyOf(kit, drawnKey);
                if (drawn is null) continue;
                if (drawn.Weight == "heavy") lines.Add($"{key} is drawn as {drawnKey}, a heavy-weight family (D97)");
                for (var step = 1; step <= 4; step++)
                    for (var v = -1; v < drawn.VariantsAt(step).Count; v++)
                        foreach (var id in kit.PiecesFor(drawn, step, v).SelectMany(id => KitLints.WornAs(fit, id)))
                            Check(id, $"{drawnKey} step {step} variant {v}");
            }
        foreach (var prop in wornProps)
            foreach (var id in KitLints.WornAs(fit, prop)) Check(id, $"worn prop {prop}");
        foreach (var id in r.Always.SelectMany(KitCatalog.Expand)) Check(id, "always");
        foreach (var (layer, l) in r.Features)
            foreach (var ids in l.Options.Values)
                foreach (var id in ids.SelectMany(KitCatalog.Expand)) Check(id, $"feature {layer}");
        return lines.ToArray();
    }

    // ---- the green fixtures: the machinery on the spec's own bodies -----------------------------------------------

    [Fact]
    public void SpecsGPassesTheGRows()
    {
        var kit = Parse(GKitJson());
        foreach (var n in kit.Notices) _out.WriteLine("notice: " + n);
        var m = Measure(kit, KitCatalog.Planoman, "standard");
        _out.WriteLine($"G: {m}");
        var lines = GRowFailures(kit);
        Report(lines, "G rows on spec 3.1.1a's G");
        Assert.Empty(lines);
        // Spec 3.1.1a's own figures, read back by the machinery (they are what made the rows' bands): 7.5 heads within
        // its rounding, the hip at 0.515, deltoid to deltoid 0.55, the eye at 1.59 tiles.
        Assert.InRange(m.HeadsTall, 7.38, 7.62);
        Assert.Equal(0.515, m.HipFraction, 3);
        Assert.Equal(0.547, m.DeltoidBreadthTiles, 3);
        Assert.Equal(1.589, m.EyeTiles, 3);
    }

    [Fact]
    public void SpecsRacesPassTheOrderBuildAndColourRows()
    {
        var kit = Parse(FiveRaceKitJson());
        foreach (var n in kit.Notices) _out.WriteLine("notice: " + n);
        foreach (var race in new[] { "planoman", "versyn", "arval", "nerrus", "solteria" })
            foreach (var build in new[] { "slim", "standard", "broad" })
                _out.WriteLine($"{race} {build}: crown {Measure(kit, race, build).StatureTiles:0.000} tiles");
        var order = OrderFailures(kit);
        Report(order, "order");
        var build_ = BuildFailures(kit);
        Report(build_, "build");
        var colour = ColourFailures(kit);
        Report(colour, "colour");
        Assert.Empty(order);
        Assert.Empty(build_);
        Assert.Empty(colour);
    }

    [Fact]
    public void AVersynWithTheFixtureFitWearsNoHeavyClothes()
    {
        var kit = Parse(FiveRaceKitJson());
        var lines = GarbFailures(kit, "versyn", FixtureWornProps);
        Report(lines, "garb (fixture fit)");
        Assert.Empty(lines);
        // The row reads real looks: revision 2's families do put shells on every forbidden part, and Planoman (no fit)
        // wears them all, so the same machinery is red on a race that keeps them.
        var planoman = GarbFailures(kit, "planoman", FixtureWornProps);
        Assert.Contains(planoman, l => l.StartsWith("robe.sleeve.R", StringComparison.Ordinal));
        Assert.Contains(planoman, l => l.StartsWith("plate.torso", StringComparison.Ordinal));
        Assert.Contains(planoman, l => l.StartsWith("trousers.R", StringComparison.Ordinal));
        Assert.Contains(planoman, l => l.StartsWith("glove.R", StringComparison.Ordinal));
        Assert.Contains(planoman, l => l.StartsWith("boot.R", StringComparison.Ordinal));
        Assert.Contains(planoman, l => l.Contains("heavy-weight family", StringComparison.Ordinal));
        // A bracer from s 0.55 is the art's and is never flagged: every arm shell the row names starts below 0.55.
        foreach (var l in planoman.Where(l => l.Contains("SH on arm.", StringComparison.Ordinal)))
        {
            var from = l[(l.IndexOf("over [", StringComparison.Ordinal) + 6)..];
            Assert.True(double.Parse(from[..from.IndexOf(',')], System.Globalization.CultureInfo.InvariantCulture) < 0.55, l);
        }
        Assert.All(BracerPieces(kit), id => Assert.DoesNotContain(planoman, l => l.StartsWith(id + " ", StringComparison.Ordinal)));
    }

    /// <summary>The pieces whose every shell is an arm shell starting at or past s 0.55 (bracers, cuffs): the row must
    /// leave them be. Revision 2's kit has some, so the check is never vacuous.</summary>
    private static IReadOnlyList<string> BracerPieces(KitCatalog kit)
    {
        var ids = kit.Pieces.Values
                     .Where(p => p.Forms.Any(f => f.Kind == KitFormKind.Shell)
                                 && p.Forms.Where(f => f.Kind == KitFormKind.Shell).All(f => f.Base.StartsWith("arm.", StringComparison.Ordinal) && f.S0 >= 0.55))
                     .Select(p => p.Id).ToArray();
        Assert.NotEmpty(ids);
        return ids;
    }

    // ---- the red fixtures (spec T43's "must fail") ----------------------------------------------------------------

    [Fact]
    public void Revision2sBodyFailsTheGRows()
    {
        var kit = KitCatalog.Parse(File.ReadAllText(KitCatalogTests.FixturePath("humanoid-kit-rev2.json")));
        var m = Measure(kit, KitCatalog.Planoman, "standard");
        _out.WriteLine($"revision 2: {m}");
        var lines = GRowFailures(kit);
        Report(lines, "G rows on revision 2's body");
        // Fact 104: 5.9 heads, the hip at 0.434 of the stature, no deltoid.
        Assert.Equal(5.88, m.HeadsTall, 2);
        Assert.Equal(0.434, m.HipFraction, 3);
        Assert.Contains(lines, l => l.StartsWith("heads tall", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("hip joint", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("no deltoid", StringComparison.Ordinal));
    }

    [Fact]
    public void GWithThinArmsFailsTheBreadthRow()
    {
        // The arm's radii (its loft and its deltoid cap) scaled by 0.8: the shoulders lose their cap's breadth.
        var json = GKitJson();
        foreach (var part in json["base"]!["parts"]!.AsArray().OfType<JsonObject>())
        {
            switch ((string?)part["id"])
            {
                case "arm.R":
                    foreach (var k in part["prof"]!.AsArray().OfType<JsonArray>()) { k[1] = (double)k[1]! * 0.8; k[2] = (double)k[2]! * 0.8; }
                    break;
                case "deltoid.R":
                    part["radii"] = new JsonArray(part["radii"]!.AsArray().Select(r => (JsonNode?)((double)r! * 0.8)).ToArray());
                    break;
            }
        }
        var lines = GRowFailures(Parse(json));
        Report(lines, "G rows with thin arms");
        Assert.Contains(lines, l => l.StartsWith("deltoid breadth", StringComparison.Ordinal) && l.Contains("0.55 +- 0.02", StringComparison.Ordinal));
    }

    [Fact]
    public void AnArvalStandingAboveThePlanomanFailsTheOrder()
    {
        var json = FiveRaceKitJson();
        var arval = json["races"]!["arval"]!.AsObject();
        arval["builds"]!["standard"]!["fit"] = 1.75 / KitCatalog.PlanStature;
        arval["stature"] = 1.75;
        var kit = Parse(json);
        _out.WriteLine($"arval standard crown {Measure(kit, "arval", "standard").StatureTiles:0.000}");
        var lines = OrderFailures(kit);
        Report(lines, "order with a 1.75 Arval");
        Assert.Contains(lines, l => l.StartsWith("Arval", StringComparison.Ordinal));
    }

    [Fact]
    public void AGreenSolteriaFailsTheColourRow()
    {
        // The lore's superseded green and bark-brown (world:176): one tone at hue 120 (saturation 0.42, under the cap).
        var json = FiveRaceKitJson();
        json["races"]!["solteria"]!["tones"]!["skin"]![2] = "#3E6B3E";
        var lines = ColourFailures(Parse(json));
        Report(lines, "colour with a green Solteria");
        Assert.Contains(lines, l => l.StartsWith("Solteria skin[2]", StringComparison.Ordinal));
    }

    [Fact]
    public void AVersynFitThatKeepsTheRobeSleeveFailsTheGarbRow()
    {
        var json = FiveRaceKitJson();
        json["races"]!["versyn"]!["fit"]!["replace"]!.AsObject().Remove("robe.sleeve.X");
        var lines = GarbFailures(Parse(json), "versyn", FixtureWornProps);
        Report(lines, "garb with robe.sleeve.X left in");
        Assert.Contains(lines, l => l.StartsWith("robe.sleeve.R", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("robe.sleeve.L", StringComparison.Ordinal));
        // And a heavy family left unmapped is the row's other half.
        var heavy = FiveRaceKitJson();
        heavy["races"]!["versyn"]!["fit"]!["family"]!.AsObject().Remove("chestplate.heavy");
        Assert.Contains(GarbFailures(Parse(heavy), "versyn", FixtureWornProps), l => l.StartsWith("chestplate.heavy is drawn as chestplate.heavy", StringComparison.Ordinal));
    }

    // ---- the shipped rows (unskipped by the data tasks; green through W2c and W2e) --------------------------------

    [Fact(Skip = GCanonSkip)]
    public void ShippedGKeepsTheOwnersProportions()
    {
        var lines = GRowFailures(Shipped);
        Report(lines, "G rows on the shipped kit");
        Assert.Empty(lines);
    }

    [Fact(Skip = RaceCanonSkip)]
    public void ShippedRacesKeepTheLoresOrderBuildAndColour()
    {
        var kit = Shipped;
        var lines = OrderFailures(kit).Concat(BuildFailures(kit)).Concat(ColourFailures(kit)).ToArray();
        Report(lines, "race rows on the shipped kit");
        Assert.Empty(lines);
    }

    [Fact(Skip = RaceCanonSkip)]
    public void ShippedVersynWearsNoHeavyClothes()
    {
        var (looks, warning, _) = NpcLooksConfig.Load(LookConfigTests.Root);
        Assert.Null(warning);
        var props = looks.Presets.Values.SelectMany(p => p.Props.Values).Distinct(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(props);
        var lines = GarbFailures(Shipped, "versyn", props);
        Report(lines, "garb on the shipped kit");
        Assert.Empty(lines);
    }
}
