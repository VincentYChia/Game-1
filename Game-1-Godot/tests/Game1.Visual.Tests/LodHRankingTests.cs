using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// LOD-H BY PRIORITY, T100's residency half (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.9, D178, RV4R-22; task F2f). The crowd half
/// (the T10 settlement scene's <c>[people-stress] resident lodh=</c> line) is I6's.
///
/// The close level (LOD-H, cell / 2) is 2.5-4 times a LOD0 look, so it is held by priority, never by everyone in range: the
/// local player, then the nearest <c>hResident - 1</c> people within <c>hTiles</c>, with hysteresis (enter at 6 tiles,
/// leave at 7, and a holder keeps its slot until another is 0.5 tiles nearer). These cases drive
/// <see cref="LodHRanking"/> with fixture people, no engine, and type:
///   * a market of twenty within 6 tiles ranks at most 8 (the player and the 7 nearest), in rank order;
///   * the enter and leave distances and the steal margin each hold, and a person pacing across the enter line does not
///     churn the ranking;
///   * the player's slot is reserved (a villager never takes it, even with no player in the frame);
///   * the ranking is a pure function of the candidates and last frame's ranking (input order never matters);
///   * the pump drains every LOD0 request before any LOD-H request, LOD-H by rank, and at most one LOD-H upload is made
///     per frame;
///   * a caller's defect (a duplicate id, two players, inconsistent numbers) throws instead of ranking.
///
/// Mutations that turn this file red (each run in F2f, see its records): no reserved player slot (count 9 in
/// AMarketOfTwentyRanksThePlayerAndTheSevenNearest); leave at the enter distance
/// (TheEnterDistanceAdmitsAndTheLeaveDistanceIsTheHysteresis, APersonPacingAcrossTheEnterLineDoesNotChurn); a steal with no
/// margin (AHolderKeepsItsSlotUntilANewcomerIsTheMarginNearer); PumpOrder by arrival alone (ThePumpDrainsLod0BeforeAnyLodH);
/// an upload gate of two per frame (AtMostOneLodHUploadPerFrame).
/// </summary>
public class LodHRankingTests
{
    // The shipped levels (gear-details.json `levels`: hResident 8, hTiles 6, hLeaveTiles 7, hStealTiles 0.5). Typed here
    // as the numbers the spec states (5.12.9), so a ranking that drifted from them fails here even before F2a's file is
    // read by the game.
    private static LodHRanking Shipped() => new(resident: 8, enterTiles: 6f, leaveTiles: 7f, stealMarginTiles: 0.5f);

    private static LodHRanking.Candidate Npc(long id, float d) => new(id, d, IsPlayer: false);
    private static LodHRanking.Candidate Player(float d = 0f) => new(0, d, IsPlayer: true);

    [Fact]
    public void AMarketOfTwentyRanksThePlayerAndTheSevenNearest()
    {
        var r = Shipped();
        // Twenty villagers, all within 6 tiles, listed farthest first so the input order is not the answer.
        var people = new List<LodHRanking.Candidate> { Player() };
        for (var i = 20; i >= 1; i--) people.Add(Npc(i, 0.25f * i));
        var ranking = r.Update(people);
        Assert.Equal(new long[] { 0, 1, 2, 3, 4, 5, 6, 7 }, ranking);
        Assert.Equal(ranking, r.Current);
        Assert.Equal(0, r.RankOf(0));
        Assert.Equal(7, r.RankOf(7));
        Assert.Equal(-1, r.RankOf(8));
        Assert.True(r.Holds(7));
        Assert.False(r.Holds(20));
    }

    [Fact]
    public void ThePlayerAlwaysRanksAndItsSlotIsReserved()
    {
        var r = Shipped();
        // The player ranks first at any distance (it is the camera's subject; a third-person orbit puts it a few tiles out).
        var withPlayer = r.Update(new[] { Npc(5, 1f), Player(3.5f) });
        Assert.Equal(new long[] { 0, 5 }, withPlayer);
        // With no player in the frame (PeopleLab, a cutscene), the villagers still get only hResident - 1 slots: the
        // budget the crowd may hold never depends on whether the player happens to be drawn.
        var crowd = Enumerable.Range(1, 12).Select(i => Npc(i, i * 0.4f)).ToList();
        var noPlayer = Shipped().Update(crowd);
        Assert.Equal(7, noPlayer.Count);
        Assert.DoesNotContain(0L, noPlayer);
    }

    [Fact]
    public void TheEnterDistanceAdmitsAndTheLeaveDistanceIsTheHysteresis()
    {
        var r = Shipped();
        Assert.Empty(r.Update(new[] { Npc(9, 6.5f) }));               // outside the enter distance: never admitted
        Assert.Equal(new long[] { 9 }, r.Update(new[] { Npc(9, 6.0f) }));   // at it: admitted (inclusive)
        Assert.Equal(new long[] { 9 }, r.Update(new[] { Npc(9, 6.9f) }));   // past enter, inside leave: kept
        Assert.Equal(new long[] { 9 }, r.Update(new[] { Npc(9, 7.0f) }));   // at leave: kept (inclusive)
        Assert.Empty(r.Update(new[] { Npc(9, 7.01f) }));                    // past leave: dropped
        Assert.Empty(r.Update(new[] { Npc(9, 6.5f) }));                     // back inside leave, outside enter: not re-admitted
        Assert.Empty(r.Update(Array.Empty<LodHRanking.Candidate>()));       // nobody: empty, never stale
    }

