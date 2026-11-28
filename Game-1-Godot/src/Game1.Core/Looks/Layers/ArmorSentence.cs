using System.Globalization;
using System.Text;

namespace Game1.Core.Looks;

// THE STRUCTURE KEY AND THE SENTENCE (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, sections 3.8.9 and 4.8; D126).
//
// A composed outfit gets a SEED-FREE structure key and a human sentence. The key lists (stratum, ply, asset, weight row,
// coverage set, edge kit rung, module@anchor), sorted, before any seed: the seed (itemId:asset) may vary only declared
// ranges (jitter, engraving phase, curl handedness), so "a metric the seed can move is a metric that cannot fail" holds
// here as it does for RigPlan.StructureKey (AttackRig.cs). So the key reads no item id, no material (two materials of one
// outfit are one structure; material owns colour, D18) and no piece id (whose outfit word is in the head); it reads the
// tier only through what the tier DOES (the kit rung and the calls it resolves), so two steps that build the same
// structure would share a key and the "adjacent steps differ" test would catch it. The sentence is the armor-dump block
// a reviewer examines items by, one by one, while nobody designs them one by one (D126). ASCII only.

/// <summary>Spec 4.8: the structure key and the armor-dump sentence of a composed outfit.</summary>
public static class ArmorSentence
{
    /// <summary>D126: the seed-free key, 16 hex digits: the 64-bit FNV-1a of <see cref="KeyText"/>. Equal for every seed
    /// and every material of one structure; different whenever the structure differs.</summary>
    public static string Key(LayeredOutfit o)
        => LookHash.Fnv1a64(KeyText(o)).ToString("x16", CultureInfo.InvariantCulture);

    /// <summary>
    /// The key's canonical text: the head (slot, outfit, weight) and one line per layer, the lines SORTED (ordinal), each
    /// <c>stratum|p&lt;ply&gt;|asset|kind|cover|state|kit:...|det:...|ov:...|geo:...</c>, its calls written
    /// <c>module.variant@selector&gt;from[children]</c> and sorted. Printed by the dump beside the hash, so a reviewer can
    /// see what moved a key.
    /// </summary>
    public static string KeyText(LayeredOutfit o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var lines = new List<string>();
        foreach (var l in o.Layers)
        {
            var kit = string.Join(",", l.EdgeKit.Select(CallText).OrderBy(s => s, StringComparer.Ordinal));
            var det = string.Join(",", l.Details.Select(CallText).OrderBy(s => s, StringComparer.Ordinal));
            var ov = OverrideKeys(l);
            lines.Add(string.Join("|", l.Stratum, "p" + l.Ply.ToString(CultureInfo.InvariantCulture), l.AssetId, l.Kind,
                                  CoverAlgebra.Text(l.Cover), l.State ?? "-", "kit:" + kit, "det:" + det, "ov:" + ov,
                                  "geo:" + GeometryText(l)));
        }
        lines.Sort(StringComparer.Ordinal);
        return $"{o.Slot}.{o.Outfit}|{o.Weight}\n" + string.Join("\n", lines);
    }

    /// <summary>A resolved call's structural text: module, variant, selector and first tier, children in order. The host
    /// id is left out (it names the piece, whose outfit word the head carries already), so is every param: params are
    /// declared ranges a seed may move.</summary>
    public static string CallText(DetailCall c)
    {
        var sb = new StringBuilder();
        sb.Append(c.Module).Append('.').Append(c.Variant).Append('@').Append(c.Selector).Append('>')
          .Append(c.FromTier.ToString(CultureInfo.InvariantCulture));
        if (c.Children.Count > 0) sb.Append('[').Append(string.Join(",", c.Children.Select(CallText))).Append(']');
        return sb.ToString();
    }

    /// <summary>The instance's geometry that the structure is (its delta, crown, the lames' count, a hang's sides and
    /// length), three decimals: numbers a seed never moves.</summary>
    private static string GeometryText(LayerInstance l)
    {
        var parts = new List<string> { "d" + LookOutfit.P(l.Delta) };
        if (l.Profile.Crown > 0) parts.Add("c" + LookOutfit.P(l.Profile.Crown));
        foreach (var key in new[] { "n1", "length", "sides", "s", "w", "flare", "hanger" })
            if (l.Params[key] is { } n) parts.Add(key + "=" + n.ToJsonString());
        return string.Join(" ", parts);
    }

    private static string OverrideKeys(LayerInstance l)
        => l.Params["_overrides"] is System.Text.Json.Nodes.JsonArray a
            ? string.Join(",", a.Select(n => n?.GetValue<string>() ?? "")) : "";

