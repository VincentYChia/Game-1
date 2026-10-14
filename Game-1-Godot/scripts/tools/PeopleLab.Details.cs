using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// PeopleLab's `details` set (people spec 12.1, 5.12; F2e owns this file in step F2, spec 14.1.2.4-14.1.2.5).
//
// WHAT IT IS. The fidelity substrate's own sheet, drawn on a SYNTHETIC channel mesh: no person, no piece, no assembly -
// a cylinder whose every channel (the chart, the signed edge distance, the region indices, the family and tier, the
// finish bytes) is written here, uploaded through the people-only upload (PeopleAssets.ToDetailLookMesh, the game's own)
// and drawn by the game's own detail variants. So what it shows is the shader and the upload alone, before F2b's modules
// and F2d's channels exist: every atlas layer on a cylinder at 4, 8, 14 and 20 tiles, and the finish rows per shading
// class x tier at noon, plus the checks of API.md B2, B3, B9 and B10. The REAL details sheet (F2b's modules on their
// hosts through F2d's channels in these shaders, at LOD-H, LOD0, LOD1 and LOD2) is JF's (spec 14.1.3.1).
//
// STAND-INS, SAID ON THE SHEET. F2d (the atlas generators) and F2a (the library's loader, the finish and tier rows) run
// in parallel with F2e. Where their code is not there yet, this set draws with labelled stand-ins: a stand-in atlas made
// here (21 layers, the frozen byte layout and layer order, periods dividing 256, Core-style box mips) and the library's
// numbers typed from spec 3.7.10. metrics.json and sheet.md name every stand-in used; once the real ones load (JF), the
// same code draws them and the stand-ins are never touched. A stand-in is never silent and never reaches the game.
public partial class PeopleLab
{
    /// <summary>The Foundation's detail set (spec 12.1): its own stage, no figure; not in "all" (a whole-lab capture stays
    /// the figure sets'). Called by BuildSets.</summary>
    partial void RegisterDetailsSets(LabSets sets)
    {
        sets.Add(new LabSet
        {
            Name = "details", Owner = "PeopleLab.Details.cs (F2e)", UsesLibrary = true, InAll = false, Stage = DetailsStage,
        });
    }

    // The sheet's distances (spec 14.1.3.1, F2e's done-when): the close read, eye8, the mid range and the LOD1 swap, after a
    // first DESIGN column at 1.5 tiles (the in-use rung, where a pattern's drawing itself is judged: a ring's wire, a weave's
    // over-under), so each row shows what the pattern is before what it becomes at the read ladder's distances.
    private static readonly float[] DetailDistances = { 1.5f, 4f, 8f, 14f, 20f };

    // The synthetic cylinder: a limb-sized loft standing at chest height, radius and length in tiles.
    private const float CylR = 0.08f;
    private const float CylLen = 0.5f;
    private const float CylMidY = 1.0f;
    private const int CylRings = 64;
    private const int CylSegs = 96;

    /// <summary>One pattern as the sheet draws it: the field pattern or motif, its period and contrast, its surface
    /// family and shading class, and the palette material its base colour comes from.</summary>
    private sealed record DetailSwatch(string Pattern, float Period, float Contrast, string Family, string ShadingClass, string Material);

    /// <summary>Everything the stage measured, written to metrics.json and summarised in sheet.md.</summary>
    private sealed class DetailRecord
    {
        public readonly JsonObject Json = new();
        public readonly List<string> Errors = new();
        public readonly List<string> Lines = new();
        public void Line(string s) { Lines.Add(s); GD.Print("[details] " + s); }
    }

    private async Task<IReadOnlyList<string>> DetailsStage()
    {
        var dir = Path.Combine(_shotDir, "details");
        Directory.CreateDirectory(dir);
        var r = new DetailRecord();
        r.Json["set"] = "details";
        r.Json["px"] = Px;
        if (!PeopleShaders.DetailSupported)
        {
            r.Errors.Add("[details] the detail path needs a real rendering device (a windowed run on Forward+)");
            return r.Errors;
        }

        // ---- the atlas, the library's tables and the finish rows: the real ones when they load, else labelled stand-ins
        if (PeopleShaders.DetailAvailable)
        {
            r.Json["atlas"] = "DetailAtlas.Build (Core, F2d)";
        }
        else
        {
            var layers = StandInAtlas();
            PeopleShaders.UseAtlas(PeopleAtlas.FromLayers(layers), layers, StandInPeriodsPerTile());
            r.Json["atlas"] = "STAND-IN (PeopleLab.Details.cs; DetailAtlas.Build is not there yet: " + (PeopleShaders.DetailFailure ?? "unavailable") + ")";
        }
        var details = _ctx?.Details;
        if (details is not null)
        {
            PeopleShaders.ConfigureDetails(details);
            r.Json["tables"] = "gear-details.json (the loaded library)";
        }
        else
        {
            PeopleShaders.SetDetailTables(StandInTables());
            r.Json["tables"] = "STAND-IN (spec 3.7.4, 3.7.6, 3.7.8 typed here; the library is not loaded in this run)";
        }
        r.Json["finish"] = details is not null ? "FinishRow.For (gear-details.json)" : "STAND-IN (spec 3.7.10's finish endpoints lerped by TierQuality.Q)";
        r.Json["roughnessLimiter"] = "as the game has it (on, 4.4.1's default) for every picture; off only inside B3's two measurements (API.md B7)";
        foreach (var k in new[] { "atlas", "tables", "finish" }) r.Line($"{k}: {r.Json[k]}");
        if (!PeopleShaders.DetailAvailable)
        {
            r.Errors.Add($"[details] the detail path is still off: {PeopleShaders.DetailFailure}");
            return r.Errors;
        }

        var swatches = Swatches(details);
        _cam.Fov = VerticalFov(EyeFovH);
        _ground.Visible = true;
        PeopleShaders.SetMarkLight(1f);

        await PrewarmAndLineup(r, dir, swatches);
        await AtlasGrid(r, dir, swatches);
        await FinishGrid(r, dir, details);
        await MailAgainstPlate(r, dir, swatches);
        await FadeIsMeanPreserving(r, swatches);

        r.Json["lines"] = new JsonArray(r.Lines.Select(x => (JsonNode?)x).ToArray());
        r.Json["errors"] = new JsonArray(r.Errors.Select(x => (JsonNode?)x).ToArray());
        File.WriteAllText(Path.Combine(dir, "metrics.json"), r.Json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(dir, "sheet.md"), SheetMarkdown(r));
        return r.Errors;
    }

    // =================================================================================================================
    // The synthetic channel mesh
    // =================================================================================================================

