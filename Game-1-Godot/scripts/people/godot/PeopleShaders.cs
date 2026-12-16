using System.Threading;
using Game1.Core.Data;
using Game1.Core.Looks;
using Godot;
using static Game1.Godot.BodyShaders;

namespace Game1.Godot;

// Engine-bound (PEOPLE_AND_GEAR_BUILD_SPEC 5.11, task W2b): ShaderMaterial and StringName are engine objects, so this file
// lives in scripts/people/godot/ and is linked into no test project. PeopleShaderSourceTests reads it AS TEXT (as
// ShaderSourceUnchanged reads BodyShaders.cs), resolving its const strings together with BodyShaders.cs's, which is why
// every shader source below is a `const string` built only from literals and the names of other const strings: the text
// resolver refuses anything else (ShaderSourceText), and a source it cannot read is a source no test can hold.

/// <summary>
/// The people shaders of spec 5.11: <see cref="Solid"/> (PeopleSolid, every assembled look), <see cref="Dither"/>
/// (PeopleDither, the first-person view switch, D43), <see cref="Held"/> (PeopleHeld, every held item) and
/// <see cref="Glyph"/> (the enchantment glyphs, D51). One cached ShaderMaterial per variant, shared by every person (D1:
/// per-instance state lives in instance uniforms, never in a per-body material). The viewmodel variants are W4b's.
///
/// COMPOSED, NEVER COPIED. Every people source is assembled from BodyShaders' own LitHeader, Common, VertexBody and
/// LitFragmentBody (made internal for exactly this, W2b), so the lit model, the AO, the desaturate and lean ledger, the
/// sway and the thin floor a person is drawn with are the enemies' to the character, and a fix there reaches both. The
/// one deliberate copy is the dither's discard prologue (it lives inline in BodyDitherCode, fact 72);
/// PeopleShaderSourceTests.DitherDiscardMatchesTheBody holds it to BodyDitherCode's text byte for byte.
///
/// THE PEOPLE OVERRIDES (spec 5.11). The shared fragment body sets BACKLIGHT and EMISSION for enemies (fact 53): back
/// light from CUSTOM0.a (crystal's 0.2) and emission from CUSTOM0.r times emit_max. For people CUSTOM0.a is the armor
/// glint's slot code and CUSTOM0.r the hum mask (spec 5.5 step 4), so both lines would read flair masks as material
/// light. The overrides reassign both after it: no back light at all, and an emission of the shared flash and status
/// rim plus the three people terms - the mark (player-ness, D9), the hum (element) and the glint (grade, D4).
/// </summary>
public static class PeopleShaders
{
    // The three people instance uniforms of spec 5.8, declared after Common's five in every people variant, in one order
    // (Godot numbers instance uniforms by declaration order; a body whose surface swaps between Solid and Dither must
    // find each name at the same index, as BodyShaders' comment on Common explains). Plus span, the one addition (see
    // PeopleUniforms): nine of Godot's sixteen.
    public static readonly StringName PMark = "mark";
    public static readonly StringName PHum = "hum";
    public static readonly StringName PGlint = "glint";
    public static readonly StringName PSpan = "span";

    // The people uniforms (spec 5.8, 5.11, 7.2-7.4):
    //   mark  rgb linear colour, a strength (D9: 0.45 on a player, 0 on a villager and on held items);
    //   hum   rgb linear element hue, a strength (0: no hum; the breathing comes from hum_min and hum_hz);
    //   glint x phase offset (fraction of a period, so two bodies never sweep in step), y echo flag (1 at rung 4),
    //         z strength (0: no glint), w the armor slot code on a body (spec 5.5 step 4) or the item's length in tiles on
    //         a held item (spec 5.11 PeopleHeld);
    //   span  the assembled look's apex in tiles (LookAssembler's Rest.ApexY). THE ONE ADDITION to spec 5.8's eight: the
    //         body's glint sweeps "the body's normalised height" (spec 5.11, 7.2), and normalising needs the height of
    //         THIS body (a broad build with a crested T4 helm stands 1.89 tiles, a slim bare one 1.60), which no other
    //         instance uniform has a free component for (glint is full, and fx.x would mean two things). Held items
    //         normalise by glint.w instead and leave span unread.
    // The material uniforms are config, set once by Configure (D53: every number lives in config and reaches the shader as
    // a uniform), except mark_light, which PeoplePass writes every frame from the scene's ambient energy (D9). Their
    // defaults here are deliberately inert (no flair, no mark light scaling): a material read before Configure ran shows
    // the body without flair rather than with a second copy of the config's numbers.
    // glint_band is a soft band glint_band_width wide whose centre sweeps from -w to 1 + w of the normalised coordinate
    // once per glint_period_s (so it enters and leaves the item instead of popping on at one end), its phase from glint.x;
    // the echo is the same band glint_echo_lag_s behind, drawn only while glint.y is set. The clock is the CPU's fx.y,
    // never TIME (CBS D2), so a frozen body's glint stops with it.
    internal const string PeopleUniforms = @"
instance uniform vec4 mark = vec4(0.0);
instance uniform vec4 hum = vec4(0.0);
instance uniform vec4 glint = vec4(0.0);
instance uniform float span = 1.0;
uniform float mark_power = 1.0;
uniform float mark_light = 1.0;
uniform float hum_emit = 0.0;
uniform float hum_min = 1.0;
uniform float hum_hz = 0.0;
uniform vec3 glint_color = vec3(0.0);
uniform float glint_emit = 0.0;
uniform float glint_band_width = 0.1;
uniform float glint_period_s = 1.0;
uniform float glint_echo_lag_s = 0.0;
float glint_band(float y, float clock, float phase, float echo) {
    float w = max(glint_band_width, 1e-3);
    float period = max(glint_period_s, 1e-3);
    float c = mix(-w, 1.0 + w, fract(clock / period + phase));
    float band = 1.0 - smoothstep(0.0, 0.5 * w, abs(y - c));
    float ce = mix(-w, 1.0 + w, fract((clock - glint_echo_lag_s) / period + phase));
    float trail = (1.0 - smoothstep(0.0, 0.5 * w, abs(y - ce))) * step(0.5, echo);
    return max(band, trail);
}
uniform vec3 ground_light = vec3(0.0);
uniform float ground_strength = 0.0;
uniform vec2 ground_soft = vec2(0.15, 0.6);
uniform vec3 sheen_light = vec3(0.0);
uniform vec2 sheen_shape = vec2(0.0, 3.0);
vec4 people_ground(vec3 n, vec3 view, float rough, float metal, mat4 inv_view) {
    vec3 r = normalize(mix(reflect(-view, n), n, rough * rough));
    float y = (inv_view * vec4(r, 0.0)).y;
    float w = max(ground_soft.x + ground_soft.y * rough, 1e-3);
    float down = 1.0 - smoothstep(-w, w, y);
    float wg = clamp(ground_strength * down * metal, 0.0, 1.0);
    float ws = clamp(sheen_shape.x * metal * pow(1.0 - clamp(abs(dot(n, view)), 0.0, 1.0), max(sheen_shape.y, 1.0)), 0.0, 1.0);
    if (ws <= 0.0) return vec4(ground_light, wg);
    float wt = wg + ws - wg * ws;
    return vec4((ground_light * wg * (1.0 - ws) + sheen_light * ws) / wt, wt);
}
uniform vec4 refl_clamp = vec4(0.0, 0.55, 0.0, 1.0);
vec4 people_clamp(vec4 g, vec3 n, vec3 view, float rough, float metal, mat4 inv_view, float exempt) {
    if (refl_clamp.x <= 0.0) return g;
    vec3 r = normalize(mix(reflect(-view, n), n, rough * rough));
    float y = (inv_view * vec4(r, 0.0)).y;
    float w = max(ground_soft.x + ground_soft.y * rough, 1e-3);
    float wc = clamp(refl_clamp.x * smoothstep(-w, w, y) * metal * (1.0 - clamp(exempt, 0.0, 1.0)), 0.0, 1.0);
    vec3 cap = max(sheen_light * refl_clamp.y, vec3(refl_clamp.z));
    vec3 below = g.rgb * mix(1.0, refl_clamp.w, metal * (1.0 - clamp(exempt, 0.0, 1.0)));
    float wt = g.a + wc - g.a * wc;
    if (wt <= 0.0) return g;
    return vec4((below * g.a + cap * wc * (1.0 - g.a)) / wt, wt);
}
";

    // FW3b (the owner's CP1 answer "polished-metal-sky", 2026-10-16: real metal plus a ground reflection for gear only).
    // THE GROUND A METAL SEES. The game has no reflection probe and no screen-space reflection, and the lower half of its
    // sky (WorldLook: ground horizon 0.68, bottom 0.30 grey) is all a mirror below the horizon ever showed, so polished
    // plate read as a dark navy mirror and FW1 had to LOWER metalness as metal polished. With metalness rising again
    // (gear-details.json finish), every lit people variant's LAST fragment line replaces the environment RADIANCE that the
    // surface reflects below the horizon with the sunlit ground's radiance (people_ground, in PeopleUniforms above):
    //   - the reflected direction is bent toward the normal by roughness squared, as Godot bends its own radiance lookup,
    //     and its WORLD y (through INV_VIEW_MATRIX) says how far below the horizon it points;
    //   - the blend is a smoothstep over +-(ground_soft.x + ground_soft.y x roughness): a mirror's horizon is crisp but
    //     never a hard line (no aliasing on a curved plate), a rough metal sees a wide patch and blends softly;
    //   - it is weighted by METALLIC, so skin, cloth and leather (metallic 0) keep the sky exactly, and mail (0.85) and
    //     polished plate (up to 1.0) see the ground in proportion to how much of a mirror they are;
    //   - ground_light is the ground's radiance (WorldLook's grass albedo under the world's own sun and ambient, written
    //     every frame by FollowWorldLight), so it follows the time of day, and at night (the sun hidden, the ambient dark)
    //     it is near zero: a reflection of a dark ground, never a glow. It is RADIANCE, not EMISSION: Godot's own specular
    //     pipeline takes it (the metal's F0 from its albedo, the environment BRDF by roughness, the specular occlusion of
    //     the AO), so it is reflected light, shadowed and tinted as the sky's would be, and nothing here emits.
    // Composed LAST (after the overrides in the lite variants; after the detail block, and the sign stamp on held items, in
    // the detail variants), so it reads the final normal, roughness and metallic of the pixel.
    //
    // FW4w: THE EDGE SHEEN, metal's night read (spec 16 #77: "at night, metal reads near cloth"; the owner's rule 4 of
    // 2026-10-16, "embellish more and draw for style not realism. Think about how animators stylize their art"). With
    // the sun hidden, steel was a mirror of a navy sky over a darker ground and cloth a dim diffuse, the same flat value.
    // A painter keeps metal metal at night by VALUE GROUPING and an EDGE: the body stays dark and a thin cool line of
    // reflected sky runs along every edge that turns away from the eye. people_ground does exactly that in the same one
    // RADIANCE write: weighted by METALLIC and by the fresnel edge (1 - |N.V|)^power (sheen_shape: the row's blend and
    // exponent), the sheen is laid OVER the ground term ("over" compositing: wg (1 - ws) + ws), its colour sheen_light -
    // the sky's horizon light, lifted to at least the row's floor on the CPU (UpdateGroundLight). WHY NOT ONLY ABOVE THE
    // HORIZON, as a physical sky reflection would be: the game and eye cameras look DOWN at a body (18-22 degrees), so a
    // silhouette edge's grazing reflection points below the horizon and would show the dark ground - the flat read this
    // fixes. The edge light is a stylised key (rule 4), like an animator's rim, so it follows the edge, not the sky. By day
    // the horizon is far above the floor, so the rim is the bright sky (a thin highlight on the turning edge); at night the
    // floor wins and the moonlit edge appears. Still RADIANCE, never EMISSION: Godot's specular pipeline takes it (F0, the
    // BRDF by roughness, the specular occlusion), so cloth, skin and leather (metallic 0) never get it, and a metal's mean
    // value barely moves while its edge reads (the gear sheet measures both). With the sheen off (blend 0) the function
    // returns FW3b's vec4 exactly (the early return), so a palette without the row draws as before.
    //
    // F4 (review4 PLAN row F4; the owner's checkpoint-A decision 3, "physical steel, but never alone ... a stylized
    // reflection that darkens at every angle", and its smaller call "a bounded night floor for metal"): THE REFLECTION
    // CLAMP, people_clamp, a second line after people_ground in the same one RADIANCE write. Physical metal reflectance
    // (F0) washes polished plate toward the white noon sky (SPIKE-H measured it; review3's real_longsword_T4_A_vs_B), and a
    // painter keeps a metal's dark side by reflecting a STYLIZED environment, not the sky (PROPOSAL 3.8). So above the
    // horizon (the side people_ground leaves to the sky) a metal's reflected sky is replaced, weighted by METALLIC and
    // refl_clamp.x, by the horizon light times refl_clamp.y (sheen_light, which already follows the hour) and never below
    // the night floor refl_clamp.z (a grey radiance, so metal at night keeps a bounded value instead of a black mirror);
    // below it, the ground people_ground set is scaled by refl_clamp.w (darker at every angle). "Over" compositing, as the
    // sheen. EXEMPT: the detail block's glimmer line and sparkles (people_exempt) keep the full sky, so the line still
    // catches the light it is drawn to catch (SPIKE-H's prototype did the same). WHY HERE AND NOT IN THE DETAIL BLOCK: like
    // the ground and the sheen, LOD1 and LOD2 draw the lite variants with the same per-vertex metalness, so a clamp on the
    // detail levels only would pop a polished plate brighter at the 20-tile swap. With refl_clamp.x 0 (its default; the
    // palette row is F6's) the function returns its input unchanged, the early return, so a look draws as before F4.
    internal const string GroundFragment = @"
    RADIANCE = people_ground(NORMAL, VIEW, ROUGHNESS, METALLIC, INV_VIEW_MATRIX);
    RADIANCE = people_clamp(RADIANCE, NORMAL, VIEW, ROUGHNESS, METALLIC, INV_VIEW_MATRIX, people_exempt);
";

    // Every people vertex() is composed (spec 5.11): "void vertex() {" + [the people line] + VertexBody + "}". PeopleSolid
    // and PeopleHeld add no line, so their vertex() is VertexPlain's text exactly; PeopleDither puts VERTEX_MODEL = VERTEX
    // first, as BodyDitherCode does, so its discard hashes the skinned, pre-sway model position like the enemies'.
    internal const string PeopleVertex = @"
void vertex() {" + VertexBody + @"}
";

    internal const string PeopleDitherVertex = @"
varying vec3 VERTEX_MODEL;
void vertex() {
    VERTEX_MODEL = VERTEX;" + VertexBody + @"}
";

    // THE ONE DELIBERATE COPY: BodyDitherCode's discard prologue, character for character (fact 72: it is inline in that
    // literal, so it cannot be reused by name). PeopleShaderSourceTests.DitherDiscardMatchesTheBody extracts it from
    // BodyDitherCode's resolved text and requires PeopleDither to contain it byte for byte, so the two dithers can never
    // drift apart: a person fading in on the view switch dissolves exactly as an enemy ghost does.
    internal const string PeopleDitherDiscard = @"
    float h = fract(sin(dot(floor(VERTEX_MODEL * 37.0), vec3(12.9898, 78.233, 37.719))) * 43758.5453);
    if (h < max(state.z * (0.5 + 0.5 * v_m1.b), state.w)) discard;";

    // The body overrides (spec 5.11), after LitFragmentBody. The glint term is computed only while a glint is on
    // (glint.z > 0): it needs the fragment's model-space position, which the shared vertex() does not pass down (spec
    // 5.11 forbids a people line in PeopleSolid's vertex()), so it is recovered from VERTEX through the inverse model
    // matrix - exact under the body node's squash and scale, and paid only by the few glinting pixels. Its mask selects
    // the one armor slot holding the highest rung (D51): CUSTOM0.a is slot code / 8 (spec 5.5 step 4), so
    // v_m0.a * 8 is the code within an 8-bit step, and the base body's 0 never matches a slot (codes start at 1).
    // F4: people_exempt is the share of the pixel the reflection clamp leaves alone (GroundFragment): 0 on the lite
    // variants, the glimmer line and the sparkles on the detail ones (DetailFragment sets it).
    internal const string PeopleBodyOverrides = @"
    BACKLIGHT = vec3(0.0);
    float people_exempt = 0.0;
    float people_glint = 0.0;
    if (glint.z > 0.0) {
        vec3 people_mp = (inverse(MODEL_MATRIX) * (INV_VIEW_MATRIX * vec4(VERTEX, 1.0))).xyz;
        people_glint = glint.z * glint_band(people_mp.y / max(span, 1e-3), fx.y, glint.x, glint.y)
                     * step(abs(v_m0.a * 8.0 - glint.w), 0.5);
    }
    EMISSION = flash.rgb * flash.a + rim.rgb * rim.a * fres
             + mark.rgb * mark.a * mark_light * pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), mark_power)
             + hum.rgb * step(0.5, v_m0.r) * hum.a * hum_emit * mix(hum_min, 1.0, 0.5 + 0.5 * sin(6.2831853 * hum_hz * fx.y))
             + glint_color * glint_emit * people_glint;
";

    // The held overrides (spec 5.11 PeopleHeld): the same terms, with the held glint mask (CUSTOM0.a is 1 on every body,
    // trim and hum vertex of a held item and 0 on its grip, haft and void, spec 5.6) and the band sweeping the item's
    // local +X over its length (glint.w, tiles), from the grip end to the tip. A held item's mark.a is 0 (the mark is the
    // body's), so the mark term is there only so the two override blocks stay one shape.
    internal const string PeopleHeldOverrides = @"
    BACKLIGHT = vec3(0.0);
    float people_exempt = 0.0;
    float people_glint = 0.0;
    if (glint.z > 0.0) {
        vec3 people_mp = (inverse(MODEL_MATRIX) * (INV_VIEW_MATRIX * vec4(VERTEX, 1.0))).xyz;
        people_glint = glint.z * glint_band(people_mp.x / max(glint.w, 1e-3), fx.y, glint.x, glint.y)
                     * step(0.5, v_m0.a);
    }
    EMISSION = flash.rgb * flash.a + rim.rgb * rim.a * fres
             + mark.rgb * mark.a * mark_light * pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), mark_power)
             + hum.rgb * step(0.5, v_m0.r) * hum.a * hum_emit * mix(hum_min, 1.0, 0.5 + 0.5 * sin(6.2831853 * hum_hz * fx.y))
             + glint_color * glint_emit * people_glint;
";

    // PeopleSolid (spec 5.11): opaque, lit, shadow-casting surface 0 of every assembled look.
    internal const string PeopleSolidCode = LitHeader + Common + PeopleUniforms + PeopleVertex + @"
void fragment() {" + LitFragmentBody + PeopleBodyOverrides + GroundFragment + @"}
";

    // PeopleDither (spec 5.11): PeopleSolid plus BodyDither's discard, swapped onto surface 0 only while the view switch
    // dithers the body in (D43: state.w from PersonFrame.Dither01). Because the discard reads instance uniforms in
    // fragment(), Godot runs this fragment in the shadow pass too, as it does for the enemies' dither.
    internal const string PeopleDitherCode = LitHeader + Common + PeopleUniforms + PeopleDitherVertex + @"
void fragment() {" + PeopleDitherDiscard + LitFragmentBody + PeopleBodyOverrides + GroundFragment + @"}
";

    // PeopleHeld (spec 5.11): the same lit model for the unskinned held items (weapons, shields, tools, props, the arrow).
    // Skinning is a property of the mesh, not of the shader: a held mesh simply carries no bone arrays.
    internal const string PeopleHeldCode = LitHeader + Common + PeopleUniforms + PeopleVertex + @"
