using Game1.Core.Data;

namespace Game1.Core.Looks;

// COMMUNICATIVE TAGS, BOUNDED (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, sections 3.8.17 and 4.8; D125; review 2b RV4R2-57).
//
// A physical tag or an itemId token may choose a close-range module (a `module` row: `studded` -> a stud field) or shift
// ONE numeric parameter of one layer kind by a bounded step (a `paramShift` row: `flexible` -> n1 + 1). Review 2b
// (RV4R2-57, which spec 3.8.17 now prints and which supersedes SC-A0's "one row per item", RA fix 14): one row per
// matching tag or token, in gear-details.armor.json `tagDetails` order, AT MOST THREE per item, and two rows of one item
// never touch one host or one parameter; a shipped item that would is T54's load error, and an item the shipped data never
// named (a generated one) keeps the first and skips the later row with one notice (D21). So an iron_studded_gauntlets
// lets both its physical words speak (studs on the leather, finer lames where it has lames) while no host ever takes two
// rows. A tag with no honest physical reading draws nothing, and a row whose host the item does not have draws nothing,
// silently: an absence, not a miss. The rows live in the shared library (GearDetailsConfig.TagDetails, the Foundation's
// record); this is the armor's reading of them.

/// <summary>D125 (spec 4.8, 3.8.17 as review 2b amended it): an item's tag rows and what each does on one layer.</summary>
public static class TagDetails
{
    /// <summary>At most this many rows speak for one item (spec 3.8.17, RV4R2-57).</summary>
    public const int MaxRowsPerItem = 3;

    /// <summary>
    /// The item's FIRST row (RA fix 14's single-row reading, kept as the first of <see cref="RowsOf"/> so a caller that
    /// wants "does this item carry a tag row at all" has one answer), or null when no row matches.
    /// </summary>
    public static TagDetailRow? RowOf(EquipmentItem item, GearDetailsConfig cfg) => RowsOf(item, cfg).FirstOrDefault();

    /// <summary>
    /// The item's rows (spec 3.8.17, RV4R2-57): every <c>tagDetails</c> row, in file order, whose match the item carries
    /// (<c>tag:&lt;w&gt;</c> one of its tags; <c>token:&lt;w&gt;</c> a word of its itemId before its first underscore or
    /// between underscores, as gear-looks.json <c>materialTokens</c> are read), at most <see cref="MaxRowsPerItem"/>; a
    /// later row that would touch a host an earlier one touches (the same host) or shift the same parameter is skipped,
    /// with one notice in <paramref name="notices"/> (D21). Chosen once per ITEM, never per host, so one host can never
    /// take two rows.
    /// </summary>
    public static IReadOnlyList<TagDetailRow> RowsOf(EquipmentItem item, GearDetailsConfig cfg, ICollection<string>? notices = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(cfg);
        var tokens = Tokens(item.ItemId);
        var rows = new List<TagDetailRow>();
        foreach (var row in cfg.TagDetails)
        {
            if (!MatchesItem(row.Match, item, tokens)) continue;
            var clash = rows.FirstOrDefault(r => r.Host is { } h && row.Host is { } h2 && h == h2
                                                 || r.Param is not null && r.Param == row.Param);
            if (clash is not null)
            {
                notices?.Add($"[layers] {item.ItemId}: tag row '{row.Match}' touches the host or parameter '{clash.Match}' already " +
                             "speaks on; skipped (spec 3.8.17: two rows of one item never touch one host or one parameter)");
                continue;
            }
            if (rows.Count == MaxRowsPerItem)
            {
                notices?.Add($"[layers] {item.ItemId}: tag row '{row.Match}' is past the {MaxRowsPerItem} rows an item may carry; skipped");
                continue;
            }
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>
    /// What the item's rows do on <paramref name="host"/>: the FIRST row among <see cref="RowsOf"/> whose host this
    /// layer is. A <c>module</c> row gives its call resolved for the host at the host's tier (<c>Module</c>, on its own
    /// <c>at</c> or the host's outer face); a <c>paramShift</c> row gives (kind, param, add) (<c>Shift</c>). Otherwise
    /// both are null: an item whose rows find no host on this layer draws nothing here, an absence, not a miss. Every
    /// notice (the item's row clashes, a later row reaching this layer) goes to <paramref name="notices"/>.
    /// </summary>
    public static (DetailCall? Module, (string Kind, string Param, int Add)? Shift) For(EquipmentItem item, LayerInstance host, GearDetailsConfig cfg,
                                                                                       ICollection<string>? notices = null, GearLayersConfig? layersCfg = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        return ForRows(item.ItemId, RowsOf(item, cfg, notices), host, layersCfg, cfg, notices);
    }

    /// <summary>
    /// <see cref="For"/> over rows already chosen (the composer chooses them once per outfit, so their clashes are said
    /// once). RowsOf refuses two rows with EQUAL host selectors, but two DIFFERENT selectors can both name one layer
    /// (<c>flexible</c>'s <c>kind: lames</c> and <c>reinforced</c>'s <c>stratum: rigid</c> both reach a fauld): the first
    /// row speaks there and each later one is skipped with one notice naming the layer (spec 3.8.17, D21: a generated item
    /// keeps the first row and says so; a shipped item that does this is T54's load error, and this notice is the runtime
    /// half that keeps it loud until then), never dropped silently.
    /// </summary>
    internal static (DetailCall? Module, (string Kind, string Param, int Add)? Shift) ForRows(string itemId, IReadOnlyList<TagDetailRow> rows,
                                                                                             LayerInstance host, GearLayersConfig? layersCfg,
                                                                                             GearDetailsConfig cfg, ICollection<string>? notices)
    {
        ArgumentNullException.ThrowIfNull(host);
        TagDetailRow? spoke = null;
        (DetailCall? Module, (string Kind, string Param, int Add)? Shift) result = (null, null);
        foreach (var row in rows)
        {
            if (row.Host is not { } h || !LayeredComposer.HostMatches(h, host, layersCfg, cfg)) continue;
            if (spoke is not null)
            {
                notices?.Add($"[layers] {itemId}: tag row '{row.Match}' also reaches {host.PieceId}, where '{spoke.Match}' already " +
                             "speaks; skipped (spec 3.8.17: one row per host)");
                continue;
            }
            if (row.Type == "module" && row.Call is { } call)
            {
                var tier = Math.Clamp(host.Tier, GearGrammar.MinTier, GearGrammar.MaxTier);
                result = (call.ResolveAt(tier, host.PieceId, call.At.Length > 0 ? call.At : "face.outer"), null);
                spoke = row;
            }
            else if (row.Type == "paramShift" && row.Param is { } param)
            {
                result = (null, (host.Kind, param, row.Add));
                spoke = row;
            }
        }
        return result;
    }

    /// <summary>The itemId's words that may match a token row: every word before the last underscore (the last word is
    /// the item's noun, <c>gauntlets</c>, never a property).</summary>
    private static IReadOnlyList<string> Tokens(string itemId)
    {
        var words = itemId.Split('_');
        return words.Length <= 1 ? Array.Empty<string>() : words[..^1];
    }

    private static bool MatchesItem(string match, EquipmentItem item, IReadOnlyList<string> tokens)
    {
        if (match.StartsWith("tag:", StringComparison.Ordinal)) return item.Tags.Contains(match[4..]);
        if (match.StartsWith("token:", StringComparison.Ordinal)) return tokens.Contains(match[6..]);
        return false;
    }
}
