using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Content;
using Game1.Core.Data;

namespace Game1.Core.Vfx;

// The weapon half of the modular effects pipeline, engine-free (WEAPON_INTEGRATION_SPEC 3.2, 3.3, 4.3).
//
// Everything in this file is a pure function of data: the config, the look a weapon lends, the grade a
// hit is drawn at, and what a hit was observed to do. Nothing here draws, and nothing here may decide a
// hit - the look goes only to presentation channels (SweepSpec.VisualTags and the renderer), never to
// DamageContext or to the swing's ease (D15). The renderer-side consumer is WeaponProcFx (wave 3), which
// reads WeaponFxConfig.Current; until then nothing the game runs reads this file at all, which is why
// landing it cannot move a parity FINAL.

/// <summary>
/// How one observed outcome kind is drawn (weapon-fx.json outcomes.&lt;kind&gt;).
/// </summary>
/// <param name="Look">The visual-rows word the burst is drawn with. "$status" means the status id itself,
/// whose row the statuses contract already guarantees, so one row covers every status a weapon can ever
/// apply, including statuses added after this file was written.</param>
/// <param name="At">"target" (stacked above the struck target's drawn top) or "attacker" (at the
/// player's hands, so a heal is in view in first person).</param>
/// <param name="Scale">ImpactBurst scale before grade; always &gt; 0.</param>
/// <param name="Lift">Tiles above the anchor; the k-th target burst of a hit sits Lift x k above the drawn
/// top, so procs stack instead of overlapping.</param>
/// <param name="DelayMs">How long after the hit the burst starts drawing: past the impact's flash phase,
/// so a proc reads as a consequence of the blow and never merges with its flash.</param>
public sealed record OutcomeRow(string Look, string At, double Scale, double Lift, double DelayMs);  // At: "target" | "attacker"

/// <summary>One grade step (weapon-fx.json grades.rarity / grades.quality rows): an impact-scale factor
/// and an ornament bonus. Amplitude only (D18): no grade row can change hue, shape, motion or structure,
/// because there is no field here that could.</summary>
public sealed record GradeRow(double Scale, int Ornament);

/// <summary>
/// weapon-fx.json, parsed. System configuration, not game content: which enchantments lend their element
/// to the weapon's look, how observed hit outcomes are drawn, how tier, rarity and craft quality scale a
/// hit's amplitude, and how the player's arrow streak is drawn.
///
/// THE POSTURE (D26, the same as attack-rigs.json and vfx-limits.json). <see cref="BuiltIn"/> is
/// IDENTICAL to the shipped file - a test holds them field for field - so a missing or broken file
/// degrades to exactly what the file would have said, and the only observable difference is the ONE
/// <see cref="LoadWarning"/>. A built-in that "improved on" the file would make a machine with a broken
/// content root draw a different game from one without, with nothing on screen saying so.
///
/// PROSE IS SILENT. Keys named <c>metadata</c> and <c>why</c> are documentation for the next person at
/// every level of the file and are never read and never a notice: a prose key that warned on every boot
/// would teach everyone to ignore the warning channel, which is the channel a real typo needs.
///
/// TYPES ARE STRICT, VALUES ARE CLAMPED. <see cref="Parse"/> throws a FormatException naming the key path
/// when a value has the wrong JSON type (a string where a number belongs is a broken file, not a tuning
/// choice), and turns an out-of-range value of the right type into the nearest legal one plus a notice
/// (a negative delay is a tuning slip; the game should still draw). <see cref="Load"/> never throws: any
/// failure is BuiltIn plus the warning.
///
/// WHAT A MISSING KEY MEANS. A missing setting (maxOutcomesPerHit, procBudget, maxOrnamentBonus, the
/// playerArrow numbers) takes its built-in value with a notice. A missing ROW in a keyed table is absent,
/// on purpose, because absence is what the checks exist to catch: a missing enchantments row lends
/// nothing and the coverage test names it, a missing outcomes kind draws nothing for that kind (spec 3.2),
/// a missing grade row is neutral with a notice at the item that asks for it. A missing table is every
/// row missing, with one notice; enchantmentOverrides is optional and its absence is the shipped {}.
/// </summary>
public sealed class WeaponFxConfig
{
    /// <summary>enchantments.&lt;type&gt;.lendsElement, keyed by enchantment effect.type (ordinal).</summary>
    public required IReadOnlyDictionary<string, bool> LendsElement { get; init; }     // enchantments.<type>.lendsElement

    /// <summary>enchantmentOverrides.&lt;id&gt;.lendsElement, keyed by the enchantment id ApplyEnchantment
    /// stores (the recipe's outputId). Consulted BEFORE the type row: it is the one row a new enchantment
    /// of an existing type needs when its mechanic does not honour its element (D16).</summary>
    public required IReadOnlyDictionary<string, bool> OverrideLends { get; init; }    // enchantmentOverrides.<id>.lendsElement

    /// <summary>The closed set status | heal | knockback (HitOutcome's kinds). A kind with no row draws
    /// nothing.</summary>
    public required IReadOnlyDictionary<string, OutcomeRow> Outcomes { get; init; }   // status | heal | knockback

