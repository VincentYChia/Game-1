# -*- coding: utf-8 -*-
"""
The bases and races sets' sheets (people and gear build spec, sections 11.1, 11.2 and 12): `bases` (W1d: the bare base
bodies, 3 builds x 3 heads x 5 skin tones) and `races` (S6, revision 3: T37's A, B and C over eight views and every
layer combination, T38 per ramp, the name features by LOD, the wings, the lineup and blind-naming sheet #3 with its
key; T37 and T40's bare rows gated from LC1: a miss is a problem of the run), with T37's and T38's self-check
fixtures. Moved out of people_sheet.py by F1b (spec 14.1.2.5) unchanged; lane C's race tuning (LC1) owns this file in
the tracks. It registers its sets and fixtures in people_sheet_common's registries at import; people_sheet.py imports
it.
"""
import hashlib
import json
import os

import numpy as np
from PIL import Image

import people_sheet_common as C
from people_sheet_common import (BAND_PX, CONTRAST_MIN, CONTRAST_VIEWS, COVER, IOU_DIFFERENT, SYN_PPT, TURN_YAWS,
                                 _art_tile, _covered_rows, _crop_box, _head_box, _mask_tile, _overlay, _rows,
                                 _syn_draw, _syn_proj, _syn_rgb, _tile, _union_box, edge_contrast, open2x2,
                                 region_iou, run_widths)
import body_sheet as bs  # noqa: E402  (on sys.path through people_sheet_common)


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


BUILD_COL = {'slim': (0.35, 0.75, 1.0), 'standard': (1.0, 1.0, 1.0), 'broad': (1.0, 0.55, 0.25)}
HEAD_COL = {'round': (1.0, 1.0, 1.0), 'long': (0.35, 0.75, 1.0), 'square': (1.0, 0.55, 0.25)}


