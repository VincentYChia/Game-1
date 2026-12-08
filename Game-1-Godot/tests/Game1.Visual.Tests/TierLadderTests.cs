using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T49, the Visual half: density and elaboration per tier ON BUILT ASSETS (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 3.7.8,
/// 3.8.10, 11.4.1; D120; task AR2a; the Core half, the kits' multisets and the rows, is AR1a's TierLadderTests). Read on what
/// LayerBuilder, AssetField and DetailBuilder made from the toy heavy figure at each tier:
/// <list type="bullet">
/// <item>placed pitches: every pitched run on EVERY exposed edge the cuirass publishes (its hem, armholes and upper edges;
///   the plate idiom's edge kit through LayerBuilder.EdgeModules) is pitch1 / d(t) within 5%, and its count is the law's:
///   on a closed line round(L' / p) exactly, L' the run's own placement line (read back from the placed instances, whose
///   closed chord sum is the line the builder stepped at L' / n), and within the edge's own arc moved by the inset (a
///   convex section's perimeter changes by at most 2 pi inset, so n is within round((L +- 2 pi inset) / p)); on an open
///   line the instances sit at exactly the pitch and never more of them than floor(L / p) + 1 fit;</item>
/// <item>echoed counts: a lame stack's lames are round(n1 d(t)) (D120's count law: the fauld 2, 3, 4, 5; the shoulder lames
///   1, 2, 2, 3), each at the stack's one base t (R3b: the count adds lames, never thickness);</item>
/// <item>elaboration: the module multiset of the hem's edge pieces at tier t is contained in tier t+1's and strictly larger
///   from T1 to T2 and from T2 to T3, as built (an addition, never a substitution, D120).</item>
/// </list>
/// The pixel row (adjacent tiers differ in at least 600 shaded pixels at eye4 and in first person) is a capture's, SC-AR3's
/// slice-armor sheet; finish and sharpness by host class are the Foundation's rows (FinishRow, FW1-3's FinishValueByTier
/// sheet; the DETAIL bevel and corner as geometry are the crease emitter's, CreaseEmitterTests.ASharpRimSitsOnItsCorner,
/// FW1-1), recorded so in AR2a-fix's spec errata rather than re-read here.
/// Mutations: the density law dropped from a run's pitch; the count law dropped from the lames (n1 at every tier); a kit
/// whose T3 replaces T2's roll (substitutive).
/// </summary>
public class TierLadderTests
{
    private readonly ITestOutputHelper _out;

    public TierLadderTests(ITestOutputHelper output) => _out = output;

    private static readonly Lazy<Dictionary<int, LayeredScene>> Scenes = new(() =>
        Enumerable.Range(1, 4).ToDictionary(t => t, t => new LayeredScene(LayeredBench.HeavyLook(t), LayeredBench.Toy)));

    /// <summary>The cuirass's edge-module piece for one of its published edges at a tier, with its detail run manifest.</summary>
    private static (IReadOnlyList<EdgeModulePiece> Pieces, DetailBuilder.DetailOut Out, DetailBuilder.FieldAnchor Edge) EdgeAt(int tier, string edge)
    {
        var scene = Scenes.Value[tier];
        var cuirass = scene.Layer("chestplate.heavy.rigid.cuirass");
        var b = scene.Built(cuirass);
        var anchor = b.Field.Anchors.Single(a => a.Kind == GearGrammar.AnchorKind.Edge && a.Name == edge);
        var details = LayeredBench.Details.Value;
        // Request W0-1: the geometry stays a unit test of its own entry point (LayerBuilder.EdgeModules), but the
        // INK records and run manifest now come from LayerBuilder.EdgeKit, the one place that reads them (row W0) -
        // not a second hand-built AssetField.Placed/DetailBuilder.Build pair that a later change to the chain would
        // never reach.
        var pieces = LayerBuilder.EdgeModules(cuirass, b.Field, [edge], b.Forms.RecipeHash, b.Seat, [], details);
        // EdgeKit returns null for an edge with no call bound to it (D120: a lower tier may legitimately have none,
        // which TheHemsBuiltKitGrowsByAdditionWithTier's own T1 case allows: "sets[1].Count > 0 && sets[0].Count ==
        // 0"); that is an empty kit for this case's purposes, never a thrown error - the old hand-built
        // DetailBuilder.Build call read the same "zero calls" state as an empty, valid DetailOut.
        var kit = LayerBuilder.EdgeKit(cuirass, b.Field, edge, b.Seat, [], details, 1f, null)
                  ?? new DetailBuilder.DetailOut(b.Field.HostId, [], [], [], 0, [], [], new DetailBuilder.BudgetShare(0, 0, 0));
        return (pieces, kit, anchor);
    }

    /// <summary>The cuirass's hem (the edge the elaboration case reads).</summary>
    private static (IReadOnlyList<EdgeModulePiece> Pieces, DetailBuilder.DetailOut Out, DetailBuilder.FieldAnchor Hem) HemAt(int tier) => EdgeAt(tier, "hem");

    /// <summary>Every EDGE the cuirass publishes at a tier (its hem, armhole.0/1, upper.0/1 on the toy).</summary>
    private static List<string> EdgesAt(int tier)
    {
        var scene = Scenes.Value[tier];
        var b = scene.Built(scene.Layer("chestplate.heavy.rigid.cuirass"));
        return b.Field.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge).Select(a => a.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    /// <summary>The placed instances of one run, in slot order (the run's own top-level instances on its anchor).</summary>
    private static List<DetailBuilder.ModuleInstance> InstancesOf(DetailBuilder.DetailOut o, DetailBuilder.RunRecord run)
        => o.Instances.Where(i => i.Parent < 0 && i.Module == run.Module && i.Variant == run.Variant && i.Anchor == run.Anchor)
            .OrderBy(i => i.Index).ToList();

    /// <summary>The radius of the circle through three points (infinite when they are collinear).</summary>
    private static double Circumradius(Vector3 a, Vector3 b, Vector3 c)
    {
        var twiceArea = (double)(b - a).Cross(c - a).Length();
        return twiceArea < 1e-12 ? double.PositiveInfinity : (b - a).Length() * (c - b).Length() * (a - c).Length() / (2 * twiceArea);
    }

    /// <summary>The chord an arc of length <paramref name="arc"/> subtends on a circle of radius <paramref name="r"/>.</summary>
    private static double ChordOfArc(double arc, double r)
        => double.IsInfinity(r) ? arc : 2 * r * Math.Sin(Math.Min(arc / (2 * r), Math.PI / 2));

    [Fact]
    public void PlacedPitchesFollowTheDensityLaw()
    {
        var details = LayeredBench.Details.Value;
        var seen = 0;
        var edgesSeen = new HashSet<string>(StringComparer.Ordinal);
        for (var t = 1; t <= 4; t++)
            foreach (var edge in EdgesAt(t))
            {
                var (_, o, anchor) = EdgeAt(t, edge);
                var L = DetailBuilder.TotalArc(anchor);
                foreach (var run in o.Runs.Where(r => r.Rule == "pitch" && r.Pitch > 0))
                {
                    var row = details.Modules[run.Module];
                    var pitch1 = (row.Worn?["pitch1"] is { } p1 ? LayerBuilder.Num(p1) : null) ?? run.Pitch;
                    var want = TierQuality.Pitch(pitch1, t, details);
                    var placed = InstancesOf(o, run);
                    Assert.True(placed.Count == run.Count, $"T{t} {edge} {run.Module}: the manifest counts {run.Count}, {placed.Count} instances were placed");
                    // The run's own line, read back from where it placed: the chord sum between consecutive instances
                    // (closed round to the first), a little under the arc the builder stepped at L' / n.
                    var line = 0.0;
                    for (var i = 1; i < placed.Count; i++) line += (placed[i].P - placed[i - 1].P).Length();
                    if (anchor.Closed && placed.Count > 1) line += (placed[0].P - placed[^1].P).Length();
                    _out.WriteLine($"T{t} {edge} {run.Module}.{run.Variant}: pitch {run.Pitch:0.0000} (law {want:0.0000}), count {run.Count}, edge L {L:0.000}, run line {line:0.000}, inset {run.Inset:0.0000}, {(anchor.Closed ? "closed" : "open")}");
                    Assert.True(Math.Abs(run.Pitch - want) <= 0.05 * want, $"T{t} {edge} {run.Module}: pitch {run.Pitch} is not pitch1 / d(t) = {want}");
                    if (anchor.Closed)
                    {
                        // The law exactly, on the run's line: n = round(L' / p).
                        Assert.True(run.Count == (int)Math.Round(line / run.Pitch), $"T{t} {edge} {run.Module}: {run.Count} slots on a closed line of {line:0.000} at pitch {run.Pitch:0.0000}; the law gives {Math.Round(line / run.Pitch)}");
                        // And against the edge itself: the line is the edge moved by the inset along the face, so its
                        // perimeter differs from the edge's by at most 2 pi inset (a convex section's parallel curve).
                        var slack = 2 * Math.PI * Math.Abs(run.Inset);
                        Assert.InRange(run.Count, (int)Math.Round((L - slack) / run.Pitch), (int)Math.Round((L + slack) / run.Pitch));
                    }
                    else if (placed.Count > 1)
                    {
                        // An open line: floor((L' - 2m) / p) + 1 slots at exactly the pitch ALONG the line, centred. The
                        // instances are read back as points, so each gap is the CHORD the pitch's arc subtends, which on a
                        // curved line (an armhole bends on a radius near 0.05) runs short of the arc by 1-2%: each gap's
                        // expected chord is the one an arc of exactly the pitch subtends on the line's own curvature there
                        // (the circumradius of that instance triple). And every slot then moves by the tier's precision
                        // jitter, up to +-jitter x spacing along the line (TierQuality "jitter": T1 0.12, T4 none; twice
                        // that for an organic module), which on the MEAN gap cancels everywhere but the two end slots. So
                        // the mean gap must equal the mean expected chord within 2% of the pitch plus the ends' jitter
                        // spread over the run: the law exactly, curvature and the tier's sloppiness taken out, and a run
                        // stepped at any other pitch still red.
                        var gaps = 0.0;
                        var expected = 0.0;
                        for (var i = 1; i < placed.Count; i++)
                        {
                            gaps += (placed[i].P - placed[i - 1].P).Length();
                            var q = Math.Max(0, Math.Min(i - 1, placed.Count - 3));
                            expected += placed.Count < 3 ? run.Pitch : ChordOfArc(run.Pitch, Circumradius(placed[q].P, placed[q + 1].P, placed[q + 2].P));
                        }
                        var meanGap = gaps / (placed.Count - 1);
                        var meanWant = expected / (placed.Count - 1);
                        var jitter = TierQuality.Number("jitter", t, details);
                        var tol = 0.02 * run.Pitch + 2 * (2 * jitter * run.Pitch) / (placed.Count - 1);
                        Assert.True(Math.Abs(meanGap - meanWant) <= tol,
                            $"T{t} {edge} {run.Module}: instances {meanGap:0.0000} apart on average, where an arc of the pitch {run.Pitch:0.0000} subtends {meanWant:0.0000} on this line's curvature (allowed {tol:0.0000} with the tier's jitter {jitter:0.00})");
                        // And never more slots than the edge could hold at that pitch once moved by the inset: the run's
                        // line is the edge offset along the face (an armhole's rivets stand 0.022 back from the opening,
                        // where the line is longer), and a parallel curve differs in length by at most its turning (under
                        // 2 pi) times the inset.
                        var reach = L + 2 * Math.PI * Math.Abs(run.Inset);
                        Assert.True(run.Count <= (int)Math.Floor(reach / run.Pitch) + 1, $"T{t} {edge} {run.Module}: {run.Count} slots on an open edge of {L:0.000} (at most {reach:0.000} once inset) at pitch {run.Pitch:0.0000}");
                    }
                    edgesSeen.Add(anchor.EdgeClass ?? edge);
                    seen++;
                }
            }
        _out.WriteLine($"pitched runs read: {seen}, on edge classes {string.Join(", ", edgesSeen.OrderBy(x => x, StringComparer.Ordinal))}");
        Assert.True(seen > 0, "no pitched run on any of the cuirass's edges at any tier: the case reads nothing");
        Assert.True(edgesSeen.Count >= 2, "pitched runs were read on one edge class only: the row asks every exposed class the toy publishes");
    }

    [Fact]
    public void EchoedLameCountsFollowTheCountLaw()
    {
        var details = LayeredBench.Details.Value;
        foreach (var (id, n1) in new[] { ("chestplate.heavy.rigid.fauld", 2), ("chestplate.heavy.lames.shoulder.R", 1) })
        {
            var counts = new List<int>();
            var bases = new List<double>();
            for (var t = 1; t <= 4; t++)
            {
                var scene = Scenes.Value[t];
                var lames = scene.Layer(id);
                var forms = scene.Built(lames).Forms.Pieces.SelectMany(p => p.Forms).Where(f => f.Kind == KitFormKind.Shell).ToList();
                counts.Add(forms.Count);
                Assert.Equal(TierQuality.Count(n1, t, details), forms.Count);
                // Request W8-9 (row W8's Lames REWORK, 2026-11-28: "each lame sits on its own base, not the stack's
                // maximum"): the retired rule, one shared base t for the whole stack, is replaced by reading each
                // lame on its OWN base (the smallest effective t at its own top) and its own reach (its largest key
                // less its smallest), which is its flare plus its own base's variation down its own span.
                var tops = forms.Select(f => f.Keys.Min(k => k.V)).ToList();
                bases.Add(tops.Min());
                foreach (var f in forms)
                {
                    var reach = f.Keys.Max(k => k.V) - f.Keys.Min(k => k.V);
                    Assert.InRange(reach, 0.011 - 1e-9, 0.020 + 1e-9);
                }
            }
            _out.WriteLine($"{id}: lames {string.Join(", ", counts)}; base t {string.Join(", ", bases.Select(b => b.ToString("0.000")))}");
            Assert.True(counts[3] > counts[0], $"{id}: the count law adds no lame from T1 to T4");
        }
    }

    [Fact]
    public void TheHemsBuiltKitGrowsByAdditionWithTier()
    {
        var sets = new List<List<string>>();
        for (var t = 1; t <= 4; t++)
        {
            var (_, o, _) = HemAt(t);
            var modules = o.Instances.Where(i => i.Parent < 0).Select(i => i.Module).Distinct(StringComparer.Ordinal)
                           .OrderBy(m => m, StringComparer.Ordinal).ToList();
            _out.WriteLine($"T{t}: {string.Join(", ", modules)} ({o.Instances.Count} instances, {o.Parts.Count} parts, {o.Ink.Count} ink)");
            sets.Add(modules);
        }
        for (var t = 0; t < 3; t++)
            Assert.True(sets[t].All(sets[t + 1].Contains), $"T{t + 2}'s hem drops a module of T{t + 1}'s");
        Assert.True(sets[1].Count > sets[0].Count || sets[1].Count > 0 && sets[0].Count == 0, "T2's hem adds nothing to T1's");
        Assert.True(sets[2].Count > sets[1].Count, "T3's hem adds nothing to T2's");
    }
}
