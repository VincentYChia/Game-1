using System.Text.Json.Nodes;
using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// Every load error of VISUAL_ASSET_SYSTEM.md 4.8, one fixture each (FOLD_IN 3.4 ValidationTests). Each fixture sits
/// beside a GOOD row, and the good row must still load: a refused row refuses only itself, a refused family only
/// itself, never the grammar. Red on: a grammar-wide refusal.
/// </summary>
public class ValidationTests
{
    private const string Good = """ "good": { "when": { "category": "beast" }, "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.1 } ] } """;

    private static string E(string effect, string when = """{ "category": "beast" }""") =>
        $$""" "bad": { "when": {{when}}, "effects": [ {{effect}} ] } """;

    private static void RefusedAlone(string badRow, string expect)
    {
        var c = Catalog(badRow + "," + Good);
        Assert.Contains(expect, Refused(c, "bad").Message);
        Assert.True(c.Rows.ContainsKey("good"), "the good row was refused with the bad one:\n" + string.Join("\n", c.Errors));
        Assert.Single(c.Errors);
    }

    private const string Mane = """ "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density" """;

    [Theory]
    [InlineData("\"set\": 2", "sets a value")]
    [InlineData("\"replace\": 2", "sets a value")]
    [InlineData("\"add\": 1, \"mul\": 2", "operations")]
    [InlineData("\"value\": 2", "sets a value")]
    public void AnOperationOtherThanTheFiveIsRefused(string op, string expect) =>
        RefusedAlone(E("{" + Mane + ", " + op + "}"), expect);

    [Fact]
    public void ATowardAtALiteralOrWithAWeightOfOneIsRefused()
    {
        RefusedAlone(E("{" + Mane + """, "toward": 0.5 }"""), "literal");
        RefusedAlone(E("{" + Mane + """, "toward": { "to": 2.0, "f": 0.5 } }"""), "literal");
        RefusedAlone(E("{" + Mane + """, "toward": { "to": "base", "f": 1.0 } }"""), "reaches 1");
    }

    [Fact]
    public void ABoundThatIsNeitherAReferenceNorADeclaredBoundIsRefused()
    {
        RefusedAlone(E("{" + Mane + """, "floor": 0.5 }"""), "neither a reference nor a scope's declared bound");
        RefusedAlone(E("{" + Mane + """, "cap": { "bound": "nowhere" } }"""), "not a declared bound");
        // A declared bound of another scope: villager.saturation belongs to role, this row is a category row.
        RefusedAlone(E("""{ "layer": "L3", "select": { "swatch": "body" }, "param": "saturation", "stage": "role", "cap": { "bound": "villager.saturation" } }"""),
                     "belongs to the role scope");
    }

    [Fact]
    public void ANegativeOrAZeroMultiplierOnANonPresenceParameterIsRefused()
    {
        RefusedAlone(E("{" + Mane + """, "mul": -1 }"""), "negative multiplier");
        RefusedAlone(E("{" + Mane + """, "mul": 0 }"""), "0 multiplier");
    }

    [Fact]
    public void AnUnknownSelectorKeyOrAValueThatNamesNothingIsRefused()
    {
        RefusedAlone(E("""{ "layer": "L1", "select": { "bodypart": "Head" }, "param": "density", "add": 1 }"""), "unknown selector key");
        RefusedAlone(E("""{ "layer": "L1", "select": { "design": "mane.wolff" }, "param": "density", "add": 1 }"""), "names nothing");
        RefusedAlone(E("""{ "layer": "L1", "select": { "host": "tail-tip" }, "param": "density", "add": 1 }"""), "names nothing");
        RefusedAlone(E("""{ "layer": "L1", "select": { "role": "Wing" }, "param": "girth", "add": 1 }"""), "names nothing");
        // An ID key outside a migration row (R8).
        RefusedAlone(E("""{ "layer": "L1", "select": { "part": "horn.L" }, "param": "density", "add": 1 }"""), "by ID");
    }

