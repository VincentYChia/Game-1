using System.Diagnostics;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T59, layers read seated (D130, spec 5.12.8, 11.4.1; AR2b): the inter-layer contact AO. Within 0.02 plan of an outer
/// asset's exposed edge the inner stratum is at least 0.15 darker than in the open; open air is never darkened (AD-97);
/// the combination is order-free (min); a change to either piece moves the pair key; the bake is equal across 1 and 8
/// threads; and in a layered assembly the crease lands on the base under a plate rim while a legacy look bakes nothing.
/// Mutations (scratchpad/w13/appendixA/AR2b.md): the pass disabled in the assembly (D3: the crease delta is 0) turns
/// TheAssemblyShadesTheContactAndNothingElse red; max for min (A2) turns TheBakeIsThreadFreeAndTheMinIsOrderFree red;
/// a revision-3 piece paired (C3) turns ARevisionThreePieceTakesPartInNoPair red.
/// </summary>
public class InterLayerAoTests
{
    private readonly ITestOutputHelper _out;

    public InterLayerAoTests(ITestOutputHelper output) => _out = output;

    private static readonly InterAoRow Row = LayeringRow.Defaults.InterAo;

    /// <summary>An analytic box occluder (plan units): a plate lying on the inner surface y = 0 from x = 0 outward, 0.012
    /// thick, its exposed edge the line x = 0.</summary>
    private sealed class Box(Vector3 lo, Vector3 hi) : InterLayerAo.IOccluder
    {
        public Aabb Bounds { get; } = new(lo, hi - lo);

        public float Distance(Vector3 p)
        {
            var c = (lo + hi) / 2f;
            var h = (hi - lo) / 2f;
            var q = new Vector3(Math.Abs(p.X - c.X) - h.X, Math.Abs(p.Y - c.Y) - h.Y, Math.Abs(p.Z - c.Z) - h.Z);
            var outside = new Vector3(Math.Max(q.X, 0f), Math.Max(q.Y, 0f), Math.Max(q.Z, 0f)).Length();
            return outside + Math.Min(Math.Max(q.X, Math.Max(q.Y, q.Z)), 0f);
        }
    }

    private static readonly Box Plate = new(new Vector3(0f, 0f, -0.2f), new Vector3(0.2f, 0.012f, 0.2f));

    /// <summary>A row of inner-surface vertices on y = 0 (normals up), from x = -0.08 to x = 0.04 every 0.002 plan.</summary>
    private static (Vector3[] P, Vector3[] N) InnerRow()
    {
        var xs = Enumerable.Range(0, 61).Select(i => -0.08f + 0.002f * i).ToArray();
        return (xs.Select(x => new Vector3(x, 0f, 0f)).ToArray(), xs.Select(_ => Vector3.Up).ToArray());
    }

    [Fact]
    public void TheCreaseDarkensTheContactAndNeverTheOpenAir()
    {
        var (p, n) = InnerRow();
        var ao = InterLayerAo.Bake(p, n, null, [Plate], Row);
        for (var i = 0; i < p.Length; i += 5) _out.WriteLine($"x={p[i].X:+0.000;-0.000} ao={ao[i] / 255f:0.000}");
        float Mean(Func<float, bool> at) => (float)Enumerable.Range(0, p.Length).Where(i => at(p[i].X)).Average(i => ao[i] / 255f);
        var nearEdge = Mean(x => x is > -0.02f and < 0f);
        var open = Mean(x => x < -0.05f);
        _out.WriteLine($"within 0.02 plan of the exposed edge {nearEdge:0.000}, in the open {open:0.000}");
        Assert.True(open - nearEdge >= 0.15f, $"T59: the inner stratum within 0.02 of the edge is at least 0.15 darker ({open - nearEdge:0.000})");
        // Open air is never darkened (AD-97): out of the occluder's reach every byte is the open byte.
        Assert.All(Enumerable.Range(0, p.Length).Where(i => p[i].X < -(float)Row.Far - 0.001f), i => Assert.Equal(InterLayerAo.Open, ao[i]));
        Assert.All(InterLayerAo.Bake(p, n, null, [], Row), b => Assert.Equal(InterLayerAo.Open, b));
        // Darker toward the contact, monotone: the crease deepens as the vertex nears the plate's wall.
        for (var i = 1; i < p.Length && p[i].X < 0f; i++) Assert.True(ao[i] <= ao[i - 1], $"x={p[i].X}: the crease deepens toward the contact");
        // Under the plate the inner stratum is darker than half (it is masked anyway; the byte says what the taps saw:
        // the near taps inside the plate, the far ones just over its 0.012 top, 0.27 here).
        Assert.All(Enumerable.Range(0, p.Length).Where(i => p[i].X > 0.002f), i => Assert.True(ao[i] < 128, $"x={p[i].X}: under the plate {ao[i]}"));
        // The tap mask: a vertex left out of the tap set is open.
        var tap = p.Select(q => q.X > -0.01f).ToArray();
        var masked = InterLayerAo.Bake(p, n, tap, [Plate], Row);
        Assert.All(Enumerable.Range(0, p.Length), i => Assert.Equal(tap[i] ? ao[i] : InterLayerAo.Open, masked[i]));
    }

