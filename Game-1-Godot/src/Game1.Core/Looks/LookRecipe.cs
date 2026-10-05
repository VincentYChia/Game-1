using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

/// <summary>
/// One worn piece of a look (people spec 4.1).
/// <para><see cref="PieceId"/>: a humanoid-kit.json piece id after mirroring (".R"/".L" resolved), or a
/// "placeholder.&lt;slot&gt;" band (D21), which the piece builder makes and the kit does not hold.</para>
/// <para><see cref="Material"/>: a material-palette.json key for body, trim and hum surfaces (or the piece's fixed
/// material; "tabard.&lt;i&gt;" and "emblem.&lt;i&gt;" for the faction pieces); "" for hair, whose colour is the look's
/// hair tone, substituted at assembly (spec 5.5).</para>
/// <para><see cref="EquipSlot"/>: the equipment slot the piece came from ("" for hair, props and the tabard); it
/// selects the glint slot code baked into the piece's vertices.</para>
/// <para><see cref="Param"/>: "" or the placement parameters that change the piece's geometry (spec 5.4), each
/// "0.000" invariant, joined by ","; see <see cref="LookOutfit"/> for what each form contributes.</para>
/// </summary>
public sealed record LookPiece(string PieceId, string Material, int Layer, string Slot, string Surface,
                               string EquipSlot, string Param);

/// <summary>
/// One held item (people spec 4.1). Hand "main" | "off" | "holster". Family: a weapon class word, "buckler" |
/// "kite" | "tower", a tool family, a prop id ("prop.pitchfork") or "placeholder". Focus: the staff focus shape
/// word, "miss" (the marked focus) or "". Grip: "one" | "hilt:&lt;x&gt;" | "spaced:&lt;x&gt;" | "bow". AttachLeft:
/// true for the bow (D12), every off-hand item and a shield in the main hand (D50). PoseClass: the pose family
/// the viewmodel and the body use (the class word; "unarmed" for a main-hand shield and the placeholder;
/// "toolSwing" for a swung main-hand tool; "tool" for a gathering tool; "offhand" for an off-hand shield; "prop"
/// for a villager's held prop).
/// </summary>
public sealed record HeldLook(string Hand, string Family, int Step, int Variant, string Material,
                              string Focus, string Grip, bool AttachLeft, string PoseClass)
{
    /// <summary>The held item's own mesh key (spec 4.1): what is baked into its model, so two hands holding the
    /// same model share one cached mesh whatever hand, grip or pose they use.</summary>
    public ulong MeshKey(int kitVersion, bool muted)
        => LookHash.Fnv1a64($"held|kit={kitVersion}|{Family}|{Step}|{Variant}|{Material}|{Focus}|muted={(muted ? 1 : 0)}");
}

/// <summary>
/// One flair entry (D51; players only). Anchor "main" | "off" | "armor" | "accessory"; Kind "glyph" | "glint" |
/// "hum". Word: a DecorGlyphs.Glyph name (glyph), the rung as a digit (glint), a visual-rows key (hum). Level: the
/// notches (glyph); for a glint, the slot code of the equipment slot holding the rung (armor and accessory); 0
/// otherwise.
/// </summary>
public sealed record FlairItem(string Anchor, string Kind, string Word, int Level);

/// <summary>
/// A whole look: gear, role and seed in, this out (people spec 4.1), in engine-free Game1.Core with no clock, no
/// RNG and no frame index. Two hashes (D55): <see cref="MeshKey"/> over everything baked into the worn mesh, so
/// identical outfits share one mesh whatever their flair, and <see cref="Hash"/> over everything, flair and mark
/// included - what a network would one day send.
/// </summary>
public sealed class LookRecipe
{
    public required int KitVersion { get; init; }
    /// <summary>slim | standard | broad.</summary>
    public required string Build { get; init; }
    /// <summary>round | long | square.</summary>
    public required string Head { get; init; }
    /// <summary>An index into the kit's tones.skin.</summary>
    public required int SkinTone { get; init; }
    /// <summary>An index into the kit's tones.hair.</summary>
    public required int HairTone { get; init; }
    /// <summary>"#RRGGBB", already muted for villagers.</summary>
    public required string UnderlayerTint { get; init; }
    public required bool Muted { get; init; }
    public required float ArmSplayDeg { get; init; }
    /// <summary>Sorted: layer, then the visual-slot order, then PieceId ordinal.</summary>
    public required IReadOnlyList<LookPiece> Pieces { get; init; }
    /// <summary>Sorted: main, off, holster.</summary>
    public required IReadOnlyList<HeldLook> Held { get; init; }
    /// <summary>Empty when <see cref="Muted"/> (R6).</summary>
    public required IReadOnlyList<FlairItem> Flair { get; init; }
    public required bool Mark { get; init; }
    public required bool DevMarker { get; init; }
    public required IReadOnlyList<string> Notices { get; init; }

