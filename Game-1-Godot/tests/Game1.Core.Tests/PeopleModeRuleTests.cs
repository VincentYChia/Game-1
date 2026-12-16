using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// PeopleModeRule (people spec D61, section 11.3): mesh only for PEOPLE_MODE=mesh with the configs available;
/// an unknown value is capsule plus one warning; mesh with the configs unavailable is capsule, and its name
/// says so.
///
/// WHY THIS IS WORTH A TEST FILE. Every mesh-mode consumer (the swing ribbon, the camera's capture and FOV,
/// the bodies, the inventory preview) reads the effective mode, and the parity trace prints its name in the
/// header that every Appendix B cell is judged by. A rule that answered "mesh" for a refused request would
/// leave a broken kit capturing the mouse with no body to show, under a header claiming mesh.
///
/// MUTATIONS THAT TURN THIS RED (each run once at W0a, seen red, reverted; the records hold the lines):
///   - `var enabled = requested;` (dropping `&amp;&amp; available`) fails MeshAskedButUnavailableIsCapsule.
///   - deriving the name from `requested` instead of `enabled` fails the same test on its Name assertion.
///   - dropping the warning (or emitting it for "capsule" or a blank value) fails UnknownValueIsCapsuleWithOneWarning
///     or UnsetBlankAndCapsuleAreCapsuleWithNoWarning.
/// </summary>
public class PeopleModeRuleTests
{
    [Fact]
    public void MeshOnlyWhenAskedAndAvailable()
    {
        var r = PeopleModeRule.Resolve("mesh", available: true);
        Assert.True(r.Requested);
        Assert.True(r.Enabled);
        Assert.Equal("mesh", r.Name);
        Assert.Null(r.Warning);
    }

    /// <summary>The forced fallback (D61): the request stands, the mode does not, and the name the trace header
    /// prints is the mode that ran. No warning from the rule: the configs' loader prints the one D54 allows.</summary>
    [Fact]
    public void MeshAskedButUnavailableIsCapsule()
    {
        var r = PeopleModeRule.Resolve("mesh", available: false);
        Assert.True(r.Requested);
        Assert.False(r.Enabled);
        Assert.Equal("capsule", r.Name);
        Assert.Null(r.Warning);
    }

    /// <summary>Unset is capsule to the rule (the holder substitutes its own default before calling, so W5g's
    /// flip never touches this), and so are a blank value and the word itself. Availability cannot turn
    /// capsule into mesh.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("capsule")]
    [InlineData("CAPSULE")]
    [InlineData(" Capsule\t")]
    public void UnsetBlankAndCapsuleAreCapsuleWithNoWarning(string? env)
    {
        foreach (var available in new[] { true, false })
        {
            var r = PeopleModeRule.Resolve(env, available);
            Assert.False(r.Requested);
            Assert.False(r.Enabled);
            Assert.Equal("capsule", r.Name);
            Assert.Null(r.Warning);
        }
    }

    /// <summary>Trimmed and case-folded, as BODY_MODE is: a harness that exports " Mesh" still asks for mesh.</summary>
    [Theory]
    [InlineData("MESH")]
    [InlineData(" Mesh ")]
    [InlineData("mesh\n")]
    public void MeshIsReadTrimmedAndCaseFolded(string env)
    {
        var r = PeopleModeRule.Resolve(env, available: true);
        Assert.True(r.Enabled);
        Assert.Equal("mesh", r.Name);
        Assert.Null(r.Warning);
    }

    /// <summary>An unreadable value runs today's game and says so once, naming the value as it was given
    /// (trimmed), so a typo is findable in the log. "sprite" and "portrait" are BODY_MODE's words, not this
    /// variable's: the likeliest typo of all, and they must not quietly mean anything.</summary>
    [Theory]
    [InlineData("meshes")]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("sprite")]
    [InlineData(" Portrait ")]
    public void UnknownValueIsCapsuleWithOneWarning(string env)
    {
        foreach (var available in new[] { true, false })
        {
            var r = PeopleModeRule.Resolve(env, available);
            Assert.False(r.Requested);
            Assert.False(r.Enabled);
            Assert.Equal("capsule", r.Name);
            Assert.NotNull(r.Warning);
            Assert.Contains($"'{env.Trim()}'", r.Warning);
            Assert.Single(r.Warning!.Split('\n'));   // one line, one warning
        }
    }

    /// <summary>The name is a pure function of Enabled, over every input shape above: the header can never
    /// print a third word, and never a word that disagrees with the mode that ran.</summary>
    [Fact]
    public void NameIsEnabledAsAWord()
    {
        foreach (var env in new[] { null, "", "mesh", "capsule", "MESH", "bogus" })
            foreach (var available in new[] { true, false })
            {
                var r = PeopleModeRule.Resolve(env, available);
                Assert.Equal(r.Enabled ? PeopleModeRule.Mesh : PeopleModeRule.Capsule, r.Name);
                Assert.Equal(r.Requested && available, r.Enabled);
            }
    }
}
