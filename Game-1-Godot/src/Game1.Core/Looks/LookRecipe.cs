using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

/// <summary>
/// One worn piece of a look (people spec 4.1).
/// <para><see cref="PieceId"/>: a humanoid-kit.json piece id after mirroring (".R"/".L" resolved), or a
/// "placeholder.&lt;slot&gt;" band (D21), which the piece builder makes and the kit does not hold.</para>
/// <para><see cref="Material"/>: a material-palette.json key for body, trim and hum surfaces (or the piece's fixed
/// material; "tabard.&lt;i&gt;" and "emblem.&lt;i&gt;" for the faction pieces); "" for hair, whose colour is the look's
/// hair tone, substituted at assembly (spec 5.5).</para>
/// <para><see cref="EquipSlot"/>: the equipment slot the piece came from ("" for hair, props and the tabard); it
/// selects the glint slot code baked into the piece's vertices.</para>
/// <para><see cref="Param"/>: "" or the placement parameters that change the piece's geometry (spec 5.4), each
/// "0.000" invariant, joined by ","; see <see cref="LookOutfit"/> for what each form contributes.</para>
/// <para>Revision 4 (spec 5.12.6, review 2 RV4R2-16; F2d): <see cref="Tier"/>, <see cref="Stratum"/> and
/// <see cref="Ply"/>, the three facts a LAYERED (or composed) piece carries and a legacy kit piece does not.</para>
/// </summary>
public sealed record LookPiece(string PieceId, string Material, int Layer, string Slot, string Surface,
                               string EquipSlot, string Param)
{
    /// <summary>
    /// The gear tier the piece was composed at, 1-4 (spec 3.7.8: tier is quality), or 0 for an UNTIERED piece - every
    /// legacy kit piece until AR8 retires the legacy path. Assembly reads it for the finish row (spec 5.12.6: the
    /// finish is written per (shading class, tier), never meshed) and packs it into CUSTOM3.g with the tiered flag
    /// (SurfaceChart.PackSubClassTier); a piece with Tier 0 keeps today's bytes exactly, so the legacy
    /// <c>[peoplehash]</c> lines hold (T83).
    ///
    /// WHY AN INIT PROPERTY AND NOT A POSITIONAL FIELD. Every legacy constructor call (the kit's own pieces, the race
    /// replacements, every test fixture) is then untouched and reads Tier 0, and the canonical text below names the
    /// three only when Tier is above 0, so no legacy look's MeshText, MeshKey or Hash moves (review 2: "written into the
    /// canonical text only when Tier &gt; 0"). The tier that selects the finish row is therefore in the look's MeshKey
    /// exactly when it changes a byte.
    /// </summary>
    public int Tier { get; init; }

    /// <summary>The stratum of a layered piece (one of GearGrammar.Strata: body, under, soft, mail, rigid, over, trim,
    /// worn; spec 3.8.2), "" on a legacy piece. A <c>mail</c> stratum reads the <c>mail</c> surface family whatever its
    /// metal (spec 3.7.10 byMaterial's note), so it reaches the per-vertex family byte.</summary>
    public string Stratum { get; init; } = "";

    /// <summary>The ply inside the stratum (0 the innermost), so two assets of one stratum (a breastplate and its
    /// plackart) order and key apart; 0 on a legacy piece.</summary>
    public int Ply { get; init; }

    /// <summary>
    /// The layered composition a LAYERED piece came from (AR1b; spec 4.8, RA fix 6): its slot's composed outfit, its own
    /// instance, and, once <see cref="LookOutfit"/> has finished the look, the one <see cref="LayeredLook"/> of the whole
    /// look. Null on every legacy piece. NON-CANONICAL by construction: it is in no KeyText, MeshText, FullText, MeshKey
    /// or Hash (the canonical text is the piece's id, material, slot, Param and tier, which the composition decided), and
    /// <see cref="LayerSource"/> compares equal to every other source, so a piece's equality and hash stay its canonical
    /// fields' and a cache keyed by pieces (the probe's mesh cache) never splits on it. It exists so the finishing step
    /// and the engine read the instance the composer made, never compose a second time (a second producer).
    /// </summary>
    public LayerSource? Source { get; init; }

    /// <summary>
    /// The piece's entry in the look's canonical text (spec 4.1): <c>id@material#equipSlot#param</c>, and for a tiered
    /// piece <c>#t&lt;tier&gt;:&lt;stratum&gt;:&lt;ply&gt;</c> after it. One writer, so MeshText and every cache key that
    /// names a piece agree on where the tier goes.
    /// </summary>
    public string KeyText()
        => Tier > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{PieceId}@{Material}#{EquipSlot}#{Param}#t{Tier}:{Stratum}:{Ply}")
            : $"{PieceId}@{Material}#{EquipSlot}#{Param}";
}

/// <summary>
/// One flair entry (D51; players only). Anchor "main" | "off" | "armor" | "accessory"; Kind "glyph" | "glint" |
/// "hum". Word: a DecorGlyphs.Glyph name (glyph), the rung as a digit (glint), a visual-rows key (hum). Level: the
/// notches (glyph); for a glint, the slot code of the equipment slot holding the rung (armor and accessory); 0
/// otherwise.
/// </summary>
public sealed record FlairItem(string Anchor, string Kind, string Word, int Level);

/// <summary>
/// Where a layered <see cref="LookPiece"/> came from (AR1b): its slot's <see cref="Outfit"/>, its <see cref="Instance"/>,
/// and the finished <see cref="Look"/> (null until LookOutfit has resolved the whole look). Derived data that rides a
/// piece, never part of its identity: every source equals every other (and hashes to 0), so a record that holds one keeps
/// the equality of its canonical fields.
/// </summary>
public sealed class LayerSource : IEquatable<LayerSource>
{
    public LayerSource(LayeredOutfit outfit, LayerInstance instance, LayeredLook? look)
    {
        Outfit = outfit;
        Instance = instance;
        Look = look;
    }

    public LayeredOutfit Outfit { get; }
    public LayerInstance Instance { get; }
    public LayeredLook? Look { get; }

    public bool Equals(LayerSource? other) => other is not null;
    public override bool Equals(object? obj) => obj is LayerSource;
    public override int GetHashCode() => 0;
}

/// <summary>
/// A whole look: gear, role and seed in, this out (people spec 4.1), in engine-free Game1.Core with no clock, no
/// RNG and no frame index. Two hashes (D55): <see cref="MeshKey"/> over everything baked into the worn mesh, so
/// identical outfits share one mesh whatever their flair, and <see cref="Hash"/> over everything, flair and mark
/// included - what a network would one day send.
/// </summary>
public sealed class LookRecipe
{
    public required int KitVersion { get; init; }
    /// <summary>
    /// Revision 3 (D90, D102): a races key of humanoid-kit.json; "planoman" for every player (D92) and, until NPC
    /// data carries a race (gap #22, D93), every villager. The canonical text names it for the four other races only,
    /// so a Planoman look's MeshText, MeshKey and Hash are exactly what they were before revision 3 (S3's inertness).
    /// An init property defaulting to Planoman rather than spec 4.1's "required": a look built by a caller that
    /// predates the races (a test's hand-made recipe) is then a Planoman look, which is what it always was, instead
    /// of a compile error in a file this task does not own.
    /// </summary>
    public string Race { get; init; } = KitCatalog.Planoman;
    /// <summary>slim | standard | broad (the race's builds; spec 3.1.10).</summary>
    public required string Build { get; init; }
    /// <summary>A head shape of the look's race: round | long | square for Planoman (spec 3.1.10 for the others).</summary>
    public required string Head { get; init; }
    /// <summary>An index into the race's tones.skin (the root ramp for Planoman).</summary>
    public required int SkinTone { get; init; }
    /// <summary>Revision 3 (D103): an index into the race's tones.accent, or -1 when the race has none (Planoman,
    /// the Solteria). Defaulted, not required, for the reason <see cref="Race"/> gives.</summary>
    public int AccentTone { get; init; } = -1;
    /// <summary>Revision 3 (spec 3.1.12 wingYield): the wings' rest turn, degrees out and back, while a listed piece
    /// is worn (a pauldron beside a Solteria blade); 0 for a body without wings or with no yielding piece.</summary>
    public float WingOutDeg { get; init; }
    public float WingBackDeg { get; init; }
    /// <summary>An index into the kit's tones.hair.</summary>
    public required int HairTone { get; init; }
    /// <summary>"#RRGGBB", already muted for villagers.</summary>
    public required string UnderlayerTint { get; init; }
    public required bool Muted { get; init; }
    public required float ArmSplayDeg { get; init; }
    /// <summary>Sorted: layer, then the visual-slot order, then PieceId ordinal.</summary>
    public required IReadOnlyList<LookPiece> Pieces { get; init; }
    /// <summary>Sorted: main, off, holster.</summary>
    public required IReadOnlyList<HeldLook> Held { get; init; }
    /// <summary>Empty when <see cref="Muted"/> (R6).</summary>
    public required IReadOnlyList<FlairItem> Flair { get; init; }
    public required bool Mark { get; init; }
    public required bool DevMarker { get; init; }
    public required IReadOnlyList<string> Notices { get; init; }