    private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>What is baked into the worn mesh (spec 4.1's canonical text).</summary>
    public string MeshText()
        => string.Create(CultureInfo.InvariantCulture,
               $"kit={KitVersion}|build={Build}|head={Head}|skin={SkinTone}|hair={HairTone}|under={UnderlayerTint}|muted={(Muted ? 1 : 0)}")
           + "|pieces=" + string.Join(",", Pieces.Select(p => $"{p.PieceId}@{p.Material}#{p.EquipSlot}#{p.Param}"));

    /// <summary><see cref="MeshText"/> plus the splay, the held items, the flair, the mark and the dev marker.</summary>
    public string FullText()
        => MeshText()
           + "|splay=" + F(ArmSplayDeg)
           + "|held=" + string.Join(",", Held.Select(h =>
               string.Create(CultureInfo.InvariantCulture,
                   $"{h.Hand}:{h.Family}:{h.Step}:{h.Variant}:{h.Material}:{h.Focus}:{h.Grip}:{(h.AttachLeft ? 1 : 0)}:{h.PoseClass}")))
           + "|flair=" + string.Join(",", Flair.Select(f => string.Create(CultureInfo.InvariantCulture,
               $"{f.Anchor}:{f.Kind}:{f.Word}:{f.Level}")))
           + $"|mark={(Mark ? 1 : 0)}|dev={(DevMarker ? 1 : 0)}";

    public ulong MeshKey => LookHash.Fnv1a64(MeshText());
    public ulong Hash => LookHash.Fnv1a64(FullText());
}

/// <summary>
/// The steps PlayerLook and NpcLook share once each has listed its pieces (spec 4.4 steps 4, 5 and 8; 4.5 step 8):
/// the hide rules, the placement parameters and the sort. One implementation, so a player and a villager wearing
/// the same pieces get byte-identical piece entries and therefore share cached piece meshes.
///
/// THE PLACEMENT PARAMETERS (spec 5.4, D72). A piece whose geometry depends on what is worn under it carries,
/// in <see cref="LookPiece.Param"/>, the numbers the piece builder (W1c) needs to place it, one value per
/// dependent form IN THE PIECE'S FORM ORDER, each rounded to 0.001 plan units:
/// <list type="bullet">
/// <item>a shell of layer 2 or above: t_under, the largest t of any present shell of a lower layer on its base part
///   over its span (its effective t is max(t, t_under + tMin), spec 3.1.3);</item>
/// <item>a band: t_out at its s (its uniform t is t_out + d);</item>
/// <item>a part, pad or membrane on a seat: t_out at the seat's s, or the largest over its span;</item>
/// <item>seated studs: one t_out per stud, at s0 + k ds (each stud seats on its own spot);</item>
/// <item>a tube: t_outMax over its span on the bone's part;</item>
/// <item>a panel: t_out at its top, then the hinge offset that keeps its inner face standoff outside every present
///   leg shell at every height it spans (spec 3.1.5 PN, D89, O10C-3);</item>
/// <item>a part on a panel's edge (a hem): its host panel's two values, so the hem follows the panel.</item>
/// </list>
/// Forms placed by an anchor, a joint or an absolute centre, cuts, and layer-0/1 shells add nothing; a piece with
/// no dependent form has Param "". t_out at s on a base part is the largest effective t of any present, unhidden
/// shell or band of a lower layer than the piece covering s (a band counts with its own t), 0 when there is none.
/// </summary>
internal static class LookOutfit
{
    /// <summary>Hide rules to a fixed point (KitCatalog.HiddenAmong, the one implementation), then each kept piece's
    /// placement parameters, then the sort. Pieces not in the kit (placeholders) are never hidden and have no
    /// parameters. A piece listed twice keeps its first entry.</summary>
    public static IReadOnlyList<LookPiece> Finish(IEnumerable<LookPiece> candidates, string build, LookContext ctx)
    {
        var kit = ctx.Kit;
        var unique = new List<LookPiece>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in candidates)
            if (seen.Add(p.PieceId)) unique.Add(p);

