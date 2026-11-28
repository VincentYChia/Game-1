using System.Globalization;

namespace Game1.Core.Looks;

// WHY ITS OWN FILE (people spec 14.1.2.4, D156, D180; moved by F1b): the held record belongs to the weapons track (WE0
// adds the grammar fields of spec 4.9.2, WE9 cuts over), while LookRecipe.cs belongs to the armor track. A file has one
// owner per step, and the sandbox merge refuses a change outside its task's globs, so a record both tracks would have
// edited in one file is split by owner before either track starts. Its constructor and key are byte-for-byte what
// LookRecipe.cs held, and KeyText (review-2 note N3) writes the held entry's text FullText used to format inline, so every
// look key and canonical text stays equal.
//
// THE GRAMMAR FIELDS (WE0; spec 4.9.2, RV4-R31). The held grammar (spec 3.9) adds five facts a composed item is made of
// that the legacy record never carried: the grammar version, the form, the grip span, the traits and the sign. They are
// init-only properties with empty defaults, NOT new positional parameters, for one reason: fact 137's positional
// constructors (WeaponModelLookTests.cs, NpcLookTests.Held.cs, the look functions) must keep compiling and keep meaning
// exactly what they meant until WE9 cuts over. Every new token is written into the mesh key and the key text ONLY when
// Grammar > 0, so a legacy HeldLook (Grammar 0, whatever its other new fields say) keys byte-equal to revision 3 and every
// [peoplehash] line, look hash and cached mesh stays put (the strangler's inertness, T84). Grammar 0 is the switch, not
// "Form is empty": a composed item whose form is legitimately empty must still key apart from a legacy one.
//
// SC-WE0 (RW's review, fixes 8 and 19): the separate pieces' key law (PieceKey, below, derived from MeshKey as the V key
// is) lives here; the law from a composed HeldLook to the composer's HeldKey is HeldGrammar.KeyOf, and the mesh text is
// a function of exactly that key (HeldScaffoldLawTests). Neither touches the legacy text, so every key stays byte-equal.

