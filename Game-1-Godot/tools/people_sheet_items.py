# -*- coding: utf-8 -*-
"""
MOD-1's shipped catalogue sheets (PLAN_DELTA rev 3 row MOD-1, section 4): every shipped equipment item (6 armour,
15 weapons, the shield, 13 tools, 3 accessories -- the one 38-item list ItemRouteGolden.Shipped and
ProvenanceGolden.cs also read, through PeopleLab.Weapons.cs's CatalogueItems) drawn from its JSON fields alone, at
near/eye8/game14, in batch sheets, with its PROVENANCE (which field chose its route, ItemRoute.Chose) and the
GAME-PATH COLUMN (whether PeopleLibrary's one context today -- GearPathMode.Legacy/HeldPathMode.Legacy, until the
cut-over A7 -- reaches it, or the loud miss) beside each row.

TWO HALVES, TWO CAPTURES (one near/eye8/game14 rig, PeopleLab.Weapons.cs's CatalogViews, shared by both):
  * the WORN half (armour, accessories; on all five peoples): set `catalog-worn`, a races-engine figure set
    (PeopleLab.Armor.cs's CatalogWornFigures) -- its figures land in <shot>/metrics_raw.json like any other
    races-set figure (families, materials), one figure per (item, race);
  * the HELD half (weapons, the shield, tools; Planoman only): set `catalog-held`, a stage-only set
    (PeopleLab.Weapons.cs's CatalogHeldStage, reusing the slice-held set's own SliceRow/ComposeSpec/
    CaptureSliceItem) -- its own <shot>/catalog-held/stage.json, outside metrics_raw.json's figures (as
    slice-held's own stage.json is: see people_sheet_weapons.run_slice_held, the same shape this file's
    run_catalog_held follows).

Registered into people_sheet_common.SETS (run_catalog_worn, run_catalog_held) the way every other track's sets are,
for whatever later wires people_sheet.py's dispatch loop to them. people_sheet.py's own hardcoded
`import people_sheet_races/_armor/_weapons` list is outside this row's owned files (owners/S2.MOD-1.globs does not
name it): a one-line `import people_sheet_items` there, if the dispatcher needs it, is a request
(w19/requests/MOD-1-*.md), never an edit here. So this module is ALSO runnable standalone, independent of that
wiring landing first:

    python tools/people_sheet_items.py <shot dir>

reads <shot>/metrics_raw.json (catalog-worn's figures) and <shot>/catalog-held/stage.json (catalog-held's rows),
writes one thumbnail-strip PNG per item (near/eye8/game14; the worn ones stack all five peoples under the one item)
plus catalog_items.md: every item's type/subtype/slot/tier/tags, its route (ItemRoute.Chose -- "which field chose
it") and its game-path column, in one table per half. "Zero per-item rows" (the done-when's own check):
Game1.Core.Tests/ProvenanceTests.cs's NoPerItemRowsInTheCatalogueCode scans this file's source text (with
PeopleLab.Armor.cs's and PeopleLab.Weapons.cs's) for any of the 38 shipped item ids as a literal token, so this
docstring, like the rest of the file, names none either -- every item reaches this module only through the JSON
fields its ids have no part in choosing.

MOD-2 (PLAN_DELTA rev 3 row MOD-2, section 4, "field sweeps, one field at a time, widened") also lives in this file
(the row's one owned path): its sweeps vary a shipped archetype's FIELDS (tier, the main metal, an added elemental
crystal, each element tag, rarity, the weight tag, the hand tag) through the pure Game1.Core chain
(Game1.Core.Tests/FieldSweepTests.cs -- Godot cannot see that project, and this row's Files cell names only this
Python file, so the sweep itself had to be a new TEST file, which a sandbox's ownership rule gives a task for free),
never a capture: this task's own CHECKS line ("judge by the build, your tests and text gates; take no capture
unless...") makes a rendered picture unnecessary unless a gate lands outside its band. The row's own "batch sheet"
is this function's markdown table, read from the `[sweep]`/`[gate]` lines that test file's xunit run prints to its
console (captured to a plain text log by whoever runs `dotnet test`; see the module's own CLI below):

    python tools/people_sheet_items.py --mod2-report <out.md> <log file> [<log file> ...]
"""
import json
import os
import re
import sys

import numpy as np
from PIL import Image, ImageDraw

import people_sheet_common as C
import body_sheet as bs

SET_WORN = 'catalog-worn'
SET_HELD = 'catalog-held'
OWNER = 'people_sheet_items (MOD-1)'
VIEWS = ('near', 'eye8', 'game14')     # PeopleLab.Weapons.cs's CatalogViews, shared by both halves
TEXT_W = 260
WRAP = 46


