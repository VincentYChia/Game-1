using System.Threading;
using Godot;

namespace Game1.Godot;

// Engine-bound (spec 10, wave 2): ShaderMaterial and StringName are engine objects, so this file is NOT linked
// into either test project; the structural guard (BodyStructureTests) still scans it, and from wave 2 it also
// reads the BodyFlame shader's render_mode here. Its locator takes the first render_mode after the first
// occurrence of the identifier "BodyFlame" in //-stripped code, so no member of this file is named with it
// (the materials are Solid / Dither / Flame / Mask / Miss / Shell, API2 decision 1) and BodyFlameCode is the
// first shader source in the class: its own render_mode is the next one after that identifier.

/// <summary>
/// The body shaders of spec 3.8 (BodySolid, BodyDither, BodyFlame, BodyMask, MissBody and the BodyShell status overlay)
/// as inline Godot 4 shader sources in the ShaderLib style, one cached ShaderMaterial per variant shared by
/// every body (D1: per-instance state lives in instance uniforms, never in a per-body material).
/// </summary>
/// <remarks>
/// Vertex channels, as BodyMesher's paint pass writes them (BodyMesher.cs, the c0/c1/cols writes of the
/// per-vertex paint loop; BodyArrays' summary; spec 3.8 "BodyArrays"), and as BodyAssets uploads them
/// (CUSTOM0/CUSTOM1 as Rgba8Unorm, so every byte arrives here as 0..1):
/// <list type="bullet">
/// <item>COLOR.rgb = the painted swatch colour as authored sRGB (D17: converted to linear exactly once, here,
/// by srgb2lin); COLOR.a = the union-field AO of spec 3.7 (1 on Flame parts and on the MISS body).</item>
/// <item>CUSTOM0 = (emit as a 0..1 fraction of shading.emitMax, rough, spec, back): Unorm8 of the swatch's
/// Emit, Rough, Spec, Back.</item>
/// <item>CUSTOM1 = (thin radius / shading.thinRadiusMax, sway, pieceHash, metal): the thin byte is non-zero
/// only on DETAIL parts thinner than thinRadiusMax tiles, sway is the part's authored Sway, pieceHash is
/// StableSeed.Hash01("EnemyId:partId") (one value per part), metal the swatch's Metal.</item>
/// </list>
/// Every variant runs the same vertex() (the one secondary-sway and thin-floor path of D2) and declares the
/// same five instance uniforms and five shared uniforms, so a LOD mesh swap, the D29 dither swap on surface 0
/// and BodyLab's Mask override all keep the values CreatureBody last wrote and draw the same silhouette.
/// </remarks>
public static class BodyShaders
{
    // The five instance uniforms of spec 5.12, in TintState's order (Lean, Flash, Rim, State, Fx). Every variant
    // declares the same five (3.8: "5 instance-uniform vec4s used of the 16 allowed, identical across every
    // variant"), which is what lets a LOD mesh swap or the dither swap on surface 0 (D29) keep the values
    // CreatureBody last wrote. Identical means the same ORDER too: Godot numbers instance uniforms by declaration
    // order, and when two materials on one instance (Solid + Flame, the Dither override, the Shell overlay) give
    // a name different indices it warns "different indices" and only the first draws right (measured on 4.7.1
    // by swapping two lines in the flame source), so every variant takes them from the one Common block below.
    // The shader-side names are 3.8's literal ones; writes go through these cached StringNames so a tick
    // allocates nothing (5.12).
    public static readonly StringName PLean = "lean";
    public static readonly StringName PFlash = "flash";
    public static readonly StringName PRim = "rim";
    public static readonly StringName PState = "state";
    public static readonly StringName PFx = "fx";

