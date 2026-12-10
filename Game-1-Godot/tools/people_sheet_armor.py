# -*- coding: utf-8 -*-
"""
The armor sets' sheets (people and gear build spec, sections 11.1 and 12): `families` and `materials` (W2c: T2's gated
rows, T4's close half at eye8 and its distance half at game14 and eye14 - the bracket, the signature and T2's family rows
at steps 3 and 4 - T13's shoulder rows, the T11 sheet, blind-naming sheet #1 with its key; T3, T5 on the plate figure and
T33's lit row), with T4's distance-half self-check fixtures. Moved out of people_sheet.py by F1b (spec 14.1.2.5)
unchanged. The armor track owns this file: its later sets (`layers` and `slice-armor`, AR4h) register here, and never
in people_sheet.py, so the weapons track's sheets and these never share a file.
"""
import hashlib
import json
import math
import os
import textwrap

import numpy as np
from PIL import Image, ImageDraw

import people_sheet_common as C
from people_sheet_common import (CONTRAST_MIN, CONTRAST_VIEWS, COVER, IOU_DIFFERENT, IOU_SAME_WEIGHT, SYN_SS,
                                 _covered_rows, _crop_box, _mask_tile, _overlay, _rows, _tile, _union_box,
                                 edge_contrast, open2x2, region_band, region_iou, run_widths)
import body_sheet as bs  # noqa: E402  (on sys.path through people_sheet_common)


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



# ---------------------------------------------------------------------------------------------------
# The layered sets (task AR4h; spec 12.1 layers and slice-armor, 11.1 T48 (b, c), T50, T51, T52, T57;
# review 2c RV4R2-65 and RV4R2-69): the tier strips, the gaps, the seated, weight-ladder, lineup and exploded
# sheets, the T1/T4 overlay with Q, hull and area, the mail readability row and the noon / dusk / night strip.
# Every number here is PRINTED AS A FLAG (spec 14.1.4 AR4h: T48 (b, c), T50, T51, T52 and T57 print as flags;
# AR7b and GA gate them) - a flag goes to the problems list with its picture, and nothing here refuses a run.
# ---------------------------------------------------------------------------------------------------
# T48 (b) (spec 11.1): on the slot window's opened masks the contour quotient Q = 4 pi A / P^2 drops at least
# 8% from step 2 to step 3 in the best of game14 and eye14, front and three-quarter; from step 1 to step 4 the
# convex hull grows at most 10% and the area at most 12%. T48 (c) is T4's distance half (D89): the step-2 / step-3
# bracket (BRACKET_TILES2) and the step-1 / step-4 signature (SIGNATURE_IOU), each read in the same window.
Q_DROP_MIN = 0.08
HULL_GROW_MAX = 0.10
AREA_GROW_MAX = 0.12
T48_VIEWS = ('game14_front', 'game14_tq', 'eye14_front', 'eye14_tq')
# T50 (spec 11.1): heavy at least 0.020 tiles wider than padded and mail at the shoulder line and at least as wide at
# the chest line (eye14 front, half-widths), padded and mail at least light at the chest line, light's spaulder side at
# most medium + 0.005; heavy >= medium >= light in the HEAD, HANDS, LEGS and FEET windows. Outfits are ranked by their
# weight word. THE THIN METHOD (PROPOSAL rev 2 3.3, 3.6): weight reads from coverage and flare, never bulk. The
# shoulder margin is T50's own 0.020 (D122), kept as the spec writes it (a heavy meets it by the flare of its cascade);
# D82's kept outline gate is a different rule, the 4 px past the sleeve that the T13 rows above read. The chest line
# read as an ORDER (a thin heavy chest is the mail plus a 3-5 mm plate step) is a PROPOSAL, request AR4h-4: PROPOSAL 3.6
# and 8.2 Q2 do not retire T50's chest margin, so the order stands only until the owner records it as a T50 change
# (review rv-AR4h finding 3); this sheet prints the ladder, it gates nothing. WeightLadderTests reads the same rows.
LADDER_HEAVY_MARGIN = 0.020
LADDER_CHEST_MARGIN = 0.0
LADDER_LIGHT_SLACK = 0.005
WEIGHT_RANK = {'robes': 0, 'light': 1, 'medium': 2, 'padded': 2, 'mail': 2, 'heavy': 3}
# T51 (spec 11.1): at 28 tiles (LOD1) the chest weight rows (T2's CHEST crop) still read apart below this IoU.
T51_IOU_MAX = 0.88
# T57 (spec 11.1), the sheet's proxy: no INK pattern under 3 px period may show value variance over 0.03 in its region.
# Read here as the mean squared difference between the figure's display value and its 3x3 box mean over the figure's
# interior (eroded 2 px), per view: what a sub-3-px pattern that aliases adds. Printed beside the threshold.
T57_VAR_MAX = 0.03
T57_VIEWS = ('eye8_front', 'game14_front', 'eye28')
# The mail readability row (RV4R2-65): FW3b's dressed-figure numbers, the low ends (FW3-4).
FW3B_GAP_MIN = 28.9
FW3B_DE_MIN = 16.8
# THE FAR RUNG, DRILL F (PROPOSAL rev 2 3.6, owner-approved 2026-11-01; GATED as of row D1, PLAN_DELTA.md section 4,
# "Drill F, the far rung, on the ten worn archetypes": light and heavy at T1-T4, silhouette and value only, at game14,
# eye14 and a 40 px figure). Weight and the power bracket read from outline and value masses, never bulk. Between
# weights, T2's kept rows: different weights below IOU_DIFFERENT (0.85) and padded against mail below IOU_SAME_WEIGHT
# (0.92), on the outfit's region (a chest's CHEST, a head-to-toe figure's FIGURE), the better of front and
# three-quarter, at game14, eye14 and far40 (the 40 px figure: StripViews' far40_front/far40_tq, PeopleLab.Armor.cs).
# Between brackets, D89's kept signature (T1 against T4 outline-band IoU below 0.85) and the bracket boundary (T2
# against T3), with the area cap (PROPOSAL 4.8: the T4 silhouette at most 1.03 times T1's), at the same three rungs.
# The VALUE MASSES: L* (CIELAB) over the figure's interior at each far view, its 5th, 50th and 95th percentiles, the
# spread (p95 - p5) and the shares of the dark, mid and bright thirds; "a high tier has a wider value spread and a
# brighter fitting accent", so T1 and T4 are printed side by side. Every flag below (`problems.append`) fails the run
# (people_sheet.py's `return 1 if problems else 0`): this is the row's own gate, not a report.
FAR_VIEWS = {'game14': ('game14_front', 'game14_tq'), 'eye14': ('eye14_front', 'eye14_tq'),
             'far40': ('far40_front', 'far40_tq')}
FAR_AREA_MAX = 1.03
VALUE_DARK = 100.0 / 3.0
VALUE_BRIGHT = 200.0 / 3.0
# THE CAPTURE RULE (PROPOSAL rev 2 4.8): a figure is evidence of a look only when it was drawn through the real people
# shader with the INK inputs wired (PeopleLab.Armor.cs records `shader`); a figure drawn with the lite material, or a
# record from before the wiring, is refused from every sheet here and named in the problems. The INK clause is the
# lab's InkWiring, read off the built meshes, with its counts: a figure is refused when its `inkWired` is false, when
# a layered piece holds no inputs, when its assets' details want INK records and none was handed, or when the record
# carries no counts (a record of the constant-true producer, before review rv-AR4h's finding 1, cannot show its wiring
# and so is not evidence). These are the groups CaptureLayered draws; the mail, exploded and first-person rows are
# built by the same chain.
CAPTURE_GROUPS = ('strip', 'full', 'k1', 'lineup')


