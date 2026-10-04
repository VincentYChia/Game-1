using Godot;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;

namespace Game1.Godot;

/// <summary>
/// THE ATTACK, DRAWN. One node renders a live <see cref="SweepInstance"/> — and renders nothing it
/// invented itself.
///
/// The designer's ask was that the attack animation BE the attack: "if I swing, the hitbox should be
/// along the visual distance, not instant or delayed." The usual way to approximate that is to author
/// an animation, author a hitbox, and keep their timings in sync by hand — which works until the
/// first time someone edits one of them. Here there is only one object. The kernel advances a
/// <see cref="SweepSpec"/> on the physics tick; this node is handed that same spec at that same
/// progress and derives triangles from it. There is no second set of numbers that could drift, so
/// "what you see is what hits" is a property of the wiring rather than a promise in a comment.
///
/// The arrow is one-way and structurally enforced: Game1.Core has no Godot reference, so nothing
/// here — budget refusal, LOD, a dropped frame — can reach back and change a hit. This node may
/// legally draw nothing at all and the attack still lands identically.
///
/// Three things are drawn, because they are three different facts the player needs:
///   TELEGRAPH  during windup: the whole region the attack WILL pass through. A promise.
///   WAKE       behind the front: where it has already been. Inert, and fading, so it reads as spent.
///   FRONT      the live edge. The only part that is currently dangerous.
///
/// A fourth thing was missing for nine creature categories and twenty-seven verbs, and this node is
/// where it lands: the LIMB. Every attack in the game already ships a verb - bite, claw, slam, lash -
/// and the renderer read none of them, so a wolf, a golem and a swarm of insects all swept the same
/// anonymous ribbon. <see cref="AttackRig"/> turns that verb into a flattened set of strokes in the
/// carrier's OWN frame and this node evaluates them, which is why the limb follows the blade without
/// a second animation clock to drift: mapping a stroke through
/// <see cref="LiveCarrierField.FrontFrame"/> at a progress derived from the kernel's own u IS what
/// evaluation means here.
///
/// THE LADDER, and it is structural rather than a promise. Three independent budget reservations:
/// the carrier ribbon (Critical for an enemy tell, never refused), the limb rig and its anticipation
/// strokes (a tell class), and the ornament (Ambient, the first class refused). Under load you lose
/// WHAT IT IS - never WHERE IT HITS.
/// </summary>
public partial class SweptAttack : Node3D
{
    /// <summary>Angular tessellation of a drawn arc. Render-only: changing it cannot change a hit.</summary>
    private const int ArcSegments = 24;

    // ---- LAYER SWITCHES -------------------------------------------------------------------------
    //
    // The three layers this renderer adds on top of the carrier ribbon, each switchable on its own.
    // They are STATIC, and deliberately not fields on the proving-ground scene: a toggle that only
    // affected the viewer would be answering a question about a different renderer than the one that
    // ships, and the question being asked is a legibility one -- whether six simultaneous telegraphs
    // are still readable with each layer present. Default true; nothing but the viewer writes them.
    //
    // They gate DRAWING only. The reservations are still taken and released either way, so flipping
    // one cannot skew the budget counters the same scene is reporting.

    /// <summary>Draw the limb rig -- the thing that makes an attack read as its creature.</summary>
    public static bool RigEnabled = true;

    /// <summary>Draw what the edge sheds as it travels.</summary>
    public static bool OrnamentEnabled = true;

    /// <summary>Draw the front's own recent history behind it.</summary>
    public static bool PersistenceEnabled = true;

    private MeshInstance3D _mi = null!;
    private ImmediateMesh _mesh = null!;
    private StandardMaterial3D _mat = null!;
    private SweepSpec _spec = null!;
    private Color _colour = Colors.White;
    /// <summary>
    /// Draw height as an OFFSET above the carrier's own ground, not as an absolute.
    ///
    /// An enemy's pending carrier is re-seated to its live pose every windup frame, so the tell
    /// follows the enemy that is about to swing. Holding an absolute height meant it followed in x
    /// and z and stayed at the altitude it committed from, which on the sloped terrain the height
    /// gate exists for leaves the promise floating above or sunk beneath the ground it is promising.
    /// Deriving it from the spec each time means the pose is the only thing anyone has to move.
    /// </summary>
    private float _heightOffset;
    /// <summary>
    /// Vertices written this frame. An ImmediateMesh surface that is opened and closed with NOTHING
    /// in it makes Godot log "No vertices were added, surface can't be created" every single frame,
    /// and every one of these effects has legitimately-empty frames — a phase whose weight has just
    /// rounded to zero, a trail with one point, a lance with no length yet. The log noise is the
    /// mild part; the real cost is that it buries actual errors.
    /// </summary>
    private int _verts;

    private int _ribs = 3;
    private float _serration;
    private float _frontWidthK = 1f;
    /// <summary>The element's own motion word, biasing which way the edge throws what it sheds.</summary>
    private string _motion = "out";
    private int _moteCount;
    /// <summary>Stable per-sweep seed. Mote placement is a hash of it, never RNG, so a swing looks
    /// the same twice and the same on every machine.</summary>
    private int _seed;
    private VfxBudget.Reservation _hold;
    private bool _drawing;
    /// <summary>The decoration's OWN reservation, so the budget can drop sparks without dropping the
    /// blade they ride on.</summary>
    private VfxBudget.Reservation _sparkHold;
    private bool _sparks;
    private bool _sparkWanted;
    private double _fade = 1.0;
    private bool _finishing;
    private bool _released;

    // ---- the limb -------------------------------------------------------------------------------

    /// <summary>The attack's own force axes, derived once at Show. Neutral - today's look to the
    /// digit - for any carrier that claims no identity.</summary>
    private ForceProfile _force = ForceProfile.Neutral();

    /// <summary>The flattened limb. Built once at Show and never rebuilt; a plan that claims nothing
    /// is <see cref="RigPlan.None"/> and draws nothing at all.</summary>
    private RigPlan _rig = RigPlan.None;

    /// <summary>
    /// The rig's OWN reservation, taken at Show.
    ///
    /// A DELIBERATE DEPARTURE from the spark reservation directly above, which is taken on the first
    /// Advance. That deferral exists because motes are never drawn during a telegraph, so reserving
    /// them at Show meant every winding-up enemy held an Ambient slot it could not use. The rig's
    /// premise is the opposite: its anticipation pose IS the telegraph, and it is the single most
    /// valuable frame the feature has - the one the player has time to read. Deferring it would mean
    /// the tell never drew.
    /// </summary>
    private VfxBudget.Reservation _rigHold;
    private bool _rigDrawing;

    /// <summary>Where the limb's root sits, in tiles: the striker's own body radius. PRESENTATION
    /// ONLY - every enemy sweep compiles with a zero forward offset, so the hit's InnerRadius is 0
    /// and an undecorated limb would be drawn straight through the animal swinging it. The hit's
    /// guard radius is <see cref="SweepSpec.InnerRadius"/> and nothing here writes it.</summary>
    private double _bodyRadius;

    /// <summary>
    /// How long this attack lingers after the strike, from its own recovery window.
    ///
    /// It replaces a literal 0.18 that every attack in the game shared. A 160 ms flick is gone before
    /// your eye returns to it; a 700 ms smash is still on the ground when you decide where to step.
    /// A carrier with no identity keeps exactly 0.18 - see ForceProfile.Neutral.
    /// </summary>
    private double _fadeSeconds = ForceTuning.Shipped.NeutralFadeSeconds;

    /// <summary>
    /// The windup meter, remembered from the last Telegraph call so Build can drive the anticipation
    /// strokes with it.
    ///
    /// Worth saying plainly: EnemyRuntime.WindupProgress is a value the kernel never reads. Anything
    /// drawn from it is structurally incapable of changing a hit, which is what makes it safe to
    /// drive a figure the player is being taught to count.
    /// </summary>
    private float _windup01;

    /// <summary>
    /// The camera, resolved ONCE. Distance LOD is a pure function of where the camera is and never of
    /// frame time: thinning on frame time makes a loaded frame draw a different game from a quiet
    /// one, which is a renderer that lies about the world rather than one that is merely cheaper.
    /// Null in a headless run, which means no distance and therefore no LOD - a rig that vanished
    /// because nothing could measure it would be a silent loss.
    /// </summary>
    private Camera3D? _cam;

    /// <summary>Magenta, for a rig that is a marked failure. Held rather than looked up per frame,
    /// and read from the same VisualRows.Miss row every other marked failure in the renderer uses so
    /// there cannot be a second magenta.</summary>
    private Color _missColour = new(1f, 0f, 1f);

    /// <summary>
    /// Every alarm this renderer has already raised, so a pack of one enemy says it ONCE.
    ///
    /// A warning pushed every frame buries itself, and then buries the next real one with it. The
    /// message embeds the key and the source that produced it by construction, so message identity is
    /// key identity and one set covers all three alarm kinds. Static, and touched only from Show,
    /// which runs on the main thread.
    /// </summary>
    private static readonly HashSet<string> Said = new();

    /// <summary>Where this node was last actually advanced to, and how far that step moved. Finish()
    /// reads both to tell a swing that ENDED from one that was cancelled, without having to know the
    /// tick rate.</summary>
    private double _lastU;
    private double _lastStep;
    private bool _advanced;

    // ---- the body the limb grows out of (spec 6.5) ----------------------------------------------

