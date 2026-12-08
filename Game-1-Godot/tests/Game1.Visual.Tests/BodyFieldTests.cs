using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE BODY FIELD AND THE HOST VOCABULARY (VISUAL_ASSET_SYSTEM 2.4; fold-in row VS2, PLAN row F2), held to the built
/// geometry. Every body root publishes its roles, landmarks, sockets and host words from what it built, and an
/// attachment by host word lands ON the drawn surface: each landing is checked against the part's own signed distance
/// (BodyGeometry.Bake's Shape, the mesher's function), never against the publisher's own arithmetic. A body without the
/// host says "no host". The people root's landmarks are the retired builder tables' values to the bit (so no seat, point
/// or child moves), and the derived host word <c>encloses</c> picks exactly the closed limb tubes of the heavy figure,
/// never the cuirass (request AR3-1).
///
/// Every case counts what it checked, so a field that published nothing turns red rather than passing empty.
/// </summary>
public class BodyFieldTests
{
    private readonly ITestOutputHelper _out;

    public BodyFieldTests(ITestOutputHelper output) => _out = output;

    /// <summary>The shipped host vocabulary and root maps (visual-designs.json <c>hosts</c>).</summary>
    private static readonly Lazy<HostMap> Map = new(() =>
    {
        var map = HostMap.Load(Env.Root);
        Assert.True(map.Errors.Count == 0, string.Join("\n", map.Errors));
        return map;
    });

    /// <summary>The five peoples of the shipped kit.</summary>
    private static IReadOnlyList<string> Peoples => PeopleShipped.Catalog.Value.Races.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    private static GearLayersConfig Cfg => LayeredBench.Toy.Config;

    private static AssetField.PeopleField People(string race)
        => AssetField.PeopleField.Of(PeopleShipped.Kit.Value, new LayerBody(race, "standard", RaceTree.HeadsOf(PeopleShipped.Catalog.Value, race)[0]), Cfg, Map.Value);

    /// <summary>The surface tolerance: the bisection's 48 halvings put the point far inside this; the float distance
    /// function's own rounding is the floor.</summary>
    private const float OnSurface = 2e-4f;

    // ---- the vocabulary -----------------------------------------------------------------------------------------

    [Fact]
    public void TheShippedMapDeclaresFingerAndEnclosesAndBothRoots()
    {
        var map = Map.Value;
        Assert.Contains("finger", map.Words);
        Assert.Contains("encloses", map.Words);
        Assert.Equal(new[] { "body", "person" }, map.Roots.ToArray());
        // The people root names the words VS1b gave it by region, and takes finger (and every creature word) by role.
        foreach (var w in new[] { "shoulder", "hem", "collar", "cuff", "brow" })
            Assert.True(map.RulesFor(AssetField.PeopleField.Root, w).All(r => r.Region is not null), $"{w} is not a region word of the people root");
        Assert.True(map.RulesFor(AssetField.PeopleField.Root, "finger").Single().Cap == "distal");
        _out.WriteLine($"words {map.Words.Count}; body maps {map.MappedWords("body").Count}; person maps {map.MappedWords("person").Count}");
    }

    [Fact]
    public void AMistypedRuleIsALoadErrorNeverASilentWord()
    {
        var hosts = JsonNode.Parse("""
        { "tip": "free end", "brow": "the brow",
          "_roots": { "body": {
              "tip":  [ { "role": "tial", "s": [0.9, 1.0] } ],
              "brow": [ { "role": "head", "cap": "front", "reach": 3, "half": 20 } ],
              "beak": [ { "role": "head", "cap": "front", "half": 20 } ] },
            "person": { "extends": "bodyy" } } }
        """);
        var map = HostMap.Parse(hosts);
        foreach (var e in map.Errors) _out.WriteLine(e);
        Assert.Equal(4, map.Errors.Count);
        Assert.Contains(map.Errors, e => e.Contains("'tial'", StringComparison.Ordinal));
        Assert.Contains(map.Errors, e => e.Contains("unknown rule key 'reach'", StringComparison.Ordinal));
        Assert.Contains(map.Errors, e => e.Contains("'beak' is not a declared host word", StringComparison.Ordinal));
        Assert.Contains(map.Errors, e => e.Contains("extends 'bodyy'", StringComparison.Ordinal));
    }

    // ---- attachment by host word on every people ------------------------------------------------------------------

