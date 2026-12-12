using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SessionInsights.Open;

internal static class Program
{
    // Everything that can be tested lives in Launcher; Main only hands it the real process facts.
    private static int Main(string[] args) =>
        new Launcher(File.Exists, StartDetached, Environment.SystemDirectory, Path.GetTempPath())
            .Run(args, ReadRawCommandLine(), Environment.ProcessPath ?? string.Empty);

    // Environment.CommandLine is rebuilt from the parsed arguments (no quotes, and the dll path for an apphost), so the
    // raw line the process was created with is read from Windows itself.
    private static string ReadRawCommandLine() => Marshal.PtrToStringUni(GetCommandLineW()) ?? string.Empty;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCommandLineW();

    // The child is never waited for and never read from: the handle is released at once.
    private static void StartDetached(ProcessStartInfo startInfo) => Process.Start(startInfo)?.Dispose();
}
