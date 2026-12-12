using System;
using System.Diagnostics;
using System.IO;

namespace SessionInsights.Open;

// Hands one validated link to the protocol entry point. Shows nothing, reads no token, makes no request and writes
// nothing; any rejected input, or a missing entry point, does nothing and returns a non-zero exit code.
internal sealed class Launcher(Func<string, bool> fileExists, Action<ProcessStartInfo> start, string systemDirectory, string tempPath)
{
    private const int Done = 0;
    private const int Refused = 1;

    public int Run(string[] args, string rawCommandLine, string ownPath)
    {
        if (args.Length != 1 || !RawCommandLine.TryGetLink(rawCommandLine, ownPath, out var link))
        {
            return Refused;
        }

        if (!string.Equals(args[0], link, StringComparison.Ordinal) || !LinkRule.IsValid(link))
        {
            return Refused;
        }

        // The app folder is the folder of this executable, never anything the link or the environment says.
        var appFolder = Path.GetDirectoryName(ownPath);
        if (string.IsNullOrEmpty(appFolder))
        {
            return Refused;
        }

        var entryPoint = Path.Combine(appFolder, "open-session-insights.ps1");
        if (!fileExists(entryPoint))
        {
            return Refused;
        }

        var startInfo = new ProcessStartInfo(Path.Combine(systemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            // The updater moves the app folder, so the child must not sit in it.
            WorkingDirectory = tempPath,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", entryPoint, link })
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            start(startInfo);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return Refused;
        }

        return Done;
    }
}
