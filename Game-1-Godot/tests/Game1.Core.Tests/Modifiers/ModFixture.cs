using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks.Modifiers;
using Xunit;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// The modifier stack's test world (FOLD_IN 3.4): a small design registry, a domain registry, three template trees
/// (a beast with a wolf and its dire permutation, a golem, a sword) and helpers that load a catalog from row texts.
/// Every number here is a fixture, never a shipped value: the stack is tested as a GRAMMAR, so a fixture can say
/// exactly what each rule must do. The shipped files are judged by ShippedStackTests.
/// </summary>
internal static class ModFixture
{
    private static VisualRows? _rows;

    /// <summary>The shipped visual-rows.json (its elements, aliases, classes and precedence are real inputs).</summary>
    public static VisualRows Rows
    {
        get
        {
            if (_rows is not null) return _rows;
            var root = ContentPaths.TryGetContentRoot();
            Assert.NotNull(root);
            var r = new VisualRows();
            r.Load(root!);
            Assert.True(r.Loaded);
            return _rows = r;
        }
    }

    public const string Designs = """
    {
      "metadata": { "purpose": "SYSTEM CONFIGURATION, test fixture" },
      "hosts": { "tip": "free end", "dorsal": "back line", "guard": "guard slot", "collar": "neck edge", "crown": "head top" },
      "domains": { "words": { "creature": "a beast", "person": "a body", "armor": "worn", "held": "in hand", "placed": "a fixture",
                              "vessel": "a flask", "stock": "a good", "effect": "an effect" },
                   "groups": { "item": ["armor", "held", "placed", "vessel", "stock"] } },
      "purposes": {
        "body": { "definition": "a body" },
        "horn": { "definition": "a horn", "interface": {
          "length": { "unit": "hostRadius", "kind": "shape", "meaning": "reach" },
          "tipSharpness": { "unit": "ratio", "kind": "shape", "meaning": "sharpness" },
          "curl": { "unit": "degrees", "kind": "shape", "meaning": "turn" } } },
        "mane": { "definition": "a mane", "interface": { "density": { "unit": "ratio", "kind": "detail", "meaning": "density" } } },
        "crest": { "definition": "a crest", "interface": { "tipSharpness": { "unit": "ratio", "kind": "shape", "meaning": "sharpness" } } },
        "accretion": { "definition": "growths", "fallback": "crystal.accretion", "interface": {
          "density": { "unit": "ratio", "kind": "detail", "meaning": "density" },
          "tipSharpness": { "unit": "ratio", "kind": "shape", "meaning": "sharpness" } } },
        "guard": { "definition": "a guard" },
        "ornament": { "definition": "decoration" }
      },
      "families": {
        "crystal.accretion": { "purpose": "accretion", "generator": "gen:clump", "owner": "shared", "version": 1, "read": "mid",
          "params": { "density": { "base": 1.0, "range": [0, 3], "unit": "ratio", "kind": "detail" },
                      "tipSharpness": { "base": 1.0, "range": [0.3, 3], "unit": "ratio", "kind": "shape" } },
          "implements": { "density": "density", "tipSharpness": "tipSharpness" },
          "consumes": { "hosts": ["dorsal", "guard", "tip", "collar"] } },
        "rime.tips": { "purpose": "accretion", "generator": "gen:tipBead", "owner": "shared", "version": 1, "read": "close",
          "params": { "density": { "base": 1.0, "range": [0, 3], "unit": "ratio", "kind": "detail" },
                      "tipSharpness": { "base": 0.6, "range": [0.2, 2], "unit": "ratio", "kind": "shape" } },
          "implements": { "density": "density", "tipSharpness": "tipSharpness" },
          "consumes": { "hosts": ["tip"] } },
        "horn.ram": { "purpose": "horn", "generator": "loft", "owner": ["golem"], "version": 1, "read": "far",
          "params": { "length": { "base": 1.10, "range": [0.30, 2.20], "soft": [0.60, 1.60], "unit": "hostRadius", "kind": "shape" },
                      "curl": { "base": 300, "range": [0, 540], "unit": "degrees", "kind": "shape" },
                      "taper": { "base": 0.18, "range": [0.05, 0.60], "unit": "ratio", "kind": "shape" },
                      "ridges": { "base": 6, "range": [0, 14], "unit": "count", "kind": "detail" },
                      "seat": { "range": [0, 90], "unit": "degrees", "kind": "shape", "perTemplate": true } },
          "implements": { "length": "length", "curl": "curl", "tipSharpness": { "param": "taper", "invert": true } } },
        "horn.swept": { "purpose": "horn", "generator": "loft", "owner": ["wolf"], "version": 1, "read": "far",
          "params": { "length": { "base": 0.8, "range": [0.2, 2.0], "unit": "hostRadius", "kind": "shape" },
                      "tipSharpness": { "base": 1.0, "range": [0.3, 3.0], "unit": "ratio", "kind": "shape" },
                      "curl": { "base": 40, "range": [0, 360], "unit": "degrees", "kind": "shape" } },
          "implements": { "length": "length", "tipSharpness": "tipSharpness", "curl": "curl" } },
        "mane.wolf": { "purpose": "mane", "generator": "gen:strand", "owner": ["wolf"], "version": 1, "read": "far",
          "params": { "density": { "base": 1.0, "range": [0, 4], "unit": "ratio", "kind": "detail" },
                      "strands": { "base": 13, "range": [0, 40], "unit": "count", "kind": "detail", "scalesWithPresence": true },
                      "girth": { "base": 1.0, "range": [0.5, 2], "unit": "ratio", "kind": "bulk" } },
          "implements": { "density": "density" } },
        "guard.bar": { "purpose": "guard", "generator": "gen:bar", "owner": ["sword"], "version": 1, "read": "far",
          "params": { "span": { "base": 1.0, "range": [0.5, 2], "unit": "slotBox", "kind": "shape" } } },
        "guard.quillon": { "purpose": "guard", "generator": "gen:quillon", "owner": ["sword"], "version": 1, "read": "far",
          "params": { "span": { "base": 1.2, "range": [0.5, 2], "unit": "slotBox", "kind": "shape" } } },
        "glint.edge": { "purpose": "ornament", "generator": "gen:glint", "owner": "shared", "version": 1, "read": "close",
          "params": { "strength": { "base": 0.5, "range": [0, 1], "unit": "ratio", "kind": "flair" } } }
      }
    }
    """;

