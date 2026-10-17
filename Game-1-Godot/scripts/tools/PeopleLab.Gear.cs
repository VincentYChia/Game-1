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
        r.Line($"groundReflection: strength {g.Strength}, horizonSoft {g.HorizonSoft}, roughWiden {g.RoughWiden}");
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
        }
        finally
        {
            PeopleShaders.HoldGroundStrength(null);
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
        var table = new JsonArray();
        var strip = Image.CreateEmpty(Px / 2 * GearTimes.Length, Px / 2 * (before ? 1 : 2), false, Image.Format.Rgba8);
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
            }
            else
            {
                r.Line($"time {name}: luma (metal T1-T4, mail T2, cloth T2) {Fmt(lumOn)} (ground reflection held off)");
            }
            table.Add(row);
        }
        strip.SavePng(Path.Combine(dir, "tod_strip.png"));
        r.Line("time-of-day strip -> tod_strip.png: columns noon, dawn, dusk, last light, night; " + (before ? "one row (the ground reflection held off)" : "top row with the ground reflection, bottom row held off") + "; in each picture metal T1-T4, mail T2 and cloth T2 left to right, 3.2 tiles from 22 degrees above");
        r.Json["timeOfDay"] = table;
        foreach (var mi in spawned) Despawn(mi);
        await Frames(2);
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
