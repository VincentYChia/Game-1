using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// PEOPLE_RACE, THE ONE PARSER (PEOPLE_AND_GEAR_BUILD_SPEC 3.6 revision 3, 5.5, 5.10, D93; RV3R-29; task S5): unset is
/// null; a race the kit holds is that race; "mix" draws a race per look seed through RaceTree.ForPreview; anything else
/// ("elf", a race the kit has not got, a race it refused) is null with one warning. Plus the two pure helpers the engine
/// half reads: <see cref="PeopleRace.RacesOf"/> (what the prewarm warms) and <see cref="PeopleRace.Wings"/> (a race's
/// wings for one look: the spread table, the rest yield on each blade's root only).
///
/// THE KIT. The parser validates against the kit (only the kit can tell a race from a typo), and the shipped kit holds
/// Planoman alone until S7b, so these cases run on S1a's toy-race fixture with a third race, "versyn", added as an empty
/// delta (and, where a case needs it, a refused block). The weights are re-split to sum to 1 (planoman 0.6, toy 0.2,
/// versyn 0.2), so "mix" has three races to land on.
///
/// MUTATIONS SEEN RED (S5's records, w13/appendixA/S5.md): the parser accepting any word (`IsDrawable` returning true):
/// <see cref="AnUnknownWordIsUnsetWithOneWarning"/> and <see cref="ARaceTheKitLacksOrRefusedIsUnset"/> red; "mix" read
/// as Planoman: <see cref="MixDrawsARacePerSeedThroughForPreview"/> red; the rest yield given to every wing joint:
/// <see cref="TheRestYieldTurnsOnlyEachBladesRoot"/> red; the value not trimmed: <see cref="UnsetIsNull"/>,
/// <see cref="ARaceIsThatRace"/> and <see cref="MixDrawsARacePerSeedThroughForPreview"/> red.
/// </summary>
public sealed class PeopleRaceTests
{
    private const string Versyn = "versyn";
    private const string Toy = "toy";

    /// <summary>The toy-race kit with an empty-delta "versyn" and the weights re-split; <paramref name="edit"/> may change
    /// the JSON further before the parse.</summary>
    private static KitCatalog Kit(Action<JsonObject>? edit = null)
    {
        var json = JsonNode.Parse(File.ReadAllText(RaceBaseTests.CoreFixture("humanoid-kit-races.json")))!.AsObject();
        var races = json["races"]!.AsObject();
        races["planoman"]!["weight"] = 0.6;
        races[Toy]!["weight"] = 0.2;
        races[Versyn] = JsonNode.Parse("""
            { "weight": 0.2, "stature": 1.62, "gearScale": 1.00, "restSplayAddDeg": 0, "nameFeature": [] }
            """);
        edit?.Invoke(json);
        return KitCatalog.Parse(json.ToJsonString());
    }

    private static readonly Lazy<KitCatalog> Three = new(() => Kit());

    [Fact]
    public void TheFixtureHoldsThreeDrawableRaces()
    {
        // The precondition every case below leans on: were the added block refused, "versyn" would be a typo and the
        // cases would be measuring the wrong thing.
        var kit = Three.Value;
        foreach (var race in new[] { "planoman", Toy, Versyn })
        {
            Assert.True(kit.Races.ContainsKey(race), $"the fixture kit lost race '{race}'");
            Assert.Null(kit.Races[race].InvalidReason);
        }
    }

    [Fact]
    public void UnsetIsNull()
    {
        foreach (var env in new[] { null, "", "   ", "\t" })
        {
            var s = PeopleRace.Parse(env, Three.Value);
            Assert.Null(s.Mode);
            Assert.Null(s.Warning);
            Assert.Empty(PeopleRace.RacesOf(s.Mode, Three.Value));
            Assert.Null(PeopleRace.RaceFor("guard:0", s.Mode, Three.Value));
        }
    }

    [Fact]
    public void ARaceIsThatRace()
    {
        foreach (var env in new[] { "versyn", " Versyn ", "VERSYN" })
        {
            var s = PeopleRace.Parse(env, Three.Value);
            Assert.Equal(Versyn, s.Mode);
            Assert.Null(s.Warning);
        }
        // Every seed is that race: a race mode is not a draw.
        for (var i = 0; i < 64; i++)
            Assert.Equal(Versyn, PeopleRace.RaceFor($"villager:{i}", Versyn, Three.Value));
        Assert.Equal(new[] { Versyn }, PeopleRace.RacesOf(Versyn, Three.Value));
        // Planoman is a race too (G is the Planoman): naming it is allowed and draws what unset draws.
        Assert.Equal("planoman", PeopleRace.Parse("planoman", Three.Value).Mode);
    }

