using Game1.Core.Looks;

namespace Game1.Godot;

// Engine-free, like SurfaceChart.cs beside it: only Game1.Core.Looks types, no GD.* call, no Node, no clock, no RNG.
// Linked into Game1.Visual.Tests by that project's own `scripts\people\*.cs` wildcard the moment this file exists (its
// csproj's own comment: "a people file added under scripts/people/ is under test the moment it exists, while the
// engine half in scripts/people/godot/ ... can never be linked here").
//
// CR5-fix (independent review of S2.CR5, finding 2, minor: "BuildWornFinish and DetailMaterialFor have no automated
// test coverage anywhere in the repo ... the row's only verification was a one-off console app ... not checked in and
// not re-runnable"). CR5 first landed this method's body inside PersonBody.cs, which is deliberately linked into no
// test project (it is a Node3D script under scripts/people/godot/, so the Godot source generators need the partial
// class - PersonBody.cs's own header comment says so). Moving the pure math here, where SurfaceChart.cs already proves
// the seam works, gets it under a real, permanent xunit fixture (WornFinishBuilderTests.cs) instead of a scratch
// console app. PersonBody.cs's DetailMaterialFor is still the one real-gameplay caller (it now calls
// WornFinishBuilder.BuildWornFinish instead of hosting the method itself); nothing about when or how it is called
// changed.

/// <summary>
/// CR5 (the owner's 2026-12-09 catalog review): the look's own F4 finish tables for a WORN mesh - the same mechanism
/// HeldBuilder.cs already threads for held items (its Ctx.Finish) - built from <see cref="LookRecipe.Pieces"/>' own
/// <see cref="LookPiece.Tier"/> and <see cref="LookPiece.Material"/>, with no new plumbing (PersonBody.cs's
/// DetailMaterialFor already receives the look). Reaching rarity and element needs the full worn modifier-stack adapter
/// at Game1.Core.Looks.GearLook.cs's one production call site (not this row's Files; filed as request CR5-1), so this
/// is the honest floor: tier alone.
/// </summary>
internal static class WornFinishBuilder
{
    /// <summary>
    /// CR5-fix (independent review finding 1, BLOCKER): the GEAR surface families - gear-details.json's own
    /// <c>surfaces</c> table (metal, mail, leather, cloth, quilted, wool, fur, wood, horn, crystal, bare), the complete
    /// gear side of SurfaceChart.SubClasses - that <see cref="BuildWornFinish"/> binds the look's one non-identity
    /// finish slot to.
    ///
    /// `skin` (SurfaceChart.cs: "the composed body's own surface") and `membrane` (the Solteria wing surface,
    /// material-palette.json's <c>membranes</c>) are DELIBERATELY ABSENT, and so are the two spare codes and the marked
    /// one: CR5's first build bound EVERY family in <see cref="LookFinish.Families"/>
    /// (<c>Enumerable.Repeat(1, LookFinish.Families)</c>), and the shader's tarnish and glimmer terms are gated only by
    /// AO/edge data (PeopleShaders.cs DetailFragment: tarnish's strength `pd_ta` reads the slot's `pd_k1.w` against AO
    /// alone; glimmer's strength `pd_gl` reads the slot's `pd_k0.z` against the exposed-edge distance `pd_z` alone),
    /// never by METALLIC - so a villager's bare forearm
    /// (the `skin` family) or a Solteria's wing membrane drew the gear piece's own tarnish colour and glimmer, which
    /// gear-details.json's own `surfaces` table (confirmed read: it lists exactly these eleven, never skin or membrane)
    /// says they are not. Named explicitly here, not "every index but 11 and 12", so a future SurfaceChart family
    /// addition is a deliberate decision at this list, never a silent inclusion.
    /// </summary>
    internal static readonly string[] GearSurfaceFamilies =
        ["metal", "mail", "leather", "cloth", "quilted", "wool", "fur", "wood", "horn", "crystal", "bare"];