def capture_evidence(rec):
    """(ok, why) for one drawn layered record under the capture rule."""
    sh = rec.get('shader')
    if not isinstance(sh, dict):
        return False, 'no shader record (captured before the INK inputs were wired)'
    if not sh.get('inkWired'):
        return False, 'the INK inputs were not wired (%s of %s layered pieces held inputs; %s of %s wanted records handed)' % (
            sh.get('inkPiecesWired', '?'), sh.get('inkPieces', '?'), sh.get('inkRecordsHanded', '?'), sh.get('inkRecordsWanted', '?'))
    counts = ('inkPieces', 'inkPiecesWired', 'inkRecordsHanded', 'inkRecordsWanted')
    if not all(isinstance(sh.get(k), int) for k in counts):
        return False, 'the record carries no INK counts (written before the wiring was read off the meshes)'
    if sh['inkPiecesWired'] < sh['inkPieces']:
        return False, '%d of %d layered pieces were handed no INK inputs' % (sh['inkPieces'] - sh['inkPiecesWired'], sh['inkPieces'])
    if sh['inkRecordsWanted'] > 0 and sh['inkRecordsHanded'] == 0:
        return False, 'the layered assets want %d INK records and none was handed' % sh['inkRecordsWanted']
    if sh.get('lod0') != 'people-detail':
        return False, 'LOD0 drew with the %s material, not the people detail shader' % sh.get('lod0')
    return True, ''


def value_masses(rgb, mask):
    """The figure's value masses: L* p5, p50, p95, the spread and the dark / mid / bright shares over its interior
    (the mask eroded 1 px, so the anti-aliased rim is not read); None for a figure under 20 interior pixels."""
    inner = bs.erode(mask, 1)
    if inner.sum() < 20:
        return None
    L = bs._srgb_to_lab(rgb[inner])[..., 0]
    p5, p50, p95 = (float(x) for x in np.percentile(L, [5, 50, 95]))
    dark, bright = float((L < VALUE_DARK).mean()), float((L > VALUE_BRIGHT).mean())
    return {'p5': p5, 'p50': p50, 'p95': p95, 'spread': p95 - p5, 'dark': dark, 'mid': 1.0 - dark - bright, 'bright': bright}


def _vm_text(v):
    return 'L* %.0f/%.0f/%.0f spread %.0f, dark %.2f mid %.2f bright %.2f' % (v['p5'], v['p50'], v['p95'], v['spread'], v['dark'], v['mid'], v['bright']) if v else 'n/a'


def contour_quotient(b):
    """Q = 4 pi A / P^2 of a boolean mask (1 for a disk, lower for a ragged outline). P is the 4-neighbour boundary
    edge count times pi/4 (the Cauchy-Crofton mean over the two axes), so a pixelated disk reads close to 1 and the
    staircase of a slanted edge is not read as elaboration."""
    a = float(b.sum())
    if a == 0:
        return None
    p = np.pad(b, 1)
    edges = (p[1:, :] != p[:-1, :]).sum() + (p[:, 1:] != p[:, :-1]).sum()
    per = edges * math.pi / 4.0
    return 4.0 * math.pi * a / (per * per)


def hull_area(b):
    """The convex hull's area (px^2) of a boolean mask (Andrew's monotone chain over the outer pixel corners of each
    row's ends)."""
    ys, xs = np.nonzero(b)
    if len(ys) == 0:
        return 0.0
    pts = set()
    for y in np.unique(ys):
        row = xs[ys == y]
        for x in (row.min(), row.max() + 1):
            pts.add((float(x), float(y)))
            pts.add((float(x), float(y + 1)))
    pts = sorted(pts)

    def cross(o, a, b2):
        return (a[0] - o[0]) * (b2[1] - o[1]) - (a[1] - o[1]) * (b2[0] - o[0])
    lower, upper = [], []
    for p in pts:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], p) <= 0:
            lower.pop()
        lower.append(p)
    for p in reversed(pts):
        while len(upper) >= 2 and cross(upper[-2], upper[-1], p) <= 0:
            upper.pop()
        upper.append(p)
    h = lower[:-1] + upper[:-1]
    return 0.5 * abs(sum(h[i][0] * h[(i + 1) % len(h)][1] - h[(i + 1) % len(h)][0] * h[i][1] for i in range(len(h))))


def t48b(masks):
    """T48 (b) on {step: opened window mask} of ONE view: (Q per step, the 2-to-3 Q drop, the 1-to-4 hull and area
    growth, passes). A missing step reads None and fails."""
    q = {s: contour_quotient(m) for s, m in masks.items()}
    drop = (q[2] - q[3]) / q[2] if q.get(2) and q.get(3) is not None else None
    a1, a4 = (float(masks[1].sum()), float(masks[4].sum())) if 1 in masks and 4 in masks else (0.0, 0.0)
    h1, h4 = (hull_area(masks[1]), hull_area(masks[4])) if 1 in masks and 4 in masks else (0.0, 0.0)
    area = a4 / a1 - 1.0 if a1 > 0 else None
    hull = h4 / h1 - 1.0 if h1 > 0 else None
    ok = drop is not None and area is not None and hull is not None and drop >= Q_DROP_MIN and area <= AREA_GROW_MAX and hull <= HULL_GROW_MAX
    return q, drop, hull, area, ok


def half_width_at(mask, row, ppt, ground_x):
    """The figure's half-width (tiles) on one image row: the greater of the two sides' extents from the figure's
    axis column (the ground point's x), so a one-sided spaulder reads on its own side."""
    r = int(round(row))
    if mask is None or ppt <= 0 or r < 0 or r >= mask.shape[0]:
        return None
    xs = np.nonzero(mask[r])[0]
    if len(xs) == 0:
        return None
    return max(ground_x - xs.min(), xs.max() + 1 - ground_x) / ppt


def window_half_width(mask, proj, region):
    """The greatest half-width (tiles) inside a slot window's band (the HEAD, HANDS, LEGS and FEET rows of T50)."""
    band = region_band(mask, proj, region)
    if band is None:
        return None
    ppt = float(proj.get('pxPerTile') or 0)
    gx = float(proj['ground'][0])
    vals = [half_width_at(mask, r, ppt, gx) for r in range(int(math.ceil(band[0])), int(math.floor(band[1])) + 1)]
    vals = [v for v in vals if v is not None]
    return max(vals) if vals else None


def ladder_flags(widths):
    """T50 on {weight: {line: half-width}} (one step): the rows the present weights can be read on, each
    (rule, value, passes). heavy vs medium (padded, mail) at the shoulder and chest lines; medium vs light at the chest
    line; light's spaulder side vs medium at the shoulder line; heavy >= medium >= light in the four windows."""
    out = []
    med = [w for w in ('medium', 'padded', 'mail') if w in widths]
    def get(w, line):
        return widths.get(w, {}).get(line)
    for line in ('shoulder', 'chest'):
        if 'heavy' in widths and med:
            m = max(get(w, line) or 0 for w in med)
            h = get('heavy', line)
            margin = LADDER_HEAVY_MARGIN if line == 'shoulder' else LADDER_CHEST_MARGIN
            if h is not None:
                out.append(('heavy %s >= max(%s) + %.3f' % (line, ','.join(med), margin), h - m - margin, h >= m + margin))
    if 'light' in widths and med:
        for w in med:
            if get(w, 'chest') is not None and get('light', 'chest') is not None:
                out.append(('%s chest >= light chest' % w, get(w, 'chest') - get('light', 'chest'), get(w, 'chest') >= get('light', 'chest')))
        mins = [get(w, 'shoulder') for w in med if get(w, 'shoulder') is not None]
        if mins and get('light', 'shoulder') is not None:
            out.append(('light shoulder <= min(medium) + %.3f' % LADDER_LIGHT_SLACK, get('light', 'shoulder') - min(mins),
                        get('light', 'shoulder') <= min(mins) + LADDER_LIGHT_SLACK))
    ranked = sorted(widths, key=lambda w: WEIGHT_RANK.get(w, -1))
    for line in ('HEAD', 'HANDS', 'LEGS', 'FEET'):
        seq = [(w, get(w, line)) for w in ranked if get(w, line) is not None and w != 'robes']
        for (w1, v1), (w2, v2) in zip(seq, seq[1:]):
            if WEIGHT_RANK.get(w2, -1) > WEIGHT_RANK.get(w1, -1):
                out.append(('%s %s >= %s' % (line, w2, w1), v2 - v1, v2 >= v1))
    return out


