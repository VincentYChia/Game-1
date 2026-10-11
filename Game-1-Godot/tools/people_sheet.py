# -*- coding: utf-8 -*-
"""
PeopleLab review sheets and silhouette metrics (people and gear build spec, sections 11.1 and 12).

    python people_sheet.py <shot dir>        run the self-check, then read PeopleLab's captures and
                                             metrics_raw.json and write the sheets of every set the run
                                             holds, plus metrics.md, into <shot dir>
    python people_sheet.py --self-check      run only the known-bad fixtures (no Godot needed);
                                             exit code 0 = every fixture failed as designed
    --lineup <png>                           the owner's `Line up v3.png`, set beside the races lineup
                                             and the bases builds (spec 12 revision 3)

Only PIL and numpy, and body_sheet.py's metric code (mask decode, edge contrast, IoU, dilate and
erode, the thumbnail strips), imported rather than restated, so a creature and a person are
measured by one implementation (spec 12).

THE SELF-CHECK RUNS FIRST, BEFORE EVERY SHEET (spec 11.1 T2, T5). A metric that cannot fail
passes everything, and a sheet that says PASS on a broken metric is worse than no sheet. So
each run first measures three fixtures that MUST fail, and refuses to write a single sheet if
any of them passes:
  1. two helmets with identical outlines (T2: one family drawn twice is not two families),
  2. padded against padded with a skirt 10% longer (T2's different-weight threshold: a tiny
     change does not read as a different family),
  3. a mid-grey figure on mid-grey ground (T5: a figure that washes into its ground).
Each fixture has a control beside it that must PASS (a great helm against a round cap; a dark
figure on the same ground), so a metric that fails everything is caught too.
Revision 3 (S6) adds T37's fixtures (spec 11.2) and T38's: Planoman against itself must fail A and
C; Planoman against a copy with 10% broader shoulders must fail C; two toy races that differ only in
skin tone must fail A, B and C; a toy race that differs only by a crest seen edge-on in profile must
fail its side-view row and so fail as a pair (its front row passes); a pale crest on a dark figure
must fail T38's feature-window contrast (the whole figure's T5 passes, which is why the window
exists), with a dark crest as its control.

THE LAYOUT PeopleLab writes: <shot>/<set>/<figure id>/<view>.png and mask_<view>.png, one
<shot>/metrics_raw.json with every figure's record (its facts, its recipe, its joints' world
positions and, per view, where the view draws each joint: proj.<view>.joints, ground and
pxPerTile). The region crops of T2 are cut between those projected joints, never guessed from
the silhouette, so a helmet or a skirt cannot move the band it is measured in.

THE SETS this file knows are the ones built so far: `bases` (W1d), `races` (S6, revision 3: T37's
A, B and C over eight views and every layer combination, T38 per ramp, the name features by LOD,
the wings, the lineup and blind-naming sheet #3 with its key; S6 prints them, W2e gates them), and
`families` and `materials` (W2c: T2's gated rows, T4's close half at eye8 and its distance half at
game14 and eye14 - the bracket, the signature and T2's family rows at steps 3 and 4 - T13's shoulder
rows, the T11 sheet, blind-naming sheet #1 with its key; T3, T5 on the plate figure and T33's lit
row). Each later wave adds its own (weapons W3e, fp W4e, roles, player, motion, flair and ui W5e); a
set the run holds that this file does not know is a loud error, never a silently missing sheet.
W2c's self-check adds T4's distance-half fixtures: a band 1 px proud must fail the bracket (the
opening removes it) beside a flare that passes, and an identical pair must fail the signature beside
a hood against a great helm that passes.

Every threshold is the spec's, stated once below; people_sheet never tunes one. Every metric is
printed even when it passes, and a FLAG is printed where the spec makes a miss the owner's call
rather than a gate (T5 on a skin tone is O7's case, spec 11.1 and 14's wave-1 gate).
"""
import argparse
import hashlib
import json
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import body_sheet as bs  # noqa: E402  (the shared metric code, spec 12)

# ---------------------------------------------------------------------------------------------------
# Thresholds (spec 11.1), stated once. people_sheet never tunes them; if one is wrong the spec changes
# first.
# ---------------------------------------------------------------------------------------------------
IOU_DIFFERENT = 0.85          # T2: different weights or different slots' families must sit below this
IOU_SAME_WEIGHT = 0.92        # T2: two families of one weight (padded vs mail); every chest family vs the
                              # empty chest slot (D88); heavy T2 vs heavy T3 (D74)
CONTRAST_MIN = bs.CONTRAST_MIN    # T5: 1.35, CBS's metric and number
CONTRAST_VIEWS = bs.CONTRAST_VIEWS  # T5: game8, game14, high14, at noon
BAND_PX = bs.BAND_PX          # T5: the 3-px edge band and ground ring
COVER = 0.5                   # a pixel is the figure's when its decoded coverage is at least a half (CBS 9.2)

# The region crops of T2 (spec 11.1), each a band of whole image rows between two heights the figure's
# own joints fix, measured where the view projects them. A band is cut at full frame width and kept at
# the capture's one pixel scale; two crops are compared on a common canvas with their ANCHORS aligned,
# never rescaled, so a bigger helmet is bigger (spec: "padded to a common canvas at one pixel scale, never
# rescaled, so size differences count"). The anchor is the band's body-side end, the edge no worn piece
# can move: the neck for a head (a plume lifts the top, never the neck), the ground for feet and legs,
# the shoulder joint for the shoulders and the chest; horizontally it is always the figure's axis.
#
# Where the spec names a body landmark the joints do not carry, the reading is written here once:
#   * "neck" is the joint neck.0, the neck's base (a gorget or an aventail is part of what a helmet adds).
#   * "fist": the hand's lowest point lies half a forearm past the wrist (spec 3.1.1's numbers: wrist
#     y 0.822, forearm 0.266, hand bottom 0.689 tiles at the standard build, so 0.133 = 0.50 forearm);
#     the band ends 0.60 forearm past the wrist so a gauntlet's cuff or knuckle plate stays inside it.
#   * "the shoulder line" is the top of the shoulder, the shoulder joint less the upper arm's radius
#     (0.040 plan = 0.06 tiles at the standard build); the SHOULDER band starts 0.10 tiles above the joint
#     so a pad that rises off the shoulder is inside it (the chin is at 0.11, so the head stays out).
#   * "chest" is the joint spine.2; "mid-thigh" is half way between the hip (leg.X.0) and the knee (leg.X.1).
#   * "ground" is the lowest covered row: in a pitched view a toe nearer the camera than the root sits
#     below the root's own projection, and nothing a figure wears hangs below its soles.
FIST_FOREARMS = 0.60
SHOULDER_LINE_TILES = 0.06
SHOULDER_PAD_TILES = 0.10
REGIONS = ('HEAD', 'HANDS', 'FEET', 'LEGS', 'SHOULDER', 'CHEST', 'FIGURE')

SHEET_TILE = 200


# ---------------------------------------------------------------------------------------------------
# Region crops and the T2 IoU
# ---------------------------------------------------------------------------------------------------
def _rows(proj, *ids):
    """The projected rows of the named joints the view carries (left and right both, where both exist)."""
    js = proj.get('joints', {})
    return [float(js[i][1]) for i in ids if i in js and js[i] is not None and js[i][1] is not None]


def _covered_rows(mask):
    rows = np.nonzero(mask.any(axis=1))[0]
    return (int(rows.min()), int(rows.max())) if len(rows) else (None, None)


def region_band(mask, proj, region):
    """(top row, bottom row, anchor row) of a region on one view, or None when the view lacks a joint it
    needs. Rows are image rows (y down). See REGIONS above for every reading."""
    top_m, bottom_m = _covered_rows(mask)
    if top_m is None:
        return None
    ppt = float(proj.get('pxPerTile') or 0.0)
    if region == 'FIGURE':
        return top_m, bottom_m, bottom_m
    if region == 'HEAD':
        neck = _rows(proj, 'neck.0')
        return (top_m, max(neck), max(neck)) if neck else None
    if region in ('FEET', 'LEGS'):
        j = _rows(proj, 'leg.R.1', 'leg.L.1') if region == 'FEET' else _rows(proj, 'leg.R.0', 'leg.L.0')
        return (min(j), bottom_m, bottom_m) if j else None
    if region == 'HANDS':
        elbow, wrist = _rows(proj, 'arm.R.1', 'arm.L.1'), _rows(proj, 'arm.R.2', 'arm.L.2')
        if not elbow or not wrist:
            return None
        e, w = min(elbow), max(wrist)
        return e, w + FIST_FOREARMS * abs(w - e), e
    shoulder = _rows(proj, 'arm.R.0', 'arm.L.0')
    if not shoulder or ppt <= 0:
        return None
    s = min(shoulder)
    if region == 'SHOULDER':
        chest = _rows(proj, 'spine.2')
        return (s - SHOULDER_PAD_TILES * ppt, max(chest), s) if chest else None
    if region == 'CHEST':
        hip, knee = _rows(proj, 'leg.R.0', 'leg.L.0'), _rows(proj, 'leg.R.1', 'leg.L.1')
        if not hip or not knee:
            return None
        return s - SHOULDER_LINE_TILES * ppt, 0.5 * (max(hip) + max(knee)), s
    raise ValueError('unknown region %r' % region)


def region_cut(mask, proj, region):
    """The band's covered pixels as integer offsets from the anchor (the figure's axis column, the band's
    anchor row), or None. Offsets, not an image: two cuts meet on a common canvas by their anchors."""
    band = region_band(mask, proj, region)
    if band is None:
        return None
    top, bottom, anchor = band
    h = mask.shape[0]
    r0, r1 = max(0, int(math.ceil(top))), min(h - 1, int(math.floor(bottom)))
    if r1 < r0:
        return None
    ys, xs = np.nonzero(mask[r0:r1 + 1, :])
    ax = int(round(float(proj['ground'][0])))
    return np.stack([ys + r0 - int(round(anchor)), xs - ax], axis=1)


def canvas_iou(a, b):
    """IoU of two offset sets on their common canvas (union extent, one pixel scale, nothing rescaled)."""
    if a is None or b is None:
        return None
    if len(a) == 0 and len(b) == 0:
        return None
    both = np.concatenate([a, b]) if len(a) and len(b) else (a if len(a) else b)
    y0, x0 = both.min(axis=0)
    y1, x1 = both.max(axis=0)
    ca = np.zeros((y1 - y0 + 1, x1 - x0 + 1), dtype=bool)
    cb = np.zeros_like(ca)
    if len(a):
        ca[a[:, 0] - y0, a[:, 1] - x0] = True
    if len(b):
        cb[b[:, 0] - y0, b[:, 1] - x0] = True
    return bs.iou(ca, cb)


def region_iou(mask_a, proj_a, mask_b, proj_b, region):
    return canvas_iou(region_cut(mask_a, proj_a, region), region_cut(mask_b, proj_b, region))


def edge_contrast(rgb, cover):
    """T5 (CBS's metric, body_sheet's code): the mean display luma of the 3-px edge band against the 3-px
    ground ring, larger over smaller; with the two lumas, or None when the mask is empty."""
    return bs.edge_contrast(rgb, cover)


def run_widths(mask, row, axis_x):
    """(the covered run through the axis, the whole covered span) on one image row, in pixels. The run
    through the axis is the torso alone where the arms hang clear of it; the span includes the arms."""
    r = int(round(row))
    if r < 0 or r >= mask.shape[0]:
        return None, None
    line = mask[r]
    xs = np.nonzero(line)[0]
    if len(xs) == 0:
        return 0, 0
    span = int(xs.max() - xs.min() + 1)
    a = int(round(axis_x))
    if a < 0 or a >= len(line) or not line[a]:
        return 0, span
    lo = a
    while lo > 0 and line[lo - 1]:
        lo -= 1
    hi = a
    while hi < len(line) - 1 and line[hi + 1]:
        hi += 1
    return hi - lo + 1, span


# ---------------------------------------------------------------------------------------------------
# The self-check: three fixtures that must fail, each beside a control that must pass
# ---------------------------------------------------------------------------------------------------
SYN = 480                     # synthetic frame, px
SYN_SS = 4                    # supersampling, as body_sheet's synth_mask
SYN_PPT = 200.0               # px per tile of the synthetic figure (about eye8's scale and a half)


def _syn_proj():
    """Joint rows of a standing synthetic figure at SYN_PPT, from spec 3.1.1's standard build (tiles):
    neck base 1.328, shoulder 1.364, elbow 1.086, wrist 0.822, chest (spine.2) 1.151, hip 0.738, knee 0.40."""
    g = SYN - 20
    ax = SYN / 2.0
    def at(x_tiles, y_tiles):
        return [ax + x_tiles * SYN_PPT, g - y_tiles * SYN_PPT]
    j = {'neck.0': at(0, 1.328), 'head.0': at(0, 1.438), 'spine.2': at(0, 1.151),
         'arm.R.0': at(0.199, 1.364), 'arm.L.0': at(-0.199, 1.364),
         'arm.R.1': at(0.228, 1.086), 'arm.L.1': at(-0.228, 1.086),
         'arm.R.2': at(0.256, 0.822), 'arm.L.2': at(-0.256, 0.822),
         'leg.R.0': at(0.09, 0.738), 'leg.L.0': at(-0.09, 0.738),
         'leg.R.1': at(0.09, 0.40), 'leg.L.1': at(-0.09, 0.40)}
    return {'joints': j, 'ground': [ax, g], 'pxPerTile': SYN_PPT}


def _syn_draw(shapes):
    """Coverage 0..1 of a list of ('ellipse'|'rect'|'poly', points in tiles about the axis and ground), drawn
    4x supersampled and box-filtered, as body_sheet's synth_mask."""
    n = SYN * SYN_SS
    img = Image.new('L', (n, n), 0)
    d = ImageDraw.Draw(img)
    g, ax = (SYN - 20) * SYN_SS, SYN / 2.0 * SYN_SS
    k = SYN_PPT * SYN_SS
    def pt(x, y):
        return (ax + x * k, g - y * k)
    for kind, pts in shapes:
        p = [pt(x, y) for x, y in pts]
        if kind == 'ellipse':
            (x0, y0), (x1, y1) = p
            d.ellipse([min(x0, x1), min(y0, y1), max(x0, x1), max(y0, y1)], fill=255)
        elif kind == 'rect':
            (x0, y0), (x1, y1) = p
            d.rectangle([min(x0, x1), min(y0, y1), max(x0, x1), max(y0, y1)], fill=255)
        else:
            d.polygon(p, fill=255)
    a = np.asarray(img, dtype=np.float64) / 255.0
    return a.reshape(SYN, SYN_SS, SYN, SYN_SS).mean(axis=(1, 3))


def _syn_body(skirt_to=None, head=('ellipse', [(-0.135, 1.30), (0.135, 1.70)]), helmet=None):
    """A standing figure in the spec's proportions: head, neck, torso, hanging arms, legs; optionally a
    helmet over the head and a padded tunic whose skirt flares from the waist down to `skirt_to` (tiles)."""
    shapes = [head,
              ('rect', [(-0.06, 1.28), (0.06, 1.42)]),                      # neck
              ('poly', [(-0.20, 1.40), (0.20, 1.40), (0.16, 0.74), (-0.16, 0.74)]),   # torso
              ('poly', [(0.20, 1.40), (0.26, 1.40), (0.30, 0.70), (0.22, 0.70)]),     # arm R
              ('poly', [(-0.20, 1.40), (-0.26, 1.40), (-0.30, 0.70), (-0.22, 0.70)]),  # arm L
              ('rect', [(0.03, 0.0), (0.15, 0.76)]), ('rect', [(-0.15, 0.0), (-0.03, 0.76)])]  # legs
    if helmet is not None:
        shapes.extend(helmet if isinstance(helmet, list) else [helmet])
    if skirt_to is not None:
        # the padded tunic's skirt: a trapezoid flaring from the waist (0.80) to its hem
        shapes.append(('poly', [(-0.17, 0.80), (0.17, 0.80), (0.21, skirt_to), (-0.21, skirt_to)]))
    return _syn_draw(shapes) >= COVER


def _syn_rgb(cover, figure_rgb, ground_rgb):
    """A flat-shaded colour frame: the figure in one colour over a flat ground (display sRGB, 0..1)."""
    out = np.empty(cover.shape + (3,))
    out[...] = ground_rgb
    out[cover >= COVER] = figure_rgb
    return out


