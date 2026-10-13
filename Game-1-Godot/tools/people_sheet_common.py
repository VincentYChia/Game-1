# -*- coding: utf-8 -*-
"""
The shared half of PeopleLab's review sheets (people and gear build spec, sections 11.1 and 12): the thresholds, the
region crops and T2's IoU, T5's edge contrast, the synthetic-figure fixtures, the sheet tiles, the 2x2 opening, and the
two registries every set module fills. Split out of people_sheet.py by F1b (spec 14.1.2.5) with every function and
number unchanged.

WHY A SPLIT, AND WHY REGISTRIES. Revision 4 builds armor and weapons in parallel sandboxes, and a file has one owner per
step (D156); the sandbox merge refuses any change outside a task's ownership globs (D180). people_sheet.py held every
set and a literal KNOWN_SETS dict, so two tracks adding their sheets would both have edited it. Now:
  * people_sheet_common.py (this file): the metrics every set shares, owned by nobody in the tracks (frozen after F1);
  * people_sheet_races.py: the bases and races sets (LC1);
  * people_sheet_armor.py: the families and materials sets, and the armor track's later sets (AR);
  * people_sheet_weapons.py: the held sets (WE);
  * people_sheet.py: the dispatch, the self-check driver and the examine sheet (F1b's shared driver).
Each module registers its sets in SETS and its self-check fixtures in SELF_CHECKS at import. A name registered twice is
refused at import, loudly, never shadowed: two tracks that both claimed one set name (revision 4 nearly shipped `slice`
twice, RV4R-58) would otherwise have one sheet silently replace the other's.

Everything here is the code people_sheet.py ran before the split; nothing is re-tuned, so a capture measured before and
after it writes a byte-equal metrics.md (F1b's done-when).
"""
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


TURN_YAWS = bs.TURN_YAWS      # the turntable's eight yaws (spec 12), BodyLab's: the bases and races sets read them

# The owner's lineup (`Line up v3.png`), given with --lineup: the races lineup and the bases builds are judged
# beside it (spec 12 revision 3). Outside the repository (scratchpad/w15/ref), so never a default path. It lives here,
# read as C.LINEUP_REF at call time, because main() sets it after the set modules were imported: a name imported from
# this module would be bound to the None it held at import.
LINEUP_REF = None


# ---------------------------------------------------------------------------------------------------
# The registries (spec 14.1.2.5, D180)
# ---------------------------------------------------------------------------------------------------
class Registry:
    """An ordered name -> value table that refuses a second entry under one name. Insertion order is kept (the
    self-check fixtures run, and print, in the order their modules registered them)."""

    def __init__(self, what):
        self.what = what
        self._items = {}
        self._owners = {}

    def register(self, name, value, owner=None):
        """Adds `name`. A name already present raises ValueError naming both owners: a duplicate is a build error
        to fix, never a later registration silently replacing an earlier one."""
        owner = owner or getattr(value, '__module__', '?')
        if name in self._items:
            raise ValueError('%s %r is registered twice: by %s and by %s (spec 14.1.2.5: one name, one owner)'
                             % (self.what, name, self._owners[name], owner))
        self._items[name] = value
        self._owners[name] = owner
        return value

    def __contains__(self, name):
        return name in self._items

    def __getitem__(self, name):
        return self._items[name]

    def __iter__(self):
        return iter(self._items)

    def __len__(self):
        return len(self._items)

    def keys(self):
        return list(self._items)

    def items(self):
        return list(self._items.items())

    def owner(self, name):
        return self._owners[name]


# A sheet set: name -> run_<set>(shot, raw, md, problems), called for every set the run's metrics_raw.json holds.
SETS = Registry('sheet set')
# A self-check group: name -> fixtures(report, lines) -> bool, run in registration order after the shared fixtures.
SELF_CHECKS = Registry('self-check group')