    /// <summary>
    /// F2's fixture attachment: by <c>finger</c> and by <c>brow</c>, on every people. A finger landing is on a hand (the
    /// blob at an arm's free end, on each side) and on its distal cap (it lies further along the arm's run than the
    /// hand's centre); a brow landing is on the head blob, in front of and above its centre; both are on the drawn
    /// surface at depth 0 and inside it at depth 0.5, by the part's own distance.
    /// </summary>
    [Fact]
    public void AFingerAndABrowAttachmentLandOnTheirHostOnEveryPeople()
    {
        var checkedN = 0;
        foreach (var race in Peoples)
        {
            var f = People(race);
            Assert.True(f.Notices.Count == 0, $"{race}: " + string.Join("\n", f.Notices));
            var notices = new List<string>();
            var fingers = f.Land("finger", 0.3, 0.25, 0, notices);
            var brows = f.Land("brow", 0.5, 0.5, 0, notices);
            Assert.Empty(notices);
            Assert.Equal(2, fingers.Count);
            Assert.Equal(new[] { "L", "R" }, fingers.Select(x => x.Side).OrderBy(s => s, StringComparer.Ordinal).ToArray());
            foreach (var x in fingers)
            {
                var hand = Assert.IsType<BlobDef>(f.Geo.Parts[x.Part]);
                Assert.Equal("arm", f.Body.RoleOf(x.Part));
                Assert.True(AssetField.PeopleField.EndPoints(f.Geo, x.Part).Any(), $"{race}: finger landed on {x.Part}, which is no hand (no arm's free end)");
                var d = f.Body.ShapeOf(x.Part).Distance(x.P);
                Assert.True(Math.Abs(d) < OnSurface, $"{race}: finger on {x.Part} is {d:0.######} off its surface");
                BodyGeometry.BoneSpline arm = f.Geo.Splines[f.Geo.BoneOf(x.Part)];
                var along = (x.P - hand.Center).Dot(arm.FrameAt(1).T.Normalized());
                Assert.True(along > 0, $"{race}: finger on {x.Part} is not on the hand's distal side ({along:0.####})");
                checkedN++;
            }
            Assert.NotEmpty(brows);
            foreach (var x in brows)
            {
                var head = Assert.IsType<BlobDef>(f.Geo.Parts[x.Part]);
                Assert.Equal("head", f.Body.RoleOf(x.Part));
                var d = f.Body.ShapeOf(x.Part).Distance(x.P);
                Assert.True(Math.Abs(d) < OnSurface, $"{race}: brow on {x.Part} is {d:0.######} off its surface");
                Assert.True(x.P.X > head.Center.X && x.P.Y > head.Center.Y - 0.02f, $"{race}: brow at {x.P} is not over the front of {x.Part} (centre {head.Center})");
                checkedN++;
            }
            // Depth is a fraction of the host's radius: half sunk is inside, by about half the radius.
            var sunk = f.Land("brow", 0.5, 0.5, 0.5, notices)[0];
            var ds = f.Body.ShapeOf(sunk.Part).Distance(sunk.P);
            Assert.True(ds < -0.2 * sunk.Radius, $"{race}: a half-sunk brow attachment is at distance {ds:0.####} (radius {sunk.Radius:0.####})");
            _out.WriteLine($"{race}: finger {string.Join(" ", fingers.Select(x => $"{x.Part}@{x.P}"))}; brow {string.Join(" ", brows.Select(x => $"{x.Part}@{x.P}"))}; half-sunk {ds:0.####}");
        }
        Assert.True(Peoples.Count == 5 && checkedN >= 15, $"only {Peoples.Count} peoples and {checkedN} landings were checked");
    }

    /// <summary>Every host word a people body publishes lands on the drawn surface of its host part, at the site's
    /// middle and at both of its ends.</summary>
    [Fact]
    public void EveryPeopleHostWordLandsOnItsSurface()
    {
        var n = 0;
        foreach (var race in Peoples)
        {
            var f = People(race);
            var words = f.HostWords(Map.Value);
            foreach (var w in words)
                foreach (var (u, v) in new[] { (0.5, 0.5), (0.0, 0.0), (1.0, 1.0) })
                {
                    var notices = new List<string>();
                    foreach (var x in f.Land(w, u, v, 0, notices))
                    {
                        var d = f.Body.ShapeOf(x.Part).Distance(x.P);
                        Assert.True(float.IsFinite(d) && Math.Abs(d) < OnSurface, $"{race}: {w} at ({u}, {v}) on {x.Part} is {d:0.######} off its surface");
                        n++;
                    }
                    Assert.Empty(notices);
                }
            _out.WriteLine($"{race}: {words.Count} host words: {string.Join(", ", words)}");
            Assert.Contains("finger", words);
            Assert.Contains("brow", words);
        }
        Assert.True(n >= 5 * 3 * 10, $"only {n} landings were checked");
    }

