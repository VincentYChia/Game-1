using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// material-palette.json's rules (people spec 3.4, D18, D19; T33 and R5). The values are W2c's to tune against
/// the captures; these are the rules every tuning must keep, so they run on the shipped file and on the built-in.
///
/// What these hold, and the mutation that turns each red:
/// - Materials read apart (T33, MaterialsReadApart): CIELAB dE76 (D65, sRGB) at least 15 within one mat class
///   and 10 across classes, on the albedo after the TORSO band, and every albedo luma at most 0.40. Fixtures:
///   steel set to iron's hex, and revision 1's palette (iron and steel 8.5 apart), must fail.
/// - The metal order (MetalOrderHolds): HSV value iron &lt; steel &lt; mithril; copper and bronze warm. Fixture:
///   iron and steel swapped must fail.
/// - The value ramp keeps the order (R5): every band's multiply keeps the metal order and every hue. Fixture: a
///   CAPPED value transform, which D19 forbids, must fail.
/// - Every mat is a shading class the body system knows. Fixture: "plastic" must fail.
/// - LookColor's HSV arithmetic round-trips every shipped swatch (change the hue sector table: red).
/// - Revision 4 (F2e): the pbr rows are spec 5.12.7's starting values keyed by surface family, the fixed roles are the
///   three identity colours outside the materials, and the loader's notices see a fraction out of [0, 1], an unknown
///   key, a missing role (fixtures in ThePbrAndFixedRulesSeeTheirFixtures).
/// </summary>
public class MaterialPaletteTests
{
    private readonly ITestOutputHelper _out;

    public MaterialPaletteTests(ITestOutputHelper output) => _out = output;

    private static MaterialPaletteConfig Shipped => MaterialPaletteConfig.Load(LookConfigTests.Root).Config;

    // ---- CIELAB (test-only: the game never needs Lab) ----------------------------------------------------

