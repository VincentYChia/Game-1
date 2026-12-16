using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Game1.Core.Combat;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Core.Vfx;
using Game1.Godot;
using Godot;

namespace Game1.Visual.Headless;

/// <summary>
/// A one-shot runner for assertions that cannot be made inside the test host, because the code path
/// under test ends in GD.PushWarning - which does not throw outside the engine, it takes the process
/// down with an uncatchable AccessViolationException.
///
/// Each mode prints one machine-readable line and returns an exit code. The xunit side reads both.
/// Nothing here asserts; the assertions live in the tests, so a failure is reported by the test
/// runner and not by a console message nobody reads.
/// </summary>
public static partial class Program
{
    private const int ExitOk = 0;
    private const int ExitBadUsage = 64;
    private const int ExitNoContent = 65;
    private const int ExitUnboundFound = 66;
    private const int ExitBodyFailure = 67;
    private const int ExitRegistryBroken = 68;   // people registry: a fixture duplicate was accepted (F1b)

    // The bodies mode's minimum warm-up, in milliseconds of building (see Bodies): long enough for the tiered
    // JIT's call-counting delay and background tier-1 compile of the mesher's hot loops to finish before the
    // timed builds, whatever one build costs. It only delays the first body; it never changes a hash.
    private const double WarmMs = 1500;

    // The bodies mode's per-species warm-up (see WarmUntilSteady). The process-wide warm-up above warms the code
    // every body shares, on the first species only; a species whose build reaches code no earlier species reached
    // (inferno_drake's membranes and flame surface, review fg-drake-build-time) still paid its own cold build on
    // its first TIMED run, so its three timed runs fell (first 489-612 ms, third 170-259 ms at the fold-in gate)
    // and its median straddled the 400 ms hard stop (spec 12.3 #8, AD-100). Each species therefore builds untimed
    // until two consecutive passes agree, then is timed. "Agree" is within SteadyFrac of the faster pass or
    // SteadyMs, whichever is larger: wide enough for the 166-245 ms scatter the drake's warm builds show on 8
    // threads, narrow enough that a cold pass (about twice a warm one) never agrees with the warm pass after it.
    // The cap bounds a species that never settles; the [bodywarm] line says which way each species stopped.
    private const double SteadyFrac = 0.20;
    private const double SteadyMs = 5;
    private const int MinWarmPasses = 2;
    private const int MaxWarmPasses = 10;

    // The [bodywarm] line's verdict on the TIMED runs: a first timed run slower than ColdFactor x the median is the
    // signature of a species timed before it was warm (the old probe's drake read 1.4-1.7x). 1.5 sits above the
    // warm scatter (the drake's worst warm ratio, 245 / 166 ms, is 1.48), so a warm species does not read cold.
    private const double ColdFactor = 1.5;

