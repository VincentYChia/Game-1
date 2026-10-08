using System.Threading;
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
    internal const string PeopleBodyOverrides = @"
    BACKLIGHT = vec3(0.0);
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
void fragment() {" + LitFragmentBody + PeopleBodyOverrides + @"}
";

    // PeopleDither (spec 5.11): PeopleSolid plus BodyDither's discard, swapped onto surface 0 only while the view switch
    // dithers the body in (D43: state.w from PersonFrame.Dither01). Because the discard reads instance uniforms in
    // fragment(), Godot runs this fragment in the shadow pass too, as it does for the enemies' dither.
    internal const string PeopleDitherCode = LitHeader + Common + PeopleUniforms + PeopleDitherVertex + @"
void fragment() {" + PeopleDitherDiscard + LitFragmentBody + PeopleBodyOverrides + @"}
";

    // PeopleHeld (spec 5.11): the same lit model for the unskinned held items (weapons, shields, tools, props, the arrow).
    // Skinning is a property of the mesh, not of the shader: a held mesh simply carries no bone arrays.
    internal const string PeopleHeldCode = LitHeader + Common + PeopleUniforms + PeopleVertex + @"
void fragment() {" + LitFragmentBody + PeopleHeldOverrides + @"}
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
        }
        lock (Gate)
        {
            _configured = Apply;
            foreach (var m in new[] { _solid, _dither, _held, _glyph })
                if (m is not null) Apply(m);
            _ = Solid; _ = Dither; _ = Held; _ = Glyph;
        }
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