    public required int MaxOutcomesPerHit { get; init; }
    public required int ProcHeadroomLive { get; init; }                               // procBudget.live
    public required int ProcHeadroomPerFrame { get; init; }                           // procBudget.perFrame

    /// <summary>grades.tier, keyed by the whole tier number 1..4.</summary>
    public required IReadOnlyDictionary<long, double> TierScale { get; init; }
    public required IReadOnlyDictionary<string, GradeRow> Rarity { get; init; }       // StringComparer.Ordinal
    public required IReadOnlyDictionary<string, GradeRow> Quality { get; init; }      // StringComparer.Ordinal
    public required int MaxOrnamentBonus { get; init; }
    public required double PlayerArrowTrailMs { get; init; }
    public required double PlayerArrowDrawHeight { get; init; }

    /// <summary>Unknown keys and clamped values found while parsing, one line each, in file order. Never
    /// a line for "metadata" or "why". Empty for the shipped file (a test).</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();      // unknown keys, bad values (clamped); never "metadata"/"why"

    // ---- the built-in copy -------------------------------------------------------------------------

    /// <summary>Identical to the shipped weapon-fx.json (WeaponFxTests.BuiltInEqualsTheShippedFile). Edit
    /// both or neither.</summary>
    public static WeaponFxConfig BuiltIn { get; } = MakeBuiltIn();

