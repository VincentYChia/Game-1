using System.Globalization;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

/// <summary>One material swatch: its sRGB albedo "#RRGGBB" and the creature body system's shading class
/// (a key of creature-bodies.json shading.materials: metal, vinyl, matte, gloss, crystal, ...).</summary>
public sealed record MaterialSwatch(string Hex, string Mat)
{
    /// <summary>
    /// F3 (PLAN row F3, "metal f0"; the owner's checkpoint-A metal direction: "physical steel, but never alone"): a metal's
    /// PHYSICAL reflectance at normal incidence, "#RRGGBB" sRGB, or null. WHY A SECOND COLOUR. The albedo hex was doing two
    /// jobs: the diffuse read every T33 and luma rule is written against (at most 0.40 luma, so a plate never out-shines the
    /// noon ground), and the colour a metal's specular takes, where it is far too dark (steel #3E5566 as F0 read as blue
    /// plastic, RC1). Kept apart, the albedo keeps every read-apart rule and the specular can be physical (steel about
    /// #C4C7CA). Optional: a metal without one reads by its albedo, as before; the shader term that takes it is F4's.
    /// </summary>
    public string? F0 { get; init; }

    /// <summary>
    /// F9: the surface FAMILY a FIXED palette role (<see cref="MaterialPaletteConfig.Fixed"/>: thread, the furs) carries
    /// when nothing material-of-role's chain can name one (a fixed colour has no material to look a family up by). Null
    /// for a <see cref="MaterialPaletteConfig.Materials"/> row (a real material's family comes from its own
    /// <c>byMaterial</c> row, F7m), so the held bake's <c>FamilyOfKey</c> reads it instead of a hand list of fixed-role
    /// words (audit MOD-A: "a word list that must be kept in step with the fixed table by hand" is the kind of copy
    /// this row closes).
    ///
    /// REQUEST IT7-5 / IT8d-5 ITEM 1 (2026-11-27/28): optional on a <see cref="MaterialPaletteConfig.Swatches"/> row
    /// too, for the same reason: a SWATCH-sourced colour role (the derived colourway's <c>cord</c> and <c>tie</c>, a
    /// dark lacing) carries no material either, so <c>FamilyOfKey</c> drew it as the shader's unknown-family MISS
    /// magenta, silently - a class that used one before the vessel's (IT8d) was never seen. It is optional (a swatch
    /// with none still reads "", today's behaviour) rather than derived from the swatch's own <c>Mat</c> shading class
    /// (vinyl, matte, ...), because that class is a FINISH word, not a family one, and a future metal swatch sharing a
    /// finish with a cloth one would otherwise mis-derive.
    /// </summary>
    public string? Family { get; init; }
}

/// <summary>The flair and miss swatches (section 3.4): glyph, glint and miss colours with their emission
/// strengths, and the hum's emission strength (its hue comes from the element's visual row).</summary>
public sealed record FlairSwatches(string Glyph, double GlyphEmit, string Glint, double GlintEmit, double HumEmit,
                                   string Miss);

/// <summary>
/// Revision 4 (people spec 5.12.7, RF's fix 1; F2e): the material RESPONSE of one surface family that the per-vertex
/// finish bytes have no room for. The finish (roughness, specular, metal) is already per vertex (CUSTOM0.g/b, CUSTOM1.a,
/// rewritten per shading class and tier at assembly, 5.12.6); what the detail shader cannot get any other way is this:
/// <see cref="Sheen"/> the per-vertex cloth sheen (Godot's RIM: linen 0.25, wool 0.40, the gambeson 0.20, skin 0.10),
/// <see cref="Clearcoat"/> the polish lobe a tier 3-4 piece gains (a garnish, API.md B6: the shader ramps it in over
/// tiers 3-4, so a tier read never rests on it) and <see cref="Anisotropy"/> the stretch of the highlight along the
/// part's grain (the TANGENT: quilting channels 0.15, fur strands 0.40). Each is a fraction in [0, 1].
/// </summary>
public sealed record PbrRow(double Sheen, double Clearcoat, double Anisotropy)
{
    /// <summary>
    /// FW1 (the joint window's item 4; spec 5.12.7): the share of the family's own occlusion - its surface pattern's
    /// cavity (mail ring holes, quilting seams) and its contact AO - that reaches the DIRECT light (Godot's
    /// AO_LIGHT_AFFECT), a fraction in [0, 1]. A closed surface keeps F2e's 0.3 (baked contact darkens the ambient and
    /// only partly the sun, B5). A PERMEABLE layer differs in kind: the sun that falls into the gaps between mail rings
    /// lands on the coat beneath and does not come back, so the rings' own shadowing darkens the direct light too, and at
    /// play distance, where a ring is under a pixel, that is most of what mail looks like against a plate of the same
    /// steel (B2). The family's response, never its colour: its albedo is untouched (C8, C9). Optional in the file
    /// (absent reads 0.3, F2e's constant), so every row written before FW1 reads as before.
    /// </summary>
    public double CavityLight { get; init; } = DefaultCavityLight;

    /// <summary>F2e's AO_LIGHT_AFFECT, the cavity light share of a family whose row does not set its own.</summary>
    public const double DefaultCavityLight = 0.3;

    // ---- FW3b (the owner's CP1 answer "mail-darkness" and new rule 2, 2026-10-16): the family's LOOK in colour --------
    //
    // WHY THESE EXIST. FW1 separated mail from plate by its RESPONSE alone (its own finish row and the cavity light above),
    // under the then-rule "never recolour mail", and the details sheet's cylinders passed B2 (16 luma at 8 and 14 tiles).
    // The owner, looking at it: "The mail is not really visible ... you can color and you can texture and you can texture
    // with color. Use all techniques available to create readability and good visual design." Rule 2 supersedes "never
    // recolour mail". A response cannot do it alone: at 8 tiles a ring is 2.4 px, at 14 tiles 1.4 px, so the rings filter
    // to their mean and a steel coat beside steel plate is the same hue at a slightly different value. What a painter does
    // with mail is three things at once, and each is one number here, read by the detail shader per family (spec 5.12.7):
    //   - a value and hue step for the whole coat (Tint): raw ring iron is greyer and darker than blued, polished plate;
    //   - the colour seen THROUGH the rings (Cavity, CavityMix): the holes show the padded coat beneath, a warm dark brown,
    //     not black, so the filtered mean is a warm dark steel that reads as a different material at any distance;
    //   - a band-limited ROW GRAIN (GrainPeriod, GrainContrast): the horizontal rows of rings, a few pixels apart at 8 and
    //     14 tiles, drawn in the cavity colour, so mail reads as a textured layer between plates instead of a flat one.
    // All three are the FAMILY's (keyed like the rest of this row), so every mail asset of every metal reads as mail by one
    // rule, and a new family (scale, lamellar, a quilted coat) is a row, never code. Absent fields leave the family as
    // FW1 left it: Tint #FFFFFF, no cavity colour, no grain.

    /// <summary>FW3b: the colour the family's albedo is multiplied by, "#RRGGBB" authored in sRGB like every colour in
    /// this file and multiplied in linear light by the shader (#FFFFFF leaves the albedo as baked). A value and hue step for
    /// the whole family: mail's raw ring iron is greyer and darker than plate of the same metal.</summary>
    public string Tint { get; init; } = NoTint;

    /// <summary>FW3b: the colour seen in the family's surface-pattern cavities (where the atlas height is low: mail's ring
    /// holes), "#RRGGBB" sRGB, or null for none. Mixed in by <see cref="CavityMix"/> times the cavity depth, so the coat
    /// beneath shows through the rings in its own warm dark rather than as a black hole.</summary>
    public string? Cavity { get; init; }

    /// <summary>FW3b: how much of a full cavity takes <see cref="Cavity"/>'s colour, a fraction in [0, 1] (0 with no
    /// cavity colour).</summary>
    public double CavityMix { get; init; }

    /// <summary>FW3b: the period of the family's row grain along the chart's v, in tiles (0: no grain). For mail the
    /// horizontal rows of rings: a few pixels apart at 8 and 14 tiles, so a coat reads as textured where single rings
    /// cannot.</summary>
    public double GrainPeriod { get; init; }

    /// <summary>FW3b: the row grain's depth, a fraction in [0, 1]: at a full trough the albedo takes the cavity colour
    /// (or darkens by this much where the family has none). Band-limited by footprint in the shader, so it fades to its
    /// mean, never to an alias, past the distance it can be drawn.</summary>
    public double GrainContrast { get; init; }

    /// <summary>The no-op tint.</summary>
    public const string NoTint = "#FFFFFF";

    /// <summary>FW3b: whether the family has a LOOK at all (a tint other than #FFFFFF, a cavity share or a grain): the one
    /// test the LOD1/LOD2 bake (LookAssembler.FamilyLookMean returns null without one) and the detail shader's tables
    /// (family_tint.w, which also gates a villager's saturation cap) share, so a family without a look - skin, the
    /// identity colours of every race - is never tinted and never capped by it.</summary>
    public bool HasLook => !string.Equals(Tint, NoTint, StringComparison.OrdinalIgnoreCase) || CavityMix != 0 || GrainContrast != 0;

    /// <summary>
    /// FW3b's second pass (D188, R6: the villager muted transform is applied after every tint): the two colours the
    /// family's look brings in, its tint and its cavity colour, as a look wearing it shows them - as authored for a player,
    /// each through D20's transform (RoleTints.Mute) for a villager (<paramref name="muted"/> its rule). The one place
    /// both the LOD1/LOD2 bake (LookAssembler.FamilyLookMean) and the detail shader's tables (PeopleShaders.FamilyTints
    /// and FamilyCavities) take them from, so the drawn LOD0 and the baked LOD1 of a villager mute alike.
    /// </summary>
    public (string Tint, string? Cavity) LookHexes(MutedRule? muted)
        => muted is null ? (Tint, Cavity) : (RoleTints.Mute(Tint, muted), Cavity is null ? null : RoleTints.Mute(Cavity, muted));
}

/// <summary>
/// FW3b (the owner's CP1 answer "polished-metal-sky", 2026-10-16: "Real metal plus a ground reflection for gear only"):
/// how people's gear metal sees the ground below the horizon. WHY. A mirror shows what is around it, and the lower half of
/// the game's sky is flat grey (WorldLook's ground horizon and bottom colours): no reflection probe or screen-space
/// reflection in the game ever shows the grass, so a polished, fully metallic plate read as a dark navy mirror and FW1 had
/// to lower metalness as metal polished (0.80 to 0.60) to keep T4 from reading darker than T1. The owner chose real metal
/// instead: metalness rises with polish (gear-details.json finish), and the people shaders replace the environment
/// radiance a METAL surface reflects below the horizon with the radiance of the sunlit ground, computed every frame from
/// the world's own sun and ambient light (PeopleShaders.FollowWorldLight), so it follows the time of day and is near zero
/// at night. World, terrain and creatures are untouched: only the people materials read it, and only in proportion to
/// METALLIC (skin, cloth and leather keep the sky). It is a stand-in reflection (one colour for the whole ground), not a
/// true one.
/// </summary>
/// <param name="Strength">The blend toward the ground radiance where a metal surface reflects straight down, in [0, 1]
/// (1: the ground replaces the sky's lower half in a full metal's reflection; 0: off, the sky as before).</param>
/// <param name="HorizonSoft">Half the width of the horizon blend on a mirror-smooth surface, in units of the reflected
/// direction's world y (the shipped 0.30: the ground fades in between about 17.5 degrees above and below the horizon,
/// asin 0.30; 0.15 would halve it to 8.6 degrees, a crisper mirror line - CP1's narrow crop shows both).</param>
/// <param name="RoughWiden">How much roughness widens that blend (a rough metal sees a wide patch of sky and ground at
/// once, so its horizon is soft): the half width is HorizonSoft + RoughWiden x roughness.</param>
/// <param name="Saturation">The reflected ground's colour saturation, a fraction in [0, 1] of the grass's own (1: the
/// ground's full green; 0: its luminance only). WHY BELOW 1: FW3b's first capture reflected the full green and every
/// steel cylinder and cuirass read as green jade - the reflection took the material's HUE, which D18 gives to the albedo
/// alone. The ground a metal mirrors is far, hazed and blurred by the metal's roughness, so it carries its brightness
/// (the point: polished steel is a bright mirror) and only a little of its colour; the metal keeps its own hue through its
/// F0, and steel still reads as steel.</param>
public sealed record GroundReflectionRow(double Strength, double HorizonSoft, double RoughWiden, double Saturation)
{
    /// <summary>
    /// FW4w (spec section 16 #77, "at night, metal reads near cloth"; the owner's rule 4 of 2026-10-16: "if you are having
    /// difficulty with readability, you can embellish more and draw for style not realism. Think about how animators
    /// stylize their art"): THE EDGE SHEEN, metal's night read. WHY. With the sun hidden the only light is a dim ambient
    /// and a navy sky, so cloth (diffuse) and steel (a mirror of that dark sky over the darker ground) came out the same
    /// flat dark value, and nothing said "metal" (FW3's gear sheet: night luma 8.3-10.8 for steel T1-T4 against 10.5 for
    /// cloth). A painter keeps metal metal at night by VALUE GROUPING and a bright EDGE: the body stays dark, and a thin,
    /// cool line of reflected sky runs along every silhouette edge that turns away from the viewer - moonlight on a blade.
    /// So the people shaders lay, where a metal surface is seen at a grazing angle (its silhouette edge, whichever way its
    /// reflection points: the cameras look down, so a physical edge reflection would show the dark ground), the sky's
    /// horizon light lifted to at least <see cref="EdgeSheenFloor"/> over the reflection: a stylised rim, like an
    /// animator's. By day the horizon is far brighter than the floor, so the rim is a thin bright line of sky on the turning
    /// edge; at night the floor wins and a moonlit edge appears. It is RADIANCE, never EMISSION: Godot's own
    /// specular pipeline takes it (the metal's F0, the BRDF by roughness, the specular occlusion), weighted by METALLIC,
    /// so cloth, skin and leather never get it and a metal's mean value barely moves - the edge reads, the body does not
    /// glow (the gear sheet's night rows measure both). 0 = off (FW3b's response exactly).
    /// </summary>
    public double EdgeSheen { get; init; }