    [Fact]
    public void AnUndeclaredParameterOrANonInterfaceParameterIsRefused()
    {
        RefusedAlone(E("""{ "layer": "L1", "select": { "design": "mane.wolf" }, "param": "sheen", "add": 1 }"""), "not a parameter of design");
        RefusedAlone(E("""{ "layer": "L1", "select": { "purpose": "horn" }, "param": "taper", "mul": 1.1 }"""), "not an interface parameter");
        RefusedAlone(E("""{ "layer": "L1", "select": { "role": "Head" }, "param": "sheen", "add": 1 }"""), "declared by no family");
    }

    [Fact]
    public void AWhenWithAnUnknownKeyAnElementOutsideTheRowsAnUnknownLawOrADuplicateIdIsRefused()
    {
        RefusedAlone(E("{" + Mane + """, "add": 1 }""", """{ "mood": "grim" }"""), "unknown fact key");
        RefusedAlone(E("{" + Mane + """, "add": 1 }""", """{ "element": "plasma" }"""), "does not resolve through visual-rows.json");
        RefusedAlone(""" "bad": { "strength": "half", "effects": [ {""" + Mane + """, "add": 1 } ] } """, "unknown strength law");
        RefusedAlone(""" "bad": { "strength": "tierDelta", "effects": [ {""" + Mane + """, "add": 1 } ] } """, "migration rows");
        // A duplicate ID inside one file refuses the duplicate only; across files too.
        var dup = Catalog(Good + "," + Good.Replace("0.1", "0.2"));
        Assert.Single(dup.Errors);
        Assert.Contains("duplicate row ID", dup.Errors[0].Message);
        Assert.Equal(0.1, dup.Rows["good"].Effects[0].Amount);
        var cross = Catalog(Good, new ModifierSource("Definitions.JSON/visual-modifiers-elements.json", "{ \"rows\": {" + Good + "} }"));
        Assert.Single(cross.Errors);
    }

    [Fact]
    public void ABaseSuppliedByAnythingButItsOwnerIsRefused()
    {
        var c = Clean(Good);
        var t = Templates();
        // A permutation supplying a base.
        t["golem.elder"] = new TemplateDecl { Id = "golem.elder", Parent = "golem", IsPermutation = true, Supplies = new[] { new BaseSupply("horn", "seat", 40) } };
        var (_, e1) = ComponentSet.Build("golem", "golem.elder", t, c);
        Assert.Contains(e1, e => e.Message.Contains("a base supplied by a permutation"));
        // A derived template supplying a non-perTemplate parameter of a family.
        t["golem.big"] = new TemplateDecl { Id = "golem.big", Parent = "golem", Supplies = new[] { new BaseSupply("horn", "length", 1.5) } };
        var (set2, e2) = ComponentSet.Build("golem.big", null, t, c);
        Assert.Contains(e2, e => e.Message.Contains("anything but its owner"));
        Assert.Equal(1.10, Stack.Resolve(Facts(species: "golem.big"), set2, c)["horn"]!.Values["length"]); // the family's base stands
        // A perTemplate base supplied twice in one chain.
        t["golem.twice"] = new TemplateDecl { Id = "golem.twice", Parent = "golem", Supplies = new[] { new BaseSupply("horn", "seat", 50) } };
        var (_, e3) = ComponentSet.Build("golem.twice", null, t, c);
        Assert.Contains(e3, e => e.Message.Contains("supplied twice"));
        // A derived template carrying skeleton bases (only the root owns them), and a plan unit there.
        t["wolf.giant"] = new TemplateDecl { Id = "wolf.giant", Parent = "wolf", Components = new[] { new ComponentDecl { Name = "spine",
            Params = new Dictionary<string, ParamDecl> { ["len"] = new() { Name = "len", Base = 2, Lo = 0, Hi = 9, Unit = ParamUnit.Plan, Kind = ParamKind.HitBearing } } } } };
        var (_, e4) = ComponentSet.Build("wolf.giant", null, t, c);
        Assert.Contains(e4, e => e.Message.Contains("derived template"));
        // A ROOT that gives a family component a handle named like the family's own parameter: the template's 2.0
        // would become horn.length's base, a second base the family does not own. Refused, so the family's 1.10
        // can never be shadowed; a handle on a meaning-only component under its purpose's interface name likewise.
        // The beast's torso handles (no design, purpose body) stay legal beside them.
        var t2 = Templates();
        t2["golem"] = t2["golem"] with
        {
            Components = new[]
            {
                new ComponentDecl { Name = "horn", Design = "horn.ram",
                    Params = new Dictionary<string, ParamDecl> { ["length"] = new() { Name = "length", Base = 2.0, Lo = 0.3, Hi = 2.2, Unit = ParamUnit.HostRadius, Kind = ParamKind.Shape } } },
                new ComponentDecl { Name = "nub", Purpose = "horn",
                    Params = new Dictionary<string, ParamDecl> { ["curl"] = new() { Name = "curl", Base = 90, Lo = 0, Hi = 360, Unit = ParamUnit.Degrees, Kind = ParamKind.Shape } } },
            },
        };
        var (setR, eR) = ComponentSet.Build("golem", null, t2, c);
        Assert.Contains(eR, e => e.Subject == "golem.horn" && e.Message.Contains("a base supplied by anything but its owner"));
        Assert.Contains(eR, e => e.Subject == "golem.nub" && e.Message.Contains("interface parameter of its purpose 'horn'"));
        Assert.Empty(setR.Declared);
        Assert.Empty(ComponentSet.Build("beast", null, t, c).Errors);
        // A perTemplate parameter never supplied refuses that component only.
        t["golem.bare"] = new TemplateDecl { Id = "golem.bare", Parent = "golem", Components = new[] { new ComponentDecl { Name = "horn2", Design = "horn.ram" }, new ComponentDecl { Name = "x", Purpose = "body" } } };
        var (set5, e5) = ComponentSet.Build("golem.bare", null, t, c);
        Assert.Contains(e5, e => e.Subject == "golem.bare.horn2" && e.Message.Contains("never supplied"));
        Assert.Equal(new[] { "horn", "x" }, set5.Declared.Select(d => d.Name));
    }