    private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Whether the canonical text names the race: for the four non-Planoman races only (D102, revision 3
    /// 4.1), exactly as their base and piece ids carry a race segment and Planoman's do not.</summary>
    private bool NamesRace => Race != KitCatalog.Planoman;

    /// <summary>What is baked into the worn mesh (spec 4.1's canonical text). Revision 3: "|race=" after the kit
    /// version and "|accent=" after the skin, for a non-Planoman race only, because the race selects the base body
    /// and the accent tone is substituted into it, so two looks that differ in either are two meshes.</summary>
    public string MeshText()
        => string.Create(CultureInfo.InvariantCulture,
               $"kit={KitVersion}{(NamesRace ? "|race=" + Race : "")}|build={Build}|head={Head}|skin={SkinTone}{(NamesRace ? "|accent=" + AccentTone.ToString(CultureInfo.InvariantCulture) : "")}|hair={HairTone}|under={UnderlayerTint}|muted={(Muted ? 1 : 0)}")
           + "|pieces=" + string.Join(",", Pieces.Select(p => p.KeyText()))
           + (ModsHash is { } mods ? "|mods=" + mods.ToString("x16", CultureInfo.InvariantCulture) : "");

    /// <summary>
    /// The modifier stack's segment of <see cref="MeshText"/> (FOLD_IN 3.3 item 4, task VS2m): the hash of what the stack
    /// moved on this look's worn pieces, or null when every resolution was identity. Written as
    /// <c>|mods=&lt;16 hex digits&gt;</c> after the pieces, the same text as <c>ModifierHash.Segment</c>, and ONLY when
    /// non-null - the rule BodyRecipe.SharpDeg (null default) and HeldLook's Grammar &gt; 0 already use - so a look the
    /// stack left alone, which is every look until the armor adapter (VS3a) sets this, keeps its MeshText, MeshKey and
    /// Hash byte for byte and every <c>[peoplehash]</c> line equals JC4's. In MeshText, not FullText alone, because a
    /// stack row moves a value baked into the worn mesh (a finish, a film, a bulk step), so two looks that differ only
    /// there are two meshes. An init property, not a positional field, for the reason <see cref="LookPiece.Tier"/> gives:
    /// every existing constructor call reads null. Build it with <see cref="ModsHashOf"/>.
    /// </summary>
    public ulong? ModsHash { get; init; }

    /// <summary>
    /// The <see cref="ModsHash"/> of a look's resolutions, in the caller's fixed order (the pieces' sorted order): null
    /// when every one is identity, so a look with no moved value writes no segment; otherwise FNV-1a 64 over each
    /// non-identity resolution's position and canonical text, the text behind its length so the stream parses one way
    /// only (PeopleCacheKey's rule: without the length, a character moved from one piece's text to the next would hash
    /// alike), and the position so one moved value on the gauntlet and the same on the boot are two keys.
    /// </summary>
    public static ulong? ModsHashOf(IEnumerable<Modifiers.Resolution> resolutions)
    {
        ArgumentNullException.ThrowIfNull(resolutions);
        var sb = new System.Text.StringBuilder();
        var i = 0;
        foreach (var r in resolutions)
        {
            if (!r.Identity)
                sb.Append(i.ToString(CultureInfo.InvariantCulture)).Append(':')
                  .Append(r.CanonicalText.Length.ToString(CultureInfo.InvariantCulture)).Append(':')
                  .Append(r.CanonicalText).Append(';');
            i++;
        }
        return sb.Length == 0 ? null : LookHash.Fnv1a64(sb.ToString());
    }

    /// <summary><see cref="MeshText"/> plus the splay, the wings' rest yield (revision 3, only when it is not zero,
    /// so a wingless look's text is unchanged), the held items, the flair, the mark and the dev marker. The wing yield
    /// is a pose of the rig, not a vertex of the worn mesh, so it rides FullText beside the splay.</summary>
    public string FullText()
        => MeshText()
           + "|splay=" + F(ArmSplayDeg)
           + (WingOutDeg != 0 || WingBackDeg != 0 ? "|wings=" + F(WingOutDeg) + "," + F(WingBackDeg) : "")
           // Each held entry's text is HeldLook.KeyText's, its one writer (review-2 note N3): the weapons track extends
           // that text in HeldLook.cs (its own file) and never edits this armor-owned one.
           + "|held=" + string.Join(",", Held.Select(h => h.KeyText()))
           + "|flair=" + string.Join(",", Flair.Select(f => string.Create(CultureInfo.InvariantCulture,
               $"{f.Anchor}:{f.Kind}:{f.Word}:{f.Level}")))
           + $"|mark={(Mark ? 1 : 0)}|dev={(DevMarker ? 1 : 0)}";

    public ulong MeshKey => LookHash.Fnv1a64(MeshText());
    public ulong Hash => LookHash.Fnv1a64(FullText());

    /// <summary>
    /// The layered look this recipe wears (spec 4.8; SC-A0's note for AR1b), or null for a look with no layered piece: a
    /// NON-canonical, derived field, read from the finished pieces' <see cref="LookPiece.Source"/> (LookOutfit set the one
    /// resolved look on every layered piece), never stored a second time, in no FullText, MeshKey or Hash. The engine
    /// reads each piece's instance through <see cref="LayeredLook.ByPiece"/>, never by re-composing.
    /// </summary>
    public LayeredLook? Layered => Pieces.Select(p => p.Source?.Look).FirstOrDefault(l => l is not null);
}

/// <summary>
/// One equipment slot's two materials, the inputs of spec 4.2 step 6 (the item's material and the family's base
/// material), handed to <see cref="LookOutfit"/> so a race's replacement piece (spec 3.1.12) is coloured by the very
/// rule its family's own pieces are: its fixed material, else the item's on a trim or hum surface, else the base.
/// </summary>
internal readonly record struct SlotMaterials(string Item, string Base);

/// <summary>
/// The race of a look, read the way every look function reads it (revision 3, D90, D92, D93): the block of a valid
/// non-Planoman race, its feature, always-worn and wing-yield rules. Planoman is G (D90), whose block restates
/// nothing, so it has no block here and every rule below is the identity for it: that is what keeps a Planoman look
/// byte-equal to revision 2's.
/// </summary>
internal static class LookRace
{
    /// <summary>The block of a valid race other than Planoman; null for Planoman and for a race the kit does not
    /// hold or refused (the look functions turn those into a notice and Planoman before they get here).</summary>
    public static KitRace? Block(KitCatalog kit, string race)
        => race != KitCatalog.Planoman && kit.Races.TryGetValue(race, out var r) && r.InvalidReason is null ? r : null;

    /// <summary>Whether a look may be composed on <paramref name="race"/>: Planoman always (G is the Planoman, even on a
    /// revision-2 kit with no races block), any other race only when the kit holds it and did not refuse it.</summary>
    public static bool IsValid(KitCatalog kit, string race) => race == KitCatalog.Planoman || Block(kit, race) is not null;

    /// <summary>
    /// The race's pieces for one option list (a feature layer's option, or the always list): each id expanded (".X"
    /// is both sides), each a kit piece the race owns, as a LookPiece with no equipment slot and no parameter. Its
    /// material is its own fixed one, else "": a skin or accent surface is substituted per look at assembly (the
    /// look's skin and accent tones, spec 5.5 revision 3), and a fixed surface bakes the race palette swatch the
    /// piece names (D103), so neither has a palette material. An id the kit lacks is one notice and nothing drawn.
    /// </summary>
    public static IEnumerable<LookPiece> Pieces(IEnumerable<string> ids, string what, LookContext ctx, List<string> notices)
    {
        foreach (var id in ids.SelectMany(KitCatalog.Expand))
        {
            if (!ctx.Kit.Pieces.TryGetValue(id, out var kp))
            {
                notices.Add($"[looks] {what} names piece '{id}', which humanoid-kit.json does not define; not drawn");
                continue;
            }
            yield return new LookPiece(id, kp.Material ?? "", kp.Layer, kp.Slot, kp.Surface, "", "");
        }
    }

    /// <summary>
    /// A weighted draw over an option table, cumulative in table order (the beard's rule, NpcLook): the option whose
    /// running weight first exceeds u x total, the last option when a last-ulp shortfall leaves none, and
    /// <paramref name="fallback"/> for an empty or all-zero table.
    /// </summary>
    public static string Weighted(double u, IReadOnlyDictionary<string, double> table, string fallback)
    {
        var total = table.Values.Sum(w => Math.Max(0, w));
        if (total <= 0) return fallback;
        var target = u * total;
        var acc = 0.0;
        string? last = null;
        foreach (var (name, w) in table)
        {
            acc += Math.Max(0, w);
            last = name;
            if (target < acc) return name;
        }
        return last ?? fallback;
    }

