using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// Row FX-3 (audit S1-030, S1-031): LEGGINGS CLOSE THE CROTCH AND BOOTS CLOSE THE TOES, judged on the DRAWN surface the
/// game builds, through its own chain (PlayerLook.For, LayeredMeshing.MeshesOf, LookAssembler.Conformal,
/// LookAssembler.Assemble) on the shipped files, for every shipped legs and feet template at T1 and T4 and for the shipped
/// items, on all five peoples.
/// <para>THE MEASURE. A base-body vertex is COVERED when a ray along its outward normal meets a gear triangle within
/// <see cref="CoverReach"/> (far above every worn stack, far below the next limb), and SEEN BARE in a view when it is not
/// covered, faces the camera and a ray toward the camera meets neither gear nor body. The views are the catalog's: front,
/// back and the two three-quarters, the camera above the figure (<see cref="EyeTiltDeg"/>). The front is read from the
/// body (the mean normal of the torso's own front), never assumed. A vertex is placed by the system's own readings
/// (ConformalBase.ReadingsOf, the readings the drawn surface is cut on), so a zone is a canonical place, the same on every
/// people.</para>
/// <para>THE ZONES. The crotch: every base vertex read on the torso below s 0.12, the leggings slot's own allowance
/// (GearLayersCatalog.SlotRegions: <c>hips:0.00-0.12</c>), split into the BAND (0 &lt;= s &lt; 0.12) and the CREASE past
/// the torso's end (s &lt; 0, the vertices the mesher gives the torso between the leg roots), and the PELVIS front the legs
/// own past their own start (a leg reading below s 0, the torso's reading if any above the band). The foot: every base vertex
/// owned by a foot blob or by a part joined to it (the toes); a part a people's fit keeps out is its own zone,
/// <c>kept</c>, reported and never gated (its keep-out passes it through by design: the Nerrus and Solteria toes).</para>
/// Deterministic: no RNG, no clock; cells in a fixed order, each built on its own thread with disjoint slots.
/// </summary>
public class LegsFeetCoverTests
{
    private readonly ITestOutputHelper _out;

    public LegsFeetCoverTests(ITestOutputHelper output) => _out = output;

    /// <summary>How far out along a base normal a gear triangle still covers the vertex (plan units): the thickest shipped
    /// stack at the hips and feet is under 0.03, the gap to the other leg at the crotch over 0.06.</summary>
    private const float CoverReach = 0.06f;

    /// <summary>The camera's height over the figure in every view, as a tilt of the view ray (the eye rigs look down).</summary>
    private const float EyeTiltDeg = 15f;

    /// <summary>The crotch band's top: the leggings slot's own allowance on the torso (hips:0.00-0.12).</summary>
    private const double CrotchTopS = 0.12;

    /// <summary>The crotch band's gate: the share of its vertices left uncovered (fixed before measuring, PROGRESS.md).</summary>
    private const double BandOpenMax = 0.05;

    /// <summary>The legs slot of the equipment and of the outfit files.</summary>
    private const string Legs = "leggings";

    /// <summary>The feet slot.</summary>
    private const string Feet = "boots";

    // ---- the chain ----------------------------------------------------------------------------------------------------

    /// <summary>One cell as the game's chain left it, meshes kept (the bench lets them go).</summary>
    internal sealed record Built(string Label, string Slot, LookRecipe Look, BaseMesh Base, IReadOnlyList<PieceMesh> Meshes, IReadOnlyList<string> Notices);

    /// <summary>The chain of <see cref="ShippedArmourBench.Run"/> (compose, mesh, conformal, assemble), meshes kept.</summary>
    internal static Built Build(GearLayersCatalog c, string slot, string label, Func<LookRecipe> compose)
    {
        var notices = new List<string>();
        var look = compose();
        var asm = new LookAssembler(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted,
                                    ShippedArmourBench.Ctx(c).Gear.SlotCodes, new ParallelOptions { MaxDegreeOfParallelism = 1 })
        { Details = LayeredBench.Details.Value, Layers = c.Config };
        var formed = LayeredMeshing.MeshesOf(look, asm, PeopleShipped.Builder.Value, PeopleShipped.Kit.Value, c, LayeredBench.Details.Value,
                                             null, notices, out _);
        var baseMesh = asm.MeshBase(PeopleShipped.Kit.Value, look.Race, look.Build, look.Head);
        var meshes = asm.Conformal(look, baseMesh, formed, PeopleShipped.Kit.Value, c, notices);
        var arrays = asm.Assemble(look, baseMesh, meshes, 0);
        if (arrays.Positions.Length == 0) throw new InvalidOperationException("LookAssembler.Assemble produced an empty mesh");
        return new Built(label, slot, look, baseMesh, meshes, notices);
    }

