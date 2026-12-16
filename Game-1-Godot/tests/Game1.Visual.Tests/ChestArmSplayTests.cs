using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// Row FX-5 (review5 PLAN_DELTA section 4; audit review6 S3-034, the likely common cause of S1-012 and S1-033): a layered
/// chest SPLAYS THE ARMS BY ITS WEIGHT, never by a silent 0.
/// <para>THE DEFECT. No shipped chest outfit wrote <c>armSplayDeg</c>, and GearLook's layered result read a missing one as
/// <c>?? 0</c>, so PlayerLook (whose <c>chestSplay ?? DefaultSplayDeg</c> takes a chest's 0 as a real value, 0 is not null)
/// posed every layered chest with the arms at 0 degrees of splay: closer to the torso than wearing no chest at all (6), where
/// the legacy kit's chest families write 6 (light), 8.5 (padded), 10.5 (mail) and 12.5 (heavy). The arm then rests inside
/// the cuirass's flank and the hand and forearm hang inside the reach of the fauld, the tassets and the skirt (the owner:
/// "hands and legs shouldn't be able to phase through armor").</para>
/// <para>WHAT IS PINNED, through the game's own chain on the SHIPPED files (<see cref="ShippedArmourBench"/>: PlayerLook.For,
/// LayeredMeshing.MeshesOf, LookAssembler.Conformal; fix guideline G3):</para>
/// <list type="bullet">
/// <item>every shipped chest outfit carries its splay as data (<see cref="EveryShippedChestOutfitCarriesItsArmSplay"/>);</item>
/// <item>every shipped chest template at T1 and T4 on all five peoples, and every shipped chest item, poses the arms at its
/// outfit's own splay plus the people's rest add, never closer than the unclad figure
/// (<see cref="EveryLayeredChestSplaysTheArmsByItsWeight"/>);</item>
/// <item>at the rest pose the game shows (PeopleWorld.Rest, the body's own pose solver at the look's splay, CPU-skinned as
/// the GPU skins it), no hand or forearm passes through a chest piece that hangs free of the body (the echo path: the
/// fauld and tassets' lames, the skirts' hang), on every one of those cells
/// (<see cref="NoHandOrForearmPassesThroughAHangingChestPieceAtRest"/>), held as a ratchet over 19 pairs row
/// FX-6 still carries (request FX-5-3, NOTES N-S2-57 and N-S2-61: the hang's own flare and azimuth, not the arms -
/// FX-6's own computed splay, GearLook.ClearingSplayDeg, never fired for any of them, request FX-6-2); FX-6's two
/// measured data passes struck four of FX-5's original 22 pairs to 0 and cut most of the rest by 40-90%, but did not
/// empty the list, so this gate stays RED by design until a later pass does; the arm's crossings into the chest's other
/// pieces (the closed chest side, S1-012, read at rest) are printed beside it, reported and never gated here;</item>
/// <item>the ratchet on a planted state: the same cells posed at the pre-FX-5 splay go red under it, by a pair outside the
/// list and by a carried pair above its count (<see cref="TheRestRatchetIsRedOnThePreFx5Splay"/>);</item>
/// <item>the rule on a planted row (G4, red-able by construction): a chest outfit with its splay taken out composes with a
/// notice naming it and the arms at the unclad splay, never at 0 (<see cref="AChestWithNoSplayIsSaidAndNeverPinsTheArmsAtZero"/>).</item>
/// <item>S2.FX-6-fix (rv-S2.FX-6 finding 5; the row's own done-when, "legs: crossings between the thighs and the chest's
/// hanging pieces measured at rest and reported"): the thigh's crossings into each hanging chest piece at the rest pose,
/// printed beside the hand/forearm and hugging readings, reported and never gated (<see cref="RestReading.Legs"/>, read
/// in <see cref="NoHandOrForearmPassesThroughAHangingChestPieceAtRest"/>'s own output) — this gate's own arm splay never
/// poses the legs, so a thigh crossing is never this test's own fix. The done-when's further clause, "and in a stride
/// pose if the lab has one", is routed as request FX-6-3 (the lab does have one, PeopleWorld.Gait, but sampling all 30
/// cells through it is a materially larger engine-time cost this fix pass did not have the remaining budget to spend
/// safely); the lab's `PeopleWorld.Gait` lever is named there for whoever takes it up.</item>
/// </list>
/// <para>WHY A CROSSING AND NOT A DEPTH. A skirt and a lame are thin sheets that hang free of the body, not closed solids,
/// so "inside" has no meaning for them; a hand PASSES THROUGH one exactly when the two surfaces cross. A crossing is an edge
/// of one mesh that pierces a triangle of the other (both ways, so a sheet's edge buried in a hand counts as well as a
/// hand's edge through a sheet), each edge counted once.</para>
/// Deterministic: no RNG, no clock; templates, tiers and peoples in a fixed order.
/// </summary>
public class ChestArmSplayTests
{
    private readonly ITestOutputHelper _out;

    public ChestArmSplayTests(ITestOutputHelper output) => _out = output;

    private const string Chest = "chestplate";