    /// <summary>
    /// The armor-dump sentence (spec 3.8.9's worked example): a head line
    /// <c>&lt;slot&gt;.&lt;outfit&gt; T&lt;tier&gt; &lt;material&gt; race=... build=... v&lt;n&gt; key=&lt;16 hex&gt;</c>, one
    /// line per layer <c>&lt;stratum&gt; p&lt;ply&gt; &lt;asset&gt; ...</c> (an archetype's two sides on one <c>.X</c>
    /// line when they read alike), and the <c>open</c> line naming what shows in each flexion zone the outfit covers.
    /// ASCII only.
    ///
    /// DEPARTURE from spec 4.8's <c>Sentence(o, cfg)</c> (RA fix 18): the printed sentence needs more than the outfit. Its
    /// <c>open</c> line and each layer's <c>shows=</c> name what lies in each gap, which needs the whole look
    /// (<paramref name="look"/>, <see cref="StrataPlacer.Beneath"/>) and the region table's flexion flags
    /// (<paramref name="layers"/>); its head line prints <c>build=</c>, which no outfit field carries
    /// (<paramref name="build"/>). So every word of 3.8.9's sentence has an input, and none is guessed.
    /// </summary>
    public static string Sentence(LayeredOutfit o, LayeredLook look, GearLayersConfig layers, GearDetailsConfig details, string build)
    {
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(layers);
        var sb = new StringBuilder();
        sb.Append(o.Slot).Append('.').Append(o.Outfit).Append(" T").Append(o.Step.ToString(CultureInfo.InvariantCulture))
          .Append(' ').Append(o.Material).Append(" race=").Append(o.Race).Append(" build=").Append(build)
          .Append(" v").Append(o.Variant < 0 ? "-" : o.Variant.ToString(CultureInfo.InvariantCulture))
          .Append(" key=").Append(o.StructureKey.Length > 0 ? o.StructureKey : Key(o));

        var lines = new List<(string Name, string Text)>();
        foreach (var l in o.Layers)
        {
            var name = NameOf(l);
            var hidden = look.Hidden.Contains(l.PieceId);
            lines.Add((name, Line(l, name, look, layers, details, hidden)));
        }
        // An archetype's two sides read alike: one .X line (spec 3.8.9 prints cop.shoulder.X once).
        var emitted = new HashSet<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (emitted.Contains(i)) continue;
            var (name, text) = lines[i];
            if (name.EndsWith(".R", StringComparison.Ordinal) || name.EndsWith(".L", StringComparison.Ordinal))
            {
                var mate = name[..^1] + (name.EndsWith(".R", StringComparison.Ordinal) ? "L" : "R");
                var j = lines.FindIndex(x => x.Name == mate);
                if (j >= 0 && !emitted.Contains(j) && Mirror(lines[j].Text) == Mirror(text))
                {
                    emitted.Add(j);
                    text = Mirror(text);
                }
            }
            emitted.Add(i);
            sb.Append('\n').Append(text);
        }