    [Fact]
    public void TheBakeIsThreadFreeAndTheMinIsOrderFree()
    {
        var (p, n) = InnerRow();
        var other = new Box(new Vector3(-0.2f, 0.004f, -0.2f), new Vector3(-0.03f, 0.02f, 0.2f));
        var one = InterLayerAo.Bake(p, n, null, [Plate], Row, new ParallelOptions { MaxDegreeOfParallelism = 1 });
        var eight = InterLayerAo.Bake(p, n, null, [Plate], Row, new ParallelOptions { MaxDegreeOfParallelism = 8 });
        Assert.Equal(one, eight);
        var b = InterLayerAo.Bake(p, n, null, [other], Row);
        var ab = (byte[])one.Clone();
        InterLayerAo.ApplyMin(ab, b);
        var ba = (byte[])b.Clone();
        InterLayerAo.ApplyMin(ba, one);
        Assert.Equal(ab, ba);
        for (var i = 0; i < ab.Length; i++) Assert.Equal(Math.Min(one[i], b[i]), ab[i]);
        // Two occluders in one bake see the nearer surface per tap, which is never lighter than either alone.
        var both = InterLayerAo.Bake(p, n, null, [Plate, other], Row);
        for (var i = 0; i < both.Length; i++) Assert.True(both[i] <= ab[i], $"vertex {i}: one bake over both occluders is at most the min of the two");
    }

    [Fact]
    public void ThePairKeyNamesBothPiecesTheLevelAndTheRule()
    {
        var k = InterLayerAo.PairKey(1, 2, 0);
        Assert.Equal(k, InterLayerAo.PairKey(1, 2, 0));
        Assert.NotEqual(k, InterLayerAo.PairKey(1, 3, 0));   // the outer piece changed (its recipe hash)
        Assert.NotEqual(k, InterLayerAo.PairKey(4, 2, 0));   // the inner piece changed
        Assert.NotEqual(k, InterLayerAo.PairKey(1, 2, 1));   // another level
        Assert.NotEqual(k, InterLayerAo.PairKey(2, 1, 0));   // who taps whom
        Assert.Equal(1, InterLayerAo.InterAoVersion);
    }

