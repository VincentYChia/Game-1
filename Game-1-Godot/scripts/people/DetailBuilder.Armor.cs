using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.13.1): the armor track's half of the detail builder. Created EMPTY by F1c
// (spec 14.1.2.4: "F1c the empty DetailBuilder.Armor.cs") so the armor track owns a file of its own from the first day
// and never edits the Foundation's DetailBuilder.cs (D154, D156). AR2a fills it with the generic emitters of the five
// armor kinds - a.lace, a.quilt, a.mail, a.fringe, a.segment, whose variants are rows of gear-details.armor.json (D172)
// - and the lames' children; a defect found later is fixed by a track fix slot ARfix<n> (spec 14.1.2.8).
//
// ONE EMITTER PER KIND, ITS VARIANTS ROWS (D172, T92). Each emitter below reads the BEHAVIOUR words of its variant's row
// (a quilt's rib layout, a lace's cord, a segment's division, a fringe's strand template) and never a variant's name: a
// new rib layout, cord or strand is a row of gear-details.armor.json. The words a row's behaviour key takes are this
// file's closed vocabularies (QuiltRibs, LaceCords, SegmentDivides), each said once, each refused loudly when a row names
// another (the marked module and one notice, D21). Where a behaviour word is also another module's variant word (a
// segment's division into bands shares its word with the strap's band variant and the INK region kind; its division into
// meridians shares its word with the ridge's meridian variant and the anchors spec 3.8.4 names seam.meridian.<k>), it is
// spelled through the vocabulary that owns the word (GearGrammar.InkRegionKinds; AssetField.MeridianWord, the anchor
// vocabulary's), so T92's lint never reads a variant word typed here.
//
// THE LAMES' CHILDREN (spec 3.8.3, row AR2a). A lame stack's own anchors are what its children bind to: each lame's
// lower edge (edge.lower.<k>, edge.lower.last), its ends (point.end.<k>.L/R) and the stack's face, all published by
// AssetField from the built lames. A module the idioms hang on a lame (the edge kit's roll and rivet row, a tasset's
// hanger, the plate idiom's step-4 haute rooted in a cop) is therefore placed by the shared grammar like any other call;
// no emitter of this file places another module's instances (spec 3.7.5: placement is the grammar's).

public static partial class DetailBuilder
{
    /// <summary>Registers the armor kinds' emitters (AR2a): the five <c>a.</c> kinds of GearGrammar.ModuleKinds, each with
    /// its placement traits (spec 3.7.5's bind column: a lace runs ALONG a seam, a quilt and a segment cover a face or a
    /// ring, a mail row edge borders an edge, a fringe's tufts are points spaced organically along an edge).</summary>
    static partial void RegisterArmorEmitters(EmitterTable table)
    {
        var k = GearGrammar.ModuleKinds;
        var at = GearGrammar.IndexOf(k, GearGrammar.ArmorPrefix + "lace");
        table.Add(k[at], EmitLace, new KindTraits(InstanceForm.Line, ["opening", "size"]));
        table.Add(k[at + 1], EmitQuilt, new KindTraits(InstanceForm.Region, ["ribHeight", "size"]));
        table.Add(k[at + 2], EmitMail, new KindTraits(InstanceForm.Region, ["rows", "size"]));
        table.Add(k[at + 3], EmitFringe, new KindTraits(InstanceForm.Point, ["length", "size"], Organic: true));
        table.Add(k[at + 4], EmitSegment, new KindTraits(InstanceForm.Region, ["ridgeHeight", "size"]));
    }

    // ---- the closed behaviour vocabularies of the armor rows ---------------------------------------------------------

    /// <summary>A quilt's rib layouts (its variant row's <c>ribs</c>): ribs running one way, or crossed at the row's
    /// <c>angleDeg</c> (the lozenge).</summary>
    private static readonly string[] QuiltRibs = ["parallel", "crossed"];

    /// <summary>A lace's cord (its row's <c>cord</c>): crossed between the eyelets, or straight rungs.</summary>
    private static readonly string[] LaceCords = ["x", "rungs"];

    /// <summary>A segment's division (its row's <c>divide</c>): meridians over the face's height (gores), bands round it
    /// (the INK region kind's own word), a grid of both (brigandine plates), parallel strips along it (splints).</summary>
    private static readonly string[] SegmentDivides = [AssetField.MeridianWord, GearGrammar.InkRegionKinds[1], "grid", "parallel"];

    /// <summary>A behaviour word of a variant row, or null when the row names none of the vocabulary's words: the emitter
    /// then draws nothing for the instance, and the builder's miss rule (an instance with a level mask and no parts after
    /// its emitter returns) says it in one notice per run (D21) - never a plausible default layout.</summary>
    private static string? Behaviour(EmitInput input, string key, string[] vocabulary)
    {
        var w = WordOf(input.VariantRow[key], input.Host.Tier);
        return w is not null && Array.IndexOf(vocabulary, w) >= 0 ? w : null;
    }

