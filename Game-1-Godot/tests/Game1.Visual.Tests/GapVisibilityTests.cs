using System.Reflection;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T46, the lower strata show through the gaps (spec 3.8.6, 3.8.7, 11.4.1; D114, D115, D117; AR2b), its FIXTURE halves:
/// a layered occluder with a DECLARED GAP (a cut: the subtract a cut shell's fan or a stopped-short patch is) removes the
/// inner triangles under it and keeps the ones in its gap, at LOD0 (the kappa-cell rule) and at LOD-H (the exact rule);
/// with the gap closed the same triangles go, and with the occluder made a kind that never masks nothing goes. Its
/// INTEGRATION half (the toy heavy: the hauberk in the armhole, the elbow pit and below the fauld, at LOD-H and LOD0)
/// carries Armor=Gate and runs at SC-AR2 on AR2a's real forms.
///
/// THE OWNER'S WORDS this gates: mail is "a layer, not a modifier ... underneath and visible through gaps of armor". The
/// assembly is where that is won or lost: a mask cut blindly by the plate's bounds would delete the hauberk in the
/// armhole as surely as a missing hauberk; the mask must read the gap the outfit declared.
/// </summary>
public class GapVisibilityTests
{
    private readonly ITestOutputHelper _out;

    public GapVisibilityTests(ITestOutputHelper output) => _out = output;

    private static readonly Lazy<IReadOnlyList<LookPiece>> HeavyChest = new(() => LayeredLooks.Finished(LayeredLooks.Catalog(), ("chestplate", "heavy", 3)));

    private static LookPiece Cuirass => HeavyChest.Value.Single(p => p.Source?.Instance.AssetId == "rigid.cuirass");

    /// <summary>
    /// The fixture gap: a slot through the plate's right side at mid-chest, as wide as an armhole's (0.08 plan across,
    /// about four LOD0 cells: a G1 gap is at least two, spec 3.8.6) and reaching from inside the body to outside the plate,
    /// so the plate's field is positive over the whole slot (a sector cut from the axis outward, as a fan cuts).
    /// </summary>
    private static (Vector3 Centre, Vector3 Half) SideSlot(BodyRecipe plate, BodyArrays lod0)
    {
        var unit = plate.Unit;
        var pos = lod0.Positions;
        var minY = pos.Min(p => p.Y);
        var maxY = pos.Max(p => p.Y);
        var y = minY + 0.55f * (maxY - minY);
        var band = pos.Where(p => Math.Abs(p.Y - y) < 0.05f * (maxY - minY)).ToArray();
        var side = band.OrderByDescending(p => p.X).First();
        var centre = new Vector3(side.X, y, band.Average(p => p.Z)) / unit;
        return (centre, new Vector3(0.09f, 0.05f, 0.04f));
    }

    /// <summary>Whether a point (tiles) lies in the slot shrunk by <paramref name="marginPlan"/> laterally: deep in the
    /// gap, away from its walls.</summary>
    private static bool InGap(Vector3 pTiles, float unit, (Vector3 Centre, Vector3 Half) slot, float marginPlan)
    {
        var d = pTiles / unit - slot.Centre;
        return Math.Abs(d.X) < slot.Half.X && Math.Abs(d.Y) < slot.Half.Y - marginPlan && Math.Abs(d.Z) < slot.Half.Z - marginPlan;
    }

    private static (int Under, int UnderRemoved, int Gap, int GapRemoved) Census(LookAssembler asm, PieceMesh plate, BaseMesh bm, int li,
                                                                                  (Vector3, Vector3) slot, float marginPlan)
    {
        var mask = asm.MaskAt(plate, bm, li);
        var a = bm.LevelArrays(li);
        var tris = a.IndicesCcw.Concat(a.FlameIndicesCcw).ToArray();
        var unit = bm.Recipe.Unit;
        var field = plate.Field;
        int under = 0, underRemoved = 0, gap = 0, gapRemoved = 0;
        var deep = -(plate.LevelEpsilon(li) + 0.004f * unit);
        for (var t = 0; t < tris.Length / 3; t++)
        {
            var vs = new[] { a.Positions[tris[3 * t]], a.Positions[tris[3 * t + 1]], a.Positions[tris[3 * t + 2]] };
            var removed = (mask[t >> 6] & (1UL << (t & 63))) != 0;
            if (vs.All(v => InGap(v, unit, slot, marginPlan)))
            {
                gap++;
                if (removed) gapRemoved++;
            }
            else if (vs.All(v => field(v) < deep))
            {
                under++;
                if (removed) underRemoved++;
            }
        }
        return (under, underRemoved, gap, gapRemoved);
    }

    [Fact]
    public void ACutPlateMasksWhatItCoversAndShowsItsGap()
    {
        var asm = LayeredLooks.Assembler();
        var bm = LayeredLooks.Base(asm, levelH: true, 0);
        var whole = LayeredLooks.StandIn("plate.torso");
        var probe = asm.MeshLoose(new LookPiece("probe", "iron", 1, "TORSO", "body", "", ""), LayeredLooks.StandIn("plate.torso"));
        var slot = SideSlot(whole, probe.Lod(0));
        var plate = asm.MeshLayered(Cuirass, LayeredLooks.Cut(whole, slot.Centre, slot.Half), false, lods: [0]);
        asm.MeshLevel(plate, "h", LayeredLooks.HVariant(LayeredLooks.Cut(LayeredLooks.StandIn("plate.torso"), slot.Centre, slot.Half)));
        foreach (var (level, li) in new[] { ("LOD0", 0), ("LOD-H", 3) })
        {
            // The gap's middle, away from its walls by more than the kappa-cell reach (half a LOD0 cell is 0.011 plan).
            var c = Census(asm, plate, bm, li, slot, 0.02f);
            _out.WriteLine($"{level}: under the plate {c.UnderRemoved}/{c.Under} removed; in the gap {c.GapRemoved}/{c.Gap} removed");
            Assert.True(c.Under > 50 && c.UnderRemoved == c.Under, $"{level}: every inner triangle deep under the cut plate is removed");
            Assert.True(c.Gap >= 4, $"{level}: the fixture gap holds inner triangles ({c.Gap})");
            Assert.Equal(0, c.GapRemoved);
        }
    }