    [Fact]
    public void TheAssemblyShadesTheContactAndNothingElse()
    {
        var asm = LayeredLooks.Assembler();
        var bm = LayeredLooks.Base(asm, levelH: false, 0, 1, 2);
        var cuirass = LayeredLooks.Finished(LayeredLooks.Catalog(), ("chestplate", "heavy", 3)).Single(p => p.Source?.Instance.AssetId == "rigid.cuirass");
        var plate = asm.MeshLayered(cuirass, LayeredLooks.StandIn("plate.torso"), false, lods: [0, 1, 2]);
        var look = LayeredLooks.Look([cuirass]);
        var sw = Stopwatch.StartNew();
        var pair = asm.PairAo(bm, plate, 0);
        _out.WriteLine($"[people] aopair ms={sw.Elapsed.TotalMilliseconds:0.0} (base x cuirass, LOD0, {bm.Lod(0).Positions.Length} vertices, cold)");
        sw.Restart();
        Assert.Same(pair, asm.PairAo(bm, plate, 0));
        _out.WriteLine($"[people] aopair ms={sw.Elapsed.TotalMilliseconds:0.000} (cached)");

        foreach (var lod in new[] { 0, 1, 2 })
        {
            var a = asm.Assemble(look, bm, [plate], lod, out _, out var src);
            int darker = 0, lighter = 0;
            for (var o = 0; o < a.Positions.Length; o++)
            {
                var own = (src.Mesh[o] < 0 ? bm.Lod(lod) : plate.Lod(lod)).Colors[src.Vertex[o]].A;
                if (a.Colors[o].A > own + 1e-6f) lighter++;
                // The base carries no finish (the plate's LOD1 and LOD2 tail bake also lowers its own alpha), so the
                // crease is read on the base's vertices alone.
                if (src.Mesh[o] < 0 && a.Colors[o].A < own - 0.05f) darker++;
            }
            _out.WriteLine($"LOD{lod}: {darker} vertices darkened by the crease");
            Assert.Equal(0, lighter);   // min: a crease never lightens a vertex
            if (lod == 2) Assert.Equal(0, darker);   // LOD2 skips the pass (spec 5.12.8)
            else Assert.True(darker > 0, $"LOD{lod}: the base under the plate's rim takes the crease (the pass is on)");
        }

        // A legacy look bakes nothing: its alpha is exactly its meshes' own, and no pair is added to any cache (the kit's
        // plate.torso has the stand-in's very recipe, so the count, not a key, is what tells).
        var pairsBefore = bm.InterAo.Count;
        var legacy = LayeredLooks.Look(PeopleShipped.Finish(new[] { PeopleShipped.Worn(PeopleShipped.Catalog.Value.Pieces["plate.torso"], "iron") }, LayeredLooks.Build));
        var kit = asm.MeshPiece(PeopleShipped.Builder.Value, legacy.Build, legacy.Head, legacy.Pieces[0], false, new[] { 0 });
        var la = asm.Assemble(legacy, bm, [kit], 0, out _, out var lsrc);
        for (var o = 0; o < la.Positions.Length; o++)
            Assert.Equal((lsrc.Mesh[o] < 0 ? bm.Lod(0) : kit.Lod(0)).Colors[lsrc.Vertex[o]].A, la.Colors[o].A);
        Assert.Equal(pairsBefore, bm.InterAo.Count);
        Assert.Empty(kit.InterAo);
    }

    /// <summary>
    /// The pair rule in a MIXED look (D130: "a revision-3 piece takes part in no pair"): a layered plate pairs with the
    /// base under it, but never with a revision-3 piece worn beside it, either way round, and the assembly bakes nothing
    /// into the revision-3 piece's vertices. The legacy-only case above cannot show this: with no layered piece in the
    /// look, a rule that paired revision-3 pieces would still find no partner (review of AR2b, minor 4: the mutation
    /// "AoPair pairs revision-3 pieces" was green until this case).
    /// </summary>
    [Fact]
    public void ARevisionThreePieceTakesPartInNoPair()
    {
        var asm = LayeredLooks.Assembler();
        var bm = LayeredLooks.Base(asm, levelH: false, 0);
        var cuirass = LayeredLooks.Finished(LayeredLooks.Catalog(), ("chestplate", "heavy", 3)).Single(p => p.Source?.Instance.AssetId == "rigid.cuirass");
        var plate = asm.MeshLayered(cuirass, LayeredLooks.StandIn("plate.torso"), false, lods: [0]);
        var worn = PeopleShipped.Finish(new[] { PeopleShipped.Worn(PeopleShipped.Catalog.Value.Pieces["plate.torso"], "iron") }, LayeredLooks.Build)[0];
        var kit = asm.MeshPiece(PeopleShipped.Builder.Value, LayeredLooks.Build, LayeredLooks.Head, worn, false, new[] { 0 });
        Assert.True(LookAssembler.AoPair(plate, bm), "a layered plate pairs with the base under it");
        Assert.False(LookAssembler.AoPair(plate, kit), "a layered piece never taps a revision-3 piece");
        Assert.False(LookAssembler.AoPair(kit, plate), "a revision-3 piece never taps a layered piece");

        var look = LayeredLooks.Look([cuirass, worn]);
        var a = asm.Assemble(look, bm, [plate, kit], 0, out _, out _);
        Assert.True(a.Positions.Length > 0);
        Assert.Empty(kit.InterAo);
    }
}