    private static WeaponFxConfig MakeBuiltIn() => new()
    {
        LendsElement = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["damage_over_time"] = true,
            ["slow"] = true,
            // Lightning Strike's chain is implemented nowhere in Game1.Core (fact 23): a lightning-tinted
            // blade would promise damage that never lands.
            ["chain_damage"] = false,
            ["knockback"] = false,
            ["lifesteal"] = false,
            ["damage_multiplier"] = false,
            ["durability_multiplier"] = false,
            ["weight_multiplier"] = false,
            ["durability_regeneration"] = false,
            ["soulbound"] = false,
        },
        OverrideLends = new Dictionary<string, bool>(StringComparer.Ordinal),
        Outcomes = new Dictionary<string, OutcomeRow>(StringComparer.Ordinal)
        {
            [HitOutcome.Status] = new("$status", "target", 0.6, 0.35, 90),
            [HitOutcome.Heal] = new("heal", "attacker", 0.7, 0.0, 90),
            [HitOutcome.Knockback] = new("air", "target", 0.6, 0.35, 90),
        },
        MaxOutcomesPerHit = 3,
        ProcHeadroomLive = 24,
        ProcHeadroomPerFrame = 8,
        TierScale = new Dictionary<long, double> { [1] = 1.00, [2] = 1.05, [3] = 1.10, [4] = 1.18 },
        Rarity = new Dictionary<string, GradeRow>(StringComparer.Ordinal)
        {
            ["common"] = new(1.00, 0),
            ["uncommon"] = new(1.00, 0),
            ["rare"] = new(1.04, 1),
            ["epic"] = new(1.08, 1),
            ["legendary"] = new(1.12, 2),
            ["mythic"] = new(1.15, 2),
        },
        Quality = new Dictionary<string, GradeRow>(StringComparer.Ordinal)
        {
            ["Normal"] = new(1.00, 0),
            ["Fine"] = new(1.00, 0),
            ["Superior"] = new(1.03, 0),
            ["Masterwork"] = new(1.06, 1),
            ["Legendary"] = new(1.10, 1),
        },
        MaxOrnamentBonus = 2,
        PlayerArrowTrailMs = 150,
        PlayerArrowDrawHeight = 0.9,
    };

    // ---- the live copy -----------------------------------------------------------------------------

    private static readonly object Gate = new();
    private static WeaponFxConfig? _current;
    private static string? _loadWarning;

    /// <summary>The config the game draws with: Load(ContentPaths.TryGetContentRoot()) on first read,
    /// BuiltIn when there is no content root. Read once per process, like every other system config.</summary>
    public static WeaponFxConfig Current
    {
        get
        {
            EnsureCurrent();
            return _current!;
        }
    }

    /// <summary>Non-null when <see cref="Current"/> fell back to <see cref="BuiltIn"/> (no content root, a
    /// missing file, a file that would not parse or failed a type check). The caller pushes it once.
    /// Reading it settles Current first, so it always describes the config actually in use.</summary>
    public static string? LoadWarning
    {
        get
        {
            EnsureCurrent();
            return _loadWarning;
        }
    }

    private static void EnsureCurrent()
    {
        lock (Gate)
        {
            if (_current is not null) return;
            var (cfg, warning) = LoadWithWarning(ContentPaths.TryGetContentRoot());
            _current = cfg;
            _loadWarning = warning;
        }
    }

    /// <summary>Never throws: the parsed file, or BuiltIn on any failure (the warning goes to
    /// <see cref="LoadWarning"/> when this backs <see cref="Current"/>).</summary>
    public static WeaponFxConfig Load(string? contentRoot) => LoadWithWarning(contentRoot).Config;

    private static (WeaponFxConfig Config, string? Warning) LoadWithWarning(string? contentRoot)
    {
        if (contentRoot is null)
            return (BuiltIn, "[weapon-fx] no content root: weapon-fx.json could not be located, so the " +
                             "built-in weapon effect defaults are in use. They are identical to the shipped " +
                             "file, so nothing looks different. Check GAME1_CONTENT_ROOT.");

        var path = Path.Combine(contentRoot, "Definitions.JSON", "weapon-fx.json");
        try
        {
            var json = File.ReadAllText(path);
            // The override-id check needs the loaded enchantment ids, which means loading the recipe
            // databases. It is asked for lazily, so the shipped file (no overrides) never pays for it.
            return (ParseCore(json, () => LoadedEnchantmentIds(contentRoot)), null);
        }
        catch (Exception e)
        {
            return (BuiltIn, $"[weapon-fx] {path} is missing or would not load ({e.GetType().Name}: " +
                             $"{e.Message}), so the built-in weapon effect defaults are in use. They are " +
                             "identical to the shipped file, so nothing looks different - but nothing you " +
                             "edit in that file takes effect either.");
        }
    }

    /// <summary>Every enchantment id the game loads (base adornment recipes and every installed update,
    /// fact 44), or null when they cannot be loaded - the override check is then skipped with a notice
    /// rather than failing a file that is otherwise fine.</summary>
    private static IReadOnlyCollection<string>? LoadedEnchantmentIds(string contentRoot)
    {
        try
        {
            return ProbeContent.For(contentRoot).Recipes.Recipes.Values
                .Where(r => r.IsEnchantment)
                .Select(r => r.OutputId)
                .ToHashSet(StringComparer.Ordinal);
        }
        catch
        {
            return null;
        }
    }

    // ---- parsing -----------------------------------------------------------------------------------

    /// <summary>Strict on types; throws FormatException with the key path. Out-of-range values are clamped
    /// with a notice; unknown keys are a notice. Override ids are not checked (no id set is known).</summary>
    public static WeaponFxConfig Parse(string json) => ParseCore(json, null);

    /// <summary>
    /// <see cref="Parse(string)"/>, plus one notice per enchantmentOverrides id that is not in
    /// <paramref name="knownEnchantmentIds"/> ("an override for an id the game does not load is a load
    /// notice", spec 3.2). A null set skips the check. <see cref="Load"/> passes the ids the game loads.
    /// </summary>
    public static WeaponFxConfig Parse(string json, IReadOnlyCollection<string>? knownEnchantmentIds)
        => ParseCore(json, knownEnchantmentIds is null ? null : () => knownEnchantmentIds);

    private static WeaponFxConfig ParseCore(string json, Func<IReadOnlyCollection<string>?>? knownIds)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(json);
        }
        catch (JsonException e)
        {
            throw new FormatException($"weapon-fx.json (root): not valid JSON: {e.Message}", e);
        }

        var r = new Reader();
        var root = r.Obj(parsed, "(root)");
        var d = BuiltIn;
        r.OnlyKnown(root, "", "enchantments", "enchantmentOverrides", "outcomes", "maxOutcomesPerHit",
                    "procBudget", "grades", "playerArrow");

        // enchantments: effect type -> { lendsElement }
        var lends = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (root.TryGetPropertyValue("enchantments", out var en))
        {
            foreach (var (type, row) in r.Obj(en, "enchantments"))
            {
                if (Reader.IsProse(type)) continue;
                var path = "enchantments." + type;
                var o = r.Obj(row, path);
                r.OnlyKnown(o, path, "lendsElement");
                lends[type] = r.Bool(r.Required(o, "lendsElement", path), path + ".lendsElement");
            }
        }
        else
        {
            r.Notices.Add("enchantments: missing, so no enchantment lends its element to a weapon's look");
        }

        // enchantmentOverrides: enchantment id -> { lendsElement }. Optional; absence is the shipped {}.
        var overrides = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (root.TryGetPropertyValue("enchantmentOverrides", out var ov))
        {
            foreach (var (id, row) in r.Obj(ov, "enchantmentOverrides"))
            {
                if (Reader.IsProse(id)) continue;
                var path = "enchantmentOverrides." + id;
                var o = r.Obj(row, path);
                r.OnlyKnown(o, path, "lendsElement");
                overrides[id] = r.Bool(r.Required(o, "lendsElement", path), path + ".lendsElement");
            }
        }
        if (overrides.Count > 0 && knownIds is not null)
        {
            var known = knownIds();
            if (known is null)
                r.Notices.Add("enchantmentOverrides: the loaded enchantment ids could not be read, so the " +
                              "override ids were not checked");
            else
                foreach (var id in overrides.Keys.Where(id => !known.Contains(id)).OrderBy(id => id, StringComparer.Ordinal))
                    r.Notices.Add($"enchantmentOverrides.{id}: no loaded enchantment has this id, so this " +
                                  "override never applies");
        }

        // outcomes: the closed kind set. An unknown kind is ignored with a notice (the code that would draw
        // it does not exist); a missing kind draws nothing, with a notice.
        var outcomes = new Dictionary<string, OutcomeRow>(StringComparer.Ordinal);
        string[] kinds = { HitOutcome.Status, HitOutcome.Heal, HitOutcome.Knockback };
        if (root.TryGetPropertyValue("outcomes", out var oc))
        {
            var oo = r.Obj(oc, "outcomes");
            foreach (var (kind, row) in oo)
            {
                if (Reader.IsProse(kind)) continue;
                var path = "outcomes." + kind;
                if (Array.IndexOf(kinds, kind) < 0)
                {
                    r.Notices.Add($"{path}: not an outcome kind (status, heal, knockback), ignored");
                    continue;
                }
                var o = r.Obj(row, path);
                r.OnlyKnown(o, path, "look", "at", "scale", "lift", "delayMs");
                var dflt = d.Outcomes[kind];

                var look = r.Str(r.Required(o, "look", path), path + ".look");
                if (look.Trim().Length == 0)
                {
                    r.Notices.Add($"{path}.look: empty, using \"{dflt.Look}\"");
                    look = dflt.Look;
                }
                var at = r.Str(r.Required(o, "at", path), path + ".at");
                if (at is not ("target" or "attacker"))
                {
                    r.Notices.Add($"{path}.at: \"{at}\" is not target or attacker, using \"{dflt.At}\"");
                    at = dflt.At;
                }
                var scale = r.Positive(r.Num(r.Required(o, "scale", path), path + ".scale"), dflt.Scale, path + ".scale");
                var lift = r.AtLeastZero(r.Num(r.Required(o, "lift", path), path + ".lift"), path + ".lift");
                var delay = r.AtLeastZero(r.Num(r.Required(o, "delayMs", path), path + ".delayMs"), path + ".delayMs");
                outcomes[kind] = new OutcomeRow(look, at, scale, lift, delay);
            }
        }
        foreach (var kind in kinds)
            if (!outcomes.ContainsKey(kind))
                r.Notices.Add($"outcomes.{kind}: missing, so a {kind} outcome is never drawn");

        var maxOutcomes = root.TryGetPropertyValue("maxOutcomesPerHit", out var mo)
            ? r.AtLeastZero(r.Int(mo, "maxOutcomesPerHit"), "maxOutcomesPerHit")
            : r.Missing("maxOutcomesPerHit", d.MaxOutcomesPerHit);

        var live = d.ProcHeadroomLive;
        var perFrame = d.ProcHeadroomPerFrame;
        if (root.TryGetPropertyValue("procBudget", out var pb))
        {
            var o = r.Obj(pb, "procBudget");
            r.OnlyKnown(o, "procBudget", "live", "perFrame");
            live = o.TryGetPropertyValue("live", out var lv)
                ? r.AtLeastZero(r.Int(lv, "procBudget.live"), "procBudget.live")
                : r.Missing("procBudget.live", d.ProcHeadroomLive);
            perFrame = o.TryGetPropertyValue("perFrame", out var pf)
                ? r.AtLeastZero(r.Int(pf, "procBudget.perFrame"), "procBudget.perFrame")
                : r.Missing("procBudget.perFrame", d.ProcHeadroomPerFrame);
        }
        else
        {
            r.Missing("procBudget", 0);
        }

        var tier = new Dictionary<long, double>();
        var rarity = new Dictionary<string, GradeRow>(StringComparer.Ordinal);
        var quality = new Dictionary<string, GradeRow>(StringComparer.Ordinal);
        var maxOrnament = d.MaxOrnamentBonus;
        if (root.TryGetPropertyValue("grades", out var gr))
        {
            var g = r.Obj(gr, "grades");
            r.OnlyKnown(g, "grades", "tier", "rarity", "quality", "maxOrnamentBonus");

            if (g.TryGetPropertyValue("tier", out var tn))
            {
                foreach (var (key, value) in r.Obj(tn, "grades.tier"))
                {
                    if (Reader.IsProse(key)) continue;
                    var path = "grades.tier." + key;
                    // Only the four whole tiers are keys. "2.5" or "5" is not a tier the item data can
                    // carry as a whole number in 1..4, so it would never be looked up: say so and drop it.
                    if (!long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var t) || t < 1 || t > 4)
                    {
                        r.Notices.Add($"{path}: not a tier 1..4, ignored");
                        continue;
                    }
                    tier[t] = r.Positive(r.Num(value, path), 1.0, path);
                }
            }
            else
            {
                r.Notices.Add("grades.tier: missing, so every tier draws at factor 1.0");
            }

            ReadGradeTable(r, g, "rarity", rarity);
            foreach (var word in rarity.Keys.Where(k => !global::Game1.Core.Vfx.Rarity.Words.Contains(k)).ToList())
                r.Notices.Add($"grades.rarity.{word}: not a Rarity.Words word, so no item can ask for it");
            ReadGradeTable(r, g, "quality", quality);

            maxOrnament = g.TryGetPropertyValue("maxOrnamentBonus", out var mob)
                ? r.AtLeastZero(r.Int(mob, "grades.maxOrnamentBonus"), "grades.maxOrnamentBonus")
                : r.Missing("grades.maxOrnamentBonus", d.MaxOrnamentBonus);
        }
        else
        {
            r.Notices.Add("grades: missing, so every weapon draws at grade 1.0 with no ornament bonus");
        }

        var trailMs = d.PlayerArrowTrailMs;
        var drawHeight = d.PlayerArrowDrawHeight;
        if (root.TryGetPropertyValue("playerArrow", out var pa))
        {
            var o = r.Obj(pa, "playerArrow");
            r.OnlyKnown(o, "playerArrow", "trailMs", "drawHeight");
            trailMs = o.TryGetPropertyValue("trailMs", out var tm)
                ? r.Positive(r.Num(tm, "playerArrow.trailMs"), d.PlayerArrowTrailMs, "playerArrow.trailMs")
                : r.Missing("playerArrow.trailMs", d.PlayerArrowTrailMs);
            drawHeight = o.TryGetPropertyValue("drawHeight", out var dh)
                ? r.Num(dh, "playerArrow.drawHeight")
                : r.Missing("playerArrow.drawHeight", d.PlayerArrowDrawHeight);
        }
        else
        {
            r.Missing("playerArrow", 0);
        }

        return new WeaponFxConfig
        {
            LendsElement = lends,
            OverrideLends = overrides,
            Outcomes = outcomes,
            MaxOutcomesPerHit = maxOutcomes,
            ProcHeadroomLive = live,
            ProcHeadroomPerFrame = perFrame,
            TierScale = tier,
            Rarity = rarity,
            Quality = quality,
            MaxOrnamentBonus = maxOrnament,
            PlayerArrowTrailMs = trailMs,
            PlayerArrowDrawHeight = drawHeight,
            Notices = r.Notices.ToArray(),
        };
    }

    private static void ReadGradeTable(Reader r, JsonObject grades, string table, Dictionary<string, GradeRow> into)
    {
        var tablePath = "grades." + table;
        if (!grades.TryGetPropertyValue(table, out var tn))
        {
            r.Notices.Add($"{tablePath}: missing, so every {table} word draws neutral (1.0, no ornament)");
            return;
        }
        foreach (var (word, row) in r.Obj(tn, tablePath))
        {
            if (Reader.IsProse(word)) continue;
            var path = tablePath + "." + word;
            var o = r.Obj(row, path);
            r.OnlyKnown(o, path, "scale", "ornament");
            var scale = r.Positive(r.Num(r.Required(o, "scale", path), path + ".scale"), 1.0, path + ".scale");
            var ornament = r.AtLeastZero(r.Int(r.Required(o, "ornament", path), path + ".ornament"), path + ".ornament");
            into[word] = new GradeRow(scale, ornament);
        }
    }

    /// <summary>The strict reader: wrong JSON types throw with the key path; everything else is a
    /// notice. One instance per parse, so its notice list is that file's.</summary>
    private sealed class Reader
    {
        public readonly List<string> Notices = new();

        /// <summary>Prose keys, silent at every level (D26).</summary>
        public static bool IsProse(string key) => key is "metadata" or "why";

        private static string Join(string path, string key) => path.Length == 0 ? key : path + "." + key;

        public void OnlyKnown(JsonObject o, string path, params string[] known)
        {
            foreach (var (key, _) in o)
                if (!IsProse(key) && Array.IndexOf(known, key) < 0)
                    Notices.Add($"{Join(path, key)}: unknown key, ignored");
        }

        public JsonNode Required(JsonObject o, string key, string path)
            => o.TryGetPropertyValue(key, out var n) && n is not null
                ? n
                : throw new FormatException($"weapon-fx.json {Join(path, key)}: missing (a row must be complete)");

        public JsonObject Obj(JsonNode? n, string path)
            => n as JsonObject ?? throw Bad(path, "an object", n);

        public bool Bool(JsonNode? n, string path)
            => n is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False
                ? v.GetValue<bool>()
                : throw Bad(path, "true or false", n);

        public string Str(JsonNode? n, string path)
            => n is JsonValue v && v.GetValueKind() == JsonValueKind.String
                ? v.GetValue<string>()
                : throw Bad(path, "a string", n);

        public double Num(JsonNode? n, string path)
            => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number && J.AsNum(v) is { } d && double.IsFinite(d)
                ? d
                : throw Bad(path, "a number", n);

        public int Int(JsonNode? n, string path)
        {
            var d = Num(n, path);
            if (d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue)
                throw Bad(path, "a whole number", n);
            return (int)d;
        }

        /// <summary>A value that must be &gt; 0. Zero or negative has no nearest legal value, so it takes
        /// <paramref name="fallback"/> (the shipped value, or the neutral 1.0) and says so.</summary>
        public double Positive(double v, double fallback, string path)
        {
            if (v > 0) return v;
            Notices.Add($"{path}: {v.ToString(CultureInfo.InvariantCulture)} is not > 0, using " +
                        fallback.ToString(CultureInfo.InvariantCulture));
            return fallback;
        }

        public double AtLeastZero(double v, string path)
        {
            if (v >= 0) return v;
            Notices.Add($"{path}: {v.ToString(CultureInfo.InvariantCulture)} is below 0, clamped to 0");
            return 0;
        }

        public int AtLeastZero(int v, string path)
        {
            if (v >= 0) return v;
            Notices.Add($"{path}: {v} is below 0, clamped to 0");
            return 0;
        }

        public T Missing<T>(string path, T builtIn)
        {
            Notices.Add($"{path}: missing, using the built-in value");
            return builtIn;
        }

        private static FormatException Bad(string path, string expected, JsonNode? got)
        {
            var kind = got is null ? "null" : got is JsonObject ? "an object" : got is JsonArray ? "an array"
                     : got.GetValueKind().ToString().ToLowerInvariant();
            return new FormatException($"weapon-fx.json {path}: expected {expected}, got {kind}");
        }
    }
}

