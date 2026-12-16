using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// IT9d (PLAN row IT9d), the lab drill: a frost turret T3, the composer's half (the builder's half is
/// <c>Game1.Visual.Tests.DeviceDrillBuildTests</c>). The row's done-when: "it is rows only (one class row plus the item's
/// tags), with a fixed footprint across tiers and a frost film from the element row". No frost turret ships, so the drill
/// item is a SYNTHETIC record with the game's own field names (<see cref="FrostTurretJson"/>, written like the shipped
/// fire_arrow_turret), and every word it carries is already in the tag library: frost a damage_type, chill a
/// status_debuff, turret and device context words. The look reads only its fields (PLAN_DELTA section 3): the class from
/// its type (or the first class word among its metadata.tags), the form from its subtype, the tier, and the element from
/// effectTags and metadata.tags through the stack's element rows. Its id is the seed key alone.
///
/// The text gates, each with a threshold fixed in checkpoints/people/S2.IT9d/PROGRESS.md before it was measured:
/// <list type="bullet">
/// <item>D1 <see cref="TheFrostTurretComposesFromItsFieldsAlone"/>: class turret by type, form projectile by subtype, T1-T4
///   composed with 0 notices, the grammar lint and the refused-forms list empty, and exactly the one no-recipe notice;</item>
/// <item>D3 <see cref="TheOutlineIsOneAtEveryTier"/>: the outline kinds (base, housing, head, feed, emitter) equal at every
///   tier and every part's slot one of the class's boxes, which no tier reads (the geometric containment of the built
///   mesh in the footprint is the Visual D3 bounds gate's);</item>
/// <item>D4 <see cref="TierIsFinishOnTheTurret"/>: the rim rung arrives in order (none, band, studded, gilt) and every slab
///   is crisper at T4 than at T1; the checks are red on the same compositions out of order;</item>
/// <item>D5 <see cref="TheFrostFilmComesFromTheElementRow"/>: the shipped stack over the composed T3 turret's own colour
///   roles gives the hard roles film strength 0.25 leaned toward frost and roughness x0.85, and turns the emitter toward
///   frost; the same record with no frost word moves no film.</item>
/// </list>
/// D2 (rows only: no shipped .cs changed) is the sandbox's file list, recorded in the checkpoint; D6 is the builder's.
/// </summary>
public sealed class DeviceDrillTests(ITestOutputHelper output)
{
    /// <summary>The drill item: a frost bolt thrower at T3, the fields a crafted engineering device carries.</summary>
    public const string FrostTurretJson = """
        {
          "metadata": { "narrative": "never read", "tags": ["device", "turret", "frost", "elemental"] },
          "itemId": "fixture_frost_turret", "name": "Fixture Frost Turret",
          "category": "device", "type": "turret", "subtype": "projectile",
          "tier": 3, "rarity": "rare",
          "effectTags": ["frost", "piercing", "single", "chill"],
          "effectParams": { "baseDamage": 55, "range": 8.0 },
          "flags": { "stackable": true, "placeable": true, "repairable": false }
        }
        """;

    /// <summary>The placed device chassis (weapon-models.json chassis.device), named once by the shared kit.</summary>
    public const string Chassis = HeldKit.DeviceChassis;

    /// <summary>The outline slots: what a device IS, the same at every tier.</summary>
    public static readonly string[] OutlineSlots = ["base", "housing", "head", "feed", "emitter"];

    /// <summary>The rim rung of the chassis ladder, T1 to T4 (null: no rim).</summary>
    public static readonly string?[] RimRung = [null, "band", "studded", "gilt"];

    private static JsonObject Item(string json = FrostTurretJson) => JsonNode.Parse(json)!.AsObject();

