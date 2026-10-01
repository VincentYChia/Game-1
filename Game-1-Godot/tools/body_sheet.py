# -*- coding: utf-8 -*-
"""
BodyLab review sheets and silhouette metrics (creature-bodies build spec, section 9.2).

    python body_sheet.py <shot dir>          read BodyLab's captures and metrics_raw.json; write
                                             sheet_<id>.png, metrics.md, blind_mesh.png,
                                             blind_sprite.png and blind_key.json into <shot dir>;
                                             exit code 1 when any 9.2 gating metric fails
    python body_sheet.py --selftest          check the straight-edge metric on synthetic masks
                                             (needs no Godot); exit code 0 = pass

Only PIL and numpy. Every threshold below is the one section 9.2 states before any run, and every
metric is printed even when it fails: a gate that goes quiet on failure is a gate nobody reads.

The capture layout is the one BodyLab writes: <shot>/<id>/<capture>.png per species,
<shot>/_controls/control_cube_<view>.png for the cube control, and one <shot>/metrics_raw.json.
"""
import argparse
import json
import math
import os
import random
import sys
from collections import deque

import numpy as np
from PIL import Image, ImageDraw, ImageFont

# ---------------------------------------------------------------------------------------------------
# The thresholds of section 9.2, stated once. body_sheet never tunes them; if one is wrong the spec
# changes first.
# ---------------------------------------------------------------------------------------------------
STRAIGHT_LIMIT = 0.6          # a point is straight when turn * S / (1.5 k) < 0.6 (D45)
RESAMPLE_PX = 1.5             # contour resampled every 1.5 px of arc
SMOOTH_SIGMA_PX = 0.7         # circular Gaussian along the loop
K_FRACTION = 0.12             # k = max(1, round(0.12 S / 1.5))
SMALL_S_PX = 40.0             # a view with S < 40 px is printed as small and skipped
CUBE_VALID = 0.50             # the cube control must score >= 0.50, else INCONCLUSIVE
PLAN_STRAIGHT = {             # body thresholds by plan; the MISS body is exempt
    'quadruped': 0.20, 'dragon': 0.20, 'blob': 0.20, 'serpent': 0.20, 'floater': 0.20,
    'biped': 0.25, 'multipod6': 0.35, 'multipod8': 0.35,
}
# Falsification gates (section 11 criterion 1, Gate 2): absolute ceiling and the ratio to the body's
# own box control.
FALSIFY = {'golem_stone': (0.25, 0.67), 'wolf_grey': (0.20, 0.67)}
VOID_TRIO = ('void_wraith', 'void_archon', 'entity_primordial')
IOU_VOID = 0.75               # void trio pairwise, at game8 and high14
IOU_OTHER = 0.85              # every other pair, at game8
CONTRAST_MIN = 1.35           # max/min display luma, edge band vs ground ring, per view
CONTRAST_VIEWS = ('game8', 'game14', 'high14')
BAND_PX = 3                   # edge band and ground ring width
HUE_WARN_DEG = 25.0           # hue drift: advisory only
VALUE_WARN = 0.20
HUE_MIN_SAT = 0.15            # hue difference skipped below this saturation on either side
REGION_DE76 = 5.0             # the art's background region grow (4-neighbours, delta E 76 < 5)
SOCKET_PX = 3.0               # every non-ground socket inside the mask within 3 px (768 px views)
GROUND_TOL = 1e-3             # ground sockets on the ground, tiles
APEX_TOL = 1e-3               # APEX at the height of the drawn body's top in the rest pose, tiles
ANCHOR_TOL = 1e-4             # ROOTED anchors on their socket, tiles
READBACK_TOL = 1e-4           # CPU joint globals vs Skeleton3D, tiles

TURN_YAWS = (0, 45, 90, 135, 180, 225, 270, 315)
ATK_FRAMES = ('w050', 'w100', 'u025', 'u050', 'u075', 'r050')
# The views the straight-edge fraction averages over (9.2: the 8 yaws and the game, high and steep
# views). match is masked too, for hue drift only, and is not in this list.
MASK_VIEWS = tuple('turn_%03d' % y for y in TURN_YAWS) + ('game8', 'game14', 'high8', 'high14', 'steep14')


# ---------------------------------------------------------------------------------------------------
# Masks
# ---------------------------------------------------------------------------------------------------
def load_grey(path):
    """A capture as grey 0..1. Masks are white on black, so the mean of RGB is the coverage."""
    img = Image.open(path).convert('RGB')
    return np.asarray(img, dtype=np.float64).mean(axis=2) / 255.0


def load_rgb(path):
    return np.asarray(Image.open(path).convert('RGB'), dtype=np.float64) / 255.0


def srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def load_mask(path):
    """A BodyLab mask capture as COVERAGE 0..1 (9.2's "MSAA-4x mask (grey 0-1)").

    The MSAA resolve averages coverage in the linear HDR buffer, and the tonemap pass then writes
    sRGB-encoded bytes into the viewport texture, so a half-covered pixel is stored as 0.735, not 0.5.
    Read raw, the 0.5 isoline would sit at a linear coverage of 0.21 and S = sqrt(sum) would count every
    edge pixel high. Undoing the encoding restores the coverage the metric is defined on. Only captured
    masks go through here; the selftest's synthetic masks are coverage already."""
    return srgb_to_linear(load_grey(path))