    /// <summary>Every cell this row judges: each shipped template of the two slots at T1 and T4, and each shipped item of
    /// the two slots (chosen by its JSON slot, never by an id), on all five peoples.</summary>
    private static readonly Lazy<IReadOnlyList<(string Slot, string Label, Func<LookRecipe> Compose)>> Jobs = new(() =>
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var jobs = new List<(string, string, Func<LookRecipe>)>();
        foreach (var slot in new[] { Legs, Feet })
        {
            if (c.Config.Outfits.TryGetValue(slot, out var rows))
                foreach (var outfit in rows.Keys.OrderBy(k => k, StringComparer.Ordinal))
                    foreach (var tier in ShippedArmourBench.Tiers)
                        foreach (var race in ShippedArmourBench.Peoples)
                            jobs.Add((slot, $"{race} T{tier} {slot}.{outfit}", () => ShippedArmourBench.Compose(c, slot, outfit, tier, race)));
            foreach (var item in ShippedItems(slot))
                foreach (var race in ShippedArmourBench.Peoples)
                {
                    var it = ShippedArmourBench.Item(item);
                    jobs.Add((slot, $"{race} {item}", () =>
                    {
                        var eq = new EquipmentManager();
                        eq.Slots[slot] = it;
                        return PlayerLook.For(eq, new PlayerLookState(null, race), ShippedArmourBench.Ctx(c));
                    }));
                }
        }
        return jobs;
    });

    /// <summary>The shipped items whose JSON slot routes to an equipment slot (the game's own two equipment files; the
    /// item JSON names legs and feet, the equipment manager leggings and boots).</summary>
    private static IReadOnlyList<string> ShippedItems(string slot)
    {
        var db = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = Path.Combine(Env.Root, "items.JSON", f);
            if (File.Exists(p)) db.LoadFromFile(p);
        }
        return db.Items.Keys.OrderBy(k => k, StringComparer.Ordinal)
                 .Where(id => db.CreateEquipmentFromId(id) is { } e && e.Slot == slot).ToList();
    }

    /// <summary>Every cell measured once per test run (the facts read the same build).</summary>
    private static readonly Lazy<IReadOnlyList<Measure>> Measures = new(() =>
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var jobs = Jobs.Value;
        var r = new Measure[jobs.Count];
        Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            var (slot, label, compose) = jobs[i];
            try { r[i] = Read(Build(c, slot, label, compose), c); }
            catch (Exception e) { r[i] = new Measure(label, slot, $"{e.GetType().Name}: {e.Message}"); }
        });
        return r;
    });

    // ---- the measure --------------------------------------------------------------------------------------------------

    /// <summary>One cell's numbers: per zone, its vertices, the uncovered ones, and the bare ones seen in each view.</summary>
    internal sealed record Measure(string Label, string Slot, string? Error)
    {
        public SortedDictionary<string, (int N, int Open)> Zones { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> Seen { get; } = new(StringComparer.Ordinal);
        public List<string> Pieces { get; } = new();
        public List<string> Empty { get; } = new();
        public List<string> Notices { get; } = new();
        /// <summary>The legs layers that stand on the torso (the crotch's own pieces), by piece id.</summary>
        public List<string> Crotch { get; } = new();

        public int SeenIn(string zone) => Seen.Where(kv => kv.Key.StartsWith(zone + " ", StringComparison.Ordinal)).Sum(kv => kv.Value);
    }

    /// <summary>The gear (and, as an occluder, the body) as triangles in plan units on a grid, for ray reads.</summary>
    internal sealed class Tris
    {
        private const float Cell = 0.01f;
        private readonly List<(Vector3 A, Vector3 B, Vector3 C)> _t = new();
        private readonly Dictionary<(int, int, int), List<int>> _grid = new();

        public void Add(IEnumerable<PieceMesh> meshes)
        {
            foreach (var m in meshes)
            {
                if (m.Lods.Length == 0 || m.Lods[0] is not { } a) continue;
                var u = m.Recipe.Unit;
                Add(a.Positions.Select(p => p / u).ToArray(), a.IndicesCcw);
            }
        }

        public void Add(Vector3[] p, int[] ix)
        {
            for (var i = 0; i + 2 < ix.Length; i += 3)
            {
                var t = (p[ix[i]], p[ix[i + 1]], p[ix[i + 2]]);
                var k = _t.Count;
                _t.Add(t);
                var lo = t.Item1.Min(t.Item2).Min(t.Item3);
                var hi = t.Item1.Max(t.Item2).Max(t.Item3);
                for (var x = Q(lo.X); x <= Q(hi.X); x++)
                    for (var y = Q(lo.Y); y <= Q(hi.Y); y++)
                        for (var z = Q(lo.Z); z <= Q(hi.Z); z++)
                        {
                            if (!_grid.TryGetValue((x, y, z), out var l)) _grid[(x, y, z)] = l = new List<int>();
                            l.Add(k);
                        }
            }
        }

        private static int Q(float v) => (int)MathF.Floor(v / Cell);

        /// <summary>Whether the ray from <paramref name="o"/> along unit <paramref name="d"/> meets a triangle within
        /// <paramref name="max"/> (marched cell by cell, each triangle tested once).</summary>
        public bool Hits(Vector3 o, Vector3 d, float max)
        {
            var seen = new HashSet<int>();
            for (var s = 0f; s <= max + Cell; s += Cell * 0.5f)
            {
                var p = o + d * s;
                for (var dx = -1; dx <= 1; dx++)
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dz = -1; dz <= 1; dz++)
                        {
                            if (!_grid.TryGetValue((Q(p.X) + dx, Q(p.Y) + dy, Q(p.Z) + dz), out var l)) continue;
                            foreach (var k in l)
                                if (seen.Add(k) && Ray(o, d, _t[k]) is { } h && h <= max) return true;
                        }
            }
            return false;
        }

        /// <summary>Moller-Trumbore: the distance along the ray to the triangle, or null.</summary>
        private static float? Ray(Vector3 o, Vector3 d, (Vector3 A, Vector3 B, Vector3 C) t)
        {
            var e1 = t.B - t.A;
            var e2 = t.C - t.A;
            var pv = d.Cross(e2);
            var det = e1.Dot(pv);
            if (MathF.Abs(det) < 1e-12f) return null;
            var inv = 1f / det;
            var tv = o - t.A;
            var u = tv.Dot(pv) * inv;
            if (u < 0 || u > 1) return null;
            var qv = tv.Cross(e1);
            var v = d.Dot(qv) * inv;
            if (v < 0 || u + v > 1) return null;
            var h = e2.Dot(qv) * inv;
            return h > 0 ? h : null;
        }
    }

    /// <summary>Whether a base part is one a people's fit keeps out (<c>part:&lt;id-prefix&gt;.*</c> rows), so footwear passes
    /// it by design.</summary>
    private static bool KeptOut(GearLayersCatalog c, string race, string part)
        => c.Config.Fit.TryGetValue(race, out var fit)
           && fit.KeepOuts.Any(k => k.Of.StartsWith("part:", StringComparison.Ordinal) && k.Of.EndsWith(".*", StringComparison.Ordinal)
                                    && part.StartsWith(k.Of[5..^1], StringComparison.Ordinal));

    /// <summary>Reads one built cell into its zones (see the class summary).</summary>
    private static Measure Read(Built b, GearLayersCatalog c)
    {
        var m = new Measure(b.Label, b.Slot, null);
        var look = b.Look;
        var gearMeshes = b.Meshes.Where(x => x.Instance is not null).ToList();
        m.Pieces.AddRange(gearMeshes.Select(x => x.Piece.PieceId).Distinct());
        m.Empty.AddRange(ShippedArmourBench.EmptyPieces(look, b.Meshes));
        m.Notices.AddRange(b.Notices.Concat(look.Notices).Where(n => n.StartsWith("[layers]", StringComparison.Ordinal)).Distinct());
        m.Crotch.AddRange(look.Layered!.Layers.Where(l => l.EquipSlot == Legs && l.Cover.Any(x => x.Part == "torso")).Select(l => l.PieceId));
        var topo = b.Base.TopologyOf("0")!;
        var recipe = b.Base.LevelRecipe(0);
        var cb = ConformalBase.Read(PeopleShipped.Kit.Value, new LayerBody(look.Race, look.Build, look.Head), look.Layered!, recipe,
                                    b.Base.LevelArrays(0), topo.VertexPart, topo.VertexSecond, topo.MassVertexCount, PeopleShipped.Config.Value,
                                    new ParallelOptions { MaxDegreeOfParallelism = 1 });
        var gear = new Tris();
        gear.Add(gearMeshes);
        var occ = new Tris();
        occ.Add(gearMeshes);
        occ.Add(cb.P, b.Base.LevelArrays(0).IndicesCcw);
        // The front, read from the body: the mean normal of the torso's own front, level.
        var front = Vector3.Zero;
        for (var v = 0; v < cb.P.Length; v++)
            foreach (var r in cb.Readings[v])
                if (r.Part == "torso" && (r.Theta < 20 || r.Theta > 340) && r.S > 0.3 && r.S < 0.8) front += cb.N[v];
        front.Y = 0;
        front = front.Normalized();
        var side = Vector3.Up.Cross(front).Normalized();
        var lift = Vector3.Up * MathF.Sin(EyeTiltDeg * MathF.PI / 180);
        var views = new (string Name, Vector3 D)[]
        {
            ("front", (front + lift).Normalized()), ("back", (-front + lift).Normalized()),
            ("tq+", ((front + side).Normalized() + lift).Normalized()), ("tq-", ((front - side).Normalized() + lift).Normalized()),
        };
        for (var v = 0; v < cb.P.Length; v++)
        {
            var zone = ZoneOf(b.Slot, cb, recipe, topo, v, c, look.Race);
            if (zone is null) continue;
            var covered = gear.Hits(cb.P[v] + cb.N[v] * 1e-4f, cb.N[v], CoverReach);
            var e = m.Zones.GetValueOrDefault(zone);
            m.Zones[zone] = (e.N + 1, e.Open + (covered ? 0 : 1));
            if (covered) continue;
            foreach (var (name, d) in views)
                if (d.Dot(cb.N[v]) > 0.05f && !occ.Hits(cb.P[v] + cb.N[v] * 2e-4f, d, 3f))
                    m.Seen[$"{zone} {name}"] = m.Seen.GetValueOrDefault($"{zone} {name}") + 1;
        }
        return m;
    }

    /// <summary>The zone of base vertex <paramref name="v"/> for the slot, or null (see the class summary).</summary>
    private static string? ZoneOf(string slot, ConformalBase cb, BodyRecipe recipe, PeopleMeshTopology topo, int v, GearLayersCatalog c, string race)
    {
        if (slot == Legs)
        {
            foreach (var r in cb.Readings[v])
                if (r.Part == "torso" && r.S < CrotchTopS) return r.S < 0 ? "crease" : "band";
            // The pelvis front between the hip creases: vertices the legs own past their own start (leg s below 0), whose
            // torso reading (if any) lies above the band. They are the "briefs" triangle's upper half in the strips.
            foreach (var r in cb.Readings[v])
                if (r.Part.StartsWith("leg.", StringComparison.Ordinal) && r.S < 0) return "pelvis";
            return null;
        }
        var own = topo.VertexPart[v] >= 0 && topo.VertexPart[v] < recipe.Parts.Length ? recipe.Parts[topo.VertexPart[v]].Id : null;
        if (own is null) return null;
        if (own.StartsWith("foot.", StringComparison.Ordinal)) return "foot";
        // A part joined to a foot blob (the toes), unless the people's fit keeps it out.
        if (cb.Geo.Parts.TryGetValue(own, out var d) && d.JoinPart is { } j && j.StartsWith("foot.", StringComparison.Ordinal))
            return KeptOut(c, race, own) ? "kept" : "toe";
        return null;
    }

    private static string Line(Measure m)
        => m.Error is not null
            ? $"{m.Label}: NOT BUILT {m.Error}"
            : $"{m.Label}: " + string.Join("; ", m.Zones.Select(kv => $"{kv.Key} {kv.Value.Open}/{kv.Value.N} open, seen bare {m.SeenIn(kv.Key)} " +
                                                                       $"({string.Join(",", m.Seen.Where(s => s.Key.StartsWith(kv.Key + " ", StringComparison.Ordinal)).Select(s => $"{s.Key[(kv.Key.Length + 1)..]} {s.Value}"))})"));

    // ---- the gates ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// THE SHIPPED-CONTENT GATE (fix guideline G3), the crotch band: every shipped leggings template at T1 and T4 and every
    /// shipped legs item, on every people, builds with every piece drawn and no layer notice, and leaves at most
    /// <see cref="BandOpenMax"/> of the torso's last span before the legs (hips s 0-0.12, the slot's allowance) without gear
    /// over it. Red before row FX-3 (95-100% open on every people: the hose covered each leg part alone).
    /// </summary>
    [Fact]
    public void ShippedLeggingsCoverTheCrotchBandOnEveryPeople()
    {
        var problems = new List<string>();
        var rows = Measures.Value.Where(m => m.Slot == Legs).ToList();
        Assert.NotEmpty(rows);
        foreach (var m in rows)
        {
            _out.WriteLine($"[fx3] {Line(m)}");
            ShippedArmourBench.Save("fx3_legs.txt", string.Join("\n", rows.Select(Line)));
            if (m.Error is not null) { problems.Add($"{m.Label}: not built: {m.Error}"); continue; }
            foreach (var e in m.Empty) problems.Add($"{m.Label}: the worn piece {e} draws no vertex");
            // A notice on a crotch piece is this row's finding (G4); the rest are printed, never hidden: on today's tree they
            // are the T4 signature calls that bind no leggings asset (D186 misses, byte-identical before and after FX-3).
            foreach (var n in m.Notices)
                if (m.Crotch.Any(id => n.Contains(id, StringComparison.Ordinal))) problems.Add($"{m.Label}: {n}");
                else _out.WriteLine($"[fx3]   {m.Label} notice (not a crotch piece): {n}");
            if (m.Crotch.Count == 0) problems.Add($"{m.Label}: no legs layer stands on the torso, so nothing closes the crotch");
            var (n0, open) = m.Zones.GetValueOrDefault("band");
            if (n0 == 0) problems.Add($"{m.Label}: no base vertex read in the crotch band (the zone did not resolve)");
            else if ((double)open / n0 > BandOpenMax)
                problems.Add($"{m.Label}: {open} of {n0} crotch-band vertices ({100.0 * open / n0:0}%) have no gear over them (gate {100 * BandOpenMax:0}%)");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// The coverage RULE for every legs outfit (G2: a rule, never one item): every shipped leggings outfit's present layers
    /// cover the crotch, the slot's allowance <c>hips:0.00-0.12</c> all round and <c>groin.*</c>, at every tier, read by the
    /// coverage compiler's own membership test. Also shown to fail on a planted outfit whose seat is dropped, so the rule
    /// can say no.
    /// </summary>
    [Fact]
    public void EveryLeggingsOutfitCoversTheCrotchByRule()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var want = LayerCoverage.Compile(["hips:0.00-0.12", "groin.*"], c.Config, out var errors);
        Assert.Empty(errors);
        var outfits = c.Config.Outfits[Legs].Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(outfits);
        var problems = new List<string>();
        foreach (var outfit in outfits)
            foreach (var tier in new[] { 1, 2, 3, 4 })
            {
                var look = ShippedArmourBench.Compose(c, Legs, outfit, tier, KitCatalog.Planoman);
                var layers = look.Layered!.Layers.Where(l => l.EquipSlot == Legs).ToList();
                var holes = Holes(want, layers.SelectMany(l => l.Cover).ToList());
                _out.WriteLine($"[fx3] {Legs}.{outfit} T{tier}: {layers.Count} layers, crotch holes {holes.Count}");
                if (holes.Count > 0) problems.Add($"{Legs}.{outfit} T{tier}: the crotch is open at {string.Join(", ", holes.Take(4))}");
                // The rule can fail: the same outfit with its torso layer dropped leaves the band open.
                var planted = Holes(want, layers.Where(l => !l.Cover.Any(x => x.Part == "torso")).SelectMany(l => l.Cover).ToList());
                if (planted.Count == 0) problems.Add($"{Legs}.{outfit} T{tier}: the rule found no hole with the seat dropped; it cannot fail");
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>The points of <paramref name="want"/> (sampled every 0.01 of s and 10 degrees, at cell interiors) no cell of
    /// <paramref name="have"/> holds.</summary>
    private static List<string> Holes(IReadOnlyList<CoverCell> want, IReadOnlyList<CoverCell> have)
    {
        var holes = new List<string>();
        foreach (var w in want)
            for (var s = w.S0 + 0.005; s < w.S1; s += 0.01)
                for (var th = w.Th0 + 5; th < w.Th1; th += 10)
                    if (!LayerCoverage.Contains(have, w.Part, s, th)) holes.Add($"{w.Part} s{s:0.000} th{th:0}");
        return holes;
    }

    /// <summary>
    /// "Hems come from the chest" (spec 3.8.18.3, StrataPlacer.ResolveSlots): with any shipped chest outfit worn over the
    /// shipped legs item, the seat lies inside the chest's soft torso and is not drawn, so the chest is not undercut or
    /// doubled at the hips; the chest's own layers are the same with and without the legs.
    /// </summary>
    [Fact]
    public void TheSeatGoesUnderEveryShippedChest()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var problems = new List<string>();
        foreach (var item in ShippedItems(Legs))
            foreach (var chest in c.Config.Outfits["chestplate"].Keys.OrderBy(k => k, StringComparer.Ordinal))
                foreach (var race in ShippedArmourBench.Peoples)
                {
                    var eq = new EquipmentManager();
                    eq.Slots["chestplate"] = ShippedArmourBench.Preview("chestplate", chest, 1, ShippedArmourBench.Material(c, "chestplate", chest));
                    var alone = PlayerLook.For(eq, new PlayerLookState(null, race), ShippedArmourBench.Ctx(c));
                    eq.Slots[Legs] = ShippedArmourBench.Item(item);
                    var both = PlayerLook.For(eq, new PlayerLookState(null, race), ShippedArmourBench.Ctx(c));
                    var legs = both.Layered!.Layers.Where(l => l.EquipSlot == Legs).ToList();
                    var seat = legs.Where(l => l.Cover.Any(x => x.Part == "torso")).Select(l => l.PieceId).ToList();
                    string Chest(LookRecipe r) => string.Join("|", r.Layered!.Layers.Where(l => l.EquipSlot == "chestplate").Select(l => $"{l.PieceId}:{l.Ply}"));
                    _out.WriteLine($"[fx3] {race} {item} under chestplate.{chest}: legs layers {legs.Count}, seat drawn [{string.Join(",", seat)}], chest same {Chest(alone) == Chest(both)}");
                    if (seat.Count > 0) problems.Add($"{race} {item} under chestplate.{chest}: the seat {string.Join(",", seat)} is still drawn under the chest");
                    if (Chest(alone) != Chest(both)) problems.Add($"{race} {item} under chestplate.{chest}: the chest's layers moved ({Chest(alone)} -> {Chest(both)})");
                }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// THE ROW'S WHOLE DONE-WHEN, seen bare in the catalog's views (G3; red before row FX-3 on every legs cell and every
    /// Versyn boots cell): no base vertex of the crotch (band and crease) and none of the foot (the blob, and the toes no
    /// fit keeps out) is seen bare from the front, the back or either three-quarter, on any shipped legs or feet template
    /// at T1 and T4 or any shipped legs or feet item, on all five peoples, and every cell builds.
    /// The toes a fit keeps out (the Nerrus and Solteria toes: "every boot opens where the toes emerge") are reported as
    /// <c>kept</c> and may show: their keep-out passes them through by design, as the Versyn talons'.
    /// </summary>
    [Fact]
    public void TheCrotchAndTheToesAreNeverSeenBare()
    {
        var lines = Measures.Value.Select(Line).ToList();
        foreach (var l in lines) _out.WriteLine($"[fx3] {l}");
        ShippedArmourBench.Save("fx3_cover.txt", string.Join("\n", lines));
        // An empty piece is printed, never hidden; it is not this gate's (on the tree before row FX-3 the Versyn T1 heavy
        // sabaton already meshed nothing: request FX-3-5), so it does not fail the coverage of the crotch and the toes.
        foreach (var m in Measures.Value.Where(m => m.Empty.Count > 0)) _out.WriteLine($"[fx3] {m.Label}: empty pieces {string.Join(",", m.Empty)}");
        var problems = Measures.Value.Where(m => m.Error is not null || m.Seen.Any(kv => !kv.Key.StartsWith("kept ", StringComparison.Ordinal)))
                                     .Select(Line).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// THE OPEN-ENDS RULE (NOTES N-S2-65, narrowed by N-S2-71; ConformalCover.Opened): a loft's end is open to a layer only
    /// when ANOTHER present layer of the same equipment slot covers the part joined across it and the layer itself covers
    /// none of those parts. Read on the coverage the drawn surface uses (ConformalLayer.TrimmedCover, then Opened), at a
    /// point just past the torso's bottom (s -0.02, front), just past each leg's top, and for a chest just past each arm's
    /// root and the torso's top, on all five peoples and both tiers the bench reads, for every shipped legs and chest
    /// outfit:
    /// <list type="bullet">
    /// <item>leggings worn alone: the seat holds the point past the torso's bottom and each hose the point past its leg's
    /// top (the crease and the pelvis close, gate (a));</item>
    /// <item>a chest worn alone: no chest layer holds the point past the torso's bottom (its hem stays where it was before
    /// row FX-3, gate (b));</item>
    /// <item>a chest worn over leggings: no legs layer holds the point past a leg's top (the seat lies under the chest, so
    /// the trousers do not climb over it at the hips) and no chest layer the point past the torso's bottom (gate (c));</item>
    /// <item>a chest layer that spans its own join (covers the torso and an arm: the arming coat, the jerkin, the gambeson,
    /// the hauberk) holds no point past that arm's root and none past the torso's top: its shoulder and neck-base cut stay
    /// as before row FX-3 (with the ends open to any layer of the slot, the arming coat and the hauberk poked through the
    /// shoulder cops and the cops' hole guard went blind: W1's gates, request MG-S2.FX-3-2).</item>
    /// </list>
    /// Each assertion can fail: the legs-alone reads also take the same point with the end read closed (pastEnd 0) and
    /// want it outside, so the hold is the open end's doing; and under a rule that opened every end (the two rules row FX-3
    /// measured and rejected: every reading past an end, and that with a yield to another layer's other reading) every
    /// chest layer on the torso holds the point past its bottom and the heavy legs' layers the points past the legs' tops;
    /// under the ends open to any layer of the slot, the asset included (v6, rejected by N-S2-71), every chest layer that
    /// spans the torso and an arm holds the points past the arm's root and the torso's top.
    /// </summary>
    [Fact]
    public void AnEndOpensOnlyAcrossTheSlotsOwnJoin()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        LookRecipe Wear0(string race) => PlayerLook.For(new EquipmentManager(), new PlayerLookState(null, race), ShippedArmourBench.Ctx(c));
        var legsOutfits = c.Config.Outfits[Legs].Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var chests = c.Config.Outfits["chestplate"].Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(legsOutfits);
        Assert.NotEmpty(chests);
        var problems = new List<string>();
        var spanned = 0;
        var asm = new LookAssembler(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted,
                                    ShippedArmourBench.Ctx(c).Gear.SlotCodes, new ParallelOptions { MaxDegreeOfParallelism = 1 })
        { Details = LayeredBench.Details.Value, Layers = c.Config };
        foreach (var race in ShippedArmourBench.Peoples)
        {
            // The base body is the race's own (one build and head, the bench's); each look reads it once.
            var probe = Wear0(race);
            var baseMesh = asm.MeshBase(PeopleShipped.Kit.Value, probe.Race, probe.Build, probe.Head);
            var topo = baseMesh.TopologyOf("0")!;
            foreach (var tier in ShippedArmourBench.Tiers)
            {
                LookRecipe Wear(string? chest, string? legs)
                {
                    var eq = new EquipmentManager();
                    if (chest is not null) eq.Slots["chestplate"] = ShippedArmourBench.Preview("chestplate", chest, tier, ShippedArmourBench.Material(c, "chestplate", chest));
                    if (legs is not null) eq.Slots[Legs] = ShippedArmourBench.Preview(Legs, legs, tier, ShippedArmourBench.Material(c, Legs, legs));
                    return PlayerLook.For(eq, new PlayerLookState(null, race), ShippedArmourBench.Ctx(c));
                }
                var read = new Dictionary<LookRecipe, ConformalBase>(ReferenceEqualityComparer.Instance);
                // Whether the layer holds the point just past the part's end with the end read open, and whether it does with
                // the end read closed (the control); each look's base readings are taken once.
                (bool Open, bool Closed) Past(LookRecipe look, LayerInstance inst, string part, double s = -0.02)
                {
                    if (!read.TryGetValue(look, out var cb)) read[look] = cb = ConformalBase.Read(PeopleShipped.Kit.Value, new LayerBody(look.Race, look.Build, look.Head), look.Layered!, baseMesh.LevelRecipe(0),
                                                baseMesh.LevelArrays(0), topo.VertexPart, topo.VertexSecond, topo.MassVertexCount, PeopleShipped.Config.Value,
                                                new ParallelOptions { MaxDegreeOfParallelism = 1 });
                    var cover = new ConformalCover(ConformalLayer.TrimmedCover(inst, cb, c.Config.Fit.GetValueOrDefault(race), c.Config, new List<string>()))
                                .Opened(inst, look.Layered!, cb.Geo, cb.Canon);
                    return (cover.Signed(part, s, 0, 1, 0.1, pastEnd: ConformalBase.JoinBandS) > 0, cover.Signed(part, s, 0, 1, 0.1, pastEnd: 0) > 0);
                }
                foreach (var legs in legsOutfits)
                {
                    var look = Wear(null, legs);
                    var seat = look.Layered!.Layers.Where(l => l.EquipSlot == Legs && l.Cover.Any(x => x.Part == "torso")).ToList();
                    if (seat.Count == 0) problems.Add($"{race} T{tier} {Legs}.{legs}: no legs layer on the torso");
                    foreach (var l in seat)
                    {
                        var (open, closed) = Past(look, l, "torso");
                        if (!open || closed) problems.Add($"{race} T{tier} {Legs}.{legs} alone: {l.PieceId} past the torso's bottom open={open} closed={closed} (want true/false)");
                    }
                    foreach (var l in look.Layered!.Layers.Where(l => l.EquipSlot == Legs && l.Cover.Any(x => x.Part.StartsWith("leg.", StringComparison.Ordinal) && x.S0 <= 0)))
                    {
                        var leg = l.Cover.First(x => x.Part.StartsWith("leg.", StringComparison.Ordinal) && x.S0 <= 0).Part;
                        var (open, closed) = Past(look, l, leg);
                        if (!open || closed) problems.Add($"{race} T{tier} {Legs}.{legs} alone: {l.PieceId} past {leg}'s top open={open} closed={closed} (want true/false)");
                    }
                }
                foreach (var chest in chests)
                    foreach (var legs in new string?[] { null }.Concat(legsOutfits))
                    {
                        var look = Wear(chest, legs);
                        foreach (var l in look.Layered!.Layers.Where(l => l.EquipSlot == "chestplate" && l.Cover.Any(x => x.Part == "torso" && x.S0 <= 0)))
                            if (Past(look, l, "torso").Open)
                                problems.Add($"{race} T{tier} chestplate.{chest}{(legs is null ? " alone" : $" + {Legs}.{legs}")}: {l.PieceId} holds the point past the torso's bottom");
                        // The seams a chest layer spans itself (the torso and an arm in one shell) stay cut where they were.
                        if (legs is null)
                            foreach (var l in look.Layered!.Layers.Where(l => l.EquipSlot == "chestplate" && l.Cover.Any(x => x.Part == "torso")))
                            {
                                var arms = l.Cover.Where(x => x.Part.StartsWith("arm.", StringComparison.Ordinal) && x.S0 <= 0).Select(x => x.Part)
                                                  .Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
                                if (arms.Count == 0) continue;
                                spanned++;
                                foreach (var arm in arms)
                                    if (Past(look, l, arm).Open)
                                        problems.Add($"{race} T{tier} chestplate.{chest} alone: {l.PieceId} spans the torso and {arm} yet holds the point past {arm}'s root");
                                if (l.Cover.Any(x => x.Part == "torso" && x.S1 >= 1) && Past(look, l, "torso", 1.02).Open)
                                    problems.Add($"{race} T{tier} chestplate.{chest} alone: {l.PieceId} spans the torso and the arms yet holds the point past the torso's top");
                            }
                        if (legs is null) continue;
                        foreach (var l in look.Layered!.Layers.Where(l => l.EquipSlot == Legs && l.Cover.Any(x => x.Part.StartsWith("leg.", StringComparison.Ordinal) && x.S0 <= 0)))
                        {
                            var leg = l.Cover.First(x => x.Part.StartsWith("leg.", StringComparison.Ordinal) && x.S0 <= 0).Part;
                            if (Past(look, l, leg).Open)
                                problems.Add($"{race} T{tier} chestplate.{chest} + {Legs}.{legs}: {l.PieceId} holds the point past {leg}'s top (climbs over the chest)");
                        }
                    }
            }
        }
        foreach (var p in problems) _out.WriteLine($"[fx3] {p}");
        _out.WriteLine($"[fx3] chest layers spanning the torso and an arm read: {spanned}");
        Assert.True(spanned > 0, "no chest layer spans the torso and an arm");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// THE REACH PAST AN END IS THE JOIN'S OWN BAND (review rv-S2.FX-3 finding 1; ConformalCover.Signed's reach): on every
    /// shipped template of every slot worn alone, at T1 and T4, on all five peoples, no base vertex is drawn by a layer
    /// (ConformalLayer.Eval, the drawn surface's own reading, c &gt;= 0) only through a reading that lies past its loft's
    /// end by more than <see cref="ConformalBase.JoinBandS"/> while another reading of the vertex lies inside its own part's
    /// span. Such a vertex belongs to that other part's span, and that part's cover decides it. Under the unbounded open-ends
    /// rule the heavy helm's mail standard held the chest down to mid-sternum through the neck's root (neck s -0.14 to -2.05,
    /// read on the neck by the join rule, on Arval, Nerrus and Versyn), a flat grey bib with a straight lower edge; the
    /// padded chest's collar the same. A vertex past an end that no part's span holds (the crease between the leg roots,
    /// read on the torso alone) is not this fact's: its reach is the gap itself.
    /// </summary>
    [Fact]
    public void AnEndReachesNoFurtherThanItsBandIntoAnotherSpan()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var asm = new LookAssembler(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted,
                                    ShippedArmourBench.Ctx(c).Gear.SlotCodes, new ParallelOptions { MaxDegreeOfParallelism = 1 })
        { Details = LayeredBench.Details.Value, Layers = c.Config };
        var templates = ShippedArmourBench.Templates(c);
        Assert.NotEmpty(templates);
        var problems = new List<string>();
        var counted = 0;
        foreach (var race in ShippedArmourBench.Peoples)
        {
            var probe = PlayerLook.For(new EquipmentManager(), new PlayerLookState(null, race), ShippedArmourBench.Ctx(c));
            var baseMesh = asm.MeshBase(PeopleShipped.Kit.Value, probe.Race, probe.Build, probe.Head);
            var topo = baseMesh.TopologyOf("0")!;
            // The readings depend on the base body alone (one per people); each look is read through Eval's look overload.
            var cb = ConformalBase.Read(PeopleShipped.Kit.Value, new LayerBody(probe.Race, probe.Build, probe.Head), probe.Layered!, baseMesh.LevelRecipe(0),
                                        baseMesh.LevelArrays(0), topo.VertexPart, topo.VertexSecond, topo.MassVertexCount, PeopleShipped.Config.Value,
                                        new ParallelOptions { MaxDegreeOfParallelism = 1 });
            static bool InSpan(ConformalBase.Reading r, PieceBuilder.BaseGeometry geo) => geo.Parts[r.Part] is not LoftDef || r.S is >= 0 and <= 1;
            foreach (var (slot, outfit) in templates)
                foreach (var tier in ShippedArmourBench.Tiers)
                {
                    var look = ShippedArmourBench.Compose(c, slot, outfit, tier, race);
                    foreach (var l in look.Layered!.Layers.Where(l => !StrataPlacer.IsPaint(l)).OrderBy(l => l.PieceId, StringComparer.Ordinal))
                    {
                        var cover = new ConformalCover(ConformalLayer.TrimmedCover(l, cb, c.Config.Fit.GetValueOrDefault(race), c.Config, new List<string>()))
                                    .Opened(l, look.Layered!, cb.Geo, cb.Canon);
                        var far = new List<(double Over, string Where)>();
                        for (var v = 0; v < cb.P.Length; v++)
                        {
                            var rs = cb.Readings[v];
                            var e = ConformalLayer.Eval(l, look.Layered!, cover, null, rs);
                            if (e.C < 0 || e.Host < 0) continue;
                            var r = rs[e.Host];
                            if (InSpan(r, cb.Geo)) continue;
                            var over = r.S < 0 ? -r.S : r.S - 1;
                            if (over <= ConformalBase.JoinBandS + 1e-9) continue;
                            // Held in its own right by an in-span reading on a covered part: not the reach's doing.
                            var other = Enumerable.Range(0, rs.Length).Where(j => j != e.Host && InSpan(rs[j], cb.Geo)).ToList();
                            if (other.Count == 0) continue;
                            if (other.Any(j => cover.Covers(rs[j].Part) && cover.Signed(rs[j].Part, rs[j].S, rs[j].Theta, rs[j].Length, rs[j].Radius) >= 0)) continue;
                            far.Add((over, $"{r.Part} s{r.S:0.000}"));
                        }
                        counted++;
                        if (far.Count > 0)
                            problems.Add($"{race} T{tier} {slot}.{outfit} {l.PieceId}: {far.Count} base verts drawn past an end beyond the band into another part's span " +
                                         $"(deepest {string.Join(", ", far.OrderByDescending(x => x.Over).ThenBy(x => x.Where, StringComparer.Ordinal).Take(3).Select(x => x.Where))})");
                    }
                }
        }
        _out.WriteLine($"[fx3] layers read: {counted}");
        foreach (var p in problems) _out.WriteLine($"[fx3] {p}");
        Assert.True(counted > 0, "no layer was read");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
