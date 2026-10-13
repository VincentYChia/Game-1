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
# Registration (spec 14.1.2.5): people_sheet.py imports this module, and these lines fill its registries.
# ---------------------------------------------------------------------------------------------------
C.SETS.register('families', run_families)
C.SETS.register('materials', run_materials)
# W2c: T4's distance half (spec 11.1: "people_sheet.py --self-check adds a band-only pair (must fail (a)) and an
# identical pair (must fail (b))"), each beside a control that must pass.
C.SELF_CHECKS.register('distance', _self_check_distance)