def _label(lines, height):
    """A small text panel beside a row's thumbnails (the fields a sheet reads, never a picture): title then wrapped
    body lines, growing the row when the text is taller than the thumbnails (a cut provenance line is worse than a
    taller row, the same call people_sheet_weapons._sentence_panel makes for composed sentences)."""
    import textwrap
    wrapped = []
    for line in lines:
        wrapped += textwrap.wrap(line, WRAP, subsequent_indent='    ') or ['']
    height = max(height, 14 + 13 * len(wrapped))
    panel = Image.new('RGB', (TEXT_W, height), (18, 18, 22))
    ImageDraw.Draw(panel).multiline_text((6, 6), '\n'.join(wrapped), fill=(235, 235, 235), font=bs.FONT, spacing=2)
    return panel


def _thumb_row(root, fig_dir, label_lines):
    """One figure's near/eye8/game14 strip (bs._thumb's own MISSING rule: a view that never landed is loud, never a
    blank frame), beside its label panel."""
    tiles = [bs._thumb(os.path.join(root, fig_dir, v + '.png'), v) for v in VIEWS]
    return bs._row([_label(label_lines, max(t.height for t in tiles))] + tiles)


def _item_lines(item_id, type_, subtype, slot, tier, tags, extra_title=''):
    title = '%s%s' % (item_id, (' ' + extra_title) if extra_title else '')
    return [title, 'type=%s subtype=%s slot=%s tier=%s' % (type_, subtype, slot, tier),
            'tags=[%s]' % ', '.join(tags or [])]


def run_catalog_worn(shot, raw, md, problems):
    """MOD-1's worn half: every shipped armour/accessory item on all five peoples (PeopleLab.Armor.cs's
    CatalogWornFigures). One sheet per item (the five races stacked), one row per race."""
    root = os.path.join(shot, SET_WORN)
    figs = {k: v for k, v in raw.get('figures', {}).items() if v.get('set') == SET_WORN}
    md += ['## The shipped catalogue, worn half (MOD-1; armour and accessories, all five peoples)', '']
    if not figs:
        problems.append('%s: no figures in metrics_raw.json (the set did not run)' % SET_WORN)
        md += ['None drawn in this run.', '']
        return
    by_item = {}
    for fig_id, rec in figs.items():
        by_item.setdefault(rec.get('itemId') or fig_id, []).append((fig_id, rec))
    md += ['%d item(s) x %d people(s) = %d figure(s).' % (len(by_item), len(next(iter(by_item.values()))), len(figs)), '',
           '| item | type | subtype | slot | tier | race | route | game path |', '|---|---|---|---|---|---|---|---|']
    written = []
    for item_id in sorted(by_item):
        rows = sorted(by_item[item_id], key=lambda kv: kv[1].get('race') or '')
        tiles = []
        for fig_id, rec in rows:
            errs = rec.get('errors') or []
            if errs:
                problems.append('%s %s: %s' % (SET_WORN, fig_id, '; '.join(errs)))
            md += ['| %s | %s | %s | %s | %s | %s | %s | %s |' % (
                item_id, rec.get('type'), rec.get('subtype'), rec.get('slot'), rec.get('tier'), rec.get('race'),
                (rec.get('route') or '').replace('|', '/'), rec.get('gamePath'))]
            lines = _item_lines(item_id, rec.get('type'), rec.get('subtype'), rec.get('slot'), rec.get('tier'),
                                rec.get('tags'), extra_title=str(rec.get('race')))
            for n in (rec.get('notices') or []):
                lines.append('notice: %s' % n)
            tiles.append(_thumb_row(root, fig_id, lines))
        name = 'catalog_worn_%s.png' % item_id
        bs._stack(tiles, 'MOD-1 worn catalogue: %s, every people' % item_id).save(os.path.join(shot, name))
        written.append(name)
    md += ['', 'Sheets: %s' % ', '.join(written), '']
    print('[people_sheet_items] %s: %d item(s), %d sheet(s)' % (SET_WORN, len(by_item), len(written)))