/// <summary>
/// What a weapon LOOKS like: its own damage tags, then the elements its enchantments lend (D15).
/// </summary>
public static class WeaponLook
{
    /// <summary>
    /// damageTags first (the weapon's own, from PlayerStrikes.DamageTags), then each enchantment's
    /// effect.element when it lends - OverrideLends[enchantment_id] if present, else LendsElement[effect.type] -
    /// in enchantment order, de-duplicated (ordinal). Notices: one string per enchantment type with no row.
    /// Pure; no Godot, no VisualRows.
    ///
    /// Why the weapon's own tags go FIRST: visual rows resolve by rank argmax with ties to the earlier tag
    /// (fact 21), so a fire staff with frost_touch still reads as fire and the enchantment shows through
    /// its procs instead, while a plain iron sword with fire_aspect reads as fire because a full element
    /// (rank 1.0) outranks slashing and physical. The weapon's own list is kept verbatim - only an
    /// appended element that is already present is dropped - so a weapon with no lending enchantment has
    /// a look exactly equal to its damage tags, and the swing reads as it did before this layer existed.
    ///
    /// Lent is every element some enchantment lends, de-duplicated, INCLUDING one the weapon's own tags
    /// already carry (a fire sword with fire_aspect lends fire even though the look does not grow): the
    /// agreement check (WeaponFxChecks.Disagreements) must test every claim the look makes, not only the
    /// ones that changed the list.
    ///
    /// An enchantment that lends but names no element (a damage_over_time with no element burns, through
    /// the orchestrator's "physical" default) lends nothing: there is no word to lend, and the proc it
    /// really produces is still drawn from observation (D17).
    /// </summary>
    public static (List<string> Look, List<string> Lent, List<string> Notices) For(
        IReadOnlyList<string> damageTags, IEnumerable<JsonObject> enchantments, WeaponFxConfig cfg)
    {
        var look = new List<string>(damageTags);
        var lent = new List<string>();
        var notices = new List<string>();
        var noticedTypes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var ench in enchantments)
        {
            // The same keys the orchestrator reads (TagAttackOrchestrator.ApplyWeaponEnchantmentEffects)
            // and ApplyEnchantment stores (enchantment_id), so the look and the mechanic read one record.
            var effect = J.Obj(ench, "effect");
            var type = J.Str(effect, "type");
            var id = J.Str(ench, "enchantment_id");

            bool lends;
            if (cfg.OverrideLends.TryGetValue(id, out var overridden))
            {
                lends = overridden;
            }
            else if (cfg.LendsElement.TryGetValue(type, out var byType))
            {
                lends = byType;
            }
            else
            {
                // An unrowed type lends nothing: guessing would be the exact lie D16 exists to prevent.
                if (noticedTypes.Add(type))
                    notices.Add($"[weapon-fx] enchantment '{id}' has effect type '{type}', which has no " +
                                "enchantments row in weapon-fx.json, so it lends nothing to the weapon's look");
                continue;
            }
            if (!lends) continue;

            var element = J.Str(effect, "element");
            if (element.Length == 0) continue;
            if (!lent.Contains(element, StringComparer.Ordinal)) lent.Add(element);
            if (!look.Contains(element, StringComparer.Ordinal)) look.Add(element);
        }

