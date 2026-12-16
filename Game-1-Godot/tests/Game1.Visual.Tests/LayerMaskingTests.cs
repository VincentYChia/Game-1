using System.Collections.Concurrent;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// AR2b's layered looks for the assembly tests (spec 3.8.6-3.8.7, 5.12.8, 14.1.4): a look composed through the REAL
/// Core composers (GearLook.For on the layered path, then LookOutfit.Finish through the one reflection helper) from the
/// shipped gear-layers.json and detail library and AR1a's toy outfits (tests/Game1.Core.Tests/fixtures/
/// gear-outfits-toy.json, installed in a scratch content root as its own header says), so every layered piece carries
/// its real instance, its real placement text and the one resolved look.
///
/// WHY STAND-IN GEOMETRY. The layer builder that turns an instance into kit forms is AR2a's, in a sibling sandbox; the
/// assembly's rules (which pieces mask which, how the gap shows, which pairs bake AO, which edges are exposed, how the
/// shares count) read the instance, the recipe's field and the mesh, never how the forms were made. So a layered piece
/// here is meshed (LookAssembler.MeshLayered) on the recipe of the revision-3 kit piece that covers the same body
/// region (the heavy chest's plate.torso for a cuirass, the mail chest's mail.torso for a hauberk), built by the
/// shipped PieceBuilder on the look's own build and head, sometimes with a fixture cut (a subtract part: the declared
/// gap). The real forms are exercised by the Armor=Gate cases, which run at SC-AR2 once AR2a has merged.
/// </summary>
internal static class LayeredLooks
{
    public const string Build = "standard";

    /// <summary>The long head: a piece-mode base (its recipe carries a lattice cell), so the LOD-H variant is the same
    /// lattice at half the cell, as F2c's makers make it.</summary>
    public const string Head = "long";