        var hidden = kit.HiddenAmong(unique.Select(p => p.PieceId));
        var kept = unique.Where(p => !hidden.Contains(p.PieceId)).ToList();

        var present = kept.Where(p => kit.Pieces.ContainsKey(p.PieceId)).Select(p => kit.Pieces[p.PieceId]).ToArray();
        var placer = new Placer(present, build, ctx);
        var withParams = kept.Select(p => kit.Pieces.TryGetValue(p.PieceId, out var kp) ? p with { Param = placer.ParamOf(kp) } : p);

        return Sort(withParams, kit.VisualSlots);
    }

    /// <summary>Spec 4.1's piece order: layer, then the visual-slot order (an unknown slot after every known one),
    /// then PieceId ordinal. A total order on distinct ids, so the result never depends on the input order.</summary>
    public static IReadOnlyList<LookPiece> Sort(IEnumerable<LookPiece> pieces, IReadOnlyList<string> slotOrder)
    {
        int SlotIndex(string slot)
        {
            for (var i = 0; i < slotOrder.Count; i++)
                if (slotOrder[i] == slot) return i;
            return slotOrder.Count;
        }
        return pieces.OrderBy(p => p.Layer).ThenBy(p => SlotIndex(p.Slot)).ThenBy(p => p.PieceId, StringComparer.Ordinal).ToArray();
    }

    /// <summary>"main", "off", "holster" - the held order of spec 4.1.</summary>
    public static IReadOnlyList<HeldLook> SortHeld(IEnumerable<HeldLook> held)
    {
        static int Rank(string hand) => hand switch { "main" => 0, "off" => 1, "holster" => 2, _ => 3 };
        return held.OrderBy(h => Rank(h.Hand)).ThenBy(h => h.Family, StringComparer.Ordinal).ToArray();
    }

    /// <summary>A placement value as it goes into a key: rounded to 0.001 and never "-0.000".</summary>
    public static string P(double v) => (Math.Round(v, 3, MidpointRounding.AwayFromZero) + 0.0).ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>The t_out arithmetic of spec 5.4 over one outfit's present (unhidden) pieces.</summary>
    internal sealed class Placer
    {
        private readonly KitPiece[] _present;
        private readonly LookContext _ctx;
        private readonly double _limb;
        private readonly LegGeometry _leg;

        public Placer(KitPiece[] present, string build, LookContext ctx)
        {
            _present = present;
            _ctx = ctx;
            _limb = ctx.Kit.Builds.TryGetValue(build, out var b) ? b.Limb : 1.0;
            _leg = LegGeometry.For(ctx.Kit);
        }

        /// <summary>A form's base part with the piece's side resolved: "arm.X" on an L piece is "arm.L".</summary>
        private static string Resolve(string part, KitPiece p)
            => part.EndsWith(".X", StringComparison.Ordinal) ? part[..^1] + (p.Side.Length > 0 ? p.Side : "R") : part;

        /// <summary>The base part a tube's bone drives: the spine bone carries the torso loft; every other bone's
        /// loft has the bone's own id (spec 3.1.1).</summary>
        private static string PartOfBone(string bone) => bone == "spine" ? "torso" : bone;

