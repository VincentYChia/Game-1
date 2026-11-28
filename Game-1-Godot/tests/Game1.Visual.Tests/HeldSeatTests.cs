using System.Collections.Concurrent;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T63 (spec 3.9.6, D133, D184; WE2a): nothing on a held item floats. <see cref="HeldBuilder.Seats"/> reads what was
/// BUILT - the parsed shapes the mesher meshes, never the data's intent - so the composer's interface depths, the
/// overlap graph and the bound modules' relief seats are each measured on the geometry:
/// <list type="bullet">
/// <item><see cref="NoPartFloats"/>: every form x trait set x T1-T4 x styles 0 and 3 (grip span two, a player's), and
///   grip span one and a villager's on the longsword: every kind's seat point at least 0.0005 inside both it and its
///   host, every seat as deep as its row's interface within 0.0005, one overlap graph rooted at the grip, every module on
///   the item's surface (gap at most 0.002, T45's shared rule). Red on: revision 3's step-1 seam (fact 148: the grip ends
///   0.001 short of the guard; <see cref="NoPartFloatsIsRedOnTheGripGap"/>) and a guard moved 0.003 off its seat
///   (<see cref="NoPartFloatsIsRedOnAMovedGuard"/>).</item>
/// <item><see cref="TheSheathSeatsOnTheItem"/> (T63's item-and-sheath half, D184; the strap half is I0's): the scabbard's
///   throat is seated in the guard that publishes <c>face.root</c>, so the item and its sheath are one graph rooted at the
///   grip, at every tier and form. Red on: the sheath moved 0.006 off its throat
///   (<see cref="TheSheathIsRedOffItsThroat"/>).</item>
/// </list>
/// </summary>
public sealed class HeldSeatTests(ITestOutputHelper output)
{
    private static HeldSeatReport Seats(HeldSpec spec, string piece = "")
        => HeldBuilder.Seats(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, piece, HeldBuildKit.Palette, HeldBuildKit.Muted);

    [Fact]
    public void NoPartFloats()
    {
        var keys = HeldBuildKit.Forms.SelectMany(f => HeldBuildKit.TraitSets.SelectMany(tr =>
                new[] { 0, 3 }.SelectMany(st => Enumerable.Range(1, 4).Select(t => HeldBuildKit.Key(f, t, tr, st)))))
            .Concat(Enumerable.Range(1, 4).SelectMany(t => new[]
            {
                HeldBuildKit.Key("longsword", t, span: HeldGrammar.GripSpanOne),
                HeldBuildKit.Key("longsword", t, muted: true),
                HeldBuildKit.Key("shortsword", t, "bleed,lifesteal", 6, span: HeldGrammar.GripSpanOne),
            }))
            .ToArray();
        var problems = new ConcurrentBag<string>();
        var seats = 0;
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            var r = Seats(HeldBuildKit.Compose(k));
            Interlocked.Add(ref seats, r.Seats.Count);
            // Every kind with geometry is seated: the grip is the root, and nothing else may be (a kind with no host
            // would be "placed at the origin", a composer notice, and unreached here).
            if (r.Seats.Count < 3) problems.Add($"{k}: only {r.Seats.Count} seats read");
            foreach (var p in r.Problems) problems.Add($"{k}: {p}");
        });
        output.WriteLine($"[held] T63: {keys.Length} compositions, {seats} seats read, {problems.Count} problem line(s)");
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)));
    }

    [Fact]
    public void NoPartFloatsIsRedOnTheGripGap()
    {
        // Fact 148: revision 3's step-1 sword_1h, the grip ending at x 0.055 and the guard beginning at 0.056. Here the
        // guard and everything mounted after it move 0.005 up the axis (the 0.004 interface plus the 0.001 gap).
        var spec = HeldBuildKit.Compose(HeldBuildKit.Key("longsword", 1));
        var guard = spec.Parts.ToList().FindIndex(p => p.Slot == "guard");
        var gap = HeldBuildKit.Shift(spec, p => spec.Parts.ToList().IndexOf(p) >= guard && p.Slot != "pommel", 0.005);
        var r = Seats(gap);
        foreach (var s in r.Seats) output.WriteLine("  " + s.Line);
        Assert.Contains(r.Seats, s => s.Kind.Contains("guard.", StringComparison.Ordinal) && s.Floats);
        Assert.Contains(r.Unreached, u => u.Contains("blank.", StringComparison.Ordinal));
        Assert.Empty(Seats(spec).Problems);
    }

    [Fact]
    public void NoPartFloatsIsRedOnAMovedGuard()
    {
        // The guard alone moved 0.003 up the axis, off the grip's 0.004 interface: a 0.001 run is left, whose midpoint
        // sits exactly at the floor, so the interface clause (the row's own depth) is what sees it.
        foreach (var tier in new[] { 1, 4 })
        {
            var spec = HeldBuildKit.Compose(HeldBuildKit.Key("longsword", tier));
            var r = Seats(HeldBuildKit.Shift(spec, p => p.Slot == "guard", 0.003));
            foreach (var s in r.Seats) output.WriteLine($"  T{tier} " + s.Line);
            Assert.Contains(r.Seats, s => s.Kind.Contains("guard.", StringComparison.Ordinal) && s.Short);
            Assert.NotEmpty(r.Problems);
        }
    }

    [Fact]
    public void TheSheathSeatsOnTheItem()
    {
        var keys = HeldBuildKit.Forms.SelectMany(f => Enumerable.Range(1, 4).Select(t => HeldBuildKit.Key(f, t))).ToArray();
        var problems = new ConcurrentBag<string>();
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            var spec = HeldBuildKit.Compose(k);
            if (!spec.Pieces.Any(p => p.Name == HeldGrammar.PieceSheath)) { problems.Add($"{k}: composes no sheath (D184: a holstered sword carries one)"); return; }
            var r = Seats(spec, HeldGrammar.PieceSheath);
            var throat = r.Seats.FirstOrDefault(s => s.Kind.StartsWith(HeldGrammar.PieceSheath + " ", StringComparison.Ordinal));
            if (throat is null) problems.Add($"{k}: no seat read for the sheath");
            else if (!throat.Host.StartsWith("item ", StringComparison.Ordinal)) problems.Add($"{k}: the sheath is seated on {throat.Host}, not on the item");
            foreach (var p in r.Problems) problems.Add($"{k}: {p}");
        });
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal)));
    }

    [Fact]
    public void TheSheathIsRedOffItsThroat()
    {
        // The scabbard moved 0.006 up the blade, its throat out of the guard: the piece no longer joins the item's graph.
        var spec = HeldBuildKit.Compose(HeldBuildKit.Key("longsword", 2));
        var sheath = spec.Pieces.First(p => p.Name == HeldGrammar.PieceSheath);
        var moved = spec with { Pieces = spec.Pieces.Select(p => p.Name == HeldGrammar.PieceSheath ? HeldBuildKit.Shift(sheath, 0.006) : p).ToArray() };
        var r = Seats(moved, HeldGrammar.PieceSheath);
        foreach (var s in r.Seats) output.WriteLine("  " + s.Line);
        Assert.Contains(r.Seats, s => s.Kind.StartsWith(HeldGrammar.PieceSheath + " ", StringComparison.Ordinal) && s.Floats);
        Assert.Contains(r.Unreached, u => u.StartsWith(HeldGrammar.PieceSheath + " ", StringComparison.Ordinal));
    }
}
