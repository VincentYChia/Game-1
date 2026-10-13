using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T22, CLEARANCE (PEOPLE_AND_GEAR_BUILD_SPEC 3.1.8 "clearance", D31, D72, D83, 11.2 T22; task W2d; revision 3's race
/// loops and the emerging-part rule, task S8a: spec 3.1.8's last paragraph, D94, D96, D102, T40).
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
/// REVISION 3, THE RACES (spec 3.1.8, T40). The same runs per race: every family the race's fit admits (after its map;
/// EveryFamilyAlone(race)) worn alone on its standard build and first head, and every role preset worn by that race
/// through the preview (NpcFacts.Race). The race's own shapes join the rigid set (RaceRigid.Members): every part of its
/// feature pieces (the crests, the trailers, the crown, the ears) and its non-key anatomy (the talons, nails, the wing
/// blades and tails), each measured against the shells on the region of the joint it rides and, both ways, against every
/// rigid piece of the outfit; the race's always-worn pieces (the wing mount) are rigid pieces of the race's own slot, so
/// they are measured against the outfit and not against the race's own blades, which they are built to hold. A winged
/// race is posed with its wings at spread 0 AND at spread 1 (D94), every hard pose each. A member whose root lies inside
/// a present shell and whose tip outside is EMERGING (RaceRigid): its crossing is not a penetration, but it must cross
/// once, at least 30 degrees from the shell's surface, and meet no rigid piece; a breach of any clause fails the look.
/// Planoman has no members and no wings, so its rows are W2d's.
///
/// Shipped-kit cases: Planoman's carry KitTuningSkip (W2c; revision 4: LegacyKitSkip where they stay red on the legacy
/// kit, D162), the races' RaceTuningSkip (W2e; revision 4, review-2 note 1: LegacyKitSkip, because each dresses a race in
/// the legacy gear, which LC1 cannot fix and AR6 replaces). Fixtures, unskipped, red as
/// designed: a pad authored inside the sleeve under it (standoff -0.05) at rest; revision 0's back robe panel (one panel
/// from y 0.52 to 0.12 on the thigh, no split at the knee, D83) in run8 - while the same panel is clear at rest, so the
/// gait poses are what sees it; and (revision 3, on the toy race of S1a's fixture kit) a crest spine that leaves a hood
/// 10 degrees from the hood's surface, which breaks the emerging rule, beside its twin leaving at 60 degrees, which keeps
/// it. Green twin: the pad at standoff 0.030, clear in every hard pose.
///
/// REVISION 4 (F1a, W2c-F1, D162). A tube's flat end caps are not measured against what is under it (TubeCaps: the cap
/// discs of a solid ring cross the limb they ring by construction, and the drawn surface is the lateral one). Fixtures,
/// unskipped: a tube on the upper arm of the bare body at t 0.02 clears the arm with its caps excluded and is red with
/// them counted (the old rule: its caps 0.0277 deep), and the same tube at t -0.02 (its lateral surface 0.0130 inside
/// the arm) is red with the caps excluded, so the exclusion never hides a buried tube. Parked under LegacyKitSkip on
/// the legacy kit (D162; F1a's records name each
/// miss): RandomOutfitsClear (W2c-F2: cross-slot rigid conflicts, a hide-rule decision the layered kit's derived hides
/// and the owner's hide/replace answer settle, AR2a and AR7) and RolePresetsAndTheBattleMasterClear (the role presets'
/// rows left at 0.011 once the caps are excluded).
///
/// Mutations that turn this file red (scratchpad/w13/appendixA/W2d.md and S8a.md): measure in the bind pose only (the
/// rev-0 panel goes green in run8); drop the base body from what lies under a rigid piece (the rev-0 panel over a bare
/// leg goes green); flip the signed distance's sign (every fixture inverts); REVISION 3: lower the emerging angle's floor
/// from 30 to 5 degrees (RaceRigid.MinEmergeDeg) - the 10-degree spine passes the rule and its fixture goes red; measure
/// the angle against the surface NORMAL instead of its tangent plane (acos for asin) - both spines swap verdicts.
/// REVISION 4 (scratchpad/w13/appendixA/F1a.md): measure a tube's cap vertices against what is under it (W2c-F1's old
/// rule) - the +0.02 ring fixture and EveryFamilyAloneClears (back to W2c's 137 rows) go red; class every vertex of a
/// tube's loft a cap (so nothing of a buried tube would be measured) - the ring fixture goes red (210 of 210 vertices).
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
    /// which have none) one slot of their own, and (revision 3) a race's own feature and always-worn pieces another,
    /// because they are authored together on the race's own body (spec 3.1.5) and held to each other by T41.</summary>
    private static string SlotOf(LookPiece p, IReadOnlySet<string> raceOwn)
        => raceOwn.Contains(p.PieceId) ? "race" : p.EquipSlot.Length > 0 ? p.EquipSlot : "villager";

    /// <summary>How deep the points go inside a surface (plan units; 0 when none is inside).</summary>
    private static double Depth(Vector3[] pts, TriBvh into, float unit) => RaceRigid.Depth(pts, into, unit);

    /// <summary>The cosine an end-cap vertex's bind normal makes with its end's outward axis, at least (45 degrees).</summary>
    internal const double CapCos = 0.7071;

    /// <summary>
    /// Revision 4, W2c-F1 (F1a; spec 3.1.5 TB, 3.1.8): which vertices of each piece of a figure lie on a TUBE's flat end
    /// caps (null for a piece with no tube form). A TB is a SOLID loft round its limb, its profile r_base(s) + t_outMax +
    /// standoff + d(s), caps flat / flat (PieceBuilder.Tube): its lateral surface rings the limb and the sleeve on it,
    /// but its two cap discs run from that surface in to the bone's own axis, so they cross the limb and every shell on it
    /// in every pose, rest included, by construction. Measured as they were, the caps alone made 2,329 family-alone rows
    /// and 954 role-preset rows of "a rigid part cuts into what is under it" (W2c's replica), none of which a player can
    /// see: the disc is hidden inside the tube's own ring, and the drawn outside of the tube is its lateral surface.
    /// So a cap vertex is not measured against what is UNDER the tube (the limb's region and the shells on it); its
    /// lateral surface is, every vertex of it, so a tube authored inside its sleeve (a negative t) still fails. A cap
    /// vertex is still measured against every rigid piece of another slot, both ways: a greave's cap inside a boot's
    /// shin tube is a real conflict (W2c-F2) and stays one.
    ///
    /// A vertex is a cap vertex when, in BIND (the piece's own mesh at the figure's LOD, before skinning), it belongs to
    /// one of the tube's loft parts (the mesher's per-vertex part, PartsOfVertices), its normal leans at least 45 degrees
    /// toward one end's outward axis (CapCos: the flat disc's normal IS that axis; a lateral normal is radial, tilted only
    /// by the profile's flare, under 15 degrees on every shipped tube), and it lies within half the tube's end radius of
    /// that end's plane on the span side (a lateral vertex far up a curved tube, whose normal could lean toward an end's
    /// axis, is not on the cap). The end, its axis and radius are read off the loft part itself (its spline over [T0, T1]
    /// and its first and last profile keys), never re-derived from the kit.
    /// </summary>
    internal static bool[]?[] TubeCaps(Figure f) => TubeCapCache.GetValue(f, ComputeTubeCaps);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Figure, bool[]?[]> TubeCapCache = new();

    private static bool[]?[] ComputeTubeCaps(Figure f)
    {
        var caps = new bool[]?[f.Look.Pieces.Count];
        for (var i = 0; i < caps.Length; i++)
        {
            if (!f.World.Kit.Pieces.TryGetValue(f.Look.Pieces[i].PieceId, out var kp) || !kp.Forms.Any(x => x.Kind == KitFormKind.Tube)) continue;
            var mesh = f.Meshes[i].Lod(f.Lod);
            var owners = f.PieceParts(i);
            var recipe = f.World.PieceRecipe(f.Look, f.Look.Pieces[i]);
            var mine = new bool[mesh.Positions.Length];
            foreach (var loft in recipe.Parts.OfType<LoftDef>().Where(l => l.Op != PartOp.Subtract && l.Bone is null && l.CapStart == CapKind.Flat && l.CapEnd == CapKind.Flat))
            {
                var spline = new BodyGeometry.BoneSpline(loft.Ctrl, loft.Frame, loft.Ref);
                // Each end: its centre on the axis, its OUTWARD axis (away from the span), and its smaller radius.
                (Vector3 At, Vector3 Out, double R) End(float t, ProfileKey key, float sign)
                    => (spline.PointAt(t), spline.TangentAt(t).Normalized() * sign, Math.Min(key.A, key.B));
                var ends = new[] { End(loft.T0, loft.Prof[0], -1f), End(loft.T1, loft.Prof[^1], 1f) };
                for (var v = 0; v < mine.Length; v++)
                {
                    if (owners[v] != loft.Id) continue;
                    var p = mesh.Positions[v] / f.Unit;
                    var n = mesh.Normals[v];
                    foreach (var (at, outward, r) in ends)
                        if (n.Dot(outward) >= CapCos && (p - at).Dot(outward) >= -r / 2) { mine[v] = true; break; }
                }
            }
            caps[i] = mine;
        }
        return caps;
    }

    /// <summary>Every (rigid, under) and cross-slot (rigid, rigid) depth of one figure in one pose, deepest first.</summary>
    internal static List<Pen> Penetrations(Figure f, PosedSkin pose) => Measure(f, pose).Pens;

    /// <summary>
    /// Every penetration of one figure in one pose (deepest first), and every emergence of a race member through a shell
    /// (spec 3.1.8): the pieces' rows as W2d measured them, then the race's members (none for Planoman).
    /// </summary>
    internal static (List<Pen> Pens, List<RaceRigid.Emergence> Emerging) Measure(Figure f, PosedSkin pose)
    {
        var pl = new PosedLook(f, pose);
        var unit = f.Unit;
        var max = f.World.Kit.Clearance.MaxPenetration;
        var raceOwn = RaceFeatures.PieceIds(f.World.Kit, f.Look.Race);
        var list = new List<Pen>();
        var rigid = Enumerable.Range(0, pl.Count).Where(i => PieceParts.IsRigid(pl.Piece(i)) && pl.Points(i).Length > 0).ToArray();
        var caps = TubeCaps(f);
        foreach (var i in rigid)
        {
            // W2c-F1: a tube's flat end caps are not measured against what is under it (TubeCaps); every other vertex is.
            var pts = caps[i] is { } cap ? pl.Points(i).Where((_, v) => !cap[v]).ToArray() : pl.Points(i);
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
                if (SlotOf(pl.Piece(i), raceOwn) == SlotOf(pl.Piece(j), raceOwn)) continue;
                if (!pl.PieceBvh(i).BoxesOverlap(pl.PieceBvh(j), 0f)) continue;
                var dij = Depth(pl.Points(i), pl.PieceBvh(j), unit);
                var dji = Depth(pl.Points(j), pl.PieceBvh(i), unit);
                if (dij > 0) list.Add(new Pen(pose.Name, pl.Piece(i).PieceId, pl.Piece(j).PieceId, dij));
                if (dji > 0) list.Add(new Pen(pose.Name, pl.Piece(j).PieceId, pl.Piece(i).PieceId, dji));
            }

        // Revision 3: the race's members (feature parts and non-key anatomy).
        var emerging = new List<RaceRigid.Emergence>();
        foreach (var m in RaceRigid.Members(f))
        {
            var pts = RaceRigid.Points(pl, m);
            foreach (var shell in RaceRigid.ShellsUnder(pl, m))
            {
                if (RaceRigid.Through(pl, m, shell, max) is { } em)
                {
                    emerging.Add(em);
                    continue;   // the stretch where it crosses is slit: not a penetration (spec 3.1.8)
                }
                var d = Depth(pts, pl.PieceBvh(shell), unit);
                if (d > 0) list.Add(new Pen(pose.Name, m.Name, pl.Piece(shell).PieceId, d));
            }
            var own = new Lazy<TriBvh>(() => RaceRigid.Bvh(pl, m));
            foreach (var i in rigid.Where(i => SlotOf(pl.Piece(i), raceOwn) != "race"))
            {
                var d = Math.Max(Depth(pts, pl.PieceBvh(i), unit), Depth(pl.Points(i), own.Value, unit));
                if (d > 0) list.Add(new Pen(pose.Name, m.Name, pl.Piece(i).PieceId, d));
            }
        }
        return (list.OrderByDescending(p => p.Depth).ToList(), emerging);
    }

    /// <summary>The spreads a look is posed at: 0 and 1 for a winged race (D94, spec 3.1.8 revision 3), 0 otherwise.</summary>
    internal static float[] Spreads(PeopleWorld w, LookRecipe look) => w.Winged(look.Race) ? new[] { 0f, 1f } : new[] { 0f };

    /// <summary>A look's penetrations over every hard pose (and both wing spreads), deepest first.</summary>
    internal static List<Pen> OverHardPoses(Figure f) => f.HardPoses().SelectMany(p => Penetrations(f, p)).OrderByDescending(p => p.Depth).ToList();

    /// <summary>A look's penetrations and emergences over every hard pose at every spread it is posed at.</summary>
    private static (List<Pen> Pens, List<RaceRigid.Emergence> Emerging) OverEverything(PeopleWorld w, LookRecipe look)
    {
        var pens = new List<Pen>();
        var emerging = new List<RaceRigid.Emergence>();
        foreach (var spread in Spreads(w, look))
        {
            var f = w.Assemble(look, 0, spread);
            foreach (var pose in f.HardPoses())
            {
                var (p, e) = Measure(f, pose);
                pens.AddRange(p);
                emerging.AddRange(e.Select(x => x with { ShellName = $"{x.ShellName} ({pose.Name})" }));
            }
        }
        return (pens.OrderByDescending(p => p.Depth).ToList(), emerging);
    }

    /// <summary>Checks a set of looks; prints each look's deepest penetration; returns the failures and the worst looks.</summary>
    private (List<string> Fails, List<(string Name, Pen? Worst)> Worst) Check(PeopleWorld w, IReadOnlyList<(string Name, LookRecipe Look)> looks)
    {
        var max = w.Kit.Clearance.MaxPenetration;
        var results = new (List<Pen> Pens, List<RaceRigid.Emergence> Emerging)[looks.Count];
        Parallel.For(0, looks.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k => results[k] = OverEverything(w, looks[k].Look));
        var fails = new List<string>();
        var worst = new List<(string, Pen?)>();
        for (var k = 0; k < looks.Count; k++)
        {
            var top = results[k].Pens.FirstOrDefault();
            worst.Add((looks[k].Name, top));
            _out.WriteLine($"{looks[k].Name,-44} {(top is null ? "clear" : top.ToString())}");
            foreach (var p in results[k].Pens.Where(p => p.Depth > max).GroupBy(p => (p.Rigid, p.Other)).Select(g => g.First()))
                fails.Add($"{looks[k].Name}: {p}  <- over {max}");
            foreach (var e in results[k].Emerging.Where(e => !e.Holds(max)).GroupBy(e => e.Member.Name).Select(g => g.First()))
                fails.Add($"{looks[k].Name}: {e}  <- breaks the emerging-part rule (once, at least {RaceRigid.MinEmergeDeg} degrees, no rigid piece)");
        }
        return (fails, worst);
    }

    // ==================================================================================================================
    // Shipped kit: Planoman (KitTuningSkip; LegacyKitSkip where red on the legacy kit) and the races (LegacyKitSkip: the
    // legacy gear on a race, review-2 note 1)
    // ==================================================================================================================

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void EveryFamilyAloneClears()
    {
        var w = Shipped;
        var looks = w.EveryFamilyAlone().Select(o => ($"{o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.Wear("standard", new[] { o }))).ToArray();
        var (fails, _) = Check(w, looks);
        Assert.True(fails.Count == 0, $"{fails.Count} rigid parts cut into what is under them:\n" + string.Join("\n", fails));
    }

    /// <summary>Revision 4: parked under LegacyKitSkip (D162, W2c-F2). With the tube caps excluded (W2c-F1) the random
    /// outfits still meet across slots: chest hem panels against the gauntlets at the hand in walk and run, the greave
    /// against every boot's shin tube, collars against helmets, robe shin panels against boot tops. Those are hide-rule
    /// decisions, not numbers; the owner's answer is "just hide/replace moving pieces" (D116), which the layered kit's
    /// derived hides and semantic rules carry (AR2a, AR7), so the legacy kit is not re-tuned for them.</summary>
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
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

    /// <summary>Revision 4: parked under LegacyKitSkip (D162). With the tube caps excluded (W2c-F1) two rows stay, both one
    /// cross-slot meeting at 0.0110 against the 0.010 limit: the guard's mail skirt hem (mail.skirthem.B.R) into his boot
    /// cuff in run8 at phase 0.25, with and without the veteran bonus. It is W2c-F2's hem-against-boot conflict on one
    /// preset, the layered kit's hide rules own it (AR2a, AR7), and the legacy kit is not re-tuned for it.</summary>
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void RolePresetsAndTheBattleMasterClear()
    {
        var w = Shipped;
        var looks = w.RoleLooks();
        Assert.Contains(looks, l => l.Name == "battle master");
        var (fails, _) = Check(w, looks);
        Assert.True(fails.Count == 0, $"{fails.Count} penetrations over the limit on the role presets:\n" + string.Join("\n", fails));
    }

    /// <summary>Spec 3.1.8 revision 3, T40: every race but Planoman wearing every family its fit admits, alone, on its
    /// standard build and first head, its wings (if any) at spread 0 and 1.</summary>
    // Revision 4 (review-2 note 1, F1a): LegacyKitSkip, not RaceTuningSkip. This case dresses a race in the LEGACY gear,
    // which LC1 (the races' body numbers, its one RaceTuningSkip edit) cannot make green and AR6 replaces with the layered
    // kit fitted by rules (AR6v-AR6s, AR6c); so it waits on the legacy kit's retirement (AR8), never on LC1.
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void EveryRaceFamilyAloneClears()
    {
        var w = Shipped;
        var races = w.Races.Where(r => r != KitCatalog.Planoman).ToArray();
        Assert.True(races.Length > 0, "the shipped kit holds no race but Planoman (S7b writes the four)");
        var looks = races.SelectMany(race => w.EveryFamilyAlone(race)
            .Select(o => ($"{race} {o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.WearRace(race, "standard", new[] { o })))).ToArray();
        var (fails, _) = Check(w, looks);
        Assert.True(fails.Count == 0, $"{fails.Count} clearance failures on the races:\n" + string.Join("\n", fails));
    }

    /// <summary>Spec 3.1.8 revision 3, T40: every role preset worn by every race (through the preview), variants 0-3,
    /// with and without the veteran bonus, emblems and worn props on.</summary>
    // Revision 4 (review-2 note 1, F1a): LegacyKitSkip, not RaceTuningSkip. This case dresses a race in the LEGACY gear,
    // which LC1 (the races' body numbers, its one RaceTuningSkip edit) cannot make green and AR6 replaces with the layered
    // kit fitted by rules (AR6v-AR6s, AR6c); so it waits on the legacy kit's retirement (AR8), never on LC1.
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void EveryRaceRolePresetClears()
    {
        var w = Shipped;
        var races = w.Races.Where(r => r != KitCatalog.Planoman).ToArray();
        Assert.True(races.Length > 0, "the shipped kit holds no race but Planoman (S7b writes the four)");
        var (fails, _) = Check(w, races.SelectMany(w.RoleLooks).ToArray());
        Assert.True(fails.Count == 0, $"{fails.Count} clearance failures on the races' role presets:\n" + string.Join("\n", fails));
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

    /// <summary>
    /// Revision 4, W2c-F1's fixture (F1a): a tube on the upper arm (span 0.15-0.40, riding arm.X.0, so the elbow is not
    /// in it) worn alone on the bare standard body, at rest. At t +0.02 its lateral surface clears the arm, while its
    /// flat cap discs, measured as the old rule measured them, are deeper inside the arm than clearance.maxPenetration
    /// (0.0277 in F1a's run): green with the caps excluded, red counted (the mutation). At t -0.02 the lateral surface
    /// is 0.0130 inside the arm and it is red with the caps excluded: the exclusion never hides a buried tube. TubeCaps
    /// names some of the ring's vertices and not all of them (the classification is neither "none" nor "every vertex").
    /// </summary>
    [Fact]
    public void ATubesEndCapsAreNotCountedInsideTheLimbItRings()
    {
        PeopleWorld RingAt(string t) => PeopleWorld.Fixture($"ring t {t}", j => PeopleWorld.AddPiece(j,
            $$"""{ "id": "test.ring.X", "slot": "UPPER_ARMS", "layer": 4, "surface": "body", "parts": [ { "form": "tube", "bone": "arm.X", "joint": "arm.X.0", "span": [0.15, 0.40], "t": [[0.15, {{t}}], [0.40, {{t}}]] } ] }"""));
        (List<Pen> Lateral, double AllPoints, int Caps, int Total) Measure(PeopleWorld w)
        {
            var f = w.Assemble(w.Wear("standard", Array.Empty<Outfit>(), "round", new[] { PeopleShipped.Worn(w.Kit.Pieces["test.ring.R"]) }), 0);
            var rest = f.Rest();
            var pl = new PosedLook(f, rest);
            var i = Enumerable.Range(0, pl.Count).Single(k => pl.Piece(k).PieceId == "test.ring.R");
            var cap = TubeCaps(f)[i]!;
            var all = pl.Under(i).Max(u => Depth(pl.Points(i), u.Bvh, f.Unit));
            return (Penetrations(f, rest).Where(p => p.Rigid == "test.ring.R").ToList(), all, cap.Count(c => c), cap.Length);
        }
        var max = Shipped.Kit.Clearance.MaxPenetration;

        var clear = Measure(RingAt("0.02"));
        _out.WriteLine($"t +0.02: caps {clear.Caps} of {clear.Total} vertices; every vertex counted {clear.AllPoints:0.0000} deep; lateral: {(clear.Lateral.Count == 0 ? "clear" : clear.Lateral[0].ToString())}");
        Assert.True(clear.Caps > 0 && clear.Caps < clear.Total, $"the ring's caps are {clear.Caps} of its {clear.Total} vertices");
        Assert.True(clear.AllPoints > max, $"the ring's caps are only {clear.AllPoints:0.0000} inside the arm: the fixture no longer shows the old rule's miss");
        Assert.DoesNotContain(clear.Lateral, p => p.Depth > max);

        var buried = Measure(RingAt("-0.02"));
        _out.WriteLine($"t -0.02: lateral: {(buried.Lateral.Count == 0 ? "clear" : buried.Lateral[0].ToString())}");
        Assert.Contains(buried.Lateral, p => p.Other == "base.arm.R" && p.Depth > max);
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

    /// <summary>
    /// Revision 3, spec 11.2 T22's fixture: "a crest spine fixture that leaves a hood at 10 degrees to its surface must
    /// fail the emerging rule". On the toy race of S1a's fixture kit (its posture removed, so a spine authored on head.0
    /// is placed exactly as written: the posture frame would turn it, D106), wearing the robes hood (hood.deep: a shell on
    /// the head) and no ears: the hood's outer surface is found on the posed rest mesh, at its vertex nearest the crown,
    /// and two test spines are authored through that point, one 10 degrees from the hood's tangent plane, its twin 60
    /// degrees, each rooted 0.012 tiles inside along its own axis (both inside the hood, beneath the point) and 0.05
    /// outside, carried back to head.0's bind frame through the inverse of the joint's rest skin. Each is the toy's crest
    /// option in its own world. The 10-degree spine emerges and breaks the rule (its measured angle under 30); the
    /// 60-degree twin emerges and keeps it.
    /// </summary>
    [Fact]
    public void ACrestSpineLeavingAHoodAtTenDegreesBreaksTheEmergingRule()
    {
        static void Upright(JsonObject j) => j["races"]!["toy"]!.AsObject().Remove("posture");
        var hood = new[] { new Outfit("helmet", "robes", 1) };
        var features = new Dictionary<string, string> { ["ears"] = "none" };

        // The hood's surface at the crown, posed at rest, and head.0's rest skin.
        var probe = PeopleWorld.ToyFixture("toy upright", Upright);
        var look = probe.WearRace("toy", "standard", hood, features: features);
        var f = probe.Assemble(look, 0);
        var pl = new PosedLook(f, f.Rest());
        var h = Enumerable.Range(0, pl.Count).Single(i => pl.Piece(i).PieceId == "hood.deep");
        var top = Enumerable.Range(0, pl.Points(h).Length).MaxBy(v => pl.Points(h)[v].Y - 0.3f * pl.Points(h)[v].X);
        var p = pl.Points(h)[top];
        var n = pl.Normals(h)[top].Normalized();
        var back = (new Vector3(-1, 0, 0) - n * n.Dot(new Vector3(-1, 0, 0))).Normalized();   // the tangent toward the back
        var rig = probe.Rig("toy", look.Build, look.Head);
        var toBind = pl.Pose.Skin[rig.IndexOf("head.0")].AffineInverse();
        var unit = f.Unit;
        string Spine(double deg)
        {
            var rad = deg * Math.PI / 180;
            var dir = (back * (float)Math.Cos(rad) + n * (float)Math.Sin(rad)).Normalized();
            Vector3 root = toBind * (p - dir * 0.012f) / unit, tip = toBind * (p + dir * 0.05f) / unit;
            string V(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"[{v.X:0.######},{v.Y:0.######},{v.Z:0.######}]");
            return $$"""{ "id": "test.spine.{{deg}}", "race": "toy", "slot": "HEAD", "layer": 0, "surface": "skin", "group": "toy.crest", "parts": [ { "kind": "loft", "ctrl": [{{V(root)}}, {{V(tip)}}], "prof": [[0, 0.010, 0.010], [1, 0.0015, 0.0015]], "caps": ["round", "point"], "rides": "head.0", "lod2": true } ] }""";
        }

        RaceRigid.Emergence Emerge(double deg)
        {
            var w = PeopleWorld.ToyFixture($"toy spine {deg}", j =>
            {
                Upright(j);
                PeopleWorld.AddPiece(j, Spine(deg));
                j["races"]!["toy"]!["features"]!["crest"]!["options"]!["spined"] = new JsonArray($"test.spine.{deg}");
            });
            var fw = w.Assemble(w.WearRace("toy", "standard", hood, features: features), 0);
            var plw = new PosedLook(fw, fw.Rest());
            var hw = Enumerable.Range(0, plw.Count).Single(i => plw.Piece(i).PieceId == "hood.deep");
            var m = RaceRigid.Members(fw).Single(x => x.Name.StartsWith($"test.spine.{deg}/", StringComparison.Ordinal));
            var em = RaceRigid.Through(plw, m, hw, w.Kit.Clearance.MaxPenetration);
            Assert.True(em is not null, $"the {deg}-degree spine does not emerge through the hood (root inside, tip outside)");
            _out.WriteLine($"spine at {deg} degrees: {em}");
            // The whole pipeline sees the same: Measure lists it as emerging, never as a penetration into the hood.
            var (pens, emerging) = Measure(fw, fw.Rest());
            Assert.Contains(emerging, e => e.Member.Name == m.Name);
            Assert.DoesNotContain(pens, x => x.Rigid == m.Name && x.Other == "hood.deep");
            return em!;
        }

        var max = probe.Kit.Clearance.MaxPenetration;
        var shallow = Emerge(10);
        var steep = Emerge(60);
        Assert.False(shallow.Holds(max), $"a spine leaving the hood at {shallow.AngleDeg:0.0} degrees kept the emerging rule");
        Assert.True(shallow.AngleDeg < RaceRigid.MinEmergeDeg, $"the 10-degree spine measured {shallow.AngleDeg:0.0} degrees");
        Assert.True(steep.Holds(max), $"the 60-degree twin broke the rule: {steep}");
    }
}
