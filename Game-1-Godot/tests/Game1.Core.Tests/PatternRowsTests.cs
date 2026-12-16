using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// PATTERNS AS ROWS (PLAN row F4b; requests F3-1 and F3-2): the field patterns, the motifs with their families and the
/// detail atlas's layers are gear-details.json rows (PatternVocabulary), and a cellular layer is a <c>cell</c> block the
/// one parametric generator draws (DetailAtlas). What these cases pin:
///   * the vocabulary IS the file: the shipped words are the very lists F4b replaced, in their order (so every pattern
///     code, and every packed INK byte, is unchanged), and each motif's family is its row, equal to the old index rule;
///   * every way a pattern row can be wrong is a load error by name, in both readers (the process's vocabulary and the
///     library's loader): an unknown cell shape, a cell on an analytic row, a cell on a built-in layer, an atlas row with
///     neither, a 49th layer, a library whose rows differ from the process's copy;
///   * the roughness per ink role (request F3-2) is read, ranged and refused like the value factors, and absent in the
///     shipped file (the identity).
/// Every mutation runs on a COPY of the shipped text or a scratch content root; nothing here edits the shipped file, so
/// a designer's new row is never a test edit (the drill's empty *.cs diff).
/// </summary>
public class PatternRowsTests
{
    private static string ShippedText()
        => File.ReadAllText(Path.Combine(LookConfigTests.Root, "Definitions.JSON", GearDetailsConfig.FileName));

    private static JsonObject Shipped() => (JsonObject)JsonNode.Parse(ShippedText())!;

    /// <summary>The shipped text with <paramref name="edit"/> applied, as the vocabulary reads it.</summary>
    private static PatternVocabulary ParseWith(Action<JsonObject> edit)
    {
        var o = Shipped();
        edit(o);
        return PatternVocabulary.Parse(o.ToJsonString(), "test");
    }

    /// <summary>Appends a motif word and its row to a parsed copy of the file.</summary>
    private static void AddMotif(JsonObject o, string id, string row)
    {
        o["motifs"]!.AsArray().Add(id);
        o["motifRows"]!.AsObject()[id] = JsonNode.Parse(row);
    }

    private const string ProbeCell = """
        { "family": "field", "atlas": true,
          "cell": { "texels": [32, 32], "relief": "raised", "figures": [ { "shape": "disc", "r": 0.3 } ] } }
        """;