    // Spec 3.8 flame surface (D37 as amended by the owner, review dec-flame-look): MIXED-blend, unshaded, depth-TESTED
    // (no depth_test_disabled) but never writing depth, two-sided, no shadow. The amendment changes the blend and
    // nothing else of D37: a flame still casts no shadow, writes no depth and lives on surface 1 only.
    //
    // WHY the blend changed. 3.8 printed blend_add: the flame ADDED srgb2lin(COLOR) * emit/emitMax to whatever was
    // behind it. A sum can only brighten, so over BodyLab's pale noon ground (display luma ~0.88) every flame part
    // washed to cream: void_wraith's pink aura read as a cream halo with pink tips, inferno_drake's fin as a pale
    // spark, F6 ember_wisp's ember-orange crown as cream even at sun .30 (edge contrast 1.02-1.07 against 9.2's
    // 1.35), and only darker ground let the hue through. A mix replaces the ground by the flame in proportion to
    // its alpha instead, so the flame's hue is what the pixel shows on any ground.
    //
    // The two terms (a flame is an emitter, so "emission" here is what the pixel receives from it):
    // - Colour: the swatch's hue at a CAPPED brightness, c * FLAME_CAP / max(c): channel RATIOS (hue and
    //   saturation) are exactly the swatch's, and the brightest channel is FLAME_CAP. The cap sits at the
    //   environment's glow threshold (WorldLook GlowHdrThreshold 1.0), so a flame does not bloom into a white
    //   halo, and below the filmic tonemapper's shoulder, which would otherwise pull an over-bright channel
    //   ratio toward white - the second way the additive flame lost its hue (stacked double-sided tongues summed
    //   past 1.0; void_wraith r1's "pure white on the stage").
    // - Alpha: the swatch's emission strength, emit * the per-body gain fx.x (CUSTOM0.r is emit / emitMax, so
    //   v_m0.r * emit_max is the authored emit), clamped to 1: an emit 1.0 flame (the fixed flame role) covers
    //   what is behind it, void_wraith's emit .3 aura lets 70% of it through per sheet. It carries 3.8's flicker
    //   (0.85 + 0.15 sin, de-phased by pieceHash) and a mild view term, mix(FLAME_EDGE, 1, |N.V|), so a sheet seen
    //   edge-on thins like a glow instead of reading as a cardboard cut-out; |N.V| because the surface is
    //   two-sided. Dissolve and ghost fade it to nothing (the 1 - max(state.z, state.w) factor), which is why D29
    //   leaves surface 1 on this material while surface 0 swaps to the dither.
    // Both constants are shader presentation numbers of the same kind as 3.8's printed flicker, not a config table.
    // 3.8 prints only its fragment; the vertex() is the shared one, so an authored flame "sway" (flame_probe's
    // aura: 0.5) moves the flame as it would a solid part instead of being a channel nobody reads.
    private const string BodyFlameCode = @"
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;
" + Common + VertexPlain + @"
const float FLAME_CAP = 1.0;
const float FLAME_EDGE = 0.55;
void fragment() {
    vec3 c = srgb2lin(COLOR.rgb);
    float peak = max(max(c.r, c.g), max(c.b, 1e-4));
    ALBEDO = c * (FLAME_CAP / peak);
    float flick = 0.85 + 0.15 * sin(fx.y * 7.0 + v_m1.b * 6.28);
    float facing = abs(dot(NORMAL, VIEW));
    ALPHA = clamp(v_m0.r * emit_max * fx.x, 0.0, 1.0) * flick * mix(FLAME_EDGE, 1.0, facing) * (1.0 - max(state.z, state.w));
}
";

