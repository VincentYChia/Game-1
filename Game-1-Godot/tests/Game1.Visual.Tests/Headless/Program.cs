using System.Diagnostics;
using System.Globalization;
using Game1.Core.Combat;
using Game1.Core.Content;
using Game1.Core.Data;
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
            _ => Usage(),
        };
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: <bound|unbound|skills|bodies>");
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
    /// gate 200 ms, hard stop 400 ms). The mesh hash is LOD0's (spec 4.4). Hashes are 16 hex digits.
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
                // state (confirmed with DOTNET_TieredCompilation=0: 85 ms every run). Then the median of three
                // timed builds, with all three printed: the budget of spec 8 is the build's cost, and one sample on
                // a shared machine is noise in either direction.
                if (!warmed)
                {
                    var warm = Stopwatch.StartNew();
                    for (var pass = 0; pass < 2 || warm.Elapsed.TotalMilliseconds < WarmMs; pass++)
                        for (var lod = 0; lod < 3; lod++) BodyMesher.Build(recipe, cfg, lod, par);
                    warmed = true;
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

                Console.Out.WriteLine($"[bodyhash] {id} {recipe.Hash:x16} {lods[0].ComputeHash():x16}");
                Console.Out.WriteLine(BuildLine(id, recipe, cfg, lods, ms, runs));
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