    /// <summary>FW4w: the fresnel exponent of the edge sheen (1 - |N.V|)^power: higher keeps it a thinner line at the
    /// very silhouette. The shipped row's 2 lifts the sheen past a tenth of its strength over about the outer quarter of
    /// each side of a cylinder (|x| over 0.73 of its radius); 3, the default when the key is absent, over about the outer
    /// sixth (|x| over 0.84).</summary>
    public double EdgeSheenPower { get; init; } = 3.0;

    /// <summary>FW4w: "#RRGGBB" (sRGB), the least light the edge sheen reflects: the night sky's horizon, lifted to a
    /// moonlit value and kept cool (a stylised key light, rule 4). "#000000" leaves the sky's own horizon.</summary>
    public string EdgeSheenFloor { get; init; } = "#000000";

    /// <summary>
    /// FL (request F6-1; checkpoint A decision 3, "physical steel, but never alone ... a stylized reflection that darkens at
    /// every angle"; checkpoint B's B1 (b), F6's runB): THE REFLECTION CLAMP's row, which PeopleShaders.Configure hands to
    /// every lit people material (refl_clamp, F4's GroundFragment). WHY. A physical-F0 metal mirrors the raw sky, and the
    /// game's noon sky is pale: polished metal washed out into it on the finish board (87 of 144 cells with no dark side,
    /// VI-35). The clamp replaces the sky a metal reflects above the horizon with a stylized one: blended in by
    /// <see cref="ClampSky"/>, capped at the horizon light times <see cref="ClampCap"/>, never below
    /// <see cref="ClampNightFloor"/> (a grey radiance, linear: metal at night keeps a bounded value instead of a black
    /// mirror), and the ground below the horizon scaled by <see cref="ClampGround"/>. All four keys are optional; absent,
    /// each is the shader's own identity (0, 0.55, 0, 1), so a palette written before them draws exactly what it drew.
    /// </summary>
    public double ClampSky { get; init; }

    /// <summary>See <see cref="ClampSky"/>: the horizon light's factor the stylized sky is capped at, at least 0.</summary>
    public double ClampCap { get; init; } = 0.55;

    /// <summary>See <see cref="ClampSky"/>: the night floor, a grey radiance (linear), at least 0. B1 (b) raises it only
    /// until Drill 3's game14 night contrast reaches 1.35, never brighter than noon (W11's measure).</summary>
    public double ClampNightFloor { get; init; }

    /// <summary>See <see cref="ClampSky"/>: the factor on the ground a metal reflects below the horizon, in [0, 1].</summary>
    public double ClampGround { get; init; } = 1.0;
}