    public static readonly Lazy<GearDetailsConfig> Details = new(() =>
    {
        var (cfg, warning, _) = GearDetailsConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"gear-details.json did not load: {warning}");
        return cfg!;
    });

    public static string ToyOutfits => Path.Combine(BodyTestGates.GodotRoot, "tests", "Game1.Core.Tests", "fixtures", "gear-outfits-toy.json");

    private static readonly ConcurrentDictionary<string, GearLayersCatalog> Catalogs = new(StringComparer.Ordinal);

    /// <summary>A catalog over the shipped gear-layers.json and one outfits text (installed as an open-family file:
    /// the shipped scaffold files are left out, because they claim every slot and a slot claimed twice is dropped from
    /// both, RA fix 10), loaded with zero warnings and zero notices.</summary>
    public static GearLayersCatalog Catalog(string? outfitsText = null)
    {
        var text = outfitsText ?? File.ReadAllText(ToyOutfits);
        return Catalogs.GetOrAdd(text, _ =>
        {
            var root = Path.Combine(Path.GetTempPath(), "ar2b-looks-" + Guid.NewGuid().ToString("N"));
            var defs = Path.Combine(root, "Definitions.JSON");
            Directory.CreateDirectory(defs);
            try
            {
                File.Copy(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile), Path.Combine(defs, GearLayersConfig.LayersFile));
                File.WriteAllText(Path.Combine(defs, $"{GearLayersConfig.OutfitsPrefix}toy.json"), text);
                var (config, warning, notices) = GearLayersConfig.Load(root);
                Assert.True(config is not null && warning is null, $"the layered config did not load: {warning}");
                Assert.True(notices.Count == 0, string.Join("\n", notices));
                var (catalog, more) = GearLayersCatalog.Create(config!, PeopleShipped.Catalog.Value, Details.Value);
                Assert.True(more.Count == 0, string.Join("\n", more));
                return catalog;
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        });
    }

    public static LookContext Ctx(GearLayersCatalog catalog)
        => PeopleShipped.Context.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, Details.Value, catalog);

    /// <summary>D66's preview item of a slot's outfit at a tier.</summary>
    public static EquipmentItem Preview(string slot, string outfit, int tier, string material = "iron")
        => new()
        {
            ItemId = $"preview:{slot}:{outfit}:{tier}:{material}", Name = "Preview", Tier = tier, Rarity = "common", Slot = slot,
            Subtype = outfit, ItemType = "armor", Tags = new List<string>(),
        };

    /// <summary>Every slot's outfit composed and the whole look finished ONCE (one resolved LayeredLook), as PlayerLook
    /// finishes it.</summary>
    public static IReadOnlyList<LookPiece> Finished(GearLayersCatalog catalog, params (string Slot, string Outfit, int Tier)[] slots)
    {
        var ctx = Ctx(catalog);
        var worn = new List<LookPiece>();
        foreach (var (slot, outfit, tier) in slots)
        {
            var r = GearLook.For(Preview(slot, outfit, tier), slot, ctx);
            Assert.True(r.Layered, $"{slot}.{outfit} did not compose on the layered path: {string.Join("; ", r.Notices)}");
            worn.AddRange(r.Pieces);
        }
        return PeopleShipped.Finish(worn, Build, ctx);
    }

    public static LookRecipe Look(IReadOnlyList<LookPiece> pieces, bool muted = false)
    {
        var kit = PeopleShipped.Catalog.Value;
        return new LookRecipe
        {
            KitVersion = kit.KitVersion, Build = Build, Head = Head, SkinTone = kit.Player.Skin, HairTone = kit.Player.HairTone,
            UnderlayerTint = kit.Player.Underlayer, Muted = muted, ArmSplayDeg = 6f, Pieces = pieces,
            Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = true, DevMarker = false,
            Notices = Array.Empty<string>(),
        };
    }

    public static LookAssembler Assembler(ParallelOptions? par = null, GearLayersCatalog? catalog = null)
        => new(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted,
               PeopleShipped.Context.Value.Gear.SlotCodes, par ?? new ParallelOptions { MaxDegreeOfParallelism = 4 })
        {
            Details = Details.Value,
            Layers = (catalog ?? Catalog()).Config,
        };

    /// <summary>A FRESH recipe of a revision-3 kit piece on the look's build and head (PieceBuilder, its legacy placement
    /// through the one Finish): the stand-in geometry of a layered asset over the same region.</summary>
    public static BodyRecipe StandIn(string kitPieceId, string material = "iron")
    {
        var kp = PeopleShipped.Catalog.Value.Pieces[kitPieceId];
        var lp = PeopleShipped.Finish(new[] { PeopleShipped.Worn(kp, material) }, Build)[0];
        var built = PeopleShipped.Builder.Value.Build(KitCatalog.Planoman, Build, Head, lp, false);
        Assert.Null(built.InvalidReason);
        return built.Recipe;
    }

    /// <summary>A stand-in recipe with one subtract slab added (a DECLARED GAP, as a cut shell's fan or a patch's
    /// stopping short is): centred at <paramref name="centrePlan"/> with half extents <paramref name="halfPlan"/>, both
    /// in plan units, riding the recipe's first part's joint; its id and hash renamed so it never shares a cache key.</summary>
    public static BodyRecipe Cut(BodyRecipe r, Vector3 centrePlan, Vector3 halfPlan, string tag = "cut")
    {
        var rides = r.Parts.First(p => p.Op == PartOp.Union).Rides;
        var slab = new SlabDef($"{tag}.gap", PartKind.Slab, Fuse.Mass, PartOp.Subtract, null, 0f, r.Parts[0].Swatch, [], rides, null, 0f,
                               true, false, null, 0f, "", centrePlan, halfPlan, Quaternion.Identity, 0f, 0f);
        r.Parts = r.Parts.Append(slab).ToArray();
        r.EnemyId += "." + tag;
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>The LOD-H variant of a piece-mode recipe (F2c's makers' shape: the same parts and lattice origins, the first
    /// cell halved, its own id and hash), as LookAssemblerTests.HVariant builds it.</summary>
    public static BodyRecipe HVariant(BodyRecipe r)
    {
        Assert.NotNull(r.PieceCells);
        r.EnemyId += ".h";
        r.PieceCells = [r.PieceCells![0] / 2f, r.PieceCells[1], r.PieceCells[2]];
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>A layered piece of a finished look with its instance's kind replaced (a fixture: the same asset as a hang,
    /// a kind that never masks), its source rebuilt over the same outfit and look.</summary>
    public static LookPiece WithKind(LookPiece p, string kind)
    {
        var src = p.Source!;
        return p with { Source = new LayerSource(src.Outfit, src.Instance with { Kind = kind }, src.Look) };
    }

    /// <summary>A fresh base body of the look at <paramref name="lods"/>, plus its LOD-H variant when asked.</summary>
    public static BaseMesh Base(LookAssembler asm, bool levelH, params int[] lods)
    {
        var bm = asm.MeshBase(PeopleShipped.Kit.Value, Build, Head, lods.Length == 0 ? new[] { 0 } : lods);
        if (levelH) asm.MeshLevel(bm, "h", HVariant(PeopleShipped.Kit.Value.BaseRecipe(Build, Head)));
        return bm;
    }
}

/// <summary>
/// D117's masking for layered occluders (AR2b; spec 3.8.7, 5.13.2; review 2c RV4R2-85): the kappa-cell rule at LOD0-LOD2
/// (the slack measured outward along the inner vertex's normal, so a gap's wall takes the exact rule) and the exact rule
/// at LOD-H, the pair rule (a layered occluder masks the base and the lower strata and plies, never a revision-3 piece;
/// a revision-3 shell never masks a layered piece), the kinds that mask, and the keys (layered pairs under
/// LayeredMaskVersion 2, every legacy key byte for byte the old one).
/// Mutations (scratchpad/w13/appendixA/AR2b.md): the LOD0 slack made the exact rule; the LOD0 slack made isotropic
/// (field_P(v) &lt; kappa x cell alone, the first form of the rule, which closed the toy heavy's armhole); LayeredMaskVersion
/// passed as MaskVersion for layered pairs; CanMask letting a layered occluder mask a revision-3 piece.
/// </summary>
public class LayerMaskingTests
{
    private readonly ITestOutputHelper _out;

    public LayerMaskingTests(ITestOutputHelper output) => _out = output;

    private static readonly Lazy<IReadOnlyList<LookPiece>> HeavyChest = new(() => LayeredLooks.Finished(LayeredLooks.Catalog(), ("chestplate", "heavy", 3)));

    private static LookPiece Asset(string assetId) => HeavyChest.Value.Single(p => p.Source?.Instance.AssetId == assetId);

    [Fact]
    public void TheKappaCellRuleAtLodZeroAndTheExactRuleAtLodH()
    {
        var asm = LayeredLooks.Assembler();
        var bm = LayeredLooks.Base(asm, levelH: true, 0);
        var cuirass = Asset("rigid.cuirass");
        var plate = asm.MeshLayered(cuirass, LayeredLooks.StandIn("plate.torso"), false, lods: [0]);
        asm.MeshLevel(plate, "h", LayeredLooks.HVariant(LayeredLooks.StandIn("plate.torso")));
        Assert.True(plate.MasksUnder, "a cuirass (a patch) masks");
        Assert.True(LookAssembler.LayeredMasker(plate));

        foreach (var (level, li) in new[] { ("0", 0), ("h", 3) })
        {
            var mask = asm.MaskAt(plate, bm, li);
            var a = bm.LevelArrays(li);
            var tris = a.IndicesCcw.Concat(a.FlameIndicesCcw).ToArray();
            // The independent recount of each rule from the field itself (spec 3.8.7, D117): at LOD0 the kappa-cell slack
            // (half the level's cell) measured OUTWARD along the vertex's own normal - a vertex inside the plate, or in the
            // band under its slack with the plate's field inside at the point one slack outward of it, is covered - and
            // at LOD-H D28's measured threshold (inside by the facet error). Restated here apart from the assembler's own
            // test, with the band and the probe written out.
            var cellTiles = plate.TopologyOf(level)!.CellPlan * plate.LevelRecipe(li).Unit;
            var slack = (float)(LayeringRow.Defaults.MaskKappa * cellTiles);
            var threshold = li <= 2 ? slack
                                    : -(plate.LevelEpsilon(li) + (float)(LookAssembler.MaskMarginPlan * plate.Recipe.Unit));
            var field = plate.Field;
            bool Covered(int o)
            {
                var f = field(a.Positions[o]);
                if (li > 2) return f < threshold;
                return f < 0f || f < slack && field(a.Positions[o] + a.Normals[o] * slack) < 0f;
            }
            int removed = 0, nearOutside = 0, besideTheRim = 0;
            for (var t = 0; t < tris.Length / 3; t++)
            {
                var f = new[] { field(a.Positions[tris[3 * t]]), field(a.Positions[tris[3 * t + 1]]), field(a.Positions[tris[3 * t + 2]]) };
                var expect = Covered(tris[3 * t]) && Covered(tris[3 * t + 1]) && Covered(tris[3 * t + 2]);
                var got = (mask[t >> 6] & (1UL << (t & 63))) != 0;
                Assert.True(expect == got, $"level {level} triangle {t}: fields {string.Join(", ", f)} against {threshold}: expected removed={expect}");
                if (got) removed++;
                if (got && f.Any(x => x >= 0f)) nearOutside++;
                // A triangle wholly in the band (every vertex within the slack, none inside) that the plate does not stand
                // over: beside its rim, where an isotropic slack would have reached it.
                if (!got && f.All(x => x >= 0f && x < slack)) besideTheRim++;
            }
            _out.WriteLine($"level {level}: threshold {threshold:0.00000} tiles, {removed} of {tris.Length / 3} base triangles masked, {nearOutside} with a vertex just outside the plate, {besideTheRim} kept beside its rim within the slack");
            Assert.True(removed > 0, $"level {level}: the plate masks the torso under it");
            // The kappa-cell slack reaches no farther round the plate's rim (a gap's wall stands across the inner surface,
            // so a cut keeps its whole width): triangles wholly within the slack beside the rim are kept, where the
            // isotropic first form of the rule removed them. The plate is rigid, solid down to the body it rests on, so
            // the base under it is inside its field and no base vertex lies in the band UNDER it: the band clause
            // itself (a face standing over the stratum within half a cell) is shown on an analytic field by
            // TheSlackIsMeasuredAlongTheInnerNormal. The exact rule never removes a triangle with a vertex outside.
            if (li <= 2)
                Assert.True(besideTheRim > 0, "LOD0: the slack is measured along the normal, so a triangle beside the rim, within the slack but not under the plate, is kept");
            else Assert.Equal(0, nearOutside);
        }
    }

    /// <summary>
    /// The kappa-cell rule's vertex test on an analytic occluder (D117 as AR2b builds it): a flat plate filling
    /// 0 &lt;= y &lt;= 1 (field max(-y, y - 1), exact), so every case is known in closed form and the test is independent
    /// of any mesh. A vertex inside is covered; a vertex in the band under the plate's face (y = -0.3 slack, its normal
    /// toward the face) is covered, because the face stands within the slack over it and LOD0's facet sag could lay the
    /// face onto it; the same vertex with its normal ALONG the face (a gap's wall: the inner surface runs past the
    /// plate's edge, never under it) is kept, as is one with its normal away from the plate; a vertex beyond the slack
    /// is kept whatever its normal. Red under the slack made isotropic (the wall case removed) and under the slack made
    /// the exact rule (the band case kept).
    /// </summary>
    [Fact]
    public void TheSlackIsMeasuredAlongTheInnerNormal()
    {
        static float Plate(Vector3 p) => MathF.Max(-p.Y, p.Y - 1f);
        const float slack = 0.0111f;   // LOD0's kappa x cell on the toy heavy (0.5 x 0.0221 plan)
        var up = new Vector3(0, 1, 0);
        var across = new Vector3(1, 0, 0);
        Assert.True(LookAssembler.CoveredWithin(Plate, new Vector3(0, 0.5f, 0), up, slack), "inside the plate");
        Assert.True(LookAssembler.CoveredWithin(Plate, new Vector3(0, 0.001f, 0), -up, slack), "inside, whatever the normal");
        Assert.True(LookAssembler.CoveredWithin(Plate, new Vector3(0, -0.3f * slack, 0), up, slack),
                    "within the slack under the plate's face, the normal toward it: covered (the face can sag onto it)");
        Assert.False(LookAssembler.CoveredWithin(Plate, new Vector3(0, -0.3f * slack, 0), across, slack),
                     "within the slack, the normal along the face (a gap's wall): kept");
        Assert.False(LookAssembler.CoveredWithin(Plate, new Vector3(0, -0.3f * slack, 0), -up, slack),
                     "within the slack, the normal away from the plate: kept");
        Assert.False(LookAssembler.CoveredWithin(Plate, new Vector3(0, -1.5f * slack, 0), up, slack),
                     "beyond the slack: kept, whatever the normal");
    }

    [Fact]
    public void LayeredPairsHaveTheirOwnKeyAndLegacyKeysAreTheOldOnes()
    {
        Assert.Equal(1, LookAssembler.MaskVersion);
        Assert.Equal(2, LookAssembler.LayeredMaskVersion);
        var asm = LayeredLooks.Assembler();

        // A legacy look (the heavy chest of the revision-3 kit): every mask key cut is D28's, under MaskVersion 1.
        var legacyPieces = PeopleShipped.Finish(PeopleShipped.Catalog.Value.PiecesFor(PeopleShipped.Catalog.Value.Families["chestplate"]["heavy"], 1, -1)
                                                  .Select(id => PeopleShipped.Worn(PeopleShipped.Catalog.Value.Pieces[id], "iron")), LayeredLooks.Build);
        var legacy = LayeredLooks.Look(legacyPieces);
        var lbm = LayeredLooks.Base(asm, levelH: false, 0);
        var lpieces = legacy.Pieces.Select(p => asm.MeshPiece(PeopleShipped.Builder.Value, legacy.Build, legacy.Head, p, false, new[] { 0 })).ToArray();
        asm.Assemble(legacy, lbm, lpieces, 0);
        var legacyKeys = lpieces.Where(p => p.MasksUnder).Select(p => PieceBuilder.MaskKey(p.Recipe.Hash, 0, LookAssembler.MaskVersion)).ToHashSet();
        Assert.NotEmpty(lbm.Masks.Keys);
        Assert.All(lbm.Masks.Keys, k => Assert.Contains(k, legacyKeys));

        // A layered occluder's masks on the base are keyed under LayeredMaskVersion, never under MaskVersion.
        var bm = LayeredLooks.Base(asm, levelH: false, 0);
        var plate = asm.MeshLayered(Asset("rigid.cuirass"), LayeredLooks.StandIn("plate.torso"), false, lods: [0]);
        var look = LayeredLooks.Look([Asset("rigid.cuirass")]);
        asm.Assemble(look, bm, [plate], 0);
        Assert.Contains(PieceBuilder.MaskKey(plate.Recipe.Hash, 0, LookAssembler.LayeredMaskVersion), bm.Masks.Keys);
        Assert.DoesNotContain(PieceBuilder.MaskKey(plate.Recipe.Hash, 0, LookAssembler.MaskVersion), bm.Masks.Keys);
    }

    [Fact]
    public void ThePairRuleOrdersStrataAndPliesAndKeepsTheKitApart()
    {
        var asm = LayeredLooks.Assembler();
        var plate = asm.MeshLayered(Asset("rigid.cuirass"), LayeredLooks.StandIn("plate.torso"), false, lods: [0]);
        var hauberk = asm.MeshLayered(Asset("mail.hauberk"), LayeredLooks.StandIn("mail.torso"), false, lods: [0]);
        // The arming coat is wholly covered by the hauberk, so derived visibility (D116) drops it from the finished look;
        // its instance is still the outfit's, and a piece of it stands for "a soft stratum under the mail".
        var chest = Asset("mail.hauberk").Source!;
        var armingInst = chest.Outfit.Layers.Single(l => l.AssetId == "soft.arming");
        var armingPiece = Asset("mail.hauberk") with { PieceId = armingInst.PieceId, Source = new LayerSource(chest.Outfit, armingInst, chest.Look) };
        var arming = asm.MeshLayered(armingPiece, LayeredLooks.StandIn("mail.torso", "leather"), false, lods: [0]);
        var skirt = asm.MeshLayered(Asset("mail.skirt"), LayeredLooks.StandIn("mail.torso"), false, lods: [0]);
        var secondPlate = asm.MeshLayered(Asset("rigid.cuirass"), LayeredLooks.StandIn("plate.breast"), false, lods: [0]);
        var bm = LayeredLooks.Base(asm, levelH: false, 0);
        var kitShell = asm.MeshPiece(PeopleShipped.Builder.Value, LayeredLooks.Build, LayeredLooks.Head,
                                     PeopleShipped.Finish(new[] { PeopleShipped.Worn(PeopleShipped.Catalog.Value.Pieces["plate.torso"], "iron") }, LayeredLooks.Build)[0],
                                     false, new[] { 0 });
        Assert.True(kitShell.MasksUnder);

        Assert.True(LookAssembler.CanMask(plate, bm), "a layered occluder masks the base body");
        Assert.True(LookAssembler.CanMask(plate, hauberk), "rigid over mail");
        Assert.True(LookAssembler.CanMask(hauberk, arming), "mail over soft");
        Assert.False(LookAssembler.CanMask(hauberk, plate), "never a lower stratum over an upper one");
        Assert.False(LookAssembler.CanMask(plate, secondPlate), "two meshes of one asset never cut each other");
        // The mail skirt is the ply-1 asset over the ply-0 hauberk (D170); a hang never masks (D117), so the ply order is
        // read through the rule itself and through the skirt made a masking kind (a fixture).
        Assert.Equal(1, skirt.Instance!.Ply);
        Assert.False(skirt.MasksUnder);
        Assert.True(LookAssembler.Above(skirt.Instance!, hauberk.Instance!));
        Assert.False(LookAssembler.Above(hauberk.Instance!, skirt.Instance!));
        var skirtShell = asm.MeshLayered(LayeredLooks.WithKind(Asset("mail.skirt"), "shell"), LayeredLooks.StandIn("mail.torso"), false, lods: [0]);
        Assert.True(LookAssembler.CanMask(skirtShell, hauberk), "a ply-1 masker over the ply-0 asset of its stratum (D170)");
        Assert.False(LookAssembler.CanMask(hauberk, skirtShell));
        Assert.False(LookAssembler.CanMask(plate, kitShell), "a layered occluder never masks a revision-3 piece");
        Assert.False(LookAssembler.CanMask(kitShell, plate), "a revision-3 shell never masks a layered piece");
        Assert.True(LookAssembler.CanMask(kitShell, bm), "a revision-3 shell masks the base as before");

        // The kinds that mask (D117): MASS forms with an exact field; a hang, a strap and a drape never do; an
        // edge-module piece is DETAIL and never does.
        foreach (var kind in GearGrammar.LayerKinds)
        {
            var m = asm.MeshLayered(LayeredLooks.WithKind(Asset("rigid.cuirass"), kind), LayeredLooks.StandIn("plate.torso"), false, lods: [0]);
            Assert.Equal(LookAssembler.LayeredMaskerKinds.Contains(kind), m.MasksUnder);
            _out.WriteLine($"{kind}: masks={m.MasksUnder}");
        }
        Assert.DoesNotContain("hang", LookAssembler.LayeredMaskerKinds);
        Assert.DoesNotContain("strap", LookAssembler.LayeredMaskerKinds);
        Assert.DoesNotContain("drape", LookAssembler.LayeredMaskerKinds);
        var module = asm.MeshLayered(Asset("rigid.cuirass"), LayeredLooks.StandIn("plate.torso"), false,
                                     new LayeredPieceInfo { EdgeModuleOf = "edge.hem" }, [0]);
        Assert.False(module.MasksUnder, "an edge-module piece never masks");
    }
}