void fragment() {" + LitFragmentBody + PeopleHeldOverrides + GroundFragment + @"}
";

    // Glyph (spec 5.6, 5.11): unshaded and emissive, depth-tested (the default) so a glyph on the far flat of a blade is
    // hidden by the blade. An unshaded spatial shader outputs ALBEDO alone and drops EMISSION (measured on 4.7.1 Forward+,
    // BodyShaders' MissBody note), so "emissive" is ALBEDO at glyph_emit times the linear glyph colour: above 1.0 it is HDR
    // and the environment's glow carries it, which is what an emission would do. Two-sided because a glyph is a flat inlay
    // seen from either side of the item; no shadow, because an inlay 0.002 off the surface would only shadow the item it is
    // drawn on. A refused glyph (spec 7.5) is hidden on its node, so the shader needs no strength.
    internal const string GlyphCode = @"
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled;
uniform vec3 glyph_color = vec3(0.0);
uniform float glyph_emit = 0.0;
void fragment() {
    ALBEDO = glyph_color * glyph_emit;
}
";

    // =================================================================================================================
    // Revision 4: the DETAIL variants (people spec 5.12.4, 5.12.7; task F2e; API.md R1-R4 and B1-B10)
    // =================================================================================================================
    //
    // WHY NEW VARIANTS AND NOT A CHANGED PeopleSolid. The detail levels (LOD-H, LOD-V, held V and LOD0) carry the people
    // channels (CUSTOM2, CUSTOM3, TANGENT, UV/UV2; D168), and LOD1, LOD2 and every enemy do not. A shader that reads an
    // attribute its mesh lacks reads zeros, and a lite mesh drawn by a detail material would show a "no region" chart as
    // region 0 and a zero tangent as a broken grain; and the lite variants are held byte-identical (spec 5.12.7: "the lite
    // people variants unchanged", PeopleShaderSourceTests pins their text). So the detail path is three NEW variants,
    // composed exactly as the lite ones are (LitHeader + Common + PeopleUniforms + DetailUniforms + vertex + fragment), and
    // PersonBody picks the material per LOD mesh (the mesh says whether it carries the channels: PeopleAssets).
    //
    // THE FRAGMENT ORDER. LitFragmentBody (the enemies' lit model, unchanged), then the people overrides (no back light,
    // the people emission), then DetailFragment, which only MODULATES what they wrote: the albedo VALUE (never its hue:
    // INK and the surface patterns are value factors, spec 3.7.4, C1), ROUGHNESS (Toksvig), NORMAL (the surface gradient),
    // RIM (the family sheen), CLEARCOAT, ANISOTROPY, and AO. It never writes EMISSION: INK never emits (C1, T57), the
    // people overrides own the light the body gives off.
    //
    // NO CLOCK. Nothing in the detail block reads TIME (D53: a body's clock is fx.y, from the CPU); per-piece phases would
    // come from pieceHash (CUSTOM1.b). INK is static: no animated pattern, no shimmer by time (C5).

    // The detail uniforms (spec 5.12.4, D176): every number the block reads, so nothing is a literal in GLSL that config owns.
    //   people_detail     THE GLOBAL quality switch (5.12.7): scales every detail amplitude, 1 at full detail, 0 for an A/B
    //                     capture or a graphics option. A global uniform must be REGISTERED before any shader that names it
    //                     is built (RV4R-32); Configure's first statement does that (B8).
    //   detail_atlas      the Texture2DArray of PeopleAtlas (Core's bytes and mips), anisotropic mipmapped and repeating (R4).
    //   ink_regions       the look's (or item's) INK region table, InkRegions.Pack's MaxRecords x 12 floats as
    //                     PD_INK_VEC4S vec4: record r is vec4s 3r (u0, u1, v0, v1), 3r+1 (kind code, pattern code, role
    //                     code, period) and 3r+2 (contrast, inset, wrap, surface code): the wrap (JF) is the u of one turn
    //                     of the record's chart, 0 on an open chart, so pd_inside tests u, u + wrap and u - wrap and a
    //                     record across the chart's theta seam is drawn on both sides of it; the surface code (FW1,
    //                     request F2b-3) is 1 + the fixed swatch's index, 0 for a value-only record. A full-chart record
    //                     (InkRegions.FieldEverywhere: every bound at the 1e6 sentinel) is inside everywhere without any
    //                     arithmetic at its edge. A per-material-instance array: one instance per look (looks are few and
    //                     cached, fact 172), because Godot has no instance-uniform arrays. FW1 (review-2 note N16): the
    //                     array and every region test take their size from InkRegions.MaxRecords when the variant is
    //                     composed (InkRegions.ComposeShader replaces PD_INK_VEC4S, PD_INK_RECORDS and PD_INK_MISS), so no
    //                     literal count is left here to drift from the table; a vertex whose record was over the look's
    //                     cap carries PD_INK_MISS (CUSTOM3.r) or -2 (CUSTOM2.w) and draws the marked colour (D21).
    //   role_table        F4 (PLAN row F4; it replaces FW1's ink_surface[3] and ink_surface_finish[3]): the look's COLOUR
    //                     ROLES, LookFinish.MaxRoles of them (PD_ROLES), each the role's linear albedo in rgb and in w 1 +
    //                     its finish slot (0: no role, drawn as the miss). A record with a surface code s draws role s - 1
    //                     where its line is on, under the same desaturate and lean as the body; its first rows are FW1's
    //                     fixed roles (thread, fur_dark, fur_light, in material-palette.json `fixed` order), so a record
    //                     packed before F4 draws its swatch exactly as it did (edge.leather's contrast stitching from T3).
    //   finish_rows       F4: the look's FINISH SLOTS, LookFinish.MaxSlots x LookFinish.Vec4sPerSlot vec4 (PD_FINISH_VEC4S;
    //                     Core's FinishSlot): (variation.amount, wear.edge, glimmer, clearcoat), (tarnish rgb, wear.tarnish),
    //                     (film rgb, film), (the INK-surface roughness, specular, metallic; the metal lift), and FL's fifth,
    //                     (the lift's f0 target, linear rgb; a spare 0). The stride is PD_FINISH_VEC4S / (PD_FINISH_LAST + 1),
    //                     so a slot that grows a vec4 moves no literal here. Slot 0 is the identity (zeros):
    //                     every term off. A surface family draws the slot family_pbr.w - 1 names; a colour role the slot its
    //                     w - 1 names, and where its record is on it takes that slot's INK-surface finish (FW1's thread is
    //                     matte cloth on boiled leather, not a dark mirror of the sky), slot 0 keeping the host's.
    //   tier_finish       F4: per tier 1-4 the factors tier moves the terms by (variation, tarnish, glimmer) and the
    //                     sparkle density (PROPOSAL 3.5); an untiered piece takes (1, 1, 1, 0).
    //   term_scale        F4: the terms' lengths in tiles (LookFinish): the element pitch of a surface with no field
    //                     pattern, the tarnish blot period, the sparkle cell, the glimmer line width (the wear band 2x).
    //   term_shape        F4: the terms' presentation numbers: the value lift of bare metal at a worn edge, the roughness
    //                     of the glimmer line and of a sparkle, a sparkle's radius in its cell.
    //   variation_phase   F4: variation.phase (jitter kind, the seed's alone): which elements the hash makes darker.
    //   iridescence       F4: the film's hue turns from face-on to grazing.
    //   family_resp       FW1: one vec4 per sub-class beside family_pbr: x the family's cavity light share (material-palette.json
    //                     pbr cavityLight, AO_LIGHT_AFFECT: 0.3 for a closed surface, more for mail, whose ring holes take
    //                     the sun too); FW3b: y the row grain's period in tiles (pbr grainPeriod; 0 none), z its depth
    //                     (grainContrast), w the cavity colour's share of a full cavity (cavityMix).
    //   family_tint       FW3b (the owner's rule 2: colour and coloured texture for readability): per sub-class, rgb the linear
    //                     tint the family's albedo is multiplied by (pbr tint), w 1 where the family has a LOOK (PbrRow.HasLook;
    //                     0: no tint, so a material made before the rows arrive draws the albedo untouched, never black, and
    //                     a family without a look - skin, every race's identity colours - is never capped by look_sat_cap).
    //                     A villager's material holds the MUTED table (PbrRow.LookHexes: each tint through RoleTints.Mute).
    //   family_cavity     FW3b: per sub-class, rgb the linear colour seen in the family's pattern cavities and its row grain
    //                     (pbr cavity: mail's ring holes show the warm coat beneath), w 1 where the family has one (0: the
    //                     cavity and the grain darken the tinted albedo instead). A villager's material holds it muted.
    //   look_sat_cap      FW3b's second pass: the HSV saturation (sRGB) the family's look is capped at: 1 (none) for a player's
    //                     look, the muted rule's maxSaturation (0.45) for a villager's, so D20's transform applies AFTER the
    //                     tint (D188, R6) and T9's cap holds on every drawn pixel (LookAssembler.CapSaturation is the bake's).
    //   family_pbr        one vec4 per CUSTOM3.g sub-class (SurfaceChart.SubClasses order; 16 slots): sheen, clearcoat,
    //                     anisotropy, and 1 + the family's finish slot where the family has a row (F4: 1 is slot 0, the
    //                     identity; 0: the marked family, drawn as the miss, D21).
    //   pattern_rows      one vec4 per pattern code (InkRegions.PatternCode: the field patterns, then the motifs; F4:
    //                     PD_PATTERNS of them, InkRegions.PatternCount, so a pattern word added as data gets its row):
    //                     x the atlas layer (-1 analytic), y the RMS slope of the unfiltered pattern (the Toksvig scale),
    //                     z its grain anisotropy, w the analytic shape code (0 none; see pd_analytic).
    //   pattern_scale     per pattern code, x the texture tiles ONE period spans: a layer holds many cells of its pattern
    //                     (F2d's DetailAtlas.PeriodTexels: a mail ring is 32 texels of 256), so the chart is sampled at
    //                     u / period x U / Size (one period = U texels, the same along v: a cell is square in texels and a
    //                     tall cell is several periods high); 1 for an analytic pattern, whose formula has one period per
    //                     unit. Without it the sampler would squeeze a whole tile of cells into one period and the mips
    //                     would wash the pattern to its mean at every distance (F2e's first sheet). F4 fix: y the layer's
    //                     ELEMENT LATTICE (DetailAtlas.ElementKinds: 0 the period cell, 1-2 a 4-in-1 ring riveted / butted,
    //                     3 a scale, 4 a lamellar plate) and z its U in texels (Size for an analytic pattern), so the
    //                     per-element variation steps at the ring the texel is drawn from, not at the period cell. A vec4
    //                     costs what the float did: std140 pads every array element to 16 bytes.
    //   ink_roles         one vec4 per ink role code (GearGrammar.InkRoles order): x the value factor, y 1 on a player-only
    //                     role (ink.bright), z 1 on a brightening role (capped at bright_luma_cap); F4: w the ROUGHNESS
    //                     factor where the role is on (0: none). Request P1-2-3: every value factor below 1 darkens, so an
    //                     ornament field drawn in any ink.* role read as holes in the blade; a field that changes the
    //                     finish (roughness) instead of the value reads as damask, never as dark cells.
    //   tier_edge         one vec4 per tier 1-4: the edge highlight (ink.edge, Q2): x its worn width (plan units),
    //                     y its held width (tiles), z its value factor, w 1 where the gated row is on.
    //   worn_unit_tiles   tiles per worn plan unit (the look's base Unit times its race's gearScale), so a worn width in
    //                     plan units meets z, which is in tiles (5.12.4).
    //   ink_bright_on     1 on a player's look (ink.bright is players only, C6), 0 on a villager's.
    //   detail_miss       the marked colour (material-palette.json flair.miss), drawn on a vertex of an unknown family.
    //   bevel_*           the convexity fake bevel (5.12.2): where the byte starts to count, where it saturates, the screen
    //                     curvature's share, and the value lift on a convex edge.
    //   detail_fade_on    1 in the game. The details sheet sets 0 to capture the UNFILTERED reference that B3's
    //                     mean-preserving check compares against (the analytic terms unfaded, an atlas field read at
    //                     mip 0 with no Toksvig term: what the pattern would alias to, averaged over jittered frames);
    //                     no game path writes it.
    internal const string DetailUniforms = @"
global uniform float people_detail;
uniform sampler2DArray detail_atlas : filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec4 ink_regions[PD_INK_VEC4S];
uniform vec4 role_table[PD_ROLES];
uniform vec4 finish_rows[PD_FINISH_VEC4S];
uniform vec4 tier_finish[4];
uniform vec4 term_scale = vec4(0.06, 0.05, 0.012, 0.004);
uniform vec4 term_shape = vec4(0.25, 0.06, 0.03, 0.18);
uniform float variation_phase = 0.0;
uniform float iridescence = 0.0;
uniform vec4 family_pbr[16];
uniform vec4 family_resp[16];
uniform vec4 family_tint[16];
uniform vec4 family_cavity[16];
uniform float look_sat_cap = 1.0;
uniform vec4 pattern_rows[PD_PATTERNS];
uniform vec4 pattern_scale[PD_PATTERNS];
uniform vec4 ink_roles[7];
uniform vec4 tier_edge[4];
uniform float worn_unit_tiles = 1.0;
uniform float ink_bright_on = 0.0;
uniform vec3 detail_miss = vec3(1.0, 0.0, 1.0);
uniform float bright_luma_cap = 0.45;
uniform float clearcoat_roughness = 0.3;
uniform float bevel_c0 = 0.52;
uniform float bevel_c1 = 0.70;
uniform float bevel_k = 0.02;
uniform float bevel_value = 1.10;
uniform float detail_fade_on = 1.0;
uniform float edge_held = 0.0;
varying vec4 v_c2;
varying flat float v_border;
varying flat float v_field;
varying flat float v_family;
varying vec2 v_c3ba;
varying vec3 v_bindp;
varying vec3 v_bindn;
float pd_slope_variance(float averaged_length) {
    float l = clamp(averaged_length, 0.0, 1.0);
    return 1.0 - l * l;
}
float pd_toksvig_roughness(float roughness, float slope_variance) {
    if (!(slope_variance > 0.0)) return roughness;
    float a = roughness * roughness;
    return min(1.0, max(roughness, sqrt(sqrt(a * a + slope_variance))));
}
vec3 pd_octa(vec2 e) {
    vec3 n = vec3(e, 1.0 - abs(e.x) - abs(e.y));
    if (n.z < 0.0) n.xy = (1.0 - abs(n.yx)) * vec2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    return normalize(n);
}
vec3 pd_bind_normal(float packed) {
    uint bits = floatBitsToUint(packed);
    if ((bits & 8388608u) == 0u || (bits & 1073741824u) != 0u) return vec3(0.0);
    uint d = (bits & 8388607u) | (((bits >> 24u) & 63u) << 23u) | ((bits >> 31u) << 29u);
    return pd_octa(vec2(float(d >> 15u), float(d & 32767u)) / 32767.0 * 2.0 - 1.0);
}
vec3 pd_analytic(int shape, vec2 p) {
    float t = 6.2831853;
    if (shape == 1) return vec3(-t * sin(t * p.x), 0.0, cos(t * p.x));
    if (shape == 2) {
        float a = t * (p.x + p.y);
        float b = t * (p.x - p.y);
        return vec3(-0.5 * t * (sin(a) + sin(b)), -0.5 * t * (sin(a) - sin(b)), 0.5 * (cos(a) + cos(b)));
    }
    if (shape == 3) return vec3(0.0, -t * sin(t * p.y), cos(t * p.y));
    if (shape == 4) return vec3(0.0, 0.0, 1.0);
    if (shape == 5) return vec3(0.0, 0.0, step(abs(fract(p.y) - 0.5), 0.25) * 2.0 - 1.0);
    if (shape == 6) return vec3(0.0, 0.0, cos(t * (p.x + p.y)));
    if (shape == 7) return vec3(0.0, 0.0, cos(t * 8.0 * atan(p.y - 0.5, p.x - 0.5) / t));
    if (shape == 8) {
        vec2 f = fract(p) - 0.5;
        float r = length(f);
        float d_in = step(r, 0.32);
        vec2 g = -f / max(sqrt(max(0.1024 - r * r, 0.0)), 0.12) * d_in;
        return vec3(g, d_in);
    }
    return vec3(0.0);
}
float pd_dot_ring(vec2 p) {
    vec2 f = fract(p) - 0.5;
    return 1.0 - clamp(abs(length(f) - 0.32) / 0.08, 0.0, 1.0);
}
uint pd_mix(uint x) {
    x ^= x >> 16u;
    x *= 2146121005u;
    x ^= x >> 15u;
    x *= 2221713035u;
    x ^= x >> 16u;
    return x;
}
float pd_hash01(uint a, uint b, uint c) {
    return float(pd_mix(a ^ pd_mix(b ^ pd_mix(c))) >> 8u) / 16777216.0;
}
uint pd_cell(vec2 e) {
    ivec2 c = ivec2(floor(e));
    return uint(c.x) ^ (uint(c.y) * 2654435761u);
}
float pd_tube(float d, float r) {
    float t = d / r;
    return t >= 1.0 ? 0.0 : sqrt(1.0 - t * t);
}
vec2 pd_element(int k, vec2 q, float u) {
    if (k == 1 || k == 2) {
        int row = int(floor(q.y / 16.0));
        float best = 0.0;
        vec2 own = vec2(0.0);
        for (int r = row - 2; r <= row + 2; r++) {
            bool odd = (r & 1) != 0;
            float sh = odd ? 16.0 : 0.0;
            int col = int(floor((q.x - sh) / 32.0));
            for (int c = col - 1; c <= col + 1; c++) {
                float dx = q.x - (float(c) * 32.0 + 16.0 + sh);
                float dy = q.y - (float(r) * 16.0 + 8.0);
                float wire = pd_tube(abs(sqrt(dx * dx + dy * dy) - 11.5), 3.2);
                float jx = dx - 11.5;
                float head = k == 1 ? pd_tube(sqrt(jx * jx * 0.6 + dy * dy), 3.6) : 0.0;
                if (wire <= 0.0 && head <= 0.0) continue;
                float tilt = 0.16 * dy / 11.5 * (odd ? 1.0 : -1.0);
                float z = wire > 0.0 ? 0.1 + (0.72 + tilt) * wire : 0.0;
                if (k == 1) z = max(z, 0.3 + 0.62 * head);
                else if (dx > 0.0 && abs(dy) < 1.2 && wire > 0.0) z = 0.1 + 0.2 * wire;
                if (z > best) { best = z; own = vec2(float(c), float(r)); }
            }
        }
        if (best > 0.0) return own;
    } else if (k == 3) {
        int row = int(floor(q.y / 16.0));
        for (int r = row - 2; r <= row + 2; r++) {
            float sh = (r & 1) != 0 ? 16.0 : 0.0;
            int col = int(floor((q.x - sh) / 32.0));
            for (int c = col; c <= col + 1; c++) {
                float dx = q.x - (float(c) * 32.0 + sh);
                if (abs(dx) > 16.0) continue;
                float cy = float(r) * 16.0;
                if (q.y > cy + sqrt(256.0 - dx * dx) || q.y < cy - 24.0) continue;
                return vec2(float(c), float(r));
            }
        }
    } else if (k == 4) {
        int row = int(floor(q.y / 64.0));
        for (int r = row - 1; r <= row; r++) {
            float top = float(r) * 64.0;
            if (q.y < top || q.y > top + 70.0) continue;
            float sh = (r & 1) != 0 ? 8.0 : 0.0;
            return vec2(floor((q.x - sh) / 16.0), float(r));
        }
    }
    return floor(q / u);
}
float pd_rampint(float x, float k) {
    return x <= 0.0 ? 0.0 : (x * k <= 1.0 ? 0.5 * k * x * x : x - 0.5 / k);
}
float pd_vnoise(vec2 p, uint a) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float n00 = pd_hash01(a, pd_cell(i), 977u);
    float n10 = pd_hash01(a, pd_cell(i + vec2(1.0, 0.0)), 977u);
    float n01 = pd_hash01(a, pd_cell(i + vec2(0.0, 1.0)), 977u);
    float n11 = pd_hash01(a, pd_cell(i + vec2(1.0, 1.0)), 977u);
    return mix(mix(n00, n10, f.x), mix(n01, n11, f.x), f.y);
}
PD_METAL_TOWARD_FN
vec3 pd_hue(vec3 c, float a) {
    vec3 k = vec3(0.57735027);
    float ca = cos(a);
    return max(c * ca + cross(k, c) * sin(a) + k * dot(k, c) * (1.0 - ca), vec3(0.0));
}
float pd_inu(vec4 b, float u, float fw) {
    return clamp(smoothstep(b.x - fw, b.x + fw, u) - smoothstep(b.y - fw, b.y + fw, u), 0.0, 1.0);
}
float pd_inside(vec4 b, float wrap, vec2 uv) {
    if (b.x <= -5e5 && b.y >= 5e5 && b.z <= -5e5 && b.w >= 5e5) return 1.0;
    vec2 fw = max(fwidth(uv), vec2(1e-6));
    float inv = smoothstep(b.z - fw.y, b.z + fw.y, uv.y) - smoothstep(b.w - fw.y, b.w + fw.y, uv.y);
    float inu = 1.0;
    if (b.x < b.y) {
        inu = pd_inu(b, uv.x, fw.x);
        if (wrap > 0.0) inu = max(inu, max(pd_inu(b, uv.x + wrap, fw.x), pd_inu(b, uv.x - wrap, fw.x)));
    }
    return clamp(inv, 0.0, 1.0) * inu;
}
";

    // The detail vertex lines, after VertexBody (5.12.7: "the vertex passes CUSTOM2 and CUSTOM3 into varyings after
    // VertexBody"). The two region indices and the family byte go through FLAT varyings: an interpolated float would
    // blend two record ids across a triangle and the provoking vertex would stair-step a region border (5.12.4); the
    // borders themselves are drawn from the interpolated (u, v) and z, never from an index. The bind normal is unpacked
    // HERE, from UV2.y's bits (SurfaceChart.PackFinite30's layout: bit 23 set, bit 30 clear; API.md R2), never passed
    // through an interpolated varying as raw bits; a vertex with no bind normal (a loft, LOD0) unpacks to zero and the
    // fragment samples its chart instead. UV, UV2.x are the bind-space position (blobs and slabs, D177).
    internal const string DetailVertexLines = @"
    v_c2 = CUSTOM2;
    v_border = CUSTOM2.w;
    v_field = CUSTOM3.r * 255.0;
    v_family = CUSTOM3.g * 255.0;
    v_c3ba = CUSTOM3.ba;
    v_bindp = vec3(UV, UV2.x);
    v_bindn = pd_bind_normal(UV2.y);
";

    internal const string PeopleDetailVertex = @"
void vertex() {" + VertexBody + DetailVertexLines + @"}
";

    internal const string PeopleDetailDitherVertex = @"
varying vec3 VERTEX_MODEL;
void vertex() {
    VERTEX_MODEL = VERTEX;" + VertexBody + DetailVertexLines + @"}
