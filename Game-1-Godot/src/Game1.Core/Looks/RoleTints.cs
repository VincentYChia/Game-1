using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

/// <summary>
/// D15 and section 3.5 "tint": the villager underlayer colour is a function of the ROLE alone - one colour per
/// role - so two NPCs of one role always wear one tint (NpcLookTests.OneTintPerRole), whatever their own
/// sprite_color, which is a free marker colour (fact 60) and is never read. Built once at boot (it is held in the
/// LookContext); <see cref="Mute"/> is D20's muted transform, applied by NpcLook on top.
/// </summary>
public static class RoleTints
{
    /// <summary>
    /// Role to "#RRGGBB", BEFORE muting. A role that some village template names through the templateName role rule
    /// (Villager to resident, Farmer, Guard, Merchant, Scholar) takes that template's sprite_color with its HSV value
    /// set to tint.value (0.42): the template colours are pale (luma about 0.63) and would fail T5's edge contrast
    /// on noon grass, so their hue and saturation are kept and only the value is lowered. Any other role takes
    /// tint.fallback[role] AS WRITTEN (spec 4.5 step 6: "the role's template colour at value 0.42, else the role's
    /// fallback"; the two shipped fallbacks were authored dark). When two templates name one role, the first in the
    /// file wins. A role with neither is the dev marker's magenta plus one notice: an absent tint is a visible miss
    /// (D21), never a borrowed plausible colour. <paramref name="villageConfig"/> is village-config.JSON (null: every
    /// role takes its fallback).
    /// </summary>
    public static (IReadOnlyDictionary<string, string> Tints, IReadOnlyList<string> Notices) Build(
        NpcLooksConfig npc, JsonNode? villageConfig)
    {
        var notices = new List<string>();
        var tints = new Dictionary<string, string>(StringComparer.Ordinal);
        var byName = npc.RoleRules.Where(r => r.Source == "templateName").SelectMany(r => r.Map)
                        .GroupBy(kv => kv.Key, StringComparer.Ordinal)
                        .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

        if (villageConfig is JsonObject vc && vc.TryGetPropertyValue("npc_templates", out var tn) && tn is JsonArray templates)
            foreach (var t in templates.OfType<JsonObject>())
            {
                var name = t.TryGetPropertyValue("name", out var nn) && nn is JsonValue nv && nv.GetValueKind() == JsonValueKind.String
                    ? nv.GetValue<string>() : null;
                if (name is null || !byName.TryGetValue(name, out var role) || role is null || tints.ContainsKey(role)) continue;
                if (!TryRgb(t, out var colour))
                {
                    notices.Add($"[looks] village template '{name}' has no usable sprite_color; role '{role}' takes its fallback tint");
                    continue;
                }
                tints[role] = colour.WithValue(npc.Tint.Value).ToHex();
            }

        var roles = npc.Presets.Keys.Append(npc.FallbackRole).Distinct(StringComparer.Ordinal);
        foreach (var role in roles)
        {
            if (tints.ContainsKey(role)) continue;
            if (npc.Tint.Fallback.TryGetValue(role, out var fb)) tints[role] = fb;
            else
            {
                tints[role] = npc.DevMarker.Color;
                notices.Add($"[looks] role '{role}' has no village template and no tint.fallback; its underlayer is drawn in the miss colour");
            }
        }
        return (tints, notices);
    }

    /// <summary><see cref="Build"/> over &lt;contentRoot&gt;/Definitions.JSON/&lt;tint.templateFile&gt;. A missing root or
    /// an unreadable file is one notice and the fallbacks; nothing throws.</summary>
    public static (IReadOnlyDictionary<string, string> Tints, IReadOnlyList<string> Notices) Load(string? contentRoot, NpcLooksConfig npc)
    {
        JsonNode? village = null;
        string? problem = null;
        if (contentRoot is null) problem = "no content root";
        else
        {
            var path = Path.Combine(contentRoot, "Definitions.JSON", npc.Tint.TemplateFile);
            try { village = JsonNode.Parse(File.ReadAllText(path)); }
            catch (Exception e) { problem = $"{path} would not load ({e.GetType().Name})"; }
        }
        var (tints, notices) = Build(npc, village);
        if (problem is null) return (tints, notices);
        var all = new List<string> { $"[looks] {problem}: the village template tints are unavailable, so every role takes its fallback tint" };
        all.AddRange(notices);
        return (tints, all);
    }

    /// <summary>D20: HSV saturation times muted.saturation (0.55), capped at muted.maxSaturation (0.45); value and
    /// hue kept, so edge contrast (T5) is unchanged and a villager is never as saturated as the most saturated
    /// player material (T9).</summary>
    public static string Mute(string hex, MutedRule rule)
    {
        var (h, s, v) = LookColor.FromHex(hex).ToHsv();
        var target = Math.Min(s * rule.Saturation, rule.MaxSaturation);
        // The result is written as 8-bit "#RRGGBB", and rounding each channel can put a colour muted to exactly the
        // cap a hair above it (pure red muted to 0.45 prints as 0.451). The cap is a promise T9 checks on the baked
        // colour, so the saturation steps down by one 8-bit level until the printed colour keeps it.
        var muted = LookColor.FromHsv(h, target, v).ToHex();
        for (var i = 0; i < 4 && LookColor.FromHex(muted).ToHsv().S > rule.MaxSaturation && target > 0; i++)
        {
            target = Math.Max(0, target - 1.0 / 255.0);
            muted = LookColor.FromHsv(h, target, v).ToHex();
        }
        return muted;
    }

    private static bool TryRgb(JsonObject template, out LookColor colour)
    {
        colour = default;
        if (!template.TryGetPropertyValue("sprite_color", out var sc) || sc is not JsonArray a || a.Count != 3) return false;
        var c = new double[3];
        for (var i = 0; i < 3; i++)
        {
            if (a[i] is not JsonValue v || !GradeRung.TryNumber(v, out var d) || d < 0 || d > 255) return false;
            c[i] = d / 255.0;
        }
        colour = new LookColor(c[0], c[1], c[2]);
        return true;
    }
}
