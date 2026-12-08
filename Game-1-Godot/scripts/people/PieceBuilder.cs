using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.2, task W1c): Godot math types only, no GD.* call, no Node, no clock, no
// RNG; every variation is a hash. Linked into both visual test projects by the scripts/people/*.cs wildcard.

/// <summary>One built piece (spec 5.2): its recipe, always meshable (an invalid piece is the marked placeholder, D21),
/// whether its geometry depends on the head shape, why it is invalid (null when it is not) and the builder's notices
/// (parse notices included). The mesher's own notices arrive later, on the mesh.</summary>
public sealed record PieceResult(string PieceId, BodyRecipe Recipe, bool HeadBuilt, string? InvalidReason,
                                 IReadOnlyList<string> Notices);

/// <summary>
/// THE PIECE BUILDER (spec 5.2 "A piece recipe", 3.1.3-3.1.6, D27, D72, D73, D78): one worn piece of a look, for one
/// build (and one head, for a piece built on the head), expanded from humanoid-kit.json's kit forms into a creature-body
/// recipe the UNCHANGED mesher meshes in piece mode on the build's lattice.
///
/// What it does, in order:
/// <list type="number">
/// <item>expands each kit form (spec 3.1.5) against the build's base body: shells and bands re-sampled over their base
///   loft or inflated over their base blob; tubes as rigid lofts round the bone's rest spline; pads, studs and every
///   seated part on the OUTERMOST PRESENT surface (the outfit's t_out arrives in <see cref="LookPiece.Param"/>, D72,
///   spec 5.4); panels hung from the leg, their hinge moved out past every bulge under them; cuts as subtracts that
///   name the part they carve (fact 71); named anchors on the head, hand and foot blobs (D73); arm-chain forms turned
///   from the hanging frame they are authored in into the A-pose bind (D78);</item>
/// <item>writes each as species-part JSON and parses it with the body system's own part parser
///   (<c>cfg.ParsePart</c>) and converter (<c>BodyRules.ToDef</c>), so a piece can never contain a part the creature
///   loader would refuse; a ".X" piece is built on the right and mirrored with CBS's mirror for ".L";</item>
/// <item>bakes one swatch per surface key from material-palette.json: the material, then the trim value step for a
///   trim surface (D18), the slot's value band (D19) and, for a villager, the muted transform (D20); a hum swatch
///   carries the whole emitMax so the people shader can read it as a mask (fact 22);</item>
/// <item>sets the build's lattice (<c>PieceCells</c>, <c>PieceOrigins</c>) and the hash last.</item>
/// </list>
/// Material never reaches geometry (T3): it is read only by the palette. The recipe id carries everything the piece's
/// mesh depends on - build, head (head-built pieces only), piece, material, muted, placement - and
/// <see cref="PieceKey"/> adds the kit version (T27).
///
/// REVISION 3 (task S4; spec 5.2's revision 3, 3.1.5's frames, D100, D102, D106, D108, D110): a piece is built for a
/// RACE as well as a build and head. The race enters the recipe id (a segment for the four non-Planoman races only, so
/// every Planoman id, hash and cache file is unchanged), the base it is placed on (RaceTree.Compose's row, with the
/// race's added wing bones, on the race's own lattice) and four frames, each the identity until its data exists:
/// <list type="bullet">
/// <item>the POSTURE frame (D106): a form anchored on spine.2, neck.0, head.0 or jaw.0 of a postured race (the Versyn
///   hunch) is authored upright and turned by the posture's rotation of that joint; an absolute arm-chain form (a
///   trailer's root, a talon) is authored in the race's unpostured hanging frame and carried into the bind, with the
///   shoulder, by RaceFrame - the one implementation Compose moves the race's own anatomy with;</item>
/// <item>the CANONICAL frame (D100): every number of a piece without a race owner was authored on revision 2's body,
///   so its bone s, its body heights, its named-anchor offsets and R terms and its rigid gear sizes are carried to the
///   look's body by RaceTree.Canon's four maps - the same maps LookOutfit's placer reads, so a Param and the geometry it
///   places agree. A race-owned piece is authored on its own body and is never mapped;</item>
/// <item>the REST frame (D108): a leg panel is turned by the inverse of its joint's rest crouch (RaceTree.RestTurn),
///   so at rest it hangs at its flare from the vertical instead of swinging out with the thigh;</item>
/// <item>the COMPANIONS (D110): a shell also shells the base parts that name its base part in shellWith (the trapezius
///   with the torso, the deltoid cap with the arm), and a shell or band may sit on a base loft with its own ctrl (the
///   Arval cranium), so a tunic covers the trapezius and a helmet follows the teardrop.</item>
/// </list>
/// Two key surfaces join hair's (skin and accent, substituted per look by LookAssembler) and a fixed one (a race
/// palette colour baked as it is); none of the three is muted, because a key is not a colour and an identity tone is
/// never muted (D20, D103).
/// </summary>
public sealed class PieceBuilder
{
    /// <summary>The swatch keys the builder writes besides the surface words: the marked placeholder's two colours.</summary>
    public const string MissSwatch = "miss";
    public const string MissDarkSwatch = "missDark";
    private const string MissDarkHex = "#101010";

    /// <summary>
    /// The key colour of a hair piece (spec 5.2: "hair is a key colour, substituted at assembly"). It is never seen:
    /// LookAssembler gives every vertex of a hair piece the look's hair tone (spec 5.5 step 2), by piece, so the key
    /// need not be decodable the way the base body's three blended keys are. A neutral grey (saturation 0) so that the
    /// recipe of a villager's hair, like every other swatch of a muted look, stays under T9's 0.45 cap even before the
    /// substitution, and a missed substitution shows as an obvious grey wig rather than as a plausible hair colour.
    /// </summary>
    public const string HairKeyHex = "#808080";

    /// <summary>
    /// The two key colours of a race's feature pieces (spec 5.2 revision 3, D103): a <c>skin</c> surface bakes the first
    /// and an <c>accent</c> surface the second, and LookAssembler gives each vertex the look's skin and accent tones by
    /// the blend it decodes between them (a crest's gradient from skin to its fire tips). Each sits at HSV saturation
    /// 0.18, under T9's 0.45 before the substitution, so a missed substitution can never read as a vivid colour; they
    /// are 25/255 apart in red and green (and equal in blue), so every blend the mesher lerps between them decodes to
    /// one weight exactly. A fourth BASE key is impossible (the base solves three keys in RGB, fact 92), but a piece's
    /// vertices are decoded by piece kind, so these two never meet the base's three.
    /// </summary>
    public const string SkinKeyHex = "#8C7373";
    public const string AccentKeyHex = "#738C73";

    private readonly ConcurrentDictionary<(string Race, string Build, string Head), Lazy<BaseGeometry>> _bases = new();
    private readonly ConcurrentDictionary<(string Race, string Build), RaceFrame> _frames = new();
    private readonly ConcurrentDictionary<(string Race, string Build, string Head), CanonMap> _canons = new();

    public PieceBuilder(PeopleKit kit, MaterialPaletteConfig palette, MutedRule muted)
    {
        Kit = kit ?? throw new ArgumentNullException(nameof(kit));
        Palette = palette ?? throw new ArgumentNullException(nameof(palette));
        Muted = muted ?? throw new ArgumentNullException(nameof(muted));
    }

    public PeopleKit Kit { get; }
    public MaterialPaletteConfig Palette { get; }
    public MutedRule Muted { get; }

    // ---- keys -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The piece recipe's id (spec 5.2): <c>people.piece.{build}.{headOrDash}.{pieceId}.{material}.{0|1}.{param}</c>.
    /// The head is written only for a piece built on the head blob or <c>@head</c>; every other piece fits all three
    /// heads, because a build has one lattice (spec 5.2 item 5), and so is one cache entry, not three.
    /// </summary>
    public static string RecipeId(string build, string headOrDash, string pieceId, string material, bool muted, string param)
        => $"people.piece.{build}.{headOrDash}.{pieceId}.{material}.{(muted ? 1 : 0)}.{param}";

    /// <summary>
    /// The piece recipe's id on a race (D102): Planoman's is <see cref="RecipeId(string, string, string, string, bool, string)"/>
    /// unchanged; the four other races insert their id after "people.piece", so a race's pieces are other cache entries
    /// (they sit on another body and lattice) while every Planoman id, hash and disk file stays what it was.
    /// </summary>
    public static string RecipeId(string race, string build, string headOrDash, string pieceId, string material, bool muted, string param)
        => race == KitCatalog.Planoman
            ? RecipeId(build, headOrDash, pieceId, material, muted, param)
            : $"people.piece.{race}.{build}.{headOrDash}.{pieceId}.{material}.{(muted ? 1 : 0)}.{param}";

    /// <summary>The recipe-id prefix every piece of one race and build starts with (LookAssembler refuses a piece of
    /// another race, build or head by it).</summary>
    public static string RecipePrefix(string race, string build)
        => race == KitCatalog.Planoman ? $"people.piece.{build}." : $"people.piece.{race}.{build}.";

