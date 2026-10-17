using System.Globalization;

namespace Game1.Core.Looks;

/// <summary>One material swatch: its sRGB albedo "#RRGGBB" and the creature body system's shading class
/// (a key of creature-bodies.json shading.materials: metal, vinyl, matte, gloss, crystal, ...).</summary>
public sealed record MaterialSwatch(string Hex, string Mat);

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
/// THE POSTURE is gear-looks.json's (D54): <see cref="BuiltIn"/> equals the shipped file field for field
/// (LookConfigTests.MaterialPaletteDefaultsEqualTheFile); a missing or broken file is the built-in plus one
/// warning; wrong types throw from <see cref="Parse"/>; unknown keys, missing settings and broken rules are
/// one notice each. W2c tunes the values (and this file's built-in block with them) against the captures;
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

    /// <summary>Unknown keys, missing settings and broken rules, one line each, in file order. Empty for the
    /// shipped file.</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();

    // ---- the built-in copy (W2c owns these values; keep them equal to the file) ------------------------

    /// <summary>Identical to the shipped material-palette.json. Edit both or neither.</summary>
    public static MaterialPaletteConfig BuiltIn { get; } = MakeBuiltIn();

    private static MaterialPaletteConfig MakeBuiltIn() => new()
    {
        // Hue carries the material, inside a value ceiling: every albedo luma is at most 0.392, below the
        // ~0.40 edge band the creature calibration found against the noon ground (section 3.4).
        Materials = new Dictionary<string, MaterialSwatch>(StringComparer.Ordinal)
        {
            ["copper"] = new("#9A4A30", "metal"),
            ["bronze"] = new("#604818", "metal"),
            ["iron"] = new("#3F3E3E", "metal"),
            ["steel"] = new("#3E5566", "metal"),
            ["mithril"] = new("#336D6D", "metal"),
            ["adamantine"] = new("#4E3F69", "metal"),
            ["leather"] = new("#633E25", "vinyl"),
            ["hide"] = new("#85534C", "matte"),
            ["chitin"] = new("#304833", "gloss"),
            ["cloth"] = new("#64514F", "matte"),
            ["cloth_padded"] = new("#424928", "matte"),
            ["wood_light"] = new("#825D37", "matte"),
            ["wood_dark"] = new("#443225", "matte"),
            ["bamboo"] = new("#696629", "matte"),
            ["crystal"] = new("#186C7D", "crystal"),
            ["bone"] = new("#6D644A", "matte"),
            ["unknown"] = new("#824B7F", "matte"),
        },
        TrimValue = 0.78,
        ValueBands = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["FEET"] = 0.75, ["LEGS"] = 0.88, ["WAIST"] = 0.94, ["TORSO"] = 1.0, ["SHOULDERS"] = 1.0,
            ["UPPER_ARMS"] = 1.0, ["FOREARMS"] = 1.0, ["HANDS"] = 1.0, ["HEAD"] = 0.95, ["NECK"] = 1.0,
            ["WRIST"] = 1.0, ["FINGER"] = 1.0, ["BACK"] = 0.94, ["HOLSTER"] = 0.94, ["HELD"] = 1.0,
        },
        Void = "#1A1614",
        Flair = new FlairSwatches("#FFE6B0", 1.2, "#FFFFFF", 1.6, 1.1, "#FF00FF"),
        Tabard = new[] { "#5A3A3A", "#3A4A5A", "#4A5A3A", "#5A5236", "#4A3A5A", "#3A5A56", "#5A4636", "#46464E" },
        EmblemValue = 0.72,
        // Spec 5.12.7's starting values (study A5 section 7), to be calibrated against the details sheet and CP1 with T5 and
        // T33 as the gates. Metal, mail, wood, horn, crystal and bare carry no sheen, coat or grain: their read is the
        // finish row, the atlas tail and ink.edge (B2, B6). Leather's coat is its tier 4 value; the shader ramps it in
        // from tier 3 (0.2 at T3, 0.4 at T4, spec 5.12.7) and an untiered piece never gets it.
        Pbr = new Dictionary<string, PbrRow>(StringComparer.Ordinal)
        {
            ["metal"] = new(0.0, 0.0, 0.0),
            // FW3b (rule 2): mail's own colour and texture beside plate - see PbrRow's FW3b note and the file's _pbr.
            ["mail"] = new(0.0, 0.0, 0.0)
            {
                CavityLight = 0.7, Tint = "#C0BCB4", Cavity = "#3E3630", CavityMix = 0.55, GrainPeriod = 0.07, GrainContrast = 0.3,
            },
            ["leather"] = new(0.0, 0.4, 0.0),
            ["cloth"] = new(0.25, 0.0, 0.0),
            ["quilted"] = new(0.20, 0.0, 0.15),
            ["wool"] = new(0.40, 0.0, 0.0),
            ["fur"] = new(0.0, 0.0, 0.40),
            ["wood"] = new(0.0, 0.0, 0.0),
            ["horn"] = new(0.0, 0.0, 0.0),
            ["crystal"] = new(0.0, 0.0, 0.0),
            ["bare"] = new(0.0, 0.0, 0.0),
            ["skin"] = new(0.10, 0.0, 0.0),
            // FW3b: the energy membrane's surface family (SurfaceChart.SubClasses); its look is the membranes row.
            ["membrane"] = new(0.0, 0.0, 0.0),
        },
        Fixed = new Dictionary<string, MaterialSwatch>(StringComparer.Ordinal)
        {
            ["thread"] = new("#5A5048", "matte"),
            ["fur_dark"] = new("#3A2E26", "matte"),
            ["fur_light"] = new("#6E6052", "matte"),
        },
        // FW4w: the edge sheen and the bold membrane, as the shipped file holds them (the built-in is the file's twin).
        GroundReflection = new GroundReflectionRow(0.85, 0.30, 0.6, 0.35) { EdgeSheen = BuiltInSheen, EdgeSheenPower = BuiltInSheenPower, EdgeSheenFloor = BuiltInSheenFloor },
        Membranes = new Dictionary<string, MembraneRow>(StringComparer.Ordinal)
        {
            ["energy"] = BuiltInFilm,
        },
    };

    /// <summary>FW4w: the shipped edge sheen (material-palette.json groundReflection.edgeSheen, edgeSheenPower, edgeSheenFloor),
    /// named once so the built-in and its test read one value.</summary>
    internal const double BuiltInSheen = 1.0, BuiltInSheenPower = 2.0;

    /// <summary>FW4w: the shipped edge sheen's floor, a cool moonlit horizon.</summary>
    internal const string BuiltInSheenFloor = "#7890C0";

    /// <summary>FW4w: the shipped energy film (material-palette.json membranes.energy): FW3b's numbers raised for a bold,
    /// stylised read (opacity, glow, saturation, filaments and a white-hot rim; rule 4). A property, not a field: the
    /// built-in instance above is initialised first (static fields run in text order), so it must not read a later field.</summary>
    internal static MembraneRow BuiltInFilm => new("#FFFFFF", 0.8, 0.95, 2.0, 1.2, 2.6, "filaments", 0.06, 0.35)
    {
        Saturate = 1.9, VeinEmit = 1.2, EdgeWhite = 0.45,
    };

    /// <summary>The fixed roles the detail library draws (spec 3.7.4's surface-role table): a palette without one of them
    /// leaves that role nothing to draw, so each missing word is a notice.</summary>
    public static readonly IReadOnlyList<string> FixedRoles = new[] { "thread", "fur_dark", "fur_light" };

    // ---- loading -----------------------------------------------------------------------------------

    /// <summary>Loads &lt;contentRoot&gt;/Definitions.JSON/material-palette.json. Never throws, never null: on
    /// any failure <see cref="BuiltIn"/> (the very instance) plus one warning.</summary>
    public static (MaterialPaletteConfig Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
        => LookConfigFile.Load(contentRoot, FileName, "material palette", BuiltIn, Parse, c => c.Notices);

    /// <summary>Strict on types (a malformed colour included): throws FormatException naming the key path.
    /// Everything else is a notice on the result.</summary>
    public static MaterialPaletteConfig Parse(string json)
    {
        var r = new LookConfigReader(FileName);
        var root = r.Root(json);
        var d = BuiltIn;
        r.OnlyKnown(root, "", "materials", "trimValue", "valueBands", "void", "flair", "tabard", "emblemValue", "pbr", "fixed",
                    "groundReflection", "membranes");

        var materials = r.Field(root, "materials", "", d.Materials, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "hex", "mat");
            return new MaterialSwatch(r.Hex(r.Required(o, "hex", ep), ep + ".hex"),
                                      r.Str(r.Required(o, "mat", ep), ep + ".mat"));
        }));
        var trim = r.Field(root, "trimValue", "", d.TrimValue, r.Num);
        var bands = r.Field(root, "valueBands", "", d.ValueBands, r.NumMap);
        var voidHex = r.Field(root, "void", "", d.Void, r.Hex);
        var flair = r.Field(root, "flair", "", d.Flair, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "glyph", "glyphEmit", "glint", "glintEmit", "humEmit", "miss");
            var f = d.Flair;
            return new FlairSwatches(r.Field(o, "glyph", p, f.Glyph, r.Hex), r.Field(o, "glyphEmit", p, f.GlyphEmit, r.Num),
                                     r.Field(o, "glint", p, f.Glint, r.Hex), r.Field(o, "glintEmit", p, f.GlintEmit, r.Num),
                                     r.Field(o, "humEmit", p, f.HumEmit, r.Num), r.Field(o, "miss", p, f.Miss, r.Hex));
        });
        var tabard = r.Field(root, "tabard", "", d.Tabard, (n, p) => r.List(n, p, r.Hex));
        var emblemValue = r.Field(root, "emblemValue", "", d.EmblemValue, r.Num);
        var pbr = r.Field(root, "pbr", "", d.Pbr, (n, p) => r.Map(n, p, (e, ep) =>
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
        var ground = r.Field(root, "groundReflection", "", d.GroundReflection, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "strength", "horizonSoft", "roughWiden", "saturation", "edgeSheen", "edgeSheenPower", "edgeSheenFloor");
            var g = d.GroundReflection;
            // FW4w: the edge sheen's three keys are optional; a block written before them has no sheen (FW3b's response),
            // not the built-in's, so an older palette draws exactly what it drew.
            return new GroundReflectionRow(r.Field(o, "strength", p, g.Strength, r.Num), r.Field(o, "horizonSoft", p, g.HorizonSoft, r.Num),
                                           r.Field(o, "roughWiden", p, g.RoughWiden, r.Num), r.Field(o, "saturation", p, g.Saturation, r.Num))
            {
                EdgeSheen = o["edgeSheen"] is { } es ? r.Num(es, p + ".edgeSheen") : 0.0,
                EdgeSheenPower = o["edgeSheenPower"] is { } ep ? r.Num(ep, p + ".edgeSheenPower") : 3.0,
                EdgeSheenFloor = o["edgeSheenFloor"] is { } ef ? r.Hex(ef, p + ".edgeSheenFloor") : "#000000",
            };
        });
        var membranes = r.Field(root, "membranes", "", d.Membranes, (n, p) => r.Map(n, p, (e, ep) =>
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
        var fixedRoles = r.Field(root, "fixed", "", d.Fixed, (n, p) => r.Map(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "hex", "mat");
            return new MaterialSwatch(r.Hex(r.Required(o, "hex", ep), ep + ".hex"),
                                      r.Str(r.Required(o, "mat", ep), ep + ".mat"));
        }));

        // ---- rules a value of the right type can still break (one notice each) ----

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
}