    public const string Settings = """
      "towardMax": 0.75, "riderFactor": 0.6, "inheritBase": true,
      "bounds": { "villager.saturation": { "scope": "role", "value": 0.45 } },
      "grades": { "law": "qualityFirst", "steps": 4,
                  "quality": { "Normal": 0, "Fine": 1, "Superior": 2, "Masterwork": 3, "Legendary": 4 },
                  "rarity": { "common": 0, "uncommon": 1, "rare": 2, "epic": 3, "legendary": 4 },
                  "aliases": { "mythical": "legendary" } },
      "descriptors": { "words": { "studded": { "handle": "studs" } }, "physique": ["broad"], "ignored": ["aggressive"] },
    """;

    public static Registries Registries()
    {
        var r = new Registries();
        foreach (var x in new[] { "Head", "Torso", "Tail" }) r.Roles.Add(x);
        foreach (var x in new[] { "body", "glow", "mane", "under" }) r.Swatches.Add(x);
        r.Params["girth"] = ParamKind.Bulk;
        r.Params["stature"] = ParamKind.HitBearing;
        r.Params["emission"] = ParamKind.Emission;
        r.Params["droop"] = ParamKind.Pose;
        return r;
    }

    /// <summary>A catalog from the fixture designs and the given rows (one visual-modifiers.json whose rows object
    /// is <paramref name="rows"/>, plus any extra files).</summary>
    public static ModifierCatalog Catalog(string rows, params ModifierSource[] extra)
    {
        var main = new ModifierSource("Definitions.JSON/visual-modifiers.json", "{" + Settings + "\"rows\": {" + rows + "} }");
        return ModifierCatalog.Parse(Designs, new[] { main }.Concat(extra), Rows, Registries());
    }

    /// <summary>A catalog that must load clean.</summary>
    public static ModifierCatalog Clean(string rows, params ModifierSource[] extra)
    {
        var c = Catalog(rows, extra);
        Assert.True(c.Errors.Count == 0, "unexpected load errors:\n" + string.Join("\n", c.Errors));
        return c;
    }

    /// <summary>The one load error a refused fixture must produce, for the given row or subject.</summary>
    public static LoadError Refused(ModifierCatalog c, string subject)
    {
        var e = c.Errors.Where(x => x.Subject == subject).ToList();
        Assert.True(e.Count == 1, $"expected one load error for '{subject}', got:\n" + string.Join("\n", c.Errors));
        Assert.False(c.Rows.ContainsKey(subject), $"refused row '{subject}' was kept");
        return e[0];
    }

    // ---------------------------------------------------------------------------------------------------------
    // Templates.
    // ---------------------------------------------------------------------------------------------------------

    public static SwatchDecl Swatch(string hex, bool neutral = false, bool emissive = false, params string[] stages) =>
        new(Convert.ToInt32(hex.Substring(1, 2), 16) / 255.0, Convert.ToInt32(hex.Substring(3, 2), 16) / 255.0,
            Convert.ToInt32(hex.Substring(5, 2), 16) / 255.0, neutral || emissive, emissive,
            stages.Length == 0 ? new[] { "material", "element", "word", "role", "seed" } : stages);

