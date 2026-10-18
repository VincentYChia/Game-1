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
//
// Revision 3 (the species tree, spec 3.1.10-3.1.12, task S1a) is ADDITIVE (D90): the root tables stay where they
// are and ARE the general humanoid G and the Planoman, so every property W0d exposed keeps its meaning; a race is a
// delta block (races.<id>) read into a KitRace, a piece may name a race owner, a family the races that alone may
// wear it, and a base part a shellWith companion. Nothing here composes a body (RaceTree does, S1b): the catalog
// only reads the blocks and lints them, so a race that the composer, the placer or the builder would trip on is a
// notice at load, naming the key, not a strange body three tasks later.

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
/// (limb). Nothing else changes per build (D23). <see cref="Weight"/> is its share in villager variation.
/// Revision 3 adds two per-build facts that are NOT part of the five positional numbers, so every W0d reader and
/// every equality over the five stays as it was: <see cref="Hit"/> (D95, spec 9.4: the body's hit numbers, stored,
/// read by nothing in the sim) and <see cref="RestLeg"/> (D108: the rig's rest crouch, which the rest frame undoes for
/// the leg panels). Both are null where the file does not write them; the race lints say which must be there.</summary>
public sealed record KitBuild(double Fit, double ArmZ, double LegZ, double Limb, double Weight)
{
    public KitHit? Hit { get; init; }
    public KitRestLeg? RestLeg { get; init; }
}

/// <summary>
/// D95, spec 9.4: a build's hit radius and drawn crown at rest, in TILES. The Planoman player's build is pinned at
/// 0.40 (the sim's PlayerHurtboxRadius, fact 100); every other row mirrors its own body and is held to the meshes by
/// T39. <see cref="FeatureApex"/> (the crest's, crown's or wings' top) and <see cref="UnfurledRadius"/> (the
/// Solteria's reach with the wings spread) are information for the owner's later combat engine, never a hit.
/// </summary>
public sealed record KitHit(double Radius, double Height, double? FeatureApex, double? UnfurledRadius);

/// <summary>D108: the hip's and the knee's rest rotations of a build, degrees forward and out, measured from the
/// rig's rest crouch (fact 109) and undone for the leg panels, so a panel hangs at its flare at rest.</summary>
public sealed record KitRestLeg(double HipFwdDeg, double HipOutDeg, double KneeFwdDeg, double KneeOutDeg);

/// <summary>A head shape: the head blob's radii and superellipse exponent (D24).</summary>
public sealed record KitHead(KitVec Radii, double E);

public sealed record KitMark(string Color, double Strength, double Power, double LightRef, double LightMin);

public sealed record KitNameplate(string Text, double Lift, bool Own, double FarTiles);

/// <summary>The player's fixed identity (D13) and mark (D9, D81). Skin and HairTone index Tones.</summary>
public sealed record KitPlayer(string Build, string Head, string Hair, string Beard, int Skin, int HairTone,
                               string Underlayer, KitMark Mark, KitNameplate Nameplate)
{
    /// <summary>D92: the player's race (planoman). Null where the file does not write it (a revision-2 kit, which
    /// S1b composes as its proof); the race lints refuse that on a shipped kit.</summary>
    public string? Race { get; init; }
}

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
                               KitWristLimit WristLimit, IReadOnlyDictionary<string, KitGesture> Gestures)
{
    /// <summary>LC10: <c>motion.wingUnfurl</c>, the unfurl timing every winged people shares (WingUnfurl.cs has the
    /// grammar). <see cref="KitWingUnfurl.None"/> where the file does not write it, so a race wing joint naming no stage
    /// keeps revision 3's linear blend.</summary>
    public KitWingUnfurl WingUnfurl { get; init; } = KitWingUnfurl.None;
}

/// <summary>D72, D80: the minimum shell thickness, the band and visible-step minimum and the default standoff.</summary>
public sealed record KitLayering(double TMin, double BandMin, double VisibleStep, double Standoff);

/// <summary>D10, D84, spec 9: the hit radius is READ here for the check, never a second definition of it.</summary>
public sealed record KitEnvelope(double HitRadius, double Epsilon, double Significant, double ExemptCap,
                                 IReadOnlyList<string> ExemptVisualSlots, IReadOnlyList<string> ExemptEquipSlots,
                                 string Scope)
{
    /// <summary>D107: the builds the envelope GATES (the player's, standard); the others are measured and reported.
    /// Null where the file does not write it (a revision-2 kit); the lints refuse that, and a name that is no build.</summary>
    public IReadOnlyList<string>? PlayerBuilds { get; init; }
}

/// <summary>
/// D100, spec 3.1.5: the canonical body's landmarks, the revision-2 body every piece is authored on. BoneS holds
/// CtrlS(1) and CtrlS(2) of spine, arm and leg (fact 96); Heights the ground-up ladder ankle, knee, hip, waist, chest,
/// neckBase, crown; Radii the head, hand and foot blobs. Null until S7a writes the block, which keeps every map the
/// identity (the frame is inert without its data).
/// </summary>
public sealed record KitCanon(IReadOnlyDictionary<string, (double Joint1, double Joint2)> BoneS,
                              IReadOnlyDictionary<string, double> Heights, IReadOnlyDictionary<string, KitVec> Radii)
{
    /// <summary>The keys each block must carry, in the order spec 3.1.5 lists them.</summary>
    public static readonly IReadOnlyList<string> BoneKeys = new[] { "spine", "arm", "leg" };
    public static readonly IReadOnlyList<string> HeightKeys = new[] { "ankle", "knee", "hip", "waist", "chest", "neckBase", "crown" };
    public static readonly IReadOnlyList<string> RadiiKeys = new[] { "head", "hand", "foot" };
}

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
    /// <summary>Revision 3 (D102, spec 3.1.4): the race that owns the piece (a feature piece, an always-worn piece or
    /// a race garment), which only that race's looks may carry; null for a piece every body may wear. A race-owned
    /// piece is authored on its own race's body and its forms are read against that race's parts and joints.</summary>
    public string? Race { get; init; }
    /// <summary>D103: a <c>fixed</c> piece's colour, a swatch of its race's palette baked as it is (the Solteria
    /// armature, gilt, veil, nails). Null on every other surface.</summary>
    public string? Swatch { get; init; }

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
    /// <summary>Revision 3 (spec 3.1.7, 3.1.12): the races that alone may wear this family (a race-only family,
    /// reached only through a race's fit.family map, outside familyFor and the player envelope). Empty for a family
    /// every body may wear, which is every family revision 2 wrote.</summary>
    public IReadOnlyList<string> Races { get; init; } = Array.Empty<string>();

    /// <summary>The variants that apply at <paramref name="step"/> (minStep &lt;= step), in file order: GearLook
    /// picks floor(Hash01 x Count), or -1 when there are none (section 4.2 step 4).</summary>
    public IReadOnlyList<KitVariant> VariantsAt(int step) => Variants.Where(v => v.MinStep <= step).ToArray();
}

// ---- revision 3: the races (spec 3.1.10-3.1.12) ---------------------------------------------------------------

/// <summary>A race palette swatch (merged over base.palette): a key swatch may change its mat, never its hex (the
/// assembler solves the three keys by hex, fact 92); every other swatch is a colour baked as it is.</summary>
public sealed record KitSwatch(string Hex, string Mat, double? Emit);

/// <summary>D106: the bind posture. The upper body turns <see cref="UpperDeg"/> forward about the horizontal axis
/// through (0, PivotY, 0), the neck NeckDeg further about its first control point, the head HeadDeg about its own.</summary>
public sealed record KitPosture(double PivotY, double UpperDeg, double NeckDeg, double HeadDeg);

/// <summary>One race head shape: blob radii and e where written (else G's head), the villager draw weight (null:
/// uniform) and head-part overrides by id (the Versyn muzzle), kept as JSON for the composer.</summary>
public sealed record KitRaceHead(KitVec? Radii, double? E, double? Weight, JsonObject? Parts);

/// <summary>D103: a race's five skin tones, its accent ramp, where a look's accent comes from (seed, skin, none) and
/// whether the race is <c>rich</c> (its skin and accent may reach saturation 0.50 and must be richer than Planoman's).</summary>
public sealed record KitRaceTones(IReadOnlyList<string> Skin, IReadOnlyList<string> Accent, string AccentFrom, bool Rich);

/// <summary>
/// One detail layer (spec 3.1.11, D102): each option names the race's feature pieces it draws (possibly none),
/// <see cref="Weights"/> draw a villager's option, <see cref="Default"/> is PeopleLab's and every preview's, and a
/// <see cref="Climate"/> map (cold, damp, mild) makes the layer a property of the PLACE, never of the villager.
/// </summary>
public sealed record KitFeatureLayer(IReadOnlyDictionary<string, IReadOnlyList<string>> Options,
                                     IReadOnlyDictionary<string, double> Weights, string Default,
                                     IReadOnlyDictionary<string, string>? Climate);

/// <summary>D94: one wing joint's unfurled turn. <see cref="HoldParent"/>: the joint first undoes its parents'
/// spread turns, so its own angles are in body space (the Solteria tail folds back on its own side). LC10:
/// <see cref="Stage"/> names the root <c>motion.wingUnfurl</c> stage whose keys time the joint's turn (shoulder,
/// elbow, tips); null keeps the linear blend.</summary>
public sealed record KitWingSpread(double OutDeg, double BackDeg, bool HoldParent, string? Stage = null);

/// <summary>Multipliers on the root motion (stride, the walk's arm swing and the run's pump), a lean added to the
/// run's, and the unfurled pose of each wing joint ("wing.X.0" names both sides). Presentation only.</summary>
public sealed record KitRaceMotion(double StrideScale, double ArmSwingScale, double RunLeanAddDeg,
                                   IReadOnlyDictionary<string, KitWingSpread> Wings)
{
    public static readonly KitRaceMotion Identity = new(1, 1, 0, new Dictionary<string, KitWingSpread>(StringComparer.Ordinal));
}

/// <summary>Spec 3.1.12 wingYield: while any listed piece is worn, the wings rest OutDeg out and BackDeg back.</summary>
public sealed record KitWingYield(IReadOnlyList<string> Pieces, double OutDeg, double BackDeg);

/// <summary>
/// What a race wears (spec 3.1.12, D104), as written: <see cref="Family"/> draws one family as another of the same
/// slot ("&lt;slot&gt;.&lt;family&gt;" both sides); <see cref="Replace"/> wears a piece in place of another (an empty
/// list is null: nothing); <see cref="Hide"/> are race-only hide rules, evaluated to one fixed point with the kit's;
/// <see cref="AsBuilt"/> the worn props taken as built; <see cref="Holster"/> moves a holster point; and
/// <see cref="WingYield"/> turns the wings aside for the listed pieces. The parser checks the grammar; the race
/// lints check every name, after the pieces are resolved.
/// </summary>
public sealed class KitRaceFit
{
    public required IReadOnlyDictionary<string, string> Family { get; init; }
    public required IReadOnlyDictionary<string, IReadOnlyList<string>> Replace { get; init; }
    public required IReadOnlyList<string> AsBuilt { get; init; }
    public required IReadOnlyDictionary<string, string> Holster { get; init; }
    public KitWingYield? WingYield { get; init; }
    /// <summary>Set after the pieces resolve: a rule naming no piece, or on a cycle with the kit's, is refused.</summary>
    public IReadOnlyList<KitHideRule> Hide { get; internal set; } = Array.Empty<KitHideRule>();
}

