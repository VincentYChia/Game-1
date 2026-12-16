# -*- coding: utf-8 -*-
"""
The held items' sheets (people and gear build spec, sections 11.4.2 and 12.1). The weapons track owns this file (F1b
created it empty, spec 14.1.2.5); its sets register in people_sheet_common's registries at import. A set name the armor
module already registered is refused at import (people_sheet_common.Registry), so the two tracks can never claim one
sheet.

`slice-held` (WE2h): PeopleLab's held slice (PeopleLab.Weapons.cs). The stage writes `<shot>/slice-held/stage.json` and,
per item, colour and mask captures at five rungs of the read ladder (near 1.6 tiles, eye8, fp42, game14, eye14), each item
ALONE and BROADSIDE with its grip on one shared point, so every two tiers of a class are registered by the hand that
holds them. This module lays the captures out as they are read ONE BY ONE (D160), each row beside its composed sentence
(D150), and measures what tier is allowed to change (spec 3.9.11.6), never anything a sheet could tune:
  * T64's bulk caps (TierIsNotBulk): area T4 / T1 <= 1.20 and the extent perpendicular to the length T4 / T1 <= 1.15,
    measured broadside on the masks opened 2x2 at eye14's scale (and, as a second reading, at the near rung);
  * the turning count (spec 14.1.5 WE2h, defined here, recorded in the task's records): the outline's turning points
    (slope sign changes of its two edges along the length, with a 1.5-px hysteresis) at the near rung, the count of
    outline elaboration a tier adds (finials, recurves, a waist); it should rise with tier;
  * the tip angle (TierSharpens, T66's sheet reading): the angle between the blank's edges over its last 10%, at the near
    rung; it falls at each step, T4 <= 0.6 x T1;
  * the dominant-mass bracket (T71's distance half): T2 against T3, the opened XOR >= min(0.004 tiles^2, a tenth of T2's
    mask), at game14 and eye14, gated for `outline` classes and a flag for `thin` ones (sword_1h is thin: O36);
  * the signature (T71): T1 against T4, outline-band IoU < 0.85 at eye14 (every class) and at game14 (outline classes).
Drill 3 (PLAN row H7, PROPOSAL section 5's Drill 3: "the tier-4 longsword, by finish and small effects, at the same
size"), read for EVERY form of the class at style 0, so the rule holds for every item and never for one sword:
  * the same size: T4 / T1 area <= 1.03 on the raw masks at near and at eye8 (the owner's call at checkpoint A: "the 1.03
    area cap read at near and eye8"; request P1-2-2: the far rungs' rounding of thin parts belongs to T64's bulk caps,
    which stay the eye14-opened read above), and the length (the stage's mesh far end) moves only by x1.00-1.06;
  * the effects at near: a blue-ish temper film (the T4 blade's CIELab hue in [180, 300] degrees AND its chroma at least
    4 above T1's) and an edge glimmer line (the blade's 2-px outline band, p95 luma over the blade interior's median, at
    least 1.25 and at least T1's ratio + 0.10);
  * the value spread at near: T4's L* p95 - p5 >= 50 (PROPOSAL 4.3's "value spread (L* p95-p5)", 0.5 of 100);
  * the night read (request WE/2 item 1, D195's second half): the item's WCAG-style contrast against a ring 2-6 px outside
    its mask, per hour and rung, a flag below 1.35 (T5's floor); Drill 3 reads it at game14 at night;
  * the hilt reads (H7's "plus"): at near and fp42, the two sign words at T2-T4 differ inside the stamp region by at least
    the share they differ at T1 (the region: the union over tiers of the pixels where the two words differ, grown 2 px);
  * the turning count (request WE/2 item 2): every tier step must rise; each step that does not is a flag.
The guard's flat faces, the arm taper, the ornament's pattern contrast and the fittings' roles are read from the composed
parts by the headless probe (`people held-drill3`, Program.People.Weapons.cs), where the numbers the builder meshes live.
Every number is a measurement (D187, fidelity first): a row over its cap is a flag in metrics.md with its picture, never
a stopped run. The self-check fixtures (`--self-check`) are synthetic swords for which each of those metrics must FAIL,
beside controls that must PASS, so a metric that silently stopped measuring is caught before any capture is read.
"""
import json
import math
import os
import re
import textwrap

import numpy as np
from PIL import Image, ImageDraw

import people_sheet_common as C
import body_sheet as bs

SET = 'slice-held'
OWNER = 'people_sheet_weapons (WE2h)'

# Spec 3.9.11.6's numbers, stated once. Never tuned here; if one is wrong the spec changes first.
AREA_CAP = 1.20          # T64: area T4 / T1
PERP_CAP = 1.15          # T64: perpendicular extent T4 / T1
TIP_FALL = 0.60          # T66: tip angle T4 <= 0.6 x T1, and it falls at each step
TIP_SPAN = 0.10          # T66: "over its last 10%"
BRACKET_FLOOR = 0.004    # T71 / D89's held floor, tiles^2
BRACKET_FRAC = 0.10      # ... or a tenth of T2's mask, whichever is smaller
SIGNATURE_IOU = 0.85     # T71: T1 against T4 outline-band IoU must sit below this
TURN_HYST_PX = 1.5       # the turning count's hysteresis, px at the near rung

# Drill 3's numbers (PLAN row H7; PROPOSAL Drill 3), fixed before the first measurement (S2.H7's PROGRESS.md) and never
# tuned here. WHY THE FINE CAP AT near AND eye8 ONLY: those are the rungs where an outline is resolved; at eye14 a 2x2
# opening and whole-pixel coverage give a thin swept arm more area than it has (request P1-2-2's measurement), so the far
# rungs keep T64's bulk caps and the owner read the 1.03 cap at near and eye8 (checkpoint A, 2026-11-14).
FINE_AREA_CAP = 1.03     # Drill 3: T4 / T1 area at near and eye8, raw masks
FINE_VIEWS = ('near', 'eye8')
LENGTH_BAND = (1.00, 1.06)   # Drill 3 / D11: the length moves only by the tier row
BLADE_SPAN = (0.35, 0.90)    # the blade interior, as fractions of the far end from the grip (past the hilt, short of the point)
FILM_HUE = (180.0, 300.0)    # CIELab hue (degrees) a blue-ish temper film reads in (cyan 196 to blue 306)
FILM_CHROMA_STEP = 4.0       # the film's chroma above T1's (CIELab C*), so steel's own cast never counts as a film
GLIMMER_RATIO = 1.25         # the edge band's p95 luma over the blade interior's median luma, at least
GLIMMER_STEP = 0.10          # ... and at least T1's ratio plus this, so an edge sheen every tier has never counts
VALUE_SPREAD = 50.0          # L* p95 - p5 at near (PROPOSAL 4.3), 0.5 of 100
NIGHT_CONTRAST = 1.35        # T5's floor: the item against its ring of ground (WE/2 item 1)
RING_PX = (2, 6)             # the ring the night contrast reads the ground in, px outside the mask
SIGN_DIFF = 12               # a pixel where two sign words differ: any channel apart by more than this (0-255)
SIGN_GROW_PX = 2             # the stamp region: the union of the differing pixels over tiers, grown by this
# ... and only inside the STAMP'S WINDOW, read from each sign record itself (sign_place / sign_window), never a tile
# constant. WHY A WINDOW: the canonical text carries the sign, so anything seeded by it (the wrap's pattern under the fist,
# the pommel's speckle) differs between the two words too, and S2.H7's first run read those as the stamp (the pommel at
# near, the grip off the fp42 frame). WHY FROM THE RECORD (review rv-S2.H7 finding 1): S2.H7's window was fitted to
# sword_1h (0.06-0.40 tiles along, 0.06 across), so a dagger's or an axe's stamp would have been measured on the wrong
# pixels with no word said; the sentence already names the stamp's part, its s range and R, the part's L and the root
# anchor's place, so every class's window follows its own data.
STAMP_MARGIN = 0.5           # the window's margin along, on each side: this multiple of the stamp's own along extent
                             # ((s1 - s0) x L), for the T2 ring (1.35 R) and the pixels' rounding. ACROSS, the window is
                             # the part's own half section (W/2 + T/2 from its line): the shader centres the stamp at its
                             # INK region's u-span middle, which the record does not carry (S2.H7-fix saw it about 1 R
                             # off the axis at fp42), and a stamp on the part can never lie further out than the part
FLAT_TOL = 0.01              # the item lies in the image plane when its grip-to-tip pixels are pxPerTile x length within
                             # this share (every broadside rung): then the projection along it is linear, exactly

VIEWS = ('near', 'eye8', 'fp42', 'game14', 'eye14')
DISTANCE_VIEWS = ('game14', 'eye14')
TEXT_W = 470             # the sentence panel, px
WRAP = 76                # characters per sentence line in the panel (the default bitmap font is about 6 px wide)
TILE = 240


# ---------------------------------------------------------------------------------------------------
# Metrics on one broadside mask (bool, y down) with its projection record
# ---------------------------------------------------------------------------------------------------
def _frame(proj):
    """The item's own frame on screen: the grip pixel, the unit vector along its length (grip to tip) and the one
    across it, and the pixels per tile at its depth. None when the record lacks them."""
    if not proj or proj.get('grip') is None or proj.get('tip') is None or not proj.get('pxPerTile'):
        return None
    g = np.array(proj['grip'], dtype=float)
    t = np.array(proj['tip'], dtype=float)
    d = t - g
    n = float(np.hypot(*d))
    if n <= 0:
        return None
    u = d / n
    return g, u, np.array([-u[1], u[0]]), float(proj['pxPerTile'])


def _coords(b, fr):
    ys, xs = np.nonzero(b)
    g, u, v, _ = fr
    p = np.stack([xs - g[0], ys - g[1]], axis=1).astype(float)
    return p @ u, p @ v


def measure(b, proj):
    """area (tiles^2), along and perpendicular extents (tiles) and the far end along the length (tiles from the grip),
    or None for an empty mask."""
    fr = _frame(proj)
    if fr is None or not b.any():
        return None
    a, w = _coords(b, fr)
    ppt = fr[3]
    return {'area': float(b.sum()) / ppt ** 2, 'along': float(a.max() - a.min()) / ppt,
            'perp': float(w.max() - w.min()) / ppt, 'far': float(a.max()) / ppt}


def _profiles(b, fr):
    """The outline's two edges along the length: for each 1-px station from the far end back to the hilt, the most
    positive and most negative across-coordinate of the mask (px), stations with no pixel skipped."""
    a, w = _coords(b, fr)
    if len(a) == 0:
        return [], []
    k = np.floor(a).astype(int)
    hi, lo = {}, {}
    for ki, wi in zip(k, w):
        hi[ki] = max(hi.get(ki, -1e9), wi)
        lo[ki] = min(lo.get(ki, 1e9), wi)
    keys = sorted(hi)
    return [hi[x] for x in keys], [-lo[x] for x in keys]