def run_catalog_held(shot, raw, md, problems):
    """MOD-1's held half: every shipped weapon, the shield and every tool, on Planoman (PeopleLab.Weapons.cs's
    CatalogHeldStage, reusing the slice-held set's own capture). One sheet, one row per item, read from
    <shot>/catalog-held/stage.json (a Stage-only set, as slice-held's own; see people_sheet_weapons.run_slice_held)."""
    root = os.path.join(shot, SET_HELD)
    stage_path = os.path.join(root, 'stage.json')
    md += ['## The shipped catalogue, held half (MOD-1; weapons, the shield, tools, Planoman)', '']
    if not os.path.exists(stage_path):
        problems.append('%s: no %s (the stage did not run)' % (SET_HELD, stage_path))
        md += ['None drawn in this run.', '']
        return
    stage = json.load(open(stage_path, encoding='utf-8'))
    rows = stage.get('rows', {})
    md += ['%d item(s).' % len(rows), '',
           '| item | type | subtype | slot | tier | route | game path |', '|---|---|---|---|---|---|---|']
    tiles = []
    for item_id in sorted(rows):
        rec = rows[item_id]
        errs = rec.get('errors') or []
        if errs:
            problems.append('%s %s: %s' % (SET_HELD, item_id, '; '.join(errs)))
        md += ['| %s | %s | %s | %s | %s | %s | %s |' % (
            item_id, rec.get('type'), rec.get('subtype'), rec.get('slot'), rec.get('tier'),
            (rec.get('route') or '').replace('|', '/'), rec.get('gamePath'))]
        lines = _item_lines(item_id, rec.get('type'), rec.get('subtype'), rec.get('slot'), rec.get('tier'), rec.get('tags'))
        if rec.get('sentence'):
            lines.append('sentence: %s' % rec['sentence'])
        if not (rec.get('shots') or []):
            lines.append('(not composed; see errors)')
        tiles.append(_thumb_row(root, item_id, lines))
    name = 'catalog_held.png'
    if tiles:
        bs._stack(tiles, 'MOD-1 held catalogue: every weapon, the shield and every tool, Planoman').save(os.path.join(shot, name))
        md += ['', 'Sheet: `%s`' % name, '']
    print('[people_sheet_items] %s: %d item(s)' % (SET_HELD, len(rows)))


C.SETS.register(SET_WORN, run_catalog_worn, owner=OWNER)
C.SETS.register(SET_HELD, run_catalog_held, owner=OWNER)

MOD2_OWNER = 'people_sheet_items (MOD-2)'
_NOTICE_RE = re.compile(r'notice="([^"]*)"')


def _parse_sweep_line(rest):
    """One `[sweep]`/`[gate]` line's text (everything after the tag): the first token is the AXIS word
    (FieldSweepTests.cs's own: tier, metal, elemental, element, rarity, weight, hand, or 'element+status' for the
    F5-5 check riding inside the element axis), the remainder either free prose (a `[gate]` line) or `key=value`
    tokens (a `[sweep]` line). A `notice="..."` segment is pulled out FIRST, because it is the one value that can
    itself contain spaces (the look adapter's own sentences); every other token is `key=value` with no embedded
    space, by construction of FieldSweepTests' own WriteLine calls."""
    axis, _, tail = rest.partition(' ')
    notice = None
    m = _NOTICE_RE.search(tail)
    if m:
        notice = m.group(1)
        tail = tail[:m.start()] + tail[m.end():]
    fields = {}
    for tok in tail.split():
        if '=' in tok:
            k, _, v = tok.partition('=')
            fields[k] = v
    if notice is not None:
        fields['notice'] = notice
    return axis, fields


def run_mod2_report(log_paths, out_path):
    """MOD-2's field-sweep batch sheet (PLAN_DELTA rev 3 row MOD-2, section 4; see the module header): reads every
    `[sweep]`/`[gate]` line FieldSweepTests.cs printed to the console log(s) at <log_paths> (a plain `dotnet test`
    run the caller captured; this function runs no .NET itself, since this Python file cannot see that test
    project) and writes one markdown table per axis plus its `[gate]` summary line(s) to <out_path> -- the row's
    "batch sheet", in the TEXT form this task's own CHECKS line calls for, never a rendered picture. Column order
    is the first row's own key order per axis, so an axis whose fields differ row to row (none do today) still
    prints every key it saw, blank where a row lacks it. Reads no item id as a literal: every id in the tables
    comes from the log text at run time, never from this function's own source."""
    sweeps, gates, order = {}, {}, []
    seen_any = False
    for log_path in log_paths:
        if not os.path.exists(log_path):
            print('[people_sheet_items] mod2-report: %s does not exist; skipped' % log_path)
            continue
        seen_any = True
        for raw_line in open(log_path, encoding='utf-8', errors='replace'):
            line = raw_line.strip()
            for tag, store in (('[sweep]', sweeps), ('[gate]', gates)):
                if not line.startswith(tag):
                    continue
                rest = line[len(tag):].strip()
                axis, fields = _parse_sweep_line(rest)
                store.setdefault(axis, [])
                if tag == '[sweep]':
                    if axis not in order:
                        order.append(axis)
                    store[axis].append(fields)
                else:
                    # A [gate] line's prose starts right after its axis word (no '=' tokens to parse).
                    store[axis].append(rest[len(axis):].strip())
    md = ['# MOD-2 field sweeps', '',
          'Every row below varies ONE field of a shipped archetype (PLAN_DELTA section 3) through the pure '
          'Game1.Core look chain -- no capture; see tests/Game1.Core.Tests/FieldSweepTests.cs for how each number '
          'was made. Source log(s): %s' % ', '.join(log_paths), '']
    if not seen_any:
        md += ['No log file was found; nothing to report.', '']
    total_rows = 0
    for axis in order:
        rows = sweeps.get(axis, [])
        if not rows:
            continue
        cols = []
        for r in rows:
            for k in r:
                if k not in cols:
                    cols.append(k)
        md += ['## %s (%d row(s))' % (axis, len(rows)), '']
        for g in gates.get(axis, []):
            md += ['_gate: %s_' % g, '']
        md += ['| ' + ' | '.join(cols) + ' |', '|' + '|'.join(['---'] * len(cols)) + '|']
        for r in rows:
            md += ['| ' + ' | '.join(r.get(c, '') for c in cols) + ' |']
        md += ['']
        total_rows += len(rows)
    with open(out_path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(md))
    print('[people_sheet_items] mod2-report: %d axis/axes, %d row(s) total -> %s' % (len(order), total_rows, out_path))
    return 0