    [Fact]
    public void ACycleInTemplateInheritanceIsRefused()
    {
        var c = Clean(Good);
        var t = Templates();
        t["a"] = new TemplateDecl { Id = "a", Parent = "b" };
        t["b"] = new TemplateDecl { Id = "b", Parent = "a" };
        var (set, e) = ComponentSet.Build("a", null, t, c);
        Assert.Contains(e, x => x.Message.Contains("cycles"));
        Assert.Empty(set.Declared);
        // And in the registry the domains hand over, as a catalog load error.
        var reg = Registries();
        reg.Templates["a"] = "b"; reg.Templates["b"] = "a"; reg.Templates["wolf"] = "beast"; reg.Templates["beast"] = null;
        var cat = ModifierCatalog.Parse(Designs, Array.Empty<ModifierSource>(), Rows, reg);
        Assert.Equal(2, cat.Errors.Count(x => x.Message.Contains("cycles")));
    }

    [Fact]
    public void AFamilyUsedByATemplateThatIsNotItsOwnerIsRefused()
    {
        var c = Clean(Good);
        var t = Templates();
        t["thief"] = new TemplateDecl { Id = "thief", Components = new[] { new ComponentDecl { Name = "horn", Design = "horn.swept" }, new ComponentDecl { Name = "acc", Design = "crystal.accretion" } } };
        var (set, e) = ComponentSet.Build("thief", null, t, c);
        Assert.Contains(e, x => x.Message.Contains("whose owners (wolf)"));
        Assert.Equal(new[] { "acc" }, set.Declared.Select(d => d.Name)); // shared families admit everyone
        // A named owner admits its descendants: the dire wolf's chain includes wolf.
        Assert.Contains(Set(c, "wolf", "wolf.dire").Declared, d => d.Design == "horn.swept");
    }

