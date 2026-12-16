using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// The anchor names each generator publishes, and a walk that checks a whole spec tree against them
/// WITHOUT building it.
///
/// Building is how the game finds an unbound bind, and out here building one is fatal: the
/// assembler's report ends in GD.PushWarning, which kills a headless process outright. So the claim
/// "every bind this spec makes can resolve" is asserted structurally in-process, and the executable
/// claim - that the miss is counted rather than dropped - is left to the out-of-process probe. The
/// two together cover what one of them alone cannot.
///
/// The published set mirrors Scaffold.Field exactly: every scaffold contributes CENTER, an open
/// curve adds ORIGIN and TIP, a closed one adds SURFACE, and each generator names its own path.
/// </summary>
internal static class Anchors
{
    internal static string[] PublishedBy(GenKind gen) => gen switch
    {
        GenKind.Circle => new[] { "RIM", "SURFACE", "CENTER" },
        GenKind.Beam => new[] { "SPINE", "ORIGIN", "TIP", "CENTER" },
        GenKind.Arc => new[] { "ARC-EDGE", "APEX", "CENTER" },
        _ => new[] { "POINT", "CENTER" },
    };

    internal static void AssertAllBindsResolve(VisualSpec spec, string what)
    {
        var published = PublishedBy(spec.Gen);
        foreach (var b in spec.Binds)
        {
            Assert.True(b.Anchor == "*" || published.Contains(b.Anchor),
                $"{what}: a {spec.Gen} publishes [{string.Join(", ", published)}] but a {b.Mode} bind asks for " +
                $"'{b.Anchor}' - that decorator would be dropped, with nothing on screen to say so");

            // OVER needs a surface, which only a closed generator produces. A ring decorated OVER its
            // face is fine; a beam is not, and the anchor NAME alone would not have caught it.
            if (b.Mode == BindMode.Over)
                Assert.True(spec.Gen == GenKind.Circle,
                    $"{what}: an OVER bind needs a SURFACE and a {spec.Gen} publishes none");

            AssertAllBindsResolve(b.Child, what);
        }
    }
}
