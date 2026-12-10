using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// The held catalog with one edit of its files (H4): weapon-models.json and the weapon-parts-*.json rows parsed through
/// the real loaders after an in-memory edit, so a fixture (a guard naming the fittings' role, an axe bit with a declared
/// edge) is a ROW, exactly as an author would write it, and never a hand-built spec. Asserts it still loads, so a fixture
/// that breaks a load rule fails as itself, not as a later null.
/// </summary>
internal static class HeldFixtureKit
{
    public static WeaponModelsCatalog Catalog(Action<JsonObject>? models = null, Action<JsonObject>? bladed = null, Action<JsonObject>? shared = null)
    {
        var defs = Path.Combine(Env.Root, "Definitions.JSON");
        var m = JsonNode.Parse(File.ReadAllText(Path.Combine(defs, WeaponModelsCatalog.FileName)))!.AsObject();
        models?.Invoke(m);
        var files = new List<WeaponPartsFile>();
        var notices = new List<string>();
        foreach (var path in Directory.GetFiles(defs, WeaponPartsConfig.FileGlob).OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            var j = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            if (name == "weapon-parts-bladed.json") bladed?.Invoke(j);
            if (name == WeaponPartsConfig.FilePrefix + WeaponPartsConfig.SharedChassis + WeaponPartsConfig.FileSuffix) shared?.Invoke(j);
            var (f, n) = WeaponPartsConfig.ParseFile(name, j.ToJsonString());
            files.Add(f);
            notices.AddRange(n);
        }
        var cat = WeaponModelsCatalog.Parse(m.ToJsonString(), new WeaponPartsConfig { Files = files, Notices = notices });
        Assert.True(cat.GrammarAvailable, cat.GrammarWarning);
        return cat;
    }

    /// <summary>The detail library with one edit of gear-details.weapons.json (the held rows), parsed through the real
    /// loader; asserts it still loads.</summary>
    public static GearDetailsConfig DetailsWithWeapons(Action<JsonObject> weapons)
    {
        var defs = Path.Combine(Env.Root, "Definitions.JSON");
        string? Read(string name) => File.Exists(Path.Combine(defs, name)) ? File.ReadAllText(Path.Combine(defs, name)) : null;
        var w = JsonNode.Parse(Read(GearDetailsConfig.WeaponsFileName)!)!.AsObject();
        weapons(w);
        var (cfg, warning, _) = GearDetailsConfig.Parse(Read(GearDetailsConfig.FileName)!, Read(GearDetailsConfig.ArmorFileName), w.ToJsonString(),
                                                        DetailLintContext.FromRoot(Env.Root, null));
        Assert.True(cfg is not null, warning);
        return cfg!;
    }

    public static HeldSpec Compose(HeldKey key, WeaponModelsCatalog weapons, GearDetailsConfig? details = null)
        => HeldGrammar.Compose(key, weapons, details ?? HeldBuildKit.Details, Env.Rows, HeldBuildKit.Palette);

    /// <summary>sword_1h at a tier, as the shipped ladder draws it (steel, crescent, style 3, two-hand span).</summary>
    public static HeldKey Sword(int tier, string form = "longsword", string sign = "crescent", string material = "steel")
        => new("sword_1h", form, HeldGrammar.GripSpanTwo, tier, "", sign, material, 3, false);

    /// <summary>The part id of every output vertex of a level (its recipe part's id, base or module).</summary>
    public static string[] PartIds(HeldLevelSide side)
        => side.VertexPart.Select(pi => side.Parts[pi].Chart.PartId).ToArray();
}

/// <summary>
/// H4 (PLAN row H4, "VS3w, widened"; PLAN_DELTA rev 3 sections 2-3): the held builder's second pass, judged on fixture
/// ROWS and text gates. Each case prints the numbers it judges (one bracketed line each) and holds them against a threshold
/// fixed before anything was measured.
/// </summary>
public sealed class HeldRepresentativesTests(ITestOutputHelper output)
{
    // ---- request WE/data-4: a wrap says how many windings it has --------------------------------------------------