    // The declarations every variant shares (3.8's BodySolid header, verbatim in meaning):
    //   lean  rgb linear colour, a amount (the 5.12 ledger, Sigma alpha <= 1);
    //   flash rgb linear colour, a intensity (5.8);
    //   rim   rgb status-rim colour, a strength;
    //   state x desaturate, y reserved (always 0, read by nothing: Appendix C C25), z dissolve, w ghost;
    //   fx    x emit_gain, y body clock in seconds (from the CPU: D2 forbids TIME), z sway amplitude,
    //         w base rim (rig.Rest.Rim, wave-1 decision 4).
    // The five plain uniforms are config, pushed by Configure (API2 decision 2). Their defaults are the
    // numbers 3.8 prints; rim_tint is the one addition: 3.8 hard-codes RIM_TINT = 0.5 while shading.rimTint
    // (0.50) has no other reader, so the shader reads the config's value instead of a second copy of it.
    // srgb2lin is the exact piecewise sRGB curve, the same one BodyMesher.LinearLuma uses for darkLuma.
    // Common, VertexBody, VertexPlain, LitHeader and LitFragmentBody are internal (people spec 5.11, W2b) because
    // PeopleShaders composes the people materials from them instead of copying them, so a fix here reaches both;
    // their text is held to W0 by ShaderSourceUnchanged, which ignores the access modifier.
    internal const string Common = @"
instance uniform vec4 lean = vec4(0.0);
instance uniform vec4 flash = vec4(0.0);
instance uniform vec4 rim = vec4(0.0);
instance uniform vec4 state = vec4(0.0);
instance uniform vec4 fx = vec4(1.0, 0.0, 0.0, 0.3);
uniform float emit_max = 4.0;
uniform float ao_strength = 0.85;
uniform float thin_px = 1.2;
uniform float thin_rmax = 0.25;
uniform float rim_tint = 0.5;
varying vec4 v_m0;
varying vec4 v_m1;
vec3 srgb2lin(vec3 c) { return mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThan(c, vec3(0.04045))); }
";

    // 3.8's vertex(), after skinning (Godot skins on the GPU before vertex(), so VERTEX and NORMAL are the posed
    // model-space values and CUSTOM0/1 ride through untouched). Sway: CUSTOM1.g is the part's sway weight and
    // CUSTOM1.b its pieceHash, which de-phases neighbouring pieces; the clock is fx.y, never TIME (D2). Thin
    // floor: CUSTOM1.r * thin_rmax is the part's radius in tiles again (the mesher divided by the same
    // shading.thinRadiusMax), and a part thinner than thin_px on screen is inflated along its normal to that
    // floor, because the project renders without MSAA and a sub-pixel leg would flicker out.
    // Two corrections to 3.8's printed floor, both measured on Godot 4.7.1 Vulkan Forward+ in a scratch probe
    // (a 0.02-tile post with and without the thin byte): (1) PROJECTION_MATRIX[1][1] arrives NEGATIVE in
    // vertex() (-1.303 at FOV 75: Godot folds the Vulkan Y flip into the projection), so 3.8's px was always
    // < 0, max(px, 1e-4) inflated every thin part by ~12000 radii, the camera ended up inside it and culled it
    // (the post vanished) while it cast a scene-wide shadow blob; abs() restores the pixel radius. (2) 3.8
    // divides by view depth, which is right only for a perspective projection; the sun's shadow pass is
    // orthographic, and dividing by its light-space depth still inflated the post's shadow into a slab. The
    // clip-space w is the view depth under perspective (identical to 3.8 in the camera passes) and 1 under an
    // orthographic projection, so the shadow of a thin part is floored in shadow texels instead of exploding.
    internal const string VertexBody = @"
    v_m0 = CUSTOM0; v_m1 = CUSTOM1;
    if (v_m1.g > 0.0) {
        float ph = fx.y * 1.7 + v_m1.b * 6.2831;
        VERTEX += vec3(sin(ph), 0.0, cos(ph * 1.3)) * fx.z * v_m1.g * 0.05;
    }
    if (v_m1.r > 0.0) {
        float r = v_m1.r * thin_rmax;
        float w = max(0.05, (PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(VERTEX, 1.0))).w);
        float px = r * VIEWPORT_SIZE.y * 0.5 * abs(PROJECTION_MATRIX[1][1]) / w;
        if (px < thin_px) VERTEX += NORMAL * (thin_px / max(px, 1e-4) - 1.0) * r;
    }
";

    internal const string VertexPlain = @"
void vertex() {" + VertexBody + @"}
";

    // Spec 3.8 BodySolid: opaque, lit, shadow-casting surface 0 of every configured body (D37). AO is applied as
    // mix(1, ao, ao_strength) (3.7); desaturate (state.x) happens before the ledger lean so a recovering body
    // leans toward the tint rather than toward grey; emission is the part's own glow (CUSTOM0.r of emit_max,
    // scaled by the per-body gain fx.x) plus the flash and the fresnel status rim, all additive light terms.
    internal const string LitHeader = @"
shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, cull_back, depth_draw_opaque;
";

    internal const string LitFragmentBody = @"
    vec3 base = srgb2lin(COLOR.rgb);
    vec3 a = base * mix(1.0, COLOR.a, ao_strength);
    float l = dot(a, vec3(0.2126, 0.7152, 0.0722));
    a = mix(a, vec3(l), state.x);
    ALBEDO = mix(a, lean.rgb, lean.a);
    ROUGHNESS = v_m0.g; SPECULAR = v_m0.b; METALLIC = v_m1.a;
    BACKLIGHT = ALBEDO * v_m0.a;
    RIM = fx.w; RIM_TINT = rim_tint;
    float fres = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
    EMISSION = base * v_m0.r * emit_max * fx.x + flash.rgb * flash.a + rim.rgb * rim.a * fres;
