# -*- coding: utf-8 -*-
"""
The FINISH BOARD's sheet (review4 PLAN row F6, "the finish board (Drill 5) and the sheen tuning"; PROPOSAL 3.8 and
Drill 5; the owner's checkpoint-A decision 3, "physical steel, but never alone ... a stylized reflection that darkens at
every angle"). PeopleLab's `finish-board` set (PeopleLab.Details.cs) draws every finish row times every palette material
on a sphere, a chamfered plate and the T4 guard, in the lab's five light states, through the real people detail shader,
and writes one contact sheet per (hour, shape) plus one mask per shape and metrics.json. This file turns those pictures
into TEXT GATES (PLAN_DELTA section 2: printed numbers held against thresholds fixed before measuring).

    python people_sheet_finish.py bands                  the bands, from the reference photos alone (run BEFORE any board)
    python people_sheet_finish.py measure <shot>/finish-board [--out <dir>]
                                                         every cell's numbers, every gate, sheet.md and gates.json
    python people_sheet_finish.py selfcheck              each gate is red on a fixture made to fail it

WHY THE BANDS COME FROM THE PHOTOS, IN CODE. PROPOSAL 3.8: "the thresholds are set once from the reference before
anything is measured, as VAS section 7 requires". The reference fingerprint (review3/reference/finish_fingerprint.png)
was measured by review3/reference/work/annotate.py over ten regions of the owner's samurai photos; this file repeats that
code on the same ten boxes (copied below with their source) and adds the two numbers the fingerprint did not print, the
highlight PEAK and the LOBE width, measured the same way on the same pixels. The band rule (BAND_RULE) and the group of
every reference region (REF_GROUPS) are fixed here; `bands` prints the result, and the board is measured against what
`bands` prints, never against anything chosen after a board was seen.

THE METRICS (CIELAB L*, the reference's own value scale; every one on a cell's own pixels, its mask eroded by ERODE_PX so
the silhouette's anti-aliased rim is never counted as sheen):
  * mean, p5, p95: the value plan. spread = p95 - p5 (annotate.py's "sheen range");
  * peak: the 99.5th percentile, the highlight's own value (a percentile, not the max, so one hot pixel is not a peak);
  * lobe: the share of the cell's pixels within LOBE_DL of the peak - how wide the highlight is (a mirror's lobe is a
    pin-point, a satin one a broad sheet);
  * sparkle: the share of pixels whose micro detail (L* minus its gaussian blur at 1.5 px) exceeds 8 (annotate.py's
    exact rule): the grain, stipple and ring glints;
  * lift: peak - median, the highlight's rise over the surface's own body value (the coat band's measure, below).

THE GATES (each a printed number and its band):
  * G1 fingerprint (noon): every cell's peak, lobe, spread and sparkle within its finish group's band - except the COAT
    group, whose highlight is judged by its LIFT over its own base instead of its absolute peak (GROUP_KEYS; the owner's
    answer 4(c) of 2026-11-20, review2 N-S2-6: "Lacquer should be more of a modfiier on the base colour", so a lacquer's
    highlight is read relative to the colour beneath it, per albedo, and a light lacquer is no longer red only because
    the reference's two lacquers were dark);
  * G2 no washout (noon): every METAL cell (a metal material under a finish whose T4 metallic is at least METAL_AT)
    has mean <= WASH_CAP and p5 <= DARK_FLOOR - it keeps a dark side;
  * G3 night, INFORMATION ONLY: a cell's body (median L*) against the same material and shape drawn in the matte finish
    (its cloth read) plus NIGHT_DL. The owner struck the clause it measured ("Metal can sit above cloth. We are not
    aiming for realism but stlyized fantasy art", 2026-11-20, review2 N-S2-4): its lines still print, PASS or FAIL, so
    the night read stays visible, but a FAIL is never counted against the board and no threshold replaces it.
A gate red is a finding, printed with its cell; nothing here re-tunes a band after a board.

ROUGH BELOW POLISHED (the owner's answer 4(a) of 2026-11-20, review2 N-S2-6: "the rough metal should appear less bright
than polished. No hard rules ... Polished does not always mean shinier, but most of the time"): NOT a gate. For every
hour, shape and metal material, each ROUGH metal finish (a metal finish whose T4 roughness is at least ROUGH_AT times
polished's T4 roughness, read from the board's own finish numbers) is compared by mean L* with the polished cell of the
same material, shape and hour; `measure` prints how many read below and lists every exception, with no pass or fail
(rough.txt beside gates.txt).
"""
import json
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
WORK = os.environ.get('GAME1_WORK', 'C:/Users/vipVi/Game1Work')
REF_CLR = WORK + '/reference/samurai_colorless.png'
REF_RED = WORK + '/reference/samurai_red.png'

