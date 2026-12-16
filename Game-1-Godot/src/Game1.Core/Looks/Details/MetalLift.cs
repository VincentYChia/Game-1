namespace Game1.Core.Looks;

/// <summary>
/// FL (PLAN_DELTA rev 3 row FL; checkpoint B's B1 (a); the owner's question 7, answered 2026-11-28: "the metal lift
/// desaturates toward the metal's own reflectance colour (its f0), so steel stops reading saturated blue"): THE ONE METAL
/// LIFT. Every place that lifts a bare metal's albedo to its physical reflectance - a look's finish slot
/// (<see cref="FinishSlot.LiftedToward"/>), the people detail shader (its two lines read <see cref="GlslToward"/>, composed in
/// by <see cref="InkRegions.ComposeShader"/>), the held bake (HeldBuilder.BakeShare) and the finish board (PeopleLab) - calls
/// this file, and MetalLiftTests fails on a second copy anywhere in the game's source.
///
/// WHY A LIFT AT ALL (checkpoint A decision 3: "physical steel, but never alone"). Godot reads a metal's albedo as its F0.
/// The palette keeps a metal's albedo DARK and in its value band (C9: the material read, the dark base role, the ply
/// steps), so drawn as it is a metal is a dark mirror; its physical reflectance is the palette's <c>f0</c>. The lift raises
/// the albedo to that reflectance on METALLIC pixels, at draw time, keeping the bake's value structure.
///
/// WHY TOWARD f0 AND NOT A PLAIN GAIN (F4's first rule, VI-29). F4 lifted by a value gain alone, albedo x (1 + k), k =
/// luma(f0) / luma(albedo) - 1: the value was the metal's, but the HUE and the relative chroma were the albedo's, so
/// steel's slightly blue #3E5566 (C* 13.2) became a saturated #91C1E4 (C* 24.9) where steel's own reflectance is the
/// near-neutral #C4C7CA (C* 1.9). Real metal's colour at full lift IS its f0. So the lift is now TWO steps, the same
/// arithmetic everywhere:
/// <list type="number">
/// <item>THE VALUE: albedo x (1 + k), k = lift x metallic, exactly F4's gain, so every luminance the lift reached before
///   it reaches now (the noon cap, the board's G2, the night reads are unmoved in value);</item>
/// <item>THE HUE: the result moved toward f0's chromaticity at its own luminance, mix(c, luma(c) x f0 / luma(f0), k / (1 + k)).</item>
/// </list>
/// Together that is albedo + k x luma(albedo) x f0 / luma(f0): the albedo's own colour is KEPT (its value structure, its
/// ply steps, a cavity's warmth) and the metal's reflectance is ADDED in proportion to each pixel's own value. At full
/// metal the material's own swatch lands on its f0's luminance with f0's hue; a darker element stays darker by the same
/// ratio; a partly metallic finish (oxidized, blackened) keeps more of its albedo's colour. The chroma bound this gives
/// (no lifted colour is more saturated than the larger of its albedo's and its f0's, and its hue stays near f0's) is
/// MetalLiftTests' law over every palette metal, fixed before measuring.
///
/// A target with no luminance (no f0: a slot or share written before FL, a fixture that names only a lift) keeps step 1
/// alone, F4's gain, so nothing built without an f0 draws differently. Engine-free; deterministic; linear light, Rec. 709
/// luma (the shader's and the palette's <see cref="LookColor.LinearLuminance"/>).
/// </summary>
public static class MetalLift
{
    /// <summary>Rec. 709 luma of linear rgb: the one luminance the lift measures with (LookColor.LinearLuminance's).</summary>
    public static double Luma(double r, double g, double b) => 0.2126 * r + 0.7152 * g + 0.0722 * b;

