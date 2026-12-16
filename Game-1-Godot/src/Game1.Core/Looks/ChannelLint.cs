namespace Game1.Core.Looks;

/// <summary>
/// T14's channel half (R2, R7, D15, D16): the section 2.3 surface partition, as gear-looks.json carries it in
/// "channels", may put only ONE fact on each (surface, channel), and every fact a viewer must read that rides a
/// hue must also ride something that is not a hue. Every collision the brief's critic found (tier and material on
/// colour; class and team on the rim; durability darkening on albedo) came from two facts on one channel, and a
/// hue-only fact fails every colour-blind viewer (VTL R16). The other half of T14, that no family borrows another
/// family's signature piece, is KitCatalogTests.NoBorrowing (W0d).
///
/// Revision 4 (section 2.5.1 and 3.7.9; C1, C4, D121; T-D10; F2a) adds the per-fragment STACK's laws, because the shared
/// detail library brings three new channels and each stage of the stack owns exactly one of them (R7): INK writes the
/// value modulation, the normal and a local roughness (stages 2-4) and NEVER emission; flair writes emission (stage 6)
/// and NEVER albedo, value, finish or normal; the finish is TIER and only tier (the class endpoints are structural
/// shading, and a finish keyed by rarity or grade would let grade polish a sword, C4); the glint is GRADE and only
/// grade; and a tier riding a non-shape channel names geometry as its partner, because tier is primary in shape (the
/// tier's modules and rungs, D120) and its value channels only echo it.
/// </summary>
public static class ChannelLint
{
    /// <summary>The channels that carry hue. A partner must be a row on any OTHER channel (shape, text, the rim's
    /// presence, a glyph's emissive silhouette, the glint's moving band).</summary>
    public static readonly IReadOnlySet<string> HueChannels = new HashSet<string>(StringComparer.Ordinal)
    {
        "albedo", "emissive", "rimHue",
    };

    /// <summary>
    /// The facts that need a non-hue partner when a hue carries them: the ones D16 names (element: the staff focus
    /// and the ornaments' sibling word; faction: the emblem cut-shape; role: the role outfit and prop) and team,
    /// the reserved rim hue (D9: "named when teams exist"). Material is deliberately absent - colour carrying
    /// material, and only material, is D18's rule, the close read of the ladder (D89) - and so are identity (no
    /// fact) and grade (flair, D4: silhouettes ignore grade).
    /// </summary>
    public static readonly IReadOnlySet<string> NeedPartner = new HashSet<string>(StringComparer.Ordinal)
    {
        "element", "faction", "role", "team",
    };

    /// <summary>The surface word of the INK rows (section 2.5.1): the people detail shader's procedural patterns, which
    /// may sit only on <see cref="InkChannels"/>.</summary>
    public const string InkSurface = "ink";

    /// <summary>The channels of the stack's stages 2-4 (spec 3.7.9.1): the albedo VALUE modulation, the roughness /
    /// specular / metal finish, and the normal. INK writes these and nothing else (C1: ink never emits). None of them
    /// is a hue: a value factor scales luma inside the material's own hue (D18).</summary>
    public static readonly IReadOnlySet<string> InkChannels = new HashSet<string>(StringComparer.Ordinal)
    {
        "albedoValue", "finish", "normal",
    };

    /// <summary>The flair facts (D51): what only stage 6, emission and the rim, may carry. Flair never darkens and never
    /// polishes (C1, C4): one of these on albedo, a value, a finish or a normal would be a flair fact drawn on a
    /// villager, or a grade that polishes.</summary>
    public static readonly IReadOnlySet<string> FlairFacts = new HashSet<string>(StringComparer.Ordinal)
    {
        "element", "enchantment", "grade", "player", "team",
    };

    /// <summary>The channels flair may never ride (T-D10: "flair never in albedo or finish"), the base albedo included.</summary>
    public static readonly IReadOnlySet<string> NonFlairChannels = new HashSet<string>(StringComparer.Ordinal)
    {
        "albedo", "albedoValue", "finish", "normal",
    };

    /// <summary>The finish channel (D121): written at assembly per (shading class, tier), by gear-details.json finish.</summary>
    public const string FinishChannel = "finish";

