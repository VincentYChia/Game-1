using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// THE INK REGION TABLE (D176; people spec 5.12.4; F2d) and T101's table half (InkRegionsFit): a look's records fit the
/// table (64 records since FW1, review-2 note N16; F2d's 16 is the fixture cap below); a look that needs more steps its
/// ornament down, field to band to border, printing every step, and never drops a record; every wanted record has a home
/// in the table, so every vertex's index names a record.
///
/// FW1 (review-2 notes N16 and N17, request F2b-3): a field pattern is one full-chart record per drawing, first in the table
/// and never stepped or dropped (FieldPatternsAreFirstAndNeverDropped, FullChartRecordsAreOnePerDrawing; JF's truncation to
/// 16 is a fixture there and is red); a record carries its fixed surface role in its last float (TheSurfaceRidesTheLastFloat);
/// the detail shaders' sizes are written from the table and the loaded sign rows (TheShaderSizesAreWrittenFromTheTables,
/// TheSignStampIsSizedFromTheRows; F2e's 26-row cap is a fixture there and is red).
///
/// FW6 (fold-in plan 5.3; note N19): records gathered piece by piece have each piece's footprints joined when the table
/// would otherwise step (EachPiecesFootprintsJoinExactly: one rectangle per run of one drawing, never across pieces,
/// exact on every mesh, the one-piece join as the red fixture); a look that fits keeps FW5's table byte for byte
/// (ALookThatFitsKeepsItsTableExactly); and the REAL heavy T4 (724 records, 31 pieces) fits in 84 records with no step,
/// where FW5's flat table stepped 226 and one record per drawing would spill ink on every mesh
/// (TheRealHeavyT4FitsWithNoStep). Mutations: scratchpad/w13/appendixA/FW6w.md.
///
/// Mutations that turn this file red (recorded in scratchpad/w13/appendixA/F2d.md): drop the merge after a step (every
/// ornament then falls to a border before the cap is reached: StepsDownFieldBandBorder's cap-16 rows), drop the degraded line (the steps no longer print), truncate the table
/// to the cap (a wanted record loses its home: EveryWantedRecordHasAHome), and swap two packed offsets (PackIsTheFrozenLayout).
/// </summary>
public class InkRegionsTests
{
    private static InkRegion Rec(string kind, string motif, float v0, float v1, string role = "ink.dark", float period = 0.03f)
        => new(0f, 1f, v0, v1, kind, motif, role, period, 0.4f, 0.012f);

    /// <summary>A T4 heavy look's ornament, as the armor track will want it: a field of diaper on the breastplate and the
    /// pauldrons, foliate on the vambraces, rope and pearl borders and bands on every rim, plus the two surface fields
    /// (mail rings and quilting), which are what the surfaces are and never step.</summary>
    private static List<InkRegion> HeavyLook()
    {
        var list = new List<InkRegion>
        {
            Rec("field", "mail.riveted", 0.0f, 0.4f, "ink.dark", 0.02f),
            Rec("field", "quilt.diamond", 0.4f, 0.6f, "ink.dark", 0.06f),
        };
        for (var i = 0; i < 4; i++) list.Add(Rec("field", "diaper", 0.1f * i, 0.1f * i + 0.08f));
        for (var i = 0; i < 2; i++) list.Add(Rec("field", "foliate", 0.5f + 0.1f * i, 0.58f + 0.1f * i));
        for (var i = 0; i < 6; i++) list.Add(Rec("band", "rope", 0.05f * i, 0.05f * i + 0.01f, "ink.bright"));
        for (var i = 0; i < 6; i++) list.Add(Rec("border", "pearl", 0.05f * i, 0.05f * i + 0.01f));
        return list;
    }

    [Fact]
    public void ALookUnderTheCapKeepsEveryRecordAndPrintsNothing()
    {
        var wanted = HeavyLook().Take(10).ToList();
        var (table, degraded) = InkRegions.Build(wanted, 16);
        Assert.Equal(wanted, table);
        Assert.Empty(degraded);
    }

    [Fact]
    public void ExactDuplicatesAreOneRecord()
    {
        var a = Rec("band", "rope", 0.1f, 0.2f);
        var (table, degraded, over) = InkRegions.Build([a, a, a], 16, out var map);
        Assert.Single(table);
        Assert.Empty(degraded);
        Assert.False(over);
        Assert.Equal(new[] { 0, 0, 0 }, map);
    }

    [Fact]
    public void StepsDownFieldBandBorder()
    {
        // The look wants 20 records: two surface fields and four ornament motifs on many rims. At a cap of 6 it fits only
        // after every step: fields to bands, bands to borders, alike borders merged; each step one printed line, and the
        // surface fields stay fields.
        var wanted = HeavyLook();
        var (table, degraded, over) = InkRegions.Build(wanted, 6, out _);
        Assert.NotEmpty(degraded);
        Assert.All(degraded, l => Assert.Matches(@"^\[details\] degraded engrave\.[a-zA-Z]+@\[.*\] (field->band|band->border|border->merged)$", l));
        Assert.Contains(degraded, l => l.EndsWith("field->band", StringComparison.Ordinal));
        Assert.Contains(degraded, l => l.EndsWith("band->border", StringComparison.Ordinal));
        Assert.Contains(degraded, l => l.EndsWith("border->merged", StringComparison.Ordinal));
        Assert.Contains(table, r => r.PatternOrMotif == "mail.riveted" && r.Kind == "field");
        Assert.Contains(table, r => r.PatternOrMotif == "quilt.diamond" && r.Kind == "field");
        Assert.True(table.Count <= 6, $"the table holds {table.Count}");
        Assert.False(over);

        // T101's mutation, as a fixture: the cap set to 4 on the same T4 heavy look. Six drawings cannot share four
        // records: the steps print, the table is reported over (T52's gate), and no record is dropped.
        var (t4, d4, over4) = InkRegions.Build(wanted, 4, out var map4);
        Assert.True(over4);
        Assert.Equal(6, t4.Count);
        Assert.Equal(degraded, d4);
        Assert.All(map4, i => Assert.InRange(i, 0, t4.Count - 1));
        // The least important ornament (the last wanted) steps first: the last diaper field is stepped before the first.
        var firstStep = degraded[0];
        Assert.Contains("foliate", firstStep);

        // At the shipped cap the same look fits after the fewest steps, typed: the two foliate fields and then the four
        // diaper fields step to bands, and each stepped field MERGES into the band of its motif (that merge is what
        // frees a slot), so six steps reach 16 - one diaper band and one foliate band beside the six rope bands, the six
        // pearl borders and the two surface fields. Without the merge every ornament would fall to a border.
        var (t16, d16) = InkRegions.Build(wanted, 16);
        Assert.Equal(16, t16.Count);
        Assert.Equal(6, d16.Count);
        Assert.All(d16, l => Assert.EndsWith("field->band", l, StringComparison.Ordinal));
        Assert.Equal(2, d16.Count(l => l.Contains("engrave.foliate@", StringComparison.Ordinal)));
        Assert.Equal(4, d16.Count(l => l.Contains("engrave.diaper@", StringComparison.Ordinal)));
        Assert.Single(t16, r => r.PatternOrMotif == "diaper" && r.Kind == "band");
        Assert.Single(t16, r => r.PatternOrMotif == "foliate" && r.Kind == "band");
        Assert.Equal(6, t16.Count(r => r.PatternOrMotif == "rope" && r.Kind == "band"));
        Assert.Equal(6, t16.Count(r => r.PatternOrMotif == "pearl" && r.Kind == "border"));
        Assert.True(d16.Count < degraded.Count);
    }

    [Fact]
    public void EveryWantedRecordHasAHome()
    {
        var wanted = HeavyLook();
        foreach (var cap in new[] { 16, 8, 4, 2 })
        {
            var (table, _, over) = InkRegions.Build(wanted, cap, out var map);
            Assert.Equal(wanted.Count, map.Length);
            for (var i = 0; i < wanted.Count; i++)
            {
                Assert.InRange(map[i], 0, table.Count - 1);
                var home = table[map[i]];
                var w = wanted[i];
                // Its home draws the same motif with the same role, over bounds that cover it, at its kind or a lower one.
                Assert.Equal(w.PatternOrMotif, home.PatternOrMotif);
                Assert.Equal(w.Role, home.Role);
                Assert.True(home.U0 <= w.U0 && home.U1 >= w.U1 && home.V0 <= w.V0 && home.V1 >= w.V1);
                Assert.True(InkRegions.KindCode(home.Kind) <= InkRegions.KindCode(w.Kind));
            }
            // Two surface fields and three ornament motifs cannot fit two records: over is reported, nothing is cut.
            if (cap == 2) Assert.True(over && table.Count > cap);
        }
    }

