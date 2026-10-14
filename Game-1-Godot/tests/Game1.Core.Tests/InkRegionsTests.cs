using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// THE INK REGION TABLE (D176; people spec 5.12.4; F2d) and T101's table half (InkRegionsFit): a look's records fit the
/// 16-record table; a look that needs more steps its ornament down, field to band to border, printing every step, and
/// never drops a record; every wanted record has a home in the table, so every vertex's index names a record.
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
}