        public string ParamOf(KitPiece p)
        {
            var values = new List<double>();
            foreach (var f in p.Forms)
            {
                switch (f.Kind)
                {
                    case KitFormKind.Shell when p.Layer >= 2:
                        values.Add(TOut(Resolve(f.Base, p), f.S0, f.S1, p.Layer));
                        break;
                    case KitFormKind.Band:
                        values.Add(TOutAt(Resolve(f.Base, p), f.BandS, p.Layer));
                        break;
                    case KitFormKind.Tube:
                        values.Add(TOut(PartOfBone(Resolve(f.Bone, p)), f.S0, f.S1, p.Layer));
                        break;
                    case KitFormKind.Panel:
                    {
                        var (tTop, hinge) = Panel(f, p);
                        values.Add(tTop);
                        values.Add(hinge);
                        break;
                    }
                    case KitFormKind.Studs when f.Place is { Mode: "seat" } seat:
                    {
                        var ds = f.Json.TryGetPropertyValue("ds", out var dn) && dn is JsonValue dv && GradeRung.TryNumber(dv, out var dsv) ? dsv : 0;
                        for (var k = 0; k < f.StudCount; k++)
                            values.Add(TOutAt(Resolve(seat.Target, p), seat.S0 + k * ds, p.Layer));
                        break;
                    }
                    case KitFormKind.Pad or KitFormKind.Part when f.Place is { Mode: "seat" } seat:
                        values.Add(TOut(Resolve(seat.Target, p), seat.S0, seat.S1, p.Layer));
                        break;
                    case KitFormKind.Part when f.Place is { Mode: "panelEdge" } edge:
                    {
                        var hostId = Resolve(edge.Target, p);
                        if (_ctx.Kit.Pieces.TryGetValue(hostId, out var host)
                            && host.Forms.FirstOrDefault(h => h.Kind == KitFormKind.Panel) is { } hostPanel)
                        {
                            var (tTop, hinge) = Panel(hostPanel, host);
                            values.Add(tTop);
                            values.Add(hinge);
                        }
                        break;
                    }
                }
            }
            return values.Count == 0 ? "" : string.Join(",", values.Select(P));
        }

        /// <summary>The shells and bands of a lower layer than <paramref name="belowLayer"/> on <paramref name="part"/>.</summary>
        private IEnumerable<(KitPiece Piece, KitForm Form)> Under(string part, int belowLayer)
        {
            foreach (var q in _present)
            {
                if (q.Layer >= belowLayer) continue;
                foreach (var f in q.Forms)
                    if (f.Kind is KitFormKind.Shell or KitFormKind.Band && Resolve(f.Base, q) == part)
                        yield return (q, f);
            }
        }

        private static (double S0, double S1) SpanOf(KitForm f)
            => f.Kind == KitFormKind.Band ? (f.BandS - f.BandW / 2, f.BandS + f.BandW / 2) : (f.S0, f.S1);

        /// <summary>t_out at one s: the largest effective t of a lower-layer shell or band covering s; 0 for none.</summary>
        public double TOutAt(string part, double s, int belowLayer)
        {
            var best = 0.0;
            foreach (var (q, f) in Under(part, belowLayer))
            {
                var (s0, s1) = SpanOf(f);
                if (s < s0 - 1e-9 || s > s1 + 1e-9) continue;
                best = Math.Max(best, EffectiveT(q, f, s, part));
            }
            return best;
        }

        /// <summary>The largest t_out over [s0, s1]. Every t is piecewise linear in s (linear between a shell's keys,
        /// constant on a band), so its maximum over an interval sits at an interval end, a key or a span end:
        /// evaluating exactly those points is the exact maximum, with no sampling step to tune.</summary>
        public double TOut(string part, double s0, double s1, int belowLayer)
        {
            var points = new List<double> { s0, s1 };
            foreach (var (_, f) in Under(part, belowLayer))
            {
                var (a, b) = SpanOf(f);
                points.Add(a);
                points.Add(b);
                foreach (var (ks, _) in f.Keys) points.Add(ks);
            }
            return points.Where(s => s >= s0 - 1e-9 && s <= s1 + 1e-9).Select(s => TOutAt(part, Math.Clamp(s, s0, s1), belowLayer))
                         .DefaultIfEmpty(0).Max();
        }

