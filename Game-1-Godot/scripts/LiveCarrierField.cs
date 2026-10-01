using Godot;
using Game1.Core;
using Game1.Core.Combat.Sweep;

namespace Game1.Godot;

/// <summary>
/// WHERE THE CARRIER'S LEADING EDGE IS, published once.
///
/// The carrier already knows this. <see cref="SweepSystem"/> computes the blade angle, the front
/// tangent and the contact point every tick because the KERNEL needs them, and the renderer then
/// recomputed pieces of the same thing inline: <c>SweptAttack.MotesArc</c> builds its own tangent as
/// <c>Dir(ae + SweepDir * 90)</c>, which is a fourth hand-written copy of a formula in a codebase
/// whose named defect is three drifted copies of one shape table. So the geometry the decoration
/// rides on is stated HERE, in one place, and every consumer reads it rather than re-deriving it.
///
/// THE SHAPE OF THIS FILE IS THE POINT. It is an explicit switch over every
/// <see cref="SweepKind"/> with a documented default arm, so no (mount, carrier kind) combination
/// can go unwritten. The rule it states for Rect is one the renderer ALREADY applies, but applies by
/// omission - <c>DrawMotes</c> simply lists no Rect case - and a rule enforced by an absent case is
/// a rule nobody can find, test, or notice the loss of.
///
/// NOTHING HERE CAN CHANGE A HIT. This is a pure function of the spec and a progress value; it
/// allocates nothing, holds nothing, and writes to nothing. <see cref="SweepSpec.InnerRadius"/> in
/// particular is READ and never written: that field is the hit's own guard radius, and the root this
/// file reports is presentation only.
///
/// AND IT FOLLOWS A MOVING ENEMY FOR FREE. Every quantity below is a function of (spec, p) alone.
/// An enemy's pending carrier has its origin and facing re-seated from the live pose on every windup
/// frame, and <see cref="SweepSystem.Step"/> re-reads an Owner-anchored spec's pose and facing on
/// every tick of the strike - so a consumer that calls this each frame is reading the creature's
/// current pose by construction. That is why there is no second animation clock here to drift out of
/// step with the attack, for exactly the reason the carrier itself has none.
/// </summary>
public static class LiveCarrierField
{
    /// <summary>
    /// The furthest out the limb's ROOT may be pushed, as a fraction of the outer radius.
    ///
    /// The root wants to sit at the body's surface, but a body can be large next to a short reach -
    /// a VisualSize 8 creature carries a hurtbox of 3.2 tiles - and a root at or beyond the outer
    /// radius leaves no span at all, or an inverted one that draws the whole figure backwards
    /// through the creature. Clamping keeps at least three tenths of the reach as drawable limb
    /// whatever the body's size.
    /// </summary>
    private const double MaxRootFraction = 0.7;

    /// <summary>
    /// A frame on the carrier's leading edge at progress p.
    ///
    /// <see cref="Er"/> and <see cref="Et"/> are unit vectors in SIM coordinates (x, y) - the same
    /// plane <see cref="SweepSpec.OriginX"/> and <see cref="SweepSpec.OriginY"/> live in, which the
    /// renderer maps to world X and Z. They are not world vectors and must not be handed to a
    /// Vector3 constructor componentwise without that mapping.
    /// </summary>
    public readonly struct Frame
    {
        /// <summary>false = this carrier kind publishes no leading edge.</summary>
        public readonly bool Valid;

        /// <summary>Inner (at the body) and outer radius, world tiles.</summary>
        public readonly double R0, R1;

        /// <summary>Outward unit direction (sim x,y).</summary>
        public readonly Vector2 Er;

        /// <summary>Travel unit direction (sim x,y).</summary>
        public readonly Vector2 Et;

        internal Frame(double r0, double r1, Vector2 er, Vector2 et)
        {
            Valid = true;
            R0 = r0;
            R1 = r1;
            Er = er;
            Et = et;
        }

        /// <summary>
        /// No frame. Deliberately the DEFAULT value of the struct, so a consumer that forgets to
        /// check <see cref="Valid"/> gets zero vectors and a zero span - a figure that visibly is not
        /// there - rather than a plausible frame pointing along +X with the body's own radius.
        /// </summary>
        public static Frame None => default;
    }

