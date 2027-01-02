using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Sessions;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.Terminals;
using SessionInsights.Domain.Sessions;
using SessionInsights.Infrastructure.Common;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Notifications;
using SessionInsights.Infrastructure.Reports;
using SessionInsights.Infrastructure.Security;
using SessionInsights.Infrastructure.Sessions;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Terminals;
using SessionInsights.Infrastructure.Tests.Consent;
using Shouldly;
using Xunit;
using static SessionInsights.Infrastructure.Tests.Common.OwnDataRemovalFixture;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>On a real disk, Windows only, and only inside a new folder under the temp folder.</summary>
[SupportedOSPlatform("windows")]
public sealed class OwnDataRemovalDiskTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "si-removal-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> junctions = [];

    private string Root => Path.Combine(temp, "data");

    public void Dispose()
    {
        // The junctions first, each as itself: nothing is ever deleted through one.
        foreach (var junction in junctions.Where(Directory.Exists))
        {
            Directory.Delete(junction);
        }

        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private OwnDataRemovalResult Run(string? root = null, Action<TimeSpan>? wait = null)
    {
        var fs = new FileSystem();
        return new OwnDataRemoval(
            fs, new SessionInsightsOptions { DataRoot = root ?? Root }, Path.Combine(temp, "default"), new EntryLinks(fs), wait ?? (_ => { })).Run();
    }

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void Junction(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, "the junction could not be made");
        junctions.Add(link);
    }

    private static void SkipUnlessWindows() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions and file sharing are Windows behaviour.");

    [Theory]
    [InlineData("snapshots")]
    [InlineData(@"snapshots\names")]
    [InlineData("reports")]
    [InlineData(@"reports\" + SessionId)]
    [InlineData("logs")]
    public void Run_JunctionToFilesThatPassOurRules_LeavesTheTargetAndNamesTheLink(string link)
    {
        SkipUnlessWindows();
        var target = Path.Combine(temp, "target");
        (string Path, string Content)[] files = link switch
        {
            "snapshots" => [("salt.json", Salt), ("2026-12.jsonl", ContributionLine), (@"names\2026-12.jsonl", NameLine)],
            @"snapshots\names" => [("2026-12.jsonl", NameLine)],
            "reports" => [(SessionId + @"\v1.json", Report), (SessionId + @"\v1.md", "r")],
            "logs" => [("session-insights-20261223.log", "x")],
            _ => [("v1.json", Report), ("v1.md", "r")],
        };
        foreach (var (path, content) in files)
        {
            Write(Path.Combine(target, path), content);
        }

        Write(Path.Combine(Root, "consents.json"), Consents);
        if (link == @"snapshots\names")
        {
            Write(Path.Combine(Root, "snapshots", "salt.json"), Salt);
        }

        Junction(Path.Combine(Root, link), target);

        var result = Run();

        result.Left.ShouldBe([link]);
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Incomplete);
        foreach (var (path, content) in files)
        {
            File.ReadAllText(Path.Combine(target, path)).ShouldBe(content);
        }

        Directory.Exists(Path.Combine(Root, link)).ShouldBeTrue();
        File.Exists(Path.Combine(Root, "consents.json")).ShouldBeFalse();
    }

    [Fact]
    public void Run_RootThatIsAJunction_Works()
    {
        SkipUnlessWindows();
        var target = Path.Combine(temp, "target");
        Write(Path.Combine(target, "snapshots", "salt.json"), Salt);
        Junction(Root, target);

        var result = Run();

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
        Directory.GetFileSystemEntries(target).ShouldBeEmpty();
        Directory.Exists(Root).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("data")]
    public void Run_RootOnOrBelowAJunctionWhoseTargetIsGone_IsUnreachable(string below)
    {
        SkipUnlessWindows();
        var target = Path.Combine(temp, "target");
        var link = Path.Combine(temp, "link");
        Write(Path.Combine(target, below, "consents.json"), Consents);
        Junction(link, target);
        var moved = Path.Combine(temp, "moved");
        Directory.Move(target, moved);
        var root = Path.Combine(link, below);

        var result = Run(root);

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Unreachable);
        result.Folder.ShouldBe(root.TrimEnd(Path.DirectorySeparatorChar));
        File.Exists(Path.Combine(moved, below, "consents.json")).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("data")]
    public void Run_RootOnOrBelowADeadJunctionInsideTheDefaultFolder_IsUnreachable(string below)
    {
        SkipUnlessWindows();
        var target = Path.Combine(temp, "target");
        var link = Path.Combine(temp, "default", "link");
        Write(Path.Combine(target, below, "consents.json"), Consents);
        Junction(link, target);
        var moved = Path.Combine(temp, "moved");
        Directory.Move(target, moved);

        var result = Run(Path.Combine(link, below));

        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Unreachable);
        File.Exists(Path.Combine(moved, below, "consents.json")).ShouldBeTrue();
    }

    [Fact]
    public void Run_CheckedFileInUseThatIsReleased_IsRemoved()
    {
        SkipUnlessWindows();
        var consents = Path.Combine(Root, "consents.json");
        Write(consents, Consents);
        var held = new FileStream(consents, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = Run(wait: _ => held.Dispose());

        result.Left.ShouldBeEmpty();
        File.Exists(consents).ShouldBeFalse();
    }

    [Fact]
    public void Run_FileHeldOpen_IsNamed()
    {
        SkipUnlessWindows();
        var log = Path.Combine(Root, "logs", "session-insights-20261223.log");
        Write(log, "x");
        using var held = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.Read);

        var result = Run();

        result.Left.ShouldBe([@"logs\session-insights-20261223.log"]);
        File.Exists(log).ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_AfterTheRealStoresWrote_LeavesAnEmptyFolder(bool afterClear)
    {
        SkipUnlessWindows();
        var ct = TestContext.Current.CancellationToken;
        var options = Options.Create(new SessionInsightsOptions { DataRoot = Root });
        var fs = new FileSystem();

        // Consent record, store folder, salt, lock, month file, name file and index.
        var consent = new ConsentFixture(fs, Root, new UserOnlyFileAccess(), new UserOnlyFolderAccess());
        await consent.GiveBothAsync();
        await consent.Rows.RefreshHasherAsync();
        var row = consent.Rows.Slice("main.jsonl", new DateOnly(2026, 12, 1));
        (await consent.Snapshots.UpsertAsync(
            [row], [new NameRecord(row.ContributionId, NameKinds.Skill, "review", 1)], Snapshots.StoreFixture.SessionsOf([row]), Snapshots.StoreFixture.Built, ct))
            .Result.ShouldBe(SnapshotStoreResult.Written);
        if (afterClear)
        {
            // A Clear leaves the watermark, and takes the rows the other case removes.
            await consent.NewClear().ClearAsync(ct);
        }
        else
        {
            var snapshots = Path.Combine(Root, "snapshots");
            File.Exists(Path.Combine(snapshots, "2026-12.jsonl")).ShouldBeTrue();
            File.Exists(Path.Combine(snapshots, "names", "2026-12.jsonl")).ShouldBeTrue();
            File.Exists(Path.Combine(snapshots, "index.json")).ShouldBeTrue();
        }

        new FolderConfirmationKey(fs, options, new UserOnlyFileAccess()).Ensure().ShouldNotBeNull();

        _ = new ApiTokenProvider(options, NullLogger<ApiTokenProvider>.Instance).Token;
        new TerminalSettingsStore(fs, options, NullLogger<TerminalSettingsStore>.Instance).SetTerminal(TerminalOptions.Cmd);
        new NotificationSettingsStore(fs, options, NullLogger<NotificationSettingsStore>.Instance).SetEnabled(true);
        new ExcludedSessionsStore(fs, options, NullLogger<ExcludedSessionsStore>.Instance).Add(SessionId);
        await WriteReportAsync(fs, options);
        WriteInsightsDatabase(fs, options);
        // What the ratings store leaves beside insights/: the marker of a delete and the record of a withdrawal.
        Write(Path.Combine(Root, "insights.delete-pending"), "{\"clearedAt\":\"2026-12-01T09:00:00.000Z\",\"schemaVersion\":1}");
        Write(Path.Combine(Root, "insights.withdraw-done"), "{\"withdrawnAt\":\"2026-12-01T09:00:00.000Z\"}");
        Directory.GetFileSystemEntries(Root, "*", SearchOption.AllDirectories).Length.ShouldBeGreaterThan(10);

        var result = Run();

        result.Left.ShouldBeEmpty();
        result.Outcome.ShouldBe(OwnDataRemovalOutcome.Removed);
        Directory.GetFileSystemEntries(Root).ShouldBeEmpty();
    }

    /// <summary>A damaged database that the real open renames aside, with its notice, and a new database after it.</summary>
    private void WriteInsightsDatabase(IFileSystem fs, IOptions<SessionInsightsOptions> options)
    {
        var folder = Path.Combine(Root, "insights");
        Write(Path.Combine(folder, "insights.db"), "damaged");
        var access = new UserOnlyFolderAccess();
        var notices = new InsightsNotices(fs, options, access, TimeProvider.System, NullLogger<InsightsNotices>.Instance);
        var database = new InsightsDatabase(fs, options, access, notices, TimeProvider.System, NullLogger<InsightsDatabase>.Instance);
        database.Use(create: true, open => open.RenamedTo).ShouldNotBeNull();
        notices.Acknowledge(notices.List().ShouldHaveSingleItem().Id).ShouldBeTrue();
        database.Use(create: true, open => open.Status).ShouldBe(DatabaseOpenStatus.Opened);
        SqliteConnection.ClearAllPools();

        File.Exists(Path.Combine(folder, "insights.db")).ShouldBeTrue();
        File.Exists(Path.Combine(folder, "notices.json")).ShouldBeTrue();
        Directory.GetFiles(folder, "insights.corrupt-*.db").ShouldHaveSingleItem();
    }

    private static async Task WriteReportAsync(IFileSystem fs, IOptions<SessionInsightsOptions> options)
    {
        var index = Substitute.For<ISessionIndex>();
        var session = new Session { Id = SessionId, Source = SessionSource.Claude, Cwd = @"C:\work", Title = "t" };
        index.FindAsync(SessionId, Arg.Any<CancellationToken>()).Returns(new ValueTask<Session?>(session));
        var coordinator = new ReportCoordinator(
            fs, index, Substitute.For<IExcludedSessions>(), null!, null!, new ReportActivityTracker(), null!, null!, options, TimeProvider.System,
            NullLogger<ReportCoordinator>.Instance);
        await coordinator.StartAsync(SessionId, TestContext.Current.CancellationToken);
    }
}