    /// <summary>
    /// Session-wide counters a dump can print. <see cref="UnpublishedPrefs"/> counts attacks whose
    /// rig named a preference list and whose body published none of it, so the limb fell back to the
    /// body radius. Every enemy list ends in a socket every body publishes (spec 6.3), so the
    /// acceptance bar is 0 - and a counter rather than only the once-per-message warning, because a
    /// warning deduplicated by text says "it happened" and never "how often".
    /// </summary>
    public static class Stats
    {
        public static int UnpublishedPrefs;
    }

    /// <summary>The body this attack was shown with. Null for the player, an ability, a body that is
    /// not Ready, and every caller that predates bodies.</summary>
    private IBodySocketSource? _sockets;

    /// <summary>The socket chosen once at Show by the one picker the body also calls, so the drawn
    /// limb and the posed chain cannot root on different sockets. Null leaves the mapping as it was
    /// before bodies existed.</summary>
    private BodySocket? _socketChoice;

    /// <summary>
    /// The socket's world point for the current Build, resolved ONCE per Build rather than per
    /// sample: every stroke in one frame must root on the same point, and a per-sample query would
    /// put an interop call on the innermost loop for an answer that cannot change inside a Build.
    ///
    /// It keeps the LAST VALID answer when the body stops answering. A freed body answers null, and
    /// falling back to the body radius then would make a fading afterimage jump from the creature's
    /// mouth to a ring round its feet on the frame the corpse was freed.
    /// </summary>
    private Vector3? _socketPos;

    /// <summary>The primary stroke's index - the one flagged Primary, else stroke 0, the rule
    /// RigPlan.PrimaryRoot and the body's pose (spec 5.7.2) both use - or -1 for a plan with no
    /// strokes. Found once at Show so the per-frame loop compares an int.</summary>
    private int _primaryStroke = -1;

    // PROBE GETTERS. Debug reads for the lock gates of spec 9.4 and nothing else; no behaviour reads
    // them back. Each records what the renderer ACTUALLY used while drawing, never a recomputation:
    // a lock that compared the body against the same formula the body aims with could not fail.

    /// <summary>The socket point the last Build that had one mapped with.</summary>
    public Vector3? LastSocket { get; private set; }

    /// <summary>Which socket <see cref="LastSocket"/> is.</summary>
    public BodySocket? LastSocketChoice { get; private set; }

    /// <summary>The physics frame on which <see cref="LastSocket"/> was read: the tick lock's proof
    /// that the draw ran after the body was posed on the same tick, not one tick behind it.</summary>
    public ulong LastSocketTick { get; private set; }

    /// <summary>The primary stroke's sample 0, as mapped and drawn this Build. Null when the primary
    /// did not draw this Build.</summary>
    public Vector3? LastPrimaryAnchor { get; private set; }

    /// <summary>The front point the primary was drawn against this Build: its mount's local (1, 0, 0)
    /// at the mount parameter of s = 0, through the same mapping every sample takes. Null when the
    /// primary did not draw this Build.</summary>
    public Vector3? LastPrimaryFront { get; private set; }

    /// <summary>The drive value applied to the primary this Build, after the appear re-base. NaN when
    /// the drive is inactive or the primary did not draw this Build.</summary>
    public double LastPrimaryDrive { get; private set; } = double.NaN;

    public RigPlan Plan => _rig;
    public SweepSpec Spec => _spec;
    public ForceProfile Force => _force;

    /// <summary>
    /// Attach a renderer for <paramref name="spec"/>, styled by <paramref name="tags"/>. Returns the
    /// node even when the budget refuses, so callers never branch on it — a refused effect simply
    /// draws nothing while the sim runs on.
    ///
    /// <paramref name="colourOverride"/> exists for enemy attacks: a tell reads as danger first and
    /// as an element second, so those stay warning-red while still taking their PROFILE from the
    /// attack's own tags. Style and signal are different jobs.
    ///
    /// WHO is striking does NOT arrive through this parameter list: it rides on
    /// <see cref="SweepSpec.Strike"/>, which is why adding a whole creature-identity channel left all
    /// six call sites of this method and all three of CombatWorld.SpawnSweep compiling untouched. The
    /// one parameter that was added is <paramref name="sockets"/>: the body the limb grows out of.
    /// </summary>
    /// <param name="sockets">THE BODY, as one object (spec D46). Null for the player, for an ability,
    /// for an enemy whose body is not Ready (D43) and at every one of the eight call sites that
    /// predate bodies - and null means exactly today's mapping, to the bit, because nothing below
    /// reads a socket unless a choice was made from this object.
    ///
    /// ONE OBJECT RATHER THAN A NULLABLE RESOLVER. The seam this replaces was a
    /// Func&lt;string, Vector3?&gt;, and a null from it had two meanings - "this plan has no such
    /// socket", which is routine, and "the body is gone", which is a bug - that no caller could tell
    /// apart. Publication is now asked of <see cref="IBodySocketSource.Publishes"/>, fixed for the
    /// body's life, and never inferred from a missing position.</param>
    public static SweptAttack Show(Node parent, SweepSpec spec, IReadOnlyList<string> tags,
                                   VfxBudget.Priority priority, float height,
                                   Color? colourOverride = null,
                                   IBodySocketSource? sockets = null)
    {
        var row = VisualTheme.RowFor(tags);

        // SHAPE -> the blade's profile: how many ribs run through the wake, how ragged the outer edge
        // is, how wide the live front reads — so a crushing blow sweeps broad and clean while a
        // jagged one tears, and a swing is never just a hue.
        //
        // This was a private switch, one of THREE that read the same shape words and had drifted
        // apart. Eight of the words the rows actually ship (cracked, drag, drooped, droplet, missing,
        // rounded, starburst, tendril) appeared in none of them, so all of those weapons swept the
        // same generic ribbon. Two of its rows — "crushing" and "piercing" — were ELEMENT names
        // rather than shape words and could never match at all. One table now, and an unknown word
        // comes back flagged and deliberately wrong-looking instead of plausible.
        var shape = VisualTheme.Rows.ShapeFor(row.Shape);

        // THE IDENTITY, DERIVED ONCE. Both of these are pure functions of numbers the attack already
        // ships, both are computed here and never per frame, and neither can reach a hit: ForceProfile
        // lives in Game1.Core and is read by nothing in the kernel, and AttackRig produces a
        // description of triangles. Delete both and every attack in the game lands identically.
        //
        // The tuning is passed rather than defaulted because attack-rigs.json carries the bands, the
        // edge-speed thresholds, the amplitude ceilings and the fade clamps: leaving it out would
        // parse that file, hold it, and never consult it, which is a configuration file that lies.
        var force = ForceProfile.From(spec.Strike, spec, AttackRig.Tuning);
        var rig = AttackRig.For(spec.Strike, spec, force, row, shape);

        var n = new SweptAttack
        {
            _spec = spec,
            _colour = colourOverride ?? VisualTheme.ColorFor(tags),
            _heightOffset = height - (float)spec.OriginZ,
            // A profile authored with no ribs would silently erase the wake's sense of travel, and
            // the wake is the part that teaches which edge is live; it keeps at least one.
            _ribs = Math.Max(1, shape.Ribs),
            _serration = shape.EdgeSerration,
            // The element says how wide this blade reads; the attack's own edge speed says how wide
            // THIS swing of it reads. Fast is narrow and hot, slow is broad and dim - opposite
            // silhouettes rather than two brightnesses, because brightness does not survive a crowded
            // additive frame and shape does.
            _frontWidthK = shape.FrontWidth * (float)force.FrontWidthK,
            _motion = string.IsNullOrEmpty(row.Motion) ? "out" : row.Motion,
            // The shape's streak count is what it throws on impact; the same number reads correctly
            // as what its edge sheds while travelling. Bounded so a `starburst` cannot turn the blade
            // into a cloud.
            _moteCount = Math.Clamp(shape.Streaks, 2, 6),
            _seed = SpecSeed(spec),
            _force = force,
            _rig = rig,
            _bodyRadius = spec.Strike?.BodyRadius ?? 0.0,
            _fadeSeconds = force.FadeSeconds,
        };
        n._hold = VfxBudget.Take(1, priority);
        n._drawing = n._hold.Granted;

        // The accretion holds a reservation of its OWN, at Ambient — the bottom of the ladder — so a
        // loaded frame drops the sparks first while the blade, which for an enemy tell is Critical
        // and may never be refused, is untouched. A decoration sharing the blade's slot could not be
        // dropped without dropping the attack with it.
        if (n._drawing)
        {
            // Taken on the first Advance, not here. A telegraph draws the footprint and never the
            // accretion (see Telegraph below), so reserving at Show meant every winding-up enemy held
            // a decoration slot it could not use, for the whole windup — and Ambient is by design the
            // first class refused, so a pack winding up thinned the sparks off the strikes that were
            // actually travelling.
            n._sparkWanted = true;
        }

        // THE MIDDLE RUNG. The rig holds a slot of its own, at the tell class of whoever is swinging,
        // so a loaded frame can drop creature identity while the footprint and the live edge - the
        // two things that say where the attack HITS - are untouched. The enemy's carrier is Critical
        // and may never be refused; its limb may, and that is the whole design.
        //
        // Nothing is reserved for a plan that would draw nothing. Holding a slot you cannot use is
        // the exact defect the spark reservation above was moved to fix.
        if (n._drawing && !rig.IsNone && (rig.Any || rig.Bands.Length > 0))
        {
            var rung = priority >= VfxBudget.Priority.Critical
                ? VfxBudget.Priority.EnemyTell
                : VfxBudget.Priority.PlayerTell;
            n._rigHold = VfxBudget.Take(1, rung);
            n._rigDrawing = n._rigHold.Granted;
        }

        if (rig.IsMiss) n._missColour = MissColour();

        // THE ALARMS, raised HERE because the rig structurally cannot raise them itself: it contains
        // no GD.* call and no Node-derived type, which is what lets AttackRig.cs and
        // LiveCarrierField.cs link into the headless test project, where GD.PushWarning reaches
        // ProjectSettings and kills the host process outright.
        //
        // Three different facts, three different volumes:
        //   MissReason     a CLAIMED verb with no gesture, or numbers that cannot describe an attack.
        //                  A content gap. Warning, and the figure on screen is magenta.
        //   Notice         the rig drew, but something is off - a row over the stroke budget, a
        //                  config file that would not parse. Warning, nothing magenta.
        //   AbsenceReason  nothing claimed a verb. ABSENCE IS NOT A MISS: an ability, a skill carrier
        //                  and bare hands are all working exactly as designed, and painting magenta
        //                  over a working feature is how a team learns to ignore magenta. Info.
        if (rig.MissReason is { } miss) SayOnce(miss, warn: true);
        if (rig.Notice is { } notice) SayOnce(notice, warn: true);
        if (rig.AbsenceReason is { } absence) SayOnce("[rig] no limb drawn: " + absence, warn: false);

        // And the config file's own degrade warning, independently of whether a rig was built. A plan
        // only carries it as a Notice when it has no louder one to carry instead, and a session in
        // which nothing ever claims a verb builds no plan at all - so a missing attack-rigs.json
        // could otherwise go the whole run unreported. Deduplicated by text like everything else, so
        // saying it twice costs nothing.
        if (AttackRig.ConfigWarning is { } cfg) SayOnce(cfg, warn: true);

        for (var i = 0; i < rig.Strokes.Length; i++)
            if (rig.Strokes[i].Primary) { n._primaryStroke = i; break; }
        if (n._primaryStroke < 0 && rig.Strokes.Length > 0) n._primaryStroke = 0;

        // THE SOCKET, chosen once. The miss rig is excluded because its [CORE] None is not a verb
        // anyone authored - the body substitutes a Brace for it (spec 5.7.4) and the magenta figure
        // stays exactly where the alarm put it. An absence has no limb to root.
        //
        // A null choice is not quietly absorbed: the limb then draws from the body radius as it did
        // before bodies, which is a plausible-looking root on the wrong part of the creature, so it
        // is both counted and said. Every enemy list ends in a universal socket, so for an enemy with
        // a body this cannot fire unless a body's publication is broken.
        n._sockets = sockets;
        if (sockets != null && !rig.IsNone && !rig.IsMiss && rig.SocketPrefs.Length > 0)
        {
            n._socketChoice = BodySockets.Pick(rig.SocketPrefs, sockets.Publishes);
            if (n._socketChoice is null)
            {
                Stats.UnpublishedPrefs++;
                SayOnce($"[rig] no preferred socket published for '{rig.Key}' by " +
                        $"'{spec.Strike?.IdentitySalt}' - root falls back to the body radius", warn: true);
            }
        }

        parent.AddChild(n);
        return n;
    }