    [Fact]
    public void ClosingTheGapCoversWhatItShowed()
    {
        // Mutation fixture (T46's "plate coverage widened over axilla.*: 0% visible"): the same plate with no cut masks the
        // very triangles the cut one kept.
        var asm = LayeredLooks.Assembler();
        var bm = LayeredLooks.Base(asm, levelH: false, 0);
        var whole = LayeredLooks.StandIn("plate.torso");
        var probe = asm.MeshLoose(new LookPiece("probe", "iron", 1, "TORSO", "body", "", ""), LayeredLooks.StandIn("plate.torso"));
        var slot = SideSlot(whole, probe.Lod(0));
        var closed = asm.MeshLayered(Cuirass, whole, false, lods: [0]);
        var c = Census(asm, closed, bm, 0, slot, 0.02f);
        _out.WriteLine($"closed plate: in the would-be gap {c.GapRemoved}/{c.Gap} removed");
        Assert.True(c.Gap >= 4);
        Assert.Equal(c.Gap, c.GapRemoved);
    }

    [Fact]
    public void MaskingOffLetsTheCoveredStrataThrough()
    {
        // Mutation fixture (T46's "masking off for layered assets: the masked count falls"): the cuirass as a kind that
        // never masks (a hang) removes nothing from the base under it, and the assembly keeps every base triangle.
        var asm = LayeredLooks.Assembler();
        var bm = LayeredLooks.Base(asm, levelH: false, 0);
        var masking = asm.MeshLayered(Cuirass, LayeredLooks.StandIn("plate.torso"), false, lods: [0]);
        var off = asm.MeshLayered(LayeredLooks.WithKind(Cuirass, "hang"), LayeredLooks.StandIn("plate.torso"), false, lods: [0]);
        var lookOn = LayeredLooks.Look([Cuirass]);
        var lookOff = LayeredLooks.Look([LayeredLooks.WithKind(Cuirass, "hang")]);
        var on = asm.Assemble(lookOn, bm, [masking], 0, out _, out var srcOn);
        var offA = asm.Assemble(lookOff, bm, [off], 0, out _, out var srcOff);
        var baseOn = srcOn.Mesh.Count(m => m < 0);
        var baseOff = srcOff.Mesh.Count(m => m < 0);
        _out.WriteLine($"base vertices kept: masking {baseOn}, masking off {baseOff} of {bm.Lod(0).Positions.Length}");
        Assert.True(baseOn < baseOff, "the masked count falls when the layered occluder stops masking");
        Assert.Equal(bm.Lod(0).Positions.Length, baseOff);
        Assert.True(on.Positions.Length < offA.Positions.Length);
    }

    // ---- the integration half (Armor=Gate; SC-AR2 runs it on AR2a's forms) ------------------------------------------

    /// <summary>
    /// T46's integration half on the toy heavy (spec 14.1.4, AR2b row; spec 11, T46), judged by T46's OWN metric: AR2a's
    /// real layered forms (LayeredBench, in LayerBuilderTests.cs: a sibling task's file, merged at SC-AR2, so it is reached
    /// by name and the case fails loudly, naming it, when it is absent), meshed and masked by this assembler at LOD0 and
    /// LOD-H, the chest at step 3. At each declared gap - the right armhole (axilla.R on the torso and armpit.R on the
    /// arm), the right elbow pit (elbow.pit.R, which step 3's hauberk sleeve reaches) and the band below the fauld - the
    /// mail stratum's unmasked triangles cover at least 60% of the gap's region; of 400 rays cast at the gap from eye8
    /// directions at least 90% hit mail first, and at the armhole and the pit that first hit is the hauberk, the asset
    /// the outfit wears; and no mail asset's coverage lies wholly inside the gap (no gap patch stands in for the layer).
    ///
    /// WHY THE SPEC'S METRIC AND NO OTHER: the first version of this case counted mail triangles near a cloud on the
    /// torso's axilla strip. It passed the shipped look on four corner triangles and could not go red on the cut-back
    /// hauberk (it counted the cut piece's own cut walls and triangles buried in the arming coat), so it measured where
    /// mail lay, never what the eye sees through the gap (review of AR2b, blocker 1). A ray census asks the eye's
    /// question: the first surface on the ray.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheHauberkShowsInTheToyHeavysGaps()
    {
        var toy = File.ReadAllText(LayeredLooks.ToyOutfits);
        var verdicts = GapCensus.Run(toy, GapCensus.ChestGaps, "shipped", _out.WriteLine);
        var red = verdicts.Where(v => !v.Passes).Select(v => v.ToString()).ToList();
        Assert.True(red.Count == 0, "T46 on the toy heavy: the lower stratum must show through every declared gap\n" + string.Join("\n", red));
    }

