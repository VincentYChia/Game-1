using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Game1.Godot;

/// <summary>
/// ENCHANTING Ã¢â‚¬â€ "Sigil Tapping" (an osu!-style timing game on a STATIC, full-screen rune).
///
/// ROUND-5 REWORK (player feedback verbatim): "The camera scroll is still not quite right. It centers automatically
/// now making mouse movements pretty minimal. The space bar timings aren't quite right either. I think more like an
/// OSU feeling would be optimal. The path is also just a mess, we can remove the current interpretation of it from
/// the minigame completely."
///
/// THE MINIGAME NOW (a clean osu!-style rhythm/timing game Ã¢â‚¬â€ NO camera, NO self-drawing pen, NO trace):
///   Ã¢â‚¬Â¢ The ENTIRE sigil is laid out STATICALLY, SCALED TO FIT the play area Ã¢â‚¬â€ every node visible at once at varied
///     screen positions, so the cursor travels across the whole pattern (this fixes "it centers automatically, mouse
///     movements minimal"). The connecting lines are drawn faintly as the pattern's aesthetic; the GAMEPLAY is tapping
///     the nodes in time. The camera NEVER moves.
///   Ã¢â‚¬Â¢ Nodes become HIT CIRCLES activated in SEQUENCE (sigil stroke order). Each upcoming node shows a large APPROACH
///     RING that shrinks toward the node's own radius over a lead time. You hit the node exactly as the shrinking ring
///     meets the node circle. The current node plus the next 1-2 show rings so you can read ahead (like osu!).
///   Ã¢â‚¬Â¢ NORMAL nodes (the majority): LEFT-CLICK the node as its approach ring converges. Click is the primary input.
///   Ã¢â‚¬Â¢ SPECIAL nodes (a minority, color-coded by effect family with a standardized look + a "SPACE" prompt): press
///     SPACE as the ring converges to FIRE the node's effect. Space's timing is now the SAME osu! approach-ring timing
///     (this fixes "the space bar timings aren't quite right"). Forgiving: a click on a special still counts as a timed
///     hit for combo (just doesn't fire the effect); a stray SPACE on a normal node is harmless.
///   Ã¢â‚¬Â¢ Grade by the ring/timing error at the moment of input: Perfect / Good / Miss, with a flash/burst + a floating
///     "Perfect/Good/Miss" label. SCORE = osu!-style accuracy + combo: perf = mean judgment (Perfect=1, GoodÃ¢â€°Ë†0.55,
///     Miss=0), boosted a little by max combo and by effect richness (fraction of specials fired). Bands: masher ~0.25,
///     competent ~0.60, expert ~0.95. The run ends after the LAST node resolves; a missed node just passes (no lock).
///
/// ROUND-7 REWORK (player feedback): timing now TRAVELS THE LINE at a real arc-length SPEED (px/sec), not a fixed
/// metronome, so a short segment is reached significantly sooner than a long one; the moving guide light IS that point
/// and each approach ring closes as the point arrives. The speed is a dynamic MOMENTUM layer - a good/perfect tap
/// accelerates it a lot, a miss decelerates it a lot (clamped fast-but-hittable, never stalls) - and the trace colour
/// runs cool -> theme -> hot with it. SPACE fires now land a much bigger, distinct shock. The ready card is centred.
///
/// perf Ã¢Ë†Ë† [0,1] is produced through the sacred seam and nothing else Ã¢â‚¬â€ Game1.Core is 0-diff. The tagÃ¢â€ â€™profile
/// derivation is preserved verbatim and REUSED to shape node count / WHICH nodes are special + their family / the
/// approach-ring LEAD TIME (harder Ã¢â€ â€™ faster rings) / hit-window tolerance, so tag THEMES stay consistent across
/// minigames. The sigil is the real pattern (procedural themed glyph via BuildSigilPolyline; ExtractPatternPoints
/// seam stays), fit-to-screen, flip-up intro included.
/// </summary>
public partial class EnchantingMinigame : MinigameOverlay
{
    protected override string Discipline => "adornments";
    protected override bool FullscreenScene => true;
    protected override bool ShowAmbient => true;
    protected override (Color Top, Color Bottom, Color Glow)? BackdropTint =>
        (new Color(0.13f, 0.09f, 0.18f), new Color(0.04f, 0.03f, 0.07f), new Color(0.72f, 0.42f, 1.0f));

    // ==================================================================== Ã‚Â§1 DATA MODEL

    // Ã‚Â§1.2 challenge archetype (typed by tag theme) Ã¢â‚¬â€ PRESERVED for the tagÃ¢â€ â€™profile derivation (it shapes the node's
    // timing feel). internal so a headless test can reference the enum returned by ResolveNodeKind.
    internal enum NodeKind
    {
        SpikeRun, HoldStill, Glide, HeavyLeap, MovingHazard,
        BlindDash, TightGap, SlowMoDodge, ChaosGate, Plain,
    }

    // Ã‚Â§1.3 one node = a VERTEX of the sigil, in stroke order. internal so a headless test can inspect BuildCourse.
    internal struct NodeSpec
    {
        public NodeKind Kind;
        public Vector2 Pos;         // px in a NORMALIZED design box (0..DESIGN); scaled to the surface, never scrolled
        public int IndexOnRing;     // stroke order index
        public int Family;          // 0..5 channel const Ã¢â€ â€™ colour + themed effect
        public int Tier;            // 1..4
        public double HitWindow;    // s Ã¢â‚¬â€ the node's Good timing tolerance (Perfect band = this * PERFECT_FRAC)
        public double Reward;       // per-node score weight (kept for derivation coherence)
        public uint SeedSalt;
        public string Label;        // material name (F1 log only)
        public bool IsSpecial;      // a color-coded SPECIAL node: click as normal + SPACE fires its effect
    }

    // Ã‚Â§3 state machine
    private enum Phase { Ready, Intro, Play, Settle, Done }

    // input-timing grade (per node) --------------------------------
    private enum Grade { None, Perfect, Good, Miss }

    // Ã‚Â§1.6 the whole run (single instance, reset each OnBegin)
    private List<NodeSpec> _nodes = new();   // the sigil node list, in stroke order
    private List<Edge> _edges = new();       // consecutive edges over _nodes (the faint sigil lines)
    private int _totalNodes;

    // Ã‚Â§1.4 stroke edge between two consecutive vertices (aesthetic lines only)
    internal struct Edge { public int A, B; public float Length; }

    // per-node resolution + judgment tracking -----------
    private Grade[] _grades = Array.Empty<Grade>();   // final judgment per node (None until resolved)
    private bool[] _fired = Array.Empty<bool>();      // true if a special node's effect was fired
    private int _nodesResolved;                        // nodes whose window has closed (input or auto-miss)
    private int _perfectCount, _goodCount, _missCount;
    private int _combo;                                // current consecutive Perfect/Good streak
    private int _maxCombo;
    private int _nextNode;                             // lowest-index unresolved node (the "current" hit target)

    // ---- STACKED THEMED EFFECTS ----
    // effect index 0..5 aligned with the channel constants (HEAT..AIR). Count = stacks.
    private readonly int[] _effectStacks = new int[MinigameTagEffects.N];
    private int _effectTotal;                 // ÃŽÂ£ stacks (drives richness + the running list)
    private int _specialsTotal;               // how many SPECIAL nodes the run offered (richness denominator)
    private double _effectFlash;              // >0 briefly after an effect stacks (juice)
    private int _lastEffectCh = -1;

    private Phase _phase = Phase.Ready;
    private double _runClock;                 // seconds since Play began (the timing reference)
    private double _introClock;
    private double _settleClock;
    private double _anim;
    private double _hitFlash;                 // >0 briefly after a graded input
    private Vector2 _hitFlashPos;
    private Color _hitFlashCol = Colors.White;
    private double _fireFlash;                // >0 briefly after a SPECIAL effect fires - drives a bigger, distinct shock
    private Vector2 _fireFlashPos;
    private Color _fireFlashCol = Colors.White;
    private RandomNumberGenerator _rng = new();

    // Ã‚Â§1.8 difficulty-interpolated params (set once in OnBegin via Interp)
    private double _windowScale;              // multiplies every node's hit window (tighter with points)
    private int _nodeCountBias;
    private double _leadTime;                 // approach-ring lead time (s): harder Ã¢â€ â€™ shorter Ã¢â€ â€™ faster rings
    private double _nodeInterval;             // seconds a base-speed point spends on an AVERAGE segment (the tempo seed)
    private double _specialFraction;          // ~ this fraction of nodes are color-coded specials

    // ---- LINEAR PLAYHEAD (round-7): timing travels the sigil at a real ARC-LENGTH speed (px/sec), not a metronome, so
    // a short segment is reached significantly sooner than a long one. The speed is DYNAMIC (accel on good, decel on miss).
    private double[] _nodeDist = Array.Empty<double>();  // cumulative arc-length (design px) from node 0 to each node
    private double _totalArc;                            // whole-path arc length (design px)
    private double _playDist;                            // the travelling point's arc distance (design px); starts negative (run-up)
    private double _speed;                               // current travel speed (design px/sec) - the momentum/difficulty layer
    private double _baseSpeed, _minSpeed, _maxSpeed;     // per-run derived (base from tag tempo; min/max = base * MUL consts)

    // the tag-folded course character profile (Ã‚Â§2)
    private MinigameModifierCommon.ModProfile _profile = new(6, 0);
    private int _dominantChannel = MinigameTagEffects.TERRA;

    // ==================================================================== Ã‚Â§4.1 CONSTANTS
    private const double FLIP_DUR = 0.90;         // flip-up intro
    private const double INTRO_HOLD = 0.55;       // brief settle after the flip before the first ring appears
    private const double SETTLE_DUR = 1.20;
    private const double HARD_CAP_S = 180.0;      // absolute safety cap

    // TIMING tuning (the feel dials to tune) ----------------------------------
    // Lead time = how long each approach ring is on screen before it converges. Longer = easier to read.
    private const double LEAD_EASY = 1.35;        // seconds (low difficulty) Ã¢â‚¬â€ slow, readable rings
    private const double LEAD_HARD = 0.72;        // seconds (high difficulty) Ã¢â‚¬â€ fast rings
    // Node interval = the rhythm tempo (seconds between successive convergences). Must exceed the miss window so a
    // node fully resolves before the next converges (kept via a floor in OnBegin).
    private const double INTERVAL_EASY = 0.95;
    private const double INTERVAL_HARD = 0.60;
    // hit windows (seconds) Ã¢â‚¬â€ the base Good tolerance; scaled per node by kind (tag-shaped) + difficulty.
    private const double PERFECT_FRAC = 0.42;     // Perfect band = the node's HitWindow * this
    private const double GOOD_VALUE = 0.55;       // a Good hit contributes this to the accuracy mean (Perfect = 1)

    // SPEED momentum dials (round-7) - the travelling point's speed is DYNAMIC: a good/perfect tap accelerates it a LOT,
    // a miss decelerates it a LOT, clamped to [base*MIN_SPEED_MUL, base*MAX_SPEED_MUL] so it stays fast-but-hittable and
    // never stalls. base speed itself is the tag/difficulty tempo, re-expressed as a linear speed (avg seg / _nodeInterval).
    private const double ACCEL_PERFECT = 1.30;    // a PERFECT tap multiplies speed by this (dramatic)
    private const double ACCEL_GOOD = 1.18;       // a GOOD tap multiplies speed by this
    private const double DECEL_MISS = 0.55;       // a MISS multiplies speed by this (dramatic drop)
    private const double MIN_SPEED_MUL = 0.55;    // floor   = base * this (never stalls)
    private const double MAX_SPEED_MUL = 3.20;    // ceiling = base * this (fast, still hittable)

    // approach ring geometry (design-space px; scaled by _S)
    private const float APPROACH_START_R = 74f;   // ring radius when it first appears (at activate - leadTime)
    private const float NODE_R = 15f;             // the node hit-circle radius (ring converges to ~this)
    private const float CLICK_SLOP = 26f;         // extra px added to NODE_R for click hit-testing (forgiving)

    // Ã‚Â§7 tier-gating threshold (kept for node-count / richness scaling)
    private const double RARE_PTS = 21;

    // perf blend weights (Ã‚Â§4 Ã¢â‚¬â€ accuracy dominant; combo + richness riders)
    private const double W_ACC = 0.78;
    private const double W_COMBO = 0.12;
    private const double W_RICHNESS = 0.10;

    // ==================================================================== Ã‚Â§6.1 SURFACE
    private static readonly Vector2 DESIGN = new(1280, 720);   // the normalized layout box the sigil is fit into
    private Control _surf = null!;
    private PanelContainer _readyBox = null!;
    private Button _channelBtn = null!;
    private Label _hint = null!;
    private float _flip;                 // [0,1] eased flip-up transition (what DrawSurface reads)
    private float _flipRaw;              // [0,1] linear flip progress (driven in OnTick)
    private float _S = 1f;               // designÃ¢â€ â€™surface scale (fit-to-screen)
    private Vector2 _origin = Vector2.Zero;  // top-left offset so the DESIGN box is centred in the surface

    // fx palette derived only from theme (Ã‚Â§6)
    private static readonly Color Ink = new(1f, 0.82f, 0.32f);      // gold ink (sigil aesthetic + Perfect flash)
    private static readonly Color Muddy = new(0.84f, 0.28f, 0.28f); // missed inscription
    private static readonly Color NormalDot = new(0.94f, 0.86f, 0.58f); // pale-gold NORMAL node (neutral, quiet)

    // floating labels ("Perfect!", "Ember!", ...) spawned on graded inputs / fired effects ----
    private sealed class FloatLabel { public Vector2 Pos; public string Text = ""; public Color Col; public double Age; public double Life = 0.9; public float Size = 20f; }
    private readonly List<FloatLabel> _floats = new();

    // [F1] event log + [F7] playtest notes (shared harness)
    private MinigameDevLog _dev = null!;

    // ==================================================================== Ã‚Â§5.x EFFECT VOCABULARY (Ã‚Â§2 Tag Theme Dictionary)
    // channel Ã¢â€ â€™ a consistent themed effect name (fire=Ember, water/ice=Frost, earth/metal=Ward, life=Vigor,
    // shadow=Hex, air=Gust). Small consistent vocabulary aligned with the master plan Ã‚Â§2.
    private static readonly string[] EffectName =
    { "Ember", "Frost", "Ward", "Vigor", "Hex", "Gust" };   // index == channel const HEAT..AIR