    /// <summary>
    /// The look's finish tables, built from the SAME material-palette.json table the held path already reads
    /// (HeldBuilder.Ctx.Finish's held share bakes a role's colour through MaterialPaletteConfig.Materials and
    /// FinishSlot.LiftedToward too) - never a second copy of that reading. Null (the caller then passes no
    /// <c>finish:</c>, and the shader falls back to <see cref="LookFinish.Identity"/> exactly as before CR5) for a look
    /// with no palette loaded, or with no TIERED piece at all (every legacy kit piece, <see cref="LookPiece.Tier"/> 0):
    /// a look of only legacy pieces is unaffected, and so is every held item, since neither reads this method.
    ///
    /// TIER. <paramref name="look"/>'s own highest worn <see cref="LookPiece.Tier"/> (1-4) selects the ONE non-identity
    /// slot's strength through <see cref="LookFinish.Tiers"/>, PROPOSAL 3.5's own cumulative table
    /// (visual-modifiers.json <c>tier.finish.t2</c>/<c>t3</c>/<c>t4</c>, each row's own strength law firing at and above
    /// its tier so a T4 item carries T2's, T3's and T4's effects together): variation.amount x1/0.75/0.5/0.4 of the base
    /// (A3's floor; LookFinishTests holds it), wear.tarnish 0.6/0.35/0.15/0.05 (base 0.6, the t2/t3/t4 rows' own
    /// cumulative <c>mul</c>), glimmer.strength 0/0.2/0.6/0.8 (base 0.8, the same rows' cumulative <c>add</c>),
    /// glimmer.sparkleDensity 0/0/0/0.5 (T4's own <c>add</c>, read directly: a density, not a ratio of a base).
    /// variation.amount's base 0.08 is PROPOSAL 4.5's ("the base +-8% of value", <see cref="FinishSlot.Variation"/>'s
    /// own doc). Edge wear and film are left at the identity: their tier rows select by surface ROLE (accentMetal, an
    /// edge host), which needs a per-role INK binding this method has none of yet (the fuller modifier-stack wiring W7/
    /// LANE-B would carry it); flagged as a follow-up, not guessed at here (request CR5-1).
    ///
    /// MATERIAL. The tiered piece's own <see cref="MaterialPaletteConfig.Materials"/> row (by
    /// <see cref="LookPiece.Material"/>, the very row <see cref="SurfaceColour.Resolve"/> and HeldBuilder.RoleColourOf
    /// both read): when it carries an F0 (a metal), the slot lifts toward that metal's OWN physical reflectance through
    /// <see cref="FinishSlot.LiftedToward"/>, which calls <see cref="MetalLift.Of"/> - the one rule, never duplicated.
    /// The tarnish colour is that same material's own albedo, darkened: a value-only approximation, because the
    /// authored rust/verdigris hue (material-palette.json's <c>_recipeMaterials</c>) is keyed by the CONTENT material
    /// id, which <see cref="LookPiece"/> does not carry (only the already-resolved palette swatch key); a follow-up
    /// that threads the content material id this far would read the authored hue instead of this approximation
    /// (request CR5-1).
    ///
    /// FAMILY BINDING. The one non-identity slot is bound only to <see cref="GearSurfaceFamilies"/> (CR5-fix finding
    /// 1): every other family (skin, membrane, the spares, the marked code) keeps slot 0, the identity, exactly as it
    /// read before CR5.
    /// </summary>
    internal static LookFinish? BuildWornFinish(LookRecipe look, MaterialPaletteConfig? palette)
    {
        ArgumentNullException.ThrowIfNull(look);
        if (palette is null) return null;
        var tier = 0;
        string? material = null;
        foreach (var p in look.Pieces)
        {
            if (p.Tier <= 0 || p.Tier < tier) continue;
            tier = p.Tier;
            if (p.Material.Length > 0) material = p.Material;
        }
        if (tier <= 0) return null;
        tier = Math.Clamp(tier, 1, 4);

        var slot = FinishSlot.Identity with { Variation = 0.08f, Glimmer = 0.8f, Tarnish = 0.6f };
        if (material is not null && palette.Materials.TryGetValue(material, out var sw))
        {
            var (tr, tg, tb) = SrgbToLinear(LookColor.FromHex(sw.Hex).ScaleValue(0.4));
            slot = slot with { TarnishR = tr, TarnishG = tg, TarnishB = tb };
            if (sw.F0 is { } f0) slot = slot.LiftedToward(sw.Hex, f0);
        }

        var familySlots = new int[LookFinish.Families];
        foreach (var family in GearSurfaceFamilies) familySlots[SurfaceChart.SubClassOf(family)] = 1;

        var finish = LookFinish.Identity with
        {
            Slots = [FinishSlot.Identity, slot],
            FamilySlots = familySlots,
            Tiers =
            [
                new TierTerms(Variation: 1f, Tarnish: 1f, Glimmer: 0f, Sparkle: 0f),
                new TierTerms(Variation: 0.75f, Tarnish: 0.583333f, Glimmer: 0.25f, Sparkle: 0f),
                new TierTerms(Variation: 0.5f, Tarnish: 0.25f, Glimmer: 0.75f, Sparkle: 0f),
                new TierTerms(Variation: 0.4f, Tarnish: 0.083333f, Glimmer: 1f, Sparkle: 0.5f),
            ],
        };
        finish.Validate();
        return finish;
    }

    /// <summary>sRGB [0, 1] to linear light (IEC 61966-2-1): the one conversion this method needs for the tarnish
    /// colour (<see cref="FinishSlot"/>'s own doc: "linear: rust, verdigris, steel bloom"); <see cref="MetalLift"/>
    /// keeps its own copy private, so this is not a second home for the formula, only a second CALLER of the one
    /// standard transfer function.</summary>
    private static (float R, float G, float B) SrgbToLinear(LookColor c)
    {
        static float Lin(double u) => (float)(u <= 0.04045 ? u / 12.92 : Math.Pow((u + 0.055) / 1.055, 2.4));
        return (Lin(c.R), Lin(c.G), Lin(c.B));
    }
}