    /// <summary>
    /// T46's mutation fixtures (spec 11, T46: "plate coverage widened over axilla.* (0% visible)"; "the hauberk's coverage
    /// cut back to exclude axilla.* and armpit.* ... the armhole must go red, since no gap patch may stand in"), as data
    /// edits of the toy text, at LOD0 and LOD-H: the armhole with the cuirass closed over it, and with the hauberk cut back
    /// from it, must each be red. A census red on everything would pass those two for nothing, so the same census is first
    /// shown to go GREEN and then RED on one gap through one edit: the elbow pit, which step 3's hauberk sleeve reaches,
    /// shows the hauberk on the toy heavy, and with that sleeve cut back above the elbow it must not. The shipped toy
    /// heavy's own armhole verdict is the case above; whether that armhole opens at rest is a look question (the shoulder
    /// cascade and the cuirass's side close it), never this case's.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheArmholeGoesRedWhenTheCuirassClosesItOrTheHauberkIsCutBack()
    {
        var toy = File.ReadAllText(LayeredLooks.ToyOutfits);
        // Request W4-3 #4, re-based (row W12): S2.LANE-A-fix-1 dropped mail.hauberk's own wear-row cover (the W4-6
        // hem fix, request S2.LANE-A-fix-1 option (a)), so it now inherits gear-layers.json's archetype cover,
        // which already reaches the WHOLE arm (part:arm.*:0.00-0.82). This fixture's step-3 coverAdd, meant to
        // narrow the sleeve to the elbow for this very case, is a strict subset of that wider default and so
        // became a no-op (the mutation below used to cut it to 0.20-0.30 and still read the archetype's 0.82):
        // restated as a full cover REPLACE at step 3, never an add onto a default that has since grown past it,
        // with the same arm reach as before (0.40-0.55) so the step's own range governs the elbow pit again.
        var restated = Edit(toy, "\"coverAdd\": [\"part:arm.*:0.40-0.55\"]",
                                 "\"cover\": [\"part:torso:0.12-1.00\", \"gorget\", \"shoulderCap.*\", \"armpit.*\", \"part:arm.*:0.40-0.55\"]");
        foreach (var v in GapCensus.Run(restated, [GapCensus.ElbowPit], "control (shipped)", _out.WriteLine))
            Assert.True(v.Passes, $"the control must be green, or the reds below prove nothing: {v}");
        var sleeveCut = Edit(restated, "\"part:arm.*:0.40-0.55\"]", "\"part:arm.*:0.20-0.30\"]");
        foreach (var v in GapCensus.Run(sleeveCut, [GapCensus.ElbowPit], "control (the sleeve cut back above the elbow)", _out.WriteLine))
            Assert.False(v.Passes, $"the control's own mutation must turn it red: {v}");

        var closed = Edit(toy, "{ \"asset\": \"rigid.cuirass\" }",
                          "{ \"asset\": \"rigid.cuirass\", \"cover\": [\"chest\", \"belly\", \"waist\", \"back\", \"flank.*\", \"axilla.*\", \"armpit.*\"] }");
        foreach (var v in GapCensus.Run(closed, [GapCensus.Armhole], "closed (the cuirass over axilla.* and armpit.*)", _out.WriteLine))
            Assert.False(v.Passes, $"a cuirass closed over the armhole must turn it red: {v}");
        // As "restated" above: S2.LANE-A-fix-1 dropped mail.hauberk's own explicit cover (the old list this edit
        // used to narrow), so it needs its own override again to be cut back at all; the override reuses the
        // arming coat's own proven region words (line 10 of this fixture) minus axilla.*/armpit.*, plus hauberk's
        // own arm reach, never guessed raw coordinates.
        var cutBack = Edit(toy, "{ \"asset\": \"mail.hauberk\",",
                           "{ \"asset\": \"mail.hauberk\", \"cover\": [\"hips\", \"waist\", \"belly\", \"chest\", \"flank.*\", \"back\", \"shoulderCap.*\", \"upperArm.*\", \"part:arm.*:0.00-0.82\"],");
        foreach (var v in GapCensus.Run(cutBack, [GapCensus.Armhole], "cut back (the hauberk off axilla.* and armpit.*)", _out.WriteLine))
            Assert.False(v.Passes, $"a hauberk cut back from the armhole must turn it red: {v}");
    }

    /// <summary>A data edit of the toy text that must change it: a fixture whose edit silently matched nothing would test
    /// the unedited outfit and pass for the wrong reason.</summary>
    private static string Edit(string text, string from, string to)
    {
        var edited = text.Replace(from, to, StringComparison.Ordinal);
        Assert.False(edited == text, $"the fixture edit found nothing to change: {from}");
        return edited;
    }