    [Fact]
    public void APersonPacingAcrossTheEnterLineDoesNotChurn()
    {
        // A villager walking back and forth across 6 tiles (5.7 to 6.3) is admitted once and then held for the whole walk;
        // without the leave distance it would be dropped and re-admitted on every crossing, re-uploading its close level.
        var r = Shipped();
        var changes = 0;
        var held = false;
        for (var frame = 0; frame < 200; frame++)
        {
            var d = 6f + 0.3f * (frame % 20 < 10 ? (frame % 10) / 9f * 2f - 1f : 1f - (frame % 10) / 9f * 2f);
            var now = r.Update(new[] { Player(), Npc(3, d) }).Contains(3);
            if (now != held) changes++;
            held = now;
        }
        Assert.Equal(1, changes);
        Assert.True(held);
    }

    [Fact]
    public void AHolderKeepsItsSlotUntilANewcomerIsTheMarginNearer()
    {
        var r = Shipped();
        // Seven villagers fill the seven villager slots, the farthest at 5.0 tiles.
        var holders = Enumerable.Range(1, 7).Select(i => Npc(i, 4.0f + i / 7f)).ToList();
        var full = r.Update(holders.Prepend(Player()).ToList());
        Assert.Equal(8, full.Count);
        Assert.Contains(7L, full);                                           // id 7 at 5.0 tiles
        // A newcomer 0.4 tiles nearer than the farthest holder (4.6 against 5.0) is not enough: no steal.
        var near = r.Update(holders.Prepend(Player()).Append(Npc(50, 4.6f)).ToList());
        Assert.Contains(7L, near);
        Assert.DoesNotContain(50L, near);
        // Exactly the margin nearer (4.5 against 5.0) is still not enough: the comparison is strict, so two people at
        // margin-equal distances never trade a slot back and forth.
        var equal = r.Update(holders.Prepend(Player()).Append(Npc(50, 4.5f)).ToList());
        Assert.DoesNotContain(50L, equal);
        // 0.6 tiles nearer (4.4 against 5.0) steals the FARTHEST holder's slot, and only that one.
        var stolen = r.Update(holders.Prepend(Player()).Append(Npc(50, 4.4f)).ToList());
        Assert.Equal(8, stolen.Count);
        Assert.Contains(50L, stolen);
        Assert.DoesNotContain(7L, stolen);
        Assert.Contains(6L, stolen);
        // And the newcomer now holds it the same way: the old holder must come the margin nearer to win it back.
        var back = r.Update(holders.Prepend(Player()).Append(Npc(50, 4.4f)).Select(c => c.Id == 7 ? Npc(7, 4.0f) : c).ToList());
        Assert.Contains(7L, back);                                           // 4.0 + 0.5 < the farthest holder now (6 at 4.857)
        Assert.Equal(8, back.Count);
    }

    [Fact]
    public void TheRankingIsAPureFunctionOfItsInputs()
    {
        // The same frames in a shuffled candidate order give the same rankings, frame by frame, and so does a second
        // ranking object fed the same frames (no hidden seed, no clock, no hash-ordered set).
        IEnumerable<List<LodHRanking.Candidate>> Frames()
        {
            for (var f = 0; f < 120; f++)
            {
                var list = new List<LodHRanking.Candidate> { Player() };
                for (var id = 1; id <= 20; id++)
                {
                    // Twenty people circling the player at different radii and speeds: a deterministic market.
                    var phase = (f * (id % 5 + 1) + id * 37) % 360;
                    var radius = 2f + (id % 7) * 0.9f + 0.6f * MathF.Cos(phase * MathF.PI / 180f);
                    list.Add(Npc(id, radius));
                }
                yield return list;
            }
        }
        var a = Shipped();
        var b = Shipped();
        foreach (var frame in Frames())
        {
            var shuffled = frame.OrderBy(c => (c.Id * 7919) % 23).ToList();
            var ra = a.Update(frame);
            var rb = b.Update(shuffled);
            Assert.Equal(ra, rb);
            Assert.True(ra.Count <= 8);
            Assert.Equal(0, ra[0]);
            // Every holder is within the leave distance, and every villager within the enter distance that holds no slot
            // is no nearer than the farthest holder minus the margin (otherwise it would have stolen).
            var holders = frame.Where(c => ra.Contains(c.Id) && !c.IsPlayer).ToList();
            Assert.All(holders, h => Assert.True(h.DistanceTiles <= 7f));
            var waiting = frame.Where(c => !c.IsPlayer && !ra.Contains(c.Id) && c.DistanceTiles <= 6f).ToList();
            if (holders.Count == 7)
            {
                var farthest = holders.Max(h => h.DistanceTiles);
                Assert.All(waiting, c => Assert.False(c.DistanceTiles + 0.5f < farthest));
            }
            else
            {
                Assert.Empty(waiting);                                // a free slot is never left while someone waits
            }
        }
    }

