namespace Game1.Core.Looks;

// F9 (audit MOD-A, 2026-11-28; PLAN_DELTA row F9: "One SurfaceColour resolver ... before W7"): worn (PieceBuilder's
// private RoleSurfaceColour) and held (HeldBuilder.RoleColourOf) each kept their own copy of "a surface word's colour
// through the colour model", with different rules (worn resolved straight to a hex+mat pair and bottomed out fixed
// words itself; held kept the resolved RoleColour object, left a fixed word unresolved for the caller, and let a
// colour ROLE be named directly, never just a surfaceRoles WORD, so a part could ask for "accentMetal" itself). Had
// W7 (the worn modifier-stack adapter) arrived first, it would have needed the same resolution a third time. This
// file is read apart from the law over every palette role (PLAN_DELTA row F9's done-when): the SAME word and
// material colour the SAME on worn and held, because both builders now call this one function.
//
// THE RULE (material-palette.json's surfaceRoles and roles tables, PROPOSAL 3.4 item 3): a surface WORD either
// names a colour ROLE (through surfaceRoles[word].colour) or a FIXED identity colour (surfaceRoles[word].fixed); a
// word that is not a surfaceRoles entry but IS itself a role of the palette's roles table (a part or a class slot
// naming a colour role directly, such as accentMetal on a guard or a pommel) is that role; "hum" is the one
// exception kept for the legacy part lists (D21-era data): a hum is a REGION of the item's own surface, never a role
// of its own, so it is read as an alias of the palette's FIRST surfaceRoles word (today "body"), from THIS palette
// (not a hardcoded built-in one, which GearGrammar.SurfaceRoles would have been), so a fixture palette whose first
// surfaceRoles word is not "body" still resolves hum correctly. Everything else that is neither a surfaceRoles word
// nor a roles word resolves to nothing (the caller's miss, D21).
public static class SurfaceColour
{
    /// <summary>
    /// One surface word's resolution: either a colour <see cref="Role"/> (resolved through the item's derived
    /// colourway) or a <see cref="Fixed"/> identity word (the palette's <c>fixed</c> table, or "void"), never both; and
    /// the colourway's notices for that role alone (empty for a fixed word or an unresolved word).
    /// </summary>
    public readonly record struct Result(RoleColour? Role, string? Fixed, IReadOnlyList<string> Notices)
    {
        /// <summary>Neither a role nor a fixed word: the word is not one this palette bakes (the caller's miss).</summary>
        public static readonly Result None = new(null, null, Array.Empty<string>());
    }

    /// <summary>
    /// Resolves <paramref name="word"/> for an item of <paramref name="material"/> against <paramref name="palette"/>.
    /// Pure: reads only the palette and the material, never an item id (PLAN_DELTA section 3).
    /// </summary>
    public static Result Resolve(string word, string material, MaterialPaletteConfig palette)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(palette);
        string? colour;
        if (word == "hum")
            colour = palette.SurfaceRoleWords.Count > 0 && palette.SurfaceRoles.TryGetValue(palette.SurfaceRoleWords[0], out var body)
                ? body.Colour : null;
        else if (palette.SurfaceRoles.TryGetValue(word, out var row))
        {
            if (row.Fixed is { } fixedWord) return new Result(null, fixedWord, Array.Empty<string>());
            colour = row.Colour;
        }
        else colour = palette.Roles.ContainsKey(word) ? word : null;
        if (colour is null) return Result.None;
        var cw = palette.ColourwayFor(material);
        return new Result(cw[colour], null, cw.NoticesFor(colour).ToArray());
    }
}