    /// <summary>
    /// Spec 3.1.12 wingYield: while any listed piece is in the finished look, the wings rest OutDeg out and BackDeg
    /// back, so a pauldron and a blade never meet; (0, 0) otherwise and for a race without the rule. Read from the
    /// FINISHED pieces, after the hide rules, because a hidden pauldron is not drawn and needs no room.
    /// </summary>
    public static (float Out, float Back) WingYield(KitRace? race, IReadOnlyList<LookPiece> finished)
    {
        if (race?.Fit?.WingYield is not { } y) return (0f, 0f);
        var listed = y.Pieces.SelectMany(KitCatalog.Expand).ToHashSet(StringComparer.Ordinal);
        return finished.Any(p => listed.Contains(p.PieceId)) ? ((float)y.OutDeg, (float)y.BackDeg) : (0f, 0f);
    }
}

/// <summary>
/// The steps PlayerLook and NpcLook share once each has listed its pieces (spec 4.4 steps 4, 5 and 8; 4.5 step 8):
/// the race's replacements, the hide rules, the placement parameters and the sort. One implementation, so a player
/// and a villager wearing the same pieces get byte-identical piece entries and therefore share cached piece meshes.
///
/// THE PLACEMENT PARAMETERS (spec 5.4, D72). A piece whose geometry depends on what is worn under it carries,
/// in <see cref="LookPiece.Param"/>, the numbers the piece builder (W1c) needs to place it, one value per
/// dependent form IN THE PIECE'S FORM ORDER, each rounded to 0.001 plan units:
/// <list type="bullet">
/// <item>a shell of layer 2 or above: t_under, the largest t of any present shell of a lower layer on its base part
///   over its span (its effective t is max(t, t_under + tMin), spec 3.1.3);</item>
/// <item>a band: t_out at its s (its uniform t is t_out + d);</item>
/// <item>a part, pad or membrane on a seat: t_out at the seat's s, or the largest over its span;</item>
/// <item>seated studs: one t_out per stud, at s0 + k ds (each stud seats on its own spot);</item>
/// <item>a loft through seats (revision 3): one t_out per seated control point, in ctrl order (each point seats on
///   its own spot; a plain [x, y, z] point adds nothing);</item>
/// <item>a tube: t_outMax over its span on the bone's part;</item>
/// <item>a panel: t_out at its top, then the hinge offset that keeps its inner face standoff outside every present
///   leg shell at every height it spans (spec 3.1.5 PN, D89, O10C-3);</item>
/// <item>a part on a panel's edge (a hem): its host panel's two values, so the hem follows the panel.</item>
/// </list>
/// Forms placed by an anchor, a joint or an absolute centre, cuts, and layer-0/1 shells add nothing; a piece with
/// no dependent form has Param "". t_out at s on a base part is the largest effective t of any present, unhidden
/// shell or band of a lower layer than the piece covering s (a band counts with its own t), 0 when there is none.
///
/// REVISION 3 (S3): the arithmetic runs on the look's RACE. The leg is the race's composed leg (RaceTree's steps,
/// spec 3.1.10), the limb factor the race's build's; every s and body height a piece WITHOUT a race owner was
/// authored with is first carried from the canonical body to this one by RaceTree.Canon (D100 rules 1 and 2), so a
/// knee band and a robe hem land where the builder will put them; and a leg panel's hinge clears the leg shells as
/// they stand in the rig's rest crouch, posed by RaceTree.RestTurn (D108), because the builder hangs the panel
/// vertical at rest by the inverse of the same turn. A race-owned piece is authored on its own body and is never
/// mapped (spec 3.1.5). Without a canon block and a restLeg (the shipped kit until S7a) every map and turn is the
/// identity and Planoman's numbers are computed by exactly the old expressions, so its Params do not move.
/// </summary>
internal static class LookOutfit
{
    /// <summary>A Planoman outfit: <see cref="Finish(IEnumerable{LookPiece}, string, string, LookContext, string?, IReadOnlyDictionary{string, SlotMaterials}?)"/>
    /// with Planoman's race. Kept as the one PUBLIC method of this name (the race overload is internal), because the
    /// visual suite reaches it by reflection by name alone, which two public overloads would make ambiguous.</summary>
    public static IReadOnlyList<LookPiece> Finish(IEnumerable<LookPiece> candidates, string build, LookContext ctx)
        => Finish(candidates, KitCatalog.Planoman, build, ctx);

    /// <summary>
    /// Revision 3 (spec 4.4 step 4, 4.5 step 8): (1) the race's fit.replace, one pass over the listed pieces, each
    /// replacement in its own fixed material or coloured by the slot rule (<see cref="SlotMaterials"/>), a worn
    /// prop's replacement in the prop's material (spec 3.1.12); (2) the kit's hide rules and the race's fit.hide
    /// together to ONE fixed point; (3) each kept piece's placement parameters on the race's body; (4) the sort.
    /// A piece listed twice keeps its first entry. Pieces not in the kit (placeholders) are never replaced or hidden
    /// and have no parameters. <paramref name="head"/> is the look's head shape (null: the race's first; the leg, the
    /// bone-s map and the height map below the neck do not depend on it). An unknown race is read as Planoman: the
    /// look functions have already turned it into a notice, and this function returns pieces, never notices.
    /// </summary>
    internal static IReadOnlyList<LookPiece> Finish(IEnumerable<LookPiece> candidates, string race, string build, LookContext ctx,
                                                    string? head = null, IReadOnlyDictionary<string, SlotMaterials>? slotMaterials = null)
    {
        // Revision 4 (AR1b): a look that wears a layered piece takes the layered branch; every other look runs the
        // revision-3 steps exactly as before (the same calls on the same list), so every legacy look is byte-equal.
        // WHY A BRANCH INSIDE, NOT A NEW OVERLOAD: four reflection sites reach this method by name and arity (fact 160,
        // RV4R2-20), so its signature never changes and no second method of this name is added.
        var all = candidates as IReadOnlyList<LookPiece> ?? candidates.ToList();
        if (all.Any(p => p.Source is not null)) return FinishLayered(all, race, build, ctx, head, slotMaterials);
        return FinishCore(all, race, build, ctx, head, slotMaterials, null, null);
    }

    /// <summary>
    /// Spec 4.8's LookOutfit.Finish for layered pieces (AR1b): every slot's composed outfit is resolved ONCE
    /// (<see cref="GearLayers.Resolve"/>: ResolveSlots, then derived and semantic visibility), each present layered piece
    /// gets its placement in Param (<see cref="LayerPlacementOf"/>: the theta keys per loft station, the hinges, the hem
    /// parts and the detail hash; NO exposure, D177) and carries the resolved look; a layered piece the look hides is
    /// dropped. The revision-3 pieces the look still wears (hair, beard, the race's features, the faction emblems, the
    /// accessories, a placeholder) run the revision-3 steps, with the layered hiders' kit targets hidden (a hood worn up
    /// hides hair) and their seats standing on the layered surface (D183: an emblem sits on the tabard, never inside a
    /// cuirass). Internal under its own name, so none of the four reflection sites can see it (RV4R2-20).
    /// </summary>
    internal static IReadOnlyList<LookPiece> FinishLayered(IReadOnlyList<LookPiece> all, string race, string build, LookContext ctx,
                                                           string? head, IReadOnlyDictionary<string, SlotMaterials>? slotMaterials)
    {
        var catalog = ctx.Layers as GearLayersCatalog
                      ?? throw new InvalidOperationException("a layered piece reached LookOutfit.Finish without a loaded GearLayersCatalog in the context");
        var cfg = catalog.Config;
        var outfits = new List<LayeredOutfit>();
        foreach (var p in all)
            if (p.Source is { } src && !outfits.Any(o => ReferenceEquals(o, src.Outfit))) outfits.Add(src.Outfit);
        var look = GearLayers.Resolve(outfits, cfg);
        var layered = new List<LookPiece>();
        foreach (var p in all)
        {
            if (p.Source is not { } src || layered.Any(q => q.PieceId == p.PieceId)) continue;
            if (look.ByPiece(p.PieceId) is not { } inst) continue;
            layered.Add(p with
            {
                Param = LayerPlacementOf(inst, look, cfg).Format(),
                Ply = inst.Ply,
                Source = new LayerSource(src.Outfit, inst, look),
            });
        }
        var legacy = FinishCore(all.Where(p => p.Source is null).ToList(), race, build, ctx, head, slotMaterials, look,
                                StrataPlacer.SemanticKitTargets(look, cfg));
        return Sort(legacy.Concat(layered), ctx.Kit.VisualSlots);
    }

