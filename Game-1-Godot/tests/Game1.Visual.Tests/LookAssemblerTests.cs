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

    // ==================================================================================================================
    // Revision 4 (F2d; spec 5.12.1, 5.12.3-5.12.6; D168, D176, D177; review 2 RV4R2-14..16): the people assembly, its
    // channels, the detail levels and the finish at assembly. The cases above are the legacy ones and stay unedited.
    //
    //   * a legacy look (every piece Tier 0) assembles byte-equal to today's arrays, through the plain Assemble, the
    //     people assembly with the legacy-bytes switch, and the people assembly with its channels (LegacyLookIsByteEqual);
    //     a tiered piece with no library is a notice and keeps its meshed bytes (ATieredPieceWithoutALibraryIsANotice);
    //   * PeopleMesh holds the LOD-H and LOD-V slots, keyed by their own variant recipes (LevelsHAndVAreSlotsOfTheMesh);
    //   * ComputePeopleHash is typed on a fixture look at LOD0 and LOD-H and equal across 1 and 8 threads
    //     (PeopleHashIsTypedAndThreadFree);
    //   * T101's assembled half: the look's INK table fits its cap, the steps print, and every vertex's index names the
    //     record that draws what its piece asked for (EveryRegionIndexNamesItsRecord);
    //   * D177: exposure is the look's - another exposure rewrites CUSTOM2.z and re-charts nothing
    //     (ExposureRewritesZAndRechartsNothing);
    //   * T98's assembled convexity: LOD-H and LOD0 agree within a byte at coincident points (ConvexityAgreesAcrossLevels);
    //     its scale is plan-space curvature, one byte per plan-space sphere on every race's Unit, a 0.016 plan sphere a
    //     full byte (ConvexitySaturatesInPlanSpaceOnEveryRace);
    //   * the surface families: every base body of every race maps every vertex (BaseFamiliesAreTotal); with the library
    //     (gated, F2a's loader) every worn piece and every assembled vertex (WornFamiliesAreTotal);
    //   * the finish rewrite typed for every shading class x tier, and its LOD1 tail bake (gated: FinishRow is F2a's;
    //     FinishIsTypedForEveryClassAndTier).
    // Mutations (scratchpad/w13/appendixA/F2d.md): drop the Tier > 0 guard of the rewrite; ignore the legacy-bytes
    // switch; leave the field index un-remapped into the look's table; drop a side array from ComputePeopleHash; scale
    // the convexity step by the level's cell; divide the convexity's tiles^-1 measure by the Unit instead of multiplying.
    // ==================================================================================================================

    /// <summary>A detail library with every required member and nothing in it (the LookContextTests fixture): enough
    /// for a legacy look, whose untiered pieces never read a row, and for the region cap (16 by default, F2d's; FW1's
    /// table cases ask for their own).</summary>
    private static GearDetailsConfig EmptyLibrary(int regionCap = 16) => new()
    {
        DetailVersion = 1,
        Depths = new DepthThresholds(2.0, 1.5, 3.0, 6.0, 0.032),
        Tiers = new Dictionary<string, TierRow>(StringComparer.Ordinal),
        Finish = new Dictionary<string, FinishClassRow>(StringComparer.Ordinal),
        InkRoles = new InkRoleTable(new Dictionary<string, double>(StringComparer.Ordinal), "tiers.edgeHighlight", 0.45, []),
        ByMaterial = new Dictionary<string, string>(StringComparer.Ordinal),
        Surfaces = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal),
        Patterns = new Dictionary<string, PatternRow>(StringComparer.Ordinal),
        Motifs = GearGrammar.Motifs,
        Modules = new Dictionary<string, ModuleRow>(StringComparer.Ordinal),
        TrimKits = new Dictionary<string, TrimKit>(StringComparer.Ordinal),
        KeepOuts = new KeepOutRows([], 0.010),
        Levels = new DetailLevels(6, 2, 4, 8, 7, 0.5),
        Budgets = new DetailBudgets(2, regionCap),
        Idioms = new Dictionary<string, IdiomRow>(StringComparer.Ordinal),
        TagDetails = [],
        HeldBudgets = null,
        Notices = [],
    };

    private static LookAssembler PeopleAssembler(GearDetailsConfig? details, ParallelOptions? par = null)
        => new(Kit, Cfg, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted, Ctx.Gear.SlotCodes, par ?? Par) { Details = details };

    /// <summary>
    /// The LOD-H variant of a piece-mode recipe as F2c's level overloads make it (spec 5.12.1): the same parts, bones and
    /// lattice origins, the first cell halved, its own id segment <c>.h</c> and so its own hash. F2c's makers also set
    /// <c>PieceLevels</c> 1 and the blob/slab caps; neither changes what LOD0 of this recipe meshes, which is all
    /// <see cref="LookAssembler.MeshLevel"/> meshes, so this fixture stands for them without their code.
    /// </summary>
    private static BodyRecipe HVariant(BodyRecipe r)
    {
        Assert.NotNull(r.PieceCells);
        r.EnemyId += ".h";
        r.PieceCells = [r.PieceCells![0] / 2f, r.PieceCells[1], r.PieceCells[2]];
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>A fresh base and pieces (never the shared cache: the detail inputs and levels are set once per mesh),
    /// on the standard build's long head (piece mode, so the base itself has a lattice cell to halve), LOD0 only, plus
    /// LOD-H when asked.</summary>
    private static (BaseMesh Base, PieceMesh[] Pieces) FreshMeshes(LookAssembler asm, LookRecipe look, bool levelH)
    {
        var bm = asm.MeshBase(PeopleShipped.Kit.Value, look.Build, look.Head, new[] { 0 });
        var pieces = look.Pieces.Select(p => asm.MeshPiece(PeopleShipped.Builder.Value, look.Build, look.Head, p, look.Muted, new[] { 0 })).ToArray();
        if (levelH)
        {
            asm.MeshLevel(bm, "h", HVariant(PeopleShipped.Kit.Value.BaseRecipe(look.Build, look.Head)));
            foreach (var pm in pieces)
                asm.MeshLevel(pm, "h", HVariant(PeopleShipped.Builder.Value.Build(KitCatalog.Planoman, look.Build, look.Head, pm.Piece, look.Muted).Recipe));
        }
        return (bm, pieces);
    }

    /// <summary>
    /// JF (spec 5.12.3's "one repeat count per (asset, part)"): every part of a look is charted at ONE scale at every
    /// channel level - LOD-H's wrap (the u of one turn) equals LOD0's for every part both levels mesh - so a field pattern
    /// does not jump at the 6-tile swap and an INK record lands at the same place at both. Measured per level from each
    /// level's own mesh they differed (8% on a capped tube, JF's details sheet). Mutation (records): LOD-H charted from
    /// its own trace turns this red.
    /// </summary>
    [Fact]
    public void OneChartScalePerPartAtEveryLevel()
    {
        var look = RobeLook();
        var asm = PeopleAssembler(EmptyLibrary());
        var (bm, pieces) = FreshMeshes(asm, look, levelH: true);
        var compared = 0;
        foreach (var mesh in pieces.Cast<PeopleMesh>().Prepend(bm))
        {
            var c0 = asm.ChartOf(mesh, "0");
            var ch = asm.ChartOf(mesh, "h");
            var t0 = mesh.TopologyOf("0")!;
            var th = mesh.TopologyOf("h")!;
            var wrap0 = new Dictionary<int, float>();
            for (var v = 0; v < t0.VertexPart.Length; v++) wrap0.TryAdd(t0.VertexPart[v], c0.WrapU[v]);
            var seen = new HashSet<int>();
            for (var v = 0; v < th.VertexPart.Length; v++)
            {
                var p = th.VertexPart[v];
                if (!wrap0.TryGetValue(p, out var w0) || !seen.Add(p)) continue;
                Assert.True(w0 == ch.WrapU[v], $"{mesh.Recipe.EnemyId} part {mesh.Recipe.Parts[p].Id}: LOD0 wraps u at {w0}, LOD-H at {ch.WrapU[v]}");
                compared++;
            }
        }
        Assert.True(compared > 10, $"only {compared} parts compared");
    }

    private static LookRecipe RobeLook() => PlayerLookOf(Dress(("chestplate", "robes", 1), ("gauntlets", "light", 1)), "standard", "long");

    [Fact]
    public void LegacyLookIsByteEqual()
    {
        // Review 2: a legacy look (every piece Tier 0) assembles byte-equal to today's arrays, so the [peoplehash] lines
        // stay byte-equal through JF. Three looks over the shared meshes: the bare body, a robe with gloves, and a heavy
        // outfit with a helm, mail and boots. The library is present (a legacy piece must not read it).
        var bare = PlayerLookOf(Array.Empty<LookPiece>());
        var robe = PlayerLookOf(Dress(("chestplate", "robes", 1), ("gauntlets", "light", 1)));
        var heavy = PlayerLookOf(Dress(("chestplate", "heavy", 4), ("helmet", "heavy", 4), ("leggings", "heavy", 4), ("boots", "heavy", 4)));
        var asm = PeopleAssembler(EmptyLibrary());
        var bm = BaseOf("standard", "round");
        foreach (var look in new[] { bare, robe, heavy })
        {
            Assert.All(look.Pieces, p => Assert.Equal(0, p.Tier));
            var meshes = MeshesOf(look);
            for (var lod = 0; lod <= 2; lod++)
            {
                var today = Shipped.Value.Assemble(look, bm, meshes, lod, out _, out var todaySrc);
                var legacy = asm.AssemblePeople(look, bm, meshes, lod.ToString(System.Globalization.CultureInfo.InvariantCulture), out _,
                                                new PeopleAssemblyOptions { LegacyBytes = true });
                Assert.Equal(today.ComputeHash(), legacy.Core.ComputeHash());
                Assert.Empty(legacy.Custom2);
                Assert.Empty(legacy.Regions);

                var people = asm.AssemblePeople(look, bm, meshes, lod.ToString(System.Globalization.CultureInfo.InvariantCulture), out _);
                if (lod > 0)
                {
                    // LOD1 and LOD2 carry no channels, and no legacy piece takes a tail bake: today's bytes.
                    Assert.Equal(today.ComputeHash(), people.Core.ComputeHash());
                    Assert.Empty(people.Custom2);
                    continue;
                }
                // LOD0 with its channels: every assembled vertex keeps today's bytes; the theta-seam split only APPENDS
                // copies (and re-points the indices that cross the seam), so the first vertices are today's, in order.
                var n = today.Positions.Length;
                Assert.True(people.Core.Positions.Length >= n);
                Assert.Equal(today.IndicesCcw.Length, people.Core.IndicesCcw.Length);
                Assert.True(people.Core.Positions.AsSpan(0, n).SequenceEqual(today.Positions));
                Assert.True(people.Core.Colors.AsSpan(0, n).SequenceEqual(today.Colors));
                Assert.True(people.Core.Custom0.AsSpan(0, 4 * n).SequenceEqual(today.Custom0));
                Assert.True(people.Core.Custom1.AsSpan(0, 4 * n).SequenceEqual(today.Custom1));
                Assert.True(people.Core.Weights.AsSpan(0, 4 * n).SequenceEqual(today.Weights));
                Assert.Equal(people.Core.Positions.Length * 8, people.Custom2.Length);     // RGBA_HALF on LOD0
                Assert.Equal(people.Core.Positions.Length * 4, people.Custom3.Length);
                Assert.Empty(people.Uv);                                                    // no bind channels on LOD0
                Assert.Equal("0", people.Level);
                // Every legacy vertex packs an untiered byte (bit 6 clear): no tier-driven polish the legacy path never had.
                for (var o = 0; o < people.Core.Positions.Length; o++)
                    Assert.Equal(0, SurfaceChart.UnpackSubClassTier(people.Custom3[o * 4 + 1]).Tier);
                _out.WriteLine($"legacy {look.MeshKey:x16}: {n} vertices today, {people.Core.Positions.Length} with the seam copies");
            }
        }
    }

    [Fact]
    public void ATieredPieceWithoutALibraryIsANotice()
    {
        // A tiered piece reads its finish from the library; an assembler with none writes nothing and says so, once,
        // naming the piece: a finish is never guessed (D21). The piece's tier is in the look's canonical text, so the
        // look keys apart from its untiered twin, while its bytes are the twin's.
        var plain = Dress(("gauntlets", "light", 1));
        var tiered = plain.Select(p => p with { Tier = 3, Stratum = "rigid" }).ToArray();
        var asm = PeopleAssembler(null);
        var bm = BaseOf("standard", "round");
        var plainLook = PlayerLookOf(plain);
        var tieredLook = PlayerLookOf(tiered);
        Assert.NotEqual(plainLook.MeshKey, tieredLook.MeshKey);
        Assert.Contains("#t3:rigid:0", tieredLook.MeshText(), StringComparison.Ordinal);
        Assert.DoesNotContain("#t", plainLook.MeshText().Split("|pieces=")[1], StringComparison.Ordinal);
        var plainMeshes = MeshesOf(plainLook);
        var tieredMeshes = tiered.Select(p => asm.MeshPiece(PeopleShipped.Builder.Value, "standard", "round", p, false, new[] { 0 })).ToArray();
        var a = asm.Assemble(plainLook, bm, plainMeshes, 0, out _);
        var b = asm.Assemble(tieredLook, bm, tieredMeshes, 0, out var notices);
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
        Assert.Contains(notices, n => n.Contains("no gear-details library", StringComparison.Ordinal) && n.Contains(tiered[0].PieceId, StringComparison.Ordinal));
        Assert.Null(asm.FinishBytesOf(plain[0]));
        Assert.Null(asm.FinishBytesOf(tiered[0]));
    }

    [Fact]
    public void LevelsHAndVAreSlotsOfTheMesh()
    {
        var asm = PeopleAssembler(EmptyLibrary());
        var look = RobeLook();
        var (bm, pieces) = FreshMeshes(asm, look, levelH: true);
        // Review 2: PeopleMesh.Lod accepts h and v. "0" is LOD0 itself; "h" is the LOD-H slot, meshed from its own variant
        // (another hash, so its masks never alias LOD0's) on the same lattice at half the cell: about 2.5-4x the vertices.
        Assert.Same(bm.Lod(0), bm.Lod("0"));
        var h = bm.Lod("h");
        var ratio = h.Positions.Length / (double)bm.Lod(0).Positions.Length;
        _out.WriteLine($"base LOD0 {bm.Lod(0).Positions.Length} verts, LOD-H {h.Positions.Length} ({ratio:0.00}x)");
        Assert.InRange(ratio, 2.0, 5.0);
        Assert.NotEqual(bm.Recipe.Hash, bm.LevelOf("h")!.Recipe.Hash);
        Assert.EndsWith(".h", bm.LevelOf("h")!.Recipe.EnemyId, StringComparison.Ordinal);
        Assert.Null(bm.LevelOf("v"));
        var v = Assert.Throws<ArgumentException>(() => bm.Lod("v"));
        Assert.Contains("level-v", v.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => bm.Lod("x"));
        Assert.Throws<InvalidOperationException>(() => asm.MeshLevel(bm, "h", HVariant(PeopleShipped.Kit.Value.BaseRecipe("standard", "long"))));
        Assert.Throws<ArgumentException>(() => asm.MeshLevel(bm, "0", bm.Recipe));

        // The people assembly at LOD-H: RGBA_FLOAT CUSTOM2, the bind channels, more vertices than LOD0's.
        var at0 = asm.AssemblePeople(look, bm, pieces, "0", out _);
        var atH = asm.AssemblePeople(look, bm, pieces, "h", out _);
        Assert.Equal("h", atH.Level);
        Assert.Equal(atH.Core.Positions.Length * 16, atH.Custom2.Length);
        Assert.Equal(atH.Core.Positions.Length * 2, atH.Uv.Length);
        Assert.Equal(atH.Core.Positions.Length * 4, atH.Tangent.Length);
        Assert.True(atH.Core.Positions.Length > 2 * at0.Core.Positions.Length);
        // The head and hands are blobs: their vertices carry a bind normal, the loft vertices zero.
        Assert.Contains(Enumerable.Range(0, atH.Core.Positions.Length), o => atH.Uv2[o * 2 + 1] != 0f);
        Assert.Contains(Enumerable.Range(0, atH.Core.Positions.Length), o => atH.Uv2[o * 2 + 1] == 0f);
        // Today's integer Assemble keeps its three LODs only.
        Assert.Throws<ArgumentException>(() => asm.Assemble(look, bm, pieces, 3, out _));
    }

    /// <summary>The fixture look's ComputePeopleHash at LOD0 and LOD-H, typed from a separate process's run (F2d,
    /// 2026-10-13; retyped by F2d's fix pass when the convexity byte moved to plan-space curvature, which changes
    /// CUSTOM3.b and nothing else; retyped again by JF, 2026-10-14, when the axis trace measured from whole-section bins
    /// and every channel level took LOD0's scale per part: u and v move with the part's corrected length and
    /// circumference, and the seam split's copied vertices with them, since the LOD0 split reads u back at half
    /// precision against half the wrap; the legacy Assemble core, and so every [peoplehash] line, does not move):
    /// equal there, here, and on 1 and 8 threads. Retyped by FW1 (2026-10-15) from its sandbox's suite run: the hash covers
    /// the packed INK table as the shader receives it, which is MaxRecords x 12 floats, and the table grew from 16 records
    /// to 64 (review-2 note N16), so 576 more zero floats are hashed; no vertex byte of this look moved (its pieces are
    /// untiered and it wants no records). Retyped by FW5w (2026-10-31) from its sandbox's suite run for the same reason:
    /// the table grew from 64 records to 252 (review-2 note N19), so 2,256 more zero floats are hashed; no vertex byte of
    /// this look moved. Retyped by F8 (2026-11-15, requests AR2b-1 and FW5-3) from its sandbox's suite run: the seam split
    /// now MOVES a vertex every corner of which crosses the seam instead of copying it into an orphan, so this look's split
    /// carries fewer vertices and those moved vertices' u one wrap higher; every drawn triangle reads the same u as before.
    /// The pair is the one FW5w-fix measured for the same move on the Foundation tree (request FW5-3 item 2).</summary>
    private const ulong PeopleHashLod0 = 0x4337064ECE51EA84UL;
    private const ulong PeopleHashLodH = 0xBE8B72A88BB6C10CUL;

    [Fact]
    public void PeopleHashIsTypedAndThreadFree()
    {
        var look = RobeLook();
        var hashes = new List<(ulong L0, ulong H)>();
        foreach (var threads in new[] { 1, 8 })
        {
            var asm = PeopleAssembler(EmptyLibrary(), new ParallelOptions { MaxDegreeOfParallelism = threads });
            var (bm, pieces) = FreshMeshes(asm, look, levelH: true);
            var a0 = asm.AssemblePeople(look, bm, pieces, "0", out _);
            var ah = asm.AssemblePeople(look, bm, pieces, "h", out _);
            // A second assembly (the charts cached with the meshes) is the same carrier.
            Assert.Equal(a0.ComputePeopleHash(), asm.AssemblePeople(look, bm, pieces, "0", out _).ComputePeopleHash());
            hashes.Add((a0.ComputePeopleHash(), ah.ComputePeopleHash()));
            _out.WriteLine($"threads {threads}: people hash LOD0 0x{a0.ComputePeopleHash():X16} LOD-H 0x{ah.ComputePeopleHash():X16}; core 0x{a0.Core.ComputeHash():X16}");

            // The hash covers every side array: one byte of any of them moves it, and it is never the core's hash.
            Assert.NotEqual(a0.Core.ComputeHash(), a0.ComputePeopleHash());
            var c3 = (byte[])a0.Custom3.Clone();
            c3[^1] ^= 1;
            Assert.NotEqual(a0.ComputePeopleHash(), new PeopleArrays { Core = a0.Core, Custom2 = a0.Custom2, Custom3 = c3, Uv = a0.Uv, Uv2 = a0.Uv2, Tangent = a0.Tangent, Regions = a0.Regions, Level = a0.Level }.ComputePeopleHash());
            var tan = (float[])ah.Tangent.Clone();
            tan[0] = -tan[0];
            Assert.NotEqual(ah.ComputePeopleHash(), new PeopleArrays { Core = ah.Core, Custom2 = ah.Custom2, Custom3 = ah.Custom3, Uv = ah.Uv, Uv2 = ah.Uv2, Tangent = tan, Regions = ah.Regions, Level = ah.Level }.ComputePeopleHash());
            Assert.NotEqual(ah.ComputePeopleHash(), new PeopleArrays { Core = ah.Core, Custom2 = ah.Custom2, Custom3 = ah.Custom3, Uv = ah.Uv, Uv2 = ah.Uv2, Tangent = ah.Tangent, Regions = ah.Regions, Level = "v" }.ComputePeopleHash());
        }
        Assert.Equal(hashes[0], hashes[1]);
        Assert.Equal(PeopleHashLod0, hashes[0].L0);
        Assert.Equal(PeopleHashLodH, hashes[0].H);
    }

    [Fact]
    public void EveryRegionIndexNamesItsRecord()
    {
        // T101's assembled half: the base and the robe's torso each want ten records (a mail field over everything, and
        // ornament fields, bands and borders in several motifs), twenty in all: over the look's 16, so the ornament steps
        // down field to band to border, each step printed, and every vertex's index is re-pointed into the look's table
        // so it still names the record that draws what its own piece asked for.
        var asm = PeopleAssembler(EmptyLibrary());
        var look = PlayerLookOf(Dress(("chestplate", "robes", 1)), "standard", "long");
        var (bm, pieces) = FreshMeshes(asm, look, levelH: false);
        // Each mesh's ornament sits on its own v bounds (shift), so no record of one is an exact duplicate of the other's
        // and the look really wants twenty records.
        List<InkRegion> Wants(string surface, float shift)
        {
            var list = new List<InkRegion> { new(0f, 100f, 0f, 100f, "field", surface, "ink.dark", 0.02f, 0.45f, 0f) };
            string[] motifs = ["diaper", "foliate", "damask", "rope", "pearl", "meander", "interlace", "runningScroll", "rope"];
            for (var i = 0; i < motifs.Length; i++)
            {
                var kind = i < 3 ? "field" : i < 6 ? "band" : "border";
                list.Add(new InkRegion(0f, 100f, 0.04f * i + shift, 0.04f * i + 0.12f + shift, kind, motifs[i], "ink.mid", 0.025f, 0.4f, kind == "border" ? 0.012f : 0f));
            }
            return list;
        }
        var baseWants = Wants("leather.grain", 0f);
        var torso = pieces.First(p => p.Piece.PieceId == "robe.torso");
        var torsoWants = Wants("cloth.plain", 0.01f);
        bm.SetDetailInputs("0", [], baseWants);
        torso.SetDetailInputs("0", [], torsoWants);
        Assert.Equal(20, baseWants.Concat(torsoWants).Distinct().Count());
        var arr = asm.AssemblePeople(look, bm, pieces, "0", out var notices);
        Assert.InRange(arr.Regions.Count, 1, InkRegions.MaxRecords);
        Assert.Contains(notices, n => n.StartsWith("[details] degraded ", StringComparison.Ordinal));
        Assert.DoesNotContain(notices, n => n.Contains("(T52)", StringComparison.Ordinal));
        // After the chart was built, the inputs are frozen: a late set is refused, never silently ignored.
        Assert.Throws<InvalidOperationException>(() => bm.SetDetailInputs("0", [], baseWants));

        var asmSources = asm.Assemble(look, bm, pieces, 0, out _, out var src);
        var n0 = asmSources.Positions.Length;
        int fieldHits = 0, borderHits = 0;
        for (var o = 0; o < n0; o++)
        {
            var mesh = src.Mesh[o] < 0 ? (PeopleMesh)bm : pieces[src.Mesh[o]];
            var wants = mesh == bm ? baseWants : mesh == torso ? torsoWants : null;
            var chart = asm.ChartOf(mesh, "0");
            var localField = chart.Custom3[src.Vertex[o] * 4];
            var localBorder = SurfaceChart.ReadC2(chart.Custom2, chart.Precision, src.Vertex[o], 3);
            var field = arr.Custom3[o * 4];
            var border = SurfaceChart.ReadC2(arr.Custom2, SurfaceChart.ChannelPrecision.Half, o, 3);
            Assert.True(field == InkRegions.NoRegionByte || field < arr.Regions.Count, $"vertex {o}: field index {field}");
            Assert.True(border == InkRegions.NoRegionFloat || (border >= 0 && border < arr.Regions.Count && border == Math.Floor(border)), $"vertex {o}: border index {border}");
            if (wants is null)
            {
                Assert.Equal(InkRegions.NoRegionByte, field);
                Assert.Equal(InkRegions.NoRegionFloat, border);
                continue;
            }
            if (localField != InkRegions.NoRegionByte)
            {
                Assert.NotEqual(InkRegions.NoRegionByte, field);
                Assert.Equal(wants[localField].PatternOrMotif, arr.Regions[field].PatternOrMotif);
                fieldHits++;
            }
            if (localBorder >= 0)
            {
                Assert.True(border >= 0);
                Assert.Equal(wants[(int)localBorder].PatternOrMotif, arr.Regions[(int)border].PatternOrMotif);
                borderHits++;
            }
        }
        Assert.True(fieldHits > 0 && borderHits > 0, $"the fixture must reach both kinds ({fieldHits}/{borderHits})");
        // The packed table is the shader's: MaxRecords records (64 since FW1, N16), unused ones zero.
        Assert.Equal(InkRegions.MaxRecords * InkRegions.FloatsPerRecord, InkRegions.Pack(arr.Regions).Length);
    }

    /// <summary>
    /// FW1 (review-2 note N16, RV4R2-50; T101's look half): a head-to-toe figure's surfaces are ONE full-chart record per
    /// drawing and are never dropped. Every mesh of a heavy T4 figure (base and pieces) wants the full-chart record of one
    /// of four drawings (mail, quilting, leather, planished plate: what each layer IS), and the base also wants six
    /// ornament borders of six distinct drawings, so the look wants 4 + 6 records against a cap of 8. The table keeps the
    /// four surfaces first; every charted vertex of every mesh carries its own mesh's surface; the two ornament records
    /// past the cap are said (one notice each, besides T52's over line) and their vertices carry the MISS index (drawn in
    /// the marked colour, D21), never "no record". Mutation (FW1's records): JF's Remap (a record past the cap pointing at
    /// no record) turns the miss half red.
    /// </summary>
    [Fact]
    public void SurfacesAreOneRecordPerDrawingAndAnOverCapRecordIsAMiss()
    {
        const int cap = 8;
        var asm = PeopleAssembler(EmptyLibrary(cap));
        var look = PlayerLookOf(Dress(("helmet", "heavy", 4), ("chestplate", "heavy", 4), ("gauntlets", "heavy", 4), ("leggings", "heavy", 4), ("boots", "heavy", 4)));
        var (bm, pieces) = FreshMeshes(asm, look, levelH: false);
        var meshes = pieces.Cast<PeopleMesh>().Prepend(bm).ToList();
        InkRegion[] drawings =
        [
            InkRegions.FieldEverywhere("mail.riveted", "ink.dark", 0.020f, 0.45f), InkRegions.FieldEverywhere("quilt.diamond", "ink.dark", 0.060f, 0.25f),
            InkRegions.FieldEverywhere("leather.grain", "ink.dark", 0.012f, 0.10f), InkRegions.FieldEverywhere("metal.planished", "ink.dark", 0.030f, 0.12f),
        ];
        string[] motifs = ["pearl", "rope", "meander", "interlace", "line", "doubleLine"];
        var borders = motifs.Select((m, i) => new InkRegion(0f, 100f, 0.06f * i, 0.06f * i + 0.05f, "border", m, "ink.mid", 0.025f, 0.4f, 0.012f)).ToList();
        for (var m = 0; m < meshes.Count; m++)
            meshes[m].SetDetailInputs("0", [], m == 0 ? borders.Prepend(drawings[0]).ToList() : [drawings[m % 4]]);
        _out.WriteLine($"{meshes.Count} meshes (the base and {pieces.Length} pieces)");
        Assert.True(meshes.Count >= 8, $"a heavy head-to-toe figure has only {meshes.Count} meshes");

        var arr = asm.AssemblePeople(look, bm, pieces, "0", out var notices);
        foreach (var n in notices.Where(n => n.StartsWith("[details]", StringComparison.Ordinal))) _out.WriteLine(n);
        Assert.Equal(cap, arr.Regions.Count);
        Assert.Equal(drawings, arr.Regions.Take(4));
        Assert.Contains(notices, n => n.Contains("over its cap 8 (T52)", StringComparison.Ordinal));
        Assert.Equal(2, notices.Count(n => n.Contains("its vertices draw the miss", StringComparison.Ordinal)));

        var core = asm.Assemble(look, bm, pieces, 0, out _, out var src);
        var surfaced = new int[meshes.Count];
        int misses = 0, kept = 0;
        for (var o = 0; o < core.Positions.Length; o++)
        {
            var m = src.Mesh[o] + 1;
            var chart = asm.ChartOf(meshes[m], "0");
            var field = arr.Custom3[o * 4];
            var border = SurfaceChart.ReadC2(arr.Custom2, SurfaceChart.ChannelPrecision.Half, o, 3);
            if (chart.Custom3[src.Vertex[o] * 4] != InkRegions.NoRegionByte)
            {
                Assert.True(field < cap, $"vertex {o} of mesh {m}: field index {field}");
                Assert.Equal(drawings[m == 0 ? 0 : m % 4], arr.Regions[field]);
                surfaced[m]++;
            }
            var localBorder = SurfaceChart.ReadC2(chart.Custom2, chart.Precision, src.Vertex[o], 3);
            if (m != 0 || localBorder < 0) continue;
            // The base's border records sit in the table after the surface, in wanted order: index 4 + i for border i.
            var want = 4 + (int)localBorder - 1;
            if (want >= cap) { Assert.Equal(InkRegions.MissFloat, border); misses++; }
            else { Assert.Equal(want, (int)border); kept++; }
        }
        Assert.All(Enumerable.Range(0, meshes.Count), m => Assert.True(surfaced[m] > 0, $"mesh {m} carries no surface on any vertex"));
        _out.WriteLine($"border vertices kept {kept}, drawn as the miss {misses}");
        Assert.True(kept > 0 && misses > 0, $"the fixture must reach a kept and an over-cap border ({kept}/{misses})");
    }

    [Fact]
    public void ExposureRewritesZAndRechartsNothing()
    {
        // D177: which edges are exposed depends on the other slots (a gauntlet's cuff covers a sleeve's hem), so it is the
        // look's, resolved at assembly: another exposure rewrites CUSTOM2.z only - the chart cached with the piece is the
        // same object, and the core bytes do not move (T99: a helmet swap builds no chest-shell piece).
        var asm = PeopleAssembler(EmptyLibrary());
        var look = PlayerLookOf(Dress(("chestplate", "robes", 1)), "standard", "long");
        var (bm, pieces) = FreshMeshes(asm, look, levelH: false);
        var torso = pieces.First(p => p.Piece.PieceId == "robe.torso");
        var pos = torso.Lod(0).Positions;
        var minY = pos.Min(p => p.Y);
        var maxY = pos.Max(p => p.Y);
        var hemY = minY + 0.25f * (maxY - minY);
        // A hem line round the robe's skirt (front, side, back), as the publisher would hand it in the piece's frame.
        var cx = pos.Average(p => p.X);
        var cz = pos.Average(p => p.Z);
        var ring = Enumerable.Range(0, 17).Select(i =>
        {
            var a = i * Math.PI / 8;
            return new Vector3(cx + 0.4f * (float)Math.Cos(a), hemY, cz + 0.4f * (float)Math.Sin(a));
        }).ToArray();
        torso.SetDetailInputs("0", [new SurfaceChart.EdgeLine("edge.hem", "hem", ring)], []);
        var all = asm.AssemblePeople(look, bm, pieces, "0", out _);
        var chartBefore = asm.ChartOf(torso, "0");
        var covered = asm.AssemblePeople(look, bm, pieces, "0", out _,
                                         new PeopleAssemblyOptions { Exposure = m => new HashSet<string>(StringComparer.Ordinal) });
        Assert.Same(chartBefore, asm.ChartOf(torso, "0"));
        Assert.Equal(all.Core.ComputeHash(), covered.Core.ComputeHash());
        var limit = SurfaceChart.EdgeClampCells * torso.TopologyOf("0")!.CellPlan * torso.Recipe.Unit;
        var src = asm.Assemble(look, bm, pieces, 0, out _, out var sources);
        int near = 0, torsoVerts = 0;
        for (var o = 0; o < src.Positions.Length; o++)
        {
            var zAll = SurfaceChart.ReadC2(all.Custom2, SurfaceChart.ChannelPrecision.Half, o, 2);
            var zCov = SurfaceChart.ReadC2(covered.Custom2, SurfaceChart.ChannelPrecision.Half, o, 2);
            Assert.Equal((float)(Half)limit, zCov);                       // nothing exposed: +4 cells everywhere
            var isTorso = sources.Mesh[o] >= 0 && pieces[sources.Mesh[o]] == torso;
            if (!isTorso) { Assert.Equal(zCov, zAll); continue; }
            torsoVerts++;
            Assert.InRange(zAll, -limit - 1e-3f, limit + 1e-3f);
            if (zAll < limit * 0.99f) near++;
        }
        _out.WriteLine($"robe torso: {near} of {torsoVerts} vertices within 4 cells of the exposed hem");
        Assert.True(near > 0 && near < torsoVerts);
    }

    [Fact]
    public void ConvexityAgreesAcrossLevels()
    {
        // T98: the convexity byte is the piece field's mean curvature at ONE fixed step of 0.008 plan at every level, so at
        // coincident points LOD-H and LOD0 agree and the fake bevel does not pop at the 6-tile swap. Two halves on the
        // body's own surface: (1) at EVERY MASS vertex of both levels the byte is the one function of the point,
        // SurfaceChart.ConvexityByte with the fixed step - so a point shared by the two levels gets one byte whatever
        // either level's cell; (2) as the picture sees it, each LOD0 MASS vertex against the LOD-H MASS vertex nearest
        // to it within a twentieth of a LOD-H cell: the bytes of those near (not identical) points agree on average
        // within one step. The reach is a twentieth because the byte is plan-space curvature (a 0.016 plan sphere is a
        // full byte, one step about 0.93 plan^-1), fine enough that the body's own curvature changes by a step over a
        // tenth of a cell: measured on this body, a tenth's pairs differ by 1.04 on average, a fifteenth's 0.58, a
        // twentieth's 0.42, a thirtieth's 0.32 - the gap shrinks with the distance, so it is the points' distance, never
        // the levels, that it measures; the exact coincident-point law is half (1).
        var asm = PeopleAssembler(EmptyLibrary());
        var look = PlayerLookOf(Array.Empty<LookPiece>(), "standard", "long");
        var (bm, _) = FreshMeshes(asm, look, levelH: true);
        var c0 = asm.ConvexityOf(bm, "0");
        var cH = asm.ConvexityOf(bm, "h");
        var p0 = bm.Lod(0).Positions;
        var pH = bm.Lod("h").Positions;
        var mass0 = bm.TopologyOf("0")!.MassVertexCount;
        var massH = bm.TopologyOf("h")!.MassVertexCount;
        var cellH = bm.TopologyOf("h")!.CellPlan * bm.Recipe.Unit;
        var reach = cellH / 20f;
        var unit = bm.Recipe.Unit;
        for (var v = 0; v < mass0; v++) Assert.Equal(SurfaceChart.ConvexityByte(bm.Field, p0[v], unit), c0[v]);
        for (var v = 0; v < massH; v++) Assert.Equal(SurfaceChart.ConvexityByte(bm.Field, pH[v], unit), cH[v]);
        var grid = new Dictionary<(int, int, int), List<int>>();
        (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / cellH), (int)MathF.Floor(p.Y / cellH), (int)MathF.Floor(p.Z / cellH));
        for (var v = 0; v < massH; v++)
        {
            var k = Key(pH[v]);
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
            l.Add(v);
        }
        int pairs = 0, within = 0, worst = 0, sum = 0;
        for (var v = 0; v < mass0; v++)
        {
            var (kx, ky, kz) = Key(p0[v]);
            var best = -1;
            var bestD = reach;
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    for (var dz = -1; dz <= 1; dz++)
                        if (grid.TryGetValue((kx + dx, ky + dy, kz + dz), out var l))
                            foreach (var u in l)
                            {
                                var d = (pH[u] - p0[v]).Length();
                                if (d < bestD) { bestD = d; best = u; }
                            }
            if (best < 0) continue;
            pairs++;
            var diff = Math.Abs(c0[v] - cH[best]);
            worst = Math.Max(worst, diff);
            sum += diff;
            if (diff <= 1) within++;
        }
        _out.WriteLine($"convexity: {pairs} near pairs, {within} within one byte, mean {sum / (double)Math.Max(1, pairs):0.00}, worst {worst}");
        Assert.True(pairs >= 50, $"only {pairs} near pairs");
        Assert.True(sum <= pairs, $"mean byte difference {sum / (double)pairs:0.00} over {pairs} near pairs (worst {worst})");
        // Not a flat field: the body really is curved, so agreement is not two constants agreeing.
        Assert.True(c0.Take(mass0).Distinct().Count() > 20);
    }

    [Fact]
    public void ConvexitySaturatesInPlanSpaceOnEveryRace()
    {
        // The convexity byte's scale is PLAN-space curvature (SurfaceChart.ConvexitySaturationPerPlan): a sphere of radius
        // 0.016 plan is a full fake bevel, a 0.03 dome a little over half of one, a 0.25 limb nearly flat - on every race,
        // whose recipes carry different Units (tiles per plan unit). The field and the points are in TILES, as the
        // post-pass hands them over (the people mesh's Field at the recipe's positions), so the byte must convert its
        // tiles^-1 measure by x Unit; the pair ConvexityIsOneByteWhateverTheFieldScale and ConvexityAgreesAcrossLevels
        // only pin self-consistency, so a wrong conversion passed them. Here the shipped Units of every race's base body
        // (the smallest and the largest) and a synthetic far one (3.0) give one byte per plan-space sphere, and the
        // 0.016 sphere saturates at every point of a 218-direction lattice (the cube's surface points at radius 3: on the
        // stencil's axes, where it under-reads most, and between them).
        var kit = PeopleShipped.Kit.Value;
        var units = Kit.Races.Keys.OrderBy(r => r, StringComparer.Ordinal)
                       .Select(r => (Race: r, Unit: kit.BaseRecipe(r, "standard", kit.HeadsOf(r).First()).Unit)).ToArray();
        _out.WriteLine("units: " + string.Join(", ", units.Select(u => $"{u.Race} {u.Unit:0.0000}")));
        var tested = new[] { units.MinBy(u => u.Unit).Unit, units.MaxBy(u => u.Unit).Unit, 3.0f }.Distinct().ToArray();
        // A wrong conversion is visible only where the Unit is not 1: the shipped Units are well away from it.
        Assert.All(units, u => Assert.True(MathF.Abs(u.Unit - 1f) > 0.2f, $"{u.Race}'s Unit {u.Unit} is too near 1 to pin the conversion"));
        var dirs = new List<Vector3>();
        for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                for (var z = -3; z <= 3; z++)
                    if (Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z))) == 3)
                        dirs.Add(new Vector3(x, y, z).Normalized());
        Assert.Equal(218, dirs.Count);
        byte At(float radiusPlan, float unit, Vector3 d, bool bowl)
        {
            var r = radiusPlan * unit;
            return SurfaceChart.ConvexityByte(bowl ? p => r - p.Length() : p => p.Length() - r, d * r, unit);
        }
        foreach (var d in dirs)
        {
            foreach (var unit in tested)
            {
                Assert.Equal((byte)255, At(0.016f, unit, d, false));
                Assert.Equal((byte)1, At(0.016f, unit, d, true));
            }
            // One plan-space sphere is one byte whatever the Unit (within one rounding step).
            foreach (var radius in new[] { 0.03f, 0.06f, 0.25f })
            {
                var first = At(radius, tested[0], d, false);
                foreach (var unit in tested) Assert.InRange(At(radius, unit, d, false) - first, -1, 1);
            }
            Assert.InRange((int)At(0.03f, tested[0], d, false), 128 + 64, 128 + 80);
            Assert.InRange((int)At(0.25f, tested[0], d, false), 128 + 7, 128 + 10);
        }
    }

    [Fact]
    public void BaseFamiliesAreTotal()
    {
        // API.md section 9 item 10, "F2d's mapping is total": every vertex of every race's base body (each race's every
        // head, the standard build) reads a surface family - skin, the painted underlayer (cloth) and shoe (leather), the
        // eyes (skin) and every fixed anatomy colour (claws and nails horn, the Solteria armature and gilt metal, the veil
        // cloth). A vertex left unmapped packs 15 and turns this red, naming the swatch.
        var asm = PeopleAssembler(EmptyLibrary());
        var kit = PeopleShipped.Kit.Value;
        var races = new[] { KitCatalog.Planoman }.Concat(Kit.Races.Keys.Where(r => r != KitCatalog.Planoman).OrderBy(r => r, StringComparer.Ordinal)).ToArray();
        Assert.True(races.Length >= 4);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var race in races)
            foreach (var head in kit.HeadsOf(race))
            {
                var bm = asm.MeshBase(kit, race, "standard", head, new[] { 0 });
                var chart = asm.ChartOf(bm, "0");
                var kinds = bm.Kinds[0]!;
                for (var v = 0; v < kinds.Length; v++)
                {
                    var (sub, tier) = SurfaceChart.UnpackSubClassTier(chart.Custom3[v * 4 + 1]);
                    Assert.Equal(0, tier);
                    var swatch = bm.Recipe.Parts[bm.TopologyOf("0")!.VertexPart[v]].Swatch;
                    Assert.True(sub != SurfaceChart.MarkedSubClass, $"{race}.{head}: vertex {v} (kind {(PeopleVertexKind)kinds[v]}, swatch {swatch}) has no surface family");
                    seen.Add(SurfaceChart.SubClasses[sub]);
                }
            }
        _out.WriteLine("base families: " + string.Join(", ", seen.OrderBy(s => s, StringComparer.Ordinal)));
        Assert.Contains("skin", seen);
        Assert.Contains("horn", seen);
        Assert.Contains("metal", seen);
    }

    /// <summary>The shipped library through F2a's loader (gated: Load is F2a's; the step close runs it).</summary>
    private static GearDetailsConfig ShippedLibrary()
    {
        var (cfg, warning, _) = GearDetailsConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"gear-details.json did not load: {warning}");
        return cfg!;
    }

    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void WornFamiliesAreTotal()
    {
        // With the shipped library: every worn piece the kit can put on a Planoman reads a family (byMaterial of its
        // material, cloth for the faction's tabard and emblem, fur for hair), and so does every material of the palette;
        // and an assembled heavy look packs no marked family on any vertex but the miss.
        var lib = ShippedLibrary();
        var asm = PeopleAssembler(lib);
        foreach (var p in PeopleShipped.EveryWornPiece.Value.Concat(PeopleShipped.Palette.Value.Materials.Keys.Select(m => new LookPiece("x", m, 1, "TORSO", "body", "chestplate", ""))))
        {
            var family = asm.PieceFamily(p);
            Assert.True(family is not null && SurfaceChart.SubClassOf(family) != SurfaceChart.MarkedSubClass, $"{p.PieceId}@{p.Material}: family '{family}'");
        }
        Assert.Equal("mail", asm.PieceFamily(new LookPiece("x", "steel", 1, "TORSO", "body", "chestplate", "") { Tier = 2, Stratum = "mail" }));
        var heavy = PlayerLookOf(Dress(("chestplate", "heavy", 4), ("helmet", "heavy", 4), ("leggings", "heavy", 4), ("boots", "heavy", 4), ("gauntlets", "heavy", 4)));
        var meshes = MeshesOf(heavy);
        var bm = BaseOf("standard", "round");
        var arr = asm.AssemblePeople(heavy, bm, meshes, "0", out _);
        var plain = asm.Assemble(heavy, bm, meshes, 0, out _, out var src);
        for (var o = 0; o < plain.Positions.Length; o++)
        {
            var kind = src.Mesh[o] < 0 ? (PeopleVertexKind)bm.Kinds[0]![src.Vertex[o]] : (PeopleVertexKind)meshes[src.Mesh[o]].Kinds[0]![src.Vertex[o]];
            if (kind == PeopleVertexKind.Miss) continue;
            Assert.NotEqual(SurfaceChart.MarkedSubClass, SurfaceChart.UnpackSubClassTier(arr.Custom3[o * 4 + 1]).SubClass);
        }
    }

    /// <summary>Spec 3.7.10's finish rows lerped by q = (t - 1) / 3 and written as unorm8 (CUSTOM0.g, CUSTOM0.b,
    /// CUSTOM1.a), typed: spec rises with the tier on every class, rough never rises (FW1: matte keeps 0.92, cloth does not
    /// polish), and only metal has metal, falling as it polishes (FW1, the joint window's item 3: 0.80 to 0.60, so polish
    /// holds or lifts the value instead of mirroring the sky's dark half; JF's row read T4 darker than T3). Re-typed by FW1
    /// from the rows as FinishRow lerps them and BodyMesher.Unorm8 rounds them, and confirmed by the run.</summary>
    private static readonly Dictionary<string, (string Material, (byte R, byte S, byte M)[] Tiers)> TypedFinish = new(StringComparer.Ordinal)
    {
        // FW3b: metal rises 0.85 to 1.00 with polish (the ground reflection gives a polished metal the lit ground to mirror).
        ["metal"] = ("iron", [(148, 102, 217), (119, 122, 230), (90, 143, 242), (61, 163, 255)]),
        ["vinyl"] = ("leather", [(184, 71, 0), (169, 90, 0), (155, 109, 0), (140, 128, 0)]),
        ["matte"] = ("cloth", [(235, 38, 0), (235, 48, 0), (235, 57, 0), (235, 66, 0)]),
        ["gloss"] = ("chitin", [(102, 128, 0), (94, 145, 0), (85, 162, 0), (77, 179, 0)]),
        ["crystal"] = ("crystal", [(51, 166, 0), (43, 174, 0), (34, 183, 0), (26, 191, 0)]),
    };

    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void FinishIsTypedForEveryClassAndTier()
    {
        // Spec 5.12.6: finish is written, not meshed - per (shading class, tier), on the piece's body, trim and hum
        // vertices only. Typed for every class x tier; then the bytes are seen landing in an assembly (T2 iron heavy
        // gauntlets and the great helm, whose eye slit is a void surface that must keep its meshed bytes), every other
        // vertex keeping its meshed bytes; and at LOD1 the field pattern's tail bake (API.md B4):
        // roughness through the one Toksvig law, never smoother than LOD0's, and COLOR.a never lighter.
        var lib = ShippedLibrary();
        var asm = PeopleAssembler(lib);
        foreach (var (cls, (material, tiers)) in TypedFinish)
        {
            Assert.Equal(cls, PeopleShipped.Palette.Value.Materials[material].Mat);
            for (var t = 1; t <= 4; t++)
            {
                var piece = new LookPiece("x", material, 1, "TORSO", "body", "chestplate", "") { Tier = t, Stratum = "rigid" };
                _out.WriteLine($"{cls} T{t}: {asm.FinishBytesOf(piece)!.Value}");
                Assert.Equal(tiers[t - 1], asm.FinishBytesOf(piece)!.Value);
            }
        }

        var plain = Dress(("gauntlets", "heavy", 2), ("helmet", "heavy", 1));
        var tiered = plain.Select(p => p with { Tier = 2, Stratum = "rigid" }).ToArray();
        var seenVoid = false;
        var bm = BaseOf("standard", "round");
        var plainLook = PlayerLookOf(plain);
        var tieredLook = PlayerLookOf(tiered);
        var plainMeshes = MeshesOf(plainLook);
        var tieredMeshes = tiered.Select(p => asm.MeshPiece(PeopleShipped.Builder.Value, "standard", "round", p, false)).ToArray();
        for (var lod = 0; lod <= 1; lod++)
        {
            var a = asm.Assemble(plainLook, bm, plainMeshes, lod, out _, out var srcA);
            var b = asm.Assemble(tieredLook, bm, tieredMeshes, lod, out _, out var srcB);
            Assert.Equal(a.Positions.Length, b.Positions.Length);
            var rewritten = 0;
            for (var o = 0; o < a.Positions.Length; o++)
            {
                Assert.Equal(a.Positions[o], b.Positions[o]);
                var m = srcB.Mesh[o];
                var kind = m < 0 ? PeopleVertexKind.Other : (PeopleVertexKind)tieredMeshes[m].Kinds[lod]![srcB.Vertex[o]];
                if (m < 0 || kind is not (PeopleVertexKind.Body or PeopleVertexKind.Trim or PeopleVertexKind.Hum))
                {
                    seenVoid |= kind == PeopleVertexKind.Void;
                    Assert.Equal(a.Custom0[o * 4 + 1], b.Custom0[o * 4 + 1]);
                    Assert.Equal(a.Custom1[o * 4 + 3], b.Custom1[o * 4 + 3]);
                    Assert.Equal(a.Colors[o], b.Colors[o]);
                    continue;
                }
                rewritten++;
                var want = asm.FinishBytesOf(tieredMeshes[m].Piece)!.Value;
                Assert.Equal(want.Spec, b.Custom0[o * 4 + 2]);
                Assert.Equal(want.Metal, b.Custom1[o * 4 + 3]);
                if (lod == 0)
                {
                    Assert.Equal(want.Rough, b.Custom0[o * 4 + 1]);
                    Assert.Equal(a.Colors[o], b.Colors[o]);
                }
                else
                {
                    Assert.True(b.Custom0[o * 4 + 1] >= want.Rough, "the LOD1 tail never polishes");
                    Assert.True(b.Colors[o].A <= a.Colors[o].A + 1e-6f, "the LOD1 tail never lightens");
                }
            }
            Assert.True(rewritten > 0);
        }
        Assert.True(seenVoid, "the great helm's slit must be in the fixture: a void vertex keeps its meshed finish");

        // The channels of the tiered piece: its vertices pack the metal family with tier 2 and the tiered bit, its field
        // pattern's period (metal.ground at T2, through the density law) sets one wrap per part, and the base stays
        // untiered skin.
        var people = asm.AssemblePeople(tieredLook, bm, tieredMeshes, "0", out _);
        var core = asm.Assemble(tieredLook, bm, tieredMeshes, 0, out _, out var srcP);
        int tieredVerts = 0;
        for (var o = 0; o < core.Positions.Length; o++)
        {
            var (sub, tier) = SurfaceChart.UnpackSubClassTier(people.Custom3[o * 4 + 1]);
            if (srcP.Mesh[o] < 0) { Assert.Equal(0, tier); continue; }
            var kind = (PeopleVertexKind)tieredMeshes[srcP.Mesh[o]].Kinds[0]![srcP.Vertex[o]];
            Assert.Equal(2, tier);
            if (kind is PeopleVertexKind.Body or PeopleVertexKind.Trim or PeopleVertexKind.Hum)
            {
                Assert.Equal(SurfaceChart.SubClassOf("metal"), sub);
                tieredVerts++;
            }
        }
        Assert.True(tieredVerts > 0);
    }

    /// <summary>
    /// FW3b (the owner's rule 2): a family's LOOK (material-palette.json pbr tint, cavity, cavityMix, grainPeriod,
    /// grainContrast) is drawn by the detail shader at LOD-H and LOD0 and baked as its MEAN into the vertex colour at LOD1
    /// and LOD2, so the swap at 20 tiles does not pop. Typed here: the mail family's mean is its tint, mixed toward its
    /// cavity colour by cavityMix x the mail pattern's mean hole depth (an atlas layer's, from its tail: 1 - (1 - occlusion)
    /// / contrast) plus grainContrast x 35/128 (the trough profile's mean, the shader's 0.2734375); a family without a look
    /// (metal) has none. Then on an assembly: the legacy mail coat worn as tiered mail (T2) keeps every colour byte at LOD0
    /// and takes exactly that mean, in linear light, on its body, trim and hum vertices at LOD1, while the base body and an
    /// untiered look are untouched. And the energy membrane's surface role is an anatomy family (the swatch word membrane).
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void TheFamilyLookIsAMeanAtTheLiteLevelsOnly()
    {
        var lib = ShippedLibrary();
        var asm = PeopleAssembler(lib);
        var palette = PeopleShipped.Palette.Value;
        var row = palette.Pbr["mail"];
        var pattern = lib.Patterns[lib.Surfaces["mail"][1]];
        Assert.True(pattern.Atlas, "the mail surface at T2 is an atlas pattern");
        var hole = (1f - DetailAtlas.TailOf(pattern, DetailAtlas.Current).Occlusion) / (float)pattern.Contrast;
        var share = (float)row.CavityMix * hole + (float)row.GrainContrast * 35f / 128f;
        var look = asm.FamilyLookMean("mail", pattern);
        Assert.NotNull(look);
        static float Lin(double c) => c <= 0.04045 ? (float)(c / 12.92) : MathF.Pow((float)((c + 0.055) / 1.055), 2.4f);
        var tint = LookColor.FromHex(row.Tint);
        var cav = LookColor.FromHex(row.Cavity!);
        Assert.Equal(share, look!.Value.Share, 5);
        foreach (var (want, got) in new[] { (Lin(tint.R), look.Value.TintR), (Lin(tint.G), look.Value.TintG), (Lin(tint.B), look.Value.TintB),
                                            (Lin(cav.R), look.Value.CavR), (Lin(cav.G), look.Value.CavG), (Lin(cav.B), look.Value.CavB) })
            Assert.Equal(want, got, 5);
        Assert.InRange(share, 0.05f, 0.95f);
        Assert.Null(asm.FamilyLookMean("metal", lib.Patterns[lib.Surfaces["metal"][1]]));
        Assert.Equal("membrane", LookAssembler.AnatomyFamilies["membrane"]);

        var plain = Dress(("chestplate", "mail", 1));
        var tiered = plain.Select(p => p with { Tier = 2, Stratum = "mail" }).ToArray();
        var bm = BaseOf("standard", "round");
        var plainLook = PlayerLookOf(plain);
        var tieredLook = PlayerLookOf(tiered);
        var plainMeshes = MeshesOf(plainLook);
        var tieredMeshes = tiered.Select(p => asm.MeshPiece(PeopleShipped.Builder.Value, "standard", "round", p, false)).ToArray();
        float Srgb(float l) => Math.Clamp(l <= 0.0031308f ? 12.92f * l : 1.055f * MathF.Pow(l, 1f / 2.4f) - 0.055f, 0f, 1f);
        float Mean(float srgb, float t, float c) { var l = Lin(srgb) * t; return Srgb(l + (c - l) * look.Value.Share); }
        for (var lod = 0; lod <= 1; lod++)
        {
            var a = asm.Assemble(plainLook, bm, plainMeshes, lod, out _, out _);
            var b = asm.Assemble(tieredLook, bm, tieredMeshes, lod, out _, out var srcB);
            var baked = 0;
            for (var o = 0; o < a.Positions.Length; o++)
            {
                var m = srcB.Mesh[o];
                var kind = m < 0 ? PeopleVertexKind.Other : (PeopleVertexKind)tieredMeshes[m].Kinds[lod]![srcB.Vertex[o]];
                var piece = m >= 0 && kind is PeopleVertexKind.Body or PeopleVertexKind.Trim or PeopleVertexKind.Hum;
                if (lod == 0 || !piece)
                {
                    Assert.Equal((a.Colors[o].R, a.Colors[o].G, a.Colors[o].B), (b.Colors[o].R, b.Colors[o].G, b.Colors[o].B));
                    continue;
                }
                var c = a.Colors[o];
                Assert.Equal(Mean(c.R, look.Value.TintR, look.Value.CavR), b.Colors[o].R, 4);
                Assert.Equal(Mean(c.G, look.Value.TintG, look.Value.CavG), b.Colors[o].G, 4);
                Assert.Equal(Mean(c.B, look.Value.TintB, look.Value.CavB), b.Colors[o].B, 4);
                baked++;
            }
            if (lod == 1) Assert.True(baked > 0, "the coat's vertices took the mean at LOD1");
        }
    }

    /// <summary>
    /// T9 for a villager in TIERED mail (FW3b's second pass, the review's finding: D188 and R6 keep "the villager muted
    /// transform is applied after every tint, and T9's saturation caps hold"). The family look (mail's tint, its ring-hole
    /// cavity colour and its row grain) is applied after the piece was baked muted, so it must be muted itself: its tint and
    /// cavity go through RoleTints.Mute and the composed colour is capped at the rule's maxSaturation (0.45), in the LOD1
    /// bake (FamilyLookMean muted, ApplyLook's cap) and in the detail shader's tables for a muted material (FamilyTints and
    /// FamilyCavities with the rule; look_sat_cap). Checked on the legacy mail coat worn as T2 mail by a villager:
    ///   - at LOD0 and LOD1 every assembled vertex is at or under 0.45;
    ///   - the look a villager's coat takes is the muted one (its cavity colour is Mute(#3E3630), saturation about 0.12, not
    ///     the player's 0.23), and the shader's muted tables take the same colours (PbrRow.LookHexes); a family without a look
    ///     (skin, metal) has none, so a race's identity colour is never capped;
    ///   - at LOD0, where the shader draws the look, the shader's arithmetic (ApplyLook at a cavity share of 0, 0.5 and 1,
    ///     the extremes a pixel can take) keeps every coat vertex at or under 0.45.
    /// The fixture that must turn it red: a palette whose mail row is LOUD (tint #FF7A3A, cavity #FF0000). Through the
    /// muted path a villager still stays at or under 0.45 at LOD0 and LOD1; the same look UNMUTED goes over (so the fixture is
    /// strong enough), which is what a skipped mute does (the mutation run: FinishOf handed muted false, PROGRESS.md).
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void AVillagersTieredMailIsMutedAfterItsLook()
    {
        var lib = ShippedLibrary();
        var rule = PeopleShipped.Npc.Value.Muted;
        var pattern = lib.Patterns[lib.Surfaces["mail"][1]];
        var plain = Dress(("chestplate", "mail", 1));
        var tiered = plain.Select(p => p with { Tier = 2, Stratum = "mail" }).ToArray();
        var villager = new LookRecipe
        {
            KitVersion = Kit.KitVersion, Build = "standard", Head = "round", SkinTone = Kit.Player.Skin, HairTone = Kit.Player.HairTone,
            UnderlayerTint = RoleTints.Mute(Kit.Player.Underlayer, rule), Muted = true, ArmSplayDeg = 6f, Pieces = tiered,
            Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = false, DevMarker = false,
            Notices = Array.Empty<string>(),
        };
        var bm = BaseOf("standard", "round");
        static double Sat(float r, float g, float b)
        {
            var mx = Math.Max(r, Math.Max(g, b));
            return mx <= 0 ? 0 : (mx - Math.Min(r, Math.Min(g, b))) / mx;
        }
        static float Lin(double c) => c <= 0.04045 ? (float)(c / 12.92) : MathF.Pow((float)((c + 0.055) / 1.055), 2.4f);

        void Check(MaterialPaletteConfig palette, string name)
        {
            var asm = new LookAssembler(Kit, Cfg, palette, rule, Ctx.Gear.SlotCodes, Par) { Details = lib };
            var meshes = tiered.Select(p => asm.MeshPiece(PeopleShipped.Builder.Value, "standard", "round", p, true)).ToArray();
            var row = palette.Pbr["mail"];
            var muted = asm.FamilyLookMean("mail", pattern, muted: true)!.Value;
            var player = asm.FamilyLookMean("mail", pattern, muted: false)!.Value;
            // The muted look's colours are the muted rule's, and its cap is the rule's maxSaturation.
            var mc = LookColor.FromHex(RoleTints.Mute(row.Cavity!, rule));
            var mt = LookColor.FromHex(RoleTints.Mute(row.Tint, rule));
            foreach (var (want, got) in new[] { (Lin(mc.R), muted.CavR), (Lin(mc.G), muted.CavG), (Lin(mc.B), muted.CavB),
                                                (Lin(mt.R), muted.TintR), (Lin(mt.G), muted.TintG), (Lin(mt.B), muted.TintB) })
                Assert.Equal(want, got, 5);
            Assert.Equal((float)rule.MaxSaturation, muted.SatCap);
            Assert.Equal(1f, player.SatCap);
            Assert.True(mc.ToHsv().S <= rule.MaxSaturation + 1e-9 && mc.ToHsv().S < LookColor.FromHex(row.Cavity!).ToHsv().S + 1e-9,
                        $"{name}: the villager's cavity colour is muted");
            // The shader's tables for a muted material take the same colours from the same place (PbrRow.LookHexes; the
            // source test FamilyLookProblems holds PeopleShaders to it), and a family with no look is untinted and uncapped.
            Assert.Equal((RoleTints.Mute(row.Tint, rule), RoleTints.Mute(row.Cavity!, rule)), row.LookHexes(rule));
            Assert.Equal((row.Tint, row.Cavity), row.LookHexes(null));
            Assert.True(row.HasLook);
            foreach (var plainFamily in new[] { "skin", "metal" })
                Assert.False(palette.Pbr[plainFamily].HasLook, $"{plainFamily} has no look, so a race's identity colour is never capped");

            for (var lod = 0; lod <= 1; lod++)
            {
                var arrays = asm.Assemble(villager, bm, meshes, lod, out _, out var src);
                var (max, over) = WorstSaturation(arrays);
                _out.WriteLine($"{name}, villager in T2 mail, LOD{lod}: max saturation {max:F3}, {over} vertices over 0.45");
                Assert.True(over == 0, $"{name} LOD{lod}: {over} assembled vertices above saturation 0.45 (max {max:F3})");
                if (lod != 0) continue;
                // LOD0: the shader's look at the extremes of its cavity share, muted (must hold) and unmuted (the red twin).
                var worstMuted = 0.0;
                var worstPlayer = 0.0;
                for (var o = 0; o < arrays.Positions.Length; o++)
                {
                    var m = src.Mesh[o];
                    if (m < 0 || (PeopleVertexKind)meshes[m].Kinds[0]![src.Vertex[o]] is not (PeopleVertexKind.Body or PeopleVertexKind.Trim or PeopleVertexKind.Hum)) continue;
                    foreach (var share in new[] { 0f, 0.5f, 1f })
                    {
                        var a = LookAssembler.ApplyLook(arrays.Colors[o], muted with { Share = share });
                        var b = LookAssembler.ApplyLook(arrays.Colors[o], player with { Share = share });
                        worstMuted = Math.Max(worstMuted, Sat(a.R, a.G, a.B));
                        worstPlayer = Math.Max(worstPlayer, Sat(b.R, b.G, b.B));
                    }
                }
                _out.WriteLine($"{name}, LOD0 drawn look: muted max {worstMuted:F3}, the same look unmuted {worstPlayer:F3}");
                Assert.True(worstMuted <= rule.MaxSaturation + 1e-5, $"{name}: the villager's drawn look reaches {worstMuted:F3}");
                if (name == "loud") Assert.True(worstPlayer > rule.MaxSaturation + 0.05, "the loud fixture unmuted must break the cap");
            }
        }

        Check(PeopleShipped.Palette.Value, "shipped");
        var json = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "material-palette.json")))!;
        json["pbr"]!["mail"]!["tint"] = "#FF7A3A";
        json["pbr"]!["mail"]!["cavity"] = "#FF0000";
        Check(MaterialPaletteConfig.Parse(json.ToJsonString()), "loud");
    }

    /// <summary>
    /// FW4w (JC3-7; D196, R6; T9's exception typed, SCANS-2): a muted (villager) Solteria's FILM is muted like the rest of
    /// her look. On every Solteria head, the standard build, LOD0 and LOD2: a player's assembled film vertices keep the
    /// race's membrane swatch (#7868B4, its bytes), a villager's take the film row's MuteFilm of it (D20's saturation, its
    /// light held at the player's), every one at most 0.45 saturated (T9's cap), and the film is STILL the film surface
    /// (its triangles are the flame list, so the membrane material still draws its glow: anatomy, not flair; R6's one
    /// exception). No non-film base vertex takes the film's muted colour (the mute touches the film alone). Red when the
    /// muting is skipped (the villager's film stays #7868B4, 0.42) or applied to the player.
    /// </summary>
    [Fact]
    public void AMutedSolteriasFilmIsMuted()
    {
        var a = Shipped.Value;
        var kit = PeopleShipped.Kit.Value;
        var swatch = Kit.Races["solteria"].Palette!["membrane"].Hex;
        Assert.Equal("#7868B4", swatch);
        var mutedHex = PeopleShipped.Palette.Value.Membranes[MaterialPaletteConfig.FilmRow].MuteFilm(swatch, PeopleShipped.Npc.Value.Muted);
        static string HexOf(Color c) => $"#{(int)MathF.Round(c.R * 255f):X2}{(int)MathF.Round(c.G * 255f):X2}{(int)MathF.Round(c.B * 255f):X2}";
        foreach (var head in kit.HeadsOf("solteria"))
        {
            var bm = a.MeshBase(kit, "solteria", "standard", head, new[] { 0, 2 });
            foreach (var lod in new[] { 0, 2 })
            {
                var baseFilm = bm.LevelArrays(lod).FlameIndicesCcw.ToHashSet();
                Assert.True(baseFilm.Count > 0, $"solteria.{head} LOD{lod}: the base has no film");
                LookRecipe LookOf(bool muted) => new()
                {
                    KitVersion = Kit.KitVersion, Race = "solteria", Build = "standard", Head = head, SkinTone = 0, AccentTone = -1,
                    HairTone = Kit.Player.HairTone, UnderlayerTint = Kit.Player.Underlayer, Muted = muted, ArmSplayDeg = 6f,
                    Pieces = Array.Empty<LookPiece>(), Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = false,
                    DevMarker = false, Notices = Array.Empty<string>(),
                };
                var player = a.Assemble(LookOf(false), bm, Array.Empty<PieceMesh>(), lod, out _, out var ps);
                var villager = a.Assemble(LookOf(true), bm, Array.Empty<PieceMesh>(), lod, out _, out var vs);
                Assert.Equal(ps.Vertex, vs.Vertex);
                Assert.Equal(player.FlameIndicesCcw, villager.FlameIndicesCcw);
                Assert.NotEmpty(villager.FlameIndicesCcw);
                int film = 0, other = 0;
                for (var o = 0; o < player.Colors.Length; o++)
                {
                    if (ps.Mesh[o] != -1) continue;
                    var p = player.Colors[o];
                    var v = villager.Colors[o];
                    if (baseFilm.Contains(ps.Vertex[o]))
                    {
                        film++;
                        Assert.Equal(swatch, HexOf(p));
                        Assert.Equal(mutedHex, HexOf(v));
                        Assert.True(LookColor.FromHex(HexOf(v)).ToHsv().S <= 0.45 + 1e-9, $"{head} LOD{lod}: a villager film vertex is over T9's 0.45");
                        Assert.Equal(p.A, v.A);
                    }
                    else
                    {
                        // A non-film base vertex keeps the substitution's own villager rule (the shoe key's weight is muted,
                        // D20), so it is not compared byte for byte; it must never take the film's muted colour.
                        other++;
                        Assert.NotEqual(mutedHex, HexOf(v));
                    }
                }
                Assert.True(film > 0 && other > 0, $"solteria.{head} LOD{lod}: {film} film and {other} other base vertices");
                _out.WriteLine($"solteria.{head} LOD{lod}: {film} film vertices {swatch} -> villager {mutedHex}; {other} other base vertices unchanged");
            }
        }
    }

    // ==================================================================================================================
    // AR2b (spec 14.1.4): the layered assembly - several meshes for one layered piece, exposure resolved at assembly
    // (T99, D177), the edge-module pieces chosen by it, and the sources' piece map. The looks are LayeredLooks' (real
    // Core compositions over AR1a's toy outfits; stand-in geometry, LayerMaskingTests.cs says why).
    // Mutations (scratchpad/w13/appendixA/AR2b.md): exposure read from the mesh's own composition instead of the look's
    // (C1: ExposureIsAssembly and the edge-module case go red); nothing exposed, so no edge-module piece is chosen (B2).
    // ==================================================================================================================

    private static IReadOnlyList<LookPiece> ToyHeavy(params string[] slots)
        => LayeredLooks.Finished(LayeredLooks.Catalog(), slots.Select(s => (s, "heavy", 3)).ToArray());

    private static LookPiece AssetOf(IReadOnlyList<LookPiece> pieces, string assetId)
        => pieces.Single(p => p.Source?.Instance.AssetId == assetId);

    /// <summary>A trace (Core's view of a published edge) whose samples are the centres of <paramref name="cover"/>'s
    /// cells: an edge that lies wholly under whatever asset that coverage is, as an aventail's or a cuff's would.</summary>
    private static EdgeTrace TraceUnder(string name, string cls, IReadOnlyList<CoverCell> cover)
        => new(name, cls, cover.Take(4).Select(c => (c.Part, (c.S0 + c.S1) / 2, (c.Th0 + c.Th1) / 2)).ToList());

    [Fact]
    public void ExposureIsAssembly()
    {
        // T99 (D177): swapping the helmet and the gauntlets on a heavy T3 chest builds no chest-shell piece (the chest
        // pieces' keys, which carry no exposure, are equal in every look), re-charts nothing and re-bakes no shell AO pair;
        // only the affected edges change their exposure, and CUSTOM2.z follows it.
        var full = ToyHeavy("chestplate", "helmet", "gauntlets");
        var bare = ToyHeavy("chestplate");
        var chestKeys = (IReadOnlyList<LookPiece> ps) => ps.Where(p => p.EquipSlot == "chestplate" || p.PieceId.StartsWith("chestplate.", StringComparison.Ordinal))
                                                          .Select(p => p.KeyText()).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.Equal(chestKeys(bare), chestKeys(full));

        var helm = AssetOf(full, "rigid.greathelm").Source!.Instance;
        // The right bracer (arm.R 0.52-1.00): the hauberk's sleeve ends at 0.55, so its cuff lies under the gauntlets' bracer.
        var gauntlet = AssetOf(full, "rigid.bracer.R").Source!.Instance;
        // Each fixture edge samples only cells the bare chest leaves open (the chest's own upper strata cover parts of the
        // neck and arm), so what covers it in the full look is the helmet or the gauntlet alone.
        var bareLayered = AssetOf(bare, "mail.hauberk").Source!.Look!;
        var bareHauberk = bareLayered.ByPiece(AssetOf(bare, "mail.hauberk").PieceId)!;
        IReadOnlyList<CoverCell> OpenInBare(IReadOnlyList<CoverCell> cover)
            => cover.Where(c => StrataPlacer.ExposedEdges(bareHauberk, bareLayered,
                   [new EdgeTrace("probe", "lead", [(c.Part, (c.S0 + c.S1) / 2, (c.Th0 + c.Th1) / 2)])]).Count > 0).ToList();
        var collar = TraceUnder("edge.collar", "collar", OpenInBare(helm.Cover));
        var cuff = TraceUnder("edge.cuff.R", "cuff", OpenInBare(gauntlet.Cover));
        Assert.NotEmpty(collar.Samples);
        Assert.NotEmpty(cuff.Samples);
        var hem = new EdgeTrace("edge.hem", "hem", [("leg.R", 0.9, 0.0), ("leg.L", 0.9, 0.0)]);   // nothing in these looks reaches the shins
        var info = new LayeredPieceInfo { Traces = [collar, cuff, hem] };

        var asm = LayeredLooks.Assembler();
        var bm = LayeredLooks.Base(asm, levelH: false, 0);
        var hauberkFull = AssetOf(full, "mail.hauberk");
        var cuirassFull = AssetOf(full, "rigid.cuirass");
        var hauberk = asm.MeshLayered(hauberkFull, LayeredLooks.StandIn("mail.torso"), false, info, [0]);
        // The cuirass stands in as the front breastplate (plate.breast), so the hauberk shows round it and its edges' bytes
        // are drawn (a whole-torso stand-in would mask the hauberk away and leave nothing to compare).
        var cuirass = asm.MeshLayered(cuirassFull, LayeredLooks.StandIn("plate.breast"), false, lods: [0]);
        // The hauberk's edges as the publisher hands them to the chart (polylines in the mesh's frame, named as the traces
        // are): each a line through the stand-in's own vertices in a band at one height, in angle order, so every edge
        // runs ON the surface and its vertices nearby read a distance inside the clamp.
        var pos = hauberk.Lod(0).Positions;
        var (minY, maxY) = (pos.Min(p => p.Y), pos.Max(p => p.Y));
        var (cx, cz) = (pos.Average(p => p.X), pos.Average(p => p.Z));
        Vector3[] Ring(float f)
        {
            var y = minY + f * (maxY - minY);
            return pos.Where(p => Math.Abs(p.Y - y) < 0.02f * (maxY - minY)).OrderBy(p => MathF.Atan2(p.Z - cz, p.X - cx)).ToArray();
        }
        hauberk.SetDetailInputs("0", [new SurfaceChart.EdgeLine("edge.collar", "collar", Ring(0.92f)), new SurfaceChart.EdgeLine("edge.cuff.R", "cuff", Ring(0.7f)),
                                      new SurfaceChart.EdgeLine("edge.hem", "hem", Ring(0.05f))], []);

        // The two looks wear the same two chest meshes; only the other slots differ.
        var lookFull = LayeredLooks.Look([hauberkFull, cuirassFull]);
        Assert.NotNull(lookFull.Layered);
        Assert.Contains(lookFull.Layered!.Layers, l => l.AssetId == "rigid.greathelm");
        var lookBare = LayeredLooks.Look([AssetOf(bare, "mail.hauberk"), AssetOf(bare, "rigid.cuirass")]);
        Assert.DoesNotContain(lookBare.Layered!.Layers, l => l.AssetId == "rigid.greathelm");

        var planFull = LookAssembler.ExposurePlan(lookFull, [hauberk, cuirass]);
        var planBare = LookAssembler.ExposurePlan(lookBare, [hauberk, cuirass]);
        foreach (var e in planFull) _out.WriteLine($"full: {e.PieceId} {e.Edge} exposed={e.Exposed}");
        foreach (var e in planBare) _out.WriteLine($"bare: {e.PieceId} {e.Edge} exposed={e.Exposed}");
        Assert.Equal([("edge.collar", false), ("edge.cuff.R", false), ("edge.hem", true)], planFull.Select(e => (e.Edge, e.Exposed)).ToList());
        Assert.Equal([("edge.collar", true), ("edge.cuff.R", true), ("edge.hem", true)], planBare.Select(e => (e.Edge, e.Exposed)).ToList());

        var a = asm.AssemblePeople(lookFull, bm, [hauberk, cuirass], "0", out _);
        var chart = asm.ChartOf(hauberk, "0");
        var pairs = hauberk.InterAo.Count + cuirass.InterAo.Count + bm.InterAo.Count;
        var masks = bm.Masks.Count + hauberk.Masks.Count;
        var b = asm.AssemblePeople(lookBare, bm, [hauberk, cuirass], "0", out _);
        Assert.Same(chart, asm.ChartOf(hauberk, "0"));                                            // re-charted nothing
        Assert.Equal(pairs, hauberk.InterAo.Count + cuirass.InterAo.Count + bm.InterAo.Count);   // re-baked no AO pair
        Assert.Equal(masks, bm.Masks.Count + hauberk.Masks.Count);                               // re-cut no mask
        Assert.Equal(a.Core.ComputeHash(), b.Core.ComputeHash());                                  // the core bytes are the same
        asm.Assemble(lookFull, bm, [hauberk, cuirass], 0, out _, out var drawn);
        _out.WriteLine($"hauberk vertices drawn: {drawn.Mesh.Count(m => m == 0)}");
        Assert.True(drawn.Mesh.Count(m => m == 0) > 0, "the fixture draws the hauberk somewhere");
        Assert.NotEqual(a.Custom2, b.Custom2);                                                     // CUSTOM2.z follows the exposure
        int moved = 0;
        for (var o = 0; o < a.Core.Positions.Length; o++)
            if (SurfaceChart.ReadC2(a.Custom2, SurfaceChart.ChannelPrecision.Half, o, 2) != SurfaceChart.ReadC2(b.Custom2, SurfaceChart.ChannelPrecision.Half, o, 2)) moved++;
        _out.WriteLine($"CUSTOM2.z moved on {moved} of {a.Core.Positions.Length} vertices");
        Assert.True(moved > 0);
    }

    /// <summary>T99's edge-module half (Armor=Gate: the edge-module key is AR2a's LayerBuilder.EdgeModuleKey): the pieces a
    /// look needs are its plan's exposed entries, keyed by (asset recipe hash, edge, exposure) only, so between the two
    /// looks only the covered edges' keys change, and the chest asset's own key never does.</summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void OnlyTheAffectedEdgesChooseNewModulePieces()
    {
        var full = ToyHeavy("chestplate", "helmet", "gauntlets");
        var bare = ToyHeavy("chestplate");
        var helm = AssetOf(full, "rigid.greathelm").Source!.Instance;
        var info = new LayeredPieceInfo { Traces = [TraceUnder("edge.collar", "collar", helm.Cover), new EdgeTrace("edge.hem", "hem", [("leg.R", 0.9, 0.0)])] };
        var asm = LayeredLooks.Assembler();
        var hauberk = asm.MeshLayered(AssetOf(full, "mail.hauberk"), LayeredLooks.StandIn("mail.torso"), false, info, [0]);
        IReadOnlyList<string> Keys(IReadOnlyList<LookPiece> ps)
            => LookAssembler.ExposurePlan(LayeredLooks.Look([AssetOf(ps, "mail.hauberk")]), [hauberk])
                            .Select(e => LayerBuilder.EdgeModuleKey(hauberk.Recipe.Hash, e.Edge, e.Exposed)).ToList();
        var kf = Keys(full);
        var kb = Keys(bare);
        Assert.NotEqual(kf[0], kb[0]);   // the collar: covered under the great helm, exposed without it
        Assert.Equal(kf[1], kb[1]);      // the hem: exposed in both, one piece shared
    }

    [Fact]
    public void ALayeredPieceDrawsEveryMeshInIdOrderAndOneEdgeModuleWhereExposed()
    {
        var full = ToyHeavy("chestplate", "helmet");
        var bare = ToyHeavy("chestplate");
        var cuirassFull = AssetOf(full, "rigid.cuirass");
        var asm = LayeredLooks.Assembler();
        var bm = LayeredLooks.Base(asm, levelH: false, 0);
        // One cuirass as two meshes (one per covered part, fact 167): drawn whatever order they come in, in id order.
        var torso = asm.MeshLayered(cuirassFull, LayeredLooks.StandIn("plate.torso"), false, lods: [0]);
        var breast = asm.MeshLayered(cuirassFull, LayeredLooks.StandIn("plate.breast"), false, lods: [0]);
        var look = LayeredLooks.Look([cuirassFull]);
        var ab = asm.Assemble(look, bm, [torso, breast], 0, out _, out var sab);
        var ba = asm.Assemble(look, bm, [breast, torso], 0, out _, out var sba);
        Assert.Equal(ab.ComputeHash(), ba.ComputeHash());
        Assert.Equal(sab.Mesh, sba.Mesh);
        Assert.Equal(new[] { -1, 0, 1 }, sab.Mesh.Distinct().OrderBy(m => m).ToArray());
        Assert.Equal(new[] { -1, 0 }, sab.Piece.Distinct().OrderBy(m => m).ToArray());   // both meshes are look piece 0
        Assert.Throws<ArgumentException>(() => asm.Assemble(look, bm, [torso, asm.MeshLayered(cuirassFull, LayeredLooks.StandIn("plate.torso"), false, lods: [0])], 0));

        // An edge-module piece (D177) on the hauberk's collar: drawn bare-necked, not under the great helm.
        var helm = AssetOf(full, "rigid.greathelm").Source!.Instance;
        var collar = TraceUnder("edge.collar", "collar", helm.Cover);
        var hauberkFull = AssetOf(full, "mail.hauberk");
        var module = asm.MeshLayered(hauberkFull, LayeredLooks.StandIn("plate.gorget"), false,
                                     new LayeredPieceInfo { Traces = [collar], EdgeModuleOf = "edge.collar" }, [0]);
        var shell = asm.MeshLayered(hauberkFull, LayeredLooks.StandIn("mail.torso"), false, lods: [0]);
        var under = asm.Assemble(LayeredLooks.Look([hauberkFull]), bm, [shell, module], 0, out _, out var su);
        var exposed = asm.Assemble(LayeredLooks.Look([AssetOf(bare, "mail.hauberk")]), bm, [shell, module], 0, out _, out var se);
        _out.WriteLine($"collar module drawn: under the great helm {su.Mesh.Max()} meshes, bare-necked {se.Mesh.Max()}");
        Assert.Equal(0, su.Mesh.Max());   // the shell only
        Assert.Equal(1, se.Mesh.Max());   // the shell and the collar's module piece
        Assert.True(exposed.Positions.Length > under.Positions.Length);
    }

    [Fact]
    public void ALegacyLooksSourcesNameItsPiecesAsBefore()
    {
        var look = PlayerLookOf(Dress(("chestplate", "heavy", 3), ("gauntlets", "light", 1)));
        Shipped.Value.Assemble(look, BaseOf(look.Build, look.Head), MeshesOf(look), 0, out _, out var s);
        Assert.Equal(s.Mesh, s.Piece);
    }
}
