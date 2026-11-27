using System.Runtime.CompilerServices;

namespace Grove.Core.Tests;

internal static class TestSetup
{
    /// <summary>Keeps tests from writing into the real %LOCALAPPDATA%\Grove\grove.log.</summary>
    [ModuleInitializer]
    internal static void RedirectLog() =>
        GroveLog.FilePath = Path.Combine(Path.GetTempPath(), "grove-tests", "grove-test.log");
}