    /// <summary>
    /// What a layered piece's recipe carries (spec 4.8; RA fixes 3, 5, 15; request AR/2 and AR/4, served by ARfix2): the
    /// loft stations every kind stands on, each hang side's hinge offset, the hem parts, and the hash of both detail lists.
    /// Own-outfit data plus what lies UNDER the asset (which the asset must stand on), never exposure (D177). Everything
    /// the builder needs about what lies beneath reaches it here, because <c>LayerBuilder.BuildForms</c> has no look (D177,
    /// the piece key). The rules, each StrataPlacer's (one home, beside the algebra):
    /// <list type="bullet">
    /// <item>a shell, patch, cop, head shell, band or lame stack: EVERY station (<see cref="StrataPlacer.Stations"/>), round
    /// stack or not, each keyed by <see cref="StrataPlacer.EnvelopeKeys"/> over its window to the neighbouring stations.
    /// Before, the writer cleared the stations when no key varied with theta, but a round stack is not a bare one (the
    /// hauberk over a round arming coat stands at 0.026, not 0.010 over skin), and it wrote none for a band (a belt over
    /// bare skin is buried in the coat) or a lame stack. The builder writes a shell's theta keys only where they vary, so a
    /// round stack still meshes with no <c>thetaT</c>;</item>
    /// <item>a hang: one station on its hanger's part at the hanger's LOWER EDGE (<see cref="StrataPlacer.HangerEdge"/>),
    /// its keys the t UNDER the hang there (<see cref="StrataPlacer.TClear"/> at the hang's ord and ply; the builder's
    /// <c>LayerThickness.Under</c> reads a hang's keys so), so the panel's top tucks under its hanger and seals on the stack
    /// below it (C-3) instead of on the row's authored top;</item>
    /// <item>a strap or a drape: a station at every point the builder seats it at (<see cref="StrataPlacer.SeatStations"/>),
    /// so a flank strap lies on the cuirass, never at skin level inside it;</item>
    /// <item>a hang's hinges: <see cref="StrataPlacer.HingeOffset"/> per side (D72's stack under the panel, and request
    /// AR/4's reach of every lower hang beside it, so the tassets clear the mail skirt).</item>
    /// </list>
    /// LayerBuilderTests.WriterAgrees types this equal to AR2a's bench (LayeredBench.Placement), the contract the builder
    /// is tested against.
    /// </summary>
    internal static LayerPlacement LayerPlacementOf(LayerInstance inst, LayeredLook look, GearLayersConfig cfg)
    {
        var stations = new List<ThetaStation>();
        if (inst.Kind is "shell" or "patch" or "cop" or "headShell" or "band" or "lames")
            foreach (var group in StrataPlacer.Stations(inst, cfg).GroupBy(x => x.Part, StringComparer.Ordinal))
            {
                var ss = group.Select(x => x.S).ToList();
                // One cache of the stack under the asset per part: neighbouring windows share their ends.
                var grid = new Dictionary<(double S, double Theta), double>();
                for (var i = 0; i < ss.Count; i++)
                    stations.Add(new ThetaStation(group.Key, ss[i],
                        StrataPlacer.EnvelopeKeys(look, inst, group.Key, ss[i], i > 0 ? ss[i - 1] : ss[i], i + 1 < ss.Count ? ss[i + 1] : ss[i], cfg, grid)));
            }
        if (inst.Kind == "hang" && StrataPlacer.HangerEdge(look, inst) is { } edge)
        {
            var step = cfg.Layering.Sector.ThetaStepDeg;
            var keys = Enumerable.Range(0, (int)Math.Round(360 / step))
                .Select(k => (k * step, StrataPlacer.TClear(look, edge.Part, edge.S, k * step, inst.Ord, inst.Ply))).ToList();
            stations.Add(new ThetaStation(edge.Part, edge.S, keys));
        }
        if (inst.Kind is "strap" or "drape") stations.AddRange(StrataPlacer.SeatStations(look, inst, cfg));
        var hinges = new List<(double, double)>();
        if (inst.Kind == "hang" && inst.Params["sides"] is JsonArray sides)
            foreach (var node in sides)
            {
                if (node is not JsonValue v || !GradeRung.TryNumber(v, out var side)) continue;
                hinges.Add((side, StrataPlacer.HingeOffset(look, inst, side, cfg)));
            }
        var text = string.Join("\n", inst.Details.Select(ArmorSentence.CallText)) + "\n#\n"
                   + string.Join("\n", inst.EdgeKit.Select(ArmorSentence.CallText));
        return new LayerPlacement(stations, hinges, inst.HemParts.OrderBy(h => h, StringComparer.Ordinal).ToList(),
                                  LookHash.Fnv1a64(text));
    }

    /// <summary>
    /// Revision 3's steps (spec 4.4 step 4, 4.5 step 8), the body <see cref="Finish(IEnumerable{LookPiece}, string, string, LookContext, string?, IReadOnlyDictionary{string, SlotMaterials}?)"/>
    /// has always run. With a layered look (AR1b, only on the layered branch): <paramref name="kitTargets"/>, the layered
    /// hiders' kit targets, are hidden among the kit pieces too, and every seat stands on the outermost surface of the
    /// layered look as well as of the kit pieces (<see cref="Placer"/>). With neither, it is exactly the old body.
    /// </summary>
    private static IReadOnlyList<LookPiece> FinishCore(IReadOnlyList<LookPiece> candidates, string race, string build, LookContext ctx,
                                                       string? head, IReadOnlyDictionary<string, SlotMaterials>? slotMaterials,
                                                       LayeredLook? layeredLook, IReadOnlyList<string>? kitTargets)
    {
        var kit = ctx.Kit;
        if (!LookRace.IsValid(kit, race)) race = KitCatalog.Planoman;
        var block = LookRace.Block(kit, race);
        var unique = Unique(candidates);
        if (block?.Fit is { } fit) unique = Unique(Replace(unique, fit, kit, slotMaterials));

        var hidden = HiddenAmong(kit, unique.Select(p => p.PieceId), block?.Fit?.Hide);
        if (kitTargets is { Count: > 0 })
        {
            var more = new HashSet<string>(hidden, StringComparer.Ordinal);
            foreach (var p in unique)
                if (kit.Pieces.TryGetValue(p.PieceId, out var kp) && kitTargets.Any(t => KitCatalog.Matches(t, kp))) more.Add(p.PieceId);
            hidden = more;
        }
        var kept = unique.Where(p => !hidden.Contains(p.PieceId)).ToList();

        var heads = RaceTree.HeadsOf(kit, race);
        var lookHead = head is not null && heads.Contains(head, StringComparer.Ordinal) ? head : heads.Count > 0 ? heads[0] : kit.Player.Head;
        var present = kept.Where(p => kit.Pieces.ContainsKey(p.PieceId)).Select(p => kit.Pieces[p.PieceId]).ToArray();
        var placer = new Placer(present, race, build, lookHead, ctx) { Layered = layeredLook };
        var withParams = kept.Select(p => kit.Pieces.TryGetValue(p.PieceId, out var kp) ? p with { Param = placer.ParamOf(kp) } : p);

        return Sort(withParams, kit.VisualSlots);
    }

    private static List<LookPiece> Unique(IEnumerable<LookPiece> pieces)
    {
        var unique = new List<LookPiece>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in pieces)
            if (seen.Add(p.PieceId)) unique.Add(p);
        return unique;
    }

    /// <summary>
    /// Spec 3.1.12 replace, ONE pass (a replacement is never replaced again, so a list that keeps its own key, the
    /// Arval's cap.soft to [cap.soft, arval.cap.cranium], cannot loop): each piece becomes what KitLints.WornAs says
    /// the race wears in its place (the one reading of the map, shared with the race lints), nothing for a null.
    /// A replacement takes its slot, layer, group and surface from its kit piece (the catalog gave it the replaced
    /// piece's where the file did not restate them, D84) and the replaced piece's equipment slot (so an armor glint
    /// still finds its slot). Its colour: its own fixed material; else, on a worn prop (prop.*, not an item, spec
    /// 3.3), the prop's material; else, on an item's slot, spec 4.2 step 6 over the slot's materials; else the
    /// replaced piece's material. A skin, accent or hair surface is substituted per look and carries "".
    /// </summary>
    private static IEnumerable<LookPiece> Replace(IEnumerable<LookPiece> pieces, KitRaceFit fit, KitCatalog kit,
                                                  IReadOnlyDictionary<string, SlotMaterials>? slotMaterials)
    {
        foreach (var p in pieces)
        {
            if (!kit.Pieces.ContainsKey(p.PieceId))
            {
                yield return p;
                continue;
            }
            var worn = KitLints.WornAs(fit, p.PieceId);
            if (worn.Count == 1 && worn[0] == p.PieceId)
            {
                yield return p;
                continue;
            }
            foreach (var id in worn)
            {
                if (id == p.PieceId)
                {
                    yield return p;
                    continue;
                }
                // The race lints refuse a fit naming a missing piece, so a miss here is a refused kit's leftover.
                if (!kit.Pieces.TryGetValue(id, out var r)) continue;
                yield return new LookPiece(id, ReplacementMaterial(r, p, slotMaterials), r.Layer, r.Slot, r.Surface, p.EquipSlot, "");
            }
        }
    }

