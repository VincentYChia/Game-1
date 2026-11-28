using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using static Game1.Core.Tests.GearLayersTests;

namespace Game1.Core.Tests;

/// <summary>
/// T54's armor rows and T91's library half (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 3.7.10, 3.8.10, 3.8.19.3, 11.4.1,
/// 11.4.5; task AR1a; each task owns its own T54 file, RV4-R26): the armor extension gear-details.armor.json loads into
/// the ONE shared library with zero notices, carries every row 3.8.19.3 and 3.8.10 print (the five <c>a.</c> modules,
/// the four <c>a.</c> kits, the eleven idioms, the three tag rows), and every name it gives the layer files resolves.
///
/// HOW EACH CAN FAIL (the named mutations, each a case below): <c>rivet</c> defined again in the armor file; a variant
/// word with no row; an armor variant named with a reserved word (the emblem shape <c>diamond</c>, which is why the quilt's
/// crossed ribs are <c>lozenge</c>, a spec erratum); a <c>studded</c> row adding a <c>vandyke</c> (an outline change
/// from a tag); a tag row repeating an idiom's <c>sig4</c> call; a <c>paramShift</c> on a host a bracket call dresses; an
/// idiom's bracket naming an archetype the layer table lacks, or no armor slot, or a host in no layer file.
/// </summary>
public class GearDetailsArmorTests
{
    /// <summary>Spec 3.8.10's eleven idioms, typed (T91: "every idiom of 3.8.10 exists in gear-details.armor.json").</summary>
    private static readonly string[] Idioms3810 =
        ["robes", "cloth", "light", "padded", "mail", "plate", "leatherPlate", "hood", "cap", "spangenhelm", "greathelm"];

    [Fact]
    public void TheShippedArmorExtensionLoadsWithEveryRow()
    {
        var (cfg, warning, notices) = GearDetailsConfig.Load(LookConfigTests.Root);
        Assert.NotNull(cfg);
        Assert.Null(warning);
        Assert.Empty(notices);
        var armorModules = cfg!.Modules.Values.Where(m => m.Owner == GearGrammar.ModuleOwner.Armor).Select(m => m.Id).Order(StringComparer.Ordinal);
        Assert.Equal(["a.fringe", "a.lace", "a.mail", "a.quilt", "a.segment"], armorModules);
        Assert.Equal(["a.edge.cloth", "a.edge.mail", "a.edge.quilted", "a.edge.robe"],
                     cfg.TrimKits.Values.Where(k => k.Owner == GearGrammar.ModuleOwner.Armor).Select(k => k.Id).Order(StringComparer.Ordinal));
        Assert.Equal(Idioms3810.Order(StringComparer.Ordinal), cfg.Idioms.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["token:studded", "tag:flexible", "token:reinforced"], cfg.TagDetails.Select(t => t.Match));
        Assert.Equal(["channel", "lozenge"], cfg.Modules["a.quilt"].VariantWords);
        Assert.Contains("a.feather", cfg.Modules["crest"].VariantWords);
        Assert.Equal(["fur", "fringe", "feather"], cfg.Modules["a.fringe"].VariantWords);
        // 3.8.19.3's printed rows, spot-typed: the plate idiom's bracket and signature and the mail idiom's stand collar.
        var plate = cfg.Idioms["plate"];
        Assert.Equal("edge.metal.lower", plate.Edges["lower"]);
        Assert.Equal(6, plate.Sil3.Count);
        Assert.Equal("rigid.rerebrace.X", plate.Sil3[1].Asset!["asset"]!.GetValue<string>());
        Assert.Equal("gadling", plate.Sig4[3].Call!.Variant);
        Assert.Equal("mail.standard", cfg.Idioms["mail"].Sig4[0].Asset!["asset"]!.GetValue<string>());
        Assert.Equal(["roll.flat", "a.mail.rowEdge"], GearLayersLint.KitAt(cfg.TrimKits["a.edge.mail"], 3));
    }

    /// <summary>T91 and T54 over the shipped pair (the layer table and the library): every idiom's bracket asset and host
    /// resolves in the layer files, the tag rows speak at close range only, and every idiom's kits climb (zero lines).</summary>
    [Fact]
    public void TheShippedArmorRowsBindToTheLayerFiles()
    {
        var root = LookConfigTests.Root;
        var details = GearDetailsConfig.Load(root).Config!;
        var layers = GearLayersConfig.Load(root).Config!;
        Assert.Empty(GearLayersLint.IdiomBindings(layers, details));
        Assert.Empty(GearLayersLint.TagRows(details));
        Assert.Empty(GearLayersLint.StrataIdiomMaps(layers, details));
    }

