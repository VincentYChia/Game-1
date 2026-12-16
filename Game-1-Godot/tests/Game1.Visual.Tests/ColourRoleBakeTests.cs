using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// F3 (PLAN review4 row F3: "a strap module's leather role on a worn piece bakes from the colourway: AR3-3's MISS notices
/// go to 0 on the heavy slice"; request AR3-3): every surface word of material-palette.json's surfaceRoles bakes through
/// the colour model on a worn piece, never the MISS magenta.
/// <list type="bullet">
/// <item>Each word, unit by unit (PieceBuilder.SurfaceSwatch): its colour role of the derived colourway of the piece's
/// material, banded by the slot and muted for a villager, exactly as a body surface is. An unknown word stays the loud
/// miss.</item>
/// <item>The AR3-3 fixture: the toy heavy leggings at T1 and T3 with a buckled strap (<c>strap buckle.D</c> at
/// <c>seam.back</c>) on each cuisse build with no swatch notice, and the strap's parts carry the leather swatch. The same
/// build with the palette's leather row removed (today's behaviour) draws the miss and says so: red.</item>
/// </list>
/// </summary>
public class ColourRoleBakeTests(ITestOutputHelper output)
{
    private const string MissNotice = "is not a surface the piece builder bakes";

    private static string HexOf(SwatchDef s)
    {
        static int B(float c) => (int)Math.Round(c * 255.0);
        return $"#{B(s.Srgb.R):X2}{B(s.Srgb.G):X2}{B(s.Srgb.B):X2}";
    }

    /// <summary>Every surface word bakes from the colour model (the strap role is the palette's leather, which grip and
    /// leather both bake, the haft dark wood, the fixed words their identity colours), banded by the slot and muted for a
    /// villager; a word outside the table is still the MISS magenta with its notice (D21).</summary>
    [Fact]
    public void EverySurfaceWordBakesFromTheColourModel()
    {
        var b = PeopleShipped.Builder.Value;
        var p = b.Palette;
        var band = p.ValueBands["LEGS"];
        foreach (var word in p.SurfaceRoleWords)
        {
            var notices = new List<string>();
            var sw = b.SurfaceSwatch(word, "iron", "LEGS", false, notices);
            output.WriteLine($"[surface] {word}: {HexOf(sw)} {sw.Mat} {string.Join(" | ", notices)}");
            Assert.Empty(notices);
            Assert.NotEqual(p.Flair.Miss, HexOf(sw));
        }
        string Expect(string hex, bool trim = false)
        {
            var c = LookColor.FromHex(hex);
            if (trim) c = c.ScaleValue(p.TrimValue);
            return c.ScaleValue(band).ToHex();
        }
        var n = new List<string>();
        Assert.Equal(Expect(p.Materials["leather"].Hex), HexOf(b.SurfaceSwatch("leather", "iron", "LEGS", false, n)));
        // A grip is the strap role, the palette's leather: the colour the held path bakes every grip in (F9: the
        // dead HeldBuilder.GripMaterial constant this line read is deleted, a held grip now reading the same
        // "strap" role material-palette.json's colourways.derived names here, "leather"), so a worn grip and a
        // held grip are one colour (review rv-S2.F3, finding 3). Were surfaceRoles.grip the cord (the dark lacing
        // leather) the two paths would split and this line is red.
        Assert.Equal(Expect(p.Materials["leather"].Hex), HexOf(b.SurfaceSwatch("grip", "iron", "LEGS", false, n)));
        Assert.Equal(Expect(p.Materials["wood_dark"].Hex), HexOf(b.SurfaceSwatch("haft", "iron", "LEGS", false, n)));
        Assert.Equal(Expect(p.Fixed["fur_dark"].Hex), HexOf(b.SurfaceSwatch("fur_dark", "iron", "LEGS", false, n)));
        // body and trim keep their own path, byte for byte (the Legacy bake).
        Assert.Equal(Expect(p.Materials["iron"].Hex), HexOf(b.SurfaceSwatch("body", "iron", "LEGS", false, n)));
        Assert.Equal(Expect(p.Materials["iron"].Hex, trim: true), HexOf(b.SurfaceSwatch("trim", "iron", "LEGS", false, n)));
        // A villager's strap is muted like the rest of the look (D20).
        Assert.Equal(RoleTints.Mute(Expect(p.Materials["leather"].Hex), b.Muted), HexOf(b.SurfaceSwatch("leather", "iron", "LEGS", true, n)));
        Assert.Empty(n);
        // An unknown word stays the loud miss.
        var miss = new List<string>();
        Assert.Equal(p.Flair.Miss, HexOf(b.SurfaceSwatch("felted", "iron", "LEGS", false, miss)));
        Assert.Contains(miss, x => x.Contains(MissNotice, StringComparison.Ordinal));
    }

