using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE NON-ENEMY ENTRY (PEOPLE_AND_GEAR_BUILD_SPEC 5.1, D26, section 11.3 ResolveRowTests; task W1a).
///
/// A person's base body is a species row that no enemy owns: BodyConfig.ParseSpeciesRow parses it against the
/// loaded config with the loader's own strictness, and BodyResolver.ResolveRow injects it into the species route.
/// What these cases pin:
///   * injection IS the species route: a shipped species row, re-parsed from its own file and injected, resolves
///     to exactly the canonical text the loaded row gives through Resolve for the same definition, and under any
///     other id to the same body (bones, parts, sockets, plan, size) with only the id-seeded values moved;
///   * nothing leaks into the loaded config: cfg.Species keeps its count, its keys and its very row objects;
///   * a bad row is a visible MISS, never a plausible body: an unknown plan (which a whole-file load would leave
///     to the resolver) and a missing required key both come back with InvalidReason and one notice;
///   * cfg.ParsePart parses a part as a species row's part list does, and refuses what the loader refuses
///     (a subtract with no join, fact 71) by throwing, as PatchPart does.
///
/// Mutations that turn this file red (section 11: a test that cannot fail is not counted): ignore the injected
/// row in Run (var row = (SpeciesRow?)null) - InjectedRowIsTheSpeciesRouteUnderAnyId fails, because an id that
/// is no species row then routes by category; drop the unknown-plan check from Loader.ParseOneSpecies -
/// AnUnknownPlanIsInvalidAndMisses fails; have ParseOneSpecies write the row into _cfg.Species -
/// NothingIsAddedToTheLoadedConfig fails.
/// </summary>
public class ResolveRowTests
{
    private readonly ITestOutputHelper _out;

    public ResolveRowTests(ITestOutputHelper output) => _out = output;

