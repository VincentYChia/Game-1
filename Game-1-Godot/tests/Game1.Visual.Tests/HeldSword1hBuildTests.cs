using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// H6 (review4/PLAN.md row H6, "sword_1h rows in the method's style"; review5/PLAN_DELTA.md sections 2-3), the builder's
/// half of the sword_1h rows (the composer's half is <c>Game1.Core.Tests.HeldSword1hRowsTests</c>). Each case prints the
/// numbers it judges against a threshold fixed before anything was measured (checkpoints/people/S2.H6/PROGRESS.md):
/// <list type="bullet">
/// <item><see cref="EverySword1hRowBuildsAtEveryLevelWithNoNotice"/> (G7): V and LOD0-LOD2 of every form at T1-T4, the
///   second T4 signature candidate, and every guard kind at each of its terminal rungs, 0 builder notices, the vertex
///   counts printed beside the held gates (reported, never cut);</item>
/// <item><see cref="NothingOnASword1hFloats"/> (G8): T63's reading over every form, T1-T4, styles 0 and 3, both grip
///   spans and the second candidate, the scabbard piece included, and <see cref="NothingOnASword1hFloatsIsRedOnALiftOffAMixedGuard"/>
///   (G8b), the same reading red on a blank lifted 0.01 off each mixed guard;</item>
/// <item><see cref="TierIsFinishNotBulkOnTheLongsword"/> (G9): the broadside area at T4 against T1, at most 1.03 times
///   the tier's length row, at near and at eye8, for both T4 candidates;</item>
/// <item><see cref="TheCrisscrossWrapRowDrawsBothWindings"/> (G10): the shipped crisscross row winds both ways.</item>
/// </list>
/// </summary>
public sealed class HeldSword1hBuildTests(ITestOutputHelper output)
{
    /// <summary>The held gates the counts are printed beside (V, LOD0, LOD1, LOD2; HeldBuilder's HeldGate for a sword).</summary>
    public static readonly int[] Gates = [8000, 3000, 900, 260];

    /// <summary>The guard kinds whose terminal rungs G7 builds one by one.</summary>
    public static readonly string[] Guards = ["quillons", "quillons.recurved", "lunate", "swept"];

    /// <summary>The shipped catalog with sword_1h's signature candidates rotated so the second wins at T4 (the lab's rule).</summary>
    private static readonly Lazy<WeaponModelsCatalog> Candidate2 = new(() => HeldFixtureKit.Catalog(bladed: b =>
    {
        var sig = b["classes"]!["sword_1h"]!["signature"]!.AsArray();
        var first = sig[0]!.DeepClone();
        sig.RemoveAt(0);
        sig.Add(first);
    }));

    /// <summary>
    /// The catalog in which every guard kind draws terminal rung <paramref name="rung"/> with no stack: the kind's ladder
    /// with that rung moved first (the composer reads rung 0 when no stack is passed), and the second candidate first
    /// when <paramref name="candidate2"/>. The geometry is exactly the rung's, as the stack would draw it.
    /// </summary>
    private static WeaponModelsCatalog AtRung(int rung, bool candidate2) => HeldFixtureKit.Catalog(bladed: b =>
    {
        foreach (var g in Guards)
        {
            var ladder = b["kinds"]!["guard." + g]!["terminals"]!["ladder"]!.AsArray();
            var pick = ladder[rung]!.DeepClone();
            ladder.RemoveAt(rung);
            ladder.Insert(0, pick);
        }
        if (candidate2)
        {
            var sig = b["classes"]!["sword_1h"]!["signature"]!.AsArray();
            var first = sig[0]!.DeepClone();
            sig.RemoveAt(0);
            sig.Add(first);
        }
    });

    private static HeldKey Key(string form, int tier, int style = 0, string span = HeldGrammar.GripSpanOne)
        => new("sword_1h", form, span, tier, "", "crescent", "steel", style, false);

    private static HeldMeshes Build(HeldSpec spec, WeaponModelsCatalog cat)
        => HeldBuilder.Build(spec, cat, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);

