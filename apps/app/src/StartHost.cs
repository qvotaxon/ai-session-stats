using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using SessionInsights.Desktop;

namespace SessionInsights.App;

// The real facts behind the start verb: the native listener lookup, the loopback health probe, the token file, the task
// start through schtasks.exe and the browser start. Nothing here writes a file, a log or the console.
internal static class StartHost
{
    private static readonly Uri HealthAddress = new($"http://{DashboardRoute.Host}:{DashboardRoute.Port}/health");
    private static readonly TimeSpan TaskStartLimit = TimeSpan.FromSeconds(30);

    public static int Run()
    {
        try
        {
            // The shortcut's working directory is the app folder, and a process whose working directory is inside a folder
            // keeps the updater from moving it, for the whole wait.
            LeaveAppFolder();

            var ownPath = Environment.ProcessPath;
            var appFolder = string.IsNullOrEmpty(ownPath) ? null : Path.GetDirectoryName(ownPath);
            if (string.IsNullOrEmpty(appFolder))
            {
                return Verbs.Failed;
            }

            return new StartPath(CreateSeams(appFolder), appFolder).Run();
        }
        catch (Exception)
        {
            // No exception leaves the process: an unhandled failure would put the address, with the token in it, into the
            // Application event log.
            return Verbs.Failed;
        }
    }

    // The working directory moves to the temp folder. The update must stay free to move the app folder.
    internal static void LeaveAppFolder() => Environment.CurrentDirectory = Path.GetTempPath();

    // The listener reader the start path uses. The tests read real sockets through it.
    internal static ListenerReader CreateReader() =>
        new ListenerReader(Native.GetTcpTable, Native.GetTcp6Table, Native.TryGetImagePath, Native.OwnImagePath);

    // The real seams. The update lock is the one the updater holds, found from the app folder.
    internal static StartSeams CreateSeams(string appFolder)
    {
        var reader = CreateReader();
        var lockPath = UpdateLock.PathFor(appFolder);
        var clock = Stopwatch.StartNew();
        return new StartSeams(
            () => UpdateLock.IsHeld(lockPath),
            StartTask,
            () => reader.Read(DashboardRoute.Port),
            IsHealthy,
            ReadTokenFile,
            OpenAddress,
            () => clock.ElapsedMilliseconds,
            Thread.Sleep);
    }

    // One synchronous request; only a 200 counts. A short timeout keeps the wait loop responsive to the update lock.
    internal static bool Probe(Uri address)
    {
        using var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(1) };
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        using var response = client.Send(request, HttpCompletionOption.ResponseHeadersRead);
        return response.StatusCode == HttpStatusCode.OK;
    }

    private static bool IsHealthy() => Probe(HealthAddress);

    // The task is started by name through the in-box schtasks.exe. Both tasks refuse a second instance, so starting one
    // that already runs does nothing; a task that does not exist fails here and is ignored by the caller.
    private static void StartTask(string name)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        info.ArgumentList.Add("/Run");
        info.ArgumentList.Add("/TN");
        info.ArgumentList.Add(name);
        using var process = Process.Start(info);
        if (process is not null && !process.WaitForExit(TaskStartLimit))
        {
            process.Kill();
        }
    }

    private static string? ReadTokenFile()
    {
        try
        {
            var path = DataRoot.TokenPath(
                Environment.GetEnvironmentVariable,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            return File.ReadAllText(path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // The handle is released at once and never waited for. The browser gets the temp folder as its working directory.
    private static void OpenAddress(string address) =>
        Process.Start(new ProcessStartInfo(address) { UseShellExecute = true, WorkingDirectory = Path.GetTempPath() })?.Dispose();
}