";

    private const string BodySolidCode = LitHeader + Common + VertexPlain + @"
void fragment() {" + LitFragmentBody + @"}
";

    // Spec 3.8 BodyDither: BodySolid plus a model-space hash discard (D29: swapped onto surface 0 only while
    // dissolving or ghosted, so the opaque pass keeps early-z the rest of the time). VERTEX_MODEL is the
    // incoming (skinned, pre-sway) model-space VERTEX, 3.8's name for it. The dissolve threshold is spread by
    // pieceHash so pieces fall away at different times; ghost is a flat fraction. Because the discard reads
    // instance uniforms in fragment(), Godot runs this fragment in the depth and shadow passes too, which is
    // how the dissolve removes shadow pixels (spec 11 criterion 9).
    private const string BodyDitherCode = LitHeader + Common + @"
varying vec3 VERTEX_MODEL;
void vertex() {
    VERTEX_MODEL = VERTEX;" + VertexBody + @"}
void fragment() {
    float h = fract(sin(dot(floor(VERTEX_MODEL * 37.0), vec3(12.9898, 78.233, 37.719))) * 43758.5453);
    if (h < max(state.z * (0.5 + 0.5 * v_m1.b), state.w)) discard;" + LitFragmentBody + @"}
";

    // Spec 3.8 BodyMask: unshaded white, BodyLab's silhouette (9.2), set as MaterialOverride so it covers the
    // Flame surface too ("an aura is part of the silhouette the player reads"). It keeps the shared vertex()
    // so the mask is the silhouette the lit body actually draws (sway and the thin floor included), and it is
    // two-sided because the Flame surface it replaces is (cull_disabled): a mask that culled back faces could
    // lose a flame sheet seen edge-on from behind that the game draws.
    private const string BodyMaskCode = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
" + Common + VertexPlain + @"
void fragment() {
    ALBEDO = vec3(1.0);
}
";

    // Spec 3.8 MissBody (D19): unshaded, the stripes converted once from sRGB like every body colour. 3.8 also
    // prints "emission 0.6x that" and the EMISSION line stays as printed, but it changes nothing: an unshaded
    // spatial shader outputs ALBEDO alone and drops EMISSION (measured on 4.7.1 Forward+: a (0.6, 0.2, 0.2) MISS
    // box captures as (0.6, 0.2, 0.2) with and without the line). Making the 0.6 real needs a lit shader or
    // ALBEDO = 1.6c, either a change to 3.8's printed shader, so it is reported rather than chosen here; the
    // marker stays loud through unshaded magenta. BodyMissMesh writes zero CUSTOM bytes, so the shared vertex()
    // is inert on it.
    private const string MissBodyCode = @"