# ---------------------------------------------------------------------------------------------------
# Marching squares: the 0.5 isoline, saddles resolved by the cell mean (9.2)
# ---------------------------------------------------------------------------------------------------
def _contours(grey):
    """Every closed 0.5 isoline of a grey mask, as (N, 2) float arrays of (x, y) pixel coordinates.

    The mask is padded with a zero border so every loop closes. Points are identified by the grid
    edge they lie on, so two neighbouring cells meet on the identical point and the loops link
    exactly, with no distance tolerance to tune."""
    v = np.pad(np.asarray(grey, dtype=np.float64), 1, mode='constant', constant_values=0.0)
    inside = v >= 0.5
    tl, tr = inside[:-1, :-1], inside[:-1, 1:]
    bl, br = inside[1:, :-1], inside[1:, 1:]
    code = tl.astype(np.uint8) * 8 + tr * 4 + br * 2 + bl * 1
    cells = np.argwhere((code != 0) & (code != 15))

    def point(key):
        kind, i, j = key
        if kind == 'h':                       # edge (i, j)-(i, j+1)
            a, b = v[i, j], v[i, j + 1]
            t = (0.5 - a) / (b - a)
            return (j + t - 1.0, i - 1.0)     # undo the pad
        a, b = v[i, j], v[i + 1, j]           # edge (i, j)-(i+1, j)
        t = (0.5 - a) / (b - a)
        return (j - 1.0, i + t - 1.0)

    links = {}

    def link(a, b):
        links.setdefault(a, []).append(b)
        links.setdefault(b, []).append(a)

    for i, j in cells:
        c = code[i, j]
        top, bottom = ('h', i, j), ('h', i + 1, j)
        left, right = ('v', i, j), ('v', i, j + 1)
        crossed = []
        if tl[i, j] != tr[i, j]: crossed.append(top)
        if tr[i, j] != br[i, j]: crossed.append(right)
        if br[i, j] != bl[i, j]: crossed.append(bottom)
        if bl[i, j] != tl[i, j]: crossed.append(left)
        if len(crossed) == 2:
            link(crossed[0], crossed[1])
            continue
        # A saddle: two diagonal corners inside. The cell mean decides whether the inside corners
        # join through the centre (then the segments cut off the OUTSIDE corners) or not.
        centre_in = (v[i, j] + v[i, j + 1] + v[i + 1, j] + v[i + 1, j + 1]) / 4.0 >= 0.5
        if c == 10:                            # tl and br inside
            if centre_in: link(top, right); link(bottom, left)        # around tr, bl (outside)
            else: link(top, left); link(bottom, right)                # around tl, br (inside)
        else:                                  # c == 5: tr and bl inside
            if centre_in: link(top, left); link(bottom, right)        # around tl, br (outside)
            else: link(top, right); link(bottom, left)                # around tr, bl (inside)

    loops, seen = [], set()
    for start in links:
        if start in seen: continue
        loop, prev, cur = [], None, start
        while True:
            seen.add(cur)
            loop.append(point(cur))
            nxt = [n for n in links[cur] if n != prev]
            # Each edge point has exactly two neighbours on a padded mask; the second of a pair of
            # identical neighbours (a 2-cell loop) is still the way on.
            step = nxt[0] if nxt else links[cur][0]
            prev, cur = cur, step
            if cur == start: break
            if cur in seen: break
        if len(loop) >= 3:
            loops.append(np.array(loop, dtype=np.float64))
    return loops


def _loop_length(p):
    return float(np.sum(np.linalg.norm(np.roll(p, -1, axis=0) - p, axis=1)))


def _resample_closed(p, n):
    """n points evenly spaced by arc length along the closed polyline p."""
    q = np.vstack([p, p[:1]])
    seg = np.linalg.norm(np.diff(q, axis=0), axis=1)
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    total = cum[-1]
    t = np.arange(n) * (total / n)
    x = np.interp(t, cum, q[:, 0])
    y = np.interp(t, cum, q[:, 1])
    return np.stack([x, y], axis=1)


def _smooth_closed(p, sigma_px):
    """Circular Gaussian of sigma_px along the loop. The loop is first resampled finely (0.25 px) so
    that a Gaussian in sample index is a Gaussian in arc length."""
    fine = 0.25
    n = max(8, int(round(_loop_length(p) / fine)))
    q = _resample_closed(p, n)
    h = _loop_length(q) / n
    s = sigma_px / h
    r = int(math.ceil(4.0 * s))
    out = np.zeros_like(q)
    wsum = 0.0
    for o in range(-r, r + 1):
        w = math.exp(-0.5 * (o / s) ** 2)
        out += w * np.roll(q, -o, axis=0)
        wsum += w
    return out / wsum


def straight_fraction(grey):
    """Section 9.2 / D45: the scale-free straight-edge fraction of one mask view.

    Returns (fraction or None when small, S in px, points). S = sqrt(sum of the grey mask)."""
    S = math.sqrt(float(np.sum(grey)))
    if S < SMALL_S_PX:
        return None, S, 0
    loops = _contours(grey)
    if not loops:
        return None, S, 0
    loop = max(loops, key=_loop_length)
    sm = _smooth_closed(loop, SMOOTH_SIGMA_PX)
    L = _loop_length(sm)
    n = max(3, int(round(L / RESAMPLE_PX)))
    P = _resample_closed(sm, n)
    k = max(1, int(round(K_FRACTION * S / RESAMPLE_PX)))
    a = P - np.roll(P, k, axis=0)             # P_i - P_{i-k}
    b = np.roll(P, -k, axis=0) - P            # P_{i+k} - P_i
    cross = a[:, 0] * b[:, 1] - a[:, 1] * b[:, 0]
    dot = np.sum(a * b, axis=1)
    turn = np.abs(np.arctan2(cross, dot))
    measure = turn * S / (RESAMPLE_PX * k)
    return float(np.mean(measure < STRAIGHT_LIMIT)), S, n


# ---------------------------------------------------------------------------------------------------
# Morphology (numpy only): a Euclidean disk of radius r
# ---------------------------------------------------------------------------------------------------
def _disk_offsets(r):
    return [(dy, dx) for dy in range(-r, r + 1) for dx in range(-r, r + 1) if dy * dy + dx * dx <= r * r]


def _shift(a, dy, dx, fill):
    out = np.full_like(a, fill)
    h, w = a.shape
    ys, yd = (slice(0, h - dy), slice(dy, h)) if dy >= 0 else (slice(-dy, h), slice(0, h + dy))
    xs, xd = (slice(0, w - dx), slice(dx, w)) if dx >= 0 else (slice(-dx, w), slice(0, w + dx))
    out[yd, xd] = a[ys, xs]
    return out


def dilate(b, r):
    out = np.zeros_like(b)
    for dy, dx in _disk_offsets(r):
        out |= _shift(b, dy, dx, False)
    return out


def erode(b, r):
    out = np.ones_like(b)
    for dy, dx in _disk_offsets(r):
        out &= _shift(b, dy, dx, False)
    return out