    /// <summary>
    /// The leading edge at progress <paramref name="p"/>, in the carrier's own frame.
    /// </summary>
    /// <param name="spec">The carrier. Read only; nothing here writes to it.</param>
    /// <param name="p">Progress along the sweep. NOT clamped: a trailing sample legitimately
    /// evaluates at a p behind the live front, and one gesture in the catalogue - a whip whose tip
    /// arrives last and overshoots - deliberately evaluates a little past 1 and settles during the
    /// fade. Clamping belongs at the mount, where the caller knows whether it meant to overshoot.</param>
    /// <param name="bodyRadius">Where the limb starts: the striker's own body radius, in tiles.
    /// PRESENTATION ONLY. Every enemy sweep is compiled with a zero forward offset, so
    /// <see cref="SweepSpec.InnerRadius"/> is 0 and every enemy's arc begins at the creature's own
    /// centre - a limb drawn from there reads as passing through the animal that is swinging it.
    /// Pinning the drawn root at the body instead costs nothing and changes no hit; the hit's guard
    /// radius is InnerRadius and it is never touched.</param>
    /// <param name="authoredBearingDeg">Consumed by the Disc arm and by NOTHING else, because a Disc
    /// rim is the only carrier on which a stroke may be authored at its own bearing around the ring.
    /// An Arc's bearing is the blade angle and a Line's is the facing; passing a bearing to either is
    /// silently inert, and a caller should not believe it is steering them.</param>
    public static Frame FrontFrame(SweepSpec spec, double p, double bodyRadius,
                                   double authoredBearingDeg)
    {
        ArgumentNullException.ThrowIfNull(spec);

        // A number that cannot describe a frame yields NO frame, never NaN geometry. A NaN that
        // reaches a vertex does not fail here: it fails somewhere else entirely, in a mesh, as a
        // hole or a spike, which is the expensive kind of defect to chase back to its source.
        if (!double.IsFinite(p) || !double.IsFinite(bodyRadius) ||
            !double.IsFinite(spec.Radius) || !double.IsFinite(spec.FacingDeg))
            return Frame.None;

        switch (spec.Kind)
        {
            case SweepKind.Arc:
            {
                if (!double.IsFinite(spec.ArcDegrees) || !double.IsFinite(spec.InnerRadius))
                    return Frame.None;

                // The blade angle is the kernel's own, so the drawn edge and the tested edge are the
                // same edge by construction rather than by two functions agreeing.
                var er = Dir(SweepSystem.BladeAngle(spec, p));

                // THE ONE CALL THAT MATTERS. An arc's lateral axis and its direction of travel are
                // the same vector, and that vector is the one formula the renderer had already
                // started copying by hand. SweepCompiler normalises SweepDir to +1 or -1 on its only
                // construction path, so this can never come back parallel to er and collapse the
                // frame - the degenerate SweepDir 0 is unreachable from production content.
                var (tx, ty) = SweepSystem.FrontTangent(spec, p);

                // An arc's reach does not depend on p: the whole blade is present from the first
                // frame and it ROTATES. That is the distinction from every other kind below, all of
                // which grow.
                var r1 = Math.Max(0.0, spec.Radius);

                // The guard radius is the hit's, the body radius is the creature's, and the limb
                // starts at whichever is further out - never inside the thing that is swinging it.
                return new Frame(Root(Math.Max(spec.InnerRadius, bodyRadius), r1), r1,
                                 er, new Vector2((float)tx, (float)ty));
            }

            case SweepKind.Disc:
            {
                if (!double.IsFinite(authoredBearingDeg)) return Frame.None;

                var er = Dir(spec.FacingDeg + authoredBearingDeg);
                var r1 = Math.Max(0.0, spec.Radius * p);

                // FrontTangent answers "which way is the front travelling", and for a Disc it
                // deliberately returns (0,0) as a documented "callers use the radial" signal: the rim
                // travels OUTWARD, along er. Et is not that. Et is the frame's lateral axis, which
                // coincides with travel only for a rotating carrier - so on an expanding one it is
                // the rim's tangent, built here. Feeding FrontTangent's answer in as Et would hand
                // every consumer a zero lateral axis and silently flatten every stroke's spread onto
                // the radial: a plausible picture of something the carrier is not doing.
                return new Frame(Root(bodyRadius, r1), r1, er, Perp(er));
            }

            case SweepKind.Line:
            case SweepKind.Point:
            {
                // A thrust and a projectile share a frame: both run out along the facing and neither
                // rotates. FrontTangent's default arm returns the facing itself for these - correct
                // as TRAVEL, useless as a lateral axis, since it is exactly er. Same reasoning as the
                // Disc arm above: the perpendicular is built here rather than borrowed from a
                // function answering a different question.
                var er = Dir(spec.FacingDeg);
                var r1 = Math.Max(0.0, spec.Radius * p);
                return new Frame(Root(bodyRadius, r1), r1, er, Perp(er));
            }

            default:
            {
                // RECT, and any kind added after this file was written.
                //
                // A Rect is a body volume translating along its facing. It has no leading EDGE to
                // ride: decoration invented for one would describe a feature the carrier does not
                // have, which is how a renderer starts telling the player about geometry the kernel
                // never tests. The honest answer is nothing, and it is stated rather than omitted so
                // that it can be read, tested, and deliberately changed.
                //
                // A NEW KIND LANDS HERE TOO, and draws nothing until someone writes its arm. That is
                // the intended failure: a silent fall-through to the Arc frame would give the new
                // carrier a rotating blade it does not have, and it would look almost right.
                return Frame.None;
            }
        }
    }

