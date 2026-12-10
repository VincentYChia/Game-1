using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// S2.LANE-C's own smoke test (temporary, written by this row to confirm its real
/// <c>gear-outfits-chest.json</c> content builds full mesh geometry with no exception, the one thing
/// ContentGlobsArmorTests/GearLookLayeredTests cannot catch, since both validate parsing and placement
/// counting only, never the LayeredMeshing.BuildAsset/BuildPiece/BodyMesher.Build chain that PeopleLab's own
/// windowed capture is otherwise the only thing to exercise end to end. Mirrors RaceGearTests.
/// MeasureToyHeavyChest's own pattern, pointed at this row's real content instead of the toy fixture.
/// </summary>
public class LaneCChestSmokeTests
{
    private readonly ITestOutputHelper _out;

    public LaneCChestSmokeTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void DiagToyTrimBeltVertexCount()
    {
        var catalog = LayeredBench.Toy;
        var details = LayeredBench.Details.Value;
        var kit = PeopleShipped.Kit.Value;
        var body = LayeredBench.Body;
        var o = LayeredBench.Compose(catalog, "chestplate", "heavy", 1, "steel");
        var look = GearLayers.Resolve(new[] { o }, catalog.Config);
        foreach (var inst in look.Layers.Where(i => i.AssetId.StartsWith("trim.belt", StringComparison.Ordinal)))
        {
            var placement = LayeredBench.Placement(look, inst, catalog.Config);
            var asset = LayeredMeshing.BuildAsset(inst, placement, body, kit, catalog, details);
            foreach (var p in asset.Dressed.Pieces)
            {
                var look1 = new LookPiece(inst.PieceId, inst.Material, inst.Ord, "TORSO", inst.Surface, inst.EquipSlot, placement.Format())
                { Tier = inst.Tier, Stratum = inst.Stratum, Ply = inst.Ply };
                var piece = LayeredMeshing.BuildPiece(PeopleShipped.Builder.Value, body, p, look1, false, (float)details.Levels.SharpDeg);
                var par = new ParallelOptions { MaxDegreeOfParallelism = 1 };
                var arrays = BodyMesher.Build(piece.Recipe, PeopleShipped.Config.Value, 0, par, out _);
                _out.WriteLine($"[diag] toy trim.belt {inst.AssetId} verts={arrays.Positions.Length}");
            }
        }
    }

