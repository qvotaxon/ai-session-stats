using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Sessions;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.TestSupport;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>Links below a session folder on a real disk, with junctions (#659, #701). Windows only.</summary>
public sealed class SessionLinksDiskTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "si-links-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> junctions = [];
    private readonly IFileSystem fs = new FileSystem();
    private readonly ListLogger<ClaudeSessionReader> claudeLog = new();
    private readonly ListLogger<CopilotSessionReader> copilotLog = new();

    public SessionLinksDiskTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions and owners are Windows only.");
        Directory.CreateDirectory(ClaudeFolder);
        Directory.CreateDirectory(CopilotFolder);
    }

    private string ClaudeFolder => Path.Combine(root, "claude");

    private string CopilotFolder => Path.Combine(root, "copilot");

    public void Dispose()
    {
        foreach (var junction in junctions)
        {
            if (new DirectoryInfo(junction).LinkTarget is not null)
            {
                Directory.Delete(junction); // the junction only; never its target
            }
        }

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private IOptions<SessionInsightsOptions> Settings => Microsoft.Extensions.Options.Options.Create(
        new SessionInsightsOptions { ClaudeRoot = ClaudeFolder, CopilotRoot = CopilotFolder });

    private string Junction(string link, string target)
    {
        junctions.Insert(0, link);
        var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, "the junction could not be made");
        return link;
    }

    private string Folder(params string[] parts)
    {
        var path = Path.Combine([root, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string Transcript(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "{}\n");
        return path;
    }

    private ClaudeSessionReader Claude() => new(fs, Settings, claudeLog, TimeProvider.System, new ContributionIdBuilder());

    private CopilotSessionReader Copilot() => new(fs, Settings, copilotLog, TimeProvider.System, new ContributionIdBuilder());

    private static void ShouldHoldNoPath(IEnumerable<string> text) =>
        text.ShouldAllBe(t => !t.Contains("si-links-", StringComparison.Ordinal) && !t.Contains('\\'));

    [Fact]
    public void Discover_JunctionToOwnFolder_ReadAsBefore()
    {
        var id = NewId();
        var target = Folder("elsewhere");
        Transcript(target, id + ".jsonl");
        Junction(Path.Combine(ClaudeFolder, "project"), target);

        Claude().Discover().Select(g => g.SessionId).ShouldBe([id]);

        claudeLog.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void Discover_Claude_SkipsForeignAndDanglingLinksAndLogsOnlyTheCount()
    {
        var id = NewId();
        var project = Folder("claude", "project");
        Transcript(project, id + ".jsonl");
        Junction(Path.Combine(ClaudeFolder, "foreign"), Environment.SystemDirectory);
        Junction(Path.Combine(ClaudeFolder, "dangling"), Path.Combine(root, "gone"));
        Junction(Path.Combine(Folder("claude", "project", id), "subagents"), Path.Combine(root, "gone-too"));
        var reader = Claude();

        var groups = reader.Discover();
        reader.Discover();

        groups.Single().SessionId.ShouldBe(id);
        groups.Single().Files.Count.ShouldBe(1);
        var entry = claudeLog.Entries.ShouldHaveSingleItem("an unchanged count is logged once");
        entry.Properties["SkippedCount"].ShouldBe(3);
        ShouldHoldNoPath(claudeLog.AllText());
    }

    [Fact]
    public void Discover_Claude_SkipsALinkedSessionFolder()
    {
        var id = NewId();
        var project = Folder("claude", "project");
        Transcript(project, id + ".jsonl");
        Junction(Path.Combine(project, id), Environment.SystemDirectory);

        Claude().Discover().Single().Files.Count.ShouldBe(1);

        claudeLog.Entries.ShouldHaveSingleItem().Properties["SkippedCount"].ShouldBe(1);
    }

    [Fact]
    public void Discover_Copilot_SkipsForeignAndDanglingSessionFolders()
    {
        var id = NewId();
        Transcript(Folder("copilot", id), "events.jsonl");
        Junction(Path.Combine(CopilotFolder, NewId()), Environment.SystemDirectory);
        Junction(Path.Combine(CopilotFolder, NewId()), Path.Combine(root, "gone"));

        Copilot().Discover().Select(g => g.SessionId).ShouldBe([id]);

        copilotLog.Entries.ShouldHaveSingleItem().Properties["SkippedCount"].ShouldBe(2);
        ShouldHoldNoPath(copilotLog.AllText());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Discover_FileLinkToAnotherOwnersFile_Skipped(bool claude)
    {
        var id = NewId();
        var link = claude
            ? Path.Combine(Folder("claude", "project"), id + ".jsonl")
            : Path.Combine(Folder("copilot", id), "events.jsonl");
        try
        {
            File.CreateSymbolicLink(link, Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        }
        catch (IOException)
        {
            Assert.Skip("This account may not make file links.");
        }

        (claude ? Claude().Discover() : Copilot().Discover()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Discover_SessionFolderLinkWithoutTarget_EmptyAndLoggedWithoutAPath(bool claude)
    {
        var folder = claude ? ClaudeFolder : CopilotFolder;
        Directory.Delete(folder);
        Junction(folder, Path.Combine(root, "gone"));

        (claude ? Claude().Discover() : Copilot().Discover()).ShouldBeEmpty();

        IEnumerable<string> text = claude ? claudeLog.AllText() : copilotLog.AllText();
        text.ShouldContain(t => t.StartsWith("Could not read the", StringComparison.Ordinal));
        ShouldHoldNoPath(text);
    }

    [Fact]
    public void Discover_JunctionToAnOwnFolderNamedByItsVolume_Read()
    {
        var id = NewId();
        var target = Folder("on-volume");
        Transcript(target, id + ".jsonl");
        var byVolume = OwnFolderProbe.Inspect(target).FinalPath!;
        byVolume.ShouldStartWith(@"\\?\Volume{");
        Junction(Path.Combine(ClaudeFolder, "project"), byVolume);

        Claude().Discover().Select(g => g.SessionId).ShouldBe([id]);

        claudeLog.Entries.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [SupportedOSPlatform("windows")]
    public void Discover_SessionFolderThatMayNotBeListed_Throws(bool claude)
    {
        var folder = new DirectoryInfo(claude ? ClaudeFolder : CopilotFolder);
        var denied = new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var security = folder.GetAccessControl();
        security.AddAccessRule(denied);
        folder.SetAccessControl(security);
        try
        {
            Should.Throw<UnauthorizedAccessException>(() => claude ? Claude().Discover() : Copilot().Discover());
        }
        finally
        {
            security.RemoveAccessRule(denied);
            folder.SetAccessControl(security);
        }
    }

    [Fact]
    public void AddInfrastructure_ReadersCheckLinksOnTheRealDisk()
    {
        Junction(Path.Combine(ClaudeFolder, "dangling"), Path.Combine(root, "gone"));
        Junction(Path.Combine(CopilotFolder, NewId()), Environment.SystemDirectory);
        using var provider = Container(_ => { });

        var groups = provider.GetServices<ISessionSourceReader>().SelectMany(r => r.Discover()).ToList();

        groups.ShouldBeEmpty();
        provider.GetRequiredService<SessionLinkGuard>().Allows(Path.Combine(ClaudeFolder, "dangling")).ShouldBeFalse();
    }

    [Fact]
    public void AddInfrastructure_ReadersUseTheRegisteredGuard()
    {
        var own = Folder("elsewhere");
        var id = NewId();
        Transcript(own, id + ".jsonl");
        Transcript(own, "events.jsonl");
        Junction(Path.Combine(ClaudeFolder, "project"), own);
        Junction(Path.Combine(CopilotFolder, id), own);
        using var provider = Container(services =>
            services.AddSingleton(new SessionLinkGuard(fs, _ => OwnFolderResult.OtherOwner, _ => false)));

        var readers = provider.GetServices<ISessionSourceReader>().ToList();

        readers.Count.ShouldBe(2);
        readers.SelectMany(r => r.Discover()).ShouldBeEmpty();
    }

    private ServiceProvider Container(Action<IServiceCollection> replace)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Settings);
        services.AddLogging();
        services.AddInfrastructure();
        replace(services);
        return services.BuildServiceProvider();
    }
}