    [Fact]
    public void MixDrawsARacePerSeedThroughForPreview()
    {
        var kit = Three.Value;
        var s = PeopleRace.Parse(" Mix ", kit);
        Assert.Equal(PeopleRace.Mix, s.Mode);
        Assert.Null(s.Warning);

        const int n = 4000;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < n; i++)
        {
            var seed = $"settlement:{i}";
            var race = PeopleRace.RaceFor(seed, s.Mode, kit);
            Assert.NotNull(race);
            // Through ForPreview (the one draw, D93) and a pure function of the seed: the same race on every call.
            Assert.Equal(RaceTree.ForPreview(seed, PeopleRace.Mix, kit), race);
            Assert.Equal(race, PeopleRace.RaceFor(seed, s.Mode, kit));
            counts[race!] = counts.GetValueOrDefault(race!) + 1;
        }
        // A race per seed, by the weights: every race of the kit lands, each near its share (4000 draws: one standard
        // deviation of a 0.2 share is 0.0063, so 0.03 is a loose bound that a draw ignoring the weights still fails).
        Assert.Equal(new[] { "planoman", Toy, Versyn }, counts.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (race, w) in new[] { ("planoman", 0.6), (Toy, 0.2), (Versyn, 0.2) })
            Assert.True(Math.Abs(counts[race] / (double)n - w) < 0.03,
                        $"mix drew {race} {counts[race]} times in {n}, a share of {counts[race] / (double)n:0.000} against its weight {w}");
        // What the prewarm warms under mix: every drawable race of positive weight, in the kit's order.
        Assert.Equal(kit.Races.Keys.Where(k => k is "planoman" or Toy or Versyn), PeopleRace.RacesOf(PeopleRace.Mix, kit));
    }

    [Fact]
    public void AnUnknownWordIsUnsetWithOneWarning()
    {
        var s = PeopleRace.Parse("elf", Three.Value);
        Assert.Null(s.Mode);
        Assert.NotNull(s.Warning);
        // One line, naming the word and the races that exist, ASCII (it is printed to the console).
        Assert.DoesNotContain('\n', s.Warning!);
        Assert.Contains("'elf'", s.Warning!);
        Assert.Contains(Versyn, s.Warning!);
        Assert.All(s.Warning!, c => Assert.True(c < 128, $"non-ASCII character U+{(int)c:X4} in the warning"));
        Assert.Null(PeopleRace.RaceFor("guard:0", s.Mode, Three.Value));
        Assert.Empty(PeopleRace.RacesOf(s.Mode, Three.Value));
    }

    [Fact]
    public void ARaceTheKitLacksOrRefusedIsUnset()
    {
        // The kit decides: the toy kit without the added block has no "versyn" (the shipped kit's state until S7b), so
        // the word is a typo there; a block the kit refused is not drawable either (its composition would throw or draw a
        // body nobody validated).
        var bare = KitCatalog.Parse(JsonNode.Parse(File.ReadAllText(RaceBaseTests.CoreFixture("humanoid-kit-races.json")))!.ToJsonString());
        Assert.False(bare.Races.ContainsKey(Versyn));
        var lacked = PeopleRace.Parse(Versyn, bare);
        Assert.Null(lacked.Mode);
        Assert.NotNull(lacked.Warning);

        var refusedKit = Kit(json => json["races"]!["broken"] = JsonNode.Parse("""{ "weight": "heavy" }"""));
        Assert.True(refusedKit.Races.TryGetValue("broken", out var broken) && broken.InvalidReason is not null,
                    "the fixture's broken race block was not refused, so this case measures nothing");
        var refused = PeopleRace.Parse("broken", refusedKit);
        Assert.Null(refused.Mode);
        Assert.NotNull(refused.Warning);
        // ...and mix never lands on it.
        Assert.DoesNotContain("broken", PeopleRace.RacesOf(PeopleRace.Mix, refusedKit));
    }

    [Fact]
    public void NoKitReadsEveryValueAsUnsetQuietly()
    {
        // The people configs failed to load: their loader has said so once (D54); a second line here would repeat it.
        foreach (var env in new[] { Versyn, "mix", "elf" })
        {
            var s = PeopleRace.Parse(env, null);
            Assert.Null(s.Mode);
            Assert.Null(s.Warning);
        }
    }

    [Fact]
    public void TheRestYieldTurnsOnlyEachBladesRoot()
    {
        var kit = Three.Value;
        var spread = RaceTree.WingsFor(kit, Toy);
        Assert.NotEmpty(spread);
        var wings = PeopleRace.Wings(kit, Toy, 8f, 6f);
        // Every joint of the race's spread table, with its spread and holdParent as written.
        Assert.Equal(spread.Keys.OrderBy(k => k, StringComparer.Ordinal), wings.Joints.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (joint, s) in spread)
        {
            var w = wings.Joints[joint];
            Assert.Equal((float)s.OutDeg, w.SpreadOutDeg);
            Assert.Equal((float)s.BackDeg, w.SpreadBackDeg);
            Assert.Equal(s.HoldParent, w.HoldParent);
        }
        // The yield turns the blade's root (wing.X.0) aside; the blade's second joint rides it, and the tail keeps its
        // body-space angles (holdParent), so both rest at the bind.
        Assert.Equal((8f, 6f), (wings.Joints["wing.X.0"].RestOutDeg, wings.Joints["wing.X.0"].RestBackDeg));
        Assert.Equal((0f, 0f), (wings.Joints["wing.X.1"].RestOutDeg, wings.Joints["wing.X.1"].RestBackDeg));
        Assert.True(wings.Joints["wingtail.X.0"].HoldParent);
        Assert.Equal((0f, 0f), (wings.Joints["wingtail.X.0"].RestOutDeg, wings.Joints["wingtail.X.0"].RestBackDeg));
        // No yield: every joint rests at the bind.
        Assert.All(PeopleRace.Wings(kit, Toy, 0f, 0f).Joints.Values, w => Assert.Equal((0f, 0f), (w.RestOutDeg, w.RestBackDeg)));
    }

    [Fact]
    public void AWinglessRaceHasNoWings()
    {
        // Planoman and the empty-delta race have no spread table: the shared None, whatever the yield, so their solver
        // resolves nothing (and a wingless body poses exactly as before revision 3, S2's WinglessRigIsUnchanged).
        Assert.Same(PeopleWings.None, PeopleRace.Wings(Three.Value, "planoman", 8f, 6f));
        Assert.Same(PeopleWings.None, PeopleRace.Wings(Three.Value, Versyn, 0f, 0f));
    }
}