";

    // THE DETAIL BLOCK (5.12.7), in order:
    // 1. AO THROUGH AO (FP's probe 3, API.md B5). LitFragmentBody multiplied the albedo by the baked AO (the enemies'
    //    model, unchanged); the detail variants re-derive the same albedo WITHOUT that multiply (the desaturate and the
    //    lean exactly as LitFragmentBody applies them) and hand the AO to Godot's AO with AO_LIGHT_AFFECT 0.3 (FW1: the
    //    family's cavity light share, family_resp, 0.3 unless its row says otherwise: mail's ring holes), so baked
    //    contact darkens the ambient and only partly the sun; Godot 4.4.1 takes min(material AO, SSAO), so the two never
    //    stack. BACKLIGHT stays the overrides' zero.
    // 2. THE FAMILY. CUSTOM3.g (SurfaceChart.PackSubClassTier): bits 0-3 the surface family, bits 4-5 the tier - 1, bit 6
    //    set on a tiered piece. An untiered (legacy, Tier 0) piece gets no tier-driven ink.edge and no clearcoat. A family
    //    with no pbr row is drawn as the miss: loud, never a borrowed response.
    // 3. THE FIELD REGION (CUSTOM3.r): a surface pattern (codes 0-16) is MEAN-PRESERVING (its value modulation is centred
    //    on the layer's own 1x1 mip, R3, or on the analytic mean 0), so the LOD0 -> LOD1 swap changes nothing visible; an
    //    ornament motif field (codes 17-28) is INK, a value factor of its ink role. An ATLAS sample is NEVER faded by
    //    footprint (B1): the GPU's mips filter it, and the gradient its mip has lost returns as roughness through the one
    //    Toksvig law (pd_slope_variance, pd_toksvig_roughness: the GLSL mirrors of DetailAtlas.SlopeVarianceOf and
    //    ToksvigRoughness). An ANALYTIC term is faded by its footprint, amplitude x (1 - smoothstep(0.5, 1, fwidth(p))),
    //    and the slope it removes returns through the same law, so the faded mail-or-quilt reads as the roughness of a
    //    surface too fine to see, never as an ad-hoc brightening (probe 5's 10-20 luma error, B1-B3). Blob and slab
    //    vertices sample biplanar in BIND space (D177): the pattern rides the skin and never swims at a joint. The
    //    texel reading is F2d's: B the height (its value modulation centred on the 1x1 mip, and its cavity 1 - c(1 - B)
    //    taken into AO by min, which filters to exactly the tail occlusion LOD1 bakes, DetailAtlas.TailOf); RG the tile
    //    slope as 128 + 127 s, perturbing the normal by c s. An analytic profile's cavity is 1 - c/4 (1 - h), whose mean
    //    is the analytic tail (DetailAtlas.AnalyticCavity). The Toksvig law is F2d's to the expression:
    //    min(1, max(r, sqrt(sqrt(r^4 + variance)))).
    // 4. THE BORDER REGION (CUSTOM2.w): a border is drawn round z = inset, a band between v0 and v1, both with fwidth
    //    edges, so a trim line stays pixel-exact along a cut where no vertex lies on the edge (T98).
    // 5. THE EDGE HIGHLIGHT (ink.edge, Q2) along the signed edge distance z, on tiered pieces from the gated tier, and the
    //    convexity fake bevel (the byte plus the screen curvature: a Surface-Nets hem reads finished, 5.12.2).
    // 5b. THE FAMILY'S LOOK (FW3b; the owner's CP1 answer on mail, "you can color and you can texture and you can texture
    //    with color", rule 2, which supersedes "never recolour mail"): the family's tint (a value and hue step for the
    //    whole coat), then the colour seen in its pattern's cavities (pd_hole, the atlas height's depth, or the analytic
    //    profile's) mixed in by the family's cavity share, and its row grain along the chart's v drawn in that same colour.
    //    The cavity term rides the atlas sample, so at distance it filters to exactly its mean (the coat's average of ring
    //    and hole); the grain is band-limited and fades to its MEAN (35/128 of its depth, the mean of the trough profile
    //    cos^8), never to zero, so neither jumps with distance, and LookAssembler bakes the same mean into LOD1 and LOD2
    //    (FamilyLookMean), so the swap does not pop either. A family with no row is untouched (w 0 in each array). This is
    //    the FAMILY's colour, set once per surface family; INK stays a value factor of its role (C1). On a VILLAGER's
    //    material (DetailInstance muted) the tint and cavity tables are muted and the composed colour is capped at
    //    look_sat_cap: D20 after the tint (D188, R6), the same arithmetic LookAssembler bakes at LOD1 and LOD2.
    // 6. THE WRITES: the value onto ALBEDO (bright roles capped at the luma cap, C3), the gradient onto NORMAL, the
    //    Toksvig roughness, the family sheen as RIM (never below the body's own rim fx.w, which LOD1 and LOD2 draw, so the
    //    swap does not pop), clearcoat ramped in over tiers 3-4 (a garnish, B6), anisotropy along the TANGENT (whose w is
    //    constant per part, R1). Every amplitude is scaled by people_detail.
    //
    // F4 (review4 PLAN row F4; PROPOSAL 3.4, 3.5, 4.5; the owner's 2026-11-01 direction and A3): THE FINISH TERMS, static
    // (no clock: C5, D53) and each FADED BY ITS FOOTPRINT with the one law of step 3's analytic terms,
    // 1 - smoothstep(0.5, 1, footprint) in periods per pixel (Core's FinishTerms.FootprintFade), so at the far rung none of
    // them aliases or shimmers and the far read rests on outline and value masses (PROPOSAL 3.6). Each reads its amount
    // from the pixel's FINISH SLOT (family_pbr.w - 1: finish_rows' four vec4, pd_k0-pd_k3) times its TIER factor
    // (tier_finish, pd_tt), and each sits inside a branch on that amount: at the identity (every slot zero, Core's
    // LookFinish.Identity) no branch is taken and the block draws exactly what it drew before F4.
    //  a. VARIATION PER ELEMENT (A3: "slight variations in color, tarnish, and texture throughout"): each element takes the
    //     value 1 + amount (2h - 1), h the INTEGER hash (pd_hash01, Core's FinishTerms.Hash01 to the bit) of the piece
    //     (pieceHash, CUSTOM1.b), the element and the seed's variation_phase: neighbours differ, two seeds choose different
    //     elements, and tier only scales the amount (never below 0.4 of T1's, LookFinish.Validate). The ELEMENT is what the
    //     eye counts: on a field pattern, the ring, scale or plate the texel is DRAWN from (pd_element, the mirror of the
    //     generator's own owner rule, DetailAtlas.ElementOf, taken in the coordinates the atlas was sampled in: the chart,
    //     or the dominant projection on the triplanar path), so a ring never steps in value through its own wire; on a
    //     surface with no field pattern, the PIECE (a lame, a splint: the mesh stream carries no lame index yet, request
    //     F4-3), so no pitch is invented. It is a hard-edged step (floor + hash), which aliases and crawls under motion well
    //     before one element per pixel, so it fades an octave EARLIER than the band-limited terms: from 4 pixels per element
    //     to 2 (term_scale.x is a pieceless element's nominal size, read by that fade alone). Zero-mean, so it fades to the
    //     element's own value.
    //  b. EDGE WEAR: bare metal at convex rims (the convexity byte, as the fake bevel) and along cut edges (a band of
    //     2 x term_scale.w in z, faded by fwidth(z)): lighter (term_shape.x), smoother, and it lifts the tarnish, the film
    //     and the lacquer off ("the metal still reads at worn edges, rims and fittings").
    //  c. THE GLIMMER LINE (the owner: "a slight glimmer on the edge"): a specular line term_scale.w wide along declared
    //     edges (z), roughness term_shape.y and full specular, faded by fwidth(z) / width; with the tier's sparkle density,
    //     STATIC SPARKLES: one possible disc per term_scale.z cell, lit where the cell hash is under the density, each with
    //     its own tilted normal at roughness term_shape.z, so the lit model's own N.H makes a few of them catch the light
    //     (no EMISSION, no clock: they move only as the body and the camera do). Both are exempt from the reflection clamp
    //     (people_exempt), so they catch the full sky.
    //  d. PHYSICAL F0 AS A LIFT (checkpoint A decision 3), BY THE ONE RULE (Core's MetalLift; FL, question 7): a metal's
    //     albedo, which Godot reads as its F0, is gained by 1 + k (k the slot's metal lift x METALLIC), keeping the bake's
    //     value structure, then moved toward the slot's f0 hue by k / (1 + k) (pd_metal_toward, the text MetalLift.cs
    //     composes in through PD_METAL_TOWARD_FN): steel reads its own near-neutral reflectance, never its albedo's blue
    //     raised. A slot with no f0 target keeps the gain alone (F4's rule).
    //  e. THE FILM (the owner: "a blue-ish hue"): the slot's tint moves the hue at the surface's own value (its luma kept),
    //     turned by iridescence over 1 - N.V; the turn's fade is fwidth of that angle term, so a silhouette never rings.
    //  f. TARNISH (coloured per material): the slot's colour in the surface's occlusion (the AO just composed: baked AO,
    //     the pattern's cavity, the inter-layer contact) broken by value noise of term_scale.y period, rougher, and off
    //     where the edge is worn. The weight is CLAMPED, so it fades to the clamped term's own mean, not to the clamp of the
    //     noise's mean: on open metal (AO 1) the near weight is ta (blot - 0.5) where positive, mean about ta / 8, and
    //     clamping the faded noise (0.5) would give 0, dropping the tarnish at range ("form changes by distance, never
    //     presence"). pd_rampint integrates the clamp over a blot taken as uniform on [0, 1] (its mean and range; the
    //     value noise is somewhat narrower, so the far weight is a slight overestimate, never a loss).
    //  g. CLEARCOAT AT ANY TIER: the slot's lacquer clearcoat, beside step 6's T3-T4 garnish (the larger wins), so a T1
    //     lacquer is glossy.
    //  h. THE ROLE TABLE: a record's surface code draws its look's colour role (role_table) and, where the role names a
    //     slot, that slot's INK-surface finish; a code with no role is the miss.
    //  i. THE DOT (analytic shape 8, Core's DetailAtlas.Dot): a disc of radius 0.32 cell with a dome normal and a dark
    //     contact ring, fading to its coverage (pi R^2) instead of to half.
    //  j. INK ROUGHNESS (request P1-2-3): ink_roles.w scales the roughness where an ink role is on.
    internal const string DetailFragment = @"
    float pd_amp = clamp(people_detail, 0.0, 1.0);
    float pd_l = dot(base, vec3(0.2126, 0.7152, 0.0722));
    ALBEDO = mix(mix(base, vec3(pd_l), state.x), lean.rgb, lean.a);
    AO = mix(1.0, COLOR.a, ao_strength);
    int pd_g = int(v_family + 0.5);
    int pd_sub = pd_g & 15;
    int pd_tier = (pd_g & 64) != 0 ? ((pd_g >> 4) & 3) + 1 : 0;
    vec4 pd_fam = family_pbr[pd_sub];
    int pd_slot = clamp(int(pd_fam.w + 0.5) - 1, 0, PD_FINISH_LAST);
    int pd_fstride = PD_FINISH_VEC4S / (PD_FINISH_LAST + 1);
    vec4 pd_k0 = finish_rows[pd_slot * pd_fstride];
    vec4 pd_k1 = finish_rows[pd_slot * pd_fstride + 1];
    vec4 pd_k2 = finish_rows[pd_slot * pd_fstride + 2];
    vec4 pd_k3 = finish_rows[pd_slot * pd_fstride + 3];
    vec4 pd_k4 = finish_rows[pd_slot * pd_fstride + 4];
    vec4 pd_tt = pd_tier >= 1 ? tier_finish[pd_tier - 1] : vec4(1.0, 1.0, 1.0, 0.0);
    AO_LIGHT_AFFECT = clamp(family_resp[pd_sub].x, 0.0, 1.0);
    float pd_seam = clamp(v_c3ba.y, 0.0, 1.0);
    vec2 pd_uv = v_c2.xy;
    float pd_z = v_c2.z;
    float pd_value = 1.0;
    float pd_bright = 1.0;
    float pd_var = 0.0;
    vec2 pd_grad = vec2(0.0);
    float pd_aniso = pd_fam.z;
    float pd_cav = 1.0;
    float pd_hole = 0.0;
    int pd_fr = int(v_field + 0.5);
    bool pd_miss = pd_fr == PD_INK_MISS || v_border < -1.5;
    vec3 pd_surf = vec3(0.0);
    vec4 pd_surf_fin = vec4(0.0);
    float pd_surf_w = 0.0;
    float pd_eper = 0.0;
    vec2 pd_es = vec2(0.0);
    int pd_ek = 0;
    float pd_eu = 256.0;
    float pd_rough = 1.0;
    vec2 pd_dotg = vec2(0.0);
    vec3 pd_bdot = vec3(0.0);
    if (pd_fr >= 0 && pd_fr < PD_INK_RECORDS) {
        vec4 pd_r0 = ink_regions[pd_fr * 3];
        vec4 pd_r1 = ink_regions[pd_fr * 3 + 1];
        vec4 pd_r2 = ink_regions[pd_fr * 3 + 2];
        int pd_pc = clamp(int(pd_r1.y + 0.5), 0, PD_PATTERN_LAST);
        vec4 pd_ps = pattern_scale[pd_pc];
        vec4 pd_pr = pattern_rows[pd_pc];
        float pd_period = max(pd_r1.w, 1e-4) / max(pd_ps.x, 1e-6);
        if (pd_pc > 0 && pd_pc < 17) {
            pd_eper = max(pd_r1.w, 1e-4);
            pd_es = pd_uv / pd_period;
            pd_ek = int(pd_ps.y + 0.5);
            pd_eu = max(pd_ps.z, 1.0);
        }
        float pd_in = pd_inside(pd_r0, pd_r2.z, pd_uv) * pd_seam;
        float pd_c = pd_r2.x * pd_amp * pd_in;
        float pd_h = 0.0;
        float pd_mask = 0.0;
        float pd_occ = 1.0;
        if (pd_pr.x >= 0.0) {
            vec4 pd_t;
            if (dot(v_bindn, v_bindn) > 0.5) {
                vec3 pd_w = v_bindn * v_bindn;
                pd_w /= max(pd_w.x + pd_w.y + pd_w.z, 1e-4);
                pd_t = texture(detail_atlas, vec3(v_bindp.zy / pd_period, pd_pr.x)) * pd_w.x
                     + texture(detail_atlas, vec3(v_bindp.xz / pd_period, pd_pr.x)) * pd_w.y
                     + texture(detail_atlas, vec3(v_bindp.xy / pd_period, pd_pr.x)) * pd_w.z;
                if (pd_eper > 0.0) pd_es = (pd_w.x >= pd_w.y && pd_w.x >= pd_w.z ? v_bindp.zy : (pd_w.y >= pd_w.z ? v_bindp.xz : v_bindp.xy)) / pd_period;
            } else if (detail_fade_on > 0.5) {
                pd_t = texture(detail_atlas, vec3(pd_uv / pd_period, pd_pr.x));
            } else {
                pd_t = textureLod(detail_atlas, vec3(pd_uv / pd_period, pd_pr.x), 0.0);
            }
            vec4 pd_tail = textureLod(detail_atlas, vec3(0.5, 0.5, pd_pr.x), 8.0);
            vec2 pd_tg = (pd_t.rg * 255.0 - 128.0) / 127.0;
            pd_h = 2.0 * (pd_t.b - pd_tail.b);
            pd_mask = pd_t.a;
            pd_occ = 1.0 - pd_c * (1.0 - pd_t.b);
            if (pd_pc < 17) {
                pd_hole = (1.0 - pd_t.b) * pd_in;
                pd_grad += pd_tg * pd_c;
                float pd_al = clamp(length(pd_tg) / max(pd_pr.y, 1e-4), 0.0, 1.0);
                pd_var += pd_c * pd_c * pd_pr.y * pd_pr.y * pd_slope_variance(pd_al) * detail_fade_on;
            }
        } else if (pd_pr.w > 0.5) {
            vec2 pd_p = pd_uv / pd_period;
            vec3 pd_a = pd_analytic(int(pd_pr.w + 0.5), pd_p);
            float pd_fade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, length(fwidth(pd_p))), detail_fade_on);
            pd_h = pd_a.z * pd_fade;
            pd_mask = 0.5 + 0.5 * pd_h;
            pd_occ = 1.0 - pd_c * 0.25 * (1.0 - pd_h);
            if (pd_pr.w > 7.5 && pd_pr.w < 8.5) {
                pd_mask = mix(0.32169908, pd_a.z, pd_fade);
                pd_occ = 1.0 - pd_c * pd_dot_ring(pd_p) * pd_fade;
                pd_dotg = pd_a.xy * pd_fade;
            }
            if (pd_pc < 17) {
                pd_hole = 0.5 * (1.0 - pd_h) * pd_in;
                pd_grad += pd_a.xy / 6.2831853 * pd_c * pd_fade;
                pd_var += pd_c * pd_c * pd_pr.y * pd_pr.y * pd_slope_variance(pd_fade);
            }
        }
        if (pd_pc < 17) {
            pd_value *= 1.0 + pd_c * pd_h;
            pd_cav = min(pd_cav, pd_occ);
            pd_aniso = max(pd_aniso, pd_pr.z * pd_in);
        } else {
            vec4 pd_rr = ink_roles[clamp(int(pd_r1.z + 0.5), 0, 6)];
            float pd_f = (pd_rr.y > 0.5 && ink_bright_on < 0.5) ? 1.0 : pd_rr.x;
            float pd_m = clamp(pd_mask, 0.0, 1.0) * clamp(pd_r2.x, 0.0, 1.0) * pd_in * pd_amp;
            if (pd_rr.z > 0.5) pd_bright *= mix(1.0, pd_f, pd_m); else pd_value *= mix(1.0, pd_f, pd_m);
            if (pd_rr.w > 0.0) pd_rough *= mix(1.0, pd_rr.w, pd_m);
            if (pd_pr.w > 7.5 && pd_pr.w < 8.5) {
                pd_grad += pd_dotg * pd_m;
                pd_cav = min(pd_cav, mix(1.0, pd_occ, pd_in));
            }
        }
    }
    int pd_br = int(v_border + 0.5);
    if (v_border > -0.5 && pd_br < PD_INK_RECORDS) {
        vec4 pd_b0 = ink_regions[pd_br * 3];
        vec4 pd_b1 = ink_regions[pd_br * 3 + 1];
        vec4 pd_b2 = ink_regions[pd_br * 3 + 2];
        int pd_kind = int(pd_b1.x + 0.5);
        float pd_bm = 0.0;
        if (pd_kind == 0) {
            float pd_fz = max(fwidth(pd_z), 1e-6);
            float pd_hw = 0.5 * max(pd_b1.w, 0.0);
            pd_bm = 1.0 - smoothstep(pd_hw - pd_fz, pd_hw + pd_fz, abs(pd_z - pd_b2.y));
        } else if (pd_kind == 1) {
            pd_bm = pd_inside(pd_b0, pd_b2.z, pd_uv);
        }
        vec4 pd_bpr = pattern_rows[clamp(int(pd_b1.y + 0.5), 0, PD_PATTERN_LAST)];
        float pd_motif = 1.0;
        if (pd_bpr.x >= 0.0) {
            int pd_bpc = clamp(int(pd_b1.y + 0.5), 0, PD_PATTERN_LAST);
            pd_motif = texture(detail_atlas, vec3(pd_uv / max(pd_b1.w, 1e-4) * pattern_scale[pd_bpc].x, pd_bpr.x)).a;
        } else if (pd_bpr.w > 0.5) {
            vec2 pd_bp = pd_uv / max(pd_b1.w, 1e-4);
            float pd_bfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, length(fwidth(pd_bp))), detail_fade_on);
            pd_motif = mix(1.0, clamp(0.5 + 0.5 * pd_analytic(int(pd_bpr.w + 0.5), pd_bp).z, 0.0, 1.0), pd_bfade);
            if (pd_bpr.w > 7.5 && pd_bpr.w < 8.5) {
                vec3 pd_bd = pd_analytic(8, pd_bp);
                pd_motif = mix(0.32169908, pd_bd.z, pd_bfade);
                pd_bdot = vec3(pd_bd.xy * pd_bfade, pd_dot_ring(pd_bp) * pd_bfade);
            }
        }
        vec4 pd_brr = ink_roles[clamp(int(pd_b1.z + 0.5), 0, 6)];
        float pd_bf = (pd_brr.y > 0.5 && ink_bright_on < 0.5) ? 1.0 : pd_brr.x;
        float pd_bw = clamp(pd_bm * mix(1.0, pd_motif, clamp(pd_b2.x, 0.0, 1.0)), 0.0, 1.0) * pd_amp;
        int pd_bs = int(pd_b2.w + 0.5);
        if (pd_bs > 0) {
            vec4 pd_role = role_table[clamp(pd_bs - 1, 0, PD_ROLE_LAST)];
            int pd_rs = clamp(int(pd_role.w + 0.5) - 1, 0, PD_FINISH_LAST);
            pd_surf = pd_role.rgb;
            pd_surf_fin = pd_rs > 0 ? vec4(finish_rows[pd_rs * pd_fstride + 3].xyz, 1.0) : vec4(0.0);
            pd_surf_w = pd_bw;
            if (pd_role.w < 0.5) pd_miss = true;
        } else if (pd_brr.z > 0.5) pd_bright *= mix(1.0, pd_bf, pd_bw); else pd_value *= mix(1.0, pd_bf, pd_bw);
        if (pd_brr.w > 0.0) pd_rough *= mix(1.0, pd_brr.w, pd_bw);
        if (pd_bpr.w > 7.5 && pd_bpr.w < 8.5) {
            pd_grad += pd_bdot.xy * pd_bw;
            pd_cav = min(pd_cav, 1.0 - clamp(pd_b2.x, 0.0, 1.0) * pd_bdot.z * pd_bw);
        }
    }
    if (pd_tier >= 1) {
        vec4 pd_te = tier_edge[pd_tier - 1];
        if (pd_te.w > 0.5) {
            float pd_ew = mix(pd_te.x * worn_unit_tiles, pd_te.y, edge_held);
            float pd_efz = max(fwidth(pd_z), 1e-6);
            float pd_e = (1.0 - smoothstep(pd_ew, pd_ew + pd_efz, abs(pd_z))) * step(-pd_efz, pd_z) * pd_amp;
            pd_bright *= mix(1.0, pd_te.z, pd_e);
        }
    }
    float pd_va = pd_k0.x * pd_tt.x * pd_amp;
    if (pd_va > 0.0) {
        vec2 pd_ec = vec2(0.0);
        float pd_efp = length(fwidth(pd_uv)) / max(term_scale.x, 1e-4);
        if (pd_eper > 0.0) {
            vec2 pd_eq = pd_es * 256.0;
            pd_ec = pd_element(pd_ek, pd_eq, pd_eu);
            pd_efp = length(fwidth(pd_eq)) / pd_eu;
        }
        float pd_vfade = mix(1.0, 1.0 - smoothstep(0.25, 0.5, pd_efp), detail_fade_on);
        float pd_vh = pd_hash01(uint(255.0 * v_m1.b + 0.5), pd_cell(pd_ec), uint(65536.0 * variation_phase));
        pd_value *= 1.0 + pd_va * (2.0 * pd_vh - 1.0) * pd_vfade;
    }
    float pd_wear = 0.0;
    if (pd_k0.y > 0.0) {
        float pd_wfz = max(fwidth(pd_z), 1e-6);
        float pd_ww = 2.0 * term_scale.w;
        float pd_wfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, pd_wfz / pd_ww), detail_fade_on);
        float pd_wband = (1.0 - smoothstep(pd_ww, pd_ww + pd_wfz, abs(pd_z))) * step(-pd_wfz, pd_z) * pd_wfade;
        pd_wear = clamp(pd_k0.y * max(smoothstep(bevel_c0, bevel_c1, v_c3ba.x), pd_wband), 0.0, 1.0) * pd_amp;
        pd_bright *= 1.0 + term_shape.x * pd_wear;
    }
    float pd_glim = 0.0;
    float pd_spark = 0.0;
    float pd_gl = pd_k0.z * pd_tt.z * pd_amp;
    if (pd_gl > 0.0) {
        float pd_gfz = max(fwidth(pd_z), 1e-6);
        float pd_gw = term_scale.w;
        float pd_glfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, pd_gfz / pd_gw), detail_fade_on);
        pd_glim = clamp(pd_gl * (1.0 - smoothstep(pd_gw, pd_gw + pd_gfz, abs(pd_z))) * step(-pd_gfz, pd_z) * pd_glfade, 0.0, 1.0);
        if (pd_tt.w > 0.0) {
            vec2 pd_sp = pd_uv / max(term_scale.z, 1e-4);
            float pd_sfw = max(length(fwidth(pd_sp)), 1e-4);
            float pd_sfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, pd_sfw), detail_fade_on);
            uint pd_sa = uint(255.0 * v_m1.b + 0.5);
            uint pd_sc = pd_cell(pd_sp);
            vec2 pd_so = vec2(pd_hash01(pd_sa, pd_sc, 4111u), pd_hash01(pd_sa, pd_sc, 4127u)) * 0.6 + 0.2;
            float pd_sd = length(fract(pd_sp) - pd_so);
            pd_spark = (1.0 - smoothstep(term_shape.w - pd_sfw, term_shape.w + pd_sfw, pd_sd))
                     * step(pd_hash01(pd_sa, pd_sc, 4099u), pd_tt.w) * clamp(pd_gl, 0.0, 1.0) * pd_sfade;
            pd_grad += (pd_so - vec2(0.5)) * 1.2 * pd_spark;
        }
    }
    people_exempt = max(pd_glim, pd_spark);
    float pd_curv = length(fwidth(NORMAL)) / max(length(fwidth(VERTEX)), 1e-5);
    float pd_bevel = clamp(smoothstep(bevel_c0, bevel_c1, v_c3ba.x) + bevel_k * pd_curv, 0.0, 1.0) * pd_amp;
    float pd_cavity = smoothstep(bevel_c0, bevel_c1, 1.0 - v_c3ba.x) * pd_amp;
    pd_bright *= mix(1.0, bevel_value, pd_bevel);
    AO = min(AO, min(1.0 - 0.5 * pd_cavity, pd_cav));
    vec4 pd_resp = family_resp[pd_sub];
    vec4 pd_ft = family_tint[pd_sub];
    vec4 pd_fc = family_cavity[pd_sub];
    float pd_grain = 0.0;
    if (pd_resp.y > 0.0) {
        float pd_gp = pd_uv.y / pd_resp.y;
        float pd_gfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, fwidth(pd_gp)), detail_fade_on);
        float pd_gc = 0.5 + 0.5 * cos(6.2831853 * pd_gp);
        pd_grain = mix(0.2734375, pd_gc * pd_gc * pd_gc * pd_gc, pd_gfade) * pd_resp.z;
    }
    float pd_into = clamp(pd_resp.w * pd_hole + pd_grain, 0.0, 1.0) * pd_amp;
    vec3 pd_tinted = ALBEDO * mix(vec3(1.0), pd_ft.rgb, pd_ft.w * pd_amp);
    vec3 pd_seen = pd_fc.w > 0.5 ? mix(mix(pd_fc.rgb, vec3(dot(pd_fc.rgb, vec3(0.2126, 0.7152, 0.0722))), state.x), lean.rgb, lean.a)
                                 : pd_tinted * 0.35;
    ALBEDO = mix(pd_tinted, pd_seen, pd_into);
    float pd_lk = pd_k3.w * clamp(METALLIC, 0.0, 1.0) * pd_amp;
    if (pd_k3.w > 0.0) ALBEDO *= 1.0 + pd_lk;
    if (pd_k3.w > 0.0) ALBEDO = pd_metal_toward(ALBEDO, pd_lk, pd_k4.rgb);
    float pd_fl = clamp(pd_k2.w * (1.0 - pd_wear) * pd_amp, 0.0, 1.0);
    if (pd_fl > 0.0) {
        vec3 pd_tn = pd_k2.rgb / max(dot(pd_k2.rgb, vec3(0.2126, 0.7152, 0.0722)), 1e-4);
        if (iridescence > 0.0) {
            float pd_ip = iridescence * (1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0));
            float pd_ifade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, fwidth(pd_ip)), detail_fade_on);
            vec3 pd_tr = pd_hue(pd_tn, 6.2831853 * pd_ip * pd_ifade);
            pd_tn = pd_tr / max(dot(pd_tr, vec3(0.2126, 0.7152, 0.0722)), 1e-4);
        }
        ALBEDO = mix(ALBEDO, dot(ALBEDO, vec3(0.2126, 0.7152, 0.0722)) * pd_tn, pd_fl);
    }
    float pd_tw = 0.0;
    float pd_ta = pd_k1.w * pd_tt.y * pd_amp;
    if (pd_ta > 0.0) {
        vec2 pd_tp = pd_uv / max(term_scale.y, 1e-4);
        float pd_tfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, length(fwidth(pd_tp))), detail_fade_on);
        float pd_ts = 2.0 * (1.0 - AO) - 0.5;
        float pd_tnear = clamp(pd_ta * (pd_ts + pd_vnoise(pd_tp, uint(255.0 * v_m1.b + 0.5))), 0.0, 1.0);
        float pd_tfar = pd_rampint(pd_ts + 1.0, pd_ta) - pd_rampint(pd_ts, pd_ta);
        pd_tw = mix(pd_tfar, pd_tnear, pd_tfade) * (1.0 - pd_wear);
        vec3 pd_tc = mix(mix(pd_k1.rgb, vec3(dot(pd_k1.rgb, vec3(0.2126, 0.7152, 0.0722))), state.x), lean.rgb, lean.a);
        ALBEDO = mix(ALBEDO, pd_tc, pd_tw);
    }
    if (look_sat_cap < 1.0 && pd_ft.w * pd_amp > 0.0) {
        vec3 pd_ms = mix(1.055 * pow(max(ALBEDO, vec3(0.0)), vec3(1.0 / 2.4)) - 0.055, 12.92 * ALBEDO, lessThan(ALBEDO, vec3(0.0031308)));
        float pd_mx = max(pd_ms.r, max(pd_ms.g, pd_ms.b));
        float pd_msat = pd_mx > 0.0 ? (pd_mx - min(pd_ms.r, min(pd_ms.g, pd_ms.b))) / pd_mx : 0.0;
        if (pd_msat > look_sat_cap) ALBEDO = srgb2lin(vec3(pd_mx) - (vec3(pd_mx) - pd_ms) * (look_sat_cap / pd_msat));
    }
    if (pd_surf_w > 0.0) {
        float pd_sl = dot(pd_surf, vec3(0.2126, 0.7152, 0.0722));
        ALBEDO = mix(ALBEDO, mix(mix(pd_surf, vec3(pd_sl), state.x), lean.rgb, lean.a), pd_surf_w);
    }
    ALBEDO *= clamp(pd_value, 0.0, 2.0);
    float pd_lum = dot(ALBEDO, vec3(0.2126, 0.7152, 0.0722));
    float pd_cap = pd_lum > 0.0 ? max(1.0, bright_luma_cap / pd_lum) : 1.0;
    ALBEDO *= pd_bright > 1.0 ? min(pd_bright, pd_cap) : pd_bright;
    NORMAL = normalize(NORMAL - (TANGENT * pd_grad.x + BINORMAL * pd_grad.y));
    ROUGHNESS = pd_toksvig_roughness(mix(ROUGHNESS, ROUGHNESS * 0.7, pd_bevel * step(float(pd_sub), 1.5)), pd_var);
    if (pd_rough != 1.0) ROUGHNESS = clamp(ROUGHNESS * pd_rough, 0.0, 1.0);
    if (pd_tw > 0.0) ROUGHNESS = mix(ROUGHNESS, max(ROUGHNESS, 0.85), pd_tw);
    if (pd_wear > 0.0) ROUGHNESS *= 1.0 - 0.4 * pd_wear;
    if (pd_glim > 0.0 || pd_spark > 0.0) {
        ROUGHNESS = mix(mix(ROUGHNESS, term_shape.y, pd_glim), term_shape.z, pd_spark);
        SPECULAR = mix(SPECULAR, 1.0, max(pd_glim, pd_spark));
    }
    RIM = max(RIM, pd_fam.x);
    CLEARCOAT = pd_fam.y * clamp(float(pd_tier) - 2.0, 0.0, 2.0) * 0.5 * pd_amp;
    if (pd_k0.w > 0.0) CLEARCOAT = max(CLEARCOAT, pd_k0.w * (1.0 - pd_wear) * pd_amp);
    CLEARCOAT_ROUGHNESS = clearcoat_roughness;
    ANISOTROPY = clamp(pd_aniso, 0.0, 1.0) * pd_amp;
    ANISOTROPY_FLOW = vec2(1.0, 0.0);
    if (pd_surf_w > 0.0 && pd_surf_fin.w > 0.5) {
        ROUGHNESS = mix(ROUGHNESS, pd_surf_fin.x, pd_surf_w);
        SPECULAR = mix(SPECULAR, pd_surf_fin.y, pd_surf_w);
        METALLIC = mix(METALLIC, pd_surf_fin.z, pd_surf_w);
    }
    if (pd_fam.w < 0.5 || pd_miss) ALBEDO = detail_miss;