    /// <summary>The tiers the row's pictures and gates read (its "T1 and T4": the plainest and the most finished, where
    /// the heavy chest's tassets appear).</summary>
    private static readonly int[] Tiers = [1, 4];

    /// <summary>The joints whose skin is the forearm and the hand (humanoid-kit.json: <c>arm.R.1</c> the forearm, <c>arm.R.2</c>
    /// the hand, mirrored for the left): a vertex is the hand or forearm when the joint it is weighted MOST to
    /// (CpuSkin.DominantJoint, D37's rule) is one of these. Read from the rig's own joint ids, so a people whose arm
    /// carries more anatomy (a talon riding <c>arm.R.2</c>) counts it with the hand it rides.</summary>
    private static bool ForearmOrHand(string joint)
        => joint.StartsWith("arm.", StringComparison.Ordinal) && (joint.EndsWith(".1", StringComparison.Ordinal) || joint.EndsWith(".2", StringComparison.Ordinal));

    /// <summary>Any joint of either arm (upper arm, forearm, hand): the arm whose crossings into the chest's body-hugging
    /// pieces read the closed chest side at rest (reported).</summary>
    private static bool AnyArm(string joint) => joint.StartsWith("arm.", StringComparison.Ordinal);

    /// <summary>S2.FX-6-fix (rv-S2.FX-6 finding 5): the thigh segment of either leg (humanoid-kit.json's <c>leg.R</c>/
    /// <c>leg.L</c>, joint chain [hip, knee, ankle]; the hip-to-knee bone is joint index 0, the same convention
    /// <see cref="ForearmOrHand"/> reads for the arm's own ".1"/".2" segments — EnvelopeTests's own leg placer reads
    /// "leg.R.0" as the thigh for the identical reason). A vertex is the thigh when the joint it is weighted most to
    /// (CpuSkin.DominantJoint) is this segment, mirrored for the left leg.</summary>
    private static bool Thigh(string joint)
        => joint.StartsWith("leg.", StringComparison.Ordinal) && joint.EndsWith(".0", StringComparison.Ordinal);

    /// <summary>The lab's assembler over a catalog (ShippedArmourBench's own, one thread per cell).</summary>
    private static LookAssembler Assembler(GearLayersCatalog c)
        => new(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted,
               ShippedArmourBench.Ctx(c).Gear.SlotCodes, new ParallelOptions { MaxDegreeOfParallelism = 1 })
        { Details = LayeredBench.Details.Value, Layers = c.Config };

    /// <summary>The unclad figure's splay for a people (no item worn: PlayerLook's DefaultSplayDeg plus the people's rest
    /// add), the floor no chest may pose the arms under.</summary>
    private static float Bare(GearLayersCatalog c, string race)
        => PlayerLook.For(new EquipmentManager(), new PlayerLookState(null, race), ShippedArmourBench.Ctx(c)).ArmSplayDeg;

