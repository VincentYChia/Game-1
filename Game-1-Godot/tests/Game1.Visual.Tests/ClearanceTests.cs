using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T22, CLEARANCE (PEOPLE_AND_GEAR_BUILD_SPEC 3.1.8 "clearance", D31, D72, D83, 11.2 T22; task W2d).
///
/// Shells on different chains may meet; RIGID parts (layers 4 and 5) may not cut into what is under them, nor into each
/// other. For every rigid piece of a look, in every hard pose of humanoid-kit.json's clearance block (rest; walk8, Walk
/// at 1.5 tiles/s at gait phases 0 to 0.875; run8, Run at 6 tiles/s at the same eight), this measures how deep its
/// vertices go inside
///   * every shell under it: a shell piece (layers 0-3) whose own base part is one of the parts the rigid piece is seated
///     on or anchored to, and the base body's region of that part (the innermost surface, layer 0);
///   * every rigid piece of a DIFFERENT equipment slot (both ways: each one's vertices inside the other); faction and
///     prop pieces count as one slot of their own.
/// Depths are plan units (tiles over the build's fit), from the signed distance to the posed LOD0 meshes of the
/// pieces, CPU-skinned (EnvelopeTests.cs's probe). The limit is clearance.maxPenetration, read from the kit.
///
/// Scope (3.1.8): every family, step and variant worn alone (standard build, round head); the clearance block's
/// randomOutfits seeded outfits (every armor slot a family, step and variant drawn by hash from randomSeed), whose worst
/// `worstShown` are printed; every role preset's variants 0-3 at their steps with and without the veteran bonus, emblems
/// and worn props on, and the Battle Master by name. The soft poses (raise, thrust, draw, hilt) need the attack and grip
/// inputs W3c builds (GripMath, the held orientation); they are not posed here (records, departure).
///
/// Shipped-kit cases carry KitTuningSkip (W2c). Fixtures, unskipped, red as designed: a pad authored inside the sleeve
/// under it (standoff -0.05) at rest; revision 0's back robe panel (one panel from y 0.52 to 0.12 on the thigh, no
/// split at the knee, D83) in run8 - while the same panel is clear at rest, so the gait poses are what sees it. Green
/// twin: the pad at standoff 0.030, clear in every hard pose.
///
/// Mutations that turn this file red (scratchpad/w13/appendixA/W2d.md): measure in the bind pose only (the rev-0 panel
/// goes green in run8); drop the base body from what lies under a rigid piece (the rev-0 panel over a bare leg goes
/// green); flip the signed distance's sign (every fixture inverts).
/// </summary>
public class ClearanceTests
{
    private readonly ITestOutputHelper _out;