        return (look, lent, notices);
    }
}

/// <summary>
/// A weapon's grade, as amplitude only (D18): tier x rarity x craft quality scale the impact, and rarity +
/// quality add ornament instances. Never hue, shape, motion or structure - element owns identity, and
/// amplitude is the only channel left that does not fight it.
/// </summary>
public static class WeaponGrade
{
    /// <summary>
    /// ImpactScale = tier x rarity x quality; OrnamentBonus = min(MaxOrnamentBonus, rarity + quality).
    /// Takes EquipmentItem.Tier as it is stored (a double, EquipmentItem.cs:19): a whole number in 1..4 looks
    /// up TierScale[(long)tier]; anything else (fractional, out of range, NaN) is factor 1.0 + one notice.
    /// quality null = not crafted = neutral and silent. Unknown rarity/quality = neutral + one notice each.
    ///
    /// Neutral, not marked, is the right answer for an unknown word here: a grade is amplitude on a hit
    /// that already reads correctly, so the honest fallback is "draw it at its plain size" and a notice;
    /// a magenta miss is for identity the renderer cannot draw, which this never is.
    /// </summary>
    public static (double ImpactScale, int OrnamentBonus, List<string> Notices) For(
        double tier, string? rarity, string? quality, WeaponFxConfig cfg)
    {
        var notices = new List<string>();

        var tierScale = 1.0;
        if (double.IsFinite(tier) && tier == Math.Floor(tier) && tier >= 1 && tier <= 4)
        {
            if (cfg.TierScale.TryGetValue((long)tier, out var ts)) tierScale = ts;
            else notices.Add($"[weapon-fx] tier {(long)tier} has no grades.tier row, drawn at factor 1.0");
        }
        else
        {
            notices.Add($"[weapon-fx] tier {tier.ToString(CultureInfo.InvariantCulture)} is not a whole tier " +
                        "1..4, drawn at factor 1.0");
        }

        var rarityRow = new GradeRow(1.0, 0);
        if (rarity is not null && cfg.Rarity.TryGetValue(rarity, out var rr)) rarityRow = rr;
        else notices.Add($"[weapon-fx] rarity '{rarity ?? "(none)"}' has no grades.rarity row, drawn neutral");

        var qualityRow = new GradeRow(1.0, 0);
        if (quality is not null)
        {
            if (cfg.Quality.TryGetValue(quality, out var qr)) qualityRow = qr;
            else notices.Add($"[weapon-fx] craft quality '{quality}' has no grades.quality row, drawn neutral");
        }

        var scale = tierScale * rarityRow.Scale * qualityRow.Scale;
        var bonus = Math.Min(cfg.MaxOrnamentBonus, rarityRow.Ornament + qualityRow.Ornament);
        return (scale, bonus, notices);
    }
}

