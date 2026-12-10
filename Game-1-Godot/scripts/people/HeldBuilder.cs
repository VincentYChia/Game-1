using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.14.1; D27, D142, D144, D168, D175, D176): no Godot node, no GD.* call, no
// clock, no RNG; linked into both visual test projects by the scripts/people/*.cs wildcard. WE0 scaffolded it from frozen
// F1 (spec 14.1.5); WE2a wrote it (sword_1h end to end); WE2b proves it on every chassis.
//
// WHY THE BUILDER IS THIN. The held grammar (Core, HeldGrammar.Compose) decides everything an item IS - its parts, seats,
// anchors, bound modules, INK records, sign and finish - as data; this file only turns that data into meshes with the
// machinery every body already uses: each HeldPart's CBS part through the loaded BodyConfig's ParsePart, one DETAIL-only
// recipe on the root (so every vertex belongs to exactly one part and part-surface charts never tear, fact 140), the
// shared DetailBuilder for the bound modules (one generic emitter per kind, the held kinds in DetailBuilder.Weapons.cs),
// the shared SurfaceChart for the per-vertex channels, and the Foundation's level switches for V (F2c). No per-class
// code, no per-kind geometry: a new class, form or kind is a row of weapon-parts-*.json and reaches the mesh through here
// unchanged (D132, D159).
//
// WHAT WE2a ADDED BESIDE RW'S SKETCH (each one a reason, written where it is used):
// - THE HELD ANCHOR FIELD (HeldField below). Compose places every kind and seats the next one on the anchors it
//   publishes, but HeldSpec carries only the anchors the ENGINE reads (the off grip, the edge, the hum, the glyph path, the
//   cartouche, the throat); the rings, edges, paths, points and faces the bound modules sit on are derived here, last,
//   from the parsed geometry (D112: "derived last"), one anchor field per kind instance (RW fix 13). A POINT, RING or FACE
//   is placed where its kind's row writes it (HeldKindRow.Anchors, in the kind's box units), mapped into the item frame by
//   the INVERSE of the composer's one geometric operation (spec 3.9.12.3: centres by (L, T, W), centrelines isotropically
//   by L, then the seat translation) recovered from the kind's own placed part - never re-derived from a class box, so
//   the builder can never disagree with a trait scale, a form factor or a tier length the composer applied. A covering
//   kind (the over law) places its anchors at arc fractions of its own centreline, as the composer does. A PATH or a
//   declared EDGE (blade, cartouche; review-2 note N8) has no single position and is sampled on the kind's own loft. Every
//   anchor a later-mounted part buries is moved (a ring) or trimmed (a path, an edge) until it is exposed: a ferrule under
//   the guard, a wrap inside the pommel or a fuller under the ricasso would be detail nobody can see.
// - THE CHART PER PART. SurfaceChart.Build takes ONE surface family and one record list per call, and its vertex pass
//   tests every record against every vertex by chart (u, v) alone; a sword is metal, leather and wood at once, and one
//   chart call would hand the leather grip the blade's planish and a band drawn at s 0.08 on the blade to the grip's
//   vertices at the same v. So Channels charts each part (grouped when the family, records and edges are equal) with its
//   own family, its own field record (InkRegions.FieldEverywhere, one per drawing: note N16) and the bounded records
//   written on it, and copies only that part's vertices: SurfaceChart's math, unchanged, run where it is exact.
// - THE TIP SECTION ("tipSec", WE1-fix): a CBS loft has one superN, so the composer writes the point kind's own section
//   (the needle's diamond) as data on the loft; it is meshed here by re-placing every ring vertex past s0 on the tip
//   section at the same eccentric angle, blended over a short run before s0, so the part stays ONE part with one chart.
// - THE SECTION CREASE (w.crease: ridge from T3, ridge and edges at T4; spec 3.9.11.2): the crease-loop switch splits a
//   normal only above 35 degrees, and a blade's ridge is a dihedral of about 11 degrees (a 0.009-thick, 0.093-wide
//   section), so the switch alone never draws it. "Appears sharper" is the light breaking along the ridge, so at V the
//   blank's ridge (and at T4 its edges) is split explicitly (T66). An edge keeps each side's own face normal (it is a
//   real corner). The ridge takes each side's FLAT: a superellipse of superN above 1 is smooth at its ridge (at T3's
//   1.4 the faces either side differ by about 1 degree, measured, nothing the eye can see), so a "creased lens" is drawn
//   as what the word says, two flats meeting at the ridge - each side's normal the normal of its section chord from
//   the ridge to its edge (about 11-13 degrees apart on sword_1h), with the faces' own lean along the blade kept. The
//   light then breaks in one triangle along the ridge line: the owner's rule 4 (stylize for readability), drawn from
//   the section, never from a per-class number.
// - BUDGETS ARE MEASUREMENTS (D187, the owner's rule of 2026-10-16): nothing here coarsens or drops detail to meet a
//   number. HeldMeshes.Budget carries every level's measured vertex count against its gate and target (T72 prints them).
//
// WHAT H4 ADDED (PLAN row H4, "VS3w, widened"; the thin, finished method's held half):
// - ROLES THROUGH THE COLOURWAY (RoleColourOf): a held surface word bakes the colour role the palette's surfaceRoles names,
//   read from the item's colourway, as a worn piece's does; a class slot may name a colour role itself (accentMetal), so a
//   guard and a pommel differ from the blade by role and hue, not by a darker step of one material.
// - THE CREASE ON ANY DECLARED EDGE (SharpenedLofts): every loft whose kind declares a blade edge takes the tier's
//   section crease at V, an axe's bit as a sword's blank.
// - THE CONTACT SHADE (Prepared.ContactShade): the worn layers' contact AO between the item's base parts, so a joint reads
//   as a seated fitting, not two pieces touching.
// - THE STAMP'S REGION (BindModules step 1, StampRegionOf): the cartouche's part always carries a field record, so the sign
//   stamp has a region to be drawn in at every tier.
// - THE SIGN FOCUS (DetailBuilder.SignFocusPart, D185): a part marked "sign" is rebuilt from the sign word's profile.
// - THE WRAP'S WINDINGS (WrapNotices; DetailBuilder.WrapWindingsOf): a wrap row says its windings; a count with no reading
//   is one notice.

/// <summary>
/// One held item's (or one separate piece's) meshes at LOD0-LOD2 (spec 5.14.1), each with the people channels its level
/// carries (LOD0: CUSTOM2, CUSTOM3 and TANGENT through the shared chart; LOD1 and LOD2: <see cref="PeopleArrays.Core"/>,
/// with the glint, hum and finish in its CUSTOM0/CUSTOM1), the item's INK region table (at most
/// <see cref="InkRegions.MaxRecords"/>, D176) and the notices of the build. V is not here: it is
/// <see cref="HeldBuilder.BuildV"/>'s, a separate cache entry (RW fix 14c).
///
/// THE CACHE HOMES (RW fix 14; request <c>scratchpad/w19/requests/SC-WE0-1.md</c>). F2f's held entry holds one mesh per
/// key and uploads it through <c>ToStaticMesh</c>, which would drop LOD0's channels, and LOD1 and LOD2 have no key of their
/// own. Until the FW that answers the request lands, the engine (WE5) caches and draws <see cref="Lod0"/> only, and
/// <see cref="Lod1"/> and <see cref="Lod2"/> are built for T72 and T64; their keys, if the FW gives them homes, are derived
/// from <see cref="HeldLook.MeshKey"/> in F2f beside <c>HeldKeyV</c>, one spelling each.
/// </summary>
public sealed class HeldMeshes
{
    /// <summary>The recipe id of LOD0-LOD2; V's is this plus <see cref="HeldBuilder.VRecipeSuffix"/>.</summary>
    public required string RecipeId { get; init; }
    public required PeopleArrays Lod0 { get; init; }
    public required PeopleArrays Lod1 { get; init; }
    public required PeopleArrays Lod2 { get; init; }
    /// <summary>The item's INK region table: the SAME INSTANCE as the <see cref="PeopleArrays.Regions"/> of every level
    /// built from it, never a copy (RW fix 26): one table, one home, so a level can never draw a stale one. WE2a tests the
    /// reference equality.</summary>
    public required IReadOnlyList<InkRegion> Regions { get; init; }
    /// <summary>Misses (a part that would not parse, a module with no emitter, an anchor that could not be derived) and
    /// degrades, one line each. An item that builds clean has none (spec 14.1.5 WE2a: "with no notice").</summary>
    public required IReadOnlyList<string> Notices { get; init; }

    /// <summary>WE2a: the measured vertex count of each level against its gate and target (D187: report-only, T72), in
    /// the order LOD0, LOD1, LOD2. Init-only, so RW's positional shape is unchanged.</summary>
    public IReadOnlyList<HeldBudgetLine> Budget { get; init; } = [];

    /// <summary>LOD0's per-vertex side (T75, T78, T101's held half): built with the arrays, never uploaded or cached.</summary>
    public HeldLevelSide? Side0 { get; init; }
}

/// <summary>One printed budget row (D187, spec 13.1-13.2; T72): a level's measured vertices, its former gate and its
/// target. Over either is a FLAG on the report, never a red test and never a lever that removes detail.</summary>
public sealed record HeldBudgetLine(string Level, int Vertices, int Gate, int Target)
{
    /// <summary>The printed line: <c>[peoplebuild] held &lt;id&gt; &lt;level&gt; verts=&lt;n&gt; gate=&lt;g&gt; target=&lt;t&gt;</c>
    /// and the flag words when over.</summary>
    public string Line(string recipeId)
        => string.Create(CultureInfo.InvariantCulture,
            $"[peoplebuild] held {recipeId} {Level} verts={Vertices} gate={Gate} target={Target}{(Vertices > Gate ? " OVER-GATE (flag, D187)" : Vertices > Target ? " over-target (flag)" : "")}");
}

/// <summary>One kind's seat on its host as built (T63; <see cref="HeldBuilder.Seats"/>): the kind and host instance ids
/// (each with its mesh, "item" or the piece's name), the anchor it consumed, the interface depth its row declares (tiles),
/// the run along the seat line where both shapes are inside (tiles) and that run's deepest point's depth into both.</summary>
public sealed record HeldSeatReading(string Kind, string Host, string Anchor, float Declared, float Overlap, float Depth)
{
    /// <summary>Spec 3.9.6: the seat point at least this far inside its host's signed distance (tiles).</summary>
    public const float Floor = 0.0005f;

    /// <summary>How far the built seat may fall short of the row's interface depth (tiles): the same half-thousandth.</summary>
    public const float Tolerance = 0.0005f;

    /// <summary>No point of the seat line lies <see cref="Floor"/> inside both (a gap, or a touch).</summary>
    public bool Floats => Depth < Floor;

    /// <summary>The built seat is shallower than the row's interface by more than <see cref="Tolerance"/>.</summary>
    public bool Short => Overlap < Declared - Tolerance;

    public string Line => string.Create(CultureInfo.InvariantCulture,
        $"{Kind} on {Host} by {Anchor}: overlap {Overlap:0.0000} (declared {Declared:0.0000}), depth {Depth:0.0000}{(Floats ? " FLOATS" : "")}{(Short ? " SHORT" : "")}");
}

/// <summary>
/// What a channel level's arrays do not carry and the held tests read (T75, T78, T101's held half): for every OUTPUT
/// vertex (after the seam split), the vertex it was copied from (itself, or the original of a seam copy), its recipe part,
/// its part-local coordinates and s along that part and its part's wrap; and per part, the channel facts the level was written from (chart,
/// role, family, finish, records, edges). Built beside the arrays, never uploaded, never cached: the engine's cache holds
/// <see cref="PeopleArrays"/> only.
/// </summary>
public sealed record HeldLevelSide(int[] Source, int[] VertexPart, BodyGeometry.PartLocal[] Local, float[] S, float[] WrapU,
                                   IReadOnlyDictionary<int, HeldBuilder.HeldChannelPart> Parts)
{
    internal static HeldLevelSide Of(SurfaceChart.MeshSide side, int[] source, float[] wrapU,
                                     IReadOnlyDictionary<int, HeldBuilder.HeldChannelPart> parts)
    {
        var part = new int[source.Length];
        var local = new BodyGeometry.PartLocal[source.Length];
        var s = new float[source.Length];
        for (var o = 0; o < source.Length; o++)
        {
            part[o] = side.VertexPart[source[o]];
            local[o] = side.PartLocal[source[o]];
            s[o] = (float)SurfaceChart.AxisParam(local[o]);
        }
        return new HeldLevelSide(source, part, local, s, wrapU, parts);
    }
}

/// <summary>T63's report (<see cref="HeldBuilder.Seats"/>): every seat read, the kinds the overlap graph does not reach
/// from the root, the bound modules standing off the surface, and the build's notices.</summary>
public sealed record HeldSeatReport(IReadOnlyList<HeldSeatReading> Seats, IReadOnlyList<string> Unreached,
                                    IReadOnlyList<string> ModuleProblems, IReadOnlyList<string> Notices)
{
    /// <summary>Every failing line: a seat that floats or falls short, a kind off the graph, a module off its seat.</summary>
    public IReadOnlyList<string> Problems
        => Seats.Where(s => s.Floats || s.Short).Select(s => s.Line).Concat(Unreached).Concat(ModuleProblems).ToArray();
}

/// <summary>
/// THE HELD BUILDER (spec 5.14.1): a composed <see cref="HeldSpec"/> to meshes. Engine-free; the upload
/// (<c>PeopleAssets.ToHeldDetailMesh</c>, F2e) and the cache (<c>PeopleLibrary.HeldMesh</c> and
/// <c>PeopleLibrary.HeldMeshV</c>, F2f, both called with <see cref="HeldLook.MeshKey"/>; the V entry's key is the cache's
/// own <c>HeldKeyV</c> of it, and a separate piece's is <see cref="HeldLook.PieceKey"/>, never computed here) live
/// engine-side.
///
/// THE INPUTS BESIDE RW'S SIGNATURES (WE2a, departure W2a-1). A held item's swatches and its per-surface finish read
/// material-palette.json (the grip's fixed leather, the haft's wood, the trim value step, the HELD value band) and a
/// villager's item takes the muted transform (npc-looks.json's rule, D20). RW's signatures carried neither, so each entry
/// point takes them as OPTIONAL trailing arguments defaulting to the process's one loaded set (<see cref="PeopleConfigs.Current"/>),
/// which is what the game passes; tests pass their own. No frozen argument moved.
/// </summary>
public static class HeldBuilder
{
    /// <summary>The V recipe's id suffix (spec 5.14.1 step 2): the same recipe id with <c>.v</c>.</summary>
    public const string VRecipeSuffix = ".v";

    /// <summary>The value band of a held item's swatches (material-palette.json valueBands.HELD, spec 5.2 "Palette").</summary>
    public const string HeldBand = "HELD";


    /// <summary>The miss swatch (D21): a part that would not parse, a marked placeholder.</summary>
    public const string MissSwatch = "miss";

    /// <summary>
    /// The INK region the sign stamp is drawn in (H4; PeopleShaders.HeldSignFragment's <c>sign_cartouche.x</c>): the
    /// field region byte (CUSTOM3.r) most of the chassis cartouche part's OWN vertices carry at this level, or
    /// <see cref="InkRegions.NoRegionByte"/> when none does. WHY HERE AND NOT BY NEAREST VERTICES: the lab read the most
    /// common field byte among the 24 vertices nearest the cartouche's centre on the control line, and at T4 those are the
    /// ricasso's and the frame roll's (no field region), so the stamp found no region and was not drawn at all
    /// (measured, HeldRepresentativesTests.TheCartoucheFrameSitsOnItsStamp). The builder knows which part is the
    /// cartouche's, and from H4 that part always carries a field record (BindModules step 1), so the region is read from
    /// the part itself.
    /// </summary>
    public static byte StampRegionOf(PeopleArrays arrays, HeldLevelSide side, HeldSpec spec)
    {
        ArgumentNullException.ThrowIfNull(arrays);
        ArgumentNullException.ThrowIfNull(side);
        ArgumentNullException.ThrowIfNull(spec);
        var cart = spec.Anchors.Cartouche.Part;
        var part = -1;
        foreach (var (pi, cp) in side.Parts.OrderBy(kv => kv.Key))
            if (cp.Chart.PartId == cart || cp.Chart.PartId.StartsWith(cart + ".", StringComparison.Ordinal)
                || spec.Parts.Any(p => p.Id == cp.Chart.PartId && p.Slot == cart))
            {
                part = pi;
                break;
            }
        if (part < 0 || arrays.Custom3.Length < 4 * side.VertexPart.Length) return InkRegions.NoRegionByte;
        var counts = new SortedDictionary<byte, int>();
        for (var v = 0; v < side.VertexPart.Length; v++)
            if (side.VertexPart[v] == part && arrays.Custom3[4 * v] != InkRegions.NoRegionByte)
                counts[arrays.Custom3[4 * v]] = counts.TryGetValue(arrays.Custom3[4 * v], out var c) ? c + 1 : 1;
        return counts.Count == 0 ? InkRegions.NoRegionByte : counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
    }

    // =================================================================================================================
    // Roles to colours (H4: "role to material through colourway rows", PLAN 2.4)
    // =================================================================================================================
    //
    // WHY ONE TABLE. Until H4 the held path wrote its own role-to-material table twice (MaterialOfRole and SwatchOf: body,
    // trim and hum the item's material, grip and leather "leather", haft "wood_dark"; rv-WE2a's minors), beside F3's
    // colour model, which the worn path already reads (PieceBuilder.RoleSurfaceColour). Two tables drift, and the held
    // one could say nothing but "the item's material, a step darker": a guard and a pommel differed from the blade only by
    // darkness (trim x0.78), never by role. Now a held surface word resolves exactly as a worn one: material-palette.json
    // `surfaceRoles` maps the word to its colour role (or a fixed identity colour), and the item's colourway
    // (MaterialPaletteConfig.ColourwayFor, the derived one for an item that names only its material) colours the role.
    // A part or a class slot may also name a COLOUR ROLE directly (`accentMetal`, the colourway's contrasting fitting
    // metal), so a guard and a pommel can take the fittings' bronze while the blade takes the field's steel: they then
    // differ by role and hue, not by darkness (PROPOSAL 3.4 item 3). The shipped words resolve to the same materials as
    // before (body and trim the item's, grip and leather the palette's leather, haft its dark wood), so a shipped item's
    // swatches are the old ones (HeldRepresentativesTests pins it per material).
    //
    // F9 (audit MOD-A, 2026-11-28): the table above is now Core.Looks.SurfaceColour, the ONE resolver PieceBuilder's
    // RoleSurfaceColour calls too (worn and held were two copies with different rules; W7's future worn modifier-stack
    // adapter would have been a third). This method is kept as the HeldSpec-shaped shim every held call site here
    // already deconstructs (MaterialOfRole, GlintOf, SwatchOf, and the test and drill call sites that read a held
    // part's colour role directly).

    /// <summary>
    /// A held surface key's colour (H4; F9: <see cref="SurfaceColour.Resolve"/>): a <c>surfaceRoles</c> word names its
    /// colour role or a fixed colour; any other key that is a colour role of the palette's <c>roles</c> table is that
    /// role; the role is read from the item's derived colourway. <c>hum</c> is the field (a hum is a REGION of the
    /// item's own surface, never a role of its own; the legacy key is kept so an old part list still bakes). Returns the
    /// resolved role (null when the key is neither, or the colourway does not colour it), the fixed word (null unless
    /// the key is a fixed colour) and the colourway's notices for that role alone (<see cref="Colourway.NoticesFor"/>).
    /// </summary>
    public static (RoleColour? Role, string? Fixed, IReadOnlyList<string> Notices) RoleColourOf(string key, HeldSpec spec, MaterialPaletteConfig palette)
    {
        ArgumentNullException.ThrowIfNull(spec);
        // F9: the one resolver (Core.Looks.SurfaceColour), shared with PieceBuilder.RoleSurfaceColour; held keeps only
        // the thin HeldSpec-to-material shim and the tuple shape every call site here already deconstructs.
        var r = SurfaceColour.Resolve(key, spec.Key.Material, palette);
        return (r.Role, r.Fixed, r.Notices);
    }

    /// <summary>The palette MATERIAL a held surface key takes its finish row and surface family from: its role's source,
    /// followed through role copies (<c>spike</c> is the fittings'), or null for a fixed colour, a swatch-sourced role
    /// (the dark lacing) or a key with no colour.</summary>
    public static string? MaterialOfRole(string key, HeldSpec spec, MaterialPaletteConfig palette)
    {
        var (rc, _, _) = RoleColourOf(key, spec, palette);
        var cw = palette.ColourwayFor(spec.Key.Material);
        for (var guard = 0; rc is not null && guard < 8; guard++)
        {
            if (rc.Source.StartsWith("material:", StringComparison.Ordinal)) return rc.Source["material:".Length..];
            if (!rc.Source.StartsWith("role:", StringComparison.Ordinal)) return null;
            rc = cw[rc.Source["role:".Length..]];
        }
        return null;
    }

    /// <summary>
    /// Whether the grade's moving glint band may run over a held surface key (CUSTOM0.a; spec 3.7.4): a surface word's
    /// own <c>glint</c> (body and trim yes; grip, haft and the fixed colours no); a colour role named directly glints when
    /// the colourway resolves it to BARE metal (a reflectance of its own, not a coat), so a polished bronze fitting catches
    /// the band and a lacquered or leather role never does. Read from the data, never from the word. The legacy
    /// <c>hum</c> key keeps the glint it had before the colourway (none: it is not a <c>surfaceRoles</c> word, so
    /// GearGrammar.GlintMask said false): it takes the field's COLOUR so an old part list still bakes, but a silent new
    /// glint on it would be a change no row asked for (rv-S2.H4 finding 6; pinned in
    /// HeldRepresentativesTests.EveryShippedSurfaceWordBakesTheColourItBakedBeforeTheColourway).
    /// </summary>
    public static bool GlintOf(string key, HeldSpec spec, MaterialPaletteConfig palette)
    {
        if (key == "hum") return false;
        if (palette.SurfaceRoles.ContainsKey(key)) return GearGrammar.GlintMask(key);
        return palette.Roles.ContainsKey(key) && RoleColourOf(key, spec, palette).Role?.F0 is not null;
    }

    // =================================================================================================================
    // The held share of finish (PLAN row H5; request F4-2 item 6)
    // =================================================================================================================
    //
    // WHAT IT IS. F4 drew a look's finish terms in the people DETAIL shaders, from the finish slot of each surface FAMILY
    // (family_pbr.w): the physical metal F0 as a value lift, the film tint, and the terms that live in space or in the view
    // (variation, tarnish, wear, glimmer, sparkles, iridescence). A held item's LOD1 and LOD2 draw the LITE variant, which
    // has no tables and reads its colour from the vertex, so there a lift or a film the shader would add is simply absent
    // and a polished blade would pop at the swap (F4-2 item 6). And a family slot cannot say what the method asks of a held
    // item: the temper film on the BLADE's colour role, not on every metal of the hilt (PROPOSAL 3.5's T4 row, "film tint
    // on fittings and edges"; the owner's "a blue-ish hue" on the T4 longsword). So the held mesh carries its own share:
    // the two terms that are STATIC and UNIFORM over a surface, the metal lift and the film's tint at its strength, are
    // baked into each colour ROLE's swatch, at every level (V, LOD0, LOD1, LOD2 read the same swatch), and the held
    // material keeps the rest (MaterialShare zeroes the baked two there, so nothing is applied twice).
    //
    // WHERE THE AMOUNTS COME FROM. The item's LookFinish, the one object the look's assembly builds from the item's JSON
    // through the colour model (F3) and the modifier stack (F5) and binds to the held material (HeldDetailInstance's
    // finish). A surface key takes the slot of its colour ROLE when the finish's role table gives that role a slot above
    // 0 (the method's blade-only film), and otherwise the slot of its surface FAMILY (FamilySlots: the slot the detail
    // shader itself draws a host surface with, family_pbr.w), so every lift and film the shader would have drawn on a
    // host is baked here, and MaterialShare, which zeroes the two on every slot, removes nothing the bake does not carry.
    // Nothing here reads an item id, a tier or a tag: the share is whatever the item's finish says, and with no finish,
    // or a key whose role and family both draw slot 0 (the identity), the swatch is byte for byte today's. The lift is
    // THE ONE RULE (Core's MetalLift, FL): BakeShare calls it, and the slot it reads was lifted by it (FinishSlot.LiftedToward), so
    // the finish's builder, this bake and the shader cannot disagree on what "physical F0" means.
    //
    // THE MATH is the shader's two terms (PeopleShaders DetailFragment, F4 d and e), on the vertex colour in linear light:
    // the metal lift (MetalLift.Apply: the value gain 1 + lift x METALLIC, then the move toward the metal's own f0 hue;
    // FL, question 7), then the film: mix(c, luma(c) x tint / luma(tint), film), which moves the hue at the surface's own
    // value. It is NOT the shader's whole order: the shader applies the two after the family tint and the
    // cavity mix, scales both by people_detail and the film by 1 - edge wear, and turns the film's hue by iridescence over
    // the view; a vertex colour can carry none of those, so the baked share is the two terms at full detail on an unworn,
    // face-on surface. WHAT IS LOST under MaterialShare until the held channel carries a role code (request H5-3, which
    // needs PeopleShaders): the film's iridescent turn and its lift-off at worn edges (the shader's film is zero there, so
    // the baked tint stays on a worn edge), at V and LOD0; LOD1 and LOD2 never drew them.