    /// <summary>
    /// The data rule (G4): every chest outfit the shipped outfit files claim names its arm splay, a positive number, and
    /// the load says nothing about one. Red before row FX-5: no shipped chest outfit wrote one.
    /// </summary>
    [Fact]
    public void EveryShippedChestOutfitCarriesItsArmSplay()
    {
        var (c, _, notices) = ShippedArmourBench.Shipped.Value;
        var problems = new List<string>();
        foreach (var (id, row) in c.Config.Outfits[Chest].OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            _out.WriteLine($"[fx5] outfits.chestplate.{id}: armSplayDeg {(row.ArmSplayDeg is { } s ? s.ToString("0.###", CultureInfo.InvariantCulture) : "MISSING")}");
            if (row.ArmSplayDeg is not { } v) problems.Add($"outfits.chestplate.{id} carries no armSplayDeg");
            else if (!(v > 0)) problems.Add($"outfits.chestplate.{id}: armSplayDeg {v} is not a positive splay");
        }
        foreach (var n in notices.Where(n => n.Contains("armSplayDeg", StringComparison.Ordinal))) problems.Add("load notice: " + n);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// Every shipped chest template at T1 and T4 on all five peoples, and every shipped chest item (from the game's own
    /// equipment files, routed by its JSON fields alone) on all five, composed by PlayerLook.For on the layered path: the
    /// look's splay is AT LEAST its outfit's own plus the people's rest add, and never under the unclad figure's. Row FX-6
    /// widens this from an EXACT equality (FX-5's own rule) to a floor: GearLook.ChestSplay now also computes the splay
    /// that clears the outfit's widest hanging piece at the hand (<see cref="NoHandOrForearmPassesThroughAHangingChestPieceAtRest"/>
    /// is the gate on that), capped by the data ceiling, so a chest whose hang needs more than its flat weight splay
    /// stands wider than "outfit + add" and that is correct, reported here as the excess, never flagged. Red before row
    /// FX-5: every one of them read 0 (5 on Arval, its rest add).
    /// </summary>
    [Fact]
    public void EveryLayeredChestSplaysTheArmsByItsWeight()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var problems = new List<string>();
        var count = 0;
        foreach (var race in ShippedArmourBench.Peoples)
        {
            var bare = Bare(c, race);
            var add = bare - PlayerLook.DefaultSplayDeg;
            foreach (var (id, row) in c.Config.Outfits[Chest].OrderBy(kv => kv.Key, StringComparer.Ordinal))
                foreach (var tier in Tiers)
                {
                    var look = ShippedArmourBench.Compose(c, Chest, id, tier, race);
                    count++;
                    var floor = row.ArmSplayDeg is { } s ? (float)s + add : float.NaN;
                    var excess = float.IsNaN(floor) ? 0f : look.ArmSplayDeg - floor;
                    _out.WriteLine($"[fx5] {race} T{tier} chestplate.{id}: splay {look.ArmSplayDeg:0.###} (outfit {(row.ArmSplayDeg?.ToString("0.###", CultureInfo.InvariantCulture) ?? "none")} + rest add {add:0.###} = floor {floor:0.###}, computed excess {excess:0.###}; unclad {bare:0.###})");
                    if (!(look.ArmSplayDeg >= bare)) problems.Add($"{race} T{tier} chestplate.{id}: splay {look.ArmSplayDeg:0.###} is under the unclad figure's {bare:0.###}");
                    if (!float.IsNaN(floor) && look.ArmSplayDeg < floor - 1e-4f)
                        problems.Add($"{race} T{tier} chestplate.{id}: splay {look.ArmSplayDeg:0.###} is under its outfit's own floor {floor:0.###} (row FX-5/FX-6 never narrows it)");
                }
            foreach (var item in ShippedChestItems())
            {
                var eq = new EquipmentManager();
                eq.Slots[Chest] = item;
                var look = PlayerLook.For(eq, new PlayerLookState(null, race), ShippedArmourBench.Ctx(c));
                count++;
                var layered = look.Pieces.Any(p => p.EquipSlot == Chest && p.Source is not null);
                _out.WriteLine($"[fx5] {race} item {item.ItemId} (T{item.Tier:0}, {(layered ? "layered" : "not layered")}): splay {look.ArmSplayDeg:0.###} (unclad {bare:0.###})");
                if (layered && !(look.ArmSplayDeg >= bare)) problems.Add($"{race} item {item.ItemId}: splay {look.ArmSplayDeg:0.###} is under the unclad figure's {bare:0.###}");
            }
        }
        _out.WriteLine($"[fx5] {count} chest looks read, {problems.Count} problem(s)");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>Every shipped item the game's equipment files put in the chest slot (the files ShippedArmourBench reads),
    /// by id order: the instances of the rule, never a list of ids written here.</summary>
    private static IReadOnlyList<EquipmentItem> ShippedChestItems()
    {
        var db = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = Path.Combine(Env.Root, "items.JSON", f);
            if (File.Exists(p)) db.LoadFromFile(p);
        }
        return db.Items.Keys.OrderBy(k => k, StringComparer.Ordinal)
                 .Select(db.CreateEquipmentFromId).OfType<EquipmentItem>()
                 .Where(i => i.Slot == Chest).ToList();
    }

    /// <summary>One cell's rest-pose reading: the hand and forearm's crossings into each free-hanging (echo path) chest
    /// piece, and the whole arm's crossings into each of the chest's other pieces, by piece id.</summary>
    private sealed record RestReading(string Label, float Splay, IReadOnlyList<(string Piece, int Crossings)> Hanging,
                                      IReadOnlyList<(string Piece, int Crossings)> Hugging, string? Error)
    {
        /// <summary>REPORTED, never gated: where the hand and forearm still cross a hanging piece at the look's splay, the
        /// least whole-degree splay above it (up to the bind's) at which they cross none, or null when none up to the bind
        /// clears (or nothing crossed). It says by how much a row's splay misses, so a red cell names its own fix.</summary>
        public float? ClearsAt { get; init; }

        /// <summary>S2.FX-6-fix (rv-S2.FX-6 finding 5; the row's own done-when: "legs: crossings between the thighs and
        /// the chest's hanging pieces measured at rest and reported"): the thigh's (<see cref="Thigh"/>) crossings into
        /// each free-hanging chest piece, by piece id, at the look's own rest splay — the owner's "legs shouldn't be able
        /// to phase through armor" read for the leg the way <see cref="Hanging"/> reads it for the hand and forearm.
        /// REPORTED, never gated here (mirroring how <see cref="Hugging"/> is reported, never gated, today): the arm
        /// splay this row computes does not pose the legs at all, so a thigh crossing is not this gate's own fix to make,
        /// but it must not go unmeasured. Read only at the look's splay (withHugging's own flag), never on the plant.</summary>
        public IReadOnlyList<(string Piece, int Crossings)> Legs { get; init; } = [];
    }

    /// <summary>
    /// THE CARRIED LIST (request FX-5-3, ruled in NOTES N-S2-57; owned by row FX-6, wave 1b). FX-5 poses every chest by its
    /// weight (the legacy kit's 6 / 8.5 / 12.5), which took the rest gate from 50 crossing (cell, piece) pairs to 22; row
    /// FX-6's own data pass (two measured rounds: narrower geometry alone, then moving the tasset's and the skirt's
    /// side off the arm's own azimuth, both logged at checkpoints/people/S2.FX-6/1/logs/) struck FOUR pairs to 0 (arval's
    /// heavy tassets, versyn's padded skirt at both tiers) and cut the surviving pairs' crossing counts by 40-90% on most
    /// cells, but did not reach 0 everywhere and surfaced one new pair the pre-FX-6 geometry never crossed (planoman's
    /// padded skirt, found only after this row's own narrowing - GearLook.ClearingSplayDeg's computed splay never fired
    /// for any of these cells, request FX-6-2: the generic EnvelopeEstimate.Panel/Hand model under-predicts here, so every
    /// degree of clearance this row won came from moving and resizing the hang, never from a wider pose). What is left
    /// (heavy's T3+ tassets on four peoples; the light skirt widely; the padded skirt on three cells) is carried at the
    /// count THIS ROW MEASURED (checkpoints/people/S2.FX-6/1/logs/after_pass2.log), never a number chosen after: the gate
    /// is a RATCHET over them, same rule FX-5 used. A crossing on any pair not listed here is red, and so is a listed pair
    /// crossing MORE than its count; a listed pair that falls is reported, and one that reaches 0 is reported as ready to
    /// strike. Row FX-6's own done-when (the list empty) is NOT reached; the residual is carried to a follow-up (request
    /// FX-6-2 names the computed-splay estimate as the most promising further lever, once it is made to fire).
    /// </summary>
    private static readonly (string Cell, string Piece, int Crossings)[] CarriedForFx6 =
    [
        ("planoman T4 chestplate.heavy", "chestplate.heavy.rigid.tasset.L", 463),
        ("planoman T4 chestplate.heavy", "chestplate.heavy.rigid.tasset.R", 470),
        ("nerrus T4 chestplate.heavy", "chestplate.heavy.rigid.tasset.L", 542),
        ("nerrus T4 chestplate.heavy", "chestplate.heavy.rigid.tasset.R", 520),
        ("solteria T4 chestplate.heavy", "chestplate.heavy.rigid.tasset.L", 388),
        ("solteria T4 chestplate.heavy", "chestplate.heavy.rigid.tasset.R", 384),
        ("versyn T4 chestplate.heavy", "chestplate.heavy.rigid.tasset.L", 564),
        ("versyn T4 chestplate.heavy", "chestplate.heavy.rigid.tasset.R", 564),
        ("planoman T1 chestplate.light", "chestplate.light.soft.skirt", 262),
        ("nerrus T1 chestplate.light", "chestplate.light.soft.skirt", 1082),
        ("solteria T1 chestplate.light", "chestplate.light.soft.skirt", 60),
        ("versyn T1 chestplate.light", "chestplate.light.soft.skirt", 173),
        ("planoman T4 chestplate.light", "chestplate.light.soft.skirt", 358),
        ("nerrus T4 chestplate.light", "chestplate.light.soft.skirt", 1176),
        ("solteria T4 chestplate.light", "chestplate.light.soft.skirt", 239),
        ("versyn T4 chestplate.light", "chestplate.light.soft.skirt", 403),
        ("planoman T4 chestplate.padded", "chestplate.padded.soft.skirt", 72),
        ("nerrus T1 chestplate.padded", "chestplate.padded.soft.skirt", 182),
        ("nerrus T4 chestplate.padded", "chestplate.padded.soft.skirt", 182),
    ];

    /// <summary>The ratchet's verdict on a set of readings: every cell not measured, every hanging crossing on a pair the
    /// carried list does not hold, and every carried pair crossing more than its carried count. <paramref name="outside"/>
    /// and <paramref name="rises"/> count the two kinds, so the plant can show both arms of the ratchet can close.</summary>
    private static List<string> Ratchet(IEnumerable<RestReading> readings, out int outside, out int rises)
    {
        var carried = CarriedForFx6.ToDictionary(p => (p.Cell, p.Piece), p => p.Crossings);
        var problems = new List<string>();
        outside = 0;
        rises = 0;
        foreach (var r in readings)
        {
            if (r.Error is not null) { problems.Add($"{r.Label}: not measured: {r.Error}"); continue; }
            foreach (var (piece, n) in r.Hanging.Where(h => h.Crossings > 0))
            {
                if (!carried.TryGetValue((r.Label, piece), out var held))
                {
                    outside++;
                    problems.Add($"{r.Label} at splay {r.Splay:0.###}: the hand or forearm passes through {piece} ({n} crossing edge(s)), a pair the carried list (row FX-6) does not hold");
                }
                else if (n > held)
                {
                    rises++;
                    problems.Add($"{r.Label} at splay {r.Splay:0.###}: the hand or forearm passes through {piece} {n} time(s), above the {held} carried for row FX-6");
                }
            }
        }
        return problems;
    }

    /// <summary>Both readings of every cell, the look's own (the gate) and the pre-FX-5 one (the plant), taken once for the
    /// class: the compose, mesh and conformal surface cost minutes and both facts read the same meshes, which do not
    /// depend on the splay (the splay poses the arm; S2.FX-5's G12 found every layered mesh key unchanged by it).</summary>
    private static readonly Lazy<(RestReading Look, RestReading Plant)[]> Readings = new(ReadAll, LazyThreadSafetyMode.ExecutionAndPublication);

    private static (RestReading Look, RestReading Plant)[] ReadAll()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var keys = c.Config.Outfits[Chest].Keys.OrderBy(k => k, StringComparer.Ordinal)
                    .SelectMany(id => Tiers.SelectMany(t => ShippedArmourBench.Peoples.Select(r => (id, t, r)))).ToList();
        // The pre-FX-5 splay of a people: GearLook's silent 0 for the chest plus the people's rest add, which is the unclad
        // figure's splay less PlayerLook's default (what the first pass's before log read: 0, and 5 on Arval).
        var plantSplay = ShippedArmourBench.Peoples.ToDictionary(r => r, r => Bare(c, r) - PlayerLook.DefaultSplayDeg, StringComparer.Ordinal);
        var readings = new (RestReading, RestReading)[keys.Count];
        Parallel.For(0, keys.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 },
                     i => readings[i] = Rest(c, keys[i].id, keys[i].t, keys[i].r, plantSplay[keys[i].r]));
        return readings;
    }

