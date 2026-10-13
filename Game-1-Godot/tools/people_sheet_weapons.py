# -*- coding: utf-8 -*-
"""
The held items' sheets (people and gear build spec, sections 11.4.2 and 12.1): created empty by F1b (spec 14.1.2.5).

The weapons track owns this file. Its sets register here, in people_sheet_common's registries, at import: `slice-held`
(WE2h: sword_1h at T1-T4 broadside at eye8 and fp42, the distance rows, the T1/T4 overlay and WE2b's four
representatives) and the full `weapons` set (WE7: the tier strip, the trait, sign, finish, shield-back, style and forms
sheets and revision 3's race rows), with any self-check fixtures their metrics need. A set name the armor module already
registered is refused at import (people_sheet_common.Registry), so the two tracks can never claim one sheet.

Nothing is registered yet, so people_sheet.py behaves exactly as before the split.
"""
import people_sheet_common as C  # noqa: F401  (the registries this module will fill: C.SETS, C.SELF_CHECKS)