    /// <summary>
    /// T46's census (spec 11, T46), restated apart from the builder and the assembler so it is an independent recount of
    /// what the outfit declares and what the eye sees.
    /// <list type="bullet">
    /// <item>A GAP is one or more regions of the region table (gear-layers: part, s span, theta arc), sampled on the base
    ///   body's own surface every 0.01 of s and 2 degrees of theta; "below the fauld" is the band 0.10 plan deep under the
    ///   fauld's lowest point at that level, over the hips and the upper legs. Each sample is judged only when it lies at
    ///   least one cell of the level inside
    ///   its region (LOD0 0.022 plan, LOD-H 0.011: half of spec 3.8.6's two-cell floor), so a cut's own walls at the
    ///   region's edge never count for or against it.</item>
    /// <item>COVERAGE: from each judged sample, a ray out along the body's normal; the sample is covered when the first
    ///   kept mail-stratum triangle on it lies within 0.07 plan (the soft and mail strata's deepest stack, 0.034 + 0.012,
    ///   with room for the plies and the facets) and faces out the way the body does there (so the arm's sleeve across
    ///   the armpit's crevice never covers the torso's axilla). A sample whose ray meets the BARE body again within
    ///   0.09 plan lies in a crevice the strata themselves fill (two stacks of soft and mail, 2 x 0.046, meet in it), so
    ///   it has no surface of its own to judge; it is left out of the share and its count printed. Pass: at least 60% of
    ///   the open samples.</item>
    /// <item>RAYS: eye8 is the eye cameras' place (spec 12: level, 1.55 tiles above the ground, 8 tiles from the figure's
    ///   axis), at every yaw in 2-degree steps. A candidate runs from one eye8 place to one judged sample the sample
    ///   faces, and is kept when the gap can be seen from there at all: on the bare base its first surface is that
    ///   sample (within one cell). A ray is CAST AT THE GAP when, on the dressed figure, its first surface lies at the gap
    ///   (within 0.07 plan of the region): a ray stopped far from it (the cuirass's front in front of the elbow pit, seen
    ///   past the torso) asks nothing of the gap, while a plate over the gap stops the ray AT it and counts. 400 rays at
    ///   the gap, evenly spread through them in sample and yaw order, are judged. A ray hits mail first when that first
    ///   surface is a mail-stratum triangle; the owner's when it is the gap's own asset (the hauberk at the armhole and
    ///   the pit). Pass: at least 90% of the 400 each way.</item>
    /// <item>NO GAP PATCH (T46's clause on the armhole's mail, applied at every gap that names its asset): every mail asset
    ///   a ray met first also keeps a triangle more than 0.10 plan from the gap.</item>
    /// </list>
    /// The arrays are the assembly's, in the bind pose: the arms splayed the kit's bindSplayDeg (45 degrees), wider than
    /// any family's rest splay (the skeleton turns them in at run time), so the armhole is judged at its most open.
    /// A triangle's asset is found by its vertex's exact position in the meshes handed in (the assembly's own source
    /// index numbers the meshes as drawn, and the LOD-H theta-seam split appends copies), the base body where none holds
    /// it. Every ray is independent and the first hit is the least distance with the least triangle index on a tie, so
    /// the census is deterministic at any thread count.
    /// </summary>
    internal static class GapCensus
    {
        /// <summary>One declared gap: its regions (side-resolved region ids), the asset its first hits must belong to
        /// (null: any mail), and an archetype whose span bounds the regions from above (the fauld: below its span).</summary>
        public sealed record Gap(string Name, string[] Regions, string? Owner, string? BelowAsset = null);

        public static readonly Gap Armhole = new("armhole", ["axilla.R", "armpit.R"], "mail.hauberk");
        public static readonly Gap ElbowPit = new("elbow pit", ["elbow.pit.R"], "mail.hauberk");
        public static readonly Gap BelowTheFauld = new("below the fauld", ["hips", "groin.R", "groin.L", "thigh.R", "thigh.L", "thigh.inner.R", "thigh.inner.L"],
                                                       null, "rigid.fauld");
        public static readonly Gap[] ChestGaps = [Armhole, ElbowPit, BelowTheFauld];

        /// <summary>A gap's verdict at one level.</summary>
        public sealed record Verdict(string Case, string Gap, string Level, int Judged, int Open, double Coverage, int Seen, int AtGap,
                                     int Rays, int MailFirst, int OwnerFirst, string? Patch, string FirstHits)
        {
            public const int RayCount = 400;

            public bool Passes => Open > 0 && Rays == RayCount && Coverage >= 0.60 && MailFirst >= 0.90 * Rays && OwnerFirst >= 0.90 * Rays
                                  && Patch is null;

            public override string ToString()
                => string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{Case} | {Gap} {Level}: {(Passes ? "PASS" : "RED")} | coverage {Coverage * 100:F1}% of {Open} open samples ({Judged - Open} of {Judged} shut by the body) | rays {Rays}/{RayCount}: {AtGap} of {Seen} seen on the bare figure reach the gap dressed | mail first {MailFirst}, owner first {OwnerFirst} | patch {Patch ?? "none"} | first hits: {FirstHits}");
        }

        private const float CellLod0 = 0.022f;
        private const float CellLodH = 0.011f;
        private const float Reach = 0.07f;
        private const float ShutGap = 0.09f;

        /// <summary>The depth of the band under a fauld's hem that T46 judges (plan): the old census's 0.10, now measured
        /// from the fauld's own lowest point, about a mail skirt's hang; the leggings' plates start below it.</summary>
        private const float BandBelow = 0.10f;
        private const float PatchFar = 0.10f;
        private const float EyeHeight = 1.55f;
        private const float EyeDistance = 8f;

        private sealed record Sample(Vector3 P, Vector3 N, float Margin);

