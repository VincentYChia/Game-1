using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Visual.Tests;

// The held half of LookHashTests (people spec 14.1.2.5, D180; split out by F1b, its value unchanged): the weapons
// track's cut-over (WE9) re-types the held entry of the canonical text here (spec 4.9.2 appends the grammar tokens once
// Grammar > 0), while the case that reads it, OneLooksCanonicalTextIsTyped, sits in LookHashTests.Armor.cs with the worn
// text the armor track's cut-over re-types. One fact, one file, one owner: neither cut-over edits the other's file.
public partial class LookHashTests
{
    /// <summary>The held entry of FullText for the shipped iron shortsword in the main hand (spec 4.1): a versatile
    /// sword_1h at step 1, variant 0, in iron, no focus, held on the hilt at -0.12, the off hand free, posed as sword_1h.
    /// Typed by hand, exactly the literal OneLooksCanonicalTextIsTyped carried before the split.</summary>
    private const string IronShortswordHeld = "held=main:sword_1h:1:0:iron::hilt:-0.12:0:sword_1h";

    /// <summary>Review-2 note N3: HeldLook.KeyText is the one writer of a held entry's text, so the held segment of the
    /// typed look's FullText is exactly "held=" and its entries' KeyText joined, and for the shipped iron shortsword that is
    /// the typed literal above. The mutation that turns it red: a KeyText that drops or reorders a field (PoseClass), or a
    /// FullText that formats the entry inline again.</summary>
    [Fact]
    public void HeldTextIsKeyText()
    {
        var eq = new EquipmentManager();
        eq.Slots["helmet"] = Item("steel_helm");
        eq.Slots["mainHand"] = Item("iron_shortsword");
        var look = PlayerLook.For(eq, new PlayerLookState(null), Ctx.Value);
        var full = look.FullText();
        var at = full.IndexOf("|held=", StringComparison.Ordinal) + 1;
        var segment = full[at..full.IndexOf("|flair=", at, StringComparison.Ordinal)];
        Assert.Equal("held=" + string.Join(",", look.Held.Select(h => h.KeyText())), segment);
        Assert.Equal(IronShortswordHeld, segment);
    }
}
