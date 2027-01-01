using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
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

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Production");

    /// <summary>
    /// The host wrote its own state under the temp root. That a server writes nothing to the default data folder is checked by
    /// <see cref="DefaultDataFolderTests"/>, in a process of its own: other programs write to that folder of the machine (#842).
    /// </summary>
    public void AssertLogsUnderTempRoot() =>
        Directory.Exists(Path.Combine(DataRoot, "logs")).ShouldBeTrue("the host should log under the temp data root");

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

    /// <summary>The size and write time of every file in a folder, to see whether something changed there. No content is read.</summary>
    internal static Dictionary<string, string> Snapshot(string folder) =>
        Directory.Exists(folder)
            ? new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
                .ToDictionary(file => file.FullName, file => file.Length + "|" + file.LastWriteTimeUtc.Ticks)
            : [];
}

[CollectionDefinition("IsolatedHost", DisableParallelization = true)]
public sealed class IsolatedHostCollection;
