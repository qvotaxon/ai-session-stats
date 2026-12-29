using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The rename aside, its notice, and what start repairs (#628), with a mock file system: no SQLite open happens.</summary>
public sealed class InsightsRenameAsideTests
{
    private const string Folder = @"D:\data\insights";
    private const string Db = Folder + @"\insights.db";
    private const string NewName = "insights.corrupt-20261229T101500Z.db";
    private const string OldName = "insights.corrupt-20261201T080000Z.db";
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 10, 15, 0, TimeSpan.Zero);
    private static readonly string Garbage = new('x', 5000);

    private readonly MockFileSystem fs = new(new Dictionary<string, MockFileData>(), @"C:\work");
    private readonly ISnapshotFolderAccess access = Substitute.For<ISnapshotFolderAccess>();
    private readonly Clock clock = new();

    public InsightsRenameAsideTests() => access.TryRestrictToCurrentUser(Arg.Any<string>()).Returns(true);

    [Fact]
    public void Use_CorruptFile_WritesTheNoticeWithTheNewNameBeforeTheMove()
    {
        Add("insights.db", Garbage);
        // The move fails, so what is on disk is what was there before it: the notice.
        fs.GetFile(Db).AllowedFileShare = FileShare.Read;

        var open = Use();

        open.ShouldBe((DatabaseOpenStatus.Corrupt, null));
        fs.File.Exists(Db).ShouldBeTrue();
        Notices().List().ShouldHaveSingleItem().File.ShouldBe(NewName);
    }

    [Fact]
    public void Use_NoticeCannotBeWritten_NothingIsRenamed()
    {
        Add("insights.db", Garbage);
        access.TryRestrictToCurrentUser(Arg.Any<string>()).Returns(false);

        Use().ShouldBe((DatabaseOpenStatus.Corrupt, null));

        fs.AllFiles.ShouldBe([Db]);
    }

    [Fact]
    public void Use_NoticeRecordInUse_NothingIsRenamed()
    {
        Add("insights.db", Garbage);
        fs.AddFile(Folder + @"\notices.json", new MockFileData("""{"insightsNotices":[]}""") { AllowedFileShare = FileShare.None });

        Use().ShouldBe((DatabaseOpenStatus.Corrupt, null));

        fs.File.Exists(Db).ShouldBeTrue();
    }

    [Fact]
    public void Use_ASecondCopyInOneSecond_GetsANumber()
    {
        Add(NewName, "x");
        Add("insights.db", Garbage);

        Use().Renamed.ShouldBe("insights.corrupt-20261229T101500Z-1.db");
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void Use_CrashAfterTheNotice_ReusesOnlyAnUnacknowledgedOne(bool acknowledged, int count)
    {
        clock.Now = Now.AddDays(-28);
        var earlier = Notices().Record(InsightsNoticeEvent.Renamed, OldName);
        if (acknowledged)
        {
            Notices().Acknowledge(earlier.Id);
        }

        clock.Now = Now;
        Add("insights.db", Garbage);

        Use().Renamed.ShouldBe(NewName);

        var notices = Notices().List();
        notices.Count.ShouldBe(count);
        var renamed = notices.Single(n => n.File == NewName);
        renamed.RecordedAt.ShouldBe(Now);
        renamed.AcknowledgedAt.ShouldBeNull();
        (renamed.Id == earlier.Id).ShouldBe(!acknowledged);
    }

    [Fact]
    public void Use_CopyThatWasDeletedOnPurpose_KeepsItsNotice()
    {
        var earlier = Notices().Record(InsightsNoticeEvent.Renamed, OldName);
        Notices().Record(InsightsNoticeEvent.Deleted, OldName);
        Add("insights.db", Garbage);

        Use();

        Notices().List().Single(n => n.Id == earlier.Id).File.ShouldBe(OldName);
    }

    [Fact]
    public void Start_CrashAfterTheMainFile_MovesTheSideFilesToTheCopy()
    {
        Notices().Record(InsightsNoticeEvent.Renamed, NewName);
        Add(NewName, Garbage);
        Add("insights.db-wal", "wal");
        Add("insights.db-shm", "shm");

        Database().Repair();

        fs.File.ReadAllText(Folder + @"\" + NewName + "-wal").ShouldBe("wal");
        fs.File.ReadAllText(Folder + @"\" + NewName + "-shm").ShouldBe("shm");
        fs.File.Exists(Db + "-wal").ShouldBeFalse();
    }

    [Fact]
    public void Use_CrashAfterTheMainFile_MovesTheSideFilesBeforeItOpens()
    {
        Notices().Record(InsightsNoticeEvent.Renamed, NewName);
        Add(NewName, Garbage);
        Add("insights.db-wal", "wal");

        Database().Use(create: false, o => o.Status).ShouldBe(DatabaseOpenStatus.Missing);

        fs.File.ReadAllText(Folder + @"\" + NewName + "-wal").ShouldBe("wal");
        fs.File.Exists(Db + "-wal").ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"insightsNotices":[{"id":"1","event":"renamed","file":"\uD800","recordedAt":"2026-12-01T08:00:00Z"}]}""")]
    [InlineData("""{"insightsNotices":[],"\uD800":1}""")]
    [InlineData("""{"insightsNotices":[{"id":"1","event":"renamed","file":"a","recordedAt":"2026-12-01T08:00:00Z","later":{"x":["\uDC00"]}}]}""")]
    public async Task Start_NoticeRecordWithAnUnpairedSurrogate_IsDamagedAndNeverThrows(string content)
    {
        Add(OldName, "x");
        Add("notices.json", content);

        await new InsightsDatabaseStartup(Database()).StartAsync(CancellationToken.None);

        Notices().List().ShouldHaveSingleItem().File.ShouldBe(OldName);
        Database().Use(create: false, o => o.Status).ShouldBe(DatabaseOpenStatus.Missing);
    }

    [Fact]
    public void Start_SideFileWithoutARenameToFinish_IsLeftAlone()
    {
        Add("insights.db-wal", "wal");

        Database().Repair();

        fs.AllFiles.ShouldBe([Db + "-wal"]);
    }

    [Fact]
    public void Start_CopyWithoutANotice_GetsOne()
    {
        Add(OldName, "x");
        Add(OldName + "-wal", "x");

        Database().Repair();
        Database().Repair();

        var notice = Notices().List().ShouldHaveSingleItem();
        notice.Event.ShouldBe(InsightsNoticeEvent.Renamed);
        notice.File.ShouldBe(OldName);
        Database().ListCopies().ShouldBe([new InsightsCopy(OldName, new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero))]);
    }

    [Fact]
    public void Start_AcknowledgedNoticeOfALivingCopy_StaysAsItIs()
    {
        Add(OldName, "x");
        var notice = Notices().Record(InsightsNoticeEvent.Renamed, OldName);
        Notices().Acknowledge(notice.Id);
        var before = fs.File.ReadAllText(Folder + @"\notices.json");
        clock.Now = Now.AddYears(2);

        Database().Repair();

        fs.File.ReadAllText(Folder + @"\notices.json").ShouldBe(before);
    }

    [Fact]
    public async Task Start_WithoutADataFolder_CreatesNothing()
    {
        await new InsightsDatabaseStartup(Database()).StartAsync(CancellationToken.None);

        fs.AllFiles.ShouldBeEmpty();
        fs.Directory.Exists(@"D:\data").ShouldBeFalse();
    }

    [Fact]
    public void AddInfrastructure_ResolvesTheDatabaseAndItsStart()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<SessionInsightsOptions>().Configure(o => o.DataRoot = @"D:\data");
        services.AddSingleton<System.IO.Abstractions.IFileSystem>(fs);
        services.AddInfrastructure();
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<InsightsDatabase>().ListCopies().ShouldBeEmpty();
        services.ShouldContain(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(InsightsDatabaseStartup));
    }

    private void Add(string name, string content) => fs.AddFile(Folder + @"\" + name, new MockFileData(content));

    private (DatabaseOpenStatus Status, string? Renamed) Use() => Database().Use(create: true, o => (o.Status, o.RenamedTo));

    private InsightsNotices Notices() => new(
        fs, Options.Create(new SessionInsightsOptions { DataRoot = @"D:\data" }), access, clock, NullLogger<InsightsNotices>.Instance);

    private InsightsDatabase Database() => new(
        fs, Options.Create(new SessionInsightsOptions { DataRoot = @"D:\data" }), access, Notices(), clock,
        NullLogger<InsightsDatabase>.Instance);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = InsightsRenameAsideTests.Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