/// <summary>
/// FW3b (the owner's Solteria answer, 2026-10-16: "the soltera wings should gain energy membrane so they actually become
/// wings not arches"): one ENERGY MEMBRANE material row - a generic, data-driven film any people feature or gear piece can
/// use, translucent and emissive with a soft edge glow and a faint inner pattern. Drawn by PeopleShaders' membrane
/// variants on a look's FILM SURFACE (surface 1: every part whose swatch has the shading class <c>flame</c>, which the
/// body mesher already routes to its own non-solid, always-DETAIL surface, D37), the film's colour taken from the part's
/// own swatch and multiplied by <see cref="Tint"/>, so one row serves every people's colour. The detail library's API
/// (scratchpad/w19/F1c/API.md section 15) documents the surface role.
/// </summary>
/// <param name="Tint">"#RRGGBB" (sRGB) the swatch colour is multiplied by (#FFFFFF keeps it).</param>
/// <param name="Alpha">The film's opacity seen face-on, in [0, 1].</param>
/// <param name="EdgeAlpha">Its opacity at grazing view, in [0, 1] (a film seen edge-on is a line of light, so it is
/// more opaque there).</param>
/// <param name="EdgePower">The fresnel exponent that blends Alpha to EdgeAlpha and the glow to EdgeEmit (higher: a
/// thinner rim).</param>
/// <param name="Emit">The film's own glow face-on, as a multiple of its colour (light it gives off: it glows at night by
/// design, an energy film is a light).</param>
/// <param name="EdgeEmit">The glow at grazing view (the soft edge glow), as a multiple of its colour.</param>
/// <param name="Pattern">The faint inner pattern: one of <see cref="MaterialPaletteConfig.MembranePatterns"/>.</param>
/// <param name="PatternPeriod">The pattern's cell size in tiles, on the part's own surface chart (it rides the skin).</param>
/// <param name="PatternContrast">The pattern's depth in [0, 1]: its lines brighten the glow and the opacity by this
/// fraction (faint: 0.2-0.4).</param>
public sealed record MembraneRow(string Tint, double Alpha, double EdgeAlpha, double EdgePower, double Emit, double EdgeEmit,
                                 string Pattern, double PatternPeriod, double PatternContrast)
{
    // FW4w (the owner's rule 4 of 2026-10-16, "embellish more and draw for style not realism"; JC3-6 / LC9-1: the film
    // read PALER than the interim violet at 28-56 tiles, and the wings still read as arches with a light inner edge; the
    // owner's art, w15/ref/Solteria 2.png: a bright violet, veined, glowing sheet). Three STYLE levers, each optional and
    // each neutral at its default, so FW3b's row draws exactly as before: how an animator paints an energy wing -
    // saturated colour, glowing filaments, and a white-hot rim.

    /// <summary>FW4w: the film colour's HSV saturation gain (sRGB; value and hue kept, capped at full saturation): 1 keeps
    /// the swatch, the shipped 1.9 pushes the Solteria's lavender (#7868B4, 0.42) to a vivid violet (near 0.8). A GAIN,
    /// not a target, so a muted (villager) film, whose vertex colour was muted first (JC3-7), stays proportionally
    /// quieter.</summary>
    public double Saturate { get; init; } = 1.0;

    /// <summary>FW4w: extra glow on the pattern's lines, as a multiple of the colour (the veins burn brighter than the
    /// sheet between them). 0 keeps FW3b's (1 + 2 x contrast) brightening only. Faded with the lines to their mean, so the
    /// far film is evenly brighter, never banded.</summary>
    public double VeinEmit { get; init; }

    /// <summary>FW4w: how far the edge glow runs toward white-hot, in [0, 1]: the stylised energy rim (a thin, brighter,
    /// paler line where the film turns edge-on), mixed toward the colour's own brightest channel, so it whitens without
    /// changing its hue family.</summary>
    public double EdgeWhite { get; init; }

    /// <summary>
    /// FW4w: the film colour as the membrane material draws it before light and glow, in LINEAR rgb - the swatch's HSV
    /// saturation multiplied by <see cref="Saturate"/> (value and hue kept, capped at full saturation), then the sRGB
    /// decode - the shader head's arithmetic exactly (PeopleShaders.MembraneFragmentHead), so the assembly can reason
    /// about what a film will look like.
    /// </summary>
    public (double R, double G, double B) DrawnLinear(LookColor c)
    {
        var mx = Math.Max(c.R, Math.Max(c.G, c.B));
        var s = mx > 0 ? (mx - Math.Min(c.R, Math.Min(c.G, c.B))) / mx : 0;
        var gain = s > 0 ? Math.Min(Saturate, 1.0 / s) : 1.0;
        static double Lin(double x) => x < 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        return (Lin(mx - (mx - c.R) * gain), Lin(mx - (mx - c.G) * gain), Lin(mx - (mx - c.B) * gain));
    }

    /// <summary>FW4w: the linear luminance of <see cref="DrawnLinear"/>: how much light the film gives off per unit of glow
    /// (its emission is this colour times the glow).</summary>
    public double DrawnLuminance(LookColor c)
    {
        var (r, g, b) = DrawnLinear(c);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    /// <summary>
    /// FW4w (JC3-7; D196, R6, D20): a film colour as a VILLAGER's look shows it. First D20's muted transform exactly
    /// (RoleTints.Mute: saturation x 0.55, capped at 0.45, hue and value kept), as every other colour of a muted look.
    /// Then, because a film is a LIGHT and not a reflecting surface, its value is lowered (hue and the muted saturation
    /// kept) until the light it gives off is no more than the player's film of the same swatch: D20 keeps value, and a
    /// paler colour of the same value is a BRIGHTER light (the Solteria's #7868B4 muted to #938AB4 gives 1.6 times the
    /// luminance, and after the film's saturation gain about twice), so a villager's wings would have glowed louder,
    /// whiter than a player's - the opposite of muted. Holding the drawn luminance makes the villager's film the same
    /// light with less colour: quieter, as the rest of a villager's look is. A colour whose muted form is already no
    /// brighter is returned as D20 gives it. The printed hex is checked after rounding and stepped down one 8-bit level
    /// at a time, so the promise holds on the bytes the mesher bakes.
    /// </summary>
    public string MuteFilm(string hex, MutedRule rule)
    {
        var mutedHex = RoleTints.Mute(hex, rule);
        var target = DrawnLuminance(LookColor.FromHex(hex));
        var muted = LookColor.FromHex(mutedHex);
        if (DrawnLuminance(muted) <= target) return mutedHex;
        var (h, s, v) = muted.ToHsv();
        double lo = 0, hi = 1;
        for (var i = 0; i < 40; i++)
        {
            var mid = 0.5 * (lo + hi);
            if (DrawnLuminance(LookColor.FromHsv(h, s, v * mid)) <= target) lo = mid; else hi = mid;
        }
        var k = lo;
        var outHex = LookColor.FromHsv(h, s, v * k).ToHex();
        for (var i = 0; i < 8 && DrawnLuminance(LookColor.FromHex(outHex)) > target && k > 0; i++)
        {
            k = Math.Max(0, k - 1.0 / 255.0);
            outHex = LookColor.FromHsv(h, s, v * k).ToHex();
        }
        return outHex;
    }
}

/// <summary>
/// material-palette.json: the ONE material table for people gear (people spec 3.4, D18), keyed by material and
/// never by tier, plus the value bands (D19), the trim value step, the void, flair and tabard swatches and the
/// emblem value.
///
/// NAMED ...Config ON PURPOSE. Game1.Godot already has a MaterialPalette (the crafting Control, fact 58); a
/// second type of that name one namespace away is a using-directive away from the wrong one.
///
/// THE POSTURE is gear-looks.json's (D54): <see cref="BuiltIn"/> is the shipped file as the build embedded it
/// (F0; LookConfigTests.MaterialPaletteDefaultsEqualTheFile); a missing or broken file is the built-in plus one
/// warning; wrong types throw from <see cref="Parse"/>; unknown keys, missing settings and broken rules are
/// one notice each. W2c tunes the values in the file alone against the captures;
/// MaterialPaletteTests holds the rules they must keep: materials read apart (T33), every albedo luma at most
/// 0.40 (the noon-ground band, section 3.4), and the metal value order.
/// </summary>
public sealed class MaterialPaletteConfig
{
    public const string FileName = "material-palette.json";

    /// <summary>Material word to swatch. <c>unknown</c> is the marked material (D21): a dull magenta no real
    /// material uses.</summary>
    public required IReadOnlyDictionary<string, MaterialSwatch> Materials { get; init; }
    /// <summary>A trim surface bakes its material at this fraction of its HSV value (D18): structural
    /// shading, the same at every tier and for every material, so it carries no fact.</summary>
    public required double TrimValue { get; init; }
    /// <summary>D19: the HSV value scale per visual slot, multiplied (never capped) into every swatch and
    /// substituted colour baked on that slot, so a material keeps its hue and its order in every band.</summary>
    public required IReadOnlyDictionary<string, double> ValueBands { get; init; }
    /// <summary>The fixed dark of an opening (a helm slit), "#RRGGBB".</summary>
    public required string Void { get; init; }
    public required FlairSwatches Flair { get; init; }
    /// <summary>The tabard colours, indexed by the world's emblem table entry mod the shape count (D60, D87).</summary>
    public required IReadOnlyList<string> Tabard { get; init; }
    /// <summary>An emblem bakes its tabard colour with the HSV value set to this (then muted, like every
    /// villager colour), so the emblem reads against its panel (D60).</summary>
    public required double EmblemValue { get; init; }

    /// <summary>
    /// Revision 4 (people spec 5.12.7; RF's fix 1, folded at SC-F1): the surface-family response rows, keyed by surface
    /// FAMILY (the words of SurfaceChart.SubClasses: metal, mail, leather, cloth, quilted, wool, fur, wood, horn, crystal,
    /// bare, skin), never by material. WHY BY FAMILY: the detail shader learns a vertex's family from CUSTOM3.g's four
    /// sub-class bits, the only per-vertex carrier with room (a per-material index would need five bits for seventeen
    /// materials), and the five shading classes merge exactly the surfaces this response separates (cloth, hide, wood and
    /// bone are all <c>matte</c>). PeopleShaders writes one row per sub-class index into a uniform array; a family with no
    /// row there draws the marked miss, never a borrowed response (the Visual suite holds the keys to SubClasses, because
    /// that list lives beside the channel writer, outside Core).
    /// </summary>
    public required IReadOnlyDictionary<string, PbrRow> Pbr { get; init; }

    /// <summary>
    /// Revision 4 (people spec 3.8.19.4, 3.7.4; RV4-R25): the IDENTITY colours of the detail library's fixed surface roles,
    /// <c>thread</c> (contrast stitching, the luma of cloth), <c>fur_dark</c> and <c>fur_light</c> (fur trims, feathers),
    /// each with its shading class. Kept OUTSIDE <see cref="Materials"/> on purpose: they are role colours, not materials an
    /// item is made of, so T33's read-apart rule (which every pair of materials must pass) does not apply to them, and no
    /// material lookup can ever land on one.
    /// </summary>
    public required IReadOnlyDictionary<string, MaterialSwatch> Fixed { get; init; }

    /// <summary>FW3b: how people's gear metal sees the sunlit ground below the horizon (<see cref="GroundReflectionRow"/>).</summary>
    public required GroundReflectionRow GroundReflection { get; init; }

    /// <summary>FW3b: the energy membrane rows by name (<see cref="MembraneRow"/>). <see cref="FilmRow"/> is the row a
    /// look's film surface draws; the others are reachable by name (PeopleShaders.Membrane) for a later user.</summary>
    public required IReadOnlyDictionary<string, MembraneRow> Membranes { get; init; }

    /// <summary>FW3b: the membrane row every look's film surface draws (a look has one film surface, the body mesher's
    /// flame-class parts, so one row; its colour is each part's own swatch).</summary>
    public const string FilmRow = "energy";

    /// <summary>FW3b: the closed set of the membrane's inner patterns, each a formula in PeopleShaders' membrane block:
    /// <c>none</c>; <c>cells</c>, a hexagonal lattice of thin bright lines (a woven energy field); <c>veins</c>, ribs
    /// along the chart's v with a fainter cross-rib every third cell (a wing's veins); FW4w's <c>filaments</c>, the
    /// owner's art's energy veins: wandering primary veins along the chart's v (root to tip), a finer slanted family of
    /// branches between them, and a scatter of bright motes, every line warped by a smooth wave so no two cells repeat.
    /// Its index is the shader's pattern code, so a new word is appended, never inserted.</summary>
    public static readonly IReadOnlyList<string> MembranePatterns = new[] { "none", "cells", "veins", "filaments" };

    // ---- F3: the colour model (PLAN row F3 as amended by PLAN_DELTA rev 3; PROPOSAL 3.4) ------------------------------
    //
    // WHY ROLES. Until F3 a worn or held item had ONE material, painted on every surface it owned (D18: "no role adds a
    // second hue to an item"), with trimValue 0.78 the only value step. The owner's samurai case study showed what that
    // costs: a real suit is a value plan of seven or more roles - near-black base cloth, the plate, a second plate, dark
    // lacing, contrasting fittings, trim, ties - and its colourless and red versions have the same value structure with hue
    // laid on top by role (review3 reference value_hue_maps.png). So a look is now authored as roles: each role takes a
    // source (the item's material, a fitting metal, a role swatch) with a finish and, optionally, a ramp, through a
    // COLOURWAY with inheritance; an item that names only a material gets the derived colourway; and the content's material
    // CATEGORIES bind to roles through data (PLAN_DELTA section 3), so the JSON decides the look and no item id ever does.
    // Everything below is data from this file; the code is the rules that read it (VAS 7: quality is tuned in the system).

    /// <summary>F3: the surface words a part or a detail module writes (<c>body</c>, <c>trim</c>, <c>grip</c>, ...), each to
    /// the colour role it bakes from or the fixed identity colour it draws, and whether the grade's glint band may run
    /// over it. <see cref="GearGrammar.SurfaceRoles"/> is this table's words (the vocabulary moved to data).</summary>
    public required IReadOnlyDictionary<string, SurfaceRoleRow> SurfaceRoles { get; init; }

    /// <summary>F3: <see cref="SurfaceRoles"/>' words in FILE order (index 0 is the default role a held part falls to).</summary>
    public required IReadOnlyList<string> SurfaceRoleWords { get; init; }

    /// <summary>F3: the colour roles (the stack's <c>colourRoles</c> plus the item roles), each with its lint class.</summary>
    public required IReadOnlyDictionary<string, ColourRoleRow> Roles { get; init; }

    /// <summary>F3: role swatches that are not materials an item is made of (the near-black base cloth, the dark lacing
    /// leather): outside <see cref="Materials"/>, so T33's read-apart rule, which binds materials, does not bind them.</summary>
    public required IReadOnlyDictionary<string, MaterialSwatch> Swatches { get; init; }

    /// <summary>F3: the least value step (CIELAB L*/100) an outward ply takes over a ply of the same finish beneath it
    /// (PROPOSAL 3.2 step 4); the stack's <c>plyStep</c> parameter is a ratio of it.</summary>
    public required double PlyStep { get; init; }

    /// <summary>F3: the fitting metals a derived colourway may contrast with, in preference order.</summary>
    public required IReadOnlyList<string> FittingMetals { get; init; }

    /// <summary>F3: the NAMED finish rows (polished, brushed, lacquer, oxidized, blued, gilded, blackened); the class rows
    /// and the mail family row stay in gear-details.json (<see cref="FinishRow.ForNamed"/> reads both).</summary>
    public required IReadOnlyDictionary<string, NamedFinishRow> Finishes { get; init; }

    /// <summary>F3: the hue-rotating value ramps, stops in ascending L*.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<RampStop>> Ramps { get; init; }

    /// <summary>F3: the colourways by id; <see cref="DerivedColourway"/> is what an item that names only a material gets.</summary>
    public required IReadOnlyDictionary<string, ColourwayRow> Colourways { get; init; }

    /// <summary>F3 (PLAN_DELTA section 3): the content's material categories to colour roles, in file order.</summary>
    public required IReadOnlyList<CategoryRoleRow> CategoryRoles { get; init; }

    /// <summary>F3: the colour lints' thresholds (PROPOSAL 3.4 items 6 and 9), fixed before anything was measured.</summary>
    public required ColourLintRow Lints { get; init; }

    /// <summary>The colourway an item that names only a material gets.</summary>
    public const string DerivedColourway = "derived";

    /// <summary>A colourway source naming the item's own material.</summary>
    public const string MaterialToken = "$material";

    /// <summary>A colourway source naming the derived contrasting fitting metal (<see cref="FittingFor"/>).</summary>
    public const string FittingToken = "$fitting";

    /// <summary>The colour role classes the lints read: <c>field</c> the main surfaces, <c>ground</c> what shows beneath,
    /// <c>line</c> cords, trims, ties and straps, <c>accent</c> fittings, set stones and figures (area at most 5%).</summary>
    public static readonly string[] ColourClasses = ["field", "ground", "line", "accent"];

    /// <summary>Unknown keys, missing settings and broken rules, one line each, in file order. Empty for the
    /// shipped file.</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();

    // ---- F3: resolving the colour model -------------------------------------------------------------

    // Resolved colourways by (id, material). A cache of a pure function of this config (private, so the config diff never
    // walks it): every caller of one material reads the same instance, and building one is a few dozen colour conversions.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Id, string Material), Colourway> _colourways = new();

    /// <summary>
    /// F3: the contrasting fitting metal of a derived colourway for <paramref name="material"/> (PROPOSAL 3.4 item 3: "the
    /// fittings a contrasting metal"): the first of <see cref="FittingMetals"/> that is not the material itself and is of
    /// the other WARMTH (by the albedo's CIELAB hue: warm inside the lints' warm band with some chroma), else the first that
    /// is not the material. A RULE over the palette, not a table per metal, so a new metal row gets fittings with no edit
    /// here: steel and iron take bronze, bronze and copper take steel. Null only when the list names nothing usable.
    /// </summary>
    public string? FittingFor(string material)
    {
        bool? WarmOf(string m)
            => Materials.TryGetValue(m, out var sw) ? ColourLints.IsWarm(LookColor.FromHex(sw.Hex).ToLch(), Lints) : null;
        var own = WarmOf(material);
        var usable = FittingMetals.Where(m => m != material && Materials.ContainsKey(m)).ToList();
        return usable.FirstOrDefault(m => own is null || WarmOf(m) != own) ?? usable.FirstOrDefault();
    }

    /// <summary>
    /// F3: the colourway <paramref name="id"/> resolved for an item of <paramref name="material"/> (PROPOSAL 3.4 item 3):
    /// every role of the colourway and of the ones it inherits (the child's row wins, role by role), each to its albedo,
    /// shading class, physical reflectance (a metal's f0), finish id and ramp. In order, per role: the source (the item's
    /// material, the fitting metal, a role swatch, or another role's resolved colour); the value factor (a number, or
    /// trimValue); the ply steps (each <see cref="PlyStep"/> darker in L*, PROPOSAL 3.2 step 4); then the ramp, which keeps
    /// that lightness and takes the ramp's chroma and hue there. The finish is the row's, else the referenced role's (for a
    /// role source), else the source's own class word (a metal's <c>metal</c>, leather's <c>vinyl</c>). A role under a coat
    /// (a non-metal finish, or a ramp) reads by its albedo, and its metal's reflectance is kept as
    /// <see cref="RoleColour.UnderF0"/> for the edge wear. Never throws: a missing source is the marked <c>unknown</c>
    /// material with a notice on the result (D21), so a broken row shows, magenta, and says why.
    /// </summary>
    public Colourway ColourwayFor(string material, string id = DerivedColourway)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(id);
        return _colourways.GetOrAdd((id, material), k => Resolve(k.Id, k.Material));
    }

    private Colourway Resolve(string id, string material)
    {
        var notices = new List<string>();
        // The chain, root first, so a child's row is applied after (over) its parent's.
        var chain = new List<ColourwayRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var at = (string?)id; at is not null && seen.Add(at);)
        {
            if (!Colourways.TryGetValue(at, out var row))
            {
                notices.Add($"[colour] colourway '{at}' is not in {FileName}; its roles are not drawn (D21)");
                break;
            }
            chain.Insert(0, row);
            at = row.Inherits;
        }
        var sources = new Dictionary<string, ColourSource>(StringComparer.Ordinal);
        var order = new List<string>();
        IReadOnlyDictionary<string, double> areas = new Dictionary<string, double>(StringComparer.Ordinal);
        IReadOnlyList<RolePair> neighbours = Array.Empty<RolePair>();
        foreach (var row in chain)
        {
            foreach (var (role, src) in row.Roles)
            {
                if (!sources.ContainsKey(role)) order.Add(role);
                sources[role] = src;
            }
            if (row.Areas is not null) areas = row.Areas;
            if (row.Neighbours is not null) neighbours = row.Neighbours;
        }
        var fitting = FittingFor(material);
        var resolved = new Dictionary<string, RoleColour>(StringComparer.Ordinal);
        RoleColour? Of(string role, int depth)
        {
            if (resolved.TryGetValue(role, out var done)) return done;
            if (!sources.TryGetValue(role, out var src)) return null;
            if (depth > 8)
            {
                notices.Add($"[colour] colourway '{id}' role '{role}': its role references loop");
                return null;
            }
            string albedo, mat;
            string? f0;
            string from;
            // The finish a role takes when its row names none: a material's own shading class word, or, for a role that
            // copies another role, THAT role's finish (a spike that is "the fittings" is the fittings' polished metal, and a
            // role that copies a lacquered field is lacquered too), so the coat state below travels with the reference.
            string? inheritedFinish = null;
            string? under = null;
            if (src.Role is { } other)
            {
                var o = Of(other, depth + 1);
                if (o is null)
                {
                    notices.Add($"[colour] colourway '{id}' role '{role}': role '{other}' has no colour here; drawn as 'unknown' (D21)");
                    (albedo, mat, f0, from) = Unknown();
                }
                else
                {
                    (albedo, mat, f0, from) = (o.Albedo, o.Mat, o.F0, "role:" + other);
                    (inheritedFinish, under) = (o.Finish, o.UnderF0);
                }
            }
            else if (src.Swatch is { } sw)
            {
                if (Swatches.TryGetValue(sw, out var s)) (albedo, mat, f0, from) = (s.Hex, s.Mat, null, "swatch:" + sw);
                else
                {
                    notices.Add($"[colour] colourway '{id}' role '{role}': swatch '{sw}' is not in {FileName}; drawn as 'unknown' (D21)");
                    (albedo, mat, f0, from) = Unknown();
                }
            }
            else
            {
                var m = src.Material switch { MaterialToken => material, FittingToken => fitting, var x => x };
                if (m is not null && Materials.TryGetValue(m, out var sw2)) (albedo, mat, f0, from) = (sw2.Hex, sw2.Mat, sw2.F0, "material:" + m);
                else
                {
                    notices.Add($"[colour] colourway '{id}' role '{role}': material '{m ?? src.Material}' is not in {FileName}; drawn as 'unknown' (D21)");
                    (albedo, mat, f0, from) = Unknown();
                }
            }
            var k = src.TrimValue ? TrimValue : src.Value;
            var a = LookColor.FromHex(albedo);
            var finish = src.Finish ?? inheritedFinish ?? mat;
            // A metal under a COAT (review rv-S2.F3, finding 1). A role whose finish is a non-metal coat (a named finish row
            // whose metal is 0 at both ends of the tier law, lacquer; or a shading class word no metal row has, vinyl, matte,
            // gloss, crystal), or that a ramp recolours, is no longer seen as bare metal: what the eye reads is the coat's
            // diffuse colour, the albedo (and the ramp's hue on it). So its reflectance moves out of F0 (which Read, the
            // lints, the ply step and assembly's LookFinish take as "this surface IS this metal") into UnderF0, the metal
            // beneath the coat, which only the edge-wear term may show (PROPOSAL 3.4 item 8: "the metal still reads at worn
            // edges, rims and fittings"). Before this, steel's lacquer.red field read as steel's #C4C7CA and the saturation
            // lints never saw the red. A role that names a metal finish over a coated role it copies (a worn rim of the
            // lacquered plate) takes the metal beneath back as its own reflectance.
            var coated = src.Ramp is not null || IsCoatFinish(finish);
            if (coated && f0 is not null) (under, f0) = (f0, null);
            else if (!coated && f0 is null && under is not null && src.Finish is not null) (f0, under) = (under, null);
            var r0 = f0 is null ? (LookColor?)null : LookColor.FromHex(f0);
            var u0 = under is null ? (LookColor?)null : LookColor.FromHex(under);
            if (k != 1.0)
            {
                a = a.ScaleValue(k);
                r0 = r0?.ScaleValue(k);
                u0 = u0?.ScaleValue(k);
            }
            for (var i = 0; i < src.Ply; i++)
            {
                // One ply step: the READ colour (a metal's reflectance, else its albedo) darkened by PlyStep in L*, and the
                // same value factor applied to the other colour, so a stepped metal is the same metal a step darker.
                var read = r0 ?? a;
                // A quarter of an L* unit over the step, so the step survives the 8-bit hex the colour is printed and baked as.
                var factor = ColourLints.FactorForL(read, read.Lab().L - 100 * PlyStep - 0.25);
                a = a.ScaleValue(factor);
                r0 = r0?.ScaleValue(factor);
                u0 = u0?.ScaleValue(factor);
            }
            if (src.Ramp is { } ramp)
            {
                if (Ramps.TryGetValue(ramp, out var stops)) a = RampAt(stops, a.Lab().L);
                else notices.Add($"[colour] colourway '{id}' role '{role}': ramp '{ramp}' is not in {FileName}; the value bake is kept");
            }
            var cls = Roles.TryGetValue(role, out var rr) ? rr.Class : "field";
            var rc = new RoleColour(role, cls, a.ToHex(), mat, r0?.ToHex(), finish, src.Ramp, from) { UnderF0 = u0?.ToHex() };
            resolved[role] = rc;
            return rc;
        }
        foreach (var role in order) Of(role, 0);
        return new Colourway(id, material, order.Where(resolved.ContainsKey).Select(x => resolved[x]).ToList(), areas, neighbours, notices);

        // A coat by the data alone: a named finish row with no metal at T1 or T4, or a shading class word that some non-metal
        // palette row has and no metal row has. "mail" (a family row, no material's class) and "metal" keep the metal.
        bool IsCoatFinish(string f)
            => Finishes.TryGetValue(f, out var nf) ? nf.Raw.Metal <= 0f && nf.Polished.Metal <= 0f
             : Materials.Values.Any(m => m.Mat == f) && Materials.Values.All(m => m.Mat != f || m.F0 is null);

        (string, string, string?, string) Unknown()
            => Materials.TryGetValue("unknown", out var u) ? (u.Hex, u.Mat, null, "unknown") : (Flair.Miss, "matte", null, "miss");
    }

    /// <summary>
    /// F3 (PROPOSAL 3.4 item 5, "ramps rotate hue"): the colour of a ramp at lightness <paramref name="l"/> (CIELAB L*):
    /// chroma and hue interpolated between the two stops around it (hue the short way round), held flat past either end,
    /// converted back to sRGB and clipped into gamut. The lightness is the caller's, so a ramp changes only hue and chroma:
    /// the value structure of the look (the owner's "value plan first") is the bake's, and the ramp lays the hue on it.
    /// </summary>
    public static LookColor RampAt(IReadOnlyList<RampStop> stops, double l)
    {
        ArgumentNullException.ThrowIfNull(stops);
        if (stops.Count == 0) throw new ArgumentException("a ramp has no stops", nameof(stops));
        RampStop lo = stops[0], hi = stops[^1];
        double c, h;
        if (l <= lo.L) (c, h) = (lo.C, lo.H);
        else if (l >= hi.L) (c, h) = (hi.C, hi.H);
        else
        {
            var i = 1;
            while (stops[i].L < l) i++;
            var (s0, s1) = (stops[i - 1], stops[i]);
            var t = (l - s0.L) / (s1.L - s0.L);
            c = s0.C + (s1.C - s0.C) * t;
            var dh = ((s1.H - s0.H) % 360 + 540) % 360 - 180;
            h = ((s0.H + dh * t) % 360 + 360) % 360;
        }
        return LookColor.FromLch(l, c, h);
    }

    /// <summary>
    /// F3 (PLAN_DELTA section 3): the colour role a recipe input of <paramref name="category"/> with metadata
    /// <paramref name="tags"/> takes: the category row's first byTag entry whose tag the material carries (row order), else
    /// the row's default role, else null (a loud miss for the caller: F7's recipe reader says it once). Never reads an id.
    /// </summary>
    public string? RoleOfMaterial(string category, IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(category);
        ArgumentNullException.ThrowIfNull(tags);
        var row = CategoryRoles.FirstOrDefault(x => x.Category == category);
        if (row is null) return null;
        var set = tags.ToHashSet(StringComparer.Ordinal);
        return row.ByTag.FirstOrDefault(t => set.Contains(t.Tag))?.Role ?? row.Role;
    }

    /// <summary>
    /// F3 (PLAN_DELTA F3's done-when: "a mutated category name is a load error"): binds <see cref="CategoryRoles"/> to the
    /// content's materials (MaterialDatabase, which is read only). Every row's category must be a category some shipped
    /// material has, and every byTag word a tag some shipped material OF THAT CATEGORY carries; otherwise the row routes
    /// nothing, silently, for ever, which is the plausible-default bug the build refuses (D21). So each such row is an
    /// error, and any error throws InvalidDataException naming every one: whoever loads the material chain (F7's recipe
    /// reader, the lints) calls this first. Returns the shipped categories no row routes (the stations, devices and
    /// consumables, which are no gear input), for the caller to print.
    /// </summary>
    public IReadOnlyList<string> BindCategories(IEnumerable<Game1.Core.Data.MaterialDefinition> materials)
    {
        ArgumentNullException.ThrowIfNull(materials);
        var tagsByCategory = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var m in materials)
        {
            if (!tagsByCategory.TryGetValue(m.Category, out var set)) tagsByCategory[m.Category] = set = new HashSet<string>(StringComparer.Ordinal);
            if (m.Tags is JsonArray a)
                foreach (var t in a)
                    if (t is JsonValue v && v.TryGetValue<string>(out var s)) set.Add(s);
        }
        var errors = new List<string>();
        foreach (var row in CategoryRoles)
        {
            if (!tagsByCategory.TryGetValue(row.Category, out var tags))
            {
                errors.Add($"categoryRoles.{row.Category}: no shipped material has the category '{row.Category}' " +
                           $"(the shipped categories are {string.Join(", ", tagsByCategory.Keys.OrderBy(x => x, StringComparer.Ordinal))})");
                continue;
            }
            foreach (var t in row.ByTag.Where(t => !tags.Contains(t.Tag)))
                errors.Add($"categoryRoles.{row.Category}.byTag.{t.Tag}: no shipped {row.Category} material carries the tag '{t.Tag}'");
        }
        if (errors.Count > 0)
            throw new InvalidDataException($"{FileName} categoryRoles does not bind to the content's materials: " + string.Join("; ", errors));
        return tagsByCategory.Keys.Where(c => CategoryRoles.All(r => r.Category != c)).OrderBy(c => c, StringComparer.Ordinal).ToList();
    }

    // ---- the built-in copy --------------------------------------------------------------------------

    /// <summary>The shipped material-palette.json AS THE BUILD EMBEDDED IT (F0, C3), parsed by <see
    /// cref="Parse(string)"/>'s own code on first use: there is no hand-typed twin, so a new row in the file is the
    /// built-in's row too after the next build, with no C# edit. LookConfigTests holds "the embedded copy equals the
    /// file". W2c tunes the values in the file alone. Two WHYs the old table carried and the file keeps as rules: every
    /// albedo luma sits at most 0.392, below the ~0.40 edge band the creature calibration found against the noon ground
    /// (section 3.4; MaterialPaletteTests), and metal, mail, wood, horn, crystal and bare carry no sheen, coat or grain
    /// - their read is the finish row, the atlas tail and ink.edge (B2, B6).</summary>
    public static MaterialPaletteConfig BuiltIn => EmbeddedCopy.Value;

    private static readonly Lazy<MaterialPaletteConfig> EmbeddedCopy =
        new(() => LookConfigFile.ParseEmbedded(FileName, json => Parse(json, null)));

    /// <summary>The fixed roles the detail library draws (spec 3.7.4's surface-role table): a palette without one of them
    /// leaves that role nothing to draw, so each missing word is a notice.</summary>
    public static readonly IReadOnlyList<string> FixedRoles = new[] { "thread", "fur_dark", "fur_light" };

    // ---- loading -----------------------------------------------------------------------------------

    /// <summary>Loads &lt;contentRoot&gt;/Definitions.JSON/material-palette.json. Never throws, never null: on
    /// any failure <see cref="BuiltIn"/> (the very instance) plus one warning.</summary>
    public static (MaterialPaletteConfig Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
        => LookConfigFile.Load(contentRoot, FileName, "material palette", () => BuiltIn, Parse, c => c.Notices);

    /// <summary>Strict on types (a malformed colour included): throws FormatException naming the key path.
    /// Everything else is a notice on the result.</summary>
    public static MaterialPaletteConfig Parse(string json) => Parse(json, () => BuiltIn);

    /// <summary>The one parser of the file and of its embedded copy. <paramref name="builtIn"/> is asked for only
    /// when a setting is missing; it is null while the embedded copy itself is parsed (<see cref="BuiltIn"/>), and
    /// the reader is then COMPLETE: a missing setting throws, because there is nothing beneath that copy to
    /// fall back to.</summary>
    private static MaterialPaletteConfig Parse(string json, Func<MaterialPaletteConfig>? builtIn)
    {
        var r = new LookConfigReader(FileName, complete: builtIn is null);
        var root = r.Root(json);
        MaterialPaletteConfig d() => builtIn!();
        r.OnlyKnown(root, "", "materials", "trimValue", "valueBands", "void", "flair", "tabard", "emblemValue", "pbr", "fixed",
                    "groundReflection", "membranes", "surfaceRoles", "roles", "swatches", "plyStep", "fittingMetals", "finishes",
                    "ramps", "colourways", "categoryRoles", "lints",
                    // F7: the recipeMaterials block (every content material's row) is read by RecipeMaterialsConfig, its
                    // one reader; this parser only knows its name, so the two can never read it differently.
                    RecipeMaterialsConfig.Block);

        var materials = r.Field(root, "materials", "", () => d().Materials, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "hex", "mat", "f0");
            // F3: f0 is optional (a metal without one reads by its albedo); a malformed one is a broken file, like the hex.
            return new MaterialSwatch(r.Hex(r.Required(o, "hex", ep), ep + ".hex"),
                                      r.Str(r.Required(o, "mat", ep), ep + ".mat"))
            {
                F0 = o["f0"] is { } f0 ? r.Hex(f0, ep + ".f0") : null,
            };
        }));
        var trim = r.Field(root, "trimValue", "", () => d().TrimValue, r.Num);
        var bands = r.Field(root, "valueBands", "", () => d().ValueBands, r.NumMap);
        var voidHex = r.Field(root, "void", "", () => d().Void, r.Hex);
        var flair = r.Field(root, "flair", "", () => d().Flair, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "glyph", "glyphEmit", "glint", "glintEmit", "humEmit", "miss");
            FlairSwatches f() => d().Flair;
            return new FlairSwatches(r.Field(o, "glyph", p, () => f().Glyph, r.Hex), r.Field(o, "glyphEmit", p, () => f().GlyphEmit, r.Num),
                                     r.Field(o, "glint", p, () => f().Glint, r.Hex), r.Field(o, "glintEmit", p, () => f().GlintEmit, r.Num),
                                     r.Field(o, "humEmit", p, () => f().HumEmit, r.Num), r.Field(o, "miss", p, () => f().Miss, r.Hex));
        });
        var tabard = r.Field(root, "tabard", "", () => d().Tabard, (n, p) => r.List(n, p, r.Hex));
        var emblemValue = r.Field(root, "emblemValue", "", () => d().EmblemValue, r.Num);
        var pbr = r.Field(root, "pbr", "", () => d().Pbr, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "sheen", "clearcoat", "anisotropy", "cavityLight", "tint", "cavity", "cavityMix", "grainPeriod", "grainContrast");
            return new PbrRow(r.Num(r.Required(o, "sheen", ep), ep + ".sheen"),
                              r.Num(r.Required(o, "clearcoat", ep), ep + ".clearcoat"),
                              r.Num(r.Required(o, "anisotropy", ep), ep + ".anisotropy"))
            {
                CavityLight = o["cavityLight"] is { } cl ? r.Num(cl, ep + ".cavityLight") : PbrRow.DefaultCavityLight,
                // FW3b: the family's look in colour and texture; every field optional, absent = FW1's family unchanged.
                Tint = o["tint"] is { } tn ? r.Hex(tn, ep + ".tint") : PbrRow.NoTint,
                Cavity = o["cavity"] is { } cv ? r.Hex(cv, ep + ".cavity") : null,
                CavityMix = o["cavityMix"] is { } cm ? r.Num(cm, ep + ".cavityMix") : 0.0,
                GrainPeriod = o["grainPeriod"] is { } gp ? r.Num(gp, ep + ".grainPeriod") : 0.0,
                GrainContrast = o["grainContrast"] is { } gc ? r.Num(gc, ep + ".grainContrast") : 0.0,
            };
        }));
        var ground = r.Field(root, "groundReflection", "", () => d().GroundReflection, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "strength", "horizonSoft", "roughWiden", "saturation", "edgeSheen", "edgeSheenPower", "edgeSheenFloor",
                        "clampSky", "clampCap", "clampNightFloor", "clampGround");
            GroundReflectionRow g() => d().GroundReflection;
            // FW4w: the edge sheen's three keys are optional; a block written before them has no sheen (FW3b's response),
            // not the built-in's, so an older palette draws exactly what it drew.
            return new GroundReflectionRow(r.Field(o, "strength", p, () => g().Strength, r.Num), r.Field(o, "horizonSoft", p, () => g().HorizonSoft, r.Num),
                                           r.Field(o, "roughWiden", p, () => g().RoughWiden, r.Num), r.Field(o, "saturation", p, () => g().Saturation, r.Num))
            {
                EdgeSheen = o["edgeSheen"] is { } es ? r.Num(es, p + ".edgeSheen") : 0.0,
                EdgeSheenPower = o["edgeSheenPower"] is { } ep ? r.Num(ep, p + ".edgeSheenPower") : 3.0,
                EdgeSheenFloor = o["edgeSheenFloor"] is { } ef ? r.Hex(ef, p + ".edgeSheenFloor") : "#000000",
                // FL: the reflection clamp's four keys, each optional; absent is the shader's identity (ClampSky's note).
                ClampSky = o["clampSky"] is { } cs ? r.Num(cs, p + ".clampSky") : 0.0,
                ClampCap = o["clampCap"] is { } cc ? r.Num(cc, p + ".clampCap") : 0.55,
                ClampNightFloor = o["clampNightFloor"] is { } cn ? r.Num(cn, p + ".clampNightFloor") : 0.0,
                ClampGround = o["clampGround"] is { } cg ? r.Num(cg, p + ".clampGround") : 1.0,
            };
        });
        var membranes = r.Field(root, "membranes", "", () => d().Membranes, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "tint", "alpha", "edgeAlpha", "edgePower", "emit", "edgeEmit", "pattern", "patternPeriod", "patternContrast",
                        "saturate", "veinEmit", "edgeWhite");
            return new MembraneRow(r.Hex(r.Required(o, "tint", ep), ep + ".tint"), r.Num(r.Required(o, "alpha", ep), ep + ".alpha"),
                                   r.Num(r.Required(o, "edgeAlpha", ep), ep + ".edgeAlpha"), r.Num(r.Required(o, "edgePower", ep), ep + ".edgePower"),
                                   r.Num(r.Required(o, "emit", ep), ep + ".emit"), r.Num(r.Required(o, "edgeEmit", ep), ep + ".edgeEmit"),
                                   r.Str(r.Required(o, "pattern", ep), ep + ".pattern"), r.Num(r.Required(o, "patternPeriod", ep), ep + ".patternPeriod"),
                                   r.Num(r.Required(o, "patternContrast", ep), ep + ".patternContrast"))
            {
                // FW4w: the three style levers, each optional and neutral when absent (FW3b's film exactly).
                Saturate = o["saturate"] is { } sa ? r.Num(sa, ep + ".saturate") : 1.0,
                VeinEmit = o["veinEmit"] is { } ve ? r.Num(ve, ep + ".veinEmit") : 0.0,
                EdgeWhite = o["edgeWhite"] is { } ew ? r.Num(ew, ep + ".edgeWhite") : 0.0,
            };
        }));
        var fixedRoles = r.Field(root, "fixed", "", () => d().Fixed, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            // F9: "family" is optional (a fixed row written before it keeps no family, so FamilyOfKey's fallback stays
            // "" exactly as the hand list it replaced did for an unlisted fixed word).
            r.OnlyKnown(o, ep, "hex", "mat", "family");
            return new MaterialSwatch(r.Hex(r.Required(o, "hex", ep), ep + ".hex"),
                                      r.Str(r.Required(o, "mat", ep), ep + ".mat"))
            {
                Family = o["family"] is { } fam ? r.Str(fam, ep + ".family") : null,
            };
        }));

        // ---- F3: the colour model (PLAN row F3 as amended by PLAN_DELTA rev 3; PROPOSAL 3.4) ----
        // Read with the same posture as every block above: wrong types throw (naming the key), a missing block takes the
        // built-in with one notice, and every rule a value of the right type can still break is one notice below.
        var surfaceWords = new List<string>();
        var surfaceRoles = r.Field(root, "surfaceRoles", "", () => d().SurfaceRoles, (n, p) =>
        {
            surfaceWords.Clear();
            return r.Map(n, p, (e, ep) =>
            {
                var o = r.Obj(e, ep);
                r.OnlyKnown(o, ep, "colour", "fixed", "glint");
                surfaceWords.Add(ep[(p.Length + 1)..]);
                return new SurfaceRoleRow(o["colour"] is { } c ? r.Str(c, ep + ".colour") : null,
                                          o["fixed"] is { } f ? r.Str(f, ep + ".fixed") : null,
                                          o["glint"] is { } g && r.Bool(g, ep + ".glint"));
            });
        });
        // The words in FILE order (a dictionary's order is never trusted to reach a result, T62): GearGrammar.SurfaceRoles
        // reads this list, and index 0 is the default role a held part falls to. A missing block keeps the built-in's.
        IReadOnlyList<string> surfaceRoleWords = surfaceWords.Count == surfaceRoles.Count ? surfaceWords.ToArray() : d().SurfaceRoleWords;
        var roles = r.Field(root, "roles", "", () => d().Roles, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "class");
            return new ColourRoleRow(r.Str(r.Required(o, "class", ep), ep + ".class"));
        }));
        var swatches = r.Field(root, "swatches", "", () => d().Swatches, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "hex", "mat", "family");
            return new MaterialSwatch(r.Hex(r.Required(o, "hex", ep), ep + ".hex"), r.Str(r.Required(o, "mat", ep), ep + ".mat"))
            {
                // Request IT7-5 / IT8d-5 item 1: optional, read by the held bake's FamilyOfKey for a swatch-sourced
                // colour role that carries no material (cord, tie).
                Family = o["family"] is { } fam ? r.Str(fam, ep + ".family") : null,
            };
        }));
        var plyStep = r.Field(root, "plyStep", "", () => d().PlyStep, r.Num);
        var fittingMetals = r.Field(root, "fittingMetals", "", () => d().FittingMetals, r.StrList);
        var finishes = r.Field(root, "finishes", "", () => d().Finishes, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "raw", "polished", "clearcoat");
            FinishTriple Triple(string key)
            {
                var a = r.List(r.Required(o, key, ep), ep + "." + key, r.Num);
                if (a.Count != 3) throw r.Bad(ep + "." + key, "[roughness, specular, metal]", o[key]);
                return new FinishTriple((float)a[0], (float)a[1], (float)a[2]);
            }
            return new NamedFinishRow(ep[(p.Length + 1)..], Triple("raw"), Triple("polished"),
                                      o["clearcoat"] is { } cc ? r.Num(cc, ep + ".clearcoat") : 0.0);
        }));
        var ramps = r.Field(root, "ramps", "", () => d().Ramps, (n, p) => r.Map(n, p, (e, ep) =>
            (IReadOnlyList<RampStop>)r.List(e, ep, (s, sp) =>
            {
                var a = r.List(s, sp, r.Num);
                if (a.Count != 3) throw r.Bad(sp, "[L*, C*, h]", s);
                return new RampStop(a[0], a[1], a[2]);
            })));
        var colourways = r.Field(root, "colourways", "", () => d().Colourways, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "inherits", "roles", "areas", "neighbours");
            var rolesOf = o["roles"] is { } rn ? r.Map(rn, ep + ".roles", (se, sp) =>
            {
                var so = r.Obj(se, sp);
                r.OnlyKnown(so, sp, "material", "swatch", "role", "finish", "value", "ply", "ramp");
                // value is a number (an HSV value factor) or the word trimValue (the palette's own trim step, so the one
                // number keeps one home).
                var trimWord = so["value"] is JsonValue vv && vv.GetValueKind() == System.Text.Json.JsonValueKind.String;
                if (trimWord && r.Str(so["value"], sp + ".value") != "trimValue")
                    throw r.Bad(sp + ".value", "a number or \"trimValue\"", so["value"]);
                return new ColourSource(so["material"] is { } m ? r.Str(m, sp + ".material") : null,
                                        so["swatch"] is { } sw ? r.Str(sw, sp + ".swatch") : null,
                                        so["role"] is { } rr ? r.Str(rr, sp + ".role") : null,
                                        so["finish"] is { } fi ? r.Str(fi, sp + ".finish") : null,
                                        so["value"] is { } v && !trimWord ? r.Num(v, sp + ".value") : 1.0, trimWord,
                                        so["ply"] is { } pl ? r.Int(pl, sp + ".ply") : 0,
                                        so["ramp"] is { } ra ? r.Str(ra, sp + ".ramp") : null);
            }) : (IReadOnlyDictionary<string, ColourSource>)new Dictionary<string, ColourSource>(StringComparer.Ordinal);
            return new ColourwayRow(ep[(p.Length + 1)..], o["inherits"] is { } ih ? r.Str(ih, ep + ".inherits") : null, rolesOf,
                                    o["areas"] is { } ar ? r.NumMap(ar, ep + ".areas") : null,
                                    o["neighbours"] is { } nb ? r.List(nb, ep + ".neighbours", (pe, pp) =>
                                    {
                                        var pair = r.StrList(pe, pp);
                                        if (pair.Count != 2) throw r.Bad(pp, "[role, role]", pe);
                                        return new RolePair(pair[0], pair[1]);
                                    }) : null);
        }));
        var categoryRoles = r.Field(root, "categoryRoles", "", () => d().CategoryRoles, (n, p) =>
        {
            var list = new List<CategoryRoleRow>();
            foreach (var (cat, node) in r.Entries(r.Obj(n, p)))
            {
                var cp = LookConfigReader.Join(p, cat);
                var o = r.Obj(node, cp);
                r.OnlyKnown(o, cp, "role", "byTag");
                var byTag = new List<TagRole>();
                if (o["byTag"] is { } bt)
                    foreach (var (tag, tn) in r.Entries(r.Obj(bt, cp + ".byTag")))
                        byTag.Add(new TagRole(tag, r.Str(tn, cp + ".byTag." + tag)));
                list.Add(new CategoryRoleRow(cat, o["role"] is { } rl ? r.Str(rl, cp + ".role") : null, byTag));
            }
            return (IReadOnlyList<CategoryRoleRow>)list;
        });
        var lints = r.Field(root, "lints", "", () => d().Lints, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "valueSpread", "accentArea", "neutralChroma", "fieldChroma", "accentValueStep", "warmHue", "coolHue");
            (double, double) Pair(string key)
            {
                var a = r.List(r.Required(o, key, p), p + "." + key, r.Num);
                if (a.Count != 2) throw r.Bad(p + "." + key, "[from, to]", o[key]);
                return (a[0], a[1]);
            }
            var (fLo, fHi) = Pair("fieldChroma");
            var (wFrom, wTo) = Pair("warmHue");
            var (cFrom, cTo) = Pair("coolHue");
            return new ColourLintRow(r.Num(r.Required(o, "valueSpread", p), p + ".valueSpread"), r.Num(r.Required(o, "accentArea", p), p + ".accentArea"),
                                     r.Num(r.Required(o, "neutralChroma", p), p + ".neutralChroma"), fLo, fHi,
                                     r.Num(r.Required(o, "accentValueStep", p), p + ".accentValueStep"), wFrom, wTo, cFrom, cTo);
        });

        // ---- rules a value of the right type can still break (one notice each) ----

        // F3: the colour model's references. Each is a word another block must hold; a dangling one is a role, finish or
        // material nothing can draw, so it is said here, once, at load (D21: misses loud), never discovered as a magenta part.
        foreach (var (word, row) in surfaceRoles)
        {
            if ((row.Colour is null) == (row.Fixed is null))
                r.Notice($"surfaceRoles.{word}: names exactly one of colour or fixed (it names {(row.Colour is null ? "neither" : "both")})");
            else if (row.Colour is not null && !roles.ContainsKey(row.Colour))
                r.Notice($"surfaceRoles.{word}.colour: '{row.Colour}' is not a colour role of 'roles'");
            else if (row.Fixed is not null && row.Fixed != "void" && !fixedRoles.ContainsKey(row.Fixed))
                r.Notice($"surfaceRoles.{word}.fixed: '{row.Fixed}' is neither void nor a row of 'fixed'");
        }
        foreach (var (role, row) in roles.Where(x => Array.IndexOf(ColourClasses, x.Value.Class) < 0))
            r.Notice($"roles.{role}.class: '{row.Class}' is not one of {string.Join(", ", ColourClasses)}");
        if (!(plyStep > 0 && plyStep < 1))
            r.Notice($"plyStep: {LookConfigReader.F(plyStep)} is outside (0, 1), so an outward ply would take no step (or leave the value scale)");
        foreach (var m in fittingMetals.Where(m => !materials.TryGetValue(m, out var sw) || sw.Mat != "metal"))
            r.Notice($"fittingMetals: '{m}' is not a metal of 'materials'");
        foreach (var (name, sw) in materials.Where(x => x.Value.F0 is not null && x.Value.Mat != "metal"))
            r.Notice($"materials.{name}.f0: only a metal has a reflectance colour (its mat is '{sw.Mat}')");
        foreach (var (id, row) in finishes)
        {
            if (row.Clearcoat is < 0 or > 1 || double.IsNaN(row.Clearcoat))
                r.Notice($"finishes.{id}.clearcoat: {LookConfigReader.F(row.Clearcoat)} is outside [0, 1]");
            foreach (var (which, t) in new[] { ("raw", row.Raw), ("polished", row.Polished) })
                if (new[] { t.Rough, t.Spec, t.Metal }.Any(v => v is < 0 or > 1 || float.IsNaN(v)))
                    r.Notice($"finishes.{id}.{which}: a value is outside [0, 1]");
        }
        foreach (var (id, stops) in ramps)
        {
            if (stops.Count < 2)
                r.Notice($"ramps.{id}: a ramp needs at least two stops");
            for (var i = 1; i < stops.Count; i++)
                if (!(stops[i].L > stops[i - 1].L))
                    r.Notice($"ramps.{id}[{i}]: L* {LookConfigReader.F(stops[i].L)} does not rise over the stop before it");
        }
        foreach (var (id, cw) in colourways)
        {
            if (cw.Inherits is not null && !colourways.ContainsKey(cw.Inherits))
                r.Notice($"colourways.{id}.inherits: '{cw.Inherits}' is not a colourway");
            var seen = new HashSet<string>(StringComparer.Ordinal) { id };
            for (var at = cw.Inherits; at is not null && colourways.TryGetValue(at, out var up); at = up.Inherits)
                if (!seen.Add(at))
                {
                    r.Notice($"colourways.{id}.inherits: the chain loops through '{at}'");
                    break;
                }
            foreach (var (role, src) in cw.Roles)
            {
                var sp = $"colourways.{id}.roles.{role}";
                if (!roles.ContainsKey(role)) r.Notice($"{sp}: '{role}' is not a colour role of 'roles'");
                var sources = (src.Material is null ? 0 : 1) + (src.Swatch is null ? 0 : 1) + (src.Role is null ? 0 : 1);
                if (sources != 1) r.Notice($"{sp}: names exactly one of material, swatch or role (it names {sources})");
                if (src.Material is { } mm && mm is not (MaterialToken or FittingToken) && !materials.ContainsKey(mm))
                    r.Notice($"{sp}.material: '{mm}' is not a material of 'materials' (nor {MaterialToken} or {FittingToken})");
                if (src.Swatch is { } ss && !swatches.ContainsKey(ss)) r.Notice($"{sp}.swatch: '{ss}' is not a row of 'swatches'");
                if (src.Role is { } rr && !roles.ContainsKey(rr)) r.Notice($"{sp}.role: '{rr}' is not a colour role");
                if (src.Ramp is { } ra && !ramps.ContainsKey(ra)) r.Notice($"{sp}.ramp: '{ra}' is not a ramp");
                if (src.Ply < 0) r.Notice($"{sp}.ply: {src.Ply} is negative");
                if (!(src.Value > 0)) r.Notice($"{sp}.value: {LookConfigReader.F(src.Value)} is not > 0");
            }
            foreach (var (role, a) in cw.Areas ?? new Dictionary<string, double>())
                if (!roles.ContainsKey(role) || a is < 0 or > 1 || double.IsNaN(a))
                    r.Notice($"colourways.{id}.areas.{role}: needs a colour role and a share in [0, 1]");
            foreach (var pair in cw.Neighbours ?? Array.Empty<RolePair>())
                if (!roles.ContainsKey(pair.A) || !roles.ContainsKey(pair.B))
                    r.Notice($"colourways.{id}.neighbours: [{pair.A}, {pair.B}] names a word that is not a colour role");
        }
        if (!colourways.ContainsKey(DerivedColourway))
            r.Notice($"colourways.{DerivedColourway}: missing, so an item that names only a material has no colourway to derive");
        foreach (var row in categoryRoles)
        {
            if (row.Role is null && row.ByTag.Count == 0)
                r.Notice($"categoryRoles.{row.Category}: names neither a role nor a byTag table, so it routes nothing");
            foreach (var role in row.ByTag.Select(t => t.Role).Append(row.Role).OfType<string>().Where(x => !roles.ContainsKey(x)))
                r.Notice($"categoryRoles.{row.Category}: '{role}' is not a colour role of 'roles'");
        }
        if (lints.FieldChromaLo > lints.FieldChromaHi || lints.ValueSpread is <= 0 or > 1 || lints.AccentArea is <= 0 or > 1 || lints.NeutralChroma < 0)
            r.Notice("lints: a threshold is outside its range (valueSpread and accentArea in (0, 1], fieldChroma rising, neutralChroma >= 0)");

        // D21: a miss must draw the marked material; without the row a miss has nothing visible to fall to.
        if (!materials.ContainsKey("unknown"))
            r.Notice("materials.unknown: missing, so a material miss has no marked swatch to draw");
        // HSV value fractions: a trim step above 1 would make a band lighter than its shell, and an emblem
        // value outside [0, 1] is not a value at all.
        if (trim is <= 0 or > 1)
            r.Notice($"trimValue: {LookConfigReader.F(trim)} is outside (0, 1], so a trim would not read as a darker band");
        if (emblemValue is < 0 or > 1)
            r.Notice($"emblemValue: {LookConfigReader.F(emblemValue)} is outside [0, 1]");
        // D19 multiplies and never caps, so a band only has to be a positive scale.
        foreach (var (slot, k) in bands.Where(b => b.Value <= 0))
            r.Notice($"valueBands.{slot}: {LookConfigReader.F(k)} is not > 0, so that slot would bake black");
        // The pbr numbers are fractions the shader writes straight into RIM, CLEARCOAT and ANISOTROPY: outside [0, 1] a
        // sheen would out-shine its own albedo and an anisotropy would invert the grain, so each one is a notice.
        foreach (var (family, row) in pbr)
        {
            foreach (var (name, v) in new[] { ("sheen", row.Sheen), ("clearcoat", row.Clearcoat), ("anisotropy", row.Anisotropy), ("cavityLight", row.CavityLight),
                                              ("cavityMix", row.CavityMix), ("grainContrast", row.GrainContrast) })
                if (v is < 0 or > 1 || double.IsNaN(v))
                    r.Notice($"pbr.{family}.{name}: {LookConfigReader.F(v)} is outside [0, 1]");
            // FW3b: a cavity share with no cavity colour has nothing to mix in (and a colour with no share draws nothing):
            // either half alone is a row that says one thing and draws another.
            if ((row.Cavity is null) != (row.CavityMix == 0))
                r.Notice($"pbr.{family}: cavity and cavityMix must be set together (cavity {row.Cavity ?? "none"}, cavityMix {LookConfigReader.F(row.CavityMix)})");
            // The grain is a period in tiles: negative is no period at all, and a grain with a depth but no period (or a
            // period and no depth) draws nothing, so it says so.
            if (row.GrainPeriod < 0 || double.IsNaN(row.GrainPeriod))
                r.Notice($"pbr.{family}.grainPeriod: {LookConfigReader.F(row.GrainPeriod)} is not >= 0");
            else if ((row.GrainPeriod == 0) != (row.GrainContrast == 0))
                r.Notice($"pbr.{family}: grainPeriod and grainContrast must be set together (grainPeriod {LookConfigReader.F(row.GrainPeriod)}, grainContrast {LookConfigReader.F(row.GrainContrast)})");
        }
        // FW3b: the ground reflection's strength is a blend fraction and its widths are positive (a zero width would be a
        // hard horizon line in every polished plate, the aliasing the blend exists to avoid).
        if (ground.Strength is < 0 or > 1 || double.IsNaN(ground.Strength))
            r.Notice($"groundReflection.strength: {LookConfigReader.F(ground.Strength)} is outside [0, 1]");
        if (!(ground.HorizonSoft > 0))
            r.Notice($"groundReflection.horizonSoft: {LookConfigReader.F(ground.HorizonSoft)} is not > 0, so a mirror would show a hard horizon line");
        if (ground.RoughWiden < 0 || double.IsNaN(ground.RoughWiden))
            r.Notice($"groundReflection.roughWiden: {LookConfigReader.F(ground.RoughWiden)} is not >= 0");
        if (ground.Saturation is < 0 or > 1 || double.IsNaN(ground.Saturation))
            r.Notice($"groundReflection.saturation: {LookConfigReader.F(ground.Saturation)} is outside [0, 1]");
        // FW4w: the edge sheen is a blend fraction and a positive exponent (a 0 exponent would sheen the whole face, which is
        // a glow, not an edge).
        if (ground.EdgeSheen is < 0 or > 1 || double.IsNaN(ground.EdgeSheen))
            r.Notice($"groundReflection.edgeSheen: {LookConfigReader.F(ground.EdgeSheen)} is outside [0, 1]");
        if (!(ground.EdgeSheenPower >= 1))
            r.Notice($"groundReflection.edgeSheenPower: {LookConfigReader.F(ground.EdgeSheenPower)} is not >= 1, so the sheen would cover the face, not the edge");
        // FL: the clamp's ranges are the ones PeopleShaders.SetReflectionClamp refuses: the two blends are fractions, the cap
        // and the night floor are radiances (never negative). The shader holds a value to its range; the notice says it.
        if (ground.ClampSky is < 0 or > 1 || double.IsNaN(ground.ClampSky))
            r.Notice($"groundReflection.clampSky: {LookConfigReader.F(ground.ClampSky)} is outside [0, 1]");
        if (!(ground.ClampCap >= 0))
            r.Notice($"groundReflection.clampCap: {LookConfigReader.F(ground.ClampCap)} is not >= 0");
        if (!(ground.ClampNightFloor >= 0))
            r.Notice($"groundReflection.clampNightFloor: {LookConfigReader.F(ground.ClampNightFloor)} is not >= 0");
        if (ground.ClampGround is < 0 or > 1 || double.IsNaN(ground.ClampGround))
            r.Notice($"groundReflection.clampGround: {LookConfigReader.F(ground.ClampGround)} is outside [0, 1]");
        // FW3b: the film surface draws FilmRow, so a palette without it leaves every film unconfigured; each row's numbers
        // are the shader's fractions, its pattern a word of the closed set, its period positive.
        if (!membranes.ContainsKey(FilmRow))
            r.Notice($"membranes.{FilmRow}: missing, so a look's film surface (its flame-class parts) has no membrane row to draw");
        foreach (var (name, m) in membranes)
        {
            foreach (var (key, v) in new[] { ("alpha", m.Alpha), ("edgeAlpha", m.EdgeAlpha), ("patternContrast", m.PatternContrast), ("edgeWhite", m.EdgeWhite) })
                if (v is < 0 or > 1 || double.IsNaN(v))
                    r.Notice($"membranes.{name}.{key}: {LookConfigReader.F(v)} is outside [0, 1]");
            foreach (var (key, v) in new[] { ("emit", m.Emit), ("edgeEmit", m.EdgeEmit), ("saturate", m.Saturate), ("veinEmit", m.VeinEmit) })
                if (v < 0 || double.IsNaN(v))
                    r.Notice($"membranes.{name}.{key}: {LookConfigReader.F(v)} is not >= 0");
            if (!(m.EdgePower > 0))
                r.Notice($"membranes.{name}.edgePower: {LookConfigReader.F(m.EdgePower)} is not > 0");
            if (!(m.PatternPeriod > 0))
                r.Notice($"membranes.{name}.patternPeriod: {LookConfigReader.F(m.PatternPeriod)} is not > 0");
            if (!MembranePatterns.Contains(m.Pattern))
                r.Notice($"membranes.{name}.pattern: '{m.Pattern}' is not one of {string.Join(", ", MembranePatterns)}, so the film would draw no pattern (D21)");
        }
        // Spec 3.7.4: the detail library draws these three roles from this block; a missing one has nothing to draw.
        foreach (var role in FixedRoles.Where(x => !fixedRoles.ContainsKey(x)))
            r.Notice($"fixed.{role}: missing, so the detail library's '{role}' role has no colour to draw");

        return new MaterialPaletteConfig
        {
            Materials = materials, TrimValue = trim, ValueBands = bands, Void = voidHex, Flair = flair,
            Tabard = tabard, EmblemValue = emblemValue, Pbr = pbr, Fixed = fixedRoles, GroundReflection = ground, Membranes = membranes,
            SurfaceRoles = surfaceRoles, SurfaceRoleWords = surfaceRoleWords, Roles = roles, Swatches = swatches, PlyStep = plyStep,
            FittingMetals = fittingMetals, Finishes = finishes, Ramps = ramps, Colourways = colourways, CategoryRoles = categoryRoles,
            Lints = lints,
            Notices = r.Notices.ToArray(),
        };
    }
}

