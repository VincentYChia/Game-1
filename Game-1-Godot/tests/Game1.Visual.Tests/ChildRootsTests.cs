using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// ROW W6's child roots (request AR/data-2, and request W2-2's C-4 class routed to W6 by review2 N-S2-11): the three free
/// children of the shipped archetypes, the soft cap's bill, the straw hat's brim and the pack's bedroll, each rooted at
/// least <c>layering.noFloat.childRoot</c> (C-4: 25%) inside its host, as LayerBuilder.Children measures every MASS child
/// (a sample grid over the child's own shape, read against its host's outer surface; under the share is one notice
/// naming it, "C-4 asks"). Before row W6 the bill rooted 0%, the brim 0% and the bedroll 4.7% (S2.W2's arch2.log), so each
/// was drawn floating, loudly. THE GATE, fixed before measuring: on Planoman at T1-T4, the bill, the brim and the bedroll
/// give no C-4 notice. The fixture pair NothingFloatsTests.AChildRootedInItsHostRaisesNoNotice / AChildOffsetClearOfItsHostIsRed
/// is the measure's own proof that it can fail.
///
/// THE PRINTED SHARE (rv-S2.W6 finding 4; delta 2.1, a printed number held against its threshold): the builder names a
/// child's share only when it is UNDER the ask, so a silent build says "at least 25%" and never how much. The test
/// therefore builds each child twice: once on the shipped file (the gate above), and once on a scratch copy whose only
/// edit is <c>layering.noFloat.childRoot</c> raised to <see cref="ProbeAsk"/>, so the very same measure (LayerBuilder's
/// RootedIn) prints every child's share in its notice. That share is parsed, printed and held against the SHIPPED
/// childRoot. The probe moves no geometry: childRoot is read only by the notice.
///
/// THE BRIM'S FRAME (request W6-4, withdrawn by S2.W6's spot check): a horizontal ring's FIRST profile radius is its radial
/// half-width and its SECOND its vertical half-thickness, in the drawn mesh as in LayerBuilder.ChildSamples. The shipped row
/// had the two swapped since revision 3, so the "flat ring" was drawn as a drum round the head, and the 0% the measure read
/// was true; the row now writes them in that order and the brim is gated like the others.
/// </summary>
public class ChildRootsTests(ITestOutputHelper output)
{
    private const string ChildRootNotice = "C-4 asks";

    /// <summary>The probe's ask: high enough that every share the sample grid can read (it reads in steps of one sample)
    /// is under it and so printed; a child read at 99.9% or more prints nothing and is reported as such.</summary>
    private const double ProbeAsk = 0.999;

    /// <summary>The builder's C-4 line, "part '&lt;id&gt;' at '&lt;at&gt;' is rooted &lt;pct&gt;% inside its host".</summary>
    private static readonly Regex Share = new(@"part '([^']+)' at '[^']*' is rooted ([0-9.]+)% inside its host", RegexOptions.CultureInvariant);

    /// <summary>The shipped layers file with childRoot raised to <see cref="ProbeAsk"/>, and the shipped ask itself.</summary>
    private static (string Text, double Asks) ProbeLayers()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile)))!;
        var noFloat = root["layering"]!["noFloat"]!;
        var asks = noFloat["childRoot"]!.GetValue<double>();
        noFloat["childRoot"] = ProbeAsk;
        return (root.ToJsonString(), asks);
    }

    /// <summary>The slot, weight word and outfit idiom each child's archetype is worn in for the build (an outfit file of
    /// its own: the shipped outfit files are empty scaffolds).</summary>
    private static readonly (string Asset, string Slot, string Outfit, string Material, string Idiom, string Child, bool Gated)[] Children =
    [
        ("soft.cap", "helmet", "light", "leather", "cap", "bill", true),
        ("over.strawhat", "helmet", "light", "bamboo", "cap", "brim", true),
        ("worn.pack", "chestplate", "light", "cloth", "cloth", "bedroll", true),
    ];

    private static string Outfit(string slot, string outfit, string material, string idiom, string asset)
        => $$"""{ "metadata": { "purpose": "w6 child roots" }, "outfits": { "{{slot}}": { "{{outfit}}": { "baseMaterial": "{{material}}", "idiom": "{{idiom}}", "wear": [ { "asset": "{{asset}}" } ] } } } }""";

    [Fact]
    public void TheShippedChildrenRootInTheirHosts()
    {
        var failures = new List<string>();
        var (probeText, asks) = ProbeLayers();
        foreach (var (asset, slot, outfit, material, idiom, child, gated) in Children)
        {
            var outfits = new Dictionary<string, string> { ["w6c4"] = Outfit(slot, outfit, material, idiom, asset) };
            var c = LayeredBench.Catalog(outfits);
            var probe = LayeredBench.Catalog(outfits, layers: probeText);
            for (var tier = 1; tier <= 4; tier++)
            {
                var look = GearLayers.Resolve([LayeredBench.Compose(c, slot, outfit, tier)], c.Config);
                var inst = look.Layers.Single(l => l.AssetId == asset);
                var b = LayeredBench.Build(look, inst, c);
                var forms = b.Forms.Pieces.SelectMany(p => p.Forms).Where(f => f.Id.EndsWith("." + child, StringComparison.Ordinal)).ToList();
                var said = b.Notices.Where(n => n.Contains(ChildRootNotice, StringComparison.Ordinal)).ToList();
                // The same child on the probe copy: its notice carries the share the shipped build only bounds.
                var pLook = GearLayers.Resolve([LayeredBench.Compose(probe, slot, outfit, tier)], probe.Config);
                var pb = LayeredBench.Build(pLook, pLook.Layers.Single(l => l.AssetId == asset), probe);
                var shares = pb.Notices.Select(n => Share.Match(n)).Where(m => m.Success && m.Groups[1].Value.EndsWith("." + child, StringComparison.Ordinal))
                               .Select(m => double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) / 100).ToList();
                var share = shares.Count == 0 ? ProbeAsk : shares.Single();
                output.WriteLine($"[w6c4] {asset} T{tier}{(gated ? "" : " (printed, not gated)")}: '{child}' {(forms.Count == 1 && forms[0].IsMass ? "built as a MASS child" : $"{forms.Count} forms")}; " +
                                 $"rooted {(shares.Count == 0 ? $"at least {ProbeAsk * 100:0.0}" : (share * 100).ToString("0.0##", CultureInfo.InvariantCulture))}% (gate >= {asks * 100:0.#}%); " +
                                 $"C-4 notices {said.Count}{(said.Count > 0 ? ": " + string.Join(" | ", said) : "")}");
                if (forms.Count != 1 || !forms[0].IsMass) failures.Add($"{asset} T{tier}: '{child}' is not one MASS child ({forms.Count} forms)");
                if (gated)
                {
                    failures.AddRange(said.Select(n => $"{asset} T{tier}: {n}"));
                    if (share + 1e-9 < asks) failures.Add($"{asset} T{tier}: '{child}' rooted {share * 100:0.0##}%, under {asks * 100:0.#}%");
                }
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