# The ten regions of the reference fingerprint, exactly as review3/reference/work/annotate.py finish_fingerprint() has
# them (name, photo, box x0 y0 x1 y1), and the finish GROUP each one fixes a band for. A group is what a finish row is
# FOR, read from its own T4 numbers (group_of): bright and dark plate are both "metal"; mail is its own (rings over a
# ground); a clearcoated or glossy non-metal is "coat"; everything else (cloth, cord, leather, wood) is "soft".
REF_REGIONS = [
    ('silver plate (stippled)', 'clr', (700, 1120, 830, 1165), 'metal'),
    ('forearm splints', 'clr', (335, 1297, 409, 1372), 'metal'),
    ('mail over brocade', 'clr', (294, 1117, 391, 1213), 'mail'),
    ('black lacquer pad', 'clr', (1344, 884, 1391, 922), 'coat'),
    ('black silk lacing', 'clr', (794, 921, 923, 947), 'soft'),
    ('brocade (sash)', 'clr', (942, 1419, 1069, 1470), 'soft'),
    ('thigh tiles + stamps', 'clr', (1267, 2025, 1435, 2109), 'metal'),
    ('shin plate (gunmetal)', 'clr', (622, 2325, 759, 2428), 'metal'),
    ('red lacquer (shin)', 'red', (360, 1290, 400, 1340), 'coat'),
    ('red mail + plates (thigh)', 'red', (239, 1070, 291, 1116), 'mail'),
]

# THE BAND RULE, fixed before any board (2026-11-19 23:31, S2.F6 PROGRESS): a group's band for a metric is the span of
# its reference regions widened by a factor (spread, lobe, sparkle: [min / WIDEN, max x WIDEN]) or by a margin in L*
# (peak: [min - PEAK_MARGIN, max + PEAK_MARGIN], clipped to 0-100). WHY WIDEN AT ALL: the reference regions are crops of
# one photographed suit; the board's cells are whole shapes (a sphere shows its whole lobe and its terminator), so a band
# exactly the photo's span would gate the geometry, not the finish. x1.5 and 10 L* are the widest that still separate the
# groups the fingerprint separates (soft lacing spread 19.5 against plate 48 and up; mail sparkle 0.31 against cord 0.03).
WIDEN = 1.5
PEAK_MARGIN = 10.0
LOBE_DL = 10.0          # lobe: pixels within this many L* of the peak
SPARKLE_MICRO = 8.0     # annotate.py's micro threshold (L* minus its 1.5 px blur)
MICRO_SIGMA = 1.5
ERODE_PX = 3            # a cell's mask is eroded by this many pixels before any metric
METAL_AT = 0.5          # a finish is a METAL finish when its T4 metallic is at least this
NIGHT_DL = 1.0          # G3: L* a cell's night body may stand over its matte read (half the gear sheet's 2-luma glow bar)
ROUGH_AT = 2.0          # rough below polished: a metal finish is ROUGH when its T4 roughness is at least this x polished's
POLISHED = 'polished'   # the finish every rough one is compared with
# The metrics G1 holds per group. The coat group (a clearcoated or glossy non-metal) is judged by its LIFT, the highlight
# over its own body value, in place of the absolute peak (the owner's 4(c), review2 N-S2-6: lacquer is a modifier on the
# base colour, so its highlight is relative to that colour). Fixed 2026-11-21 before the second run's first board, the
# band it reads printed by `bands` into checkpoints/people/S2.F6/1/bands2.txt; every other group keeps the first run's keys.
GROUP_KEYS = {'coat': ('lift', 'lobe', 'spread', 'sparkle')}
DEFAULT_KEYS = ('peak', 'lobe', 'spread', 'sparkle')
NOON = 'noon'
NIGHT = 'night'