/// <summary>
/// One race block (spec 3.1.10, D90): a delta from G holding only what differs. Every table it does not restate is
/// inherited from the root (null here); Planoman's block restates nothing, so G IS the Planoman and its keys are the
/// root's. The body edits (set, remove, add, addBones, posture, arms, the head-part overrides) stay JSON, exactly
/// as written, for RaceTree.Compose (S1b), which applies them in spec 3.1.10's order; the catalog reads them only
/// as far as its lints need. A block the parser could not read carries <see cref="InvalidReason"/> (one notice).
/// </summary>
public sealed class KitRace
{
    public required string Id { get; init; }
    /// <summary>The race's share of the living world (world:116), read only by the mix preview (D93).</summary>
    public required double Weight { get; init; }
    public bool Player { get; init; }
    /// <summary>The drawn crown at the standard build, tiles (D98): builds.standard.fit x 1.152.</summary>
    public double? Stature { get; init; }
    /// <summary>D100 rule 4: the factor on the rigid gear this race wears (Planoman 1.00).</summary>
    public double GearScale { get; init; } = 1.0;
    /// <summary>Added to every chest family's rest splay on this race (the Arval's stocky arms ride the lats).</summary>
    public double RestSplayAddDeg { get; init; }
    /// <summary>D99: any-of sets of "group:&lt;g&gt;" or "part:&lt;id&gt;"; one member of each set shows in every look.</summary>
    public IReadOnlyList<IReadOnlyList<string>> NameFeature { get; init; } = Array.Empty<IReadOnlyList<string>>();
    /// <summary>Race-owned pieces every look of the race wears (the Solteria wing mount, D94).</summary>
    public IReadOnlyList<string> Always { get; init; } = Array.Empty<string>();
    /// <summary>Merged over base.palette by the composer; here as written.</summary>
    public IReadOnlyDictionary<string, KitSwatch> Palette { get; init; } = new Dictionary<string, KitSwatch>(StringComparer.Ordinal);
    /// <summary>{ bones: { id: { field: value } }, parts: { id: { field: value } } }, or null.</summary>
    public JsonObject? Set { get; init; }
    public IReadOnlyList<string> Remove { get; init; } = Array.Empty<string>();
    /// <summary>Species parts appended after G's, as written (absolute arm-chain rows in the hanging frame).</summary>
    public JsonArray Add { get; init; } = new();
    /// <summary>Species bones appended after G's 19 joints, as written.</summary>
    public JsonArray AddBones { get; init; } = new();
    public KitPosture? Posture { get; init; }
    /// <summary>The race's arm hanging straight down, turned by the root's bindSplayDeg into its arm.R; null keeps G's.</summary>
    public IReadOnlyList<KitVec>? HangCtrl { get; init; }
    /// <summary>The race's builds with their hit and restLeg; null inherits the root builds (Planoman alone).</summary>
    public IReadOnlyDictionary<string, KitBuild>? Builds { get; init; }
    public IReadOnlyDictionary<string, KitRaceHead>? Heads { get; init; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Hair { get; init; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Beards { get; init; }
    public KitRaceTones? Tones { get; init; }
    public IReadOnlyDictionary<string, KitFeatureLayer> Features { get; init; } = new Dictionary<string, KitFeatureLayer>(StringComparer.Ordinal);
    public KitRaceMotion Motion { get; init; } = KitRaceMotion.Identity;
    /// <summary>Null: the race wears every family as built (Planoman).</summary>
    public KitRaceFit? Fit { get; init; }
    /// <summary>D110: companion part -> the base part whose shell carries it, for this race's body (G's, then the
    /// race's add and set rows, less its removed parts).</summary>
    public IReadOnlyDictionary<string, string> ShellWith { get; internal set; } = new Dictionary<string, string>(StringComparer.Ordinal);
    /// <summary>The block as written (deep copy), for the composer and for tests.</summary>
    public required JsonObject Json { get; init; }
    public string? InvalidReason { get; init; }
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

    /// <summary>
    /// The 8 region part ids (fact 92, spec 3.1.10): the assembler gives a base vertex its kind by the base part it
    /// came from, by THESE ids, so a race that removed or renamed one would draw raw key colour where its skin was.
    /// </summary>
    public static readonly IReadOnlyList<string> RegionParts = new[] { "torso", "neck", "head", "eye.R", "arm.R", "hand.R", "leg.R", "foot.R" };

    /// <summary>The three key swatches the assembler solves by hex in RGB (fact 92). A fourth is impossible, so a part
    /// in any other swatch is a colour baked as it is and must never blend into a key (the DETAIL lint).</summary>
    public static readonly IReadOnlyList<string> KeySwatches = new[] { "skin", "under", "shoe" };

    /// <summary>D98: every race keeps the plan stature (ground to crown in plan units), so a race's fit is its
    /// stature over this and every plan-unit thickness keeps its meaning on every race.</summary>
    public const double PlanStature = 1.152;

    /// <summary>The Planoman's race id: G is the Planoman (D90), the one race whose block restates nothing and whose
    /// builds are the root builds, and the only race a player may be (D92).</summary>
    public const string Planoman = "planoman";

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
    /// <summary>Revision 3: every race block by id, in file order, Planoman's included (spec 3.1.10). Empty on a
    /// revision-2 kit, which still loads (S1b composes the saved revision-2 kit to prove Planoman inert), with the
    /// race lints' notices saying what a shipped kit lacks.</summary>
    public IReadOnlyDictionary<string, KitRace> Races { get; init; } = new Dictionary<string, KitRace>(StringComparer.Ordinal);
    /// <summary>D100: the canonical body's landmarks; null until S7a writes them (every map the identity).</summary>
    public KitCanon? Canon { get; init; }
    /// <summary>D110: G's companion parts, companion -> the base part whose shells carry it (traps.* -> torso,
    /// deltoid.* -> arm.X). Empty on a base with no companions (revision 2's).</summary>
    public IReadOnlyDictionary<string, string> ShellWith { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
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
    // checking a name the body no longer has. Revision 3: a race-owned piece is authored on ITS race's body (spec
    // 3.1.5), whose parts and joints differ from G's (a cranium to shell, a wing joint to ride, an ear removed), so
    // each race has a vocabulary of its own (G's with the race's remove, add, addBones and set applied) and a
    // piece's forms are read against its owner's. _v is the vocabulary the piece being read or linted belongs to;
    // the field names below are kept so every W0d check reads exactly as it did on G.
    private sealed class Vocab
    {
        public readonly HashSet<string> Parts = new(StringComparer.Ordinal);
        public readonly HashSet<string> Bones = new(StringComparer.Ordinal);
        public readonly HashSet<string> Joints = new(StringComparer.Ordinal) { "root" };
        public readonly Dictionary<string, string> PartKind = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (string Parent, double K)> Joins = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> PartBone = new(StringComparer.Ordinal);
        public readonly Dictionary<string, KitVec[]> BoneCtrl = new(StringComparer.Ordinal);
        public readonly Dictionary<string, KitVec> BlobRadii = new(StringComparer.Ordinal);
        public readonly Dictionary<string, double> BlobS = new(StringComparer.Ordinal);
        /// <summary>Each part as authored (its right side for a mirrored pair, with a race's set fields merged in),
        /// for the lints that read a part's own keys (swatch, join, fuse, lod2).</summary>
        public readonly Dictionary<string, JsonObject> PartJson = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> ShellWith = new(StringComparer.Ordinal);

        public Vocab Clone()
        {
            var v = new Vocab();
            v.Parts.UnionWith(Parts);
            v.Bones.UnionWith(Bones);
            v.Joints.UnionWith(Joints);
            foreach (var (k, x) in PartKind) v.PartKind[k] = x;
            foreach (var (k, x) in Joins) v.Joins[k] = x;
            foreach (var (k, x) in PartBone) v.PartBone[k] = x;
            foreach (var (k, x) in BoneCtrl) v.BoneCtrl[k] = x;
            foreach (var (k, x) in BlobRadii) v.BlobRadii[k] = x;
            foreach (var (k, x) in BlobS) v.BlobS[k] = x;
            foreach (var (k, x) in PartJson) v.PartJson[k] = x;
            foreach (var (k, x) in ShellWith) v.ShellWith[k] = x;
            return v;
        }
    }

    private readonly Vocab _g = new();
    private readonly Dictionary<string, Vocab> _raceVocab = new(StringComparer.Ordinal);
    private Vocab _v;

    private HashSet<string> _baseParts => _v.Parts;
    private HashSet<string> _bones => _v.Bones;
    private HashSet<string> _joints => _v.Joints;
    private Dictionary<string, string> _partKind => _v.PartKind;
    private Dictionary<string, (string Parent, double K)> _joins => _v.Joins;
    private Dictionary<string, string> _partBone => _v.PartBone;
    private Dictionary<string, KitVec[]> _boneCtrl => _v.BoneCtrl;
    private Dictionary<string, KitVec> _blobRadii => _v.BlobRadii;
    private Dictionary<string, double> _blobS => _v.BlobS;

    public KitParser(string json)
    {
        _json = json;
        _v = _g;
    }

    /// <summary>The vocabulary a piece's forms are read against: its owner race's, else G's.</summary>
    private Vocab VocabOf(string? race) => race is not null && _raceVocab.TryGetValue(race, out var v) ? v : _g;

    private void Notice(string text) => _r.Notice(text);

    private static string F(double v) => LookConfigReader.F(Math.Round(v, 4));

    public KitCatalog Run()
    {
        var root = _r.Root(_json);
        // races and canon are revision 3's (spec 3.1). They are READ when present but not required by the parse:
        // S1b proves Planoman inert by composing the saved revision-2 kit, which has neither, through this same
        // catalog. What a shipped kit must carry (races, player.race, every build's hit, envelope.playerBuilds) the
        // race lints say, one notice each, and the shipped kit is held to zero notices.
        _r.OnlyKnown(root, "", "base", "arms", "builds", "heads", "hair", "beards", "tones", "player", "motion",
                     "visualSlots", "layering", "pieces", "families", "hideRules", "envelope", "envelopeExceptions",
                     "clearance", "budgets", "lod", "races", "canon");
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

        var builds = _r.Map(Req("builds"), "builds", ReadBuild);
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

        // The canonical landmarks (D100) and the races (D90) come before the pieces: a race-owned piece's forms are
        // read against its race's body, so every race's vocabulary must exist when the pieces are read.
        var canon = root.TryGetPropertyValue("canon", out var cn) ? ReadCanon(_r.Obj(cn, "canon")) : null;
        var races = root.TryGetPropertyValue("races", out var rn)
            ? ReadRaces(_r.Obj(rn, "races"), baseRow)
            : new Dictionary<string, KitRace>(StringComparer.Ordinal);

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
        var pieces = Resolve(authored, families, layering, races);
        var rules = ReadHideRules(_r.Arr(Req("hideRules"), "hideRules"), pieces);
        foreach (var race in races.Values) ResolveRaceHides(race, rules, pieces);

        var kit = new KitCatalog
        {
            KitVersion = kitVersion, Base = baseRow, BindSplayDeg = bindSplay, HangCtrl = hang, Builds = builds,
            Heads = heads, Hair = hair, Beards = beards, SkinTones = skinTones, HairTones = hairTones,
            Player = player, Motion = motion, VisualSlots = slots, Layering = layering, Pieces = pieces,
            Families = families, HideRules = rules, Envelope = envelope, EnvelopeExceptions = exceptions,
            Clearance = clearance, Budgets = budgets, Lod = lod, Races = races, Canon = canon,
            ShellWith = new Dictionary<string, string>(_g.ShellWith, StringComparer.Ordinal),
        };

        // ---- the lints (one notice each; the shipped file has none) ----
        LintIdentity(kit);
        LintFamilies(kit);
        LintLayering(kit);
        LintSeated(kit);
        LintLayerOneOverlap(kit);
        foreach (var line in KitLints.BindIsTheRotatedHang(kit)) Notice(line);
        foreach (var line in KitLints.TonesAreQuiet(kit)) Notice(line);
        LintRaces(kit);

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
        AddBones(_r.Arr(_r.Required(b, "bones", "base"), "base.bones"), "base.bones");
        AddParts(_r.Arr(_r.Required(b, "parts", "base"), "base.parts"), "base.parts");
    }

    /// <summary>Adds bones (with their mirrored sides and joints) to the current vocabulary: G's from base.bones, a
    /// race's from its addBones.</summary>
    private void AddBones(JsonArray bones, string path)
    {
        for (var i = 0; i < bones.Count; i++)
        {
            var o = _r.Obj(bones[i], $"{path}[{i}]");
            var id = _r.Str(_r.Required(o, "id", $"{path}[{i}]"), $"{path}[{i}].id");
            var mirror = o.TryGetPropertyValue("mirror", out var m) && _r.Bool(m, $"{path}[{i}].mirror");
            var ctrl = _r.List(_r.Required(o, "ctrl", $"{path}[{i}]"), $"{path}[{i}].ctrl", Vec).ToArray();
            var joints = _r.IntList(_r.Required(o, "joints", $"{path}[{i}]"), $"{path}[{i}].joints");
            foreach (var (name, flip) in Sides(id, mirror))
            {
                _bones.Add(name);
                _boneCtrl[name] = flip ? ctrl.Select(c => c with { Z = -c.Z }).ToArray() : ctrl;
                foreach (var j in joints) _joints.Add($"{name}.{j}");
            }
        }
    }

    /// <summary>Adds parts (with their mirrored sides, kinds, joins, bones, blob radii and shellWith companions) to
    /// the current vocabulary: G's from base.parts, a race's from its add.</summary>
    private void AddParts(JsonArray parts, string path)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            var p = $"{path}[{i}]";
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
            // D110: a companion is shelled with the part it names, so that part must be one a shell can copy.
            string? shellWith = o.TryGetPropertyValue("shellWith", out var sw) ? _r.Str(sw, p + ".shellWith") : null;
            foreach (var (name, flip) in Sides(id, mirror))
            {
                _baseParts.Add(name);
                _partKind[name] = kind;
                _v.PartJson[name] = o;
                if (bone is not null) _partBone[name] = flip ? Flip(bone) : bone;
                if (join is not null) _joins[name] = (flip ? Flip(join) : join, k);
                if (radii is { } rv) _blobRadii[name] = rv;
                if (centerS is { } sv) _blobS[name] = sv;
                if (shellWith is not null) _v.ShellWith[name] = flip ? Flip(shellWith) : shellWith;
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
        _r.OnlyKnown(o, p, "build", "head", "hair", "beard", "skin", "hairTone", "underlayer", "mark", "nameplate", "race");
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
                                              _r.Num(_r.Required(plate, "farTiles", "player.nameplate"), "player.nameplate.farTiles")))
        {
            Race = o.TryGetPropertyValue("race", out var rn) ? _r.Str(rn, "player.race") : null,
        };
    }

    /// <summary>A build row (spec 3.1.2): the five numbers, and revision 3's per-build hit (D95) and restLeg (D108)
    /// where written. One reader for the root builds and every race's, so the two can never parse differently.</summary>
    private KitBuild ReadBuild(JsonNode? n, string p)
    {
        var o = _r.Obj(n, p);
        _r.OnlyKnown(o, p, "fit", "armZ", "legZ", "limb", "weight", "hit", "restLeg");
        double N(string k) => _r.Num(_r.Required(o, k, p), LookConfigReader.Join(p, k));
        return new KitBuild(N("fit"), N("armZ"), N("legZ"), N("limb"), N("weight"))
        {
            Hit = o.TryGetPropertyValue("hit", out var h) ? ReadHit(_r.Obj(h, p + ".hit"), p + ".hit") : null,
            RestLeg = o.TryGetPropertyValue("restLeg", out var rl) ? ReadRestLeg(_r.Obj(rl, p + ".restLeg"), p + ".restLeg") : null,
        };
    }

    private KitHit ReadHit(JsonObject o, string p)
    {
        _r.OnlyKnown(o, p, "radius", "height", "featureApex", "unfurled");
        double? unfurled = null;
        if (o.TryGetPropertyValue("unfurled", out var u))
        {
            var uo = _r.Obj(u, p + ".unfurled");
            _r.OnlyKnown(uo, p + ".unfurled", "radius");
            unfurled = _r.Num(_r.Required(uo, "radius", p + ".unfurled"), p + ".unfurled.radius");
        }
        var hit = new KitHit(_r.Num(_r.Required(o, "radius", p), p + ".radius"), _r.Num(_r.Required(o, "height", p), p + ".height"),
                             o.TryGetPropertyValue("featureApex", out var fa) ? _r.Num(fa, p + ".featureApex") : null, unfurled);
        // A hit is a size: a zero or negative radius or crown is a typo no measurement could produce.
        if (!(hit.Radius > 0) || !(hit.Height > 0)) throw new FormatException($"{File} {p}: radius and height are positive tiles");
        return hit;
    }

    private KitRestLeg ReadRestLeg(JsonObject o, string p)
    {
        _r.OnlyKnown(o, p, "hip", "knee");
        (double, double) Pair(string k)
        {
            var a = _r.List(_r.Required(o, k, p), $"{p}.{k}", _r.Num);
            if (a.Count != 2) throw new FormatException($"{File} {p}.{k}: [forwardDeg, outDeg]");
            return (a[0], a[1]);
        }
        var (hf, ho) = Pair("hip");
        var (kf, ko) = Pair("knee");
        return new KitRestLeg(hf, ho, kf, ko);
    }

    /// <summary>D100, spec 3.1.5: the canon block. Every key of its three tables is required: a map with a missing
    /// landmark has no place to send what was authored there.</summary>
    private KitCanon ReadCanon(JsonObject o)
    {
        const string p = "canon";
        _r.OnlyKnown(o, p, "boneS", "heights", "radii");
        var bo = _r.Obj(_r.Required(o, "boneS", p), "canon.boneS");
        _r.OnlyKnown(bo, "canon.boneS", KitCanon.BoneKeys.ToArray());
        var boneS = new Dictionary<string, (double, double)>(StringComparer.Ordinal);
        foreach (var k in KitCanon.BoneKeys)
        {
            var a = _r.List(_r.Required(bo, k, "canon.boneS"), $"canon.boneS.{k}", _r.Num);
            if (a.Count != 2 || !(0 < a[0] && a[0] < a[1] && a[1] < 1))
                throw new FormatException($"{File} canon.boneS.{k}: [CtrlS(1), CtrlS(2)] with 0 < s1 < s2 < 1");
            boneS[k] = (a[0], a[1]);
        }
        var ho = _r.Obj(_r.Required(o, "heights", p), "canon.heights");
        _r.OnlyKnown(ho, "canon.heights", KitCanon.HeightKeys.ToArray());
        var heights = new Dictionary<string, double>(StringComparer.Ordinal);
        var last = 0.0;
        foreach (var k in KitCanon.HeightKeys)
        {
            // The height map is piecewise-linear through these, ground first, so they must climb.
            heights[k] = _r.Num(_r.Required(ho, k, "canon.heights"), $"canon.heights.{k}");
            if (!(heights[k] > last)) throw new FormatException($"{File} canon.heights.{k}: the landmarks climb from the ground ({F(heights[k])} after {F(last)})");
            last = heights[k];
        }
        var ro = _r.Obj(_r.Required(o, "radii", p), "canon.radii");
        _r.OnlyKnown(ro, "canon.radii", KitCanon.RadiiKeys.ToArray());
        var radii = new Dictionary<string, KitVec>(StringComparer.Ordinal);
        foreach (var k in KitCanon.RadiiKeys) radii[k] = Vec(_r.Required(ro, k, "canon.radii"), $"canon.radii.{k}");
        return new KitCanon(boneS, heights, radii);
    }

    private KitMotion ReadMotion(JsonObject o)
    {
        const string p = "motion";
        _r.OnlyKnown(o, p, "walkToRunSpeed", "walk", "run", "look", "airborne", "wristLimit", "gestures", "wingUnfurl");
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
            gestures)
        {
            WingUnfurl = o.TryGetPropertyValue("wingUnfurl", out var wu) ? ReadWingUnfurl(wu) : KitWingUnfurl.None,
        };
    }

