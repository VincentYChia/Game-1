using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

/// <summary>
/// D4 and D58: an item's grade as ONE rung on one ladder (0-4), quality first. The craft-quality word when the
/// item carries one; else the economy's 0-100 quality score through the points bands (EIP stores it beside the
/// word, fact 59); else the rarity, through the aliases, capped at 4. The glint flair reads the rung (an edge
/// glint from glint.minRung, its echo from glint.echoRung); silhouettes never do (tier carries shape, D17).
///
/// This is NOT WeaponGrade (WIS D18), which scales the swing effect by rarity and quality read apart; that
/// existing reading is kept unchanged and is O8's question. Two readings of one item's grade on two channels
/// (flair against swing amplitude) do not collide.
/// </summary>
public static class GradeRung
{
    /// <summary>The rung and where it came from ("quality", "qualityScore" or "rarity").</summary>
    public static (int Rung, string Source) For(EquipmentItem item, GearLooksConfig gear) => For(item, gear, null);

    /// <summary>As <see cref="For(EquipmentItem, GearLooksConfig)"/>, adding one notice to
    /// <paramref name="notices"/> for an unknown quality or rarity word, which is rung 0 (the neutral answer a
    /// grade can always draw: a glint is amplitude on an item that already reads, never its identity).</summary>
    public static (int Rung, string Source) For(EquipmentItem item, GearLooksConfig gear, ICollection<string>? notices)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Bonuses.TryGetPropertyValue("craft_quality", out var qn) && qn is JsonValue qv
            && qv.GetValueKind() == JsonValueKind.String)
        {
            var word = qv.GetValue<string>();
            if (gear.Rungs.Quality.TryGetValue(word, out var rq)) return (rq, "quality");
            notices?.Add($"[looks] {item.ItemId} has craft quality '{word}', which is not a rungs.quality word; drawn at rung 0");
            return (0, "quality");
        }
        if (item.Bonuses.TryGetPropertyValue("craft_quality_score", out var sn) && sn is JsonValue sv
            && TryNumber(sv, out var score) && score == Math.Floor(score) && Math.Abs(score) < int.MaxValue)
            return (FromQualityPoints((int)score, gear), "qualityScore");

        var rarity = item.Rarity ?? "";
        if (gear.RarityAliases.TryGetValue(rarity, out var alias)) rarity = alias;
        if (gear.Rungs.Rarity.TryGetValue(rarity, out var rr)) return (rr, "rarity");
        notices?.Add($"[looks] {item.ItemId} has rarity '{item.Rarity}', which is not a rungs.rarity word; drawn at rung 0");
        return (0, "rarity");
    }

    /// <summary>The rung of the last qualityBands row whose threshold is at or below <paramref name="points"/>
    /// (0-24 0, 25-49 1, 50-74 2, 75-89 3, 90+ 4 on the shipped file, RewardCalculator.QualityTier's bands); 0
    /// below the first row.</summary>
    public static int FromQualityPoints(int points, GearLooksConfig gear)
    {
        var rung = 0;
        foreach (var band in gear.Rungs.QualityBands)
            if (band.Points <= points) rung = band.Rung;
        return rung;
    }

    /// <summary>A JSON number however it was made: parsed from a file (a JsonElement, which converts to any numeric
    /// type) or written by code (JsonValue.Create(62), which converts only to its own type). The economy writes
    /// the score as an int in code (EIP:483-484) and a save reads it back from text, so both must be accepted.</summary>
    internal static bool TryNumber(JsonValue v, out double d)
    {
        if (v.GetValueKind() != JsonValueKind.Number) { d = 0; return false; }
        if (v.TryGetValue(out d)) return true;
        if (v.TryGetValue<int>(out var i)) { d = i; return true; }
        if (v.TryGetValue<long>(out var l)) { d = l; return true; }
        if (v.TryGetValue<float>(out var f)) { d = f; return true; }
        if (v.TryGetValue<decimal>(out var m)) { d = (double)m; return true; }
        return false;
    }
}
