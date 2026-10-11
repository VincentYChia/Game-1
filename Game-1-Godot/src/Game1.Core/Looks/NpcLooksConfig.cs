namespace Game1.Core.Looks;

/// <summary>
/// One role rule (section 3.5, D59): read <see cref="Source"/> from the NPC's existing fields and map one of its
/// values to a role. A value mapped to null has no opinion, so the next value (and then the next rule) is read.
/// <see cref="Order"/> is "ordinal" for the service rule (each true service key in ordinal key order), else null.
/// </summary>
public sealed record RoleRule(string Source, string? Order, IReadOnlyDictionary<string, string?> Map);

/// <summary>A preset's armor slot: the weights to pick from (null = nothing worn), the structure step and the
/// material.</summary>
public sealed record PresetSlot(IReadOnlyList<string?> Pick, int Step, string Material);

/// <summary>A preset's held item: a weapon class word, its step and material.</summary>
public sealed record PresetHeld(string Class, int Step, string Material);

/// <summary>
/// What one role wears, as a formula (section 3.5). A preset written as <c>{ "same": "&lt;role&gt;" }</c> is a copy
/// of that role's preset: its fields are the copied ones and <see cref="Same"/> names the source, so a sheet can
/// leave it out of the distinctness rows (T2) while the look functions read it like any other.
/// </summary>
public sealed record RolePreset(string? Same, int Variants, bool Emblem, IReadOnlyDictionary<string, PresetSlot> Slots,
                                IReadOnlyDictionary<string, PresetHeld> Held, IReadOnlyDictionary<string, string> Props);

/// <summary>The preset's step plus <see cref="Tags"/>[tag] per matching tag, capped at <see cref="Max"/>.</summary>
public sealed record StepBonus(IReadOnlyDictionary<string, int> Tags, int Max);

/// <summary>D15: the underlayer tint is a function of the role alone: the village template's colour at HSV value
/// <see cref="Value"/>, else <see cref="Fallback"/>[role]; then muted.</summary>
public sealed record TintRule(string Source, string TemplateFile, double Value, IReadOnlyDictionary<string, string> Fallback);

/// <summary>D59: how each identity field is drawn within a role's variation index ("weighted" by the kit's
/// build weights, or "uniform"); the beard by its own weight table.</summary>
public sealed record VariationRule(string Build, string Head, string Hair, IReadOnlyDictionary<string, double> Beard,
                                   string Skin, string HairTone);

/// <summary>D20: HSV saturation times <see cref="Saturation"/>, capped at <see cref="MaxSaturation"/>; value kept;
/// every emissive term set to <see cref="Emissive"/>.</summary>
public sealed record MutedRule(double Saturation, double MaxSaturation, double Emissive);

/// <summary>D60, D87: the closed set of emblem cut-shapes, the nation names that wear no tabard, and the order in
/// which the emblem table lists its groups.</summary>
public sealed record EmblemRule(IReadOnlyList<string> Shapes, IReadOnlyList<string> None, IReadOnlyList<string> Order);

/// <summary>The work gesture per role, and the closed set of words an INpcBody pose may name.</summary>
public sealed record GestureRule(IReadOnlyDictionary<string, string> Work, IReadOnlyList<string> Words);

/// <summary>The fallback role's dev marker: drawn only while <see cref="Env"/> is 1 or in a review capture.</summary>
public sealed record DevMarkerRule(string Env, string Color);

/// <summary>
/// Revision 3 (D93, spec 3.5 race): where a villager's race would come from. <see cref="Source"/> names the NPC
/// field ("race"), which NO NPC JSON has yet (gap #22), so NpcFacts.Race is null on every game path and every
/// villager composes as <see cref="Default"/> (Planoman). When NPC data gains the field, the loader that reads NPC
/// definitions fills NpcFacts.Race from it and nothing in this file changes.
/// </summary>
public sealed record RaceRule(string Source, string Default);