    [Fact]
    public void AFamilyWithAPlanUnitAVersionWithoutMigrationOrAnUnmappedInterfaceIsRefusedAlone()
    {
        var designs = JsonNode.Parse(Designs)!.AsObject();
        var fams = designs["families"]!.AsObject();
        fams["horn.plan"] = JsonNode.Parse("""
            { "purpose": "horn", "owner": ["wolf"], "params": { "length": { "base": 1, "range": [0, 2], "unit": "plan", "kind": "shape" },
            "tipSharpness": { "base": 1, "range": [0, 2], "unit": "ratio", "kind": "shape" }, "curl": { "base": 1, "range": [0, 2], "unit": "degrees", "kind": "shape" } },
            "implements": { "length": "length", "tipSharpness": "tipSharpness", "curl": "curl" } }
            """);
        fams["horn.v2"] = JsonNode.Parse("""
            { "purpose": "horn", "owner": ["wolf"], "version": 2, "params": { "reach": { "base": 1, "range": [0, 2], "unit": "hostRadius", "kind": "shape" },
            "tipSharpness": { "base": 1, "range": [0, 2], "unit": "ratio", "kind": "shape" }, "curl": { "base": 1, "range": [0, 2], "unit": "degrees", "kind": "shape" } },
            "implements": { "length": "reach", "tipSharpness": "tipSharpness", "curl": "curl" } }
            """);
        fams["horn.half"] = JsonNode.Parse("""
            { "purpose": "horn", "owner": ["wolf"], "params": { "length": { "base": 1, "range": [0, 2], "unit": "hostRadius", "kind": "shape" } },
            "implements": { "length": "length" } }
            """);
        var c = ModifierCatalog.Parse(designs.ToJsonString(), Array.Empty<ModifierSource>(), Rows, Registries());
        Assert.Contains(c.Errors, e => e.Subject == "families.horn.plan" && e.Message.Contains("plan units"));
        Assert.Contains(c.Errors, e => e.Subject == "families.horn.v2" && e.Message.Contains("no migration from version 1"));
        Assert.Contains(c.Errors, e => e.Subject == "families.horn.half" && e.Message.Contains("unmapped"));
        Assert.Equal(3, c.Errors.Count);
        Assert.True(c.Families.ContainsKey("horn.ram") && c.Families.ContainsKey("horn.swept"));
    }

    [Fact]
    public void AMigrationRowLoadsOnlyFromTheTestFixtures()
    {
        const string mig = """
            { "rows": { "mig.tier": { "migration": true, "strength": "tierDelta", "when": { "tier": { "gte": 1 } }, "effects": [
            { "layer": "L1", "select": { "design": "mane.wolf", "part": "mane.L" }, "param": "girth", "mul": 1.05 } ] } } }
            """;
        var shipped = Catalog(Good, new ModifierSource("C:/game/Game-1-modular/Definitions.JSON/visual-modifiers-creatures.json", mig));
        Assert.Contains("outside the test fixtures", Refused(shipped, "mig.tier").Message);
        var fixture = Catalog(Good, new ModifierSource("C:/game/Game-1-Godot/tests/Game1.Core.Tests/fixtures/equivalent/visual-modifiers-creatures.json", mig));
        Assert.Empty(fixture.Errors);
        Assert.True(fixture.Rows["mig.tier"].Migration);
        // Its tierDelta law reads the signed delta; its ID selector reaches the part; tier on bulk is allowed to it.
        var t = Templates();
        t["wolf"] = t["wolf"] with { Components = t["wolf"].Components.Select(x => x.Name == "mane" ? x with { Ids = new[] { "mane.L" } } : x).ToList() };
        var (set, _) = ComponentSet.Build("wolf", null, t, fixture);
        var r = Stack.Resolve(Facts(tier: 3, with: f => f with { TierDelta = 2 }), set, fixture);
        Assert.Equal(1.05 * 1.05, r["mane"]!.Values["girth"], 12);
    }

