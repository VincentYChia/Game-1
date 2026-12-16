using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE SIX ENEMY SHADER CODES, HELD TO THEIR W0 TEXT (PEOPLE_AND_GEAR_BUILD_SPEC section 10.5, task W0b).
///
/// The people build adds its own shaders (scripts/people/godot/PeopleShaders.cs) and W2b widens the access of
/// the BodyShaders literals it reuses (<c>private</c> to <c>internal</c>). Neither may change a single character
/// an enemy is drawn with: acceptance C says enemies are byte-identical, and a shader edit moves no mesh hash
/// and no pose, so no other golden would see it. This one reads scripts/body/BodyShaders.cs as text (the file is
/// engine-bound and linked nowhere, fact 54), resolves the <c>+</c> concatenations of BodySolidCode,
/// BodyDitherCode, BodyMaskCode, MissBodyCode, BodyShellCode and BodyFlameCode through ShaderSourceText, and
/// compares each code's FNV-1a 64 with the value recorded at W0 and typed below.
///
/// HOW IT FAILS: any one-character edit inside a literal any of the six codes reaches (for example
/// <c>emit_max = 4.0</c> to <c>4.1</c> in <c>Common</c>, which all six include) turns ShaderSourceUnchanged red;
/// AOneCharacterEditInsideALiteralMovesTheHash shows the same in memory. W2b's private-to-internal edit stays
/// green (AccessModifierChangesNoHash). A typed value is never edited to match the code (section 11): a
/// mismatch is a changed enemy shader, and the task that caused it stops and reports it.
/// </summary>
public class ShaderSourceUnchangedTests
{
    /// <summary>Recorded at W0 (HEAD 42e93957 plus W0's test-only files), LF-normalised text, FNV-1a 64 of UTF-8.</summary>
    private static readonly (string Name, ulong Hash)[] W0 =
    {
        ("BodySolidCode", 0x5ed22d30c5054704UL),
        ("BodyDitherCode", 0xcb8af8104bf39a50UL),
        ("BodyMaskCode", 0xde8303fb77f3ca05UL),
        ("MissBodyCode", 0x926b0a90fc47a8acUL),
        ("BodyShellCode", 0x62efdd999d0f3241UL),
        ("BodyFlameCode", 0x75b06da76a7fab19UL),
    };

    private static string ShadersPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "body", "BodyShaders.cs");

    private static string ShadersText()
    {
        Assert.True(File.Exists(ShadersPath), $"no BodyShaders.cs at {ShadersPath}");
        return File.ReadAllText(ShadersPath);
    }

    private static Dictionary<string, ulong> Hashes(string text)
    {
        var all = ShaderSourceText.ResolveAll(text);
        return W0.ToDictionary(w => w.Name,
                               w => all.TryGetValue(w.Name, out var code)
                                   ? ShaderSourceText.Hash(code)
                                   : throw new KeyNotFoundException($"BodyShaders.cs no longer defines const string {w.Name}"),
                               StringComparer.Ordinal);
    }

    [Fact]
    public void ShaderSourceUnchanged()
    {
        var now = Hashes(ShadersText());
        var bad = W0.Where(w => now[w.Name] != w.Hash)
                    .Select(w => $"{w.Name}: W0 0x{w.Hash:x16}, now 0x{now[w.Name]:x16}")
                    .ToList();
        Assert.True(bad.Count == 0,
            "an enemy shader code changed since W0 (acceptance C: enemies byte-identical). Report it; never retype " +
            "a value to match.\n  " + string.Join("\n  ", bad) +
            "\nall six now: " + string.Join(", ", W0.Select(w => $"(\"{w.Name}\", 0x{now[w.Name]:x16}UL)")));
    }

    /// <summary>The six codes are real shaders, not empty strings a broken resolver returned: each starts with
    /// its shader_type line and ends a fragment(). Without this, a resolver that returned "" for every name
    /// would hash six equal constants and still be "unchanged".</summary>
    [Fact]
    public void TheSixCodesResolveToWholeShaders()
    {
        var all = ShaderSourceText.ResolveAll(ShadersText());
        foreach (var (name, _) in W0)
        {
            var code = all[name];
            Assert.Contains("shader_type spatial;", code, StringComparison.Ordinal);
            Assert.Contains("void fragment() {", code, StringComparison.Ordinal);
            Assert.Contains("instance uniform vec4 fx = vec4(1.0, 0.0, 0.0, 0.3);", code, StringComparison.Ordinal);
            Assert.DoesNotContain("\r", code, StringComparison.Ordinal);
        }
        // Solid and Dither differ only by the dither's discard and VERTEX_MODEL; a resolver that dropped a term
        // could make them equal.
        Assert.NotEqual(all["BodySolidCode"], all["BodyDitherCode"]);
        Assert.Contains("discard;", all["BodyDitherCode"], StringComparison.Ordinal);
        Assert.Equal(6, W0.Select(w => ShaderSourceText.Hash(all[w.Name])).Distinct().Count());
    }

    [Fact]
    public void AccessModifierChangesNoHash()
    {
        var text = ShadersText();
        var widened = text.Replace("private const string", "internal const string", StringComparison.Ordinal);
        Assert.NotEqual(text, widened);
        Assert.Equal(Hashes(text), Hashes(widened));
    }

    [Fact]
    public void AOneCharacterEditInsideALiteralMovesTheHash()
    {
        var text = ShadersText();
        const string from = "uniform float emit_max = 4.0;";
        Assert.Contains(from, text, StringComparison.Ordinal);
        var edited = text.Replace(from, "uniform float emit_max = 4.1;", StringComparison.Ordinal);
        var before = Hashes(text);
        var after = Hashes(edited);
        foreach (var (name, _) in W0) Assert.NotEqual(before[name], after[name]);
    }

    [Fact]
    public void CrlfAndLfCheckoutsHashAlike()
    {
        var text = ShadersText().Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(Hashes(text), Hashes(text.Replace("\n", "\r\n", StringComparison.Ordinal)));
    }

    /// <summary>The resolver against text whose answer is written out by hand: a verbatim literal with a doubled
    /// quote, a regular literal with an escape, a reference to an earlier and a later const, a comment that
    /// says "const string" and holds a quote, and a char literal that is a quote.</summary>
    [Fact]
    public void TheResolverReadsWhatTheCompilerWould()
    {
        const string src = """
            class X
            {
                // const string Fake = "not this";  a quote " in a comment
                /* const string AlsoFake = @"nor this"; */
                private static readonly char Q = '"';
                public const string Head = @"a ""b""
            c";
                internal const string Whole = Head + "\t|" + Tail + @"!";
                const string Tail = "z\\";
            }
            """;
        var all = ShaderSourceText.ResolveAll(src);
        Assert.Equal(new[] { "Head", "Tail", "Whole" }, all.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("a \"b\"\nc", all["Head"]);
        Assert.Equal("z\\", all["Tail"]);
        Assert.Equal("a \"b\"\nc\t|z\\!", all["Whole"]);
    }

    [Theory]
    [InlineData("const string A = $\"x{1}\";")]                  // an interpolation is not resolved, it is refused
    [InlineData("const string A = B;")]                            // a name this file does not define
    [InlineData("const string A = \"x\" + (\"y\");")]              // anything but a literal or a name
    [InlineData("const string A = A + \"x\";")]                    // a cycle
    [InlineData("const string A = \"x\"")]                         // no terminating semicolon
    public void WhatTheResolverCannotReadItRefuses(string body)
        => Assert.Throws<FormatException>(() => ShaderSourceText.ResolveAll("class X { " + body + " }"));
}
