using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Data;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE ENEMY POSE GOLDEN: EVERY JOINT OF EVERY ENEMY, OVER A FIXED 300-TICK SCRIPT, HELD TO W0
/// (PEOPLE_AND_GEAR_BUILD_SPEC section 10.4, task W0b).
///
/// The people build makes BodyPoseSolver partial and adds people layers to it (W1a, W1b). Acceptance C says no
/// enemy may move by a single bit, and before this file nothing could see one: BodyPoseTests asserts behaviours,
/// never JointGlobals bytes (fact 23), and the bodies-all capture hashes meshes, not poses. So for every body
/// bodies-all enumerates (the enemies of both loaders, EnemyDatabase.LoadFromFiles then
/// UpdateLoader.LoadEnemyUpdates, every route, plus every BodyFixtures fixture as "fixture.&lt;id&gt;", sorted by
/// id: the same set and the same count, fact 85, section 10.3), this resolves the recipe, builds the rig the way
/// BodyLibrary does (the LOD0 build's rest geometry; a MISS recipe or a failed build becomes the MISS product's
/// root-only rig on BodyMissMesh's rest), builds a solver at phase seed 0.25, runs the script below at 60 Hz
/// and hashes, every tick, the IEEE bits of every JointGlobals element and of BodyLocal into one FNV-1a 64 per
/// body. The file enemy-pose-golden.txt lists count=N, then one "&lt;id&gt; &lt;route&gt; &lt;hash&gt;" line per body.
///
/// The script (300 ticks, the same for every body; only its strikes come from the body's own attacks):
///   30 idle; 60 walking a circle of radius 2 tiles at the nominal speed (Definition.Speed x 2, the BODY input's
///   conversion), facing the heading; 30 turning in place to 120 degrees past the last heading; 100 ticks of
///   strikes, one of each attack AttackProfileGenerator gives the definition, each in an equal slot of the 100
///   (the remainder idle) split into windup, active and recovery in proportion to its own milliseconds, on a
///   SweepSpec built as BeginEnemySweep builds it (reach Range + 0.6, arc widened to 360 off "arc", the identity
///   from the definition, the rig and force SweptAttack.Show derives); 20 after a hit; 20 stunned; 40 dying.
///   The strike block is fixed at 100 ticks so the script is 300 ticks for a body with one attack or three:
///   section 10.4 fixes the total and lists every segment but the strikes' length (recorded in W0b's records).
///
/// The record is valid on one runtime and CPU class (CBS D34). A mismatch on another machine is re-recorded on
/// the W0 tree (section 10.3) on that machine, never edited by hand. To record: ENEMY_POSE_GOLDEN_RECORD=1
/// writes the file and FAILS the run, so a record pass can never be mistaken for a check.
///
/// HOW IT FAILS: TheGoldenSeesAConfigEdit scales every gait table's stride by 1.01 in a test-only copy of the
/// loaded config and asserts the hash of every body whose stride moved moves, and the file's hash with them.
/// Any edit to the solver that changes an enemy joint (a constant in BodyPose.cs, the order of a layer) turns
/// EveryEnemyPosesAsRecorded red. TheGoldenSeesAPeopleLayer (W1b, section 10.4) runs the same script with a
/// PoseInput.People set, so a people layer that leaked into the enemy path is shown to be a thing the golden sees.
/// </summary>
public class EnemyPoseGoldenTests
{
    private readonly ITestOutputHelper _out;
    public EnemyPoseGoldenTests(ITestOutputHelper output) => _out = output;

    private const float Dt = 1f / 60f;
    private const float PhaseSeed = 0.25f;
    private const int IdleTicks = 30, WalkTicks = 60, TurnTicks = 30, StrikeTicks = 100, HitTicks = 20, StunTicks = 20,
                      DeathTicks = 40;
    private const int ScriptTicks = IdleTicks + WalkTicks + TurnTicks + StrikeTicks + HitTicks + StunTicks + DeathTicks;
    private const float CircleRadius = 2f;
    private const float TurnDeg = 120f;
    private const float CameraDistance = 5f;   // well inside the A0 ladder: every tick is posed
    private const string RecordVar = "ENEMY_POSE_GOLDEN_RECORD";

