using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// FL (request F6-1; checkpoint B's B1 (b)): THE REFLECTION CLAMP ROW, material-palette.json groundReflection's four optional
/// keys (clampSky, clampCap, clampNightFloor, clampGround), done-when "the clamp row is read; absent keys keep the shader's
/// identity (an older palette draws what it draws today)":
/// <list type="bullet">
/// <item>the shipped row loads with no notice and every key reaches <see cref="GroundReflectionRow"/> as the file says it
///   (read from the file, not pinned here);</item>
/// <item>a palette without the keys reads the shader's identity, 0, 0.55, 0, 1 (refl_clamp's default, the clamp off), with
///   no notice;</item>
/// <item>each key outside the range PeopleShaders.SetReflectionClamp refuses is a notice naming it;</item>
/// <item>PeopleShaders.Configure hands the row to every lit people material (its reader lines, by text: the engine side
///   is not linked into this suite).</item>
/// </list>
/// Mutations that turn it red: a key dropped from the reader (unknown key, its value the default), a default moved off the
/// identity, a range check dropped.
/// </summary>
public sealed class ReflectionClampRowTests(ITestOutputHelper output)
{
    private static JsonObject ShippedJson()
        => JsonNode.Parse(File.ReadAllText(LookConfigTests.ShippedPath(MaterialPaletteConfig.FileName)))!.AsObject();

    private static readonly string[] Keys = ["clampSky", "clampCap", "clampNightFloor", "clampGround"];

    private static double[] Row(GroundReflectionRow g) => [g.ClampSky, g.ClampCap, g.ClampNightFloor, g.ClampGround];

    [Fact]
    public void TheShippedRowIsRead()
    {
        var j = ShippedJson();
        var block = j["groundReflection"]!.AsObject();
        foreach (var k in Keys) Assert.True(block.ContainsKey(k), $"the shipped groundReflection has no {k}: FL's row (F6's runB) is not written");
        var p = MaterialPaletteConfig.Parse(j.ToJsonString());
        Assert.Empty(p.Notices);
        var want = Keys.Select(k => block[k]!.GetValue<double>()).ToArray();
        output.WriteLine($"[fl-clamp] shipped groundReflection clamp row: {string.Join(", ", Keys.Zip(Row(p.GroundReflection), (k, v) => $"{k} {v}"))}");
        Assert.Equal(want, Row(p.GroundReflection));
        // The clamp is ON in the shipped game: the stylized sky blends in and the ground darkens (B1 (b)).
        Assert.True(p.GroundReflection.ClampSky > 0 && p.GroundReflection.ClampGround < 1);
    }

    [Fact]
    public void AbsentKeysAreTheShadersIdentity()
    {
        var j = ShippedJson();
        foreach (var k in Keys) j["groundReflection"]!.AsObject().Remove(k);
        var p = MaterialPaletteConfig.Parse(j.ToJsonString());
        Assert.Empty(p.Notices);
        // refl_clamp's own default (PeopleShaders' uniform and _reflClamp): x 0 is the clamp off, w 1 the ground unchanged.
        Assert.Equal(new[] { 0.0, 0.55, 0.0, 1.0 }, Row(p.GroundReflection));
        // Each key alone: the others stay at the identity.
        foreach (var (k, i) in Keys.Select((k, i) => (k, i)))
        {
            var one = ShippedJson();
            var block = one["groundReflection"]!.AsObject();
            foreach (var other in Keys.Where(o => o != k)) block.Remove(other);
            var row = Row(MaterialPaletteConfig.Parse(one.ToJsonString()).GroundReflection);
            for (var n = 0; n < 4; n++)
                Assert.Equal(n == i ? ShippedJson()["groundReflection"]![k]!.GetValue<double>() : new[] { 0.0, 0.55, 0.0, 1.0 }[n], row[n]);
        }
    }

    [Theory]
    [InlineData("clampSky", 1.5)]
    [InlineData("clampSky", -0.1)]
    [InlineData("clampCap", -0.2)]
    [InlineData("clampNightFloor", -0.01)]
    [InlineData("clampGround", 1.2)]
    [InlineData("clampGround", -0.5)]
    public void AKeyOutOfItsRangeIsSaid(string key, double value)
    {
        var j = ShippedJson();
        j["groundReflection"]![key] = value;
        var p = MaterialPaletteConfig.Parse(j.ToJsonString());
        Assert.Contains(p.Notices, n => n.StartsWith($"groundReflection.{key}:", StringComparison.Ordinal));
    }

    /// <summary>The engine side: Configure reads all four keys into the clamp every lit people material takes, as the
    /// palette's own (what the finish board draws by default and restores to).</summary>
    [Fact]
    public void ConfigureHandsTheRowToThePeopleMaterials()
    {
        string? root = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null && root is null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Game1.Godot.csproj"))) root = d.FullName;
        Assert.NotNull(root);
        var shaders = File.ReadAllText(Path.Combine(root!, "scripts", "people", "godot", "PeopleShaders.cs"));
        foreach (var k in new[] { "g.ClampSky", "g.ClampCap", "g.ClampNightFloor", "g.ClampGround" })
            Assert.Contains(k, shaders, StringComparison.Ordinal);
        Assert.Contains("SetReflectionClampLocked(_paletteReflClamp);", shaders, StringComparison.Ordinal);
    }
}
