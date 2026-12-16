using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// PeopleLab's `gear` and `gear-before` sets (FW3b, the Foundation's joint window from the owner's CP1 answers
// "polished-metal-sky" and "mail-darkness" and the Solteria "energy membrane" comment, 2026-10-16). Registered from
// PeopleLab.Details.cs (the Foundation's sets), drawn on the same stage as the details set: WorldLook's sun, sky and
// environment with the day/night cycle held still, and the grass ground.
//
// WHAT IT ANSWERS, one section each:
//   1. THE GROUND A METAL SEES, BY TIME OF DAY: the metal finish rows T1-T4 and mail beside a matte reference, at noon,
//      dawn, dusk and night, with the ground reflection on and held off: the ground radiance the people materials took
//      is printed, and a reflection that brightens metal at night by more than 2 luma is an error (the owner: "has to be
//      checked so it doesn't glow at night").
//   2. EVERY FINISH ROW, RE-MEASURED: the details set's finish grid and its value-by-tier check in four views (polish
//      must hold or lift value with tier), now under the ground reflection.
//   3. MAIL AGAINST PLATE: the details set's B2 cylinders, then DRESSED FIGURES - heavy plate over a mail coat on a
//      Planoman and on a Nerrus - at 3, 8 and 14 tiles from the eye and the game camera, with mail and plate measured
//      apart on the figure itself: each is found by re-drawing the figure with that layer in the marked material (the
//      pixels that change are the layer's visible pixels), and the luma and CIELAB colour of the two layers are compared.
//   4. THE ENERGY MEMBRANE: a real membrane part (the body mesher's own `membrane` kind, on a swatch of shading class
//      flame, so the mesher routes it to the film surface) assembled through LookAssembler and uploaded through
//      PeopleAssets exactly as a look's would be, beside a Solteria, close and at 8 tiles, at noon and at night, at LOD0
//      (the detail variant, its pattern on the part's chart) and LOD1 (the lite variant, the pattern's mean).
// FW4w (the joint-window fix of 2026-10-16: the owner's rule 4, "draw for style not realism"; spec 16 #77; JC3-6, JC3-7):
//   1 also takes each time with the EDGE SHEEN held off (FW3b's metal) and reads every cylinder's body against its edge,
//      so "metal reads as metal at night" (its edge stands off its body, cloth's does not) and "never by glowing" (the
//      sheen moves a metal body by at most 2 luma) are sheet errors when they fail; 3 adds the dressed Planoman at night
//      with the sheen on and held off; 4b draws the Solteria's OWN wings (LC9's membranes, the bold energy row) as a
//      player, folded and spread, and as a villager (muted), at noon, dusk and night, close, at 8 tiles and from the game
//      camera at 14 and 28, measuring the film's own pixels.
// `gear-before` draws sections 1-3 with FW3b's response held off (the ground blend 0, every family's look off): run it
// with FW1's metal finish row in the sandbox's gear-details.json and it is the FW1 baseline, picture for picture.
public partial class PeopleLab
{
    /// <summary>The two FW3b sets (not in "all": a whole-lab capture stays the figure sets').</summary>
    private void RegisterGearSets(LabSets sets)
    {
        const string owner = "PeopleLab.Gear.cs (FW3b)";
        sets.Add(new LabSet { Name = "gear", Owner = owner, UsesLibrary = true, InAll = false, Stage = () => GearStage(before: false) });
        sets.Add(new LabSet { Name = "gear-before", Owner = owner, UsesLibrary = true, InAll = false, Stage = () => GearStage(before: true) });
    }

    // The day/night fractions the time-of-day section draws (DayNightCycle's keys: dawn 0.23, noon 0.50, dusk 0.77, deep
    // night 0.00), plus the last light after dusk (0.85), where the sun is low and the ambient falling.
    private static readonly (string Name, float Fraction)[] GearTimes =
        { ("noon", 0.50f), ("dawn", 0.23f), ("dusk", 0.77f), ("lastlight", 0.85f), ("night", 0.00f) };

    /// <summary>The most a metal cylinder may brighten at night with the ground reflection on, in luma: half a luma step
    /// over the capture's noise is "no glow".</summary>
    private const double NightGlowLuma = 2.0;

    private async Task<IReadOnlyList<string>> GearStage(bool before)
    {
        var dir = Path.Combine(_shotDir, before ? "gear-before" : "gear");
        Directory.CreateDirectory(dir);
        var r = new DetailRecord();
        r.Json["set"] = before ? "gear-before" : "gear";
        r.Json["px"] = Px;
        if (!PeopleShaders.DetailSupported)
        {
            r.Errors.Add("[gear] the detail path needs a real rendering device (a windowed run on Forward+)");
            return r.Errors;
        }
        var details = _ctx?.Details;
        if (details is null || !PeopleShaders.DetailAvailable)
        {
            r.Errors.Add($"[gear] the gear sheet needs the loaded gear-details library and the detail path ({PeopleShaders.DetailFailure ?? "library not loaded"})");
            return r.Errors;
        }
        PeopleShaders.ConfigureDetails(details);
        var metal = details.Finish["metal"];
        r.Json["metalRow"] = $"raw {metal.Raw.Rough:0.00}/{metal.Raw.Spec:0.00}/{metal.Raw.Metal:0.00}, polished {metal.Polished.Rough:0.00}/{metal.Polished.Spec:0.00}/{metal.Polished.Metal:0.00}";
        r.Json["mode"] = before
            ? "BEFORE: the ground reflection held at 0 and every family's look off (FW1's response); the finish rows are whatever this tree's gear-details.json holds"
            : "AFTER: FW3b's ground reflection (material-palette.json groundReflection) and family looks (pbr) on";
        r.Line($"mode: {r.Json["mode"]}");
        r.Line($"metal finish row loaded: {r.Json["metalRow"]}");
        var g = _palette.GroundReflection;
        r.Line($"groundReflection: strength {g.Strength}, horizonSoft {g.HorizonSoft}, roughWiden {g.RoughWiden}; edge sheen {g.EdgeSheen}, power {g.EdgeSheenPower}, floor {g.EdgeSheenFloor} (FW4w)");
        var film = _palette.Membranes.TryGetValue(MaterialPaletteConfig.FilmRow, out var fr) ? fr : null;
        if (film is not null)
            r.Line($"membranes.{MaterialPaletteConfig.FilmRow}: alpha {film.Alpha}/{film.EdgeAlpha}, glow {film.Emit}/{film.EdgeEmit}, pattern {film.Pattern} {film.PatternPeriod} x {film.PatternContrast}, saturate {film.Saturate}, veinEmit {film.VeinEmit}, edgeWhite {film.EdgeWhite} (FW4w)");
        _cam.Fov = VerticalFov(EyeFovH);
        _ground.Visible = true;
        PeopleShaders.SetMarkLight(1f);
        PeopleShaders.HoldGroundStrength(before ? 0f : null);
        PeopleShaders.HoldFamilyLookOff(before);
        try
        {
            await TimeOfDay(r, dir, details, before);
            _day?.SetFraction(NoonFraction);
            await Frames(3);
            await FinishGrid(r, dir, details);
            await MailAgainstPlate(r, dir, Swatches(details));
            await DressedMail(r, dir);
            if (!before) await MembraneDemo(r, dir, details);
            if (!before) await SolteriaFilm(r, dir);
        }
        finally
        {
            PeopleShaders.HoldGroundStrength(null);
            PeopleShaders.HoldEdgeSheen(null);
            PeopleShaders.HoldFamilyLookOff(false);
            _day?.SetFraction(NoonFraction);
        }
        r.Json["lines"] = new JsonArray(r.Lines.Select(x => (JsonNode?)x).ToArray());
        r.Json["errors"] = new JsonArray(r.Errors.Select(x => (JsonNode?)x).ToArray());
        File.WriteAllText(Path.Combine(dir, "metrics.json"), r.Json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(dir, "sheet.md"), "# gear sheet (FW3b)\n\n" + string.Join("\n", r.Lines.Select(l => "- " + l))
                                                         + "\n\n## errors\n\n" + (r.Errors.Count == 0 ? "none\n" : string.Join("\n", r.Errors.Select(e => "- " + e)) + "\n"));
        return r.Errors;
    }