def srgb_to_lstar(rgb):
    """CIELAB L* of sRGB 0-255 pixels (annotate.py's srgb_to_lab, the L channel only)."""
    c = rgb.astype(np.float64) / 255.0
    c = np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
    y = c @ np.array([0.2126729, 0.7151522, 0.0721750])
    f = np.where(y > 0.008856, np.cbrt(y), 7.787 * y + 16 / 116)
    return 116 * f - 16


def blur(L, sigma):
    from scipy.ndimage import gaussian_filter
    return gaussian_filter(L, sigma)


def metrics_of(L, keep, micro=None):
    """The six numbers of one region: L the L* image, keep a bool mask of the pixels that count; micro the region's
    micro detail (L* minus its 1.5 px blur) when the caller computed it on a larger image (the reference), else computed
    here on L (a cell, whose mask already keeps the blur's rim effects out through the erosion)."""
    v = L[keep]
    if v.size == 0:
        return None
    if micro is None:
        micro = L - blur(L, MICRO_SIGMA)
    m = micro[keep]
    p5, p95, peak = np.percentile(v, [5, 95, 99.5])
    return dict(mean=float(v.mean()), median=float(np.median(v)), p5=float(p5), p95=float(p95), spread=float(p95 - p5),
                peak=float(peak), lobe=float((v >= peak - LOBE_DL).mean()), sparkle=float((m > SPARKLE_MICRO).mean()),
                lift=float(peak - np.median(v)), n=int(v.size))


def reference_rows():
    rows = []
    for key, path in (('clr', REF_CLR), ('red', REF_RED)):
        L = srgb_to_lstar(np.asarray(Image.open(path).convert('RGB')))
        micro = L - blur(L, MICRO_SIGMA)
        for name, src, (x0, y0, x1, y1), group in REF_REGIONS:
            if src != key:
                continue
            sl = (slice(y0, y1), slice(x0, x1))
            m = metrics_of(L[sl], np.ones_like(L[sl], dtype=bool), micro[sl])
            rows.append(dict(name=name, group=group, **m))
    order = [r[0] for r in REF_REGIONS]
    return sorted(rows, key=lambda r: order.index(r['name']))


def bands_from(rows):
    out = {}
    for g in sorted({r['group'] for r in rows}):
        rs = [r for r in rows if r['group'] == g]
        b = {}
        for k in ('spread', 'lobe', 'sparkle'):
            lo, hi = min(r[k] for r in rs), max(r[k] for r in rs)
            b[k] = [lo / WIDEN, hi * WIDEN]
        lo, hi = min(r['peak'] for r in rs), max(r['peak'] for r in rs)
        b['peak'] = [max(0.0, lo - PEAK_MARGIN), min(100.0, hi + PEAK_MARGIN)]
        # The relative highlight takes spread's ratio rule, not peak's margin: lift is a difference of two L* values on one
        # surface (a size, like spread), not a level, so its band scales with the photo's own lifts.
        lo, hi = min(r['lift'] for r in rs), max(r['lift'] for r in rs)
        b['lift'] = [lo / WIDEN, hi * WIDEN]
        out[g] = {k: b[k] for k in GROUP_KEYS.get(g, DEFAULT_KEYS)}
    metal = [r for r in rows if r['group'] in ('metal', 'mail')]
    # G2: no reference metal is brighter on average than the brightest polished silver of the photo, and every reference
    # metal has a dark side at least as dark as the lightest reference's p5 - so a board metal brighter than the first or
    # without the second has washed out toward the sky.
    out['_washout'] = dict(cap=max(r['mean'] for r in metal), floor=max(r['p5'] for r in metal))
    return out