    [Fact]
    public void TheCapAndTheWordsAreChecked()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InkRegions.Build([], InkRegions.MaxRecords + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => InkRegions.Build([], -1));
        Assert.Throws<ArgumentException>(() => InkRegions.Build([Rec("stripe", "rope", 0, 1)], 16));
        Assert.Throws<ArgumentException>(() => InkRegions.Build([Rec("band", "chevron", 0, 1)], 16));
        Assert.Throws<ArgumentException>(() => InkRegions.Build([Rec("band", "rope", 0, 1, "ink.gold")], 16));
    }

    [Fact]
    public void PackIsTheFrozenLayout()
    {
        var a = new InkRegion(0.1f, 0.9f, 0.2f, 0.3f, "band", "rope", "ink.bright", 0.025f, 0.45f, 0.012f);
        var b = new InkRegion(0f, 1f, 0f, 1f, "field", "mail.riveted", "ink.dark", 0.02f, 0.45f, 0f);
        var f = InkRegions.Pack([a, b]);
        Assert.Equal(InkRegions.MaxRecords * InkRegions.FloatsPerRecord, f.Length);
        Assert.Equal(48, InkRegions.BytesPerRecord);
        Assert.Equal(new[] { 0.1f, 0.9f, 0.2f, 0.3f, 1f, 17f + 3f, 6f, 0.025f, 0.45f, 0.012f, 0f, 0f }, f[..12]);
        Assert.Equal(new[] { 0f, 1f, 0f, 1f, 2f, 1f, 0f, 0.02f, 0.45f, 0f, 0f, 0f }, f[12..24]);
        Assert.All(f[24..], x => Assert.Equal(0f, x));
        // JF: the wrap rides the first of the two floats F1c reserved (InkRegion.Wrap; 0 on an open chart, as above).
        Assert.Equal(10, InkRegions.OffWrap);
        Assert.Equal(0.37f, InkRegions.Pack([a with { Wrap = 0.37f }])[InkRegions.OffWrap]);
        Assert.Throws<ArgumentException>(() => InkRegions.Pack([a with { Wrap = -1f }]));
        Assert.Throws<ArgumentException>(() => InkRegions.Pack(Enumerable.Repeat(a, InkRegions.MaxRecords + 1).ToList()));
    }

    // ---- FW1: the 64-record table, the field patterns first and never dropped (review-2 note N16) ------------------

    /// <summary>Every wanted FIELD-PATTERN record (what a surface is) has a home in the table, and that home is the record
    /// itself (a field pattern never steps); one line per record without. The check N16's item 5 asks for, as a function so
    /// JF's truncation can be run against it as a fixture.</summary>
    private static List<string> FieldHomeProblems(IReadOnlyList<InkRegion> wanted, IReadOnlyList<InkRegion> table, IReadOnlyList<int> map)
    {
        var problems = new List<string>();
        for (var i = 0; i < wanted.Count; i++)
        {
            if (!InkRegions.IsFieldPattern(wanted[i])) continue;
            if (map[i] < 0 || map[i] >= table.Count) problems.Add($"wanted {i} ({wanted[i].PatternOrMotif}) has no record: its vertices draw no surface");
            else if (table[map[i]] != wanted[i]) problems.Add($"wanted {i} ({wanted[i].PatternOrMotif}) is drawn by another record ({table[map[i]].Kind} {table[map[i]].PatternOrMotif})");
        }
        return problems;
    }

    /// <summary>
    /// N16 item 5's first fixture: twenty field-pattern records of twenty distinct drawings (a head-to-toe layered figure's
    /// surfaces before FW1 merged them per drawing) and fifty ornament records, the ornament half of it wanted FIRST (the
    /// order a figure's pieces arrive in must never decide what is dropped). The table puts the twenty surfaces first, in
    /// wanted order, each its own record; the ornament steps down to fit 64, every step printed and none naming a surface;
    /// every wanted record has a home. JF's behaviour as a fixture (the table of 16, every record past it pointing at no
    /// record) loses four surfaces, and the check is red. FW5 (note N19): the shipped table is 252 records, which hold all
    /// seventy with no step (TheTableHoldsAHeavyT4FigureWithNoStep); the RUNTIME's step law is still FW1's, so it is
    /// exercised here at FW1's 64 as the cap a caller passes (Build's cap may be any size up to MaxRecords).
    /// </summary>
    [Fact]
    public void FieldPatternsAreFirstAndNeverDropped()
    {
        // FW5 (N19): 252 since FW5; FW1's 64 is the cap this fixture steps at (and the red cap of
        // TheTableHoldsAHeavyT4FigureWithNoStep below), so the step law is still seen to work.
        Assert.Equal(252, InkRegions.MaxRecords);
        const int stepCap = 64;
        var surfaces = Enumerable.Range(0, 20).Select(i => InkRegions.FieldEverywhere(
            GearGrammar.FieldPatterns[1 + i % (GearGrammar.FieldPatterns.Count - 1)], i % 2 == 0 ? "ink.dark" : "ink.mid",
            0.010f + 0.001f * i, 0.45f)).ToList();
        string[] motifs = ["diaper", "foliate", "damask", "rope", "pearl", "meander", "interlace", "runningScroll", "line", "doubleLine"];
        var ornament = Enumerable.Range(0, 50).Select(i =>
        {
            var kind = i % 3 == 0 ? "field" : i % 3 == 1 ? "band" : "border";
            return new InkRegion(0f, 1f, 0.01f * i, 0.01f * i + 0.008f, kind, motifs[i % motifs.Length], "ink.mid", 0.025f, 0.4f, kind == "border" ? 0.012f : 0f);
        }).ToList();
        var wanted = ornament.Take(25).Concat(surfaces).Concat(ornament.Skip(25)).ToList();
        Assert.Equal(70, wanted.Distinct().Count());

        var (table, degraded, over) = InkRegions.Build(wanted, stepCap, out var map);
        Assert.False(over);
        Assert.InRange(table.Count, 21, stepCap);
        Assert.Equal(surfaces, table.Take(20));
        Assert.NotEmpty(degraded);
        Assert.All(degraded, l => Assert.DoesNotContain(GearGrammar.FieldPatterns, p => l.Contains("engrave." + p + "@", StringComparison.Ordinal)));
        Assert.Empty(FieldHomeProblems(wanted, table, map));
        for (var i = 0; i < wanted.Count; i++)
        {
            Assert.InRange(map[i], 0, table.Count - 1);
            Assert.Equal(wanted[i].PatternOrMotif, table[map[i]].PatternOrMotif);
        }

        // JF's table as a fixture: 16 records kept and every later index pointing at no record (LookAssembler's Take and
        // Remap before FW1). Four surfaces lose their record: the legs and boots of a heavy figure draw no mail.
        var (wide, _, overAt16) = InkRegions.Build(wanted, 16, out var wideMap);
        Assert.True(overAt16);
        var jfTable = wide.Take(16).ToList();
        var jfMap = wideMap.Select(m => m < 16 ? m : -1).ToArray();
        var red = FieldHomeProblems(wanted, jfTable, jfMap);
        Assert.Equal(4, red.Count);
    }

    /// <summary>
    /// N16 item 1: a field pattern is ONE full-chart record per drawing (InkRegions.FieldEverywhere: the sentinel bounds,
    /// wrap 0), so twenty pieces that share four drawings (a mail coat's sleeves, skirt and hood, a quilted gambeson's
    /// panels) want four records: equal drawings are exact duplicates and merge silently. The sentinel is inside every
    /// chart, packs finite, and only a field pattern may be written so (a motif is ornament, bounded by its own region).
    /// </summary>
    [Fact]
    public void FullChartRecordsAreOnePerDrawing()
    {
        var drawings = new (string Pattern, string Role, float Period, float Contrast)[]
        {
            ("mail.riveted", "ink.dark", 0.020f, 0.45f), ("quilt.diamond", "ink.dark", 0.060f, 0.25f),
            ("leather.grain", "ink.dark", 0.012f, 0.10f), ("cloth.plain", "ink.dark", 0.010f, 0.08f),
        };
        var wanted = Enumerable.Range(0, 20).Select(i =>
        {
            var d = drawings[i % 4];
            return InkRegions.FieldEverywhere(d.Pattern, d.Role, d.Period, d.Contrast);
        }).ToList();
        var (table, degraded, over) = InkRegions.Build(wanted, InkRegions.MaxRecords, out var map);
        Assert.Equal(4, table.Count);
        Assert.Empty(degraded);
        Assert.False(over);
        Assert.Equal(Enumerable.Range(0, 20).Select(i => i % 4), map);
        Assert.All(table, r => Assert.True(InkRegions.IsEverywhere(r) && InkRegions.IsFieldPattern(r)));
        var r0 = table[0];
        Assert.Equal((-InkRegions.EverywhereBound, InkRegions.EverywhereBound, -InkRegions.EverywhereBound, InkRegions.EverywhereBound, 0f, "field"),
                     (r0.U0, r0.U1, r0.V0, r0.V1, r0.Wrap, r0.Kind));
        Assert.All(InkRegions.Pack(table), x => Assert.True(float.IsFinite(x)));
        Assert.False(InkRegions.IsEverywhere(new InkRegion(0f, 1f, 0f, 1f, "field", "mail.riveted", "ink.dark", 0.02f, 0.45f, 0f)));
        Assert.False(InkRegions.IsFieldPattern(new InkRegion(0f, 1f, 0f, 1f, "field", "diaper", "ink.dark", 0.03f, 0.4f, 0f)));
        Assert.Throws<ArgumentException>(() => InkRegions.FieldEverywhere("diaper", "ink.dark", 0.03f, 0.4f));
    }

    /// <summary>
    /// Request F2b-3 (FW1): a record carries its FIXED surface role (the thread of edge.leather's T3 contrast stitching, and
    /// the two fur swatches) in its last float, 1 + the role's index in MaterialPaletteConfig.FixedRoles, 0 for a value-only
    /// record (every record before FW1, so they pack as before); any other word is refused. A thread dash and a value-only
    /// dash are two drawings, never one.
    /// </summary>
    [Fact]
    public void TheSurfaceRidesTheLastFloat()
    {
        var dash = new InkRegion(0f, 1f, 0.10f, 0.12f, "band", "stitch.row", "ink.dark", 0.012f, 0.45f, 0.004f);
        Assert.Equal(11, InkRegions.OffSurface);
        Assert.Equal(new[] { "thread", "fur_dark", "fur_light" }, MaterialPaletteConfig.FixedRoles);
        Assert.Equal(0f, InkRegions.Pack([dash])[InkRegions.OffSurface]);
        Assert.Equal(1f, InkRegions.Pack([dash with { Surface = "thread" }])[InkRegions.OffSurface]);
        Assert.Equal(2f, InkRegions.Pack([dash with { Surface = "fur_dark" }])[InkRegions.OffSurface]);
        Assert.Equal(3f, InkRegions.Pack([dash with { Surface = "fur_light" }])[InkRegions.OffSurface]);
        Assert.Throws<ArgumentException>(() => InkRegions.Pack([dash with { Surface = "leather" }]));
        Assert.Throws<ArgumentException>(() => InkRegions.Build([dash with { Surface = "ink.dark" }], 16));
        var (table, _, _) = InkRegions.Build([dash, dash with { Surface = "thread" }, dash with { Surface = "thread" }], 16, out var map);
        Assert.Equal(2, table.Count);
        Assert.Equal(new[] { 0, 1, 1 }, map);
    }

    // ---- FW5: the table holds a heavy T4 figure, and a step is a layout failure (review-2 note N19) -------------------

    /// <summary>A toy heavy head-to-toe look at T4 as AR1a-fix measured it (171 records, memo AR1a-fix open issue 2):
    /// <paramref name="n"/> DISTINCT records that never merge - each its own motif, bounds, kind and inset - so the count
    /// is the count the table must hold. Surfaces first (the figure's drawings), then the ornament of every piece.</summary>
    private static List<InkRegion> HeavyFigure(int n)
    {
        var list = new List<InkRegion>();
        var patterns = GearGrammar.FieldPatterns.Where(p => p != "stitch.row").ToList();
        var roles = GearGrammar.InkRoles;
        // The surfaces: one full-chart record per distinct drawing (pattern x role x period), FW1's N16 item 1.
        for (var i = 0; list.Count < Math.Min(n, 24); i++)
            list.Add(InkRegions.FieldEverywhere(patterns[i % patterns.Count], roles[i % roles.Count], 0.010f + 0.001f * (i / patterns.Count), 0.45f));
        string[] motifs = ["diaper", "foliate", "damask", "rope", "pearl", "meander", "interlace", "runningScroll", "line", "doubleLine"];
        for (var i = 0; list.Count < n; i++)
        {
            var kind = i % 3 == 0 ? "field" : i % 3 == 1 ? "band" : "border";
            // Distinct bounds AND a distinct period per record: a step merges only alike drawings, so none of these can
            // ever merge, and a cap below n must step or run over.
            list.Add(new InkRegion(0f, 1f, 0.002f * i, 0.002f * i + 0.0015f, kind, motifs[i % motifs.Length], roles[i % roles.Count],
                                   0.020f + 0.0001f * i, 0.4f, kind == "border" ? 0.012f : 0f));
        }
        Assert.Equal(n, list.Distinct().Count());
        return list;
    }

    /// <summary>
    /// FW5 (review-2 note N19, items 2-4; RV4R2-62): the table is 252 records (252 x 48 B = 12,096 B on the GPU), under
    /// the byte index's 254 (MissByte and NoRegionByte keep their two values), so a toy heavy head-to-toe look at 171
    /// records keeps every record at its own kind with no step and no line from LayoutFailures; a table of exactly
    /// MaxRecords distinct records fits the same way; MaxRecords + 1 distinct surfaces is the marked failure (over, the
    /// records past the cap drawing the miss) and LayoutFailures says so. FW1's 64 restored as the fixture cap: the same
    /// heavy look needs steps, and LayoutFailures is red with one line per step - the silent ornament step CP1's pictures
    /// showed as a layout constant deciding what a T4 look may wear. The config's budgets.inkRegionsPerLook follows
    /// MaxRecords (GearDetailsConfigTests pins them equal).
    /// </summary>
    [Fact]
    public void TheTableHoldsAHeavyT4FigureWithNoStep()
    {
        Assert.Equal(252, InkRegions.MaxRecords);
        Assert.True(InkRegions.MaxRecords <= InkRegions.MissByte - 1, "the table may never reach the miss index");
        Assert.Equal(12096, InkRegions.TableBytes);
        Assert.Equal(16384, InkRegions.GuaranteedUniformBlockBytes);
        Assert.True(InkRegions.TableBytes < InkRegions.GuaranteedUniformBlockBytes);

        var heavy = HeavyFigure(171);
        var (table, degraded, over) = InkRegions.Build(heavy, InkRegions.MaxRecords, out var map);
        Assert.False(over);
        Assert.Empty(degraded);
        Assert.Equal(171, table.Count);
        Assert.Equal(Enumerable.Range(0, 171), map);
        for (var i = 0; i < heavy.Count; i++) Assert.Equal(heavy[i], table[map[i]]);
        Assert.Empty(InkRegions.LayoutFailures(heavy, InkRegions.MaxRecords));

        // Exactly MaxRecords distinct records fit; the packed table is the shader's whole array.
        var full = HeavyFigure(InkRegions.MaxRecords);
        var (fullTable, fullSteps, fullOver) = InkRegions.Build(full, InkRegions.MaxRecords, out _);
        Assert.False(fullOver);
        Assert.Empty(fullSteps);
        Assert.Equal(InkRegions.MaxRecords, fullTable.Count);
        Assert.Equal(InkRegions.MaxRecords * InkRegions.FloatsPerRecord, InkRegions.Pack(fullTable).Length);
        Assert.Empty(InkRegions.LayoutFailures(full, InkRegions.MaxRecords));

        // MaxRecords + 1 distinct SURFACES (which never step or merge) is the marked failure: over, nothing dropped, the
        // record past the cap named, and Pack refuses the whole table (the assembler marks the vertices past the cap).
        var surfaces = Enumerable.Range(0, InkRegions.MaxRecords + 1).Select(i => InkRegions.FieldEverywhere(
            GearGrammar.FieldPatterns[1 + i % (GearGrammar.FieldPatterns.Count - 1)], GearGrammar.InkRoles[i % GearGrammar.InkRoles.Count],
            0.010f + 0.0001f * i, 0.45f)).ToList();
        Assert.Equal(InkRegions.MaxRecords + 1, surfaces.Distinct().Count());
        var (overTable, overSteps, isOver) = InkRegions.Build(surfaces, InkRegions.MaxRecords, out _);
        Assert.True(isOver);
        Assert.Empty(overSteps);
        Assert.Equal(InkRegions.MaxRecords + 1, overTable.Count);
        Assert.Throws<ArgumentException>(() => InkRegions.Pack(overTable));
        var overLines = InkRegions.LayoutFailures(surfaces, InkRegions.MaxRecords);
        Assert.Single(overLines);
        Assert.Contains($"wants {InkRegions.MaxRecords + 1} records", overLines[0]);

        // FW1's 64 as the fixture cap: the heavy look steps its ornament (silently, before FW5) and the check is red.
        var (t64, d64, over64) = InkRegions.Build(heavy, 64, out var map64);
        Assert.NotEmpty(d64);
        Assert.All(map64, i => Assert.InRange(i, 0, t64.Count - 1));
        var red = InkRegions.LayoutFailures(heavy, 64);
        Assert.NotEmpty(red);
        Assert.All(red, l => Assert.StartsWith("layout: ", l, StringComparison.Ordinal));
        Assert.Equal(d64.Count + (over64 ? 1 : 0), red.Count);
    }

    // ---- FW6: each piece's footprints joined, so the real heavy T4 fits with no step (fold-in plan 5.3; note N19) ----

    /// <summary>Whether a chart point is inside a record's rectangle, closed on every side: the CPU mirror of the
    /// shader's pd_inside away from its one-pixel smoothstep (a full-chart record is inside everywhere).</summary>
    private static bool Inside(InkRegion r, float u, float v)
        => InkRegions.IsEverywhere(r) || (u >= r.U0 && u <= r.U1 && v >= r.V0 && v <= r.V1);

    /// <summary>
    /// The per-mesh losslessness check FW6's join must pass, one line per problem: for every table record and every
    /// piece that has wanted records drawn by it, those records draw the same drawing (all but the bounds) and the
    /// record's rectangle is EXACTLY the union of their rectangles - sampled on a grid over the rectangle and a margin
    /// round it, every row and column through each member's own edges included. On that mesh the record a vertex reads
    /// then draws the very pixels its own records asked for: no ink on a pixel none of them covers (a spill from
    /// another piece, or a hull wider than its members) and none missing.
    /// </summary>
    private static List<string> FootprintProblems(IReadOnlyList<InkRegion> wanted, IReadOnlyList<int> pieces, IReadOnlyList<InkRegion> table,
                                                  IReadOnlyList<int> map)
    {
        var problems = new List<string>();
        var pieceOf = new int[wanted.Count];
        for (int k = 0, i = 0; k < pieces.Count; k++)
            for (var c = 0; c < pieces[k]; c++) pieceOf[i++] = k;
        foreach (var group in Enumerable.Range(0, wanted.Count).GroupBy(i => (map[i], pieceOf[i])))
        {
            var rec = table[group.Key.Item1];
            var members = group.Select(i => wanted[i]).ToList();
            if (members.Any(m => (m with { U0 = 0, U1 = 0, V0 = 0, V1 = 0 }) != (rec with { U0 = 0, U1 = 0, V0 = 0, V1 = 0 })))
            {
                problems.Add($"table record {group.Key.Item1} draws another drawing than piece {group.Key.Item2}'s records it stands for");
                continue;
            }
            if (InkRegions.IsEverywhere(rec)) continue;
            var us = members.SelectMany(m => new[] { m.U0, m.U1 }).Concat(Grid(rec.U0, rec.U1)).Distinct().ToList();
            var vs = members.SelectMany(m => new[] { m.V0, m.V1 }).Concat(Grid(rec.V0, rec.V1)).Distinct().ToList();
            var bad = 0;
            foreach (var u in us)
                foreach (var v in vs)
                    if (Inside(rec, u, v) != members.Any(m => Inside(m, u, v))) bad++;
            if (bad > 0) problems.Add($"table record {group.Key.Item1} on piece {group.Key.Item2}: {bad} sampled points differ from the union of its {members.Count} records");
        }
        return problems;

        static IEnumerable<float> Grid(float a, float b)
        {
            var pad = 0.1f * (b - a) + 1e-3f;
            for (var s = 0; s <= 40; s++) yield return a - pad + (b - a + 2 * pad) * s / 40f;
        }
    }

    /// <summary>
    /// FW6: the join on a toy that shows each rule. One piece wants a ridge's flute lines as one overlapping band per
    /// flute (the shape the real heavy T4's 545 flute records have), split at a keep-out into an upper and a lower run,
    /// two bands of another drawing that touch end to end in v, a small field held inside a large one of the same
    /// drawing, a surface field pattern and a bounded patch of the same pattern; a second piece wants a flute run of the same drawing whose rectangles would
    /// join the first piece's in the chart's (u, v). Joined: each run is one record, the abutting bands one, the held
    /// field the holder, the surface and the patch it holds untouched (a field pattern always draws as itself, N16); the two pieces' runs stay apart (a join across them would draw the other
    /// mesh's ink); every member's home holds it and draws its drawing; the sampled union is exact on every mesh. A band
    /// that only meets another across the theta seam (u written past one turn) stays its own record.
    /// </summary>
    [Fact]
    public void EachPiecesFootprintsJoinExactly()
    {
        const float wrap = 0.6f;
        InkRegion Band(float u0, float u1, float v0, float v1, string motif = "line", string role = "ink.lift")
            => new InkRegion(u0, u1, v0, v1, "band", motif, role, 0f, 1f, 0f) { Wrap = wrap };
        var a = new List<InkRegion>();
        for (var i = 0; i < 12; i++) a.Add(Band(0.02f * i, 0.02f * i + 0.12f, 0.10f, 0.30f));   // upper run
        for (var i = 0; i < 12; i++) a.Add(Band(0.02f * i, 0.02f * i + 0.12f, 0.40f, 0.55f));   // lower run (keep-out between)
        a.Add(Band(0.30f, 0.40f, 0.00f, 0.10f, "runningScroll", "ink.dark"));
        a.Add(Band(0.30f, 0.40f, 0.10f, 0.20f, "runningScroll", "ink.dark"));                    // abuts the one above in v
        a.Add(new InkRegion(0.10f, 0.50f, 0.60f, 0.80f, "field", "foliate", "ink.dark", 0.0177f, 1f, 0f) { Wrap = wrap });
        a.Add(new InkRegion(0.20f, 0.30f, 0.65f, 0.70f, "field", "foliate", "ink.dark", 0.0177f, 1f, 0f) { Wrap = wrap });
        a.Add(InkRegions.FieldEverywhere("mail.riveted", "ink.dark", 0.02f, 0.45f));
        var mailPatch = new InkRegion(0.10f, 0.20f, 0.10f, 0.20f, "field", "mail.riveted", "ink.dark", 0.02f, 0.45f, 0f);
        a.Add(mailPatch);                                                                         // a field pattern the surface holds
        a.Add(Band(0.58f, 0.62f, 0.10f, 0.30f));                                                 // across the seam: u past 0.6
        var b = new List<InkRegion>();
        for (var i = 0; i < 6; i++) b.Add(Band(0.20f + 0.02f * i, 0.32f + 0.02f * i, 0.10f, 0.30f));
        var wanted = a.Concat(b).ToList();
        int[] pieces = [a.Count, b.Count];

        var (joined, map) = InkRegions.JoinFootprints(wanted, pieces);
        // Piece a: the upper run, the lower run, the two scroll bands, the foliate holder, the surface, the bounded mail
        // patch (a field pattern draws as itself, N16, so the surface that holds it never absorbs it) and the seam band (7);
        // piece b: its run (1).
        Assert.Equal(8, joined.Count);
        Assert.Equal(Band(a[0].U0, a[11].U1, 0.10f, 0.30f), joined[0]);
        Assert.Equal(Band(a[12].U0, a[23].U1, 0.40f, 0.55f), joined[1]);
        Assert.Equal(Band(0.30f, 0.40f, 0.00f, 0.20f, "runningScroll", "ink.dark"), joined[2]);
        Assert.Equal(new InkRegion(0.10f, 0.50f, 0.60f, 0.80f, "field", "foliate", "ink.dark", 0.0177f, 1f, 0f) { Wrap = wrap }, joined[3]);
        Assert.Equal(InkRegions.FieldEverywhere("mail.riveted", "ink.dark", 0.02f, 0.45f), joined[4]);
        Assert.Equal(mailPatch, joined[5]);
        Assert.Equal(Band(0.58f, 0.62f, 0.10f, 0.30f), joined[6]);
        Assert.Equal(Band(b[0].U0, b[5].U1, 0.10f, 0.30f), joined[7]);
        Assert.All(map.Take(12), m => Assert.Equal(0, m));
        Assert.All(map.Skip(a.Count), m => Assert.Equal(7, m));
        Assert.Empty(FootprintProblems(wanted, pieces, joined, map));

        // The same records as ONE piece (no boundary given) join piece b's run into piece a's: the very spill FW6 refuses,
        // and the losslessness check, which reads the true pieces, is red.
        var (spill, spillMap) = InkRegions.JoinFootprints(wanted, [wanted.Count]);
        Assert.Equal(7, spill.Count);
        Assert.NotEmpty(FootprintProblems(wanted, pieces, spill, spillMap));

        // Two equal pieces (a left and a right) join alike, and the table's exact-duplicate step makes them one record each.
        // At a cap of 7 (the 31 distinct records of a piece over it) they fit with no step; at 6 a step is still needed,
        // and that is the red layout failure, said by the overload with pieces exactly as by the flat one.
        var lr = a.Concat(a).ToList();
        int[] two = [a.Count, a.Count];
        var (lrTable, lrSteps, lrOver) = InkRegions.Build(lr, two, 7, out var lrMap);
        Assert.Equal(7, lrTable.Count);
        Assert.Empty(lrSteps);
        Assert.False(lrOver);
        Assert.Equal(lrMap.Take(a.Count), lrMap.Skip(a.Count));
        Assert.Empty(FootprintProblems(lr, two, lrTable, lrMap));
        Assert.Empty(InkRegions.LayoutFailures(lr, two, 7));
        Assert.NotEmpty(InkRegions.LayoutFailures(lr, two, 6));
    }

    /// <summary>
    /// FW6: a look that fits as it is keeps FW5's table exactly - the same records, map and lines as the flat overload
    /// at every cap it fits - so no look that draws today changes a byte of its packed table (its people hash) and no
    /// held item's sign stamp moves its centre; the join is only for a look the steps would otherwise touch. And the
    /// piece counts are checked: they sum to the wanted list and none is negative.
    /// </summary>
    [Fact]
    public void ALookThatFitsKeepsItsTableExactly()
    {
        var heavy = HeavyFigure(171);
        // Overlapping bands of one drawing on one piece, which the join WOULD merge if it ran.
        var flutes = Enumerable.Range(0, 20).Select(i => new InkRegion(0.02f * i, 0.02f * i + 0.12f, 0.1f, 0.3f, "band", "line", "ink.lift", 0f, 1f, 0f)).ToList();
        var wanted = heavy.Concat(flutes).ToList();
        int[] pieces = [100, 71, 20];
        var (flat, flatSteps, flatOver) = InkRegions.Build(wanted, InkRegions.MaxRecords, out var flatMap);
        var (byPiece, steps, over) = InkRegions.Build(wanted, pieces, InkRegions.MaxRecords, out var map);
        Assert.Equal(191, flat.Count);
        Assert.Equal(flat, byPiece);
        Assert.Equal(flatMap, map);
        Assert.Equal(flatSteps, steps);
        Assert.Equal(flatOver, over);
        Assert.Equal(InkRegions.Pack(flat), InkRegions.Pack(byPiece));
        Assert.Empty(InkRegions.LayoutFailures(wanted, pieces, InkRegions.MaxRecords));

        Assert.Throws<ArgumentException>(() => InkRegions.Build(wanted, [100, 71], InkRegions.MaxRecords, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => InkRegions.Build(wanted, [200, -9], InkRegions.MaxRecords, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => InkRegions.Build(wanted, pieces, InkRegions.MaxRecords + 1, out _));
        Assert.Throws<ArgumentException>(() => InkRegions.JoinFootprints(wanted, [wanted.Count + 1]));
    }

    /// <summary>
    /// FW6's done-when (fold-in plan 5.3), on the REAL heavy T4: track a's toy head-to-toe heavy at T4 (chestplate,
    /// helmet, gauntlets, leggings and boots, every asset's INK records from the Foundation's detail builder on its
    /// published field, gathered in look order exactly as ArmorBudgetTests.TheToyFiguresRealRecordsFitTheTable gathers
    /// them; <see cref="RealHeavyT4Text"/>). 724 records, 453 distinct, 26 drawings, 31 pieces. FW5's flat table steps
    /// 226 ornament records at 252 and LayoutFailures is red (the fixture: the overload without pieces); joined per
    /// piece it is 84 records, every one its own kind, no step, no line, far inside the byte index and the 252 FW5
    /// sized the uniform block for, and the per-mesh losslessness check holds for every record. Dropping the bounds
    /// instead (one record per drawing) would fit in 26 but draw every flute band across its whole chart: red in the
    /// same check, which is why the join keeps the rectangles.
    /// </summary>
    [Fact]
    public void TheRealHeavyT4FitsWithNoStep()
    {
        var (wanted, pieces) = RealHeavyT4();
        Assert.Equal(724, wanted.Count);
        Assert.Equal(31, pieces.Count);
        Assert.Equal(453, wanted.Distinct().Count());
        Assert.Equal(26, wanted.Select(r => r with { U0 = 0, U1 = 0, V0 = 0, V1 = 0 }).Distinct().Count());
        Assert.DoesNotContain(wanted, InkRegions.IsFieldPattern);

        // FW5 as a fixture: the flat table steps the ornament, and the look is a red layout failure.
        var (flat, flatSteps, flatOver) = InkRegions.Build(wanted, InkRegions.MaxRecords, out _);
        Assert.Equal(226, flatSteps.Count);
        Assert.False(flatOver);
        Assert.Equal(InkRegions.MaxRecords, flat.Count);
        Assert.Equal(226, InkRegions.LayoutFailures(wanted, InkRegions.MaxRecords).Count);

        // FW6: each piece's footprints joined - no step, every record its own kind, every mesh drawing exactly its own ink.
        var (table, steps, over) = InkRegions.Build(wanted, pieces, InkRegions.MaxRecords, out var map);
        Assert.Empty(steps);
        Assert.False(over);
        Assert.Equal(84, table.Count);
        Assert.Empty(InkRegions.LayoutFailures(wanted, pieces, InkRegions.MaxRecords));
        Assert.Equal(wanted.Count, map.Length);
        for (var i = 0; i < wanted.Count; i++)
        {
            var home = table[map[i]];
            Assert.Equal(wanted[i].Kind, home.Kind);
            Assert.True(home.U0 <= wanted[i].U0 && home.U1 >= wanted[i].U1 && home.V0 <= wanted[i].V0 && home.V1 >= wanted[i].V1);
        }
        Assert.Empty(FootprintProblems(wanted, pieces, table, map));
        Assert.Equal(InkRegions.MaxRecords * InkRegions.FloatsPerRecord, InkRegions.Pack(table).Length);
        Assert.True(table.Count + 2 <= InkRegions.NoRegionByte, "inside the byte index");

        // One record per drawing with the bounds dropped (the hull of each drawing on the whole figure): 26 records, and
        // every mesh would draw ink where none of its records asked for it.
        var drawings = new List<InkRegion>();
        var hullMap = new int[wanted.Count];
        for (var i = 0; i < wanted.Count; i++)
        {
            var key = wanted[i] with { U0 = 0, U1 = 0, V0 = 0, V1 = 0 };
            var at = drawings.FindIndex(d => (d with { U0 = 0, U1 = 0, V0 = 0, V1 = 0 }) == key);
            if (at < 0) { at = drawings.Count; drawings.Add(wanted[i]); }
            var d0 = drawings[at];
            drawings[at] = d0 with { U0 = Math.Min(d0.U0, wanted[i].U0), U1 = Math.Max(d0.U1, wanted[i].U1), V0 = Math.Min(d0.V0, wanted[i].V0), V1 = Math.Max(d0.V1, wanted[i].V1) };
            hullMap[i] = at;
        }
        Assert.Equal(26, drawings.Count);
        Assert.NotEmpty(FootprintProblems(wanted, pieces, drawings, hullMap));
    }

    /// <summary>
    /// F4 (review4 PLAN row F4's done-when: "the heavy T4's 84 INK records still fit"): the role table changes what a
    /// record's surface code POINTS AT, never the table. The real heavy T4 still joins to 84 records with no step under
    /// the 252 cap; packed against the default role table it is FW1's floats exactly; packed against a full 16-role look
    /// table that opens with the fixed roles it is the same floats again (every record of it names a fixed role or none,
    /// and those keep their codes); and a record naming a role only the look carries takes the look's code.
    /// </summary>
    [Fact]
    public void TheRealHeavyT4StillFitsWithTheRoleTable()
    {
        var (wanted, pieces) = RealHeavyT4();
        var (table, steps, over) = InkRegions.Build(wanted, pieces, InkRegions.MaxRecords, out _);
        Assert.Empty(steps);
        Assert.False(over);
        Assert.Equal(84, table.Count);
        var words = MaterialPaletteConfig.FixedRoles.Concat(Enumerable.Range(0, LookFinish.MaxRoles - MaterialPaletteConfig.FixedRoles.Count).Select(i => $"role{i}")).ToList();
        Assert.Equal(LookFinish.MaxRoles, words.Count);
        var byDefault = InkRegions.Pack(table);
        Assert.Equal(byDefault, InkRegions.Pack(table, MaterialPaletteConfig.FixedRoles));
        Assert.Equal(byDefault, InkRegions.Pack(table, words));
        var gilded = table.Select((r, i) => i == 0 ? r with { Surface = "role12" } : r).ToList();
        Assert.Equal(16f, InkRegions.Pack(gilded, words)[InkRegions.OffSurface]);
        Assert.Throws<ArgumentException>(() => InkRegions.Pack(gilded));
    }

    /// <summary>The real heavy T4's records from <see cref="RealHeavyT4Text"/>, in look order, and each piece's count.</summary>
    private static (List<InkRegion> Wanted, List<int> Pieces) RealHeavyT4()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var drawings = new List<InkRegion>();
        var pieces = new List<List<InkRegion>>();
        foreach (var line in RealHeavyT4Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var w = line.Split(' ');
            if (w[0] == "D")
                drawings.Add(new InkRegion(0f, 0f, 0f, 0f, w[1], w[2], w[3], float.Parse(w[4], inv), float.Parse(w[5], inv), float.Parse(w[6], inv))
                             { Wrap = float.Parse(w[7], inv), Surface = w[8] == "-" ? null : w[8] });
            else if (w[0] == "P") pieces.Add([]);
            else if (w[0] == "=") pieces.Add([.. pieces[int.Parse(w[2], inv)]]);
            else
                pieces[^1].Add(drawings[int.Parse(w[0], inv)] with
                {
                    U0 = float.Parse(w[1], inv), U1 = float.Parse(w[2], inv), V0 = float.Parse(w[3], inv), V1 = float.Parse(w[4], inv),
                });
        }
        return (pieces.SelectMany(p => p).ToList(), pieces.Select(p => p.Count).ToList());
    }

    /// <summary>
    /// N16 item 3 and N17: the detail shader text names its sizes by token, and ComposeShader writes them from the one
    /// source of each - the region array MaxRecords x 3 vec4 (756 since FW5), the region tests MaxRecords (252), the over-cap index
    /// MissByte (254), the sign stamp's array two vec4 per loaded shape word and its clamp the last row - so a table and the
    /// shader that reads it can never disagree. A stamp needs at least the MISS row.
    /// </summary>
    [Fact]
    public void TheShaderSizesAreWrittenFromTheTables()
    {
        const string code = "uniform vec4 ink_regions[PD_INK_VEC4S]; if (r < PD_INK_RECORDS) {} if (r == PD_INK_MISS) {} uniform vec4 shape_profile[PD_SHAPE_VEC4S]; clamp(s, 0, PD_SHAPE_LAST);";
        Assert.Equal("uniform vec4 ink_regions[756]; if (r < 252) {} if (r == 254) {} uniform vec4 shape_profile[54]; clamp(s, 0, 26);",
                     InkRegions.ComposeShader(code, 27));
        Assert.Equal("uniform vec4 ink_regions[756]; if (r < 252) {} if (r == 254) {} uniform vec4 shape_profile[52]; clamp(s, 0, 25);",
                     InkRegions.ComposeShader(code, 26));
        Assert.Throws<ArgumentOutOfRangeException>(() => InkRegions.ComposeShader(code, 0));
        Assert.Equal(254, InkRegions.MissByte);
        Assert.True(InkRegions.MissByte >= InkRegions.MaxRecords && InkRegions.MissByte != InkRegions.NoRegionByte);
    }

    /// <summary>
    /// FL: a finish slot carries its metal lift WITH the lift's f0 target, both from the one rule (FinishSlot.LiftedToward,
    /// MetalLift.Of), packed in the slot's fifth vec4 (x, y, z the target, w a spare 0) at the stride the shader reads
    /// (PD_FINISH_VEC4S / (PD_FINISH_LAST + 1)); a slot with no f0 (a non-metal) carries neither; the identity packs zeros;
    /// a negative target is refused like every other term. A packing that drops the target, or a stride the shader cannot
    /// derive, is red here.
    /// </summary>
    [Fact]
    public void TheSlotCarriesTheLiftWithItsTarget()
    {
        var steel = new FinishSlot { Metallic = 1f }.LiftedToward("#3E5566", "#C4C7CA");
        var (lift, r, g, b) = MetalLift.Of("#3E5566", "#C4C7CA");
        Assert.True(lift > 0f && r > 0f && g > 0f && b > 0f);
        Assert.Equal((lift, r, g, b), (steel.MetalLift, steel.F0R, steel.F0G, steel.F0B));
        var cloth = new FinishSlot().LiftedToward("#64514F", null);
        Assert.Equal((0f, 0f, 0f, 0f), (cloth.MetalLift, cloth.F0R, cloth.F0G, cloth.F0B));
        var look = LookFinish.Identity with { Slots = [FinishSlot.Identity, steel] };
        var packed = look.PackSlots();
        Assert.Equal(5, LookFinish.Vec4sPerSlot);
        Assert.Equal(0, LookFinish.MaxSlots * LookFinish.Vec4sPerSlot % LookFinish.MaxSlots);
        var o = 1 * LookFinish.Vec4sPerSlot * 4;
        Assert.Equal(steel.MetalLift, packed[o + 15]);
        Assert.Equal(new[] { r, g, b, 0f }, packed[(o + 16)..(o + 20)]);
        Assert.All(packed[..(LookFinish.Vec4sPerSlot * 4)], x => Assert.Equal(0f, x));
        var bad = LookFinish.Identity with { Slots = [FinishSlot.Identity, steel with { F0G = -0.1f }] };
        Assert.Contains("lift f0 green", Assert.Throws<ArgumentException>(bad.Validate).Message, StringComparison.Ordinal);
        // The shader's stride: PD_FINISH_VEC4S / (PD_FINISH_LAST + 1) composes to Vec4sPerSlot.
        var composed = InkRegions.ComposeShader("int s = PD_FINISH_VEC4S / (PD_FINISH_LAST + 1);", 1);
        Assert.Equal($"int s = {LookFinish.MaxSlots * LookFinish.Vec4sPerSlot} / ({LookFinish.MaxSlots - 1} + 1);", composed);
    }

    /// <summary>Every shape word of the rows has its own row in the stamp's table, holding its profile, and the MISS row is
    /// `missing`'s; one line per word or row that is not.</summary>
    private static List<string> StampProblems(VisualRows rows, IReadOnlyList<string> words, float[] profile, int missRow)
    {
        var problems = new List<string>();
        foreach (var (word, s) in rows.Shapes)
        {
            var i = -1;
            for (var k = 0; k < words.Count; k++) if (string.Equals(words[k], word, StringComparison.OrdinalIgnoreCase)) { i = k; break; }
            if (i < 0 || (i + 1) * SignStamp.FloatsPerWord > profile.Length) { problems.Add($"'{word}' has no row of its own: it wears another word's sign"); continue; }
            var o = i * SignStamp.FloatsPerWord;
            var want = new float[] { s.Facets, s.Ripple, s.RippleFreq, s.Streaks, s.Serration, s.EdgeSerration, s.Ribs, s.FrontWidth };
            if (!want.SequenceEqual(profile[o..(o + SignStamp.FloatsPerWord)])) problems.Add($"'{word}' row {i} holds another profile");
        }
        if (missRow < 0 || missRow >= words.Count || !string.Equals(words[missRow], SignStamp.MissWord, StringComparison.OrdinalIgnoreCase))
            problems.Add($"the MISS row {missRow} is not '{SignStamp.MissWord}'s");
        return problems;
    }

    /// <summary>
    /// N17 (RV4R2-56): the sign stamp's table is as long as the LOADED rows. A fixture visual-rows.json with a 27th shape
    /// word and `missing` moved into the middle of the file: the 27th word has its own row holding its own profile, the
    /// MISS row is found by its word wherever it sits, a word with no row resolves to it (said by the caller, D21), and an
    /// empty word is no sign. F2e's 26-row table as a fixture (the cap restored, the index clamped to 25) gives the new word
    /// no row of its own: red.
    /// </summary>
    [Fact]
    public void TheSignStampIsSizedFromTheRows()
    {
        var src = JsonNode.Parse(File.ReadAllText(LookConfigTests.ShippedPath("visual-rows.json")))!.AsObject();
        var shapes = src["shapes"]!.AsObject();
        var shipped = shapes.Where(kv => !kv.Key.StartsWith('_')).Select(kv => kv.Key).ToList();
        Assert.Equal(26, shipped.Count);
        Assert.Equal(SignStamp.MissWord, shipped[^1]);
        var fixture = new JsonObject();
        var placed = 0;
        foreach (var (k, v) in shapes)
        {
            if (k == SignStamp.MissWord) continue;
            fixture[k] = v!.DeepClone();
            if (!k.StartsWith('_') && ++placed == 13) fixture[SignStamp.MissWord] = shapes[SignStamp.MissWord]!.DeepClone();
        }
        fixture["zigzag"] = JsonNode.Parse("""{ "facets": 7, "ripple": 0.125, "rippleFreq": 5, "streaks": 4, "serration": 0.25, "edgeSerration": 0.0625, "ribs": 2, "frontWidth": 1.5 }""");
        src["shapes"] = fixture;
        var root = Path.Combine(Path.GetTempPath(), "fw1-signstamp-" + Environment.ProcessId);
        Directory.CreateDirectory(Path.Combine(root, "Definitions.JSON"));
        try
        {
            File.WriteAllText(Path.Combine(root, "Definitions.JSON", "visual-rows.json"), src.ToJsonString());
            var rows = new VisualRows();
            rows.Load(root);
            Assert.True(rows.ShapesLoaded);
            Assert.Equal(27, rows.Shapes.Count);

            var (words, profile, miss) = SignStamp.Table(rows);
            Assert.Equal(27, words.Count);
            Assert.Equal(27 * SignStamp.FloatsPerWord, profile.Length);
            Assert.Equal(13, miss);
            Assert.Equal("zigzag", words[26]);
            Assert.Equal(new float[] { 7, 0.125f, 5, 4, 0.25f, 0.0625f, 2, 1.5f }, profile[(26 * 8)..(27 * 8)]);
            Assert.Empty(StampProblems(rows, words, profile, miss));
            Assert.Equal(26, SignStamp.RowOf(words, miss, "ZigZag", out var m1));
            Assert.False(m1);
            Assert.Equal(miss, SignStamp.RowOf(words, miss, "no-such-word", out var m2));
            Assert.True(m2);
            Assert.Equal(-1, SignStamp.RowOf(words, miss, "", out var m3));
            Assert.False(m3);

            // F2e's table as a fixture: 26 rows, the index clamped to 25.
            var red = StampProblems(rows, words.Take(26).ToList(), profile[..(26 * 8)], Math.Min(miss, 25));
            Assert.Contains(red, p => p.StartsWith("'zigzag' has no row", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// THE REAL HEAVY T4's INK RECORDS (FW6w, 2026-11-01): track a's toy head-to-toe heavy at T4 as
    /// ArmorBudgetTests.TheToyFiguresRealRecordsFitTheTable gathers them (AR2a's LayeredBench, the toy outfits, Planoman's
    /// standard build, every asset's records from DetailBuilder.Build on its published field, in look order), dumped once
    /// in a throwaway clone of `a` (scratchpad/w19/FW6w/records.tsv; mkfixture.py wrote this text from it) so the table
    /// half of T101 is held here, in Core, without the armor track's builder. Lines: "D kind motif role period contrast
    /// inset wrap surface" one drawing (its index is its order, "-" no surface); "P asset" a piece begins; "d u0 u1 v0 v1"
    /// one record of drawing d on it; "= asset k" a piece whose records equal piece k's (a right side mirroring its left
    /// in the chart). Floats are written round-trip, so the records are the builder's bit for bit.
    /// </summary>
    private const string RealHeavyT4Text = """
        D band pearl ink.dark 0.0354 1 0 0.39139977 -
        D field hatch ink.dark 0 1 0 0.55513513 -
        D field hatch ink.dark 0 1 0 0.3739516 -
        D field hatch ink.dark 0 1 0 0.37348822 -
        D field pearl ink.dark 0.0354 1 0 0.55513513 -
        D field pearl ink.dark 0.0354 1 0 0.3739516 -
        D field pearl ink.dark 0.0354 1 0 0.37348822 -
        D band runningScroll ink.dark 0.01416 1 0 0.55513513 -
        D band runningScroll ink.dark 0.01416 1 0 0.3739516 -
        D band runningScroll ink.dark 0.01416 1 0 0.37348822 -
        D band runningScroll ink.dark 0.01416 1 0 0.31334525 -
        D field foliate ink.dark 0.0177 1 0 0.31334525 -
        D band line ink.lift 0 1 0 0.31334525 -
        D band line ink.lift 0 1 0 0.85348064 -
        D band runningScroll ink.dark 0.01416 1 0 0.85348064 -
        D field foliate ink.dark 0.0177 1 0 0.85348064 -
        D band runningScroll ink.dark 0.01416 1 0 0.3632938 -
        D field foliate ink.dark 0.0177 1 0 0.3632938 -
        D band line ink.lift 0 1 0 0.3632938 -
        D band runningScroll ink.dark 0.01416 1 0 0.39139977 -
        D field foliate ink.dark 0.0177 1 0 0.39139977 -
        D band line ink.lift 0 1 0 0.39139977 -
        D band runningScroll ink.dark 0.01416 1 0 0.57691425 -
        D field foliate ink.dark 0.0177 1 0 0.57691425 -
        D band line ink.lift 0 1 0 0.57691425 -
        D field pearl ink.dark 0.0354 1 0 0.85348064 -
        P soft.boot.L
        0 0.08793794 0.10776194 0.6874331 0.95227027
        = soft.boot.R 0
        P rigid.greathelm
        1 0 0.5397147 -0.03776499 0.03776499
        2 0 0.36356407 -0.007875349 0.007875349
        3 0 0.36311355 0.03832411 0.08942292
        4 -0.009912 0.5496267 -0.047676988 0.047676988
        5 -0.009912 0.37347606 -0.01778735 0.01778735
        6 -0.009912 0.37302554 0.02841211 0.09933492
        7 0 0.5397147 -0.03776499 0.03776499
        8 0 0.36356407 -0.007875349 0.007875349
        9 0 0.36311355 0.03832411 0.08942292
        P cop.shoulder.L
        10 0.252417 0.48742595 0 0.12429811
        11 0.252417 0.48742595 0 0.12429811
        12 0.252417 0.3244938 -0.059 0.18329811
        12 0.20649381 0.252417 -0.059 0
        12 0.20649381 0.252417 0.12429811 0.18329811
        12 0.252417 0.335746 -0.059 0.18329811
        12 0.21774599 0.252417 -0.059 0
        12 0.21774599 0.252417 0.12429811 0.18329811
        12 0.252417 0.34646004 -0.059 0.18329811
        12 0.22846004 0.252417 -0.059 0
        12 0.22846004 0.252417 0.12429811 0.18329811
        12 0.252417 0.35658917 -0.059 0.18329811
        12 0.23858917 0.252417 -0.059 0
        12 0.23858917 0.252417 0.12429811 0.18329811
        12 0.252417 0.3663564 -0.059 0.18329811
        12 0.24835639 0.252417 -0.059 0
        12 0.24835639 0.252417 0.12429811 0.18329811
        12 -0.05556552 0.06243448 -0.059 0.18329811
        12 -0.04636182 0.07163818 -0.059 0.18329811
        12 -0.03735701 0.08064299 -0.059 0.18329811
        12 -0.028507315 0.089492686 -0.059 0.18329811
        12 -0.019753322 0.09824668 -0.059 0.18329811
        12 -0.011070862 0.10692914 -0.059 0.18329811
        12 -0.0024237614 0.11557624 -0.059 0.18329811
        12 0.0062233433 0.124223344 -0.059 0.18329811
        12 0.014905803 0.13290581 -0.059 0.18329811
        12 0.023659796 0.1416598 -0.059 0.18329811
        12 0.03250949 0.15050949 -0.059 0.18329811
        12 0.041514296 0.1595143 -0.059 0.18329811
        12 0.050718 0.168718 -0.059 0.18329811
        12 0.06014131 0.1740807 -0.059 0.18329811
        12 0.1740807 0.17814131 -0.059 0
        12 0.1740807 0.17814131 0.12429811 0.18329811
        12 0.06990857 0.1740807 -0.059 0.18329811
        12 0.1740807 0.18790857 -0.059 0
        12 0.1740807 0.18790857 0.12429811 0.18329811
        12 0.08003768 0.1740807 -0.059 0.18329811
        12 0.1740807 0.19803768 -0.059 0
        12 0.1740807 0.19803768 0.12429811 0.18329811
        12 0.09075172 0.1740807 -0.059 0.18329811
        12 0.1740807 0.20875172 -0.059 0
        12 0.1740807 0.20875172 0.12429811 0.18329811
        12 0.10200391 0.1740807 -0.059 0.18329811
        12 0.1740807 0.22000392 -0.059 0
        12 0.1740807 0.22000392 0.12429811 0.18329811
        = cop.shoulder.R 3
        P lames.shoulder.L
        10 0.252417 0.48742595 0.12429811 0.21752168
        11 0.252417 0.48742595 0.12429811 0.21752168
        12 0.19587684 0.31387684 0.06529811 0.27652168
        12 0.20865965 0.32665965 0.06529811 0.27652168
        12 0.22144249 0.3394425 0.06529811 0.27652168
        12 0.23422535 0.35222536 0.06529811 0.27652168
        12 0.2470082 0.3650082 0.06529811 0.27652168
        12 -0.05355419 0.064445816 0.06529811 0.27652168
        12 -0.0407713 0.0772287 0.06529811 0.27652168
        12 -0.027988456 0.090011545 0.06529811 0.27652168
        12 -0.015205648 0.10279436 0.06529811 0.27652168
        12 -0.0024228515 0.115577154 0.06529811 0.27652168
        12 0.010359918 0.12835991 0.06529811 0.27652168
        12 0.023142634 0.14114264 0.06529811 0.27652168
        12 0.035925318 0.15392531 0.06529811 0.27652168
        12 0.048707962 0.16670796 0.06529811 0.27652168
        12 0.06149057 0.17949057 0.06529811 0.27652168
        12 0.07427316 0.19227317 0.06529811 0.27652168
        12 0.087055735 0.20505574 0.06529811 0.27652168
        12 0.09983832 0.21783832 0.06529811 0.27652168
        12 0.112620905 0.2306209 0.06529811 0.27652168
        = lames.shoulder.R 5
        P rigid.cuirass
        13 -0.10673333 0.12926668 0.07588896 0.59251773
        13 -0.08167823 0.15432177 0.07588896 0.59251773
        13 -0.05727299 0.17780846 0.07588896 0.59251773
        13 0.17780846 0.17872702 0.07588896 0.31634516
        13 0.17780846 0.17872702 0.47451773 0.59251773
        13 -0.033808343 0.17780846 0.07588896 0.59251773
        13 0.17780846 0.20219167 0.07588896 0.31634516
        13 0.17780846 0.20219167 0.47451773 0.59251773
        13 -0.011386386 0.17780846 0.07588896 0.59251773
        13 0.17780846 0.22461362 0.07588896 0.31634516
        13 0.17780846 0.22461362 0.47451773 0.59251773
        13 0.010066942 0.17780846 0.07588896 0.59251773
        13 0.17780846 0.24606694 0.07588896 0.31634516
        13 0.17780846 0.24606694 0.47451773 0.59251773
        13 0.0307377 0.17780846 0.07588896 0.59251773
        13 0.24893185 0.2667377 0.07588896 0.59251773
        13 0.17780846 0.24893185 0.07588896 0.31634516
        13 0.17780846 0.24893185 0.47451773 0.59251773
        13 0.050848223 0.17780846 0.07588896 0.59251773
        13 0.24893185 0.28684822 0.07588896 0.59251773
        13 0.17780846 0.24893185 0.07588896 0.31634516
        13 0.17780846 0.24893185 0.47451773 0.59251773
        13 0.070611 0.17780846 0.07588896 0.42991796
        13 0.24893185 0.306611 0.07588896 0.42991796
        13 0.17780846 0.24893185 0.07588896 0.31634516
        13 0.090238646 0.17780846 0.07588896 0.42991796
        13 0.24893185 0.32623866 0.07588896 0.42991796
        13 0.17780846 0.24893185 0.07588896 0.31634516
        13 0.10985866 0.17780846 0.07588896 0.42991796
        13 0.24893185 0.34585866 0.07588896 0.42991796
        13 0.17780846 0.24893185 0.07588896 0.31634516
        13 0.12955423 0.17780846 0.07588896 0.42991796
        13 0.24893185 0.36555424 0.07588896 0.42991796
        13 0.17780846 0.24893185 0.07588896 0.31634516
        13 0.14945139 0.17780846 0.07588896 0.59251773
        13 0.24893185 0.3854514 0.07588896 0.59251773
        13 0.17780846 0.24893185 0.07588896 0.31634516
        13 0.17780846 0.24893185 0.47451773 0.59251773
        13 0.16973574 0.17780846 0.07588896 0.59251773
        13 0.24893185 0.40573576 0.07588896 0.59251773
        13 0.17780846 0.24893185 0.07588896 0.31634516
        13 0.17780846 0.24893185 0.47451773 0.59251773
        13 0.24893185 0.4266649 0.07588896 0.59251773
        13 0.19066489 0.24893185 0.07588896 0.31634516
        13 0.19066489 0.24893185 0.47451773 0.59251773
        13 0.24893185 0.44857416 0.07588896 0.59251773
        13 0.21257415 0.24893185 0.07588896 0.31634516
        13 0.21257415 0.24893185 0.47451773 0.59251773
        13 0.24893185 0.4715242 0.07588896 0.59251773
        13 0.23552419 0.24893185 0.07588896 0.31634516
        13 0.23552419 0.24893185 0.47451773 0.59251773
        13 0.2594811 0.4954811 0.07588896 0.59251773
        13 0.2842638 0.5202638 0.07588896 0.59251773
        13 0.30952293 0.5455229 0.07588896 0.59251773
        13 0.3347555 0.57075554 0.07588896 0.59251773
        13 0.35948914 0.59548914 0.07588896 0.59251773
        13 0.38338202 0.6045488 0.07588896 0.59251773
        13 0.6045488 0.619382 0.07588896 0.31634516
        13 0.6045488 0.619382 0.47451773 0.59251773
        13 0.4062634 0.6045488 0.07588896 0.59251773
        13 0.6045488 0.6422634 0.07588896 0.31634516
        13 0.6045488 0.6422634 0.47451773 0.59251773
        13 0.42813185 0.6045488 0.07588896 0.59251773
        13 0.6045488 0.6641318 0.07588896 0.31634516
        13 0.6045488 0.6641318 0.47451773 0.59251773
        13 0.4490398 0.6045488 0.07588896 0.59251773
        13 0.6756722 0.68503976 0.07588896 0.59251773
        13 0.6045488 0.6756722 0.07588896 0.31634516
        13 0.6045488 0.6756722 0.47451773 0.59251773
        13 0.46927837 0.6045488 0.07588896 0.59251773
        13 0.6756722 0.7052784 0.07588896 0.59251773
        13 0.6045488 0.6756722 0.07588896 0.31634516
        13 0.6045488 0.6756722 0.47451773 0.59251773
        13 0.4891503 0.6045488 0.07588896 0.42991796
        13 0.6756722 0.7251503 0.07588896 0.42991796
        13 0.6045488 0.6756722 0.07588896 0.31634516
        13 0.50883704 0.6045488 0.07588896 0.42991796
        13 0.6756722 0.74483705 0.07588896 0.42991796
        13 0.6045488 0.6756722 0.07588896 0.31634516
        13 0.52845705 0.6045488 0.07588896 0.42991796
        13 0.6756722 0.76445705 0.07588896 0.42991796
        13 0.6045488 0.6756722 0.07588896 0.31634516
        13 0.54809356 0.6045488 0.07588896 0.42991796
        13 0.6756722 0.78409356 0.07588896 0.42991796
        13 0.6045488 0.6756722 0.07588896 0.31634516
        13 0.5678563 0.6045488 0.07588896 0.59251773
        13 0.6756722 0.8038563 0.07588896 0.59251773
        13 0.6045488 0.6756722 0.07588896 0.31634516
        13 0.6045488 0.6756722 0.47451773 0.59251773
        13 0.5879921 0.6045488 0.07588896 0.59251773
        13 0.6756722 0.8239921 0.07588896 0.59251773
        13 0.6045488 0.6756722 0.07588896 0.31634516
        13 0.6045488 0.6756722 0.47451773 0.59251773
        13 0.6756722 0.84470856 0.07588896 0.59251773
        13 0.60870856 0.6756722 0.07588896 0.31634516
        13 0.60870856 0.6756722 0.47451773 0.59251773
        13 0.6756722 0.86622393 0.07588896 0.59251773
        13 0.6302239 0.6756722 0.07588896 0.31634516
        13 0.6302239 0.6756722 0.47451773 0.59251773
        13 0.6756722 0.8887145 0.07588896 0.59251773
        13 0.6527145 0.6756722 0.07588896 0.31634516
        13 0.6527145 0.6756722 0.47451773 0.59251773
        13 0.67624307 0.91224307 0.07588896 0.59251773
        13 0.70069736 0.93669736 0.07588896 0.59251773
        14 0 0.17780846 0.19388896 0.47451773
        14 0.24893185 0.6045488 0.19388896 0.47451773
        14 0.17780846 0.24893185 0.19388896 0.31634516
        14 0.6756722 0.82977283 0.19388896 0.47451773
        14 0.6045488 0.6756722 0.19388896 0.31634516
        15 0 0.17780846 0.19388896 0.47451773
        15 0.24893185 0.6045488 0.19388896 0.47451773
        15 0.17780846 0.24893185 0.19388896 0.31634516
        15 0.6756722 0.82977283 0.19388896 0.47451773
        15 0.6045488 0.6756722 0.19388896 0.31634516
        13 -0.047733326 0.07026668 0.13488896 0.5335177
        13 -0.022678226 0.095321774 0.13488896 0.5335177
        13 0.0017270101 0.119727015 0.13488896 0.5335177
        13 0.02519166 0.14319167 0.13488896 0.5335177
        13 0.047613613 0.16561362 0.13488896 0.5335177
        13 0.06906694 0.17780846 0.13488896 0.5335177
        13 0.17780846 0.18706694 0.13488896 0.31634516
        13 0.17780846 0.18706694 0.47451773 0.5335177
        13 0.0897377 0.17780846 0.13488896 0.5335177
        13 0.17780846 0.2077377 0.13488896 0.31634516
        13 0.17780846 0.2077377 0.47451773 0.5335177
        13 0.10984822 0.17780846 0.13488896 0.5335177
        13 0.17780846 0.22784823 0.13488896 0.31634516
        13 0.17780846 0.22784823 0.47451773 0.5335177
        13 0.129611 0.17780846 0.13488896 0.37091798
        13 0.17780846 0.247611 0.13488896 0.31634516
        13 0.14923865 0.17780846 0.13488896 0.37091798
        13 0.24893185 0.26723865 0.13488896 0.37091798
        13 0.17780846 0.24893185 0.13488896 0.31634516
        13 0.16885866 0.17780846 0.13488896 0.37091798
        13 0.24893185 0.28685868 0.13488896 0.37091798
        13 0.17780846 0.24893185 0.13488896 0.31634516
        13 0.24893185 0.30655423 0.13488896 0.37091798
        13 0.18855423 0.24893185 0.13488896 0.31634516
        13 0.24893185 0.3264514 0.13488896 0.5335177
        13 0.20845139 0.24893185 0.13488896 0.31634516
        13 0.20845139 0.24893185 0.47451773 0.5335177
        13 0.24893185 0.34673575 0.13488896 0.5335177
        13 0.22873574 0.24893185 0.13488896 0.31634516
        13 0.22873574 0.24893185 0.47451773 0.5335177
        13 0.24966489 0.3676649 0.13488896 0.5335177
        13 0.27157417 0.38957417 0.13488896 0.5335177
        13 0.2945242 0.4125242 0.13488896 0.5335177
        13 0.3184811 0.4364811 0.13488896 0.5335177
        13 0.3432638 0.4612638 0.13488896 0.5335177
        13 0.36852294 0.48652294 0.13488896 0.5335177
        13 0.39375553 0.5117555 0.13488896 0.5335177
        13 0.41848913 0.5364891 0.13488896 0.5335177
        13 0.44238204 0.560382 0.13488896 0.5335177
        13 0.4652634 0.5832634 0.13488896 0.5335177
        13 0.48713183 0.6045488 0.13488896 0.5335177
        13 0.6045488 0.60513186 0.13488896 0.31634516
        13 0.6045488 0.60513186 0.47451773 0.5335177
        13 0.5080398 0.6045488 0.13488896 0.5335177
        13 0.6045488 0.6260398 0.13488896 0.31634516
        13 0.6045488 0.6260398 0.47451773 0.5335177
        13 0.52827835 0.6045488 0.13488896 0.5335177
        13 0.6045488 0.6462784 0.13488896 0.31634516
        13 0.6045488 0.6462784 0.47451773 0.5335177
        13 0.5481503 0.6045488 0.13488896 0.37091798
        13 0.6045488 0.6661503 0.13488896 0.31634516
        13 0.56783706 0.6045488 0.13488896 0.37091798
        13 0.6756722 0.6858371 0.13488896 0.37091798
        13 0.6045488 0.6756722 0.13488896 0.31634516
        13 0.58745706 0.6045488 0.13488896 0.37091798
        13 0.6756722 0.70545703 0.13488896 0.37091798
        13 0.6045488 0.6756722 0.13488896 0.31634516
        13 0.6756722 0.72509354 0.13488896 0.37091798
        13 0.6070936 0.6756722 0.13488896 0.31634516
        13 0.6756722 0.7448563 0.13488896 0.5335177
        13 0.62685627 0.6756722 0.13488896 0.31634516
        13 0.62685627 0.6756722 0.47451773 0.5335177
        13 0.6756722 0.76499206 0.13488896 0.5335177
        13 0.6469921 0.6756722 0.13488896 0.31634516
        13 0.6469921 0.6756722 0.47451773 0.5335177
        13 0.6756722 0.78570855 0.13488896 0.5335177
        13 0.6677085 0.6756722 0.13488896 0.31634516
        13 0.6677085 0.6756722 0.47451773 0.5335177
        13 0.6892239 0.8072239 0.13488896 0.5335177
        13 0.71171445 0.8297145 0.13488896 0.5335177
        13 0.7352431 0.85324305 0.13488896 0.5335177
        13 0.7596974 0.87769735 0.13488896 0.5335177
        P rigid.fauld
        14 0 0.82977283 0.091842145 0.20409365
        15 0 0.82977283 0.091842145 0.20409365
        13 -0.04455254 0.073447466 0.032842144 0.26309365
        13 -0.01509617 0.102903835 0.032842144 0.26309365
        13 0.013597806 0.1315978 0.032842144 0.26309365
        13 0.041177418 0.15917742 0.032842144 0.26309365
        13 0.06771245 0.18571246 0.032842144 0.26309365
        13 0.09336965 0.21136965 0.032842144 0.26309365
        13 0.118417285 0.2364173 0.032842144 0.26309365
        13 0.14313413 0.26113415 0.032842144 0.26309365
        13 0.16775501 0.285755 0.032842144 0.26309365
        13 0.19248888 0.31048888 0.032842144 0.26309365
        13 0.21757424 0.33557424 0.032842144 0.26309365
        13 0.24329124 0.36129126 0.032842144 0.26309365
        13 0.26990327 0.38790327 0.032842144 0.26309365
        13 0.297597 0.415597 0.032842144 0.26309365
        13 0.32639775 0.44439775 0.032842144 0.26309365
        13 0.35588643 0.47388643 0.032842144 0.26309365
        13 0.385597 0.50359696 0.032842144 0.26309365
        13 0.4150111 0.5330111 0.032842144 0.26309365
        13 0.44352493 0.5615249 0.032842144 0.26309365
        13 0.4709947 0.58899474 0.032842144 0.26309365
        13 0.49742872 0.61542875 0.032842144 0.26309365
        13 0.5230074 0.64100736 0.032842144 0.26309365
        13 0.5480055 0.6660055 0.032842144 0.26309365
        13 0.5727 0.69070005 0.032842144 0.26309365
        13 0.5973209 0.7153209 0.032842144 0.26309365
        13 0.62207705 0.740077 0.032842144 0.26309365
        13 0.64721185 0.7652119 0.032842144 0.26309365
        13 0.6730074 0.7910074 0.032842144 0.26309365
        13 0.69972295 0.817723 0.032842144 0.26309365
        13 0.727626 0.845626 0.032842144 0.26309365
        13 0.7565049 0.8745049 0.032842144 0.26309365
        P rigid.rerebrace.L
        10 0.252417 0.48742595 0.12429811 0.24859622
        11 0.252417 0.48742595 0.12429811 0.24859622
        12 0.2000044 0.3180044 0.06529811 0.30759624
        12 0.21584968 0.3338497 0.06529811 0.30759624
        12 0.23169495 0.34969494 0.06529811 0.30759624
        12 0.24754024 0.36554024 0.06529811 0.30759624
        12 -0.049959786 0.068040214 0.06529811 0.30759624
        12 -0.0341145 0.083885506 0.06529811 0.30759624
        12 -0.018269233 0.09973077 0.06529811 0.30759624
        12 -0.0024239605 0.11557604 0.06529811 0.30759624
        12 0.013421338 0.13142134 0.06529811 0.30759624
        12 0.029266637 0.14726664 0.06529811 0.30759624
        12 0.04511197 0.16311197 0.06529811 0.30759624
        12 0.06095726 0.17895727 0.06529811 0.30759624
        12 0.07680264 0.19480264 0.06529811 0.30759624
        12 0.09264796 0.21064797 0.06529811 0.30759624
        12 0.10849329 0.22649328 0.06529811 0.30759624
        = rigid.rerebrace.R 9
        P cop.elbow.L
        10 0.039168157 0.19584078 0.24859622 0.32317507
        11 0.039168157 0.19584078 0.24859622 0.32317507
        12 0.039168157 0.11789226 0.18959622 0.3821751
        12 -0.00010774115 0.039168157 0.18959622 0.24859622
        12 -0.00010774115 0.039168157 0.32317507 0.3821751
        12 0.039168157 0.13351107 0.18959622 0.3821751
        12 0.015511071 0.039168157 0.18959622 0.24859622
        12 0.015511071 0.039168157 0.32317507 0.3821751
        12 0.039168157 0.14819714 0.18959622 0.3821751
        12 0.030197138 0.039168157 0.18959622 0.24859622
        12 0.030197138 0.039168157 0.32317507 0.3821751
        12 0.04446394 0.16246395 0.18959622 0.3821751
        12 0.058508933 0.17650893 0.18959622 0.3821751
        12 0.072552636 0.19055264 0.18959622 0.3821751
        12 0.08681697 0.19584078 0.18959622 0.3821751
        12 0.19584078 0.20481697 0.18959622 0.24859622
        12 0.19584078 0.20481697 0.32317507 0.3821751
        12 0.10149975 0.19584078 0.18959622 0.3821751
        12 0.19584078 0.21949975 0.18959622 0.24859622
        12 0.19584078 0.21949975 0.32317507 0.3821751
        12 0.117117114 0.19584078 0.18959622 0.3821751
        12 0.19584078 0.23511712 0.18959622 0.24859622
        12 0.19584078 0.23511712 0.32317507 0.3821751
        = cop.elbow.R 11
        P lames.hand.L
        16 0.030274482 0.15137242 -0.007236825 0.007236817
        17 0.030274482 0.15137242 -0.007236825 0.007236817
        18 -0.024170948 0.09382905 -0.066236824 0.06623682
        18 -0.009700731 0.10829927 -0.066236824 0.06623682
        18 0.010738429 0.12873843 -0.066236824 0.06623682
        18 0.031823434 0.14982344 -0.066236824 0.06623682
        18 0.05290846 0.17090847 -0.066236824 0.06623682
        18 0.07334761 0.19134761 -0.066236824 0.06623682
        18 0.08781785 0.20581785 -0.066236824 0.06623682
        = lames.hand.R 13
        P rigid.bracer.L
        10 0 0.30464122 0.32317507 0.62149054
        11 0 0.30464122 0.32317507 0.62149054
        12 -0.049703777 0.068296224 0.26417506 0.68049055
        12 -0.017919961 0.10008004 0.26417506 0.68049055
        12 0.013863592 0.1318636 0.26417506 0.68049055
        12 0.045646712 0.16364671 0.26417506 0.68049055
        12 0.07742945 0.19542944 0.26417506 0.68049055
        12 0.10921198 0.22721198 0.26417506 0.68049055
        12 0.14099468 0.2589947 0.26417506 0.68049055
        12 0.1727777 0.2907777 0.26417506 0.68049055
        12 0.20456114 0.32256114 0.26417506 0.68049055
        12 0.23634492 0.3543449 0.26417506 0.68049055
        = rigid.bracer.R 15
        P rigid.gauntlet.L
        16 0 0.3532023 -0.018580398 0.018580398
        17 0 0.3532023 -0.018580398 0.018580398
        18 -0.056687985 0.061312016 -0.0775804 0.0775804
        18 -0.03222626 0.08577374 -0.0775804 0.0775804
        18 -0.00816975 0.10983025 -0.0775804 0.0775804
        18 0.016951945 0.13495195 -0.0775804 0.0775804
        18 0.043810785 0.16181079 -0.0775804 0.0775804
        18 0.069128074 0.18712807 -0.0775804 0.0775804
        18 0.09322657 0.21122657 -0.0775804 0.0775804
        18 0.11760115 0.23560116 -0.0775804 0.0775804
        18 0.14229 0.26029 -0.0775804 0.0775804
        18 0.16634248 0.2843425 -0.0775804 0.0775804
        18 0.19093142 0.3089314 -0.0775804 0.0775804
        18 0.21750839 0.3355084 -0.0775804 0.0775804
        18 0.24353239 0.3615324 -0.0775804 0.0775804
        18 0.2677707 0.3857707 -0.0775804 0.0775804
        18 0.29193285 0.40993285 -0.0775804 0.0775804
        = rigid.gauntlet.R 17
        P cop.knee.L
        19 0.29354984 0.4892497 0.37694332 0.49002627
        20 0.29354984 0.4892497 0.37694332 0.49002627
        21 0.29354984 0.37361956 0.3179433 0.54902625
        21 0.25561956 0.29354984 0.3179433 0.37694332
        21 0.25561956 0.29354984 0.49002627 0.54902625
        21 0.29354984 0.39195833 0.3179433 0.54902625
        21 0.27395833 0.29354984 0.3179433 0.37694332
        21 0.27395833 0.29354984 0.49002627 0.54902625
        21 0.29354984 0.40923718 0.3179433 0.54902625
        21 0.29123718 0.29354984 0.3179433 0.37694332
        21 0.29123718 0.29354984 0.49002627 0.54902625
        21 0.30790728 0.42590728 0.3179433 0.54902625
        21 0.32426533 0.44226533 0.3179433 0.54902625
        21 -0.050865952 0.067134045 0.3179433 0.54902625
        21 -0.034507915 0.083492085 0.3179433 0.54902625
        21 -0.017837686 0.09784994 0.3179433 0.54902625
        21 0.09784994 0.10016231 0.3179433 0.37694332
        21 0.09784994 0.10016231 0.49002627 0.54902625
        21 -0.0005586638 0.09784994 0.3179433 0.54902625
        21 0.09784994 0.11744134 0.3179433 0.37694332
        21 0.09784994 0.11744134 0.49002627 0.54902625
        21 0.017780138 0.09784994 0.3179433 0.54902625
        21 0.09784994 0.13578014 0.3179433 0.37694332
        21 0.09784994 0.13578014 0.49002627 0.54902625
        = cop.knee.R 19
        P rigid.cuisse.L
        19 0.31529427 0.6088441 0 0.37694332
        20 0.31529427 0.6088441 0 0.37694332
        21 0.31529427 0.3754661 0.058511034 0.43594334
        21 0.2574661 0.31529427 0.11308299 0.43594334
        21 0.31529427 0.39079276 -0.059 0.43594334
        21 0.27279276 0.31529427 -0.059 0
        21 0.27279276 0.31529427 0.11308299 0.43594334
        21 0.31529427 0.40611938 -0.059 0.43594334
        21 0.28811938 0.31529427 -0.059 0
        21 0.28811938 0.31529427 0.11308299 0.43594334
        21 0.31529427 0.42144597 -0.059 0.43594334
        21 0.30344597 0.31529427 -0.059 0
        21 0.30344597 0.31529427 0.11308299 0.43594334
        21 0.31877258 0.43677258 -0.059 0.43594334
        21 -0.057300597 0.060699407 -0.059 0.43594334
        21 -0.041973986 0.076026015 -0.059 0.43594334
        21 -0.026647381 0.09135262 -0.059 0.43594334
        21 -0.01132077 0.10667923 -0.059 0.43594334
        21 0.004005847 0.12200585 -0.059 0.43594334
        21 0.019332485 0.13733248 -0.059 0.43594334
        21 0.03465912 0.15265912 -0.059 0.43594334
        21 0.04998576 0.16798577 -0.059 0.43594334
        21 0.06531242 0.18331243 -0.059 0.43594334
        21 0.080639094 0.1986391 -0.059 0.43594334
        21 0.09596576 0.21396576 -0.059 0.43594334
        21 0.11129244 0.21744432 -0.059 0.43594334
        21 0.21744432 0.22929244 -0.059 0
        21 0.21744432 0.22929244 0.11308299 0.43594334
        21 0.1266191 0.21744432 -0.059 0.43594334
        21 0.21744432 0.2446191 -0.059 0
        21 0.21744432 0.2446191 0.11308299 0.43594334
        21 0.14194578 0.21744432 -0.059 0.43594334
        21 0.21744432 0.25994578 -0.059 0
        21 0.21744432 0.25994578 0.11308299 0.43594334
        21 0.15727244 0.21744432 0.058511034 0.43594334
        21 0.21744432 0.27527243 0.11308299 0.43594334
        = rigid.cuisse.R 21
        P rigid.greave.L
        19 0 0.38052756 0.49002627 0.75388664
        20 0 0.38052756 0.49002627 0.75388664
        21 -0.055919822 0.062080182 0.43102625 0.81288666
        21 -0.037203275 0.080796726 0.43102625 0.81288666
        21 -0.018486606 0.0995134 0.43102625 0.81288666
        21 0.00023034577 0.11823035 0.43102625 0.81288666
        21 0.018947678 0.13694768 0.43102625 0.81288666
        21 0.03766548 0.15566549 0.43102625 0.81288666
        21 0.05638383 0.17438383 0.43102625 0.81288666
        21 0.075102665 0.19310267 0.43102625 0.81288666
        21 0.09382197 0.21182197 0.43102625 0.81288666
        21 0.11254167 0.23054168 0.43102625 0.81288666
        21 0.1312616 0.2492616 0.43102625 0.81288666
        21 0.1499816 0.26798162 0.43102625 0.81288666
        21 0.16870159 0.2867016 0.43102625 0.81288666
        21 0.18742134 0.30542135 0.43102625 0.81288666
        21 0.20614076 0.32414076 0.43102625 0.81288666
        21 0.22485973 0.34285972 0.43102625 0.81288666
        21 0.2435782 0.3615782 0.43102625 0.81288666
        21 0.26229614 0.38029614 0.43102625 0.81288666
        21 0.28101358 0.39901358 0.43102625 0.81288666
        21 0.29973063 0.41773063 0.43102625 0.81288666
        21 0.31844735 0.43644735 0.43102625 0.81288666
        = rigid.greave.R 23
        P cop.toe.L
        22 0.4807619 0.6730666 -0.00834555 0
        23 0.4807619 0.6730666 -0.00834555 0
        24 -0.05899999 0.05900001 -0.06734555 0.059
        = cop.toe.R 25
        P rigid.sabaton.L
        22 0.43268567 0.7211428 -0.0020032711 0.0020032711
        23 0.43268567 0.7211428 -0.0020032711 0.0020032711
        24 0.38955018 0.5075502 -0.06100327 0.06100327
        24 0.41397107 0.53197104 -0.06100327 0.06100327
        24 0.44636238 0.5643624 -0.06100327 0.06100327
        24 0.47092256 0.58892256 -0.06100327 0.06100327
        24 0.48409757 0.6020976 -0.06100327 0.06100327
        24 0.50418437 0.6221844 -0.06100327 0.06100327
        24 -0.059 0.059 -0.06100327 0.06100327
        24 -0.04527015 0.072729856 -0.06100327 0.06100327
        24 -0.02518334 0.09281666 -0.06100327 0.06100327
        24 -0.012008295 0.105991706 -0.06100327 0.06100327
        24 0.01255186 0.13055186 -0.06100327 0.06100327
        24 0.044943187 0.16294318 -0.06100327 0.06100327
        24 0.0693641 0.1873641 -0.06100327 0.06100327
        = rigid.sabaton.R 27
        P trim.strap.L
        25 -0.009912 0.009912 0.24520506 0.26502907
        25 -0.009912 0.009912 0.24520506 0.26502907
        = trim.strap.R 29
        """;
}
