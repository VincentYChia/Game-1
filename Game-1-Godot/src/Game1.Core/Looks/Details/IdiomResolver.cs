namespace Game1.Core.Looks;

/// <summary>
/// What the Foundation needs to know of the layered armor's config, and no more: the idiom a stratum gives an asset
/// of one material family and kind (<c>strata.&lt;w&gt;.idiom</c> of gear-layers.json, D123).
///
/// WHY AN INTERFACE. Spec 4.8 types <see cref="IdiomResolver.IdiomOf"/>'s last parameter as <c>GearLayersConfig</c>,
/// which the armor track's AR0 creates from the FROZEN F1 Foundation (spec 14.1.4), so no Foundation file can name it.
/// This interface is the seam: GearLayersConfig implements it, <see cref="LookContext.Layers"/> holds it, and the
/// Foundation never depends on an armor file (D154: a track never edits a Foundation file, and the Foundation never
/// waits for a track). Recorded as an API departure in F1c's API.md.
/// </summary>
public interface IGearLayers
{
    /// <summary>The idiom the stratum <paramref name="stratum"/> gives an asset of <paramref name="materialFamily"/> and
    /// layer kind <paramref name="kind"/> (<c>soft</c>: padded for cloth_padded, light for leather, cloth for cloth;
    /// <c>mail</c>: mail; <c>rigid</c>: plate for metal, leatherPlate for leather; <c>over</c>: robes, or hood for a
    /// head shell), or null when the stratum's map has no entry for it.</summary>
    string? StratumIdiom(string stratum, string materialFamily, string kind);
}

/// <summary>
/// D123: which idiom dresses an asset, and what an idiom puts on an edge at a tier (people spec 3.8.10). An idiom
/// resolves PER ASSET: each asset is dressed by its stratum's idiom for its material, so a hauberk is dressed as mail on
/// a knight and on a man-at-arms alike and an arming coat as quilting under any plate; the outfit's own idiom dresses
/// its outermost stratum, and only <c>sil3</c> and <c>sig4</c> add outline. Foundation-owned: F1c froze the
/// signatures (spec 4.8, with <see cref="IGearLayers"/> in place of GearLayersConfig), F2a fills them.
/// </summary>
public static class IdiomResolver
{
    /// <summary>The idiom of one asset: its archetype's own (<paramref name="own"/>) when it names one, else its
    /// stratum's map by material family or kind (<see cref="IGearLayers.StratumIdiom"/>). Null when neither names one:
    /// an undressed asset is the loader's error, reported where the archetype is read.</summary>
    public static string? IdiomOf(string stratum, string materialFamily, string kind, string? own, IGearLayers layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        // D123: an archetype that names its own idiom keeps it (a mail asset is mail on any outfit); everything else
        // is dressed by its stratum's map, so the same arming coat is quilted under plate and under mail alike.
        return !string.IsNullOrEmpty(own) ? own : layers.StratumIdiom(stratum, materialFamily, kind);
    }

    /// <summary>
    /// The calls an idiom's trim kit puts on an edge of class <paramref name="edgeClass"/> at <paramref name="tier"/>
    /// (its <c>edges</c> map, then the kit's calls whose <c>from</c> is at most the tier, each variant rung and param
    /// rung read, and each call's <c>children</c> resolved the same way, recursively, into
    /// <see cref="DetailCall.Children"/>), in kit order. The calls carry no host yet (<see cref="DetailCall.HostId"/> is empty) and their
    /// selector is <c>edge.&lt;edgeClass&gt;</c> unless the call names its own <c>at</c>; the composer binds them to the
    /// asset. An <c>inner</c> or <c>covered</c> class returns none (the exposure rule,
    /// <see cref="GearGrammar.EdgeTakesModules"/>).
    /// </summary>
    public static IReadOnlyList<DetailCall> For(string idiom, string edgeClass, int tier, GearDetailsConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        TierQuality.Q(tier);
        // The idiom id comes from a loaded outfit or archetype, which the loaders bind at load (T91): an unknown one
        // here is a caller's bug, so it throws instead of dressing the edge with nothing and calling that an absence.
        if (!cfg.Idioms.TryGetValue(idiom, out var row))
            throw new KeyNotFoundException($"no idiom '{idiom}' in the detail library (gear-details.armor.json idioms)");
        // The exposure rule (spec 3.8.4): an inner or covered edge takes nothing, whatever the idiom says.
        if (!GearGrammar.EdgeTakesModules(edgeClass)) return [];
        // An edge class the idiom does not dress is an ABSENCE (D21): the mail idiom has no lead-edge kit, and a mail
        // asset's front edge is simply plain.
        if (!row.Edges.TryGetValue(edgeClass, out var kitId)) return [];
        var kit = cfg.TrimKits[kitId];
        var placedAt = "edge." + edgeClass;
        var calls = new List<DetailCall>();
        foreach (var call in kit.Calls)
            if (call.ResolveAt(tier, "", placedAt) is { } resolved) calls.Add(resolved);
        return calls;
    }
}