def group_of(cell):
    """The finish group of a board cell, from its finish row's T4 numbers alone (the lab writes them per cell)."""
    if cell.get('family') == 'mail':
        return 'mail'
    if cell['metal'] >= METAL_AT:
        return 'metal'
    if cell['clearcoat'] > 0 or cell['class'] in ('gloss', 'crystal'):
        return 'coat'
    return 'soft'


def fmt(x):
    return '%.3f' % x if abs(x) < 1 else '%.1f' % x


def cmd_bands():
    rows = reference_rows()
    for r in rows:
        print('[finish-ref] %-26s %-5s mean %5.1f median %5.1f p5 %5.1f spread %5.1f peak %5.1f lift %5.1f lobe %.3f sparkle %.3f' %
              (r['name'], r['group'], r['mean'], r['median'], r['p5'], r['spread'], r['peak'], r['lift'], r['lobe'], r['sparkle']))
    b = bands_from(rows)
    for g, m in b.items():
        if g.startswith('_'):
            continue
        print('[finish-band] %-5s ' % g + ' '.join('%s [%s, %s]' % (k, fmt(v[0]), fmt(v[1])) for k, v in m.items()))
    print('[finish-band] washout: noon metal mean <= %.1f L*, p5 <= %.1f L*' % (b['_washout']['cap'], b['_washout']['floor']))
    return rows, b


# ---------------------------------------------------------------------------------------------------------------------
# The board
# ---------------------------------------------------------------------------------------------------------------------

def erode(mask, n):
    from scipy.ndimage import binary_erosion
    return binary_erosion(mask, iterations=n) if n > 0 else mask


def load_board(d):
    meta = json.load(open(os.path.join(d, 'metrics.json'), encoding='utf-8'))
    return meta


def measure_cells(d, meta):
    """Every cell of every (hour, shape) sheet: its numbers, keyed (hour, shape, finish, material)."""
    cp = meta['cellPx']
    finishes = meta['finishes']
    materials = meta['materials']
    out = {}
    for shape in meta['shapes']:
        mask = np.asarray(Image.open(os.path.join(d, 'mask_%s.png' % shape)).convert('L')) > 127
        keep = erode(mask, ERODE_PX)
        for hour in meta['hours']:
            path = os.path.join(d, 'board_%s_%s.png' % (hour, shape))
            if not os.path.exists(path):
                continue
            L = srgb_to_lstar(np.asarray(Image.open(path).convert('RGB')))
            for fi, f in enumerate(finishes):
                for mi, m in enumerate(materials):
                    cell = L[fi * cp:(fi + 1) * cp, mi * cp:(mi + 1) * cp]
                    out[(hour, shape, f['id'], m['id'])] = metrics_of(cell, keep)
    return out