    /// <summary>The surface of the edge glint (D4): the grade's moving band.</summary>
    public const string GlintSurface = "glint";

    /// <summary>The partner every non-shape row carrying the tier names: tier is primary in shape (D120).</summary>
    public const string TierPartner = "geometry.shape";

    // ---- FW3b (D196, amending D96): the one race role that may emit ----
    //
    // D96 drew no race glow in v1: every glow in the art is flair, the players' layer. The owner's Solteria answer of
    // 2026-10-16 ("the soltera wings should gain energy membrane so they actually become wings not arches") makes ONE glow
    // anatomy: the energy membrane, a surface role drawn by its own material (material-palette.json membranes; FW3b's film
    // surface), on villagers too, muted. So the rule becomes "a race surface emits only as the membrane", and it lives
    // here, beside "ink never emits", because both say which surface may carry the emissive channel. Two halves share the
    // constants below: the table half (Check: no emissive row on an identity surface) and the swatch half
    // (RaceGlowRefusal: the predicate KitCatalog's D96 palette lint calls, so the kit and the channel table can never
    // disagree about which swatch may glow).

    /// <summary>D196: the energy membrane's surface role and swatch word (SurfaceChart.SubClasses' membrane;
    /// LookAssembler.AnatomyFamilies). The one race surface that may emit.</summary>
    public const string MembraneRole = "membrane";

    /// <summary>D196: the shading class a membrane swatch must have. The body mesher routes a flame-class part to the
    /// look's film surface (D37), which the membrane material draws; on any other class an emitting swatch would glow as
    /// a lit solid surface, which is exactly the race glow D96 still refuses.</summary>
    public const string MembraneShading = "flame";

    /// <summary>The channels that emit light: the hum's element glow, the glyph's silhouette and the glint's band.</summary>
    public static readonly IReadOnlySet<string> EmissiveChannels = new HashSet<string>(StringComparer.Ordinal)
    {
        "emissive", "emissiveShape", "emissiveBand",
    };

    /// <summary>The identity surfaces a race brings to a body (section 2.3: skin, hair, accent, fixed, eye). None of them
    /// may emit: a race's glow is flair (D96) unless it is the membrane (D196), which is its own surface.</summary>
    public static readonly IReadOnlySet<string> RaceSurfaces = new HashSet<string>(StringComparer.Ordinal)
    {
        "skin", "hair", "accent", "fixed", "eye",
    };

    /// <summary>
    /// D96 as D196 amends it, for one race palette swatch (<paramref name="swatch"/>, its shading class
    /// <paramref name="mat"/>, its optional <paramref name="emit"/>): null when the swatch may stand (it does not emit, or
    /// it is the membrane role on the flame class), else the reason, without a path prefix (the caller adds
    /// "races.&lt;id&gt;.palette.&lt;name&gt;: "). Emission on a swatch named anything else, or on a membrane swatch of another
    /// class, is the race glow D96 keeps for flair.
    /// </summary>
    public static string? RaceGlowRefusal(string swatch, string mat, double? emit)
    {
        ArgumentNullException.ThrowIfNull(swatch);
        ArgumentNullException.ThrowIfNull(mat);
        if (emit is not > 0) return null;
        var e = emit.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        if (swatch != MembraneRole)
            return $"emit {e}: no race glow is drawn in v1; glow is flair, the players' layer (D96); only the energy " +
                   $"membrane's swatch '{MembraneRole}' on the shading class {MembraneShading} may emit (D196)";
        if (mat != MembraneShading)
            return $"emit {e} on the shading class '{mat}': the energy membrane emits only as the film (shading class " +
                   $"{MembraneShading}, drawn by the membrane material); on '{mat}' it would glow as a solid surface (D96, D196)";
        return null;
    }