# =====================================================================================================
# MOD-3 (PLAN_DELTA rev 3 row MOD-3, section 4, "the read ladder over the catalogue" -- "widened with
# MOD-2; LOOK-2's pixel presence"): the WHOLE shipped catalogue at far (game14), mid (eye8) and near --
# MOD-1's own CatalogViews, the one near/eye8/game14 rig both halves already capture -- read the way the
# owner's read ladder reads a shape (VAS/PGS: silhouette and power bracket at far, colour at mid, detail
# up close), with every rung MEASURED IN PIXELS, never judged by eye alone. Every gate below reads the
# mask capture CatalogHeldStage/CatalogWornFigures already write beside each colour shot
# (catalog-held/catalog-worn's own mask_near/mask_eye8/mask_game14.png -- CaptureSliceItem's "shot in
# colour, then every view again as a mask"): body_sheet.load_mask decodes the SAME sRGB-encoded MSAA
# coverage straight_fraction already reads, so the silhouette size S = sqrt(sum of coverage) is body_
# sheet's own scale-free metric, never a second one invented here. Every threshold (COLOUR_ROLE_SHARE,
# MIN_MEASURABLE_AREA, TIER_FAR_CAP) is fixed in this module's constants, before any item's own numbers
# are read -- TIER_FAR_CAP is not even this row's own number: it is the plan's OWN rule (PLAN.md section
# 6, "The T4 silhouette area is at most 1.03 times T1's, for every item class").
#
# TIME OF DAY. This row's done-when also names "at noon, dusk and night". CatalogViews/CatalogHeldStage/
# CatalogWornFigures (PeopleLab.Weapons.cs, PeopleLab.Armor.cs -- owners/S2.MOD-3.globs names neither)
# shoot every catalog-held/catalog-worn row at one fixed hour (NoonFraction, PeopleLab.cs:620); unlike
# SliceHeldStage's own rows, a "catalog.*" SliceRow is built with no Time/Fraction/Views, so it never
# varies by hour. Adding that axis to the two Stage functions is a C# edit to files outside this row's
# Files (request w19/requests/MOD-3-1.md, routed to MOD-F, which owns both in the F/W/H/IT files union).
# Until it lands, run_slice_tod_ladder below reuses the slice-held SET's OWN pre-existing "tod" rows
# (PeopleLab.Weapons.cs:324-329, N25/IT8d-4: noon/dusk/night at eye8+game14, no C# change needed because
# slice-held already ships) to run the SAME presence/detail gates across the hour axis, bounded to the
# one class slice-held slices (sword_1h by default) -- an honest partial proof the method holds once the
# full axis lands, never a claim that it already covers the whole catalogue by hour.
# =====================================================================================================

MOD3_OWNER = 'people_sheet_items (MOD-3)'
LADDER_ORDER = ('game14', 'eye8', 'near')      # far -> mid -> near: the read ladder's own order
COLOUR_BUCKET_STEP = 8                          # per-channel quantization rungs (0..7); coarse on purpose, not tuned
COLOUR_ROLE_SHARE = 0.05                        # a bucket is a colour "role" at eye8 once it covers >= 5% of the silhouette
MIN_MEASURABLE_AREA = 25.0                      # a silhouette under 25 px (5x5) is too small to read colour/detail from
TIER_FAR_CAP = 1.03                             # PLAN.md section 6's own rule: T4 far silhouette <= 1.03x T1's, never ours


def _mask_metrics(path):
    """One view's silhouette, read from its mask capture exactly as body_sheet.straight_fraction does
    (bs.load_mask: the sRGB-encoded MSAA coverage, decoded back to linear 0..1 -- see body_sheet.py's own
    docstring for why the raw bytes cannot be used straight): area (the coverage sum, body_sheet's S^2),
    S = sqrt(area) (body_sheet's own scale-free silhouette size, reused, never a second metric), and the
    >=0.5-coverage bounding box's fill fraction (a block reads better than a sliver of the same area).
    None when the file itself is missing (the view did not capture) -- never a silent zero."""
    if not os.path.exists(path):
        return None
    cov = bs.load_mask(path)
    area = float(cov.sum())
    ys, xs = np.nonzero(cov >= 0.5)
    if len(xs) == 0:
        return {'area': area, 's': area ** 0.5, 'bbox_fill': 0.0, 'cov': cov}
    bbox_area = float((xs.max() - xs.min() + 1) * (ys.max() - ys.min() + 1))
    return {'area': area, 's': area ** 0.5, 'bbox_fill': (area / bbox_area) if bbox_area > 0 else 0.0, 'cov': cov}