    private static string GoldenPath
        => Path.Combine(BodyTestGates.GodotRoot, "tests", "Game1.Visual.Tests", "fixtures", "enemy-pose-golden.txt");

    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 8 };

    private sealed record Line(string Id, string Route, float Stride, ulong Hash)
    {
        public string Text => $"{Id} {Route} {Hash:x16}";
    }

    private static readonly Lazy<List<Line>> Shipped = new(() => PoseAll(LoadConfig()));

    private static BodyConfig LoadConfig()
    {
        var (cfg, warning, _) = BodyConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"creature-bodies config did not load: {warning}");
        return cfg!;
    }

    /// <summary>bodies-all's set, by bodies-all's rule (Headless/Program.cs BodiesAll), each task writing its own
    /// call (section 10.3).</summary>
    private static List<(string Id, EnemyDefinition Def)> Bodies()
    {
        var db = new EnemyDatabase();
        db.LoadFromFiles(Env.Root);
        UpdateLoader.LoadEnemyUpdates(Env.Root, db);
        var fixtures = BodyFixtures.Fixtures.Append(BodyFixtures.HoardKeeper)
                                   .Select(d => (Id: "fixture." + d.EnemyId, Def: d));
        var entries = db.Enemies.Select(kv => (Id: kv.Key, Def: kv.Value))
                                .Concat(fixtures)
                                .OrderBy(e => e.Id, StringComparer.Ordinal)
                                .ToList();
        var dup = entries.GroupBy(e => e.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        Assert.True(dup is null, $"duplicate body id {dup?.Key}: one golden line per id cannot hold it");
        return entries;
    }

    private static List<Line> PoseAll(BodyConfig cfg)
    {
        var lines = new List<Line>();
        foreach (var (id, def) in Bodies())
        {
            var (recipe, rig) = Build(def, cfg);
            lines.Add(new Line(id, recipe.Route, recipe.Gait.Stride, Pose(def, recipe, rig, cfg)));
        }
        return lines;
    }

    /// <summary>The recipe and rig BodyLibrary.BuildProduct would give this definition: the LOD0 build's rest
    /// geometry for a real recipe; for a MISS, or a build or rig that throws, the MISS product's root-only rig on
    /// BodyMissMesh's rest (BodyLibrary.MissProduct). bodies-all builds all three LODs and exits 67 on a failure,
    /// so an LOD1 or LOD2 failure, which would also MISS the game's body, is that gate's to report.</summary>
    private static (BodyRecipe Recipe, BodyRig Rig) Build(EnemyDefinition def, BodyConfig cfg)
    {
        BodyRecipe recipe;
        try { recipe = BodyResolver.Resolve(def, cfg, Env.Rows); }
        catch (Exception e) { recipe = BodyResolver.Miss($"resolver: {e.GetType().Name}: {e.Message}", def); }
        if (!recipe.IsMiss)
        {
            try
            {
                var lod0 = BodyMesher.Build(recipe, cfg, 0, Par);
                return (recipe, BodyRig.Build(recipe, lod0.Rest, cfg));
            }
            catch (Exception e)
            {
                recipe = BodyResolver.Miss($"build: {e.GetType().Name}: {e.Message}", def);
            }
        }
        var miss = BodyMissMesh.Build(recipe.VisualSize);
        return (recipe, BodyRig.Build(recipe, miss.Rest, cfg));
    }

    /// <summary>One body through the 300-tick script; the FNV-1a 64 of every tick's JointGlobals and BodyLocal.
    /// <paramref name="people"/> (W1b) rides every tick's input; null, the default, is the recorded script.</summary>
    private static ulong Pose(EnemyDefinition def, BodyRecipe recipe, BodyRig rig, BodyConfig cfg, PeopleInput? people = null)
    {
        var s = new BodyPoseSolver(rig, recipe, cfg, PhaseSeed, SpawnReason.Streamed);
        var speed = (float)(def.Speed * 2.0);
        var input = new PoseInput
        {
            Dt = Dt, CameraDistance = CameraDistance, SpeedNominal = speed, HpFrac = 1f, Alive = true,
            Ai = BodyAiState.Idle, Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, StatusHue = Colors.White,
            People = people,
        };
        var h = new Fnv1a64();
        var tick = 0;
        void Step()
        {
            tick++;
            input.Tick = tick;
            s.Solve(input, Ground);
            foreach (var t in s.JointGlobals) Transform(ref h, t);
            Transform(ref h, s.BodyLocal);
        }

        for (var i = 0; i < IdleTicks; i++) Step();

        // The circle: centred CircleRadius to the root's +z, walked counter-clockwise in sim degrees from a
        // heading of 0, so the root moves along +x first and the heading is the angle walked.
        var heading = 0f;
        input.Ai = BodyAiState.Wander;
        for (var i = 1; i <= WalkTicks; i++)
        {
            var theta = speed * Dt * i / CircleRadius;
            input.RootWorld = new Vector3(CircleRadius * MathF.Sin(theta), 0f, CircleRadius - CircleRadius * MathF.Cos(theta));
            heading = Mathf.RadToDeg(theta);
            input.FacingDeg = heading;
            Step();
        }

        var facing = heading + TurnDeg;
        input.Ai = BodyAiState.Idle;
        input.FacingDeg = facing;
        for (var i = 0; i < TurnTicks; i++) Step();

        Strikes(def, ref input, facing, Step);

        input.HpFrac = 0.75f;
        s.Hit(new Vector3(1f, 0f, 0f), 0.25f, false, Colors.White);
        for (var i = 0; i < HitTicks; i++) Step();

        input.Stunned = true;
        for (var i = 0; i < StunTicks; i++) Step();

        // Dying, masked as CombatWorld's adapter masks a corpse (PoseInput's own comment).
        input.Stunned = false;
        input.Alive = false;
        input.Ai = BodyAiState.Dead;
        input.HpFrac = 0f;
        s.BeginDeath(new Vector3(1f, 0f, 0f));
        for (var i = 0; i < DeathTicks; i++)
        {
            input.TimeSinceDeath = (i + 1) * Dt;
            Step();
        }

        Assert.Equal(ScriptTicks, tick);
        return h.Value;
    }

    private static float Ground(double x, double z) => 0f;

    /// <summary>The strike block: StrikeTicks split evenly among the body's attacks, each a windup, an active and a
    /// recovery in proportion to its milliseconds (at least one tick each), the rest of the block idle.</summary>
    private static void Strikes(EnemyDefinition def, ref PoseInput input, float facing, Action step)
    {
        var attacks = AttackProfileGenerator.Generate(def);
        var used = 0;
        if (attacks.Count > 0)
        {
            var slot = StrikeTicks / attacks.Count;
            foreach (var atk in attacks)
            {
                var (spec, plan, force) = Compile(def, atk, input.RootWorld, facing);
                var total = Math.Max(1.0, atk.Windup + atk.Active + atk.Recovery);
                var nw = Math.Max(1, (int)Math.Round(slot * atk.Windup / total, MidpointRounding.AwayFromZero));
                var na = Math.Max(1, (int)Math.Round(slot * atk.Active / total, MidpointRounding.AwayFromZero));
                var nr = Math.Max(1, slot - nw - na);
                nw = slot - na - nr;
                Assert.True(nw >= 1, $"{def.EnemyId} {atk.AttackId}: a {slot}-tick slot left no windup tick");

                input.Ai = BodyAiState.Attack;
                input.AttackAngleDeg = facing;
                input.Plan = plan; input.Spec = spec; input.Force = force;
                input.WindupMs = (float)atk.Windup; input.ActiveMs = (float)atk.Active; input.RecoveryMs = (float)atk.Recovery;
                for (var i = 1; i <= nw; i++)
                {
                    input.Phase = BodyAttackPhase.Windup;
                    input.Windup01 = (float)i / nw;
                    input.StrikeU = float.NaN;
                    input.PhaseTimerMs = (float)atk.Windup * (1f - (float)i / nw);
                    step();
                }
                for (var i = 1; i <= na; i++)
                {
                    var lin = (float)i / na;
                    input.Phase = BodyAttackPhase.Active;
                    input.Windup01 = 1f;
                    input.StrikeU = (float)SweepTiming.Shape(lin, spec.Ease);
                    input.PhaseTimerMs = (float)atk.Active * (1f - lin);
                    step();
                }
                for (var i = 1; i <= nr; i++)
                {
                    input.Phase = BodyAttackPhase.Recovery;
                    input.StrikeU = float.NaN;
                    input.PhaseTimerMs = (float)atk.Recovery * (1f - (float)i / nr);
                    step();
                }
                used += nw + na + nr;
            }
        }
        input.Ai = BodyAiState.Idle; input.Phase = BodyAttackPhase.Idle; input.Windup01 = 0f; input.StrikeU = float.NaN;
        input.Plan = null; input.Spec = null; input.Force = null; input.PhaseTimerMs = 0f;
        for (; used < StrikeTicks; used++) step();
    }

    /// <summary>BeginEnemySweep's carrier and identity at the attack's own numbers (CombatWorld.cs:2403-2449: reach
    /// AttackRadius + 0.6 where AttackRadius is the attack's Range, arc widened to 360 off "arc" by EnemyRuntime,
    /// the definition's id as the salt, Claimed when a verb is named), the windup unsplit (the split depends on
    /// the player's distance, which this script has none of), and the rig SweptAttack.Show derives from the
    /// attack's tags, physical when it has none (CombatWorld.EnemyAttackTags).</summary>
    private static (SweepSpec Spec, RigPlan Plan, ForceProfile Force) Compile(EnemyDefinition def, EnemyAttackDef atk,
                                                                            Vector3 root, float facing)
    {
        var reach = atk.Range + 0.6;
        var arc = atk.Shape == "arc" ? atk.Arc : 360.0;
        var spec = SweepCompiler.FromFootprint(atk.Shape, reach, arc, 1.0, 0.5, reach, 0.0, 0.0, atk.Active,
                                               "pose_golden", root.X, root.Z, root.Y, facing);
        spec.HeightGate = 2.0;   // CombatWorld.CombatHeightGate
        var id = new StrikeIdentity(
            Key: atk.AttackId, Family: def.Category, IdentitySalt: def.EnemyId,
            BodyRadius: def.HurtboxRadius, VisualSize: def.VisualSize, Tier: def.Tier,
            Weight: atk.Weight, DamageMult: atk.DamageMultiplier,
            ShippedWindupMs: atk.Windup, ActiveMs: atk.Active, RecoveryMs: atk.Recovery,
            Claimed: atk.AttackId.Length > 0);
        spec.Strike = id;
        var tags = atk.Tags.Count > 0 ? atk.Tags : new List<string> { "physical" };
        var row = Env.Rows.Resolve(tags);
        var force = ForceProfile.From(id, spec, AttackRig.Tuning);
        return (spec, AttackRig.For(id, spec, force, row, Env.Rows.ShapeFor(row.Shape)), force);
    }

    private static void Transform(ref Fnv1a64 h, in Transform3D t)
    {
        Vec(ref h, t.Basis.X); Vec(ref h, t.Basis.Y); Vec(ref h, t.Basis.Z); Vec(ref h, t.Origin);
    }

    private static void Vec(ref Fnv1a64 h, Vector3 v) { h.Float(v.X); h.Float(v.Y); h.Float(v.Z); }

    private static string FileText(IReadOnlyList<Line> lines)
        => $"count={lines.Count}\n" + string.Concat(lines.Select(l => l.Text + "\n"));

    [Fact]
    public void EveryEnemyPosesAsRecorded()
    {
        var lines = Shipped.Value;
        var text = FileText(lines);
        if (System.Environment.GetEnvironmentVariable(RecordVar) == "1")
        {
            File.WriteAllText(GoldenPath, text);
            Assert.Fail($"{RecordVar}=1: recorded {lines.Count} bodies to {GoldenPath}. Re-run without it to check.");
        }
        Assert.True(File.Exists(GoldenPath), $"no golden at {GoldenPath}; it is recorded once, at W0 (section 10.4)");
        var want = File.ReadAllText(GoldenPath).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
                       .Where(l => l.Length > 0).ToList();
        var have = text.Split('\n').Where(l => l.Length > 0).ToList();
        var diff = want.Except(have, StringComparer.Ordinal).Select(l => "- " + l)
                       .Concat(have.Except(want, StringComparer.Ordinal).Select(l => "+ " + l)).ToList();
        Assert.True(diff.Count == 0,
            "an enemy pose changed since W0 (acceptance C). Report it; never re-record to match (section 10.4).\n" +
            string.Join("\n", diff));
        Assert.Equal(want, have);
    }

    /// <summary>The golden lists exactly bodies-all's set: the count line agrees with the enumeration, and every
    /// id is an enemy of the two loaders or a fixture (the gates compare this count with bodies-all's own).</summary>
    [Fact]
    public void TheGoldenCountsEveryBody()
    {
        var lines = Shipped.Value;
        Assert.Equal(Bodies().Count, lines.Count);
        Assert.Equal(BodyFixtures.Fixtures.Count + 1, lines.Count(l => l.Id.StartsWith("fixture.", StringComparison.Ordinal)));
        Assert.True(lines.Count(l => !l.Id.StartsWith("fixture.", StringComparison.Ordinal)) > 0, "no shipped enemy was posed");
        // Two equal hashes would mean two bodies posed alike, or a body that never posed at all.
        Assert.Equal(lines.Count, lines.Select(l => l.Hash).Distinct().Count());
    }

    [Fact]
    public void TheGoldenSeesAConfigEdit()
    {
        var cfg = LoadConfig();   // a fresh load: the test's own copy, never the one Shipped posed with
        var scaled = 0;
        foreach (var table in cfg.Animation.Gaits.Values)
        {
            if (table.Stride is { } st) { table.Stride = st * 1.01f; scaled++; }
            if (table.TrotStride is { } ts) table.TrotStride = ts * 1.01f;
        }
        Assert.True(scaled > 0, "the loaded config has no gait table with a stride to edit");

        var before = Shipped.Value;
        var after = PoseAll(cfg);
        Assert.Equal(before.Select(l => l.Id), after.Select(l => l.Id));
        var reached = before.Zip(after).Where(p => p.First.Stride != p.Second.Stride).ToList();
        Assert.True(reached.Count > 0, "the stride edit reached no body's recipe");
        _out.WriteLine($"stride x1.01 reached {reached.Count} of {before.Count} bodies; " +
                       $"{before.Zip(after).Count(p => p.First.Hash != p.Second.Hash)} pose hashes moved");
        var still = reached.Where(p => p.First.Hash == p.Second.Hash).Select(p => p.First.Id).ToList();
        Assert.True(still.Count == 0, "a body's stride moved and its pose hash did not: " + string.Join(", ", still));
        Assert.NotEqual(FileText(before), FileText(after));
    }

    /// <summary>
    /// Section 10.4, W1b: the golden can see a people layer. The same script with PoseInput.People set, as
    /// FacingOverrideDeg 90, ArmSplayDeg 5 and BindSplayDeg 0 with the shipped kit's motion (spec 10.4's input),
    /// moves EVERY body's hash (the Face layer's override reaches every plan, a root-only MISS rig included); the
    /// hash moves again between ArmSplayDeg 5 and 15 for every body whose rig has the joint arm.R.0 (the rest
    /// layer names arm.R.0 and arm.L.0); and the file's text moves. Together with PeopleLayersAreGated (no people
    /// path without a gate) and EveryEnemyPosesAsRecorded (People null: the recorded bytes), it shows that an
    /// enemy pose is untouched because the gate is closed, not because the golden is blind.
    /// </summary>
    [Fact]
    public void TheGoldenSeesAPeopleLayer()
    {
        var cfg = LoadConfig();
        var (kit, warning, _) = Game1.Core.Looks.KitCatalog.Load(Env.Root);
        Assert.True(kit is not null, $"humanoid-kit.json did not load: {warning}");
        var motion = PeopleMotion.From(kit!.Motion);
        PeopleInput People(float splay) => new() { FacingOverrideDeg = 90f, ArmSplayDeg = splay, BindSplayDeg = 0f, Motion = motion };

        var before = Shipped.Value;
        var five = new List<Line>();
        var fifteen = new List<Line>();
        var armed = new List<string>();
        foreach (var (id, def) in Bodies())
        {
            var (recipe, rig) = Build(def, cfg);
            five.Add(new Line(id, recipe.Route, recipe.Gait.Stride, Pose(def, recipe, rig, cfg, People(5f))));
            if (rig.IndexOf("arm.R.0") < 0) continue;
            armed.Add(id);
            fifteen.Add(new Line(id, recipe.Route, recipe.Gait.Stride, Pose(def, recipe, rig, cfg, People(15f))));
        }
        Assert.Equal(before.Select(l => l.Id), five.Select(l => l.Id));
        var still = before.Zip(five).Where(p => p.First.Hash == p.Second.Hash).Select(p => p.First.Id).ToList();
        Assert.True(still.Count == 0, "a people layer did not move these bodies' hashes: " + string.Join(", ", still));
        Assert.True(armed.Count > 0, "no body has arm.R.0: the splay half of this case would prove nothing");
        var splayStill = five.Where(l => armed.Contains(l.Id)).Zip(fifteen).Where(p => p.First.Hash == p.Second.Hash)
                             .Select(p => p.First.Id).ToList();
        Assert.True(splayStill.Count == 0, "ArmSplayDeg 5 against 15 did not move: " + string.Join(", ", splayStill));
        Assert.NotEqual(FileText(before), FileText(five));
        _out.WriteLine($"People set: {before.Zip(five).Count(p => p.First.Hash != p.Second.Hash)} of {before.Count} hashes moved; " +
                       $"the splay moved all {armed.Count} bodies with arm.R.0 ({string.Join(", ", armed)})");
    }
}