/// <summary>
/// An sRGB colour in [0, 1] per channel, and the HSV arithmetic the people looks use on it: the value band
/// (D19, a pure multiply of HSV value), the trim step (D18), the tint and emblem values (sections 3.4, 3.5)
/// and the muted transform (D20, saturation). Pure and engine-free; HSV is the textbook hexcone model on the
/// sRGB values (no linearisation), which is what "HSV value" means everywhere in the spec.
/// </summary>
public readonly record struct LookColor(double R, double G, double B)
{
    /// <summary>Parses "#RRGGBB" (exactly; the loaders have already refused anything else).</summary>
    public static LookColor FromHex(string hex)
    {
        if (hex is null || hex.Length != 7 || hex[0] != '#')
            throw new FormatException($"\"{hex}\" is not a \"#RRGGBB\" colour");
        static double C(string s, int i) => int.Parse(s.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        return new LookColor(C(hex, 1), C(hex, 3), C(hex, 5));
    }

    /// <summary>"#RRGGBB", each channel rounded half away from zero and clamped to [0, 255], so the same colour
    /// always prints the same text (it goes into look keys).</summary>
    public string ToHex()
    {
        static int B8(double c) => (int)Math.Clamp(Math.Round(c * 255.0, MidpointRounding.AwayFromZero), 0, 255);
        return string.Create(CultureInfo.InvariantCulture, $"#{B8(R):X2}{B8(G):X2}{B8(B):X2}");
    }

    /// <summary>Rec. 709 luma on the sRGB values, as section 3.4 measures albedo luma.</summary>
    public double Luma => 0.2126 * R + 0.7152 * G + 0.0722 * B;

    /// <summary>Hue in degrees [0, 360), saturation and value in [0, 1]. A grey has hue 0 and saturation 0.</summary>
    public (double H, double S, double V) ToHsv()
    {
        var max = Math.Max(R, Math.Max(G, B));
        var min = Math.Min(R, Math.Min(G, B));
        var delta = max - min;
        var s = max <= 0 ? 0 : delta / max;
        double h = 0;
        if (delta > 0)
        {
            if (max == R) h = 60 * (((G - B) / delta) % 6);
            else if (max == G) h = 60 * ((B - R) / delta + 2);
            else h = 60 * ((R - G) / delta + 4);
            if (h < 0) h += 360;
        }
        return (h, s, max);
    }

    public static LookColor FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return new LookColor(r + m, g + m, b + m);
    }

    /// <summary>D19 and D18: HSV value multiplied by <paramref name="k"/>, hue and saturation kept, never capped:
    /// a cap would tie two materials that a multiply keeps in order. (A value pushed past 1 clips per channel when
    /// printed; no shipped band is above 1.)</summary>
    public LookColor ScaleValue(double k)
    {
        var (h, s, v) = ToHsv();
        return FromHsv(h, s, v * k);
    }

    /// <summary>Sections 3.4 and 3.5: the same hue and saturation at HSV value <paramref name="v"/>.</summary>
    public LookColor WithValue(double v)
    {
        var (h, s, _) = ToHsv();
        return FromHsv(h, s, v);
    }

    // ---- F3: CIELAB (D65, the sRGB matrix), the colour model's perceptual scale ------------------------------------------
    //
    // WHY LAB HERE. The colour model's numbers are the reference's (review3 reference: the 5-step neutral ladder L* 6 / 19 /
    // 35 / 55 / 90, the red lacquer ramp's h and C* per L* bin, the saturation hierarchy's C* 45-55): HSV value is not
    // perceptual, and a ply step or a value spread measured in it would read differently on a blue steel and a red lacquer.
    // The same conversion MaterialPaletteTests already measures T33's dE76 with, now in Core so the model and its lints
    // share one formula with the tests.

    private const double LabD = 6.0 / 29.0;

    private static double Lin(double u) => u <= 0.04045 ? u / 12.92 : Math.Pow((u + 0.055) / 1.055, 2.4);

    private static double Gamma(double u) => u <= 0.0031308 ? 12.92 * u : 1.055 * Math.Pow(u, 1 / 2.4) - 0.055;

    /// <summary>CIELAB (L* 0-100) of this sRGB colour, D65 white.</summary>
    public (double L, double A, double B) Lab()
    {
        double r = Lin(R), g = Lin(G), b = Lin(B);
        var x = 0.4124 * r + 0.3576 * g + 0.1805 * b;
        var y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        var z = 0.0193 * r + 0.1192 * g + 0.9505 * b;
        static double F(double t) => t > LabD * LabD * LabD ? Math.Cbrt(t) : t / (3 * LabD * LabD) + 4.0 / 29.0;
        double fx = F(x / 0.95047), fy = F(y), fz = F(z / 1.08883);
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    /// <summary>CIE LCh: lightness, chroma C* and hue h in degrees [0, 360) (a grey has h 0).</summary>
    public (double L, double C, double H) ToLch()
    {
        var (l, a, b) = Lab();
        var c = Math.Sqrt(a * a + b * b);
        var h = c < 1e-9 ? 0 : (Math.Atan2(b, a) * 180 / Math.PI + 360) % 360;
        return (l, c, h);
    }

    /// <summary>The sRGB colour of a CIELAB triple, each channel clipped into [0, 1] (the ramps stay inside the sRGB gamut
    /// by construction; the clip is the guard for a hand-written stop outside it).</summary>
    public static LookColor FromLab(double l, double a, double b)
    {
        var fy = (l + 16) / 116;
        var fx = fy + a / 500;
        var fz = fy - b / 200;
        static double Inv(double t) => t > LabD ? t * t * t : 3 * LabD * LabD * (t - 4.0 / 29.0);
        double x = 0.95047 * Inv(fx), y = Inv(fy), z = 1.08883 * Inv(fz);
        var r = 3.2406 * x - 1.5372 * y - 0.4986 * z;
        var g = -0.9689 * x + 1.8758 * y + 0.0415 * z;
        var bb = 0.0557 * x - 0.2040 * y + 1.0570 * z;
        static double C(double v) => Math.Clamp(Gamma(Math.Clamp(v, 0, 1)), 0, 1);
        return new LookColor(C(r), C(g), C(bb));
    }

    /// <summary>The sRGB colour of an LCh triple (hue in degrees).</summary>
    public static LookColor FromLch(double l, double c, double h)
        => FromLab(l, c * Math.Cos(h * Math.PI / 180), c * Math.Sin(h * Math.PI / 180));

    /// <summary>The linear-light luminance Y (0-1) of this sRGB colour: a metal reflectance's physical size.</summary>
    public double LinearLuminance => 0.2126 * Lin(R) + 0.7152 * Lin(G) + 0.0722 * Lin(B);
}

// =====================================================================================================================
// F3: the colour model's rows and results (PLAN row F3 as amended by PLAN_DELTA rev 3; PROPOSAL 3.4)
// =====================================================================================================================

/// <summary>F3: one surface word (<c>material-palette.json surfaceRoles</c>): the colour role it bakes from
/// (<see cref="Colour"/>) or the fixed identity colour it draws (<see cref="Fixed"/>: <c>void</c> or a row of
/// <c>fixed</c>), and whether the grade's glint band may run over it.</summary>
public sealed record SurfaceRoleRow(string? Colour, string? Fixed, bool Glint);

/// <summary>F3: one colour role and its lint class (<see cref="MaterialPaletteConfig.ColourClasses"/>).</summary>
public sealed record ColourRoleRow(string Class);

/// <summary>F3: a NAMED finish row: [roughness, specular, metal] at T1 (<see cref="Raw"/>) and T4
/// (<see cref="Polished"/>), lerped by the tier law as the class rows are, and a clearcoat held at every tier.</summary>
public sealed record NamedFinishRow(string Id, FinishTriple Raw, FinishTriple Polished, double Clearcoat);

/// <summary>F3: one stop of a hue-rotating ramp: CIELAB lightness, chroma and hue (degrees).</summary>
public sealed record RampStop(double L, double C, double H);

/// <summary>F3: where one role of a colourway takes its colour: exactly one of a material (or <c>$material</c>,
/// <c>$fitting</c>), a swatch or another role; then a value factor (or the palette's trim step), ply steps, a finish id
/// and a ramp.</summary>
public sealed record ColourSource(string? Material, string? Swatch, string? Role, string? Finish, double Value, bool TrimValue, int Ply, string? Ramp);

/// <summary>F3: two roles that touch, which the neighbouring-roles lint holds apart.</summary>
public sealed record RolePair(string A, string B);

/// <summary>F3: a colourway row as written (its roles, its parent, and its value plan's areas and neighbours, null where
/// it inherits them).</summary>
public sealed record ColourwayRow(string Id, string? Inherits, IReadOnlyDictionary<string, ColourSource> Roles,
                                  IReadOnlyDictionary<string, double>? Areas, IReadOnlyList<RolePair>? Neighbours);

/// <summary>F3: one byTag entry of a category row.</summary>
public sealed record TagRole(string Tag, string Role);

/// <summary>F3: a material category (of the content files) to its colour role: byTag in row order, else the default.</summary>
public sealed record CategoryRoleRow(string Category, string? Role, IReadOnlyList<TagRole> ByTag);

/// <summary>F3: the colour lints' thresholds (PROPOSAL 3.4 items 6 and 9). Hue bands are CIELAB h in degrees and may wrap
/// through 0 (warm runs from 330 to 100).</summary>
public sealed record ColourLintRow(double ValueSpread, double AccentArea, double NeutralChroma, double FieldChromaLo, double FieldChromaHi,
                                   double AccentValueStep, double WarmFrom, double WarmTo, double CoolFrom, double CoolTo);

/// <summary>
/// F3: one resolved role: its albedo (the diffuse colour, sRGB), shading class, physical reflectance (a BARE metal's f0,
/// or null), finish id, ramp and where it came from (<c>material:steel</c>, <c>swatch:cloth.black</c>, <c>role:base</c>).
/// <see cref="Read"/> is the colour the role READS as: a bare metal reads by its reflectance (that is what a metal's
/// colour is), anything else by its albedo, a lacquered or ramped metal included (its coat is what shows); the lints and
/// the ply step measure it.
/// </summary>
public sealed record RoleColour(string Role, string Class, string Albedo, string Mat, string? F0, string Finish, string? Ramp, string Source)
{
    /// <summary>The reflectance of the metal BENEATH a coat (sRGB; null when the role is bare or no metal): a lacquered or
    /// ramped metal role keeps its source metal's f0 here, out of <see cref="F0"/> and so out of <see cref="Read"/>, for the
    /// edge-wear term alone (PROPOSAL 3.4 item 8: red lacquer over steel, the steel still reading at worn edges). Assembly
    /// must never feed it to the shader as the coat's own reflectance.</summary>
    public string? UnderF0 { get; init; }

    /// <summary>The colour the role reads as: a metal's reflectance, else its albedo.</summary>
    public string Read => F0 ?? Albedo;

    /// <summary>The read colour's value, CIELAB L*/100.</summary>
    public double Value => LookColor.FromHex(Read).Lab().L / 100;

    /// <summary>The read colour's LCh.</summary>
    public (double L, double C, double H) Lch => LookColor.FromHex(Read).ToLch();
}

/// <summary>F3: a colourway resolved for one material: its roles in authoring order, its value plan (area share per role)
/// and the role pairs that touch, plus a notice per miss.</summary>
public sealed record Colourway(string Id, string Material, IReadOnlyList<RoleColour> Roles, IReadOnlyDictionary<string, double> Areas,
                               IReadOnlyList<RolePair> Neighbours, IReadOnlyList<string> Notices)
{
    /// <summary>The resolved role, or null when the colourway has none.</summary>
    public RoleColour? this[string role] => Roles.FirstOrDefault(r => r.Role == role);

    /// <summary>
    /// The notices that concern drawing <paramref name="role"/>: the colourway-wide ones (a missing colourway or parent)
    /// and those of the role itself and of every role it copies (<c>Source</c> <c>role:x</c>, followed to the end). WHY:
    /// a caller that bakes one role must not print a miss of a role it never drew (review rv-S2.F3, finding 5): a tabard
    /// piece's strap would otherwise forward the field's and the trim's "not in material-palette.json" lines, and a load
    /// notice forces captures (PLAN_DELTA 2.2). The notices name their role as <c>role '&lt;role&gt;':</c> (Resolve).
    /// </summary>
    public IEnumerable<string> NoticesFor(string role)
    {
        ArgumentNullException.ThrowIfNull(role);
        var chain = new HashSet<string>(StringComparer.Ordinal);
        for (var at = (string?)role; at is not null && chain.Add(at);)
            at = this[at]?.Source is { } src && src.StartsWith("role:", StringComparison.Ordinal) ? src["role:".Length..] : null;
        return Notices.Where(n => !n.Contains(" role '", StringComparison.Ordinal)
                                  || chain.Any(r => n.Contains($" role '{r}':", StringComparison.Ordinal)));
    }
}

/// <summary>
/// F3: THE COLOUR LINTS (PROPOSAL 3.4 items 6 and 9; PLAN row F3's done-when; PLAN 6's lint table): what a resolved look
/// must keep so it reads as a designed value plan and not as one muddy material. Each is a pure check over a
/// <see cref="Colourway"/> and returns one line per breach (empty is green), so a test can show each one red on its own
/// fixture. Thresholds are the palette's <c>lints</c> row; the role values are their READ colours (a metal by its
/// reflectance).
/// </summary>
public static class ColourLints
{
    /// <summary>The lint words, in the order <see cref="Check"/> runs them.</summary>
    public static readonly IReadOnlyList<string> Names = ["valueSpread", "accentArea", "neighbours", "dominantField", "accentsByValue", "highlights", "coolDarks"];

    /// <summary>Whether an LCh colour is WARM: chroma above neutral and hue inside the warm band (which may wrap).</summary>
    public static bool IsWarm((double L, double C, double H) lch, ColourLintRow rule)
        => lch.C > rule.NeutralChroma && InBand(lch.H, rule.WarmFrom, rule.WarmTo);

    /// <summary>Whether an LCh colour is COOL: chroma above neutral and hue inside the cool band.</summary>
    public static bool IsCool((double L, double C, double H) lch, ColourLintRow rule)
        => lch.C > rule.NeutralChroma && InBand(lch.H, rule.CoolFrom, rule.CoolTo);

    private static bool InBand(double h, double from, double to)
        => from <= to ? h >= from && h < to : h >= from || h < to;

    /// <summary>
    /// The HSV value factor that brings <paramref name="c"/>'s CIELAB lightness to <paramref name="targetL"/> (hue and
    /// saturation kept, as <see cref="LookColor.ScaleValue"/> keeps them): a bisection, deterministic, clamped at black.
    /// The ply step and every value step of the model go through it, so a step in the perceptual scale is applied as the
    /// value multiply the bake has always used.
    /// </summary>
    public static double FactorForL(LookColor c, double targetL)
    {
        if (targetL <= 0) return 0;
        double lo = 0, hi = 1;
        var top = c.ScaleValue(1).Lab().L;
        if (targetL >= top)
        {
            // Lighter than the colour: grow the factor until the value saturates (a channel reaches 1).
            hi = 1 / Math.Max(1e-6, c.ToHsv().V);
            if (c.ScaleValue(hi).Lab().L <= targetL) return hi;
            lo = 1;
        }
        for (var i = 0; i < 48; i++)
        {
            var mid = 0.5 * (lo + hi);
            if (c.ScaleValue(mid).Lab().L < targetL) lo = mid; else hi = mid;
        }
        return 0.5 * (lo + hi);
    }

    /// <summary>
    /// Every lint over a resolved colourway; one line per breach, each starting with its lint word. The roles counted are
    /// those with an area share in the value plan (a role the plan gives no area is not on the item):
    /// <list type="bullet">
    /// <item><c>valueSpread</c>: the darkest and brightest roles differ by at least <c>valueSpread</c> (item 9);</item>
    /// <item><c>accentArea</c>: the accent roles together cover at most <c>accentArea</c> of the plan (item 9);</item>
    /// <item><c>neighbours</c>: every pair that touches differs by at least <paramref name="plyStep"/> in value, or by its
    /// finish id (item 9);</item>
    /// <item><c>dominantField</c>: one field-class role has the largest area, and its chroma is neutral or inside
    /// <c>fieldChroma</c>; no other non-accent role is more saturated than it unless it is neutral (item 6);</item>
    /// <item><c>accentsByValue</c>: every accent differs from the dominant field by at least <c>accentValueStep</c> in value
    /// (item 6: "accents by value");</item>
    /// <item><c>highlights</c>: a ramp's brightest stop is less saturated than the stop at the role's own lightness (item 6:
    /// "highlights less saturated than their base");</item>
    /// <item><c>coolDarks</c>: under a WARM dominant field, every role darker than it is cool or neutral, never warm (item
    /// 6: "cool darks under a warm field").</item>
    /// </list>
    /// </summary>
    public static List<string> Check(Colourway look, ColourLintRow rule, double plyStep, IReadOnlyDictionary<string, IReadOnlyList<RampStop>>? ramps = null)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(rule);
        var found = new List<string>();
        static string F(double v) => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        var onItem = look.Roles.Where(r => look.Areas.TryGetValue(r.Role, out var a) && a > 0).ToList();
        if (onItem.Count == 0)
        {
            found.Add("valueSpread: the value plan gives no role an area");
            return found;
        }
        var total = onItem.Sum(r => look.Areas[r.Role]);

        var dark = onItem.MinBy(r => r.Value)!;
        var light = onItem.MaxBy(r => r.Value)!;
        if (light.Value - dark.Value < rule.ValueSpread)
            found.Add($"valueSpread: {F(light.Value - dark.Value)} from {dark.Role} {F(dark.Value)} to {light.Role} {F(light.Value)} is below {F(rule.ValueSpread)}");

        var accent = onItem.Where(r => r.Class == "accent").Sum(r => look.Areas[r.Role]) / total;
        if (accent > rule.AccentArea)
            found.Add($"accentArea: the accents cover {F(accent)} of the plan, above {F(rule.AccentArea)}");

        foreach (var pair in look.Neighbours)
        {
            if (look[pair.A] is not { } a || look[pair.B] is not { } b) continue;
            if (Math.Abs(a.Value - b.Value) < plyStep && a.Finish == b.Finish)
                found.Add($"neighbours: {a.Role} and {b.Role} differ by {F(Math.Abs(a.Value - b.Value))} in value (below {F(plyStep)}) and share the finish '{a.Finish}'");
        }

        var fields = onItem.Where(r => r.Class == "field").OrderByDescending(r => look.Areas[r.Role]).ToList();
        RoleColour? dominant = null;
        if (fields.Count == 0) found.Add("dominantField: no field-class role has an area");
        else if (fields.Count > 1 && look.Areas[fields[0].Role] == look.Areas[fields[1].Role])
            found.Add($"dominantField: {fields[0].Role} and {fields[1].Role} tie for the largest area, so no one field dominates");
        else
        {
            dominant = fields[0];
            var c = dominant.Lch.C;
            if (!(c <= rule.NeutralChroma || c >= rule.FieldChromaLo && c <= rule.FieldChromaHi))
                found.Add($"dominantField: {dominant.Role} has C* {F(c)}, neither neutral (<= {F(rule.NeutralChroma)}) nor in {F(rule.FieldChromaLo)}-{F(rule.FieldChromaHi)}");
            // "ONE dominant field": no other FIELD-class role competes with it in saturation. A line (a leather strap, a
            // cord) or an accent may carry more chroma than a neutral plate; that is a samurai's brown lacing on grey steel,
            // not a second field.
            foreach (var r in onItem.Where(r => r != dominant && r.Class == "field"))
                if (r.Lch.C > rule.NeutralChroma && r.Lch.C > c)
                    found.Add($"dominantField: {r.Role} (C* {F(r.Lch.C)}) is more saturated than the dominant {dominant.Role} (C* {F(c)})");
            foreach (var r in onItem.Where(r => r.Class == "accent"))
                if (Math.Abs(r.Value - dominant.Value) < rule.AccentValueStep)
                    found.Add($"accentsByValue: {r.Role} differs from {dominant.Role} by {F(Math.Abs(r.Value - dominant.Value))} in value, below {F(rule.AccentValueStep)}");
            // A darker ply OF THE FIELD'S OWN SOURCE (the second plate stepped from the same bronze) is the field in shadow,
            // not a dark of another colour, so it is not held to the rule.
            if (IsWarm(dominant.Lch, rule))
                foreach (var r in onItem.Where(r => r != dominant && r.Source != dominant.Source && r.Value < dominant.Value && IsWarm(r.Lch, rule)))
                    found.Add($"coolDarks: {r.Role} (h {F(r.Lch.H)}, C* {F(r.Lch.C)}) is a WARM dark under the warm field {dominant.Role}");
        }

        foreach (var r in onItem.Where(r => r.Ramp is not null))
        {
            if (ramps is null || !ramps.TryGetValue(r.Ramp!, out var stops) || stops.Count == 0) continue;
            var top = stops[^1];
            var at = MaterialPaletteConfig.RampAt(stops, LookColor.FromHex(r.Albedo).Lab().L).ToLch();
            if (!(top.C < at.C))
                found.Add($"highlights: ramp {r.Ramp}'s brightest stop has C* {F(top.C)}, not below its C* {F(at.C)} at {r.Role}'s lightness");
        }
        return found;
    }
}

