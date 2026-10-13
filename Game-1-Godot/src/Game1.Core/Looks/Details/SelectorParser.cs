using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

/// <summary>
/// D172: the ONE call shape of trim kits, idioms, held chassis details, tag rows and children (spec 3.7.3), as parsed.
/// Four call dialects could not be linted (RV4R-3, RV4R-41); one shape can, so every place that dresses gear writes
/// this and nothing else:
/// <code>
/// { "m": &lt;module id&gt;, "variant": &lt;word&gt; | { "&lt;tier&gt;": &lt;word&gt;, ... }, "host": Host?, "at": Selector,
///   "from": &lt;tier&gt;?, "params": { ...; a value may be a tier rung { "&lt;tier&gt;": v } }, "children": [ModuleCall]? }
/// </code>
/// </summary>
/// <param name="Module">The module kind (<see cref="GearGrammar.ModuleKinds"/>).</param>
/// <param name="Variant">A fixed variant word, or null when <paramref name="VariantByTier"/> carries a variant rung.</param>
/// <param name="VariantByTier">A variant rung (<c>{ "2": "flat", "3": "round", "4": "roped" }</c>: a module changes form
/// only by a rung inside its own call, spec 3.8.10), or null.</param>
/// <param name="Host">The host it names (<see cref="GearGrammar.HostKinds"/>, value), or null for "the host the call is
/// placed on" (a trim kit's edge, a parent module).</param>
/// <param name="At">The selector as written, or "" when the call binds where its kit or parent places it.</param>
/// <param name="FromTier">The first tier it applies at (1 when not written).</param>
/// <param name="Params">The call's own params as written; a value may itself be a tier rung.</param>
public sealed record ModuleCall(string Module, string? Variant, IReadOnlyDictionary<int, string>? VariantByTier,
                                (string Kind, string Value)? Host, string At, int FromTier, JsonObject Params)
{
    /// <summary>The calls bound to this module's own published anchors (spec 3.7.3 item 6: a lame stack's roll on each
    /// <c>edge.lower.k</c>, its rivets on each <c>point.end.k</c>), depth at most <see cref="GearGrammar.MaxChildDepth"/>.
    /// An init-only addition to spec 4.8's positional record, so the positional signature there is unchanged.</summary>
    public IReadOnlyList<ModuleCall> Children { get; init; } = [];
}

/// <summary>
/// A call resolved for one host and one tier (spec 4.8): its variant word chosen from the rung, its params' tier rungs
/// read, bound to one host and one selector. The module's size block is NOT merged in here: DetailBuilder picks
/// <c>params.worn</c> or <c>params.held</c> by its host (D173), so a call can never read the other block by accident.
/// </summary>
public sealed record DetailCall(string Module, string Variant, string HostId, string Selector, int FromTier, JsonObject Params)
{
    /// <summary>
    /// The resolved children of this call (spec 3.7.3 item 6): <see cref="ModuleCall.Children"/> resolved at the same
    /// tier, recursively, by whoever resolved this call (IdiomResolver.For, the composers, the chassis and tag rows),
    /// with a child whose <see cref="FromTier"/> is above the tier left out exactly as a root call would be. Each child
    /// carries its parent's <see cref="HostId"/>, and its <see cref="Selector"/> names an anchor the PARENT MODULE
    /// publishes (an <c>a.segment</c>'s <c>seam.meridian.k</c> for its seam rivets, a roll's own edges for the stitch
    /// row beside it), never one of the host's: DetailBuilder (engine side) binds it to each placed parent instance's
    /// <c>ModuleInstance.Published</c> anchors, at most <see cref="GearGrammar.MaxChildDepth"/> deep, counted in the
    /// parent's budget.
    ///
    /// WHY ON THE RESOLVED CALL. The call grammar has <c>children</c> and the parsed ModuleCall keeps them, but
    /// DetailBuilder.Build takes only resolved calls; without this the children were lost between the two, and the
    /// builder (F2b) could not place an a.segment's seam rivets or a roll's stitch row without editing a frozen
    /// signature. An init-only addition beside spec 4.8's positional record, like ModuleCall.Children: every positional
    /// use of the record compiles unchanged, and a leaf call has the empty list.
    /// </summary>
    public IReadOnlyList<DetailCall> Children { get; init; } = [];
}