    private static IEnumerable<string> Words(JsonNode? n)
        => n is JsonArray a ? a.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).OfType<string>() : [];

    /// <summary>
    /// The lab's route from the record's fields to a device class: its <c>type</c> word when that names a class of the
    /// device chassis, else the first of its <c>metadata.tags</c> that does; the field that chose it is returned. This is
    /// the lab's stand-in for the placement consumer's route (PLAN 4, "Devices in the world", when gameplay places
    /// devices); it reads the same fields in the same order as the item route table (PLAN_DELTA section 3), never the id.
    /// </summary>
    internal static (string? Class, string Chose) ClassOf(JsonObject item, WeaponPartsConfig parts)
    {
        var type = (string?)item["type"] ?? "";
        if (parts.ClassOf(type) is { Chassis: Chassis }) return (type, "type " + type);
        foreach (var tag in Words(item["metadata"]?["tags"]))
            if (parts.ClassOf(tag) is { Chassis: Chassis }) return (tag, "tag " + tag);
        return (null, $"no device class for type '{type}' or tags [{string.Join(", ", Words(item["metadata"]?["tags"]))}]");
    }

    /// <summary>The record's held key at <paramref name="tier"/> (the record's own tier when null) and the look's notices:
    /// the class by <see cref="ClassOf"/>, the form by the subtype word (else the class's standard form, one notice), and
    /// the material from the recipe join (else the tier default, one notice, as StationLooks and GearLook say it).</summary>
    internal static (HeldKey? Key, string Chose, List<string> Notices) KeyOf(JsonObject item, WeaponModelsCatalog weapons, int? tier = null)
    {
        var notices = new List<string>();
        var id = (string?)item["itemId"] ?? "";
        var parts = weapons.Parts!;
        var (cls, chose) = ClassOf(item, parts);
        if (cls is null)
        {
            notices.Add($"[looks] {id}: {chose}; drawn as the marked placeholder");
            return (null, chose, notices);
        }
        var row = parts.ClassOf(cls)!;
        var subtype = (string?)item["subtype"] ?? "";
        var form = parts.FormOf(cls, subtype);
        if (form is null) notices.Add($"[looks] {id}: subtype '{subtype}' has no form row of class {cls}; composed as its standard form '{row.Standard}'");
        var t = Math.Clamp(tier ?? (int)item["tier"]!.GetValue<double>(), GearGrammar.MinTier, GearGrammar.MaxTier);
        string material;
        if (LookTestKit.Shipped.Value.MaterialHints.TryGetValue(id, out var hint)) material = hint;
        else
        {
            var (step, fallback, swatch) = RecipeMaterials.TierDefault(RecipeMaterialsConfig.BuiltIn, HeldKit.Palette, t);
            notices.Add(string.Create(CultureInfo.InvariantCulture,
                $"[looks] {id} has no recipe (or none of its inputs takes a colour role); drawn in its tier {step} default material '{fallback}'"));
            material = swatch;
        }
        return (new HeldKey(cls, form?.Id ?? row.Standard, HeldGrammar.GripSpanOne, t, "", "", material, 0, false), chose, notices);
    }

    private static HeldSpec[] Tiers(HeldKey k) => Enumerable.Range(1, 4).Select(t => HeldKit.Compose(k with { Tier = t })).ToArray();

    // ---- D1 ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheFrostTurretComposesFromItsFieldsAlone()
    {
        var w = HeldKit.Weapons.Value;
        Assert.True(w.GrammarAvailable, w.GrammarWarning);
        var problems = new List<string>();
        var lint = HeldGrammar.LintGrammar(w);
        problems.AddRange(lint);
        problems.AddRange(HeldGrammar.FormsRefusedAlone(w));
        var (key, chose, notices) = KeyOf(Item(), w);
        output.WriteLine($"[it9d] D1 fixture_frost_turret: {chose} -> class {key?.Family}, subtype projectile -> form {key?.Form}, T{key?.Tier}, material {key?.Material}; grammar lint {lint.Count} line(s)");
        foreach (var n in notices) output.WriteLine("    " + n);
        Assert.NotNull(key);
        Assert.Equal(("turret", "projectile", "type turret"), (key!.Family, key.Form, chose));
        Assert.Equal(3, key.Tier);
        // The synthetic record has no recipe: exactly the one tier-default notice, nothing else.
        Assert.True(notices.Count == 1 && notices[0].Contains("has no recipe", StringComparison.Ordinal), string.Join("\n", notices));
        foreach (var s in Tiers(key))
        {
            output.WriteLine($"[it9d] D1 T{s.Key.Tier}: {s.Parts.Count} parts [{string.Join(", ", s.Parts.Select(p => p.Slot + "." + p.Kind).Distinct())}], {s.Notices.Count} compose notices");
            problems.AddRange(s.Notices);
        }
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));

        // The route can fail: with neither its type nor any tag naming a device class, the record is the loud miss; a
        // tag alone still finds the class; a subtype word with no form row is composed as the standard form, loudly.
        var nothing = Item();
        nothing["type"] = "ballista";
        nothing["metadata"]!["tags"] = new JsonArray("device", "frost");
        var miss = KeyOf(nothing, w);
        output.WriteLine("[it9d] D1 red: " + string.Join(" | ", miss.Notices));
        Assert.Null(miss.Key);
        Assert.Contains(miss.Notices, n => n.Contains("no device class for type 'ballista'", StringComparison.Ordinal));
        var byTag = Item();
        byTag["type"] = "ballista";
        Assert.Equal(("turret", "tag turret"), (KeyOf(byTag, w).Key?.Family, KeyOf(byTag, w).Chose));
        var energy = Item();
        energy["subtype"] = "energy";
        Assert.Contains(KeyOf(energy, w).Notices, n => n.Contains("subtype 'energy' has no form row of class turret", StringComparison.Ordinal));
    }

    // ---- D3 ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheOutlineIsOneAtEveryTier()
    {
        var w = HeldKit.Weapons.Value;
        var key = KeyOf(Item(), w).Key!;
        var specs = Tiers(key);
        var cls = w.Parts!.ClassOf("turret")!;
        var problems = OutlineProblems(specs);
        // Every placed part's slot is a slot of the class's boxes: the boxes are the class row's, keyed by slot alone, so
        // no tier can widen them (the footprint is the base box in plan and the class length in height).
        foreach (var s in specs)
            foreach (var p in s.Parts.Where(p => !cls.Boxes.ContainsKey(p.Slot)))
                problems.Add($"T{s.Key.Tier}: part {p.Id} is in slot '{p.Slot}', which has no class box");
        var b = cls.Boxes["base"];
        var height = OutlineSlots.Take(3).Sum(sl => cls.Boxes[sl].LOne);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"[it9d] D3 footprint (the class row's, no tier input): plan {b.T:0.00} x {b.W:0.00} tiles, height {height:0.00} (class length {cls.Length:0.00}); outline [{Outline(specs[0])}]"));
        if (Math.Abs(height - cls.Length) > 1e-9) problems.Add($"the base, housing and head boxes stack to {height}, not the class length {cls.Length}");
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The check can fail: a T2 that lost its feed (a tier that changes what the device IS) beside T1, T3 and T4.
        var lost = specs[1] with { Parts = specs[1].Parts.Where(p => p.Slot != "feed").ToList() };
        var red = OutlineProblems([specs[0], lost, specs[2], specs[3]]);
        foreach (var l in red) output.WriteLine("  mutated: " + l);
        Assert.Contains(red, l => l.Contains("T2's outline kinds differ from T1's", StringComparison.Ordinal));
    }

    private static string Outline(HeldSpec s)
        => string.Join(",", s.Parts.Where(p => OutlineSlots.Contains(p.Slot)).Select(p => p.Slot + "." + p.Kind + "." + p.Id[(p.Id.LastIndexOf('.') + 1)..]));

    private static List<string> OutlineProblems(IReadOnlyList<HeldSpec> specs)
    {
        var problems = new List<string>();
        var o1 = Outline(specs[0]);
        for (var t = 2; t <= 4; t++)
            if (Outline(specs[t - 1]) != o1) problems.Add($"turret: T{t}'s outline kinds differ from T1's");
        return problems;
    }

    // ---- D4 ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void TierIsFinishOnTheTurret()
    {
        var specs = Tiers(KeyOf(Item(), HeldKit.Weapons.Value).Key!);
        var crisp = new List<string>();
        var problems = FinishProblems(specs, crisp);
        output.WriteLine($"[it9d] D4 rim by tier: {string.Join(" / ", specs.Select(s => s.Parts.FirstOrDefault(p => p.Slot == "rim")?.Kind ?? "none"))}; parts {string.Join("/", specs.Select(s => s.Parts.Count))}");
        output.WriteLine($"[it9d] D4 bevels T1->T4: {string.Join("; ", crisp)}");
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The checks can fail, on real compositions out of order: T2's band at T1, and the ladder run backwards.
        var bandAtT1 = FinishProblems([specs[1], specs[1], specs[2], specs[3]], []);
        var backwards = FinishProblems([specs[3], specs[2], specs[1], specs[0]], []);
        foreach (var l in bandAtT1.Concat(backwards)) output.WriteLine("  mutated: " + l);
        Assert.Contains("turret: rim at T1 is 'band', not 'none'", bandAtT1);
        Assert.Contains(backwards, l => l.Contains("is not crisper at T4", StringComparison.Ordinal));
    }

    /// <summary>D4's checks over four compositions in tier order: the rim kind of each tier is the rung's, and every
    /// bevelled slab is crisper at T4 than at T1 (paired by slot, kind and part id with the rung digit dropped).</summary>
    private static List<string> FinishProblems(IReadOnlyList<HeldSpec> specs, List<string> crisp)
    {
        var problems = new List<string>();
        for (var t = 1; t <= 4; t++)
        {
            var rim = specs[t - 1].Parts.FirstOrDefault(p => p.Slot == "rim")?.Kind;
            if (rim != RimRung[t - 1]) problems.Add($"turret: rim at T{t} is '{rim ?? "none"}', not '{RimRung[t - 1] ?? "none"}'");
        }
        static string Pair(HeldPart p) => p.Slot + "|" + p.Kind + "|" + Regex.Replace(p.Id, @"\.r\d\.", ".r.");
        foreach (var p in specs[0].Parts.Where(p => p.Part["bevel"] is not null))
        {
            var p4 = specs[3].Parts.FirstOrDefault(q => Pair(q) == Pair(p) && q.Part["bevel"] is not null);
            if (p4 is null) continue;
            var b1 = p.Part["bevel"]!.GetValue<double>();
            var b4 = p4.Part["bevel"]!.GetValue<double>();
            crisp.Add(string.Create(CultureInfo.InvariantCulture, $"{p.Slot}.{p.Kind}.{Regex.Replace(p.Id, @"^.*\.r\d\.", "")} {b1:0.0000}->{b4:0.0000}"));
            if (!(b4 < b1)) problems.Add($"turret: {p.Id}'s bevel is not crisper at T4 ({b1} -> {b4})");
        }
        if (crisp.Count == 0 && problems.Count == 0) problems.Add("turret: no bevelled slab is paired across T1 and T4");
        return problems;
    }

    // ---- D5 ---------------------------------------------------------------------------------------------------------

    /// <summary>The shipped stack catalog (every visual-modifiers*.json) with the held kinds registered as design
    /// families, as the held adapter loads it.</summary>
    private static ModifierCatalog Mods()
    {
        var plain = ModifierCatalog.Load(LookTestKit.Root, HeldKit.Rows);
        var mods = ModifierCatalog.Load(LookTestKit.Root, HeldKit.Rows, HeldStack.RegistriesFor(HeldKit.Weapons.Value.Parts!, plain.Purposes));
        Assert.True(mods.Errors.Count == 0, string.Join("\n", mods.Errors));
        return mods;
    }

    /// <summary>The swatch class the stack's lean gate reads for a colour role: the emitter is emissive, the accent and
    /// line roles saturated, the field roles (the metal body, its darker ply) neutral.</summary>
    private static string ClassOfRole(string role) => role switch { "emitter" => "emissive", "field" or "second" => "neutral", _ => "saturated" };

    /// <summary>
    /// The composed turret's own surfaces as the stack's components: one per placed slot, named by the slot, its swatch
    /// the colour ROLE its surface word takes (material-palette.json surfaceRoles: body is the field) and its colour that
    /// role's albedo in the item's derived colourway. Nothing here is a fixture number: the roles, the colours and the
    /// rows are the shipped ones, so the stack is judged on the real turret.
    /// </summary>
    private static (ComponentSet Set, Dictionary<string, string> RoleOf) Components(HeldSpec spec, ModifierCatalog c)
    {
        var palette = HeldKit.Palette;
        var way = palette.ColourwayFor(spec.Key.Material);
        var comps = new List<ComponentDecl>();
        var roleOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var slot in spec.Parts.Select(p => p.Slot).Distinct(StringComparer.Ordinal))
        {
            var word = (string?)spec.Parts.First(p => p.Slot == slot).Part["swatch"] ?? "";
            var role = palette.SurfaceRoles.TryGetValue(word, out var sr) && sr.Colour is { } col ? col : word;
            roleOf[slot] = role;
            var hex = way[role]?.Albedo ?? throw new InvalidOperationException($"role '{role}' has no colour in the derived colourway");
            var cls = ClassOfRole(role);
            comps.Add(new ComponentDecl
            {
                Name = slot, Swatch = role, SwatchClass = cls,
                Colour = Modifiers.ModFixture.Swatch(hex, neutral: cls == "neutral", emissive: cls == "emissive"),
            });
        }
        var tid = "lab.device.turret";
        var (set, errors) = ComponentSet.Build(tid, null, new Dictionary<string, TemplateDecl>(StringComparer.Ordinal)
            { [tid] = new TemplateDecl { Id = tid, Components = comps.ToArray(), Hosts = [] } }, c);
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        return (set, roleOf);
    }

    private static double HueOf((int R, int G, int B) rgb) => new LookColor(rgb.R / 255.0, rgb.G / 255.0, rgb.B / 255.0).ToHsv().H;

    private static double Arc(double a, double b, double turn)
    {
        var d = Math.Abs(a - b) % turn;
        return Math.Min(d, turn - d);
    }

    /// <summary>The hard roles element.film leans (visual-modifiers-elements.json element.film's select).</summary>
    public static readonly string[] FilmRoles = ["field", "second", "accentMetal"];

    [Fact]
    public void TheFrostFilmComesFromTheElementRow()
    {
        var c = Mods();
        var lib = new HeldFacts.Library(Game1.Core.Tags.TagRegistry.LoadFrom(LookTestKit.Root));
        var spec = HeldKit.Compose(KeyOf(Item(), HeldKit.Weapons.Value).Key!);
        var (set, roleOf) = Components(spec, c);
        // The facts from the record's fields, in the placed domain (visual-designs.json: "a turret, a device set in the
        // world"); the held adapter's reading of tier, rarity and the element words.
        (EntityFacts F, IReadOnlyList<string> N) Facts(JsonObject item)
        {
            var (f, n) = HeldFacts.Of(HeldFacts.FieldsOf(item), lib, HeldKit.Rows, c);
            return (f with { Domain = "placed" }, n);
        }
        var frost = Facts(Item());
        var plainItem = Item();
        plainItem["effectTags"] = new JsonArray("physical", "piercing", "single");
        plainItem["metadata"]!["tags"] = new JsonArray("device", "turret");
        var plain = Facts(plainItem);
        var r = Stack.Resolve(frost.F, set, c);
        var r0 = Stack.Resolve(plain.F, set, c);
        foreach (var n in frost.N) output.WriteLine("[it9d] D5 adapter: " + n);
        var problems = new List<string>();
        problems.AddRange(r.Provenance.Notices.Select(n => "stack notice: " + n));
        problems.AddRange(r.Misses.Select(m => "stack miss: " + m));
        if (frost.F.Elements.Primary?.Key != "frost") problems.Add($"primary element '{frost.F.Elements.Primary?.Key}', not frost");
        // The adapter's one notice: chill is a status beside frost, so status.mark stands aside (F5-5).
        if (frost.N.Count != 1 || !frost.N[0].Contains("word 'chill' is a status beside the element 'frost'", StringComparison.Ordinal))
            problems.Add($"adapter notices [{string.Join(" | ", frost.N)}], not chill's one stand-aside line");
        if (!r.Provenance.Fired.Any(f => f.StartsWith("element.film ", StringComparison.Ordinal))) problems.Add("element.film did not fire");
        var frostHue = HueOf(HeldKit.Rows.TryGet("frost", out var fr) ? fr.Hue : default);
        var filmed = 0;
        foreach (var (slot, role) in roleOf.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var x = r[slot]!;
            var x0 = r0[slot]!;
            double V(Resolution res, string param) => res[slot]!.Values.TryGetValue(param, out var v) ? v : double.NaN;
            var strength = V(r, "film.strength");
            var tint = V(r, "film.tint");
            var tint0 = V(r0, "film.tint");
            var rough = V(r, "finish.roughness") / V(r0, "finish.roughness");
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[it9d] D5 {slot,-8} role {role,-11} film.strength {V(r0, "film.strength"):0.####} -> {strength:0.####}, film.tint {tint0:0.###} -> {tint:0.###} (frost {frostHue:0.###}), roughness x{rough:0.####}, hue {x0.Colour?.H:0.###} -> {x.Colour?.H:0.###}"));
            if (FilmRoles.Contains(role))
            {
                filmed++;
                var turn = frostHue > 1.0 || tint0 > 1.0 ? 360.0 : 1.0;
                if (Math.Abs(strength - 0.25) > 1e-9) problems.Add($"{slot} ({role}): film.strength {strength}, not 0.25");
                if (Math.Abs(rough - 0.85) > 1e-9) problems.Add($"{slot} ({role}): roughness x{rough}, not x0.85");
                if (!(Arc(tint, frostHue, turn) < Arc(tint0, frostHue, turn))) problems.Add($"{slot} ({role}): the film did not lean toward frost");
                if (Math.Abs(V(r0, "film.strength")) > 1e-12) problems.Add($"{slot} ({role}): the plain record already has film {V(r0, "film.strength")}");
            }
            if (role == "emitter")
            {
                var turn = frostHue > 1.0 ? 360.0 : 1.0;
                if (x.Colour is null || x0.Colour is null) problems.Add($"{slot}: the emitter has no colour result");
                else if (!(x.Colour.Moved && Arc(x.Colour.H, frostHue, turn) < Arc(x0.Colour.H, frostHue, turn)))
                    problems.Add($"{slot}: the emitter did not turn toward frost ({x0.Colour.H} -> {x.Colour.H})");
            }
        }
        if (filmed < 3) problems.Add($"only {filmed} hard-role surfaces on the turret; the base, housing, head and rim should all be filmed");
        if (!roleOf.ContainsValue("emitter")) problems.Add("the turret has no emitter surface");
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ---- determinism ------------------------------------------------------------------------------------------------

    /// <summary>The composition is a function of the rows alone: the turret composed from T62's re-ordered catalog (every
    /// object of the parts files and of the chassis rows shuffled under a fixed seed) has the shipped catalog's canonical
    /// text at every tier, so no row's place in its file, and no load order, reaches the look.</summary>
    [Fact]
    public void TheTurretComposesDeterministically()
    {
        var key = KeyOf(Item(), HeldKit.Weapons.Value).Key!;
        var (shuffled, warning) = HeldKit.Catalog(shuffle: new Random(9));   // the shuffle is a test fixture, never the composer's
        Assert.True(shuffled is { GrammarAvailable: true }, warning ?? shuffled?.GrammarWarning);
        var differ = 0;
        for (var t = 1; t <= 4; t++)
        {
            var a = HeldKit.Compose(key with { Tier = t }).CanonicalText;
            var b = HeldGrammar.Compose(key with { Tier = t }, shuffled!, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette).CanonicalText;
            if (a != b) { differ++; output.WriteLine($"  T{t}: the re-ordered catalog composes a different turret"); }
        }
        output.WriteLine($"[it9d] determinism: T1-T4 against the re-ordered catalog, {differ} tier(s) differ");
        Assert.Equal(0, differ);
    }
}
