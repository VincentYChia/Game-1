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
            _ => Usage(),
        };
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: <bound|unbound|skills>");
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
}
