using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Game1.Core.Combat;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;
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
public static class Program
{
    private const int ExitOk = 0;
    private const int ExitBadUsage = 64;
    private const int ExitNoContent = 65;
    private const int ExitUnboundFound = 66;
    private const int ExitBodyFailure = 67;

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
        Console.Error.WriteLine("usage: <bound|unbound|skills|bodies|bodies-all|people [--threads <n>]>");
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

    // people (spec 13): the base body's build budget, 3 LODs, warm median of 3 - target 120 ms, gate 200 ms.
    private const double PeopleBuildTargetMs = 120;
    private const double PeopleBuildGateMs = 200;

    /// <summary>
    /// <c>people [--threads &lt;n&gt;]</c> (people spec 10.1, 13, task W1d): the people base bodies - 3 builds x 3 heads,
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
    /// <c>--threads &lt;n&gt;</c> sets the mesher's MaxDegreeOfParallelism, here and for the lattice the long and square
    /// heads are meshed on (the <c>bodies</c> mode hard-codes 8, fact 85). The mesher is thread-count independent
    /// (CBS D34), so <c>--threads 1</c> and <c>--threads 8</c> must print identical hash lines (T18); that is the claim
    /// this argument exists to test, not a tuning knob. Default 8, the count spec 13's budget row names.
    ///
    /// THE TIMING DISCIPLINE is the <c>bodies</c> mode's, reused rather than restated (spec 13): the power-throttling
    /// opt-out first, the process-wide warm-up on the first body (tier-up of the mesher's hot loops), then every body
    /// warmed until two passes agree (<see cref="WarmUntilSteady"/>), then the median of three timed builds with all
    /// three printed. The lattice is measured once per build by the first base body that needs it and cached by the
    /// kit, so it is never inside a timed build: what is timed is the body's own three LODs, the cost spec 13 budgets.
    /// </summary>
    private static int People(string root, VisualRows rows, string[] args)
    {
        var threads = 8;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--threads" && i + 1 < args.Length
                && int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 1)
            {
                threads = n;
                i++;
                continue;
            }
            // A mistyped argument must not quietly run the default: a "--thread 1" run that printed 8-thread hashes
            // would make the 1-against-8 comparison compare 8 with 8 and pass for the wrong reason.
            Console.Error.WriteLine($"[peopleerror] argument '{args[i]}' is not --threads <n> with n >= 1");
            return Usage();
        }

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
        // order of the lines is part of what two processes must agree on.
        var list = PeopleKit.Builds.SelectMany(b => PeopleKit.Heads.Select(h => (Build: b, Head: h))).ToList();
        Console.Out.WriteLine($"[peoplehash] count={list.Count}");
        var failed = 0;
        var warmed = false;
        foreach (var (build, head) in list)
        {
            var name = PeopleKit.BaseId(build, head);
            try
            {
                var recipe = kit.BaseRecipe(build, head, out var parseNotices);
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
        Console.Out.WriteLine($"people={list.Count} failed={failed}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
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