/// <summary>One thing a hit was observed to do: ("status","burn") | ("heal","") | ("knockback","").</summary>
public readonly record struct ProcOutcome(string Kind, string Word);   // ("status","burn") | ("heal","") | ("knockback","")

/// <summary>
/// On-hit procs, OBSERVED (D17). The orchestrator's rules for what an enchanted hit does ("a DoT only if
/// the target is still alive; lifesteal always, before the death check") live in a golden-tested function
/// that reports none of it (TagAttackResult carries damage, crit and loot only). Re-deriving those rules
/// here would be the drifted-copy failure; making the orchestrator report procs would edit a golden.
/// Comparing state before and after the certified call is right by construction: it covers the weapon's
/// own effectTags as well as its enchantments, and it draws nothing for a mechanic that does not exist.
/// </summary>
public static class HitOutcome
{
    public const string Status = "status", Heal = "heal", Knockback = "knockback";

    /// What one certified call DID, read from state before and after it. Statuses, ordinal by id, where the id
    /// is absent before, or its Stacks rose, or its Remaining rose by more than 1e-9; then Heal when
    /// attackerHpAfter > attackerHpBefore + 1e-9; then Knockback when knockbackAfter > knockbackBefore + 1e-9.
    ///
    /// A refreshed status counts (Remaining rose): the blow re-applied it, which is a consequence worth
    /// drawing. A status merely ticking down does not. A status that vanished is not an outcome of the
    /// blow. The order is fixed so the bursts a hit draws are a pure function of the hit.
    public static List<ProcOutcome> Between(StatusVisualSnapshot before, StatusVisualSnapshot after,
                                            double attackerHpBefore, double attackerHpAfter,
                                            double knockbackBefore, double knockbackAfter)
    {
        var outcomes = new List<ProcOutcome>();
        foreach (var tag in after.ByTag.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var now = after.ByTag[tag];
            if (!before.TryGet(tag, out var was)
                || now.Stacks > was.Stacks
                || now.Remaining > was.Remaining + 1e-9)
                outcomes.Add(new ProcOutcome(Status, now.Tag));
        }
        if (attackerHpAfter > attackerHpBefore + 1e-9) outcomes.Add(new ProcOutcome(Heal, ""));
        if (knockbackAfter > knockbackBefore + 1e-9) outcomes.Add(new ProcOutcome(Knockback, ""));
        return outcomes;
    }
}