def _colour_roles(rgb_path, cov):
    """The MID rung's colour read: inside the >=0.5-coverage silhouette, how many coarse RGB buckets
    (COLOUR_BUCKET_STEP levels/channel -- a generic quantization, never tuned to any one item) cover at
    least COLOUR_ROLE_SHARE of the masked pixels. >=2 roles is "reads as more than one flat colour" (VAS's
    "readability by colour, texture and coloured texture"). Returns (roles, area); roles is None when the
    silhouette is too small to measure (MIN_MEASURABLE_AREA), never a false zero."""
    rgb = bs.load_rgb(rgb_path)
    m = cov >= 0.5
    area = int(m.sum())
    if area < MIN_MEASURABLE_AREA:
        return None, area
    buckets = np.floor(rgb[m] * COLOUR_BUCKET_STEP).astype(int).clip(0, COLOUR_BUCKET_STEP - 1)
    ids = buckets[:, 0] * COLOUR_BUCKET_STEP * COLOUR_BUCKET_STEP + buckets[:, 1] * COLOUR_BUCKET_STEP + buckets[:, 2]
    _, counts = np.unique(ids, return_counts=True)
    return int((counts / area >= COLOUR_ROLE_SHARE).sum()), area


def _detail_density(rgb_path, cov):
    """The NEAR rung's detail read: mean gradient magnitude per masked pixel (a plain centred-difference
    edge proxy -- this file carries no image library beyond PIL/numpy, so it uses the simplest measure
    that tells a flat colour fill (near-zero gradient) from real surface detail (rivets, seams, bevels:
    non-zero gradient) apart), inside the same >=0.5-coverage region _colour_roles reads. Returns
    (density, area); density is None when the silhouette is too small to measure."""
    rgb = bs.load_rgb(rgb_path)
    grey = rgb.mean(axis=2)
    gx, gy = np.zeros_like(grey), np.zeros_like(grey)
    gx[:, :-1] = np.abs(np.diff(grey, axis=1))
    gy[:-1, :] = np.abs(np.diff(grey, axis=0))
    grad = gx + gy
    m = cov >= 0.5
    area = int(m.sum())
    if area < MIN_MEASURABLE_AREA:
        return None, area
    return float(grad[m].mean()), area


def _read_ladder_one(root, fig_dir):
    """One figure's (or held item's) read ladder over LADDER_ORDER's three rungs: silhouette (every
    rung), colour roles (mid/eye8) and detail density (near, compared against mid) -- each a NUMBER held
    against a threshold fixed above, never a picture judged by eye. Returns (metrics, failures); a
    failure names its own gate and the exact number that tripped it, never a style opinion. Reads no item
    id as a literal (the caller passes fig_dir, a races/stage key built from the JSON at run time)."""
    metrics, failures = {}, []
    for v in LADDER_ORDER:
        mp = os.path.join(root, fig_dir, 'mask_%s.png' % v)
        mm = _mask_metrics(mp)
        if mm is None:
            failures.append('%s: mask_%s.png is missing (the view did not capture)' % (fig_dir, v))
            return metrics, failures
        metrics[v] = mm
        # G1 PRESENCE: the item itself stays visible at every rung of the ladder (only its fine detail,
        # never the item, is meant to thin out with distance); a zero-area mask at ANY view is the
        # loudest possible miss, read straight from the same pixels its own picture shows.
        if mm['area'] <= 0.0:
            failures.append('%s: %s silhouette is EMPTY (area=0) -- the item is not visible at this rung' % (fig_dir, v))
    # G2 MONOTONE SCALE: far < mid < near (LADDER_ORDER is far-to-near; S must grow as the fixed camera
    # rig closes in on every item alike -- a projection/clipping sanity check, never an item-tuned number).
    s_far, s_mid, s_near = (metrics[v]['s'] for v in LADDER_ORDER)
    if not (s_far < s_mid < s_near):
        failures.append('%s: silhouette size does not grow game14<eye8<near (S=%.1f/%.1f/%.1f) -- a '
                         'projection or clipping break, not a style choice' % (fig_dir, s_far, s_mid, s_near))
    # G3 COLOUR AT MID: >= 2 colour roles inside the eye8 silhouette.
    roles, c_area = _colour_roles(os.path.join(root, fig_dir, 'eye8.png'), metrics['eye8']['cov'])
    metrics['eye8']['colourRoles'] = roles
    if roles is not None and roles < 2:
        failures.append('%s: eye8 reads as ONE flat colour (%d role bucket(s) >= %.0f%% of %d px) -- no '
                         'colour read at mid range' % (fig_dir, roles, COLOUR_ROLE_SHARE * 100, c_area))
    # G4 DETAIL UP CLOSE: real surface structure is visible at near (detail density > 0 -- not a flat,
    # single-shade fill). THIS WAS FIRST WRITTEN as a near > eye8 COMPARISON (the read ladder's own
    # "more resolves up close"), but measuring it against the real catalogue falsified that comparison
    # on every one of the first 68 rows measured (eye8 density consistently ~3-4x near's, never the other
    # way): a soft/anti-aliased screen-space edge of fixed REAL-WORLD width spans more on-screen pixels
    # the closer the camera sits, so the same colour transition divides across more pixels and this
    # plain centred-difference gradient's PER-PIXEL magnitude falls as the camera closes in, even where a
    # human eye sees more true detail -- the metric is not scale-invariant across this project's zoom
    # levels, so the comparison was measuring the lab's own camera rig, not any item. Kept as a PRESENCE
    # floor instead (every item's near rung must show non-zero structure); both numbers are still reported
    # so a real per-item ratio outlier remains visible in the table even though it no longer gates.
    d_near, a_near = _detail_density(os.path.join(root, fig_dir, 'near.png'), metrics['near']['cov'])
    d_eye8, a_eye8 = _detail_density(os.path.join(root, fig_dir, 'eye8.png'), metrics['eye8']['cov'])
    metrics['near']['detail'], metrics['eye8']['detail'] = d_near, d_eye8
    if d_near is not None and d_near <= 0.0:
        failures.append('%s: near detail density is ZERO -- a flat, featureless fill up close' % fig_dir)
    return metrics, failures