        /// <summary>
        /// One call of a bench method by reflection (request AR2-home-1, ARfix2): the leading arguments as given, and EVERY
        /// later parameter filled with <see cref="Type.Missing"/> under <see cref="BindingFlags.OptionalParamBinding"/>, so
        /// the runtime passes each its declared default. WHY: the bench is a sibling task's file, reached by reflection, and
        /// <see cref="MethodBase.Invoke(object, object[])"/> fills no optional parameter on its own; AR2a-fix gave
        /// <c>LayeredBench.Catalog</c> a third optional parameter (C-4's child-offset fixture) and this census's two-argument
        /// call threw <see cref="TargetParameterCountException"/> in the merged <c>a</c> before it measured anything. Filling
        /// by the method's own parameter list, a later optional parameter can never break the call again, and a later
        /// REQUIRED parameter fails here by its name instead of as a count mismatch.
        /// </summary>
        private static object? CallBench(MethodInfo method, params object?[] leading)
        {
            var ps = method.GetParameters();
            if (leading.Length > ps.Length)
                throw new InvalidOperationException($"LayeredBench.{method.Name} takes {ps.Length} parameters; the census passes {leading.Length}");
            var args = new object?[ps.Length];
            for (var i = 0; i < ps.Length; i++)
            {
                if (i < leading.Length) args[i] = leading[i];
                else if (ps[i].HasDefaultValue) args[i] = Type.Missing;
                else throw new InvalidOperationException($"LayeredBench.{method.Name}'s parameter '{ps[i].Name}' has no default, and the census does not pass it");
            }
            return method.Invoke(null, BindingFlags.OptionalParamBinding, binder: null, args, System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Builds the outfit text's toy heavy chest at step 3 through AR2a's bench, assembles it at LOD0 and LOD-H,
        /// and judges every gap at both levels.</summary>
        public static List<Verdict> Run(string outfitsText, IReadOnlyList<Gap> gaps, string name, Action<string> print)
        {
            var bench = typeof(GapVisibilityTests).Assembly.GetType("Game1.Visual.Tests.LayeredBench")
                        ?? throw new InvalidOperationException("AR2a's LayeredBench (LayerBuilderTests.cs) is not in this build; the integration half runs at SC-AR2 (an Armor=Gate case)");
            var catalogOf = bench.GetMethod("Catalog", BindingFlags.Public | BindingFlags.Static)
                            ?? throw new InvalidOperationException("LayeredBench.Catalog is gone");
            var build = bench.GetMethod("Build", BindingFlags.Public | BindingFlags.Static)
                        ?? throw new InvalidOperationException("LayeredBench.Build is gone");
            var catalog = (GearLayersCatalog)CallBench(catalogOf, new Dictionary<string, string> { ["toy"] = outfitsText })!;
            var finished = LayeredLooks.Finished(catalog, ("chestplate", "heavy", 3));
            var look = LayeredLooks.Look(finished);
            var layered = finished.First(p => p.Source is not null).Source!.Look!;
            var asm = LayeredLooks.Assembler(catalog: catalog);
            IReadOnlyList<PieceResult> Built(LookPiece p)
            {
                var built = CallBench(build, layered, p.Source!.Instance, catalog)!;
                return ((IEnumerable<PieceResult>)built.GetType().GetProperty("Pieces")!.GetValue(built)!).ToList();
            }
            var meshes = new List<PieceMesh>();
            foreach (var p in finished.Where(p => p.Source is not null))
            {
                // The bench builds fresh recipes per call, so the LOD-H variant is made from a second build (HVariant
                // renames and re-hashes the recipe it is given).
                var lod0 = Built(p);
                var forH = Built(p);
                for (var i = 0; i < lod0.Count; i++)
                {
                    var m = asm.MeshLayered(p, lod0[i].Recipe, false, lods: [0]);
                    asm.MeshLevel(m, "h", LayeredLooks.HVariant(forH[i].Recipe));
                    meshes.Add(m);
                }
            }
            var bm = LayeredLooks.Base(asm, levelH: true, 0);
            var rig = bm.Recipe;
            var unit = rig.Unit;
            var geo = new PieceBuilder.BaseGeometry(KitCatalog.Planoman, LayeredLooks.Build, LayeredLooks.Head, rig,
                                                    PeopleShipped.Kit.Value.BaseRow(KitCatalog.Planoman, LayeredLooks.Build, LayeredLooks.Head));
            var canon = RaceTree.Canon(PeopleShipped.Kit.Value.Catalog, KitCatalog.Planoman, LayeredLooks.Build, LayeredLooks.Head);
            var spine = rig.Bones.First(b => b.Id == "spine");
            var hips = new BodyGeometry.BoneSpline(spine.Ctrl, spine.Frame, spine.RmfRef).PointAt(0f) * unit;

            var verdicts = new List<Verdict>();
            foreach (var (level, li, cell) in new[] { ("LOD0", 0, CellLod0), ("LOD-H", 3, CellLodH) })
            {
                var dressed = li == 0 ? asm.Assemble(look, bm, meshes, 0, out _, out _) : asm.AssemblePeople(look, bm, meshes, "h", out _).Core;
                var bare = bm.LevelArrays(li);
                var letter = li == 0 ? "0" : "h";
                var owner = new Dictionary<Vector3, int>();
                for (var m = 0; m < meshes.Count; m++)
                    foreach (var p in meshes[m].Lod(letter).Positions)
                        owner.TryAdd(p, m);
                var tris = Triangles(dressed);
                var tri = new int[tris.Length / 3];
                for (var t = 0; t < tri.Length; t++) tri[t] = owner.TryGetValue(dressed.Positions[tris[3 * t]], out var mi) ? mi : -1;
                string Asset(int t) => tri[t] < 0 ? "base" : meshes[tri[t]].Instance?.AssetId ?? meshes[tri[t]].Recipe.EnemyId;
                bool IsMail(int t) => tri[t] >= 0 && meshes[tri[t]].Instance?.Stratum == "mail";
                var scene = new RayScene(dressed.Positions, tris, _ => true);
                var mailScene = new RayScene(dressed.Positions, tris, IsMail);
                var bareScene = new RayScene(bare.Positions, Triangles(bare), _ => true);
                var ground = bare.Positions.Min(p => p.Y);
                foreach (var gap in gaps)
                {
                    // Below an asset: the band BandBelow deep under that asset's lowest point at this level, over the
                    // regions that lie there (the fauld's lames hang from the cuirass's hem below the hips' whole span, so
                    // what shows under them is on the upper legs), the margin to the band's edges included.
                    var below = gap.BelowAsset is null
                        ? float.PositiveInfinity
                        : meshes.Where(m => m.Instance?.AssetId == gap.BelowAsset).SelectMany(m => m.Lod(letter).Positions).Select(p => p.Y)
                                .DefaultIfEmpty(float.NaN).Min();
                    if (float.IsNaN(below)) throw new InvalidOperationException($"{gap.Name}: the look wears no {gap.BelowAsset}");
                    var floor = gap.BelowAsset is null ? float.NegativeInfinity : below - BandBelow * unit;
                    var samples = gap.Regions.SelectMany(r => RegionSamples(catalog.Config, r, geo, canon, unit))
                                     .Where(s => s.P.Y < below && s.P.Y > floor)
                                     .Select(s => gap.BelowAsset is null ? s : s with { Margin = MathF.Min(s.Margin, MathF.Min(below - s.P.Y, s.P.Y - floor) / unit) })
                                     .ToList();
                    var near = new SampleGrid(samples.Select(s => s.P), Reach * unit);
                    var judged = samples.Where(s => s.Margin >= cell).ToList();
                    if (judged.Count == 0) throw new InvalidOperationException($"{gap.Name}: no sample lies a cell inside its regions");

                    // Coverage: the first kept mail surface out along the body's normal, over the samples open to the air.
                    int covered = 0, open = 0;
                    foreach (var s in judged)
                    {
                        if (bareScene.First(s.P + s.N * (0.002f * unit), s.N, ShutGap * unit).Tri >= 0) continue;
                        open++;
                        var hit = mailScene.First(s.P - s.N * (0.004f * unit), s.N, (Reach + 0.004f) * unit);
                        if (hit.Tri >= 0 && Normal(dressed, tris, hit.Tri).Dot(s.N) > 0f) covered++;
                    }

                    // The candidates: every eye8 place each judged sample faces, kept when the bare figure shows it there,
                    // then cast at the dressed figure; a ray is at the gap when its first surface lies at the gap.
                    var cands = new List<(Vector3 Eye, Vector3 Target)>();
                    foreach (var s in judged)
                        for (var yaw = 0; yaw < 360; yaw += 2)
                        {
                            var a = yaw * MathF.PI / 180f;
                            var eye = new Vector3(hips.X + EyeDistance * MathF.Cos(a), ground + EyeHeight, hips.Z + EyeDistance * MathF.Sin(a));
                            if ((eye - s.P).Normalized().Dot(s.N) > 0.05f) cands.Add((eye, s.P));
                        }
                    var seen = new bool[cands.Count];
                    var first = new (int Tri, float T)[cands.Count];
                    var atGap = new bool[cands.Count];
                    Parallel.For(0, cands.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
                    {
                        var (eye, target) = cands[i];
                        var d = target - eye;
                        var len = d.Length();
                        var dir = d / len;
                        var bareHit = bareScene.First(eye, dir, len + cell * unit);
                        seen[i] = bareHit.Tri >= 0 && (eye + dir * bareHit.T - target).Length() <= cell * unit;
                        if (!seen[i]) return;
                        first[i] = scene.First(eye, dir, len + cell * unit);
                        if (first[i].Tri < 0) return;
                        atGap[i] = near.Within(eye + dir * first[i].T);
                    });
                    var reaching = Enumerable.Range(0, cands.Count).Where(i => atGap[i]).ToList();
                    var rays = reaching.Count >= Verdict.RayCount
                        ? Enumerable.Range(0, Verdict.RayCount).Select(k => reaching[(int)((long)k * reaching.Count / Verdict.RayCount)]).ToList()
                        : reaching;

                    int mailFirst = 0, ownerFirst = 0;
                    var firstBy = new SortedDictionary<string, int>(StringComparer.Ordinal);
                    var mailAssets = new SortedSet<string>(StringComparer.Ordinal);
                    foreach (var i in rays)
                    {
                        var who = Asset(first[i].Tri);
                        firstBy[who] = firstBy.GetValueOrDefault(who) + 1;
                        if (!IsMail(first[i].Tri)) continue;
                        mailFirst++;
                        mailAssets.Add(who);
                        if (gap.Owner is null || who == gap.Owner) ownerFirst++;
                    }

                    // No gap patch: at a gap whose mail is one asset's (the armhole's hauberk), each mail asset met first
                    // keeps a triangle well away from the gap. Below the fauld no asset is named: the mail skirt is the
                    // hang the outfit declares there, and it lies wholly in that band by design.
                    string? patch = null;
                    var farGrid = new SampleGrid(samples.Select(s => s.P), PatchFar * unit);
                    foreach (var asset in gap.Owner is null ? new SortedSet<string>(StringComparer.Ordinal) : mailAssets)
                    {
                        var far = false;
                        for (var t = 0; t < tri.Length && !far; t++)
                        {
                            if (!IsMail(t) || Asset(t) != asset) continue;
                            var c = (dressed.Positions[tris[3 * t]] + dressed.Positions[tris[3 * t + 1]] + dressed.Positions[tris[3 * t + 2]]) / 3f;
                            far = !farGrid.Within(c);
                        }
                        if (!far) patch = asset;
                    }
                    var v = new Verdict(name, gap.Name, level, judged.Count, open, open == 0 ? 0 : (double)covered / open, seen.Count(x => x),
                                        reaching.Count, rays.Count, mailFirst, ownerFirst, patch,
                                        string.Join(", ", firstBy.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
                                                                  .Select(kv => $"{kv.Key} {kv.Value}")));
                    print(v.ToString());
                    verdicts.Add(v);
                }
            }
            return verdicts;
        }

        /// <summary>Points bucketed by a cube of the query radius, so "is any point within r" reads 27 buckets, never every
        /// point (a below-the-fauld census casts tens of thousands of rays at a couple of thousand samples).</summary>
        private sealed class SampleGrid
        {
            private readonly Dictionary<(int, int, int), List<Vector3>> _cells = new();
            private readonly float _r;

            public SampleGrid(IEnumerable<Vector3> points, float r)
            {
                _r = r;
                foreach (var p in points)
                {
                    var k = Key(p);
                    if (!_cells.TryGetValue(k, out var list)) _cells[k] = list = new List<Vector3>();
                    list.Add(p);
                }
            }

            private (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / _r), (int)MathF.Floor(p.Y / _r), (int)MathF.Floor(p.Z / _r));

            public bool Within(Vector3 q)
            {
                var (x, y, z) = Key(q);
                for (var i = -1; i <= 1; i++)
                    for (var j = -1; j <= 1; j++)
                        for (var k = -1; k <= 1; k++)
                            if (_cells.TryGetValue((x + i, y + j, z + k), out var list))
                                foreach (var p in list)
                                    if ((p - q).Length() <= _r) return true;
                return false;
            }
        }

