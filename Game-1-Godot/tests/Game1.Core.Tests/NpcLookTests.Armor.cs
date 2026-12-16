using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

// The worn cases of NpcLookTests (people spec 14.1.2.5, D180; split out by F1b): the Battle Master's step-3 chest,
// tabard, emblem and step-2 pieces, and the villagers' worn props (moved here by SC-F1 out of PropsHaveMaterials,
// review-2 note N5), which the armor track's cut-over (AR8) re-types when the layered kit replaces the legacy families
// and the worn props become layered assets (D183). The held case is in NpcLookTests.Held.cs (WE9); the fixtures,
// helpers and every other case stay in NpcLookTests.cs, frozen after F1, so the two cut-overs never write one file.
public partial class NpcLookTests
{
    /// <summary>The Battle Master (combat_trainer: guard, veteran, the guild:hubtown_militia emblem): a step-3 chest
    /// under the tabard, the tabard hiding the front hems and the chest-front pieces (D85), his emblem front and
    /// back, and a step-2 helm, leggings and boots, where the veteran bonus shows.</summary>
    [Fact]
    public void TheBattleMasterWearsHisEmblem()
    {
        var table = Table;
        var facts = NpcLook.FactsOf(Npcs.Value.Npcs["combat_trainer"]);
        var look = NpcLook.For(facts, Ctx, table, false);
        foreach (var p in look.Pieces) _out.WriteLine($"{p.Layer} {p.Slot,-10} {p.PieceId,-26} {p.Material,-14} '{p.Param}'");
        Assert.Empty(look.Notices);
        var i = table.IndexOf("guild:hubtown_militia");
        var shape = Ctx.Npc.Emblems.Shapes[i];
        Assert.Contains(look.Pieces, p => p.PieceId == "faction.tabard" && p.Material == $"tabard.{i}");
        Assert.Contains(look.Pieces, p => p.PieceId == "faction.tabard.flap.R" && p.Material == $"tabard.{i}");
        Assert.Contains(look.Pieces, p => p.PieceId == $"faction.emblem.{shape}" && p.Material == $"emblem.{i}");
        Assert.Contains(look.Pieces, p => p.PieceId == $"faction.emblem.{shape}.back" && p.Material == $"emblem.{i}");
        foreach (var hidden in new[] { "padded.lacing", "mail.breast", "padded.skirt.F.R", "mail.skirt.F.R", "mail.tier.30.R", "padded.skirt.D.R" })
            Assert.DoesNotContain(look.Pieces, p => p.PieceId == hidden);
        // Veteran: chest step 3 (2 + 1), helm, leggings and boots step 2 (1 + 1).
        Assert.Contains(look.Pieces, p => p.PieceId is "padded.puff.R" or "mail.tippet.R");
        Assert.Contains(look.Pieces, p => p.PieceId == "helm.open.rim");
        Assert.Contains(look.Pieces, p => p.PieceId == "trousers.kneeband.R");
        Assert.Contains(look.Pieces, p => p.PieceId == "boot.band.R");
        // The emblem sits on the tabard's chest, its seat reading the chest shell under it.
        Assert.NotEqual("", look.Pieces.Single(p => p.PieceId == $"faction.emblem.{shape}").Param);
        // A frontier village guard wears no tabard.
        var frontier = NpcLook.For(Template("Guard", "f:1", "frontier"), Ctx, table, false);
        Assert.DoesNotContain(frontier.Pieces, p => p.PieceId.StartsWith("faction.", StringComparison.Ordinal));
    }

    /// <summary>DAT-11, its worn half (split out of PropsHaveMaterials by SC-F1, review-2 note N5; the assertions are the
    /// ones it carried): every role's worn prop (a preset prop not held in "main" or "off") is a piece of the look in its
    /// own fixed material, never "unknown", and the keeper's apron comes with its flaps. AR8 re-types the piece ids when
    /// the worn props become layered assets (D183).</summary>
    [Fact]
    public void WornPropsHaveMaterials()
    {
        var table = Table;
        foreach (var (role, preset) in Ctx.Npc.Presets)
        {
            var look = NpcLook.For(FactsFor(role, "p"), Ctx, table, false);
            Assert.Empty(look.Notices);
            foreach (var (where, propId) in preset.Props)
                if (where is not ("main" or "off"))
                    Assert.Contains(look.Pieces, p => p.PieceId == propId && p.Material != "unknown");
        }
        var keeper = NpcLook.For(new NpcFacts { Id = "k", LookSeed = "k", SettlementRole = "Keeper" }, Ctx, table, false);
        Assert.Contains(keeper.Pieces, p => p.PieceId == "prop.apron.flap.R");
        Assert.Contains(keeper.Pieces, p => p.PieceId == "prop.apron.flap.L");
    }
}