    /// <summary>
    /// LC10: <c>motion.wingUnfurl</c> (WingUnfurl.cs). <c>seconds</c> and <c>furlSeconds</c> positive; every stage an
    /// object of <c>out</c> and <c>back</c>, each a list of [t, f] keys holding WingUnfurl.KeysProblem's contract. A
    /// broken key is a FormatException naming it, never a notice: a stage that did not start at the rest or end at the
    /// spread would draw a wing that never quite closes or never quite opens, a plausible miss nobody would see.
    /// </summary>
    private KitWingUnfurl ReadWingUnfurl(JsonNode? n)
    {
        const string p = "motion.wingUnfurl";
        var o = _r.Obj(n, p);
        _r.OnlyKnown(o, p, "seconds", "furlSeconds", "stages");
        double Seconds(string k)
        {
            var v = _r.Num(_r.Required(o, k, p), $"{p}.{k}");
            return v > 0 ? v : throw new FormatException($"{File} {p}.{k}: {v} is not a positive duration");
        }
        var seconds = Seconds("seconds");
        var furl = Seconds("furlSeconds");
        var stages = _r.Map(_r.Required(o, "stages", p), p + ".stages", (sn, sp) =>
        {
            var so = _r.Obj(sn, sp);
            _r.OnlyKnown(so, sp, "out", "back");
            IReadOnlyList<KitUnfurlKey> Keys(string axis)
            {
                var ap = $"{sp}.{axis}";
                var keys = _r.List(_r.Required(so, axis, sp), ap, (kn, kp) =>
                {
                    var pair = _r.List(kn, kp, _r.Num);
                    return pair.Count == 2 ? new KitUnfurlKey(pair[0], pair[1])
                        : throw new FormatException($"{File} {kp}: a key is [t, f], not {pair.Count} numbers");
                });
                return WingUnfurl.KeysProblem(keys) is { } problem ? throw new FormatException($"{File} {ap}: {problem}") : keys;
            }
            return new KitWingStage(Keys("out"), Keys("back"));
        });
        return new KitWingUnfurl(seconds, furl, new Dictionary<string, KitWingStage>(stages, StringComparer.Ordinal));
    }