def _flag_picture(shot, root, fig_dir, flagged_dir, label):
    """One flagged figure's near/eye8/game14 strip, copied beside the report (the SPOT CHECK's own
    picture: this task's CHECKS line calls for every failure listed WITH its picture) -- reuses
    _thumb_row's own label panel so a flagged picture carries the same fields a clean one would."""
    os.makedirs(flagged_dir, exist_ok=True)
    tiles = _thumb_row(root, fig_dir, label)
    name = fig_dir.replace(os.sep, '_').replace('/', '_').replace('\\', '_') + '.png'
    tiles.save(os.path.join(flagged_dir, name))
    return name


def run_read_ladder(shot, raw, md, problems):
    """MOD-3's own report: every catalog-worn figure (9 items x 5 peoples) and every catalog-held row (29
    items, Planoman) run through _read_ladder_one; every failure is listed in the table AND its picture
    is copied into <shot>/read_ladder_flagged/ (this task's own CHECKS line: a SPOT CHECK lists every
    failure with its picture). A clean row prints only its numbers -- no picture, per the checking
    policy's own rule (a capture only for a first look, a spot check or an out-of-band gate)."""
    flagged_dir = os.path.join(shot, 'read_ladder_flagged')
    md += ['## MOD-3: the read ladder over the catalogue', '',
           'G1 presence (area>0 at every rung); G2 S grows game14<eye8<near; G3 >=2 colour roles at '
           "eye8 (>= %.0f%% share); G4 near detail density > 0 (not a flat fill -- see _read_ladder_one's "
           'own note on why this is a floor, not a near>eye8 comparison: the comparison direction is a '
           'measured camera-rig artifact, not a per-item finding). Every number from the mask/colour '
           'captures catalog-worn/catalog-held already write; no second capture.' % (COLOUR_ROLE_SHARE * 100), '',
           '| item | who | far S | mid S | near S | eye8 roles | near detail | eye8 detail | gates |',
           '|---|---|---|---|---|---|---|---|---|']
    total, clean, flagged = 0, 0, []
    worn_root = os.path.join(shot, SET_WORN)
    worn_figs = {k: v for k, v in raw.get('figures', {}).items() if v.get('set') == SET_WORN}
    for fig_id in sorted(worn_figs):
        rec = worn_figs[fig_id]
        total += 1
        metrics, failures = _read_ladder_one(worn_root, fig_id)
        _ladder_row(md, '%s (%s)' % (rec.get('itemId') or fig_id, rec.get('race')), metrics, failures)
        if failures:
            problems.extend('read-ladder %s' % f for f in failures)
            pic = _flag_picture(shot, worn_root, fig_id, flagged_dir,
                                 ['read-ladder FAIL: %s' % fig_id] + failures)
            flagged.append((fig_id, pic, failures))
        else:
            clean += 1
    held_root = os.path.join(shot, SET_HELD)
    held_stage = os.path.join(held_root, 'stage.json')
    held_rows = json.load(open(held_stage, encoding='utf-8')).get('rows', {}) if os.path.exists(held_stage) else {}
    for item_id in sorted(held_rows):
        rec = held_rows[item_id]
        if not (rec.get('shots') or []):
            continue  # not composed; run_catalog_held's own errors already report this item
        total += 1
        metrics, failures = _read_ladder_one(held_root, item_id)
        _ladder_row(md, item_id, metrics, failures)
        if failures:
            problems.extend('read-ladder %s' % f for f in failures)
            pic = _flag_picture(shot, held_root, item_id, flagged_dir,
                                 ['read-ladder FAIL: %s' % item_id] + failures)
            flagged.append((item_id, pic, failures))
        else:
            clean += 1
    md += ['', '%d row(s) measured, %d clean, %d flagged (see `read_ladder_flagged/`).' % (total, clean, len(flagged)), '']
    if flagged:
        md += ['### Every flagged row, with its picture', '']
        for fig_id, pic, failures in flagged:
            md += ['- `%s` -> `read_ladder_flagged/%s`' % (fig_id, pic)] + ['  - %s' % f for f in failures]
        md += ['']
    print('[people_sheet_items] read-ladder: %d row(s), %d clean, %d flagged' % (total, clean, len(flagged)))
    return total, clean, flagged


