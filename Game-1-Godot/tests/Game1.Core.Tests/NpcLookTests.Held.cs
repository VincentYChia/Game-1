using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

// The held case of NpcLookTests (people spec 14.1.2.5, D180; split out by F1b): the villagers' held props, whose
// positional HeldLook (the guard's spear) the weapons track's cut-over (WE9) re-types when HeldLook gains the grammar
// fields of spec 4.9.2. The worn cases are in NpcLookTests.Armor.cs (AR8): the Battle Master's gear, and the worn props
// (the keeper's apron and its flaps), which SC-F1 moved there out of this case (review-2 note N5): a worn prop becomes a
// layered asset composed through gear-layers.json's `props` table (D183), so AR8 re-types it, and a worn assertion left
// here would go red at AR8 in a file only WE9 may write. The fixtures, helpers and every other case stay in
// NpcLookTests.cs, frozen after F1, so the two cut-overs never write one file.
public partial class NpcLookTests
{
    /// <summary>DAT-11, its held half: every held prop names a real material, and every role shows its distinct held
    /// prop in the hand its preset names (D75). The worn half is WornPropsHaveMaterials (NpcLookTests.Armor.cs).</summary>
    [Fact]
    public void PropsHaveMaterials()
    {
        foreach (var (id, prop) in Ctx.Weapons.Props)
        {
            Assert.False(string.IsNullOrEmpty(prop.Material), id);
            Assert.NotEqual("unknown", prop.Material);
            Assert.True(Ctx.Palette.Materials.ContainsKey(prop.Material), $"{id}: {prop.Material}");
        }
        var table = Table;
        foreach (var (role, preset) in Ctx.Npc.Presets)
        {
            var look = NpcLook.For(FactsFor(role, "p"), Ctx, table, false);
            Assert.Empty(look.Notices);
            Assert.All(look.Held, h => Assert.True(Ctx.Palette.Materials.ContainsKey(h.Material) && h.Material != "unknown", $"{role} {h}"));
            foreach (var (where, propId) in preset.Props)
                if (where is "main" or "off") Assert.Contains(look.Held, h => h.Family == propId && h.Hand == where && h.PoseClass == "prop");
        }
        // The guard's spear: the preset's class, step and material, held in both hands at its default.
        var guard = NpcLook.For(new NpcFacts { Id = "g", LookSeed = "g", SettlementRole = "Guard" }, Ctx, table, false);
        Assert.Equal(new[] { new HeldLook("main", "spear", 1, 0, "iron", "", "spaced:-0.45", false, "spear") }, guard.Held);
    }
}
