using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

// humanoid-kit.json, parsed and resolved (people spec 3.1): the strict loader (CBS D20, spec D54), the catalog
// every later people task reads (families, steps, replacements with D84's inheritance, variants, signatures,
// resolved slots, hide groups and rules, the envelope's exemption by slot), and the lints that keep W2c's tuning
// inside the rules (layering, unique ids, no borrowing, the slot lints, cuts with a MASS part, the bind, the
// tones). Engine-free: geometry stays JSON (each part a JsonObject) for the engine-side piece builder, which
// parses it with the body system's own part parser (spec 3.0); the catalog reads only what its lints need.
//
// KitVec and KitExpr live here too because this is the first of W0d's files: weapon-models.json's components
// may be expressions as well, and one evaluator means the kit, the held models and the builders can never
// read "0.97+0.11*cos(50)" two ways.

/// <summary>A double-precision 3-vector for the catalog's lints and the estimate. Engine-free on purpose: Core
/// never references Godot, and System.Numerics' float vectors would round the plan-unit sums the lints compare
/// at 0.001.</summary>
public readonly record struct KitVec(double X, double Y, double Z)
{
    public static readonly KitVec Zero = new(0, 0, 0);
    public static KitVec operator +(KitVec a, KitVec b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static KitVec operator -(KitVec a, KitVec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static KitVec operator *(KitVec a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public double Dot(KitVec b) => X * b.X + Y * b.Y + Z * b.Z;
    public double Length => Math.Sqrt(Dot(this));
    public KitVec Normalized() => Length > 1e-12 ? this * (1.0 / Length) : this;

    /// <summary>Authored Euler degrees, X then Y then Z (q = qZ qY qX, BodyRules.EulerDegrees), applied to
    /// this vector.</summary>
    public KitVec Rotated(KitVec deg)
    {
        double R(double d) => d * Math.PI / 180.0;
        var v = this;
        double c = Math.Cos(R(deg.X)), s = Math.Sin(R(deg.X));
        v = new KitVec(v.X, c * v.Y - s * v.Z, s * v.Y + c * v.Z);
        c = Math.Cos(R(deg.Y)); s = Math.Sin(R(deg.Y));
        v = new KitVec(c * v.X + s * v.Z, v.Y, -s * v.X + c * v.Z);
        c = Math.Cos(R(deg.Z)); s = Math.Sin(R(deg.Z));
        return new KitVec(c * v.X - s * v.Y, s * v.X + c * v.Y, v.Z);
    }

    /// <summary>The inverse of <see cref="Rotated"/>: a direction in the parent frame read in the part's local
    /// frame (Z, then Y, then X, each by its negative angle).</summary>
    public KitVec Unrotated(KitVec deg)
    {
        double R(double d) => d * Math.PI / 180.0;
        var v = this;
        double c = Math.Cos(R(-deg.Z)), s = Math.Sin(R(-deg.Z));
        v = new KitVec(c * v.X - s * v.Y, s * v.X + c * v.Y, v.Z);
        c = Math.Cos(R(-deg.Y)); s = Math.Sin(R(-deg.Y));
        v = new KitVec(c * v.X + s * v.Z, v.Y, -s * v.X + c * v.Z);
        c = Math.Cos(R(-deg.X)); s = Math.Sin(R(-deg.X));
        return new KitVec(v.X, c * v.Y - s * v.Z, s * v.Y + c * v.Z);
    }
}

/// <summary>
/// The component expressions of the two geometry files: a JSON number, or a string of numbers, R.x / R.y / R.z
/// (the anchored blob's build-scaled radii, D73), + - * /, parentheses and sin(..) / cos(..) in DEGREES. That is
/// enough to write the spec's own notation literally ("R.x+0.016", "(R.y+0.007)*sin(-40)") without precomputing
/// numbers the next tuning pass would have to re-derive by hand. Deterministic: invariant-culture numbers, no
/// variables but R, and a malformed expression is a FormatException naming the key path, never a zero.
/// </summary>
public static class KitExpr
{
    /// <summary>Evaluates a component. <paramref name="r"/> is null where R is not allowed (anything not placed
    /// on a named anchor, and every held model), so an R there is an error rather than a silent zero.</summary>
    public static double Eval(JsonNode? n, string path, KitVec? r)
    {
        if (n is JsonValue v && v.GetValueKind() == JsonValueKind.Number) return v.GetValue<double>();
        if (n is JsonValue s && s.GetValueKind() == JsonValueKind.String)
        {
            if (TryEvaluate(s.GetValue<string>(), r, out var d, out var err)) return d;
            throw new FormatException($"{path}: {err}");
        }
        throw new FormatException($"{path}: expected a number or an expression string");
    }

    public static bool TryEvaluate(string text, KitVec? r, out double value, out string? error)
    {
        var p = new Parser(text, r);
        try
        {
            value = p.Expr();
            p.SkipWs();
            if (p.Pos != text.Length) throw new FormatException($"unexpected '{text[p.Pos]}' at {p.Pos}");
            if (!double.IsFinite(value)) throw new FormatException("the value is not finite");
            error = null;
            return true;
        }
        catch (FormatException e)
        {
            value = 0;
            error = $"expression \"{text}\": {e.Message}";
            return false;
        }
    }

    private sealed class Parser
    {
        private readonly string _t;
        private readonly KitVec? _r;
        public int Pos;

        public Parser(string text, KitVec? r) { _t = text; _r = r; }

        public void SkipWs() { while (Pos < _t.Length && char.IsWhiteSpace(_t[Pos])) Pos++; }

        private bool Eat(char c)
        {
            SkipWs();
            if (Pos < _t.Length && _t[Pos] == c) { Pos++; return true; }
            return false;
        }

        public double Expr()
        {
            var v = Term();
            while (true)
            {
                if (Eat('+')) v += Term();
                else if (Eat('-')) v -= Term();
                else return v;
            }
        }

        private double Term()
        {
            var v = Factor();
            while (true)
            {
                if (Eat('*')) v *= Factor();
                else if (Eat('/'))
                {
                    var d = Factor();
                    if (d == 0) throw new FormatException("division by zero");
                    v /= d;
                }
                else return v;
            }
        }

        private double Factor()
        {
            if (Eat('-')) return -Factor();
            if (Eat('+')) return Factor();
            if (Eat('('))
            {
                var v = Expr();
                if (!Eat(')')) throw new FormatException("missing ')'");
                return v;
            }
            SkipWs();
            if (Pos >= _t.Length) throw new FormatException("ends where a value belongs");
            var c = _t[Pos];
            if (char.IsDigit(c) || c == '.')
            {
                var start = Pos;
                while (Pos < _t.Length && (char.IsDigit(_t[Pos]) || _t[Pos] == '.')) Pos++;
                if (!double.TryParse(_t.AsSpan(start, Pos - start), NumberStyles.AllowDecimalPoint,
                                     CultureInfo.InvariantCulture, out var num))
                    throw new FormatException($"'{_t[start..Pos]}' is not a number");
                return num;
            }
            if (Word("R.x")) return R().X;
            if (Word("R.y")) return R().Y;
            if (Word("R.z")) return R().Z;
            if (Word("sin")) return Math.Sin(Arg() * Math.PI / 180.0);
            if (Word("cos")) return Math.Cos(Arg() * Math.PI / 180.0);
            throw new FormatException($"unexpected '{c}' at {Pos}");
        }

        private KitVec R() => _r ?? throw new FormatException("R is only defined on a part placed on a named anchor (@head, @hand.X, @foot.X)");

        private double Arg()
        {
            if (!Eat('(')) throw new FormatException("sin and cos take (degrees)");
            var v = Expr();
            if (!Eat(')')) throw new FormatException("missing ')'");
            return v;
        }

        private bool Word(string w)
        {
            SkipWs();
            if (string.CompareOrdinal(_t, Pos, w, 0, w.Length) != 0) return false;
            Pos += w.Length;
            return true;
        }
    }
}

// ---- the parsed blocks ------------------------------------------------------------------------------------

/// <summary>A build (spec 3.1.2): height by fit, and only a little shoulder width (armZ, legZ) and limb thickness
/// (limb). Nothing else changes per build (D23). <see cref="Weight"/> is its share in villager variation.</summary>
public sealed record KitBuild(double Fit, double ArmZ, double LegZ, double Limb, double Weight);

/// <summary>A head shape: the head blob's radii and superellipse exponent (D24).</summary>
public sealed record KitHead(KitVec Radii, double E);

public sealed record KitMark(string Color, double Strength, double Power, double LightRef, double LightMin);

public sealed record KitNameplate(string Text, double Lift, bool Own, double FarTiles);

/// <summary>The player's fixed identity (D13) and mark (D9, D81). Skin and HairTone index Tones.</summary>
public sealed record KitPlayer(string Build, string Head, string Hair, string Beard, int Skin, int HairTone,
                               string Underlayer, KitMark Mark, KitNameplate Nameplate);

public sealed record KitWalk(double ArmSwingDeg, double LeanDeg);

public sealed record KitRun(double Stride, double Duty, double Lift, double ArmPumpDeg, double LeanDeg,
                            double LeanSprintDeg, double SprintSpeed);

public sealed record KitLook(IReadOnlyDictionary<string, double> Split, double PitchClampDeg, double YawClampDeg);

public sealed record KitAirborne(double KneeDeg, double ArmRaiseDeg);

public sealed record KitWristLimit(double Cone, double Twist);

/// <summary>One gesture's numbers: scalars by key (ms, hz, amp, ...) and vectors by key (cast's hand). Every
/// number the people pose layers use lives in config (D35, D53); T25 lints every hz.</summary>
public sealed record KitGesture(IReadOnlyDictionary<string, double> Values,
                                IReadOnlyDictionary<string, IReadOnlyList<double>> Vectors);

public sealed record KitMotion(double WalkToRunSpeed, KitWalk Walk, KitRun Run, KitLook Look, KitAirborne Airborne,
                               KitWristLimit WristLimit, IReadOnlyDictionary<string, KitGesture> Gestures);

/// <summary>D72, D80: the minimum shell thickness, the band and visible-step minimum and the default standoff.</summary>
public sealed record KitLayering(double TMin, double BandMin, double VisibleStep, double Standoff);

/// <summary>D10, D84, spec 9: the hit radius is READ here for the check, never a second definition of it.</summary>
public sealed record KitEnvelope(double HitRadius, double Epsilon, double Significant, double ExemptCap,
                                 IReadOnlyList<string> ExemptVisualSlots, IReadOnlyList<string> ExemptEquipSlots,
                                 string Scope);

/// <summary>Spec 9.2: an owner-recorded family allowed in (0.405, 0.44]. None ship.</summary>
public sealed record KitEnvelopeException(string Family, double MaxR, string Owner);

public sealed record KitClearance(IReadOnlyList<string> HardPoses, IReadOnlyList<string> SoftPoses,
                                  double MaxPenetration, int RandomOutfits, int RandomSeed, int WorstShown);

public sealed record KitBudgets(IReadOnlyList<int> LookVerts, bool PieceCellFromBase);

/// <summary>A level-of-detail ladder in tiles. A2Hz and FullMax are the villager's (0 for the player).</summary>
public sealed record KitLodLadder(double A0, double A1, double A2, double Hysteresis, double A2Hz, int FullMax);

public sealed record KitLod(KitLodLadder Player, KitLodLadder Villager, double FlairTiles);

/// <summary>One hide rule: a present, unhidden piece matching <see cref="Hider"/> hides every present piece
/// matching one of <see cref="Hides"/>. Selectors are "group:&lt;name&gt;" or "piece:&lt;id&gt;". A rule the
/// loader refused (it names nothing, or the rules could hide its own hider) carries the reason and is skipped.</summary>
public sealed record KitHideRule(string Hider, IReadOnlyList<string> Hides, string? InvalidReason);

public enum KitFormKind { Shell, Band, Cut, Pad, Tube, Panel, Studs, Part }

/// <summary>
/// Where a placed part goes (spec 3.1.5): on the outermost present surface of a base part (Mode "seat"), on a
/// named blob anchor (D73, "anchor": head, hand.X, foot.X), at a joint's rest pivot ("joint") or on a panel's
/// edge ("panelEdge"). Off is evaluated with the standard round-head radii, which only the lints read: the
/// builder re-evaluates it per build and head from <see cref="Json"/>.
/// </summary>
public sealed record KitPlace(string Mode, string Target, double S0, double S1, string DirWord, KitVec Dir,
                              double Standoff, double? HalfDepth, KitVec Off, string Edge, double Out, JsonObject Json);

/// <summary>
/// One part of a piece, typed as far as the lints need: a kit form (spec 3.1.5) or a placed species part. The
/// authored object is <see cref="Json"/>, handed unchanged to the piece builder.
/// </summary>
public sealed class KitForm
{
    public required KitFormKind Kind { get; init; }
    public required JsonObject Json { get; init; }
    /// <summary>The form's id when written ("" otherwise; the builder names it pieceId.n).</summary>
    public string Id { get; init; } = "";
    /// <summary>loft|blob|slab|facet|membrane, or "gen:clump" etc., for a species part or a cut; "" for a kit form.</summary>
    public string PartKind { get; init; } = "";
    /// <summary>The base part of a shell or band, side-resolved by the piece ("arm.X" stays as authored).</summary>
    public string Base { get; init; } = "";
    public double S0 { get; init; }
    public double S1 { get; init; } = 1;
    /// <summary>A shell's t keys or a tube's relative d keys, (s, value), sorted by s.</summary>
    public IReadOnlyList<(double S, double V)> Keys { get; init; } = Array.Empty<(double, double)>();
    public double BandS { get; init; }
    public double BandW { get; init; }
    public double BandD { get; init; }
    public int PadStep { get; init; }
    public string Bone { get; init; } = "";
    public string Joint { get; init; } = "";
    public KitPlace? Place { get; init; }
    public int StudCount { get; init; }
    public double StudR { get; init; }
    public double StudTipTop { get; init; }
    /// <summary>A cut's carved form (its in), or "" for the piece's first MASS form.</summary>
    public string CutIn { get; init; } = "";
    public double CutK { get; init; }
    /// <summary>Whether the mesher would union this form as MASS (a shell or band, or a loft, blob or slab not
    /// fused detail): what a cut can carve (fact 19, 71).</summary>
    public bool IsMass { get; init; }

    /// <summary>The shell's t (or a tube's d) at s, linear between keys and held past the ends.</summary>
    public double ValueAt(double s)
    {
        if (Keys.Count == 0) return 0;
        if (s <= Keys[0].S) return Keys[0].V;
        for (var i = 1; i < Keys.Count; i++)
            if (s <= Keys[i].S)
            {
                var (s0, v0) = Keys[i - 1];
                var (s1, v1) = Keys[i];
                return s1 - s0 <= 1e-12 ? v1 : v0 + (v1 - v0) * (s - s0) / (s1 - s0);
            }
        return Keys[^1].V;
    }
}

/// <summary>
/// One piece after mirroring and D84's resolution. <see cref="Id"/> is final (".R"/".L" resolved);
/// <see cref="Parts"/> are as AUTHORED (the right side): when <see cref="Side"/> is "L" the piece builder
/// mirrors them with CBS's mirror and swaps every ".X" in a reference for ".L" (for "R", ".R").
/// </summary>
public sealed class KitPiece
{
    public required string Id { get; init; }
    public required string AuthoredId { get; init; }
    /// <summary>"R" or "L" for a mirrored pair's side, "" for a piece authored once.</summary>
    public required string Side { get; init; }
    /// <summary>The resolved visual slot (D84); "" only on an invalid piece.</summary>
    public string Slot { get; init; } = "";
    public int Layer { get; init; }
    public string Surface { get; init; } = "body";
    public string? Material { get; init; }
    public string? Group { get; init; }
    public bool FirstPerson { get; init; }
    /// <summary>The base part the piece must enclose at rest (T30), side-resolved.</summary>
    public string? Covers { get; init; }
    /// <summary>The equipment slot whose families use the piece; "" for hair, accessories, faction and props.</summary>
    public string EquipSlot { get; init; } = "";
    /// <summary>"&lt;equipSlot&gt;.&lt;family&gt;" of every family that references it, in file order.</summary>
    public IReadOnlyList<string> Families { get; init; } = Array.Empty<string>();
    public required JsonArray Parts { get; init; }
    public IReadOnlyList<KitForm> Forms { get; init; } = Array.Empty<KitForm>();
    /// <summary>Set when the piece is broken (a missing key, a duplicate id, an unresolved slot): it draws the
    /// marked placeholder (D21). Null on every shipped piece.</summary>
    public string? InvalidReason { get; init; }

    /// <summary>Spec 3.1.8 scope: villager-only pieces (faction.*, prop.*) are outside the width envelope.</summary>
    public bool VillagerOnly => Id.StartsWith("faction.", StringComparison.Ordinal) || Id.StartsWith("prop.", StringComparison.Ordinal);
}

public sealed record KitVariant(string Id, IReadOnlyList<string> Add, IReadOnlyList<string> Remove, int MinStep);

/// <summary>
/// One family of one armor slot (spec 3.1.7). Steps hold the ids each step ADDS (as authored, ".X" meaning both
/// sides); <see cref="Replaces"/> the per-step old -> new ids. Use <see cref="KitCatalog.PiecesFor"/> for the
/// resolved list: it is the one implementation of section 4.2 step 6, so GearLook and NpcLook cannot differ.
/// </summary>
public sealed class KitFamily
{
    public required string EquipSlot { get; init; }
    public required string Name { get; init; }
    public required string Weight { get; init; }
    public required string BaseMaterial { get; init; }
    public double ArmSplayDeg { get; init; }
    public required IReadOnlyDictionary<int, IReadOnlyList<string>> Steps { get; init; }
    public required IReadOnlyDictionary<int, IReadOnlyList<(string Old, IReadOnlyList<string> New)>> Replaces { get; init; }
    public required IReadOnlyList<KitVariant> Variants { get; init; }
    public required IReadOnlyList<string> Signature { get; init; }
    public string? InvalidReason { get; init; }

    /// <summary>The variants that apply at <paramref name="step"/> (minStep &lt;= step), in file order: GearLook
    /// picks floor(Hash01 x Count), or -1 when there are none (section 4.2 step 4).</summary>
    public IReadOnlyList<KitVariant> VariantsAt(int step) => Variants.Where(v => v.MinStep <= step).ToArray();
}

/// <summary>
/// humanoid-kit.json (people spec 3.1). STRICT (CBS D20, spec D54): no built-in copy, because a second copy of
/// hundreds of geometry numbers is exactly the "two tables" failure the body system rejected. A file that is
/// missing, unparseable or has a block of the wrong type does not load (one warning; PeopleConfigs.Available
/// false; capsule mode, D61). A broken ENTRY (a piece, a family, a hide rule) is marked invalid with one notice
/// and draws the marked placeholder, so one typo never takes the whole kit down. A piece id defined twice is an
/// error: both definitions are invalid, because choosing one would be a load-order rule (D28).
/// </summary>
public sealed class KitCatalog
{
    public const string FileName = "humanoid-kit.json";

    /// <summary>The closed visual slot set, in its canonical order (spec 3.1.3; also the look's sort order).</summary>
    public static readonly IReadOnlyList<string> SlotOrder = new[]
    {
        "HEAD", "TORSO", "SHOULDERS", "UPPER_ARMS", "FOREARMS", "HANDS", "WAIST", "LEGS", "FEET", "BACK", "HOLSTER",
        "NECK", "WRIST", "FINGER",
    };

    /// <summary>The armor slots families may be keyed by, and D84's default visual slot for each.</summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultSlot = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["chestplate"] = "TORSO", ["helmet"] = "HEAD", ["gauntlets"] = "FOREARMS", ["leggings"] = "LEGS", ["boots"] = "FEET",
    };

    /// <summary>The pad radii (depth, thickness, width) by step, 30% apart (spec 3.1.5 PD, MVT:77-84). Hardcoded
    /// beside the form it defines: it is the FORM's grammar, like a loft's caps, not a tunable number.</summary>
    public static readonly IReadOnlyList<KitVec> PadRadii = new[]
    {
        new KitVec(0.060, 0.026, 0.056), new KitVec(0.078, 0.034, 0.073), new KitVec(0.101, 0.044, 0.095),
        new KitVec(0.131, 0.057, 0.124),
    };

    public required int KitVersion { get; init; }
    /// <summary>The base body as a literal species row, for cfg.ParseSpeciesRow (D26). Each call gets a copy.</summary>
    public required JsonObject Base { get; init; }
    public required double BindSplayDeg { get; init; }
    public required IReadOnlyList<KitVec> HangCtrl { get; init; }
    public required IReadOnlyDictionary<string, KitBuild> Builds { get; init; }
    public required IReadOnlyDictionary<string, KitHead> Heads { get; init; }
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Hair { get; init; }
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Beards { get; init; }
    public required IReadOnlyList<string> SkinTones { get; init; }
    public required IReadOnlyList<string> HairTones { get; init; }
    public required KitPlayer Player { get; init; }
    public required KitMotion Motion { get; init; }
    public required IReadOnlyList<string> VisualSlots { get; init; }
    public required KitLayering Layering { get; init; }
    /// <summary>Every piece by final id, in file order (a mirrored pair's R before its L).</summary>
    public required IReadOnlyDictionary<string, KitPiece> Pieces { get; init; }
    /// <summary>Armor slot, then family name, in file order.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, KitFamily>> Families { get; init; }
    public required IReadOnlyList<KitHideRule> HideRules { get; init; }
    public required KitEnvelope Envelope { get; init; }
    public required IReadOnlyList<KitEnvelopeException> EnvelopeExceptions { get; init; }
    public required KitClearance Clearance { get; init; }
    public required KitBudgets Budgets { get; init; }
    public required KitLod Lod { get; init; }
    /// <summary>One line per broken entry or broken rule, in file order. Empty for the shipped file (a test).
    /// Set by the parser after the lints, which need the finished catalog to run.</summary>
    public IReadOnlyList<string> Notices { get; internal set; } = Array.Empty<string>();

    /// <summary>A fresh copy of the base species row (the builds and heads edit their copy, spec 5.1).</summary>
    public JsonObject BaseCopy() => (JsonObject)Base.DeepClone();

    // ---- the catalog --------------------------------------------------------------------------------

    /// <summary>D10, D84: a piece is exempt from R_body by its resolved visual slot or its equipment slot, never by
    /// its hide group.</summary>
    public bool IsExempt(KitPiece p)
        => Envelope.ExemptVisualSlots.Contains(p.Slot) || (p.EquipSlot.Length > 0 && Envelope.ExemptEquipSlots.Contains(p.EquipSlot));

    /// <summary>
    /// Section 4.2 step 6, the one implementation: the family's steps 1..step in order (each step's replacements
    /// first, then its additions), then the variant's remove and add. Ids are final (".X" expanded to the R then L
    /// side). <paramref name="variantIndex"/> indexes <see cref="KitFamily.VariantsAt"/>(step); -1 is none. A
    /// piece is never listed twice.
    /// </summary>
    public IReadOnlyList<string> PiecesFor(KitFamily f, int step, int variantIndex)
    {
        var list = new List<string>();
        for (var k = 1; k <= Math.Clamp(step, 1, 4); k++)
        {
            if (f.Replaces.TryGetValue(k, out var reps))
                foreach (var (oldRef, newRefs) in reps)
                    foreach (var (oldId, side) in ExpandWithSide(oldRef))
                    {
                        var at = list.IndexOf(oldId);
                        if (at < 0) continue;
                        list.RemoveAt(at);
                        // A replacement keeps the side of what it replaces: arming.sleeve.R becomes plate.sleeve.R;
                        // a one-sided new id (or one with no side) goes in once.
                        var news = newRefs.SelectMany(n => n.EndsWith(".X", StringComparison.Ordinal) && side.Length > 0
                            ? new[] { n[..^1] + side } : Expand(n)).Where(n => !list.Contains(n)).ToArray();
                        list.InsertRange(Math.Min(at, list.Count), news);
                    }
            if (f.Steps.TryGetValue(k, out var adds))
                foreach (var id in adds.SelectMany(Expand))
                    if (!list.Contains(id)) list.Add(id);
        }
        var variants = f.VariantsAt(step);
        if (variantIndex >= 0 && variantIndex < variants.Count)
        {
            var v = variants[variantIndex];
            foreach (var id in v.Remove.SelectMany(Expand)) list.Remove(id);
            foreach (var id in v.Add.SelectMany(Expand))
                if (!list.Contains(id)) list.Add(id);
        }
        return list;
    }

    /// <summary>A reference to final ids: "x.X" is both sides (R, L), anything else itself.</summary>
    public static IReadOnlyList<string> Expand(string reference)
        => reference.EndsWith(".X", StringComparison.Ordinal)
            ? new[] { reference[..^1] + "R", reference[..^1] + "L" }
            : new[] { reference };

    private static IEnumerable<(string Id, string Side)> ExpandWithSide(string reference)
        => reference.EndsWith(".X", StringComparison.Ordinal)
            ? new[] { (reference[..^1] + "R", "R"), (reference[..^1] + "L", "L") }
            : new[] { (reference, reference.EndsWith(".R", StringComparison.Ordinal) ? "R" : reference.EndsWith(".L", StringComparison.Ordinal) ? "L" : "") };

    /// <summary>Whether a hide selector ("group:x" or "piece:y") names this piece. A piece selector matches the
    /// final id or the authored id, so "piece:foo.X" names both sides.</summary>
    public static bool Matches(string selector, KitPiece p)
    {
        if (selector.StartsWith("group:", StringComparison.Ordinal)) return p.Group == selector[6..];
        if (selector.StartsWith("piece:", StringComparison.Ordinal))
        {
            var id = selector[6..];
            return p.Id == id || p.AuthoredId == id;
        }
        return false;
    }

    /// <summary>
    /// Spec 3.1.8: the pieces the hide rules hide among <paramref name="present"/>. Rules are evaluated in rounds
    /// to a fixed point: each round computes the hidden set from the pieces the previous round left unhidden, so
    /// list order never matters (T26), and a piece a hidden piece would have hidden shows again. The loader
    /// refused every rule that could hide its own hider, so the rules form no cycle and the rounds settle; the
    /// round cap (one more than the present count) is a guard, never reached by a valid kit.
    /// </summary>
    public IReadOnlySet<string> HiddenAmong(IEnumerable<string> present)
    {
        var ids = present.Distinct(StringComparer.Ordinal).Where(Pieces.ContainsKey).ToArray();
        var rules = HideRules.Where(r => r.InvalidReason is null).ToArray();
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        for (var round = 0; round <= ids.Length; round++)
        {
            var next = new HashSet<string>(StringComparer.Ordinal);
            foreach (var hiderId in ids)
            {
                if (hidden.Contains(hiderId)) continue;
                var hider = Pieces[hiderId];
                foreach (var rule in rules)
                {
                    if (!Matches(rule.Hider, hider)) continue;
                    foreach (var id in ids)
                        if (id != hiderId && rule.Hides.Any(sel => Matches(sel, Pieces[id]))) next.Add(id);
                }
            }
            if (next.SetEquals(hidden)) break;
            hidden = next;
        }
        return hidden;
    }

    // ---- loading ------------------------------------------------------------------------------------

    /// <summary>
    /// Loads &lt;contentRoot&gt;/Definitions.JSON/humanoid-kit.json. Never throws. A missing root, a missing
    /// file or one that does not load gives (null, one warning, no notices): the caller (PeopleConfigs) then
    /// reports the people unavailable and the game runs capsule mode (D61).
    /// </summary>
    public static (KitCatalog? Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
    {
        if (contentRoot is null)
            return (null, $"[looks] no content root: {FileName} could not be located, so the people kit is unavailable " +
                          "and people are drawn as capsules. Check GAME1_CONTENT_ROOT.", Array.Empty<string>());
        var path = Path.Combine(contentRoot, "Definitions.JSON", FileName);
        try
        {
            var kit = Parse(File.ReadAllText(path));
            return (kit, null, kit.Notices);
        }
        catch (Exception e)
        {
            return (null, $"[looks] {path} is missing or would not load ({e.GetType().Name}: {e.Message}), so the people " +
                          "kit is unavailable and people are drawn as capsules (it has no built-in copy, CBS D20).",
                    Array.Empty<string>());
        }
    }

    /// <summary>Strict: throws FormatException naming the key path when the file or a block is unusable. A
    /// broken entry is a notice and an invalid entry instead.</summary>
    public static KitCatalog Parse(string json) => new KitParser(json).Run();
}

/// <summary>The parse and the lints of one humanoid-kit.json. One instance per parse, so its notices are that
/// file's, in file order.</summary>
internal sealed class KitParser
{
    private const string File = KitCatalog.FileName;
    private readonly LookConfigReader _r = new(File);
    private readonly string _json;

    // The base body's vocabulary, read from the base row itself so a renamed bone can never leave the lints
    // checking a name the body no longer has.
    private readonly HashSet<string> _baseParts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bones = new(StringComparer.Ordinal);
    private readonly HashSet<string> _joints = new(StringComparer.Ordinal) { "root" };
    private readonly Dictionary<string, string> _partKind = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Parent, double K)> _joins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _partBone = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KitVec[]> _boneCtrl = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KitVec> _blobRadii = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _blobS = new(StringComparer.Ordinal);

    public KitParser(string json) => _json = json;

    private void Notice(string text) => _r.Notice(text);

    private static string F(double v) => LookConfigReader.F(Math.Round(v, 4));

    public KitCatalog Run()
    {
        var root = _r.Root(_json);
        _r.OnlyKnown(root, "", "base", "arms", "builds", "heads", "hair", "beards", "tones", "player", "motion",
                     "visualSlots", "layering", "pieces", "families", "hideRules", "envelope", "envelopeExceptions",
                     "clearance", "budgets", "lod");
        JsonNode Req(string key) => _r.Required(root, key, "");

        // metadata.kitVersion is the one prose-block key that is read: it is in every piece and look key, so a kit
        // without it could serve a cached mesh built from another kit.
        var meta = _r.Obj(_r.Required(root, "metadata", ""), "metadata");
        var kitVersion = _r.Int(_r.Required(meta, "kitVersion", "metadata"), "metadata.kitVersion");

        var baseRow = _r.Obj(Req("base"), "base");
        ReadBaseVocabulary(baseRow);

        var arms = _r.Obj(Req("arms"), "arms");
        _r.OnlyKnown(arms, "arms", "bindSplayDeg", "hangCtrl");
        var bindSplay = _r.Num(_r.Required(arms, "bindSplayDeg", "arms"), "arms.bindSplayDeg");
        var hang = _r.List(_r.Required(arms, "hangCtrl", "arms"), "arms.hangCtrl", Vec);

        var builds = _r.Map(Req("builds"), "builds", (n, p) =>
        {
            var o = _r.Obj(n, p);
            _r.OnlyKnown(o, p, "fit", "armZ", "legZ", "limb", "weight");
            double N(string k) => _r.Num(_r.Required(o, k, p), LookConfigReader.Join(p, k));
            return new KitBuild(N("fit"), N("armZ"), N("legZ"), N("limb"), N("weight"));
        });
        var heads = _r.Map(Req("heads"), "heads", (n, p) =>
        {
            var o = _r.Obj(n, p);
            _r.OnlyKnown(o, p, "radii", "e");
            return new KitHead(Vec(_r.Required(o, "radii", p), p + ".radii"), _r.Num(_r.Required(o, "e", p), p + ".e"));
        });
        var hair = _r.Map(Req("hair"), "hair", _r.StrList);
        var beards = _r.Map(Req("beards"), "beards", _r.StrList);
        var tones = _r.Obj(Req("tones"), "tones");
        _r.OnlyKnown(tones, "tones", "skin", "hair");
        var skinTones = _r.List(_r.Required(tones, "skin", "tones"), "tones.skin", _r.Hex);
        var hairTones = _r.List(_r.Required(tones, "hair", "tones"), "tones.hair", _r.Hex);
        var player = ReadPlayer(_r.Obj(Req("player"), "player"));
        var motion = ReadMotion(_r.Obj(Req("motion"), "motion"));
        var slots = _r.StrList(Req("visualSlots"), "visualSlots");
        var lay = _r.Obj(Req("layering"), "layering");
        _r.OnlyKnown(lay, "layering", "tMin", "bandMin", "visibleStep", "standoff");
        var layering = new KitLayering(_r.Num(_r.Required(lay, "tMin", "layering"), "layering.tMin"),
                                       _r.Num(_r.Required(lay, "bandMin", "layering"), "layering.bandMin"),
                                       _r.Num(_r.Required(lay, "visibleStep", "layering"), "layering.visibleStep"),
                                       _r.Num(_r.Required(lay, "standoff", "layering"), "layering.standoff"));

        // The visual slot set is closed (spec 3.1.3): the value ramp, the first-person cell and the envelope all
        // key on it, so the file may not grow or reorder it behind the code's back.
        if (!slots.SequenceEqual(KitCatalog.SlotOrder))
            Notice($"visualSlots: must be exactly {string.Join(", ", KitCatalog.SlotOrder)} (the closed set, in order)");

        var authored = ReadPieces(_r.Arr(Req("pieces"), "pieces"));
        var families = ReadFamilies(_r.Obj(Req("families"), "families"));
        var envelope = ReadEnvelope(_r.Obj(Req("envelope"), "envelope"));
        var exceptions = root.TryGetPropertyValue("envelopeExceptions", out var ex)
            ? _r.List(ex, "envelopeExceptions", (n, p) =>
            {
                var o = _r.Obj(n, p);
                _r.OnlyKnown(o, p, "family", "maxR", "owner");
                return new KitEnvelopeException(_r.Str(_r.Required(o, "family", p), p + ".family"),
                                                _r.Num(_r.Required(o, "maxR", p), p + ".maxR"),
                                                _r.Str(_r.Required(o, "owner", p), p + ".owner"));
            })
            : new List<KitEnvelopeException>();
        var clearance = ReadClearance(_r.Obj(Req("clearance"), "clearance"));
        var budgets = ReadBudgets(_r.Obj(Req("budgets"), "budgets"));
        var lod = ReadLod(_r.Obj(Req("lod"), "lod"));

        // ---- resolve: expand sides, give every piece its slot, layer and group (D84) ----
        var pieces = Resolve(authored, families, layering);
        var rules = ReadHideRules(_r.Arr(Req("hideRules"), "hideRules"), pieces);

        var kit = new KitCatalog
        {
            KitVersion = kitVersion, Base = baseRow, BindSplayDeg = bindSplay, HangCtrl = hang, Builds = builds,
            Heads = heads, Hair = hair, Beards = beards, SkinTones = skinTones, HairTones = hairTones,
            Player = player, Motion = motion, VisualSlots = slots, Layering = layering, Pieces = pieces,
            Families = families, HideRules = rules, Envelope = envelope, EnvelopeExceptions = exceptions,
            Clearance = clearance, Budgets = budgets, Lod = lod,
        };

        // ---- the lints (one notice each; the shipped file has none) ----
        LintIdentity(kit);
        LintFamilies(kit);
        LintLayering(kit);
        LintSeated(kit);
        LintLayerOneOverlap(kit);
        foreach (var line in KitLints.BindIsTheRotatedHang(kit)) Notice(line);
        foreach (var line in KitLints.TonesAreQuiet(kit)) Notice(line);

        kit.Notices = _r.Notices.ToArray();
        return kit;
    }

    // ---- the base row's vocabulary ----------------------------------------------------------------------

    /// <summary>
    /// Reads the names the kit may refer to (parts, bones, joints) and each base join, from the base row. The row
    /// itself is validated by the body system's species parser (cfg.ParseSpeciesRow, D26), never re-implemented
    /// here; this only refuses a row the lints could not read at all.
    /// </summary>
    private void ReadBaseVocabulary(JsonObject b)
    {
        var bones = _r.Arr(_r.Required(b, "bones", "base"), "base.bones");
        for (var i = 0; i < bones.Count; i++)
        {
            var o = _r.Obj(bones[i], $"base.bones[{i}]");
            var id = _r.Str(_r.Required(o, "id", $"base.bones[{i}]"), $"base.bones[{i}].id");
            var mirror = o.TryGetPropertyValue("mirror", out var m) && _r.Bool(m, $"base.bones[{i}].mirror");
            var ctrl = _r.List(_r.Required(o, "ctrl", $"base.bones[{i}]"), $"base.bones[{i}].ctrl", Vec).ToArray();
            var joints = _r.IntList(_r.Required(o, "joints", $"base.bones[{i}]"), $"base.bones[{i}].joints");
            foreach (var (name, flip) in Sides(id, mirror))
            {
                _bones.Add(name);
                _boneCtrl[name] = flip ? ctrl.Select(c => c with { Z = -c.Z }).ToArray() : ctrl;
                foreach (var j in joints) _joints.Add($"{name}.{j}");
            }
        }
        var parts = _r.Arr(_r.Required(b, "parts", "base"), "base.parts");
        for (var i = 0; i < parts.Count; i++)
        {
            var p = $"base.parts[{i}]";
            var o = _r.Obj(parts[i], p);
            var id = _r.Str(_r.Required(o, "id", p), p + ".id");
            var kind = _r.Str(_r.Required(o, "kind", p), p + ".kind");
            var mirror = o.TryGetPropertyValue("mirror", out var m) && _r.Bool(m, p + ".mirror");
            string? join = null;
            double k = 0;
            if (o.TryGetPropertyValue("join", out var jn) && jn is JsonObject jo)
            {
                join = _r.Str(_r.Required(jo, "part", p + ".join"), p + ".join.part");
                k = _r.Num(_r.Required(jo, "k", p + ".join"), p + ".join.k");
            }
            string? bone = null;
            double? centerS = null;
            if (o.TryGetPropertyValue("bone", out var bn)) bone = _r.Str(bn, p + ".bone");
            else if (o.TryGetPropertyValue("center", out var cn) && cn is JsonObject co && co.TryGetPropertyValue("bone", out var cb))
            {
                bone = _r.Str(cb, p + ".center.bone");
                if (co.TryGetPropertyValue("s", out var cs)) centerS = _r.Num(cs, p + ".center.s");
            }
            KitVec? radii = o.TryGetPropertyValue("radii", out var rn) ? Vec(rn, p + ".radii") : null;
            foreach (var (name, flip) in Sides(id, mirror))
            {
                _baseParts.Add(name);
                _partKind[name] = kind;
                if (bone is not null) _partBone[name] = flip ? Flip(bone) : bone;
                if (join is not null) _joins[name] = (flip ? Flip(join) : join, k);
                if (radii is { } rv) _blobRadii[name] = rv;
                if (centerS is { } sv) _blobS[name] = sv;
            }
        }
    }

    private static IEnumerable<(string Name, bool Flip)> Sides(string id, bool mirror)
    {
        yield return (id, false);
        if (mirror && id.Contains(".R", StringComparison.Ordinal)) yield return (Flip(id), true);
    }

    private static string Flip(string id) => id.Replace(".R", ".L", StringComparison.Ordinal);

    private KitVec Vec(JsonNode? n, string path)
    {
        var a = _r.Arr(n, path);
        if (a.Count != 3) throw _r.Bad(path, "an [x, y, z] triple", n);
        return new KitVec(_r.Num(a[0], path + "[0]"), _r.Num(a[1], path + "[1]"), _r.Num(a[2], path + "[2]"));
    }

    // ---- small blocks -------------------------------------------------------------------------------------

    private KitPlayer ReadPlayer(JsonObject o)
    {
        const string p = "player";
        _r.OnlyKnown(o, p, "build", "head", "hair", "beard", "skin", "hairTone", "underlayer", "mark", "nameplate");
        string S(string k) => _r.Str(_r.Required(o, k, p), $"{p}.{k}");
        var mark = _r.Obj(_r.Required(o, "mark", p), "player.mark");
        _r.OnlyKnown(mark, "player.mark", "color", "strength", "power", "lightRef", "lightMin");
        double M(string k) => _r.Num(_r.Required(mark, k, "player.mark"), $"player.mark.{k}");
        var plate = _r.Obj(_r.Required(o, "nameplate", p), "player.nameplate");
        _r.OnlyKnown(plate, "player.nameplate", "text", "lift", "own", "farTiles");
        return new KitPlayer(S("build"), S("head"), S("hair"), S("beard"),
                             _r.Int(_r.Required(o, "skin", p), "player.skin"), _r.Int(_r.Required(o, "hairTone", p), "player.hairTone"),
                             _r.Hex(_r.Required(o, "underlayer", p), "player.underlayer"),
                             new KitMark(_r.Hex(_r.Required(mark, "color", "player.mark"), "player.mark.color"), M("strength"),
                                         M("power"), M("lightRef"), M("lightMin")),
                             new KitNameplate(_r.Str(_r.Required(plate, "text", "player.nameplate"), "player.nameplate.text"),
                                              _r.Num(_r.Required(plate, "lift", "player.nameplate"), "player.nameplate.lift"),
                                              _r.Bool(_r.Required(plate, "own", "player.nameplate"), "player.nameplate.own"),
                                              _r.Num(_r.Required(plate, "farTiles", "player.nameplate"), "player.nameplate.farTiles")));
    }

    private KitMotion ReadMotion(JsonObject o)
    {
        const string p = "motion";
        _r.OnlyKnown(o, p, "walkToRunSpeed", "walk", "run", "look", "airborne", "wristLimit", "gestures");
        JsonObject Block(string k) => _r.Obj(_r.Required(o, k, p), $"{p}.{k}");
        double N(JsonObject b, string bp, string k) => _r.Num(_r.Required(b, k, bp), $"{bp}.{k}");
        var walk = Block("walk");
        _r.OnlyKnown(walk, "motion.walk", "armSwingDeg", "leanDeg");
        var run = Block("run");
        _r.OnlyKnown(run, "motion.run", "stride", "duty", "lift", "armPumpDeg", "leanDeg", "leanSprintDeg", "sprintSpeed");
        var look = Block("look");
        _r.OnlyKnown(look, "motion.look", "split", "pitchClampDeg", "yawClampDeg");
        var air = Block("airborne");
        _r.OnlyKnown(air, "motion.airborne", "kneeDeg", "armRaiseDeg");
        var wrist = Block("wristLimit");
        _r.OnlyKnown(wrist, "motion.wristLimit", "cone", "twist");
        var gestures = _r.Map(_r.Required(o, "gestures", p), "motion.gestures", (n, gp) =>
        {
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            var vectors = new Dictionary<string, IReadOnlyList<double>>(StringComparer.Ordinal);
            foreach (var (k, v) in _r.Entries(_r.Obj(n, gp)))
                if (v is JsonArray) vectors[k] = _r.List(v, LookConfigReader.Join(gp, k), _r.Num);
                else values[k] = _r.Num(v, LookConfigReader.Join(gp, k));
            return new KitGesture(values, vectors);
        });
        return new KitMotion(
            _r.Num(_r.Required(o, "walkToRunSpeed", p), "motion.walkToRunSpeed"),
            new KitWalk(N(walk, "motion.walk", "armSwingDeg"), N(walk, "motion.walk", "leanDeg")),
            new KitRun(N(run, "motion.run", "stride"), N(run, "motion.run", "duty"), N(run, "motion.run", "lift"),
                       N(run, "motion.run", "armPumpDeg"), N(run, "motion.run", "leanDeg"), N(run, "motion.run", "leanSprintDeg"),
                       N(run, "motion.run", "sprintSpeed")),
            new KitLook(_r.NumMap(_r.Required(look, "split", "motion.look"), "motion.look.split"),
                        N(look, "motion.look", "pitchClampDeg"), N(look, "motion.look", "yawClampDeg")),
            new KitAirborne(N(air, "motion.airborne", "kneeDeg"), N(air, "motion.airborne", "armRaiseDeg")),
            new KitWristLimit(N(wrist, "motion.wristLimit", "cone"), N(wrist, "motion.wristLimit", "twist")),
            gestures);
    }

    private KitEnvelope ReadEnvelope(JsonObject o)
    {
        const string p = "envelope";
        _r.OnlyKnown(o, p, "hitRadius", "epsilon", "significant", "exemptCap", "exempt", "scope");
        var ex = _r.Obj(_r.Required(o, "exempt", p), "envelope.exempt");
        _r.OnlyKnown(ex, "envelope.exempt", "visualSlots", "equipSlots");
        var env = new KitEnvelope(_r.Num(_r.Required(o, "hitRadius", p), "envelope.hitRadius"),
                                  _r.Num(_r.Required(o, "epsilon", p), "envelope.epsilon"),
                                  _r.Num(_r.Required(o, "significant", p), "envelope.significant"),
                                  _r.Num(_r.Required(o, "exemptCap", p), "envelope.exemptCap"),
                                  _r.StrList(_r.Required(ex, "visualSlots", "envelope.exempt"), "envelope.exempt.visualSlots"),
                                  _r.StrList(_r.Required(ex, "equipSlots", "envelope.exempt"), "envelope.exempt.equipSlots"),
                                  _r.Str(_r.Required(o, "scope", p), "envelope.scope"));
        foreach (var s in env.ExemptVisualSlots.Where(s => !KitCatalog.SlotOrder.Contains(s)))
            Notice($"envelope.exempt.visualSlots: {s} is not a visual slot, so it exempts nothing");
        foreach (var s in env.ExemptEquipSlots.Where(s => !KitCatalog.DefaultSlot.ContainsKey(s)))
            Notice($"envelope.exempt.equipSlots: {s} is not an armor slot, so it exempts nothing");
        return env;
    }

    private KitClearance ReadClearance(JsonObject o)
    {
        const string p = "clearance";
        _r.OnlyKnown(o, p, "hardPoses", "softPoses", "maxPenetration", "randomOutfits", "randomSeed", "worstShown");
        return new KitClearance(_r.StrList(_r.Required(o, "hardPoses", p), "clearance.hardPoses"),
                                _r.StrList(_r.Required(o, "softPoses", p), "clearance.softPoses"),
                                _r.Num(_r.Required(o, "maxPenetration", p), "clearance.maxPenetration"),
                                _r.Int(_r.Required(o, "randomOutfits", p), "clearance.randomOutfits"),
                                _r.Int(_r.Required(o, "randomSeed", p), "clearance.randomSeed"),
                                _r.Int(_r.Required(o, "worstShown", p), "clearance.worstShown"));
    }

    private KitBudgets ReadBudgets(JsonObject o)
    {
        _r.OnlyKnown(o, "budgets", "lookVerts", "pieceCellFromBase");
        var verts = _r.IntList(_r.Required(o, "lookVerts", "budgets"), "budgets.lookVerts");
        if (verts.Count != 3) Notice($"budgets.lookVerts: one budget per LOD (3), not {verts.Count}");
        return new KitBudgets(verts, _r.Bool(_r.Required(o, "pieceCellFromBase", "budgets"), "budgets.pieceCellFromBase"));
    }

    private KitLod ReadLod(JsonObject o)
    {
        _r.OnlyKnown(o, "lod", "player", "villager", "flairTiles");
        KitLodLadder Ladder(string key, bool villager)
        {
            var p = "lod." + key;
            var b = _r.Obj(_r.Required(o, key, "lod"), p);
            if (villager) _r.OnlyKnown(b, p, "a0", "a1", "a2", "a2Hz", "fullMax", "hysteresis");
            else _r.OnlyKnown(b, p, "a0", "a1", "a2", "hysteresis");
            double N(string k) => _r.Num(_r.Required(b, k, p), $"{p}.{k}");
            return new KitLodLadder(N("a0"), N("a1"), N("a2"), N("hysteresis"), villager ? N("a2Hz") : 0,
                                    villager ? _r.Int(_r.Required(b, "fullMax", p), p + ".fullMax") : 0);
        }
        return new KitLod(Ladder("player", false), Ladder("villager", true),
                          _r.Num(_r.Required(o, "flairTiles", "lod"), "lod.flairTiles"));
    }

    // ---- pieces -------------------------------------------------------------------------------------------

    /// <summary>One authored piece before D84's resolution. Slot, layer and group are null where not written.</summary>
    private sealed record Authored(string Id, string? Slot, int? Layer, string Surface, string? Material, string? Group,
                                   bool? FirstPerson, string? Covers, JsonArray Parts, IReadOnlyList<KitForm> Forms,
                                   string? Invalid);

    private List<Authored> ReadPieces(JsonArray arr)
    {
        var list = new List<Authored>();
        for (var i = 0; i < arr.Count; i++)
        {
            var path = $"pieces[{i}]";
            var o = _r.Obj(arr[i], path);
            // An entry made only of prose keys (a "_section" heading) is prose: skipped, never a notice.
            if (o.All(kv => LookConfigReader.IsProse(kv.Key))) continue;
            try
            {
                list.Add(ReadPiece(o, path));
            }
            catch (FormatException e)
            {
                // A broken piece is one notice and an invalid entry, never a dead kit: the game draws the
                // marked placeholder for it (D21) and the rest of the people still load.
                var id = o.TryGetPropertyValue("id", out var idn) && idn is JsonValue v && v.GetValueKind() == JsonValueKind.String
                    ? v.GetValue<string>() : path;
                Notice($"{path} ({id}): invalid: {e.Message}");
                list.Add(new Authored(id, null, null, "body", null, null, null, null, new JsonArray(),
                                      Array.Empty<KitForm>(), e.Message));
            }
        }
        return list;
    }

    private Authored ReadPiece(JsonObject o, string path)
    {
        _r.OnlyKnown(o, path, "id", "slot", "layer", "surface", "material", "group", "firstPerson", "covers", "parts");
        var id = _r.Str(_r.Required(o, "id", path), path + ".id");
        path = $"pieces[{id}]";
        string? Opt(string k) => o.TryGetPropertyValue(k, out var n) ? _r.Str(n, $"{path}.{k}") : null;
        var slot = Opt("slot");
        int? layer = o.TryGetPropertyValue("layer", out var ln) ? _r.Int(ln, path + ".layer") : null;
        var surface = Opt("surface") ?? "body";
        if (Array.IndexOf(SurfacesOf(), surface) < 0) throw new FormatException($"{path}.surface: '{surface}' is not a surface");
        if (slot is not null && !KitCatalog.SlotOrder.Contains(slot)) throw new FormatException($"{path}.slot: '{slot}' is not a visual slot");
        if (layer is < 0 or > 5) throw new FormatException($"{path}.layer: {layer} is not 0-5");
        bool? fp = null;
        if (Opt("firstPerson") is { } fps)
            fp = fps switch { "show" => true, "hide" => false, _ => throw new FormatException($"{path}.firstPerson: '{fps}' is not show|hide") };
        var covers = Opt("covers");
        if (covers is not null && !_baseParts.Contains(covers.Replace(".X", ".R", StringComparison.Ordinal)))
            throw new FormatException($"{path}.covers: '{covers}' is not a base part");
        var parts = _r.Arr(_r.Required(o, "parts", path), path + ".parts");
        if (parts.Count == 0) throw new FormatException($"{path}.parts: a piece needs at least one part");
        var forms = new List<KitForm>();
        for (var i = 0; i < parts.Count; i++) forms.Add(ReadForm(_r.Obj(parts[i], $"{path}.parts[{i}]"), $"{path}.parts[{i}]"));
        return new Authored(id, slot, layer, surface, Opt("material"), Opt("group"), fp, covers, parts, forms, null);
    }

    private static string[] SurfacesOf() => new[] { "skin", "hair", "eye", "under", "body", "trim", "hum", "void", "tabard", "emblem" };

    private static readonly string[] SpeciesPartKeys =
    {
        "id", "kind", "gen", "swatch", "rides", "join", "fuse", "op", "regions", "mirror", "sway", "lod2", "skirt",
        "bone", "span", "ctrl", "prof", "sag", "caps", "superN", "flare", "frame", "ref", "center", "radii", "e", "rot",
        "half", "bevel", "taper", "sides", "radius", "halfDepth", "tip", "jitter", "spars", "thickness", "scallop",
        "count", "anchor", "lateral", "dir", "dirTo", "fanZ", "spreadDeg", "len", "bump", "falloff", "flat", "host",
        "at", "side",
    };

    private KitForm ReadForm(JsonObject o, string path)
    {
        var form = o.TryGetPropertyValue("form", out var fn) ? _r.Str(fn, path + ".form") : null;
        string Id() => o.TryGetPropertyValue("id", out var n) ? _r.Str(n, path + ".id") : "";
        double N(string k) => _r.Num(_r.Required(o, k, path), $"{path}.{k}");
        switch (form)
        {
            case "shell":
            {
                _r.OnlyKnown(o, path, "form", "id", "base", "span", "t", "caps");
                var b = BasePart(_r.Str(_r.Required(o, "base", path), path + ".base"), path + ".base");
                var isLoft = _partKind[Side(b, "R")] == "loft";
                double s0 = 0, s1 = 1;
                if (o.TryGetPropertyValue("span", out var sp))
                {
                    if (!isLoft) throw new FormatException($"{path}.span: a blob shell has no span");
                    (s0, s1) = Span(sp, path + ".span");
                }
                if (o.TryGetPropertyValue("caps", out var cp)) Caps(cp, path + ".caps");
                return new KitForm { Kind = KitFormKind.Shell, Json = o, Id = Id(), Base = b, S0 = s0, S1 = s1,
                                     Keys = Keys(_r.Required(o, "t", path), path + ".t", s0), IsMass = true };
            }
            case "band":
            {
                _r.OnlyKnown(o, path, "form", "id", "base", "s", "w", "d");
                var b = BasePart(_r.Str(_r.Required(o, "base", path), path + ".base"), path + ".base");
                if (_partKind[Side(b, "R")] != "loft") throw new FormatException($"{path}.base: a band sits on a loft");
                return new KitForm { Kind = KitFormKind.Band, Json = o, Id = Id(), Base = b, BandS = N("s"), BandW = N("w"),
                                     BandD = N("d"), IsMass = true };
            }
            case "cut":
            {
                var kind = _r.Str(_r.Required(o, "kind", path), path + ".kind");
                // CUT <S or O part> (spec 3.1.5): Subtract is MASS only (fact 71), so a facet or membrane cut
                // would be refused by the species parser; refusing it here names the piece.
                if (kind is not ("slab" or "blob")) throw new FormatException($"{path}.kind: a cut is a slab or a blob, not '{kind}'");
                var known = SpeciesPartKeys.Concat(new[] { "form", "place", "in", "k" }).ToArray();
                _r.OnlyKnown(o, path, known);
                var place = ReadPlace(_r.Obj(_r.Required(o, "place", path), path + ".place"), path + ".place");
                Sizes(o, path, kind, place);
                return new KitForm { Kind = KitFormKind.Cut, Json = o, Id = Id(), PartKind = kind, Place = place,
                                     CutIn = o.TryGetPropertyValue("in", out var inn) ? _r.Str(inn, path + ".in") : "",
                                     CutK = o.TryGetPropertyValue("k", out var kn) ? _r.Num(kn, path + ".k") : 0 };
            }
            case "pad":
            {
                _r.OnlyKnown(o, path, "form", "id", "place", "step");
                var place = ReadPlace(_r.Obj(_r.Required(o, "place", path), path + ".place"), path + ".place");
                if (place.Mode != "seat") throw new FormatException($"{path}.place: a pad sits on a seat");
                var step = _r.Int(_r.Required(o, "step", path), path + ".step");
                if (step is < 1 or > 4) throw new FormatException($"{path}.step: pad steps are 1-4, not {step}");
                return new KitForm { Kind = KitFormKind.Pad, Json = o, Id = Id(), Place = place, PadStep = step, IsMass = true };
            }
            case "tube":
            {
                _r.OnlyKnown(o, path, "form", "id", "bone", "joint", "span", "t");
                var bone = Name(_r.Str(_r.Required(o, "bone", path), path + ".bone"), _bones, "bone", path + ".bone");
                var joint = Name(_r.Str(_r.Required(o, "joint", path), path + ".joint"), _joints, "joint", path + ".joint");
                var (s0, s1) = Span(_r.Required(o, "span", path), path + ".span");
                return new KitForm { Kind = KitFormKind.Tube, Json = o, Id = Id(), Bone = bone, Joint = joint, S0 = s0, S1 = s1,
                                     Keys = Keys(_r.Required(o, "t", path), path + ".t", s0), IsMass = true };
            }
            case "panel":
            {
                _r.OnlyKnown(o, path, "form", "id", "joint", "side", "top", "length", "width", "thick", "standoff", "flare", "scallop");
                var joint = Name(_r.Str(_r.Required(o, "joint", path), path + ".joint"), _joints, "joint", path + ".joint");
                if (!joint.StartsWith("leg.", StringComparison.Ordinal)) throw new FormatException($"{path}.joint: a panel hangs from a leg joint");
                var side = _r.Required(o, "side", path);
                if (side is JsonValue sv && sv.GetValueKind() == JsonValueKind.String)
                {
                    if (sv.GetValue<string>() is not ("front" or "back" or "outer"))
                        throw new FormatException($"{path}.side: '{sv.GetValue<string>()}' is not front|back|outer or degrees");
                }
                else _r.Num(side, path + ".side");
                foreach (var k in new[] { "top", "length", "width", "thick", "standoff", "flare" }) N(k);
                if (o.TryGetPropertyValue("scallop", out var sc) && _r.List(sc, path + ".scallop", _r.Num).Count != 2)
                    throw new FormatException($"{path}.scallop: [count, depth]");
                return new KitForm { Kind = KitFormKind.Panel, Json = o, Id = Id(), Joint = joint };
            }
            case "studs":
            {
                _r.OnlyKnown(o, path, "form", "id", "place", "n", "ds", "dang", "step", "r", "tip");
                var place = ReadPlace(_r.Obj(_r.Required(o, "place", path), path + ".place"), path + ".place");
                if (place.Mode == "seat") { N("ds"); N("dang"); }
                else if (place.Mode == "anchor") Vec3(_r.Required(o, "step", path), path + ".step", null);
                else throw new FormatException($"{path}.place: studs follow a seat or step from an anchor");
                var r = N("r");
                var tipTop = r;
                if (o.TryGetPropertyValue("tip", out var tn))
                {
                    var tip = _r.List(tn, path + ".tip", _r.Num);
                    if (tip.Count != 2) throw new FormatException($"{path}.tip: [top, bottom]");
                    tipTop = tip[0];
                }
                return new KitForm { Kind = KitFormKind.Studs, Json = o, Id = Id(), Place = place,
                                     StudCount = _r.Int(_r.Required(o, "n", path), path + ".n"), StudR = r, StudTipTop = tipTop };
            }
            case null:
            {
                var kind = o.TryGetPropertyValue("kind", out var kn) ? _r.Str(kn, path + ".kind")
                         : o.TryGetPropertyValue("gen", out var gn) ? "gen:" + _r.Str(gn, path + ".gen")
                         : throw new FormatException($"{path}: a part names a kit form (form) or a species kind (kind or gen)");
                if (kind is not ("loft" or "blob" or "slab" or "facet" or "membrane" or "gen:clump" or "gen:tines"))
                    throw new FormatException($"{path}.kind: '{kind}' is not a part kind");
                _r.OnlyKnown(o, path, SpeciesPartKeys.Concat(new[] { "place", "width" }).ToArray());
                KitPlace? place = o.TryGetPropertyValue("place", out var pn) ? ReadPlace(_r.Obj(pn, path + ".place"), path + ".place") : null;
                // A placed part's centre comes from its place; an absolute centre beside it would be a second,
                // contradicting answer to "where is it".
                if (place is not null && o.ContainsKey("center")) throw new FormatException($"{path}: a part with a place has no centre");
                Sizes(o, path, kind, place);
                var fuseDetail = o.TryGetPropertyValue("fuse", out var fu) && _r.Str(fu, path + ".fuse") == "detail";
                return new KitForm { Kind = KitFormKind.Part, Json = o, Id = Id(), PartKind = kind, Place = place,
                                     IsMass = kind is "loft" or "blob" or "slab" && !fuseDetail };
            }
            default:
                throw new FormatException($"{path}.form: '{form}' is not shell|band|cut|pad|tube|panel|studs");
        }
    }

    /// <summary>Reads and checks a part's size keys, every component (expressions included) evaluated with the
    /// anchor's R where there is one: a malformed expression fails the piece at load, not the builder later.</summary>
    private void Sizes(JsonObject o, string path, string kind, KitPlace? place)
    {
        var r = place is { Mode: "anchor" } ? AnchorR(place.Target) : (KitVec?)null;
        foreach (var key in new[] { "radii", "half", "rot" })
            if (o.TryGetPropertyValue(key, out var n)) Vec3(n, $"{path}.{key}", r);
        if (o.TryGetPropertyValue("ctrl", out var c))
        {
            var pts = _r.Arr(c, path + ".ctrl");
            if (pts.Count < 2) throw new FormatException($"{path}.ctrl: a loft needs at least 2 points");
            for (var i = 0; i < pts.Count; i++) Vec3(pts[i], $"{path}.ctrl[{i}]", r);
        }
        if (o.TryGetPropertyValue("spars", out var s))
        {
            var spars = _r.Arr(s, path + ".spars");
            for (var i = 0; i < spars.Count; i++)
            {
                var sp = _r.Arr(spars[i], $"{path}.spars[{i}]");
                for (var j = 0; j < sp.Count; j++) Vec3(sp[j], $"{path}.spars[{i}][{j}]", r);
            }
        }
        switch (kind)
        {
            case "blob" when !o.ContainsKey("radii"):
            case "slab" when !o.ContainsKey("half"):
            case "facet" when !o.ContainsKey("radius"):
            case "loft" when !o.ContainsKey("prof"):
                throw new FormatException($"{path}: a {kind} is missing its size ({kind switch { "blob" => "radii", "slab" => "half", "facet" => "radius", _ => "prof" }})");
            case "loft" when !o.ContainsKey("ctrl") && !o.ContainsKey("bone"):
                throw new FormatException($"{path}: a loft needs ctrl or bone");
            case "membrane" when !o.ContainsKey("spars") && !(place is { Mode: "seat" } && o.ContainsKey("width")):
                throw new FormatException($"{path}: a membrane needs spars, or a seat span and a width");
        }
        if (kind is not "loft" && place is null && !o.ContainsKey("center") && kind is not ("membrane" or "gen:clump" or "gen:tines"))
            throw new FormatException($"{path}: a {kind} needs a place (or a centre)");
    }

    private KitPlace ReadPlace(JsonObject o, string path)
    {
        string mode;
        string target;
        double s0 = 0, s1 = 0, standoff = 0, outv = 0;
        double? halfDepth = null;
        var dirWord = "";
        var dir = KitVec.Zero;
        var edge = "";
        if (o.ContainsKey("seat"))
        {
            mode = "seat";
            _r.OnlyKnown(o, path, "seat", "standoff", "halfDepth", "off");
            var seat = _r.Obj(o["seat"], path + ".seat");
            _r.OnlyKnown(seat, path + ".seat", "part", "s", "dir");
            target = BasePart(_r.Str(_r.Required(seat, "part", path + ".seat"), path + ".seat.part"), path + ".seat.part");
            var sn = _r.Required(seat, "s", path + ".seat");
            if (sn is JsonArray) (s0, s1) = Span(sn, path + ".seat.s");
            else s0 = s1 = _r.Num(sn, path + ".seat.s");
            var dn = _r.Required(seat, "dir", path + ".seat");
            if (dn is JsonValue dv && dv.GetValueKind() == JsonValueKind.String)
            {
                dirWord = dv.GetValue<string>();
                dir = dirWord switch
                {
                    "front" => new KitVec(1, 0, 0), "back" => new KitVec(-1, 0, 0), "outer" => new KitVec(0, 0, 1),
                    "top" => new KitVec(0, 1, 0),
                    _ => throw new FormatException($"{path}.seat.dir: '{dirWord}' is not front|back|outer|top or [x,y,z]"),
                };
            }
            else
            {
                dir = Vec3(dn, path + ".seat.dir", null);
                if (dir.Length < 1e-9) throw new FormatException($"{path}.seat.dir: a zero direction");
                dir = dir.Normalized();
            }
            standoff = o.TryGetPropertyValue("standoff", out var so) ? _r.Num(so, path + ".standoff") : 0;
            if (o.TryGetPropertyValue("halfDepth", out var hd)) halfDepth = _r.Num(hd, path + ".halfDepth");
        }
        else if (o.ContainsKey("anchor"))
        {
            mode = "anchor";
            _r.OnlyKnown(o, path, "anchor", "off");
            target = _r.Str(o["anchor"], path + ".anchor");
            if (target is not ("head" or "hand.X" or "hand.R" or "hand.L" or "foot.X" or "foot.R" or "foot.L"))
                throw new FormatException($"{path}.anchor: '{target}' is not head, hand.X or foot.X (D73)");
        }
        else if (o.ContainsKey("joint"))
        {
            mode = "joint";
            _r.OnlyKnown(o, path, "joint", "off");
            target = Name(_r.Str(o["joint"], path + ".joint"), _joints, "joint", path + ".joint");
        }
        else if (o.ContainsKey("panelEdge"))
        {
            mode = "panelEdge";
            _r.OnlyKnown(o, path, "panelEdge", "edge", "out");
            target = _r.Str(o["panelEdge"], path + ".panelEdge");
            edge = _r.Str(_r.Required(o, "edge", path), path + ".edge");
            if (edge != "bottom") throw new FormatException($"{path}.edge: only the bottom edge carries a hem");
            outv = _r.Num(_r.Required(o, "out", path), path + ".out");
        }
        else throw new FormatException($"{path}: a place is a seat, an anchor, a joint or a panelEdge");
        var r = mode == "anchor" ? AnchorR(target) : (KitVec?)null;
        var off = o.TryGetPropertyValue("off", out var on) ? Vec3(on, path + ".off", r) : KitVec.Zero;
        return new KitPlace(mode, target, s0, s1, dirWord, dir, standoff, halfDepth, off, edge, outv, o);
    }

    /// <summary>The radii R stands for at a named anchor, at the standard build and round head: what the lints
    /// evaluate expressions with. The builder evaluates the same text per build and head.</summary>
    private KitVec AnchorR(string anchor)
    {
        var part = anchor == "head" ? "head" : Side(anchor, "R");
        return _blobRadii.TryGetValue(part, out var r) ? r : new KitVec(0, 0, 0);
    }

    private KitVec Vec3(JsonNode? n, string path, KitVec? r)
    {
        var a = _r.Arr(n, path);
        if (a.Count != 3) throw _r.Bad(path, "an [x, y, z] triple", n);
        return new KitVec(KitExpr.Eval(a[0], path + "[0]", r), KitExpr.Eval(a[1], path + "[1]", r), KitExpr.Eval(a[2], path + "[2]", r));
    }

    private (double, double) Span(JsonNode? n, string path)
    {
        var a = _r.List(n, path, _r.Num);
        if (a.Count != 2 || a[0] < 0 || a[1] > 1 || a[0] >= a[1]) throw new FormatException($"{path}: a span is [s0, s1] with 0 <= s0 < s1 <= 1");
        return (a[0], a[1]);
    }

    private void Caps(JsonNode? n, string path)
    {
        var a = _r.StrList(n, path);
        if (a.Count != 2 || a.Any(c => c is not ("round" or "point" or "flat")))
            throw new FormatException($"{path}: caps are [start, end] of round|point|flat");
    }

    /// <summary>A number (uniform) or [[s, v], ...] keys, sorted by s.</summary>
    private IReadOnlyList<(double, double)> Keys(JsonNode n, string path, double s0)
    {
        if (n is JsonValue) return new[] { (s0, _r.Num(n, path)) };
        var keys = _r.List(n, path, (e, ep) =>
        {
            var pair = _r.List(e, ep, _r.Num);
            if (pair.Count != 2) throw new FormatException($"{ep}: a key is [s, value]");
            return (pair[0], pair[1]);
        });
        if (keys.Count == 0) throw new FormatException($"{path}: at least one key");
        return keys.OrderBy(k => k.Item1).ToArray();
    }

    private string BasePart(string name, string path)
        => _baseParts.Contains(Side(name, "R")) ? name : throw new FormatException($"{path}: '{name}' is not a base part");

    private static string Name(string name, HashSet<string> known, string what, string path)
        => known.Contains(Side(name, "R")) ? name : throw new FormatException($"{path}: '{name}' is not a {what} of the base body");

    /// <summary>A reference written for the right side (".X") on a given side.</summary>
    private static string Side(string name, string side) => name.Replace(".X", "." + side, StringComparison.Ordinal);

    // ---- families -----------------------------------------------------------------------------------------

    private IReadOnlyDictionary<string, IReadOnlyDictionary<string, KitFamily>> ReadFamilies(JsonObject o)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, KitFamily>>(StringComparer.Ordinal);
        foreach (var (slot, sn) in _r.Entries(o))
        {
            if (!KitCatalog.DefaultSlot.ContainsKey(slot))
            {
                Notice($"families.{slot}: not an armor slot (helmet, chestplate, gauntlets, leggings, boots), ignored");
                continue;
            }
            var fams = new Dictionary<string, KitFamily>(StringComparer.Ordinal);
            foreach (var (name, fnode) in _r.Entries(_r.Obj(sn, "families." + slot)))
            {
                var path = $"families.{slot}.{name}";
                try
                {
                    fams[name] = ReadFamily(slot, name, _r.Obj(fnode, path), path);
                }
                catch (FormatException e)
                {
                    Notice($"{path}: invalid: {e.Message}");
                    fams[name] = new KitFamily
                    {
                        EquipSlot = slot, Name = name, Weight = "", BaseMaterial = "",
                        Steps = new Dictionary<int, IReadOnlyList<string>>(),
                        Replaces = new Dictionary<int, IReadOnlyList<(string, IReadOnlyList<string>)>>(),
                        Variants = Array.Empty<KitVariant>(), Signature = Array.Empty<string>(), InvalidReason = e.Message,
                    };
                }
            }
            result[slot] = fams;
        }
        return result;
    }

    private KitFamily ReadFamily(string slot, string name, JsonObject o, string path)
    {
        _r.OnlyKnown(o, path, "weight", "baseMaterial", "armSplayDeg", "steps", "replaces", "variants", "signature");
        var weight = _r.Str(_r.Required(o, "weight", path), path + ".weight");
        if (weight is not ("robes" or "light" or "medium" or "heavy")) throw new FormatException($"{path}.weight: '{weight}' is not robes|light|medium|heavy");
        // The splay is the chest's bulk cue (D31): only the chest family sets it, so it is required there and
        // meaningless elsewhere.
        double splay = 0;
        if (slot == "chestplate") splay = _r.Num(_r.Required(o, "armSplayDeg", path), path + ".armSplayDeg");
        else if (o.ContainsKey("armSplayDeg")) Notice($"{path}.armSplayDeg: only a chest family sets the arm splay, ignored");

        var steps = new Dictionary<int, IReadOnlyList<string>>();
        var stepsObj = _r.Obj(_r.Required(o, "steps", path), path + ".steps");
        foreach (var (k, v) in _r.Entries(stepsObj))
        {
            if (k is not ("1" or "2" or "3" or "4")) throw new FormatException($"{path}.steps.{k}: steps are 1-4");
            steps[int.Parse(k, CultureInfo.InvariantCulture)] = _r.StrList(v, $"{path}.steps.{k}");
        }
        var replaces = new Dictionary<int, IReadOnlyList<(string, IReadOnlyList<string>)>>();
        foreach (var (k, v) in _r.Entries(_r.Obj(_r.Required(o, "replaces", path), path + ".replaces")))
        {
            if (k is not ("1" or "2" or "3" or "4")) throw new FormatException($"{path}.replaces.{k}: steps are 1-4");
            var list = new List<(string, IReadOnlyList<string>)>();
            foreach (var (old, nn) in _r.Entries(_r.Obj(v, $"{path}.replaces.{k}")))
                list.Add((old, nn is JsonArray ? _r.StrList(nn, $"{path}.replaces.{k}.{old}") : new[] { _r.Str(nn, $"{path}.replaces.{k}.{old}") }));
            replaces[int.Parse(k, CultureInfo.InvariantCulture)] = list;
        }
        var variants = _r.List(_r.Required(o, "variants", path), path + ".variants", (n, vp) =>
        {
            var vo = _r.Obj(n, vp);
            _r.OnlyKnown(vo, vp, "id", "add", "remove", "minStep");
            return new KitVariant(_r.Str(_r.Required(vo, "id", vp), vp + ".id"), _r.StrList(_r.Required(vo, "add", vp), vp + ".add"),
                                  _r.StrList(_r.Required(vo, "remove", vp), vp + ".remove"),
                                  vo.TryGetPropertyValue("minStep", out var ms) ? _r.Int(ms, vp + ".minStep") : 1);
        });
        return new KitFamily
        {
            EquipSlot = slot, Name = name, Weight = weight,
            BaseMaterial = _r.Str(_r.Required(o, "baseMaterial", path), path + ".baseMaterial"), ArmSplayDeg = splay,
            Steps = steps, Replaces = replaces, Variants = variants,
            Signature = _r.StrList(_r.Required(o, "signature", path), path + ".signature"),
        };
    }

    // ---- D84: sides, slots, layers, groups ----------------------------------------------------------------

    private IReadOnlyDictionary<string, KitPiece> Resolve(List<Authored> authored,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, KitFamily>> families, KitLayering layering)
    {
        // Duplicates: two definitions of one id, or a ".X" pair and a one-sided definition of one of its sides,
        // would make "which one" a load-order question (D28). Both are invalid, with one notice.
        var finalOwners = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var i = 0; i < authored.Count; i++)
            foreach (var id in KitCatalog.Expand(authored[i].Id))
                (finalOwners.TryGetValue(id, out var l) ? l : finalOwners[id] = new List<int>()).Add(i);
        var duplicate = new HashSet<int>();
        foreach (var (id, owners) in finalOwners.Where(kv => kv.Value.Count > 1))
        {
            Notice($"pieces: '{id}' is defined {owners.Count} times ({string.Join(", ", owners.Select(o => authored[o].Id))}); every definition is invalid");
            duplicate.UnionWith(owners);
        }
        var byAuthored = new Dictionary<string, Authored>(StringComparer.Ordinal);
        for (var i = 0; i < authored.Count; i++)
            if (!duplicate.Contains(i)) byAuthored.TryAdd(authored[i].Id, authored[i]);

        // Which families use each authored piece, and what each replacement replaces (the D84 inheritance).
        var users = new Dictionary<string, List<(string Slot, string Family)>>(StringComparer.Ordinal);
        var replacedBy = new Dictionary<string, string>(StringComparer.Ordinal);
        string AuthoredOf(string reference)
        {
            if (byAuthored.ContainsKey(reference)) return reference;
            foreach (var suffix in new[] { ".R", ".L" })
                if (reference.EndsWith(suffix, StringComparison.Ordinal) && byAuthored.ContainsKey(reference[..^2] + ".X"))
                    return reference[..^2] + ".X";
            return reference;
        }
        foreach (var (slot, fams) in families)
            foreach (var (name, f) in fams)
            {
                void Use(string reference)
                {
                    var a = AuthoredOf(reference);
                    var list = users.TryGetValue(a, out var l) ? l : users[a] = new List<(string Slot, string Family)>();
                    if (!list.Contains((slot, name))) list.Add((slot, name));
                }
                foreach (var ids in f.Steps.Values) foreach (var id in ids) Use(id);
                foreach (var reps in f.Replaces.Values)
                    foreach (var (old, news) in reps)
                    {
                        Use(old);
                        foreach (var n in news)
                        {
                            Use(n);
                            var na = AuthoredOf(n);
                            var oa = AuthoredOf(old);
                            if (replacedBy.TryGetValue(na, out var prior) && prior != oa)
                                Notice($"families.{slot}.{name}: '{n}' replaces both '{prior}' and '{old}', so what it inherits is ambiguous");
                            else replacedBy[na] = oa;
                        }
                    }
                foreach (var v in f.Variants) { foreach (var id in v.Add) Use(id); foreach (var id in v.Remove) Use(id); }
            }

        string? SlotOf(Authored a, int depth = 0)
        {
            if (a.Slot is not null) return a.Slot;
            if (depth < 8 && replacedBy.TryGetValue(a.Id, out var old) && byAuthored.TryGetValue(old, out var oa)) return SlotOf(oa, depth + 1);
            if (!users.TryGetValue(a.Id, out var u) || u.Count == 0) return null;
            var equip = u[0].Slot;
            if (equip == "gauntlets")
            {
                // D84: a gauntlets piece is HANDS when it sits on the hand blob or covers it, FOREARMS otherwise.
                var onHand = a.Covers?.StartsWith("hand.", StringComparison.Ordinal) == true
                          || a.Forms.Any(f => f.Place is { Mode: "anchor" } p && p.Target.StartsWith("hand.", StringComparison.Ordinal)
                                           || f.Kind == KitFormKind.Shell && f.Base.StartsWith("hand.", StringComparison.Ordinal));
                return onHand ? "HANDS" : "FOREARMS";
            }
            return KitCatalog.DefaultSlot[equip];
        }
        int? LayerOf(Authored a, int depth = 0)
            => a.Layer ?? (depth < 8 && replacedBy.TryGetValue(a.Id, out var old) && byAuthored.TryGetValue(old, out var oa) ? LayerOf(oa, depth + 1) : null);
        string? GroupOf(Authored a, int depth = 0)
            => a.Group ?? (depth < 8 && replacedBy.TryGetValue(a.Id, out var old) && byAuthored.TryGetValue(old, out var oa) ? GroupOf(oa, depth + 1) : null);

        var result = new Dictionary<string, KitPiece>(StringComparer.Ordinal);
        for (var i = 0; i < authored.Count; i++)
        {
            var a = authored[i];
            var invalid = duplicate.Contains(i) ? $"'{a.Id}' is defined more than once" : a.Invalid;
            var slot = invalid is null ? SlotOf(a) : null;
            var layer = invalid is null ? LayerOf(a) : null;
            if (invalid is null && slot is null)
            {
                invalid = "its visual slot does not resolve (D84: write one, or use it in a family or as a replacement)";
                Notice($"pieces[{a.Id}]: invalid: {invalid}");
            }
            if (invalid is null && layer is null)
            {
                invalid = "it names no layer and replaces nothing it could inherit one from";
                Notice($"pieces[{a.Id}]: invalid: {invalid}");
            }
            var famUsers = users.TryGetValue(a.Id, out var us) ? us : new List<(string Slot, string Family)>();
            var equips = famUsers.Select(u => u.Slot).Distinct().ToArray();
            if (equips.Length > 1)
                Notice($"pieces[{a.Id}]: used by families of {string.Join(" and ", equips)}; a piece belongs to one equipment slot (its exemption and glint slot key on it)");
            var resolvedSlot = slot ?? "";
            foreach (var id in KitCatalog.Expand(a.Id))
            {
                var side = a.Id.EndsWith(".X", StringComparison.Ordinal) ? id[^1..] : "";
                if (result.ContainsKey(id)) continue;   // a duplicate's second definition: already reported
                result[id] = new KitPiece
                {
                    Id = id, AuthoredId = a.Id, Side = side, Slot = resolvedSlot, Layer = layer ?? 0, Surface = a.Surface,
                    Material = a.Material, Group = invalid is null ? GroupOf(a) : a.Group,
                    FirstPerson = a.FirstPerson ?? FirstPersonDefault(resolvedSlot),
                    Covers = a.Covers is null ? null : side.Length > 0 ? Side(a.Covers, side) : a.Covers,
                    EquipSlot = equips.Length > 0 ? equips[0] : "",
                    Families = famUsers.Select(u => $"{u.Slot}.{u.Family}").ToArray(),
                    Parts = a.Parts, Forms = a.Forms, InvalidReason = invalid,
                };
            }
        }
        return result;
    }

    private static bool FirstPersonDefault(string slot) => slot is "UPPER_ARMS" or "FOREARMS" or "HANDS" or "WRIST" or "FINGER";

    // ---- hide rules ---------------------------------------------------------------------------------------

    private IReadOnlyList<KitHideRule> ReadHideRules(JsonArray arr, IReadOnlyDictionary<string, KitPiece> pieces)
    {
        var rules = new List<KitHideRule>();
        for (var i = 0; i < arr.Count; i++)
        {
            var path = $"hideRules[{i}]";
            var o = _r.Obj(arr[i], path);
            _r.OnlyKnown(o, path, "hider", "hides");
            var hider = _r.Str(_r.Required(o, "hider", path), path + ".hider");
            var hides = _r.StrList(_r.Required(o, "hides", path), path + ".hides");
            string? invalid = null;
            foreach (var sel in hides.Prepend(hider))
                if (!pieces.Values.Any(p => KitCatalog.Matches(sel, p)))
                    invalid ??= $"'{sel}' names no piece (a selector is group:<name> or piece:<id>)";
            rules.Add(new KitHideRule(hider, hides, invalid));
        }
        // The rounds of HiddenAmong settle only if no piece can (through any chain of rules) hide a piece that
        // hides it: every rule on such a cycle is refused, so a cycle shows as a notice instead of a look that
        // flickers between two answers.
        var edges = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var rule in rules.Where(r => r.InvalidReason is null))
            foreach (var h in pieces.Values.Where(p => KitCatalog.Matches(rule.Hider, p)))
                foreach (var t in pieces.Values.Where(p => rule.Hides.Any(s => KitCatalog.Matches(s, p))))
                    (edges.TryGetValue(h.Id, out var set) ? set : edges[h.Id] = new HashSet<string>(StringComparer.Ordinal)).Add(t.Id);
        var onCycle = new HashSet<string>(StringComparer.Ordinal);
        foreach (var start in edges.Keys)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<string>(edges[start]);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n == start) { onCycle.Add(start); break; }
                if (!seen.Add(n) || !edges.TryGetValue(n, out var next)) continue;
                foreach (var m in next) stack.Push(m);
            }
        }
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule.InvalidReason is null && pieces.Values.Any(p => onCycle.Contains(p.Id) && KitCatalog.Matches(rule.Hider, p)
                                                                   && rule.Hides.Any(s => pieces.Values.Any(q => onCycle.Contains(q.Id) && KitCatalog.Matches(s, q)))))
                rules[i] = rule with { InvalidReason = "the rules could hide its own hider (a cycle), so it is refused" };
            if (rules[i].InvalidReason is { } why) Notice($"hideRules[{i}] ({rule.Hider}): invalid: {why}");
        }
        return rules;
    }

    // ---- lints ----------------------------------------------------------------------------------------------

    /// <summary>Every name the kit refers to exists once: family references, hair and beard lists, the player's
    /// identity, panelEdge targets.</summary>
    private void LintIdentity(KitCatalog kit)
    {
        bool Exists(string reference) => KitCatalog.Expand(reference).All(kit.Pieces.ContainsKey);
        foreach (var (name, list) in kit.Hair.Concat(kit.Beards))
            foreach (var id in list.Where(id => !Exists(id)))
                Notice($"hair/beards.{name}: '{id}' is not a piece");
        var pl = kit.Player;
        if (!kit.Builds.ContainsKey(pl.Build)) Notice($"player.build: '{pl.Build}' is not a build");
        if (!kit.Heads.ContainsKey(pl.Head)) Notice($"player.head: '{pl.Head}' is not a head");
        if (!kit.Hair.ContainsKey(pl.Hair)) Notice($"player.hair: '{pl.Hair}' is not a hair form");
        if (!kit.Beards.ContainsKey(pl.Beard)) Notice($"player.beard: '{pl.Beard}' is not a beard");
        if (pl.Skin < 0 || pl.Skin >= kit.SkinTones.Count) Notice($"player.skin: {pl.Skin} is not an index into tones.skin");
        if (pl.HairTone < 0 || pl.HairTone >= kit.HairTones.Count) Notice($"player.hairTone: {pl.HairTone} is not an index into tones.hair");
        foreach (var p in kit.Pieces.Values.Where(p => p.InvalidReason is null))
        {
            foreach (var f in p.Forms.Where(f => f.Place is { Mode: "panelEdge" }))
                if (!kit.Pieces.TryGetValue(Side(f.Place!.Target, p.Side.Length > 0 ? p.Side : "R"), out var host)
                    || host.Forms.All(h => h.Kind != KitFormKind.Panel))
                    Notice($"pieces[{p.Id}]: panelEdge '{f.Place!.Target}' is not a piece with a panel");
            // Spec 3.1.5 CUT: the carved part is the form named by in, else the piece's first MASS form; a cut
            // with nothing MASS to carve is a lint error (the subtract would have no join to carve, fact 71).
            foreach (var cut in p.Forms.Where(f => f.Kind == KitFormKind.Cut))
            {
                var carved = cut.CutIn.Length > 0 ? p.Forms.FirstOrDefault(f => f.Id == cut.CutIn) : p.Forms.FirstOrDefault(f => f.IsMass);
                if (carved is null || !carved.IsMass)
                    Notice($"pieces[{p.Id}]: a cut has no MASS form to carve{(cut.CutIn.Length > 0 ? $" ('{cut.CutIn}' is not one)" : "")}");
            }
            // D84: SHOULDERS holds only pads and pauldrons, all in group shoulder (the envelope's exemption keys on
            // the slot, so a group-less lame there would be exempt by accident of naming).
            if (p.Slot == "SHOULDERS" && p.Group != "shoulder") Notice($"pieces[{p.Id}]: a SHOULDERS piece must be in hide group shoulder");
            // Smaller call 5: shoulders and hems come from the chest item, hip pieces from the leggings.
            if ((p.Slot == "SHOULDERS" || p.Group is "hem.front" or "hem.chest") && p.EquipSlot != "chestplate")
                Notice($"pieces[{p.Id}]: shoulders and chest hems ({p.Group ?? p.Slot}) belong to a chestplate family, not '{p.EquipSlot}'");
            if (p.Group == "hem.legs" && p.EquipSlot != "leggings")
                Notice($"pieces[{p.Id}]: hem.legs pieces belong to a leggings family, not '{p.EquipSlot}'");
            if (p.EquipSlot == "gauntlets" && p.Group != "gauntlets")
                Notice($"pieces[{p.Id}]: every gauntlets piece is in hide group gauntlets (it hides a robe's cuff)");
        }
    }

    /// <summary>Steps 1-4, references, replacements, variants and the no-borrowing half of T14.</summary>
    private void LintFamilies(KitCatalog kit)
    {
        bool Exists(string reference) => KitCatalog.Expand(reference).All(kit.Pieces.ContainsKey);
        var signatureOwner = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null))
                foreach (var s in f.Signature.SelectMany(KitCatalog.Expand))
                    signatureOwner.TryAdd(s, $"{slot}.{name}");

        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null))
            {
                var path = $"families.{slot}.{name}";
                for (var k = 1; k <= 4; k++)
                    if (!f.Steps.ContainsKey(k)) Notice($"{path}.steps: step {k} is missing (every family has steps 1-4)");
                var all = f.Steps.Values.SelectMany(x => x)
                    .Concat(f.Replaces.Values.SelectMany(r => r.SelectMany(x => x.New.Prepend(x.Old))))
                    .Concat(f.Variants.SelectMany(v => v.Add.Concat(v.Remove))).Concat(f.Signature);
                foreach (var id in all.Distinct().Where(id => !Exists(id)))
                    Notice($"{path}: '{id}' is not a piece");

                // First step at which each piece is added (by a step's list or as a replacement).
                var firstStep = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var k = 1; k <= 4; k++)
                {
                    var added = (f.Steps.TryGetValue(k, out var a) ? a : Array.Empty<string>())
                        .Concat(f.Replaces.TryGetValue(k, out var r) ? r.SelectMany(x => x.New) : Array.Empty<string>())
                        .SelectMany(KitCatalog.Expand);
                    foreach (var id in added)
                        if (!firstStep.TryAdd(id, k)) Notice($"{path}: '{id}' is added at step {firstStep[id]} and again at step {k}");
                }
                for (var k = 2; k <= 4; k++)
                {
                    var before = kit.PiecesFor(f, k - 1, -1);
                    var after = kit.PiecesFor(f, k, -1);
                    if (before.SequenceEqual(after)) Notice($"{path}: step {k} adds and replaces nothing (tier carries structure, D17)");
                }
                if (f.Replaces.TryGetValue(1, out _)) Notice($"{path}.replaces.1: step 1 has nothing to replace");
                foreach (var (k, reps) in f.Replaces)
                {
                    var prior = kit.PiecesFor(f, k - 1, -1);
                    foreach (var (old, _) in reps)
                        if (!KitCatalog.Expand(old).All(prior.Contains))
                            Notice($"{path}.replaces.{k}: '{old}' is not present before step {k}");
                }
                var vids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var v in f.Variants)
                {
                    if (!vids.Add(v.Id)) Notice($"{path}.variants: '{v.Id}' is defined twice");
                    if (v.MinStep is < 1 or > 4) Notice($"{path}.variants.{v.Id}: minStep {v.MinStep} is not 1-4");
                    // A variant applies from its minStep, so a piece the family's steps add later would appear early:
                    // a heavy step-2 variant with the great pauldron would claim T4 at T2 (T14's no-borrowing half).
                    foreach (var id in v.Add.SelectMany(KitCatalog.Expand))
                        if (firstStep.TryGetValue(id, out var k) && k > v.MinStep)
                            Notice($"{path}.variants.{v.Id}: adds '{id}', a step-{k} piece, from step {v.MinStep}");
                }
                foreach (var s in f.Signature.SelectMany(KitCatalog.Expand))
                    if (!firstStep.ContainsKey(s)) Notice($"{path}.signature: '{s}' is not added by any of this family's steps");

                // No borrowing (T14): a signature piece appears in no other family, by step, replacement or variant.
                foreach (var id in all.SelectMany(KitCatalog.Expand).Distinct())
                    if (signatureOwner.TryGetValue(id, out var owner) && owner != $"{slot}.{name}")
                        Notice($"{path}: uses '{id}', the signature of {owner} (no family borrows another's read)");
            }
    }

    /// <summary>
    /// D72, D80, spec 3.1.3: every shell at least tMin thick at every key and at least k/4 + 0.004 where its span
    /// crosses a base join (the fillet bulge a thinner shell would sink under); every band at least bandMin proud.
    /// </summary>
    private void LintLayering(KitCatalog kit)
    {
        var tMin = kit.Layering.TMin;
        foreach (var p in kit.Pieces.Values.Where(p => p.InvalidReason is null && p.Side != "L"))
            foreach (var f in p.Forms)
            {
                if (f.Kind == KitFormKind.Shell)
                {
                    foreach (var (s, t) in f.Keys.Where(k => k.V < tMin - 1e-9))
                        Notice($"pieces[{p.AuthoredId}]: shell on {f.Base} is {F(t)} thick at s {F(s)}, under tMin {F(tMin)}");
                    var basePart = Side(f.Base, "R");
                    foreach (var (end, k) in JoinsCrossed(basePart, f.S0, f.S1))
                    {
                        var t = f.ValueAt(end);
                        var need = k / 4 + 0.004;
                        if (t < need - 1e-9)
                            Notice($"pieces[{p.AuthoredId}]: shell on {f.Base} is {F(t)} thick where it crosses a join of k {F(k)} at s {F(end)}, under k/4 + 0.004 = {F(need)}");
                    }
                }
                if (f.Kind == KitFormKind.Band && f.BandD < kit.Layering.BandMin - 1e-9)
                    Notice($"pieces[{p.AuthoredId}]: band on {f.Base} stands {F(f.BandD)} proud, under bandMin {F(kit.Layering.BandMin)}");
            }
    }

    /// <summary>The base joins a shell's span crosses, as (the shell's s at the join, the join's k): a loft's own
    /// join at its start, the joins of the parts attached at either end, and a blob's own join.</summary>
    private IEnumerable<(double End, double K)> JoinsCrossed(string part, double s0, double s1)
    {
        if (_partKind.TryGetValue(part, out var kind) && kind == "blob")
        {
            if (_joins.TryGetValue(part, out var own)) yield return (0, own.K);
            yield break;
        }
        if (s0 <= 1e-9 && _joins.TryGetValue(part, out var j)) yield return (0, j.K);
        if (!_partBone.TryGetValue(part, out var bone) || !_boneCtrl.TryGetValue(bone, out var ctrl)) yield break;
        var first = ctrl[0];
        var last = ctrl[^1];
        foreach (var (child, join) in _joins.Where(kv => kv.Value.Parent == part))
        {
            // The end a child attaches to is the end its root is nearest: legs at the torso's base, the neck and
            // arms at its top, the hand and foot at their limb's tip.
            var root = ChildRoot(child);
            if (root is null) continue;
            var atStart = (root.Value - first).Length < (root.Value - last).Length;
            if (atStart && s0 <= 1e-9) yield return (0, join.K);
            if (!atStart && s1 >= 1 - 1e-9) yield return (1, join.K);
        }
    }

    private KitVec? ChildRoot(string child)
    {
        if (!_partBone.TryGetValue(child, out var bone) || !_boneCtrl.TryGetValue(bone, out var ctrl)) return null;
        // A blob centred on a bone point sits at that bone's tip when its s is past halfway (the hand at the arm's
        // s 1); a loft starts at its bone's first point.
        return _partKind.TryGetValue(child, out var k) && k == "blob" && _blobS.TryGetValue(child, out var s) && s >= 0.5 ? ctrl[^1] : ctrl[0];
    }

    /// <summary>
    /// D17's visibility rule, statically: a seated part a step ADDS stands at least visibleStep proud of the surface
    /// it sits on, so its standoff plus its full depth along the seat's direction must reach visibleStep. (T4's close
    /// half measures the meshes; this catches a design that cannot pass before anything is meshed.)
    /// </summary>
    private void LintSeated(KitCatalog kit)
    {
        var stepAdded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in kit.Families.Values.SelectMany(x => x.Values).Where(f => f.InvalidReason is null))
            for (var k = 2; k <= 4; k++)
            {
                if (f.Steps.TryGetValue(k, out var a)) foreach (var id in a.SelectMany(KitCatalog.Expand)) stepAdded.Add(id);
                if (f.Replaces.TryGetValue(k, out var r)) foreach (var id in r.SelectMany(x => x.New).SelectMany(KitCatalog.Expand)) stepAdded.Add(id);
            }
        foreach (var p in kit.Pieces.Values.Where(p => p.InvalidReason is null && p.Side != "L" && stepAdded.Contains(p.Id)))
            foreach (var f in p.Forms)
            {
                if (f.Place is not { Mode: "seat" } place) continue;
                var proud = KitLints.SeatedProud(f, place);
                if (proud is null)
                    Notice($"pieces[{p.AuthoredId}]: a seated {f.PartKind} needs place.halfDepth (its depth along the seat cannot be read)");
                else if (proud < kit.Layering.VisibleStep - 1e-9)
                    Notice($"pieces[{p.AuthoredId}]: stands {F(proud.Value)} proud of its seat (standoff plus its depth along {place.DirWord}{(place.DirWord.Length == 0 ? "the seat's direction" : "")}), under visibleStep {F(kit.Layering.VisibleStep)}");
            }
    }

    /// <summary>
    /// Spec 3.1.3: two layer-1 shells never share a part span, within one family at any step and variant (the slot
    /// owns its parts) and across families of different slots, so the only overlaps are a layer-2 shell over a
    /// layer-1 one, which the effective t resolves.
    /// </summary>
    private void LintLayerOneOverlap(KitCatalog kit)
    {
        IEnumerable<(KitPiece P, KitForm F, string Part)> Shells(IEnumerable<string> ids)
            => ids.Where(kit.Pieces.ContainsKey).Select(id => kit.Pieces[id])
                  .Where(p => p.InvalidReason is null && p.Layer == 1)
                  .SelectMany(p => p.Forms.Where(f => f.Kind == KitFormKind.Shell)
                                          .Select(f => (p, f, p.Side.Length > 0 ? Side(f.Base, p.Side) : Side(f.Base, "R"))));
        bool Overlap(KitForm a, KitForm b) => Math.Min(a.S1, b.S1) - Math.Max(a.S0, b.S0) > 1e-9;
        var reported = new HashSet<string>(StringComparer.Ordinal);
        void Check(IEnumerable<string> ids, string where)
        {
            var shells = Shells(ids).ToArray();
            for (var i = 0; i < shells.Length; i++)
                for (var j = i + 1; j < shells.Length; j++)
                    if (shells[i].P.Id != shells[j].P.Id && shells[i].Part == shells[j].Part && Overlap(shells[i].F, shells[j].F))
                    {
                        var key = string.CompareOrdinal(shells[i].P.AuthoredId, shells[j].P.AuthoredId) < 0
                            ? $"{shells[i].P.AuthoredId}|{shells[j].P.AuthoredId}" : $"{shells[j].P.AuthoredId}|{shells[i].P.AuthoredId}";
                        if (reported.Add(key))
                            Notice($"{where}: layer-1 shells {shells[i].P.AuthoredId} and {shells[j].P.AuthoredId} share a span of {shells[i].Part}");
                    }
        }
        // Across slots: every layer-1 shell any family of one slot can show against every one of another slot's.
        // (Within one slot a replacement and its predecessor share a span by design, never at one step.)
        var bySlot = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null))
                for (var step = 1; step <= 4; step++)
                {
                    var variants = f.VariantsAt(step);
                    for (var v = variants.Count == 0 ? -1 : 0; v < Math.Max(variants.Count, 0); v++)
                    {
                        var ids = kit.PiecesFor(f, step, v);
                        Check(ids, $"families.{slot}.{name} step {step}{(v >= 0 ? $" {variants[v].Id}" : "")}");
                        (bySlot.TryGetValue(slot, out var set) ? set : bySlot[slot] = new HashSet<string>(StringComparer.Ordinal)).UnionWith(ids);
                    }
                }
        var slots = bySlot.Keys.ToArray();
        for (var i = 0; i < slots.Length; i++)
            for (var j = i + 1; j < slots.Length; j++)
                foreach (var a in Shells(bySlot[slots[i]]))
                    foreach (var b in Shells(bySlot[slots[j]]))
                        if (a.Part == b.Part && Overlap(a.F, b.F) && reported.Add($"{a.P.AuthoredId}|{b.P.AuthoredId}"))
                            Notice($"{slots[i]} and {slots[j]}: layer-1 shells {a.P.AuthoredId} and {b.P.AuthoredId} share a span of {a.Part}");
    }
}