        private static int[] Triangles(BodyArrays a) => a.IndicesCcw.Concat(a.FlameIndicesCcw).ToArray();

        private static Vector3 Normal(BodyArrays a, int[] tris, int t)
            => (a.Normals[tris[3 * t]] + a.Normals[tris[3 * t + 1]] + a.Normals[tris[3 * t + 2]]).Normalized();

        /// <summary>
        /// A region of the table as samples on the base body's surface, in tiles, each with its outward direction and its
        /// margin: how far (plan) it lies inside its region, the least of its distance to either s end (along the part)
        /// and to either theta end (round the body at that radius; none for a region all round). Body theta is restated
        /// from spec 3.8.1 here, apart from the builder: theta 0 the front (+x), theta 90 the right (+z) on the torso and a
        /// right limb's outer side, each perpendicular to the part's axis at s; the canonical s carried to this build by
        /// D100's bone map, as the builder carries it.
        /// </summary>
        private static IEnumerable<Sample> RegionSamples(GearLayersConfig cfg, string id, PieceBuilder.BaseGeometry geo, CanonMap canon, float unit)
        {
            var row = cfg.Regions.TryGetValue(id, out var r) ? r : throw new InvalidOperationException($"the region table has no '{id}'");
            if (row.Blob || row.Lo.Landmark is not null || row.Hi.Landmark is not null)
                throw new InvalidOperationException($"'{id}' is not a plain part span; the census samples part regions with numeric s");
            double s0 = row.Lo.Value, s1 = row.Hi.Value;
            var all = row.Arc is null;
            var (th0, th1) = row.Arc ?? (0.0, 360.0);
            var bone = geo.Loft(row.Host).Bone ?? throw new InvalidOperationException($"{row.Host} is not a bone loft");
            var spline = geo.Splines[bone];
            var partLen = 0f;
            for (var i = 1; i <= 200; i++)
                partLen += (geo.Centre(row.Host, canon.BoneS(bone, i / 200.0)) - geo.Centre(row.Host, canon.BoneS(bone, (i - 1) / 200.0))).Length();
            for (var i = 0; s0 + 0.01 * i <= s1 + 1e-9; i++)
            {
                var sc = s0 + 0.01 * i;
                var s = canon.BoneS(bone, sc);
                var T = spline.FrameAt((float)Math.Clamp(s, 0, 1)).T.Normalized();
                var front = new Vector3(1, 0, 0);
                front = (front - T * front.Dot(T)).Normalized();
                var right = new Vector3(0, 0, 1);
                right = (right - T * right.Dot(T) - front * right.Dot(front)).Normalized();
                var centre = geo.Centre(row.Host, s);
                for (var j = 0; th0 + 2.0 * j <= th1 + 1e-9 && (!all || th0 + 2.0 * j < th1); j++)
                {
                    var th = th0 + 2.0 * j;
                    var rad = th * Math.PI / 180;
                    var dir = (front * (float)Math.Cos(rad) + right * (float)Math.Sin(rad)).Normalized();
                    var surface = geo.Surface(row.Host, s, dir, 0);
                    var radius = (surface - centre).Length();
                    var margin = (float)Math.Min(sc - s0, s1 - sc) * partLen;
                    if (!all) margin = Math.Min(margin, (float)(Math.Min(th - th0, th1 - th) * Math.PI / 180) * radius);
                    yield return new Sample(surface * unit, dir, margin);
                }
            }
        }
    }