    private static readonly Lazy<BodyConfig> Loaded = new(() =>
    {
        var (cfg, warning, _) = BodyConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"creature-bodies config did not load: {warning}");
        return cfg!;
    });

    /// <summary>Every shipped species row as its file holds it, by id: the creature-species-*.json glob the
    /// loader reads (BodyConfig.Loader.Run), read here independently so the copy is the file's, not the loader's.</summary>
    private static readonly Lazy<SortedDictionary<string, (string File, JsonObject Row)>> ShippedRows = new(() =>
    {
        var dir = Path.Combine(Env.Root, "Definitions.JSON");
        var rows = new SortedDictionary<string, (string, JsonObject)>(StringComparer.Ordinal);
        foreach (var path in Directory.GetFiles(dir, "creature-species-*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            foreach (var (id, node) in root["species"]!.AsObject())
                rows[id] = (Path.GetFileName(path), node!.AsObject());
        }
        Assert.True(rows.Count > 0, $"no creature-species rows under {dir}");
        return rows;
    });

    /// <summary>A deep copy, so a case that edits the JSON can never reach another case's row.</summary>
    private static JsonObject CopyOf(string id) => (JsonObject)ShippedRows.Value[id].Row.DeepClone();

    [Fact]
    public void EveryShippedRowInjectedResolvesExactlyAsTheLoadedRow()
    {
        var cfg = Loaded.Value;
        var resolved = 0;
        foreach (var (id, (file, _)) in ShippedRows.Value)
        {
            var notices = new List<string>();
            var row = cfg.ParseSpeciesRow(CopyOf(id), id, file, notices);
            Assert.True(row.InvalidReason is null, $"{id}: the loaded config holds this row valid, the one-row parse says: {row.InvalidReason}");
            Assert.Equal(cfg.Species[id].InvalidReason, row.InvalidReason);

            // The same definition on both sides (the stand-in, under the species id), so the ONLY difference is
            // where the row came from: cfg.Species through Resolve, or the injected copy through ResolveRow.
            var viaLookup = BodyResolver.Resolve(BodyResolver.StandIn(id), cfg, Env.Rows);
            var viaInjection = BodyResolver.ResolveRow(id, row, cfg, Env.Rows);
            Assert.Equal(viaLookup.IsMiss, viaInjection.IsMiss);
            Assert.Equal(viaLookup.MissReason, viaInjection.MissReason);
            Assert.Equal(viaLookup.CanonicalText(), viaInjection.CanonicalText());
            Assert.Equal(viaLookup.Hash, viaInjection.Hash);
            if (!viaInjection.IsMiss)
            {
                Assert.Equal("species", viaInjection.Route);
                resolved++;
            }
            else _out.WriteLine($"{id}: MISS as a humanoid stand-in on both routes ({viaInjection.MissReason})");
        }
        _out.WriteLine($"{resolved} of {ShippedRows.Value.Count} shipped rows resolve to a body as a humanoid stand-in");
        // A comparison of two MISS bodies proves little, so most rows must actually build.
        Assert.True(resolved * 2 > ShippedRows.Value.Count, $"only {resolved} of {ShippedRows.Value.Count} rows resolved to a body");
    }

    [Fact]
    public void InjectedRowIsTheSpeciesRouteUnderAnyId()
    {
        // "apart from the id": an id that names no species row and no enemy still takes route 1 with the injected
        // row, and builds the same body; only what the id seeds differs (see the comparison below).
        var cfg = Loaded.Value;
        foreach (var id in new[] { "golem_stone", "void_archon", "wolf_grey" })
        {
            var row = cfg.ParseSpeciesRow(CopyOf(id), id, ShippedRows.Value[id].File, new List<string>());
            var other = "people.test." + id;
            Assert.False(cfg.Species.ContainsKey(other));
            var expect = BodyResolver.Resolve(BodyResolver.StandIn(id), cfg, Env.Rows);
            var got = BodyResolver.ResolveRow(other, row, cfg, Env.Rows);
            Assert.False(got.IsMiss, got.MissReason);
            Assert.Equal("species", got.Route);
            Assert.Equal(other, got.EnemyId);
            Assert.Contains(got.Provenance, p => p.StartsWith($"route species (row {other}", StringComparison.Ordinal));
            Assert.NotEqual(expect.CanonicalText(), got.CanonicalText());
            Assert.Equal(expect.Palette.Keys.OrderBy(k => k, StringComparer.Ordinal), got.Palette.Keys.OrderBy(k => k, StringComparer.Ordinal));
            // Everything the id does NOT seed, through the one canonical writer: the resolver's rule is that every
            // seed is a StableSeed keyed by the body id (BodyResolver's header), so the id moves the per-part
            // PieceHash and whatever a generator scatters (its parts carry a Group); the bones, the authored parts,
            // the palette (route 1 takes no hue jitter), the sockets, the sizes, the plan and the verbs must not move.
            Assert.Equal(Unseeded(expect).CanonicalText(), Unseeded(got).CanonicalText());
        }
    }

    /// <summary>The recipe less everything its id seeds (see InjectedRowIsTheSpeciesRouteUnderAnyId).</summary>
    private static BodyRecipe Unseeded(BodyRecipe r) => new()
    {
        Plan = r.Plan, Stance = r.Stance, Units = r.Units, Unit = r.Unit, VisualSize = r.VisualSize,
        HurtboxRadius = r.HurtboxRadius, Tier = r.Tier, Category = r.Category, BodySwatch = r.BodySwatch,
        Bones = r.Bones, Sockets = r.Sockets, Palette = r.Palette, Gait = r.Gait, Idle = r.Idle, Death = r.Death, Rim = r.Rim,
        TierGlow = r.TierGlow, Archetype = r.Archetype, Symmetric = r.Symmetric, JoinGroups = r.JoinGroups,
        Parts = r.Parts.Where(p => p.Group.Length == 0).Select(p => p with { PieceHash = 0f }).ToArray(),
    };

    [Fact]
    public void TheStandInIsAHumanoidOfTierOne()
    {
        // D26: visual size 1.0 and hurtbox 0.4, the sizes the kit's numbers are authored against (spec 3.1).
        var def = BodyResolver.StandIn("people.base.standard.round");
        Assert.Equal("humanoid", def.Category);
        Assert.Equal(1, def.Tier);
        Assert.Equal("", def.Name);
        Assert.Equal("people", def.Behavior);
        Assert.Empty(def.Tags);
        Assert.Equal("", def.Narrative);
        Assert.Empty(def.SpecialAbilities);
        Assert.Empty(def.Ai.SpecialAbilities);
        Assert.Equal(1.0, def.VisualSize);
        Assert.Equal(0.4, def.HurtboxRadius);
        Assert.Equal(CategorySource.Code, def.CategorySource);
    }

    [Fact]
    public void NothingIsAddedToTheLoadedConfig()
    {
        var cfg = Loaded.Value;
        var before = cfg.Species.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        var reasons = cfg.Species.ToDictionary(kv => kv.Key, kv => kv.Value.InvalidReason, StringComparer.Ordinal);
        var plans = cfg.Plans.Count;

        var good = cfg.ParseSpeciesRow(CopyOf("golem_stone"), "people.test.count", "test", new List<string>());
        BodyResolver.ResolveRow("people.test.count", good, cfg, Env.Rows);
        var bad = CopyOf("golem_stone");
        bad["plan"] = "no_such_plan";
        BodyResolver.ResolveRow("people.test.bad", cfg.ParseSpeciesRow(bad, "people.test.bad", "test", new List<string>()), cfg, Env.Rows);

        Assert.Equal(before.Count, cfg.Species.Count);
        Assert.False(cfg.Species.ContainsKey("people.test.count"));
        Assert.False(cfg.Species.ContainsKey("people.test.bad"));
        foreach (var (id, row) in before)
        {
            Assert.Same(row, cfg.Species[id]);
            Assert.Equal(reasons[id], cfg.Species[id].InvalidReason);
        }
        Assert.Equal(plans, cfg.Plans.Count);
    }

    [Fact]
    public void AnUnknownPlanIsInvalidAndMisses()
    {
        var cfg = Loaded.Value;
        var json = CopyOf("void_archon");
        json["plan"] = "no_such_plan";
        var notices = new List<string>();
        var row = cfg.ParseSpeciesRow(json, "people.test.unknown_plan", "test", notices);
        Assert.NotNull(row.InvalidReason);
        Assert.Contains("no_such_plan", row.InvalidReason);
        // Mark's wording, once: the people row is reported like every other invalid row.
        Assert.Single(notices, n => n == $"[body] invalid species people.test.unknown_plan: {row.InvalidReason}");

        var r = BodyResolver.ResolveRow("people.test.unknown_plan", row, cfg, Env.Rows);
        Assert.True(r.IsMiss);
        Assert.Equal(row.InvalidReason, r.MissReason);
        Assert.Equal("people.test.unknown_plan", r.EnemyId);
    }

    [Fact]
    public void AMissingRequiredKeyIsInvalidAndMisses()
    {
        var cfg = Loaded.Value;
        var json = CopyOf("golem_stone");
        Assert.True(json.Remove("bodySwatch"));
        var row = cfg.ParseSpeciesRow(json, "people.test.no_swatch", "test", new List<string>());
        Assert.NotNull(row.InvalidReason);
        Assert.Contains("bodySwatch", row.InvalidReason);
        Assert.True(BodyResolver.ResolveRow("people.test.no_swatch", row, cfg, Env.Rows).IsMiss);
    }

    [Fact]
    public void AnUnknownKeyIsANoticeAndTheRowStaysValid()
    {
        // The loader's notice severity (an untaken key is a notice naming its path), not an invalid row.
        var cfg = Loaded.Value;
        var json = CopyOf("golem_stone");
        json["colour"] = "teal";
        var notices = new List<string>();
        var row = cfg.ParseSpeciesRow(json, "people.test.extra", "test", notices);
        Assert.Null(row.InvalidReason);
        Assert.Contains("[body] unknown key 'colour' in species people.test.extra", notices);
        Assert.Equal("test", row.SourceFile);
    }

    [Fact]
    public void ParsePartReadsAPartAndRefusesACutWithNoJoin()
    {
        var cfg = Loaded.Value;
        var notices = new List<string>();
        var blob = JsonNode.Parse("""{ "id": "test.knob", "kind": "blob", "swatch": "body", "rides": "head.0", "center": [0, 0.1, 0], "radii": [0.05, 0.05, 0.05] }""")!.AsObject();
        var part = cfg.ParsePart(blob, "people.test.parts[test.knob]", notices);
        var b = Assert.IsType<BodyConfig.BlobSpec>(part);
        Assert.Equal("test.knob", b.Id);
        Assert.Equal("body", b.Swatch);

        // Fact 71: a subtract part must name the part it carves. Refused by throwing, as PatchPart refuses.
        var cut = JsonNode.Parse("""{ "id": "test.cut", "kind": "blob", "swatch": "body", "rides": "head.0", "op": "subtract", "center": [0, 0.1, 0], "radii": [0.05, 0.05, 0.05] }""")!.AsObject();
        var ex = Assert.Throws<FormatException>(() => cfg.ParsePart(cut, "people.test.parts[test.cut]", new List<string>()));
        Assert.Contains("join", ex.Message);

        // No kind at all: a part that silently is not there would draw a piece with a hole.
        var none = JsonNode.Parse("""{ "id": "test.none", "swatch": "body" }""")!.AsObject();
        Assert.Throws<FormatException>(() => cfg.ParsePart(none, "people.test.parts[test.none]", new List<string>()));
    }
}
