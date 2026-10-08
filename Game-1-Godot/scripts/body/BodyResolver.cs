using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Data;
using Godot;
using static Game1.Godot.BodyConfig;

namespace Game1.Godot;

// Engine-free (spec 2.2): no GD.* call, and never VisualTheme - whose failure path calls GD - so the caller
// passes its own loaded VisualRows (spec 2.10). Pure: the same definition, config and rows give the same
// recipe, bit for bit (D34). No RNG and no clock: every seed is a StableSeed keyed by the enemy id, and every
// dictionary that can reach an output is walked in ordinal key order (spec 4.4).

/// <summary>Chooses a body for an enemy definition (spec 2.10) and builds the MISS recipe (spec 3.8).</summary>
public static class BodyResolver
{
    /// <summary>
    /// gate, species row, family template, plan noun, category default, then the additive layers and the
    /// finishing step (spec 2.10), every decision recorded in the recipe's Derivation and its Sentence
    /// generated from it. Never throws: an exception in any layer becomes <see cref="Miss"/> with the layer's
    /// message (D19). <paramref name="cfg"/> is nullable because "config not loaded" is gate 0's first MISS.
    /// </summary>
    public static BodyRecipe Resolve(EnemyDefinition def, BodyConfig? cfg, VisualRows rows)
    {
        ArgumentNullException.ThrowIfNull(def);
        var gate = GateReason(def, cfg);
        if (gate is not null) return Miss(gate, def);
        var run = new Run(def, cfg!, rows);
        try
        {
            return run.Execute();
        }
        catch (MissException m)
        {
            // An invalid reference is its own reason (spec 2.10 step 1: "Any invalid reference -> Miss(reason)").
            return Miss(m.Message, def);
        }
        catch (Exception e)
        {
            // D19: anything else is a bug or bad data the loader let through; the layer names where.
            return Miss($"{run.Layer}: {e.Message}", def);
        }
    }

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC 5.1, D26): the non-enemy entry. A player's or a
    /// villager's base body is a species row (humanoid-kit.json base, parsed by BodyConfig.ParseSpeciesRow) that
    /// no enemy owns, so it is resolved by INJECTING the row into the species route instead of adding it to
    /// cfg.Species: every enemy lookup, species count and config hash stays exactly as loaded, and the row still
    /// gets the species route's whole validation of bones, palette roles and sockets. The definition the route
    /// reads is <see cref="StandIn"/>: humanoid, tier 1 (visual size 1.0, hurtbox 0.4), no tags, no narrative,
    /// no abilities, so no tag, colour word or tier can lean a person's palette or add a module. Never throws:
    /// any failure is a MISS with its reason, exactly as <see cref="Resolve"/>.
    /// </summary>
    public static BodyRecipe ResolveRow(string bodyId, SpeciesRow row, BodyConfig cfg, VisualRows rows)
    {
        ArgumentNullException.ThrowIfNull(bodyId);
        ArgumentNullException.ThrowIfNull(row);
        var def = StandIn(bodyId);
        // The same gate as Resolve: a stand-in always passes it unless the config itself is missing, and saying so
        // through the gate keeps "config unavailable" the one MISS reason for that case on both entries.
        var gate = GateReason(def, cfg);
        if (gate is not null) return Miss(gate, def);
        var run = new Run(def, cfg, rows, injected: row);
        try
        {
            return run.Execute();
        }
        catch (MissException m)
        {
            return Miss(m.Message, def);
        }
        catch (Exception e)
        {
            return Miss($"{run.Layer}: {e.Message}", def);
        }
    }

    /// <summary>
    /// The definition <see cref="ResolveRow"/> resolves a people row as (spec 5.1): EnemyId = the body id, an
    /// empty name, category humanoid, tier 1, behaviour "people", a default (inert) AI pattern and nothing else.
    /// The empty name and the bare lists are deliberate: the resolver scans name, id, tags and narrative for
    /// colour words, element rows and ability modules, and a person's look must come from the kit alone.
    /// Internal so a test can resolve the very same definition through <see cref="Resolve"/> and compare.
    /// </summary>
    internal static EnemyDefinition StandIn(string bodyId) => new()
    {
        EnemyId = bodyId,
        Name = "",
        Tier = 1,
        Category = "humanoid",
        Behavior = "people",
        Ai = new AiPattern("idle", false, false, 0.0, 0.0, false, new List<string>()),
    };

    /// <summary>
    /// The MISS recipe (spec 3.8, D19): IsMiss, no bones and no parts, idle Wobble, death Shrink, sockets MAW
    /// and CORE at (0, 0.55, 0) and BASE at the origin in VS units; its mesh is BodyMissMesh, not the mesher.
    /// Needs no config, so it survives a missing creature-bodies.json (D20).
    /// </summary>
    public static BodyRecipe Miss(string reason, EnemyDefinition def)
    {
        ArgumentNullException.ThrowIfNull(def);
        reason ??= "";
        var vs = (float)def.VisualSize;
        // Spec 2.1: MISS units are VS with RefFrac 1.00, so a plan unit IS the visual size and the socket
        // points below are the 3.8 numbers divided by VS. APEX is not bound here: spec 6.1 derives it for every
        // body from the rest geometry (Rest.ApexY, which BodyMissMesh puts at the octahedron top), and a second,
        // authored copy of the same point is the two-sources failure (reported as spec errata).
        var core = new Vector3(0f, 0.55f, 0f);
        var r = new BodyRecipe
        {
            EnemyId = def.EnemyId,
            Plan = MissPlan,
            Stance = "",
            Route = "miss",
            Units = "VS",
            Unit = 1f * vs,
            VisualSize = vs,
            HurtboxRadius = (float)def.HurtboxRadius,
            Tier = def.Tier,
            Category = def.Category ?? "",
            Idle = IdleVerb.Wobble,
            Death = DeathVerb.Shrink,
            IsMiss = true,
            MissReason = reason,
            Sockets = new[]
            {
                new SocketBinding(BodySocket.Maw, BodyRules.RootJoint, core),
                new SocketBinding(BodySocket.Core, BodyRules.RootJoint, core),
                new SocketBinding(BodySocket.Base, BodyRules.RootJoint, Vector3.Zero),
            },
        };
        r.Derivation.Route = "miss";
        r.Derivation.RouteReason = reason;
        r.Derivation.Plan = MissPlan;
        r.Provenance.Add("miss: " + reason);
        r.Sentence = r.Derivation.ToSentence();
        r.StructureKey = StructureKeyOf(MissPlan, "", GaitKind.None, new Dictionary<BoneRole, int>(),
                                        new Dictionary<PartKind, int>(), new List<string>(), new SortedSet<string>(StringComparer.Ordinal),
                                        r.Sockets.Select(s => s.Socket), false);
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>
    /// THE lean predicate (spec 2.4 shading.leanMinSaturation): an element or status row leans a palette, and
    /// maps to a module, only if it is not the MISS row and its hue's HSV saturation is at least
    /// cfg.Shading.LeanMinSaturation. Step 5e and the palette of spec 4.3 both read this, so the module and the
    /// palette can never disagree.
    /// </summary>
    public static bool Leans(VisualRow row, BodyConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(cfg);
        if (row.IsMiss) return false;
        // HSV saturation over the 0..255 channels: (max - min) / max, 0 for black. Integer channels keep this
        // exact, so a row sitting on the threshold decides the same way on every platform.
        var max = Math.Max(row.Hue.R, Math.Max(row.Hue.G, row.Hue.B));
        var min = Math.Min(row.Hue.R, Math.Min(row.Hue.G, row.Hue.B));
        var sat = max <= 0 ? 0f : (max - min) / (float)max;
        return sat >= cfg.Shading.LeanMinSaturation;
    }

    // ------------------------------------------------------------------------------------------------------
    // gate (spec 2.10 step 0)
    // ------------------------------------------------------------------------------------------------------

    private const string MissPlan = "MISS";
    private const int JointBudget = 48;                 // spec 5.1
    private const float Eps = 1e-6f;                    // spec 2.10 step 6 symmetry tolerance

    private static string? GateReason(EnemyDefinition def, BodyConfig? cfg)
    {
        if (cfg is null) return "body config unavailable";
        // A code-built definition (Code, the default) set its category explicitly and passes (spec 2.10 step 0).
        if (def.CategorySource == CategorySource.JsonMissing) return "category key missing (parsed default 'beast')";
        if (def.Category is null || !AttackProfileGenerator.Categories.Contains(def.Category))
            return $"unknown category '{def.Category}'";
        if (def.Tier < 1 || def.Tier > 4)
            return $"tier {def.Tier.ToString(CultureInfo.InvariantCulture)} outside 1..4 (VisualSize silently used \u00d71.0)";
        return null;
    }

    /// <summary>An invalid reference: the MISS reason is the message itself, with no layer prefix.</summary>
    private sealed class MissException(string reason) : Exception(reason);

    // ------------------------------------------------------------------------------------------------------
    // tokens and matching (spec 2.10 "Tokens")
    // ------------------------------------------------------------------------------------------------------

    /// <summary>Lower-cased and split on every character that is not a letter (spec 2.10). Invariant casing,
    /// so a Turkish-locale machine tokenises "FIRE" the same as every other.</summary>
    private static List<string> Tokenize(string? text)
    {
        var tokens = new List<string>();
        if (string.IsNullOrEmpty(text)) return tokens;
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetter(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); }
        }
        if (sb.Length > 0) tokens.Add(sb.ToString());
        return tokens;
    }

    private static List<string> Distinct(IEnumerable<string> tokens)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return tokens.Where(seen.Add).ToList();
    }

    /// <summary>
    /// The one matcher (spec 2.10): exact first, then suffix - the noun has at least 4 letters and the token is
    /// longer and ends with it ("terrorbeak" -> "beak", "stormhound" -> "hound"; "wolfsbane" matches nothing,
    /// because "wolf" is a prefix). Among suffix matches the longest noun wins (the most specific reading),
    /// ties to the first in the caller's deterministic order.
    /// </summary>
    private static string? MatchNoun(string token, IEnumerable<string> nouns)
    {
        string? best = null;
        foreach (var n in nouns)
        {
            if (n == token) return n;
            if (n.Length >= 4 && token.Length > n.Length && token.EndsWith(n, StringComparison.Ordinal)
                && (best is null || n.Length > best.Length))
                best = n;
        }
        return best;
    }

    // ------------------------------------------------------------------------------------------------------
    // colour helpers (spec 4.3). Own HSV so the numbers do not depend on an engine build's Color internals.
    // ------------------------------------------------------------------------------------------------------

    private static (float H, float S, float V) ToHsv(Color c)
    {
        var max = Math.Max(c.R, Math.Max(c.G, c.B));
        var min = Math.Min(c.R, Math.Min(c.G, c.B));
        var d = max - min;
        var s = max <= 0f ? 0f : d / max;
        float h = 0f;
        if (d > 0f)
        {
            if (max == c.R) h = (c.G - c.B) / d / 6f;
            else if (max == c.G) h = (2f + (c.B - c.R) / d) / 6f;
            else h = (4f + (c.R - c.G) / d) / 6f;
            h -= MathF.Floor(h);
        }
        return (h, s, max);
    }

    private static Color FromHsv(float h, float s, float v, float a)
    {
        h -= MathF.Floor(h);
        s = Math.Clamp(s, 0f, 1f);
        v = Math.Clamp(v, 0f, 1f);
        var h6 = h * 6f;
        var i = (int)MathF.Floor(h6) % 6;
        var f = h6 - MathF.Floor(h6);
        var p = v * (1f - s);
        var q = v * (1f - s * f);
        var t = v * (1f - s * (1f - f));
        return i switch
        {
            0 => new Color(v, t, p, a),
            1 => new Color(q, v, p, a),
            2 => new Color(p, v, t, a),
            3 => new Color(p, q, v, a),
            4 => new Color(t, p, v, a),
            _ => new Color(v, p, q, a),
        };
    }

    private static Color RowColor(VisualRow row) => new(row.Hue.R / 255f, row.Hue.G / 255f, row.Hue.B / 255f, 1f);

    // ------------------------------------------------------------------------------------------------------
    // spec cloning. Config specs are shared by every resolve; the resolver rewrites swatches and rides on its
    // OWN copies, never on the config (a mutated config would change the next enemy's body).
    // ------------------------------------------------------------------------------------------------------

    private static readonly MethodInfo ShallowClone =
        typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static PartSpec Clone(PartSpec s)
    {
        var c = (PartSpec)ShallowClone.Invoke(s, null)!;
        c.Regions = new List<RegionRule>(s.Regions);
        switch (c)
        {
            case RadialSpec r: r.Template = CloneTemplate(r.Template); break;
            case ScatterSpec sc: sc.Template = CloneTemplate(sc.Template); break;
        }
        return c;
    }

    private static GenTemplate CloneTemplate(GenTemplate t) => new()
    {
        Bones = t.Bones.Select(b => new BoneSpec { Def = b.Def, Mirror = b.Mirror }).ToList(),
        Parts = t.Parts.Select(Clone).ToList(),
    };

    /// <summary>Rewrites every swatch key a part references - own, regions, gradient stops and template parts,
    /// exactly the set <see cref="BodyRules.SwatchKeys"/> enumerates. "" (a template part that takes its
    /// generator's swatch) is not a key and stays "".</summary>
    private static void RewriteSwatches(PartSpec s, Func<string, string> map)
    {
        string M(string k) => string.IsNullOrEmpty(k) ? k : map(k);
        s.Swatch = M(s.Swatch);
        s.Regions = s.Regions.Select(r => r with
        {
            Swatch = M(r.Swatch),
            Stops = r.Stops?.Select(st => (st.At, M(st.Swatch))).ToArray(),
        }).ToList();
        var template = s switch { RadialSpec rs => rs.Template, ScatterSpec ss => ss.Template, _ => null };
        if (template is not null) foreach (var t in template.Parts) RewriteSwatches(t, map);
    }

    // ------------------------------------------------------------------------------------------------------
    // structure key (spec 9.1 Distinctness): computed BEFORE generator expansion, so it is seed-free.
    // ------------------------------------------------------------------------------------------------------

    private static string Bucket(int n) => n <= 1 ? "1" : n <= 4 ? "2-4" : "5+";

    private static string StructureKeyOf(string plan, string stance, GaitKind gait, IReadOnlyDictionary<BoneRole, int> roles,
                                         IReadOnlyDictionary<PartKind, int> kinds, IReadOnlyList<string> gens,
                                         SortedSet<string> mods, IEnumerable<BodySocket> sockets, bool flame)
    {
        var sb = new StringBuilder();
        sb.Append(plan).Append('|').Append(stance).Append('|').Append(gait.ToString());
        sb.Append("|roles:{").Append(string.Join(",", roles.Select(kv => (Key: kv.Key.ToString(), kv.Value))
            .OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + ":" + x.Value.ToString(CultureInfo.InvariantCulture)))).Append('}');
        sb.Append("|kinds:{").Append(string.Join(",", kinds.Select(kv => (Key: kv.Key.ToString(), kv.Value))
            .OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + ":" + Bucket(x.Value)))).Append('}');
        sb.Append("|gens:{").Append(string.Join(",", gens.OrderBy(g => g, StringComparer.Ordinal))).Append('}');
        sb.Append("|mods:{").Append(string.Join(",", mods)).Append('}');
        sb.Append("|sockets:{").Append(string.Join(",", sockets.Select(BodySockets.Name).Distinct().OrderBy(s => s, StringComparer.Ordinal))).Append('}');
        sb.Append("|flame:").Append(flame ? '1' : '0');
        return sb.ToString();
    }

    // ------------------------------------------------------------------------------------------------------
    // symmetry (spec 2.10 step 6)
    // ------------------------------------------------------------------------------------------------------

    private static bool Near(Vector3 a, Vector3 b) =>
        Math.Abs(a.X - b.X) <= Eps && Math.Abs(a.Y - b.Y) <= Eps && Math.Abs(a.Z - b.Z) <= Eps;

    private static bool NearQ(Quaternion a, Quaternion b) =>
        Math.Abs(a.X - b.X) <= Eps && Math.Abs(a.Y - b.Y) <= Eps && Math.Abs(a.Z - b.Z) <= Eps && Math.Abs(a.W - b.W) <= Eps;

    private static Vector3[] BonePoints(BoneDef b) => b.Foot is { } f ? b.Ctrl.Append(f).ToArray() : b.Ctrl;

    /// <summary>A part's geometric points: a loft's own ctrl, or the ctrl of the bone it follows (plus its span,
    /// so two lofts on one bone with different spans are not twins); a centre; a membrane's spar points.</summary>
    private static (Vector3[] Points, Quaternion? Rot, float Tag0, float Tag1) PartPoints(PartDef p, IReadOnlyDictionary<string, BoneDef> bones)
    {
        switch (p)
        {
            case LoftDef l:
                var pts = l.Ctrl.Length > 0 ? l.Ctrl : (l.Bone is not null && bones.TryGetValue(l.Bone, out var b) ? BonePoints(b) : Array.Empty<Vector3>());
                return (pts, null, l.T0, l.T1);
            case BlobDef o: return (new[] { o.Center }, o.Rot, 0f, 0f);
            case SlabDef s: return (new[] { s.Center }, s.Rot, 0f, 0f);
            case FacetDef f: return (new[] { f.Center }, f.Rot, 0f, 0f);
            case MembraneDef m: return (m.Spars.SelectMany(x => x).ToArray(), null, 0f, 0f);
            default: throw new InvalidOperationException($"no symmetry rule for part type {p.GetType().Name}");
        }
    }

    /// <summary>
    /// True iff every bone and part lies on the midline (every point at z = 0 within 1e-6, a rotation with zero
    /// X and Y components, no facet jitter) or has a mirror twin of the same kind whose every point is this
    /// one's mirror within 1e-6 (spec 2.10 step 6). The first offender is named in <paramref name="why"/>.
    /// </summary>
    private static bool IsSymmetric(IReadOnlyList<BoneDef> bones, IReadOnlyList<PartDef> parts, out string why)
    {
        why = "";
        foreach (var b in bones)
        {
            var pts = BonePoints(b);
            if (pts.All(p => Math.Abs(p.Z) <= Eps)) continue;
            var twin = bones.Any(o => !ReferenceEquals(o, b) && o.Role == b.Role && BonePoints(o) is var q && q.Length == pts.Length
                                      && pts.Select((p, i) => Near(q[i], BodyRules.MirrorPoint(p))).All(x => x));
            if (!twin) { why = $"bone {b.Id} is off the midline with no mirror twin"; return false; }
        }
        var byId = bones.GroupBy(b => b.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var geo = parts.Select(p => (Part: p, G: PartPoints(p, byId))).ToList();
        foreach (var (p, g) in geo)
        {
            var jitter = p is FacetDef { Jitter: not 0f };
            var midline = g.Points.All(x => Math.Abs(x.Z) <= Eps)
                          && (g.Rot is not { } r || (Math.Abs(r.X) <= Eps && Math.Abs(r.Y) <= Eps));
            if (midline && !jitter) continue;
            if (midline && jitter) { why = $"part {p.Id} is a jittered midline facet"; return false; }
            var twin = geo.Any(o => !ReferenceEquals(o.Part, p) && o.Part.Kind == p.Kind && o.G.Points.Length == g.Points.Length
                                    && o.G.Tag0 == g.Tag0 && o.G.Tag1 == g.Tag1
                                    && g.Points.Select((x, i) => Near(o.G.Points[i], BodyRules.MirrorPoint(x))).All(x => x)
                                    && (g.Rot is not { } gr || (o.G.Rot is { } orr && NearQ(orr, BodyRules.MirrorRotation(gr)))));
            if (!twin) { why = $"part {p.Id} is off the midline with no mirror twin"; return false; }
        }
        return true;
    }

    // ------------------------------------------------------------------------------------------------------
    // one resolve
    // ------------------------------------------------------------------------------------------------------

    private sealed class BoneItem
    {
        public required BoneSpec Spec;
        public Vector3 Offset;
        public string? Module;
        public string? AnchorJoint;
        /// <summary>The module's size lever (ModuleDef.PlanScale x the reference's scale), about Offset; 1 = none.</summary>
        public float Scale = 1f;
    }

    private sealed class PartItem
    {
        public required PartSpec Spec;
        public Vector3 Offset;
        public string? AnchorJoint;
        public Vector3[]? Polyline;
        public (int Lo, int Hi)? Count;
        public string? Module;
        public bool SuppressTwin;
        /// <summary>The module's size lever, as on BoneItem; 1 = none.</summary>
        public float Scale = 1f;
        /// <summary>The module has no anchor point (anchor "none" or a polyline of body points), so its lever scales
        /// each part about the part's own root instead of toward an anchor (ScaleModulePart, ScaleExpanded).</summary>
        public bool ScaleInPlace;
    }

    private sealed class SocketItem
    {
        public required SocketSpec Spec;
        public Vector3 Offset;
        public string? AnchorJoint;
        /// <summary>The module's size lever, as on BoneItem; 1 = none.</summary>
        public float Scale = 1f;
    }

    /// <summary>A resolved part slot in emission order: a converted part (with its mirror twin already placed
    /// after it) or a generator still to expand.</summary>
    private sealed class Slot
    {
        public PartDef? Def;
        public PartItem? Gen;
    }

    private sealed class Collected
    {
        public required string Module;
        public bool VirtualDropped;             // the virtual module on a plan with no form of it (spec 2.8)
        public List<string> Sources = new();
        /// <summary>The reference's size lever: the first source's (collection order, 2.10 step 5), 1 = none.</summary>
        public float Scale = 1f;
        public string Source => Sources.Count > 1 ? string.Join("; ", Sources) + "; deduplicated" : Sources[0];
    }

    private sealed class Run
    {
        private readonly EnemyDefinition _def;
        private readonly BodyConfig _cfg;
        private readonly VisualRows _rows;
        private readonly BodyRecipe _r = new();
        private BodyDerivation D => _r.Derivation;

        public string Layer = "gate";

        // Null only on route 1 (a species row) whose category has no body row yet: spec 10 ships categories.construct
        // alone before W5a, while the wolf_grey probe (spec 11) and Gate 2 (wave 4, JSON only) resolve a beast species
        // row. A species row is authoritative (2.10 step 1) and needs its category only for what it does not author:
        // its plan (row.Plan ?? category plan), the role swatches of step 6 and the archetype. The plan read goes
        // through _cat, which is the old MISS with its reason, and the other two say what they did, so nothing is
        // guessed.
        private CategoryDef? _catRow;
        private CategoryDef _cat => _catRow ?? throw new MissException($"category '{_def.Category}' has no body row");
        private List<string> _name = new(), _id = new(), _tags = new(), _narrative = new();

        private int _route;                     // 1 species, 2 template, 3 noun, 4 category
        private string _plan = "", _stance = "";
        private PlanDef _planDef = null!;
        private string _units = "";
        private float _fit;
        private IdleVerb _idle;
        private DeathVerb _death;
        private float? _rowRim;
        private string _bodySwatch = "";
        private Dictionary<string, PaletteEntry> _rowPalette = new(StringComparer.Ordinal);
        private GaitTable? _rowGait;
        private string _rowPath = "";
        private long _tierDelta;                // spec 4.1: T - 1 (routes 3, 4), T - T_member (route 2), 0 (route 1)
        private long _memberTier;

        private readonly List<BoneItem> _bones = new();
        private readonly List<PartItem> _parts = new();
        private readonly SortedDictionary<BodySocket, SocketItem> _sockets = new();
        private readonly List<(string Bone, float K, string Src)> _scale = new();
        private readonly List<(string Role, PaletteEntry Edit, string Module)> _paletteEdits = new();
        private readonly List<string> _applied = new();
        private Dictionary<BoneRole, float> _thickness = new();

        private (string Key, VisualRow Row, string Src)? _element;
        private (string Word, Color Hex, string Src)? _colour;
        private readonly Dictionary<string, Vector3> _shift = new(StringComparer.Ordinal);

        /// <summary>A row injected by <see cref="ResolveRow"/> (spec 5.1), consulted before cfg.Species; null on
        /// every enemy path, where the species lookup is exactly today's.</summary>
        private readonly SpeciesRow? _injected;

        public Run(EnemyDefinition def, BodyConfig cfg, VisualRows rows, SpeciesRow? injected = null)
        {
            _def = def;
            _cfg = cfg;
            _rows = rows;
            _injected = injected;
        }

        private void Notice(string text)
        {
            if (!_r.Notices.Contains(text)) _r.Notices.Add(text);
        }

        public BodyRecipe Execute()
        {
            Layer = "category";
            // A category that HAS a row must be a valid one on every route. A missing row is decided per route below:
            // routes 2 to 4 are built from the category and MISS as before; route 1 reads it only through _cat.
            if (_cfg.Categories.TryGetValue(_def.Category, out var cat))
            {
                if (cat.InvalidReason is { } bad) throw new MissException(bad);
                _catRow = cat;
            }

            _name = Distinct(Tokenize(_def.Name));
            _id = Distinct(Tokenize(_def.EnemyId));
            var tagSeen = new HashSet<string>(StringComparer.Ordinal);
            var tags = new List<string>();
            foreach (var raw in _def.Tags.Concat(_def.PresentationTags))
            {
                if (raw is null) continue;
                var t = raw.StartsWith("NEW:", StringComparison.Ordinal) ? raw[4..] : raw;
                if (tagSeen.Add(t)) tags.Add(t);
            }
            _tags = Distinct(tags.SelectMany(Tokenize));
            _narrative = Tokenize(_def.Narrative);

            Layer = "species row";
            // An injected row (ResolveRow, spec 5.1) takes route 1 exactly as a row found in cfg.Species would;
            // with none injected the statement is the plain lookup it always was.
            var row = _injected;
            if (row is not null || _cfg.Species.TryGetValue(_def.EnemyId, out row))
            {
                _route = 1;
                _r.Route = D.Route = "species";
                _rowPath = $"species {_def.EnemyId}";
                BuildFromRow(row);
                _r.Provenance.Add($"route species (row {_def.EnemyId}{(row.SourceFile.Length > 0 ? " in " + row.SourceFile : "")})");
            }
            else
            {
                _ = _cat;                                   // routes 2 to 4 are built from the category row
                Layer = "family template";
                var fam = FindFamily();
                if (fam is { } f)
                {
                    _route = 2;
                    if (!_cfg.Species.TryGetValue(f.Member.Row, out var template))
                        throw new MissException($"family '{f.Family}' member '{f.Member.Row}' is not a species row");
                    _memberTier = f.Member.Tier;
                    _tierDelta = _def.Tier - f.Member.Tier;
                    _r.Route = D.Route = "template:" + f.Member.Row;
                    D.RouteReason = f.Token == f.Family
                        ? $"family '{f.Family}' in {f.Src}"
                        : $"family '{f.Family}' via '{f.Token}' in {f.Src}";
                    _rowPath = $"species {f.Member.Row} (template)";
                    BuildFromRow(template);
                    _r.Provenance.Add($"route template {f.Member.Row} T{f.Member.Tier} (tier delta {_tierDelta})");
                }
                else
                {
                    Layer = "plan noun";
                    var vote = VotePlan();
                    if (vote is { } v)
                    {
                        _route = 3;
                        _tierDelta = _def.Tier - 1;
                        _r.Route = D.Route = "noun:" + v.Plan;
                        BuildFromPlan(v.Plan);
                        var reason = new List<string> { $"'{v.Token}' in {v.Src}" };
                        if (_plan == "biped" && _cat.Plan == _plan) reason.Add($"stance from category {_def.Category}");
                        reason.AddRange(v.Notes);
                        D.RouteReason = string.Join("; ", reason);
                        _r.Provenance.Add($"route noun: {v.Plan} won the vote ({v.Votes})");
                        Layer = "additive layers";
                        Additive(v.ModuleNouns);
                    }
                    else
                    {
                        Layer = "category default";
                        _route = 4;
                        _tierDelta = _def.Tier - 1;
                        _r.Route = D.Route = "category";
                        D.RouteReason = _def.Category;
                        BuildFromPlan(_cat.Plan);
                        _r.Provenance.Add($"route category {_def.Category} -> {_cat.Plan}");
                        Layer = "additive layers";
                        Additive(new List<(string, PlanNoun)>());
                    }
                }
                if (_route == 2)
                {
                    Layer = "additive layers";
                    Additive(new List<(string, PlanNoun)>());
                }
            }

            Layer = "finishing";
            return Finish();
        }

        // ---- layer 2: family template ------------------------------------------------------------------

        private (string Family, string Token, string Src, FamilyMember Member)? FindFamily()
        {
            var families = _cfg.Families.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
            var rejected = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (src, tokens) in new[] { ("name", _name), ("id", _id), ("tags", _tags) })
            {
                foreach (var tok in tokens)
                {
                    // Exact across every family first, then suffix: "exact first" is the matcher's rule (2.10).
                    string? famId = null;
                    foreach (var (fid, fam) in families)
                        if (fam.Nouns.Contains(tok, StringComparer.Ordinal)) { famId = fid; break; }
                    if (famId is null)
                    {
                        string? best = null;
                        foreach (var (fid, fam) in families)
                        {
                            var n = MatchNoun(tok, fam.Nouns);
                            if (n is not null && (best is null || n.Length > best.Length)) { best = n; famId = fid; }
                        }
                    }
                    if (famId is null) continue;
                    var family = _cfg.Families[famId];
                    if (family.InvalidReason is { } bad) throw new MissException(bad);
                    if (!family.Categories.Contains(_def.Category, StringComparer.Ordinal))
                    {
                        // Spec 2.10 step 2: a rejected noun is recorded and the scan continues. Once per family:
                        // "Giant Spider" names 'giant' in both its name and its id and F15 prints it once.
                        if (rejected.Add(famId))
                            D.RejectedFamilies.Add($"family '{famId}' via '{tok}' rejected (category {_def.Category} not in [{string.Join(", ", family.Categories)}])");
                        continue;
                    }
                    if (family.Members.Count == 0) throw new MissException($"family '{famId}' has no members");
                    // The member with the least |T - T_member|; ties go to the lower tier (spec 2.10 step 2).
                    var member = family.Members
                        .OrderBy(m => Math.Abs(_def.Tier - m.Tier)).ThenBy(m => m.Tier).First();
                    return (famId, tok, src, member);
                }
            }
            return null;
        }

        // ---- layer 3: plan nouns -----------------------------------------------------------------------

        private (string Plan, PlanNoun Noun)? MatchPlanNoun(string tok)
        {
            var plans = _cfg.Lexicon.PlanNouns.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
            foreach (var (plan, nouns) in plans)
                foreach (var n in nouns)
                    if (n.Noun == tok) return (plan, n);
            (string, PlanNoun)? best = null;
            foreach (var (plan, nouns) in plans)
            {
                var m = MatchNoun(tok, nouns.Select(n => n.Noun));
                if (m is not null && (best is null || m.Length > best.Value.Item2.Noun.Length))
                    best = (plan, nouns.First(n => n.Noun == m));
            }
            return best;
        }

        private (string Plan, string Token, string Src, List<string> Notes, List<(string Token, PlanNoun Noun)> ModuleNouns, string Votes)? VotePlan()
        {
            var votes = new Dictionary<string, float>(StringComparer.Ordinal);
            var first = new Dictionary<string, (string Token, string Src)>(StringComparer.Ordinal);
            var matches = new List<(string Plan, string Token, PlanNoun Noun)>();
            var weights = _cfg.Lexicon.PlanVotes;
            // The narrative never votes (spec 2.10 step 3); it only prints a note below.
            foreach (var (src, tokens, w) in new[] { ("name", _name, weights.Name), ("id", _id, weights.Id), ("tags", _tags, weights.Tag) })
            {
                foreach (var tok in tokens)
                {
                    if (MatchPlanNoun(tok) is not { } m) continue;
                    votes[m.Plan] = votes.GetValueOrDefault(m.Plan) + w;
                    first.TryAdd(m.Plan, (tok, src));
                    matches.Add((m.Plan, tok, m.Noun));
                }
            }
            if (votes.Count == 0) return null;
            var top = votes.Values.Max();
            var tied = votes.Where(kv => Math.Abs(kv.Value - top) <= 1e-6f).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
            string plan;
            if (tied.Contains(_cat.Plan, StringComparer.Ordinal)) plan = _cat.Plan;
            else plan = _cfg.Lexicon.PlanPrecedence.FirstOrDefault(p => tied.Contains(p, StringComparer.Ordinal)) ?? tied[0];
            if (tied.Count > 1)
                _r.Provenance.Add($"plan vote tie [{string.Join(", ", tied)}] -> {plan} ({(plan == _cat.Plan ? "category default" : "lexicon.planPrecedence")})");
            var notes = new List<string>();
            var withModules = new List<(string, PlanNoun)>();
            var seenTok = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (p, tok, noun) in matches)
            {
                if (p != plan || !seenTok.Add(tok)) continue;
                if (noun.Note is { } note && !notes.Contains(note)) notes.Add(note);
                if (noun.Modules.Count > 0) withModules.Add((tok, noun));
            }
            var tally = string.Join(", ", votes.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => kv.Key + " " + kv.Value.ToString("0.##", CultureInfo.InvariantCulture)));
            return (plan, first[plan].Token, first[plan].Src, notes, withModules, tally);
        }

        // ---- building the base body ---------------------------------------------------------------------

        private PlanDef PlanOf(string id)
        {
            if (!_cfg.Plans.TryGetValue(id, out var p)) throw new MissException($"unknown plan '{id}'");
            if (p.InvalidReason is { } bad) throw new MissException(bad);
            return p;
        }

        /// <summary>Spec 2.10 step 3: the category row's stance when the category's plan is the chosen plan;
        /// otherwise upright for biped and the plan's single stance for every other plan.</summary>
        private string DefaultStance(string plan, PlanDef def)
        {
            // A species row (route 1) with no category row and no stance of its own: a plan with no stance to choose
            // (none, or one) needs no category; one with several would take the category's, which does not exist.
            if (_catRow is null && def.Stances.Count <= 1) return def.Stances.Count == 1 ? def.Stances.Keys.First() : "";
            if (_cat.Plan == plan) return _cat.Stance;
            if (plan == "biped") return "upright";
            return def.Stances.Count == 1 ? def.Stances.Keys.First() : "";
        }

        private void BuildFromRow(SpeciesRow row)
        {
            if (row.InvalidReason is { } bad) throw new MissException(bad);
            _plan = row.Plan ?? _cat.Plan;
            _planDef = PlanOf(_plan);
            _stance = row.Stance ?? DefaultStance(_plan, _planDef);
            _units = row.Units ?? _planDef.Units;
            _fit = row.Fit ?? _planDef.Fit;
            _idle = row.Idle ?? _planDef.Idle;
            _death = row.Death ?? _planDef.Death;
            _rowRim = row.Rim;
            _bodySwatch = row.BodySwatch;
            _rowPalette = row.Palette;
            _rowGait = row.Gait;
            _r.Provenance.Add($"plan {_plan} ({(row.Plan is null ? "category " + _def.Category : "row")})");

            if (row.Bones is not null || row.Parts is not null)
            {
                // "present => REPLACES the plan default wholesale" (spec 2.5): its sockets, modules and stance
                // thickness go with it (App. A), so only the plan's units, gait, verbs and required sockets remain.
                foreach (var b in row.Bones ?? new List<BoneSpec>()) _bones.Add(new BoneItem { Spec = b });
                foreach (var p in row.Parts ?? new List<PartSpec>()) _parts.Add(new PartItem { Spec = Clone(p) });
                _r.Provenance.Add("body authored (plan default replaced)");
            }
            else
            {
                AddPlanDefault();
            }

            foreach (var (id, patch) in row.Set.Bones.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                SetBone(id, patch, $"{_rowPath}.set.bones[{id}]", strict: true);
            foreach (var (id, patch) in row.Set.Parts.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                SetPart(id, patch, $"{_rowPath}.set.parts[{id}]", strict: true);
            foreach (var p in row.Add) _parts.Add(new PartItem { Spec = Clone(p) });
            foreach (var id in row.Remove) RemovePart(id, strict: true, $"{_rowPath}.remove");
            foreach (var m in row.Modules) ApplyModule(m.Id, m.Count, strict: true, m.Scale);
            foreach (var (s, spec) in row.Sockets) _sockets[s] = new SocketItem { Spec = spec };
        }

        private void BuildFromPlan(string plan)
        {
            _plan = plan;
            _planDef = PlanOf(plan);
            _stance = DefaultStance(plan, _planDef);
            _units = _planDef.Units;
            _fit = _planDef.Fit;
            // Spec 2.10 step 3 / E3: the category row's verbs when its plan is the chosen plan, else the plan's.
            var own = _cat.Plan == plan;
            _idle = own ? _cat.Idle : _planDef.Idle;
            _death = own ? _cat.Death : _planDef.Death;
            _rowRim = null;
            _bodySwatch = RolePrefix + "body";
            _rowPalette = new Dictionary<string, PaletteEntry>(StringComparer.Ordinal);
            _rowGait = null;
            _rowPath = $"plan {plan}";
            AddPlanDefault();
        }

        private string RoleKey(string name, string where)
        {
            if (!PaletteRoles.Contains(name, StringComparer.Ordinal))
                throw new MissException($"{where} names swatch '{name}', which is not one of the 12 palette roles");
            return RolePrefix + name;
        }

        private void AddPlanDefault()
        {
            var d = _planDef.Default;
            if (d.From is { } from)
            {
                if (!_cfg.Species.TryGetValue(from, out var src))
                    throw new MissException($"plan '{_plan}' copies unknown row '{from}'");
                var copy = BodyRules.PlanCopy(src, d.Keep);
                if (copy.MissingParts.Count > 0)
                    throw new MissException($"plan '{_plan}' keeps parts row '{from}' lacks: {string.Join(", ", copy.MissingParts)}");
                if (copy.MissingBones.Count > 0)
                    throw new MissException($"plan '{_plan}' needs bones row '{from}' lacks: {string.Join(", ", copy.MissingBones)}");
                foreach (var b in copy.Bones) _bones.Add(new BoneItem { Spec = b });
                foreach (var p in copy.Parts)
                {
                    var c = Clone(p);
                    // D38: a copied part binds to the category palette through the required roleMap.
                    RewriteSwatches(c, k => d.RoleMap.TryGetValue(k, out var role)
                        ? RoleKey(role, $"plan '{_plan}' roleMap")
                        : throw new MissException($"plan '{_plan}' roleMap misses swatch '{k}' of part '{p.Id}'"));
                    _parts.Add(new PartItem { Spec = c });
                }
                foreach (var (s, spec) in copy.Sockets) _sockets[s] = new SocketItem { Spec = spec };
                foreach (var bone in d.DropBones) DropBone(bone);
                foreach (var b in d.AddBones) _bones.Add(new BoneItem { Spec = b });
                foreach (var p in d.AddParts) AddRolePart(p, $"plan '{_plan}' addParts");
            }
            else
            {
                foreach (var b in d.Bones) _bones.Add(new BoneItem { Spec = b });
                foreach (var p in d.Parts) AddRolePart(p, $"plan '{_plan}' default");
            }

            // Spec 2.4 categories.stance: "" names "the plan's one stance", so a category (or row) that
            // writes "" on a plan with exactly one named stance takes that stance rather than failing to
            // find a stance called "".
            if (_stance.Length == 0 && _planDef.Stances.Count == 1) _stance = _planDef.Stances.Keys.First();
            if (_stance.Length > 0 || _planDef.Stances.Count > 0)
            {
                if (!_planDef.Stances.TryGetValue(_stance, out var st))
                    throw new MissException($"plan '{_plan}' has no stance '{_stance}'");
                // Stance bones replace a default bone of the same id and add the rest (spec 2.6: the biped
                // default is its stance's bones plus generic bone-relative parts).
                foreach (var b in st.Bones)
                {
                    var at = _bones.FindIndex(x => x.Spec.Def.Id == b.Def.Id);
                    if (at >= 0) _bones[at] = new BoneItem { Spec = b };
                    else _bones.Add(new BoneItem { Spec = b });
                }
                _thickness = new Dictionary<BoneRole, float>(st.Thickness);
            }

            foreach (var (s, spec) in _planDef.Sockets) _sockets[s] = new SocketItem { Spec = spec };
            foreach (var (bone, k) in _planDef.ScaleBones.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                _scale.Add((bone, k, $"plan {_plan}"));
            foreach (var m in _planDef.Modules) ApplyModule(m.Id, m.Count, strict: true, m.Scale);
            foreach (var id in _planDef.Remove) RemovePart(id, strict: false, $"plan {_plan}.remove");
        }

        private void AddRolePart(PartSpec p, string where)
        {
            var c = Clone(p);
            RewriteSwatches(c, k => RoleKey(k, $"{where} part '{p.Id}'"));
            _parts.Add(new PartItem { Spec = c });
        }

        private static bool Rides(PartSpec p, ISet<string> bones)
        {
            if (p.Rides is { } j && BodyRules.TryParseJoint(j, out var b, out _) && bones.Contains(b)) return true;
            if (p is LoftSpec { Bone: { } lb } && bones.Contains(lb)) return true;
            if (p is BlobSpec { CenterOn: { } on } && bones.Contains(on.Bone)) return true;
            return false;
        }

        private static bool SocketOn(SocketSpec s, ISet<string> bones)
            => (s.Joint is { } j && BodyRules.TryParseJoint(j, out var b, out _) && bones.Contains(b))
               || (s.Bone is { } sb && bones.Contains(sb));

        /// <summary>The authored bone ids <paramref name="seed"/> plus every descendant (by Parent), with the
        /// mirror twins of mirrored bones, so a removal never leaves an orphan whose parent is gone.</summary>
        private HashSet<string> WithDescendants(IEnumerable<string> seed)
        {
            var set = new HashSet<string>(seed, StringComparer.Ordinal);
            bool grew;
            do
            {
                grew = false;
                foreach (var b in _bones)
                {
                    var d = b.Spec.Def;
                    if (set.Contains(d.Id)) { if (b.Spec.Mirror) grew |= set.Add(BodyRules.MirrorId(d.Id)); continue; }
                    if (d.Parent is { } p && set.Contains(p)) grew |= set.Add(d.Id);
                }
            } while (grew);
            return set;
        }

        private void DropBone(string id)
        {
            if (!_bones.Any(b => b.Spec.Def.Id == id))
            {
                Notice($"[body] plan {_plan} dropBones names '{id}', which the copy did not bring");
                return;
            }
            var gone = WithDescendants(new[] { id });
            _bones.RemoveAll(b => gone.Contains(b.Spec.Def.Id));
            _parts.RemoveAll(p => Rides(p.Spec, gone));
            foreach (var s in _sockets.Where(kv => SocketOn(kv.Value.Spec, gone)).Select(kv => kv.Key).ToList()) _sockets.Remove(s);
        }

        private void RemovePart(string id, bool strict, string where)
        {
            var at = _parts.FindIndex(p => p.Spec.Id == id);
            if (at >= 0) { _parts.RemoveAt(at); return; }
            // Removing only the .L side of a mirrored pair keeps the authored .R (spec 2.4 mirror rule).
            var twin = _parts.Find(p => p.Spec.Mirror && BodyRules.MirrorId(p.Spec.Id) == id);
            if (twin is not null) { twin.SuppressTwin = true; return; }
            if (strict) throw new MissException($"{where} names unknown part '{id}'");
            Notice($"[body] {where} names '{id}', which this body does not have");
        }

        private void SetBone(string id, JsonObject patch, string path, bool strict)
        {
            var item = _bones.Find(b => b.Spec.Def.Id == id);
            if (item is null)
            {
                if (strict) throw new MissException($"{path} names unknown bone '{id}'");
                Notice($"[body] {path} names '{id}', which this body does not have");
                return;
            }
            item.Spec = BodyConfig.PatchBone(item.Spec, patch, path, _r.Notices);
        }

        private void SetPart(string id, JsonObject patch, string path, bool strict)
        {
            var item = _parts.Find(p => p.Spec.Id == id);
            if (item is null)
            {
                if (strict) throw new MissException($"{path} names unknown part '{id}'");
                Notice($"[body] {path} names '{id}', which this body does not have");
                return;
            }
            item.Spec = BodyConfig.PatchPart(item.Spec, patch, path, _r.Notices);
        }

        // ---- modules (spec 2.4 modules, 2.8) -------------------------------------------------------------

        private BoneDef RealizeBone(BoneItem b)
        {
            var d = b.Spec.Def;
            var parent = d.Parent;
            var pj = d.ParentJoint;
            if (parent == "@anchor")
            {
                // "@anchor" is the joint the anchor rides (spec 2.4 modules): its bone becomes the parent.
                if (b.AnchorJoint is { } aj && BodyRules.TryParseJoint(aj, out var ab, out var ai)) { parent = ab; pj = ai; }
                else { parent = null; pj = 0; }
            }
            var o = b.Offset;
            // A module bone's points are relative to its anchor (2.4), so the size lever scales them before the
            // anchor offset is added: the bone grows or shrinks about the anchor point.
            var k = b.Scale;
            return d with
            {
                Parent = parent,
                ParentJoint = pj,
                Ctrl = o == Vector3.Zero && k == 1f ? d.Ctrl : d.Ctrl.Select(c => c * k + o).ToArray(),
                Foot = d.Foot is { } f ? f * k + o : null,
                Module = d.Module ?? b.Module,
            };
        }

        /// <summary>The bones as they stand now: authored order, each mirrored twin right after its .R bone
        /// (so F10 lists "wing.R, wing.L"), then a stable parents-first order.</summary>
        private List<BoneDef> RealizeBones()
        {
            var list = new List<BoneDef>();
            foreach (var b in _bones)
            {
                var d = RealizeBone(b);
                list.Add(d);
                if (b.Spec.Mirror) list.Add(BodyRules.Mirror(d));
            }
            return ParentsFirst(list);
        }

        private static List<BoneDef> ParentsFirst(List<BoneDef> list)
        {
            var placed = new HashSet<string>(StringComparer.Ordinal);
            var ids = new HashSet<string>(list.Select(b => b.Id), StringComparer.Ordinal);
            var outList = new List<BoneDef>(list.Count);
            var rest = new List<BoneDef>(list);
            while (rest.Count > 0)
            {
                var next = rest.FindIndex(b => b.Parent is null || placed.Contains(b.Parent) || !ids.Contains(b.Parent));
                if (next < 0) throw new MissException($"bone parent cycle among {string.Join(", ", rest.Select(b => b.Id))}");
                outList.Add(rest[next]);
                placed.Add(rest[next].Id);
                rest.RemoveAt(next);
            }
            return outList;
        }

        private BoneDef FindBone(List<BoneDef> bones, string name, string where)
        {
            // A bone named by role is the first bone of that role in resolved order (spec 2.4 modules).
            if (Enum.TryParse<BoneRole>(name, ignoreCase: false, out var role) && Enum.IsDefined(role))
                return bones.FirstOrDefault(b => b.Role == role) ?? throw new MissException($"{where} names role {name}, which this body has no bone of");
            return bones.FirstOrDefault(b => b.Id == name) ?? throw new MissException($"{where} names unknown bone '{name}'");
        }

        private static string JointAtOrBefore(BoneDef b, Func<int, bool> atOrBefore)
        {
            for (var i = b.Joints.Length - 1; i >= 0; i--)
                if (atOrBefore(b.Joints[i])) return BodyRules.JointId(b.Id, b.Joints[i]);
            return b.Parent is null ? BodyRules.RootJoint : BodyRules.JointId(b.Parent, b.ParentJoint);
        }

        private (Vector3 Point, string? Joint) AnchorPoint(ModuleAnchor a, List<BoneDef> bones, string where)
        {
            if (a.Ground) return (a.Off, BodyRules.RootJoint);
            if (a.Socket is { } s)
            {
                if (!_sockets.TryGetValue(s, out var item)) throw new MissException($"{where} anchors on socket {BodySockets.Name(s)}, which this body does not publish");
                var bind = Bind(s, item, bones, null);
                return (bind.RestPoint + a.Off, bind.Joint);
            }
            if (a.Bone is { } name)
            {
                var b = FindBone(bones, name, where);
                if (a.Ctrl is { } c)
                {
                    if (c < 0 || c >= b.Ctrl.Length) throw new MissException($"{where} anchors on ctrl {c} of bone '{b.Id}', which has {b.Ctrl.Length}");
                    return (b.Ctrl[c] + a.Off, JointAtOrBefore(b, j => j <= c));
                }
                if (a.S is { } sv)
                {
                    var spline = new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef);
                    return (spline.PointAt(sv) + a.Off, JointAtOrBefore(b, j => spline.CtrlS(j) <= sv + 1e-6f));
                }
                throw new MissException($"{where} names bone '{name}' with neither s nor ctrl");
            }
            throw new MissException($"{where} has no anchor form");
        }

        private bool CanHost(ModuleDef md, List<BoneDef> bones, out string why)
        {
            why = "";
            if (!md.Plans.Contains(_plan, StringComparer.Ordinal)) { why = $"plan {_plan} cannot host"; return false; }
            var missing = md.Requires.Where(role => !bones.Any(b => b.Role == role)).ToList();
            if (missing.Count > 0) { why = $"plan {_plan} cannot host"; return false; }
            return true;
        }

        private ModuleDef ModuleOf(string id)
        {
            if (!_cfg.Modules.TryGetValue(id, out var md)) throw new MissException($"unknown module '{id}'");
            if (md.InvalidReason is { } bad) throw new MissException(bad);
            return md;
        }

        private void ApplyModule(string id, (int Lo, int Hi)? count, bool strict, float refScale = 1f)
        {
            var md = ModuleOf(id);
            var where = $"module '{id}'";
            var bones = RealizeBones();
            if (strict && !CanHost(md, bones, out var why)) throw new MissException($"{where}: {why}");
            // The size lever (ModuleDef.PlanScale): the module's own factor on this plan times the reference's. A
            // module no lever names gets exactly 1 and every path below is the unscaled one, so its recipe is the
            // one it always had; a lever is recorded in the provenance, which is how a reader finds why it changed.
            var planK = md.PlanScale.GetValueOrDefault(_plan, 1f);
            var lever = planK * refScale;
            // A module with no anchor point - anchor "none" (an edit-only module, its parts in body coordinates) or a
            // polyline of body points - has nothing to scale toward: its parts scale about their own roots, and a bone or
            // socket, whose points only an anchor could carry, makes a lever a MISS rather than a guess about a pivot.
            var noPoint = md.Anchor.None || md.Anchor.Polyline is not null;
            if (lever != 1f && noPoint && (md.Bones.Count > 0 || md.Sockets.Count > 0))
                throw new MissException($"{where} has no anchor point (anchor {(md.Anchor.None ? "none" : "polyline")}) and carries bones or sockets; its scale lever has nothing to scale them about");
            if (lever != 1f)
                _r.Provenance.Add($"{where} scale x{lever.ToString("R", CultureInfo.InvariantCulture)} (planScale {_plan} " +
                                  $"{planK.ToString("R", CultureInfo.InvariantCulture)} x reference {refScale.ToString("R", CultureInfo.InvariantCulture)})");

            var offset = Vector3.Zero;
            string? joint = null;
            Vector3[]? polyline = null;
            var a = md.Anchor;
            if (!a.None)
            {
                if (a.Polyline is { } pl)
                {
                    // The polyline IS the clump's anchor list ("@anchor", spec 2.4), in absolute plan units; the
                    // parts' own coordinates are then not offset (reported as spec errata: 2.4 is silent).
                    var pts = pl.Select(p => AnchorPoint(p, bones, where)).ToList();
                    if (pts.Count == 0) throw new MissException($"{where} has an empty polyline anchor");
                    polyline = pts.Select(p => p.Point).ToArray();
                    joint = pts[0].Joint;
                }
                else
                {
                    (offset, joint) = AnchorPoint(a, bones, where);
                    // Under a lever the module scales about the point it hangs from - the anchor's bone, socket or
                    // ground point, before its off - so the off is module geometry too: a horn lifted 0.22 to clear a
                    // dragon skull, scaled to 0.5 on a small head, comes down to 0.11 with its buried root post, where an
                    // unscaled lift left it floating above the head (the fold-in review's wisp, horns at 0.5). At 1 the
                    // offset is the one it always was (o - off x 0).
                    if (lever != 1f) offset -= a.Off * (1f - lever);
                }
            }

            foreach (var b in md.Bones)
                _bones.Add(new BoneItem { Spec = b, Offset = offset, Module = id, AnchorJoint = joint, Scale = lever });
            foreach (var p in md.Parts)
            {
                var c = Clone(p);
                // Swatch keys in modules are roles (spec 2.4, D38): they bind to the definition's own category.
                RewriteSwatches(c, k => RoleKey(k, $"{where} part '{p.Id}'"));
                _parts.Add(new PartItem { Spec = c, Offset = offset, AnchorJoint = joint, Polyline = polyline, Count = count, Module = id, Scale = lever, ScaleInPlace = noPoint });
            }
            foreach (var (s, spec) in md.Sockets) _sockets[s] = new SocketItem { Spec = spec, Offset = offset, AnchorJoint = joint, Scale = lever };
            foreach (var (bone, k) in md.ScaleBones.OrderBy(kv => kv.Key, StringComparer.Ordinal)) _scale.Add((bone, k, where));
            foreach (var r in md.Remove) RemovePart(r, strict: false, where + ".remove");
            foreach (var (bid, patch) in md.Set.Bones.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                SetBone(bid, patch, $"{where}.set.bones[{bid}]", strict: false);
            foreach (var (pid, patch) in md.Set.Parts.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                SetPart(pid, patch, $"{where}.set.parts[{pid}]", strict: false);
            foreach (var (role, edit) in md.Palette.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                RoleKey(role, $"{where} palette");
                _paletteEdits.Add((role, edit, id));
            }
            _applied.Add(id);
        }

        // ---- layer 5: additive layers (routes 2 to 4) ----------------------------------------------------

        private string? ModuleForNoun(Dictionary<string, string> forms)
            => forms.TryGetValue(_plan, out var m) ? m : forms.TryGetValue("*", out var any) ? any : null;

        private (string Noun, string Module)? MatchModuleNoun(string tok)
        {
            var nouns = _cfg.Lexicon.ModuleNouns.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            var n = MatchNoun(tok, nouns);
            if (n is null) return null;
            var m = ModuleForNoun(_cfg.Lexicon.ModuleNouns[n]);
            return m is null ? null : (n, m);
        }

        /// <summary>The element lean (spec 2.10 step 5e): one rows.Resolve over tags, ability tags and element
        /// words in the name, and only a row that <see cref="Leans"/> counts.</summary>
        private void FindElement(List<string> abilityIds)
        {
            var list = new List<(string Tag, string Src)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in _def.Tags.Concat(_def.PresentationTags))
                if (t is not null && seen.Add(t)) list.Add((t, "tags"));
            foreach (var aid in abilityIds)
            {
                var sa = _def.SpecialAbilities.FirstOrDefault(x => x.AbilityId == aid);
                if (sa is null) continue;
                foreach (var t in sa.Tags) list.Add((t, $"ability {aid}"));
            }
            foreach (var tok in _name)
                if (_rows.Canonical(tok) is not null) list.Add((tok, "name"));
            var winner = _rows.Resolve(list.Select(x => x.Tag));
            if (winner.IsMiss || !Leans(winner, _cfg))
            {
                if (!winner.IsMiss) _r.Provenance.Add($"element {winner.Key} does not lean (saturation below shading.leanMinSaturation)");
                return;
            }
            var src = list.First(x => string.Equals(_rows.Canonical(x.Tag), winner.Key, StringComparison.Ordinal)).Src;
            _element = (winner.Key, winner, src);
            D.Element = (winner.Key, src);
        }

        private void FindColour()
        {
            var words = _cfg.Lexicon.ColourWords;
            foreach (var (src, tokens) in new[] { ("name", _name), ("id", _id), ("tags", _tags), ("narrative", _narrative) })
            {
                foreach (var tok in tokens)
                {
                    if (!words.TryGetValue(tok, out var hex)) continue;
                    // One word, one lean (spec 2.10 5f): a token with a visual row is an element word.
                    if (_rows.Canonical(tok) is not null) continue;
                    if (_colour is null) { _colour = (tok, hex, src); D.Colour = (tok, src); continue; }
                    if (_colour.Value.Word == tok || D.IgnoredColours.Any(x => x.Word == tok)) continue;
                    D.IgnoredColours.Add((tok, src));
                }
            }
        }

        private void Additive(List<(string Token, PlanNoun Noun)> planNounModules)
        {
            var abilityIds = Distinct(_def.Ai.SpecialAbilities
                .Concat(_def.SpecialAbilities.Select(a => a.AbilityId))
                .Concat(_def.PresentationAbilityIds)
                .Where(x => !string.IsNullOrEmpty(x)));

            FindElement(abilityIds);
            FindColour();

            var collected = new List<Collected>();
            void Collect(string? module, string src, float scale = 1f)
            {
                if (module is null) return;
                // The virtual module resolves per plan before anything else (spec 2.10 step 5, 2.8). A plan
                // with no form of it (blob) keeps it in the collection, flagged, so a second source merges
                // into it like any duplicate ("deduplicated") and its drop is reported in collection order.
                var unhostable = false;
                if (_cfg.Lexicon.VirtualModules.TryGetValue(module, out var perPlan))
                {
                    if (!perPlan.TryGetValue(_plan, out var real) || real is null) unhostable = true;
                    else module = real;
                }
                var e = collected.Find(c => c.Module == module);
                if (e is null) collected.Add(e = new Collected { Module = module, VirtualDropped = unhostable, Scale = scale });
                // One module, one size: the first source's lever stands (collection order is 2.10 step 5's), and a
                // later source that asks for another is said, never applied on top.
                else if (e.Scale != scale)
                    _r.Provenance.Add($"module {module}: scale {scale.ToString("R", CultureInfo.InvariantCulture)} from {src} ignored " +
                                      $"(the first source, {e.Sources[0]}, set {e.Scale.ToString("R", CultureInfo.InvariantCulture)})");
                if (!e.Sources.Contains(src)) e.Sources.Add(src);
            }

            // 5a ladder (routes 3 and 4 only: a template already carries its tier).
            if (_route is 3 or 4)
                for (var t = 1; t <= _def.Tier; t++)
                    if (_cat.Ladder.TryGetValue(t, out var mods))
                        foreach (var m in mods) Collect(m, $"ladder T{t}", _cat.LadderScale.GetValueOrDefault(m, 1f));

            // 5b plan-noun modules.
            foreach (var (tok, noun) in planNounModules)
                foreach (var m in noun.Modules) Collect(m, $"plan noun '{tok}'");

            // 5c module nouns: name, id, tags, narrative, each left to right; each noun records its first source.
            var nounSeen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (src, tokens) in new[] { ("name", _name), ("id", _id), ("tags", _tags), ("narrative", _narrative) })
                foreach (var tok in tokens)
                    if (MatchModuleNoun(tok) is { } mn && nounSeen.Add(mn.Noun))
                        Collect(mn.Module, mn.Noun == tok ? $"noun '{mn.Noun}' in {src}" : $"noun '{mn.Noun}' via '{tok}' in {src}");

            // 5d abilities: an unknown id is a counted notice, never skipped silently; null is "none".
            foreach (var aid in abilityIds)
            {
                if (!_cfg.Abilities.TryGetValue(aid, out var m)) { Notice($"[body] unmapped ability '{aid}'"); continue; }
                Collect(m, $"ability {aid}", _cfg.AbilityScale.GetValueOrDefault(aid, 1f));
            }

            // 5e the element's shape.
            if (_element is { } el && _cfg.Lexicon.ElementShapes.TryGetValue(el.Row.Shape, out var shapeModule))
                Collect(shapeModule, $"element {el.Key}: {el.Row.Shape}");

            // Already present on the base body: its module tags, and every module it already applied.
            var baseMods = new HashSet<string>(_applied, StringComparer.Ordinal);
            foreach (var b in _bones) if ((b.Spec.Def.Module ?? b.Module) is { } bm) baseMods.Add(bm);
            foreach (var p in _parts) if ((p.Spec.Module ?? p.Module) is { } pm) baseMods.Add(pm);
            var present = collected.Where(c => baseMods.Contains(c.Module)).Select(c => c.Module).ToHashSet(StringComparer.Ordinal);

            // Negation: <noun><suffix> in any text, or a phrase word then a noun in the narrative.
            var neg = _cfg.Lexicon.Negation;
            var negations = new List<(string Module, string Source)>();
            void Negate(string? noun, string tok, string src)
            {
                if (noun is null || MatchModuleNoun(noun) is not { } mn) return;
                var module = mn.Module;
                if (_cfg.Lexicon.VirtualModules.TryGetValue(module, out var perPlan))
                {
                    if (!perPlan.TryGetValue(_plan, out var real) || real is null) return;
                    module = real;
                }
                if (!negations.Any(x => x.Module == module)) negations.Add((module, $"negation '{tok}' in {src}"));
            }
            foreach (var (src, tokens) in new[] { ("name", _name), ("id", _id), ("tags", _tags), ("narrative", _narrative) })
            {
                for (var i = 0; i < tokens.Count; i++)
                {
                    var tok = tokens[i];
                    if (neg.Suffix.Length > 0 && tok.Length > neg.Suffix.Length && tok.EndsWith(neg.Suffix, StringComparison.Ordinal))
                        Negate(tok[..^neg.Suffix.Length], tok, src);
                    if (src == "narrative" && i + 1 < tokens.Count && neg.Phrases.Contains(tok, StringComparer.Ordinal))
                        Negate(tokens[i + 1], tok + " " + tokens[i + 1], src);
                }
            }
            foreach (var (module, src) in negations)
            {
                var wasCollected = collected.RemoveAll(c => c.Module == module) > 0;
                present.Remove(module);
                var (rb, rp) = RemoveTagged(module);
                if (wasCollected || rb.Length > 0 || rp.Length > 0) D.Removed.Add((module, src, rb, rp));
                else _r.Provenance.Add($"negation of {module} ({src}) removed nothing");
            }

            // Hostability: a module the plan cannot host is dropped with a counted notice.
            var bonesNow = RealizeBones();
            var added = new List<Collected>();
            var dropped = new List<(string Module, string Source, string Reason)>();
            foreach (var c in collected)
            {
                if (c.VirtualDropped)
                {
                    dropped.Add((c.Module, c.Source, $"plan {_plan} cannot host"));
                    Notice($"[body] virtual module '{c.Module}' dropped: plan {_plan} has no form of it");
                    continue;
                }
                if (present.Contains(c.Module)) { D.AlreadyPresent.Add((c.Module, c.Source)); D.Collected.Add(c.Module); continue; }
                var md = ModuleOf(c.Module);
                if (!CanHost(md, bonesNow, out var why))
                {
                    dropped.Add((c.Module, c.Source, why));
                    Notice($"[body] module '{c.Module}' dropped: {why}");
                    continue;
                }
                added.Add(c);
                D.Added.Add((c.Module, c.Source));
                D.Collected.Add(c.Module);
            }
            D.Dropped.AddRange(dropped);
            foreach (var c in added) ApplyModule(c.Module, null, strict: false, c.Scale);

            // Narrative plan nouns never choose a plan; say so when one names a plan other than this body's.
            var noted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tok in _narrative)
                if (MatchPlanNoun(tok) is { } pn && pn.Plan != _plan && noted.Add(pn.Noun.Noun))
                    D.Notes.Add($"narrative '{pn.Noun.Noun}' never chooses a plan");
        }

        /// <summary>Negation (spec 2.10 step 5): removes the base body's bones and parts tagged with the module,
        /// every descendant of a removed bone, and every part and socket riding or following one. Returns the
        /// final (post-mirror) ids in body order.</summary>
        private (string[] Bones, string[] Parts) RemoveTagged(string module)
        {
            var tagged = _bones.Where(b => (b.Spec.Def.Module ?? b.Module) == module).Select(b => b.Spec.Def.Id);
            var gone = WithDescendants(tagged);
            var boneIds = new List<string>();
            foreach (var b in _bones.Where(b => gone.Contains(b.Spec.Def.Id)))
            {
                boneIds.Add(b.Spec.Def.Id);
                if (b.Spec.Mirror) boneIds.Add(BodyRules.MirrorId(b.Spec.Def.Id));
            }
            var partIds = new List<string>();
            foreach (var p in _parts.Where(p => (p.Spec.Module ?? p.Module) == module || Rides(p.Spec, gone)))
            {
                partIds.Add(p.Spec.Id);
                if (p.Spec.Mirror && !p.SuppressTwin) partIds.Add(BodyRules.MirrorId(p.Spec.Id));
            }
            _bones.RemoveAll(b => gone.Contains(b.Spec.Def.Id));
            _parts.RemoveAll(p => (p.Spec.Module ?? p.Module) == module || Rides(p.Spec, gone));
            foreach (var s in _sockets.Where(kv => SocketOn(kv.Value.Spec, gone)).Select(kv => kv.Key).ToList())
            {
                _sockets.Remove(s);
                _r.Provenance.Add($"socket {BodySockets.Name(s)} removed with {module}");
            }
            _applied.Remove(module);
            return (boneIds.ToArray(), partIds.ToArray());
        }

        // ---- finishing (spec 2.10 step 6, 4.1) ------------------------------------------------------------

        private BodyRecipe Finish()
        {
            var r = _r;
            r.EnemyId = _def.EnemyId;
            r.Plan = _plan;
            r.Stance = _stance;
            r.Category = _def.Category;
            r.Tier = _def.Tier;
            r.VisualSize = (float)_def.VisualSize;
            r.HurtboxRadius = (float)_def.HurtboxRadius;
            r.Units = _units;
            // Spec 2.1 / 9.1 Fit: Unit is (row.fit ?? plan.fit) x VS in float, the computation the test repeats.
            r.Unit = _fit * r.VisualSize;
            r.Idle = _idle;
            r.Death = _death;
            r.BodySwatch = _bodySwatch;
            D.Plan = _plan;
            D.Stance = _stance;
            r.Provenance.Add($"units {_units} fit {_fit.ToString("R", CultureInfo.InvariantCulture)} -> Unit {r.Unit.ToString("R", CultureInfo.InvariantCulture)}");

            // Archetype first: the scatter generators read its tilt jitter (spec 3.6, 2.10 step 6).
            r.Archetype = ResolveArchetype();

            // Bones as they stand before any proportion change.
            var bones = RealizeBones();
            CheckUnique(bones.Select(b => b.Id), "bone");
            var boneById = bones.ToDictionary(b => b.Id, StringComparer.Ordinal);
            Dictionary<string, BodyGeometry.BoneSpline>? preSplines = null;
            Vector3 PointOnBone(string id, float s)
            {
                preSplines ??= new Dictionary<string, BodyGeometry.BoneSpline>(StringComparer.Ordinal);
                if (!preSplines.TryGetValue(id, out var sp))
                {
                    var b = boneById[id];
                    preSplines[id] = sp = new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef);
                }
                return sp.PointAt(s);
            }

            // Parts: authored ones converted now (their twins placed right after), generators kept for later.
            var slots = new List<Slot>();
            foreach (var item in _parts)
            {
                if (item.Spec is GenSpec)
                {
                    slots.Add(new Slot { Gen = item });
                    continue;
                }
                var def = ConvertPart(item, id => boneById.GetValueOrDefault(id), PointOnBone);
                slots.Add(new Slot { Def = def });
                if (item.Spec.Mirror && !item.SuppressTwin) slots.Add(new Slot { Def = BodyRules.Mirror(def) });
            }

            // Structure key inputs, BEFORE generator expansion (spec 4.2, 9.1): seed-free by construction.
            var roles = bones.GroupBy(b => b.Role).ToDictionary(g => g.Key, g => g.Count());
            var kinds = slots.Where(s => s.Def is not null).GroupBy(s => s.Def!.Kind).ToDictionary(g => g.Key, g => g.Count());
            var gens = new List<string>();
            foreach (var s in slots.Where(s => s.Gen is not null))
            {
                var g = (GenSpec)s.Gen!.Spec;
                var range = s.Gen.Count ?? g.Count;
                var text = $"{g.Gen}@{range.Lo.ToString(CultureInfo.InvariantCulture)}-{range.Hi.ToString(CultureInfo.InvariantCulture)}";
                gens.Add(text);
                if (g.Mirror && !s.Gen.SuppressTwin) gens.Add(text);
            }
            var mods = new SortedSet<string>(_applied, StringComparer.Ordinal);
            foreach (var b in bones) if (b.Module is { } bm) mods.Add(bm);
            foreach (var p in _parts) if ((p.Spec.Module ?? p.Module) is { } pm) mods.Add(pm);

            // Proportion (spec 4.1) and scaleBones, applied to bones and carried to what rides them.
            var parts = slots;
            ApplyScaleBones(bones, parts);
            if (_route != 1 && _tierDelta != 0) ApplyTierProportion(bones, parts);
            ApplyThickness(bones, parts);

            // Generators, expanded against the final bones (spec 3.6), thinned to the joint budget on derived
            // routes (spec 2.4 countPerTier); an authored row over budget is a MISS.
            var (finalBones, finalParts, groups, genKinds) = ExpandAll(bones, parts);

            // PieceHash of every FINAL (post-mirror) id (spec 2.2), then the skirt caps (spec 2.4 caps).
            finalParts = finalParts.Select(p => p with { PieceHash = StableSeed.Hash01($"{_def.EnemyId}:{p.Id}") }).ToList();
            finalParts = ClampSkirts(finalParts, finalBones);

            r.Bones = finalBones.ToArray();
            r.Parts = finalParts.ToArray();
            r.JoinGroups = groups;
            r.GeneratorKinds = genKinds;

            // Sockets, bound on the final geometry; the plan's required sockets on every route (step 6).
            var byIdFinal = finalBones.ToDictionary(b => b.Id, StringComparer.Ordinal);
            r.Sockets = _sockets.Select(kv => Bind(kv.Key, kv.Value, finalBones, byIdFinal)).ToArray();
            foreach (var req in _planDef.Required.Sockets)
                if (!r.Sockets.Any(s => s.Socket == req))
                    throw new MissException($"required socket {BodySockets.Name(req)} missing");

            r.Palette = BuildPalette();
            Validate(r);

            r.Gait = BuildGait(r.Bones);

            // Spec 4.1 / 2.10 step 6: TierGlow is 0 on species rows, tierGlow[T-1] on routes 3 and 4, and the
            // delta against the template member's tier on route 2. It is applied at runtime only (5.12).
            var glow = _cfg.Shading.TierGlow;
            float Glow(long t) => t >= 1 && t <= glow.Length ? glow[t - 1] : throw new MissException($"shading.tierGlow has no entry for tier {t}");
            r.TierGlow = _route switch
            {
                1 => 0f,
                2 => Glow(_def.Tier) - Glow(_memberTier),
                _ => Glow(_def.Tier),
            };
            // Rim (decision 4): routes 1 and 2 bake the row's rim + TierGlow, clamped to [0, 1]; otherwise NaN,
            // and the mesher applies 3.7's dominant-swatch rule.
            r.Rim = _rowRim is { } rim ? Math.Clamp(rim + r.TierGlow, 0f, 1f) : float.NaN;

            r.Symmetric = IsSymmetric(r.Bones, r.Parts, out var asym);
            r.Provenance.Add(r.Symmetric ? "symmetric true" : $"symmetric false ({asym})");

            var flame = _parts.Any(p => PartUsesFlame(p.Spec, r.Palette));
            r.StructureKey = StructureKeyOf(_plan, _stance, r.Gait.Kind, roles, kinds, gens, mods, r.Sockets.Select(s => s.Socket), flame);

            r.Sentence = D.ToSentence();
            r.Hash = r.ComputeHash();
            return r;
        }

        private static void CheckUnique(IEnumerable<string> ids, string what)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in ids)
                if (!seen.Add(id)) throw new MissException($"duplicate {what} id '{id}'");
        }

        /// <summary>The structure key's flame bit: any authored part, region or template part on a Flame swatch
        /// (<see cref="BodyRules.SwatchKeys"/> is the one enumeration of those keys).</summary>
        private static bool PartUsesFlame(PartSpec p, IReadOnlyDictionary<string, SwatchDef> palette)
            => BodyRules.SwatchKeys(p).Any(k => palette.TryGetValue(k, out var s) && s.Mat == MatClass.Flame);

        private string ResolveArchetype()
        {
            if (_catRow is null)
            {
                // Route 1 only (see _catRow). The archetype feeds nothing but the scatter tilt jitter (3.6), and a
                // scatter reading a missing tierModulation.archetype row is already a counted notice there.
                _r.Provenance.Add($"archetype none (category '{_def.Category}' has no body row; species row)");
                return "";
            }
            var a = _cat.Archetype;
            if (!a.Element)
            {
                _r.Provenance.Add($"archetype {a.Name} (category {_def.Category})");
                return a.Name ?? "";
            }
            // The element form takes the leaning element row's archetype on routes 2 to 4 and its fallback when
            // nothing leans or on route 1, where step 5 does not run (spec 2.10 step 6).
            if (_route != 1 && _element is { } el && el.Row.Archetype.Length > 0)
            {
                _r.Provenance.Add($"archetype {el.Row.Archetype} (element {el.Key})");
                return el.Row.Archetype;
            }
            _r.Provenance.Add($"archetype {a.Fallback} (fallback: {(_route == 1 ? "species row" : "no element")})");
            return a.Fallback ?? "";
        }

        // ---- part conversion and proportion ---------------------------------------------------------------

        private PartDef ConvertPart(PartItem item, Func<string, BoneDef?> boneById, Func<string, float, Vector3> pointOnBone)
        {
            var spec = item.Spec;
            // A module part's rides defaults to the anchor joint, and "@anchor" is that joint (spec 2.4 modules).
            if (item.Module is not null && (spec.Rides == "@anchor" || (spec.Rides is null && spec is not LoftSpec { Bone: not null })))
            {
                spec = Clone(spec);
                spec.Rides = item.AnchorJoint ?? BodyRules.RootJoint;
            }
            var def = BodyRules.ToDef(spec, boneById, pointOnBone);
            var o = item.Offset;
            if (o != Vector3.Zero)
            {
                def = def switch
                {
                    LoftDef l => l with { Ctrl = l.Ctrl.Select(c => c + o).ToArray() },
                    // A {bone, s} centre is already on the (offset) bone; only a literal centre is module-relative.
                    BlobDef b when spec is BlobSpec { CenterOn: null } => b with { Center = b.Center + o },
                    BlobDef b => b,
                    SlabDef s => s with { Center = s.Center + o },
                    FacetDef f => f with { Center = f.Center + o },
                    MembraneDef m => m with { Spars = m.Spars.Select(sp => sp.Select(c => c + o).ToArray()).ToArray() },
                    _ => def,
                };
            }
            if (item.Scale != 1f) def = ScaleModulePart(def, spec, item);
            if (def.Module is null && item.Module is not null) def = def with { Module = item.Module };
            return def;
        }

        /// <summary>
        /// A module part under its size lever (ModuleDef.PlanScale). Its points are anchor-relative (2.4), so it is
        /// scaled about Offset, the anchor point (whose off ApplyModule already scaled, so the part ends at
        /// base + (off + point) x k about the point the module hangs from): every point toward it and every size by
        /// k, the same ScaleAbout the head proportion uses. Two forms keep their place and scale their size only: a blob centred on a bone
        /// ({bone, s}), whose centre the (already scaled) bone carries, and a loft along a bone, which has no points
        /// of its own. A module with no anchor point (PartItem.ScaleInPlace: anchor "none" or a polyline) has its parts
        /// in body coordinates with nothing to scale toward, so they scale about their own root (<see cref="RootOf"/>).
        /// </summary>
        private static PartDef ScaleModulePart(PartDef def, PartSpec spec, PartItem item)
        {
            var k = item.Scale;
            if (def is BlobDef b && spec is BlobSpec { CenterOn: not null }) return b with { Radii = b.Radii * k };
            return ScaleAbout(def, item.ScaleInPlace ? RootOf(def) : item.Offset, k);
        }

        /// <summary>A part's own root, the point a host-placed element grows from: a loft's first control point,
        /// a membrane's first spar root, else the centre.</summary>
        private static Vector3 RootOf(PartDef p) => p switch
        {
            LoftDef { Ctrl.Length: > 0 } l => l.Ctrl[0],
            BlobDef b => b.Center,
            SlabDef s => s.Center,
            FacetDef f => f.Center,
            MembraneDef { Spars.Length: > 0 } m when m.Spars[0].Length > 0 => m.Spars[0][0],
            _ => Vector3.Zero,
        };

        private static PartDef Translate(PartDef p, Vector3 t) => p switch
        {
            LoftDef l => l.Ctrl.Length == 0 ? l : l with { Ctrl = l.Ctrl.Select(c => c + t).ToArray() },
            BlobDef b => b with { Center = b.Center + t },
            SlabDef s => s with { Center = s.Center + t },
            FacetDef f => f with { Center = f.Center + t },
            MembraneDef m => m with { Spars = m.Spars.Select(sp => sp.Select(c => c + t).ToArray()).ToArray() },
            _ => p,
        };

        /// <summary>Scales a part about <paramref name="pivot"/> by <paramref name="k"/>: every point and every
        /// size (head proportion, spec 4.1).</summary>
        private static PartDef ScaleAbout(PartDef p, Vector3 pivot, float k)
        {
            Vector3 P(Vector3 v) => pivot + (v - pivot) * k;
            return p switch
            {
                LoftDef l => l with
                {
                    Ctrl = l.Ctrl.Select(P).ToArray(),
                    Prof = l.Prof.Select(x => new ProfileKey(x.S, x.A * k, x.B * k)).ToArray(),
                    Sag = l.Sag.Select(x => new SagKey(x.S, x.Off * k)).ToArray(),
                },
                BlobDef b => b with { Center = P(b.Center), Radii = b.Radii * k },
                SlabDef s => s with { Center = P(s.Center), Half = s.Half * k, Bevel = s.Bevel * k },
                FacetDef f => f with { Center = P(f.Center), Radius = f.Radius * k, HalfDepth = f.HalfDepth * k, TipTop = f.TipTop * k, TipBottom = f.TipBottom * k },
                MembraneDef m => m with { Spars = m.Spars.Select(sp => sp.Select(P).ToArray()).ToArray(), Thickness = m.Thickness * k },
                _ => p,
            };
        }

        /// <summary>
        /// A module generator's output under its size lever (ModuleDef.PlanScale). A radial ring and a clump on
        /// anchor-relative points are the module's own geometry: every bone and part they emit is scaled about the
        /// anchor point (<paramref name="pivot"/>, the context offset the expansion placed them from), so the ring's
        /// radius, its elements and their template bones shrink together. A scatter and tines sit on a host surface
        /// and a clump on the module's polyline sits on the body's own points: those elements keep their place and
        /// scale about their own root (RootOf), so a smaller stud is still on the torso. Such an element that also
        /// emitted bones has no one root its bones and parts share, so that combination is a MISS, never a guess
        /// (no shipped module has it).
        /// </summary>
        private static BodyGeometry.GenResult ScaleExpanded(GenSpec g, PartItem item, Vector3 pivot, BodyGeometry.GenResult res)
        {
            var k = item.Scale;
            var inPlace = g is ScatterSpec or TinesSpec || g is ClumpSpec { AnchorFromModule: true } || item.ScaleInPlace;
            var outRes = new BodyGeometry.GenResult { Notices = res.Notices };
            if (inPlace)
            {
                if (res.Bones.Count > 0)
                    throw new MissException($"module '{item.Module}' generator '{g.Id}' places elements on a host or polyline and emits bones; its scale lever has no common root to scale them about");
                foreach (var p in res.Parts) outRes.Parts.Add(ScaleAbout(p, RootOf(p), k));
                return outRes;
            }
            foreach (var b in res.Bones)
                outRes.Bones.Add(b with { Ctrl = b.Ctrl.Select(c => pivot + (c - pivot) * k).ToArray(), Foot = b.Foot is { } f ? pivot + (f - pivot) * k : null });
            foreach (var p in res.Parts) outRes.Parts.Add(ScaleAbout(p, pivot, k));
            return outRes;
        }

        private static string? RiddenBone(PartDef p)
            => p.Rides is { } j && BodyRules.TryParseJoint(j, out var b, out _) ? b : null;

        private void AddShift(string joint, Vector3 t)
            => _shift[joint] = _shift.GetValueOrDefault(joint) + t;

        /// <summary>Rigidly moves a bone and everything hanging off it: its ctrl and foot, its descendants, the
        /// parts riding any of their joints, and the running joint shifts that generators and at-sockets read.</summary>
        private void TranslateSubtree(List<BoneDef> bones, List<Slot> parts, string boneId, Vector3 t)
        {
            if (t == Vector3.Zero) return;
            var i = bones.FindIndex(b => b.Id == boneId);
            if (i < 0) return;
            var b = bones[i];
            bones[i] = b with { Ctrl = b.Ctrl.Select(c => c + t).ToArray(), Foot = b.Foot is { } f ? f + t : null };
            foreach (var j in b.Joints) AddShift(BodyRules.JointId(b.Id, j), t);
            foreach (var s in parts)
                if (s.Def is { } d && RiddenBone(d) == boneId) s.Def = Translate(d, t);
            foreach (var child in bones.Where(c => c.Parent == boneId).Select(c => c.Id).ToList())
                TranslateSubtree(bones, parts, child, t);
        }

        /// <summary>Maps a bone's points (ctrl and foot) and carries each joint's displacement to the parts that
        /// ride it and to the child bones hung at it (decision 5: the resolver bakes lengths into Ctrl).</summary>
        private void MapBone(List<BoneDef> bones, List<Slot> parts, int index, Func<Vector3, Vector3> map, float lenScale)
        {
            var b = bones[index];
            var ctrl = b.Ctrl.Select(map).ToArray();
            var delta = ctrl.Select((c, k) => c - b.Ctrl[k]).ToArray();
            bones[index] = b with { Ctrl = ctrl, Foot = b.Foot is { } f ? map(f) : null, ScaleLen = b.ScaleLen * lenScale };
            foreach (var j in b.Joints) AddShift(BodyRules.JointId(b.Id, j), delta[j]);
            foreach (var s in parts)
            {
                if (s.Def is not { } d || d.Rides is not { } rj) continue;
                if (BodyRules.TryParseJoint(rj, out var rb, out var ci) && rb == b.Id && ci >= 0 && ci < delta.Length)
                    s.Def = Translate(d, delta[ci]);
            }
            foreach (var child in bones.Where(c => c.Parent == b.Id).Select(c => (c.Id, c.ParentJoint)).ToList())
                if (child.ParentJoint >= 0 && child.ParentJoint < delta.Length)
                    TranslateSubtree(bones, parts, child.Id, delta[child.ParentJoint]);
        }

        private void ApplyScaleBones(List<BoneDef> bones, List<Slot> parts)
        {
            foreach (var (id, k, src) in _scale)
            {
                var i = bones.FindIndex(b => b.Id == id);
                if (i < 0) { Notice($"[body] {src} scaleBones names '{id}', which this body does not have"); continue; }
                var c0 = bones[i].Ctrl[0];
                MapBone(bones, parts, i, p => c0 + (p - c0) * k, k);
                _r.Provenance.Add($"scaleBones {id} x{k.ToString("0.###", CultureInfo.InvariantCulture)} ({src})");
            }
        }

        private void ApplyTierProportion(List<BoneDef> bones, List<Slot> parts)
        {
            var tm = _cfg.TierModulation;
            var dt = (float)_tierDelta;
            // Head parts scaled about the head joint by (1 + headRatioPerTier x dT), i.e. 1 - 0.05 dT (spec 4.1).
            var head = 1f + tm.HeadRatioPerTier * dt;
            foreach (var hb in bones.Where(b => b.Role == BoneRole.Head).Select(b => b.Id).ToList())
            {
                var hi = bones.FindIndex(b => b.Id == hb);
                var h = bones[hi];
                var pivot = h.Ctrl[h.Joints.Length > 0 ? h.Joints[0] : 0];
                var subtree = new HashSet<string>(StringComparer.Ordinal) { hb };
                bool grew;
                do
                {
                    grew = false;
                    foreach (var c in bones) if (c.Parent is { } p && subtree.Contains(p)) grew |= subtree.Add(c.Id);
                } while (grew);
                for (var i = 0; i < bones.Count; i++)
                {
                    if (!subtree.Contains(bones[i].Id)) continue;
                    var b = bones[i];
                    var ctrl = b.Ctrl.Select(c => pivot + (c - pivot) * head).ToArray();
                    foreach (var j in b.Joints) AddShift(BodyRules.JointId(b.Id, j), ctrl[j] - b.Ctrl[j]);
                    bones[i] = b with { Ctrl = ctrl, Foot = b.Foot is { } f ? pivot + (f - pivot) * head : null };
                }
                foreach (var s in parts)
                    if (s.Def is { } d && ((RiddenBone(d) is { } rb && subtree.Contains(rb)) || (d.Bone is { } fb && subtree.Contains(fb))))
                        s.Def = ScaleAbout(d, pivot, head);
            }
            // Leg bone lateral z x (1 + stanceWidthPerTier x dT) (spec 4.1).
            var width = 1f + tm.StanceWidthPerTier * dt;
            for (var i = 0; i < bones.Count; i++)
                if (BodyRules.IsLegRole(bones[i].Role))
                    MapBone(bones, parts, i, p => new Vector3(p.X, p.Y, p.Z * width), 1f);
            _r.Provenance.Add($"tier proportion dT={_tierDelta}: head x{head.ToString("0.###", CultureInfo.InvariantCulture)}, leg z x{width.ToString("0.###", CultureInfo.InvariantCulture)}");
        }

        /// <summary>Profile thickness: the stance's per-role multipliers (plan defaults only, App. A) and, on
        /// derived routes, the limb thickness per tier (legs and arms, spec 4.1).</summary>
        private void ApplyThickness(List<BoneDef> bones, List<Slot> parts)
        {
            var roleOf = bones.ToDictionary(b => b.Id, b => b.Role, StringComparer.Ordinal);
            var limb = _route != 1 ? 1f + _cfg.TierModulation.LimbThicknessPerTier * _tierDelta : 1f;
            foreach (var s in parts)
            {
                if (s.Def is not LoftDef { Bone: { } bone } l || !roleOf.TryGetValue(bone, out var role)) continue;
                var k = _thickness.GetValueOrDefault(role, 1f);
                if (BodyRules.IsLegRole(role) || role == BoneRole.Arm) k *= limb;
                if (k != 1f) s.Def = l with { Prof = l.Prof.Select(x => new ProfileKey(x.S, x.A * k, x.B * k)).ToArray() };
            }
        }

        // ---- generators -------------------------------------------------------------------------------------

        // Spec 2.4 countPerTier: "generators whose template carries bones" are exempt. Radial and scatter both
        // own a GenTemplate that may carry bones (BodyConfig.GenTemplate), so both are asked, not radial alone.
        private static bool BoneBearing(GenSpec g) => g switch
        {
            RadialSpec r => r.Template.Bones.Count > 0,
            ScatterSpec s => s.Template.Bones.Count > 0,
            _ => false,
        };

        private int PickCount(PartItem item)
        {
            var g = (GenSpec)item.Spec;
            if (g is TinesSpec t) return t.At.Length;
            var (lo, hi) = item.Count ?? g.Count;
            var n = lo == hi ? lo : new StableSeed($"{_def.EnemyId}:{g.Id}:count").Int(lo, hi);
            // countPerTier (spec 2.4, 4.1): derived routes only, bone-bearing templates exempt, clamped to the
            // declared upper bound x 1.5. A generator never falls below one copy on a negative template delta
            // (reported as spec errata: 4.1 lets the factor go below zero at dT = -3).
            if (_route != 1 && _tierDelta != 0 && !BoneBearing(g))
            {
                var scaled = n * (1f + _cfg.TierModulation.CountPerTier * _tierDelta);
                var cap = (int)MathF.Floor(hi * 1.5f);
                n = Math.Clamp((int)MathF.Floor(scaled + 0.5f), Math.Min(1, n), Math.Max(cap, 0));
            }
            return n;
        }

        private (List<BoneDef> Bones, List<PartDef> Parts, JoinGroup[] Groups, IReadOnlyDictionary<string, BodyGenKind> Kinds)
            ExpandAll(List<BoneDef> bones, List<Slot> slots)
        {
            var genSlots = slots.Where(s => s.Gen is not null).ToList();
            var kinds = new Dictionary<string, BodyGenKind>(StringComparer.Ordinal);
            if (genSlots.Count == 0)
            {
                var plain = slots.Select(s => s.Def!).ToList();
                CheckBudget(bones);
                return (bones, plain, Array.Empty<JoinGroup>(), kinds);
            }

            var counts = genSlots.ToDictionary(s => s, s => PickCount(s.Gen!));
            var splines = bones.ToDictionary(b => b.Id, b => new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef), StringComparer.Ordinal);
            var authored = slots.Where(s => s.Def is not null).Select(s => s.Def!).GroupBy(d => d.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var hosts = new Dictionary<string, BodyGeometry.Shape>(StringComparer.Ordinal);
            BodyGeometry.Shape? Host(string id)
            {
                if (hosts.TryGetValue(id, out var h)) return h;
                if (!authored.TryGetValue(id, out var d)) return null;
                // Hosts are baked at cell 0, the finest spacing spec 3.2 allows: the resolver has no grid.
                return hosts[id] = BodyGeometry.Bake(d, splines, 0f, d.Fuse == Fuse.Detail);
            }
            var joints = new List<(string, Vector3)> { (BodyRules.RootJoint, Vector3.Zero) };
            foreach (var b in bones) foreach (var j in b.Joints) joints.Add((BodyRules.JointId(b.Id, j), b.Ctrl[j]));
            var tilt = _cfg.TierModulation.Archetype.TryGetValue(_r.Archetype, out var ap) ? ap.RotJitterDeg : (0f, 0f);
            if (!_cfg.TierModulation.Archetype.ContainsKey(_r.Archetype) && genSlots.Any(s => s.Gen!.Spec is ScatterSpec))
                Notice($"[body] tierModulation.archetype has no row '{_r.Archetype}': scatter tilt jitter 0");

            while (true)
            {
                var outBones = new List<BoneDef>(bones);
                var outParts = new List<PartDef>();
                var groups = new List<(string Name, float K, List<string> Parts)>();
                kinds.Clear();
                foreach (var s in slots)
                {
                    if (s.Def is { } d) { outParts.Add(d); continue; }
                    var item = s.Gen!;
                    var g = (GenSpec)item.Spec;
                    var ridden = g.Rides == "@anchor" ? item.AnchorJoint : g.Rides;
                    var ctx = new BodyGeometry.GenContext
                    {
                        EnemyId = _def.EnemyId,
                        Bones = splines,
                        Host = Host,
                        Joints = joints,
                        // The module anchor, plus whatever a proportion change moved the ridden joint by, so a
                        // generator authored in rest coordinates stays on the bone it rides.
                        Offset = item.Offset + (ridden is not null ? _shift.GetValueOrDefault(ridden) : Vector3.Zero),
                        AnchorJoint = item.AnchorJoint,
                        AnchorPolyline = item.Polyline,
                        ScatterTiltDeg = tilt,
                    };
                    var res = BodyGeometry.Expand(g, counts[s], ctx);
                    foreach (var n in res.Notices) Notice(n);
                    if (item.Scale != 1f) res = ScaleExpanded(g, item, ctx.Offset, res);
                    var tag = g.Module ?? item.Module;
                    var mirror = g.Mirror && !item.SuppressTwin;
                    kinds[g.Id] = g.Gen;
                    if (mirror) kinds[BodyRules.MirrorId(g.Id)] = g.Gen;
                    foreach (var b in res.Bones)
                    {
                        var bb = b.Module is null && tag is not null ? b with { Module = tag } : b;
                        outBones.Add(bb);
                        if (mirror) outBones.Add(BodyRules.Mirror(bb));
                    }
                    var emitted = new List<string>();
                    foreach (var p in res.Parts)
                    {
                        var pp = p.Module is null && tag is not null ? p with { Module = tag } : p;
                        outParts.Add(pp);
                        emitted.Add(pp.Id);
                        if (mirror)
                        {
                            var tw = BodyRules.Mirror(pp);
                            outParts.Add(tw);
                            emitted.Add(tw.Id);
                        }
                    }
                    if (g is RadialSpec { Group: { } grp })
                    {
                        var at = groups.FindIndex(x => x.Name == grp.Name);
                        if (at < 0) groups.Add((grp.Name, grp.K, emitted));
                        else
                        {
                            if (groups[at].K != grp.K) Notice($"[body] join group '{grp.Name}' declared with two k values; the first ({groups[at].K}) is used");
                            groups[at].Parts.AddRange(emitted);
                        }
                    }
                }
                var sorted = ParentsFirst(outBones);
                var jointCount = 1 + sorted.Sum(b => b.Joints.Length);
                if (jointCount <= JointBudget)
                    return (sorted, outParts, groups.Select(x => new JoinGroup(x.Name, x.K, x.Parts.ToArray())).ToArray(), kinds);
                if (_route == 1) throw new MissException($"joint budget: {jointCount} joints > {JointBudget}");
                // Derived bodies are thinned from the end of the last bone-bearing generator (spec 2.4).
                var victim = genSlots.LastOrDefault(s => BoneBearing((GenSpec)s.Gen!.Spec) && counts[s] > 0)
                             ?? throw new MissException($"joint budget: {jointCount} joints > {JointBudget} with no bone-bearing generator to thin");
                counts[victim]--;
                Notice($"[body] joint budget: generator '{victim.Gen!.Spec.Id}' thinned to {counts[victim]} copies ({jointCount} joints > {JointBudget})");
            }
        }

        private void CheckBudget(List<BoneDef> bones)
        {
            var n = 1 + bones.Sum(b => b.Joints.Length);
            if (n > JointBudget)
                throw new MissException($"joint budget: {n} joints > {JointBudget}");
        }

        // ---- caps (spec 2.4 caps, D23) -----------------------------------------------------------------------

        private List<PartDef> ClampSkirts(List<PartDef> parts, List<BoneDef> bones)
        {
            if (!parts.Any(p => p.Skirt)) return parts;
            var capTiles = _cfg.Caps.SkirtHurtbox * _r.HurtboxRadius;
            var cap = capTiles / _r.Unit;                                 // plan units
            Dictionary<string, BodyGeometry.BoneSpline>? splines = null;
            var outList = new List<PartDef>(parts.Count);
            foreach (var p in parts)
            {
                if (!p.Skirt) { outList.Add(p); continue; }
                var (centre, radius, extent) = Horizontal(p, bones, ref splines);
                if (extent <= cap || radius <= 0f) { outList.Add(p); continue; }
                var k = Math.Max(0f, (cap - centre) / radius);
                var clamped = p switch
                {
                    BlobDef b => b with { Radii = new Vector3(b.Radii.X * k, b.Radii.Y, b.Radii.Z * k) },
                    SlabDef s => s with { Half = new Vector3(s.Half.X * k, s.Half.Y, s.Half.Z * k) },
                    FacetDef f => f with { Radius = f.Radius * k },
                    LoftDef l => l with { Prof = l.Prof.Select(x => new ProfileKey(x.S, x.A * k, x.B * k)).ToArray() },
                    MembraneDef m => m,
                    _ => p,
                };
                outList.Add(clamped);
                _r.Clamps.Add($"skirt {p.Id}: horizontal extent {(extent * _r.Unit).ToString("0.###", CultureInfo.InvariantCulture)} > {capTiles.ToString("0.###", CultureInfo.InvariantCulture)} tiles ({_cfg.Caps.SkirtHurtbox.ToString("0.##", CultureInfo.InvariantCulture)} x hurtbox), horizontal radii x{k.ToString("0.###", CultureInfo.InvariantCulture)}");
            }
            return outList;
        }

        /// <summary>A part's horizontal reach from the body origin, split into the centre's (which a radius clamp
        /// cannot change) and the radius's, plan units. Blob, slab and facet are analytic (rotated half-extents);
        /// a loft is measured on its baked bounds against its centreline.</summary>
        private (float Centre, float Radius, float Extent) Horizontal(PartDef p, List<BoneDef> bones, ref Dictionary<string, BodyGeometry.BoneSpline>? splines)
        {
            static float H(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);
            static Vector3 Half(Quaternion q, Vector3 half)
            {
                var basis = new Basis(q);
                var x = basis.Column0 * half.X; var y = basis.Column1 * half.Y; var z = basis.Column2 * half.Z;
                return new Vector3(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y), Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
            }
            (float, float, float) Of(Vector3 c, Vector3 half)
            {
                var hc = H(c);
                var hr = MathF.Max(half.X, half.Z);
                return (hc, hr, hc + hr);
            }
            switch (p)
            {
                case BlobDef b: return Of(b.Center, Half(b.Rot, b.Radii));
                case SlabDef s: return Of(s.Center, Half(s.Rot, s.Half + new Vector3(s.Bevel, s.Bevel, s.Bevel)));
                case FacetDef f: return Of(f.Center, Half(f.Rot, new Vector3(f.Radius, f.HalfDepth, f.Radius)));
                case LoftDef l:
                {
                    splines ??= bones.ToDictionary(b => b.Id, b => new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef), StringComparer.Ordinal);
                    var shape = BodyGeometry.Bake(l, splines, 0f, l.Fuse == Fuse.Detail);
                    var bb = shape.Bounds;
                    var corners = new[] { bb.Position, bb.End, new Vector3(bb.Position.X, 0, bb.End.Z), new Vector3(bb.End.X, 0, bb.Position.Z) };
                    var extent = corners.Max(H);
                    var line = l.Ctrl.Length > 0 ? l.Ctrl : bones.First(b => b.Id == l.Bone).Ctrl;
                    var centre = line.Max(H);
                    return (centre, Math.Max(0f, extent - centre), extent);
                }
                default: return (0f, 0f, 0f);
            }
        }

        // ---- sockets (spec 2.4 socket forms) ---------------------------------------------------------------

        private SocketBinding Bind(BodySocket socket, SocketItem item, List<BoneDef> bones, Dictionary<string, BoneDef>? byId)
        {
            byId ??= bones.GroupBy(b => b.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var s = item.Spec;
            var name = BodySockets.Name(socket);
            BoneDef BoneOf(string id) => byId.TryGetValue(id, out var b) ? b : throw new MissException($"socket {name} names unknown bone '{id}'");

            if (s.Tip)
            {
                // tip: the bone's last control point, riding its last joint.
                var b = BoneOf(s.Bone ?? throw new MissException($"socket {name} is a tip with no bone"));
                if (b.Joints.Length == 0) throw new MissException($"socket {name}: bone '{b.Id}' has no joints");
                return new SocketBinding(socket, BodyRules.JointId(b.Id, b.Joints[^1]), b.Ctrl[^1]);
            }
            var joint = s.Joint == "@anchor" ? item.AnchorJoint ?? BodyRules.RootJoint : s.Joint
                        ?? throw new MissException($"socket {name} names no joint");
            Vector3 pivot;
            BoneDef? jb = null;
            if (joint == BodyRules.RootJoint) pivot = Vector3.Zero;
            else if (BodyRules.TryParseJoint(joint, out var bid, out var ci) && byId.TryGetValue(bid, out jb) && jb.Joints.Contains(ci))
                pivot = jb.Ctrl[ci];
            else throw new MissException($"socket {name} names unknown joint '{joint}'");

            if (s.Foot)
            {
                var foot = jb?.Foot ?? throw new MissException($"socket {name}: joint '{joint}' is on no bone with a foot");
                return new SocketBinding(socket, joint, foot);
            }
            if (s.Bone is { } sb && s.S is { } sv)
            {
                var b = BoneOf(sb);
                var spline = new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef);
                return new SocketBinding(socket, joint, spline.PointAt(sv) + (s.Off ?? Vector3.Zero) * item.Scale);
            }
            if (s.At is { } at)
                // at is absolute (module-relative inside a module) and moves with its joint (spec 4.1 proportion). A
                // module socket's at and off are module geometry, so the module's size lever scales them (1 elsewhere).
                return new SocketBinding(socket, joint, at * item.Scale + item.Offset + _shift.GetValueOrDefault(joint));
            if (s.Off is { } off) return new SocketBinding(socket, joint, pivot + off * item.Scale);
            throw new MissException($"socket {name} has no position form (at, off, bone+s, foot or tip)");
        }

        // ---- validation -------------------------------------------------------------------------------------

        private void Validate(BodyRecipe r)
        {
            CheckUnique(r.Bones.Select(b => b.Id), "bone");
            CheckUnique(r.Parts.Select(p => p.Id), "part");
            var boneIds = new HashSet<string>(StringComparer.Ordinal);
            var joints = new HashSet<string>(StringComparer.Ordinal) { BodyRules.RootJoint };
            var hover = (_rowGait?.Kind ?? _planDef.Gait) == GaitKind.Hover;
            foreach (var b in r.Bones)
            {
                if (b.Ctrl.Length < 2) throw new MissException($"bone '{b.Id}' has {b.Ctrl.Length} control points (at least 2)");
                foreach (var j in b.Joints)
                    if (j < 0 || j >= b.Ctrl.Length) throw new MissException($"bone '{b.Id}' has joint {j} outside its {b.Ctrl.Length} control points");
                if (b.Parent is { } p)
                {
                    var parent = r.Bones.FirstOrDefault(x => x.Id == p) ?? throw new MissException($"bone '{b.Id}' names unknown parent '{p}'");
                    if (!parent.Joints.Contains(b.ParentJoint))
                        throw new MissException($"bone '{b.Id}' hangs at ctrl {b.ParentJoint} of '{p}', which is not one of its joints");
                }
                if (BodyRules.IsLegRole(b.Role))
                {
                    if (b.Joints.Length != 3) throw new MissException($"leg bone '{b.Id}' has {b.Joints.Length} joints (a leg has exactly 3)");
                    if (b.Foot is null && !hover) throw new MissException($"leg bone '{b.Id}' has no foot");
                }
                boneIds.Add(b.Id);
                foreach (var j in b.Joints) joints.Add(BodyRules.JointId(b.Id, j));
            }
            var partIds = new HashSet<string>(r.Parts.Select(p => p.Id), StringComparer.Ordinal);
            foreach (var p in r.Parts)
            {
                if (p.Rides is { } j && !joints.Contains(j)) throw new MissException($"part '{p.Id}' rides unknown joint '{j}'");
                if (p.Bone is { } b && !boneIds.Contains(b)) throw new MissException($"part '{p.Id}' follows unknown bone '{b}'");
                if (p.Rides is null && p.Bone is null) throw new MissException($"part '{p.Id}' neither rides a joint nor follows a bone");
                if (p.JoinPart is { } jp && !partIds.Contains(jp)) throw new MissException($"part '{p.Id}' joins unknown part '{jp}'");
                if (p.Op == PartOp.Subtract && p.JoinPart is null) throw new MissException($"subtract part '{p.Id}' names no part to carve (join is required)");
                foreach (var k in SwatchesOf(p))
                    if (!r.Palette.ContainsKey(k)) throw new MissException($"part '{p.Id}' names unknown swatch '{k}'");
            }
            foreach (var s in r.Sockets)
                if (!joints.Contains(s.Joint)) throw new MissException($"socket {BodySockets.Name(s.Socket)} rides unknown joint '{s.Joint}'");
            if (!r.Palette.ContainsKey(r.BodySwatch)) throw new MissException($"bodySwatch '{r.BodySwatch}' is not in the palette");
        }

        private static IEnumerable<string> SwatchesOf(PartDef p)
        {
            if (p.Swatch.Length > 0) yield return p.Swatch;
            foreach (var r in p.Regions)
            {
                if (r.Swatch.Length > 0) yield return r.Swatch;
                if (r.Stops is { } st) foreach (var s in st) if (s.Swatch.Length > 0) yield return s.Swatch;
            }
        }

        // ---- palette (spec 2.4 palette forms, 2.7, 4.3, D38) -------------------------------------------------

        private SwatchDef Literal(string key, Color srgb, MatClass mat, PaletteEntry? e, float emit)
        {
            _cfg.Shading.Materials.TryGetValue(mat, out var mp);
            mp ??= new MaterialParams();
            return new SwatchDef(key, srgb, mat, e?.Rough ?? mp.Rough, e?.Spec ?? mp.Spec, e?.Metal ?? mp.Metal, e?.Back ?? mp.Back, emit);
        }

        /// <summary>
        /// The =element colour in spec 4.3's order: the leaning element's hue; else the colour word's hex; else
        /// the role's own fallback; else the physical row's hue. Which one was used goes to Provenance (the
        /// sentence never prints it, so the pinned fixtures do not change).
        /// </summary>
        private Color ElementColour(string key, Color? fallback)
        {
            if (_element is { } el) { _r.Provenance.Add($"{key} = element {el.Key}"); return RowColor(el.Row); }
            if (_colour is { } cw) { _r.Provenance.Add($"{key} = colour word {cw.Word}"); return cw.Hex; }
            if (fallback is { } fb) { _r.Provenance.Add($"{key} = fallback"); return fb; }
            if (!_rows.TryGet("physical", out var phys)) throw new MissException($"{key} =element has no element, colour word, fallback or physical row");
            _r.Provenance.Add($"{key} = physical row");
            return RowColor(phys);
        }

        private Dictionary<string, SwatchDef> ResolveEntries(Dictionary<string, PaletteEntry> entries, string prefix, bool roles, string where)
        {
            var outMap = new Dictionary<string, SwatchDef>(StringComparer.Ordinal);
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            SwatchDef Get(string name)
            {
                if (outMap.TryGetValue(prefix + name, out var done)) return done;
                if (!entries.TryGetValue(name, out var e)) throw new MissException($"{where} alias names unknown entry '{name}'");
                if (!visiting.Add(name)) throw new MissException($"{where} alias cycle through '{name}'");
                var key = prefix + name;
                Color colour;
                MatClass mat;
                float emit;
                SwatchDef? aliasOf = null;
                if (e.Alias is { } alias)
                {
                    aliasOf = Get(alias);
                    var (h, s, v) = ToHsv(aliasOf.Srgb);
                    colour = FromHsv(h, s, Math.Min(1f, v * (e.Value ?? 1f)), aliasOf.Srgb.A);
                    mat = aliasOf.Mat;
                    emit = aliasOf.Emit;
                }
                else if (e.Element)
                {
                    colour = ElementColour(key, e.Fallback);
                    if (e.Desat is { } d)
                    {
                        var (h, s, v) = ToHsv(colour);
                        colour = FromHsv(h, s * (1f - d), v, 1f);
                    }
                    mat = e.Mat ?? (roles && name is "glow" or "flame" ? MatClass.Gloss : throw new MissException($"{where} element entry '{name}' has no mat"));
                    emit = e.Emit ?? 0f;
                }
                else
                {
                    colour = e.Hex ?? throw new MissException($"{where} entry '{name}' has no hex");
                    mat = e.Mat ?? throw new MissException($"{where} entry '{name}' has no mat");
                    emit = e.Emit ?? 0f;
                }
                SwatchDef sw;
                if (roles && name == "glow") sw = Literal(key, colour, MatClass.Gloss, null, 0.9f);        // fixed (spec 2.4, 2.7)
                else if (roles && name == "flame") sw = Literal(key, colour, MatClass.Flame, null, 1.0f);
                else if (aliasOf is not null) sw = aliasOf with { Key = key, Srgb = colour };
                else sw = Literal(key, colour, mat, e, emit);
                visiting.Remove(name);
                outMap[key] = sw;
                return sw;
            }
            foreach (var name in entries.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (name.Contains(':')) throw new MissException($"{where} key '{name}' contains ':' (D38)");
                Get(name);
            }
            return outMap;
        }

        private IReadOnlyDictionary<string, SwatchDef> BuildPalette()
        {
            var palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal);
            if (_route is 1 or 2)
                foreach (var (k, v) in ResolveEntries(_rowPalette, "", roles: false, $"{_rowPath}.palette")) palette[k] = v;

            if (_catRow is null)
            {
                // Route 1 with no category row: there are no role swatches to insert (2.10 step 6). A species row
                // that references one anyway (a module part or a module palette edit binds to the definition's own
                // category, D38) is a MISS here or in Validate's swatch check, never a guessed colour.
                if (_paletteEdits.Count > 0)
                    throw new MissException($"module {_paletteEdits[0].Module} edits role '{_paletteEdits[0].Role}', but category '{_def.Category}' has no body row");
                _r.Provenance.Add($"roles none (category '{_def.Category}' has no body row; the species row references no role)");
                return palette;
            }
            foreach (var role in PaletteRoles)
                if (!_cat.Palette.ContainsKey(role)) throw new MissException($"category '{_def.Category}' palette lacks role '{role}'");
            foreach (var (k, v) in ResolveEntries(_cat.Palette, RolePrefix, roles: true, $"category {_def.Category}.palette")) palette[k] = v;

            // Module palette edits change role swatches only (D38), field by field.
            foreach (var (role, e, module) in _paletteEdits)
            {
                var key = RolePrefix + role;
                var s = palette[key];
                var fixedMat = role is "glow" or "flame";
                palette[key] = s with
                {
                    Srgb = e.Hex ?? s.Srgb,
                    Mat = fixedMat ? s.Mat : e.Mat ?? s.Mat,
                    Emit = fixedMat ? s.Emit : e.Emit ?? s.Emit,
                    Rough = e.Rough ?? s.Rough,
                    Spec = e.Spec ?? s.Spec,
                    Metal = e.Metal ?? s.Metal,
                    Back = e.Back ?? s.Back,
                };
                _r.Provenance.Add($"palette {key} edited by module {module}");
            }

            if (_route == 1) return palette;

            // Spec 4.3, derived routes: element lean, then the colour word, then the hue jitter.
            if (_element is { } el)
            {
                var (he, se, _) = ToHsv(RowColor(el.Row));
                foreach (var k in palette.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
                {
                    var s = palette[k];
                    var (h, sat, v) = ToHsv(s.Srgb);
                    Color c;
                    if (s.Emit > 0f || s.Mat == MatClass.Flame)
                        c = FromHsv(he, se, v, s.Srgb.A);             // emissive and Flame: the element hue at their own value
                    else if (sat < _cfg.Shading.LeanMinSaturation)
                    {
                        // Spec 4.3 as amended by the owner (review flg-frost-lean): a near-grey swatch has no hue worth
                        // keeping, so it TAKES the element hue instead of rotating 35% toward it, and only then gets the
                        // saturation floor. WHY: the hue of a swatch with S ~0.1 is noise, and two such swatches that sit
                        // ~180 deg from the element (wolf_dire's warm greys: body h22, mane h20, legs h264 against frost
                        // h201) took the shortest arc in OPPOSITE directions (+179 vs -181), so one turned olive and the
                        // other pink once the floor raised S to 0.30 - F1 frost_wolf read green-and-pink, not icy. The
                        // threshold is the one lean predicate's (shading.leanMinSaturation, BodyResolver.Leans): the same
                        // number already says "below this a hue does not count", there for an element row, here for a
                        // swatch. A saturated swatch keeps 4.3's 35% rotation, so a two-tone coat stays two-tone.
                        c = FromHsv(he, Math.Max(sat, 0.5f * se), v, s.Srgb.A);
                    }
                    else
                    {
                        var diff = he - h;
                        diff -= MathF.Round(diff);                   // shortest angular difference, in turns
                        c = FromHsv(h + 0.35f * diff, Math.Max(sat, 0.5f * se), v, s.Srgb.A);
                    }
                    palette[k] = s with { Srgb = c };
                }
                _r.Provenance.Add($"palette leans toward element {el.Key}");
            }
            if (_colour is { } cw)
            {
                if (!palette.TryGetValue(_bodySwatch, out var body)) throw new MissException($"bodySwatch '{_bodySwatch}' is not in the palette");
                palette[_bodySwatch] = body with { Srgb = body.Srgb.Lerp(cw.Hex, 0.5f) };
                _r.Provenance.Add($"{_bodySwatch} lerped 0.5 toward colour {cw.Word}");
            }
            // One jitter per body (one StableSeed(EnemyId + ":hue") draw), so the palette shifts as a whole and
            // its roles keep their relationships (reported as spec errata: 4.3 does not say per swatch or per body).
            var jitter = new StableSeed(_def.EnemyId + ":hue").Range(-8f, 8f) / 360f;
            foreach (var k in palette.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
            {
                var s = palette[k];
                if (s.Emit > 0f || s.Mat == MatClass.Flame) continue;
                var (h, sat, v) = ToHsv(s.Srgb);
                palette[k] = s with { Srgb = FromHsv(h + jitter, sat, v, s.Srgb.A) };
            }
            _r.Provenance.Add($"hue jitter {(jitter * 360f).ToString("0.##", CultureInfo.InvariantCulture)} deg");
            return palette;
        }

        // ---- gait (spec 2.5, decision 25) ---------------------------------------------------------------------

        private GaitSpec BuildGait(BoneDef[] bones)
        {
            var kind = _rowGait?.Kind ?? _planDef.Gait;
            if (kind == GaitKind.None) return new BodyRecipe().Gait;
            var table = _cfg.Animation.Gaits.GetValueOrDefault(kind) ?? new GaitTable();
            var row = _rowGait;
            if (row is not null)
            {
                // Decision 15: GaitSpec carries seven fields; any other override has nowhere to go and says so.
                var extra = new (string Key, bool Set)[]
                {
                    ("walkBelow", row.WalkBelow.HasValue), ("trotAbove", row.TrotAbove.HasValue), ("armSwingDeg", row.ArmSwingDeg.HasValue),
                    ("pelvisRollDeg", row.PelvisRollDeg.HasValue), ("every", row.Every.HasValue), ("height", row.Height.HasValue),
                    ("wavelength", row.Wavelength.HasValue), ("amplitudeDeg", row.AmplitudeDeg.HasValue), ("leanDegPerUnit", row.LeanDegPerUnit.HasValue),
                    ("leanMaxDeg", row.LeanMaxDeg.HasValue), ("dangleDeg", row.DangleDeg.HasValue), ("squash", row.Squash.HasValue), ("stretch", row.Stretch.HasValue),
                    ("wave", row.Wave.HasValue && kind != GaitKind.Multipod8),
                };
                foreach (var (k, set) in extra)
                    if (set) Notice($"[body] {_rowPath}.gait.{k} has no recipe field and is ignored");
            }
            float F(float? r, float? t) => r ?? t ?? 0f;
            var legs = bones.Where(b => BodyRules.IsLegRole(b.Role)).Select(b => b.Id).ToList();
            var legged = kind is GaitKind.Quad or GaitKind.Multipod6 or GaitKind.Multipod8 or GaitKind.Biped;
            var phases = new Dictionary<string, float>(StringComparer.Ordinal);
            var trot = new Dictionary<string, float>(StringComparer.Ordinal);
            if (kind == GaitKind.Multipod8)
            {
                // wave x legIndex, front right first, alternating sides (spec 2.6; decision 25).
                var wave = row?.Wave ?? table.Wave ?? throw new MissException("gait multipod8 has no wave");
                for (var i = 0; i < legs.Count; i++) phases[legs[i]] = wave * i;
            }
            else
            {
                Fill(phases, row?.Phases ?? table.Phases, legs, legged, "phases");
                if (kind == GaitKind.Quad) Fill(trot, row?.TrotPhases ?? table.TrotPhases, legs, legged, "trotPhases");
            }
            return new GaitSpec(kind, F(row?.Stride, table.Stride), F(row?.Duty, table.Duty), F(row?.Lift, table.Lift),
                                F(row?.TrotStride, table.TrotStride), F(row?.TrotDuty, table.TrotDuty),
                                new System.Collections.ObjectModel.ReadOnlyDictionary<string, float>(phases),
                                new System.Collections.ObjectModel.ReadOnlyDictionary<string, float>(trot));
        }

        private void Fill(Dictionary<string, float> into, Dictionary<string, float>? source, List<string> legs, bool legged, string what)
        {
            foreach (var leg in legs)
            {
                if (source is not null && source.TryGetValue(leg, out var v)) into[leg] = v;
                else if (legged) throw new MissException($"gait {what} has no entry for leg bone '{leg}'");
            }
            if (source is not null)
                foreach (var k in source.Keys.OrderBy(k => k, StringComparer.Ordinal))
                    if (!legs.Contains(k)) _r.Provenance.Add($"gait {what} entry '{k}' names no leg bone of this body");
        }
    }
}

/// <summary>The formatter half of <see cref="BodyDerivation"/> (spec 2.10 "The sentence"); the fields are in BodyRecipe.cs.</summary>
public sealed partial class BodyDerivation
{
    /// <summary>
    /// Joins the pieces with " \u00b7 " (a middle dot, as spec 2.10 prints them) in the spec's fixed order, omitting empty ones (spec 2.10): the route, the
    /// rejected families, each negation, the collected modules, the dropped ones, the element, the colour and
    /// the ignored colours, then the notes. A MISS prints "MISS &lt;reason&gt;" alone.
    /// </summary>
    public string ToSentence()
    {
        if (Route == "miss") return "MISS " + RouteReason;
        var pieces = new List<string> { RoutePiece() };
        pieces.AddRange(RejectedFamilies);
        foreach (var (module, source, bones, parts) in Removed)
        {
            var what = new List<string>();
            if (bones.Length > 0) what.Add("bones " + string.Join(", ", bones));
            if (parts.Length > 0) what.Add("parts " + string.Join(", ", parts));
            pieces.Add(what.Count > 0
                ? $"-{module} ({source}): {string.Join("; ", what)} removed"
                : $"-{module} ({source})");
        }

        // Piece 4, in collection order; consecutive modules with the same single source share one group
        // ("+pauldrons.slab, +bracers.slab (ladder T3)"). A merged source never groups.
        var added = Added.GroupBy(a => a.Module, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Source, StringComparer.Ordinal);
        var present = AlreadyPresent.GroupBy(a => a.Module, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Source, StringComparer.Ordinal);
        var order = Collected.Count > 0 ? Collected : Added.Select(a => a.Module).Concat(AlreadyPresent.Select(a => a.Module)).ToList();
        var group = new List<string>();
        string? groupSource = null;
        void Flush()
        {
            if (group.Count > 0) pieces.Add($"{string.Join(", ", group.Select(m => "+" + m))} ({groupSource})");
            group.Clear();
            groupSource = null;
        }
        foreach (var m in order)
        {
            if (added.TryGetValue(m, out var src))
            {
                var single = !src.EndsWith("; deduplicated", StringComparison.Ordinal);
                if (group.Count > 0 && (!single || src != groupSource)) Flush();
                group.Add(m);
                groupSource = src;
                if (!single) Flush();
            }
            else if (present.TryGetValue(m, out var psrc))
            {
                Flush();
                pieces.Add($"{m} already present ({psrc})");
            }
        }
        Flush();

        foreach (var (module, source, reason) in Dropped) pieces.Add($"-{module} dropped ({source}; {reason})");
        if (Element is { } e) pieces.Add($"element {e.Element} ({e.Source})");
        if (Colour is { } c) pieces.Add($"colour {c.Word} ({c.Source})");
        foreach (var (word, source) in IgnoredColours) pieces.Add($"colour '{word}' ({source}) ignored: one colour word per body");
        pieces.AddRange(Notes);
        return string.Join(" \u00b7 ", pieces.Where(p => !string.IsNullOrEmpty(p)));
    }

    private string RoutePiece()
    {
        var stance = Plan == "biped" && Stance.Length > 0 ? "/" + Stance : "";
        if (Route == "species") return "route=species";
        if (Route.StartsWith("template:", StringComparison.Ordinal)) return $"route={Route} ({RouteReason})";
        if (Route.StartsWith("noun:", StringComparison.Ordinal)) return $"route={Route}{stance} ({RouteReason})";
        if (Route == "category") return $"route=category({RouteReason})->{Plan}{stance}";
        return Route.Length > 0 ? "route=" + Route : "";
    }
}