# ---------------------------------------------------------------------------------------------------
# Pairwise IoU (masks cropped to bounds, letterboxed to 128^2 bottom-centred)
# ---------------------------------------------------------------------------------------------------
def letterbox128(grey):
    b = grey >= 0.5
    ys, xs = np.nonzero(b)
    if len(ys) == 0:
        return np.zeros((128, 128), dtype=bool)
    crop = (grey[ys.min():ys.max() + 1, xs.min():xs.max() + 1] * 255).astype(np.uint8)
    h, w = crop.shape
    k = 128.0 / max(h, w)
    nw, nh = max(1, int(round(w * k))), max(1, int(round(h * k)))
    img = Image.fromarray(crop).resize((nw, nh), Image.BILINEAR)
    canvas = np.zeros((128, 128), dtype=np.uint8)
    x0 = (128 - nw) // 2
    canvas[128 - nh:128, x0:x0 + nw] = np.asarray(img)
    return canvas >= 128


def iou(a, b):
    u = np.logical_or(a, b).sum()
    return float(np.logical_and(a, b).sum() / u) if u else 0.0


# ---------------------------------------------------------------------------------------------------
# Edge contrast: Rec.709 luma of the captured sRGB values, edge band vs ground ring
# ---------------------------------------------------------------------------------------------------
def luma709(rgb):
    return rgb[..., 0] * 0.2126 + rgb[..., 1] * 0.7152 + rgb[..., 2] * 0.0722


def edge_contrast(rgb, grey):
    b = grey >= 0.5
    band = b & ~erode(b, BAND_PX)
    ring = dilate(b, BAND_PX) & ~b
    if band.sum() == 0 or ring.sum() == 0:
        return None
    y = luma709(rgb)
    e, g = float(y[band].mean()), float(y[ring].mean())
    lo, hi = min(e, g), max(e, g)
    return (hi / lo if lo > 1e-6 else float('inf')), e, g


# ---------------------------------------------------------------------------------------------------
# Hue drift (advisory): body pixels of the match view against the art's foreground
# ---------------------------------------------------------------------------------------------------
def _srgb_to_lab(rgb):
    c = np.where(rgb <= 0.04045, rgb / 12.92, ((rgb + 0.055) / 1.055) ** 2.4)
    m = np.array([[0.4124564, 0.3575761, 0.1804375],
                  [0.2126729, 0.7151522, 0.0721750],
                  [0.0193339, 0.1191920, 0.9503041]])
    xyz = c @ m.T / np.array([0.95047, 1.0, 1.08883])
    f = np.where(xyz > 216 / 24389, np.cbrt(xyz), (24389 / 27 * xyz + 16) / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], axis=-1)


def _median3(rgb):
    pad = np.pad(rgb, ((1, 1), (1, 1), (0, 0)), mode='edge')
    h, w = rgb.shape[:2]
    stack = [pad[dy:dy + h, dx:dx + w] for dy in range(3) for dx in range(3)]
    return np.median(np.stack(stack, axis=0), axis=0)


def art_foreground(rgb):
    """The art's pixels inside its central 60% ellipse that a region grow from every border pixel
    does not reach (4-neighbours, delta E 76 < 5 between neighbours, on a 3x3-median-filtered copy)."""
    lab = _srgb_to_lab(_median3(rgb))
    h, w = lab.shape[:2]
    reached = np.zeros((h, w), dtype=bool)
    q = deque()
    for x in range(w):
        for y in (0, h - 1):
            if not reached[y, x]: reached[y, x] = True; q.append((y, x))
    for y in range(h):
        for x in (0, w - 1):
            if not reached[y, x]: reached[y, x] = True; q.append((y, x))
    while q:
        y, x = q.popleft()
        c = lab[y, x]
        for ny, nx in ((y - 1, x), (y + 1, x), (y, x - 1), (y, x + 1)):
            if 0 <= ny < h and 0 <= nx < w and not reached[ny, nx]:
                if float(np.sqrt(np.sum((lab[ny, nx] - c) ** 2))) < REGION_DE76:
                    reached[ny, nx] = True
                    q.append((ny, nx))
    yy, xx = np.mgrid[0:h, 0:w]
    ell = ((xx + 0.5 - w / 2) / (0.3 * w)) ** 2 + ((yy + 0.5 - h / 2) / (0.3 * h)) ** 2 <= 1.0
    return ell & ~reached


def _hsv_stats(rgb):
    mx, mn = rgb.max(axis=1), rgb.min(axis=1)
    v = mx
    s = np.where(mx > 1e-6, (mx - mn) / np.maximum(mx, 1e-6), 0.0)
    d = np.maximum(mx - mn, 1e-9)
    r, g, b = rgb[:, 0], rgb[:, 1], rgb[:, 2]
    h = np.where(mx == r, ((g - b) / d) % 6, np.where(mx == g, (b - r) / d + 2, (r - g) / d + 4)) * 60.0
    # Circular mean hue, weighted by saturation so grey pixels (whose hue is noise) do not vote.
    wgt = s
    hr = np.deg2rad(h)
    cx, cy = float(np.sum(wgt * np.cos(hr))), float(np.sum(wgt * np.sin(hr)))
    mean_h = math.degrees(math.atan2(cy, cx)) % 360.0 if (cx or cy) else 0.0
    return mean_h, float(s.mean()), float(v.mean())


def hue_drift(body_rgb, body_mask, art_rgb):
    bm = body_mask >= 0.5
    fg = art_foreground(art_rgb)
    if bm.sum() == 0 or fg.sum() == 0:
        return None
    hb, sb, vb = _hsv_stats(body_rgb[bm])
    ha, sa, va = _hsv_stats(art_rgb[fg])
    dh = None if (sb < HUE_MIN_SAT or sa < HUE_MIN_SAT) else abs((hb - ha + 180.0) % 360.0 - 180.0)
    return {'bodyHue': hb, 'bodySat': sb, 'bodyV': vb, 'artHue': ha, 'artSat': sa, 'artV': va,
            'dHue': dh, 'dV': abs(vb - va), 'artForegroundPx': int(fg.sum())}