        /// <summary>A shell's or band's t as the outfit makes it: a layer-2+ shell is raised to t_under + tMin
        /// (spec 3.1.3), a band stands d proud of what is under its s. Layers strictly decrease down the recursion,
        /// so it ends.</summary>
        private double EffectiveT(KitPiece q, KitForm f, double s, string part)
        {
            if (f.Kind == KitFormKind.Band) return TOutAt(part, f.BandS, q.Layer) + f.BandD;
            var t = f.ValueAt(s);
            if (q.Layer >= 2) t = Math.Max(t, TOut(part, f.S0, f.S1, q.Layer) + _ctx.Kit.Layering.TMin);
            return t;
        }

        /// <summary>
        /// A panel's two values (spec 3.1.5 PN, D72, D89): t_out of the leg at the panel's top, and the hinge
        /// offset. The panel hangs from body-space y = top, its inner face standoff outside the leg's outermost
        /// present shell at the top, flared outward by flare degrees about its top edge, so at a height drop below
        /// the top the face is drop x tan(flare) farther out. Where a leg shell bulges out under the panel (the
        /// robe trousers' billow, the padded knee roll) the hinge moves out along the panel's side until the face
        /// clears every present leg shell by standoff at every height it spans: the offset is the largest
        /// e(s) - e(top) - drop(s) tan(flare) over the span, sampled at every 0.02 of the leg's s and at every
        /// present shell's keys and span ends, never below 0. e(s) is the leg's outermost surface in the side's
        /// direction: the bone point plus the ellipse of (a x limb + t_out, b x limb + t_out). Shells are added to
        /// the base profile at their authored (linear) t, which is never thinner than the builder's resampled shell,
        /// so the offset errs outward (clear), never inward.
        /// </summary>
        public (double TTop, double Hinge) Panel(KitForm f, KitPiece p)
        {
            double Num(string k) => f.Json.TryGetPropertyValue(k, out var n) && n is JsonValue v && GradeRung.TryNumber(v, out var d) ? d : 0;
            var top = Num("top");
            var length = Num("length");
            var flare = Num("flare") * Math.PI / 180;
            var dir = SideDirection(f.Json["side"]);
            var joint = f.Joint;                                    // leg.X.0 or leg.X.1
            var leg = Resolve(joint[..joint.LastIndexOf('.')], p);  // leg.R or leg.L

            var sTop = _leg.SAtHeight(top);
            var sBottom = _leg.SAtHeight(top - length * Math.Cos(flare));
            var tTop = TOutAt(leg, sTop, p.Layer);

            // The leg's extent in the side's direction. Both legs are mirror images and so is every side word, so
            // the right leg's geometry answers for the left one too.
            double Extent(double s, double tOut)
            {
                var c = _leg.PointAt(s);
                var a = _leg.A(s) * _limb + tOut;
                var b = _leg.B(s) * _limb + tOut;
                var r = 1.0 / Math.Sqrt(dir.X * dir.X / (a * a) + dir.Z * dir.Z / (b * b));
                return c.X * dir.X + c.Z * dir.Z + r;
            }

            var eTop = Extent(sTop, tTop);
            var samples = new SortedSet<double> { sTop, sBottom };
            for (var s = sTop; s < sBottom; s += 0.02) samples.Add(s);
            foreach (var (_, g) in Under(leg, p.Layer))
            {
                var (a, b) = SpanOf(g);
                samples.Add(a);
                samples.Add(b);
                foreach (var (ks, _) in g.Keys) samples.Add(ks);
            }
            var hinge = 0.0;
            foreach (var s in samples)
            {
                if (s < sTop - 1e-9 || s > sBottom + 1e-9) continue;
                var drop = top - _leg.PointAt(s).Y;
                var need = Extent(s, TOutAt(leg, s, p.Layer)) - eTop - Math.Max(0, drop) * Math.Tan(flare);
                hinge = Math.Max(hinge, need);
            }
            return (tTop, hinge);
        }

        /// <summary>A panel's side as a unit direction in the horizontal plane (right-side frame): front +x, back -x,
        /// outer +z, or the front turned that many degrees toward outer (spec 3.1.5, D89).</summary>
        private static KitVec SideDirection(JsonNode? side)
        {
            if (side is JsonValue v && v.GetValueKind() == JsonValueKind.String)
                return v.GetValue<string>() switch
                {
                    "back" => new KitVec(-1, 0, 0),
                    "outer" => new KitVec(0, 0, 1),
                    _ => new KitVec(1, 0, 0),
                };
            var deg = side is JsonValue n && GradeRung.TryNumber(n, out var d) ? d : 0;
            var rad = deg * Math.PI / 180;
            return new KitVec(Math.Cos(rad), 0, Math.Sin(rad));
        }
    }
}