    /// <summary>
    /// One line per broken rule; empty when the table holds:
    /// <list type="number">
    /// <item>no two rows claim one (surface, channel);</item>
    /// <item>a non-shape row carries at most one fact (the fixed colours - eye, shoe, grip, haft, void - carry none,
    ///   section 2.3, so "one fact" is read as "at most one");</item>
    /// <item>a named partner ("&lt;surface&gt;.&lt;channel&gt;") is a row of the table on a non-hue channel;</item>
    /// <item>a hue row carrying a <see cref="NeedPartner"/> fact names a partner, unless it is reserved (R2: a fact
    ///   that does not exist yet is exempt until it goes live);</item>
    /// <item>revision 4: an <see cref="InkSurface"/> row sits only on <see cref="InkChannels"/> (C1: ink never emits);</item>
    /// <item>revision 4: no <see cref="FlairFacts"/> fact rides a <see cref="NonFlairChannels"/> channel (C1: flair never
    ///   darkens; T-D10);</item>
    /// <item>revision 4: a <see cref="FinishChannel"/> row carries exactly the fact tier, and a <see cref="GlintSurface"/>
    ///   row exactly the fact grade (C4: the glint is grade, the finish is tier, neither reads the other);</item>
    /// <item>revision 4: a non-shape row carrying tier names <see cref="TierPartner"/> as its partner (D120);</item>
    /// <item>FW3b: no <see cref="EmissiveChannels"/> row on a <see cref="RaceSurfaces"/> surface (D96): a race emits only on
    ///   its own <see cref="MembraneRole"/> surface (D196).</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<string> Check(IReadOnlyList<ChannelRow> rows)
    {
        var errors = new List<string>();
        var byKey = new Dictionary<string, ChannelRow>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            var key = $"{r.Surface}.{r.Channel}";
            if (!byKey.TryAdd(key, r))
                errors.Add($"[looks] channels: two rows claim ({r.Surface}, {r.Channel}); one fact per channel (R7)");
        }
        foreach (var r in rows)
        {
            var key = $"{r.Surface}.{r.Channel}";
            if (r.Channel != "shape" && r.Facts.Count > 1)
                errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) carries {r.Facts.Count} facts " +
                           $"({string.Join(", ", r.Facts)}); a non-shape row carries one (R7)");
            if (r.Partner is { } partner)
            {
                if (!byKey.TryGetValue(partner, out var p))
                    errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) names partner '{partner}', which is not a row (R2)");
                else if (HueChannels.Contains(p.Channel))
                    errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) names partner '{partner}', which is itself a hue (R2)");
                else if (partner == key)
                    errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) names itself as its partner (R2)");
            }
            else if (HueChannels.Contains(r.Channel) && !r.Reserved && r.Facts.Any(NeedPartner.Contains))
                errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) carries " +
                           $"{string.Join(", ", r.Facts.Where(NeedPartner.Contains))} on a hue with no non-hue partner (R2, D16)");

            // ---- revision 4: the stack's laws (section 2.5.1, 3.7.9; C1, C4) ----
            if (r.Surface == InkSurface && !InkChannels.Contains(r.Channel))
                errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) puts INK on a channel of its own stage's " +
                           "neighbours; INK writes the value, the finish and the normal only, and never emits (C1)");
            if (NonFlairChannels.Contains(r.Channel) && r.Facts.FirstOrDefault(FlairFacts.Contains) is { } flair)
                errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) carries the flair fact {flair}; flair rides " +
                           "emission and the rim only, and never darkens or polishes (C1, T-D10)");
            if (r.Channel == FinishChannel && !(r.Facts.Count == 1 && r.Facts[0] == "tier"))
                errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) carries [{string.Join(", ", r.Facts)}]; the finish " +
                           "is tier and only tier (D121, C4)");
            if (r.Surface == GlintSurface && !(r.Facts.Count == 1 && r.Facts[0] == "grade"))
                errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) carries [{string.Join(", ", r.Facts)}]; the glint " +
                           "is grade and only grade (D4, C4)");
            if (r.Channel != "shape" && r.Facts.Contains("tier") && r.Partner != TierPartner)
                errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) carries tier with partner " +
                           $"'{r.Partner ?? "null"}'; tier is primary in shape, so its partner is {TierPartner} (D120)");
            if (EmissiveChannels.Contains(r.Channel) && RaceSurfaces.Contains(r.Surface))
                errors.Add($"[looks] channels: ({r.Surface}, {r.Channel}) puts emission on a race's identity surface; a race " +
                           $"glow is flair (D96), and the one race role that emits is the energy membrane, its own surface " +
                           $"'{MembraneRole}' (D196)");
        }
        return errors;
    }
}
