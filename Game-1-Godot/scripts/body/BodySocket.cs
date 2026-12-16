using Godot;

namespace Game1.Godot;

// Engine-free (spec 2.2): Godot math types only - no GD.* call, no Node, no engine service. This file
// is linked into both visual test projects, where a GD call would kill the process outright.

/// <summary>
/// The closed socket vocabulary (spec D9): the named points on a body where a strike may take its
/// root. APEX is body-only - it anchors the nameplate and is never named by an attack-rig row.
///
/// There are NO aliases. "HAND.R means LIMB.F" would be a silent substitute; instead every rig row
/// declares an ordered preference list ending in a universal socket, and <see cref="BodySockets.Pick"/>
/// makes the one choice, explicitly and testably, for both the rig and the body.
/// </summary>
public enum BodySocket { Maw, HandR, HandL, Base, Core, Tail, LimbF, LimbR, Apex }

/// <summary>
/// Which body degree of freedom carries a strike's verb (spec D10, 5.7). Declared per rig row, with
/// fixed substitutions when a plan cannot perform a style. None exists only as the unset value: a
/// shipped rig row that still reads None has not declared its style, and the rig tests reject it.
/// </summary>
public enum StrikeStyle { None, Aim, AimBoth, WhipOver, Spin, Stomp, Surge, Brace, Bulge }

public static class BodySockets
{
    /// <summary>
    /// The sockets every body plan publishes, so a preference list that ends in one of these always
    /// resolves. A readonly field over a mutable array because the spec pins this shape; nothing may
    /// write through it.
    /// </summary>
    public static readonly BodySocket[] Universal = { BodySocket.Maw, BodySocket.Core, BodySocket.Base };

    /// <summary>The data spelling, as rig rows and species rows write it. Throws on a value outside
    /// the enum rather than inventing a name: a cast integer that printed as some plausible socket
    /// would be exactly the silent default this vocabulary exists to prevent.</summary>
    public static string Name(BodySocket s) => s switch
    {
        BodySocket.Maw => "MAW",
        BodySocket.HandR => "HAND.R",
        BodySocket.HandL => "HAND.L",
        BodySocket.Base => "BASE",
        BodySocket.Core => "CORE",
        BodySocket.Tail => "TAIL",
        BodySocket.LimbF => "LIMB.F",
        BodySocket.LimbR => "LIMB.R",
        BodySocket.Apex => "APEX",
        _ => throw new ArgumentOutOfRangeException(nameof(s), (int)s, "not a BodySocket"),
    };

    /// <summary>Exact, case-sensitive parse of the data spelling. "hand.r" or "HandR" is a typo in
    /// data and must fail loudly at load, not be forgiven into a socket the author did not write.</summary>
    public static bool TryParse(string name, out BodySocket s)
    {
        switch (name)
        {
            case "MAW": s = BodySocket.Maw; return true;
            case "HAND.R": s = BodySocket.HandR; return true;
            case "HAND.L": s = BodySocket.HandL; return true;
            case "BASE": s = BodySocket.Base; return true;
            case "CORE": s = BodySocket.Core; return true;
            case "TAIL": s = BodySocket.Tail; return true;
            case "LIMB.F": s = BodySocket.LimbF; return true;
            case "LIMB.R": s = BodySocket.LimbR; return true;
            case "APEX": s = BodySocket.Apex; return true;
            default: s = default; return false;
        }
    }

    /// <summary>
    /// First preference the predicate accepts; null if none. THE ONE picker: the rig (choosing where
    /// to root the drawn limb) and the body (choosing which chain carries the pose) both call this with
    /// the same list and the same publication answer, so the two can never pick different sockets.
    /// Null is returned rather than a fallback socket: a list that resolves nothing is a data error the
    /// caller must report, and a quietly supplied default would hide it.
    /// </summary>
    public static BodySocket? Pick(ReadOnlySpan<BodySocket> prefs, Func<BodySocket, bool> published)
    {
        ArgumentNullException.ThrowIfNull(published);
        foreach (var s in prefs)
            if (published(s)) return s;
        return null;
    }
}

/// <summary>
/// What a body offers the renderer (spec D46). CreatureBody implements it; the player has none.
///
/// Two members rather than one nullable resolver, because a single "Vector3? For(socket)" gave null
/// two meanings - "this plan has no such socket", which is routine, and "the body is gone", which is
/// a bug - and a caller could not tell them apart. Publication is asked separately and is fixed for
/// the body's life, so it is never probed by reading a position.
/// </summary>
public interface IBodySocketSource
{
    /// <summary>Plan-level publication: fixed for the body's life, never null-probed.</summary>
    bool Publishes(BodySocket s);

    /// <summary>This tick's world point; null only when the body was freed.</summary>
    Vector3? SocketWorld(BodySocket s);
}