    private static string ReplacementMaterial(KitPiece r, LookPiece replaced, IReadOnlyDictionary<string, SlotMaterials>? slotMaterials)
    {
        if (r.Material is { } own) return own;
        if (r.Surface is "skin" or "accent" or "hair") return "";
        if (replaced.PieceId.StartsWith("prop.", StringComparison.Ordinal)) return replaced.Material;
        if (replaced.EquipSlot.Length > 0 && slotMaterials is not null && slotMaterials.TryGetValue(replaced.EquipSlot, out var m))
            return r.Surface is "trim" or "hum" ? m.Item : m.Base == "item" ? m.Item : m.Base;
        return replaced.Material;
    }

    /// <summary>
    /// Spec 3.1.8's fixed point over the kit's hide rules and, revision 3, the race's fit.hide evaluated WITH them
    /// (spec 3.1.12: "to the same fixed point"), never one set after the other, so list order and rule order never
    /// matter (T26). Without race rules it is the kit's own HiddenAmong, the one implementation every Planoman look
    /// has always used. With them, the same rounds run over the union (KitCatalog.cs is not this task's file, so the
    /// catalog's method cannot take the extra rules): each round hides what the previous round's unhidden pieces
    /// hide, until a round changes nothing. The catalog refused every race rule that names nothing or closes a cycle
    /// with the kit's, so the rounds settle; the cap is a guard a valid kit never reaches.
    /// </summary>
    internal static IReadOnlySet<string> HiddenAmong(KitCatalog kit, IEnumerable<string> present, IReadOnlyList<KitHideRule>? raceRules)
    {
        var extra = (raceRules ?? Array.Empty<KitHideRule>()).Where(r => r.InvalidReason is null).ToArray();
        if (extra.Length == 0) return kit.HiddenAmong(present);
        var ids = present.Distinct(StringComparer.Ordinal).Where(kit.Pieces.ContainsKey).ToArray();
        var rules = kit.HideRules.Where(r => r.InvalidReason is null).Concat(extra).ToArray();
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        for (var round = 0; round <= ids.Length; round++)
        {
            var next = new HashSet<string>(StringComparer.Ordinal);
            foreach (var hiderId in ids)
            {
                if (hidden.Contains(hiderId)) continue;
                var hider = kit.Pieces[hiderId];
                foreach (var rule in rules)
                {
                    if (!KitCatalog.Matches(rule.Hider, hider)) continue;
                    foreach (var id in ids)
                        if (id != hiderId && rule.Hides.Any(sel => KitCatalog.Matches(sel, kit.Pieces[id]))) next.Add(id);
                }
            }
            if (next.SetEquals(hidden)) break;
            hidden = next;
        }
        return hidden;
    }

    /// <summary>Spec 4.1's piece order: layer, then the visual-slot order (an unknown slot after every known one),
    /// then PieceId ordinal. A total order on distinct ids, so the result never depends on the input order.</summary>
    public static IReadOnlyList<LookPiece> Sort(IEnumerable<LookPiece> pieces, IReadOnlyList<string> slotOrder)
    {
        int SlotIndex(string slot)
        {
            for (var i = 0; i < slotOrder.Count; i++)
                if (slotOrder[i] == slot) return i;
            return slotOrder.Count;
        }
        return pieces.OrderBy(p => p.Layer).ThenBy(p => SlotIndex(p.Slot)).ThenBy(p => p.PieceId, StringComparer.Ordinal).ToArray();
    }

    /// <summary>"main", "off", "holster" - the held order of spec 4.1.</summary>
    public static IReadOnlyList<HeldLook> SortHeld(IEnumerable<HeldLook> held)
    {
        static int Rank(string hand) => hand switch { "main" => 0, "off" => 1, "holster" => 2, _ => 3 };
        return held.OrderBy(h => Rank(h.Hand)).ThenBy(h => h.Family, StringComparer.Ordinal).ToArray();
    }

    /// <summary>A placement value as it goes into a key: rounded to 0.001 and never "-0.000". The legacy kit's Param
    /// (<c>ParamOf</c>), a coverage's text and the layered structure key read it; the LAYERED placement text reads
    /// <see cref="PL"/>.</summary>
    public static string P(double v) => (Math.Round(v, 3, MidpointRounding.AwayFromZero) + 0.0).ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>
    /// A LAYERED placement value as it goes into a layered piece's Param (<see cref="LayerPlacement.Format"/>) and a dome's
    /// written centre: rounded to 0.00001 and written with at least three decimals and at most five (<c>0.000##</c>), never
    /// "-0.000". WHY FIVE (W4, PLAN review4 2.1 "parameters print at 4-5 decimals"): the thin method's steps are
    /// 0.002-0.006 (PROPOSAL 3.3), and at three decimals a key rounds by up to 0.0005, a quarter of the thinnest step, so
    /// review3's thin settings flattened (PROPOSAL RC3: "placement keys at three decimals flattened"; a 0.0035 stack
    /// written 0.004). At five the error is at most 0.000005, a quarter of a percent of that step. WHY "AT LEAST THREE":
    /// every value on the old 0.001 grid is written byte for byte as before, so a Param moves only where a value really
    /// had digits past the third. WHY NOT <see cref="P"/>: P is also the legacy kit's Param, whose bytes the Legacy
    /// switch keeps (the people hash at Legacy), and a key text other rows own.
    /// </summary>
    public static string PL(double v) => (Math.Round(v, 5, MidpointRounding.AwayFromZero) + 0.0).ToString("0.000##", CultureInfo.InvariantCulture);

    /// <summary>
    /// The race's body as Compose builds it, without step 6 (the build): G deep-copied, then the race's delta, hang,
    /// head and posture (RaceTree's own public steps, in spec 3.1.10's order). The placer reads only the leg from it,
    /// and of the build's three effects on a leg two cannot change a placement value: the fit is the plan-to-tile
    /// scale (every value here is in plan units), and legZ translates every leg control by one z, which moves the
    /// whole leg and every surface on it alike, so each hinge DIFFERENCE is unchanged. The third, the limb factor on
    /// the profile, the placer applies itself exactly as before revision 3. So Planoman's leg is read as the very
    /// numbers kit.Base holds (steps 2, 3 and 5 are empty for G and step 4 writes the head alone), and its Params are
    /// computed by the same expressions, bit for bit.
    /// </summary>
    internal static JsonObject UnbuiltRow(KitCatalog kit, string race, string head)
    {
        var row = kit.BaseCopy();
        RaceTree.ApplyDelta(row, kit, race);
        RaceTree.ApplyHang(row, kit, race);
        RaceTree.ApplyHead(row, kit, race, head);
        RaceTree.ApplyPosture(row, kit, race);
        return row;
    }

    /// <summary>The t_out arithmetic of spec 5.4 over one outfit's present (unhidden) pieces, on one race's body.</summary>
    internal sealed class Placer
    {
        private readonly KitPiece[] _present;
        private readonly LookContext _ctx;
        private readonly double _limb;
        private readonly LegGeometry _leg;
        private readonly CanonMap _canon;
        private readonly KitRestLeg? _restLeg;

        /// <summary>
        /// The layered look the seats also stand on (AR1b, D183), or null on every legacy look (then every value below is
        /// computed exactly as before). A seated part (a faction emblem, an accessory, the Solteria's wing mount) reads
        /// the larger of the kit pieces' t_out and the layered look's (<see cref="StrataPlacer.TClear"/> over every
        /// stratum and ply, at the seat's canonical s and the angle its <c>dir</c> faces), so an emblem sits on the
        /// tabard and never inside a cuirass, and on a plate's ridges, never between them (request AR/3, ARfix2).
        /// </summary>
        public LayeredLook? Layered { get; init; }

        /// <summary>The layered t_out under a seat over [s0, s1] (canonical s, as the coverage is authored) facing
        /// <paramref name="theta"/>: the largest at the span's ends and at every 0.01 between (the layered keys are
        /// piecewise smooth, so a fine fixed grid of the canonical span is deterministic and close); 0 with no layered
        /// look.</summary>
        private double LayeredTOut(string part, double s0, double s1, double theta)
        {
            if (Layered is null) return 0;
            var best = 0.0;
            var n = Math.Max(1, (int)Math.Ceiling((s1 - s0) / 0.01));
            for (var k = 0; k <= n; k++)
                best = Math.Max(best, StrataPlacer.TClear(Layered, part, s0 + (s1 - s0) * k / n, theta, StrataPlacer.AllStrata, 0));
            return best;
        }

        /// <summary>The angle a seat's <c>dir</c> faces round its part (spec 3.8.1: torso 0 front, 90 right, 180 back, 270
        /// left; a limb's outer face 90): a word, or the direction vector's angle in the xz plane.</summary>
        private static double ThetaOf(string dirWord, KitVec dir) => dirWord switch
        {
            "front" => 0, "right" or "out" or "outer" => 90, "back" => 180, "left" or "in" or "inner" => 270,
            _ => (Math.Atan2(dir.Z, dir.X) * 180 / Math.PI + 360) % 360,
        };