    [Fact]
    public void AWrapRowSaysItsWindings()
    {
        // The rule, on rows: absent is one; 1 and 2 are drawn; anything else is one winding with a problem line.
        Assert.Equal(1, DetailBuilder.WrapWindingsOf(JsonNode.Parse("""{ "pitch": 0.01 }""")!.AsObject(), 2, out var p1));
        Assert.Null(p1);
        Assert.Equal(2, DetailBuilder.WrapWindingsOf(JsonNode.Parse("""{ "pitch": 0.01, "windings": 2 }""")!.AsObject(), 2, out var p2));
        Assert.Null(p2);
        Assert.Equal(1, DetailBuilder.WrapWindingsOf(JsonNode.Parse("""{ "pitch": 0.01, "windings": 3 }""")!.AsObject(), 2, out var p3));
        Assert.Contains("windings 3", p3);

        // The mesh: steel_longsword's T2 wrap (the `spiral` row) rewritten three ways. A pitch alone (the shipped
        // crisscross row's shape, which the old inference wound both ways) draws ONE strip; `windings: 2` two, crossed;
        // `windings: 3` one strip and one notice naming the row.
        (int W, int X, IReadOnlyList<string> Notices) Strips(string row)
        {
            var details = HeldFixtureKit.DetailsWithWeapons(w => w["modules"]!["w.wrap"]!["variants"]!["spiral"] = JsonNode.Parse(row));
            var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(2), HeldBuildKit.Weapons, details);
            HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
            var ids = HeldFixtureKit.PartIds(rep.Side!).Where(id => id.Contains(".w.wrap.", StringComparison.Ordinal)).Distinct().ToArray();
            return (ids.Count(id => id.EndsWith(".w", StringComparison.Ordinal)), ids.Count(id => id.EndsWith(".x", StringComparison.Ordinal)), rep.Notices);
        }
        var alone = Strips("""{ "pitch": 0.008 }""");
        var two = Strips("""{ "pitch": 0.008, "windings": 2 }""");
        var three = Strips("""{ "pitch": 0.008, "windings": 3 }""");
        output.WriteLine($"[heldwrap] pitch alone: {alone.W} wound, {alone.X} crossed; windings 2: {two.W} wound, {two.X} crossed; windings 3: {three.W} wound, {three.X} crossed, notices {three.Notices.Count(n => n.Contains("windings", StringComparison.Ordinal))}");
        Assert.True(alone.W > 0 && alone.X == 0, $"a pitch alone draws one winding (wound {alone.W}, crossed {alone.X})");
        Assert.True(two.W > 0 && two.X == two.W, $"windings 2 draws both ways (wound {two.W}, crossed {two.X})");
        Assert.True(three.W > 0 && three.X == 0, $"windings 3 draws one winding (wound {three.W}, crossed {three.X})");
        Assert.Contains(three.Notices, n => n.Contains("variant 'spiral'", StringComparison.Ordinal) && n.Contains("windings 3", StringComparison.Ordinal));
        Assert.DoesNotContain(alone.Notices, n => n.Contains("windings", StringComparison.Ordinal));
    }

    // ---- roles to colours through the colourway ------------------------------------------------------------------

    /// <summary>The fixture: sword_1h's guard and pommel name the fittings' COLOUR ROLE (accentMetal), the blade takes
    /// the <c>field</c> role. H6 wrote the shipped row this way (request H6-5), so the fixture now only pins the two
    /// fittings cells the case is about, whatever a later row does to the rest.</summary>
    private static void FittingsRole(JsonObject bladed)
    {
        var s = bladed["classes"]!["sword_1h"]!["surfaces"]!.AsObject();
        s["guard"] = "accentMetal";
        s["pommel"] = "accentMetal";
    }

    [Fact]
    public void TheGuardAndPommelTakeTheFittingsRoleWhileTheBladeTakesTheField()
    {
        var weapons = HeldFixtureKit.Catalog(bladed: FittingsRole);
        var palette = HeldBuildKit.Palette;
        var cw = palette.ColourwayFor("steel");
        foreach (var tier in new[] { 2, 3 })
        {
            var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier), weapons);
            Assert.True(spec.Notices.Count == 0, string.Join("\n", spec.Notices));
            var notices = new List<string>();
            var plan = HeldBuilder.Plan.Of(spec, spec.Parts, "", HeldBuildKit.Cfg, palette, HeldBuildKit.Muted, notices, HeldBuildKit.Details, weapons);
            Assert.True(notices.Count == 0, string.Join("\n", notices));
            string RoleOf(string slot) => plan.Defs[spec.Parts.Select((p, i) => (p, i)).First(x => x.p.Slot == slot).i].Swatch;
            Assert.Equal("accentMetal", RoleOf("guard"));
            Assert.Equal("accentMetal", RoleOf("pommel"));
            Assert.Equal("field", RoleOf("blank"));
            var fit = LookColor.FromHex(cw["accentMetal"]!.Albedo);
            var field = LookColor.FromHex(cw["field"]!.Albedo);
            var guard = plan.Swatches["accentMetal"].Srgb;
            var blade = plan.Swatches["field"].Srgb;
            var band = palette.ValueBands[HeldBuilder.HeldBand];
            static string Hex(Color c) => string.Create(CultureInfo.InvariantCulture, $"#{(int)Math.Round(c.R * 255):X2}{(int)Math.Round(c.G * 255):X2}{(int)Math.Round(c.B * 255):X2}");
            Assert.Equal(fit.ScaleValue(band).ToHex().ToUpperInvariant(), Hex(guard).ToUpperInvariant());
            Assert.Equal(field.ScaleValue(band).ToHex().ToUpperInvariant(), Hex(blade).ToUpperInvariant());
            // Differ by ROLE: another material (the derived contrasting fitting), so another hue; never the blade a step darker.
            var gm = HeldBuilder.MaterialOfRole("accentMetal", spec, palette);
            var bm = HeldBuilder.MaterialOfRole("field", spec, palette);
            var gl = LookColor.FromHex(Hex(guard)).ToLch();
            var bl = LookColor.FromHex(Hex(blade)).ToLch();
            var dh = Math.Abs(((gl.H - bl.H) % 360 + 540) % 360 - 180);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[heldrole] T{tier} guard+pommel accentMetal={gm} {Hex(guard)} (L {gl.L:0.0} C {gl.C:0.0} h {gl.H:0}) blade field={bm} {Hex(blade)} (L {bl.L:0.0} C {bl.C:0.0} h {bl.H:0}); hue apart {dh:0} deg; guard glints {HeldBuilder.GlintOf("accentMetal", spec, palette)}"));
            Assert.NotEqual(bm, gm);
            Assert.True(dh >= 20, $"the fittings' role differs from the field by hue, not darkness alone (hue apart {dh:0} deg)");
            Assert.True(HeldBuilder.GlintOf("accentMetal", spec, palette), "a bare-metal fitting role takes the grade's glint");
        }
        // The shipped row: before H6 its guard and pommel were `trim` (the blade's hue a value step darker, darkness only);
        // H6's rows wrote the roles above, so the shipped T2 guard and blade now bake the fixture's own two swatches.
        var shipped = HeldBuildKit.Compose(HeldFixtureKit.Sword(2));
        var sp = HeldBuilder.Plan.Of(shipped, shipped.Parts, "", HeldBuildKit.Cfg, palette, HeldBuildKit.Muted, [], HeldBuildKit.Details, HeldBuildKit.Weapons);
        var t = sp.Swatches["accentMetal"].Srgb;
        var b = sp.Swatches["field"].Srgb;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[heldrole] shipped T2 guard accentMetal ({t.R:0.000},{t.G:0.000},{t.B:0.000}) against blade field ({b.R:0.000},{b.G:0.000},{b.B:0.000})"));
        var fixture2 = HeldFixtureKit.Compose(HeldFixtureKit.Sword(2), weapons);
        var fp = HeldBuilder.Plan.Of(fixture2, fixture2.Parts, "", HeldBuildKit.Cfg, palette, HeldBuildKit.Muted, [], HeldBuildKit.Details, weapons);
        Assert.Equal(fp.Swatches["accentMetal"].Srgb, t);
        Assert.Equal(fp.Swatches["field"].Srgb, b);
    }

    [Fact]
    public void EveryShippedSurfaceWordBakesTheColourItBakedBeforeTheColourway()
    {
        // The held words' old table (pre-H4 HeldBuilder.SwatchOf, written out here once as the reference): body, trim and
        // hum the item's material (trim x trimValue), grip and leather "leather", haft "wood_dark"; then the HELD band.
        var palette = HeldBuildKit.Palette;
        var band = palette.ValueBands[HeldBuilder.HeldBand];
        var spec = HeldBuildKit.Compose(HeldFixtureKit.Sword(1));
        var words = new[] { "body", "trim", "hum", "grip", "leather", "haft" };
        var checkedCount = 0;
        var moved = new List<string>();
        foreach (var material in palette.Materials.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var s = spec with { Key = spec.Key with { Material = material } };
            foreach (var w in words)
            {
                var oldMaterial = w switch { "grip" or "leather" => "leather", "haft" => "wood_dark", _ => material };
                var oldColour = LookColor.FromHex(palette.Materials[oldMaterial].Hex);
                if (w == "trim") oldColour = oldColour.ScaleValue(palette.TrimValue);
                var old = oldColour.ScaleValue(band).ToHex();
                var (rc, _, _) = HeldBuilder.RoleColourOf(w, s, palette);
                Assert.NotNull(rc);
                var now = LookColor.FromHex(rc!.Albedo).ScaleValue(band).ToHex();
                checkedCount++;
                if (!string.Equals(old, now, StringComparison.OrdinalIgnoreCase)) moved.Add($"{material}/{w}: {old} -> {now}");
                Assert.Equal(oldMaterial, HeldBuilder.MaterialOfRole(w, s, palette));
                // And the GLINT each word had (pre-H4: GearGrammar.GlintMask of the word itself, so hum, which is not a
                // surfaceRoles word, never glinted; rv-S2.H4 finding 6): the colourway changes colours, never the glint.
                Assert.True(GearGrammar.GlintMask(w) == HeldBuilder.GlintOf(w, s, palette), $"{material}/{w}: the glint moved from {GearGrammar.GlintMask(w)}");
            }
        }
        output.WriteLine($"[heldrole] {checkedCount} material x word swatches read through the colourway; {moved.Count} moved{(moved.Count > 0 ? ": " + string.Join("; ", moved.Take(12)) : "")}");
        // Threshold fixed before measuring: no shipped word's swatch moves by more than one 8-bit step in any channel (the
        // colourway rounds its role to a hex before the HELD band, the old table did not).
        foreach (var line in moved)
        {
            var parts = line.Split(' ');
            var a = LookColor.FromHex(parts[^3]);
            var c = LookColor.FromHex(parts[^1]);
            Assert.True(Math.Abs(a.R - c.R) * 255 <= 1.01 && Math.Abs(a.G - c.G) * 255 <= 1.01 && Math.Abs(a.B - c.B) * 255 <= 1.01, line);
        }
    }

    // ---- the tier crease on any loft with a declared edge --------------------------------------------------------

    /// <summary>The axe-bit fixture: sword_1h's guard at T1-T3 is a block with a BIT, a loft that declares the blade
    /// edges (edge.blade.L, edge.blade.R) and hosts no point kind. As rows.</summary>
    private static void AxeBit(JsonObject bladed)
    {
        bladed["kinds"]!["guard.bit"] = JsonNode.Parse("""
        {
          "consumes": "point.hilt", "seat": 0.004,
          "publishes": ["face.root", "point.quillon.L", "point.quillon.R", "face.guard.+", "face.guard.-", "edge.blade.L", "edge.blade.R"],
          "anchors": { "face.root": [0.5, 0, 0], "point.quillon.L": [0, 0, -0.5], "point.quillon.R": [0, 0, 0.5], "face.guard.+": [0, 0.5, 0], "face.guard.-": [0, -0.5, 0] },
          "parts": [
            { "id": "block", "kind": "slab", "center": [0, 0, 0], "half": [0.5, 0.5, 0.12], "bevel": 0.15 },
            { "id": "bit", "kind": "loft", "ctrl": [[0, 0, 0.05], [0, 0, 0.5]], "prof": [[0, 0.4, 0.15], [1, 0.2, 0.3]], "caps": ["flat", "round"] }
          ],
          "elaboration": 1
        }
        """);
        bladed["classes"]!["sword_1h"]!["ladder"] = JsonNode.Parse("""{ "guard": { "1": "bit", "2": "bit", "3": "bit" } }""");
    }

    /// <summary>Vertices of the named part that share a position with another of its vertices whose normal differs by more
    /// than <paramref name="deg"/> degrees: the split copies a crease makes (a seam copy keeps its normal).</summary>
    internal static int CreaseSplits(PeopleArrays a, HeldLevelSide side, Func<string, bool> part, double deg = 3)
    {
        var ids = HeldFixtureKit.PartIds(side);
        var byPos = new Dictionary<(long, long, long), List<Vector3>>();
        var p = a.Core.Positions;
        var n = a.Core.Normals;
        for (var v = 0; v < p.Length; v++)
        {
            // Only the section's crease lines (the ridge at local z 0, the edges at local y 0) inside the part, away from
            // its end caps: the mesher's own cap creases are split at every tier and are not the tier's crease.
            var loc = side.Local[v].L;
            var onLine = (MathF.Abs(loc.Z) < 1e-4f && MathF.Abs(loc.Y) > 0.5f) || (MathF.Abs(loc.Y) < 1e-4f && MathF.Abs(loc.Z) > 0.5f);
            if (!part(ids[v]) || !onLine || side.S[v] <= 1e-3f || side.S[v] >= 1 - 1e-3f) continue;
            var k = ((long)Math.Round(p[v].X * 1e6), (long)Math.Round(p[v].Y * 1e6), (long)Math.Round(p[v].Z * 1e6));
            (byPos.TryGetValue(k, out var l) ? l : byPos[k] = []).Add(n[v]);
        }
        var cos = Math.Cos(deg * Math.PI / 180);
        return byPos.Values.Count(l => l.Count > 1 && l.Any(x => l.Any(y => x.Normalized().Dot(y.Normalized()) < cos)));
    }

    [Fact]
    public void AnAxeBitFixtureGetsTheTierCrease()
    {
        var weapons = HeldFixtureKit.Catalog(bladed: AxeBit);
        var counts = new Dictionary<int, int>();
        foreach (var tier in new[] { 2, 3 })
        {
            var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier), weapons);
            Assert.Contains(spec.Parts, x => x.Slot == "guard" && x.Kind == "bit");
            var v = HeldBuilder.BuildV(spec, weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
            var bitId = spec.Parts.First(x => x.Kind == "bit" && (string?)x.Part["kind"] == "loft").Id;
            counts[tier] = CreaseSplits(v, rep.Side!, id => id == bitId);
            output.WriteLine($"[heldcrease] axe-bit fixture T{tier} ({TierQuality.Word("w.crease", tier, HeldBuildKit.Details)}): {counts[tier]} split positions on the bit; notices {rep.Notices.Count}");
            foreach (var line in rep.Notices) output.WriteLine("  " + line);
        }
        // T2's rung draws no crease; T3's draws the ridge, on the bit as on a blade (fixed before measuring: at least one
        // split position per station run, so well above zero).
        Assert.Equal(0, counts[2]);
        Assert.True(counts[3] >= 8, $"the T3 bit carries the ridge crease ({counts[3]} split positions)");
    }

    // ---- the cartouche frame seats on its stamp ------------------------------------------------------------------

    /// <summary>
    /// Where the stamp is DRAWN (the people shader's contract, PeopleShaders.HeldSignFragment, fed by the lab's
    /// CartoucheOf, the one consumer today): in the cartouche part's chart, u at the middle of its field record's u span
    /// (a full-chart record: u 0, theta 0, the +N flat) and v at the middle of [s0, s1] times the part's straight
    /// control length; the chart's own v is the part's axis s times its LOD0 trace length, so the stamp's s on the part is
    /// that v over the trace length. Returned with that s, on the part's own surface.
    /// </summary>
    internal static (Vector3 P, float S, float SMid) StampCentre(HeldSpec spec, HeldBuilder.HeldGeometry geo, WeaponModelsCatalog weapons)
    {
        var cart = spec.Anchors.Cartouche;
        var pi = CartouchePart(spec);
        var ctrl = (JsonArray)spec.Parts[pi].Part["ctrl"]!;
        static Vector3 V(JsonNode? n) => n is JsonArray c ? new Vector3((float)c[0]!.GetValue<double>(), (float)c[1]!.GetValue<double>(), (float)c[2]!.GetValue<double>()) : Vector3.Zero;
        var straight = (V(ctrl[^1]) - V(ctrl[0])).Length();
        var notices = new List<string>();
        var plan = HeldBuilder.Plan.Of(spec, spec.Parts, "", HeldBuildKit.Cfg, HeldBuildKit.Palette, HeldBuildKit.Muted, notices, HeldBuildKit.Details, weapons);
        var chart = plan.ChartScales(weapons.Cells.Select(c => (float)c).ToArray(), HeldBuildKit.Cfg, null, HeldBuildKit.Details, HeldBuilder.DrawnTier(spec.Key))[pi];
        var sMid = (cart.S0 + cart.S1) / 2f;
        var s = (float)(sMid * straight / chart.Length);
        var loft = (BodyGeometry.LoftShape)geo.Shapes[pi];
        var sec = loft.SectionAt(s);
        return (sec.Center + sec.Frame.N * sec.A, s, sMid);
    }

    /// <summary>The index of the chassis cartouche's part among the spec's parts (the lab's CartoucheOf rule).</summary>
    internal static int CartouchePart(HeldSpec spec)
    {
        var cart = spec.Anchors.Cartouche;
        return spec.Parts.Select((p, i) => (p, i)).First(x => x.p.Id == cart.Part || x.p.Id.StartsWith(cart.Part + ".", StringComparison.Ordinal) || x.p.Slot == cart.Part).i;
    }

    [Fact]
    public void TheCartoucheFrameSitsOnItsStamp()
    {
        foreach (var tier in new[] { 3, 4 })
            foreach (var sign in new[] { "crescent", "jagged" })
            {
                var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier, sign: sign), HeldBuildKit.Weapons);
                var meshes = HeldBuilder.Build(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);
                var geo = HeldBuildKit.Geometry(spec);
                var (stamp, sStamp, sMid) = StampCentre(spec, geo, HeldBuildKit.Weapons);
                var side = meshes.Side0!;
                var ids = HeldFixtureKit.PartIds(side);
                var pos = meshes.Lod0.Core.Positions;
                var cart = spec.Anchors.Cartouche;
                var pi = CartouchePart(spec);
                var sec = ((BodyGeometry.LoftShape)geo.Shapes[pi]).SectionAt((cart.S0 + cart.S1) / 2f);
                // The frame on the stamp's face (edge.cartouche.0, the +N flat), read where it is a SOLID: at V. W9 (request
                // H4-4, review2 N-S2-8; request W9-2 item 5) made the roll relief at V only and film at LOD0, so LOD0 holds
                // no frame vertex any more (its frame is the roll's painted record there); V's frame is the same roll on
                // the same anchor, in the same item frame, so where it sits against the stamp is what this case measures.
                var vBuilt = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, out var vReport, HeldBuildKit.Palette, HeldBuildKit.Muted);
                var vIds = HeldFixtureKit.PartIds(vReport.Side!);
                var vPos = vBuilt.Core.Positions;
                var frame = Enumerable.Range(0, vPos.Length).Where(v => vIds[v].Contains(".roll.edge.cartouche.0.", StringComparison.Ordinal)).Select(v => vPos[v]).ToList();
                Assert.True(frame.Count > 0, $"T{tier} {sign}: no frame vertex on edge.cartouche.0 at V");
                Vector2 Plane(Vector3 q) => new((q - sec.Center).Dot(sec.Frame.T), (q - sec.Center).Dot(sec.Frame.B));
                var sp = Plane(stamp);
                var xs = frame.Select(q => Plane(q).X).ToList();
                var ys = frame.Select(q => Plane(q).Y).ToList();
                // The frame's centre is the middle of its extent in the blade's plane (along and across), not the mean of
                // its vertices: a roll's stations are not evenly spaced round its loop, so a vertex mean leans toward the
                // denser side whatever the loop's place.
                var cp = new Vector2((xs.Min() + xs.Max()) / 2, (ys.Min() + ys.Max()) / 2);
                // The region the stamp is drawn in (HeldBuilder.StampRegionOf: the cartouche part's own field byte). It
                // must be a full-chart field record (u middle 0, the +N flat), or the shader draws no stamp at all. The
                // lab's nearest-vertex read is printed beside it (request H4-2: it found no region at T4).
                var ctrl = (JsonArray)spec.Parts[pi].Part["ctrl"]!;
                static Vector3 V3(JsonNode? n) => n is JsonArray c ? new Vector3((float)c[0]!.GetValue<double>(), (float)c[1]!.GetValue<double>(), (float)c[2]!.GetValue<double>()) : Vector3.Zero;
                var (a0, a1) = (V3(ctrl[0]), V3(ctrl[^1]));
                var onLine = a0 + (a1 - a0) * (0.5f * (cart.S0 + cart.S1));
                var c3 = meshes.Lod0.Custom3;
                var labIdx = Enumerable.Range(0, pos.Length).OrderBy(i => (pos[i] - onLine).LengthSquared()).Take(24).Select(i => c3[4 * i])
                                       .GroupBy(b => b).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
                var idx = HeldBuilder.StampRegionOf(meshes.Lod0, side, spec);
                var region = idx < meshes.Regions.Count ? meshes.Regions[idx] : null;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[heldcartouche] T{tier} {sign}: the stamp's region {idx}: {(region is null ? "NONE" : $"{region.Kind} {region.PatternOrMotif}, full chart {InkRegions.IsEverywhere(region)}")}; the lab's nearest-vertex read: {labIdx}"));
                Assert.True(region is not null && InkRegions.IsEverywhere(region), $"T{tier} {sign}: the stamp has a full-chart field region to be drawn in (byte {idx})");
                var width = Math.Max(xs.Max() - xs.Min(), ys.Max() - ys.Min());
                var off = (cp - sp).Length();
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[heldcartouche]   frame extent along {xs.Min():0.0000}..{xs.Max():0.0000} across {ys.Min():0.0000}..{ys.Max():0.0000} n {frame.Count} ids {string.Join(",", Enumerable.Range(0, vPos.Length).Where(v => vIds[v].Contains(".roll.edge.cartouche.0.", StringComparison.Ordinal)).Select(v => vIds[v]).Distinct().Take(6))} (at V)"));
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[heldcartouche] T{tier} {sign}: stamp at s {sStamp:0.0000} (the cartouche's mid s {sMid:0.0000}); frame centre ({cp.X:0.0000},{cp.Y:0.0000}) stamp ({sp.X:0.0000},{sp.Y:0.0000}) along/across the blade, off {off:0.0000} of width {width:0.0000} = {off / width:0.000} (cap 0.10)"));
                Assert.True(off <= 0.10 * width, $"T{tier} {sign}: the frame's centre is {off / width:0.000} of its width off the stamp");
            }
    }

    // ---- the joint metric (H4): the guard's block-arm joint at near and V ----------------------------------------

    /// <summary>The near rung's scale (PeopleLab.Weapons' broadside near camera: the eye lens, 58.72 degrees vertical,
    /// 1.6 tiles away, on the 1080-px frame): 1080 / (2 x 1.6 x tan 29.36 deg) = 600 px per tile.</summary>
    public const double NearPxPerTile = 600.0;

    /// <summary>The joint metric's thresholds, written BEFORE anything was measured (PLAN row H4's proposal; H7 judges the
    /// T4 longsword against them and decides H4b, the V-only fuse): the notch where block and arm meet at most 1 px at
    /// near, and the contact shade darkening the joint band at least 10% against the faces 8-16 px away.</summary>
    public const double NotchMaxPx = 1.0, DarkeningMin = 0.10, FaceNearPx = 8, FaceFarPx = 16, BandPx = 2;

    /// <summary>
    /// The joint metric of one guard at one level (H4's done-when; H7 reads it): the guard's own vertices, its block
    /// (the kind's first part) and its arms (every other part). At each of the block's two ends across the guard (its
    /// least and greatest z, where the arms meet it):
    /// <list type="bullet">
    /// <item><b>notch</b>: on the broadside outline (seen from +Y, as the near camera sees the item: the outline's top and
    /// bottom in x per z column, rasterised at <see cref="NearPxPerTile"/>), within <see cref="FaceNearPx"/> columns either
    /// side of the joint, the deepest VALLEY of the outline (below the highest outline on both its sides), px;</item>
    /// <item><b>darkening</b>: the contact shade as drawn (<see cref="Darkening"/>): on the arm's side of the joint, 1
    /// minus the guard's interpolated AO within <see cref="BandPx"/> of it over that <see cref="FaceNearPx"/> to
    /// <see cref="FaceFarPx"/> from it.</item>
    /// </list>
    /// The larger notch and the smaller darkening of the two ends are reported. A guard of one part has no joint.
    /// </summary>
    /// <summary>
    /// The vertex AO (COLOR.a, where the mesher's AO and the contact shade are) AS DRAWN on a plane across the mesh: the
    /// mean of the AO interpolated at every crossing of the plane <paramref name="axis"/> = <paramref name="at"/> by an edge of
    /// a triangle whose three corners are in <paramref name="set"/>. WHY NOT A MEAN OF VERTICES: at LOD0 a grip's vertex
    /// rings are several px apart and its last ring is buried in the guard, so a vertex band near a joint can be empty or
    /// the same ring as the faces 8-16 px away; the shader interpolates the AO across the triangle, and this reads that.
    /// </summary>
    internal static double? AoOnPlane(PeopleArrays a, HashSet<int> set, Func<Vector3, float> axis, double at)
    {
        var pos = a.Core.Positions;
        var col = a.Core.Colors;
        var ix = a.Core.IndicesCcw;
        double sum = 0;
        var n = 0;
        for (var t = 0; t + 2 < ix.Length; t += 3)
        {
            if (!set.Contains(ix[t]) || !set.Contains(ix[t + 1]) || !set.Contains(ix[t + 2])) continue;
            for (var e = 0; e < 3; e++)
            {
                int i = ix[t + e], j = ix[t + (e + 1) % 3];
                double pi = axis(pos[i]), pj = axis(pos[j]);
                if ((pi - at) * (pj - at) > 0 || Math.Abs(pj - pi) < 1e-12) continue;
                var f = (at - pi) / (pj - pi);
                sum += col[i].A + (col[j].A - col[i].A) * f;
                n++;
            }
        }
        return n == 0 ? null : sum / n;
    }

    /// <summary>The darkening of a joint as drawn: 1 minus the mean <see cref="AoOnPlane"/> over the band (planes 0.5 to
    /// <see cref="BandPx"/> px from the joint) over its mean over the faces (<see cref="FaceNearPx"/> to
    /// <see cref="FaceFarPx"/> px), on the side the sign of <paramref name="dir"/> points to.</summary>
    internal static double? Darkening(PeopleArrays a, HashSet<int> set, Func<Vector3, float> axis, double joint, double dir)
    {
        var px = 1.0 / NearPxPerTile;
        double? Mean(IEnumerable<double> ds)
        {
            var v = ds.Select(d => AoOnPlane(a, set, axis, joint + dir * d * px)).Where(x => x is not null).Select(x => x!.Value).ToList();
            return v.Count == 0 ? null : v.Average();
        }
        var band = Mean([0.5, 1.0, 1.5, BandPx]);
        var faces = Mean(Enumerable.Range(0, 5).Select(k => FaceNearPx + (FaceFarPx - FaceNearPx) * k / 4.0));
        return band is null || faces is null || faces <= 0 ? null : 1 - band.Value / faces.Value;
    }

    /// <summary>One guard's joint readings at one level, under BOTH definitions the first pass wrote (rv-S2.H4 finding 1):
    /// the valley notch and the as-drawn darkening (the second definitions, reported since t9/t11), and the chord notch
    /// and the vertex-mean darkening (the first, t6). Both are printed so the choice of definition is a recorded decision
    /// (request H4-5, to H7 or the owner), never a silent re-measurement.</summary>
    internal sealed record JointReading(double NotchValleyPx, double NotchChordPx, double DarkeningDrawn, double DarkeningVertexMean);

    internal static JointReading? JointMetric(PeopleArrays a, HeldLevelSide side, HeldSpec spec)
    {
        var guard = spec.Parts.Where(p => p.Slot == "guard").Select(p => p.Id).ToList();
        if (guard.Count < 2) return null;
        var ids = HeldFixtureKit.PartIds(side);
        var pos = a.Core.Positions;
        var mine = Enumerable.Range(0, pos.Length).Where(v => guard.Contains(ids[v])).ToList();
        var block = mine.Where(v => ids[v] == guard[0]).ToList();
        if (block.Count == 0) return null;
        var ix = a.Core.IndicesCcw;
        var set = mine.ToHashSet();
        var px = 1.0 / NearPxPerTile;
        var z0 = mine.Min(v => pos[v].Z) - 4 * px;
        var z1 = mine.Max(v => pos[v].Z) + 4 * px;
        var cols = (int)Math.Ceiling((z1 - z0) / px);
        var top = new double[cols];
        var bot = new double[cols];
        Array.Fill(top, double.NaN);
        Array.Fill(bot, double.NaN);
        // Rasterise the guard's triangles onto (z, x): per column centre, the x span each triangle covers there.
        for (var t = 0; t + 2 < ix.Length; t += 3)
        {
            int i0 = ix[t], i1 = ix[t + 1], i2 = ix[t + 2];
            if (!set.Contains(i0) || !set.Contains(i1) || !set.Contains(i2)) continue;
            var P = new[] { pos[i0], pos[i1], pos[i2] };
            var c0 = (int)Math.Floor((P.Min(q => q.Z) - z0) / px);
            var c1 = (int)Math.Ceiling((P.Max(q => q.Z) - z0) / px);
            for (var c = Math.Max(0, c0); c <= Math.Min(cols - 1, c1); c++)
            {
                var z = z0 + (c + 0.5) * px;
                double? lo = null, hi = null;
                for (var e = 0; e < 3; e++)
                {
                    var (p, q) = (P[e], P[(e + 1) % 3]);
                    if ((p.Z - z) * (q.Z - z) > 0 || Math.Abs(q.Z - p.Z) < 1e-12) continue;
                    var x = p.X + (q.X - p.X) * (z - p.Z) / (q.Z - p.Z);
                    lo = lo is null ? x : Math.Min(lo.Value, x);
                    hi = hi is null ? x : Math.Max(hi.Value, x);
                }
                if (lo is null) continue;
                top[c] = double.IsNaN(top[c]) ? hi!.Value : Math.Max(top[c], hi!.Value);
                bot[c] = double.IsNaN(bot[c]) ? lo.Value : Math.Min(bot[c], lo.Value);
            }
        }
        double notch = 0, chord = 0, dark = double.PositiveInfinity, darkMean = double.PositiveInfinity;
        foreach (var zj in new[] { block.Min(v => pos[v].Z), block.Max(v => pos[v].Z) })
        {
            var cj = (int)Math.Round((zj - z0) / px - 0.5);
            var w = (int)FaceNearPx;
            if (cj - w < 0 || cj + w >= cols || double.IsNaN(top[cj - w]) || double.IsNaN(top[cj + w])) continue;
            // THE FIRST DEFINITION (t6, kept and printed beside the second; rv-S2.H4 finding 1): the deepest dip of each
            // outline under the CHORD between the columns FaceNearPx either side of the joint. It reads a designed step
            // up from the block to a taller arm as a notch (the lunate's 14.8 px), which is why the second exists; which
            // one H7 judges by is request H4-5's decision, not this test's.
            for (var c = cj - w + 1; c < cj + w; c++)
            {
                if (double.IsNaN(top[c])) { chord = double.PositiveInfinity; continue; }
                var f = (c - (cj - w)) / (2.0 * w);
                var chordTop = top[cj - w] + (top[cj + w] - top[cj - w]) * f;
                var chordBot = bot[cj - w] + (bot[cj + w] - bot[cj - w]) * f;
                chord = Math.Max(chord, Math.Max(chordTop - top[c], bot[c] - chordBot) / px);
            }
            // The first darkening (t6): 1 minus the mean vertex AO of the guard vertices within BandPx of the joint over
            // the mean of those FaceNearPx to FaceFarPx from it, on both sides.
            var bandV = mine.Where(v => Math.Abs(pos[v].Z - zj) <= BandPx * px).Select(v => (double)a.Core.Colors[v].A).ToList();
            var facesV = mine.Where(v => Math.Abs(pos[v].Z - zj) is var d && d >= FaceNearPx * px && d <= FaceFarPx * px)
                             .Select(v => (double)a.Core.Colors[v].A).ToList();
            if (bandV.Count > 0 && facesV.Count > 0) darkMean = Math.Min(darkMean, 1 - bandV.Average() / facesV.Average());
            // A NOTCH is a valley: the outline dipping below what stands on BOTH sides of it (the depth water would
            // stand in it: min of the highest outline to its left and to its right, minus its own), so a plain step
            // up from the block to a taller arm, which is the guard's design, reads 0 and a V cut between them reads
            // its depth. Each outline (top: the greatest x, bottom: the least, mirrored) separately.
            for (var c = cj - w; c <= cj + w; c++)
                if (double.IsNaN(top[c])) notch = double.PositiveInfinity;
            if (double.IsPositiveInfinity(notch)) continue;
            foreach (var o in new[] { top, bot.Select(x => -x).ToArray() })
                for (var c = cj - w + 1; c < cj + w; c++)
                {
                    var left = Enumerable.Range(cj - w, c - (cj - w) + 1).Max(k => o[k]);
                    var right = Enumerable.Range(c, cj + w - c + 1).Max(k => o[k]);
                    notch = Math.Max(notch, (Math.Min(left, right) - o[c]) / px);
                }
            // The arm's side of the joint (away from the block's centre), as drawn.
            var outward = zj >= block.Average(v => pos[v].Z) ? 1.0 : -1.0;
            if (Darkening(a, set, q => q.Z, zj, outward) is { } dj) dark = Math.Min(dark, dj);
        }
        static double Nan(double x) => double.IsPositiveInfinity(x) ? double.NaN : x;
        return new JointReading(notch, chord, Nan(dark), Nan(darkMean));
    }

    [Fact]
    public void TheJointMetricIsPrintedForEveryGuard()
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"[heldjoint] thresholds (fixed before measuring, for H7 and H4b): notch <= {NotchMaxPx:0.0} px at near; darkening >= {DarkeningMin:0%} (band {BandPx} px, faces {FaceNearPx}-{FaceFarPx} px; near {NearPxPerTile} px/tile)"));
        var printed = 0;
        var flipCount = 0;
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            var spec = HeldBuildKit.Compose(HeldFixtureKit.Sword(tier));
            var guard = string.Join("+", spec.Parts.Where(p => p.Slot == "guard").Select(p => p.Kind).Distinct());
            var lod0 = HeldBuildKit.Build(spec.Key);
            var (v, rep) = HeldBuildKit.BuildV(spec.Key);
            foreach (var (level, arrays, side) in new[] { ("near(LOD0)", lod0.Lod0, lod0.Side0!), ("V", v, rep.Side!) })
            {
                var m = JointMetric(arrays, side, spec);
                if (m is not { } j)
                {
                    output.WriteLine($"[heldjoint] T{tier} guard.{guard} {level}: one part, no joint");
                    printed++;
                    continue;
                }
                // Both definitions, each against the same thresholds (rv-S2.H4 finding 1). "valley/drawn" is the second
                // pair (what the first pass's RESULT reported); "chord/vertex-mean" the first (t6). A verdict that the two
                // disagree on is marked FLIPS, so H7 sees exactly where the choice of definition decides it.
                static string Flags(double notch, double dark) => (notch <= NotchMaxPx ? "" : " notch-over") + (double.IsNaN(dark) || dark >= DarkeningMin ? "" : " shade-under");
                var second = Flags(j.NotchValleyPx, j.DarkeningDrawn);
                var first = Flags(j.NotchChordPx, j.DarkeningVertexMean);
                var flips = new List<string>();
                // The notch threshold is written AT NEAR (the V notch is printed for H7, flagged as before, but judged by no
                // threshold), so only a near notch can flip a verdict; the darkening floor holds at both levels.
                if (level.StartsWith("near", StringComparison.Ordinal) && (j.NotchValleyPx <= NotchMaxPx) != (j.NotchChordPx <= NotchMaxPx)) flips.Add("notch");
                if ((j.DarkeningDrawn >= DarkeningMin) != (j.DarkeningVertexMean >= DarkeningMin)) flips.Add("darkening");
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[heldjoint] T{tier} guard.{guard} {level}: valley/drawn: notch {j.NotchValleyPx:0.00} px, darkening {j.DarkeningDrawn:0.0%}{second} | chord/vertex-mean: notch {j.NotchChordPx:0.00} px, darkening {j.DarkeningVertexMean:0.0%}{first}{(flips.Count > 0 ? " | FLIPS: " + string.Join(", ", flips) : "")}"));
                Assert.False(double.IsNaN(j.NotchValleyPx) || double.IsNaN(j.NotchChordPx), "the notch is measured under both definitions");
                flipCount += flips.Count;
                printed++;
            }
        }
        output.WriteLine($"[heldjoint] {flipCount} verdict(s) differ between the two definitions; the definition H7 judges by is request H4-5's recorded decision (w19/requests/H4-5.md)");
        Assert.Equal(8, printed);
    }

    /// <summary>
    /// The contact shade at a KIND joint (H4): where the grip meets the guard's face, the grip's vertices within
    /// <see cref="BandPx"/> of the guard are darker (vertex AO, COLOR.a) than the grip's vertices <see cref="FaceNearPx"/>
    /// to <see cref="FaceFarPx"/> down it, by at least <see cref="DarkeningMin"/> (fixed before measuring), at LOD0 and
    /// V, on every tier's shipped sword. Without the term the mesher's per-part AO never sees the guard, and the two read
    /// the same.
    /// </summary>
    [Fact]
    public void TheContactShadeDarkensTheGripWhereItMeetsTheGuard()
    {
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            var spec = HeldBuildKit.Compose(HeldFixtureKit.Sword(tier));
            var grip = spec.Parts.First(p => p.Slot == "grip").Id;
            var guardIds = spec.Parts.Where(p => p.Slot == "guard").Select(p => p.Id).ToHashSet();
            var lod0 = HeldBuildKit.Build(spec.Key);
            var (v, rep) = HeldBuildKit.BuildV(spec.Key);
            foreach (var (level, a, side) in new[] { ("LOD0", lod0.Lod0, lod0.Side0!), ("V", v, rep.Side!) })
            {
                var ids = HeldFixtureKit.PartIds(side);
                var pos = a.Core.Positions;
                // The guard's face toward the grip: the least x of the guard's vertices (the grip runs toward -x).
                var face = Enumerable.Range(0, pos.Length).Where(q => guardIds.Contains(ids[q])).Min(q => pos[q].X);
                var gripSet = Enumerable.Range(0, pos.Length).Where(q => ids[q] == grip).ToHashSet();
                // Down the grip from the guard's face (toward -x), as drawn.
                var dk = Darkening(a, gripSet, q => q.X, face, -1.0);
                Assert.True(dk is not null, $"T{tier} {level}: the grip crosses the band and the faces");
                var dark = dk!.Value;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[heldcontact] T{tier} {level}: the grip where it meets the guard is {dark:0.0%} darker than {FaceNearPx}-{FaceFarPx} px down it (floor {DarkeningMin:0%})"));
                Assert.True(dark >= DarkeningMin, $"T{tier} {level}: the grip darkens {dark:0.0%} where it meets the guard");
            }
        }
    }

    // ---- the sign focus (D185; the fold-in's VS3w) ----------------------------------------------------------------

    /// <summary>The sign-focus fixture: sword_1h's pommel at T1-T3 is a SIGN kind, a facet part marked "sign" on a
    /// collar (the mechanism D185 gives the staff's focus, on the one chassis that has rows today; the staff's own rows are
    /// H9b's). The collar is the kind's fittable part: a facet's scalar radius cannot give the box frame its three scales
    /// (HeldBuilder's FitMap), so a kind of one facet publishes no anchor, the rule pommel.polygonal's peen meets.</summary>
    private static void SignPommel(JsonObject bladed)
    {
        bladed["kinds"]!["pommel.sign"] = JsonNode.Parse("""
        {
          "consumes": "point.pommelSeat", "seat": "0.2R",
          "publishes": ["ring.pommel.top", "point.pommel.face"],
          "anchors": { "ring.pommel.top": [0, 0, 0], "point.pommel.face": [-0.5, 0, 0.5] },
          "parts": [
            { "id": "lens", "kind": "facet", "center": [-0.5, 0, 0], "sides": 6, "radius": 0.5, "halfDepth": 0.5, "sign": true },
            { "id": "collar", "kind": "slab", "center": [-0.06, 0, 0], "half": [0.08, 0.2, 0.2] }
          ],
          "elaboration": 1
        }
        """);
        bladed["classes"]!["sword_1h"]!["ladder"] = JsonNode.Parse("""{ "pommel": { "1": "sign", "2": "sign", "3": "sign" } }""");
    }

    /// <summary>A stable hash of the sign part's built vertices (positions to a micro-tile), the focus mesh's identity.</summary>
    private static string FocusHash(HeldMeshes m, HeldSpec spec)
    {
        var lens = spec.Parts.First(p => p.Slot == "pommel").Id;
        var ids = HeldFixtureKit.PartIds(m.Side0!);
        var sb = new System.Text.StringBuilder();
        var pos = m.Lod0.Core.Positions;
        for (var v = 0; v < pos.Length; v++)
            if (ids[v] == lens)
                sb.Append(string.Create(CultureInfo.InvariantCulture, $"{Math.Round(pos[v].X, 6)},{Math.Round(pos[v].Y, 6)},{Math.Round(pos[v].Z, 6)};"));
        return LookHash.Fnv1a64(sb.ToString()).ToString("x16", CultureInfo.InvariantCulture);
    }

    [Fact]
    public void EveryShapeWordComposesAndBuildsASignFocusOnFixtureRows()
    {
        var weapons = HeldFixtureKit.Catalog(bladed: SignPommel);
        var words = Env.Rows.Shapes.Keys.Where(w => !w.StartsWith('_') && w != "missing").OrderBy(w => w, StringComparer.Ordinal).ToArray();
        var problems = new List<string>();
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var w in words)
        {
            var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(2, sign: w), weapons);
            problems.AddRange(spec.Notices.Select(n => $"{w}: {n}"));
            var notices = new List<string>();
            var plan = HeldBuilder.Plan.Of(spec, spec.Parts, "", HeldBuildKit.Cfg, HeldBuildKit.Palette, HeldBuildKit.Muted, notices, HeldBuildKit.Details, weapons);
            problems.AddRange(notices.Select(n => $"{w}: {n}"));
            var lens = plan.Defs[spec.Parts.Select((p, i) => (p, i)).First(x => x.p.Slot == "pommel").i];
            var key = lens is FacetDef f ? $"facet{f.Sides}" : lens.Kind.ToString().ToLowerInvariant();
            kinds[key] = kinds.TryGetValue(key, out var c) ? c + 1 : 1;
            var profile = Env.Rows.ShapeFor(w);
            Assert.True(profile.Facets >= 3 ? lens is FacetDef fd && fd.Sides == profile.Facets : lens.Kind == PartKind.Blob,
                        $"{w}: facets {profile.Facets} drew {key}");
        }
        output.WriteLine($"[heldsign] {words.Length} shape words composed a sign focus on the fixture pommel: {string.Join(", ", kinds.Select(kv => $"{kv.Key} x{kv.Value}"))}; notices {problems.Count}");
        foreach (var p in problems.Take(10)) output.WriteLine("  " + p);
        Assert.Empty(problems);
        // Two builds through the whole mesher (the cheap half above reads the parsed part): no notice.
        foreach (var w in new[] { "crescent", "jagged" })
        {
            var m = HeldBuilder.Build(HeldFixtureKit.Compose(HeldFixtureKit.Sword(2, sign: w), weapons), weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);
            Assert.True(m.Notices.Count == 0, string.Join("\n", m.Notices));
        }
    }

    /// <summary>T70's mesh half (FocusFollowsTheProfile, D185; on the fixture rows): editing one shapes profile number
    /// in visual-rows.json moves that word's focus mesh hash, and leaves another word's alone, so the focus can never
    /// drift from the profile the stamp and the swing read.</summary>
    [Fact]
    public void FocusFollowsTheProfile()
    {
        var weapons = HeldFixtureKit.Catalog(bladed: SignPommel);
        var root = Path.Combine(AppContext.BaseDirectory, "h4-rows-fixture");
        Directory.CreateDirectory(Path.Combine(root, "Definitions.JSON"));
        var rowsJson = JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "visual-rows.json")))!.AsObject();
        var shapes = rowsJson["shapes"]!.AsObject();
        var word = "jagged";
        var other = "crescent";
        var was = shapes[word]!["facets"]!.GetValue<int>();
        shapes[word]!["facets"] = was >= 3 ? was + 1 : 5;
        File.WriteAllText(Path.Combine(root, "Definitions.JSON", "visual-rows.json"), rowsJson.ToJsonString());
        var edited = new VisualRows();
        edited.Load(root);
        Assert.True(edited.ShapesLoaded);
        string Hash(string w, VisualRows rows)
        {
            var spec = HeldGrammar.Compose(HeldFixtureKit.Sword(2, sign: w), weapons, HeldBuildKit.Details, rows, HeldBuildKit.Palette);
            return FocusHash(HeldBuilder.Build(spec, weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted), spec);
        }
        var (w0, w1) = (Hash(word, Env.Rows), Hash(word, edited));
        var (o0, o1) = (Hash(other, Env.Rows), Hash(other, edited));
        output.WriteLine($"[heldsign] {word} facets {was} -> {shapes[word]!["facets"]}: focus hash {w0} -> {w1}; {other} (not edited): {o0} -> {o1}");
        Assert.NotEqual(w0, w1);
        Assert.Equal(o0, o1);
    }

    // ---- T93's shipped half (a joint case: J2 runs it) ------------------------------------------------------------

    /// <summary>
    /// T93's SHIPPED half, OneEdgeLawShipped (spec 5734 and 5698; the fold-in's VS3w: "T93's shipped half is written as a
    /// joint case for J2"; D173): the SHIPPED rows give one manifest on a worn edge and a held rim. The worn side is the
    /// shipped plate idiom's kit for a lower edge (gear-details.armor.json) on the plate slab fixture's <c>edge.lower</c>
    /// (a pauldron's edge, in the worn block); the held side is every shipped board class's composed rim calls on its own
    /// built rim host (the held block), T1-T4. A shield rim that typed its own rivets beside the kit, or a plate edge whose
    /// kit drifted from the rim's, differs here. It needs both tracks' shipped rows (a board class is H9b's), so it carries
    /// <c>Armor=Gate</c> and <c>Held=Gate</c> and only J2, unfiltered, runs it.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void OneEdgeLawShipped()
    {
        var lib = HeldBuildKit.Details;
        var w = HeldBuildKit.Weapons;
        Assert.True(lib.Idioms.TryGetValue("plate", out var plate) && plate.Edges.TryGetValue("lower", out _), "the shipped plate idiom names a lower-edge kit");
        var wornKit = plate!.Edges["lower"];
        var shields = w.Parts!.Files.Where(f => f.Chassis == "board").SelectMany(f => f.Classes).ToList();
        Assert.True(shields.Count > 0, "no shipped board class composes a rim yet (H9b types the buckler): T93's shipped half has nothing to compare");
        var failures = new List<string>();
        foreach (var cls in shields)
            for (var tier = 1; tier <= 4; tier++)
            {
                var spec = HeldGrammar.Compose(new HeldKey(cls.Id, cls.Standard, HeldGrammar.GripSpanOne, tier, "", "", "steel", 0, false),
                                               w, lib, Env.Rows, HeldBuildKit.Palette);
                var notices = new List<string>();
                var plan = HeldBuilder.Plan.Of(spec, spec.Parts, "", HeldBuildKit.Cfg, HeldBuildKit.Palette, HeldBuildKit.Muted, notices, lib, w);
                var geo = new HeldBuilder.HeldGeometry(spec, w, plan, null, notices);
                // Request H9b-2: the face is the one board kind present at every tier (the rim ladder itself runs
                // none/band/riveted/riveted), so the face's own edge.rim (HeldBuilder.RimOutline) is the rim's edge
                // law for every tier, bound to the SAME shared metal-edge kit the worn plate idiom's lower edge uses.
                var rim = geo.Instances.FirstOrDefault(i => i.Row?.Publishes.Any(a => a.StartsWith("edge.rim", StringComparison.Ordinal)) == true);
                if (rim is null) { failures.Add($"{cls.Id} T{tier}: no kind publishes edge.rim"); continue; }
                var charts = plan.ChartScales(w.Cells.Select(c => (float)c).ToArray(), HeldBuildKit.Cfg, null, lib, tier);
                var host = geo.PlacedFormOf(rim, lib, HeldBuildKit.Palette, charts, tier);
                var calls = spec.Calls.Where(c => c.HostId == rim.Id && c.Selector.StartsWith("edge.rim", StringComparison.Ordinal)).ToList();
                var held = DetailBuilder.Manifest(DetailBuilder.Build(host, calls, lib, null), host);
                var wh = DetailFixture.Host("fix.plate.slab", tier);
                var worn = DetailBuilder.Manifest(DetailBuilder.Build(wh, DetailFixture.Kit(lib, wornKit, tier, "fix.plate.slab", "edge.lower"), lib, null), wh);
                output.WriteLine($"[t93] {cls.Id} T{tier} rim: {string.Join(" | ", held)}");
                output.WriteLine($"[t93] plate {wornKit} T{tier} edge.lower: {string.Join(" | ", worn)}");
                if (!held.SequenceEqual(worn)) failures.Add($"{cls.Id} T{tier}: the rim's manifest differs from the plate edge's ({wornKit})");
            }
        Assert.True(failures.Count == 0, "one edge law on shipped rows (T93; D173):\n" + string.Join("\n", failures));
    }

    // ---- held details on the shared depth ladder -----------------------------------------------------------------

    /// <summary>
    /// The held details follow the SHARED depth ladder (H4's done-when; PLAN 2.4: "they follow the shared depth ladder
    /// (film near, ink far) instead of building relief solids"): on every shipped sword at T1-T4, LOD0, every relief solid
    /// a bound module draws is one whose gear-details row's LOD0 rung says relief (the held path builds no relief the
    /// ladder does not name); the sign stamp, the engraving and the ornament draw no solid at all (INK). The relief solids
    /// the shared ladder still names at LOD0 (the cartouche frame's roll, the pommel's setting and roll) are printed as a
    /// text gate: W9's film rung (gear-details.json's ladders, W9's rows) moves them off LOD0, and this case then reads 0
    /// with no held edit (request H4-4).
    /// </summary>
    [Fact]
    public void TheHeldDetailsFollowTheSharedDepthLadder()
    {
        var lib = HeldBuildKit.Details;
        var kinds = GearGrammar.ModuleKinds;
        var off = new List<string>();
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            var spec = HeldBuildKit.Compose(HeldFixtureKit.Sword(tier));
            var m = HeldBuildKit.Build(spec.Key);
            var ids = HeldFixtureKit.PartIds(m.Side0!).Distinct().ToList();
            var baseIds = spec.Parts.Select(p => p.Id).ToHashSet();
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var id in ids.Where(i => !baseIds.Contains(i)))
            {
                var seg = id.Split('.');
                var module = kinds.FirstOrDefault(k => seg.Contains(k)) ?? kinds.FirstOrDefault(k => id.Contains("." + k + ".", StringComparison.Ordinal)) ?? "?";
                counts[module] = counts.TryGetValue(module, out var c) ? c + 1 : 1;
                var rung = lib.Modules.TryGetValue(module, out var row) ? row.Depth.Lod0 : [];
                if (!rung.Contains("relief") && !rung.Contains("sil") && !rung.Contains("byDepth") && !rung.Contains("crease"))
                    off.Add($"T{tier} {id}: a solid at LOD0 where {module}'s rung says [{string.Join(", ", rung)}]");
            }
            output.WriteLine($"[heldladder] T{tier} LOD0 module solids: {(counts.Count == 0 ? "none" : string.Join(", ", counts.Select(kv => $"{kv.Key} x{kv.Value}")))} (each named by its shared LOD0 rung; W9's film rung moves roll and setting off LOD0)");
        }
        Assert.True(off.Count == 0, string.Join("\n", off));
    }

    /// <summary>
    /// H4's clause as the row writes it, "no relief solid at LOD0" (rv-S2.H4 finding 4): on every shipped sword at T1-T4,
    /// LOD0 carries no module solid but a SILHOUETTE one (a module whose shared LOD0 rung names <c>sil</c>: the crest's
    /// points, which are outline, not relief). The roll (the cartouche frame, the pommel's ring) and the setting still
    /// build relief at LOD0 today because their shared rung says so; W9's film rung moves them (request H4-4), and the
    /// held path follows with no edit (TheHeldDetailsFollowTheSharedDepthLadder). Until then this case is RED BY DESIGN,
    /// so it carries <c>Held=Gate</c>: G4 runs it after W9, and a sandbox's filter <c>Held!=Gate</c> skips it. The
    /// threshold is the clause's own: zero.
    /// </summary>
    [Fact]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void NoReliefSolidAtLod0()
    {
        var lib = HeldBuildKit.Details;
        var kinds = GearGrammar.ModuleKinds;
        var relief = new List<string>();
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            var spec = HeldBuildKit.Compose(HeldFixtureKit.Sword(tier));
            var m = HeldBuildKit.Build(spec.Key);
            var baseIds = spec.Parts.Select(p => p.Id).ToHashSet();
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var id in HeldFixtureKit.PartIds(m.Side0!).Distinct().Where(i => !baseIds.Contains(i)))
            {
                var seg = id.Split('.');
                var module = kinds.FirstOrDefault(k => seg.Contains(k)) ?? kinds.FirstOrDefault(k => id.Contains("." + k + ".", StringComparison.Ordinal)) ?? "?";
                var rung = lib.Modules.TryGetValue(module, out var row) ? row.Depth.Lod0 : [];
                if (rung.Contains("sil")) continue;
                counts[module] = counts.TryGetValue(module, out var c) ? c + 1 : 1;
                relief.Add($"T{tier} {id} ({module}: LOD0 rung [{string.Join(", ", rung)}])");
            }
            output.WriteLine($"[heldladder0] T{tier} LOD0 relief (non-SIL) module solids: {(counts.Count == 0 ? "0" : string.Join(", ", counts.Select(kv => $"{kv.Key} x{kv.Value}")))} (threshold 0; W9's film rung, request H4-4)");
        }
        Assert.True(relief.Count == 0, "relief solids at LOD0 (H4's clause; W9's film rung moves them):\n" + string.Join("\n", relief));
    }

    // ---- request H4-1 (N-S2-8): a covering kind that is not two lofts, and the separate pieces as rows -----------

    /// <summary>The edge-cover fixture: the axe-bit guard (<see cref="AxeBit"/>) and, in sword_1h's sheath slot at T1-T3,
    /// <c>sheath.edgeCover</c>: a covering kind of ONE loft (the body, no end) over the guard's bit with a 0.004 clearance
    /// and no reach past it, the axe's leather edge cover the hafted ladder already names. As rows.</summary>
    private static void EdgeCover(JsonObject bladed)
    {
        AxeBit(bladed);
        bladed["kinds"]!["sheath.edgeCover"] = JsonNode.Parse("""
        {
          "consumes": "face.root", "seat": 0,
          "over": { "slot": "guard", "offset": 0.004, "past": 0 },
          "publishes": [], "anchors": {},
          "parts": [ { "id": "body", "kind": "loft", "caps": ["flat", "round"] } ],
          "elaboration": 1
        }
        """);
    }

    /// <summary>The edge cover's ladder: the bladed chassis's sheath cells name it at every tier (weapon-models.json's
    /// chassis row, as the hafted chassis already does), because the axe-bit fixture spends sword_1h's three departure
    /// cells (RW fix 3) on its guard.</summary>
    private static void EdgeCoverLadder(JsonObject models)
        => models["chassis"]!["bladed"]!["ladder"]!["sheath"] = JsonNode.Parse("""["edgeCover", "edgeCover", "edgeCover", "edgeCover"]""");

    /// <summary>
    /// "A covering kind that is not two lofts (an axe edgeCover fixture) composes with 0 notices" (PLAN H4). The cover is
    /// the sheath piece, one loft on the bit's own centreline (the same control points) with every station 0.004 wider,
    /// and it builds as a piece with no notice. Thresholds fixed before measuring: 0 notices in the composition and in
    /// the piece's build; exactly one part; its stations the bit's plus the offset to 1e-6 tiles.
    /// </summary>
    [Fact]
    public void ACoveringKindThatIsNotTwoLoftsComposes()
    {
        var weapons = HeldFixtureKit.Catalog(models: EdgeCoverLadder, bladed: EdgeCover);
        foreach (var tier in new[] { 1, 2, 3 })
        {
            var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier), weapons);
            var cover = spec.Pieces.Single(p => p.Name == HeldGrammar.PieceSheath);
            var bit = spec.Parts.First(x => x.Kind == "bit" && (string?)x.Part["kind"] == "loft").Part;
            var body = Assert.Single(cover.Parts).Part;
            static double[][] Rows(JsonNode? n) => n!.AsArray().Select(r => r!.AsArray().Select(v => v!.GetValue<double>()).ToArray()).ToArray();
            var (bc, bp, cc, cp) = (Rows(bit["ctrl"]), Rows(bit["prof"]), Rows(body["ctrl"]), Rows(body["prof"]));
            var ctrlOff = bc.Zip(cc, (a, b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Max()).Max();
            var profOff = bp.Zip(cp, (a, b) => Math.Max(Math.Abs(b[1] - a[1] - 0.004), Math.Abs(b[2] - a[2] - 0.004))).Max();
            var m = HeldBuilder.BuildPiece(spec, HeldGrammar.PieceSheath, 0, weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[heldcover] T{tier} edgeCover over the guard bit: {cover.Parts.Count} part ({cover.Parts[0].Id}), show {cover.Show}; ctrl off the bit {ctrlOff:0.######}, stations off bit+0.004 {profOff:0.######}; LOD0 {m.Lod0.Core.Positions.Length} vertices; notices compose {spec.Notices.Count}, build {m.Notices.Count}"));
            foreach (var line in spec.Notices.Concat(m.Notices)) output.WriteLine("  " + line);
            Assert.Empty(spec.Notices);
            Assert.Empty(m.Notices);
            Assert.Equal(bc.Length, cc.Length);
            Assert.True(ctrlOff <= 1e-6 && profOff <= 1e-6, $"T{tier}: the cover follows the bit ({ctrlOff}, {profOff})");
            Assert.True(m.Lod0.Core.Positions.Length > 0);
            Assert.DoesNotContain(spec.Parts, x => x.Slot == HeldGrammar.PieceSheath);
        }
    }

    /// <summary>The quiver fixture: a <c>quiver</c> slot on the bladed chassis (weapon-models.json's chassis row: slots,
    /// mount order, the fittings layer) and a <c>quiver.tube</c> kind with a box on sword_1h. As rows. Whether it is a
    /// piece is NOT in this fixture: that is the shared file's <c>pieces</c> block (<see cref="QuiverPieces"/>).</summary>
    private static void QuiverChassis(JsonObject models)
    {
        var ch = models["chassis"]!["bladed"]!;
        ch["slots"]!.AsArray().Add("quiver");
        ch["mountOrder"]!.AsArray().Add("quiver");
        ch["layers"]!["fittings"]!.AsArray().Add("quiver");
        ch["ladder"]!["quiver"] = JsonNode.Parse("""["tube", "tube", "tube", "tube"]""");
    }

    private static void QuiverKind(JsonObject bladed)
    {
        bladed["kinds"]!["quiver.tube"] = JsonNode.Parse("""
        {
          "consumes": "face.root", "seat": 0, "publishes": [], "anchors": {},
          "parts": [ { "id": "tube", "kind": "loft", "ctrl": [[0, 0, 0], [1, 0, 0]], "prof": [[0, 0.5, 0.5], [1, 0.5, 0.5]], "caps": ["flat", "flat"] } ],
          "elaboration": 1
        }
        """);
        var cls = bladed["classes"]!["sword_1h"]!;
        cls["boxes"]!["quiver"] = JsonNode.Parse("""{ "L": 0.5, "W": 0.08, "T": 0.08 }""");
        cls["surfaces"]!["quiver"] = "grip";
    }

    /// <summary>The shared file's piece rows for the fixture: the two shipped pieces as they are, and the quiver shown
    /// always (worn on the back whatever the hands do).</summary>
    private static void QuiverPieces(JsonObject shared)
        => shared["pieces"] = JsonNode.Parse("""
           { "sheath": { "show": "holster" }, "enarmes": { "show": "hand" }, "quiver": { "show": "always" } }
           """);

    /// <summary>
    /// "A quiver fixture is a separate piece by row" (PLAN H4). With the shared file's <c>pieces</c> row the quiver is a
    /// piece (shown always, absent from the item's parts, built by BuildPiece with no notice); with the SAME slot and
    /// kind and no row, its tube is part of the item. So the row, and nothing in code, decides. Thresholds fixed before
    /// measuring: 0 notices; the quiver in exactly one of the two places in each case.
    /// </summary>
    [Fact]
    public void AQuiverFixtureIsASeparatePieceByRow()
    {
        var byRow = HeldFixtureKit.Catalog(models: QuiverChassis, bladed: QuiverKind, shared: QuiverPieces);
        var noRow = HeldFixtureKit.Catalog(models: QuiverChassis, bladed: QuiverKind);
        foreach (var tier in new[] { 1, 4 })
        {
            var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier), byRow);
            var quiver = spec.Pieces.SingleOrDefault(p => p.Name == "quiver");
            var m = quiver is null ? null : HeldBuilder.BuildPiece(spec, "quiver", 0, byRow, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);
            var plain = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier), noRow);
            output.WriteLine($"[heldpiece] T{tier} with the pieces row: pieces [{string.Join(", ", spec.Pieces.Select(p => $"{p.Name}:{p.Show}"))}], quiver in the item {spec.Parts.Count(x => x.Slot == "quiver")} parts, LOD0 {m?.Lod0.Core.Positions.Length ?? 0} vertices, notices {spec.Notices.Count}+{m?.Notices.Count ?? 0}; with no row: pieces [{string.Join(", ", plain.Pieces.Select(p => p.Name))}], quiver in the item {plain.Parts.Count(x => x.Slot == "quiver")} parts, notices {plain.Notices.Count}");
            foreach (var line in spec.Notices.Concat(m?.Notices ?? []).Concat(plain.Notices)) output.WriteLine("  " + line);
            Assert.NotNull(quiver);
            Assert.Equal("always", quiver!.Show);
            Assert.NotEmpty(quiver.Parts);
            Assert.DoesNotContain(spec.Parts, x => x.Slot == "quiver");
            Assert.True(m!.Lod0.Core.Positions.Length > 0);
            Assert.Empty(spec.Notices);
            Assert.Empty(m.Notices);
            Assert.Contains(plain.Parts, x => x.Slot == "quiver");
            Assert.DoesNotContain(plain.Pieces, p => p.Name == "quiver");
            Assert.Empty(plain.Notices);
            // The shipped scabbard is a piece shown in the holster either way.
            Assert.Equal("holster", spec.Pieces.Single(p => p.Name == HeldGrammar.PieceSheath).Show);
            Assert.Equal("holster", plain.Pieces.Single(p => p.Name == HeldGrammar.PieceSheath).Show);
        }
    }

    /// <summary>The piece table a catalog with no <c>pieces</c> block reads (the shipped files today, until request H4-8)
    /// is exactly the composer's old closed list, so no shipped item moves: the same words, the scabbard in the holster
    /// and the enarmes in hand, and the shipped sword's sheath composed as a piece with that show rule at every tier.</summary>
    [Fact]
    public void TheShippedPieceTableIsTheOldClosedList()
    {
        var parts = HeldBuildKit.Weapons.Parts!;
        var table = parts.PieceTable;
        output.WriteLine($"[heldpiece] shipped piece table: {string.Join(", ", table.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}:{kv.Value.Show}"))} (declared by a file: {parts.Files.Any(f => f.Pieces is not null)})");
        Assert.Equal(HeldGrammar.Pieces.Where(p => p != HeldGrammar.PieceItem).OrderBy(p => p, StringComparer.Ordinal),
                     table.Keys.OrderBy(p => p, StringComparer.Ordinal));
        Assert.Equal("holster", table[HeldGrammar.PieceSheath].Show);
        Assert.Equal("hand", table[HeldGrammar.PieceEnarmes].Show);
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            var spec = HeldBuildKit.Compose(HeldFixtureKit.Sword(tier));
            Assert.Equal("holster", spec.Pieces.Single(p => p.Name == HeldGrammar.PieceSheath).Show);
            Assert.Equal(2, spec.Pieces.Single().Parts.Count);   // the scabbard keeps its body and its end
        }
    }

    /// <summary>The rows request H4-1 opens are refused loudly when they are wrong (VAS R9): a <c>pieces</c> block in a
    /// chassis file, the item's own word as a piece, a show word no node reads; a covering kind of three parts, or of one
    /// part not named body, or with no end and a reach past the covered point.</summary>
    [Fact]
    public void H4sPieceAndCoverRowsAreRefusedLoudlyWhenWrong()
    {
        void Refused(Action<JsonObject>? bladed, Action<JsonObject>? shared, string why)
        {
            var e = Assert.Throws<FormatException>(() => HeldFixtureKit.Catalog(models: EdgeCoverLadder, bladed: bladed, shared: shared));
            output.WriteLine($"[heldrows] refused: {e.Message}");
            Assert.Contains(why, e.Message);
        }
        Refused(b => b["pieces"] = JsonNode.Parse("""{ "quiver": { "show": "always" } }"""), null, "only weapon-parts-shared.json declares pieces");
        Refused(null, s => s["pieces"] = JsonNode.Parse("""{ "item": { "show": "always" } }"""), "is the item's own mesh");
        Refused(null, s => s["pieces"] = JsonNode.Parse("""{ "quiver": { "show": "worn" } }"""), "is not a piece state");
        Refused(null, s => s["pieces"] = JsonNode.Parse("""{ "quiver": { "show": "always", "side": "back" } }"""), "side");
        void Cover(JsonObject b, string parts, double past)
        {
            EdgeCover(b);
            var k = b["kinds"]!["sheath.edgeCover"]!;
            k["parts"] = JsonNode.Parse(parts);
            k["over"]!["past"] = past;
        }
        Refused(b => Cover(b, """[ { "id": "body", "kind": "loft" }, { "id": "end", "kind": "loft" }, { "id": "tip", "kind": "loft" } ]""", 0), null, "then optionally the loft end");
        Refused(b => Cover(b, """[ { "id": "end", "kind": "loft" } ]""", 0), null, "then optionally the loft end");
        Refused(b => Cover(b, """[ { "id": "body", "kind": "loft" } ]""", 0.02), null, "so its past is 0");
        // And the accepted forms load: the cover of one loft, the pieces block in the shared file.
        HeldFixtureKit.Catalog(models: EdgeCoverLadder, bladed: EdgeCover, shared: QuiverPieces);
    }

    // ---- the load rules of H4's rows ------------------------------------------------------------------------------

    /// <summary>The rows H4 opens are refused loudly when they are wrong (VAS R9: never a silent plausible default): a
    /// class surface that is neither a surface word nor a colour role; a sign mark that is not true, on a part that is not
    /// a facet with a radius and a half depth, or twice in one kind.</summary>
    [Fact]
    public void H4sRowsAreRefusedLoudlyWhenWrong()
    {
        void Refused(Action<JsonObject> edit, string why)
        {
            var e = Assert.Throws<FormatException>(() => HeldFixtureKit.Catalog(bladed: edit));
            output.WriteLine($"[heldrows] refused: {e.Message}");
            Assert.Contains(why, e.Message);
        }
        Refused(b => b["classes"]!["sword_1h"]!["surfaces"]!["guard"] = "lacquer", "nor a colour role");
        JsonNode Lens(string sign, string kind = "facet") => JsonNode.Parse($$"""
            { "consumes": "point.pommelSeat", "seat": "0.2R", "publishes": ["ring.pommel.top", "point.pommel.face"],
              "anchors": { "ring.pommel.top": [0, 0, 0], "point.pommel.face": [-0.5, 0, 0.5] },
              "parts": [ { "id": "lens", "kind": "{{kind}}", "center": [-0.5, 0, 0], {{(kind == "facet" ? "\"sides\": 6, \"radius\": 0.5, \"halfDepth\": 0.5" : "\"radii\": [0.5, 0.5, 0.5]")}}, "sign": {{sign}} } ],
              "elaboration": 1 }
            """)!;
        Refused(b => b["kinds"]!["pommel.sign"] = Lens("\"yes\""), "a sign mark is the value true");
        Refused(b => b["kinds"]!["pommel.sign"] = Lens("true", "blob"), "the sign part is a facet");
        // A key the lens does not carry (it would vanish when the part is rebuilt from the sign word; rv-S2.H4 finding 7).
        Refused(b =>
        {
            var k = Lens("true");
            k["parts"]![0]!["jitter"] = 0.1;
            b["kinds"]!["pommel.sign"] = k;
        }, "does not carry 'jitter'");
        Refused(b =>
        {
            var k = Lens("true");
            k["parts"]!.AsArray().Add(JsonNode.Parse("""{ "id": "lens2", "kind": "facet", "center": [-1, 0, 0], "sides": 6, "radius": 0.5, "halfDepth": 0.5, "sign": true }"""));
            b["kinds"]!["pommel.sign"] = k;
        }, "a kind carries one sign part");
        // And the accepted forms load: a colour role as a class surface, one sign mark on a facet.
        HeldFixtureKit.Catalog(bladed: b =>
        {
            FittingsRole(b);
            SignPommel(b);
        });
    }
}