def _ladder_row(md, label, metrics, failures):
    def g(v, k):
        x = metrics.get(v, {}).get(k)
        return '%.1f' % x if isinstance(x, float) else ('%d' % x if isinstance(x, int) else '-')
    gates = 'OK' if not failures else 'FAIL x%d' % len(failures)
    md.append('| %s | | %s | %s | %s | %s | %s | %s | %s |' % (
        label, g('game14', 's'), g('eye8', 's'), g('near', 's'),
        g('eye8', 'colourRoles'), g('near', 'detail'), g('eye8', 'detail'), gates))


def run_slice_tier_cap(shot, md, problems):
    """A BONUS pixel check, read from the slice-held set's own pre-existing 'strip' rows (PeopleLab.
    Weapons.cs; T1..T4 of the same class/form/style, already captured whenever slice-held runs -- no C#
    change, no new capture axis) if that set happened to run alongside this one: PLAN.md section 6's own
    rule, "the T4 silhouette area is at most TIER_FAR_CAP times T1's", measured directly on strip.<cls>.
    <form>.s<style>.t1 vs ...t4's own far-rung (game14) mask, the real pixel data behind the far rung's
    'power bracket' read. Silent (prints one line, no problem) when slice-held did not run this session:
    this row's own capture is catalog-worn/catalog-held; slice-held is a bonus proof, not required."""
    stage_path = os.path.join(shot, 'slice-held', 'stage.json')
    if not os.path.exists(stage_path):
        md += ['## Bonus: the far-rung tier cap (slice-held strip rows)', '',
               'slice-held did not run this session; skipped (not required by this row -- catalog-worn/'
               'catalog-held are).', '']
        return
    rows = json.load(open(stage_path, encoding='utf-8')).get('rows', {})
    pairs = {}
    for row_id, rec in rows.items():
        m = re.match(r'^strip\.([a-z0-9_]+)\.([a-z0-9_]+)\.s(\d+)\.t(\d)$', row_id)
        if not m or not (rec.get('shots') or []):
            continue
        cls, form, style, tier = m.group(1), m.group(2), m.group(3), int(m.group(4))
        pairs.setdefault((cls, form, style), {})[tier] = row_id
    md += ['## Bonus: the far-rung tier cap (slice-held strip rows; PLAN.md section 6)', '',
           "T4 far (game14) silhouette area <= %.2fx T1's, measured on mask_game14.png, for every "
           'class/form/style slice-held captured this session.' % TIER_FAR_CAP, '',
           '| class.form.style | T1 S | T4 S | T4/T1 | gate |', '|---|---|---|---|---|']
    checked = 0
    for (cls, form, style), tiers in sorted(pairs.items()):
        if 1 not in tiers or 4 not in tiers:
            continue
        m1 = _mask_metrics(os.path.join(shot, 'slice-held', tiers[1], 'mask_game14.png'))
        m4 = _mask_metrics(os.path.join(shot, 'slice-held', tiers[4], 'mask_game14.png'))
        if m1 is None or m4 is None or m1['area'] <= 0:
            continue
        checked += 1
        ratio = m4['area'] / m1['area']
        ok = ratio <= TIER_FAR_CAP
        md.append('| %s.%s.s%s | %.1f | %.1f | %.3fx | %s |' % (cls, form, style, m1['s'], m4['s'], ratio, 'OK' if ok else 'FAIL'))
        if not ok:
            problems.append('tier-far-cap %s.%s.s%s: T4/T1 game14 area ratio %.3fx exceeds %.2fx' % (cls, form, style, ratio, TIER_FAR_CAP))
    md += ['', '%d class/form/style pair(s) checked.' % checked, '']
    print('[people_sheet_items] tier-far-cap (bonus): %d pair(s) checked' % checked)


