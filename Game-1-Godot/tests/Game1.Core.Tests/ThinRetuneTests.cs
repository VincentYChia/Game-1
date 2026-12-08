using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// ROW W6t, THE GLOBAL THIN RETUNE (PLAN_DELTA rev 3 row LANE-A, "From W6t"; PROPOSAL rev 2 3.3): the soft and rigid
/// strata's own base thickness (gear-layers.json's <c>soft.delta</c> and <c>rigid.delta</c>, each written as a fraction
/// of the torso radius) land at 4-7% and 4-6% of that radius respectively, reached by visual-modifiers-armor.json's
/// <c>armor.thin</c> row ALONE: gear-layers.json and every outfit file stay byte-unchanged.
///
/// BEFORE this row, <c>armor.thin</c>'s shipped <c>mul</c> (1.0) was a dead letter for this purpose:
/// <see cref="GearLayersConfig.Load(string?)"/>, the one-argument overload every production caller uses
/// (PeopleConfigSet.Load, outside this lane's Files), always passed step 1.0 to
/// <see cref="GearLayersConfig.Load(string?, double)"/> and never read the row at all, so the strata resolved to their
/// raw literals: soft 0.16432r, rigid 0.140845r (16.4% and 14.1% of the torso radius -- the plan's "today 0.164r and
/// 0.141r"). <see cref="GearLayersConfig.ArmorThinStep"/> closes that gap by reading the row itself (its <c>why</c>:
/// "tune the whole catalog here, never per outfit"), so a future re-tune is one JSON edit, not a code change.
/// </summary>
public class ThinRetuneTests(ITestOutputHelper output)
{
    private static string Root => LookConfigTests.Root;

    /// <summary>The percentage band PROPOSAL rev 2 3.3 sets for each stratum's base, as a fraction of the torso radius.</summary>
    private static readonly (string Word, double Lo, double Hi)[] Bands = { ("soft", 0.04, 0.07), ("rigid", 0.04, 0.06) };

    [Fact]
    public void SoftAndRigidLandInTheirThinBandsThroughTheShippedArmorThinRowAlone()
    {
        // The RAW literal, read with step 1 (no armor.thin folded in): this is what the file itself still says, and
        // the "today" number the plan measured before this row (W6t's done-when: gear-layers.json never moves).
        var (raw, rw, _) = GearLayersConfig.Load(Root, 1.0);
        Assert.True(raw is not null, rw);
        Assert.True(rw is null, rw);

        // The PRODUCTION path: the one-argument overload every caller uses, now folding armor.thin's own mul.
        var (live, lw, _) = GearLayersConfig.Load(Root);
        Assert.True(live is not null, lw);
        Assert.True(lw is null, lw);

        Assert.True(live!.Bulk!.Step is > 0 and < 1, $"armor.thin's folded step should thin the catalog, not leave it at 1: {live.Bulk.Step}");
        output.WriteLine($"[w6t] armor.thin folds to step {live.Bulk.Step:0.####} through GearLayersConfig.ArmorThinStep (the shipped row's own mul; gear-layers.json itself is step-1 raw).");

        foreach (var (word, lo, hi) in Bands)
        {
            // Delta resolves to PLAN units (f x hostRadius x step), never a bare fraction, so dividing back by the
            // SAME read's own hostRadius recovers "f x step" -- the percentage of the torso radius -- whatever
            // Planoman's torso radius measures to (RelativeBulkTests.TheHostRadiiAreTheKitsOwn pins that number; this
            // test needs no copy of it).
            var before = raw!.Strata[word].Delta / raw.Bulk!.HostRadius["torso"];
            var after = live.Strata[word].Delta / live.Bulk!.HostRadius["torso"];
            output.WriteLine($"[w6t] {word}.delta: today (step 1, the raw literal) {before * 100:0.00}% of the torso radius -> now (armor.thin folded) {after * 100:0.00}% (band {lo * 100:0}-{hi * 100:0}%)");
            Assert.True(after >= lo && after <= hi, $"{word}.delta is {after * 100:0.00}% of the torso radius, outside the {lo * 100:0}-{hi * 100:0}% band (today {before * 100:0.00}%)");
        }
    }

    /// <summary>W6t's own constraint: the retune is reached ONLY by visual-modifiers-armor.json's one row. A future
    /// re-tune that instead hand-edits gear-layers.json's strata would pass the band above for the wrong reason, so
    /// this pins the file's own raw literals (W6's own values, unmoved) as a second, independent check.</summary>
    [Fact]
    public void GearLayersJsonKeepsItsOwnRawStrataLiteralsUnmoved()
    {
        var text = File.ReadAllText(Path.Combine(Root, "Definitions.JSON", GearLayersConfig.LayersFile));
        Assert.Contains("\"soft\":", text);
        Assert.Contains("\"delta\": \"0.16432r\"", text);
        Assert.Contains("\"rigid\":", text);
        Assert.Contains("\"delta\": \"0.140845r\"", text);
    }
}