    // =================================================================================================================
    // 1. The ground a metal sees, by time of day
    // =================================================================================================================

    private async Task TimeOfDay(DetailRecord r, string dir, GearDetailsConfig details, bool before)
    {
        // The row: metal T1-T4 (the class row), mail T2 (its family row), and matte cloth T2 as the reference a ground
        // reflection must never touch (metallic 0).
        var rows = new (string Name, string Cls, string Mat, string Family, int Tier)[]
        {
            ("metal.T1", "metal", "steel", "metal", 1), ("metal.T2", "metal", "steel", "metal", 2), ("metal.T3", "metal", "steel", "metal", 3),
            ("metal.T4", "metal", "steel", "metal", 4), ("mail.T2", "metal", "steel", "mail", 2), ("cloth.T2", "matte", "cloth", "cloth", 2),
        };
        var spawned = new List<MeshInstance3D>();
        for (var i = 0; i < rows.Length; i++)
        {
            var (_, cls, mat, family, tier) = rows[i];
            var arrays = SynthCylinder("h", SurfaceChart.SubClassOf(family), tier, Albedo(mat), FinishFor(cls, tier, details, family), false, 0.02f, true, 0.0163f);
            spawned.Add(SpawnSynth(PeopleAssets.ToDetailLookMesh(arrays), Detail(Array.Empty<float>()), new Vector3(-0.75f + 0.3f * i, 0f, 0f)));
        }
        var target = new Vector3(0f, CylMidY, 0f);
        var pitch = Mathf.DegToRad(-22f);
        _cam.Position = target + new Vector3(0f, -MathF.Sin(pitch), MathF.Cos(pitch)) * 3.2f;
        _cam.LookAt(target, Vector3.Up);
        // FW4w: each cylinder's own pixels (the whole cylinder, its silhouette edges included, which InnerBox's middle 60%
        // leaves out on purpose), from one mask pass: the geometry and the camera do not move between the times.
        var own = before ? null : await CylinderPixels(spawned);
        var table = new JsonArray();
        var strip = Image.CreateEmpty(Px / 2 * GearTimes.Length, Px / 2 * (before ? 1 : 3), false, Image.Format.Rgba8);
        for (var ti = 0; ti < GearTimes.Length; ti++)
        {
            var (name, frac) = GearTimes[ti];
            _day?.SetFraction(frac);
            await Frames(3);
            var on = await Shot(Path.Combine(dir, $"tod_{name}.png"));
            var ground = PeopleShaders.GroundLight;
            var row = new JsonObject
            {
                ["time"] = name, ["fraction"] = frac,
                ["groundLight"] = new JsonArray(Math.Round(ground.X, 4), Math.Round(ground.Y, 4), Math.Round(ground.Z, 4)),
            };
            var lumOn = spawned.Select(mi => BoxLumaMean(on, mi)).ToArray();
            row["luma"] = new JsonArray(lumOn.Select(x => (JsonNode)Math.Round(x, 2)).ToArray());
            Blit(strip, on, ti, 0);
            if (!before)
            {
                PeopleShaders.HoldGroundStrength(0f);
                var off = await Shot(Path.Combine(dir, $"tod_{name}_groundoff.png"));
                PeopleShaders.HoldGroundStrength(null);
                var lumOff = spawned.Select(mi => BoxLumaMean(off, mi)).ToArray();
                row["lumaGroundOff"] = new JsonArray(lumOff.Select(x => (JsonNode)Math.Round(x, 2)).ToArray());
                Blit(strip, off, ti, 1);
                var lift = lumOn.Zip(lumOff, (a, b) => a - b).ToArray();
                row["lift"] = new JsonArray(lift.Select(x => (JsonNode)Math.Round(x, 2)).ToArray());
                r.Line($"time {name}: ground light {ground.X:0.000} {ground.Y:0.000} {ground.Z:0.000}; luma with the ground (metal T1-T4, mail T2, cloth T2) {Fmt(lumOn)}; held off {Fmt(lumOff)}; lift {Fmt(lift)}");
                if (Math.Abs(lift[^1]) > 0.5)
                    r.Errors.Add($"[gear] {name}: the ground reflection moved matte cloth by {lift[^1]:F2} luma (it must touch metal only)");
                if (name == "night" && lift.Take(5).Max() > NightGlowLuma)
                    r.Errors.Add($"[gear] night: the ground reflection lifts metal by {lift.Take(5).Max():F2} luma (more than {NightGlowLuma}: it glows at night)");
                // FW4w: the edge sheen, A/B. The same frame with the sheen held at 0 (FW3b's response) is the third row of
                // the strip; each cylinder's body (its median) and its edge (its 95th percentile) are read from its own
                // pixels in both, so the sheet says whether metal now reads as metal (the edge stands off the body by more
                // than cloth's does) and whether it does so by GLOWING (the body brightened) - which it must never.
                PeopleShaders.HoldEdgeSheen(0f);
                var plain = await Shot(Path.Combine(dir, $"tod_{name}_sheenoff.png"));
                PeopleShaders.HoldEdgeSheen(null);
                Blit(strip, plain, ti, 2);
                var sOn = own!.Select(px => EdgeStats(on, px)).ToArray();
                var sOff = own!.Select(px => EdgeStats(plain, px)).ToArray();
                row["bodyEdge"] = new JsonArray(sOn.Select(s => (JsonNode)new JsonArray(Math.Round(s.Body, 2), Math.Round(s.Edge, 2))).ToArray());
                row["bodyEdgeSheenOff"] = new JsonArray(sOff.Select(s => (JsonNode)new JsonArray(Math.Round(s.Body, 2), Math.Round(s.Edge, 2))).ToArray());
                var sheen = PeopleShaders.SheenLight;
                row["sheenLight"] = new JsonArray(Math.Round(sheen.X, 4), Math.Round(sheen.Y, 4), Math.Round(sheen.Z, 4));
                string Pairs(IEnumerable<(double Body, double Edge)> xs) => string.Join(", ", xs.Select(s => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{s.Body:F1}/{s.Edge:F1}")));
                var metalRead = sOn.Take(5).Select(s => s.Edge - s.Body).Min();
                var metalReadOff = sOff.Take(5).Select(s => s.Edge - s.Body).Min();
                var clothRead = sOn[^1].Edge - sOn[^1].Body;
                var bodyLift = sOn.Zip(sOff, (a, b) => a.Body - b.Body).Take(5).Max();
                row["metalEdgeRead"] = Math.Round(metalRead, 2);
                row["metalEdgeReadSheenOff"] = Math.Round(metalReadOff, 2);
                row["clothEdgeRead"] = Math.Round(clothRead, 2);
                r.Line($"time {name}: edge sheen light {sheen.X:0.000} {sheen.Y:0.000} {sheen.Z:0.000}; body/edge luma (metal T1-T4, mail T2, cloth T2) {Pairs(sOn)}; sheen held off {Pairs(sOff)}; the least metal edge-over-body {metalRead:F1} (held off {metalReadOff:F1}) against cloth's {clothRead:F1}; the sheen moves a metal body by at most {bodyLift:F2}");
                if (name == "night" && bodyLift > NightGlowLuma)
                    r.Errors.Add($"[gear] night: the edge sheen lifts a metal body by {bodyLift:F2} luma (more than {NightGlowLuma}: metal must read by its edge, never glow)");
                if (name == "night" && metalRead < clothRead + NightEdgeRead)
                    r.Errors.Add($"[gear] night: a metal's edge stands {metalRead:F1} luma over its body against cloth's {clothRead:F1} (want {NightEdgeRead} more): at night metal reads like cloth (spec 16 #77)");
                if (Math.Abs(sOn[^1].Body - sOff[^1].Body) > 0.5 || Math.Abs(sOn[^1].Edge - sOff[^1].Edge) > 0.5)
                    r.Errors.Add($"[gear] {name}: the edge sheen moved matte cloth (it must touch metal only)");
            }
            else
            {
                r.Line($"time {name}: luma (metal T1-T4, mail T2, cloth T2) {Fmt(lumOn)} (ground reflection held off)");
            }
            table.Add(row);
        }
        strip.SavePng(Path.Combine(dir, "tod_strip.png"));
        r.Line("time-of-day strip -> tod_strip.png: columns noon, dawn, dusk, last light, night; " + (before ? "one row (the ground reflection held off)" : "top row everything on (FW4w), middle row the ground reflection held off, bottom row the edge sheen held off (FW3b's metal)") + "; in each picture metal T1-T4, mail T2 and cloth T2 left to right, 3.2 tiles from 22 degrees above");
        r.Json["timeOfDay"] = table;
        foreach (var mi in spawned) Despawn(mi);
        await Frames(2);
    }

    /// <summary>FW4w: how far, in luma, a metal's edge must stand over its body beyond what cloth's does at night, for the
    /// metal to read as metal (spec 16 #77). FW3b's response measured below it (the sheen held off: 5.4 against cloth's
    /// 0.6, w19/FW4w/cap/b1); FW4w's measured 18.2. The bar is a read a viewer sees at a glance.</summary>
    private const double NightEdgeRead = 6.0;

    /// <summary>FW4w: every spawned cylinder's own pixels, from one mask pass (the body mask shader on each cylinder, the
    /// mask environment, the ground hidden): a pixel is a cylinder's when the mask covers it and it lies in that cylinder's
    /// projected box (the cylinders stand 0.3 tiles apart, so the boxes never share a covered pixel).</summary>
    private async Task<List<Vector2I>[]> CylinderPixels(IReadOnlyList<MeshInstance3D> spawned)
    {
        var keep = spawned.Select(mi => mi.MaterialOverride).ToArray();
        SetMaskMode(true, null);
        foreach (var mi in spawned) mi.MaterialOverride = BodyShaders.Mask;
        await Frames(2);
        var mask = await Shot(null);
        SetMaskMode(false, null);
        for (var i = 0; i < spawned.Count; i++) spawned[i].MaterialOverride = keep[i];
        await Frames(2);
        mask.Convert(Image.Format.Rgba8);
        var result = new List<Vector2I>[spawned.Count];
        for (var i = 0; i < spawned.Count; i++)
        {
            var at = spawned[i].GlobalPosition;
            var a = _cam.UnprojectPosition(at + new Vector3(-0.14f, CylMidY - 0.5f * CylLen - 0.05f, -0.14f));
            var b = _cam.UnprojectPosition(at + new Vector3(0.14f, CylMidY + 0.5f * CylLen + 0.05f, 0.14f));
            var c = _cam.UnprojectPosition(at + new Vector3(-0.14f, CylMidY + 0.5f * CylLen + 0.05f, 0.14f));
            var d = _cam.UnprojectPosition(at + new Vector3(0.14f, CylMidY - 0.5f * CylLen - 0.05f, -0.14f));
            int x0 = (int)MathF.Max(0, MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X))), x1 = (int)MathF.Min(Px - 1, MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X)));
            int y0 = (int)MathF.Max(0, MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y))), y1 = (int)MathF.Min(Px - 1, MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y)));
            var list = new List<Vector2I>();
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                    if (mask.GetPixel(x, y).R > 0.5f) list.Add(new Vector2I(x, y));
            result[i] = list;
        }
        return result;
    }

    /// <summary>FW4w: a standing cylinder's BODY and EDGE values over its own pixels, in luma (0-255), row by row of its
    /// side (the top and bottom eighths left out, where the caps and their rims are): the body is the middle 40% of each
    /// row's width, the edge the outer 15% on each side - the silhouette that turns away from the eye, where a painter
    /// puts metal's rim. Cloth's edge falls off (Lambert); metal's must stand off its body.</summary>
    private static (double Body, double Edge) EdgeStats(Image img, List<Vector2I> pixels)
    {
        if (pixels.Count == 0) return (0, 0);
        int y0 = pixels.Min(p => p.Y), y1 = pixels.Max(p => p.Y);
        var cut = (y1 - y0) / 8;
        double body = 0, edge = 0;
        int nb = 0, ne = 0;
        foreach (var row in pixels.Where(p => p.Y >= y0 + cut && p.Y <= y1 - cut).GroupBy(p => p.Y))
        {
            int x0 = row.Min(p => p.X), x1 = row.Max(p => p.X);
            var w = x1 - x0 + 1;
            if (w < 8) continue;
            foreach (var p in row)
            {
                var f = (p.X - x0 + 0.5) / w;
                var l = Luma(img.GetPixelv(p));
                if (f is > 0.3 and < 0.7) { body += l; nb++; }
                else if (f < 0.15 || f > 0.85) { edge += l; ne++; }
            }
        }
        return (nb == 0 ? 0 : body / nb, ne == 0 ? 0 : edge / ne);
    }

    private static string Fmt(IEnumerable<double> xs) => string.Join(", ", xs.Select(x => x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>A picture into a strip's cell, half size.</summary>
    private static void Blit(Image strip, Image img, int col, int row)
    {
        var c = (Image)img.Duplicate();
        c.Convert(Image.Format.Rgba8);
        c.Resize(Px / 2, Px / 2, Image.Interpolation.Lanczos);
        strip.BlitRect(c, new Rect2I(0, 0, Px / 2, Px / 2), new Vector2I(col * Px / 2, row * Px / 2));
    }

    // =================================================================================================================
    // 3. Mail under plate on dressed figures
    // =================================================================================================================

    /// <summary>The dressed figure's coat: the legacy mail family's coat (torso, sleeves, the skirt and its hem) worn UNDER
    /// the heavy family's plate (cuirass, breastplate, ridge, pauldrons and their lames, the fauld and the gorget), every
    /// piece steel at <paramref name="tier"/>, the mail on the mail stratum (so it reads the mail family) and the plate on
    /// the rigid stratum. The layers are set so the plate masks the coat where it covers it (the coat under the cuirass,
    /// the skirt's top under the fauld) and the coat shows where the plate stops: at the armhole and the upper arm under
    /// the pauldrons, and as the skirt below the fauld - the owner's "underneath and visible through gaps of armor".</summary>
    private static Func<LookContext, WornGear> HeavyOverMail(int tier, string? mailMaterial = null, string? plateMaterial = null) => ctx =>
    {
        var kit = ctx.Kit;
        var pieces = new List<LookPiece>();
        void Add(string family, int step, string stratum, Func<string, int, int> layer, string? material, params string[] skip)
        {
            // PiecesFor is the one resolver of a family's steps (cumulative through the step, replacements applied).
            var fam = kit.Families["chestplate"][family];
            foreach (var id in kit.PiecesFor(fam, step, fam.VariantsAt(step).Count == 0 ? -1 : 0))
            {
                if (skip.Any(x => id.StartsWith(x, StringComparison.Ordinal))) continue;
                var kp = kit.Pieces[id];
                var mat = kp.Material ?? material ?? "steel";
                pieces.Add(new LookPiece(id, mat, layer(id, kp.Layer), kp.Slot, kp.Surface, kp.EquipSlot, "") { Tier = tier, Stratum = stratum });
            }
        }
        // The coat at layers 1 (torso, sleeves) and 2 (the skirt and its hem, under the fauld's 3).
        Add("mail", 2, "mail", (_, l) => Math.Min(l, 2), mailMaterial, "pad.", "mail.belt");
        // The plate: the cuirass lifted to 2 over the coat's torso, everything else at its own layer; the arming sleeves
        // are the coat's here.
        Add("heavy", 2, "rigid", (id, l) => id == "plate.torso" ? 2 : l, plateMaterial, "arming.sleeve");
        return new WornGear(pieces, (float)kit.Families["chestplate"]["heavy"].ArmSplayDeg);
    };

    private static readonly (string Name, float Yaw, float Pitch, float Fov, float Dist, bool Eye)[] DressedViews =
    {
        ("close_tq", 40f, -10f, 0f, 3f, false), ("eye8", 0f, 0f, 0f, 8f, true), ("eye8_tq", 45f, 0f, 0f, 8f, true),
        ("eye14", 0f, 0f, 0f, 14f, true), ("game8", 20f, -18.3f, 72f, 8f, false), ("game14", 20f, -18.3f, 72f, 14f, false),
    };

    private async Task DressedMail(DetailRecord r, string dir)
    {
        // FW3b's second pass: the same T2 figure as a VILLAGER (muted, no mark, no flair), so the sheet shows the muted family
        // look - the quieter ring-hole colour and the tint muted after it (D20 after the tint, D188, R6) - beside the player's.
        var figures = new (string Id, string Race, int Tier, bool Muted)[]
        {
            ("planoman.t2", KitCatalog.Planoman, 2, false), ("nerrus.t2", "nerrus", 2, false), ("planoman.t4", KitCatalog.Planoman, 4, false),
            ("planoman.t2.villager", KitCatalog.Planoman, 2, true),
        };
        var eyeFov = VerticalFov(EyeFovH);
        var table = new JsonArray();
        foreach (var (id, race, tier, muted) in figures)
        {
            var sub = Path.Combine(dir, "dressed", id);
            Directory.CreateDirectory(sub);
            RaceFig F(string tag, string? mailMat, string? plateMat)
                => Fig($"gear.{id}.{tag}", "dressed", race) with { Set = "gear", Worn = HeavyOverMail(tier, mailMat, plateMat) };
            // A: the figure; B: the coat in the marked material; C: the plate in the marked material. Same geometry,
            // same pose, same masking (a material changes no triangle), so the pixels that change are the layer's own.
            var figs = new[] { F("a", null, null), F("b", "unknown", null), F("c", null, "unknown") };
            var bodies = new List<RaceBody>();
            try
            {
                foreach (var f in figs) bodies.Add(SpawnRace(f, muted ? AsVillager(ComposeLook(f)) : ComposeLook(f), Vector3.Zero));
                foreach (var b in bodies) b.Root.Visible = false;
                if (!await WaitReady(bodies))
                {
                    r.Errors.Add($"[gear] dressed {id}: a look never became Ready (see the [people] warnings)");
                    continue;
                }
                for (var t = 0; t < RestTicks; t++) foreach (var b in bodies) TickRace(b, LodPoseDistance[0]);
                foreach (var b in bodies) b.Body.NameplateText = "";
                var top = bodies[0].Body.Asset!.Rest.Bounds.End.Y - bodies[0].Body.Asset!.Rig.Crouch;
                var row = new JsonObject { ["figure"] = id, ["race"] = race, ["tier"] = tier, ["muted"] = muted, ["verts"] = bodies[0].Body.Asset!.Stats[0].Verts };
                foreach (var (name, yaw, pitchDeg, fov, dist, eye) in DressedViews)
                {
                    var v = new View(name, yaw, pitchDeg, fov > 0f ? fov : eyeFov, dist, eye);
                    var target = new Vector3(0f, eye ? EyeHeight : 0.62f * top, 0f);
                    var imgs = new Image[3];
                    for (var k = 0; k < 3; k++)
                    {
                        for (var j = 0; j < 3; j++) bodies[j].Root.Visible = j == k;
                        Aim(target, v);
                        await Frames(2);
                        imgs[k] = await Shot(k == 0 ? Path.Combine(sub, name + ".png") : null);
                        imgs[k].Convert(Image.Format.Rgba8);
                    }
                    var m = LayerContrast(imgs[0], imgs[1], imgs[2]);
                    row[name] = m;
                    r.Line($"dressed {id} {name}: mail {m["mailPx"]} px luma {m["mailLuma"]} vs plate {m["platePx"]} px luma {m["plateLuma"]}: gap {m["lumaGap"]} luma, CIELAB dE {m["dE"]}");
                    SaveFigureCrop(imgs[0], _cam.UnprojectPosition(new Vector3(0f, 0.55f * top, 0f)), dist, Path.Combine(sub, name + "_crop.png"));
                }
                // FW4w (spec 16 #77): the same dressed figure AT NIGHT, with the edge sheen on and held off (FW3b's metal), so
                // plate, mail and cloth are seen apart in the dark on a body, not only on the sheet's cylinders.
                if (id == "planoman.t2")
                {
                    for (var j = 0; j < 3; j++) bodies[j].Root.Visible = j == 0;
                    _day?.SetFraction(0.00f);
                    await Frames(3);
                    foreach (var (name, yaw, pitchDeg, fov, dist, eye) in DressedViews.Where(x => x.Name is "eye8_tq" or "game14"))
                    {
                        var v = new View(name, yaw, pitchDeg, fov > 0f ? fov : eyeFov, dist, eye);
                        Aim(new Vector3(0f, eye ? EyeHeight : 0.62f * top, 0f), v);
                        await Frames(2);
                        var lit = await Shot(Path.Combine(sub, $"night_{name}.png"));
                        PeopleShaders.HoldEdgeSheen(0f);
                        var plain = await Shot(Path.Combine(sub, $"night_{name}_sheenoff.png"));
                        PeopleShaders.HoldEdgeSheen(null);
                        var centre = _cam.UnprojectPosition(new Vector3(0f, 0.55f * top, 0f));
                        SaveFigureCrop(lit, centre, dist, Path.Combine(sub, $"night_{name}_crop.png"));
                        SaveFigureCrop(plain, centre, dist, Path.Combine(sub, $"night_{name}_sheenoff_crop.png"));
                    }
                    _day?.SetFraction(NoonFraction);
                    await Frames(3);
                    r.Line($"dressed {id} at night -> dressed/{id}/night_<view>.png and _sheenoff.png (the edge sheen held off, FW3b's metal), eye8_tq and game14, with _crop.png");
                }
                table.Add(row);
            }
            finally
            {
                foreach (var b in bodies) b.Root.QueueFree();
                await Frames(2);
            }
        }
        r.Json["dressed"] = table;
        r.Line("dressed figures -> dressed/<figure>/<view>.png (the figure) and <view>_crop.png (the figure's middle enlarged to one size): heavy plate (rigid stratum) over a mail coat (mail stratum), steel; close_tq 3 tiles, eye8 front and three-quarter, eye14, game8, game14");
    }

    /// <summary>A player-composed look as a villager wears it (spec 4.5's flags, D20): muted, its underlayer tint muted, no
    /// mark and no flair; every identity field kept. The sheet's stand-in for NpcLook, which composes a villager from role
    /// presets and would not put heavy plate over a mail coat.</summary>
    private LookRecipe AsVillager(LookRecipe l)
    {
        var rule = (_ctx?.Npc ?? NpcLooksConfig.BuiltIn).Muted;
        return new LookRecipe
        {
            KitVersion = l.KitVersion, Race = l.Race, Build = l.Build, Head = l.Head, SkinTone = l.SkinTone, AccentTone = l.AccentTone,
            WingOutDeg = l.WingOutDeg, WingBackDeg = l.WingBackDeg, HairTone = l.HairTone,
            UnderlayerTint = RoleTints.Mute(l.UnderlayerTint, rule), Muted = true, ArmSplayDeg = l.ArmSplayDeg, Pieces = l.Pieces,
            Held = l.Held, Flair = Array.Empty<FlairItem>(), Mark = false, DevMarker = false, Notices = l.Notices,
        };
    }

    /// <summary>
    /// The visible mail and plate of a dressed figure, from three pictures of one pose: <paramref name="a"/> as drawn,
    /// <paramref name="mailMarked"/> with the coat in the marked material, <paramref name="plateMarked"/> with the plate
    /// in it. A pixel is the coat's where A and the coat-marked picture differ by more than 0.06 in any channel (the
    /// marked magenta is far from steel and from every shadow of it), the plate's likewise, and in neither where both
    /// differ (a pixel no single layer owns). Returns each layer's pixel count, mean luma (0-255) and the CIELAB
    /// difference of their mean colours (dE76), in A.
    /// </summary>
    private static JsonObject LayerContrast(Image a, Image mailMarked, Image plateMarked)
    {
        double[] mail = new double[3], plate = new double[3];
        int nm = 0, np = 0;
        for (var y = 0; y < a.GetHeight(); y++)
            for (var x = 0; x < a.GetWidth(); x++)
            {
                var c = a.GetPixel(x, y);
                bool Diff(Color o) => Math.Max(Math.Abs(o.R - c.R), Math.Max(Math.Abs(o.G - c.G), Math.Abs(o.B - c.B))) > 0.06f;
                var isMail = Diff(mailMarked.GetPixel(x, y));
                var isPlate = Diff(plateMarked.GetPixel(x, y));
                if (isMail == isPlate) continue;
                var t = isMail ? mail : plate;
                t[0] += c.R; t[1] += c.G; t[2] += c.B;
                if (isMail) nm++; else np++;
            }
        Color Mean(double[] s, int n) => n == 0 ? Colors.Black : new Color((float)(s[0] / n), (float)(s[1] / n), (float)(s[2] / n));
        var cm = Mean(mail, nm);
        var cp = Mean(plate, np);
        var (l1, a1, b1) = Lab(cm);
        var (l2, a2, b2) = Lab(cp);
        return new JsonObject
        {
            ["mailPx"] = nm, ["platePx"] = np, ["mailLuma"] = Math.Round(Luma(cm), 2), ["plateLuma"] = Math.Round(Luma(cp), 2),
            ["lumaGap"] = Math.Round(Luma(cp) - Luma(cm), 2), ["mailHex"] = Hex(cm), ["plateHex"] = Hex(cp),
            ["dE"] = Math.Round(Math.Sqrt((l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2)), 2),
        };
    }

    /// <summary>CIELAB (D65) of an sRGB colour, the T33 formula.</summary>
    private static (double L, double A, double B) Lab(Color c)
    {
        static double Lin(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        var x = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047;
        var y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        var z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883;
        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116.0;
        return (116 * F(y) - 16, 500 * (F(x) - F(y)), 200 * (F(y) - F(z)));
    }

    /// <summary>The figure's middle at one displayed size: a square of 1.6 tiles' worth of pixels at that distance,
    /// enlarged nearest-neighbour to 540 px, so 8 and 14 tiles show their real pixels as blocks (the atlas grid's rule).</summary>
    private static void SaveFigureCrop(Image img, Vector2 centre, float dist, string path)
    {
        const int cell = 540;
        var tilesPx = Px / (2f * dist * MathF.Tan(Mathf.DegToRad(VerticalFov(EyeFovH)) * 0.5f));
        var crop = Math.Clamp((int)MathF.Round(1.6f * tilesPx), 16, Px);
        var rect = new Rect2I(Math.Clamp((int)centre.X - crop / 2, 0, Px - crop), Math.Clamp((int)centre.Y - crop / 2, 0, Px - crop), crop, crop);
        var c = img.GetRegion(rect);
        c.Resize(cell, cell, crop >= cell ? Image.Interpolation.Lanczos : Image.Interpolation.Nearest);
        c.SavePng(path);
    }

    // =================================================================================================================
    // 4. The energy membrane
    // =================================================================================================================

    /// <summary>
    /// A real membrane part beside a Solteria: a wing-like fan of the body mesher's own <c>membrane</c> kind (a sheet
    /// lofted between four spars) on the swatch word <c>membrane</c> with the shading class flame, and the spars as thin
    /// metal lofts on the Solteria's armature colour, meshed as a loose piece on the standard lattice, assembled by
    /// LookAssembler and uploaded by PeopleAssets at LOD0 (ToDetailLookMesh: its film surface draws the membrane's detail
    /// variant) and LOD1 (ToLookMesh: the lite variant). It stands in for LC9's wings (the first user), which put the same
    /// part kind on the same swatch in the kit; the sheet says so.
    /// </summary>
    private async Task MembraneDemo(DetailRecord r, string dir, GearDetailsConfig details)
    {
        var sub = Path.Combine(dir, "membrane");
        Directory.CreateDirectory(sub);
        var configs = PeopleConfigs.Current;
        var assembler = new LookAssembler(_kitCatalog, _cfg, _palette, configs.Npc.Muted, configs.Gear.SlotCodes, _par) { Details = details };
        var builder = new PieceBuilder(_kit, _palette, configs.Npc.Muted);
        var lattice = _kit.Lattice("standard");
        var unit = _kit.BaseRecipe(KitCatalog.Planoman, "standard", PeopleKit.Heads[0]).Unit;
        var notes = new List<string>();
        // In tiles, then to plan units: the root at the shoulder, the leading spar arching up and out (local +X, the span),
        // three more fanning down, the sheet bowed a little back (local +Z, which the root's turn below points behind her).
        var spars = new[]
        {
            new[] { new Vector3(0f, 0f, 0f), new Vector3(0.22f, 0.34f, 0.03f), new Vector3(0.52f, 0.56f, 0.08f) },
            new[] { new Vector3(0f, 0f, 0f), new Vector3(0.32f, 0.20f, 0.05f), new Vector3(0.66f, 0.30f, 0.09f) },
            new[] { new Vector3(0f, 0f, 0f), new Vector3(0.34f, 0.02f, 0.05f), new Vector3(0.62f, 0.00f, 0.08f) },
            new[] { new Vector3(0f, 0f, 0f), new Vector3(0.24f, -0.16f, 0.04f), new Vector3(0.42f, -0.30f, 0.06f) },
        };
        JsonArray Pts(IEnumerable<Vector3> ps) => new(ps.Select(p => (JsonNode?)new JsonArray((double)(p.X / unit), (double)(p.Y / unit), (double)(p.Z / unit))).ToArray());
        var parts = new List<JsonObject>
        {
            new()
            {
                ["id"] = "film", ["kind"] = "membrane", ["swatch"] = "membrane", ["rides"] = "root", ["thickness"] = (double)(0.006f / unit),
                ["scallop"] = new JsonArray(3.0, (double)(0.035f / unit)), ["spars"] = new JsonArray(spars.Select(s => (JsonNode?)Pts(s)).ToArray()),
            },
        };
        for (var i = 0; i < spars.Length; i++)
            parts.Add(new JsonObject
            {
                ["id"] = $"spar{i}", ["kind"] = "loft", ["swatch"] = "body", ["rides"] = "root", ["fuse"] = "detail", ["ctrl"] = Pts(spars[i]),
                ["prof"] = new JsonArray(new JsonArray(0.0, (double)(0.014f / unit), (double)(0.014f / unit)), new JsonArray(1.0, (double)(0.005f / unit), (double)(0.005f / unit))),
                ["caps"] = new JsonArray("flat", "point"),
            });
        var block = BlockOf(_ctx!.Kit, "solteria");
        var spar = block?.Palette is { } pal && pal.TryGetValue("armature", out var arm) ? arm.Hex : "#A29E95";
        var palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal)
        {
            ["body"] = builder.Swatch("body", spar, MatClass.Metal, 0f),
            // The film's colour (a warm light gold, a stand-in: LC9 picks the Solteria's) on the flame class, so the mesher
            // puts it on the film surface; its emit is the class's required glow and the membrane row's emit is the look.
            ["membrane"] = builder.Swatch("membrane", MembraneDemoHex, MatClass.Flame, 0.5f),
            [PieceBuilder.MissSwatch] = builder.Swatch(PieceBuilder.MissSwatch, _palette.Flair.Miss, MatClass.Matte, 0f),
        };
        var piece = new LookPiece("membrane.demo", "", 2, "BACK", "body", "", "");
        var recipe = SheetRecipe("membrane.demo", parts, palette, lattice, unit, notes);
        var mesh = assembler.MeshLoose(piece, recipe);
        var lod0 = assembler.AssembleLoose(mesh, "0", out var n0);
        var lod1 = assembler.AssembleLoose(mesh, "1", out var n1);
        foreach (var n in notes.Concat(n0).Concat(n1).Distinct()) r.Line($"membrane demo: notice {n}");
        // The demo swatch as a race palette would carry it must pass the race lints a real one meets: D96 as D196 amends it
        // (ChannelLint.RaceGlowRefusal, the predicate KitCatalog's palette lint is to call) and D103's 0.43.
        if (ChannelLint.RaceGlowRefusal(ChannelLint.MembraneRole, ChannelLint.MembraneShading, 0.5) is { } glow)
            r.Errors.Add($"[gear] membrane: the demo swatch is refused as a race swatch: {glow}");
        var demoSat = LookColor.FromHex(MembraneDemoHex).ToHsv().S;
        r.Line($"membrane demo: swatch {MembraneDemoHex}, saturation {demoSat:0.000} (D103: at most 0.43), glow admitted by ChannelLint (D196)");
        if (demoSat > 0.43 + 1e-9) r.Errors.Add($"[gear] membrane: the demo swatch {MembraneDemoHex} is at saturation {demoSat:0.000}, over D103's 0.43");
        var film0 = lod0.Core.FlameIndicesCcw.Length / 3;
        var film1 = lod1.Core.FlameIndicesCcw.Length / 3;
        r.Json["membrane"] = new JsonObject
        {
            ["filmTrianglesLod0"] = film0, ["solidTrianglesLod0"] = lod0.Core.IndicesCcw.Length / 3, ["filmTrianglesLod1"] = film1,
            ["row"] = MaterialPaletteConfig.FilmRow, ["colour"] = MembraneDemoHex,
        };
        r.Line($"membrane demo: the mesher put {film0} triangles on the film surface at LOD0 ({lod0.Core.IndicesCcw.Length / 3} solid: the spars), {film1} at LOD1");
        if (film0 == 0) r.Errors.Add("[gear] membrane: the flame-class membrane part reached no film surface");

        var detailMesh = PeopleAssets.ToDetailLookMesh(lod0);
        var liteMesh = PeopleAssets.ToLookMesh(lod1.Core);
        if (detailMesh.GetSurfaceCount() != 2 || liteMesh.GetSurfaceCount() != 2)
            r.Errors.Add($"[gear] membrane: the uploads carry {detailMesh.GetSurfaceCount()} and {liteMesh.GetSurfaceCount()} surfaces (want the solid and the film)");

        // A Solteria for scale and colour (bare, at rest, facing +X: the lab's yaw 0 is her front), and the wing fanning out
        // sideways (+Z) from behind her shoulder, the sheet bowed toward her back (-X).
        var sol = Fig("gear.membrane.solteria", "membrane", "solteria") with { Set = "gear" };
        var body = SpawnRace(sol, ComposeLook(sol), Vector3.Zero);
        var shoulder = new Vector3(-0.10f, 1.32f, 0.10f);
        try
        {
            if (!await WaitReady(new[] { body })) { r.Errors.Add("[gear] membrane: the Solteria never became Ready"); return; }
            for (var t = 0; t < RestTicks; t++) TickRace(body, LodPoseDistance[0]);
            body.Body.NameplateText = "";
            var detail = SpawnSynth(detailMesh, PeopleShaders.DetailInstance(InkRegions.Pack(lod0.Regions), false, true, unit), shoulder);
            var lite = SpawnSynth(liteMesh, null, shoulder);
            // Local +X (the span) to world +Z, local +Z (the bow) to world -X: a turn of -90 degrees about Y.
            _synthRoots[detail].Rotation = new Vector3(0f, -MathF.PI / 2f, 0f);
            _synthRoots[lite].Rotation = new Vector3(0f, -MathF.PI / 2f, 0f);
            var eyeFov = VerticalFov(EyeFovH);
            var shots = new (string Name, View V, Vector3 Target)[]
            {
                ("close_front", new View("close_front", 0f, -5f, eyeFov, 2.4f, false), new Vector3(0f, 1.35f, 0.3f)),
                ("close_tq", new View("close_tq", 40f, -8f, eyeFov, 2.6f, false), new Vector3(0f, 1.35f, 0.3f)),
                ("close_back", new View("close_back", 200f, -8f, eyeFov, 2.6f, false), new Vector3(0f, 1.35f, 0.3f)),
                ("eye8", new View("eye8", 0f, 0f, eyeFov, 8f, true), Vector3.Zero),
                ("game14", new View("game14", 20f, -18.3f, 72f, 14f, false), new Vector3(0f, 1.0f, 0f)),
            };
            var table = new JsonArray();
            foreach (var (time, frac) in new[] { ("noon", 0.50f), ("dusk", 0.77f), ("night", 0.00f) })
            {
                _day?.SetFraction(frac);
                await Frames(3);
                foreach (var (name, v, target) in shots)
                {
                    lite.Visible = false;
                    detail.Visible = true;
                    Aim(target, v);
                    var d = await Shot(Path.Combine(sub, $"{time}_{name}.png"));
                    var row = new JsonObject { ["time"] = time, ["view"] = name };
                    if (name is "eye8" or "game14")
                    {
                        // The LOD swap: the same sheet through the lite variant (the pattern's mean) from the same place.
                        detail.Visible = false;
                        lite.Visible = true;
                        var l = await Shot(Path.Combine(sub, $"{time}_{name}_lod1.png"));
                        var box = ProjectedBox(detail);
                        row["lod0Luma"] = Math.Round(BoxLumaMean(d, box), 2);
                        row["lod1Luma"] = Math.Round(BoxLumaMean(l, box), 2);
                        r.Line($"membrane {time} {name}: the sheet's box luma LOD0 {row["lod0Luma"]} vs LOD1 {row["lod1Luma"]}");
                    }
                    table.Add(row);
                }
            }
            r.Json["membraneShots"] = table;
            r.Line("membrane -> membrane/<time>_<view>.png: a membrane part (flame-class swatch 'membrane', the energy row) fanned from a Solteria's shoulder height beside her; close front, three-quarter and back at 2.4-2.6 tiles, eye8, game14; noon, dusk, night; <view>_lod1.png the same sheet through the lite variant");
            Despawn(detail);
            Despawn(lite);
        }
        finally
        {
            body.Root.QueueFree();
            _day?.SetFraction(NoonFraction);
            await Frames(2);
        }
    }

    // =================================================================================================================
    // 4b. FW4w: the Solteria's own film (the bold membrane, rule 4; JC3-6 and JC3-7)
    // =================================================================================================================

    /// <summary>The Solteria's views: the back three-quarter (the wings face the camera) and the front, close, at 8 tiles
    /// from the eye, and at 14 and 28 tiles from the game camera (JC3-6's "game distance" and "28-56 tiles").</summary>
    private static readonly (string Name, float Yaw, float Pitch, float Fov, float Dist, bool Eye)[] FilmViews =
    {
        ("close_back", 200f, -8f, 0f, 3.2f, false), ("eye8_back", 160f, 0f, 0f, 8f, true), ("eye8_front", 20f, 0f, 0f, 8f, true),
        ("game14_back", 160f, -18.3f, 72f, 14f, false), ("game14", 20f, -18.3f, 72f, 14f, false), ("game28_back", 160f, -18.3f, 72f, 28f, false),
    };

    /// <summary>
    /// FW4w: the Solteria's own wings - LC9's membranes on JC3's film surface, drawn by the energy row - as a player with
    /// the wings folded and spread and as a VILLAGER with them spread (muted: JC3-7), at noon, dusk and night, from the
    /// views above. Each picture is taken twice, the second with the film surface drawn in a flat marked colour, so the
    /// film's own pixels are known exactly (the pixels that change); the sheet prints their count, mean colour, HSV
    /// saturation and luma, so "the film reads bold at game distance" and "a villager's film is quieter" are numbers
    /// beside the pictures. It is the first user the owner sees, and the read the energy row is tuned on.
    /// </summary>
    private async Task SolteriaFilm(DetailRecord r, string dir)
    {
        if (BlockOf(_ctx!.Kit, "solteria") is null)
        {
            r.Line("solteria film: the kit has no Solteria block; nothing to draw");
            return;
        }
        var figs = new (string Id, float Spread, bool Muted)[] { ("player.folded", 0f, false), ("player.spread", 1f, false), ("villager.spread", 1f, true) };
        var marker = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0f, 1f), ResourceName = "FilmMarker" };
        var bodies = new List<RaceBody>();
        var table = new JsonArray();
        var sat = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        try
        {
            foreach (var (id, spread, muted) in figs)
            {
                var f = Fig($"gear.film.{id}", "film", "solteria", spread: spread) with { Set = "gear" };
                var look = ComposeLook(f);
                bodies.Add(SpawnRace(f, muted ? AsVillager(look) : look, Vector3.Zero));
            }
            foreach (var b in bodies) b.Root.Visible = false;
            if (!await WaitReady(bodies)) { r.Errors.Add("[gear] solteria film: a look never became Ready (see the [people] warnings)"); return; }
            for (var t = 0; t < RestTicks; t++) foreach (var b in bodies) TickRace(b, LodPoseDistance[0]);
            foreach (var b in bodies) b.Body.NameplateText = "";
            var eyeFov = VerticalFov(EyeFovH);
            foreach (var (time, frac) in new[] { ("noon", 0.50f), ("dusk", 0.77f), ("night", 0.00f) })
            {
                _day?.SetFraction(frac);
                await Frames(3);
                for (var k = 0; k < bodies.Count; k++)
                {
                    var b = bodies[k];
                    var (id, spread, _) = figs[k];
                    var sub = Path.Combine(dir, "solteria", id);
                    Directory.CreateDirectory(sub);
                    for (var j = 0; j < bodies.Count; j++) bodies[j].Root.Visible = j == k;
                    var top = b.Body.Asset!.Rest.Bounds.End.Y - b.Body.Asset!.Rig.Crouch;
                    foreach (var (name, yaw, pitchDeg, fov, dist, eye) in FilmViews)
                    {
                        // The body is ticked at this view's distance, so it draws the level of detail the game would there.
                        for (var t = 0; t < 3; t++) TickRace(b, dist);
                        var v = new View(name, yaw, pitchDeg, fov > 0f ? fov : eyeFov, dist, eye);
                        var target = new Vector3(0f, eye ? EyeHeight : 0.62f * top, 0f);
                        Aim(target, v);
                        await Frames(2);
                        var img = await Shot(Path.Combine(sub, $"{time}_{name}.png"));
                        img.Convert(Image.Format.Rgba8);
                        var mesh = b.Body.MeshInstance;
                        var hasFilm = mesh?.Mesh is { } m && m.GetSurfaceCount() > 1;
                        Image? marked = null;
                        if (hasFilm)
                        {
                            mesh!.SetSurfaceOverrideMaterial(1, marker);
                            marked = await Shot(null);
                            mesh.SetSurfaceOverrideMaterial(1, null);
                            marked.Convert(Image.Format.Rgba8);
                        }
                        var row = FilmRead(img, marked);
                        row["figure"] = id; row["time"] = time; row["view"] = name; row["lod"] = (int)b.Body.Lod;
                        table.Add(row);
                        r.Line($"solteria film {id} {time} {name}: {row["filmPx"]} film px, mean {row["hex"]} (saturation {row["sat"]}, luma {row["luma"]}), LOD{row["lod"]}");
                        if ((int)row["filmPx"]! == 0 && spread > 0f)
                            r.Errors.Add($"[gear] solteria film {id} {time} {name}: no film pixel was drawn");
                        if ((int)row["filmPx"]! > 0)
                        {
                            if (!sat.TryGetValue(id, out var list)) sat[id] = list = new List<double>();
                            list.Add((double)row["sat"]!);
                        }
                        SaveFilmCrop(img, _cam.UnprojectPosition(new Vector3(0f, 0.55f * top, 0f)), dist, v.Fov, Path.Combine(sub, $"{time}_{name}_crop.png"));
                    }
                }
            }
            // JC3-7: the villager's film is drawn quieter than the player's (its colour muted before the film's gain).
            if (sat.TryGetValue("player.spread", out var ps) && sat.TryGetValue("villager.spread", out var vs) && ps.Count > 0 && vs.Count > 0)
            {
                r.Line($"solteria film: mean drawn saturation player {ps.Average():0.000} vs villager {vs.Average():0.000}");
                if (vs.Average() >= ps.Average())
                    r.Errors.Add($"[gear] solteria film: the villager's film is drawn as saturated as the player's ({vs.Average():0.000} vs {ps.Average():0.000}; JC3-7)");
            }
            r.Json["solteriaFilm"] = table;
            r.Line("solteria film -> solteria/<figure>/<time>_<view>.png and _crop.png: the Solteria's own wings (LC9's membranes, the energy row) as a player folded and spread and as a villager spread; close back three-quarter at 3.2 tiles, eye8 back and front, game14 back and front, game28 back; noon, dusk, night");
        }
        finally
        {
            foreach (var b in bodies) b.Root.QueueFree();
            _day?.SetFraction(NoonFraction);
            await Frames(2);
        }
    }

    /// <summary>FW4w: the film's own pixels (where the marked picture differs from the drawn one by more than 0.06 in any
    /// channel) and their mean colour, HSV saturation (sRGB) and luma, as drawn.</summary>
    private static JsonObject FilmRead(Image drawn, Image? marked)
    {
        double sr = 0, sg = 0, sb = 0;
        var n = 0;
        if (marked is not null)
            for (var y = 0; y < drawn.GetHeight(); y++)
                for (var x = 0; x < drawn.GetWidth(); x++)
                {
                    var c = drawn.GetPixel(x, y);
                    var o = marked.GetPixel(x, y);
                    if (Math.Max(Math.Abs(o.R - c.R), Math.Max(Math.Abs(o.G - c.G), Math.Abs(o.B - c.B))) <= 0.06f) continue;
                    sr += c.R; sg += c.G; sb += c.B;
                    n++;
                }
        var mean = n == 0 ? Colors.Black : new Color((float)(sr / n), (float)(sg / n), (float)(sb / n));
        var mx = Math.Max(mean.R, Math.Max(mean.G, mean.B));
        var s = mx > 0 ? (mx - Math.Min(mean.R, Math.Min(mean.G, mean.B))) / mx : 0;
        return new JsonObject { ["filmPx"] = n, ["hex"] = Hex(mean), ["sat"] = Math.Round(s, 3), ["luma"] = Math.Round(Luma(mean), 2) };
    }

    /// <summary>FW4w: the figure's middle at one displayed size, 2.6 tiles' worth of pixels at that distance and field of view
    /// (the spread wings span about 1.5 tiles), enlarged nearest-neighbour to 540 px so far views show their real pixels.</summary>
    private static void SaveFilmCrop(Image img, Vector2 centre, float dist, float fovDeg, string path)
    {
        const int cell = 540;
        var tilesPx = Px / (2f * dist * MathF.Tan(Mathf.DegToRad(fovDeg) * 0.5f));
        var crop = Math.Clamp((int)MathF.Round(2.6f * tilesPx), 16, Px);
        var rect = new Rect2I(Math.Clamp((int)centre.X - crop / 2, 0, Px - crop), Math.Clamp((int)centre.Y - crop / 2, 0, Px - crop), crop, crop);
        var c = img.GetRegion(rect);
        c.Resize(cell, cell, crop >= cell ? Image.Interpolation.Lanczos : Image.Interpolation.Nearest);
        c.SavePng(path);
    }

    /// <summary>The demo film's colour, a warm light gold (a stand-in for the Solteria's, which LC9 picks). FW3b's second
    /// pass: HSV saturation 0.43, inside D103's cap for a race palette swatch that is not a colour key (the membrane is
    /// not a key: the assembler solves only three keys, fact 92), so a race may use exactly this swatch; the first pass's
    /// #F2CC7A was 0.50.</summary>
    private const string MembraneDemoHex = "#F2D08A";

    /// <summary>The screen box of a spawned mesh's world AABB, its middle 60%.</summary>
    private Rect2I ProjectedBox(MeshInstance3D mi)
    {
        var aabb = mi.GlobalTransform * mi.GetAabb();
        var lo = new Vector2(float.MaxValue, float.MaxValue);
        var hi = -lo;
        for (var i = 0; i < 8; i++)
        {
            var p = _cam.UnprojectPosition(aabb.GetEndpoint(i));
            lo = lo.Min(p);
            hi = hi.Max(p);
        }
        var size = hi - lo;
        var x0 = (int)(lo.X + 0.2f * size.X);
        var y0 = (int)(lo.Y + 0.2f * size.Y);
        return new Rect2I(Math.Clamp(x0, 0, Px - 1), Math.Clamp(y0, 0, Px - 1), Math.Max(1, (int)(0.6f * size.X)), Math.Max(1, (int)(0.6f * size.Y)));
    }
}