def self_check(verbose=True):
    """Runs every fixture; returns (ok, lines). ok means every must-fail fixture FAILED its metric and
    every control PASSED it."""
    lines, ok = [], True
    proj = _syn_proj()

    def report(name, want_fail, value, passes, rule):
        nonlocal ok
        verdict = 'FAIL' if not passes else 'PASS'
        good = (verdict == 'FAIL') == want_fail
        ok &= good
        lines.append('  %-58s %s %s -> %s (must %s)  %s' % (
            name, rule, bs.fmt(value), verdict, 'FAIL' if want_fail else 'PASS', 'ok' if good else 'BROKEN'))

    # 1. T2: two helmets with identical outlines. One is drawn as one polygon, the other as the same outline
    # built from two overlapping pieces (a dome and a skirt), so they differ in how they are made and not at
    # all in the outline: a different-family IoU must call them the SAME family.
    dome = ('poly', [(-0.16, 1.36), (0.16, 1.36), (0.17, 1.55), (0.12, 1.70), (0, 1.75), (-0.12, 1.70), (-0.17, 1.55)])
    a = _syn_body(helmet=dome)
    b = _syn_body(helmet=[('poly', [(-0.17, 1.55), (-0.12, 1.70), (0, 1.75), (0.12, 1.70), (0.17, 1.55)]),
                          ('poly', [(-0.16, 1.36), (0.16, 1.36), (0.17, 1.55), (-0.17, 1.55)])])
    v = region_iou(a, proj, b, proj, 'HEAD')
    report('T2 HEAD: two helmets, identical outline', True, v, v is not None and v < IOU_DIFFERENT, 'IoU<%.2f' % IOU_DIFFERENT)
    great = _syn_body(helmet=('rect', [(-0.22, 1.34), (0.22, 1.95)]))
    cap = _syn_body(helmet=('ellipse', [(-0.14, 1.52), (0.14, 1.72)]))
    v = region_iou(great, proj, cap, proj, 'HEAD')
    report('  control: great helm vs round cap', False, v, v is not None and v < IOU_DIFFERENT, 'IoU<%.2f' % IOU_DIFFERENT)

    # 2. T2: padded against padded with a skirt 10% longer. The skirt runs from the waist (0.80) to a hem at
    # 0.62, inside the CHEST band (it ends at mid-thigh, 0.569); 10% longer puts the hem at 0.602. A tiny
    # change must not pass the different-weight threshold.
    waist, hem = 0.80, 0.62
    longer = waist - 1.10 * (waist - hem)
    a = _syn_body(skirt_to=hem)
    b = _syn_body(skirt_to=longer)
    v = region_iou(a, proj, b, proj, 'CHEST')
    report('T2 CHEST: padded vs its skirt 10%% longer (hem %.3f vs %.3f)' % (hem, longer), True, v,
           v is not None and v < IOU_DIFFERENT, 'IoU<%.2f' % IOU_DIFFERENT)
    bare = _syn_body()
    robe = _syn_body() | (_syn_draw([('poly', [(-0.24, 1.40), (0.24, 1.40), (0.36, 0.0), (-0.36, 0.0)])]) >= COVER)
    v = region_iou(bare, proj, robe, proj, 'CHEST')
    report('  control: bare chest vs a robe', False, v, v is not None and v < IOU_DIFFERENT, 'IoU<%.2f' % IOU_DIFFERENT)

    # 3. T5: a mid-grey figure on mid-grey ground. Display sRGB 0.50 grey on a ground of display luma 0.55:
    # the edge band and the ground ring differ by a ratio of 1.10, under 1.35. The control is a dark figure
    # (display 0.20) on the same ground.
    fig = _syn_body(skirt_to=hem)
    ground = (0.55, 0.55, 0.55)
    r = edge_contrast(_syn_rgb(fig.astype(float), (0.50, 0.50, 0.50), ground), fig.astype(float))
    v = r[0] if r else None
    report('T5: mid-grey figure on mid-grey ground', True, v, v is not None and v >= CONTRAST_MIN, '>=%.2f' % CONTRAST_MIN)
    r = edge_contrast(_syn_rgb(fig.astype(float), (0.20, 0.20, 0.20), ground), fig.astype(float))
    v = r[0] if r else None
    report('  control: dark figure on the same ground', False, v, v is not None and v >= CONTRAST_MIN, '>=%.2f' % CONTRAST_MIN)

    # The region machinery itself: a cut must keep its pixel scale (a figure drawn 20% larger must come back
    # with 20% more rows in its HEAD band, not be scaled to fit) and anchors must align (a figure shifted
    # sideways by 37 px must give IoU 1 against itself).
    shifted_proj = json.loads(json.dumps(proj))
    shifted = np.roll(a, 37, axis=1)
    for k in shifted_proj['joints']:
        shifted_proj['joints'][k][0] += 37
    shifted_proj['ground'][0] += 37
    v = region_iou(a, proj, shifted, shifted_proj, 'CHEST')
    good = v is not None and v > 0.999
    ok &= good
    lines.append('  %-58s IoU %s (must be 1.000)  %s' % ('anchor: the same figure moved 37 px sideways', bs.fmt(v), 'ok' if good else 'BROKEN'))
    small, big = _syn_body(helmet=('ellipse', [(-0.14, 1.40), (0.14, 1.70)])), _syn_body(helmet=('ellipse', [(-0.14, 1.40), (0.14, 1.76)]))
    ra, rb = region_band(small, proj, 'HEAD'), region_band(big, proj, 'HEAD')
    grow = (rb[1] - rb[0]) - (ra[1] - ra[0])
    good = abs(grow - 0.06 * SYN_PPT) <= 2
    ok &= good
    lines.append('  %-58s %+.0f rows (must be %+.0f +-2)  %s' % ('scale: a helmet 0.06 tiles taller', grow, 0.06 * SYN_PPT, 'ok' if good else 'BROKEN'))

    # Called first and anded after: `ok &= f()` would read ok BEFORE f's own reports cleared it.
    races_ok = _self_check_races(report, lines)
    ok &= races_ok
    # W2c: T4's distance half (spec 11.1: "people_sheet.py --self-check adds a band-only pair (must fail (a)) and an
    # identical pair (must fail (b))"), each beside a control that must pass.
    distance_ok = _self_check_distance(report, lines)
    ok &= distance_ok

    lines.insert(0, '[people_sheet] self-check (spec 11.1 T2, T4, T5; 11.2 T37, T38): the known-bad fixtures must FAIL, their controls PASS')
    lines.append('[people_sheet] self-check %s' % ('PASS' if ok else 'FAIL'))
    if verbose:
        print('\n'.join(lines))
    return ok, lines


def _syn_person(shoulder=1.0, crest=None):
    """Coverage of a standing synthetic person in G's heroic proportions (spec 3.1.1a: a deltoid-to-deltoid
    breadth of about 0.55 tiles, arms about 0.12 tiles thick, a 1.70 crown), its shoulder line widened by
    `shoulder` (1.10 = 10% broader: the torso's top and the arms' hang move out, the arms keep their
    thickness), with an optional crest (a list of shapes) on top. The arms are G's thickness on purpose: a
    stick-thin synthetic arm would make a 10% move look like a new silhouette, which real bodies are not."""
    d = 0.215 * (shoulder - 1.0)          # how far each shoulder joint moves out, tiles
    t = 0.215 + d                         # the torso's half-width at the shoulder line
    shapes = [('ellipse', [(-0.115, 1.47), (0.115, 1.70)]),
              ('rect', [(-0.06, 1.38), (0.06, 1.50)]),
              ('poly', [(-t, 1.42), (t, 1.42), (0.15, 0.80), (-0.15, 0.80)]),
              ('poly', [(0.16 + d, 1.44), (0.28 + d, 1.44), (0.29 + d, 0.78), (0.18 + d, 0.78)]),
              ('poly', [(-0.16 - d, 1.44), (-0.28 - d, 1.44), (-0.29 - d, 0.78), (-0.18 - d, 0.78)]),
              ('rect', [(0.02, 0.0), (0.15, 0.84)]), ('rect', [(-0.15, 0.0), (-0.02, 0.84)])]
    return _syn_draw(shapes + (crest or []))


def _self_check_races(report, lines):
    """T37's and T38's fixtures (spec 11.2), on synthetic figures at SYN_PPT with the crown at 1.70 tiles.
    Each fixture is a pair (or a figure) that MUST fail its row; `report` counts a fixture that passes as
    BROKEN. Returns False only for a structural check of the masks' machinery that went wrong."""
    proj = _syn_proj()
    ground = proj['ground']
    crown_y = ground[1] - 1.70 * SYN_PPT
    ppt = SYN_PPT

    def masks(cov):
        return t37_masks(cov, ground, crown_y, 1.70, ppt)

    def iou3(c1, c2):
        a, b = masks(c1), masks(c2)
        return [bs.iou(x, y) for x, y in zip(a, b)]

    plano = _syn_person()
    a, b, c = iou3(plano, plano)
    report('T37 A: Planoman against itself', True, a, a < T37_CROSS_A, 'IoU<%.2f' % T37_CROSS_A)
    report('T37 C: Planoman against itself', True, c, c < T37_CROSS_C, 'IoU<%.2f' % T37_CROSS_C)
    broad = _syn_person(shoulder=1.10)
    _, _, c = iou3(plano, broad)
    report('T37 C: Planoman vs 10% broader shoulders (not a new race)', True, c, c < T37_CROSS_C, 'IoU<%.2f' % T37_CROSS_C)
    # Two toy races that differ only in skin tone draw the same mask: nothing a silhouette metric can see.
    a, b, c = iou3(plano, plano.copy())
    report('T37 A: two toy races differing only in skin tone', True, a, a < T37_CROSS_A, 'IoU<%.2f' % T37_CROSS_A)
    report('T37 B: the same pair', True, b, b < T37_CROSS_B, 'IoU<%.2f' % T37_CROSS_B)
    report('T37 C: the same pair', True, c, c < T37_CROSS_C, 'IoU<%.2f' % T37_CROSS_C)
    # A crest seen edge-on in profile: from the front a broad fan on the skull, from the side a fin so thin
    # it is under the 2x2 opening. The pair's worst view (the side) must fail B, though its front row passes:
    # what proves every view is measured (measuring only the front would pass the pair).
    fan = [('poly', [(-0.22, 1.62), (0.22, 1.62), (0.16, 1.98), (-0.16, 1.98)])]
    fin = [('rect', [(-0.002, 1.62), (0.002, 1.98)])]
    front = bs.iou(masks(plano)[1], masks(_syn_person(crest=fan))[1])
    side = bs.iou(masks(plano)[1], masks(_syn_person(crest=fin))[1])
    report('  control: crested toy race, front row (B)', False, front, front < T37_CROSS_B, 'IoU<%.2f' % T37_CROSS_B)
    report('T37 B: crested toy race, side row (crest edge-on)', True, side, side < T37_CROSS_B, 'IoU<%.2f' % T37_CROSS_B)
    worst = max(front, side)
    report('T37 B: crested toy race as a pair (its worst view)', True, worst, worst < T37_CROSS_B, 'IoU<%.2f' % T37_CROSS_B)
    # C's normalisation: a copy 25% taller (crown 2.125) must come back the same shape (it fails C) while A,
    # native scale, tells it apart (size counts).
    big = Image.fromarray((plano * 255).astype(np.uint8)).transform(
        plano.shape[::-1], Image.AFFINE, (1 / 1.25, 0, ground[0] * (1 - 1 / 1.25), 0, 1 / 1.25, ground[1] * (1 - 1 / 1.25)), Image.BILINEAR)
    tall = np.asarray(big, dtype=np.float64) / 255.0
    ta, tb = masks(plano), t37_masks(tall, ground, ground[1] - 2.125 * SYN_PPT, 2.125, ppt)
    a, c = bs.iou(ta[0], tb[0]), bs.iou(ta[2], tb[2])
    report('  control: a copy 25% taller, A (size counts)', False, a, a < T37_CROSS_A, 'IoU<%.2f' % T37_CROSS_A)
    report('T37 C: the same copy normalised (the same shape)', True, c, c < T37_CROSS_C, 'IoU<%.2f' % T37_CROSS_C)
    # T38: a pale crest on a dark figure washes into a pale ground. The whole figure's T5 passes on the dark
    # body; only the window about the feature sees the crest, which is why T38's accent rows use it.
    crest = [('poly', [(-0.10, 1.62), (0.10, 1.62), (0.0, 1.98)])]
    withc = _syn_person(crest=crest)
    region = (withc >= COVER) & ~bs.dilate(plano >= COVER, 1)
    window = bs.dilate(region, BAND_PX + 1)
    ground_rgb = (0.55, 0.55, 0.55)
    for name, feat, fail in (('T38: a pale crest on a dark figure, feature window', (0.50, 0.50, 0.50), True),
                             ('  control: a dark crest, feature window', (0.20, 0.20, 0.20), False)):
        rgb = _syn_rgb(withc, (0.20, 0.20, 0.20), ground_rgb)
        rgb[region] = feat
        r = edge_contrast_in(rgb, withc, window)
        v = r[0] if r else None
        report(name, fail, v, v is not None and v >= CONTRAST_MIN, '>=%.2f' % CONTRAST_MIN)
    # The opening itself: a 1-px spike on a figure is gone after it, a 2-px one stays.
    spike = np.zeros((20, 20), dtype=bool)
    spike[5:15, 5:15] = True
    spike[0:5, 9] = True
    thick = spike.copy()
    thick[0:5, 9:11] = True
    good = not open2x2(spike)[0:5].any() and open2x2(thick)[0:5].all(axis=0)[9:11].all()
    lines.append('  %-58s %s' % ('opening: a 1-px spike removed, a 2-px spike kept', 'ok' if good else 'BROKEN'))
    return good


# ---------------------------------------------------------------------------------------------------
# Sheets
# ---------------------------------------------------------------------------------------------------
def _crop_box(cover, margin_frac=0.18, min_side=48):
    """A square box about the covered pixels with a margin, or None for an empty mask."""
    ys, xs = np.nonzero(cover >= COVER)
    if len(ys) == 0:
        return None
    y0, y1, x0, x1 = ys.min(), ys.max(), xs.min(), xs.max()
    side = max(y1 - y0 + 1, x1 - x0 + 1, min_side)
    side = int(side * (1 + 2 * margin_frac))
    cy, cx = (y0 + y1) / 2.0, (x0 + x1) / 2.0
    return (int(cx - side / 2), int(cy - side / 2), int(cx - side / 2) + side, int(cy - side / 2) + side)