/// <summary>
/// One held item (people spec 4.1). Hand "main" | "off" | "holster". Family: a weapon class word, "buckler" |
/// "kite" | "tower", a tool family, a prop id ("prop.pitchfork") or "placeholder". Focus: the staff focus shape
/// word, "miss" (the marked focus) or "". Grip: "one" | "hilt:&lt;x&gt;" | "spaced:&lt;x&gt;" | "bow". AttachLeft:
/// true for the bow (D12), every off-hand item and a shield in the main hand (D50). PoseClass: the pose family
/// the viewmodel and the body use (the class word; "unarmed" for a main-hand shield and the placeholder;
/// "toolSwing" for a swung main-hand tool; "tool" for a gathering tool; "offhand" for an off-hand shield; "prop"
/// for a villager's held prop).
/// </summary>
public sealed record HeldLook(string Hand, string Family, int Step, int Variant, string Material,
                              string Focus, string Grip, bool AttachLeft, string PoseClass)
{
    /// <summary>
    /// The held grammar's version (spec 4.9.2; D148): 0 for a legacy per-family model (the default, and every look the
    /// legacy path makes), else <c>weapon-models.json</c>'s <c>grammarVersion</c> for a composed item
    /// (<c>LookContext.HeldPath = Composed</c>, WE1). It is the one switch that puts the grammar tokens into
    /// <see cref="MeshKey"/> and <see cref="KeyText"/>, so a grammar change re-meshes and a legacy key never moves.
    /// </summary>
    public int Grammar { get; init; }

    /// <summary>The form (spec 3.9.10.1): the item's subtype word's form row (<c>longsword</c>, <c>battleaxe</c>,
    /// <c>kite_shield</c>), or the class's standard form for a preset. "" on the legacy path.</summary>
    public string Form { get; init; } = "";

    /// <summary>The grip span (spec 3.9.4, D141): <see cref="HeldGrammar.GripSpanOne"/> or
    /// <see cref="HeldGrammar.GripSpanTwo"/>, a property of the ITEM (its hand tag and class), so two hands holding one
    /// versatile sword hold the same 0.21 grip. "" on the legacy path.</summary>
    public string GripSpan { get; init; } = "";

    /// <summary>The traits (spec 3.9.10.2): the item's tags that have a row in its chassis's <c>traits</c>, sorted
    /// ordinally and comma-joined (<c>bleed,lifesteal</c>), "" when none. A tag with no trait row is gameplay-only and
    /// is never here, so it never moves a key (D139). "" on the legacy path and for every preset.</summary>
    public string Traits { get; init; } = "";

    /// <summary>The sign (spec 3.9.9.1, D136): the winning visual row's shape word, "" for an empty look, "miss" for the
    /// MISS row. "" on the legacy path.</summary>
    public string Sign { get; init; } = "";

    /// <summary>
    /// The composed canonical text's hash (WE1; spec 14.1.5 WE1: "with Composed, the mesh key hashes the composed
    /// canonical text"): FNV-1a 64 of <see cref="HeldSpec.CanonicalText"/> as 16 lowercase hex digits, written by the look
    /// functions when they compose (WeaponModelLook.For, NpcLook's held half), "" on the legacy path. With it the mesh
    /// key moves whenever the COMPOSITION moves, not only when the key's eight words do: an edited kind, ladder, tier row
    /// or shape profile re-meshes in the LRU and on disk by construction, the same reason the sign's profile rides the
    /// canonical text (RW fix 11). The key law still holds (<see cref="HeldGrammar.KeyOf"/>): one key and one catalog give
    /// one canonical text, so two looks with equal keys carry equal Canon.
    /// </summary>
    public string Canon { get; init; } = "";

    /// <summary>
    /// The text <see cref="MeshKey"/> hashes (spec 4.9.2): what is baked into the item's model. The legacy text is
    /// revision 3's, byte for byte (the same interpolation); the grammar tokens are appended before <c>muted</c> only
    /// when <see cref="Grammar"/> &gt; 0. Grip, hand and pose are not in it: two hands holding the same model share one
    /// cached mesh whatever hand, grip or pose they use.
    /// </summary>
    public string MeshText(int kitVersion, bool muted)
        => $"held|kit={kitVersion}|{Family}|{Step}|{Variant}|{Material}|{Focus}"
           + (Grammar > 0 ? $"|g={Grammar}|form={Form}|span={GripSpan}|traits={Traits}|sign={Sign}|canon={Canon}" : "")
           + $"|muted={(muted ? 1 : 0)}";

    /// <summary>
    /// The held item's own mesh key (spec 4.1, 4.9.2): FNV-1a 64 of <see cref="MeshText"/>, so two hands holding the same
    /// model share one cached mesh whatever hand, grip or pose they use.
    ///
    /// WHY THERE IS NO V KEY HERE (WE0 second pass; spec 4.9.2, 5.12.9 erratum). The item's V level (the first-person
    /// and inventory-preview mesh, spec 3.9.0 item 6) is NOT in <see cref="HeldLook"/>: it is a separate entry of the
    /// held LRU, and its key has exactly ONE spelling, the cache's own <c>PeopleLibrary.HeldKeyV(MeshKey)</c> (F2f):
    /// FNV-1a 64 of this key's 16 hex digits with <c>|lod=v</c> appended. Derived from this key rather than from a second
    /// copy of <see cref="MeshText"/>, every grammar token written above reaches the V key with no edit there, and the V
    /// mesh can never share a slot with the LOD0-LOD2 mesh of the same item. A second definition here (the first pass's
    /// MeshKeyV, text + <c>|lod=v</c>) gave a DIFFERENT number for the same item, which is the private-table drift
    /// the grammar exists to rule out (MVT 18): a caller handing it to <c>HeldMeshV</c> would have double-derived the
    /// key, and a test pinning it would have pinned a number the game never looks up. Callers pass
    /// <see cref="MeshKey"/>; the cache derives V.
    /// </summary>
    public ulong MeshKey(int kitVersion, bool muted) => LookHash.Fnv1a64(MeshText(kitVersion, muted));

    /// <summary>
    /// The key of one SEPARATE piece of a held item (RW fix 8; D184, spec 5.14.2): FNV-1a 64 of the item's
    /// <see cref="MeshKey"/> as 16 lowercase hex digits, then <c>|piece=&lt;name&gt;|t=&lt;step&gt;</c>. The sheath is keyed
    /// with <c>t=0</c>; the buckler's enarmes by the forearm's outermost-surface step (<c>StrataPlacer.TOut</c>,
    /// quantised by I0), because they wrap whatever the arm wears.
    ///
    /// WHY HERE, AND DERIVED FROM THE ITEM'S KEY. One spelling, one function, for every derived held key (RW's answer to
    /// erratum E1): the V key is the cache's <c>PeopleLibrary.HeldKeyV(MeshKey)</c> (F2f), and the piece keys are this,
    /// in the weapons track's own file, so no Foundation request is needed and every grammar token
    /// <see cref="MeshText"/> carries reaches each piece's key with no edit. A piece outside
    /// <see cref="HeldGrammar.Pieces"/>, the <see cref="HeldGrammar.PieceItem"/> itself (its key IS
    /// <see cref="MeshKey"/>), a negative step, or a sheath keyed by a step (its mesh cannot depend on the arm, so a step
    /// would only split the cache) all throw: a key is never a plausible default (D21). The builder takes the step, never
    /// a distance, so the mesh is a function of the key.
    /// </summary>
    public static ulong PieceKey(ulong meshKey, string piece, int tOutStep)
    {
        ArgumentNullException.ThrowIfNull(piece);
        if (piece == HeldGrammar.PieceItem || !HeldGrammar.Pieces.Contains(piece))
            throw new ArgumentException($"'{piece}' is not a separate held piece ({HeldGrammar.PieceSheath}, {HeldGrammar.PieceEnarmes}); the item's own key is MeshKey", nameof(piece));
        if (tOutStep < 0)
            throw new ArgumentOutOfRangeException(nameof(tOutStep), tOutStep, "a t_out step is 0 or more");
        if (piece == HeldGrammar.PieceSheath && tOutStep != 0)
            throw new ArgumentOutOfRangeException(nameof(tOutStep), tOutStep, "the sheath is keyed with t=0: its mesh never reads the arm");
        return LookHash.Fnv1a64(string.Create(CultureInfo.InvariantCulture, $"{meshKey:x16}|piece={piece}|t={tOutStep}"));
    }

    /// <summary>
    /// This held entry's text in <see cref="LookRecipe.FullText"/> (spec 4.1's grammar), and its ONE writer (review-2
    /// note N3; F1b): FullText joins these with commas, so the weapons track adds its grammar tokens here and never edits
    /// LookRecipe.cs, which the armor track owns. With <see cref="Grammar"/> 0 it is today's text exactly, invariant
    /// culture: every look hash is unchanged. With Grammar &gt; 0 it appends <see cref="MeshText"/>'s grammar tokens,
    /// colon-separated like the rest of the entry, so a composed look's hash moves when its form, span, traits or sign do.
    ///
    /// WHY ':' AND NOT MeshText's '|' (departure W2, for RW; spec 4.9.2 says KeyText "appends the same tokens"). The
    /// tokens are the same five facts with the same names; only their separator differs. FullText's own segments are
    /// '|'-separated ("|held=" is one of them), so a '|' inside a held entry would make an entry's tail read as the next
    /// segment of the look; ':' is the separator the entry already uses between its nine legacy fields.
    ///
    /// WHY THE TRAITS ARE '+'-JOINED HERE (and comma-joined everywhere else). FullText separates held ENTRIES with a
    /// comma, so a comma inside one entry would make the canonical text ambiguous: a main-hand "traits=bleed,lifesteal"
    /// and a main-hand "traits=bleed" followed by an entry beginning "lifesteal" would share a prefix the hash cannot
    /// tell apart. A trait is a shipped tag word (letters, digits, '_'), never a '+', so writing the separator as '+' in
    /// this one text keeps every entry free of the list's separator and the text injective. The mesh key keeps the
    /// spec's comma: its fields are '|'-separated and hold one item, so nothing there can be confused.
    /// </summary>
    public string KeyText()
        => string.Create(CultureInfo.InvariantCulture,
               $"{Hand}:{Family}:{Step}:{Variant}:{Material}:{Focus}:{Grip}:{(AttachLeft ? 1 : 0)}:{PoseClass}")
           + (Grammar > 0
               ? string.Create(CultureInfo.InvariantCulture,
                     $":g={Grammar}:form={Form}:span={GripSpan}:traits={Traits.Replace(',', '+')}:sign={Sign}:canon={Canon}")
               : "");
}