/// <summary>
/// F3 (PROPOSAL 3.2 step 4; PLAN row F3's done-when, "ply step"): what every placed layer of a layered look reads as, and
/// the ply step that keeps each outward layer apart from what lies under it. WHY. On thin layers a step is a fraction of a
/// pixel at play distance, so the read of "a plate over mail over cloth" comes from value and finish, never thickness:
/// "slight thickness and colour change" (the owner's samurai notes) is a system rule here, not one outfit's rows.
/// </summary>
public static class PlyColours
{
    /// <summary>One placed layer's read: its value (CIELAB L*/100 of its read colour, after any ply step), its finish id
    /// and how many steps it took.</summary>
    public sealed record Ply(string PieceId, int Ord, int PlyIndex, string Material, double Value, string Finish, int Steps);

    /// <summary>A covered pair: <see cref="Over"/> lies directly on <see cref="Under"/> somewhere in its coverage.</summary>
    public sealed record Pair(string Under, string Over);

    /// <summary>
    /// The pairs of a look: for each layer, the layer directly beneath it (StrataPlacer.Beneath, the coverage algebra's
    /// own argmax) at nine points of each of its cover cells. Deterministic: layers in the look's order, cells in their
    /// order, pairs listed once in first-met order.
    /// </summary>
    public static IReadOnlyList<Pair> Pairs(LayeredLook look)
    {
        ArgumentNullException.ThrowIfNull(look);
        var pairs = new List<Pair>();
        foreach (var l in look.Layers)
        {
            if (l.Kind == GearLayers.PlaceholderKind) continue;
            foreach (var c in l.Cover)
            {
                double s0 = double.IsFinite(c.S0) ? c.S0 : c.S1 - 0.06, s1 = double.IsFinite(c.S1) ? c.S1 : c.S0 + 0.06;
                foreach (var fs in new[] { 0.2, 0.5, 0.8 })
                    foreach (var ft in new[] { 0.2, 0.5, 0.8 })
                    {
                        var s = s0 + (s1 - s0) * fs;
                        var th = c.Th0 + (c.Th1 - c.Th0) * ft;
                        if (StrataPlacer.Beneath(look, c.Part, s, (th % 360 + 360) % 360, l.Ord, l.Ply) is { } under
                            && under.PieceId != l.PieceId && !pairs.Any(p => p.Under == under.PieceId && p.Over == l.PieceId))
                            pairs.Add(new Pair(under.PieceId, l.PieceId));
                    }
            }
        }
        return pairs;
    }

