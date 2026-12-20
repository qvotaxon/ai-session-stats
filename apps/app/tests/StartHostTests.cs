using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Shouldly;
using SessionInsights.Desktop;
using Xunit;

namespace SessionInsights.App.Tests;

// Pins how the start verb is connected to the real system, the part the StartPath tests replace with fakes: the listener
// reader reads both address tables and is built in one place, the lock seam is the updater's lock found from the app
// folder, and the process leaves the app folder. Follows ClickWiringTests of the protocol handler.
public sealed class StartHostTests : IDisposable
{
    private const string Construction = "new ListenerReader(";
    private static readonly string Source = Path.Combine(RepositoryRoot(), "apps", "app", "src");

    private readonly string dataRoot = Path.Combine(Path.GetTempPath(), "si-host-" + Guid.NewGuid().ToString("N"));
    private readonly string originalDirectory = Environment.CurrentDirectory;

    public StartHostTests()
    {
        Directory.CreateDirectory(Path.Combine(dataRoot, "app"));
    }

    public void Dispose()
    {
        Environment.CurrentDirectory = originalDirectory;
        Directory.Delete(dataRoot, recursive: true);
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SessionInsights.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }

    [Fact]
    public void The_exe_builds_a_listener_reader_in_one_place_only()
    {
        var files = Directory.GetFiles(Source, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains(Construction, StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        files.ShouldBe(["StartHost.cs"]);
        File.ReadAllText(Path.Combine(Source, "StartHost.cs")).Split(Construction).Length.ShouldBe(2);
    }

    [Fact]
    public void The_factory_passes_the_ipv4_table_first_and_the_ipv6_table_second()
    {
        var text = File.ReadAllText(Path.Combine(Source, "StartHost.cs"));

        text.ShouldContain("new ListenerReader(Native.GetTcpTable, Native.GetTcp6Table, Native.TryGetImagePath, Native.OwnImagePath)");
    }

    [Fact]
    public void The_reader_the_start_path_uses_reads_a_free_port_as_none()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        StartHost.CreateReader().Read((ushort)port).ShouldBe(ListenerState.None);
    }

    [Fact]
    public void The_reader_the_start_path_uses_sees_an_ipv6_listener_so_a_token_never_goes_to_it()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Socket.OSSupportsIPv6, "Windows with IPv6 only.");
        var listener = new TcpListener(IPAddress.IPv6Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            StartHost.CreateReader().Read((ushort)port).ShouldBe(ListenerState.Other);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void The_lock_seam_follows_the_lock_the_updater_holds_above_the_app_folder()
    {
        var appFolder = Path.Combine(dataRoot, "app");
        var seams = StartHost.CreateSeams(appFolder);

        seams.UpdateLockHeld().ShouldBeFalse();

        using var held = new FileStream(Path.Combine(dataRoot, "update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
        seams.UpdateLockHeld().ShouldBeTrue();
    }

    [Fact]
    public void The_lock_seam_is_built_from_the_update_lock_of_the_app_folder()
    {
        var text = File.ReadAllText(Path.Combine(Source, "StartHost.cs"));

        text.ShouldContain("var lockPath = UpdateLock.PathFor(appFolder);");
        text.ShouldContain("() => UpdateLock.IsHeld(lockPath)");
    }

    [Fact]
    public void The_process_leaves_the_app_folder_for_the_temp_folder()
    {
        var appFolder = Path.Combine(dataRoot, "app");
        Environment.CurrentDirectory = appFolder;

        StartHost.LeaveAppFolder();

        Path.GetFullPath(Environment.CurrentDirectory).TrimEnd(Path.DirectorySeparatorChar)
            .ShouldBe(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar));
        Environment.CurrentDirectory.StartsWith(appFolder, StringComparison.OrdinalIgnoreCase).ShouldBeFalse();
    }

    [Fact]
    public void Run_leaves_the_app_folder_before_it_reads_the_process_path()
    {
        var text = File.ReadAllText(Path.Combine(Source, "StartHost.cs"));
        var run = text[text.IndexOf("public static int Run()", StringComparison.Ordinal)..];

        run.IndexOf("LeaveAppFolder();", StringComparison.Ordinal).ShouldBeGreaterThan(0);
        run.IndexOf("LeaveAppFolder();", StringComparison.Ordinal).ShouldBeLessThan(run.IndexOf("Environment.ProcessPath", StringComparison.Ordinal));
    }
}