/// <summary>
/// npc-looks.json: RULES ONLY (people spec 3.5, D8, the owner's Q8 answer: "a storage of modular assignments that
/// can parse the current NPC jsons and build them in a formulaic manner"). How existing NPC fields map to a role,
/// what each role wears as a formula, how villagers vary, the role tints, the muted transform, emblems and
/// gestures. It names no NPC and reads no name or id (NpcLookTests, T28, holds that against every npc_id).
///
/// THE POSTURE is gear-looks.json's (D54): <see cref="BuiltIn"/> equals the shipped file field for field
/// (LookConfigTests.NpcLooksDefaultsEqualTheFile); a missing or broken file is the built-in plus one warning;
/// wrong types throw from <see cref="Parse"/>; unknown keys, missing settings and broken rules are one notice
/// each.
/// </summary>
public sealed class NpcLooksConfig
{
    public const string FileName = "npc-looks.json";

    /// <summary>The five sources a role rule may read (section 3.5). A rule with any other source can never be
    /// evaluated, so it is dropped with a notice.</summary>
    public static readonly IReadOnlyList<string> RuleSources =
        new[] { "settlementRole", "templateName", "tag", "titleWord", "service" };

    /// <summary>Revision 3 (T28's sixth source): the one field a villager's race may come from. Anything else could
    /// read a name or an id by the back door, so race.source must be exactly this word (one notice otherwise).</summary>
    public const string RaceSource = "race";

    /// <summary>Ordered: the first rule that yields a role wins.</summary>
    public required IReadOnlyList<RoleRule> RoleRules { get; init; }
    /// <summary>The role of an NPC no rule matches (D59), drawn with the dev marker.</summary>
    public required string FallbackRole { get; init; }
    public required IReadOnlyDictionary<string, RolePreset> Presets { get; init; }
    public required StepBonus StepBonus { get; init; }
    public required TintRule Tint { get; init; }
    public required VariationRule Variation { get; init; }
    public required MutedRule Muted { get; init; }
    public required EmblemRule Emblems { get; init; }
    public required GestureRule Gestures { get; init; }
    public required DevMarkerRule DevMarker { get; init; }
    /// <summary>Revision 3: the race source and default (D93).</summary>
    public required RaceRule Race { get; init; }

    /// <summary>Unknown keys, missing settings and broken rules, one line each, in file order. Empty for the
    /// shipped file.</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();

    // ---- the built-in copy -------------------------------------------------------------------------

    /// <summary>Identical to the shipped npc-looks.json. Edit both or neither.</summary>
    public static NpcLooksConfig BuiltIn { get; } = MakeBuiltIn();

