using System.Diagnostics;
using Game1.Core.Content;
using Game1.Core.Data;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// The two things every test in this suite has to agree about before it can run: where the shipped
/// content is, and how to reach the assertions that cannot be made in-process.
///
/// The content guard is not ceremony. Assembler.Build colours its geometry through VisualTheme, and
/// VisualTheme answers a MISSING rows file with GD.PushWarning - which outside the engine is an
/// uncatchable AccessViolationException that takes the whole test host down (verified: the process
/// dies inside ProjectSettings.LocalizePath's static constructor). A misconfigured content root would
/// therefore not fail a test, it would kill the run mid-collection and report nothing. Checking the
/// rows load with Core's own loader FIRST - which cannot call GD at all, it lives in Game1.Core -
/// turns that into an ordinary red test with a readable message.
/// </summary>
internal static class Env
{
    private static readonly object Gate = new();
    private static string? _root;
    private static VisualRows? _rows;

    /// <summary>The shipped content root, proven to carry a parseable visual-rows.json.</summary>
    internal static string Root
    {
        get { Require(); return _root!; }
    }

    /// <summary>The shipped rows, loaded independently of VisualTheme's cache.</summary>
    internal static VisualRows Rows
    {
        get { Require(); return _rows!; }
    }

    /// <summary>
    /// Call before anything that can reach VisualTheme - which is every Assembler.Build, since the
    /// assembler stamps a colour on every curve it keeps.
    /// </summary>
    internal static void Require()
    {
        lock (Gate)
        {
            if (_rows is not null) return;
            var root = ContentPaths.TryGetContentRoot();
            Assert.True(root is not null,
                "no content root: set GAME1_CONTENT_ROOT or run from inside the repo tree. " +
                "Building any spec without one would kill the test host, not fail a test.");
            var rows = new VisualRows();
            rows.Load(root!);
            Assert.True(rows.Loaded, $"visual-rows.json did not load from {root}");
            Assert.True(rows.ShapesLoaded,
                "visual-rows.json carried no shapes block; the geometry under test would be running " +
                "on built-in defaults rather than on shipped data");
            _root = root;
            _rows = rows;
        }
    }
}

/// <summary>The outcome of one out-of-process probe: what it printed, and how it ended.</summary>
internal sealed record ProbeResult(int ExitCode, string StdOut, string StdErr, bool Crashed)
{
    internal bool Printed(string fragment) => StdOut.Contains(fragment, StringComparison.Ordinal);

    internal string Report => $"exit={ExitCode} crashed={Crashed}\n--- stdout ---\n{StdOut}\n--- stderr ---\n{StdErr}";
}

/// <summary>
/// Runs the sibling Headless project, which holds the SAME linked sources in a process of its own.
///
/// It exists because the single most valuable claim available here - "a bind to an anchor nothing
/// publishes is COUNTED, not silently dropped" - ends in GD.PushWarning, and that call does not
/// throw outside the engine: it dies with an AccessViolationException that managed code is not
/// allowed to catch. Asserting on it in-process would take the test host with it. Reading the
/// outcome from an exit code is the honest way to test an uncatchable fault, and it leaves the
/// source alone - the warning is exactly what makes the failure loud in a play session, so removing
/// it to suit a test would trade a real diagnostic for a convenient one.
/// </summary>
internal static class Probe
{
    private static readonly Lazy<string> ExePath = new(Locate);

    /// <summary>
    /// A crash is not an exit code on Windows: the process ends with the SEH status itself
    /// (0xC0000005 for an access violation, which .NET surfaces as a negative int). Anything that is
    /// neither one of the program's own documented codes nor zero is treated as a death, so this
    /// still reads correctly if a future runtime reports the fault differently.
    /// </summary>
    private static bool LooksLikeCrash(int code) => code is not (0 or 64 or 65 or 66);

    internal static ProbeResult Run(string mode)
    {
        var psi = new ProcessStartInfo(ExePath.Value)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(ExePath.Value)!,
        };
        psi.ArgumentList.Add(mode);

        using var p = Process.Start(psi);
        Assert.True(p is not null, $"could not start the headless probe at {ExePath.Value}");
        var stdout = p!.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(120_000), "the headless probe hung; it is a one-shot program and must not block");
        return new ProbeResult(p.ExitCode, stdout, stderr, LooksLikeCrash(p.ExitCode));
    }

    /// <summary>
    /// The probe is built by an MSBuild target in this project rather than referenced, because a
    /// ProjectReference would put a SECOND definition of Assembler / VisualSpec / Scaffold in scope
    /// and every use of them here would become ambiguous. So it is found on disk instead: walk up to
    /// this test project's directory and take the newest build of the probe under it.
    /// </summary>
    private static string Locate()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !string.Equals(dir.Name, "Game1.Visual.Tests", StringComparison.OrdinalIgnoreCase))
            dir = dir.Parent;
        Assert.True(dir is not null, $"could not find the test project directory above {AppContext.BaseDirectory}");

        var probeRoot = Path.Combine(dir!.FullName, "Headless", "bin");
        Assert.True(Directory.Exists(probeRoot),
            $"the headless probe has never been built ({probeRoot} does not exist). " +
            "It is built by this project's BuildHeadlessProbe target - build the test project, do not run a stale bin.");

        var candidates = Directory.GetFiles(probeRoot, "Game1.Visual.Headless.exe", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(probeRoot, "Game1.Visual.Headless", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}ref{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();
        Assert.True(candidates.Count > 0, $"no headless probe executable under {probeRoot}");
        return candidates[0];
    }
}
