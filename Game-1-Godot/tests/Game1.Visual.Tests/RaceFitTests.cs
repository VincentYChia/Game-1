using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T40, EVERY RACE WEARS WHAT IT MAY: its own rows, and T9 PER RACE (PEOPLE_AND_GEAR_BUILD_SPEC revision 3: D96, D99,
/// D103, D104, D105, D109, 3.1.11, 3.1.12, T9, T40; task S8b). The per-race loops of T13, T22, T29 and T30 are S8a's
/// (EnvelopeTests, ClearanceTests, NoPokeThroughTests, FitTests); the kit lints NameFeatureNeverHidden,
/// RaceFitKeepsEveryStep and RolePropsFitEveryRace are S1a's (KitCatalogTests). These rows measure LOOKS, drawn through
/// the probe's one door for a race look (PeopleWorld.WearRace and RoleLooks: Core's family map, finish and race pieces):
///   * EVERY STEP ON EVERY RACE (T4's structural half, D17, D104): every family the race's fit admits (every family no race
///     owns, through its fit.family map; a race-only family where a map reaches it) adds or replaces a piece at each of
///     steps 2-4 in the FINISHED look (after the race's replacements and hide rules), and every piece of every step and
///     variant builds on every build at every LOD with no builder notice;
///   * THE NAME FEATURE SURVIVES (D99): in every role preset (variants 0-3, with and without the veteran bonus) and every
///     helmet and chest family (the shoulder layouts are the chest variants) at every step and variant, (a) every any-of
///     set of nameFeature keeps a member present, and (b) the opened silhouette the union of the name features adds (the
///     look minus the look without them) keeps at least 80% of the same race's with no gear (the same build, head,
///     features, splay and wing yield, so only the cover is measured) in the WORST of the eight T37 views (game14 and
///     eye14, front, three-quarter, side, back); and the bare race's own (the race's default look) clears T4's bracket floor
///     (0.012 tiles^2: 34 px at game14, 56 at eye14) in every one of them, except a race named by proportion (every member a
///     key-swatch body part, which fillets into the body: the Arval's teardrop, spec 3.1.11). "Without" drops the member
///     pieces, every piece built on a removed base part (SH base=, @seat(part), covers) and every race piece riding a
///     removed part's joint (the Solteria windows and veil), and removes a base member from a TEST-ONLY composed row (a
///     derived kit whose race block lacks that add row; the shipped bases are never touched);
///   * EVERY LOD (D109): the bare race's name-feature union, rendered by the game camera at 28 tiles from its LOD1 mesh and
///     at 56 tiles from its LOD2 mesh (the 1080-px frame, opened 2x2), keeps at least 60% of its LOD0 opened area at that
///     scale, in the worst of front, three-quarter, side and back (a view where LOD0 itself stays under T4's bracket
///     floor at that scale is printed and not counted); and every member part present at LOD0 still owns a vertex at LOD1
///     and LOD2 (the structural half, where a thin part's loss is seen even when no view could read it);
///   * THE WORN PROPS (D104, RV3R-2): in every role preset on every race, no rigid worn prop (layer 4 or 5: a prop.* piece
///     or a race's replacement of one) encloses a name-feature member where it leaves the body (the member's vertex
///     nearest the base body's surface, outside it), and none meets any race member (a feature piece's part, a non-key
///     anatomy part: talons, wing blades and tails) deeper than clearance.maxPenetration, both ways, in rest, walk8 and
///     run8, with a winged race's wings at spread 0 and 1;
///   * T9 PER RACE (D20, D103): every assembled resident of every race (through the preview: NpcFacts.Race, variants
///     0-3) has every vertex at HSV saturation 0.45 or less, except, on a race whose tones are `rich`, its skin- and
///     accent-substituted vertices (a base vertex whose recovered skin-key weight is over 0.02, a feature piece's skin
///     and accent vertices), which may reach 0.50.
///
/// Gates (spec 11; revision 4, review 2, RV4R2-12, split by LC1): each shipped-race row is split by what it dresses. The
/// BARE halves (every race-owned piece built alone on the bare body, the bare name feature's bracket floor, D109's LOD
/// rows, T9 on each resident ungeared) carry RaceTuningSkip: they measure the races' body numbers, which LC1 tunes and
/// clears. The WORN halves (the legacy families' steps and pieces on a race, the survival rows under helmets, chests and
/// role presets, the worn props, T9 on each resident dressed) carry LegacyKitSkip: LC1 tunes no gear, and AR6c re-points
/// them at the layered outfits. The machinery runs unskipped on S1a's toy-race
/// kit, and each fixture is red as designed: a race whose hide rules hide every member of an any-of set (the toy's crest
/// under every helm); a helmet family that encloses a crest; a worn prop that encloses a crown's roots (the straw hat on
/// the toy with its replace row removed, as on a Nerrus); a race fit whose replace empties a step (the light chest's
/// step 2); a wing blade driven through a fixture pack; a blade part without lod2 (gone at LOD2); T9's rich race at
/// saturation 0.51 (and a non-key swatch at 0.48 on a rich race: the 0.50 is the skin's and accent's alone). Their green
/// twins are the toy itself or the toy with one thing put right.
///
/// Mutations that turn this file red (each run once, seen red and restored byte-identical; scratchpad/w13/appendixA/S8b.md):
/// T9's 0.50 applied to every vertex of a rich race - ARichRaceKeepsItsOtherSwatchesQuiet goes red; the LOD area rows
/// reading LOD0 at every distance - ABladeWithoutLod2IsGoneAtLod2 goes red (the bold crest without lod2 keeps its area);
/// LC6b's stand-in (StandIn): the spined crest's FeatureOutline part deleted from the kit, its members still masked "hv01" -
/// EveryRaceNameFeatureSurvivesEveryLod goes red on every member ("owns no vertex (gone at LOD2, D109)");
/// "without" keeping the base name-feature parts (Without handing back the world itself) - TheSurvivalRowsReadTheToy
/// goes red (the blades' area is gone and the toy's own crest adds nothing from the front); the worn
/// props' root row dropped - AStrawHatOverACrestFails goes red; the worn props measured against feature pieces only (no
/// anatomy) - AWingThroughAPackFails goes red.
///
/// The always-worn mount (a loft through seats, spec 3.1.5) has its own case, TheAlwaysWornMountIsPlaced: S8b parked it
/// behind a local skip for a defect outside this file (LookOutfit gave a loft through seats no Param, so the builder
/// seated it on the bare skin under any coat); FX2-2S fixed the placer and unskipped it. Its mutation: the placer's
/// seated-ctrl case removed (LookRecipe.cs) - the case goes red on the builder notice and on the coat row.
/// </summary>
internal static class RaceFit
{
    /// <summary>T40's survival floor, its LOD floor, and T4's bracket floor (tiles^2), spec 11.2 and 3.1.11.</summary>
    public const double Survive = 0.80, LodKeep = 0.60, Bracket = 0.012;

    /// <summary>T9's caps (D20, D103): every vertex, and a rich race's skin- and accent-substituted vertices.</summary>
    public const double Quiet = 0.45, Rich = 0.50;

    /// <summary>The skin-key weight over which a base vertex counts as skin-substituted (a mesher blend that lerps any
    /// skin into it; below it the vertex is the underlayer's or the shoe's, quantisation noise aside).</summary>
    public const double SkinWeightFloor = 0.02;

    /// <summary>D109's LOD rows: the LOD and the distance the game camera draws it at.</summary>
    public static readonly (int Lod, double Distance)[] LodRows = { (1, 28.0), (2, 56.0) };

    /// <summary>The game camera at a distance: 53.1 px per tile at 14 tiles, scaling as 1 / distance (spec 12).</summary>
    public static RaceSilhouette.View[] GameViews(double distance)
        => new[] { ("front", 0.0), ("tq", 45.0), ("side", 90.0), ("back", 180.0) }
            .Select(s => new RaceSilhouette.View($"game{distance:0}_{s.Item1}", (float)(53.1 * 14.0 / distance), s.Item2, -18.3)).ToArray();

    // ---- the name feature ---------------------------------------------------------------------------------------------

    /// <summary>A race's name feature: its any-of sets, the groups and base parts they name (both sides of a mirrored
    /// add row, which is one row), and whether every member is a key-swatch body part (named by proportion: no floor).</summary>
    internal sealed record NameFeature(string Race, IReadOnlyList<IReadOnlyList<string>> Sets, IReadOnlySet<string> Groups,
                                       IReadOnlySet<string> Parts, bool ByProportion);

    public static NameFeature Of(KitCatalog kit, string race)
    {
        var block = kit.Races[race];
        var groups = new HashSet<string>(StringComparer.Ordinal);
        var parts = new HashSet<string>(StringComparer.Ordinal);
        var byProportion = block.NameFeature.Count > 0;
        foreach (var m in block.NameFeature.SelectMany(s => s))
        {
            if (m.StartsWith("group:", StringComparison.Ordinal)) { groups.Add(m[6..]); byProportion = false; continue; }
            if (!m.StartsWith("part:", StringComparison.Ordinal)) throw new InvalidOperationException($"{race}.nameFeature member '{m}' is neither group: nor part:");
            var id = m[5..];
            var row = AddRow(block, id);
            parts.Add(id);
            if (row?["mirror"] is JsonValue mv && mv.GetValueKind() == System.Text.Json.JsonValueKind.True && id.EndsWith(".R", StringComparison.Ordinal))
                parts.Add(id[..^2] + ".L");
            var swatch = row is not null ? (string?)row["swatch"] : null;
            if (swatch is null || !KitCatalog.KeySwatches.Contains(swatch, StringComparer.Ordinal)) byProportion = false;
        }
        return new NameFeature(race, block.NameFeature, groups, parts, byProportion);
    }

    /// <summary>The add row that defines a body part (a mirrored row is written for its .R side).</summary>
    private static JsonObject? AddRow(KitRace block, string id)
    {
        var rows = block.Add.OfType<JsonObject>().ToArray();
        return rows.FirstOrDefault(r => (string?)r["id"] == id)
               ?? (id.EndsWith(".L", StringComparison.Ordinal) ? rows.FirstOrDefault(r => (string?)r["id"] == id[..^2] + ".R") : null);
    }

    private static readonly ConditionalWeakTable<PeopleWorld, Dictionary<string, PeopleWorld>> WithoutWorlds = new();

    /// <summary>
    /// The test-only kit whose race's composed row lacks its name-feature base parts (the add rows deleted from a copy of
    /// the block; spec T40: "a removed base part is removed from a test-only composed row, never from the shipped
    /// bases"). The world itself when the race names no base part. One per world and race.
    /// </summary>
    public static PeopleWorld Without(PeopleWorld w, NameFeature nf)
    {
        if (nf.Parts.Count == 0) return w;
        var map = WithoutWorlds.GetOrCreateValue(w);
        lock (map)
        {
            if (map.TryGetValue(nf.Race, out var known)) return known;
            var made = w.Derive($"{w.Name} without {nf.Race}'s name-feature parts", j =>
            {
                var add = j["races"]![nf.Race]!["add"]!.AsArray();
                foreach (var row in add.OfType<JsonObject>().Where(r => r["id"] is JsonValue v && nf.Parts.Contains(v.GetValue<string>())).ToArray())
                    add.Remove(row);
            });
            map[nf.Race] = made;
            return made;
        }
    }

    /// <summary>A look with another piece list (everything else as it was).</summary>
    public static LookRecipe With(LookRecipe l, IReadOnlyList<LookPiece> pieces) => new()
    {
        KitVersion = l.KitVersion, Race = l.Race, Build = l.Build, Head = l.Head, SkinTone = l.SkinTone, AccentTone = l.AccentTone,
        HairTone = l.HairTone, UnderlayerTint = l.UnderlayerTint, Muted = l.Muted, ArmSplayDeg = l.ArmSplayDeg,
        WingOutDeg = l.WingOutDeg, WingBackDeg = l.WingBackDeg, Pieces = pieces, Held = l.Held, Flair = l.Flair, Mark = l.Mark,
        DevMarker = l.DevMarker, Notices = l.Notices,
    };

    /// <summary>
    /// The look without its name features: no member piece (a race-owned piece in a member group), no piece built on a
    /// removed base part (a shell or band on it, a seat on it, or covering it), and no race piece riding a removed part's
    /// joint. Drawn in <see cref="Without"/>'s world, whose base lacks the removed parts.
    /// </summary>
    public static LookRecipe Strip(PeopleWorld w, LookRecipe look, NameFeature nf)
    {
        var joints = w.Base(look.Race, look.Build, look.Head).Recipe.Parts.Where(p => nf.Parts.Contains(p.Id) && p.Rides is not null)
                      .Select(p => p.Rides!).ToHashSet(StringComparer.Ordinal);
        bool Drops(LookPiece lp)
        {
            if (!w.Kit.Pieces.TryGetValue(lp.PieceId, out var kp)) return false;
            if (kp.Race == look.Race && kp.Group is { } g && nf.Groups.Contains(g)) return true;
            if (kp.Covers is { } c && nf.Parts.Contains(c)) return true;
            var side = kp.Side.Length > 0 ? kp.Side : "R";
            string S(string id) => id.EndsWith(".X", StringComparison.Ordinal) ? id[..^1] + side : id.Replace(".X.", "." + side + ".", StringComparison.Ordinal);
            foreach (var f in kp.Forms)
            {
                if (f.Kind is KitFormKind.Shell or KitFormKind.Band && nf.Parts.Contains(S(f.Base))) return true;
                if (f.Place is { Mode: "seat" } pl && nf.Parts.Contains(S(pl.Target))) return true;
                if (kp.Race == look.Race && f.Json["rides"] is JsonValue rv && rv.TryGetValue<string>(out var j) && joints.Contains(S(j))) return true;
            }
            return false;
        }
        return With(look, look.Pieces.Where(p => !Drops(p)).ToArray());
    }

    /// <summary>The members of every any-of set present in a look: a race-owned piece of a member group, or a member base
    /// part (always present: it is the body). One entry per set, empty where nothing of the set is drawn.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Present(PeopleWorld w, LookRecipe look, NameFeature nf)
        => nf.Sets.Select(set => (IReadOnlyList<string>)set.Where(m =>
                m.StartsWith("part:", StringComparison.Ordinal)
                    ? w.Base(look.Race, look.Build, look.Head).Recipe.Parts.Any(p => p.Id == m[5..])
                    : look.Pieces.Any(p => w.Kit.Pieces.TryGetValue(p.PieceId, out var kp) && kp.Race == look.Race && kp.Group == m[6..])).ToArray())
            .ToArray();

    // ---- masks -------------------------------------------------------------------------------------------------------

    /// <summary>A look's opened masks in the given views: the assembled mesh at <paramref name="lod"/>, CPU-skinned at the
    /// probe's rest for it (its splay and wing yield) and placed by the solver's BodyLocal (RaceSilhouette's machinery).</summary>
    public static RaceSilhouette.Bits[] Masks(PeopleWorld w, LookRecipe look, int lod, IReadOnlyList<RaceSilhouette.View> views)
    {
        var f = w.Assemble(look, lod);
        var (skin, local) = RaceHit.RestWithLocal(w, look.Race, look.Build, look.Head, look.ArmSplayDeg, 0f, look.WingOutDeg, look.WingBackDeg);
        var (p, _) = CpuSkin.Apply(f.Arrays, skin);
        var world = p.Select(q => local * q).ToArray();
        var tris = f.Triangles;
        return views.Select(v =>
        {
            var uv = world.Select(q => RaceSilhouette.Project(v, q)).ToArray();
            var px = RaceSilhouette.Raster(uv, tris, v.Scale, 1f, out var ww, out var hh);
            return RaceSilhouette.Pack(px, ww, hh);
        }).ToArray();
    }

    /// <summary>The opened pixels the name features add to a look, per view (the look minus the look without them).</summary>
    public static int[] FeatureArea(PeopleWorld w, LookRecipe look, NameFeature nf, int lod, IReadOnlyList<RaceSilhouette.View> views)
    {
        var with = Masks(w, look, lod, views);
        var without = Masks(Without(w, nf), Strip(w, look, nf), lod, views);
        return Enumerable.Range(0, views.Count).Select(i => RaceSilhouette.Bits.Minus(with[i], without[i])).ToArray();
    }

    /// <summary>The look with no gear: only its race's feature and always-worn pieces, everything else (build, head, tones,
    /// splay, wing yield) as the look has it, so a survival ratio measures the cover alone.</summary>
    public static LookRecipe Ungeared(PeopleWorld w, LookRecipe look)
    {
        var own = RaceFeatures.PieceIds(w.Kit, look.Race);
        return With(look, look.Pieces.Where(p => own.Contains(p.PieceId)).ToArray());
    }

    /// <summary>One survival row: per view the look's and the bare twin's name-feature areas (px), the worst ratio and its view.</summary>
    internal sealed record SurviveRow(string Name, int[] Look, int[] Bare, double Worst, string WorstView, IReadOnlyList<IReadOnlyList<string>> Present)
    {
        public override string ToString() => FormattableString.Invariant($"{Name,-46} worst {Worst:0.000} ({WorstView})   ")
            + string.Join(" ", RaceSilhouette.Views.Select((v, i) => FormattableString.Invariant($"{v.Name} {Look[i]}/{Bare[i]}")));
    }

    public static SurviveRow Survival(PeopleWorld w, string name, LookRecipe look, NameFeature nf)
    {
        var views = RaceSilhouette.Views;
        var a = FeatureArea(w, look, nf, 0, views);
        var b = FeatureArea(w, Ungeared(w, look), nf, 0, views);
        var worst = double.PositiveInfinity;
        var at = "-";
        for (var i = 0; i < views.Length; i++)
        {
            if (b[i] == 0) continue;
            var r = a[i] / (double)b[i];
            if (r < worst) { worst = r; at = views[i].Name; }
        }
        return new SurviveRow(name, a, b, worst, at, Present(w, look, nf));
    }

    /// <summary>T40's survival over a race's looks: every role preset and every helmet and chest family at every step and
    /// variant (standard build, the race's first head, default features). Returns the failing lines and prints every row.</summary>
    public static List<string> SurvivalRows(PeopleWorld w, string race, ITestOutputHelper output)
    {
        var nf = Of(w.Kit, race);
        var looks = new List<(string Name, LookRecipe Look)>();
        foreach (var o in w.EveryFamilyAlone(race).Where(o => o.Slot is "helmet" or "chestplate"))
            looks.Add(($"{race} {o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.WearRace(race, "standard", new[] { o })));
        looks.AddRange(w.RoleLooks(race));
        var rows = new SurviveRow[looks.Count];
        Parallel.For(0, looks.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => rows[i] = Survival(w, looks[i].Name, looks[i].Look, nf));
        var fails = new List<string>();
        foreach (var r in rows)
        {
            output.WriteLine(r.ToString());
            for (var k = 0; k < r.Present.Count; k++)
                if (r.Present[k].Count == 0)
                    fails.Add($"{r.Name}: nameFeature[{k}] [{string.Join(", ", nf.Sets[k])}] has no member in the look (hidden or absent, D99)");
            if (r.Bare.All(x => x == 0))
                fails.Add($"{r.Name}: the bare twin's name features add no silhouette in any view; nothing to survive");
            else if (!(r.Worst >= Survive))
                fails.Add(FormattableString.Invariant($"{r.Name}: the name features keep {r.Worst:0.000} of the bare race's silhouette in {r.WorstView}, under {Survive} (D99)"));
        }
        return fails;
    }

    /// <summary>The bare race's own (its default look, no gear): the name features clear T4's bracket floor in every view,
    /// unless the race is named by proportion. Returns the failing lines.</summary>
    public static List<string> FloorRows(PeopleWorld w, string race, ITestOutputHelper output)
    {
        var nf = Of(w.Kit, race);
        var bare = w.WearRace(race, "standard", Array.Empty<Outfit>());
        var views = RaceSilhouette.Views;
        var a = FeatureArea(w, bare, nf, 0, views);
        var fails = new List<string>();
        for (var i = 0; i < views.Length; i++)
        {
            var floor = Bracket * views[i].Scale * views[i].Scale;
            output.WriteLine(FormattableString.Invariant($"{race} bare, {views[i].Name}: the name features add {a[i]} px (floor {floor:0}){(nf.ByProportion ? " [named by proportion: no floor]" : "")}"));
            if (!nf.ByProportion && a[i] < floor)
                fails.Add(FormattableString.Invariant($"{race} bare, {views[i].Name}: the name features add {a[i]} px, under T4's bracket floor {floor:0} px"));
        }
        return fails;
    }

    /// <summary>D109's LOD rows on the bare race's default look. Returns the failing lines.</summary>
    public static List<string> LodRowsOf(PeopleWorld w, string race, ITestOutputHelper output)
    {
        var nf = Of(w.Kit, race);
        var bare = w.WearRace(race, "standard", Array.Empty<Outfit>());
        var fails = new List<string>();
        foreach (var (lod, distance) in LodRows)
        {
            var views = GameViews(distance);
            var at0 = FeatureArea(w, bare, nf, 0, views);
            var atL = FeatureArea(w, bare, nf, lod, views);
            var counted = 0;
            for (var i = 0; i < views.Length; i++)
            {
                // A view where the name features do not reach T4's bracket floor at this scale even at LOD0 (2.1 px at 56
                // tiles, 8.5 at 28) reads nothing there to keep: a 2-px sliver that the coarser lattice nudges to 0 is
                // the opening's noise, not a lost outline. It is printed and not counted.
                var floor = Bracket * views[i].Scale * views[i].Scale;
                var counts = at0[i] >= floor;
                var ratio = at0[i] == 0 ? double.NaN : atL[i] / (double)at0[i];
                output.WriteLine(FormattableString.Invariant($"{race} LOD{lod} at {distance:0} tiles, {views[i].Name}: {atL[i]} px against LOD0's {at0[i]} ({(double.IsNaN(ratio) ? "-" : ratio.ToString("0.000", CultureInfo.InvariantCulture))}){(counts ? "" : $" [LOD0 under the bracket floor {floor:0.0} px at this scale: not counted]")}"));
                if (!counts) continue;
                counted++;
                if (!(ratio >= LodKeep))
                    fails.Add(FormattableString.Invariant($"{race} LOD{lod} at {distance:0} tiles, {views[i].Name}: the name features keep {ratio:0.000} of LOD0's area, under {LodKeep} (D109)"));
            }
            if (counted == 0) output.WriteLine($"{race} LOD{lod}: the name features read under the bracket floor at {distance:0} tiles even at LOD0 (information)");
        }
        return fails;
    }

    /// <summary>
    /// D109's structural half (S7b's "every name-feature part is present in the LOD2 mesh"): on the bare race's default
    /// look, every part of every name-feature member that owns a vertex at LOD0 (a member base part; each part of a member
    /// feature piece) still owns one at LOD1 and at LOD2. The opened-area rows above measure what reads; at 56 tiles a
    /// part under the 0.045-plan-unit drop radius is under 2 px wide and the 2x2 opening removes it at LOD0 too, so its
    /// "gone at LOD2" is seen here. A member part masked out of a level is present there when the FeatureOutline that stands
    /// in for it owns a vertex at that level (<see cref="StandIn"/>, LC6b); removing that outline turns its members red here.
    /// Returns the failing lines.
    /// </summary>
    public static List<string> LodPresence(PeopleWorld w, string race, ITestOutputHelper output)
    {
        var nf = Of(w.Kit, race);
        var bare = w.WearRace(race, "standard", Array.Empty<Outfit>());
        var fails = new List<string>();
        var members = Enumerable.Range(0, bare.Pieces.Count)
            .Where(i => w.Kit.Pieces.TryGetValue(bare.Pieces[i].PieceId, out var kp) && kp.Race == race && kp.Group is { } g && nf.Groups.Contains(g)).ToArray();
        IReadOnlySet<string> Owned(Figure f, int piece)
            => (piece < 0 ? f.BaseParts : f.PieceParts(piece)).Where(id => id.Length > 0).ToHashSet(StringComparer.Ordinal);
        var lod0 = w.Assemble(bare, 0);
        foreach (var lod in new[] { 1, 2 })
        {
            var f = w.Assemble(bare, lod);
            var baseAt0 = Owned(lod0, -1);
            var baseAt = Owned(f, -1);
            foreach (var part in nf.Parts.OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!baseAt0.Contains(part)) continue;
                output.WriteLine($"{race} LOD{lod}: base part {part} {(baseAt.Contains(part) ? "present" : "GONE")}");
                if (!baseAt.Contains(part)) fails.Add($"{race} LOD{lod}: name-feature part {part} owns no vertex (gone at LOD{lod}, D109)");
            }
            foreach (var i in members)
            {
                var at0 = Owned(lod0, i);
                var at = Owned(f, i);
                var kp = w.Kit.Pieces[bare.Pieces[i].PieceId];
                var stoodIn = 0;
                foreach (var part in at0.Where(p => !at.Contains(p)).OrderBy(p => p, StringComparer.Ordinal))
                {
                    if (StandIn(kp, part, at) is { } outline)
                    {
                        stoodIn++;
                        output.WriteLine($"{race} LOD{lod}: {bare.Pieces[i].PieceId} part {part} stood in for by {outline}");
                        continue;
                    }
                    fails.Add($"{race} LOD{lod}: name-feature piece {bare.Pieces[i].PieceId} part {part} owns no vertex (gone at LOD{lod}, D109)");
                }
                output.WriteLine($"{race} LOD{lod}: {bare.Pieces[i].PieceId} {at.Count(at0.Contains)} of {at0.Count} parts present, {stoodIn} stood in for by an outline");
            }
        }
        return fails;
    }

    /// <summary>
    /// LC6b's amendment to D109's structural half: a member part that owns no vertex at a level is still PRESENT when an
    /// outline stands in for it there, i.e. its piece carries a FeatureOutline part (id "outline.k") whose "_of" names the
    /// member's index in the piece's parts and that outline owns a vertex at this level. The outline is the member at LOD2
    /// (D175's masks give the member "hv01" and the outline "2"), so the feature is never dropped, only drawn as one loft;
    /// remove the outline from the kit and the member is gone at LOD2 again, which this row reports. The member's part id is
    /// the builder's "pieceId.n" (n its index in the parts); an authored id is never a masked member. Null when nothing
    /// stands in for it.
    /// </summary>
    internal static string? StandIn(KitPiece kp, string partId, IReadOnlySet<string> presentAtLevel)
    {
        var dot = partId.LastIndexOf('.');
        if (dot < 0 || !int.TryParse(partId.AsSpan(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return null;
        foreach (var f in kp.Forms)
            if (f.Id.StartsWith(FeatureOutline.IdPrefix, StringComparison.Ordinal) && presentAtLevel.Contains(f.Id) &&
                f.Json[FeatureOutline.MembersKey] is JsonArray of && of.Any(x => x is JsonValue v && v.TryGetValue<int>(out var m) && m == n))
                return f.Id;
        return null;
    }

    // ---- the worn props ----------------------------------------------------------------------------------------------

    /// <summary>The worn props of a look on its race: every rigid (layer 4 or 5) piece that is a prop.* piece or a race's
    /// replacement of one (fit.replace's values for prop.* keys).</summary>
    public static IReadOnlyList<int> WornProps(PeopleWorld w, LookRecipe look)
    {
        var replacements = w.Kit.Races.TryGetValue(look.Race, out var block) && block.Fit is { } fit
            ? fit.Replace.Where(kv => kv.Key.StartsWith("prop.", StringComparison.Ordinal)).SelectMany(kv => kv.Value).SelectMany(KitCatalog.Expand).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        return Enumerable.Range(0, look.Pieces.Count)
            .Where(i => look.Pieces[i].Layer >= 4 && (look.Pieces[i].PieceId.StartsWith("prop.", StringComparison.Ordinal) || replacements.Contains(look.Pieces[i].PieceId)))
            .ToArray();
    }

    /// <summary>
    /// T40's worn-prop rows on one look: (1) at rest, no rigid worn prop encloses a name-feature member where it leaves the
    /// body (the member's posed vertex outside the base body nearest its surface); (2) in every hard pose, at spread 0 and
    /// 1 for a winged race, no worn prop and no race member (RaceRigid.Members: feature parts and non-key anatomy) is
    /// inside the other deeper than clearance.maxPenetration. Returns the failing lines.
    /// </summary>
    public static List<string> PropRows(PeopleWorld w, string name, LookRecipe look)
    {
        var fails = new List<string>();
        var props = WornProps(w, look);
        if (props.Count == 0 || look.Race == KitCatalog.Planoman) return fails;
        var nf = Of(w.Kit, look.Race);
        var limit = w.Kit.Clearance.MaxPenetration;
        foreach (var spread in w.Winged(look.Race) ? new[] { 0f, 1f } : new[] { 0f })
        {
            var f = w.Assemble(look, 0, spread);
            var members = RaceRigid.Members(f);
            var nfMembers = members.Where(m => m.Piece < 0 ? nf.Parts.Contains(m.Part)
                                                           : w.Kit.Pieces.TryGetValue(look.Pieces[m.Piece].PieceId, out var kp) && kp.Group is { } g && nf.Groups.Contains(g)).ToArray();
            foreach (var pose in f.HardPoses())
            {
                var pl = new PosedLook(f, pose);
                if (pose.Name.StartsWith("rest", StringComparison.Ordinal))
                    foreach (var m in nfMembers)
                    {
                        var pts = RaceRigid.Points(pl, m);
                        var body = pl.BaseBvh;
                        var root = pts.Select(q => (Q: q, D: body.Signed(q).Signed)).Where(x => x.D > 0f).OrderBy(x => x.D).Select(x => (Vector3?)x.Q).FirstOrDefault();
                        if (root is not { } r) continue;
                        foreach (var i in props)
                            if (pl.PieceBvh(i).NearBox(r, 0f) && pl.PieceBvh(i).Signed(r).Signed < 0f)
                                fails.Add($"{name} {pose.Name}: worn prop {look.Pieces[i].PieceId} encloses the root of name feature {m.Name}");
                    }
                foreach (var m in members)
                {
                    var mb = new Lazy<TriBvh>(() => RaceRigid.Bvh(pl, m));
                    var mp = RaceRigid.Points(pl, m);
                    foreach (var i in props)
                    {
                        if (pl.PieceBvh(i).Empty || !pl.PieceBvh(i).BoxesOverlap(mb.Value, 0f)) continue;
                        var depth = Math.Max(RaceRigid.Depth(mp, pl.PieceBvh(i), f.Unit), RaceRigid.Depth(pl.Points(i), mb.Value, f.Unit));
                        if (depth > limit)
                            fails.Add(FormattableString.Invariant($"{name} {pose.Name}: worn prop {look.Pieces[i].PieceId} and {m.Name} meet {depth:0.0000} plan units deep (limit {limit})"));
                    }
                }
            }
        }
        return fails;
    }

    // ---- T9 per race ---------------------------------------------------------------------------------------------------

    public static double Saturation(Color c)
    {
        var max = Math.Max(c.R, Math.Max(c.G, c.B));
        var min = Math.Min(c.R, Math.Min(c.G, c.B));
        return max <= 0 ? 0 : (max - min) / max;
    }

    /// <summary>
    /// T9 on one assembled villager look: every vertex at most 0.45 saturated, except on a rich race its skin- and
    /// accent-substituted vertices (a base vertex in a substituted region whose skin-key weight, recovered by the
    /// assembler's own solve, is over 0.02; a feature piece's Skin and Accent vertices), which may reach 0.50. Returns
    /// the worst saturation of each class and the failing lines.
    /// </summary>
    public static (double Quiet, double Skin, List<string> Fails) Muted(PeopleWorld w, string name, LookRecipe look)
    {
        var f = w.Assemble(look, 0);
        var a = f.Arrays;
        var rich = w.Kit.Races.TryGetValue(look.Race, out var block) && block.Tones is { Rich: true };
        var baseLod = f.Base.Lod(0);
        var baseKinds = f.Base.Kinds[0]!;
        double worstQuiet = 0, worstSkin = 0;
        int overQuiet = 0, overSkin = 0;
        for (var v = 0; v < a.Colors.Length; v++)
        {
            var s = Saturation(a.Colors[v]);
            var mesh = f.Sources.Mesh[v];
            var src = f.Sources.Vertex[v];
            bool skinned;
            if (mesh < 0)
            {
                var kind = (PeopleVertexKind)baseKinds[src];
                skinned = kind is not (PeopleVertexKind.Other or PeopleVertexKind.Eye)
                          && w.Assembler.KeyWeights(f.Base, baseLod.Colors[src], raw: false).Skin > SkinWeightFloor;
            }
            else
            {
                var kind = (PeopleVertexKind)f.Meshes[mesh].Kinds[0]![src];
                skinned = kind is PeopleVertexKind.Skin or PeopleVertexKind.Accent;
            }
            if (rich && skinned)
            {
                worstSkin = Math.Max(worstSkin, s);
                if (s > Rich + 1e-6) overSkin++;
            }
            else
            {
                worstQuiet = Math.Max(worstQuiet, s);
                if (s > Quiet + 1e-6) overQuiet++;
            }
        }
        var fails = new List<string>();
        if (overQuiet > 0) fails.Add(FormattableString.Invariant($"{name}: {overQuiet} vertices above saturation {Quiet} (max {worstQuiet:0.000})"));
        if (overSkin > 0) fails.Add(FormattableString.Invariant($"{name}: {overSkin} skin or accent vertices of a rich race above {Rich} (max {worstSkin:0.000})"));
        return (worstQuiet, worstSkin, fails);
    }
}

public class RaceFitTests
{
    private readonly ITestOutputHelper _out;

    public RaceFitTests(ITestOutputHelper output) => _out = output;

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    private static IReadOnlyList<string> ShippedRaces
    {
        get
        {
            var races = Shipped.Races.Where(r => r != KitCatalog.Planoman).ToArray();
            Assert.True(races.Length == 4, $"the shipped kit holds {races.Length} races besides Planoman: {string.Join(", ", races)}");
            return races;
        }
    }

    private void Print(IEnumerable<string> fails, string what)
    {
        var list = fails.ToList();
        _out.WriteLine($"{what}: {list.Count} failing row(s)");
        foreach (var f in list.Take(60)) _out.WriteLine("    " + f);
    }

    // ==================================================================================================================
    // The machinery's step and build rows (shared by the shipped and the toy cases)
    // ==================================================================================================================

    /// <summary>
    /// Every step on a race (T4's structural half, D17, D104): for every family no race owns (drawn through the race's
    /// map), steps 2-4 against the step before, the FINISHED piece ids less the race's own feature and always-worn pieces.
    /// Returns the failing lines.
    /// </summary>
    private static List<string> Steps(PeopleWorld w, string race)
    {
        var fails = new List<string>();
        var own = RaceFeatures.PieceIds(w.Kit, race);
        foreach (var (slot, fams) in w.Kit.Families)
            foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null && kv.Value.Races.Count == 0))
            {
                HashSet<string> At(int step) => w.WearRace(race, "standard", new[] { new Outfit(slot, name, step) })
                    .Pieces.Select(p => p.PieceId).Where(id => !own.Contains(id)).ToHashSet(StringComparer.Ordinal);
                var drawn = w.Drawn(race, new Outfit(slot, name, 1)).Family.Name;
                for (var k = 2; k <= 4; k++)
                    if (At(k).SetEquals(At(k - 1)))
                        fails.Add($"{race}: {slot}.{name}{(drawn == name ? "" : $" (drawn as {drawn})")} step {k} adds or replaces nothing after the race's replacements and hide rules (D17, D104)");
            }
        return fails;
    }

    /// <summary>
    /// Every admitted piece built (T40): every piece of every family the race may wear, at every step and variant, as
    /// the finished look gives it (its Param included), built on every build (the race's first head) with no builder
    /// notice and meshed at LOD0, LOD1 and LOD2. <paramref name="only"/> narrows it to some pieces. Returns the failing
    /// lines.
    /// </summary>
    private List<string> Builds(PeopleWorld w, string race, Func<string, bool>? only = null)
    {
        var head = RaceTree.HeadsOf(w.Kit, race)[0];
        var pieces = new Dictionary<string, (string Build, LookPiece Piece, Outfit From)>(StringComparer.Ordinal);
        foreach (var build in RaceTree.BuildsOf(w.Kit, race).Keys)
            foreach (var o in w.EveryFamilyAlone(race))
                foreach (var p in w.WearRace(race, build, new[] { o }, head).Pieces.Where(p => only?.Invoke(p.PieceId) ?? true))
                    pieces.TryAdd($"{build}|{p.PieceId}|{p.Material}|{p.Param}", (build, p, o));
        var list = pieces.Values.ToArray();
        var lines = new string?[list.Length];
        Parallel.For(0, list.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var (build, p, from) = list[i];
            var res = w.Builder.Build(race, build, head, p, muted: false);
            if (res.InvalidReason is not null || res.Notices.Count > 0)
            {
                lines[i] = $"{race} {build}: {p.PieceId} ('{p.Param}'), worn with {from.Slot}.{from.Family} s{from.Step} v{from.Variant}, builds with {res.InvalidReason ?? string.Join("; ", res.Notices)}";
                return;
            }
            var mesh = w.Piece(race, build, head, p, muted: false);
            for (var lod = 0; lod < 3; lod++) _ = mesh.Lod(lod);
        });
        _out.WriteLine($"{w.Name}: {race}: {list.Length} distinct worn pieces built on every build at every LOD");
        return lines.OfType<string>().ToList();
    }

    private List<string> Props(PeopleWorld w, string race)
    {
        var looks = w.RoleLooks(race);
        var fails = new List<string>();
        var rows = new List<string>[looks.Count];
        Parallel.For(0, looks.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => rows[i] = RaceFit.PropRows(w, looks[i].Name, looks[i].Look));
        foreach (var r in rows) fails.AddRange(r);
        _out.WriteLine($"{w.Name}: {race}: {looks.Count} role looks, {looks.Count(l => RaceFit.WornProps(w, l.Look).Count > 0)} with worn props");
        return fails;
    }

    /// <summary>
    /// T9 per race on every resident of the race (through the preview, variants 0-3). <paramref name="bare"/> measures the
    /// resident UNGEARED (<see cref="RaceFit.Ungeared"/>: its race's feature and always-worn pieces only, with the
    /// resident's own hash-drawn tones, features and the villager mute kept), which is the race's body half of T9: its
    /// skin, accent and palette swatches and its feature pieces' keys, the numbers LC1 tunes. Without it, the whole
    /// dressed resident is measured, which is the legacy gear's half (review 2, RV4R2-12).
    /// </summary>
    private List<string> Residents(PeopleWorld w, string race, bool bare = false)
    {
        var fails = new List<string>();
        var residents = w.RoleLooks(race).Where(l => l.Name.Contains("resident", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(residents);
        foreach (var (name0, look0) in residents)
        {
            Assert.True(look0.Muted, $"{name0} is not muted");
            var (name, look) = bare ? (name0 + " ungeared", RaceFit.Ungeared(w, look0)) : (name0, look0);
            var (quiet, skin, f) = RaceFit.Muted(w, name, look);
            _out.WriteLine(FormattableString.Invariant($"{name}: max saturation {quiet:0.000}{(skin > 0 ? $", rich skin and accent {skin:0.000}" : "")}"));
            fails.AddRange(f);
        }
        return fails;
    }

    /// <summary>
    /// The bare half of T40's build row (review 2, RV4R2-12): every piece a race owns (each option of each detail layer,
    /// and the always-worn pieces), worn ALONE on the bare body as the finished look gives it (its Param included, so a
    /// seated wing mount is seated on the skin), built on every build (the race's first head) with no builder notice and
    /// meshed at LOD0, LOD1 and LOD2. One layer is switched at a time, the others at their defaults, so every option is
    /// built exactly as a villager can draw it. The worn half (every admitted family's pieces) is
    /// <see cref="Builds"/>'s, parked on LegacyKitSkip. Returns the failing lines.
    /// </summary>
    private List<string> FeatureBuilds(PeopleWorld w, string race)
    {
        var head = RaceTree.HeadsOf(w.Kit, race)[0];
        var own = RaceFeatures.PieceIds(w.Kit, race);
        var block = w.Kit.Races[race];
        var pieces = new Dictionary<string, (string Build, LookPiece Piece, string From)>(StringComparer.Ordinal);
        foreach (var build in RaceTree.BuildsOf(w.Kit, race).Keys)
            foreach (var (layer, row) in block.Features)
                foreach (var option in row.Options.Keys)
                {
                    var look = w.WearRace(race, build, Array.Empty<Outfit>(), head, new Dictionary<string, string> { [layer] = option });
                    foreach (var p in look.Pieces.Where(p => own.Contains(p.PieceId)))
                        pieces.TryAdd($"{build}|{p.PieceId}|{p.Material}|{p.Param}", (build, p, $"{layer}={option}"));
                }
        var list = pieces.Values.ToArray();
        var lines = new string?[list.Length];
        Parallel.For(0, list.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var (build, p, from) = list[i];
            var res = w.Builder.Build(race, build, head, p, muted: false);
            if (res.InvalidReason is not null || res.Notices.Count > 0)
            {
                lines[i] = $"{race} {build}: {p.PieceId} ('{p.Param}'), bare with {from}, builds with {res.InvalidReason ?? string.Join("; ", res.Notices)}";
                return;
            }
            var mesh = w.Piece(race, build, head, p, muted: false);
            for (var lod = 0; lod < 3; lod++) _ = mesh.Lod(lod);
        });
        _out.WriteLine($"{w.Name}: {race}: {list.Length} distinct race-owned pieces built bare on every build at every LOD");
        return lines.OfType<string>().ToList();
    }

    // ==================================================================================================================
    // Shipped kit: the four races. Review 2 (RV4R2-12, LC1): each of S8b's five shipped-race cases is split by what it
    // DRESSES. Its BARE half (the race's own body, feature and always-worn pieces, no gear) carries RaceTuningSkip: the
    // races' body numbers LC1 tunes, so LC1 clears it. Its WORN half (the race dressed in the legacy families or role
    // presets) carries LegacyKitSkip: LC1 tunes no gear and cannot make it green, and AR6c re-points it at the layered
    // outfits fitted by rules (spec 11.4.4, T40's worn rows), as F1a did for the other gear-on-race loops (note N1).
    // ==================================================================================================================

    /// <summary>T40's build row, bare half: every race-owned piece builds on every build at every LOD, alone on the
    /// bare body.</summary>
    [Fact(Skip = PeopleTestGates.RaceTuningSkip)]
    public void EveryRaceBuildsEveryFeaturePiece()
    {
        var fails = ShippedRaces.SelectMany(r => FeatureBuilds(Shipped, r)).ToList();
        Print(fails, "shipped races, the race-owned pieces bare");
        Assert.True(fails.Count == 0, string.Join("\n", fails.Take(40)));
    }

    /// <summary>T40's step and build rows, worn half: every admitted legacy family adds a piece at every step on the race
    /// (T4's structural half) and every worn piece builds; the race's own pieces are the bare half's.</summary>
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void EveryRaceKeepsEveryStepAndBuildsEveryWornPiece()
    {
        var fails = ShippedRaces.SelectMany(r =>
        {
            var own = RaceFeatures.PieceIds(Shipped.Kit, r);
            return Steps(Shipped, r).Concat(Builds(Shipped, r, id => !own.Contains(id)));
        }).ToList();
        Print(fails, "shipped races, steps and worn builds");
        Assert.True(fails.Count == 0, string.Join("\n", fails.Take(40)));
    }

    /// <summary>T40's floor row, bare half: the bare race's name features clear T4's bracket floor in every T37 view
    /// (a race named by proportion excepted).</summary>
    [Fact(Skip = PeopleTestGates.RaceTuningSkip)]
    public void TheBareNameFeatureClearsTheBracketFloor()
    {
        var fails = ShippedRaces.SelectMany(r => RaceFit.FloorRows(Shipped, r, _out)).ToList();
        Print(fails, "shipped races, the bare name feature's floor");
        Assert.True(fails.Count == 0, string.Join("\n", fails.Take(40)));
    }

    /// <summary>T40's survival rows, worn half: in every helmet and chest family and every role preset the name features
    /// keep 80% of the bare race's (D99).</summary>
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void NoGearCoversARaceNameFeature()
    {
        var fails = ShippedRaces.SelectMany(r => RaceFit.SurvivalRows(Shipped, r, _out)).ToList();
        Print(fails, "shipped races, the name feature survives");
        Assert.True(fails.Count == 0, string.Join("\n", fails.Take(40)));
    }

    /// <summary>D109's rows (bare: the race's default look, no gear), whole.</summary>
    [Fact(Skip = PeopleTestGates.RaceTuningSkip)]
    public void EveryRaceNameFeatureSurvivesEveryLod()
    {
        var fails = ShippedRaces.SelectMany(r => RaceFit.LodPresence(Shipped, r, _out).Concat(RaceFit.LodRowsOf(Shipped, r, _out))).ToList();
        Print(fails, "shipped races, the LOD rows");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>The worn props (D104), whole: every row dresses a race in a role preset, so all of it is worn.</summary>
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void WornPropsFitEveryRace()
    {
        var fails = ShippedRaces.SelectMany(r => Props(Shipped, r)).ToList();
        Print(fails, "shipped races, the worn props");
        Assert.True(fails.Count == 0, string.Join("\n", fails.Take(40)));
    }

    /// <summary>T9 per race, bare half: every resident of every race, ungeared, muted at 0.45 (a rich race's skin and
    /// accent at 0.50). This is the "T9 holds per race" of LC1's done-when.</summary>
    [Fact(Skip = PeopleTestGates.RaceTuningSkip)]
    public void EveryRaceResidentBodyIsMuted()
    {
        var fails = ShippedRaces.SelectMany(r => Residents(Shipped, r, bare: true)).ToList();
        Print(fails, "shipped races, T9 ungeared");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>T9 per race, worn half: every resident of every race as dressed in the legacy role preset.</summary>
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void EveryRaceResidentIsMuted()
    {
        var fails = ShippedRaces.SelectMany(r => Residents(Shipped, r, bare: false)).ToList();
        Print(fails, "shipped races, T9");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    // ==================================================================================================================
    // The machinery on S1a's toy-race kit (unskipped), each red fixture beside its green twin
    // ==================================================================================================================

    private static PeopleWorld Toy => PeopleWorld.Toy.Value;

    private static JsonObject ToyBlock(JsonObject j) => j["races"]!["toy"]!.AsObject();

    [Fact]
    public void TheToyKeepsEveryStep()
    {
        var fails = Steps(Toy, "toy");
        Print(fails, "toy, steps");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>A race fit whose replace empties a step: the light chest's step 2 adds only tunic.hemband, replaced here
    /// by nothing, so on the toy step 2 adds nothing.</summary>
    [Fact]
    public void ARaceFitThatEmptiesAStepFails()
    {
        var w = PeopleWorld.ToyFixture("toy, tunic.hemband replaced by nothing", j => ToyBlock(j)["fit"]!["replace"]!["tunic.hemband"] = new JsonArray());
        var fails = Steps(w, "toy");
        Print(fails, "fixture, an emptied step");
        Assert.Contains(fails, l => l.Contains("chestplate.light step 2 adds or replaces nothing", StringComparison.Ordinal));
        Assert.Single(fails);
    }

    /// <summary>Every piece the toy may wear builds with no builder notice on every build at every LOD (its features and
    /// every admitted family's pieces), the always-worn mount aside: it is <see cref="TheAlwaysWornMountIsPlaced"/>'s.</summary>
    [Fact]
    public void EveryToyPieceBuildsAtEveryLod()
    {
        var fails = Builds(Toy, "toy", id => id != "toy.mount");
        Print(fails, "toy, builds");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>The bare build row's machinery (review 2, LC1): every toy-owned piece, each option of each layer and the
    /// always-worn mount, builds alone on the bare toy on every build at every LOD.</summary>
    [Fact]
    public void EveryToyFeaturePieceBuildsBare()
    {
        var fails = FeatureBuilds(Toy, "toy");
        Print(fails, "toy, race-owned pieces bare");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>
    /// The bare build row reaches a NON-default option: the ridged crest (the toy's default is spined) seated on a part
    /// the toy has not got is a builder notice, and FeatureBuilds reports it on every build. <see cref="Builds"/> draws
    /// every look with the default features and would never build this piece, which is why the bare row walks the
    /// options one layer at a time.
    /// </summary>
    [Fact]
    public void ABrokenNonDefaultFeatureFailsTheBareBuildRow()
    {
        var w = PeopleWorld.ToyFixture("toy, ridged crest seated on a missing part", j =>
            PeopleWorld.PieceJson(j, "toy.crest.ridged")["parts"] = JsonNode.Parse(
                """[{ "kind": "blob", "place": { "seat": { "part": "nosuchpart", "s": 0.5, "dir": "front" }, "standoff": 0.004 }, "radii": [0.02, 0.02, 0.02], "lod2": true }]"""));
        var fails = FeatureBuilds(w, "toy");
        Print(fails, "fixture, a broken non-default feature");
        Assert.NotEmpty(fails);
        Assert.All(fails, l => Assert.Contains("toy.crest.ridged", l, StringComparison.Ordinal));
        Assert.Equal(RaceTree.BuildsOf(w.Kit, "toy").Count, fails.Count);
        Assert.Empty(Builds(w, "toy", id => id == "toy.crest.ridged"));
    }

    /// <summary>
    /// The toy's wing mount, a loft through seats (spec 3.1.5 revision 3), builds from the Param its finished look carries
    /// with no builder notice in every outfit the toy may wear; and it stands OUTSIDE a coat (D94: "seated on the
    /// outermost present back surface"): under the heavy chest at step 1 every one of its five seats carries the coat's
    /// t_out (none reads the bare skin's 0), and the yoke's middle point, the back seat, built from that look stands
    /// behind the bare body's by at least 90% of that t_out (the coat's thickness at the seat, in plan units as the
    /// recipe is; the seat's "back" is projected into the torso's cross-section at s 0.87, which the spine tilts, so the
    /// move along x is t_out times that tilt's cosine: 0.044 of 0.045 on the toy). The old placer gave
    /// the mount no Param, so the builder read 0 for every seat: a notice in every look, and the yoke on the skin inside
    /// the cuirass.
    /// </summary>
    [Fact]
    public void TheAlwaysWornMountIsPlaced()
    {
        var w = Toy;
        var fails = Builds(w, "toy", id => id == "toy.mount");
        Print(fails, "toy, the always-worn mount");
        Assert.True(fails.Count == 0, string.Join("\n", fails));

        LookPiece Mount(LookRecipe l) => l.Pieces.Single(p => p.PieceId == "toy.mount");
        var bare = Mount(w.WearRace("toy", "standard", Array.Empty<Outfit>()));
        var coat = Mount(w.WearRace("toy", "standard", new[] { new Outfit("chestplate", "heavy", 1) }));
        double[] Values(LookPiece p) => p.Param.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        _out.WriteLine($"toy.mount Param: bare '{bare.Param}', under chestplate.heavy s1 '{coat.Param}'");
        Assert.Equal(new[] { 0.0, 0.0, 0.0, 0.0, 0.0 }, Values(bare));
        Assert.All(Values(coat), t => Assert.True(t > 0, $"a seat of the mount reads the bare skin under the heavy chest ('{coat.Param}')"));

        Vector3 BackSeat(LookPiece p)
        {
            var res = w.Builder.Build("toy", "standard", RaceTree.HeadsOf(w.Kit, "toy")[0], p, muted: false);
            Assert.True(res.InvalidReason is null && res.Notices.Count == 0, $"toy.mount ('{p.Param}'): {res.InvalidReason ?? string.Join("; ", res.Notices)}");
            return res.Recipe.Parts.OfType<LoftDef>().Single(d => d.Id.EndsWith("yoke", StringComparison.Ordinal)).Ctrl[1];
        }
        var (b, c) = (BackSeat(bare), BackSeat(coat));
        var tBack = Values(coat)[1];
        _out.WriteLine(FormattableString.Invariant($"yoke's back seat x: bare {b.X:0.0000}, under the coat {c.X:0.0000} (coat t_out {tBack:0.0000})"));
        Assert.True(b.X - c.X >= 0.9 * tBack, FormattableString.Invariant($"the yoke stands {b.X - c.X:0.0000} behind the bare body's under a coat {tBack:0.0000} thick: it is inside the coat"));
    }

    /// <summary>
    /// The survival rows read the toy: the bare toy's name features add silhouette in every view and clear the floor from
    /// the front; the robe at step 1 (nothing on the head, the shoulders or the back) keeps them; the full plate at step 4
    /// (great pauldrons over the blades' roots, the blades yielding aside) does not. The toy is S1a's untuned fixture, so
    /// its other rows are printed as information; the shipped races' are W2e's gate.
    /// </summary>
    [Fact]
    public void TheSurvivalRowsReadTheToy()
    {
        var w = Toy;
        var nf = RaceFit.Of(w.Kit, "toy");
        var floors = RaceFit.FloorRows(w, "toy", _out);
        Assert.DoesNotContain(floors, l => l.Contains("front", StringComparison.Ordinal));
        var robe = RaceFit.Survival(w, "toy chestplate.robes s1", w.WearRace("toy", "standard", new[] { new Outfit("chestplate", "robes", 1) }), nf);
        var plate = RaceFit.Survival(w, "toy chestplate.heavy s4", w.WearRace("toy", "standard", new[] { new Outfit("chestplate", "heavy", 4, 0) }), nf);
        _out.WriteLine(robe.ToString());
        _out.WriteLine(plate.ToString());
        Assert.All(robe.Bare, a => Assert.True(a > 0, "the bare twin's name features add nothing in some view"));
        Assert.True(robe.Worst >= RaceFit.Survive, $"a robe at step 1 covered the toy's name features ({robe.Worst:0.000})");
        Assert.True(plate.Worst < RaceFit.Survive, $"great pauldrons over the blades' roots kept {plate.Worst:0.000} of the name features");
        var all = RaceFit.SurvivalRows(w, "toy", _out);
        _out.WriteLine($"{all.Count} survival rows over the line on the untuned toy (information)");
    }

    /// <summary>A race whose hide rules hide every member of an any-of set: the toy's crest (its set's one group) hidden by
    /// every helm, so a helmeted toy keeps no member of that set.</summary>
    [Fact]
    public void AHideRuleThatHidesAWholeSetFails()
    {
        var w = PeopleWorld.ToyFixture("toy, every helm hides the crest", j =>
            ToyBlock(j)["fit"]!["hide"]!.AsArray().Add(JsonNode.Parse("""{ "hider": "group:helm", "hides": ["group:toy.crest"] }""")));
        var fails = RaceFit.SurvivalRows(w, "toy", _out);
        Print(fails, "fixture, a hidden any-of set");
        Assert.Contains(fails, l => l.Contains("nameFeature[0] [group:toy.crest] has no member in the look", StringComparison.Ordinal));
        Assert.DoesNotContain(RaceFit.SurvivalRows(Toy, "toy", _out), l => l.Contains("has no member", StringComparison.Ordinal));
    }

    /// <summary>
    /// A helmet family that encloses a crest: a fixture family whose step 1 is a rigid dome over the whole of the toy's
    /// crest. The toy's own crest reads 3-6 px at game14 and its union is mostly its blades, so this fixture's toy wears
    /// the bold crest (<see cref="BoldCrest"/>) and names it alone (one any-of set), the race the cover is measured on;
    /// the medium helmet (the toy's band on its cranium) is its twin.
    /// </summary>
    [Fact]
    public void AHelmetThatEnclosesTheCrestFails()
    {
        var w = PeopleWorld.ToyFixture("toy, a crest-enclosing helmet", j =>
        {
            ToyBlock(j)["nameFeature"] = JsonNode.Parse("""[["group:toy.crest"]]""");
            BoldCrest(j, lod2: true);
            PeopleWorld.AddPiece(j, """{ "id": "test.helm.dome", "slot": "HEAD", "layer": 4, "surface": "body", "group": "helm", "parts": [ { "kind": "blob", "place": { "anchor": "head", "off": [-0.02, 0.18, 0] }, "radii": ["R.x+0.10", "R.y+0.25", "R.z+0.22"] } ] }""");
            PeopleWorld.AddPiece(j, """{ "id": "test.helm.dome.rim", "slot": "HEAD", "layer": 4, "surface": "trim", "parts": [ { "kind": "blob", "place": { "anchor": "head", "off": [0, -0.05, 0] }, "radii": ["R.x+0.125", 0.012, "R.z+0.125"] } ] }""");
            j["families"]!["helmet"]!["test.dome"] = JsonNode.Parse("""
                { "weight": "heavy", "baseMaterial": "item", "steps": { "1": ["test.helm.dome"], "2": ["test.helm.dome.rim"], "3": [], "4": [] },
                  "replaces": {}, "variants": [], "signature": [] }
                """);
        });
        var nf = RaceFit.Of(w.Kit, "toy");
        var dome = RaceFit.Survival(w, "toy helmet.test.dome s1", w.WearRace("toy", "standard", new[] { new Outfit("helmet", "test.dome", 1) }), nf);
        var band = RaceFit.Survival(w, "toy helmet.medium s1 (the toy's band)", w.WearRace("toy", "standard", new[] { new Outfit("helmet", "medium", 1) }), nf);
        _out.WriteLine(dome.ToString());
        _out.WriteLine(band.ToString());
        Assert.True(dome.Worst < RaceFit.Survive, $"a helmet over every crest spine kept {dome.Worst:0.000} of the crest's silhouette");
        Assert.True(band.Worst >= RaceFit.Survive, $"the toy's own band covered its crest ({band.Worst:0.000}): the twin shows nothing");
    }

    /// <summary>A bold crest for the LOD rows: a fan of eleven overlapping spines (each radius 0.02 plan units, under the
    /// 0.045 drop radius, and lod2 as a name feature must be), 0.34 wide and 0.31 tall, so the union still reads at 56
    /// tiles (about 6 by 6 px, past the 2x2 opening), which the toy's own spines and blades do not.</summary>
    private static void BoldCrest(JsonObject j, bool lod2)
    {
        var parts = new JsonArray();
        for (var k = 0; k < 11; k++)
        {
            var z = -0.15 + 0.03 * k;
            var part = new JsonObject
            {
                ["kind"] = "loft", ["ctrl"] = new JsonArray(new JsonArray(-0.01, 1.12, z), new JsonArray(-0.03, 1.43, z)),
                ["prof"] = new JsonArray(new JsonArray(0, 0.02, 0.02), new JsonArray(1, 0.02, 0.02)), ["caps"] = new JsonArray("round", "round"), ["rides"] = "head.0",
            };
            if (lod2) part["lod2"] = true;
            parts.Add(part);
        }
        PeopleWorld.PieceJson(j, "toy.crest.spined")["parts"] = parts;
    }

    /// <summary>The LOD rows hold on a toy whose crest reads at 56 tiles: every member part present at LOD1 and LOD2, and
    /// the union's opened area kept at 28 and 56 tiles.</summary>
    [Fact]
    public void TheNameFeatureSurvivesEveryLodOnABoldCrest()
    {
        var w = PeopleWorld.ToyFixture("toy, a bold crest", j => BoldCrest(j, lod2: true));
        var fails = RaceFit.LodPresence(w, "toy", _out).Concat(RaceFit.LodRowsOf(w, "toy", _out)).ToList();
        Print(fails, "toy, a bold crest, the LOD rows");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>
    /// A blade part without lod2: the mesher drops it at LOD2 (its largest radius is under lod2DropRadiusRef), so the
    /// name-feature part is gone there (the toy as authored keeps both blades); and the bold crest without lod2 loses its
    /// area at 56 tiles. The toy's own area rows, which read 0-7 px at 56 tiles, are printed as information.
    /// </summary>
    [Fact]
    public void ABladeWithoutLod2IsGoneAtLod2()
    {
        var kept = RaceFit.LodPresence(Toy, "toy", _out);
        Assert.True(kept.Count == 0, string.Join("\n", kept));
        _out.WriteLine($"the toy as authored, area rows (information): {RaceFit.LodRowsOf(Toy, "toy", _out).Count} over the line");
        var bladeless = PeopleWorld.ToyFixture("toy, a blade without lod2", j =>
            ToyBlock(j)["add"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == "wing.blade.R").Remove("lod2"));
        var gone = RaceFit.LodPresence(bladeless, "toy", _out);
        Print(gone, "fixture, a blade without lod2");
        Assert.Contains(gone, l => l.Contains("toy LOD2: name-feature part wing.blade.R owns no vertex", StringComparison.Ordinal));
        Assert.DoesNotContain(gone, l => l.Contains("LOD1", StringComparison.Ordinal));
        var faded = RaceFit.LodRowsOf(PeopleWorld.ToyFixture("toy, a bold crest without lod2", j => BoldCrest(j, lod2: false)), "toy", _out);
        Print(faded, "fixture, a bold crest without lod2");
        Assert.Contains(faded, l => l.Contains("toy LOD2 at 56 tiles", StringComparison.Ordinal));
    }

    /// <summary>The toy with its worn props put right, as the Solteria's are (spec 3.1.12): the merchant's pack replaced
    /// by a satchel on the left hip (a pack cannot sit between the wings), the farmer's hat by nothing.</summary>
    private static void PropsPutRight(JsonObject j)
    {
        PeopleWorld.AddPiece(j, """{ "id": "test.satchel", "race": "toy", "slot": "BACK", "layer": 4, "surface": "body", "material": "cloth", "parts": [ { "kind": "slab", "place": { "seat": { "part": "torso", "s": 0.10, "dir": [0, 0, -1] }, "standoff": 0.006 }, "half": [0.06, 0.07, 0.03], "bevel": 0.015 } ] }""");
        var fit = ToyBlock(j)["fit"]!.AsObject();
        fit["replace"]!["prop.pack"] = "test.satchel";
        fit["replace"]!["prop.strawhat"] = new JsonArray();
        var asBuilt = fit["asBuilt"]!.AsArray();
        asBuilt.Remove(asBuilt.Single(n => (string?)n == "prop.pack"));
    }

    [Fact]
    public void TheToyWornPropsFit()
    {
        var fails = Props(PeopleWorld.ToyFixture("toy, props put right", PropsPutRight), "toy");
        Print(fails, "toy, the worn props");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>A worn prop that encloses a crown's roots: the farmer's straw hat worn as built (its replace row removed,
    /// as on a Nerrus without its circlet band), its crown over every crest spine where it leaves the skull.</summary>
    [Fact]
    public void AStrawHatOverACrestFails()
    {
        var w = PeopleWorld.ToyFixture("toy, the straw hat as built", j =>
        {
            PropsPutRight(j);
            var fit = ToyBlock(j)["fit"]!.AsObject();
            fit["replace"]!.AsObject().Remove("prop.strawhat");
            fit["asBuilt"]!.AsArray().Add("prop.strawhat");
        });
        var fails = Props(w, "toy");
        Print(fails, "fixture, the straw hat over the crest");
        Assert.Contains(fails, l => l.Contains("worn prop prop.strawhat encloses the root of name feature toy.crest", StringComparison.Ordinal));
    }

    /// <summary>A wing blade driven through a fixture pack: the toy as S1a authored it wears the merchant's pack as built,
    /// and its blades and tails pass through the bag and the bedroll.</summary>
    [Fact]
    public void AWingThroughAPackFails()
    {
        var fails = Props(Toy, "toy");
        Print(fails, "fixture, a wing through a pack");
        Assert.Contains(fails, l => l.Contains("worn prop prop.pack and anatomy/wing.", StringComparison.Ordinal));
    }

    /// <summary>T9 on the toy: its residents (variants 0-3, through the preview) at 0.45 everywhere (the toy is not rich).</summary>
    [Fact]
    public void TheToyResidentIsMuted()
    {
        var fails = Residents(Toy, "toy");
        Print(fails, "toy, T9");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>A rich toy: skin and accent ramps at saturation 0.49 (every index, so every resident's tone is one), green;
    /// the same at 0.51, red (the rich cap is 0.50).</summary>
    [Fact]
    public void ARichRaceIsHeldToFiftyOnItsSkin()
    {
        PeopleWorld Rich(string hex) => PeopleWorld.ToyFixture($"toy, rich at {hex}", j =>
        {
            var tones = ToyBlock(j)["tones"]!.AsObject();
            tones["rich"] = true;
            tones["skin"] = new JsonArray(Enumerable.Repeat(hex, 5).Select(h => (JsonNode)JsonValue.Create(h)!).ToArray());
            tones["accent"] = new JsonArray(Enumerable.Repeat(hex, 3).Select(h => (JsonNode)JsonValue.Create(h)!).ToArray());
        });
        const string at049 = "#A06A52", at051 = "#A0684E";
        _out.WriteLine(FormattableString.Invariant($"{at049} saturation {LookColor.FromHex(at049).ToHsv().S:0.000}; {at051} {LookColor.FromHex(at051).ToHsv().S:0.000}"));
        Assert.InRange(LookColor.FromHex(at049).ToHsv().S, 0.485, 0.495);
        Assert.InRange(LookColor.FromHex(at051).ToHsv().S, 0.505, 0.515);
        var green = Residents(Rich(at049), "toy");
        Print(green, "fixture, a rich race at 0.49");
        Assert.True(green.Count == 0, string.Join("\n", green));
        var red = Residents(Rich(at051), "toy");
        Print(red, "fixture, a rich race at 0.51");
        Assert.Contains(red, l => l.Contains("skin or accent vertices of a rich race above 0.5", StringComparison.Ordinal));
    }

    /// <summary>The 0.50 is the skin's and the accent's alone: a rich toy whose claw (a fixed anatomy colour, never
    /// substituted) is at saturation 0.48 must fail the 0.45 cap.</summary>
    [Fact]
    public void ARichRaceKeepsItsOtherSwatchesQuiet()
    {
        var w = PeopleWorld.ToyFixture("toy, rich, a loud claw", j =>
        {
            var block = ToyBlock(j);
            block["tones"]!["rich"] = true;
            block["palette"]!["claw"]!["hex"] = "#A06C53";
        });
        _out.WriteLine(FormattableString.Invariant($"#A06C53 saturation {LookColor.FromHex("#A06C53").ToHsv().S:0.000}"));
        var fails = Residents(w, "toy");
        Print(fails, "fixture, a rich race with a loud claw");
        Assert.Contains(fails, l => l.Contains("vertices above saturation 0.45", StringComparison.Ordinal));
    }
}