        public Placer(KitPiece[] present, string race, string build, string head, LookContext ctx)
        {
            _present = present;
            _ctx = ctx;
            var builds = RaceTree.BuildsOf(ctx.Kit, race);
            var known = builds.TryGetValue(build, out var b);
            _limb = known ? b!.Limb : 1.0;
            _leg = LegGeometry.For(UnbuiltRow(ctx.Kit, race, head));
            // An unknown build has no landmarks and no rest crouch: the identity, rather than an exception from a
            // look function that must never throw (spec 4.6). The look functions only pass builds the race has.
            _canon = known ? RaceTree.Canon(ctx.Kit, race, build, head) : CanonMap.Identity;
            var rest = known ? b!.RestLeg : null;
            // A rest crouch of exactly zero is the identity turn; reading it as absent keeps the arithmetic on the
            // straight-leg path, the same expressions as before revision 3 (the toy fixture's root builds write zeros).
            _restLeg = rest is { HipFwdDeg: 0, HipOutDeg: 0, KneeFwdDeg: 0, KneeOutDeg: 0 } ? null : rest;
        }

        /// <summary>A form's base part with the piece's side resolved: "arm.X" on an L piece is "arm.L".</summary>
        private static string Resolve(string part, KitPiece p)
            => part.EndsWith(".X", StringComparison.Ordinal) ? part[..^1] + (p.Side.Length > 0 ? p.Side : "R") : part;

        /// <summary>The base part a tube's bone drives: the spine bone carries the torso loft; every other bone's
        /// loft has the bone's own id (spec 3.1.1).</summary>
        private static string PartOfBone(string bone) => bone == "spine" ? "torso" : bone;

        /// <summary>The bone a base part's s runs along, for D100's bone-s map: the torso loft follows the spine and
        /// the arm and leg lofts their own bones; any other part (the neck, a blob, a ctrl loft) is never mapped.</summary>
        private static string? BoneOfPart(string part)
            => part == "torso" ? "spine"
             : part.StartsWith("arm.", StringComparison.Ordinal) || part.StartsWith("leg.", StringComparison.Ordinal) ? part
             : null;

        /// <summary>D100 rule 1: an s that <paramref name="owner"/> authored on <paramref name="part"/>, carried to this
        /// body. The identity for a race-owned piece (authored on its own body, spec 3.1.5), for a part that is not on
        /// a mapped bone, and whenever the map is the identity, which returns the very double it was given.</summary>
        private double S(KitPiece owner, string part, double s)
            => owner.Race is null && !_canon.IsIdentity && BoneOfPart(part) is { } bone ? _canon.BoneS(bone, s) : s;

        public string ParamOf(KitPiece p)
        {
            var values = new List<double>();
            foreach (var f in p.Forms)
            {
                switch (f.Kind)
                {
                    case KitFormKind.Shell when p.Layer >= 2:
                    {
                        var part = Resolve(f.Base, p);
                        values.Add(TOut(part, S(p, part, f.S0), S(p, part, f.S1), p.Layer));
                        break;
                    }
                    case KitFormKind.Band:
                    {
                        var part = Resolve(f.Base, p);
                        values.Add(TOutAt(part, S(p, part, f.BandS), p.Layer));
                        break;
                    }
                    case KitFormKind.Tube:
                    {
                        var part = PartOfBone(Resolve(f.Bone, p));
                        values.Add(TOut(part, S(p, part, f.S0), S(p, part, f.S1), p.Layer));
                        break;
                    }
                    case KitFormKind.Panel:
                    {
                        var (tTop, hinge) = Panel(f, p);
                        values.Add(tTop);
                        values.Add(hinge);
                        break;
                    }
                    case KitFormKind.Studs when f.Place is { Mode: "seat" } seat:
                    {
                        var ds = f.Json.TryGetPropertyValue("ds", out var dn) && dn is JsonValue dv && GradeRung.TryNumber(dv, out var dsv) ? dsv : 0;
                        var part = Resolve(seat.Target, p);
                        for (var k = 0; k < f.StudCount; k++)
                            values.Add(TOutAt(part, S(p, part, seat.S0 + k * ds), p.Layer));
                        break;
                    }
                    case KitFormKind.Pad or KitFormKind.Part when f.Place is { Mode: "seat" } seat:
                    {
                        var part = Resolve(seat.Target, p);
                        var t = TOut(part, S(p, part, seat.S0), S(p, part, seat.S1), p.Layer);
                        if (Layered is not null) t = Math.Max(t, LayeredTOut(part, seat.S0, seat.S1, ThetaOf(seat.DirWord, seat.Dir)));
                        values.Add(t);
                        break;
                    }
                    case KitFormKind.Part when f.Place is null && !f.PartKind.StartsWith("gen:", StringComparison.Ordinal)
                                               && f.Json["ctrl"] is JsonArray ctrl:
                    {
                        // Spec 3.1.5 revision 3, "an L may list seats as its control points" (the Solteria wing mount's
                        // yoke and struts, the Versyn harness straps): each seated point stands on the outermost present
                        // surface, so it needs its own t_out, exactly as a seated part does - one value per seat, in ctrl
                        // order, the order PieceBuilder's AbsolutePart reads them. Without these the builder read 0 for
                        // every seat and laid the mount and the harness on the bare skin UNDER any coat or cuirass,
                        // undoing D94's "seated on the outermost present back surface" (S8b's finding). A plain [x, y, z]
                        // point is absolute and adds nothing; a generator's ctrl is never seated (the builder does not
                        // expand it), so it is skipped here as there.
                        foreach (var point in ctrl)
                        {
                            if (point is not JsonObject sp || sp["seat"] is not JsonObject seatAt) continue;
                            var part = Resolve(seatAt["part"]!.GetValue<string>(), p);
                            var (s0, s1) = SeatSpan(seatAt["s"]);
                            values.Add(TOut(part, S(p, part, s0), S(p, part, s1), p.Layer));
                        }
                        break;
                    }
                    case KitFormKind.Part when f.Place is { Mode: "panelEdge" } edge:
                    {
                        var hostId = Resolve(edge.Target, p);
                        if (_ctx.Kit.Pieces.TryGetValue(hostId, out var host)
                            && host.Forms.FirstOrDefault(h => h.Kind == KitFormKind.Panel) is { } hostPanel)
                        {
                            var (tTop, hinge) = Panel(hostPanel, host);
                            values.Add(tTop);
                            values.Add(hinge);
                        }
                        break;
                    }
                }
            }
            return values.Count == 0 ? "" : string.Join(",", values.Select(P));
        }

        /// <summary>A seated control point's s: one number, or a span [s0, s1] (spec 3.1.5 Seat). The catalog checked
        /// the grammar when it loaded (a malformed seat refuses the piece, so it never reaches a look); the number is
        /// read through GradeRung.TryNumber so an integer-backed node (a fixture built in code) reads as well.</summary>
        private static (double S0, double S1) SeatSpan(JsonNode? s)
        {
            static double Num(JsonNode? n) => n is JsonValue v && GradeRung.TryNumber(v, out var d) ? d : 0;
            return s is JsonArray span ? (Num(span[0]), Num(span[1])) : (Num(s), Num(s));
        }

        /// <summary>The shells and bands of a lower layer than <paramref name="belowLayer"/> on <paramref name="part"/>.</summary>
        private IEnumerable<(KitPiece Piece, KitForm Form)> Under(string part, int belowLayer)
        {
            foreach (var q in _present)
            {
                if (q.Layer >= belowLayer) continue;
                foreach (var f in q.Forms)
                    if (f.Kind is KitFormKind.Shell or KitFormKind.Band && Resolve(f.Base, q) == part)
                        yield return (q, f);
            }
        }

        /// <summary>A shell's span, or a band's [s - w/2, s + w/2], on this body: a band's s is mapped and its width
        /// kept (D100 rule 1 maps "a band's s"; w is a width, not a place).</summary>
        private (double S0, double S1) SpanOf(KitPiece q, KitForm f, string part)
        {
            if (f.Kind == KitFormKind.Band)
            {
                var s = S(q, part, f.BandS);
                return (s - f.BandW / 2, s + f.BandW / 2);
            }
            return (S(q, part, f.S0), S(q, part, f.S1));
        }

        /// <summary>t_out at one s: the largest effective t of a lower-layer shell or band covering s; 0 for none.</summary>
        public double TOutAt(string part, double s, int belowLayer)
        {
            var best = 0.0;
            foreach (var (q, f) in Under(part, belowLayer))
            {
                var (s0, s1) = SpanOf(q, f, part);
                if (s < s0 - 1e-9 || s > s1 + 1e-9) continue;
                best = Math.Max(best, EffectiveT(q, f, s, part));
            }
            return best;
        }

