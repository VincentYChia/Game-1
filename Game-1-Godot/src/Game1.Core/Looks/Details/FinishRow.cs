namespace Game1.Core.Looks;

/// <summary>
/// Q3, "more polished" (D121; people spec 3.7.8, 3.7.10 <c>finish</c>, 5.12.6): a shading class's roughness, specular
/// and metal at a tier, <c>lerp(raw, polished, q)</c> - metal runs from 0.58 / 0.40 / 0.70 at T1 (hammer-finished) to
/// 0.24 / 0.64 / 0.90 at T4 (a mirror). Assembly writes the result into CUSTOM0.g, CUSTOM0.b and CUSTOM1.a per piece
/// (LookAssembler, F2d) and HeldBuilder writes the same bytes on held items (WE), so a tier change costs no meshing,
/// and the shared row is READ by both tracks, never copied (spec 3.9.11.3).
///
/// Finish is tier; the glint is grade; neither reads the other (C4). Finish never touches albedo, so the material
/// read and T33's albedo gates stand (C8, C9). Foundation-owned: F1c froze the signature (spec 4.8), F2a fills it.
/// </summary>
public static class FinishRow
{
    /// <summary>The finish of <paramref name="matClass"/> (a key of <c>finish</c>: metal, vinyl, matte, gloss, crystal)
    /// at <paramref name="tier"/>. A class with no row throws: an unfinished surface is a load-time gap, never a
    /// plausible default.</summary>
    public static (float Rough, float Spec, float Metal) For(string matClass, int tier, GearDetailsConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        var q = TierQuality.Q(tier);
        if (!cfg.Finish.TryGetValue(matClass, out var row))
            throw new KeyNotFoundException($"no finish row for shading class '{matClass}' (gear-details.json finish has " +
                                           $"{string.Join(", ", cfg.Finish.Keys.OrderBy(k => k, StringComparer.Ordinal))}); " +
                                           "an unfinished surface is a load-time gap, never a plausible default");
        // One law: the tier's q and TierQuality's exact-ended lerp, in double, rounded ONCE to float. So T1 and T4 are
        // the file's raw and polished triples exactly, and the bytes assembly writes are equal on every machine.
        return ((float)TierQuality.Lerp(row.Raw.Rough, row.Polished.Rough, q),
                (float)TierQuality.Lerp(row.Raw.Spec, row.Polished.Spec, q),
                (float)TierQuality.Lerp(row.Raw.Metal, row.Polished.Metal, q));
    }
}
