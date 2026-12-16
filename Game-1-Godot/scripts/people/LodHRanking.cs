namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.9; D178): no Godot type at all, no clock, no RNG; linked into both visual
// test projects by the scripts/people/*.cs wildcard, so T100's residency half tests it on fixture people with no engine.
// F1c froze the signature; F2f filled the ranking, the pump order and the upload gate, and PeopleLibrary's pump obeys them
// (spec 14.1.3.1).

/// <summary>
/// LOD-H BY PRIORITY (D178, spec 5.12.9; RV4R-22): which people hold the close level. The player always; then the
/// nearest <c>hResident - 1</c> people within <c>hTiles</c>, ranked by distance with hysteresis: a person enters the
/// ranking at the enter distance and leaves at the leave distance, and a ranked person keeps its slot until another is
/// the steal margin nearer. People beyond the rank stay at LOD0, so a market of twenty within 6 tiles never holds more
/// than 8 LOD-H looks ("8, pinned while in range" broke in a market, fact 172).
///
/// WHY A CLASS OF ITS OWN. The ranking is the one stateful rule of the detail levels (hysteresis needs last frame's
/// ranks), and the pump order is the one ordering rule; both are pure functions of their inputs and that state, so a
/// fixture can drive twenty people through a market and type the result (T100), and PeopleLibrary only feeds it
/// distances and obeys it.
/// </summary>
public sealed class LodHRanking
{
    /// <summary>At most this many LOD-H meshes are uploaded per frame (D178), so a crowd turning round never stalls one
    /// frame with a dozen uploads.</summary>
    public const int MaxLodHUploadsPerFrame = 1;

    /// <summary>One person in range this frame: a stable id (the person's look owner, never an object hash), the
    /// distance in tiles from the camera's subject, and whether it is the local player (who always ranks first).</summary>
    public readonly record struct Candidate(long Id, float DistanceTiles, bool IsPlayer);

    /// <summary>
    /// One pending mesh request of the people pump: its cache key, whether it is a LOD-H request (else LOD0), the rank of
    /// its person (0 the player; meaningful for LOD-H only) and its arrival sequence (the tie-break, so the order is total
    /// and deterministic).
    /// </summary>
    public readonly record struct PumpRequest(ulong Key, bool LodH, int Rank, long Seq);

    /// <summary>The slots, the player's included (<c>levels.hResident</c>, 8 shipped).</summary>
    public int Resident { get; }
    /// <summary>A person within this distance may enter the ranking (<c>levels.hTiles</c>, 6 shipped).</summary>
    public float EnterTiles { get; }
    /// <summary>A ranked person leaves beyond this distance (<c>levels.hLeaveTiles</c>, 7 shipped).</summary>
    public float LeaveTiles { get; }
    /// <summary>A newcomer takes a ranked person's slot only when this much nearer (<c>levels.hStealTiles</c>, 0.5
    /// shipped).</summary>
    public float StealMarginTiles { get; }

    /// <summary>
    /// A ranking with no one in it yet. All four numbers come from gear-details.json's <c>levels</c> (<c>hResident</c>,
    /// <c>hTiles</c>, <c>hLeaveTiles</c>, <c>hStealTiles</c>; RF's review, API.md section 9 item 11), so the caller
    /// passes <c>cfg.Levels</c> through and writes no number of its own.
    /// Inconsistent numbers throw: a leave distance inside the enter distance would rank and drop a person every frame.
    /// </summary>
    public LodHRanking(int resident, float enterTiles, float leaveTiles, float stealMarginTiles)
    {
        if (resident < 1) throw new ArgumentOutOfRangeException(nameof(resident), resident, "the player always holds one slot");
        if (!(enterTiles > 0f)) throw new ArgumentOutOfRangeException(nameof(enterTiles), enterTiles, "must be positive");
        if (!(leaveTiles >= enterTiles)) throw new ArgumentOutOfRangeException(nameof(leaveTiles), leaveTiles, "must be at least the enter distance");
        if (!(stealMarginTiles >= 0f)) throw new ArgumentOutOfRangeException(nameof(stealMarginTiles), stealMarginTiles, "must not be negative");
        Resident = resident;
        EnterTiles = enterTiles;
        LeaveTiles = leaveTiles;
        StealMarginTiles = stealMarginTiles;
    }

