using Godot;
using Game1.Core.Combat.Sweep;

namespace Game1.Godot;

/// <summary>
/// THE ONE-WAY BRIDGE: hit scaffold → render geometry.
///
/// The designer's ask #3 — "the attack animation should be the exact same as the attack; if I swing,
/// the hitbox should be along the visual distance" — is satisfied structurally rather than by
/// discipline: the renderer does not own an attack shape at all. It is handed the SAME
/// <see cref="SweepSpec"/> the kernel is testing and derives its geometry from it, at the same
/// progress u. There is no second set of numbers that could drift.
///
/// The arrow only points this way. <c>Game1.Core</c> has no Godot reference, so no render concern
/// (tessellation, budget refusal, LOD) can reach the hit test. The VFX budget may thin, degrade or
/// drop everything here and the attack still lands identically — which is what makes the swept
/// hitbox safe to make pretty.
///
/// Coordinates: the sim is top-down 2D in tiles, angles in degrees with 0 = +x and 90 = +y. Godot is
/// 3D with the ground on XZ, so sim (x, y) ↦ world (x, height, y) and an angle maps to
/// (cos θ, 0, sin θ). Height is presentation-only; the kernel's height gate is separate data.
/// </summary>
public static class SweepVisual
{
    /// <summary>Samples along a rendered arc. Render-only: changing it cannot change a hit.</summary>
    private const int ArcSamples = 28;

    public static Vector3 ToWorld(double simX, double simY, float height = 0f) =>
        new((float)simX, height, (float)simY);

    private static Vector3 Polar(SweepSpec s, double angleDeg, double radius, float height) =>
        ToWorld(s.OriginX + Math.Cos(Mathf.DegToRad((float)angleDeg)) * radius,
                s.OriginY + Math.Sin(Mathf.DegToRad((float)angleDeg)) * radius, height);

    /// <summary>
    /// The TELEGRAPH: the full region the attack will pass through, drawn during windup.
    /// Because it is compiled from the same spec, "what you see is exactly where the front will
    /// pass" is a property of the code, not a promise — the theory's "a tell, never a betrayal".
    /// </summary>
    public static Scaffold Footprint(SweepSpec s, float height = 0.06f) => Region(s, 0.0, 1.0, height, "FOOTPRINT");

    /// <summary>The region swept SO FAR (0 → u): the trailing ribbon behind the blade.</summary>
    public static Scaffold Swept(SweepSpec s, double u, float height = 0.06f) => Region(s, 0.0, u, height, "SWEPT");

    /// <summary>
    /// The LIVE FRONT at progress u — the only part that is currently dangerous. Everything the
    /// blade has already passed is inert, and everything ahead has not arrived; drawing the front
    /// distinctly is what teaches the player that rule.
    /// </summary>
    public static Scaffold Front(SweepSpec s, double u, float height = 0.08f)
    {
        var sc = new Scaffold();
        switch (s.Kind)
        {
            case SweepKind.Arc:
            {
                var a = SweepSystem.BladeAngle(s, u);
                var blade = new PolyCurve { Name = "BLADE" };
                blade.Pts.Add(Polar(s, a, Math.Max(0, s.InnerRadius), height));
                blade.Pts.Add(Polar(s, a, s.Radius, height));
                sc.Curves.Add(blade);
                sc.Points.Add(new ScaffoldPoint
                { Name = "TIP", P = Polar(s, a, s.Radius, height), Radius = 0.10f });
                break;
            }
            case SweepKind.Disc:
            {
                var rim = new PolyCurve { Name = "RIM", Closed = true };
                for (var i = 0; i < ArcSamples; i++)
                    rim.Pts.Add(Polar(s, 360.0 * i / ArcSamples, s.Radius * u, height));
                sc.Curves.Add(rim);
                break;
            }
            case SweepKind.Line:
            case SweepKind.Point:
            {
                var tip = Polar(s, s.FacingDeg, s.Radius * u, height);
                sc.Points.Add(new ScaffoldPoint { Name = "TIP", P = tip, Radius = 0.12f });
                if (s.Kind == SweepKind.Line)
                {
                    var spine = new PolyCurve { Name = "SPINE" };
                    spine.Pts.Add(ToWorld(s.OriginX, s.OriginY, height));
                    spine.Pts.Add(tip);
                    sc.Curves.Add(spine);
                }
                break;
            }
        }
        return sc;
    }