def _turnings(prof, hyst=TURN_HYST_PX):
    """Slope sign changes of one edge with hysteresis: once the edge has run one way by more than `hyst` px, a turn is
    counted each time it comes back from its extreme by more than `hyst` px (so a 1-px stair of the raster is never a
    turning, and a finial's bump is two: up and back)."""
    if len(prof) < 3:
        return 0
    turns, direction = 0, 0
    lo = hi = ext = prof[0]
    for x in prof[1:]:
        if direction == 0:
            lo, hi = min(lo, x), max(hi, x)
            if x - lo > hyst:
                direction, ext = 1, x
            elif hi - x > hyst:
                direction, ext = -1, x
        elif direction == 1:
            if x > ext:
                ext = x
            elif ext - x > hyst:
                turns, direction, ext = turns + 1, -1, x
        else:
            if x < ext:
                ext = x
            elif x - ext > hyst:
                turns, direction, ext = turns + 1, 1, x
    return turns


def turning_count(b, proj):
    fr = _frame(proj)
    if fr is None or not b.any():
        return None
    top, bottom = _profiles(b, fr)
    return _turnings(top) + _turnings(bottom)


def tip_angle(b, proj, span=TIP_SPAN):
    """The angle (degrees) between the blank's two edges over its last `span` of the length from the grip to the far
    end: the across-width of the mask at that station against the distance to the tip. None when it cannot be read."""
    fr = _frame(proj)
    if fr is None or not b.any():
        return None
    a, w = _coords(b, fr)
    far = a.max()
    station = far * (1.0 - span)
    sel = np.abs(a - station) <= 0.75
    if not sel.any():
        return None
    width = float(w[sel].max() - w[sel].min()) + 1.0
    return math.degrees(2.0 * math.atan2(width / 2.0, far - station))


def band(b, r=1):
    """The outline band: the boundary pixels grown by r (the signature's IoU is of outlines, not areas, D89)."""
    edge = b & ~bs.erode(b, 1)
    return bs.dilate(edge, r) if r > 0 else edge


def iou(a, b):
    u = (a | b).sum()
    return float((a & b).sum()) / u if u else None


def xor_tiles(a, b, ppt):
    return float((a ^ b).sum()) / ppt ** 2


# ---------------------------------------------------------------------------------------------------
# The rule checks, shared by the capture sheet and the self-check
# ---------------------------------------------------------------------------------------------------
def check_bulk(m1, m4):
    """T64: (area ratio, perp ratio, passes)."""
    if not m1 or not m4 or m1['area'] <= 0 or m1['perp'] <= 0:
        return None, None, False
    ra, rp = m4['area'] / m1['area'], m4['perp'] / m1['perp']
    return ra, rp, ra <= AREA_CAP and rp <= PERP_CAP


def check_tips(angles):
    """T66's sheet reading: every step falls and T4 <= 0.6 x T1. (ratio T4/T1, passes)."""
    if len(angles) < 2 or any(x is None for x in angles):
        return None, False
    falls = all(b < a for a, b in zip(angles, angles[1:]))
    ratio = angles[-1] / angles[0] if angles[0] else None
    return ratio, falls and ratio is not None and ratio <= TIP_FALL


def check_bracket(b2, b3, ppt):
    """T71's bracket: (xor tiles^2, floor, passes) on opened masks."""
    x = xor_tiles(b2, b3, ppt)
    floor = min(BRACKET_FLOOR, BRACKET_FRAC * float(b2.sum()) / ppt ** 2)
    return x, floor, x >= floor


def check_signature(b1, b4):
    v = iou(band(b1), band(b4))
    return v, v is not None and v < SIGNATURE_IOU


def check_fine(m1, m4):
    """Drill 3's same-size cap on one resolved rung: (area ratio T4 / T1, passes)."""
    if not m1 or not m4 or m1['area'] <= 0:
        return None, False
    r = m4['area'] / m1['area']
    return r, r <= FINE_AREA_CAP


def check_length(l1, l4):
    """Drill 3's length law: (T4 / T1, passes) on the stage's mesh lengths (grip to far end, tiles)."""
    if not l1 or not l4:
        return None, False
    r = float(l4) / float(l1)
    return r, LENGTH_BAND[0] <= r <= LENGTH_BAND[1]


def check_steps(turns):
    """Request WE/2 item 2: the tier steps whose turning count does not rise (T(k+1) <= T(k)), as 'T1>T2' words; None
    when a count is missing. The T66 reading needs a rise at EVERY step, not only T4 against T1."""
    if not turns or any(t is None for t in turns):
        return None
    return ['T%d>T%d' % (k + 1, k + 2) for k in range(len(turns) - 1) if turns[k + 1] <= turns[k]]


# ---------------------------------------------------------------------------------------------------
# Colour on the item's own pixels (Drill 3): CIELab from the stored sRGB, the blade's regions from the item frame
# ---------------------------------------------------------------------------------------------------
def _rgb(img_path):
    if not img_path or not os.path.exists(img_path):
        return None
    return np.asarray(Image.open(img_path).convert('RGB'), dtype=np.float64) / 255.0


def _linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def lab(rgb):
    """CIELab (D65) of sRGB values in [0, 1], shape (..., 3). The value and hue the method's gates read (PROPOSAL 4.3:
    L* p95 - p5), so a blue steel and a red lacquer are measured on one perceptual scale."""
    lin = _linear(rgb)
    x = (lin @ np.array([0.4124, 0.3576, 0.1805])) / 0.95047
    y = lin @ np.array([0.2126, 0.7152, 0.0722])
    z = (lin @ np.array([0.0193, 0.1192, 0.9505])) / 1.08883

    def f(t):
        return np.where(t > (6 / 29.0) ** 3, np.cbrt(t), t / (3 * (6 / 29.0) ** 2) + 4 / 29.0)
    fx, fy, fz = f(x), f(y), f(z)
    return np.stack([116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz)], axis=-1)


def rel_luminance(rgb):
    """WCAG's relative luminance of sRGB values in [0, 1]."""
    return _linear(rgb) @ np.array([0.2126, 0.7152, 0.0722])


def blade_regions(b, proj, span=BLADE_SPAN):
    """The blade's interior (the mask eroded 3 px, between `span` of the far end) and its outline band (the mask's 2-px
    edge over the same span), as bool masks; None when the frame cannot be read. Read from the item's own frame (grip and
    tip), so the same rule finds the blade of any form at any tier."""
    fr = _frame(proj)
    if fr is None or b is None or not b.any():
        return None
    g, u, _, _ = fr
    h, w = b.shape
    ys, xs = np.mgrid[0:h, 0:w]
    a = (xs - g[0]) * u[0] + (ys - g[1]) * u[1]
    ys_, xs_ = np.nonzero(b)
    far = float(((xs_ - g[0]) * u[0] + (ys_ - g[1]) * u[1]).max())
    sel = (a >= span[0] * far) & (a <= span[1] * far)
    interior = bs.erode(b, 3) & sel
    edge = b & ~bs.erode(b, 2) & sel
    return interior, edge


def film_reading(img_path, b, proj):
    """(mean hue degrees, mean chroma) of the blade interior in CIELab, or None."""
    rgb, reg = _rgb(img_path), blade_regions(b, proj)
    if rgb is None or reg is None or rgb.shape[:2] != b.shape or not reg[0].any():
        return None
    L = lab(rgb[reg[0]])
    a_, b_ = float(L[:, 1].mean()), float(L[:, 2].mean())
    return {'hue': math.degrees(math.atan2(b_, a_)) % 360.0, 'chroma': float(np.hypot(L[:, 1], L[:, 2]).mean())}


def glimmer_reading(img_path, b, proj):
    """The edge band's p95 luma over the blade interior's median luma (Rec. 709 on the stored values), or None."""
    rgb, reg = _rgb(img_path), blade_regions(b, proj)
    if rgb is None or reg is None or rgb.shape[:2] != b.shape or not reg[0].any() or not reg[1].any():
        return None
    luma = rgb @ np.array([0.2126, 0.7152, 0.0722])
    mid = float(np.median(luma[reg[0]]))
    return float(np.percentile(luma[reg[1]], 95)) / mid if mid > 1e-6 else None


def value_spread(img_path, b):
    """L* p95 - p5 over the item's mask (PROPOSAL 4.3), or None."""
    rgb = _rgb(img_path)
    if rgb is None or b is None or rgb.shape[:2] != b.shape or not b.any():
        return None
    L = lab(rgb[b])[:, 0]
    return float(np.percentile(L, 95) - np.percentile(L, 5))


def check_film(f1, f4):
    """Drill 3's temper film: (hue, chroma step, passes)."""
    if not f1 or not f4:
        return None, None, False
    step = f4['chroma'] - f1['chroma']
    return f4['hue'], step, FILM_HUE[0] <= f4['hue'] <= FILM_HUE[1] and step >= FILM_CHROMA_STEP


def check_glimmer(g1, g4):
    if g1 is None or g4 is None:
        return False
    return g4 >= GLIMMER_RATIO and g4 >= g1 + GLIMMER_STEP


def night_contrast(img_path, b):
    """Request WE/2 item 1: the WCAG-style contrast of the item (its mean relative luminance) against the ground in a
    ring RING_PX outside its mask, (L_hi + 0.05) / (L_lo + 0.05); None when it cannot be read. Read per hour and rung, so a
    T4 blade that sinks into the night is a number, not an "ok (no glow)"."""
    rgb = _rgb(img_path)
    if rgb is None or b is None or rgb.shape[:2] != b.shape or not b.any():
        return None
    ring = bs.dilate(b, RING_PX[1]) & ~bs.dilate(b, RING_PX[0])
    if not ring.any():
        return None
    y = rel_luminance(rgb)
    hi, lo = sorted((float(y[b].mean()), float(y[ring].mean())), reverse=True)
    return (hi + 0.05) / (lo + 0.05)


def sign_shares(pairs):
    """The hilt's read (H7): `pairs` is, per tier in order, (crescent rgb, jagged rgb, union mask) at one rung. Returns
    (shares per tier, region size px): each tier's share of the stamp region where the two words differ, the region being
    the union over tiers of the differing pixels grown SIGN_GROW_PX, so every tier is measured on the same pixels."""
    diffs = []
    for c, j, m in pairs:
        if c is None or j is None or m is None or c.shape != j.shape:
            diffs.append(None)
            continue
        diffs.append((np.abs(c - j).max(axis=2) > SIGN_DIFF / 255.0) & m)
    known = [d for d in diffs if d is not None]
    if not known:
        return [None] * len(pairs), 0
    region = bs.dilate(np.logical_or.reduce(known), SIGN_GROW_PX)
    n = int(region.sum())
    # No differing pixel anywhere: every read tier differs by a share of 0 (the stamp reads at no tier), never "unread".
    return [None if d is None else (0.0 if n == 0 else float((d & region).sum()) / n) for d in diffs], n


_SIGN_FACT = re.compile(r'stamp\(\w+\) OVER \S+ on (\S+) s (-?[\d.]+)-(-?[\d.]+) R ([\d.]+)')
_ANCHOR_FACT = re.compile(r'(\S+)@(-?[\d.]+)')


