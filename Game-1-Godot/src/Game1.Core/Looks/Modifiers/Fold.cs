using System.Globalization;

namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// One effect's contribution to one value of one component, ready to fold: the row and effect it came from, its
/// strength, and its operation with the operand already resolved (a seeded add's drawn amount; a toward's or a
/// bound's reference value; a multiplier through an inverted interface mapping already reciprocated).
/// </summary>
public sealed record Contribution(ModifierRow Row, Effect Effect, double Strength, OpKind Op, double Operand, string Note)
{
    /// <summary>The canonical order (VAS 4.3 item 2): scope order, then row ID (ordinal), then effect index.</summary>
    public static int Compare(Contribution a, Contribution b)
    {
        var c = ((int)a.Row.SortScope).CompareTo((int)b.Row.SortScope);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Row.Id, b.Row.Id);
        return c != 0 ? c : a.Effect.Index.CompareTo(b.Effect.Index);
    }
}

/// <summary>What one stage did: its output, and the trace entries and notices provenance prints.</summary>
public sealed record StageResult(double Output, IReadOnlyList<string> Trace, IReadOnlyList<string> Notices, double? Cap);

/// <summary>
/// THE FORMULA (VISUAL_ASSET_SYSTEM.md 4.3, normative), for one numeric parameter of one component in one stage:
///
///   pre = b_s + sum(a_i s_i) + T sum(f_i s_i (t_i - b_s))     T = 1, or towardMax / sum(f_i s_i) above towardMax
///   raw = pre x prod(k_i ^ s_i)
///   out = min(min C_j, max(max F_j, raw))                       a cap wins over a floor it crosses (a notice)
///
/// Everything is computed against the stage INPUT b_s, never a running value, so inside a stage the result does not
/// depend on the order rows are written or found; the terms are still summed in the canonical order (scope, row ID,
/// effect index) in double precision, because floating-point addition is not associative and the bits must be
/// stable. A toward on hue uses the shortest signed arc, with exactly 180 degrees resolving to +180. The ONE clamp is
/// not here: it runs once after the last stage (<see cref="Finish"/>), and hue wraps instead of clamping.
/// </summary>
public static class Fold
{
    public static StageResult Stage(double input, IEnumerable<Contribution> contributions, bool circular, double towardMax)
    {
        var list = contributions.ToList();
        list.Sort(Contribution.Compare);
        var trace = new List<string>();
        var notices = new List<string>();

        double adds = 0, towardSum = 0, towardWeight = 0, mul = 1;
        double? floor = null, cap = null;
        foreach (var c in list)
        {
            var s = c.Strength;
            var tag = $"{c.Row.ScopeText} {c.Row.Id}#{c.Effect.Index} ({c.Row.LawText} {N(s)})";
            switch (c.Op)
            {
                case OpKind.Add:
                    adds += c.Operand * s;
                    trace.Add($"{(c.Operand * s < 0 ? "" : "+")}{N(c.Operand * s)} {tag}{c.Note}");
                    break;
                case OpKind.Toward:
                {
                    var d = circular ? Arc(input, c.Operand) : c.Operand - input;
                    towardSum += c.Effect.Factor * s * d;
                    towardWeight += c.Effect.Factor * s;
                    trace.Add($"toward {N(c.Operand)} f{N(c.Effect.Factor)} {tag}{c.Note}");
                    break;
                }
                case OpKind.Mul:
                {
                    // k^s with s in [0, 1]: s = 0 leaves the factor out entirely, so a zero-strength veto vetoes nothing.
                    var k = s == 1 ? c.Operand : s == 0 ? 1 : Math.Pow(c.Operand, s);
                    mul *= k;
                    trace.Add($"x{N(k)} {tag}{c.Note}");
                    break;
                }
                case OpKind.Floor:
                    if (s <= 0) break;
                    floor = floor is null ? c.Operand : Math.Max(floor.Value, c.Operand);
                    trace.Add($"floor {N(c.Operand)} {tag}{c.Note}");
                    break;
                case OpKind.Cap:
                    if (s <= 0) break;
                    cap = cap is null ? c.Operand : Math.Min(cap.Value, c.Operand);
                    trace.Add($"cap {N(c.Operand)} {tag}{c.Note}");
                    break;
            }
        }

        var t = 1.0;
        if (towardWeight > towardMax)
        {
            t = towardMax / towardWeight;
            notices.Add($"toward weights summed to {N(towardWeight)} and were scaled to towardMax {N(towardMax)}");
        }
        var pre = input + adds + t * towardSum;
        var raw = pre * mul;
        var output = raw;
        if (floor is { } f && output < f) output = f;
        if (cap is { } cp && output > cp)
        {
            if (floor is { } f2 && cp < f2) notices.Add($"cap {N(cp)} crossed floor {N(f2)}; the cap wins");
            output = cp;
        }
        if (circular) output = Wrap(output);
        return new StageResult(output, trace, notices, cap);
    }