    /// <summary>The library loaded from a scratch content root holding every shipped Definitions.JSON file, the shared
    /// gear file replaced by the edited copy: the game's own Load, cross-file lint included.</summary>
    private static (GearDetailsConfig? Config, string? Warning, IReadOnlyList<string> Notices) LoadWith(Action<JsonObject> edit)
    {
        var dir = Directory.CreateTempSubdirectory("patternrows_");
        try
        {
            var defs = Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
            foreach (var file in Directory.GetFiles(Path.Combine(LookConfigTests.Root, "Definitions.JSON")))
                File.Copy(file, Path.Combine(defs.FullName, Path.GetFileName(file)));
            var o = Shipped();
            edit(o);
            File.WriteAllText(Path.Combine(defs.FullName, GearDetailsConfig.FileName), o.ToJsonString());
            return GearDetailsConfig.Load(dir.FullName);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>The 17 field patterns and 12 motifs the C# lists held before F4b, in their order.</summary>
    private static readonly string[] Patterns17 =
    [
        "plain", "mail.riveted", "mail.butted", "mail.scale", "mail.lamellar", "quilt.channel", "quilt.diamond",
        "leather.grain", "cloth.plain", "cloth.twill", "wool.felt", "fur.strand", "metal.planished", "metal.ground",
        "metal.brushed", "wood.grain", "stitch.row",
    ];

    private static readonly string[] Motifs12 =
    [
        "line", "doubleLine", "pearl", "rope", "runningScroll", "interlace", "meander", "diaper", "hatch", "foliate", "damask", "fan",
    ];

    /// <summary>The vocabulary is the file's rows, and the shipped rows are the lists they replaced: field pattern i keeps
    /// code i and motif j code 17 + j (an appended motif takes the next code and moves none), and the families read from the
    /// rows equal the old index rule (i &lt; 7 border, i &lt; 11 field, else radial). Words added after them are the file's
    /// business; the test reads them only through the vocabulary, so a new row needs no edit here.</summary>
    [Fact]
    public void TheVocabularyIsTheFilesRows()
    {
        Assert.Equal(Patterns17, GearGrammar.FieldPatterns);
        Assert.Equal(Motifs12, GearGrammar.Motifs.Take(Motifs12.Length));
        for (var i = 0; i < Motifs12.Length; i++)
            Assert.Equal(i < 7 ? GearGrammar.MotifFamily.Border : i < 11 ? GearGrammar.MotifFamily.Field : GearGrammar.MotifFamily.Radial,
                         GearGrammar.MotifFamilyOf(Motifs12[i]));
        Assert.Null(GearGrammar.MotifFamilyOf("chevron"));
        for (var i = 0; i < Motifs12.Length; i++) Assert.Equal(Patterns17.Length + i, InkRegions.PatternCode(Motifs12[i]));
        Assert.Equal(GearGrammar.FieldPatterns.Count + GearGrammar.Motifs.Count, InkRegions.PatternCount);
        // The library the game loads carries the same rows (each motif's row, its family the vocabulary's).
        var lib = GearDetailsConfig.Load(LookConfigTests.Root).Config!;
        Assert.Equal(GearGrammar.Motifs, lib.Motifs);
        Assert.All(GearGrammar.Motifs, m => Assert.Equal(GearGrammar.MotifFamilyOf(m), lib.MotifRows[m].Family));
        Assert.Equal(PatternVocabulary.Shipped.LayerIds, DetailAtlas.LayerIds);
    }

    /// <summary>F4b's done-when: "a row naming an unknown cell shape is a load error", in BOTH readers - the process's
    /// vocabulary (one exception naming the row and the shapes there are) and the library's Load (no library, the warning
    /// naming the row's path).</summary>
    [Fact]
    public void AnUnknownCellShapeIsALoadError()
    {
        var bad = ProbeCell.Replace("\"disc\"", "\"hexagon\"", StringComparison.Ordinal);
        var e = Assert.Throws<InvalidDataException>(() => ParseWith(o => AddMotif(o, "probe", bad)));
        Assert.Contains("motifRows.probe.cell.figures[0].shape: 'hexagon' is not a cell shape (disc, ring, lozenge, scale, rosette, cross)", e.Message);
        var (cfg, warning, _) = LoadWith(o => AddMotif(o, "probe", bad));
        Assert.Null(cfg);
        Assert.Contains("motifRows.probe.cell.figures[0].shape: 'hexagon' is not a cell shape", warning);
        // The same row with a known shape reads in the vocabulary, as a 22nd layer after the shipped ones.
        var ok = ParseWith(o => AddMotif(o, "probe", ProbeCell));
        Assert.Equal("probe", ok.LayerIds[^1]);
        Assert.Equal(DetailAtlas.LayerIds, ok.LayerIds.Take(DetailAtlas.LayerIds.Count));
        Assert.Equal(GearGrammar.Motifs.Count, GearGrammar.IndexOf(ok.Motifs, "probe"));
    }

    /// <summary>F4b's done-when: the atlas "refuses a 49th layer loudly". The shipped layers plus probe rows up to 48 read;
    /// one more is the one exception naming the count, the cap and where it lives.</summary>
    [Fact]
    public void AFortyNinthLayerIsRefusedLoudly()
    {
        var shipped = DetailAtlas.LayerIds.Count;
        var at48 = ParseWith(o => { for (var i = shipped; i < DetailAtlas.MaxLayers; i++) AddMotif(o, "probe" + i, ProbeCell); });
        Assert.Equal(DetailAtlas.MaxLayers, at48.LayerIds.Count);
        var e = Assert.Throws<InvalidDataException>(() =>
            ParseWith(o => { for (var i = shipped; i <= DetailAtlas.MaxLayers; i++) AddMotif(o, "probe" + i, ProbeCell); }));
        Assert.Contains($"the detail atlas would hold 49 layers, past its 48 (48 x {DetailAtlas.BytesPerLayer} B, DetailAtlas.MaxLayers)", e.Message);
    }

    /// <summary>F4b-fix (review blocker): a new FIELD pattern is refused, not drawn as a motif. The people detail shader
    /// splits the code space at the literal 17 and treats code 0 as plain, so an 18th field-pattern row (here a legal cell
    /// row, which every other check accepts), a 16th, or a reorder that moves plain off code 0 is a load error naming the
    /// shader line, in the vocabulary and so in every reader of it. The shipped 17 still read (the pin is the file's).</summary>
    [Fact]
    public void ANewFieldPatternIsRefusedUntilTheShaderReadsTheCount()
    {
        Assert.Equal(PatternVocabulary.ShaderFieldPatterns, PatternVocabulary.Shipped.FieldPatterns.Count);
        Assert.Equal(PatternVocabulary.ShaderPlainPattern, PatternVocabulary.Shipped.FieldPatterns[0]);
        var cellRow = ProbeCell.Replace("\"family\": \"field\", ", "", StringComparison.Ordinal);
        var added = Assert.Throws<InvalidDataException>(() => ParseWith(o => o["patterns"]!.AsObject()["probe.weave"] = JsonNode.Parse(cellRow)));
        Assert.Contains("patterns: 18 field patterns, but the people detail shader splits field patterns from motifs at code 17 (PeopleShaders.cs pd_pc < 17)", added.Message);
        Assert.Contains("request F4b-4", added.Message);
        var removed = Assert.Throws<InvalidDataException>(() => ParseWith(o => o["patterns"]!.AsObject().Remove("stitch.row")));
        Assert.Contains("patterns: 16 field patterns", removed.Message);
        var moved = Assert.Throws<InvalidDataException>(() => ParseWith(o =>
        {
            var p = o["patterns"]!.AsObject();
            var plain = p["plain"]!.DeepClone();
            p.Remove("plain");
            p["plain"] = plain;
        }));
        Assert.Contains("patterns: the first field pattern is 'mail.riveted', but the people detail shader treats code 0 as 'plain' (PeopleShaders.cs pd_pc > 0", moved.Message);
        // A new motif is still rows only: the same cell as a motif row reads, and appends one code past the field patterns.
        var ok = ParseWith(o => AddMotif(o, "probe.weave", ProbeCell));
        Assert.Equal(PatternVocabulary.ShaderFieldPatterns, ok.FieldPatterns.Count);
    }

    /// <summary>The other ways an atlas row is wrong, each by name: a cell on a row that is not an atlas layer, a cell on a
    /// layer the atlas draws itself, an atlas row with neither a cell nor a generator, a word named twice, a motif with no
    /// row and a family that is not one. Collected, so one bad file prints every problem at once.</summary>
    [Fact]
    public void EveryOtherBadAtlasRowIsRefusedByName()
    {
        var e = Assert.Throws<InvalidDataException>(() => ParseWith(o =>
        {
            AddMotif(o, "probeA", ProbeCell.Replace("\"atlas\": true", "\"atlas\": false", StringComparison.Ordinal));
            o["motifRows"]!["pearl"]!["cell"] = JsonNode.Parse("""{ "texels": [32, 32], "relief": "raised", "figures": [ { "shape": "disc", "r": 0.3 } ] }""");
            AddMotif(o, "probeB", """{ "family": "field", "atlas": true }""");
            AddMotif(o, "mail.scale", """{ "family": "field" }""");
            o["motifs"]!.AsArray().Add("probeC");
            AddMotif(o, "probeD", """{ "family": "corner" }""");
        }));
        Assert.Contains("motifRows.probeA: a cell is drawn into the detail atlas, so its row says atlas: true", e.Message);
        Assert.Contains("motifRows.pearl: 'pearl' is drawn by the atlas's own generator; a cell would be a second drawing of it", e.Message);
        Assert.Contains("motifRows.probeB: atlas: true but no cell, and the atlas has no generator of its own for 'probeB'", e.Message);
        Assert.Contains("'mail.scale' is named twice in patterns and motifs", e.Message);
        Assert.Contains("motifRows.probeC: the motif 'probeC' has no row", e.Message);
        Assert.Contains("motifRows.probeD.family: 'corner' is not a motif family (border, field, radial)", e.Message);
        // And the cell reader's own ranges: a period that would not divide the tile, a ring with no opening.
        var t = Assert.Throws<InvalidDataException>(() => ParseWith(o => AddMotif(o, "probeE", ProbeCell.Replace("[32, 32]", "[24, 32]", StringComparison.Ordinal))));
        Assert.Contains("motifRows.probeE.cell.texels[0]: 24 is not a power of two from 4 to 256", t.Message);
        var r = Assert.Throws<InvalidDataException>(() => ParseWith(o => AddMotif(o, "probeF", ProbeCell.Replace("\"disc\"", "\"ring\"", StringComparison.Ordinal))));
        Assert.Contains("motifRows.probeF.cell.figures[0].inner: a ring is open: inner above 0", r.Message);
    }

    /// <summary>The library the game loads is held to the process's ONE vocabulary: a copy whose motif row says another
    /// family, or whose pattern row's atlas flag disagrees with the atlas's layer list, is refused by name (a library that
    /// differed would draw its words with another file's codes and layers).</summary>
    [Fact]
    public void TheLibraryIsHeldToTheProcesssVocabulary()
    {
        var (cfg, warning, _) = LoadWith(o => o["motifRows"]!["diaper"]!["family"] = "border");
        Assert.Null(cfg);
        Assert.Contains("motifRows.diaper: family border differs from the process's vocabulary (field", warning);
        var (cfg2, warning2, _) = LoadWith(o => o["motifRows"]!["rope"]!["atlas"] = false);
        Assert.Null(cfg2);
        Assert.Contains("motifRows.rope: atlas is false, but the detail atlas has a layer 'rope' (DetailAtlas.LayerIds)", warning2);
        var (cfg3, warning3, _) = LoadWith(o => AddMotif(o, "probe", ProbeCell));
        Assert.Null(cfg3);
        Assert.Contains("the motifs are listed in the vocabulary's order", warning3);
    }

    /// <summary>Request F3-2: <c>inkRoles.roughness</c> is read into InkRoleTable.Roughness, ranged 0-1, and a word that
    /// is not an ink role is a load error exactly as a value factor's is. The shipped file has no block, so every role is
    /// the identity (0) and nothing drawn changes until the finish board (F6) writes a row.</summary>
    [Fact]
    public void TheInkRoughnessRowsAreReadAndRanged()
    {
        Assert.Empty(GearDetailsConfig.Load(LookConfigTests.Root).Config!.InkRoles.Roughness);
        var (cfg, warning, _) = LoadWith(o => o["inkRoles"]!["roughness"] = JsonNode.Parse("""{ "ink.low": 0.6, "ink.channel": 0.4 }"""));
        Assert.Null(warning);
        Assert.Equal(0.6, cfg!.InkRoles.Roughness["ink.low"]);
        Assert.Equal(0.4, cfg.InkRoles.Roughness["ink.channel"]);
        var (bad, w1, _) = LoadWith(o => o["inkRoles"]!["roughness"] = JsonNode.Parse("""{ "ink.gold": 0.5 }"""));
        Assert.Null(bad);
        Assert.Contains("inkRoles.roughness.ink.gold: 'ink.gold' is not an ink role", w1);
        var (high, w2, _) = LoadWith(o => o["inkRoles"]!["roughness"] = JsonNode.Parse("""{ "ink.low": 1.5 }"""));
        Assert.Null(high);
        Assert.Contains("inkRoles.roughness.ink.low: a roughness factor is 0-1 (0 = none)", w2);
    }
}