def _tile(path, label, box=None, size=SHEET_TILE):
    """A labelled square tile of a capture, cropped to `box` when given. Upscaled crops say so in the label
    (x<k>), so a 90-px game14 figure is never mistaken for a near view."""
    tile = Image.new('RGB', (size, size + 14), (24, 24, 28))
    d = ImageDraw.Draw(tile)
    if path and os.path.exists(path):
        im = Image.open(path).convert('RGB')
        if box is not None:
            im = im.crop(box)
        k = size / float(max(im.width, im.height))
        im = im.resize((max(1, int(round(im.width * k))), max(1, int(round(im.height * k)))), Image.LANCZOS)
        tile.paste(im, ((size - im.width) // 2, 14 + (size - im.height) // 2))
        if box is not None and k > 1.05:
            label = '%s x%.1f' % (label, k)
    else:
        # Loud on purpose: a missing capture must not read as an empty frame.
        d.rectangle([0, 14, size - 1, size + 13], fill=(90, 0, 90))
        d.text((6, size // 2), 'MISSING', fill=(255, 255, 255), font=bs.FONT)
    d.text((3, 1), label[:34], fill=(230, 230, 230), font=bs.FONT)
    return tile


def _overlay(covers, colours, box, label, size=SHEET_TILE):
    """Outlines of several masks of ONE view (one camera, so already registered) drawn over each other in
    their colours: the read the sheet asks for (three heights or three bulks; three head shapes)."""
    h, w = covers[0].shape
    img = np.zeros((h, w, 3))
    for c, col in zip(covers, colours):
        b = c >= COVER
        edge = b & ~bs.erode(b, 1)
        img[b] = img[b] * 0.6 + np.array(col) * 0.25
        img[edge] = col
    im = Image.fromarray(np.clip(img * 255, 0, 255).astype(np.uint8))
    tile = Image.new('RGB', (size, size + 14), (24, 24, 28))
    if box is not None:
        im = im.crop(box)
    k = size / float(max(im.width, im.height))
    im = im.resize((max(1, int(round(im.width * k))), max(1, int(round(im.height * k)))), Image.NEAREST)
    tile.paste(im, ((size - im.width) // 2, 14 + (size - im.height) // 2))
    ImageDraw.Draw(tile).text((3, 1), label[:34], fill=(230, 230, 230), font=bs.FONT)
    return tile


def _art_tile(path, height):
    """The owner's art (scratchpad/w15/ref) as a labelled tile of the given height, or None when no path was
    given or the file is gone (a missing reference is reported by the caller, never drawn as an empty frame)."""
    if not path or not os.path.exists(path):
        return None
    im = Image.open(path).convert('RGB')
    im = im.resize((int(im.width * float(height) / im.height), height), Image.LANCZOS)
    t = Image.new('RGB', (im.width, height + 14), (24, 24, 28))
    t.paste(im, (0, 14))
    ImageDraw.Draw(t).text((3, 1), 'owner: ' + os.path.basename(path), fill=(230, 230, 230), font=bs.FONT)
    return t


def _union_box(covers, margin_frac=0.12):
    u = np.zeros_like(covers[0], dtype=bool)
    for c in covers:
        u |= c >= COVER
    return _crop_box(u.astype(float), margin_frac)


def _head_box(cover, proj, margin=0.35):
    """A square box about the HEAD band (neck to apex), for the head-shape strips."""
    band = region_band(cover >= COVER, proj, 'HEAD')
    if band is None:
        return _crop_box(cover)
    top, bottom, _ = band
    side = max(16, int((bottom - top) * (1 + 2 * margin)))
    cy, cx = (top + bottom) / 2.0, float(proj['ground'][0])
    return (int(cx - side / 2), int(cy - side / 2), int(cx - side / 2) + side, int(cy - side / 2) + side)


BUILD_COL = {'slim': (0.35, 0.75, 1.0), 'standard': (1.0, 1.0, 1.0), 'broad': (1.0, 0.55, 0.25)}
HEAD_COL = {'round': (1.0, 1.0, 1.0), 'long': (0.35, 0.75, 1.0), 'square': (1.0, 0.55, 0.25)}


# ---------------------------------------------------------------------------------------------------
# The bases set (W1d, spec 12): 3 builds x 3 heads x 5 skin tones, the painted underlayer only
# ---------------------------------------------------------------------------------------------------
BUILDS = ('slim', 'standard', 'broad')        # the kit's canonical orders (spec 3.1.2)
HEADS = ('round', 'long', 'square')
TURN_YAWS = bs.TURN_YAWS


def run_bases(shot, raw, md, problems):
    figs = {k: v for k, v in raw.get('figures', {}).items() if v.get('set') == 'bases'}
    if not figs:
        return
    base_dir = os.path.join(shot, 'bases')
    P = lambda fid, name: os.path.join(base_dir, fid, name + '.png')
    tones = sorted({int(f['tone']) for f in figs.values()})
    # The reference tone for the build and head strips is the player's (spec 3.1.2 player.skin = 1) when the
    # run holds it; the comparison is between shapes, so any one tone serves, but always the same one.
    ref_tone = 1 if 1 in tones else tones[0]
    fid = lambda b, h, t: '%s.%s.t%d' % (b, h, t)
    missing = [k for k, f in figs.items() for s in f.get('shots', []) if not os.path.exists(P(k, s))]
    for k, f in figs.items():
        for e in f.get('errors', []):
            problems.append('bases %s: %s' % (k, e))
    if missing:
        problems.append('bases: %d listed captures are missing (first: %s)' % (len(missing), missing[0]))
    expected = [fid(b, h, t) for b in BUILDS for h in HEADS for t in tones]
    absent = [e for e in expected if e not in figs]
    if absent:
        problems.append('bases: figures absent from the run: %s' % ', '.join(absent))

    cov = {}
    def cover(k, view):
        key = (k, view)
        if key not in cov:
            p = P(k, 'mask_' + view)
            cov[key] = bs.load_mask(p) if os.path.exists(p) else None
        return cov[key]

    md += ['## bases (W1d): the bare base bodies, the painted underlayer only', '',
           'Spec 12: 3 builds x 3 heads x %d skin tones; turn, game8, eye8 and masks (and game14, high14, eye14 for T5 '
           'and the read ladder). Drawn from the bare base recipes (BodyMesher + BodyAssets + BodySolid), posed by the '
           'solver with the people rest layer; keys substituted in the palette per figure.' % len(tones), '',
           '| figure | base | recipe hash | LOD0 verts | apex (tiles) | errors |', '|---|---|---|---|---|---|']
    for k in expected:
        f = figs.get(k)
        if f is None:
            md.append('| %s | - | - | - | - | ABSENT |' % k)
            continue
        md.append('| %s | %s | %s | %s | %s | %s |' % (k, f.get('baseId'), f.get('recipeHash'), f.get('verts'),
                                                     bs.fmt(f.get('apex')), len(f.get('errors', [])) or '-'))
    md.append('')

    # ---- builds: three heights, never three torso bulks (spec 12, D23)
    md += ['### Builds: heights against widths (eye8, front, head round, tone %d)' % ref_tone, '',
           'Widths are image-row runs at the joint rows, normalised by the figure\'s own drawn height. A build that '
           'reads as a height keeps every normalised width close; one that reads as a bulk does not. A run is the '
           'covered pixels through the figure\'s axis: at the waist (spine.1) and the hips (leg.0) that is the torso '
           'alone, because the lowered arms hang clear of it there; at the chest (spine.2) the upper arms touch the '
           'torso, so that run is the shoulders\' whole span, arms included (the build\'s armZ moves it, D23).', '',
           '| build | apex (tiles) | height (px) | chest+arms | waist | hips | chest+arms / height | waist / height | '
           'hips / height |', '|---|---|---|---|---|---|---|---|---|']
    build_rows = {}
    for b in BUILDS:
        k = fid(b, 'round', ref_tone)
        f, c = figs.get(k), cover(k, 'eye8')
        if f is None or c is None:
            md.append('| %s | n/a |||||||' % b)
            continue
        m = c >= COVER
        pr = f['proj']['eye8']
        top, bottom = _covered_rows(m)
        hpx = bottom - top + 1
        ax = float(pr['ground'][0])
        chest = _rows(pr, 'spine.2')[0]
        waist = _rows(pr, 'spine.1')[0]
        hip = max(_rows(pr, 'leg.R.0', 'leg.L.0'))
        tc, sc = run_widths(m, chest, ax)
        tw, _ = run_widths(m, waist, ax)
        th, _ = run_widths(m, hip, ax)
        build_rows[b] = (hpx, tc / hpx, tw / hpx, th / hpx)
        md.append('| %s | %s | %d | %d | %d | %d | %.3f | %.3f | %.3f |' % (b, bs.fmt(f['apex']), hpx, tc, tw, th,
                                                                            tc / hpx, tw / hpx, th / hpx))
    if len(build_rows) == 3:
        spread = lambda xs: (max(xs) - min(xs)) / (sum(xs) / len(xs))
        col = lambda i: [v[i] for v in build_rows.values()]
        md += ['', 'Spreads (max - min over the mean): drawn height %.1f%%; normalised chest+arms %.1f%%, waist %.1f%%, '
               'hips %.1f%%. The builds read as heights when the height spread is the largest and the waist (the torso '
               'alone) stays flat; agent review on `bases_builds.png` is the judgement (wave 1 gate).'
               % (100 * spread(col(0)), 100 * spread(col(1)), 100 * spread(col(2)), 100 * spread(col(3)))]
    md.append('')

    # ---- heads: three shapes tell apart at eye8 (spec 12)
    md += ['### Heads: HEAD-region IoU (T2\'s crop, neck to apex; standard build, tone %d)' % ref_tone, '',
           'Printed for the review, not gated: head shape is a read at eye level (spec 2.1), and T2 gates helmet '
           'families, not bare heads. For scale, two helmet families must sit below %.2f.' % IOU_DIFFERENT, '',
           '| pair | eye8 front | turn_045 | turn_090 (side) |', '|---|---|---|---|']
    for i, h1 in enumerate(HEADS):
        for h2 in HEADS[i + 1:]:
            k1, k2 = fid('standard', h1, ref_tone), fid('standard', h2, ref_tone)
            vals = []
            for v in ('eye8', 'turn_045', 'turn_090'):
                c1, c2 = cover(k1, v), cover(k2, v)
                if c1 is None or c2 is None or k1 not in figs or k2 not in figs:
                    vals.append('n/a')
                    continue
                vals.append(bs.fmt(region_iou(c1 >= COVER, figs[k1]['proj'][v], c2 >= COVER, figs[k2]['proj'][v], 'HEAD')))
            md.append('| %s vs %s | %s |' % (h1, h2, ' | '.join(vals)))
    md += ['', '| head | HEAD band at eye8 (px, neck to apex) | head width at eye8 (px, widest row above head.0) | '
           'side depth at turn_090 (px) |', '|---|---|---|---|']
    for h in HEADS:
        k = fid('standard', h, ref_tone)
        if k not in figs or cover(k, 'eye8') is None:
            md.append('| %s | n/a | n/a | n/a |' % h)
            continue
        out = []
        for v in ('eye8', 'turn_090'):
            m = cover(k, v) >= COVER
            pr = figs[k]['proj'][v]
            top, _ = _covered_rows(m)
            hj = _rows(pr, 'head.0')[0]
            neck = _rows(pr, 'neck.0')[0]
            ax = float(pr['ground'][0])
            widest = max((run_widths(m, r, ax)[0] or 0) for r in range(top, int(hj) + 1))
            out.append((neck - top, widest))
        md.append('| %s | %.0f | %d | %d |' % (h, out[0][0], out[0][1], out[1][1]))
    md.append('')

    # ---- T5: every skin tone on the underlayer-only figure (spec 11.1; a failing tone is O7's flag)
    md += ['### T5 edge contrast (noon; >= %.2f in every one of %s)' % (CONTRAST_MIN, ', '.join(CONTRAST_VIEWS)), '',
           'The underlayer-only figure in every skin tone. Spec 14\'s wave-1 gate: every tone printed; a light tone '
           'that fails is a FLAG for owner decision O7, never a gate edit.', '',
           '| figure | skin | ' + ' | '.join(CONTRAST_VIEWS) + ' | verdict |', '|---|---|' + '---|' * len(CONTRAST_VIEWS) + '---|']
    per_tone = {t: [] for t in tones}
    for k in expected:
        f = figs.get(k)
        if f is None:
            continue
        cells, worst = [], None
        for v in CONTRAST_VIEWS:
            p, c = P(k, v), cover(k, v)
            if c is None or not os.path.exists(p):
                cells.append('missing')
                worst = -1.0
                continue
            r = edge_contrast(bs.load_rgb(p), c)
            if r is None:
                cells.append('empty')
                worst = -1.0
                continue
            cells.append('%.2f (%.2f/%.2f)' % r)
            worst = r[0] if worst is None else min(worst, r[0])
        ok = worst is not None and worst >= CONTRAST_MIN
        per_tone[int(f['tone'])].append(worst if worst is not None else -1.0)
        md.append('| %s | %s | %s | %s |' % (k, f.get('skinHex'), ' | '.join(cells), 'PASS' if ok else 'FLAG (O7)'))
    md += ['', '| tone | skin | lowest ratio over its 9 figures and 3 views | verdict |', '|---|---|---|---|']
    for t in tones:
        hexes = sorted({f.get('skinHex') for f in figs.values() if int(f['tone']) == t})
        lo = min(per_tone[t]) if per_tone[t] else None
        md.append('| t%d | %s | %s | %s |' % (t, ', '.join(hexes), bs.fmt(lo, 2),
                                            'PASS' if lo is not None and lo >= CONTRAST_MIN else 'FLAG (O7)'))
    md.append('')

    # ---- the sheets
    written = []
    # 1. One sheet per base body (9): the turntable, the distance views, the masks and the five tones.
    for b in BUILDS:
        for h in HEADS:
            k = fid(b, h, ref_tone)
            if k not in figs:
                continue
            ref = cover(k, 'turn_000')
            box_turn = _crop_box(ref) if ref is not None else None
            rows = [bs._row([_tile(P(k, 'turn_%03d' % y), 'turn %d' % y, box_turn, 150) for y in TURN_YAWS])]
            views = []
            for v in ('game8', 'game14', 'high14', 'eye8', 'eye14'):
                c = cover(k, v)
                views.append(_tile(P(k, v), v, _crop_box(c) if c is not None else None, 180))
            rows.append(bs._row(views))
            rows.append(bs._row([_tile(P(k, 'mask_' + v), 'mask ' + v, _crop_box(cover(k, v)) if cover(k, v) is not None else None, 150)
                                 for v in ('turn_000', 'turn_090', 'game8', 'game14', 'high14', 'eye8', 'eye14')]))
            rows.append(bs._row([_tile(P(fid(b, h, t), 'turn_045'), 't%d %s' % (t, figs.get(fid(b, h, t), {}).get('skinHex', '?')),
                                       box_turn, 150) for t in tones]))
            f = figs[k]
            header = ('bases %s.%s   %s   recipe %s   LOD0 %s verts   apex %s tiles   (crops are of 1080-px frames; '
                      'x<k> = upscaled)' % (b, h, f.get('baseId'), f.get('recipeHash'), f.get('verts'), bs.fmt(f.get('apex'))))
            name = 'bases_%s.%s.png' % (b, h)
            bs._stack(rows, header).save(os.path.join(shot, name))
            written.append(name)

    # 2. The builds side by side, and their outlines overlaid at one camera.
    rows = []
    for b in BUILDS:
        k = fid(b, 'round', ref_tone)
        rows.append(bs._row([_tile(P(k, v), '%s %s' % (b, v),
                                   _union_box([cover(fid(x, 'round', ref_tone), v) for x in BUILDS
                                               if cover(fid(x, 'round', ref_tone), v) is not None]), 190)
                             for v in ('turn_000', 'turn_045', 'turn_090', 'game8', 'eye8')]))
    # Outlines only at the fixed-distance cameras: the turntable stands 2.6 x the figure's own height away, so
    # it draws every build at one size and would hide exactly the difference this strip is for.
    over = []
    for v in ('eye8', 'game8', 'eye14', 'game14'):
        cs = [cover(fid(b, 'round', ref_tone), v) for b in BUILDS]
        if all(c is not None for c in cs):
            over.append(_overlay(cs, [BUILD_COL[b] for b in BUILDS], _union_box(cs), 'outlines %s' % v, 190))
    if over:
        rows.append(bs._row(over))
    # Revision 3 (S6): the bases are the heroic G (S7a), judged "beside the owner's lineup" (spec 12's bases row:
    # heroic but natural, about 7.5 heads, broad shoulders, thick limbs, big hands and feet), so the art leads the sheet.
    ref_row = _art_tile(LINEUP_REF, 380)
    if ref_row is not None:
        k = fid('standard', 'round', ref_tone)
        rows.insert(0, bs._row([ref_row, _tile(P(k, 'turn_000'), 'G standard turn 0', _crop_box(cover(k, 'turn_000'), 0.04), 380),
                                _tile(P(k, 'turn_090'), 'G standard side', _crop_box(cover(k, 'turn_090'), 0.04), 380)]))
    else:
        problems.append('bases: the owner\'s Line up v3.png was not given (--lineup, or not found), so the heroic body is not shown beside it')
    bs._stack(rows, 'bases: the three builds (head round, tone t%d). Outlines: slim blue, standard white, broad orange. '
                    'Spec 12: three heights, never three torso bulks.\nEach column is one camera and one crop box, so '
                    'sizes compare down a column; the turn cameras stand 2.6 x each figure\'s own height away, so they '
                    'draw every build at one size by design.' % ref_tone).save(os.path.join(shot, 'bases_builds.png'))
    written.append('bases_builds.png')

    # 3. The heads: head crops from every side, and outlines overlaid.
    rows = []
    for h in HEADS:
        k = fid('standard', h, ref_tone)
        if k not in figs:
            continue
        tiles = []
        for v in ('turn_000', 'turn_045', 'turn_090', 'turn_180', 'eye8', 'game8'):
            c = cover(k, v)
            tiles.append(_tile(P(k, v), '%s %s' % (h, v), _head_box(c, figs[k]['proj'][v]) if c is not None else None, 170))
        rows.append(bs._row(tiles))
    over = []
    for v in ('turn_000', 'turn_090', 'eye8'):
        ks = [fid('standard', h, ref_tone) for h in HEADS]
        cs = [cover(x, v) for x in ks]
        if all(c is not None for c in cs) and all(x in figs for x in ks):
            over.append(_overlay(cs, [HEAD_COL[h] for h in HEADS], _head_box(cs[0], figs[ks[0]]['proj'][v]), 'outlines %s' % v, 170))
    if over:
        rows.append(bs._row(over))
    bs._stack(rows, 'bases: the three heads (standard build, tone t%d). Outlines: round white, long blue, square orange. '
                    'Spec 12: three head shapes tell apart at eye8.' % ref_tone).save(os.path.join(shot, 'bases_heads.png'))
    written.append('bases_heads.png')

    # 4. The tones at T5's views, with their ratios.
    rows = []
    for t in tones:
        k = fid('standard', 'round', t)
        if k not in figs:
            continue
        tiles = []
        for v in CONTRAST_VIEWS + ('eye8',):
            c = cover(k, v)
            r = edge_contrast(bs.load_rgb(P(k, v)), c) if c is not None and os.path.exists(P(k, v)) else None
            # eye8 is shown for the read, not judged: T5 is defined at the three noon game views only.
            word = 'T5' if v in CONTRAST_VIEWS else 'ratio (not T5)'
            tiles.append(_tile(P(k, v), 't%d %s %s' % (t, v, ('%s %.2f' % (word, r[0])) if r else ''),
                               _crop_box(c) if c is not None else None, 180))
        rows.append(bs._row(tiles))
    bs._stack(rows, 'bases: the five skin tones on the underlayer-only figure (standard, round), noon. T5 >= %.2f at %s; '
                    'a miss is O7\'s flag.' % (CONTRAST_MIN, ', '.join(CONTRAST_VIEWS))).save(os.path.join(shot, 'bases_tones.png'))
    written.append('bases_tones.png')

    md += ['Sheets: ' + ', '.join('`%s`' % w for w in written), '']
    print('[people_sheet] bases: %d figures, %d sheets' % (len(figs), len(written)))


# ---------------------------------------------------------------------------------------------------
# The races set (revision 3, task S6; spec 12, T36-T41): the five peoples, bare, every build, head, tone
# and layer, through PersonBody
# ---------------------------------------------------------------------------------------------------
# T37 (spec 11.2), stated once. Masks at the 1080-px frame, opened by a 2x2 square (D89: only mass at
# least 2 px thick counts), in eight views; a pair's value is its WORST (largest) view.
T37_CROSS_A = 0.85            # (A) full figure, native scale, feet on one row and the axis on one column
T37_CROSS_B = 0.85            # (B) head and shoulders, crown-aligned, 0.35 H above the crown to 0.45 H below
T37_CROSS_C = 0.89            # (C) height-normalised: every cross-race pair below this ...
T37_WITHIN_C = 0.89           # ... and every pair inside one race at least this (a layer never makes another race)
T37_NORMAL_H = 1.70           # C scales each body's crown to Planoman's standard stature, tiles
# The frames, in tiles (RaceSilhouetteTests' numbers, so the replica and the captures cut one window):
# A and C about the ground point, 1.3 either side of the axis, 2.9 up (a Nerrus spire, 2.38, and a
# Solteria arch, 2.16, inside it) and 0.4 down (a pitched view draws the near toes below the root);
# B's canvas 1.2 either side, 1.1 above the crown and 1.3 below it, inside which each figure keeps only
# its own [0.35 H above, 0.45 H below].
T37_HALF_W, T37_UP, T37_DOWN = 1.3, 2.9, 0.4
T37_B_HALF_W, T37_B_UP, T37_B_DOWN = 1.2, 1.1, 1.3
T37_B_ABOVE, T37_B_BELOW = 0.35, 0.45
T37_SIDES = ('front', 'tq', 'side', 'back')
T37_VIEWS = tuple('%s_%s' % (c, s) for c in ('game14', 'eye14') for s in T37_SIDES)
# T37's figure count per race (spec 11.2: every combination of T36's layers on every build).
T37_COUNTS = {'planoman': 36, 'versyn': 54, 'arval': 6, 'nerrus': 9, 'solteria': 24}
# D99 / spec 3.1.11: a feature-borne name feature clears T4's bracket floor (0.012 tiles^2 of opened
# silhouette: 34 px^2 at game14, 56 at eye14) in its worst view; at LOD1 and LOD2 (28 and 56 tiles) it
# keeps at least 60% of its LOD0 opened area at that scale (D109).
NAME_FLOOR_PX = {'game14': 34, 'eye14': 56}
LOD_KEEP = 0.60
RACE_COL = {'planoman': (1.0, 1.0, 1.0), 'versyn': (1.0, 0.45, 0.2), 'arval': (1.0, 0.8, 0.3),
            'nerrus': (0.45, 0.65, 1.0), 'solteria': (0.75, 0.5, 1.0)}
RACE_ORDER = ('planoman', 'versyn', 'arval', 'nerrus', 'solteria')
T37_THIS, T37_OTHER = (0.35, 1.0, 0.45), (1.0, 0.35, 0.85)   # the T37 sheet's pair: this race, its closest neighbour


def open2x2(b):
    """Opening by a 2x2 square (StepVisibilityTests' and RaceSilhouetteTests' rule): a pixel survives when
    it lies in some fully covered 2x2 block, so a 1-px rim or spike is gone and 2-px mass stays."""
    e = np.zeros_like(b)
    e[:-1, :-1] = b[:-1, :-1] & b[1:, :-1] & b[:-1, 1:] & b[1:, 1:]
    o = e.copy()
    o[1:, :] |= e[:-1, :]
    o[:, 1:] |= e[:, :-1]
    o[1:, 1:] |= e[:-1, :-1]
    return o


def _window(b, cx, cy, left, right, up, down):
    """The pixels of `b` in rows [cy-up, cy+down) and columns [cx-left, cx+right) (integer offsets from the
    rounded anchor), padded with False outside the frame, so every figure of a view yields one shape."""
    cx, cy = int(round(cx)), int(round(cy))
    out = np.zeros((up + down, left + right), dtype=bool)
    y0, x0 = cy - up, cx - left
    sy0, sx0 = max(0, y0), max(0, x0)
    sy1, sx1 = min(b.shape[0], cy + down), min(b.shape[1], cx + right)
    if sy1 > sy0 and sx1 > sx0:
        out[sy0 - y0:sy1 - y0, sx0 - x0:sx1 - x0] = b[sy0:sy1, sx0:sx1]
    return out


def t37_masks(cover, ground, crown_px_y, crown_tiles, ppt):
    """The three masks of one figure in one view (T37): A, the opened mask in the A frame about the ground
    point at native scale; B, the opened mask in B's canvas about the CROWN (the body's stored crown,
    hit.height, never a crest or an arch), each figure keeping only its own [0.35 H above, 0.45 H below];
    C, the coverage scaled about the ground point by 1.70 / crown (bilinear), thresholded at a half and
    opened, in the A frame. `ppt` is the view's pixels per tile at the figure."""
    gx, gy = float(ground[0]), float(ground[1])
    b = open2x2(cover >= COVER)
    hw, up, dn = int(round(T37_HALF_W * ppt)), int(round(T37_UP * ppt)), int(round(T37_DOWN * ppt))
    a = _window(b, gx, gy, hw, hw, up, dn)
    bh, bu, bd = int(round(T37_B_HALF_W * ppt)), int(round(T37_B_UP * ppt)), int(round(T37_B_DOWN * ppt))
    bm = _window(b, gx, crown_px_y, bh, bh, bu, bd)
    h_px = max(1.0, gy - crown_px_y)
    keep0 = int(round(bu - T37_B_ABOVE * h_px))
    keep1 = int(round(bu + T37_B_BELOW * h_px))
    bm[:max(0, keep0), :] = False
    bm[min(bm.shape[0], max(0, keep1)):, :] = False
    k = T37_NORMAL_H / float(crown_tiles)
    src = Image.fromarray(np.ascontiguousarray(cover, dtype=np.float32), mode='F')
    box = (gx - hw / k, gy - up / k, gx + hw / k, gy + dn / k)
    scaled = np.asarray(src.transform((2 * hw, up + dn), Image.EXTENT, box, Image.BILINEAR), dtype=np.float32)
    c = open2x2(scaled >= COVER)
    return a, bm, c


def pairwise_iou(masks):
    """Every pair's IoU at once: masks (n, ...) bool -> (n, n) float. Intersections by one matrix product;
    two empty masks read 1 (they do not differ)."""
    m = masks.reshape(len(masks), -1).astype(np.float32)
    inter = m @ m.T
    area = m.sum(axis=1)
    union = area[:, None] + area[None, :] - inter
    return np.where(union > 0, inter / np.maximum(union, 1), 1.0)


def edge_contrast_in(rgb, cover, window):
    """T5's metric restricted to `window` (T38's accent rows): the 3-px edge band and ground ring of the
    whole figure, counted only inside the window drawn about the feature pieces. None when either is
    empty there."""
    b = cover >= COVER
    band = b & ~bs.erode(b, BAND_PX) & window
    ring = bs.dilate(b, BAND_PX) & ~b & window
    if band.sum() == 0 or ring.sum() == 0:
        return None
    y = bs.luma709(rgb)
    e, g = float(y[band].mean()), float(y[ring].mean())
    lo, hi = min(e, g), max(e, g)
    return (hi / lo if lo > 1e-6 else float('inf')), e, g


def _mask_tile(b, label, size, scale=1):
    """A white-on-black mask tile at a FIXED integer scale (never fit to the tile), so size reads across
    tiles: a blind sheet that scaled every figure to its tile would hide the Nerrus's height."""
    im = Image.fromarray((b * 255).astype(np.uint8)).convert('RGB')
    if scale != 1:
        im = im.resize((im.width * scale, im.height * scale), Image.NEAREST)
    tile = Image.new('RGB', (size[0], size[1] + 14), (24, 24, 28))
    tile.paste(im, ((size[0] - im.width) // 2, 14 + (size[1] - im.height) // 2))
    ImageDraw.Draw(tile).text((3, 1), label[:30], fill=(230, 230, 230), font=bs.FONT)
    return tile


def run_races(shot, raw, md, problems):
    figs = {k: v for k, v in raw.get('figures', {}).items() if v.get('set') == 'races'}
    if not figs:
        return
    rdir = os.path.join(shot, 'races')
    P = lambda fid, name: os.path.join(rdir, fid, name + '.png')
    for k, f in figs.items():
        for e in f.get('errors', []):
            problems.append('races %s: %s' % (k, e))
    missing = [(k, s) for k, f in figs.items() for s in f.get('shots', []) if not os.path.exists(P(k, s))]
    if missing:
        problems.append('races: %d listed captures are missing (first: %s/%s)' % (len(missing), missing[0][0], missing[0][1]))
    group = lambda g: {k: v for k, v in figs.items() if v.get('group') == g}
    races = [r for r in RACE_ORDER if any(f.get('race') == r for f in figs.values())]
    races += sorted({f.get('race') for f in figs.values() if f.get('race') not in RACE_ORDER and f.get('group') != 'lineup'})
    cov = {}

    def cover(k, view):
        key = (k, view)
        if key not in cov:
            p = P(k, 'mask_' + view)
            cov[key] = bs.load_mask(p) if os.path.exists(p) else None
        return cov[key]

    md += ['## races (S6): the five peoples, bare, through PersonBody', '',
           'Spec 12 revision 3. Every figure is a look composed for its race and drawn by a `PersonBody(Preview)` through '
           'PeopleLibrary, the game\'s people path; PEOPLE_RACE=`%s`. Groups: tone (every race x build x head x skin tone, '
           'default features), layer (every detail-layer option, head and state at the standard build), combo (T36\'s list '
           'on every build: T37\'s figures), accent (T38), lod (D109), wings (D94), lineup.' % raw.get('peopleRace'), '',
           '| group | figures | with errors |', '|---|---|---|']
    for g in ('tone', 'layer', 'combo', 'accent', 'lod', 'wings', 'lineup'):
        gf = group(g)
        md.append('| %s | %d | %d |' % (g, len(gf), sum(1 for f in gf.values() if f.get('errors'))))
    md.append('')
    written = []

    # ---- T37: distinctness by silhouette over every combination, eight views ----------------------------
    combos = sorted(group('combo').items(), key=lambda kv: (RACE_ORDER.index(kv[1]['race']) if kv[1]['race'] in RACE_ORDER else 9, kv[0]))
    for r in races:
        n = sum(1 for _, f in combos if f['race'] == r)
        if r in T37_COUNTS and n != T37_COUNTS[r]:
            problems.append('races T37: race %s has %d combinations, spec 11.2 types %d' % (r, n, T37_COUNTS[r]))
    ids = [k for k, f in combos if all(cover(k, v) is not None for v in T37_VIEWS) and f.get('crown')]
    for k, f in combos:
        if k not in ids:
            problems.append('races T37: %s lacks a mask or its crown; left out of T37' % k)
    t37 = {}          # metric -> (n views, n, n) IoU
    if len(ids) >= 2:
        n = len(ids)
        per = {m: np.zeros((len(T37_VIEWS), n, n), dtype=np.float32) for m in 'ABC'}
        for vi, v in enumerate(T37_VIEWS):
            ppt = float(np.median([figs[k]['proj'][v]['pxPerTile'] for k in ids]))
            ms = {'A': [], 'B': [], 'C': []}
            for k in ids:
                pr = figs[k]['proj'][v]
                a, b, c = t37_masks(cover(k, v), pr['ground'], float(pr['crown'][1]), float(figs[k]['crown']), ppt)
                ms['A'].append(a); ms['B'].append(b); ms['C'].append(c)
            for m in 'ABC':
                per[m][vi] = pairwise_iou(np.stack(ms[m]))
        worst = {m: per[m].max(axis=0) for m in 'ABC'}
        where = {m: per[m].argmax(axis=0) for m in 'ABC'}
        race_of = [figs[k]['race'] for k in ids]
        csv_path = os.path.join(shot, 'races_t37.csv')
        with open(csv_path, 'w', encoding='utf-8', newline='\n') as fh:
            fh.write('a,b,race_a,race_b,kind,' + ','.join('%s_%s' % (m, v) for v in T37_VIEWS for m in 'ABC')
                     + ',worst_A,worst_A_view,worst_B,worst_B_view,worst_C,worst_C_view\n')
            for i in range(n):
                for j in range(i + 1, n):
                    kind = 'within' if race_of[i] == race_of[j] else 'cross'
                    cells = ','.join('%.4f' % per[m][vi, i, j] for vi in range(len(T37_VIEWS)) for m in 'ABC')
                    tail = ','.join('%.4f,%s' % (worst[m][i, j], T37_VIEWS[where[m][i, j]]) for m in 'ABC')
                    fh.write('%s,%s,%s,%s,%s,%s,%s\n' % (ids[i], ids[j], race_of[i], race_of[j], kind, cells, tail))
        written.append('races_t37.csv')
        t37 = {'ids': ids, 'race': race_of, 'worst': worst, 'where': where, 'per': per}

        md += ['### T37: race distinctness by silhouette (S6 prints; W2e gates)', '',
               'Masks at the 1080-px frame, opened 2x2; eight views (game14 and eye14, each front, three-quarter, side, back); a '
               'pair\'s value is its worst (largest) view. Cross-race: A < %.2f, B < %.2f, C < %.2f; within a race: C >= %.2f. '
               'Every pair and every view is in `races_t37.csv` (%d figures, %d pairs). A miss here is a FLAG for W2e '
               '(RaceTuningSkip), never a gate edit.' % (T37_CROSS_A, T37_CROSS_B, T37_CROSS_C, T37_WITHIN_C, n, n * (n - 1) // 2), '',
               '| race pair | pairs | worst A (pair, view) | worst B | worst C | over A / B / C | verdict |',
               '|---|---|---|---|---|---|---|']
        for ai, ra in enumerate(races):
            for rb in races[ai + 1:]:
                ii = [i for i in range(n) if race_of[i] == ra]
                jj = [j for j in range(n) if race_of[j] == rb]
                if not ii or not jj:
                    continue
                cells, over = [], []
                for m, lim in (('A', T37_CROSS_A), ('B', T37_CROSS_B), ('C', T37_CROSS_C)):
                    sub = worst[m][np.ix_(ii, jj)]
                    i0, j0 = np.unravel_index(int(np.argmax(sub)), sub.shape)
                    gi, gj = ii[i0], jj[j0]
                    cells.append('%.3f (%s vs %s, %s)' % (sub[i0, j0], ids[gi][len('combo.'):], ids[gj][len('combo.'):],
                                                          T37_VIEWS[where[m][gi, gj]]))
                    over.append(int((sub >= lim).sum()))
                md.append('| %s vs %s | %d | %s | %s | %s | %d / %d / %d | %s |' % (
                    ra, rb, len(ii) * len(jj), cells[0], cells[1], cells[2], over[0], over[1], over[2],
                    'PASS' if sum(over) == 0 else 'FLAG (W2e)'))
        md += ['', '| race | figures | lowest within-race C (pair, view) | pairs under %.2f | verdict |' % T37_WITHIN_C,
               '|---|---|---|---|---|']
        for r in races:
            ii = [i for i in range(n) if race_of[i] == r]
            if len(ii) < 2:
                md.append('| %s | %d | n/a | - | - |' % (r, len(ii)))
                continue
            sub = worst['C'][np.ix_(ii, ii)].copy()
            np.fill_diagonal(sub, 2.0)
            i0, j0 = np.unravel_index(int(np.argmin(sub)), sub.shape)
            under = int(((sub < T37_WITHIN_C) & np.triu(np.ones_like(sub, dtype=bool), 1)).sum())
            md.append('| %s | %d | %.3f (%s vs %s, %s) | %d | %s |' % (
                r, len(ii), sub[i0, j0], ids[ii[i0]][len('combo.'):], ids[ii[j0]][len('combo.'):],
                T37_VIEWS[where['C'][ii[i0], ii[j0]]], under, 'PASS' if under == 0 else 'FLAG (W2e)'))
        md += ['', 'Each race\'s **minimal combination** (spec 11.2: the one most likely to drift toward a neighbour): the figure '
               'whose closest cross-race pair is the most similar, per metric.', '',
               '| race | metric | minimal combination | closest other-race figure | IoU | view |', '|---|---|---|---|---|---|']
        for r in races:
            ii = [i for i in range(n) if race_of[i] == r]
            jj = [j for j in range(n) if race_of[j] != r]
            if not ii or not jj:
                continue
            for m in 'ABC':
                sub = worst[m][np.ix_(ii, jj)]
                i0, j0 = np.unravel_index(int(np.argmax(sub)), sub.shape)
                gi, gj = ii[i0], jj[j0]
                md.append('| %s | %s | %s | %s | %.3f | %s |' % (r, m, ids[gi][len('combo.'):], ids[gj][len('combo.'):],
                                                               sub[i0, j0], T37_VIEWS[where[m][gi, gj]]))
        md.append('')

        # The sheet: per race, its minimal C combination against its closest neighbour, the three crops of the
        # worst view overlaid (this race white, the neighbour in its colour).
        rows = []
        for r in races:
            ii = [i for i in range(n) if race_of[i] == r]
            jj = [j for j in range(n) if race_of[j] != r]
            if not ii or not jj:
                continue
            tiles = []
            for m in 'ABC':
                sub = worst[m][np.ix_(ii, jj)]
                i0, j0 = np.unravel_index(int(np.argmax(sub)), sub.shape)
                gi, gj = ii[i0], jj[j0]
                v = T37_VIEWS[where[m][gi, gj]]
                ppt = float(np.median([figs[k]['proj'][v]['pxPerTile'] for k in ids]))
                mi = t37_masks(cover(ids[gi], v), figs[ids[gi]]['proj'][v]['ground'], float(figs[ids[gi]]['proj'][v]['crown'][1]),
                               float(figs[ids[gi]]['crown']), ppt)['ABC'.index(m)]
                mj = t37_masks(cover(ids[gj], v), figs[ids[gj]]['proj'][v]['ground'], float(figs[ids[gj]]['proj'][v]['crown'][1]),
                               float(figs[ids[gj]]['crown']), ppt)['ABC'.index(m)]
                tiles.append(_overlay([mi.astype(float), mj.astype(float)], [T37_THIS, T37_OTHER],
                                      None, '%s %s %.3f vs %s' % (m, v, sub[i0, j0], race_of[gj]), 210))
            rows.append(bs._row(tiles))
        if rows:
            bs._stack(rows, 'races T37, one row per race (%s): its minimal combination (green) against the\nclosest figure of '
                            'another race (magenta), worst view; A full, B head+shoulders, C normalised.\nA, B < 0.85 and C < 0.89 '
                            'across races. Ids and every value: races_t37.csv.' % ', '.join(races)).save(os.path.join(shot, 'races_t37.png'))
            written.append('races_t37.png')

    # ---- blind-naming sheet #3 (T36): shuffled, unlabelled masks at game14 and eye14, and its key --------
    # T36's figures: each race at every build bare (its default layers) and every combination of its play-distance
    # layers at the standard build; the resident preset's rows join with W2e (the races set's role rows).
    # A combination is its race's bare default look exactly when its MeshKey is the default tone figure's of the
    # same build, head and tone (every layer at its default, Planoman's hair none): the look says so, no rule here.
    default_key = {(f['race'], f['build'], f['head'], int(f['tone'])): f.get('meshKey') for f in group('tone').values()}
    blind = [k for k, f in combos if k in ids and (f.get('build') == 'standard'
             or f.get('meshKey') == default_key.get((f['race'], f['build'], f['head'], int(f['tone']))))]
    key = {}
    for cam, scale in (('game14', 2), ('eye14', 2)):
        cells = [(k, '%s_%s' % (cam, s)) for k in blind for s in T37_SIDES]
        cells.sort(key=lambda kv: hashlib.sha1(('S6-blind3|%s|%s' % kv).encode('utf-8')).hexdigest())
        ppt = float(np.median([figs[k]['proj'][v]['pxPerTile'] for k, v in cells])) if cells else 0
        hw, up, dn = int(round(T37_HALF_W * ppt)), int(round(T37_UP * ppt)), int(round(T37_DOWN * ppt))
        tiles = []
        for i, (k, v) in enumerate(cells):
            pr = figs[k]['proj'][v]
            a = _window(open2x2(cover(k, v) >= COVER), float(pr['ground'][0]), float(pr['ground'][1]), hw, hw, up, dn)
            tiles.append(_mask_tile(a, '#%d' % (i + 1), (2 * hw * scale, (up + dn) * scale), scale))
            key['%s #%d' % (cam, i + 1)] = {'figure': k, 'race': figs[k]['race'], 'view': v}
        per_page, cols = 60, 12
        for page in range(0, len(tiles), per_page):
            chunk = tiles[page:page + per_page]
            rows = [bs._row(chunk[i:i + cols]) for i in range(0, len(chunk), cols)]
            name = 'races_blind_%s_%d.png' % (cam, page // per_page + 1)
            bs._stack(rows, 'Blind-naming sheet #3 (T36), %s, page %d: name each figure\'s people by its outline alone. Masks '
                            'at one scale (x%d of the 1080-px frame), front, three-quarter, side and back shuffled together. The '
                            'key is races_blind_key.json; do not open it first.' % (cam, page // per_page + 1, scale)
                      ).save(os.path.join(shot, name))
            written.append(name)
    if key:
        with open(os.path.join(shot, 'races_blind_key.json'), 'w', encoding='utf-8', newline='\n') as fh:
            json.dump(key, fh, indent=1, sort_keys=True)
        written.append('races_blind_key.json')
        md += ['### Blind-naming sheet #3 (T36)', '', '%d figures x 4 sides at game14 and at eye14, shuffled by a fixed hash: '
               '`races_blind_game14_*.png`, `races_blind_eye14_*.png`, key `races_blind_key.json`. The agent pre-check and the '
               'resident-preset rows are W2e\'s; the owner names them at W6.' % len(blind), '']

    # ---- T38: race edge contrast (every race x skin tone; every accent tone on its feature pieces) ---------
    md += ['### T38: race edge contrast (noon; >= %.2f at %s; S6 prints, W2e gates)' % (CONTRAST_MIN, ', '.join(CONTRAST_VIEWS)), '',
           'Every race x build x head x skin tone, bare with its default features. A palest tone that fails is O19\'s FLAG '
           '(as O7), never a gate edit.', '', '| race | tone | skin | lowest over builds x heads x views (figure, view) | verdict |',
           '|---|---|---|---|---|']
    tone_figs = group('tone')
    for r in races:
        tones = sorted({int(f['tone']) for f in tone_figs.values() if f['race'] == r})
        for t in tones:
            worst_v, worst_at, hexes = None, '', set()
            for k, f in tone_figs.items():
                if f['race'] != r or int(f['tone']) != t:
                    continue
                hexes.add(f.get('skinHex'))
                for v in CONTRAST_VIEWS:
                    c = cover(k, v)
                    if c is None or not os.path.exists(P(k, v)):
                        continue
                    res = edge_contrast(bs.load_rgb(P(k, v)), c)
                    if res is not None and (worst_v is None or res[0] < worst_v):
                        worst_v, worst_at = res[0], '%s, %s' % (k[len('tone.'):], v)
            md.append('| %s | t%d | %s | %s (%s) | %s |' % (r, t, ', '.join(sorted(h for h in hexes if h)), bs.fmt(worst_v, 2), worst_at,
                                                          'PASS' if worst_v is not None and worst_v >= CONTRAST_MIN else 'FLAG (O19)'))
    md += ['', 'Accent tones on their feature pieces: T5 counted only inside a window 4 px about where the default features '
           'add to the outline (the accent figure\'s mask less the feature-free figure\'s, dilated by one pixel).', '',
           '| race | accent | hex | skin | ' + ' | '.join(CONTRAST_VIEWS) + ' | verdict |', '|---|---|---|---|' + '---|' * len(CONTRAST_VIEWS) + '---|']
    acc = group('accent')
    for r in races:
        bare = 'accent.%s.bare' % r
        for k in sorted(kk for kk, f in acc.items() if f['race'] == r and not f.get('noLayers')):
            f = acc[k]
            cells, lo = [], None
            for v in CONTRAST_VIEWS:
                c, cb = cover(k, v), cover(bare, v) if bare in acc else None
                if c is None or cb is None or not os.path.exists(P(k, v)):
                    cells.append('missing')
                    continue
                region = (c >= COVER) & ~bs.dilate(cb >= COVER, 1)
                res = edge_contrast_in(bs.load_rgb(P(k, v)), c, bs.dilate(region, BAND_PX + 1)) if region.any() else None
                cells.append('%.2f (%d px)' % (res[0], int(region.sum())) if res else 'no feature edge')
                if res:
                    lo = res[0] if lo is None else min(lo, res[0])
            md.append('| %s | a%s | %s | %s | %s | %s |' % (r, f.get('accent'), f.get('accentHex'), f.get('skinHex'), ' | '.join(cells),
                                                          'PASS' if lo is not None and lo >= CONTRAST_MIN else 'FLAG (O19)'))
    md.append('')

    # ---- D109 / T40: the name features at LOD0, LOD1 and LOD2 (14, 28, 56 tiles) -------------------------
    lods = group('lod')
    md += ['### Name features by LOD (D109; S6 prints, T40 gates at W2e)', '',
           'The game camera (FOV 72, pitch -18.3) from four sides; masks opened 2x2. Feature area = the opened mask with the '
           'piece-borne name features less the one without them; the floor (%d px^2 at game14) is read at LOD0 and 14 tiles, '
           'the worst side; at 28 and 56 tiles LOD1 and LOD2 must keep >= %d%% of LOD0\'s area at the same distance. A race '
           'whose name feature is base anatomy (the Arval teardrop, the Solteria blades) has no "without" figure: its whole '
           'silhouette\'s LOD ratio is printed instead.' % (NAME_FLOOR_PX['game14'], round(100 * LOD_KEEP)), '',
           '| race | measured | LOD0 @14 worst side (px^2) | LOD1/LOD0 @28 worst side | LOD2/LOD0 @56 worst side | verdict |',
           '|---|---|---|---|---|---|']
    lod_rows = []
    for r in races:
        w = {L: 'lod.%s.with.L%d' % (r, L) for L in range(3)}
        wo = {L: 'lod.%s.without.L%d' % (r, L) for L in range(3)}
        if not all(x in lods for x in w.values()):
            continue
        has_wo = all(x in lods for x in wo.values())

        def area(L, d, s):
            v = 'lod%d_d%d_%s' % (L, d, s)
            cw = cover(w[L], v)
            if cw is None:
                return None
            bw = open2x2(cw >= COVER)
            if not has_wo:
                return int(bw.sum())
            co = cover(wo[L], v)
            return None if co is None else int((bw & ~open2x2(co >= COVER)).sum())
        floor = [area(0, 14, s) for s in T37_SIDES]
        r1 = [(area(1, 28, s), area(0, 28, s)) for s in T37_SIDES]
        r2 = [(area(2, 56, s), area(0, 56, s)) for s in T37_SIDES]
        ratio = lambda xs: min((a / b) for a, b in xs if a is not None and b) if any(a is not None and b for a, b in xs) else None
        q1, q2 = ratio(r1), ratio(r2)
        fl = min(x for x in floor if x is not None) if any(x is not None for x in floor) else None
        ok = q1 is not None and q2 is not None and q1 >= LOD_KEEP and q2 >= LOD_KEEP and (not has_wo or (fl is not None and fl >= NAME_FLOOR_PX['game14']))
        md.append('| %s | %s | %s | %s | %s | %s |' % (r, 'name features (with - without)' if has_wo else 'whole silhouette',
                                                     fl, bs.fmt(q1, 2), bs.fmt(q2, 2), 'PASS' if ok else 'FLAG (W2e)'))
        lod_rows.append(r)
    md.append('')
    rows = []
    for r in lod_rows:
        tiles = []
        for L, d in ((0, 14), (0, 28), (1, 28), (0, 56), (2, 56)):
            for s in ('front', 'side'):
                k = 'lod.%s.with.L%d' % (r, L)
                v = 'lod%d_d%d_%s' % (L, d, s)
                c = cover(k, v)
                tiles.append(_tile(P(k, v), '%s L%d @%d %s' % (r, L, d, s), _crop_box(c) if c is not None else None, 130))
        rows.append(bs._row(tiles))
    if rows:
        bs._stack(rows, 'races: each race\'s default figure at LOD0 @14, LOD0 @28, LOD1 @28, LOD0 @56 and LOD2 @56 tiles, front '
                        'and side (D109: name features survive every LOD). Crops upscaled (x<k>) from the 1080-px frame.'
                  ).save(os.path.join(shot, 'races_lod.png'))
        written.append('races_lod.png')

    # ---- D94 / T41: the Solteria wings at rest and unfurled ----------------------------------------------
    wings = group('wings')
    if wings:
        md += ['### The Solteria wings (D94; T41 gates in S2 and W2e)', '',
               'Measured on the eye14 masks: the half-width (largest distance of the opened mask from the axis, front) and the '
               'top (front), in tiles. Spec 9.4: at rest the apex 2.16 and the half-width 0.44 at the standard build; unfurled '
               'a half-span of about 0.75-0.95.', '', '| figure | spread | half-width front (tiles) | top front (tiles) | '
               'depth side (tiles) |', '|---|---|---|---|---|']
        for k in sorted(wings):
            f = wings[k]
            out = []
            for v, what in (('eye14_front', 'w'), ('eye14_front', 'top'), ('eye14_side', 'w')):
                c = cover(k, v)
                pr = f.get('proj', {}).get(v)
                if c is None or not pr:
                    out.append('n/a')
                    continue
                b = open2x2(c >= COVER)
                ys, xs = np.nonzero(b)
                ppt = float(pr['pxPerTile'])
                gx, gy = float(pr['ground'][0]), float(pr['ground'][1])
                out.append('%.3f' % ((gy - ys.min()) / ppt if what == 'top' else np.abs(xs - gx).max() / ppt) if len(xs) else 'empty')
            md.append('| %s | %s | %s | %s | %s |' % (k, f.get('spread'), out[0], out[1], out[2]))
        md.append('')
        rows = [bs._row([_tile(P(k, v), '%s %s' % (k[len('wings.solteria.'):], v), _crop_box(cover(k, v)) if cover(k, v) is not None else None, 190)
                         for v in ('turn_000', 'turn_090', 'game14_front', 'game14_side', 'eye14_front', 'eye14_side')])
                for k in sorted(wings)]
        bs._stack(rows, 'races: the Solteria at WingSpread01 0 (rest: the tall arch) and 1 (unfurled), front and side (D94, T41).'
                  ).save(os.path.join(shot, 'races_wings.png'))
        written.append('races_wings.png')

    # ---- per race: the turntable, the distance views, the masks, the builds x heads and the tones ---------
    for r in races:
        rt = {k: f for k, f in tone_figs.items() if f['race'] == r}
        if not rt:
            continue
        builds = list(dict.fromkeys(f['build'] for f in rt.values()))
        heads = list(dict.fromkeys(f['head'] for f in rt.values()))
        tones = sorted({int(f['tone']) for f in rt.values()})
        b0 = 'standard' if 'standard' in builds else builds[0]
        ref = sorted(rt.values(), key=lambda f: abs(int(f['tone']) - 1))[0]['tone']
        fid = lambda b, h, t: 'tone.%s.%s.%s.t%d' % (r, b, h, t)
        k = fid(b0, heads[0], ref)
        ref_c = cover(k, 'turn_000')
        box_turn = _crop_box(ref_c) if ref_c is not None else None
        rows = [bs._row([_tile(P(k, 'turn_%03d' % y), 'turn %d' % y, box_turn, 150) for y in TURN_YAWS])]
        rows.append(bs._row([_tile(P(k, v), v, _crop_box(cover(k, v)) if cover(k, v) is not None else None, 170)
                             for v in ('game8', 'game14', 'high14', 'eye8', 'eye14')]))
        rows.append(bs._row([_tile(P(k, 'mask_' + v), 'mask ' + v, _crop_box(cover(k, v)) if cover(k, v) is not None else None, 150)
                             for v in ('turn_000', 'turn_090', 'game8', 'game14', 'high14', 'eye8', 'eye14')]))
        cells = [(b, h) for b in builds for h in heads]
        union = _union_box([cover(fid(b, h, ref), 'eye8') for b, h in cells if cover(fid(b, h, ref), 'eye8') is not None])
        rows.append(bs._row([_tile(P(fid(b, h, ref), 'eye8'), '%s %s eye8' % (b, h), union, 150) for b, h in cells]
                            + [_tile(P(fid(b, h, ref), 'turn_090'), '%s %s side' % (b, h), box_turn, 150) for b, h in cells]))
        rows.append(bs._row([_tile(P(fid(b0, heads[0], t), 'turn_045'), 't%d %s' % (t, rt.get(fid(b0, heads[0], t), {}).get('skinHex', '?')),
                                   box_turn, 150) for t in tones]))
        # The detail layers are mostly head and shoulder reads (crests, crowns, ears, fins, the ridge): each option is
        # shown whole at 3/4 and zoomed on its head band (neck to apex, T2's HEAD crop) at 3/4 and from the side.
        lay = sorted(kk for kk, f in group('layer').items() if f['race'] == r)
        lf = group('layer')
        def head(kk, v):
            c = cover(kk, v)
            return _head_box(c, lf[kk]['proj'][v], 0.8) if c is not None and v in lf[kk].get('proj', {}) else None
        for i in range(0, len(lay), 4):
            tiles = []
            for kk in lay[i:i + 4]:
                lab = kk[len('layer.%s.' % r):]
                tiles += [_tile(P(kk, 'turn_045'), lab, box_turn, 140), _tile(P(kk, 'turn_045'), lab + ' head', head(kk, 'turn_045'), 140),
                          _tile(P(kk, 'turn_090'), lab + ' head side', head(kk, 'turn_090'), 140)]
            rows.append(bs._row(tiles))
        f = rt[k]
        header = ('races %s: %s, standard build where it has one, tone t%s; rows: turntable; game8 game14 high14 eye8 eye14; masks; '
                  'builds x heads at eye8 (one box) and from the side; the skin tones; every detail-layer option (3/4 and side).\n'
                  'look %s, LOD verts %s, apex %s (wingless), stored crown %s tiles. Crops of 1080-px frames, x<k> = upscaled.'
                  % (r, k, ref, f.get('meshKey'), f.get('verts'), bs.fmt(f.get('apex')), bs.fmt(f.get('crown'))))
        name = 'races_%s.png' % r
        bs._stack(rows, header).save(os.path.join(shot, name))
        written.append(name)

    # ---- the lineup, beside the owner's Line up v3.png ----------------------------------------------------
    lin = group('lineup')
    if 'lineup' in lin:
        k = 'lineup'
        rows = []
        rows.append(bs._row([_tile(P(k, v), v, _crop_box(cover(k, v), 0.06) if cover(k, v) is not None else None, 420)
                             for v in ('eye14_front', 'game14_front', 'game14')]
                            + [_tile(P('lineup.side', v), 'side ' + v, _crop_box(cover('lineup.side', v), 0.06), 420)
                               for v in ('eye14_side', 'game14_side') if 'lineup.side' in lin and cover('lineup.side', v) is not None]))
        rows.append(bs._row([_tile(P(k, 'turn_%03d' % y), 'turn %d' % y, None, 210) for y in TURN_YAWS]))
        t = _art_tile(LINEUP_REF, 420)
        if t is not None:
            side = [_tile(P('lineup.side', 'eye14_side'), 'lab eye14 side', _crop_box(cover('lineup.side', 'eye14_side'), 0.06), 420)] \
                if 'lineup.side' in lin and cover('lineup.side', 'eye14_side') is not None else []
            rows.insert(0, bs._row([t, _tile(P(k, 'eye14_front'), 'lab eye14 front', _crop_box(cover(k, 'eye14_front'), 0.06), 420)] + side))
        else:
            problems.append('races lineup: the owner\'s Line up v3.png was not given (--lineup, or not found), so the lineup sheet stands alone')
        order = ', '.join(m.get('race') for m in lin[k].get('members', []))
        bs._stack(rows, 'races: the lineup (%s, left to right as in the owner\'s art), standard build, default features, the '
                        'player\'s skin index.\neye14 and game14 from the front, the same row in profile (each figure facing right), '
                        'and the turntable about the group.' % order
                  ).save(os.path.join(shot, 'races_lineup.png'))
        written.append('races_lineup.png')

    md += ['Sheets: ' + ', '.join('`%s`' % w for w in written), '']
    print('[people_sheet] races: %d figures, %d files' % (len(figs), len(written)))


# ---------------------------------------------------------------------------------------------------
# The families and materials sets (task W2c; spec 12, T1 sheet #1, T2, T3, T4 both halves, T5, T11, T13,
# T33's lit row)
# ---------------------------------------------------------------------------------------------------
# T4's distance half (spec 11.1, D89), stated once. Masks at the 1080-px frame, each opened by a 2x2 square;
# the window is the union of the two looks' REGION masks dilated by 2 px (a 5x5 square, StepVisibilityTests'
# window); (a) the bracket is the opened step-2 and step-3 masks' differing pixels inside it, in tiles^2 at
# the figure's pixel scale; (b) the signature is step 1 against step 4, the IoU of the two opened masks inside
# their OUTLINE BAND (the pixels within 3 px of either mask's contour, T5's band width), inside the window.
# Rows (a) and (b) must hold at game14 AND at eye14, each the better of front and three-quarter.
BRACKET_TILES2 = 0.012
SIGNATURE_IOU = 0.85
OUTLINE_BAND_PX = 3
WINDOW_PX = 2
DIST_VIEWS = {'game14': ('game14_front', 'game14_tq'), 'eye14': ('eye14', 'eye14_tq')}
# T2's three views: a pair passes if it passes in any one (spec 11.1).
T2_VIEWS = ('eye14', 'eye14_tq', 'game14')
# T4's close half, the sheet rule (spec 11.1, D17): each step's addition changes at least 6 px of the region
# crop's interior-edge map (Sobel on display luma, threshold 0.08) at eye8 (gated), game14 reported.
EDGE_SOBEL = 0.08
EDGE_MIN_PX = 6
# T13's shoulder rows (spec 11.1, D82): every layout but none stands at least 4 px past the sleeve at game14
# and past the sleeve's side at eye14 front and three-quarter.
SHOULDER_PX = 4
# T33's lit row (spec 3.4): every two materials' plate figures at least 10 apart in CIELAB at game14.
LIT_DE_MIN = 10.0
# T3's sheet row (spec 11.1): two materials of one figure keep the outline, IoU at least 0.95.
MATERIAL_IOU_MIN = 0.95
# The lit row's material region: interior pixels (eroded 2 px) whose CIELAB moves by more than 2 across the set.
LIT_ERODE_PX = 2
LIT_SPREAD_MIN = 2.0
SLOT_REGION = {'chestplate': 'CHEST', 'helmet': 'HEAD', 'gauntlets': 'HANDS', 'leggings': 'LEGS', 'boots': 'FEET'}
# The close half's crop for a piece by its VISUAL slot (spec 3.1.3, D84): a step's addition is looked for in its family's
# crop and in the crop where the piece itself sits, so a robe's collar (NECK) or a skirt's hem trim below mid-thigh
# (WAIST) is seen where it is. A piece's slot is the one written on it, else its equipment slot's default (D84).
VISUAL_REGION = {'HEAD': ('HEAD',), 'NECK': ('HEAD',), 'TORSO': ('CHEST',), 'SHOULDERS': ('CHEST', 'SHOULDER'),
                 'UPPER_ARMS': ('CHEST',), 'BACK': ('CHEST',), 'WAIST': ('CHEST', 'LEGS'), 'FOREARMS': ('HANDS',),
                 'HANDS': ('HANDS',), 'WRIST': ('HANDS',), 'FINGER': ('HANDS',), 'LEGS': ('LEGS',), 'FEET': ('FEET',)}
SLOT_DEFAULT_VISUAL = {'chestplate': 'TORSO', 'helmet': 'HEAD', 'gauntlets': 'FOREARMS', 'leggings': 'LEGS', 'boots': 'FEET'}
# The eye8 views a step is read in (the better counts): front, three-quarter and back.
EYE8_VIEWS = ('eye8', 'eye8_tq', 'eye8_back')
SLOT_ORDER = ('chestplate', 'helmet', 'gauntlets', 'leggings', 'boots')
# The family names the owner reads (T1 sheet #1, D74): heavy is "chest plate" at T1-T2 and "full plate" at T3-T4.
T1_NAMES = {('chestplate', 'robes'): 'robes', ('chestplate', 'light'): 'tunic', ('chestplate', 'padded'): 'padded',
            ('chestplate', 'mail'): 'mail', ('helmet', 'robes'): 'hood', ('helmet', 'light'): 'cap',
            ('helmet', 'medium'): 'open helm', ('helmet', 'heavy'): 'great helm'}
# T13's shoulder layouts (spec 11.1 T2's SHOULDER row and T13): the figure that wears each, and its bare twin.
SHOULDER_LAYOUTS = (('none', ('light', 1, 0)), ('one pad', ('light', 1, 1)), ('one pad (left)', ('light', 1, 2)),
                    ('two pads', ('padded', 1, -1)), ('two pads (mail)', ('mail', 1, -1)), ('pauldrons', ('heavy', 1, 0)),
                    ('great pauldrons', ('heavy', 4, 0)), ('robes T3 mantle', ('robes', 3, 0)))


def dilate_sq(b, r):
    """Dilation by a (2r+1) x (2r+1) square (StepVisibilityTests' window rule, never body_sheet's disk)."""
    out = b.copy()
    for dy in range(-r, r + 1):
        for dx in range(-r, r + 1):
            if dy or dx:
                out |= bs._shift(b, dy, dx, False)
    return out


def contour(b):
    """A mask's contour: its covered pixels with an uncovered 4-neighbour."""
    inner = b.copy()
    inner[1:, :] &= b[:-1, :]
    inner[:-1, :] &= b[1:, :]
    inner[:, 1:] &= b[:, :-1]
    inner[:, :-1] &= b[:, 1:]
    return b & ~inner


def bracket_area(m_a, m_b, region_a, region_b, ppt):
    """(a): two full masks, each opened by the 2x2 square here (so no caller can forget it), their differing
    pixels inside the window, in tiles^2 at `ppt` px per tile."""
    o_a, o_b = open2x2(m_a), open2x2(m_b)
    window = dilate_sq(region_a | region_b, WINDOW_PX)
    px = int(((o_a ^ o_b) & window).sum())
    return px / (ppt * ppt) if ppt > 0 else None, px


def signature_iou(m_a, m_b, region_a, region_b):
    """(b): two full masks, opened here, their IoU inside their outline band, inside the window."""
    o_a, o_b = open2x2(m_a), open2x2(m_b)
    window = dilate_sq(region_a | region_b, WINDOW_PX)
    band = (dilate_sq(contour(o_a), OUTLINE_BAND_PX) | dilate_sq(contour(o_b), OUTLINE_BAND_PX)) & window
    u = ((o_a | o_b) & band).sum()
    return float(((o_a & o_b) & band).sum() / u) if u else 1.0


def edge_map(rgb, cover):
    """The interior-edge map of T4's close half: Sobel magnitude of display luma >= 0.08, inside the figure
    (its mask eroded by 1 px, so the silhouette's own outline is not an 'interior' edge)."""
    y = bs.luma709(rgb)
    gx = np.zeros_like(y)
    gy = np.zeros_like(y)
    gx[1:-1, 1:-1] = (y[:-2, 2:] + 2 * y[1:-1, 2:] + y[2:, 2:] - y[:-2, :-2] - 2 * y[1:-1, :-2] - y[2:, :-2]) / 4.0
    gy[1:-1, 1:-1] = (y[2:, :-2] + 2 * y[2:, 1:-1] + y[2:, 2:] - y[:-2, :-2] - 2 * y[:-2, 1:-1] - y[:-2, 2:]) / 4.0
    return (np.hypot(gx, gy) >= EDGE_SOBEL) & bs.erode(cover >= COVER, 1)


def band_rows(mask, proj, region):
    band = region_band(mask, proj, region)
    if band is None:
        return None
    h = mask.shape[0]
    return max(0, int(math.ceil(band[0]))), min(h - 1, int(math.floor(band[1])))


def outer_extent(mask, rows, axis_x):
    """Per row in `rows`, the farthest covered column from the axis on each side (px), as two arrays (left,
    right); -1 where the row is empty on that side."""
    r0, r1 = rows
    left, right = [], []
    for r in range(r0, r1 + 1):
        xs = np.nonzero(mask[r])[0]
        a = int(round(axis_x))
        rx, lx = xs[xs >= a], xs[xs < a]
        right.append(int(rx.max() - a) if len(rx) else -1)
        left.append(int(a - lx.min()) if len(lx) else -1)
    return np.array(left), np.array(right)


def _fam_id(slot, family, step, variant):
    return 'fam.%s.%s.s%d.v%d' % (slot, family, step, variant)


def run_families(shot, raw, md, problems):
    figs = {k: v for k, v in raw.get('figures', {}).items() if v.get('set') == 'families'}
    if not figs:
        return
    fdir = os.path.join(shot, 'families')
    P = lambda fid, name: os.path.join(fdir, fid, name + '.png')
    for k, f in figs.items():
        for e in f.get('errors', []):
            problems.append('families %s: %s' % (k, e))
    missing = [(k, s) for k, f in figs.items() for s in f.get('shots', []) if not os.path.exists(P(k, s))]
    if missing:
        problems.append('families: %d listed captures are missing (first: %s/%s)' % (len(missing), missing[0][0], missing[0][1]))

    cache = {}

    def load(fid, name, kind):
        key = (fid, name, kind)
        if key not in cache:
            p = P(fid, name)
            if not os.path.exists(p):
                cache[key] = None
            elif kind == 'rgb':
                cache[key] = bs.load_rgb(p)
            else:
                cache[key] = bs.load_mask(p) >= COVER
        return cache[key]

    mask = lambda fid, view: load(fid, 'mask_' + view, 'mask')
    rmask = lambda fid, view: load(fid, 'rmask_' + view, 'mask')
    rgb = lambda fid, view: load(fid, view, 'rgb')
    proj = lambda fid, view: figs[fid]['proj'].get(view) if fid in figs else None

    # The families the run holds, by slot, and the variant each family's rows read (variant 0 where it has one).
    fams = {}
    for k, f in figs.items():
        if f.get('group') != 'family':
            continue
        w = f['wear'][0]
        fams.setdefault(w['slot'], {}).setdefault(w['family'], {})[(w['step'], w['variant'])] = k
    def at(slot, family, step):
        steps = fams.get(slot, {}).get(family, {})
        for v in (0, -1):
            if (step, v) in steps:
                return steps[(step, v)]
        return None

    md += ['## families (W2c): every armor family at steps 1-4 on the heroic Planoman', '',
           'Spec 12: every family of every armor slot at steps 1-4 and every variant, worn over the base (standard build, '
           'bald, the player\'s underlayer tint), drawn by a PersonBody exactly as a D66 preview item is dressed. Masks at '
           'the 1080-px frame; region masks (triangles weighted most to the slot\'s joints) in the four distance views. '
           '%d figures.' % len(figs), '']

    # ---- T4's distance half (D89): the bracket, the signature
    md += ['### T4, the distance half (D89): the read ladder at play distance', '',
           'Bracket (a): step 2 against step 3, the opened masks\' differing area inside the region window, tiles^2 '
           '(floor %.3f) at game14 and eye14, each the better of front and three-quarter. Signature (b): step 1 against '
           'step 4, the outline-band IoU (ceiling %.2f), the same views. GATED: both rows at both distances.' % (BRACKET_TILES2, SIGNATURE_IOU), '',
           '| family | bracket game14 (front / tq) | bracket eye14 (front / tq) | signature game14 (front / tq) | '
           'signature eye14 (front / tq) | verdict |', '|---|---|---|---|---|---|']
    dist_rows = {}
    for slot in SLOT_ORDER:
        for family in sorted(fams.get(slot, {})):
            ids = [at(slot, family, s) for s in (1, 2, 3, 4)]
            if None in ids:
                problems.append('families: %s.%s lacks a step at variant 0' % (slot, family))
                continue
            cells, ok = [], True
            res = {}
            for dist, views in DIST_VIEWS.items():
                br, sg = [], []
                for v in views:
                    m = [mask(i, v) for i in ids]
                    r = [rmask(i, v) for i in ids]
                    pr = proj(ids[1], v)
                    if any(x is None for x in m + r) or pr is None:
                        br.append(None)
                        sg.append(None)
                        continue
                    br.append(bracket_area(m[1], m[2], r[1], r[2], float(pr['pxPerTile']))[0])
                    sg.append(signature_iou(m[0], m[3], r[0], r[3]))
                best_b = max([x for x in br if x is not None], default=None)
                best_s = min([x for x in sg if x is not None], default=None)
                res[dist] = (br, sg, best_b, best_s)
                ok &= best_b is not None and best_b >= BRACKET_TILES2 and best_s is not None and best_s < SIGNATURE_IOU
            dist_rows[(slot, family)] = (res, ok)
            fmt2 = lambda xs, n: ' / '.join(bs.fmt(x, n) for x in xs)
            md.append('| %s.%s | %s | %s | %s | %s | %s |' % (slot, family, fmt2(res['game14'][0], 4), fmt2(res['eye14'][0], 4),
                                                          fmt2(res['game14'][1], 3), fmt2(res['eye14'][1], 3), 'PASS' if ok else 'FAIL'))
            if not ok:
                problems.append('T4 distance half: %s.%s does not hold the read ladder (bracket %s / %s, signature %s / %s)' % (
                    slot, family, bs.fmt(res['game14'][2], 4), bs.fmt(res['eye14'][2], 4), bs.fmt(res['game14'][3]), bs.fmt(res['eye14'][3])))
    md.append('')

    # ---- T2: silhouette IoU on region crops (spec 11.1)
    def t2(id_a, id_b, region):
        vals = []
        for v in T2_VIEWS:
            ma, mb, pa, pb = mask(id_a, v), mask(id_b, v), proj(id_a, v), proj(id_b, v)
            vals.append(region_iou(ma, pa, mb, pb, region) if ma is not None and mb is not None and pa and pb else None)
        return vals

    def t2_row(label, id_a, id_b, region, limit, gated):
        vals = t2(id_a, id_b, region)
        best = min([x for x in vals if x is not None], default=None)
        ok = best is not None and best < limit
        md.append('| %s | %s | %s | %s | %s |' % (label, region, ' / '.join(bs.fmt(x) for x in vals), '<%.2f' % limit,
                                                 ('PASS' if ok else 'FAIL') if gated else ('ok' if ok else 'FLAG')))
        if gated and not ok:
            problems.append('T2 %s: %s IoU %s (must be < %.2f in some view)' % (region, label, bs.fmt(best), limit))
        return ok

    kit_weight = {('chestplate', 'robes'): 'robes', ('chestplate', 'light'): 'light', ('chestplate', 'padded'): 'medium',
                  ('chestplate', 'mail'): 'medium', ('chestplate', 'heavy'): 'heavy'}
    md += ['### T2: silhouette IoU on region crops', '',
           'Views eye14 / eye14 three-quarter / game14; a pair passes in any one view. Different weights or slots < %.2f; '
           'two families of one weight (padded vs mail) < %.2f; every chest family and variant vs the empty chest slot < %.2f '
           '(D88); heavy T2 vs heavy T3 < %.2f (D74). GATED: chest families, the empty-slot rows, heavy T2 vs T3, the shoulder '
           'layouts, the helmet families; the other slots\' rows are flags. Steps 3 and 4 are also T4\'s weight read (row c).'
           % (IOU_DIFFERENT, IOU_SAME_WEIGHT, IOU_SAME_WEIGHT, IOU_SAME_WEIGHT), '',
           '| pair | crop | IoU (eye14 / eye14 tq / game14) | limit | verdict |', '|---|---|---|---|---|']
    for slot in SLOT_ORDER:
        names = sorted(fams.get(slot, {}))
        gated = slot in ('chestplate', 'helmet')
        region = SLOT_REGION[slot]
        for step in (1, 2, 3, 4):
            for i, a in enumerate(names):
                for b in names[i + 1:]:
                    same = slot == 'chestplate' and kit_weight.get((slot, a)) == kit_weight.get((slot, b))
                    limit = IOU_SAME_WEIGHT if same else IOU_DIFFERENT
                    # every variant of a family against every other family of its slot (spec 11.1)
                    for (sa, va), ida in sorted(fams[slot][a].items()):
                        if sa != step:
                            continue
                        for (sb, vb), idb in sorted(fams[slot][b].items()):
                            if sb != step:
                                continue
                            t2_row('s%d %s v%d vs %s v%d' % (step, a, va, b, vb), ida, idb, region, limit, gated)
        if slot == 'chestplate' and 'fam.empty' in figs:
            for a in names:
                for (s, v), ida in sorted(fams[slot][a].items()):
                    t2_row('s%d %s v%d vs the empty chest slot' % (s, a, v), ida, 'fam.empty', region, IOU_SAME_WEIGHT, True)
            if at(slot, 'heavy', 2) and at(slot, 'heavy', 3):
                t2_row('heavy T2 (chest plate) vs heavy T3 (full plate)', at(slot, 'heavy', 2), at(slot, 'heavy', 3), region, IOU_SAME_WEIGHT, True)
    # the shoulder layouts against each other, on the SHOULDER crop
    lay = [(name, _fam_id('chestplate', f, s, v)) for name, (f, s, v) in SHOULDER_LAYOUTS]
    lay = [(n, i) for n, i in lay if i in figs]
    for i, (na, ia) in enumerate(lay):
        for nb, ib in lay[i + 1:]:
            if na.split(' (')[0] == nb.split(' (')[0]:
                continue   # a mirror (pad on the left) or the same layout on another family is the same read
            t2_row('shoulders: %s vs %s' % (na, nb), ia, ib, 'SHOULDER', IOU_DIFFERENT, True)
    md.append('')

    # ---- T13's shoulder rows: px past the sleeve
    md += ['### T13: the shoulder ladder stands past the sleeve (D82)', '',
           'Each layout against its own figure with the shoulder pieces left out (the robe\'s mantle without its mantle), in '
           'the SHOULDER band: the most any row\'s outline moves out, either side, px. GATED: at least %d px at game14 and at '
           'eye14 front and three-quarter.' % SHOULDER_PX, '',
           '| layout | game14 | eye14 front | eye14 tq | verdict |', '|---|---|---|---|---|']
    for name, (f, s, v) in SHOULDER_LAYOUTS:
        if name == 'none':
            continue
        lid, bid = _fam_id('chestplate', f, s, v), 'fam.shoulder.%s.s%d.v%d.bare' % (f, s, v)
        if lid not in figs or bid not in figs:
            continue
        vals = []
        for view in ('game14', 'eye14', 'eye14_tq'):
            ml, mb, pl = mask(lid, view), mask(bid, view), proj(lid, view)
            rows = band_rows(ml, pl, 'SHOULDER') if ml is not None and pl else None
            if rows is None or mb is None:
                vals.append(None)
                continue
            ax = float(pl['ground'][0])
            ll, lr = outer_extent(ml, rows, ax)
            bl, br = outer_extent(mb, rows, ax)
            vals.append(int(max((ll - bl).max(), (lr - br).max())))
        ok = all(x is not None and x >= SHOULDER_PX for x in vals)
        md.append('| %s | %s | %s | %s | %s |' % (name, *[('%d px' % x) if x is not None else 'n/a' for x in vals], 'PASS' if ok else 'FAIL'))
        if not ok:
            problems.append('T13 shoulders: %s stands %s px past the sleeve (game14 / eye14 / eye14 tq; must be >= %d)' % (
                name, ' / '.join(str(x) for x in vals), SHOULDER_PX))
    md.append('')

    # ---- T4's close half, the sheet rule (eye8 gated, game14 reported)
    md += ['### T4, the close half: every step\'s addition changes the region crop\'s interior edges', '',
           'Pixels of the interior-edge map (Sobel on display luma >= %.2f, inside the figure) that differ between step T '
           'and step T+1, inside the family\'s region crop and the crop of each added piece\'s own visual slot (a collar is '
           'looked for at the neck, a hem trim on the legs). GATED at eye8 (>= %d px) in the better of front, three-quarter '
           'and back (a back piece is read from behind); game14 printed (a flag below).' % (EDGE_SOBEL, EDGE_MIN_PX), '',
           '| family | s1->s2 eye8 / game14 | s2->s3 eye8 / game14 | s3->s4 eye8 / game14 | verdict |', '|---|---|---|---|---|']
    kit_pieces = {}
    kit_path = os.path.join(raw.get('contentRoot') or '', 'Definitions.JSON', 'humanoid-kit.json')
    if os.path.exists(kit_path):
        for kp in json.load(open(kit_path, encoding='utf-8')).get('pieces', []):
            if isinstance(kp, dict) and 'id' in kp:
                kit_pieces[kp['id']] = kp

    def piece_ids(fid):
        mem = figs.get(fid, {}).get('members') or [{}]
        return {x.split('#')[0] for x in mem[0].get('pieces', [])}

    def regions_for(slot, added):
        regions = {SLOT_REGION[slot]}
        for pid in added:
            kp = kit_pieces.get(pid) or kit_pieces.get(pid[:-1] + 'X') or {}
            regions.update(VISUAL_REGION.get(kp.get('slot') or SLOT_DEFAULT_VISUAL[slot], ()))
        return sorted(regions)
    close_flags = []
    for slot in SLOT_ORDER:
        region = SLOT_REGION[slot]
        for family in sorted(fams.get(slot, {})):
            for variant in sorted({v for (s, v) in fams[slot][family]}):
                cells, ok = [], True
                for step in (1, 2, 3):
                    a, b = fams[slot][family].get((step, variant)), fams[slot][family].get((step + 1, variant))
                    if a is None or b is None:
                        cells.append('-')
                        continue
                    crops = regions_for(slot, piece_ids(b) - piece_ids(a))

                    def changed(view):
                        ra, rb, ma, mb, pa = rgb(a, view), rgb(b, view), mask(a, view), mask(b, view), proj(a, view)
                        if ra is None or rb is None or ma is None or mb is None or not pa:
                            return None
                        diff = edge_map(ra, ma.astype(float)) ^ edge_map(rb, mb.astype(float))
                        keep = np.zeros(diff.shape[0], dtype=bool)
                        for region in crops:
                            rows = band_rows(ma | mb, pa, region)
                            if rows is not None:
                                keep[rows[0]:rows[1] + 1] = True
                        return int(diff[keep].sum())
                    eye8 = [x for x in (changed(v) for v in EYE8_VIEWS) if x is not None]
                    counts = [max(eye8) if eye8 else None, changed('game14')]
                    cells.append('%s / %s' % (counts[0], counts[1]))
                    ok &= counts[0] is not None and counts[0] >= EDGE_MIN_PX
                    if counts[1] is not None and counts[1] < EDGE_MIN_PX:
                        close_flags.append('%s.%s v%d s%d->s%d: %d px' % (slot, family, variant, step, step + 1, counts[1]))
                md.append('| %s.%s v%d | %s | %s |' % (slot, family, variant, ' | '.join(cells), 'PASS' if ok else 'FAIL'))
                if not ok:
                    problems.append('T4 close half: %s.%s v%d has a step that does not change its crop\'s interior edges at eye8' % (slot, family, variant))
    md += [''] + (['Flags (game14 is reported, never gated: adjacent steps read up close, D89): ' + '; '.join(close_flags), '']
                  if close_flags else [])

    # ---- T11's sheet: the chest families' outline half-widths, standard against slim and broad (D23; a flag)
    md += ['### T11 (the sheet; BuildVersusWeightTests gates the numbers): front outline half-widths over height', '',
           'eye14 front masks; half the covered span at the shoulder, chest, elbow, waist and hip rows (the figure\'s own '
           'joints), over its drawn height. A build should move these less than a change of family does.', '',
           '| figure | shoulder | chest | elbow | waist | hip |', '|---|---|---|---|---|---|']
    for family in sorted(fams.get('chestplate', {})):
        for build in ('slim', 'standard', 'broad'):
            fid = at('chestplate', family, 1) if build == 'standard' else 'fam.build.%s.%s.s1' % (build, family)
            m, pr = (mask(fid, 'eye14'), proj(fid, 'eye14')) if fid in figs else (None, None)
            if m is None or not pr:
                continue
            top, bottom = _covered_rows(m)
            h = float(bottom - top + 1)
            ws = []
            for j in (('arm.R.0', 'arm.L.0'), ('spine.2',), ('arm.R.1', 'arm.L.1'), ('spine.1',), ('leg.R.0', 'leg.L.0')):
                rows = _rows(pr, *j)
                if not rows:
                    ws.append(None)
                    continue
                _, span = run_widths(m, sum(rows) / len(rows), float(pr['ground'][0]))
                ws.append(span / 2.0 / h if span is not None else None)
            md.append('| %s %s | %s |' % (family, build, ' | '.join(bs.fmt(x, 4) for x in ws)))
    md.append('')

    # ---- sheets: each slot's families at steps 1-4 (eye8 and game14), and the distance rows as overlays
    for slot in SLOT_ORDER:
        rows_img = []
        for family in sorted(fams.get(slot, {})):
            tiles = []
            for view in ('eye8', 'game14', 'eye14'):
                for step in (1, 2, 3, 4):
                    fid = at(slot, family, step)
                    if fid is None:
                        continue
                    c = mask(fid, view)
                    box = _crop_box(c.astype(float)) if c is not None else None
                    tiles.append(_tile(P(fid, view), '%s s%d %s' % (family, step, view), box=box))
            if tiles:
                rows_img.append(bs._row(tiles))
        if rows_img:
            bs._stack(rows_img, 'families %s: steps 1-4 at eye8, game14, eye14' % slot).save(os.path.join(shot, 'families_%s.png' % slot))
        ov = []
        for family in sorted(fams.get(slot, {})):
            tiles = []
            for dist, views in DIST_VIEWS.items():
                for view in views:
                    ids = [at(slot, family, s) for s in (1, 2, 3, 4)]
                    if None in ids:
                        continue
                    m2, m3, m1, m4 = mask(ids[1], view), mask(ids[2], view), mask(ids[0], view), mask(ids[3], view)
                    if any(x is None for x in (m1, m2, m3, m4)):
                        continue
                    box = _union_box([m1, m4])
                    tiles.append(_overlay([open2x2(m2), open2x2(m3)], [(0.35, 1.0, 0.45), (1.0, 0.35, 0.85)], box,
                                          '%s %s s2|s3' % (family, view)))
                    tiles.append(_overlay([open2x2(m1), open2x2(m4)], [(0.35, 1.0, 0.45), (1.0, 0.35, 0.85)], box,
                                          '%s %s s1|s4' % (family, view)))
            if tiles:
                ov.append(bs._row(tiles))
        if ov:
            bs._stack(ov, 'families %s: the distance rows (green the lower step, magenta the higher; white both)' % slot).save(
                os.path.join(shot, 'families_%s_distance.png' % slot))

    # ---- blind-naming sheet #1 (T1): shuffled, unlabelled silhouettes; the key beside it
    entries = []
    for (slot, family), name in sorted(T1_NAMES.items()):
        for step in (1, 4):
            fid = at(slot, family, step)
            if fid:
                entries.append(('%s (step %d)' % (name, step), fid))
    for step, name in ((1, 'chest plate'), (2, 'chest plate'), (3, 'full plate'), (4, 'full plate')):
        fid = at('chestplate', 'heavy', step)
        if fid:
            entries.append(('%s (step %d)' % (name, step), fid))
    for name, (f, s, v) in SHOULDER_LAYOUTS:
        fid = _fam_id('chestplate', f, s, v)
        if fid in figs:
            entries.append(('shoulders: %s' % name, fid))
    views = ('game8', 'game14', 'eye8', 'eye14')
    items = [(label, fid, view) for label, fid in entries for view in views]
    items.sort(key=lambda t: hashlib.sha256(('t1:%s:%s' % (t[1], t[2])).encode()).hexdigest())
    tiles, key = [], {}
    for n, (label, fid, view) in enumerate(items, start=1):
        c = mask(fid, view)
        if c is None:
            continue
        box = _crop_box(c.astype(float))
        crop = c[box[1]:box[3], box[0]:box[2]] if box else c
        tiles.append(_mask_tile(crop, '#%d' % n, (150, 220)))
        key[str(n)] = {'name': label, 'figure': fid, 'view': view}
    if tiles:
        rows_img = [bs._row(tiles[i:i + 10]) for i in range(0, len(tiles), 10)]
        bs._stack(rows_img, 'blind-naming sheet #1 (T1): name each silhouette (torso family, shoulders, helmet)').save(
            os.path.join(shot, 'blind_sheet1.png'))
        with open(os.path.join(shot, 'blind_key1.json'), 'w', encoding='utf-8', newline='\n') as fh:
            json.dump(key, fh, indent=1, sort_keys=True)
        md += ['### T1: blind-naming sheet #1', '', '`blind_sheet1.png` (%d silhouettes: the chest families with chest plate and '
               'full plate apart, the shoulder layouts and the helmets, at steps 1 and 4, in game8, game14, eye8 and eye14), '
               'its key `blind_key1.json`. The agent\'s pre-check names them first; the owner names them at W6.' % len(tiles), '']


def run_materials(shot, raw, md, problems):
    figs = {k: v for k, v in raw.get('figures', {}).items() if v.get('set') == 'materials'}
    if not figs:
        return
    mdir = os.path.join(shot, 'materials')
    P = lambda fid, name: os.path.join(mdir, fid, name + '.png')
    for k, f in figs.items():
        for e in f.get('errors', []):
            problems.append('materials %s: %s' % (k, e))
    order = sorted(figs, key=lambda k: list(figs).index(k))
    md += ['## materials (W2c): one plate figure in every material', '',
           'Spec 12: the heavy family of every armor slot at step 1, every item-material surface in that material, at noon. '
           'A sword in every material is the held items\' (W3e): no held model exists yet, so this set draws the plate figure '
           'alone (a flag, not a gate).', '']
    # T3: the outline never changes
    ref = order[0]
    md += ['### T3: material never changes the outline (IoU >= %.2f at game14, GATED)' % MATERIAL_IOU_MIN, '',
           '| material | IoU vs %s |' % figs[ref].get('itemMaterial'), '|---|---|']
    m0 = bs.load_mask(P(ref, 'mask_game14')) >= COVER if os.path.exists(P(ref, 'mask_game14')) else None
    for k in order:
        p = P(k, 'mask_game14')
        v = bs.iou(m0, bs.load_mask(p) >= COVER) if m0 is not None and os.path.exists(p) else None
        md.append('| %s | %s |' % (k[4:], bs.fmt(v)))
        if v is None or v < MATERIAL_IOU_MIN:
            problems.append('T3: %s changes the plate figure\'s outline (IoU %s)' % (k, bs.fmt(v)))
    md.append('')
    # T5: edge contrast on the plate figure
    md += ['### T5: edge contrast of every material on the plate figure (>= %.2f at game8, game14, high14 at noon, GATED)' % CONTRAST_MIN,
           '', '| material | game8 | game14 | high14 | verdict |', '|---|---|---|---|---|']
    labs = {}
    for k in order:
        vals = []
        for view in CONTRAST_VIEWS:
            if not (os.path.exists(P(k, view)) and os.path.exists(P(k, 'mask_' + view))):
                vals.append(None)
                continue
            rgb = bs.load_rgb(P(k, view))
            cov = bs.load_mask(P(k, 'mask_' + view))
            r = edge_contrast(rgb, cov)
            vals.append(r[0] if r else None)
            if view == 'game14':
                labs[k] = (bs._srgb_to_lab(rgb), cov >= COVER)
        ok = all(x is not None and x >= CONTRAST_MIN for x in vals)
        md.append('| %s | %s | %s |' % (k[4:], ' | '.join(bs.fmt(x) for x in vals), 'PASS' if ok else 'FAIL'))
        if not ok:
            problems.append('T5: material %s fails edge contrast on the plate figure (%s)' % (k[4:], ' / '.join(bs.fmt(x) for x in vals)))
    md.append('')
    # T33's lit row: every two plate figures' mean CIELAB at game14
    md += ['### T33, the lit row: every two materials\' plate figures at game14 (CIELAB dE76 >= %.0f, GATED)' % LIT_DE_MIN, '',
           'The mean CIELAB, in the noon game14 colour shot, of each figure\'s MATERIAL REGION: the interior pixels (every '
           'figure\'s mask, intersected, eroded by %d px) whose colour moves with the material (CIELAB spread across the set '
           'above %.0f). The figures share one outline and one camera (T3), so the pixels register; the surfaces that never '
           'change (the padded arming sleeves, the void slit) would otherwise pull every pair toward one mean.'
           % (LIT_ERODE_PX, LIT_SPREAD_MIN), '']
    have = [k for k in order if labs.get(k) is not None]
    region_px = 0
    if have:
        common = labs[have[0]][1].copy()
        for k in have[1:]:
            common &= labs[k][1]
        inside = bs.erode(common, LIT_ERODE_PX)
        stack = np.stack([labs[k][0][inside] for k in have])
        moving = np.linalg.norm(stack - stack.mean(axis=0), axis=2).mean(axis=0) > LIT_SPREAD_MIN
        region_px = int(moving.sum())
        md.append('Material region: %d of %d interior px.' % (region_px, int(inside.sum())))
        labs = {k: (stack[i][moving].mean(axis=0) if moving.any() else None) for i, k in enumerate(have)}
    md += ['', '| pair | dE76 | verdict |', '|---|---|---|']
    worst = None
    for i, a in enumerate(order):
        for b in order[i + 1:]:
            if labs.get(a) is None or labs.get(b) is None:
                continue
            de = float(np.sqrt(((labs[a] - labs[b]) ** 2).sum()))
            worst = de if worst is None else min(worst, de)
            ok = de >= LIT_DE_MIN
            md.append('| %s vs %s | %.1f | %s |' % (a[4:], b[4:], de, 'PASS' if ok else 'FAIL'))
            if not ok:
                problems.append('T33 lit: %s and %s are %.1f apart at game14 (must be >= %.0f)' % (a[4:], b[4:], de, LIT_DE_MIN))
    md += ['', 'Closest pair: dE76 %s.' % bs.fmt(worst, 1), '']
    tiles = [_tile(P(k, 'game14'), k[4:], box=_crop_box(bs.load_mask(P(k, 'mask_game14')))) for k in order if os.path.exists(P(k, 'game14'))]
    tiles8 = [_tile(P(k, 'eye8'), k[4:], box=_crop_box(bs.load_mask(P(k, 'mask_eye8')))) for k in order if os.path.exists(P(k, 'eye8'))]
    if tiles:
        bs._stack([bs._row(tiles[i:i + 9]) for i in range(0, len(tiles), 9)] + [bs._row(tiles8[i:i + 9]) for i in range(0, len(tiles8), 9)],
                  'materials: the plate figure in every material (game14, then eye8)').save(os.path.join(shot, 'materials.png'))


GAME14_PPT = 53.1             # px per tile at game14 at the 1080-px frame (spec 12): the distance fixtures' scale


def _syn_at(shapes, ppt=GAME14_PPT, size=160):
    """Coverage of shapes (tiles about the axis and the ground) drawn at `ppt` px per tile in a `size` frame, 4x
    supersampled: the distance fixtures are drawn at game14's own scale, because the 2x2 opening they prove is a
    pixel rule, and a 1-px rim at a larger scale would be several pixels and survive it."""
    n = size * SYN_SS
    img = Image.new('L', (n, n), 0)
    d = ImageDraw.Draw(img)
    g, ax, k = (size - 8) * SYN_SS, size / 2.0 * SYN_SS, ppt * SYN_SS
    for kind, pts in shapes:
        q = [(ax + x * k, g - y * k) for x, y in pts]
        if kind == 'rect':
            (x0, y0), (x1, y1) = q
            d.rectangle([min(x0, x1), min(y0, y1), max(x0, x1), max(y0, y1)], fill=255)
        elif kind == 'ellipse':
            (x0, y0), (x1, y1) = q
            d.ellipse([min(x0, x1), min(y0, y1), max(x0, x1), max(y0, y1)], fill=255)
        else:
            d.polygon(q, fill=255)
    a = np.asarray(img, dtype=np.float64) / 255.0
    return a.reshape(size, SYN_SS, size, SYN_SS).mean(axis=(1, 3)) >= COVER


def _self_check_distance(report, lines):
    """T4's distance-half fixtures (spec 11.1), drawn at game14's scale: a band 0.016 plan units proud (its 1-px rim
    is removed by the opening) and a whisker (a rod under a pixel thick, 0.72 plan units long: area only the opening
    keeps from counting) must both fail the bracket (a), beside a flare 0.05 proud that passes; an identical pair
    must fail the signature (b), beside a hood against a great helm that passes; and a change outside both region
    masks must not count at all (the window)."""
    ppt = GAME14_PPT
    fig = [('ellipse', [(-0.135, 1.30), (0.135, 1.70)]), ('rect', [(-0.06, 1.28), (0.06, 1.42)]),
           ('poly', [(-0.20, 1.40), (0.20, 1.40), (0.16, 0.74), (-0.16, 0.74)]),
           ('poly', [(0.20, 1.40), (0.26, 1.40), (0.30, 0.70), (0.22, 0.70)]), ('poly', [(-0.20, 1.40), (-0.26, 1.40), (-0.30, 0.70), (-0.22, 0.70)]),
           ('rect', [(0.03, 0.0), (0.15, 0.76)]), ('rect', [(-0.15, 0.0), (-0.03, 0.76)])]
    body = _syn_at(fig)
    torso = _syn_at([fig[2]])
    proud = 0.016 * 1.475                                   # 0.016 plan units at the standard build, in tiles
    band = _syn_at(fig + [('rect', [(-0.165 - proud, 0.80), (0.165 + proud, 0.866)])])
    whisker = _syn_at(fig + [('rect', [(0.42, 0.40), (0.42 + 0.6 / ppt, 0.40 + 0.72 * 1.475)])])
    flare = _syn_at(fig + [('poly', [(-0.17, 0.80), (0.17, 0.80), (0.17 + 0.05 * 1.475 + 0.10, 0.60), (-0.17 - 0.05 * 1.475 - 0.10, 0.60)])])
    everything = body | band | whisker | flare
    a_band, _ = bracket_area(body, band, everything, everything, ppt)
    a_whisker, _ = bracket_area(body, whisker, everything, everything, ppt)
    a_flare, _ = bracket_area(body, flare, everything, everything, ppt)
    report('T4 (a): a band 0.016 plan proud at game14 (tiles^2)', True, a_band, a_band >= BRACKET_TILES2, '>=%.3f' % BRACKET_TILES2)
    report('T4 (a): a whisker under a pixel thick (tiles^2)', True, a_whisker, a_whisker >= BRACKET_TILES2, '>=%.3f' % BRACKET_TILES2)
    report('  control: a hem flare 0.05 plan proud', False, a_flare, a_flare >= BRACKET_TILES2, '>=%.3f' % BRACKET_TILES2)
    helm = _syn_at(fig + [('rect', [(-0.22, 1.34), (0.22, 1.95)])])
    hood = _syn_at(fig + [('ellipse', [(-0.20, 1.30), (0.20, 1.80)])])
    s_same = signature_iou(helm, helm.copy(), helm, helm)
    s_diff = signature_iou(hood, helm, hood, helm)
    report('T4 (b): an identical pair (signature IoU)', True, s_same, s_same < SIGNATURE_IOU, '<%.2f' % SIGNATURE_IOU)
    report('  control: a hood against a great helm', False, s_diff, s_diff < SIGNATURE_IOU, '<%.2f' % SIGNATURE_IOU)
    outside = _syn_at(fig + [('rect', [(0.40, 0.10), (0.70, 0.40)])])
    a_out, _ = bracket_area(body, outside, torso, torso, ppt)
    good = a_out == 0
    lines.append('  %-58s %s tiles^2 (must be 0)  %s' % ('window: a change outside both regions', bs.fmt(a_out, 4), 'ok' if good else 'BROKEN'))
    return good


KNOWN_SETS = {'bases': run_bases, 'races': run_races, 'families': run_families, 'materials': run_materials}

# The owner's lineup (`Line up v3.png`), given with --lineup: the races lineup and the bases builds are judged
# beside it (spec 12 revision 3). Outside the repository (scratchpad/w15/ref), so never a default path.
LINEUP_REF = None


def run(shot):
    ok, lines = self_check(verbose=True)
    if not ok:
        print('[people_sheet] REFUSED: the self-check failed, so no metric of this run can be trusted (spec 11.1)')
        return 2
    raw_path = os.path.join(shot, 'metrics_raw.json')
    if not os.path.exists(raw_path):
        print('[people_sheet] no metrics_raw.json in %s - run PeopleLab with PEOPLE_SHOT first' % shot)
        return 2
    raw = json.load(open(raw_path, encoding='utf-8'))
    figs = raw.get('figures', {})
    sets = sorted({f.get('set') for f in figs.values()})
    problems = []
    unknown = [s for s in sets if s not in KNOWN_SETS]
    for s in unknown:
        problems.append('set %r is in the run but people_sheet has no sheet for it yet' % s)
    for w in raw.get('warnings', []):
        problems.append('PeopleLab warning: %s' % w)
    md = ['# PeopleLab metrics', '', 'Shot directory: `%s`  ' % shot,
          'Set requested: `%s`; sets present: %s; frame %s px; kit version %s; rest ticks %s; bare splay %s deg; '
          'sun fraction %s; eye height %s tiles.' % (raw.get('set'), ', '.join(sets) or 'none', raw.get('px'), raw.get('kitVersion'),
                                                      raw.get('restTicks'), raw.get('bareSplayDeg'), raw.get('sunFraction'), raw.get('eyeHeight')),
          '', '```'] + lines + ['```', '']
    for s in sets:
        if s in KNOWN_SETS:
            KNOWN_SETS[s](shot, raw, md, problems)
    md += ['## Problems', ''] + (['- ' + p for p in problems] if problems else ['None.']) + ['']
    with open(os.path.join(shot, 'metrics.md'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(md))
    for p in problems:
        print('[people_sheet] PROBLEM: %s' % p)
    print('[people_sheet] wrote metrics.md (%d problem(s))' % len(problems))
    return 1 if problems else 0


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('shot', nargs='?', help='PeopleLab capture directory (PEOPLE_SHOT)')
    ap.add_argument('--self-check', action='store_true', help='run only the known-bad fixtures')
    ap.add_argument('--lineup', help="the owner's Line up v3.png, set beside the races lineup and the bases builds")
    a = ap.parse_args(argv)
    global LINEUP_REF
    LINEUP_REF = a.lineup
    if a.self_check:
        ok, _ = self_check(verbose=True)
        return 0 if ok else 1
    if not a.shot:
        ap.print_help()
        return 64
    return run(os.path.abspath(a.shot))


if __name__ == '__main__':
    sys.exit(main())