    [Fact]
    public void ADuplicateKeyRefusesOnlyTheRowOrFamilyThatHoldsIt()
    {
        // .NET 8's JsonNode accepts a duplicate key and throws on the first read; the loader must refuse the one row
        // or family, never throw out and never take the file down with it.
        var c = Catalog(""" "bad": { "when": { "category": "beast" }, "when": { "category": "insect" }, "effects": [ {""" + Mane + """, "add": 1 } ] }, """ + Good);
        Assert.Contains("does not parse", Refused(c, "bad").Message);
        Assert.True(c.Rows.ContainsKey("good"));
        var designs = Designs.Replace("\"rime.tips\": {", "\"rime.tips\": { \"read\": \"far\",")
                             .Replace("\"guard.bar\": {", "\"guard.quillon\": { \"purpose\": \"guard\", \"owner\": \"shared\" }, \"guard.bar\": {");
        var d = ModifierCatalog.Parse(designs, Array.Empty<ModifierSource>(), Rows, Registries());
        Assert.Contains(d.Errors, e => e.Subject == "families.rime.tips" && e.Message.Contains("does not parse"));
        Assert.Contains(d.Errors, e => e.Subject == "families.guard.quillon" && e.Message.Contains("duplicate key"));
        Assert.Equal(2, d.Errors.Count);
        Assert.True(d.Families.ContainsKey("crystal.accretion") && d.Families.ContainsKey("guard.quillon"));
        Assert.Equal("shared", d.Families["guard.quillon"].Owners[0]); // the first one stands
        // A domain loader's lazily parsed family with a hidden duplicate key is refused alone too.
        var reg = Registries();
        reg.Families.Add(("creature-bodies.json", "horn.dup", JsonNode.Parse("""{ "purpose": "horn", "purpose": "crest" }""")!));
        var r = ModifierCatalog.Parse(Designs, Array.Empty<ModifierSource>(), Rows, reg);
        Assert.Contains(r.Errors, e => e.Subject == "families.horn.dup" && e.Message.Contains("does not parse"));
        Assert.Single(r.Errors);
    }

    [Fact]
    public void SettingsLiveInOneFile()
    {
        var c = Catalog(Good, new ModifierSource("Definitions.JSON/visual-modifiers-elements.json", """{ "towardMax": 0.5, "rows": {} }"""));
        Assert.Contains(c.Errors, e => e.Subject == "towardMax" && e.Message.Contains("one copy of every number"));
        Assert.Equal(0.75, c.TowardMax);
        // inheritBase is declared, never assumed: a settings file without it is told so (and inheritance stays off).
        var bare = ModifierCatalog.Parse(Designs, new[] { new ModifierSource("Definitions.JSON/visual-modifiers.json",
            "{" + Settings.Replace("\"inheritBase\": true,", "") + "\"rows\": {" + Good + "} }") }, Rows, Registries());
        Assert.Contains(bare.Errors, e => e.Subject == "inheritBase");
        Assert.False(bare.InheritBase);
        Assert.True(bare.Rows.ContainsKey("good"));
    }

    [Fact]
    public void ASpeciesPairAimedOnlyByPurposeAsksToBeGeneralised()
    {
        // VAS 4.5 item 2: "wolf x frost" densifying manes reaches every maned beast if written as category x element.
        // A review notice, never a refusal; a species row aimed at its own design, or a category pair, raises none.
        var c = Clean("""
            "wolf.frost.mane": { "when": { "species": "wolf", "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L1", "select": { "purpose": "mane" }, "param": "density", "add": 0.2 } ] },
            "wolf.frost.own": { "when": { "species": "wolf", "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.2 } ] },
            "beast.frost.mane": { "when": { "category": "beast", "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L1", "select": { "purpose": "mane" }, "param": "density", "add": 0.2 } ] }
            """);
        var asks = Assert.Single(c.Notices, n => n.StartsWith("generalise this row?"));
        Assert.Contains("'wolf.frost.mane'", asks);
        Assert.Equal(3, c.Rows.Count);
    }

    [Fact]
    public void AScaledHueReferenceIsRefused()
    {
        // A hue is an angle: "half the element's hue" names no colour, so a scale there is refused rather than read
        // and ignored. Saturation and value scale.
        var c = Catalog("""
            "bad": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L3", "select": { "swatchClass": "saturated" }, "param": "hue", "stage": "element", "toward": { "to": "element.hue", "f": 0.5, "scale": 0.1 } } ] },
            "ok": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L3", "select": { "swatchClass": "saturated" }, "param": "saturation", "stage": "element", "floor": { "to": "element.saturation", "scale": 0.5 } } ] }
            """ + "," + Good);
        Assert.Contains("takes no scale", Refused(c, "bad").Message);
        Assert.True(c.Rows.ContainsKey("ok") && c.Rows.ContainsKey("good"));
    }
}