    private KitEnvelope ReadEnvelope(JsonObject o)
    {
        const string p = "envelope";
        _r.OnlyKnown(o, p, "hitRadius", "epsilon", "significant", "exemptCap", "exempt", "scope", "playerBuilds");
        var ex = _r.Obj(_r.Required(o, "exempt", p), "envelope.exempt");
        _r.OnlyKnown(ex, "envelope.exempt", "visualSlots", "equipSlots");
        var env = new KitEnvelope(_r.Num(_r.Required(o, "hitRadius", p), "envelope.hitRadius"),
                                  _r.Num(_r.Required(o, "epsilon", p), "envelope.epsilon"),
                                  _r.Num(_r.Required(o, "significant", p), "envelope.significant"),
                                  _r.Num(_r.Required(o, "exemptCap", p), "envelope.exemptCap"),
                                  _r.StrList(_r.Required(ex, "visualSlots", "envelope.exempt"), "envelope.exempt.visualSlots"),
                                  _r.StrList(_r.Required(ex, "equipSlots", "envelope.exempt"), "envelope.exempt.equipSlots"),
                                  _r.Str(_r.Required(o, "scope", p), "envelope.scope"))
        {
            PlayerBuilds = o.TryGetPropertyValue("playerBuilds", out var pb) ? _r.StrList(pb, "envelope.playerBuilds") : null,
        };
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

    // ---- races (revision 3, spec 3.1.10) -------------------------------------------------------------------

    /// <summary>
    /// Reads every race block, in file order. A block that does not parse is ONE notice and an invalid race (as a
    /// broken piece or family is), never a dead kit: the other races and Planoman still load. Each valid race also
    /// gets its body's vocabulary (G's, then its set, remove, add and addBones), against which its pieces are read.
    /// </summary>
    private Dictionary<string, KitRace> ReadRaces(JsonObject o, JsonObject baseRow)
    {
        var races = new Dictionary<string, KitRace>(StringComparer.Ordinal);
        foreach (var (id, node) in _r.Entries(o))
        {
            var path = $"races.{id}";
            try
            {
                var block = _r.Obj(node, path);
                var race = ReadRace(id, block, path);
                var vocab = RaceVocab(race, path);
                race.ShellWith = new Dictionary<string, string>(vocab.ShellWith, StringComparer.Ordinal);
                _raceVocab[id] = vocab;
                races[id] = race;
            }
            catch (FormatException e)
            {
                Notice($"{path}: invalid: {e.Message}");
                _raceVocab[id] = _g.Clone();
                races[id] = new KitRace
                {
                    Id = id, Weight = 0, InvalidReason = e.Message,
                    Json = node is JsonObject jo ? (JsonObject)jo.DeepClone() : new JsonObject(),
                };
            }
            finally
            {
                _v = _g;
            }
        }
        return races;
    }

    private KitRace ReadRace(string id, JsonObject o, string p)
    {
        _r.OnlyKnown(o, p, "weight", "player", "stature", "gearScale", "restSplayAddDeg", "nameFeature", "always", "palette",
                     "set", "remove", "add", "addBones", "posture", "arms", "builds", "heads", "hair", "beards", "tones",
                     "features", "motion", "fit");
        double? OptNum(string k) => o.TryGetPropertyValue(k, out var n) ? _r.Num(n, $"{p}.{k}") : null;
        T? Opt<T>(string k, Func<JsonNode?, string, T> read) where T : class => o.TryGetPropertyValue(k, out var n) ? read(n, $"{p}.{k}") : null;

        var set = Opt("set", (n, sp) =>
        {
            // set: { bones: { id: {field: value} }, parts: { id: {field: value} } }. The fields are the body
            // system's (the composer replaces each field whole); only the shape is checked here.
            var so = _r.Obj(n, sp);
            _r.OnlyKnown(so, sp, "bones", "parts");
            foreach (var key in new[] { "bones", "parts" })
                if (so.TryGetPropertyValue(key, out var t))
                    foreach (var (eid, ev) in _r.Entries(_r.Obj(t, $"{sp}.{key}"))) _r.Obj(ev, $"{sp}.{key}.{eid}");
            return so;
        });
        var add = Opt("add", (n, ap) =>
        {
            var a = _r.Arr(n, ap);
            for (var i = 0; i < a.Count; i++)
            {
                var po = _r.Obj(a[i], $"{ap}[{i}]");
                _r.Str(_r.Required(po, "id", $"{ap}[{i}]"), $"{ap}[{i}].id");
                _r.Str(_r.Required(po, "kind", $"{ap}[{i}]"), $"{ap}[{i}].kind");
            }
            return a;
        });
        var addBones = Opt("addBones", (n, ap) =>
        {
            var a = _r.Arr(n, ap);
            for (var i = 0; i < a.Count; i++) _r.Obj(a[i], $"{ap}[{i}]");
            return a;
        });
        var posture = Opt("posture", (n, pp) =>
        {
            var po = _r.Obj(n, pp);
            _r.OnlyKnown(po, pp, "pivotY", "upperDeg", "neckDeg", "headDeg");
            double N(string k) => _r.Num(_r.Required(po, k, pp), $"{pp}.{k}");
            return new KitPosture(N("pivotY"), N("upperDeg"), N("neckDeg"), N("headDeg"));
        });
        var hang = Opt("arms", (n, ap) =>
        {
            var ao = _r.Obj(n, ap);
            _r.OnlyKnown(ao, ap, "hangCtrl");
            return (IReadOnlyList<KitVec>)_r.List(_r.Required(ao, "hangCtrl", ap), ap + ".hangCtrl", Vec);
        });
        var heads = Opt("heads", (n, hp) => _r.Map(n, hp, (hn, hpp) =>
        {
            var ho = _r.Obj(hn, hpp);
            _r.OnlyKnown(ho, hpp, "radii", "e", "weight", "parts");
            JsonObject? parts = null;
            if (ho.TryGetPropertyValue("parts", out var pn))
            {
                parts = _r.Obj(pn, hpp + ".parts");
                foreach (var (pid, pv) in _r.Entries(parts)) _r.Obj(pv, $"{hpp}.parts.{pid}");
            }
            return new KitRaceHead(ho.TryGetPropertyValue("radii", out var rn) ? Vec(rn, hpp + ".radii") : null,
                                   ho.TryGetPropertyValue("e", out var en) ? _r.Num(en, hpp + ".e") : null,
                                   ho.TryGetPropertyValue("weight", out var wn) ? _r.Num(wn, hpp + ".weight") : null, parts);
        }));
        var tones = Opt("tones", (n, tp) =>
        {
            var to = _r.Obj(n, tp);
            _r.OnlyKnown(to, tp, "skin", "accent", "accentFrom", "rich");
            var from = to.TryGetPropertyValue("accentFrom", out var af) ? _r.Str(af, tp + ".accentFrom") : "none";
            if (from is not ("seed" or "skin" or "none")) throw new FormatException($"{File} {tp}.accentFrom: '{from}' is not seed|skin|none");
            return new KitRaceTones(_r.List(_r.Required(to, "skin", tp), tp + ".skin", _r.Hex),
                                    to.TryGetPropertyValue("accent", out var ac) ? _r.List(ac, tp + ".accent", _r.Hex) : new List<string>(),
                                    from, to.TryGetPropertyValue("rich", out var ri) && _r.Bool(ri, tp + ".rich"));
        });
        var features = Opt("features", (n, fp) => _r.Map(n, fp, (ln, lp) =>
        {
            var lo = _r.Obj(ln, lp);
            _r.OnlyKnown(lo, lp, "options", "weights", "default", "climate");
            return new KitFeatureLayer(_r.Map(_r.Required(lo, "options", lp), lp + ".options", _r.StrList),
                                       _r.NumMap(_r.Required(lo, "weights", lp), lp + ".weights"),
                                       _r.Str(_r.Required(lo, "default", lp), lp + ".default"),
                                       lo.TryGetPropertyValue("climate", out var cl) ? _r.StrMap(cl, lp + ".climate") : null);
        }));
        var motion = Opt("motion", (n, mp) =>
        {
            var mo = _r.Obj(n, mp);
            _r.OnlyKnown(mo, mp, "strideScale", "armSwingScale", "runLeanAddDeg", "wings");
            var wings = new Dictionary<string, KitWingSpread>(StringComparer.Ordinal);
            if (mo.TryGetPropertyValue("wings", out var wn))
            {
                var wo = _r.Obj(wn, mp + ".wings");
                _r.OnlyKnown(wo, mp + ".wings", "spread");
                foreach (var (joint, sn) in _r.Entries(_r.Obj(_r.Required(wo, "spread", mp + ".wings"), mp + ".wings.spread")))
                {
                    var jp = $"{mp}.wings.spread.{joint}";
                    var so = _r.Obj(sn, jp);
                    _r.OnlyKnown(so, jp, "outDeg", "backDeg", "holdParent", "stage");
                    wings[joint] = new KitWingSpread(_r.Num(_r.Required(so, "outDeg", jp), jp + ".outDeg"),
                                                     _r.Num(_r.Required(so, "backDeg", jp), jp + ".backDeg"),
                                                     so.TryGetPropertyValue("holdParent", out var hp) && _r.Bool(hp, jp + ".holdParent"),
                                                     so.TryGetPropertyValue("stage", out var st) ? _r.Str(st, jp + ".stage") : null);
                }
            }
            double M(string k, double d) => mo.TryGetPropertyValue(k, out var v) ? _r.Num(v, $"{mp}.{k}") : d;
            return new KitRaceMotion(M("strideScale", 1), M("armSwingScale", 1), M("runLeanAddDeg", 0), wings);
        });

        return new KitRace
        {
            Id = id,
            Weight = _r.Num(_r.Required(o, "weight", p), p + ".weight"),
            Player = o.TryGetPropertyValue("player", out var pl) && _r.Bool(pl, p + ".player"),
            Stature = OptNum("stature"),
            GearScale = OptNum("gearScale") ?? 1.0,
            RestSplayAddDeg = OptNum("restSplayAddDeg") ?? 0.0,
            NameFeature = o.TryGetPropertyValue("nameFeature", out var nf)
                ? _r.List(nf, p + ".nameFeature", (sn, sp) => _r.StrList(sn, sp)) : Array.Empty<IReadOnlyList<string>>(),
            Always = o.TryGetPropertyValue("always", out var al) ? _r.StrList(al, p + ".always") : Array.Empty<string>(),
            Palette = o.TryGetPropertyValue("palette", out var pa) ? _r.Map(pa, p + ".palette", ReadSwatch)
                : new Dictionary<string, KitSwatch>(StringComparer.Ordinal),
            Set = set,
            Remove = o.TryGetPropertyValue("remove", out var rm) ? _r.StrList(rm, p + ".remove") : Array.Empty<string>(),
            Add = add ?? new JsonArray(),
            AddBones = addBones ?? new JsonArray(),
            Posture = posture,
            HangCtrl = hang,
            Builds = Opt("builds", (n, bp) => _r.Map(n, bp, ReadBuild)),
            Heads = heads,
            Hair = Opt("hair", (n, hp) => _r.Map(n, hp, _r.StrList)),
            Beards = Opt("beards", (n, bp) => _r.Map(n, bp, _r.StrList)),
            Tones = tones,
            Features = features ?? new Dictionary<string, KitFeatureLayer>(StringComparer.Ordinal),
            Motion = motion ?? KitRaceMotion.Identity,
            Fit = Opt("fit", ReadRaceFit),
            Json = (JsonObject)o.DeepClone(),
        };
    }

    /// <summary>A race palette entry: hex and mat as the body system's species swatch requires them, and the
    /// optional emit, read so that D96's lint can see an emitting race swatch (no race glow in v1).</summary>
    private KitSwatch ReadSwatch(JsonNode? n, string p)
    {
        var o = _r.Obj(n, p);
        _r.OnlyKnown(o, p, "hex", "mat", "emit", "rough", "spec", "metal", "back");
        return new KitSwatch(_r.Hex(_r.Required(o, "hex", p), p + ".hex"), _r.Str(_r.Required(o, "mat", p), p + ".mat"),
                             o.TryGetPropertyValue("emit", out var e) ? _r.Num(e, p + ".emit") : null);
    }

    /// <summary>Spec 3.1.12's grammar. Names are checked by the race lints once the pieces are resolved; the hide
    /// rules are kept as written here and resolved (selector and cycle checks) beside the kit's.</summary>
    private KitRaceFit ReadRaceFit(JsonNode? n, string p)
    {
        var o = _r.Obj(n, p);
        _r.OnlyKnown(o, p, "family", "replace", "hide", "asBuilt", "holster", "wingYield");
        var replace = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (o.TryGetPropertyValue("replace", out var rn))
            foreach (var (old, nn) in _r.Entries(_r.Obj(rn, p + ".replace")))
                // A piece id, a list of ids, or null (nothing): the race wears the old piece as that.
                replace[old] = nn switch
                {
                    null => Array.Empty<string>(),
                    JsonArray => _r.StrList(nn, $"{p}.replace.{old}"),
                    _ => new[] { _r.Str(nn, $"{p}.replace.{old}") },
                };
        KitWingYield? yield = null;
        if (o.TryGetPropertyValue("wingYield", out var wy))
        {
            var wo = _r.Obj(wy, p + ".wingYield");
            _r.OnlyKnown(wo, p + ".wingYield", "pieces", "outDeg", "backDeg");
            yield = new KitWingYield(_r.StrList(_r.Required(wo, "pieces", p + ".wingYield"), p + ".wingYield.pieces"),
                                     _r.Num(_r.Required(wo, "outDeg", p + ".wingYield"), p + ".wingYield.outDeg"),
                                     _r.Num(_r.Required(wo, "backDeg", p + ".wingYield"), p + ".wingYield.backDeg"));
        }
        var holster = o.TryGetPropertyValue("holster", out var hn) ? _r.StrMap(hn, p + ".holster") : new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (from, to) in holster)
            if (from is not ("back" or "hip") || to is not ("back" or "hip"))
                throw new FormatException($"{File} {p}.holster: '{from}': '{to}' moves a holster point between back and hip only");
        var fit = new KitRaceFit
        {
            Family = o.TryGetPropertyValue("family", out var fn) ? _r.StrMap(fn, p + ".family") : new Dictionary<string, string>(StringComparer.Ordinal),
            Replace = replace,
            AsBuilt = o.TryGetPropertyValue("asBuilt", out var ab) ? _r.StrList(ab, p + ".asBuilt") : Array.Empty<string>(),
            Holster = holster,
            WingYield = yield,
        };
        if (o.TryGetPropertyValue("hide", out var hd))
            fit.Hide = _r.List(hd, p + ".hide", (rn2, rp) =>
            {
                var ro = _r.Obj(rn2, rp);
                _r.OnlyKnown(ro, rp, "hider", "hides");
                return new KitHideRule(_r.Str(_r.Required(ro, "hider", rp), rp + ".hider"), _r.StrList(_r.Required(ro, "hides", rp), rp + ".hides"), null);
            });
        return fit;
    }