        var open = OpenLine(o, look, layers);
        if (open.Length > 0) sb.Append('\n').Append("  open   ").Append(open);
        if (look.Hidden.Count > 0 && o.Layers.Any(l => look.Hidden.Contains(l.PieceId)))
            sb.Append('\n').Append("  hidden ").Append(string.Join(",", o.Layers.Where(l => look.Hidden.Contains(l.PieceId)).Select(NameOf)));
        return sb.ToString();
    }

    /// <summary>A side-resolved text with every <c>.R</c> and <c>.L</c> written <c>.X</c>, so two sides compare as one.</summary>
    private static string Mirror(string text) => text.Replace(".R", ".X", StringComparison.Ordinal).Replace(".L", ".X", StringComparison.Ordinal);

    /// <summary>The asset's short name: its id without its stratum's prefix (<c>soft.arming</c> is <c>arming</c>,
    /// <c>cop.shoulder.R</c> stays).</summary>
    private static string NameOf(LayerInstance l)
        => l.AssetId.StartsWith(l.Stratum + ".", StringComparison.Ordinal) ? l.AssetId[(l.Stratum.Length + 1)..] : l.AssetId;

    private static string Line(LayerInstance l, string name, LayeredLook look, GearLayersConfig layers, GearDetailsConfig details, bool hidden)
    {
        var sb = new StringBuilder("  ");
        sb.Append(l.Stratum.PadRight(5)).Append(" p").Append(l.Ply.ToString(CultureInfo.InvariantCulture)).Append(' ')
          .Append(name.PadRight(16));
        if (l.Kind == GearLayers.PlaceholderKind)
            return sb.Append(" MISS (the marked placeholder)").ToString();
        var a = new List<string>();
        switch (l.Kind)
        {
            case "lames":
            {
                var n1 = (int)(LayeredComposer.Num(l.Params["n1"]) ?? 1);
                var count = TierQuality.Count(n1, Math.Clamp(l.Tier, 1, 4), details);
                a.Add($"lames x{count.ToString(CultureInfo.InvariantCulture)} span={CoverAlgebra.Text(l.Cover)}");
                if (LayeredComposer.Str(l.Params["hanger"]) is { } hg) a.Add("hanger=" + hg);
                break;
            }
            case "hang":
                a.Add("hang=" + (LayeredComposer.Str(l.Params["hanger"]) ?? "-"));
                if (LayeredComposer.Num(l.Params["length"]) is { } len) a.Add("len=" + LookOutfit.P(len));
                if (l.Params["sides"] is System.Text.Json.Nodes.JsonArray sides)
                    a.Add("sides=" + string.Join(",", sides.Select(s => LayeredComposer.Num(s) is { } d ? d.ToString(CultureInfo.InvariantCulture) : "?")));
                break;
            case "band":
                a.Add($"{LayeredComposer.Str(l.Params["part"]) ?? "-"} s={P(l.Params["s"])} w={P(l.Params["w"])} d={LookOutfit.P(l.Profile.BandD ?? l.Delta)}");
                break;
            case "strap":
                if (l.Params["seats"] is System.Text.Json.Nodes.JsonArray seats)
                    a.Add("seats=" + string.Join(",", seats.Select(s => LayeredComposer.Str(s) ?? "?")));
                break;
            default:
                a.Add("cover=" + CoverRegions(l, layers));
                if (l.Profile.Crown > 0) a.Add("crown=" + LookOutfit.P(l.Profile.Crown));
                else a.Add("d=" + LookOutfit.P(l.Delta));
                break;
        }
        if (l.State is { } state) a.Add("state=" + state);
        a.Add(l.Material);
        if (l.Idiom.Length > 0) a.Add("idiom=" + l.Idiom);
        if (Field(l, layers, details) is { } field) a.Add("field=" + field);
        foreach (var (classes, kit) in EdgeGroups(l)) a.Add($"edges({classes})={kit}");
        foreach (var d in l.Details) a.Add($"{d.Module}.{d.Variant}@{d.Selector}");
        var ov = OverrideKeys(l);
        if (ov.Length > 0) a.Add($"override({ov})");
        var shows = Shows(l, look, layers);
        if (shows.Length > 0) a.Add("shows=" + shows);
        if (hidden) a.Add("HIDDEN");
        return sb.Append(' ').Append(string.Join("  ", a)).ToString();
    }

    private static string P(System.Text.Json.Nodes.JsonNode? n) => LayeredComposer.Num(n) is { } d ? LookOutfit.P(d) : "-";

    /// <summary>The field pattern at the tier: the stratum's surface family (mail is mail whatever the metal), else the
    /// material's, read from the library's surface ladder (spec 3.7.10).</summary>
    private static string? Field(LayerInstance l, GearLayersConfig layers, GearDetailsConfig details)
    {
        var family = layers.Strata.TryGetValue(l.Stratum, out var st) && st.Surface is { } s ? s
                   : details.ByMaterial.TryGetValue(l.Material, out var f) ? f : null;
        if (family is null || !details.Surfaces.TryGetValue(family, out var ladder) || ladder.Count == 0) return null;
        return ladder[Math.Clamp(l.Tier, 1, ladder.Count) - 1];
    }

    /// <summary>The edge kit as 3.8.9 prints it: the edge classes that carry the same calls together, each group's calls
    /// in kit order joined by <c>+</c>, <c>edges(hem,collar,armhole)=roll.flat+engrave.border</c>, classes in the
    /// grammar's order.</summary>
    private static IEnumerable<(string Classes, string Kit)> EdgeGroups(LayerInstance l)
    {
        var byClass = new List<(string Class, List<string> Calls)>();
        foreach (var c in l.EdgeKit)
        {
            var cls = c.Selector.StartsWith("edge.", StringComparison.Ordinal) ? c.Selector[5..] : c.Selector;
            var row = byClass.FindIndex(x => x.Class == cls);
            if (row < 0) byClass.Add((cls, new List<string> { c.Module + "." + c.Variant }));
            else byClass[row].Calls.Add(c.Module + "." + c.Variant);
        }
        var groups = new List<(List<string> Classes, string Calls)>();
        foreach (var (cls, calls) in byClass)
        {
            var text = string.Join("+", calls);
            var g = groups.FindIndex(x => x.Calls == text);
            if (g < 0) groups.Add((new List<string> { cls }, text));
            else groups[g].Classes.Add(cls);
        }
        return groups.Select(x => (string.Join(",", x.Classes), x.Calls));
    }

    /// <summary><c>cover=</c> as 3.8.9 prints it: the regions (table order, ordinal) whose centre the asset covers, a
    /// region's two sides written once as <c>.*</c>. The exact cells are the key text's (<see cref="KeyText"/>).</summary>
    private static string CoverRegions(LayerInstance l, GearLayersConfig layers)
    {
        var ids = new List<string>();
        foreach (var r in layers.Regions.Values.OrderBy(r => r.Id, StringComparer.Ordinal))
            if (CentreOf(r) is { } c && LayerCoverage.Contains(l.Cover, r.Host, c.S, c.Theta)) ids.Add(r.Id);
        return ids.Count == 0 ? "-" : Collapse(ids);
    }

    /// <summary>Region ids with a region's two sides written once as <c>.*</c>, in the given order.</summary>
    private static string Collapse(IReadOnlyList<string> ids)
    {
        var words = new List<string>();
        foreach (var id in ids)
        {
            if (id.EndsWith(".L", StringComparison.Ordinal) && ids.Contains(id[..^1] + "R")) continue;
            words.Add(id.EndsWith(".R", StringComparison.Ordinal) && ids.Contains(id[..^1] + "L") ? id[..^1] + "*" : id);
        }
        return string.Join(",", words);
    }

    /// <summary><c>shows=</c>: the regions (by their table order, ordinal) whose centre this layer covers where nothing
    /// worn above it does: where it is SEEN (the hauberk at the armholes under a cuirass). Empty for the outermost layer
    /// that shows everywhere it lies (printing all of it would say nothing) and for a hidden one.</summary>
    private static string Shows(LayerInstance l, LayeredLook look, GearLayersConfig layers)
    {
        if (look.ByPiece(l.PieceId) is null || l.Cover.Count == 0) return "";
        var over = look.Layers.Where(x => StrataPlacer.Above(x, l) && x.Kind != GearLayers.PlaceholderKind).ToList();
        if (over.Count == 0) return "";
        var seen = new List<string>();
        var any = false;
        foreach (var r in layers.Regions.Values.OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            if (CentreOf(r) is not { } c || !LayerCoverage.Contains(l.Cover, r.Host, c.S, c.Theta)) continue;
            if (over.Any(x => LayerCoverage.Contains(x.Cover, r.Host, c.S, c.Theta))) { any = true; continue; }
            seen.Add(r.Id);
        }
        return any ? Collapse(seen) : "";
    }

    /// <summary>The <c>open</c> line: each flexion zone (spec 3.8.6: the armhole, the elbow pit, the knee pit, the groin,
    /// the throat, the waist) whose centre one of this outfit's layers covers, with the asset that is outermost there in
    /// the whole look, <c>axilla.R(hauberk)</c>.</summary>
    private static string OpenLine(LayeredOutfit o, LayeredLook look, GearLayersConfig layers)
    {
        var words = new List<string>();
        foreach (var r in layers.Regions.Values.Where(r => r.Flex).OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            if (CentreOf(r) is not { } c) continue;
            if (!o.Layers.Any(l => l.Kind != GearLayers.PlaceholderKind && LayerCoverage.Contains(l.Cover, r.Host, c.S, c.Theta))) continue;
            var top = StrataPlacer.Beneath(look, r.Host, c.S, c.Theta, StrataPlacer.AllStrata, 0);
            words.Add($"{r.Id}({(top is null ? "skin" : NameOf(top))})");
        }
        return string.Join(" ", words);
    }

    /// <summary>A region's centre on its host: the middle of its span (a blob's open end read as its finite end) and of
    /// its arc (0 for a full turn).</summary>
    internal static (double S, double Theta)? CentreOf(RegionRow r)
    {
        var (lo, hi) = LayerCoverage.Bounds(r);
        if (double.IsInfinity(lo) && double.IsInfinity(hi)) return (0, 0);
        var s = double.IsInfinity(lo) ? hi : double.IsInfinity(hi) ? lo : (lo + hi) / 2;
        var th = r.Arc is { } a && a.A1 - a.A0 < 360 - CoverAlgebra.Eps ? (a.A0 + a.A1) / 2 : 0;
        return (s, th);
    }
}
