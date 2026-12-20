using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using SessionInsights.Desktop;

namespace SessionInsights.Open;

// The real facts behind the click path: the native listener lookup, the loopback health probe, the token file and the
// browser start. Nothing here writes a file, a log or the console.
internal static class ClickHost
{
    private static readonly Uri HealthAddress = new($"http://{DashboardRoute.Host}:{DashboardRoute.Port}/health");

    // The listener reader the click path uses. The tests read real sockets through it.
    internal static ListenerReader CreateReader() =>
        new ListenerReader(Native.GetTcpTable, Native.GetTcp6Table, Native.TryGetImagePath, Native.OwnImagePath);

    public static int Run(string[] args, string rawCommandLine, string ownPath)
    {
        try
        {
            var reader = CreateReader();
            var seams = new ClickSeams(
                () => reader.Read(DashboardRoute.Port),
                IsHealthy,
                ReadTokenFile,
                StartBrowser,
                Thread.Sleep);
            return new ClickPath(new ClickLock(ClickLock.DefaultName), seams, Path.GetTempPath()).Run(args, rawCommandLine, ownPath);
        }
        catch (Exception)
        {
            // No exception leaves the process: an unhandled start failure would put the address, with the token in it,
            // into the Application event log.
            return 1;
        }
    }

    // The raw line the process was created with, read from Windows itself (see Native).
    public static string ReadRawCommandLine() => Native.ReadRawCommandLine();

    // One synchronous request on the thread that holds the lock; only a 200 counts.
    private static bool IsHealthy() => Probe(HealthAddress);

    internal static bool Probe(Uri address)
    {
        using var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        using var response = client.Send(request, HttpCompletionOption.ResponseHeadersRead);
        return response.StatusCode == HttpStatusCode.OK;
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

    // The handle is released at once and never waited for.
    private static void StartBrowser(ProcessStartInfo startInfo) => Process.Start(startInfo)?.Dispose();
}