def ink_variance(rgb, cover):
    """T57's proxy: the mean squared difference between display value and its 3x3 box mean over the figure's interior
    (the cover eroded 2 px), value 0-1; None on an empty interior."""
    v = rgb.max(axis=2)
    inner = bs.erode(cover, 2)
    if inner.sum() == 0:
        return None
    p = np.pad(v, 1, mode='edge')
    box = sum(p[dy:dy + v.shape[0], dx:dx + v.shape[1]] for dy in range(3) for dx in range(3)) / 9.0
    return float(((v - box) ** 2)[inner].mean())


def mail_flag(gap, de, mail_px):
    """The mail readability row's flag: no mail pixel is 'NO MAIL VISIBLE'; a gap or dE under FW3b's low end is
    'BELOW FW3b'; else ok."""
    if not mail_px:
        return 'NO MAIL VISIBLE'
    return 'BELOW FW3b' if abs(gap) < FW3B_GAP_MIN or de < FW3B_DE_MIN else 'ok'


def night_flag(times):
    """The strip's 'never glows at night' read: the armor's mean luma at night above its noon luma is a flag (the
    ground reflection and the edge sheen may lift an edge, never the body over daylight; D195, FW4w)."""
    by = {t['time']: t.get('figureLuma') for t in times}
    if by.get('night') is None or by.get('noon') is None:
        return None, True
    return by['night'] - by['noon'], by['night'] <= by['noon']


def _lay_load(d, name):
    p = os.path.join(d, name + '.png')
    return (bs.load_mask(p) >= COVER) if os.path.exists(p) else None


def _lay_rgb(d, name):
    p = os.path.join(d, name + '.png')
    return np.asarray(Image.open(p).convert('RGB'), dtype=np.float64) / 255.0 if os.path.exists(p) else None


def _proj_box(rec, view, half=1.1):
    """A square crop about the figure from its record (the view's ground point and pixel scale): 2.2 tiles a side,
    feet to above the crown, so every column of a strip shows the figure at its own capture resolution whatever the
    camera (a view with no mask, eye4 and the turntable, crops the same way)."""
    p = (rec.get('proj') or {}).get(view)
    if not p or not p.get('pxPerTile'):
        return None
    gx, gy, ppt = float(p['ground'][0]), float(p['ground'][1]), float(p['pxPerTile'])
    return (int(gx - half * ppt), int(gy - (2 * half - 0.1) * ppt), int(gx + half * ppt), int(gy + 0.1 * ppt))


def _wear_key(rec):
    return ' + '.join('%s.%s' % (w['slot'], w['outfit']) for w in rec.get('wear', []))


def _slot_region(rec):
    slots = {w['slot'] for w in rec.get('wear', [])}
    return 'FIGURE' if len(slots) > 1 else SLOT_REGION.get(next(iter(slots)), 'FIGURE') if slots else 'FIGURE'


def _window(mask, proj, region):
    """The mask cut to its slot window's rows (the region band, full width), opened 2x2 (T4's rule)."""
    if mask is None:
        return None
    band = region_band(mask, proj, region) if region != 'FIGURE' else (0, mask.shape[0] - 1, 0)
    if band is None:
        return None
    w = np.zeros_like(mask)
    r0, r1 = max(0, int(math.ceil(band[0]))), min(mask.shape[0] - 1, int(math.floor(band[1])))
    w[r0:r1 + 1] = mask[r0:r1 + 1]
    return open2x2(w)


# The examination sheet (D160, spec 12.1; AR4h's row): each layered subject at tiers 1-4, at eye4, eye8, game14 and eye14,
# front, three-quarter and back, every row beside its composed sentences (the armor-dump's, D126), so the reviewer sees
# which shared assets an outfit is made of. WHY HERE AND NOT THROUGH PeopleLab's `examine` driver: that driver draws its
# figures through the people path, which meshes a layered piece as the marked placeholder until the cut-over (request
# AR4h-1), so the layered sets' own strip figures - drawn on the layered chain, with exactly these views - are the
# examination's pictures. The layout is people_sheet.run_examine's: the sentence first, one crop per view column shared by
# the tiers (a tier that grew shows as bigger, as it would in play), and a close page with the eye4 rungs at capture
# resolution.
LAYERS_EXAMINE_VIEWS = tuple('%s_%s' % (rung, side) for rung in ('eye4', 'eye8', 'game14', 'eye14') for side in ('front', 'tq', 'back'))
LAYERS_EXAMINE_TEXT_W = 300
LAYERS_EXAMINE_WRAP = 46
LAYERS_EXAMINE_CLOSE_MAX = 720


def _layers_sentence_panel(lines, height):
    panel = Image.new('RGB', (LAYERS_EXAMINE_TEXT_W, height), (18, 18, 22))
    ImageDraw.Draw(panel).multiline_text((6, 6), '\n'.join(lines), fill=(235, 235, 235), font=bs.FONT, spacing=2)
    return panel


def _layers_box(recs, view):
    """One crop for a view column, shared by the tiers: the union of each tier's record box (_proj_box)."""
    boxes = [b for b in (_proj_box(r, view) for r in recs) if b is not None]
    if not boxes:
        return None
    return (min(b[0] for b in boxes), min(b[1] for b in boxes), max(b[2] for b in boxes), max(b[3] for b in boxes))


def _layers_examine(shot, sd, set_name, subjects, md, problems, written):
    md += ['### The examination sheet (D160: every picture beside its composed sentence)', '']
    for (group, race, wear), tiers in sorted(subjects.items()):
        recs = [tiers[t][1] for t in sorted(tiers)]
        views = [v for v in LAYERS_EXAMINE_VIEWS if any(v in (r.get('shots') or []) for r in recs)]
        if not views:
            continue
        boxes = {v: _layers_box(recs, v) for v in views}
        rows, close_rows = [], []
        close = [v for v in views if v.startswith('eye4_')]
        sides = {v: min(boxes[v][2] - boxes[v][0], LAYERS_EXAMINE_CLOSE_MAX) if boxes[v] else C.SHEET_TILE for v in close}
        for t in sorted(tiers):
            k, r = tiers[t]
            sentences = r.get('sentences') or []
            if not sentences:
                problems.append('%s examine: %s has no composed sentence (D160: every picture beside its sentence)' % (set_name, k))
            text = ['T%d  %s' % (t, k)]
            for sentence in sentences or ['NO SENTENCE']:
                text += textwrap.wrap(sentence, LAYERS_EXAMINE_WRAP)
            d = os.path.join(sd, k)
            tiles = [_tile(os.path.join(d, v + '.png'), '%s T%d' % (v, t), boxes[v]) for v in views]
            rows.append(bs._row([_layers_sentence_panel(text, max(C.SHEET_TILE + 14, 14 * len(text) + 12))] + tiles))
            if close:
                ctiles = [_tile(os.path.join(d, v + '.png'), '%s T%d' % (v, t), boxes[v], size=sides[v]) for v in close]
                close_rows.append(bs._row([_layers_sentence_panel(text, max(max(x.height for x in ctiles), 14 * len(text) + 12))] + ctiles))
        name = 'examine_%s_%s_%s_%s.png' % (set_name, group, race, wear.replace(' + ', '_'))
        bs._stack(rows, '%s examine: %s on %s, tiers %s; views %s (one crop per view column, shared by the tiers)'
                  % (set_name, wear, race, ', '.join(str(t) for t in sorted(tiers)), ', '.join(views))).save(os.path.join(shot, name))
        written.append(name)
        md.append('- `%s`' % name)
        if close_rows:
            cname = name[:-len('.png')] + '.close.png'
            bs._stack(close_rows, '%s examine (close): %s on %s; eye4 front, three-quarter and back at capture resolution (LOD-H)'
                      % (set_name, wear, race)).save(os.path.join(shot, cname))
            written.append(cname)
            md.append('- `%s` (the close rungs at capture resolution)' % cname)
    md.append('')