    /// <summary>
    /// The end of a value (VAS 4.3 items 6-8): the one clamp to the parameter's own range (hue wraps instead), then
    /// counts rounded as floor(v + 0.5). <paramref name="notice"/> is "clamped from x" when the clamp engaged.
    /// </summary>
    public static double Finish(double v, ParamDecl p, out string? notice)
    {
        notice = null;
        if (p.Circular) v = Wrap(v, p.Lo, p.Hi);
        else if (v < p.Lo || v > p.Hi)
        {
            notice = "clamped from " + N(v);
            v = Math.Clamp(v, p.Lo, p.Hi);
        }
        if (p.Integer) v = Math.Floor(v + 0.5);
        return v;
    }

    /// <summary>The shortest signed arc from <paramref name="from"/> to <paramref name="to"/> in degrees, in
    /// (-180, 180]: exactly 180 resolves to +180 (VAS 4.3 item 3), so two opposite targets never pick a side by
    /// rounding mode.</summary>
    public static double Arc(double from, double to)
    {
        var d = ((to - from) % 360 + 360) % 360;
        return d > 180 ? d - 360 : d;
    }

    public static double Wrap(double v, double lo = 0, double hi = 360)
    {
        // A value already inside is returned as it is: (v + span) % span is not exact in floating point, and an
        // unmoved hue must keep its bits (identity is a byte-equality promise).
        if (v >= lo && v < hi) return v;
        var span = hi - lo;
        var w = ((v - lo) % span + span) % span + lo;
        return w;
    }

    /// <summary>A number as provenance and the canonical text print it: rounded to 1e-5, half to even, written
    /// round-trip in the invariant culture, negative zero folded (the precision of BodyRecipe's Canon.Num, so a
    /// value equal in the recipe is equal here).</summary>
    public static string N(double v)
    {
        var r = Math.Round(v * 1e5, MidpointRounding.ToEven) / 1e5;
        if (r == 0) r = 0;
        return r.ToString("R", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// The colour channels' staged fold (VAS 4.3 "Fold stages"): material (the base swatch), element in HSV, word as an
/// sRGB blend, role in HSV, the seed's jitter in HSV, and encode, the 8-bit print with RoleTints' step-down. Each
/// stage folds against the previous stage's output in its own space; hue, saturation and value fold in the HSV
/// stages and `rgb` (the three sRGB channels at once) in the sRGB stage. The HSV arithmetic is LookColor's (one HSV
/// in Core), hue in degrees.
/// </summary>
public static class ColourFold
{
    /// <summary>
    /// The 8-bit print (VAS 4.3, stage 6): "#RRGGBB" of the colour, and, when a cap bounded saturation in an earlier
    /// stage, RoleTints.Mute's rule that steps saturation down one 8-bit level (at most four times, never below 0)
    /// until the PRINTED colour keeps the cap, because rounding each channel can put a colour muted to exactly the
    /// cap a hair above it, and the cap is a promise checked on the baked colour (T9).
    /// </summary>
    public static string Encode(double h, double s, double v, double? saturationCap, out double printedS)
    {
        var target = s;
        var hex = LookColor.FromHsv(h, target, v).ToHex();
        if (saturationCap is { } cap)
            for (var i = 0; i < 4 && LookColor.FromHex(hex).ToHsv().S > cap && target > 0; i++)
            {
                target = Math.Max(0, target - 1.0 / 255.0);
                hex = LookColor.FromHsv(h, target, v).ToHex();
            }
        printedS = target;
        return hex;
    }

    /// <summary>HSV to sRGB for a stage boundary. The conversion's own domain is s and v in [0, 1]; a stage output
    /// outside it is held to it here (and the final clamp reports it), because the hexcone has no colour there.</summary>
    public static (double R, double G, double B) ToRgb(double h, double s, double v)
    {
        var c = LookColor.FromHsv(h, Math.Clamp(s, 0, 1), Math.Clamp(v, 0, 1));
        return (c.R, c.G, c.B);
    }

    public static (double H, double S, double V) ToHsv(double r, double g, double b) =>
        new LookColor(Math.Clamp(r, 0, 1), Math.Clamp(g, 0, 1), Math.Clamp(b, 0, 1)).ToHsv();
}