def gates(meta, cells, b):
    """Every gate's lines (each 'PASS'/'FAIL' with its number and band) and the failures."""
    lines, fails = [], []
    fin = {f['id']: f for f in meta['finishes']}
    mats = {m['id']: m for m in meta['materials']}
    wash = b['_washout']

    def held(name, ok, text):
        lines.append('%s %s' % ('PASS' if ok else 'FAIL', text))
        # G3 is information only (the owner, review2 N-S2-4): printed, never a failure.
        if not ok and name != 'G3':
            fails.append('%s: %s' % (name, text))

    # G1, the fingerprint, at noon on every shape.
    for (hour, shape, f, m), c in sorted(cells.items()):
        if hour != NOON or c is None:
            continue
        g = group_of(fin[f])
        band = b[g]
        for k in GROUP_KEYS.get(g, DEFAULT_KEYS):
            lo, hi = band[k]
            held('G1', lo <= c[k] <= hi, 'G1 %s %s x %s (%s): %s %s in [%s, %s]' % (shape, f, m, g, k, fmt(c[k]), fmt(lo), fmt(hi)))
    # G2, no washout, at noon on every metal cell.
    for (hour, shape, f, m), c in sorted(cells.items()):
        if hour != NOON or c is None or mats[m]['mat'] != 'metal' or fin[f]['metal'] < METAL_AT:
            continue
        held('G2', c['mean'] <= wash['cap'], 'G2 %s %s x %s: noon mean %.1f <= cap %.1f' % (shape, f, m, c['mean'], wash['cap']))
        held('G2', c['p5'] <= wash['floor'], 'G2 %s %s x %s: noon p5 %.1f <= floor %.1f' % (shape, f, m, c['p5'], wash['floor']))
    # G3, night (INFORMATION ONLY, review2 N-S2-4): the body against the same material's matte (cloth) read.
    matte = meta['matteFinish']
    for (hour, shape, f, m), c in sorted(cells.items()):
        if hour != NIGHT or c is None or f == matte:
            continue
        ref = cells.get((hour, shape, matte, m))
        if ref is None:
            held('G3', False, 'G3 %s %s x %s: no matte reference cell' % (shape, f, m))
            continue
        held('G3', c['median'] <= ref['median'] + NIGHT_DL,
             'G3 %s %s x %s: night body %.1f <= matte %.1f + %.1f' % (shape, f, m, c['median'], ref['median'], NIGHT_DL))
    return lines, fails


def rough_report(meta, cells):
    """Rough below polished (NO gate, the owner's 4(a)): per hour, shape and metal material, each rough metal finish's
    mean L* against the polished cell's. Returns the lines, the (below, total) count per hour and the exceptions per
    hour (each listed without needing a reason: "polished does not always mean shinier")."""
    fin = {f['id']: f for f in meta['finishes']}
    pol = fin.get(POLISHED)
    if pol is None:
        return ['ROUGH no %s finish on the board' % POLISHED], {}, {}
    rough = sorted(f['id'] for f in meta['finishes']
                   if f['id'] != POLISHED and f['metal'] >= METAL_AT and f['rough'] >= ROUGH_AT * pol['rough'])
    metals = sorted(m['id'] for m in meta['materials'] if m['mat'] == 'metal')
    lines = ['ROUGH finishes (T4 roughness >= %.1f x polished %.2f): %s' %
             (ROUGH_AT, pol['rough'], ' '.join('%s %.2f' % (r, fin[r]['rough']) for r in rough))]
    count, exc = {}, {}
    for h in meta['hours']:
        for s in meta['shapes']:
            for m in metals:
                p = cells.get((h, s, POLISHED, m))
                for r in rough:
                    c = cells.get((h, s, r, m))
                    if p is None or c is None:
                        continue
                    below = c['mean'] < p['mean']
                    b, t = count.get(h, (0, 0))
                    count[h] = (b + below, t + 1)
                    text = '%s %s %s x %s: mean %.1f vs polished %.1f (%+.1f)' % (h, s, r, m, c['mean'], p['mean'], c['mean'] - p['mean'])
                    lines.append('%s %s' % ('BELOW' if below else 'ABOVE', text))
                    if not below:
                        exc.setdefault(h, []).append(text)
    return lines, count, exc