    /// <summary>
    /// This frame's ranking from this frame's candidates and the last frame's ranking: the ids holding LOD-H, the player
    /// first, then by distance (ties by id). At most <see cref="Resident"/>. Deterministic: the same candidate sequence
    /// gives the same rankings in every process.
    /// </summary>
    public IReadOnlyList<long> Update(IReadOnlyList<Candidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        // One frame's candidates, validated before anything moves: a duplicate id or a second local player is a caller's
        // defect (two bodies reporting one owner, or a split-screen this game does not have), and ranking it would hand one
        // person two slots or give the player's slot to whichever came first. Both throw, so the defect is named where it
        // is made instead of showing as a look that flickers between levels.
        var byId = new Dictionary<long, Candidate>(candidates.Count);
        Candidate? player = null;
        foreach (var c in candidates)
        {
            if (!byId.TryAdd(c.Id, c))
                throw new ArgumentException($"person {c.Id} is a candidate twice in one frame", nameof(candidates));
            if (!c.IsPlayer) continue;
            if (player is not null)
                throw new ArgumentException($"two local players ({player.Value.Id} and {c.Id}) in one frame", nameof(candidates));
            player = c;
        }

        // INCUMBENTS: last frame's ranked people who are still here and still inside the LEAVE distance. They keep their
        // slots without competing again; that is the hysteresis (a person standing at 6.2 tiles, ranked when they came
        // to 5.9, does not drop at 6.01 and come back at 5.99 every other frame). The player's slot is not among them:
        // it is reserved below, so a villager can never hold it (D178: "the player, plus the nearest hResident - 1").
        var slots = Resident - 1;
        var incumbents = new List<Candidate>(slots);
        foreach (var id in _ranked)
            if (byId.TryGetValue(id, out var c) && !c.IsPlayer && c.DistanceTiles <= LeaveTiles) incumbents.Add(c);

        // CHALLENGERS: everyone else inside the ENTER distance, nearest first (ties by id, so the order is total and two
        // processes agree). A NaN distance fails both comparisons, so a body with no position never ranks rather than
        // ranking at a made-up distance.
        var held = new HashSet<long>(incumbents.Select(c => c.Id));
        var challengers = candidates.Where(c => !c.IsPlayer && !held.Contains(c.Id) && c.DistanceTiles <= EnterTiles)
                                    .OrderBy(c => c.DistanceTiles).ThenBy(c => c.Id).ToList();

        // Free slots go to the nearest challengers first; only then may a challenger take an occupied slot, and only
        // when it is the steal margin nearer than the FARTHEST incumbent (strictly, so two people at one distance never
        // trade a slot back and forth). Each steal compares the nearest remaining challenger with the farthest remaining
        // holder, so the loop stops at the first pair that does not qualify: every later challenger is farther and every
        // earlier-kept holder nearer.
        var next = 0;
        while (incumbents.Count < slots && next < challengers.Count) incumbents.Add(challengers[next++]);
        while (next < challengers.Count && incumbents.Count > 0)
        {
            var farthest = 0;
            for (var i = 1; i < incumbents.Count; i++)
                if (Farther(incumbents[i], incumbents[farthest])) farthest = i;
            var c = challengers[next];
            if (!(c.DistanceTiles + StealMarginTiles < incumbents[farthest].DistanceTiles)) break;
            incumbents[farthest] = c;
            next++;
        }

        // The ranking: the player first, then the held villagers by distance (ties by id). The order is the rank the pump
        // reads (PumpRequest.Rank), so the nearest villager's close level is built first after the player's.
        incumbents.Sort((a, b) => Farther(a, b) ? 1 : Farther(b, a) ? -1 : 0);
        var ranking = new List<long>(incumbents.Count + 1);
        if (player is { } p) ranking.Add(p.Id);
        foreach (var c in incumbents) ranking.Add(c.Id);
        _ranked = ranking;
        return ranking;
    }

