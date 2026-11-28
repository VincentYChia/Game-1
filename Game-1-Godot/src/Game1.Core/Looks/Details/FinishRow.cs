namespace Game1.Core.Looks;

/// <summary>
/// Q3, "more polished" (D121; people spec 3.7.8, 3.7.10 <c>finish</c>, 5.12.6): a shading class's roughness, specular
/// and metal at a tier, <c>lerp(raw, polished, q)</c> - metal runs from 0.58 / 0.40 / 0.80 at T1 (hammer-finished, its
/// scale a dark metallic skin) to 0.24 / 0.64 / 0.60 at T4 (a polish whose clear lobe shows). FW1 (the joint window's
/// item 3): JF's row raised metal with tier (0.70 to 0.90), and on the palette's dark metals (C9: albedo stays in its
/// value band) a more metallic, smoother surface shows less of its own value and more of the sky's dark lower half,
/// so T4 read DARKER than T3 at every elevated view (the details sheet, one cylinder at a time, 2.2 tiles from 22
/// degrees above: 73.7, 67.9, 60.9, 53.1 luma). Falling metal with falling roughness holds or lifts the value with tier
/// at every view measured (69.4, 69.6, 70.0, 71.5 there; level, 45 degrees above and eye8 all rising): polish reads
/// brighter and sharper, never darker, with no albedo raised. The dielectric rows were held to the same check: matte
/// keeps its roughness (cloth does not polish; its tier is its weave and ornament) and gains specular, leather polishes
/// to spec 5.12.7's boiled 0.55 with specular to 0.50, and gloss to 0.30 with 0.70, each rising in every view. Assembly writes the result into CUSTOM0.g, CUSTOM0.b and CUSTOM1.a per piece
/// (LookAssembler, F2d) and HeldBuilder writes the same bytes on held items (WE), so a tier change costs no meshing,
/// and the shared row is READ by both tracks, never copied (spec 3.9.11.3).
///
/// FW3b (the owner's CP1 answer "polished-metal-sky", 2026-10-16: "Real metal plus a ground reflection for gear only"):
/// FW1's falling metalness was a fix for the LIGHT, not for the metal - a mirror shows its surroundings and the game's
/// lower sky is flat grey. The people shaders now give a metal the sunlit ground to reflect below the horizon
/// (material-palette.json groundReflection; PeopleShaders' GroundFragment), so metal is real metal again and RISES with
/// polish: 0.58 / 0.40 / 0.85 at T1 to 0.24 / 0.64 / 1.00 at T4 (steel_longsword T2 0.47 / 0.48 / 0.90). Measured on the
/// gear sheet one cylinder at a time, 22 degrees above: 87.7, 90.3, 93.9, 98.4 luma (FW1's row: 69.4 to 71.5), rising in
/// all four views; with the reflection held off the same row falls to 44.6 at T4 (the dark mirror, 13 errors), which is
/// why the two ship together. Mail keeps its own family row (metal 0.85).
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

    /// <summary>
    /// FW1: the finish of a surface of <paramref name="family"/> in shading class <paramref name="matClass"/> at
    /// <paramref name="tier"/>: the family's own row (<c>finishByFamily</c>: mail) when it has one, else its class's
    /// (<see cref="For(string, int, GearDetailsConfig)"/>). One law, the same lerp: a mail hauberk of steel reads mail's
    /// response, a steel plate the metal row, so the two read apart by their response and never by a recolour (B2).
    /// </summary>
    public static (float Rough, float Spec, float Metal) For(string matClass, int tier, GearDetailsConfig cfg, string? family)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        if (family is null || !cfg.FinishByFamily.TryGetValue(family, out var row)) return For(matClass, tier, cfg);
        var q = TierQuality.Q(tier);
        return ((float)TierQuality.Lerp(row.Raw.Rough, row.Polished.Rough, q),
                (float)TierQuality.Lerp(row.Raw.Spec, row.Polished.Spec, q),
                (float)TierQuality.Lerp(row.Raw.Metal, row.Polished.Metal, q));
    }

    /// <summary>
    /// F3 (PLAN row F3, "named finish rows ... tier moves a row's parameters"; PROPOSAL 3.2 step 8, 3.4 item 7: "finish is
    /// part of each role's identity"): the finish of a NAMED finish id at <paramref name="tier"/>, with its clearcoat. One
    /// id space over two tables, each number in one home: material-palette.json <c>finishes</c> (polished, brushed, lacquer,
    /// oxidized, blued, gilded, blackened) first, then gear-details.json's family rows (<c>mail</c>) and class rows
    /// (<c>metal</c>, <c>vinyl</c>, <c>matte</c>, <c>gloss</c>, <c>crystal</c>), which keep exactly the numbers
    /// <see cref="For(string, int, GearDetailsConfig)"/> gives (so a role whose finish is its class reads what assembly
    /// writes today). The tier moves the row by the same exact-ended lerp; the clearcoat of a named row holds at every tier
    /// (lacquer coats a T1 piece too: PROPOSAL 4.5), and a class or family row has none. An id in neither table throws: an
    /// unfinished surface is a load-time gap, never a plausible default.
    /// </summary>
    public static (float Rough, float Spec, float Metal, float Clearcoat) ForNamed(string finish, int tier, MaterialPaletteConfig palette,
                                                                                   GearDetailsConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(finish);
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(cfg);
        var q = TierQuality.Q(tier);
        if (palette.Finishes.TryGetValue(finish, out var named))
            return ((float)TierQuality.Lerp(named.Raw.Rough, named.Polished.Rough, q),
                    (float)TierQuality.Lerp(named.Raw.Spec, named.Polished.Spec, q),
                    (float)TierQuality.Lerp(named.Raw.Metal, named.Polished.Metal, q), (float)named.Clearcoat);
        if (cfg.FinishByFamily.ContainsKey(finish) || cfg.Finish.ContainsKey(finish))
        {
            var (r, s, m) = cfg.FinishByFamily.ContainsKey(finish) ? For("metal", tier, cfg, finish) : For(finish, tier, cfg);
            return (r, s, m, 0f);
        }
        throw new KeyNotFoundException($"no finish row '{finish}' (material-palette.json finishes has " +
                                       $"{string.Join(", ", palette.Finishes.Keys.OrderBy(k => k, StringComparer.Ordinal))}; gear-details.json " +
                                       $"finish and finishByFamily have {string.Join(", ", cfg.Finish.Keys.Concat(cfg.FinishByFamily.Keys).OrderBy(k => k, StringComparer.Ordinal))}); " +
                                       "an unfinished surface is a load-time gap, never a plausible default");
    }

    /// <summary>F3: every finish id <see cref="ForNamed"/> resolves, ordinal-sorted: the palette's named rows, the family
    /// rows and the class rows. Two tables naming one id is a lint failure
    /// (ColourModelTests.TheNamedFinishRowsShareOneIdSpaceWithTheClassRows): an id must mean one row.</summary>
    public static IReadOnlyList<string> Ids(MaterialPaletteConfig palette, GearDetailsConfig cfg)
        => palette.Finishes.Keys.Concat(cfg.FinishByFamily.Keys).Concat(cfg.Finish.Keys).Distinct(StringComparer.Ordinal)
                  .OrderBy(k => k, StringComparer.Ordinal).ToList();
}