/// The two checks D16 runs, as pure functions of their inputs, so the loaded-data tests and the
/// synthetic acceptance cases (spec section 6, (b2) and (c)) call the SAME code rather than a second copy.
public static class WeaponFxChecks
{
    /// Coverage, both ways: effect types in `weaponEffectTypes` with no enchantments row (Missing), then
    /// rows naming a type not in the set (Stale). Each list ordinal-sorted.
    ///
    /// Missing is what makes "a new effect type is exactly one row" true: the type will not build until
    /// its row exists. Stale keeps the table from accreting rows for types nothing can load any more.
    public static (List<string> Missing, List<string> Stale) CoverageGaps(
        IEnumerable<string> weaponEffectTypes, WeaponFxConfig cfg)
    {
        var types = new SortedSet<string>(weaponEffectTypes, StringComparer.Ordinal);
        var missing = types.Where(t => !cfg.LendsElement.ContainsKey(t)).ToList();
        var stale = cfg.LendsElement.Keys.Where(k => !types.Contains(k))
            .OrderBy(k => k, StringComparer.Ordinal).ToList();
        return (missing, stale);
    }

    /// Agreement: each enchantment applied ALONE to a fresh `baseItemId` through EquipmentItem.ApplyEnchantment;
    /// for every element WeaponLook.For lends it, WeaponFxProbe.ObservedOutcomes must contain a status
    /// whose row is that element's colour family (SameColourFamily). One message per disagreement, naming
    /// the enchantment id, the lent word, the observed status words (or "none"), and the fix: one
    /// enchantmentOverrides row, or a mechanic that honours the element.
    ///
    /// Why observed and not mapped: the orchestrator maps every DoT element but fire, poison and bleed to
    /// burn, and applies "slow" whatever a slow's element says (fact 23). Lending the raw element would
    /// make a holy DoT read holy and proc orange. Running the real orchestrator means the check can never
    /// hold a second copy of that mapping, so a future change to the mechanic is checked the day it lands.
    public static List<string> Disagreements(string contentRoot,
        IEnumerable<(string Id, JsonObject Effect)> enchantments, WeaponFxConfig cfg, VisualRows rows,
        string baseItemId = "iron_shortsword")
    {
        var messages = new List<string>();
        var content = ProbeContent.For(contentRoot);

        foreach (var (id, effect) in enchantments)
        {
            EquipmentItem? item;
            lock (ProbeContent.Gate) item = content.Equipment.CreateEquipmentFromId(baseItemId);
            if (item is null)
                throw new ArgumentException($"no equipment item '{baseItemId}' is loaded from {contentRoot}",
                                            nameof(baseItemId));

            // ApplyEnchantment clones the effect it is given, so the caller's object is never shared.
            var (ok, reason) = item.ApplyEnchantment(id, id, effect);
            if (!ok)
            {
                messages.Add($"enchantment '{id}': could not be applied alone to {baseItemId} ({reason}), so " +
                             "what it lends could not be checked against what it does");
                continue;
            }

            var lent = WeaponLook.For(PlayerStrikes.DamageTags(item), item.Enchantments, cfg).Lent;
            if (lent.Count == 0) continue;   // claims nothing, so nothing can disagree

            var statuses = WeaponFxProbe.ObservedOutcomes(contentRoot, item)
                .Where(o => o.Kind == HitOutcome.Status)
                .Select(o => o.Word)
                .ToList();
            var observed = statuses.Count == 0 ? "none" : string.Join(", ", statuses);

            foreach (var word in lent)
            {
                if (!rows.TryGet(word, out var lentRow))
                {
                    messages.Add($"enchantment '{id}' lends '{word}', which has no visual row, while its hit was " +
                                 $"observed to apply: {observed}. Fix: one enchantmentOverrides row " +
                                 $"(\"{id}\": {{ \"lendsElement\": false }}) in weapon-fx.json, or a visual row " +
                                 $"for '{word}' and a mechanic that honours it.");
                    continue;
                }
                var agrees = statuses.Any(s => rows.TryGet(s, out var statusRow) && SameColourFamily(lentRow, statusRow));
                if (!agrees)
                    messages.Add($"enchantment '{id}' lends '{word}' to the weapon's look, but its hit was " +
                                 $"observed to apply: {observed} - not one colour family with '{word}', so the " +
                                 $"blade would promise one element and proc another. Fix: one enchantmentOverrides " +
                                 $"row (\"{id}\": {{ \"lendsElement\": false }}) in weapon-fx.json, or a mechanic " +
                                 $"that honours '{word}'.");
            }
        }
        return messages;
    }

    /// One colour family: the same archetype, and a distance <= 64 between the two rows' `hue` RGB
    /// triples (Euclidean, 0-255 components; frost/slow 55.9, lightning/burn 121.8, holy/burn 181.2).
    ///
    /// Not exact hue equality: frost_touch lends ice (frost) and really applies slow, whose row is a
    /// paler blue of the same deliberate archetype - that is the same promise, and an exact test would
    /// fail shipped content. 64 sits between the closest honest pair (55.9) and the closest dishonest
    /// one (121.8). The marked-failure row is never anyone's family.
    public static bool SameColourFamily(VisualRow a, VisualRow b)
    {
        if (a.IsMiss || b.IsMiss) return false;
        if (!string.Equals(a.Archetype, b.Archetype, StringComparison.Ordinal)) return false;
        double dr = a.Hue.R - b.Hue.R, dg = a.Hue.G - b.Hue.G, db = a.Hue.B - b.Hue.B;
        return Math.Sqrt(dr * dr + dg * dg + db * db) <= 64.0;
    }
}