    [Fact]
    public void ThePumpDrainsLod0BeforeAnyLodH()
    {
        // Requests arriving interleaved: LOD-H for ranks 3, 0 and 1, and three LOD0 looks, one of them arriving last.
        var pending = new[]
        {
            new LodHRanking.PumpRequest(Key: 0xA, LodH: true, Rank: 3, Seq: 1),
            new LodHRanking.PumpRequest(Key: 0xB, LodH: false, Rank: 0, Seq: 2),
            new LodHRanking.PumpRequest(Key: 0xC, LodH: true, Rank: 0, Seq: 3),
            new LodHRanking.PumpRequest(Key: 0xD, LodH: false, Rank: 0, Seq: 4),
            new LodHRanking.PumpRequest(Key: 0xE, LodH: true, Rank: 1, Seq: 5),
            new LodHRanking.PumpRequest(Key: 0xF, LodH: false, Rank: 0, Seq: 6),
        };
        var order = LodHRanking.PumpOrder(pending).Select(r => r.Key).ToArray();
        Assert.Equal(new ulong[] { 0xB, 0xD, 0xF, 0xC, 0xE, 0xA }, order);
        // Whatever order the list arrives in, the same order comes out (the key is total).
        Assert.Equal(order, LodHRanking.PumpOrder(pending.Reverse().ToArray()).Select(r => r.Key).ToArray());

        // A fixture pump, frame by frame, the way PeopleLibrary's runs: each frame new requests arrive, the pump runs
        // jobs in ComparePump order, every LOD0 job of the frame and at most one LOD-H upload (UploadGate). No LOD-H
        // job may run while a LOD0 job is pending, and a frame never uploads two LOD-H meshes.
        var queue = new List<LodHRanking.PumpRequest>();
        var gate = new LodHRanking.UploadGate();
        var seq = 0L;
        var lodHDone = 0;
        for (var frame = 0L; frame < 40; frame++)
        {
            // Two LOD-H requests (ranks cycling) and, every third frame, a burst of three LOD0 requests.
            queue.Add(new LodHRanking.PumpRequest((ulong)seq, true, (int)(seq % 8), seq++));
            queue.Add(new LodHRanking.PumpRequest((ulong)seq, true, (int)(seq % 8), seq++));
            if (frame % 3 == 0)
                for (var i = 0; i < 3; i++) queue.Add(new LodHRanking.PumpRequest((ulong)seq, false, 0, seq++));
            var uploadedThisFrame = 0;
            while (queue.Count > 0)
            {
                queue.Sort(LodHRanking.ComparePump);
                var next = queue[0];
                if (next.LodH)
                {
                    Assert.DoesNotContain(queue, r => !r.LodH);
                    if (!gate.TryTake(frame)) break;            // the frame's allowance is spent: LOD0 is still drawn
                    uploadedThisFrame++;
                    lodHDone++;
                }
                queue.RemoveAt(0);
            }
            Assert.DoesNotContain(queue, r => !r.LodH);         // every LOD0 request of the frame was drained
            Assert.True(uploadedThisFrame <= LodHRanking.MaxLodHUploadsPerFrame);
        }
        Assert.Equal(40, lodHDone);                              // one per frame, every frame (the gate never starves)
    }

    [Fact]
    public void AtMostOneLodHUploadPerFrame()
    {
        Assert.Equal(1, LodHRanking.MaxLodHUploadsPerFrame);
        var gate = new LodHRanking.UploadGate();
        Assert.True(gate.TryTake(10));
        Assert.False(gate.TryTake(10));
        Assert.False(gate.TryTake(10));
        Assert.True(gate.TryTake(11));                           // a new frame, a new allowance
        Assert.False(gate.TryTake(11));
        Assert.True(gate.TryTake(9));                            // any other frame number resets (a counter, not a clock)
    }

    [Fact]
    public void ACallersDefectThrowsInsteadOfRanking()
    {
        var r = Shipped();
        var before = r.Update(new[] { Player(), Npc(4, 1f) });
        Assert.Throws<ArgumentException>(() => r.Update(new[] { Npc(4, 1f), Npc(4, 2f) }));
        Assert.Throws<ArgumentException>(() => r.Update(new[] { Player(), new LodHRanking.Candidate(9, 1f, IsPlayer: true) }));
        Assert.Equal(before, r.Current);                          // a refused frame leaves the last ranking as it was
        Assert.Throws<ArgumentOutOfRangeException>(() => new LodHRanking(0, 6f, 7f, 0.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LodHRanking(8, 0f, 7f, 0.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LodHRanking(8, 6f, 5.9f, 0.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LodHRanking(8, 6f, 7f, -0.1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LodHRanking(8, float.NaN, 7f, 0.5f));
        // A body with no position (NaN distance) never ranks rather than ranking at a made-up distance.
        Assert.Empty(r.Update(new[] { Npc(4, float.NaN) }));
    }
}
