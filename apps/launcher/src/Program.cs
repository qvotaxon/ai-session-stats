using System;

namespace SessionInsights.Open;

internal static class Program
{
    // Everything that can be tested lives in ClickPath; ClickHost wires it to the real process facts.
    private static int Main(string[] args) =>
        ClickHost.Run(args, ClickHost.ReadRawCommandLine(), Environment.ProcessPath ?? string.Empty);
}