def cmd_measure(d, out):
    rows, b = cmd_bands()
    meta = load_board(d)
    cells = measure_cells(d, meta)
    lines, fails = gates(meta, cells, b)
    os.makedirs(out, exist_ok=True)
    by_gate = {}
    for ln in lines:
        k = ln.split(' ')[1]
        p, f = by_gate.get(k, (0, 0))
        by_gate[k] = (p + ln.startswith('PASS'), f + ln.startswith('FAIL'))
    for k, (p, f) in sorted(by_gate.items()):
        print('[finish-gate] %s: %d pass, %d fail' % (k, p, f))
    # The per-finish summary at noon and night (mean over materials and shapes), the board's one-line read per row.
    for f in meta['finishes']:
        for hour in (NOON, NIGHT):
            cs = [c for (h, s, fi, m), c in cells.items() if h == hour and fi == f['id'] and c is not None]
            if cs:
                print('[finish-row] %-10s %-5s %-5s mean %5.1f p5 %5.1f spread %5.1f peak %5.1f lobe %.3f sparkle %.3f' %
                      (f['id'], group_of(f), hour, *(float(np.mean([c[k] for c in cs])) for k in ('mean', 'p5', 'spread', 'peak', 'lobe', 'sparkle'))))
    json.dump(dict(reference=rows, bands=b, cells=[dict(hour=h, shape=s, finish=f, material=m, **(c or {}))
                                                   for (h, s, f, m), c in sorted(cells.items())],
                   fails=fails), open(os.path.join(out, 'gates.json'), 'w'), indent=1)
    with open(os.path.join(out, 'gates.txt'), 'w') as fh:
        fh.write('\n'.join(lines) + '\n')
    rlines, rcount, rexc = rough_report(meta, cells)
    print('[finish-rough] ' + rlines[0])
    for h, (bl, t) in rcount.items():
        print('[finish-rough] %-9s %d of %d rough cells read below polished (no gate); %d exceptions' % (h, bl, t, t - bl))
    for e in rexc.get(NOON, []):
        print('[finish-rough] exception: ' + e)
    with open(os.path.join(out, 'rough.txt'), 'w') as fh:
        fh.write('\n'.join(rlines) + '\n')
    print('[finish-board] %d gate lines, %d fail; gates.txt and gates.json in %s' % (len(lines), len(fails), out))
    return fails