";

    // THE SIGN STAMP (spec 3.9.9.1, D136; held contract item 7): the item's element sign drawn at its cartouche as a closed
    // 2D outline, r(theta) = R * polygon(facets, theta) * (1 + ripple * cos(rippleFreq * theta)) * serrate(theta), from the
    // word's ShapeProfile. The profiles reach the shader ONCE, as one uniform array of N x 8 floats (two vec4 per word,
    // because a float array may take a 16-byte stride per element in a material's uniform buffer) in visual-rows.json's
    // order (facets, ripple, rippleFreq, streaks | serration, edgeSerration, ribs, frontWidth), so the stamp, the staff's
    // focus (D185) and the swing read one table and agree by construction. FW1 (review-2 note N17): N is the LOADED rows'
    // count (Core's SignStamp.Table; InkRegions.ComposeShader writes PD_SHAPE_VEC4S and PD_SHAPE_LAST at configure), so a
    // 27th word has its own row instead of wearing row 25's outline, and a word with no row draws `missing`'s outline,
    // found by its WORD wherever it sits in the file (ShapeIndex), never by position. sign_shape is the word's row (-1: no sign); sign_cartouche is
    // (the field region index of the cartouche's part, s0, s1, R) in chart tiles: the stamp is centred at the middle of
    // that region's u span and of [s0, s1] in v, and drawn only on fragments of that region, so it never spills onto a
    // neighbouring part. By tier (the shared tiers.stamp rung): T1 a dark punched line, T2 a ring around it, T3 the relief
    // frame (geometry, the roll module: not drawn here), T4 bright-cut inside the outline (ink.bright, players only).
    // Every width is in units of R, from uniforms, so a held class's cartouche radius scales the whole stamp.
    internal const string HeldSignUniforms = @"
uniform vec4 shape_profile[PD_SHAPE_VEC4S];
uniform int sign_shape = -1;
uniform vec4 sign_cartouche = vec4(-1.0, 0.0, 0.0, 0.0);
uniform float stamp_line = 0.06;
uniform float stamp_ring = 1.35;
uniform int stamp_line_role = 0;
uniform int stamp_fill_role = 6;
float pd_stamp_r(int s, float a) {
    int o = clamp(s, 0, PD_SHAPE_LAST) * 2;
    vec4 pd_p0 = shape_profile[o];
    vec4 pd_p1 = shape_profile[o + 1];
    float facets = pd_p0.x;
    float pd_poly = facets >= 3.0 ? cos(3.14159265 / facets) / cos(mod(a, 6.2831853 / facets) - 3.14159265 / facets) : 1.0;
    float pd_rip = 1.0 + pd_p0.y * cos(pd_p0.z * a);
    float pd_teeth = max(2.0 * pd_p0.w, 8.0);
    float pd_ser = 1.0 - max(pd_p1.x, pd_p1.y) * abs(fract(a * pd_teeth / 6.2831853) * 2.0 - 1.0);
    return pd_poly * pd_rip * pd_ser;
}
";

    internal const string HeldSignFragment = @"
    int pd_sr = int(sign_cartouche.x + 0.5);
    if (sign_shape >= 0 && sign_cartouche.w > 0.0 && pd_sr >= 0 && pd_sr < PD_INK_RECORDS && int(v_field + 0.5) == pd_sr) {
        vec4 pd_s0 = ink_regions[pd_sr * 3];
        vec2 pd_sc = vec2(0.5 * (pd_s0.x + pd_s0.y), 0.5 * (sign_cartouche.y + sign_cartouche.z));
        vec2 pd_sq = (v_c2.xy - pd_sc) / sign_cartouche.w;
        float pd_srad = length(pd_sq);
        float pd_sd = pd_srad - pd_stamp_r(sign_shape, atan(pd_sq.y, pd_sq.x));
        float pd_sfw = max(fwidth(pd_srad), 1e-4);
        float pd_line = 1.0 - smoothstep(stamp_line, stamp_line + pd_sfw, abs(pd_sd));
        float pd_ring = pd_tier >= 2 ? 1.0 - smoothstep(stamp_line, stamp_line + pd_sfw, abs(pd_srad - stamp_ring)) : 0.0;
        float pd_fill = pd_tier >= 4 && ink_bright_on > 0.5 ? 1.0 - smoothstep(-pd_sfw, pd_sfw, pd_sd) : 0.0;
        ALBEDO *= mix(1.0, ink_roles[clamp(stamp_line_role, 0, 6)].x, max(pd_line, pd_ring) * pd_amp);
        ALBEDO *= mix(1.0, min(ink_roles[clamp(stamp_fill_role, 0, 6)].x, max(1.0, bright_luma_cap / max(dot(ALBEDO, vec3(0.2126, 0.7152, 0.0722)), 1e-4))), pd_fill * pd_amp);
    }
";

    // PeopleDetail (spec 5.12.7): PeopleSolid's lit model and overrides, then the detail block, on the detail levels of a
    // look (LOD-H, LOD-V, LOD0). PeopleDetailDither: the same with the dither's discard prologue (BodyDitherCode's, the one
    // deliberate copy, reused by name), swapped in by the dither override at whatever detail level is drawn.
    // PeopleHeldDetail: PeopleHeld's lit model and overrides, the detail block and the sign stamp, on a held item's V and
    // LOD0. edge_held selects the held width of the edge highlight (tiles) over the worn one (plan units).
    internal const string PeopleDetailCode = LitHeader + Common + PeopleUniforms + DetailUniforms + PeopleDetailVertex + @"
void fragment() {" + LitFragmentBody + PeopleBodyOverrides + DetailFragment + GroundFragment + @"}
";

    internal const string PeopleDetailDitherCode = LitHeader + Common + PeopleUniforms + DetailUniforms + PeopleDetailDitherVertex + @"
void fragment() {" + PeopleDitherDiscard + LitFragmentBody + PeopleBodyOverrides + DetailFragment + GroundFragment + @"}
";

    internal const string PeopleHeldDetailCode = LitHeader + Common + PeopleUniforms + DetailUniforms + HeldSignUniforms + PeopleDetailVertex + @"
void fragment() {" + LitFragmentBody + PeopleHeldOverrides + DetailFragment + HeldSignFragment + GroundFragment + @"}
";

    // =================================================================================================================
    // FW3b: THE ENERGY MEMBRANE (the owner's Solteria answer, 2026-10-16: "the soltera wings should gain energy membrane so
    // they actually become wings not arches"; material-palette.json membranes)
    // =================================================================================================================
    //
    // WHAT IT IS. A generic, data-driven FILM: translucent, emissive, with a soft edge glow and a faint inner pattern, that
    // any people feature or gear piece can use. It is drawn on a look's FILM SURFACE, surface 1: every part whose swatch
    // has the shading class flame, which the body mesher already routes to its own non-solid, always-DETAIL index list
    // (D37) and LookAssembler carries through masking unchanged, so no new routing exists anywhere - a part becomes film
    // by its swatch, as data (the swatch word "membrane" also gives its vertices the membrane surface family,
    // LookAssembler.AnatomyFamilies). Its colour is the part's own swatch (COLOR) times the row's tint, so one row serves
    // every people's colour; its numbers are the row's (alpha face-on and at grazing view, the fresnel exponent between
    // them, the glow face-on and at the edge, the pattern, its cell size and depth).
    //
    // WHY THESE CHOICES. blend_mix and depth_draw_never: a film is seen OVER the body and the sky behind it and must not
    // hide later transparent passes (BodyShell's reasoning). cull_disabled: a wing membrane is seen from both sides, and
    // abs(N.V) makes its edge glow the same on either. shadows_disabled: an energy film casts no hard shadow. EMISSION is
    // the film's own light, so it glows at night BY DESIGN (it is a light, not a reflection, unlike the ground term above).
    // Its albedo is a fifth of its colour: what little it reflects of the sun is its colour, but its look is its glow.
    // The flash and the status rim are added as on every people surface, and the dissolve and ghost (state.z, state.w)
    // fade it out with the body. The instance uniforms are Common's and PeopleUniforms' in their order, so the one
    // GeometryInstance carrying both surfaces finds every name at one index (spec 5.8).
    //
    // THE PATTERN rides the part's own surface chart (CUSTOM2.xy, the part-surface coordinates F2d writes on the detail
    // levels), so it never swims as a wing unfurls: cells (a hexagonal lattice of thin lines) or veins (ribs along the
    // chart's v, a fainter cross-rib every third cell). It is band-limited by footprint and fades to its MEAN line cover
    // (membrane_line_mean), never to zero, so the film's brightness does not jump with distance; the lite variant (LOD1,
    // LOD2, which carry no chart) draws that mean, which is exactly what the detail variant has faded to there.
    //
    // FW4w: THE BOLD FILM (the owner's rule 4 of 2026-10-16: "if you are having difficulty with readability, you can
    // embellish more and draw for style not realism. Think about how animators stylize their art"). FW3b's film was a
    // faint lavender sheet: at the game camera and at 28-56 tiles the Solteria's wings still read as arches with a light
    // inner edge (JC3-6). The owner's art (w15/ref/Solteria 2.png) is a bright violet, veined, glowing wing. Three style
    // levers, each a number of the row and each neutral at its default (so FW3b's row draws exactly as it did):
    //   - SATURATE (membrane_saturate): the film colour's HSV saturation multiplied in sRGB, value and hue kept, capped at
    //     full saturation (pm_gain never exceeds 1 / s): an accent saturated for the read, as a painter pushes an energy
    //     colour. A GAIN, not a target: a villager's film, its vertex colour muted first (LookAssembler, JC3-7), stays
    //     proportionally quieter than a player's;
    //   - FILAMENTS (pattern 3) and VEIN EMIT (membrane_vein_emit): wandering primary veins along the chart's v, a finer
    //     slanted branch family and a scatter of motes, the lines glowing brighter than the sheet; the motes' cell hash is
    //     the chart cell's, never TIME, so a still body's film is still (CBS D2);
    //   - EDGE WHITE (membrane_edge_white): the edge glow mixed toward the colour's own brightest channel, a white-hot
    //     energy rim that keeps the hue family (the classic stylised read of a light-emitting sheet).
    // The opacity and the glow themselves are the row's (raised by FW4w's numbers, not by code).
    internal const string MembraneHeader = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, shadows_disabled, diffuse_burley, specular_schlick_ggx;
