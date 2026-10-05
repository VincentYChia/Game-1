using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

/// <summary>
/// D56's fourth route to an item's material: what its recipe is mostly made of. No item carries a material
/// field ([R2] 2), and an itemId's first token names one only when the content author happened to start the id
/// with it ("iron_boots" does, "composite_longbow" does not), so the recipe is the last honest source before
/// "unknown". Built once at boot from the loaded recipes (spec 4.2) and held in the LookContext.
/// </summary>
public static class MaterialHints
{
    /// <summary>
    /// For every recipe, the quantity of each input summed by material word - a materialId maps through
    /// recipeInputMaterial.ids, else by stripping the first matching suffix and reading the rest as a
    /// materialTokens token, else not at all - and the output's hint is the word with the largest sum, ties to the
    /// ordinal-smallest word. Recipes are walked in ordinal RecipeId order and the FIRST recipe for an output
    /// wins, so a second recipe for one output can never make the hint depend on load order. A recipe none of
    /// whose inputs maps gives no hint.
    /// </summary>
    public static IReadOnlyDictionary<string, string> FromRecipes(RecipeDatabase db, GearLooksConfig gear)
    {
        ArgumentNullException.ThrowIfNull(db);
        var hints = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var recipe in db.Recipes.Values.OrderBy(r => r.RecipeId, StringComparer.Ordinal))
        {
            if (recipe.OutputId.Length == 0 || hints.ContainsKey(recipe.OutputId)) continue;
            var sums = new SortedDictionary<string, double>(StringComparer.Ordinal);
            if (recipe.Inputs is JsonArray inputs)
                foreach (var input in inputs.OfType<JsonObject>())
                {
                    var id = Str(input, "materialId");
                    var material = MaterialOfInput(id, gear);
                    if (material is null) continue;
                    sums[material] = sums.GetValueOrDefault(material) + Num(input, "quantity");
                }
            if (sums.Count == 0) continue;
            // SortedDictionary walks in ordinal order, and only a strictly larger sum replaces the best, so a tie
            // keeps the ordinal-smallest word.
            string? best = null;
            var bestSum = double.NegativeInfinity;
            foreach (var (word, sum) in sums)
                if (sum > bestSum) { best = word; bestSum = sum; }
            hints[recipe.OutputId] = best!;
        }
        return hints;
    }

    /// <summary>A recipe input's material word: ids first, then a stripped suffix read as a token; null when
    /// neither names one (an input that is not a material, such as a gem or a potion, says nothing).</summary>
    public static string? MaterialOfInput(string materialId, GearLooksConfig gear)
    {
        if (string.IsNullOrEmpty(materialId)) return null;
        if (gear.RecipeInputMaterial.Ids.TryGetValue(materialId, out var direct)) return direct;
        foreach (var suffix in gear.RecipeInputMaterial.Suffixes)
            if (materialId.EndsWith(suffix, StringComparison.Ordinal))
                return gear.MaterialTokens.TryGetValue(materialId[..^suffix.Length], out var token) ? token : null;
        return null;
    }

    private static string Str(JsonObject o, string key)
        => o.TryGetPropertyValue(key, out var n) && n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : "";

    private static double Num(JsonObject o, string key)
        => o.TryGetPropertyValue(key, out var n) && n is JsonValue v && GradeRung.TryNumber(v, out var d) ? d : 0;
}