/// <summary>
/// A coverage selector of the layered armor (spec 3.8.1; RV4R-35: one grammar, parsed here): <c>&lt;region&gt;</c> or
/// <c>&lt;group&gt;</c> (<c>.X</c> authored right and mirrored, <c>.*</c> both sides), with an optional sub-span
/// <c>:&lt;s0&gt;-&lt;s1&gt;</c> in canonical s and an optional sub-arc <c>@&lt;th0&gt;..&lt;th1&gt;</c> in degrees; or
/// <c>part:&lt;part&gt;:&lt;s0&gt;-&lt;s1&gt;[@&lt;th0&gt;..&lt;th1&gt;]</c>, a span of one base part that may cross regions.
/// Whether the name exists and the span lies inside its region is LayerCoverage.Compile's check (armor, T91); this
/// record is only the parsed form.
/// </summary>
/// <param name="Name">The region, group or (when <paramref name="IsPart"/>) base part, without its side suffix.</param>
/// <param name="IsPart">True for the <c>part:</c> form.</param>
/// <param name="Side"><c>X</c>, <c>*</c>, <c>L</c> or <c>R</c> as written, or null for an unsided name.</param>
/// <param name="Span">The canonical s sub-span, or null for the whole region.</param>
/// <param name="Arc">The theta sub-arc in degrees, or null for the whole arc.</param>
public sealed record CoverSelector(string Name, bool IsPart, string? Side, (double S0, double S1)? Span, (double Th0, double Th1)? Arc);

/// <summary>
/// The one selector and call grammar (spec 3.7.3 for module calls, 3.8.1 for coverage). Foundation-owned; F2a fills
/// it. Every error is RETURNED with its text (never thrown, never logged), so the loaders turn each into one load
/// error naming its file and path (T54, T91, D21).
/// </summary>
public static class SelectorParser
{
    /// <summary>The index <see cref="ParseAt"/> returns for a <c>.last</c> segment (<c>edge.lower.last</c>): real
    /// indices are 0 or more, so the two never collide.</summary>
    public const int Last = -1;

    /// <summary>
    /// Parses one ModuleCall object (D172). Null with <paramref name="error"/> set for a call in any other shape: an
    /// unknown key, a missing <c>m</c>, a variant that is neither a word nor a tier rung, a host of another kind, a
    /// <c>from</c> outside 1-4, children nested deeper than <see cref="GearGrammar.MaxChildDepth"/>. Whether the module,
    /// the variant word and the anchor exist is the library's check at load (they need the rows), not the parser's.
    /// </summary>
    public static ModuleCall? ParseCall(JsonObject call, out string? error)
        => throw new NotImplementedException("SelectorParser.ParseCall is F2a's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>
    /// Parses a module selector (spec 3.7.3): <c>&lt;kind&gt;.&lt;name&gt;[.&lt;index&gt; | .last][.&lt;side&gt;]
    /// ["[" u0..u1 "," v0..v1 "]"]</c>, where kind is one of <see cref="GearGrammar.AnchorWords"/>, name may be dotted
    /// (<c>edge.blade.L</c>, <c>ring.arm.X.s0.18</c>), side is L, R or * and the window bounds the chart.
    /// <c>.last</c> returns <see cref="Last"/> as the index. Null with <paramref name="error"/> set otherwise.
    /// </summary>
    public static (string Kind, string Name, int? Index, string? Side, (double U0, double U1, double V0, double V1)? Window)?
        ParseAt(string at, out string? error)
        => throw new NotImplementedException("SelectorParser.ParseAt is F2a's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>
    /// Parses a coverage selector (spec 3.8.1) into a <see cref="CoverSelector"/>. Null with <paramref name="error"/>
    /// set for any other form (T91 compiles every selector the spec prints). An addition beside spec 4.8's two methods:
    /// RV4R-35 puts the coverage grammar in this parser, and LayerCoverage.Compile (armor) is its caller.
    /// </summary>
    public static CoverSelector? ParseCover(string selector, out string? error)
        => throw new NotImplementedException("SelectorParser.ParseCover is F2a's (people spec 14.1.3.1); F1c froze its signature");
}