    public ClearanceTests(ITestOutputHelper output) => _out = output;

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    internal sealed record Pen(string Pose, string Rigid, string Other, double Depth)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Pose,-11} {Rigid,-24} into {Other,-24} {Depth:0.0000} plan");
    }

    /// <summary>The slot two rigid pieces are compared across: the equipment slot, villager pieces (faction, props,
    /// which have none) one slot of their own.</summary>
    private static string SlotOf(LookPiece p) => p.EquipSlot.Length > 0 ? p.EquipSlot : "villager";

    /// <summary>How deep the points go inside a surface (plan units; 0 when none is inside).</summary>
    private static double Depth(Vector3[] pts, TriBvh into, float unit)
    {
        var worst = 0f;
        foreach (var q in pts)
        {
            if (!into.NearBox(q, 0f)) continue;
            var d = into.Signed(q).Signed;
            if (-d > worst) worst = -d;
        }
        return worst / unit;
    }

    /// <summary>Every (rigid, under) and cross-slot (rigid, rigid) depth of one figure in one pose, deepest first.</summary>
    internal static List<Pen> Penetrations(Figure f, PosedSkin pose)
    {
        var pl = new PosedLook(f, pose);
        var unit = f.Unit;
        var list = new List<Pen>();
        var rigid = Enumerable.Range(0, pl.Count).Where(i => PieceParts.IsRigid(pl.Piece(i)) && pl.Points(i).Length > 0).ToArray();
        foreach (var i in rigid)
        {
            var pts = pl.Points(i);
            foreach (var (name, bvh) in pl.Under(i))
            {
                var d = Depth(pts, bvh, unit);
                if (d > 0) list.Add(new Pen(pose.Name, pl.Piece(i).PieceId, name, d));
            }
        }
        for (var a = 0; a < rigid.Length; a++)
            for (var b = a + 1; b < rigid.Length; b++)
            {
                int i = rigid[a], j = rigid[b];
                if (SlotOf(pl.Piece(i)) == SlotOf(pl.Piece(j))) continue;
                if (!pl.PieceBvh(i).BoxesOverlap(pl.PieceBvh(j), 0f)) continue;
                var dij = Depth(pl.Points(i), pl.PieceBvh(j), unit);
                var dji = Depth(pl.Points(j), pl.PieceBvh(i), unit);
                if (dij > 0) list.Add(new Pen(pose.Name, pl.Piece(i).PieceId, pl.Piece(j).PieceId, dij));
                if (dji > 0) list.Add(new Pen(pose.Name, pl.Piece(j).PieceId, pl.Piece(i).PieceId, dji));
            }
        return list.OrderByDescending(p => p.Depth).ToList();
    }

    /// <summary>A look's penetrations over every hard pose, deepest first.</summary>
    internal static List<Pen> OverHardPoses(Figure f) => f.HardPoses().SelectMany(p => Penetrations(f, p)).OrderByDescending(p => p.Depth).ToList();

    /// <summary>Checks a set of looks; prints each look's deepest penetration; returns the failures and the worst looks.</summary>
    private (List<string> Fails, List<(string Name, Pen? Worst)> Worst) Check(PeopleWorld w, IReadOnlyList<(string Name, LookRecipe Look)> looks)
    {
        var max = w.Kit.Clearance.MaxPenetration;
        var results = new List<Pen>[looks.Count];
        Parallel.For(0, looks.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k => results[k] = OverHardPoses(w.Assemble(looks[k].Look, 0)));
        var fails = new List<string>();
        var worst = new List<(string, Pen?)>();
        for (var k = 0; k < looks.Count; k++)
        {
            var top = results[k].FirstOrDefault();
            worst.Add((looks[k].Name, top));
            _out.WriteLine($"{looks[k].Name,-44} {(top is null ? "clear" : top.ToString())}");
            foreach (var p in results[k].Where(p => p.Depth > max).GroupBy(p => (p.Rigid, p.Other)).Select(g => g.First()))
                fails.Add($"{looks[k].Name}: {p}  <- over {max}");
        }
        return (fails, worst);
    }

    // ==================================================================================================================
    // Shipped kit (KitTuningSkip)
    // ==================================================================================================================

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void EveryFamilyAloneClears()
    {
        var w = Shipped;
        var looks = w.EveryFamilyAlone().Select(o => ($"{o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.Wear("standard", new[] { o }))).ToArray();
        var (fails, _) = Check(w, looks);
        Assert.True(fails.Count == 0, $"{fails.Count} rigid parts cut into what is under them:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void RandomOutfitsClear()
    {
        var w = Shipped;
        var looks = w.RandomOutfits().Select((o, i) => ($"outfit {i}: " + string.Join(" ", o.Select(x => $"{x.Family[..2]}{x.Step}")), w.Wear("standard", o))).ToArray();
        var (fails, worst) = Check(w, looks);
        _out.WriteLine($"the worst {w.Kit.Clearance.WorstShown}:");
        foreach (var (name, pen) in worst.Where(x => x.Worst is not null).OrderByDescending(x => x.Worst!.Depth).Take(w.Kit.Clearance.WorstShown))
            _out.WriteLine($"  {name}: {pen}");
        Assert.True(fails.Count == 0, $"{fails.Count} penetrations over the limit in the random outfits:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void RolePresetsAndTheBattleMasterClear()
    {
        var w = Shipped;
        var looks = w.RoleLooks();
        Assert.Contains(looks, l => l.Name == "battle master");
        var (fails, _) = Check(w, looks);
        Assert.True(fails.Count == 0, $"{fails.Count} penetrations over the limit on the role presets:\n" + string.Join("\n", fails));
    }

    // ==================================================================================================================
    // Fixtures (unskipped)
    // ==================================================================================================================

    /// <summary>A pad authored inside the sleeve under it (standoff -0.05) cuts into the sleeve at rest; the same pad at
    /// standoff 0.030 is clear of everything under it in every hard pose.</summary>
    [Fact]
    public void APadInsideItsSleeveIsCaught()
    {
        PeopleWorld PadAt(string standoff) => PeopleWorld.Fixture($"pad standoff {standoff}", j =>
            PeopleWorld.PieceJson(j, "pad.light.X")["parts"]![0]!["place"]!["standoff"] = JsonNode.Parse(standoff));
        var light = Shipped.Kit.Families["chestplate"]["light"];
        var v1 = light.VariantsAt(1).ToList().FindIndex(v => v.Add.Contains("pad.light.R"));
        Assert.True(v1 >= 0, "the light chest has no variant with the right pad");
        var items = new[] { new Outfit("chestplate", "light", 1, v1) };
        var max = Shipped.Kit.Clearance.MaxPenetration;

        var buried = PadAt("-0.05");
        var f = buried.Assemble(buried.Wear("standard", items), 0);
        var rest = Penetrations(f, f.Rest()).Where(p => p.Rigid == "pad.light.R").ToArray();
        foreach (var p in rest) _out.WriteLine("buried: " + p);
        Assert.Contains(rest, p => p.Other == "tunic.sleeve.R" && p.Depth > max);

        var clear = PadAt("0.030");
        var g = clear.Assemble(clear.Wear("standard", items), 0);
        var all = OverHardPoses(g).Where(p => p.Rigid == "pad.light.R").ToArray();
        foreach (var p in all.Take(5)) _out.WriteLine("clear: " + p);
        Assert.DoesNotContain(all, p => p.Depth > max);
    }

    /// <summary>Revision 0's back robe panel (one panel from y 0.52 down to 0.12, riding the thigh, with no panel split
    /// at the knee, D83): clear at rest, it is cut by the shin in run8.</summary>
    [Fact]
    public void RevisionZerosLongBackPanelFailsTheRun()
    {
        var w = PeopleWorld.Fixture("revision 0 back panel", j =>
        {
            PeopleWorld.PieceJson(j, "robe.panel.B.X")["parts"]![0]!["length"] = 0.40;
            var step1 = PeopleWorld.FamilyJson(j, "chestplate", "robes")["steps"]!["1"]!.AsArray();
            step1.Remove(step1.Single(n => (string?)n == "robe.panel.BS.X"));
        });
        var f = w.Assemble(w.Wear("standard", new[] { new Outfit("chestplate", "robes", 1) }), 0);
        var max = w.Kit.Clearance.MaxPenetration;
        static bool Back(Pen p) => p.Rigid.StartsWith("robe.panel.B.", StringComparison.Ordinal);
        var rest = Penetrations(f, f.Rest()).Where(Back).ToArray();
        var run = w.Gait("standard", "round", f.Look.ArmSplayDeg, run: true).SelectMany(p => Penetrations(f, p)).Where(Back).OrderByDescending(p => p.Depth).ToArray();
        foreach (var p in rest) _out.WriteLine("rest: " + p);
        foreach (var p in run.Take(6)) _out.WriteLine("run8: " + p);
        Assert.DoesNotContain(rest, p => p.Depth > max);
        Assert.Contains(run, p => p.Depth > max);
    }
}