    /// <summary>Shared region builder for footprint/swept: the area between two progress values.</summary>
    private static Scaffold Region(SweepSpec s, double uFrom, double uTo, float height, string tag)
    {
        var sc = new Scaffold();
        switch (s.Kind)
        {
            case SweepKind.Arc:
            {
                var a0 = SweepSystem.BladeAngle(s, uFrom);
                var a1 = SweepSystem.BladeAngle(s, uTo);
                var inner = Math.Max(0, s.InnerRadius);

                var outer = new PolyCurve { Name = tag + "-EDGE" };
                for (var i = 0; i < ArcSamples; i++)
                    outer.Pts.Add(Polar(s, a0 + (a1 - a0) * i / (ArcSamples - 1.0), s.Radius, height));
                sc.Curves.Add(outer);

                if (inner > 1e-4)
                {
                    var innerC = new PolyCurve { Name = tag + "-INNER" };
                    for (var i = 0; i < ArcSamples; i++)
                        innerC.Pts.Add(Polar(s, a0 + (a1 - a0) * i / (ArcSamples - 1.0), inner, height));
                    sc.Curves.Add(innerC);
                }

                var start = new PolyCurve { Name = tag + "-START" };
                start.Pts.Add(Polar(s, a0, inner, height));
                start.Pts.Add(Polar(s, a0, s.Radius, height));
                sc.Curves.Add(start);

                sc.Points.Add(new ScaffoldPoint
                { Name = "APEX", P = ToWorld(s.OriginX, s.OriginY, height), Radius = 0.08f });
                break;
            }
            case SweepKind.Disc:
            {
                var rim = new PolyCurve { Name = tag + "-RIM", Closed = true };
                for (var i = 0; i < ArcSamples; i++)
                    rim.Pts.Add(Polar(s, 360.0 * i / ArcSamples, s.Radius * uTo, height));
                sc.Curves.Add(rim);
                sc.Points.Add(new ScaffoldPoint
                { Name = "CENTER", P = ToWorld(s.OriginX, s.OriginY, height), Radius = 0.08f });
                break;
            }
            case SweepKind.Line:
            case SweepKind.Point:
            {
                var spine = new PolyCurve { Name = tag + "-SPINE" };
                spine.Pts.Add(Polar(s, s.FacingDeg, s.Radius * uFrom, height));
                spine.Pts.Add(Polar(s, s.FacingDeg, s.Radius * uTo, height));
                sc.Curves.Add(spine);
                sc.Points.Add(new ScaffoldPoint
                { Name = "ORIGIN", P = ToWorld(s.OriginX, s.OriginY, height), Radius = 0.08f });
                break;
            }
            case SweepKind.Rect:
            {
                var rad = Mathf.DegToRad((float)s.FacingDeg);
                var fwd = new Vector3(Mathf.Cos(rad), 0, Mathf.Sin(rad));
                var side = new Vector3(-fwd.Z, 0, fwd.X) * (float)(s.Width / 2.0);
                var half = fwd * (float)(s.Height / 2.0);
                var c = ToWorld(s.OriginX, s.OriginY, height);
                var box = new PolyCurve { Name = tag + "-BOX", Closed = true };
                box.Pts.Add(c + half + side);
                box.Pts.Add(c + half - side);
                box.Pts.Add(c - half - side);
                box.Pts.Add(c - half + side);
                sc.Curves.Add(box);
                break;
            }
        }
        return sc;
    }

    /// <summary>
    /// A coarse <see cref="VisualSpec"/> for the footprint, so a sweep can be decorated by the normal
    /// grammar (sparks ALONG the swept edge, a burst AT the tip). Decoration is presentation only —
    /// it carries no hit volume, and the budget may drop all of it.
    /// </summary>
    public static VisualSpec DecorSpecFor(SweepSpec s, string element = "physical") => new()
    {
        Gen = s.Kind switch
        {
            SweepKind.Disc => GenKind.Circle,
            SweepKind.Line or SweepKind.Point => GenKind.Beam,
            SweepKind.Arc => GenKind.Arc,
            _ => GenKind.Beam,
        },
        Size = (float)s.Radius,
        Colour = element,
        Intensity = 0.9f,
    };
}
