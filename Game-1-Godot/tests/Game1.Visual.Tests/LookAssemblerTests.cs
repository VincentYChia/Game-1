using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE LOOK ASSEMBLER (PEOPLE_AND_GEAR_BUILD_SPEC 5.3-5.5, D20, D28, D30, D37, D71; T26, T9's assembled half, T18's
/// assembled half; task W2a).
///
/// What these cases pin:
///   * T26, hide groups (HideRulesAreOrderFree): the same present set in any order hides the same pieces and gives one
///     MeshKey; a rule cycle is refused; a robe and a robe hood keep one mantle; a chest hem hides the leggings' hip
///     pieces; the tabard hides the front hems and the four rigid chest-front pieces; a robe's panels hide every shin
///     piece while a tunic, padded, mail or heavy chest hides none;
///   * the key substitution decodes the mesher's own blends (KeysDecodeExactly): on every substituted base vertex the
///     raw solve of the 3x3 key system sums to 1 within 1e-4 and reproduces the meshed colour, region boundaries
///     included, and a substituted vertex is exactly the weighted look colours in its region's band;
///   * T9's assembled half (AssembledVillagerIsMuted): every vertex of every assembled role preset's variants 0-3,
///     after substitution, is at most 0.45 saturated, the bare-footed resident included; a fixture skin tone at 0.50 and
///     a shoe substituted unmuted both turn the same check red;
///   * the rest and the rig (RestCoversTheLook): the assembled ApexY is the largest y of every vertex and a helm lifts it;
///     the rig is built from the base's own rest, so the helm moves no joint;
///   * the masking pair (MaskingIsMeasured): a 0.004 shell masks none of the torso skin it lies over (its depth is under
///     its own facet error plus the margin; only DETAIL limb roots that start inside the base's own torso go, as they
///     must) and a 0.014 shell masks the skin under it; the cached mask is the one served again. Revision 3 (FX-2S): at
///     LOD1 the pair is measured on the torso shell alone (the kit with the trapezius's shellWith removed), because on G
///     a torso shell also shells the trapezius (D110) and that companion's LOD1 facets sag past 0.014;
///   * T18's assembled half (AssemblyIsAPureFunctionOfItsPieces): the same pieces meshed with 1 and with 8 threads and
///     handed in any order assemble to one mesh hash;
///   * the flair mask and the hair tone, the budget notice and the first-person arm subset (SlotCodesMarkTheArmorGlint,
///     OverBudgetIsANoticeNotARefusal, ArmSubsetIsTheShownArms).
///
/// Mutations that turn this file red (section 11): evaluate the hide rules in one pass in list order (T26's orders and
/// the "hidden hider hides nothing" rows); drop the 0.002 margin or the facet error from the threshold (MaskingIsMeasured's
/// 0.004 row); mask on ANY vertex inside instead of all three (MaskingIsMeasured's rim row); skip the shoe's muted
/// transform (AssembledVillagerIsMuted's bare-feet row, then its shipped rows); drop the value band from a substitute
/// (KeysDecodeExactly's band row); concatenate pieces in the order handed in (AssemblyIsAPureFunctionOfItsPieces); build
/// the rig from the assembled rest (RestCoversTheLook); write the slot code on void vertices (SlotCodesMarkTheArmorGlint);
/// let the arm subset mask with every piece of the look, shown or not (ArmSubsetIsTheShownArms).
/// The fixtures inside the cases are permanent: the cyclic rule, the 0.50 tone, the unmuted shoe, the 0.004 shell, the
/// 0.040 torso shell and the ten-vertex budget.
/// </summary>
public class LookAssemblerTests
{
    private readonly ITestOutputHelper _out;

    public LookAssemblerTests(ITestOutputHelper output) => _out = output;

    private static KitCatalog Kit => PeopleShipped.Catalog.Value;
    private static BodyConfig Cfg => PeopleShipped.Config.Value;
    private static LookContext Ctx => PeopleShipped.Context.Value;

    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 4 };

    private static readonly Lazy<LookAssembler> Shipped = new(() => AssemblerFor(Kit));

    private static LookAssembler AssemblerFor(KitCatalog kit, ParallelOptions? par = null)
        => new(kit, Cfg, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted, Ctx.Gear.SlotCodes, par ?? Par);

    // ---- shared meshes (built once per test run; every mesh is a pure function of its key) -------------------------------

    private static readonly ConcurrentDictionary<string, Lazy<BaseMesh>> Bases = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<PieceMesh>> Pieces = new(StringComparer.Ordinal);

    private static BaseMesh BaseOf(string build, string head)
        => Bases.GetOrAdd($"{build}.{head}", _ => new Lazy<BaseMesh>(() => Shipped.Value.MeshBase(PeopleShipped.Kit.Value, build, head))).Value;

    private static PieceMesh PieceOf(string build, string head, LookPiece p, bool muted)
        => Pieces.GetOrAdd($"{build}|{head}|{p.PieceId}@{p.Material}#{p.Param}|{muted}",
                           _ => new Lazy<PieceMesh>(() => Shipped.Value.MeshPiece(PeopleShipped.Builder.Value, build, head, p, muted))).Value;

    private static IReadOnlyList<PieceMesh> MeshesOf(LookRecipe look)
        => look.Pieces.Select(p => PieceOf(look.Build, look.Head, p, look.Muted)).ToArray();

    /// <summary>A player-like look over finished pieces (spec 4.4 identity: the kit's player build, head, tones and
    /// underlayer, unmuted, the mark on).</summary>
    private static LookRecipe PlayerLookOf(IReadOnlyList<LookPiece> pieces, string build = "standard", string head = "round")
        => new()
        {
            KitVersion = Kit.KitVersion, Build = build, Head = head, SkinTone = Kit.Player.Skin, HairTone = Kit.Player.HairTone,
            UnderlayerTint = Kit.Player.Underlayer, Muted = false, ArmSplayDeg = 6f, Pieces = pieces,
            Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = true, DevMarker = false,
            Notices = Array.Empty<string>(),
        };

    /// <summary>Every piece of the named families at the named steps (variant 0 where the family has variants), as GearLook
    /// would list them, finished by the ONE implementation (hide rules, placement, sort).</summary>
    private static IReadOnlyList<LookPiece> Dress(params (string Slot, string Family, int Step)[] items)
    {
        var worn = new List<LookPiece>();
        foreach (var (slot, family, step) in items)
        {
            var f = Kit.Families[slot][family];
            var variant = f.VariantsAt(step).Count == 0 ? -1 : 0;
            worn.AddRange(Kit.PiecesFor(f, step, variant).Select(id => PeopleShipped.Worn(Kit.Pieces[id], f.BaseMaterial == "item" ? "iron" : f.BaseMaterial)));
        }
        return PeopleShipped.Finish(worn, "standard");
    }

    private static JsonObject KitJson()
        => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", KitCatalog.FileName)))!;

    private static double Saturation(Color c)
    {
        var max = Math.Max(c.R, Math.Max(c.G, c.B));
        var min = Math.Min(c.R, Math.Min(c.G, c.B));
        return max <= 0 ? 0 : (max - min) / max;
    }

    // ==================================================================================================================
    // T26: hide groups
    // ==================================================================================================================

    [Fact]
    public void HideRulesAreOrderFree()
    {
        // The same present set in any order hides the same pieces and gives the same look key. Seven deterministic
        // permutations (reversed, rotated, interleaved) of a busy outfit: robe chest step 3 under a robe hood step 3,
        // heavy leggings step 4, light boots step 4, the faction tabard, hair and a beard.
        var candidates = new List<LookPiece>();
        void Add(string slot, string family, int step)
        {
            var f = Kit.Families[slot][family];
            candidates.AddRange(Kit.PiecesFor(f, step, f.VariantsAt(step).Count == 0 ? -1 : 0).Select(id => PeopleShipped.Worn(Kit.Pieces[id])));
        }
        Add("chestplate", "robes", 3);
        Add("helmet", "robes", 3);
        Add("leggings", "heavy", 4);
        Add("boots", "light", 4);
        foreach (var id in new[] { "faction.tabard", "hair.crop", "hair.tail", "beard.short" })
            candidates.Add(PeopleShipped.Worn(Kit.Pieces[id]));
        var reference = PeopleShipped.Finish(candidates, "standard");
        var refKey = PlayerLookOf(reference).MeshKey;
        var n = candidates.Count;
        var orders = new List<IEnumerable<LookPiece>>
        {
            Enumerable.Reverse(candidates),
            candidates.Skip(n / 3).Concat(candidates.Take(n / 3)),
            candidates.Skip(n / 2).Concat(candidates.Take(n / 2)).Reverse(),
            candidates.Where((_, i) => i % 2 == 0).Concat(candidates.Where((_, i) => i % 2 == 1)),
            candidates.Where((_, i) => i % 2 == 1).Concat(candidates.Where((_, i) => i % 2 == 0)),
            candidates.OrderBy(p => p.PieceId, StringComparer.Ordinal),
            candidates.OrderByDescending(p => LookHash.Fnv1a64(p.PieceId)),
        };
        foreach (var order in orders)
        {
            var finished = PeopleShipped.Finish(order.ToArray(), "standard");
            Assert.Equal(reference.Select(p => p.PieceId), finished.Select(p => p.PieceId));
            Assert.Equal(refKey, PlayerLookOf(finished).MeshKey);
        }
        var shown = reference.Select(p => p.PieceId).ToHashSet(StringComparer.Ordinal);

        // A hidden hider hides nothing, in every order: the tabard hides the tunic's front hem, so the hem no longer hides
        // the leggings' fauld, which shows (rules evaluated to a fixed point, never greedily in list order). All six
        // orders of the three pieces.
        var chain = new[] { "faction.tabard", "tunic.hem.F.R", "fauld.R" };
        foreach (var perm in new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } })
        {
            var ids = PeopleShipped.Finish(perm.Select(i => PeopleShipped.Worn(Kit.Pieces[chain[i]])).ToArray(), "standard").Select(p => p.PieceId).ToArray();
            Assert.Equal(new[] { "faction.tabard", "fauld.R" }.OrderBy(x => x, StringComparer.Ordinal), ids.OrderBy(x => x, StringComparer.Ordinal));
        }
        _out.WriteLine($"busy outfit: {n} candidates, {shown.Count} shown; MeshKey {refKey:x16}");

        // A robe and a robe hood keep ONE mantle (the hood's: hood.mantle hides robe.mantle).
        var mantles = reference.Where(p => Kit.Pieces[p.PieceId].Group == "mantle" && !p.PieceId.Contains(".bell", StringComparison.Ordinal)).Select(p => p.PieceId).ToArray();
        Assert.Equal(new[] { "hood.mantle" }, mantles);
        // The robe's panels hide every shin piece: no poleyn, wing, greave flare or boot flare under a robe.
        Assert.DoesNotContain(reference, p => Kit.Pieces[p.PieceId].Group == "shin");
        // The tabard hides the robe's front panels? No: robe panels are group robe.panel, not hem.front; the tabard hides
        // hem.front only. It does hide the leggings' tassets (hem.legs) through the robe's panels.
        Assert.DoesNotContain(reference, p => Kit.Pieces[p.PieceId].Group == "hem.legs");
        // The helm-free hood hides the hair (top and tail) but not the beard.
        Assert.DoesNotContain("hair.crop", shown);
        Assert.DoesNotContain("hair.tail", shown);
        Assert.Contains("beard.short", shown);

        // A chest hem hides the leggings' hip pieces: the tunic's hem over the medium fauld, the mail skirt over the plate
        // tassets, the full plate chest's tassets over the plate tassets.
        foreach (var (chest, step, legs, legStep) in new[] { ("light", 1, "medium", 3), ("mail", 1, "heavy", 3), ("heavy", 4, "heavy", 4), ("padded", 1, "heavy", 1) })
        {
            var look = Dress(("chestplate", chest, step), ("leggings", legs, legStep));
            Assert.DoesNotContain(look, p => Kit.Pieces[p.PieceId].Group == "hem.legs");
            var alone = Dress(("leggings", legs, legStep));
            Assert.Contains(alone, p => Kit.Pieces[p.PieceId].Group == "hem.legs");
        }

        // The tabard hides the front hems and padded.lacing, mail.breast, plate.breast and plate.ridge (D85) ...
        foreach (var (chest, step, hidden) in new[] { ("padded", 3, "padded.lacing"), ("mail", 3, "mail.breast"), ("heavy", 1, "plate.breast"), ("heavy", 1, "plate.ridge") })
        {
            var bare = Dress(("chestplate", chest, step));
            Assert.Contains(bare, p => p.PieceId == hidden);
            var withTabard = PeopleShipped.Finish(bare.Append(PeopleShipped.Worn(Kit.Pieces["faction.tabard"])).ToArray(), "standard");
            Assert.DoesNotContain(withTabard, p => p.PieceId == hidden);
            Assert.DoesNotContain(withTabard, p => Kit.Pieces[p.PieceId].Group == "hem.front");
            Assert.Contains(withTabard, p => p.PieceId == "faction.tabard");
        }

        // ... while a tunic, padded, mail or heavy chest hides no shin piece (heavy leggings and light boots at step 4).
        foreach (var chest in new[] { "light", "padded", "mail", "heavy" })
        {
            var look = Dress(("chestplate", chest, 4), ("leggings", "heavy", 4), ("boots", "light", 4));
            var shin = look.Where(p => Kit.Pieces[p.PieceId].Group == "shin").Select(p => p.PieceId).ToArray();
            Assert.Contains("poleyn.wing.R", shin);
            Assert.Contains("greave.flare.L", shin);
            Assert.Contains("boot.tall.flare.R", shin);
        }
        var robed = Dress(("chestplate", "robes", 1), ("leggings", "heavy", 4), ("boots", "light", 4));
        Assert.DoesNotContain(robed, p => Kit.Pieces[p.PieceId].Group == "shin");

        // A rule cycle is refused (one notice, the rule invalid), and the remaining rules still settle in any order.
        var root = KitJson();
        root["hideRules"]!.AsArray().Add(JsonNode.Parse("""{ "hider": "group:hair.top", "hides": ["group:cap"] }"""));
        var cyclic = KitCatalog.Parse(root.ToJsonString());
        Assert.Contains(cyclic.HideRules, r => r.InvalidReason is { } why && why.Contains("cycle", StringComparison.Ordinal));
        Assert.Contains(cyclic.Notices, x => x.Contains("cycle", StringComparison.Ordinal));
        var capAndHair = new[] { "cap.soft", "hair.crop", "hair.knot" };
        Assert.Equal(cyclic.HiddenAmong(capAndHair).OrderBy(x => x), cyclic.HiddenAmong(capAndHair.Reverse()).OrderBy(x => x));
    }

    // ==================================================================================================================
    // Key substitution (spec 5.5 step 2)
    // ==================================================================================================================

    [Fact]
    public void KeysDecodeExactly()
    {
        var a = Shipped.Value;
        var checkedVerts = 0;
        var boundary = 0;
        var worstSum = 0.0;
        var worstColour = 0.0;
        foreach (var build in PeopleKit.Builds)
            foreach (var lod in new[] { 0, 1 })
            {
                var b = BaseOf(build, "round");
                var arrays = b.Lod(lod);
                var kinds = b.Kinds[lod]!;
                var keys = new[] { "skin", "under", "shoe" }.Select(k => b.Recipe.Palette[k].Srgb).ToArray();
                for (var v = 0; v < arrays.Positions.Length; v++)
                {
                    var kind = (PeopleVertexKind)kinds[v];
                    if (kind is PeopleVertexKind.Other or PeopleVertexKind.Eye) continue;
                    var c = arrays.Colors[v];
                    var (s, u, f) = a.KeyWeights(b, c, raw: true);
                    checkedVerts++;
                    worstSum = Math.Max(worstSum, Math.Abs(s + u + f - 1));
                    Assert.InRange(s, -1e-4, 1 + 1e-4);
                    Assert.InRange(u, -1e-4, 1 + 1e-4);
                    Assert.InRange(f, -1e-4, 1 + 1e-4);
                    var (cs, cu, cf) = a.KeyWeights(b, c, raw: false);
                    var r = cs * keys[0].R + cu * keys[1].R + cf * keys[2].R;
                    var g = cs * keys[0].G + cu * keys[1].G + cf * keys[2].G;
                    var bl = cs * keys[0].B + cu * keys[1].B + cf * keys[2].B;
                    worstColour = Math.Max(worstColour, Math.Max(Math.Abs(r - c.R), Math.Max(Math.Abs(g - c.G), Math.Abs(bl - c.B))));
                    if (new[] { s, u, f }.Count(w => w > 0.02) >= 2) boundary++;
                }
            }
        _out.WriteLine($"decoded {checkedVerts} base vertices, {boundary} on a region boundary; worst |sum-1| {worstSum:E2}, worst colour error {worstColour:E2}");
        Assert.True(worstSum <= 1e-4, $"a decoded vertex's weights sum to 1 +- {worstSum}");
        Assert.True(worstColour <= 1e-4, $"a decoded vertex reproduces its meshed key colour within {worstColour}");
        Assert.True(boundary > 50, $"only {boundary} boundary vertices: the case would not see a boundary decode");

        // A substituted vertex IS the weighted look colours in its region's band (D19): pick one pure-skin head vertex,
        // one pure-underlayer torso vertex and one pure-shoe foot vertex and check them against the palette arithmetic.
        var look = PlayerLookOf(Array.Empty<LookPiece>());
        var bm = BaseOf("standard", "round");
        var assembled = a.Assemble(look, bm, Array.Empty<PieceMesh>(), 0);
        var src = bm.Lod(0);
        Assert.Equal(src.Positions.Length, assembled.Positions.Length);   // nothing masks a bare body
        var bands = PeopleShipped.Palette.Value.ValueBands;
        var leather = PeopleShipped.Palette.Value.Materials["leather"].Hex;
        foreach (var (region, slot, hex, key) in new[]
                 {
                     (PeopleVertexKind.Head, "HEAD", Kit.SkinTones[look.SkinTone], 0), (PeopleVertexKind.Torso, "TORSO", look.UnderlayerTint, 1),
                     (PeopleVertexKind.Foot, "FEET", leather, 2),
                 })
        {
            var v = Enumerable.Range(0, src.Positions.Length).First(i =>
            {
                if ((PeopleVertexKind)bm.Kinds[0]![i] != region) return false;
                var w = a.KeyWeights(bm, src.Colors[i], raw: false);
                return new[] { w.Skin, w.Under, w.Shoe }[key] > 0.9999;
            });
            var want = LookColor.FromHex(hex).ScaleValue(bands[slot]);
            var got = assembled.Colors[v];
            _out.WriteLine($"{region}: vertex {v} -> ({got.R:F4},{got.G:F4},{got.B:F4}) want ({want.R:F4},{want.G:F4},{want.B:F4}) band {bands[slot]}");
            Assert.Equal(want.R, got.R, 4);
            Assert.Equal(want.G, got.G, 4);
            Assert.Equal(want.B, got.B, 4);
            Assert.Equal(src.Colors[v].A, got.A);   // the AO is never touched
        }
        // The eyes keep their colour.
        var eye = Enumerable.Range(0, src.Positions.Length).First(i => (PeopleVertexKind)bm.Kinds[0]![i] == PeopleVertexKind.Eye);
        Assert.Equal(src.Colors[eye], assembled.Colors[eye]);
    }

    // ==================================================================================================================
    // T9's assembled half
    // ==================================================================================================================

    /// <summary>Every role preset's looks for variants 0..3 (the first look seed that lands on each variant), each NPC on a
    /// nation so the emblem roles wear their tabard.</summary>
    private static IReadOnlyList<(string Role, int V, LookRecipe Look)> RoleLooks()
    {
        var npc = Ctx.Npc;
        var table = EmblemTable.Build(new[] { "Korsheim", "Stonereach" }, Array.Empty<string>(), npc);
        var rules = npc.RoleRules;
        var list = new List<(string, int, LookRecipe)>();
        foreach (var (role, preset) in npc.Presets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var settlement = rules.Single(r => r.Source == "settlementRole").Map.FirstOrDefault(kv => kv.Value == role).Key;
            var template = rules.Single(r => r.Source == "templateName").Map.FirstOrDefault(kv => kv.Value == role).Key;
            var seen = new HashSet<int>();
            for (var i = 0; i < 400 && seen.Count < Math.Min(4, preset.Variants); i++)
            {
                var seed = $"{role}:{i}";
                var v = LookHash.Pick(seed + ":v", Math.Max(1, preset.Variants));
                if (!seen.Add(v)) continue;
                var facts = new NpcFacts
                {
                    Id = seed, LookSeed = seed, SettlementRole = settlement, TemplateName = settlement is null ? template : null,
                    Nation = "Korsheim",
                };
                list.Add((role, v, NpcLook.For(facts, Ctx, table, devMarkersOn: false)));
            }
        }
        return list;
    }

    private static (double Max, int Over) WorstSaturation(BodyArrays a)
    {
        var max = 0.0;
        var over = 0;
        foreach (var c in a.Colors)
        {
            var s = Saturation(c);
            max = Math.Max(max, s);
            if (s > 0.45 + 1e-6) over++;
        }
        return (max, over);
    }

    [Fact]
    public void AssembledVillagerIsMuted()
    {
        var a = Shipped.Value;
        var looks = RoleLooks();
        Assert.True(looks.Count >= 20, $"only {looks.Count} role looks");
        LookRecipe? bareResident = null;
        foreach (var (role, v, look) in looks)
        {
            Assert.True(look.Muted);
            var arrays = a.Assemble(look, BaseOf(look.Build, look.Head), MeshesOf(look), 0);
            var (max, over) = WorstSaturation(arrays);
            var bare = !look.Pieces.Any(p => p.EquipSlot == "boots");
            _out.WriteLine($"{role} v{v}: {look.Pieces.Count} pieces{(bare ? ", bare feet" : "")}, {arrays.Positions.Length} vertices, max saturation {max:F3}");
            Assert.True(over == 0, $"{role} v{v}: {over} assembled vertices above saturation 0.45 (max {max:F3})");
            if (role == "resident" && bare) bareResident ??= look;
        }
        Assert.NotNull(bareResident);   // the bare-footed resident is one of the looks just checked, and it passed

        // Fixture: the shoe substituted UNMUTED on that same bare-footed resident. Its pieces are still baked muted; only
        // the look's flag the assembler reads for the shoe is off, so the painted shoe leather (saturation 0.63) is the
        // only thing that changes - and the check must see it.
        var unmutedShoe = new LookRecipe
        {
            KitVersion = bareResident!.KitVersion, Build = bareResident.Build, Head = bareResident.Head, SkinTone = bareResident.SkinTone,
            HairTone = bareResident.HairTone, UnderlayerTint = bareResident.UnderlayerTint, Muted = false, ArmSplayDeg = bareResident.ArmSplayDeg,
            Pieces = bareResident.Pieces, Held = bareResident.Held, Flair = bareResident.Flair, Mark = false, DevMarker = false,
            Notices = Array.Empty<string>(),
        };
        var unmutedPieces = MeshesOf(bareResident).Select(m => new PieceMesh(m.Piece, false, m.MasksUnder, m.FirstPerson, m.Recipe, Cfg,
                                                                              m.Lods, m.Kinds, m.Bands, m.Epsilon)).ToArray();
        var shoeRed = WorstSaturation(a.Assemble(unmutedShoe, BaseOf(bareResident.Build, bareResident.Head), unmutedPieces, 0));
        _out.WriteLine($"fixture, the shoe unmuted: max saturation {shoeRed.Max:F3}, {shoeRed.Over} vertices over 0.45");
        Assert.True(shoeRed.Over > 0, "an unmuted shoe on a bare-footed resident must fail the assembled check");

        // Fixture: a skin tone at saturation 0.50 (#A05050). Tones are identity and never muted (D20), so a tone authored
        // above the cap reaches the villager's vertices - the check must see it.
        var root = KitJson();
        var tones = root["tones"]!["skin"]!.AsArray();
        tones[bareResident.SkinTone] = "#A05050";
        Assert.Equal(0.50, LookColor.FromHex("#A05050").ToHsv().S, 3);
        var loud = AssemblerFor(KitCatalog.Parse(root.ToJsonString()));
        var toneRed = WorstSaturation(loud.Assemble(bareResident, BaseOf(bareResident.Build, bareResident.Head), MeshesOf(bareResident), 0));
        _out.WriteLine($"fixture, a 0.50 skin tone: max saturation {toneRed.Max:F3}, {toneRed.Over} vertices over 0.45");
        Assert.True(toneRed.Over > 0, "a 0.50 skin tone must fail the assembled check");
    }

    // ==================================================================================================================
    // The rest and the rig (spec 5.5 step 6)
    // ==================================================================================================================

    [Fact]
    public void RestCoversTheLook()
    {
        var a = Shipped.Value;
        var bm = BaseOf("standard", "round");
        var helmed = PlayerLookOf(Dress(("helmet", "heavy", 4), ("chestplate", "heavy", 2)));
        var arrays = a.Assemble(helmed, bm, MeshesOf(helmed), 0);
        var maxY = arrays.Positions.Max(p => p.Y);
        Assert.Equal(maxY, arrays.Rest.ApexY);
        var baseApex = bm.Lod(0).Rest.ApexY;
        _out.WriteLine($"assembled ApexY {arrays.Rest.ApexY:F4} tiles over the base's {baseApex:F4}");
        Assert.True(arrays.Rest.ApexY > baseApex + 0.02f, "a great helm with its fin must lift the assembled apex");
        foreach (var p in arrays.Positions)
            Assert.True(arrays.Rest.Bounds.Grow(1e-5f).HasPoint(p), $"vertex {p} outside the assembled bounds");
        Assert.Equal(Cfg.Animation.Death.SupportSamples, arrays.Rest.Support.Length);
        foreach (var s in arrays.Rest.Support) Assert.Contains(s.Pos, arrays.Positions);
        Assert.Equal(0f, arrays.Rest.Rim);
        Assert.Equal(BodyMesher.LayoutVersion, arrays.Version);
        Assert.Equal(arrays.Positions.Length, arrays.Stats.Verts);
        Assert.Equal((arrays.IndicesCcw.Length + arrays.FlameIndicesCcw.Length) / 3, arrays.Stats.Tris);

        // The rig comes from the base's own rest: same rest, same joints, whatever is worn.
        var rig = a.Rig(bm);
        var bare = BodyRig.Build(bm.Recipe, bm.Lod(0).Rest, Cfg);
        Assert.Same(bm.Lod(0).Rest, rig.Rest);
        Assert.Equal(bare.Pivots, rig.Pivots);
        Assert.NotEqual(arrays.Rest.ApexY, rig.Rest.ApexY);
    }

    // ==================================================================================================================
    // The masking pair (spec 5.3, D28)
    // ==================================================================================================================

    [Fact]
    public void MaskingIsMeasured()
    {
        // Two fixture shells on the torso, layer 1, one 0.004 plan units thick (revision 0's underlayer) and one at tMin.
        var root = KitJson();
        foreach (var (id, t) in new[] { ("test.shell.004", 0.004), ("test.shell.014", 0.014) })
            root["pieces"]!.AsArray().Add(JsonNode.Parse($$"""
                { "id": "{{id}}", "slot": "TORSO", "layer": 1, "surface": "body", "parts": [ { "form": "shell", "base": "torso", "t": {{t.ToString(System.Globalization.CultureInfo.InvariantCulture)}} } ] }
                """));
        var kit = KitCatalog.Parse(root.ToJsonString());
        var builder = PeopleShipped.BuilderFor(kit);
        var asm = AssemblerFor(kit);

        // Revision 3 (FX-2S, S7a's flag): on G every torso shell also shells the trapezius (D110's shellWith companion,
        // traps.X with torso). The trapezius is a 0.026-0.021 loft, which the LOD1 lattice (a 0.049 cell) cannot resolve,
        // so the companion's LOD1 facets sag 0.037 tiles off its field, and spec 5.3's eps is the largest sag of ANY
        // triangle of the piece: the 0.014 shell's LOD1 eps is 0.0372 tiles, deeper than the 0.0207 tiles the torso skin
        // lies under it, so it masks nothing at LOD1 (one limb-root triangle). That is the rule as written (one eps per
        // piece: a shell thin against its own facet error never cuts a hole), not a fault in the masker; the torso shell
        // alone sags 0.0147 at LOD1 and masks 332 skin triangles. FX-2S measured what the lost LOD1 torso mask costs T29:
        // nothing measurable (T29's casts at LOD1 over every chest family alone on G, 2,000 rays each: 157 pokes over 33
        // looks with the trapezius companion, whose shells mask no torso skin at LOD1, against 183 without it, whose torso
        // shells do; the first surfaces are the sleeves' arm.X and the torso shells, the torso skin at most 1 per look
        // with the companion and 3 without), so the LOD1 row is stated where the rule can show it, on the torso shell
        // alone, and the shipped LOD1 numbers are printed, not asserted. The 0.004 rows run on both bodies.
        var soloRoot = (JsonObject)root.DeepClone();
        foreach (var part in soloRoot["base"]!["parts"]!.AsArray().OfType<JsonObject>().Where(q => ((string?)q["id"] ?? "").StartsWith("traps.", StringComparison.Ordinal)))
            Assert.True(part.Remove("shellWith"), "the shipped trapezius names no shellWith companion: the LOD1 row would test the shipped shell again");
        var soloKit = KitCatalog.Parse(soloRoot.ToJsonString());
        var soloBuilder = PeopleShipped.BuilderFor(soloKit);
        var soloAsm = AssemblerFor(soloKit);
        var bm = BaseOf("standard", "round");
        var unit = bm.Recipe.Unit;
        var baseField = bm.Field;
        foreach (var lod in new[] { 0, 1 })
        {
            // What a torso shell lies over is the torso's own skin and underlayer: those triangles are "the skin under
            // it". The base's neck, upper arms and thighs are DETAIL at LOD0 (thinner than two cells, W1c flag 3), each
            // emitted whole, so their roots START INSIDE the torso: every corner strictly inside the base's own MASS field.
            // A shell rightly removes those too - they are behind the torso's surface on the bare body already. So the pair
            // is stated on the torso: the 0.004 shell removes no triangle with a torso corner, and nothing at all that is not
            // inside the base's own surface; the 0.014 shell removes the torso's skin.
            var src = bm.Lod(lod);
            bool Torso(int t) => Enumerable.Range(0, 3).All(j => (PeopleVertexKind)bm.Kinds[lod]![src.IndicesCcw[3 * t + j]] == PeopleVertexKind.Torso);
            bool AnyTorso(int t) => Enumerable.Range(0, 3).Any(j => (PeopleVertexKind)bm.Kinds[lod]![src.IndicesCcw[3 * t + j]] == PeopleVertexKind.Torso);
            bool InsideBase(int t) => Enumerable.Range(0, 3).All(j => baseField(src.Positions[src.IndicesCcw[3 * t + j]]) < 0f);
            var surface = new Dictionary<string, int>();
            foreach (var (id, solo) in new[] { ("test.shell.004", false), ("test.shell.014", false), ("test.shell.004", true), ("test.shell.014", true) })
            {
                if (solo && lod == 0) continue;   // the companion is resolved at LOD0: the shipped shell is the row there
                var (a, b) = solo ? (soloAsm, soloBuilder) : (asm, builder);
                var row = (solo ? "alone " : "") + id;
                var piece = new LookPiece(id, "cloth", 1, "TORSO", "body", "chestplate", "");
                var shell = a.MeshPiece(b, "standard", "round", piece, false, new[] { lod });
                Assert.True(shell.MasksUnder, $"{id} is all shell and must be a masker");
                var mask = a.MaskOf(shell, bm, lod);
                var removed = Enumerable.Range(0, src.IndicesCcw.Length / 3).Where(t => (mask[t >> 6] & (1UL << (t & 63))) != 0).ToArray();
                var skin = removed.Count(AnyTorso);
                surface[row] = removed.Count(Torso);
                var roots = removed.Where(t => !AnyTorso(t)).ToArray();
                _out.WriteLine($"LOD{lod} {row}: eps {shell.Epsilon[lod]:F5} tiles (+ margin {LookAssembler.MaskMarginPlan * unit:F5}) -> " +
                               $"{removed.Length} base triangles masked: {skin} touch the torso's skin, {roots.Length} are limb roots inside the torso");
                if (id == "test.shell.004")
                {
                    Assert.Equal(0, skin);
                    Assert.All(removed, t => Assert.True(InsideBase(t), $"the 0.004 shell masked triangle {t}, which is not inside the bare body"));
                }
                // The cached mask is the one served again (spec 5.3: cached with Q under the outer piece's key).
                Assert.Same(mask, a.MaskOf(shell, bm, lod));
                Assert.True(bm.Masks.ContainsKey(PieceBuilder.MaskKey(shell.Recipe.Hash, lod, LookAssembler.MaskVersion)));
            }
            Assert.Equal(0, surface["test.shell.004"]);
            var thick = lod == 0 ? "test.shell.014" : "alone test.shell.014";
            if (lod == 1) Assert.Equal(0, surface["alone test.shell.004"]);
            Assert.True(surface[thick] > 100, $"LOD{lod}: a 0.014 shell ({thick}) masked only {surface[thick]} triangles of the skin under it");
        }
    }

    // ==================================================================================================================
    // T18's assembled half
    // ==================================================================================================================

    [Fact]
    public void AssemblyIsAPureFunctionOfItsPieces()
    {
        var pieces = Dress(("chestplate", "mail", 3), ("leggings", "medium", 2), ("boots", "heavy", 2), ("gauntlets", "light", 2), ("helmet", "medium", 3));
        var look = PlayerLookOf(pieces);
        var hashes = new List<ulong>();
        foreach (var threads in new[] { 1, 8 })
        {
            var par = new ParallelOptions { MaxDegreeOfParallelism = threads };
            var asm = AssemblerFor(Kit, par);
            var kit = new PeopleKit(Kit, Cfg, Env.Rows, par);
            var builder = new PieceBuilder(kit, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted);
            var bm = asm.MeshBase(kit, "standard", "round", new[] { 0 });
            var meshes = look.Pieces.Select(p => asm.MeshPiece(builder, "standard", "round", p, false, new[] { 0 })).ToList();
            var first = asm.Assemble(look, bm, meshes, 0).ComputeHash();
            meshes.Reverse();
            var reversed = asm.Assemble(look, bm, meshes, 0).ComputeHash();   // a second assembly, masks served from the caches
            Assert.Equal(first, reversed);
            hashes.Add(first);
            _out.WriteLine($"threads {threads}: assembled LOD0 hash {first:x16} over {look.Pieces.Count} pieces");
        }
        Assert.Equal(hashes[0], hashes[1]);
    }

    // ==================================================================================================================
    // The flair mask, the budget notice and the first-person arms
    // ==================================================================================================================

    [Fact]
    public void SlotCodesMarkTheArmorGlint()
    {
        var a = Shipped.Value;
        var bm = BaseOf("standard", "round");
        var codes = Ctx.Gear.SlotCodes;
        var seenVoid = false;
        var seenHair = false;
        var seenCodes = new HashSet<byte>();
        // Two looks, because the great helm (the one void piece, its eye slit) hides the beard: the heavy chest under the
        // great helm, and the heavy chest with a beard and an open helm.
        var looks = new[]
        {
            PlayerLookOf(Dress(("chestplate", "heavy", 2), ("helmet", "heavy", 1))),
            PlayerLookOf(PeopleShipped.Finish(Dress(("chestplate", "heavy", 2), ("helmet", "medium", 1))
                                              .Append(PeopleShipped.Worn(Kit.Pieces["beard.short"])).ToArray(), "standard")),
        };
        foreach (var look in looks)
        {
            var meshes = MeshesOf(look);
            var arrays = a.Assemble(look, bm, meshes, 0, out _, out var src);
            for (var o = 0; o < arrays.Positions.Length; o++)
            {
                byte want = 0;
                if (src.Mesh[o] >= 0)
                {
                    var m = meshes[src.Mesh[o]];
                    var kind = (PeopleVertexKind)m.Kinds[0]![src.Vertex[o]];
                    seenVoid |= kind == PeopleVertexKind.Void;
                    seenHair |= kind == PeopleVertexKind.Hair;
                    if (kind == PeopleVertexKind.Hair)
                    {
                        // Spec 5.5 step 2: a hair vertex is the look's hair tone in the HEAD band, its AO kept.
                        var tone = LookColor.FromHex(Kit.HairTones[look.HairTone]).ScaleValue(PeopleShipped.Palette.Value.ValueBands["HEAD"]);
                        var got = arrays.Colors[o];
                        Assert.Equal(tone.R, got.R, 4);
                        Assert.Equal(tone.G, got.G, 4);
                        Assert.Equal(tone.B, got.B, 4);
                        Assert.Equal(m.Lod(0).Colors[src.Vertex[o]].A, got.A);
                    }
                    if (kind is PeopleVertexKind.Body or PeopleVertexKind.Trim or PeopleVertexKind.Hum && codes.TryGetValue(m.Piece.EquipSlot, out var c))
                        want = BodyMesher.Unorm8(c / 8f);
                }
                Assert.Equal(want, arrays.Custom0[o * 4 + 3]);
                seenCodes.Add(arrays.Custom0[o * 4 + 3]);
            }
        }
        Assert.True(seenHair, "the beard is a hair piece: the case must see a hair vertex stay unmarked");
        Assert.True(seenVoid, "the great helm's slit is a void piece: the case must see a void vertex stay unmarked");
        Assert.Contains(BodyMesher.Unorm8(2 / 8f), seenCodes);   // the chest
        Assert.Contains(BodyMesher.Unorm8(1 / 8f), seenCodes);   // the helm
    }

    [Fact]
    public void OverBudgetIsANoticeNotARefusal()
    {
        var root = KitJson();
        root["budgets"]!["lookVerts"] = new JsonArray(10, 10, 10);
        var asm = AssemblerFor(KitCatalog.Parse(root.ToJsonString()));
        var look = PlayerLookOf(Array.Empty<LookPiece>());
        var bm = BaseOf("standard", "round");
        var arrays = asm.Assemble(look, bm, Array.Empty<PieceMesh>(), 0, out var notices);
        var text = $"[people] look {look.MeshKey:x16} LOD0 has {arrays.Positions.Length} vertices, over its budget 10";
        Assert.Equal(new[] { text }, notices);
        Assert.Contains(text, arrays.Stats.Notices);
        Assert.True(arrays.Positions.Length > 10);   // drawn anyway
        asm.Assemble(look, bm, Array.Empty<PieceMesh>(), 0, out var again);
        Assert.Empty(again);                          // once per key
        Shipped.Value.Assemble(look, bm, Array.Empty<PieceMesh>(), 0, out var shipped);
        Assert.Empty(shipped);                        // the shipped budget holds a bare body
    }

    [Fact]
    public void ArmSubsetIsTheShownArms()
    {
        var a = Shipped.Value;
        var bm = BaseOf("standard", "round");
        var order = BodyRules.JointOrder(bm.Recipe);
        var arm = Enumerable.Range(0, order.Count).Where(i => order[i].StartsWith("arm.", StringComparison.Ordinal)).ToHashSet();
        int Dominant(BodyArrays x, int v)
        {
            var best = 0;
            for (var j = 1; j < 4; j++) if (x.Weights[v * 4 + j] > x.Weights[v * 4 + best]) best = j;
            return x.Bones[v * 4 + best];
        }

        var bareLook = PlayerLookOf(Array.Empty<LookPiece>());
        var bareArms = a.ArmSubset(bareLook, bm, Array.Empty<PieceMesh>(), 0);
        var robe = PlayerLookOf(Dress(("chestplate", "robes", 1), ("gauntlets", "light", 1)));
        var meshes = MeshesOf(robe);
        var arms = a.ArmSubset(robe, bm, meshes, 0);
        foreach (var x in new[] { bareArms, arms })
        {
            Assert.True(x.IndicesCcw.Length > 0);
            foreach (var i in x.IndicesCcw) Assert.Contains(Dominant(x, i), arm);
        }
        // The sleeves and gloves are worn (more arm geometry than the bare arms), and no hidden piece is drawn: the
        // torso shell, the panels and the sash are first-person "hide", so the subset equals the assembly of the shown
        // pieces alone with masks among them, cut to the arms.
        Assert.True(arms.Positions.Length > bareArms.Positions.Length, "the sleeves and gloves must be in the arm subset");
        var shown = robe.Pieces.Where(p => Kit.Pieces[p.PieceId].FirstPerson).ToArray();
        Assert.Contains(shown, p => p.PieceId.StartsWith("robe.sleeve", StringComparison.Ordinal));
        Assert.DoesNotContain(shown, p => p.PieceId == "robe.torso");
        var shownLook = PlayerLookOf(shown);
        Assert.Equal(arms.ComputeHash(), a.ArmSubset(shownLook, bm, MeshesOf(shownLook), 0).ComputeHash());

        // Shown-only masks (D37): a torso shell is first-person "hide", so whatever it masked on the arms must come back in
        // the arm subset instead of leaving a hole. Fixture: a 0.040 torso shell (thick enough to enclose the arms' roots
        // at the shoulder) with light gloves. The full look, cut to its arm-weighted triangles with every mask in place,
        // has FEWER base arm triangles than the arm subset, which recomputed its masks among the shown pieces only.
        var root = KitJson();
        root["pieces"]!.AsArray().Add(JsonNode.Parse("""{ "id": "test.shell.040", "slot": "TORSO", "layer": 1, "surface": "body", "parts": [ { "form": "shell", "base": "torso", "t": 0.040 } ] }"""));
        var kit = KitCatalog.Parse(root.ToJsonString());
        var asm = AssemblerFor(kit);
        var builder = PeopleShipped.BuilderFor(kit);
        var gloves = Dress(("gauntlets", "light", 1));
        var thick = PlayerLookOf(PeopleShipped.Finish(gloves.Append(new LookPiece("test.shell.040", "cloth", 1, "TORSO", "body", "chestplate", "")).ToArray(),
                                                      "standard", PeopleShipped.ContextFor(kit)));
        var thickMeshes = thick.Pieces.Select(p => asm.MeshPiece(builder, "standard", "round", p, false, new[] { 0 })).ToArray();
        Assert.False(thickMeshes.Single(m => m.Piece.PieceId == "test.shell.040").FirstPerson);
        int BaseArmTris(BodyArrays x, AssemblySources src)
            => Enumerable.Range(0, x.IndicesCcw.Length / 3).Count(t => Enumerable.Range(0, 3).All(j =>
            {
                var v = x.IndicesCcw[3 * t + j];
                return src.Mesh[v] < 0 && arm.Contains(Dominant(x, v));
            }));
        var full = asm.Assemble(thick, bm, thickMeshes, 0, out _, out var fullSrc);
        var sub = asm.ArmSubset(thick, bm, thickMeshes, 0, out var subSrc);
        var fullArm = BaseArmTris(full, fullSrc);
        var subArm = BaseArmTris(sub, subSrc);
        _out.WriteLine($"arm subset: bare {bareArms.IndicesCcw.Length / 3} tris, robed {arms.IndicesCcw.Length / 3}; under a 0.040 torso shell the " +
                       $"full look keeps {fullArm} base arm triangles, the arm subset {subArm}");
        Assert.True(subArm > fullArm, "the arm subset must recompute its masks among the shown pieces only (D37)");
        Assert.DoesNotContain(subSrc.Mesh, m => m >= 0 && thick.Pieces[m].PieceId == "test.shell.040");
    }
}