def sign_place(rec):
    """Where the stamp lies along the item, read from the record's own sentence (HeldGrammar's facts) and length:
    (place, None) or (None, why). The sign line names the stamp's part, its s range on that part and its R
    ("sign crescent: stamp(line) OVER face.flat.* on blank s 0.02-0.08 R 0.016"); the part's own line gives its L
    ("blank.taper r1 ON face.root ...: L=0.720"); the root line gives the root anchor's place on the item axis
    ("point.hilt@0.055", tiles from the grip, the item's origin). The part's root is then bounded, never guessed: it
    lies past the root anchor and ends no further than the item's far end, so it sits in [anchor, length - L] (the
    sword's blank: [0.055, 0.075], the guard's 0.024 less its seat between). The window is that interval's stamp
    (s0 x L from its low end to s1 x L from its high end), grown STAMP_MARGIN of the stamp's own size on each side;
    across, the part's half section W/2 + T/2 (its line's W= and T=), the farthest a stamp on its face can lie."""
    sent = rec.get('sentence') or ''
    length = rec.get('length')
    m = _SIGN_FACT.search(sent)
    if m is None:
        return None, 'no stamp fact in the sentence'
    part, s0, s1, r = m.group(1), float(m.group(2)), float(m.group(3)), float(m.group(4))
    if not length or length <= 0:
        return None, 'no item length'
    plen = sec = None
    for line in sent.splitlines():
        w = line.split()
        if len(w) >= 2 and w[1].split('.')[0] == part:
            lm = re.search(r'\bL=([\d.]+)', line)
            wm, tm = re.search(r'\bW=([\d.]+)', line), re.search(r'\bT=([\d.]+)', line)
            if lm:
                plen = float(lm.group(1))
                sec = (float(wm.group(1)) / 2 + float(tm.group(1)) / 2) if wm and tm else None
                break
    if plen is None:
        return None, "no L on the line of the stamp's part %r" % part
    if sec is None:
        return None, "no W and T (its section) on the line of the stamp's part %r" % part
    anchors = _ANCHOR_FACT.findall(sent)
    if len(anchors) != 1:
        return None, 'the root anchor is not one fact (%d found)' % len(anchors)
    lo, hi = float(anchors[0][1]), float(length) - plen
    if hi < lo - 1e-9:
        return None, 'the part (L %.3f) does not fit between the root anchor %.3f and the far end %.3f' % (plen, lo, length)
    size = (s1 - s0) * plen
    return {'part': part, 's': (s0, s1), 'R': r, 'L': plen, 'root': (lo, hi), 'anchor': anchors[0][0],
            'along': (lo + s0 * plen - STAMP_MARGIN * size, hi + s1 * plen + STAMP_MARGIN * size),
            'across': sec}, None


def _along_maps(proj, length):
    """The item axis on screen: a list of maps, each (a -> pixels along the projected grip-to-tip line, a -> pixels per
    tile across at a), or (None, why). In the image plane (seg = pxPerTile x length within FLAT_TOL, every broadside
    rung) the map is linear and exact. Otherwise (fp42, the item leaning away) the axis is rebuilt in 3D from the record
    alone: the lens's focal length is pxPerTile x dist (that is how the lab writes pxPerTile), the principal point is the
    frame's centre, the grip lies on its pixel's ray at dist, and the tip on its pixel's ray at the length from the grip:
    a quadratic. A root behind the lens is no answer; when two roots stand in front, BOTH maps are kept and the window
    is their union (said in metrics.md), so the true stamp is always inside it."""
    fr = _frame(proj)
    if fr is None or not length or not proj.get('dist') or not proj.get('frame'):
        return None, 'the projection record lacks grip, tip, pxPerTile, dist or frame'
    g, u, _, ppt = fr
    seg = float(np.hypot(proj['tip'][0] - g[0], proj['tip'][1] - g[1]))
    if abs(seg - ppt * length) <= FLAT_TOL * ppt * length:
        return [(lambda a: a / length * seg, lambda a: ppt)], 'in-plane'
    f = ppt * float(proj['dist'])
    c = np.array(proj['frame'], dtype=float) / 2.0

    def ray(px):
        d = np.array([(px[0] - c[0]) / f, (px[1] - c[1]) / f, 1.0])
        return d / np.linalg.norm(d)
    g3 = ray(g) * float(proj['dist'])
    rt = ray(proj['tip'])
    b = float(rt @ g3)
    disc = b * b - float(g3 @ g3) + float(length) ** 2
    if disc < 0:
        return None, 'no item axis of this length meets the tip pixel'
    maps = []
    for t in (b - math.sqrt(disc), b + math.sqrt(disc)):
        ax = (rt * t - g3) / float(length)
        if t <= 0 or min(g3[2], g3[2] + ax[2] * length) <= 0:
            continue

        def s_px(a, ax=ax):
            q = g3 + ax * a
            return float((c + f * q[:2] / q[2] - g) @ u)

        def ppt_at(a, ax=ax):
            return f / float((g3 + ax * a)[2])
        maps.append((s_px, ppt_at))
    if not maps:
        return None, 'every root of the item axis lies behind the lens'
    return maps, 'perspective (%d root%s)' % (len(maps), '' if len(maps) == 1 else 's, union')


def sign_window(shape, proj, rec):
    """The stamp's window on one capture as a bool mask, read from the record (sign_place) through the rung's projection
    (_along_maps): (mask, description) or (None, why). Along: the pixels on the projected grip-to-tip line between the
    window's two ends; across: within its across tiles at the larger of the two ends' scales. Nothing falls back to a
    default: an unreadable place or projection is a None the caller reports as a problem."""
    place, why = sign_place(rec)
    if place is None:
        return None, why
    maps, how = _along_maps(proj, rec.get('length'))
    if maps is None:
        return None, how
    g, u, v, _ = _frame(proj)
    h, w = shape
    ys, xs = np.mgrid[0:h, 0:w]
    dx, dy = xs - g[0], ys - g[1]
    along = dx * u[0] + dy * u[1]
    across = np.abs(dx * v[0] + dy * v[1])
    a0, a1 = place['along']
    win = np.zeros(shape, dtype=bool)
    spans = []
    for s_px, ppt_at in maps:
        p0, p1 = sorted((s_px(a0), s_px(a1)))
        half = place['across'] * max(ppt_at(a0), ppt_at(a1))
        win |= (along >= p0) & (along <= p1) & (across <= half)
        spans.append('%.0f-%.0f px along, <= %.1f px across' % (p0, p1, half))
    desc = ('on %s s %.2f-%.2f (L %.3f, its root in %.3f-%.3f past %s), R %.3f: along %.3f-%.3f tiles (margin %.1fx '
            "the stamp), across <= %.3f tiles (the part's W/2 + T/2); %s: %s" % (
                place['part'], place['s'][0], place['s'][1], place['L'], place['root'][0], place['root'][1],
                place['anchor'], place['R'], a0, a1, STAMP_MARGIN, place['across'], how, '; '.join(spans)))
    return win, desc


def check_signs(shares):
    """Every tier from T2 on differs at least as much as T1: (the failing tiers, passes)."""
    if not shares or shares[0] is None:
        return None, False
    bad = ['T%d' % (k + 1) for k, s in enumerate(shares) if k > 0 and (s is None or s < shares[0])]
    return bad, not bad


# ---------------------------------------------------------------------------------------------------
# Tiles
# ---------------------------------------------------------------------------------------------------
def _sentence_panel(title, sentence, height, warn=None):
    """The composed sentence beside its pictures (D150, D160): the WHOLE sentence, never cut, so the panel grows the row
    when the sentence is taller than the tiles (a sentence cut at the row's height hid the T3/T4 fittings' lines)."""
    lines = [title]
    if warn:
        lines += textwrap.wrap(warn, WRAP)
    for s in (sentence or 'NO SENTENCE').rstrip('\n').split('\n'):
        lines += textwrap.wrap(s, WRAP, subsequent_indent='    ') or ['']
    height = max(height, 14 + 13 * len(lines))
    panel = Image.new('RGB', (TEXT_W, height), (18, 18, 22))
    ImageDraw.Draw(panel).multiline_text((6, 6), '\n'.join(lines), fill=(235, 235, 235), font=bs.FONT, spacing=2)
    return panel