def run_layers(shot, raw, md, problems, set_name='layers'):
    figs = {k.split(':', 1)[1]: v for k, v in raw.get('figures', {}).items() if v.get('set') == set_name and ':' in k}
    sd = os.path.join(shot, set_name)
    md += ['## %s (AR4h)' % set_name, '',
           'Layered figures drawn on the posed bare body (PeopleLab.Armor.cs). Every number below is a FLAG for the step report '
           '(T48 (b, c), T50, T51, T52, T57 print as flags; AR7b and GA gate them).', '']
    for k, r in sorted(figs.items()):
        for e in r.get('errors', []):
            problems.append('%s %s: %s' % (set_name, k, e))
    # The capture rule (PROPOSAL 4.8): a drawn figure that is not evidence of a look is refused from every sheet.
    refused = []
    for k, r in sorted(figs.items()):
        if r.get('group') in CAPTURE_GROUPS and r.get('proj'):
            ok, why = capture_evidence(r)
            if not ok:
                refused.append(k)
                problems.append('%s %s: refused, not evidence of a look (PROPOSAL 4.8): %s' % (set_name, k, why))
    for k in refused:
        del figs[k]
    if refused:
        md += ['%d figure(s) refused by the capture rule (PROPOSAL 4.8): %s' % (len(refused), ', '.join(refused)), '']
    strips = {k: r for k, r in figs.items() if r.get('group') in ('strip', 'full', 'k1')}
    subjects = {}
    for k, r in strips.items():
        key = (r.get('group'), r.get('race'), _wear_key(r))
        subjects.setdefault(key, {})[r['wear'][0]['tier']] = (k, r)
    written = []

    # T52 and the build rows: vertices per level, INK records, build ms, and the degrade lines a look printed.
    md += ['### Budgets (T52, spec 13; printed)', '', '| figure | LOD0 / LOD1 / LOD2 / LOD-H verts | INK records | build ms | degraded |', '|---|---|---|---|---|']
    for k, r in sorted(strips.items()):
        v = r.get('verts') or [0, 0, 0, 0]
        deg = sum(1 for n in r.get('notices', []) if 'degraded' in n)
        md.append('| %s | %s | %s | %.0f | %d |' % (k, ' / '.join(str(x) for x in v), r.get('inkRecords'), r.get('buildMs') or 0, deg))
        if v[0] > 14000 or v[1] > 4000 or v[2] > 1400:
            problems.append('%s %s: T52 flag: vertices %s over the look budget 14000 / 4000 / 1400 (spec 13; fidelity first: reported, never cut)' % (set_name, k, '/'.join(str(x) for x in v[:3])))
    md.append('')

    # The close rung (PROPOSAL rev 2 3.9; reported): the INK records each figure's pieces were handed, the records that
    # survived LOD0's assembly (eye8 draws LOD0), and every placed module's depth at lod0 and lodH. Today's numbers are
    # the baseline the thin build must meet or beat ("at least today's count of INK and film records"); film is 0 until
    # FIN-2 makes the form.
    words = ('sil', 'relief', 'crease', 'ink', 'finish', 'none')
    md += ['### The close rung (PROPOSAL 3.9: INK and film record counts; reported, the baseline the thin build must keep)', '',
           '| figure | INK inputs (border / band / field) | assembled LOD0 | film | modules | lod0 %s | lodH %s |' % ('/'.join(words), '/'.join(words)),
           '|---|---|---|---|---|---|---|']
    for k, r in sorted(strips.items()):
        c = r.get('close')
        if not c:
            md.append('| %s | (no close record) | | | | | |' % k)
            continue
        kinds = c.get('inkKinds') or {}
        md.append('| %s | %d (%s) | %d | %d | %d | %s | %s |' % (
            k, c.get('inkInputs', 0), ' / '.join(str(kinds.get(x, 0)) for x in ('border', 'band', 'field')), c.get('assembledLod0', 0),
            c.get('film', 0), c.get('modules', 0), '/'.join(str((c.get('lod0') or {}).get(w, 0)) for w in words),
            '/'.join(str((c.get('lodH') or {}).get(w, 0)) for w in words)))
    md.append('')

    # Tier strips: one sheet per subject, the tiers as rows, the read ladder as columns.
    cols = ('eye4_front', 'eye8_tq', 'eye14_front', 'game14_front', 'game28', 'turn_045')
    md += ['### Tier strips (T48, T49, T60: finer up close, never bigger)', '']
    for (group, race, wear), tiers in sorted(subjects.items()):
        rows = []
        for t in sorted(tiers):
            k, r = tiers[t]
            d = os.path.join(sd, k)
            tiles = [_tile(os.path.join(d, c + '.png'), '%s T%d' % (c, t), _proj_box(r, c)) for c in cols]
            rows.append(bs._row(tiles))
        name = 'strip_%s_%s_%s.png' % (group, race, wear.replace(' + ', '_'))
        if rows:
            bs._stack(rows, '%s %s on %s: tiers %s (rows); eye4 is LOD-H, game28 LOD1' % (set_name, wear, race, ', '.join(str(t) for t in sorted(tiers)))).save(os.path.join(shot, name))
            written.append(name)
            md.append('- `%s`' % name)
    md.append('')

    _layers_examine(shot, sd, set_name, subjects, md, problems, written)

    # T48 (b, c) and the T1/T4 overlay with Q, hull and area.
    md += ['### T48 (b, c): outline elaboration, never bulk (flags)', '',
           'D89\'s bracket (XOR >= 0.012 tiles^2) is RETIRED by PROPOSAL rev 2 3.6 (thin, flat outline changes add almost no area): '
           'it is printed for the record and no longer in the verdict. The signature (IoU < 0.85) stays, and PROPOSAL 4.8\'s area cap '
           '(T4 at most 1.03 x T1) is read beside it.', '',
           '| subject | view | Q T1-T4 | Q drop 2->3 | hull 1->4 | area 1->4 | bracket 2/3 tiles^2 (retired) | signature IoU 1/4 | verdict |', '|---|---|---|---|---|---|---|---|---|']
    for (group, race, wear), tiers in sorted(subjects.items()):
        if not all(t in tiers for t in (1, 2, 3, 4)):
            continue
        region = _slot_region(tiers[1][1])
        best = None
        for view in T48_VIEWS:
            masks, projs = {}, {}
            for t in (1, 2, 3, 4):
                k, r = tiers[t]
                m = _lay_load(os.path.join(sd, k), 'mask_' + view)
                p = (r.get('proj') or {}).get(view)
                if m is None or p is None:
                    break
                w = _window(m, p, region)
                if w is None:
                    break
                masks[t], projs[t] = w, p
            if len(masks) < 4:
                continue
            q, drop, hull, area, ok = t48b(masks)
            ppt = float(projs[2].get('pxPerTile') or 0)
            brk, _ = bracket_area(masks[2], masks[3], masks[2] | masks[3], masks[2] | masks[3], ppt) if ppt else (None, None)
            sig = signature_iou(masks[1], masks[4], masks[1] | masks[4], masks[1] | masks[4])
            okc = sig is not None and sig < SIGNATURE_IOU
            ok48 = area is not None and area + 1.0 <= FAR_AREA_MAX
            md.append('| %s %s | %s | %s | %s | %s | %s | %s | %s | %s |' % (
                wear, race, view, ' '.join(bs.fmt(q[t]) for t in (1, 2, 3, 4)), bs.fmt(drop), bs.fmt(hull), bs.fmt(area),
                bs.fmt(brk, 4), bs.fmt(sig), ('b ok' if ok else 'b FLAG') + ', ' + ('c ok' if okc else 'c FLAG') + ', ' + ('area<=1.03 ok' if ok48 else 'area>1.03 FLAG')))
            if best is None or (ok and okc and not best[0]):
                best = (ok and okc, view, masks)
        if best is None:
            continue
        if not best[0]:
            problems.append('%s %s on %s: T48 (b, c) flag in every view (best %s); see the overlay' % (set_name, wear, race, best[1]))
        masks = best[2]
        box = _union_box([masks[1].astype(float), masks[4].astype(float)])
        ov = _overlay([masks[1].astype(float), masks[4].astype(float)], [(1, 0.3, 0.3), (0.3, 0.9, 1)], box, 'T1 red / T4 cyan %s' % best[1], size=360)
        name = 'overlay_%s_%s_%s.png' % (group, race, wear.replace(' + ', '_'))
        ov.save(os.path.join(shot, name))
        written.append(name)
    md.append('')

    # THE FAR RUNG, DRILL F (PROPOSAL rev 2 3.6; GATED, row D1): weights by outline, brackets by outline and value,
    # at game14, eye14 and far40 (the 40 px figure).
    md += ['### Drill F, the far rung (row D1: weight and bracket from outline and value masses, never bulk, at '
           'game14, eye14 and a 40 px figure; GATED, over every captured subject - the ten worn archetypes '
           '(the strip group: each slot\'s light and heavy, T1-T4) plus any full head-to-toe or k1 figure present)', '']
    # (1) Between weights: two subjects of one slot set and one race at the same tier, by their region's IoU.
    def weight_of(wear):
        return wear.split(' + ')[0].split('.', 1)[1] if '.' in wear else wear
    groups = {}
    for (group, race, wear), tiers in subjects.items():
        groups.setdefault((group, race, ' + '.join(w.split('.')[0] for w in wear.split(' + '))), []).append((wear, tiers))
    md += ['Between weights (T2\'s kept rows: different weights below %.2f, padded against mail below %.2f; the better of front and '
           'three-quarter):' % (IOU_DIFFERENT, IOU_SAME_WEIGHT), '']
    nweights = 0
    for (group, race, slots), members in sorted(groups.items()):
        members = sorted(members)
        region = 'FIGURE' if group in ('full', 'k1') else _slot_region(next(iter(members[0][1].values()))[1])
        for i in range(len(members)):
            for j in range(i + 1, len(members)):
                (wa, ta), (wb, tb) = members[i], members[j]
                same = {weight_of(wa), weight_of(wb)} == {'padded', 'mail'}
                limit = IOU_SAME_WEIGHT if same else IOU_DIFFERENT
                for t in sorted(set(ta) & set(tb)):
                    cells = []
                    for rung, views in FAR_VIEWS.items():
                        vals = []
                        for view in views:
                            ma, mb = _lay_load(os.path.join(sd, ta[t][0]), 'mask_' + view), _lay_load(os.path.join(sd, tb[t][0]), 'mask_' + view)
                            pa, pb = (ta[t][1].get('proj') or {}).get(view), (tb[t][1].get('proj') or {}).get(view)
                            if ma is not None and mb is not None and pa and pb:
                                v = region_iou(ma, pa, mb, pb, region)
                                if v is not None:
                                    vals.append(v)
                        if vals:
                            v = min(vals)
                            cells.append('%s %s %s' % (rung, bs.fmt(v), 'ok' if v < limit else 'FLAG'))
                            if v >= limit:
                                problems.append('%s Drill F far rung: T%d %s vs %s on %s read alike at %s (%s IoU %s, below %.2f wanted)'
                                                % (set_name, t, wa, wb, race, rung, region, bs.fmt(v), limit))
                    if cells:
                        nweights += 1
                        md.append('- T%d %s vs %s on %s (%s): %s' % (t, wa, wb, race, region, '; '.join(cells)))
    if nweights == 0:
        md.append('- (one weight per slot set on this root: no weight pair to read)')
    md.append('')
    # (2) Between brackets and (3) the value masses, per subject.
    md += ['Between brackets (D89\'s signature T1/T4 below %.2f kept; T2/T3 the bracket boundary; area T4/T1 at most %.2f, PROPOSAL 4.8) '
           'and the value masses at T1 and T4 (L* p5/p50/p95, spread, dark/mid/bright shares; a high tier reads a wider spread and a brighter accent):'
           % (SIGNATURE_IOU, FAR_AREA_MAX), '']
    for (group, race, wear), tiers in sorted(subjects.items()):
        if not all(t in tiers for t in (1, 2, 3, 4)):
            continue
        lines_ = []
        for rung, views in FAR_VIEWS.items():
            best = None
            for view in views:
                ms = {t: _lay_load(os.path.join(sd, tiers[t][0]), 'mask_' + view) for t in (1, 2, 3, 4)}
                if any(m is None for m in ms.values()):
                    continue
                o = {t: open2x2(m) for t, m in ms.items()}
                full_ = {t: np.ones_like(m) for t, m in o.items()}
                sig14 = signature_iou(o[1], o[4], full_[1], full_[4])
                sig23 = signature_iou(o[2], o[3], full_[2], full_[3])
                ratio = float(o[4].sum()) / float(o[1].sum()) if o[1].sum() else None
                if best is None or sig14 < best[1]:
                    best = (view, sig14, sig23, ratio)
            if best is None:
                continue
            view, sig14, sig23, ratio = best
            okr = ratio is not None and ratio <= FAR_AREA_MAX
            lines_.append('%s (%s): IoU T1/T4 %s %s, T2/T3 %s, area T4/T1 %s %s' % (
                rung, view, bs.fmt(sig14), 'ok' if sig14 < SIGNATURE_IOU else 'FLAG', bs.fmt(sig23), bs.fmt(ratio), 'ok' if okr else 'FLAG'))
            if sig14 >= SIGNATURE_IOU:
                problems.append('%s Drill F far rung: %s on %s, T1 and T4 share their outline at %s (IoU %s; the bracket must read by outline profile, PROPOSAL 3.6)'
                                % (set_name, wear, race, rung, bs.fmt(sig14)))
            if not okr:
                problems.append('%s Drill F far rung: %s on %s, the T4 silhouette is %s x T1\'s at %s (PROPOSAL 4.8: at most %.2f)'
                                % (set_name, wear, race, bs.fmt(ratio), rung, FAR_AREA_MAX))
        for view in ('game14_front', 'eye14_front', 'far40_front'):
            vm = {}
            for t in (1, 4):
                rgb, m = _lay_rgb(os.path.join(sd, tiers[t][0]), view), _lay_load(os.path.join(sd, tiers[t][0]), 'mask_' + view)
                if rgb is not None and m is not None and rgb.shape[:2] == m.shape:
                    vm[t] = value_masses(rgb, m)
            if vm.get(1) and vm.get(4):
                lines_.append('%s values T1 %s | T4 %s | spread %+.0f, p95 %+.0f' % (
                    view, _vm_text(vm[1]), _vm_text(vm[4]), vm[4]['spread'] - vm[1]['spread'], vm[4]['p95'] - vm[1]['p95']))
        if lines_:
            md.append('- %s on %s (%s):' % (wear, race, group))
            md += ['  - ' + x for x in lines_]
    md.append('')

    # T50: the weight ladder's half-widths at each step (eye14 front) and its rows.
    md += ['### T50: the weight ladder (eye14 front; flags)', '']
    by_step = {}
    for (group, race, wear), tiers in subjects.items():
        if group != 'strip' or race != 'planoman':
            continue
        for t, (k, r) in tiers.items():
            m = _lay_load(os.path.join(sd, k), 'mask_eye14_front')
            p = (r.get('proj') or {}).get('eye14_front')
            if m is None or p is None:
                continue
            slot, outfit = r['wear'][0]['slot'], r['wear'][0]['outfit']
            ppt, gx = float(p.get('pxPerTile') or 0), float(p['ground'][0])
            row = by_step.setdefault(t, {}).setdefault(outfit, {})
            if slot == 'chestplate':
                sh, ch = _rows(p, 'arm.R.0', 'arm.L.0'), _rows(p, 'spine.2')
                if sh:
                    row['shoulder'] = half_width_at(m, min(sh), ppt, gx)
                if ch:
                    row['chest'] = half_width_at(m, max(ch), ppt, gx)
            region = SLOT_REGION.get(slot)
            if region in ('HEAD', 'HANDS', 'LEGS', 'FEET'):
                row[region] = window_half_width(m, p, region)
    for t in sorted(by_step):
        md.append('- step %d: %s' % (t, '; '.join('%s %s' % (o, ', '.join('%s %s' % (l, bs.fmt(v)) for l, v in sorted(ls.items()))) for o, ls in sorted(by_step[t].items()))))
        for rule, value, ok in ladder_flags(by_step[t]):
            md.append('  - %s: %s %s' % (rule, bs.fmt(value), 'ok' if ok else 'FLAG'))
            if not ok:
                problems.append('%s T50 flag at step %d: %s (%s)' % (set_name, t, rule, bs.fmt(value)))
        if len([o for o in by_step[t] if o in WEIGHT_RANK]) < 3:
            md.append('  - (fewer than three weights on this root: the ladder rows that need the missing weights are not read)')
    md.append('')

    # T51: the chest weight rows at 28 tiles (LOD1).
    md += ['### T51: silhouettes at 28 tiles, LOD1 (flags)', '']
    chests = {}
    for (group, race, wear), tiers in subjects.items():
        if group == 'strip' and race == 'planoman' and wear.startswith('chestplate.'):
            chests[wear] = tiers
    names = sorted(chests)
    for t in (1, 2, 3, 4):
        for i in range(len(names)):
            for j in range(i + 1, len(names)):
                a, b2 = chests[names[i]].get(t), chests[names[j]].get(t)
                if not a or not b2:
                    continue
                vals = []
                for view in ('game28', 'eye28'):
                    ma, mb = _lay_load(os.path.join(sd, a[0]), 'mask_' + view), _lay_load(os.path.join(sd, b2[0]), 'mask_' + view)
                    pa, pb = (a[1].get('proj') or {}).get(view), (b2[1].get('proj') or {}).get(view)
                    if ma is None or mb is None or pa is None or pb is None:
                        continue
                    vals.append(region_iou(ma, pa, mb, pb, 'CHEST'))
                vals = [v for v in vals if v is not None]
                if not vals:
                    continue
                v = min(vals)
                ok = v < T51_IOU_MAX
                md.append('- T%d %s vs %s: CHEST IoU %s (below %.2f) %s' % (t, names[i], names[j], bs.fmt(v), T51_IOU_MAX, 'ok' if ok else 'FLAG'))
                if not ok:
                    problems.append('%s T51 flag: T%d %s vs %s read alike at 28 tiles (CHEST IoU %s)' % (set_name, t, names[i], names[j], bs.fmt(v)))
    if len(names) < 2:
        md.append('- (one chest outfit on this root: no weight row to read)')
    md.append('')

    # T57: INK aliasing proxy at eye8, game14 and 28 tiles.
    md += ['### T57: INK aliasing proxy (value variance against its 3x3 mean, interior; flag over %.2f)' % T57_VAR_MAX, '']
    worst = []
    for k, r in sorted(strips.items()):
        d = os.path.join(sd, k)
        for view in T57_VIEWS:
            rgb, m = _lay_rgb(d, view), _lay_load(d, 'mask_' + view)
            if rgb is None or m is None:
                continue
            v = ink_variance(rgb, m)
            if v is None:
                continue
            worst.append((v, k, view))
            if v > T57_VAR_MAX:
                problems.append('%s T57 flag: %s %s value variance %.4f over %.2f (a sub-3-px pattern may alias)' % (set_name, k, view, v, T57_VAR_MAX))
    for v, k, view in sorted(worst, reverse=True)[:8]:
        md.append('- %s %s: %.4f' % (k, view, v))
    md.append('')

    # The gaps sheet: close-ups at the joints of every head-to-toe figure (eye4 LOD-H and eye8), front, tq and back.
    gaps = (('armhole', ('arm.R.0',)), ('elbow pit', ('arm.R.1',)), ('below the fauld', ('leg.R.0', 'leg.L.0')),
            ('between the tassets', ('leg.R.0', 'leg.L.0')), ('knee pit', ('leg.R.1',)), ('nape', ('neck.0',)))
    rows = []
    for k, r in sorted(strips.items()):
        if r.get('group') != 'full':
            continue
        for view in ('eye4_front', 'eye4_tq', 'eye4_back', 'eye8_front', 'eye8_tq', 'eye8_back'):
            p = (r.get('proj') or {}).get(view)
            if not p:
                continue
            tiles = []
            ppt = float(p.get('pxPerTile') or 0)
            for gname, joints in gaps:
                js = [p['joints'][j] for j in joints if j in p.get('joints', {})]
                if not js or ppt <= 0:
                    continue
                cx = sum(j[0] for j in js) / len(js)
                cy = sum(j[1] for j in js) / len(js) + (0.12 * ppt if gname == 'below the fauld' else 0)
                half = 0.22 * ppt
                tiles.append(_tile(os.path.join(sd, k, view + '.png'), '%s %s' % (gname, view), (int(cx - half), int(cy - half), int(cx + half), int(cy + half)), size=180))
            if tiles:
                rows.append(bs._row(tiles))
    if rows:
        name = '%s_gaps.png' % set_name
        bs._stack(rows, '%s: the gaps (armhole, elbow pit, below the fauld, between the tassets, knee pit, nape), every head-to-toe figure; the mail shows underneath and nowhere else (T46)' % set_name).save(os.path.join(shot, name))
        written.append(name)
        md += ['### The gaps sheet', '', '- `%s`' % name, '']

    # The seated sheet: chest outfits at steps 1 and 4 from the side and from below the shoulder.
    rows = [bs._row([_tile(os.path.join(sd, k, v + '.png'), '%s %s' % (k, v)) for v in ('seat_side', 'seat_below')])
            for k, r in sorted(strips.items()) if 'seat_side' in (r.get('shots') or [])]
    if rows:
        name = '%s_seated.png' % set_name
        bs._stack(rows, '%s: seated (eye4 side, and from below the shoulder): no sky between a layer and what is under it (T45), the crease under every edge (T59)' % set_name).save(os.path.join(shot, name))
        written.append(name)
        md += ['### The seated sheet', '', '- `%s`' % name, '']

    # The fit lineup and the K1 row.
    lineup = {k: r for k, r in figs.items() if r.get('group') == 'lineup'}
    by_wear = {}
    for k, r in lineup.items():
        by_wear.setdefault(_wear_key(r), []).append((r.get('race'), k))
    rows = [bs._row([_tile(os.path.join(sd, k, v + '.png'), '%s %s' % (race, v), _proj_box(lineup[k], v))
                     for race, k in sorted(lst) for v in ('eye14_front', 'game14_tq')]) for w, lst in sorted(by_wear.items())]
    if rows:
        name = '%s_lineup.png' % set_name
        bs._stack(rows, '%s: the fit lineup, every outfit at step 3 on every people (T47: every people wears it; no name feature hidden)' % set_name).save(os.path.join(shot, name))
        written.append(name)
        md += ['### The fit lineup', '', '- `%s`' % name, '']

    # The exploded strata, each frame with the outfit sentences.
    md += ['### The exploded strata (T3)', '']
    for k, r in sorted(figs.items()):
        if r.get('group') != 'exploded':
            continue
        frames = r.get('frames') or []
        tiles = [_tile(os.path.join(sd, k, '%s_eye8_tq.png' % f['name']), '+ %s' % f['strata'][-1], None, size=240) for f in frames]
        if tiles:
            name = '%s_%s.png' % (set_name, k)
            bs._stack([bs._row(tiles)], '%s %s: the strata added one by one (eye8 three-quarter)' % (set_name, k)).save(os.path.join(shot, name))
            written.append(name)
            md += ['- `%s`: %s' % (name, ' | '.join('%s: %d pieces' % (f['name'], len(f['pieces'])) for f in frames)), '', '```'] + \
                  [s for s in r.get('sentences', [])] + ['```', '']

    # The mail readability row and the noon / dusk / night strip.
    for k, r in sorted(figs.items()):
        if r.get('group') != 'mail':
            continue
        md += ['### The mail readability row: %s (RV4R2-65; FW3b\'s dressed figures read %.1f-35.8 luma and dE %.1f-18.4)' % (r.get('outfit'), FW3B_GAP_MIN, FW3B_DE_MIN), '',
               '| tier | view | AO | mail px | mail luma | plate luma | gap | dE | mail vs soft dE | flag |', '|---|---|---|---|---|---|---|---|---|---|']
        for row in r.get('rows', []):
            pl, so = row['plate'], row['soft']
            flag = mail_flag(pl['lumaGap'], pl['dE'], pl['mailPx'])
            md.append('| T%d | %s | %s | %d | %s | %s | %s | %s | %s | %s |' % (row['tier'], row['view'], 'on' if row['ao'] else 'off', pl['mailPx'],
                      pl['mailLuma'], pl['plateLuma'], pl['lumaGap'], pl['dE'], so['dE'], flag))
            if flag != 'ok':
                problems.append('%s mail row flag: %s T%d %s AO %s: %s (gap %s luma, dE %s)' % (set_name, r.get('outfit'), row['tier'], row['view'],
                                                                                              'on' if row['ao'] else 'off', flag, pl['lumaGap'], pl['dE']))
        times = r.get('times') or []
        if times:
            lift, ok = night_flag([t for t in times if t['view'] == 'eye8'])
            md += ['', 'The noon / dusk / night strip (T4, `%s/%s/tod_strip.png`; RV4R2-69): the armor\'s mean luma and the mail-vs-plate read per time:' % (set_name, k), '']
            for t in times:
                md.append('- %s %s: armor luma %s; mail vs plate gap %s, dE %s' % (t['time'], t['view'], t['figureLuma'], t['plate']['lumaGap'], t['plate']['dE']))
            if not ok:
                problems.append('%s strip flag: %s at night the armor is %s luma brighter than at noon (it must never glow at night)' % (set_name, r.get('outfit'), bs.fmt(lift)))
            md.append('')

    # The first-person arm rows (stand-ins until I2).
    fp = {k: r for k, r in figs.items() if r.get('group') == 'fp'}
    if fp:
        md += ['### First-person arm rows (fp42; stand-ins until I2; CP1 picture 11)', '']
        rows = []
        for k, r in sorted(fp.items()):
            for row in r.get('rows', []):
                md.append('- %s %s: %d arm vertices (look %d), build %.0f ms - %s' % (k, row['row'], row['verts'], row['lookVerts'], row.get('buildMs') or 0, row['label']))
            rows.append(bs._row([_tile(os.path.join(sd, k, 'fp42_%s.png' % n), '%s %s' % (k, n), None, size=320) for n in ('lodh', 'lodv')]))
        name = '%s_fp42.png' % set_name
        bs._stack(rows, '%s: the first-person forearm at fp42, LOD-H arm subset and probe LOD-V (STAND-INS UNTIL I2)' % set_name).save(os.path.join(shot, name))
        written.append(name)
        md.append('')
    print('[people_sheet] %s: %d figures, %d sheets' % (set_name, len(figs), len(written)))