# ---------------------------------------------------------------------------------------------------
# The bases set (W1d, spec 12): 3 builds x 3 heads x 5 skin tones, the painted underlayer only
# ---------------------------------------------------------------------------------------------------
BUILDS = ('slim', 'standard', 'broad')        # the kit's canonical orders (spec 3.1.2)
HEADS = ('round', 'long', 'square')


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
    ref_row = _art_tile(C.LINEUP_REF, 380)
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

        # Gated from LC1 (W2e's body half, spec 14.1.6): every cross-race and within-race row below that misses its
        # threshold is a problem of the run, exactly as RaceSilhouetteTests' replica fails it, so the sheet and the suite
        # can never disagree about whether T37 holds; they measure the same rows on two rasterisers (the game's renderer
        # here, the CPU replica there), which is why both are kept.
        md += ['### T37: race distinctness by silhouette (S6 prints; gated from LC1)', '',
               'Masks at the 1080-px frame, opened 2x2; eight views (game14 and eye14, each front, three-quarter, side, back); a '
               'pair\'s value is its worst (largest) view. Cross-race: A < %.2f, B < %.2f, C < %.2f; within a race: C >= %.2f. '
               'Every pair and every view is in `races_t37.csv` (%d figures, %d pairs). A miss here FAILS the run (gated '
               'from LC1); the fix is the race data, never a gate edit.' % (T37_CROSS_A, T37_CROSS_B, T37_CROSS_C, T37_WITHIN_C, n, n * (n - 1) // 2), '',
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
                    'PASS' if sum(over) == 0 else 'FAIL'))
                if sum(over):
                    problems.append('races T37: %s vs %s: %d / %d / %d pairs at or over A %.2f / B %.2f / C %.2f (worst A %s; B %s; C %s)'
                                    % (ra, rb, over[0], over[1], over[2], T37_CROSS_A, T37_CROSS_B, T37_CROSS_C, cells[0], cells[1], cells[2]))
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
                T37_VIEWS[where['C'][ii[i0], ii[j0]]], under, 'PASS' if under == 0 else 'FAIL'))
            if under:
                problems.append('races T37: within %s: %d pairs under C %.2f (lowest %.3f, %s vs %s, %s): a build or layer turns the race into another'
                                % (r, under, T37_WITHIN_C, sub[i0, j0], ids[ii[i0]][len('combo.'):], ids[ii[j0]][len('combo.'):],
                                   T37_VIEWS[where['C'][ii[i0], ii[j0]]]))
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
    # layers at the standard build. The resident preset's rows dress a race in the legacy gear, so they are AR6's (W2e's
    # worn half, spec 14.1.6); LC1's sheet is bare.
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
               '`races_blind_game14_*.png`, `races_blind_eye14_*.png`, key `races_blind_key.json`. The agent pre-check is LC1\'s '
               '(its record); the resident-preset rows dress a race in gear and are AR6\'s; the owner names them at W6.' % len(blind), '']

    # ---- T38: race edge contrast (every race x skin tone; every accent tone on its feature pieces) ---------
    md += ['### T38: race edge contrast (noon; >= %.2f at %s; printed per ramp by S6 and LC1; a palest tone that fails is the O19 flag)' % (CONTRAST_MIN, ', '.join(CONTRAST_VIEWS)), '',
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
    md += ['### Name features by LOD (D109; S6 prints; the bare rows gated from LC1)', '',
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
                                                     fl, bs.fmt(q1, 2), bs.fmt(q2, 2), 'PASS' if ok else 'FAIL'))
        # T40's bare rows (the floor at LOD0 and D109's LOD keep) are gated from LC1, as RaceFitTests' bare halves are.
        if not ok:
            problems.append('races T40 (bare): %s: name-feature floor %s px (>= %d), LOD1/LOD0 %s, LOD2/LOD0 %s (>= %.2f)'
                            % (r, fl, NAME_FLOOR_PX['game14'], bs.fmt(q1, 2), bs.fmt(q2, 2), LOD_KEEP))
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

    # ---- LC6b: the far outlines up close (FeatureOutline), by LOD ---------------------------------------
    # The LOD2 meshes are drawn by the game only from 40 tiles, so a lost point or an outline standing off its roots
    # cannot be seen in the rows above; these figures put each race's default look (LOD0, LOD1, LOD2) and every other
    # layer option and look state (LOD0 and LOD2) at 4 tiles from four sides and at eye14 front and side.
    near = group('lodnear')
    if near:
        views = ('near4_front', 'near4_tq', 'near4_side', 'near4_back', 'eye14_front', 'eye14_side')
        md += ['### The far outlines up close (LC6b; FeatureOutline)', '',
               'The default figure of each race at LOD0, LOD1 and LOD2, and every other layer option and look state at LOD0 and '
               'LOD2, at 4 tiles (game camera) from the front, three-quarter, side and back and at eye14 front and side. At '
               'LOD2 a multi-part feature is one outline loft (its tips kept as points, its valleys seated in the body); '
               'judge it here against LOD0 and the art of the owner. Sheet: `races_lod_near.png`.', '']
        rows = []
        for k in sorted(near, key=lambda x: (x.split('.')[1], x.split('.')[2] != 'default', x)):
            tiles = []
            for v in views:
                c = cover(k, v)
                tiles.append(_tile(P(k, v), '%s %s' % (k[len('lodnear.'):], v), _crop_box(c) if c is not None else None, 150))
            rows.append(bs._row(tiles))
        bs._stack(rows, 'races: the far outlines up close (LC6b): each figure at 4 tiles from four sides and eye14 front and '
                        'side; .L0/.L1/.L2 = the LOD drawn. Crops upscaled (x<k>) from the 1080-px frame.'
                  ).save(os.path.join(shot, 'races_lod_near.png'))
        written.append('races_lod_near.png')

    # ---- D94 / T41: the Solteria wings at rest and unfurled ----------------------------------------------
    wings = group('wings')
    if wings:
        md += ['### The Solteria wings (D94; T41 gates in S2 and LC1)', '',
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
        t = _art_tile(C.LINEUP_REF, 420)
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
# Registration (spec 14.1.2.5): people_sheet.py imports this module, and these lines fill its registries.
# ---------------------------------------------------------------------------------------------------
C.SETS.register('bases', run_bases)
C.SETS.register('races', run_races)
# LC6b: the LOD figures alone (PeopleLab's racesnear set) go through the same sheet; its sections skip the groups the set
# does not hold, so it writes the LOD rows and the up-close outlines.
C.SETS.register('racesnear', run_races)
C.SELF_CHECKS.register('races', _self_check_races)
