# -*- coding: utf-8 -*-
"""
PeopleLab review sheets and silhouette metrics (people and gear build spec, sections 11.1 and 12).

    python people_sheet.py <shot dir>        run the self-check, then read PeopleLab's captures and
                                             metrics_raw.json and write the sheets of every set the run
                                             holds, plus metrics.md, into <shot dir>
    python people_sheet.py --self-check      run only the known-bad fixtures (no Godot needed);
                                             exit code 0 = every fixture failed as designed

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

THE LAYOUT PeopleLab writes: <shot>/<set>/<figure id>/<view>.png and mask_<view>.png, one
<shot>/metrics_raw.json with every figure's record (its facts, its recipe, its joints' world
positions and, per view, where the view draws each joint: proj.<view>.joints, ground and
pxPerTile). The region crops of T2 are cut between those projected joints, never guessed from
the silhouette, so a helmet or a skirt cannot move the band it is measured in.

THE SETS this file knows are the ones built so far: `bases` (W1d). Each later wave adds its own
(families and materials W2c with T4's distance half, weapons W3e, fp W4e, roles, player, motion,
flair and ui W5e); a set the run holds that this file does not know is a loud error, never a
silently missing sheet.

Every threshold is the spec's, stated once below; people_sheet never tunes one. Every metric is
printed even when it passes, and a FLAG is printed where the spec makes a miss the owner's call
rather than a gate (T5 on a skin tone is O7's case, spec 11.1 and 14's wave-1 gate).
"""
import argparse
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

    lines.insert(0, '[people_sheet] self-check (spec 11.1 T2, T5): the known-bad fixtures must FAIL, their controls PASS')
    lines.append('[people_sheet] self-check %s' % ('PASS' if ok else 'FAIL'))
    if verbose:
        print('\n'.join(lines))
    return ok, lines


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


KNOWN_SETS = {'bases': run_bases}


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
    a = ap.parse_args(argv)
    if a.self_check:
        ok, _ = self_check(verbose=True)
        return 0 if ok else 1
    if not a.shot:
        ap.print_help()
        return 64
    return run(os.path.abspath(a.shot))


if __name__ == '__main__':
    sys.exit(main())
