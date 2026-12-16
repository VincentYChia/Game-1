using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// CR2 (the owner's 2026-12-09 catalog review: "exclude things like limbs, then count wings as a limb ... for a system
/// approach to different body shapes"; confirmed a scoped fix, not the full body-shape generalization): widens
/// <c>LayeredComposer.EnclosesLimb</c> (<c>StrataPlacer.cs</c>; the Core-side duplicate of the engine's
/// <c>AssetField.PeopleField.Encloses</c>, which <c>EnclosesHostTests</c> already pins for <c>arm.*</c>/<c>leg.*</c>
/// via a <c>part:leg.X</c> coverage fixture) from an <c>arm.*</c>/<c>leg.*</c> prefix match to also treat a
/// <c>wing.*</c> part as a limb tube, so a detail row hosted by <c>{ "encloses": "limb" }</c> (<c>GearGrammar</c>'s
/// <c>encloses</c> host kind, <see cref="CoverCell"/>-based, by design: Core never references Godot, so it cannot ask
/// a part's real bone role the way the engine's <c>BodyField.RoleIs</c> can) reaches a wing tube too.
///
/// <see cref="CoverCell"/> records are built BY HAND here, not through <see cref="LayerCoverage.Compile"/>: that
/// compiler validates every <c>part:</c> selector against the live <c>GearLayersConfig</c>'s region table (no shipped
/// or toy config declares a <c>wing.*</c> region yet, by design - request D0-4's own notice is exactly "a wing part
/// rides a joint no region rides"), which is a content-authoring question CR2 does not touch. A direct
/// <see cref="CoverCell"/> is the mechanism's own input either way (<c>LayerCoverage.Compile</c> is just one way to
/// build one), so this is still "a fixture gear piece ... with no race-specific authoring": no race's JSON, no region
/// table, and no new content file is read.
/// </summary>
public class WingEnclosesLimbTests
{
    private readonly ITestOutputHelper _out;
    public WingEnclosesLimbTests(ITestOutputHelper output) => _out = output;

    /// <summary>A full-round tube over s in [0.2, 0.7] of <paramref name="part"/>: every sampled station inside that
    /// span holds a full 360 degrees, so <c>EnclosesLimb</c>'s &gt;180-degree test is satisfied at the first station
    /// it reaches without depending on any other part of its algebra.</summary>
    private static CoverCell[] Tube(string part) => [new CoverCell(part, 0.2, 0.7, 0, 360, false)];

    /// <summary>The reflected handle on Core's internal <c>Game1.Core.Looks.LayeredComposer.EnclosesLimb</c>, the same
    /// technique <c>BodyFieldTests.CoreEnclosesLimb</c> already uses for the F2-1(b) agreement test (Core grants no
    /// InternalsVisibleTo, so a second copy of the rule is never written to reach it).</summary>
    private static readonly Lazy<System.Reflection.MethodInfo> CoreEnclosesLimbMethod = new(() =>
    {
        var t = typeof(LayerInstance).Assembly.GetType("Game1.Core.Looks.LayeredComposer", throwOnError: true)!;
        return t.GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .SingleOrDefault(m => m.Name == "EnclosesLimb" && m.GetParameters().Length == 2)
            ?? throw new InvalidOperationException("Game1.Core.Looks.LayeredComposer.EnclosesLimb(IReadOnlyList<CoverCell>, GearLayersConfig?) is gone; WingEnclosesLimbTests has nothing to call");
    });

    private static bool CoreEnclosesLimb(IReadOnlyList<CoverCell> cover) => (bool)CoreEnclosesLimbMethod.Value.Invoke(null, new object?[] { cover, null })!;

    /// <summary>CR2's own done-when, read at the exact function it names: a <c>wing.*</c> tube now reads as enclosing
    /// a limb, precisely as <c>arm.*</c>/<c>leg.*</c> already did (additive, never a loosened match - an unrelated
    /// part prefix still reads as enclosing nothing).</summary>
    [Fact]
    public void AWingPrefixedTubeEnclosesALimbAndTheExistingPrefixesStillDo()
    {
        Assert.True(CoreEnclosesLimb(Tube("wing.R")), "a wing.* tube should now read as enclosing a limb, as leg.*/arm.* already do");
        Assert.True(CoreEnclosesLimb(Tube("wing.L")), "the left side must read the same way as the right");
        Assert.True(CoreEnclosesLimb(Tube("leg.R")), "the existing leg.* reading must still hold (additive change)");
        Assert.True(CoreEnclosesLimb(Tube("arm.L")), "the existing arm.* reading must still hold (additive change)");
        Assert.False(CoreEnclosesLimb(Tube("torso")), "an unrelated part must still read as enclosing nothing");
        Assert.False(CoreEnclosesLimb(Tube("wingarm")), "a part that merely starts with the role word but not the 'wing.' prefix must not match");
        _out.WriteLine("wing.R, wing.L, leg.R, arm.L enclose a limb; torso and 'wingarm' (no dot) do not");
    }
}