    /// <summary>"A body that lacks the host prints 'no host'": a people body has no <c>guard</c>; Planoman has no tail, so
    /// no <c>tip</c>; a creature with no arm has no <c>finger</c>. Each is one notice and no landing, never a default.</summary>
    [Fact]
    public void ABodyWithoutTheHostPrintsNoHost()
    {
        var planoman = People(KitCatalog.Planoman);
        foreach (var w in new[] { "guard", "tip" })
        {
            var notices = new List<string>();
            Assert.Empty(planoman.Land(w, 0.5, 0.5, 0, notices));
            var line = Assert.Single(notices);
            Assert.Contains($"no host '{w}'", line, StringComparison.Ordinal);
            _out.WriteLine(line);
        }
        var noArm = Plans().First(r => !r.Bones.Any(b => b.Role == BoneRole.Arm));
        var field = BodyField.Publish(noArm, Map.Value, "body");
        var cn = new List<string>();
        Assert.Empty(field.Land("finger", 0, 0, 0, cn));
        Assert.Contains("no host 'finger'", Assert.Single(cn), StringComparison.Ordinal);
        _out.WriteLine(cn[0]);
    }

    // ---- every plan ---------------------------------------------------------------------------------------------

    private static IEnumerable<BodyRecipe> Plans()
    {
        var (cfg, warning, _) = BodyConfig.Load(Env.Root);
        Assert.True(cfg is not null, warning);
        return BodyFixtures.Fixtures.Select(d => BodyResolver.Resolve(d, cfg, Env.Rows)).Where(r => !r.IsMiss);
    }

