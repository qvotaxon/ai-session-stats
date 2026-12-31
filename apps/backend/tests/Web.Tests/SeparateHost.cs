using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Shouldly;

namespace SessionInsights.Web.Tests;

/// <summary>
/// The real server as a separate process with temporary application data folders. Windows gives a running process no other default data
/// folder, but a new process takes it from its own USERPROFILE. So the default data folder of this server is a temporary folder that no
/// other program writes to: every file in it comes from this server (#842). The profile folder itself does not move: .NET still returns
/// the real one, so every setting that has a default under it gets a temporary folder here.
/// </summary>
internal sealed class SeparateHost : IAsyncDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly string root = Path.Combine(Path.GetTempPath(), "si-separate-" + Guid.NewGuid().ToString("N"));
    private readonly StringBuilder output = new();
    private readonly int port = FreeLoopbackPort();
    private Process? server;

    private SeparateHost()
    {
        foreach (var folder in new[] { LocalData, Path.Combine(Profile, "AppData", "Roaming"), Folder("temp"), Folder("static"), Folder("copilot"), Folder("claude"), Folder("claude-config"), Folder("copilot-home") })
        {
            Directory.CreateDirectory(folder);
        }

        File.WriteAllText(Path.Combine(Folder("static"), "index.html"), "<html><head></head><body>spa</body></html>");
        File.WriteAllText(Path.Combine(Folder("static"), "app.js"), "console.log('asset');");
        Client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
    }

    public HttpClient Client { get; }

    /// <summary>The data folder that the test configures.</summary>
    public string DataRoot => Folder("data");

    private string Profile => Folder("profile");

    private string LocalData => Path.Combine(Profile, "AppData", "Local");

    /// <summary>Starts the server and waits until it is ready.</summary>
    public static async Task<SeparateHost> StartAsync(bool configureDataRoot, CancellationToken ct)
    {
        var host = new SeparateHost();
        try
        {
            await host.AssertProfileIsRedirectedAsync(ct);
            await host.StartServerAsync(configureDataRoot, ct);
            return host;
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }
    }

    /// <summary>Stops the server and lists the files in its default data folder, relative to that folder. No content is read.</summary>
    public async Task<string[]> StopAndListDefaultDataFilesAsync()
    {
        await StopAsync();
        var folder = Path.Combine(LocalData, "SessionInsights");
        return Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file)).Order(StringComparer.Ordinal)]
            : [];
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        Client.Dispose();
        try
        {
            Directory.Delete(root, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort: the temp folder is not important.
        }
    }

    private string Folder(string name) => Path.Combine(root, name);

    private async Task StartServerAsync(bool configureDataRoot, CancellationToken ct)
    {
        var start = StartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "SessionInsights.Web.exe" : "SessionInsights.Web"));
        foreach (var name in start.Environment.Keys.Where(name => name.StartsWith("SessionInsights__", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment.Remove(name);
        }

        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["DOTNET_ENVIRONMENT"] = "Production";
        start.Environment["SessionInsights__CopilotRoot"] = Folder("copilot");
        start.Environment["SessionInsights__ClaudeRoot"] = Folder("claude");
        start.Environment["SessionInsights__ClaudeConfigDir"] = Folder("claude-config");
        start.Environment["SessionInsights__CopilotHome"] = Folder("copilot-home");
        start.Environment["SessionInsights__StaticFilesPath"] = Folder("static");

        // Full paths to files that do not exist: the server checks for harness updates as soon as it starts, and with the default names
        // it would find and run the developer's own CLIs (#770).
        start.Environment["SessionInsights__ClaudeCliPath"] = Path.Combine(Folder("no-cli"), "claude");
        start.Environment["SessionInsights__CopilotCliPath"] = Path.Combine(Folder("no-cli"), "copilot");
        start.Environment["SessionInsights__Port"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (configureDataRoot)
        {
            start.Environment["SessionInsights__DataRoot"] = DataRoot;
        }

        // Kept only once it runs, so that a failed start reports its own error and the cleanup has no process to stop.
        var process = new Process { StartInfo = start };
        process.OutputDataReceived += Collect;
        process.ErrorDataReceived += Collect;
        process.Start();
        server = process;
        server.BeginOutputReadLine();
        server.BeginErrorReadLine();

        var watch = Stopwatch.StartNew();
        while (!await IsReadyAsync(ct))
        {
            (server.HasExited || watch.Elapsed > Limit).ShouldBeFalse($"the server did not become ready:{Environment.NewLine}{Output()}");
            await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
        }
    }

    private async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        try
        {
            return (await Client.GetStringAsync("/startup", ct)).Contains("\"ready\"", StringComparison.Ordinal);
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    // Without the redirect the server would use the real data folder of the developer, so this is checked in a harmless process first.
    private async Task AssertProfileIsRedirectedAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var start = StartInfo("powershell.exe");
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", "[Console]::Write([Environment]::GetFolderPath('LocalApplicationData'))" })
        {
            start.ArgumentList.Add(argument);
        }

        using var probe = Process.Start(start)!;
        var errors = probe.StandardError.ReadToEndAsync(ct);
        var folder = await probe.StandardOutput.ReadToEndAsync(ct);
        await errors;
        await probe.WaitForExitAsync(ct);
        string.Equals(folder, LocalData, StringComparison.OrdinalIgnoreCase).ShouldBeTrue("a new process should take its default data folder from the temporary profile");
    }

    private ProcessStartInfo StartInfo(string program)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var (name, value) in new Dictionary<string, string>
        {
            ["USERPROFILE"] = Profile,
            ["LOCALAPPDATA"] = LocalData,
            ["APPDATA"] = Path.Combine(Profile, "AppData", "Roaming"),
            ["HOME"] = Profile,
            ["XDG_DATA_HOME"] = LocalData,
            ["TEMP"] = Folder("temp"),
            ["TMP"] = Folder("temp"),
            ["TMPDIR"] = Folder("temp"),
        })
        {
            start.Environment[name] = value;
        }

        return start;
    }

    private async Task StopAsync()
    {
        if (server is null)
        {
            return;
        }

        if (!server.HasExited)
        {
            server.Kill(entireProcessTree: true);
        }

        await server.WaitForExitAsync(CancellationToken.None);
        server.Dispose();
        server = null;
    }

    private void Collect(object sender, DataReceivedEventArgs line)
    {
        lock (output)
        {
            output.AppendLine(line.Data);
        }
    }

    private string Output()
    {
        lock (output)
        {
            return output.ToString();
        }
    }

    private static int FreeLoopbackPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }
}