    /// <summary>
    /// First-surface ray casting over one level's triangles (T46's census; T29's question asked of one ray): a bounding
    /// volume tree split at the median centroid of the widest axis, four triangles a leaf, both faces hit (a hang's thin
    /// panel is seen from either side). The first hit is the least distance, the least triangle index on a tie, so the
    /// answer never depends on the tree's shape or on the thread that asks.
    /// </summary>
    private sealed class RayScene
    {
        private readonly Vector3[] _a, _b, _c;
        private readonly int[] _tri;
        private readonly List<(Vector3 Min, Vector3 Max, int Left, int Right, int Start, int Count)> _nodes = new();

        public RayScene(Vector3[] positions, int[] indices, Func<int, bool> keep)
        {
            var kept = Enumerable.Range(0, indices.Length / 3).Where(keep).ToArray();
            _a = kept.Select(t => positions[indices[3 * t]]).ToArray();
            _b = kept.Select(t => positions[indices[3 * t + 1]]).ToArray();
            _c = kept.Select(t => positions[indices[3 * t + 2]]).ToArray();
            var order = Enumerable.Range(0, kept.Length).ToArray();
            var centroid = Enumerable.Range(0, kept.Length).Select(i => (_a[i] + _b[i] + _c[i]) / 3f).ToArray();
            if (kept.Length > 0) Build(order, centroid, 0, kept.Length);
            // The triangle arrays re-ordered into the leaves' order, so each leaf is one contiguous run.
            _a = order.Select(i => _a[i]).ToArray();
            _b = order.Select(i => _b[i]).ToArray();
            _c = order.Select(i => _c[i]).ToArray();
            _tri = order.Select(i => kept[i]).ToArray();
        }