    public static Dictionary<string, TemplateDecl> Templates()
    {
        var t = new Dictionary<string, TemplateDecl>(StringComparer.Ordinal)
        {
            ["beast"] = new TemplateDecl
            {
                Id = "beast",
                Hosts = new[] { "dorsal", "collar", "crown", "tip" },
                Components = new[]
                {
                    new ComponentDecl
                    {
                        Name = "torso", Role = "Torso", Purpose = "body",
                        Params = new Dictionary<string, ParamDecl>
                        {
                            ["girth"] = new() { Name = "girth", Base = 1.0, Lo = 0.5, Hi = 2.0, Unit = ParamUnit.Ratio, Kind = ParamKind.Bulk },
                            ["stature"] = new() { Name = "stature", Base = 1.0, Lo = 0.5, Hi = 2.0, Unit = ParamUnit.Ratio, Kind = ParamKind.HitBearing },
                            ["emission"] = new() { Name = "emission", Base = 0.0, Lo = 0, Hi = 1, Unit = ParamUnit.Ratio, Kind = ParamKind.Emission },
                            ["droop"] = new() { Name = "droop", Base = 0.0, Lo = -1, Hi = 1, Unit = ParamUnit.Ratio, Kind = ParamKind.Pose },
                        },
                    },
                    new ComponentDecl { Name = "coat", Swatch = "body", SwatchClass = "saturated", Colour = Swatch("#8a5a3c") },
                    new ComponentDecl { Name = "belly", Swatch = "under", SwatchClass = "neutral", Colour = Swatch("#8c8a88", neutral: true) },
                    new ComponentDecl { Name = "eyes", Swatch = "glow", SwatchClass = "emissive", Colour = Swatch("#ffcc66", emissive: true) },
                },
            },
            ["wolf"] = new TemplateDecl
            {
                Id = "wolf", Parent = "beast",
                Components = new[]
                {
                    new ComponentDecl { Name = "mane", Design = "mane.wolf", Hosts = new[] { "collar" } },
                    new ComponentDecl { Name = "horn", Design = "horn.swept", BasePresence = 0, Role = "Head" },
                },
            },
            ["wolf.dire"] = new TemplateDecl { Id = "wolf.dire", Parent = "wolf", IsPermutation = true },
            ["golem"] = new TemplateDecl
            {
                Id = "golem",
                Hosts = new[] { "dorsal", "crown" },
                Components = new[] { new ComponentDecl { Name = "horn", Design = "horn.ram", Role = "Head" } },
                Supplies = new[] { new BaseSupply("horn", "seat", 35) },
            },
            ["sword"] = new TemplateDecl
            {
                Id = "sword",
                Hosts = new[] { "guard", "tip" },
                Groups = new Dictionary<string, bool> { ["guardSlot"] = true },
                Components = new[]
                {
                    new ComponentDecl { Name = "bar", Design = "guard.bar", Exclusive = "guardSlot", Slot = "guard" },
                    new ComponentDecl { Name = "quillon", Design = "guard.quillon", Exclusive = "guardSlot", BasePresence = 0, Slot = "guard", Rung = true },
                    new ComponentDecl { Name = "glint", Design = "glint.edge", BasePresence = 0 },
                },
            },
        };
        return t;
    }

    public static ComponentSet Set(ModifierCatalog c, string template, string? permutation = null)
    {
        var (set, errors) = ComponentSet.Build(template, permutation, Templates(), c);
        Assert.True(errors.Count == 0, "template errors:\n" + string.Join("\n", errors));
        return set;
    }

    public static EntityFacts Facts(string domain = "creature", string? category = "beast", string? species = "wolf",
        int? tier = 1, string[]? tags = null, string seedKey = "fixture_wolf", Func<EntityFacts, EntityFacts>? with = null)
    {
        var f = new EntityFacts
        {
            Domain = domain, Category = category, Species = species,
            Ancestry = species == "wolf" ? new[] { "beast" } : Array.Empty<string>(),
            Tier = tier,
            Elements = Rows.ResolveSet(tags ?? Array.Empty<string>(), 0.6, 0.15),
            Tokens = (tags ?? Array.Empty<string>()).Select(t => new TokenClass(t, null, null)).ToList(),
            SeedKey = seedKey,
        };
        return with is null ? f : with(f);
    }

    public static Resolution Resolve(ModifierCatalog c, string template, EntityFacts f, string? permutation = null) =>
        Stack.Resolve(f, Set(c, template, permutation), c);

    public static double Value(Resolution r, string comp, string param)
    {
        var c = r[comp];
        Assert.NotNull(c);
        Assert.True(c!.Values.TryGetValue(param, out var v), $"{comp}.{param} was not resolved");
        return v;
    }
}