    /// <summary>The one magenta. Read from the same VisualRows.Miss row every other marked failure in
    /// the renderer uses, so a second magenta cannot be born here.</summary>
    private static Color MissColour()
    {
        var hue = VisualTheme.Rows.Miss.Hue;
        return new Color(hue.R / 255f, hue.G / 255f, hue.B / 255f);
    }

    /// <summary>Say something about this attack exactly once per session. See <see cref="Said"/> for
    /// why message identity is the right key.</summary>
    private static void SayOnce(string message, bool warn)
    {
        if (!Said.Add(message)) return;
        if (warn) GD.PushWarning(message);
        else GD.Print(message);
    }

    public override void _Ready()
    {
        _mesh = new ImmediateMesh();
        _mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            VertexColorUseAsAlbedo = true,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        };
        _mi = new MeshInstance3D { Mesh = _mesh, MaterialOverride = _mat, Visible = _drawing };
        AddChild(_mi);

        // ONCE. Distance LOD must be a function of where the camera is, and re-querying the viewport
        // every frame would put a per-frame interop call on the hot path for an answer that changes
        // once per scene.
        _cam = GetViewport().GetCamera3D();
    }

    /// <summary>
    /// Windup: the whole footprint, brightening as commitment approaches, with the limb held in its
    /// anticipation pose and a countable number of gather strokes closing on it.
    ///
    /// <paramref name="progress01"/> is EnemyRuntime.WindupProgress, a value the kernel never reads.
    /// Everything drawn from it is therefore structurally incapable of changing a hit, which is what
    /// makes it safe to drive the one figure the player is being taught to COUNT.
    /// </summary>
    public void Telegraph(double progress01)
    {
        if (!_drawing || _finishing) return;
        var t = (float)Mathf.Clamp(progress01, 0.0, 1.0);
        _windup01 = t;
        // Faint and even early, firming up late — a tell should be legible well before it is urgent,
        // so this ramps rather than flashing at the last moment. And a promise is not kinetic: the
        // telegraph draws the footprint and the limb HELD in its anticipation pose, but none of the
        // accretion, so the sparks only ever appear on a strike that is actually travelling.
        //
        // The bright front wedge sits at edge 0.0 — the angle the blade is about to START from. It
        // used to be parked at 1.0 for the whole windup, which is the angle the swing ENDS at: the
        // tell was pointing at where the attack would finish, i.e. at the far side of the arc from
        // the one the player has to step away from first.
        Build(0.0, 1.0, edge: 0.0, wakeAlpha: 0.05f + 0.16f * t, frontAlpha: 0.10f + 0.30f * t);
    }

    /// <summary>Active: wake behind the front, bright edge at the front. <paramref name="u"/> is the
    /// kernel's own progress for this tick — never a separately-tweened value.</summary>
    public void Advance(double u)
    {
        if (!_drawing || _finishing) return;
        var t = Mathf.Clamp(u, 0.0, 1.0);
        // Remember the size of the step as well as the position. Finish() needs it, and this is the
        // only place in the node that can observe how much progress one tick is worth.
        if (_sparkWanted)
        {
            _sparkWanted = false;
            _sparkHold = VfxBudget.Take(1, VfxBudget.Priority.Ambient);
            _sparks = _sparkHold.Granted;
        }
        _lastStep = Math.Max(0.0, t - _lastU);
        _lastU = t;
        _advanced = true;
        Build(0.0, t, edge: t, wakeAlpha: 0.30f, frontAlpha: 0.95f, live: true);
    }

    /// <summary>
    /// The sweep is over: draw the pose it ENDED in, then start fading.
    ///
    /// The defect this closes is an ordering one. A renderer is advanced only while its carrier has
    /// not finished, so the tick on which the sweep completes is tested for contact and then handed
    /// straight to this method — the terminal pose is never drawn and the blade visibly stops short
    /// of the end of its own swing. It is worst on the `deliberate` ease, where the last tick covers
    /// the most angle: an In-eased 160 ms swing leaves roughly its final fifth undrawn. Completing
    /// the arc here rather than at the call site makes the node right whatever order a caller uses,
    /// and a caller that also advances first costs nothing — the terminal pose is idempotent.
    ///
    /// A CANCELLED sweep must not snap to the end (a corpse does not finish its swing) and a
    /// telegraph must not flash the strike it was only promising. Both are told apart without
    /// knowing the tick rate: a swing that ended was within about one more step of u = 1, while a
    /// cancel lands wherever it lands and a telegraph was never advanced at all.
    ///
    /// The fade is the only part of this node with a clock of its own, and it runs after the sim is
    /// finished with the attack.
    /// </summary>
    public void Finish()
    {
        if (_finishing) return;
        if (_drawing && _advanced && _lastU + _lastStep * 2.0 >= 1.0)
            Build(0.0, 1.0, edge: 1.0, wakeAlpha: 0.30f, frontAlpha: 0.95f, live: true);
        _finishing = true;
    }

    public override void _Process(double delta) => StepFade(delta);

    /// <summary>
    /// The frozen-clock entry: age a FADING carrier by exactly <paramref name="ms"/>, as one frame of
    /// that length would. The fade runs on the render clock, so a capture taken "N ms after the
    /// strike" would otherwise show whatever age the frame pacing produced (spec fact 43). Only a
    /// screenshot path calls this, on carriers parented under a root with ProcessMode Disabled (this
    /// node never sets its own, so it inherits that and _Process never runs alongside). It touches the
    /// fade and nothing else: the carrier's sim-driven drawing still comes only from the sweep.
    /// No caller in play.
    /// </summary>
    public void AdvanceForShot(double ms) => StepFade(ms / 1000.0);

    /// <summary>The post-finish fade, one step of <paramref name="seconds"/>. Moved verbatim out of
    /// _Process so the frame clock and the frozen screenshot clock run the SAME code.</summary>
    private void StepFade(double seconds)
    {
        if (!_finishing) return;
        // The attack's own recovery window, not a literal every attack in the game shares. Clamped
        // into [0.10, 0.75] by ForceProfile, so the divisor is never zero; the guard is here anyway
        // because a division by a number arriving from configuration is not a place to be trusting.
        _fade -= seconds / Math.Max(1e-3, _fadeSeconds);
        if (_fade <= 0)
        {
            ReleaseOnce();
            QueueFree();
            return;
        }
        if (_drawing && _mat is not null)
            _mat.AlbedoColor = new Color(1, 1, 1, (float)_fade);
    }

    public override void _ExitTree() => ReleaseOnce();

    /// <summary>
    /// Give the reservation back exactly once, however this node ends.
    ///
    /// The first version guarded _ExitTree with <c>if (!_finishing)</c>, reasoning that a fading node
    /// would release itself in _Process. That leaks: a node freed by a scene change or a streaming
    /// recenter WHILE fading is already _finishing, so neither path returned the slot. One leaked
    /// instance per interrupted attack, and the budget only ever ratchets down — the counters drift
    /// until effects stop appearing and nothing in the log says why.
    /// </summary>
    private void ReleaseOnce()
    {
        if (_released) return;
        _released = true;
        _hold.Release();
        // The sparks borrowed from a different priority class; releasing only the blade's slot would
        // ratchet the Ambient pool down by one per attack until nothing cosmetic drew again.
        _sparkHold.Release();
        // And so did the rig, from a third. A rig slot leaked on a scene change would ratchet the
        // tell pool down permanently, which presents as enemy limbs quietly ceasing to draw with
        // nothing in the log to say why — the same failure this method already exists to close, one
        // reservation further along.
        _rigHold.Release();
    }

    // ---- geometry, derived from the spec ---------------------------------------------------------

    private Vector3 P(double simX, double simY)
        => new((float)simX, (float)_spec.OriginZ + _heightOffset, (float)simY);

    /// <summary>
    /// The same point, lifted by <paramref name="up"/> tiles.
    ///
    /// THE ONLY GEOMETRIC CHANGE TO THE EXISTING DRAWING CODE. Everything the carrier itself draws is
    /// flat by construction - the hit is a 2D region and drawing it at two heights would be a claim
    /// the kernel does not test - but a limb has a third axis: jaws separate vertically, a slam
    /// descends, columns stand up. Height here is presentation only and the height GATE, which is
    /// what actually decides whether a hit connects, is separate data on the spec.
    /// </summary>
    private Vector3 P(double simX, double simY, float up)
        => new((float)simX, (float)_spec.OriginZ + _heightOffset + up, (float)simY);

    private Vector3 Polar(double angleDeg, double radius)
    {
        var r = Mathf.DegToRad(angleDeg);
        return P(_spec.OriginX + Math.Cos(r) * radius, _spec.OriginY + Math.Sin(r) * radius);
    }

    /// <summary>
    /// Rebuild the whole mesh for this frame. Cheap enough to do every frame (tens of triangles) and
    /// worth it: a cached mesh would be a second copy of the attack's shape, which is exactly the
    /// duplication this class exists to avoid.
    /// </summary>
    private void Build(double uFrom, double uTo, double edge, float wakeAlpha, float frontAlpha,
                       bool live = false)
    {
        // The probes describe THIS Build only; one that kept last frame's anchor after the primary
        // stopped drawing would let a lock pass against a stroke that is no longer on screen.
        LastPrimaryAnchor = null;
        LastPrimaryFront = null;
        LastPrimaryDrive = double.NaN;

        // The socket, read once per Build and before any stroke maps, so every stroke this frame
        // roots on one point. A null answer (the body was freed) keeps the last valid one; see
        // _socketPos. With no choice at all nothing is read and the mapping is the pre-body one.
        var socket = _socketChoice is { } choice ? _sockets!.SocketWorld(choice) : null;
        if (socket is { } at)
        {
            _socketPos = at;
            LastSocket = at;
            LastSocketChoice = _socketChoice;
            LastSocketTick = Engine.GetPhysicsFrames();
        }

        _mesh.ClearSurfaces();
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        _verts = 0;

        switch (_spec.Kind)
        {
            case SweepKind.Arc: BuildArc(uFrom, uTo, edge, wakeAlpha, frontAlpha); break;
            case SweepKind.Disc: BuildDisc(uTo, wakeAlpha, frontAlpha); break;
            case SweepKind.Line:
            case SweepKind.Point: BuildLine(uTo, wakeAlpha, frontAlpha); break;
            default: BuildRect(wakeAlpha); break;
        }

        // THE LADDER, IN DRAW ORDER. Each of the next three rungs rides a reservation of its own and
        // writes into the surface the carrier has ALREADY filled, so any of them can be refused
        // without the attack going undrawn. Every one of them is additive to a mesh that is already
        // open: zero new nodes, zero new materials, zero new draw calls.
        //
        // Persistence and the rig share the rig's rung AND its distance LOD. Persistence is the
        // front's own recent history, so it belongs to the same "what is this" tier as the limb
        // rather than to the "where does it hit" tier the wedge above occupies.
        //
        // The camera distance is measured ONCE per frame, here. Measuring it per stroke would put an
        // interop call on the innermost loop for an answer that cannot change inside one frame.
        var camDist = _rigDrawing ? CameraDistance() : 0f;
        if (live && _rigDrawing && PersistenceEnabled && camDist <= _rig.NoRigBeyond)
            DrawPersistence(edge, frontAlpha);
        if (RigEnabled) DrawRig(edge, frontAlpha, live, camDist);

        // Decoration last, and only on a strike that is actually travelling. A promise is not
        // kinetic, so a telegraph sheds nothing.
        if (live && _sparks && OrnamentEnabled) DrawOrnament(edge, frontAlpha);

        // An empty frame is legitimate, but an empty SURFACE is not: close it with one fully
        // transparent degenerate triangle so the mesh is valid and nothing is drawn.
        if (_verts == 0)
        {
            var none = new Color(0, 0, 0, 0);
            _mesh.SurfaceSetColor(none); _mesh.SurfaceAddVertex(Vector3.Zero);
            _mesh.SurfaceSetColor(none); _mesh.SurfaceAddVertex(Vector3.Zero);
            _mesh.SurfaceSetColor(none); _mesh.SurfaceAddVertex(Vector3.Zero);
        }
        _mesh.SurfaceEnd();
    }

    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ab, Color cd)
    {
        _verts += 6;
        _mesh.SurfaceSetColor(ab); _mesh.SurfaceAddVertex(a);
        _mesh.SurfaceSetColor(ab); _mesh.SurfaceAddVertex(b);
        _mesh.SurfaceSetColor(cd); _mesh.SurfaceAddVertex(c);

        _mesh.SurfaceSetColor(ab); _mesh.SurfaceAddVertex(a);
        _mesh.SurfaceSetColor(cd); _mesh.SurfaceAddVertex(c);
        _mesh.SurfaceSetColor(cd); _mesh.SurfaceAddVertex(d);
    }

    private Color Shade(float alpha) => new(_colour.R, _colour.G, _colour.B, alpha);

    private void BuildArc(double uFrom, double uTo, double edge, float wakeAlpha, float frontAlpha)
    {
        var inner = (float)Math.Max(0.0, _spec.InnerRadius);
        var outer = (float)_spec.Radius;
        var a0 = SweepSystem.BladeAngle(_spec, uFrom);
        var a1 = SweepSystem.BladeAngle(_spec, uTo);

        // The wake: a ribbon between inner and outer radius over the span already swept, ramping
        // from nearly gone at the start of the swing to full at the front. The gradient IS the
        // teaching — it shows the player that only the leading edge is live.
        //
        // The outer edge alternates in and out by the element's serration, so a jagged weapon's
        // trail tears while a blunt one stays a clean sweep.
        for (var i = 0; i < ArcSegments; i++)
        {
            var t0 = i / (double)ArcSegments;
            var t1 = (i + 1) / (double)ArcSegments;
            var s0 = a0 + (a1 - a0) * t0;
            var s1 = a0 + (a1 - a0) * t1;
            var c0 = Shade(wakeAlpha * (float)(t0 * t0));
            var c1 = Shade(wakeAlpha * (float)(t1 * t1));
            var o0 = outer * (1f + (i % 2 == 0 ? _serration : -_serration));
            var o1 = outer * ((i + 1) % 2 == 0 ? 1f + _serration : 1f - _serration);
            Quad(Polar(s0, inner), Polar(s0, o0), Polar(s1, o1), Polar(s1, inner), c0, c1);
        }

        // RIBS: thin radial spokes through the wake. They are what makes the swing read as having
        // travelled rather than as a solid fan that appeared — and their count is the element's, so
        // a streaked air weapon leaves many fine trails where a mace leaves two heavy ones.
        for (var r = 1; r <= _ribs; r++)
        {
            var t = r / (double)(_ribs + 1);
            var sa = a0 + (a1 - a0) * t;
            var w = Math.Max(0.6, _spec.ArcDegrees * 0.012);
            var c = Shade(wakeAlpha * 1.35f * (float)(t * t));
            Quad(Polar(sa - w, inner), Polar(sa - w, outer),
                 Polar(sa + w, outer), Polar(sa + w, inner), c, c);
        }

        // The front: a short bright wedge straddling the live blade angle.
        var ae = SweepSystem.BladeAngle(_spec, edge);
        var halfWidth = Math.Max(1.5, _spec.ArcDegrees * 0.06) * _frontWidthK;
        var bright = Shade(frontAlpha);
        var dim = Shade(frontAlpha * 0.15f);
        Quad(Polar(ae - halfWidth, inner), Polar(ae - halfWidth, outer),
             Polar(ae, outer), Polar(ae, inner), dim, bright);
        Quad(Polar(ae, inner), Polar(ae, outer),
             Polar(ae + halfWidth, outer), Polar(ae + halfWidth, inner), bright, dim);
    }

    private void BuildDisc(double u, float wakeAlpha, float frontAlpha)
    {
        // The rim IS the hit: inner targets are struck before outer ones, and the ring the player
        // sees expanding is the literal test boundary rather than a decoration timed to match it.
        var r = (float)(_spec.Radius * u);
        var band = Mathf.Max(0.06f, (float)_spec.Radius * 0.06f);
        var fill = Shade(wakeAlpha * 0.35f);
        var bright = Shade(frontAlpha);
        for (var i = 0; i < ArcSegments * 2; i++)
        {
            var s0 = 360.0 * i / (ArcSegments * 2);
            var s1 = 360.0 * (i + 1) / (ArcSegments * 2);
            Quad(Polar(s0, Mathf.Max(0, r - band)), Polar(s0, r + band * 0.35f),
                 Polar(s1, r + band * 0.35f), Polar(s1, Mathf.Max(0, r - band)), bright, bright);
            // A faint interior so an expanding AoE reads as an area rather than a hoop.
            Quad(Polar(s0, 0), Polar(s0, Mathf.Max(0, r - band)),
                 Polar(s1, Mathf.Max(0, r - band)), Polar(s1, 0), Shade(0f), fill);
        }
    }

    private void BuildLine(double u, float wakeAlpha, float frontAlpha)
    {
        var reach = _spec.Radius * u;
        // D19: the player's arrow is a moving point, not a growing shaft - draw only the stretch it covered
        // in the last playerArrow.trailMs, so it is never drawn as a beam out of the bow. Any other Point
        // carrier (none exists) keeps today's drawing until its own system gives it a trail.
        var tailAt = PointTailAt(reach);
        var w = Mathf.Max(0.08, _spec.CarrierRadius > 0 ? _spec.CarrierRadius : 0.12);
        var perp = _spec.FacingDeg + 90.0;
        var pr = Mathf.DegToRad((float)perp);
        var off = new Vector3(Mathf.Cos(pr) * (float)w, 0, Mathf.Sin(pr) * (float)w);

        var tail = Polar(_spec.FacingDeg, tailAt);
        var tip = Polar(_spec.FacingDeg, reach);
        Quad(tail - off, tail + off, tip + off, tip - off, Shade(wakeAlpha), Shade(frontAlpha));
    }

    /// <summary>
    /// Where the drawn stretch of a Line/Point carrier begins, in tiles from its origin, when the front
    /// is at <paramref name="reach"/>. 0 - the whole shaft from the caster, today's drawing - for
    /// everything except a player weapon's Point carrier (the arrow), which draws only the distance it
    /// flew in the last <c>playerArrow.trailMs</c>: Radius x trailMs / DurationMs behind the front
    /// (10 x 150 / 833.3 = 1.80 tiles at the arrow's 0.6-tile hit width, a 3:1 streak), floored at the
    /// origin while the arrow has not yet flown that far.
    ///
    /// The carrier is the hit, and the renderer draws the hit region (theory section 17): a point that
    /// is drawn as a shaft from the bow claims ten tiles of contact it never tests. How much of its past
    /// to show is a presentation choice, so the number is weapon-fx.json data, and it is scoped to
    /// <see cref="SweepSpec.WeaponFx"/> so a player-weapon config can never restyle a future enemy or
    /// skill projectile. BuildLine and MotesLine both call this, so the streak and its motes cannot
    /// disagree about where the arrow is. It is one double per call: no allocation per frame.
    /// </summary>
    private double PointTailAt(double reach) =>
        _spec.Kind == SweepKind.Point && _spec.WeaponFx && _spec.DurationMs > 0
            ? Math.Max(0.0, reach - _spec.Radius * Game1.Core.Vfx.WeaponFxConfig.Current.PlayerArrowTrailMs / _spec.DurationMs)
            : 0.0;

    private void BuildRect(float alpha)
    {
        var r = Mathf.DegToRad((float)_spec.FacingDeg);
        var fwd = new Vector3(Mathf.Cos(r), 0, Mathf.Sin(r));
        var side = new Vector3(-fwd.Z, 0, fwd.X) * (float)(_spec.Width / 2.0);
        var half = fwd * (float)(_spec.Height / 2.0);
        var c = P(_spec.OriginX, _spec.OriginY);
        var col = Shade(alpha);
        Quad(c - half - side, c - half + side, c + half + side, c + half - side, col, col);
    }

    // ---- the limb --------------------------------------------------------------------------------

    /// <summary>
    /// Draw the rig: the creature's own limb, or the weapon's, riding the live front.
    ///
    /// The per-frame loop is stated ONCE, in RigPlan's own doc comment, and this is the only consumer
    /// of it. TryLocal owns the appear gate, the drive and the channel switch on purpose - a consumer
    /// that re-derived that arithmetic would get it subtly wrong, which on the evidence of this
    /// system's audit is the failure that actually happens.
    ///
    /// TELEGRAPH vs STRIKE is the largest readability win in this design, and it is a difference of
    /// COUNT AND SILHOUETTE rather than of colour, deliberately. 20 of the 27 shipped archetype
    /// templates carry only ["physical"], whose row is plain white, and every enemy telegraph is
    /// force-overridden to salmon at the call site - so hue and every hue-adjacent channel are a
    /// monoculture across the whole enemy roster before this feature even starts. A rig made of
    /// palette would have been flattened before it began; a rig made of count and shape survives both
    /// that and a crowded additive frame.
    ///
    ///   TELEGRAPH  the anticipation pose - the limb at carrier progress 0 (jaws open, blade raised,
    ///              tail cocked) plus the gather strokes converging as the windup completes.
    ///   STRIKE     the limb at the live u, following the front, with no gather strokes at all.
    /// </summary>
    private void DrawRig(double u, float frontAlpha, bool live, float dist)
    {
        if (!_rigDrawing || _rig.IsNone) return;

        // LOD IS A PURE FUNCTION OF CAMERA DISTANCE, never of frame time. A renderer that thins when
        // the frame is busy draws a different game on a loaded machine than on a quiet one, and
        // nothing on screen says which one you are looking at.
        if (dist > _rig.NoRigBeyond) return;
        var primaryOnly = dist > _rig.PrimaryOnlyBeyond;

        // The pose. During a windup the carrier's progress genuinely IS zero - nothing has swung yet -
        // so the frame and the drive are both seated at 0 and the limb holds still. The windup meter
        // is a separate quantity and drives only the gather strokes below.
        var pose = live ? u : 0.0;

        for (var s = 0; s < _rig.Strokes.Length; s++)
        {
            // THIN TO A DIVISOR, WITH THE ENVELOPE PRESERVED - OR NOT AT ALL. The only thinning this
            // renderer performs is distance LOD, and it has exactly the two rungs the plan publishes:
            // every stroke, or the single declared PRIMARY. A partial trim of a stroke GROUP is
            // deliberately not implemented - dropping one beam of a four-rake claw leaves a claw with
            // a hole in it, which reads as broken rather than as thinned, and the player has no way
            // to know a rake is missing rather than the creature being damaged.
            if (primaryOnly && !_rig.Strokes[s].Primary) continue;
            var drew = DrawStroke(_rig.Strokes[s], pose, pose, frontAlpha, dash: true, out var root);
            if (s == _primaryStroke && drew) RecordPrimary(_rig.Strokes[s], pose, pose, root);
        }

        if (live) return;

        // THE GATHER STROKES, and THEIR COUNT MAY NEVER THIN - not for distance, not for budget.
        // Dropping three to two silently downgrades a Commit attack to a Heave one, which is a
        // rendering decision changing what the player reads as danger: the exact class of lie this
        // whole system exists to prevent. They are held in their own array for that reason, and this
        // loop is deliberately outside the LOD filter above.
        //
        // Their drive is the windup meter; their frame is the carrier's progress, which is 0. Fixed
        // width and brighter than the limb, because the COUNT is the information being carried and it
        // has to survive six overlapping telegraphs summing to clipped white.
        var bandAlpha = Mathf.Min(1f, frontAlpha * 1.4f);
        for (var b = 0; b < _rig.Bands.Length; b++)
            DrawStroke(_rig.Bands[b], _windup01, 0.0, bandAlpha, dash: false, out _);
    }

    /// <summary>
    /// What the primary was drawn with this Build, for the lock gates (spec 9.4, D41): its sample 0
    /// as mapped, its front point, and the drive value it was posed by.
    ///
    /// The front goes through <see cref="TryMap"/>, the same mapping every drawn sample takes, rather
    /// than through the formula the body aims with - comparing the body against its own formula is a
    /// lock that cannot fail. The socket re-root leaves x = 1 untouched by construction, so this is
    /// the authored front whether or not a socket is in play.
    /// </summary>
    private void RecordPrimary(in RigStroke primary, double driveU, double carrierU, Vector3? root)
    {
        LastPrimaryAnchor = root;
        LastPrimaryDrive = _rig.DriveAt(primary, driveU);
        LastPrimaryFront = TryMap(primary, 1f, 0f, 0f, _rig.MountParam(primary, carrierU, 0f),
                                  out var front, out _)
            ? front
            : null;
    }

    /// <summary>
    /// One stroke, mapped from the limb frame into the world through the carrier's leading edge.
    ///
    /// <paramref name="driveU"/> shapes the stroke (jaws closing, a mass descending);
    /// <paramref name="carrierU"/> says where the carrier's front IS. They are the same number
    /// everywhere except on a telegraph, where the limb is posed by the windup meter while the
    /// carrier has not moved at all.
    ///
    /// Returns whether anything was emitted, and <paramref name="root"/> is sample 0 as mapped - the
    /// centreline point, before the ribbon widens it - when it mapped at all. Both exist only for
    /// <see cref="RecordPrimary"/>; drawing does not read them.
    /// </summary>
    private bool DrawStroke(in RigStroke stroke, double driveU, double carrierU, float alpha,
                            bool dash, out Vector3? root)
    {
        root = null;
        if (stroke.Count < 1) return false;

        var ring = stroke.Kind == RigStrokeKind.Ring;
        var half = CarrierHalf * stroke.Width;
        var colour = RigShade(alpha, stroke.Heat);

        if (stroke.Kind == RigStrokeKind.Point)
        {
            if (!TryWorld(stroke, 0, driveU, carrierU, out var centre, out var r1)) return false;
            // A point's radius is authored in limb units like every other quantity on the stroke, so
            // it maps to the world by the same factor the lateral and vertical axes do. One rule, not
            // a per-kind exception.
            var pr = _rig.PointRadiusAt(stroke, driveU) * r1;
            if (pr <= 1e-4f) return false;
            Glyphlet(centre, Vector3.Right, pr, 1f, colour);
            root = centre;
            return true;
        }

        var segments = ring ? stroke.Count : stroke.Count - 1;
        if (segments < 1) return false;

        var drew = false;
        var haveA = TryWorld(stroke, 0, driveU, carrierU, out var a, out _);
        if (haveA) root = a;
        for (var i = 0; i < segments; i++)
        {
            var next = (i + 1) % stroke.Count;
            var haveB = TryWorld(stroke, next, driveU, carrierU, out var b, out _);
            if (haveA && haveB && (!dash || Solid(i, segments)))
            {
                // Width falls from the root to the free end. A NEGATIVE taper bulges, which is how an
                // ooze's thrown arm reads as a lump of body rather than as a blade.
                var t0 = ring ? 0f : (float)i / segments;
                var t1 = ring ? 0f : (float)(i + 1) / segments;
                var w0 = half * (1f - stroke.Taper * t0);
                var w1 = half * (1f - stroke.Taper * t1);
                Ribbon(a, b, w0, w1, colour);
                drew = true;
            }
            a = b;
            haveA = haveB;
        }
        return drew;
    }

    /// <summary>
    /// Sample i of a stroke, in world space. This is RigPlan's published loop and nothing else.
    /// </summary>
    private bool TryWorld(in RigStroke stroke, int index, double driveU, double carrierU,
                          out Vector3 world, out float outer)
    {
        world = Vector3.Zero;
        outer = 0f;
        if (!_rig.TryLocal(stroke, index, driveU, out var x, out var y, out var z, out var lag))
            return false;
        return TryMap(stroke, x, y, z, _rig.MountParam(stroke, carrierU, lag), out world, out outer);
    }

    /// <summary>
    /// One limb-frame point (<paramref name="x"/> along the reach, <paramref name="y"/> up,
    /// <paramref name="z"/> lateral) mapped into the world at mount parameter <paramref name="p"/>.
    /// Split out of <see cref="TryWorld"/> so the primary's front point is recorded through exactly
    /// the mapping the drawn samples take, not a second copy of it.
    /// </summary>
    private bool TryMap(in RigStroke stroke, float x, float y, float z, double p,
                        out Vector3 world, out float outer)
    {
        world = Vector3.Zero;
        outer = 0f;
        var frame = LiveCarrierField.FrontFrame(_spec, p, _bodyRadius, stroke.BearingDeg);
        // A carrier kind that publishes no leading edge - a Rect, or any kind added after
        // LiveCarrierField was written - has nothing for a limb to ride. Skipping is the honest
        // answer; a fallback frame would draw the creature a rotating blade it does not have.
        if (!frame.Valid) return false;

        var r = frame.R0 + (frame.R1 - frame.R0) * x;
        // LateralK and VerticalK are THE amplitude application site. ForceProfile already decided and
        // clamped the heft once; re-scaling here by weight or damage would repeat the compounding
        // defect that put a skill's every beat on one frame.
        var lat = z * _rig.LateralK * frame.R1;
        var up = y * _rig.VerticalK * (float)frame.R1;
        world = P(_spec.OriginX + frame.Er.X * r + frame.Et.X * lat,
                  _spec.OriginY + frame.Er.Y * r + frame.Et.Y * lat, up);

        // THE SOCKET BECOMES THE LIMB FRAME'S ORIGIN (spec 6.4, D8). Guarded, not defaulted: with no
        // socket this line is skipped and the point above stands to the bit, which is what keeps every
        // body-less attack identical to the pre-body renderer. FIELD strokes are rim placements on the
        // ground and are never re-rooted - a pool does not spread from a mouth.
        //
        // R_auth is the authored root at THIS sample's own frame (its own mount parameter, its own
        // lag), so a lagged sample re-roots against where its root was, not the primary's.
        if (_socketPos is { } socket && stroke.Mount != RigMount.Field)
        {
            var rAuth = P(_spec.OriginX + frame.Er.X * frame.R0, _spec.OriginY + frame.Er.Y * frame.R0);
            var span = frame.R1 - frame.R0;
            var reach = new Vector3((float)(frame.Er.X * span), 0f, (float)(frame.Er.Y * span));
            world = LiveCarrierField.SocketRoot(world, rAuth, reach, socket, x);
        }

        outer = (float)frame.R1;
        return true;
    }

    /// <summary>
    /// Whether this segment falls on a dash rather than in a gap.
    ///
    /// The family's material says how many segments a stroke breaks into and how much of each period
    /// is empty. It is what makes an insect's mandible read as chitin without costing a stroke per
    /// plate, and it is applied to the limb only: a gather stroke is an information channel, and
    /// breaking the thing the player is counting into dashes would make three of them read as six.
    /// </summary>
    private bool Solid(int segment, int segments)
    {
        if (_rig.Segments <= 1 || _rig.Gap <= 0f) return true;
        var t = (segment + 0.5f) / segments;
        var phase = t * _rig.Segments;
        return phase - Mathf.Floor(phase) < 1f - _rig.Gap;
    }

    /// <summary>
    /// A ribbon between two world points, widened across its own direction of travel.
    ///
    /// The width axis is derived from the segment rather than taken from the carrier's lateral axis,
    /// because a stroke does not have to run along the blade: a rising column and a rim both need a
    /// width perpendicular to THEMSELVES. A stroke running straight up has no horizontal direction to
    /// be perpendicular to, and that degenerate case takes the carrier's facing instead - the one
    /// place in this file where an arbitrary axis is better than no figure at all, and it is arbitrary
    /// only in a plane the viewer is looking down at.
    /// </summary>
    private void Ribbon(Vector3 a, Vector3 b, float w0, float w1, Color colour)
    {
        var d = b - a;
        var flat = new Vector3(d.X, 0f, d.Z);
        var axis = flat.LengthSquared() > 1e-8f
            ? new Vector3(-flat.Z, 0f, flat.X).Normalized()
            : Dir(_spec.FacingDeg + 90.0);
        var faded = new Color(colour.R, colour.G, colour.B, colour.A * 0.45f);
        Quad(a - axis * w0, b - axis * w1, b + axis * w1, a + axis * w0, colour, faded);
    }

    /// <summary>
    /// The front's own recent history: where the live edge was one tick ago, and two, and three.
    ///
    /// The step is the kernel's own last step rather than an invented interval, so this is literally
    /// where the front WAS rather than a smear sized by a constant somebody tuned. A slow front
    /// therefore leaves a short trail and a fast one a long one, which is the same statement
    /// PersistSteps is already making from the other end.
    /// </summary>
    private void DrawPersistence(double edge, float frontAlpha)
    {
        var steps = _force.PersistSteps;
        if (steps <= 0 || _lastStep <= 0.0) return;
        // A Disc's front is its WHOLE RIM. Four trailing copies of it is four times the most
        // expensive figure this renderer draws, and one quad of it would be a lie about which part of
        // the rim is trailing - every part is. Deliberately nothing.
        if (_spec.Kind == SweepKind.Disc) return;

        // AN ARC ROTATES; EVERY OTHER KIND GROWS. LiveCarrierField states that distinction as the
        // reason an arc's reach does not depend on progress, and it decides what a trailing copy of
        // the front even IS: the whole blade at an earlier angle for the one that turns, and a short
        // bar at the earlier TIP for the ones that extend. Drawing a growing carrier's full span
        // would just redraw the beam over itself and read as brightness, not as travel.
        var rotating = _spec.Kind == SweepKind.Arc;
        var half = CarrierHalf * 0.8f;
        for (var k = 1; k <= steps; k++)
        {
            var p = edge - k * _lastStep;
            if (p <= 0.0) return;
            var frame = LiveCarrierField.FrontFrame(_spec, p, _bodyRadius, 0.0);
            if (!frame.Valid || frame.R1 - frame.R0 <= 1e-4) return;

            var fade = frontAlpha * 0.30f * (1f - (float)k / (steps + 1));
            var tip = P(_spec.OriginX + frame.Er.X * frame.R1,
                        _spec.OriginY + frame.Er.Y * frame.R1);
            if (rotating)
            {
                var root = P(_spec.OriginX + frame.Er.X * frame.R0,
                             _spec.OriginY + frame.Er.Y * frame.R0);
                Ribbon(root, tip, half, half * 0.6f, Shade(fade));
            }
            else
            {
                var across = new Vector3(frame.Et.X, 0f, frame.Et.Y) * (half * 1.6f);
                Ribbon(tip - across, tip + across, half * 0.5f, half * 0.5f, Shade(fade));
            }
        }
    }

    /// <summary>The carrier's own half-thickness, the one size constant in the picture. A needle's
    /// limb is needle-thin and a maul's is not, with no second constant to keep in step.</summary>
    private float CarrierHalf => (float)(_spec.CarrierRadius > 0 ? _spec.CarrierRadius : 0.12);

    /// <summary>
    /// A rig stroke's colour.
    ///
    /// A MISS IGNORES THE ELEMENT COLOUR AND ANY OVERRIDE, ENTIRELY. Every enemy telegraph in the
    /// game forces its colour to salmon; a marked failure that honoured that would render
    /// salmon-on-salmon and be invisible - the alarm would be quietest exactly where it fires most.
    /// </summary>
    private Color RigShade(float alpha, float heat)
        => _rig.IgnoreColourOverride
            ? new Color(_missColour.R, _missColour.G, _missColour.B, 1f)
            : Ember(alpha, heat);

    /// <summary>
    /// Distance from the camera, in tiles. Zero when there is no camera - a headless run, a frame
    /// before one exists - because "I cannot measure the distance" must not present as "it is far
    /// away", which would silently draw nothing and look exactly like the feature being broken.
    /// </summary>
    private float CameraDistance()
    {
        // The camera outlives one attack by a wide margin, but a scene change frees it while this
        // node is still fading. Reading a freed handle throws; the validity check is one interop call
        // against the ~700 this frame already makes.
        if (_cam is null || !GodotObject.IsInstanceValid(_cam)) return 0f;
        // The node itself sits at the origin and draws in absolute world coordinates, so its own
        // GlobalPosition says nothing about where the attack is. The carrier's pose does.
        return _cam.GlobalPosition.DistanceTo(P(_spec.OriginX, _spec.OriginY));
    }

    // ---- accretion: what the live edge sheds -----------------------------------------------------

    /// <summary>
    /// What the limb sheds as it travels.
    ///
    /// TWO ANCHOR SOURCES, ONE EMITTER. When a rig exists the ornament rides the limb - the primary
    /// stroke's free end, the point the eye is already tracking - and its word, count and behaviour
    /// come from the element row's own `sibling` through <see cref="DecorGlyphs"/>, the SAME table
    /// StatusDecor reads. When no rig exists - a skill carrier, an ability, bare hands - the anchors
    /// are today's exact edge placement, unchanged, so nothing that works today changes.
    ///
    /// There is deliberately no third case. A rig whose ornament is None has DECLARED that this limb
    /// sheds nothing (a dagger says so outright; an unrecognised sibling word says so by not being in
    /// the vocabulary), and falling back to generic motes there would be the plausible default that
    /// lets the next dead channel stay dead. A marked failure sheds nothing either: decorating an
    /// alarm is how an alarm stops looking like one.
    /// </summary>
    private void DrawOrnament(double edge, float frontAlpha)
    {
        if (_rig.IsNone)
        {
            switch (_spec.Kind)
            {
                case SweepKind.Arc: MotesArc(edge, frontAlpha); break;
                case SweepKind.Disc: MotesDisc(edge, frontAlpha); break;
                case SweepKind.Line:
                case SweepKind.Point: MotesLine(edge, frontAlpha); break;
                // Rect is a body volume translating along its facing. It has no leading EDGE to ride,
                // and decoration invented for it would describe something the carrier does not have.
                // LiveCarrierField states the same rule in a switch with a documented default arm.
            }
            return;
        }

        if (!_rig.Ornament.Any) return;
        ShedFromLimb(edge, frontAlpha);
    }

    /// <summary>
    /// The sibling word, shed off the limb.
    ///
    /// The vocabulary is <see cref="DecorGlyphs"/>' and nothing here authors one: this project's
    /// defining scar is three drifted copies of one table, and a fourth ornament vocabulary is how a
    /// fourth is born. An unknown word draws NOTHING, which is that table's published rule.
    ///
    /// What IS this file's own half is placement, which is the split DecorGlyphs states explicitly.
    /// The word's FAMILY decides how an instance behaves - rise away, fall through, cling to the
    /// surface, travel along it - and that family, in DecorGlyphs' own words, is "what reads at
    /// distance", not the glyph. The glyph itself is the one field of the vocabulary this consumer
    /// cannot honour: drawing it needs a mesh, a mesh needs a node, and a node per shedding attack is
    /// N draw calls exactly when a pack commits together. Saying so here rather than switching on
    /// Glyph to invent a flat approximation of eighteen silhouettes is the whole point - that switch
    /// would BE the fourth table.
    /// </summary>
    private void ShedFromLimb(double edge, float frontAlpha)
    {
        var orn = _rig.Ornament;
        if (!DecorGlyphs.TryLookup(orn.Word, out var entry)) return;

        // Where it is shed from: the limb's own anchor stroke at its free end, or - for a row that
        // declared no primary - the carrier's own live edge, which is where today's motes already sit.
        Vector3 anchor;
        Vector3 along;
        float outer;
        if (orn.AnchorStroke >= 0 && orn.AnchorStroke < _rig.Strokes.Length)
        {
            var stroke = _rig.Strokes[orn.AnchorStroke];
            var last = Math.Clamp((int)Math.Round(orn.AnchorT * (stroke.Count - 1)), 0,
                                  Math.Max(0, stroke.Count - 1));
            // A limb that has not appeared yet sheds nothing. A cracked ground ring cannot throw dust
            // before the mass has landed.
            if (!TryWorld(stroke, last, edge, edge, out anchor, out outer)) return;
            if (!TryWorld(stroke, Math.Max(0, last - 1), edge, edge, out var prev, out _))
                prev = anchor;
            along = anchor - prev;
        }
        else
        {
            var frame = LiveCarrierField.FrontFrame(_spec, edge, _bodyRadius, 0.0);
            if (!frame.Valid) return;
            anchor = P(_spec.OriginX + frame.Er.X * frame.R1, _spec.OriginY + frame.Er.Y * frame.R1);
            along = new Vector3(frame.Et.X, 0f, frame.Et.Y);
            outer = (float)frame.R1;
        }
        if (along.LengthSquared() <= 1e-8f) along = Dir(_spec.FacingDeg);
        along = along.Normalized();

        // The word was authored at a size; this carrier has its own. The word's intent wins inside
        // the bounds of what is plausible on THIS blade, so a needle cannot shed mist the size of the
        // needle and a maul's dust is not a speck. Entry's own doc says the numbers are the author's
        // intent rather than a contract, for exactly this.
        var mote = MoteSize();
        var half = Mathf.Clamp(entry.Scale * 0.5f, mote * 0.6f, mote * 2.2f);
        var amp = outer * 0.05f;
        var count = Math.Max(1, orn.Count);

        for (var i = 0; i < count; i++)
        {
            // RATE IS PACING, and it is the only thing Rate is read for: the count already IS the
            // rate against the ornament budget, and applying it twice would be the compounding the
            // force profile's own remarks document at length. A construct sheds from the first frame;
            // an insect, which sheds almost nothing, only late in its own swing.
            if (edge < (1f - orn.Rate) * ((i + 0.5f) / count)) continue;

            var h = Hash01(_seed, i + 192);
            var lateral = (h - 0.5f) * amp * 2f;
            var offset = GlyphDrift(entry.Family, along, edge, amp, h) + along * lateral;
            var stretch = entry.Family == DecorGlyphs.Family.Travel ? 2.4f : 1f;
            Glyphlet(anchor + offset, along, half * (0.7f + 0.6f * Hash01(_seed, i + 256)), stretch,
                     Ember(frontAlpha * 0.6f, 0.4f));
        }
    }

    /// <summary>
    /// How one shed instance behaves, from the sibling word's own family. These are the four
    /// behaviours <see cref="DecorGlyphs.Family"/> publishes, applied to a moving edge instead of to
    /// a body: RISE leaves the limb upward, FALL is held above it and sinks through, CLING stays on
    /// it, TRAVEL runs along behind it.
    ///
    /// The swing's own progress is the clock. There is no other one available and there must not be:
    /// a per-instance timer would be a second animation clock, which is the thing this whole node is
    /// built to not have.
    /// </summary>
    private static Vector3 GlyphDrift(DecorGlyphs.Family family, Vector3 along, double u, float amp,
                                      float h)
    {
        var t = (float)Mathf.Clamp(u, 0.0, 1.0);
        switch (family)
        {
            case DecorGlyphs.Family.Rise: return Vector3.Up * (amp * (0.4f + 1.4f * h));
            case DecorGlyphs.Family.Fall: return Vector3.Up * (amp * (0.9f - 1.8f * t));
            case DecorGlyphs.Family.Cling: return Vector3.Zero;
            case DecorGlyphs.Family.Travel: return -along * (amp * (0.6f + 1.8f * h));
            // The enum is closed and every member is handled. This arm exists so that adding a fifth
            // family and forgetting this switch sheds AT the anchor - visibly stuck to the limb -
            // rather than somewhere plausible that nobody would ever query.
            default: return Vector3.Zero;
        }
    }

    private void MotesArc(double edge, float frontAlpha)
    {
        var inner = Math.Max(0.0, _spec.InnerRadius);
        var outer = _spec.Radius;
        var ae = SweepSystem.BladeAngle(_spec, edge);
        // The outward and travel axes come from LiveCarrierField, which publishes the carrier's own
        // frame once. This line used to recompute the tangent as Dir(ae + SweepDir * 90) - a fourth
        // hand-written copy of a formula in a codebase whose named defect is three drifted copies of
        // one table, and one that silently disagreed with SweepSystem for a Disc.
        var frame = LiveCarrierField.FrontFrame(_spec, edge, 0.0, 0.0);
        if (!frame.Valid) return;
        var outward = new Vector3(frame.Er.X, 0f, frame.Er.Y);
        var tangent = new Vector3(frame.Et.X, 0f, frame.Et.Y);
        var size = MoteSize();
        var drift = (float)outer * 0.05f;

        for (var i = 0; i < _moteCount; i++)
        {
            var along = (i + 0.5f) / _moteCount;
            // Serration IS the scatter: a clean blade sheds in a tidy line down its edge, a torn one
            // flings the same motes off it.
            var spread = (Hash01(_seed, i) - 0.5f) * _serration * 6f;
            var rad = inner + (outer - inner) * Mathf.Clamp(along + spread, 0.05f, 1f);
            // Always a little BEHIND the live edge: a mote level with the blade reads as part of it
            // rather than as something it threw, and the front is the one part that has to stay
            // legible as the dangerous one.
            var lag = (1.0 + 5.0 * Hash01(_seed, i + 64)) * (_spec.ArcDegrees * 0.02);
            var p = Polar(ae - _spec.SweepDir * lag, rad) + MoteDrift(outward, tangent, i, drift);
            Mote(p, size * (0.6f + 0.5f * Hash01(_seed, i + 128)), Ember(frontAlpha * 0.55f, 0.35f));
        }

        // The tip is the fastest-moving point on a swing and the one the eye tracks, so it gets the
        // single hot accent. It sits just outside the drawn edge, where the serration already pushes.
        Mote(Polar(ae, outer * (1.0 + _serration)) + MoteDrift(outward, tangent, 0, drift * 0.6f),
             size * 1.7f, Ember(Mathf.Min(1f, frontAlpha), 0.7f));
    }

    private void MotesDisc(double edge, float frontAlpha)
    {
        var r = _spec.Radius * edge;
        if (r <= 1e-3) return;
        var size = MoteSize();
        var drift = (float)r * 0.05f;

        for (var i = 0; i < _moteCount; i++)
        {
            // Spaced round the rim and nudged by the hash, so a low mote count never reads as the
            // corners of a polygon.
            var ang = 360.0 * (i + 0.35 + 0.3 * Hash01(_seed, i)) / _moteCount;
            var outward = Dir(ang);
            var p = Polar(ang, r * (1.0 + _serration * 0.5))
                  + MoteDrift(outward, Dir(ang + 90.0), i, drift);
            Mote(p, size * (0.6f + 0.5f * Hash01(_seed, i + 128)), Ember(frontAlpha * 0.5f, 0.3f));
        }

        // An expanding ring has no tip. The accent goes where the caster is facing, which is where
        // the eye already is.
        Mote(Polar(_spec.FacingDeg, r)
             + MoteDrift(Dir(_spec.FacingDeg), Dir(_spec.FacingDeg + 90.0), 0, drift * 0.6f),
             size * 1.5f, Ember(Mathf.Min(1f, frontAlpha), 0.65f));
    }

    private void MotesLine(double edge, float frontAlpha)
    {
        var reach = _spec.Radius * edge;
        if (reach <= 1e-3) return;
        var axis = Dir(_spec.FacingDeg);
        var perp = Dir(_spec.FacingDeg + 90.0);
        var size = MoteSize();
        var drift = (float)reach * 0.04f;
        // The player's arrow sheds along the streak BuildLine draws, never back toward the bow (D19).
        // The same helper decides both, so there is no second formula; for every other carrier it is
        // 0 and the original span [0.35 reach, reach] below is kept expression for expression.
        var tailAt = PointTailAt(reach);

        for (var i = 0; i < _moteCount; i++)
        {
            // Crowded toward the tip, because a thrust or a beam is brightest where it is currently
            // arriving rather than along the length it has already claimed.
            var along = (i + 0.5f) / _moteCount;
            var d = tailAt > 0.0
                ? tailAt + (reach - tailAt) * along * along
                : reach * (0.35 + 0.65 * along * along);
            var off = (Hash01(_seed, i) - 0.5f) * (1f + _serration * 8f) * size * 2.5f;
            var p = Polar(_spec.FacingDeg, d) + perp * off + MoteDrift(axis, perp, i, drift);
            Mote(p, size * (0.6f + 0.5f * Hash01(_seed, i + 128)), Ember(frontAlpha * 0.5f, 0.3f));
        }

        Mote(Polar(_spec.FacingDeg, reach) + MoteDrift(axis, perp, 0, drift * 0.6f),
             size * 1.7f, Ember(Mathf.Min(1f, frontAlpha), 0.7f));
    }

    /// <summary>
    /// MOTION -> which way the edge throws what it sheds. The same vocabulary the impact burst and
    /// the skill assemblies read, so a rising element rises everywhere it appears rather than once
    /// per renderer. Deliberately small: a drift large enough to read as travel would start promising
    /// reach the carrier does not have.
    /// </summary>
    private Vector3 MoteDrift(Vector3 outward, Vector3 tangent, int i, float amp)
    {
        switch (_motion)
        {
            case "up": return Vector3.Up * amp;
            case "down": return Vector3.Down * (amp * 0.8f);
            case "in": return -outward * amp;
            case "out": return outward * amp;
            case "across": return tangent * (i % 2 == 0 ? amp : -amp);
            case "orbit": return -tangent * amp;
            case "chaotic":
                // Incommensurate frequencies off the index: scatter that never resolves into a fan.
                var t = i * 2.399f;
                return (outward * Mathf.Sin(t * 1.7f) + tangent * Mathf.Cos(t * 1.3f)
                        + Vector3.Up * Mathf.Sin(t * 0.9f)) * amp;
            default: return Vector3.Zero;
        }
    }

    /// <summary>The carrier's own half-thickness sets the scale, so a needle sheds needle-sized motes
    /// and a maul does not — there is no second size constant to keep in step with the blade.</summary>
    private float MoteSize() => Mathf.Clamp(CarrierHalf * 0.45f * (1f + _serration * 5f), 0.025f, 0.16f);

    /// <summary>One mote: a flat quad in the same plane the blade is drawn in, fading across itself so
    /// it reads as an ember rather than a tile. Six vertices into the surface that is already open —
    /// no node, no material, no tween, which is what lets this cost nothing worth measuring.</summary>
    private void Mote(Vector3 p, float half, Color c) => Glyphlet(p, Vector3.Right, half, 1f, c);

    /// <summary>
    /// The same quad, turned to face along <paramref name="along"/> and optionally stretched down it.
    ///
    /// <see cref="Mote"/> is the axis-aligned case of this and delegates to it rather than keeping its
    /// own four corners — with along = +X and no stretch the two are identical corner for corner, so
    /// there is one quad emitter here and not two that could drift.
    /// </summary>
    private void Glyphlet(Vector3 p, Vector3 along, float half, float stretch, Color c)
    {
        var f = new Vector3(along.X, 0f, along.Z);
        f = f.LengthSquared() > 1e-8f ? f.Normalized() : Vector3.Right;
        var side = new Vector3(-f.Z, 0f, f.X) * half;
        f *= half * stretch;
        Quad(p - f - side, p + f - side, p + f + side, p - f + side,
             c, new Color(c.R, c.G, c.B, c.A * 0.35f));
    }

    /// <summary>A mote's colour: the element's hue lifted toward white by <paramref name="heat"/>, so
    /// the tip accent reads hotter than the edge without inventing a second palette.</summary>
    private Color Ember(float alpha, float heat) =>
        new(Mathf.Lerp(_colour.R, 1f, heat), Mathf.Lerp(_colour.G, 1f, heat),
            Mathf.Lerp(_colour.B, 1f, heat), alpha);

    private static Vector3 Dir(double angleDeg)
    {
        var r = Mathf.DegToRad((float)angleDeg);
        return new Vector3(Mathf.Cos(r), 0, Mathf.Sin(r));
    }

    /// <summary>
    /// A seed for this sweep that is the same on every machine and in a replay. Deliberately not
    /// string.GetHashCode(): that is randomised per process in .NET, so the "deterministic" placement
    /// would have quietly differed between two runs of the same fight.
    ///
    /// IT NO LONGER HASHES THE FACING. Hashing it meant the same creature's same attack scattered
    /// differently depending on which way it happened to be pointing, which reads as noise rather
    /// than as variety - and it made a fight look different from two camera angles for no reason
    /// anyone could have named. Owner, hit group, radius, direction and kind are what identify a
    /// sweep; where it is aimed is not part of that.
    ///
    /// NAMED SpecSeed, NOT StableSeed. It hashes a different input from the shared seed stream in
    /// StableSeed.cs and stays exactly as it was (migrating it would move every mote in the game), but
    /// while a method here carried that name, the simple name StableSeed inside this class bound to
    /// the method and hid the type, so StableSeed.Hash01(...) could not have compiled here.
    /// </summary>
    private static int SpecSeed(SweepSpec spec)
    {
        unchecked
        {
            var h = 2166136261u;
            foreach (var ch in spec.OwnerId) { h ^= ch; h *= 16777619u; }
            foreach (var ch in spec.HitGroup) { h ^= ch; h *= 16777619u; }
            h ^= (uint)(int)Math.Round(spec.Radius * 32.0); h *= 16777619u;
            h ^= (uint)(spec.SweepDir * 31 + (int)spec.Kind); h *= 16777619u;
            return (int)h;
        }
    }

    /// <summary>Hash -> [0,1). Avalanched, so adjacent indices land nowhere near each other.</summary>
    private static float Hash01(int seed, int i)
    {
        unchecked
        {
            var h = (uint)(seed * 73856093) ^ (uint)((i + 1) * 19349663);
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return (h & 0xFFFFFFu) / 16777216f;
        }
    }
}