    private static Dictionary<string, string?> Roles(params (string Value, string? Role)[] rows)
    {
        var d = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (v, role) in rows) d[v] = role;
        return d;
    }

    private static Dictionary<string, T> Table<T>(params (string Key, T Value)[] rows)
    {
        var d = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var (k, v) in rows) d[k] = v;
        return d;
    }

    private static RolePreset Preset(int variants, (string Slot, PresetSlot Row)[] slots,
                                     (string Hand, PresetHeld Row)[]? held = null,
                                     (string Where, string Prop)[]? props = null, bool emblem = false)
        => new(null, variants, emblem, Table(slots), Table(held ?? Array.Empty<(string, PresetHeld)>()),
               Table(props ?? Array.Empty<(string, string)>()));

    private static PresetSlot Slot(string?[] pick, int step, string material) => new(pick, step, material);

    private static NpcLooksConfig MakeBuiltIn()
    {
        var resident = Preset(4, new[] { ("chestplate", Slot(new[] { "light", null }, 1, "leather")) });
        return new NpcLooksConfig
        {
            RoleRules = new[]
            {
                new RoleRule("settlementRole", null, Roles(("Keeper", "keeper"), ("Merchant", "merchant"),
                    ("Guard", "guard"), ("Resident", "resident"), ("Crowd", "crowd"), ("Farmer", "farmer"))),
                new RoleRule("templateName", null, Roles(("Villager", "resident"), ("Farmer", "farmer"),
                    ("Guard", "guard"), ("Merchant", "merchant"), ("Scholar", "scholar"))),
                // Every word of the WES DESCRIPTIVE_TAGS allow-list (fact 60), with a role or null, so a
                // generated NPC never falls through by omission.
                new RoleRule("tag", null, Roles(("combat", "guard"), ("trainer", "guard"), ("veteran", null),
                    ("trader", "merchant"), ("vendor", "merchant"), ("mentor", "scholar"), ("scholar", "scholar"),
                    ("lorekeeper", "scholar"), ("ranger", "guard"), ("smith", "keeper"), ("alchemist", "keeper"),
                    ("fisher", "resident"), ("miner", "resident"), ("forester", "resident"), ("questgiver", null),
                    ("recluse", "resident"), ("drifter", "resident"), ("starter", null), ("mid-game", null),
                    ("end-game", null), ("essential", null), ("optional", null), ("tutorial", null),
                    ("humanoid", null), ("fenfolk", null), ("drowned", null), ("moor-born", null),
                    ("hubtown-born", null))),
                new RoleRule("titleWord", null, Roles(("sage", "scholar"), ("mentor", "scholar"),
                    ("scholar", "scholar"), ("elder", "scholar"), ("trader", "merchant"), ("merchant", "merchant"),
                    ("instructor", "guard"), ("captain", "guard"), ("guard", "guard"), ("farmer", "farmer"),
                    ("keeper", "keeper"))),
                // canTeach is not mapped: teaching says nothing about what someone wears.
                new RoleRule("service", "ordinal", Roles(("canTrade", "merchant"), ("canRepair", "keeper"))),
            },
            FallbackRole = "resident",
            Presets = Table(
                ("resident", resident),
                ("crowd", resident with { Same = "resident" }),
                ("farmer", Preset(4,
                    new[] { ("chestplate", Slot(new[] { "light" }, 1, "leather")),
                            ("boots", Slot(new[] { "light" }, 1, "leather")) },
                    props: new[] { ("HEAD", "prop.strawhat"), ("main", "prop.pitchfork") })),
                ("guard", Preset(4,
                    new[] { ("chestplate", Slot(new[] { "medium" }, 2, "iron")),
                            ("helmet", Slot(new[] { "medium" }, 1, "iron")),
                            ("leggings", Slot(new[] { "light" }, 1, "leather")),
                            ("boots", Slot(new[] { "medium" }, 1, "leather")) },
                    held: new[] { ("main", new PresetHeld("spear", 1, "iron")) }, emblem: true)),
                ("merchant", Preset(4,
                    new[] { ("chestplate", Slot(new[] { "light" }, 1, "leather")) },
                    props: new[] { ("BACK", "prop.pack"), ("off", "prop.ledger") })),
                ("keeper", Preset(4,
                    new[] { ("chestplate", Slot(new[] { "light" }, 1, "cloth")) },
                    props: new[] { ("TORSO", "prop.apron"), ("HEAD", "prop.softcap"), ("main", "prop.broom") })),
                ("scholar", Preset(4,
                    new[] { ("chestplate", Slot(new[] { "robes" }, 1, "cloth")),
                            ("helmet", Slot(new[] { "robes", null }, 1, "cloth")) },
                    props: new[] { ("off", "prop.book") }))),
            StepBonus = new StepBonus(Table(("veteran", 1)), 3),
            Tint = new TintRule("villageTemplates", "village-config.JSON", 0.42,
                                Table(("crowd", "#7A6E5E"), ("keeper", "#76604E"))),
            Variation = new VariationRule("weighted", "uniform", "uniform",
                                          Table(("none", 0.6), ("short", 0.25), ("full", 0.15)), "uniform", "uniform"),
            Muted = new MutedRule(0.55, 0.45, 0.0),
            Emblems = new EmblemRule(new[] { "circle", "triangle", "square", "diamond", "star", "cross", "crescent", "chevron" },
                                     new[] { "", "frontier" }, new[] { "nations", "factions" }),
            Gestures = new GestureRule(
                Table(("farmer", "hoe"), ("keeper", "stand"), ("merchant", "ledger"), ("guard", "stand"),
                      ("scholar", "read"), ("resident", "stand"), ("crowd", "stand")),
                new[] { "wave", "point", "nod", "hoe", "hammer", "ledger", "read", "salute", "stand" }),
            DevMarker = new DevMarkerRule("PEOPLE_DEV_MARKERS", "#FF00FF"),
            Race = new RaceRule(RaceSource, KitCatalog.Planoman),
        };
    }

    // ---- loading -----------------------------------------------------------------------------------

    /// <summary>Loads &lt;contentRoot&gt;/Definitions.JSON/npc-looks.json. Never throws, never null: on any
    /// failure <see cref="BuiltIn"/> (the very instance) plus one warning.</summary>
    public static (NpcLooksConfig Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
        => LookConfigFile.Load(contentRoot, FileName, "NPC looks", BuiltIn, Parse, c => c.Notices);

    /// <summary>Strict on types: throws FormatException naming the key path. Everything else is a notice on
    /// the result.</summary>
    public static NpcLooksConfig Parse(string json)
    {
        var r = new LookConfigReader(FileName);
        var root = r.Root(json);
        var d = BuiltIn;
        r.OnlyKnown(root, "", "roleRules", "fallbackRole", "presets", "stepBonus", "tint", "variation", "muted",
                    "emblems", "gestures", "devMarker", "race");

        var rules = r.Field(root, "roleRules", "", d.RoleRules, (n, p) =>
        {
            var list = new List<RoleRule>();
            foreach (var rule in r.List(n, p, (e, ep) =>
                     {
                         var o = r.Obj(e, ep);
                         r.OnlyKnown(o, ep, "source", "order", "map");
                         var order = o.TryGetPropertyValue("order", out var on) ? r.Str(on, ep + ".order") : null;
                         return (Path: ep, Rule: new RoleRule(r.Str(r.Required(o, "source", ep), ep + ".source"), order,
                                                              r.Map(r.Required(o, "map", ep), ep + ".map", r.NullableStr)));
                     }))
            {
                if (!RuleSources.Contains(rule.Rule.Source))
                {
                    r.Notice($"{rule.Path}.source: \"{rule.Rule.Source}\" is not one of {string.Join(", ", RuleSources)}, so the rule is dropped");
                    continue;
                }
                if (rule.Rule.Order is { } ord && ord != "ordinal")
                    r.Notice($"{rule.Path}.order: \"{ord}\" is not ordinal, the only order a rule may name");
                list.Add(rule.Rule);
            }
            return (IReadOnlyList<RoleRule>)list;
        });
        var fallback = r.Field(root, "fallbackRole", "", d.FallbackRole, r.Str);
        var presets = r.Field(root, "presets", "", d.Presets, (n, p) => ReadPresets(r, n, p, fallback));
        var stepBonus = r.Field(root, "stepBonus", "", d.StepBonus, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "tags", "max");
            return new StepBonus(r.Field(o, "tags", p, d.StepBonus.Tags, r.IntMap),
                                 r.Field(o, "max", p, d.StepBonus.Max, r.Int));
        });
        var tint = r.Field(root, "tint", "", d.Tint, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "source", "templateFile", "value", "fallback");
            var t = d.Tint;
            return new TintRule(r.Field(o, "source", p, t.Source, r.Str), r.Field(o, "templateFile", p, t.TemplateFile, r.Str),
                                r.Field(o, "value", p, t.Value, r.Num),
                                r.Field(o, "fallback", p, t.Fallback, (fn, fp) => r.Map(fn, fp, r.Hex)));
        });
        var variation = r.Field(root, "variation", "", d.Variation, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "build", "head", "hair", "beard", "skin", "hairTone");
            var v = d.Variation;
            return new VariationRule(r.Field(o, "build", p, v.Build, r.Str), r.Field(o, "head", p, v.Head, r.Str),
                                     r.Field(o, "hair", p, v.Hair, r.Str), r.Field(o, "beard", p, v.Beard, r.NumMap),
                                     r.Field(o, "skin", p, v.Skin, r.Str), r.Field(o, "hairTone", p, v.HairTone, r.Str));
        });
        var muted = r.Field(root, "muted", "", d.Muted, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "saturation", "maxSaturation", "emissive");
            var m = d.Muted;
            return new MutedRule(r.Field(o, "saturation", p, m.Saturation, r.Num),
                                 r.Field(o, "maxSaturation", p, m.MaxSaturation, r.Num),
                                 r.Field(o, "emissive", p, m.Emissive, r.Num));
        });
        var emblems = r.Field(root, "emblems", "", d.Emblems, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "shapes", "none", "order");
            var em = d.Emblems;
            return new EmblemRule(r.Field(o, "shapes", p, em.Shapes, r.StrList), r.Field(o, "none", p, em.None, r.StrList),
                                  r.Field(o, "order", p, em.Order, r.StrList));
        });
        var gestures = r.Field(root, "gestures", "", d.Gestures, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "work", "words");
            return new GestureRule(r.Field(o, "work", p, d.Gestures.Work, r.StrMap),
                                   r.Field(o, "words", p, d.Gestures.Words, r.StrList));
        });
        var devMarker = r.Field(root, "devMarker", "", d.DevMarker, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "env", "color");
            return new DevMarkerRule(r.Field(o, "env", p, d.DevMarker.Env, r.Str),
                                     r.Field(o, "color", p, d.DevMarker.Color, r.Hex));
        });

        var race = r.Field(root, "race", "", d.Race, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "source", "default");
            return new RaceRule(r.Field(o, "source", p, d.Race.Source, r.Str), r.Field(o, "default", p, d.Race.Default, r.Str));
        });

        // ---- rules a value of the right type can still break (one notice each) ----

        // T28's sixth source (D93): the race comes from the NPC's race field and nothing else. The default is not
        // checked against the kit here (another file, loaded by another loader); NpcLook.RaceOf turns a default the
        // kit does not hold into Planoman plus a notice.
        if (race.Source != RaceSource)
            r.Notice($"race.source: \"{race.Source}\" is not {RaceSource}, the one field a villager's race may come from (D93)");

        // A rule that yields a role with no preset would dress that NPC in nothing anyone wrote.
        for (var i = 0; i < rules.Count; i++)
            foreach (var (value, role) in rules[i].Map)
                if (role is not null && !presets.ContainsKey(role))
                    r.Notice($"roleRules[{i}].map.{value}: role \"{role}\" has no preset");
        if (!presets.ContainsKey(fallback))
            r.Notice($"fallbackRole: \"{fallback}\" has no preset, so an unmatched NPC has nothing to wear");
        foreach (var (role, work) in gestures.Work)
            if (!gestures.Words.Contains(work, StringComparer.Ordinal))
                r.Notice($"gestures.work.{role}: \"{work}\" is not one of gestures.words, so it would play nothing");
        // The emblem is the non-hue partner of faction (D16): two entries on one shape would be two factions
        // a viewer cannot tell apart.
        foreach (var dup in emblems.Shapes.GroupBy(s => s, StringComparer.Ordinal).Where(g => g.Count() > 1))
            r.Notice($"emblems.shapes: \"{dup.Key}\" is listed {dup.Count()} times, so two emblems would share one outline");
        if (variation.Build is not ("weighted" or "uniform"))
            r.Notice($"variation.build: \"{variation.Build}\" is not weighted or uniform");
        foreach (var (field, mode) in new[] { ("head", variation.Head), ("hair", variation.Hair), ("skin", variation.Skin),
                                              ("hairTone", variation.HairTone) })
            if (mode != "uniform")
                r.Notice($"variation.{field}: \"{mode}\" is not uniform, the only draw this field has");
        foreach (var (word, weight) in variation.Beard.Where(b => b.Value < 0))
            r.Notice($"variation.beard.{word}: {LookConfigReader.F(weight)} is below 0");
        // Fractions of HSV saturation and value (D20, D15).
        if (muted.Saturation is < 0 or > 1) r.Notice($"muted.saturation: {LookConfigReader.F(muted.Saturation)} is outside [0, 1]");
        if (muted.MaxSaturation is < 0 or > 1) r.Notice($"muted.maxSaturation: {LookConfigReader.F(muted.MaxSaturation)} is outside [0, 1]");
        if (tint.Value is < 0 or > 1) r.Notice($"tint.value: {LookConfigReader.F(tint.Value)} is outside [0, 1]");

        return new NpcLooksConfig
        {
            RoleRules = rules, FallbackRole = fallback, Presets = presets, StepBonus = stepBonus, Tint = tint,
            Variation = variation, Muted = muted, Emblems = emblems, Gestures = gestures, DevMarker = devMarker,
            Race = race, Notices = r.Notices.ToArray(),
        };
    }

    /// <summary>Reads the presets, then resolves every <c>same</c> to a copy of its source. A <c>same</c> must name a
    /// preset of its own: a chain of copies would make a role's outfit depend on the order the copies were
    /// resolved in. One that does not is a notice, and the role wears the fallback role's preset - the same outfit
    /// an NPC no rule matches wears - rather than vanishing and taking every rule that names it down with it.</summary>
    private static IReadOnlyDictionary<string, RolePreset> ReadPresets(LookConfigReader r, System.Text.Json.Nodes.JsonNode? n,
                                                                       string p, string fallbackRole)
    {
        var written = new List<(string Role, string Path, RolePreset? Own, string? Same)>();
        foreach (var (role, node) in r.Entries(r.Obj(n, p)))
        {
            var rp = LookConfigReader.Join(p, role);
            var o = r.Obj(node, rp);
            if (o.TryGetPropertyValue("same", out var sn))
            {
                r.OnlyKnown(o, rp, "same");   // a copy takes nothing of its own; anything else on it is a notice
                written.Add((role, rp, null, r.Str(sn, rp + ".same")));
                continue;
            }
            r.OnlyKnown(o, rp, "variants", "emblem", "slots", "held", "props");
            var variants = r.Int(r.Required(o, "variants", rp), rp + ".variants");
            if (variants < 1)
            {
                r.Notice($"{rp}.variants: {variants} is below 1, using 1");
                variants = 1;
            }
            var emblem = o.TryGetPropertyValue("emblem", out var en) && r.Bool(en, rp + ".emblem");
            var slots = o.TryGetPropertyValue("slots", out var sl)
                ? r.Map(sl, rp + ".slots", (e, ep) =>
                {
                    var so = r.Obj(e, ep);
                    r.OnlyKnown(so, ep, "pick", "step", "material");
                    return new PresetSlot(r.List(r.Required(so, "pick", ep), ep + ".pick", r.NullableStr),
                                          r.Int(r.Required(so, "step", ep), ep + ".step"),
                                          r.Str(r.Required(so, "material", ep), ep + ".material"));
                })
                : new Dictionary<string, PresetSlot>(StringComparer.Ordinal);
            var held = o.TryGetPropertyValue("held", out var hn)
                ? r.Map(hn, rp + ".held", (e, ep) =>
                {
                    var ho = r.Obj(e, ep);
                    r.OnlyKnown(ho, ep, "class", "step", "material");
                    return new PresetHeld(r.Str(r.Required(ho, "class", ep), ep + ".class"),
                                          r.Int(r.Required(ho, "step", ep), ep + ".step"),
                                          r.Str(r.Required(ho, "material", ep), ep + ".material"));
                })
                : new Dictionary<string, PresetHeld>(StringComparer.Ordinal);
            var props = o.TryGetPropertyValue("props", out var pn)
                ? r.StrMap(pn, rp + ".props")
                : new Dictionary<string, string>(StringComparer.Ordinal);
            written.Add((role, rp, new RolePreset(null, variants, emblem, slots, held, props), null));
        }

        var own = written.Where(w => w.Own is not null).ToDictionary(w => w.Role, w => w.Own!, StringComparer.Ordinal);
        var result = new Dictionary<string, RolePreset>(StringComparer.Ordinal);
        foreach (var (role, path, preset, same) in written)
        {
            if (preset is not null)
            {
                result[role] = preset;
            }
            else if (own.TryGetValue(same!, out var source))
            {
                result[role] = source with { Same = same };
            }
            else if (own.TryGetValue(fallbackRole, out var fb))
            {
                r.Notice($"{path}.same: \"{same}\" is not a preset of its own, so role \"{role}\" wears the fallback role's preset");
                result[role] = fb with { Same = fallbackRole };
            }
            else
            {
                r.Notice($"{path}.same: \"{same}\" is not a preset of its own and there is no fallback preset, so role \"{role}\" is dropped");
            }
        }
        return result;
    }
}
