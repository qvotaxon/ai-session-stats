using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;
using Xunit;

namespace SessionInsights.Web.Tests;

/// <summary>
/// A Production host whose data root, transcript roots, static folder and port all live under one temp folder, so a test run never
/// touches the developer's real data, transcripts or token. Environment variables are process-wide, so classes that use this factory
/// join the serial <see cref="IsolatedHostCollection"/> and the factory restores the previous values when it is disposed.
/// </summary>
public abstract class IsolatedHostFactory : WebApplicationFactory<Program>
{
    private static readonly string[] SettingNames =
    [
        "SessionInsights__DataRoot",
        "SessionInsights__CopilotRoot",
        "SessionInsights__ClaudeRoot",
        "SessionInsights__ClaudeConfigDir",
        "SessionInsights__CopilotHome",
        "SessionInsights__StaticFilesPath",
        "SessionInsights__Port",
    ];

    private readonly Dictionary<string, string?> previous = [];
    private readonly Dictionary<string, string> outsideBefore;

    protected IsolatedHostFactory()
    {
        Root = Path.Combine(Path.GetTempPath(), "si-isolated-" + Guid.NewGuid().ToString("N"));
        DataRoot = Path.Combine(Root, "data");
        Port = FreeLoopbackPort();

        // The composition root reads configuration eagerly, so every root is set before the host exists.
        Directory.CreateDirectory(Root);
        var staticRoot = Path.Combine(Root, "static");
        Directory.CreateDirectory(Path.Combine(Root, "copilot"));
        Directory.CreateDirectory(Path.Combine(Root, "claude"));
        Directory.CreateDirectory(Path.Combine(Root, "claude-config"));
        Directory.CreateDirectory(Path.Combine(Root, "copilot-home"));
        Directory.CreateDirectory(staticRoot);
        File.WriteAllText(Path.Combine(staticRoot, "index.html"), "<html><head></head><body>spa</body></html>");
        File.WriteAllText(Path.Combine(staticRoot, "app.js"), "console.log('asset');");

        outsideBefore = Snapshot(DefaultDataRoot);
        foreach (var name in SettingNames)
        {
            previous[name] = Environment.GetEnvironmentVariable(name);
        }

        Environment.SetEnvironmentVariable("SessionInsights__DataRoot", DataRoot);
        Environment.SetEnvironmentVariable("SessionInsights__CopilotRoot", Path.Combine(Root, "copilot"));
        Environment.SetEnvironmentVariable("SessionInsights__ClaudeRoot", Path.Combine(Root, "claude"));

        // The two folders the host derives from the profile otherwise; the own-sessions check reads them, and so do the Claude settings and Copilot session cleanup.
        Environment.SetEnvironmentVariable("SessionInsights__ClaudeConfigDir", Path.Combine(Root, "claude-config"));
        Environment.SetEnvironmentVariable("SessionInsights__CopilotHome", Path.Combine(Root, "copilot-home"));
        Environment.SetEnvironmentVariable("SessionInsights__StaticFilesPath", staticRoot);
        Environment.SetEnvironmentVariable("SessionInsights__Port", Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public string Root { get; }

    public string DataRoot { get; }

    public int Port { get; }

    // Only file names, sizes and timestamps are listed to prove the folder stays untouched; no content is read. The logs folder is
    // left out because an installed server on the same machine writes there; the temp logs folder is asserted instead.
    private static string DefaultDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SessionInsights");

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Production");

    /// <summary>The host wrote its own state under the temp root, and the default data root is unchanged.</summary>
    public void AssertConfinedToTempRoot()
    {
        Directory.Exists(Path.Combine(DataRoot, "logs")).ShouldBeTrue("the host should log under the temp data root");
        Snapshot(DefaultDataRoot).ShouldBe(outsideBefore, "nothing outside the temp root may be created or changed");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
        {
            return;
        }

        foreach (var (name, value) in previous)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
            // Best effort: the temp folder is not important.
        }
    }

    private static int FreeLoopbackPort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    internal static Dictionary<string, string> Snapshot(string folder) =>
        Directory.Exists(folder)
            ? new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
                .Where(file => !file.FullName.StartsWith(Path.Combine(folder, "logs") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                .Where(file => !IsOutsideWriter(folder, file))
                .ToDictionary(file => file.FullName, file => file.Length + "|" + file.LastWriteTimeUtc.Ticks)
            : [];

    // Files that programs other than the server write into the default data folder, so a change to them says nothing about the test host
    // (the owner decided on issue #413 that the check is wrong as written when it counts them). Only these exact names at the root of
    // the folder are left out; every other file, and the same names in a subfolder, still count.
    private static readonly string[] OutsideWriterNames =
    [
        // The Claude status line script writes the allowance snapshot here.
        "claude-allowance.json",
        // The tray writes the Windows notification state here.
        "notifications-state.json",
    ];

    // The status line script writes the allowance through "claude-allowance.json.<process id>.tmp" and then moves it over the snapshot,
    // so the process id is the only part that varies.
    private static readonly Regex OutsideWriterTemporaryFile = new(
        @"^claude-allowance\.json\.\d+\.tmp$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The tray writes the notification state through "notifications-state.<guid>.tmp" (the GUID as 32 hex digits, no hyphens) and then
    // replaces the state file with it, so the GUID is the only part that varies.
    private static readonly Regex TrayTemporaryFile = new(
        @"^notifications-state\.[0-9a-f]{32}\.tmp$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool IsOutsideWriter(string folder, FileInfo file) =>
        string.Equals(file.DirectoryName, folder, StringComparison.OrdinalIgnoreCase)
        && (OutsideWriterNames.Contains(file.Name, StringComparer.OrdinalIgnoreCase)
            || OutsideWriterTemporaryFile.IsMatch(file.Name)
            || TrayTemporaryFile.IsMatch(file.Name));
}

[CollectionDefinition("IsolatedHost", DisableParallelization = true)]
public sealed class IsolatedHostCollection;
