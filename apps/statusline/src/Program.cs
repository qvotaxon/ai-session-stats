using System;
using System.Threading;

namespace SessionInsights.StatusLine;

internal static class Program
{
    private const int WatchdogMilliseconds = 5000;
    private const int WatchdogExitCode = 3;

    // Everything that can be tested lives in HookHost and its rules. The watchdog ends a run whose stdin never closes, so a
    // hung pipe cannot hold the app folder: Claude Code cancels stale runs itself, but not every host does.
    private static int Main(string[] args)
    {
        using var watchdog = new Timer(_ => Environment.Exit(WatchdogExitCode), null, WatchdogMilliseconds, Timeout.Infinite);
        try
        {
            return HookHost.Run(
                args,
                System.Console.OpenStandardInput(),
                Environment.GetEnvironmentVariable,
                () => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                TimeProvider.System,
                new DiskAllowanceFiles(),
                Environment.ProcessId);
        }
        catch (Exception)
        {
            return 1;
        }
    }
}