    /// <summary>
    /// The finish id a layer reads with: its surface FAMILY's own row where gear-details.json has one (<c>mail</c>), else
    /// its material's shading class word (<c>metal</c>, <c>vinyl</c>, <c>matte</c>, ...), the finish row assembly writes.
    /// The family is the stratum's (gear-layers.json <c>strata.mail.surface</c>: mail whatever the metal), else the
    /// material's <c>byMaterial</c> family, the same order the field-pattern ladder reads (StratumRow.Surface).
    /// </summary>
    public static string FinishOf(LayerInstance l, MaterialPaletteConfig palette, GearDetailsConfig? details, GearLayersConfig? layers)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(palette);
        var family = layers is not null && layers.Strata.TryGetValue(l.Stratum, out var st) && st.Surface is not null ? st.Surface
                   : details is not null && details.ByMaterial.TryGetValue(l.Material, out var fam) ? fam : null;
        if (details is not null && family is not null && details.FinishByFamily.ContainsKey(family)) return family;
        return palette.Materials.TryGetValue(l.Material, out var sw) ? sw.Mat : "matte";
    }

    /// <summary>
    /// Every layer's read, with the PLY STEP applied bottom up (the look's (ord, ply) order): a layer whose finish equals
    /// that of a layer it covers, and whose value is within <c>plyStep</c> of it, steps to the nearest darker value that
    /// is <c>plyStep</c> clear of every same-finish layer it covers (or the nearest lighter one, where no darker one lies
    /// inside the value scale [0, 1]). A layer that cannot be held apart either way keeps its value and is reported by
    /// <see cref="Failures"/>. <paramref name="stepping"/>
    /// false reads the layers as today's bake does (the red fixture of the step).
    /// </summary>
    public static IReadOnlyList<Ply> Resolve(LayeredLook look, MaterialPaletteConfig palette, GearDetailsConfig? details, GearLayersConfig? layers,
                                             bool stepping = true)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(palette);
        var pairs = Pairs(look);
        var plies = new Dictionary<string, Ply>(StringComparer.Ordinal);
        var result = new List<Ply>();
        var step = palette.PlyStep;
        foreach (var l in look.Layers.Where(x => x.Kind != GearLayers.PlaceholderKind))
        {
            var sw = palette.Materials.TryGetValue(l.Material, out var s) ? s : null;
            var read = LookColor.FromHex(sw?.F0 ?? sw?.Hex ?? palette.Flair.Miss);
            var value = read.Lab().L / 100;
            var finish = FinishOf(l, palette, details, layers);
            var steps = 0;
            if (stepping)
            {
                // Every same-finish layer this one covers, not only the ones it first clashes with (review rv-S2.F3, finding
                // 6): a step down past one clash can land within plyStep of another covered layer. The candidates are one
                // step either side of each covered value, kept inside the value scale [0, 1] and clear of EVERY covered
                // same-finish layer; the nearest darker one wins (a ply reads darker than what it covers by default), else
                // the nearest lighter one, else the value stays and Failures says so.
                var covered = pairs.Where(p => p.Over == l.PieceId && plies.ContainsKey(p.Under)).Select(p => plies[p.Under])
                                   .Where(u => u.Finish == finish).Select(u => u.Value).ToList();
                bool Clear(double v) => covered.All(u => Math.Abs(u - v) >= step - 1e-9);
                if (!Clear(value))
                {
                    var candidates = covered.SelectMany(u => new[] { u - step, u + step }).Where(v => v >= 0 && v <= 1 && Clear(v)).ToList();
                    var v0 = value;
                    double? pick = candidates.Where(v => v < v0).Select(v => (double?)v).Max()
                                ?? candidates.Where(v => v > v0).Select(v => (double?)v).Min();
                    if (pick is { } chosen)
                    {
                        value = chosen;
                        steps = 1;
                    }
                }
            }
            var ply = new Ply(l.PieceId, l.Ord, l.Ply, l.Material, value, finish, steps);
            plies[l.PieceId] = ply;
            result.Add(ply);
        }
        return result;
    }

    /// <summary>The ply-step check over every covered pair (PLAN row F3: "every outward layer differs from the one beneath
    /// by at least plyStep in value, or by its finish id"): one line per pair that does not; empty is green.</summary>
    public static List<string> Failures(LayeredLook look, IReadOnlyList<Ply> plies, double plyStep)
    {
        ArgumentNullException.ThrowIfNull(plies);
        var by = plies.ToDictionary(p => p.PieceId, StringComparer.Ordinal);
        var fails = new List<string>();
        foreach (var pair in Pairs(look))
        {
            if (!by.TryGetValue(pair.Under, out var u) || !by.TryGetValue(pair.Over, out var o)) continue;
            if (o.Finish == u.Finish && Math.Abs(o.Value - u.Value) < plyStep - 1e-9)
                fails.Add($"{pair.Over} over {pair.Under}: value {o.Value:0.000} vs {u.Value:0.000} (step below {plyStep:0.000}) and one finish '{o.Finish}'");
        }
        return fails;
    }
}