";

    internal const string MembraneUniforms = @"
uniform vec3 membrane_tint = vec3(1.0);
uniform float membrane_alpha = 0.3;
uniform float membrane_edge_alpha = 0.85;
uniform float membrane_edge_power = 2.5;
uniform float membrane_emit = 0.5;
uniform float membrane_edge_emit = 2.0;
uniform int membrane_pattern = 0;
uniform float membrane_period = 0.05;
uniform float membrane_contrast = 0.0;
uniform float membrane_line_mean = 0.0;
uniform float membrane_saturate = 1.0;
uniform float membrane_vein_emit = 0.0;
uniform float membrane_edge_white = 0.0;
varying vec2 v_mchart;
float pm_line(float d, float width, float fw) {
    return 1.0 - smoothstep(width, width + max(fw, 1e-4), d);
}
float pm_pattern(int kind, vec2 p) {
    float fw = length(fwidth(p));
    float line = 0.0;
    if (kind == 1) {
        vec2 s = vec2(1.0, 1.7320508);
        vec4 hc = floor(vec4(p, p - vec2(0.5, 1.0)) / s.xyxy) + 0.5;
        vec4 h = vec4(p - hc.xy * s, p - (hc.zw + 0.5) * s);
        vec2 q = dot(h.xy, h.xy) < dot(h.zw, h.zw) ? h.xy : h.zw;
        q = abs(q);
        line = pm_line(0.5 - max(dot(q, s * 0.5), q.x), 0.04, fw);
    } else if (kind == 2) {
        float rib = pm_line(0.5 - abs(fract(p.x) - 0.5), 0.04, fw);
        float cross = pm_line(3.0 * (0.5 - abs(fract(p.y / 3.0) - 0.5)), 0.04, fw);
        line = max(rib, 0.5 * cross);
    } else if (kind == 3) {
        float wa = 0.28 * sin(p.y * 1.7 + 0.9 * p.x) + 0.12 * sin(p.y * 4.3 - 1.3 * p.x);
        float vein = pm_line(0.5 - abs(fract(p.x + wa) - 0.5), 0.05, fw);
        float q = 2.0 * p.x - 0.9 * p.y;
        float wb = 0.22 * sin(p.y * 2.9 + 1.7 * p.x);
        float branch = 0.55 * pm_line(0.5 - abs(fract(q + wb) - 0.5), 0.03, 2.2 * fw);
        vec2 mc = floor(p * 1.5);
        float mh = fract(sin(mc.x * 127.1 + mc.y * 311.7) * 43758.5453);
        vec2 mf = fract(p * 1.5) - (vec2(mh, fract(mh * 13.7)) * 0.7 + 0.15);
        float mote = 0.8 * pm_line(length(mf), 0.06, 1.5 * fw);
        line = max(vein, max(branch, mote));
    }
    return mix(membrane_line_mean, line, 1.0 - smoothstep(0.35, 0.7, fw));
}
";

    // The membrane fragment: one body for both variants, the line term passed in as MEMBRANE_LINE's text (the detail
    // variant reads the chart, the lite one the mean), so the two can never drift apart.
    internal const string MembraneFragmentHead = @"
void fragment() {
    float pm_mx = max(COLOR.r, max(COLOR.g, COLOR.b));
    float pm_s = pm_mx > 0.0 ? (pm_mx - min(COLOR.r, min(COLOR.g, COLOR.b))) / pm_mx : 0.0;
    float pm_gain = pm_s > 0.0 ? min(membrane_saturate, 1.0 / pm_s) : 1.0;
    vec3 base = srgb2lin(vec3(pm_mx) - (vec3(pm_mx) - COLOR.rgb) * pm_gain) * membrane_tint;
    float l = dot(base, vec3(0.2126, 0.7152, 0.0722));
    base = mix(mix(base, vec3(l), state.x), lean.rgb, lean.a);
    float nv = clamp(abs(dot(NORMAL, VIEW)), 0.0, 1.0);
    float edge = pow(1.0 - nv, max(membrane_edge_power, 1e-3));";

    internal const string MembraneFragmentTail = @"
    float glow = mix(membrane_emit, membrane_edge_emit, edge) * (1.0 + 2.0 * membrane_contrast * line) + membrane_vein_emit * line;
    vec3 hot = mix(base, vec3(max(base.r, max(base.g, base.b))), clamp(membrane_edge_white, 0.0, 1.0) * edge);
    ALBEDO = base * 0.2;
    ROUGHNESS = 0.3;
    SPECULAR = 0.5;
    METALLIC = 0.0;
    BACKLIGHT = vec3(0.0);
    EMISSION = hot * glow + flash.rgb * flash.a + rim.rgb * rim.a * edge;
    ALPHA = clamp(mix(membrane_alpha, membrane_edge_alpha, edge) + membrane_contrast * line * (1.0 - membrane_alpha), 0.0, 1.0)
          * (1.0 - clamp(max(state.z, state.w), 0.0, 1.0));
}
";

    internal const string MembraneCode = MembraneHeader + Common + PeopleUniforms + MembraneUniforms + @"
void vertex() {" + VertexBody + @"}
" + MembraneFragmentHead + @"
    float line = membrane_line_mean;" + MembraneFragmentTail;

    internal const string MembraneDetailCode = MembraneHeader + Common + PeopleUniforms + MembraneUniforms + @"
