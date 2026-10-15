using System.Reflection;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// Toy bodies for the fidelity substrate's tests (PEOPLE_AND_GEAR_BUILD_SPEC 5.12, task F2c): a recipe made of parts
/// written as species-part JSON, parsed by the body system's own parser (<c>cfg.ParsePart</c>) and converter
/// (<c>BodyRules.ToDef</c>), exactly as the piece builder makes a piece, with no bones (every part rides the root) and
/// one matte swatch. Its numbers are the test's own, so every expected count is typed from the emitter formulas by hand.
/// </summary>
internal static class ToyBodies
{
    internal static readonly Lazy<(BodyConfig Cfg, EnemyDatabase Db)> Loaded = new(() =>
    {
        var (cfg, warning, _) = BodyConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"creature-bodies config did not load: {warning}");
        var db = new EnemyDatabase();
        db.LoadFromFiles(Env.Root);
        UpdateLoader.LoadEnemyUpdates(Env.Root, db);
        return (cfg!, db);
    });

    internal static BodyConfig Cfg => Loaded.Value.Cfg;

    internal static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 4 };

    /// <summary>One part from JSON, parsed and converted as a piece's part is (a parse problem throws).</summary>
    internal static PartDef Part(string json)
    {
        var notices = new List<string>();
        var spec = Cfg.ParsePart(JsonNode.Parse(json)!.AsObject(), "toy", notices);
        Assert.True(notices.Count == 0, "toy part notices: " + string.Join("; ", notices));
        return BodyRules.ToDef(spec, _ => null);
    }

    /// <summary>A bone-less toy recipe of the given parts, hashed last.</summary>
    internal static BodyRecipe Recipe(string id, params string[] parts)
    {
        var r = new BodyRecipe
        {
            EnemyId = id, Plan = "biped", Units = "H", Unit = 1f, VisualSize = 1f, HurtboxRadius = 0.4f, Tier = 1,
            Category = "humanoid", Rim = 0f,
            Parts = parts.Select(Part).ToArray(),
            Palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal)
            {
                ["body"] = new SwatchDef("body", new Color(0.55f, 0.45f, 0.35f, 1f), MatClass.Matte, 0.6f, 0.3f, 0f, 0f, 0f),
            },
        };
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>Piece mode at the given three cells on a fixed lattice origin, hash recomputed.</summary>
    internal static BodyRecipe InPieceMode(BodyRecipe r, float c0, float c1, float c2)
    {
        r.PieceCells = [c0, c1, c2];
        r.PieceOrigins = [new Vector3(-1f, -1f, -1f), new Vector3(-1f, -1f, -1f), new Vector3(-1f, -1f, -1f)];
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>A one-level variant of a toy at <paramref name="cell"/>, on the LOD0 origin InPieceMode uses.</summary>
    internal static BodyRecipe OneLevel(BodyRecipe r, string letter, float cell)
    {
        r.EnemyId += "." + letter;
        r.PieceLevels = letter;
        r.PieceCells = [cell];
        r.PieceOrigins = [new Vector3(-1f, -1f, -1f)];
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>bodies-all's set by bodies-all's rule (spec 10.3): both loader calls, then the fixtures.</summary>
    internal static IEnumerable<(string Id, EnemyDefinition Def)> EveryBody()
    {
        var (_, db) = Loaded.Value;
        return db.Enemies.Select(kv => (kv.Key, kv.Value))
                 .Concat(BodyFixtures.Fixtures.Append(BodyFixtures.HoardKeeper).Select(d => ("fixture." + d.EnemyId, d)))
                 .OrderBy(e => e.Item1, StringComparer.Ordinal);
    }

    /// <summary>Every token the fidelity switches can write (recipe and part level): none may appear on an enemy.</summary>
    internal static readonly string[] Tokens =
        ["|RingMax=", "|RingSnap=", "|CreaseDeg=", "|BlobMax=", "|SlabMax=", "|PieceLevels=", "Lods:", "ThetaT:", "|SharpDeg="];
}

/// <summary>
/// T94, LEVEL MASKS AND ONE-LEVEL VARIANTS (PEOPLE_AND_GEAR_BUILD_SPEC D175, 5.12.1, fact 168, fact 169; task F2c).
///
/// Before revision 4 a piece had one content at every level (fact 168), so a module's depth ladder, a cut narrower than
/// a level's cell and T51's mutation could not be built, and the blob and slab ring caps were literals no finer level
/// could lift (fact 169). What these cases pin:
///   * a DETAIL part with <c>lods: [h, 0]</c> (a toy rivet row) is meshed at LOD-H and LOD0 with a typed vertex delta, and
///     at LOD1 and LOD2 it is absent: the mesh is byte-equal to the same piece without it (ARivetRowIsMeshedOnlyAtItsLevels);
///   * a subtract masked out of LOD1 leaves LOD1 (and LOD2) byte-equal to the uncut piece, and cuts at LOD0 and LOD-H
///     (AMaskedSubtractLeavesItsLevelsUncut);
///   * a one-level variant (<c>PieceLevels</c> "h" or "v") meshes one level, at its one cell on its one origin, and refuses
///     every other lod and every malformed pairing (AOneLevelVariantMeshesOneLevel, MalformedSwitchesAreRefused);
///   * <c>BlobMax</c> and <c>SlabMax</c> lift their caps on the recipe that sets them and nowhere else, and neither is a
///     creature-config key (TheCapsLiftOnlyWhereSet);
///   * each switch is appended to the canonical text only when set, and no enemy's text carries any of them
///     (EachSwitchReachesTheTextOnlyWhenSet, NoEnemyCarriesAFidelityToken);
///   * the mask's two JSON spellings normalise to one canonical mask, and its letters are Game1.Core's (LodsParse).
///
/// Mutations that turn this file red (task F2c's records, each run and restored): DetailAt ignoring the mask
/// (ARivetRowIsMeshedOnlyAtItsLevels); BuildField keeping a masked subtract (AMaskedSubtractLeavesItsLevelsUncut); the
/// blob cap read from anywhere but the recipe, a constant 48 standing for a config copy (TheCapsLiftOnlyWhereSet).
/// </summary>
public class LevelMaskTests
{
    private readonly ITestOutputHelper _out;

    public LevelMaskTests(ITestOutputHelper output) => _out = output;

    private static BodyConfig Cfg => ToyBodies.Cfg;
    private static ParallelOptions Par => ToyBodies.Par;

    private const string Plate =
        """{"id":"plate","kind":"slab","swatch":"body","rides":"root","fuse":"mass","center":[0,0,0],"half":[0.2,0.03,0.15],"bevel":0.005}""";

    /// <summary>Rivet i of a row of five, 0.02 clear of the plate's top (so none is culled into the mass), meshed at h and 0.</summary>
    private static string Rivet(int i)
        => $$"""{"id":"rivet.{{i}}","kind":"blob","swatch":"body","rides":"root","fuse":"detail","center":[{{-0.12 + 0.06 * i}},0.06,0],"radii":[0.01,0.01,0.01],"lods":["h","0"]}""";

    private const string Cut =
        """{"id":"slot","kind":"slab","swatch":"body","rides":"root","op":"subtract","join":{"part":"plate","k":0.004},"center":[0,0.03,0],"half":[0.05,0.02,0.008],"bevel":0.002,"lods":"h0"}""";

    private static BodyArrays Mesh(BodyRecipe r, int lod) => BodyMesher.Build(r, Cfg, lod, Par);

    [Fact]
    public void MaskLettersAreCores()
    {
        Assert.Equal(GearGrammar.MaskLetters, BodyRules.LevelLetters);
        foreach (var level in Enum.GetValues<GearGrammar.DetailLevel>())
            Assert.Contains(GearGrammar.MaskLetter(level), BodyRules.LevelLetters);
    }

    [Fact]
    public void LodsParse()
    {
        Assert.Equal("h0", ToyBodies.Part(Rivet(0)).Lods);
        Assert.Equal("h0", ToyBodies.Part(Rivet(0).Replace("[\"h\",\"0\"]", "[\"0\",\"h\"]")).Lods);
        Assert.Equal("h0", ToyBodies.Part(Rivet(0).Replace("[\"h\",\"0\"]", "\"0h\"")).Lods);
        Assert.Null(ToyBodies.Part(Plate).Lods);
        foreach (var bad in new[] { "[\"x\"]", "\"hh\"", "[]", "\"\"", "[\"h0\"]", "3" })
            Assert.ThrowsAny<FormatException>(() => ToyBodies.Part(Rivet(0).Replace("[\"h\",\"0\"]", bad)));
    }

    [Fact]
    public void ARivetRowIsMeshedOnlyAtItsLevels()
    {
        var parts = new[] { Plate }.Concat(Enumerable.Range(0, 5).Select(Rivet)).ToArray();
        var with = ToyBodies.InPieceMode(ToyBodies.Recipe("toy.rivets", parts), 0.02f, 0.045f, 0.1f);
        var without = ToyBodies.InPieceMode(ToyBodies.Recipe("toy.rivets", Plate), 0.02f, 0.045f, 0.1f);

        // A rivet is a blob of radius 0.01: at LOD0's cell 0.02 its longitudes are round(2 pi 0.01 / (1.6 x 0.02)) = 2,
        // clamped up to 8, so 4 latitudes, (4 - 1) x 8 + 2 = 26 vertices, none culled (it stands clear of the plate).
        // At LOD-H's 0.01 the count is round(3.9) = 4, still clamped to 8: 26 again. Five rivets: 130 at both levels.
        const int RowVertices = 130;
        var d0 = Mesh(with, 0).Positions.Length - Mesh(without, 0).Positions.Length;
        var hWith = ToyBodies.OneLevel(ToyBodies.Recipe("toy.rivets", parts), "h", 0.01f);
        var hWithout = ToyBodies.OneLevel(ToyBodies.Recipe("toy.rivets", Plate), "h", 0.01f);
        var dh = Mesh(hWith, 0).Positions.Length - Mesh(hWithout, 0).Positions.Length;
        _out.WriteLine($"rivet row: +{d0} vertices at LOD0, +{dh} at LOD-H");
        Assert.Equal(RowVertices, d0);
        Assert.Equal(RowVertices, dh);
        for (var lod = 1; lod <= 2; lod++)
        {
            var a = Mesh(with, lod);
            var b = Mesh(without, lod);
            Assert.True(a.ComputeHash() == b.ComputeHash(),
                $"LOD{lod}: a rivet row masked to h and 0 changed the mesh ({a.Positions.Length} against {b.Positions.Length} vertices)");
        }
    }

    [Fact]
    public void AMaskedSubtractLeavesItsLevelsUncut()
    {
        var cut = ToyBodies.InPieceMode(ToyBodies.Recipe("toy.slot", Plate, Cut), 0.02f, 0.045f, 0.1f);
        var uncut = ToyBodies.InPieceMode(ToyBodies.Recipe("toy.slot", Plate), 0.02f, 0.045f, 0.1f);
        for (var lod = 1; lod <= 2; lod++)
            Assert.True(Mesh(cut, lod).ComputeHash() == Mesh(uncut, lod).ComputeHash(),
                $"LOD{lod}: a slot masked to h and 0 still cut the plate");
        Assert.NotEqual(Mesh(uncut, 0).ComputeHash(), Mesh(cut, 0).ComputeHash());
        var hCut = ToyBodies.OneLevel(ToyBodies.Recipe("toy.slot", Plate, Cut), "h", 0.01f);
        var hUncut = ToyBodies.OneLevel(ToyBodies.Recipe("toy.slot", Plate), "h", 0.01f);
        Assert.NotEqual(Mesh(hUncut, 0).ComputeHash(), Mesh(hCut, 0).ComputeHash());

        // The report names what the field held: the slot is a MASS part at LOD0 and not at LOD1.
        BodyMesher.Build(cut, Cfg, 0, Par, out var r0);
        BodyMesher.Build(cut, Cfg, 1, Par, out var r1);
        Assert.Contains("slot", r0.MassPartIds);
        Assert.DoesNotContain("slot", r1.MassPartIds);
    }

    [Fact]
    public void AOneLevelVariantMeshesOneLevel()
    {
        var h = ToyBodies.OneLevel(ToyBodies.Recipe("toy.one", Plate), "h", 0.01f);
        var a = BodyMesher.Build(h, Cfg, 0, Par, out var rep);
        Assert.Equal(0.01f, rep.Cell);
        Assert.Equal(new Vector3(-1f, -1f, -1f), rep.GridOrigin);
        Assert.True(a.Positions.Length > 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => BodyMesher.Build(h, Cfg, 1, Par));
        Assert.Throws<ArgumentOutOfRangeException>(() => BodyMesher.Build(h, Cfg, 2, Par));
        Assert.EndsWith("|PieceLevels=\"h\"", h.CanonicalText());
        // A one-level variant draws no creature budget notice: its budget is the people gates' (spec 13.1).
        Assert.DoesNotContain(a.Stats.Notices, s => s.Contains("over its budget", StringComparison.Ordinal));
    }

    [Fact]
    public void MalformedSwitchesAreRefused()
    {
        BodyRecipe Toy() => ToyBodies.InPieceMode(ToyBodies.Recipe("toy.bad", Plate), 0.02f, 0.045f, 0.1f);
        void Refused(Action<BodyRecipe> set, string why)
        {
            var r = Toy();
            set(r);
            var e = Assert.Throws<InvalidOperationException>(() => BodyMesher.Build(r, Cfg, 0, Par));
            _out.WriteLine($"{why}: {e.Message}");
        }
        Refused(r => r.PieceLevels = "h", "one level with three cells");
        Refused(r => { r.PieceLevels = "h"; r.PieceCells = [0.01f]; }, "one cell with three origins");
        Refused(r => { r.PieceLevels = "0"; r.PieceCells = [0.01f]; r.PieceOrigins = null; }, "a one-level LOD0");
        Refused(r => { r.PieceLevels = "h"; r.PieceCells = null; r.PieceOrigins = null; }, "a level with no cell");
        Refused(r => r.BlobMax = 7, "a blob cap under 8");
        Refused(r => r.SlabMax = 2, "a slab cap under 3");
        Refused(r => r.RingMax = 4, "a ring cap under the floor");
        Refused(r => r.RingSnap = 0, "a zero snap");
        Refused(r => r.CreaseDeg = 0f, "a zero crease");
        Refused(r => r.CreaseDeg = 180f, "a 180-degree crease");
        Refused(r => r.Parts = r.Parts.Select(p => p with { Lods = "0h" }).ToArray(), "a mask out of order");
        Refused(r => r.Parts = r.Parts.Select(p => p with { Lods = "x" }).ToArray(), "a mask letter that is no level");
    }

    [Fact]
    public void TheCapsLiftOnlyWhereSet()
    {
        // No creature-config key: a cap in BodyConfig would lift every body at once (fact 169, D175).
        foreach (var name in new[] { "BlobMax", "SlabMax", "RingSnap", "CreaseDeg", "PieceLevels", "RingMax" })
            Assert.Null(typeof(BodyConfig.MesherBlock).GetMember(name, BindingFlags.Public | BindingFlags.Instance).FirstOrDefault());

        // A blob of radius 0.2 and a cube of half 0.2, DETAIL, at cell 0.0196 (edge 0.03136): the blob asks
        // round(2 pi 0.2 / 0.03136) = 40 longitudes and the slab round(2 x 0.3464 / 0.03136) = 22 subdivisions.
        //   capped (24, 10):   blob 24 lon, 12 lat: 11 x 24 + 2 = 266;  slab n 10: 6 x 10^2 + 2 = 602;   868
        //   lifted (48, 20):   blob 40 lon, 20 lat: 19 x 40 + 2 = 762;  slab n 20: 6 x 20^2 + 2 = 2402;  3164
        const string Ball = """{"id":"ball","kind":"blob","swatch":"body","rides":"root","fuse":"detail","center":[-0.5,0,0],"radii":[0.2,0.2,0.2]}""";
        const string Cube = """{"id":"cube","kind":"slab","swatch":"body","rides":"root","fuse":"detail","center":[0.5,0,0],"half":[0.2,0.2,0.2],"bevel":0.02}""";
        var lod0 = ToyBodies.InPieceMode(ToyBodies.Recipe("toy.caps", Ball, Cube), 0.0196f, 0.045f, 0.1f);
        var h = ToyBodies.OneLevel(ToyBodies.Recipe("toy.caps", Ball, Cube), "h", 0.0196f);
        h.BlobMax = 48;
        h.SlabMax = 20;
        h.Hash = h.ComputeHash();
        var n0 = Mesh(lod0, 0).Positions.Length;
        var nh = Mesh(h, 0).Positions.Length;
        _out.WriteLine($"caps: {n0} vertices at the literal caps, {nh} lifted");
        Assert.Equal(868, n0);
        Assert.Equal(3164, nh);
    }

    [Fact]
    public void EachSwitchReachesTheTextOnlyWhenSet()
    {
        var r = ToyBodies.InPieceMode(ToyBodies.Recipe("toy.text", Plate), 0.02f, 0.045f, 0.1f);
        var plain = r.CanonicalText();
        var plainHash = r.ComputeHash();
        void One(Action<BodyRecipe> set, Action<BodyRecipe> unset, string token)
        {
            set(r);
            Assert.Equal(plain + token, r.CanonicalText());
            Assert.NotEqual(plainHash, r.ComputeHash());
            unset(r);
            Assert.Equal(plain, r.CanonicalText());
        }
        One(x => x.RingMax = 44, x => x.RingMax = null, "|RingMax=44");
        One(x => x.RingSnap = 4, x => x.RingSnap = null, "|RingSnap=4");
        One(x => x.CreaseDeg = 35f, x => x.CreaseDeg = null, "|CreaseDeg=35");
        One(x => x.BlobMax = 48, x => x.BlobMax = null, "|BlobMax=48");
        One(x => x.SlabMax = 20, x => x.SlabMax = null, "|SlabMax=20");
        One(x => x.PieceLevels = "v", x => x.PieceLevels = null, "|PieceLevels=\"v\"");

        // The part-level fields: a key of the part's object only when set.
        var parts = r.Parts;
        r.Parts = parts.Select(p => p with { Lods = "h0" }).ToArray();
        Assert.Contains("Lods:\"h0\"", r.CanonicalText());
        r.Parts = parts;
        Assert.Equal(plain, r.CanonicalText());
        Assert.Equal(plainHash, r.ComputeHash());
    }

    [Fact]
    public void NoEnemyCarriesAFidelityToken()
    {
        var n = 0;
        foreach (var (id, def) in ToyBodies.EveryBody())
        {
            var r = BodyResolver.Resolve(def, Cfg, Env.Rows);
            var text = r.CanonicalText();
            foreach (var t in ToyBodies.Tokens) Assert.DoesNotContain(t, text);
            Assert.Null(r.PieceLevels);
            Assert.Null(r.SharpDeg);
            Assert.All(r.Parts, p => Assert.Null(p.Lods));
            Assert.All(r.Parts.OfType<LoftDef>(), l => Assert.Null(l.ThetaT));
            Assert.EndsWith("|MesherVersion=1", text);
            Assert.Equal(BodyRecipe.Fnv1a64(text), r.Hash);
            n++;
        }
        Assert.True(n >= 35, $"bodies-all's W0 count is 35; only {n} enumerated");
        Assert.Equal(1, BodyMesher.MesherVersion);
        Assert.Equal(1, BodyMesher.LayoutVersion);
    }
}