    /// <summary>
    /// Re-root one mapped stroke sample on a body socket: the socket becomes the limb frame's origin.
    ///
    /// For 0 &lt;= x &lt;= 1 the answer is <c>lerp(S, F, x)</c> plus the sample's own lateral and
    /// vertical offset, where F = R_auth + reach is the authored front point. Written as a correction
    /// to W_auth rather than rebuilt from a frame, so the sample's offset is carried through without
    /// this function having to know the frame that produced it - which is what lets Front, Wake and
    /// Pivot strokes, band strokes and telegraph gathers all go through one call. It is exact at the
    /// root, zero at the front, the identity when S equals R_auth, and linear in x, so a straight
    /// stroke whose samples share one mount parameter stays straight.
    ///
    /// WHAT IT CANNOT DO, BY DESIGN. x &gt;= 1 is untouched. Most enemy primaries are FRONT figures -
    /// jaws, heads, fists drawn at x &gt;= 0.58 - and dragging their ends back toward the mouth would
    /// fold two jaw arcs into one long loop. A socket moves only what has a root; a front figure
    /// stays where the hit is, and the body follows it in time and direction instead of the stroke
    /// following the body in position.
    ///
    /// BEHIND THE ROOT THE REACH COLLAPSES. A sample authored at x &lt; 0 (dragon_tail_sweep's beam
    /// starts at -0.35) would, under the x &gt;= 0 rule, run back through the body and out of its
    /// head. So the negative share of the reach is dropped and only the sample's lateral and vertical
    /// offset survives: the tail starts ON the socket. At x = 0 the two branches give the same point.
    ///
    /// A NON-FINITE SOCKET CHANGES NOTHING. A broken pose must not become a NaN vertex in a mesh far
    /// from its cause, so the sample is returned exactly as authored.
    /// </summary>
    /// <param name="wAuth">The sample's world point as mapped today, without a socket.</param>
    /// <param name="rAuth">The authored root at the sample's own frame:
    /// <c>P(OriginX + Er.X * R0, OriginY + Er.Y * R0, 0)</c>, in world space.</param>
    /// <param name="reach">The authored root-to-front vector at that frame:
    /// <c>(Er.X * (R1 - R0), 0, Er.Y * (R1 - R0))</c> - sim x to world X, sim y to world Z.</param>
    /// <param name="socket">The body socket's world point for this Build.</param>
    /// <param name="x">The sample's local x from TryLocal: 0 at the root, 1 at the front. Callers
    /// never pass a Field stroke; a field has no root to move.</param>
    public static Vector3 SocketRoot(Vector3 wAuth, Vector3 rAuth, Vector3 reach, Vector3 socket, float x)
    {
        if (!float.IsFinite(socket.X) || !float.IsFinite(socket.Y) || !float.IsFinite(socket.Z)) return wAuth;
        if (x < 0f) return wAuth + (socket - rAuth) - reach * x;
        return wAuth + (socket - rAuth) * (1f - Math.Min(x, 1f));
    }

    /// <summary>
    /// The drawn root, for every kind that publishes a frame.
    ///
    /// ONE RULE, NOT A PER-KIND EXCEPTION. An expanding carrier's outer radius is small early -
    /// exactly zero at p = 0 - so an unclamped body radius would sit OUTSIDE it and the span would
    /// run inward: every rig on every Disc, Line and Point would draw itself backwards through the
    /// creature for the first fraction of every attack, consistently enough to look intentional.
    /// Clamping to a fraction of the outer radius makes the root follow the rim out of the body
    /// instead, and pins it at the body's surface once the rim has passed.
    /// </summary>
    private static double Root(double preferred, double r1)
        => Math.Clamp(preferred, 0.0, r1 * MaxRootFraction);

    /// <summary>Sim-plane unit vector at an angle in degrees, in the kernel's own convention
    /// (0 = +x, 90 = +y) and through the kernel's own conversion, so a frame can never sit a fraction
    /// of a degree off the hit it decorates.</summary>
    private static Vector2 Dir(double angleDeg)
    {
        var r = PyMath.Radians(angleDeg);
        return new Vector2((float)Math.Cos(r), (float)Math.Sin(r));
    }

    /// <summary>Rotate a sim-plane unit vector by +90 degrees. Identical to Dir(angle + 90) for the
    /// angle that produced it, written as a rotation so the two can never disagree by a sign.</summary>
    private static Vector2 Perp(Vector2 er) => new(-er.Y, er.X);
}