/// <summary>
/// The kit's numeric checks, public so KitCatalogTests can run each on a fixture and see it fail. Each returns
/// one line per failure; empty is green. The parser runs the same functions, so a shipped kit that breaks one
/// loads with the same lines as notices.
/// </summary>
public static class KitLints
{
    /// <summary>
    /// Spec 3.1.2, D78: base's arm.R controls are arms.hangCtrl rotated bindSplayDeg OUTWARD (toward +z for the
    /// right arm) about the body's forward (x) axis through the shoulder (hangCtrl[0]), to 0.001. The piece builder
    /// authors every arm-chain form in the hanging frame and turns it by this same rotation, so a base row that
    /// drifted from it would put every sleeve, bracer and pad beside the arm instead of on it.
    /// </summary>
    public static IReadOnlyList<string> BindIsTheRotatedHang(KitCatalog kit)
        => BindIsTheRotatedHang(kit.Base, kit.HangCtrl, kit.BindSplayDeg);

    public static IReadOnlyList<string> BindIsTheRotatedHang(JsonObject baseRow, IReadOnlyList<KitVec> hang, double bindSplayDeg)
    {
        var lines = new List<string>();
        var arm = (baseRow["bones"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(b => (string?)b["id"] == "arm.R");
        if (arm?["ctrl"] is not JsonArray ctrl || ctrl.Count != hang.Count)
        {
            lines.Add($"base.bones[arm.R].ctrl: expected {hang.Count} controls, one per arms.hangCtrl point");
            return lines;
        }
        var a = bindSplayDeg * Math.PI / 180.0;
        var pivot = hang[0];
        for (var i = 0; i < hang.Count; i++)
        {
            var d = hang[i] - pivot;
            // Outward for the right arm is +z: rotating the hanging (-y) arm by -a about +x swings it toward +z.
            var expected = pivot + new KitVec(d.X, d.Y * Math.Cos(a) + d.Z * Math.Sin(a), -d.Y * Math.Sin(a) + d.Z * Math.Cos(a));
            var c = ctrl[i] as JsonArray;
            var got = new KitVec((double?)c?[0] ?? double.NaN, (double?)c?[1] ?? double.NaN, (double?)c?[2] ?? double.NaN);
            var err = (got - expected).Length;
            if (!(err <= 0.001))
                lines.Add($"base.bones[arm.R].ctrl[{i}]: ({Fmt(got)}) is {err:0.0000} from hangCtrl[{i}] rotated {bindSplayDeg} deg outward ({Fmt(expected)})");
        }
        return lines;
    }

    /// <summary>D20, spec 3.1.2: every skin and hair tone has HSV saturation at most 0.43, so a villager, which mutes
    /// everything else, never shows a colour above the 0.45 cap through an identity tone (T9).</summary>
    public static IReadOnlyList<string> TonesAreQuiet(KitCatalog kit) => TonesAreQuiet(kit.SkinTones, kit.HairTones);

    public static IReadOnlyList<string> TonesAreQuiet(IReadOnlyList<string> skin, IReadOnlyList<string> hair)
    {
        var lines = new List<string>();
        foreach (var (name, list) in new[] { ("skin", skin), ("hair", hair) })
            for (var i = 0; i < list.Count; i++)
            {
                var s = LookColor.FromHex(list[i]).ToHsv().S;
                if (s > 0.43 + 1e-9) lines.Add($"tones.{name}[{i}]: {list[i]} has saturation {s:0.000}, above 0.43");
            }
        return lines;
    }

    /// <summary>
    /// How far a seated part stands proud of its seat surface: its standoff, plus its depth toward the surface
    /// (place.halfDepth when written), plus its depth away from it, both read along the seat's direction in the
    /// part's own rotated frame. A pad is its step's thickness on both sides; a stud row is r/2 + r/2 + its tip.
    /// Null for a part whose depth cannot be read (a seated loft or membrane without halfDepth).
    /// </summary>
    public static double? SeatedProud(KitForm f, KitPlace place)
    {
        var dir = place.Dir;
        switch (f.Kind)
        {
            case KitFormKind.Pad:
                return place.Standoff + 2 * KitCatalog.PadRadii[Math.Clamp(f.PadStep, 1, 4) - 1].Y;
            case KitFormKind.Studs:
                return place.Standoff + f.StudR + f.StudTipTop;
        }
        var o = f.Json;
        var rot = o["rot"] is JsonArray ra ? new KitVec(Num(ra[0]), Num(ra[1]), Num(ra[2])) : KitVec.Zero;
        var local = dir.Unrotated(rot);
        double outward, inward;
        switch (f.PartKind)
        {
            case "blob" when o["radii"] is JsonArray r:
            {
                var e = Math.Sqrt(Sq(Num(r[0]) * local.X) + Sq(Num(r[1]) * local.Y) + Sq(Num(r[2]) * local.Z));
                outward = inward = e;
                break;
            }
            case "slab" when o["half"] is JsonArray h:
            {
                var taper = o["taper"] is { } t ? Math.Abs(Num(t)) : 0;
                var e = Math.Abs(local.X) * Num(h[0]) * (1 + taper) + Math.Abs(local.Y) * Num(h[1]) + Math.Abs(local.Z) * Num(h[2]) * (1 + taper);
                outward = inward = e;
                break;
            }
            case "facet":
            {
                var radius = o["radius"] is { } rn ? Num(rn) : 0;
                var hd = o["halfDepth"] is { } hn ? Num(hn) : 0.02;     // FacetSpec's default half depth
                double tipTop = 0, tipBot = 0;
                if (o["tip"] is JsonArray tip) { tipTop = Num(tip[0]); tipBot = Num(tip[1]); }
                var ring = radius * Math.Sqrt(local.X * local.X + local.Z * local.Z);
                outward = Math.Max(ring, local.Y >= 0 ? (hd + tipTop) * local.Y : (hd + tipBot) * -local.Y);
                inward = Math.Max(ring, local.Y >= 0 ? (hd + tipBot) * local.Y : (hd + tipTop) * -local.Y);
                break;
            }
            default:
                if (place.HalfDepth is not { } only) return null;
                outward = inward = only;
                break;
        }
        return place.Standoff + (place.HalfDepth ?? inward) + outward;
    }

    private static double Num(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.GetValue<double>()
        : n is JsonValue s && s.GetValueKind() == JsonValueKind.String && KitExpr.TryEvaluate(s.GetValue<string>(), null, out var d, out _) ? d : 0;

    private static double Sq(double v) => v * v;

    private static string Fmt(KitVec v) => string.Create(CultureInfo.InvariantCulture, $"{v.X:0.####}, {v.Y:0.####}, {v.Z:0.####}");
}
