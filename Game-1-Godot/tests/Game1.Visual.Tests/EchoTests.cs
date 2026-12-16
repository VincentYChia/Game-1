using Game1.Godot;
using Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// ECHO is the operator that lifts a flat gesture into a 3D structure, and its failure mode is
/// invisible-by-addition. A ring and a beam are plane-symmetric, so a copy rotated by 180 degrees
/// lands exactly on the original. A gesture written as "3 copies at 60 degrees" that later picks up
/// an echo bonus draws 4 or 5 rings resolving into 3 planes with one or two of them DOUBLED - and
/// because the material is additive, a doubled ring is brighter than its neighbours, so the cage
/// reads as broken symmetry rather than as symmetry. Nobody files a bug for that; they just think
/// the effect looks cheap.
/// </summary>
public class EchoTests
{
    public static TheoryData<int> Counts()
    {
        var d = new TheoryData<int>();
        for (var n = 2; n <= EchoOp.MaxCopies; n++) d.Add(n);
        return d;
    }

    /// <summary>A ring stood upright, so that echoing about Y actually moves it - a GROUND ring
    /// rotated about Y maps onto itself and would make any separation claim vacuous.</summary>
    private static VisualSpec StandingRing(int count) => new()
    {
        Gen = GenKind.Circle, Size = 1f, TiltDeg = 90f, Colour = "arcane",
        EchoCount = count, EchoAxis = Vector3.Up, EchoEven = true,
    };

    /// <summary>
    /// EVEN MODE PRODUCES NO COINCIDENT COPIES, at every count up to the operator's own cap. n
    /// copies spread over the body's 180-degree period can never repeat inside it, whatever the
    /// count turns out to be - which is the whole reason the step is derived from the count instead
    /// of being authored beside it.
    /// </summary>
    [Theory]
    [MemberData(nameof(Counts))]
    public void EvenEchoNeverPlacesTwoCopiesOnTheSamePlane(int count)
    {
        Env.Require();
        var built = Assembler.Build(StandingRing(count), out _);
        Assert.Equal(count, built.Curves.Count);

        for (var i = 0; i < built.Curves.Count; i++)
            for (var j = i + 1; j < built.Curves.Count; j++)
            {
                var apart = Geometry.Apartness(built.Curves[i], built.Curves[j]);
                Assert.True(apart > 0.05f,
                    $"echo copies {i} and {j} of {count} are the same ring ({apart:0.0000} apart on a unit " +
                    "radius): additive material will draw that plane at double brightness and the cage " +
                    "will read as broken symmetry");
            }
    }

    /// <summary>
    /// The step is derived from the count the operator will HONOUR, not the count that was asked
    /// for. Deriving it from an unclamped 20 and then drawing 12 copies would leave the assembly a
    /// third of a turn short of the symmetry it claims - the sentence and the geometry disagreeing
    /// about what was drawn.
    /// </summary>
    [Fact]
    public void AnOverLargeCountClampsAndStillFillsItsSpanEvenly()
    {
        Env.Require();
        var spec = StandingRing(20);
        var built = Assembler.Build(spec, out _);

        Assert.Equal(EchoOp.MaxCopies, built.Curves.Count);
        Assert.Equal(spec.EchoSpanDeg / EchoOp.MaxCopies, spec.EchoStepFor(EchoOp.MaxCopies));

        for (var i = 0; i < built.Curves.Count; i++)
            for (var j = i + 1; j < built.Curves.Count; j++)
                Assert.True(Geometry.Apartness(built.Curves[i], built.Curves[j]) > 0.05f,
                    $"clamped copies {i} and {j} coincide");
    }

    /// <summary>
    /// The failure this mode exists to prevent, demonstrated on the OLD behaviour so the test does
    /// not merely restate today's arithmetic: a fixed 60-degree step with 4 copies puts copy 3 back
    /// on copy 0, because 180 degrees is the rotational period of a plane-symmetric body.
    /// </summary>
    [Fact]
    public void AFixedStepIsExactlyWhereTheDoubledRingCameFrom()
    {
        Env.Require();
        var fixedStep = StandingRing(4);
        fixedStep.EchoEven = false;
        fixedStep.EchoStepDeg = 60f;
        var built = Assembler.Build(fixedStep, out _);

        Assert.Equal(4, built.Curves.Count);
        Assert.True(Geometry.Apartness(built.Curves[0], built.Curves[3]) < 0.01f,
            "copy 3 no longer lands on copy 0 at a fixed 60-degree step; if the operator changed, the " +
            "even-mode tests above are guarding a defect that no longer exists in that form");

        // And the same count in even mode does not.
        var even = Assembler.Build(StandingRing(4), out _);
        Assert.True(Geometry.Apartness(even.Curves[0], even.Curves[3]) > 0.05f);
    }

    /// <summary>
    /// Echo copies must stay in exact lockstep in TIME as well as in space - phase is the only thing
    /// that separates them, and it has to be the authored step times the copy index, or a stagger
    /// authored as a third of a second arrives as something else.
    /// </summary>
    [Fact]
    public void EveryCopyCarriesItsOwnIndexAndPhase()
    {
        Env.Require();
        var spec = StandingRing(6);
        spec.EchoTimeStep = 0.25f;
        var built = Assembler.Build(spec, out _);

        for (var i = 0; i < built.Curves.Count; i++)
        {
            Assert.Equal(i, built.Curves[i].EchoIndex);
            Assert.True(Mathf.Abs(built.Curves[i].Phase - i * 0.25f) < 1e-5f,
                $"copy {i} carries phase {built.Curves[i].Phase}, not {i * 0.25f}");
        }
    }
}
