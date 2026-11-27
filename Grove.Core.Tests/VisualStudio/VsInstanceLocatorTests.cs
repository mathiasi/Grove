using System.Diagnostics;
using Grove.Core.VisualStudio;

namespace Grove.Core.Tests.VisualStudio;

/// <summary>
/// Reads (never activates) running Visual Studio instances. Skipped when VS is not running, since a
/// realistic test would need a VS instance with a known solution open.
/// </summary>
public class VsInstanceLocatorTests
{
    [Fact]
    public void Finds_open_solutions_of_running_visual_studio_instances()
    {
        var devenv = Process.GetProcessesByName("devenv");
        Assert.SkipWhen(devenv.Length == 0, "Visual Studio is not running.");

        var running = VsInstanceLocator.FindRunning();

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, running.Select(r => $"{r.ProcessId}: {r.SolutionPath} (hwnd {r.MainWindow})")));
        Assert.All(running, r =>
        {
            Assert.Contains(devenv, p => p.Id == r.ProcessId);
            Assert.True(File.Exists(r.SolutionPath), r.SolutionPath);
            Assert.NotEqual(0, r.MainWindow);
        });
        Assert.NotEmpty(running);

        var first = running[0];
        Assert.Equal(first, VsInstanceLocator.Find(first.SolutionPath.ToUpperInvariant()));
        Assert.Null(VsInstanceLocator.Find(@"C:\definitely\not\open.sln"));
    }

    [Fact]
    public void Activate_ignores_invalid_windows()
    {
        Assert.False(VsInstanceLocator.Activate(0));
        Assert.False(VsInstanceLocator.Activate(unchecked((nint)0x7FFFFFF0)));
    }
}