    /// <summary>T54's library-side reds on the armor rows: each mutation of the armor extension is REFUSED WHOLE by the
    /// library's own loader (one warning; every error listed), so the layered path draws the idioms' misses, loudly.</summary>
    [Fact]
    public void TheLibraryRefusesEachBrokenArmorRow()
    {
        AssertRefused(f => f["modules"]!["rivet"] = f["modules"]!["a.mail"]!.DeepClone(), "rivet");
        AssertRefused(f => f["idioms"]!["padded"]!["sig4"]![1]!["variant"] = "lozenge2", "lozenge2");
        AssertRefused(f =>
        {
            var q = f["modules"]!["a.quilt"]!["variants"]!.AsObject();
            q["diamond"] = q["lozenge"]!.DeepClone();
            q.Remove("lozenge");
            f["idioms"]!["padded"]!["sig4"]![1]!["variant"] = "diamond";
        }, "diamond");
        AssertRefused(f => f["modules"]!["a.lace"]!["role"] = "ink.fringe", "ink.fringe");
    }

    /// <summary>T54's tag-row reds (D125), through the layer catalog's lint: a <c>studded</c> row adding a <c>vandyke</c>
    /// (an outline change); a tag row repeating the plate idiom's <c>ridge.flute</c> signature; a <c>paramShift</c> on
    /// <c>cop.elbow.X</c>, which the plate bracket's <c>crest.wing</c> dresses.</summary>
    [Fact]
    public void ATagRowSpeaksAtCloseRangeOnly()
    {
        AssertNotice(f => Armor(f)["tagDetails"]![0]!["call"] = J("""{ "m": "edgeProfile", "variant": "vandyke", "at": "edge.hem" }"""),
                     "'edgeProfile.vandyke' changes the outline at LOD0");
        AssertNotice(f => Armor(f)["tagDetails"]![2]!["call"] = J("""{ "m": "ridge", "variant": "flute", "at": "face.outer" }"""),
                     "'ridge.flute' is an idiom's sil3 or sig4 call");
        AssertNotice(f => Armor(f)["tagDetails"]![1]!["host"] = J("""{ "asset": "cop.elbow.X" }"""),
                     "a paramShift on asset cop.elbow.X");
    }

    /// <summary>T91's binding reds (the half the library cannot see): a bracket asset the layer table lacks
    /// (<c>rigid.couter.X</c>), an asset entry whose slot is no armor slot (the library requires the key; its value is
    /// the layer table's to judge), a call hosted on an archetype in no layer file.</summary>
    [Fact]
    public void EveryArmorRowNamesARealLayerThing()
    {
        AssertNotice(f => Armor(f)["idioms"]!["plate"]!["sil3"]![1]!["asset"] = "rigid.couter.X",
                     "idioms.plate.sil3: \"rigid.couter.X\" is no archetype");
        AssertNotice(f => Armor(f)["idioms"]!["plate"]!["sil3"]![1]!["slot"] = "cloak",
                     "the asset entry \"rigid.rerebrace.X\" names no armor slot");
        AssertNotice(f => Armor(f)["idioms"]!["plate"]!["sig4"]![2]!["host"] = J("""{ "asset": "rigid.pauldron.X" }"""),
                     "the host asset \"rigid.pauldron.X\" is in no layer file");
    }

    private static JsonObject Armor(IDictionary<string, JsonObject> f) => f[GearDetailsConfig.ArmorFileName];

    private static void AssertRefused(Action<JsonObject> edit, string word)
    {
        var root = LookConfigTests.Root;
        var armor = JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath("gear-details-armor-toy.json")))!.AsObject();
        var (clean, cw, cn) = GearDetailsConfig.Parse(File.ReadAllText(LookConfigTests.ShippedPath(GearDetailsConfig.FileName)),
                                                      armor.ToJsonString(), File.ReadAllText(LookConfigTests.ShippedPath(GearDetailsConfig.WeaponsFileName)),
                                                      DetailLintContext.FromRoot(root, null));
        Assert.NotNull(clean);
        Assert.Null(cw);
        Assert.Empty(cn);
        edit(armor);
        var (cfg, warning, notices) = GearDetailsConfig.Parse(File.ReadAllText(LookConfigTests.ShippedPath(GearDetailsConfig.FileName)),
                                                              armor.ToJsonString(), File.ReadAllText(LookConfigTests.ShippedPath(GearDetailsConfig.WeaponsFileName)),
                                                              DetailLintContext.FromRoot(root, null));
        Assert.NotNull(cfg);
        Assert.Contains($"{GearDetailsConfig.ArmorFileName} was refused whole", warning, StringComparison.Ordinal);
        Assert.True(notices.Any(n => n.Contains(word, StringComparison.Ordinal)), $"no error names '{word}':\n{string.Join("\n", notices)}");
        Assert.DoesNotContain(cfg!.Modules.Keys, k => k.StartsWith(GearGrammar.ArmorPrefix, StringComparison.Ordinal));
    }
}