    [Fact]
    public void TheRealChestplateLightAndHeavyBuildEveryPieceWithNoException()
    {
        var chestText = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "gear-outfits-chest.json"));
        var catalog = LayeredBench.Catalog(new Dictionary<string, string> { ["lanec_chest"] = chestText });
        var details = LayeredBench.Details.Value;
        var kit = PeopleShipped.Kit.Value;
        var body = LayeredBench.Body;
        var problems = new List<string>();
        foreach (var (outfit, tier) in new[] { ("light", 1), ("light", 2), ("light", 3), ("light", 4),
                                               ("heavy", 1), ("heavy", 2), ("heavy", 3), ("heavy", 4) })
        {
            var o = LayeredBench.Compose(catalog, "chestplate", outfit, tier, "steel");
            var look = GearLayers.Resolve(new[] { o }, catalog.Config);
            var pieceCount = 0;
            foreach (var inst in look.Layers)
            {
                if (inst.Kind == GearLayers.PlaceholderKind)
                {
                    problems.Add($"chestplate.{outfit} t{tier}: placeholder for {inst.AssetId} ({inst.PieceId})");
                    continue;
                }
                try
                {
                    var placement = LayeredBench.Placement(look, inst, catalog.Config);
                    var asset = LayeredMeshing.BuildAsset(inst, placement, body, kit, catalog, details);
                    foreach (var p in asset.Dressed.Pieces)
                    {
                        var look1 = new LookPiece(inst.PieceId, inst.Material, inst.Ord, "TORSO", inst.Surface, inst.EquipSlot, placement.Format())
                        {
                            Tier = inst.Tier, Stratum = inst.Stratum, Ply = inst.Ply,
                        };
                        var piece = LayeredMeshing.BuildPiece(PeopleShipped.Builder.Value, body, p, look1, false, (float)details.Levels.SharpDeg);
                        var par = new ParallelOptions { MaxDegreeOfParallelism = 1 };
                        var arrays = BodyMesher.Build(piece.Recipe, PeopleShipped.Config.Value, 0, par, out _);
                        // 0 vertices for a "band" kind (trim.belt, trim.band) in THIS headless harness is a confirmed
                        // pre-existing characteristic, not a content defect: the toy fixture's own proven-working
                        // trim.belt (s=0.1, the exact value this row's archetype default now also uses) reads the
                        // same 0 here (DiagToyTrimBeltVertexCount, above) despite PeopleLab's own windowed capture
                        // building it with real, nonzero vertices through the full Godot pipeline. This smoke test's
                        // own job is to catch an EXCEPTION (the "no mesh was handed in" crash this row's gear-layers.json
                        // fix actually closes), never to assert a vertex count the headless harness cannot give an
                        // honest answer for.
                        if (arrays.Positions.Length == 0) _out.WriteLine($"[lanec-chest] chestplate.{outfit} t{tier} {inst.AssetId}: 0 vertices in headless harness (expected for band kinds, see note above)");
                        pieceCount++;
                    }
                }
                catch (Exception ex)
                {
                    problems.Add($"chestplate.{outfit} t{tier} {inst.PieceId}: {ex.GetType().Name}: {ex.Message}");
                }
            }
            _out.WriteLine($"[lanec-chest] chestplate.{outfit} t{tier}: {pieceCount} piece mesh(es) built, {look.Layers.Count} wear instance(s)");
        }
        Assert.True(problems.Count == 0, "chestplate failed to build full mesh geometry:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// S2.CR1 (Done-when items 2 and 3): the test above (<see cref="TheRealChestplateLightAndHeavyBuildEveryPieceWithNoException"/>)
    /// calls BuildAsset/BuildPiece/BodyMesher.Build per LAYER INSTANCE directly, which is exactly why it kept passing while
    /// PeopleLab's own real-engine capture still threw "no mesh was handed in for the look's piece ...trim.strap.X@..."
    /// (request D1-2): a layer whose builder draws nothing for it (LayerBuilder's Strap(), via its own "a strap needs at
    /// least two seats it can resolve" notice, when trim.strap.X carried none) simply contributes zero entries to that
    /// loop and is never missed there, but GearLayers.Resolve still lists the piece as worn, so LookAssembler.Assemble
    /// (InLookOrder, which cross-checks every worn piece against what was actually handed in) is the one place the crash
    /// is real. This case drives the SAME pipeline PeopleLab's own windowed capture drives (PlayerLook.For -&gt;
    /// LayeredMeshing.MeshesOf -&gt; LookAssembler.Assemble), for all three outfits at every tier (12 of 12 combos,
    /// "padded" included, closing the gap the test above never covered it at all), so a future archetype that draws
    /// nothing for a worn piece fails HERE, in the headless suite, instead of only in a live capture.
    /// </summary>
    [Fact]
    public void TheRealChestplateEveryOutfitAssemblesThroughLookAssemblerWithNoException()
    {
        var chestText = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "gear-outfits-chest.json"));
        var catalog = LayeredBench.Catalog(new Dictionary<string, string> { ["lanec_chest"] = chestText });
        var details = LayeredBench.Details.Value;
        var ctx = LayeredBench.Ctx(catalog);
        var kit = PeopleShipped.Kit.Value;
        var builder = PeopleShipped.Builder.Value;
        var par = new ParallelOptions { MaxDegreeOfParallelism = 1 };
        var asm = new LookAssembler(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted,
                                    ctx.Gear.SlotCodes, par) { Details = details, Layers = catalog.Config };
        var problems = new List<string>();
        foreach (var (outfit, tier) in new[] { ("light", 1), ("light", 2), ("light", 3), ("light", 4),
                                               ("heavy", 1), ("heavy", 2), ("heavy", 3), ("heavy", 4),
                                               ("padded", 1), ("padded", 2), ("padded", 3), ("padded", 4) })
        {
            try
            {
                var eq = new EquipmentManager();
                eq.Slots["chestplate"] = new EquipmentItem
                {
                    ItemId = $"preview:chestplate:{outfit}:{tier}:steel", Name = "Preview", Tier = tier, Rarity = "common",
                    Slot = "chestplate", Defense = 0, ItemType = "armor", Subtype = outfit, Tags = new List<string>(),
                };
                var look = PlayerLook.For(eq, new PlayerLookState(null), ctx);
                var list = LayeredMeshing.MeshesOf(look, asm, builder, kit, catalog, details, null, new List<string>(), out var assets);
                var b = asm.MeshBase(kit, look.Race, look.Build, look.Head);
                var arrays = asm.Assemble(look, b, list, 0);
                _out.WriteLine($"[lanec-chest-assemble] chestplate.{outfit} t{tier}: assets={assets} pieces={list.Count} verts={arrays.Positions.Length}");
                Assert.True(arrays.Positions.Length > 0, $"chestplate.{outfit} t{tier}: LookAssembler.Assemble produced an empty mesh");
            }
            catch (Exception ex)
            {
                problems.Add($"chestplate.{outfit} t{tier}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        Assert.True(problems.Count == 0, "chestplate failed to assemble through LookAssembler.Assemble:\n" + string.Join("\n", problems));
    }
}