        /// <summary>The largest t_out over [s0, s1]. Every t is piecewise linear in s (linear between a shell's keys,
        /// constant on a band), so its maximum over an interval sits at an interval end, a key or a span end:
        /// evaluating exactly those points is the exact maximum, with no sampling step to tune. On a mapped body the
        /// keys are mapped too, and t stays linear between the mapped keys (D100 maps each key's s).</summary>
        public double TOut(string part, double s0, double s1, int belowLayer)
        {
            var points = new List<double> { s0, s1 };
            foreach (var (q, f) in Under(part, belowLayer))
            {
                var (a, b) = SpanOf(q, f, part);
                points.Add(a);
                points.Add(b);
                foreach (var (ks, _) in f.Keys) points.Add(S(q, part, ks));
            }
            return points.Where(s => s >= s0 - 1e-9 && s <= s1 + 1e-9).Select(s => TOutAt(part, Math.Clamp(s, s0, s1), belowLayer))
                         .DefaultIfEmpty(0).Max();
        }

        /// <summary>A shell's or band's t as the outfit makes it: a layer-2+ shell is raised to t_under + tMin
        /// (spec 3.1.3), a band stands d proud of what is under its s. Layers strictly decrease down the recursion,
        /// so it ends.</summary>
        private double EffectiveT(KitPiece q, KitForm f, double s, string part)
        {
            if (f.Kind == KitFormKind.Band) return TOutAt(part, S(q, part, f.BandS), q.Layer) + f.BandD;
            var t = ValueAt(q, f, s, part);
            if (q.Layer >= 2) t = Math.Max(t, TOut(part, S(q, part, f.S0), S(q, part, f.S1), q.Layer) + _ctx.Kit.Layering.TMin);
            return t;
        }

        /// <summary>A shell's t at a body-frame s: the form's own ValueAt when its s is not mapped (the very same
        /// expression as before revision 3), else linear between its keys' mapped positions, held past the ends, as
        /// KitForm.ValueAt is between the authored ones.</summary>
        private double ValueAt(KitPiece q, KitForm f, double s, string part)
        {
            if (q.Race is not null || _canon.IsIdentity || BoneOfPart(part) is null || f.Keys.Count == 0) return f.ValueAt(s);
            var keys = f.Keys.Select(k => (S: S(q, part, k.S), k.V)).ToArray();
            if (s <= keys[0].S) return keys[0].V;
            for (var i = 1; i < keys.Length; i++)
                if (s <= keys[i].S)
                {
                    var (s0, v0) = keys[i - 1];
                    var (s1, v1) = keys[i];
                    return s1 - s0 <= 1e-12 ? v1 : v0 + (v1 - v0) * (s - s0) / (s1 - s0);
                }
            return keys[^1].V;
        }

        /// <summary>
        /// A panel's two values (spec 3.1.5 PN, D72, D89): t_out of the leg at the panel's top, and the hinge
        /// offset. The panel hangs from body-space y = top, its inner face standoff outside the leg's outermost
        /// present shell at the top, flared outward by flare degrees about its top edge, so at a height drop below
        /// the top the face is drop x tan(flare) farther out. Where a leg shell bulges out under the panel (the
        /// robe trousers' billow, the padded knee roll) the hinge moves out along the panel's side until the face
        /// clears every present leg shell by standoff at every height it spans: the offset is the largest
        /// e(s) - e(top) - drop(s) tan(flare) over the span, sampled at every 0.02 of the leg's s and at every
        /// present shell's keys and span ends, never below 0. e(s) is the leg's outermost surface in the side's
        /// direction: the bone point plus the ellipse of (a x limb + t_out, b x limb + t_out). Shells are added to
        /// the base profile at their authored (linear) t, which is never thinner than the builder's resampled shell,
        /// so the offset errs outward (clear), never inward.
        /// Revision 3: a kit panel's top and bottom heights are carried to this body by D100's height map (its
        /// length becomes the mapped top less the mapped bottom, so a robe that ended low on the canonical shin ends
        /// low on every shin), and with a rest crouch (D108) the leg it must clear is the leg posed at rest, seen
        /// from the panel's own frame (a knee panel moves with the knee, so its frame is the crouched knee's).
        /// </summary>
        public (double TTop, double Hinge) Panel(KitForm f, KitPiece p)
        {
            double Num(string k) => f.Json.TryGetPropertyValue(k, out var n) && n is JsonValue v && GradeRung.TryNumber(v, out var d) ? d : 0;
            var top = Num("top");
            var length = Num("length");
            if (p.Race is null && !_canon.IsIdentity)
            {
                var mappedTop = _canon.Height(top);
                length = mappedTop - _canon.Height(top - length);
                top = mappedTop;
            }
            var flare = Num("flare") * Math.PI / 180;
            var dir = SideDirection(f.Json["side"]);
            var joint = f.Joint;                                    // leg.X.0 or leg.X.1
            var leg = Resolve(joint[..joint.LastIndexOf('.')], p);  // leg.R or leg.L
            var g = _restLeg is null ? _leg : _leg.PosedAtRest(_restLeg, joint.EndsWith(".1", StringComparison.Ordinal));

            var sTop = g.SAtHeight(top);
            var sBottom = g.SAtHeight(top - length * Math.Cos(flare));
            var tTop = TOutAt(leg, sTop, p.Layer);

            // The leg's extent in the side's direction. Both legs are mirror images and so is every side word, so
            // the right leg's geometry answers for the left one too.
            double Extent(double s, double tOut)
            {
                var c = g.PointAt(s);
                var a = g.A(s) * _limb + tOut;
                var b = g.B(s) * _limb + tOut;
                var r = 1.0 / Math.Sqrt(dir.X * dir.X / (a * a) + dir.Z * dir.Z / (b * b));
                return c.X * dir.X + c.Z * dir.Z + r;
            }

            var eTop = Extent(sTop, tTop);
            var samples = new SortedSet<double> { sTop, sBottom };
            for (var s = sTop; s < sBottom; s += 0.02) samples.Add(s);
            foreach (var (q, h) in Under(leg, p.Layer))
            {
                var (a, b) = SpanOf(q, h, leg);
                samples.Add(a);
                samples.Add(b);
                foreach (var (ks, _) in h.Keys) samples.Add(S(q, leg, ks));
            }
            var hinge = 0.0;
            foreach (var s in samples)
            {
                if (s < sTop - 1e-9 || s > sBottom + 1e-9) continue;
                var drop = top - g.PointAt(s).Y;
                var need = Extent(s, TOutAt(leg, s, p.Layer)) - eTop - Math.Max(0, drop) * Math.Tan(flare);
                hinge = Math.Max(hinge, need);
            }
            return (tTop, hinge);
        }

        /// <summary>A panel's side as a unit direction in the horizontal plane (right-side frame): front +x, back -x,
        /// outer +z, or the front turned that many degrees toward outer (spec 3.1.5, D89).</summary>
        private static KitVec SideDirection(JsonNode? side)
        {
            if (side is JsonValue v && v.GetValueKind() == JsonValueKind.String)
                return v.GetValue<string>() switch
                {
                    "back" => new KitVec(-1, 0, 0),
                    "outer" => new KitVec(0, 0, 1),
                    _ => new KitVec(1, 0, 0),
                };
            var deg = side is JsonValue n && GradeRung.TryNumber(n, out var d) ? d : 0;
            var rad = deg * Math.PI / 180;
            return new KitVec(Math.Cos(rad), 0, Math.Sin(rad));
        }
    }
}

/// <summary>
/// The right leg of a people body row as the body system draws it, in plan units, for the panel's hinge
/// offset (spec 3.1.5 PN): the leg bone's centripetal Catmull-Rom spline (alpha 0.5, 32 samples per span,
/// mirrored phantom end points, arc-length parameterised) and the leg loft's monotone cubic (Fritsch-Carlson)
/// profile. These are the body system's own rules (BodyGeometry.BoneSpline and Profile.Monotone,
/// scripts/body/BodyGeometry.cs), written again because Game1.Core cannot reference the engine-side scripts; the
/// offset they feed is rounded to 0.001, far coarser than any difference between the two copies.
/// Revision 3: read from the look's race's row (LookOutfit.UnbuiltRow), and posable at the rig's rest crouch
/// (<see cref="PosedAtRest"/>, D108).
/// </summary>
internal sealed class LegGeometry
{
    private const int SamplesPerSpan = 32;
    private readonly KitVec[] _ctrl;
    private readonly KitVec[] _pts;
    private readonly double[] _cum;
    private readonly double _len;
    private readonly double[] _ks, _ka, _kb;

    private LegGeometry(KitVec[] ctrl, double[] ks, double[] ka, double[] kb)
    {
        _ctrl = ctrl;
        _pts = Dense(ctrl);
        _cum = new double[_pts.Length];
        for (var i = 1; i < _pts.Length; i++) _cum[i] = _cum[i - 1] + (_pts[i] - _pts[i - 1]).Length;
        _len = _cum[^1];
        (_ks, _ka, _kb) = (ks, ka, kb);
    }

    /// <summary>A posed copy: the same controls, profile and arc-length table (s is the BIND's arc-length fraction,
    /// the parameter every shell, band and sample is authored in), with each dense point moved.</summary>
    private LegGeometry(LegGeometry bind, KitVec[] posedPoints)
    {
        _ctrl = bind._ctrl;
        _pts = posedPoints;
        _cum = bind._cum;
        _len = bind._len;
        (_ks, _ka, _kb) = (bind._ks, bind._ka, bind._kb);
    }