void vertex() {" + VertexBody + @"
    v_mchart = CUSTOM2.xy;
}
" + MembraneFragmentHead + @"
    float line = pm_pattern(membrane_pattern, v_mchart / max(membrane_period, 1e-4));" + MembraneFragmentTail;

    private static readonly StringName PEmitMax = "emit_max";
    private static readonly StringName PAoStrength = "ao_strength";
    private static readonly StringName PThinPx = "thin_px";
    private static readonly StringName PThinRmax = "thin_rmax";
    private static readonly StringName PRimTint = "rim_tint";
    private static readonly StringName PMarkPower = "mark_power";
    private static readonly StringName PMarkLight = "mark_light";
    private static readonly StringName PHumEmit = "hum_emit";
    private static readonly StringName PHumMin = "hum_min";
    private static readonly StringName PHumHz = "hum_hz";
    private static readonly StringName PGlintColor = "glint_color";
    private static readonly StringName PGlintEmit = "glint_emit";
    private static readonly StringName PGlintBandWidth = "glint_band_width";
    private static readonly StringName PGlintPeriod = "glint_period_s";
    private static readonly StringName PGlintEchoLag = "glint_echo_lag_s";
    private static readonly StringName PGlyphColor = "glyph_color";
    private static readonly StringName PGlyphEmit = "glyph_emit";

    // One lock guards creation and configuration: PeopleLibrary may build a held mesh's material from a worker while the
    // main thread configures, and two threads racing the first read must not build two "cached" materials (every person
    // must share one per variant, D1).
    private static readonly object Gate = new();
    private static ShaderMaterial? _solid, _dither, _held, _glyph;
    private static Action<ShaderMaterial>? _configured;
    private static float _markLight = 1f;

    /// <summary>PeopleSolid (spec 5.11): surface 0 of every assembled look.</summary>
    public static ShaderMaterial Solid => Get(ref _solid, PeopleSolidCode, "PeopleSolid");

    /// <summary>PeopleDither (spec 5.11): swapped onto surface 0 only while the view switch dithers the body (D43).</summary>
    public static ShaderMaterial Dither => Get(ref _dither, PeopleDitherCode, "PeopleDither");

    /// <summary>PeopleHeld (spec 5.11): every held item's static mesh (spec 5.6).</summary>
    public static ShaderMaterial Held => Get(ref _held, PeopleHeldCode, "PeopleHeld");

    /// <summary>Glyph (spec 5.11): the enchantment glyph and notch meshes (spec 5.6).</summary>
    public static ShaderMaterial Glyph => Get(ref _glyph, GlyphCode, "Glyph");

    /// <summary>
    /// Sets every material uniform from config (D53): the five shared body numbers from the loaded creature-body config
    /// exactly as BodyShaders.Configure sets them for the enemies (so a person and an enemy under one config share AO, the
    /// thin floor and the rim tint), the mark's power from humanoid-kit.json <c>player.mark</c>, the flair colours and
    /// strengths from material-palette.json <c>flair</c>, and the flair timing from gear-looks.json <c>flairTiming</c>. A
    /// null config leaves the shared five at their shader defaults (no person is drawn without a body config: PeopleLibrary
    /// refuses to build one). Builds all four materials now, on the caller's (main) thread, so no worker ever creates a
    /// Shader. Main thread.
    /// </summary>
    public static void Configure(BodyConfig? cfg, MaterialPaletteConfig palette, GearLooksConfig gear, KitCatalog kit)
    {
        // THE FIRST STATEMENT (spec 5.12.7, RV4R-32; API.md B8): the global people_detail is registered before ANY shader
        // that names it is built. A detail variant built first compiles against a global the server does not know yet
        // (FP's probe 6, order mode), so the order is the contract; PeopleShaderSourceTests checks it on this text.
        RegisterPeopleDetail();
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(kit);
        var t = gear.FlairTiming;
        var f = palette.Flair;
        var mark = kit.Player.Mark;
        var glintColor = Linear(f.Glint);
        var glyphColor = Linear(f.Glyph);
        void Apply(ShaderMaterial m)
        {
            if (cfg is not null)
            {
                m.SetShaderParameter(PEmitMax, cfg.Shading.EmitMax);
                m.SetShaderParameter(PAoStrength, cfg.Mesher.Ao.Strength);
                m.SetShaderParameter(PThinPx, cfg.Shading.ThinPx);
                m.SetShaderParameter(PThinRmax, cfg.Shading.ThinRadiusMax);
                m.SetShaderParameter(PRimTint, cfg.Shading.RimTint);
            }
            if (ReferenceEquals(m, _glyph))
            {
                m.SetShaderParameter(PGlyphColor, new Vector3(glyphColor.R, glyphColor.G, glyphColor.B));
                m.SetShaderParameter(PGlyphEmit, (float)f.GlyphEmit);
                return;
            }
            m.SetShaderParameter(PMarkPower, (float)mark.Power);
            m.SetShaderParameter(PMarkLight, _markLight);
            m.SetShaderParameter(PHumEmit, (float)f.HumEmit);
            m.SetShaderParameter(PHumMin, (float)t.HumMin);
            m.SetShaderParameter(PHumHz, (float)t.HumHz);
            m.SetShaderParameter(PGlintColor, new Vector3(glintColor.R, glintColor.G, glintColor.B));
            m.SetShaderParameter(PGlintEmit, (float)f.GlintEmit);
            m.SetShaderParameter(PGlintBandWidth, (float)t.GlintBandWidth);
            m.SetShaderParameter(PGlintPeriod, (float)t.GlintPeriodS);
            m.SetShaderParameter(PGlintEchoLag, (float)t.GlintEchoLagS);
            // FW3b: the ground the metal sees (material-palette.json groundReflection), and the ground light last measured.
            m.SetShaderParameter(PGroundStrength, _groundAvailable ? _groundHold ?? _groundStrength : 0f);
            m.SetShaderParameter(PGroundSoft, _groundSoft);
            m.SetShaderParameter(PGroundLight, _groundLight);
            // FW4w: the edge sheen (groundReflection.edgeSheen, edgeSheenPower) and the sheen light last measured.
            m.SetShaderParameter(PSheenShape, new Vector2(_sheenHold ?? _sheenShape.X, _sheenShape.Y));
            m.SetShaderParameter(PSheenLight, _sheenLight);
            // F4: the reflection clamp (FL: material-palette.json groundReflection's clamp row; off without it).
            m.SetShaderParameter(PReflClamp, _reflClamp);
        }
        lock (Gate)
        {
            var g = palette.GroundReflection;
            _groundStrength = (float)g.Strength;
            _groundSoft = new Vector2((float)g.HorizonSoft, (float)g.RoughWiden);
            _groundSaturation = (float)g.Saturation;
            _sheenShape = new Vector2((float)g.EdgeSheen, (float)g.EdgeSheenPower);
            var floor = Linear(g.EdgeSheenFloor);
            _sheenFloor = new Vector3(floor.R, floor.G, floor.B);
            // FL (request F6-1; checkpoint B's B1 (b)): the reflection clamp is a palette ROW now, read here where the rest of
            // groundReflection is: clampSky, clampCap, clampNightFloor, clampGround (absent keys are the shader's own identity,
            // 0, 0.55, 0, 1, so an older palette draws exactly what it drew). The ranges SetReflectionClamp refuses are the
            // palette's load notices (MaterialPaletteConfig), so a value outside them was already said; it is held to the
            // range here rather than thrown, so one bad number never takes the people materials down.
            _paletteReflClamp = new Vector4(Math.Clamp((float)g.ClampSky, 0f, 1f), Math.Max((float)g.ClampCap, 0f),
                                            Math.Max((float)g.ClampNightFloor, 0f), Math.Clamp((float)g.ClampGround, 0f, 1f));
            SetReflectionClampLocked(_paletteReflClamp);
            _membranePalette = palette;
            _configured = Apply;
            foreach (var m in new[] { _solid, _dither, _held, _glyph })
                if (m is not null) Apply(m);
            _ = Solid; _ = Dither; _ = Held; _ = Glyph;
            // FW3b: the film surface's two membrane materials, made here on the main thread like the four above, and any
            // row a caller already asked for re-read from this palette.
            foreach (var (key, m) in _membranes) ApplyMembrane(m, key.Row);
            _ = Membrane(MaterialPaletteConfig.FilmRow, detail: false);
            _ = Membrane(MaterialPaletteConfig.FilmRow, detail: true);
        }
        // Only now, after the registration above, the detail variants (skipped together with it in headless and dummy runs).
        BuildDetailShaders(palette);
        FollowWorldLight();
    }

    // =================================================================================================================
    // FW3b: the world's light, followed (the ground a metal sees) and the membrane materials
    // =================================================================================================================

    private static readonly StringName PGroundLight = "ground_light";
    private static readonly StringName PGroundStrength = "ground_strength";
    private static readonly StringName PGroundSoft = "ground_soft";
    private static Vector3 _groundLight;
    private static float _groundStrength;
    private static Vector2 _groundSoft = new(0.15f, 0.6f);
    private static float _groundSaturation = 1f;
    private static float? _groundHold;
    // FW4w: the edge sheen - its blend and fresnel exponent (the palette's), the floor of its light (linear), the light last
    // written (the sky's horizon lifted to the floor, every frame) and the gear sheet's A/B hold of its blend.
    private static readonly StringName PSheenLight = "sheen_light";
    private static readonly StringName PSheenShape = "sheen_shape";
    private static Vector2 _sheenShape = new(0f, 3f);
    private static Vector3 _sheenFloor;
    private static Vector3 _sheenLight;
    private static float? _sheenHold;
    private static bool _following;
    private static ulong _sunId;
    private static int _sunRescanIn;

    /// <summary>FW4w: the edge sheen's light the people materials last took (linear rgb), for the sheets' records.</summary>
    public static Vector3 SheenLight
    {
        get { lock (Gate) return _sheenLight; }
    }

    /// <summary>
    /// FW4w: the light a metal's edge sheen lays over its reflection (linear rgb): the sky's horizon radiance, lifted channel
    /// by channel to at least <paramref name="floor"/> (material-palette.json groundReflection.edgeSheenFloor). By day the
    /// horizon is far above the floor and wins; at night (DayNightCycle's navy horizon, about 0.01-0.03 linear) the floor
    /// wins: the stylised moonlight that keeps metal reading as metal (spec 16 #77). Pure, so a test can type it.
    /// </summary>
    public static Vector3 SheenRadiance(Vector3 skyHorizon, Vector3 floor)
        => new(Math.Max(skyHorizon.X, floor.X), Math.Max(skyHorizon.Y, floor.Y), Math.Max(skyHorizon.Z, floor.Z));

    /// <summary>
    /// FW4w: writes the edge sheen's light onto every lit people material (the three shared ones and every look's detail
    /// instance), skipping a write that would change no channel by more than 0.001, as <see cref="SetGroundLight"/>. Main
    /// thread.
    /// </summary>
    public static void SetSheenLight(Vector3 linear)
    {
        lock (Gate)
        {
            if (!float.IsFinite(linear.X) || !float.IsFinite(linear.Y) || !float.IsFinite(linear.Z)) return;
            var d = linear - _sheenLight;
            if (Math.Max(Math.Abs(d.X), Math.Max(Math.Abs(d.Y), Math.Abs(d.Z))) < 1e-3f) return;
            _sheenLight = linear;
            foreach (var m in new[] { _solid, _dither, _held })
                m?.SetShaderParameter(PSheenLight, linear);
            _detailInstances.RemoveAll(w => !w.TryGetTarget(out var dm) || !GodotObject.IsInstanceValid(dm));
            foreach (var w in _detailInstances)
                if (w.TryGetTarget(out var dm)) dm.SetShaderParameter(PSheenLight, linear);
        }
    }

    /// <summary>
    /// FW4w, for the gear sheet's A/B captures only: holds the edge sheen's blend at <paramref name="strength"/> (0: FW3b's
    /// response) on every lit people material, or releases it to the palette's (null). No game path calls it.
    /// </summary>
    internal static void HoldEdgeSheen(float? strength)
    {
        lock (Gate)
        {
            _sheenHold = strength;
            var shape = new Vector2(strength ?? _sheenShape.X, _sheenShape.Y);
            foreach (var m in new[] { _solid, _dither, _held })
                m?.SetShaderParameter(PSheenShape, shape);
            _detailInstances.RemoveAll(w => !w.TryGetTarget(out var dm) || !GodotObject.IsInstanceValid(dm));
            foreach (var w in _detailInstances)
                if (w.TryGetTarget(out var dm)) dm.SetShaderParameter(PSheenShape, shape);
        }
    }

    /// <summary>The ground radiance the people materials last took (linear rgb), for the sheets' records.</summary>
    public static Vector3 GroundLight
    {
        get { lock (Gate) return _groundLight; }
    }

    /// <summary>
    /// FW3b: the radiance of the sunlit ground as a metal would see it reflected (linear rgb, Godot's light units): the
    /// ground's albedo times the light falling on it from above - the sun's colour times its energy times the sine of
    /// its elevation (0 while it is below the horizon or hidden), plus the ambient irradiance - Lambert, as the terrain
    /// is drawn (diffuse_burley's flat-ground value). Pure, so a test can type it and a sheet can print it.
    /// </summary>
    public static Vector3 GroundRadiance(Color groundAlbedoLinear, Color sunLinear, float sunEnergy, float sunElevationSin,
                                         bool sunOn, Color ambientLinear, float ambientEnergy, float saturation, Vector3 skyFloor)
    {
        var k = sunOn ? sunEnergy * Math.Max(0f, sunElevationSin) : 0f;
        var e = new Vector3(sunLinear.R * k + ambientLinear.R * ambientEnergy, sunLinear.G * k + ambientLinear.G * ambientEnergy,
                            sunLinear.B * k + ambientLinear.B * ambientEnergy);
        var g = new Vector3(groundAlbedoLinear.R * e.X, groundAlbedoLinear.G * e.Y, groundAlbedoLinear.B * e.Z);
        // The far, hazed ground keeps its brightness and only `saturation` of its colour (groundReflection.saturation: the
        // metal's hue is its albedo's, D18), and it is floored at the sky's lower half as SkyLowerHalf estimates it (the mean
        // of the procedural sky's ground horizon and bottom colours). That estimate is NOT the radiance Godot's own lookup
        // reflects there (its filtered radiance map blends in the brighter upper sky with roughness), so the floor does not
        // hold the sky exactly: FW3b measured metal 1.7 to 8.1 luma DARKER at night with the ground on than with it held
        // off (w19/FW3b/cap/a4/gear/sheet.md), reading near cloth. It never reads brighter at night and nothing here emits,
        // which is the owner's rule ("never glowing at night"); the floor only keeps the ground from going black.
        var l = 0.2126f * g.X + 0.7152f * g.Y + 0.0722f * g.Z;
        var s = Math.Clamp(saturation, 0f, 1f);
        g = new Vector3(l + (g.X - l) * s, l + (g.Y - l) * s, l + (g.Z - l) * s);
        return new Vector3(Math.Max(g.X, skyFloor.X), Math.Max(g.Y, skyFloor.Y), Math.Max(g.Z, skyFloor.Z));
    }

    /// <summary>
    /// FW3b: writes the ground radiance onto every lit people material (the three shared ones and every look's detail
    /// instance), skipping a write that would change no channel by more than 0.001 (a day/night cycle moves it a little
    /// every frame; under that it is below a luma step). Main thread.
    /// </summary>
    public static void SetGroundLight(Vector3 linear)
    {
        lock (Gate)
        {
            if (!float.IsFinite(linear.X) || !float.IsFinite(linear.Y) || !float.IsFinite(linear.Z)) return;
            var d = linear - _groundLight;
            if (Math.Max(Math.Abs(d.X), Math.Max(Math.Abs(d.Y), Math.Abs(d.Z))) < 1e-3f) return;
            _groundLight = linear;
            foreach (var m in new[] { _solid, _dither, _held })
                m?.SetShaderParameter(PGroundLight, linear);
            _detailInstances.RemoveAll(w => !w.TryGetTarget(out var dm) || !GodotObject.IsInstanceValid(dm));
            foreach (var w in _detailInstances)
                if (w.TryGetTarget(out var dm)) dm.SetShaderParameter(PGroundLight, linear);
        }
    }

    private static bool _familyLookOff;

    /// <summary>
    /// FW3b, for the gear sheet's before-pictures only: turns every family's look (tint, cavity colour, row grain) off on
    /// every detail material, or back on. No game path calls it.
    /// </summary>
    internal static void HoldFamilyLookOff(bool off)
    {
        lock (Gate)
        {
            _familyLookOff = off;
            _detailInstances.RemoveAll(w => !w.TryGetTarget(out var dm) || !GodotObject.IsInstanceValid(dm));
            foreach (var w in _detailInstances)
                if (w.TryGetTarget(out var dm)) ApplyDetail(dm);
        }
    }

    /// <summary>
    /// FW3b, for the gear sheet's A/B captures only: holds the ground blend at <paramref name="strength"/> (0: the sky as
    /// before FW3b) on every lit people material, or releases it to the palette's (null). No game path calls it.
    /// </summary>
    internal static void HoldGroundStrength(float? strength)
    {
        lock (Gate)
        {
            _groundHold = strength;
            var s = _groundAvailable ? strength ?? _groundStrength : 0f;
            foreach (var m in new[] { _solid, _dither, _held })
                m?.SetShaderParameter(PGroundStrength, s);
            _detailInstances.RemoveAll(w => !w.TryGetTarget(out var dm) || !GodotObject.IsInstanceValid(dm));
            foreach (var w in _detailInstances)
                if (w.TryGetTarget(out var dm)) dm.SetShaderParameter(PGroundStrength, s);
        }
    }

    /// <summary>
    /// FW3b: FOLLOWS THE WORLD'S LIGHT. Installs, once, a hook on the rendering server's frame-pre-draw signal that reads
    /// the main viewport's own light every frame - its brightest directional light (the sun: colour, energy, elevation,
    /// and whether it is shown at all; DayNightCycle hides it at night) and its environment's ambient (the camera's, else
    /// the world's) - and writes the sunlit ground's radiance through <see cref="SetGroundLight"/>. WHY HERE AND NOT IN THE
    /// WORLD: the owner's answer keeps the world, the terrain and the creatures untouched, and the people materials are
    /// the only readers, so the people side reads the world's light as it is rather than asking the world to publish it;
    /// any scene that builds WorldLook's sun and sky (the game, PeopleLab, BodyLab) is followed with no edit. The ground
    /// albedo is the world's own (WorldLook.GrassAlbedo, the paint the terrain uses before biome blending), read by
    /// reference, never copied. Skipped in headless runs (nothing is drawn). Main thread.
    /// </summary>
    public static void FollowWorldLight()
    {
        lock (Gate)
        {
            if (_following || DisplayServer.GetName() == "headless") return;
            _following = true;
        }
        RenderingServer.Singleton.Connect(RenderingServer.SignalName.FramePreDraw, Callable.From(UpdateGroundLight));
    }

    private static void UpdateGroundLight()
    {
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root is not { } root) return;
        // The sun is looked for in the WHOLE tree, not only the root viewport's world: a lab or a preview draws its people
        // in a SubViewport with its own world (PeopleLab's capture viewport, OwnWorld3D), and the light those people stand
        // in is that world's. The environment is the one the sun's own viewport draws with (its camera's, else its world's).
        var sun = WorldSun(root);
        var vp = sun?.GetViewport();
        var world = sun?.GetWorld3D() ?? root.FindWorld3D();
        var env = vp?.GetCamera3D()?.Environment ?? world?.Environment ?? world?.FallbackEnvironment;
        if (sun is null && env is null)
        {
            // No light to read at all (a bare test scene): the ground reflection steps aside and the sky is reflected as
            // before FW3b, rather than a black ground mirrored in every polished plate.
            SetGroundAvailable(false);
            return;
        }
        SetGroundAvailable(true);
        var sunOn = sun is not null && sun.IsVisibleInTree();
        var toSun = sun?.GlobalTransform.Basis.Z.Normalized() ?? Vector3.Zero;
        var (amb, ambE) = AmbientOf(env);
        var g = GroundRadiance(WorldLook.GrassAlbedo, sun is null ? Colors.Black : sun.LightColor.SrgbToLinear(), sun?.LightEnergy ?? 0f,
                               toSun.Y, sunOn, amb, ambE, _groundSaturation, SkyLowerHalf(env));
        SetGroundLight(g);
        // FW4w: the edge sheen's light, the sky's horizon lifted to the row's floor, followed with the ground's.
        SetSheenLight(SheenRadiance(SkyHorizon(env), _sheenFloor));
    }

    /// <summary>FW4w: the radiance of the sky at its horizon (a procedural sky's horizon colour, linear, times its energy
    /// multiplier): the brightest light a metal's turning edge sees at night. Zero for any other sky, so the floor alone
    /// lights the sheen.</summary>
    private static Vector3 SkyHorizon(global::Godot.Environment? env)
    {
        if (env?.Sky?.SkyMaterial is not ProceduralSkyMaterial sky) return Vector3.Zero;
        var h = sky.SkyHorizonColor.SrgbToLinear();
        var m = sky.SkyEnergyMultiplier;
        return new Vector3(h.R * m, h.G * m, h.B * m);
    }

    /// <summary>The radiance the sky shows below its horizon (a procedural sky's ground horizon and bottom colours, their
    /// mean, linear, times its energy multiplier): what a metal reflected there before FW3b, the floor of the ground term.
    /// Zero for any other sky.</summary>
    private static Vector3 SkyLowerHalf(global::Godot.Environment? env)
    {
        if (env?.Sky?.SkyMaterial is not ProceduralSkyMaterial sky) return Vector3.Zero;
        var h = sky.GroundHorizonColor.SrgbToLinear();
        var b = sky.GroundBottomColor.SrgbToLinear();
        var m = sky.SkyEnergyMultiplier;
        return new Vector3(0.5f * (h.R + b.R) * m, 0.5f * (h.G + b.G) * m, 0.5f * (h.B + b.B) * m);
    }

    // Whether a world light was found (UpdateGroundLight): without one the ground blend is held at 0.
    private static bool _groundAvailable = true;

    private static void SetGroundAvailable(bool on)
    {
        lock (Gate)
        {
            if (_groundAvailable == on) return;
            _groundAvailable = on;
        }
        // The held strength (or the palette's), now with or without the world's light behind it.
        HoldGroundStrength(_groundHold);
    }

    /// <summary>The world's sun: the brightest directional light anywhere under the root that lights its scene (not a
    /// sky-only light), cached by instance id and looked for again only when the cached one is gone, at most once every
    /// 30 frames while there is none.</summary>
    private static DirectionalLight3D? WorldSun(Node root)
    {
        if (_sunId != 0 && GodotObject.InstanceFromId(_sunId) is DirectionalLight3D cached && GodotObject.IsInstanceValid(cached)
            && cached.IsInsideTree())
            return cached;
        _sunId = 0;
        if (_sunRescanIn-- > 0) return null;
        _sunRescanIn = 30;
        DirectionalLight3D? best = null;
        foreach (var n in root.FindChildren("*", "DirectionalLight3D", true, false))
            if (n is DirectionalLight3D l && l.SkyMode != DirectionalLight3D.SkyModeEnum.SkyOnly
                && (best is null || l.LightEnergy > best.LightEnergy))
                best = l;
        if (best is not null) _sunId = best.GetInstanceId();
        return best;
    }

    /// <summary>The ambient irradiance an upward ground takes from <paramref name="env"/> (linear rgb, and the energy it is
    /// scaled by): its ambient colour, or for a sky source the procedural sky's upper hemisphere (the mean of its top and
    /// horizon colours, times its energy multiplier) blended with the colour by the sky contribution, as Godot blends them;
    /// none when ambient light is disabled or there is no environment.</summary>
    private static (Color Linear, float Energy) AmbientOf(global::Godot.Environment? env)
    {
        if (env is null || env.AmbientLightSource == global::Godot.Environment.AmbientSource.Disabled) return (Colors.Black, 0f);
        var colour = env.AmbientLightColor.SrgbToLinear();
        if (env.AmbientLightSource == global::Godot.Environment.AmbientSource.Color) return (colour, env.AmbientLightEnergy);
        if (env.Sky?.SkyMaterial is ProceduralSkyMaterial sky)
        {
            var top = sky.SkyTopColor.SrgbToLinear();
            var hor = sky.SkyHorizonColor.SrgbToLinear();
            var m = sky.SkyEnergyMultiplier;
            var s = new Color(0.5f * (top.R + hor.R) * m, 0.5f * (top.G + hor.G) * m, 0.5f * (top.B + hor.B) * m);
            return (colour.Lerp(s, env.AmbientLightSkyContribution), env.AmbientLightEnergy);
        }
        return (colour, env.AmbientLightEnergy);
    }

    private static MaterialPaletteConfig? _membranePalette;
    private static readonly Dictionary<(string Row, bool Detail), ShaderMaterial> _membranes = new();
    private static readonly HashSet<string> _membraneMissSaid = new(StringComparer.Ordinal);

    /// <summary>
    /// FW3b: the energy membrane material of a row of material-palette.json <c>membranes</c> (one cached material per
    /// row and variant, shared by every look, D1): <paramref name="detail"/> the variant for the detail levels (its
    /// pattern on the part's surface chart), else the lite one (LOD1, LOD2: the pattern's mean). A row the palette does
    /// not hold draws the marked colour, said once (D21). The film surface's materials (the <c>energy</c> row) are made by
    /// <see cref="Configure"/> on the main thread; a later caller asking for another row does so on the main thread too.
    /// </summary>
    public static ShaderMaterial Membrane(string row, bool detail)
    {
        ArgumentNullException.ThrowIfNull(row);
        lock (Gate)
        {
            if (_membranes.TryGetValue((row, detail), out var m)) return m;
            var name = detail ? "PeopleMembraneDetail" : "PeopleMembrane";
            m = new ShaderMaterial { Shader = new Shader { Code = detail ? MembraneDetailCode : MembraneCode, ResourceName = name }, ResourceName = name + ":" + row };
            _membranes[(row, detail)] = m;
            ApplyMembrane(m, row);
            return m;
        }
    }

    /// <summary>The line cover a pattern fades to (its mean over a cell at the shader's 0.04 line half-width): what the
    /// detail variant draws past the distance its lines can be drawn and the lite variant draws everywhere, so the film's
    /// brightness never jumps with distance or at the LOD swap. cells: the area within 0.04 of a hexagon's edges, apothem
    /// 0.5, 1 - (0.46 / 0.5)^2; veins: the ribs (2 x 0.04) and the half-strength cross-rib every third cell.</summary>
    internal static float MembraneLineMean(string pattern) => pattern switch
    {
        "cells" => 1f - 0.92f * 0.92f,
        "veins" => 0.08f + 0.5f * 0.08f / 3f,
        // FW4w: integrated numerically with the shader's own formulas at a vanishing footprint (the veins, the branches at
        // 0.55 and the motes at 0.8, overlaps taken once by their max), 16.8 M samples over 64 x 64 cells
        // (scratchpad/w19/FW4w/mean.py): the warp keeps no closed form.
        "filaments" => 0.1375f,
        _ => 0f,
    };

    private static void ApplyMembrane(ShaderMaterial m, string row)
    {
        _configured?.Invoke(m);
        if (_membranePalette is not { } palette) return;
        if (!palette.Membranes.TryGetValue(row, out var r))
        {
            if (_membraneMissSaid.Add(row))
                GD.PushWarning($"[people] material-palette.json membranes has no row '{row}': its film draws the marked colour (D21)");
            var miss = Linear(palette.Flair.Miss);
            m.SetShaderParameter("membrane_tint", new Vector3(miss.R, miss.G, miss.B) * 4f);
            m.SetShaderParameter("membrane_pattern", 0);
            return;
        }
        var tint = Linear(r.Tint);
        m.SetShaderParameter("membrane_tint", new Vector3(tint.R, tint.G, tint.B));
        m.SetShaderParameter("membrane_alpha", (float)r.Alpha);
        m.SetShaderParameter("membrane_edge_alpha", (float)r.EdgeAlpha);
        m.SetShaderParameter("membrane_edge_power", (float)r.EdgePower);
        m.SetShaderParameter("membrane_emit", (float)r.Emit);
        m.SetShaderParameter("membrane_edge_emit", (float)r.EdgeEmit);
        m.SetShaderParameter("membrane_pattern", Math.Max(0, GearGrammar.IndexOf(MaterialPaletteConfig.MembranePatterns, r.Pattern)));
        m.SetShaderParameter("membrane_period", (float)r.PatternPeriod);
        m.SetShaderParameter("membrane_contrast", (float)r.PatternContrast);
        m.SetShaderParameter("membrane_line_mean", MembraneLineMean(r.Pattern));
        // FW4w: the style levers (rule 4), each neutral at its default.
        m.SetShaderParameter("membrane_saturate", (float)r.Saturate);
        m.SetShaderParameter("membrane_vein_emit", (float)r.VeinEmit);
        m.SetShaderParameter("membrane_edge_white", (float)r.EdgeWhite);
    }

    /// <summary>
    /// D9's scene-light scale for the mark, <c>clamp(ambient / lightRef, lightMin, 1)</c>, written as a material uniform
    /// on the three lit people materials (one write each, not one per body: every person shares the scene's light).
    /// PeoplePass sets it every frame from the environment's AmbientLightEnergy (spec 5.9 item 9); PeopleLab sets 1.0 at
    /// noon and the cycle's value at its other times. A write of the value already held is skipped. Main thread.
    /// </summary>
    public static void SetMarkLight(float value)
    {
        var v = float.IsFinite(value) ? value : 1f;
        lock (Gate)
        {
            if (v == _markLight) return;
            _markLight = v;
            foreach (var m in new[] { _solid, _dither, _held })
                m?.SetShaderParameter(PMarkLight, v);
            // The detail instances are one per look (their region tables differ), so each takes the light too; a look
            // the library has released is dropped from the list here rather than kept alive by it.
            _detailInstances.RemoveAll(w => !w.TryGetTarget(out var dm) || !GodotObject.IsInstanceValid(dm));
            foreach (var w in _detailInstances)
                if (w.TryGetTarget(out var dm)) dm.SetShaderParameter(PMarkLight, v);
        }
    }

    /// <summary>The mark light last set (1 before any).</summary>
    public static float MarkLight
    {
        get { lock (Gate) return _markLight; }
    }

    /// <summary>D9's formula on the kit's numbers: the ambient energy over its noon reference, clamped to [lightMin, 1].
    /// Pure, so PeoplePass and PeopleLab compute the one value the same way.</summary>
    public static float MarkLightFor(double ambientEnergy, KitMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        if (!double.IsFinite(ambientEnergy) || !(mark.LightRef > 0)) return 1f;
        return (float)Math.Clamp(ambientEnergy / mark.LightRef, mark.LightMin, 1.0);
    }

    /// <summary>A "#RRGGBB" palette or kit colour as the shader's linear colour (D17: authored sRGB, converted once).</summary>
    public static Color Linear(string hex) => Color.FromHtml(hex).SrgbToLinear();

    // =================================================================================================================
    // Revision 4: the detail path at run time (people spec 5.12.7; F2e; API.md B5-B10)
    // =================================================================================================================

    /// <summary>The global quality switch's name (spec 5.12.7): a GLOBAL shader uniform, so one write scales every detail
    /// material at once (a graphics option, an A/B capture), registered at run time and never in project.godot.</summary>
    public static readonly StringName PPeopleDetail = "people_detail";

    private static readonly StringName PDetailAtlas = "detail_atlas";
    private static readonly StringName PInkRegions = "ink_regions";
    // F4: the look's finish tables (Core's LookFinish) and the reflection clamp.
    private static readonly StringName PRoleTable = "role_table";
    private static readonly StringName PFinishRows = "finish_rows";
    private static readonly StringName PTierFinish = "tier_finish";
    private static readonly StringName PTermScale = "term_scale";
    private static readonly StringName PTermShape = "term_shape";
    private static readonly StringName PVariationPhase = "variation_phase";
    private static readonly StringName PIridescence = "iridescence";
    private static readonly StringName PReflClamp = "refl_clamp";
    private static readonly StringName PFamilyPbr = "family_pbr";
    private static readonly StringName PFamilyResp = "family_resp";
    private static readonly StringName PFamilyTint = "family_tint";
    private static readonly StringName PFamilyCavity = "family_cavity";
    private static readonly StringName PLookSatCap = "look_sat_cap";

    // FW3b's second pass: the muted rule of every villager detail material (DetailInstance muted), read by every re-apply of
    // the family tables; weak, so a freed material leaves no entry behind.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShaderMaterial, MutedRule> _mutedOf = new();
    private static readonly StringName PPatternRows = "pattern_rows";
    private static readonly StringName PPatternScale = "pattern_scale";
    private static readonly StringName PInkRoles = "ink_roles";
    private static readonly StringName PTierEdge = "tier_edge";
    private static readonly StringName PWornUnitTiles = "worn_unit_tiles";
    private static readonly StringName PInkBrightOn = "ink_bright_on";
    private static readonly StringName PDetailMiss = "detail_miss";
    private static readonly StringName PBrightLumaCap = "bright_luma_cap";
    private static readonly StringName PEdgeHeld = "edge_held";
    private static readonly StringName PDetailFadeOn = "detail_fade_on";
    private static readonly StringName PShapeProfile = "shape_profile";
    private static readonly StringName PSignShape = "sign_shape";
    private static readonly StringName PSignCartouche = "sign_cartouche";
    private static readonly StringName PStampLineRole = "stamp_line_role";
    private static readonly StringName PStampFillRole = "stamp_fill_role";

    /// <summary>
    /// The analytic shapes of the detail block's <c>pd_analytic</c>, by shape code (index; 0 is none): the patterns and
    /// motifs that have NO atlas layer (DetailAtlas.LayerIds) and are drawn from a formula instead, band-limited and
    /// faded by footprint (spec 5.12.5: "anything band-limited stays analytic"). Every word of GearGrammar.FieldPatterns
    /// and GearGrammar.Motifs is an atlas layer, one of these, or <c>plain</c>; PeopleShaderSourceTests holds that, so a
    /// new pattern word with neither a layer nor a formula is a red test, never a region that silently draws nothing.
    /// </summary>
    internal static readonly string[] AnalyticShapes = { "", "quilt.channel", "quilt.diamond", "stitch.row", "line", "doubleLine", "hatch", "fan", "dot" };

    /// <summary>The RMS slope of each analytic shape's unfiltered pattern, in units of its contrast (what pd_analytic's
    /// gradient over 2 pi has, averaged over a period): the Toksvig scale pattern_rows.y carries. The three cosine fields
    /// are 1/sqrt(2); the line motifs are value only (no gradient), so 0.</summary>
    private static readonly float[] AnalyticRmsSlope = { 0f, 0.70710678f, 0.70710678f, 0.70710678f, 0f, 0f, 0f, 0f, 0f };

    /// <summary>
    /// The numbers the detail block reads from the detail library (spec 3.7.4, 3.7.8, 3.7.6), resolved once into the
    /// shader's tables: per ink role code (GearGrammar.InkRoles order) its value factor, whether it is players only and
    /// whether it brightens (capped at <see cref="BrightLumaCap"/>); per tier 1-4 the edge highlight (worn width in plan
    /// units, held width in tiles, value factor, on); per pattern code (InkRegions.PatternCode) its grain anisotropy.
    /// <see cref="ConfigureDetails"/> builds it from the loaded library; the details sheet hands its own.
    /// </summary>
    public sealed record DetailTables(float[] RoleFactor, bool[] RolePlayerOnly, bool[] RoleBright, Vector4[] TierEdge,
                                      float[] PatternAniso, float BrightLumaCap, string Source)
    {
        /// <summary>FW1 (F2b-3): per fixed surface role (MaterialPaletteConfig.FixedRoles order), the finish of its own
        /// class at T1 (rough, spec, metal, 1), which a record drawing that surface takes where it is on; empty keeps the
        /// host's finish (a table built before FW1, or the sheet's stand-in).</summary>
        public Vector4[] SurfaceFinish { get; init; } = [];

        /// <summary>F4 (request P1-2-3): per ink role code (GearGrammar.InkRoles order), the factor the roughness is
        /// scaled by where the role is on (ink_roles.w); 0 or an empty table is none. The detail library has no such row
        /// yet (its reader is the colour model's, F3): until it has, every role changes value only, as before.</summary>
        public float[] RoleRoughness { get; init; } = [];
    }

    // B8: the managed guard. GlobalShaderParameterGetList, GetType and Get are editor-only on 4.4.1 at run time (each
    // prints an ERROR and returns an empty list, Max or nil: FP's probe 6), so the only safe "already registered?" is
    // this flag, read and written under Gate.
    private static bool _detailRegistered;
    private static Shader? _detailShader, _detailDitherShader, _heldDetailShader;
    private static Action<ShaderMaterial>? _detailApply;
    private static Texture2DArray? _atlas;
    private static float[] _layerRmsSlope = [];
    private static float[] _layerScale = [];
    private static string? _atlasFailure;
    private static DetailTables? _tables;
    private static Vector4[] _shapeProfile = [];
    private static IReadOnlyList<string> _shapeWords = [];
    private static int _shapeMiss = -1;
    private static readonly HashSet<string> _shapeMissSaid = new(StringComparer.OrdinalIgnoreCase);
    private static Vector4[] _inkSurface = new Vector4[3];
    // F4: the family rows of the loaded palette (sheen, clearcoat, anisotropy, 1 per family with a row), which each look's
    // material writes with its own finish slots in w; each material's finish tables (weak, as _mutedOf); the reflection
    // clamp every lit people material takes (refl_clamp; the palette's groundReflection clamp row, FL; off without one);
    // the notices said once.
    private static Vector4[] _familyPbr = new Vector4[16];
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShaderMaterial, LookFinish> _lookFinishOf = new();
    private static Vector4 _reflClamp = new(0f, 0.55f, 0f, 1f);
    private static readonly HashSet<string> _finishNoticeSaid = new(StringComparer.Ordinal);
    private static MaterialPaletteConfig? _paletteForDetails;
    private static readonly List<WeakReference<ShaderMaterial>> _detailInstances = new();

    /// <summary>
    /// Whether this run may draw the detail path at all: a real rendering device, not the headless display or the dummy
    /// renderer (spec 5.12.7: "in headless and dummy-renderer runs the registration and the detail variants are skipped
    /// together and the lite variants are drawn, so no run shows an error material").
    /// </summary>
    public static bool DetailSupported
        => DisplayServer.GetName() != "headless" && RenderingServer.GetRenderingDevice() is not null;

    /// <summary>
    /// The detail path is ready to draw: the global is registered, the three variants are built and the atlas is on the
    /// GPU. False in headless and dummy runs, before Configure, and after an atlas failure (logged once, loudly): every
    /// look then draws its lite material, which is the revision-3 look, never an error material.
    /// </summary>
    public static bool DetailAvailable
    {
        get
        {
            lock (Gate)
                return _detailRegistered && _detailShader is not null && EnsureAtlasLocked();
        }
    }

    /// <summary>Why the detail path is off, or null when it is on (or not asked for yet).</summary>
    public static string? DetailFailure
    {
        get { lock (Gate) return _atlasFailure; }
    }

    /// <summary>
    /// Registers the global <c>people_detail</c> at 1.0 (spec 5.12.7), once: a second call is a no-op by the managed flag
    /// (B8), never by asking the server. Skipped where the detail path is not supported (headless, dummy), together with
    /// the variants. Main thread. Configure's FIRST statement.
    /// </summary>
    private static void RegisterPeopleDetail()
    {
        lock (Gate)
        {
            if (_detailRegistered || !DetailSupported) return;
            RenderingServer.GlobalShaderParameterAdd(PPeopleDetail, RenderingServer.GlobalShaderParameterType.Float, 1.0f);
            _detailRegistered = true;
        }
    }

    /// <summary>
    /// Builds the three detail variants (their Shaders, shared by every look's material instance) and the per-config
    /// half of their uniforms: the family response rows (material-palette.json <c>pbr</c>, by SurfaceChart.SubClasses
    /// index; a family with no row is marked), the miss colour, and the sign profiles from visual-rows.json. Runs only
    /// AFTER <see cref="RegisterPeopleDetail"/> has registered the global (the guard below), so no variant is ever compiled
    /// against an unknown global. Main thread (Configure).
    /// </summary>
    private static void BuildDetailShaders(MaterialPaletteConfig palette)
    {
        lock (Gate)
        {
            if (!_detailRegistered) return;
            // The sign table first (N17): its row count is a size the variants are composed with, so the shader text and
            // the table it reads are made from the one loaded visual-rows.json. The text names its sizes, so a table of
            // another length is another shader (its own pipelines), never a short table read past its end.
            (_shapeWords, _shapeProfile, _shapeMiss) = ShapeProfiles(VisualTheme.Rows);
            var words = Math.Max(1, _shapeWords.Count);
            _detailShader ??= new Shader { Code = InkRegions.ComposeShader(PeopleDetailCode, words), ResourceName = "PeopleDetail" };
            _detailDitherShader ??= new Shader { Code = InkRegions.ComposeShader(PeopleDetailDitherCode, words), ResourceName = "PeopleDetailDither" };
            _heldDetailShader ??= new Shader { Code = InkRegions.ComposeShader(PeopleHeldDetailCode, words), ResourceName = "PeopleHeldDetail" };
            var pbr = FamilyRows(palette);
            var resp = FamilyResponses(palette);
            var tints = FamilyTints(palette);
            var cavities = FamilyCavities(palette);
            // FW3b's second pass: a villager's material takes the muted twins, made once per muted rule (one in the game).
            var mutedTables = new Dictionary<MutedRule, (Vector4[] Tints, Vector4[] Cavities)>();
            // FW3b: the same three tables with every family's look off (the gear sheet's before-pictures only).
            var respOff = resp.Select(v => new Vector4(v.X, 0f, 0f, 0f)).ToArray();
            var tintsOff = tints.Select(_ => new Vector4(1f, 1f, 1f, 0f)).ToArray();
            var cavitiesOff = new Vector4[cavities.Length];
            _paletteForDetails = palette;
            var miss = Linear(palette.Flair.Miss);
            // F2b-3: the fixed surface roles' albedo (linear, D17), in MaterialPaletteConfig.FixedRoles order: the colour a
            // record's surface code draws. A palette without one draws the miss colour there (and Load already said it).
            for (var i = 0; i < MaterialPaletteConfig.FixedRoles.Count && i < _inkSurface.Length; i++)
            {
                var c = palette.Fixed.TryGetValue(MaterialPaletteConfig.FixedRoles[i], out var sw) ? Linear(sw.Hex) : miss;
                _inkSurface[i] = new Vector4(c.R, c.G, c.B, 1f);
            }
            // F4: the family rows are kept, because each look's material writes them with its own finish slots in w
            // (ApplyDetail, 1 + slot), and the fixed roles' colours are the default role table's first rows.
            _familyPbr = pbr;
            _detailApply = m =>
            {
                m.SetShaderParameter(PFamilyResp, _familyLookOff ? respOff : resp);
                var (t, c) = (tints, cavities);
                if (_mutedOf.TryGetValue(m, out var rule))
                {
                    if (!mutedTables.TryGetValue(rule, out var mt))
                        mutedTables[rule] = mt = (FamilyTints(palette, rule), FamilyCavities(palette, rule));
                    (t, c) = mt;
                }
                m.SetShaderParameter(PFamilyTint, _familyLookOff ? tintsOff : t);
                m.SetShaderParameter(PFamilyCavity, _familyLookOff ? cavitiesOff : c);
                m.SetShaderParameter(PLookSatCap, rule is null ? 1f : (float)rule.MaxSaturation);
                m.SetShaderParameter(PDetailMiss, new Vector3(miss.R, miss.G, miss.B));
            };
            foreach (var w in _detailInstances)
                if (w.TryGetTarget(out var dm) && GodotObject.IsInstanceValid(dm)) ApplyDetail(dm);
        }
    }

    /// <summary>
    /// material-palette.json's <c>pbr</c> rows as the shader's 16 family slots, in SurfaceChart.SubClasses order: slot i
    /// is (sheen, clearcoat, anisotropy, 1) for the i-th family that has a row; every other slot (a family the palette
    /// misses, the spare codes 12-14 and the marked 15) is (0, 0, 0, 0), which the block draws as the miss. A family
    /// missing its row is a warning here and a red test (PeopleShaderSourceTests), never a borrowed response.
    /// </summary>
    internal static Vector4[] FamilyResponses(MaterialPaletteConfig palette)
    {
        // FW1: the cavity light share per family, in the same slots as FamilyRows; a slot with no row keeps F2e's 0.3 (its
        // vertices draw the miss anyway, FamilyRows' fourth component).
        // FW3b: y the row grain's period (tiles), z its depth, w the cavity colour's share (the family's look; all 0 on a
        // row that sets none, which the block reads as no grain and no cavity colour).
        var rows = new Vector4[16];
        for (var i = 0; i < rows.Length; i++) rows[i] = new Vector4((float)PbrRow.DefaultCavityLight, 0f, 0f, 0f);
        for (var i = 0; i < SurfaceChart.SubClasses.Count; i++)
            if (palette.Pbr.TryGetValue(SurfaceChart.SubClasses[i], out var r))
                rows[i] = new Vector4((float)r.CavityLight, (float)r.GrainPeriod, (float)r.GrainContrast, (float)r.CavityMix);
        return rows;
    }

    /// <summary>
    /// FW3b (the owner's rule 2): per sub-class, the family's TINT in linear light (material-palette.json pbr tint, an sRGB
    /// hex converted once, D17) with w 1, so the detail block multiplies the family's albedo by it: mail's raw ring iron
    /// greyer and darker than plate of the same metal. A slot with no row, or a row without a look (PbrRow.HasLook), is
    /// (1, 1, 1, 0): untinted, and never capped by a villager's look_sat_cap. <paramref name="muted"/>: a villager's table.
    /// </summary>
    internal static Vector4[] FamilyTints(MaterialPaletteConfig palette, MutedRule? muted = null)
    {
        var rows = new Vector4[16];
        for (var i = 0; i < rows.Length; i++) rows[i] = new Vector4(1f, 1f, 1f, 0f);
        for (var i = 0; i < SurfaceChart.SubClasses.Count; i++)
            if (palette.Pbr.TryGetValue(SurfaceChart.SubClasses[i], out var r) && r.HasLook)
            {
                // A villager's tint is muted (D20 on every colour the look brings in; the second pass of FW3b).
                var c = Linear(r.LookHexes(muted).Tint);
                rows[i] = new Vector4(c.R, c.G, c.B, 1f);
            }
        return rows;
    }

    /// <summary>
    /// FW3b: per sub-class, the colour seen in the family's pattern cavities and its row grain (material-palette.json pbr
    /// cavity, linear) with w 1; (0, 0, 0, 0) where the family has none, which the block draws as a darker tinted albedo.
    /// </summary>
    internal static Vector4[] FamilyCavities(MaterialPaletteConfig palette, MutedRule? muted = null)
    {
        var rows = new Vector4[16];
        for (var i = 0; i < SurfaceChart.SubClasses.Count; i++)
            if (palette.Pbr.TryGetValue(SurfaceChart.SubClasses[i], out var r) && r.LookHexes(muted).Cavity is { } hex)
            {
                // A villager's ring holes show the quiet coat colour, never the player's (D20 after the tint).
                var c = Linear(hex);
                rows[i] = new Vector4(c.R, c.G, c.B, 1f);
            }
        return rows;
    }

    internal static Vector4[] FamilyRows(MaterialPaletteConfig palette)
    {
        var rows = new Vector4[16];
        for (var i = 0; i < SurfaceChart.SubClasses.Count; i++)
        {
            var family = SurfaceChart.SubClasses[i];
            if (palette.Pbr.TryGetValue(family, out var r))
                rows[i] = new Vector4((float)r.Sheen, (float)r.Clearcoat, (float)r.Anisotropy, 1f);
            else
                GD.PushWarning($"[people] material-palette.json pbr has no row for surface family '{family}': its vertices draw the miss (D21)");
        }
        return rows;
    }

    /// <summary>The N x 8 ShapeProfile table (spec 3.9.9.1) as the shader's 2N vec4 (Core's SignStamp.Table: every shape word
    /// of the loaded rows in visual-rows.json's order, facets, ripple, rippleFreq, streaks | serration, edgeSerration,
    /// ribs, frontWidth), the word list that indexes it and the MISS row (`missing`, found by its word). FW1 (N17): no cap
    /// and no log - the array is as long as the rows - and a file with no `missing` row is an error, said once here,
    /// because a sign word with no row would then have no deliberately wrong outline to draw.</summary>
    internal static (IReadOnlyList<string> Words, Vector4[] Profile, int MissRow) ShapeProfiles(VisualRows rows)
    {
        var (words, p, miss) = SignStamp.Table(rows);
        var v = new Vector4[p.Length / 4];
        for (var i = 0; i < v.Length; i++) v[i] = new Vector4(p[4 * i], p[4 * i + 1], p[4 * i + 2], p[4 * i + 3]);
        if (miss < 0)
            GD.PushError($"[people] visual-rows.json has no '{SignStamp.MissWord}' shape row: a sign word with no row has no MISS outline to draw (D21, D136)");
        return (words, v, miss);
    }

    /// <summary>The row of a sign word in the ShapeProfile array (spec 3.9.9.1), or -1 for no sign (""). A word with no row
    /// draws the MISS row's outline (`missing`, D136: deliberately wrong) and is said ONCE per word (D21), never a silent
    /// clamp onto another word's row (FW1, N17).</summary>
    public static int ShapeIndex(string word)
    {
        lock (Gate)
        {
            var row = SignStamp.RowOf(_shapeWords, _shapeMiss, word, out var miss);
            if (miss && _shapeMissSaid.Add(word))
                GD.PushWarning($"[people] sign word '{word}' has no visual-rows.json shape row: it draws the '{SignStamp.MissWord}' outline (D21)");
            return row;
        }
    }

    /// <summary>
    /// Resolves the detail library's numbers into the shader's tables (spec 3.7.4 inkRoles, 3.7.8 edgeHighlight, 3.7.6
    /// patterns) and applies them to every detail material: the game passes the loaded <c>gear-details.json</c> library
    /// once it has loaded (PeopleLibrary.Context.Details). Until it has, the ink factors are 1 and the edge highlight is
    /// off: INK draws nothing, which <see cref="NewDetailLocked"/>'s warning says once, rather than a guessed copy of the
    /// library's numbers. PeopleLibrary's open calls it with the game's library (JF).
    /// </summary>
    public static void ConfigureDetails(GearDetailsConfig details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var roles = GearGrammar.InkRoles;
        var factor = new float[7];
        var playerOnly = new bool[7];
        var bright = new bool[7];
        for (var i = 0; i < roles.Count && i < 7; i++)
        {
            var role = roles[i];
            factor[i] = details.InkRoles.Factors.TryGetValue(role, out var f) ? (float)f : 1f;
            playerOnly[i] = GearGrammar.PlayerOnlyInkRoles.Contains(role);
            bright[i] = details.InkRoles.BrightRoles.Contains(role);
        }
        var edges = new Vector4[4];
        var edgeRow = details.InkRoles.EdgeRow.StartsWith("tiers.", StringComparison.Ordinal)
            ? details.InkRoles.EdgeRow["tiers.".Length..] : details.InkRoles.EdgeRow;
        for (var t = GearGrammar.MinTier; t <= GearGrammar.MaxTier; t++)
        {
            var on = TierQuality.On(edgeRow, t, details);
            edges[t - 1] = on
                ? new Vector4((float)TierQuality.Number(edgeRow, "width", t, details), (float)TierQuality.Number(edgeRow, "widthHeld", t, details),
                              (float)TierQuality.Number(edgeRow, "value", t, details), 1f)
                : Vector4.Zero;
        }
        var aniso = new float[InkRegions.PatternCount];
        for (var c = 0; c < aniso.Length; c++)
        {
            var word = c < GearGrammar.FieldPatterns.Count ? GearGrammar.FieldPatterns[c] : GearGrammar.Motifs[c - GearGrammar.FieldPatterns.Count];
            if (details.Patterns.TryGetValue(word, out var row) && row.Aniso is { } a) aniso[c] = (float)a;
        }
        // F2b-3: each fixed role's finish, from its own swatch's class (material-palette.json fixed: thread is matte) at T1,
        // through the one finish law; a role whose class has no row keeps the host's finish (w 0), and Load said it.
        var surfaceFinish = new Vector4[3];
        var palette = _paletteForDetails;
        for (var i = 0; i < MaterialPaletteConfig.FixedRoles.Count && i < surfaceFinish.Length; i++)
            if (palette is not null && palette.Fixed.TryGetValue(MaterialPaletteConfig.FixedRoles[i], out var sw) && details.Finish.ContainsKey(sw.Mat))
            {
                var (fr, fs, fm) = FinishRow.For(sw.Mat, GearGrammar.MinTier, details);
                surfaceFinish[i] = new Vector4(fr, fs, fm, 1f);
            }
        SetDetailTables(new DetailTables(factor, playerOnly, bright, edges, aniso, (float)details.InkRoles.BrightLumaCap, "gear-details.json")
        {
            SurfaceFinish = surfaceFinish,
        });
    }

    /// <summary>Installs resolved detail tables (from <see cref="ConfigureDetails"/>, or the details sheet's own) and
    /// re-applies every live detail material.</summary>
    public static void SetDetailTables(DetailTables tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        lock (Gate)
        {
            _tables = tables;
            foreach (var w in _detailInstances)
                if (w.TryGetTarget(out var dm) && GodotObject.IsInstanceValid(dm)) ApplyDetail(dm);
        }
    }

    /// <summary>
    /// The atlas, made once on first need (spec 5.12.5): PeopleAtlas.Build of Core's bytes, and per layer the RMS slope of
    /// its unfiltered (mip 0) gradient, the Toksvig scale pattern_rows.y carries. A failure turns the detail path off for
    /// the session with ONE error naming the cause (loud, D21's posture), and every look keeps its lite material.
    /// </summary>
    private static bool EnsureAtlasLocked()
    {
        if (_atlas is not null) return true;
        if (_atlasFailure is not null) return false;
        try
        {
            // The session's one texture (PeopleAtlas.Build caches it) over the process's one byte copy
            // (DetailAtlas.Current): the review of F2e found a second, private texture made here (JF).
            var layers = DetailAtlas.Current;
            InstallAtlasLocked(PeopleAtlas.Build(DetailAtlas.Version), layers, PeriodScales(AtlasPeriodTexels()));
            return true;
        }
        catch (Exception e)
        {
            _atlasFailure = $"the detail atlas could not be built ({e.GetType().Name}: {e.Message})";
            GD.PushError($"[people] {_atlasFailure}; the detail path is off and every look draws its lite material");
            return false;
        }
    }

    /// <summary>
    /// Installs an atlas made from <paramref name="layers"/> (Core's byte layout, DetailAtlas.BytesPerLayer each) in place
    /// of the one <see cref="DetailAtlas.Build"/> makes. The details sheet's synthetic stage uses it when Core's generators
    /// are not there yet (F2d builds them in parallel), and says so on the sheet; nothing in the game calls it.
    /// </summary>
    public static void UseAtlas(Texture2DArray atlas, byte[][] layers, float[] periodsPerTile)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(periodsPerTile);
        if (periodsPerTile.Length != layers.Length || periodsPerTile.Any(x => !(x >= 1f)))
            throw new ArgumentException("one periods-per-tile count (>= 1) per layer", nameof(periodsPerTile));
        lock (Gate)
        {
            _atlasFailure = null;
            InstallAtlasLocked(atlas, layers, periodsPerTile.Select(x => 1f / x).ToArray());
        }
    }

    /// <summary>
    /// DetailAtlas.PeriodTexels (F2d): the texels ONE period of each layer spans along u, in LayerIds order. F2e read it
    /// by name while F2d wrote it in parallel; JF, where the two first meet, binds it directly. A malformed table still
    /// throws, so the detail path stays OFF with one error rather than sampling every pattern at a guessed cell size.
    /// </summary>
    private static IReadOnlyList<(int U, int V)> AtlasPeriodTexels()
    {
        var cells = DetailAtlas.PeriodTexels;
        if (cells.Count == DetailAtlas.LayerIds.Count && cells.All(c => c.U > 0 && DetailAtlas.Size % c.U == 0))
            return cells;
        throw new InvalidOperationException("DetailAtlas.PeriodTexels (F2d: one period's cell in texels per layer, each dividing the tile) is malformed");
    }

    /// <summary>Per layer, the texture tiles one period spans (U / Size): pattern_scale's atlas entries.</summary>
    private static float[] PeriodScales(IReadOnlyList<(int U, int V)> cells)
        => cells.Select(c => (float)c.U / DetailAtlas.Size).ToArray();

    private static void InstallAtlasLocked(Texture2DArray atlas, byte[][] layers, float[] scales)
    {
        _atlas = atlas;
        _layerRmsSlope = layers.Select(RmsSlope).ToArray();
        _layerScale = scales;
        foreach (var w in _detailInstances)
            if (w.TryGetTarget(out var dm) && GodotObject.IsInstanceValid(dm)) ApplyDetail(dm);
    }

    /// <summary>The RMS length of a layer's mip-0 surface gradient (RG, 128 flat, spec 5.12.5), in gradient units: what a
    /// filtered sample's averaged length is compared with (API.md B1, the one Toksvig law's input).</summary>
    private static float RmsSlope(byte[] layer)
    {
        var n = DetailAtlas.Size * DetailAtlas.Size;
        if (layer.Length < 4 * n) return 0f;
        double sum = 0;
        for (var i = 0; i < n; i++)
        {
            // The tile slope in F2d's encoding (128 + 127 s), the same reading the shader's pd_tg makes.
            var gx = (layer[4 * i] - 128) / 127.0;
            var gy = (layer[4 * i + 1] - 128) / 127.0;
            sum += gx * gx + gy * gy;
        }
        return (float)Math.Sqrt(sum / n);
    }

    /// <summary>pattern_rows: per pattern code (InkRegions.PatternCode), its atlas layer (or -1), its RMS slope, its grain
    /// anisotropy and its analytic shape code. A word with neither a layer nor a shape (other than plain) is a loud error:
    /// a region of it would draw nothing.</summary>
    private static Vector4[] PatternRowsLocked()
    {
        var rows = new Vector4[InkRegions.PatternCount];
        for (var c = 0; c < rows.Length; c++)
        {
            var word = c < GearGrammar.FieldPatterns.Count ? GearGrammar.FieldPatterns[c] : GearGrammar.Motifs[c - GearGrammar.FieldPatterns.Count];
            var layer = DetailAtlas.LayerIndex(word);
            var shape = Array.IndexOf(AnalyticShapes, word);
            if (layer < 0 && shape <= 0 && word != "plain")
                GD.PushError($"[people] pattern '{word}' has no atlas layer and no analytic shape: a region of it draws nothing");
            var rms = layer >= 0 ? (layer < _layerRmsSlope.Length ? _layerRmsSlope[layer] : 0f) : (shape > 0 ? AnalyticRmsSlope[shape] : 0f);
            var aniso = _tables is { } t && c < t.PatternAniso.Length ? t.PatternAniso[c] : 0f;
            rows[c] = new Vector4(layer, rms, aniso, Math.Max(shape, 0));
        }
        return rows;
    }

    /// <summary>pattern_scale: per pattern code, x the texture tiles one period spans (an atlas layer's U / Size; 1 for an
    /// analytic pattern or a layer whose cell is unknown), y the layer's element lattice (DetailAtlas.ElementKinds; 0, the
    /// period cell, for an analytic pattern) and z its U in texels (Size for an analytic pattern, so floor(q / z) is its
    /// period cell): what pd_element reads to step the variation at the drawn ring (the S2.F4 review's blocker).</summary>
    private static Vector4[] PatternScalesLocked()
    {
        var scales = new Vector4[InkRegions.PatternCount];
        for (var c = 0; c < scales.Length; c++)
        {
            var word = c < GearGrammar.FieldPatterns.Count ? GearGrammar.FieldPatterns[c] : GearGrammar.Motifs[c - GearGrammar.FieldPatterns.Count];
            var layer = DetailAtlas.LayerIndex(word);
            scales[c] = layer >= 0 && layer < _layerScale.Length
                ? new Vector4(_layerScale[layer], DetailAtlas.ElementKinds[layer], DetailAtlas.PeriodTexels[layer].U, 0f)
                : new Vector4(1f, DetailAtlas.ElementCell, DetailAtlas.Size, 0f);
        }
        return scales;
    }

    /// <summary>Every per-config uniform of a detail material: the shared body and people numbers (Configure's), the family
    /// rows, the miss, the atlas, the pattern rows, the ink and edge tables, the sign profiles. Under Gate.</summary>
    private static void ApplyDetail(ShaderMaterial m)
    {
        _configured?.Invoke(m);
        _detailApply?.Invoke(m);
        if (_atlas is not null) m.SetShaderParameter(PDetailAtlas, _atlas);
        m.SetShaderParameter(PPatternRows, PatternRowsLocked());
        m.SetShaderParameter(PPatternScale, PatternScalesLocked());
        var t = _tables;
        var roles = new Vector4[7];
        for (var i = 0; i < 7; i++)
            roles[i] = t is null ? new Vector4(1f, 0f, 0f, 0f)
                : new Vector4(t.RoleFactor[i], t.RolePlayerOnly[i] ? 1f : 0f, t.RoleBright[i] ? 1f : 0f,
                              t.RoleRoughness.Length == 7 ? t.RoleRoughness[i] : 0f);
        m.SetShaderParameter(PInkRoles, roles);
        m.SetShaderParameter(PTierEdge, t?.TierEdge ?? new Vector4[4]);
        ApplyFinishLocked(m, t);
        if (t is not null) m.SetShaderParameter(PBrightLumaCap, t.BrightLumaCap);
        if (_shapeProfile.Length > 0) m.SetShaderParameter(PShapeProfile, _shapeProfile);
        m.SetShaderParameter(PStampLineRole, InkRegions.RoleCode("ink.dark"));
        m.SetShaderParameter(PStampFillRole, InkRegions.RoleCode("ink.bright"));
    }

    /// <summary>F4: the presentation numbers of the finish terms (term_shape; the shader's defaults): the value lift of
    /// bare metal at a fully worn edge, the roughness of the glimmer line and of a sparkle, a sparkle's radius in its
    /// cell. Finish-board numbers (F6 tunes them, with the clamp), not per-item rows.</summary>
    private static readonly Vector4 TermShape = new(0.25f, 0.06f, 0.03f, 0.18f);

    /// <summary>
    /// F4: a material's finish tables (role_table, finish_rows, tier_finish, term_scale, term_shape, variation_phase,
    /// iridescence) from the look's <see cref="LookFinish"/> bound to it (<see cref="SetLookFinish"/>, or
    /// <see cref="LookFinish.Identity"/>), with the fixed roles filled in as the role table's first rows, and family_pbr
    /// with each family's slot in w (1 + slot; a family with no row keeps 0, the miss). Under Gate.
    /// </summary>
    private static void ApplyFinishLocked(ShaderMaterial m, DetailTables? t)
    {
        var look = WithFixedRolesLocked(_lookFinishOf.TryGetValue(m, out var bound) ? bound : LookFinish.Identity, t);
        m.SetShaderParameter(PRoleTable, Vec4s(look.PackRoles()));
        m.SetShaderParameter(PFinishRows, Vec4s(look.PackSlots()));
        m.SetShaderParameter(PTierFinish, Vec4s(look.PackTiers()));
        m.SetShaderParameter(PTermScale, new Vector4(look.ElementPitch, look.TarnishPeriod, look.SparkleCell, look.GlimmerWidth));
        m.SetShaderParameter(PTermShape, TermShape);
        m.SetShaderParameter(PVariationPhase, look.VariationPhase);
        m.SetShaderParameter(PIridescence, look.Iridescence);
        var pbr = (Vector4[])_familyPbr.Clone();
        for (var i = 0; i < pbr.Length; i++)
            if (pbr[i].W > 0.5f) pbr[i].W = look.FamilyPbrW(i);
        m.SetShaderParameter(PFamilyPbr, pbr);
        m.SetShaderParameter(PReflClamp, _reflClamp);
    }

    /// <summary>F4: <paramref name="look"/> with FW1's fixed roles as its role table's first rows when it has no roles of
    /// its own: each fixed swatch's colour (material-palette.json <c>fixed</c>, linear) drawn with its own class's T1 finish
    /// (<see cref="DetailTables.SurfaceFinish"/>), exactly what ink_surface and ink_surface_finish carried. A notice of the
    /// fill (no slot left) is said once.</summary>
    private static LookFinish WithFixedRolesLocked(LookFinish look, DetailTables? t)
    {
        if (look.Roles.Count > 0) return look;
        var n = LookFinish.DefaultRoleWords.Count;
        var colours = new (float R, float G, float B)[n];
        var finishes = new FinishSlot?[n];
        for (var i = 0; i < n; i++)
        {
            var c = i < _inkSurface.Length ? _inkSurface[i] : Vector4.Zero;
            colours[i] = (c.X, c.Y, c.Z);
            if (t is not null && i < t.SurfaceFinish.Length && t.SurfaceFinish[i].W > 0.5f)
                finishes[i] = new FinishSlot { Roughness = t.SurfaceFinish[i].X, Specular = t.SurfaceFinish[i].Y, Metallic = t.SurfaceFinish[i].Z };
        }
        var full = look.WithDefaultRoles(colours, finishes, out var notices);
        foreach (var notice in notices)
            if (_finishNoticeSaid.Add(notice)) GD.PushWarning(notice);
        return full;
    }

    private static Vector4[] Vec4s(float[] f)
    {
        var v = new Vector4[f.Length / 4];
        for (var i = 0; i < v.Length; i++) v[i] = new Vector4(f[4 * i], f[4 * i + 1], f[4 * i + 2], f[4 * i + 3]);
        return v;
    }

    /// <summary>
    /// F4: binds a look's (or a held item's) finish tables to its detail material (<see cref="DetailInstance"/>,
    /// <see cref="HeldDetailInstance"/>) and re-applies them; null unbinds (the identity). The tables are the look
    /// assembly's, built from the item's JSON through the colour model (F3) and the modifier stack (F5); a table the
    /// shader cannot draw as written is refused (<see cref="LookFinish.Validate"/>, ArgumentException), never clamped.
    /// Main thread.
    /// </summary>
    public static void SetLookFinish(ShaderMaterial material, LookFinish? finish)
    {
        ArgumentNullException.ThrowIfNull(material);
        finish?.Validate();
        lock (Gate)
        {
            if (finish is null) _lookFinishOf.Remove(material); else _lookFinishOf.AddOrUpdate(material, finish);
            ApplyDetail(material);
        }
    }

    /// <summary>F4: the finish tables every detail material draws with until a look binds its own: the identity with the
    /// fixed roles filled in (their palette colours and T1 finishes). The starting point a look's builder appends its roles
    /// and slots to, so the fixed roles keep their codes.</summary>
    public static LookFinish DefaultLookFinish
    {
        get { lock (Gate) return WithFixedRolesLocked(LookFinish.Identity, _tables); }
    }

    /// <summary>
    /// F4: the reflection clamp of every lit people material (refl_clamp, see GroundFragment): x the blend of the stylized
    /// sky above the horizon (0: off, the shipped default), y the horizon light's factor it is capped at, z the night
    /// floor (a grey radiance, linear), w the factor on the ground below the horizon (1: unchanged). The game's numbers are
    /// material-palette.json's groundReflection clamp row, which <see cref="Configure"/> sets (FL); this call is the finish
    /// board's sweep instrument (FINISH_BOARD_CLAMP) and its restore. Main thread.
    /// </summary>
    public static void SetReflectionClamp(Vector4 clamp)
    {
        if (!float.IsFinite(clamp.X) || !float.IsFinite(clamp.Y) || !float.IsFinite(clamp.Z) || !float.IsFinite(clamp.W)
            || clamp.X is < 0f or > 1f || clamp.Y < 0f || clamp.Z < 0f || clamp.W is < 0f or > 1f)
            throw new ArgumentException($"refl_clamp {clamp}: x and w in [0, 1], y and z at least 0", nameof(clamp));
        lock (Gate) SetReflectionClampLocked(clamp);
    }

    /// <summary>FL: the clamp the loaded palette's row gives (<see cref="Configure"/>), what the game draws and what a sweep
    /// restores to.</summary>
    public static Vector4 PaletteReflectionClamp
    {
        get { lock (Gate) return _paletteReflClamp; }
    }

    private static Vector4 _paletteReflClamp = new(0f, 0.55f, 0f, 1f);

    // The clamp onto every lit people material made so far, and onto every one made after (Apply and the detail instances
    // read _reflClamp). Under Gate. Configure records it as the palette's too, before any sweep can move it.
    private static void SetReflectionClampLocked(Vector4 clamp)
    {
        _reflClamp = clamp;
        foreach (var m in new[] { _solid, _dither, _held })
            m?.SetShaderParameter(PReflClamp, clamp);
        _detailInstances.RemoveAll(w => !w.TryGetTarget(out var dm) || !GodotObject.IsInstanceValid(dm));
        foreach (var w in _detailInstances)
            if (w.TryGetTarget(out var dm)) dm.SetShaderParameter(PReflClamp, clamp);
    }

    /// <summary>The packed region table (InkRegions.Pack's MaxRecords x 12 floats) as the shader's PD_INK_VEC4S vec4s; an
    /// empty table is all zeros (no vertex points into it: a vertex with no region carries the sentinel, never index 0).</summary>
    private static Vector4[] RegionUniform(float[] packed)
    {
        var expect = InkRegions.MaxRecords * InkRegions.FloatsPerRecord;
        if (packed.Length != 0 && packed.Length != expect)
            throw new ArgumentException($"an INK region table is {expect} floats (InkRegions.Pack), not {packed.Length}", nameof(packed));
        var v = new Vector4[expect / 4];
        for (var i = 0; i < packed.Length / 4; i++)
            v[i] = new Vector4(packed[4 * i], packed[4 * i + 1], packed[4 * i + 2], packed[4 * i + 3]);
        return v;
    }

    // Whether the "no detail tables" warning has been said this session (it is said once, at the first detail material
    // made without them, never per material).
    private static bool _tablesWarned;

    private static ShaderMaterial NewDetailLocked(Shader shader, string name, float[] inkTable, bool brightInk, MutedRule? muted = null,
                                                  LookFinish? finish = null)
    {
        finish?.Validate();
        // Misses loud (D21; the tenet's item 8): a detail material made before ConfigureDetails (or with no library at all)
        // draws every INK region at factor 1 and no tier edge highlight - a look that silently lost its engraving and its
        // polish line. The caller still gets the material (the atlas field and the finish draw), and the session is told
        // once which call is missing.
        if (_tables is null && !_tablesWarned)
        {
            _tablesWarned = true;
            GD.PushWarning("[people] a detail material was made before PeopleShaders.ConfigureDetails (no detail library "
                           + "loaded, or the caller never configured it): INK draws nothing and the tier edge highlight is off "
                           + "on every detail material until the library's tables are set (spec 3.7.4, 3.7.8)");
        }
        var m = new ShaderMaterial { Shader = shader, ResourceName = name };
        // A villager's material is registered as muted BEFORE its first apply, so it never draws the player's tables.
        if (muted is not null) _mutedOf.AddOrUpdate(m, muted);
        // F4: likewise its finish tables, so it never draws a frame with the identity's.
        if (finish is not null) _lookFinishOf.AddOrUpdate(m, finish);
        ApplyDetail(m);
        m.SetShaderParameter(PInkRegions, RegionUniform(inkTable));
        m.SetShaderParameter(PInkBrightOn, brightInk ? 1f : 0f);
        _detailInstances.RemoveAll(w => !w.TryGetTarget(out var dm) || !GodotObject.IsInstanceValid(dm));
        _detailInstances.Add(new WeakReference<ShaderMaterial>(m));
        return m;
    }

    /// <summary>
    /// A look's own detail material (spec 5.12.4: the region table lives "on the look's own material instance"):
    /// PeopleDetail, or PeopleDetailDither for the dither override, with the look's packed INK region table
    /// (<paramref name="inkTable"/>, InkRegions.Pack, or empty), ink.bright on for a player's look
    /// (<paramref name="brightInk"/>; villagers never draw it, C6) and the tiles per worn plan unit (the base recipe's Unit
    /// times the race's gearScale), so the edge highlight's worn width meets z in tiles. <paramref name="muted"/> (FW3b's
    /// second pass): a villager's muted rule, or null for a player's or a preview's look: the family look then draws with
    /// the muted tint and cavity tables and is capped at the rule's maxSaturation, D20 after the tint (D188, R6), as the
    /// LOD1/LOD2 bake does. <paramref name="finish"/> (F4): the look's finish tables (<see cref="SetLookFinish"/>), null for
    /// the identity. Null while the detail path is off (<see cref="DetailAvailable"/>): the caller keeps the mesh's
    /// lite material. Main thread.
    /// </summary>
    public static ShaderMaterial? DetailInstance(float[] inkTable, bool dither, bool brightInk, float wornUnitTiles, MutedRule? muted = null,
                                                 LookFinish? finish = null)
    {
        ArgumentNullException.ThrowIfNull(inkTable);
        lock (Gate)
        {
            if (!_detailRegistered || _detailShader is null || !EnsureAtlasLocked()) return null;
            var m = NewDetailLocked(dither ? _detailDitherShader! : _detailShader, dither ? "PeopleDetailDither" : "PeopleDetail", inkTable, brightInk, muted, finish);
            m.SetShaderParameter(PWornUnitTiles, wornUnitTiles);
            m.SetShaderParameter(PEdgeHeld, 0f);
            return m;
        }
    }

    /// <summary>
    /// A held item's detail material (spec 3.9.14 item 7): PeopleHeldDetail with the item's packed region table, its sign
    /// (<paramref name="signShape"/> from <see cref="ShapeIndex"/>, -1 none) and its cartouche (the field region index of
    /// the cartouche's part, s0, s1, R; chart tiles); <paramref name="muted"/> a villager's muted rule, as on
    /// <see cref="DetailInstance"/>; <paramref name="finish"/> the item's finish tables, as there. Null while the detail
    /// path is off. Main thread.
    /// </summary>
    public static ShaderMaterial? HeldDetailInstance(float[] inkTable, int signShape, Vector4 cartouche, bool brightInk, MutedRule? muted = null,
                                                     LookFinish? finish = null)
    {
        ArgumentNullException.ThrowIfNull(inkTable);
        lock (Gate)
        {
            if (!_detailRegistered || _heldDetailShader is null || !EnsureAtlasLocked()) return null;
            var m = NewDetailLocked(_heldDetailShader, "PeopleHeldDetail", inkTable, brightInk, muted, finish);
            m.SetShaderParameter(PEdgeHeld, 1f);
            m.SetShaderParameter(PSignShape, signShape);
            m.SetShaderParameter(PSignCartouche, cartouche);
            return m;
        }
    }

    /// <summary>The detail sheet's switch for B3's reference capture: 0 draws the analytic terms unfaded (the aliasing
    /// reference whose mean the faded image must keep), 1 is the game. Applied to the given material only.</summary>
    internal static void SetFade(ShaderMaterial m, bool on) => m.SetShaderParameter(PDetailFadeOn, on ? 1f : 0f);

    /// <summary>
    /// THE PREWARM (API.md B9; spec 5.12.7): every (detail variant, vertex format) pair the game can draw is drawn ONCE in
    /// a small off-screen SubViewport that shares <paramref name="host"/>'s world (the same environment, lights and
    /// shadows: pipeline specialisation depends on them), during a loading phase, so the first gameplay frame compiles no
    /// pipeline (FP measured an ~800 ms hitch without it and ~0.5 ms with it). The pairs are the three variants on the two
    /// look formats (the detail levels: CUSTOM2 RGBA_FLOAT with the bind channels; LOD0: RGBA_HALF without) - six - and,
    /// FW3b, the energy membrane's detail variant on the same two (the film surface), eight; I1 adds its viewmodel variants. The viewport frees itself after three drawn frames. Returns the pairs scheduled (0 when
    /// the detail path is off). Main thread.
    /// </summary>
    public static int PrewarmDetail(Node host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!DetailAvailable) return 0;
        var hostVp = host.GetViewport();
        var world = hostVp?.FindWorld3D();
        if (hostVp is null || world is null) return 0;
        // The pipeline a draw needs is keyed by the shader, the vertex format AND the render pass (the framebuffer's MSAA,
        // HDR and AA modes) and the environment's features (SSAO, fog, glow): a prewarm drawn under different settings
        // compiles pipelines the game never uses and leaves the real ones to hitch at the first frame. So the off-screen
        // viewport copies the host viewport's 3D render settings and its camera's environment and attributes.
        var vp = new SubViewport
        {
            Name = "PeopleDetailPrewarm", Size = new Vector2I(64, 64), Msaa3D = hostVp.Msaa3D,
            ScreenSpaceAA = hostVp.ScreenSpaceAA, UseTaa = hostVp.UseTaa, UseDebanding = hostVp.UseDebanding,
            UseHdr2D = hostVp.UseHdr2D, TransparentBg = hostVp.TransparentBg, Scaling3DMode = hostVp.Scaling3DMode,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, World3D = world,
        };
        host.AddChild(vp);
        // Far below the world, where nothing of the game stands, looking at its own six limbs.
        var origin = new Vector3(0f, -4000f, 0f);
        var hostCam = hostVp.GetCamera3D();
        var cam = new Camera3D { Fov = 60f, Current = true, Environment = hostCam?.Environment, Attributes = hostCam?.Attributes };
        vp.AddChild(cam);
        cam.Position = origin + new Vector3(0f, 0f, 3f);
        var pairs = 0;
        var empty = Array.Empty<float>();
        foreach (var (dither, held) in new[] { (false, false), (true, false), (false, true) })
            foreach (var half in new[] { false, true })
            {
                var mat = held ? HeldDetailInstance(empty, -1, new Vector4(-1f, 0f, 0f, 0f), false) : DetailInstance(empty, dither, false, 1f);
                if (mat is null) continue;
                var at = origin + new Vector3(-1.5f + pairs * 0.6f, 0f, 0f);
                var node = PeopleAssets.PrewarmLimb(vp, at, half, skinned: !held);
                node.MaterialOverride = mat;
                pairs++;
            }
        // FW3b: the film surface's detail variant on both look formats (a skinned limb, as a look's surface 1 is): its
        // pipeline is keyed by its own transparent render pass, so a Solteria's first wing frame would compile it.
        foreach (var half in new[] { false, true })
        {
            var at = origin + new Vector3(-1.5f + pairs * 0.6f, 0f, 0f);
            var node = PeopleAssets.PrewarmLimb(vp, at, half, skinned: true);
            node.MaterialOverride = Membrane(MaterialPaletteConfig.FilmRow, detail: true);
            pairs++;
        }
        cam.LookAt(origin, Vector3.Up);
        var frames = 0;
        Callable? tick = null;
        void Count()
        {
            if (++frames < 3) return;
            RenderingServer.Singleton.Disconnect(RenderingServer.SignalName.FramePostDraw, tick!.Value);
            if (GodotObject.IsInstanceValid(vp)) vp.QueueFree();
        }
        tick = Callable.From(Count);
        RenderingServer.Singleton.Connect(RenderingServer.SignalName.FramePostDraw, tick.Value);
        return pairs;
    }

    private static ShaderMaterial Get(ref ShaderMaterial? slot, string code, string name)
    {
        var cached = Volatile.Read(ref slot);
        if (cached is not null) return cached;
        lock (Gate)
        {
            if (slot is not null) return slot;
            // ResourceName is the spec's shader name, so a material seen in the debugger or a resource dump says which of
            // the four it is.
            var m = new ShaderMaterial { Shader = new Shader { Code = code, ResourceName = name }, ResourceName = name };
            Volatile.Write(ref slot, m);
            _configured?.Invoke(m);
            return m;
        }
    }
}