    /// <summary>
    /// The piece's cache key (D27, T27): the recipe hash (everything the mesh depends on) and the kit version, which a
    /// kit edit that happened to leave one recipe's numbers alone still changes. The disk cache's file name carries
    /// the same two fields (spec 5.5); this is the one value an in-memory cache keys by.
    /// </summary>
    public static ulong PieceKey(BodyRecipe recipe, int kitVersion)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        return LookHash.Fnv1a64(string.Create(CultureInfo.InvariantCulture, $"piece|kit={kitVersion}|{recipe.Hash:x16}"));
    }

    /// <summary>
    /// The key a mask is cached under (spec 5.3): the OUTER piece's recipe hash, the LOD and the mask rule's version
    /// (LookAssembler's MaskVersion). A change to the outer piece's thickness changes its recipe and so its hash, so the
    /// inner piece can never read a mask cut for a shell that no longer exists (T27).
    /// </summary>
    public static ulong MaskKey(ulong outerRecipeHash, int lod, int maskVersion)
        => LookHash.Fnv1a64(string.Create(CultureInfo.InvariantCulture, $"mask|{outerRecipeHash:x16}|lod={lod}|v={maskVersion}"));

    /// <summary>
    /// The key a CONFORMAL layer surface is cached under (row W1; PLAN ledger 2.2, "the conformal mesh key = base level hash +
    /// layer hash + version"): the base body's recipe hash AT THAT LEVEL (its one-level variant's for LOD-H and LOD-V, so
    /// each level's surface is keyed apart, since each is offset from that level's own body mesh), the layer's hash (its
    /// formed pieces' recipe hashes and the look's layered placements, so a moved coverage, thickness or any stratum the
    /// layer stands on misses) and the emitter's version (LookAssembler.ConformalVersion, bumped with any change to
    /// ConformalLayer's surface). The formed layer's own recipe and key are unchanged: the solid stays the logical layer.
    /// The level index is in the key as well: LOD0, LOD1 and LOD2 of the base body share ONE recipe (and so one hash) and
    /// differ only in the cell they were meshed at, so without it the three LODs would read one surface (W1's first
    /// measurement did exactly that: equal pokes at LOD0, LOD1 and LOD2).
    /// </summary>
    public static ulong ConformalKey(ulong baseLevelHash, int level, ulong layerHash, int version)
        => LookHash.Fnv1a64(string.Create(CultureInfo.InvariantCulture, $"conformal|{baseLevelHash:x16}|lod={level}|{layerHash:x16}|v={version}"));

    /// <summary>Whether a piece's geometry reads the head shape (spec 5.2): a shell or band on the head blob, a part on
    /// the <c>@head</c> anchor or seated on the head, or a piece that covers the head.</summary>
    public static bool IsHeadBuilt(KitPiece p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.Covers == "head") return true;
        foreach (var f in p.Forms)
        {
            if (f.Kind is KitFormKind.Shell or KitFormKind.Band && f.Base == "head") return true;
            if (f.Place is { } pl && pl.Target == "head" && pl.Mode is "anchor" or "seat") return true;
        }
        return false;
    }

    // ---- building ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Builds one worn piece of a look for a build and head (spec 5.2). Never throws for bad data: an unknown piece id,
    /// a piece the kit marked invalid, or a form that fails to expand or to parse comes back as the marked placeholder
    /// of the piece's slot with <see cref="PieceResult.InvalidReason"/> set (D21). <paramref name="muted"/> is the
    /// look's Muted flag (a villager): every baked colour then takes the muted transform and no swatch emits (D20).
    /// </summary>
    public PieceResult Build(string build, string head, LookPiece piece, bool muted)
        => Build(KitCatalog.Planoman, build, head, piece, muted);

    /// <summary>
    /// Builds one worn piece for a race, build and head (spec 5.2 revision 3), placed on that race's composed base body
    /// and meshed on its (race, build) lattice. Never throws for bad data, as the Planoman form: a piece owned by
    /// another race (a Versyn crest asked of an Arval) is refused here, visibly, rather than left to fail on a part the
    /// body does not have, because "a piece of another race is still refused" (spec 5.5 revision 3).
    /// </summary>
    public PieceResult Build(string race, string build, string head, LookPiece piece, bool muted)
    {
        ArgumentNullException.ThrowIfNull(race);
        ArgumentNullException.ThrowIfNull(piece);
        var notices = new List<string>();
        if (piece.PieceId.StartsWith("placeholder.", StringComparison.Ordinal))
            return Placeholder(race, build, piece, muted, null, notices);
        if (!Kit.Catalog.Pieces.TryGetValue(piece.PieceId, out var kp))
        {
            var why = $"'{piece.PieceId}' is not a piece of {KitCatalog.FileName}";
            notices.Add($"[people] {why}; drawn as the marked placeholder (D21)");
            return Placeholder(race, build, piece, muted, why, notices);
        }
        if (kp.InvalidReason is { } invalid)
        {
            notices.Add($"[people] piece '{kp.Id}' is invalid in {KitCatalog.FileName} ({invalid}); drawn as the marked placeholder (D21)");
            return Placeholder(race, build, piece, muted, invalid, notices);
        }
        if (kp.Race is { } owner && owner != race)
        {
            var why = $"piece '{kp.Id}' belongs to race '{owner}', not '{race}' (spec 3.1.4 revision 3: only its race may carry it)";
            notices.Add($"[people] {why}; drawn as the marked placeholder (D21)");
            return Placeholder(race, build, piece, muted, why, notices);
        }
        try
        {
            var lattice = Kit.LatticeHeadOf(race);
            var headBuilt = IsHeadBuilt(kp) || ReadsTheHead(kp, Base(race, build, lattice));
            var headKey = headBuilt ? head : "-";
            var id = RecipeId(race, build, headKey, kp.Id, piece.Material, muted, piece.Param);
            var geo = Base(race, build, headBuilt ? head : lattice);
            var run = new Run(this, geo, kp, piece, muted, id, notices);
            var recipe = run.Execute();
            return new PieceResult(kp.Id, recipe, headBuilt, null, notices);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            // D21: a miss is visible. A piece that cannot be expanded is drawn as its slot's magenta band with the
            // reason, never as whatever part of it did expand (a hood with no face cut, a helm with no slit).
            notices.Add($"[people] piece '{kp.Id}' could not be built ({e.Message}); drawn as the marked placeholder (D21)");
            return Placeholder(race, build, piece, muted, e.Message, notices);
        }
    }

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.1, review 2 RV4R2-14; task F2c): one worn piece at a
    /// finer level, the one-level variant <see cref="LevelVariant.Apply"/> makes from the piece as
    /// <see cref="Build(string, string, string, LookPiece, bool)"/> builds it: the same parts, placed by the same rules on
    /// the same base, so the variant can only differ from LOD0 in how finely it is meshed, never in where a form sits; its
    /// id gains the level's segment, it meshes one level at the lattice's LOD0 cell over the divisor on the LOD0 origin,
    /// and its caps are lifted. A placeholder is varied the same way (a miss stays visible at every level). A null level
    /// is the piece as built. I1 adds the arm-only selection for LOD-V here.
    /// </summary>
    public PieceResult Build(string race, string build, string head, LookPiece piece, bool muted, LevelVariant? level)
    {
        var res = Build(race, build, head, piece, muted);
        if (level is null) return res;
        // Build returns a recipe made for this call (no recipe is cached here), so it is varied in place.
        return res with { Recipe = level.Apply(res.Recipe, Kit.Lattice(race, build), Kit.Config) };
    }

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 3.8.3, 5.13.1; task AR2a): one LAYERED piece,
    /// expanded exactly as a revision-3 piece is (the same <c>Run</c>, the same forms, frames, parser and palette), except
    /// that the kit piece is GIVEN rather than looked up in humanoid-kit.json: a layered piece is
    /// <see cref="LayerBuilder.BuildForms"/>'s output, made from a shared archetype at its weight row over the look's own
    /// stack, so no catalog could list it (spec 5.13.1: "PieceBuilder then expands them exactly as it expands rev-3
    /// forms").
    ///
    /// WHY NO PLACEMENT PARAMETERS ARE READ. A revision-3 piece reads its placement parameters (a layer-2 shell's floor,
    /// each seat's t_out, a panel's top and hinge) from <see cref="LookPiece.Param"/>, a list of numbers LookOutfit's
    /// placer wrote. A layered piece's Param is the layered placement text (<see cref="LayerPlacement.Format"/>: theta
    /// keys per station, the hinges, the hem parts, the detail hash), which LayerBuilder has already turned into forms
    /// that carry every number they stand at: shells and bands as t keys over the stack (its kit piece is layer 0, so no
    /// floor is read), and every placed part in the bind frame (<see cref="LayerGeometry.BindFrame"/>). So the run reads an
    /// empty stream, and the recipe id carries the Param, which is what every cache keys on, as every piece's id does.
    /// <paramref name="sharpDeg"/> is the library's <c>levels.sharpDeg</c> (spec 5.12.2: a tiered recipe takes the
    /// feature-vertex switch, so a plate's rim is the corner itself at every level), or null for none.
    ///
    /// Never throws for bad data: an invalid piece, a piece of another race and a form that fails to expand are the
    /// marked placeholder with the reason (D21), exactly as the catalog path. Nothing a revision-3 piece reaches changes,
    /// so every legacy byte holds (the legacy PieceBuilderTests, unedited).
    /// </summary>
    public PieceResult Build(string race, string build, string head, KitPiece piece, LookPiece look, bool muted,
                             float? sharpDeg = null, LevelVariant? level = null)
    {
        ArgumentNullException.ThrowIfNull(race);
        ArgumentNullException.ThrowIfNull(piece);
        ArgumentNullException.ThrowIfNull(look);
        var notices = new List<string>();
        PieceResult res;
        if (piece.InvalidReason is { } invalid)
        {
            notices.Add($"[people] layered piece '{piece.Id}' is invalid ({invalid}); drawn as the marked placeholder (D21)");
            res = Placeholder(race, build, look, muted, invalid, notices);
        }
        else if (piece.Race is { } owner && owner != race)
        {
            var why = $"layered piece '{piece.Id}' belongs to race '{owner}', not '{race}'";
            notices.Add($"[people] {why}; drawn as the marked placeholder (D21)");
            res = Placeholder(race, build, look, muted, why, notices);
        }
        else
        {
            try
            {
                var lattice = Kit.LatticeHeadOf(race);
                var headBuilt = IsHeadBuilt(piece) || ReadsTheHead(piece, Base(race, build, lattice));
                var id = RecipeId(race, build, headBuilt ? head : "-", piece.Id, look.Material, muted, look.Param);
                var geo = Base(race, build, headBuilt ? head : lattice);
                var recipe = new Run(this, geo, piece, look with { Param = "" }, muted, id, notices).Execute();
                if (sharpDeg is > 0f)
                {
                    recipe.SharpDeg = sharpDeg;
                    recipe.Hash = recipe.ComputeHash();
                }
                res = new PieceResult(piece.Id, recipe, headBuilt, null, notices);
            }
            catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                notices.Add($"[people] layered piece '{piece.Id}' could not be built ({e.Message}); drawn as the marked placeholder (D21)");
                res = Placeholder(race, build, look, muted, e.Message, notices);
            }
        }
        return level is null ? res : res with { Recipe = level.Apply(res.Recipe, Kit.Lattice(race, build), Kit.Config) };
    }

    /// <summary>
    /// Revision 3 (spec 3.1.5 SH, D110): a shell or band on a base loft with its own ctrl that rides head.0 (the Arval
    /// cranium) copies a part the head shape moves, so it is "keyed like a head piece" - built per head, exactly as a
    /// shell of the head blob is. The static <see cref="IsHeadBuilt"/> cannot see it (it knows no body); this asks the
    /// race's own base. Revision 2's base has no such part, so no Planoman piece changes key.
    /// </summary>
    private static bool ReadsTheHead(KitPiece p, BaseGeometry geo)
    {
        foreach (var f in p.Forms)
        {
            var target = f.Kind is KitFormKind.Shell or KitFormKind.Band ? f.Base
                       : f.Place is { Mode: "seat" } pl ? pl.Target : null;
            if (target is null || target == "head") continue;
            if (geo.Parts.TryGetValue(target.Replace(".X", ".R", StringComparison.Ordinal), out var part)
                && part is LoftDef { Bone: null } l && l.Rides == "head.0")
                return true;
        }
        return false;
    }

    /// <summary>The base body a Planoman piece is placed on (spec 5.1): <see cref="Base(string, string, string)"/>.</summary>
    internal BaseGeometry Base(string build, string head) => Base(KitCatalog.Planoman, build, head);

    /// <summary>The base body a piece is placed on: the race's composed base recipe for the build and the head that
    /// matters (spec 5.1), with its bone splines and parts indexed, and its composed row (its palette is where a fixed
    /// surface's colour comes from). Built once per (race, build, head) for this builder's life.</summary>
    internal BaseGeometry Base(string race, string build, string head)
        => _bases.GetOrAdd((race, build, head), k => new Lazy<BaseGeometry>(
                () => new BaseGeometry(k.Race, k.Build, k.Head, Kit.BaseRecipe(k.Race, k.Build, k.Head), Kit.BaseRow(k.Race, k.Build, k.Head)),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    /// <summary>The race's hanging and posture frames at one build (RaceTree's RaceFrame: the one implementation
    /// Compose moves the race's own anatomy with). Built once per (race, build).</summary>
    internal RaceFrame FrameOf(string race, string build) => _frames.GetOrAdd((race, build), k => RaceFrame.For(Kit.Catalog, k.Race, k.Build));

    /// <summary>D100's four maps from the canonical body to one composed body (RaceTree.Canon, the placer's very
    /// maps). The identity while the kit has no canon block, which is every kit before S7a.</summary>
    internal CanonMap CanonOf(string race, string build, string head)
        => _canons.GetOrAdd((race, build, head), k => RaceTree.Canon(Kit.Catalog, k.Race, k.Build, k.Head));

    // ---- the placeholder ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Where the marked placeholder of each slot sits (spec 5.2 "Placeholders": "a band piece on the slot's base part,
    /// BD at the slot's mid s"). Keyed by the equipment slot a <c>placeholder.&lt;slot&gt;</c> id names, then by the visual
    /// slot of an invalid kit piece. A band sits on a loft, so the helmet's band rings the neck (the head is a blob)
    /// and the boots' the lower shin; one side only, because the placeholder is one piece.
    /// </summary>
    private static (string Part, double S) PlaceholderSeat(string slot) => slot switch
    {
        "chestplate" or "TORSO" or "WAIST" or "BACK" or "HOLSTER" => ("torso", 0.50),
        "helmet" or "HEAD" or "NECK" => ("neck", 0.50),
        "gauntlets" or "FOREARMS" or "HANDS" => ("arm.R", 0.75),
        "wrist" or "accessory" or "WRIST" or "FINGER" => ("arm.R", 0.85),
        "SHOULDERS" or "UPPER_ARMS" => ("arm.R", 0.25),
        "leggings" or "LEGS" => ("leg.R", 0.50),
        "boots" or "FEET" => ("leg.R", 0.90),
        _ => ("torso", 0.50),
    };

    private PieceResult Placeholder(string race, string build, LookPiece piece, bool muted, string? invalidReason, List<string> notices)
    {
        var slotWord = piece.PieceId.StartsWith("placeholder.", StringComparison.Ordinal)
            ? piece.PieceId["placeholder.".Length..]
            : piece.Slot;
        var (part, s) = PlaceholderSeat(slotWord);
        var geo = Base(race, build, Kit.LatticeHeadOf(race));
        var id = RecipeId(race, build, "-", piece.PieceId, piece.Material, muted, piece.Param);
        // The slot's mid s is authored on the canonical body (spec 3.1.5 rule 1 lists "a placeholder's s"), so it is
        // carried to this body like every other bone s; the identity map returns the very double it is given.
        var canon = CanonOf(race, build, Kit.LatticeHeadOf(race));
        if (!canon.IsIdentity) s = canon.BoneS(geo.BoneOf(part), s);
        // Spec 5.2: BD at the slot's mid s, w 0.10, d 0.040, banded x 6 in the MISS magenta and #101010. On a bare
        // base (t_out 0): a placeholder's place is never computed from the outfit, so it is the same everywhere.
        var json = Run.ShellJson(geo, $"{piece.PieceId}.0", part, Math.Max(0, s - 0.05), Math.Min(1, s + 0.05),
                                 _ => 0.040, ("flat", "flat"), MissDarkSwatch);
        json["regions"] = new JsonArray(new JsonObject
        {
            ["kind"] = "band", ["swatch"] = MissSwatch, ["axis"] = "s", ["count"] = 6.0,
        });
        var list = new List<string>();
        var spec = Kit.Config.ParsePart(json, $"{piece.PieceId}.parts[0]", list);
        notices.AddRange(list);
        var def = BodyRules.ToDef(spec, geo.BoneById, geo.PointOnBone);
        var palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal)
        {
            [MissSwatch] = Swatch(MissSwatch, Palette.Flair.Miss, MatClass.Matte, 0f),
            [MissDarkSwatch] = Swatch(MissDarkSwatch, MissDarkHex, MatClass.Matte, 0f),
        };
        var recipe = Finish(geo, id, new[] { def }, palette);
        return new PieceResult(piece.PieceId, recipe, false, invalidReason, notices);
    }

    // ---- the recipe -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Spec 5.2's recipe fields around the parts: biped plan, units H, the build's fit as Unit, visual size 1, hurtbox
    /// 0.4, tier 1, category humanoid, rim 0, no gait, no sockets, not symmetric; the base recipe's Bones array (the
    /// same objects, so the joint order and every skin index equal the body's, BodyRules.JointOrder); PieceHash per
    /// part as the resolver sets it; the build's lattice; the hash last.
    /// </summary>
    internal BodyRecipe Finish(BaseGeometry geo, string id, IReadOnlyList<PartDef> parts, IReadOnlyDictionary<string, SwatchDef> palette,
                               IReadOnlyDictionary<string, BodyGenKind>? genKinds = null)
    {
        // The race's own (race, build) lattice (spec 5.2 revision 3): a race's body has its own extent, so its pieces
        // are sampled on its lattice, never on Planoman's.
        var lattice = Kit.Lattice(geo.Race, geo.Build);
        var r = new BodyRecipe
        {
            EnemyId = id,
            Plan = "biped",
            Stance = geo.Recipe.Stance,
            Route = "people.piece",
            Units = "H",
            Unit = geo.Recipe.Unit,
            VisualSize = 1f,
            HurtboxRadius = 0.4f,
            Tier = 1,
            Category = "humanoid",
            Rim = 0f,
            Symmetric = false,
            Bones = geo.Recipe.Bones,
            Parts = parts.Select(p => p with { PieceHash = StableSeed.Hash01($"{id}:{p.Id}") }).ToArray(),
            Palette = palette,
            GeneratorKinds = genKinds ?? new Dictionary<string, BodyGenKind>(StringComparer.Ordinal),
            PieceCells = lattice.Cells.ToArray(),
            PieceOrigins = lattice.Origins.ToArray(),
        };
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>A swatch from a "#RRGGBB" colour: parsed as the body loader parses hex (byte / 255, so a key colour
    /// survives exactly), the class's shading numbers from creature-bodies.json, the emit as given.</summary>
    internal SwatchDef Swatch(string key, string hex, MatClass mat, float emit)
    {
        var c = LookColor.FromHex(hex);
        static float B(double v) => (float)Math.Round(v * 255.0) / 255f;
        Kit.Config.Shading.Materials.TryGetValue(mat, out var mp);
        mp ??= new BodyConfig.MaterialParams();
        return new SwatchDef(key, new Color(B(c.R), B(c.G), B(c.B), 1f), mat, mp.Rough, mp.Spec, mp.Metal, mp.Back, emit);
    }

    /// <summary>
    /// The baked swatch of one surface key of a piece (spec 5.2 "Palette", D18, D19, D20, section 2.3's sources):
    /// body, trim and hum take the piece's material (a material-palette.json key, or "tabard.&lt;i&gt;" /
    /// "emblem.&lt;i&gt;" for the faction pieces: the tabard colour, the emblem at emblemValue), hair the key colour,
    /// and (F3; F9's one resolver, <see cref="RoleSurfaceColour"/>) every other surface word of material-palette.json's
    /// surfaceRoles its role of the colour model, void (the fixed opening colour) included. Then, in this order: the
    /// trim value step for a trim surface, the slot's value band
    /// and, when muted, the muted transform. A hum swatch emits the whole emitMax (Custom0.r arrives as 1.0, the hum
    /// mask), and none emits when muted. The miss swatches are neither banded nor muted: a miss must stay visible.
    /// </summary>
    internal SwatchDef SurfaceSwatch(string key, string material, string slot, bool muted, List<string> notices)
        => SurfaceSwatch(key, material, slot, muted, notices, null, null);

    /// <summary>
    /// As above, on a race's body (spec 5.2 revision 3, D103): <c>skin</c> and <c>accent</c> bake their key colours
    /// (<see cref="SkinKeyHex"/>, <see cref="AccentKeyHex"/>) in the body's skin material class (a race may make its skin
    /// gloss, never change its hex), unbanded and never muted - they are keys, and the look's identity tones replace them
    /// at assembly at the piece's slot band; <c>fixed</c> bakes the piece's named swatch of the race palette (the
    /// composed row's, the race's merged over G's) exactly as written: identity, never banded, never muted.
    /// </summary>
    internal SwatchDef SurfaceSwatch(string key, string material, string slot, bool muted, List<string> notices,
                                     BaseGeometry? geo, KitPiece? piece)
    {
        switch (key)
        {
            case MissSwatch: return Swatch(key, Palette.Flair.Miss, MatClass.Matte, 0f);
            case MissDarkSwatch: return Swatch(key, MissDarkHex, MatClass.Matte, 0f);
            case "hair": return Swatch(key, HairKeyHex, MatClass.Matte, 0f);
            case "skin": return Swatch(key, SkinKeyHex, SkinClass(geo), 0f);
            case "accent": return Swatch(key, AccentKeyHex, SkinClass(geo), 0f);
            case "fixed": return FixedSwatch(geo, piece, notices);
        }
        string hex;
        string mat;
        if (key is "body" or "trim" or "hum" or "tabard" or "emblem")
        {
            // Kept on the material-direct path (never SurfaceColour): tabard and emblem are no material-palette.json
            // material or role, but the faction piece's own convention (tabard.<i> / emblem.<i>, MaterialColour's early
            // return); body, trim and hum are byte-for-byte MaterialColour's read too (F3's "field" and "trim" roles
            // source the item's own material at value 1 and trimValue with no ply, so the two paths agree, but a role
            // route would round through an extra hex at the colourway and lose a bit a legacy fixture pins exactly,
            // ColourRoleBakeTests.EverySurfaceWordBakesFromTheColourModel's Assert.Equal). "void" is no longer special
            // here: it is a surfaceRoles fixed word like any other, read by RoleSurfaceColour below (F9).
            (hex, mat) = MaterialColour(material, notices);
        }
        else if (RoleSurfaceColour(key, material, notices) is { } role)
        {
            // F3 (request AR3-3; PLAN row F3: "a strap module's leather role on a worn piece bakes from the colourway"):
            // every OTHER surface word of material-palette.json's surfaceRoles - leather, grip, haft, thread, fur_dark,
            // fur_light - bakes from the colour model, then takes the slot's band and the villager mute below exactly as a
            // body surface does. Before F3 the piece builder knew only body, trim and hum, so a buckled strap on a cuisse
            // (gear-details.json modules.strap.role leather) drew the MISS magenta, 320 notices over AR3's heavy slice.
            (hex, mat) = role;
        }
        else
        {
            notices.Add($"[people] swatch '{key}' is not a surface the piece builder bakes; drawn in the MISS magenta (D21)");
            return Swatch(key, Palette.Flair.Miss, MatClass.Matte, 0f);
        }
        var colour = LookColor.FromHex(hex);
        if (key == "trim") colour = colour.ScaleValue(Palette.TrimValue);
        if (Palette.ValueBands.TryGetValue(slot, out var band)) colour = colour.ScaleValue(band);
        else notices.Add($"[people] material-palette.json valueBands has no '{slot}'; the swatch is unbanded");
        var baked = colour.ToHex();
        if (muted) baked = RoleTints.Mute(baked, Muted);
        if (!Enum.TryParse<MatClass>(mat, ignoreCase: true, out var mc))
        {
            notices.Add($"[people] material class '{mat}' is not a body material class; matte used");
            mc = MatClass.Matte;
        }
        var emit = key == "hum" && !muted ? 1f : 0f;
        return Swatch(key, baked, mc, emit);
    }

    /// <summary>The material class of the body's skin key (the composed row's palette: G's matte, a race's gloss), so
    /// a crest or a fin catches light like the skin it grows from; matte where no body is known.</summary>
    private static MatClass SkinClass(BaseGeometry? geo)
        => geo is not null && geo.Recipe.Palette.TryGetValue("skin", out var sw) ? sw.Mat : MatClass.Matte;

    /// <summary>
    /// A <c>fixed</c> surface (D103): the piece's <c>swatch</c> looked up in the composed row's palette (the race's
    /// swatches merged over G's by RaceTree.Compose, so the Solteria armature, gilt and veil are there), its hex and
    /// class baked as written with no emission (D96: no race part glows). A swatch the palette lacks is the MISS magenta
    /// with a notice (D21), never a plausible colour.
    /// </summary>
    private SwatchDef FixedSwatch(BaseGeometry? geo, KitPiece? piece, List<string> notices)
    {
        var name = piece?.Swatch;
        if (geo?.Row["palette"] is JsonObject pal && name is not null && pal[name] is JsonObject sw
            && sw["hex"] is JsonValue hv && hv.GetValueKind() == JsonValueKind.String)
        {
            var mat = sw["mat"] is JsonValue mv && mv.GetValueKind() == JsonValueKind.String ? mv.GetValue<string>() : "matte";
            if (!Enum.TryParse<MatClass>(mat, ignoreCase: true, out var mc))
            {
                notices.Add($"[people] material class '{mat}' of swatch '{name}' is not a body material class; matte used");
                mc = MatClass.Matte;
            }
            return Swatch("fixed", hv.GetValue<string>(), mc, 0f);
        }
        notices.Add($"[people] piece '{piece?.Id}' names fixed swatch '{name}', which its race's palette does not hold; drawn in the MISS magenta (D21)");
        return Swatch("fixed", Palette.Flair.Miss, MatClass.Matte, 0f);
    }

    /// <summary>
    /// F9 (<see cref="SurfaceColour.Resolve"/>, the one resolver PieceBuilder and HeldBuilder.RoleColourOf both call
    /// now: the audit's "worn and held keep two copies with different rules"): the colour a surface WORD bakes in
    /// through the colour model, or null when the word is neither a row of material-palette.json <c>surfaceRoles</c>
    /// nor itself a colour role of <c>roles</c> (the caller then draws the MISS magenta with its notice, D21). A word
    /// naming a colour role takes that role of the derived colourway of the piece's own material (the strap role is
    /// the palette's leather, the cord the dark lacing leather, the haft dark wood), so one rule colours every worn
    /// module whatever plate it rides; a word naming a fixed colour takes it (void the opening dark, thread and the
    /// furs the identity swatches of the <c>fixed</c> block). A role the colourway does not colour reads the same
    /// generic miss as held's (rv-S2.F9: the two paths no longer disagree on this edge, which no shipped row reaches).
    /// </summary>
    private (string Hex, string Mat)? RoleSurfaceColour(string key, string material, List<string> notices)
    {
        var r = SurfaceColour.Resolve(key, material, Palette);
        if (r.Fixed is { } fixedWord)
        {
            if (fixedWord == "void") return (Palette.Void, "matte");
            if (Palette.Fixed.TryGetValue(fixedWord, out var f)) return (f.Hex, f.Mat);
            notices.Add($"[people] surface '{key}' names fixed colour '{fixedWord}', which material-palette.json does not hold; drawn as 'unknown' (D21)");
            return Palette.Materials.TryGetValue("unknown", out var u) ? (u.Hex, u.Mat) : (Palette.Flair.Miss, "matte");
        }
        if (r.Role is null) return null;
        // Only the notices of the role this word bakes and of the roles it copies (Colourway.NoticesFor): a tabard or
        // emblem piece is no palette material, so its field, second, mail and trim roles each miss, and a strap on it
        // must not print those four lines for roles it never drew (review rv-S2.F3, finding 5).
        foreach (var n in r.Notices) notices.Add("[people] " + n);
        return (r.Role.Albedo, r.Role.Mat);
    }

    private (string Hex, string Mat) MaterialColour(string material, List<string> notices)
    {
        static bool Index(string text, int count, out int i)
            => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out i) && i >= 0 && i < count;
        if (material.StartsWith("tabard.", StringComparison.Ordinal) && Index(material[7..], Palette.Tabard.Count, out var t))
            return (Palette.Tabard[t], "matte");
        if (material.StartsWith("emblem.", StringComparison.Ordinal) && Index(material[7..], Palette.Tabard.Count, out var e))
            return (LookColor.FromHex(Palette.Tabard[e]).WithValue(Palette.EmblemValue).ToHex(), "matte");
        if (Palette.Materials.TryGetValue(material, out var m)) return (m.Hex, m.Mat);
        notices.Add($"[people] material '{material}' is not in material-palette.json; drawn as 'unknown' (D21)");
        return Palette.Materials.TryGetValue("unknown", out var u) ? (u.Hex, u.Mat) : (Palette.Flair.Miss, "matte");
    }

    // =================================================================================================================
    // The base body a piece is placed on
    // =================================================================================================================

    /// <summary>
    /// One build's base body as the pieces read it, in plan units at the A-pose bind: the resolved recipe, its bone
    /// splines (BodyGeometry's own, so a seat and a shell sit on the very curve the mesher draws), its parts by id, and
    /// the loft sections and blob surfaces the seats measure (spec 3.1.5).
    /// </summary>
    internal sealed class BaseGeometry
    {
        private readonly ConcurrentDictionary<string, BodyGeometry.BoneSpline> _ownSplines = new(StringComparer.Ordinal);

        /// <summary>
        /// The race, build and head are GIVEN, never read back out of the recipe id (fact 89: the build was parsed from
        /// the id's third segment, which a race segment would have turned into the build word "standard" for
        /// "people.base.versyn.standard.blunt" only by luck of position); the composed row is kept for its palette.
        /// </summary>
        public BaseGeometry(string race, string build, string head, BodyRecipe recipe, JsonObject row)
        {
            if (recipe.IsMiss)
                throw new InvalidOperationException($"{recipe.EnemyId} resolved to MISS ({recipe.MissReason}); no piece can be placed on it");
            Recipe = recipe;
            Race = race;
            Build = build;
            Head = head;
            Row = row;
            foreach (var b in recipe.Bones)
            {
                Bones[b.Id] = b;
                Splines[b.Id] = new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef);
            }
            foreach (var p in recipe.Parts) Parts.TryAdd(p.Id, p);
        }

        public BodyRecipe Recipe { get; }
        public string Race { get; }
        public string Build { get; }
        public string Head { get; }
        /// <summary>The composed species row the recipe was resolved from (RaceTree.Compose's output).</summary>
        public JsonObject Row { get; }
        public Dictionary<string, BoneDef> Bones { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, BodyGeometry.BoneSpline> Splines { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, PartDef> Parts { get; } = new(StringComparer.Ordinal);

        public BoneDef? BoneById(string id) => Bones.GetValueOrDefault(id);

        public Vector3 PointOnBone(string bone, float s) => Splines[bone].PointAt(s);

        public LoftDef Loft(string part)
            => Parts.TryGetValue(part, out var p) && p is LoftDef l ? l : throw new ArgumentException($"'{part}' is not a loft of the base body");

        public BlobDef Blob(string part)
            => Parts.TryGetValue(part, out var p) && p is BlobDef b ? b : throw new ArgumentException($"'{part}' is not a blob of the base body");

        /// <summary>
        /// The spline a base loft is drawn along, in the loft's own frame (LoftPart's rule). Revision 3 (fact 111, D110):
        /// a loft with its own ctrl and no bone (G's trapezius, the Arval cranium, a race's muzzle) is drawn along its own
        /// control points exactly as LoftPart draws it, so a shell, a band or a seat on it samples the very curve the
        /// mesher drew; before revision 3 such a loft threw here, which is why an Arval helmet could not be built.
        /// </summary>
        public BodyGeometry.BoneSpline LoftSpline(LoftDef l)
        {
            if (l.Bone is null)
            {
                if (l.Ctrl.Length < 2) throw new ArgumentException($"base loft '{l.Id}' follows no bone and has {l.Ctrl.Length} control points");
                return _ownSplines.GetOrAdd(l.Id, _ => new BodyGeometry.BoneSpline(l.Ctrl, l.Frame, l.Ref));
            }
            var bs = Splines[l.Bone];
            return bs.Mode == l.Frame && bs.Ref == l.Ref ? bs : new BodyGeometry.BoneSpline(bs.Control, l.Frame, l.Ref);
        }

        /// <summary>The joint a seat at <paramref name="s"/> on a base part rides (spec 3.1.5 Seat): a blob's own joint;
        /// on a bone loft the joint that drives that s of the bone; on a ctrl loft the joint the loft rides (it moves
        /// rigidly with it, so every s of it is driven by that one joint).</summary>
        public string RidesAt(string part, double s)
            => Parts[part] switch
            {
                BlobDef b => b.Rides ?? throw new ArgumentException($"base blob '{part}' rides no joint"),
                LoftDef { Bone: { } bone } => JointAt(bone, s),
                LoftDef l => l.Rides ?? throw new ArgumentException($"base loft '{part}' follows no bone and rides no joint"),
                _ => throw new ArgumentException($"'{part}' is not a loft or a blob of the base body"),
            };

        /// <summary>The base loft's half-axes at its own s (= the bone's s: every base loft spans [0, 1]), by the body
        /// system's monotone profile rule (BodyGeometry.Profile, spec 3.2), floored at 0.002 as LoftPart floors them.</summary>
        public (float A, float B) ProfileAt(LoftDef l, double s)
        {
            var keys = l.Prof.OrderBy(k => k.S).ToArray();
            var ks = keys.Select(k => k.S).ToArray();
            var a = BodyGeometry.Profile.Monotone(ks, keys.Select(k => k.A).ToArray(), (float)s);
            var b = BodyGeometry.Profile.Monotone(ks, keys.Select(k => k.B).ToArray(), (float)s);
            return (MathF.Max(0.002f, a), MathF.Max(0.002f, b));
        }

        /// <summary>The joint that drives arc fraction <paramref name="s"/> of a bone: the last of its joints whose
        /// control point is at or before s (spec 3.1.5 Seat: "it rides the joint that drives that s of the bone").</summary>
        public string JointAt(string boneId, double s)
        {
            var bone = Bones[boneId];
            var spline = Splines[boneId];
            var best = bone.Joints[0];
            foreach (var j in bone.Joints)
                if (spline.CtrlS(j) <= s + 1e-6) best = j;
            return BodyRules.JointId(bone.Id, best);
        }

        /// <summary>The rest pivot of a joint (fact 18: the control point at the joint's index, plan units).</summary>
        public Vector3 JointPivot(string joint)
        {
            if (joint == BodyRules.RootJoint) return Vector3.Zero;
            if (!BodyRules.TryParseJoint(joint, out var bone, out var idx) || !Bones.TryGetValue(bone, out var b) || idx >= b.Ctrl.Length)
                throw new ArgumentException($"'{joint}' is not a joint of the base body");
            return b.Ctrl[idx];
        }

        /// <summary>
        /// Spec 3.1.5 Seat: the outermost present surface of a base part in a unit direction, at one s, with the
        /// outfit's t_out laid over it. A loft: the bone point plus the direction projected into the cross-section,
        /// times the ellipse radius (a + t_out, b + t_out) in that direction; at a loft end, a direction pointing out of
        /// that end takes the end cap (round: an ellipsoid whose length is min(a, b), the body system's own cap) grown
        /// by t_out. A blob: its centre plus the direction times its superellipsoid radius in that direction plus t_out.
        /// </summary>
        public Vector3 Surface(string part, double s, Vector3 dir, double tOut)
        {
            var p = Parts.TryGetValue(part, out var pd) ? pd : throw new ArgumentException($"'{part}' is not a part of the base body");
            if (p is BlobDef blob)
            {
                var local = blob.Rot.Inverse() * dir;
                double sum = 0;
                var e = Math.Max(1e-3, blob.E);
                sum += Math.Pow(Math.Abs(local.X / blob.Radii.X), e);
                sum += Math.Pow(Math.Abs(local.Y / blob.Radii.Y), e);
                sum += Math.Pow(Math.Abs(local.Z / blob.Radii.Z), e);
                var r = Math.Pow(sum, -1.0 / e);
                return blob.Center + dir * (float)(r + tOut);
            }
            var l = (LoftDef)p;
            var spline = LoftSpline(l);
            var sc = Math.Clamp(s, 0, 1);
            var fr = spline.FrameAt((float)sc);
            var c = spline.PointAt((float)sc);
            var (a, b) = ProfileAt(l, sc);
            double A = a + tOut, B = b + tOut;
            var dt = dir.Dot(fr.T);
            var startCap = sc <= 1e-6 && dt < 0 && l.CapStart != CapKind.Flat;
            var endCap = sc >= 1 - 1e-6 && dt > 0 && l.CapEnd != CapKind.Flat;
            if (startCap || endCap)
            {
                var cap = Math.Min(a, b) + tOut;
                double dn = dir.Dot(fr.N), db = dir.Dot(fr.B);
                var r = 1.0 / Math.Sqrt(Sq(dn / A) + Sq(db / B) + Sq(dt / cap));
                return c + dir * (float)r;
            }
            var perp = dir - fr.T * dt;
            if (perp.LengthSquared() < 1e-12f) perp = fr.N;
            perp = perp.Normalized();
            var rr = 1.0 / Math.Sqrt(Sq(perp.Dot(fr.N) / A) + Sq(perp.Dot(fr.B) / B));
            return c + perp * (float)rr;
        }

        /// <summary>The bone point of a base part at s (its centre, for a blob): where a seat over a span is centred.</summary>
        public Vector3 Centre(string part, double s)
            => Parts[part] switch
            {
                BlobDef b => b.Center,
                LoftDef l => LoftSpline(l).PointAt((float)Math.Clamp(s, 0, 1)),
                _ => throw new ArgumentException($"'{part}' is not a loft or a blob"),
            };

        /// <summary>The bone a base part follows (a loft) or the bone of the joint it rides (a blob, or a loft with its
        /// own ctrl, which rides one joint rigidly).</summary>
        public string BoneOf(string part)
            => Parts[part] switch
            {
                LoftDef { Bone: { } b } => b,
                PartDef d when d.Rides is { } j && BodyRules.TryParseJoint(j, out var bone, out _) => bone,
                _ => throw new ArgumentException($"'{part}' has no bone"),
            };

        /// <summary>
        /// Where the root of a base part lies along another base loft, as that loft's arc fraction (D110's "the shell's
        /// span reaches the companion's root"): the loft point nearest the companion's root, which is its first control
        /// point for a loft (the trapezius rises from the neck) and its centre for a blob (the deltoid cap sits on the
        /// shoulder). 401 samples: the answer only decides whether a span's end reaches it, never a coordinate.
        /// </summary>
        public double RootSOn(string loftPart, string companion)
        {
            var spline = LoftSpline(Loft(loftPart));
            var root = Parts[companion] switch
            {
                LoftDef { Bone: { } } l => LoftSpline(l).PointAt(0f),
                LoftDef l => l.Ctrl[0],
                BlobDef b => b.Center,
                _ => throw new ArgumentException($"companion '{companion}' is not a loft or a blob"),
            };
            var best = 0.0;
            var bestD = float.MaxValue;
            for (var i = 0; i <= 400; i++)
            {
                var d = spline.PointAt(i / 400f).DistanceSquaredTo(root);
                if (d < bestD) { bestD = d; best = i / 400.0; }
            }
            return best;
        }

        private static double Sq(double v) => v * v;
    }

    // =================================================================================================================
    // One piece's expansion
    // =================================================================================================================

    /// <summary>The expansion of one piece for one build and head (spec 3.1.5's forms, spec 5.2's recipe).</summary>
    private sealed class Run
    {
        private readonly PieceBuilder _b;
        private readonly BaseGeometry _geo;
        private readonly KitPiece _p;
        private readonly LookPiece _look;
        private readonly bool _muted;
        private readonly string _id;
        private readonly List<string> _notices;
        private readonly string _buildId;     // the id the parts are named after: the right twin of an ".L" piece
        private readonly string _side;        // "R" while building (an ".L" piece is mirrored at the end), or ""
        private readonly double[] _params;
        private int _next;                    // the next unread placement parameter
        private readonly KitLayering _layering;
        private readonly List<(JsonObject Json, string Path)> _json = new();
        private readonly Dictionary<string, string> _formPartId = new(StringComparer.Ordinal);
        // D110: the companion shells emitted with each shell part, so a cut that carves the shell carves them too.
        private readonly Dictionary<string, List<string>> _companionShells = new(StringComparer.Ordinal);
        private string? _firstMass;

        // Revision 3's frames (see the class header). Each is the identity until its data exists: _frame is the race's
        // hanging and posture frames, _canon the canonical maps (the identity for a race-owned piece, which is authored
        // on its own body, and for every kit without a canon block), _gear the race's rigid gear scale under the maps
        // (exactly 1 when they are off) and _restLeg the build's rest crouch (null without one, or when every angle is
        // 0: an all-zero crouch is the identity, and reading it as absent keeps the arithmetic on the straight-leg path,
        // as LookOutfit's placer does).
        private readonly RaceFrame _frame;
        private readonly CanonMap _canon;
        private readonly bool _mapped;
        private readonly double _gear;
        private readonly KitRestLeg? _restLeg;
        private readonly bool _postured;

        public Run(PieceBuilder b, BaseGeometry geo, KitPiece p, LookPiece look, bool muted, string id, List<string> notices)
        {
            _b = b; _geo = geo; _p = p; _look = look; _muted = muted; _id = id; _notices = notices;
            _layering = b.Kit.Catalog.Layering;
            _side = p.Side.Length > 0 ? "R" : "";
            _buildId = p.Side == "L" ? p.AuthoredId[..^1] + "R" : p.Id;
            _params = ParseParams(look.Param);
            _frame = b.FrameOf(geo.Race, geo.Build);
            _canon = p.Race is null ? b.CanonOf(geo.Race, geo.Build, geo.Head) : CanonMap.Identity;
            _mapped = !_canon.IsIdentity;
            _gear = _mapped ? _canon.GearScale : 1.0;
            var rest = RaceTree.RestLeg(b.Kit.Catalog, geo.Race, geo.Build);
            _restLeg = rest is { HipFwdDeg: 0, HipOutDeg: 0, KneeFwdDeg: 0, KneeOutDeg: 0 } ? null : rest;
            _postured = RaceTree.RaceOf(b.Kit.Catalog, geo.Race)?.Posture is not null;
        }

        private static double[] ParseParams(string param)
        {
            if (string.IsNullOrEmpty(param)) return Array.Empty<double>();
            return param.Split(',').Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                ? v : throw new FormatException($"placement parameter '{t}' is not a number (spec 5.4)")).ToArray();
        }

        /// <summary>The next placement parameter in form order (LookOutfit's contract, spec 5.4). A look that carries
        /// fewer than the piece needs reads 0 (the bare base) with one notice: a placement the caller forgot is a
        /// visible gap in the records, never an exception that drops the piece.</summary>
        private double Param()
        {
            if (_next < _params.Length) return _params[_next++];
            _next++;
            return 0;
        }

        /// <summary>A reference written for the right side (".X") on the side being built.</summary>
        private string Side(string name) => name.Replace(".X", "." + (_side.Length > 0 ? _side : "R"), StringComparison.Ordinal);

        public BodyRecipe Execute()
        {
            for (var n = 0; n < _p.Forms.Count; n++) Expand(_p.Forms[n], n);
            if (_next != _params.Length)
                _notices.Add($"[people] piece '{_p.Id}' read {_next} placement parameter(s) but its look carried {_params.Length} ('{_look.Param}'); spec 5.4's order is LookOutfit's");

            // Parse every part with the body system's own parser and converter (spec 5.2): a piece cannot hold a part
            // the creature loader would refuse, and the conversion applies the defaults exactly once.
            var parsed = new List<BodyConfig.PartSpec>();
            foreach (var (json, path) in _json)
            {
                var list = new List<string>();
                parsed.Add(_b.Kit.Config.ParsePart(json, path, list));
                _notices.AddRange(list);
            }
            var defs = new List<PartDef>();
            var genKinds = new Dictionary<string, BodyGenKind>(StringComparer.Ordinal);
            foreach (var spec in parsed)
            {
                if (spec is BodyConfig.GenSpec g)
                {
                    defs.AddRange(ExpandGenerator(g, defs));
                    genKinds[g.Id] = g.Gen;
                    continue;
                }
                defs.Add(BodyRules.ToDef(spec, _geo.BoneById, _geo.PointOnBone));
            }

            // An ".L" piece is its right twin mirrored with CBS's mirror (spec 3.1.4): every point, rotation and
            // reference (bone, rides, join) flips with it, so the left can never drift from the right.
            if (_p.Side == "L")
            {
                defs = defs.Select(BodyRules.Mirror).ToList();
                genKinds = genKinds.ToDictionary(kv => BodyRules.MirrorId(kv.Key), kv => kv.Value, StringComparer.Ordinal);
            }

            var keys = new List<string>();
            foreach (var d in defs)
            {
                if (!keys.Contains(d.Swatch)) keys.Add(d.Swatch);
                foreach (var r in d.Regions)
                {
                    if (r.Swatch.Length > 0 && !keys.Contains(r.Swatch)) keys.Add(r.Swatch);
                    if (r.Stops is { } st) foreach (var s in st) if (!keys.Contains(s.Swatch)) keys.Add(s.Swatch);
                }
            }
            var palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal);
            foreach (var k in keys) palette[k] = _b.SurfaceSwatch(k, _look.Material, _p.Slot, _muted, _notices, _geo, _p);
            return _b.Finish(_geo, _id, defs, palette, genKinds);
        }

        /// <summary>A generator in a piece expands as the resolver expands one (spec 5.2): BodyGeometry.Expand against
        /// the base bones, its host any part of the piece expanded so far or of the base body. No shipped piece has one.</summary>
        private IEnumerable<PartDef> ExpandGenerator(BodyConfig.GenSpec g, List<PartDef> sofar)
        {
            var hosts = new Dictionary<string, BodyGeometry.Shape>(StringComparer.Ordinal);
            BodyGeometry.Shape? Host(string hid)
            {
                if (hosts.TryGetValue(hid, out var h)) return h;
                var d = sofar.FirstOrDefault(x => x.Id == hid) ?? _geo.Parts.GetValueOrDefault(hid);
                return d is null ? null : hosts[hid] = BodyGeometry.Bake(d, _geo.Splines, 0f, d.Fuse == Fuse.Detail);
            }
            var joints = new List<(string, Vector3)> { (BodyRules.RootJoint, Vector3.Zero) };
            foreach (var b in _geo.Recipe.Bones) foreach (var j in b.Joints) joints.Add((BodyRules.JointId(b.Id, j), b.Ctrl[j]));
            var count = g is BodyConfig.TinesSpec t ? t.At.Length
                      : g.Count.Lo == g.Count.Hi ? g.Count.Lo : new StableSeed($"{_id}:{g.Id}:count").Int(g.Count.Lo, g.Count.Hi);
            var res = BodyGeometry.Expand(g, count, new BodyGeometry.GenContext
            {
                EnemyId = _id, Bones = _geo.Splines, Host = Host, Joints = joints,
            });
            foreach (var n in res.Notices) _notices.Add(n);
            if (res.Bones.Count > 0)
                throw new FormatException($"generator '{g.Id}' adds bones; a piece shares the base body's bones and adds none (spec 5.2)");
            return res.Parts;
        }

        // ---- the forms ----------------------------------------------------------------------------------------------

        private string PartId(KitForm f, int n) => f.Id.Length > 0 ? f.Id : $"{_buildId}.{n}";

        private string Path(int n) => $"{_p.Id}.parts[{n}]";

        private void Add(JsonObject json, string path, bool mass, int n, KitForm f)
        {
            _json.Add((json, path));
            var id = (string)json["id"]!;
            _formPartId.TryAdd(f.Id.Length > 0 ? f.Id : $"#{n}", id);
            if (mass) _firstMass ??= id;
        }

        private void Expand(KitForm f, int n)
        {
            switch (f.Kind)
            {
                case KitFormKind.Shell: Shell(f, n); break;
                case KitFormKind.Band: Band(f, n); break;
                case KitFormKind.Tube: Tube(f, n); break;
                case KitFormKind.Pad: Pad(f, n); break;
                case KitFormKind.Panel: Panel(f, n); break;
                case KitFormKind.Studs: Studs(f, n); break;
                case KitFormKind.Cut: Cut(f, n); break;
                case KitFormKind.Part: Part(f, n); break;
                default: throw new FormatException($"{Path(n)}: form {f.Kind} has no expansion (spec 3.1.5)");
            }
        }

        // ---- revision 3's frames (see the class header) ----------------------------------------------------------------

        /// <summary>
        /// D100 rule 1: a bone s authored on the canonical body, carried to this body on the part's bone. The same reading
        /// as LookOutfit's placer, part for part, so the t_out the placer measured at an s is the t_out here: the torso
        /// loft follows the spine and the arm and leg lofts their own bones; any other part (the neck, a blob, a loft with
        /// its own ctrl) is never mapped. Off the maps (a race-owned piece, a kit without canon) it returns the very double
        /// it was given, so every Planoman expression is the one it was.
        /// </summary>
        private double MapS(string part, double s)
            => _mapped && MappedBone(part) is { } bone ? _canon.BoneS(bone, s) : s;

        private static string? MappedBone(string part)
            => part == "torso" ? "spine"
             : part.StartsWith("arm.", StringComparison.Ordinal) || part.StartsWith("leg.", StringComparison.Ordinal) ? part
             : null;

        /// <summary>A shell's t (or a tube's d) at a body-frame s: the form's own ValueAt when its keys are not mapped
        /// (the identical delegate, so the identical arithmetic), else linear between its keys' mapped positions and held
        /// past the ends, exactly as the placer's ValueAt reads it.</summary>
        private Func<double, double> MapT(KitForm f, string part)
        {
            if (!_mapped || MappedBone(part) is null || f.Keys.Count == 0) return f.ValueAt;
            var keys = f.Keys.Select(k => (S: MapS(part, k.S), k.V)).ToArray();
            return s =>
            {
                if (s <= keys[0].S) return keys[0].V;
                for (var i = 1; i < keys.Length; i++)
                    if (s <= keys[i].S)
                    {
                        var (s0, v0) = keys[i - 1];
                        var (s1, v1) = keys[i];
                        return s1 - s0 <= 1e-12 ? v1 : v0 + (v1 - v0) * (s - s0) / (s1 - s0);
                    }
                return keys[^1].V;
            };
        }

        /// <summary>A form's t keys at their body-frame s (the re-sampling keeps their corners, spec 3.1.5).</summary>
        private IEnumerable<double> MappedKeys(KitForm f, string part) => f.Keys.Select(k => MapS(part, k.S));

        /// <summary>
        /// D106, the posture frame: the rotation a form anchored on <paramref name="joint"/> takes on a postured race,
        /// upright as authored and turned with the posture's rotation of that joint (spine.2: the upper body; neck.0: and
        /// the neck; head.0 and jaw.0: and the head; an added bone: as its parent). The posture turns about z only (it
        /// tips +y toward +x), so the turn is RotZ of the total angle RaceFrame reports. Identity on every unpostured race.
        /// </summary>
        private PieceRotation PostureTurn(string joint)
        {
            if (!_postured) return PieceRotation.Identity;
            var deg = _frame.PostureTurnDeg(joint);
            return deg == 0 ? PieceRotation.Identity : PieceRotation.RotZ(-deg);
        }

        /// <summary>The turn an authored offset, direction or rotation takes at a base part or joint: the hanging frame's on
        /// an arm chain (D78), else the posture frame's at the joint the part rides there.</summary>
        private PieceRotation FrameTurn(string partOrJoint, double s = 0)
        {
            if (IsArmChain(partOrJoint)) return HangTurn(partOrJoint);
            if (!_postured) return PieceRotation.Identity;
            var joint = _geo.Parts.ContainsKey(partOrJoint) ? _geo.RidesAt(partOrJoint, s) : partOrJoint;
            return PostureTurn(joint);
        }

        private static bool IsArmChain(string partOrJoint)
            => partOrJoint.StartsWith("arm.R", StringComparison.Ordinal) || partOrJoint.StartsWith("hand.R", StringComparison.Ordinal)
               || partOrJoint.StartsWith("arm.L", StringComparison.Ordinal) || partOrJoint.StartsWith("hand.L", StringComparison.Ordinal);

        /// <summary>
        /// Spec 3.1.5's frames for an ABSOLUTE point (a race's crest spike, trailer root or talon; a strut's end) riding
        /// <paramref name="joint"/>: on an arm chain the point is in the race's unpostured hanging frame and is turned into
        /// the bind about hangCtrl[0], carried by the posture's shoulder displacement and shifted by the build's armZ; on a
        /// leg chain it is shifted with the leg by the build's legZ (S1b departure 2: Compose moves the race's toes so); on
        /// anything the posture carries it is turned upright-to-postured. All three through RaceFrame, the one
        /// implementation Compose moves the race's own anatomy with, so a feature never parts from what it grows on. A
        /// left-side joint is the right side's mirror: mirrored in, framed, mirrored out.
        /// </summary>
        private Vector3 AbsolutePoint(string? joint, Vector3 p)
        {
            if (joint is null) return p;
            var left = joint.Contains(".L.", StringComparison.Ordinal);
            var v = new KitVec(p.X, p.Y, left ? -p.Z : p.Z);
            KitVec w;
            if (joint.StartsWith("arm.", StringComparison.Ordinal)) w = _frame.ArmPoint(v);
            else if (joint.StartsWith("leg.", StringComparison.Ordinal)) w = new KitVec(v.X, v.Y, v.Z + _frame.LegShift);
            else w = _frame.PosturePoint(joint.Replace(".L.", ".R.", StringComparison.Ordinal), v);
            return new Vector3((float)w.X, (float)w.Y, (float)(left ? -w.Z : w.Z));
        }

        /// <summary>The Euler rotation (degrees) of an absolute rigid part riding <paramref name="joint"/>, turned by the
        /// same frame as its points (the bind on an arm chain, the posture elsewhere); a leg shift does not turn.</summary>
        private KitVec AbsoluteRot(string? joint, KitVec rotDeg)
        {
            if (joint is null || joint.StartsWith("leg.", StringComparison.Ordinal)) return rotDeg;
            var left = joint.Contains(".L.", StringComparison.Ordinal);
            // A left-side rotation is the right side's mirrored (the mirror across z flips the x and y Euler angles).
            var r = left ? new KitVec(-rotDeg.X, -rotDeg.Y, rotDeg.Z) : rotDeg;
            r = joint.StartsWith("arm.", StringComparison.Ordinal) ? _frame.BindRot(r) : _frame.PostureRot(joint.Replace(".L.", ".R.", StringComparison.Ordinal), r);
            return left ? new KitVec(-r.X, -r.Y, r.Z) : r;
        }

        /// <summary>Whether an absolute part riding <paramref name="joint"/> is turned at all (a blob, slab or facet with no
        /// rot then gains one, because a turned ellipsoid is no longer axis-aligned - Compose's MovePart rule).</summary>
        private bool AbsoluteTurns(string? joint)
            => joint is not null && !joint.StartsWith("leg.", StringComparison.Ordinal)
               && (joint.StartsWith("arm.", StringComparison.Ordinal) || _postured && _frame.PostureTurnDeg(joint.Replace(".L.", ".R.", StringComparison.Ordinal)) != 0);

        /// <summary>D100 rule 3's per-axis factor at a named anchor (the look's blob radius over the canonical one), or
        /// null off the maps, where an anchored number is read exactly as written.</summary>
        private KitVec? AnchorK(KitPlace place)
            => _mapped && place.Mode == "anchor" ? _canon.AnchorScale(Side(place.Target), new KitVec(1, 1, 1)) : null;

        /// <summary>
        /// D100 rule 3 on one positional number of an anchored form (an offset, a loft's ctrl offset, a stud step): its
        /// numeric terms scale by the axis factor k while its R terms read the look's blob, so R + d becomes R + d k =
        /// R(1 + d / R_c) on the canonical blob's own terms. Every expression here is affine in R, so the numeric term is
        /// the expression's value at R = 0, and the mapped value is the value at the look's R plus that term times (k - 1).
        /// </summary>
        private static double MapAnchored(JsonNode? n, KitVec? r, double k) => Ev(n, r) + Ev(n, new KitVec(0, 0, 0)) * (k - 1);

        /// <summary>
        /// The offset an anchored place that writes none stands in on the maps: a zero triple of DOUBLE JsonValues. KitExpr
        /// reads a number with GetValue&lt;double&gt;, which refuses a JsonValue built from an int (only a parsed number
        /// converts freely), so a triple of integer literals threw and drew the form as the marked placeholder (FX-2S, S7a's
        /// departure 1: the great helm's horn). A fresh array each time: a JsonNode has one parent, and the caller may not
        /// be the last to hold it.
        /// </summary>
        private static JsonArray ZeroOff() => new(0.0, 0.0, 0.0);

        /// <summary>A positional triple of an anchored form, mapped axis by axis when <paramref name="k"/> is set.</summary>
        private static Vector3 AnchoredVec(JsonNode? n, KitVec? r, KitVec? k)
        {
            if (k is not { } kk) return Vec3(n, r);
            var a = n as JsonArray ?? throw new FormatException("expected an [x, y, z] triple");
            if (a.Count != 3) throw new FormatException("expected an [x, y, z] triple");
            return new Vector3((float)MapAnchored(a[0], r, kk.X), (float)MapAnchored(a[1], r, kk.Y), (float)MapAnchored(a[2], r, kk.Z));
        }

        /// <summary>
        /// D100 rules 3 and 4 on a placed part's SIZES, written back as numbers before anything reads them (a seat stands a
        /// part off by its half depth, so the size must be final first). On a named anchor an R term is mapped as an
        /// offset is (R + d becomes R + d k, so cap.band's R.y - 0.086 keeps a positive height on a smaller head) and a
        /// cut's every half-size or radius scales by k (a face opening follows the face); every other bare size is rigid
        /// gear and scales by the race's gearScale (a feather, a horn's profile, a pad, a stud), and a cut off an anchor
        /// keeps its size. Off the maps nothing is touched.
        /// </summary>
        private void MapSizes(JsonObject o, KitVec? r, KitVec? k, bool cut)
        {
            if (!_mapped) return;
            double Map(JsonNode? n, int axis)
            {
                var v = Ev(n, r);
                if (k is { } kk && r is not null)
                {
                    var ka = axis switch { 0 => kk.X, 1 => kk.Y, 2 => kk.Z, _ => (kk.X + kk.Y + kk.Z) / 3 };
                    if (n is JsonValue sv && sv.GetValueKind() == JsonValueKind.String && sv.GetValue<string>().Contains('R'))
                        return MapAnchored(n, r, ka);
                    if (cut) return v * ka;
                }
                return cut ? v : v * _gear;
            }
            foreach (var key in new[] { "radii", "half" })
                if (o[key] is JsonArray a && a.Count == 3)
                    o[key] = new JsonArray(Map(a[0], 0), Map(a[1], 1), Map(a[2], 2));
            foreach (var key in new[] { "radius", "halfDepth" })
                if (o[key] is { } n) o[key] = Map(n, -1);
            if (o["tip"] is JsonArray tip && tip.Count == 2) o["tip"] = new JsonArray(Map(tip[0], -1), Map(tip[1], -1));
            if (o["prof"] is JsonArray prof && !cut)
                o["prof"] = new JsonArray(prof.OfType<JsonArray>().Select(kp => (JsonNode)new JsonArray(
                    Ev(kp[0], null), Ev(kp[1], null) * _gear, Ev(kp[2], null) * _gear)).ToArray());
        }

        /// <summary>The companion map of this race's body (D110): companion part -> the base part whose shells carry it,
        /// both sides listed (the race's own, which starts from G's, or G's on a kit with no race block).</summary>
        private IReadOnlyDictionary<string, string> Companions()
            => RaceTree.RaceOf(_b.Kit.Catalog, _geo.Race)?.ShellWith ?? _b.Kit.Catalog.ShellWith;

        /// <summary>How far, in arc fraction of the shelled loft, a span end may stop short of a companion's root and
        /// still "reach" it (D110): a torso shell ending at s 1 reaches a trapezius rooted at the neck, a sleeve starting at
        /// arm s 0 the deltoid cap over the shoulder, and a cuff from arm s 0.75 does not.</summary>
        private const double CompanionReach = 0.05;

        /// <summary>
        /// D110: every base part whose shellWith names this shell's base part is shelled with it, over its whole length,
        /// with the shell's largest t, as part of the same piece, when the shell's span reaches the companion's root - so a
        /// tunic covers the trapezius it would otherwise leave standing proud at the shoulder line, and a sleeve the deltoid
        /// cap. A companion is a loft (on a bone or its own ctrl) or a blob, shelled as SH shells either. Revision 2's base
        /// has no companions, so no Planoman piece changes.
        /// </summary>
        private void ShellCompanions(KitForm f, int n, string basePart, string shellId, double s0, double s1,
                                     Func<double, double> t, IEnumerable<double> keys)
        {
            if (_geo.Parts[basePart] is not LoftDef) return;
            List<string>? emitted = null;
            foreach (var (companion, target) in Companions())
            {
                if (target != basePart || !_geo.Parts.TryGetValue(companion, out var cp)) continue;
                var root = _geo.RootSOn(basePart, companion);
                if (root < s0 - CompanionReach || root > s1 + CompanionReach) continue;
                // The shell's largest t: t is piecewise linear in s, so its maximum over the span sits at an end or a key.
                var tMax = new[] { s0, s1 }.Concat(keys.Where(k => k > s0 && k < s1)).Max(t);
                var id = $"{shellId}.with.{companion}";
                var json = cp is BlobDef
                    ? BlobShellJson(_geo, id, companion, tMax, _p.Surface)
                    : ShellJson(_geo, id, companion, 0, 1, _ => tMax, CapsOf((LoftDef)cp), _p.Surface);
                Add(json, Path(n), true, n, f);
                (emitted ??= new List<string>()).Add(id);
            }
            if (emitted is not null) _companionShells[shellId] = emitted;
        }

        // ---- the forms ----------------------------------------------------------------------------------------------

        /// <summary>
        /// SH (spec 3.1.5): a copy of the build's base part. A loft keeps its bone, takes the span and caps (the base
        /// part's caps where the form names none) and gets its profile RE-SAMPLED in its own span's parameter: keys
        /// at s' = 0, 1/8, ..., 1 plus every base key and every t key inside the span, each a(s') = a_base(s) + t(s),
        /// b(s') = b_base(s) + t(s), with s = s0 + (s1 - s0) s' the bone's own s and t linear between its keys. A
        /// blob gets radii + t. Fuse mass. A layer-2 shell is raised to t_under + tMin (spec 3.1.3), t_under being its
        /// placement parameter. Revision 3: the span and the t keys are carried by the canonical map (rule 1), a loft
        /// with its own ctrl is shelled along its own spline (D110, fact 111), and its companions are shelled with it.
        /// </summary>
        private void Shell(KitForm f, int n)
        {
            var basePart = Side(f.Base);
            var authored = MapT(f, basePart);
            Func<double, double> t = authored;
            if (_p.Layer >= 2)
            {
                var floor = Param() + _layering.TMin;
                t = s => Math.Max(authored(s), floor);
            }
            var id = PartId(f, n);
            var s0 = MapS(basePart, f.S0);
            var s1 = MapS(basePart, f.S1);
            var keys = MappedKeys(f, basePart).ToArray();
            JsonObject json;
            if (_geo.Parts[basePart] is BlobDef)
                json = BlobShellJson(_geo, id, basePart, t(0), _p.Surface);
            else
            {
                var caps = f.Json["caps"] is JsonArray ca ? ((string)ca[0]!, (string)ca[1]!) : CapsOf(_geo.Loft(basePart));
                json = ShellJson(_geo, id, basePart, s0, s1, t, caps, _p.Surface, keys);
                // AR2a, THE ONE PASS-THROUGH OF D174: a layered shell's or patch's theta keys, written by LayerBuilder in
                // the layered grammar (canonical bone s, body theta: torso 0 front and 90 right, limbs 0 front and 90
                // outer, spec 3.8.1) and laid onto THIS loft's sections (the loft's own s across the span, the section
                // angle from N toward B of the very frame the mesher draws the shell in). Only a layered form carries the
                // key, so no revision-3 shell's text moves.
                if (f.Json["thetaT"] is JsonArray tt) json["thetaT"] = ThetaSections(tt, basePart, s0, s1);
            }
            // AR2a (D175): a layered shell may be meshed at some levels only (the whole asset where a narrow cut is not
            // made, the cut asset where it is) and carry its masked gap paint; both keys are passed as written, and no
            // revision-3 shell form has either.
            if (f.Json["lods"] is JsonValue lods) json["lods"] = lods.DeepClone();
            if (f.Json["regions"] is JsonArray regions) json["regions"] = regions.DeepClone();
            Add(json, Path(n), true, n, f);
            ShellCompanions(f, n, basePart, id, s0, s1, t, keys);
        }

        /// <summary>
        /// D174's pass-through (AR2a): the layered theta keys <c>[[s, [[theta, dt], ...]], ...]</c> (canonical bone s, body
        /// theta in degrees) as this loft's <c>thetaT</c> <c>[[s', [[phi, dt], ...]], ...]</c>: s carried by the canonical
        /// map like the span and the t keys (rule 1), then to the loft's own parameter s' = (s - s0) / (s1 - s0) (the
        /// mesher's ThetaDt reads s'), and theta turned into the section angle phi, measured from N toward B of the frame the
        /// mesher draws this shell along (<see cref="LayerGeometry.SectionAngleDeg"/>, the one conversion AssetField's
        /// samples read too, so the field the keys make and the anchors published over it agree). A station outside the
        /// span clamps to its end and a second station at one s' is dropped: the loader wants s' strictly rising.
        /// </summary>
        private JsonArray ThetaSections(JsonArray tt, string basePart, double s0, double s1)
        {
            var len = s1 - s0;
            var sections = new JsonArray();
            var last = double.NegativeInfinity;
            foreach (var node in tt)
            {
                if (node is not JsonArray { Count: 2 } sec || sec[1] is not JsonArray keys || keys.Count == 0)
                    throw new FormatException($"piece '{_p.Id}': a thetaT station is [s, [[theta, dt], ...]] (D174)");
                var sBody = MapS(basePart, sec[0]!.GetValue<double>());
                var sp = R6(len > 1e-9 ? Math.Clamp((sBody - s0) / len, 0, 1) : 0);
                if (sp <= last) continue;
                last = sp;
                var mapped = new JsonArray();
                foreach (var k in keys)
                {
                    var key = (JsonArray)k!;
                    var phi = LayerGeometry.SectionAngleDeg(_geo, basePart, sBody, key[0]!.GetValue<double>());
                    mapped.Add(new JsonArray(R6(phi), R6(key[1]!.GetValue<double>())));
                }
                sections.Add(new JsonArray(sp, mapped));
            }
            return sections;
        }

        /// <summary>BD (spec 3.1.5): a shell spanning [s - w/2, s + w/2], flat caps, a uniform t = t_out(s) + d, so it
        /// stands d proud of whatever shell is under it at s. Revision 3: s is carried by the canonical map and w kept (a
        /// band's width is a width, not a place), as the placer reads it; the base may be a loft with its own ctrl.</summary>
        private void Band(KitForm f, int n)
        {
            var t = Param() + f.BandD;
            var basePart = Side(f.Base);
            var s = MapS(basePart, f.BandS);
            var json = ShellJson(_geo, PartId(f, n), basePart, Math.Max(0, s - f.BandW / 2), Math.Min(1, s + f.BandW / 2),
                                 _ => t, ("flat", "flat"), _p.Surface);
            Add(json, Path(n), true, n, f);
        }

        /// <summary>
        /// TB (spec 3.1.5): a rigid loft through the bone's rest spline sampled at 5 points over the span, its profile
        /// r_base(s) + t_outMax + standoff + d(s) (t_outMax the placement parameter, standoff layering.standoff), caps
        /// flat/flat, riding the named joint. Always relative to what is under it, so a tube can never sit inside the
        /// sleeve or trouser it rings. The bone is the BOUND bone, so a tube on the arm needs no hanging-frame turn.
        /// Revision 3: the span and the d keys are carried by the canonical map (rule 1).
        /// </summary>
        private void Tube(KitForm f, int n)
        {
            var bone = Side(f.Bone);
            var joint = Side(f.Joint);
            var tOutMax = Param();
            var basePart = bone == "spine" ? "torso" : bone;
            var loft = _geo.Loft(basePart);
            var spline = _geo.Splines[bone];
            var s0 = MapS(basePart, f.S0);
            var s1 = MapS(basePart, f.S1);
            var d = MapT(f, basePart);
            var ctrl = new JsonArray();
            for (var i = 0; i < 5; i++)
                ctrl.Add(V(spline.PointAt((float)(s0 + (s1 - s0) * i / 4.0))));
            var samples = SpanSamples(s0, s1, MappedKeys(f, basePart).Concat(loft.Prof.Select(k => (double)k.S)));
            var prof = new JsonArray();
            foreach (var sp in samples)
            {
                var s = s0 + (s1 - s0) * sp;
                var (a, b) = _geo.ProfileAt(loft, s);
                var add = tOutMax + _layering.Standoff + d(s);
                prof.Add(new JsonArray(R6(sp), R6(a + add), R6(b + add)));
            }
            var json = new JsonObject
            {
                ["id"] = PartId(f, n), ["kind"] = "loft", ["ctrl"] = ctrl, ["prof"] = prof,
                ["caps"] = new JsonArray("flat", "flat"), ["rides"] = joint, ["swatch"] = _p.Surface,
            };
            Add(json, Path(n), true, n, f);
        }

        /// <summary>PD (spec 3.1.5, D82): a superellipsoid (e 3.0) seated on the outermost surface, its thin axis along
        /// the seat's direction and its depth along the body's front-back axis, radii (depth, thickness, width) by
        /// step, 30% apart (KitCatalog.PadRadii). Revision 3: the radii scale by the race's gearScale (D100 rule 4).</summary>
        private void Pad(KitForm f, int n)
        {
            var place = f.Place!;
            var tOut = Param();
            var seat = Seat(place, tOut);
            var radii = KitCatalog.PadRadii[Math.Clamp(f.PadStep, 1, 4) - 1];
            if (_mapped) radii = new KitVec(radii.X * _gear, radii.Y * _gear, radii.Z * _gear);
            var y = seat.Dir;
            var basis = SeatBasis(seat.Turn, y, new Vector3(1, 0, 0));
            var centre = seat.Anchor + y * (float)(place.Standoff + radii.Y) + seat.Turn.Apply(Off(place, null));
            var json = new JsonObject
            {
                ["id"] = PartId(f, n), ["kind"] = "blob", ["center"] = V(centre),
                ["radii"] = new JsonArray(R6(radii.X), R6(radii.Y), R6(radii.Z)), ["e"] = 3.0, ["rot"] = Euler(basis),
                ["rides"] = seat.Rides, ["swatch"] = _p.Surface,
            };
            Add(json, Path(n), true, n, f);
        }

        /// <summary>
        /// PN (spec 3.1.5, D72, D83, D89): a rigid slab (a scalloped membrane with <c>scallop</c>) hanging from body-space
        /// y = top down by length, its inner face standoff outside the outermost present leg shell at top and moved out
        /// along its side by the hinge offset (both placement parameters: LookOutfit samples every bulge below the top),
        /// then flared outward by flare degrees about its top inner edge, riding its joint. Revision 3: the top and the
        /// bottom are carried by the height map and the panel is hung in the rest frame (<see cref="PanelFrame"/>).
        /// </summary>
        private void Panel(KitForm f, int n)
        {
            var tTop = Param();
            var hinge = Param();
            var (frame, length) = PanelFrame(f, tTop, hinge);
            var o = f.Json;
            double Num(string k) => o[k]!.GetValue<double>();
            var thick = Num("thick");
            var width = Num("width");
            JsonObject json;
            if (o["scallop"] is JsonArray sc)
            {
                var count = (int)sc[0]!.GetValue<double>();
                var depth = sc[1]!.GetValue<double>();
                var spars = new JsonArray();
                for (var j = 0; j <= count; j++)
                {
                    var zj = -width / 2 + width * j / count;
                    spars.Add(new JsonArray(V(frame.At(thick / 2, 0, zj)), V(frame.At(thick / 2, -length, zj))));
                }
                json = new JsonObject
                {
                    ["id"] = PartId(f, n), ["kind"] = "membrane", ["spars"] = spars, ["thickness"] = R6(thick),
                    ["scallop"] = new JsonArray((double)count, R6(depth)), ["rides"] = frame.Joint, ["swatch"] = _p.Surface,
                };
            }
            else
            {
                json = new JsonObject
                {
                    ["id"] = PartId(f, n), ["kind"] = "slab", ["center"] = V(frame.At(thick / 2, -length / 2, 0)),
                    ["half"] = new JsonArray(R6(thick / 2), R6(length / 2), R6(width / 2)),
                    ["rot"] = Euler(frame.Rot), ["rides"] = frame.Joint, ["swatch"] = _p.Surface,
                };
            }
            Add(json, Path(n), json["kind"]!.GetValue<string>() == "slab", n, f);
        }

        /// <summary>
        /// ST (spec 3.1.5): n six-sided facets, tip (r, 0) unless given, half depth r/2, each pointing out along its
        /// axis (the facet's local y). Seated: stud k sits at @seat(part, s0 + k ds, dir0 turned k dang about the bone)
        /// with standoff 0, each on its own t_out, so a row follows the surface. Anchored: stud k sits at the anchor
        /// plus off plus k step, pointing away from the anchored blob's centre. Revision 3: each stud's s is carried by
        /// the canonical map, an anchored row's off and step by the anchor's, and r and the tip are rigid gear (D100).
        /// </summary>
        private void Studs(KitForm f, int n)
        {
            var o = f.Json;
            var place = f.Place!;
            var r = f.StudR * _gear;
            var (tipTop, tipBottom) = o["tip"] is JsonArray tip ? (Ev(tip[0], null) * _gear, Ev(tip[1], null) * _gear) : (r, 0.0);
            var baseId = PartId(f, n);
            for (var k = 0; k < f.StudCount; k++)
            {
                Vector3 centre, axis;
                string rides;
                PieceRotation turn;
                if (place.Mode == "seat")
                {
                    var ds = o["ds"]!.GetValue<double>();
                    var dang = o["dang"]!.GetValue<double>();
                    var tOut = Param();
                    var s = place.S0 + k * ds;
                    var seat = Seat(place, tOut, s, dang * k);
                    axis = seat.Dir;
                    centre = seat.Anchor + axis * (float)(r / 2);
                    rides = seat.Rides;
                    turn = seat.Turn;
                }
                else
                {
                    var anchor = Anchor(place);
                    var ak = AnchorK(place);
                    var step = AnchoredVec(o["step"], anchor.R, ak);
                    var off = ak is null ? Off(place, anchor.R) : AnchoredVec(place.Json["off"] ?? ZeroOff(), anchor.R, ak);
                    centre = anchor.Point + anchor.Turn.Apply(off + step * k);
                    var away = centre - anchor.Point;
                    axis = away.LengthSquared() > 1e-12f ? away.Normalized() : anchor.Turn.Apply(new Vector3(1, 0, 0)).Normalized();
                    rides = anchor.Rides;
                    turn = anchor.Turn;
                }
                var basis = SeatBasis(turn, axis, new Vector3(0, 0, 1));
                var json = new JsonObject
                {
                    ["id"] = $"{baseId}.{k}", ["kind"] = "facet", ["center"] = V(centre), ["rot"] = Euler(basis),
                    ["sides"] = 6.0, ["radius"] = R6(r), ["halfDepth"] = R6(r / 2), ["tip"] = new JsonArray(R6(tipTop), R6(tipBottom)),
                    ["rides"] = rides, ["swatch"] = _p.Surface,
                };
                Add(json, $"{Path(n)}[{k}]", false, n, f);
            }
        }

        /// <summary>
        /// CUT (spec 3.1.5, facts 19 and 71): the slab or blob with op subtract and a join naming the part it carves -
        /// the form named by <c>in</c>, else the piece's first MASS form - at k (default 0, a crisp edge). A cut whose
        /// carved form does not exist is written WITHOUT a join, so the body system's own parser refuses it and the piece
        /// is the marked placeholder (CutPiecesBuild's fixture), never a hood with no face opening. Revision 3 (D110): a
        /// cut carves the shell AND its companions - one subtract per carved part, because a join names one part - so a
        /// hood's face opening is open through the trapezius shell too.
        /// </summary>
        private void Cut(KitForm f, int n)
        {
            var json = PlacedPart(f, n, out _);
            json["op"] = "subtract";
            var carved = f.CutIn.Length > 0 ? _formPartId.GetValueOrDefault(f.CutIn) : _firstMass;
            if (carved is not null) json["join"] = new JsonObject { ["part"] = carved, ["k"] = R6(f.CutK) };
            Add(json, Path(n), false, n, f);
            if (carved is null || !_companionShells.TryGetValue(carved, out var companions)) return;
            foreach (var c in companions)
            {
                var also = (JsonObject)json.DeepClone();
                also["id"] = $"{json["id"]!.GetValue<string>()}.on.{c}";
                also["join"] = new JsonObject { ["part"] = c, ["k"] = R6(f.CutK) };
                Add(also, Path(n), false, n, f);
            }
        }

        /// <summary>A species part placed by a kit place (a seat, a named anchor, a joint or a panel's edge) or by an
        /// absolute centre: its expressions evaluated, its centre and rotation written, everything else as authored.</summary>
        private void Part(KitForm f, int n)
        {
            var json = PlacedPart(f, n, out var mass);
            Add(json, Path(n), mass, n, f);
        }

        private JsonObject PlacedPart(KitForm f, int n, out bool mass)
        {
            var o = (JsonObject)f.Json.DeepClone();
            foreach (var key in o.Select(kv => kv.Key).Where(k => k.StartsWith('_') || k is "form" or "place" or "in" or "k" or "width").ToList())
                o.Remove(key);
            var kind = f.PartKind;
            var cut = f.Kind == KitFormKind.Cut;
            o["id"] = PartId(f, n);
            // A generator keeps its "gen" key and has no "kind" (the species parser reads one or the other).
            if (!kind.StartsWith("gen:", StringComparison.Ordinal)) o["kind"] = kind;
            if (!o.ContainsKey("swatch")) o["swatch"] = _p.Surface;
            mass = f.IsMass;
            var place = f.Place;
            // AR2a: a layered part LayerBuilder computed in the BIND frame of this very body (a subtract fan, a hang's
            // panel, a lame on a blob, a strap through its seats) is written as it is: its numbers already stand on the
            // composed body after the canonical, posture and hanging frames, so turning them through those frames again
            // (AbsolutePart's rule for an AUTHORED absolute point) would move them twice. Only its references are
            // resolved. The marker key starts with '_' (stripped above), and no revision-3 form carries it.
            if (place is null && f.Json[LayerGeometry.FrameKey] is JsonValue fk && fk.TryGetValue<string>(out var layerFrame)
                && layerFrame == LayerGeometry.BindFrame)
            {
                if (o["rides"] is JsonValue brv && brv.TryGetValue<string>(out var brides)) o["rides"] = Side(brides);
                if (o["join"] is JsonObject bjo && bjo["part"] is JsonValue bjp && bjp.TryGetValue<string>(out var bjpart))
                    bjo["part"] = Side(bjpart);
                return o;
            }
            if (place is null)
            {
                if (kind.StartsWith("gen:", StringComparison.Ordinal))
                {
                    // A generator: numbers as authored, every expression evaluated without R.
                    Evaluate(o, null, 1.0);
                    return o;
                }
                return AbsolutePart(o, kind, cut, n);
            }
            Vector3 centre;
            PieceRotation turn;
            string rides;
            KitVec? r = null;
            KitVec? ak = null;
            var limb = 1.0;
            var rot = o["rot"] is JsonArray ra ? PieceRotation.FromEulerDegrees(Ev(ra[0], null), Ev(ra[1], null), Ev(ra[2], null)) : PieceRotation.Identity;
            switch (place.Mode)
            {
                case "anchor":
                {
                    var a = Anchor(place);
                    r = a.R;
                    ak = AnchorK(place);
                    MapSizes(o, r, ak, cut);
                    turn = a.Turn;
                    centre = a.Point + turn.Apply(ak is null ? Off(place, r) : AnchoredVec(place.Json["off"] ?? ZeroOff(), r, ak));
                    rides = a.Rides;
                    break;
                }
                case "joint":
                {
                    MapSizes(o, null, null, cut);
                    var joint = Side(place.Target);
                    var pivot = _geo.JointPivot(joint);
                    var chain = joint.StartsWith("arm.", StringComparison.Ordinal) || joint.StartsWith("leg.", StringComparison.Ordinal);
                    // Spec 3.1.5 "Rigid at a joint": on an arm or leg chain the offset and the part's size follow the
                    // build's limb thickness, so a spur or a fin stays on a thicker limb's surface. Revision 3: the race's
                    // build, whose limb is its own.
                    limb = chain && RaceTree.BuildsOf(_b.Kit.Catalog, _geo.Race).TryGetValue(_geo.Build, out var kb) ? kb.Limb : 1.0;
                    turn = FrameTurn(joint);
                    centre = pivot + turn.Apply(Off(place, null) * (float)limb);
                    rides = joint;
                    break;
                }
                case "seat":
                {
                    MapSizes(o, null, null, cut);
                    var tOut = Param();
                    var hd = place.HalfDepth;
                    var seat = Seat(place, tOut);
                    turn = seat.Turn;
                    var worldRot = turn * rot;
                    var half = hd ?? (kind == "membrane" ? Ev(o["thickness"], null) / 2 : HalfDepthAlong(o, kind, worldRot, seat.Dir));
                    centre = seat.Anchor + seat.Dir * (float)(place.Standoff + half) + turn.Apply(Off(place, null));
                    rides = o["rides"] is JsonValue rv ? Side(rv.GetValue<string>()) : seat.Rides;
                    if (kind == "membrane")
                    {
                        // The tabard (spec 3.1.6): a flat sheet over the seat's span, at the depth of the span's outermost
                        // point, `width` wide across, its two edges the spars (CBS's membrane lofts between spars).
                        var widthAxis = Perp(new Vector3(0, 0, 1), seat.Dir);
                        var w = Ev(f.Json["width"], null) / 2;
                        var depth = place.Standoff + half;
                        Vector3 At(double s) => seat.Plane(s) + seat.Dir * (float)depth;
                        var top = MapS(Side(place.Target), place.S1);
                        var bottom = MapS(Side(place.Target), place.S0);
                        o["spars"] = new JsonArray(
                            new JsonArray(V(At(top) + widthAxis * (float)w), V(At(bottom) + widthAxis * (float)w)),
                            new JsonArray(V(At(top) - widthAxis * (float)w), V(At(bottom) - widthAxis * (float)w)));
                        o["rides"] = rides;
                        Evaluate(o, null, 1.0, skipCtrl: true);
                        return o;
                    }
                    break;
                }
                case "panelEdge":
                {
                    MapSizes(o, null, null, cut);
                    var hostId = Side(place.Target);
                    var host = _b.Kit.Catalog.Pieces.TryGetValue(hostId, out var hp) ? hp
                        : throw new FormatException($"{Path(n)}: panelEdge '{hostId}' is not a piece");
                    var panel = host.Forms.FirstOrDefault(x => x.Kind == KitFormKind.Panel)
                        ?? throw new FormatException($"{Path(n)}: panelEdge '{hostId}' has no panel");
                    var tTop = Param();
                    var hinge = Param();
                    var (frame, length) = PanelFrame(panel, tTop, hinge);
                    var thick = panel.Json["thick"]!.GetValue<double>();
                    var hx = o["half"] is JsonArray hh ? Ev(hh[0], null) : 0;
                    // Spec 3.1.7: the hem sits on the panel's bottom edge, its inner face `out` outside the panel's
                    // outer face, in the panel's own frame (so it flares with it, and hangs in the rest frame with it).
                    centre = frame.At(thick + place.Out + hx, -length, 0);
                    turn = frame.Rot;
                    rides = frame.Joint;
                    break;
                }
                default:
                    throw new FormatException($"{Path(n)}: place mode '{place.Mode}' has no expansion (spec 3.1.5)");
            }
            if (kind == "loft")
            {
                // A placed loft's ctrl points are offsets from its place (the hood's rim, the brim, the horns, the
                // crescent, the bedroll), turned with it; on a mapped anchor they are offsets, mapped as one (rule 3).
                var pts = new JsonArray();
                foreach (var pt in (JsonArray)o["ctrl"]!)
                    pts.Add(V(centre + turn.Apply(AnchoredVec(pt, r, ak) * (float)limb)));
                o["ctrl"] = pts;
            }
            else o["center"] = V(centre);
            if (kind is "blob" or "slab" or "facet") o["rot"] = Euler(turn * rot);
            o["rides"] ??= rides;
            Evaluate(o, r, limb, skipCtrl: kind == "loft");
            return o;
        }

        /// <summary>
        /// A part with no place: an absolute centre or control points (a race's feature: a crest spike, a trailer, a fin;
        /// a strap or a yoke through seats). Each absolute point is taken through its frame (<see cref="AbsolutePoint"/>:
        /// the hanging frame on an arm chain, the posture elsewhere, the leg shift on a leg), and each control point that
        /// is a SEAT (spec 3.1.5 revision 3: "an L may list seats as its control points") is that seat's centre for the
        /// loft's half-depth, standing on the outermost present surface with its own t_out (a placement parameter, in
        /// control-point order, as a seated part's is). The loft rides the joint of its middle seat unless its row names
        /// one. The part's ".X" references resolve to the side being built; an ".L" piece is mirrored at the end.
        /// </summary>
        private JsonObject AbsolutePart(JsonObject o, string kind, bool cut, int n)
        {
            MapSizes(o, null, null, cut);
            string? rides = o["rides"] is JsonValue rv && rv.GetValueKind() == JsonValueKind.String ? Side(rv.GetValue<string>()) : null;
            if (rides is not null) o["rides"] = rides;
            if (o["join"] is JsonObject jo && jo["part"] is JsonValue jp && jp.GetValueKind() == JsonValueKind.String)
                jo["part"] = Side(jp.GetValue<string>());
            if (o["ctrl"] is JsonArray ctrl)
            {
                var count = ctrl.Count;
                var seatRides = new List<string>();
                var pts = new Vector3?[count];
                var seats = new List<(KitPlace Place, int Index)>();
                for (var i = 0; i < count; i++)
                    if (ctrl[i] is JsonObject so) seats.Add((SeatPlace(so, $"{Path(n)}.ctrl[{i}]"), i));
                // The joint the loft rides decides how its absolute points are framed, so it is settled first.
                foreach (var (place, i) in seats)
                {
                    var half = place.HalfDepth ?? LoftHalfDepth(o, count <= 1 ? 0 : i / (double)(count - 1));
                    var seat = Seat(place, Param());
                    pts[i] = seat.Anchor + seat.Dir * (float)(place.Standoff + half) + seat.Turn.Apply(Off(place, null));
                    seatRides.Add(seat.Rides);
                }
                if (rides is null && seatRides.Count > 0)
                {
                    rides = seatRides[seatRides.Count / 2];
                    o["rides"] = rides;
                }
                var outPts = new JsonArray();
                for (var i = 0; i < count; i++)
                    outPts.Add(V(pts[i] ?? AbsolutePoint(rides, Vec3(ctrl[i], null))));
                o["ctrl"] = outPts;
            }
            if (o["center"] is JsonArray ca) o["center"] = V(AbsolutePoint(rides, Vec3(ca, null)));
            if (kind is "blob" or "slab" or "facet" && AbsoluteTurns(rides))
            {
                var authored = o["rot"] is JsonArray ra ? new KitVec(Ev(ra[0], null), Ev(ra[1], null), Ev(ra[2], null)) : new KitVec(0, 0, 0);
                var turned = AbsoluteRot(rides, authored);
                o["rot"] = new JsonArray(R6(turned.X), R6(turned.Y), R6(turned.Z));
            }
            Evaluate(o, null, 1.0, skipCtrl: o["ctrl"] is not null);
            return o;
        }

        /// <summary>A loft's half-depth at its own fraction <paramref name="u"/> (where a control point stands): the larger
        /// of its profile's a and b there, linear between keys, so a strap through seats stands clear of the surface on
        /// whichever axis faces it.</summary>
        private static double LoftHalfDepth(JsonObject o, double u)
        {
            if (o["prof"] is not JsonArray prof || prof.Count == 0) return 0;
            var keys = prof.OfType<JsonArray>().Select(k => (S: Ev(k[0], null), R: Math.Max(Ev(k[1], null), Ev(k[2], null))))
                           .OrderBy(k => k.S).ToArray();
            if (u <= keys[0].S) return keys[0].R;
            for (var i = 1; i < keys.Length; i++)
                if (u <= keys[i].S)
                    return keys[i].S - keys[i - 1].S <= 1e-12 ? keys[i].R
                        : keys[i - 1].R + (keys[i].R - keys[i - 1].R) * (u - keys[i - 1].S) / (keys[i].S - keys[i - 1].S);
            return keys[^1].R;
        }

        /// <summary>A control point written as a seat (the catalog checked its grammar when it loaded, S1a's departure 3:
        /// <c>{ "seat": { part, s, dir }, standoff, halfDepth?, off? }</c>), read into the place a seated part carries.</summary>
        private static KitPlace SeatPlace(JsonObject o, string path)
        {
            var seat = o["seat"] as JsonObject ?? throw new FormatException($"{path}: a control point is [x, y, z] or a seat");
            var part = seat["part"]?.GetValue<string>() ?? throw new FormatException($"{path}.seat: no part");
            double s0, s1;
            if (seat["s"] is JsonArray sa) (s0, s1) = (sa[0]!.GetValue<double>(), sa[1]!.GetValue<double>());
            else s0 = s1 = seat["s"]?.GetValue<double>() ?? throw new FormatException($"{path}.seat: no s");
            var dirWord = "";
            KitVec dir;
            if (seat["dir"] is JsonValue dv && dv.GetValueKind() == JsonValueKind.String)
            {
                dirWord = dv.GetValue<string>();
                dir = dirWord switch
                {
                    "front" => new KitVec(1, 0, 0), "back" => new KitVec(-1, 0, 0), "outer" => new KitVec(0, 0, 1), "top" => new KitVec(0, 1, 0),
                    _ => throw new FormatException($"{path}.seat.dir: '{dirWord}' is not front|back|outer|top or [x,y,z]"),
                };
            }
            else
            {
                var v = Vec3(seat["dir"], null);
                var len = v.Length();
                if (len < 1e-9f) throw new FormatException($"{path}.seat.dir: a zero direction");
                dir = new KitVec(v.X / len, v.Y / len, v.Z / len);
            }
            var standoff = o["standoff"]?.GetValue<double>() ?? 0;
            double? halfDepth = o["halfDepth"] is { } hd ? hd.GetValue<double>() : null;
            var off = o["off"] is JsonArray oa ? Vec3(oa, null) : Vector3.Zero;
            return new KitPlace("seat", part, s0, s1, dirWord, dir, standoff, halfDepth, new KitVec(off.X, off.Y, off.Z), "", 0, o);
        }

        // ---- placement ----------------------------------------------------------------------------------------------

        /// <summary>A resolved seat: the anchor on the outermost present surface, the world direction, the turn the
        /// authored offsets and rotations take (the hanging frame's, on an arm chain), the joint it rides, and, for a
        /// seat over a span, the bone point at any s moved to the span's outermost depth (the tabard's spars).</summary>
        private sealed record SeatPoint(Vector3 Anchor, Vector3 Dir, PieceRotation Turn, string Rides, Func<double, Vector3> Plane);

        /// <summary>
        /// Spec 3.1.5 Seat. The direction is the authored word (front +x, back -x, outer +z on the right and -z on the
        /// left, top +y) or vector, turned from the hanging frame into the bind on an arm chain (D78) and, for a stud
        /// row, by its angle about the bone. One s: the outermost present surface there. A span: the outermost such point
        /// over the span decides the depth, and the anchor is the span's middle at that depth (a flat panel on a curved
        /// torso). It rides the joint that drives that s of the bone, or the blob's joint. Revision 3: the s (or span) is
        /// carried by the canonical map, the part may be a loft with its own ctrl (it rides that loft's joint), and on a
        /// postured race a seat ridden by the upper body has its direction turned with the posture (D106).
        /// </summary>
        private SeatPoint Seat(KitPlace place, double tOut, double? sAt = null, double turnDeg = 0)
        {
            var part = Side(place.Target);
            var s0 = MapS(part, sAt ?? place.S0);
            var s1 = MapS(part, sAt ?? place.S1);
            var turn = FrameTurn(part, (s0 + s1) / 2);
            var dir = place.DirWord switch
            {
                "front" => new Vector3(1, 0, 0),
                "back" => new Vector3(-1, 0, 0),
                "outer" => new Vector3(0, 0, part.EndsWith(".L", StringComparison.Ordinal) ? -1 : 1),
                "top" => new Vector3(0, 1, 0),
                _ => new Vector3((float)place.Dir.X, (float)place.Dir.Y, (float)place.Dir.Z),
            };
            dir = turn.Apply(dir).Normalized();
            var isBlob = _geo.Parts[part] is BlobDef;
            if (turnDeg != 0 && !isBlob)
            {
                var tangent = _geo.LoftSpline(_geo.Loft(part)).TangentAt((float)Math.Clamp(s0, 0, 1));
                dir = PieceRotation.AxisAngle(tangent, turnDeg).Apply(dir).Normalized();
            }
            var rides = _geo.RidesAt(part, (s0 + s1) / 2);
            if (isBlob || s1 - s0 < 1e-9)
            {
                var anchor = _geo.Surface(part, s0, dir, tOut);
                return new SeatPoint(anchor, dir, turn, rides, _ => anchor);
            }
            var best = double.NegativeInfinity;
            var steps = Math.Max(2, (int)Math.Ceiling((s1 - s0) / 0.01));
            for (var i = 0; i <= steps; i++)
            {
                var s = s0 + (s1 - s0) * i / steps;
                best = Math.Max(best, _geo.Surface(part, s, dir, tOut).Dot(dir));
            }
            Vector3 Plane(double s)
            {
                var c = _geo.Centre(part, s);
                return c + dir * (float)(best - c.Dot(dir));
            }
            return new SeatPoint(Plane((s0 + s1) / 2), dir, turn, rides, Plane);
        }

        /// <summary>A resolved named anchor (D73): the blob's rest centre, its build-scaled radii as R, the hanging-frame
        /// turn for a hand (the posture's for a postured race's head), and the blob's joint.</summary>
        private (Vector3 Point, KitVec R, PieceRotation Turn, string Rides) Anchor(KitPlace place)
        {
            var part = Side(place.Target);
            var blob = _geo.Blob(part);
            return (blob.Center, new KitVec(blob.Radii.X, blob.Radii.Y, blob.Radii.Z), FrameTurn(part), blob.Rides!);
        }

        /// <summary>
        /// D78, spec 3.1.5 "The hanging frame": a form anchored on an arm chain (a seat on arm.X or hand.X, @hand.X, a
        /// joint arm.X.n) is authored as if the arm hung straight down, and is turned into the bind by bindSplayDeg about
        /// the body's forward (x) axis: outward, toward +z on the right (the rotation KitLints.BindIsTheRotatedHang
        /// checks the base row against) and toward -z on the left. Turning the authored offsets, directions and
        /// rotations and placing them on the BOUND arm is the same as placing on the hanging arm and turning the result,
        /// because the bound arm is the hanging arm turned. Every other form: no turn. Revision 3: the bind is the ROOT's
        /// bindSplayDeg for every race (D101), so one turn serves them all; a race's own hang only moves the shoulder the
        /// turn is about, which a direction does not see.
        /// </summary>
        private PieceRotation HangTurn(string partOrJoint)
        {
            var right = partOrJoint.StartsWith("arm.R", StringComparison.Ordinal) || partOrJoint.StartsWith("hand.R", StringComparison.Ordinal);
            var left = partOrJoint.StartsWith("arm.L", StringComparison.Ordinal) || partOrJoint.StartsWith("hand.L", StringComparison.Ordinal);
            if (!right && !left) return PieceRotation.Identity;
            var a = _b.Kit.Catalog.BindSplayDeg;
            return PieceRotation.RotX(right ? -a : a);
        }

        /// <summary>The panel's frame (spec 3.1.5 PN): the pivot on its top inner edge and the rotation whose x is the
        /// side (out from the leg), y up and z across, flared about z so the bottom swings out; and the panel's length.
        /// Revision 3: a kit panel's top and bottom heights are carried by the canonical height map (rule 2; its length
        /// becomes the mapped top less the mapped bottom, so a robe that ended low on the canonical shin ends low on every
        /// shin), and with a rest crouch the panel is hung in the rest frame (<see cref="RestFramed"/>).</summary>
        private (PanelFrameResult Frame, double Length) PanelFrame(KitForm f, double tTop, double hinge)
        {
            var o = f.Json;
            double Num(string k) => o[k]!.GetValue<double>();
            var top = Num("top");
            var length = Num("length");
            if (_mapped)
            {
                var mappedTop = _canon.Height(top);
                length = mappedTop - _canon.Height(top - length);
                top = mappedTop;
            }
            var standoff = Num("standoff");
            var flare = Num("flare");
            var side = o["side"];
            var dir = side is JsonValue sv && sv.GetValueKind() == JsonValueKind.String
                ? sv.GetValue<string>() switch { "back" => new Vector3(-1, 0, 0), "outer" => new Vector3(0, 0, 1), _ => new Vector3(1, 0, 0) }
                : new Vector3((float)Math.Cos(Num("side") * Math.PI / 180), 0, (float)Math.Sin(Num("side") * Math.PI / 180));
            var joint = Side(f.Joint);
            var leg = joint[..joint.LastIndexOf('.')];
            if (_restLeg is not null) return (RestFramed(leg, joint, top, dir, tTop, standoff + hinge, flare), length);
            var sTop = SAtHeight(_geo.Splines[_geo.BoneOf(leg)], top);
            // The leg's outermost present surface in the side's direction at the top (the same rule as a seat), then the
            // standoff and the hinge offset LookOutfit measured over every height the panel spans.
            var eTop = _geo.Surface(leg, sTop, dir, tTop).Dot(dir);
            var up = new Vector3(0, 1, 0);
            var across = dir.Cross(up).Normalized();
            var c = _geo.Centre(leg, sTop);
            var face = eTop + standoff + hinge;
            var pivot = dir * (float)face + across * across.Dot(c) + up * (float)top;
            var rot = PieceRotation.FromColumns(dir, up, across) * PieceRotation.RotZ(flare);
            return (new PanelFrameResult(pivot, rot, joint), length);
        }

        /// <summary>
        /// D108, the rest frame. Every legged body stands in a rest crouch (fact 109) that turns the thigh forward, and a
        /// panel riding it would turn with it, swinging its hem out of the place the straight-leg design gave it. So the
        /// panel is laid out where it must hang AT REST - beside the leg as the rig crouches it (the thigh turned by the
        /// hip's rest rotation about the hip, the shin by the hip's and the knee's together about the crouched knee),
        /// seen from the panel's own frame (a knee panel is carried by the knee, so that leg is taken less the knee's
        /// displacement) - by exactly the arithmetic of LookOutfit's placer, which measured the hinge against the same
        /// crouched leg: the posed point at the top, the bare section's ellipse in the side's direction grown by t_out.
        /// Then the whole frame is turned by the INVERSE of the joint's rest rotation about the joint's bind pivot
        /// (RaceTree.RestTurn, the one implementation of the turn), so when the rig turns the joint by its rest rotation
        /// the panel lands back where it was laid out: vertical at its flare. In walk and run it moves with its joint as
        /// before, so its clearance from the leg under it is unchanged (T22).
        /// </summary>
        private PanelFrameResult RestFramed(string leg, string joint, double top, Vector3 dir, double tTop, double standoffAndHinge, double flare)
        {
            var rl = _restLeg!;
            var spline = _geo.Splines[_geo.BoneOf(leg)];
            var loft = _geo.Loft(leg);
            var hipJoint = leg + ".0";
            var kneeJoint = leg + ".1";
            var hip = _geo.JointPivot(hipJoint);
            var knee = _geo.JointPivot(kneeJoint);
            var kneeS = spline.CtrlS(1);
            var kneePanel = joint.EndsWith(".1", StringComparison.Ordinal);
            Vector3 Turned(string j, Vector3 v, bool undo)
            {
                var w = RaceTree.RestTurn(rl, j, new KitVec(v.X, v.Y, v.Z), undo);
                return new Vector3((float)w.X, (float)w.Y, (float)w.Z);
            }
            var kneePosed = hip + Turned(hipJoint, knee - hip, false);
            var shift = kneePanel ? kneePosed - knee : Vector3.Zero;
            Vector3 Posed(double s) => (s <= kneeS ? hip + Turned(hipJoint, spline.PointAt((float)s) - hip, false)
                                                   : kneePosed + Turned(kneeJoint, spline.PointAt((float)s) - knee, false)) - shift;
            // The first s from the hip at which the crouched leg comes down to the top (it still descends monotonically).
            double sTop;
            if (top >= Posed(0).Y) sTop = 0;
            else if (top <= Posed(1).Y) sTop = 1;
            else
            {
                double lo = 0, hi = 1;
                for (var i = 0; i < 48; i++)
                {
                    var mid = (lo + hi) / 2;
                    if (Posed(mid).Y > top) lo = mid; else hi = mid;
                }
                sTop = (lo + hi) / 2;
            }
            var c = Posed(sTop);
            var (a, b) = _geo.ProfileAt(loft, sTop);
            double A = a + tTop, B = b + tTop;
            var eTop = c.X * dir.X + c.Z * dir.Z + 1.0 / Math.Sqrt(dir.X * dir.X / (A * A) + dir.Z * dir.Z / (B * B));
            var up = new Vector3(0, 1, 0);
            var across = dir.Cross(up).Normalized();
            var pivotRest = dir * (float)(eTop + standoffAndHinge) + across * across.Dot(c) + up * (float)top;
            var rotRest = PieceRotation.FromColumns(dir, up, across) * PieceRotation.RotZ(flare);
            var pivotJoint = kneePanel ? knee : hip;
            var undo = PieceRotation.FromColumns(Turned(joint, new Vector3(1, 0, 0), true), Turned(joint, new Vector3(0, 1, 0), true),
                                                 Turned(joint, new Vector3(0, 0, 1), true));
            return new PanelFrameResult(pivotJoint + Turned(joint, pivotRest - pivotJoint, true), undo * rotRest, joint);
        }

        private sealed record PanelFrameResult(Vector3 Pivot, PieceRotation Rot, string Joint)
        {
            /// <summary>A point in the panel's frame (x out from the leg, from the inner face; y up from the top edge;
            /// z across) in body space.</summary>
            public Vector3 At(double x, double y, double z) => Pivot + Rot.Apply(new Vector3((float)x, (float)y, (float)z));
        }

        /// <summary>The first s (from the hip) at which a leg bone has come down to body-space height y: 0 above the
        /// hip, 1 below the foot (the leg descends monotonically from hip to ankle).</summary>
        private static double SAtHeight(BodyGeometry.BoneSpline spline, double y)
        {
            if (y >= spline.PointAt(0).Y) return 0;
            if (y <= spline.PointAt(1).Y) return 1;
            double lo = 0, hi = 1;
            for (var i = 0; i < 48; i++)
            {
                var mid = (lo + hi) / 2;
                if (spline.PointAt((float)mid).Y > y) lo = mid; else hi = mid;
            }
            return (lo + hi) / 2;
        }

        /// <summary>
        /// A part's half depth along a world direction, in its own rotated frame: what a seat stands it off by (spec
        /// 3.1.5 "plus the part's half-depth along dir"). The same support terms KitLints.SeatedProud reads, so the lint
        /// that refuses a step piece standing under visibleStep and the builder that places it agree on its depth:
        /// a blob's ellipsoid support, a slab's box support (taper widening x and z), a facet's ring or its half depth
        /// plus the tip on the side facing the seat. A loft or membrane names its depth (place.halfDepth).
        /// </summary>
        private double HalfDepthAlong(JsonObject o, string kind, PieceRotation worldRot, Vector3 dir)
        {
            var local = worldRot.Transpose().Apply(dir);
            double lx = local.X, ly = local.Y, lz = local.Z;
            switch (kind)
            {
                case "blob":
                {
                    var r = Vec3(o["radii"], null);
                    return Math.Sqrt(Sq(r.X * lx) + Sq(r.Y * ly) + Sq(r.Z * lz));
                }
                case "slab":
                {
                    var h = Vec3(o["half"], null);
                    var taper = o["taper"] is { } t ? Math.Abs(Ev(t, null)) : 0;
                    return Math.Abs(lx) * h.X * (1 + taper) + Math.Abs(ly) * h.Y + Math.Abs(lz) * h.Z * (1 + taper);
                }
                case "facet":
                {
                    var radius = o["radius"] is { } rn ? Ev(rn, null) : 0;
                    var hd = o["halfDepth"] is { } hn ? Ev(hn, null) : 0.02;
                    double tipTop = 0, tipBot = 0;
                    if (o["tip"] is JsonArray tip) { tipTop = Ev(tip[0], null); tipBot = Ev(tip[1], null); }
                    var ring = radius * Math.Sqrt(lx * lx + lz * lz);
                    // The side that faces the surface: the seat stands the part off by its depth toward the seat.
                    return Math.Max(ring, ly >= 0 ? (hd + tipBot) * ly : (hd + tipTop) * -ly);
                }
                default:
                    throw new FormatException($"piece '{_p.Id}': a seated {kind} needs place.halfDepth (its depth along the seat cannot be read)");
            }
        }

        // ---- JSON helpers -------------------------------------------------------------------------------------------

        /// <summary>The authored offset of a place, evaluated with R where the place is a named anchor.</summary>
        private static Vector3 Off(KitPlace place, KitVec? r)
            => place.Json["off"] is JsonArray off ? Vec3(off, r) : Vector3.Zero;

        /// <summary>Evaluates every expression the species part still holds (sizes, rotation, points) and applies a
        /// joint place's limb scale to the sizes. Numbers stay numbers.</summary>
        private static void Evaluate(JsonObject o, KitVec? r, double limb, bool skipCtrl = false)
        {
            foreach (var key in new[] { "radii", "half" })
                if (o[key] is JsonArray a) o[key] = V(Vec3(a, r) * (float)limb);
            if (o["rot"] is JsonArray rot && rot.Any(x => x is JsonValue v && v.GetValueKind() == JsonValueKind.String))
                o["rot"] = V(Vec3(rot, r));
            foreach (var key in new[] { "radius", "halfDepth" })
                if (o[key] is { } n) o[key] = R6(Ev(n, r) * limb);
            if (!skipCtrl && o["ctrl"] is JsonArray ctrl)
            {
                var pts = new JsonArray();
                foreach (var pt in ctrl) pts.Add(V(Vec3(pt, r)));
                o["ctrl"] = pts;
            }
        }

        private static double Ev(JsonNode? n, KitVec? r) => KitExpr.Eval(n, "", r);

        private static Vector3 Vec3(JsonNode? n, KitVec? r)
        {
            var a = n as JsonArray ?? throw new FormatException("expected an [x, y, z] triple");
            if (a.Count != 3) throw new FormatException("expected an [x, y, z] triple");
            return new Vector3((float)Ev(a[0], r), (float)Ev(a[1], r), (float)Ev(a[2], r));
        }

        /// <summary>
        /// The frame of a part whose local y points along <paramref name="axisWorld"/> (a pad's thin axis, a stud's
        /// axis), its local x as close to <paramref name="preferLocal"/> as can be. Chosen IN THE AUTHORED FRAME and then
        /// turned (D78): on an arm chain the roll of a pad or a stud is the one it has on the hanging arm, so the turned
        /// result is the hanging-frame result turned, roll included, exactly as spec 3.1.5's hanging-frame rule reads.
        /// </summary>
        private static PieceRotation SeatBasis(PieceRotation turn, Vector3 axisWorld, Vector3 preferLocal)
        {
            var y = turn.Transpose().Apply(axisWorld).Normalized();
            var x = Perp(preferLocal, y);
            return turn * PieceRotation.FromColumns(x, y, x.Cross(y).Normalized());
        }

        /// <summary>A unit vector perpendicular to <paramref name="axis"/>, as close to <paramref name="prefer"/> as can
        /// be (+z, then +x, when the preference is parallel to the axis): a fixed choice, so the same seat always gives
        /// the same orientation.</summary>
        private static Vector3 Perp(Vector3 prefer, Vector3 axis)
        {
            var v = prefer - axis * axis.Dot(prefer);
            if (v.LengthSquared() < 1e-6f)
            {
                var alt = Math.Abs(axis.Z) < 0.9f ? new Vector3(0, 0, 1) : new Vector3(1, 0, 0);
                v = alt - axis * axis.Dot(alt);
            }
            return v.Normalized();
        }

        private static (string, string) CapsOf(LoftDef l) => (CapWord(l.CapStart), CapWord(l.CapEnd));

        private static string CapWord(CapKind c) => c switch { CapKind.Flat => "flat", CapKind.Point => "point", _ => "round" };

        private static double Sq(double v) => v * v;

        /// <summary>
        /// The shell of a base loft as species-part JSON (spec 3.1.5 SH): the base part's bone, the span, the caps, the
        /// re-sampled profile a(s') = a_base(s) + t(s), b(s') = b_base(s) + t(s), fuse mass. <paramref name="extraKeys"/>
        /// are the t keys (bone s) whose corners the re-sampling must keep: the 1/8 grid alone would round a billow's
        /// 0.074 peak at s 0.55 off to its neighbours (a superset of spec 3.1.5's keys, recorded in W1c's records).
        /// </summary>
        internal static JsonObject ShellJson(BaseGeometry geo, string id, string basePart, double s0, double s1,
                                             Func<double, double> t, (string Start, string End) caps, string swatch,
                                             IEnumerable<double>? extraKeys = null)
        {
            var loft = geo.Loft(basePart);
            var samples = SpanSamples(s0, s1, loft.Prof.Select(k => (double)k.S).Concat(extraKeys ?? Array.Empty<double>()));
            var prof = new JsonArray();
            foreach (var sp in samples)
            {
                var s = s0 + (s1 - s0) * sp;
                var (a, b) = geo.ProfileAt(loft, s);
                var ts = t(s);
                prof.Add(new JsonArray(R6(sp), R6(a + ts), R6(b + ts)));
            }
            if (loft.Bone is null)
            {
                // Revision 3 (D110, fact 111): a base loft with its own ctrl (a cranium, a trapezius) is shelled along its
                // own spline - the same control points, frame and reference it is drawn with - riding its own joint, so
                // the shell moves rigidly with what it copies.
                return new JsonObject
                {
                    ["id"] = id, ["kind"] = "loft", ["ctrl"] = new JsonArray(loft.Ctrl.Select(c => (JsonNode)V(c)).ToArray()),
                    ["span"] = new JsonArray(R6(s0), R6(s1)), ["prof"] = prof, ["caps"] = new JsonArray(caps.Start, caps.End),
                    ["frame"] = loft.Frame == FrameMode.Rmf ? "rmf" : "sagittal", ["ref"] = V(loft.Ref),
                    ["rides"] = loft.Rides ?? throw new ArgumentException($"base loft '{loft.Id}' follows no bone and rides no joint"),
                    ["fuse"] = "mass", ["swatch"] = swatch,
                };
            }
            return new JsonObject
            {
                ["id"] = id, ["kind"] = "loft", ["bone"] = loft.Bone, ["span"] = new JsonArray(R6(s0), R6(s1)), ["prof"] = prof,
                ["caps"] = new JsonArray(caps.Start, caps.End), ["fuse"] = "mass", ["swatch"] = swatch,
            };
        }

        /// <summary>The shell of a base blob (spec 3.1.5 SH): its centre, rotation, exponent and joint, radii + t.</summary>
        internal static JsonObject BlobShellJson(BaseGeometry geo, string id, string basePart, double t, string swatch)
        {
            var blob = geo.Blob(basePart);
            return new JsonObject
            {
                ["id"] = id, ["kind"] = "blob", ["center"] = V(blob.Center),
                ["radii"] = new JsonArray(R6(blob.Radii.X + t), R6(blob.Radii.Y + t), R6(blob.Radii.Z + t)),
                ["e"] = R6(blob.E), ["rot"] = Euler(PieceRotation.FromQuaternion(blob.Rot)), ["rides"] = blob.Rides, ["fuse"] = "mass",
                ["swatch"] = swatch,
            };
        }

        /// <summary>A span's re-sampling points in its own parameter s' (spec 3.1.5): 0, 1/8, ..., 1 plus every given
        /// bone-s key strictly inside the span, sorted, each once.</summary>
        internal static IReadOnlyList<double> SpanSamples(double s0, double s1, IEnumerable<double> keys)
        {
            var set = new SortedSet<double>();
            for (var i = 0; i <= 8; i++) set.Add(i / 8.0);
            var len = s1 - s0;
            if (len > 1e-9)
                foreach (var k in keys)
                    if (k > s0 + 1e-9 && k < s1 - 1e-9) set.Add(Math.Round((k - s0) / len, 9));
            return set.ToArray();
        }

        private static JsonArray V(Vector3 v) => new(R6(v.X), R6(v.Y), R6(v.Z));

        /// <summary>Every computed number is written at 1e-6 plan units: far below the canonical text's 1e-5, and it keeps
        /// the last bits of a float sum out of the recipe.</summary>
        private static double R6(double v)
        {
            var r = Math.Round(v, 6, MidpointRounding.AwayFromZero);
            return r == 0 ? 0 : r;
        }

        private static JsonArray Euler(PieceRotation m)
        {
            var (x, y, z) = m.ToEulerDegrees();
            return new JsonArray(R6(x), R6(y), R6(z));
        }
    }
}

