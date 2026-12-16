using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// A BIND TO AN ANCHOR NOTHING PUBLISHES IS COUNTED, NOT SILENTLY DROPPED.
///
/// This is the failure mode the whole modular-visual system keeps re-shipping: a decorator that
/// simply is not there. No error, no missing-shape, nothing to notice - the effect just draws with
/// one channel fewer than it was written with, and the only way anyone finds out is by knowing what
/// it was supposed to look like. Stats.Unbound and the warning beside it are the fix, and this is
/// what proves the fix is wired.
///
/// It runs OUT OF PROCESS, and that is not a workaround - it is what the test is about. The warning
/// is GD.PushWarning, which outside the engine does not throw: it dies inside
/// ProjectSettings.LocalizePath's static constructor with an AccessViolationException that managed
/// code is not permitted to catch, taking the host with it. So the experiment is run in a process of
/// its own, on two specs identical except for one anchor NAME, and the difference in their fates is
/// the evidence: the miss and the warning sit on the same branch, so a death on the second run is
/// proof that the branch was taken - and a clean exit on the first is proof the death was not
/// something else.
/// </summary>
public class UnboundBindTests
{
    [Fact]
    public void ABindToAPublishedAnchorBuildsCleanly()
    {
        var r = Probe.Run("bound");
        Assert.False(r.Crashed, $"binding to RIM - an anchor a Circle does publish - should not fault.\n{r.Report}");
        Assert.Equal(0, r.ExitCode);
        Assert.True(r.Printed("unbound=0"), $"expected a clean bind count.\n{r.Report}");
        Assert.True(r.Printed("curves=6"),
            $"the control spec should draw its root plus five decorators.\n{r.Report}");
    }

    [Fact]
    public void ABindToAnUnpublishedAnchorTakesTheCountedBranch()
    {
        var control = Probe.Run("bound");
        Assert.False(control.Crashed, $"the control run faulted, so nothing below is interpretable.\n{control.Report}");

        var miss = Probe.Run("unbound");

        // It got as far as the build - so the difference between the runs is the anchor name and
        // nothing about the environment.
        Assert.True(miss.Printed("reached-build"), $"the miss run never reached Assembler.Build.\n{miss.Report}");

        // And then it took the branch that counts the miss and warns about it. If the bind were
        // still being silently dropped, this run would have finished exactly like the control.
        Assert.True(miss.Crashed,
            "a bind to an anchor no generator publishes completed silently: Stats.Unbound is not being " +
            $"incremented and no warning is being raised.\n{miss.Report}");
        Assert.False(miss.Printed("unbound="), $"the miss run should not have reached its own summary line.\n{miss.Report}");
        Assert.Contains("PushWarning", miss.StdErr, StringComparison.Ordinal);
    }
}
