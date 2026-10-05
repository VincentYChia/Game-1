namespace Game1.Core.Looks;

/// <summary>
/// T14's channel half (R2, R7, D15, D16): the section 2.3 surface partition, as gear-looks.json carries it in
/// "channels", may put only ONE fact on each (surface, channel), and every fact a viewer must read that rides a
/// hue must also ride something that is not a hue. Every collision the brief's critic found (tier and material on
/// colour; class and team on the rim; durability darkening on albedo) came from two facts on one channel, and a
/// hue-only fact fails every colour-blind viewer (VTL R16). The other half of T14, that no family borrows another
/// family's signature piece, is KitCatalogTests.NoBorrowing (W0d).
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

    /// <summary>
    /// One line per broken rule; empty when the table holds:
    /// <list type="number">
    /// <item>no two rows claim one (surface, channel);</item>
    /// <item>a non-shape row carries at most one fact (the fixed colours - eye, shoe, grip, haft, void - carry none,
    ///   section 2.3, so "one fact" is read as "at most one");</item>
    /// <item>a named partner ("&lt;surface&gt;.&lt;channel&gt;") is a row of the table on a non-hue channel;</item>
    /// <item>a hue row carrying a <see cref="NeedPartner"/> fact names a partner, unless it is reserved (R2: a fact
    ///   that does not exist yet is exempt until it goes live).</item>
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
        }
        return errors;
    }
}
