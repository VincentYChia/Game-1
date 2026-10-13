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

THE SETS live in modules, each filling the registries of people_sheet_common.py at import (F1b, spec
14.1.2.5, D180: a file has one owner per step, so two tracks never edit one dispatch table):
people_sheet_races.py holds `bases` (W1d) and `races` (S6, revision 3: T37's A, B and C over eight views and
every layer combination, T38 per ramp, the name features by LOD, the wings, the lineup and blind-naming sheet
#3 with its key; S6 prints them, W2e gates them), with T37's and T38's fixtures; people_sheet_armor.py holds
`families` and `materials` (W2c: T2's gated rows, T4's close half at eye8 and its distance half at game14 and
eye14 - the bracket, the signature and T2's family rows at steps 3 and 4 - T13's shoulder rows, the T11
sheet, blind-naming sheet #1 with its key; T3, T5 on the plate figure and T33's lit row), with T4's
distance-half fixtures (a band 1 px proud must fail the bracket beside a flare that passes; an identical pair
must fail the signature beside a hood against a great helm that passes); people_sheet_weapons.py is the held
sets' (WE). This file keeps the dispatch, the self-check driver and `examine` (revision 4's examination sheet,
D160: each family or class a content task owns at tiers 1-4, every view beside its composed sentence), which
every track feeds through PeopleLab's examination registry. A set the run holds that no module registered is a
loud error, never a silently missing sheet, and a name registered twice is refused at import.
`--self-check` also proves the registry's duplicate refusal on a fixture (its lines are printed, never written
into metrics.md, so a capture measured before and after the split writes a byte-equal metrics.md).