    public static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0] : "";

        // Every mode reaches VisualTheme, which itself calls GD.PushWarning when the rows are
        // missing. Fail cleanly HERE rather than letting a misconfigured machine look like a defect
        // in the geometry - a crash inside the warning would be indistinguishable from the one this
        // program is built to provoke.
        var root = ContentPaths.TryGetContentRoot();
        if (root is null) { Console.Error.WriteLine("no-content-root"); return ExitNoContent; }
        var probe = new VisualRows();
        probe.Load(root);
        if (!probe.Loaded) { Console.Error.WriteLine("rows-not-loaded"); return ExitNoContent; }

        return mode switch
        {
            "bound" => Bind("RIM"),
            "unbound" => Bind("NO-SUCH-ANCHOR"),
            "skills" => Skills(root),
            "bodies" => Bodies(root, probe),
            "bodies-all" => BodiesAll(root, probe),
            "people" => People(root, probe, args.Skip(1).ToArray()),
            _ => Usage(),
        };
    }

    private static int Usage()
    {
        // The people part comes from the registry (F1b), so a partial's new sub-mode or flag is in the usage without an
        // edit here; a registry that cannot be built says so instead.
        string people;
        try { people = BuildPeopleModes().UsageText(); }
        catch (InvalidOperationException e) { people = $"people (registry broken: {e.Message})"; }
        Console.Error.WriteLine($"usage: <bound|unbound|skills|bodies|bodies-all|{people}>");
        return ExitBadUsage;
    }

    /// <summary>
    /// The SAME assembly twice, differing only in the anchor name its decorator binds to. "RIM" is
    /// what a Circle publishes; the other name is not published by any generator. The pair is the
    /// whole experiment: if an unmatched bind were still silently dropped, both runs would exit 0 and
    /// differ only in curve count. It is the DEATH of the second run that proves the miss is counted
    /// and announced, because stats.Unbound++ and the warning sit on the same unreachable-otherwise
    /// branch.
    /// </summary>
    private static int Bind(string anchor)
    {
        var spec = new VisualSpec
        {
            Gen = GenKind.Circle, Size = 1f, Colour = "fire",
            Binds =
            {
                new BindSpec
                {
                    Mode = BindMode.Along, Anchor = anchor, Count = 5, Scale = 0.2f,
                    Child = new VisualSpec { Gen = GenKind.Circle, Size = 1f, Colour = "fire" },
                },
            },
        };

        // Flushed before the build so the marker survives a process death mid-call.
        Console.Out.WriteLine("reached-build");
        Console.Out.Flush();

        var scaffold = Assembler.Build(spec, out var stats);
        Console.Out.WriteLine($"unbound={stats.Unbound} curves={scaffold.Curves.Count} " +
                              $"points={scaffold.Points.Count} truncated={stats.Truncated}");
        return ExitOk;
    }

    /// <summary>
    /// Derive and BUILD every shipped skill. Deriving is safe in-process and the tests do it there;
    /// building is not, because a single skill whose grammar names an anchor its generator does not
    /// publish would end the run inside GD.PushWarning. Out here that is an exit code instead of a
    /// dead test host, so the catalogue-wide claim can actually be made.
    /// </summary>
    private static int Skills(string root)
    {
        var db = new SkillDatabase();
        db.LoadFromFiles(root);

        var unbound = 0;
        var truncated = 0;
        foreach (var def in db.Skills.Values)
        {
            var visual = SkillGrammar.Derive(def);
            Assembler.Build(visual.Spec, out var stats, visual.Radius);
            unbound += stats.Unbound;
            truncated += stats.Truncated;
        }

        Console.Out.WriteLine($"skills={db.Skills.Count} unbound={unbound} truncated={truncated}");
        return unbound == 0 ? ExitOk : ExitUnboundFound;
    }

    /// <summary>
    /// Resolve and mesh every species row of the shipped body config, all three LODs, and print one
    /// <c>[bodyhash] &lt;id&gt; &lt;recipeHash&gt; &lt;meshHash&gt;</c> line each (spec 9.1 BodyDeterminismTests: two
    /// processes must print equal lines, equal to the in-process values), then a <c>[body]</c> build line with
    /// the timing the wave-1 gate reads against spec 8's budget (build of all 3 LODs, 8 threads: target 150 ms,
    /// gate 200 ms, hard stop 400 ms) and a <c>[bodywarm]</c> line saying how that species' warm-up ended. One
    /// <c>[bodyqos]</c> line comes first. The mesh hash is LOD0's (spec 4.4). Hashes are 16 hex digits.
    ///
    /// Out of process because the hash claim is about PROCESSES: a static left over from a first build, or an
    /// order that depends on the process's own string-hash seed, would agree with itself in one host and differ
    /// across two. A failure is a line and exit 67 rather than a thrown exception, so the gate reads which
    /// species failed instead of a dead probe.
    /// </summary>
    private static int Bodies(string root, VisualRows rows)
    {
        BodyConfig? cfg;
        try
        {
            (cfg, var warning, _) = BodyConfig.Load(root);
            if (cfg is null) { Console.Out.WriteLine($"[bodyerror] config {warning}"); return ExitBodyFailure; }
        }
        catch (Exception e)
        {
            Console.Out.WriteLine($"[bodyerror] config {e.GetType().Name}: {e.Message}");
            return ExitBodyFailure;
        }

        // First, before any build is timed: the build budget is the cost of the build on the cores a foreground
        // game gets, and the probe is a background console process, which Windows 11 demotes to its efficiency
        // tier (EcoQoS) a few seconds into the run. On the owner's hybrid i9-13900H that roughly doubled every
        // species timed after the demotion (golem_stone 80-90 ms -> 140-160 ms in one process, the same build), so
        // which species a demotion caught decided which medians read over a line. The opt-out asks for the
        // performance tier for this process only; it changes when the builds run, never what they produce.
        Console.Out.WriteLine($"[bodyqos] power-throttling {OptOutOfPowerThrottling()}");

        var db = new EnemyDatabase();
        db.LoadFromFiles(root);
        var par = new ParallelOptions { MaxDegreeOfParallelism = 8 };
        var ids = cfg.Species.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var failed = 0;
        var warmed = false;
        foreach (var id in ids)
        {
            if (!db.Enemies.TryGetValue(id, out var def))
            {
                Console.Out.WriteLine($"[bodyskip] {id} no-enemy-definition");
                continue;
            }
            try
            {
                var recipe = BodyResolver.Resolve(def, cfg, rows);
                if (recipe.IsMiss)
                {
                    Console.Out.WriteLine($"[bodyerror] {id} MISS {recipe.MissReason}");
                    failed++;
                    continue;
                }
                // Untimed passes first: the first builds of a process pay the JIT, and .NET's tiered compiler
                // swaps the hot loops to optimised code only after a call count AND a delay (the call-counting
                // delay, then a background compile), so one warm pass still timed tier-0 code (the wave-1 gate read
                // 474 ms here against 276-297 ms steady state). The warm-up is therefore measured in time, not
                // passes: at least two passes and at least WarmMs of building. A pass count was right only while a
                // build took ~300 ms; after the calib-W1 grid calibration a pass takes ~95 ms, two passes ended
                // before tier-up, and 2 of 7 probe runs timed 220-264 ms tier-0 builds against an 85-100 ms steady
                // state (confirmed with DOTNET_TieredCompilation=0: 85 ms every run). That process-wide stage runs
                // once, on the first species. Every species, the first included, then warms until its own builds
                // agree (WarmUntilSteady), because the process-wide stage warms only the code the first species
                // reaches. Then the median of three timed builds, with all three printed: the budget of spec 8 is
                // the build's cost, and one sample on a shared machine is noise in either direction.
                if (!warmed)
                {
                    var warm = Stopwatch.StartNew();
                    for (var pass = 0; pass < 2 || warm.Elapsed.TotalMilliseconds < WarmMs; pass++)
                        for (var lod = 0; lod < 3; lod++) BodyMesher.Build(recipe, cfg, lod, par);
                    warmed = true;
                }
                var (passes, steady) = WarmUntilSteady(recipe, cfg, par);
                var lods = new BodyArrays[3];
                var runs = new double[3];
                for (var run = 0; run < runs.Length; run++)
                {
                    var sw = Stopwatch.StartNew();
                    for (var lod = 0; lod < 3; lod++) lods[lod] = BodyMesher.Build(recipe, cfg, lod, par);
                    runs[run] = sw.Elapsed.TotalMilliseconds;
                }
                var ms = runs.OrderBy(x => x).ElementAt(runs.Length / 2);

                Console.Out.WriteLine($"[bodyhash] {id} {recipe.Hash:x16} {lods[0].ComputeHash():x16}");
                Console.Out.WriteLine(BuildLine(id, recipe, cfg, lods, ms, runs));
                Console.Out.WriteLine(WarmLine(id, passes, steady, runs, ms));
                // Every LOD's notices, once each in LOD order: LOD1 and LOD2 have no budget loop, so their
                // over-budget notice (spec 8) exists only on their own build.
                foreach (var n in lods.SelectMany(l => l.Stats.Notices).Distinct(StringComparer.Ordinal))
                    Console.Out.WriteLine($"[bodynotice] {n}");
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[bodyerror] {id} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        Console.Out.WriteLine($"bodies={ids.Count} failed={failed}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    /// <summary>
    /// <c>bodies-all</c> (people spec 10.3): every enemy the game can spawn, and every <see cref="BodyFixtures"/>
    /// fixture, resolved, meshed at all three LODs and hashed, so a gate can prove that a change to the body system
    /// left every ENEMY byte-identical, not only the species rows the <c>bodies</c> mode walks.
    ///
    /// WHY A SECOND MODE. <c>bodies</c> iterates the species rows only (7 files, 16 rows) and prints LOD0, while
    /// most of the ~49 hostiles resolve by template, category or noun routes it never reaches, and LOD1 and LOD2
    /// have their own grids (fact 23). It is also the build-timing probe, so it warms and times, and its build
    /// lines carry milliseconds (fact 77). This mode is the byte-identity probe: nothing timed, nothing printed
    /// but the count and one hash line per body, so its WHOLE output is the thing a gate diffs.
    ///
    /// LOADED AS THE GAME LOADS THEM (fact 85): <c>LoadFromFiles</c>, then <c>UpdateLoader.LoadEnemyUpdates</c>, as
    /// CombatWorld does; <c>bodies</c> calls only the first. Then the 18 numbered fixtures and the unnumbered
    /// <c>hoard_keeper</c> - every definition BodyFixtures holds - under the id <c>fixture.&lt;EnemyId&gt;</c>, so a
    /// fixture can never collide with a loaded enemy, today or after a content update. The enemy pose golden
    /// (W0b) enumerates the same set by the same rule, and every gate checks that its count equals this one.
    ///
    /// EACH BODY IS WHAT THE GAME WOULD DRAW (BodyLibrary.BuildProduct): a resolved recipe is meshed at LOD0-2 and
    /// its rig built from LOD0's rest geometry; a MISS recipe, or a build or rig that throws, is the MISS body
    /// (BodyMissMesh at the recipe's visual size, in all three LOD slots) under the MISS recipe the library would
    /// hold. So the route column reads <c>miss</c> exactly where the game would draw the marker, and a body that
    /// starts failing changes its route and its hashes, which the diff sees. The reason goes to stderr: the
    /// compared stream stays count and hash lines only, and the exit code is 67 when any body failed to build.
    ///
    /// Line format: <c>[bodyhash-all] count=&lt;N&gt;</c> first (so a run that stops early is short by lines a gate
    /// can count), then <c>[bodyhash-all] &lt;id&gt; &lt;route&gt; &lt;recipeHash&gt; &lt;lod0&gt; &lt;lod1&gt; &lt;lod2&gt;</c>, sorted by
    /// id (ordinal), 16 hex digits each. Eight threads, as <c>bodies</c>: a build is independent of the thread
    /// count (creature spec 4.4), so the number changes when the work runs, never what it produces.
    /// </summary>
    private static int BodiesAll(string root, VisualRows rows)
    {
        BodyConfig? cfg;
        try
        {
            (cfg, var warning, _) = BodyConfig.Load(root);
            if (cfg is null) { Console.Error.WriteLine($"[bodyerror] config {warning}"); return ExitBodyFailure; }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[bodyerror] config {e.GetType().Name}: {e.Message}");
            return ExitBodyFailure;
        }

        var db = new EnemyDatabase();
        db.LoadFromFiles(root);
        UpdateLoader.LoadEnemyUpdates(root, db);
        var fixtures = BodyFixtures.Fixtures.Append(BodyFixtures.HoardKeeper)
                                   .Select(d => (Id: "fixture." + d.EnemyId, Def: d));
        var entries = db.Enemies.Select(kv => (Id: kv.Key, Def: kv.Value))
                                .Concat(fixtures)
                                .OrderBy(e => e.Id, StringComparer.Ordinal)
                                .ToList();
        // A duplicate id would print two lines a sorted diff could pair either way; refuse rather than print.
        var dup = entries.GroupBy(e => e.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) { Console.Error.WriteLine($"[bodyerror] duplicate id {dup.Key}"); return ExitBodyFailure; }

        var par = new ParallelOptions { MaxDegreeOfParallelism = 8 };
        var failed = 0;
        Console.Out.WriteLine($"[bodyhash-all] count={entries.Count}");
        foreach (var (id, def) in entries)
        {
            BodyRecipe recipe;
            try { recipe = BodyResolver.Resolve(def, cfg, rows); }
            catch (Exception e) { recipe = BodyResolver.Miss($"resolver: {e.GetType().Name}: {e.Message}", def); }

            if (!recipe.IsMiss)
            {
                try
                {
                    var lods = new BodyArrays[3];
                    for (var lod = 0; lod < 3; lod++) lods[lod] = BodyMesher.Build(recipe, cfg, lod, par);
                    BodyRig.Build(recipe, lods[0].Rest, cfg);
                    Console.Out.WriteLine($"[bodyhash-all] {id} {recipe.Route} {recipe.Hash:x16} " +
                                          $"{lods[0].ComputeHash():x16} {lods[1].ComputeHash():x16} {lods[2].ComputeHash():x16}");
                    continue;
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine($"[bodyerror] {id} build: {e.GetType().Name}: {e.Message}");
                    failed++;
                    recipe = BodyResolver.Miss($"build: {e.GetType().Name}: {e.Message}", def);
                }
            }
            else Console.Error.WriteLine($"[bodymiss] {id} {recipe.MissReason}");

            var miss = BodyMissMesh.Build(recipe.VisualSize).ComputeHash();
            Console.Out.WriteLine($"[bodyhash-all] {id} {recipe.Route} {recipe.Hash:x16} {miss:x16} {miss:x16} {miss:x16}");
        }
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    // =================================================================================================================
    // The people mode's registry (people spec 14.1.2.5, D180; F1b)
    // =================================================================================================================

    // WHY A REGISTRY. Until F1b, People() accepted only --threads and printed "[peopleerror] argument ... is not
    // --threads" for anything else (fact 174), so every later mode (armor-dump AR1b, held-dump WE2h, --legacy-bytes F2f,
    // --gear layered, --held composed, --fit none) would have edited this file, in parallel sandboxes whose merges refuse
    // a file outside their task's globs. Now each partial adds its sub-modes and flags through its own registration hook
    // (Program.People.Armor.cs, .Weapons.cs, .Details.cs), this file never changes for them, and a name registered twice
    // is refused when the registry is built: `people` then runs nothing and says which two owners claimed the name.
    // C# allows one implementation per partial method, so each partial has a hook of its own (the spec's single
    // `RegisterPeopleModes` is these three), each declared here and implemented in its file.
    static partial void RegisterPeopleModesArmor(PeopleModes modes);
    static partial void RegisterPeopleModesWeapons(PeopleModes modes);
    static partial void RegisterPeopleModesDetails(PeopleModes modes);

    /// <summary>The people mode's registry as this build ships it: the default <c>hash</c> sub-mode (the fixed
    /// [peoplehash] list, W1d through W2c), the <c>registry</c> self-check, the <c>--threads</c> flag, then each partial's
    /// own rows. Throws InvalidOperationException on a duplicate name.</summary>
    private static PeopleModes BuildPeopleModes()
    {
        var m = new PeopleModes();
        m.Mode(PeopleModes.DefaultMode, "Program.cs (W1d, S6, W2c)",
               "the fixed [peoplehash] list: the base bodies, the Planoman looks and one look per race (spec 10.1)", PeopleHash);
        m.Mode("registry", "Program.cs (F1b)",
               "the registry's own check: every registered sub-mode and flag, and a fixture duplicate that must be refused",
               PeopleRegistryCheck);
        // A mistyped argument must not quietly run the default: a "--thread 1" run that printed 8-thread hashes would
        // make the 1-against-8 comparison compare 8 with 8 and pass for the wrong reason. So a value is validated here,
        // and an unknown flag is refused by the parser, never ignored.
        m.Flag("--threads", "Program.cs (W1d)", "the mesher's MaxDegreeOfParallelism, n >= 1 (default 8)", "<n>",
               v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 1);
        m.Flag("--run-default", "Program.cs (F1b)",
               "registry only: also run the default [peoplehash] list with and without fixture registrations and compare every line",
               modes: new[] { "registry" });
        // Review-2 note N4: from here on a flag that applies to the default run must bring its own run, which REPLACES the
        // default run and prints its own [peoplehash] count line; nothing a partial registers can add a line to, or change
        // a line of, the default [peoplehash] list the gates compare (T84), until a cut-over (AR8, WE9) moves it on purpose.
        m.SealDefaultRun();
        RegisterPeopleModesArmor(m);
        RegisterPeopleModesWeapons(m);
        RegisterPeopleModesDetails(m);
        return m;
    }

    /// <summary>
    /// <c>people</c>: parses its arguments through the registry and runs the chosen sub-mode. A duplicate registration,
    /// an unknown sub-mode or flag, a flag that does not apply to the sub-mode, a missing or invalid value, or a stray
    /// positional argument is a <c>[peopleerror]</c> line and the usage exit (64), never a silently different run.
    /// </summary>
    private static int People(string root, VisualRows rows, string[] args)
    {
        PeopleModes modes;
        try { modes = BuildPeopleModes(); }
        catch (InvalidOperationException e)
        {
            Console.Error.WriteLine($"[peopleerror] registry {e.Message}");
            return ExitBadUsage;
        }
        if (!modes.TryParse(args, root, rows, out var run, out var error))
        {
            Console.Error.WriteLine($"[peopleerror] argument {error}");
            return Usage();
        }
        return run!.Runner(run);
    }

    /// <summary>
    /// <c>people registry</c> (F1b, D180): prints every registered sub-mode and flag with its owner, then proves the
    /// duplicate guard on a fixture: a scratch registry given one name twice must refuse the second, naming both
    /// owners (a registry that lets a second registration shadow the first would let two tracks claim one mode, and only
    /// one would ever run). Then review-2 note N4: fixture registrations leave the default run's runner and flags
    /// unchanged, a partial's flag on the default run without its own run is refused, a flag with its own run replaces the
    /// default run, and with <c>--run-default</c> the default [peoplehash] list is run under both registries and compared
    /// line for line. Exit 0 when every check holds, 68 otherwise.
    /// </summary>
    private static int PeopleRegistryCheck(PeopleRun run)
    {
        var modes = BuildPeopleModes();
        foreach (var r in modes.Modes)
            Console.Out.WriteLine($"[peoplemode] {r.Name}{(r.Name == PeopleModes.DefaultMode ? " (default)" : "")} owner={r.Owner}" +
                                  $"{(r.Positional ? " positional" : "")}: {r.Help}");
        foreach (var f in modes.Flags)
            Console.Out.WriteLine($"[peopleflag] {f.Name}{(f.Value is null ? "" : " " + f.Value)} owner={f.Owner} " +
                                  $"modes={(f.Modes is null ? "all" : string.Join(",", f.Modes))}: {f.Help}");
        var refused = new List<string>();
        foreach (var (kind, first, second) in new (string, Action<PeopleModes>, Action<PeopleModes>)[]
                 {
                     ("mode", r => r.Mode("slice", "armor (fixture)", "", _ => 0), r => r.Mode("slice", "weapons (fixture)", "", _ => 0)),
                     ("flag", r => r.Flag("--fit", "armor (fixture)", "", "<x>"), r => r.Flag("--fit", "weapons (fixture)", "", "<x>")),
                     ("mode against flag", r => r.Flag("--gear", "armor (fixture)", "", "<x>"), r => r.Mode("--gear", "weapons (fixture)", "", _ => 0)),
                 })
        {
            var fixture = new PeopleModes();
            first(fixture);
            try
            {
                second(fixture);
                Console.Out.WriteLine($"[peopleregistry] fixture duplicate {kind}: ACCEPTED (the guard is broken)");
            }
            catch (InvalidOperationException e)
            {
                // Refused, and the message names both owners, so the reader knows which two partials to reconcile.
                var named = e.Message.Contains("armor (fixture)", StringComparison.Ordinal)
                            && e.Message.Contains("weapons (fixture)", StringComparison.Ordinal);
                if (named) refused.Add(kind);
                Console.Out.WriteLine($"[peopleregistry] fixture duplicate {kind}: refused{(named ? "" : " WITHOUT NAMING BOTH OWNERS")} ({e.Message})");
            }
        }
        // Review-2 note N4: fixture registrations of every kind a partial may add (a sub-mode, a flag that owns its run, a
        // flag for that sub-mode only) leave the default run exactly as it was: the same runner and the same flags for
        // `people` and `people --threads 8`; and a partial's flag on the default run without a run of its own is refused.
        var withFixtures = BuildPeopleModes();
        withFixtures.Mode("fixture-dump", "armor (fixture)", "", _ => 0);
        withFixtures.Flag("--fixture-layered", "armor (fixture)", "", run: _ => 0);
        withFixtures.Flag("--fixture-only", "weapons (fixture)", "", modes: new[] { "fixture-dump" });
        var unchanged = 0;
        foreach (var args in new[] { Array.Empty<string>(), new[] { "--threads", "8" } })
        {
            var a = modes.TryParse(args, run.Root, run.Rows, out var plain, out _);
            var b = withFixtures.TryParse(args, run.Root, run.Rows, out var fixtured, out _);
            var same = a && b && plain!.Runner.Method == fixtured!.Runner.Method && plain.Mode.Name == fixtured.Mode.Name
                       && plain.Flags.OrderBy(kv => kv.Key).SequenceEqual(fixtured.Flags.OrderBy(kv => kv.Key));
            if (same) unchanged++;
            Console.Out.WriteLine($"[peopleregistry] default run 'people {string.Join(" ", args)}' with fixture registrations: " +
                                  (same ? "unchanged" : "CHANGED"));
        }
        var sealedOk = false;
        try { withFixtures.Flag("--fixture-adds-lines", "weapons (fixture)", "", modes: null); }
        catch (InvalidOperationException e)
        {
            sealedOk = true;
            Console.Out.WriteLine($"[peopleregistry] a partial's flag on the default run without its own run: refused ({e.Message})");
        }
        if (!sealedOk) Console.Out.WriteLine("[peopleregistry] a partial's flag on the default run without its own run: ACCEPTED (note N4 broken)");
        var replaced = withFixtures.TryParse(new[] { "--fixture-layered" }, run.Root, run.Rows, out var layered, out _)
                       && layered!.Runner.Method != ((Func<PeopleRun, int>)PeopleHash).Method;
        Console.Out.WriteLine($"[peopleregistry] a flag with its own run replaces the default run: {(replaced ? "yes" : "NO")}");
        var defaultOk = true;
        if (run.Has("--run-default"))
        {
            // The behavioural half: run the default list under both registries and compare every [peoplehash] line.
            static List<string> Hashes(Func<PeopleRun, int> runner, PeopleRun r)
            {
                var keep = Console.Out;
                var buffer = new StringWriter();
                Console.SetOut(buffer);
                try { runner(r); }
                finally { Console.SetOut(keep); }
                return buffer.ToString().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith("[peoplehash] ", StringComparison.Ordinal)).ToList();
            }
            modes.TryParse(Array.Empty<string>(), run.Root, run.Rows, out var p0, out _);
            withFixtures.TryParse(Array.Empty<string>(), run.Root, run.Rows, out var p1, out _);
            var h0 = Hashes(p0!.Runner, p0);
            var h1 = Hashes(p1!.Runner, p1);
            defaultOk = h0.Count > 1 && h0.SequenceEqual(h1);
            Console.Out.WriteLine($"[peopleregistry] default run executed twice: {h0.Count} and {h1.Count} [peoplehash] lines, " +
                                  $"{(defaultOk ? "byte-equal" : "DIFFERENT")} ({(h0.Count > 0 ? h0[0] : "none")})");
        }
        var ok = refused.Count == 3 && unchanged == 2 && sealedOk && replaced && defaultOk;
        Console.Out.WriteLine($"[peopleregistry] modes={modes.Modes.Count} flags={modes.Flags.Count} duplicate-fixtures-refused={refused.Count}/3 " +
                              $"RESULT {(ok ? "PASS" : "FAIL")}");
        return ok ? ExitOk : ExitRegistryBroken;
    }

    /// <summary>
    /// The people mode's sub-modes and flags (spec 14.1.2.5, D180). A sub-mode is the first argument when it does not
    /// start with "--" (none: <see cref="DefaultMode"/>); a flag is "--name", with one value when it declares one, and
    /// applies to the sub-modes it lists (null: every sub-mode). One namespace for both: a mode and a flag cannot share
    /// a name either. Registration order is kept, so the usage and the registry listing are stable.
    /// </summary>
    internal sealed class PeopleModes
    {
        public const string DefaultMode = "hash";

        public sealed record ModeRow(string Name, string Owner, string Help, Func<PeopleRun, int> Run, bool Positional);

        public sealed record FlagRow(string Name, string Owner, string Help, string? Value, Func<string, bool>? Valid,
                                     IReadOnlyList<string>? Modes, Func<PeopleRun, int>? Run);

        private bool _defaultSealed;

        /// <summary>Called once the core rows are in (review-2 note N4): any later flag that applies to the default sub-mode
        /// must own its run.</summary>
        public void SealDefaultRun() => _defaultSealed = true;

        private readonly List<ModeRow> _modes = new();
        private readonly List<FlagRow> _flags = new();

        public IReadOnlyList<ModeRow> Modes => _modes;
        public IReadOnlyList<FlagRow> Flags => _flags;

        /// <summary>Adds a sub-mode. <paramref name="positional"/>: it takes bare words after its name (WE2h's
        /// <c>held-dump compose us=...</c>); otherwise a bare word is an error.</summary>
        public void Mode(string name, string owner, string help, Func<PeopleRun, int> run, bool positional = false)
        {
            Claim(name, owner);
            _modes.Add(new ModeRow(name, owner, help, run, positional));
        }

        /// <summary>Adds a flag. <paramref name="value"/>: its value's name ("&lt;n&gt;") when it takes one, null for a
        /// switch; <paramref name="valid"/> checks the value; <paramref name="modes"/> lists the sub-modes it applies to
        /// (null: every sub-mode), so a flag given to a sub-mode that would ignore it is refused, not dropped.</summary>
        public void Flag(string name, string owner, string help, string? value = null, Func<string, bool>? valid = null,
                         IReadOnlyList<string>? modes = null, Func<PeopleRun, int>? run = null)
        {
            if (!name.StartsWith("--", StringComparison.Ordinal))
                throw new InvalidOperationException($"flag '{name}' (by {owner}) does not start with --");
            Claim(name, owner);
            if (_defaultSealed && run is null && (modes is null || modes.Contains(DefaultMode)))
                throw new InvalidOperationException($"flag '{name}' (by {owner}) would change the default [peoplehash] run: a partial's " +
                                                    "flag on the default run must own its run, printing its own count line (review-2 note N4)");
            _flags.Add(new FlagRow(name, owner, help, value, valid, modes, run));
        }

        private void Claim(string name, string owner)
        {
            var prior = _modes.FirstOrDefault(m => m.Name == name)?.Owner ?? _flags.FirstOrDefault(f => f.Name == name)?.Owner;
            if (prior is not null)
                throw new InvalidOperationException($"'{name}' is registered twice: by {prior} and by {owner} (spec 14.1.2.5: one name, one owner)");
        }

        /// <summary>Parses <paramref name="args"/> (what follows "people"). A later value of a repeated flag wins, as
        /// the old parser's did.</summary>
        public bool TryParse(string[] args, string root, VisualRows rows, out PeopleRun? run, out string error)
        {
            run = null;
            error = "";
            var i = 0;
            ModeRow? mode;
            if (args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal))
            {
                mode = _modes.FirstOrDefault(m => m.Name == args[0]);
                if (mode is null)
                {
                    error = $"'{args[0]}' is not a people sub-mode ({string.Join("|", _modes.Select(m => m.Name))}) or a flag";
                    return false;
                }
                i = 1;
            }
            else mode = _modes.First(m => m.Name == DefaultMode);
            var flags = new Dictionary<string, string?>(StringComparer.Ordinal);
            var words = new List<string>();
            for (; i < args.Length; i++)
            {
                var a = args[i];
                if (!a.StartsWith("--", StringComparison.Ordinal))
                {
                    if (!mode.Positional)
                    {
                        error = $"'{a}' is not a flag, and people {mode.Name} takes no other argument";
                        return false;
                    }
                    words.Add(a);
                    continue;
                }
                var flag = _flags.FirstOrDefault(f => f.Name == a);
                if (flag is null)
                {
                    error = $"'{a}' is not a people flag ({string.Join(", ", _flags.Select(f => f.Value is null ? f.Name : $"{f.Name} {f.Value}"))})";
                    return false;
                }
                if (flag.Modes is { } only && !only.Contains(mode.Name))
                {
                    error = $"'{a}' does not apply to people {mode.Name} (only {string.Join(", ", only)})";
                    return false;
                }
                if (flag.Value is null) { flags[a] = null; continue; }
                if (i + 1 >= args.Length || (flag.Valid is { } valid && !valid(args[i + 1])))
                {
                    error = $"'{a}' needs {flag.Value}: {flag.Help}" + (i + 1 < args.Length ? $" (got '{args[i + 1]}')" : "");
                    return false;
                }
                flags[a] = args[++i];
            }
            // A flag that owns its run replaces the sub-mode's run (note N4); two such flags in one run are ambiguous.
            var owning = _flags.Where(f => f.Run is not null && flags.ContainsKey(f.Name)).ToList();
            if (owning.Count > 1)
            {
                error = $"{string.Join(" and ", owning.Select(f => $"'{f.Name}'"))} each replace the run; give one";
                return false;
            }
            run = new PeopleRun { Root = root, Rows = rows, Mode = mode, Flags = flags, Words = words, Runner = owning.Count == 1 ? owning[0].Run! : mode.Run };
            return true;
        }

        /// <summary>The usage text's people part, from the registry.</summary>
        public string UsageText()
            => "people [" + string.Join("|", _modes.Select(m => m.Name)) + "] ["
               + string.Join("] [", _flags.Select(f => f.Value is null ? f.Name : $"{f.Name} {f.Value}")) + "]";
    }

    /// <summary>One parsed <c>people</c> run: the content, the rows, the sub-mode, its flags and its bare words.</summary>
    internal sealed class PeopleRun
    {
        public required string Root { get; init; }
        public required VisualRows Rows { get; init; }
        public required PeopleModes.ModeRow Mode { get; init; }
        /// <summary>What runs: the sub-mode's run, or the one flag given that owns its run (review-2 note N4).</summary>
        public required Func<PeopleRun, int> Runner { get; init; }
        public required IReadOnlyDictionary<string, string?> Flags { get; init; }
        public required IReadOnlyList<string> Words { get; init; }

        public bool Has(string flag) => Flags.ContainsKey(flag);

        public string? Value(string flag) => Flags.TryGetValue(flag, out var v) ? v : null;

        /// <summary>--threads, validated by the parser; 8, spec 13's count, when absent.</summary>
        public int Threads => Value("--threads") is { } t ? int.Parse(t, NumberStyles.Integer, CultureInfo.InvariantCulture) : 8;
    }

    // people (spec 13): the base body's build budget, 3 LODs, warm median of 3 - target 120 ms, gate 200 ms.
    private const double PeopleBuildTargetMs = 120;
    private const double PeopleBuildGateMs = 200;

    /// <summary>
    /// <c>people [hash] [--threads &lt;n&gt;]</c> (people spec 10.1, 13, task W1d; the registry's default sub-mode since
    /// F1b, its arguments parsed by <see cref="PeopleModes"/>): the people base bodies - 3 builds x 3 heads,
    /// <c>PeopleKit.BaseRecipe</c> exactly as the game and PeopleLab build them - each resolved, meshed at all three
    /// LODs, hashed and timed. Waves 2 and 3 append their looks and held items to the same fixed list (spec 10.1).
    ///
    /// Output: <c>[peoplehash] count=&lt;N&gt;</c> first (N is the length of the fixed list, so a run that prints nothing
    /// or stops early is short by lines a gate can count, T18), then per body
    /// <c>[peoplehash] &lt;name&gt; &lt;key:x16&gt; &lt;lod0MeshHash:x16&gt;</c>, a <c>[peoplebuild]</c> line (vertices per LOD
    /// against <c>budgets.lookVerts</c>, the warm median of three 3-LOD builds against spec 13's 120 / 200 ms, the
    /// LOD0 grid count and whether the body meshed on its build's lattice) and a
    /// <c>[peoplewarm] &lt;name&gt; passes=&lt;n&gt; steady=&lt;true|false&gt;</c> line. Only the hash
    /// lines are a determinism claim; the build and warm lines carry wall-clock times (fact 77), so a gate compares
    /// <c>grep '^\[peoplehash\] '</c> and reads the rest as measurements.
    ///
    /// THE KEY COLUMN of a base body is its recipe hash. A base body is not a look: it has no LookRecipe and so no
    /// MeshKey (spec 4.1) until LookAssembler (W2a) puts a look on it, and its recipe hash is the identity of exactly
    /// what was meshed - the build's row, the head, and for the long and square heads the build's lattice (spec 5.2
    /// item 5), which the canonical text carries. The look lines W2c appends print LookRecipe.MeshKey there.
    ///
    /// REVISION 3 (task S6, spec 10.1 and 13). The fixed list is, in this order: Planoman's 9 base bodies (their lines
    /// byte-for-byte what they were, names included, so the S7a capture still compares line for line); the 15 race base
    /// bodies, races in the kit's key order, each race's builds and heads in file order, named
    /// <c>base.&lt;race&gt;.&lt;build&gt;.&lt;head&gt;</c> with the recipe hash in the key column, as Planoman's; and, LAST, one
    /// look per race, <c>race.&lt;race&gt;</c>, with its MeshKey and the assembled LOD0 mesh hash (see <see cref="RaceLook"/>).
    /// Spec 10.1 puts the race looks "after the looks": W2c inserts the Planoman looks (<see cref="PlanomanLooks"/>: the
    /// shipped items, the shipped set, one look per family at every step, the role presets' variants) between the race
    /// bases and the race looks. One count line, N = 9 + 15 + the Planoman looks + 5. Beside the
    /// hash lines, spec 13's revision-3 measurement rows, never counted and never part of a determinism claim: the race
    /// bases' <c>[peoplebuild]</c> lines and their cold total (<c>[peoplebuild] bases cold-total</c>), one
    /// <c>[peoplepiece]</c> line per race feature piece (its 3-LOD warm build against the piece row's 25 / 60 ms) and three
    /// <c>[peoplelook]</c> lines, the heaviest race looks spec 13 names, against the 14,000 / 4,000 / 1,400 vertex budget
    /// with every name-feature part kept at LOD2 (D109; W2e gates them, S6 prints them).
    ///
    /// <c>--threads &lt;n&gt;</c> sets the mesher's MaxDegreeOfParallelism, here and for the lattice the long and square
    /// heads are meshed on (the <c>bodies</c> mode hard-codes 8, fact 85), and, from S6, for every piece and assembly of
    /// the race looks. The mesher is thread-count independent (CBS D34), so <c>--threads 1</c> and <c>--threads 8</c> must
    /// print identical hash lines (T18); that is the claim this argument exists to test, not a tuning knob. Default 8,
    /// the count spec 13's budget row names.
    ///
    /// THE TIMING DISCIPLINE is the <c>bodies</c> mode's, reused rather than restated (spec 13): the power-throttling
    /// opt-out first, the process-wide warm-up on the first body (tier-up of the mesher's hot loops), then every body
    /// warmed until two passes agree (<see cref="WarmUntilSteady"/>), then the median of three timed builds with all
    /// three printed. The lattice is measured once per build by the first base body that needs it and cached by the
    /// kit, so it is never inside a timed build: what is timed is the body's own three LODs, the cost spec 13 budgets.
    /// </summary>
    private static int PeopleHash(PeopleRun people)
    {
        var (root, rows, threads) = (people.Root, people.Rows, people.Threads);

        BodyConfig? cfg;
        KitCatalog? catalog;
        try
        {
            (cfg, var warning, _) = BodyConfig.Load(root);
            if (cfg is null) { Console.Out.WriteLine($"[peopleerror] creature-bodies config {warning}"); return ExitBodyFailure; }
            (catalog, var kitWarning, _) = KitCatalog.Load(root);
            if (catalog is null) { Console.Out.WriteLine($"[peopleerror] {KitCatalog.FileName} {kitWarning}"); return ExitBodyFailure; }
        }
        catch (Exception e)
        {
            Console.Out.WriteLine($"[peopleerror] config {e.GetType().Name}: {e.Message}");
            return ExitBodyFailure;
        }

        Console.Out.WriteLine($"[peopleqos] power-throttling {OptOutOfPowerThrottling()} threads={threads}");

        var par = new ParallelOptions { MaxDegreeOfParallelism = threads };
        var kit = new PeopleKit(catalog, cfg, rows, par);
        var budget = catalog.Budgets.LookVerts;
        // The fixed list, in the kit's canonical build and head order (spec 3.1.2), never a dictionary's order: the
        // order of the lines is part of what two processes must agree on. Revision 3 appends the other races' bases in
        // the races block's key order (a JSON object's order, which the catalog keeps as written) and each race's
        // builds and heads in file order, then one look per race (Planoman first, as the block lists it).
        var bases = PeopleKit.Builds.SelectMany(b => PeopleKit.Heads.Select(h => (Race: KitCatalog.Planoman, Build: b, Head: h,
                                                                                   Name: PeopleKit.BaseId(b, h)))).ToList();
        var races = catalog.Races.Where(kv => kv.Value.InvalidReason is null).Select(kv => kv.Key).ToList();
        if (!races.Contains(KitCatalog.Planoman)) races.Insert(0, KitCatalog.Planoman);
        foreach (var race in races.Where(r => r != KitCatalog.Planoman))
            foreach (var b in kit.BuildsOf(race))
                foreach (var h in kit.HeadsOf(race))
                    bases.Add((race, b, h, $"base.{race}.{b}.{h}"));
        // W2c (spec 10.1): the Planoman looks join the fixed list between the bases and the race looks. Their NAMES are
        // fixed here, before anything is meshed, from the kit and npc-looks.json alone, so the count line is printed
        // first and a look that later fails to build is a short line a gate can count, never a shorter list.
        var looks = PlanomanLooks(root, catalog);
        Console.Out.WriteLine($"[peoplehash] count={bases.Count + looks.Count + races.Count}");
        var failed = 0;
        var warmed = false;
        var coldRaceMs = 0.0;
        var raceBases = 0;
        foreach (var (race, build, head, name) in bases)
        {
            try
            {
                var recipe = kit.BaseRecipe(race, build, head, out var parseNotices);
                if (recipe.IsMiss)
                {
                    Console.Out.WriteLine($"[peopleerror] {name} MISS {recipe.MissReason}");
                    failed++;
                    continue;
                }
                if (!warmed)
                {
                    var warm = Stopwatch.StartNew();
                    for (var pass = 0; pass < 2 || warm.Elapsed.TotalMilliseconds < WarmMs; pass++)
                        for (var lod = 0; lod < 3; lod++) BodyMesher.Build(recipe, cfg, lod, par);
                    warmed = true;
                }
                var (passes, steady) = WarmUntilSteady(recipe, cfg, par);
                if (race != KitCatalog.Planoman)
                {
                    // Spec 13's "all 24 cold <= 0.5 s once": each race body's FIRST warm pass is its cold build in this
                    // process (the code is already tiered up by Planoman's bodies, so this is the meshing, not the JIT).
                    coldRaceMs += passes[0];
                    raceBases++;
                }
                var lods = new BodyArrays[3];
                var runs = new double[3];
                for (var run = 0; run < runs.Length; run++)
                {
                    var sw = Stopwatch.StartNew();
                    for (var lod = 0; lod < 3; lod++) lods[lod] = BodyMesher.Build(recipe, cfg, lod, par);
                    runs[run] = sw.Elapsed.TotalMilliseconds;
                }
                var ms = runs.OrderBy(x => x).ElementAt(runs.Length / 2);

                Console.Out.WriteLine($"[peoplehash] {name} {recipe.Hash:x16} {lods[0].ComputeHash():x16}");
                Console.Out.WriteLine(PeopleBuildLine(name, recipe, lods, budget, ms, runs, threads));
                var p = string.Join("/", passes.Select(x => x.ToString("0.0", CultureInfo.InvariantCulture)));
                var timed = runs[0] > ColdFactor * ms ? "FIRST-SLOW" : "warm";
                Console.Out.WriteLine($"[peoplewarm] {name} passes={passes.Count} steady={(steady ? "true" : "false")} ({p}) timed={timed}");
                foreach (var n in parseNotices.Concat(lods.SelectMany(l => l.Stats.Notices)).Distinct(StringComparer.Ordinal))
                    Console.Out.WriteLine($"[peoplenotice] {name} {n}");
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {name} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        if (raceBases > 0)
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[peoplebuild] bases cold-total {coldRaceMs:0.0}ms over {raceBases} race bodies (+ Planoman's 9 above); spec 13 target 500ms once, then disk-cached"));

        // The race looks need the whole look machinery (spec 4, 5.3-5.5): the six configs, the context, the piece
        // builder and the assembler, built here as PeopleLibrary.Open builds them for the game (the same constructors, the
        // same muted rule and slot codes), with this run's thread count. A failure is one error per race line, so the
        // count still names what is missing.
        PeopleProbe? probe = null;
        try
        {
            probe = PeopleProbe.Open(root, catalog, cfg, rows, kit, par);
        }
        catch (Exception e)
        {
            Console.Out.WriteLine($"[peopleerror] looks {e.GetType().Name}: {e.Message}");
        }
        foreach (var (name, compose) in looks)
        {
            try
            {
                if (probe is null) throw new InvalidOperationException("the look machinery did not open (see the line above)");
                var look = compose(probe);
                var arrays = probe.Assemble(look);
                Console.Out.WriteLine($"[peoplehash] {name} {look.MeshKey:x16} {arrays[0].ComputeHash():x16}");
                Console.Out.WriteLine(VertsLine("[peoplebuild]", name, arrays, budget) + $" build={look.Build} head={look.Head} pieces={look.Pieces.Count}");
                foreach (var n in look.Notices.Concat(arrays.SelectMany(a => a.Stats.Notices)).Distinct(StringComparer.Ordinal))
                    Console.Out.WriteLine($"[peoplenotice] {name} {n}");
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {name} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        foreach (var race in races)
        {
            var name = $"race.{race}";
            try
            {
                if (probe is null) throw new InvalidOperationException("the look machinery did not open (see the line above)");
                var look = RaceLook(probe.Ctx, race);
                var arrays = probe.Assemble(look);
                Console.Out.WriteLine($"[peoplehash] {name} {look.MeshKey:x16} {arrays[0].ComputeHash():x16}");
                Console.Out.WriteLine(VertsLine("[peoplebuild]", name, arrays, budget) + $" build={look.Build} head={look.Head} pieces={look.Pieces.Count}");
                foreach (var n in look.Notices.Concat(arrays.SelectMany(a => a.Stats.Notices)).Distinct(StringComparer.Ordinal))
                    Console.Out.WriteLine($"[peoplenotice] {name} {n}");
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {name} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        if (probe is not null) failed += RaceBudgetLines(probe, races, budget, threads);
        Console.Out.WriteLine($"people={bases.Count + looks.Count + races.Count} failed={failed}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    /// <summary>
    /// What a look needs besides its recipe (spec 5.5): the context every look function reads, and the builder and
    /// assembler the people pump uses, opened as <c>PeopleLibrary.Open</c> opens them (PeopleConfigs' one load path for
    /// the six files, the probe's own BodyConfig and KitCatalog so the base bodies above and the looks below are one
    /// kit, the recipes for D56's material hints). No disk cache: every mesh here is built in this process, so a stale
    /// file can never stand in for a hash this mode claims.
    /// </summary>
    private sealed class PeopleProbe
    {
        public required LookContext Ctx;
        public required PeopleKit Kit;
        public required PieceBuilder Builder;
        public required LookAssembler Assembler;
        public required BodyConfig Cfg;
        public required ParallelOptions Par;

        public static PeopleProbe Open(string root, KitCatalog catalog, BodyConfig cfg, VisualRows rows, PeopleKit kit, ParallelOptions par)
        {
            var set = PeopleConfigs.Load(root);
            if (set.Weapons is not { } weapons) throw new InvalidOperationException("weapon-models.json did not load: " + string.Join("; ", set.Warnings));
            var recipes = new RecipeDatabase();
            recipes.LoadFromFiles(root);
            var (ctx, _) = LookContext.Create(set.Gear, catalog, weapons, set.Palette, set.Npc, rows, WeaponFxConfig.Current, recipes, root);
            return new PeopleProbe
            {
                Ctx = ctx, Kit = kit, Cfg = cfg, Par = par,
                Builder = new PieceBuilder(kit, set.Palette, set.Npc.Muted),
                Assembler = new LookAssembler(catalog, cfg, set.Palette, set.Npc.Muted, set.Gear.SlotCodes, par),
            };
        }

        /// <summary>The look's base body and pieces meshed, then the three LODs assembled (PeopleLibrary.BuildLook's
        /// steps, without its caches).</summary>
        public BodyArrays[] Assemble(LookRecipe look)
        {
            var b = Assembler.MeshBase(Kit, look.Race, look.Build, look.Head);
            var pieces = look.Pieces.Select(p => Assembler.MeshPiece(Builder, look.Race, look.Build, look.Head, p, look.Muted)).ToArray();
            var arrays = new BodyArrays[3];
            for (var lod = 0; lod < 3; lod++) arrays[lod] = Assembler.Assemble(look, b, pieces, lod);
            return arrays;
        }
    }

    // CoreLookSteps (the reflection calls of LookOutfit.Finish and LookRace.WingYield, fact 160) and the Planoman-look
    // and role lines (PlanomanLooks, Preview, RoleLook) are in Program.People.Armor.cs since F1b: the armor track keeps
    // the reflection calls in step with LookOutfit.Finish (AR1b) and re-types the Planoman looks (AR8). The race lines
    // below still call CoreLookSteps; a partial class shares its members across files.

    /// <summary>A race's block for the look steps: null for Planoman (G restates nothing, D90), as LookRace.Block reads it.</summary>
    private static KitRace? BlockOf(KitCatalog kit, string race)
        => race != KitCatalog.Planoman && kit.Races.TryGetValue(race, out var r) && r.InvalidReason is null ? r : null;

    /// <summary>A race's own piece as a candidate (LookRace.Pieces' rule: its fixed material or "", no slot, no parameter).</summary>
    private static LookPiece RacePiece(KitCatalog kit, string id)
    {
        var kp = kit.Pieces.TryGetValue(id, out var p) ? p : throw new InvalidOperationException($"humanoid-kit.json has no piece '{id}'");
        return new LookPiece(id, kp.Material ?? "", kp.Layer, kp.Slot, kp.Surface, "", "");
    }

    /// <summary>Every piece id of every option of every detail layer of a race (".X" expanded).</summary>
    private static HashSet<string> FeatureIds(KitRace? block)
        => block is null ? new HashSet<string>(StringComparer.Ordinal)
            : block.Features.Values.SelectMany(l => l.Options.Values).SelectMany(ids => ids).SelectMany(KitCatalog.Expand).ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<LookPiece> OptionPieces(KitCatalog kit, KitRace? block, IReadOnlyDictionary<string, string>? chosen)
    {
        if (block is null) yield break;
        foreach (var (name, layer) in block.Features)
        {
            var option = chosen is not null && chosen.TryGetValue(name, out var c) ? c : layer.Default;
            if (!layer.Options.TryGetValue(option, out var ids)) throw new InvalidOperationException($"race '{block.Id}' layer '{name}' has no option '{option}'");
            foreach (var id in ids.SelectMany(KitCatalog.Expand)) yield return RacePiece(kit, id);
        }
    }

    /// <summary>The standard build where the race has one, else its first; and its first head (spec 4.4 revision 3).</summary>
    private static (string Build, string Head) PreviewIdentity(KitCatalog kit, string race)
    {
        var builds = RaceTree.BuildsOf(kit, race);
        return (builds.ContainsKey(PlayerLook.PreviewBuild) ? PlayerLook.PreviewBuild : builds.Keys.First(), RaceTree.HeadsOf(kit, race)[0]);
    }

    /// <summary>
    /// <c>race.&lt;race&gt;</c> (spec 10.1 revision 3): "standard build, default head and features, the resident preset,
    /// variant 0". Read as: the resident villager of variation index 0 on that race, through the preview's one door
    /// (NpcLook.For with NpcFacts.Race, D93: exactly what PEOPLE_RACE draws in play; Planoman leaves Race null, as every
    /// game path does), then re-dressed on the race's standard build, its first head and every detail layer's default
    /// (spec 4.4's preview identity), keeping the villager's gear, tones, hair and mute. The re-dress runs the drawn pieces
    /// through LookOutfit.Finish once more, which must be the identity on a finished look; that is CHECKED first on the
    /// villager's own build and head (its pieces' MeshText must come back unchanged), so a fit whose replacement is not
    /// idempotent stops this line instead of hashing a look the game never composes. The seed is the first
    /// "resident:&lt;i&gt;" whose variation index is 0 (BootLooks' rule) and the place a fixed word, so every machine draws
    /// the same villager.
    /// </summary>
    private static LookRecipe RaceLook(LookContext ctx, string race)
    {
        var kit = ctx.Kit;
        var npc = ctx.Npc;
        const string role = "resident";
        if (!npc.Presets.TryGetValue(role, out var preset)) throw new InvalidOperationException("npc-looks.json has no resident preset");
        string? WordFor(string source) => npc.RoleRules.FirstOrDefault(r => r.Source == source)?.Map.FirstOrDefault(kv => kv.Value == role).Key;
        var settlement = WordFor("settlementRole");
        var template = settlement is null ? WordFor("templateName") : null;
        var seed = Enumerable.Range(0, 400).Select(i => string.Create(CultureInfo.InvariantCulture, $"{role}:{i}"))
                       .First(s => LookHash.Pick(s + ":v", Math.Max(1, preset.Variants)) == 0);
        var other = race != KitCatalog.Planoman;
        var facts = new NpcFacts
        {
            Id = seed, LookSeed = seed, SettlementRole = settlement, TemplateName = template,
            Race = other ? race : null, Place = other ? "S6 Probe" : null,
        };
        var emblems = EmblemTable.Build(Array.Empty<string>(), Array.Empty<string>(), npc);
        var drawn = NpcLook.For(facts, ctx, emblems, devMarkersOn: false);
        if (drawn.Race != race) throw new InvalidOperationException($"the {role} preview came back {drawn.Race}: {string.Join("; ", drawn.Notices)}");

        static string Text(IEnumerable<LookPiece> ps) => string.Join(",", ps.Select(p => $"{p.PieceId}@{p.Material}#{p.EquipSlot}#{p.Param}"));
        var again = CoreLookSteps.Finish(drawn.Pieces.Select(p => p with { Param = "" }), race, drawn.Build, drawn.Head, ctx);
        if (Text(again) != Text(drawn.Pieces))
            throw new InvalidOperationException($"re-finishing the {race} {role} is not the identity ({Text(drawn.Pieces)} -> {Text(again)})");

        var block = BlockOf(kit, race);
        var options = FeatureIds(block);
        var (build, head) = PreviewIdentity(kit, race);
        var candidates = drawn.Pieces.Where(p => !options.Contains(p.PieceId)).Select(p => p with { Param = "" })
                                     .Concat(OptionPieces(kit, block, null));
        var finished = CoreLookSteps.Finish(candidates, race, build, head, ctx);
        var (wingOut, wingBack) = CoreLookSteps.WingYield(block, finished);
        return new LookRecipe
        {
            KitVersion = drawn.KitVersion, Race = race, Build = build, Head = head, SkinTone = drawn.SkinTone,
            AccentTone = drawn.AccentTone, HairTone = drawn.HairTone, UnderlayerTint = drawn.UnderlayerTint, Muted = drawn.Muted,
            ArmSplayDeg = drawn.ArmSplayDeg, WingOutDeg = wingOut, WingBackDeg = wingBack, Pieces = finished, Held = drawn.Held,
            Flair = drawn.Flair, Mark = drawn.Mark, DevMarker = drawn.DevMarker, Notices = drawn.Notices,
        };
    }

    // Spec 13's piece row: 3 LODs, warm - target 25 ms, gate 60 ms, hard stop 120 ms.
    private const double PieceBuildTargetMs = 25;
    private const double PieceBuildGateMs = 60;
    private const double PieceBuildStopMs = 120;

    /// <summary>
    /// Spec 13's two revision-3 rows S6 prints and W2e gates. (1) <c>[peoplepiece] &lt;race&gt;:&lt;piece&gt;</c>: every feature
    /// piece of every race (each layer's every option, and the always-worn pieces) built for the race's standard build
    /// and first head, alone on the bare body (its placement parameters from LookOutfit.Finish over that one piece, so a
    /// seated wing mount is seated on the skin), its recipe meshed at 3 LODs under the base bodies' discipline (warm
    /// until two passes agree, the median of three timed), against the piece row. (2) <c>[peoplelook]</c>: the three
    /// heaviest race looks spec 13 names - a Solteria with its wings, tails, mount and veil, a Versyn with plumes and
    /// the spined crest, a Nerrus with the spire crown - each in the robes family at step 3 (the scholar's chest, a
    /// D66 preview item through GearLook.For on the race, so the race's fit draws it), at the standard build, against
    /// the look budget, every name-feature part kept at LOD2 (D109). Printed, never failed on: a timing on a shared
    /// machine and an over-budget look are evidence for W2e; only an exception counts as a failure.
    /// </summary>
    private static int RaceBudgetLines(PeopleProbe probe, IReadOnlyList<string> races, IReadOnlyList<int> budget, int threads)
    {
        var kit = probe.Ctx.Kit;
        var failed = 0;
        foreach (var race in races.Where(r => r != KitCatalog.Planoman))
        {
            var block = BlockOf(kit, race)!;
            var (build, head) = PreviewIdentity(kit, race);
            var ids = block.Features.Values.SelectMany(l => l.Options.Values).SelectMany(x => x).Concat(block.Always)
                           .SelectMany(KitCatalog.Expand).Distinct(StringComparer.Ordinal).ToList();
            foreach (var id in ids)
            {
                var name = $"{race}:{id}";
                try
                {
                    var piece = CoreLookSteps.Finish(new[] { RacePiece(kit, id) }, race, build, head, probe.Ctx).Single();
                    var built = probe.Builder.Build(race, build, head, piece, false);
                    if (built.InvalidReason is not null) throw new InvalidOperationException($"invalid: {built.InvalidReason}");
                    var (passes, steady) = WarmUntilSteady(built.Recipe, probe.Cfg, probe.Par);
                    var lods = new BodyArrays[3];
                    var runs = new double[3];
                    for (var run = 0; run < runs.Length; run++)
                    {
                        var sw = Stopwatch.StartNew();
                        for (var lod = 0; lod < 3; lod++) lods[lod] = BodyMesher.Build(built.Recipe, probe.Cfg, lod, probe.Par);
                        runs[run] = sw.Elapsed.TotalMilliseconds;
                    }
                    var ms = runs.OrderBy(x => x).ElementAt(runs.Length / 2);
                    var verdict = ms <= PieceBuildTargetMs ? "ok" : ms <= PieceBuildGateMs ? "OVER-TARGET" : ms <= PieceBuildStopMs ? "OVER-GATE" : "OVER-HARDSTOP";
                    Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"[peoplepiece] {name} lod0 {lods[0].Stats.Verts} lod1 {lods[1].Stats.Verts} lod2 {lods[2].Stats.Verts} build {ms:0.0}ms (runs {string.Join("/", runs.Select(x => x.ToString("0.0", CultureInfo.InvariantCulture)))}) budget={verdict} passes={passes.Count} steady={(steady ? "true" : "false")} threads={threads} param={(piece.Param.Length == 0 ? "-" : piece.Param)}"));
                    foreach (var n in lods.SelectMany(l => l.Stats.Notices).Distinct(StringComparer.Ordinal))
                        Console.Out.WriteLine($"[peoplenotice] {name} {n}");
                }
                catch (Exception e)
                {
                    Console.Out.WriteLine($"[peopleerror] {name} {e.GetType().Name}: {e.Message}");
                    failed++;
                }
            }
        }

        // Spec 13's three heaviest race looks, each layer named; a race the kit does not hold is skipped with a line.
        var heavy = new (string Race, string Label, Dictionary<string, string> Features)[]
        {
            ("solteria", "wings+tails+mount+veil", new() { ["veil"] = "veil" }),
            ("versyn", "plumes+spined", new() { ["trailers"] = "plumes", ["crest"] = "spined" }),
            ("nerrus", "spire", new() { ["crown"] = "spire" }),
        };
        foreach (var (race, label, features) in heavy)
        {
            var name = $"look.{race}.{label}.robes3";
            try
            {
                if (BlockOf(kit, race) is not { } block)
                {
                    Console.Out.WriteLine($"[peoplelook] {name} skipped: the kit holds no valid race '{race}'");
                    continue;
                }
                var (build, head) = PreviewIdentity(kit, race);
                var material = kit.Families["chestplate"]["robes"].BaseMaterial is { } m && m != "item" ? m : probe.Ctx.Gear.PreviewDefaults.ItemMaterial;
                var robes = new EquipmentItem
                {
                    ItemId = $"preview:chestplate:robes:3:{material}", Name = "Preview robes (T3)", Tier = 3, Rarity = "common",
                    Slot = "chestplate", ItemType = "armor", Subtype = "robes", Tags = new List<string> { "robes" },
                };
                var gear = GearLook.For(robes, "chestplate", probe.Ctx, race);
                var candidates = OptionPieces(kit, block, features).Concat(block.Always.SelectMany(KitCatalog.Expand).Select(id => RacePiece(kit, id)))
                                                                   .Concat(gear.Pieces);
                var finished = CoreLookSteps.Finish(candidates, race, build, head, probe.Ctx);
                var (wingOut, wingBack) = CoreLookSteps.WingYield(block, finished);
                var look = new LookRecipe
                {
                    KitVersion = kit.KitVersion, Race = race, Build = build, Head = head, SkinTone = 0,
                    AccentTone = block.Tones is { AccentFrom: not "none" } t && t.Accent.Count > 0 ? 0 : -1,
                    HairTone = kit.Player.HairTone, UnderlayerTint = kit.Player.Underlayer, Muted = false,
                    ArmSplayDeg = gear.ArmSplayDeg + (float)block.RestSplayAddDeg, WingOutDeg = wingOut, WingBackDeg = wingBack,
                    Pieces = finished, Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = false, DevMarker = false,
                    Notices = gear.Notices,
                };
                var arrays = probe.Assemble(look);
                Console.Out.WriteLine(VertsLine("[peoplelook]", name, arrays, budget) + $" family={gear.Family} step={gear.Step} pieces={finished.Count}");
                foreach (var n in gear.Notices.Concat(arrays.SelectMany(a => a.Stats.Notices)).Distinct(StringComparer.Ordinal))
                    Console.Out.WriteLine($"[peoplenotice] {name} {n}");
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {name} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        return failed;
    }

    /// <summary><c>&lt;tag&gt; &lt;name&gt; lod0 &lt;v&gt;/&lt;budget&gt; lod1 ... lod2 ... verts=ok|OVER</c> for an assembled look.</summary>
    private static string VertsLine(string tag, string name, BodyArrays[] lods, IReadOnlyList<int> budget)
    {
        var verts = string.Join(" ", lods.Select((l, i) => $"lod{i} {l.Stats.Verts}/{(i < budget.Count ? budget[i] : 0)}"));
        var over = lods.Select((l, i) => i < budget.Count && l.Stats.Verts > budget[i]).Any(x => x);
        return $"{tag} {name} {verts} verts={(over ? "OVER" : "ok")}";
    }

    /// <summary>
    /// <c>[peoplebuild] &lt;name&gt; route=... lod0 &lt;v&gt;/&lt;budget&gt; lod1 ... lod2 ... verts=ok|OVER build &lt;ms&gt;ms
    /// (runs a/b/c) budget=ok|OVER-TARGET|OVER-GATE threads=&lt;n&gt; grid0=&lt;n&gt; piece-mode=&lt;yes|no&gt;</c>. Every
    /// verdict is printed and none fails the run: the exit code is about the bodies, and a timing on a shared machine
    /// is evidence the gate reads against spec 13 (the <c>bodies</c> mode's posture).
    /// </summary>
    private static string PeopleBuildLine(string name, BodyRecipe r, BodyArrays[] lods, IReadOnlyList<int> budget,
                                          double ms, double[] runs, int threads)
    {
        static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
        var verts = string.Join(" ", lods.Select((l, i) => $"lod{i} {l.Stats.Verts}/{(i < budget.Count ? budget[i] : 0)}"));
        var over = lods.Select((l, i) => i < budget.Count && l.Stats.Verts > budget[i]).Any(x => x);
        var timing = ms <= PeopleBuildTargetMs ? "ok" : ms <= PeopleBuildGateMs ? "OVER-TARGET" : "OVER-GATE";
        return $"[peoplebuild] {name} route={r.Route} {verts} verts={(over ? "OVER" : "ok")} " +
               $"build {N(ms, "0.0")}ms (runs {string.Join("/", runs.Select(x => N(x, "0.0")))}) budget={timing} " +
               $"threads={threads} grid0={lods[0].Stats.Grid} piece-mode={(r.PieceCells is null ? "no" : "yes")}";
    }

    /// <summary>
    /// Untimed 3-LOD builds of one species until the last two agree (Agree): at least MinWarmPasses, at most
    /// MaxWarmPasses. Returns every pass's milliseconds and whether it stopped on agreement (true) or on the cap.
    /// The rule is fixed, so the probe always does the same thing; how many passes it takes depends on the
    /// machine, which is why the passes are printed. A build is pure (spec 4.4), so warming never moves a hash.
    /// </summary>
    private static (List<double> Passes, bool Steady) WarmUntilSteady(BodyRecipe recipe, BodyConfig cfg, ParallelOptions par)
    {
        var passes = new List<double>(MaxWarmPasses);
        while (passes.Count < MaxWarmPasses)
        {
            var sw = Stopwatch.StartNew();
            for (var lod = 0; lod < 3; lod++) BodyMesher.Build(recipe, cfg, lod, par);
            passes.Add(sw.Elapsed.TotalMilliseconds);
            if (passes.Count >= MinWarmPasses && Agree(passes[^1], passes[^2])) return (passes, true);
        }
        return (passes, false);
    }

    private static bool Agree(double a, double b) => Math.Abs(a - b) <= Math.Max(SteadyFrac * Math.Min(a, b), SteadyMs);

    /// <summary>
    /// <c>[bodywarm] &lt;id&gt; passes N (ms/ms/...) steady|CAP timed=warm|FIRST-SLOW</c>: how the species' warm-up
    /// stopped, and whether its timed runs still show a cold first build. Like budget=, it is printed and never
    /// fails the run: the exit code is about the bodies, and a timing on a shared machine is evidence to read.
    /// </summary>
    private static string WarmLine(string id, List<double> passes, bool steady, double[] runs, double median)
    {
        var p = string.Join("/", passes.Select(x => x.ToString("0.0", CultureInfo.InvariantCulture)));
        var timed = runs[0] > ColdFactor * median ? "FIRST-SLOW" : "warm";
        return $"[bodywarm] {id} passes {passes.Count} ({p}) {(steady ? "steady" : "CAP")} timed={timed}";
    }

    /// <summary>
    /// Asks Windows not to throttle this process's execution speed (EcoQoS), so the timed builds run on the tier
    /// a foreground game gets for the whole run. Returns what the [bodyqos] line prints: "off"; "unchanged
    /// (error N)" when the call failed, so the readings are exposed to the demotion and the line says so; or "n/a"
    /// off Windows, where there is no such policy to opt out of.
    /// </summary>
    private static string OptOutOfPowerThrottling()
    {
        if (!OperatingSystem.IsWindows()) return "n/a";
        var state = new PowerThrottlingState
        {
            Version = PowerThrottlingCurrentVersion,
            ControlMask = PowerThrottlingExecutionSpeed,   // this process decides its execution-speed policy...
            StateMask = 0,                                  // ...and the decision is: not throttled
        };
        using var self = Process.GetCurrentProcess();
        return SetProcessInformation(self.Handle, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>())
            ? "off"
            : $"unchanged (error {Marshal.GetLastWin32Error()})";
    }

    // processthreadsapi.h: PROCESS_INFORMATION_CLASS.ProcessPowerThrottling, PROCESS_POWER_THROTTLING_STATE and its
    // two constants. Windows 10 1709 and later; on an older Windows the call fails and [bodyqos] says so.
    private const int ProcessPowerThrottling = 4;
    private const uint PowerThrottlingCurrentVersion = 1;
    private const uint PowerThrottlingExecutionSpeed = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int informationClass, ref PowerThrottlingState information, uint size);

    /// <summary>Spec 8's build line, less the rig's crouch and stance when the rig cannot be built here.</summary>
    private static string BuildLine(string id, BodyRecipe r, BodyConfig cfg, BodyArrays[] lods, double ms, double[] runs)
    {
        static string K(int n) => (n / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "k";
        static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
        var s0 = lods[0].Stats;
        string rig;
        try
        {
            var b = BodyRig.Build(r, lods[0].Rest, cfg);
            rig = $"crouch {N(b.LegLength > 0 ? b.Crouch / b.LegLength : 0, "0.000")} stance {N(b.StanceStrain, "0.00")}{(b.CrouchFound ? "" : " NOSLACK")}";
        }
        catch (Exception e)
        {
            rig = $"rig=error:{e.GetType().Name}";
        }
        var budget = ms <= 200.0 ? "ok" : ms <= 400.0 ? "OVER-GATE" : "OVER-HARDSTOP";
        var reach = s0.ReachHb > cfg.Caps.ReachHurtbox ? " OVER" : "";
        var clamps = s0.Clamps.Count == 0 ? "none" : string.Join(";", s0.Clamps);
        return $"[body] {id} plan={r.Plan}/{r.Stance} route={r.Route} lod0 {K(s0.Verts)}/{K(s0.Tris)} v/t (grid {s0.Grid}) " +
               $"lod1 {K(lods[1].Stats.Verts)} lod2 {K(lods[2].Stats.Verts)} parts mass{s0.MassParts}/detail{s0.DetailParts}" +
               $"{(s0.FlameParts > 0 ? $"/flame{s0.FlameParts}" : "")} joints{s0.Joints} build {N(ms, "0.0")}ms (runs {string.Join("/", runs.Select(x => N(x, "0.0")))}) budget={budget} " +
               $"hash={r.Hash:x16} apex {N(s0.ApexVS, "0.00")}VS reach {N(s0.ReachHb, "0.00")}hb{reach} {rig} clamps {clamps} " +
               $"rim {N(lods[0].Rest.Rim, "0.00")}";
    }
}