    // ---- G7 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void EverySword1hRowBuildsAtEveryLevelWithNoNotice()
    {
        var jobs = new List<(string Label, HeldKey Key, WeaponModelsCatalog Cat)>();
        foreach (var form in HeldBuildKit.Forms)
            for (var t = 1; t <= 4; t++) jobs.Add(("rung0", Key(form, t), HeldBuildKit.Weapons));
        jobs.Add(("rung0 candidate2", Key("longsword", 4), Candidate2.Value));
        foreach (var rung in new[] { 1, 2 })
        {
            var (c1, c2) = (AtRung(rung, false), AtRung(rung, true));
            for (var t = 2; t <= 4; t++) jobs.Add(($"rung{rung}", Key("longsword", t), c1));
            jobs.Add(($"rung{rung} candidate2", Key("longsword", 4), c2));
        }
        var problems = new ConcurrentBag<string>();
        var lines = new ConcurrentBag<string>();
        Parallel.ForEach(jobs, HeldBuildKit.Sweep, j =>
        {
            var spec = HeldFixtureKit.Compose(j.Key, j.Cat);
            var m = Build(spec, j.Cat);
            var v = HeldBuilder.BuildV(spec, j.Cat, HeldBuildKit.Details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
            var pieces = spec.Pieces.Select(p => HeldBuilder.BuildPiece(spec, p.Name, 0, j.Cat, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted)).ToArray();
            var counts = new[] { v.Core.Positions.Length, m.Lod0.Core.Positions.Length, m.Lod1.Core.Positions.Length, m.Lod2.Core.Positions.Length };
            var over = string.Join("", counts.Select((c, i) => c > Gates[i] ? $" (over the {new[] { "V", "LOD0", "LOD1", "LOD2" }[i]} gate {Gates[i]}: reported)" : ""));
            var guard = spec.Parts.FirstOrDefault(p => p.Slot == "guard")?.Kind ?? "-";
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"[h6] G7 {j.Label} {j.Key.Form} T{j.Key.Tier} guard.{guard}: V {counts[0]} LOD0 {counts[1]} LOD1 {counts[2]} LOD2 {counts[3]} vertices{over}; notices compose {spec.Notices.Count}, LOD {m.Notices.Count}, V {rep.Notices.Count}, pieces {pieces.Sum(p => p.Notices.Count)}"));
            foreach (var n in spec.Notices.Concat(m.Notices).Concat(rep.Notices).Concat(pieces.SelectMany(p => p.Notices)))
                problems.Add($"{j.Label} {j.Key.Form} T{j.Key.Tier}: {n}");
            if (counts.Any(c => c == 0)) problems.Add($"{j.Label} {j.Key.Form} T{j.Key.Tier}: an empty level");
        });
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        foreach (var p in problems.Distinct().OrderBy(x => x, StringComparer.Ordinal).Take(40)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.Distinct().OrderBy(x => x, StringComparer.Ordinal).Take(40)));
    }

    // ---- G8 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void NothingOnASword1hFloats()
    {
        var jobs = HeldBuildKit.Forms.SelectMany(f => HeldGrammar.GripSpans.SelectMany(sp => new[] { 0, 3 }.SelectMany(st =>
                       Enumerable.Range(1, 4).Select(t => (Key: Key(f, t, st, sp), Cat: HeldBuildKit.Weapons)))))
                   .Concat(HeldBuildKit.Forms.SelectMany(f => HeldGrammar.GripSpans.Select(sp => (Key: Key(f, 4, 0, sp), Cat: Candidate2.Value))))
                   .ToArray();
        var problems = new ConcurrentBag<string>();
        var seats = 0;
        var pieces = 0;
        Parallel.ForEach(jobs, HeldBuildKit.Sweep, j =>
        {
            var spec = HeldFixtureKit.Compose(j.Key, j.Cat);
            var r = HeldBuilder.Seats(spec, j.Cat, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
            Interlocked.Add(ref seats, r.Seats.Count);
            if (r.Seats.Count < 2) problems.Add($"{j.Key}: only {r.Seats.Count} seats read");
            foreach (var p in r.Problems) problems.Add($"{j.Key}: {p}");
            foreach (var p in spec.Pieces)
            {
                Interlocked.Increment(ref pieces);
                var pr = HeldBuilder.Seats(spec, j.Cat, HeldBuildKit.Details, HeldBuildKit.Cfg, p.Name, HeldBuildKit.Palette, HeldBuildKit.Muted);
                foreach (var x in pr.Problems) problems.Add($"{j.Key} piece {p.Name}: {x}");
            }
        });
        output.WriteLine($"[h6] G8 T63: {jobs.Length} compositions, {seats} seats read, {pieces} piece(s), {problems.Count} problem line(s)");
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)));
    }

    /// <summary>
    /// G8b (review2 N-S2-16 (2)): T63 reads a seat along the way the SEATED kind leaves its host (HeldBuilder's
    /// SeatAxis), so a mixed guard (a crisp block crossed by one through-loft) no longer turns its seats into floats.
    /// The other half of that change is that a real gap is still seen: the blade (the blank and everything mounted on
    /// it) lifted 0.01 up the axis off each T2-T4 guard, and off the second candidate's swept hilt, reads a seat on the
    /// guard that floats, and the unlifted control reads none.
    /// </summary>
    [Fact]
    public void NothingOnASword1hFloatsIsRedOnALiftOffAMixedGuard()
    {
        var jobs = Enumerable.Range(2, 3).Select(t => (Key: Key("longsword", t), Cat: HeldBuildKit.Weapons))
                             .Append((Key: Key("longsword", 4), Cat: Candidate2.Value)).ToArray();
        foreach (var j in jobs)
        {
            var spec = HeldFixtureKit.Compose(j.Key, j.Cat);
            var guard = spec.Parts.First(p => p.Slot == "guard").Kind;
            HeldSeatReport Read(HeldSpec s) => HeldBuilder.Seats(s, j.Cat, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
            var lifted = Read(HeldBuildKit.Shift(spec, p => p.Slot is not ("grip" or "guard" or "pommel"), 0.01));
            var onGuard = lifted.Seats.Where(r => r.Host.Contains("guard.", StringComparison.Ordinal)).ToArray();
            foreach (var r in onGuard) output.WriteLine($"[h6] G8b T{j.Key.Tier} guard.{guard} lifted 0.01: {r.Line}");
            Assert.Empty(Read(spec).Problems);
            Assert.Contains(onGuard, r => r.Floats);
            Assert.NotEmpty(lifted.Problems);
        }
    }

    // ---- G9 -------------------------------------------------------------------------------------------------------

    /// <summary>G9's scales, fixed before measuring: near at 400 px per tile, eye8 at 120 (H9a's G6 rule).</summary>
    public static readonly (string Name, double Ppt)[] Scales = [("near", 400), ("eye8", 120)];

    /// <summary>
    /// G9's cap: T4's area at most this times T1's, FLAT (checkpoint B's B4, owner-approved 2026-11-28: "the flat
    /// 1.03, read at near and eye8, for every class", over the "1.03 x the tier length row" reading P1-2-2 also
    /// offered). Request H6r-5: this was the one of the three area-cap copies (here, H9a's and H9b's G6) MOD-H's own
    /// Files hold; H9a's and H9b's own Visual test files are not (request MOD-H-5 asks for a supplement so all three
    /// read one rule). Tier is quality, not bulk: a T4 must give back what its length takes (a slimmer section, a
    /// thinner guard), as the longsword's own guard already does (CP-B measured 0.969 near, 0.991 eye8 under this
    /// same flat reading).
    /// </summary>
    public const double AreaCap = 1.03;

    [Fact]
    public void TierIsFinishNotBulkOnTheLongsword()
    {
        var breaches = new List<string>();
        var m1 = Build(HeldFixtureKit.Compose(Key("longsword", 1), HeldBuildKit.Weapons), HeldBuildKit.Weapons);
        foreach (var (label, cat) in new[] { ("candidate 1 (lunate)", HeldBuildKit.Weapons), ("candidate 2 (swept, waisted)", Candidate2.Value) })
        {
            var m4 = Build(HeldFixtureKit.Compose(Key("longsword", 4), cat), cat);
            foreach (var (name, ppt) in Scales)
            {
                var a1 = HeldMask.Measure(HeldMask.Open2x2(HeldMask.Raster(m1.Lod0.Core, ppt)), ppt);
                var a4 = HeldMask.Measure(HeldMask.Open2x2(HeldMask.Raster(m4.Lod0.Core, ppt)), ppt);
                var raw = a4.Area / a1.Area;
                var cap = AreaCap;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[h6] G9 longsword {label} {name}: area T1 {a1.Area:0.00000} T4 {a4.Area:0.00000}, T4/T1 {raw:0.000} (flat cap {cap:0.000}){(raw <= cap ? "" : " BREACH")}; along {a1.Along:0.000}->{a4.Along:0.000} perp {a1.Perp:0.000}->{a4.Perp:0.000}"));
                if (!(a1.Area > 0) || raw > cap + 1e-9) breaches.Add($"{label} {name}: {raw:0.000}");
            }
        }
        // Reported, never gated: T2 and T3 at near, so a breach can be traced to the rung that adds it.
        foreach (var t in new[] { 2, 3 })
        {
            var mt = Build(HeldFixtureKit.Compose(Key("longsword", t), HeldBuildKit.Weapons), HeldBuildKit.Weapons);
            var a1 = HeldMask.Measure(HeldMask.Open2x2(HeldMask.Raster(m1.Lod0.Core, Scales[0].Ppt)), Scales[0].Ppt);
            var at = HeldMask.Measure(HeldMask.Open2x2(HeldMask.Raster(mt.Lod0.Core, Scales[0].Ppt)), Scales[0].Ppt);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[h6] G9 longsword near T{t}/T1 {at.Area / a1.Area:0.000} (reported)"));
        }
        Assert.True(breaches.Count == 0, string.Join("\n", breaches));
    }

    // ---- G10 ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// G10 (requests WE/data-4 and H4-7): the SHIPPED crisscross row (gear-details.weapons.json, now <c>windings: 2</c>)
    /// winds both ways, as the old inference drew it. The vehicle is steel_longsword's T2 wrap row rewritten to the
    /// shipped crisscross row's own keys (no shipped kind names crisscross); the reader is the emitter's own
    /// (<c>DetailBuilder.WrapWindingsOf</c>). Red: the row without its windings key draws one winding.
    /// </summary>
    [Fact]
    public void TheCrisscrossWrapRowDrawsBothWindings()
    {
        var row = HeldBuildKit.Details.Modules["w.wrap"].Variants["crisscross"];
        var json = (JsonObject)row.DeepClone();
        Assert.Equal(2, DetailBuilder.WrapWindingsOf(json, 2, out var problem));
        Assert.Null(problem);
        (int W, int X) Strips(JsonObject variant)
        {
            var details = HeldFixtureKit.DetailsWithWeapons(w => w["modules"]!["w.wrap"]!["variants"]!["spiral"] = variant.DeepClone());
            var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(2), HeldBuildKit.Weapons, details);
            HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
            var ids = HeldFixtureKit.PartIds(rep.Side!).Where(id => id.Contains(".w.wrap.", StringComparison.Ordinal)).Distinct().ToArray();
            return (ids.Count(id => id.EndsWith(".w", StringComparison.Ordinal)), ids.Count(id => id.EndsWith(".x", StringComparison.Ordinal)));
        }
        var shipped = Strips(json);
        var bare = (JsonObject)json.DeepClone();
        bare.Remove("windings");
        var without = Strips(bare);
        output.WriteLine($"[h6] G10 crisscross row {json.ToJsonString()}: {shipped.W} wound, {shipped.X} crossed; without its windings key: {without.W} wound, {without.X} crossed");
        Assert.True(shipped.W > 0 && shipped.X == shipped.W, $"the crisscross row winds both ways (wound {shipped.W}, crossed {shipped.X})");
        Assert.True(without.W > 0 && without.X == 0, "the mutation's red: a pitch alone draws one winding");
    }
}