def cmd_selfcheck():
    """Each gate red on a fixture made to fail it, and green on one made to pass it (a gate that cannot go red proves
    nothing)."""
    _, b = cmd_bands()
    ok = True
    cp = 32
    fin = [dict(id='metal', **{'class': 'metal'}, metal=1.0, clearcoat=0.0, family='metal', rough=0.24),
           dict(id='matte', **{'class': 'matte'}, metal=0.0, clearcoat=0.0, family='cloth', rough=0.92),
           dict(id='lacquer', **{'class': 'named'}, metal=0.0, clearcoat=0.8, family='', rough=0.2)]
    meta = dict(cellPx=cp, finishes=fin, materials=[dict(id='steel', mat='metal')], matteFinish='matte')

    def cell(mean, p5, med, spread=40.0, peak=90.0, lobe=0.05, sparkle=0.1, lift=None):
        return dict(mean=mean, median=med, p5=p5, p95=p5 + spread, spread=spread, peak=peak, lobe=lobe, sparkle=sparkle,
                    lift=peak - med if lift is None else lift, n=100)
    coat = b['coat']
    mid = {k: sum(v) / 2 for k, v in coat.items()}
    cap, floor = b['_washout']['cap'], b['_washout']['floor']
    for name, cells, want in [
        ('washed metal', {('noon', 'sphere', 'metal', 'steel'): cell(cap + 5, floor + 5, cap)}, 'G2'),
        ('band-less sparkle', {('noon', 'sphere', 'metal', 'steel'): cell(cap - 10, floor - 10, cap - 10, sparkle=0.0)}, 'G1'),
        # A lacquer whose highlight barely rises over its own base: red on the RELATIVE coat band.
        ('flat coat', {('noon', 'sphere', 'lacquer', 'steel'): cell(40, 30, 40, spread=mid['spread'], peak=40 + coat['lift'][0] / 2,
                                                                    lobe=mid['lobe'], sparkle=mid['sparkle'])}, 'G1'),
    ]:
        _, fails = gates(meta, cells, b)
        red = any(f.startswith(want) for f in fails)
        print('[finish-self] %s: %s is %s' % (name, want, 'red (good)' if red else 'GREEN (the gate cannot fail)'))
        ok &= red
    good = {('noon', 'sphere', 'metal', 'steel'): cell(cap - 10, floor - 10, cap - 10, spread=sum(b['metal']['spread']) / 2,
                                                        peak=sum(b['metal']['peak']) / 2, lobe=sum(b['metal']['lobe']) / 2,
                                                        sparkle=sum(b['metal']['sparkle']) / 2),
            ('night', 'sphere', 'metal', 'steel'): cell(20, 10, 20), ('night', 'sphere', 'matte', 'steel'): cell(20, 10, 20),
            # A LIGHT lacquer (body 70 L*: its absolute peak is past the first run's coat peak band) whose lift is in the
            # relative band: green, as the owner's 4(c) reads it.
            ('noon', 'sphere', 'lacquer', 'steel'): cell(70, 55, 70, spread=mid['spread'], peak=70 + mid['lift'],
                                                         lobe=mid['lobe'], sparkle=mid['sparkle'])}
    _, fails = gates(meta, good, b)
    print('[finish-self] in-band fixture: %s' % ('green (good)' if not fails else 'RED: ' + '; '.join(fails)))
    ok &= not fails
    # G3 is information only: a glowing night metal prints a FAIL line but is never a failure.
    lines, fails = gates(meta, {('night', 'sphere', 'metal', 'steel'): cell(30, 10, 30),
                                ('night', 'sphere', 'matte', 'steel'): cell(20, 10, 20)}, b)
    g3 = any(ln.startswith('FAIL G3') for ln in lines) and not fails
    print('[finish-self] G3 information only: %s' % ('printed, not counted (good)' if g3 else 'WRONG'))
    ok &= g3
    # The rough count: one rough finish below polished, one above (1 of 2, one exception); blued is not rough (0.20 <
    # 2 x 0.12) and lacquer is not a metal finish, so neither is counted.
    rmeta = dict(finishes=[dict(id='polished', metal=1.0, rough=0.12), dict(id='oxidized', metal=1.0, rough=0.60),
                           dict(id='brushed', metal=1.0, rough=0.32), dict(id='blued', metal=1.0, rough=0.20),
                           dict(id='lacquer', metal=0.0, rough=0.9)],
                 materials=[dict(id='steel', mat='metal'), dict(id='cloth', mat='matte')], hours=['noon'], shapes=['sphere'])
    rc = {('noon', 'sphere', 'polished', 'steel'): cell(50, 20, 50), ('noon', 'sphere', 'oxidized', 'steel'): cell(45, 20, 45),
          ('noon', 'sphere', 'brushed', 'steel'): cell(55, 20, 55), ('noon', 'sphere', 'blued', 'steel'): cell(70, 20, 70),
          ('noon', 'sphere', 'lacquer', 'steel'): cell(70, 20, 70)}
    _, count, exc = rough_report(rmeta, rc)
    rgood = count.get('noon') == (1, 2) and len(exc.get('noon', [])) == 1 and 'brushed' in exc['noon'][0]
    print('[finish-self] rough count: %s %s' % (count.get('noon'), 'good' if rgood else 'WRONG'))
    ok &= rgood
    print('[finish-self] RESULT %s' % ('PASS' if ok else 'FAIL'))
    return ok


if __name__ == '__main__':
    a = sys.argv[1:]
    if not a or a[0] == 'bands':
        cmd_bands()
    elif a[0] == 'selfcheck':
        sys.exit(0 if cmd_selfcheck() else 1)
    elif a[0] == 'measure':
        d = a[1]
        out = a[a.index('--out') + 1] if '--out' in a else d
        sys.exit(1 if cmd_measure(d, out) else 0)
    else:
        print(__doc__)
        sys.exit(2)