    /// <summary>
    /// The cylinder as the Foundation carrier (PeopleArrays) at a level: vertical, centred at <see cref="CylMidY"/>, the
    /// theta seam split (a duplicate column at 2 pi, as F2d splits a loft), every channel written per the frozen contract
    /// (spec 5.12.4): u = theta / 2pi x N x basePeriod with ONE repeat count N = round(circumference / basePeriod), v the
    /// height along the "bone" (tiles), z the signed distance to the cylinder's top rim (the one exposed edge, so the
    /// edge highlight shows by tier) or +4 cells where <paramref name="topEdge"/> is off, w the border region (none), the
    /// field region 0 (or none), CUSTOM3.g the family and tier (SurfaceChart.PackSubClassTier, real), flat convexity, seam
    /// weight 255, the tangent along the bone with w = +1 (constant over the part, R1), and no bind channels (a loft).
    /// </summary>
    private static PeopleArrays SynthCylinder(string level, int subClass, int tier, Color albedoSrgb, (float R, float S, float M) finish,
                                              bool field, float basePeriod, bool topEdge, float cell)
    {
        var cols = CylSegs + 1;
        var n = cols * (CylRings + 1);
        var core = new BodyArrays
        {
            Positions = new Vector3[n], Normals = new Vector3[n], Colors = new Color[n], Custom0 = new byte[4 * n], Custom1 = new byte[4 * n],
            Bones = new int[4 * n], Weights = new float[4 * n], Version = BodyMesher.LayoutVersion, Stats = default!, Rest = default!,
        };
        var floats = level != "0";
        var c2 = new float[4 * n];
        var c3 = new byte[4 * n];
        var tan = new float[4 * n];
        var circ = MathF.Tau * CylR;
        var nRep = Math.Max(1, (int)MathF.Round(circ / Math.Max(basePeriod, 1e-4f)));
        var y0 = CylMidY - 0.5f * CylLen;
        var clamp = SurfaceChart.EdgeClampCells * cell;
        byte B(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        var g = SurfaceChart.PackSubClassTier(subClass, tier);
        for (var ri = 0; ri <= CylRings; ri++)
            for (var ci = 0; ci < cols; ci++)
            {
                var i = ri * cols + ci;
                var th = MathF.Tau * ci / CylSegs;
                var nrm = new Vector3(MathF.Cos(th), 0f, MathF.Sin(th));
                var y = y0 + CylLen * ri / CylRings;
                core.Positions[i] = new Vector3(0f, y, 0f) + nrm * CylR;
                core.Normals[i] = nrm;
                core.Colors[i] = new Color(albedoSrgb.R, albedoSrgb.G, albedoSrgb.B, 1f);
                core.Custom0[4 * i + 1] = B(finish.R);
                core.Custom0[4 * i + 2] = B(finish.S);
                core.Custom1[4 * i + 3] = B(finish.M);
                core.Weights[4 * i] = 1f;
                var u = (float)ci / CylSegs * nRep * basePeriod;
                var v = y - y0;
                var z = topEdge ? Math.Clamp(CylLen - v, -clamp, clamp) : clamp;
                c2[4 * i] = u; c2[4 * i + 1] = v; c2[4 * i + 2] = z; c2[4 * i + 3] = InkRegions.NoRegionFloat;
                c3[4 * i] = field ? (byte)0 : InkRegions.NoRegionByte;
                c3[4 * i + 1] = g;
                c3[4 * i + 2] = SurfaceChart.FlatConvexity;
                c3[4 * i + 3] = 255;
                tan[4 * i] = 0f; tan[4 * i + 1] = 1f; tan[4 * i + 2] = 0f; tan[4 * i + 3] = 1f;
            }
        var idx = new List<int>(CylRings * CylSegs * 6);
        for (var ri = 0; ri < CylRings; ri++)
            for (var ci = 0; ci < CylSegs; ci++)
            {
                int a0 = ri * cols + ci, a1 = a0 + 1, b0 = a0 + cols, b1 = b0 + 1;
                // CCW seen from outside, the mesher's winding (the upload reverses it for Godot): (b0 - a0) x (a1 - a0) is
                // up x the theta tangent, the OUTWARD normal. The first capture had it the other way round and drew every
                // cylinder inside out (its back wall through a culled front), which is why the order is spelled out here.
                idx.AddRange(new[] { a0, b0, a1, a1, b0, b1 });
            }
        core.IndicesCcw = idx.ToArray();
        byte[] c2Bytes;
        if (floats)
        {
            c2Bytes = new byte[c2.Length * 4];
            Buffer.BlockCopy(c2, 0, c2Bytes, 0, c2Bytes.Length);
        }
        else
        {
            c2Bytes = new byte[c2.Length * 2];
            for (var k = 0; k < c2.Length; k++)
            {
                var h = BitConverter.HalfToUInt16Bits((Half)c2[k]);
                c2Bytes[2 * k] = (byte)(h & 0xFF);
                c2Bytes[2 * k + 1] = (byte)(h >> 8);
            }
        }
        return new PeopleArrays
        {
            Core = core, Level = level, Custom2 = c2Bytes, Custom3 = c3, Tangent = tan,
            Uv = floats ? new float[2 * n] : [], Uv2 = floats ? new float[2 * n] : [],
        };
    }

    /// <summary>The one-record INK region table of a swatch (a field over the whole chart), packed: through Core's
    /// InkRegions.Pack when F2d has written it, else by the frozen layout (16 x 12 floats; record 0 at floats 0-11: u0,
    /// u1, v0, v1, kind, pattern, role, period, contrast, inset), which is what Pack must produce.</summary>
    private static float[] FieldTable(DetailSwatch s, string role)
    {
        var rec = new InkRegion(0f, 0f, -1f, CylLen + 1f, "field", s.Pattern, role, s.Period, s.Contrast, 0f);
        try
        {
            return InkRegions.Pack(new[] { rec });
        }
        catch (NotImplementedException)
        {
            var p = new float[InkRegions.MaxRecords * InkRegions.FloatsPerRecord];
            p[InkRegions.OffU0] = rec.U0; p[InkRegions.OffU1] = rec.U1; p[InkRegions.OffV0] = rec.V0; p[InkRegions.OffV1] = rec.V1;
            p[InkRegions.OffKind] = InkRegions.KindCode(rec.Kind);
            p[InkRegions.OffPattern] = InkRegions.PatternCode(rec.PatternOrMotif);
            p[InkRegions.OffRole] = InkRegions.RoleCode(rec.Role);
            p[InkRegions.OffPeriod] = rec.Period; p[InkRegions.OffContrast] = rec.Contrast; p[InkRegions.OffInset] = rec.Inset;
            return p;
        }
    }

    /// <summary>A skinned mesh on a one-bone skeleton under the stage at <paramref name="at"/> (Godot draws a mesh with
    /// bone arrays only through a skeleton), with <paramref name="material"/> as its surface override.</summary>
    private MeshInstance3D SpawnSynth(ArrayMesh mesh, Material? material, Vector3 at, bool skinned = true)
    {
        var root = new Node3D { Name = "detail_synth", Position = at };
        _stage.AddChild(root);
        var mi = new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        if (skinned)
        {
            var sk = new Skeleton3D();
            root.AddChild(sk);
            sk.AddBone("root");
            var skin = new Skin();
            skin.AddBind(0, Transform3D.Identity);
            mi.Skin = skin;
            sk.AddChild(mi);
            mi.Skeleton = new NodePath("..");
        }
        else
        {
            root.AddChild(mi);
        }
        if (material is not null) mi.SetSurfaceOverrideMaterial(0, material);
        _synthRoots[mi] = root;
        return mi;
    }

    // Each spawned mesh's root (its skeleton holder), so Despawn frees the whole holder: Godot renames siblings that share
    // a name, so a name can never find it again.
    private readonly Dictionary<MeshInstance3D, Node3D> _synthRoots = new();

    private void Despawn(MeshInstance3D mi)
    {
        if (_synthRoots.Remove(mi, out var root)) root.QueueFree();
        else mi.QueueFree();
    }

    private ShaderMaterial Detail(float[] table, bool dither = false)
        => PeopleShaders.DetailInstance(table, dither, brightInk: true, wornUnitTiles: 1f)
           ?? throw new InvalidOperationException("the detail path turned off mid-run: " + PeopleShaders.DetailFailure);

    private (float R, float S, float M) FinishFor(string shadingClass, int tier, GearDetailsConfig? details)
    {
        if (details is not null) return FinishRow.For(shadingClass, tier, details);
        // Spec 3.7.10's finish endpoints (raw at T1, polished at T4), lerped by the tier law's q (TierQuality.Q, real).
        var (raw, pol) = shadingClass switch
        {
            "metal" => ((0.58f, 0.40f, 0.70f), (0.24f, 0.64f, 0.90f)),
            "vinyl" => ((0.72f, 0.28f, 0.00f), (0.48f, 0.42f, 0.00f)),
            "matte" => ((0.92f, 0.15f, 0.00f), (0.80f, 0.26f, 0.00f)),
            "gloss" => ((0.40f, 0.50f, 0.00f), (0.22f, 0.62f, 0.00f)),
            "crystal" => ((0.20f, 0.65f, 0.00f), (0.10f, 0.75f, 0.00f)),
            _ => throw new ArgumentException($"no finish class '{shadingClass}'"),
        };
        var q = (float)TierQuality.Q(tier);
        return (raw.Item1 + (pol.Item1 - raw.Item1) * q, raw.Item2 + (pol.Item2 - raw.Item2) * q, raw.Item3 + (pol.Item3 - raw.Item3) * q);
    }

    private Color Albedo(string material)
        => Color.FromHtml(_palette.Materials.TryGetValue(material, out var m) ? m.Hex : _palette.Materials["unknown"].Hex);

    /// <summary>
    /// Every atlas layer as a swatch, in DetailAtlas.LayerIds order: its period and contrast from the library (or spec
    /// 3.7.6's table when the library is not loaded), its family (what an asset of it would be: the mail patterns mail,
    /// the metal finishes metal, leather leather, the weaves cloth, felt wool, fur fur, wood wood; a motif drawn on metal),
    /// its shading class and a palette material for its base colour.
    /// </summary>
    private static List<DetailSwatch> Swatches(GearDetailsConfig? details)
    {
        var standIn = new Dictionary<string, (float P, float C)>(StringComparer.Ordinal)
        {
            ["mail.riveted"] = (0.020f, 0.45f), ["mail.butted"] = (0.020f, 0.45f), ["mail.scale"] = (0.024f, 0.40f), ["mail.lamellar"] = (0.030f, 0.35f),
            ["leather.grain"] = (0.012f, 0.10f), ["cloth.plain"] = (0.010f, 0.08f), ["cloth.twill"] = (0.008f, 0.08f), ["wool.felt"] = (0.010f, 0.06f),
            ["fur.strand"] = (0.008f, 0.20f), ["metal.planished"] = (0.030f, 0.12f), ["metal.ground"] = (0.010f, 0.06f), ["metal.brushed"] = (0.006f, 0.03f),
            ["wood.grain"] = (0.020f, 0.12f), ["quilt.diamond"] = (0.060f, 0.25f),
        };
        DetailSwatch Of(string id)
        {
            var (p, c) = details is not null && details.Patterns.TryGetValue(id, out var row) ? ((float)row.Period, (float)row.Contrast)
                       : standIn.TryGetValue(id, out var s) ? s : (0.020f, 0.80f);
            var (family, cls, mat) = id switch
            {
                _ when id.StartsWith("mail.", StringComparison.Ordinal) => ("mail", "metal", "steel"),
                _ when id.StartsWith("metal.", StringComparison.Ordinal) => ("metal", "metal", "steel"),
                "leather.grain" => ("leather", "vinyl", "leather"),
                "cloth.plain" or "cloth.twill" => ("cloth", "matte", "cloth"),
                "wool.felt" => ("wool", "matte", "cloth_padded"),
                "fur.strand" => ("fur", "matte", "hide"),
                "wood.grain" => ("wood", "matte", "wood_dark"),
                "quilt.diamond" => ("quilted", "matte", "cloth_padded"),
                _ => ("metal", "metal", "bronze"),
            };
            return new DetailSwatch(id, p, c, family, cls, mat);
        }
        var list = DetailAtlas.LayerIds.Select(Of).ToList();
        list.Add(Of("quilt.diamond"));
        return list;
    }

    // =================================================================================================================
    // B9 and B10: the prewarm, then every variant against the global, per limb
    // =================================================================================================================

    private async Task PrewarmAndLineup(DetailRecord r, string dir, List<DetailSwatch> swatches)
    {
        double Mon(Performance.Monitor m) => Performance.GetMonitor(m);
        var monitors = new[]
        {
            Performance.Monitor.PipelineCompilationsSurface, Performance.Monitor.PipelineCompilationsDraw,
            Performance.Monitor.PipelineCompilationsSpecialization, Performance.Monitor.PipelineCompilationsMesh,
        };
        double Compiles() => monitors.Sum(Mon);
        await Frames(4);
        var before = Compiles();
        var pairs = PeopleShaders.PrewarmDetail(_stage);
        await Frames(6);
        var duringPrewarm = Compiles() - before;
        r.Json["prewarmPairs"] = pairs;
        r.Json["prewarmPipelineCompiles"] = duringPrewarm;
        r.Line($"B9 prewarm: {pairs} (variant, format) pairs drawn off-screen; {duringPrewarm} pipeline compilations during it");
        if (pairs != 6) r.Errors.Add($"[details] B9: the prewarm drew {pairs} pairs, not the 6 F2e's variants make");

        // The lineup: the three variants on the two look formats, then the control on the plain people material.
        var mail = swatches.First(s => s.Pattern == "mail.riveted");
        var table = FieldTable(mail, "ink.dark");
        var sub = SurfaceChart.SubClassOf(mail.Family);
        var steel = Albedo("steel");
        var fin = (0.4f, 0.5f, 0.8f);
        var slots = new List<(string Name, MeshInstance3D Mi)>();
        var x = -1.05f;
        foreach (var (name, held, dither, level) in new[]
                 {
                     ("PeopleDetail/float", false, false, "h"), ("PeopleDetail/half", false, false, "0"),
                     ("PeopleDetailDither/float", false, true, "h"), ("PeopleDetailDither/half", false, true, "0"),
                     ("PeopleHeldDetail/float", true, false, "v"), ("PeopleHeldDetail/half", true, false, "0"),
                 })
        {
            var arrays = SynthCylinder(level, sub, 3, steel, fin, true, mail.Period, true, level == "0" ? 0.0326f : 0.0163f);
            var mesh = held ? PeopleAssets.ToHeldDetailMesh(arrays) : PeopleAssets.ToDetailLookMesh(arrays);
            var mat = held ? PeopleShaders.HeldDetailInstance(table, -1, new Vector4(-1f, 0f, 0f, 0f), true)! : Detail(table, dither);
            slots.Add((name, SpawnSynth(mesh, mat, new Vector3(x, 0f, 0f), skinned: !held)));
            x += 0.3f;
        }
        AimAt(new Vector3(-0.15f, CylMidY, 0f), 4f);
        var c0 = Compiles();
        var c0Each = monitors.Select(Mon).ToArray();
        var frames = new List<double>();
        for (var i = 0; i < 10; i++)
        {
            var a = Time.GetTicksUsec();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            frames.Add((Time.GetTicksUsec() - a) / 1000.0);
        }
        var afterSwitch = Compiles() - c0;
        var each = monitors.Select((m, k) => $"{m.ToString().Replace("PipelineCompilations", "")} {Mon(m) - c0Each[k]}").ToArray();
        r.Json["firstFramesPipelineCompilesByKind"] = string.Join(", ", each);
        frames.Sort();
        r.Json["firstFramesPipelineCompiles"] = afterSwitch;
        r.Json["firstFramesMaxMs"] = frames[^1];
        r.Json["firstFramesMedianMs"] = frames[frames.Count / 2];
        r.Line($"B9 first frames with the six detail limbs on screen: {afterSwitch} pipeline compilations; frame max {frames[^1]:F1} ms, median {frames[frames.Count / 2]:F1} ms (FP: ~800 ms hitch without a prewarm)");
        r.Line($"B9 first-frame compilations by kind: {string.Join(", ", each)}");
        if (afterSwitch > 0) r.Errors.Add($"[details] B9: {afterSwitch} pipeline compilations at the first frames after the prewarm (want 0)");

        // The control (B10) on the plain people material joins only now: it is a LITE pair the prewarm does not draw (the
        // boot people prewarm draws it in the game), so on screen during the measurement above it would put its own
        // 4 surface + 3 specialisation pipelines (FP's per-pair count) into B9's number.
        var lite = PeopleAssets.ToLookMesh(SynthCylinder("h", sub, 3, steel, fin, true, mail.Period, true, 0.0163f).Core);
        var control = SpawnSynth(lite, null, new Vector3(x, 0f, 0f));
        await Frames(4);

        var on = await Shot(Path.Combine(dir, "lineup_detail1.png"));
        RenderingServer.GlobalShaderParameterSet(PeopleShaders.PPeopleDetail, 0f);
        var off = await Shot(Path.Combine(dir, "lineup_detail0.png"));
        RenderingServer.GlobalShaderParameterSet(PeopleShaders.PPeopleDetail, 1f);
        var ctl = BoxLumaDiff(on, off, control);
        var per = new JsonArray();
        var minDetail = double.MaxValue;
        foreach (var (name, mi) in slots)
        {
            var d = BoxLumaDiff(on, off, mi);
            minDetail = Math.Min(minDetail, d);
            per.Add(new JsonObject { ["variant"] = name, ["meanAbs1vs0"] = Math.Round(d, 4) });
            r.Line($"B10 {name}: people_detail 1 vs 0 mean abs luma {d:F3} (control {ctl:F4})");
        }
        r.Json["b10"] = per;
        r.Json["b10Control"] = Math.Round(ctl, 5);
        if (!(minDetail >= 10 * Math.Max(ctl, 1e-3)))
            r.Errors.Add($"[details] B10: a variant's people_detail response {minDetail:F3} is under 10x the control's {ctl:F4}");
        foreach (var (_, mi) in slots) Despawn(mi);
        Despawn(control);
        await Frames(2);
    }

    // =================================================================================================================
    // Every atlas layer on a cylinder at 4, 8, 14 and 20 tiles (F2e's done-when)
    // =================================================================================================================

    private async Task AtlasGrid(DetailRecord r, string dir, List<DetailSwatch> swatches)
    {
        const int cellPx = 200;
        var sheet = Image.CreateEmpty(cellPx * DetailDistances.Length, cellPx * swatches.Count, false, Image.Format.Rgba8);
        sheet.Fill(new Color(0.1f, 0.1f, 0.1f));
        var rows = new JsonArray();
        for (var si = 0; si < swatches.Count; si++)
        {
            var s = swatches[si];
            var arrays = SynthCylinder("h", SurfaceChart.SubClassOf(s.Family), 3, Albedo(s.Material),
                                       FinishFor(s.ShadingClass, 3, _ctx?.Details), true, s.Period, false, 0.0163f);
            var role = GearGrammar.Motifs.Contains(s.Pattern) ? "ink.dark" : "ink.mid";
            var mi = SpawnSynth(PeopleAssets.ToDetailLookMesh(arrays), Detail(FieldTable(s, role)), Vector3.Zero);
            var row = new JsonObject { ["pattern"] = s.Pattern, ["family"] = s.Family, ["period"] = s.Period, ["contrast"] = s.Contrast };
            for (var di = 0; di < DetailDistances.Length; di++)
            {
                var d = DetailDistances[di];
                AimAt(new Vector3(0f, CylMidY, 0f), d);
                var img = await Shot(null);
                img.Convert(Image.Format.Rgba8);
                // Every cell shows the cylinder at ONE displayed size: the crop shrinks with distance (100 px at 4 tiles,
                // 50 at 8, 29 at 14, 20 at 20) and is enlarged nearest-neighbour to the cell, so each column shows the
                // pixels the game really draws there, as blocks: the 4-tile pattern at its true pixel size x2, and the far
                // columns' filtering and any aliasing (T57) at the same scale. The 1.5-tile design column is native (x1).
                var crop = Math.Clamp((int)MathF.Round(cellPx * 2f / d), 8, cellPx);
                var c = _cam.UnprojectPosition(new Vector3(0f, CylMidY, 0f));
                var rect = new Rect2I(Math.Clamp((int)c.X - crop / 2, 0, Px - crop), Math.Clamp((int)c.Y - crop / 2, 0, Px - crop), crop, crop);
                var cell = img.GetRegion(rect);
                cell.Resize(cellPx, cellPx, Image.Interpolation.Nearest);
                sheet.BlitRect(cell, new Rect2I(0, 0, cellPx, cellPx), new Vector2I(di * cellPx, si * cellPx));
                row[$"lumaMean{d:0.#}"] = Math.Round(BoxLumaMean(img, mi), 2);
                if (d == 4f) img.SavePng(Path.Combine(dir, $"atlas_{s.Pattern}_4.png"));
            }
            rows.Add(row);
            Despawn(mi);
        }
        sheet.SavePng(Path.Combine(dir, "sheet_atlas.png"));
        r.Json["atlasGrid"] = rows;
        r.Line($"atlas grid: {swatches.Count} rows (every layer of DetailAtlas.LayerIds, then quilt.diamond, the analytic field) x 5 columns (the 1.5-tile design read, then 4, 8, 14, 20 tiles) -> sheet_atlas.png; cells 200 px, the 1.5-tile column native and the others the cylinder's centre cropped at 100 x 4 / d px and enlarged nearest-neighbour (x2 at 4 tiles to x10 at 20), so every cell shows the cylinder at one size and each column's real pixels as blocks");
        await Frames(2);
    }

    // =================================================================================================================
    // The finish rows per class x tier under noon light
    // =================================================================================================================

    private async Task FinishGrid(DetailRecord r, string dir, GearDetailsConfig? details)
    {
        var classes = new[] { ("metal", "steel", "metal"), ("vinyl", "leather", "leather"), ("matte", "cloth", "cloth"), ("gloss", "chitin", "horn"), ("crystal", "crystal", "crystal") };
        var spawned = new List<MeshInstance3D>();
        var rows = new JsonArray();
        for (var ci = 0; ci < classes.Length; ci++)
            for (var t = 1; t <= 4; t++)
            {
                var (cls, mat, family) = classes[ci];
                var f = FinishFor(cls, t, details);
                var arrays = SynthCylinder("h", SurfaceChart.SubClassOf(family), t, Albedo(mat), f, false, 0.02f, true, 0.0163f);
                var at = new Vector3(-0.45f + 0.3f * (t - 1), 0f, -0.3f * ci);
                spawned.Add(SpawnSynth(PeopleAssets.ToDetailLookMesh(arrays), Detail(Array.Empty<float>()), at));
                rows.Add(new JsonObject { ["class"] = cls, ["tier"] = t, ["rough"] = Math.Round(f.R, 3), ["spec"] = Math.Round(f.S, 3), ["metal"] = Math.Round(f.M, 3) });
            }
        // Two reads of one grid: close (the edge highlight and clearcoat by tier) and eye8.
        _cam.Fov = VerticalFov(EyeFovH);
        foreach (var (name, d, pitch) in new[] { ("finish_close.png", 2.2f, -22f), ("finish_eye8.png", 8f, -8f) })
        {
            var target = new Vector3(0f, CylMidY, -0.6f);
            var p = Mathf.DegToRad(pitch);
            _cam.Position = target + new Vector3(0f, -MathF.Sin(p), MathF.Cos(p)) * d;
            _cam.LookAt(target, Vector3.Up);
            await Shot(Path.Combine(dir, name));
        }
        r.Json["finishGrid"] = rows;
        r.Line("finish grid: rows (back to front) metal, vinyl, matte, gloss, crystal; columns T1-T4 left to right; each cylinder carries its class's finish row at its tier, tiered (CUSTOM3.g bit 6), with its top rim as the exposed edge (the edge highlight from the gated tier) -> finish_close.png, finish_eye8.png");
        foreach (var mi in spawned) Despawn(mi);
        _cam.Fov = VerticalFov(EyeFovH);
        await Frames(2);
    }

    // =================================================================================================================
    // B2: mail and brushed plate stay apart at 8 and 14 tiles with the fade on
    // =================================================================================================================

    private async Task MailAgainstPlate(DetailRecord r, string dir, List<DetailSwatch> swatches)
    {
        var mail = swatches.First(s => s.Pattern == "mail.riveted");
        var plate = swatches.First(s => s.Pattern == "metal.brushed");
        var steel = Albedo("steel");
        // Mail is its own family, raw-ish (T2); the plate polished (T3): each as an item of its kind would be.
        var mailArr = SynthCylinder("0", SurfaceChart.SubClassOf("mail"), 2, steel, FinishFor("metal", 2, _ctx?.Details), true, mail.Period, false, 0.0326f);
        var plateArr = SynthCylinder("0", SurfaceChart.SubClassOf("metal"), 3, steel, FinishFor("metal", 3, _ctx?.Details), true, plate.Period, false, 0.0326f);
        var b2 = new JsonObject();
        // The picture an agent reads beside the number (B2: "an agent also reads the picture"): per distance, mail left and
        // plate right, each the same centre crop enlarged nearest-neighbour as in the atlas grid.
        const int pairPx = 200;
        var pair = Image.CreateEmpty(2 * pairPx, 2 * pairPx, false, Image.Format.Rgba8);
        var row2 = 0;
        foreach (var d in new[] { 8f, 14f })
        {
            var a = SpawnSynth(PeopleAssets.ToDetailLookMesh(mailArr), Detail(FieldTable(mail, "ink.mid")), Vector3.Zero);
            AimAt(new Vector3(0f, CylMidY, 0f), d);
            var ia = await Shot(null);
            var box = InnerBox(a);
            Despawn(a);
            var b = SpawnSynth(PeopleAssets.ToDetailLookMesh(plateArr), Detail(FieldTable(plate, "ink.mid")), Vector3.Zero);
            var ib = await Shot(null);
            Despawn(b);
            var diff = MeanAbsLuma(ia, ib, box);
            b2[$"d{d:0}"] = Math.Round(diff, 2);
            b2[$"meanMail{d:0}"] = Math.Round(BoxLumaMean(ia, box), 2);
            b2[$"meanPlate{d:0}"] = Math.Round(BoxLumaMean(ib, box), 2);
            var crop = Math.Clamp((int)MathF.Round(pairPx * 2f / d), 8, pairPx);
            var ctr = _cam.UnprojectPosition(new Vector3(0f, CylMidY, 0f));
            var cut = new Rect2I(Math.Clamp((int)ctr.X - crop / 2, 0, Px - crop), Math.Clamp((int)ctr.Y - crop / 2, 0, Px - crop), crop, crop);
            foreach (var (img, col) in new[] { (ia, 0), (ib, 1) })
            {
                img.Convert(Image.Format.Rgba8);
                var cell = img.GetRegion(cut);
                cell.Resize(pairPx, pairPx, Image.Interpolation.Nearest);
                pair.BlitRect(cell, new Rect2I(0, 0, pairPx, pairPx), new Vector2I(col * pairPx, row2 * pairPx));
            }
            row2++;
            r.Line($"B2 mail vs brushed plate at {d:0} tiles (fade on, limiter as the game has it): mean abs luma {diff:F2} (RF's provisional bar 10)");
            if (diff < 10) r.Errors.Add($"[details] B2: mail and brushed plate read alike at {d:0} tiles ({diff:F2} < 10 luma)");
        }
        r.Json["b2"] = b2;
        pair.SavePng(Path.Combine(dir, "b2_mail_vs_plate.png"));
        await Frames(2);
    }

    // =================================================================================================================
    // B3: the fade (and the atlas filtering) is mean-preserving within 4 luma at 8, 14 and 20 tiles
    // =================================================================================================================

    private async Task FadeIsMeanPreserving(DetailRecord r, List<DetailSwatch> swatches)
    {
        var amount = (float)(double)ProjectSettings.GetSetting("rendering/anti_aliasing/screen_space_roughness_limiter/amount", 0.25);
        var limit = (float)(double)ProjectSettings.GetSetting("rendering/anti_aliasing/screen_space_roughness_limiter/limit", 0.18);
        var enabled = (bool)ProjectSettings.GetSetting("rendering/anti_aliasing/screen_space_roughness_limiter/enabled", true);
        RenderingServer.ScreenSpaceRoughnessLimiterSetActive(false, amount, limit);
        var b3 = new JsonArray();
        try
        {
            foreach (var (pattern, family, cls, mat) in new[]
                     {
                         ("mail.riveted", "mail", "metal", "steel"), ("metal.brushed", "metal", "metal", "steel"),
                         ("quilt.diamond", "quilted", "matte", "cloth_padded"),
                     })
            {
                var s = swatches.First(x => x.Pattern == pattern);
                var arr = SynthCylinder("0", SurfaceChart.SubClassOf(family), 3, Albedo(mat), FinishFor(cls, 3, _ctx?.Details), true, s.Period, false, 0.0326f);
                var m = Detail(FieldTable(s, "ink.mid"));
                var mi = SpawnSynth(PeopleAssets.ToDetailLookMesh(arr), m, Vector3.Zero);
                foreach (var d in new[] { 8f, 14f, 20f })
                {
                    AimAt(new Vector3(0f, CylMidY, 0f), d);
                    var box = InnerBox(mi);
                    PeopleShaders.SetFade(m, true);
                    var faded = await JitteredMean(d, box);
                    PeopleShaders.SetFade(m, false);
                    var raw = await JitteredMean(d, box);
                    PeopleShaders.SetFade(m, true);
                    var delta = faded - raw;
                    b3.Add(new JsonObject { ["pattern"] = pattern, ["tiles"] = d, ["fadedMean"] = Math.Round(faded, 2), ["unfilteredMean"] = Math.Round(raw, 2), ["delta"] = Math.Round(delta, 2) });
                    r.Line($"B3 {pattern} at {d:0} tiles: filtered mean luma {faded:F2}, unfiltered reference {raw:F2} (8 jittered frames, limiter off): delta {delta:+0.00;-0.00;0.00} (bar 4)");
                    if (Math.Abs(delta) > 4) r.Errors.Add($"[details] B3: {pattern} at {d:0} tiles moves the mean by {delta:F2} luma (> 4)");
                }
                Despawn(mi);
            }
        }
        finally
        {
            RenderingServer.ScreenSpaceRoughnessLimiterSetActive(enabled, amount, limit);
        }
        r.Json["b3"] = b3;
        await Frames(2);
    }

    /// <summary>The mean luma inside <paramref name="box"/> over 8 frames whose camera is shifted by a sub-pixel Halton
    /// offset each (the averaged reference API.md B3 compares against: a pattern finer than a pixel aliases differently
    /// every frame, and its average is what the eye integrates).</summary>
    private async Task<double> JitteredMean(float d, Rect2I box)
    {
        var basePos = _cam.Position;
        var px = 2f * d * MathF.Tan(Mathf.DegToRad(_cam.Fov) * 0.5f) / Px;
        var right = _cam.GlobalTransform.Basis.X;
        var up = _cam.GlobalTransform.Basis.Y;
        double sum = 0;
        for (var k = 1; k <= 8; k++)
        {
            var jx = Halton(k, 2) - 0.5f;
            var jy = Halton(k, 3) - 0.5f;
            _cam.Position = basePos + (right * jx + up * jy) * px;
            var img = await Shot(null);
            sum += BoxLumaMean(img, box);
        }
        _cam.Position = basePos;
        return sum / 8.0;
    }

    private static float Halton(int i, int b)
    {
        float f = 1f, r = 0f;
        while (i > 0) { f /= b; r += f * (i % b); i /= b; }
        return r;
    }

    // =================================================================================================================
    // Camera and pixel helpers
    // =================================================================================================================

    private void AimAt(Vector3 target, float d)
    {
        _cam.Position = target + new Vector3(0f, 0f, d);
        _cam.LookAt(target, Vector3.Up);
    }

    private async Task Frames(int n)
    {
        for (var i = 0; i < n; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    /// <summary>The central part of a cylinder's projected box (60% of its width, 80% of its height): every pixel in it is
    /// the cylinder's own (it is convex and seen side-on), so a mean there needs no mask pass.</summary>
    private Rect2I InnerBox(MeshInstance3D mi)
    {
        var at = mi.GlobalPosition;
        var a = _cam.UnprojectPosition(at + new Vector3(-CylR, CylMidY - 0.5f * CylLen, 0f));
        var b = _cam.UnprojectPosition(at + new Vector3(CylR, CylMidY + 0.5f * CylLen, 0f));
        float x0 = MathF.Min(a.X, b.X), x1 = MathF.Max(a.X, b.X), y0 = MathF.Min(a.Y, b.Y), y1 = MathF.Max(a.Y, b.Y);
        var w = x1 - x0;
        var h = y1 - y0;
        var rx = (int)MathF.Floor(x0 + 0.2f * w);
        var ry = (int)MathF.Floor(y0 + 0.1f * h);
        return new Rect2I(Math.Clamp(rx, 0, Px - 1), Math.Clamp(ry, 0, Px - 1), Math.Max(1, (int)(0.6f * w)), Math.Max(1, (int)(0.8f * h)));
    }

    private static double Luma(Color c) => 255.0 * (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B);

    private static double BoxLumaMean(Image img, Rect2I box)
    {
        double s = 0;
        var n = 0;
        for (var y = box.Position.Y; y < box.End.Y && y < img.GetHeight(); y++)
            for (var x = box.Position.X; x < box.End.X && x < img.GetWidth(); x++)
            {
                s += Luma(img.GetPixel(x, y));
                n++;
            }
        return n == 0 ? 0 : s / n;
    }

    private double BoxLumaMean(Image img, MeshInstance3D mi) => BoxLumaMean(img, InnerBox(mi));

    private static double MeanAbsLuma(Image a, Image b, Rect2I box)
    {
        double s = 0;
        var n = 0;
        for (var y = box.Position.Y; y < box.End.Y && y < a.GetHeight(); y++)
            for (var x = box.Position.X; x < box.End.X && x < a.GetWidth(); x++)
            {
                s += Math.Abs(Luma(a.GetPixel(x, y)) - Luma(b.GetPixel(x, y)));
                n++;
            }
        return n == 0 ? 0 : s / n;
    }

    private double BoxLumaDiff(Image a, Image b, MeshInstance3D mi) => MeanAbsLuma(a, b, InnerBox(mi));

    // =================================================================================================================
    // The stand-ins (named on the sheet; replaced by the real code as soon as it loads)
    // =================================================================================================================

    /// <summary>
    /// The library's numbers the shader reads (spec 3.7.4 inkRoles; 3.7.8 edgeHighlight, gated from T2, worn 0.004 to
    /// 0.002 plan, held 0.006 to 0.003 tiles, x1.10 to x1.30; 3.7.6's pattern anisotropies), typed from the spec for a run
    /// whose library is not loaded. Never used by the game: ConfigureDetails builds the real ones from gear-details.json.
    /// </summary>
    private static PeopleShaders.DetailTables StandInTables()
    {
        var factor = new[] { 0.55f, 0.60f, 0.80f, 0.88f, 1.15f, 1.0f, 1.25f };
        var playerOnly = GearGrammar.InkRoles.Select(x => GearGrammar.PlayerOnlyInkRoles.Contains(x)).ToArray();
        var bright = GearGrammar.InkRoles.Select(x => x is "ink.bright" or "ink.edge").ToArray();
        var edges = new[]
        {
            Vector4.Zero,
            new Vector4(0.004f, 0.006f, 1.10f, 1f),
            new Vector4(0.003f, 0.0045f, 1.20f, 1f),
            new Vector4(0.002f, 0.003f, 1.30f, 1f),
        };
        var aniso = new float[29];
        foreach (var (word, a) in new[] { ("cloth.twill", 0.3f), ("fur.strand", 0.4f), ("metal.ground", 0.5f), ("metal.brushed", 0.5f), ("wood.grain", 0.3f) })
            aniso[InkRegions.PatternCode(word)] = a;
        return new PeopleShaders.DetailTables(factor, playerOnly, bright, edges, aniso, 0.45f, "stand-in (spec 3.7.4, 3.7.6, 3.7.8)");
    }

    /// <summary>
    /// A stand-in detail atlas in Core's frozen byte layout (DetailAtlas.LayerIds order, 256^2 RGBA8, the full mip chain
    /// concatenated from mip 0): per layer a periodic height field (integer frequencies, so every period divides 256 and
    /// the tile repeats seamlessly, API.md R3), R and G its surface gradient (128 flat), B the height as the cavity term,
    /// A the mask (height above half); mips by 2x2 box averages, which keep each channel's mean to the 1x1 mip (the
    /// mean-preserving rule). It exists so F2e's shaders can be drawn before F2d's generators merge; it is not the
    /// atlas (DetailAtlas.Build is), and nothing in the game can reach it.
    /// </summary>
    private static byte[][] StandInAtlas()
    {
        var ids = DetailAtlas.LayerIds;
        var outp = new byte[ids.Count][];
        Parallel.For(0, ids.Count, li => outp[li] = StandInLayer(ids[li]));
        return outp;
    }

    /// <summary>How many periods of its pattern each stand-in layer holds across the tile (its dominant frequency in
    /// StandInHeight), in LayerIds order: what F2d's DetailAtlas.PeriodTexels says for the real atlas as Size / U.</summary>
    private static float[] StandInPeriodsPerTile()
        => DetailAtlas.LayerIds.Select(id => id switch
        {
            "mail.riveted" or "mail.butted" or "mail.scale" or "mail.lamellar" => 8f,
            "leather.grain" => 10f,
            "cloth.plain" or "cloth.twill" or "wool.felt" => 32f,
            "fur.strand" => 24f,
            "metal.planished" => 6f,
            "metal.ground" => 53f,
            "metal.brushed" => 64f,
            "wood.grain" or "pearl" or "rope" or "meander" => 8f,
            _ => 4f,
        }).ToArray();

    private static float StandInHeight(string id, float x, float y)
    {
        const float T = MathF.Tau;
        static float Rings(float x, float y, float per, float r, float w)
        {
            var gx = x * per;
            var gy = y * per;
            var row = MathF.Floor(gy);
            var best = 9f;
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var cy = row + dy + 0.5f;
                    var o = (((int)(row + dy)) & 1) == 0 ? 0f : 0.5f;
                    var cx = MathF.Floor(gx - o) + dx + 0.5f + o;
                    best = MathF.Min(best, MathF.Sqrt((gx - cx) * (gx - cx) + (gy - cy) * (gy - cy)));
                }
            var t = (best - r) / w;
            return MathF.Exp(-t * t);
        }
        return id switch
        {
            "mail.riveted" => Rings(x, y, 8f, 0.32f, 0.08f),
            "mail.butted" => Rings(x, y, 8f, 0.34f, 0.05f),
            "mail.scale" => 1f - Math.Clamp(Rings(x, y + 0.03f, 8f, 0.0f, 0.55f), 0f, 1f) * 0.6f,
            "mail.lamellar" => 0.5f + 0.5f * MathF.Sign(MathF.Sin(T * 8f * x)) * MathF.Sign(MathF.Sin(T * 4f * y + MathF.Floor(8f * x) * 1.3f)) * 0.8f,
            "leather.grain" => 0.5f + 0.18f * (MathF.Sin(T * (7 * x + 3 * y)) + MathF.Sin(T * (11 * y - 5 * x)) + MathF.Sin(T * (13 * x + 17 * y))),
            "cloth.plain" => 0.5f + 0.5f * MathF.Sin(T * 32f * x) * MathF.Sin(T * 32f * y),
            "cloth.twill" => 0.5f + 0.5f * MathF.Sin(T * 32f * (x + y)),
            "wool.felt" => 0.5f + 0.12f * (MathF.Sin(T * (29 * x + 13 * y)) + MathF.Sin(T * (31 * y - 7 * x)) + MathF.Sin(T * (23 * x - 19 * y)) + MathF.Sin(T * (37 * x + 41 * y))),
            "fur.strand" => 0.5f + 0.5f * MathF.Sin(T * (24f * x + 2f * MathF.Sin(T * 2f * y))),
            "metal.planished" => 1f - Rings(x, y, 6f, 0.0f, 0.4f) * 0.7f,
            "metal.ground" => 0.5f + 0.16f * (MathF.Sin(T * 37f * y) + MathF.Sin(T * 53f * y + 1f) + MathF.Sin(T * 71f * y + 2f)),
            "metal.brushed" => 0.5f + 0.25f * (MathF.Sin(T * 64f * y) + MathF.Sin(T * 97f * y + 0.7f)),
            "wood.grain" => 0.5f + 0.5f * MathF.Sin(T * (8f * y + 0.6f * MathF.Sin(T * 2f * x))),
            "pearl" => Rings(x, y, 8f, 0.0f, 0.3f),
            "rope" => 0.5f + 0.5f * MathF.Sin(T * 8f * (x + 2f * y)),
            "runningScroll" => MathF.Exp(-MathF.Pow((MathF.Sin(T * 4f * x) * 0.25f + 0.5f - (y * 4f % 1f)) / 0.08f, 2f)),
            "interlace" => MathF.Max(MathF.Exp(-MathF.Pow(MathF.Sin(T * (4f * x + 4f * y)) / 0.3f, 2f)), MathF.Exp(-MathF.Pow(MathF.Sin(T * (4f * x - 4f * y)) / 0.3f, 2f))),
            "meander" => 0.5f + 0.5f * MathF.Sign(MathF.Sin(T * 8f * x)) * MathF.Sign(MathF.Sin(T * 8f * y + (MathF.Sin(T * 8f * x) > 0 ? 0f : 1.57f))),
            "diaper" => MathF.Exp(-MathF.Pow(MathF.Min(MathF.Abs(MathF.Sin(T * 4f * (x + y))), MathF.Abs(MathF.Sin(T * 4f * (x - y)))) / 0.15f, 2f)),
            "foliate" => Rings(x, y, 4f, 0.25f, 0.18f),
            "damask" => 0.5f + 0.5f * MathF.Sin(T * 4f * x) * MathF.Sin(T * 4f * y) * MathF.Sin(T * 2f * (x + y)),
            _ => 0.5f,
        };
    }

    private static byte[] StandInLayer(string id)
    {
        const int s = DetailAtlas.Size;
        var h = new float[s * s];
        for (var y = 0; y < s; y++)
            for (var x = 0; x < s; x++)
                h[y * s + x] = Math.Clamp(StandInHeight(id, (float)x / s, (float)y / s), 0f, 1f);
        var r = new float[s * s];
        var g = new float[s * s];
        var b = new float[s * s];
        var a = new float[s * s];
        // The slope by central differences, normalised so the layer's steepest texel reads |s| = 1 and stored as
        // 128 + 127 s (F2d's encoding, which the shader reads), so the stand-in perturbs normals as the real atlas will.
        var sx = new float[s * s];
        var sy = new float[s * s];
        var steepest = 1e-6f;
        for (var y = 0; y < s; y++)
            for (var x = 0; x < s; x++)
            {
                sx[y * s + x] = h[y * s + ((x + 1) & (s - 1))] - h[y * s + ((x - 1) & (s - 1))];
                sy[y * s + x] = h[((y + 1) & (s - 1)) * s + x] - h[((y - 1) & (s - 1)) * s + x];
                steepest = MathF.Max(steepest, MathF.Sqrt(sx[y * s + x] * sx[y * s + x] + sy[y * s + x] * sy[y * s + x]));
            }
        for (var i = 0; i < s * s; i++)
        {
            r[i] = (128f + 127f * sx[i] / steepest) / 255f;
            g[i] = (128f + 127f * sy[i] / steepest) / 255f;
            b[i] = h[i];
            a[i] = h[i] > 0.5f ? 1f : 0f;
        }
        var bytes = new byte[DetailAtlas.BytesPerLayer];
        var off = 0;
        var size = s;
        while (true)
        {
            for (var i = 0; i < size * size; i++)
            {
                bytes[off + 4 * i] = (byte)Math.Clamp((int)MathF.Round(r[i] * 255f), 0, 255);
                bytes[off + 4 * i + 1] = (byte)Math.Clamp((int)MathF.Round(g[i] * 255f), 0, 255);
                bytes[off + 4 * i + 2] = (byte)Math.Clamp((int)MathF.Round(b[i] * 255f), 0, 255);
                bytes[off + 4 * i + 3] = (byte)Math.Clamp((int)MathF.Round(a[i] * 255f), 0, 255);
            }
            off += size * size * 4;
            if (size == 1) break;
            var ns = size / 2;
            float[] Down(float[] src)
            {
                var dst = new float[ns * ns];
                for (var y = 0; y < ns; y++)
                    for (var x = 0; x < ns; x++)
                        dst[y * ns + x] = 0.25f * (src[2 * y * size + 2 * x] + src[2 * y * size + 2 * x + 1] + src[(2 * y + 1) * size + 2 * x] + src[(2 * y + 1) * size + 2 * x + 1]);
                return dst;
            }
            r = Down(r); g = Down(g); b = Down(b); a = Down(a);
            size = ns;
        }
        return bytes;
    }

    private static string SheetMarkdown(DetailRecord r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# details (F2e's synthetic sheet; people spec 5.12, 14.1.3.1)");
        sb.AppendLine();
        sb.AppendLine("A synthetic channel mesh (a 0.08-tile cylinder, 0.5 tiles tall, at chest height) drawn by the game's detail");
        sb.AppendLine("variants through the game's people-only upload. The real details sheet (F2b's modules through F2d's channels)");
        sb.AppendLine("is JF's. The roughness limiter is as the game has it in every picture (API.md B7).");
        sb.AppendLine();
        sb.AppendLine("## Sources (stand-ins are named, never silent)");
        foreach (var k in new[] { "atlas", "tables", "finish" }) sb.AppendLine($"- {k}: {r.Json[k]}");
        sb.AppendLine();
        sb.AppendLine("## Pictures");
        sb.AppendLine("- `sheet_atlas.png`: one row per atlas layer in DetailAtlas.LayerIds order, then quilt.diamond (analytic);");
        sb.AppendLine("  columns 1.5 (the design read, native), 4, 8, 14, 20 tiles (eye lens, level); each far cell the cylinder's centre");
        sb.AppendLine("  enlarged nearest-neighbour to one size (x2 at 4 tiles to x10 at 20).");
        sb.AppendLine("- `b2_mail_vs_plate.png`: B2's pair, mail (left) and brushed plate (right) at 8 (top) and 14 tiles, as the grid.");
        sb.AppendLine("- `atlas_<layer>_4.png`: each layer's full frame at 4 tiles.");
        sb.AppendLine("- `finish_close.png`, `finish_eye8.png`: rows metal, vinyl, matte, gloss, crystal (back to front), T1-T4 left");
        sb.AppendLine("  to right; the top rim is each cylinder's exposed edge (the edge highlight from T2).");
        sb.AppendLine("- `lineup_detail1.png` / `lineup_detail0.png`: the six (variant, format) limbs and the plain-material control");
        sb.AppendLine("  (rightmost) with people_detail 1 and 0.");
        sb.AppendLine();
        sb.AppendLine("## Measurements");
        foreach (var l in r.Lines) sb.AppendLine("- " + l);
        sb.AppendLine();
        sb.AppendLine(r.Errors.Count == 0 ? "## Errors: none" : "## Errors");
        foreach (var e in r.Errors) sb.AppendLine("- " + e);
        return sb.ToString();
    }
}