    // ---- a.lace: eyelets and a cord ALONG a seam -----------------------------------------------------------------------

    /// <summary>
    /// Lacing (spec 3.7.5): a real opening of <c>opening</c> (0.010-0.020, the gap of spec 3.8.6, a keep-out the lace leaves
    /// open, never a surface mark) along the seam, with an eyelet on each side every pitch (pitch1 0.030 by the density law:
    /// 0.012 at T4) - RELIEF rings where the ladder makes them geometry (LOD-H; spec 3.7.5: eyelets from T4's rung) - and the
    /// cord between them as INK (from T3), crossed or straight by the row's <c>cord</c>.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitLace(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var line = input.Anchor;
        var opening = Math.Max(i.Size, 1e-4f);
        var pitch1 = (c.P.Num("pitch1") ?? 0.03) * c.Scale;
        var pitch = TierQuality.Pitch(pitch1, c.Tier, input.Cfg);
        var cord = Behaviour(input, "cord", LaceCords);
        if (cord is null) return ([], [], []);
        var total = TotalArc(line);
        var n = pitch > 0 ? Math.Max(1, (int)Math.Floor(total / pitch + 1e-6)) : 1;
        if (i.Lods.Length > 0 && line.Samples.Count > 1)
        {
            // The eyelets: a ring on each side of the opening at every station, seated, rooted half its wire.
            var r = opening * 0.35;
            var wire = Math.Max(r * 0.35, 0.0015);
            for (var q = 0; q < n; q++)
            {
                var at = SampleAtArc(line, (float)(total * (q + 0.5) / n));
                foreach (var side in new[] { -1f, 1f })
                {
                    var centre = SeatSample(input.Host.Seat, at with { P = at.P + Outward(at) * side * (float)(opening / 2 + r) });
                    var ring = new List<Vector3>();
                    var x = centre.T;
                    var y = Outward(centre);
                    for (var s = 0; s <= 12; s++)
                    {
                        var a = Math.Tau * s / 12;
                        ring.Add(centre.P + (x * (float)Math.Cos(a) + y * (float)Math.Sin(a)) * (float)r);
                    }
                    AddPart(parts, c, i, k, $"e{q}{(side < 0 ? "a" : "b")}",
                            LoftAlong(ring, wire, wire, null, centre.N, CapKind.Flat, CapKind.Flat), i.Role);
                }
            }
        }
        if (HasInk(i.Ladder, input.Host.Block))
        {
            // The cord, painted along the opening: crossed lacing reads as the interlace border, straight rungs as a
            // double line; the period is the eyelet pitch, so the paint and the eyelets agree.
            var motif = cord == LaceCords[0] ? MotifInterlace : MotifDoubleLine;
            ink.Add(InkAlong(input, Region(1), motif, "ink.dark", pitch, 1, 0, opening));
        }
        return (parts, ink, []);
    });

    // ---- a.quilt: ribs OVER a face, or round a ring ---------------------------------------------------------------------

    /// <summary>
    /// Quilting ribs (spec 3.7.5): RELIEF ribs <c>ribHeight</c> high across the face, their count the count law of
    /// <c>ribN1</c> (4 on the torso: 4, 5, 6, 7 by tier), parallel or crossed at the row's <c>angleDeg</c> (the lozenge),
    /// each rooted half its height; round a RING (a quilted cuff band) a pair of ribs bordering it. The quilting LINES
    /// themselves are the asset's field pattern (surfaces.quilted), never this module (one key per fact, T54). Painted, a
    /// rib layout is the hatch motif over the face.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitQuilt(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var h = Math.Max(i.Size, 1e-4f);
        var ribs = Behaviour(input, "ribs", QuiltRibs);
        if (ribs is null) return ([], [], []);
        var n = TierQuality.Count((int)Math.Round(c.P.Num("ribN1") ?? 4), c.Tier, input.Cfg);
        var line = input.Anchor;
        if (i.Lods.Length > 0)
        {
            var lines = new List<List<AnchorSample>>();
            if (line.Kind == GearGrammar.AnchorKind.Face && line.Columns > 1)
            {
                var rows = line.Samples.Count / line.Columns;
                for (var q = 0; q < n; q++)
                {
                    var v = (q + 0.5) / n;
                    lines.Add(Enumerable.Range(0, line.Columns).Select(col => FaceAt(line, (double)col / (line.Columns - 1), v)).ToList());
                }
                if (ribs == QuiltRibs[1])
                {
                    // Crossed: a second family of ribs running at the row's angle across the first (the lozenge).
                    var ang = (NumOf(input.VariantRow["angleDeg"], c.Tier) ?? 35) * Math.PI / 180;
                    var slope = Math.Tan(ang);
                    for (var q = 0; q < n; q++)
                    {
                        var u0 = (q + 0.5) / n;
                        var pts = new List<AnchorSample>();
                        for (var r = 0; r < rows; r++)
                        {
                            var v = rows == 1 ? 0 : (double)r / (rows - 1);
                            var u = u0 + (v - 0.5) * slope / Math.Max(1, n);
                            if (u is >= 0 and <= 1) pts.Add(FaceAt(line, u, v));
                        }
                        if (pts.Count > 1) lines.Add(pts);
                    }
                }
            }
            else if (line.Samples.Count > 1)
            {
                foreach (var side in new[] { -1f, 1f })
                    lines.Add(line.Samples.Select(s => s with { P = s.P + Outward(s) * side * (h * 3) }).ToList());
            }
            for (var li = 0; li < lines.Count; li++)
            {
                var seated = lines[li].Select(s => SeatSample(input.Host.Seat, s)).ToList();
                if (seated.Count < 2) continue;
                var ctrl = seated.Select(s => s.P + s.N * (float)(h * 0.25)).ToList();
                AddPart(parts, c, i, k, $"r{li}", LoftAlong(ctrl, h * 0.75, h, 2.5, seated[0].N, CapKind.Round, CapKind.Round), i.Role);
            }
        }
        if (HasInk(i.Ladder, input.Host.Block))
            ink.Add(InkAlong(input, Region(2), MotifHatch, "ink.low", 0, 1, 0, 0));
        return (parts, ink, []);
    });

    // ---- a.mail: a border of bright rings ALONG a mail edge -----------------------------------------------------------

    /// <summary>
    /// A mail row edge (spec 3.7.5): from its first tier (T3), the last <c>rows</c> ring rows at a mail edge drawn as a
    /// bright border - INK only (the rings themselves are the asset's field pattern, surfaces.mail), the pearl motif at the
    /// ring pitch of the mail field at the host's tier, in the lift role (value up, and the mail family's own tint by
    /// D188), so a mail hem reads finished, not cut.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitMail(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var ink = new List<InkRegion>();
        if (!HasInk(i.Ladder, input.Host.Block)) return ([], ink, []);
        var rows = Math.Max(1, (int)Math.Round(NumOf(input.VariantRow["rows"], c.Tier) ?? c.P.Num("rows") ?? 2));
        var family = input.Cfg.Surfaces.TryGetValue("mail", out var ladder) && ladder.Count > 0 ? ladder[Math.Clamp(c.Tier, 1, ladder.Count) - 1] : null;
        var period1 = family is not null && input.Cfg.Patterns.TryGetValue(family, out var row) ? row.Period : 0;
        var period = period1 > 0 ? TierQuality.Pitch(period1, c.Tier, input.Cfg) : 0;
        var width = period > 0 ? rows * period : i.Size;
        ink.Add(InkAlong(input, Region(0), MotifPearl, i.Role, period, 1, input.Inset, width));
        return ([], ink, []);
    });

    // ---- a.fringe: strands AT points along an edge ------------------------------------------------------------------------

    /// <summary>
    /// Fringe, fur and feathers (spec 3.7.5): at each organically spaced point along the edge (pitch1 0.030 by the density
    /// law), one strand of the variant's template (a unit loft or slab, x along the strand), hanging out and down from the
    /// edge, its length from the row's range - and TIER INVERTS THE NAIVE READ: T1 long and shaggy, T4 dense, groomed and
    /// shorter (length lerps from the range's long end to its short end by q(t)). SIL at every level (the strands are the
    /// edge's outline); its role is its variant row's (fur dark, fringe leather, feather light, spec 3.7.4).
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitFringe(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var v = input.VariantRow;
        var role = WordOf(v["role"], c.Tier) ?? i.Role;
        var range = c.P.Block["length"] as JsonArray;
        var lo = NumOf(range?[0], c.Tier) ?? i.Size;
        var hi = NumOf(range?[1], c.Tier) ?? i.Size;
        var length = TierQuality.Lerp(Math.Max(lo, hi), Math.Min(lo, hi), TierQuality.Q(c.Tier)) * c.Scale;
        if (i.Lods.Length > 0 && v["strand"] is JsonObject strand && length > 0)
        {
            var at = input.At.Count > k ? input.At[k] : input.Anchor.Samples[0];
            var down = new Vector3(0, -1, 0);
            var outward = Outward(at);
            // Out from the edge and down with gravity, along the surface's outside: the strand never enters its host.
            var x = (outward * 0.55f + down * 0.45f + at.N * 0.25f).Normalized();
            var y = at.T.Normalized();
            var z = x.Cross(y).Normalized();
            var width = Math.Max(input.Pitch > 0 ? input.Pitch : length * 0.3, length * 0.15);
            PlaceTemplate(parts, c, i, k, new JsonArray(strand.DeepClone()), at.P - x * (float)(length * 0.1), x, y, z,
                          (length, width, width));
            for (var q = 0; q < parts.Count; q++) parts[q]["swatch"] = role;
        }
        return (parts, [], []);
    });

    // ---- a.segment: a face divided by ridges, with its seams published ----------------------------------------------------

    /// <summary>
    /// Segments (spec 3.7.5): the face divided by RELIEF ridges <c>ridgeHeight</c> high - meridians over its height (a
    /// helm's gores), bands round it, a grid of both (brigandine plates) or parallel strips along it (splints) - their count
    /// the count law of <c>n1</c> (gores 4, 6, 8, 10: the one key for a helm's gores). Each dividing line is PUBLISHED as an
    /// anchor (<c>seam.meridian.&lt;k&gt;</c>, <c>seam.band.&lt;k&gt;</c>) so the row's seam rivets bind to it as children
    /// (spec 3.7.3 item 6); painted (LOD1), the division is the hatch motif.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitSegment(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var pub = new List<FieldAnchor>();
        var face = input.Anchor;
        var divide = Behaviour(input, "divide", SegmentDivides);
        if (divide is null) return ([], [], []);
        var n = Math.Max(2, TierQuality.Count((int)Math.Round(c.P.Num("n1") ?? 4), c.Tier, input.Cfg));
        var h = Math.Max(i.Size, 1e-4f);
        if (face.Kind == GearGrammar.AnchorKind.Face && face.Columns > 1)
        {
            var cols = face.Columns;
            var rows = face.Samples.Count / cols;
            var lines = new List<(string Name, List<AnchorSample> Samples)>();
            var vSpan = c.P.Block["vSpan"] as JsonArray ?? input.Call.Params["vSpan"] as JsonArray;
            var v0 = NumOf(vSpan?[0], c.Tier) ?? 0;
            var v1 = NumOf(vSpan?[1], c.Tier) ?? 1;
            var meridians = divide == SegmentDivides[0] || divide == SegmentDivides[2] || divide == SegmentDivides[3];
            var bands = divide == SegmentDivides[1] || divide == SegmentDivides[2];
            if (meridians)
                for (var q = 0; q < n; q++)
                {
                    var u = face.Samples.Count > 0 && LoopsRound(face) ? (double)q / n : (q + 0.5) / n;
                    lines.Add(($"{AssetField.MeridianWord}.{q}", Enumerable.Range(0, Math.Max(2, rows)).Select(r => FaceAt(face, u, v0 + (v1 - v0) * r / Math.Max(1, rows - 1))).ToList()));
                }
            if (bands)
                for (var q = 0; q < n; q++)
                {
                    var v = v0 + (v1 - v0) * (q + 0.5) / n;
                    lines.Add(($"{SegmentDivides[1]}.{q}", Enumerable.Range(0, cols).Select(col => FaceAt(face, (double)col / (cols - 1), v)).ToList()));
                }
            foreach (var (name, samples) in lines)
            {
                var seated = samples.Select(s => SeatSample(input.Host.Seat, s)).ToList();
                for (var q = 0; q < seated.Count; q++)
                {
                    var d = q + 1 < seated.Count ? seated[q + 1].P - seated[q].P : seated[q].P - seated[q - 1].P;
                    seated[q] = seated[q] with { T = Unit(d - seated[q].N * d.Dot(seated[q].N), PerpendicularTo(seated[q].N)) };
                }
                if (i.Lods.Length > 0 && seated.Count > 1)
                {
                    var ctrl = seated.Select(s => s.P + s.N * (float)(h * 0.2)).ToList();
                    AddPart(parts, c, i, k, name.Replace('.', '_'), LoftAlong(ctrl, h * 0.7, h * 0.6, 1.5, seated[0].N, CapKind.Round, CapKind.Round), i.Role);
                }
                pub.Add(new FieldAnchor(GearGrammar.AnchorKind.Seam, name, null, false, 0, Rearc(seated)));
            }
        }
        if (HasInk(i.Ladder, input.Host.Block))
            ink.Add(InkAlong(input, Region(2), MotifHatch, "ink.dark", 0, 1, 0, 0));
        return (parts, ink, pub);
    });

    /// <summary>Whether a face's columns run all the way round (its first and last columns meet): its meridians then
    /// start at u 0 and repeat round, instead of sitting centred in an open arc.</summary>
    private static bool LoopsRound(FieldAnchor face)
    {
        if (face.Columns < 3) return false;
        var a = face.Samples[0].Theta;
        var b = face.Samples[face.Columns - 1].Theta;
        var span = Wrap360(b - a);
        return span >= 360 - 360.0 / face.Columns - 1;
    }
}