def _box_about(points, half_w, half_h, frame):
    """A crop box about the midpoint of `points` (pixel pairs), half sizes in px, clamped to the frame."""
    xs = [p[0] for p in points]
    ys = [p[1] for p in points]
    cx, cy = (min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0
    x0 = int(max(0, min(frame[0] - 2 * half_w, cx - half_w)))
    y0 = int(max(0, min(frame[1] - 2 * half_h, cy - half_h)))
    return (x0, y0, x0 + 2 * half_w, y0 + 2 * half_h)


def _crop_tile(path, box, size, label, nearest=False):
    """A labelled tile of `box` of a capture, scaled to `size` (w, h) by an INTEGER factor where it is enlarged, so a
    far rung's pixels stay pixels; the factor is in the label."""
    tile = Image.new('RGB', (size[0], size[1] + 14), (24, 24, 28))
    d = ImageDraw.Draw(tile)
    if path and os.path.exists(path):
        im = Image.open(path).convert('RGB').crop(box)
        k = min(size[0] / float(im.width), size[1] / float(im.height))
        if k >= 1:
            k = max(1, int(k))
            im = im.resize((im.width * k, im.height * k), Image.NEAREST)
        else:
            im = im.resize((max(1, int(im.width * k)), max(1, int(im.height * k))), Image.NEAREST if nearest else Image.LANCZOS)
        tile.paste(im, ((size[0] - im.width) // 2, 14 + (size[1] - im.height) // 2))
        label = '%s x%s' % (label, ('%d' % k) if isinstance(k, int) else '%.2f' % k)
    else:
        d.rectangle([0, 14, size[0] - 1, size[1] + 13], fill=(90, 0, 90))
        d.text((6, size[1] // 2), 'MISSING', fill=(255, 255, 255), font=bs.FONT)
    d.text((3, 1), label[:48], fill=(230, 230, 230), font=bs.FONT)
    return tile


def _mask_crop_tile(b, box, size, label):
    im = Image.fromarray((b[box[1]:box[3], box[0]:box[2]] * 255).astype(np.uint8)).convert('RGB')
    k = max(1, int(min(size[0] / float(im.width), size[1] / float(im.height))))
    im = im.resize((im.width * k, im.height * k), Image.NEAREST)
    tile = Image.new('RGB', (size[0], size[1] + 14), (24, 24, 28))
    tile.paste(im, ((size[0] - im.width) // 2, 14 + (size[1] - im.height) // 2))
    ImageDraw.Draw(tile).text((3, 1), ('%s x%d' % (label, k))[:48], fill=(230, 230, 230), font=bs.FONT)
    return tile


def _overlay_tile(b1, b4, box, size, label):
    """T1 (cyan) and T4 (amber) outlines over each other, registered by their shared grip point."""
    h, w = b1.shape
    img = np.zeros((h, w, 3))
    for b, col in ((b1, (0.25, 0.85, 1.0)), (b4, (1.0, 0.7, 0.2))):
        e = b & ~bs.erode(b, 1)
        img[b] = img[b] * 0.5 + np.array(col) * 0.22
        img[e] = col
    im = Image.fromarray(np.clip(img * 255, 0, 255).astype(np.uint8)).crop(box)
    k = max(1, int(min(size[0] / float(im.width), size[1] / float(im.height))))
    im = im.resize((im.width * k, im.height * k), Image.NEAREST)
    tile = Image.new('RGB', (size[0], size[1] + 14), (24, 24, 28))
    tile.paste(im, ((size[0] - im.width) // 2, 14 + (size[1] - im.height) // 2))
    ImageDraw.Draw(tile).text((3, 1), ('%s x%d' % (label, k))[:48], fill=(230, 230, 230), font=bs.FONT)
    return tile


# ---------------------------------------------------------------------------------------------------
# The slice sheet
# ---------------------------------------------------------------------------------------------------
class _Item:
    """One stage row: its record and lazy masks (raw coverage >= 0.5, and opened 2x2)."""

    def __init__(self, root, rid, rec):
        self.root, self.id, self.rec = root, rid, rec
        self._m = {}

    def path(self, name):
        return os.path.join(self.root, self.id, name + '.png')

    def proj(self, view):
        return (self.rec.get('proj') or {}).get(view)

    def mask(self, view, opened=False):
        key = (view, opened)
        if key not in self._m:
            p = self.path('mask_' + view)
            b = bs.load_mask(p) >= C.COVER if os.path.exists(p) else None
            self._m[key] = None if b is None else (C.open2x2(b) if opened else b)
        return self._m[key]


def _crop_for(items, view, frame, pad_tiles):
    """One crop per view column, shared by every row of the sheet (a tier that grew shows as bigger): about the union of
    the rows' grips and tips, `pad_tiles` of the view's scale around them."""
    pts = []
    ppt = None
    for it in items:
        pr = it.proj(view)
        if pr and pr.get('grip') and pr.get('tip'):
            pts += [pr['grip'], pr['tip']]
            ppt = pr.get('pxPerTile')
    if not pts or not ppt:
        return (0, 0, frame[0], frame[1])
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    half_w = int((max(xs) - min(xs)) / 2 + pad_tiles * ppt) + 2
    half_h = int((max(ys) - min(ys)) / 2 + pad_tiles * ppt) + 2
    half = max(half_w, half_h) if view == 'fp42' else None
    if view == 'fp42':
        return _box_about(pts, half, half, frame)
    return _box_about(pts, half_w, max(half_h, half_w // 3), frame)


def item_light(img_path, b):
    """The item's own pixels at one hour (review-2 note N25): the mean luma (Rec. 709 on the stored sRGB values, 0-255, the
    lab's own Luma) and the mean HSV saturation over its mask, and the same two over its one-pixel outline band, where an
    edge sheen lands (FW4w-fix's hot-pink dusk rims are a RIM colour). None when the picture or the mask is missing."""
    if b is None or not img_path or not os.path.exists(img_path) or not b.any():
        return None
    a = np.asarray(Image.open(img_path).convert('RGB'), dtype=np.float64)
    if a.shape[:2] != b.shape:
        return None
    luma = 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
    mx, mn = a.max(axis=2), a.min(axis=2)
    sat = np.where(mx > 0, (mx - mn) / np.maximum(mx, 1e-9), 0.0)
    rim = b & ~bs.erode(b, 1)
    if not rim.any():
        rim = b
    return {'luma': float(luma[b].mean()), 'sat': float(sat[b].mean()),
            'rimLuma': float(luma[rim].mean()), 'rimSat': float(sat[rim].mean())}


def check_glow(noon, night):
    """D195: polished metal reads at night by its edge, never by glowing; a night item brighter than the same item at noon
    is lit by something other than the world's light. Returns (night / noon, ok)."""
    if noon is None or night is None or noon['luma'] <= 0:
        return None, False
    return night['luma'] / noon['luma'], night['luma'] <= noon['luma']


TOD_ORDER = ('dawn', 'noon', 'dusk', 'lastlight', 'night')  # request IT8d-4: all five of PeopleLab.Gear.cs's GearTimes
# (fraction-ascending day-cycle order: dawn .23 -> noon .50 -> dusk .77 -> lastlight .85 -> night .00 wraps to the next
# dawn), not the C# side's declaration order, so the sheet reads left to right as a day. Was ('noon', 'dusk', 'night')
# before IT8d-4 widened PeopleLab.Weapons.cs's SliceTimes to read GearTimes itself.
TOD_VIEWS = ('eye8', 'game14')


def _tod_tiers(items):
    """The tiers the time-of-day rows were drawn at, highest first (today T4 only; request H7-1 item 2 adds T1)."""
    return sorted({i.rec.get('tier') for i in items.values() if i.rec.get('group') == 'tod'}, key=lambda t: -(t or 0))


def _tod_sheet(shot, cls, items, frame_sq, banner, md, problems, written, tier=4, frame_fp=None):
    """N25's strip, widened to all five GearTimes hours by IT8d-4: the item of `tier` at dawn, noon, dusk, last light and
    night (columns) at every rung its rows were shot at (rows; eye8 and game14 today), one crop per row shared by the
    hours, each row beside its numbers: the lights the lab printed (ground, sheen), the item's own luma and saturation,
    body and rim, and its contrast against the ground. The glow (D195) and a contrast under the floor (WE/2 item 1) are
    problems; the dusk saturation is a number for the reviewer's eye (rule 2).
    WHY PER TIER: request P1-2-1 asks T1 against T4 by the hour; the rows are keyed by tier, so a T1 hour row never
    overwrites a T4 one, and each tier draws its own sheet."""
    tod = {i.rec.get('time'): i for i in items.values() if i.rec.get('group') == 'tod' and i.rec.get('tier') == tier}
    title = 'the time-of-day strip, T%s at dawn / noon / dusk / last light / night (review-2 note N25, widened IT8d-4; D195, rule 2)' % tier
    if not tod:
        md += ['- %s: none drawn in this run.' % title, '']
        return
    missing = [t for t in TOD_ORDER if t not in tod]
    if missing:
        problems.append('slice-held: the time-of-day strip lacks %s' % ', '.join(missing))
    hours = [tod[t] for t in TOD_ORDER if t in tod]
    views = [v for v in VIEWS if all(v in (it.rec.get('shots') or TOD_VIEWS) for it in hours)] or list(TOD_VIEWS)
    md += ['### The time-of-day strip (N25), T%s' % tier, '',
           '| view | hour | ground light | sheen light | item luma | item sat | rim luma | rim sat | contrast (floor %.2f) |' % NIGHT_CONTRAST,
           '|---|---|---|---|---|---|---|---|---|']
    sheet_rows = []
    for v in views:
        box = _crop_for(hours, v, frame_fp if (v == 'fp42' and frame_fp) else frame_sq, 0.30)
        tiles, text, lit = [], [], {}
        for it in hours:
            t = it.rec['time']
            light = it.rec.get('light') or {}
            g, s = light.get('ground'), light.get('sheen')
            fmt_rgb = lambda c: ' '.join('%.3f' % x for x in c) if isinstance(c, list) else (c or 'n/a')
            m = item_light(it.path(v), it.mask(v))
            lit[t] = m
            # Request WE/2 item 1: the readability the glow check never measured, per hour and rung. A flag, never a
            # gate (D187): the look itself is the finish board's (PROPOSAL Drill 5); Drill 3 reads game14 at night.
            con = night_contrast(it.path(v), it.mask(v))
            if con is None or con < NIGHT_CONTRAST:
                problems.append('slice-held: %s T%s at %s %s: contrast against the ground %s, under the %.2f floor (WE/2 item 1%s)'
                                % (cls, tier, v, t, bs.fmt(con, 2), NIGHT_CONTRAST,
                                   '; Drill 3 reads this one' if (v, t, tier) == ('game14', 'night', 4) else ''))
            md += ['| %s | %s | %s | %s | %s | %s | %s | %s | %s %s |' % (
                v, t, fmt_rgb(g), fmt_rgb(s), *(bs.fmt(m[k], 2) if m else 'n/a' for k in ('luma', 'sat', 'rimLuma', 'rimSat')),
                bs.fmt(con, 2), 'ok' if con is not None and con >= NIGHT_CONTRAST else 'FLAG')]
            text.append('%s (fraction %s): ground %s; sheen %s' % (t, it.rec.get('fraction'), fmt_rgb(g), fmt_rgb(s)))
            text.append('    item luma %s sat %s; rim luma %s sat %s; contrast %s' % (
                tuple(bs.fmt(m[k], 2) if m else 'n/a' for k in ('luma', 'sat', 'rimLuma', 'rimSat')) + (bs.fmt(con, 2),)))
            tiles.append(_crop_tile(it.path(v), box, (TILE * 2, TILE), '%s %s' % (v, t)))
        ratio, ok = check_glow(lit.get('noon'), lit.get('night'))
        text.append('night / noon item luma %s %s' % (bs.fmt(ratio, 3), 'ok (no glow)' if ok else 'GLOWS (D195)'))
        if not ok:
            problems.append('slice-held: D195 %s at %s: the T4 item at night is %s x its noon luma (it must never glow at night)'
                            % (cls, v, bs.fmt(ratio, 3)))
        h = max(t_.height for t_ in tiles)
        sheet_rows.append(bs._row([_sentence_panel('%s  T%s at %s' % (cls, tier, v), '\n'.join(text), h)] + tiles))
    name = 'slice_held_%s_tod.png' % cls if tier == 4 else 'slice_held_%s_tod_t%s.png' % (cls, tier)
    bs._stack(sheet_rows, (banner + chr(10) if banner else '') + 'slice-held: %s; columns %s' % (title, ', '.join(
        i.rec['time'] for i in hours))).save(os.path.join(shot, name))
    written.append(name)
    md += ['', '- %s: `%s`' % (title, name), '']


def _drill3_row(cls, form, by_t, problems):
    """One Drill 3 row for a form at style 0 (by_t: tier -> _Item): every reading beside its verdict, and a problem line
    for each miss (a measurement, D187: the row is printed whatever it reads)."""
    t1, t4 = by_t[1], by_t[4]
    cells = []
    fine = []
    for v in FINE_VIEWS:
        r, good = check_fine(measure(t1.mask(v), t1.proj(v)), measure(t4.mask(v), t4.proj(v)))
        fine.append('%s %s' % (bs.fmt(r), 'ok' if good else 'FLAG'))
        if not good:
            problems.append('slice-held: Drill 3 %s/%s: area T4/T1 %s at %s (cap %.2f)' % (cls, form, bs.fmt(r), v, FINE_AREA_CAP))
    cells.append(' / '.join(fine))
    r, good = check_length(t1.rec.get('length'), t4.rec.get('length'))
    cells.append('%s (%s -> %s) %s' % (bs.fmt(r), t1.rec.get('length'), t4.rec.get('length'), 'ok' if good else 'FLAG'))
    if not good:
        problems.append('slice-held: Drill 3 %s/%s: length T4/T1 %s outside %.2f-%.2f' % (cls, form, bs.fmt(r), *LENGTH_BAND))
    f1 = film_reading(t1.path('near'), t1.mask('near'), t1.proj('near'))
    f4 = film_reading(t4.path('near'), t4.mask('near'), t4.proj('near'))
    hue, step, good = check_film(f1, f4)
    cells.append('%s / %s (T1 hue %s chroma %s, T4 chroma %s) %s' % (
        bs.fmt(hue, 1), bs.fmt(step, 2), bs.fmt(f1 and f1['hue'], 1), bs.fmt(f1 and f1['chroma'], 2),
        bs.fmt(f4 and f4['chroma'], 2), 'ok' if good else 'FLAG'))
    if not good:
        problems.append('slice-held: Drill 3 %s/%s: no blue-ish temper film at near (T4 hue %s, chroma step %s; needs hue %d-%d and step >= %.0f)'
                        % (cls, form, bs.fmt(hue, 1), bs.fmt(step, 2), FILM_HUE[0], FILM_HUE[1], FILM_CHROMA_STEP))
    g1 = glimmer_reading(t1.path('near'), t1.mask('near'), t1.proj('near'))
    g4 = glimmer_reading(t4.path('near'), t4.mask('near'), t4.proj('near'))
    good = check_glimmer(g1, g4)
    cells.append('%s -> %s %s' % (bs.fmt(g1, 3), bs.fmt(g4, 3), 'ok' if good else 'FLAG'))
    if not good:
        problems.append('slice-held: Drill 3 %s/%s: no edge glimmer line at near (edge p95 / interior median T1 %s, T4 %s)'
                        % (cls, form, bs.fmt(g1, 3), bs.fmt(g4, 3)))
    spreads = [value_spread(by_t[t].path('near'), by_t[t].mask('near')) for t in (1, 2, 3, 4)]
    good = spreads[3] is not None and spreads[3] >= VALUE_SPREAD
    cells.append('%s %s' % (', '.join(bs.fmt(s, 1) for s in spreads), 'ok' if good else 'FLAG'))
    if not good:
        problems.append('slice-held: Drill 3 %s/%s: the T4 value spread at near is %s (L* p95-p5, at least %.0f)'
                        % (cls, form, bs.fmt(spreads[3], 1), VALUE_SPREAD))
    return '| %s | %s |' % (form, ' | '.join(cells))


def _hilt_section(shot, cls, items, frame_sq, frame_fp, banner, md, problems, written):
    """H7's hilt read: at near and fp42, the two sign words' differing share inside the stamp region per tier (T2-T4 at
    least T1's), with a crop sheet of the stamp per tier and word at both rungs (shown beside SC-WE2's c1 crops on the
    checkpoint page). The cartouche frame's seat on its stamp is the geometric test's (HeldRepresentativesTests
    .TheCartoucheFrameSitsOnItsStamp); a stamp that is not drawn at all reads a share of 0 here."""
    signs = {}
    for it in items.values():
        if it.rec.get('group') == 'sign':
            signs[(it.rec.get('sign'), it.rec.get('tier'))] = it
    words = sorted({w for w, _ in signs})
    md += ['### The hilt reads (H7): the two sign words inside the stamp region', '']
    if len(words) != 2 or not all((w, t) in signs for w in words for t in (1, 2, 3, 4)):
        problems.append('slice-held: the hilt read needs two sign words at T1-T4 (has %s)' % sorted(signs))
        md += ['- not read: the sign rows are incomplete.', '']
        return
    md += ['| rung | words | region px | share differing T1, T2, T3, T4 | verdict (T2-T4 >= T1) |', '|---|---|---|---|---|']
    rows = []
    windows = []
    for v in ('near', 'fp42'):
        pairs, boxes = [], []
        for t in (1, 2, 3, 4):
            c, j = signs[(words[0], t)], signs[(words[1], t)]
            mc, mj = c.mask(v), j.mask(v)
            m = None
            if mc is not None and mj is not None:
                # Each word's own record places its own stamp; the two windows are joined (they agree when the words
                # share the chassis, as every sign row does today), so neither word is measured off its own place.
                wc, dc = sign_window(mc.shape, c.proj(v), c.rec)
                wj, dj = sign_window(mj.shape, j.proj(v), j.rec)
                if wc is None or wj is None:
                    # Loud, never a default window: the tier reads as unread, so the verdict below FLAGs it too.
                    problems.append("slice-held: hilt (H7) %s %s T%d at %s: the stamp's window cannot be read from the "
                                    "record (%s); this tier's hilt is not read" % (cls, c.rec.get('form'), t, v,
                                                                              dc if wc is None else dj))
                else:
                    m = (mc | mj) & (wc | wj)
                    windows.append('| %s | T%d | %s |' % (v, t, dc if dc == dj else '%s; and %s' % (dc, dj)))
            pairs.append((_rgb(c.path(v)), _rgb(j.path(v)), m))
        shares, n = sign_shares(pairs)
        bad, good = check_signs(shares)
        # A T1 that shows no difference at all makes "at least T1's share" vacuous: said as such, never as a pass.
        vacuous = good and shares[0] is not None and shares[0] <= 0.0
        verdict = 'VACUOUS (the words differ at no pixel at T1)' if vacuous else ('ok' if good else 'FLAG %s' % ' '.join(bad or ['T1 unread']))
        md += ['| %s | %s | %d | %s | %s |' % (v, ' / '.join(words), n, ', '.join(bs.fmt(s, 3) for s in shares), verdict)]
        if vacuous:
            problems.append('slice-held: hilt (H7) %s at %s: the two sign words differ at no pixel at T1 (shares %s): the stamp does not read at this rung'
                            % (cls, v, ', '.join(bs.fmt(s, 3) for s in shares)))
        if not good:
            problems.append('slice-held: hilt (H7) %s at %s: the sign words differ inside the stamp region by %s at T1-T4; %s below T1'
                            % (cls, v, ', '.join(bs.fmt(s, 3) for s in shares), ', '.join(bad or ['T1 unread'])))
        # The crop: about the stamp region (the union of the differing pixels), 3x its size, one box per rung.
        diff_union = None
        for c, j, m in pairs:
            if c is not None and j is not None and m is not None:
                d = (np.abs(c - j).max(axis=2) > SIGN_DIFF / 255.0) & m
                diff_union = d if diff_union is None else (diff_union | d)
        frame = frame_fp if v == 'fp42' else frame_sq
        if diff_union is not None and diff_union.any():
            ys, xs = np.nonzero(diff_union)
            half = int(max(xs.max() - xs.min(), ys.max() - ys.min(), 24) * 1.5)
            box = _box_about([[xs.min(), ys.min()], [xs.max(), ys.max()]], half, half, frame)
        else:
            box = (0, 0, frame[0], frame[1])
        for w in words:
            tiles = [_crop_tile(signs[(w, t)].path(v), box, (TILE, TILE), '%s %s T%d' % (v, w, t)) for t in (1, 2, 3, 4)]
            rows.append(bs._row([_sentence_panel('%s  %s at %s' % (cls, w, v), 'share differing (both words) T1-T4: %s'
                                                 % ', '.join(bs.fmt(s, 3) for s in shares), TILE + 14)] + tiles))
    name = 'slice_held_%s_hilt.png' % cls
    bs._stack(rows, (banner + chr(10) if banner else '') + 'slice-held: the hilt read (H7): each sign word at T1-T4, the '
              'stamp region cropped at near and fp42 (one box per rung)').save(os.path.join(shot, name))
    written.append(name)
    md += ['', '- the hilt crops: `%s`' % name, '']
    # The window each tier was measured in, as read from its record (review rv-S2.H7 finding 1): the audit trail that the
    # pixels judged are the stamp's, for this class and every class after it.
    md += ['The stamp windows (read from each sign record):', '', '| rung | tier | window |', '|---|---|---|'] + windows + ['']


def run_slice_held(shot, raw, md, problems):
    root = os.path.join(shot, SET)
    stage_path = os.path.join(root, 'stage.json')
    md += ['## Held slice (WE2h; spec 12.1, CP1 picture 9)', '']
    if not os.path.exists(stage_path):
        problems.append('slice-held: no %s (the stage did not run)' % stage_path)
        return
    stage = json.load(open(stage_path, encoding='utf-8'))
    rows = stage.get('rows', {})
    builder = stage.get('builder', '?')
    standin = not builder.startswith('HeldBuilder')
    banner = None
    if standin:
        banner = ('STAND-IN MESH: HeldBuilder (WE2a) is not in this tree; parts only, no modules, INK, sign or finish '
                  'channels. SC-WE2 re-captures this set on the merged builder.')
        md += ['**%s**' % banner, '']
    md += ['Class `%s`; builder `%s`; %d items; grip lead %s tiles; grammar v%s.' % (
        stage.get('class'), builder, len(rows), stage.get('gripLead'), stage.get('grammar')), '']
    for n in stage.get('notes', []):
        md += ['- note: %s' % n]
    md += ['']
    items = {rid: _Item(root, rid, r) for rid, r in rows.items()}
    for it in items.values():
        for e in it.rec.get('errors', []):
            problems.append('slice-held: %s: %s' % (it.id, e))
    frame_sq = (stage.get('px', 1080), stage.get('px', 1080))
    frame_fp = (stage.get('itemPxW', 1920), stage.get('px', 1080))
    written = []

    def frame_of(view):
        return frame_fp if view == 'fp42' else frame_sq

    def strip_rows(group_items, title):
        """One row per item: the sentence, then each view's colour crop (one crop per column, shared), then the
        opened distance masks."""
        # The pad covers the pommel behind the grip (the grip-to-tip points span only the business end and the hilt's
        # front): 0.22 tiles at the close rungs, more at the far ones so the opened masks keep a margin.
        crops = {v: _crop_for(group_items, v, frame_of(v), 0.22 if v in ('near', 'fp42') else 0.30) for v in VIEWS}
        out = []
        for it in group_items:
            r = it.rec
            tiles = []
            for v in VIEWS:
                size = (TILE * 2, TILE) if v in ('near', 'eye8') else (TILE, TILE)
                tiles.append(_crop_tile(it.path(v), crops[v], size, '%s T%s' % (v, r.get('tier'))))
            for v in DISTANCE_VIEWS:
                m = it.mask(v, opened=True)
                tiles.append(_mask_crop_tile(m, crops[v], (TILE, TILE), '%s opened T%s' % (v, r.get('tier')))
                             if m is not None else _crop_tile(None, None, (TILE, TILE), v))
            h = max(t.height for t in tiles)
            label = '%s  T%s  %s  style %s%s' % (r.get('class'), r.get('tier'), r.get('form'), r.get('style'),
                                                  ('  sign ' + r['sign']) if r.get('sign') else '')
            out.append(bs._row([_sentence_panel(label, r.get('sentence'), h)] + tiles))
        return out

    cls = stage.get('class')
    strips = {}
    for rid, it in items.items():
        if it.rec.get('group') == 'strip':
            strips.setdefault((it.rec['form'], it.rec['style']), []).append(it)
    table = ['| form | style | T4/T1 area / perp (eye14 opened) | T4/T1 area / perp (near) | turnings T1-T4 (near) | '
             'tip angle T1-T4 (near) | bracket T2/T3 xor/floor, game14; eye14 | signature IoU T1/T4 eye14 / game14 |',
             '|---|---|---|---|---|---|---|---|']
    # D135: a `thin` class (sword_1h) cannot carry the bracket at play distance without mass, so its bracket is a flag
    # (O36); an `outline` class's bracket is a gate. The stage records the class row's own word.
    thin = stage.get('distance', 'thin') != 'outline'
    drill3 = []
    for (form, style), group in sorted(strips.items()):
        group.sort(key=lambda i: i.rec['tier'])
        name = 'slice_held_%s_%s_s%s.png' % (cls, form, style)
        bs._stack(strip_rows(group, form), (banner + chr(10) if banner else '') +
                  'slice-held: %s / %s, style %s, T1-T4; columns near (1.6 tiles), eye8, fp42 (V), '
                  'game14, eye14, then the opened distance masks; one crop per column, shared by the tiers; grip on one point'
                  % (cls, form, style)).save(os.path.join(shot, name))
        written.append(name)
        by_t = {i.rec['tier']: i for i in group}
        if not all(t in by_t for t in (1, 2, 3, 4)):
            problems.append('slice-held: %s/%s s%s lacks a tier (has %s)' % (cls, form, style, sorted(by_t)))
            continue
        cells = {}
        m1 = measure(by_t[1].mask('eye14', True), by_t[1].proj('eye14'))
        m4 = measure(by_t[4].mask('eye14', True), by_t[4].proj('eye14'))
        ra, rp, ok = check_bulk(m1, m4)
        cells['bulk'] = '%s / %s %s' % (bs.fmt(ra), bs.fmt(rp), 'ok' if ok else 'FLAG')
        if not ok:
            problems.append('slice-held: T64 (flag until WE8) %s/%s s%s: area T4/T1 %s (cap %.2f), perp T4/T1 %s (cap %.2f) at eye14 opened'
                            % (cls, form, style, bs.fmt(ra), AREA_CAP, bs.fmt(rp), PERP_CAP))
        n1 = measure(by_t[1].mask('near'), by_t[1].proj('near'))
        n4 = measure(by_t[4].mask('near'), by_t[4].proj('near'))
        na, np_, _ = check_bulk(n1, n4)
        cells['near'] = '%s / %s' % (bs.fmt(na), bs.fmt(np_))
        turns = [turning_count(by_t[t].mask('near'), by_t[t].proj('near')) for t in (1, 2, 3, 4)]
        cells['turns'] = ', '.join(str(t) for t in turns)
        if None not in turns and turns[3] <= turns[0]:
            problems.append('slice-held: %s/%s s%s: the T4 outline turns no more than T1 (%s): tier elaborates nothing at the near rung'
                            % (cls, form, style, cells['turns']))
        # Request WE/2 item 2: every step must rise, not only T4 against T1 (a flat T2 -> T3 step is a tier that adds no
        # outline elaboration at the near rung). A flag, not a gate.
        flat = check_steps(turns)
        if flat:
            cells['turns'] += ' FLAG %s' % ' '.join(flat)
            problems.append('slice-held: %s/%s s%s: the turning count does not rise at %s (%s; WE/2 item 2)'
                            % (cls, form, style, ', '.join(flat), ', '.join(str(t) for t in turns)))
        angles = [tip_angle(by_t[t].mask('near'), by_t[t].proj('near')) for t in (1, 2, 3, 4)]
        ratio, tip_ok = check_tips(angles)
        cells['tips'] = '%s (T4/T1 %s) %s' % (', '.join(bs.fmt(a, 1) for a in angles), bs.fmt(ratio), 'ok' if tip_ok else 'FLAG')
        if not tip_ok:
            problems.append('slice-held: T66 (sheet reading) %s/%s s%s: tip angles %s, T4/T1 %s (must fall each step, T4 <= %.1f x T1)'
                            % (cls, form, style, ', '.join(bs.fmt(a, 1) for a in angles), bs.fmt(ratio), TIP_FALL))
        br = []
        for v in DISTANCE_VIEWS:
            b2, b3 = by_t[2].mask(v, True), by_t[3].mask(v, True)
            ppt = (by_t[2].proj(v) or {}).get('pxPerTile')
            if b2 is None or b3 is None or not ppt:
                br.append('n/a')
                continue
            x, floor, good = check_bracket(b2, b3, ppt)
            br.append('%s/%s %s' % (bs.fmt(x, 4), bs.fmt(floor, 4), 'ok' if good else ('flag (thin, O36)' if thin else 'FAIL')))
            if not good and not thin:
                problems.append('slice-held: T71 bracket %s/%s s%s at %s: opened XOR T2/T3 %s tiles^2 under the floor %s (an outline class)'
                                % (cls, form, style, v, bs.fmt(x, 4), bs.fmt(floor, 4)))
        cells['bracket'] = '; '.join(br)
        sig = []
        for v in ('eye14', 'game14'):
            b1, b4 = by_t[1].mask(v, True), by_t[4].mask(v, True)
            if b1 is None or b4 is None:
                sig.append('n/a')
                continue
            val, good = check_signature(b1, b4)
            sig.append('%s %s' % (bs.fmt(val), 'ok' if good else 'FLAG'))
            if not good and v == 'eye14':
                problems.append('slice-held: T71 signature %s/%s s%s at eye14: outline-band IoU T1/T4 %s (must be < %.2f)'
                                % (cls, form, style, bs.fmt(val), SIGNATURE_IOU))
        cells['sig'] = ' / '.join(sig)
        table.append('| %s | %s | %s | %s | %s | %s | %s | %s |' % (form, style, cells['bulk'], cells['near'], cells['turns'],
                                                                     cells['tips'], cells['bracket'], cells['sig']))
        if style == 0:
            drill3.append(_drill3_row(cls, form, by_t, problems))
        # The T1/T4 overlay, per form at style 0 (CP1 picture 9: "the T1/T4 overlay with its area and extent numbers").
        if style == 0:
            tiles = []
            for v in ('near', 'eye8', 'eye14', 'game14'):
                b1, b4 = by_t[1].mask(v, v in DISTANCE_VIEWS), by_t[4].mask(v, v in DISTANCE_VIEWS)
                if b1 is None or b4 is None:
                    continue
                box = _crop_for([by_t[1], by_t[4]], v, frame_sq, 0.22 if v == 'near' else 0.30)
                q1, q4 = measure(b1, by_t[1].proj(v)), measure(b4, by_t[4].proj(v))
                a_, p_, _ = check_bulk(q1, q4)
                tiles.append(_overlay_tile(b1, b4, box, (TILE * 2 if v == 'near' else TILE, TILE),
                                           '%s area x%s perp x%s' % (v, bs.fmt(a_, 2), bs.fmt(p_, 2))))
            if tiles:
                oname = 'slice_held_%s_%s_overlay.png' % (cls, form)
                bs._stack([bs._row(tiles)], 'slice-held: %s / %s T1 (cyan) against T4 (amber), registered by the grip; '
                          'T64 caps: area <= %.2f, perp <= %.2f (eye14 opened)' % (cls, form, AREA_CAP, PERP_CAP)).save(os.path.join(shot, oname))
                written.append(oname)
    md += ['### Tier strips: the caps and reads (spec 3.9.11.6; every number a measurement, D187)', ''] + table + ['']
    md += ['`thin` class: the bracket is printed as a flag (O36); T64 is a flag until WE8 calibrates it; the turning count '
           'is the outline\'s slope reversals at the near rung (hysteresis %.1f px).' % TURN_HYST_PX, '']
    md += ['### Drill 3: T4 against T1 by finish and small effects, at the same size (PLAN H7; every form, style 0)', '',
           '| form | area T4/T1 near / eye8 (cap %.2f) | length T4/T1 (%.2f-%.2f) | film: T4 hue / chroma step (hue %d-%d, step >= %.0f) | '
           'glimmer: edge p95 / interior median T1 -> T4 (>= %.2f and T1 + %.2f) | value spread L* p95-p5 T1 -> T4 (T4 >= %.0f) |'
           % (FINE_AREA_CAP, LENGTH_BAND[0], LENGTH_BAND[1], FILM_HUE[0], FILM_HUE[1], FILM_CHROMA_STEP, GLIMMER_RATIO,
              GLIMMER_STEP, VALUE_SPREAD),
           '|---|---|---|---|---|---|'] + drill3 + ['',
           'Read on the near captures (1.6 tiles, about 600 px per tile) at noon through the real people shader; the blade is '
           'the mask between %.2f and %.2f of the far end from the grip. The guard faces, the arm taper, the ornament lint '
           'and the fittings\' roles are the probe\'s `people held-drill3` lines.' % BLADE_SPAN, '']

    for group, title, fname in (('o37', 'O37: the T4 signature candidates, each drawn as the winner', 'o37'),
                                ('sign', 'the sign words, T1-T4 (the stamp: punched line, ring, relief frame, bright cut)', 'signs'),
                                ('rep', "WE2b's representatives at T1 and T4", 'reps')):
        g = sorted([i for i in items.values() if i.rec.get('group') == group], key=lambda i: i.id)
        if not g:
            md += ['- %s: none drawn in this run.' % title]
            continue
        name = 'slice_held_%s_%s.png' % (cls, fname)
        if group == 'o37':
            for it in g:
                it.rec = dict(it.rec, sentence='candidate %s: %s\n%s' % (it.rec.get('candidate'), ' '.join(it.rec.get('kinds', [])),
                                                                         it.rec.get('sentence') or ''))
        sheet_rows = strip_rows(g, title)
        if group == 'o37' and len(g) < 2:
            # O37 compares TWO candidates; a class row with one draws a loud MISSING row in the second's place (D21: a
            # miss is loud), so the CP1 page can never show one candidate as if it were the comparison.
            missing = [n for n in stage.get('notes', []) if n.startswith('O37')]
            text = missing[0] if missing else 'candidate 2: not declared by the class row'
            tiles = [_crop_tile(None, None, (TILE * 2 if v in ('near', 'eye8') else TILE, TILE), v) for v in VIEWS]
            sheet_rows.append(bs._row([_sentence_panel('candidate 2: MISSING', text, TILE + 14)] + tiles))
            problems.append('slice-held: %s' % text)
        bs._stack(sheet_rows, (banner + chr(10) if banner else '') + 'slice-held: %s' % title).save(os.path.join(shot, name))
        written.append(name)
        md += ['- %s: `%s` (%d items)' % (title, name, len(g))]
    md += ['']
    _hilt_section(shot, cls, items, frame_sq, frame_fp, banner, md, problems, written)
    for tier in _tod_tiers(items) or [4]:
        _tod_sheet(shot, cls, items, frame_sq, banner, md, problems, written, tier=tier, frame_fp=frame_fp)

    figs = {k: v for k, v in raw.get('figures', {}).items() if v.get('set') == SET}
    if figs:
        tiles_rows = []
        for fid, f in sorted(figs.items()):
            p = os.path.join(shot, SET, fid, 'fp42.png')
            # About the grip the figure machinery projected (F1b's record): the item rises from the hand toward the frame's
            # centre, so a square of the frame's height left of and above the grip holds the business end and the guard.
            g = ((f.get('proj') or {}).get('fp42') or {}).get('grip') or [frame_fp[0] * 0.75, frame_fp[1] * 0.81]
            side = frame_fp[1]
            box = _box_about([[g[0] - side * 0.25, g[1] - side * 0.40]], side // 2, side // 2, frame_fp)
            t = _crop_tile(p, box, (TILE * 2, TILE * 2), 'fp42 (the look\'s own held entry)')
            for e in f.get('errors', []):
                problems.append('slice-held: %s: %s' % (fid, e))
            tiles_rows.append(bs._row([_sentence_panel('%s  %s' % (fid, f.get('heldKeyText', '')), f.get('sentence'), t.height), t]))
        name = 'slice_held_%s_figures.png' % cls
        bs._stack(tiles_rows, 'slice-held: held figures through ComposeHeld (a Planoman preview look; the body draws its item from WE5)'
                  ).save(os.path.join(shot, name))
        written.append(name)
        md += ['- held figures through ComposeHeld: `%s` (%d)' % (name, len(figs)), '']
    md += ['Sheets: ' + ', '.join('`%s`' % w for w in written), '']
    print('[people_sheet] slice-held: %d items, %d sheets (builder %s)' % (len(items), len(written), builder))


C.SETS.register(SET, run_slice_held, owner=OWNER)


# ---------------------------------------------------------------------------------------------------
# The self-check fixtures: synthetic swords, broadside, grip at a fixed pixel, axis along +x
# ---------------------------------------------------------------------------------------------------
_SYN_W, _SYN_H, _SYN_PPT = 720, 240, 600.0
_SYN_GRIP = (120.0, 120.0)


def _syn_proj(length=0.80):
    return {'grip': list(_SYN_GRIP), 'tip': [_SYN_GRIP[0] + length * _SYN_PPT, _SYN_GRIP[1]], 'pxPerTile': _SYN_PPT}


def _syn_proj_full(length=0.80):
    """_syn_proj with the keys the stamp's window also reads (dist, frame): broadside, so the window's map is linear."""
    p = _syn_proj(length)
    p.update({'dist': 1.0, 'frame': [_SYN_W, _SYN_H]})
    return p


def _syn_sign_rec(s0, s1, length=0.80):
    """A sign record in HeldGrammar's sentence form for syn_sword: the grip's root anchor at the grip, a guard 0.024
    thick, then a blank of L 0.776 to the far end (so its root lies in [0, 0.024]), the stamp at s s0-s1, R 0.016."""
    return {'length': length, 'sentence': (
        'sword_1h/sword T1 steel one [] sign=crescent style=0 struct=0x00000000\n'
        '  core     grip.round r1 ON point.main: L=0.120 (one) point.hilt@0.000\n'
        '  core     blank.taper r1 ON face.root seat 0.000: L=0.776 (0.78x1.00x1.00) W=0.090 T=0.011 sec=2.6\n'
        '  fittings guard.bar r1 ON point.hilt seat 0.004: L=0.024\n'
        '  sign crescent: stamp(line) OVER face.flat.* on blank s %.2f-%.2f R 0.016' % (s0, s1))}


def _syn_stamp_scene(s_mid, persp):
    """A stamp at s_mid on _syn_sign_rec's blank, at its true place (the blank's root at 0.024), about 1 R off the axis:
    (frame shape, projection record, the stamp's pixels). Broadside: syn_sword's frame. Leaning away: a 1920 x 1080
    lens of focal length 960 with the grip 0.45 tiles out and the axis running up the screen and away, every point
    projected here in 3D (the reader rebuilds the axis from the record alone, so the two never share arithmetic)."""
    a = 0.024 + s_mid * 0.776
    r = 0.016
    if not persp:
        shape = (_SYN_H, _SYN_W)
        cx, cy = _SYN_GRIP[0] + a * _SYN_PPT, _SYN_GRIP[1] - r * _SYN_PPT
        ys, xs = np.mgrid[0:shape[0], 0:shape[1]]
        return shape, _syn_proj_full(), np.hypot(xs - cx, ys - cy) <= r * _SYN_PPT
    f, shape = 960.0, (1080, 1920)
    c = np.array([960.0, 540.0])
    g3 = np.array([0.25, 0.20, 0.45])
    ax = np.array([-0.25, -0.55, 0.80])
    ax /= np.linalg.norm(ax)
    side = np.cross(ax, g3 / np.linalg.norm(g3))
    side /= np.linalg.norm(side)

    def px(q):
        return c + f * q[:2] / q[2]
    centre = g3 + ax * a + side * r
    poly = [tuple(px(centre + r * (math.cos(t) * side + math.sin(t) * ax))) for t in np.linspace(0, 2 * math.pi, 64)]
    img = Image.new('L', (shape[1], shape[0]), 0)
    ImageDraw.Draw(img).polygon(poly, fill=255)
    dist = float(np.linalg.norm(g3))
    proj = {'grip': list(px(g3)), 'tip': list(px(g3 + ax * 0.80)), 'pxPerTile': f / dist, 'dist': dist,
            'frame': [shape[1], shape[0]]}
    return shape, proj, np.asarray(img) > 127


def syn_sword(length=0.80, width=0.090, tip_len=0.16, guard=0.24, guard_t=0.024, finials=0, waist=0.0, lunate=0.0):
    """A broadside sword mask in tiles: a grip, a guard bar of span `guard` (with `finials` beads at its ends and
    `lunate` horns curving toward the tip), a blade of `width` with an optional `waist` (a fraction of the width taken
    in at mid-blade) and a point of `tip_len`. Drawn at 4x supersampling and thresholded at a half (CBS 9.2's mask)."""
    ss = 4
    img = Image.new('L', (_SYN_W * ss, _SYN_H * ss), 0)
    d = ImageDraw.Draw(img)

    def P(x, y):
        return ((_SYN_GRIP[0] + x * _SYN_PPT) * ss, (_SYN_GRIP[1] - y * _SYN_PPT) * ss)
    d.rectangle([P(-0.12, 0.017), P(0.0, -0.017)], fill=255)                                       # grip
    d.ellipse([P(-0.16, 0.03), P(-0.10, -0.03)], fill=255)                                         # pommel
    d.rectangle([P(0.0, guard / 2), P(guard_t, -guard / 2)], fill=255)                            # guard
    for s in (1, -1):
        for k in range(finials):
            cy = s * (guard / 2 - 0.004 * k)
            d.ellipse([P(-0.008 + 0.012 * k, cy + 0.010), P(0.012 + 0.012 * k, cy - 0.010)], fill=255)
        if lunate > 0:
            d.polygon([P(0.0, s * guard / 2), P(lunate, s * (guard / 2 + 0.02)), P(lunate, s * (guard / 2 - 0.012)),
                       P(guard_t, s * (guard / 2 - 0.02))], fill=255)
    root = guard_t
    body = length - tip_len
    hw = width / 2
    mid = root + (body - root) / 2
    pts = [P(root, hw), P(mid, hw * (1 - waist)), P(body, hw), P(length, 0.002), P(length, -0.002), P(body, -hw),
           P(mid, -hw * (1 - waist)), P(root, -hw)]
    d.polygon(pts, fill=255)
    a = np.asarray(img, dtype=np.float64) / 255.0
    return a.reshape(_SYN_H, ss, _SYN_W, ss).mean(axis=(1, 3)) >= 0.5


def _held_fixtures(report, lines):
    """Each slice metric on known-bad synthetic swords (must FAIL) beside a control (must PASS). Returns ok."""
    ok_before = [True]
    start = len(lines)
    pj = _syn_proj()
    t1 = syn_sword()
    # 1. T64: a T4 that only grows (the owner: "not larger or bulkier") - the blade 1.30x wider, everything else T1's.
    fat = syn_sword(width=0.090 * 1.30, guard=0.24 * 1.30)
    ra, rp, good = check_bulk(measure(t1, pj), measure(fat, pj))
    report('held T64: a T4 that only widens (x1.30)', True, ra, good, 'area<=%.2f&perp<=%.2f' % (AREA_CAP, PERP_CAP))
    longer = syn_sword(length=0.80 * 1.04, tip_len=0.20, finials=2)
    ra, rp, good = check_bulk(measure(t1, pj), measure(longer, _syn_proj(0.80 * 1.04)))
    report('  control: a T4 4% longer, finer point, finials', False, ra, good, 'area<=%.2f&perp<=%.2f' % (AREA_CAP, PERP_CAP))
    # 2. T66: the tip does not sharpen (every tier the same point).
    same = [tip_angle(syn_sword(), pj) for _ in range(4)]
    r_, good = check_tips(same)
    report('held T66: a point that never sharpens', True, r_, good, 'falls&T4<=%.1fxT1' % TIP_FALL)
    sharp = [tip_angle(syn_sword(tip_len=tl), pj) for tl in (0.10, 0.14, 0.19, 0.26)]
    r_, good = check_tips(sharp)
    report('  control: a point that lengthens each tier', False, r_, good, 'falls&T4<=%.1fxT1' % TIP_FALL)
    # 3. T71 bracket: T3 identical to T2 at play distance (the outline class's bracket must change the dominant mass).
    small = lambda b: C.open2x2(b[::11, ::11])   # about eye14's scale (600 / 11 = 55 px per tile)
    ppt14 = _SYN_PPT / 11.0
    t2 = syn_sword(tip_len=0.14)
    x, floor, good = check_bracket(small(t2), small(t2), ppt14)
    report('held T71 bracket: T3 == T2 at play distance', True, x, good, 'xor>=min(%.3f,0.1A)' % BRACKET_FLOOR)
    t3 = syn_sword(tip_len=0.14, lunate=0.06, waist=0.25, guard=0.27)
    x, floor, good = check_bracket(small(t2), small(t3), ppt14)
    report('  control: T3 with lunate horns and a waisted blade', False, x, good, 'xor>=min(%.3f,0.1A)' % BRACKET_FLOOR)
    # 4. T71 signature: T4 identical to T1.
    v, good = check_signature(small(t1), small(t1))
    report('held T71 signature: T4 == T1', True, v, good, 'IoU<%.2f' % SIGNATURE_IOU)
    t4 = syn_sword(length=0.84, tip_len=0.26, lunate=0.07, waist=0.3, guard=0.27)
    v, good = check_signature(small(t1), small(t4))
    report('  control: T4 with a lunate guard and a waisted blade', False, v, good, 'IoU<%.2f' % SIGNATURE_IOU)
    # 5. The turning count: a T4 whose outline turns no more than T1's elaborates nothing.
    c1, c4 = turning_count(t1, pj), turning_count(syn_sword(), pj)
    report('held turnings: T4 with T1\'s outline', True, c4, c4 is not None and c1 is not None and c4 > c1, 'T4>T1(%s)' % c1)
    c4 = turning_count(syn_sword(finials=2, lunate=0.05, waist=0.25), pj)
    report('  control: T4 with finials, horns and a waist', False, c4, c4 is not None and c1 is not None and c4 > c1, 'T4>T1(%s)' % c1)
    # 6. N25's glow reading (D195), measured through item_light on real pictures written to a temp file, so a reading
    #    that stopped looking at the item's pixels (a constant, the whole frame) is caught too: the sword is drawn over a
    #    dark sky at night; a glowing night sword (brighter than at noon) must FAIL, a dimmer one must PASS.
    import tempfile
    sw = syn_sword()
    tmp = tempfile.mkdtemp(prefix='we2h_glow_')

    def lit(level, sky):
        a = np.full(sw.shape + (3,), sky, dtype=np.uint8)
        a[sw] = (level, level, min(255, level + 20))
        p = os.path.join(tmp, 'syn_%d_%d.png' % (level, sky))
        Image.fromarray(a).save(p)
        return item_light(p, sw)
    noon = lit(140, 200)
    r_, good = check_glow(noon, lit(170, 10))
    report('held N25 glow: a night T4 brighter than at noon', True, r_, good, 'night<=noon')
    r_, good = check_glow(noon, lit(40, 10))
    report('  control: a night T4 lit only by the moonlit world', False, r_, good, 'night<=noon')
    # 7. Request WE/2 item 1: the night contrast against the ground, on real pictures, so a reading of a constant or of
    #    the whole frame is caught. An item at the sky's own value must FAIL; a dark item on a light ground must PASS.
    def flat(level, sky):
        a = np.full(sw.shape + (3,), sky, dtype=np.uint8)
        a[sw] = (level, level, level)
        p = os.path.join(tmp, 'con_%d_%d.png' % (level, sky))
        Image.fromarray(a).save(p)
        return p
    v = night_contrast(flat(40, 40), sw)
    report('held night contrast: an item at the sky\'s value', True, v, v is not None and v >= NIGHT_CONTRAST, '>=%.2f' % NIGHT_CONTRAST)
    v = night_contrast(flat(30, 220), sw)
    report('  control: a dark item on a light ground', False, v, v is not None and v >= NIGHT_CONTRAST, '>=%.2f' % NIGHT_CONTRAST)
    # 8. Request WE/2 item 2: a flat middle step (WE2's merged counts 6, 8, 8, 18) must FAIL; a rise at every step PASS.
    for name, counts, want_fail in (('held turning steps: a flat T2 -> T3 step (6, 8, 8, 18)', (6, 8, 8, 18), True),
                                    ('  control: a rise at every step (6, 8, 10, 18)', (6, 8, 10, 18), False)):
        bad = check_steps(list(counts))
        report(name, want_fail, len(bad), not bad, 'every step rises')
    # 9. Drill 3's same-size cap at a resolved rung: a T4 1.05x wider must FAIL; a T4 2% longer with a finer point PASS.
    wide = syn_sword(width=0.090 * 1.05, guard=0.24 * 1.05)
    r_, good = check_fine(measure(t1, pj), measure(wide, pj))
    report('held Drill 3 area: a T4 1.05x wider', True, r_, good, 'area<=%.2f' % FINE_AREA_CAP)
    finer = syn_sword(length=0.80 * 1.02, tip_len=0.20)
    r_, good = check_fine(measure(t1, pj), measure(finer, _syn_proj(0.80 * 1.02)))
    report('  control: a T4 2% longer, finer point', False, r_, good, 'area<=%.2f' % FINE_AREA_CAP)
    r_, good = check_length(0.80, 0.80 * 1.08)
    report('held Drill 3 length: a T4 8% longer', True, r_, good, '%.2f-%.2f' % LENGTH_BAND)
    r_, good = check_length(0.80, 0.80 * 1.04)
    report('  control: a T4 4% longer', False, r_, good, '%.2f-%.2f' % LENGTH_BAND)

    # 10. Drill 3's colour readings on real pictures of the synthetic sword (blade interior and edge band found by the
    #     item frame), so a reading that stopped looking at the blade is caught.
    def painted(name, body, edge=None, dark_hilt=None):
        a = np.full(sw.shape + (3,), 128, dtype=np.uint8)
        a[sw] = body
        if edge is not None:
            a[sw & ~bs.erode(sw, 2)] = edge
        if dark_hilt is not None:
            hilt = np.zeros_like(sw)
            hilt[:, :int(_SYN_GRIP[0] + 0.03 * _SYN_PPT)] = True
            a[sw & hilt] = dark_hilt
        p = os.path.join(tmp, 'd3_%s.png' % name)
        Image.fromarray(a).save(p)
        return p
    steel = (96, 110, 124)
    f1 = film_reading(painted('t1', steel), sw, pj)
    hue, step, good = check_film(f1, film_reading(painted('same', steel), sw, pj))
    report('held Drill 3 film: T4 the colour of T1', True, step, good, 'hue %d-%d & step>=%.0f' % (FILM_HUE[0], FILM_HUE[1], FILM_CHROMA_STEP))
    hue, step, good = check_film(f1, film_reading(painted('blued', (70, 105, 165)), sw, pj))
    report('  control: T4 with a blue temper film', False, step, good, 'hue %d-%d & step>=%.0f' % (FILM_HUE[0], FILM_HUE[1], FILM_CHROMA_STEP))
    g1 = glimmer_reading(painted('t1', steel), sw, pj)
    g4 = glimmer_reading(painted('noline', steel), sw, pj)
    report('held Drill 3 glimmer: no edge line', True, g4, check_glimmer(g1, g4), '>=%.2f & T1+%.2f' % (GLIMMER_RATIO, GLIMMER_STEP))
    g4 = glimmer_reading(painted('line', steel, edge=(225, 232, 240)), sw, pj)
    report('  control: a bright edge line', False, g4, check_glimmer(g1, g4), '>=%.2f & T1+%.2f' % (GLIMMER_RATIO, GLIMMER_STEP))
    v = value_spread(painted('grey', steel), sw)
    report('held Drill 3 value spread: one flat steel', True, v, v is not None and v >= VALUE_SPREAD, '>=%.0f' % VALUE_SPREAD)
    v = value_spread(painted('spread', steel, edge=(235, 238, 242), dark_hilt=(18, 16, 14)), sw)
    report('  control: a dark hilt, a bright edge', False, v, v is not None and v >= VALUE_SPREAD, '>=%.0f' % VALUE_SPREAD)
    # 11. The hilt read: two words drawn alike from T2 on (the tier stamp swallowing them, c1's defect) must FAIL; two
    #     words that stay apart at every tier must PASS. The words are blots at the stamp's place on the sword.
    def word(dx):
        a = np.zeros(sw.shape + (3,))
        a[sw] = 0.4
        a[112:128, 150 + dx:160 + dx] = 0.9
        return a
    m = sw
    alike = [(word(0), word(6), m)] + [(word(0), word(0), m)] * 3
    shares, _ = sign_shares(alike)
    bad, good = check_signs(shares)
    report('held hilt: the words read alike from T2 on', True, shares[1], good, 'T2-T4>=T1')
    apart = [(word(0), word(6), m)] * 4
    shares, _ = sign_shares(apart)
    bad, good = check_signs(shares)
    report('  control: the words apart at every tier', False, shares[1], good, 'T2-T4>=T1')
    # 12. The film's hue band (review rv-S2.H7 finding 5): a red-brown cast that steps the chroma up as far as the blue
    #     film does is NOT a blue-ish temper film and must FAIL on its hue alone.
    hue, step, good = check_film(f1, film_reading(painted('rust', (150, 92, 64)), sw, pj))
    report('held Drill 3 film: a red-brown cast, chroma step >= 4', True, hue, good and step >= FILM_CHROMA_STEP,
           'hue %d-%d & step>=%.0f' % (FILM_HUE[0], FILM_HUE[1], FILM_CHROMA_STEP))
    # 13. The stamp's window is READ from the record (review rv-S2.H7 finding 1): a stamp at a different s (0.40-0.46,
    #     the middle of the blade) must be found inside the window its own record gives, and must lie OUTSIDE the window
    #     a record of the hilt's s 0.02-0.08 gives - both broadside (in-plane) and leaning away from a lens (first
    #     person's perspective, where a linear reading along the screen would put it far off). The stamp is drawn at its
    #     true place, computed here in 3D independently of the reader, and about 1 R off the axis as the shader centres it.
    def found(win, blot):
        return float((win & blot).sum()) / max(int(blot.sum()), 1)
    for name, persp in (('broadside', False), ('first person, leaning away', True)):
        shape, proj3, blot = _syn_stamp_scene(0.43, persp)
        far = _syn_sign_rec(0.40, 0.46)
        win, _ = sign_window(shape, proj3, far)
        share = found(win, blot) if win is not None else 0.0
        report('  control: %s, the stamp at s 0.43 read with its own s' % name, False, share, share >= 0.95, 'held>=0.95')
        win, _ = sign_window(shape, proj3, _syn_sign_rec(0.02, 0.08))
        share = found(win, blot) if win is not None else 0.0
        report('held hilt window: %s, stamp at s 0.43, record says 0.02-0.08' % name, True, share, share >= 0.95, 'held>=0.95')
    # An unreadable place is a None the section reports loudly, never a default window.
    bare = dict(_syn_sign_rec(0.02, 0.08))
    bare['sentence'] = bare['sentence'].replace(' point.hilt@0.000', '')
    win, why = sign_window(sw.shape, _syn_proj_full(), bare)
    lines.append('  %-58s %s  %s' % ('held hilt window: no root anchor in the sentence', 'None (%s)' % why if win is None else 'A WINDOW',
                                     'ok' if win is None else 'BROKEN'))
    ok_before[0] &= win is None
    # 14. The hilt read THROUGH the window (finding 5): the canon hash seeds the pommel's speckle, so it differs between
    #     the two words wherever it is drawn (S2.H7's first run read it as the stamp). Words alike in the stamp from T2 on,
    #     with that speckle only from T2 on, must FAIL through the window; the same case read over the whole mask PASSES
    #     (printed, so the fixture is seen to hinge on the window); words apart in the stamp at every tier must PASS.
    rec = _syn_sign_rec(0.02, 0.08)
    win, _ = sign_window(sw.shape, _syn_proj_full(), rec)
    x0 = int(round(_SYN_GRIP[0] + (0.024 + 0.05 * 0.776) * _SYN_PPT))   # the stamp's centre along, at the blank's root 0.024

    def speckled(dx, seed, speckle):
        a = np.zeros(sw.shape + (3,))
        a[sw] = 0.4
        a[114:126, x0 - 6 + dx:x0 + 2 + dx] = 0.9
        if speckle:
            rows = np.arange(sw.shape[0])[:, None]
            cols = np.arange(sw.shape[1])[None, :]
            a[sw & (cols < int(_SYN_GRIP[0] - 0.10 * _SYN_PPT)) & (((rows * 7 + cols * 3 + seed) % 5) == 0)] = 0.8
        return a
    alike = [(speckled(0, 0, False), speckled(5, 1, False))] + [(speckled(0, 0, True), speckled(0, 1, True))] * 3
    shares, _ = sign_shares([(c, j, sw & win) for c, j in alike])
    bad, good = check_signs(shares)
    report('held hilt (windowed): alike from T2 on, T2-T4 pommel speckle', True, shares[1], good, 'T2-T4>=T1')
    shares, _ = sign_shares([(c, j, sw) for c, j in alike])
    bad, unwindowed = check_signs(shares)
    lines.append('  %-58s %s  %s' % ('  the same case over the whole mask (no window)', 'PASS (the speckle passes it)' if unwindowed else 'FAIL',
                                     'ok' if unwindowed else 'BROKEN (the fixture does not hinge on the window)'))
    ok_before[0] &= unwindowed
    apart = [(speckled(0, 0, True), speckled(5, 1, True), sw & win)] * 4
    shares, _ = sign_shares(apart)
    bad, good = check_signs(shares)
    report('  control: apart at every tier, pommel speckle', False, shares[1], good, 'T2-T4>=T1')
    # The registry claim itself: this module's set is registered under its one name.
    good = SET in C.SETS and C.SETS.owner(SET) == OWNER
    lines.append('  %-58s %s  %s' % ('registry: %s (%s)' % (SET, OWNER), 'registered' if good else 'MISSING', 'ok' if good else 'BROKEN'))
    ok_before[0] &= good
    # ok: every report line this group added says ok (report() itself folds them into the driver's ok).
    return ok_before[0] and all(l.rstrip().endswith('ok') for l in lines[start:])


C.SELF_CHECKS.register('held', _held_fixtures, owner=OWNER)