    /// <summary>The toy heavy figure at <paramref name="tier"/> with a buckled strap (the strap module's <c>buckle.D</c>
    /// variant, role leather) at <c>seam.back</c> of each cuisse, the row AR3 had to remove: each cuisse's instance with
    /// the call appended, built through the one layered meshing chain with <paramref name="builder"/>.</summary>
    private static List<(string Piece, PieceResult Result)> StrappedCuisses(int tier, PieceBuilder builder)
    {
        var catalog = LayeredBench.Toy;
        var look = LayeredBench.HeavyLook(tier);
        // W9 (request W9-2 item 2): the strap paints at LOD0 since W9 (at LOD-H only the stop-gap's capped relief,
        // QUESTIONS 10 (b)); the bake is about the strap's SWATCH, so it is read on the strap's relief form
        // (DetailFixture.ReliefLib), whose parts carry it.
        var details = DetailFixture.ReliefLib.Value;
        var built = new List<(string, PieceResult)>();
        foreach (var cuisse in look.Layers.Where(l => GearLayers.BaseOf(l.AssetId) == "rigid.cuisse.X"))
        {
            var call = new DetailCall("strap", "buckle.D", cuisse.AssetId, "seam.back", 1, new JsonObject());
            var inst = cuisse with { Details = cuisse.Details.Append(call).ToList() };
            var place = LayeredBench.Placement(look, inst, catalog.Config);
            var a = LayeredMeshing.BuildAsset(inst, place, LayeredBench.Body, PeopleShipped.Kit.Value, catalog, details);
            var lp = new LookPiece(inst.PieceId, inst.Material, inst.Ord, "LEGS", inst.Surface, inst.EquipSlot, place.Format())
            {
                Tier = inst.Tier, Stratum = inst.Stratum, Ply = inst.Ply,
            };
            foreach (var piece in a.Dressed.Pieces)
                built.Add((piece.Id, LayeredMeshing.BuildPiece(builder, LayeredBench.Body, piece, lp, false, (float)details.Levels.SharpDeg)));
        }
        Assert.True(built.Count > 0, "the toy heavy figure has no cuisse to strap");
        return built;
    }

    /// <summary>
    /// AR3-3's done-when, as PLAN row F3 restates it: the strap row on the heavy leggings builds at T1 and T3 with no
    /// <c>[people] swatch</c> notice, and the strap's parts carry the leather swatch. The red half: the same build with a
    /// palette whose surfaceRoles lacks <c>leather</c> (today's piece builder, which baked body, trim and hum only) draws the
    /// MISS magenta and says so.
    /// </summary>
    [Fact]
    public void ABuckledStrapOnACuisseBakesLeatherNotTheMiss()
    {
        var shipped = PeopleShipped.Builder.Value;
        var p = shipped.Palette;
        var leather = LookColor.FromHex(p.Materials["leather"].Hex).ScaleValue(p.ValueBands["LEGS"]).ToHex();
        foreach (var tier in new[] { 1, 3 })
        {
            var built = StrappedCuisses(tier, shipped);
            var misses = built.SelectMany(b => b.Result.Notices).Where(x => x.Contains(MissNotice, StringComparison.Ordinal)).ToList();
            var withLeather = built.Where(b => b.Result.Recipe.Palette.ContainsKey("leather")).ToList();
            output.WriteLine($"[ar3-3] T{tier}: {built.Count} pieces, {withLeather.Count} carry the leather swatch, swatch miss notices {misses.Count}");
            Assert.Empty(misses);
            Assert.True(withLeather.Count > 0, $"T{tier}: no piece carries a leather surface, so the strap did not place");
            foreach (var (_, r) in withLeather) Assert.Equal(leather, HexOf(r.Recipe.Palette["leather"]));
        }

        var json = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", MaterialPaletteConfig.FileName)))!;
        json["surfaceRoles"]!.AsObject().Remove("leather");
        var before = new PieceBuilder(PeopleShipped.Kit.Value, MaterialPaletteConfig.Parse(json.ToJsonString()), PeopleShipped.Npc.Value.Muted);
        var red = StrappedCuisses(3, before).SelectMany(b => b.Result.Notices).Count(x => x.Contains(MissNotice, StringComparison.Ordinal));
        output.WriteLine($"[ar3-3] without the leather row: {red} swatch miss notices");
        Assert.True(red > 0, "the strap's leather role draws no miss even without its row: the check reads nothing");
    }
}