/// <summary>
/// A 3x3 rotation in doubles (row-major), for the piece builder's frames: the panels' flare, the pads' seat frames,
/// the hanging-frame turn and the authored Euler angles. Euler degrees follow the body system's convention
/// (BodyRules.EulerDegrees: X, then Y, then Z, R = Rz Ry Rx), so an angle written here and parsed back by the species
/// loader is the same rotation.
/// </summary>
internal readonly struct PieceRotation
{
    private readonly double _00, _01, _02, _10, _11, _12, _20, _21, _22;

    private PieceRotation(double a00, double a01, double a02, double a10, double a11, double a12, double a20, double a21, double a22)
    {
        _00 = a00; _01 = a01; _02 = a02; _10 = a10; _11 = a11; _12 = a12; _20 = a20; _21 = a21; _22 = a22;
    }

    public static readonly PieceRotation Identity = new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    /// <summary>The rotation whose columns are the images of x, y and z.</summary>
    public static PieceRotation FromColumns(Vector3 x, Vector3 y, Vector3 z) => new(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z);

    public static PieceRotation RotX(double deg)
    {
        var a = deg * Math.PI / 180;
        double c = Math.Cos(a), s = Math.Sin(a);
        return new PieceRotation(1, 0, 0, 0, c, -s, 0, s, c);
    }

    public static PieceRotation RotY(double deg)
    {
        var a = deg * Math.PI / 180;
        double c = Math.Cos(a), s = Math.Sin(a);
        return new PieceRotation(c, 0, s, 0, 1, 0, -s, 0, c);
    }

    public static PieceRotation RotZ(double deg)
    {
        var a = deg * Math.PI / 180;
        double c = Math.Cos(a), s = Math.Sin(a);
        return new PieceRotation(c, -s, 0, s, c, 0, 0, 0, 1);
    }

    /// <summary>Authored Euler degrees, X then Y then Z (R = Rz Ry Rx), as BodyRules.EulerDegrees reads them.</summary>
    public static PieceRotation FromEulerDegrees(double x, double y, double z) => RotZ(z) * RotY(y) * RotX(x);

    /// <summary>A rotation of <paramref name="deg"/> degrees about a unit axis (right-hand rule, Rodrigues).</summary>
    public static PieceRotation AxisAngle(Vector3 axis, double deg)
    {
        var n = axis.Normalized();
        double x = n.X, y = n.Y, z = n.Z;
        var a = deg * Math.PI / 180;
        double c = Math.Cos(a), s = Math.Sin(a), t = 1 - c;
        return new PieceRotation(t * x * x + c, t * x * y - s * z, t * x * z + s * y,
                      t * x * y + s * z, t * y * y + c, t * y * z - s * x,
                      t * x * z - s * y, t * y * z + s * x, t * z * z + c);
    }

    public static PieceRotation FromQuaternion(Quaternion q)
    {
        double x = q.X, y = q.Y, z = q.Z, w = q.W;
        return new PieceRotation(1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
                      2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
                      2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y));
    }

    public static PieceRotation operator *(PieceRotation a, PieceRotation b) => new(
        a._00 * b._00 + a._01 * b._10 + a._02 * b._20, a._00 * b._01 + a._01 * b._11 + a._02 * b._21, a._00 * b._02 + a._01 * b._12 + a._02 * b._22,
        a._10 * b._00 + a._11 * b._10 + a._12 * b._20, a._10 * b._01 + a._11 * b._11 + a._12 * b._21, a._10 * b._02 + a._11 * b._12 + a._12 * b._22,
        a._20 * b._00 + a._21 * b._10 + a._22 * b._20, a._20 * b._01 + a._21 * b._11 + a._22 * b._21, a._20 * b._02 + a._21 * b._12 + a._22 * b._22);

    public PieceRotation Transpose() => new(_00, _10, _20, _01, _11, _21, _02, _12, _22);

    public Vector3 Apply(Vector3 v)
        => new((float)(_00 * v.X + _01 * v.Y + _02 * v.Z), (float)(_10 * v.X + _11 * v.Y + _12 * v.Z), (float)(_20 * v.X + _21 * v.Y + _22 * v.Z));

    /// <summary>
    /// The Euler degrees (X, Y, Z) of this rotation in the body system's convention, R = Rz(c) Ry(b) Rx(a): b from
    /// -R20, a and c from the last row and first column; at gimbal lock (|R20| = 1) c is 0 and a takes the whole turn
    /// about the remaining axis, the same rotation.
    /// </summary>
    public (double X, double Y, double Z) ToEulerDegrees()
    {
        const double deg = 180 / Math.PI;
        var sb = Math.Clamp(-_20, -1, 1);
        var b = Math.Asin(sb);
        double a, c;
        if (Math.Abs(sb) < 1 - 1e-9)
        {
            a = Math.Atan2(_21, _22);
            c = Math.Atan2(_10, _00);
        }
        else
        {
            c = 0;
            a = Math.Atan2(-_12, _11);
        }
        return (a * deg, b * deg, c * deg);
    }
}