    /// <summary>
    /// The race's body vocabulary: G's, then (in the composer's order, spec 3.1.10) the set rows merged into G's
    /// parts and bones, the removed parts dropped, the added parts and bones read. A race piece's forms are checked
    /// against it, so a shell on the Arval cranium or a strut riding a Solteria wing joint is a known name.
    /// </summary>
    private Vocab RaceVocab(KitRace race, string p)
    {
        var v = _g.Clone();
        _v = v;
        if (race.Set is { } set)
        {
            if (set.TryGetPropertyValue("bones", out var bn) && bn is JsonObject bones)
                foreach (var (id, fields) in _r.Entries(bones))
                    if (fields is JsonObject fo && fo.TryGetPropertyValue("ctrl", out var cn) && v.Bones.Contains(id))
                    {
                        var ctrl = _r.List(cn, $"{p}.set.bones.{id}.ctrl", Vec).ToArray();
                        v.BoneCtrl[id] = ctrl;
                        if (id.Contains(".R", StringComparison.Ordinal) && v.Bones.Contains(Flip(id)))
                            v.BoneCtrl[Flip(id)] = ctrl.Select(c => c with { Z = -c.Z }).ToArray();
                    }
            if (set.TryGetPropertyValue("parts", out var pn) && pn is JsonObject parts)
                foreach (var (id, fields) in _r.Entries(parts))
                {
                    if (fields is not JsonObject fo || !v.PartJson.TryGetValue(id, out var authored)) continue;
                    // The merged row the lints read: G's part with every set field replaced whole, as the composer
                    // replaces it.
                    var merged = (JsonObject)authored.DeepClone();
                    foreach (var (k, val) in fo) merged[k] = val?.DeepClone();
                    var sides = id.Contains(".R", StringComparison.Ordinal) && v.Parts.Contains(Flip(id)) ? new[] { id, Flip(id) } : new[] { id };
                    foreach (var side in sides)
                    {
                        v.PartJson[side] = merged;
                        if (fo.TryGetPropertyValue("radii", out var rr)) v.BlobRadii[side] = Vec(rr, $"{p}.set.parts.{id}.radii");
                        if (fo.TryGetPropertyValue("shellWith", out var sw))
                        {
                            var target = _r.Str(sw, $"{p}.set.parts.{id}.shellWith");
                            v.ShellWith[side] = side == id ? target : Flip(target);
                        }
                    }
                }
        }
        foreach (var id in race.Remove)
            foreach (var side in id.Contains(".R", StringComparison.Ordinal) ? new[] { id, Flip(id) } : new[] { id })
            {
                v.Parts.Remove(side);
                v.PartKind.Remove(side);
                v.Joins.Remove(side);
                v.PartBone.Remove(side);
                v.BlobRadii.Remove(side);
                v.BlobS.Remove(side);
                v.PartJson.Remove(side);
                v.ShellWith.Remove(side);
            }
        AddParts(race.Add, p + ".add");
        AddBones(race.AddBones, p + ".addBones");
        // The head's radii the lints evaluate R with: a race head shape that writes its own, else G's.
        if (race.Heads?.Values.FirstOrDefault(h => h.Radii is not null)?.Radii is { } hr) v.BlobRadii["head"] = hr;
        return v;
    }

    // ---- pieces -------------------------------------------------------------------------------------------

    /// <summary>One authored piece before D84's resolution. Slot, layer and group are null where not written.</summary>
    private sealed record Authored(string Id, string? Slot, int? Layer, string Surface, string? Material, string? Group,
                                   bool? FirstPerson, string? Covers, JsonArray Parts, IReadOnlyList<KitForm> Forms,
                                   string? Invalid, string? Race = null, string? Swatch = null);