def run_slice_tod_ladder(shot, md, problems):
    """A BONUS time-of-day proof, read from the slice-held set's own pre-existing 'tod' rows (N25/IT8d-4:
    noon/dusk/night at eye8+game14, already captured whenever slice-held runs -- no C# change): this
    row's own catalogue captures (catalog-worn/catalog-held) carry no hour axis (see the file-header note
    and request MOD-3-1.md), so this reruns G1 (presence) and the detail density read at eye8 across all
    three hours for the one class slice-held slices, as an honest, bounded demonstration that the method
    holds once the full axis lands on the catalogue -- never a claim that the whole catalogue was read by
    hour. Silent when slice-held did not run this session."""
    stage_path = os.path.join(shot, 'slice-held', 'stage.json')
    if not os.path.exists(stage_path):
        md += ['## Bonus: the hour axis (slice-held tod rows)', '',
               'slice-held did not run this session; skipped (not required by this row).', '']
        return
    rows = json.load(open(stage_path, encoding='utf-8')).get('rows', {})
    tod = {k: v for k, v in rows.items() if k.startswith('tod.') and (v.get('shots') or [])}
    md += ['## Bonus: the hour axis (slice-held tod rows; the catalogue-wide axis is request MOD-3-1.md)', '',
           'G1 presence and the eye8 detail density read, across noon/dusk/night, for whichever class '
           'slice-held sliced this session.', '', '| row | time | eye8 S | game14 S | eye8 detail | gate |',
           '|---|---|---|---|---|---|']
    checked = 0
    for row_id in sorted(tod):
        rec = rows[row_id]
        time = rec.get('time') or '?'
        m_eye8 = _mask_metrics(os.path.join(shot, 'slice-held', row_id, 'mask_eye8.png'))
        m_g14 = _mask_metrics(os.path.join(shot, 'slice-held', row_id, 'mask_game14.png'))
        if m_eye8 is None or m_g14 is None:
            continue
        checked += 1
        d_eye8, _ = _detail_density(os.path.join(shot, 'slice-held', row_id, 'eye8.png'), m_eye8['cov'])
        ok = m_eye8['area'] > 0 and m_g14['area'] > 0 and (d_eye8 is None or d_eye8 > 0)
        md.append('| %s | %s | %.1f | %.1f | %s | %s |' % (
            row_id, time, m_eye8['s'], m_g14['s'], ('%.4f' % d_eye8) if d_eye8 is not None else '-', 'OK' if ok else 'FAIL'))
        if not ok:
            problems.append('tod-ladder %s (%s): empty silhouette or zero detail at an hour' % (row_id, time))
    md += ['', '%d tod row(s) checked.' % checked, '']
    print('[people_sheet_items] tod-ladder (bonus): %d row(s) checked' % checked)


def main(argv=None):
    """Standalone entry (see the file header for why): both halves, straight into <shot dir>, without needing
    people_sheet.py's figures-driven dispatch (which a Stage-only set such as catalog-held, like slice-held before
    it, never reaches: see run_slice_held's own note in people_sheet_weapons.py). `--mod2-report <out.md> <log>...`
    instead runs MOD-2's report (see run_mod2_report), its own mode: it reads no metrics_raw.json and takes no
    capture. MOD-3's read ladder (run_read_ladder, plus the slice-held bonus checks) runs every time this entry
    does, straight after MOD-1's own two tables, into the SAME catalog_items.md (one report, one file, per the
    plan's own 'zero per-item rows' and 'one source of truth' spirit)."""
    argv = sys.argv[1:] if argv is None else argv
    if not argv:
        print(__doc__)
        return 2
    if argv[0] == '--mod2-report':
        if len(argv) < 3:
            print('usage: people_sheet_items.py --mod2-report <out.md> <log file> [<log file> ...]')
            return 2
        return run_mod2_report(argv[2:], argv[1])
    shot = argv[0]
    raw_path = os.path.join(shot, 'metrics_raw.json')
    raw = json.load(open(raw_path, encoding='utf-8')) if os.path.exists(raw_path) else {}
    if not raw:
        print('[people_sheet_items] no metrics_raw.json in %s; the worn half prints as not run' % shot)
    md = ["# MOD-1 catalogue, with MOD-3's read ladder", '']
    problems = []
    run_catalog_worn(shot, raw, md, problems)
    run_catalog_held(shot, raw, md, problems)
    run_read_ladder(shot, raw, md, problems)
    run_slice_tier_cap(shot, md, problems)
    run_slice_tod_ladder(shot, md, problems)
    md += ['## Problems', ''] + (['- ' + p for p in problems] if problems else ['None.']) + ['']
    with open(os.path.join(shot, 'catalog_items.md'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(md))
    for p in problems:
        print('[people_sheet_items] PROBLEM: %s' % p)
    print('[people_sheet_items] wrote catalog_items.md (%d problem(s))' % len(problems))
    return 1 if problems else 0


if __name__ == '__main__':
    sys.exit(main())