def run_slice_armor(shot, raw, md, problems):
    run_layers(shot, raw, md, problems, set_name='slice-armor')


def _self_check_layers(report, lines):
    """AR4h's fixtures (spec 14.1.4 AR4h: people_sheet.py --self-check fails on each new fixture): T48 (b) on a T4 that
    only grows (Q unchanged, area +20%) and on a step 3 that only adds a band (Q flat), beside a step ladder that
    elaborates the outline; T50 on the w17 M2 kit (mail 0.280 against heavy 0.246) beside a ladder that holds; the
    mail readability row on a mail read under FW3b's numbers beside one inside them; the strip's night read on an
    armor brighter at night than at noon beside one that darkens; and Q itself on a disk (about 1)."""
    ppt = GAME14_PPT
    torso = [('poly', [(-0.20, 1.40), (0.20, 1.40), (0.16, 0.74), (-0.16, 0.74)])]
    def grown(k):
        return [('poly', [(-0.20 * k, 1.40), (0.20 * k, 1.40), (0.16 * k, 0.74), (-0.16 * k, 0.74)])]
    def notched(depth):
        pts = [(-0.20, 1.40), (0.20, 1.40)]
        n = 6
        for i in range(n + 1):
            y = 1.40 - (1.40 - 0.74) * i / n
            x = 0.20 - 0.04 * i / n
            pts.append((x - (depth if i % 2 else 0), y))
        pts += [(-0.16, 0.74)]
        for i in range(n, -1, -1):
            y = 1.40 - (1.40 - 0.74) * i / n
            x = -(0.20 - 0.04 * i / n)
            pts.append((x + (depth if i % 2 else 0), y))
        return [('poly', pts)]
    base = _syn_at(torso)
    only_grows = {1: base, 2: base, 3: _syn_at(grown(1.10)), 4: _syn_at(grown(1.20))}
    _q, _d, _h, area, ok = t48b(only_grows)
    report('T48 (b): a T4 that only grows (Q flat, area +20%)', True, area, ok, 'area<=%.2f and Q drop>=%.2f' % (AREA_GROW_MAX, Q_DROP_MIN))
    band = {1: base, 2: base, 3: _syn_at(torso + [('rect', [(-0.205, 1.05), (0.205, 1.09)])]), 4: _syn_at(torso + [('rect', [(-0.205, 1.05), (0.205, 1.09)])])}
    _q, drop, _h, _a, ok = t48b(band)
    report('T48 (b): a step 3 that only adds a band (Q flat)', True, drop, ok, 'Q drop>=%.2f' % Q_DROP_MIN)
    good = {1: base, 2: base, 3: _syn_at(notched(0.035)), 4: _syn_at(notched(0.04))}
    _q, drop, _h, _a, ok = t48b(good)
    report('  control: steps 3-4 notch the outline (elaborate, not grow)', False, drop, ok, 'Q drop>=%.2f' % Q_DROP_MIN)
    m2 = ladder_flags({'heavy': {'shoulder': 0.246, 'chest': 0.240}, 'mail': {'shoulder': 0.280, 'chest': 0.262}})
    v = min(x[1] for x in m2)
    report('T50: the w17 M2 kit (mail 0.280 vs heavy 0.246)', True, v, all(x[2] for x in m2), 'heavy>=mail+%.3f' % LADDER_HEAVY_MARGIN)
    fine = ladder_flags({'heavy': {'shoulder': 0.300, 'chest': 0.290}, 'mail': {'shoulder': 0.270, 'chest': 0.262}})
    report('  control: heavy 0.300 over mail 0.270', False, min(x[1] for x in fine), all(x[2] for x in fine), 'heavy>=mail+%.3f' % LADDER_HEAVY_MARGIN)
    report('mail row: mail 12 luma under plate, dE 6', True, 12.0, mail_flag(12.0, 6.0, 900) == 'ok', 'gap>=%.1f dE>=%.1f' % (FW3B_GAP_MIN, FW3B_DE_MIN))
    report('  control: mail 31 luma under plate, dE 17.5', False, 31.0, mail_flag(31.0, 17.5, 900) == 'ok', 'gap>=%.1f dE>=%.1f' % (FW3B_GAP_MIN, FW3B_DE_MIN))
    lift, ok = night_flag([{'time': 'noon', 'figureLuma': 90.0}, {'time': 'night', 'figureLuma': 104.0}])
    report('strip: armor brighter at night than at noon', True, lift, ok, 'night<=noon')
    lift, ok = night_flag([{'time': 'noon', 'figureLuma': 90.0}, {'time': 'night', 'figureLuma': 31.0}])
    report('  control: armor darker at night', False, lift, ok, 'night<=noon')
    # T50's chest line read as an order (PROPOSED, request AR4h-4; PROPOSAL 3.3): a heavy chest narrower than the mail
    # is red; a thin heavy chest a plate step over the mail holds (the spec's 0.020 margin, which AR4h-4 proposes to
    # retire, would refuse it).
    under = ladder_flags({'heavy': {'chest': 0.258}, 'mail': {'chest': 0.262}})
    report('T50: a heavy chest narrower than the mail (0.258 vs 0.262)', True, min(x[1] for x in under), all(x[2] for x in under), 'heavy>=mail')
    thin = ladder_flags({'heavy': {'chest': 0.267}, 'mail': {'chest': 0.262}})
    report('  control: a thin heavy chest a plate step over the mail', False, min(x[1] for x in thin), all(x[2] for x in thin), 'heavy>=mail')
    # The capture rule (PROPOSAL 4.8): a figure drawn lite, or recorded before the INK wiring, is refused.
    # The INK clause is read off the meshes (review rv-AR4h finding 1): the producer's own false, a record without counts,
    # a piece left unwired and records wanted but none handed are each refused.
    wired = {'inkPieces': 12, 'inkPiecesWired': 12, 'inkRecordsHanded': 96, 'inkRecordsWanted': 16}
    ok, _ = capture_evidence({'shader': dict(wired, lod0='lite', inkWired=True)})
    report('capture rule: a figure drawn with the lite material', True, 0.0, ok, 'people-detail + inkWired')
    ok, _ = capture_evidence({})
    report('capture rule: a record from before the INK wiring', True, 0.0, ok, 'people-detail + inkWired')
    ok, _ = capture_evidence({'shader': dict(wired, lod0='people-detail', inkWired=False, inkPiecesWired=0, inkRecordsHanded=0)})
    report('capture rule: people-detail, but the lab read inkWired false', True, 0.0, ok, 'people-detail + inkWired')
    ok, _ = capture_evidence({'shader': {'lod0': 'people-detail', 'inkWired': True}})
    report('capture rule: inkWired claimed with no counts (the old constant)', True, 0.0, ok, 'counts present')
    ok, _ = capture_evidence({'shader': dict(wired, lod0='people-detail', inkWired=True, inkPiecesWired=11)})
    report('capture rule: one layered piece holds no inputs', True, 0.0, ok, 'wired == pieces')
    ok, _ = capture_evidence({'shader': dict(wired, lod0='people-detail', inkWired=True, inkRecordsHanded=0)})
    report('capture rule: 16 records wanted, none handed', True, 0.0, ok, 'handed > 0')
    ok, _ = capture_evidence({'shader': dict(wired, lod0='people-detail', inkWired=True)})
    report('  control: drawn through the people detail shader, INK wired', False, 0.0, ok, 'people-detail + inkWired')
    ok, _ = capture_evidence({'shader': dict(wired, lod0='people-detail', inkWired=True, inkRecordsHanded=0, inkRecordsWanted=0)})
    report('  control: an asset whose details want no record', False, 0.0, ok, 'handed > 0 only when wanted')
    disk = _syn_at([('ellipse', [(-0.5, 0.2), (0.5, 1.2)])], ppt=120, size=180)
    q = contour_quotient(disk)
    good = q is not None and 0.9 <= q <= 1.1
    lines.append('  %-58s Q %s (must be 0.9-1.1)  %s' % ('Q: a pixelated disk', bs.fmt(q), 'ok' if good else 'BROKEN'))
    # The value masses on figures whose answer is known: a flat mid grey reads one mass (spread about 0, all mid); a
    # half-black, half-white figure reads two (spread about 100, half dark and half bright).
    m = np.zeros((40, 40), dtype=bool)
    m[5:35, 5:35] = True
    grey = np.full((40, 40, 3), 0.47)
    two = np.zeros((40, 40, 3))
    two[:, 20:] = 1.0
    vg, vt = value_masses(grey, m), value_masses(two, m)
    vgood = vg is not None and vt is not None and vg['spread'] < 1 and vg['mid'] > 0.99 and vt['spread'] > 95 and abs(vt['dark'] - 0.5) < 0.1 and abs(vt['bright'] - 0.5) < 0.1
    lines.append('  %-58s spread %s / %s (must be ~0 / ~100)  %s' % ('value masses: flat grey / black-and-white', bs.fmt(vg and vg['spread']), bs.fmt(vt and vt['spread']), 'ok' if vgood else 'BROKEN'))
    return good and vgood


# ---------------------------------------------------------------------------------------------------
# Registration (spec 14.1.2.5): people_sheet.py imports this module, and these lines fill its registries.
# ---------------------------------------------------------------------------------------------------
C.SETS.register('families', run_families)
C.SETS.register('materials', run_materials)
# W2c: T4's distance half (spec 11.1: "people_sheet.py --self-check adds a band-only pair (must fail (a)) and an
# identical pair (must fail (b))"), each beside a control that must pass.
C.SELF_CHECKS.register('distance', _self_check_distance)
# AR4h: the layered sets' sheets (spec 12.1 layers and slice-armor) and their fixtures (T48 (b), T50, the mail
# readability row and the strip's night read; spec 14.1.4 AR4h: "people_sheet.py --self-check fails on each new fixture").
C.SETS.register('layers', run_layers)
C.SETS.register('slice-armor', run_slice_armor)
C.SELF_CHECKS.register('layers', _self_check_layers)
