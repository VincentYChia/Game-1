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

    private readonly ConcurrentDictionary<(string Build, string Head), Lazy<BaseGeometry>> _bases = new();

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
    {
        ArgumentNullException.ThrowIfNull(piece);
        var notices = new List<string>();
        if (piece.PieceId.StartsWith("placeholder.", StringComparison.Ordinal))
            return Placeholder(build, piece, muted, null, notices);
        if (!Kit.Catalog.Pieces.TryGetValue(piece.PieceId, out var kp))
        {
            var why = $"'{piece.PieceId}' is not a piece of {KitCatalog.FileName}";
            notices.Add($"[people] {why}; drawn as the marked placeholder (D21)");
            return Placeholder(build, piece, muted, why, notices);
        }
        if (kp.InvalidReason is { } invalid)
        {
            notices.Add($"[people] piece '{kp.Id}' is invalid in {KitCatalog.FileName} ({invalid}); drawn as the marked placeholder (D21)");
            return Placeholder(build, piece, muted, invalid, notices);
        }
        var headBuilt = IsHeadBuilt(kp);
        var headKey = headBuilt ? head : "-";
        var id = RecipeId(build, headKey, kp.Id, piece.Material, muted, piece.Param);
        try
        {
            var geo = Base(build, headBuilt ? head : PeopleKit.LatticeHead);
            var run = new Run(this, geo, kp, piece, muted, id, notices);
            var recipe = run.Execute();
            return new PieceResult(kp.Id, recipe, headBuilt, null, notices);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            // D21: a miss is visible. A piece that cannot be expanded is drawn as its slot's magenta band with the
            // reason, never as whatever part of it did expand (a hood with no face cut, a helm with no slit).
            notices.Add($"[people] piece '{kp.Id}' could not be built ({e.Message}); drawn as the marked placeholder (D21)");
            return Placeholder(build, piece, muted, e.Message, notices);
        }
    }

    /// <summary>The base body a piece is placed on: the build's base recipe for the head that matters (spec 5.1), with
    /// its bone splines and parts indexed. Built once per (build, head) for this builder's life.</summary>
    internal BaseGeometry Base(string build, string head)
        => _bases.GetOrAdd((build, head), k => new Lazy<BaseGeometry>(() => new BaseGeometry(Kit.BaseRecipe(k.Build, k.Head)),
                                                                     LazyThreadSafetyMode.ExecutionAndPublication)).Value;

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

    private PieceResult Placeholder(string build, LookPiece piece, bool muted, string? invalidReason, List<string> notices)
    {
        var slotWord = piece.PieceId.StartsWith("placeholder.", StringComparison.Ordinal)
            ? piece.PieceId["placeholder.".Length..]
            : piece.Slot;
        var (part, s) = PlaceholderSeat(slotWord);
        var geo = Base(build, PeopleKit.LatticeHead);
        var id = RecipeId(build, "-", piece.PieceId, piece.Material, muted, piece.Param);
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
        var lattice = Kit.Lattice(geo.Build);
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
    /// "emblem.&lt;i&gt;" for the faction pieces: the tabard colour, the emblem at emblemValue), void the fixed opening
    /// colour, hair the key colour. Then, in this order: the trim value step for a trim surface, the slot's value band
    /// and, when muted, the muted transform. A hum swatch emits the whole emitMax (Custom0.r arrives as 1.0, the hum
    /// mask), and none emits when muted. The miss swatches are neither banded nor muted: a miss must stay visible.
    /// </summary>
    internal SwatchDef SurfaceSwatch(string key, string material, string slot, bool muted, List<string> notices)
    {
        switch (key)
        {
            case MissSwatch: return Swatch(key, Palette.Flair.Miss, MatClass.Matte, 0f);
            case MissDarkSwatch: return Swatch(key, MissDarkHex, MatClass.Matte, 0f);
            case "hair": return Swatch(key, HairKeyHex, MatClass.Matte, 0f);
        }
        string hex;
        string mat;
        if (key == "void")
        {
            hex = Palette.Void;
            mat = "matte";
        }
        else if (key is "body" or "trim" or "hum" or "tabard" or "emblem")
        {
            (hex, mat) = MaterialColour(material, notices);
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
        public BaseGeometry(BodyRecipe recipe)
        {
            if (recipe.IsMiss)
                throw new InvalidOperationException($"{recipe.EnemyId} resolved to MISS ({recipe.MissReason}); no piece can be placed on it");
            Recipe = recipe;
            Build = recipe.EnemyId.Split('.') is { Length: >= 3 } seg ? seg[2] : "";
            foreach (var b in recipe.Bones)
            {
                Bones[b.Id] = b;
                Splines[b.Id] = new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef);
            }
            foreach (var p in recipe.Parts) Parts.TryAdd(p.Id, p);
        }

        public BodyRecipe Recipe { get; }
        public string Build { get; }
        public Dictionary<string, BoneDef> Bones { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, BodyGeometry.BoneSpline> Splines { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, PartDef> Parts { get; } = new(StringComparer.Ordinal);

        public BoneDef? BoneById(string id) => Bones.GetValueOrDefault(id);

        public Vector3 PointOnBone(string bone, float s) => Splines[bone].PointAt(s);

        public LoftDef Loft(string part)
            => Parts.TryGetValue(part, out var p) && p is LoftDef l ? l : throw new ArgumentException($"'{part}' is not a loft of the base body");

        public BlobDef Blob(string part)
            => Parts.TryGetValue(part, out var p) && p is BlobDef b ? b : throw new ArgumentException($"'{part}' is not a blob of the base body");

        /// <summary>The spline a base loft is drawn along, in the loft's own frame (LoftPart's rule).</summary>
        public BodyGeometry.BoneSpline LoftSpline(LoftDef l)
        {
            var bs = Splines[l.Bone ?? throw new ArgumentException($"base loft '{l.Id}' follows no bone")];
            return bs.Mode == l.Frame && bs.Ref == l.Ref ? bs : new BodyGeometry.BoneSpline(bs.Control, l.Frame, l.Ref);
        }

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

        /// <summary>The bone a base part follows (a loft) or the bone of the joint it rides (a blob).</summary>
        public string BoneOf(string part)
            => Parts[part] switch
            {
                LoftDef l => l.Bone!,
                BlobDef b when b.Rides is { } j && BodyRules.TryParseJoint(j, out var bone, out _) => bone,
                _ => throw new ArgumentException($"'{part}' has no bone"),
            };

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
        private string? _firstMass;

        public Run(PieceBuilder b, BaseGeometry geo, KitPiece p, LookPiece look, bool muted, string id, List<string> notices)
        {
            _b = b; _geo = geo; _p = p; _look = look; _muted = muted; _id = id; _notices = notices;
            _layering = b.Kit.Catalog.Layering;
            _side = p.Side.Length > 0 ? "R" : "";
            _buildId = p.Side == "L" ? p.AuthoredId[..^1] + "R" : p.Id;
            _params = ParseParams(look.Param);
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
            foreach (var k in keys) palette[k] = _b.SurfaceSwatch(k, _look.Material, _p.Slot, _muted, _notices);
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

        /// <summary>
        /// SH (spec 3.1.5): a copy of the build's base part. A loft keeps its bone, takes the span and caps (the base
        /// part's caps where the form names none) and gets its profile RE-SAMPLED in its own span's parameter: keys
        /// at s' = 0, 1/8, ..., 1 plus every base key and every t key inside the span, each a(s') = a_base(s) + t(s),
        /// b(s') = b_base(s) + t(s), with s = s0 + (s1 - s0) s' the bone's own s and t linear between its keys. A
        /// blob gets radii + t. Fuse mass. A layer-2 shell is raised to t_under + tMin (spec 3.1.3), t_under being its
        /// placement parameter.
        /// </summary>
        private void Shell(KitForm f, int n)
        {
            var basePart = Side(f.Base);
            Func<double, double> t = f.ValueAt;
            if (_p.Layer >= 2)
            {
                var floor = Param() + _layering.TMin;
                t = s => Math.Max(f.ValueAt(s), floor);
            }
            var id = PartId(f, n);
            JsonObject json;
            if (_geo.Parts[basePart] is BlobDef)
                json = BlobShellJson(_geo, id, basePart, t(0), _p.Surface);
            else
            {
                var caps = f.Json["caps"] is JsonArray ca ? ((string)ca[0]!, (string)ca[1]!) : CapsOf(_geo.Loft(basePart));
                json = ShellJson(_geo, id, basePart, f.S0, f.S1, t, caps, _p.Surface, f.Keys.Select(k => k.S));
            }
            Add(json, Path(n), true, n, f);
        }

        /// <summary>BD (spec 3.1.5): a shell spanning [s - w/2, s + w/2], flat caps, a uniform t = t_out(s) + d, so it
        /// stands d proud of whatever shell is under it at s.</summary>
        private void Band(KitForm f, int n)
        {
            var t = Param() + f.BandD;
            var json = ShellJson(_geo, PartId(f, n), Side(f.Base), Math.Max(0, f.BandS - f.BandW / 2), Math.Min(1, f.BandS + f.BandW / 2),
                                 _ => t, ("flat", "flat"), _p.Surface);
            Add(json, Path(n), true, n, f);
        }

        /// <summary>
        /// TB (spec 3.1.5): a rigid loft through the bone's rest spline sampled at 5 points over the span, its profile
        /// r_base(s) + t_outMax + standoff + d(s) (t_outMax the placement parameter, standoff layering.standoff), caps
        /// flat/flat, riding the named joint. Always relative to what is under it, so a tube can never sit inside the
        /// sleeve or trouser it rings. The bone is the BOUND bone, so a tube on the arm needs no hanging-frame turn.
        /// </summary>
        private void Tube(KitForm f, int n)
        {
            var bone = Side(f.Bone);
            var joint = Side(f.Joint);
            var tOutMax = Param();
            var basePart = bone == "spine" ? "torso" : bone;
            var loft = _geo.Loft(basePart);
            var spline = _geo.Splines[bone];
            var ctrl = new JsonArray();
            for (var i = 0; i < 5; i++)
                ctrl.Add(V(spline.PointAt((float)(f.S0 + (f.S1 - f.S0) * i / 4.0))));
            var samples = SpanSamples(f.S0, f.S1, f.Keys.Select(k => k.S).Concat(loft.Prof.Select(k => (double)k.S)));
            var prof = new JsonArray();
            foreach (var sp in samples)
            {
                var s = f.S0 + (f.S1 - f.S0) * sp;
                var (a, b) = _geo.ProfileAt(loft, s);
                var add = tOutMax + _layering.Standoff + f.ValueAt(s);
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
        /// step, 30% apart (KitCatalog.PadRadii).</summary>
        private void Pad(KitForm f, int n)
        {
            var place = f.Place!;
            var tOut = Param();
            var seat = Seat(place, tOut);
            var radii = KitCatalog.PadRadii[Math.Clamp(f.PadStep, 1, 4) - 1];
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
        /// then flared outward by flare degrees about its top inner edge, riding its joint.
        /// </summary>
        private void Panel(KitForm f, int n)
        {
            var tTop = Param();
            var hinge = Param();
            var frame = PanelFrame(f, tTop, hinge);
            var o = f.Json;
            double Num(string k) => o[k]!.GetValue<double>();
            var thick = Num("thick");
            var length = Num("length");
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
        /// plus off plus k step, pointing away from the anchored blob's centre.
        /// </summary>
        private void Studs(KitForm f, int n)
        {
            var o = f.Json;
            var place = f.Place!;
            var r = f.StudR;
            var (tipTop, tipBottom) = o["tip"] is JsonArray tip ? (Ev(tip[0], null), Ev(tip[1], null)) : (r, 0.0);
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
                    var step = Vec3(o["step"], anchor.R);
                    var off = Off(place, anchor.R);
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
        /// is the marked placeholder (CutPiecesBuild's fixture), never a hood with no face opening.
        /// </summary>
        private void Cut(KitForm f, int n)
        {
            var json = PlacedPart(f, n, out _);
            json["op"] = "subtract";
            var carved = f.CutIn.Length > 0 ? _formPartId.GetValueOrDefault(f.CutIn) : _firstMass;
            if (carved is not null) json["join"] = new JsonObject { ["part"] = carved, ["k"] = R6(f.CutK) };
            Add(json, Path(n), false, n, f);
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
            o["id"] = PartId(f, n);
            // A generator keeps its "gen" key and has no "kind" (the species parser reads one or the other).
            if (!kind.StartsWith("gen:", StringComparison.Ordinal)) o["kind"] = kind;
            if (!o.ContainsKey("swatch")) o["swatch"] = _p.Surface;
            mass = f.IsMass;
            var place = f.Place;
            if (place is null)
            {
                // An absolute centre (or a generator): numbers as authored, every expression evaluated without R.
                Evaluate(o, null, 1.0);
                return o;
            }
            Vector3 centre;
            PieceRotation turn;
            string rides;
            KitVec? r = null;
            var limb = 1.0;
            var rot = o["rot"] is JsonArray ra ? PieceRotation.FromEulerDegrees(Ev(ra[0], null), Ev(ra[1], null), Ev(ra[2], null)) : PieceRotation.Identity;
            switch (place.Mode)
            {
                case "anchor":
                {
                    var a = Anchor(place);
                    r = a.R;
                    turn = a.Turn;
                    centre = a.Point + turn.Apply(Off(place, r));
                    rides = a.Rides;
                    break;
                }
                case "joint":
                {
                    var joint = Side(place.Target);
                    var pivot = _geo.JointPivot(joint);
                    var chain = joint.StartsWith("arm.", StringComparison.Ordinal) || joint.StartsWith("leg.", StringComparison.Ordinal);
                    // Spec 3.1.5 "Rigid at a joint": on an arm or leg chain the offset and the part's size follow the
                    // build's limb thickness, so a spur or a fin stays on a thicker limb's surface.
                    limb = chain && _b.Kit.Catalog.Builds.TryGetValue(_geo.Build, out var kb) ? kb.Limb : 1.0;
                    turn = HangTurn(joint);
                    centre = pivot + turn.Apply(Off(place, null) * (float)limb);
                    rides = joint;
                    break;
                }
                case "seat":
                {
                    var tOut = Param();
                    var hd = place.HalfDepth;
                    var seat = Seat(place, tOut);
                    turn = seat.Turn;
                    var worldRot = turn * rot;
                    var half = hd ?? (kind == "membrane" ? Ev(o["thickness"], null) / 2 : HalfDepthAlong(o, kind, worldRot, seat.Dir));
                    centre = seat.Anchor + seat.Dir * (float)(place.Standoff + half) + turn.Apply(Off(place, null));
                    rides = o["rides"] is JsonValue rv ? rv.GetValue<string>() : seat.Rides;
                    if (kind == "membrane")
                    {
                        // The tabard (spec 3.1.6): a flat sheet over the seat's span, at the depth of the span's outermost
                        // point, `width` wide across, its two edges the spars (CBS's membrane lofts between spars).
                        var widthAxis = Perp(new Vector3(0, 0, 1), seat.Dir);
                        var w = Ev(f.Json["width"], null) / 2;
                        var depth = place.Standoff + half;
                        Vector3 At(double s) => seat.Plane(s) + seat.Dir * (float)depth;
                        o["spars"] = new JsonArray(
                            new JsonArray(V(At(place.S1) + widthAxis * (float)w), V(At(place.S0) + widthAxis * (float)w)),
                            new JsonArray(V(At(place.S1) - widthAxis * (float)w), V(At(place.S0) - widthAxis * (float)w)));
                        o["rides"] = rides;
                        Evaluate(o, null, 1.0, skipCtrl: true);
                        return o;
                    }
                    break;
                }
                case "panelEdge":
                {
                    var hostId = Side(place.Target);
                    var host = _b.Kit.Catalog.Pieces.TryGetValue(hostId, out var hp) ? hp
                        : throw new FormatException($"{Path(n)}: panelEdge '{hostId}' is not a piece");
                    var panel = host.Forms.FirstOrDefault(x => x.Kind == KitFormKind.Panel)
                        ?? throw new FormatException($"{Path(n)}: panelEdge '{hostId}' has no panel");
                    var tTop = Param();
                    var hinge = Param();
                    var frame = PanelFrame(panel, tTop, hinge);
                    var thick = panel.Json["thick"]!.GetValue<double>();
                    var length = panel.Json["length"]!.GetValue<double>();
                    var hx = o["half"] is JsonArray hh ? Ev(hh[0], null) : 0;
                    // Spec 3.1.7: the hem sits on the panel's bottom edge, its inner face `out` outside the panel's
                    // outer face, in the panel's own frame (so it flares with it).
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
                // crescent, the bedroll), turned with it.
                var pts = new JsonArray();
                foreach (var pt in (JsonArray)o["ctrl"]!)
                    pts.Add(V(centre + turn.Apply(Vec3(pt, r) * (float)limb)));
                o["ctrl"] = pts;
            }
            else o["center"] = V(centre);
            if (kind is "blob" or "slab" or "facet") o["rot"] = Euler(turn * rot);
            o["rides"] ??= rides;
            Evaluate(o, r, limb, skipCtrl: kind == "loft");
            return o;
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
        /// torso). It rides the joint that drives that s of the bone, or the blob's joint.
        /// </summary>
        private SeatPoint Seat(KitPlace place, double tOut, double? sAt = null, double turnDeg = 0)
        {
            var part = Side(place.Target);
            var turn = HangTurn(part);
            var dir = place.DirWord switch
            {
                "front" => new Vector3(1, 0, 0),
                "back" => new Vector3(-1, 0, 0),
                "outer" => new Vector3(0, 0, part.EndsWith(".L", StringComparison.Ordinal) ? -1 : 1),
                "top" => new Vector3(0, 1, 0),
                _ => new Vector3((float)place.Dir.X, (float)place.Dir.Y, (float)place.Dir.Z),
            };
            dir = turn.Apply(dir).Normalized();
            var s0 = sAt ?? place.S0;
            var s1 = sAt ?? place.S1;
            var isBlob = _geo.Parts[part] is BlobDef;
            if (turnDeg != 0 && !isBlob)
            {
                var tangent = _geo.LoftSpline(_geo.Loft(part)).TangentAt((float)Math.Clamp(s0, 0, 1));
                dir = PieceRotation.AxisAngle(tangent, turnDeg).Apply(dir).Normalized();
            }
            var bone = _geo.BoneOf(part);
            string rides = isBlob ? ((BlobDef)_geo.Parts[part]).Rides! : _geo.JointAt(bone, (s0 + s1) / 2);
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
        /// turn for a hand, and the blob's joint.</summary>
        private (Vector3 Point, KitVec R, PieceRotation Turn, string Rides) Anchor(KitPlace place)
        {
            var part = Side(place.Target);
            var blob = _geo.Blob(part);
            return (blob.Center, new KitVec(blob.Radii.X, blob.Radii.Y, blob.Radii.Z), HangTurn(part), blob.Rides!);
        }

        /// <summary>
        /// D78, spec 3.1.5 "The hanging frame": a form anchored on an arm chain (a seat on arm.X or hand.X, @hand.X, a
        /// joint arm.X.n) is authored as if the arm hung straight down, and is turned into the bind by bindSplayDeg about
        /// the body's forward (x) axis: outward, toward +z on the right (the rotation KitLints.BindIsTheRotatedHang
        /// checks the base row against) and toward -z on the left. Turning the authored offsets, directions and
        /// rotations and placing them on the BOUND arm is the same as placing on the hanging arm and turning the result,
        /// because the bound arm is the hanging arm turned. Every other form: no turn.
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
        /// side (out from the leg), y up and z across, flared about z so the bottom swings out.</summary>
        private PanelFrameResult PanelFrame(KitForm f, double tTop, double hinge)
        {
            var o = f.Json;
            double Num(string k) => o[k]!.GetValue<double>();
            var top = Num("top");
            var standoff = Num("standoff");
            var flare = Num("flare");
            var side = o["side"];
            var dir = side is JsonValue sv && sv.GetValueKind() == JsonValueKind.String
                ? sv.GetValue<string>() switch { "back" => new Vector3(-1, 0, 0), "outer" => new Vector3(0, 0, 1), _ => new Vector3(1, 0, 0) }
                : new Vector3((float)Math.Cos(Num("side") * Math.PI / 180), 0, (float)Math.Sin(Num("side") * Math.PI / 180));
            var joint = Side(f.Joint);
            var leg = joint[..joint.LastIndexOf('.')];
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
            return new PanelFrameResult(pivot, rot, joint);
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