    // ==================================================================== Ã‚Â§2.2 BASE TABLE
    // OUR OWN sigil-reinterpreted magnitude table (full vocabulary Ã¢â‚¬â€ every entry authored to Ã‚Â§2).
    // Fields reinterpreted: Pot=Reward mult, Vol=hit-window delta, Time=tempo mult, Rx=lead-time mult.
    private static readonly Dictionary<string, (double Pot, double Vol, double Time, double Rx)> _baseTable = new()
    {
        // ---- FIRE bodies (haste+aggression+volatility Ã¢â€ â€™ tighten window, quicken tempo, faster rings) ----
        ["fire"] = (1.00, -10, 1.15, 0.85), ["flame"] = (1.00, -9, 1.14, 0.87), ["ember"] = (1.00, -6, 1.10, 0.90),
        ["molten"] = (1.02, -12, 1.10, 0.82), ["forge"] = (1.02, -5, 1.08, 0.90), ["volcanic"] = (1.03, -13, 1.10, 0.80),
        // ---- ENERGETIC RIDERS on the fire axis (amplifier/wildcard riders, milder than a raw fire body) ----
        ["lightning"] = (1.02, -11, 1.25, 0.75), ["storm"] = (1.02, -9, 1.20, 0.82), ["radiant"] = (1.05, -4, 1.10, 0.92),
        ["chaos"] = (1.00, -16, 1.05, 0.72), ["light"] = (1.06, -4, 1.06, 0.95),
        // ---- WATER (flow, forgiving pole) ----
        ["water"] = (1.00, +8, 0.95, 1.12), ["aqua"] = (1.00, +8, 0.95, 1.12), ["liquid"] = (1.00, +6, 0.96, 1.10), ["solvent"] = (0.98, +5, 0.98, 1.05),
        // ---- COLD/ICE (still pole, largest window-widen, slower tempo + slower rings) ----
        ["ice"] = (1.00, +12, 0.85, 1.30), ["frost"] = (1.00, +11, 0.86, 1.26), ["frozen"] = (1.00, +13, 0.83, 1.35), ["chill"] = (1.00, +9, 0.88, 1.20),
        // ---- EARTH/TERRA (solidity/resistance/mass) ----
        ["earth"] = (1.00, +6, 0.90, 1.18), ["stone"] = (1.00, +8, 0.88, 1.22), ["sand"] = (1.00, +4, 0.94, 1.08), ["mineral"] = (1.00, +6, 0.90, 1.18),
        // ---- metals (EARTH + hardness) ----
        ["metal"] = (1.02, +6, 0.90, 1.10), ["metallic"] = (1.05, +2, 0.95, 0.98), ["iron"] = (1.02, +6, 0.90, 1.10), ["steel"] = (1.06, +5, 0.90, 1.10),
        ["bronze"] = (1.04, +5, 0.91, 1.12), ["copper"] = (1.03, +5, 0.92, 1.10), ["tin"] = (1.02, +5, 0.92, 1.10), ["alloy"] = (1.10, +4, 0.94, 1.05),
        ["mithril"] = (1.14, +3, 0.98, 1.0), ["adamantine"] = (1.18, +7, 0.88, 1.10), ["silver"] = (1.08, +3, 0.94, 1.05), ["gold"] = (1.10, +3, 0.94, 1.05),
        ["orichalcum"] = (1.18, +2, 0.98, 0.98), ["crystal"] = (1.08, +5, 0.92, 1.12), ["gem"] = (1.10, +4, 0.93, 1.12),
        // ---- LIFE/GROVE (growth/vitality/spread Ã¢â€ â€™ livelier tempo, neutral window) ----
        ["wood"] = (1.00, +2, 0.98, 1.0), ["oak"] = (1.00, +2, 0.98, 1.0), ["ash"] = (1.00, +2, 0.98, 1.0), ["ironwood"] = (1.04, +2, 0.96, 1.0),
        ["ebony"] = (1.03, +1, 0.97, 1.0), ["birch"] = (1.00, +2, 0.99, 1.0), ["willow"] = (1.00, +3, 0.99, 1.02), ["worldtree"] = (1.14, +1, 0.98, 0.98),
        ["exotic"] = (1.10, 0, 0.98, 0.98), ["plant"] = (1.02, +2, 0.98, 1.0), ["herb"] = (1.04, +2, 0.98, 1.0), ["living"] = (1.03, +1, 0.99, 1.0),
        ["leather"] = (1.00, +2, 0.97, 1.02), ["monster"] = (1.04, -2, 1.00, 0.95), ["fang"] = (1.03, -2, 1.02, 0.95), ["scales"] = (1.03, +2, 0.98, 1.05),
        ["bone"] = (1.02, +3, 0.97, 1.08), ["gel"] = (0.98, +3, 0.98, 1.05), ["carapace"] = (1.03, +4, 0.96, 1.10), ["blood"] = (1.06, -4, 1.02, 0.85),
        // ---- SHADOW/UMBRA (entropy/risk/hidden Ã¢â€ â€™ asymmetric; pure bodies steadier, toxic riders faster) ----
        ["void"] = (1.04, -4, 1.06, 1.04), ["dark"] = (1.00, -3, 1.02, 1.02), ["shadow"] = (1.02, -2, 1.02, 1.02), ["spectral"] = (0.92, -3, 1.10, 1.06),
        ["poison"] = (1.06, -5, 1.0, 0.90), ["venom"] = (1.06, -5, 1.0, 0.90), ["toxic"] = (1.06, -5, 1.0, 0.90), ["acid"] = (1.05, -6, 0.98, 0.82),
        ["arcane"] = (1.16, -4, 1.05, 1.02), ["magical"] = (1.14, -2, 1.03, 0.98), ["essence"] = (1.16, -1, 1.02, 0.95),
        // ---- AIR/WIND (speed/lightness/evasion Ã¢â€ â€™ sweeping arcs; fast+light, slight widen) ----
        ["air"] = (1.00, +3, 1.15, 0.92), ["wind"] = (1.00, +3, 1.15, 0.92), ["vapor"] = (1.00, +2, 1.12, 0.94), ["gas"] = (1.00, +1, 1.12, 0.90),
        // ---- Quality/Grade (magnitude) ----
        ["starter"] = (0.90, +3, 0.98, 1.02), ["basic"] = (0.92, +2, 0.99, 1.0), ["common"] = (0.95, +1, 1.0, 1.0), ["standard"] = (1.00, 0, 1.0, 1.0),
        ["uncommon"] = (1.05, -1, 1.0, 1.0), ["fine"] = (1.08, +1, 1.0, 1.0), ["quality"] = (1.11, +1, 1.0, 1.0), ["refined"] = (1.13, +2, 1.0, 1.0),
        ["rare"] = (1.16, +1, 1.0, 1.0), ["advanced"] = (1.19, +1, 1.0, 0.98), ["precious"] = (1.22, +2, 1.0, 1.0), ["epic"] = (1.22, +2, 1.0, 0.98),
        ["legendary"] = (1.28, +3, 1.0, 0.98), ["mythical"] = (1.32, +3, 1.0, 1.0), ["ancient"] = (1.25, +3, 1.0, 1.02),
        ["superior"] = (1.14, +2, 1.0, 1.0), ["pure"] = (1.10, +4, 1.0, 1.02), ["holy"] = (1.15, +3, 1.0, 0.98), ["material"] = (1.00, 0, 1.0, 1.0), ["mundane"] = (0.85, 0, 1.0, 1.05),
        // ---- Physical/Structural ----
        ["durable"] = (1.00, +4, 0.95, 1.10), ["strong"] = (1.10, +2, 1.0, 0.95), ["hard"] = (1.00, +5, 0.94, 1.10), ["solid"] = (1.00, +6, 0.92, 1.15),
        ["dense"] = (1.00, +5, 0.90, 1.18), ["heavy"] = (1.00, +4, 0.88, 1.15),
        ["sharp"] = (1.05, -6, 1.05, 0.80),
        ["layered"] = (1.00, +2, 0.98, 1.05), ["flexible"] = (1.00, +3, 1.02, 1.02), ["versatile"] = (1.05, +1, 1.0, 0.98), ["memory"] = (1.05, +2, 0.98, 1.02),
        // ---- Exotic/Rule-benders ----
        ["quantum"] = (1.00, -4, 1.05, 0.85), ["impossible"] = (1.20, -6, 1.05, 0.90), ["power"] = (1.25, -3, 1.05, 0.85),
        ["temporal"] = (1.10, +8, 0.85, 1.30),
        ["harmony"] = (1.10, +8, 0.98, 1.10),
        ["dangerous"] = (1.10, -12, 1.02, 0.72),
        ["elemental"] = (1.10, -3, 1.02, 0.88),
        // ---- Function/Output ----
        ["weapon"] = (1.08, -6, 1.05, 0.82), ["combat"] = (1.06, -5, 1.02, 0.82), ["explosive"] = (1.10, -14, 1.05, 0.68), ["strength"] = (1.15, -3, 1.0, 0.90),
        ["armor"] = (1.04, +9, 0.90, 1.20), ["protection"] = (1.05, +8, 0.92, 1.18), ["defense"] = (1.02, +8, 0.92, 1.18), ["resistance"] = (1.00, +7, 0.94, 1.15),
        ["healing"] = (1.05, +6, 0.95, 1.15), ["regeneration"] = (1.05, +7, 0.95, 1.18), ["buff"] = (1.10, +2, 1.0, 0.95),
        ["enhancement"] = (1.12, +2, 1.0, 0.98), ["utility"] = (1.00, +2, 1.0, 1.0), ["tool"] = (1.03, +4, 0.96, 1.10), ["potion"] = (1.02, +2, 1.0, 1.02),
        ["consumable"] = (1.00, +2, 1.0, 1.02), ["crafting"] = (1.02, +3, 0.98, 1.05), ["engineering"] = (1.04, +4, 0.96, 1.10), ["fishing"] = (1.00, +3, 0.98, 1.10),
        ["speed"] = (1.05, -3, 1.20, 0.70), ["agility"] = (1.04, -2, 1.15, 0.75),
    };

    // Ã‚Â§2.2 exception table (channel emphasis for tie-break/tint reads only)
    private static readonly Dictionary<string, (int Ch, double Mul)[]> _chExc = new()
    {
        ["lightning"] = new[] { (MinigameTagEffects.HEAT, 1.5) }, ["radiant"] = new[] { (MinigameTagEffects.HEAT, 1.4) },
        ["chaos"] = new[] { (MinigameTagEffects.HEAT, 1.5) }, ["void"] = new[] { (MinigameTagEffects.UMBRA, 1.5) },
        ["dark"] = new[] { (MinigameTagEffects.UMBRA, 1.3) }, ["arcane"] = new[] { (MinigameTagEffects.UMBRA, 1.25) },
        ["essence"] = new[] { (MinigameTagEffects.GROVE, 1.3), (MinigameTagEffects.UMBRA, 1.25) }, ["spectral"] = new[] { (MinigameTagEffects.UMBRA, 1.35) },
        ["blood"] = new[] { (MinigameTagEffects.GROVE, 1.3), (MinigameTagEffects.UMBRA, 1.25) },
        ["metallic"] = new[] { (MinigameTagEffects.TERRA, 1.3) }, ["alloy"] = new[] { (MinigameTagEffects.TERRA, 1.3) },
        ["strong"] = new[] { (MinigameTagEffects.TERRA, 1.3) }, ["sharp"] = new[] { (MinigameTagEffects.TERRA, 1.25) }, ["hard"] = new[] { (MinigameTagEffects.TERRA, 1.2) },
        ["speed"] = new[] { (MinigameTagEffects.AIR, 1.3) }, ["agility"] = new[] { (MinigameTagEffects.AIR, 1.25) }, ["flexible"] = new[] { (MinigameTagEffects.AIR, 1.2) },
        ["elemental"] = new[] { (MinigameTagEffects.HEAT, 1.25), (MinigameTagEffects.AIR, 1.25) },
        ["armor"] = new[] { (MinigameTagEffects.TERRA, 1.3) }, ["protection"] = new[] { (MinigameTagEffects.TERRA, 1.3) },
        ["defense"] = new[] { (MinigameTagEffects.TERRA, 1.3) }, ["solvent"] = new[] { (MinigameTagEffects.AQUA, 1.3) },
    };

    // Ã‚Â§2.2 per-channel theme-default character (the "plain body" of each family), for the no-op guard
    private static readonly Dictionary<int, (double Pot, double Vol, double Time, double Rx)> _channelDefault = new()
    {
        [MinigameTagEffects.HEAT] = (1.00, -8, 1.12, 0.85),
        [MinigameTagEffects.AQUA] = (1.00, +7, 0.94, 1.20),
        [MinigameTagEffects.TERRA] = (1.00, +6, 0.90, 1.18),
        [MinigameTagEffects.GROVE] = (1.00, +2, 0.98, 1.0),
        [MinigameTagEffects.UMBRA] = (1.02, -3, 1.02, 1.02),
        [MinigameTagEffects.AIR] = (1.00, +3, 1.14, 0.90),
    };