    /// <summary>sRGB "#RRGGBB" to CIELAB under D65 (the standard sRGB matrix and the CIE f(t)).</summary>
    internal static (double L, double A, double B) Lab(LookColor c)
    {
        static double Lin(double u) => u <= 0.04045 ? u / 12.92 : Math.Pow((u + 0.055) / 1.055, 2.4);
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        var x = 0.4124 * r + 0.3576 * g + 0.1805 * b;
        var y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        var z = 0.0193 * r + 0.1192 * g + 0.9505 * b;
        const double d = 6.0 / 29.0;
        static double F(double t) => t > d * d * d ? Math.Cbrt(t) : t / (3 * d * d) + 4.0 / 29.0;
        double fx = F(x / 0.95047), fy = F(y / 1.0), fz = F(z / 1.08883);
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    internal static double DeltaE76(LookColor p, LookColor q)
    {
        var (l1, a1, b1) = Lab(p);
        var (l2, a2, b2) = Lab(q);
        return Math.Sqrt((l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2));
    }

    /// <summary>T33 over a material table at the TORSO band: every pair below its threshold and every albedo above
    /// the luma ceiling, one line each; empty is green. Also returns the two smallest separations for the record.</summary>
    internal static (List<string> Failures, (double De, string Pair) InClass, (double De, string Pair) Cross)
        ReadApart(IReadOnlyDictionary<string, MaterialSwatch> materials, double torsoBand)
    {
        var failures = new List<string>();
        var names = materials.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        var albedo = names.ToDictionary(n => n, n => LookColor.FromHex(materials[n].Hex).ScaleValue(torsoBand));
        (double, string) inClass = (double.MaxValue, ""), cross = (double.MaxValue, "");
        for (var i = 0; i < names.Length; i++)
        {
            var luma = albedo[names[i]].Luma;
            if (luma > 0.40) failures.Add($"{names[i]}: albedo luma {luma:F3} > 0.40");
            for (var j = i + 1; j < names.Length; j++)
            {
                var same = materials[names[i]].Mat == materials[names[j]].Mat;
                var de = DeltaE76(albedo[names[i]], albedo[names[j]]);
                var pair = names[i] + "/" + names[j];
                if (same && de < inClass.Item1) inClass = (de, pair);
                if (!same && de < cross.Item1) cross = (de, pair);
                if (de < (same ? 15.0 : 10.0))
                    failures.Add($"{pair}: dE76 {de:F1} < {(same ? 15 : 10)} ({(same ? "one mat class" : "across classes")})");
            }
        }
        return (failures, inClass, cross);
    }

    private static Dictionary<string, MaterialSwatch> With(IReadOnlyDictionary<string, MaterialSwatch> m,
                                                          params (string Name, string Hex)[] edits)
    {
        var d = m.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        foreach (var (name, hex) in edits) d[name] = d[name] with { Hex = hex };
        return d;
    }

    /// <summary>Revision 1's palette (spec revision 1, section 3.4), the fixture T33 names.</summary>
    private static readonly IReadOnlyDictionary<string, MaterialSwatch> Revision1 = new Dictionary<string, MaterialSwatch>
    {
        ["copper"] = new("#8A4E2E", "metal"), ["bronze"] = new("#7A5E30", "metal"), ["iron"] = new("#44474C", "metal"),
        ["steel"] = new("#4E5864", "metal"), ["mithril"] = new("#50667A", "metal"), ["adamantine"] = new("#3E4658", "metal"),
        ["leather"] = new("#5E4230", "vinyl"), ["hide"] = new("#6E5440", "matte"), ["chitin"] = new("#3C4636", "gloss"),
        ["cloth"] = new("#6A5A48", "matte"), ["cloth_padded"] = new("#5E5442", "matte"), ["wood_light"] = new("#7A5E40", "matte"),
        ["wood_dark"] = new("#54402E", "matte"), ["bamboo"] = new("#766238", "matte"), ["crystal"] = new("#387070", "crystal"),
        ["bone"] = new("#6A6652", "matte"), ["unknown"] = new("#8C5A8C", "matte"),
    };

    [Fact]
    public void MaterialsReadApart()
    {
        foreach (var (what, cfg) in new[] { ("shipped", Shipped), ("built-in", MaterialPaletteConfig.BuiltIn) })
        {
            var (failures, inClass, cross) = ReadApart(cfg.Materials, cfg.ValueBands["TORSO"]);
            _out.WriteLine($"{what}: smallest in-class dE76 {inClass.De:F2} ({inClass.Pair}), " +
                           $"smallest cross-class {cross.De:F2} ({cross.Pair}), " +
                           $"largest luma {cfg.Materials.Max(m => LookColor.FromHex(m.Value.Hex).Luma):F3}");
            Assert.True(failures.Count == 0, what + ": " + string.Join("; ", failures));
        }

        // The fixtures: steel painted iron, and revision 1's palette, must both be seen.
        var steelAsIron = With(Shipped.Materials, ("steel", Shipped.Materials["iron"].Hex));
        Assert.Contains(ReadApart(steelAsIron, 1.0).Failures, f => f.StartsWith("iron/steel: dE76 0.0"));
        var rev1 = ReadApart(Revision1, 1.0).Failures;
        Assert.Contains(rev1, f => f.StartsWith("iron/steel: dE76 8.5"));
        Assert.Contains(rev1, f => f.StartsWith("unknown: albedo luma"));
    }

    /// <summary>HSV value iron &lt; steel &lt; mithril, and copper and bronze warm (hue below 60 degrees). Empty is green.</summary>
    internal static List<string> MetalOrderFailures(IReadOnlyDictionary<string, MaterialSwatch> m, Func<LookColor, LookColor> bake)
    {
        var failures = new List<string>();
        double V(string n) => bake(LookColor.FromHex(m[n].Hex)).ToHsv().V;
        if (!(V("iron") < V("steel"))) failures.Add($"iron {V("iron"):F3} is not below steel {V("steel"):F3}");
        if (!(V("steel") < V("mithril"))) failures.Add($"steel {V("steel"):F3} is not below mithril {V("mithril"):F3}");
        foreach (var warm in new[] { "copper", "bronze" })
        {
            var (h, s, _) = bake(LookColor.FromHex(m[warm].Hex)).ToHsv();
            if (!(h < 60 && s > 0.2)) failures.Add($"{warm} is not warm (hue {h:F1}, saturation {s:F2})");
        }
        return failures;
    }

    [Fact]
    public void MetalOrderHolds()
    {
        foreach (var cfg in new[] { Shipped, MaterialPaletteConfig.BuiltIn })
            Assert.Empty(MetalOrderFailures(cfg.Materials, c => c));
        var m = Shipped.Materials;
        _out.WriteLine($"HSV value: iron {LookColor.FromHex(m["iron"].Hex).ToHsv().V:F3}, " +
                       $"steel {LookColor.FromHex(m["steel"].Hex).ToHsv().V:F3}, " +
                       $"mithril {LookColor.FromHex(m["mithril"].Hex).ToHsv().V:F3}");

        var swapped = With(m, ("iron", m["steel"].Hex), ("steel", m["iron"].Hex));
        Assert.NotEmpty(MetalOrderFailures(swapped, c => c));
    }

    /// <summary>R5 and D19: every value band is a multiply of HSV value, so it keeps the metal order and every
    /// material's hue. A cap (the fixture) would tie steel and mithril and must fail.</summary>
    [Fact]
    public void ValueBandsKeepTheOrderAndTheHue()
    {
        var cfg = Shipped;
        foreach (var (slot, k) in cfg.ValueBands)
        {
            Assert.True(MetalOrderFailures(cfg.Materials, c => c.ScaleValue(k)).Count == 0, slot);
            foreach (var (name, sw) in cfg.Materials)
            {
                var c = LookColor.FromHex(sw.Hex);
                var (h0, s0, v0) = c.ToHsv();
                var (h1, s1, v1) = c.ScaleValue(k).ToHsv();
                Assert.True(Math.Abs(v1 - v0 * k) < 1e-9, $"{slot} {name}: value {v1} is not {v0} x {k}");
                Assert.True(Math.Abs(s1 - s0) < 1e-9, $"{slot} {name}: saturation moved");
                Assert.True(Math.Abs(h1 - h0) < 1e-6, $"{slot} {name}: hue moved");
            }
        }
        // A capped transform ties the light metals at the cap.
        var capped = MetalOrderFailures(cfg.Materials, c => c.WithValue(Math.Min(c.ToHsv().V, 0.30)));
        Assert.Contains(capped, f => f.StartsWith("steel"));
    }

    [Fact]
    public void EveryMatIsAShadingClass()
    {
        var bodies = JsonNode.Parse(File.ReadAllText(LookConfigTests.ShippedPath("creature-bodies.json")))!;
        var classes = bodies["shading"]!["materials"]!.AsObject().Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        static List<string> Unknown(IReadOnlyDictionary<string, MaterialSwatch> m, HashSet<string> known)
            => m.Where(kv => !known.Contains(kv.Value.Mat)).Select(kv => kv.Key + ":" + kv.Value.Mat).ToList();
        Assert.Empty(Unknown(Shipped.Materials, classes));
        var plastic = Shipped.Materials.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        plastic["bone"] = plastic["bone"] with { Mat = "plastic" };
        Assert.Equal(new[] { "bone:plastic" }, Unknown(plastic, classes));
    }

    [Fact]
    public void LookColorRoundTripsEverySwatch()
    {
        var cfg = Shipped;
        var hexes = cfg.Materials.Values.Select(m => m.Hex)
                       .Concat(cfg.Tabard).Concat(new[] { cfg.Void, cfg.Flair.Glyph, cfg.Flair.Glint, cfg.Flair.Miss });
        foreach (var hex in hexes)
        {
            var c = LookColor.FromHex(hex);
            Assert.Equal(hex, c.ToHex());
            var (h, s, v) = c.ToHsv();
            Assert.Equal(hex, LookColor.FromHsv(h, s, v).ToHex());
            Assert.Equal(hex, c.ScaleValue(1.0).ToHex());
            Assert.True(Math.Abs(c.WithValue(cfg.EmblemValue).ToHsv().V - cfg.EmblemValue) < 1e-9, hex);
        }
        Assert.Throws<FormatException>(() => LookColor.FromHex("3F3E3E"));
    }

    // ---- revision 4: the pbr and fixed blocks (people spec 5.12.7, 3.7.4, 3.8.19.4; RF's fix 1, RV4-R25; F2e) ----------

    /// <summary>Spec 5.12.7's starting values, keyed by SURFACE FAMILY (SurfaceChart.SubClasses' words; the Visual suite holds
    /// the key set to that list): sheen, clearcoat, anisotropy. Everything not listed is (0, 0, 0): metal, mail, wood, horn,
    /// crystal and bare read through their finish row, the atlas tail and ink.edge, never a sheen or a coat (B2, B6). FW1
    /// (item 4): the cavity light share (AO_LIGHT_AFFECT) is F2e's 0.3 on every closed surface and 0.7 on mail, whose ring
    /// holes swallow the sun as well as the sky (B2 through the mail response, never a recolour).</summary>
    private static readonly Dictionary<string, PbrRow> SpecPbr = new(StringComparer.Ordinal)
    {
        // FW3b (the owner's rule 2, "you can color and you can texture and you can texture with color"): mail also carries
        // its LOOK - a value and hue step (tint), the coat's warm dark seen through the rings (cavity, cavityMix) and its
        // row grain (grainPeriod, grainContrast) - and the energy membrane's surface family has the no-response row.
        ["metal"] = new(0, 0, 0),
        ["mail"] = new(0, 0, 0) { CavityLight = 0.7, Tint = "#C0BCB4", Cavity = "#3E3630", CavityMix = 0.55, GrainPeriod = 0.07, GrainContrast = 0.3 },
        ["leather"] = new(0, 0.4, 0), ["cloth"] = new(0.25, 0, 0),
        ["quilted"] = new(0.20, 0, 0.15), ["wool"] = new(0.40, 0, 0), ["fur"] = new(0, 0, 0.40), ["wood"] = new(0, 0, 0),
        ["horn"] = new(0, 0, 0), ["crystal"] = new(0, 0, 0), ["bare"] = new(0, 0, 0), ["skin"] = new(0.10, 0, 0), ["membrane"] = new(0, 0, 0),
    };

    [Fact]
    public void ThePbrRowsAreTheSpecsStartingValues()
    {
        var cfg = Shipped;
        Assert.Equal(SpecPbr.Keys.OrderBy(k => k, StringComparer.Ordinal), cfg.Pbr.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (family, row) in SpecPbr) Assert.Equal(row, cfg.Pbr[family]);
        // Defaults equal the file (T19's rule, LookConfigTests holds the whole config): the built-in carries the same rows.
        foreach (var (family, row) in SpecPbr) Assert.Equal(row, MaterialPaletteConfig.BuiltIn.Pbr[family]);
    }

    [Fact]
    public void TheFixedRolesAreIdentityColoursOutsideTheMaterials()
    {
        var cfg = Shipped;
        // F9 (request F9-1): "family" names the surface family HeldBuilder.FamilyOfKey reads for this fixed role
        // (thread cloth, the furs fur), replacing a hand list that had to be kept in step with this very table.
        Assert.Equal(new MaterialSwatch("#5A5048", "matte") { Family = "cloth" }, cfg.Fixed["thread"]);
        Assert.Equal(new MaterialSwatch("#3A2E26", "matte") { Family = "fur" }, cfg.Fixed["fur_dark"]);
        Assert.Equal(new MaterialSwatch("#6E6052", "matte") { Family = "fur" }, cfg.Fixed["fur_light"]);
        Assert.Equal(MaterialPaletteConfig.FixedRoles.OrderBy(k => k, StringComparer.Ordinal), cfg.Fixed.Keys.OrderBy(k => k, StringComparer.Ordinal));
        // Outside 'materials' on purpose (spec 3.8.19.4): T33's read-apart rule never sees them, and no material lookup can
        // land on one. They still read as cloth-dark identity colours under the luma ceiling every albedo keeps.
        foreach (var role in MaterialPaletteConfig.FixedRoles)
        {
            Assert.False(cfg.Materials.ContainsKey(role), role);
            Assert.True(LookColor.FromHex(cfg.Fixed[role].Hex).Luma <= 0.40, role);
        }
    }

    /// <summary>The loader's rules, each turned red by its fixture: a pbr fraction outside [0, 1], a pbr row with an unknown
    /// key, a missing fixed role, and a pbr row missing a field (a type error: Parse throws naming the path).</summary>
    [Fact]
    public void ThePbrAndFixedRulesSeeTheirFixtures()
    {
        Assert.Empty(MaterialPaletteConfig.Parse(File.ReadAllText(LookConfigTests.ShippedPath(MaterialPaletteConfig.FileName))).Notices);

        var high = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        high["pbr"]!["wool"]!["sheen"] = 1.4;
        Assert.Contains(MaterialPaletteConfig.Parse(high.ToJsonString()).Notices, n => n.StartsWith("pbr.wool.sheen", StringComparison.Ordinal));

        var negative = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        negative["pbr"]!["fur"]!["anisotropy"] = -0.2;
        Assert.Contains(MaterialPaletteConfig.Parse(negative.ToJsonString()).Notices, n => n.StartsWith("pbr.fur.anisotropy", StringComparison.Ordinal));

        var unknown = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        unknown["pbr"]!["cloth"]!["subsurface"] = 0.3;
        Assert.Contains(MaterialPaletteConfig.Parse(unknown.ToJsonString()).Notices, n => n.Contains("subsurface", StringComparison.Ordinal));

        var missing = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        missing["fixed"]!.AsObject().Remove("fur_light");
        Assert.Contains(MaterialPaletteConfig.Parse(missing.ToJsonString()).Notices, n => n.StartsWith("fixed.fur_light", StringComparison.Ordinal));

        var noField = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        noField["pbr"]!["leather"]!.AsObject().Remove("clearcoat");
        Assert.ThrowsAny<Exception>(() => MaterialPaletteConfig.Parse(noField.ToJsonString()));

        // FW1: cavityLight is optional (absent reads F2e's 0.3, so a row written before FW1 reads as before) and a fraction.
        var noCavity = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        noCavity["pbr"]!["mail"]!.AsObject().Remove("cavityLight");
        var parsed = MaterialPaletteConfig.Parse(noCavity.ToJsonString());
        Assert.Empty(parsed.Notices);
        Assert.Equal(PbrRow.DefaultCavityLight, parsed.Pbr["mail"].CavityLight);
        Assert.Equal(0.3, PbrRow.DefaultCavityLight);
        var cavityHigh = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        cavityHigh["pbr"]!["mail"]!["cavityLight"] = 1.3;
        Assert.Contains(MaterialPaletteConfig.Parse(cavityHigh.ToJsonString()).Notices, n => n.StartsWith("pbr.mail.cavityLight", StringComparison.Ordinal));
    }

    // ---- FW3b: the ground a metal sees, the family looks and the energy membrane (the owner's CP1 answers, 2026-10-16) ----

    /// <summary>FW3b's rows, typed: the ground reflection (strength 0.85, horizon half width 0.30 widening 0.6 with roughness,
    /// the ground at 0.35 of its own saturation so steel keeps its hue) and the energy membrane row the film surface draws,
    /// every number as the shipped file and the built-in hold it. The film row's name is the constant the runtime reads.
    /// FW4w: the same rows with the edge sheen (spec 16 #77) and the bold film's style levers (rule 4), and a row written
    /// before FW4w reading neutral (FW3b's film and metal exactly).</summary>
    [Fact]
    public void TheGroundAndMembraneRowsAreTyped()
    {
        foreach (var cfg in new[] { Shipped, MaterialPaletteConfig.BuiltIn })
        {
            // FW4w: the edge sheen (spec 16 #77) on the same row, and the bold energy film (rule 4; JC3-6).
            // FL (request FL-1): the shipped row now carries F6's measured runB clamp values on purpose (FL's own
            // Done-when: "an older palette draws what it draws today" -- this palette is no longer older), not the
            // C# identity defaults (ClampSky 0 / ClampCap 0.55 / ClampGround 1) read when the four clamp keys are
            // absent (see ReflectionClampRowTests.AbsentKeysAreTheShadersIdentity for that absent-keys case).
            Assert.Equal(new GroundReflectionRow(0.85, 0.30, 0.6, 0.35) { EdgeSheen = 1.0, EdgeSheenPower = 2.0, EdgeSheenFloor = "#7890C0", ClampSky = 1.0, ClampCap = 0.2, ClampGround = 0.2 }, cfg.GroundReflection);
            Assert.Equal(new[] { "energy" }, cfg.Membranes.Keys.ToArray());
            Assert.Equal(new MembraneRow("#FFFFFF", 0.8, 0.95, 2.0, 1.2, 2.6, "filaments", 0.06, 0.35) { Saturate = 1.9, VeinEmit = 1.2, EdgeWhite = 0.45 },
                         cfg.Membranes[MaterialPaletteConfig.FilmRow]);
        }
        Assert.Equal("energy", MaterialPaletteConfig.FilmRow);
        // FW4w appends filaments: a pattern word's index is the shader's code, so the old three keep theirs.
        Assert.Equal(new[] { "none", "cells", "veins", "filaments" }, MaterialPaletteConfig.MembranePatterns);
        // FW4w: rows written before FW4w (no style levers, no sheen) read neutral: FW3b's film and FW3b's metal exactly.
        var fw3b = new MembraneRow("#FFFFFF", 0.30, 0.85, 2.5, 0.45, 2.0, "cells", 0.05, 0.2);
        Assert.Equal((1.0, 0.0, 0.0), (fw3b.Saturate, fw3b.VeinEmit, fw3b.EdgeWhite));
        var ground = new GroundReflectionRow(0.85, 0.30, 0.6, 0.35);
        Assert.Equal((0.0, 3.0, "#000000"), (ground.EdgeSheen, ground.EdgeSheenPower, ground.EdgeSheenFloor));
        var old = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        foreach (var k in new[] { "edgeSheen", "edgeSheenPower", "edgeSheenFloor" }) old["groundReflection"]!.AsObject().Remove(k);
        foreach (var k in new[] { "saturate", "veinEmit", "edgeWhite" }) old["membranes"]!["energy"]!.AsObject().Remove(k);
        var parsedOld = MaterialPaletteConfig.Parse(old.ToJsonString());
        Assert.Empty(parsedOld.Notices);
        Assert.Equal(0.0, parsedOld.GroundReflection.EdgeSheen);
        Assert.Equal((1.0, 0.0, 0.0), (parsedOld.Membranes["energy"].Saturate, parsedOld.Membranes["energy"].VeinEmit, parsedOld.Membranes["energy"].EdgeWhite));
        // A row written before FW3b (no look fields) reads as FW1 left it: no tint, no cavity, no grain.
        var plain = new PbrRow(0, 0, 0);
        Assert.Equal((PbrRow.NoTint, (string?)null, 0.0, 0.0, 0.0), (plain.Tint, plain.Cavity, plain.CavityMix, plain.GrainPeriod, plain.GrainContrast));
    }

    /// <summary>
    /// FW4w (JC3-7; D196, R6, D20): a villager's film is MUTED - D20's saturation (x 0.55, at most 0.45) and hue - and,
    /// being a light, never gives off more light than the player's film of the same swatch after the film's own
    /// saturation gain (the shipped row's). The Solteria's #7868B4: D20 alone gives #938AB4, whose drawn light is about
    /// twice the player's; MuteFilm keeps D20's saturation and hue and lowers its value until the light is the player's
    /// or less. A grey is untouched (D20 moves nothing and nothing is brighter). Red when MuteFilm returns D20's colour
    /// as is (the brighter villager), when it drops the saturation step, or when it lets the rounding lift the light.
    /// </summary>
    [Fact]
    public void AVillagersFilmIsMutedAndNoBrighter()
    {
        var film = Shipped.Membranes[MaterialPaletteConfig.FilmRow];
        var rule = NpcLooksConfig.BuiltIn.Muted;
        const string solteria = "#7868B4";
        var d20 = RoleTints.Mute(solteria, rule);
        Assert.Equal("#938AB4", d20);
        Assert.True(film.DrawnLuminance(LookColor.FromHex(d20)) > 1.5 * film.DrawnLuminance(LookColor.FromHex(solteria)),
                    "D20 alone makes the villager's film the brighter light (the case MuteFilm exists for)");
        var muted = film.MuteFilm(solteria, rule);
        var (h0, s0, _) = LookColor.FromHex(solteria).ToHsv();
        var (h1, s1, v1) = LookColor.FromHex(muted).ToHsv();
        var (_, sD20, vD20) = LookColor.FromHex(d20).ToHsv();
        _out.WriteLine($"film {solteria} (s {s0:0.000}) -> D20 {d20} (s {sD20:0.000}, v {vD20:0.000}) -> MuteFilm {muted} (s {s1:0.000}, v {v1:0.000}); " +
                       $"drawn light player {film.DrawnLuminance(LookColor.FromHex(solteria)):0.0000}, villager {film.DrawnLuminance(LookColor.FromHex(muted)):0.0000}");
        Assert.InRange(s1, sD20 - 0.02, Math.Min(sD20 + 0.02, rule.MaxSaturation));
        Assert.InRange(h1, h0 - 4, h0 + 4);
        Assert.True(v1 < vD20, "the value is lowered, never raised");
        Assert.True(film.DrawnLuminance(LookColor.FromHex(muted)) <= film.DrawnLuminance(LookColor.FromHex(solteria)));
        Assert.True(film.DrawnLuminance(LookColor.FromHex(muted)) > 0.8 * film.DrawnLuminance(LookColor.FromHex(solteria)),
                    "held at the player's light, not darkened past it");
        Assert.Equal("#808080", film.MuteFilm("#808080", rule));
        // The drawn colour is the shader head's arithmetic: a gain of 1 is the swatch, decoded.
        var plain = film with { Saturate = 1.0 };
        var (r, g, b) = plain.DrawnLinear(LookColor.FromHex("#FF8000"));
        Assert.Equal((1.0, 0.2158605, 0.0), (Math.Round(r, 7), Math.Round(g, 7), Math.Round(b, 7)));
    }

    /// <summary>FW3b's loader rules, each turned red by its own fixture (and the shipped file clean): a look fraction outside
    /// [0, 1]; a cavity colour without its share and a share without its colour; a grain period without its depth and a
    /// negative period; a malformed tint (a type error); the ground's strength, width and saturation out of range; the film
    /// row missing; a membrane fraction, glow, exponent or period out of range; an unknown membrane pattern word.</summary>
    [Fact]
    public void TheFw3bRulesSeeTheirFixtures()
    {
        static IReadOnlyList<string> NoticesOf(Action<System.Text.Json.Nodes.JsonObject> mutate)
        {
            var j = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
            mutate(j);
            return MaterialPaletteConfig.Parse(j.ToJsonString()).Notices;
        }
        void Red(string prefix, Action<System.Text.Json.Nodes.JsonObject> mutate)
            => Assert.Contains(NoticesOf(mutate), n => n.StartsWith(prefix, StringComparison.Ordinal));
        Assert.Empty(NoticesOf(_ => { }));
        Red("pbr.mail.cavityMix", j => j["pbr"]!["mail"]!["cavityMix"] = 1.2);
        Red("pbr.mail.grainContrast", j => j["pbr"]!["mail"]!["grainContrast"] = -0.1);
        Red("pbr.mail: cavity and cavityMix", j => j["pbr"]!["mail"]!.AsObject().Remove("cavity"));
        Red("pbr.wool: cavity and cavityMix", j => j["pbr"]!["wool"]!["cavityMix"] = 0.4);
        Red("pbr.mail: grainPeriod and grainContrast", j => j["pbr"]!["mail"]!.AsObject().Remove("grainContrast"));
        Red("pbr.mail.grainPeriod", j => j["pbr"]!["mail"]!["grainPeriod"] = -0.05);
        Red("groundReflection.strength", j => j["groundReflection"]!["strength"] = 1.5);
        Red("groundReflection.horizonSoft", j => j["groundReflection"]!["horizonSoft"] = 0.0);
        Red("groundReflection.roughWiden", j => j["groundReflection"]!["roughWiden"] = -1.0);
        Red("groundReflection.saturation", j => j["groundReflection"]!["saturation"] = 2.0);
        Red("membranes.energy: missing", j => j["membranes"] = new System.Text.Json.Nodes.JsonObject());
        Red("membranes.energy.alpha", j => j["membranes"]!["energy"]!["alpha"] = 1.4);
        Red("membranes.energy.edgeEmit", j => j["membranes"]!["energy"]!["edgeEmit"] = -1.0);
        Red("membranes.energy.edgePower", j => j["membranes"]!["energy"]!["edgePower"] = 0.0);
        Red("membranes.energy.patternPeriod", j => j["membranes"]!["energy"]!["patternPeriod"] = 0.0);
        Red("membranes.energy.pattern", j => j["membranes"]!["energy"]!["pattern"] = "stripes");
        // FW4w: the edge sheen's blend and exponent, the film's style levers.
        Red("groundReflection.edgeSheen", j => j["groundReflection"]!["edgeSheen"] = 1.5);
        Red("groundReflection.edgeSheenPower", j => j["groundReflection"]!["edgeSheenPower"] = 0.5);
        Red("membranes.energy.saturate", j => j["membranes"]!["energy"]!["saturate"] = -0.5);
        Red("membranes.energy.veinEmit", j => j["membranes"]!["energy"]!["veinEmit"] = -1.0);
        Red("membranes.energy.edgeWhite", j => j["membranes"]!["energy"]!["edgeWhite"] = 1.2);
        var badFloor = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        badFloor["groundReflection"]!["edgeSheenFloor"] = "moonlight";
        Assert.ThrowsAny<Exception>(() => MaterialPaletteConfig.Parse(badFloor.ToJsonString()));
        var badTint = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        badTint["pbr"]!["mail"]!["tint"] = "grey";
        Assert.ThrowsAny<Exception>(() => MaterialPaletteConfig.Parse(badTint.ToJsonString()));
        // Absent blocks read the built-in's (the file's posture), with no notice: a palette written before FW3b still loads.
        var old = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        old.Remove("groundReflection");
        old.Remove("membranes");
        var parsed = MaterialPaletteConfig.Parse(old.ToJsonString());
        Assert.Equal(MaterialPaletteConfig.BuiltIn.GroundReflection, parsed.GroundReflection);
        Assert.Equal(MaterialPaletteConfig.BuiltIn.Membranes[MaterialPaletteConfig.FilmRow], parsed.Membranes[MaterialPaletteConfig.FilmRow]);
    }
}