        private int Build(int[] order, Vector3[] centroid, int start, int count)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = -min;
            var cmin = min;
            var cmax = max;
            for (var k = start; k < start + count; k++)
            {
                var i = order[k];
                min = Min(Min(Min(min, _a[i]), _b[i]), _c[i]);
                max = Max(Max(Max(max, _a[i]), _b[i]), _c[i]);
                cmin = Min(cmin, centroid[i]);
                cmax = Max(cmax, centroid[i]);
            }
            var node = _nodes.Count;
            _nodes.Add((min, max, -1, -1, start, count));
            if (count <= 4) return node;
            var ext = cmax - cmin;
            var axis = ext.X >= ext.Y && ext.X >= ext.Z ? 0 : ext.Y >= ext.Z ? 1 : 2;
            Array.Sort(order, start, count, Comparer<int>.Create((x, y) =>
            {
                var c = centroid[x][axis].CompareTo(centroid[y][axis]);
                return c != 0 ? c : x.CompareTo(y);
            }));
            var half = count / 2;
            var left = Build(order, centroid, start, half);
            var right = Build(order, centroid, start + half, count - half);
            _nodes[node] = (min, max, left, right, start, 0);
            return node;
        }

        private static Vector3 Min(Vector3 a, Vector3 b) => new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Min(a.Z, b.Z));
        private static Vector3 Max(Vector3 a, Vector3 b) => new(MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y), MathF.Max(a.Z, b.Z));

        /// <summary>The first triangle (its index in the level's triangle list) on the ray o + t d, 0 &lt; t &lt;= tMax,
        /// and its t; (-1, tMax) when none. <paramref name="d"/> is a unit vector.</summary>
        public (int Tri, float T) First(Vector3 o, Vector3 d, float tMax)
        {
            var best = (Tri: -1, T: tMax);
            if (_nodes.Count == 0) return best;
            var stack = new Stack<int>();
            stack.Push(0);
            while (stack.Count > 0)
            {
                var n = _nodes[stack.Pop()];
                if (!Slab(n.Min, n.Max, o, d, best.T)) continue;
                if (n.Left < 0)
                {
                    for (var k = n.Start; k < n.Start + n.Count; k++)
                        if (Hit(_a[k], _b[k], _c[k], o, d, out var t) && (t < best.T || (t == best.T && (best.Tri < 0 || _tri[k] < best.Tri))))
                            best = (_tri[k], t);
                    continue;
                }
                stack.Push(n.Left);
                stack.Push(n.Right);
            }
            return best;
        }

        /// <summary>Whether the ray meets a box before tMax (the slab test; an axis the ray runs along is inside or out by
        /// its origin alone).</summary>
        private static bool Slab(Vector3 min, Vector3 max, Vector3 o, Vector3 d, float tMax)
        {
            float t0 = 0f, t1 = tMax;
            for (var axis = 0; axis < 3; axis++)
            {
                if (MathF.Abs(d[axis]) < 1e-12f)
                {
                    if (o[axis] < min[axis] || o[axis] > max[axis]) return false;
                    continue;
                }
                var ta = (min[axis] - o[axis]) / d[axis];
                var tb = (max[axis] - o[axis]) / d[axis];
                if (ta > tb) (ta, tb) = (tb, ta);
                t0 = MathF.Max(t0, ta);
                t1 = MathF.Min(t1, tb);
                if (t0 > t1 + 1e-6f) return false;
            }
            return true;
        }

        /// <summary>Moller-Trumbore, both faces.</summary>
        private static bool Hit(Vector3 a, Vector3 b, Vector3 c, Vector3 o, Vector3 d, out float t)
        {
            t = 0f;
            var e1 = b - a;
            var e2 = c - a;
            var p = d.Cross(e2);
            var det = e1.Dot(p);
            if (MathF.Abs(det) < 1e-14f) return false;
            var inv = 1f / det;
            var s = o - a;
            var u = s.Dot(p) * inv;
            if (u < 0f || u > 1f) return false;
            var q = s.Cross(e1);
            var v = d.Dot(q) * inv;
            if (v < 0f || u + v > 1f) return false;
            t = e2.Dot(q) * inv;
            return t > 1e-6f;
        }
    }
}
