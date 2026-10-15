using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE BARE-RACE LOD2 BODY SHARE (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, review 2: D129, 13.1's "Look vertices, total" row,
/// RV4R2-35; task LC1).
///
/// Why a share at all. A look's LOD2 budget is 1,400 vertices (humanoid-kit.json budgets.lookVerts[2]). Revision 4 lets the
/// layered gear spend detail with its own LOD policy (D129), but that policy can only thin the GEAR: the bare race bodies
/// are already over LOD2 before any gear (fact 176 gives the bare Versyn as 1,997-2,153, which is its DEFAULT look; the
/// heaviest combination, plumes with the frilled crest, measured 3,225 at LC1), because D109 keeps every name-feature
/// part at LOD2 and a feature loft costs its ring floor there whatever its size. So 13.1 splits a race look's LOD2 budget
/// in two: a BODY share of 1,000 (the bare race with every name-feature part) and a GEAR share of 400 (AR6c and AR7a gate
/// the gear share as at most 400 over the people's bare count). This file types the body share PER RACE and measures it.
///
/// What is measured. For each of the four races, every build x every head x EVERY combination of every detail layer's
/// options (not only the play-distance layers T37 varies: a villager can draw any of them, D102), plus each look state
/// (the Nerrus visor), bare (no gear, PeopleWorld.WearRace with no outfit, the probe's one door for a race look), is
/// assembled at LOD2 exactly as the game assembles it (LookAssembler through PeopleWorld.Assemble), and its vertex count
/// is read off the assembled arrays. The race's figure is its WORST combination, because the budget must hold for every
/// villager the race can draw. A race is over when that worst count exceeds its typed share.
///
/// Who gates it. The shipped case carries the People=Gate trait: the share is JC1's gate (spec 14.1.6), run after JC1
/// has refreshed c1 from frozen JF, so the race numbers meet F2's mesher (the level switches, RingMax and the per-part
/// level masks) before the count is judged. Where the measured worst stays over 1,000, JC1 re-sets that race's share to a
/// typed number no higher than the measured count rounded up to the next 100 and records the reason in Appendix A.3,
/// never by dropping a name feature (D129, review 2); the re-set is an edit of <see cref="BodyShare"/> alone. At LC1 the
/// measured worst was over the whole 1,400 look budget for the Versyn (3,225), so a re-set that large is not a
/// bookkeeping step: it is put to the owner before JC1 with the alternatives (a LOD2 proxy for multi-spike features,
/// per-part level masks that keep the outline), recorded in LC1's records. This file checks only the comparison. The
/// fixture cases run unskipped in every sandbox, so the measure and the comparison are proven before the data is judged.
///
/// Mutations that turn this file red (each run once, seen red and restored byte-identical; scratchpad/w13/appendixA/LC1.md):
/// the comparison made strict the wrong way (<c>count >= share</c> passing) - ABareRaceAtTwentyOneHundredFails goes red;
/// the measure taking LOD0 instead of LOD2 - TheToyBareRaceIsMeasuredAtLod2 goes red (its typed count); the worst taken as
/// the default combination only - TheToyWorstIsItsHeaviestCombination goes red.
/// </summary>
public class RaceBudgetTests
{
    /// <summary>13.1's split of a race look's LOD2 budget (review 2, RV4R2-35): the body share every race starts at, and
    /// the gear share AR6c and AR7a gate. Their sum is the look budget.</summary>
    public const int BodyShareDefault = 1000, GearShare = 400;

    /// <summary>
    /// The body share PER RACE, typed (RV4R2-35). Each starts at 13.1's 1,000. JC1 may re-set one race's entry, and only
    /// that way: to a typed number no higher than its measured worst rounded up to the next 100, with the reason in
    /// Appendix A.3 (D129). A race missing here is a failure of its own, so a new people cannot ship unbudgeted.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> BodyShare = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["versyn"] = BodyShareDefault, ["arval"] = BodyShareDefault, ["nerrus"] = BodyShareDefault, ["solteria"] = BodyShareDefault,
    };

    /// <summary>The look states a race can wear besides its layers (T37's list: the Nerrus visor, D105).</summary>
    private static IReadOnlyList<string> StatesOf(string race)
        => RaceSilhouette.Rungs.TryGetValue(race, out var r) ? r.States : Array.Empty<string>();

    /// <summary>One measured bare figure: its label and its LOD2 vertex count.</summary>
    internal sealed record Count(string Label, int Verts);

    private readonly ITestOutputHelper _out;

    public RaceBudgetTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// Every bare figure of a race at LOD2: every build x head x the full product of its detail layers' options, plus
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

    /// <summary>The gate on one race: its worst bare LOD2 count against its share. Null when it holds; the failing line
    /// otherwise. The share is inclusive: a body that spends exactly its share fits.</summary>
    internal static string? Verdict(string race, Count worst, int share)
        => worst.Verts <= share ? null
            : FormattableString.Invariant($"{race}: the bare race at LOD2 is {worst.Verts} vertices ({worst.Label}), over its body share {share} (spec 13.1, D129)");

    // ==================================================================================================================
    // The typed shares
    // ==================================================================================================================

    /// <summary>13.1's split adds up to the kit's own LOD2 look budget, every shipped race other than Planoman has a typed
    /// share, and every share is positive. The share's upper bound is not checked here on purpose: JC1's re-set is bounded
    /// by its own MEASURED count rounded up to the next 100 (review 2), which only the gated case below can see, and it may
    /// exceed 1,000 (the bare Versyn is about 3,200 at LOD2 on frozen F1's mesher, LC1's records).</summary>
    [Fact]
    public void TheSharesSplitTheLookBudget()
    {
        var w = PeopleWorld.Shipped.Value;
        Assert.Equal(BodyShareDefault + GearShare, w.Kit.Budgets.LookVerts[2]);
        foreach (var race in w.Races.Where(r => r != KitCatalog.Planoman))
            Assert.True(BodyShare.ContainsKey(race), $"race '{race}' has no typed body share (spec 13.1): a people cannot ship unbudgeted");
        foreach (var (race, share) in BodyShare)
            Assert.True(share > 0, $"{race}: a body share must be positive, not {share}");
    }

    // ==================================================================================================================
    // Shipped kit (JC1's gate: People=Gate; spec 14.1.6)
    // ==================================================================================================================

    /// <summary>Each shipped race's worst bare figure at LOD2 within its body share. Every race and every combination is
    /// printed, so a re-set reads its measured count here.</summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void EveryBareRaceFitsItsBodyShareAtLod2()
    {
        var w = PeopleWorld.Shipped.Value;
        var fails = new List<string>();
        foreach (var race in w.Races.Where(r => r != KitCatalog.Planoman))
        {
            var counts = Measure(w, race);
            var worst = Worst(counts);
            var best = counts.Aggregate((a, b) => b.Verts < a.Verts ? b : a);
            var share = BodyShare.TryGetValue(race, out var s) ? s : 0;
            _out.WriteLine(FormattableString.Invariant(
                $"{race,-9} {counts.Count,3} bare figures at LOD2: worst {worst.Verts} ({worst.Label}), lightest {best.Verts} ({best.Label}), share {share}, rounded-up re-set bound {(worst.Verts + 99) / 100 * 100}"));
            foreach (var c in counts) _out.WriteLine(FormattableString.Invariant($"    {c.Verts,5}  {c.Label}"));
            if (Verdict(race, worst, share) is { } line) fails.Add(line);
        }
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    // ==================================================================================================================
    // The machinery, unskipped everywhere (S1a's toy-race kit and typed rows)
    // ==================================================================================================================

    /// <summary>RV4R2-35's fixture: a bare race at 2,100 vertices fails its 1,000 share, and the line names the count,
    /// the figure and the share; the same race at exactly its share, and one under it, holds.</summary>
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
    /// The measure runs at LOD2 on real assembled looks: the toy race's worst bare figure is TYPED here, it is fewer
    /// vertices than the same figure at LOD0, and a share one vertex under it fails while a share equal to it holds.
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