shader_type spatial;
render_mode unshaded, cull_back;
" + Common + VertexPlain + @"
void fragment() {
    vec3 c = srgb2lin(COLOR.rgb);
    ALBEDO = c;
    EMISSION = 0.6 * c;
}
";

    // Spec 3.8 BodyShell (W6a): a MaterialOverlay, so Godot draws every surface of the body a second time with
    // this material on top of whatever the surface itself uses (BodySolid, the D29 dither, the flame). It shows
    // the two statuses 5.9 names for it: Frozen (shell_kind 1, a frost film with facet glints) and Phased
    // (shell_kind 2, a hex lattice). One Shader serves both looks and every species; each species gets its own
    // ShaderMaterial (ShellFor below), shared by all its instances, because 3.8's push, 0.025 * refDim * Unit
    // tiles, differs per species and the five instance uniforms have no free component to carry it (state.y is
    // reserved, Appendix C C25; fx.w is the base rim). D1's rule is about per-INSTANCE state, which stays in the
    // instance uniforms: the shell reads rim (hue and strength) and fx.y (the clock) from them like every variant.
    //
    // Why each choice:
    // - unshaded + blend_mix: the shell is a coating seen over the lit body. Additive light washes out to cream
    //   over the pale noon ground (the measured flame-surface failure, gate-W5-visual gw5v-additive-flame-washout,
    //   which is why the flame surface itself moved to a mix too, review dec-flame-look), while a mix keeps the
    //   frost hue and the hex lines readable on any ground.
    // - depth_draw_never + depth-tested: the shell must not hide the body from later transparent passes, and the
    //   body's own depth rejects the shell of a far limb behind the torso, so overlapping limbs never double up.
    // - cull_back: the push makes the back half of a closed shell sit behind the front half; drawing it would
    //   double the film's alpha wherever the two overlap.
    // - shadows_disabled: a coating casts no shadow of its own (the body under it already does).
    // - Alpha is rim.a times a shape term (3.8: "alpha scaled by rim.a"). rim.a is 0.5 * the strongest status's
    //   Remaining01 (5.12), so the shell thins as the status runs out and is exactly 0 with no status.
    // - The pattern lives in model space (v_shell_pos: the skinned, pre-push VERTEX over the cell size), so it
    //   rides the body as it turns and walks; the clock is fx.y, never TIME (D2).
    // - Frost: a cell hash in 3D gives each frost patch its own tilted facet normal; where that facet faces the
    //   camera it glints white. The facet tilt is added in view space, so the glints move as the camera moves,
    //   which is what makes ice sparkle while the frozen body (clock rate 0, 5.9) stands still.
    // - Phase: the hex distance of the three model-space planes, blended by the model normal's weights
    //   (triplanar, so no UVs are needed), with a slow wave of brightness from fx.y climbing the body.
    // - Both looks keep the silhouette edge at the status hue itself (frost) or a little below it (phase) and
    //   whiten only toward the middle: a white edge vanished into the pale noon ground in BodyLab (the 3/4 edge
    //   contrast fell from 1.25 under the lean alone to 1.12 with a uniformly whitened film, w6a-r2), while a
    //   saturated hue is darker than that ground and still reads as ice or as a phase field.
    // - The anti-aliasing width comes from fwidth: the project renders without MSAA, and a hex line one texel wide
    //   would crawl as the body moves.
    private const string BodyShellCode = @"
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_back, shadows_disabled;
" + Common + @"
uniform int shell_kind = 0;
uniform float shell_push = 0.0;
uniform float shell_cell = 0.1;
varying vec3 v_shell_pos;
varying vec3 v_shell_n;
vec3 shell_hash3(vec3 p) {
    p = fract(p * vec3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return fract((p.xxy + p.yxx) * p.zyx);
}
float shell_hex_line(vec2 p, float aa) {
    const vec2 s = vec2(1.0, 1.7320508);
    vec4 hc = floor(vec4(p, p - vec2(0.5, 1.0)) / s.xyxy) + 0.5;
    vec4 h = vec4(p - hc.xy * s, p - (hc.zw + 0.5) * s);
    vec2 q = abs(dot(h.xy, h.xy) < dot(h.zw, h.zw) ? h.xy : h.zw);
    float d = 0.5 - max(dot(q, s * 0.5), q.x);
    return 1.0 - smoothstep(0.03, 0.03 + aa, d);
}
void vertex() {" + VertexBody + @"
    v_shell_pos = VERTEX / max(shell_cell, 1e-4);
    v_shell_n = NORMAL;
    VERTEX += NORMAL * shell_push;
}
void fragment() {
    float facing = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
    float fres = pow(1.0 - facing, 2.0);
    float aa = length(fwidth(v_shell_pos)) * 0.8;
    if (shell_kind == 1) {
        vec3 h = shell_hash3(floor(v_shell_pos));
        vec3 fn = normalize(NORMAL + (h - 0.5) * 0.9);
        float glint = smoothstep(0.955, 0.99, clamp(dot(fn, VIEW), 0.0, 1.0)) * step(0.4, h.z);
        vec3 ice = mix(rim.rgb, vec3(1.0), 0.45 * (1.0 - fres)) * (0.8 + 0.35 * h.y);
        ALBEDO = mix(ice, vec3(1.0), glint);
        ALPHA = clamp(rim.a * (0.3 + 1.5 * fres + 1.6 * glint), 0.0, 1.0);
    } else {
        vec3 w = pow(abs(normalize(v_shell_n)), vec3(4.0));
        w /= (w.x + w.y + w.z + 1e-5);
        float e = w.x * shell_hex_line(v_shell_pos.yz, aa) + w.y * shell_hex_line(v_shell_pos.xz, aa)
                + w.z * shell_hex_line(v_shell_pos.xy, aa);
        float wave = 0.6 + 0.4 * sin(fx.y * 2.6 - dot(v_shell_pos, vec3(0.3, 0.9, 0.3)));
        ALBEDO = mix(rim.rgb * (1.0 - 0.3 * fres), vec3(1.0), 0.45 * e);
        ALPHA = clamp(rim.a * (0.2 + 1.8 * e * wave + 1.2 * fres), 0.0, 1.0);
    }
}
";

    private static readonly StringName PEmitMax = "emit_max";
    private static readonly StringName PAoStrength = "ao_strength";
    private static readonly StringName PThinPx = "thin_px";
    private static readonly StringName PThinRmax = "thin_rmax";
    private static readonly StringName PRimTint = "rim_tint";
    private static readonly StringName PShellKind = "shell_kind";
    private static readonly StringName PShellPush = "shell_push";
    private static readonly StringName PShellCell = "shell_cell";

    // The shell's numbers. Push is 3.8's 0.025 * refDim * Unit (refDim is one plan unit, so the push in tiles is
    // 0.025 * Unit, 2.1). The cell sizes are the pattern scale in the same units: a frost facet a little over
    // three pushes across and a hex about six, so both patterns scale with the species and read as the same
    // coating on a 0.75-tile beetle and a 3-tile titan. Chosen by eye in BodyLab (scratch runs w6a-r1..r3); they are
    // shader presentation constants of the same kind as 3.8's printed sway and flame numbers, not a config table.
    private const float ShellPushPerUnit = 0.025f;
    private const float FrostCellPerUnit = 0.085f;
    private const float HexCellPerUnit = 0.15f;

    /// <summary>The config numbers the shared uniforms carry (API2 decision 2), captured by Configure so a
    /// material created after it (a lazy first read) starts configured too.</summary>
    private readonly record struct SharedUniforms(float EmitMax, float AoStrength, float ThinPx, float ThinRadiusMax, float RimTint);

    // One lock guards creation and configuration: BodyAssets may read a material from a prewarm worker while
    // the main thread configures, and two threads racing the first read must not build two "cached" materials
    // (every body must share one per variant, D1).
    private static readonly object Gate = new();
    private static SharedUniforms? _shared;
    private static ShaderMaterial? _solid, _dither, _flame, _mask, _miss, _shell;
    // The per-species shell materials (ShellFor), keyed by look and by the push in 1e-5 tiles: species with
    // the same Unit share one. Guarded by Gate; Configure re-applies the shared uniforms to every one of them.
    private static readonly Dictionary<(BodyShellKind Kind, int PushKey), ShaderMaterial> _shells = new();

    /// <summary>
    /// Sets the shared (non-instance) uniforms every variant reads from the loaded config: emit_max from
    /// shading.emitMax, ao_strength from mesher.ao.strength, thin_px from shading.thinPx, thin_rmax from
    /// shading.thinRadiusMax (the mesher packs CUSTOM1.r as thin radius / thinRadiusMax, so the shader must
    /// scale by the same number) and rim_tint from shading.rimTint. BodyLibrary.Init calls it; a null config
    /// (D20: the body files failed to load) leaves the uniforms at their shader defaults or last configured
    /// values, which the MISS path does not read. Either way it builds all six materials now, on the caller's
    /// (main) thread, so no prewarm worker is ever the one that creates a Shader.
    /// </summary>
    public static void Configure(BodyConfig? cfg)
    {
        lock (Gate)
        {
            // Materials that already exist take the new numbers here; the ones created below take them in Get.
            if (cfg is not null)
            {
                var s = new SharedUniforms(cfg.Shading.EmitMax, cfg.Mesher.Ao.Strength, cfg.Shading.ThinPx,
                                           cfg.Shading.ThinRadiusMax, cfg.Shading.RimTint);
                _shared = s;
                foreach (var m in new[] { _solid, _dither, _flame, _mask, _miss, _shell })
                    if (m is not null) Apply(m, s);
                foreach (var m in _shells.Values) Apply(m, s);
            }
            _ = Solid; _ = Dither; _ = Flame; _ = Mask; _ = Miss; _ = Shell;
        }
    }

    /// <summary>BodySolid (3.8): surface 0 of every configured body; opaque, lit, shadow-casting (D37).</summary>
    public static ShaderMaterial Solid => Get(ref _solid, BodySolidCode, "BodySolid");

    /// <summary>BodyDither (3.8): swapped onto surface 0 only while dissolving or ghosted (D29).</summary>
    public static ShaderMaterial Dither => Get(ref _dither, BodyDitherCode, "BodyDither");

    /// <summary>The flame shader of 3.8 (surface 1, MatClass Flame parts only): mixed-blend with a capped emission
    /// colour, unshaded, depth-tested, no depth write, no shadow (D37 as amended, review dec-flame-look).</summary>
    public static ShaderMaterial Flame => Get(ref _flame, BodyFlameCode, "BodyFlame");

    /// <summary>BodyMask (3.8): unshaded white, BodyLab's silhouette override (9.2).</summary>
    public static ShaderMaterial Mask => Get(ref _mask, BodyMaskCode, "BodyMask");

    /// <summary>MissBody (3.8): the MISS marker's unshaded striped material; needs no config (D19, D20).</summary>
    public static ShaderMaterial Miss => Get(ref _miss, MissBodyCode, "MissBody");

    /// <summary>BodyShell (3.8): the template that owns the one shell Shader. It is never put on a body itself
    /// (its push is 0 and its look is none); <see cref="ShellFor"/> hands out the configured per-species copies.</summary>
    public static ShaderMaterial Shell => Get(ref _shell, BodyShellCode, "BodyShell");

    /// <summary>
    /// The BodyShell overlay for one look on one species (5.9, 3.8), or null for <see cref="BodyShellKind.None"/>.
    /// <paramref name="unitTiles"/> is the species' Unit (tiles per plan unit, 2.1); a non-finite or non-positive
    /// value pushes nothing and uses a 1-tile pattern rather than handing the shader a NaN. Cached: every call
    /// with the same look and push returns the same material, so all instances of a species share one (D1), and
    /// all of them share the one Shader of <see cref="Shell"/>, so a shell costs no new pipeline. Main thread
    /// (CreatureBody.Tick), like every material swap.
    /// </summary>
    public static ShaderMaterial? ShellFor(BodyShellKind kind, float unitTiles)
    {
        if (kind == BodyShellKind.None) return null;
        var unit = float.IsFinite(unitTiles) && unitTiles > 0f ? unitTiles : 0f;
        var push = ShellPushPerUnit * unit;
        var key = (kind, (int)MathF.Round(push * 1e5f));
        lock (Gate)
        {
            if (_shells.TryGetValue(key, out var cached)) return cached;
            var cell = (kind == BodyShellKind.Frost ? FrostCellPerUnit : HexCellPerUnit) * (unit > 0f ? unit : 1f);
            var m = new ShaderMaterial { Shader = Shell.Shader, ResourceName = $"BodyShell.{kind}" };
            if (_shared is { } s) Apply(m, s);
            m.SetShaderParameter(PShellKind, (int)kind);
            m.SetShaderParameter(PShellPush, push);
            m.SetShaderParameter(PShellCell, cell);
            _shells[key] = m;
            return m;
        }
    }

    private static ShaderMaterial Get(ref ShaderMaterial? slot, string code, string name)
    {
        var cached = Volatile.Read(ref slot);
        if (cached is not null) return cached;
        lock (Gate)
        {
            if (slot is not null) return slot;
            // ResourceName is the spec's shader name, so a material seen in the debugger or a resource dump says
            // which of the six it is.
            var m = new ShaderMaterial { Shader = new Shader { Code = code, ResourceName = name }, ResourceName = name };
            if (_shared is { } s) Apply(m, s);
            Volatile.Write(ref slot, m);
            return m;
        }
    }

    private static void Apply(ShaderMaterial m, SharedUniforms s)
    {
        m.SetShaderParameter(PEmitMax, s.EmitMax);
        m.SetShaderParameter(PAoStrength, s.AoStrength);
        m.SetShaderParameter(PThinPx, s.ThinPx);
        m.SetShaderParameter(PThinRmax, s.ThinRadiusMax);
        m.SetShaderParameter(PRimTint, s.RimTint);
    }
}

/// <summary>
/// The BodyShell looks of 5.9: none, the Frozen frost film, the Phased hex lattice. The numeric values are the
/// shader's <c>shell_kind</c> (1 and 2), so the enum and the shader branch cannot drift apart silently: a
/// renumbered member would draw the other look, which the BodyLab status captures show.
/// </summary>
public enum BodyShellKind
{
    None = 0,
    Frost = 1,
    Phase = 2,
}
