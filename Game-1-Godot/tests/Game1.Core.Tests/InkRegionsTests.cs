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
    /// record) loses four surfaces, and the check is red.
    /// </summary>
    [Fact]
    public void FieldPatternsAreFirstAndNeverDropped()
    {
        Assert.Equal(64, InkRegions.MaxRecords);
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

        var (table, degraded, over) = InkRegions.Build(wanted, InkRegions.MaxRecords, out var map);
        Assert.False(over);
        Assert.InRange(table.Count, 21, InkRegions.MaxRecords);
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

    /// <summary>
    /// N16 item 3 and N17: the detail shader text names its sizes by token, and ComposeShader writes them from the one
    /// source of each - the region array MaxRecords x 3 vec4 (192), the region tests MaxRecords (64), the over-cap index
    /// MissByte (254), the sign stamp's array two vec4 per loaded shape word and its clamp the last row - so a table and the
    /// shader that reads it can never disagree. A stamp needs at least the MISS row.
    /// </summary>
    [Fact]
    public void TheShaderSizesAreWrittenFromTheTables()
    {
        const string code = "uniform vec4 ink_regions[PD_INK_VEC4S]; if (r < PD_INK_RECORDS) {} if (r == PD_INK_MISS) {} uniform vec4 shape_profile[PD_SHAPE_VEC4S]; clamp(s, 0, PD_SHAPE_LAST);";
        Assert.Equal("uniform vec4 ink_regions[192]; if (r < 64) {} if (r == 254) {} uniform vec4 shape_profile[54]; clamp(s, 0, 26);",
                     InkRegions.ComposeShader(code, 27));
        Assert.Equal("uniform vec4 ink_regions[192]; if (r < 64) {} if (r == 254) {} uniform vec4 shape_profile[52]; clamp(s, 0, 25);",
                     InkRegions.ComposeShader(code, 26));
        Assert.Throws<ArgumentOutOfRangeException>(() => InkRegions.ComposeShader(code, 0));
        Assert.Equal(254, InkRegions.MissByte);
        Assert.True(InkRegions.MissByte >= InkRegions.MaxRecords && InkRegions.MissByte != InkRegions.NoRegionByte);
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
}
