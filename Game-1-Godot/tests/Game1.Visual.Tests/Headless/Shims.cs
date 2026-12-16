using Godot;

namespace Game1.Godot;

// ---------------------------------------------------------------------------------------------
// THE TWO SEAMS THIS SUITE HAD TO CUT, AND WHY EACH IS SAFE.
//
// The linked sources compile against two names that live in FILES full of engine code, even though
// the names themselves are engine-free. Pulling those files in whole would drag Node-derived types
// and VfxBudget's node ceiling into a headless process, where they cannot load.
//
// A hand-copied declaration is a lie waiting to happen: it agrees with the source on the day it is
// written and diverges silently forever after. So neither of these is trusted - ShimFidelityTests
// reads the real source files and fails if this file has drifted from them. That is the difference
// between a shim and a fork.
// ---------------------------------------------------------------------------------------------

/// <summary>
/// Stands in for scripts/SkillVfx.cs, whose real declaration is `partial class SkillVfx : Node3D`.
/// The Assembler calls exactly one member of it - ColorFor - and the real ColorFor is a one-line
/// delegation to <see cref="VisualTheme"/>, reproduced verbatim below. Every other member of that
/// class builds meshes and tweens and could not run without a scene tree.
/// </summary>
public static class SkillVfx
{
    public static Color ColorFor(IEnumerable<string> tags) => VisualTheme.ColorFor(tags);
}

/// <summary>
/// Stands in for the enum at the top of scripts/SkillDelivery.cs, whose other type in that file is a
/// Node3D that reserves from the VFX budget. SkillGrammar names every member of this enum, so the
/// member LIST is the contract the fidelity test pins: a member added to the real enum and not here
/// would leave this suite testing a grammar the game does not have.
/// </summary>
public enum DeliveryKind
{
    None,
    Bolt,
    Lance,
    Lob,
    Descend,
    Rush,
}