    /// <summary>Every body plan (spec 2.10's synthetic fixtures, resolved on the shipped data) publishes its roles and
    /// landmarks, and every host word it has lands on the drawn surface of a part of the role the word's rule names.</summary>
    [Fact]
    public void EveryPlanPublishesItsHostsOnItsSurface()
    {
        var bodies = 0;
        var landings = 0;
        var words = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var recipe in Plans())
        {
            var f = BodyField.Publish(recipe, Map.Value, "body");
            Assert.NotEmpty(f.Roles);
            Assert.Equal(recipe.Bones.Sum(b => b.Joints.Length + 2), f.Landmarks.Count);
            foreach (var (w, sites) in f.Hosts)
            {
                words.Add(w);
                foreach (var site in sites)
                {
                    var role = f.RoleOf(site.Part)!;
                    Assert.Contains(Map.Value.RulesFor("body", w), r => BodyField.RoleIs(role, r.Role!));
                    var x = f.LandOn(site, 0.5, 0.5, 0);
                    var d = f.ShapeOf(site.Part).Distance(x.P);
                    Assert.True(float.IsFinite(d) && Math.Abs(d) < OnSurface * Math.Max(1, (float)x.Radius * 10),
                                $"{recipe.EnemyId}: {w} on {site.Part} is {d:0.######} off its surface");
                    landings++;
                }
            }
            _out.WriteLine($"{recipe.EnemyId} ({recipe.Plan}): roles {string.Join(",", f.Roles.Keys)}; hosts {string.Join(",", f.Hosts.Keys)}; notices {f.Notices.Count}");
            bodies++;
        }
        _out.WriteLine($"{bodies} plans, {landings} landings, words seen: {string.Join(", ", words)}");
        Assert.True(bodies >= 10 && landings >= 50, $"only {bodies} plans and {landings} landings were checked");
        foreach (var w in new[] { "crown", "dorsal", "tip", "base" }) Assert.Contains(w, words);
    }

    /// <summary>
    /// One rule means the same place on both sides: an attachment at (u, v) on a left site is the mirror image (z to -z,
    /// the bodies' lateral axis) of the same (u, v) on the right site, on every people (the finger, a blob cap) and on
    /// every plan with sided sites (the creature cuffs, shoulders and fingers: loft bands and caps). Read on the outward
    /// normals, so a body whose two sides sit a hair apart in its pose still compares: a ring set 90 degrees round the
    /// right hand's cap must sit 90 degrees round the left hand's the mirrored way, not on its opposite flank.
    /// </summary>
    [Fact]
    public void ALeftAttachmentIsTheMirrorOfTheRight()
    {
        static Vector3 Mirror(Vector3 p) => new(p.X, p.Y, -p.Z);
        static double Deg(Vector3 a, Vector3 b) => Mathf.RadToDeg(MathF.Acos(Math.Clamp(a.Normalized().Dot(b.Normalized()), -1f, 1f)));
        var pairs = 0;
        var worst = 0.0;
        void Compare(string body, string word, HostLanding r, HostLanding l)
        {
            var d = Deg(l.N, Mirror(r.N));
            worst = Math.Max(worst, d);
            Assert.True(d < 5, $"{body}: {word} on {l.Part} at (0.5, 0.25) has its normal {d:0.0} degrees off the mirror of {r.Part}'s");
            pairs++;
        }
        foreach (var race in Peoples)
        {
            var f = People(race);
            var notices = new List<string>();
            var landed = f.Land("finger", 0.5, 0.25, 0, notices);
            Compare(race, "finger", landed.Single(x => x.Side == "R"), landed.Single(x => x.Side == "L"));
        }
        foreach (var recipe in Plans())
        {
            var f = BodyField.Publish(recipe, Map.Value, "body");
            foreach (var (w, sites) in f.Hosts)
            {
                var rs = sites.Where(s => s.Side == "R").ToList();
                var ls = sites.Where(s => s.Side == "L").ToList();
                if (rs.Count != ls.Count) continue;
                for (var k = 0; k < rs.Count; k++)
                    Compare(recipe.EnemyId, w, f.LandOn(rs[k], 0.5, 0.25, 0), f.LandOn(ls[k], 0.5, 0.25, 0));
            }
        }
        _out.WriteLine($"{pairs} mirrored pairs; the worst normal is {worst:0.00} degrees off its mirror");
        Assert.True(pairs >= 10, $"only {pairs} mirrored pairs were checked");
    }

    // ---- the people landmarks: the retired tables to the bit -----------------------------------------------------

    /// <summary>
    /// The people root's landmarks are the values of the two retired builder tables (AssetField.LandmarkTable and
    /// LayerBuilder.LandmarkSeat), exactly, on every people: the head points from the head regions' middles, the crown,
    /// CENTRE-FRONT and CENTRE-BACK from the region table, the declared layout as it was typed. And neither table is
    /// left in builder code (VAS 2.4 item 5).
    /// </summary>
    [Fact]
    public void TheLandmarksAreTheRetiredTablesToTheBit()
    {
        var retired = new Dictionary<string, (string, double, double)>(StringComparer.Ordinal)
        {
            ["crown"] = ("head", 1, 0), ["brow"] = ("head", 0.010, 0), ["eyeline"] = ("head", -0.040, 0),
            ["temple.R"] = ("head", 0.010, 90), ["temple.L"] = ("head", 0.010, 270), ["occiput"] = ("head", -0.035, 180),
            ["cheek.R"] = ("head", -0.055, 85), ["cheek.L"] = ("head", -0.055, 275), ["sternum"] = ("torso", 0.70, 0),
            ["NECKLINE"] = ("torso", 0.96, 0), ["SHOULDER-RIDGE.R"] = ("torso", 0.95, 70), ["SHOULDER-RIDGE.L"] = ("torso", 0.95, 290),
            ["CENTRE-BACK"] = ("torso", 0.55, 180), ["CENTRE-FRONT"] = ("torso", 0.55, 0), ["EDGE"] = ("torso", 0.08, 0),
        };
        foreach (var race in Peoples)
        {
            var lm = People(race).Landmarks;
            foreach (var (name, want) in retired)
            {
                Assert.True(lm.TryGetValue(name, out var got), $"{race}: the field publishes no {name}");
                Assert.Equal(want, got);
            }
            Assert.Equal(retired["NECKLINE"], AssetField.PeopleField.PathSeat("NECKLINE", Cfg, People(race).Geo));
            Assert.Equal(retired["EDGE"], AssetField.PeopleField.PathSeat("trim.belt:edge.lower", Cfg, People(race).Geo));
        }
        var scripts = Path.Combine(BodyTestGates.GodotRoot, "scripts", "people");
        Assert.DoesNotContain("LandmarkSeat", File.ReadAllText(Path.Combine(scripts, "LayerBuilder.cs")), StringComparison.Ordinal);
        Assert.DoesNotContain("LandmarkTable", File.ReadAllText(Path.Combine(scripts, "AssetField.cs")), StringComparison.Ordinal);
    }

    // ---- encloses (request AR3-1) ----------------------------------------------------------------------------------

    private static readonly string[] Tubes = ["rigid.rerebrace", "rigid.bracer", "rigid.cuisse", "rigid.greave"];

    /// <summary>
    /// <c>encloses: limb</c> matches exactly the closed limb tubes of the heavy figure (the rerebraces, bracers, cuisses
    /// and greaves, each side, as each tier wears them) at every tier: not the cuirass, which encloses the torso, and not
    /// the cap over the shoulder joint (the shoulder cop) or the lame stacks hung from another asset (the shoulder lames,
    /// the fauld), which T56 counts as enclosing. Read on what the composer placed (each layer's compiled coverage and
    /// row), through the body field's roles.
    /// </summary>
    [Fact]
    public void EnclosesLimbIsExactlyTheClosedLimbTubes()
    {
        var f = People(LayeredBench.Body.Race);
        var tubes = 0;
        var seen = new SortedSet<string>(StringComparer.Ordinal);
        for (var tier = 1; tier <= 4; tier++)
        {
            var rigid = LayeredBench.HeavyLook(tier).Layers.Where(l => l.Stratum == "rigid").ToList();
            var limb = rigid.Where(l => f.Encloses(l).Contains(BodyField.LimbGroup)).Select(l => l.AssetId).OrderBy(a => a, StringComparer.Ordinal).ToList();
            var want = rigid.Select(l => l.AssetId).Where(a => Tubes.Any(t => a.StartsWith(t + ".", StringComparison.Ordinal))).OrderBy(a => a, StringComparer.Ordinal).ToList();
            _out.WriteLine($"T{tier}: rigid {rigid.Count}; encloses limb: {string.Join(", ", limb)}");
            foreach (var l in rigid) _out.WriteLine($"   {l.AssetId} ({l.Kind}): encloses [{string.Join(",", f.Encloses(l))}]; by coverage alone [{string.Join(",", f.Encloses(l.Cover))}]");
            Assert.True(want.Count >= 6 && want.Count % 2 == 0, $"T{tier}: the heavy figure wears {want.Count} closed limb tubes");
            Assert.Equal(want, limb);
            tubes += want.Count;
            seen.UnionWith(want);
            var cuirass = Assert.Single(rigid, l => l.AssetId == "rigid.cuirass");
            Assert.Equal(new[] { AssetField.PeopleField.TorsoGroup }, f.Encloses(cuirass).ToArray());
        }
        // Every one of the four tube archetypes is read on both sides at some tier (the heavy figure's rerebraces come at
        // T3), and every tier read some.
        Assert.True(seen.Count == 8, $"only these tubes were read over the four tiers: {string.Join(", ", seen)}");
        Assert.True(tubes >= 4 * 6, $"only {tubes} tubes were read over the four tiers");
    }

    /// <summary>A tube archetype no row names (a full-round shin guard on the right leg, written only as coverage)
    /// encloses a limb by the same reading, and a half-round front plate on the same span does not.</summary>
    [Fact]
    public void ANewTubeArchetypeEnclosesALimbByItsCoverageAlone()
    {
        var f = People(LayeredBench.Body.Race);
        var tube = LayerCoverage.Compile(["part:leg.R:0.62-0.78"], Cfg, out var e1);
        var plate = LayerCoverage.Compile(["part:leg.R:0.62-0.78@-45..45"], Cfg, out var e2);
        Assert.Empty(e1);
        Assert.Empty(e2);
        Assert.Equal(new[] { BodyField.LimbGroup }, f.Encloses(tube).ToArray());
        Assert.Empty(f.Encloses(plate));
    }

    /// <summary>The reflected handle on Core's internal <c>LayeredComposer.EnclosesLimb(IReadOnlyList&lt;CoverCell&gt;,
    /// GearLayersConfig?)</c> (request F2-1(b)'s required agreement test; Core grants no InternalsVisibleTo, so it is
    /// reached the way <c>EnvelopeTests.CoreLooks</c> reaches every other Core-internal step this suite needs, never a
    /// second copy of the rule). <c>EnclosesLimb</c> and the <c>HostMatches</c> that calls it are declared in
    /// <c>LayeredComposer</c> (the file <c>StrataPlacer.cs</c> also carries the unrelated <c>StrataPlacer</c> class
    /// (closes line 1214) and part of the <c>GearLayers</c> partial class (closes line 1337) before
    /// <c>LayeredComposer</c> opens at line 1380; the routing notes that call this "StrataPlacer.HostMatches" name the
    /// FILE, not the C# class).</summary>
    private static readonly Lazy<System.Reflection.MethodInfo> CoreEnclosesLimb = new(() =>
    {
        var t = typeof(LayerInstance).Assembly.GetType("Game1.Core.Looks.LayeredComposer", throwOnError: true)!;
        return t.GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .SingleOrDefault(m => m.Name == "EnclosesLimb" && m.GetParameters().Length == 2)
            ?? throw new InvalidOperationException("Game1.Core.Looks.LayeredComposer.EnclosesLimb(IReadOnlyList<CoverCell>, GearLayersConfig?) is gone; F2-1(b)'s agreement test has nothing to compare");
    });

    private static bool CoreEncloses(IReadOnlyList<CoverCell> cover) => (bool)CoreEnclosesLimb.Value.Invoke(null, new object?[] { cover, Cfg })!;

    /// <summary>
    /// Request F2-1(b) (2026-11-28 orchestrator routing, quoted in full): "port the <c>encloses</c> reading to
    /// <c>StrataPlacer.HostMatches</c> ... Add a test that the Core reading and <c>AssetField.PeopleField.Encloses</c>
    /// agree on every rigid layer of the heavy figure at T1-T4." This is that test, using
    /// <see cref="EnclosesLimbIsExactlyTheClosedLimbTubes"/>'s own ground truth (the four shipped tube archetypes, by
    /// name, never the cuirass) as what "agree" is checked against, on every rigid layer the heavy figure actually wears
    /// at each tier - not only the four named tubes, so a layer F2-1(b) did not anticipate (a cop, a lame stack, the
    /// cuirass itself) is covered too.
    ///
    /// The two implementations are NOT textually identical in their cap-vs-tube exclusion: the engine
    /// (<c>AssetField.EnclosedGroups</c>) excludes a part when the COVERAGE holds a separate blob riding the SAME BONE as
    /// that part (a shoulder cop's deltoid-ball companion over the joint, read on a different cover-cell Part than the
    /// loft it rides); Core's <c>EnclosesLimb</c> excludes a part only when that SAME part's own cover cells include a
    /// blob cell (Core's <c>CoverCell</c> carries no bone, so it cannot ask "rides the same bone" at all). This test
    /// proves the two readings coincide on every rigid layer of the shipped heavy figure despite that difference, rather
    /// than assuming it from <c>EnclosesLimb</c>'s own doc comment ("mirrored here so the two readings can never drift").
    /// A future archetype whose blob companion sits on a DIFFERENT cover-cell part than the loft it rides (the engine's
    /// rule would exclude it as a cap, Core's would not) is exactly the drift this test exists to catch; none of the
    /// shipped archetypes does that today, which is the fact under test, not an assumption.
    /// </summary>
    [Fact]
    public void CoreEnclosesLimbAgreesWithThePeopleFieldOnTheHeavyFigure()
    {
        var f = People(LayeredBench.Body.Race);
        var compared = 0;
        var agreeingTubes = 0;
        for (var tier = 1; tier <= 4; tier++)
        {
            var rigid = LayeredBench.HeavyLook(tier).Layers.Where(l => l.Stratum == "rigid").ToList();
            foreach (var l in rigid)
            {
                var engine = f.Encloses(l.Cover).Contains(BodyField.LimbGroup);
                var core = CoreEncloses(l.Cover);
                Assert.True(engine == core, $"T{tier} {l.AssetId}: engine encloses-limb reads {engine}, Core's EnclosesLimb reads {core}");
                if (Tubes.Any(t => l.AssetId.StartsWith(t + ".", StringComparison.Ordinal))) { Assert.True(engine); agreeingTubes++; }
                compared++;
            }
            // The torso case too: Core never reads a cuirass as a limb, exactly as the engine does not.
            var cuirass = Assert.Single(rigid, l => l.AssetId == "rigid.cuirass");
            Assert.False(CoreEncloses(cuirass.Cover));
        }
        Assert.True(compared >= 4 * 6, $"only {compared} rigid layers were compared over the four tiers");
        Assert.True(agreeingTubes >= 4 * 6, $"only {agreeingTubes} of the four tube archetypes agreed as limb-enclosing over the four tiers");
    }
}
