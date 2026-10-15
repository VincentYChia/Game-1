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
            ["mail"] = new(0.0, 0.0, 0.0) { CavityLight = 0.7 },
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
        },
        Fixed = new Dictionary<string, MaterialSwatch>(StringComparer.Ordinal)
        {
            ["thread"] = new("#5A5048", "matte"),
            ["fur_dark"] = new("#3A2E26", "matte"),
            ["fur_light"] = new("#6E6052", "matte"),
        },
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
        r.OnlyKnown(root, "", "materials", "trimValue", "valueBands", "void", "flair", "tabard", "emblemValue", "pbr", "fixed");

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
            r.OnlyKnown(o, ep, "sheen", "clearcoat", "anisotropy", "cavityLight");
            return new PbrRow(r.Num(r.Required(o, "sheen", ep), ep + ".sheen"),
                              r.Num(r.Required(o, "clearcoat", ep), ep + ".clearcoat"),
                              r.Num(r.Required(o, "anisotropy", ep), ep + ".anisotropy"))
            {
                CavityLight = o["cavityLight"] is { } cl ? r.Num(cl, ep + ".cavityLight") : PbrRow.DefaultCavityLight,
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
            foreach (var (name, v) in new[] { ("sheen", row.Sheen), ("clearcoat", row.Clearcoat), ("anisotropy", row.Anisotropy), ("cavityLight", row.CavityLight) })
                if (v is < 0 or > 1 || double.IsNaN(v))
                    r.Notice($"pbr.{family}.{name}: {LookConfigReader.F(v)} is outside [0, 1]");
        // Spec 3.7.4: the detail library draws these three roles from this block; a missing one has nothing to draw.
        foreach (var role in FixedRoles.Where(x => !fixedRoles.ContainsKey(x)))
            r.Notice($"fixed.{role}: missing, so the detail library's '{role}' role has no colour to draw");

        return new MaterialPaletteConfig
        {
            Materials = materials, TrimValue = trim, ValueBands = bands, Void = voidHex, Flair = flair,
            Tabard = tabard, EmblemValue = emblemValue, Pbr = pbr, Fixed = fixedRoles, Notices = r.Notices.ToArray(),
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
