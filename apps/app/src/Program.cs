using System;

namespace SessionInsights.App;

internal static class Program
{
    // Everything that can be tested lives in Entry and StartPath; StartHost wires the start verb to the real process facts.
    private static int Main(string[] args) => Entry.Run(args, Console.Out, StartHost.Run);
}