    /// <summary>H5: one colour role's held share of finish: the metal lift (FinishSlot's, with its f0 target: FL) and
    /// the film tint (linear rgb; only its hue is used) at its strength.</summary>
    public sealed record HeldShare(float MetalLift, float FilmR, float FilmG, float FilmB, float Film)
    {
        /// <summary>FL: the lift's f0 target (linear rgb, FinishSlot.F0R's); all zero keeps the value gain alone.</summary>
        public float F0R { get; init; }
        /// <summary>See <see cref="F0R"/>.</summary>
        public float F0G { get; init; }
        /// <summary>See <see cref="F0R"/>.</summary>
        public float F0B { get; init; }

        /// <summary>No lift and no film: the swatch is baked exactly as without a finish.</summary>
        public bool IsIdentity => MetalLift <= 0f && Film <= 0f;

        public static HeldShare Identity { get; } = new(0f, 0f, 0f, 0f, 0f);

        /// <summary>The share's canonical text (invariant, 6 decimals), what <see cref="ShareText"/> joins. The f0 target is
        /// appended only when it is set, so a share written before FL keeps its text (and every held cache key its bytes).</summary>
        public string Text => string.Create(CultureInfo.InvariantCulture,
            $"lift={MetalLift:0.######} film={Film:0.######} tint={FilmR:0.######},{FilmG:0.######},{FilmB:0.######}")
            + (F0R == 0f && F0G == 0f && F0B == 0f ? "" : string.Create(CultureInfo.InvariantCulture, $" f0={F0R:0.######},{F0G:0.######},{F0B:0.######}"));
    }

    /// <summary>
    /// H5: a held surface key's share of the item's finish, from the slot <see cref="ShareSlotOf"/> picks (its colour
    /// role's, else its surface family's): that slot's lift and film. The identity for a null finish, the miss, or a key
    /// whose role and family both draw slot 0.
    /// </summary>
    public static HeldShare ShareOf(string key, HeldSpec spec, MaterialPaletteConfig palette, LookFinish? finish,
                                    GearDetailsConfig? details = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(palette);
        if (finish is null) return HeldShare.Identity;
        var slot = ShareSlotOf(key, spec, palette, finish, details);
        if (slot <= 0) return HeldShare.Identity;
        var s = finish.Slots[slot];
        return new HeldShare(Math.Max(0f, s.MetalLift), s.FilmR, s.FilmG, s.FilmB, Math.Clamp(s.Film, 0f, 1f)) { F0R = s.F0R, F0G = s.F0G, F0B = s.F0B };
    }

