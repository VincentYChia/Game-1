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
// class x tier at noon, plus the checks of API.md B2, B3, B9 and B10. JF added THE REAL DETAILS SHEET (spec 14.1.3.1):
// F2b's shared modules and trim kits on hosts, meshed at LOD-H, LOD0, LOD1 and LOD2, charted and assembled by F2d's
// code and drawn by these shaders, with the seam-straddle check (see ModulesOnHosts).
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
        // FW3b: the gear sheet (the ground a metal sees, mail on dressed figures, the energy membrane), PeopleLab.Gear.cs.
        RegisterGearSets(sets);
        // F6: the finish board (Drill 5), this file's last section. Not in "all": a board is its own run (221 cells x 3
        // shapes x 5 hours), never part of a whole-lab capture.
        sets.Add(new LabSet
        {
            Name = "finish-board", Owner = "PeopleLab.Details.cs (F6)", UsesLibrary = true, InAll = false, Stage = FinishBoardStage,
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
        // JF (spec 14.1.3.1): the REAL details sheet, F2b's modules on hosts through F2d's channels in these variants. It
        // needs the loaded library (the rows, the kits, the levels); a run without it says so, never a stand-in sheet.
        if (details is not null) await ModulesOnHosts(r, dir, details);
        else r.Errors.Add("[details] the real details sheet needs the loaded gear-details library");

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
    /// InkRegions.Pack when F2d has written it, else by the frozen layout (MaxRecords x 12 floats; record 0 at floats 0-11: u0,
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

    private (float R, float S, float M) FinishFor(string shadingClass, int tier, GearDetailsConfig? details, string? family = null)
    {
        if (details is not null) return FinishRow.For(shadingClass, tier, details, family);
        // Spec 3.7.10's finish endpoints (raw at T1, polished at T4), lerped by the tier law's q (TierQuality.Q, real).
        var (raw, pol) = shadingClass switch
        {
            "metal" => ((0.58f, 0.40f, 0.80f), (0.24f, 0.64f, 0.60f)),
            "vinyl" => ((0.72f, 0.28f, 0.00f), (0.55f, 0.50f, 0.00f)),
            "matte" => ((0.92f, 0.15f, 0.00f), (0.92f, 0.26f, 0.00f)),
            "gloss" => ((0.40f, 0.50f, 0.00f), (0.30f, 0.70f, 0.00f)),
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
        if (pairs != 8) r.Errors.Add($"[details] B9: the prewarm drew {pairs} pairs, not the 8 the detail variants make (F2e's six and FW3b's two film pairs)");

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
        // FW1: the mail family's own finish row (finishByFamily) as a sixth row, on steel, so its tier read is checked too.
        var classes = new[] { ("metal", "steel", "metal"), ("vinyl", "leather", "leather"), ("matte", "cloth", "cloth"), ("gloss", "chitin", "horn"), ("crystal", "crystal", "crystal"), ("metal", "steel", "mail") };
        var spawned = new List<MeshInstance3D>();
        var rows = new JsonArray();
        for (var ci = 0; ci < classes.Length; ci++)
            for (var t = 1; t <= 4; t++)
            {
                var (cls, mat, family) = classes[ci];
                var f = FinishFor(cls, t, details, family);
                var arrays = SynthCylinder("h", SurfaceChart.SubClassOf(family), t, Albedo(mat), f, false, 0.02f, true, 0.0163f);
                var at = new Vector3(-0.45f + 0.3f * (t - 1), 0f, -0.3f * ci);
                spawned.Add(SpawnSynth(PeopleAssets.ToDetailLookMesh(arrays), Detail(Array.Empty<float>()), at));
                rows.Add(new JsonObject { ["class"] = cls, ["family"] = family, ["tier"] = t, ["rough"] = Math.Round(f.R, 3), ["spec"] = Math.Round(f.S, 3), ["metal"] = Math.Round(f.M, 3) });
            }
        // Two pictures of one grid: close (the edge highlight and clearcoat by tier) and eye8.
        _cam.Fov = VerticalFov(EyeFovH);
        foreach (var (name, d, pitch) in new[] { ("finish_close.png", 2.2f, -22f), ("finish_eye8.png", 8f, -8f) })
        {
            var target = new Vector3(0f, CylMidY, -0.75f);
            var p = Mathf.DegToRad(pitch);
            _cam.Position = target + new Vector3(0f, -MathF.Sin(p), MathF.Cos(p)) * d;
            _cam.LookAt(target, Vector3.Up);
            await Shot(Path.Combine(dir, name));
        }
        r.Json["finishGrid"] = rows;
        r.Line("finish grid: rows (back to front) metal, vinyl, matte, gloss, crystal, then mail (steel on mail's own row); columns T1-T4 left to right; each cylinder carries its class's (or family's) finish row at its tier, tiered (CUSTOM3.g bit 6), with its top rim as the exposed edge (the edge highlight from the gated tier) -> finish_close.png, finish_eye8.png");
        foreach (var mi in spawned) Despawn(mi);
        await Frames(2);
        await FinishValueByTier(r, details, classes);
        _cam.Fov = VerticalFov(EyeFovH);
        await Frames(2);
    }

    /// <summary>The views FinishValueByTier reads each finish row from: the close picture's (22 degrees above), eye8's,
    /// level and 45 degrees above, all at noon. Polish moves what a surface reflects with the view (a smoother metal
    /// mirrors the sky's darker lower half from above, its bright horizon from the level), so one view could pass a row
    /// that darkens in another.</summary>
    private static readonly (string View, float D, float Pitch)[] FinishViews =
        { ("close", 2.2f, -22f), ("eye8", 8f, -8f), ("level", 2.2f, 0f), ("above", 2.2f, -45f) };

    /// <summary>
    /// FW1 (the joint window's item 3: "finish and polish hold or lift value with tier along the tier axes, never darken
    /// it"): each finish row (every class's, and mail's family row) at T1-T4 on its own palette material, ONE CYLINDER AT
    /// A TIME at the stage's centre (four cylinders side by side would each see the sun and the sky from another angle,
    /// and that bias was as large as the effect: FW1's first sweeps), read as the mean luma of its inner box from every
    /// view of <see cref="FinishViews"/>. A row whose luma falls from one tier to the next, or from T1 to T4, by more than
    /// <see cref="FinishFallLuma"/> in any view is an error on the sheet: JF's metal row read 73.7, 67.9, 60.9, 53.1 from
    /// 22 degrees above (T4 the darkest), and this is the check that sees it.
    /// </summary>
    private async Task FinishValueByTier(DetailRecord r, GearDetailsConfig? details, (string Class, string Material, string Family)[] rowsOf)
    {
        var table = new JsonArray();
        foreach (var (cls, mat, family) in rowsOf)
        {
            var row = new JsonObject { ["class"] = cls, ["family"] = family };
            foreach (var (view, d, pitch) in FinishViews)
            {
                var target = new Vector3(0f, CylMidY, 0f);
                var pr = Mathf.DegToRad(pitch);
                var lumas = new double[4];
                for (var t = 1; t <= 4; t++)
                {
                    var f = FinishFor(cls, t, details, family);
                    var arrays = SynthCylinder("h", SurfaceChart.SubClassOf(family), t, Albedo(mat), f, false, 0.02f, true, 0.0163f);
                    var mi = SpawnSynth(PeopleAssets.ToDetailLookMesh(arrays), Detail(Array.Empty<float>()), Vector3.Zero);
                    _cam.Position = target + new Vector3(0f, -MathF.Sin(pr), MathF.Cos(pr)) * d;
                    _cam.LookAt(target, Vector3.Up);
                    var img = await Shot(null);
                    lumas[t - 1] = BoxLumaMean(img, mi);
                    Despawn(mi);
                }
                row[view] = new JsonArray(lumas.Select(x => (JsonNode)Math.Round(x, 2)).ToArray());
                r.Line($"finish value by tier: {family} ({cls}) {view}: T1-T4 {string.Join(", ", lumas.Select(x => x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)))} luma");
                for (var t = 1; t < 4; t++)
                    if (lumas[t] < lumas[t - 1] - FinishFallLuma)
                        r.Errors.Add($"[details] finish: {family} ({cls}) reads darker at T{t + 1} than at T{t} from the {view} view ({lumas[t]:F2} < {lumas[t - 1]:F2} luma): polish must hold or lift value with tier");
                if (lumas[3] < lumas[0] - FinishFallLuma)
                    r.Errors.Add($"[details] finish: {family} ({cls}) reads darker at T4 than at T1 from the {view} view ({lumas[3]:F2} < {lumas[0]:F2} luma): polish must hold or lift value with tier");
            }
            table.Add(row);
            await Frames(2);
        }
        r.Json["finishValueByTier"] = table;
    }

    /// <summary>The fall from one tier to the next a finish row may show in a view before it is an error: half a luma
    /// step, under the eye's notice and over the capture's noise (the grid is deterministic; repeated runs agree to the
    /// hundredth).</summary>
    private const double FinishFallLuma = 0.5;

    // =================================================================================================================
    // B2: mail and brushed plate stay apart at 8 and 14 tiles with the fade on
    // =================================================================================================================

    private async Task MailAgainstPlate(DetailRecord r, string dir, List<DetailSwatch> swatches)
    {
        var mail = swatches.First(s => s.Pattern == "mail.riveted");
        var plate = swatches.First(s => s.Pattern == "metal.brushed");
        var steel = Albedo("steel");
        // Mail is its own family, raw-ish (T2); the plate polished (T3): each as an item of its kind would be. FW1: each takes
        // its family's finish as the assembly writes it (FinishRow's family overload: mail's own row, the plate the metal
        // class row), and the mail's rings shadow the sun by its family's cavity light share (material-palette.json pbr):
        // the mail response itself, never a recolour.
        var mailArr = SynthCylinder("0", SurfaceChart.SubClassOf("mail"), 2, steel, FinishFor("metal", 2, _ctx?.Details, "mail"), true, mail.Period, false, 0.0326f);
        var plateArr = SynthCylinder("0", SurfaceChart.SubClassOf("metal"), 3, steel, FinishFor("metal", 3, _ctx?.Details, "metal"), true, plate.Period, false, 0.0326f);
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
                // JF (review of F2e): the analytic quilting's period is so long that its footprint fade never engages at 8-20
                // tiles, so B3 measured nothing of the fade there; at 30 and 40 tiles a 0.06-tile period spans under two
                // pixels and the fade (with its variance returned through ToksvigRoughness) is what B3 then measures.
                foreach (var d in pattern == "quilt.diamond" ? new[] { 8f, 14f, 20f, 30f, 40f } : new[] { 8f, 14f, 20f })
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
                    var pxPerTile = Px / (2f * d * MathF.Tan(Mathf.DegToRad(_cam.Fov) * 0.5f));
                    var engaged = 1f / Math.Max(s.Period * pxPerTile, 1e-4f) > 0.5f;
                    r.Line($"B3 {pattern} at {d:0} tiles: filtered mean luma {faded:F2}, unfiltered reference {raw:F2} (8 jittered frames, limiter off): delta {delta:+0.00;-0.00;0.00} (bar 4){(GearGrammar.FieldPatterns.Contains(pattern) && DetailAtlas.LayerIndex(pattern) < 0 ? (engaged ? "; the analytic fade engaged" : "; the analytic fade not engaged") : "")}");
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

    // =================================================================================================================
    // JF: THE REAL DETAILS SHEET - F2b's shared modules and trim kits on hosts, meshed by the people mesher at LOD-H,
    // LOD0, LOD1 and LOD2, charted and assembled by F2d's code (LookAssembler.AssembleLoose: the chart, the exposed
    // edges, the INK region table, convexity, the seam split, the finish of the tier) and drawn by F2e's variants (spec
    // 14.1.3.1 JF; 12.1; 3.7; 5.12)
    // =================================================================================================================
    //
    // WHY THESE HOSTS AND NOT F2b'S FIXTURES. The fixture hosts (tests/.../detail-hosts.json) are analytic surfaces whose
    // (s, theta) and chart numbers are hand arithmetic for the builder's tests: a plane charted as a patch of an arm, a
    // cylinder span charted as a whole torso. Meshed, their charts would not be the mesher's, so every INK record would
    // land where the chart says and the geometry is not. The sheet's hosts are LOFTS whose (s, theta) ARE the mesher's own
    // part-local coordinates (read back through BodyGeometry's Local on the baked part, so even the frame's start and
    // sense are the engine's), and whose chart (length and wrap) is read back from F2d's own chart of the meshed host:
    // every anchor F2b places and every INK record F2d charts then agree by construction, as AR2a's AssetField will make
    // them agree on real gear. What the sheet shows is therefore the Foundation's modules as the game will draw them.

    /// <summary>A sheet host: a capped tube (a bracer, a cuff), its material and stratum, and the anchors it publishes
    /// besides its two rims and its face (seams and points by theta measured from the side the camera sees, rings at s).</summary>
    private sealed record SheetHost(string Id, string Kind, string Stratum, string Material, float Radius, float Length,
                                    (string Name, float ThetaFromFront)[] Seams, (string Name, float S)[] Rings,
                                    (string Name, float S, float ThetaFromFront)[] Points);

    // A steel bracer (arm-sized: radius 0.055 plan, 0.16 long) and a leather cuff. Theta is given from the FRONT and
    // turned into the engine's theta once the frame is read back.
    private static readonly SheetHost[] SheetHosts =
    {
        new("jf.bracer", "shell", "rigid", "steel", 0.055f, 0.16f,
            [("closure", 0f), ("back", 180f)], [("mid", 0.5f)],
            [("boss", 0.5f, 0f), ("end.0.L", 0.08f, -35f), ("end.0.R", 0.08f, 35f)]),
        new("jf.cuff", "band", "trim", "leather", 0.058f, 0.07f, [("back", 180f)], [("mid", 0.5f)], [("buckle", 0.5f, 0f)]),
    };

    private const int SheetCellPx = 360;
    private const float SheetCloseTiles = 0.30f;
    private const int SheetRows = 9;       // s rows of the host grid (0..1)
    private const int SheetCols = 36;      // theta columns (10 degrees), closed

    /// <summary>One host at one tier with its calls, built and meshed: the placed form, the builder's output, the loose
    /// piece (LOD0-LOD2 and LOD-H), the assembler that charts it, and the engine theta of the chart's own seam (theta 0)
    /// measured from the front.</summary>
    private sealed record SheetBuild(SheetHost Host, int Tier, DetailBuilder.PlacedForm Form, DetailBuilder.DetailOut Out,
                                     PieceMesh Mesh, LookAssembler Assembler, float Unit, float SeamFromFront, Func<float, float> PhiOf);

    private async Task ModulesOnHosts(DetailRecord r, string dir, GearDetailsConfig details)
    {
        var configs = PeopleConfigs.Current;
        var assembler = new LookAssembler(_kitCatalog, _cfg, _palette, configs.Npc.Muted, configs.Gear.SlotCodes, _par) { Details = details };
        var builder = new PieceBuilder(_kit, _palette, configs.Npc.Muted);
        var lattice = _kit.Lattice("standard");
        var unit = _kit.BaseRecipe(KitCatalog.Planoman, "standard", PeopleKit.Heads[0]).Unit;
        var sheet = new JsonObject { ["unitTilesPerPlan"] = unit, ["latticeCells"] = string.Join(",", lattice.Cells) };
        var cells = new JsonArray();
        r.Line($"real sheet: hosts are capped lofts meshed on the standard build's lattice (cells {string.Join(", ", lattice.Cells.Select(c => c.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)))} plan; LOD-H at cell / {details.Levels.HCellDiv}), {unit:0.###} tiles per plan unit");
        PeopleShaders.SetMarkLight(1f);

        // ---- the trim kits by tier (rows: the four levels close, then each level at its own read distance) --------
        foreach (var (host, kit) in new[] { (SheetHosts[0], "edge.metal"), (SheetHosts[0], "edge.metal.lower"), (SheetHosts[1], "edge.leather") })
        {
            var img = Image.CreateEmpty(SheetCellPx * 4, SheetCellPx * 8, false, Image.Format.Rgba8);
            img.Fill(new Color(0.08f, 0.08f, 0.08f));
            for (var tier = 1; tier <= 4; tier++)
            {
                var t = tier;
                var b = BuildSheetHost(host, tier, details, assembler, builder, lattice, unit, form =>
                    form.Anchors.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge && GearGrammar.EdgeTakesModules(DetailBuilder.EdgeClassOf(a)))
                        .SelectMany(a => KitCalls(details, kit, t, host.Id, DetailBuilder.FullName(a))).ToList(), r);
                // Framed on the host's middle ring, front: both kitted rims are in the picture.
                var focus = FrontSample(b.Form.Anchors.Anchors.First(a => a.Kind == GearGrammar.AnchorKind.Ring));
                var rows = new (string Level, float D)[]
                {
                    ("h", SheetCloseTiles), ("0", SheetCloseTiles), ("1", SheetCloseTiles), ("2", SheetCloseTiles),
                    ("h", 4f), ("0", 8f), ("1", 20f), ("2", 40f),
                };
                for (var ri = 0; ri < rows.Length; ri++)
                {
                    var (level, d) = rows[ri];
                    var cell = await SheetCell(b, level, focus, d, 20f, cells, $"kit {kit} on {host.Id} T{tier} level {level} at {d:0.##} tiles");
                    img.BlitRect(cell, new Rect2I(0, 0, SheetCellPx, SheetCellPx), new Vector2I((tier - 1) * SheetCellPx, ri * SheetCellPx));
                }
                if (tier == 4)
                    r.Line($"real sheet: {host.Id} anchors: {string.Join(", ", b.Form.Anchors.Anchors.Select(a => DetailBuilder.FullName(a) + (a.Kind == GearGrammar.AnchorKind.Edge ? $" ({DetailBuilder.EdgeClassOf(a)})" : "")))}; the chart's theta seam is {b.SeamFromFront:0} degrees from the front");
            }
            var name = $"real_kit_{kit}_{host.Id}.png";
            img.SavePng(Path.Combine(dir, name));
            r.Line($"real sheet: {name}: columns T1-T4; rows LOD-H, LOD0, LOD1, LOD2 at {SheetCloseTiles} tiles, then LOD-H at 4, LOD0 at 8, LOD1 at 20 and LOD2 at 40 tiles (each a centre crop enlarged nearest-neighbour)");
        }

        // ---- every shared module and variant at T4 (rows: variants; columns: the four levels, close) ---------------
        foreach (var module in GearGrammar.ModuleKinds.Where(m => details.Modules.TryGetValue(m, out var mr) && mr.Owner == GearGrammar.ModuleOwner.Shared))
        {
            var row = details.Modules[module];
            var host = module is "stitch" or "strap" ? SheetHosts[1] : SheetHosts[0];
            var variants = row.VariantWords.Where(w => !w.StartsWith('_')).ToList();
            var img = Image.CreateEmpty(SheetCellPx * 4, SheetCellPx * variants.Count, false, Image.Format.Rgba8);
            img.Fill(new Color(0.08f, 0.08f, 0.08f));
            for (var vi = 0; vi < variants.Count; vi++)
            {
                var variant = variants[vi];
                DetailBuilder.FieldAnchor? at = null;
                var b = BuildSheetHost(host, 4, details, assembler, builder, lattice, unit, form =>
                {
                    at = form.Anchors.Anchors.FirstOrDefault(a => row.Bind.Contains(a.Kind)
                        && (a.Kind != GearGrammar.AnchorKind.Edge || GearGrammar.EdgeTakesModules(DetailBuilder.EdgeClassOf(a))));
                    return at is null ? [] : [new DetailCall(module, variant, host.Id, DetailBuilder.FullName(at), 1, SheetCallParams(module))];
                }, r);
                if (at is null) { r.Errors.Add($"[details] real sheet: {module} binds no anchor of {host.Id}"); continue; }
                // Aim at the module itself when it places one or two instances (a crest, a setting, a strap's buckle sit at
                // one point of their anchor, which need not face the front), else at the anchor's front.
                var drawn = b.Out.Instances.Where(i => i.Lods.Length > 0 || i.Ink.Count > 0).ToList();
                var focus = drawn.Count is > 0 and <= 2
                    ? new DetailBuilder.AnchorSample(drawn[0].P, drawn[0].N, drawn[0].T, "host", 0f, 0f, 0f)
                    : at.Kind is GearGrammar.AnchorKind.Edge or GearGrammar.AnchorKind.Ring or GearGrammar.AnchorKind.Face
                        ? FrontSample(at) : at.Samples[at.Samples.Count / 2];
                for (var li = 0; li < 4; li++)
                {
                    var level = new[] { "h", "0", "1", "2" }[li];
                    var cell = await SheetCell(b, level, focus, SheetCloseTiles * 0.7f, 15f, cells, $"{module}/{variant}@{DetailBuilder.FullName(at)} on {host.Id} T4 level {level}");
                    img.BlitRect(cell, new Rect2I(0, 0, SheetCellPx, SheetCellPx), new Vector2I(li * SheetCellPx, vi * SheetCellPx));
                }
            }
            var name = $"real_module_{module}.png";
            img.SavePng(Path.Combine(dir, name));
            r.Line($"real sheet: {name}: rows {string.Join(", ", variants)}; columns LOD-H, LOD0, LOD1, LOD2 at {SheetCloseTiles * 0.7f:0.##} tiles, T4, on {host.Id}, turned to the call's anchor");
        }
        await SeamStraddle(r, dir, details, assembler, builder, lattice, unit, cells);
        await CrestRims(r, dir, details, assembler, builder, lattice, unit, cells);
        sheet["cells"] = cells;
        r.Json["realSheet"] = sheet;
        _cam.Fov = VerticalFov(EyeFovH);
        await Frames(2);
    }

    /// <summary>
    /// The seam-straddle check (JF): an engrave band (a T4 seam band) on the bracer's front closure, and the same band on
    /// a seam laid on the chart's own theta 0, where u wraps (the back centre of a Planoman torso, JF's probe). A band is
    /// symmetric about its seam, so the assembled vertices that carry its border index split evenly between the two sides
    /// of the seam line, at LOD-H and LOD0; a band whose one half is lost where u wraps is a loud error, never a quiet
    /// half-drawn ornament. Pictures: real_seam_band.png (rows: the closure, then theta 0; columns LOD-H, LOD0).
    /// </summary>
    private async Task SeamStraddle(DetailRecord r, string dir, GearDetailsConfig details, LookAssembler assembler, PieceBuilder builder,
                                    BuildLattice lattice, float unit, JsonArray cells)
    {
        var host = SheetHosts[0];
        var img = Image.CreateEmpty(SheetCellPx * 2, SheetCellPx * 2, false, Image.Format.Rgba8);
        var check = new JsonArray();
        var rowIx = 0;
        foreach (var seam in new[] { "seam.closure", "seam.chart0" })
        {
            var b = BuildSheetHost(host, 4, details, assembler, builder, lattice, unit,
                                   _ => [new DetailCall("engrave", "band", host.Id, seam, 1, new JsonObject())], r);
            var line = b.Form.Anchors.Anchors.First(a => DetailBuilder.FullName(a) == seam);
            var seamPhi = b.PhiOf(line.Samples[0].Theta);
            for (var li = 0; li < 2; li++)
            {
                var level = li == 0 ? "h" : "0";
                var a = b.Assembler.AssembleLoose(b.Mesh, level, out _);
                var precision = level == "h" ? SurfaceChart.ChannelPrecision.Float : SurfaceChart.ChannelPrecision.Half;
                int left = 0, right = 0;
                for (var v = 0; v < a.Core.Positions.Length; v++)
                {
                    if (SurfaceChart.ReadC2(a.Custom2, precision, v, 3) < 0) continue;
                    var p = a.Core.Positions[v];
                    var d = Mathf.RadToDeg(MathF.Atan2(p.Z, p.X)) - seamPhi;
                    d = (d % 360f + 540f) % 360f - 180f;
                    if (MathF.Abs(d) < 0.5f) continue;   // on the line itself
                    if (d < 0) left++; else right++;
                }
                var even = left + right > 0 && Math.Min(left, right) >= 0.5 * Math.Max(left, right);
                check.Add(new JsonObject { ["seam"] = seam, ["level"] = level, ["left"] = left, ["right"] = right, ["even"] = even });
                var levelChart = b.Assembler.ChartOf(b.Mesh, level);
                var levelWrap = levelChart.WrapU.Length > 0 ? levelChart.WrapU.Max() : 0f;
                var levelLength = Enumerable.Range(0, levelChart.VertexCount).Select(x => SurfaceChart.ReadC2(levelChart.Custom2, levelChart.Precision, x, 1)).DefaultIfEmpty(0f).Max();
                r.Line($"seam band: engrave/band on {seam} (theta {line.Samples[0].Theta:0}) level {level}: {left} vertices carry the band left of the line, {right} right ({(even ? "even" : "UNEVEN")}); the level's chart wrap {levelWrap:0.#####} and length {levelLength:0.#####} tiles, the record's {b.Form.Charts[0].TurnTiles:0.#####} and {b.Form.Charts[0].LengthTiles:0.#####}");
                if (!even) r.Errors.Add($"[details] seam band: the band on {seam} draws {left} vertices left of its line and {right} right at level {level}: half of it is lost where the chart's u wraps");
                var cell = await SheetCell(b, level, line.Samples[line.Samples.Count / 2], SheetCloseTiles * 0.7f, 10f, cells,
                                           $"engrave/band@{seam} T4 level {level}");
                img.BlitRect(cell, new Rect2I(0, 0, SheetCellPx, SheetCellPx), new Vector2I(li * SheetCellPx, rowIx * SheetCellPx));
            }
            rowIx++;
        }
        img.SavePng(Path.Combine(dir, "real_seam_band.png"));
        r.Json["seamBand"] = check;
    }

    // ---- FW3a: point ornaments round a closed rim ------------------------------------------------------------------
    //
    // WHY THIS SHEET. The owner's answer "crest-ring-or-repeat" (2026-10-16): a point ornament called along a whole
    // CLOSED edge repeats at a spacing round the rim, like rivets - each copy keeps its own shape (a crown of points, a
    // row of acorns, a ring of horns), the spacing by the rivets' density law, so a higher tier sets copies closer and
    // sharper, not bigger - "then re-shoot this sheet on a helmet rim and a bracer cuff". The module sheet above shows
    // each crest at T4 on the bracer only; this one shows every point form on the two rims the owner named, at every
    // tier, the whole rim from below, and the far level at its read distance, beside the comb (the edge form, which
    // keeps running along the edge) as the control row. The sheet's own check is the rule itself: on a closed rim a
    // point form places at least three copies at T1 and more at T4 than at T1, every copy of one run drawing the same
    // template - a lone instance, or a T4 no denser than T1, is an error on the sheet (it is what JF and FW1 drew).

    /// <summary>A helmet-sized steel shell (a head's girth: radius 0.105 plan) whose lower edge is the helmet's rim.</summary>
    private static readonly SheetHost HelmRimHost = new("fw3a.helm", "shell", "rigid", "steel", 0.105f, 0.12f,
                                                        [("back", 180f)], [("mid", 0.5f)], []);

    /// <summary>The rows: the comb (the edge form, the control) and the point forms the owner's rule names - the bead,
    /// scroll and acorn finials, the plume, the horn, the point, the spur, the liripipe - and the gadling, the catalogue's
    /// other point form. A variant the library marks as repeating that is missing here is a sheet error, so the list
    /// cannot fall behind the rows.</summary>
    private static readonly string[] CrestRimRows =
        ["comb", "point", "finial.bead", "finial.scroll", "finial.acorn", "plume", "horn", "gadling", "spur", "liripipe"];

    /// <summary>Each rim: its host, the closed edge, and the call's height (a crest's height is the caller's, spec
    /// 3.7.5: a helmet's rim ornaments a little larger than a bracer's cuff).</summary>
    private static readonly (SheetHost Host, string Edge, double Height, string Name)[] CrestRimHosts =
    {
        (HelmRimHost, "edge.lower", 0.035, "helmet rim"),
        (SheetHosts[0], "edge.lower", 0.025, "bracer cuff"),
    };

    private async Task CrestRims(DetailRecord r, string dir, GearDetailsConfig details, LookAssembler assembler, PieceBuilder builder,
                                 BuildLattice lattice, float unit, JsonArray cells)
    {
        var row = details.Modules["crest"];
        foreach (var w in row.VariantWords.Where(w => DetailBuilder.RepeatsAlong(row.Variants[w])))
            if (!CrestRimRows.Contains(w))
                r.Errors.Add($"[details] crest rims: '{w}' repeats along a closed edge but is not a row of this sheet");
        var check = new JsonArray();
        // FW3 (the review of FW3a): the repeat allowance is a MEASUREMENT TO REPORT (the owner's rule 1, 2026-10-16), so
        // the sheet is its reader - each rim's T4 copies, and the densest look a form makes, printed against it.
        var cap = row.Budget.RepeatCap;
        var t4Copies = new Dictionary<(string Host, string Variant), int>();
        foreach (var (host, edge, height, name) in CrestRimHosts)
        {
            // Columns: T1-T4 at LOD0, close; the whole rim at T4 (LOD-H, from below); LOD1 at 8 tiles (the far level of
            // the same design, read at the distance it is drawn at).
            const int cols = 6;
            var img = Image.CreateEmpty(SheetCellPx * cols, SheetCellPx * CrestRimRows.Length, false, Image.Format.Rgba8);
            img.Fill(new Color(0.08f, 0.08f, 0.08f));
            for (var vi = 0; vi < CrestRimRows.Length; vi++)
            {
                var variant = CrestRimRows[vi];
                if (!row.Variants.ContainsKey(variant)) { r.Errors.Add($"[details] crest rims: the library has no crest '{variant}'"); continue; }
                var copiesByTier = new int[5];
                for (var tier = 1; tier <= 4; tier++)
                {
                    var b = BuildSheetHost(host, tier, details, assembler, builder, lattice, unit,
                        _ => [new DetailCall("crest", variant, host.Id, edge, 1, new JsonObject { ["height"] = height })], r);
                    var drawn = b.Out.Instances.Where(i => i.Lods.Length > 0).ToList();
                    copiesByTier[tier] = drawn.Count;
                    var run = b.Out.Runs.FirstOrDefault();
                    var partsPer = drawn.Select(i => i.Parts.Count).Distinct().ToList();
                    var line = b.Form.Anchors.Anchors.First(a => DetailBuilder.FullName(a) == edge);
                    var rim = DetailBuilder.TotalArc(line);
                    check.Add(new JsonObject
                    {
                        ["host"] = host.Id, ["variant"] = variant, ["tier"] = tier, ["copies"] = drawn.Count,
                        ["rule"] = run?.Rule, ["pitch"] = run?.Pitch, ["rimArc"] = rim, ["vertLod0"] = b.Out.Vertices.Lod0,
                        ["vertLod1"] = b.Out.Vertices.Lod1, ["vertLodH"] = b.Out.Vertices.LodH,
                    });
                    r.Line($"crest rims: {variant} on the {name} ({host.Id} {edge}, rim {rim:0.###} plan) T{tier}: {drawn.Count} cop{(drawn.Count == 1 ? "y" : "ies")}, rule {run?.Rule}, pitch {run?.Pitch:0.####}; estimated vertices LOD-H {b.Out.Vertices.LodH} / LOD0 {b.Out.Vertices.Lod0} / LOD1 {b.Out.Vertices.Lod1} / LOD2 {b.Out.Vertices.Lod2}; parts per copy {string.Join("/", partsPer)}");
                    if (partsPer.Count > 1) r.Errors.Add($"[details] crest rims: {variant} T{tier} on the {name}: its copies draw {string.Join(" and ", partsPer)} parts, not one template each");
                    var front = FrontSample(line);
                    var cell = await SheetCell(b, "0", front, SheetCloseTiles, 15f, cells, $"crest/{variant}@{edge} on {host.Id} T{tier} level 0");
                    img.BlitRect(cell, new Rect2I(0, 0, SheetCellPx, SheetCellPx), new Vector2I((tier - 1) * SheetCellPx, vi * SheetCellPx));
                    if (tier < 4) continue;
                    // The whole rim: aimed at the rim's centre (its samples' mean) from 55 degrees BELOW (the rim is the
                    // host's lower edge, so from above the host's own wall hides all but its front), so the ring of
                    // copies reads all the way round its cap.
                    var centre = line.Samples.Aggregate(Vector3.Zero, (acc, s) => acc + s.P) / line.Samples.Count;
                    var whole = new DetailBuilder.AnchorSample(centre, new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 0f), "host", 0f, 0f, 0f);
                    // Framed so the rim and its T4 copies fill the cell as the bracer's do at the close distance (its
                    // radius plus two heights: FW3a's T4 point was twice as tall; since FW5 (note N20) no copy stands
                    // past 1.06 heights, so the margin is kept for a like frame, not for a taller point), the whole
                    // frame kept (no centre crop).
                    var frameD = SheetCloseTiles * (host.Radius + 2f * (float)height) / (SheetHosts[0].Radius + 2f * 0.025f);
                    cell = await SheetCell(b, "h", whole, frameD, -55f, cells, $"crest/{variant}@{edge} on {host.Id} T4 level h, the whole rim from below", wholeFrame: true);
                    img.BlitRect(cell, new Rect2I(0, 0, SheetCellPx, SheetCellPx), new Vector2I(4 * SheetCellPx, vi * SheetCellPx));
                    cell = await SheetCell(b, "1", front, 8f, 15f, cells, $"crest/{variant}@{edge} on {host.Id} T4 level 1 at 8 tiles");
                    img.BlitRect(cell, new Rect2I(0, 0, SheetCellPx, SheetCellPx), new Vector2I(5 * SheetCellPx, vi * SheetCellPx));
                }
                if (variant == "comb")
                {
                    // The control: the comb is an EDGE form and keeps running along the edge as one instance.
                    if (copiesByTier.Skip(1).Any(n => n != 1)) r.Errors.Add($"[details] crest rims: the comb on the {name} places {string.Join("/", copiesByTier.Skip(1))} instances at T1-T4; an edge form runs as one");
                }
                else
                {
                    if (copiesByTier[1] < 3 || copiesByTier[4] <= copiesByTier[1])
                        r.Errors.Add($"[details] crest rims: {variant} on the {name} places {string.Join("/", copiesByTier.Skip(1))} copies at T1-T4; a point form on a closed rim repeats (at least 3 at T1) and sets closer at T4 than at T1");
                    t4Copies[(host.Id, variant)] = copiesByTier[4];
                    r.Line($"crest rims: repeat allowance: {variant} on the {name} at T4 places {copiesByTier[4]} of the look's budget.repeatCap {cap?.ToString() ?? "(none)"}");
                }
            }
            var file = $"real_crest_rim_{host.Id}.png";
            img.SavePng(Path.Combine(dir, file));
            r.Line($"crest rims: {file}: rows {string.Join(", ", CrestRimRows)}; columns T1-T4 at LOD0 ({SheetCloseTiles} tiles, 15 degrees), the whole rim at T4 (LOD-H, from 55 degrees below), LOD1 at 8 tiles (T4); the {name}, height {height} plan");
        }
        r.Json["crestRims"] = check;
        // The densest look a form makes on the two rims the owner named: one helmet rim and a bracer cuff on each arm, all
        // at T4 (FW3a's own worst case). Over the allowance is printed as OVER - a downgrade the owner can choose later
        // (rule 1: "we can always downgrade later") - and is never a sheet error, so no copy is ever cut to pass it.
        // FW4w: the library's budgets.mode (D187) is printed beside the report, so the sheet says which mode it was read in.
        r.Line($"crest rims: budgets.mode {_ctx?.Details?.Budgets.Mode ?? DetailBudgets.Report} (report: an allowance is printed, never enforced; enforce is a downgrade, D187)");
        var looks = new JsonArray();
        var helm = CrestRimHosts[0].Host.Id;
        var cuff = CrestRimHosts[1].Host.Id;
        foreach (var variant in CrestRimRows.Where(v => t4Copies.ContainsKey((helm, v)) && t4Copies.ContainsKey((cuff, v))))
        {
            var n = t4Copies[(helm, variant)] + 2 * t4Copies[(cuff, variant)];
            var over = cap is { } c && n > c;
            looks.Add(new JsonObject { ["variant"] = variant, ["copies"] = n, ["repeatCap"] = cap, ["over"] = over });
            r.Line($"crest rims: repeat allowance: the densest {variant} look (a helmet rim and two bracer cuffs at T4) places {n} copies against budget.repeatCap {cap?.ToString() ?? "(none)"}{(over ? " - OVER (reported, not cut: rule 1 of 2026-10-16)" : "")}");
        }
        r.Json["crestRepeatLooks"] = looks;
    }

    /// <summary>The shared trim kit's calls at one tier, placed on one anchor (a call that names its own anchor keeps it),
    /// resolved as the composers resolve them: absent below its first tier, its variant read from its rung, its params
    /// kept as written (the builder reads a param's tier rung itself), children recursively.</summary>
    private static IEnumerable<DetailCall> KitCalls(GearDetailsConfig details, string kit, int tier, string hostId, string at)
        => details.TrimKits[kit].Calls.Select(c => ResolveSheetCall(c, tier, hostId, at)).OfType<DetailCall>();

    private static DetailCall? ResolveSheetCall(ModuleCall c, int tier, string hostId, string placedAt)
    {
        if (c.FromTier > tier) return null;
        var variant = c.Variant;
        if (variant is null && c.VariantByTier is { } rung)
            for (var t = GearGrammar.MinTier; t <= tier; t++)
                if (rung.TryGetValue(t, out var w)) variant = w;
        if (variant is null) return null;
        var children = c.Children.Select(ch => ResolveSheetCall(ch, tier, hostId, ch.At)).OfType<DetailCall>().ToList();
        return new DetailCall(c.Module, variant, hostId, c.At.Length > 0 ? c.At : placedAt, c.FromTier, (JsonObject)c.Params.DeepClone()) { Children = children };
    }

    /// <summary>What a caller writes for a module the row's own size block cannot give (spec 3.7.5's key parameters):
    /// a crest's height, a setting's or an inlaid point's R; F2b's tests write the same numbers.</summary>
    private static JsonObject SheetCallParams(string module) => module switch
    {
        "crest" => new JsonObject { ["height"] = 0.05 },
        "setting" => new JsonObject { ["R"] = 0.010 },
        "inlay" => new JsonObject { ["R"] = 0.012 },
        _ => new JsonObject(),
    };

    /// <summary>The sample of an anchor whose normal faces the camera's side of the host most (+z, the front).</summary>
    private static DetailBuilder.AnchorSample FrontSample(DetailBuilder.FieldAnchor a)
        => a.Samples.OrderBy(s => (s.N - new Vector3(0f, 0f, 1f)).LengthSquared()).First();

    /// <summary>
    /// One host at one tier with its calls: the engine frame read back from the baked tube (where theta 0 is and which way
    /// theta runs), the placed form on the engine's (s, theta), the chart read back from F2d's chart of the bare meshed
    /// host (its length and its wrap: the u at which the chart's theta seam closes), the builder's output on that chart,
    /// then the host with its DETAIL parts as a loose piece at LOD0-LOD2 and LOD-H, its published edges and INK records
    /// handed to the two channel levels. Every notice goes onto the sheet.
    /// </summary>
    private SheetBuild BuildSheetHost(SheetHost h, int tier, GearDetailsConfig details, LookAssembler assembler, PieceBuilder builder,
                                      BuildLattice lattice, float unit, Func<DetailBuilder.PlacedForm, List<DetailCall>> calls, DetailRecord r)
    {
        var notes = new List<string>();
        var palette = SheetPalette(h, builder, notes);
        var piece = new LookPiece(h.Id, h.Material, 2, "FOREARMS", "plate", "", "") { Tier = tier, Stratum = h.Stratum, Ply = 0 };
        var tube = TubePart(h);

        // The engine's frame: theta 0 and the sense of theta, read from the baked part itself.
        var def = BodyRules.ToDef(_cfg.ParsePart(tube, h.Id, notes), _ => null);
        var shape = BodyGeometry.Bake(def, new Dictionary<string, BodyGeometry.BoneSpline>(), lattice.Cells[0], false);
        double ThetaAt(float phiDeg)
        {
            var phi = Mathf.DegToRad(phiDeg);
            var p = new Vector3(MathF.Cos(phi), 0f, MathF.Sin(phi)) * h.Radius + new Vector3(0f, h.Length * 0.5f, 0f);
            return SurfaceChart.Theta01(shape.Local(p)) * 360.0;
        }
        var t0 = ThetaAt(0f);
        var sense = ((ThetaAt(90f) - t0) % 360 + 360) % 360 < 180 ? 1f : -1f;
        // phi (geometric, from +X toward +Z; +Z faces the camera) of an engine theta, and the engine theta of the front.
        float Phi(float theta) => sense * (theta - (float)t0);
        var front = (float)(((t0 + sense * 90.0) % 360 + 360) % 360);
        float Engine(float fromFront) => ((front + sense * fromFront) % 360f + 360f) % 360f;

        // The bare host meshed once: its chart's length and wrap at LOD0, in tiles (F2d's numbers, not a guess).
        var bare = assembler.MeshLoose(piece, SheetRecipe(h.Id + ".bare", [tube], palette, lattice, unit, notes));
        var bareChart = assembler.ChartOf(bare, "0");
        var length = 0f;
        var wrap = 0f;
        for (var v = 0; v < bareChart.VertexCount; v++)
        {
            length = Math.Max(length, SurfaceChart.ReadC2(bareChart.Custom2, bareChart.Precision, v, 1));
            wrap = Math.Max(wrap, bareChart.WrapU[v]);
        }

        // The grid on the engine's (s, theta): rows s 0..1, columns theta from 0, closed.
        var S = Enumerable.Range(0, SheetRows).Select(i => (float)i / (SheetRows - 1)).ToList();
        var Th = Enumerable.Range(0, SheetCols).Select(j => 360f * j / SheetCols).ToList();
        var P = new List<Vector3>();
        var N = new List<Vector3>();
        foreach (var s in S)
            foreach (var th in Th)
            {
                var phi = Mathf.DegToRad(Phi(th));
                var radial = new Vector3(MathF.Cos(phi), 0f, MathF.Sin(phi));
                P.Add(new Vector3(0f, s * h.Length, 0f) + radial * h.Radius);
                N.Add(radial);
            }
        var grid = new DetailBuilder.SurfaceGrid("host", S, Th, P, N, true);
        var spec = new DetailBuilder.FieldSpec(
            [(DetailBuilder.GridSide.S0, new DetailBuilder.EdgeFlags()), (DetailBuilder.GridSide.S1, new DetailBuilder.EdgeFlags())],
            // Every host also publishes a seam ON the chart's own theta 0 (seam.chart0, last, so "the first anchor a module
            // binds" never picks it): the line the seam-straddle check (SeamStraddle) puts a band on.
            h.Seams.Select(x => new DetailBuilder.GridLine(GearGrammar.AnchorKind.Seam, x.Name, Engine(x.ThetaFromFront)))
                .Append(new DetailBuilder.GridLine(GearGrammar.AnchorKind.Seam, "chart0", 0f)).ToList(),
            h.Rings.Select(x => new DetailBuilder.GridLoop(GearGrammar.AnchorKind.Ring, x.Name, x.S)).ToList(),
            h.Points.Select(x => new DetailBuilder.GridPoint(x.Name, x.S, Engine(x.ThetaFromFront))).ToList(), "outer");
        var field = DetailBuilder.FieldOf(h.Id, grid, spec);
        var family = details.ByMaterial.TryGetValue(h.Material, out var f) ? f : h.Material;
        var cls = _palette.Materials.TryGetValue(h.Material, out var sw) ? sw.Mat.ToString().ToLowerInvariant() : "metal";
        var form = new DetailBuilder.PlacedForm(h.Id, h.Kind, h.Stratum, 0, family, cls, GearGrammar.SizeBlock.Worn, tier, true, 1f,
                                                field, new TubeSeat(h.Radius), [])
        {
            Rides = [new DetailBuilder.RideSpan("host", 1f, "root")],
            Charts = [new DetailBuilder.PartChart("host", length, wrap, unit)],
        };
        var o = DetailBuilder.Build(form, calls(form), details, null);
        notes.AddRange(o.Notices);

        // The recipe id names the build (FNV-1a 64 of the builder's canonical text, Core's hash): deterministic across
        // processes, unlike string.GetHashCode, so the per-part PieceHash bytes and every picture are reproducible.
        var id = $"{h.Id}.t{tier}.{DetailAtlas.LayerHash(System.Text.Encoding.UTF8.GetBytes(DetailBuilder.CanonicalText(o))):x16}";
        List<JsonObject> parts = [tube, .. o.Parts];
        var mesh = assembler.MeshLoose(piece, SheetRecipe(id, parts, palette, lattice, unit, notes));
        var variant = LevelVariant.For(GearGrammar.DetailLevel.LodH, details.Levels)
            .Apply(SheetRecipe(id, parts, palette, lattice, unit, notes), lattice, _cfg);
        assembler.MeshLevel(mesh, "h", variant);
        var edges = field.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge)
            .Select(a => new SurfaceChart.EdgeLine(DetailBuilder.FullName(a), DetailBuilder.EdgeClassOf(a), a.Samples.Select(s => s.P * unit).ToList()))
            .ToList();
        mesh.SetDetailInputs("0", edges, o.Ink);
        mesh.SetDetailInputs("h", edges, o.Ink);
        foreach (var n in notes.Distinct()) r.Line($"real sheet: {h.Id} T{tier}: notice {n}");
        var seamFromFront = ((sense * (0f - front)) % 360f + 360f) % 360f;
        return new SheetBuild(h, tier, form, o, mesh, assembler, unit, seamFromFront, Phi);
    }

    /// <summary>The host tube (a MASS loft along +y with flat caps, so each rim is a crisp edge): rides the toy's root.</summary>
    private static JsonObject TubePart(SheetHost h) => new()
    {
        ["id"] = "host", ["kind"] = "loft", ["swatch"] = "body", ["rides"] = "root",
        ["ctrl"] = new JsonArray(new JsonArray(0.0, 0.0, 0.0), new JsonArray(0.0, (double)h.Length, 0.0)),
        ["prof"] = new JsonArray(new JsonArray(0.0, (double)h.Radius, (double)h.Radius), new JsonArray(1.0, (double)h.Radius, (double)h.Radius)),
        ["caps"] = new JsonArray("flat", "flat"),
    };

    /// <summary>A bone-less piece recipe of <paramref name="parts"/> (every part rides the root), on the build's lattice,
    /// as PieceBuilder finishes a kit piece (biped, units H, the build's Unit, PieceHash per part, the hash last).</summary>
    private BodyRecipe SheetRecipe(string id, IReadOnlyList<JsonObject> parts, IReadOnlyDictionary<string, SwatchDef> palette,
                                   BuildLattice lattice, float unit, List<string> notes)
    {
        var defs = parts.Select(p =>
        {
            var q = (JsonObject)p.DeepClone();
            q["rides"] = "root";
            return BodyRules.ToDef(_cfg.ParsePart(q, id, notes), _ => null);
        }).Select(d => d with { PieceHash = StableSeed.Hash01($"{id}:{d.Id}") }).ToArray();
        var r = new BodyRecipe
        {
            EnemyId = id, Plan = "biped", Units = "H", Unit = unit, VisualSize = 1f, HurtboxRadius = 0.4f, Tier = 1,
            Category = "humanoid", Rim = 0f, Parts = defs, Palette = palette,
            PieceCells = lattice.Cells.ToArray(), PieceOrigins = lattice.Origins.ToArray(),
            // FW1 (item 1): a tiered host's MASS rim is meshed with its feature vertices (levels.sharpDeg), as AR2a's and
            // WE2a's tiered recipes will be, so a trim kit's roll sits on the corner itself at every level and the rim
            // reads crisp, never a chamfer that changes size round the loop.
            SharpDeg = (float)(_ctx?.Details?.Levels.SharpDeg ?? 0) is var sd && sd > 0f ? sd : null,
        };
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>The sheet piece's swatches as PieceBuilder bakes a worn piece's: body and trim in the host's material,
    /// the leather role in leather, the void of an opening, and the miss swatch.</summary>
    private Dictionary<string, SwatchDef> SheetPalette(SheetHost h, PieceBuilder builder, List<string> notes) => new(StringComparer.Ordinal)
    {
        ["body"] = builder.SurfaceSwatch("body", h.Material, "FOREARMS", false, notes),
        ["trim"] = builder.SurfaceSwatch("trim", h.Material, "FOREARMS", false, notes),
        ["leather"] = builder.SurfaceSwatch("body", "leather", "FOREARMS", false, notes) with { Key = "leather" },
        // An eyelet's or breath hole's core is the void swatch (gear-details.json rivet variants' "core"), the fixed
        // opening colour a worn piece bakes too.
        ["void"] = builder.SurfaceSwatch("void", h.Material, "FOREARMS", false, notes),
        // The builder marks a miss in the MISS swatch only (DetailBuilder.Marked), so the dark half of a piece's miss pair
        // is not needed here.
        [PieceBuilder.MissSwatch] = builder.Swatch(PieceBuilder.MissSwatch, _palette.Flair.Miss, MatClass.Matte, 0f),
    };

    /// <summary>The tube's seat (spec 3.7.3 item 5): the signed distance to its infinite cylinder, exact on its side.</summary>
    private sealed class TubeSeat(float radius) : DetailBuilder.ISeatSurface
    {
        public float Distance(Vector3 p) => new Vector2(p.X, p.Z).Length() - radius;
        public Vector3 Normal(Vector3 p) => new Vector3(p.X, 0f, p.Z) is { } q && q.LengthSquared() > 1e-12f ? q.Normalized() : new Vector3(1f, 0f, 0f);
    }

    /// <summary>
    /// One cell: the host at <paramref name="level"/> assembled through F2d's code (AssembleLoose), drawn on the people
    /// path of that level (LOD-H and LOD0 the detail variant with the host's own INK region table; LOD1 and LOD2 the lite
    /// material, their finish and tail baked), turned so <paramref name="focus"/> faces the camera, seen from
    /// <paramref name="elevationDeg"/> above at <paramref name="d"/> tiles; a far cell is the centre crop enlarged
    /// nearest-neighbour, as the atlas grid shows its far columns.
    /// </summary>
    private async Task<Image> SheetCell(SheetBuild b, string level, DetailBuilder.AnchorSample focus, float d, float elevationDeg,
                                        JsonArray cells, string label, bool wholeFrame = false)
    {
        var assembled = b.Assembler.AssembleLoose(b.Mesh, level, out var notes);
        var detailLevel = level is "h" or "0";
        var mesh = detailLevel ? PeopleAssets.ToDetailLookMesh(assembled) : PeopleAssets.ToLookMesh(assembled.Core);
        var mat = detailLevel ? PeopleShaders.DetailInstance(InkRegions.Pack(assembled.Regions), false, true, b.Unit) : null;
        var mi = SpawnSynth(mesh, mat, Vector3.Zero);
        var root = _synthRoots[mi];
        var yaw = MathF.Atan2(focus.N.X, focus.N.Z);
        root.Rotation = new Vector3(0f, -yaw, 0f);
        var target = new Vector3(0f, CylMidY, 0f);
        root.Position = target - root.Basis * (focus.P * b.Unit);
        var el = Mathf.DegToRad(elevationDeg);
        _cam.Position = target + new Vector3(0f, MathF.Sin(el), MathF.Cos(el)) * d;
        _cam.LookAt(target, Vector3.Up);
        await Frames(2);
        var img = await Shot(null);
        img.Convert(Image.Format.Rgba8);
        // FW3a: a whole-frame cell (the crest rims' whole-rim view) keeps the full frame at its distance instead of the
        // close window every other cell crops to.
        var crop = wholeFrame ? Px : Math.Clamp((int)MathF.Round(Px * SheetCloseTiles / d), 8, Px);
        var c = _cam.UnprojectPosition(target);
        var rect = new Rect2I(Math.Clamp((int)c.X - crop / 2, 0, Px - crop), Math.Clamp((int)c.Y - crop / 2, 0, Px - crop), crop, crop);
        var cell = img.GetRegion(rect);
        cell.Resize(SheetCellPx, SheetCellPx, crop >= SheetCellPx ? Image.Interpolation.Lanczos : Image.Interpolation.Nearest);
        cells.Add(new JsonObject
        {
            ["cell"] = label, ["vertices"] = assembled.Core.Positions.Length, ["inkRegions"] = assembled.Regions.Count,
            ["detailMaterial"] = mat is not null, ["notices"] = new JsonArray(notes.Select(n => (JsonNode?)n).ToArray()),
        });
        Despawn(mi);
        return cell;
    }

    private static string SheetMarkdown(DetailRecord r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# details (F2e's synthetic sheet and JF's real sheet; people spec 5.12, 14.1.3.1)");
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
        sb.AppendLine("- THE REAL SHEET (JF): F2b's modules on capped-tube hosts (a steel bracer, a leather cuff) whose (s, theta) are the");
        sb.AppendLine("  mesher's own, meshed on the standard build's lattice, charted and assembled by LookAssembler.AssembleLoose:");
        sb.AppendLine("  - `real_kit_<kit>_<host>.png`: columns T1-T4; rows LOD-H, LOD0, LOD1, LOD2 at 0.3 tiles, then LOD-H at 4,");
        sb.AppendLine("    LOD0 at 8, LOD1 at 20 and LOD2 at 40 tiles (centre crops enlarged nearest-neighbour).");
        sb.AppendLine("  - `real_module_<module>.png`: one row per variant at T4; columns LOD-H, LOD0, LOD1, LOD2, turned to the anchor.");
        sb.AppendLine("  - `real_seam_band.png`: a T4 engrave band on the front closure (top) and on the chart's own theta 0 (bottom),");
        sb.AppendLine("    LOD-H left, LOD0 right; the seam band lines measure its vertices on each side of the seam.");
        sb.AppendLine("  - `real_crest_rim_<host>.png` (FW3a): every point form repeated round a closed rim (a helmet's, a bracer's cuff),");
        sb.AppendLine("    the comb first as the edge-form control; columns T1-T4 at LOD0 (0.3 tiles), the whole rim at T4 from below");
        sb.AppendLine("    (LOD-H) and LOD1 at 8 tiles; the crest rims lines give each run's copies, pitch and estimated vertices.");
        sb.AppendLine();
        sb.AppendLine("## Measurements");
        foreach (var l in r.Lines) sb.AppendLine("- " + l);
        sb.AppendLine();
        sb.AppendLine(r.Errors.Count == 0 ? "## Errors: none" : "## Errors");
        foreach (var e in r.Errors) sb.AppendLine("- " + e);
        return sb.ToString();
    }

    // =================================================================================================================
    // F6: THE FINISH BOARD (review4 PLAN row F6; PROPOSAL 3.8 and Drill 5; the owner's checkpoint-A decision 3)
    // =================================================================================================================
    //
    // WHAT IT IS. Every finish row (FinishRow.Ids: the palette's named rows and gear-details.json's class and family rows,
    // one id space) times every palette material, on three shapes - a sphere (the whole highlight lobe and terminator), a
    // chamfered plate (a flat field with a declared edge, where the edge terms live) and the T4 guard (the shipped
    // sword_1h class composed at T4 by the slice's own key, the guard cropped by its own vertices) - in the lab's five
    // light states (GearTimes: noon, dawn, dusk, lastlight, night), through the real people detail shader. One contact
    // sheet per (hour, shape): rows the finish ids, columns the materials, BoardCellPx square each, never resampled; one
    // mask per shape (the geometry and the camera do not move between cells); metrics.json with the grid order and each
    // cell's finish numbers. people_sheet_finish.py turns them into the row's text gates against bands fixed beforehand
    // from the reference photos (G1 fingerprint, G2 no washout, G3 night).
    //
    // WHAT A CELL DRAWS, ALL FROM DATA. Its albedo is the material's palette hex; its per-vertex finish is
    // FinishRow.ForNamed(finish, BoardTier) - the same numbers assembly writes; its finish SLOT carries the finish row's
    // clearcoat, the metal's physical-F0 lift (THE ONE RULE, Core's MetalLift through FinishSlot.LiftedToward, FL: the
    // material's own f0 as the value and the hue it moves toward; a non-metal finish's metallic 0 cancelling it in the
    // shader) and the tier terms the shipped modifier stack resolves for
    // a field-swatch component at BoardTier (glimmer.strength, glimmer.sparkleDensity, wear.edge, variation.amount: F5's
    // tier.finish rows through Stack.Resolve, never typed here). The surface family is the material's own (its `mat`
    // class), mail's for the mail family row. NOT drawn, and said on the sheet: an INK field pattern (the board measures a
    // finish row, not a pattern), the tarnish (its colour per material is F7's palette row), the film (no element on the
    // board). WHY T4: the washout PROPOSAL 3.8 measured is the polished end, and "the T4 guard" is the row's own shape.
    //
    // THE SHEEN TUNING. The stylized reflection clamp (F4's refl_clamp) is the palette's groundReflection clamp row, which
    // PeopleShaders.Configure reads (FL, request F6-1). The board draws what the game draws (that row,
    // PeopleShaders.PaletteReflectionClamp) unless FINISH_BOARD_CLAMP="x,y,z,w" names a candidate, which it then sets
    // through PeopleShaders.SetReflectionClamp for the whole run and prints - the sweep instrument whose chosen value goes
    // into the palette row, never a value this file holds - and restores the row after.
    //
    // THE STEEL SWORD (FL's evidence: "one T4 steel sword picture"): after the sheets, the same T4 sword the guard cell is
    // cut from, whole, drawn as one cell of the board (steel under the polished row, the board's own slot and terms) and
    // framed to the full capture, one picture per hour drawn (sword_<hour>_steel_polished.png). It is the board's
    // instrument, not the game's held composition: the held LookFinish is W11's (request H5-2), so every vertex of it is
    // steel here, as every vertex of a cell is its material.

    private const int BoardTier = 4;
    private const int BoardCellPx = 128;
    private const float BoardFill = 0.86f;          // a shape's extent as a share of its cell
    private const float BoardPitch = -22f;          // degrees: the close view's elevation (FinishGrid's)
    private const float BoardSphereR = 0.1f;
    private const float BoardPlateHalf = 0.12f;
    private const float BoardPlateT = 0.016f;
    private const float BoardChamfer = 0.012f;
    private const float BoardEdgeCell = 0.0163f;        // the edge clamp's cell (SynthCylinder's)

    private sealed record BoardShape(string Name, PeopleArrays Arrays, bool Held, float Extent, Basis Basis, Vector3 Offset, Aabb Crop);

    private sealed record BoardTerms(float Glimmer, float Sparkle, float EdgeWear, float Variation, string Source);

    // THE LIFT SHARE (the owner's 4(a) of 2026-11-20, review2 N-S2-6: "the rough metal should appear less bright than
    // polished ... most of the time"). A finish row has no term for how much of the material's physical-F0 lift it takes
    // (material-palette.json finishes read only raw, polished and clearcoat; request F6-3), and a rough row's metal alone
    // cannot darken it below polished (the board's R1 run: a rougher lobe spreads the sun wider). FINISH_BOARD_LIFT=
    // "finish:share,..." multiplies the lift of that finish row's cells for the run and prints it - the same sweep
    // instrument as FINISH_BOARD_CLAMP, whose measured values the request carries; absent, every row takes the full lift
    // (the shipped composition). Set by FinishBoardStage before any cell is drawn.
    private Dictionary<string, float> _boardLiftShare = new(StringComparer.Ordinal);

    private async Task<IReadOnlyList<string>> FinishBoardStage()
    {
        var dir = Path.Combine(_shotDir, "finish-board");
        Directory.CreateDirectory(dir);
        var r = new DetailRecord();
        r.Json["set"] = "finish-board";
        var details = _ctx?.Details;
        if (!PeopleShaders.DetailSupported || !PeopleShaders.DetailAvailable || details is null || _ctx is null)
        {
            r.Errors.Add($"[finish-board] needs a windowed Forward+ run, the detail path and the loaded library ({PeopleShaders.DetailFailure ?? "library not loaded"})");
            return r.Errors;
        }
        PeopleShaders.ConfigureDetails(details);
        var finishes = FinishRow.Ids(_palette, details);
        // Every palette material but the MISS swatch ("unknown" is what a missing material draws, not a material).
        var materials = _palette.Materials.Keys.Where(k => k != "unknown").OrderBy(k => k, StringComparer.Ordinal).ToList();
        var terms = BoardTierTerms(r);
        var clampEnv = System.Environment.GetEnvironmentVariable("FINISH_BOARD_CLAMP");
        var clamp = PeopleShaders.PaletteReflectionClamp;
        if (!string.IsNullOrEmpty(clampEnv))
        {
            var p = clampEnv.Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (p.Length != 4) { r.Errors.Add($"[finish-board] FINISH_BOARD_CLAMP='{clampEnv}' is not four numbers x,y,z,w"); return r.Errors; }
            clamp = new Vector4(p[0], p[1], p[2], p[3]);
        }
        PeopleShaders.SetReflectionClamp(clamp);
        var liftEnv = System.Environment.GetEnvironmentVariable("FINISH_BOARD_LIFT");
        _boardLiftShare = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var part in (liftEnv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split(':');
            if (kv.Length != 2 || !finishes.Contains(kv[0])
                || !float.TryParse(kv[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var share)
                || share < 0f)
            {
                r.Errors.Add($"[finish-board] FINISH_BOARD_LIFT part '{part}' is not finish:share with a board finish id and a share >= 0");
                return r.Errors;
            }
            _boardLiftShare[kv[0]] = share;
        }
        // FINISH_BOARD_HOURS="noon,night" draws only those of the five light states (a candidate's quick sweep: G2 reads noon,
        // G3 night); the gates of an hour not drawn are not run, and the sheet says which hours were drawn.
        var hoursEnv = System.Environment.GetEnvironmentVariable("FINISH_BOARD_HOURS");
        var hours = string.IsNullOrEmpty(hoursEnv) ? GearTimes : GearTimes.Where(t => hoursEnv.Split(',').Contains(t.Name)).ToArray();
        if (hours.Length == 0) { r.Errors.Add($"[finish-board] FINISH_BOARD_HOURS='{hoursEnv}' names none of {string.Join(" ", GearTimes.Select(t => t.Name))}"); return r.Errors; }
        r.Line($"finishes ({finishes.Count}, rows): {string.Join(" ", finishes)}");
        r.Line($"materials ({materials.Count}, columns): {string.Join(" ", materials)}");
        r.Line($"tier T{BoardTier}; tier terms from {terms.Source}: glimmer {terms.Glimmer:0.###}, sparkle density {terms.Sparkle:0.###}, edge wear {terms.EdgeWear:0.###}, variation {terms.Variation:0.###}");
        r.Line($"reflection clamp {(string.IsNullOrEmpty(clampEnv) ? "the palette's groundReflection row (what the game draws)" : "FINISH_BOARD_CLAMP")}: x {clamp.X:0.###} y {clamp.Y:0.###} z {clamp.Z:0.###} w {clamp.W:0.###}");
        r.Line($"lift share FINISH_BOARD_LIFT: {(_boardLiftShare.Count == 0 ? "none (every row takes the material's full lift: the shipped composition)" : string.Join(" ", _boardLiftShare.Select(kv => $"{kv.Key} {kv.Value:0.###}")))}");
        r.Line("not drawn on the board: INK field patterns, tarnish (F7's per-material colour), film (no element)");
        var g = _palette.GroundReflection;
        r.Line($"groundReflection: strength {g.Strength}, horizonSoft {g.HorizonSoft}, roughWiden {g.RoughWiden}, saturation {g.Saturation}; edge sheen {g.EdgeSheen}, power {g.EdgeSheenPower}, floor {g.EdgeSheenFloor}");

        var shapes = new List<BoardShape> { SphereShape(), PlateShape() };
        var guard = GuardShape(r, details);
        if (guard is not null) shapes.Add(guard);
        r.Json["cellPx"] = BoardCellPx;
        r.Json["tier"] = BoardTier;
        r.Json["matteFinish"] = "matte";
        r.Json["clamp"] = new JsonArray(clamp.X, clamp.Y, clamp.Z, clamp.W);
        r.Json["liftShare"] = new JsonObject(_boardLiftShare.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
        r.Json["terms"] = new JsonObject { ["glimmer"] = terms.Glimmer, ["sparkle"] = terms.Sparkle, ["edgeWear"] = terms.EdgeWear, ["variation"] = terms.Variation, ["source"] = terms.Source };
        r.Json["shapes"] = new JsonArray(shapes.Select(s => (JsonNode)s.Name).ToArray());
        r.Json["hours"] = new JsonArray(hours.Select(t => (JsonNode)t.Name).ToArray());
        r.Json["materials"] = new JsonArray(materials.Select(m => (JsonNode)new JsonObject { ["id"] = m, ["hex"] = _palette.Materials[m].Hex, ["mat"] = _palette.Materials[m].Mat, ["f0"] = _palette.Materials[m].F0 }).ToArray());
        r.Json["finishes"] = new JsonArray(finishes.Select(f =>
        {
            var (fr, fs, fm, fc) = FinishRow.ForNamed(f, BoardTier, _palette, details);
            return (JsonNode)new JsonObject
            {
                ["id"] = f, ["rough"] = fr, ["spec"] = fs, ["metal"] = fm, ["clearcoat"] = fc,
                ["class"] = details.Finish.ContainsKey(f) ? f : details.FinishByFamily.ContainsKey(f) ? "metal" : _palette.Finishes[f].Raw.Metal > 0 ? "metal" : "named",
                ["family"] = details.FinishByFamily.ContainsKey(f) ? f : "",
            };
        }).ToArray());

        _cam.Fov = VerticalFov(EyeFovH);
        _ground.Visible = true;
        PeopleShaders.SetMarkLight(1f);
        try
        {
            foreach (var shape in shapes)
            {
                var (cam, centre) = BoardCamera(shape);
                await BoardMask(shape, cam, centre, dir);
                foreach (var (hour, frac) in hours)
                {
                    _day?.SetFraction(frac);
                    await Frames(3);
                    var sheet = Image.CreateEmpty(BoardCellPx * materials.Count, BoardCellPx * finishes.Count, false, Image.Format.Rgba8);
                    for (var fi = 0; fi < finishes.Count; fi++)
                        for (var mi = 0; mi < materials.Count; mi++)
                        {
                            var node = BoardCell(shape, finishes[fi], materials[mi], details, terms, out _);
                            _cam.GlobalTransform = cam;
                            var img = await Shot(null);
                            img.Convert(Image.Format.Rgba8);
                            sheet.BlitRect(img, BoardCrop(centre), new Vector2I(mi * BoardCellPx, fi * BoardCellPx));
                            node.QueueFree();
                        }
                    sheet.SavePng(Path.Combine(dir, $"board_{hour}_{shape.Name}.png"));
                    r.Line($"board_{hour}_{shape.Name}.png: {finishes.Count} x {materials.Count} cells");
                    await Frames(1);
                }
            }
            if (guard is not null && materials.Contains("steel") && finishes.Contains("polished"))
            {
                var sword = SwordShape(guard);
                var (cam, _) = BoardCamera(sword, BoardFill * Px);
                foreach (var (hour, frac) in hours)
                {
                    _day?.SetFraction(frac);
                    await Frames(3);
                    var node = BoardCell(sword, "polished", "steel", details, terms, out _);
                    _cam.GlobalTransform = cam;
                    var img = await Shot(null);
                    img.Convert(Image.Format.Rgba8);
                    img.SavePng(Path.Combine(dir, $"sword_{hour}_steel_polished.png"));
                    r.Line($"sword_{hour}_steel_polished.png: the whole T{BoardTier} sword the guard is cut from, steel under the polished row (the board's instrument, not the game's held composition)");
                    node.QueueFree();
                    await Frames(1);
                }
            }
        }
        finally
        {
            _day?.SetFraction(NoonFraction);
            PeopleShaders.SetReflectionClamp(PeopleShaders.PaletteReflectionClamp);
        }
        r.Json["lines"] = new JsonArray(r.Lines.Select(x => (JsonNode?)x).ToArray());
        r.Json["errors"] = new JsonArray(r.Errors.Select(x => (JsonNode?)x).ToArray());
        File.WriteAllText(Path.Combine(dir, "metrics.json"), r.Json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(dir, "sheet.md"), "# finish board (F6)\n\n" + string.Join("\n", r.Lines.Select(l => "- " + l))
                                                         + "\n\nGates: `python tools/people_sheet_finish.py measure <this dir>`.\n\n## errors\n\n"
                                                         + (r.Errors.Count == 0 ? "none\n" : string.Join("\n", r.Errors.Select(e => "- " + e)) + "\n"));
        return r.Errors;
    }

    /// <summary>The tier terms a T<see cref="BoardTier"/> field surface takes from the SHIPPED modifier stack: a one-component
    /// template (a field swatch, the role every plate and blade body bakes from) resolved by Stack.Resolve in the held
    /// domain, so F5's tier.finish rows decide every number. No catalog, or a resolve with errors: every term 0 and the
    /// reason on the sheet (the board then shows the finish rows alone, never invented terms).</summary>
    private BoardTerms BoardTierTerms(DetailRecord r)
    {
        var mods = _ctx?.Mods;
        if (mods is null) { r.Errors.Add("[finish-board] no modifier catalog loaded: the tier terms are 0"); return new BoardTerms(0, 0, 0, 0, "nothing (no catalog)"); }
        var steel = Color.FromHtml(_palette.Materials["steel"].Hex);
        var template = new Game1.Core.Looks.Modifiers.TemplateDecl
        {
            Id = "finish.board",
            Components = new[]
            {
                new Game1.Core.Looks.Modifiers.ComponentDecl
                {
                    Name = "board", Swatch = "field", SwatchClass = "neutral",
                    Colour = new Game1.Core.Looks.Modifiers.SwatchDecl(steel.R, steel.G, steel.B, true, false, new[] { "material", "element", "word", "role", "seed" }),
                },
            },
        };
        var (set, errors) = Game1.Core.Looks.Modifiers.ComponentSet.Build("finish.board", null,
            new Dictionary<string, Game1.Core.Looks.Modifiers.TemplateDecl>(StringComparer.Ordinal) { ["finish.board"] = template }, mods);
        if (errors.Count > 0)
        {
            r.Errors.Add("[finish-board] the board's stack template: " + string.Join("; ", errors));
            return new BoardTerms(0, 0, 0, 0, "nothing (template errors)");
        }
        var res = Game1.Core.Looks.Modifiers.Stack.Resolve(new Game1.Core.Looks.Modifiers.EntityFacts
        {
            Domain = "held", Tier = BoardTier, Weight = "medium", SeedKey = "finish.board",
        }, set, mods);
        var c = res["board"];
        float V(string p) => c is not null && c.Values.TryGetValue(p, out var v) ? (float)v : 0f;
        foreach (var miss in res.Misses) r.Line($"stack miss: {miss}");
        return new BoardTerms(V("glimmer.strength"), Math.Clamp(V("glimmer.sparkleDensity"), 0f, 1f), V("wear.edge"),
                              Math.Max(V("variation.amount"), 0f), $"the shipped stack (held domain, T{BoardTier}, a field swatch)");
    }

    /// <summary>One cell: the shape's arrays re-baked with the material's albedo and the finish row's per-vertex numbers,
    /// uploaded through the game's own people uploads and drawn by the real detail variant with the cell's LookFinish.</summary>
    private Node3D BoardCell(BoardShape s, string finish, string material, GearDetailsConfig details, BoardTerms terms, out ShaderMaterial inst)
    {
        var (fr, fs, fm, fc) = FinishRow.ForNamed(finish, BoardTier, _palette, details);
        var swatch = _palette.Materials[material];
        var albedo = Color.FromHtml(swatch.Hex);
        var family = details.FinishByFamily.ContainsKey(finish) ? finish : swatch.Mat switch
        {
            "metal" => "metal", "vinyl" => "leather", "gloss" => "horn", "crystal" => "crystal", _ => "cloth",
        };
        var g = SurfaceChart.PackSubClassTier(SurfaceChart.SubClassOf(family), BoardTier);
        var core = s.Arrays.Core;
        byte B(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        for (var i = 0; i < core.Positions.Length; i++)
        {
            core.Colors[i] = new Color(albedo.R, albedo.G, albedo.B, 1f);
            core.Custom0[4 * i + 1] = B(fr);
            core.Custom0[4 * i + 2] = B(fs);
            core.Custom1[4 * i + 3] = B(fm);
            if (s.Arrays.Custom3.Length >= 4 * (i + 1)) s.Arrays.Custom3[4 * i + 1] = g;
        }
        // The physical-F0 lift by THE ONE RULE (FinishSlot.LiftedToward, Core's MetalLift; FL): the material's own reflectance
        // as the value and the hue the lift moves toward; a material with no f0 (a non-metal) lifts nothing, and the shader
        // weights the lift by metallic, so lacquer on steel lifts nothing. The sweep's lift share scales the amount only.
        var slot = new FinishSlot
        {
            Clearcoat = fc, Glimmer = terms.Glimmer, EdgeWear = terms.EdgeWear, Variation = terms.Variation,
            Roughness = fr, Specular = fs, Metallic = fm,
        }.LiftedToward(swatch.Hex, swatch.F0);
        if (_boardLiftShare.TryGetValue(finish, out var liftShare)) slot = slot with { MetalLift = slot.MetalLift * liftShare };
        var look = PeopleShaders.DefaultLookFinish with
        {
            Slots = new[] { FinishSlot.Identity, slot },
            FamilySlots = Enumerable.Repeat(1, LookFinish.Families).ToArray(),
            Tiers = new[] { new TierTerms(), new TierTerms(), new TierTerms(), new TierTerms(Sparkle: terms.Sparkle) },
        };
        var mesh = s.Held ? PeopleAssets.ToHeldDetailMesh(s.Arrays) : PeopleAssets.ToDetailLookMesh(s.Arrays);
        inst = (s.Held
                   ? PeopleShaders.HeldDetailInstance(Array.Empty<float>(), -1, new Vector4(-1f, 0f, 0f, 0f), brightInk: true, finish: look)
                   : PeopleShaders.DetailInstance(Array.Empty<float>(), false, brightInk: true, wornUnitTiles: 1f, finish: look))
               ?? throw new InvalidOperationException("the detail path turned off mid-run: " + PeopleShaders.DetailFailure);
        var root = new Node3D { Name = "board_cell" };
        _stage.AddChild(root);
        var mi = new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        if (s.Held)
        {
            root.AddChild(mi);
        }
        else
        {
            // A people detail mesh carries bone arrays, so Godot draws it only through a skeleton (SpawnSynth's rule).
            var sk = new Skeleton3D();
            root.AddChild(sk);
            sk.AddBone("root");
            var skin = new Skin();
            skin.AddBind(0, Transform3D.Identity);
            mi.Skin = skin;
            sk.AddChild(mi);
            mi.Skeleton = new NodePath("..");
        }
        mi.SetSurfaceOverrideMaterial(0, inst);
        root.Transform = new Transform3D(s.Basis, s.Offset);
        return root;
    }

    /// <summary>The camera for a shape: <see cref="BoardPitch"/> above, at the distance that makes its extent
    /// <paramref name="extentPx"/> pixels (default <see cref="BoardFill"/> of a cell), aimed at the crop's centre (the stage
    /// origin, where every shape is placed).</summary>
    private (Transform3D Cam, Vector2I Centre) BoardCamera(BoardShape s, float extentPx = BoardFill * BoardCellPx)
    {
        var tan = MathF.Tan(Mathf.DegToRad(VerticalFov(EyeFovH)) * 0.5f);
        var d = s.Extent * Px / (extentPx * 2f * tan);
        var target = Vector3.Zero + new Vector3(0f, CylMidY, 0f);
        var p = Mathf.DegToRad(BoardPitch);
        _cam.Fov = VerticalFov(EyeFovH);
        _cam.Position = target + new Vector3(0f, -MathF.Sin(p), MathF.Cos(p)) * d;
        _cam.LookAt(target, Vector3.Up);
        var c = _cam.UnprojectPosition(target);
        return (_cam.GlobalTransform, new Vector2I((int)MathF.Round(c.X), (int)MathF.Round(c.Y)));
    }

    private static Rect2I BoardCrop(Vector2I centre)
        => new(Math.Clamp(centre.X - BoardCellPx / 2, 0, Px - BoardCellPx), Math.Clamp(centre.Y - BoardCellPx / 2, 0, Px - BoardCellPx), BoardCellPx, BoardCellPx);

    /// <summary>The shape's mask (mask_&lt;shape&gt;.png, one cell): one pass with the mask material, as the gear sheet's
    /// CylinderPixels does; the guard's mask keeps only the guard's projected box (the blade and grip are not its cell).</summary>
    private async Task BoardMask(BoardShape s, Transform3D cam, Vector2I centre, string dir)
    {
        var node = BoardCell(s, "matte", "cloth", _ctx!.Details!, new BoardTerms(0, 0, 0, 0, ""), out _);
        var mi = node.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().First();
        SetMaskMode(true, null);
        mi.MaterialOverride = BodyShaders.Mask;
        _cam.GlobalTransform = cam;
        await Frames(2);
        var img = await Shot(null);
        SetMaskMode(false, null);
        img.Convert(Image.Format.Rgba8);
        var crop = BoardCrop(centre);
        var cell = img.GetRegion(crop);
        if (s.Crop.Size != Vector3.Zero)
        {
            // Only the guard's own box: its eight corners projected, everything outside them cleared.
            var corners = Enumerable.Range(0, 8).Select(k => s.Crop.GetEndpoint(k)).Select(v => _cam.UnprojectPosition(new Transform3D(s.Basis, s.Offset) * v)).ToArray();
            var x0 = corners.Min(v => v.X) - crop.Position.X; var x1 = corners.Max(v => v.X) - crop.Position.X;
            var y0 = corners.Min(v => v.Y) - crop.Position.Y; var y1 = corners.Max(v => v.Y) - crop.Position.Y;
            for (var y = 0; y < BoardCellPx; y++)
                for (var x = 0; x < BoardCellPx; x++)
                    if (x < x0 || x > x1 || y < y0 || y > y1) cell.SetPixel(x, y, Colors.Black);
        }
        cell.SavePng(Path.Combine(dir, $"mask_{s.Name}.png"));
        node.QueueFree();
        await Frames(2);
    }

    /// <summary>A UV sphere of radius <see cref="BoardSphereR"/> centred at chest height: no declared edge (+4 cells).</summary>
    private static BoardShape SphereShape()
    {
        const int rings = 48, segs = 96;
        var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector3>();
        for (var ri = 0; ri <= rings; ri++)
            for (var ci = 0; ci <= segs; ci++)
            {
                var ph = MathF.PI * ri / rings;
                var th = MathF.Tau * ci / segs;
                var n = new Vector3(MathF.Sin(ph) * MathF.Cos(th), MathF.Cos(ph), MathF.Sin(ph) * MathF.Sin(th));
                pos.Add(n * BoardSphereR); nrm.Add(n);
                uv.Add(new Vector3(th * BoardSphereR, ph * BoardSphereR, SurfaceChart.EdgeClampCells * BoardEdgeCell));
            }
        var idx = new List<int>();
        for (var ri = 0; ri < rings; ri++)
            for (var ci = 0; ci < segs; ci++)
            {
                int a0 = ri * (segs + 1) + ci, a1 = a0 + 1, b0 = a0 + segs + 1, b1 = b0 + 1;
                idx.AddRange(new[] { a0, a1, b0, a1, b1, b0 });
            }
        return new BoardShape("sphere", BoardArrays(pos, nrm, uv, idx), false, 2f * BoardSphereR, Basis.Identity, new Vector3(0f, CylMidY, 0f), default);
    }

    /// <summary>A square plate facing the camera (+Z) with a 45-degree chamfer round its front face: the chamfer's outer
    /// line is the declared edge (signed distance 0 there, positive inward), so the edge terms (wear, the glimmer line,
    /// the tier's edge highlight) have the edge they are drawn on. Flat-shaded: each face its own vertices.</summary>
    private static BoardShape PlateShape()
    {
        var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector3>(); var idx = new List<int>();
        const float h = BoardPlateHalf, c = BoardChamfer, zf = 0.5f * BoardPlateT;
        var clampZ = SurfaceChart.EdgeClampCells * BoardEdgeCell;
        float EdgeDist(float x, float y) => Math.Clamp(h - MathF.Max(MathF.Abs(x), MathF.Abs(y)), -clampZ, clampZ);
        void Quad(Vector3 p00, Vector3 p10, Vector3 p01, Vector3 p11, Vector3 n, int sub)
        {
            var b = pos.Count;
            for (var j = 0; j <= sub; j++)
                for (var i = 0; i <= sub; i++)
                {
                    float s = (float)i / sub, t = (float)j / sub;
                    var p = (p00 * (1 - s) + p10 * s) * (1 - t) + (p01 * (1 - s) + p11 * s) * t;
                    pos.Add(p); nrm.Add(n);
                    uv.Add(new Vector3(p.X, p.Y, EdgeDist(p.X, p.Y)));
                }
            for (var j = 0; j < sub; j++)
                for (var i = 0; i < sub; i++)
                {
                    int a0 = b + j * (sub + 1) + i, a1 = a0 + 1, b0 = a0 + sub + 1, b1 = b0 + 1;
                    // CCW seen from the face's outside (n), the mesher's winding (SynthCylinder's note).
                    var cr = (pos[a1] - pos[a0]).Cross(pos[b0] - pos[a0]);
                    if (cr.Dot(n) >= 0) idx.AddRange(new[] { a0, a1, b0, a1, b1, b0 });
                    else idx.AddRange(new[] { a0, b0, a1, a1, b0, b1 });
                }
        }
        var i0 = h - c;
        // The front face, finely divided so the highlight and the edge distance are smooth across it.
        Quad(new(-i0, -i0, zf), new(i0, -i0, zf), new(-i0, i0, zf), new(i0, i0, zf), Vector3.Back, 48);
        // The four chamfers (45 degrees), then the four sides and the back.
        var s2 = MathF.Sqrt(0.5f);
        Quad(new(-i0, i0, zf), new(i0, i0, zf), new(-h, h, zf - c), new(h, h, zf - c), new Vector3(0, s2, s2), 24);
        Quad(new(-h, -h, zf - c), new(h, -h, zf - c), new(-i0, -i0, zf), new(i0, -i0, zf), new Vector3(0, -s2, s2), 24);
        Quad(new(i0, -i0, zf), new(h, -h, zf - c), new(i0, i0, zf), new(h, h, zf - c), new Vector3(s2, 0, s2), 24);
        Quad(new(-h, -h, zf - c), new(-i0, -i0, zf), new(-h, h, zf - c), new(-i0, i0, zf), new Vector3(-s2, 0, s2), 24);
        Quad(new(-h, h, zf - c), new(h, h, zf - c), new(-h, h, -zf), new(h, h, -zf), Vector3.Up, 4);
        Quad(new(-h, -h, -zf), new(h, -h, -zf), new(-h, -h, zf - c), new(h, -h, zf - c), Vector3.Down, 4);
        Quad(new(h, -h, zf - c), new(h, -h, -zf), new(h, h, zf - c), new(h, h, -zf), Vector3.Right, 4);
        Quad(new(-h, -h, -zf), new(-h, -h, zf - c), new(-h, h, -zf), new(-h, h, zf - c), Vector3.Left, 4);
        Quad(new(h, -h, -zf), new(-h, -h, -zf), new(h, h, -zf), new(-h, h, -zf), Vector3.Forward, 4);
        return new BoardShape("plate", BoardArrays(pos, nrm, uv, idx), false, 2f * h, Basis.Identity, new Vector3(0f, CylMidY, 0f), default);
    }

    /// <summary>The T4 guard: the slice's default class (sword_1h) composed at T4 from its class row and the slice's steel
    /// key, meshed by HeldBuilder at LOD0 - the game's own held path - and turned so its length runs up and its flat faces
    /// the camera; the guard is the part of the item wider than 60% of its widest span (a guard's quillons outreach the
    /// blade), and its box is the cell's crop and mask. Null (with an error) when the held builder cannot compose it.</summary>
    private BoardShape? GuardShape(DetailRecord r, GearDetailsConfig details)
    {
        try
        {
            var w = _ctx!.Weapons;
            var parts = w.Parts!;
            var row = parts.ClassOf(SliceDefaultClass)!;
            var file = parts.FileOf(row.Chassis)!;
            var form = file.Forms.First(f => f.Class == SliceDefaultClass && !f.Latent);
            var key = new HeldKey(SliceDefaultClass, form.Id, HeldGrammar.GripSpanOf("default", row.Hands), BoardTier, "", "", SliceSteel, 0, false);
            var spec = ComposeSpec(key, w, _ctx);
            var arrays = HeldBuilder.Build(spec, w, details, _cfg, _par).Lod0;
            var p = arrays.Core.Positions;
            var maxZ = p.Max(v => MathF.Abs(v.Z));
            var guard = p.Where(v => MathF.Abs(v.Z) > 0.6f * maxZ).ToArray();
            var lo = new Vector3(guard.Min(v => v.X), guard.Min(v => v.Y), guard.Min(v => v.Z));
            var hi = new Vector3(guard.Max(v => v.X), guard.Max(v => v.Y), guard.Max(v => v.Z));
            var box = new Aabb(lo, hi - lo);
            // Item +X (its length) up, item +Y (the flat's normal) toward the camera, item +Z (the guard's span) across.
            var basis = new Basis(new Vector3(0, 1, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 0));
            var offset = new Vector3(0f, CylMidY, 0f) - basis * box.GetCenter();
            r.Line($"guard: {SliceDefaultClass} form {form.Id} at T{BoardTier} ({SliceSteel} key), {p.Length} LOD0 vertices; guard box {box.Size.X:0.000} x {box.Size.Y:0.000} x {box.Size.Z:0.000} tiles ({guard.Length} vertices past 60% of the widest span {maxZ:0.000})");
            return new BoardShape("guard", arrays, true, MathF.Max(box.Size.X, box.Size.Z), basis, offset, box);
        }
        catch (Exception e) when (e is InvalidOperationException or NotImplementedException or KeyNotFoundException or NullReferenceException)
        {
            r.Errors.Add($"[finish-board] the T4 guard could not be composed: {e.Message}");
            return null;
        }
    }

    /// <summary>FL: the whole item the guard cell is cut from (the same LOD0 arrays and basis), centred on its own box and
    /// framed by its longest side, with no crop: the board's T4 steel sword picture.</summary>
    private static BoardShape SwordShape(BoardShape guard)
    {
        var p = guard.Arrays.Core.Positions;
        var lo = new Vector3(p.Min(v => v.X), p.Min(v => v.Y), p.Min(v => v.Z));
        var hi = new Vector3(p.Max(v => v.X), p.Max(v => v.Y), p.Max(v => v.Z));
        var box = new Aabb(lo, hi - lo);
        var offset = new Vector3(0f, CylMidY, 0f) - guard.Basis * box.GetCenter();
        return new BoardShape("sword", guard.Arrays, true, MathF.Max(box.Size.X, box.Size.Z), guard.Basis, offset, default);
    }

    /// <summary>The board's carrier for a synthetic shape: every channel as SynthCylinder writes it (spec 5.12.4), at
    /// level "h" (float charts); <paramref name="uvz"/> is (u, v, signed edge distance) per vertex. The colour and the
    /// finish bytes are written per cell (BoardCell).</summary>
    private static PeopleArrays BoardArrays(List<Vector3> pos, List<Vector3> nrm, List<Vector3> uvz, List<int> idx)
    {
        var n = pos.Count;
        var core = new BodyArrays
        {
            Positions = pos.ToArray(), Normals = nrm.ToArray(), Colors = new Color[n], Custom0 = new byte[4 * n], Custom1 = new byte[4 * n],
            Bones = new int[4 * n], Weights = new float[4 * n], Version = BodyMesher.LayoutVersion, Stats = default!, Rest = default!,
        };
        var c2 = new float[4 * n];
        var c3 = new byte[4 * n];
        var tan = new float[4 * n];
        for (var i = 0; i < n; i++)
        {
            core.Weights[4 * i] = 1f;
            c2[4 * i] = uvz[i].X; c2[4 * i + 1] = uvz[i].Y; c2[4 * i + 2] = uvz[i].Z; c2[4 * i + 3] = InkRegions.NoRegionFloat;
            c3[4 * i] = InkRegions.NoRegionByte;
            c3[4 * i + 2] = SurfaceChart.FlatConvexity;
            c3[4 * i + 3] = 255;
            // The tangent along the chart's v, kept off the normal (a pole or a face whose normal is +-Y takes +X).
            var t = Math.Abs(nrm[i].Y) > 0.99f ? Vector3.Right : (Vector3.Up - nrm[i] * nrm[i].Y).Normalized();
            tan[4 * i] = t.X; tan[4 * i + 1] = t.Y; tan[4 * i + 2] = t.Z; tan[4 * i + 3] = 1f;
        }
        core.IndicesCcw = idx.ToArray();
        var c2Bytes = new byte[c2.Length * 4];
        Buffer.BlockCopy(c2, 0, c2Bytes, 0, c2Bytes.Length);
        return new PeopleArrays { Core = core, Level = "h", Custom2 = c2Bytes, Custom3 = c3, Tangent = tan, Uv = new float[2 * n], Uv2 = new float[2 * n] };
    }
}