    /// <summary>The ranking the last <see cref="Update"/> returned (empty before the first): the ids holding LOD-H now.</summary>
    public IReadOnlyList<long> Current => _ranked;

    /// <summary>Whether <paramref name="id"/> held a LOD-H slot in the last <see cref="Update"/>.</summary>
    public bool Holds(long id) => _ranked.Contains(id);

    /// <summary>The rank of <paramref name="id"/> in the last <see cref="Update"/> (0 the player, when present), or -1 when
    /// it holds no slot.</summary>
    public int RankOf(long id)
    {
        for (var i = 0; i < _ranked.Count; i++) if (_ranked[i] == id) return i;
        return -1;
    }

    // Last frame's ranking. A list, not a set: at most Resident (8) entries, read in rank order.
    private IReadOnlyList<long> _ranked = Array.Empty<long>();

    // Distance first, then id: the one total order of the ranking.
    private static bool Farther(Candidate a, Candidate b)
        => a.DistanceTiles > b.DistanceTiles || (a.DistanceTiles == b.DistanceTiles && a.Id > b.Id);

    /// <summary>
    /// The pump's order (D178): every LOD0 request before any LOD-H request (a live body's LOD0 look is what it draws
    /// meanwhile, fact 172), LOD0 by arrival, LOD-H by rank then arrival. The caller uploads at most
    /// <see cref="MaxLodHUploadsPerFrame"/> LOD-H meshes per frame from the front of this order.
    /// </summary>
    public static IReadOnlyList<PumpRequest> PumpOrder(IReadOnlyList<PumpRequest> pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        var order = pending.ToList();
        order.Sort(ComparePump);
        return order;
    }

    /// <summary>
    /// The one order of the people pump (D178), as a comparison: a LOD0 request before every LOD-H request; LOD0 requests
    /// by arrival; LOD-H requests by rank, then arrival; then the cache key. The key is total (two requests never compare
    /// equal unless they are the same request), so the order is the same in every process whatever order the requests
    /// arrived in, and PeopleLibrary's pump, which picks the least pending request by this comparison one job at a time,
    /// runs exactly the order <see cref="PumpOrder"/> lists.
    /// </summary>
    public static int ComparePump(PumpRequest a, PumpRequest b)
    {
        var c = a.LodH.CompareTo(b.LodH);                                  // false (LOD0) first
        if (c != 0) return c;
        if (a.LodH && (c = a.Rank.CompareTo(b.Rank)) != 0) return c;      // the player's close level, then the nearest
        if ((c = a.Seq.CompareTo(b.Seq)) != 0) return c;
        return a.Key.CompareTo(b.Key);
    }

    /// <summary>
    /// THE UPLOAD GATE (D178): at most <see cref="MaxLodHUploadsPerFrame"/> LOD-H meshes reach the RenderingServer per
    /// frame. A LOD-H look is 2.5-4 times a LOD0 look (probe 7: 53,488 vertices on the heaviest legacy stack), and a crowd
    /// that turns round as the camera does would otherwise hand the main thread a dozen of them in one frame. LOD0 uploads
    /// never pass through it: a live body's LOD0 look is what it draws until then (fact 172), so it is never held back.
    /// The frame number is the caller's (the engine's process frame in the game, a counter in a test), so the gate reads
    /// no clock.
    /// </summary>
    public sealed class UploadGate
    {
        private long _frame = long.MinValue;
        private int _taken;

        /// <summary>True when one more LOD-H upload fits in <paramref name="frame"/>, counting it; false when the frame's
        /// allowance is spent (the caller keeps drawing LOD0 and asks again next frame).</summary>
        public bool TryTake(long frame)
        {
            if (frame != _frame) { _frame = frame; _taken = 0; }
            if (_taken >= MaxLodHUploadsPerFrame) return false;
            _taken++;
            return true;
        }
    }
}