    // ==================================================================== Ã‚Â§2.4 ResolveChannel
    // Inline mirror of MinigameTagEffects.Resolve (which is private). Only the channel int is needed.
    private static readonly Dictionary<string, int> _tagChannel = new()
    {
        ["fire"] = MinigameTagEffects.HEAT, ["flame"] = MinigameTagEffects.HEAT, ["ember"] = MinigameTagEffects.HEAT,
        ["molten"] = MinigameTagEffects.HEAT, ["forge"] = MinigameTagEffects.HEAT, ["volcanic"] = MinigameTagEffects.HEAT,
        ["lightning"] = MinigameTagEffects.HEAT, ["storm"] = MinigameTagEffects.HEAT, ["radiant"] = MinigameTagEffects.HEAT,
        ["chaos"] = MinigameTagEffects.HEAT, ["light"] = MinigameTagEffects.HEAT,
        ["water"] = MinigameTagEffects.AQUA, ["aqua"] = MinigameTagEffects.AQUA, ["ice"] = MinigameTagEffects.AQUA,
        ["frost"] = MinigameTagEffects.AQUA, ["frozen"] = MinigameTagEffects.AQUA, ["liquid"] = MinigameTagEffects.AQUA, ["chill"] = MinigameTagEffects.AQUA,
        ["earth"] = MinigameTagEffects.TERRA, ["stone"] = MinigameTagEffects.TERRA, ["metal"] = MinigameTagEffects.TERRA,
        ["iron"] = MinigameTagEffects.TERRA, ["crystal"] = MinigameTagEffects.TERRA, ["gem"] = MinigameTagEffects.TERRA,
        ["mineral"] = MinigameTagEffects.TERRA, ["sand"] = MinigameTagEffects.TERRA, ["sharp"] = MinigameTagEffects.TERRA,
        ["alloy"] = MinigameTagEffects.TERRA, ["durable"] = MinigameTagEffects.TERRA, ["strong"] = MinigameTagEffects.TERRA,
        ["wood"] = MinigameTagEffects.GROVE, ["plant"] = MinigameTagEffects.GROVE, ["herb"] = MinigameTagEffects.GROVE,
        ["leather"] = MinigameTagEffects.GROVE, ["living"] = MinigameTagEffects.GROVE, ["monster"] = MinigameTagEffects.GROVE,
        ["fang"] = MinigameTagEffects.GROVE, ["scales"] = MinigameTagEffects.GROVE, ["bone"] = MinigameTagEffects.GROVE, ["gel"] = MinigameTagEffects.GROVE, ["carapace"] = MinigameTagEffects.GROVE,
        ["void"] = MinigameTagEffects.UMBRA, ["dark"] = MinigameTagEffects.UMBRA, ["shadow"] = MinigameTagEffects.UMBRA,
        ["spectral"] = MinigameTagEffects.UMBRA, ["blood"] = MinigameTagEffects.GROVE, ["poison"] = MinigameTagEffects.UMBRA,
        ["venom"] = MinigameTagEffects.UMBRA, ["toxic"] = MinigameTagEffects.UMBRA, ["acid"] = MinigameTagEffects.UMBRA,
        ["arcane"] = MinigameTagEffects.UMBRA, ["magical"] = MinigameTagEffects.UMBRA, ["essence"] = MinigameTagEffects.UMBRA,
        ["air"] = MinigameTagEffects.AIR, ["wind"] = MinigameTagEffects.AIR, ["vapor"] = MinigameTagEffects.AIR, ["gas"] = MinigameTagEffects.AIR,
    };
    private static readonly HashSet<string> _metalSet = new() { "copper", "tin", "steel", "mithril", "bronze", "adamantine", "silver", "gold", "orichalcum" };
    private static readonly HashSet<string> _woodSet = new() { "oak", "ash", "ironwood", "ebony", "worldtree", "exotic", "birch", "willow" };

    internal static int? ResolveChannel(string tag)
    {
        if (tag == null) return null;
        if (_tagChannel.TryGetValue(tag, out var ch)) return ch;
        if (_metalSet.Contains(tag)) return MinigameTagEffects.TERRA;
        if (_woodSet.Contains(tag)) return MinigameTagEffects.GROVE;
        return null;
    }

    // cold-tag set that disambiguates AQUA (water flows vs ice controls) Ã¢â‚¬â€ Ã‚Â§2.1(A)
    private static readonly HashSet<string> _coldTags = new() { "ice", "frost", "frozen", "chill" };