    /// <summary>
    /// A bare metal's lift and target: k = luma(f0) / luma(albedo) - 1 in linear light (so albedo x (1 + k) has f0's
    /// luminance), and f0 itself in linear rgb (the hue the lift moves toward). Zero lift and no target for a role that is
    /// not bare metal (<paramref name="f0Hex"/> null: a coat, a leather, a fixed colour) or whose reflectance is not above
    /// its albedo (the lift never darkens).
    /// </summary>
    public static (float Lift, float R, float G, float B) Of(string albedoHex, string? f0Hex)
    {
        ArgumentNullException.ThrowIfNull(albedoHex);
        if (f0Hex is null) return (0f, 0f, 0f, 0f);
        var a = LookColor.FromHex(albedoHex).LinearLuminance;
        var f = LookColor.FromHex(f0Hex);
        var fl = f.LinearLuminance;
        if (!(a > 1e-6 && fl > a)) return (0f, 0f, 0f, 0f);
        return ((float)(fl / a - 1.0), (float)Lin(f.R), (float)Lin(f.G), (float)Lin(f.B));
    }

    /// <summary>
    /// The lift applied to one LINEAR colour: step 1, the value gain 1 + <paramref name="lift"/> x
    /// <paramref name="metallic"/> (clamped to [0, 1]); step 2, the move toward the target's chromaticity by k / (1 + k)
    /// (<see cref="Toward"/>). Unclamped: the caller's output clamps, as the shader's does and an 8-bit swatch must.
    /// </summary>
    public static (double R, double G, double B) Apply(double r, double g, double b, float lift, float metallic, float f0R, float f0G, float f0B)
    {
        var k = Math.Max(0.0, lift) * Math.Clamp(metallic, 0f, 1f);
        return Toward(r * (1 + k), g * (1 + k), b * (1 + k), k, f0R, f0G, f0B);
    }

    /// <summary>
    /// Step 2 alone, on a colour ALREADY GAINED by 1 + <paramref name="k"/>: mix(c, luma(c) x f0 / luma(f0), k / (1 + k)),
    /// which keeps c's luminance and moves its hue toward f0's. The identity when k is 0 or the target has no luminance.
    /// The C# twin of <see cref="GlslToward"/>, line for line.
    /// </summary>
    public static (double R, double G, double B) Toward(double r, double g, double b, double k, float f0R, float f0G, float f0B)
    {
        var fl = Luma(f0R, f0G, f0B);
        if (!(k > 0) || !(fl > 0)) return (r, g, b);
        var l = Luma(r, g, b) / fl;
        var t = k / (1 + k);
        return (r + (l * f0R - r) * t, g + (l * f0G - g) * t, b + (l * f0B - b) * t);
    }

    /// <summary>
    /// The shader's step 2, the GLSL twin of <see cref="Toward"/>: <c>pd_metal_toward(c, k, f0)</c>. The people detail
    /// shaders name it through the <see cref="InkRegions.TokMetalToward"/> token, which <see cref="InkRegions.ComposeShader"/>
    /// replaces with this text, so the shader's rule is this file's and cannot drift from the bake's.
    /// </summary>
    public const string GlslToward = @"vec3 pd_metal_toward(vec3 c, float k, vec3 f0) {
    float fl = dot(f0, vec3(0.2126, 0.7152, 0.0722));
    if (k <= 0.0 || fl <= 0.0) return c;
    return mix(c, dot(c, vec3(0.2126, 0.7152, 0.0722)) / fl * f0, k / (1.0 + k));
}
";

    /// <summary>The shader's step 1 and step 2 as DetailFragment writes them (k is the slot's lift x METALLIC x
    /// people_detail, the target the slot's fifth vec4): the two lines MetalLiftTests finds there exactly once.</summary>
    public const string GlslGainLine = "    if (pd_k3.w > 0.0) ALBEDO *= 1.0 + pd_lk;";

    /// <summary>See <see cref="GlslGainLine"/>.</summary>
    public const string GlslTowardLine = "    if (pd_k3.w > 0.0) ALBEDO = pd_metal_toward(ALBEDO, pd_lk, pd_k4.rgb);";

    private static double Lin(double u) => u <= 0.04045 ? u / 12.92 : Math.Pow((u + 0.055) / 1.055, 2.4);
}