    private List<Authored> ReadPieces(JsonArray arr)
    {
        var list = new List<Authored>();
        for (var i = 0; i < arr.Count; i++)
        {
            var path = $"pieces[{i}]";
            var o = _r.Obj(arr[i], path);
            // An entry made only of prose keys (a "_section" heading) is prose: skipped, never a notice.
            if (o.All(kv => LookConfigReader.IsProse(kv.Key))) continue;
            // A race-owned piece is read against its race's body (spec 3.1.5: authored on that body); an owner that
            // is no race leaves G's vocabulary in place and ReadPiece refuses the name.
            var owner = o.TryGetPropertyValue("race", out var rn) && rn is JsonValue rv && rv.GetValueKind() == JsonValueKind.String
                ? rv.GetValue<string>() : null;
            _v = VocabOf(owner);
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
                                      Array.Empty<KitForm>(), e.Message, owner));
            }
            finally
            {
                _v = _g;
            }
        }
        return list;
    }

    private Authored ReadPiece(JsonObject o, string path)
    {
        _r.OnlyKnown(o, path, "id", "slot", "layer", "surface", "material", "group", "firstPerson", "covers", "parts", "race", "swatch");
        var id = _r.Str(_r.Required(o, "id", path), path + ".id");
        path = $"pieces[{id}]";
        string? Opt(string k) => o.TryGetPropertyValue(k, out var n) ? _r.Str(n, $"{path}.{k}") : null;
        var race = Opt("race");
        if (race is not null && !_raceVocab.ContainsKey(race)) throw new FormatException($"{path}.race: '{race}' is not a race of this kit");
        var slot = Opt("slot");
        int? layer = o.TryGetPropertyValue("layer", out var ln) ? _r.Int(ln, path + ".layer") : null;
        var surface = Opt("surface") ?? "body";
        if (Array.IndexOf(SurfacesOf(), surface) < 0) throw new FormatException($"{path}.surface: '{surface}' is not a surface");
        // D103: a fixed piece bakes one swatch of its race's palette, so it must name it; any other surface takes
        // its colour from the look (skin, accent, hair, the item's material), where a swatch would be a second answer.
        var swatch = Opt("swatch");
        if (surface == "fixed" && swatch is null) throw new FormatException($"{path}.swatch: a fixed piece names the swatch it bakes");
        if (surface != "fixed" && swatch is not null) throw new FormatException($"{path}.swatch: only a fixed piece names a swatch");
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
        return new Authored(id, slot, layer, surface, Opt("material"), Opt("group"), fp, covers, parts, forms, null, race, swatch);
    }

    // Revision 3 (spec 3.1.4, D103) adds accent (substituted per look from the race's accent ramp, as hair is) and
    // fixed (a race colour baked as it is).
    private static string[] SurfacesOf() => new[] { "skin", "hair", "eye", "under", "body", "trim", "hum", "void", "tabard", "emblem", "accent", "fixed" };

    // "lods" (LC6; D175, spec 14.1.6): a kit part may carry the per-part level mask the mesher already honours (F2c), so
    // a multi-part name feature can leave its N parts out of LOD2 and draw one outline loft there instead (D129's body
    // share). The piece builder passes the key to the species parser untouched; without it here the key was read and
    // honoured by the engine but reported as unknown by Core, so Core and the engine disagreed about a valid part.
    private static readonly string[] SpeciesPartKeys =
    {
        "id", "kind", "gen", "swatch", "rides", "join", "fuse", "op", "regions", "mirror", "sway", "lod2", "lods", "skirt",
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
                // Revision 3: a race piece rides its race's joints (a wing joint, a tail joint), so a written rides is
                // checked against the body the piece is authored on, never left for the builder to miss.
                if (o.TryGetPropertyValue("rides", out var rd)) Name(_r.Str(rd, path + ".rides"), _joints, "joint", path + ".rides");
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
            for (var i = 0; i < pts.Count; i++)
            {
                // Revision 3 (spec 3.1.5 Seat): an L may list seats as its control points (a strap, a yoke), each
                // written as the same object a place takes, in seat mode, so it follows the outermost present shell.
                if (pts[i] is JsonObject seat)
                {
                    if (ReadPlace(seat, $"{path}.ctrl[{i}]").Mode != "seat")
                        throw new FormatException($"{path}.ctrl[{i}]: a control point is [x, y, z] or a seat");
                }
                else Vec3(pts[i], $"{path}.ctrl[{i}]", r);
            }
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
        _r.OnlyKnown(o, path, "weight", "baseMaterial", "armSplayDeg", "steps", "replaces", "variants", "signature", "races");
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
            Races = o.TryGetPropertyValue("races", out var rs) ? _r.StrList(rs, path + ".races") : Array.Empty<string>(),
        };
    }

    // ---- D84: sides, slots, layers, groups ----------------------------------------------------------------

    private IReadOnlyDictionary<string, KitPiece> Resolve(List<Authored> authored,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, KitFamily>> families, KitLayering layering,
        IReadOnlyDictionary<string, KitRace> races)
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

        // Revision 3 (spec 3.1.12): a race's fit.replace is a replacement too, and its replacement inherits the
        // replaced piece's slot, layer and group (D84) unless it restates them. One race piece may stand for several
        // (the Versyn harness for the robe, tunic and mail torsos), so an attribute it does not restate is inherited
        // only where every piece it replaces agrees; where they disagree it is a notice, never a first-wins pick.
        var fitSources = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var race in races.Values.Where(r => r.Fit is not null))
            foreach (var (old, news) in race.Fit!.Replace)
                foreach (var n in news)
                {
                    var list = fitSources.TryGetValue(AuthoredOf(n), out var l) ? l : fitSources[AuthoredOf(n)] = new List<string>();
                    if (!list.Contains(AuthoredOf(old))) list.Add(AuthoredOf(old));
                }
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        T? FromFit<T>(Authored a, string what, Func<Authored, int, T?> of, int depth)
        {
            if (depth >= 8 || !fitSources.TryGetValue(a.Id, out var olds)) return default;
            var values = olds.Where(byAuthored.ContainsKey).Select(o => of(byAuthored[o], depth + 1)).Where(v => v is not null).Distinct().ToArray();
            if (values.Length > 1 && ambiguous.Add($"{a.Id}|{what}"))
                Notice($"pieces[{a.Id}]: it replaces {string.Join(", ", olds)} in a race's fit, which disagree on its {what} ({string.Join(" / ", values)}); write it (D84)");
            return values.Length == 1 ? values[0] : default;
        }

        string? SlotOf(Authored a, int depth = 0)
        {
            if (a.Slot is not null) return a.Slot;
            if (depth < 8 && replacedBy.TryGetValue(a.Id, out var old) && byAuthored.TryGetValue(old, out var oa)) return SlotOf(oa, depth + 1);
            if (FromFit(a, "slot", SlotOf, depth) is { } fitSlot) return fitSlot;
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
            => a.Layer ?? (depth < 8 && replacedBy.TryGetValue(a.Id, out var old) && byAuthored.TryGetValue(old, out var oa) ? LayerOf(oa, depth + 1)
                           : FromFit(a, "layer", LayerOf, depth));
        string? GroupOf(Authored a, int depth = 0)
            => a.Group ?? (depth < 8 && replacedBy.TryGetValue(a.Id, out var old) && byAuthored.TryGetValue(old, out var oa) ? GroupOf(oa, depth + 1)
                           : FromFit(a, "group", GroupOf, depth));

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
            // A race garment no family names is worn for what it replaces (the harness under a chest item), so its
            // equipment slot, which the exemption, the glint and the chest-hem lints key on, is the replaced one's.
            if (equips.Length == 0 && fitSources.TryGetValue(a.Id, out var fitOlds))
                equips = fitOlds.SelectMany(o => users.TryGetValue(o, out var ou) ? ou.Select(x => x.Slot) : Enumerable.Empty<string>()).Distinct().ToArray();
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
                    Parts = a.Parts, Forms = a.Forms, InvalidReason = invalid, Race = a.Race, Swatch = a.Swatch,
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
        RefuseCycles(rules, 0, pieces);
        for (var i = 0; i < rules.Count; i++)
            if (rules[i].InvalidReason is { } why) Notice($"hideRules[{i}] ({rules[i].Hider}): invalid: {why}");
        return rules;
    }

    /// <summary>
    /// Spec 3.1.12: a race's own hide rules, evaluated to the same fixed point as the kit's, so they are refused by
    /// the same two checks: a selector that names no piece, and a cycle, which is found over the kit's valid rules
    /// and the race's together (a race rule that closes a loop with a kit rule would make that race's looks
    /// flicker as surely as a loop inside either list).
    /// </summary>
    private void ResolveRaceHides(KitRace race, IReadOnlyList<KitHideRule> kitRules, IReadOnlyDictionary<string, KitPiece> pieces)
    {
        if (race.Fit is not { } fit || fit.Hide.Count == 0) return;
        var all = kitRules.Where(r => r.InvalidReason is null).ToList();
        var first = all.Count;
        foreach (var rule in fit.Hide)
        {
            string? invalid = null;
            foreach (var sel in rule.Hides.Prepend(rule.Hider))
                if (!pieces.Values.Any(p => KitCatalog.Matches(sel, p)))
                    invalid ??= $"'{sel}' names no piece (a selector is group:<name> or piece:<id>)";
            all.Add(rule with { InvalidReason = invalid });
        }
        RefuseCycles(all, first, pieces);
        fit.Hide = all.Skip(first).ToArray();
        for (var i = 0; i < fit.Hide.Count; i++)
            if (fit.Hide[i].InvalidReason is { } why) Notice($"races.{race.Id}.fit.hide[{i}] ({fit.Hide[i].Hider}): invalid: {why}");
    }

    /// <summary>
    /// The rounds of HiddenAmong settle only if no piece can (through any chain of rules) hide a piece that hides
    /// it: every rule from index <paramref name="from"/> on that lies on such a cycle (over every valid rule in the
    /// list) is refused, so a cycle shows as a notice instead of a look that flickers between two answers.
    /// </summary>
    private static void RefuseCycles(List<KitHideRule> rules, int from, IReadOnlyDictionary<string, KitPiece> pieces)
    {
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
        for (var i = from; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (rule.InvalidReason is null && pieces.Values.Any(p => onCycle.Contains(p.Id) && KitCatalog.Matches(rule.Hider, p)
                                                                   && rule.Hides.Any(s => pieces.Values.Any(q => onCycle.Contains(q.Id) && KitCatalog.Matches(s, q)))))
                rules[i] = rule with { InvalidReason = "the rules could hide its own hider (a cycle), so it is refused" };
        }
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
        {
            // A race piece's shell crosses its race's joins (a cranium's join to the head), not G's.
            _v = VocabOf(p.Race);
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
        _v = _g;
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

    // ---- revision 3: the race lints (spec 3.1.10, 3.1.12; T42's S1a rows) ------------------------------------

    /// <summary>
    /// Spec 3.1.10's lints and 3.1.12's names, one notice each. They hold a race to the things the composer, the
    /// assembler, the placer and the look functions rely on but never re-check: G's topology and region ids, the
    /// three key hexes, an unjoined DETAIL part for every non-key colour, the bind, quiet tones (and a rich race
    /// that really is richer), detail layers drawn from the race's own pieces, name features that survive every LOD
    /// and every outfit, a fit that names real families and pieces, exactly one player race (Planoman), a hit for
    /// every build, weights that sum to 1, and no race glow. The shipped kit is held to zero notices, so a race
    /// that breaks one is a red test the day it is written.
    /// </summary>
    private void LintRaces(KitCatalog kit)
    {
        if (kit.Races.Count == 0)
            Notice("races: missing (revision 3, D90): a kit names its races, Planoman's an empty block, so every look knows its body");
        var valid = kit.Races.Values.Where(r => r.InvalidReason is null).ToArray();

        // D92: one player race, Planoman, and player.race names it.
        var players = valid.Where(r => r.Player).Select(r => r.Id).ToArray();
        if (players.Length != 1)
            Notice($"races: exactly one race is marked player (D92), not {players.Length}{(players.Length > 0 ? $" ({string.Join(", ", players)})" : "")}");
        foreach (var id in players.Where(id => id != KitCatalog.Planoman))
            Notice($"races.{id}.player: players are Planoman only (D92)");
        if (kit.Player.Race is null) Notice("player.race: missing (D92): the player's race is planoman");
        else if (kit.Player.Race != KitCatalog.Planoman || !players.Contains(kit.Player.Race))
            Notice($"player.race: '{kit.Player.Race}' must be planoman, the one race marked player (D92)");

        // D93: the mix preview draws a race by the weights, so the weights present must be a distribution.
        if (valid.Length > 0)
        {
            var sum = valid.Sum(r => r.Weight);
            if (Math.Abs(sum - 1) > 1e-6) Notice($"races: the weights present sum to {F(sum)}, not 1 (the mix preview draws by them, D93)");
            foreach (var r in valid.Where(r => r.Weight < 0)) Notice($"races.{r.Id}.weight: {F(r.Weight)} is not a share");
        }

        // D107: the builds the envelope gates exist.
        if (kit.Envelope.PlayerBuilds is not { } pb) Notice("envelope.playerBuilds: missing (D107): the builds the envelope gates (the player's, standard)");
        else
        {
            if (pb.Count == 0) Notice("envelope.playerBuilds: empty; the envelope gates at least the player's build (D107)");
            foreach (var b in pb.Where(b => !kit.Builds.ContainsKey(b))) Notice($"envelope.playerBuilds: '{b}' is not a build");
        }

        // D110 on G: a companion is shelled with a part that exists.
        foreach (var (companion, target) in kit.ShellWith.Where(kv => !_g.Parts.Contains(kv.Value)))
            Notice($"base.parts[{companion}].shellWith: '{target}' is not a part of the base body (D110)");

        foreach (var race in valid) LintRace(kit, race);
        foreach (var line in KitLints.NameFeatureNeverHidden(kit)) Notice(line);
        foreach (var line in KitLints.RaceFitKeepsEveryStep(kit)) Notice(line);

        // Owners: a race piece goes only on its race, a fixed piece bakes its race's swatch, and no race piece hums.
        foreach (var p in kit.Pieces.Values.Where(p => p.InvalidReason is null && p.Side != "L"))
        {
            if (p.Race is not null && p.Surface == "hum")
                Notice($"pieces[{p.AuthoredId}]: a race piece has no hum surface: race glow is flair, the players' layer (D96)");
            if (p.Surface == "fixed")
            {
                if (p.Race is null) Notice($"pieces[{p.AuthoredId}]: a fixed piece bakes a swatch of its race's palette, so it names its race (D103)");
                else if (kit.Races.TryGetValue(p.Race, out var owner) && !owner.Palette.ContainsKey(p.Swatch!) && kit.Base["palette"]?[p.Swatch!] is null)
                    Notice($"pieces[{p.AuthoredId}]: swatch '{p.Swatch}' is not in race {p.Race}'s palette (D103)");
            }
        }
        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null))
            {
                foreach (var r in f.Races.Where(r => !kit.Races.ContainsKey(r)))
                    Notice($"families.{slot}.{name}.races: '{r}' is not a race");
                foreach (var id in KitLints.FamilyPieceIds(f))
                    if (kit.Pieces.TryGetValue(id, out var pc) && pc.Race is { } owner && !f.Races.Contains(owner))
                        Notice($"families.{slot}.{name}: '{id}' belongs to race {owner}, which alone may wear it (a family names it only with races [{owner}])");
            }
    }

    private void LintRace(KitCatalog kit, KitRace race)
    {
        var p = $"races.{race.Id}";
        var v = _raceVocab[race.Id];
        var isG = race.Id == KitCatalog.Planoman;
        bool Exists(string reference) => KitCatalog.Expand(reference).All(kit.Pieces.ContainsKey);
        bool OwnedHere(string reference) => KitCatalog.Expand(reference).All(id => kit.Pieces.TryGetValue(id, out var pc) && pc.Race == race.Id);

        // Topology (spec 3.1.10): a race keeps G's 19 joints in order and its added bones follow them, so set may
        // move a bone but never rename, re-parent or re-joint it, and an added bone hangs from a bone already there.
        if (race.Set?["bones"] is JsonObject setBones)
            foreach (var (id, fields) in _r.Entries(setBones))
            {
                if (!_g.Bones.Contains(id)) { Notice($"{p}.set.bones: '{id}' is not a bone of G"); continue; }
                foreach (var key in ((JsonObject)fields!).Select(kv => kv.Key).Where(k => k is "id" or "joints" or "parent" or "parentJoint" or "mirror" or "role"))
                    Notice($"{p}.set.bones.{id}.{key}: a race keeps G's 19 joints in order; set moves a bone, never renames, re-parents or re-joints it");
            }
        if (race.Set?["parts"] is JsonObject setParts)
            foreach (var (id, fields) in _r.Entries(setParts))
            {
                if (!_g.Parts.Contains(id)) Notice($"{p}.set.parts: '{id}' is not a part of G");
                else if (((JsonObject)fields!).ContainsKey("id")) Notice($"{p}.set.parts.{id}.id: set never renames a part");
            }
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in race.Remove)
        {
            if (!_g.Parts.Contains(id)) Notice($"{p}.remove: '{id}' is not a part of G");
            if (KitCatalog.RegionParts.Contains(id))
                Notice($"{p}.remove: '{id}' is one of the 8 region parts, which the assembler reads a vertex's kind by (fact 92)");
            removed.Add(id);
            removed.Add(Flip(id));
        }
        var addIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in race.Add.OfType<JsonObject>())
        {
            var id = (string)part["id"]!;
            if (_g.Parts.Contains(id) && !removed.Contains(id) || !addIds.Add(id))
                Notice($"{p}.add: '{id}' is already a part of the body; an added part has an id of its own");
        }
        var bones = new HashSet<string>(_g.Bones, StringComparer.Ordinal);
        var joints = new HashSet<string>(_g.Joints, StringComparer.Ordinal);
        for (var i = 0; i < race.AddBones.Count; i++)
        {
            var bp = $"{p}.addBones[{i}]";
            var bo = (JsonObject)race.AddBones[i]!;
            var id = bo["id"] is JsonValue iv && iv.GetValueKind() == JsonValueKind.String ? iv.GetValue<string>() : "";
            var parent = bo["parent"] is JsonValue pv && pv.GetValueKind() == JsonValueKind.String ? pv.GetValue<string>() : null;
            var pj = bo["parentJoint"] is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number ? (int?)jv.GetValue<double>() : null;
            if (bones.Contains(id)) Notice($"{bp}: '{id}' is already a bone");
            if (parent is null || !bones.Contains(parent))
                Notice($"{bp}: its parent '{parent}' is not a bone of G or an earlier added bone (the added bones follow G's joints)");
            else if (pj is not { } j || !joints.Contains($"{parent}.{j}"))
                Notice($"{bp}: parentJoint {pj} is not a joint of '{parent}'");
            var mirror = bo["mirror"] is JsonValue mv && mv.GetValueKind() == JsonValueKind.True;
            var js = bo["joints"] is JsonArray ja ? ja.OfType<JsonValue>().Select(x => (int)x.GetValue<double>()).ToArray() : Array.Empty<int>();
            foreach (var (name, _) in Sides(id, mirror))
            {
                bones.Add(name);
                foreach (var k in js) joints.Add($"{name}.{k}");
            }
        }

        // The 8 region ids and the 3 key hexes (fact 92): the assembler finds a vertex's kind by the first and solves
        // the second by hex, so a race may restate a key's mat (scaled skin is gloss) but never its colour.
        foreach (var region in KitCatalog.RegionParts.Where(r => !v.Parts.Contains(r)))
            Notice($"{p}: the body has no '{region}', one of the 8 region parts the assembler reads a vertex's kind by (fact 92)");
        var basePalette = kit.Base["palette"] as JsonObject;
        foreach (var key in KitCatalog.KeySwatches)
        {
            var g = basePalette?[key]?["hex"] is JsonValue gv && gv.GetValueKind() == JsonValueKind.String ? gv.GetValue<string>() : null;
            if (race.Palette.TryGetValue(key, out var sw) && !string.Equals(sw.Hex, g, StringComparison.OrdinalIgnoreCase))
                Notice($"{p}.palette.{key}: a race may change a key swatch's mat, never its hex ({sw.Hex} against base {g ?? "none"}; fact 92)");
        }

        // A part in a non-key swatch (claw, nail, armature, gilt, veil, eye) is DETAIL with no join: only the keys
        // are substituted (fact 92), and a smooth union would blend a key colour into a baked one.
        var bodySwatch = kit.Base["bodySwatch"] is JsonValue bs && bs.GetValueKind() == JsonValueKind.String ? bs.GetValue<string>() : "skin";
        var seen = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance);
        foreach (var (id, json) in v.PartJson)
        {
            if (!seen.Add(json)) continue;     // a mirrored pair is one authored row
            var sw = json["swatch"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.String ? sv.GetValue<string>() : bodySwatch;
            if (KitCatalog.KeySwatches.Contains(sw)) continue;
            var detail = json["fuse"] is JsonValue fv && fv.GetValueKind() == JsonValueKind.String && fv.GetValue<string>() == "detail";
            if (!detail || json.ContainsKey("join"))
                Notice($"{p}: part '{id}' in swatch '{sw}' must be fuse detail with no join: only the 3 key swatches are substituted, and a join would blend a key into it (fact 92)");
        }

        // The bind is the rotated hang, for every race (spec 3.1.10): a race that restates its arm controls must
        // write exactly its hang turned by the root's bind; one that restates only its hang gets that by composition.
        var hang = race.HangCtrl ?? kit.HangCtrl;
        if (race.HangCtrl is { } rh && rh.Count != kit.HangCtrl.Count)
            Notice($"{p}.arms.hangCtrl: {rh.Count} points, one per arm control ({kit.HangCtrl.Count})");
        if (race.Set?["bones"]?["arm.R"]?["ctrl"] is JsonArray armCtrl)
        {
            var row = new JsonObject { ["bones"] = new JsonArray(new JsonObject { ["id"] = "arm.R", ["ctrl"] = armCtrl.DeepClone() }) };
            foreach (var line in KitLints.BindIsTheRotatedHang(row, hang, kit.BindSplayDeg)) Notice($"{p}.set: {line}");
        }

        // Builds and hit (D95): a race's own builds, each with its hit; Planoman's are the root builds.
        var builds = race.Builds ?? (isG ? kit.Builds : null);
        if (race.Builds is null && !isG) Notice($"{p}.builds: missing: a race other than Planoman restates its builds, each with its own hit (D95)");
        if (builds is not null)
        {
            var where = race.Builds is null ? "builds" : $"{p}.builds";
            foreach (var (b, _) in builds.Where(kv => kv.Value.Hit is null))
                Notice($"{where}.{b}.hit: missing: every build of every race stores its hit (D95, spec 9.4)");
            if (race.Stature is { } st && builds.TryGetValue("standard", out var std) && Math.Abs(std.Fit * KitCatalog.PlanStature - st) > 0.005 + 1e-9)
                Notice($"{p}.stature: {F(st)} is not builds.standard.fit x {F(KitCatalog.PlanStature)} = {F(std.Fit * KitCatalog.PlanStature)} within 0.005 (D98)");
        }

        // Colour (D103, D96): quiet tones and anatomy swatches, a rich race really richer, no race glow.
        foreach (var (name, sw) in race.Palette)
        {
            if (!KitCatalog.KeySwatches.Contains(name))
            {
                var s = LookColor.FromHex(sw.Hex).ToHsv().S;
                if (s > 0.43 + 1e-9) Notice($"{p}.palette.{name}: {sw.Hex} has saturation {s:0.000}, above 0.43 (D103)");
            }
            // D96 as D196 amends it (the owner's Solteria answer, 2026-10-16): the one race swatch that may emit is the
            // energy membrane's ("membrane" on the shading class flame, drawn by FW3b's film). The rule lives once, in
            // ChannelLint.RaceGlowRefusal, which the channel table's lint reads too, so the kit and the table cannot drift.
            if (ChannelLint.RaceGlowRefusal(name, sw.Mat, sw.Emit) is { } why)
                Notice($"{p}.palette.{name}: {why}");
        }
        if (race.Tones is { } tones)
        {
            if (tones.Skin.Count != kit.SkinTones.Count)
                Notice($"{p}.tones.skin: {tones.Skin.Count} tones; a race's skin ramp has {kit.SkinTones.Count}, on Planoman's luma ladder (D103)");
            foreach (var line in KitLints.RaceTonesAreQuiet(tones, $"{p}.tones")) Notice(line);
            if (tones.Rich) foreach (var line in KitLints.RicherThanPlanoman(tones.Skin, kit.SkinTones, $"{p}.tones.skin")) Notice(line);
        }

        // Identity tables name real pieces and real parts.
        foreach (var (name, list) in (race.Hair ?? new Dictionary<string, IReadOnlyList<string>>()).Concat(race.Beards ?? new Dictionary<string, IReadOnlyList<string>>()))
            foreach (var id in list.Where(id => !Exists(id))) Notice($"{p}.hair/beards.{name}: '{id}' is not a piece");
        foreach (var (head, h) in race.Heads ?? new Dictionary<string, KitRaceHead>())
            if (h.Parts is { } hp)
                foreach (var (id, _) in _r.Entries(hp).Where(e => !v.Parts.Contains(e.Key)))
                    Notice($"{p}.heads.{head}.parts: '{id}' is not a part of {race.Id}'s body");

        // Detail layers (D99, D102): up to three options of the race's own pieces, a weight for each summing to 1,
        // a default, and a climate map onto real options.
        foreach (var (layer, f) in race.Features)
        {
            var lp = $"{p}.features.{layer}";
            if (f.Options.Count is 0 or > 3) Notice($"{lp}.options: {f.Options.Count} options; a detail layer has one to three (D99)");
            foreach (var (opt, ids) in f.Options)
                foreach (var id in ids)
                    if (!Exists(id)) Notice($"{lp}.options.{opt}: '{id}' is not a piece");
                    else if (!OwnedHere(id)) Notice($"{lp}.options.{opt}: '{id}' is not owned by {race.Id} (a detail layer draws its own race's pieces, D102)");
            foreach (var w in f.Weights.Keys.Where(k => !f.Options.ContainsKey(k))) Notice($"{lp}.weights: '{w}' is not an option");
            foreach (var o in f.Options.Keys.Where(k => !f.Weights.ContainsKey(k))) Notice($"{lp}.weights: option '{o}' has no weight");
            var sum = f.Weights.Values.Sum();
            if (f.Weights.Count > 0 && Math.Abs(sum - 1) > 1e-6) Notice($"{lp}.weights: they sum to {F(sum)}, not 1");
            if (!f.Options.ContainsKey(f.Default)) Notice($"{lp}.default: '{f.Default}' is not an option");
            if (f.Climate is { } climate)
                foreach (var (c, o) in climate)
                {
                    if (c is not ("cold" or "damp" or "mild")) Notice($"{lp}.climate: '{c}' is not cold, damp or mild");
                    if (!f.Options.ContainsKey(o)) Notice($"{lp}.climate.{c}: '{o}' is not an option");
                }
        }
        foreach (var id in race.Always)
            if (!Exists(id)) Notice($"{p}.always: '{id}' is not a piece");
            else if (!OwnedHere(id)) Notice($"{p}.always: '{id}' is not owned by {race.Id}");

        // Name features (D99, D109): non-empty any-of sets of real groups or parts, every part of every member
        // flagged lod2 so the mesher keeps it where villagers are seen only as silhouettes.
        for (var i = 0; i < race.NameFeature.Count; i++)
        {
            var np = $"{p}.nameFeature[{i}]";
            var set = race.NameFeature[i];
            if (set.Count == 0) Notice($"{np}: an any-of set names at least one group or part");
            foreach (var m in set)
                if (m.StartsWith("group:", StringComparison.Ordinal))
                {
                    var members = kit.Pieces.Values.Where(pc => pc.InvalidReason is null && pc.Group == m[6..] && pc.Race == race.Id && pc.Side != "L").ToArray();
                    if (members.Length == 0) Notice($"{np}: '{m}' names no group of {race.Id}'s pieces");
                    foreach (var pc in members)
                        for (var k = 0; k < pc.Forms.Count; k++)
                            if (!Lod2(pc.Forms[k].Json))
                                Notice($"{np}: '{pc.AuthoredId}' part {k} has no \"lod2\": true; a name feature survives every LOD (D109)");
                }
                else if (m.StartsWith("part:", StringComparison.Ordinal))
                {
                    if (!v.PartJson.TryGetValue(m[5..], out var pj)) Notice($"{np}: '{m}' is not a part of {race.Id}'s body");
                    else if (!Lod2(pj)) Notice($"{np}: part '{m[5..]}' has no \"lod2\": true; a name feature survives every LOD (D109)");
                }
                else Notice($"{np}: '{m}' is group:<name> or part:<id>");
        }

        foreach (var joint in race.Motion.Wings.Keys.Where(j => !v.Joints.Contains(Side(j, "R"))))
            Notice($"{p}.motion.wings.spread: '{joint}' is not a joint of {race.Id}'s body");
        // LC10: a stage the root timing does not hold would leave that joint on the linear blend while its siblings
        // play their stages, the very insect opening the stages exist to replace, silently. A visible notice instead.
        foreach (var (joint, ws) in race.Motion.Wings.Where(kv => kv.Value.Stage is { } st && !kit.Motion.WingUnfurl.Stages.ContainsKey(st)))
            Notice($"{p}.motion.wings.spread.{joint}.stage: '{ws.Stage}' is not a stage of motion.wingUnfurl");
        foreach (var (companion, target) in race.ShellWith.Where(kv => !v.Parts.Contains(kv.Value)))
            Notice($"{p}: part '{companion}' is shelled with '{target}', which is not a part of the body (D110)");

        if (race.Fit is { } fit) LintFit(kit, race, fit, p);
    }

    private static bool Lod2(JsonObject part) => part["lod2"] is JsonValue lv && lv.GetValueKind() == JsonValueKind.True;

    /// <summary>Spec 3.1.12: every key of a fit names a real family or piece, a family is drawn as another of the
    /// same slot, a replacement is never another race's piece, a worn prop is replaced or as built (never both),
    /// and a replacement of a signature stands for that family's read on this race alone (no borrowing).</summary>
    private void LintFit(KitCatalog kit, KitRace race, KitRaceFit fit, string p)
    {
        var fp = p + ".fit";
        bool Exists(string reference) => KitCatalog.Expand(reference).All(kit.Pieces.ContainsKey);
        string? OwnerOf(string reference) => KitCatalog.Expand(reference).Select(id => kit.Pieces.TryGetValue(id, out var pc) ? pc.Race : null).FirstOrDefault(r => r is not null);
        foreach (var (from, to) in fit.Family)
        {
            var a = KitLints.FamilyOf(kit, from);
            var b = KitLints.FamilyOf(kit, to);
            if (a is null) Notice($"{fp}.family: '{from}' is not a family (<slot>.<family>)");
            if (b is null) Notice($"{fp}.family.{from}: '{to}' is not a family (<slot>.<family>)");
            if (a is not null && b is not null && a.EquipSlot != b.EquipSlot)
                Notice($"{fp}.family.{from}: '{to}' is a {b.EquipSlot} family; a race draws a family as another of the same slot");
            if (b is { Races.Count: > 0 } && !b.Races.Contains(race.Id))
                Notice($"{fp}.family.{from}: '{to}' may be worn by {string.Join(", ", b.Races)} alone");
        }
        foreach (var (old, news) in fit.Replace)
        {
            if (!Exists(old)) Notice($"{fp}.replace: '{old}' is not a piece");
            foreach (var n in news)
                if (!Exists(n)) Notice($"{fp}.replace.{old}: '{n}' is not a piece");
                else if (OwnerOf(n) is { } owner && owner != race.Id) Notice($"{fp}.replace.{old}: '{n}' belongs to race {owner}");
        }
        foreach (var id in fit.AsBuilt)
        {
            if (!Exists(id)) Notice($"{fp}.asBuilt: '{id}' is not a piece");
            else if (!id.StartsWith("prop.", StringComparison.Ordinal)) Notice($"{fp}.asBuilt: '{id}' is not a worn prop (prop.*)");
            if (fit.Replace.ContainsKey(id)) Notice($"{fp}.asBuilt: '{id}' is also replaced; a worn prop is one or the other");
        }
        if (fit.WingYield is { } wy)
            foreach (var id in wy.Pieces.Where(id => !Exists(id))) Notice($"{fp}.wingYield.pieces: '{id}' is not a piece");

        // T14's no-borrowing half through a replacement: the piece that stands for a signature on this race is that
        // family's read, so no other family may use it.
        var signatureOwner = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null))
                foreach (var s in f.Signature.SelectMany(KitCatalog.Expand)) signatureOwner.TryAdd(s, $"{slot}.{name}");
        foreach (var (old, news) in fit.Replace)
            foreach (var owner in KitCatalog.Expand(old).Select(o => signatureOwner.TryGetValue(o, out var w) ? w : null).OfType<string>().Distinct())
                foreach (var n in news.SelectMany(KitCatalog.Expand).Distinct())
                    foreach (var (slot, fams) in kit.Families)
                        foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null && $"{slot}.{kv.Key}" != owner))
                            if (KitLints.FamilyPieceIds(f).Contains(n))
                                Notice($"{fp}.replace.{old}: '{n}' stands for {owner}'s signature on {race.Id}, and {slot}.{name} uses it too (no family borrows another's read)");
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

    // ---- revision 3: the race checks (spec 3.1.10, 3.1.12) -------------------------------------------------

    /// <summary>
    /// D103: a race's skin and accent tones are identity, never muted, so each is capped where a villager can
    /// never show a colour above T9's 0.45 through them: HSV saturation 0.43, or 0.50 on a <c>rich</c> race (the
    /// Arval, world:160), whose vertices T9 allows 0.50.
    /// </summary>
    public static IReadOnlyList<string> RaceTonesAreQuiet(KitRaceTones tones, string path)
    {
        var lines = new List<string>();
        var cap = tones.Rich ? 0.50 : 0.43;
        foreach (var (name, list) in new[] { ("skin", tones.Skin), ("accent", tones.Accent) })
            for (var i = 0; i < list.Count; i++)
            {
                var s = LookColor.FromHex(list[i]).ToHsv().S;
                if (s > cap + 1e-9)
                    lines.Add($"{path}.{name}[{i}]: {list[i]} has saturation {s:0.000}, above {cap:0.00}{(tones.Rich ? " (a rich race's cap)" : "")} (D103)");
            }
        return lines;
    }

    /// <summary>
    /// D103's rule that can fail: a rich race's skin is richer than Planoman's index by index, its saturation at
    /// least Planoman's + 0.05 at every index, and from the second index on its hue at least 5 degrees redder (nearer
    /// 0, read on the shorter way round the wheel). The first (palest) index is the lore's "warm deep-ivory", held to
    /// the saturation rule alone.
    /// </summary>
    public static IReadOnlyList<string> RicherThanPlanoman(IReadOnlyList<string> raceSkin, IReadOnlyList<string> planomanSkin, string path)
    {
        var lines = new List<string>();
        if (raceSkin.Count != planomanSkin.Count)
            lines.Add($"{path}: {raceSkin.Count} tones against Planoman's {planomanSkin.Count}; richer is read index by index (D103)");
        for (var i = 0; i < Math.Min(raceSkin.Count, planomanSkin.Count); i++)
        {
            var (hr, sr, _) = LookColor.FromHex(raceSkin[i]).ToHsv();
            var (hp, sp, _) = LookColor.FromHex(planomanSkin[i]).ToHsv();
            if (sr < sp + 0.05 - 1e-9)
                lines.Add($"{path}[{i}]: {raceSkin[i]} has saturation {sr:0.000}, under Planoman's {sp:0.000} + 0.05 (D103: a rich race is richer at every index)");
            if (i == 0) continue;
            var redder = hp - hr;
            if (redder > 180) redder -= 360;
            if (redder <= -180) redder += 360;
            if (redder < 5 - 1e-9)
                lines.Add($"{path}[{i}]: hue {hr:0.0} is {redder:0.0} degrees redder than Planoman's {hp:0.0}, under 5 (D103)");
        }
        return lines;
    }

    /// <summary>"&lt;slot&gt;.&lt;family&gt;" to the family, or null.</summary>
    public static KitFamily? FamilyOf(KitCatalog kit, string key)
    {
        var dot = key.IndexOf('.');
        return dot > 0 && kit.Families.TryGetValue(key[..dot], out var fams) && fams.TryGetValue(key[(dot + 1)..], out var f) ? f : null;
    }

    /// <summary>Every final piece id a family can show: its steps, both sides of its replacements, its variants and
    /// its signature.</summary>
    public static IReadOnlySet<string> FamilyPieceIds(KitFamily f)
        => f.Steps.Values.SelectMany(x => x).Concat(f.Replaces.Values.SelectMany(r => r.SelectMany(x => x.New.Prepend(x.Old))))
            .Concat(f.Variants.SelectMany(v => v.Add.Concat(v.Remove))).Concat(f.Signature).SelectMany(KitCatalog.Expand)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The pieces a race wears in place of <paramref name="id"/> under its fit.replace (spec 3.1.12): the value of the
    /// key naming the id or its ".X" pair, a ".X" replacement keeping the side it replaces, nothing for null; the id
    /// itself when no key names it.
    /// </summary>
    public static IReadOnlyList<string> WornAs(KitRaceFit? fit, string id)
    {
        if (fit is null) return new[] { id };
        var side = id.EndsWith(".R", StringComparison.Ordinal) ? "R" : id.EndsWith(".L", StringComparison.Ordinal) ? "L" : "";
        IReadOnlyList<string>? news = null;
        if (fit.Replace.TryGetValue(id, out var exact)) news = exact;
        else if (side.Length > 0 && fit.Replace.TryGetValue(id[..^1] + "X", out var pair)) news = pair;
        if (news is null) return new[] { id };
        return news.SelectMany(n => n.EndsWith(".X", StringComparison.Ordinal) && side.Length > 0 ? new[] { n[..^1] + side } : KitCatalog.Expand(n)).ToArray();
    }

    /// <summary>
    /// D104, D17: on every race with a fit, every family it wears (drawn through fit.family where mapped) still
    /// adds or replaces a visible piece at each step after the race's replacements, so a veteran's step bonus shows
    /// on every race. A race-only family is checked where a map reaches it.
    /// </summary>
    public static IReadOnlyList<string> RaceFitKeepsEveryStep(KitCatalog kit)
    {
        var lines = new List<string>();
        foreach (var race in kit.Races.Values.Where(r => r.InvalidReason is null && r.Fit is not null))
            foreach (var (slot, fams) in kit.Families)
                foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null && kv.Value.Races.Count == 0))
                {
                    var key = $"{slot}.{name}";
                    var mapped = race.Fit!.Family.TryGetValue(key, out var to) ? to : null;
                    var target = mapped is null ? f : FamilyOf(kit, mapped);
                    if (target is null || target.InvalidReason is not null || target.Races.Count > 0 && !target.Races.Contains(race.Id)) continue;
                    for (var k = 2; k <= 4; k++)
                    {
                        var before = kit.PiecesFor(target, k - 1, -1).SelectMany(id => WornAs(race.Fit, id)).ToHashSet(StringComparer.Ordinal);
                        var after = kit.PiecesFor(target, k, -1).SelectMany(id => WornAs(race.Fit, id)).ToHashSet(StringComparer.Ordinal);
                        if (before.SetEquals(after))
                            lines.Add($"races.{race.Id}.fit: {key}{(mapped is null ? "" : $" (drawn as {mapped})")} step {k} adds or replaces nothing on {race.Id} after its replacements (D17, D104)");
                    }
                }
        return lines;
    }

    /// <summary>
    /// D99, spec 3.1.12 NameFeatureNeverHidden: for every any-of set of every race's name feature, some member is in
    /// every look and nothing can take it away. A member is in every look when it is a part of the race's body, an
    /// always-worn piece, or a detail layer every one of whose options draws it; it is taken away by a fit.replace that
    /// keeps no member, or by a hide rule (the kit's or the race's) whose hider lies OUTSIDE the set. A member that
    /// hides another keeps the set alive (the Nerrus visor folds down over its crown, D105), which is why the hider
    /// is read: the rules settle to one fixed point, and the member nothing outside hides is always the one left.
    /// </summary>
    public static IReadOnlyList<string> NameFeatureNeverHidden(KitCatalog kit)
    {
        var lines = new List<string>();
        foreach (var race in kit.Races.Values.Where(r => r.InvalidReason is null))
        {
            var rules = kit.HideRules.Concat(race.Fit?.Hide ?? Array.Empty<KitHideRule>()).Where(r => r.InvalidReason is null).ToArray();
            var body = BodyParts(kit, race);
            for (var i = 0; i < race.NameFeature.Count; i++)
            {
                var set = race.NameFeature[i];
                var groups = set.Where(m => m.StartsWith("group:", StringComparison.Ordinal)).Select(m => m[6..]).ToHashSet(StringComparer.Ordinal);
                bool Member(KitPiece p) => p.Race == race.Id && p.Group is { } g && groups.Contains(g);
                bool HiddenFromOutside(KitPiece p)
                    => rules.Any(r => r.Hides.Any(s => KitCatalog.Matches(s, p))
                                   && kit.Pieces.Values.Any(h => h.InvalidReason is null && !Member(h) && KitCatalog.Matches(r.Hider, h)));
                bool Replaced(KitPiece p)
                {
                    var worn = WornAs(race.Fit, p.Id);
                    return !(worn.Count == 1 && worn[0] == p.Id) && !worn.Any(n => kit.Pieces.TryGetValue(n, out var q) && Member(q));
                }
                bool Survives(string id) => kit.Pieces.TryGetValue(id, out var p) && p.InvalidReason is null && Member(p) && !HiddenFromOutside(p) && !Replaced(p);
                var alwaysThere = set.Any(m => m.StartsWith("part:", StringComparison.Ordinal) && body.Contains(m[5..]))
                               || race.Always.SelectMany(KitCatalog.Expand).Any(Survives)
                               || race.Features.Values.Any(layer => layer.Options.Count > 0
                                      && layer.Options.Values.All(ids => ids.SelectMany(KitCatalog.Expand).Any(Survives)));
                if (!alwaysThere)
                    lines.Add($"races.{race.Id}.nameFeature[{i}] [{string.Join(", ", set)}]: some look can leave every member hidden or absent (D99): " +
                              "no member is a body part, an always-worn piece or a detail layer drawn in every look that no outside hide rule or replacement removes");
            }
        }
        return lines;
    }

    /// <summary>
    /// Spec 3.1.12 RolePropsFitEveryRace: every worn prop (the prop.* pieces a role preset's props names, read by the
    /// caller from npc-looks.json) is, on every race but Planoman, either a fit.replace key or in fit.asBuilt, so the
    /// next role prop is decided per race before it ships, never discovered on a crest.
    /// </summary>
    public static IReadOnlyList<string> RolePropsFitEveryRace(KitCatalog kit, IEnumerable<string> wornProps)
    {
        var lines = new List<string>();
        var props = wornProps.Distinct(StringComparer.Ordinal).ToArray();
        foreach (var race in kit.Races.Values.Where(r => r.InvalidReason is null && r.Id != KitCatalog.Planoman))
            foreach (var prop in props)
                if (!(race.Fit is { } fit && (fit.Replace.ContainsKey(prop) || fit.AsBuilt.Contains(prop))))
                    lines.Add($"races.{race.Id}.fit: worn prop '{prop}' is neither replaced nor asBuilt; decide it on this race before it ships (spec 3.1.12)");
        return lines;
    }

    /// <summary>The part ids of a race's body as the composer leaves them: G's (both sides of a mirrored row), less
    /// the race's removed parts, plus its added parts.</summary>
    private static IReadOnlySet<string> BodyParts(KitCatalog kit, KitRace race)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        void AddRows(JsonArray? rows)
        {
            foreach (var row in (rows ?? new JsonArray()).OfType<JsonObject>())
            {
                if (row["id"] is not JsonValue iv || iv.GetValueKind() != JsonValueKind.String) continue;
                var id = iv.GetValue<string>();
                ids.Add(id);
                if (row["mirror"] is JsonValue mv && mv.GetValueKind() == JsonValueKind.True && id.Contains(".R", StringComparison.Ordinal))
                    ids.Add(id.Replace(".R", ".L", StringComparison.Ordinal));
            }
        }
        AddRows(kit.Base["parts"] as JsonArray);
        foreach (var id in race.Remove)
        {
            ids.Remove(id);
            ids.Remove(id.Replace(".R", ".L", StringComparison.Ordinal));
        }
        AddRows(race.Add);
        return ids;
    }

    private static double Num(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.GetValue<double>()
        : n is JsonValue s && s.GetValueKind() == JsonValueKind.String && KitExpr.TryEvaluate(s.GetValue<string>(), null, out var d, out _) ? d : 0;

    private static double Sq(double v) => v * v;

    private static string Fmt(KitVec v) => string.Create(CultureInfo.InvariantCulture, $"{v.X:0.####}, {v.Y:0.####}, {v.Z:0.####}");
}
