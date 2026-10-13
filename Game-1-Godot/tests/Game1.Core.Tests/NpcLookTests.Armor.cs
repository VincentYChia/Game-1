using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

// The worn case of NpcLookTests (people spec 14.1.2.5, D180; split out by F1b, unchanged): the Battle Master's step-3
// chest, tabard, emblem and step-2 pieces, which the armor track's cut-over (AR8) re-types when the layered kit
// replaces the legacy families. The held case is in NpcLookTests.Held.cs (WE9); the fixtures, helpers and every other
// case stay in NpcLookTests.cs, frozen after F1, so the two cut-overs never write one file.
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
}