# ---------------------------------------------------------------------------------------------------
# Self-test (the W2d done-when): 4x-supersampled synthetic masks
# ---------------------------------------------------------------------------------------------------
def synth_mask(kind, size, rot_deg=0.0, ss=4):
    """A grey mask rendered at ss x ss samples per pixel and box-filtered, like BodyLab's MSAA masks."""
    extent = size * (math.sqrt(2.0) if kind == 'square' else 1.0)
    n = int(math.ceil(extent + 40))
    c = n / 2.0
    xs = (np.arange(n * ss, dtype=np.float64) + 0.5) / ss
    X, Y = np.meshgrid(xs, xs)
    dx, dy = X - c, Y - c
    if kind == 'circle':
        inside = dx * dx + dy * dy <= (size / 2.0) ** 2
    else:
        a = math.radians(rot_deg)
        u = dx * math.cos(a) + dy * math.sin(a)
        w = -dx * math.sin(a) + dy * math.cos(a)
        inside = (np.abs(u) <= size / 2.0) & (np.abs(w) <= size / 2.0)
    return inside.reshape(n, ss, n, ss).mean(axis=(1, 3))


def selftest():
    ok = True
    print('[body_sheet] selftest: straight-edge fraction on 4x-supersampled synthetic masks (spec 9.2)')
    for d in (64, 400):
        f, S, n = straight_fraction(synth_mask('circle', d))
        good = f is not None and f <= 0.05
        ok &= good
        print('  circle D=%3d  S=%6.1f  points=%4d  straight=%s  (<= 0.05, 9.2 predicts 0.000)  %s'
              % (d, S, n, 'small' if f is None else '%.3f' % f, 'PASS' if good else 'FAIL'))
    for a in (64, 400):
        for rot in (0, 5, 20, 45):
            f, S, n = straight_fraction(synth_mask('square', a, rot))
            good = f is not None and f >= 0.70
            ok &= good
            print('  square a=%3d rot=%2d  S=%6.1f  points=%4d  straight=%s  (>= 0.70, 9.2 predicts 0.776)  %s'
                  % (a, rot, S, n, 'small' if f is None else '%.3f' % f, 'PASS' if good else 'FAIL'))
    # The contour must be ONE closed loop per blob and carry the right length, or the fraction above
    # is measured on something else: a circle's loop is its circumference within 1%.
    loops = _contours(synth_mask('circle', 400))
    L = max(_loop_length(p) for p in loops)
    good = len(loops) == 1 and abs(L - math.pi * 400) / (math.pi * 400) < 0.01
    ok &= good
    print('  contour: %d loop(s), circle-400 length %.1f vs %.1f  %s'
          % (len(loops), L, math.pi * 400, 'PASS' if good else 'FAIL'))
    # The capture decode. BodyLab's masks arrive sRGB-encoded (the resolve is linear, the viewport bytes are
    # not), and every metric is defined on coverage: an encoded 4x-supersampled circle must decode to its own
    # coverage to within 8-bit quantisation, or the isoline and S above are measured on the wrong numbers.
    import tempfile
    cov = synth_mask('circle', 64)
    enc = np.where(cov <= 0.0031308, cov * 12.92, 1.055 * np.power(cov, 1 / 2.4) - 0.055)
    fd, tmp = tempfile.mkstemp(suffix='.png')
    os.close(fd)
    try:
        Image.fromarray(np.round(enc * 255).astype(np.uint8)).convert('RGB').save(tmp)
        err = float(np.max(np.abs(load_mask(tmp) - cov)))
    finally:
        os.remove(tmp)
    good = err < 0.01
    ok &= good
    print('  mask decode: sRGB-encoded circle back to coverage, max error %.4f (< 0.01)  %s'
          % (err, 'PASS' if good else 'FAIL'))
    # Saddles (9.2: resolved by the cell mean). Two covered pixels touching at a corner: a bright pair on
    # a grey diagonal (cell mean >= 0.5) is ONE blob; a faint pair on a dark diagonal is TWO. Convex test
    # shapes never produce a saddle, so without this case the rule could be inverted unnoticed.
    for a_, b_, want in ((0.9, 0.3, 1), (0.6, 0.1, 2)):
        g = np.zeros((6, 6))
        g[2, 2] = g[3, 3] = a_
        g[2, 3] = g[3, 2] = b_
        n = len(_contours(g))
        good = n == want
        ok &= good
        print('  saddle diag=%.1f off=%.1f mean=%.2f: %d loop(s), want %d  %s'
              % (a_, b_, (a_ + b_) / 2, n, want, 'PASS' if good else 'FAIL'))
    print('[body_sheet] selftest %s' % ('PASS' if ok else 'FAIL'))
    return 0 if ok else 1


# ---------------------------------------------------------------------------------------------------
# Sheets
# ---------------------------------------------------------------------------------------------------
THUMB = 192
FONT = ImageFont.load_default()