Every threshold is the spec's, stated once below; people_sheet never tunes one. Every metric is
printed even when it passes, and a FLAG is printed where the spec makes a miss the owner's call
rather than a gate (T5 on a skin tone is O7's case, spec 11.1 and 14's wave-1 gate).
"""
import argparse
import json
import os
import re
import sys
import textwrap

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import people_sheet_common as C  # noqa: E402  (the shared metrics and the registries)
from people_sheet_common import (CONTRAST_MIN, COVER, IOU_DIFFERENT, SHEET_TILE, SYN_PPT, _syn_body,  # noqa: E402
                                 _syn_draw, _syn_proj, _syn_rgb, _tile, _union_box, edge_contrast, region_band,
                                 region_iou)
import body_sheet as bs  # noqa: E402  (the shared metric code, spec 12)
# The set modules, imported for what they register; their import order is the self-check's order. Each is one track's.
import people_sheet_races  # noqa: E402,F401  (bases, races: lane C)
import people_sheet_armor  # noqa: E402,F401  (families, materials: the armor track)
import people_sheet_weapons  # noqa: E402,F401  (the held sets: the weapons track)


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

    # Each set module's fixture group, in the order the modules registered them (races: T37 and T38; armor: T4's
    # distance half). Called first and anded after: `ok &= f()` would read ok BEFORE f's own reports cleared it.
    for _name, fixtures in C.SELF_CHECKS.items():
        group_ok = fixtures(report, lines)
        ok &= group_ok

    lines.insert(0, '[people_sheet] self-check (spec 11.1 T2, T4, T5; 11.2 T37, T38): the known-bad fixtures must FAIL, their controls PASS')
    lines.append('[people_sheet] self-check %s' % ('PASS' if ok else 'FAIL'))
    if verbose:
        print('\n'.join(lines))
    return ok, lines


def registry_self_check(verbose=True):
    """The registries' duplicate-name test (spec 14.1.2.5, D180): a fixture registry given one name twice must refuse
    the second, naming both owners; the shipped registry must hold every set this build ships, each once. Returns
    (ok, lines). Its lines are printed, never written into metrics.md (the sheets' record stays what it was)."""
    lines, ok = [], True
    fixture = C.Registry('fixture set')
    fixture.register('slice', lambda *a: None, owner='armor (fixture)')
    try:
        fixture.register('slice', lambda *a: None, owner='weapons (fixture)')
        refused, why = False, 'accepted'
    except ValueError as e:
        refused, why = True, str(e)
    good = refused and 'armor (fixture)' in why and 'weapons (fixture)' in why
    ok &= good
    lines.append('  %-58s %s  %s' % ('registry: one set name registered twice is refused', 'refused' if refused else 'ACCEPTED',
                                       'ok' if good else 'BROKEN'))
    for name in ('bases', 'races', 'families', 'materials', 'examine'):
        good = name in C.SETS
        ok &= good
        lines.append('  %-58s %s  %s' % ('registry: %s (%s)' % (name, C.SETS.owner(name) if good else 'missing'),
                                           'registered' if good else 'MISSING', 'ok' if good else 'BROKEN'))
    # The fixture groups too: a set module that stopped registering its fixtures (or was not imported) would leave the
    # self-check passing on fewer fixtures, which reads exactly like a pass.
    for group in ('races', 'distance'):
        good = group in C.SELF_CHECKS
        ok &= good
        lines.append('  %-58s %s  %s' % ('registry: self-check group %s (%s)' % (group, C.SELF_CHECKS.owner(group) if good else 'missing'),
                                           'registered' if good else 'MISSING', 'ok' if good else 'BROKEN'))
    lines.insert(0, '[people_sheet] registry self-check (spec 14.1.2.5): a duplicate name must be refused')
    lines.append('[people_sheet] registry self-check %s' % ('PASS' if ok else 'FAIL'))
    if verbose:
        print('\n'.join(lines))
    return ok, lines


# ---------------------------------------------------------------------------------------------------
# The examine sheet (revision 4, D160, spec 12.1; F1b's shared driver)
# ---------------------------------------------------------------------------------------------------
# PeopleLab's `examine` set draws every examination row a content task registered (PeopleLab.<Track>.cs): one subject
# (an outfit, a family, a held class) at tiers 1-4, each tier a figure with its composed sentence (`people armor-dump` /
# `held-dump`, D126, D150) in its record. This sheet lays each subject out as the reviewer reads it (T90): one row per
# tier, the sentence first, then every view. WHY ONE CROP PER VIEW COLUMN, shared by the four tiers: the owner's rule is
# that tier reads as quality, never bulk ("a fancy knife ... more elaborate, sharper, more polished"), and a crop fit to
# each figure would scale every tier to its tile and hide a tier that grew. At one scale per column, a bulkier tier
# shows as bigger, as it would in play.
EXAMINE_TEXT_W = 300          # the sentence panel, px
EXAMINE_WRAP = 46             # characters per line of the sentence (the default bitmap font is about 6 px wide)
# THE CLOSE PAGE (F1b's second pass). On the main sheet every column is a SHEET_TILE (200 px) tile, so an eye4 figure,
# about 408 px tall in its capture, is drawn about 2.7 times smaller: the reviewer would read the close rung at roughly
# eye8-to-eye14 resolution, which is exactly where "detail kept", "tier is quality" and "seated, no gaps" (spec 14.1.2.6)
# cannot be judged. So each subject also gets `<sheet>.close.png`: the close rungs only (eye4 front, three-quarter and
# back, and fp42 for a held item), one row per tier beside its sentence, each column at its capture's own resolution.
# Still one crop per column shared by the tiers (a tier that grew shows as bigger). A column whose shared crop is wider
# than EXAMINE_CLOSE_MAX px (a long held item at fp42) is drawn smaller, with its scale in the label, so the page stays
# one a reviewer can open.
EXAMINE_CLOSE_MAX = 720


def _examine_close(view):
    return view.startswith('eye4_') or view == 'fp42'


def _sentence_panel(lines, height):
    panel = Image.new('RGB', (EXAMINE_TEXT_W, height), (18, 18, 22))
    ImageDraw.Draw(panel).multiline_text((6, 6), '\n'.join(lines), fill=(235, 235, 235), font=bs.FONT, spacing=2)
    return panel


def _examine_name(s):
    return re.sub(r'[^A-Za-z0-9_.-]+', '_', s)


def run_examine(shot, raw, md, problems):
    figs = {k: v for k, v in raw.get('figures', {}).items() if v.get('set') == 'examine'}
    if not figs:
        return
    root = os.path.join(shot, 'examine')
    subjects = {}
    for k, v in figs.items():
        subjects.setdefault((v.get('source', '?'), v.get('subject', '?')), []).append((v.get('tier', 0), k, v))
    md += ['## Examine (revision 4, D160, spec 12.1)', '',
           'One sheet per subject: a row per tier with its composed sentence, then every view at one scale per column '
           '(tier must read as quality, never bulk). The reviewer reads each against the tenet checklist (spec 14.1.2.6).', '']
    written = []
    for (source, subject), rows in sorted(subjects.items()):
        rows.sort(key=lambda r: (r[0], r[1]))
        views = []
        for _, _, v in rows:
            for name in v.get('views', []):
                if name not in views:
                    views.append(name)

        def P(fid, name):
            return os.path.join(root, fid, name + '.png')
        boxes = {}
        for view in views:
            covers = [bs.load_mask(P(fid, 'mask_' + view)) for _, fid, _ in rows if os.path.exists(P(fid, 'mask_' + view))]
            boxes[view] = _union_box(covers) if covers else None
        sheet_rows = []
        md += ['### %s: %s' % (source, subject), '']
        for tier, fid, v in rows:
            sentence = v.get('sentence') or ''
            if not sentence:
                problems.append('examine: %s has no composed sentence (D160: every picture beside its sentence)' % fid)
            for e in v.get('errors', []):
                problems.append('examine: %s: %s' % (fid, e))
            text = ['T%d  %s' % (tier, fid)] + textwrap.wrap(sentence or 'NO SENTENCE', EXAMINE_WRAP)
            tiles = [_tile(P(fid, view), '%s T%d' % (view, tier), box=boxes[view]) for view in views]
            sheet_rows.append(bs._row([_sentence_panel(text, SHEET_TILE + 14)] + tiles))
            md += ['- T%d `%s`: %s' % (tier, fid, sentence or '**no sentence**')]
        name = 'examine_%s_%s.png' % (_examine_name(source), _examine_name(subject))
        bs._stack(sheet_rows, 'examine: %s / %s, tiers %s; views %s (one crop per view column, shared by the tiers)'
                  % (source, subject, ', '.join(str(r[0]) for r in rows), ', '.join(views))).save(os.path.join(shot, name))
        written.append(name)
        md += ['', '`%s`' % name, '']
        # The close page: the close rungs at native resolution (see EXAMINE_CLOSE_MAX). A column with no crop (no mask
        # captured) still gets a tile, which _tile draws as MISSING: an absent close read must not look like a short row.
        close = [view for view in views if _examine_close(view)]
        if close:
            sides, scales = {}, {}
            for view in close:
                box = boxes[view]
                crop = (box[2] - box[0]) if box is not None else SHEET_TILE
                sides[view] = min(crop, EXAMINE_CLOSE_MAX)
                scales[view] = 'native' if sides[view] == crop else 'x%.2f' % (sides[view] / float(crop))
            close_rows = []
            for tier, fid, v in rows:
                sentence = v.get('sentence') or ''
                text = ['T%d  %s' % (tier, fid)] + textwrap.wrap(sentence or 'NO SENTENCE', EXAMINE_WRAP)
                tiles = [_tile(P(fid, view), '%s T%d %s' % (view, tier, scales[view]), box=boxes[view], size=sides[view])
                         for view in close]
                close_rows.append(bs._row([_sentence_panel(text, max(t.height for t in tiles))] + tiles))
            close_name = name[:-len('.png')] + '.close.png'
            bs._stack(close_rows, 'examine (close): %s / %s, tiers %s; views %s at capture resolution (one crop per column, '
                      'shared by the tiers)' % (source, subject, ', '.join(str(r[0]) for r in rows), ', '.join(close))
                      ).save(os.path.join(shot, close_name))
            written.append(close_name)
            md += ['`%s` (the close rungs at capture resolution)' % close_name, '']
    print('[people_sheet] examine: %d figures, %d sheets' % (len(figs), len(written)))


C.SETS.register('examine', run_examine, owner='people_sheet (the shared examine driver)')

# The registry the modules filled (spec 14.1.2.5): every set name a run may hold, and its sheet. A literal dict here
# was the one table both tracks would have edited.
KNOWN_SETS = C.SETS


def run(shot):
    ok, lines = self_check(verbose=True)
    if not ok:
        print('[people_sheet] REFUSED: the self-check failed, so no metric of this run can be trusted (spec 11.1)')
        return 2
    reg_ok, _ = registry_self_check(verbose=True)
    if not reg_ok:
        print('[people_sheet] REFUSED: the set registry failed its self-check, so a sheet could be missing or shadowed')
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
    ap.add_argument('--self-check', action='store_true', help='run only the known-bad fixtures (and the registry test)')
    ap.add_argument('--lineup', help="the owner's Line up v3.png, set beside the races lineup and the bases builds")
    a = ap.parse_args(argv)
    C.LINEUP_REF = a.lineup
    if a.self_check:
        ok, _ = self_check(verbose=True)
        reg_ok, _ = registry_self_check(verbose=True)
        return 0 if ok and reg_ok else 1
    if not a.shot:
        ap.print_help()
        return 64
    return run(os.path.abspath(a.shot))


if __name__ == '__main__':
    sys.exit(main())