    // ==================================================================== BUILD UI (Ã‚Â§6.1)
    protected override void BuildUi(VBoxContainer host)
    {
        var wrap = new Control
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        wrap.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        host.AddChild(wrap);

        // The play surface uses MouseFilter=Stop and a GuiInput handler for the LEFT-CLICK Ã¢â‚¬â€ the robust, proven pattern
        // (Alchemy uses exactly this). Routing the click through GuiInput on a Stop-filter Control that covers the whole
        // scene guarantees the click REACHES us: it can't be swallowed by a parent GUI panel (the trap that broke
        // Refining's mouse). mb.Position here is already in _surf-local space, which is exactly what S2D expects.
        _surf = new Control { MouseFilter = Control.MouseFilterEnum.Stop };
        _surf.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _surf.Draw += DrawSurface;
        _surf.GuiInput += OnSurfaceInput;
        wrap.AddChild(_surf);

        // Ready prompt box (element #14) Ã¢â‚¬â€ a PanelContainer centred on screen, built from the shared instructions card.
        // The box hugs its content and is kept centred by a full-rect CenterContainer (re-centres every layout). The
        // old SetAnchorsPreset(Center) sized the box at build time when its size was still 0, so it drifted bottom-right;
        // a CenterContainer fixes that the same way Alchemy's ready card does. MouseFilter=Ignore so a click OUTSIDE the
        // card still falls through to _surf (begin the run); the CHANNEL button inside still gets its own clicks.
        _readyBox = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        _readyBox.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.06f, 0.04f, 0.10f, 0.95f), Accent, 3, 14));
        var readyCenter = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        readyCenter.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        readyCenter.AddChild(_readyBox);
        wrap.AddChild(readyCenter);

        var pad = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride($"margin_{side}", 18);
        _readyBox.AddChild(pad);

        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 14);
        pad.AddChild(col);

        // shared instructions card (GOAL / CONTROLS / TIPS) Ã¢â‚¬â€ clean, titled, readable
        col.AddChild(MinigameInstructions.Build(
            "Sigil Tapping",
            "The whole rune is laid out before you. Tap each node in sequence exactly as its shrinking approach ring closes onto it.",
            new (string, string)[]
            {
                ("LEFT-CLICK", "tap each node as its ring closes"),
                ("SPACE", "tap a glowing SPECIAL node to fire its effect"),
            },
            new[]
            {
                "A moving light runs the path ahead of you - follow it to the next node.",
                "Hit right as the ring meets the node for a PERFECT.",
                "Glowing color-coded nodes want SPACE - a click still counts, it just skips the effect.",
                "Keep the combo alive; a miss just passes, it never ends the run.",
            },
            Accent));

        _channelBtn = new Button { Text = "CHANNEL   [Space]", FocusMode = Control.FocusModeEnum.None };
        _channelBtn.AddThemeFontSizeOverride("font_size", 20);
        _channelBtn.Pressed += StartFlip;
        col.AddChild(_channelBtn);

        // Persistent legend (element #15) Ã¢â‚¬â€ bottom centre. Plain ASCII, the controls.
        _hint = new Label
        {
            Text = "LEFT-CLICK a node as its ring closes   -   SPACE on a glowing SPECIAL node to fire its effect",
            Modulate = new Color(0.86f, 0.8f, 0.98f),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _hint.AddThemeFontSizeOverride("font_size", 15);
        _hint.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _hint.OffsetTop = -34; _hint.OffsetBottom = -10; _hint.OffsetLeft = -620; _hint.OffsetRight = 620;
        wrap.AddChild(_hint);

        // shared F1/F7 dev harness
        _dev = new MinigameDevLog("adornments");
        _dev.Context = () => $"t={_runClock,5:0.0} | {_phase,-6} | acc {Accuracy() * 100:0}% | combo {_combo} | fx {_effectTotal} | spd {_speed:0}";
        _dev.NoteSubmitted += OnDevNote;
        _dev.BuildNotesPanel(wrap);
    }

    private void OnDevNote(string note)
    {
        _dev.Note(note, new[]
        {
            $"phase={_phase} clock={_runClock:0.0} nextNode={_nextNode}/{_totalNodes}",
            $"perfect={_perfectCount} good={_goodCount} miss={_missCount} combo={_combo} maxCombo={_maxCombo}",
            $"acc={Accuracy():0.00} rich={EffectRichness():0.00} perf(proj)={ProjectedPerf():0.00}",
            $"effects=[{EffectListString()}] specials {_effectTotal}/{_specialsTotal}",
        });
    }

    // ==================================================================== Ã‚Â§1.8 Interp
    internal static double Interp(double easy, double hard, double points)
        => easy + (hard - easy) * Math.Clamp((points - 1.0) / 79.0, 0.0, 1.0);

    private double Interp(double easy, double hard) => Interp(easy, hard, DifficultyPoints);

    // ==================================================================== ON BEGIN
    protected override void OnBegin()
    {
        // difficulty-interpolated params (Ã‚Â§1.8 / Ã‚Â§7)
        _windowScale = Interp(1.05, 0.60);         // tighter node hit window with points
        _nodeCountBias = (int)Math.Round(Interp(1, 5));
        _specialFraction = Interp(0.28, 0.36);     // fraction of nodes that are color-coded specials (a minority)

        // build the sigil (deterministic from craft + tags) Ã¢â‚¬â€ Ã‚Â§2 / Ã‚Â§6.2 / Ã‚Â§7 / Ã‚Â§8
        var built = BuildCourse(Recipe, DifficultyPoints, DifficultyTier, out var prof, out var dom, out var totalMain);
        _nodes = built.Nodes;
        _edges = built.Edges;
        _profile = prof;
        _dominantChannel = dom;
        _totalNodes = totalMain;
        _rng = built.Rng;

        // ---- TIMING: tag tempo (Time) + lead-ring vigor (Rx) folded with difficulty ----
        var tagTempo = Math.Clamp(_profile.Time, 0.75, 1.35);   // fire fast, ice slow
        var tagLead = Math.Clamp(_profile.Rx, 0.6, 1.6);        // fire rings faster, ice rings slower
        _leadTime = Interp(LEAD_EASY, LEAD_HARD) * tagLead;
        _leadTime = Math.Clamp(_leadTime, 0.45, 1.8);
        // node interval (the rhythm): tag tempo speeds/slows it; floored so a node fully resolves before the next fires.
        _nodeInterval = Interp(INTERVAL_EASY, INTERVAL_HARD) / tagTempo;
        _nodeInterval = Math.Clamp(_nodeInterval, 0.42, 1.30);

        // the tempo now sets the travelling point's BASE SPEED (design-px/sec): base = AVERAGE segment length /
        // _nodeInterval, so a SHORT segment is crossed proportionally FASTER than a long one (round-7). The speed then
        // flexes dynamically during play. Distances (not fixed times) drive every node's convergence moment + its ring.
        ComputeNodeDistances();
        var avgSeg = _nodes.Count > 1 ? _totalArc / (_nodes.Count - 1) : 200.0;
        _baseSpeed = Math.Clamp(avgSeg / Math.Max(0.05, _nodeInterval), 120.0, 900.0);
        _minSpeed = _baseSpeed * MIN_SPEED_MUL;
        _maxSpeed = _baseSpeed * MAX_SPEED_MUL;
        _speed = _baseSpeed;
        // start the point BEHIND node 0 (a run-up) so the very first approach ring has room to shrink fully on screen.
        _playDist = -(_leadTime + 0.25) * _baseSpeed;

        // reset run state
        _grades = new Grade[_nodes.Count];
        _fired = new bool[_nodes.Count];
        _nodesResolved = 0;
        _perfectCount = _goodCount = _missCount = 0;
        _combo = 0; _maxCombo = 0;
        _nextNode = 0;
        _floats.Clear();
        Array.Clear(_effectStacks, 0, _effectStacks.Length);
        _effectTotal = 0; _effectFlash = 0; _lastEffectCh = -1;
        _specialsTotal = _nodes.Count(n => n.IsSpecial);
        _runClock = 0; _introClock = 0; _settleClock = 0; _anim = 0; _hitFlash = 0; _fireFlash = 0;
        _phase = Phase.Ready;
        _flip = 0f; _flipRaw = 0f;

        SetHeaderSub("the sigil lifts - tap each node as its ring closes");
        SetQuality(0);
        HideTimer();

        _readyBox.Visible = true;
        _hint.Visible = true;

        // F1 session header (Ã‚Â§10)
        var estRun = _baseSpeed > 1 ? (_leadTime + 0.25) + _totalArc / _baseSpeed : 0;   // at base speed (speed flexes live)
        var header = new List<string>
        {
            $"output={Recipe?.OutputId ?? "debug"} tier={DifficultyTier} pts={DifficultyPoints:0.#}",
            $"nodes={_nodes.Count} specials={_specialsTotal} dominant={MinigameTagEffects.ChannelName(_dominantChannel)}",
            $"leadTime={_leadTime:0.00}s baseSpd={_baseSpeed:0}px/s spd[{_minSpeed:0}..{_maxSpeed:0}] arc={_totalArc:0}px runLen~{estRun:0.0}s perfFrac={PERFECT_FRAC:0.00} goodVal={GOOD_VALUE:0.00}",
        };
        for (var i = 0; i < _nodes.Count; i++)
            header.Add($"n{i} {(_nodes[i].IsSpecial ? "SPECIAL" : "normal")} {_nodes[i].Kind} fam{_nodes[i].Family}({EffectName[Math.Clamp(_nodes[i].Family, 0, 5)]}) tier{_nodes[i].Tier} win{_nodes[i].HitWindow:0.00} dist{_nodeDist[i]:0}px");
        _dev.BeginSession(header);

        _surf.QueueRedraw();
    }

    // Precompute each node's CUMULATIVE ARC-LENGTH along the sigil (design px). The travelling point advances this same
    // arc-length at _speed px/sec, so a node's convergence moment is "when the point's distance reaches the node's
    // distance" - a short segment is reached proportionally sooner than a long one (round-7), not on a fixed metronome.
    private void ComputeNodeDistances()
    {
        _nodeDist = new double[_nodes.Count];
        if (_nodes.Count == 0) { _totalArc = 0; return; }
        _nodeDist[0] = 0;
        for (var i = 1; i < _nodes.Count; i++)
        {
            // _edges are consecutive (i-1 -> i), so edge i-1 spans node i-1 to node i; fall back to a point-distance.
            var segLen = i - 1 < _edges.Count ? _edges[i - 1].Length : _nodes[i - 1].Pos.DistanceTo(_nodes[i].Pos);
            _nodeDist[i] = _nodeDist[i - 1] + Math.Max(1.0, segLen);
        }
        _totalArc = _nodeDist[^1];
    }

    private void StartFlip()
    {
        if (_phase != Phase.Ready) return;
        _readyBox.Visible = false;
        _phase = Phase.Intro;
        _dev.Log("FLIP-UP start");
        _flipRaw = 0f;
        _flip = 0f;
        _introClock = 0;
    }

    // ==================================================================== SIGIL BUILD (Ã‚Â§2/Ã‚Â§6.2/Ã‚Â§7/Ã‚Â§8)
    internal sealed class Course
    {
        public List<NodeSpec> Nodes = new();
        public List<Edge> Edges = new();
        public RandomNumberGenerator Rng = new();
    }

    // Ã‚Â§8 FNV-1a hash over UTF-8 bytes (deterministic, no wall-clock / System.Random)
    internal static ulong Hash64(string s)
    {
        ulong h = 14695981039346656037UL;
        var bytes = Encoding.UTF8.GetBytes(s ?? "");
        foreach (var b in bytes) { h ^= b; h *= 1099511628211UL; }
        return h;
    }

    // Ã‚Â§2.6 build the tag-folded course-character profile (with the Ã‚Â§2.2 no-op guard) Ã¢â‚¬â€ PRESERVED verbatim
    internal static MinigameModifierCommon.ModProfile BuildCourseProfile(Dictionary<string, int> counts, int maxTier)
    {
        var p = new MinigameModifierCommon.ModProfile(6, 0);

        // NO-OP GUARD (Ã‚Â§2.2): working table = _baseTable + a theme-default entry for every unkeyed tag
        var table = new Dictionary<string, (double Pot, double Vol, double Time, double Rx)>(_baseTable);
        foreach (var tag in counts.Keys)
            if (!table.ContainsKey(tag))
                table[tag] = _channelDefault[ResolveChannel(tag) ?? MinigameTagEffects.TERRA];

        MinigameModifierCommon.Fold(p, counts, table, _chExc);
        p.Rx *= 1 + (Math.Max(1, maxTier) - 1) * 0.05;   // tier vigor bump (alchemy parity)
        MinigameModifierCommon.Clamp(p,
            potLo: 0.6, potHi: 1.6,
            volLo: -24, volHi: 24,
            timeLo: 0.75, timeHi: 1.35,
            rxLo: 0.6, rxHi: 1.6,
            chLo: 0.35, chHi: 2.5);
        return p;
    }

    // Ã‚Â§2.1(A) resolve the NodeKind for one ingredient's ordered tag list Ã¢â‚¬â€ PRESERVED (shapes the node's timing feel)
    internal static NodeKind ResolveNodeKind(IReadOnlyList<string> tags)
    {
        if (tags == null || tags.Count == 0) return NodeKind.Plain;

        var set = new HashSet<string>(tags);
        if (set.Contains("chaos") || set.Contains("dangerous")) return NodeKind.ChaosGate;
        if (set.Contains("temporal")) return NodeKind.SlowMoDodge;
        if (set.Contains("sharp")) return NodeKind.TightGap;

        var rank = 0; var any = false;
        var w = new double[MinigameTagEffects.N];
        foreach (var t in tags)
        {
            var ch = ResolveChannel(t);
            var weight = rank switch { 0 => 4.0, 1 => 3.0, 2 => 2.0, _ => 1.0 };
            rank++;
            if (ch == null) continue;
            w[ch.Value] += weight; any = true;
        }
        if (!any) return NodeKind.Plain;

        var dom = 0;
        for (var i = 1; i < MinigameTagEffects.N; i++) if (w[i] > w[dom]) dom = i;

        switch (dom)
        {
            case MinigameTagEffects.HEAT: return NodeKind.SpikeRun;
            case MinigameTagEffects.AQUA:
                return _coldTags.Overlaps(set) ? NodeKind.HoldStill : NodeKind.Glide;
            case MinigameTagEffects.AIR: return NodeKind.Glide;
            case MinigameTagEffects.TERRA: return NodeKind.HeavyLeap;
            case MinigameTagEffects.GROVE: return NodeKind.MovingHazard;
            case MinigameTagEffects.UMBRA: return NodeKind.BlindDash;
            default: return NodeKind.Plain;
        }
    }

    // Ã‚Â§4.3 base HIT WINDOW per kind (fire tight, ice/water wide) Ã¢â‚¬â€ the Good tolerance in seconds
    private static double BaseWin(NodeKind k) => k switch
    {
        NodeKind.SpikeRun => 0.42, NodeKind.TightGap => 0.34, NodeKind.MovingHazard => 0.55, NodeKind.BlindDash => 0.50,
        NodeKind.Glide => 0.90, NodeKind.HeavyLeap => 0.70, NodeKind.HoldStill => 0.80, NodeKind.SlowMoDodge => 0.65,
        NodeKind.ChaosGate => 0.44, NodeKind.Plain => 0.62, _ => 0.5,
    };

    private Course BuildCourse(RecipeContext? recipe, double points, string tier,
        out MinigameModifierCommon.ModProfile profile, out int dominantChannel, out int totalMainline)
    {
        var course = new Course();

        // ---- gather inputs (synthesize a debug recipe if null, Ã‚Â§8.4) ----
        var inputs = new List<(string Id, string Name, List<string> Tags, int Qty, int Tier)>();
        var outputTags = new List<string>();
        var craftId = recipe?.OutputId ?? "debug";
        if (recipe?.Inputs is { Count: > 0 })
        {
            foreach (var ing in recipe.Inputs)
                inputs.Add((ing.Id, ing.Name, ing.Tags ?? new List<string>(), Math.Max(1, ing.Qty), Math.Max(1, ing.MaterialTier)));
            outputTags = recipe.OutputTags ?? new List<string>();
        }
        else
        {
            inputs.Add(("oak", "Oak", new List<string> { "wood" }, 1, 1));
            inputs.Add(("iron", "Iron", new List<string> { "iron", "metal" }, 1, 1));
            inputs.Add(("ember", "Ember", new List<string> { "fire", "ember" }, 1, 1));
            outputTags = new List<string> { "utility", "wood" };
        }

        // ---- seed the run RNG (Ã‚Â§8) ----
        var allTags = new List<string>();
        foreach (var i in inputs) allTags.AddRange(i.Tags);
        allTags.AddRange(outputTags);
        var tagSig = string.Join(",", allTags.OrderBy(t => t, StringComparer.Ordinal));
        course.Rng.Seed = Hash64(craftId + "|" + tagSig + "|" + tier);

        // ---- (B) course-character profile over the tag pool (Ã‚Â§2.6) ----
        var counts = new Dictionary<string, int>();
        foreach (var i in inputs)
            foreach (var t in i.Tags)
                counts[t] = counts.GetValueOrDefault(t) + i.Qty;
        foreach (var t in outputTags)
            counts[t] = counts.GetValueOrDefault(t) + 1;
        var maxTier = inputs.Count > 0 ? inputs.Max(i => i.Tier) : 1;
        profile = BuildCourseProfile(counts, maxTier);

        // dominant loadout channel (for the glow tint / stroke character) Ã¢â‚¬â€ strongest _profile.Ch
        var domCh = 0;
        for (var c = 1; c < profile.Ch.Length; c++) if (profile.Ch[c] > profile.Ch[domCh]) domCh = c;
        if (Math.Abs(profile.Ch[domCh] - 1.0) < 1e-6)
        {
            var brew = MinigameTagEffects.Brew(allTags, Math.Max(1, maxTier), 1);
            domCh = MinigameTagEffects.Dominant(brew);
        }
        dominantChannel = domCh;

        // ---- node kinds + families per ingredient (Ã‚Â§2.3) ----
        var pending = new List<(NodeKind Kind, int Family, int Tier, string Label)>();
        foreach (var ing in inputs)
        {
            var kind = ResolveNodeKind(ing.Tags);
            var famBrew = MinigameTagEffects.Brew(ing.Tags, ing.Tier, 1);
            var family = MinigameTagEffects.Dominant(famBrew);
            var nCount = Math.Clamp(ing.Qty, 1, 3);
            for (var q = 0; q < nCount; q++)
                pending.Add((kind, family, ing.Tier, ing.Name));
        }

        // ---- Ã‚Â§7 vertex count Ã¢â‚¬â€ a readable sigil (10..24 nodes; a full but not overwhelming rune) ----
        var distinctOut = new HashSet<string>(outputTags).Count;
        var baseN = 6 + distinctOut * 2;
        var sumFromIngredient = pending.Count;   // each ingredient adds presence
        totalMainline = Math.Clamp(baseN + _nodeCountBias + sumFromIngredient, 10, 24);
        var n = totalMainline;

        // ---- Ã‚Â§6.2 lay out the sigil as an ANGULAR GLYPH, then FIT it into the DESIGN box (no world/camera) ----
        var pts = BuildSigilPolyline(recipe, course.Rng, dominantChannel, n);
        n = pts.Count;
        totalMainline = n;

        // ---- pick WHICH nodes are SPECIAL (a minority, tag/seed-driven). Never node 0 or node n-1, never two
        // specials adjacent (so SPACE presses never overlap), spaced by a deterministic seed roll. ----
        var special = new HashSet<int>();
        var wantSpecials = (int)Math.Round(Math.Clamp(_specialFraction, 0.0, 0.5) * (n - 2));
        wantSpecials = Math.Clamp(wantSpecials, n >= 8 ? 2 : 1, Math.Max(1, (n - 2) / 2));
        var lastSpecial = -2;
        for (var i = 1; i < n - 1 && special.Count < wantSpecials; i++)
        {
            if (i - lastSpecial < 2) continue;                  // keep specials non-adjacent
            var remainingSlots = 0;
            for (var j = i; j < n - 1; j++) if (j - (special.Count > 0 ? lastSpecial : -2) >= 2) remainingSlots++;
            var need = wantSpecials - special.Count;
            if (need >= remainingSlots || course.Rng.Randf() < (float)Math.Clamp(_specialFraction * 1.6, 0.2, 0.7))
            {
                special.Add(i); lastSpecial = i;
            }
        }

        // ---- assign each vertex its kind/family/tier + special flag ----
        for (var i = 0; i < n; i++)
        {
            var slot = i < pending.Count ? pending[i]
                     : (NodeKind.Plain, pending.Count > 0 ? pending[i % pending.Count].Item2 : MinigameTagEffects.TERRA, 1, "path");
            var kind = slot.Item1; var family = slot.Item2; var mtier = slot.Item3; var label = slot.Item4;

            var node = MakeNode(kind, pts[i], i, family, mtier, label, profile, craftId, special.Contains(i));
            course.Nodes.Add(node);
        }

        // stroke edges over the whole path (faint aesthetic lines only)
        for (var i = 0; i < n - 1; i++)
            course.Edges.Add(MakeEdge(course.Nodes, i, i + 1));

        return course;
    }

    // Ã‚Â§6.2 Build the sigil VERTEX polyline in DESIGN space (deterministic angular glyph, themed by channel), FIT to the
    // DESIGN box with inset padding so every node lands at a distinct on-screen position (varied, spread across the box).
    private List<Vector2> BuildSigilPolyline(RecipeContext? recipe, RandomNumberGenerator rng, int dom, int n)
    {
        var pattern = ExtractPatternPoints(recipe);
        if (pattern is { Count: >= 2 })
            return NormalizeToDesign(pattern);

        // ROUND-6 REWORK (player feedback): a deliberately-drawn SYMMETRIC rune instead of a random scrawl.
        //   CLEAN ANGLES  - every stroke snaps to one of 8 compass directions (45 deg).
        //   SET DISTANCES - every stroke is 1, 2 or 3 lattice steps; all nodes land on an integer lattice, so the line
        //                   lengths come from one small fixed set (a real lattice rune, not free-hand).
        //   SYMMETRY      - build ONE half on the right of a vertical axis, MIRROR it to the left, and traverse the whole
        //                   thing as a single stroke (...left tip -> central axis -> right tip...). Mirroring a 45-deg
        //                   lattice keeps it a 45-deg lattice, so symmetry + clean angles + set distances all hold together.
        // Still tag-driven: node count came from the tag/difficulty derivation (n); the dominant channel shapes the
        // half-walk's CHARACTER (fire spiky / earth orthogonal / water+air flowing / shadow leaning) via LatticeCharacter.
        var k = Math.Clamp(n / 2, 5, 11);                     // half length -> ~2k+1 nodes in the mirrored rune
        var half = BuildLatticeHalf(rng, dom, k);             // right half in integer lattice coords (half[0] on the axis)

        var pts = new List<Vector2>(half.Count * 2);
        for (var i = half.Count - 1; i >= 1; i--)             // mirrored LEFT half (outer -> inner; skip the on-axis anchor)
            pts.Add(new Vector2(-half[i].X, half[i].Y) * LATTICE_STEP);
        for (var i = 0; i < half.Count; i++)                  // the axis anchor, then the RIGHT half (inner -> outer)
            pts.Add(new Vector2(half[i].X, half[i].Y) * LATTICE_STEP);

        // NOTE: unlike the old trace version we do NOT soften corners into extra vertices Ã¢â‚¬â€ every vertex is a hit
        // target now, so the vertex list stays 1:1 with the node list.
        return NormalizeToDesign(pts);
    }

    // Fit a raw point cloud into the DESIGN box with an inset pad, preserving aspect so the glyph isn't distorted but
    // still spreads across the play area. This is the "scale to fit" that keeps the cursor travelling the whole pattern.
    private static List<Vector2> NormalizeToDesign(List<Vector2> raw)
    {
        var padX = 150f; var padY = 110f;   // keep nodes off the extreme edges (room for the approach ring + HUD)
        var boxW = DESIGN.X - 2 * padX; var boxH = DESIGN.Y - 2 * padY;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var p in raw) { minX = Mathf.Min(minX, p.X); minY = Mathf.Min(minY, p.Y); maxX = Mathf.Max(maxX, p.X); maxY = Mathf.Max(maxY, p.Y); }
        var spanX = Mathf.Max(1f, maxX - minX); var spanY = Mathf.Max(1f, maxY - minY);
        var sc = Mathf.Min(boxW / spanX, boxH / spanY);
        // centre the fitted glyph within the box
        var offX = padX + (boxW - spanX * sc) * 0.5f;
        var offY = padY + (boxH - spanY * sc) * 0.5f;
        var outp = new List<Vector2>(raw.Count);
        foreach (var p in raw)
            outp.Add(new Vector2((p.X - minX) * sc + offX, (p.Y - minY) * sc + offY));
        return outp;
    }

    private static List<Vector2>? ExtractPatternPoints(RecipeContext? recipe)
    {
        _ = recipe;
        return null;
    }

    // ============================================================ ROUND-6 LATTICE-RUNE GEOMETRY + MOVING GUIDE
    // Geometry dials: every stroke snaps to one of 8 compass directions (45 deg) and runs 1, 2 or 3 lattice steps, so the
    // rune has clean angles + a small fixed set of line distances. LATTICE_STEP is arbitrary (the rune is fit-to-screen
    // afterwards by NormalizeToDesign) - only the RATIOS matter.
    private const int LATTICE_DIRS = 8;             // 8 compass directions == a 45-degree angle snap
    private const float LATTICE_STEP = 100f;        // base grid step in design px (pre fit-to-screen)

    // 8 compass directions on the integer lattice (screen space, +y downward), ordered so a +/-1 index step == a 45-deg
    // turn. Mirroring across the vertical axis maps each onto another (see _reflectX), which keeps the mirror clean.
    private static readonly Vector2I[] _dir8 =
    {
        new Vector2I(1, 0),   // 0 E
        new Vector2I(1, 1),   // 1 SE
        new Vector2I(0, 1),   // 2 S
        new Vector2I(-1, 1),  // 3 SW
        new Vector2I(-1, 0),  // 4 W
        new Vector2I(-1, -1), // 5 NW
        new Vector2I(0, -1),  // 6 N
        new Vector2I(1, -1),  // 7 NE
    };
    // reflect a direction index across the VERTICAL axis (negate x); always another valid 45-deg direction.
    private static readonly int[] _reflectX = { 4, 3, 2, 1, 0, 7, 6, 5 };

    // Build the RIGHT half of the rune as a clean lattice walk: h0 sits on the vertical axis (x=0), then each stroke heads
    // along a 45-deg-snapped direction for 1/2/3 steps. x is kept >= 1 after the first stroke (a leftward stroke is
    // reflected back to the right), so the half never crosses the axis and its mirror never overlaps it.
    private List<Vector2I> BuildLatticeHalf(RandomNumberGenerator rng, int dom, int k)
    {
        var pts = new List<Vector2I> { new Vector2I(0, 0) };   // h0 on the axis
        var cur = new Vector2I(0, 0);
        var (turns, lens, starts) = LatticeCharacter(dom);

        var heading = starts[rng.RandiRange(0, starts.Length - 1)];   // first stroke moves off the axis to the right
        for (var i = 0; i < k; i++)
        {
            if (i > 0)
                heading = ((heading + turns[rng.RandiRange(0, turns.Length - 1)]) % LATTICE_DIRS + LATTICE_DIRS) % LATTICE_DIRS;
            var len = lens[rng.RandiRange(0, lens.Length - 1)];
            var d = _dir8[heading];
            var next = new Vector2I(cur.X + d.X * len, cur.Y + d.Y * len);
            if (next.X < 1)                                     // would touch/cross the axis -> reflect rightward
            {
                heading = _reflectX[heading];
                d = _dir8[heading];
                next = new Vector2I(cur.X + d.X * len, cur.Y + d.Y * len);
            }
            cur = next;
            pts.Add(cur);
        }
        return pts;
    }

    // dominant channel -> the half-walk's CHARACTER: which 45-deg TURNS it favours (never +/-4 == 180 deg), the stroke
    // LENGTHS it prefers, and the first (rightward, dx>0) heading. Every option stays 45-deg-snapped + length-quantised,
    // so the result is always a clean symmetric lattice rune - only its flavour changes with the tags.
    private static (int[] turns, int[] lens, int[] starts) LatticeCharacter(int dom) => dom switch
    {
        MinigameTagEffects.HEAT  => (new[] { -3, -2, -1, 1, 2, 3 }, new[] { 1, 1, 2 },    new[] { 7, 0, 1 }),  // fire: spiky, short
        MinigameTagEffects.AQUA  => (new[] { -1, 0, 1 },            new[] { 2, 3, 3 },    new[] { 7, 1 }),     // water/ice: flowing, long
        MinigameTagEffects.TERRA => (new[] { -2, 0, 2 },            new[] { 2, 2, 3 },    new[] { 0 }),        // earth/metal: orthogonal, blocky
        MinigameTagEffects.GROVE => (new[] { -2, -1, 1, 2 },        new[] { 1, 2, 2, 3 }, new[] { 7, 0, 1 }),  // life: organic
        MinigameTagEffects.UMBRA => (new[] { -1, 1, 2, 3 },         new[] { 1, 2, 3 },    new[] { 7, 1 }),     // shadow: leaning
        MinigameTagEffects.AIR   => (new[] { -1, 0, 1, 2 },         new[] { 2, 3 },       new[] { 7, 0, 1 }),  // air: sweeping
        _                        => (new[] { -2, -1, 1, 2 },       new[] { 1, 2, 2, 3 }, new[] { 7, 0, 1 }),
    };

    // ---- the MOVING PATH GUIDE (round-6) ----
    private const int GUIDE_LOOKAHEAD = 2;   // how many segments PAST the current one to brighten as the upcoming route

    // A glowing comet travels ALONG the sigil in stroke order, reaching each node exactly as its approach ring converges,
    // so the player always sees the ROUTE + which node is next. The rings still own the precise WHEN; this owns the WHERE.
    // Drawn behind the nodes/rings and kept spare (one moving light + a short brightened route) so it clarifies, not clutters.
    private void DrawPathGuide(Color domCol)
    {
        if (_nodes.Count < 2 || _edges.Count == 0) return;

        var seg = PlayheadSegment(out var frac);
        var aDesign = _nodes[seg].Pos;
        var bDesign = _nodes[seg + 1].Pos;
        var head = D2S(aDesign.Lerp(bDesign, frac));
        var gold = SpeedColor();                        // round-7: the moving trace runs cool -> theme -> hot with speed
        var tint = new Color(domCol.R, domCol.G, domCol.B);

        // upcoming route: brighten the next few segments (fading with distance) so the way ahead reads over the dim ink.
        var look = seg + 1;
        for (var j = 0; j < GUIDE_LOOKAHEAD && look < _edges.Count; j++, look++)
        {
            var e = _edges[look];
            var fade = 1f - j / (float)GUIDE_LOOKAHEAD;
            _surf.DrawLine(D2S(_nodes[e.A].Pos), D2S(_nodes[e.B].Pos),
                new Color(tint.R, tint.G, tint.B, 0.22f + 0.30f * fade), 2.6f * _S);
        }

        // current segment: a solid bright line AHEAD of the comet (head -> next node) == "go here next".
        _surf.DrawLine(head, D2S(bDesign), new Color(gold.R, gold.G, gold.B, 0.9f), 3.2f * _S);
        // a short trail BEHIND the comet (from the node it just left up to the head) == "came from here".
        CraftFx.Wake(_surf, D2S(aDesign), head, new Color(gold.R, gold.G, gold.B, 0.5f), 5f * _S, 6);

        // the comet head: a bright moving light, small enough it never hides the node it is pointing you toward. Its
        // glow + core both take the SPEED colour so the trace visibly runs hotter as the momentum builds.
        var speedFrac = SpeedFraction();
        CraftFx.Glow(_surf, head, (13f + 5f * speedFrac) * _S, new Color(gold.R, gold.G, gold.B, 0.6f), 4);
        _surf.DrawCircle(head, 5.5f * _S, new Color(gold.R, gold.G, gold.B, 0.95f));
        _surf.DrawCircle(head, 2.6f * _S, Colors.White);
    }

    // 0 at min speed -> 1 at max speed (the momentum read used for the trace colour + comet size).
    private float SpeedFraction()
        => (float)Math.Clamp((_speed - _minSpeed) / Math.Max(1e-3, _maxSpeed - _minSpeed), 0.0, 1.0);

    // COOL (slow) -> theme gold (mid) -> HOT orange -> near-white (very fast). Visual flair only; reads current speed.
    private Color SpeedColor()
    {
        var t = SpeedFraction();
        var cool = new Color(0.35f, 0.62f, 1.00f);      // calm blue - slow / recovering
        var mid = new Color(Ink.R, Ink.G, Ink.B);       // theme gold - cruising
        var hot = new Color(1.00f, 0.55f, 0.15f);       // hot orange - fast
        var white = new Color(1.00f, 0.95f, 0.85f);     // near white - flat out
        if (t < 0.5f) return cool.Lerp(mid, t / 0.5f);
        if (t < 0.85f) return mid.Lerp(hot, (t - 0.5f) / 0.35f);
        return hot.Lerp(white, (t - 0.85f) / 0.15f);
    }

    // which segment the travelling point is on (0..n-2) + fraction 0..1 along it, from the point's ARC DISTANCE vs the
    // node distances. The comet therefore keeps perfect step with the approach rings (both are driven by _playDist).
    private int PlayheadSegment(out float frac)
    {
        var last = _nodes.Count - 1;
        if (last < 1 || _nodeDist.Length <= last) { frac = 0f; return 0; }
        if (_playDist <= _nodeDist[0]) { frac = 0f; return 0; }              // run-up / waiting at the start
        if (_playDist >= _nodeDist[last]) { frac = 1f; return last - 1; }    // rest at the end
        for (var i = 0; i < last; i++)
        {
            var d0 = _nodeDist[i];
            var d1 = _nodeDist[i + 1];
            if (_playDist >= d0 && _playDist < d1)
            {
                frac = (float)Math.Clamp((_playDist - d0) / Math.Max(1e-3, d1 - d0), 0, 1);
                return i;
            }
        }
        frac = 1f;
        return last - 1;
    }

    private NodeSpec MakeNode(NodeKind kind, Vector2 pos, int index,
        int family, int tier, string label, MinigameModifierCommon.ModProfile prof, string craftId, bool isSpecial)
    {
        var windowMulTags = Math.Clamp(1 - prof.Vol / 120.0, 0.6, 1.4);
        var hitWindow = BaseWin(kind) * _windowScale * windowMulTags;

        var reward = 1.0 * Math.Clamp(prof.Pot, 0.6, 1.6) * (1 + (tier - 1) * 0.10);
        reward = Math.Clamp(reward, 0.6, 1.6);

        if (kind == NodeKind.Glide && family == MinigameTagEffects.AQUA)
            hitWindow *= 1.25;

        return new NodeSpec
        {
            Kind = kind,
            Pos = pos,
            IndexOnRing = index,
            Family = Math.Clamp(family, 0, 5),
            Tier = Math.Clamp(tier, 1, 4),
            HitWindow = Math.Clamp(hitWindow, 0.16, 1.10),
            Reward = reward,
            SeedSalt = (uint)Hash64(craftId + label + index),
            Label = label,
            IsSpecial = isSpecial,
        };
    }

    private static Edge MakeEdge(List<NodeSpec> nodes, int a, int b)
        => new() { A = a, B = b, Length = Math.Max(1f, nodes[a].Pos.DistanceTo(nodes[b].Pos)) };

    // ==================================================================== Ã‚Â§6.1 surface helpers
    private void RecomputeSurface()
    {
        var size = _surf != null && _surf.Size.X > 1f && _surf.Size.Y > 1f
            ? _surf.Size
            : GetViewport().GetVisibleRect().Size;
        var w = size.X < 1f ? DESIGN.X : size.X;
        var h = size.Y < 1f ? DESIGN.Y : size.Y;
        _S = Mathf.Max(0.1f, Mathf.Min(w / DESIGN.X, h / DESIGN.Y));
        // centre the DESIGN box within the surface (letterbox) Ã¢â‚¬â€ a FIXED transform (no camera, never changes at runtime)
        _origin = new Vector2(w, h) * 0.5f - DESIGN * 0.5f * _S;
    }

    // design-space Ã¢â€ â€™ screen (fixed fit transform; the "camera" never moves)
    private Vector2 D2S(Vector2 design) => _origin + design * _S;
    // screen Ã¢â€ â€™ design-space (inverse of D2S) Ã¢â‚¬â€ used to test whether a mouse CLICK landed on a node.
    private Vector2 S2D(Vector2 screen) => (screen - _origin) / Math.Max(0.01f, _S);

    // ==================================================================== ON TICK (Ã‚Â§4)
    protected override void OnTick(double delta)
    {
        if (delta > 0.05) delta = 0.05;   // spiral-of-death guard
        var dt = delta;
        _anim += dt;
        _hitFlash = Math.Max(0, _hitFlash - dt);
        _fireFlash = Math.Max(0, _fireFlash - dt * 1.4);
        _effectFlash = Math.Max(0, _effectFlash - dt * 1.6);
        TickFloats(dt);

        switch (_phase)
        {
            case Phase.Intro:
                _introClock += dt;
                _flipRaw = (float)Math.Clamp(_introClock / FLIP_DUR, 0, 1);
                _flip = 1f - Mathf.Pow(1f - _flipRaw, 3f);
                if (_introClock >= FLIP_DUR + INTRO_HOLD) EnterPlay();
                break;

            case Phase.Play:
                _runClock += dt;
                TickPlay(dt);
                if (_runClock > HARD_CAP_S) EnterSettle();
                break;

            case Phase.Settle:
                _settleClock += dt;
                if (_settleClock >= SETTLE_DUR)
                {
                    _phase = Phase.Done;
                    var perf = ComputePerf();
                    _dev.Log($"SEAL perf {perf * 100:0}% (acc {Accuracy() * 100:0}% combo {_maxCombo} rich {EffectRichness():0.00})");
                    Finish(perf);
                    return;
                }
                break;
        }

        SetHeaderSub($"accuracy {Accuracy() * 100:0}%   -   combo x{_combo}   -   effects {_effectTotal}");
        UpdateLiveQuality();
        _surf.QueueRedraw();
    }

    private Vector2 SigilCentroid()
    {
        var c = Vector2.Zero;
        foreach (var nn in _nodes) c += nn.Pos;
        return _nodes.Count > 0 ? c / _nodes.Count : Vector2.Zero;
    }

    private void EnterPlay()
    {
        if (_phase != Phase.Play)
        {
            _phase = Phase.Play;
            _flip = 1f;
            _runClock = 0;
            _speed = _baseSpeed;                              // start at the tag/difficulty base speed
            _playDist = -(_leadTime + 0.25) * _baseSpeed;     // begin the run-up so node 0 gets a full approach ring
            _dev.Log("PLAY start");
        }
    }

    private void EnterSettle()
    {
        if (_phase == Phase.Play) { _phase = Phase.Settle; _settleClock = 0; _dev.Log("SETTLE"); }
    }

    // ---- Ã‚Â§4 the play loop: nodes converge on their scheduled times; a node auto-misses if its window fully closes
    // without input. The run ends once the LAST node has resolved (never a soft-lock). ----
    private void TickPlay(double dt)
    {
        // advance the travelling point along the sigil at the CURRENT speed (design px/sec). This IS the timing clock
        // now: rings, the comet, grading and auto-miss all read _playDist. dt is already spiral-guarded upstream.
        _playDist += _speed * dt;

        // auto-miss any node the point has travelled PAST beyond its Good window (grade still None). Only advance
        // _nextNode past resolved nodes so "current target" always points at the earliest live node.
        for (var i = 0; i < _nodes.Count; i++)
        {
            if (_grades[i] != Grade.None) continue;
            var passed = _playDist - _nodeDist[i];               // >0 once the point is past this node
            if (passed > _nodes[i].HitWindow * _speed)           // beyond the Good window (in current-speed terms)
                ResolveMiss(i, auto: true);
        }
        AdvanceNextNode();

        // end the run once every node has resolved (or the point has run past the last one's window)
        if (_nodesResolved >= _nodes.Count)
            EnterSettle();
    }

    private void AdvanceNextNode()
    {
        while (_nextNode < _nodes.Count && _grades[_nextNode] != Grade.None) _nextNode++;
    }

    // ==================================================================== Ã‚Â§4 INPUT RESOLUTION (judgment + effects)
    // grade an input by TIMING: how far the travelling point is from the node (arc distance / current speed = seconds)
    // vs the node's hit window. Perfect inner band, Good full band. Faster speed = the same time window sweeps a
    // proportionally smaller distance, so the momentum layer raises difficulty without changing the seconds-tolerance.
    private Grade GradeTiming(int node)
    {
        var err = Math.Abs(_nodeDist[node] - _playDist) / Math.Max(1e-3, _speed);
        var tol = Math.Max(0.05, _nodes[node].HitWindow);
        if (err <= tol * PERFECT_FRAC) return Grade.Perfect;
        if (err <= tol) return Grade.Good;
        return Grade.Miss;
    }

    // find the node a CLICK is aiming at: the nearest un-resolved node whose SCREEN circle (radius NODE_R + slop)
    // contains the click point AND whose approach ring is currently on screen (so far-off future nodes ignore clicks).
    private int PickClickTarget(Vector2 clickDesign)
    {
        var best = -1; var bestD = double.MaxValue;
        var hitR = (NODE_R + CLICK_SLOP);
        for (var i = 0; i < _nodes.Count; i++)
        {
            if (_grades[i] != Grade.None) continue;
            if (!RingVisible(i)) continue;                       // only nodes whose ring is on screen are clickable
            var d = clickDesign.DistanceTo(_nodes[i].Pos);
            if (d <= hitR && d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    // an approach ring is "on screen" from leadTime-before the point reaches the node until it has passed it beyond the
    // Good window - expressed as seconds-to-arrival (arc distance to the node / current speed; negative once past).
    private bool RingVisible(int node)
    {
        var toArrive = (_nodeDist[node] - _playDist) / Math.Max(1e-3, _speed);
        return toArrive <= _leadTime && -toArrive <= _nodes[node].HitWindow;
    }

    // resolve a LEFT-CLICK on a specific node: grade its timing Ã¢â€ â€™ Perfect/Good/Miss. (Clicking a special counts for
    // combo but does NOT fire the effect Ã¢â‚¬â€ SPACE fires it.)
    private void ResolveClick(int node)
    {
        if (node < 0 || node >= _nodes.Count) return;
        if (_grades[node] != Grade.None) return;

        var g = GradeTiming(node);
        if (g == Grade.Miss) { ResolveMiss(node, auto: false, spatial: false); return; }

        RecordHit(node, g);
        var col = _nodes[node].IsSpecial ? NodeColor(_nodes[node].Family) : new Color(Ink.R, Ink.G, Ink.B);
        HitFeedback(node, g, col);
        _dev.Log($"CLICK {g} n{node}{(_nodes[node].IsSpecial ? " [special]" : "")} combo{_combo}");
    }

    // resolve a SPACE on a special node: grade timing; a clean SPACE FIRES the effect. (SPACE on a normal node is a
    // harmless stray Ã¢â‚¬â€ see TrySpace.)
    private void ResolveSpace(int node)
    {
        if (node < 0 || node >= _nodes.Count) return;
        if (_grades[node] != Grade.None) return;
        if (!_nodes[node].IsSpecial) return;   // guard: only specials respond to SPACE

        var g = GradeTiming(node);
        if (g == Grade.Miss) { ResolveMiss(node, auto: false, spatial: false); return; }

        RecordHit(node, g);
        FireEffect(node, g);
        _dev.Log($"SPACE {g} n{node} [special] combo{_combo}");
    }

    // record a graded HIT (Perfect/Good): update judgment tallies + combo, mark resolved.
    private void RecordHit(int node, Grade g)
    {
        _grades[node] = g;
        _nodesResolved++;
        if (g == Grade.Perfect) _perfectCount++; else _goodCount++;
        _combo++;
        _maxCombo = Math.Max(_maxCombo, _combo);
        // MOMENTUM: a good/perfect tap accelerates the travelling point sharply (Perfect > Good), clamped to the ceiling.
        _speed = Math.Clamp(_speed * (g == Grade.Perfect ? ACCEL_PERFECT : ACCEL_GOOD), _minSpeed, _maxSpeed);
        AdvanceNextNode();
    }

    // record a MISS (bad-timing input OR auto window-close). Breaks the combo.
    private void ResolveMiss(int node, bool auto, bool spatial = false)
    {
        if (node < 0 || node >= _nodes.Count || _grades[node] != Grade.None) return;
        _grades[node] = Grade.Miss;
        _nodesResolved++;
        _missCount++;
        _combo = 0;
        // MOMENTUM: a miss decelerates the point dramatically (recovery room), clamped to the floor so it never stalls.
        _speed = Math.Clamp(_speed * DECEL_MISS, _minSpeed, _maxSpeed);
        AdvanceNextNode();

        if (!auto)
        {
            HitFeedback(node, Grade.Miss, Muddy);
            Shake(3.0f);
        }
        _dev.Log($"MISS n{node}{(auto ? " (auto)" : spatial ? " (off-node)" : " (mistimed)")} combo reset");
    }

    // shared HIT visuals: a burst + a ring pulse + a floating judgment label at the node.
    private void HitFeedback(int node, Grade g, Color col)
    {
        var screen = D2S(_nodes[node].Pos);
        _hitFlash = 0.5; _hitFlashPos = _nodes[node].Pos; _hitFlashCol = col;

        var (label, lcol, count, spd) = g switch
        {
            Grade.Perfect => ("Perfect!", new Color(Ink.R, Ink.G, Ink.B), 22, 260f),
            Grade.Good => ("Good", CraftColor.Brighten(col, 0.15f), 14, 200f),
            _ => ("Miss", Muddy, 8, 140f),
        };
        if (g != Grade.Miss)
        {
            Burst(_surf, screen, col, count, spd);
            FlashQuality();
            Shake(g == Grade.Perfect ? 3.0f + Math.Min(4f, _combo * 0.25f) : 2.0f);
        }
        _floats.Add(new FloatLabel { Pos = _nodes[node].Pos + new Vector2(0, -20f), Text = label, Col = lcol, Age = 0, Life = 0.85 });
    }

    // FIRE a special node's themed effect: a big family-coloured burst + expanding ring + a floating effect-name label
    // + the on-screen stacked-effects list increments with a flash. Impossible to miss visually.
    private void FireEffect(int node, Grade g)
    {
        var ch = Math.Clamp(_nodes[node].Family, 0, MinigameTagEffects.N - 1);
        StackEffect(ch);
        _fired[node] = true;

        var world = _nodes[node].Pos;
        var col = NodeColor(ch);
        var bright = CraftColor.Brighten(col, 0.3f);
        var screen = D2S(world);

        // 1) a BIG themed particle burst, family-coloured, in three layers (wide spray + bright mid + white-hot core)
        // so a SPACE fire is unmistakably stronger than a normal click's little pop.
        var count = g == Grade.Perfect ? 56 : 40;
        var spd = g == Grade.Perfect ? 470f : 360f;
        Burst(_surf, screen, col, count, spd);
        Burst(_surf, screen, bright, count / 2, spd * 0.62f);
        Burst(_surf, screen, new Color(1f, 0.97f, 0.9f), count / 3, spd * 0.4f);

        // 2) the dedicated SPECIAL SHOCK: a large expanding shock ring + a family-colour bloom pulse (drawn in
        // DrawSurface from _fireFlash - distinct from and much bigger than the normal-hit _hitFlash ring). Also flash
        // the regular hit ring for a layered pop.
        _fireFlash = 0.8; _fireFlashPos = world; _fireFlashCol = col;
        _hitFlash = 0.6; _hitFlashPos = world; _hitFlashCol = bright;

        // 3) a BOLD FLOATING LABEL of the effect name ("Ember!", "Frost!", ...) - bigger + longer than a hit label.
        _floats.Add(new FloatLabel { Pos = world + new Vector2(0, -34f), Text = $"{EffectName[ch]}!", Col = bright, Age = 0, Life = 1.3, Size = 32f });

        // 4) the stacked list gets a punchy entry (handled by _effectFlash + _lastEffectCh in DrawEffectStack)
        FlashQuality();
        Shake(g == Grade.Perfect ? 6.5f : 5.0f);

        // PROVABLE in the F1 log: the effect trigger path is reached.
        _dev.Log($"EFFECT {EffectName[ch]} x{_effectStacks[ch]}  (SPACE {g} n{node})");
    }

    private void StackEffect(int channel)
    {
        channel = Math.Clamp(channel, 0, MinigameTagEffects.N - 1);
        _effectStacks[channel]++;
        _effectTotal++;
        _effectFlash = 1.0;   // a punchier stack entry (round-7)
        _lastEffectCh = channel;
    }

    private void TickFloats(double dt)
    {
        for (var i = _floats.Count - 1; i >= 0; i--)
        {
            _floats[i].Age += dt;
            if (_floats[i].Age >= _floats[i].Life) _floats.RemoveAt(i);
        }
    }

    // ==================================================================== Ã‚Â§4.6 SCORING (osu!-style accuracy + combo + richness)
    // accuracy Ã¢Ë†Ë† [0,1]: mean judgment over resolved nodes (Perfect=1, Good=GOOD_VALUE, Miss=0).
    internal static double Accuracy(int perfect, int good, int miss)
    {
        var resolved = perfect + good + miss;
        if (resolved <= 0) return 0;
        return Math.Clamp((perfect * 1.0 + good * GOOD_VALUE) / resolved, 0, 1);
    }

    private double Accuracy() => Accuracy(_perfectCount, _goodCount, _missCount);

    // combo bonus Ã¢Ë†Ë† [0,1]: rewards the longest unbroken streak relative to the run length (sqrt so partial streaks read).
    internal static double ComboScore(int maxCombo, int totalNodes)
    {
        if (totalNodes <= 1) return maxCombo > 0 ? 1 : 0;
        return Math.Clamp(Math.Sqrt((double)maxCombo / totalNodes), 0, 1);
    }

    private double ComboScore() => ComboScore(_maxCombo, Math.Max(1, _nodes.Count));

    // effectRichness Ã¢Ë†Ë† [0,1]: fraction of the run's SPECIALS actually fired, plus a small variety bonus.
    internal static double EffectRichness(int effectTotal, int distinctKinds, int specialsTotal)
    {
        if (specialsTotal <= 0) return 0;
        var volume = Math.Clamp((double)effectTotal / specialsTotal, 0, 1);
        var variety = Math.Clamp(distinctKinds / 4.0, 0, 1);
        return Math.Clamp(0.75 * volume + 0.25 * variety, 0, 1);
    }

    private double EffectRichness()
    {
        var distinct = 0;
        for (var i = 0; i < _effectStacks.Length; i++) if (_effectStacks[i] > 0) distinct++;
        return EffectRichness(_effectTotal, distinct, Math.Max(1, _specialsTotal));
    }

    // perf = 0.78*accuracy + 0.12*combo + 0.10*richness. Bands: masher ~0.25, competent ~0.60, expert ~0.95.
    internal static double ComputePerf(int perfect, int good, int miss, int maxCombo, int totalNodes,
        int effectTotal, int distinctKinds, int specialsTotal)
    {
        var acc = Accuracy(perfect, good, miss);
        var combo = ComboScore(maxCombo, totalNodes);
        var rich = EffectRichness(effectTotal, distinctKinds, specialsTotal);
        return Math.Clamp(W_ACC * acc + W_COMBO * combo + W_RICHNESS * rich, 0.0, 1.0);
    }

    private double ComputePerf()
    {
        var distinct = 0;
        for (var i = 0; i < _effectStacks.Length; i++) if (_effectStacks[i] > 0) distinct++;
        return ComputePerf(_perfectCount, _goodCount, _missCount, _maxCombo, Math.Max(1, _nodes.Count),
            _effectTotal, distinct, Math.Max(1, _specialsTotal));
    }

    // a live PROJECTION of the final perf from what has resolved so far (so the meter climbs during play).
    private double ProjectedPerf()
    {
        if (_nodesResolved <= 0) return 0;
        var distinct = 0;
        for (var i = 0; i < _effectStacks.Length; i++) if (_effectStacks[i] > 0) distinct++;
        // project richness against specials SEEN so far (not the whole run) so an early good run reads rich.
        var specialsSeen = 0;
        for (var i = 0; i < _nodes.Count; i++) if (_grades[i] != Grade.None && _nodes[i].IsSpecial) specialsSeen++;
        var rich = EffectRichness(_effectTotal, distinct, Math.Max(1, specialsSeen));
        var combo = ComboScore(_maxCombo, Math.Max(1, _nodesResolved));
        return Math.Clamp(W_ACC * Accuracy() + W_COMBO * combo + W_RICHNESS * rich, 0, 1);
    }

    private void UpdateLiveQuality() => SetQuality(ProjectedPerf());

    // ==================================================================== Ã‚Â§5 INPUT
    public override void _Input(InputEvent @event)
    {
        if (!Running) return;
        if (@event is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (_dev.HandleKey(k.PhysicalKeycode)) { _surf.QueueRedraw(); GetViewport().SetInputAsHandled(); }
    }

    // MOUSE input arrives here via _surf.GuiInput (a Stop-filter Control) Ã¢â‚¬â€ the click can't be swallowed upstream.
    // Left-click on/near a node = the timed click; in Ready/Intro it advances the intro.
    private void OnSurfaceInput(InputEvent @event)
    {
        if (!Running) return;
        if (_dev.NotesEditHasFocus) return;
        if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mb) return;

        switch (_phase)
        {
            case Phase.Ready: StartFlip(); break;
            case Phase.Intro: EnterPlay(); break;
            case Phase.Play: HandleClickAt(mb.Position); break;
        }
        _surf.AcceptEvent();
    }

    protected override void OnInput(InputEvent @event)
    {
        if (_dev.NotesEditHasFocus) return;

        if (@event is not InputEventKey k) return;
        var down = k.Pressed;
        if (!down || k.Echo) return;

        switch (k.PhysicalKeycode)
        {
            // SPACE fires the current SPECIAL node's effect. J / Enter are keyboard fallbacks for the same.
            case Key.Space:
            case Key.J:
            case Key.Enter:
            case Key.KpEnter:
                switch (_phase)
                {
                    case Phase.Ready: StartFlip(); GetViewport().SetInputAsHandled(); break;
                    case Phase.Intro: EnterPlay(); GetViewport().SetInputAsHandled(); break;
                    case Phase.Play: TrySpace(); GetViewport().SetInputAsHandled(); break;
                }
                break;

            // K = keyboard FALLBACK for the click (in case the mouse ever doesn't reach us). Mouse is primary.
            case Key.K:
                if (_phase == Phase.Play) { HandleClickFallback(); GetViewport().SetInputAsHandled(); }
                break;
        }
    }

    // a mouse CLICK at a screen point during PLAY: find the node under the cursor and grade its timing.
    private void HandleClickAt(Vector2 screenPos)
    {
        if (_phase != Phase.Play) return;
        var design = S2D(screenPos);

        var target = PickClickTarget(design);
        if (target >= 0) { ResolveClick(target); return; }

        // clicked NOT on any live node. If the current target's ring is on screen (i.e. the player is in a hit window
        // but clicked off the node), count it as an off-node miss on that node. Otherwise it's a harmless empty click.
        var cur = _nextNode;
        if (cur < _nodes.Count && _grades[cur] == Grade.None && RingVisible(cur))
        {
            // only penalise an off-node click if the point is genuinely near the node (within the Good window in time)
            var err = Math.Abs(_nodeDist[cur] - _playDist) / Math.Max(1e-3, _speed);
            if (err <= _nodes[cur].HitWindow) { ResolveMiss(cur, auto: false, spatial: true); return; }
        }
        _dev.Log($"CLICK (empty) at design {design.X:0},{design.Y:0}");
    }

    // K fallback: aim the click at the current live node (no screen position Ã¢â‚¬â€ treat as an on-node click).
    private void HandleClickFallback()
    {
        var target = _nextNode;
        while (target < _nodes.Count && _grades[target] != Grade.None) target++;
        if (target < _nodes.Count && RingVisible(target)) ResolveClick(target);
        else _dev.Log("CLICK fallback (no live node in window)");
    }

    // SPACE during PLAY: fire the current SPECIAL node's effect (the earliest un-resolved SPECIAL whose ring is on
    // screen). Only specials respond; a SPACE on a normal-only stretch is a harmless stray.
    private void TrySpace()
    {
        if (_phase != Phase.Play) return;
        // find the earliest live SPECIAL whose ring is on screen
        for (var i = _nextNode; i < _nodes.Count; i++)
        {
            if (_grades[i] != Grade.None) continue;
            if (!_nodes[i].IsSpecial) continue;
            if (!RingVisible(i)) break;   // the next special isn't on screen yet Ã¢â‚¬â€ SPACE is a harmless stray
            ResolveSpace(i);
            return;
        }
        _dev.Log("SPACE (no special in window)");
    }

    // ==================================================================== Ã‚Â§6 DRAW
    private void DrawSurface()
    {
        RecomputeSurface();
        var font = _surf.GetThemeDefaultFont();

        var dom = _dominantChannel;
        var domCol = FamilyColor(dom);

        if (_flip > 0.01f)
        {
            var flipAlpha = Mathf.Lerp(0.35f, 1f, _flip);

            DrawSigilInk(flipAlpha);
            if (_phase == Phase.Play)
                DrawPathGuide(domCol);   // round-6: moving route guide (behind nodes/rings so it never hides a target)
            DrawNodes(flipAlpha);

            if (_phase == Phase.Play)
                DrawApproachRings(domCol);
        }

        // the graded-hit flash ring (family/gold colour set by the last input)
        if (_hitFlash > 0)
        {
            var ph = (float)(1 - _hitFlash / 0.6);
            CraftFx.RingPulse(_surf, D2S(_hitFlashPos), 26f * _S, ph, new Color(_hitFlashCol.R, _hitFlashCol.G, _hitFlashCol.B, 0.85f), 3.5f * _S, 1.4f);
        }

        // the SPECIAL-fire SHOCK (round-7): a much larger expanding ring + a bright white inner ring + a family-colour
        // bloom, so a SPACE fire visibly slams the screen far harder than a normal hit. Driven by _fireFlash.
        if (_fireFlash > 0)
        {
            var fp = (float)(1 - _fireFlash / 0.8);
            var sp = D2S(_fireFlashPos);
            var fc = _fireFlashCol;
            CraftFx.Glow(_surf, sp, (58f + 46f * fp) * _S, new Color(fc.R, fc.G, fc.B, 0.42f * (float)(_fireFlash / 0.8)), 6);
            CraftFx.RingPulse(_surf, sp, 46f * _S, fp, new Color(fc.R, fc.G, fc.B, 0.95f), 5f * _S, 2.4f);
            CraftFx.RingPulse(_surf, sp, 30f * _S, Mathf.Min(1f, fp * 1.35f), new Color(1f, 0.98f, 0.9f, 0.75f), 3f * _S, 3.0f);
        }

        // floating labels ("Perfect!" / "Ember!" ...) Ã¢â‚¬â€ rise + fade, in screen space via D2S
        DrawFloats(font);

        if (_phase == Phase.Settle)
            DrawSealFlourish();

        // HUD: accuracy + combo + effect stack + node pips Ã¢â‚¬â€ screen space (fixed, not camera-relative)
        DrawHud(font);

        if (_phase == Phase.Intro && _flip < 1f)
            CraftFx.RingPulse(_surf, D2S(SigilCentroid()), 90f * _S, _flip, new Color(Accent.R, Accent.G, Accent.B, 0.6f), 3f * _S, 0.8f);

        // #16 F1 log gutter
        if (_dev.ShowLog)
        {
            var size = _surf.Size;
            var rect = new Rect2(size.X - 250, 8, 242, size.Y - 16);
            _dev.DrawLog(_surf, rect, font, new List<(string, Color)>
            {
                ($"acc {Accuracy() * 100:0}%  P{_perfectCount}/G{_goodCount}/M{_missCount}", UiTheme.Text),
                ($"combo x{_combo}  max {_maxCombo}  node {_nextNode}/{_totalNodes}", new Color(0.86f, 0.8f, 0.98f)),
                ($"effects {_effectTotal}/{_specialsTotal}  rich {EffectRichness() * 100:0}%", Accent),
                ($"phase {_phase}", Accent),
            });
        }
    }

    // #1 draw the faint sigil polyline Ã¢â‚¬â€ the pattern's aesthetic. Resolved segments glow gold once both ends are hit;
    // otherwise a dim unwritten ink so the whole rune is legible from the start (nothing scrolls).
    private void DrawSigilInk(float alpha)
    {
        var dimCol = new Color(Accent.R * 0.6f, Accent.G * 0.6f, Accent.B * 0.7f, 0.24f * alpha);
        foreach (var e in _edges)
        {
            var a = D2S(_nodes[e.A].Pos); var b = D2S(_nodes[e.B].Pos);
            var bothHit = _grades[e.A] is Grade.Perfect or Grade.Good && _grades[e.B] is Grade.Perfect or Grade.Good;
            if (bothHit)
                DrawInkSegment(a, b, Ink, alpha);
            else
                _surf.DrawLine(a, b, dimCol, 2.5f * _S);
        }
    }

    private void DrawInkSegment(Vector2 a, Vector2 b, Color col, float alpha)
    {
        _surf.DrawLine(a, b, new Color(col.R, col.G, col.B, 0.15f * alpha), 7f * _S);
        _surf.DrawLine(a, b, new Color(col.R, col.G, col.B, 0.30f * alpha), 4f * _S);
        _surf.DrawLine(a, b, new Color(col.R, col.G, col.B, 0.85f * alpha), 2.5f * _S);
    }

    // draw every node through the single standardized DrawNode() so NORMAL vs SPECIAL reads consistently everywhere.
    private void DrawNodes(float alpha)
    {
        for (var i = 0; i < _nodes.Count; i++)
        {
            var node = _nodes[i];
            var g = _grades[i];
            DrawNode(D2S(node.Pos), node.IsSpecial, node.Family, alpha, g, _fired[i], i);
        }
    }

    // ---- THE SINGLE STANDARDIZED NODE RENDERER ----
    // NORMAL: a small, neutral pale-gold dot (quiet Ã¢â‚¬â€ you just click it).
    // SPECIAL: color-coded by effect family with a STANDARD visual language so the same family ALWAYS looks the same:
    //   hue = family colour, size = family size scale, glow = family glow intensity, feature = an extra readable marker.
    private void DrawNode(Vector2 pos, bool special, int family, float alpha, Grade g, bool fired, int idx)
    {
        var resolved = g != Grade.None;
        var clean = g is Grade.Perfect or Grade.Good;

        if (!special)
        {
            var nr = NodeR() * 0.85f;
            if (clean)
            {
                var gold = UiTheme.Rarity["legendary"];
                CraftFx.Glow(_surf, pos, nr * 1.5f, new Color(gold.R, gold.G, gold.B, 0.45f * alpha), 4);
                _surf.DrawCircle(pos, nr, new Color(gold.R, gold.G, gold.B, 0.92f * alpha));
            }
            else if (g == Grade.Miss)
            {
                _surf.DrawCircle(pos, nr * 0.85f, new Color(Muddy.R, Muddy.G, Muddy.B, 0.55f * alpha));
                CraftFx.Ring(_surf, pos, nr, new Color(Muddy.R, Muddy.G, Muddy.B, 0.4f * alpha), 1.6f * _S);
            }
            else
            {
                _surf.DrawCircle(pos, nr, new Color(NormalDot.R, NormalDot.G, NormalDot.B, 0.72f * alpha));
                CraftFx.Ring(_surf, pos, nr, new Color(NormalDot.R, NormalDot.G, NormalDot.B, 0.5f * alpha), 1.4f * _S);
            }
            return;
        }

        // ---- SPECIAL node: the standardized color-coded language ----
        var fam = Math.Clamp(family, 0, 5);
        var col = NodeColor(fam);
        var sizeScale = SpecialSize(fam);
        var glowScale = SpecialGlow(fam);
        var live = !resolved;
        var pulse = live ? 1f + 0.10f * Mathf.Sin((float)_anim * 4f + fam) : 1f;
        var r = NodeR() * 1.1f * sizeScale * pulse;

        if (clean)
        {
            var gold = UiTheme.Rarity["legendary"];
            var mixed = new Color(gold.R, gold.G, gold.B).Lerp(col, fired ? 0.5f : 0.35f);
            CraftFx.Glow(_surf, pos, r * 1.9f, new Color(mixed.R, mixed.G, mixed.B, 0.55f * alpha * glowScale), 5);
            _surf.DrawCircle(pos, r, new Color(mixed.R, mixed.G, mixed.B, 0.95f * alpha));
            DrawSpecialFeature(pos, fam, r, new Color(mixed.R, mixed.G, mixed.B, 0.9f * alpha));
            return;
        }
        if (g == Grade.Miss)
        {
            _surf.DrawCircle(pos, r * 0.9f, new Color(Muddy.R, Muddy.G, Muddy.B, 0.6f * alpha));
            DrawSpecialFeature(pos, fam, r, new Color(Muddy.R, Muddy.G, Muddy.B, 0.5f * alpha));
            return;
        }

        // live special: the defining halo (family glow signature) + core + feature + a "SPACE" prompt so it's obvious
        CraftFx.Glow(_surf, pos, r * (1.7f + 0.5f * glowScale), new Color(col.R, col.G, col.B, 0.5f * alpha * glowScale), 5);
        _surf.DrawCircle(pos, r, new Color(col.R, col.G, col.B, 0.9f * alpha));
        var bright = CraftColor.Brighten(col, 0.28f);
        _surf.DrawCircle(pos, r * 0.55f, new Color(bright.R, bright.G, bright.B, 0.9f * alpha));
        DrawSpecialFeature(pos, fam, r, new Color(col.R, col.G, col.B, 0.95f * alpha));

        // a small "SPACE" prompt beneath the special so the player knows to use space (only while it's live + near).
        if (_phase == Phase.Play && RingVisible(idx))
        {
            var font = _surf.GetThemeDefaultFont();
            var lp = pos + new Vector2(0, r + 16f * _S);
            _surf.DrawString(font, lp + new Vector2(-19f * _S, 1f), "SPACE", HorizontalAlignment.Left, -1, (int)(12 * _S), new Color(0, 0, 0, 0.7f * alpha));
            _surf.DrawString(font, lp + new Vector2(-20f * _S, 0), "SPACE", HorizontalAlignment.Left, -1, (int)(12 * _S), new Color(bright.R, bright.G, bright.B, 0.95f * alpha));
        }
    }

    private float NodeR() => NODE_R * _S;

    // family-fixed SIZE scale (part of the standard visual language).
    private static float SpecialSize(int fam) => fam switch
    {
        MinigameTagEffects.HEAT => 1.30f,
        MinigameTagEffects.AQUA => 1.05f,
        MinigameTagEffects.TERRA => 1.15f,
        MinigameTagEffects.GROVE => 1.10f,
        MinigameTagEffects.UMBRA => 1.00f,
        MinigameTagEffects.AIR => 0.95f,
        _ => 1.0f,
    };
    // family-fixed GLOW intensity (part of the standard visual language).
    private static float SpecialGlow(int fam) => fam switch
    {
        MinigameTagEffects.HEAT => 1.35f,
        MinigameTagEffects.AQUA => 1.05f,
        MinigameTagEffects.TERRA => 0.80f,
        MinigameTagEffects.GROVE => 1.00f,
        MinigameTagEffects.UMBRA => 1.20f,
        MinigameTagEffects.AIR => 0.90f,
        _ => 1.0f,
    };

    // the EXTRA readable feature per family Ã¢â‚¬â€ plain 2D primitives, one per family, always the same.
    private void DrawSpecialFeature(Vector2 pos, int fam, float r, Color col)
    {
        switch (fam)
        {
            case MinigameTagEffects.HEAT:   // spikes
                for (var s = 0; s < 8; s++)
                {
                    var ang = Mathf.Tau * s / 8f + (float)_anim * 0.6f;
                    var d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                    _surf.DrawLine(pos + d * r * 0.9f, pos + d * r * 1.5f, col, 2.2f * _S);
                }
                break;
            case MinigameTagEffects.AQUA:   // frost ring
                CraftFx.Ring(_surf, pos, r * 1.4f, col, 2.4f * _S);
                break;
            case MinigameTagEffects.TERRA:  // square (blocky)
            {
                var s = r * 1.05f;
                var rect = new Rect2(pos.X - s, pos.Y - s, s * 2, s * 2);
                _surf.DrawRect(rect, col, false, 2.4f * _S);
                break;
            }
            case MinigameTagEffects.GROVE:  // plus / cross (growth)
                _surf.DrawLine(pos + new Vector2(-r * 1.4f, 0), pos + new Vector2(r * 1.4f, 0), col, 2.4f * _S);
                _surf.DrawLine(pos + new Vector2(0, -r * 1.4f), pos + new Vector2(0, r * 1.4f), col, 2.4f * _S);
                break;
            case MinigameTagEffects.UMBRA:  // dark void core
                _surf.DrawCircle(pos, r * 0.35f, new Color(0.05f, 0.02f, 0.08f, col.A));
                CraftFx.Ring(_surf, pos, r * 1.35f, col, 2f * _S);
                break;
            case MinigameTagEffects.AIR:    // orbiting motes
                for (var s = 0; s < 3; s++)
                {
                    var ang = Mathf.Tau * s / 3f + (float)_anim * 2.2f;
                    var d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                    _surf.DrawCircle(pos + d * r * 1.5f, 2.4f * _S, col);
                }
                break;
        }
    }

    // #11 THE osu! APPROACH RINGS Ã¢â‚¬â€ for the current node + the next 1-2, draw a ring that SHRINKS from APPROACH_START_R
    // toward the node radius as its activation time nears; it turns bright gold when the Good window is OPEN so "tap NOW"
    // reads clearly. This is the core timing tell.
    private void DrawApproachRings(Color domCol)
    {
        var shown = 0;
        for (var i = _nextNode; i < _nodes.Count && shown < 3; i++)
        {
            if (_grades[i] != Grade.None) continue;
            if (!RingVisible(i)) { if (i == _nextNode) continue; else break; }

            var np = D2S(_nodes[i].Pos);
            var window = _nodes[i].HitWindow;
            var toArrive = (_nodeDist[i] - _playDist) / Math.Max(1e-3, _speed);   // seconds until the point reaches it
            var nodeR = NodeR() * (_nodes[i].IsSpecial ? 1.1f * SpecialSize(_nodes[i].Family) : 0.85f);

            // approach fraction: 1 at appear (leadTime before arrival), 0 at convergence. Clamp so it rests at the
            // node radius through the (small) Good window rather than collapsing to a dot.
            var approach = (float)Math.Clamp(toArrive / Math.Max(1e-3, _leadTime), 0, 1);
            var ringR = nodeR + APPROACH_START_R * _S * approach;

            var inWindow = Math.Abs(toArrive) <= window;
            var fam = _nodes[i].IsSpecial ? NodeColor(_nodes[i].Family) : new Color(domCol.R, domCol.G, domCol.B);
            var col = inWindow
                ? new Color(Ink.R, Ink.G, Ink.B, 0.95f)                                   // OPEN Ã¢â€ â€™ bright gold "tap now"
                : new Color(fam.R, fam.G, fam.B, 0.35f + 0.35f * (1f - approach));        // approaching Ã¢â€ â€™ family tint
            var width = (inWindow ? 3.5f : 2.2f) * _S;
            // fade the further-ahead rings a touch so the current target reads as primary
            if (i != _nextNode) col = new Color(col.R, col.G, col.B, col.A * 0.55f);

            CraftFx.Ring(_surf, np, ringR, col, width);
            if (inWindow && i == _nextNode)
                CraftFx.Glow(_surf, np, nodeR * 1.6f, new Color(Ink.R, Ink.G, Ink.B, 0.45f), 4);
            shown++;
        }
    }

    private void DrawFloats(Font font)
    {
        foreach (var fl in _floats)
        {
            var t = (float)Math.Clamp(fl.Age / fl.Life, 0, 1);
            var rise = -42f * t * _S;
            var a = 1f - t;
            var pos = D2S(fl.Pos) + new Vector2(-30f * _S, rise);
            var c = new Color(fl.Col.R, fl.Col.G, fl.Col.B, a);
            var fsize = (int)(fl.Size * _S);
            _surf.DrawString(font, pos + new Vector2(1.5f, 1.5f), fl.Text, HorizontalAlignment.Center, 120f * _S, fsize, new Color(0, 0, 0, a * 0.8f));
            _surf.DrawString(font, pos, fl.Text, HorizontalAlignment.Center, 120f * _S, fsize, c);
        }
    }

    private void DrawSealFlourish()
    {
        var perf = ComputePerf();
        var band = CraftFx.Band(perf);
        var gold = UiTheme.Rarity["legendary"];
        var seals = Enumerable.Range(0, _nodes.Count).Where(i => _grades[i] is Grade.Perfect or Grade.Good).ToList();
        for (var i = 0; i < seals.Count; i++)
        {
            if (_settleClock >= i * 0.04)
            {
                var p = D2S(_nodes[seals[i]].Pos);
                var phase = (float)Math.Clamp((_settleClock - i * 0.04) / 0.4, 0, 1);
                CraftFx.RingPulse(_surf, p, 18f * _S, phase, new Color(gold.R, gold.G, gold.B, 0.7f), 3f * _S, 1.0f);
            }
        }
        var cphase = (float)Math.Clamp(_settleClock / SETTLE_DUR, 0, 1);
        if (_nodes.Count > 0)
            CraftFx.RingPulse(_surf, D2S(SigilCentroid()), 90f * _S, cphase, new Color(band.Col.R, band.Col.G, band.Col.B, 0.6f), 4f * _S, 1.2f);
    }

    // ==================================================================== HUD (Ã‚Â§6, accuracy + combo + effect stack)
    private void DrawHud(Font font)
    {
        var size = _surf.Size;

        // --- top: run-progress bar (nodes resolved / total) ---
        var barW = Mathf.Min(720f, size.X * 0.55f);
        var barX = (size.X - barW) * 0.5f;
        var progR = new Rect2(barX, 26f, barW, 12f);
        CraftFx.Bar(_surf, progR, _nodes.Count > 0 ? (float)_nodesResolved / _nodes.Count : 0f,
            new Color(0.10f, 0.09f, 0.14f, 0.8f), new Color(Ink.R, Ink.G, Ink.B, 0.85f));
        _surf.DrawString(font, new Vector2(barX, 20f), "RUNE PROGRESS", HorizontalAlignment.Left, -1, 12, new Color(0.8f, 0.78f, 0.95f, 0.8f));

        // node pips row (clean = gold, miss = muddy, unresolved = faint; specials ringed) Ã¢â‚¬â€ top-left
        var gold = UiTheme.Rarity["legendary"];
        var dim = new Color(Accent.R, Accent.G, Accent.B, 0.22f);
        for (var i = 0; i < _nodes.Count; i++)
        {
            var row = i / 20; var colu = i % 20;
            var pos = new Vector2(30 + colu * 20, 52 + row * 18);
            Color c;
            if (_grades[i] is Grade.Perfect or Grade.Good) c = new Color(gold.R, gold.G, gold.B, 0.95f);
            else if (_grades[i] == Grade.Miss) c = new Color(Muddy.R, Muddy.G, Muddy.B, 0.6f);
            else c = _nodes[i].IsSpecial ? new Color(NodeColor(_nodes[i].Family).R, NodeColor(_nodes[i].Family).G, NodeColor(_nodes[i].Family).B, 0.85f) : dim;
            // the current target pip pulses
            if (i == _nextNode && _phase == Phase.Play) c = new Color(c.R, c.G, c.B, 0.5f + 0.5f * Mathf.Abs(Mathf.Sin((float)_anim * 5f)));
            _surf.DrawCircle(pos, 5f, c);
            if (_nodes[i].IsSpecial) CraftFx.Ring(_surf, pos, 7f, new Color(NodeColor(_nodes[i].Family).R, NodeColor(_nodes[i].Family).G, NodeColor(_nodes[i].Family).B, 0.6f), 1.4f);
        }

        // --- LEFT: ACCURACY gauge (a vertical filling meter graded by the band) + big COMBO readout ---
        DrawAccuracyGauge(font, size);

        // --- RIGHT: STACKED EFFECTS list (the tactile payoff) ---
        DrawEffectStack(font, size);
    }

    // the accuracy gauge Ã¢â‚¬â€ a tall vertical bar on the left that fills to the current accuracy, band-coloured; a big
    // combo number sits below (the osu! "how am I doing" read).
    private void DrawAccuracyGauge(Font font, Vector2 size)
    {
        var gx = 24f; var gTop = 110f; var gH = Mathf.Min(300f, size.Y * 0.42f); var gW = 22f;
        var track = new Rect2(gx, gTop, gW, gH);
        CraftFx.RoundRect(_surf, track, new Color(0.06f, 0.06f, 0.09f, 0.85f), new Color(1, 1, 1, 0.1f), 1, 6);

        var acc = (float)Accuracy();
        var band = CraftFx.Band(acc);
        var fillH = gH * acc;
        if (fillH > 1)
        {
            var fr = new Rect2(gx, gTop + gH - fillH, gW, fillH);
            CraftFx.RoundRect(_surf, fr, new Color(band.Col.R, band.Col.G, band.Col.B, 0.9f), null, 0, 6);
            var edge = new Vector2(gx + gW * 0.5f, gTop + gH - fillH);
            CraftFx.Glow(_surf, edge, 12f, new Color(band.Col.R, band.Col.G, band.Col.B, 0.7f));
        }

        _surf.DrawString(font, new Vector2(gx - 2, gTop - 8), "ACCURACY", HorizontalAlignment.Left, -1, 13, new Color(0.9f, 0.85f, 1f, 0.9f));
        _surf.DrawString(font, new Vector2(gx - 2, gTop + gH + 18), $"{acc * 100:0}%", HorizontalAlignment.Left, -1, 15,
            new Color(band.Col.R, band.Col.G, band.Col.B, 0.95f));

        // big COMBO number below (pops on a fresh hit)
        if (_combo > 1)
        {
            var pop = _hitFlash > 0 ? 1f + 0.5f * (float)_hitFlash : 1f;
            _surf.DrawString(font, new Vector2(gx - 2, gTop + gH + 48), $"x{_combo}", HorizontalAlignment.Left, -1, (int)(24 * pop),
                new Color(Ink.R, Ink.G, Ink.B, 0.95f));
        }
    }

    // the stacked-effects list Ã¢â‚¬â€ one line per active theme with its count, colour-coded to its channel. Building this
    // up is the payoff for firing SPACE on SPECIAL nodes.
    private void DrawEffectStack(Font font, Vector2 size)
    {
        var x = size.X - 210f; var y = 110f;
        _surf.DrawString(font, new Vector2(x, y), "ENCHANTS", HorizontalAlignment.Left, -1, 15, new Color(0.92f, 0.85f, 1f, 0.95f));
        y += 26f;
        var any = false;
        for (var ch = 0; ch < MinigameTagEffects.N; ch++)
        {
            var count = _effectStacks[ch];
            if (count <= 0) continue;
            any = true;
            var col = NodeColor(ch);
            var fresh = _lastEffectCh == ch && _effectFlash > 0;
            var pop = fresh ? 1f + 0.8f * (float)_effectFlash : 1f;
            var c = new Color(Mathf.Min(1, col.R * pop), Mathf.Min(1, col.G * pop), Mathf.Min(1, col.B * pop), 0.95f);
            var dot = new Vector2(x + 8, y - 5);
            if (fresh) CraftFx.Glow(_surf, dot, 13f * pop, new Color(col.R, col.G, col.B, 0.5f * (float)_effectFlash), 4);
            _surf.DrawCircle(dot, 7f * pop, c);
            _surf.DrawString(font, new Vector2(x + 22, y), $"{EffectName[ch]}  x{count}", HorizontalAlignment.Left, -1, (int)(15 * pop), c);
            y += 24f;
        }
        if (!any)
            _surf.DrawString(font, new Vector2(x, y), "(Space on a glowing special to fire)", HorizontalAlignment.Left, -1, 13, new Color(0.7f, 0.7f, 0.8f, 0.6f));
    }

    // ---- colour helpers (Ã‚Â§2.4) ----
    private static Color FamilyColor(int ch) => MinigameTagEffects.FamilyColor(Math.Clamp(ch, 0, 5));

    private static Color NodeColor(int family)
    {
        var fc = FamilyColor(Math.Clamp(family, 0, 5));
        var demud = CraftColor.DeMuddy(fc, fc, 0.0f, 0.55f, 0.62f);
        return CraftColor.Brighten(demud, 0.05f);
    }

    private string EffectListString()
    {
        var parts = new List<string>();
        for (var ch = 0; ch < MinigameTagEffects.N; ch++)
            if (_effectStacks[ch] > 0) parts.Add($"{EffectName[ch]}x{_effectStacks[ch]}");
        return string.Join(", ", parts);
    }
}