/// <summary>
/// The right leg of the people base row as the body system draws it, in plan units, for the panel's hinge
/// offset (spec 3.1.5 PN): the leg bone's centripetal Catmull-Rom spline (alpha 0.5, 32 samples per span,
/// mirrored phantom end points, arc-length parameterised) and the leg loft's monotone cubic (Fritsch-Carlson)
/// profile. These are the body system's own rules (BodyGeometry.BoneSpline and Profile.Monotone,
/// scripts/body/BodyGeometry.cs), written again because Game1.Core cannot reference the engine-side scripts; the
/// offset they feed is rounded to 0.001, far coarser than any difference between the two copies.
/// </summary>
internal sealed class LegGeometry
{
    private const int SamplesPerSpan = 32;
    private readonly KitVec[] _pts;
    private readonly double[] _cum;
    private readonly double _len;
    private readonly double[] _ks, _ka, _kb;

    private LegGeometry(KitVec[] ctrl, double[] ks, double[] ka, double[] kb)
    {
        _pts = Dense(ctrl);
        _cum = new double[_pts.Length];
        for (var i = 1; i < _pts.Length; i++) _cum[i] = _cum[i - 1] + (_pts[i] - _pts[i - 1]).Length;
        _len = _cum[^1];
        (_ks, _ka, _kb) = (ks, ka, kb);
    }

    /// <summary>The leg of <paramref name="kit"/>'s base row. Built per outfit rather than cached in a static:
    /// the look functions keep no static mutable state (spec 4), and 97 spline samples cost nothing beside a
    /// look's other work.</summary>
    public static LegGeometry For(KitCatalog kit)
    {
        var bone = kit.Base["bones"]!.AsArray().OfType<JsonObject>().First(b => (string?)b["id"] == "leg.R");
        var ctrl = bone["ctrl"]!.AsArray().Select(c => c!.AsArray()).Select(c =>
            new KitVec(c[0]!.GetValue<double>(), c[1]!.GetValue<double>(), c[2]!.GetValue<double>())).ToArray();
        var part = kit.Base["parts"]!.AsArray().OfType<JsonObject>().First(p => (string?)p["id"] == "leg.R");
        var prof = part["prof"]!.AsArray().Select(k => k!.AsArray()).OrderBy(k => k[0]!.GetValue<double>()).ToArray();
        return new LegGeometry(ctrl,
            prof.Select(k => k[0]!.GetValue<double>()).ToArray(),
            prof.Select(k => k[1]!.GetValue<double>()).ToArray(),
            prof.Select(k => k[2]!.GetValue<double>()).ToArray());
    }

    /// <summary>The half-depth (x) of the bare leg at s; the half-width (z) is <see cref="B"/> (spec 3.1.1's axes).</summary>
    public double A(double s) => Monotone(_ks, _ka, s);
    public double B(double s) => Monotone(_ks, _kb, s);

    public KitVec PointAt(double s)
    {
        var (k, f) = Locate(s);
        return _pts[k] + (_pts[k + 1] - _pts[k]) * f;
    }

    /// <summary>The first s (from the hip) at which the bone has come down to body-space height
    /// <paramref name="y"/>; 0 for a height at or above the hip, 1 for one below the foot.</summary>
    public double SAtHeight(double y)
    {
        if (y >= _pts[0].Y) return 0;
        for (var i = 1; i < _pts.Length; i++)
        {
            if (_pts[i].Y > y) continue;
            var y0 = _pts[i - 1].Y;
            var y1 = _pts[i].Y;
            var f = y0 - y1 > 1e-12 ? (y0 - y) / (y0 - y1) : 0;
            return _len > 0 ? (_cum[i - 1] + (_cum[i] - _cum[i - 1]) * f) / _len : 0;
        }
        return 1;
    }

