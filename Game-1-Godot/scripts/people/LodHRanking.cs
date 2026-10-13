namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.9; D178): no Godot type at all, no clock, no RNG; linked into both visual
// test projects by the scripts/people/*.cs wildcard, so T100's residency half tests it on fixture people with no engine.
// F1c froze the signature; F2f fills the ranking and PeopleLibrary's pump calls it (spec 14.1.3.1).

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
    /// <summary>A ranked person leaves beyond this distance (7 in spec 5.12.9: <c>hTiles</c> + 1).</summary>
    public float LeaveTiles { get; }
    /// <summary>A newcomer takes a ranked person's slot only when this much nearer (0.5 tiles in spec 5.12.9).</summary>
    public float StealMarginTiles { get; }

    /// <summary>
    /// A ranking with no one in it yet. The four numbers are the caller's: <paramref name="resident"/> and
    /// <paramref name="enterTiles"/> from gear-details.json's <c>levels</c>; the leave distance and the steal margin are
    /// spec 5.12.9's 7 and 0.5 tiles, which the <c>levels</c> block does not carry (recorded in F1c's API.md for RF).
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
        => throw new NotImplementedException("LodHRanking.Update is F2f's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>
    /// The pump's order (D178): every LOD0 request before any LOD-H request (a live body's LOD0 look is what it draws
    /// meanwhile, fact 172), LOD0 by arrival, LOD-H by rank then arrival. The caller uploads at most
    /// <see cref="MaxLodHUploadsPerFrame"/> LOD-H meshes per frame from the front of this order.
    /// </summary>
    public static IReadOnlyList<PumpRequest> PumpOrder(IReadOnlyList<PumpRequest> pending)
        => throw new NotImplementedException("LodHRanking.PumpOrder is F2f's (people spec 14.1.3.1); F1c froze its signature");
}