    /// <summary>The leg of <paramref name="kit"/>'s base row (G's, the Planoman's): <see cref="For(JsonObject)"/>
    /// on kit.Base, read in place.</summary>
    public static LegGeometry For(KitCatalog kit) => For(kit.Base);

    /// <summary>The leg (bone and loft "leg.R") of a body row. Built per outfit rather than cached in a static:
    /// the look functions keep no static mutable state (spec 4), and 97 spline samples cost nothing beside a
    /// look's other work.</summary>
    public static LegGeometry For(JsonObject row)
    {
        var bone = row["bones"]!.AsArray().OfType<JsonObject>().First(b => (string?)b["id"] == "leg.R");
        var ctrl = bone["ctrl"]!.AsArray().Select(c => c!.AsArray()).Select(c =>
            new KitVec(c[0]!.GetValue<double>(), c[1]!.GetValue<double>(), c[2]!.GetValue<double>())).ToArray();
        var part = row["parts"]!.AsArray().OfType<JsonObject>().First(p => (string?)p["id"] == "leg.R");
        var prof = part["prof"]!.AsArray().Select(k => k!.AsArray()).OrderBy(k => k[0]!.GetValue<double>()).ToArray();
        return new LegGeometry(ctrl,
            prof.Select(k => k[0]!.GetValue<double>()).ToArray(),
            prof.Select(k => k[1]!.GetValue<double>()).ToArray(),
            prof.Select(k => k[2]!.GetValue<double>()).ToArray());
    }

    /// <summary>
    /// D108: the leg as it stands in the rig's rest crouch, seen from a panel's own frame. The thigh (every sample
    /// up to the knee control, s &lt;= CtrlS(1)) turns by restLeg's hip rotation about the hip's bind pivot
    /// (control 0); the shin turns by the hip's and the knee's together (RaceTree.RestTurn on "leg.R.1", the knee's
    /// turn in body space) about the crouched knee. A panel riding leg.X.0 hangs from the fixed hip, so its frame is
    /// the body's; one riding leg.X.1 is carried by the knee, which the builder's inverse turn leaves unrotated but
    /// TRANSLATED by the knee's displacement, so the leg is returned less that displacement and the panel's authored
    /// top keeps its meaning. RaceTree.RestTurn is the one implementation of the turn (the builder hangs the panel
    /// by its inverse), so the clearance is computed against the very crouch the panel is hung for. The profile and
    /// the arc-length table are the bind's: a rigid turn changes neither a radius nor a length.
    /// </summary>
    public LegGeometry PosedAtRest(KitRestLeg restLeg, bool kneePanel)
    {
        var hip = _ctrl[0];
        var knee = _ctrl.Length > 2 ? _ctrl[1] : _ctrl[^1];
        var kneeIndex = _ctrl.Length > 2 ? SamplesPerSpan : _pts.Length - 1;
        var kneePosed = hip + RaceTree.RestTurn(restLeg, "leg.R.0", knee - hip, false);
        var frame = kneePanel ? kneePosed - knee : KitVec.Zero;
        var posed = new KitVec[_pts.Length];
        for (var i = 0; i < _pts.Length; i++)
        {
            var p = _pts[i];
            var at = i <= kneeIndex
                ? hip + RaceTree.RestTurn(restLeg, "leg.R.0", p - hip, false)
                : kneePosed + RaceTree.RestTurn(restLeg, "leg.R.1", p - knee, false);
            posed[i] = at - frame;
        }
        return new LegGeometry(this, posed);
    }

    /// <summary>The half-depth (x) of the bare leg at s; the half-width (z) is <see cref="B"/> (spec 3.1.1's axes).</summary>
    public double A(double s) => Monotone(_ks, _ka, s);
    public double B(double s) => Monotone(_ks, _kb, s);

    public KitVec PointAt(double s)
    {
        var (k, f) = Locate(s);
        return _pts[k] + (_pts[k + 1] - _pts[k]) * f;
    }

    /// <summary>The first s (from the hip) at which the bone has come down to body-space height
    /// <paramref name="y"/>; 0 for a height at or above the hip, 1 for one below the foot.</summary>
    public double SAtHeight(double y)
    {
        if (y >= _pts[0].Y) return 0;
        for (var i = 1; i < _pts.Length; i++)
        {
            if (_pts[i].Y > y) continue;
            var y0 = _pts[i - 1].Y;
            var y1 = _pts[i].Y;
            var f = y0 - y1 > 1e-12 ? (y0 - y) / (y0 - y1) : 0;
            return _len > 0 ? (_cum[i - 1] + (_cum[i] - _cum[i - 1]) * f) / _len : 0;
        }
        return 1;
    }

    private (int K, double F) Locate(double s)
    {
        var target = Math.Clamp(s, 0, 1) * _len;
        int lo = 0, hi = _pts.Length - 2;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) >> 1;
            if (_cum[mid] <= target) lo = mid; else hi = mid - 1;
        }
        var seg = _cum[lo + 1] - _cum[lo];
        return (lo, seg > 1e-12 ? Math.Clamp((target - _cum[lo]) / seg, 0, 1) : 0);
    }

    private static KitVec[] Dense(KitVec[] c)
    {
        var dense = new List<KitVec>();
        if (c.Length == 2)
        {
            for (var j = 0; j <= SamplesPerSpan; j++) dense.Add(c[0] + (c[1] - c[0]) * (j / (double)SamplesPerSpan));
            return dense.ToArray();
        }
        var n = c.Length;
        for (var i = 0; i < n - 1; i++)
        {
            var p0 = i == 0 ? c[0] * 2 - c[1] : c[i - 1];
            var p3 = i == n - 2 ? c[n - 1] * 2 - c[n - 2] : c[i + 2];
            for (var j = 0; j < SamplesPerSpan; j++) dense.Add(CatmullRom(p0, c[i], c[i + 1], p3, j / (double)SamplesPerSpan));
        }
        dense.Add(c[^1]);
        return dense.ToArray();
    }

    private static KitVec CatmullRom(KitVec p0, KitVec p1, KitVec p2, KitVec p3, double t)
    {
        const double t0 = 0;
        var t1 = t0 + Math.Sqrt((p1 - p0).Length) + 1e-5;
        var t2 = t1 + Math.Sqrt((p2 - p1).Length) + 1e-5;
        var t3 = t2 + Math.Sqrt((p3 - p2).Length) + 1e-5;
        var u = t1 + (t2 - t1) * t;
        var a1 = p0 * ((t1 - u) / (t1 - t0)) + p1 * ((u - t0) / (t1 - t0));
        var a2 = p1 * ((t2 - u) / (t2 - t1)) + p2 * ((u - t1) / (t2 - t1));
        var a3 = p2 * ((t3 - u) / (t3 - t2)) + p3 * ((u - t2) / (t3 - t2));
        var b1 = a1 * ((t2 - u) / (t2 - t0)) + a2 * ((u - t0) / (t2 - t0));
        var b2 = a2 * ((t3 - u) / (t3 - t1)) + a3 * ((u - t1) / (t3 - t1));
        return b1 * ((t2 - u) / (t2 - t1)) + b2 * ((u - t1) / (t2 - t1));
    }

    private static double Monotone(double[] xs, double[] ys, double x)
    {
        var n = xs.Length;
        if (n == 0) return 0;
        if (n == 1 || x <= xs[0]) return ys[0];
        if (x >= xs[n - 1]) return ys[n - 1];
        var d = new double[n - 1];
        var m = new double[n];
        for (var i = 0; i < n - 1; i++)
        {
            var h = xs[i + 1] - xs[i];
            d[i] = h > 1e-12 ? (ys[i + 1] - ys[i]) / h : 0;
        }
        m[0] = d[0];
        m[n - 1] = d[n - 2];
        for (var i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) * 0.5;
        for (var i = 0; i < n - 1; i++)
        {
            if (Math.Abs(d[i]) < 1e-9) { m[i] = 0; m[i + 1] = 0; continue; }
            var a = m[i] / d[i];
            var b = m[i + 1] / d[i];
            var s = a * a + b * b;
            if (s > 9)
            {
                var t = 3 / Math.Sqrt(s);
                m[i] = t * a * d[i];
                m[i + 1] = t * b * d[i];
            }
        }
        var k = 0;
        while (k < n - 2 && x > xs[k + 1]) k++;
        var hk = xs[k + 1] - xs[k];
        if (hk <= 1e-12) return ys[k + 1];
        var u = (x - xs[k]) / hk;
        var h00 = 2 * u * u * u - 3 * u * u + 1;
        var h10 = u * u * u - 2 * u * u + u;
        var h01 = -2 * u * u * u + 3 * u * u;
        var h11 = u * u * u - u * u;
        return h00 * ys[k] + h10 * hk * m[k] + h01 * ys[k + 1] + h11 * hk * m[k + 1];
    }
}
