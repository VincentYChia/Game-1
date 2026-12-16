using Game1.Godot;
using Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// The assembler is where a spec tree becomes geometry, and where three separate promises are kept
/// or quietly broken: that the caps bound echo-times-recursion no matter what a spec asks for, that
/// the same spec draws the same thing on every cast, and that the whole tree scales as ONE object.
/// The last of those was false in shipped code - the recursion started at 1.0 while only the root's
/// size had been pre-multiplied by the radius, so a tile-wide nova wore seven-centimetre motes and
/// the ornament channel died exactly where the spectacle should have peaked.
/// </summary>
public class AssemblerTests
{
    /// <summary>A deliberately unreasonable spec: echo at the cap, bound at every depth the
    /// assembler allows, each child echoing again. Nothing shipped is this greedy; that is the
    /// point, because the caps are what make "nothing shipped is this greedy" not need to be true.</summary>
    private static VisualSpec Greedy() => new()
    {
        Gen = GenKind.Circle, Size = 1.4f, TiltDeg = 90f, Colour = "fire",
        EchoCount = EchoOp.MaxCopies, EchoAxis = Vector3.Up, EchoEven = true,
        Binds =
        {
            new BindSpec
            {
                Mode = BindMode.Along, Anchor = "RIM", Count = 8, Scale = 0.3f, Seed = 11,
                Child = new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1f, Colour = "fire",
                    EchoCount = 6, EchoAxis = Vector3.Right, EchoEven = true,
                    Binds =
                    {
                        new BindSpec
                        {
                            Mode = BindMode.Along, Anchor = "RIM", Count = 6, Scale = 0.3f, Seed = 12,
                            Child = new VisualSpec
                            {
                                Gen = GenKind.Circle, Size = 1f, Colour = "fire", EchoCount = 4,
                                Binds = { new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = 4,
                                                         Scale = 0.3f, Seed = 13 } },
                            },
                        },
                    },
                },
            },
        },
    };

    /// <summary>
    /// THE CAPS HOLD. Echo times recursion is geometric, so the only thing standing between a
    /// three-word spec and a frame-killing assembly is these four numbers. Degradation is by
    /// dropping the deepest sub-assembly, and it is COUNTED - a cap that silently ate half an
    /// effect would be indistinguishable from a grammar that never asked for it.
    /// </summary>
    [Fact]
    public void NoSpecCanExceedTheCapsHoweverDeepOrEchoed()
    {
        Env.Require();
        var built = Assembler.Build(Greedy(), out var stats, 2.5f);

        Assert.True(built.Curves.Count <= Assembler.MaxCurves,
            $"{built.Curves.Count} curves exceeds the cap of {Assembler.MaxCurves}");
        Assert.True(built.Points.Count <= Assembler.MaxPoints,
            $"{built.Points.Count} points exceeds the cap of {Assembler.MaxPoints}");
        Assert.True(built.Orbiters.Count <= Assembler.MaxOrbiters,
            $"{built.Orbiters.Count} orbiters exceeds the cap of {Assembler.MaxOrbiters}");
        Assert.True(built.Curves.All(c => c.Depth <= Assembler.MaxDepth),
            "geometry was produced below the depth cap");

        Assert.True(stats.Truncated > 0,
            "this spec did not reach any cap, so it proves nothing about them");
        Assert.Equal(built.Curves.Count, stats.Curves);
        Assert.Equal(built.Points.Count, stats.Points);
    }

    /// <summary>
    /// The orbiter cap has its own branch, and unlike the curve cap it rejects ONE decorator at a
    /// time rather than a whole sub-assembly, so a spec that asks for more live decorators than the
    /// budget allows must still come back inside it.
    /// </summary>
    [Fact]
    public void TheOrbiterCapHoldsToo()
    {
        Env.Require();
        var spec = new VisualSpec
        {
            Gen = GenKind.Circle, Size = 1.2f, TiltDeg = 90f, Colour = "ice",
            EchoCount = EchoOp.MaxCopies, EchoAxis = Vector3.Up, EchoEven = true,
            Binds = { new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = 20,
                                     Orbit = true, OrbitSpeed = 0.4f, Scale = 0.2f } },
        };

        var built = Assembler.Build(spec, out var stats);
        Assert.Equal(Assembler.MaxOrbiters, built.Orbiters.Count);
        Assert.True(stats.Truncated > 0, "the orbiter cap refused decorators without counting them");
        Assert.True(built.Orbiters.All(o => o.Path is not null), "an orbiter was left without a path to travel");
    }

    /// <summary>
    /// DETERMINISM. Spacing is a hash of (seed, bind index, sample index) and nothing else - no RNG,
    /// no clock, no static state - because a skill that spaced its motes differently on each cast
    /// would read as noise rather than as craft. Fingerprinted exactly, not approximately: "close
    /// enough" would hide a drift that a frame-to-frame comparison shows up as crawling.
    /// </summary>
    [Fact]
    public void TheSameSpecBuildsByteIdenticalGeometryTwice()
    {
        Env.Require();
        var a = Assembler.Build(Greedy(), out _, 2.5f);
        var b = Assembler.Build(Greedy(), out _, 2.5f);
        Assert.Equal(Geometry.Fingerprint(a), Geometry.Fingerprint(b));
    }

    /// <summary>
    /// The seed is what breaks the 360/n grid - the single most recognisable "this was generated"
    /// tell - so two seeds must place their decorators differently, and each must place them the
    /// same way every time. A seed that changed nothing would leave every rim wearing motes at
    /// exactly equal spacing while looking, in the code, as though it did not.
    /// </summary>
    [Fact]
    public void TwoBindSeedsSpaceTheirDecoratorsDifferently()
    {
        Env.Require();
        Scaffold WithSeed(int seed) => Assembler.Build(new VisualSpec
        {
            Gen = GenKind.Circle, Size = 1.5f, Colour = "poison",
            Binds = { new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = 7, Scale = 0.2f, Seed = seed,
                                     Child = new VisualSpec { Gen = GenKind.Point, Colour = "poison" } } },
        }, out _);

        var one = Geometry.DecoratorPositions(WithSeed(4711));
        var two = Geometry.DecoratorPositions(WithSeed(90210));
        var same = Geometry.DecoratorPositions(WithSeed(4711));

        Assert.Equal(one.Count, two.Count);
        Assert.True(one.Count > 0, "no decorators were placed, so nothing about spacing is being measured");

        Assert.True(one.Zip(same).All(pair => pair.First.DistanceTo(pair.Second) < 1e-6f),
            "the same seed placed its decorators somewhere else the second time");
        Assert.True(one.Zip(two).Any(pair => pair.First.DistanceTo(pair.Second) > 1e-3f),
            "two different seeds produced the same placement: the jitter is not reading the seed and every " +
            "rim in the game is still wearing a mechanical 360/n grid");
    }

    /// <summary>
    /// The jitter must break the grid without destroying it. Perfectly even spacing is the tell; a
    /// scatter is litter. So the gaps between consecutive decorators must vary, and stay within a
    /// modest band of the even spacing they perturb.
    /// </summary>
    [Fact]
    public void TheJitterBreaksTheGridWithoutDissolvingIt()
    {
        Env.Require();
        var built = Assembler.Build(new VisualSpec
        {
            Gen = GenKind.Circle, Size = 1.5f, Colour = "poison",
            Binds = { new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = 9, Scale = 0.2f, Seed = 8081,
                                     Child = new VisualSpec { Gen = GenKind.Point, Colour = "poison" } } },
        }, out _);

        var pts = Geometry.DecoratorPositions(built);
        var gaps = new List<float>();
        for (var i = 1; i < pts.Count; i++) gaps.Add(pts[i - 1].DistanceTo(pts[i]));

        var min = gaps.Min();
        var max = gaps.Max();
        Assert.True(max - min > 1e-4f, "every gap is identical: this is the 360/n grid the seed exists to break");
        Assert.True(max < min * 2f,
            $"gaps range from {min:0.000} to {max:0.000}: the jitter has stopped reading as a ring");
    }

    /// <summary>
    /// ROOT SCALE SCALES THE WHOLE TREE. Doubling it must double the extent of EVERY depth, not just
    /// the root's - the defect was that ornament stopped growing with the effect, so the deepest
    /// children are the ones the claim has to be checked on. Measured per depth, because a root-only
    /// scaling would still double the assembly's overall extent and pass a sloppier test.
    /// </summary>
    [Fact]
    public void DoublingTheRootScaleDoublesEveryDepth()
    {
        Env.Require();
        var single = Assembler.Build(Greedy(), out _, 1f);
        var doubled = Assembler.Build(Greedy(), out _, 2f);

        var depths = Geometry.DepthsPresent(single).ToList();
        Assert.True(depths.Count >= 3, $"only depths [{string.Join(',', depths)}] were built; this proves nothing about ornament");
        Assert.Equal(depths, Geometry.DepthsPresent(doubled).ToList());

        foreach (var d in depths)
        {
            var a = Geometry.ExtentAtDepth(single, d);
            var b = Geometry.ExtentAtDepth(doubled, d);
            Assert.True(a > 0f, $"depth {d} has no extent to measure");
            Assert.True(Mathf.Abs(b / a - 2f) < 0.01f,
                $"depth {d} grew by {b / a:0.000}x when the root scale doubled: the tree is not scaling as one object");
        }
    }

    /// <summary>
    /// Point radii and orbiter sizes are part of the same object and must scale with it. A mote
    /// whose position moved outward while its own radius stayed put is the same defect wearing a
    /// different hat.
    /// </summary>
    [Fact]
    public void DecoratorSizesScaleWithTheRootToo()
    {
        Env.Require();
        var spec = new VisualSpec
        {
            Gen = GenKind.Circle, Size = 1.2f, Colour = "holy",
            Binds =
            {
                new BindSpec { Mode = BindMode.At, Anchor = "CENTER", Scale = 0.5f,
                               Child = new VisualSpec { Gen = GenKind.Point, Size = 1f, Colour = "holy" } },
                new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = 3, Scale = 0.25f,
                               Orbit = true, OrbitSpeed = 0.3f },
            },
        };

        var single = Assembler.Build(spec, out _, 1f);
        var doubled = Assembler.Build(spec, out _, 2f);

        var rSingle = single.Points.Single(p => p.Depth == 1).Radius;
        var rDoubled = doubled.Points.Single(p => p.Depth == 1).Radius;
        Assert.True(Mathf.Abs(rDoubled / rSingle - 2f) < 0.01f,
            $"a bound point's radius grew by {rDoubled / rSingle:0.000}x, not 2x");

        var oSingle = single.Orbiters[0].Size;
        var oDoubled = doubled.Orbiters[0].Size;
        Assert.True(Mathf.Abs(oDoubled / oSingle - 2f) < 0.01f,
            $"an orbiter's size grew by {oDoubled / oSingle:0.000}x, not 2x");
    }

    /// <summary>
    /// Stroke width follows depth so that a hairline root and a blob of a mote both read as drawn
    /// lines. It is deliberately SUB-linear, so this pins the ordering and the bounds rather than
    /// the curve: a child's stroke below its parent's, everything inside the clamp.
    /// </summary>
    [Fact]
    public void StrokeNarrowsWithDepthAndStaysInsideItsClamp()
    {
        Env.Require();
        var built = Assembler.Build(Greedy(), out var stats, 2.5f);

        Assert.Equal(built.Curves.Count, stats.Stroke.Count);
        foreach (var (_, w) in stats.Stroke)
            Assert.InRange(w, 0.25f, 4f);

        var byDepth = built.Curves.GroupBy(c => c.Depth)
            .ToDictionary(g => g.Key, g => g.Average(c => stats.Stroke[c]));
        foreach (var d in byDepth.Keys.OrderBy(k => k))
            if (byDepth.ContainsKey(d + 1))
                Assert.True(byDepth[d + 1] < byDepth[d],
                    $"depth {d + 1} draws a thicker stroke ({byDepth[d + 1]:0.000}) than depth {d} ({byDepth[d]:0.000})");
    }

    /// <summary>
    /// Every preset the tools ship builds cleanly and binds completely. They are the worked examples
    /// the grammar is explained with, so a preset that quietly lost a decorator would teach the
    /// wrong lesson to the next person who copies one.
    /// </summary>
    [Theory]
    [InlineData("atom")]
    [InlineData("flower")]
    [InlineData("helix")]
    [InlineData("curved-beam")]
    [InlineData("fractal-ring")]
    public void EveryShippedPresetBindsCompletely(string which)
    {
        Env.Require();
        var spec = which switch
        {
            "atom" => Presets.Atom(),
            "flower" => Presets.Flower(),
            "helix" => Presets.Helix(),
            "curved-beam" => Presets.CurvedBeam(),
            _ => Presets.FractalRing(),
        };

        // Nothing here can reach the unbound branch - GD.PushWarning would kill the host - so the
        // claim is made where it is safe to make it: on the anchor names the generators publish.
        Anchors.AssertAllBindsResolve(spec, $"preset '{which}'");

        var built = Assembler.Build(spec, out var stats, 1.5f);
        Assert.Equal(0, stats.Unbound);
        Assert.True(built.Curves.Count + built.Points.Count > 0, $"preset '{which}' drew nothing at all");
        Assert.True(built.Curves.Count <= Assembler.MaxCurves);
    }
}
