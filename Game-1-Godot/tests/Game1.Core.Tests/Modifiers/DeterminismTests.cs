using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// Determinism (VISUAL_ASSET_SYSTEM.md R13; FOLD_IN 3.4 DeterminismTests): equal hashes across processes and across 1
/// and 8 threads. Across processes: the hash of a rich fixture resolution is pinned as a literal, so every process
/// that runs this test must produce it (string.GetHashCode is randomised per process and is never used; the seed is
/// FNV over code units). Across threads: the same resolutions on 1 and on 8 threads give equal texts and hashes.
/// </summary>
public class DeterminismTests
{
    private const string Rich = ProvenanceTests.Rows + """
        , "seed.hue": { "when": { "domain": "creature" }, "effects": [
          { "layer": "L3", "select": { "swatchClass": ["neutral", "saturated"] }, "param": "hue", "stage": "seed", "add": { "seed": "hue", "range": [-8, 8] } } ] },
        "element.frost.lean": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
          { "layer": "L3", "select": { "swatchClass": "saturated" }, "param": "hue", "stage": "element", "toward": { "to": "element.hue", "f": 0.35 } },
          { "layer": "L3", "select": { "swatchClass": ["neutral", "saturated"] }, "param": "saturation", "stage": "element", "floor": { "to": "element.saturation", "scale": 0.5 } } ] }
        """;

    private static IEnumerable<(string Template, EntityFacts Facts)> Entities()
    {
        foreach (var tier in new[] { 1, 2, 3, 4 })
            foreach (var tags in new[] { new[] { "frost" }, new[] { "fire", "lightning" }, new[] { "ice", "air" }, Array.Empty<string>() })
            {
                yield return ("wolf", Facts(tier: tier, tags: tags, seedKey: $"wolf_t{tier}_{string.Join("_", tags)}"));
                yield return ("golem", Facts(category: "construct", species: "golem", tier: tier, tags: tags, seedKey: $"golem_t{tier}"));
            }
    }

    private static string All(ModifierCatalog c, int threads)
    {
        var list = Entities().ToList();
        var outs = new string[list.Count];
        Parallel.For(0, list.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
        {
            var r = Resolve(c, list[i].Template, list[i].Facts);
            outs[i] = r.CanonicalText + "#" + r.Hash.ToString("x16") + "#" + string.Join("/", r.Provenance.Lines());
        });
        return string.Join("\n", outs);
    }

    [Fact]
    public void OneAndEightThreadsGiveEqualBits()
    {
        var c = Clean(Rich);
        var one = All(c, 1);
        Assert.Equal(one, All(c, 8));
        Assert.Equal(one, All(Clean(Rich), 8)); // a second catalog load: no hidden state in the loader either
    }

    [Fact]
    public void TheHashIsTheSameInEveryProcess()
    {
        var r = Resolve(Clean(Rich), "wolf", ProvenanceTests.GlacierWolf());
        Assert.Equal(PinnedText, r.CanonicalText);
        Assert.Equal(PinnedHash, r.Hash.ToString("x16"));
    }

    // Pinned from the first run and checked by hand: the coat leans 35% of the 178.2-degree arc from 23.08 toward
    // frost 201.29 (85.45), takes the seed's -7.43 (78.02), keeps S 0.565 over the floor 0.304 and V 138/255; the
    // grey belly inherits the frost hue, is floored to 0.304 and jittered (193.86); the emissive eyes inherit frost's
    // hue 201.29 and saturation 155/255 at V 1, which is frost's own (100, 200, 255): no row moves them, but they
    // differ from the declared #ffcc66, so they are printed (an inherited colour is never hidden by identity); the
    // mane x1.2; the accretion brought in as one instance on each of the wolf's dorsal, tip and collar, each with
    // tierQ 1 x 0.3 density. Re-pinned by VS1-fix (was 8b13a28da08a0848 before the eyes and the per-host instances).
    private const string PinnedText =
        "coat;colour=0.4493,0.54118,0.23529|belly;colour=0.38216,0.51048,0.54902|eyes;colour=0.39216,0.78431,1|mane;density=1.2|" +
        "+crystal.accretion@dorsal;density=1.3|+crystal.accretion@tip;density=1.3|+crystal.accretion@collar;density=1.3|";
    private const string PinnedHash = "f8708492eba0983d";
}
