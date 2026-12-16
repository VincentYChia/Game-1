namespace Game1.Core.Looks;

/// <summary>
/// D87: the world's emblem table, built once per world (W5b). Faction and nation read by an emblem cut-shape on
/// a tabard (D60), and the shape a name wears is its POSITION in this table, mod the shape count:
/// the world's nation names, sorted by (Fnv1a64, then ordinal), take indices 0, 1, ...; then the distinct
/// faction.primary values of the loaded NPC definitions that are not already listed, sorted the same way, take
/// the next. With the default 5 nations and the 3 canonical factions that is exactly 8 entries, all distinct.
///
/// Why a table and not a hash: Fnv1a64 mod 8 gave two of five nations one emblem in about 80% of worlds, and
/// the bank names of fact 82 collide twice (Korsheim, Stonereach and Blackthorn on 1; Grimwald and Ironmark on
/// 6), which would put two nations under one banner (RDB-23). Sorting BY the hash keeps the assignment a
/// formula of existing data (no table to author, no per-NPC entry, D8) while making collisions impossible below
/// eight names.
/// </summary>
public sealed class EmblemTable
{
    private readonly Dictionary<string, int> _index;
    private readonly int _modulus;
    private readonly HashSet<string> _none;

    /// <summary>Every listed name in index order: nations (or whichever group npc-looks.json emblems.order names
    /// first), then the rest.</summary>
    public IReadOnlyList<string> Names { get; }

    private EmblemTable(IReadOnlyList<string> names, int modulus, HashSet<string> none)
    {
        Names = names;
        _modulus = Math.Max(1, modulus);
        _none = none;
        _index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < names.Count; i++) _index[names[i]] = i;
    }

    /// <summary>
    /// Builds the table. Names listed in emblems.none ("" and "frontier": no tabard) and duplicates are dropped
    /// before sorting; the groups follow emblems.order ("nations", then "factions"), and a name already listed by
    /// an earlier group is not listed again. Input order never matters: each group is sorted by (Fnv1a64,
    /// ordinal) before it takes its indices.
    /// </summary>
    public static EmblemTable Build(IEnumerable<string> nations, IEnumerable<string> factions, NpcLooksConfig cfg)
    {
        var none = new HashSet<string>(cfg.Emblems.None, StringComparer.Ordinal);
        var groups = new Dictionary<string, IEnumerable<string>>(StringComparer.Ordinal)
        {
            ["nations"] = nations ?? Array.Empty<string>(),
            ["factions"] = factions ?? Array.Empty<string>(),
        };
        var order = cfg.Emblems.Order.Where(groups.ContainsKey).Distinct(StringComparer.Ordinal).ToList();
        // A group the order leaves out still takes indices, after the named ones: dropping a world's nations
        // because a config forgot to list them would be a silent absence.
        foreach (var g in new[] { "nations", "factions" })
            if (!order.Contains(g)) order.Add(g);

        var names = new List<string>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in order)
        {
            var group = groups[g].Where(n => n is not null && !none.Contains(n) && !listed.Contains(n))
                                 .Distinct(StringComparer.Ordinal)
                                 .OrderBy(LookHash.Fnv1a64).ThenBy(n => n, StringComparer.Ordinal)
                                 .ToArray();
            foreach (var n in group)
            {
                names.Add(n);
                listed.Add(n);
            }
        }
        return new EmblemTable(names, cfg.Emblems.Shapes.Count, none);
    }

    /// <summary>The name's position mod the shape count (8): its emblem shape and tabard colour index. -1 for a
    /// name in emblems.none or not in the table: no tabard.</summary>
    public int IndexOf(string nationOrFaction)
    {
        if (nationOrFaction is null || _none.Contains(nationOrFaction)) return -1;
        return _index.TryGetValue(nationOrFaction, out var i) ? i % _modulus : -1;
    }
}
