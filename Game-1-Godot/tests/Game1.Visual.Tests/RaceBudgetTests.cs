using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE BARE-RACE VERTEX COUNTS, MEASURED AND REPORTED (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, review 2: D129, 13.1's "Look
/// vertices, total" row, RV4R2-35; task LC1; made report-only by LC8 on the owner's rule of 2026-10-16).
///
/// Why a share at all. A look's LOD2 budget is 1,400 vertices (humanoid-kit.json budgets.lookVerts[2]) and its LOD1 budget
/// 4,000 (lookVerts[1]). Revision 4 lets the layered gear spend detail with its own LOD policy (D129), but that policy can
/// only thin the GEAR: a bare race body spends its own count before any gear, because D109 keeps every name-feature part at
/// every level. So 13.1 splits a race look's LOD2 budget in two: a BODY share of 1,000 (the bare race with every
/// name-feature part) and a GEAR share of 400. This file types the body share PER RACE, so every people has a number to be
/// read against, and measures every bare figure at every level.
///
/// Why it no longer FAILS on a count (LC8). The owner, 2026-10-16: "for now I want the absolute highest fidelity possible.
/// Atleast for visual, we can always downgrade later or partially downgrade different aspects later." A vertex budget that
/// fails a build pushes the next tuner to cut visual detail to turn it green, which is exactly what that rule forbids. So
/// the shares and the look budgets are REFERENCES the report reads against, never gates: every count is printed at LOD0,
/// LOD1 and LOD2, each figure over its reference is printed with its overage, and the LOD machinery (the level switches,
/// the per-part level masks, LC6b's baked outlines) stays in place, so a downgrade stays one data edit away when the owner
/// asks for one. An overage the owner has looked at and accepted is a NAMED EXCEPTION (<see cref="Exceptions"/>): the
/// report prints its reason beside it, so an accepted overage and a new one read differently in the same printout. What
/// still fails is bookkeeping only: a named exception that no longer names any measured figure (a renamed option, a
/// removed layer) is a stale record that must be re-read, never silently kept.
///
/// What is measured. For each of the four races, every build x every head x EVERY combination of every detail layer's
/// options (not only the play-distance layers T37 varies: a villager can draw any of them, D102), plus each look state
/// (the Nerrus visor), bare (no gear, PeopleWorld.WearRace with no outfit, the probe's one door for a race look), is
/// assembled at the level exactly as the game assembles it (LookAssembler through PeopleWorld.Assemble), and its vertex
/// count is read off the assembled arrays. The race's figure is its WORST combination, because the count must be read for
/// every villager the race can draw.
///
/// Mutations that turn this file red (each run once, seen red and restored byte-identical; scratchpad/w13/appendixA/LC1.md
/// and LC8.md): the comparison made strict the wrong way (<c>count >= share</c> passing) - ABareRaceAtTwentyOneHundredFails
/// goes red; the measure taking LOD0 instead of LOD2 - TheToyBareRaceIsMeasuredAtLod2 goes red (its typed count); the worst
/// taken as the default combination only - TheToyWorstIsItsHeaviestCombination goes red; (LC8) an exception matched by
/// race alone, at every level or by a label substring - AnOverageIsReportedAndOnlyItsNamedCombinationIsExcepted goes red;
/// the Versyn exception's option renamed - EveryBareRaceIsMeasuredAtEveryLod goes red on the stale record.
/// </summary>
public class RaceBudgetTests
{
    /// <summary>13.1's split of a race look's LOD2 budget (review 2, RV4R2-35): the body share every race starts at, and
    /// the gear share AR6c and AR7a read. Their sum is the look budget.</summary>
    public const int BodyShareDefault = 1000, GearShare = 400;

    /// <summary>
    /// The body share PER RACE, typed (RV4R2-35): the LOD2 number each race's bare figures are READ against (LC8: a
    /// reference, not a gate). Each is 13.1's 1,000. A race missing here fails <see cref="TheSharesSplitTheLookBudget"/>, so a
    /// new people cannot ship without a number its report is read against.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> BodyShare = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["versyn"] = BodyShareDefault, ["arval"] = BodyShareDefault, ["nerrus"] = BodyShareDefault, ["solteria"] = BodyShareDefault,
    };

    /// <summary>
    /// One overage the owner has looked at and accepted: the race, the level, the detail-layer options a figure must draw
    /// ALL of to be covered (matched as whole <c>layer=option</c> tokens of the figure's label, so "trailers=plumes" never
    /// covers a "trailers=plumes2"), and the owner's words with their date. It covers that combination on every build and
    /// head (the count is the same on each), at that one level only, never the race's other combinations.
    /// </summary>
    internal sealed record NamedException(string Race, int Lod, string[] Options, string Reason)
    {
        public bool Covers(string race, int lod, Count c)
            => string.Equals(race, Race, StringComparison.Ordinal) && lod == Lod
               && c.Label.StartsWith(race + " ", StringComparison.Ordinal)
               && Options.All(o => c.Label.Split(' ').Contains(o, StringComparer.Ordinal));
    }

    /// <summary>
    /// The named exceptions (LC8). One today: the Versyn with plumed trailers and the frilled crest at LOD1 measured 5,029
    /// vertices bare at JC1 and JC2 against the look's 4,000 (Appendix D JC1-4; the default Versyn 3,957), because its crest
    /// spines and trailers are its name features and D109 keeps every one at LOD1. Put to the owner at CP1
    /// ("versyn-mid-budget"), who chose "Accept the overage for the heaviest combination only (plumes + frilled crest),
    /// recorded as a named exception" and added the fidelity-first rule. Any OTHER figure over a reference is still
    /// printed as an unaccepted overage, so a new one is seen for what it is.
    /// </summary>
    internal static readonly NamedException[] Exceptions =
    {
        new("versyn", 1, new[] { "trailers=plumes", "crest=frilled" },
            "owner, CP1 'versyn-mid-budget', 2026-10-16: accept the overage for the heaviest combination only (plumes + frilled crest); fidelity first"),
    };

    /// <summary>The look states a race can wear besides its layers (T37's list: the Nerrus visor, D105).</summary>
    private static IReadOnlyList<string> StatesOf(string race)
        => RaceSilhouette.Rungs.TryGetValue(race, out var r) ? r.States : Array.Empty<string>();

    /// <summary>One measured bare figure: its label and its vertex count at the measured level.</summary>
    internal sealed record Count(string Label, int Verts);

    private readonly ITestOutputHelper _out;

    public RaceBudgetTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// Every bare figure of a race at a level: every build x head x the full product of its detail layers' options, plus
    /// one figure per look state (every layer at its default, the state's pieces added). Counted in parallel; the list
    /// is in a fixed order (builds, heads, then the product in the kit's layer and option order), so the printout and
    /// the worst figure's label are deterministic.
    /// </summary>
    internal static IReadOnlyList<Count> Measure(PeopleWorld w, string race, int lod = 2)
    {
        var kit = w.Kit;
        var block = kit.Races[race];
        var axes = block.Features.Select(kv => (kv.Key, kv.Value.Options.Keys.ToArray())).ToArray();
        IEnumerable<IReadOnlyList<(string Layer, string Option)>> Product(int i)
        {
            if (i == axes.Length) { yield return Array.Empty<(string, string)>(); yield break; }
            foreach (var o in axes[i].Item2)
                foreach (var rest in Product(i + 1))
                    yield return new[] { (axes[i].Key, o) }.Concat(rest).ToArray();
        }
        var looks = new List<(string Label, LookRecipe Look)>();
        foreach (var build in RaceTree.BuildsOf(kit, race).Keys)
            foreach (var head in RaceTree.HeadsOf(kit, race))
            {
                foreach (var choice in Product(0))
                    looks.Add(($"{race} {build} {head}" + string.Concat(choice.Select(c => $" {c.Layer}={c.Option}")),
                               w.WearRace(race, build, Array.Empty<Outfit>(), head, choice.ToDictionary(c => c.Layer, c => c.Option, StringComparer.Ordinal))));
                foreach (var state in StatesOf(race))
                {
                    var notices = new List<string>();
                    var extra = CoreLooks.RacePieces(KitCatalog.Expand(state), $"body share state {state}", w.Ctx, notices).ToArray();
                    Assert.True(notices.Count == 0, string.Join("; ", notices));
                    looks.Add(($"{race} {build} {head} state={state}", w.WearRace(race, build, Array.Empty<Outfit>(), head, null, extra)));
                }
            }
        var counts = new Count[looks.Count];
        Parallel.For(0, looks.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 },
                     i => counts[i] = new Count(looks[i].Label, w.Assemble(looks[i].Look, lod).Arrays.Positions.Length));
        return counts;
    }

    /// <summary>The worst (heaviest) figure of a measured list; ties keep the first in list order.</summary>
    internal static Count Worst(IReadOnlyList<Count> counts)
        => counts.Aggregate((a, b) => b.Verts > a.Verts ? b : a);

    /// <summary>The comparison of one figure with its reference: null when it is within it; the over line otherwise. The
    /// reference is inclusive: a body that spends exactly its share is within it. Since LC8 this is what the report
    /// prints, never what fails a build.</summary>
    internal static string? Verdict(string race, Count worst, int share)
        => worst.Verts <= share ? null
            : FormattableString.Invariant($"{race}: the bare race at LOD2 is {worst.Verts} vertices ({worst.Label}), over its body share {share} (spec 13.1, D129)");

    /// <summary>The number a level's bare figures are read against: the race's body share at LOD2 (13.1's split), and the
    /// whole look's budget at LOD0 and LOD1 (no split is typed there: a bare body over the whole look's budget is over
    /// before any gear).</summary>
    internal static int ReferenceOf(PeopleWorld w, string race, int lod)
        => lod == 2 ? (BodyShare.TryGetValue(race, out var s) ? s : 0) : w.Kit.Budgets.LookVerts[lod];

    /// <summary>One figure's reading against its reference: "within", or "OVER by n (p%)" followed by either the named
    /// exception's reason or "not accepted" (fidelity first: printed, never failed).</summary>
    internal static string Status(string race, int lod, Count c, int reference)
    {
        if (c.Verts <= reference) return "within";
        var over = FormattableString.Invariant($"OVER by {c.Verts - reference} ({100.0 * (c.Verts - reference) / reference:0}%)");
        var ex = Exceptions.FirstOrDefault(e => e.Covers(race, lod, c));
        return ex is null ? over + ", not accepted (reported: fidelity first, a measurement, never a gate)" : over + ", named exception: " + ex.Reason;
    }

    // ==================================================================================================================
    // The typed shares
    // ==================================================================================================================

    /// <summary>13.1's split adds up to the kit's own LOD2 look budget, every shipped race other than Planoman has a typed
    /// share, and every share is positive: the report needs a number to read every people against.</summary>
    [Fact]
    public void TheSharesSplitTheLookBudget()
    {
        var w = PeopleWorld.Shipped.Value;
        Assert.Equal(BodyShareDefault + GearShare, w.Kit.Budgets.LookVerts[2]);
        foreach (var race in w.Races.Where(r => r != KitCatalog.Planoman))
            Assert.True(BodyShare.ContainsKey(race), $"race '{race}' has no typed body share (spec 13.1): a people cannot ship without a reference");
        foreach (var (race, share) in BodyShare)
            Assert.True(share > 0, $"{race}: a body share must be positive, not {share}");
    }

    // ==================================================================================================================
    // Shipped kit: the report (every number, every level; fails only on a stale named exception)
    // ==================================================================================================================

    /// <summary>
    /// Each shipped race's bare figures at LOD0, LOD1 and LOD2, every one printed with its count and, where it is over its
    /// reference, its overage and whether a named exception accepts it; per race and level a summary line (worst, lightest,
    /// reference, how many over and how many of those accepted). Never fails on a count (the owner's fidelity-first rule).
    /// Fails only when a named exception names no measured figure of its race at its level: a stale record (a renamed
    /// option or a removed layer) must be re-read, not left to cover nothing or, after a rename, the wrong figure. A named
    /// exception whose figures are all within their reference again is printed as one that may be dropped.
    /// </summary>
    [Fact]
    public void EveryBareRaceIsMeasuredAtEveryLod()
    {
        var w = PeopleWorld.Shipped.Value;
        var used = new HashSet<NamedException>();
        var covered = new HashSet<NamedException>();
        foreach (var race in w.Races.Where(r => r != KitCatalog.Planoman))
            for (var lod = 0; lod < 3; lod++)
            {
                var counts = Measure(w, race, lod);
                Assert.True(counts.Count > 0 && counts.All(c => c.Verts > 0), $"{race} LOD{lod}: an empty measure");
                var worst = Worst(counts);
                var best = counts.Aggregate((a, b) => b.Verts < a.Verts ? b : a);
                var reference = ReferenceOf(w, race, lod);
                var over = counts.Where(c => c.Verts > reference).ToArray();
                var accepted = over.Count(c => Exceptions.Any(e => e.Covers(race, lod, c)));
                _out.WriteLine(FormattableString.Invariant(
                    $"{race,-9} LOD{lod} {counts.Count,3} bare figures: worst {worst.Verts} ({worst.Label}), lightest {best.Verts} ({best.Label}), reference {reference} ({(lod == 2 ? "body share" : "look budget")}), {over.Length} over ({accepted} accepted)"));
                foreach (var c in counts) _out.WriteLine(FormattableString.Invariant($"    {c.Verts,5}  {c.Label}  {Status(race, lod, c, reference)}"));
                foreach (var e in Exceptions.Where(e => e.Race == race && e.Lod == lod))
                {
                    if (counts.Any(c => e.Covers(race, lod, c))) used.Add(e);
                    if (over.Any(c => e.Covers(race, lod, c))) covered.Add(e);
                }
            }
        foreach (var e in Exceptions.Where(e => used.Contains(e) && !covered.Contains(e)))
            _out.WriteLine($"named exception {e.Race} LOD{e.Lod} {string.Join(" ", e.Options)}: every figure it names is within its reference now; it may be dropped");
        var stale = Exceptions.Where(e => !used.Contains(e)).ToArray();
        Assert.True(stale.Length == 0, "named exceptions that name no measured figure (re-read them):\n"
            + string.Join("\n", stale.Select(e => $"{e.Race} LOD{e.Lod} {string.Join(" ", e.Options)}")));
    }

    // ==================================================================================================================
    // The machinery, unskipped everywhere (S1a's toy-race kit and typed rows)
    // ==================================================================================================================

    /// <summary>RV4R2-35's fixture: a bare race at 2,100 vertices reads as over its 1,000 share, and the line names the
    /// count, the figure and the share; the same race at exactly its share, and one under it, is within.</summary>
    [Fact]
    public void ABareRaceAtTwentyOneHundredFails()
    {
        var line = Verdict("fixture", new Count("fixture standard head trailers=plumes", 2100), BodyShareDefault);
        Assert.NotNull(line);
        Assert.Contains("2100", line, StringComparison.Ordinal);
        Assert.Contains("fixture standard head trailers=plumes", line, StringComparison.Ordinal);
        Assert.Contains("1000", line, StringComparison.Ordinal);
        Assert.Null(Verdict("fixture", new Count("at its share", 1000), BodyShareDefault));
        Assert.Null(Verdict("fixture", new Count("under it", 999), BodyShareDefault));
        Assert.NotNull(Verdict("fixture", new Count("one over", 1001), BodyShareDefault));
    }

    /// <summary>
    /// The report's reading of one figure (LC8), on typed counts against the shipped exception: the accepted Versyn
    /// combination over LOD1's 4,000 reads as a named exception with the owner's words, on any build and head; the same
    /// Versyn with ANOTHER crest over the line is an overage not accepted; the accepted combination at LOD2 (another
    /// level) is not accepted; a label whose option only begins with an accepted token is not accepted; another race with
    /// the same options is not accepted; and a figure at or under its reference is within.
    /// </summary>
    [Fact]
    public void AnOverageIsReportedAndOnlyItsNamedCombinationIsExcepted()
    {
        const int lod1 = 4000;
        Assert.StartsWith("OVER by 1029 (26%), named exception: owner, CP1 'versyn-mid-budget'",
                          Status("versyn", 1, new Count("versyn standard blunt trailers=plumes crest=frilled", 5029), lod1), StringComparison.Ordinal);
        Assert.Contains("named exception", Status("versyn", 1, new Count("versyn broad long trailers=plumes crest=frilled", 4400), lod1), StringComparison.Ordinal);
        Assert.Contains("not accepted", Status("versyn", 1, new Count("versyn standard blunt trailers=plumes crest=spined", 4100), lod1), StringComparison.Ordinal);
        Assert.Contains("not accepted", Status("versyn", 2, new Count("versyn standard blunt trailers=plumes crest=frilled", 1100), BodyShareDefault), StringComparison.Ordinal);
        Assert.Contains("not accepted", Status("versyn", 1, new Count("versyn standard blunt trailers=plumes2 crest=frilled", 5029), lod1), StringComparison.Ordinal);
        Assert.Contains("not accepted", Status("solteria", 1, new Count("solteria standard dome trailers=plumes crest=frilled", 5029), lod1), StringComparison.Ordinal);
        Assert.Equal("within", Status("versyn", 1, new Count("versyn standard blunt trailers=flat crest=ridged", 4000), lod1));
    }

    /// <summary>
    /// The measure runs at LOD2 on real assembled looks: the toy race's worst bare figure is TYPED here, it is fewer
    /// vertices than the same figure at LOD0, and a share one vertex under it reads as over while a share equal to it holds.
    /// The typed values are NOT independent of the measure: they were measured once by this method on S1a's toy-race
    /// kit, and the label was corrected once after a red run to the measure's own deterministic tie order (the first
    /// typed label named a head the toy does not have; at LOD2 every broad spined-crest figure ties at 617 whatever its
    /// head, trailers or ears, and the first in list order is kept), as LC1's records say. What guards the measure itself
    /// is the LOD0-is-heavier assertion here and the mutation that measured LOD0 and turned this case red; the typed
    /// pair then pins the measure against silent drift, and changing it is a reviewed edit, never a write-back.
    /// </summary>
    [Fact]
    public void TheToyBareRaceIsMeasuredAtLod2()
    {
        var w = PeopleWorld.Toy.Value;
        var counts = Measure(w, "toy");
        foreach (var c in counts) _out.WriteLine(FormattableString.Invariant($"    {c.Verts,5}  {c.Label}"));
        var worst = Worst(counts);
        Assert.Equal(ToyWorstLabel, worst.Label);
        Assert.Equal(ToyWorstLod2, worst.Verts);
        Assert.True(Worst(Measure(w, "toy", lod: 0)).Verts > worst.Verts, "the LOD0 figure must be heavier than the LOD2 one");
        Assert.NotNull(Verdict("toy", worst, ToyWorstLod2 - 1));
        Assert.Null(Verdict("toy", worst, ToyWorstLod2));
    }

    /// <summary>
    /// The worst is the heaviest COMBINATION, not the default look: on the toy, a derived kit whose non-default crest
    /// option (ridged) carries four extra lod2 spines is heavier only in the figures that draw that option, and the
    /// measured worst follows it there.
    /// </summary>
    [Fact]
    public void TheToyWorstIsItsHeaviestCombination()
    {
        var w = PeopleWorld.ToyFixture("toy, a ridged crest with four extra spines", j =>
        {
            var parts = PeopleWorld.PieceJson(j, "toy.crest.ridged")["parts"]!.AsArray();
            for (var i = 0; i < 4; i++)
                parts.Add(JsonNode.Parse(FormattableString.Invariant(
                    $$"""{ "kind": "loft", "ctrl": [[{{0.03 - 0.02 * i}}, 1.15, 0], [{{0.02 - 0.02 * i}}, 1.21, 0]], "prof": [[0, 0.012, 0.012], [1, 0.0015, 0.0015]], "caps": ["round", "point"], "rides": "head.0", "lod2": true }""")));
        });
        var counts = Measure(w, "toy");
        var worst = Worst(counts);
        Assert.Contains("crest=ridged", worst.Label, StringComparison.Ordinal);
        var plain = Worst(Measure(PeopleWorld.Toy.Value, "toy"));
        Assert.True(worst.Verts > plain.Verts, FormattableString.Invariant($"four extra lod2 spines must add LOD2 vertices: {worst.Verts} against {plain.Verts}"));
    }

    /// <summary>The toy's worst bare figure at LOD2, measured once by <see cref="Measure"/> on S1a's toy-race kit and typed
    /// (its label corrected once to the measure's tie order; LC1's records): its label and its count.</summary>
    private const string ToyWorstLabel = "toy broad blunt crest=spined trailers=plates ears=swept";
    private const int ToyWorstLod2 = 617;
}