    private (int K, double F) Locate(double s)
    {
        var target = Math.Clamp(s, 0, 1) * _len;
        int lo = 0, hi = _pts.Length - 2;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) >> 1;
            if (_cum[mid] <= target) lo = mid; else hi = mid - 1;
        }
        var seg = _cum[lo + 1] - _cum[lo];
        return (lo, seg > 1e-12 ? Math.Clamp((target - _cum[lo]) / seg, 0, 1) : 0);
    }

    private static KitVec[] Dense(KitVec[] c)
    {
        var dense = new List<KitVec>();
        if (c.Length == 2)
        {
            for (var j = 0; j <= SamplesPerSpan; j++) dense.Add(c[0] + (c[1] - c[0]) * (j / (double)SamplesPerSpan));
            return dense.ToArray();
        }
        var n = c.Length;
        for (var i = 0; i < n - 1; i++)
        {
            var p0 = i == 0 ? c[0] * 2 - c[1] : c[i - 1];
            var p3 = i == n - 2 ? c[n - 1] * 2 - c[n - 2] : c[i + 2];
            for (var j = 0; j < SamplesPerSpan; j++) dense.Add(CatmullRom(p0, c[i], c[i + 1], p3, j / (double)SamplesPerSpan));
        }
        dense.Add(c[^1]);
        return dense.ToArray();
    }

    private static KitVec CatmullRom(KitVec p0, KitVec p1, KitVec p2, KitVec p3, double t)
    {
        const double t0 = 0;
        var t1 = t0 + Math.Sqrt((p1 - p0).Length) + 1e-5;
        var t2 = t1 + Math.Sqrt((p2 - p1).Length) + 1e-5;
        var t3 = t2 + Math.Sqrt((p3 - p2).Length) + 1e-5;
        var u = t1 + (t2 - t1) * t;
        var a1 = p0 * ((t1 - u) / (t1 - t0)) + p1 * ((u - t0) / (t1 - t0));
        var a2 = p1 * ((t2 - u) / (t2 - t1)) + p2 * ((u - t1) / (t2 - t1));
        var a3 = p2 * ((t3 - u) / (t3 - t2)) + p3 * ((u - t2) / (t3 - t2));
        var b1 = a1 * ((t2 - u) / (t2 - t0)) + a2 * ((u - t0) / (t2 - t0));
        var b2 = a2 * ((t3 - u) / (t3 - t1)) + a3 * ((u - t1) / (t3 - t1));
        return b1 * ((t2 - u) / (t2 - t1)) + b2 * ((u - t1) / (t2 - t1));
    }

    private static double Monotone(double[] xs, double[] ys, double x)
    {
        var n = xs.Length;
        if (n == 0) return 0;
        if (n == 1 || x <= xs[0]) return ys[0];
        if (x >= xs[n - 1]) return ys[n - 1];
        var d = new double[n - 1];
        var m = new double[n];
        for (var i = 0; i < n - 1; i++)
        {
            var h = xs[i + 1] - xs[i];
            d[i] = h > 1e-12 ? (ys[i + 1] - ys[i]) / h : 0;
        }
        m[0] = d[0];
        m[n - 1] = d[n - 2];
        for (var i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) * 0.5;
        for (var i = 0; i < n - 1; i++)
        {
            if (Math.Abs(d[i]) < 1e-9) { m[i] = 0; m[i + 1] = 0; continue; }
            var a = m[i] / d[i];
            var b = m[i + 1] / d[i];
            var s = a * a + b * b;
            if (s > 9)
            {
                var t = 3 / Math.Sqrt(s);
                m[i] = t * a * d[i];
                m[i + 1] = t * b * d[i];
            }
        }
        var k = 0;
        while (k < n - 2 && x > xs[k + 1]) k++;
        var hk = xs[k + 1] - xs[k];
        if (hk <= 1e-12) return ys[k + 1];
        var u = (x - xs[k]) / hk;
        var h00 = 2 * u * u * u - 3 * u * u + 1;
        var h10 = u * u * u - 2 * u * u + u;
        var h01 = -2 * u * u * u + 3 * u * u;
        var h11 = u * u * u - u * u;
        return h00 * ys[k] + h10 * hk * m[k] + h01 * ys[k + 1] + h11 * hk * m[k + 1];
    }
}