def _thumb(path, label, size=THUMB):
    tile = Image.new('RGB', (size, size + 14), (24, 24, 28))
    d = ImageDraw.Draw(tile)
    if path and os.path.exists(path):
        im = Image.open(path).convert('RGB')
        im.thumbnail((size, size), Image.LANCZOS)
        tile.paste(im, ((size - im.width) // 2, 14 + (size - im.height) // 2))
    else:
        # Loud on purpose: a missing capture must not read as an empty frame.
        d.rectangle([0, 14, size - 1, size + 13], fill=(90, 0, 90))
        d.text((6, size // 2), 'MISSING', fill=(255, 255, 255), font=FONT)
    d.text((3, 1), label[:30], fill=(230, 230, 230), font=FONT)
    return tile


def _row(tiles):
    w = sum(t.width for t in tiles) + 4 * (len(tiles) - 1)
    h = max(t.height for t in tiles)
    row = Image.new('RGB', (max(w, 1), h), (12, 12, 14))
    x = 0
    for t in tiles:
        row.paste(t, (x, 0)); x += t.width + 4
    return row


def _stack(rows, header):
    w = max(r.width for r in rows)
    hh = 14 * (header.count('\n') + 1) + 8
    h = sum(r.height for r in rows) + 6 * len(rows) + hh
    sheet = Image.new('RGB', (w, h), (12, 12, 14))
    ImageDraw.Draw(sheet).multiline_text((4, 4), header, fill=(255, 255, 255), font=FONT, spacing=2)
    y = hh
    for r in rows:
        sheet.paste(r, (0, y)); y += r.height + 6
    return sheet


def write_sheet(shot, sid, raw, straight):
    d = os.path.join(shot, sid)
    p = lambda name: os.path.join(d, name + '.png')
    rows = [_row([_thumb(raw.get('artPath'), 'art'), _thumb(p('match'), 'match'), _thumb(p('turn_045'), '3/4'),
                  _thumb(p('game8'), 'game8'), _thumb(p('game14'), 'game14'), _thumb(p('high8'), 'high8'),
                  _thumb(p('high14'), 'high14'), _thumb(p('steep14'), 'steep14')]),
            _row([_thumb(p('turn_%03d' % y), 'turn %d' % y, 150) for y in TURN_YAWS]),
            _row([_thumb(p('sun_%03d' % s), 'sun %.2f' % (s / 100), 150) for s in (30, 50, 70)]
                 + [_thumb(p('gait_%d' % i), 'gait %d' % i, 150) for i in range(4)]
                 + [_thumb(p('lod_%d' % i), 'LOD%d' % i, 150) for i in range(3)])]
    for key in raw.get('attacks', {}):
        rows.append(_row([_thumb(p('atk_%s_%s' % (key, f)), '%s %s' % (key, f), 150)
                          for f in ATK_FRAMES]))
    rows.append(_row([_thumb(p('death_%s' % t), 'death %s' % t, 150) for t in ('02', '06', '20', '54')]
                     + [_thumb(p('ab_%s' % a), 'ab %s' % a, 150) for a in ('sprite', 'portrait', 'mesh')]))
    probes = [n for n in ('probe_emit', 'probe_twin', 'probe_flame_on', 'probe_flame_off') if os.path.exists(p(n))]
    if probes:
        rows.append(_row([_thumb(p(n), n, 150) for n in probes]))
    if raw.get('probeShadow'):
        rows.append(_row([_thumb(p('shadow_' + v), 'shadow ' + v, 110) for v in MASK_VIEWS]))
    rows.append(_row([_thumb(p('mask_' + v), 'mask ' + v, 110) for v in MASK_VIEWS]))
    s = straight.get(sid)
    header = '%s   route=%s plan=%s%s   straight-edge=%s\n%s' % (
        sid, raw.get('route'), raw.get('plan'), ' MISS' if raw.get('isMiss') else '',
        'n/a' if s is None or s['mean'] is None else '%.3f' % s['mean'], raw.get('sentence', '')[:160])
    _stack(rows, header).save(os.path.join(shot, 'sheet_%s.png' % sid))


def write_blind(shot, raw_all, shipped, decoys, name, pair):
    """A shuffled, numbered grid of (game8, game14) pairs; the key goes to blind_key.json only."""
    ids = list(shipped) + list(decoys)
    rng = random.Random('blind:' + name)       # a fixed shuffle, so a re-run shows the same sheet
    rng.shuffle(ids)
    tiles, key = [], {}
    for n, sid in enumerate(ids, 1):
        d = os.path.join(shot, sid)
        a = _thumb(os.path.join(d, pair[0] + '.png'), '#%d near' % n, 160)
        b = _thumb(os.path.join(d, pair[1] + '.png'), '#%d far' % n, 160)
        tiles.append(_row([a, b]))
        key[str(n)] = sid
    cols = 4
    rows = [_row(tiles[i:i + cols]) for i in range(0, len(tiles), cols)] or [_row([_thumb(None, 'none')])]
    _stack(rows, 'blind %s: name each numbered creature' % name).save(os.path.join(shot, 'blind_%s.png' % name))
    return key


# ---------------------------------------------------------------------------------------------------
# The report
# ---------------------------------------------------------------------------------------------------
def species_straight(shot, sid, prefix='mask_'):
    """Mean straight-edge fraction over the masked views; small views are listed and skipped. The body's
    views are mask_<view>; its box control's are control_box_<id>_<view>."""
    per = {}
    for v in MASK_VIEWS:
        path = os.path.join(shot, sid, '%s%s.png' % (prefix, v))
        if not os.path.exists(path):
            per[v] = 'missing'
            continue
        f, S, _ = straight_fraction(load_mask(path))
        per[v] = 'small (S=%.0f)' % S if f is None else f
    vals = [x for x in per.values() if isinstance(x, float)]
    missing = [v for v, x in per.items() if x == 'missing']
    return {'mean': (sum(vals) / len(vals)) if vals else None, 'views': per, 'missing': missing}


def cube_straight(shot):
    per = {}
    for v in MASK_VIEWS:
        path = os.path.join(shot, '_controls', 'control_cube_%s.png' % v)
        if not os.path.exists(path):
            per[v] = 'missing'; continue
        f, S, _ = straight_fraction(load_mask(path))
        per[v] = 'small (S=%.0f)' % S if f is None else f
    vals = [x for x in per.values() if isinstance(x, float)]
    missing = [v for v, x in per.items() if x == 'missing']
    return {'mean': (sum(vals) / len(vals)) if vals else None, 'views': per, 'missing': missing}


def fmt(x, nd=3):
    if x is None: return 'n/a'
    if isinstance(x, str): return x
    if isinstance(x, float) and not math.isfinite(x): return str(x)
    return ('%.' + str(nd) + 'f') % x


def run(shot):
    raw_path = os.path.join(shot, 'metrics_raw.json')
    if not os.path.exists(raw_path):
        print('[body_sheet] no metrics_raw.json in %s - run BodyLab with BODY_SHOT first' % shot)
        return 2
    raw = json.load(open(raw_path, encoding='utf-8'))
    species = raw.get('species', {})
    ids = sorted(species)
    md = ['# BodyLab metrics', '', 'Shot directory: `%s`  ' % shot,
          'Set: `%s`  MSAA (colour captures): `%s`' % (raw.get('set'), raw.get('msaa')), '']
    failures = []

    # ---- validity: the cube control
    cube = cube_straight(shot)
    cube_ok = cube['mean'] is not None and cube['mean'] >= CUBE_VALID and not cube['missing']
    if not cube_ok:
        # 9.2: below 0.50 the metric is broken and no body is judged. That is not a pass: every straight-edge
        # verdict below reads INCONCLUSIVE, and the run exits non-zero so nobody mistakes it for one.
        failures.append('cube control INCONCLUSIVE: mean %s (>= %.2f)%s' % (
            fmt(cube['mean']), CUBE_VALID, ', missing views ' + ', '.join(cube['missing']) if cube['missing'] else ''))
    md += ['## Straight-edge fraction (D45)', '',
           'Cube control: **%s** (>= %.2f) -> %s%s' % (fmt(cube['mean']), CUBE_VALID,
                                                      'VALID' if cube_ok else 'INCONCLUSIVE (fix the metric, not the body)',
                                                      '; missing views ' + ', '.join(cube['missing']) if cube['missing'] else ''),
           '', '| id | plan | mean | threshold | box control | ratio | verdict | per view |', '|---|---|---|---|---|---|---|---|']
    straight = {}
    for sid in ids:
        r = species[sid]
        s = species_straight(shot, sid)
        straight[sid] = s
        plan = r.get('plan', '')
        thr = None if r.get('isMiss') else PLAN_STRAIGHT.get(plan)
        box = species_straight(shot, sid, prefix='control_box_%s_' % sid) if sid in FALSIFY else None
        ratio = (s['mean'] / box['mean']) if (box and s['mean'] is not None and box['mean']) else None
        verdict = 'exempt (MISS)' if r.get('isMiss') else ('no threshold for plan %r' % plan if thr is None else None)
        if s['missing'] or (box is not None and box['missing']):
            # A run that lost captures is not a measurement over "the 8 yaws and the game, high and steep
            # views"; averaging what is left would pass a partial run as a whole one.
            verdict = 'FAIL (missing views: %s)' % ', '.join(s['missing'] + ['box ' + v for v in (box or {}).get('missing', [])])
        elif verdict is None:
            if s['mean'] is None: verdict = 'FAIL (no measurable view)'
            elif not cube_ok: verdict = 'INCONCLUSIVE'
            else:
                okv = s['mean'] <= thr
                if sid in FALSIFY:
                    ceil, k = FALSIFY[sid]
                    okv = okv and s['mean'] <= ceil and ratio is not None and ratio <= k
                verdict = 'pass' if okv else 'FAIL'
        if verdict.startswith('FAIL'):
            failures.append('%s straight-edge %s: %s' % (sid, fmt(s['mean']), verdict))
        views = ', '.join('%s %s' % (k2, fmt(v)) for k2, v in s['views'].items())
        md.append('| %s | %s | %s | %s | %s | %s | %s | %s |' % (
            sid, plan, fmt(s['mean']), fmt(thr, 2), fmt(box['mean']) if box else '-', fmt(ratio) if ratio is not None else '-',
            verdict, views))
    md.append('')
    # Spec 11: the static wolf_grey probe shadow (BodyMesher alone, no rig) measures the organic straight-edge
    # fraction early. Reported at the GolemProbe; the binding check is Gate 2's, on the full body above.
    for sid in ids:
        if not species[sid].get('probeShadow'): continue
        sh = species_straight(shot, sid, prefix='mask_shadow_')
        box = species_straight(shot, sid, prefix='control_box_%s_' % sid)
        ratio = (sh['mean'] / box['mean']) if (sh['mean'] is not None and box['mean']) else None
        ceil, k = FALSIFY.get(sid, (PLAN_STRAIGHT.get(species[sid].get('plan', '')), None))
        md += ['Probe shadow `%s` (spec 11: mesher only, no rig; reported, binding at Gate 2): **%s** (<= %s), '
               'box control %s, ratio %s (<= %s)%s; per view: %s' % (
                   sid, fmt(sh['mean']), fmt(ceil, 2), fmt(box['mean']), fmt(ratio), fmt(k, 2),
                   ('; MISSING views ' + ', '.join(sh['missing'])) if sh['missing'] else '',
                   ', '.join('%s %s' % (k2, fmt(v)) for k2, v in sh['views'].items())), '']

    # ---- pairwise IoU
    md += ['## Pairwise silhouette IoU', '']
    lb = {}
    for sid in ids:
        for v in ('game8', 'high14'):
            path = os.path.join(shot, sid, 'mask_%s.png' % v)
            if os.path.exists(path): lb[(sid, v)] = letterbox128(load_mask(path))
    over, miss_pairs, same_source = [], 0, []
    live = [s for s in ids if (s, 'game8') in lb]
    no_mask = [s for s in ids if s not in live]
    for i, a in enumerate(live):
        for b in live[i + 1:]:
            # 9.2 says "every other pair". Two MISS bodies are the one marker (D19) at two sizes, identical
            # once letterboxed, so that pair is skipped and counted; a MISS body against a real one is not.
            if species[a].get('isMiss') and species[b].get('isMiss'):
                miss_pairs += 1
                continue
            trio = a in VOID_TRIO and b in VOID_TRIO
            # The owner's 9.2 erratum (review flg-template-iou, 2026-10-01): the rule covers bodies of DIFFERENT
            # sources. A template copy (2.10 layer 2 copies the whole row) or a plan-default copy shares its source's
            # silhouette by design, so a pair of the same source is REPORTED with its IoU, never failed. Same source:
            # one body is the other's source, or both copy one row. BodyLab writes bodySource; a record without it
            # counts as its own source, so a capture that does not say where a body came from gets no exemption.
            sa, sb = species[a].get('bodySource') or a, species[b].get('bodySource') or b
            kin = sa == b or sb == a or sa == sb
            for v in (('game8', 'high14') if trio else ('game8',)):
                if (a, v) in lb and (b, v) in lb:
                    x = iou(lb[(a, v)], lb[(b, v)])
                    lim = IOU_VOID if trio else IOU_OTHER
                    if x >= lim:
                        line = '%s / %s at %s: %.3f (>= %.2f)' % (a, b, v, x, lim)
                        if kin: same_source.append(line + ' [same source: %s]' % (sa if sa == sb or sa == b else sb))
                        else: over.append(line)
    md += ['Pairs over threshold: %d of %d species compared (MISS/MISS pairs skipped: %d; same-source pairs over the '
           'line, reported only: %d)' % (len(over), len(live), miss_pairs, len(same_source))]
    md += ['- ' + o for o in over]
    md += ['- reported (same source: a template / plan-default copy and its source, or two copies of one row): ' + o for o in same_source]
    if no_mask:
        md.append('- no game8 mask, not compared: ' + ', '.join(no_mask))
    md.append('')
    failures += ['IoU ' + o for o in over] + ['%s IoU not measured (no game8 mask)' % x for x in no_mask]

    # ---- edge contrast, hue drift, sockets, readback, overhang
    md += ['## Edge contrast (Rec.709 luma, edge band vs ground ring, noon)', '',
           '| id | ' + ' | '.join(CONTRAST_VIEWS) + ' | verdict |', '|---|' + '---|' * (len(CONTRAST_VIEWS) + 1)]
    for sid in ids:
        cells, okc = [], True
        for v in CONTRAST_VIEWS:
            cp, mp = os.path.join(shot, sid, v + '.png'), os.path.join(shot, sid, 'mask_%s.png' % v)
            if not (os.path.exists(cp) and os.path.exists(mp)):
                cells.append('missing'); okc = False; continue
            c = edge_contrast(load_rgb(cp), load_mask(mp))
            if c is None: cells.append('no band'); okc = False; continue
            cells.append('%.2f (%.3f/%.3f)' % c); okc &= c[0] >= CONTRAST_MIN
        if not okc: failures.append('%s edge contrast' % sid)
        md.append('| %s | %s | %s |' % (sid, ' | '.join(cells), 'pass' if okc else 'FAIL'))
    md.append('')

    md += ['## Hue drift (advisory; never gates)', '']
    for sid in ids:
        art = species[sid].get('artPath')
        cp, mp = os.path.join(shot, sid, 'match.png'), os.path.join(shot, sid, 'mask_match.png')
        if not art or not os.path.exists(art) or not os.path.exists(cp) or not os.path.exists(mp):
            md.append('- %s: no art or no match capture' % sid); continue
        art_img = Image.open(art).convert('RGB')
        art_img.thumbnail((256, 256), Image.LANCZOS)   # the region grow is a Python BFS; 256 px keeps it quick
        h = hue_drift(load_rgb(cp), load_mask(mp), np.asarray(art_img, dtype=np.float64) / 255.0)
        if h is None: md.append('- %s: empty body or art foreground' % sid); continue
        warn = (h['dHue'] is not None and h['dHue'] > HUE_WARN_DEG) or h['dV'] > VALUE_WARN
        md.append('- %s: dHue %s dV %.3f (body h%.0f s%.2f v%.2f / art h%.0f s%.2f v%.2f)%s' % (
            sid, 'skipped (low saturation)' if h['dHue'] is None else '%.1f' % h['dHue'], h['dV'],
            h['bodyHue'], h['bodySat'], h['bodyV'], h['artHue'], h['artSat'], h['artV'], '  WARN' if warn else ''))
    md.append('')

    # BodyLab's own record of what went wrong while capturing (a body that never attached, a part the box
    # control could not bake, a gait phase never reached, an exception mid-species). Each one means the
    # sheet is missing or misstates something, so each gates; notes are printed and do not.
    md += ['## Capture errors and notes (from metrics_raw.json)', '']
    for w in raw.get('warnings', []):
        md.append('- run warning: %s' % w)
    for sid in ids:
        for err in species[sid].get('errors', []):
            md.append('- %s ERROR: %s' % (sid, err))
            failures.append('%s capture error: %s' % (sid, err[:160]))
        for note in species[sid].get('notes', []):
            md.append('- %s note: %s' % (sid, note))
    md.append('')

    md += ['## Sockets, anchors, readback (from metrics_raw.json)', '']
    for sid in ids:
        r = species[sid]
        worst_px, bad, apex = 0.0, [], []
        # The rest-pose mask views, then the ROOTED attack frames (their socket choice only). 9.2 gates every
        # published socket but the ground ones inside the mask. APEX cannot meet that rule: 6.1 puts it on the
        # root axis at the apex height, a nameplate anchor that hangs in the air above any off-axis top (golem
        # pauldrons, wolf ears; 12 to 82 px on all three probe bodies at wave 2). Like the ground sockets it is
        # gated instead against what it is defined to be, the top of the drawn body (apexTop below), and its
        # screen distance is reported, never dropped.
        screens = list(r.get('socketScreen', {}).items()) + list(r.get('atkSocketScreen', {}).items())
        if not r.get('socketScreen'):
            bad.append('no rest mask views recorded')
        for view, socks in screens:
            for name, sv in socks.items():
                if sv.get('ground'): continue
                dpx = sv.get('distPx')
                off = dpx is None or dpx > SOCKET_PX
                if sv.get('apex'):
                    if off: apex.append('%s %s' % (view, fmt(dpx, 1)))
                    continue
                if off:
                    bad.append('%s@%s %s' % (name, view, fmt(dpx, 1)))
                elif dpx > worst_px: worst_px = dpx
        at = r.get('apexTop') or {}
        apex_err = at.get('err')
        apex_ok = apex_err is not None and abs(apex_err) <= APEX_TOL
        ground = [(n, g) for n, g in r.get('groundSockets', {}).items() if g is None or abs(g) > GROUND_TOL]
        if 'BASE' not in r.get('groundSockets', {}):
            ground.append(('BASE', 'not recorded (every plan publishes it, 6.2)'))
        anchors = [(k, a) for k, a in r.get('anchors', {}).items() if a is None or a > ANCHOR_TOL]
        # D41: a lock that checked fewer cases than it expected fails. Every frame of every ROOTED row must
        # carry an anchor measurement, or a row whose probe never recorded would pass by saying nothing.
        for key, info in r.get('attacks', {}).items():
            if info.get('rootClass') != 'ROOTED': continue
            for f in ATK_FRAMES:
                if '%s_%s' % (key, f) not in r.get('anchors', {}):
                    anchors.append(('%s_%s' % (key, f), 'not measured'))
        rb = r.get('readbackMax')
        okr = rb is not None and rb <= READBACK_TOL
        # The same two checks on the drawn rest pose WITH the idle layer (review flg-entity-apex: the gated numbers
        # above are measured without it). Reported, never gated, so an idle that lifts a crown or a foot stays visible;
        # '-' on a capture made before BodyLab recorded them.
        ati = r.get('apexTopIdle') or {}
        gi = [abs(g) for g in (r.get('groundSocketsIdle') or {}).values() if g is not None]
        idle_note = 'APEX err %s, ground worst %s' % (fmt(ati.get('err'), 6), fmt(max(gi), 6) if gi else '-')
        md.append('- %s: sockets-in-mask %s (worst inside %.1f px); ground %s; APEX on the drawn top %s (APEX y %s, '
                  'posed top %s over %s verts); ROOTED anchors %s; readback %s %s; APEX off the mask (reported) %s; '
                  'with the idle layer (reported) %s' % (
            sid, 'pass' if not bad else 'FAIL ' + ', '.join(bad[:8]), worst_px,
            'pass' if not ground else 'FAIL ' + str(ground),
            ('pass' if apex_ok else 'FAIL') + ' ' + fmt(apex_err, 6), fmt(at.get('apexY'), 5), fmt(at.get('posedTopY'), 5),
            at.get('verts', '-'),
            'pass' if not anchors else 'FAIL ' + str(anchors),
            fmt(rb, 7), 'pass' if okr else 'FAIL', ', '.join(apex) if apex else 'none', idle_note))
        if bad: failures.append('%s sockets outside mask' % sid)
        if not apex_ok: failures.append('%s APEX off the drawn top %s' % (sid, fmt(apex_err, 6)))
        if ground: failures.append('%s ground sockets off the ground' % sid)
        if anchors: failures.append('%s ROOTED anchors off socket' % sid)
        if not okr: failures.append('%s readback %s' % (sid, fmt(rb, 7)))
    md.append('')

    # GolemProbe criterion 9 (spec 11) is judged at the end of wave 3; BodyLab records what a still frame
    # can answer, and it is printed here under its own count so it never hides in the 9.2 verdict.
    md += ['## Engine probes (spec 11 criterion 9; reported, not a 9.2 gate)', '']
    probe_fail = []
    for sid in ids:
        pr = species[sid].get('probes', {})
        lods = species[sid].get('lods', {})
        notes = []
        if 'sharedSkin' in pr:
            notes.append('shared Skin %s' % ('yes' if pr['sharedSkin'] else 'NO'))
            if not pr['sharedSkin']: probe_fail.append('%s skin not shared' % sid)
        if 'twinReadback' in pr:
            ok_t = pr['twinReadback'] is not None and pr['twinReadback'] <= READBACK_TOL
            notes.append('twin readback %s' % fmt(pr['twinReadback'], 7))
            if not ok_t: probe_fail.append('%s twin readback %s' % (sid, fmt(pr['twinReadback'], 7)))
        if 'flameShadowMaxDiff' in pr:
            # Surface 1 shown vs hidden, against the same scene captured twice unchanged: a shadow filter whose
            # noise moves between frames makes two identical frames differ, and only a difference beyond
            # that floor is the Flame surface's.
            noise = pr.get('flameShadowNoise', 0)
            notes.append('flame on/off ground diff %s (frame-to-frame floor %s)' % (pr['flameShadowMaxDiff'], noise))
            if pr['flameShadowMaxDiff'] > noise: probe_fail.append('%s flame surface changes the ground' % sid)
        # With no body config (D20) a MISS asset runs on BodyLibrary's stand-in, whose LOD ladder is +infinity at
        # every rung so the marker never hides (D27, D43): A0 is the right answer at every probe distance there.
        stand_in = species[sid].get('isMiss') and raw.get('configAvailable') is False
        for k in sorted(lods):
            l = lods[k]
            want = 'A0' if stand_in else 'A' + k[-1]
            u = l.get('uniformMaxDiff')
            notes.append('%s reached %s verts %s uniforms %s' % (k, l.get('reached'), l.get('verts'), fmt(u, 5)))
            if l.get('reached') != want: probe_fail.append('%s %s reached %s' % (sid, k, l.get('reached')))
            if u is None or u > 1.0 / 512 + 1e-6: probe_fail.append('%s %s instance uniforms not re-applied (%s)' % (sid, k, fmt(u, 5)))
        md.append('- %s: %s' % (sid, '; '.join(notes) or 'no probes'))
    md += ['', 'Probe findings: %d' % len(probe_fail)] + ['- ' + f for f in probe_fail] + ['']

    md += ['## Overhang and build (reported only)', '', '| id | apex (tiles) | mass/hb | total/hb | LOD0/1/2 verts | build ms |',
           '|---|---|---|---|---|---|']
    for sid in ids:
        r = species[sid]
        st = r.get('build', [])
        md.append('| %s | %s | %s | %s | %s | %s |' % (
            sid, fmt(r.get('apex')), fmt(r.get('overhangMass')), fmt(r.get('overhangTotal')),
            '/'.join(str(b.get('verts')) for b in st), '/'.join(fmt(b.get('buildMs'), 1) for b in st)))
    md.append('')

    # ---- sheets and the blind naming set
    for sid in ids:
        write_sheet(shot, sid, species[sid], straight)
    shipped = [s for s in ids if species[s].get('shipped')]
    decoys = [s for s in ids if not species[s].get('shipped') and not species[s].get('isMiss')][:4]
    key = {'mesh': write_blind(shot, species, shipped, decoys, 'mesh', ('game8', 'game14')),
           'sprite': write_blind(shot, species, shipped, decoys, 'sprite', ('ab_sprite', 'ab_sprite14'))}
    json.dump(key, open(os.path.join(shot, 'blind_key.json'), 'w', encoding='utf-8'), indent=1)

    md += ['## Verdict', '', 'Gating failures: %d' % len(failures)] + ['- ' + f for f in failures] + ['']
    open(os.path.join(shot, 'metrics.md'), 'w', encoding='utf-8').write('\n'.join(md))
    print('[body_sheet] %d species, %d gating failures, %d probe findings; wrote metrics.md, %d sheets, '
          'blind_mesh.png, blind_sprite.png, blind_key.json' % (len(ids), len(failures), len(probe_fail), len(ids)))
    for f in failures:
        print('[body_sheet]   FAIL ' + f)
    # Every sheet and metric is written first either way; the exit code is only the 9.2 verdict.
    return 1 if failures else 0


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('shot', nargs='?', help='BodyLab capture directory (BODY_SHOT)')
    ap.add_argument('--selftest', action='store_true', help='check the straight-edge metric on synthetic masks')
    a = ap.parse_args(argv)
    if a.selftest:
        return selftest()
    if not a.shot:
        ap.print_help(); return 64
    return run(os.path.abspath(a.shot))


if __name__ == '__main__':
    sys.exit(main())