    /// <summary>
    /// H5: the finish slot a held surface key's share comes from, 0 for none.
    /// <list type="number">
    /// <item>Its colour ROLE's slot (<see cref="RoleColourOf"/>, so <c>body</c> is the field's, a directly named
    ///   <c>accentMetal</c> its own) when <paramref name="finish"/>'s role table names the role with a slot above 0: the
    ///   method's per-role share (the temper film on the blade, not on every metal of the hilt).</item>
    /// <item>Otherwise its surface FAMILY's slot (<see cref="LookFinish.FamilySlots"/> at the family's CUSTOM3.g sub-class,
    ///   <see cref="FamilyOfKey"/>), when the family has a pbr row: exactly the slot the detail shader draws this host
    ///   surface's lift and film with (family_pbr.w; a family with no row is the shader's miss, slot 0). WHY THE FALLBACK
    ///   (rv-S2.H5 finding 2): <see cref="MaterialShare"/> zeroes the lift and the film on every slot, so a finish that
    ///   binds only families (the finish board's held finish: no role table, every family on a lifted slot), or a role
    ///   left at slot 0 on a lifted family, would otherwise lose at V and LOD0 the lift the shader draws there today.</item>
    /// </list>
    /// The miss draws nothing (slot 0).
    /// </summary>
    public static int ShareSlotOf(string key, HeldSpec spec, MaterialPaletteConfig palette, LookFinish finish,
                                  GearDetailsConfig? details)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(finish);
        if (key == MissSwatch) return 0;
        if (RoleColourOf(key, spec, palette).Role?.Role is { } role
            && finish.Roles.FirstOrDefault(r => r.Word == role) is { } at && at.Finish > 0 && at.Finish < finish.Slots.Count)
            return at.Finish;
        var family = FamilyOfKey(key, spec, palette, details);
        if (family.Length == 0 || !palette.Pbr.ContainsKey(family)) return 0;
        var sub = SurfaceChart.SubClassOf(family);
        if (sub >= SurfaceChart.SubClasses.Count || sub >= finish.FamilySlots.Count) return 0;
        var slot = finish.FamilySlots[sub];
        return slot > 0 && slot < finish.Slots.Count ? slot : 0;
    }

    /// <summary>
    /// H5: the surface family a held surface key's vertices carry (CUSTOM3.g's word): byMaterial of the material its colour
    /// role takes (<see cref="MaterialOfRole"/>), else (request IT7-5 / IT8d-5 item 1) a SWATCH-sourced role's own
    /// <see cref="MaterialSwatch.Family"/> (the derived colourway's <c>cord</c>, <c>tie</c>: a dark lacing with no
    /// material to carry a byMaterial family), else the FAMILY COLUMN of the fixed palette row <paramref name="key"/>
    /// names (F9: material-palette.json's <c>fixed</c> table; thread and the furs today, a new fixed role tomorrow with
    /// no code change here), "" for a fixed colour with no family or with no detail library. <c>void</c> (the fixed
    /// near-black of a helm slit or an eyelet) is BARE by the word alone: it is a hole in the material, not a surface,
    /// so no row carries its family. The one definition the mesh's packing (Plan.FamilyOf) and the bake's slot
    /// (<see cref="ShareSlotOf"/>) share, so the family the bake reads is the vertex's.
    ///
    /// WHY THE SWATCH CASE WAS MISSED BEFORE (IT7-5, IT8d-5): a swatch-sourced role resolves (<see cref="RoleColourOf"/>)
    /// to a <see cref="RoleColour"/> whose <c>Source</c> is <c>"swatch:&lt;name&gt;"</c>, which <see cref="MaterialOfRole"/>
    /// correctly reads as "no material" (null) - but this method then fell straight to the FIXED table, keyed by the
    /// SURFACE KEY, which a swatch role is never a row of, so it drew "" (the shader's unknown-family MISS, silently:
    /// no gate ever read a shipped class through a swatch role until the vessel's cord, D21 "misses loud").
    /// </summary>
    public static string FamilyOfKey(string key, HeldSpec spec, MaterialPaletteConfig palette, GearDetailsConfig? details)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key == VoidWord) return BareFamily;
        var mat = MaterialOfRole(key, spec, palette);
        if (mat is not null)
            return details?.ByMaterial.TryGetValue(mat, out var f) == true ? f : "";
        var (rc, _, _) = RoleColourOf(key, spec, palette);
        if (rc?.Source.StartsWith(SwatchSourcePrefix, StringComparison.Ordinal) == true
            && palette.Swatches.TryGetValue(rc.Source[SwatchSourcePrefix.Length..], out var sw) && sw.Family is { } swf)
            return swf;
        return palette.Fixed.TryGetValue(key, out var fx) ? fx.Family ?? "" : "";
    }

    /// <summary>The word a fixed role or a part's own swatch names for the near-black hole of a helm slit, an eyelet or a
    /// focus crack (material-palette.json's root <c>void</c> hex); its family, read by <see cref="FamilyOfKey"/>, is the
    /// bare class (request IT7-5), never a swatch or fixed-table row of its own.</summary>
    private const string VoidWord = "void";
    private const string BareFamily = "bare";
    private const string SwatchSourcePrefix = "swatch:";

    /// <summary>
    /// H5: a swatch colour (sRGB hex) with a share baked on it, by the detail shader's own two steps (F4 d and e) in linear
    /// light: the metal lift (THE ONE RULE, <see cref="Game1.Core.Looks.MetalLift.Apply"/>: the value gain 1 + lift x
    /// <paramref name="metallic"/>, then the move toward the share's f0 hue), then the film's hue at the surface's own
    /// luminance by the film's strength. Channels past 1 clamp, as the 8-bit swatch must; the shader keeps them until its own output,
    /// so a share that overshoots (a large lift under a saturated film tint: HeldShareTests prints the unclamped peak)
    /// reads a little darker in that channel than the shader would draw it. Choosing a tint and a lift that stay in gamut
    /// is the finish builder's (the sheen tuning), never a clamp moved here.
    /// </summary>
    public static string BakeShare(string hex, HeldShare share, float metallic)
    {
        ArgumentNullException.ThrowIfNull(hex);
        ArgumentNullException.ThrowIfNull(share);
        var c = LookColor.FromHex(hex);
        var (r, g, b) = Game1.Core.Looks.MetalLift.Apply(Lin(c.R), Lin(c.G), Lin(c.B), share.MetalLift, metallic, share.F0R, share.F0G, share.F0B);
        var tl = 0.2126 * share.FilmR + 0.7152 * share.FilmG + 0.0722 * share.FilmB;
        if (share.Film > 0f && tl > 1e-4)
        {
            var l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            r += (l * share.FilmR / tl - r) * share.Film;
            g += (l * share.FilmG / tl - g) * share.Film;
            b += (l * share.FilmB / tl - b) * share.Film;
        }
        return new LookColor(Gamma(r), Gamma(g), Gamma(b)).ToHex();
    }

    private static double Lin(double u) => u <= 0.04045 ? u / 12.92 : Math.Pow((u + 0.055) / 1.055, 2.4);

    private static double Gamma(double u)
    {
        u = Math.Clamp(u, 0.0, 1.0);
        return u <= 0.0031308 ? 12.92 * u : 1.055 * Math.Pow(u, 1 / 2.4) - 0.055;
    }

    /// <summary>
    /// H5: the finish the HELD MATERIAL binds when <paramref name="finish"/> was baked into the mesh (Build's
    /// <c>finish</c>): the same tables with every slot's metal lift (and its f0 target, FL) and film off, because the
    /// swatches already carry them;
    /// binding the whole finish would lift and tint the baked colour a second time at V and LOD0. Everything else (the
    /// role table, variation, tarnish, wear, glimmer, sparkles, clearcoat, the tier terms) stays the shader's. The
    /// iridescent turn acts only through the film (F4 e), so it is off with it for a baked held film (a flag for its owner,
    /// PROPOSAL 8.2 question 4). Null for null.
    /// </summary>
    public static LookFinish? MaterialShare(LookFinish? finish)
        => finish is null ? null : finish with { Slots = finish.Slots.Select(s => s with { MetalLift = 0f, F0R = 0f, F0G = 0f, F0B = 0f, Film = 0f }).ToArray() };

    /// <summary>
    /// H5: the text of the shares <paramref name="finish"/> gives an item's surface keys, one <c>key: share</c> per key that
    /// is not the identity, joined in key order; "" when none is. WHY: the held mesh is now a function of its key AND its
    /// finish, so whatever caches it (PeopleLibrary's held LRU and the disk cache, keyed by the held key's canonical text)
    /// must append this, and "" at the identity leaves every key of today unmoved (request H5-2).
    /// </summary>
    public static string ShareText(HeldSpec spec, MaterialPaletteConfig palette, LookFinish? finish, GearDetailsConfig? details = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(palette);
        if (finish is null) return "";
        var keys = spec.Parts.Select(p => (string?)p.Part["swatch"] ?? "body").Concat(GearGrammar.SurfaceRoles)
                       .Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);
        var sb = new StringBuilder();
        foreach (var k in keys)
            if (ShareOf(k, spec, palette, finish, details) is { IsIdentity: false } s) sb.Append(sb.Length > 0 ? "; " : "").Append(k).Append(": ").Append(s.Text);
        return sb.ToString();
    }

    // =================================================================================================================
    // Recipes
    // =================================================================================================================

    /// <summary>
    /// The LOD0-LOD2 recipe of the item's OWN parts (spec 5.14.1 step 2, 5.2's last paragraph): <c>Unit = 1</c> (tiles),
    /// <c>JointOrder = ["root"]</c>, every part on the root and DETAIL, <c>PieceCells</c> = the held cells of
    /// weapon-models.json, no piece origins; each <see cref="HeldPart.Part"/> parsed by <paramref name="cfg"/>'s own part
    /// parser. A part that will not parse is one notice and the marked part (D21), never a hole. The bound modules are
    /// <see cref="Build"/>'s (they need the anchor field, which needs these parts).
    /// </summary>
    public static BodyRecipe Recipe(HeldSpec spec, IReadOnlyList<double> cells, BodyConfig cfg, List<string> notices,
                                    MaterialPaletteConfig? palette = null, MutedRule? muted = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(notices);
        var details = PeopleConfigs.Current.Details;
        var plan = Plan.Of(spec, spec.Parts, "", cfg, palette ?? PeopleConfigs.Current.Palette, muted ?? PeopleConfigs.Current.Npc.Muted, notices,
                           details, PeopleConfigs.Current.Weapons);
        return plan.Recipe(plan.Defs, cells.Select(c => (float)c).ToArray(), null, null, details);
    }

    /// <summary>
    /// The V recipe (spec 5.14.1 step 2; D144, D175): the same parts as a one-level variant, <c>PieceLevels = "v"</c> (a
    /// level LETTER, JF-4), <c>PieceCells = [cellsV.cell]</c> and the Foundation's switches set from
    /// <paramref name="cellsV"/> (<c>RingMax</c>, <c>RingSnap</c>, <c>CreaseDeg</c>; F2c), its id with
    /// <see cref="VRecipeSuffix"/>. WE2a also lifts the blob cap by the same ratio the ring cap is lifted (D144's "at V
    /// the pommel is a 29-gon, not today's 12-gon": the 24-longitude blob cap is LOD0's literal, fact 169), so a pommel is
    /// as fine as the blade it sits beside; the slab cap stays the Foundation's default (Plan.Recipe says why). The switches enter the
    /// canonical text only when set, so the LOD0-LOD2 recipe is byte-equal to one built without them.
    /// </summary>
    public static BodyRecipe RecipeV(HeldSpec spec, HeldCellsV cellsV, BodyConfig cfg, List<string> notices,
                                     MaterialPaletteConfig? palette = null, MutedRule? muted = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(cellsV);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(notices);
        var details = PeopleConfigs.Current.Details;
        var plan = Plan.Of(spec, spec.Parts, "", cfg, palette ?? PeopleConfigs.Current.Palette, muted ?? PeopleConfigs.Current.Npc.Muted, notices,
                           details, PeopleConfigs.Current.Weapons);
        return plan.Recipe(plan.Defs, [(float)cellsV.Cell], "v", cellsV, details);
    }

    // =================================================================================================================
    // Builds
    // =================================================================================================================

    /// <summary>
    /// The whole item at LOD0-LOD2 (spec 5.14.1 steps 1-5; RW fix 14c): compose is the caller's (Core); here the parts are
    /// parsed, one anchor field is derived per kind instance (RW fix 13), the bound <see cref="HeldSpec.Calls"/> are built
    /// by <c>DetailBuilder.Build</c> on it, each level is meshed through <c>BodyMesher.Build</c>, the item's ONE INK table
    /// is built from its field records, <see cref="HeldSpec.Ink"/> (through <see cref="HeldGrammar.ToInkRegion"/>) and the
    /// modules' records, and <see cref="Channels"/> writes every level's per-vertex contract. Bytes equal across processes
    /// and across 1 and 8 threads (<paramref name="par"/> only splits work, never reorders a result).
    /// </summary>
    public static HeldMeshes Build(HeldSpec spec, WeaponModelsCatalog weapons, GearDetailsConfig details, BodyConfig cfg,
                                   ParallelOptions? par, MaterialPaletteConfig? palette = null, MutedRule? muted = null,
                                   LookFinish? finish = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return BuildItem(spec, spec.Parts, spec.Calls, "", weapons, details, cfg, par, palette, muted, finish);
    }

    /// <summary>
    /// The item's V level alone (D144; RW fix 14c): built ONLY for the local player's held items and the inventory preview,
    /// from <see cref="RecipeV"/> plus the bound modules at their V depth, with the bind channels and its
    /// <see cref="PeopleArrays.Regions"/> the item's one table. A separate LRU entry (<c>PeopleLibrary.HeldMeshV</c>, keyed
    /// by the cache's own <c>HeldKeyV</c>), so a villager's item never pays for up to 8,000 vertices it never shows (T72).
    /// </summary>
    public static PeopleArrays BuildV(HeldSpec spec, WeaponModelsCatalog weapons, GearDetailsConfig details, BodyConfig cfg,
                                      ParallelOptions? par, MaterialPaletteConfig? palette = null, MutedRule? muted = null,
                                      LookFinish? finish = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return BuildV(spec, weapons, details, cfg, par, out _, palette, muted, finish);
    }

    /// <summary><see cref="BuildV"/> with its notices and its measured budget line (T72, D187).</summary>
    public static PeopleArrays BuildV(HeldSpec spec, WeaponModelsCatalog weapons, GearDetailsConfig details, BodyConfig cfg,
                                      ParallelOptions? par, out HeldVReport report, MaterialPaletteConfig? palette = null,
                                      MutedRule? muted = null, LookFinish? finish = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(weapons);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(cfg);
        var notices = new List<string>();
        var ctx = new Ctx(spec, weapons, details, cfg, par, palette ?? PeopleConfigs.Current.Palette, muted ?? PeopleConfigs.Current.Npc.Muted, finish);
        var item = ctx.Prepare(spec.Parts, spec.Calls, "", notices);
        var cellsV = weapons.CellsV ?? throw new InvalidOperationException($"{WeaponModelsCatalog.FileName} carries no cellsV block: the V level has no cell (spec 3.9.12.1)");
        var lod0Charts = item.BaseCharts(weapons.Cells.Select(c => (float)c).ToArray());
        var recipe = item.Plan.Recipe(item.AllDefs, [(float)cellsV.Cell], "v", cellsV, details);
        var arrays = BodyMesher.Build(recipe, cfg, 0, par, out var rep);
        var v = item.Channels(recipe, arrays, rep, GearGrammar.DetailLevel.V, (float)cellsV.Cell, lod0Charts, item.Table, notices, crease: true, out var sideV);
        var gate = HeldGate("v", details);
        report = new HeldVReport(recipe.EnemyId, new HeldBudgetLine("V", v.Core.Positions.Length, gate.Gate, gate.Target),
                                 notices.Distinct(StringComparer.Ordinal).ToArray()) { Side = sideV };
        return v;
    }

    /// <summary>
    /// One SEPARATE piece of the item (RW fix 8): its <see cref="HeldSpec.Pieces"/> entry named <paramref name="piece"/>
    /// (a slot of the catalog's piece table, request H4-1: the sheath, the enarmes, a quiver), at LOD0-LOD2 like
    /// <see cref="Build"/>, cached under <see cref="HeldLook.PieceKey"/>. <paramref name="tOutStep"/> is the forearm's
    /// outermost-surface STEP for the enarmes (0 for the sheath), never a distance: the piece's mesh must be a function of
    /// its key. Its overlap graph joins the item's explicitly (T63's item-and-sheath half, WE2a): its modules seat on the
    /// outermost surface of the piece over the item, and its throat shares the item's root. WE5's HeldItemNode shows the
    /// sheath only while the hand is <c>holster</c>.
    /// </summary>
    public static HeldMeshes BuildPiece(HeldSpec spec, string piece, int tOutStep, WeaponModelsCatalog weapons,
                                        GearDetailsConfig details, BodyConfig cfg, ParallelOptions? par,
                                        MaterialPaletteConfig? palette = null, MutedRule? muted = null, LookFinish? finish = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(piece);
        // Which slots are pieces is a row (request H4-1): the spec carries every piece its catalog's piece table made, so
        // the spec is the one judge here, and a quiver or a head sheath builds with no word of this builder.
        if (piece == HeldGrammar.PieceItem)
            throw new ArgumentException($"'{piece}' is the item's own mesh (Build), not a separate piece (RW fix 8)", nameof(piece));
        // Only the enarmes wrap the forearm, so only they are keyed by its t_out step; any other piece's mesh never reads
        // the arm, and a step would only split its cache.
        if (tOutStep < 0 || (piece != HeldGrammar.PieceEnarmes && tOutStep != 0))
            throw new ArgumentOutOfRangeException(nameof(tOutStep), tOutStep, "a piece that is not the enarmes takes step 0; the enarmes a non-negative t_out step (RW fix 8)");
        var p = spec.Pieces.FirstOrDefault(x => x.Name == piece)
                ?? throw new ArgumentException($"{spec.Key.Family} composes no '{piece}' piece (its composed pieces: {(spec.Pieces.Count == 0 ? "none" : string.Join(", ", spec.Pieces.Select(x => x.Name)))})", nameof(piece));
        return BuildItem(spec, p.Parts, p.Calls, piece, weapons, details, cfg, par, palette, muted, finish);
    }

    /// <summary>
    /// T63's reading of what was BUILT (spec 3.9.6, D133, D184): every kind instance with geometry against the host it is
    /// seated on, measured on the parsed shapes (the field <c>BodyGeometry.Gradient</c> reads), the overlap graph from the
    /// root, and the bound modules' relief seats. For a separate piece (<paramref name="piece"/> the sheath), its kinds'
    /// hosts are the item's (a scabbard's throat seats in the guard that publishes <c>face.root</c>), so the item and its
    /// sheath are one graph rooted at the grip: the strap's half (the throat on the worn <c>point.holster.*</c>) is I0's.
    ///
    /// THE MEASURE. A kind is placed so its extent along the line through the anchor it consumes overlaps that anchor by
    /// its row's <c>seat</c> (HeldGrammar's place-and-seat: "the grip's end sits 0.004 inside the guard"). So along that
    /// line (through the host's anchor, along the way the kind leaves its host: the host's axis or the kind's own, the
    /// longer run that holds; HeldGeometry.SeatOf) the reading takes the run where BOTH shapes are
    /// inside: its length is the seat as built (<see cref="HeldSeatReading.Overlap"/>), and its deepest point's distance
    /// into both (<see cref="HeldSeatReading.Depth"/>, the larger of the two signed distances, negated) is the spec's
    /// "seat <= -0.0005 inside its host's SDF". Both rules are read: the floor (a seat point at least
    /// <see cref="HeldSeatReading.Floor"/> inside both), and the row's own interface depth within
    /// <see cref="HeldSeatReading.Tolerance"/> (WHY BOTH: a guard moved 0.003 off a 0.004 seat still leaves a 0.001 run,
    /// whose midpoint is exactly the floor's 0.0005 deep, so the floor alone cannot see it; the interface the data
    /// declares can, and is what the composer wrote).
    /// </summary>
    public static HeldSeatReport Seats(HeldSpec spec, WeaponModelsCatalog weapons, GearDetailsConfig details, BodyConfig cfg,
                                       string piece = "", MaterialPaletteConfig? palette = null, MutedRule? muted = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(weapons);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(piece);
        var notices = new List<string>();
        var ctx = new Ctx(spec, weapons, details, cfg, null, palette ?? PeopleConfigs.Current.Palette, muted ?? PeopleConfigs.Current.Npc.Muted);
        var item = ctx.Prepare(spec.Parts, spec.Calls, "", notices);
        var built = item;
        if (piece.Length > 0)
        {
            var p = spec.Pieces.FirstOrDefault(x => x.Name == piece)
                    ?? throw new ArgumentException($"{spec.Key.Family} composes no '{piece}' piece (its chassis or class has none)", nameof(piece));
            built = ctx.Prepare(p.Parts, p.Calls, piece, notices);
        }
        var readings = new List<HeldSeatReading>();
        var unreached = new List<string>();
        // The overlap graph: the item's seats, then (a piece) the piece's, each node keyed by "<mesh>:<instance id>".
        var edges = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var nodes = new List<string>();
        string Node(string mesh, HeldGeometry.Instance i) => mesh + ":" + i.Id;
        void Link(string a, string b)
        {
            (edges.TryGetValue(a, out var l) ? l : edges[a] = []).Add(b);
            (edges.TryGetValue(b, out var m) ? m : edges[b] = []).Add(a);
        }
        string? root = null;
        foreach (var (mesh, geo) in piece.Length == 0 ? new[] { ("item", item.Geo) } : [("item", item.Geo), (piece, built.Geo)])
            foreach (var inst in geo.Instances)
            {
                if (inst.Parts.Count == 0) continue;
                nodes.Add(Node(mesh, inst));
                // A piece's kinds seat on the item's (the piece's own list has no publisher of what they consume).
                var host = inst.Host;
                var hostGeo = geo;
                var hostMesh = mesh;
                if (host is null && mesh != "item" && inst.Row is { } prow)
                {
                    host = item.Geo.Instances.FirstOrDefault(x => x.Row is not null && SelectorParser.Bind(prow.Consumes, x.Row.Publishes, out _) is { Count: > 0 });
                    hostGeo = item.Geo;
                    hostMesh = "item";
                }
                if (host is null)
                {
                    if (mesh == "item" && root is null) { root = Node(mesh, inst); continue; }
                    unreached.Add($"{mesh} {inst.Id}: seated on no kind (it consumes '{inst.Row?.Consumes}', which nothing mounted before it publishes)");
                    continue;
                }
                var r = geo.SeatOf(inst, host, hostGeo, mesh, hostMesh);
                if (r is null)
                {
                    unreached.Add($"{mesh} {inst.Id}: its seat on {host.Id} could not be read (no published position for '{inst.Row?.Consumes}')");
                    continue;
                }
                readings.Add(r);
                if (!r.Floats && !r.Short) Link(Node(mesh, inst), Node(hostMesh, host));
            }
        // Everything reachable from the root through seats that hold.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (root is not null)
        {
            var queue = new Queue<string>([root]);
            seen.Add(root);
            while (queue.Count > 0)
                foreach (var nb in edges.TryGetValue(queue.Dequeue(), out var l) ? l : [])
                    if (seen.Add(nb)) queue.Enqueue(nb);
        }
        foreach (var n in nodes)
            if (!seen.Contains(n) && !unreached.Any(u => u.StartsWith(n.Replace(':', ' ') + ":", StringComparison.Ordinal)))
                unreached.Add($"{n.Replace(':', ' ')}: not connected to the root {root ?? "(none)"} through seats that hold");
        return new HeldSeatReport(readings, unreached, item.ModuleSeatProblems.Concat(piece.Length > 0 ? built.ModuleSeatProblems : []).ToArray(),
                                  notices.Distinct(StringComparer.Ordinal).ToArray());
    }

    private static HeldMeshes BuildItem(HeldSpec spec, IReadOnlyList<HeldPart> parts, IReadOnlyList<DetailCall> calls, string piece,
                                        WeaponModelsCatalog weapons, GearDetailsConfig details, BodyConfig cfg, ParallelOptions? par,
                                        MaterialPaletteConfig? palette, MutedRule? muted, LookFinish? finish)
    {
        ArgumentNullException.ThrowIfNull(weapons);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(cfg);
        var notices = new List<string>();
        var ctx = new Ctx(spec, weapons, details, cfg, par, palette ?? PeopleConfigs.Current.Palette, muted ?? PeopleConfigs.Current.Npc.Muted, finish);
        var item = ctx.Prepare(parts, calls, piece, notices);
        var cells = weapons.Cells.Select(c => (float)c).ToArray();
        if (cells.Length != 3) throw new InvalidOperationException($"{WeaponModelsCatalog.FileName} cells has {cells.Length} entries; a held item has LOD0, LOD1 and LOD2");
        var recipe = item.Plan.Recipe(item.AllDefs, cells, null, null, details);
        var lod0Charts = item.BaseCharts(cells);
        var a0 = BodyMesher.Build(recipe, cfg, 0, par, out var r0);
        var l0 = item.Channels(recipe, a0, r0, GearGrammar.DetailLevel.Lod0, cells[0], lod0Charts, item.Table, notices, crease: false, out var side0);
        var l1 = item.Lite(recipe, BodyMesher.Build(recipe, cfg, 1, par, out var r1), r1, 1, item.Table, notices);
        var l2 = item.Lite(recipe, BodyMesher.Build(recipe, cfg, 2, par, out var r2), r2, 2, item.Table, notices);
        var budget = new List<HeldBudgetLine>();
        foreach (var (name, key, arr) in new[] { ("LOD0", "lod0", l0), ("LOD1", "lod1", l1), ("LOD2", "lod2", l2) })
        {
            var g = HeldGate(key, details);
            budget.Add(new HeldBudgetLine(name, arr.Core.Positions.Length, g.Gate, g.Target));
        }
        return new HeldMeshes
        {
            RecipeId = recipe.EnemyId, Lod0 = l0, Lod1 = l1, Lod2 = l2, Regions = item.Table,
            Notices = notices.Distinct(StringComparer.Ordinal).ToArray(), Budget = budget, Side0 = side0,
        };
    }

    /// <summary>The former gate and the target of one held level (spec 13.1; RV4R2-40): the gates 8,000 / 3,000 / 900 /
    /// 260 are the spec's, the targets gear-details.weapons.json's <c>budgets</c> (6,000 / 2,500 / 700 / 200). Both are
    /// PRINTED (D187); neither changes a mesh.</summary>
    public static (int Gate, int Target) HeldGate(string level, GearDetailsConfig details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var gate = level switch { "v" => 8000, "lod0" => 3000, "lod1" => 900, "lod2" => 260, _ => throw new ArgumentException(level, nameof(level)) };
        var target = level switch { "v" => 6000, "lod0" => 2500, "lod1" => 700, _ => 200 };
        if (details.HeldBudgets is { } hb) target = level switch { "v" => hb.V, "lod0" => hb.Lod0, "lod1" => hb.Lod1, _ => hb.Lod2 };
        return (gate, target);
    }

    // =================================================================================================================
    // Channels (RW fix 12, as amended: departure W2a-2)
    // =================================================================================================================

    /// <summary>
    /// One level's per-vertex contract (spec 5.14.1 steps 3-4, 5.6, 5.12.3; D142, D168; RW fix 12) over the ONE channel
    /// layout worn and held share (D168: one <c>DetailFragment</c>, one writer), for a held mesh whose parts are listed in
    /// <paramref name="parts"/>:
    /// <list type="bullet">
    /// <item>per part, <c>SurfaceChart.Build</c> with that part's own surface family, its own records (its family's field
    ///   record and the bounded records written on it, as indices into <paramref name="table"/>) and its own declared held
    ///   edges (blade, rim, cartouche; every one exposed): u, v, the region indices, the seam weight, the bind channels and
    ///   the tangent are SurfaceChart's, copied for that part's vertices only (WE2a: one chart call per family would hand
    ///   one part's records to every other part's vertices at the same (u, v));</item>
    /// <item>z, the distance to the part's own declared edge, clamped to +-4 cells (+4 where the part has none): UNSIGNED,
    ///   because a held edge is shared by two faces (a blade's edge bounds both flats), so both flats are "the face" and the
    ///   highlight band and the inset border straddle it;</item>
    /// <item>then a post-pass per vertex: the glint mask (<c>CUSTOM0.a</c> = 1 on the <c>body</c> and <c>trim</c> roles and
    ///   on a directly named bare-metal colour role, <see cref="GlintOf"/>), the hum (<c>CUSTOM0.r</c> on <see cref="HeldAnchors.Hum"/> of its part, in
    ///   part-local s; players only), the finish (<c>FinishRow.For</c> of each SURFACE's own material class and family at
    ///   the drawn tier into <c>CUSTOM0.g</c>, <c>CUSTOM0.b</c> and <c>CUSTOM1.a</c>), <c>CUSTOM3.g</c> from each part's
    ///   own family (<see cref="SurfaceChart.PackSubClassTier"/>: a sword packs metal, leather and, on a wooden scabbard,
    ///   wood) and the convexity (<see cref="SurfaceChart.DetailConvexityByte"/>, every vertex being DETAIL);</item>
    /// <item>the theta-seam split (<see cref="SurfaceChart.SplitSeam"/>), as assembly does.</item>
    /// </list>
    /// The chart math is SurfaceChart's and is not re-described here: a second writer of it would be the drift D168 ends.
    /// Region edges are drawn by the shader from the interpolated (u, v) and z, never from a vertex boundary (T101's held
    /// half).
    ///
    /// DEPARTURE W2a-2 (from RW's sketch <c>Channels(spec, core, side, edges, table, level, cell, details)</c>): the record
    /// subsets, the families and the finish classes are per PART, so the parts arrive as <see cref="HeldChannelPart"/>s
    /// instead of one edge list and one family; <paramref name="table"/> is still the item's one instance (RW fix 26).
    /// </summary>
    public static PeopleArrays Channels(HeldSpec spec, BodyArrays core, SurfaceChart.MeshSide side,
                                        IReadOnlyList<HeldChannelPart> parts, IReadOnlyList<InkRegion> table,
                                        GearGrammar.DetailLevel level, float cell, GearDetailsConfig details)
        => Channels(spec, core, side, parts, table, level, cell, details, out _);

    /// <summary><see cref="Channels(HeldSpec, BodyArrays, SurfaceChart.MeshSide, IReadOnlyList{HeldChannelPart}, IReadOnlyList{InkRegion}, GearGrammar.DetailLevel, float, GearDetailsConfig)"/>
    /// with the level's <see cref="HeldLevelSide"/> (what T75, T78 and T101's held half read: each output vertex's part,
    /// role, s and chart, after the seam split).</summary>
    public static PeopleArrays Channels(HeldSpec spec, BodyArrays core, SurfaceChart.MeshSide side,
                                        IReadOnlyList<HeldChannelPart> parts, IReadOnlyList<InkRegion> table,
                                        GearGrammar.DetailLevel level, float cell, GearDetailsConfig details,
                                        out HeldLevelSide levelSide)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(side);
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(details);
        var precision = SurfaceChart.PrecisionOf(level)
            ?? throw new ArgumentException($"level {level} carries no people channels (spec 5.12.4: only V, LOD-H, LOD-V and LOD0)", nameof(level));
        var n = core.Positions.Length;
        var per = precision == SurfaceChart.ChannelPrecision.Float ? 16 : 8;
        var bind = SurfaceChart.CarriesBind(level);
        var byIndex = parts.ToDictionary(p => p.Chart.PartIndex);
        var charts = parts.Select(p => p.Chart).ToArray();
        var c2 = new byte[n * per];
        var c3 = new byte[n * 4];
        var uv = bind ? new float[n * 2] : [];
        var uv2 = bind ? new float[n * 2] : [];
        var tangent = new float[n * 4];
        var wrap = new float[n];
        var farZ = SurfaceChart.EdgeClampCells * cell;

        // One SurfaceChart call per group of parts that share a family, a record list and an edge list (most module
        // parts share their host's), each copied into the vertices of its own parts only.
        var groups = parts.GroupBy(p => p.GroupKey, StringComparer.Ordinal).OrderBy(g => g.Min(p => p.Chart.PartIndex)).ToArray();
        var tier = DrawnTier(spec.Key);
        foreach (var g in groups)
        {
            var first = g.First();
            var records = first.Records.Select(i => table[i]).ToArray();
            var members = g.Select(p => p.Chart.PartIndex).ToHashSet();
            var (subCore, subSide, map) = SubMesh(core, side, members);
            var chart = SurfaceChart.Build(subCore, subSide, g.Select(p => p.Chart).ToArray(), first.Edges, records, level, cell, first.Family, tier);
            var e = chart.EdgeNames.Count;
            for (var j = 0; j < map.Length; j++)
            {
                var v = map[j];
                Array.Copy(chart.Custom2, j * per, c2, v * per, per);
                var z = farZ;
                for (var k = 0; k < e; k++) z = Math.Min(z, Math.Abs(chart.EdgeDistances[j * e + k]));
                SurfaceChart.WriteC2(c2, precision, v, 2, Math.Clamp(z, -farZ, farZ));
                var border = SurfaceChart.ReadC2(chart.Custom2, precision, j, 3);
                SurfaceChart.WriteC2(c2, precision, v, 3, border >= 0 ? first.Records[(int)border] : InkRegions.NoRegionFloat);
                var field = chart.Custom3[j * 4];
                c3[v * 4] = field == InkRegions.NoRegionByte ? InkRegions.NoRegionByte : (byte)first.Records[field];
                c3[v * 4 + 1] = chart.Custom3[j * 4 + 1];
                c3[v * 4 + 3] = chart.Custom3[j * 4 + 3];
                if (bind)
                {
                    uv[v * 2] = chart.Uv[j * 2];
                    uv[v * 2 + 1] = chart.Uv[j * 2 + 1];
                    uv2[v * 2] = chart.Uv2[j * 2];
                    uv2[v * 2 + 1] = chart.Uv2[j * 2 + 1];
                }
                Array.Copy(chart.Tangent, j * 4, tangent, v * 4, 4);
                wrap[v] = chart.WrapU[j];
            }
        }
        var conv = Convexity(core);
        for (var v = 0; v < n; v++) c3[v * 4 + 2] = conv[v];
        var finished = PostPass(spec, core, side, byIndex, details, tier);
        var split = SurfaceChart.SplitSeam(finished, precision, c2, c3, uv, uv2, tangent, wrap);
        levelSide = HeldLevelSide.Of(side, split.Source, split.WrapU, byIndex);
        return new PeopleArrays
        {
            Core = split.Arrays, Custom2 = split.Custom2, Custom3 = split.Custom3, Uv = split.Uv, Uv2 = split.Uv2,
            Tangent = split.Tangent, Regions = table, Level = LevelLetter(level),
        };
    }

    /// <summary>
    /// The vertices of a set of whole parts as a mesh of their own (in the original vertex order) with the triangles all
    /// of whose corners are theirs, and the map from each of its vertices back to the original. WHY: SurfaceChart.Build
    /// computes every vertex's distance to every edge polyline it is given, and one call per group over the whole item
    /// cost (groups x vertices x edge samples) - over a second on a serrated T4 sword. Every value it writes is a function
    /// of the vertex's own position, normal, part-local and part (the tangent's handedness of its part's own triangles),
    /// and a held mesh is DETAIL only, so its parts share no vertex and no triangle: the sub-mesh gives each member vertex
    /// exactly the bytes the whole mesh would, at a cost of its own size.
    /// </summary>
    private static (BodyArrays Core, SurfaceChart.MeshSide Side, int[] Map) SubMesh(BodyArrays a, SurfaceChart.MeshSide side, HashSet<int> parts)
    {
        if (side.MassVertexCount > 0)
            throw new InvalidOperationException($"a held mesh is DETAIL only (fact 140), but this one has {side.MassVertexCount} MASS vertices");
        var n = a.Positions.Length;
        var map = Enumerable.Range(0, n).Where(v => parts.Contains(side.VertexPart[v])).ToArray();
        var back = new int[n];
        Array.Fill(back, -1);
        for (var j = 0; j < map.Length; j++) back[map[j]] = j;
        static int[] Tris(int[] ix, int[] back)
        {
            var list = new List<int>(ix.Length);
            for (var t = 0; t + 2 < ix.Length; t += 3)
                if (back[ix[t]] >= 0 && back[ix[t + 1]] >= 0 && back[ix[t + 2]] >= 0)
                {
                    list.Add(back[ix[t]]);
                    list.Add(back[ix[t + 1]]);
                    list.Add(back[ix[t + 2]]);
                }
            return list.ToArray();
        }
        T[] Pick<T>(T[] src, int per) where T : struct
        {
            if (src.Length == 0) return src;
            var r = new T[map.Length * per];
            for (var j = 0; j < map.Length; j++) Array.Copy(src, map[j] * per, r, j * per, per);
            return r;
        }
        var sub = new BodyArrays
        {
            Positions = Pick(a.Positions, 1), Normals = Pick(a.Normals, 1), Colors = Pick(a.Colors, 1), Custom0 = Pick(a.Custom0, 4),
            Custom1 = Pick(a.Custom1, 4), Bones = Pick(a.Bones, 4), Weights = Pick(a.Weights, 4), IndicesCcw = Tris(a.IndicesCcw, back),
            FlameIndicesCcw = Tris(a.FlameIndicesCcw, back), Version = a.Version, Stats = a.Stats with { Verts = map.Length }, Rest = a.Rest,
        };
        var subSide = new SurfaceChart.MeshSide(map.Select(v => side.PartLocal[v]).ToArray(), map.Select(v => side.VertexPart[v]).ToArray(),
                                                map.Select(v => side.VertexSecond[v]).ToArray(), map.Select(v => side.VertexD1[v]).ToArray(),
                                                map.Select(v => side.VertexD2[v]).ToArray(), 0);
        return (sub, subSide, map);
    }

    /// <summary>The tier the composition is drawn at (C6): the key's, or <see cref="HeldGrammar.MutedMaxTier"/> for a
    /// muted key above it, exactly as Compose clamps it, so the finish and the field pattern are the drawn tier's.</summary>
    public static int DrawnTier(HeldKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Muted ? Math.Min(key.Tier, HeldGrammar.MutedMaxTier) : key.Tier;
    }

    private static string LevelLetter(GearGrammar.DetailLevel level) => level switch
    {
        GearGrammar.DetailLevel.V => "v",
        GearGrammar.DetailLevel.Lod0 => "0",
        GearGrammar.DetailLevel.Lod1 => "1",
        GearGrammar.DetailLevel.Lod2 => "2",
        _ => throw new ArgumentException($"level {level} is not a held level (V, LOD0, LOD1, LOD2)", nameof(level)),
    };

    /// <summary>
    /// The per-vertex post-pass every level shares (spec 5.6, 5.14.1 step 3; D142): the glint mask in CUSTOM0.a (1 on
    /// <c>body</c>, <c>trim</c> and a directly named bare-metal colour role, 0 on every other role: the part's
    /// <see cref="HeldChannelPart.Glint"/>, H4), the hum in CUSTOM0.r (1 exactly on the published hum region
    /// of its part, players only, C10/R6), and the finish in CUSTOM0.g (roughness), CUSTOM0.b (specular) and CUSTOM1.a
    /// (metal), read from each surface's own material class and family at the drawn tier (the grip is leather, the haft
    /// wood; FinishRow is read, never copied). A <c>void</c> or miss surface keeps the bytes the mesher baked.
    /// </summary>
    private static BodyArrays PostPass(HeldSpec spec, BodyArrays a, SurfaceChart.MeshSide side,
                                       IReadOnlyDictionary<int, HeldChannelPart> parts, GearDetailsConfig details, int tier)
    {
        var n = a.Positions.Length;
        var c0 = (byte[])a.Custom0.Clone();
        var c1 = (byte[])a.Custom1.Clone();
        var hum = spec.Anchors.Hum;
        for (var v = 0; v < n; v++)
        {
            var p = parts[side.VertexPart[v]];
            c0[v * 4 + 3] = p.Glint ? (byte)255 : (byte)0;
            var humOn = !spec.Key.Muted && hum is { } h && p.HumPart
                        && SurfaceChart.AxisParam(side.PartLocal[v]) is var s && s >= h.S0 - 1e-6 && s <= h.S1 + 1e-6;
            c0[v * 4] = humOn ? (byte)255 : (byte)0;
            if (p.Finish is { } f)
            {
                c0[v * 4 + 1] = f.Rough;
                c0[v * 4 + 2] = f.Spec;
                c1[v * 4 + 3] = f.Metal;
            }
        }
        return new BodyArrays
        {
            Positions = a.Positions, Normals = a.Normals, Colors = a.Colors, Custom0 = c0, Custom1 = c1, Bones = a.Bones,
            Weights = a.Weights, IndicesCcw = a.IndicesCcw, FlameIndicesCcw = a.FlameIndicesCcw, Version = a.Version,
            Stats = a.Stats, Rest = a.Rest,
        };
    }

    /// <summary>CUSTOM3.b on a DETAIL-only mesh (spec 5.12.4): the mean-curvature byte of every vertex over its one-ring
    /// (<see cref="SurfaceChart.DetailConvexityByte"/>, unit 1: a held item's plan unit is a tile). Neighbours in triangle
    /// order, so the byte is a pure function of the mesh.</summary>
    private static byte[] Convexity(BodyArrays a)
    {
        var n = a.Positions.Length;
        var ring = new List<int>[n];
        for (var v = 0; v < n; v++) ring[v] = [];
        var ix = a.IndicesCcw;
        for (var t = 0; t + 2 < ix.Length; t += 3)
            for (var k = 0; k < 3; k++)
            {
                var v = ix[t + k];
                foreach (var u in new[] { ix[t + (k + 1) % 3], ix[t + (k + 2) % 3] })
                    if (!ring[v].Contains(u)) ring[v].Add(u);
            }
        var outB = new byte[n];
        for (var v = 0; v < n; v++)
            outB[v] = SurfaceChart.DetailConvexityByte(a.Positions[v], a.Normals[v], ring[v].Select(u => (a.Positions[u], a.Normals[u])), 1f);
        return outB;
    }

    // =================================================================================================================
    // The build context: parts, plan, instances, fields, modules, table
    // =================================================================================================================

    /// <summary>What a build reads besides the spec (the catalogs and the palette), carried together.</summary>
    private sealed class Ctx(HeldSpec spec, WeaponModelsCatalog weapons, GearDetailsConfig details, BodyConfig cfg,
                             ParallelOptions? par, MaterialPaletteConfig palette, MutedRule muted, LookFinish? finish = null)
    {
        public readonly HeldSpec Spec = spec;
        public readonly WeaponModelsCatalog Weapons = weapons;
        public readonly GearDetailsConfig Details = details;
        public readonly BodyConfig Cfg = cfg;
        public readonly ParallelOptions? Par = par;
        public readonly MaterialPaletteConfig Palette = palette;
        public readonly MutedRule Muted = muted;
        /// <summary>H5: the item's finish tables, whose held share the swatches bake (null: none, today's bytes).</summary>
        public readonly LookFinish? Finish = finish;

        public Prepared Prepare(IReadOnlyList<HeldPart> parts, IReadOnlyList<DetailCall> calls, string piece, List<string> notices)
        {
            var plan = Plan.Of(Spec, parts, piece, Cfg, Palette, Muted, notices, Details, Weapons, Finish);
            // The anchor field of every kind instance, over the parsed geometry of the item (and, for a piece, the item it
            // covers, so its modules seat on the outermost present surface and its anchors know what buries them).
            var itemPlan = piece.Length == 0 ? plan : Plan.Of(Spec, Spec.Parts, "", Cfg, Palette, Muted, [], Details, Weapons, Finish);
            var geo = new HeldGeometry(Spec, Weapons, plan, piece.Length == 0 ? null : itemPlan, notices);
            var prepared = new Prepared(this, plan, geo);
            prepared.BindModules(calls, notices);
            return prepared;
        }
    }

    /// <summary>A prepared item: its plan, its geometry and anchor fields, its bound modules' parts and records, and the
    /// item's one INK table.</summary>
    private sealed class Prepared(Ctx ctx, Plan plan, HeldGeometry geo)
    {
        public readonly Plan Plan = plan;
        public readonly HeldGeometry Geo = geo;
        public PartDef[] AllDefs = [];
        public IReadOnlyList<InkRegion> Table = [];
        /// <summary>The bound module instances that stand off the item's surface (T63's relief half), one line each.</summary>
        public readonly List<string> ModuleSeatProblems = [];
        /// <summary>Per base part index, the indices into <see cref="Table"/> of its own records (the field first).</summary>
        private readonly Dictionary<int, List<int>> _recordsOf = new();
        /// <summary>Per module part id, the records its own instance wrote, re-bounded on the module part itself.</summary>
        private readonly Dictionary<string, List<int>> _moduleRecords = new(StringComparer.Ordinal);
        /// <summary>Per module part id, the base part it is hosted on (its role's family is read from there).</summary>
        private readonly Dictionary<string, int> _moduleHost = new(StringComparer.Ordinal);

        /// <summary>
        /// Binds the calls (the composer's, resolved at the tier) to the kind instances' anchor fields through the shared
        /// DetailBuilder, one host per kind instance; parses every emitted DETAIL part; and builds the item's one INK
        /// table: each surface family's full-chart field record (one per drawing, first, never dropped: note N16), the
        /// composer's HeldInk records (the ornament with its s window) and the modules' own records, merged by
        /// InkRegions.Build. The ornament's engrave calls are drawn through their HeldInk records, which carry the s window
        /// the shared engrave emitter cannot read (a held call's <c>s</c> is the composer's region), so each is one record,
        /// never two.
        /// </summary>
        public void BindModules(IReadOnlyList<DetailCall> calls, List<string> notices)
        {
            var spec = ctx.Spec;
            var tier = DrawnTier(spec.Key);
            var wanted = new List<(InkRegion Rec, int Part, string? ModulePart)>();

            // 1. The field records: one per (family, pattern) the item's parts are drawn in. The cartouche's part of a
            // signed item always carries one (H4): the people shader draws the sign stamp only on fragments whose field
            // slot is that part's field record (PeopleShaders.HeldSignFragment; its centre is that record's u middle and
            // the cartouche's s middle), so a cartouche part whose surface rung is PLAIN at the drawn tier (metal at T4,
            // horn and crystal at every tier) had no field record, its vertices no field region, and the stamp was never
            // drawn: the T4 frame stood round nothing (SC-WE2's c1, "the T3/T4 relief frame sits off the stamp";
            // measured: the lab's region read found no region on the T4 blank). Such a part takes the PLAIN field record,
            // contrast 0 (it draws no pattern), so the stamp has its region and its centre at every tier.
            var cartPart = spec.Key.Sign.Length > 0 ? CartouchePartIndex(spec, Plan) : -1;
            for (var i = 0; i < Plan.Defs.Length; i++)
            {
                if (Plan.FieldOf(i, ctx.Details, tier) is { } fr) wanted.Add((fr, i, null));
                else if (i == cartPart)
                    wanted.Add((InkRegions.FieldEverywhere(GearGrammar.FieldPatterns[0], GearGrammar.InkRoles[0], 1f, 0f), i, null));
            }

            // 2. The composer's ink (the ornament): bounded on its part, in the part's chart.
            var charts = Plan.ChartScales(ctx.Weapons.Cells.Select(c => (float)c).ToArray(), ctx.Cfg, ctx.Par, ctx.Details, tier);
            var ornament = new List<HeldInk>();
            foreach (var ink in spec.Ink)
            {
                var pi = Plan.IndexOfPart(ink.PartId);
                if (pi < 0) continue;   // a piece build: the item's ornament is not on the piece
                var cp = charts[pi];
                wanted.Add((HeldGrammar.ToInkRegion(ink, cp.Length, SurfaceChart.WrapOf(cp)), pi, null));
                ornament.Add(ink);
            }

            // 3. The modules, per kind instance (RW fix 13: the call's HostId is a kind instance id). First the wrap rows'
            // windings (request WE/data-4): the shared emitter has no notice channel, so a row whose count the wrap cannot
            // draw is said here, once per row, and the emitter draws one winding (DetailBuilder.WrapWindingsOf).
            notices.AddRange(WrapNotices(calls, ctx.Details, tier, spec.Key.Family));
            var moduleDefs = new List<PartDef>();
            foreach (var inst in Geo.Instances)
            {
                var own = calls.Where(c => c.HostId == inst.Id && !IsOrnamentEngrave(c, ornament)).ToList();
                if (own.Count == 0) continue;
                var host = Geo.PlacedFormOf(inst, ctx.Details, ctx.Palette, charts, tier);
                host = host with { Anchors = Geo.ClearOfFittings(host.Anchors, own) };
                var outp = DetailBuilder.Build(host, own, ctx.Details, null);
                notices.AddRange(outp.Notices);
                notices.AddRange(outp.Degraded);
                // T63's relief half (spec 3.9.6's "shared relief modules ... an anchor ... their own" row): every module
                // instance that is geometry stands on the outermost present surface, by the shared rule T45 reads
                // (DetailBuilder.SeatProblems), measured against the item's own seat surface, never a stand-in.
                ModuleSeatProblems.AddRange(DetailBuilder.SeatProblems(outp, host.Seat).Select(p => $"{inst.Id}: {p}"));
                foreach (var mi in outp.Instances)
                {
                    var anchorPart = Geo.PartOfAnchor(inst, mi.Anchor);
                    foreach (var rec in mi.Ink)
                    {
                        if (!float.IsFinite(rec.U0) || !float.IsFinite(rec.V0))
                        {
                            notices.Add($"[held] {spec.Key.Family}: {mi.Module}({mi.Variant}) at {mi.Anchor} wrote an INK record on a part with no chart; not drawn (D21)");
                            continue;
                        }
                        if (anchorPart >= 0) wanted.Add((rec, anchorPart, null));
                    }
                    foreach (var pj in mi.Parts)
                    {
                        var id = (string)pj["id"]!;
                        if (id.EndsWith("." + DetailBuilder.BevelCutMarker, StringComparison.Ordinal))
                        {
                            // The bevel's crease (DetailBuilder.Weapons.cs): a cut into its host blade at V, never a mesh.
                            var facets = pj[DetailBuilder.BevelFacetsKey] is JsonValue fv && fv.TryGetValue<int>(out var fi) ? fi : 1;
                            var width = pj[DetailBuilder.BevelWidthKey] is JsonValue wv && wv.TryGetValue<double>(out var wd) ? (float)wd : 0f;
                            if (anchorPart >= 0 && width > 0f)
                                Plan.Cuts.Add(new BevelCut(anchorPart, mi.Anchor.EndsWith(".R", StringComparison.Ordinal), facets, width));
                            continue;
                        }
                        _moduleHost[id] = anchorPart >= 0 ? anchorPart : inst.Parts[0];
                        // The instance's own records, re-bounded over the module part itself (a roped roll's rope is drawn ON
                        // the roll, not only on the surface under it).
                        foreach (var rec in mi.Ink.Where(r => float.IsFinite(r.U0)))
                            wanted.Add((rec with { U0 = -ModuleBound, U1 = ModuleBound, V0 = -ModuleBound, V1 = ModuleBound, Wrap = 0 }, -1, id));
                    }
                    moduleDefs.AddRange(mi.Parts.Where(pj => !((string)pj["id"]!).EndsWith("." + DetailBuilder.BevelCutMarker, StringComparison.Ordinal))
                                                .Select(pj => Plan.ParseModulePart(pj, notices)).OfType<PartDef>());
                }
            }
            AllDefs = Plan.Defs.Concat(moduleDefs).ToArray();
            Plan.SetModuleParts(moduleDefs, _moduleHost);

            // 4. The table: field records first and never dropped (InkRegions.Build), then the rest merged and stepped.
            // THE ORDER IS SPECIFICITY (WE2a, measured): a vertex has one border slot and one field slot, and SurfaceChart
            // gives each to the FIRST record of the table that covers the vertex. The composer's ornament border runs the
            // whole blade (its record is the blade's whole chart: it is drawn round z = inset, wherever that is), so in
            // emitter order it claimed every blade vertex and the forte band (T3 rope, T4 running scroll), the bevel's
            // facet shoulders and the honed line never drew on the blade at all. A held item's records are therefore
            // ordered by the chart area they cover, smallest first (a stable sort, so equal areas keep their emitter
            // order): a record drawn on a small window wins inside it and the broad record keeps every vertex outside,
            // the rule FW1 gave the field slot ("a bounded field wins where it reaches"), applied to the border slot.
            // The full-chart surface records are last by construction (their sentinel bounds), and the degrade steps,
            // which take the LAST ornament first, then yield the broadest ornament first.
            wanted = wanted.Select((w, i) => (w, i)).OrderBy(x => Area(x.w.Rec)).ThenBy(x => x.i).Select(x => x.w).ToList();
            var cap = Math.Min(InkRegions.MaxRecords, ctx.Details.Budgets.InkRegionsPerLook);
            var (table, degraded, over) = InkRegions.Build(wanted.Select(w => w.Rec).ToList(), cap, out var map);
            notices.AddRange(degraded);
            if (over || table.Count > cap)
                notices.Add(string.Create(CultureInfo.InvariantCulture,
                    $"[held] {spec.Key.Family} needs {table.Count} INK records after every step, over the cap {cap} (T101; a visible miss, never a silent drop)"));
            Table = table;
            for (var w = 0; w < wanted.Count; w++)
            {
                var idx = map[w];
                if (idx < 0 || idx >= table.Count) continue;
                if (wanted[w].ModulePart is { } mp)
                    (_moduleRecords.TryGetValue(mp, out var l) ? l : _moduleRecords[mp] = []).Add(idx);
                else
                    (_recordsOf.TryGetValue(wanted[w].Part, out var l) ? l : _recordsOf[wanted[w].Part] = []).Add(idx);
            }
        }

        /// <summary>The index among a plan's parts of the chassis cartouche's part (the part whose id is the cartouche's, or
        /// starts with it, or whose slot it names: the rule the stamp's consumers read), -1 when this mesh has none (a
        /// piece).</summary>
        internal static int CartouchePartIndex(HeldSpec spec, Plan plan)
        {
            var cart = spec.Anchors.Cartouche.Part;
            for (var i = 0; i < plan.Parts.Count; i++)
            {
                var p = plan.Parts[i];
                if (p.Id == cart || p.Id.StartsWith(cart + ".", StringComparison.Ordinal) || p.Slot == cart) return i;
            }
            return -1;
        }

        /// <summary>
        /// The wrap rows' notices (request WE/data-4, H4): for every bound <c>w.wrap</c> call (and its children), its
        /// variant row's windings read through <see cref="DetailBuilder.WrapWindingsOf"/>; a count the emitter has no
        /// reading for is one line naming the variant and the count. Distinct, so a row bound twice says it once.
        /// </summary>
        internal static IEnumerable<string> WrapNotices(IEnumerable<DetailCall> calls, GearDetailsConfig details, int tier, string family)
        {
            var wrap = GearGrammar.ModuleKinds[15];
            if (!details.Modules.TryGetValue(wrap, out var row)) yield break;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<DetailCall>(calls.Reverse());
            while (stack.Count > 0)
            {
                var c = stack.Pop();
                foreach (var child in c.Children.Reverse()) stack.Push(child);
                if (c.Module != wrap || !row.Variants.TryGetValue(c.Variant, out var vr)) continue;
                DetailBuilder.WrapWindingsOf(vr, tier, out var problem);
                if (problem is not null && seen.Add(c.Variant))
                    yield return $"[held] {family}: {wrap} variant '{c.Variant}': {problem} (request WE/data-4)";
            }
        }

        /// <summary>A record's chart area (tiles squared, its u span unwrapped), the specificity order of the table.</summary>
        private static double Area(InkRegion r)
            => Math.Max(0.0, (double)r.U1 - r.U0) * Math.Max(0.0, (double)r.V1 - r.V0);

        /// <summary>The bounds a module's own record takes over the module part itself (tiles): past any held part's chart
        /// (a held item is under 2 tiles long), so every vertex of the part is inside, and far below the full-chart
        /// sentinel, so it stays a BOUNDED record (it wins its part's field slot) and the shader's edge arithmetic stays in
        /// range.</summary>
        private const float ModuleBound = 8f;

        /// <summary>Whether a call is one of the ornament's engrave calls, which the composer also wrote as a HeldInk record
        /// on the same kind instance with the same kind, motif and role (spec 3.9.9.2; one record per drawing).</summary>
        private static bool IsOrnamentEngrave(DetailCall c, IReadOnlyList<HeldInk> ornament)
            => ornament.Any(i => i.PartId.StartsWith(c.HostId + ".", StringComparison.Ordinal) && i.Kind == c.Variant
                                 && c.Params["motif"] is JsonValue m && m.TryGetValue<string>(out var motif) && motif == i.PatternOrMotif
                                 && c.Params["role"] is JsonValue r && r.TryGetValue<string>(out var role) && role == i.Role);

        /// <summary>The LOD0 chart scales of every base part (length, mean circumference, base period): the one scale of
        /// each part at every level (JF: LOD-H/LOD0 rule; here V/LOD0), which the INK records were bounded in.</summary>
        public Dictionary<int, SurfaceChart.ChartPart> BaseCharts(float[] cells)
            => Plan.ChartScales(cells, ctx.Cfg, ctx.Par, ctx.Details, DrawnTier(ctx.Spec.Key));

        /// <summary>A channel level (V or LOD0): the crease split (V), then <see cref="HeldBuilder.Channels"/>.</summary>
        public PeopleArrays Channels(BodyRecipe recipe, BodyArrays arrays, BodyMesher.MeshReport rep, GearGrammar.DetailLevel level,
                                     float cell, Dictionary<int, SurfaceChart.ChartPart> lod0Charts, IReadOnlyList<InkRegion> table,
                                     List<string> notices, bool crease, out HeldLevelSide levelSide)
        {
            var side = new SurfaceChart.MeshSide(rep.PartLocal, rep.VertexPart, rep.VertexSecond, rep.VertexD1, rep.VertexD2, rep.MassVertexCount);
            (arrays, side) = Plan.TipSections(recipe, arrays, side);
            if (crease) arrays = Plan.Bevel(recipe, arrays, side);
            if (crease) (arrays, side) = Plan.Crease(recipe, arrays, side, DrawnTier(ctx.Spec.Key), ctx.Details);
            // H4b: the shared strength row (weapon-parts-shared.json jointShade) darkens the contact shade ONLY at
            // V (level == DetailLevel.V); LOD0's bytes stay exactly ContactShade's floor (strength 1.0), per H4b's
            // own done-when.
            arrays = ContactShade(arrays, side, strengthen: level == GearGrammar.DetailLevel.V);
            var used = side.VertexPart.Distinct().OrderBy(i => i).ToArray();
            var traces = SurfaceChart.AxisTraces(arrays, side, used);
            var parts = new List<HeldChannelPart>();
            foreach (var pi in used)
            {
                var chart = lod0Charts.TryGetValue(pi, out var c0) ? c0 : Plan.ModuleChart(pi, recipe, traces[pi]);
                parts.Add(Plan.ChannelPart(pi, recipe, chart, RecordsOf(pi, recipe), Geo.EdgesOfPart(pi, recipe), ctx.Details, DrawnTier(ctx.Spec.Key), notices));
            }
            return HeldBuilder.Channels(ctx.Spec, arrays, side, parts, table, level, cell, ctx.Details, out levelSide);
        }

        /// <summary>LOD1 or LOD2: Core only, with the post-pass (glint, hum, finish; the field pattern's tail in the
        /// roughness and COLOR.a, as assembly bakes it for the lite levels, API.md B4).</summary>
        public PeopleArrays Lite(BodyRecipe recipe, BodyArrays arrays, BodyMesher.MeshReport rep, int lod, IReadOnlyList<InkRegion> table, List<string> notices)
        {
            var side = new SurfaceChart.MeshSide(rep.PartLocal, rep.VertexPart, rep.VertexSecond, rep.VertexD1, rep.VertexD2, rep.MassVertexCount);
            (arrays, side) = Plan.TipSections(recipe, arrays, side);
            // H4b's strength row is V-only (above); the Lite path (LOD1-LOD2) never strengthens, so its bytes are
            // likewise unaffected by the row.
            arrays = ContactShade(arrays, side, strengthen: false);
            var tier = DrawnTier(ctx.Spec.Key);
            var parts = side.VertexPart.Distinct().ToDictionary(pi => pi, pi =>
                Plan.ChannelPart(pi, recipe, new SurfaceChart.ChartPart(pi, recipe.Parts[pi].Id, "", 1, 1, 0, false), [], [], ctx.Details, tier, notices, lite: lod));
            var finished = PostPass(ctx.Spec, arrays, side, parts, ctx.Details, tier);
            return new PeopleArrays { Core = Plan.TailBake(finished, side, parts, ctx.Cfg), Regions = table, Level = lod.ToString(CultureInfo.InvariantCulture) };
        }

        /// <summary>
        /// THE CONTACT SHADE (H4; PLAN 2.4: "a contact shade at kind joints (the inter-layer AO term on the held fields),
        /// with a measured joint metric"). WHY: a held item is one DETAIL-only recipe, and the mesher's AO is per part, so
        /// where two parts meet (a guard's block and its arm, the guard on the grip, the blade in the guard's mouth) neither
        /// part shades the other: the joint reads as two pieces touching, a pale notch where the eye expects the dark
        /// line of a fitting seated in its neighbour (the owner's "nothing floats", read at the closest levels). The fix
        /// the plan chose over a fuse (review4's held spike: a fuse fillets at V but is lumpy at LOD0) is this term: the
        /// worn layers' own contact AO (InterLayerAo, D130), applied between the item's base PARTS: each part's vertices
        /// tap along their normals into every other base part's signed distance, by layering.interAo's taps (four, 0.004
        /// to 0.030; read in the held size unit, tiles, D173), and the result is combined with the mesher's AO by min
        /// (order-free, never brighter). Module parts (a roll, a wrap's strip) neither tap nor occlude: they are details
        /// seated ON a surface, and their own seat is T63's. Every byte is a function of the vertex and the parts, so the
        /// bytes are equal across thread counts (InterLayerAo.Bake's rule).
        ///
        /// H4b (checkpoint B's call B3): the T4 guard's block-to-arm joint read only 8.3% darker than its faces at V,
        /// under H4's 10% floor (H7's reading), and the plan's fallback -- a V-only geometric fuse -- was overruled:
        /// there is no notch to fillet, only a shade too faint. So <paramref name="strengthen"/> (true only at V;
        /// <see cref="Channels(BodyRecipe,BodyArrays,BodyMesher.MeshReport,GearGrammar.DetailLevel,float,Dictionary{int,SurfaceChart.ChartPart},IReadOnlyList{InkRegion},List{string},bool,out HeldLevelSide)"/>
        /// passes it, the Lite path never does) reads ONE shared row (<c>weapon-parts-shared.json</c>
        /// <c>jointShade.strength</c>, <see cref="WeaponPartsConfig.JointShadeStrength"/>) and multiplies every
        /// vertex's darkening fraction <c>(1 - ao)</c> by it before the min-combine, so a strength of 1.0 (the
        /// default when no row exists) is this method's floor, byte-equal to before H4b, and every held joint's
        /// shade darkens alike through the one number, never one kind's.
        /// </summary>
        public BodyArrays ContactShade(BodyArrays a, SurfaceChart.MeshSide side, bool strengthen)
        {
            var row = (PeopleConfigs.Current.Layers as GearLayersCatalog)?.Config.Layering.InterAo ?? LayeringRow.Defaults.InterAo;
            var strength = strengthen ? ctx.Weapons.Parts?.JointShadeStrength ?? 1.0 : 1.0;
            var baseParts = Plan.Defs.Length;
            var shapes = Geo.Shapes;
            var drawn = Enumerable.Range(0, Math.Min(baseParts, shapes.Count)).Where(i => side.VertexPart.Contains(i)).ToArray();
            if (drawn.Length < 2) return a;
            var colors = (Color[])a.Colors.Clone();
            var occluders = drawn.ToDictionary(i => i, i => (InterLayerAo.IOccluder)new PartOccluder(shapes[i]));
            foreach (var pi in drawn)
            {
                var tap = side.VertexPart.Select(p => p == pi).ToArray();
                var others = drawn.Where(j => j != pi).Select(j => occluders[j]).ToArray();
                var bytes = InterLayerAo.Bake(a.Positions, a.Normals, tap, others, row, ctx.Par);
                for (var v = 0; v < colors.Length; v++)
                    if (tap[v] && bytes[v] < InterLayerAo.Open)
                    {
                        var ao = bytes[v] / 255f;
                        // H4b: strength amplifies the SHADE (1 - ao), never the open-air floor, so a tap that found
                        // no occluder (ao == 1, excluded above by bytes[v] < Open) is never touched and strength ==
                        // 1.0 reproduces ao exactly (LOD0 and the Lite path stay byte-equal).
                        if (strength > 1.0) ao = 1f - Math.Clamp((1f - ao) * (float)strength, 0f, 1f);
                        if (ao < colors[v].A) colors[v] = new Color(colors[v].R, colors[v].G, colors[v].B, ao);
                    }
            }
            return new BodyArrays
            {
                Positions = a.Positions, Normals = a.Normals, Colors = colors, Custom0 = a.Custom0, Custom1 = a.Custom1, Bones = a.Bones,
                Weights = a.Weights, IndicesCcw = a.IndicesCcw, FlameIndicesCcw = a.FlameIndicesCcw, Version = a.Version,
                Stats = a.Stats, Rest = a.Rest,
            };
        }

        /// <summary>One base part's baked shape as an occluder of the contact shade: its own bounds and signed distance
        /// (tiles; the held recipe's unit is a tile).</summary>
        private sealed class PartOccluder(BodyGeometry.Shape shape) : InterLayerAo.IOccluder
        {
            public Aabb Bounds => shape.Bounds;
            public float Distance(Vector3 p) => shape.Distance(p);
        }

        private IReadOnlyList<int> RecordsOf(int pi, BodyRecipe recipe)
        {
            if (pi < Plan.Defs.Length) return _recordsOf.TryGetValue(pi, out var l) ? l : [];
            var id = recipe.Parts[pi].Id;
            var list = new List<int>();
            // A module part: its host family's field record (a roll on a steel guard is steel), then its own records.
            if (_moduleHost.TryGetValue(id, out var host) && _recordsOf.TryGetValue(host, out var hl) && hl.Count > 0
                && Table[hl[0]] is { } f && InkRegions.IsEverywhere(f) && Plan.FamilyOfModule(id) == Plan.FamilyOf(host))
                list.Add(hl[0]);
            if (_moduleRecords.TryGetValue(id, out var ml)) list.AddRange(ml);
            return list;
        }
    }

    // =================================================================================================================
    // The plan: parsed parts, swatches, recipes, charts, families, the tip section and the crease
    // =================================================================================================================

    /// <summary>One part of a held mesh as <see cref="Channels"/> needs it: its chart scale, its surface role, its
    /// family (CUSTOM3.g and the chart's family), the finish bytes of its surface (null on a void or miss surface: the
    /// mesher's bytes stay), its records (indices into the item's table) and its own declared edges, and whether it is the
    /// hum's part.</summary>
    public sealed record HeldChannelPart(SurfaceChart.ChartPart Chart, string Role, string Family, (byte Rough, byte Spec, byte Metal)? Finish,
                                         IReadOnlyList<int> Records, IReadOnlyList<SurfaceChart.EdgeLine> Edges, bool HumPart)
    {
        /// <summary>Whether the grade's glint band runs over this part (CUSTOM0.a): <see cref="HeldBuilder.GlintOf"/> of its
        /// role (H4: a surface word's own row, or a directly named colour role that resolves to bare metal).</summary>
        public bool Glint { get; init; }

        /// <summary>The parts one SurfaceChart call can serve together: equal family, records and edges.</summary>
        public string GroupKey => Family + "|" + string.Join(",", Records) + "|" + string.Join(",", Edges.Select(e => e.Name));
    }

    /// <summary>One bevel cut (w.bevel's crease at V): the host loft's part index, its edge's side (R: +B, L: -B), the
    /// facet count and each facet's width in tiles.</summary>
    internal sealed record BevelCut(int Part, bool Right, int Facets, float Width);

    /// <summary>What V's build reports beside its arrays: the recipe id, the budget line and the notices.</summary>
    public sealed record HeldVReport(string RecipeId, HeldBudgetLine Budget, IReadOnlyList<string> Notices)
    {
        /// <summary>V's per-vertex side (T75, T78, T101's held half), never uploaded.</summary>
        public HeldLevelSide? Side { get; init; }
    }

    /// <summary>
    /// The parsed parts of one held mesh (the item, or one piece) and everything read from them: the PartDef per
    /// <see cref="HeldPart"/> (in mount order), its kind instance, its surface role and material, the swatches, and the
    /// recipes of each level.
    /// </summary>
    internal sealed class Plan
    {
        public required HeldSpec Spec { get; init; }
        public required string Piece { get; init; }
        public required BodyConfig Cfg { get; init; }
        public required MaterialPaletteConfig Palette { get; init; }
        public required MutedRule Muted { get; init; }
        public required IReadOnlyList<HeldPart> Parts { get; init; }
        public required PartDef[] Defs { get; init; }
        /// <summary>Per def, the tip section the composer wrote ("tipSec": [s0, superN]), or null.</summary>
        public required (float S0, float SuperN)?[] TipSec { get; init; }
        public required IReadOnlyDictionary<string, SwatchDef> Swatches { get; init; }
        /// <summary>The detail library (families, surface ladders, finish rows, levels), or null for a bare recipe.</summary>
        public required GearDetailsConfig? Details { get; init; }
        /// <summary>The catalog whose chassis and kind rows the item was composed from.</summary>
        public required WeaponModelsCatalog? Weapons { get; init; }
        private readonly Dictionary<string, int> _moduleHost = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _moduleRole = new(StringComparer.Ordinal);

        public static Plan Of(HeldSpec spec, IReadOnlyList<HeldPart> parts, string piece, BodyConfig cfg,
                              MaterialPaletteConfig palette, MutedRule muted, List<string> notices,
                              GearDetailsConfig? details = null, WeaponModelsCatalog? weapons = null, LookFinish? finish = null)
        {
            var defs = new PartDef[parts.Count];
            var tips = new (float, float)?[parts.Count];
            for (var i = 0; i < parts.Count; i++)
            {
                var hp = parts[i];
                var json = (JsonObject)hp.Part.DeepClone();
                // The tip section rides the loft as held data (WE1-fix); CBS has no such key, so it is read and removed here.
                if (json["tipSec"] is JsonArray ts && ts.Count == 2)
                {
                    tips[i] = ((float)ts[0]!.GetValue<double>(), (float)ts[1]!.GetValue<double>());
                    json.Remove("tipSec");
                }
                // The sign focus (D185; H4): a part marked "sign" is rebuilt from the item's sign word's profile (the one
                // source the stamp and the swing read) before CBS parses it, which never sees the held key.
                if (json.ContainsKey(DetailBuilder.SignFocusKey))
                {
                    var word = spec.Key.Sign == HeldGrammar.MissSign ? weapons?.MissStamp ?? spec.Key.Sign : spec.Key.Sign;
                    var over = weapons?.Parts?.Files.SelectMany(f => f.Signs).FirstOrDefault(x => x.Word == word);
                    json = DetailBuilder.SignFocusPart(json, spec.SignProfile, over, out var problem);
                    if (problem is not null) notices.Add($"[held] {spec.Key.Family}: part {hp.Id}: {problem}");
                }
                json["fuse"] = "detail";
                json["rides"] = BodyRules.RootJoint;
                var swatch = (string?)json["swatch"] ?? "body";
                // A held part keeps its place at LOD2 (spec 3.9.11.4: at distance the item's outline IS its read); the mesher
                // would otherwise drop every DETAIL part under its LOD2 radius, a pommel or a guard included.
                json["lod2"] = true;
                try
                {
                    var list = new List<string>();
                    var ps = cfg.ParsePart(json, $"held.{spec.Key.Family}.{hp.Id}", list);
                    notices.AddRange(list.Select(l => $"[held] {spec.Key.Family}: {l}"));
                    defs[i] = BodyRules.ToDef(ps, _ => null);
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
                {
                    notices.Add($"[held] {spec.Key.Family}: part {hp.Id} would not parse ({ex.Message}); drawn as the marked part (D21)");
                    defs[i] = MarkedPart(hp, cfg, spec);
                }
                _ = swatch;
            }
            var keys = new List<string>();
            foreach (var d in defs) if (!keys.Contains(d.Swatch)) keys.Add(d.Swatch);
            foreach (var role in GearGrammar.SurfaceRoles) if (!keys.Contains(role)) keys.Add(role);
            if (!keys.Contains(MissSwatch)) keys.Add(MissSwatch);
            var sw = new Dictionary<string, SwatchDef>(StringComparer.Ordinal);
            foreach (var k in keys) sw[k] = SwatchOf(k, spec, cfg, palette, muted, notices, finish, details);
            return new Plan
            {
                Spec = spec, Piece = piece, Cfg = cfg, Palette = palette, Muted = muted, Parts = parts, Defs = defs, TipSec = tips,
                Swatches = sw, Details = details, Weapons = weapons,
            };
        }

        /// <summary>The marked part of a part that would not parse (D21): a small magenta blob at its place.</summary>
        private static PartDef MarkedPart(HeldPart hp, BodyConfig cfg, HeldSpec spec)
        {
            var c = hp.Part["center"] is JsonArray a && a.Count == 3 ? a : hp.Part["ctrl"] is JsonArray ct && ct.Count > 0 && ct[0] is JsonArray c0 ? c0 : new JsonArray(0.0, 0.0, 0.0);
            var json = new JsonObject
            {
                ["id"] = hp.Id, ["kind"] = "blob", ["center"] = c.DeepClone(), ["radii"] = new JsonArray(0.01, 0.01, 0.01),
                ["swatch"] = MissSwatch, ["fuse"] = "detail", ["rides"] = BodyRules.RootJoint, ["lod2"] = true,
            };
            return BodyRules.ToDef(cfg.ParsePart(json, $"held.{spec.Key.Family}.{hp.Id}", []), _ => null);
        }

        public int IndexOfPart(string partId)
        {
            for (var i = 0; i < Parts.Count; i++) if (Parts[i].Id == partId) return i;
            return -1;
        }

        /// <summary>A module's DETAIL part (DetailBuilder's JSON, rides and lods set) parsed like any part; a part that will
        /// not parse is one notice and is left out (its instance's other parts still draw).</summary>
        public PartDef? ParseModulePart(JsonObject pj, List<string> notices)
        {
            try
            {
                var list = new List<string>();
                var ps = Cfg.ParsePart(pj, $"held.{Spec.Key.Family}.{(string?)pj["id"]}", list);
                notices.AddRange(list.Select(l => $"[held] {Spec.Key.Family}: {l}"));
                var def = BodyRules.ToDef(ps, _ => null);
                _moduleRole[def.Id] = def.Swatch;
                return def;
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
            {
                notices.Add($"[held] {Spec.Key.Family}: module part {(string?)pj["id"]} would not parse ({ex.Message}); not drawn (D21)");
                return null;
            }
        }

        public void SetModuleParts(IReadOnlyList<PartDef> defs, IReadOnlyDictionary<string, int> hosts)
        {
            foreach (var (k, v) in hosts) _moduleHost[k] = v;
            foreach (var d in defs) _moduleRole[d.Id] = d.Swatch;
        }

        /// <summary>The recipe of one level set: LOD0-LOD2 (<paramref name="levels"/> null, three cells) or the one-level V
        /// variant ("v", one cell, the switches of <paramref name="cellsV"/>).</summary>
        public BodyRecipe Recipe(PartDef[] parts, float[] cells, string? levels, HeldCellsV? cellsV, GearDetailsConfig? details)
        {
            var id = RecipeIdOf(Spec, Piece) + (levels == "v" ? VRecipeSuffix : "");
            var r = new BodyRecipe
            {
                EnemyId = id,
                Plan = "held",
                Route = "people.held",
                Units = "T",
                Unit = 1f,
                VisualSize = 1f,
                HurtboxRadius = 0.1f,
                Tier = 1,
                Category = "held",
                Rim = 0f,
                Symmetric = false,
                Bones = [],
                Parts = parts.Select(p => p with { PieceHash = StableSeed.Hash01($"{id}:{p.Id}") }).ToArray(),
                Palette = Swatches,
                PieceCells = cells,
                PieceOrigins = null,
                // FW1 (JF's flag 3): a tiered recipe's MASS rims take their feature vertex. A held recipe is DETAIL only, so
                // the switch changes no vertex; it is set because the Foundation's rule is "the tiered builders set it", and
                // a held MASS part (none today) would then be crisp by construction.
                SharpDeg = details is null ? null : (float)details.Levels.SharpDeg,
            };
            if (levels == "v" && cellsV is not null)
            {
                r.PieceLevels = "v";
                r.RingMax = cellsV.RingMax;
                r.RingSnap = cellsV.RingSnap;
                r.CreaseDeg = (float)cellsV.CreaseDeg;
                // The blob cap lifted by the ring cap's own ratio over the LOD0 caps (fact 169: 22 rings, 24 blob
                // longitudes), so a pommel is as fine as the blade beside it at V (D144's 29-gon).
                var lift = cellsV.RingMax / 22.0;
                r.BlobMax = (int)Math.Round(BodyGeometry.BlobMaxDefault * lift);
                // NOT the slab cap (WE2a, measured at V): a slab's subdivision is one count n for all six faces, from its
                // half-extent's LENGTH, so a guard bar 0.24 long and 0.024 thick gets an n x n grid on its thin faces too:
                // lifted to 22 it was 2,000-2,900 vertices a slab, 15,000 of a T4 sword's 46,000 at V, every one on a flat
                // face. Under CreaseDeg the slab emitter adds two rows at every face edge at the bevel and 0.3 of it,
                // whatever n is, so the edges' roll and their crease are drawn at the default n and the faces stay flat.
                // The default is the Foundation's (BodyGeometry.SlabMaxDefault), left unset.
            }
            r.Hash = r.ComputeHash();
            return r;
        }

        /// <summary>The recipe id: <c>people.held.&lt;family&gt;.&lt;hash of the canonical text&gt;[.&lt;piece&gt;]</c>. The
        /// canonical text is the held recipe's hash input (spec 3.9.5), so the id is a function of the key.</summary>
        public static string RecipeIdOf(HeldSpec spec, string piece)
            => string.Create(CultureInfo.InvariantCulture, $"people.held.{spec.Key.Family}.{LookHash.Fnv1a64(spec.CanonicalText):x16}{(piece.Length > 0 ? "." + piece : "")}");

        // ---- swatches ------------------------------------------------------------------------------------------------

        /// <summary>The material a surface role takes its finish and family from (spec 3.7.4): its colour role's source
        /// material in the item's colourway (<see cref="RoleColourOf"/>; body and trim the item's material, grip and
        /// leather the strap's leather, haft the haft's wood, a fitting role such as <c>accentMetal</c> its derived
        /// contrasting metal), null for a fixed-colour role (void, miss, thread, fur) or a role sourced from a swatch.</summary>
        public string? MaterialOfRole(string role) => HeldBuilder.MaterialOfRole(role, Spec, Palette);

        private static SwatchDef SwatchOf(string key, HeldSpec spec, BodyConfig cfg, MaterialPaletteConfig palette, MutedRule muted, List<string> notices,
                                          LookFinish? finish = null, GearDetailsConfig? details = null)
        {
            SwatchDef Make(string hex, MatClass mat, float emit)
            {
                var c = LookColor.FromHex(hex);
                static float B(double v) => (float)Math.Round(v * 255.0) / 255f;
                cfg.Shading.Materials.TryGetValue(mat, out var mp);
                mp ??= new BodyConfig.MaterialParams();
                return new SwatchDef(key, new Color(B(c.R), B(c.G), B(c.B), 1f), mat, mp.Rough, mp.Spec, mp.Metal, mp.Back, emit);
            }
            if (key == MissSwatch) return Make(palette.Flair.Miss, MatClass.Matte, 0f);
            var (rc, fixedWord, cwNotices) = RoleColourOf(key, spec, palette);
            notices.AddRange(cwNotices.Select(n => $"[held] {spec.Key.Family}: {n}"));
            if (fixedWord is not null)
            {
                // A fixed identity colour (void the opening dark; thread and the furs the `fixed` block): never the item's.
                if (fixedWord == "void") return Make(palette.Void, MatClass.Matte, 0f);
                if (!palette.Fixed.TryGetValue(fixedWord, out var fx)) return Make(palette.Flair.Miss, MatClass.Matte, 0f);
                // H5: a fixed colour has no role of its own, but thread and the furs carry the cloth and fur families, so a
                // finish that binds those families to a slot with a film shares it here, as the shader would draw it on the
                // host (the identity otherwise: today's bytes).
                return Make(ShareOf(key, spec, palette, finish, details) is { IsIdentity: false } fs
                                ? BakeShare(fx.Hex, fs, MetalOf(key, spec, cfg, palette, details, MatClass.Matte)) : fx.Hex,
                            MatClass.Matte, 0f);
            }
            if (rc is null)
            {
                notices.Add($"[held] {spec.Key.Family}: swatch '{key}' is neither a surface word nor a colour role of {MaterialPaletteConfig.FileName}, or its colourway does not colour it; drawn in the MISS magenta (D21)");
                return Make(palette.Flair.Miss, MatClass.Matte, 0f);
            }
            // The role's albedo as the colourway resolved it (its source, value factor, ply steps and ramp: one rule for
            // worn and held, PROPOSAL 3.4), then the HELD value band and, for a villager, the muted transform (D20).
            var colour = LookColor.FromHex(rc.Albedo);
            if (palette.ValueBands.TryGetValue(HeldBand, out var band)) colour = colour.ScaleValue(band);
            var baked = colour.ToHex();
            if (spec.Key.Muted) baked = RoleTints.Mute(baked, muted);
            if (!Enum.TryParse<MatClass>(rc.Mat, ignoreCase: true, out var mc)) mc = MatClass.Matte;
            // H5: the held share of the item's finish, baked on the colour the vertex carries, after the band and the mute,
            // because that is the colour the detail shader's terms act on (the share is the identity unless the item's
            // LookFinish gives this role a slot with a lift or a film, so every item without one keeps today's bytes).
            if (ShareOf(key, spec, palette, finish, details) is { IsIdentity: false } share)
                baked = BakeShare(baked, share, MetalOf(key, spec, cfg, palette, details, mc));
            return Make(baked, mc, 0f);
        }

        /// <summary>H5: the METALLIC the detail shader multiplies a slot's lift by on this key's surface: CUSTOM1.a as the
        /// post-pass writes it (<see cref="FinishRow.For(string, int, GearDetailsConfig, string?)"/> of the role's material
        /// class and family at the drawn tier, quantized to its byte, <see cref="ChannelPart"/>'s own reading), so the bake
        /// and the shader multiply by the same number; a bare recipe with no detail library takes the shading class's
        /// metal, which is what its mesher bakes there.</summary>
        private static float MetalOf(string key, HeldSpec spec, BodyConfig cfg, MaterialPaletteConfig palette, GearDetailsConfig? details, MatClass mc)
        {
            if (details is not null && HeldBuilder.MaterialOfRole(key, spec, palette) is { } mat && palette.Materials.TryGetValue(mat, out var m)
                && details.Finish.ContainsKey(m.Mat))
            {
                var family = details.ByMaterial.TryGetValue(mat, out var f) && f.Length > 0 ? f : null;
                var (_, _, mt) = FinishRow.For(m.Mat, DrawnTier(spec.Key), details, family);
                return BodyMesher.Unorm8(mt) / 255f;
            }
            cfg.Shading.Materials.TryGetValue(mc, out var mp);
            return mp?.Metal ?? 0f;
        }

        // ---- families, field records, finish -------------------------------------------------------------------------

        /// <summary>The surface family of a base part (CUSTOM3.g; byMaterial of the material its role takes), "" for a
        /// fixed-colour role.</summary>
        public string FamilyOf(int partIndex) => FamilyOfRole(Defs[partIndex].Swatch);

        public string FamilyOfModule(string moduleId) => _moduleRole.TryGetValue(moduleId, out var r) ? FamilyOfRole(r) : "";

        private string FamilyOfRole(string role) => FamilyOfKey(role, Spec, Palette, Details);

        /// <summary>The full-chart field record of a base part's surface (InkRegions.FieldEverywhere; note N16): its family's
        /// surface ladder at the drawn tier (Q3), at the pattern's period by the tier's density law, ink.dark; null for a
        /// <c>plain</c> surface (nothing to draw) or a fixed-colour role.</summary>
        public InkRegion? FieldOf(int partIndex, GearDetailsConfig details, int tier)
        {
            var row = PatternOf(FamilyOf(partIndex), details, tier);
            if (row is null || row.Id == GearGrammar.FieldPatterns[0]) return null;
            return InkRegions.FieldEverywhere(row.Id, GearGrammar.InkRoles[0], (float)TierQuality.Pitch(row.Period, tier, details), (float)row.Contrast);
        }

        private static PatternRow? PatternOf(string family, GearDetailsConfig details, int tier)
        {
            if (family.Length == 0 || !details.Surfaces.TryGetValue(family, out var ladder) || ladder.Count < tier) return null;
            return details.Patterns.TryGetValue(ladder[tier - 1], out var row) ? row : null;
        }

        /// <summary>The chart part of a base part, from its LOD0 axis trace (spec 5.12.3): its length, its mean
        /// circumference and its field pattern's base period. One scale per part at every level (JF's rule), so an INK
        /// record bounded here lands at the same place at V and LOD0.</summary>
        public Dictionary<int, SurfaceChart.ChartPart> ChartScales(float[] cells, BodyConfig cfg, ParallelOptions? par,
                                                                   GearDetailsConfig details, int tier)
        {
            if (_charts is not null) return _charts;
            var recipe = Recipe(Defs, cells, null, null, details);
            var arrays = BodyMesher.Build(recipe, cfg, 0, par, out var rep);
            var side = new SurfaceChart.MeshSide(rep.PartLocal, rep.VertexPart, rep.VertexSecond, rep.VertexD1, rep.VertexD2, rep.MassVertexCount);
            (arrays, side) = TipSections(recipe, arrays, side);
            var used = Enumerable.Range(0, Defs.Length).Where(i => side.VertexPart.Contains(i)).ToArray();
            var traces = SurfaceChart.AxisTraces(arrays, side, used);
            var result = new Dictionary<int, SurfaceChart.ChartPart>();
            foreach (var i in used)
            {
                var row = PatternOf(FamilyOf(i), details, tier);
                var period = row is { Period: > 0 } && row.Id != GearGrammar.FieldPatterns[0] ? TierQuality.Pitch(row.Period, tier, details) : 0;
                var d = Defs[i];
                result[i] = new SurfaceChart.ChartPart(i, Parts[i].Id, InstanceOf(Parts[i]), traces[i].Length, traces[i].MeanCircumference, period,
                                                       d.Kind is PartKind.Blob or PartKind.Slab);
            }
            _charts = result;
            return result;
        }

        private Dictionary<int, SurfaceChart.ChartPart>? _charts;

        /// <summary>A module part's chart, from its own trace at the level (it has no LOD0 scale when V-only).</summary>
        public SurfaceChart.ChartPart ModuleChart(int pi, BodyRecipe recipe, SurfaceChart.AxisTrace trace)
        {
            var d = recipe.Parts[pi];
            var host = _moduleHost.TryGetValue(d.Id, out var h) ? InstanceOf(Parts[h]) : "";
            return new SurfaceChart.ChartPart(pi, d.Id, host, trace.Length, trace.MeanCircumference, 0, d.Kind is PartKind.Blob or PartKind.Slab);
        }

        public static string InstanceOf(HeldPart p) => HeldGrammar.KindInstanceId(p.Slot, p.Kind, p.Rung);

        /// <summary>One part's channel facts (<see cref="HeldChannelPart"/>): its role, family, finish and records.</summary>
        public HeldChannelPart ChannelPart(int pi, BodyRecipe recipe, SurfaceChart.ChartPart chart, IReadOnlyList<int> records,
                                           IReadOnlyList<SurfaceChart.EdgeLine> edges, GearDetailsConfig details, int tier,
                                           List<string> notices, int lite = 0)
        {
            var d = recipe.Parts[pi];
            var role = d.Swatch;
            var family = pi < Defs.Length ? FamilyOf(pi) : FamilyOfModule(d.Id);
            (byte, byte, byte)? finish = null;
            if (MaterialOfRole(role) is { } mat && Palette.Materials.TryGetValue(mat, out var m))
            {
                if (details.Finish.ContainsKey(m.Mat))
                {
                    var (r, s, mt) = FinishRow.For(m.Mat, tier, details, family.Length > 0 ? family : null);
                    if (lite > 0 && PatternOf(family, details, tier) is { } row && row.Id != GearGrammar.FieldPatterns[0])
                        r = DetailAtlas.ToksvigRoughness(r, DetailAtlas.TailOf(row, AtlasLayers.Value).SlopeVariance);
                    finish = (BodyMesher.Unorm8(r), BodyMesher.Unorm8(s), BodyMesher.Unorm8(mt));
                }
                else notices.Add($"[held] {Spec.Key.Family}: shading class '{m.Mat}' of '{mat}' has no finish row; its surface keeps the meshed finish (D21)");
            }
            var hum = Spec.Anchors.Hum is not null && pi < Parts.Count && Parts[pi].Id == Spec.Anchors.HumPart;
            return new HeldChannelPart(chart, role, family, finish, records, edges, hum) { Glint = GlintOf(role, Spec, Palette) };
        }

        /// <summary>The detail atlas (the lite levels read a pattern's tail): the process's one copy (DetailAtlas.Current).</summary>
        private static readonly Lazy<byte[][]> AtlasLayers = new(() => DetailAtlas.Current, LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>LOD1 and LOD2's field-pattern tail in COLOR.a (API.md B4, as LookAssembler bakes a tiered piece's): the
        /// tail's occlusion by min, rescaled to the lite path's albedo-multiplied AO, so the LOD0-LOD1 swap changes nothing
        /// visible.</summary>
        public BodyArrays TailBake(BodyArrays a, SurfaceChart.MeshSide side, IReadOnlyDictionary<int, HeldChannelPart> parts, BodyConfig cfg)
        {
            var details = Details;
            var tier = DrawnTier(Spec.Key);
            var col = (Color[])a.Colors.Clone();
            var k = cfg.Mesher.Ao.Strength;
            var aoOf = new Dictionary<int, float>();
            foreach (var (pi, p) in parts)
            {
                var row = details is null ? null : PatternOf(p.Family, details, tier);
                if (row is null || row.Id == GearGrammar.FieldPatterns[0] || p.Finish is null) continue;
                var tail = DetailAtlas.TailOf(row, AtlasLayers.Value);
                aoOf[pi] = k > 0f ? Math.Clamp(1f - (1f - tail.Occlusion) / k, 0f, 1f) : 1f;
            }
            for (var v = 0; v < col.Length; v++)
                if (aoOf.TryGetValue(side.VertexPart[v], out var ao) && ao < col[v].A)
                    col[v] = new Color(col[v].R, col[v].G, col[v].B, ao);
            return new BodyArrays
            {
                Positions = a.Positions, Normals = a.Normals, Colors = col, Custom0 = a.Custom0, Custom1 = a.Custom1, Bones = a.Bones,
                Weights = a.Weights, IndicesCcw = a.IndicesCcw, FlameIndicesCcw = a.FlameIndicesCcw, Version = a.Version,
                Stats = a.Stats, Rest = a.Rest,
            };
        }

        // ---- the tip section ("tipSec") --------------------------------------------------------------------------------

        /// <summary>The run before s0 over which the section blends into the tip section, as a fraction of the loft (a
        /// grind does not start on a line: it runs in).</summary>
        public const float TipBlend = 0.04f;

        /// <summary>
        /// The tip section (WE1-fix's <c>"tipSec": [s0, superN]</c>): every vertex of a loft that carries one, at or past
        /// s0 - <see cref="TipBlend"/>, is moved onto the section of the blended exponent at the same s and the same
        /// eccentric angle (the loft's own section frame and half-axes, LoftShape.SectionAt), and its normal recomputed
        /// from its triangles. The part stays one part with one chart; the mesher's grid is kept, so the bytes are a
        /// function of the recipe.
        /// </summary>
        public (BodyArrays, SurfaceChart.MeshSide) TipSections(BodyRecipe recipe, BodyArrays a, SurfaceChart.MeshSide side)
        {
            if (TipSec.All(t => t is null)) return (a, side);
            var pos = (Vector3[])a.Positions.Clone();
            var touched = new bool[pos.Length];
            var bones = new Dictionary<string, BodyGeometry.BoneSpline>(StringComparer.Ordinal);
            for (var i = 0; i < TipSec.Length; i++)
            {
                if (TipSec[i] is not { } tip || recipe.Parts[i] is not LoftDef loft) continue;
                var shape = (BodyGeometry.LoftShape)BodyGeometry.Bake(loft, bones, 0f, true);
                var e0 = 2f / (loft.SuperN > 0 ? loft.SuperN : 2f);
                var e1 = 2f / tip.SuperN;
                for (var v = 0; v < pos.Length; v++)
                {
                    if (side.VertexPart[v] != i) continue;
                    var s = SurfaceChart.AxisParam(side.PartLocal[v]);
                    var w = SmoothStep(tip.S0 - TipBlend, tip.S0, (float)s);
                    if (w <= 0f) continue;
                    // The vertex in its section's own frame: along the axis (a cap ring stands past its end station), and
                    // across it as a scale rho of the section times the eccentric angle (cos, sin): rho is 1 on the side
                    // wall and a cap ring's shrink below it, so the cap keeps its taper on the new section.
                    var sec = shape.SectionAt((float)s);
                    var d = pos[v] - sec.Center;
                    var along = d.Dot(sec.Frame.T);
                    var ly = sec.A > 0 ? d.Dot(sec.Frame.N) / sec.A : 0f;
                    var lz = sec.B > 0 ? d.Dot(sec.Frame.B) / sec.B : 0f;
                    var rho = MathF.Pow(MathF.Pow(MathF.Abs(ly), 2f / e0) + MathF.Pow(MathF.Abs(lz), 2f / e0), e0 / 2f);
                    if (!(rho > 1e-6f)) continue;   // a pole
                    var c = SPowInv(ly / rho, e0);
                    var sn = SPowInv(lz / rho, e0);
                    var len = MathF.Sqrt(c * c + sn * sn);
                    if (len > 0f) { c /= len; sn /= len; }
                    var e = e0 + (e1 - e0) * w;
                    pos[v] = sec.Center + sec.Frame.T * along + sec.Frame.N * (rho * sec.A * SPow(c, e)) + sec.Frame.B * (rho * sec.B * SPow(sn, e));
                    touched[v] = true;
                }
            }
            var normals = (Vector3[])a.Normals.Clone();
            Renormal(pos, a.IndicesCcw, touched, normals);
            return (With(a, pos, normals), side);
        }

        private static float SmoothStep(float a, float b, float x)
        {
            if (b <= a) return x >= b ? 1f : 0f;
            var t = Math.Clamp((x - a) / (b - a), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        private static float SPow(float v, float e) => MathF.Sign(v) * MathF.Pow(MathF.Abs(v), e);

        /// <summary>The inverse of spow: the cosine (or sine) whose spow is <paramref name="v"/>.</summary>
        private static float SPowInv(float v, float e) => e > 0 ? MathF.Sign(v) * MathF.Pow(MathF.Abs(Math.Clamp(v, -1f, 1f)), 1f / e) : v;

        /// <summary>Area-weighted vertex normals of the touched vertices, from their triangles (in triangle order).</summary>
        private static void Renormal(Vector3[] pos, int[] ix, bool[] touched, Vector3[] normals)
        {
            var sum = new Vector3[pos.Length];
            for (var t = 0; t + 2 < ix.Length; t += 3)
            {
                int a = ix[t], b = ix[t + 1], c = ix[t + 2];
                if (!touched[a] && !touched[b] && !touched[c]) continue;
                var n = (pos[b] - pos[a]).Cross(pos[c] - pos[a]);
                if (touched[a]) sum[a] += n;
                if (touched[b]) sum[b] += n;
                if (touched[c]) sum[c] += n;
            }
            for (var v = 0; v < pos.Length; v++)
                if (touched[v] && sum[v].LengthSquared() > 1e-24f) normals[v] = sum[v].Normalized();
        }

        private static BodyArrays With(BodyArrays a, Vector3[] pos, Vector3[] normals) => new()
        {
            Positions = pos, Normals = normals, Colors = a.Colors, Custom0 = a.Custom0, Custom1 = a.Custom1, Bones = a.Bones,
            Weights = a.Weights, IndicesCcw = a.IndicesCcw, FlameIndicesCcw = a.FlameIndicesCcw, Version = a.Version,
            Stats = a.Stats with { Verts = pos.Length }, Rest = a.Rest,
        };

        // ---- the bevel (w.bevel's crease at V) --------------------------------------------------------------------------

        /// <summary>The bevel cuts the bound w.bevel calls described (BindModules fills it).</summary>
        public readonly List<BevelCut> Cuts = [];

        /// <summary>
        /// The bevel at V (spec 3.9.7.2's edge row, "geometry is the crease plus INK; the outline never changes";
        /// 3.9.11.2): on each cut's host loft, every vertex on its edge's side whose distance across the section from the
        /// edge is under F x w is moved onto the facets - the chords between the section's own points at the edge and at
        /// w, 2w, ... in from it (a facet removes metal, so it lies inside the curve and the edge and every shoulder stay
        /// where they were: the outline is unchanged) - and takes its facet's flat normal, so each facet shades as a plane
        /// and the light breaks at each shoulder within one triangle. A vertex on the edge itself keeps the crease normal
        /// the mesher split there. The section is read where the emitter drew it (LoftShape.SectionAt), at the vertex's
        /// own s, on both flats.
        /// </summary>
        public BodyArrays Bevel(BodyRecipe recipe, BodyArrays a, SurfaceChart.MeshSide side)
        {
            if (Cuts.Count == 0) return a;
            var pos = (Vector3[])a.Positions.Clone();
            var nor = (Vector3[])a.Normals.Clone();
            var bones = new Dictionary<string, BodyGeometry.BoneSpline>(StringComparer.Ordinal);
            foreach (var cut in Cuts)
            {
                if (cut.Part >= recipe.Parts.Length || recipe.Parts[cut.Part] is not LoftDef loft) continue;
                var shape = (BodyGeometry.LoftShape)BodyGeometry.Bake(loft, bones, 0f, true);
                var n = loft.SuperN > 0 ? loft.SuperN : 2f;
                for (var v = 0; v < pos.Length; v++)
                {
                    if (side.VertexPart[v] != cut.Part) continue;
                    var s = (float)SurfaceChart.AxisParam(side.PartLocal[v]);
                    if (s <= 1e-4f || s >= 1f - 1e-4f) continue;
                    var sec = shape.SectionAt(s);
                    var d = pos[v] - sec.Center;
                    var x = d.Dot(sec.Frame.N);
                    var y = d.Dot(sec.Frame.B);
                    var along = d.Dot(sec.Frame.T);
                    if ((y > 0f) != cut.Right) continue;
                    var b = sec.B;
                    var into = b - Math.Abs(y);
                    var band = cut.Facets * cut.Width;
                    if (!(b > 0f) || into > band || into < 0f || band >= b) continue;
                    if (Math.Abs(x) < 1e-7f) continue;   // the edge itself
                    // The facet the vertex lies in, and its two breakpoints on the section (|y| = b - k w).
                    var kIn = Math.Min(cut.Facets, (int)MathF.Floor(into / cut.Width) + 1);
                    var yIn = b - kIn * cut.Width;
                    var yOut = b - (kIn - 1) * cut.Width;
                    float X(float yy) => sec.A * MathF.Pow(MathF.Max(0f, 1f - MathF.Pow(Math.Clamp(yy / b, 0f, 1f), n)), 1f / n);
                    var (x0, x1) = (X(yIn), X(yOut));
                    var f = (Math.Abs(y) - yIn) / (yOut - yIn);
                    var sx = MathF.Sign(x);
                    var nx = sx * (x0 + (x1 - x0) * f);
                    var sy = MathF.Sign(y);
                    pos[v] = sec.Center + sec.Frame.T * along + sec.Frame.N * nx + sec.Frame.B * y;
                    // The facet's outward normal in the section plane: perpendicular to the chord, away from the blade.
                    var dy = yOut - yIn;
                    var dx = x1 - x0;
                    var fn = sec.Frame.N * (sx * dy) + sec.Frame.B * (sy * -dx);
                    if (fn.LengthSquared() > 1e-20f) nor[v] = fn.Normalized();
                }
            }
            return With(a, pos, nor);
        }

        // ---- the section crease (w.crease) ---------------------------------------------------------------------------

        /// <summary>The section angles a crease word splits along (spec 3.9.11.2's crease row): <c>ridge</c> the two flats'
        /// centrelines (theta 0 and 180, the N axis: the blade's thickness), <c>edges</c> its two edges (theta 90 and 270).</summary>
        public static (bool Ridge, bool Edges) CreaseOf(string? word)
            => (word?.Contains("ridge", StringComparison.Ordinal) == true, word?.Contains("edges", StringComparison.Ordinal) == true);

        /// <summary>
        /// The section crease at V (T66; spec 3.9.11.2: "a hard normal break at the ridge from T3, and at the edges at T4"):
        /// on every loft a point kind sharpened (the point law's host, the loft that carries <c>superN</c> from the tier's
        /// row), each vertex on a crease line (its section's theta 0 or 180 for the ridge, 90 or 270 for the edges, within
        /// a micro-tolerance: RingSnap 4 puts a vertex there) is split in two, each copy carrying its own side's normal, so
        /// the light breaks along the line: on an edge the area-weighted normal of its side's triangles, on the ridge its
        /// side's flat (the section chord from the ridge to that side's edge, in the section plane, with the side's
        /// triangles' lean along the axis; the file header says why). Copies are appended (the mesher's vertex order
        /// kept), with their part and part-local copied: the chart sees one part.
        /// </summary>
        public (BodyArrays, SurfaceChart.MeshSide) Crease(BodyRecipe recipe, BodyArrays a, SurfaceChart.MeshSide side, int tier, GearDetailsConfig details)
        {
            var (ridge, edges) = CreaseOf(TierQuality.Word("w.crease", tier, details));
            if (!ridge && !edges) return (a, side);
            var sharpened = SharpenedLofts(recipe);
            if (sharpened.Count == 0) return (a, side);
            var n = a.Positions.Length;
            var ix = (int[])a.IndicesCcw.Clone();
            var incident = new List<(int Tri, int Slot)>[n];
            for (var v = 0; v < n; v++) incident[v] = [];
            for (var t = 0; t + 2 < ix.Length; t += 3)
                for (var k = 0; k < 3; k++) incident[ix[t + k]].Add((t, k));
            var pos = a.Positions.ToList();
            var nor = a.Normals.ToList();
            var parts = side.VertexPart.ToList();
            var second = side.VertexSecond.ToList();
            var d1 = side.VertexD1.ToList();
            var d2 = side.VertexD2.ToList();
            var locals = side.PartLocal.ToList();
            var map = new List<int>();   // copy -> source vertex
            const float Tol = 1e-4f;
            var bones = new Dictionary<string, BodyGeometry.BoneSpline>(StringComparer.Ordinal);
            var shapes = sharpened.Where(i => recipe.Parts[i] is LoftDef)
                                  .ToDictionary(i => i, i => (BodyGeometry.LoftShape)BodyGeometry.Bake((LoftDef)recipe.Parts[i], bones, 0f, true));
            for (var v = 0; v < n; v++)
            {
                if (!sharpened.Contains(side.VertexPart[v])) continue;
                var l = side.PartLocal[v];
                var s = SurfaceChart.AxisParam(l);
                if (s <= 1e-4 || s >= 1 - 1e-4) continue;   // the poles and the caps carry no section line
                // Which axis the vertex lies on: the ridge line has local z 0 (theta 0 or 180), an edge local y 0.
                int axis;
                if (ridge && MathF.Abs(l.L.Z) < Tol && MathF.Abs(l.L.Y) > 0.5f) axis = 2;
                else if (edges && MathF.Abs(l.L.Y) < Tol && MathF.Abs(l.L.Z) > 0.5f) axis = 1;
                else continue;
                // Partition the vertex's triangles by the side of the line their centroid lies on (the other local axis).
                var plus = new List<(int, int)>();
                var minus = new List<(int, int)>();
                foreach (var (t, slot) in incident[v])
                {
                    var c = Vector3.Zero;
                    for (var q = 0; q < 3; q++) c += locals[ix[t + q]].L;
                    if ((axis == 2 ? c.Z : c.Y) >= 0f) plus.Add((t, slot));
                    else minus.Add((t, slot));
                }
                if (plus.Count == 0 || minus.Count == 0) continue;
                Vector3 Face(List<(int Tri, int Slot)> list)
                {
                    var sum = Vector3.Zero;
                    foreach (var (t, _) in list) sum += (pos[ix[t + 1]] - pos[ix[t]]).Cross(pos[ix[t + 2]] - pos[ix[t]]);
                    return sum.LengthSquared() > 1e-24f ? sum.Normalized() : nor[v];
                }
                var np = Face(plus);
                var nm = Face(minus);
                if (axis == 2 && shapes.TryGetValue(side.VertexPart[v], out var loft))
                {
                    // The ridge: each side's flat. In the section plane the chord from the ridge (sigma a along N) to the
                    // side's edge (+-b along B) has the outward normal N sigma b +- B a; the side's own lean along the
                    // axis (its faces' T component: the distal taper, the point) is kept.
                    var sec = loft.SectionAt((float)s);
                    var sigma = l.L.Y >= 0f ? 1f : -1f;
                    Vector3 Flat(Vector3 face, float side)
                    {
                        var chord = (sec.Frame.N * (sigma * sec.B) + sec.Frame.B * (side * sec.A)).Normalized();
                        var lean = Math.Clamp(face.Dot(sec.Frame.T), -1f, 1f);
                        return (chord * MathF.Sqrt(1f - lean * lean) + sec.Frame.T * lean).Normalized();
                    }
                    np = Flat(np, 1f);
                    nm = Flat(nm, -1f);
                }
                nor[v] = np;
                var copy = pos.Count;
                pos.Add(pos[v]); nor.Add(nm); parts.Add(parts[v]); second.Add(second[v]); d1.Add(d1[v]); d2.Add(d2[v]); locals.Add(locals[v]);
                map.Add(v);
                foreach (var (t, slot) in minus) ix[t + slot] = copy;
            }
            if (map.Count == 0) return (a, side);
            T[] Grow<T>(T[] src, int per)
            {
                if (src.Length == 0) return src;
                var r = new T[pos.Count * per];
                Array.Copy(src, r, n * per);
                for (var i = 0; i < map.Count; i++) Array.Copy(src, map[i] * per, r, (n + i) * per, per);
                return r;
            }
            var arr = new BodyArrays
            {
                Positions = pos.ToArray(), Normals = nor.ToArray(), Colors = Grow(a.Colors, 1), Custom0 = Grow(a.Custom0, 4),
                Custom1 = Grow(a.Custom1, 4), Bones = Grow(a.Bones, 4), Weights = Grow(a.Weights, 4), IndicesCcw = ix,
                FlameIndicesCcw = a.FlameIndicesCcw, Version = a.Version, Stats = a.Stats with { Verts = pos.Count }, Rest = a.Rest,
            };
            return (arr, new SurfaceChart.MeshSide(locals, parts.ToArray(), second.ToArray(), d1.ToArray(), d2.ToArray(), side.MassVertexCount));
        }

        /// <summary>
        /// The lofts the section crease runs on (spec 3.9.11.2): every loft a point kind sharpened (the point law's host:
        /// the first loft of the kind instance that publishes each point kind's consumed anchor) AND, from H4 ("creases and
        /// facets on any loft with a declared edge", PLAN 2.4), the first loft of every kind instance whose row DECLARES a
        /// blade edge (<c>edge.blade.*</c>, review-2 note N8): an axe's bit, a spear's head, a sickle's blade have an
        /// edge the light should break along at T3 and T4 whether or not a point kind rewrote their stations. Read from the
        /// chassis rows, never from a slot name. The point kinds are read from the composition's slots
        /// (<see cref="HeldSpec.Slots"/>), not from its parts: a point kind places NO part (it rewrites its host's
        /// stations), so a search of the parts never meets one (WE2a, measured: the ridge crease never ran until this read
        /// the slots). On the shipped sword the two sets are one loft (the blank both declares the blade edges and hosts
        /// the point), so its bytes are unchanged.
        /// </summary>
        public HashSet<int> SharpenedLofts(BodyRecipe recipe)
        {
            var result = new HashSet<int>();
            var parts = Weapons?.Parts;
            if (parts is null) return result;
            var chassis = parts.ClassOf(Spec.Key.Family)?.Chassis ?? parts.PropOf(Spec.Key.Family)?.Chassis;
            if (chassis is null) return result;
            var rows = Parts.Select(p => parts.KindOf(chassis, HeldGrammar.KindKey(p.Slot, p.Kind))).ToArray();
            // A kind instance that declares a blade edge: its first loft (an instance's parts are contiguous, in mount
            // order, so the first loft met for an instance id is its own first loft).
            var edgePrefix = "edge." + GearGrammar.DeclaredEdgeClasses[0] + ".";
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var j = 0; j < Parts.Count && j < recipe.Parts.Length; j++)
                if (recipe.Parts[j] is LoftDef && rows[j] is { } own && own.Publishes.Any(a => a.StartsWith(edgePrefix, StringComparison.Ordinal))
                    && seen.Add(InstanceOf(Parts[j])))
                    result.Add(j);
            foreach (var slot in Spec.Slots)
            {
                if (slot.Kind.Length == 0 || parts.KindOf(chassis, HeldGrammar.KindKey(slot.Slot, slot.Kind)) is not { Point: not null } point) continue;
                for (var j = 0; j < Parts.Count; j++)
                    if (j < recipe.Parts.Length && recipe.Parts[j] is LoftDef && rows[j] is { } host
                        && SelectorParser.Bind(point.Consumes, host.Publishes, out _) is { Count: > 0 })
                    {
                        result.Add(j);
                        break;
                    }
            }
            return result;
        }
    }

    // =================================================================================================================
    // The held anchor field: one per kind instance, derived last from the parsed geometry (D112; RW fix 13)
    // =================================================================================================================

    /// <summary>
    /// The kind instances of one held mesh and the anchor field each publishes (spec 3.9.6, 3.7.3; RW fix 13), with the
    /// seat surface every module seats on (the outermost present surface of the item, and of the piece over it).
    /// Public for the seat test (T63): the overlap graph and the anchors the composer seated each kind on are read back
    /// here from the geometry, so the test measures what was BUILT, never what the data meant to build.
    /// </summary>
    public sealed class HeldGeometry
    {
        /// <summary>One placed kind: its id (<see cref="HeldGrammar.KindInstanceId"/>), slot, kind, rung, layer and row, the
        /// indices of its parts in the mesh, its mount position, the instance it is seated on (null for the root and for a
        /// part with no consumed anchor), and the map from its row's box units into the item frame.</summary>
        public sealed class Instance
        {
            public required string Id { get; init; }
            public required string Slot { get; init; }
            public required string Kind { get; init; }
            public required int Rung { get; init; }
            public required string Layer { get; init; }
            public required HeldKindRow? Row { get; init; }
            public required List<int> Parts { get; init; }
            public required int Mount { get; init; }
            public Instance? Host { get; set; }
            /// <summary>The kind's box frame into the item frame (spec 3.9.12.3's place-and-scale, inverted from the
            /// kind's own placed part), or null where it could not be recovered (one notice).</summary>
            public Func<(double X, double Y, double Z), Vector3>? Map { get; set; }
            /// <summary>The scale of the map along x, y and z (L, T, W of the placed box): what turns a normalised seat
            /// into tiles.</summary>
            public (double L, double T, double W) Scale { get; set; }
        }

        private readonly HeldSpec _spec;
        private readonly Plan _plan;
        private readonly List<string> _notices;
        private readonly BodyGeometry.Shape[] _shapes;
        private readonly BodyGeometry.Shape[] _itemShapes;   // a piece build: the item it covers; an item build: none
        private readonly Aabb[] _boxes, _itemBoxes;
        private readonly int[] _all, _itemAll;
        private readonly Dictionary<string, (List<DetailBuilder.FieldAnchor> Anchors, Dictionary<string, int> PartOf)> _fields = new(StringComparer.Ordinal);

        public IReadOnlyList<Instance> Instances { get; }

        /// <summary>The base parts' baked shapes (tiles), index for index with the plan's parts.</summary>
        public IReadOnlyList<BodyGeometry.Shape> Shapes => _shapes;

        /// <summary>The grid step anchors are sampled at along their lines (tiles): the V cell, the finest level, so a
        /// module placed at V lands where the level's own geometry is.</summary>
        public const float SampleStep = 0.004f;

        /// <summary>How far a later-mounted part must clear a ring, path or edge sample for it to count as exposed
        /// (tiles): half a V cell.</summary>
        public const float BuriedTol = 0.002f;

        internal HeldGeometry(HeldSpec spec, WeaponModelsCatalog weapons, Plan plan, Plan? itemPlan, List<string> notices)
        {
            _spec = spec;
            _plan = plan;
            _notices = notices;
            var bones = new Dictionary<string, BodyGeometry.BoneSpline>(StringComparer.Ordinal);
            _shapes = plan.Defs.Select(d => BodyGeometry.Bake(d, bones, 0f, true)).ToArray();
            _itemShapes = itemPlan is null ? [] : itemPlan.Defs.Select(d => BodyGeometry.Bake(d, bones, 0f, true)).ToArray();
            _boxes = Boxes(_shapes);
            _itemBoxes = Boxes(_itemShapes);
            _all = Enumerable.Range(0, _shapes.Length).ToArray();
            _itemAll = Enumerable.Range(0, _itemShapes.Length).ToArray();
            var parts = weapons.Parts;
            var chassis = parts?.ClassOf(spec.Key.Family)?.Chassis ?? parts?.PropOf(spec.Key.Family)?.Chassis;
            var list = new List<Instance>();
            for (var i = 0; i < plan.Parts.Count; i++)
            {
                var hp = plan.Parts[i];
                var id = Plan.InstanceOf(hp);
                var inst = list.FirstOrDefault(x => x.Id == id);
                if (inst is null)
                {
                    var row = chassis is null ? null : parts!.KindOf(chassis, HeldGrammar.KindKey(hp.Slot, hp.Kind));
                    inst = new Instance { Id = id, Slot = hp.Slot, Kind = hp.Kind, Rung = hp.Rung, Layer = hp.Layer, Row = row, Parts = [], Mount = list.Count };
                    list.Add(inst);
                }
                inst.Parts.Add(i);
            }
            // The overlap graph (spec 3.9.6): a kind is seated on the earlier kind that publishes the anchor it consumes.
            foreach (var inst in list)
            {
                if (inst.Row is not { } row || row.Over is not null) continue;
                inst.Host = list.Where(x => x.Mount < inst.Mount && x.Row is not null)
                                .FirstOrDefault(x => SelectorParser.Bind(row.Consumes, x.Row!.Publishes, out _) is { Count: > 0 });
            }
            foreach (var inst in list)
            {
                if (inst.Row is { Over: { } over } orow)
                {
                    inst.Host = list.FirstOrDefault(x => x.Mount < inst.Mount && x.Row is not null
                                                         && SelectorParser.Bind(orow.Consumes, x.Row.Publishes, out _) is { Count: > 0 });
                    continue;
                }
                FitMap(inst);
            }
            Instances = list;
        }

        // ---- the inverse place-and-scale (spec 3.9.12.3) ---------------------------------------------------------

        /// <summary>
        /// Recovers the composer's map of one kind into the item frame from the kind's first FITTABLE part (spec
        /// 3.9.12.3: a centre scales by (L, T, W), half sizes by the slot axis each local axis lies closest to, a
        /// centreline isotropically by L and a profile's a by T and b by W; then the seat translation). The placed parts
        /// follow their source parts in row order, each followed by its echo copies and its mirror; a part whose numbers
        /// cannot give all three scales (a rotated half, a facet's scalar radius) is skipped for the next. The result is
        /// checked against every centre and centreline of the kind; a disagreement past 1e-5 tiles is one notice.
        /// </summary>
        private void FitMap(Instance inst)
        {
            if (inst.Row is not { } row || row.Parts.Count == 0) return;
            var placedIndex = 0;
            (double L, double T, double W, Vector3 Off)? fit = null;
            for (var k = 0; k < row.Parts.Count && fit is null; k++)
            {
                var src = row.Parts[k];
                if (placedIndex >= inst.Parts.Count) break;
                var placed = _plan.Parts[inst.Parts[placedIndex]].Part;
                fit = FitOne(src, placed);
                placedIndex += CopiesOf(row, src);
            }
            if (fit is not { } f)
            {
                _notices.Add($"[held] {_spec.Key.Family}: kind {inst.Id}'s box frame could not be recovered from its parts; its POINT, RING and FACE anchors are not published (D21)");
                return;
            }
            inst.Scale = (f.L, f.T, f.W);
            inst.Map = n => new Vector3((float)(n.X * f.L + f.Off.X), (float)(n.Y * f.T + f.Off.Y), (float)(n.Z * f.W + f.Off.Z));
            // The check: every source centre and centreline maps onto its placed copy.
            placedIndex = 0;
            foreach (var src in row.Parts)
            {
                if (placedIndex >= inst.Parts.Count) break;
                var placed = _plan.Parts[inst.Parts[placedIndex]].Part;
                if (Num3(src["center"]) is { } c && Num3(placed["center"]) is { } pc && !(src["center"] as JsonArray)!.Any(x => x is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String))
                {
                    var m = inst.Map((c.X, c.Y, c.Z));
                    if ((m - pc).Length() > 1e-5f)
                        _notices.Add($"[held] {_spec.Key.Family}: kind {inst.Id}'s recovered box frame misplaces a part by {(m - pc).Length():0.000000} tiles (the inverse of spec 3.9.12.3 disagrees with the composer)");
                }
                placedIndex += CopiesOf(row, src);
            }
        }

        /// <summary>How many placed parts one source part becomes: itself, its echo copies, and its mirror when the kind
        /// mirrors in z and the part is off the mirror plane (the composer's order, HeldGrammar's Place).</summary>
        private static int CopiesOf(HeldKindRow row, JsonObject src)
        {
            var n = 1;
            if (row.Echo is { } echo && echo["parts"] is JsonArray ep && ep.Any(x => (string?)x == (string?)src["id"]))
                n += (int)echo["count"]!.GetValue<double>() - 1;
            if (row.Mirror == "z")
            {
                var onPlane = src["ctrl"] is JsonArray ctrl
                    ? ctrl.All(c => Num3(c) is { } v && Math.Abs(v.Z) < 1e-12)
                    : Num3(src["center"]) is not { } cc || Math.Abs(cc.Z) < 1e-12;
                if (!onPlane) n++;
            }
            return n;
        }

        /// <summary>One source part against its placed copy: the scales and the offset, or null when this part cannot give
        /// all three (rotated, scalar-sized, or carrying a style token where a number is read).</summary>
        private static (double L, double T, double W, Vector3 Off)? FitOne(JsonObject src, JsonObject placed)
        {
            var kind = (string?)src["kind"];
            if (kind == "loft" && src["ctrl"] is JsonArray sc && placed["ctrl"] is JsonArray pcl && sc.Count >= 2 && pcl.Count == sc.Count
                && src["prof"] is JsonArray sp && placed["prof"] is JsonArray pp && sp.Count > 0 && pp.Count > 0)
            {
                var c0 = Num3(sc[0]); var c1 = Num3(sc[^1]);
                var p0 = Num3(pcl[0]); var p1 = Num3(pcl[^1]);
                if (c0 is null || c1 is null || p0 is null || p1 is null) return null;
                var chord = (c1.Value - c0.Value).Length();
                if (!(chord > 1e-9)) return null;
                var l = (p1.Value - p0.Value).Length() / chord;
                var a0 = Num(sp[0]?[1]); var b0 = Num(sp[0]?[2]);
                var pa = Num(pp[0]?[1]); var pb = Num(pp[0]?[2]);
                if (a0 is not > 0 || b0 is not > 0 || pa is null || pb is null) return null;
                var t = pa.Value / a0.Value;
                var w = pb.Value / b0.Value;
                var off = p0.Value - c0.Value * (float)l;
                return (l, t, w, off);
            }
            if (src["rot"] is JsonArray rot && rot.Any(x => x is not JsonValue v || v.GetValueKind() != System.Text.Json.JsonValueKind.Number || Math.Abs(v.GetValue<double>()) > 1e-12))
                return null;
            var half = src["half"] is JsonArray ? "half" : src["radii"] is JsonArray ? "radii" : null;
            if (half is null) return null;
            var sh = Num3(src[half]); var ph = Num3(placed[half]);
            var scn = Num3(src["center"]); var pcn = Num3(placed["center"]);
            if (sh is null || ph is null || scn is null || pcn is null) return null;
            if (!(Math.Abs(sh.Value.X) > 1e-12 && Math.Abs(sh.Value.Y) > 1e-12 && Math.Abs(sh.Value.Z) > 1e-12)) return null;
            var f = new Vector3(ph.Value.X / sh.Value.X, ph.Value.Y / sh.Value.Y, ph.Value.Z / sh.Value.Z);
            var o = pcn.Value - new Vector3(scn.Value.X * f.X, scn.Value.Y * f.Y, scn.Value.Z * f.Z);
            return (f.X, f.Y, f.Z, o);
        }

        private static double? Num(JsonNode? n)
            => n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number ? v.GetValue<double>() : null;

        private static Vector3? Num3(JsonNode? n)
        {
            if (n is not JsonArray a || a.Count != 3) return null;
            var x = Num(a[0]); var y = Num(a[1]); var z = Num(a[2]);
            return x is null || y is null || z is null ? null : new Vector3((float)x, (float)y, (float)z);
        }

        // ---- distances -------------------------------------------------------------------------------------------

        /// <summary>
        /// The union's distance at a point (tiles): the minimum over the parts. WHY THE BOX TEST: every anchor, seat and
        /// module march below evaluates this union tens of thousands of times per item, almost always at a point inside
        /// or on the item; once the minimum is at or below zero, a part whose bounds do not contain the point is outside
        /// its own surface there (each baked shape's distance is positive outside its bounds), so it cannot lower the
        /// minimum and is not evaluated. The value returned is the number the full minimum gives.
        /// </summary>
        private static float Union(BodyGeometry.Shape[] shapes, Aabb[] boxes, IEnumerable<int> parts, Vector3 p)
        {
            var d = float.PositiveInfinity;
            foreach (var i in parts)
            {
                if (d <= 0f && !Inside(boxes[i], p)) continue;
                d = Math.Min(d, shapes[i].Distance(p));
            }
            return d;
        }

        private static bool Inside(Aabb b, Vector3 p)
            => p.X >= b.Position.X && p.Y >= b.Position.Y && p.Z >= b.Position.Z && p.X <= b.End.X && p.Y <= b.End.Y && p.Z <= b.End.Z;

        /// <summary>Each shape's bounds grown by <see cref="BoxPad"/>, so the box test above never skips a part whose
        /// surface the point is on.</summary>
        private static Aabb[] Boxes(BodyGeometry.Shape[] shapes)
            => shapes.Select(s => new Aabb(s.Bounds.Position - Vector3.One * BoxPad, s.Bounds.Size + Vector3.One * (2 * BoxPad))).ToArray();

        /// <summary>The bounds' padding (tiles): a fifth of the finest march step.</summary>
        private const float BoxPad = 0.0001f;

        private float DOf(IEnumerable<int> parts, Vector3 p) => Union(_shapes, _boxes, parts, p);

        /// <summary>The outermost present surface of the mesh being built (and of the item a piece covers), tiles.</summary>
        public float ItemDistance(Vector3 p) => Math.Min(DOf(_all, p), Union(_itemShapes, _itemBoxes, _itemAll, p));

        /// <summary>The union of one instance's own parts, tiles.</summary>
        public float OwnDistance(Instance inst, Vector3 p) => DOf(inst.Parts, p);

        /// <summary>The union of every instance mounted after <paramref name="inst"/> (what can bury its anchors), tiles;
        /// +infinity when none has geometry.</summary>
        private float LaterDistance(Instance inst, Vector3 p)
            => DOf(Instances.Where(x => x.Mount > inst.Mount).SelectMany(x => x.Parts), p);

        private static Vector3 Grad(Func<Vector3, float> d, Vector3 p)
        {
            const float h = 2e-5f;
            var g = new Vector3(d(p + new Vector3(h, 0, 0)) - d(p - new Vector3(h, 0, 0)),
                                d(p + new Vector3(0, h, 0)) - d(p - new Vector3(0, h, 0)),
                                d(p + new Vector3(0, 0, h)) - d(p - new Vector3(0, 0, h)));
            return g.LengthSquared() > 1e-24f ? g.Normalized() : new Vector3(0, 1, 0);
        }

        /// <summary>A point moved onto the zero set of <paramref name="d"/> along the field's gradient (Newton, at most 24
        /// steps, to 1e-7 tiles): where a published POINT sits on the surface it names.</summary>
        private static Vector3 Project(Func<Vector3, float> d, Vector3 p)
        {
            for (var k = 0; k < 24; k++)
            {
                var v = d(p);
                if (Math.Abs(v) < 1e-7f) break;
                p -= Grad(d, p) * v;
            }
            return p;
        }

        // ---- T63: a kind's seat on its host, as built --------------------------------------------------------------

        /// <summary>How far each way along the seat line the reading looks for the run where both shapes are inside
        /// (tiles): past any held seat (the deepest, a pommel's 0.2 R, is under 0.01).</summary>
        public const float SeatReach = 0.06f;

        /// <summary>The seat line's sample step (tiles): a tenth of the floor, so the run's length is read to 0.00005.</summary>
        public const float SeatStep = 0.00005f;

        /// <summary>
        /// One kind's seat (<see cref="HeldBuilder.Seats"/> says what is measured and why): the line through the host's
        /// anchor the kind consumed (its position as the composer placed it, the host's row position through the host's
        /// recovered box frame), along the way the kind leaves its host there; the run on it where both the kind's own
        /// parts and the host's are inside, the one nearest the anchor; its length and its deepest point. Null when the
        /// host publishes no position for the anchor (a path or an edge: a binding with no parts, never a seated kind).
        ///
        /// WHICH LINE (request H6-2, review2 N-S2-16 (2), its candidate (b)). The line is read along TWO axes, the host's
        /// (<see cref="AxisAt"/> of the host: its nearest loft's tangent, else the item axis; the reading every seat had
        /// before) and the seated kind's own (AxisAt of the kind), and the longer run that HOLDS (no float, not short) is
        /// the seat; when neither holds, the host's reading is reported, so a real gap reads exactly as it always did. WHY
        /// BOTH: a MIXED kind (a crisp block crossed by one through-loft: H6's quillons and lunate, H9b's riser) has a loft
        /// that runs ACROSS the item. Read along the host's axis, a blank, a ricasso, a scabbard or a limb on such a host
        /// walked the block's face instead of into it and printed a held seat as a float; read along the kind's own axis,
        /// the mixed guard itself, seated on the grip, walks the grip's end face the same way. Neither single axis is the
        /// direction the composer sank the kind along for every pair; one of the two always is (the kind's for a blade on
        /// a guard, the host's for a guard on a grip). Candidate (a), the kind's axis alone, failed HeldSeatTests on
        /// exactly that guard-on-grip pair. A lifted kind holds along neither axis, so the reading stays red on a real gap
        /// (HeldSword1hBuildTests G8b). The reading is a measure only: it moves no mesh, and AxisAt is untouched because
        /// RingAnchor builds rings from it.
        /// </summary>
        internal HeldSeatReading? SeatOf(Instance kind, Instance host, HeldGeometry hostGeo, string mesh, string hostMesh)
        {
            if (kind.Row is not { } row || host.Row is not { } hrow) return null;
            var bound = SelectorParser.Bind(row.Consumes, hrow.Publishes, out _);
            if (bound is not { Count: > 0 } || !hrow.Anchors.TryGetValue(bound[0], out var at) || host.Map is not { } map) return null;
            var p = map(at);
            var declared = SeatTiles(row.Seat, kind.Scale);
            var hostAxis = hostGeo.AxisAt(host, p);
            var hostRead = Along(hostAxis);
            var ownAxis = AxisAt(kind, p);
            // The same line (a loft kind on a loft host, or two slab-only kinds): one reading is the reading.
            if (Math.Abs(ownAxis.Dot(hostAxis)) > 1f - 1e-6f) return hostRead;
            var ownRead = Along(ownAxis);
            static bool Holds(HeldSeatReading r) => !r.Floats && !r.Short;
            return Holds(ownRead) && (!Holds(hostRead) || ownRead.Overlap > hostRead.Overlap) ? ownRead : hostRead;

            HeldSeatReading Along(Vector3 axis)
            {
                float DK(Vector3 q) => OwnDistance(kind, q);
                float DH(Vector3 q) => hostGeo.OwnDistance(host, q);
                // Request H9a-4: the reach the reading samples must cover the row's OWN declared seat, or any row
                // deeper than the floor's 0.06 reads SHORT however far the parts really overlap (the warhammer's head,
                // seated 0.4 of its height at a longer form). Half the floor past the declared depth, so the run's
                // start and end still have a step of slack to find where the overlap actually ends. Every shipped
                // seat is under 0.06, so max(...) picks the floor for all of them and this reading is unchanged.
                var reach = Math.Max(SeatReach, declared + SeatReach / 2f);
                var n = (int)Math.Round(2 * reach / SeatStep);
                var best = (Len: 0f, Depth: float.NegativeInfinity, Dist: float.PositiveInfinity);
                var runStart = -1;
                var runDepth = float.NegativeInfinity;
                for (var k = 0; k <= n + 1; k++)
                {
                    var t = -reach + k * SeatStep;
                    var inside = false;
                    var depth = float.NegativeInfinity;
                    if (k <= n)
                    {
                        var q = p + axis * t;
                        var m = Math.Max(DK(q), DH(q));
                        inside = m <= 0f;
                        depth = -m;
                    }
                    if (inside)
                    {
                        if (runStart < 0) { runStart = k; runDepth = depth; }
                        else runDepth = Math.Max(runDepth, depth);
                        continue;
                    }
                    if (runStart >= 0)
                    {
                        // The run [runStart, k - 1]: its length, and its distance from the anchor (0 when it contains it).
                        var t0 = -reach + runStart * SeatStep;
                        var t1 = -reach + (k - 1) * SeatStep;
                        var dist = t0 > 0 ? t0 : t1 < 0 ? -t1 : 0f;
                        if (dist < best.Dist || (dist == best.Dist && t1 - t0 > best.Len)) best = (t1 - t0, runDepth, dist);
                        runStart = -1;
                    }
                }
                var depthRead = float.IsFinite(best.Depth) ? best.Depth : -MathF.Min(Math.Abs(DK(p)), Math.Abs(DH(p)));
                return new HeldSeatReading($"{mesh} {kind.Id}", $"{hostMesh} {host.Id}", bound[0], declared, best.Len, depthRead);
            }
        }

        /// <summary>A row's seat in tiles (spec 3.9.6, HeldGrammar's rule): a number is tiles; R a fraction of the kind's
        /// radius (half of min(T, W) of its placed box), D of its depth (T), L of its length.</summary>
        private static float SeatTiles(HeldGrammar.HeldSeat s, (double L, double T, double W) box) => (float)(s.Unit switch
        {
            null => s.Value,
            "R" => s.Value * Math.Min(box.T, box.W) / 2,
            "D" => s.Value * box.T,
            _ => s.Value * box.L,
        });

        // ---- the seat surface ------------------------------------------------------------------------------------

        private sealed class Seat(HeldGeometry g) : DetailBuilder.ISeatSurface
        {
            public float Distance(Vector3 p) => g.ItemDistance(p);
            public Vector3 Normal(Vector3 p) => Grad(g.ItemDistance, p);
        }

        /// <summary>
        /// The placed host DetailBuilder needs for one kind instance (spec 3.9.6): its id, its kind word, its family and
        /// shading class (the material its surface role takes), the held size block, the drawn tier, whether it is a
        /// player's (C6), its anchor field, the item's outermost surface as its seat, no keep-outs, one joint for every part
        /// (a held item rides one), and its parts' charts (one scale per part at every level).
        /// </summary>
        internal DetailBuilder.PlacedForm PlacedFormOf(Instance inst, GearDetailsConfig details, MaterialPaletteConfig palette,
                                                       IReadOnlyDictionary<int, SurfaceChart.ChartPart> charts, int tier)
        {
            var role = _plan.Defs[inst.Parts[0]].Swatch;
            var mat = _plan.MaterialOfRole(role);
            var family = mat is not null && details.ByMaterial.TryGetValue(mat, out var f) ? f : "";
            var shading = mat is not null && palette.Materials.TryGetValue(mat, out var m) ? m.Mat : "matte";
            var field = new DetailBuilder.Field(inst.Id, FieldOf(inst).Anchors);
            return new DetailBuilder.PlacedForm(inst.Id, inst.Kind, "", 0, family, shading, GearGrammar.SizeBlock.Held, tier,
                                                !_spec.Key.Muted, 1f, field, new Seat(this), [])
            {
                Rides = [new DetailBuilder.RideSpan("*", 1f, BodyRules.RootJoint)],
                Charts = inst.Parts.Where(charts.ContainsKey).Select(i => new DetailBuilder.PartChart(
                    _plan.Parts[i].Id, (float)charts[i].Length, (float)SurfaceChart.WrapOf(charts[i]), 1f)).ToList(),
            };
        }

        /// <summary>
        /// The field a kind's calls bind, with every PATH cleared of the fittings the same calls put on its RINGs (WE2a,
        /// LOOKED at: a T2 ferrule and a T4 Turk's head sat half inside the wrap, which ran under them to the guard and the
        /// pommel, so each read as a broken ring with strands spilling past it). A ferrule binds the END of a binding, so a
        /// path whose end lies within a fitting's reach of a bound ring now ends on the ring's far side, clear of the
        /// fitting by its width (<see cref="RingMargin"/> each side of the ring, the width the ring was moved in for): the
        /// wrap runs between its ferrules and each ferrule caps it. A ring no call binds clears nothing (a T1 grip's wrap
        /// runs from the guard to the pommel), and no other anchor kind moves.
        /// </summary>
        internal DetailBuilder.Field ClearOfFittings(DetailBuilder.Field field, IReadOnlyList<DetailCall> calls)
        {
            var names = field.Anchors.Select(DetailBuilder.FullName).ToArray();
            var bound = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in calls)
                if (SelectorParser.Bind(c.Selector, names, out _) is { } hit) foreach (var h in hit) bound.Add(h);
            var rings = field.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Ring && bound.Contains(DetailBuilder.FullName(a)) && a.Samples.Count > 0)
                             .Select(a => a.Samples.Aggregate(Vector3.Zero, (acc, x) => acc + x.P) / a.Samples.Count).ToArray();
            if (rings.Length == 0) return field;
            var anchors = new List<DetailBuilder.FieldAnchor>(field.Anchors.Count);
            foreach (var a in field.Anchors)
            {
                if (a.Kind != GearGrammar.AnchorKind.Path || a.Samples.Count < 2) { anchors.Add(a); continue; }
                var total = a.Samples[^1].Arc;
                var (lo, hi) = (0f, total);
                foreach (var c in rings)
                {
                    var at = ArcOn(a, c);
                    if (at <= FittingReach) lo = Math.Max(lo, at + 2 * RingMargin);
                    else if (total - at <= FittingReach) hi = Math.Min(hi, at - 2 * RingMargin);
                }
                anchors.Add(lo <= 0f && hi >= total ? a : Cut(a, lo, hi) ?? a);
            }
            return field with { Anchors = anchors };
        }

        /// <summary>How near a path's end a bound ring must lie for its fitting to cap the path (tiles): the ring was moved
        /// in at most a few margins from a burying part, so three margins.</summary>
        public const float FittingReach = 3 * RingMargin;

        /// <summary>The base part an anchor's samples lie on (the first sample's), or -1.</summary>
        internal int PartOfAnchor(Instance inst, string fullName)
            => FieldOf(inst).PartOf.TryGetValue(fullName, out var p) ? p : inst.Parts.Count > 0 ? inst.Parts[0] : -1;

        /// <summary>The declared held edges lying on one base part (spec 5.14.1 step 3: the distance is to the part's OWN
        /// edge.blade.L/R; at most <see cref="SurfaceChart.MaxEdgesPerAsset"/>), as the chart's edge polylines.</summary>
        internal IReadOnlyList<SurfaceChart.EdgeLine> EdgesOfPart(int pi, BodyRecipe recipe)
        {
            if (pi >= _plan.Defs.Length) return [];
            var name = _plan.Parts[pi].Id;
            var inst = Instances.FirstOrDefault(x => x.Parts.Contains(pi));
            if (inst is null) return [];
            var list = new List<SurfaceChart.EdgeLine>();
            foreach (var a in FieldOf(inst).Anchors)
                if (a.Kind == GearGrammar.AnchorKind.Edge && a.Samples.Count > 1 && a.Samples[0].Part == name
                    && a.EdgeClass is { } cls && GearGrammar.IndexOf(GearGrammar.DeclaredEdgeClasses, cls) >= 0)
                    list.Add(new SurfaceChart.EdgeLine(DetailBuilder.FullName(a), cls, a.Samples.Select(s => s.P).ToList()));
            return list.Take(SurfaceChart.MaxEdgesPerAsset).ToList();
        }

        // ---- the field of one instance ---------------------------------------------------------------------------

        /// <summary>The anchor field of one kind instance, derived once (cached) in the row's published order.</summary>
        public IReadOnlyList<DetailBuilder.FieldAnchor> AnchorsOf(Instance inst) => FieldOf(inst).Anchors;

        private (List<DetailBuilder.FieldAnchor> Anchors, Dictionary<string, int> PartOf) FieldOf(Instance inst)
        {
            if (_fields.TryGetValue(inst.Id, out var cached)) return cached;
            var anchors = new List<DetailBuilder.FieldAnchor>();
            var partOf = new Dictionary<string, int>(StringComparer.Ordinal);
            void Add(DetailBuilder.FieldAnchor? a)
            {
                if (a is null || a.Samples.Count == 0) return;
                anchors.Add(a);
                partOf[DetailBuilder.FullName(a)] = _plan.IndexOfPart(a.Samples[0].Part);
            }
            if (inst.Row is { } row)
                foreach (var name in row.Publishes)
                {
                    var dot = name.IndexOf('.');
                    var kind = dot > 0 ? GearGrammar.AnchorOf(name[..dot]) : null;
                    var rest = dot > 0 ? name[(dot + 1)..] : name;
                    switch (kind)
                    {
                        case GearGrammar.AnchorKind.Point: Add(PointAnchor(inst, row, name, rest)); break;
                        case GearGrammar.AnchorKind.Ring: Add(RingAnchor(inst, row, name, rest)); break;
                        case GearGrammar.AnchorKind.Path: Add(LineAnchor(inst, GearGrammar.AnchorKind.Path, rest, 0f, null, forward: true)); break;
                        case GearGrammar.AnchorKind.Face: Add(FaceAnchor(inst, row, name, rest)); break;
                        case GearGrammar.AnchorKind.Edge:
                            foreach (var e in EdgeAnchors(inst, rest)) Add(e);
                            break;
                        default:
                            _notices.Add($"[held] {_spec.Key.Family}: {inst.Id} publishes '{name}', an anchor kind the held field does not derive (spec 3.9.6); not published");
                            break;
                    }
                }
            // A PATH of a kind that also publishes RINGs runs between them (WE2a, LOOKED at): a ring is where the WHOLE
            // section clears every later part (RingAnchor), a path only its own line, and a grip's top line at theta 0
            // stands clear of a guard 0.028 thick round a 0.034 grip, so path.grip ran on past the guard's face to the
            // grip's end inside the guard, and the wrap wound round it put strands through the guard's flats. A binding
            // wound round a part needs its whole section clear, which is the rings' span.
            var ringsAt = anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Ring && a.Samples.Count > 0)
                                 .Select(a => a.Samples.Aggregate(Vector3.Zero, (acc, x) => acc + x.P) / a.Samples.Count).ToArray();
            if (ringsAt.Length > 0)
                for (var i = 0; i < anchors.Count; i++)
                    if (anchors[i].Kind == GearGrammar.AnchorKind.Path && Between(anchors[i], ringsAt) is { } inside)
                        anchors[i] = inside;
            var result = (anchors, partOf);
            _fields[inst.Id] = result;
            return result;
        }

        /// <summary>A path's arc of a point beside it: the nearest sample's arc plus the offset along the path there.</summary>
        internal static float ArcOn(DetailBuilder.FieldAnchor path, Vector3 c)
        {
            var near = path.Samples.OrderBy(x => (x.P - c).LengthSquared()).First();
            var t = near.T.LengthSquared() > 0 ? near.T.Normalized() : near.T;
            return near.Arc + (c - near.P).Dot(t);
        }

        /// <summary>A path cut to [lo, hi] of its own arc, its new ends interpolated exactly there (the samples are a V cell
        /// apart, and a binding that stopped at the last whole sample would leave up to a cell of bare grip before its
        /// fitting), re-arced from 0; null when nothing would be left.</summary>
        internal static DetailBuilder.FieldAnchor? Cut(DetailBuilder.FieldAnchor path, float lo, float hi)
        {
            var src = path.Samples;
            if (!(hi - lo > 1e-6f) || src.Count < 2) return null;
            DetailBuilder.AnchorSample At(float arc)
            {
                for (var i = 1; i < src.Count; i++)
                    if (arc <= src[i].Arc || i == src.Count - 1)
                    {
                        var seg = src[i].Arc - src[i - 1].Arc;
                        var u = seg > 0 ? Math.Clamp((arc - src[i - 1].Arc) / seg, 0f, 1f) : 0f;
                        var (a, b) = (src[i - 1], src[i]);
                        var n = a.N + (b.N - a.N) * u;
                        var t = a.T + (b.T - a.T) * u;
                        return a with
                        {
                            P = a.P + (b.P - a.P) * u, N = n.LengthSquared() > 0 ? n.Normalized() : a.N,
                            T = t.LengthSquared() > 0 ? t.Normalized() : a.T, S = a.S + (b.S - a.S) * u, Arc = arc,
                        };
                    }
                return src[^1];
            }
            var kept = new List<DetailBuilder.AnchorSample> { At(Math.Max(lo, 0f)) };
            kept.AddRange(src.Where(x => x.Arc > lo + 1e-6f && x.Arc < hi - 1e-6f));
            kept.Add(At(Math.Min(hi, src[^1].Arc)));
            if (kept.Count < 2) return null;
            var arc = 0f;
            var rearced = new List<DetailBuilder.AnchorSample>(kept.Count);
            for (var i = 0; i < kept.Count; i++)
            {
                if (i > 0) arc += (kept[i].P - kept[i - 1].P).Length();
                rearced.Add(kept[i] with { Arc = arc });
            }
            return path with { Samples = rearced };
        }

        /// <summary>A path cut to the span its kind's rings bound: a ring in the path's first half moves its start up to
        /// the ring, one in its second half its end back to it. Null when nothing moves or nothing would be left.</summary>
        private static DetailBuilder.FieldAnchor? Between(DetailBuilder.FieldAnchor path, IReadOnlyList<Vector3> rings)
        {
            if (path.Samples.Count < 2) return null;
            var total = path.Samples[^1].Arc;
            var (lo, hi) = (0f, total);
            foreach (var c in rings)
            {
                var at = ArcOn(path, c);
                if (at < total / 2) lo = Math.Max(lo, at);
                else hi = Math.Min(hi, at);
            }
            return lo <= 0f && hi >= total ? null : Cut(path, lo, hi);
        }

        /// <summary>The nearest part of an instance to a point, and the canonical (s, theta) of the point on it.</summary>
        private (int Part, float S, float Theta) LocalOn(Instance inst, Vector3 p)
        {
            var best = inst.Parts[0];
            var bd = float.PositiveInfinity;
            foreach (var i in inst.Parts)
            {
                var d = Math.Abs(_shapes[i].Distance(p));
                if (d < bd) { bd = d; best = i; }
            }
            var l = _shapes[best].Local(p);
            return (best, (float)SurfaceChart.AxisParam(l), (float)(SurfaceChart.Theta01(l) * 360.0));
        }

        private DetailBuilder.AnchorSample Sample(Instance inst, Vector3 p, Vector3 n, Vector3 t, float arc)
        {
            var (part, s, th) = LocalOn(inst, p);
            return new DetailBuilder.AnchorSample(p, n, t, _plan.Parts[part].Id, s, th, arc);
        }

        /// <summary>The direction a run lies along at a point: perpendicular to the normal, as close to the item axis (+X)
        /// as it can be (a point's own direction, the frame a finial or a setting is drawn in).</summary>
        private static Vector3 Along(Vector3 n, Vector3 hint)
        {
            var t = hint - n * hint.Dot(n);
            if (t.LengthSquared() < 1e-10f) { var y = new Vector3(0, 1, 0); t = y - n * y.Dot(n); }
            return t.Normalized();
        }

        /// <summary>A POINT (spec 3.7.3): its row position mapped into the item frame, projected onto the instance's own
        /// surface; its normal the surface's, its direction the item axis in the surface plane.</summary>
        private DetailBuilder.FieldAnchor? PointAnchor(Instance inst, HeldKindRow row, string name, string rest)
        {
            if (!TryAt(inst, row, name, out var q)) return null;
            float D(Vector3 p) => OwnDistance(inst, p);
            var p = Project(D, q);
            var n = Grad(D, p);
            var t = Along(n, new Vector3(1, 0, 0));
            return new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Point, rest, null, false, 0, [Sample(inst, p, n, t, 0f)]);
        }

        /// <summary>Where a row writes an anchor, in the item frame (the instance's map, or the over law's arc fraction).</summary>
        private bool TryAt(Instance inst, HeldKindRow row, string name, out Vector3 at)
        {
            at = default;
            if (!row.Anchors.TryGetValue(name, out var n))
            {
                _notices.Add($"[held] {_spec.Key.Family}: {inst.Id} publishes '{name}' with no position in its row (HeldKindRow.Anchors); not published");
                return false;
            }
            if (row.Over is not null)
            {
                at = OverLine(inst, n.X);
                return true;
            }
            if (inst.Map is not { } map) return false;
            at = map(n);
            return true;
        }

        /// <summary>The over law's anchor (WE1-fix; HeldGrammar's PlaceOver): an arc fraction of the covering centreline,
        /// the body's control points then the end's far point, read from the placed parts themselves.</summary>
        private Vector3 OverLine(Instance inst, double f)
        {
            var line = new List<Vector3>();
            if (_plan.Parts[inst.Parts[0]].Part["ctrl"] is JsonArray body)
                foreach (var c in body) if (Num3(c) is { } v) line.Add(v);
            if (inst.Parts.Count > 1 && _plan.Parts[inst.Parts[1]].Part["ctrl"] is JsonArray end && end.Count > 1 && Num3(end[^1]) is { } e)
                line.Add(e);
            if (line.Count == 0) return Vector3.Zero;
            var cum = new double[line.Count];
            for (var i = 1; i < line.Count; i++) cum[i] = cum[i - 1] + (line[i] - line[i - 1]).Length();
            var target = f * cum[^1];
            for (var i = 1; i < line.Count; i++)
                if (target <= cum[i] + 1e-12)
                {
                    var u = (float)((target - cum[i - 1]) / Math.Max(1e-12, cum[i] - cum[i - 1]));
                    return line[i - 1] + (line[i] - line[i - 1]) * u;
                }
            return line[^1];
        }

        /// <summary>The axis of an instance at a point: its nearest loft's tangent there, else the item axis.</summary>
        internal Vector3 AxisAt(Instance inst, Vector3 p)
        {
            foreach (var i in inst.Parts.OrderBy(i => Math.Abs(_shapes[i].Distance(p))))
                if (_shapes[i] is BodyGeometry.LoftShape loft)
                    return loft.SectionAt(loft.Local(p).S).Frame.T;
            return new Vector3(1, 0, 0);
        }

        /// <summary>
        /// A RING (spec 3.7.3): the loop round the instance's axis at its row station, on the outermost surface of the
        /// instance and the kind it is seated on (a pommel's peen ring is where the grip enters it), sampled by marching
        /// out from the axis. A station a later-mounted part buries (a grip's top under the guard, its foot inside the
        /// pommel) moves into the instance's own span until every sample clears it by <see cref="BuriedTol"/> plus a
        /// margin, so a ferrule sits where it can be seen.
        /// </summary>
        private DetailBuilder.FieldAnchor? RingAnchor(Instance inst, HeldKindRow row, string name, string rest)
        {
            if (!TryAt(inst, row, name, out var c)) return null;
            var axis = AxisAt(inst, c);
            var chain = inst.Host is { } h && h.Parts.Count > 0 ? inst.Parts.Concat(h.Parts).ToArray() : inst.Parts.ToArray();
            float D(Vector3 p) => DOf(chain, p);
            var reach = Reach(chain);
            var (lo, hi) = Span(inst, axis, c);
            var toward = (lo + hi) / 2 >= 0 ? 1f : -1f;
            var step = 0.0005f;
            List<Vector3>? ring = null;
            for (var k = 0; k * step <= hi - lo + 1e-6f; k++)
            {
                var at = c + axis * (toward * k * step);
                var cand = RingAt(D, at, axis, reach);
                if (cand is null) continue;
                if (cand.All(p => LaterDistance(inst, p) > BuriedTol))
                {
                    // Clear: move one more margin in (the module drawn on the ring has a width), unless at the row station.
                    if (k > 0)
                    {
                        var margin = c + axis * (toward * (k * step + RingMargin));
                        ring = RingAt(D, margin, axis, reach) ?? cand;
                    }
                    else ring = cand;
                    break;
                }
            }
            if (ring is null)
            {
                ring = RingAt(D, c, axis, reach);
                if (ring is null) return null;
                _notices.Add($"[held] {_spec.Key.Family}: {inst.Id}'s {name} is buried by a later part along its whole span; published where its row puts it");
            }
            var samples = new List<DetailBuilder.AnchorSample>(ring.Count);
            var arc = 0f;
            for (var i = 0; i < ring.Count; i++)
            {
                if (i > 0) arc += (ring[i] - ring[i - 1]).Length();
                var n = Grad(D, ring[i]);
                var t = axis.Cross(n);
                t = t.LengthSquared() > 1e-12f ? t.Normalized() : Along(n, new Vector3(0, 0, 1));
                samples.Add(Sample(inst, ring[i], n, t, arc));
            }
            return new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Ring, rest, null, true, 0, samples);
        }

        /// <summary>How far a moved ring steps in past the point where it clears (tiles): the shared roll's held width,
        /// so the whole roll clears, not only its centre line.</summary>
        public const float RingMargin = 0.002f;

        /// <summary>The instance's extent along an axis, relative to a point on it: (lowest, highest) signed distance.</summary>
        private (float Lo, float Hi) Span(Instance inst, Vector3 axis, Vector3 c)
        {
            var lo = 0f; var hi = 0f;
            foreach (var i in inst.Parts)
            {
                var b = _shapes[i].Bounds;
                foreach (var x in new[] { b.Position.X, b.End.X })
                    foreach (var y in new[] { b.Position.Y, b.End.Y })
                        foreach (var z in new[] { b.Position.Z, b.End.Z })
                        {
                            var d = (new Vector3(x, y, z) - c).Dot(axis);
                            lo = Math.Min(lo, d);
                            hi = Math.Max(hi, d);
                        }
            }
            return (lo, hi);
        }

        /// <summary>The loop of surface points round an axis through <paramref name="c"/>: for each of
        /// <see cref="RingSamples"/> directions, the last exit of <paramref name="d"/> marching out from the axis (the
        /// outermost present surface there), refined by bisection; null when the axis point lies in no part.</summary>
        private static List<Vector3>? RingAt(Func<Vector3, float> d, Vector3 c, Vector3 axis, Func<Vector3, Vector3, float> reach)
        {
            if (d(c) > 0f) return null;
            var e1 = Perp(axis);
            var e2 = axis.Cross(e1).Normalized();
            var list = new List<Vector3>(RingSamples);
            for (var k = 0; k < RingSamples; k++)
            {
                var a = MathF.Tau * k / RingSamples;
                var dir = e1 * MathF.Cos(a) + e2 * MathF.Sin(a);
                var r = Exit(d, c, dir, reach(c, dir));
                if (r is null) return null;
                list.Add(c + dir * r.Value);
            }
            return list;
        }

        /// <summary>Samples round a held ring (a 0.034 grip at 32 samples is a chord of 0.0033 tiles, under a V cell).</summary>
        public const int RingSamples = 32;

        private static Vector3 Perp(Vector3 axis)
        {
            var y = new Vector3(0, 1, 0);
            var e = y - axis * y.Dot(axis);
            if (e.LengthSquared() < 1e-8f) { var z = new Vector3(0, 0, 1); e = z - axis * z.Dot(axis); }
            return e.Normalized();
        }

        /// <summary>How far a march from a point along a unit direction must run to have left every part of a set: the
        /// farthest corner of their grown bounds along that direction, plus a step (nothing of theirs lies past it, so the
        /// last exit found within it is the last exit there is).</summary>
        private Func<Vector3, Vector3, float> Reach(IReadOnlyList<int> parts)
            => (c, dir) =>
            {
                var r = 0f;
                foreach (var i in parts)
                {
                    var b = _boxes[i];
                    foreach (var x in new[] { b.Position.X, b.End.X })
                        foreach (var y in new[] { b.Position.Y, b.End.Y })
                            foreach (var z in new[] { b.Position.Z, b.End.Z })
                                r = Math.Max(r, (new Vector3(x, y, z) - c).Dot(dir));
                }
                return r + ExitStep;
            };

        /// <summary>The march step of <see cref="Exit"/> (tiles): an eighth of a V cell.</summary>
        private const float ExitStep = 0.0005f;

        /// <summary>The last exit of a field along a ray (march <see cref="ExitStep"/> out to <paramref name="max"/>, the
        /// set's reach, then bisect to 1e-6), or null.</summary>
        private static float? Exit(Func<Vector3, float> d, Vector3 c, Vector3 dir, float max)
        {
            const float step = ExitStep;
            float? lastIn = null;
            var prev = d(c);
            for (var r = step; r <= max; r += step)
            {
                var v = d(c + dir * r);
                if (prev <= 0f && v > 0f) lastIn = r - step;
                prev = v;
            }
            if (lastIn is not { } a) return null;
            var b = a + step;
            for (var k = 0; k < 24; k++)
            {
                var m = (a + b) / 2;
                if (d(c + dir * m) <= 0f) a = m; else b = m;
            }
            return (a + b) / 2;
        }

        /// <summary>The first loft of an instance (the part a PATH or a declared EDGE runs on), or -1.</summary>
        private int PrimaryLoft(Instance inst)
        {
            foreach (var i in inst.Parts) if (_shapes[i] is BodyGeometry.LoftShape) return i;
            return -1;
        }

        /// <summary>A point of a loft's surface at its own s and eccentric angle theta (degrees from N toward B): the
        /// superellipse the emitter draws (spec 3.2), on the section the loft resamples.</summary>
        private Vector3 LoftPoint(int part, float s, float thetaDeg)
        {
            var loft = (BodyGeometry.LoftShape)_shapes[part];
            var def = (LoftDef)_plan.Defs[part];
            var e = 2f / (def.SuperN > 0 ? def.SuperN : 2f);
            var sec = loft.SectionAt(s);
            var th = thetaDeg * MathF.PI / 180f;
            static float SP(float v, float e) => MathF.Sign(v) * MathF.Pow(MathF.Abs(v), e);
            return sec.Center + sec.Frame.N * (sec.A * SP(MathF.Cos(th), e)) + sec.Frame.B * (sec.B * SP(MathF.Sin(th), e));
        }

        /// <summary>
        /// A line on an instance's loft at a fixed eccentric angle (a PATH at theta 0, the +N side: a blade's spine on its
        /// upper flat, a grip's top; a declared blade EDGE at 90 or 270), sampled every <see cref="SampleStep"/> of arc and
        /// trimmed at both ends to what no later-mounted part buries (the fuller starts past the ricasso, the wrap between
        /// the guard and the pommel). <paramref name="sRange"/> restricts it to a window of the loft's s.
        /// </summary>
        private DetailBuilder.FieldAnchor? LineAnchor(Instance inst, GearGrammar.AnchorKind kind, string name, float thetaDeg,
                                                     string? edgeClass, bool forward, (float S0, float S1)? sRange = null)
        {
            var part = PrimaryLoft(inst);
            if (part < 0)
            {
                _notices.Add($"[held] {_spec.Key.Family}: {inst.Id} publishes the line '{name}' but places no loft to run it on; not published");
                return null;
            }
            var loft = (BodyGeometry.LoftShape)_shapes[part];
            var len = loft.Spine.Length * (((LoftDef)_plan.Defs[part]).T1 - ((LoftDef)_plan.Defs[part]).T0);
            var (s0, s1) = sRange ?? (0f, 1f);
            var count = Math.Max(9, (int)Math.Ceiling(len * (s1 - s0) / SampleStep) + 1);
            var pts = new List<(Vector3 P, float S)>();
            for (var k = 0; k < count; k++)
            {
                var s = s0 + (s1 - s0) * k / (count - 1);
                pts.Add((LoftPoint(part, s, thetaDeg), s));
            }
            var first = 0;
            var last = pts.Count - 1;
            while (first <= last && LaterDistance(inst, pts[first].P) <= BuriedTol) first++;
            while (last >= first && LaterDistance(inst, pts[last].P) <= BuriedTol) last--;
            if (last - first < 1)
            {
                _notices.Add($"[held] {_spec.Key.Family}: {inst.Id}'s {name} is buried by later parts along its whole length; not published");
                return null;
            }
            var run = pts.GetRange(first, last - first + 1);
            if (!forward) run.Reverse();
            float D(Vector3 p) => _shapes[part].Distance(p);
            var samples = new List<DetailBuilder.AnchorSample>(run.Count);
            var arc = 0f;
            for (var i = 0; i < run.Count; i++)
            {
                if (i > 0) arc += (run[i].P - run[i - 1].P).Length();
                var n = Grad(D, run[i].P);
                var dir = i + 1 < run.Count ? run[i + 1].P - run[i].P : run[i].P - run[i - 1].P;
                var t = Along(n, dir);
                samples.Add(Sample(inst, run[i].P, n, t, arc));
            }
            return new DetailBuilder.FieldAnchor(kind, name, edgeClass, false, 0, samples);
        }

        /// <summary>
        /// The declared EDGEs (review-2 note N8: a held part kind DECLARES blade, rim and cartouche; never classified): a
        /// blade's two edges are its loft's lines at theta 90 (R, +B = +z) and 270 (L, -z), R running toward the tip and L
        /// back toward the root, so each has the blade's face on its left; the cartouche's frame is a loop of the chassis's
        /// cartouche radius round its centre on each flat (<c>cartouche.0</c> on the +y flat, <c>.1</c> on the -y),
        /// counter-clockwise seen from outside, so the stamp is on its left; the rim (request H9b-2, WE2b: the board's
        /// rim) is 'inner' or 'outer' (default outer) on whichever loft the publishing kind places - the metal band's
        /// own loop at a fixed theta (<see cref="LineAnchor"/> already runs s over a loop exactly as it does a blade's
        /// edge) or, with no band kind yet, the face's own last-station ring (<see cref="RimOutline"/>).
        /// </summary>
        private IEnumerable<DetailBuilder.FieldAnchor> EdgeAnchors(Instance inst, string rest)
        {
            var parts = rest.Split('.');
            var cls = parts[0];
            if (cls == GearGrammar.DeclaredEdgeClasses[0])
            {
                var side = parts.Length > 1 ? parts[1] : "";
                var r = side == "R" ? LineAnchor(inst, GearGrammar.AnchorKind.Edge, rest, 90f, cls, forward: true)
                      : side == "L" ? LineAnchor(inst, GearGrammar.AnchorKind.Edge, rest, 270f, cls, forward: false)
                      : null;
                if (r is not null) yield return r;
                else if (side is not ("L" or "R"))
                    _notices.Add($"[held] {_spec.Key.Family}: {inst.Id} publishes 'edge.{rest}', a blade edge with no L or R side; not published");
                yield break;
            }
            if (cls == GearGrammar.DeclaredEdgeClasses[2])
            {
                foreach (var a in CartoucheFrames(inst)) yield return a;
                yield break;
            }
            if (cls == GearGrammar.DeclaredEdgeClasses[1])
            {
                // Request H9b-2 (WE2b, the board's rim, finally derived): a side of 'inner' or 'outer' (no suffix is
                // 'outer', the board's own outer face), on whichever loft the publishing kind places.
                var side = parts.Length > 1 ? parts[1] : "outer";
                if (side is not ("inner" or "outer"))
                {
                    _notices.Add($"[held] {_spec.Key.Family}: {inst.Id} publishes 'edge.{rest}', a rim side that is not 'inner' or 'outer'; not published");
                    yield break;
                }
                var part = PrimaryLoft(inst);
                if (part < 0)
                {
                    _notices.Add($"[held] {_spec.Key.Family}: {inst.Id} publishes the rim '{rest}' but places no loft to run it on; not published");
                    yield break;
                }
                var ctrl = ((LoftDef)_plan.Defs[part]).Ctrl;
                // A LOOP loft (the metal band kind, rim.band/rim.riveted: its ctrl closes on itself round the face's
                // edge) carries its rim as the line at theta 0 ('outer', +N, the band's own outer side) or 180
                // ('inner'), run the whole loop's length (LineAnchor already does exactly this, theta fixed and s
                // varying 0-1, as it does for a blade's edge). An OPEN loft (the face itself, at T1 before any rim
                // kind exists: this file's own 'why', "a T1 rim kind or the face's own edge") carries no such loop, so
                // its rim is the RING at its own LAST STATION instead (RimOutline, s fixed and theta varying).
                var closedLoop = ctrl.Length > 2 && (ctrl[0] - ctrl[^1]).LengthSquared() < 1e-8f;
                if (closedLoop)
                {
                    var r = LineAnchor(inst, GearGrammar.AnchorKind.Edge, rest, side == "outer" ? 0f : 180f, cls, forward: true);
                    if (r is not null) yield return r;
                }
                else if (RimOutline(inst, part, rest, side) is { } ring) yield return ring;
                yield break;
            }
            _notices.Add($"[held] {_spec.Key.Family}: {inst.Id} publishes 'edge.{rest}', an edge the held field does not derive (spec 3.9.9.1's three declared classes); not published");
        }

        /// <summary>
        /// Request H9b-2: an open loft's own rim, the ring at its LAST station (s = 1, the board's front edge) looped
        /// over its full eccentric angle, 'outer' at the loft's own section radius (+N side's reach is the same point
        /// either way on a round section; 'inner' is unreached on an open loft that carries no separate band, so it
        /// is the same ring, loud rather than a silent duplicate miss).
        /// </summary>
        private DetailBuilder.FieldAnchor? RimOutline(Instance inst, int part, string name, string side)
        {
            const int n = 48;
            float D(Vector3 p) => _shapes[part].Distance(p);
            var pts = new Vector3[n + 1];
            for (var k = 0; k <= n; k++) pts[k] = LoftPoint(part, 1f, 360f * k / n);
            var samples = new List<DetailBuilder.AnchorSample>(n + 1);
            var arc = 0f;
            for (var k = 0; k <= n; k++)
            {
                if (k > 0) arc += (pts[k] - pts[k - 1]).Length();
                var nrm = Grad(D, pts[k]);
                var dir = k < n ? pts[k + 1] - pts[k] : pts[k] - pts[k - 1];
                samples.Add(Sample(inst, pts[k], nrm, Along(nrm, dir), arc));
            }
            if (side == "inner")
                _notices.Add($"[held] {_spec.Key.Family}: {inst.Id}'s rim has no separate band yet (an open loft), so 'inner' and 'outer' are the same ring");
            return new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Edge, name, GearGrammar.DeclaredEdgeClasses[1], true, 0, samples);
        }

        /// <summary>The cartouche frames (spec 3.9.9.1): on the chassis cartouche's part, at the middle of its s span, a loop
        /// of its radius on each flat, projected onto the surface along the flat's normal.</summary>
        private IEnumerable<DetailBuilder.FieldAnchor> CartoucheFrames(Instance inst)
        {
            var cart = _spec.Anchors.Cartouche;
            var part = _plan.IndexOfPart(cart.Part);
            if (part < 0 || !inst.Parts.Contains(part) || _shapes[part] is not BodyGeometry.LoftShape loft)
            {
                _notices.Add($"[held] {_spec.Key.Family}: {inst.Id} publishes edge.cartouche but the chassis cartouche ({cart.Part}) is not one of its lofts; not published");
                yield break;
            }
            var sc = (cart.S0 + cart.S1) / 2f;
            var sec = loft.SectionAt(sc);
            float D(Vector3 p) => _shapes[part].Distance(p);
            var cartReach = Reach([part]);
            for (var face = 0; face < 2; face++)
            {
                var up = face == 0 ? sec.Frame.N : -sec.Frame.N;
                var centre = sec.Center;
                var list = new List<DetailBuilder.AnchorSample>();
                var arc = 0f;
                Vector3? prev = null;
                const int n = 24;
                for (var k = 0; k < n; k++)
                {
                    // Counter-clockwise seen from outside along `up`: from +T toward up x T.
                    var a = MathF.Tau * k / n;
                    var across = up.Cross(sec.Frame.T).Normalized();
                    var q = centre + (sec.Frame.T * MathF.Cos(a) + across * MathF.Sin(a)) * cart.R;
                    var exit = Exit(D, q, up, cartReach(q, up));
                    if (exit is null) yield break;
                    var p = q + up * exit.Value;
                    if (prev is { } pv) arc += (p - pv).Length();
                    prev = p;
                    var nrm = Grad(D, p);
                    var t = (-sec.Frame.T * MathF.Sin(a) + across * MathF.Cos(a)).Normalized();
                    list.Add(Sample(inst, p, nrm, Along(nrm, t), arc));
                }
                yield return new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Edge,
                    GearGrammar.DeclaredEdgeClasses[2] + "." + face.ToString(CultureInfo.InvariantCulture), GearGrammar.DeclaredEdgeClasses[2], true, 0, list);
            }
        }

        /// <summary>
        /// A FACE (spec 3.7.3): the patch of the instance's surface its row position points at - on a loft, the eccentric
        /// angles within 60 degrees of the position's own (a blade's flat: +-60 round theta 0 or 180) over the loft's s
        /// (the chassis cartouche's span for a face named for the cartouche); on a blob or slab, a grid of the tangent plane
        /// at the position, half the part's smaller extent across, projected onto the surface. Row-major, rows along s (or
        /// the plane's second axis), columns across, so a field record reads its theta range from one row.
        /// </summary>
        private DetailBuilder.FieldAnchor? FaceAnchor(Instance inst, HeldKindRow row, string name, string rest)
        {
            if (!TryAt(inst, row, name, out var q)) return null;
            var (part, _, _) = LocalOn(inst, q);
            const int rows = 17, cols = 9;
            var samples = new List<DetailBuilder.AnchorSample>(rows * cols);
            float D(Vector3 p) => _shapes[part].Distance(p);
            if (_shapes[part] is BodyGeometry.LoftShape loft)
            {
                var l = loft.Local(q);
                var th0 = (float)(SurfaceChart.Theta01(l) * 360.0);
                var (s0, s1) = rest.StartsWith(GearGrammar.DeclaredEdgeClasses[2], StringComparison.Ordinal) && _plan.IndexOfPart(_spec.Anchors.Cartouche.Part) == part
                    ? (_spec.Anchors.Cartouche.S0, _spec.Anchors.Cartouche.S1) : (0f, 1f);
                var arc = 0f;
                for (var i = 0; i < rows; i++)
                    for (var j = 0; j < cols; j++)
                    {
                        var s = s0 + (s1 - s0) * i / (rows - 1);
                        var th = th0 - 60f + 120f * j / (cols - 1);
                        var p = LoftPoint(part, s, th);
                        var n = Grad(D, p);
                        var t = Along(n, loft.SectionAt(s).Frame.B);
                        samples.Add(Sample(inst, p, n, t, arc));
                    }
            }
            else
            {
                var p0 = Project(D, q);
                var n0 = Grad(D, p0);
                var b = _shapes[part].Bounds;
                var size = 0.5f * MathF.Min(b.End.X - b.Position.X, MathF.Min(b.End.Y - b.Position.Y, b.End.Z - b.Position.Z));
                var u = Along(n0, new Vector3(1, 0, 0));
                var v = n0.Cross(u).Normalized();
                for (var i = 0; i < rows; i++)
                    for (var j = 0; j < cols; j++)
                    {
                        var g = p0 + v * (size * (i / (float)(rows - 1) - 0.5f)) + u * (size * (j / (float)(cols - 1) - 0.5f));
                        var p = Project(D, g);
                        var n = Grad(D, p);
                        samples.Add(Sample(inst, p, n, Along(n, u), 0f));
                    }
            }
            return new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Face, rest, null, false, cols, samples);
        }
    }
}