    /// <summary>
    /// THE GATE: at rest, on every shipped chest template at T1 and T4 on all five peoples, no hand or forearm crosses a
    /// chest piece that hangs free of the body (the echo path: a lame stack, a hang). Threshold fixed before measuring:
    /// zero crossings, held as a RATCHET over the pairs still carried (<see cref="CarriedForFx6"/>, NOTES N-S2-57 and
    /// N-S2-61): a new pair or a carried pair that rises is red. FX-6 moved this ratchet from FX-5's 22 pairs to 19 (four
    /// struck to 0, one new pair found by FX-6's own narrowing and carried honestly rather than hidden); it did NOT reach
    /// the empty list its own done-when asks for (request FX-6-2 names the lever a later pass should try first: making
    /// GearLook.ClearingSplayDeg's computed splay actually fire, which it did not for any cell here). Beside it,
    /// REPORTED: the whole arm's crossings into the chest's body-hugging pieces (the cuirass, the hauberk, the jerkin:
    /// S1-012's closed chest side read at the pose the game shows, not the bind pose the probe reads).
    /// </summary>
    [Fact]
    public void NoHandOrForearmPassesThroughAHangingChestPieceAtRest()
    {
        var readings = Readings.Value.Select(r => r.Look).ToArray();
        var crossingPairs = 0;
        foreach (var r in readings)
        {
            if (r.Error is not null)
            {
                _out.WriteLine($"[fx5rest] {r.Label}: NOT MEASURED: {r.Error}");
                continue;
            }
            var hang = r.Hanging.Sum(h => h.Crossings);
            var hug = r.Hugging.Sum(h => h.Crossings);
            var legs = r.Legs.Sum(l => l.Crossings);
            crossingPairs += r.Hanging.Count(h => h.Crossings > 0);
            _out.WriteLine($"[fx5rest] {r.Label} splay {r.Splay:0.###}: hand/forearm x hanging pieces {hang} crossing(s)"
                           + $" [{string.Join(", ", r.Hanging.Select(h => $"{h.Piece} {h.Crossings}"))}]"
                           + (hang > 0 ? $" (clears at {(r.ClearsAt is { } ca ? ca.ToString("0", CultureInfo.InvariantCulture) : "none up to the bind")}, reported);" : ";")
                           + $" arm x hugging pieces {hug} (reported) [{string.Join(", ", r.Hugging.Where(h => h.Crossings > 0).Select(h => $"{h.Piece} {h.Crossings}"))}]"
                           // S2.FX-6-fix (rv-S2.FX-6 finding 5; the row's own done-when, "legs: crossings between the
                           // thighs and the chest's hanging pieces measured at rest and reported"): the thigh never
                           // posed by this gate's own splay (it moves only the arms), so a nonzero count here is never
                           // this test's own fix; it is the next row's (request FX-6-3 names the stride-pose extension).
                           + $" thigh x hanging pieces {legs} (reported) [{string.Join(", ", r.Legs.Where(l => l.Crossings > 0).Select(l => $"{l.Piece} {l.Crossings}"))}]");
        }
        // The carried pairs, each with its count now and where its cell clears (reported): row FX-6's work list.
        var byLabel = readings.ToDictionary(r => r.Label, StringComparer.Ordinal);
        foreach (var (cell, piece, held) in CarriedForFx6)
        {
            var r = byLabel.GetValueOrDefault(cell);
            int? now = r is { Error: null } ? r.Hanging.Where(h => h.Piece == piece).Sum(h => h.Crossings) : null;
            var clears = r?.ClearsAt is { } ca ? ca.ToString("0", CultureInfo.InvariantCulture) : "-";
            var state = now is null ? "NOT READ" : now == 0 ? "cleared: strike it from the list" : now < held ? "fell" : now == held ? "held" : "ROSE";
            _out.WriteLine($"[fx5carried] {cell} {piece}: carried {held}, now {(now?.ToString(CultureInfo.InvariantCulture) ?? "-")} ({state}); the cell clears at {clears} (row FX-6)");
        }
        var problems = Ratchet(readings, out var outside, out var rises);
        var measured = readings.Count(r => r.Error is null);
        var withHanging = readings.Count(r => r.Error is null && r.Hanging.Count > 0);
        _out.WriteLine($"[fx5rest] {measured} of {readings.Length} cells measured, {withHanging} with a hanging piece; {crossingPairs} crossing pair(s), "
                       + $"{CarriedForFx6.Length} carried for row FX-6; ratchet: {outside} outside the list, {rises} above their count, {problems.Count} problem(s)");
        // The measurement must have something to measure: every skirted or faulded chest hangs a piece.
        Assert.True(withHanging == measured, $"only {withHanging} of {measured} cells had a hanging chest piece to measure");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// THE RATCHET ON A PLANTED STATE (G4; red-able by construction): the same cells and meshes posed at the splay the
    /// layered chests stood at before row FX-5 (GearLook's silent 0, plus the people's rest add), judged by the gate's own
    /// ratchet. It must go red, and by both of its arms: pairs the carried list does not hold (the chests FX-5 cleared,
    /// such as the heavy T1 mail skirt and fauld) and carried pairs crossing above their count. A ratchet that let the
    /// pre-FX-5 state through would hold nothing.
    /// </summary>
    [Fact]
    public void TheRestRatchetIsRedOnThePreFx5Splay()
    {
        var plant = Readings.Value.Select(r => r.Plant).ToArray();
        foreach (var r in plant.Where(r => r.Error is null && r.Hanging.Any(h => h.Crossings > 0)))
            _out.WriteLine($"[fx5plant] {r.Label} splay {r.Splay:0.###}: {string.Join(", ", r.Hanging.Where(h => h.Crossings > 0).Select(h => $"{h.Piece} {h.Crossings}"))}");
        var pairs = plant.Where(r => r.Error is null).Sum(r => r.Hanging.Count(h => h.Crossings > 0));
        var problems = Ratchet(plant, out var outside, out var rises);
        _out.WriteLine($"[fx5plant] pre-FX-5 splay: {pairs} crossing pair(s) (the first pass's before log: 50); ratchet: {outside} outside the list, {rises} above their count, {problems.Count} problem(s)");
        Assert.True(plant.All(r => r.Error is null), string.Join("\n", plant.Where(r => r.Error is not null).Select(r => $"{r.Label}: {r.Error}")));
        Assert.True(outside > 0, "the ratchet found no crossing outside the carried list on the pre-FX-5 splay");
        Assert.True(rises > 0, "the ratchet found no carried pair above its count on the pre-FX-5 splay");
    }

    /// <summary>One cell through the bench's chain (compose, mesh, the conformal drawn surface), posed at rest at the
    /// look's own splay and at <paramref name="plantSplay"/>, its crossings read at each. Any exception is carried as the
    /// cell's error in both readings, never rethrown.</summary>
    private static (RestReading Look, RestReading Plant) Rest(GearLayersCatalog c, string outfit, int tier, string race, float plantSplay)
    {
        var label = $"{race} T{tier} chestplate.{outfit}";
        try
        {
            var look = ShippedArmourBench.Compose(c, Chest, outfit, tier, race);
            var asm = Assembler(c);
            var notices = new List<string>();
            var formed = LayeredMeshing.MeshesOf(look, asm, PeopleShipped.Builder.Value, PeopleShipped.Kit.Value, c, LayeredBench.Details.Value,
                                                 null, notices, out _);
            var baseMesh = asm.MeshBase(PeopleShipped.Kit.Value, look.Race, look.Build, look.Head);
            var meshes = asm.Conformal(look, baseMesh, formed, PeopleShipped.Kit.Value, c, notices);
            var world = PeopleWorld.Shipped.Value;
            var rig = world.Rig(look.Race, look.Build, look.Head);
            var b = baseMesh.Lod(0);
            Assert.True(b.Bones.Length == 0 || b.Bones.Max() < rig.JointCount, $"{label}: the base body's bones index past the rig's {rig.JointCount} joints");
            var dom = CpuSkin.DominantJoint(b);
            var tris = b.IndicesCcw;
            var hand = Select(tris, v => ForearmOrHand(rig.JointIds[dom[v]]));
            var arm = Select(tris, v => AnyArm(rig.JointIds[dom[v]]));
            var thigh = Select(tris, v => Thigh(rig.JointIds[dom[v]]));
            Assert.True(hand.Length > 0, $"{label}: no base triangle is the hand or forearm (joints {string.Join(", ", rig.JointIds.Where(AnyArm))})");
            var hanging = new List<(string Id, BodyArrays A)>();
            var hugging = new List<(string Id, BodyArrays A)>();
            foreach (var m in meshes)
            {
                if (m.Piece.EquipSlot != Chest || m.Instance is not { } inst || m.Lods.Length == 0 || m.Lods[0] is not { } a || a.IndicesCcw.Length == 0) continue;
                if (ShippedArmourBench.RouteOf(inst, c.Config, out _) is { Path: "echo" }) hanging.Add((m.Piece.PieceId, a));
                else hugging.Add((m.Piece.PieceId, a));
            }
            // Each hanging piece's skinned surface and its tree, rebuilt only when the pose actually moves the piece: a
            // skirt or a lame rides the hips and legs, which the arm splay leaves where they were, so the clears-at scan
            // reuses one tree at every step (an exact reuse: positions and normals compared, never assumed equal).
            var cache = new (Vector3[] P, Vector3[] N, TriBvh Bvh)?[hanging.Count];
            TriBvh Piece(int k, Transform3D[] skin)
            {
                var (pp, pn) = CpuSkin.Apply(hanging[k].A, skin);
                if (cache[k] is { } prev && prev.P.AsSpan().SequenceEqual(pp) && prev.N.AsSpan().SequenceEqual(pn)) return prev.Bvh;
                var bvh = new TriBvh(pp, pn, hanging[k].A.IndicesCcw);
                cache[k] = (pp, pn, bvh);
                return bvh;
            }
            // The hand and forearm's crossings with hanging piece k at a pose, both ways; with firstOnly it stops at the
            // first crossing found, which is all the clears-at scan asks. Boxes that do not meet cannot cross (a crossing
            // point lies on both surfaces), so they read 0 without a ray.
            int HandInto(int k, Transform3D[] skin, Vector3[] bp, TriBvh handBvh, bool firstOnly)
            {
                var pieceBvh = Piece(k, skin);
                if (!handBvh.BoxesOverlap(pieceBvh, 1e-4f)) return 0;
                var n = Crossings(bp, hand, pieceBvh, firstOnly);
                return firstOnly && n > 0 ? n : n + Crossings(cache[k]!.Value.P, hanging[k].A.IndicesCcw, handBvh, firstOnly);
            }
            // S2.FX-6-fix (rv-S2.FX-6 finding 5): the thigh's crossings with hanging piece k, the same both-ways rule
            // HandInto reads for the hand, over the same cached piece tree (never rebuilt for the leg's own sake).
            int ThighInto(int k, Transform3D[] skin, Vector3[] tp, TriBvh thighBvh)
            {
                var pieceBvh = Piece(k, skin);
                if (!thighBvh.BoxesOverlap(pieceBvh, 1e-4f)) return 0;
                return Crossings(tp, thigh, pieceBvh) + Crossings(cache[k]!.Value.P, hanging[k].A.IndicesCcw, thighBvh);
            }
            RestReading Read(float splay, bool withHugging)
            {
                var pose = world.Rest(look.Race, look.Build, look.Head, splay, look.WingOutDeg, look.WingBackDeg, 0f);
                var (bp, bn) = CpuSkin.Apply(b, pose.Skin);
                var handBvh = new TriBvh(bp, bn, hand);
                var hang = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var k = 0; k < hanging.Count; k++)
                    hang[hanging[k].Id] = hang.GetValueOrDefault(hanging[k].Id) + HandInto(k, pose.Skin, bp, handBvh, firstOnly: false);
                var hug = new Dictionary<string, int>(StringComparer.Ordinal);
                // S2.FX-6-fix (rv-S2.FX-6 finding 5; the row's own done-when): the thigh's crossings into each hanging
                // chest piece, read only on the full report pass (withHugging, the atLook reading), never on the
                // cheaper plant reading, the same scoping EveryLayeredChestSplaysTheArmsByItsWeight's hugging read uses.
                var legs = new Dictionary<string, int>(StringComparer.Ordinal);
                if (withHugging)
                {
                    var armBvh = new TriBvh(bp, bn, arm);
                    foreach (var (id, a) in hugging)
                    {
                        var (pp, pn) = CpuSkin.Apply(a, pose.Skin);
                        hug[id] = hug.GetValueOrDefault(id) + Crossings(bp, arm, new TriBvh(pp, pn, a.IndicesCcw)) + Crossings(pp, a.IndicesCcw, armBvh);
                    }
                    if (thigh.Length > 0)
                    {
                        var thighBvh = new TriBvh(bp, bn, thigh);
                        for (var k = 0; k < hanging.Count; k++)
                            legs[hanging[k].Id] = legs.GetValueOrDefault(hanging[k].Id) + ThighInto(k, pose.Skin, bp, thighBvh);
                    }
                }
                return new RestReading(label, splay,
                                       hang.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)).ToList(),
                                       hug.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)).ToList(), null)
                       { Legs = legs.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)).ToList() };
            }
            var atLook = Read(look.ArmSplayDeg, withHugging: true);
            float? clears = null;
            if (atLook.Hanging.Sum(h => h.Crossings) > 0)
                for (var s = MathF.Floor(look.ArmSplayDeg) + 1f; s <= (float)PeopleShipped.Catalog.Value.BindSplayDeg; s += 1f)
                {
                    var at = world.Rest(look.Race, look.Build, look.Head, s, look.WingOutDeg, look.WingBackDeg, 0f);
                    var (sp, sn) = CpuSkin.Apply(b, at.Skin);
                    var sHand = new TriBvh(sp, sn, hand);
                    var any = false;
                    for (var k = 0; k < hanging.Count && !any; k++) any = HandInto(k, at.Skin, sp, sHand, firstOnly: true) > 0;
                    if (!any) { clears = s; break; }
                }
            return (atLook with { ClearsAt = clears }, Read(plantSplay, withHugging: false));
        }
        catch (Exception e)
        {
            var failed = new RestReading(label, float.NaN, [], [], $"{e.GetType().Name}: {e.Message}");
            return (failed, failed);
        }
    }

    /// <summary>The triangles (three indices each) all three of whose vertices pass <paramref name="keep"/>.</summary>
    private static int[] Select(int[] tris, Func<int, bool> keep)
    {
        var list = new List<int>();
        for (var i = 0; i + 2 < tris.Length; i += 3)
            if (keep(tris[i]) && keep(tris[i + 1]) && keep(tris[i + 2])) { list.Add(tris[i]); list.Add(tris[i + 1]); list.Add(tris[i + 2]); }
        return list.ToArray();
    }

    /// <summary>How many distinct edges of the triangles <paramref name="tris"/> (over <paramref name="p"/>) pierce a
    /// triangle of <paramref name="into"/> strictly between their two ends (a shared end point or a touch at an end is not
    /// a pass). Each edge is read once, whichever of its two triangles names it. With <paramref name="firstOnly"/> it stops
    /// at the first such edge and returns 1, for a reading that only asks whether any crosses.</summary>
    private static int Crossings(Vector3[] p, int[] tris, TriBvh into, bool firstOnly = false)
    {
        if (tris.Length == 0 || into.Empty) return 0;
        var seen = new HashSet<long>();
        var hits = new List<TriBvh.Hit>();
        var n = 0;
        for (var i = 0; i + 2 < tris.Length; i += 3)
            for (var k = 0; k < 3; k++)
            {
                int a = tris[i + k], b = tris[i + (k + 1) % 3];
                if (!seen.Add(a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a)) continue;
                var d = p[b] - p[a];
                var len = d.Length();
                if (len < 1e-7f) continue;
                hits.Clear();
                into.Hits(p[a], d / len, hits);
                if (!hits.Any(h => h.T > 1e-6f && h.T < len - 1e-6f)) continue;
                n++;
                if (firstOnly) return n;
            }
        return n;
    }

    /// <summary>
    /// THE RULE ON A PLANTED ROW (G4; red-able by construction): the shipped files with the light chest's
    /// <c>armSplayDeg</c> taken out. Composing it must say so, naming the outfit, and pose the arms at the unclad
    /// figure's splay, never at 0. Red before row FX-5: the compose said nothing and the arms stood at 0.
    /// </summary>
    [Fact]
    public void AChestWithNoSplayIsSaidAndNeverPinsTheArmsAtZero()
    {
        var shipped = Path.Combine(Env.Root, "Definitions.JSON");
        var chestFile = Path.Combine(shipped, GearLayersConfig.OutfitsPrefix + "chest.json");
        var planted = JsonNode.Parse(File.ReadAllText(chestFile))!.AsObject();
        ((JsonObject)planted["outfits"]![Chest]!["light"]!).Remove("armSplayDeg");
        var root = Path.Combine(Path.GetTempPath(), "fx5-plant-" + Guid.NewGuid().ToString("N"));
        var defs = Path.Combine(root, "Definitions.JSON");
        Directory.CreateDirectory(defs);
        GearLayersConfig cfg;
        IReadOnlyList<string> loadNotices;
        try
        {
            foreach (var f in Directory.GetFiles(shipped, GearLayersConfig.OutfitsPrefix + "*.json").Concat(Directory.GetFiles(shipped, GearLayersConfig.FitPrefix + "*.json")))
                File.Copy(f, Path.Combine(defs, Path.GetFileName(f)));
            File.Copy(Path.Combine(shipped, GearLayersConfig.LayersFile), Path.Combine(defs, GearLayersConfig.LayersFile));
            File.WriteAllText(Path.Combine(defs, Path.GetFileName(chestFile)), planted.ToJsonString());
            var (config, warning, notices) = GearLayersConfig.Load(root);
            Assert.True(config is not null, $"the planted layered config did not load: {warning}");
            cfg = config!;
            loadNotices = notices;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
        foreach (var n in loadNotices) _out.WriteLine($"[fx5] plant load notice: {n}");
        var (catalog, _) = GearLayersCatalog.Create(cfg, PeopleShipped.Catalog.Value, LayeredBench.Details.Value, PeopleShipped.Context.Value.Gear);
        Assert.Null(catalog.Config.Outfits[Chest]["light"].ArmSplayDeg);
        foreach (var race in new[] { KitCatalog.Planoman, "arval" })
        {
            var look = ShippedArmourBench.Compose(catalog, Chest, "light", 1, race);
            var bare = Bare(catalog, race);
            var said = look.Notices.Where(n => n.Contains("armSplayDeg", StringComparison.Ordinal)).ToList();
            foreach (var n in said) _out.WriteLine($"[fx5] plant {race} compose notice: {n}");
            _out.WriteLine($"[fx5] plant {race}: splay {look.ArmSplayDeg:0.###} (unclad {bare:0.###})");
            Assert.Contains(said, n => n.Contains("chestplate.light", StringComparison.Ordinal));
            Assert.Equal(bare, look.ArmSplayDeg);
        }
    }
}
