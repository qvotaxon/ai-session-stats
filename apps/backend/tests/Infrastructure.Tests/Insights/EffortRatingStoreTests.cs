using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Snapshots;
using SessionInsights.Infrastructure.Tests.Consent;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>Write, read and purge of the effort ratings against real SQLite files (#629). Each test has a data root of its own.</summary>
public sealed partial class EffortRatingStoreTests : IDisposable
{
    private const string Kind = InsightsConsentKinds.EffortRatings;
    private const string Session = "made-up-session-7f3a";
    private const string OldCopy = "insights.corrupt-20261201T080000Z.db";

    private static readonly ConsentShown Shown =
        new(1, 1, ConsentTextVariant.DefaultFolder, ConsentTextForm.Normal, ConsentSurface.Settings);

    private readonly string root = Directory.CreateTempSubdirectory("si-ratings-").FullName;
    private readonly ISnapshotFolderAccess access = Substitute.For<ISnapshotFolderAccess>();
    private readonly LocalClock clock = new();
    private readonly ListLogger<EffortRatingStore> logger = new();
    private readonly ListLogger<InsightsDatabase> databaseLogger = new();
    private readonly ConsentFixture consent;
    private readonly InsightsNotices notices;
    private readonly InsightsDatabase database;
    private readonly EffortRatingStore store;

    /// <summary>Another store over the same files, with a consent record of its own.</summary>
    private EffortRatingStore StoreWith(ConsentStore record, IConsentGate? gate = null)
    {
        var fs = new FileSystem();
        var options = Options.Create(new SessionInsightsOptions { DataRoot = root });
        var startup = new ConsentStartupState();
        startup.MarkFinished();
        return new(
            fs, options, gate ?? consent.Gate, new InsightsSalt(fs, options, access, new ListLogger<InsightsSalt>()), record, startup, database,
            new InsightsLocks(fs, options, NullLogger<InsightsLocks>.Instance), clock, logger);
    }

    public EffortRatingStoreTests()
    {
        access.TryRestrictToCurrentUser(Arg.Any<string>()).Returns(true);
        var fs = new FileSystem();
        var options = Options.Create(new SessionInsightsOptions { DataRoot = root });
        consent = new ConsentFixture(fs, root, folderAccess: access);
        consent.Versions[Kind] = 1;
        notices = new(fs, options, access, clock, NullLogger<InsightsNotices>.Instance);
        database = new(fs, options, access, notices, clock, databaseLogger);
        var startup = new ConsentStartupState();
        startup.MarkFinished();
        store = new(
            fs,
            options,
            consent.Gate,
            new InsightsSalt(fs, options, access, new ListLogger<InsightsSalt>()),
            consent.Store,
            startup,
            database,
            new InsightsLocks(fs, options, NullLogger<InsightsLocks>.Instance),
            clock,
            logger);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Folder => Path.Combine(root, "insights");

    private string Db => In("insights.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task Set_AChange_KeepsTheDayAndReplacesTheRating()
    {
        await GiveAsync();
        var day = new DateOnly(2026, 12, 25);
        (await SetAsync(day)).ShouldBeNull();
        clock.Now = clock.Now.AddHours(1);

        (await SetAsync(day.AddDays(1), EffortRatingValue.Smooth)).ShouldBeNull();

        var row = (await store.ReadAsync("claude", new(day, day), Ct)).Rows.ShouldHaveSingleItem();
        row.Day.ShouldBe(day);
        row.Rating.ShouldBe(EffortRatingValue.Smooth);
        row.RatedAt.ShouldBe(clock.Now);
        row.SaltId.ShouldNotBeEmpty();
        row.ProjectHash.ShouldNotContain("made-up-project");
        (await store.ReadAsync("copilot", new(day, day), Ct)).Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task SetAndRemove_WithoutConsent_CreateNothing()
    {
        (await SetAsync(Today)).ShouldBe(InsightsRefusal.ConsentNotGiven);
        (await store.RemoveAsync("claude", Session, Ct)).ShouldBeNull();

        Directory.Exists(Folder).ShouldBeFalse();
    }

    [Fact]
    public async Task Set_DayOutsideTheRules_IsRefusedAndAnOldRatingIsNotRenewed()
    {
        await GiveAsync();
        (await SetAsync(Today.AddDays(1))).ShouldBe(InsightsRefusal.DayInFuture);
        var oldest = Today.AddMonths(-12);
        (await SetAsync(oldest.AddDays(-1))).ShouldBe(InsightsRefusal.DayPastRetention);
        (await SetAsync(oldest)).ShouldBeNull();
        clock.Now = clock.Now.AddDays(1);

        (await SetAsync(Today)).ShouldBe(InsightsRefusal.DayPastRetention);
    }

    [Fact]
    public async Task Set_LocalMondayWhileUtcIsSunday_AcceptsThatMonday()
    {
        await GiveAsync();
        clock.Now = new(2026, 12, 28, 0, 30, 0, TimeSpan.FromHours(1));
        var monday = new DateOnly(2026, 12, 28);

        (await SetAsync(monday)).ShouldBeNull();

        var row = (await store.ReadAsync("claude", EffortRatingRules.Week(monday), Ct)).Rows.ShouldHaveSingleItem();
        row.RatedAt.Offset.ShouldBe(TimeSpan.FromHours(1));
    }

    [Fact]
    public async Task Remove_AStoredRating_ClearsIt()
    {
        await GiveAsync();
        await SetAsync(Today);

        (await store.RemoveAsync("claude", Session, Ct)).ShouldBeNull();

        (await ReadAllAsync()).Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task Set_AValueOutsideTheThree_Throws() =>
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => SetAsync(Today, (EffortRatingValue)3));

    [Theory]
    [InlineData("""{"clearedAt":"2026-12-29T09:00:00.000Z"}""", "delete_pending")]
    [InlineData("""{"mine":1}""", null)]
    public async Task Set_WithADeleteMarker_IsRefusedUnlessItIsAnotherProgramsFile(string marker, string? reason)
    {
        await GiveAsync();
        File.WriteAllText(Path.Combine(root, "insights.delete-pending"), marker);

        ((await SetAsync(Today))?.Reason).ShouldBe(reason);
    }

    [Fact]
    public async Task WithdrawPending_NothingIsReadWrittenOrRemoved()
    {
        await GiveAsync();
        await SetAsync(Today);
        (await consent.Service.WithdrawAsync(Kind, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);
        await GiveAsync();

        (await ReadAllAsync()).Refusal.ShouldBe(InsightsRefusal.WithdrawPending);
        (await SetAsync(Today)).ShouldBe(InsightsRefusal.WithdrawPending);
        (await store.RemoveAsync("claude", Session, Ct)).ShouldBe(InsightsRefusal.WithdrawPending);
    }

    [Fact]
    public async Task ANewerDatabase_IsReportedAndLeftAsItIs()
    {
        await GiveAsync();
        await SetAsync(Today);
        Sql("PRAGMA user_version=99");
        // The store's pooled connection would otherwise checkpoint when the store clears the pools.
        SqliteConnection.ClearAllPools();
        var before = Snapshot();

        (await SetAsync(Today, EffortRatingValue.Smooth)).ShouldBe(InsightsRefusal.DatabaseNewer);
        (await ReadAllAsync()).Refusal.ShouldBe(InsightsRefusal.DatabaseNewer);
        (await store.RemoveAsync("claude", Session, Ct)).ShouldBe(InsightsRefusal.DatabaseNewer);
        await store.PurgeAsync(Ct);

        Snapshot().ShouldBe(before);
    }

    [Fact]
    public async Task NewDatabase_KeepsTheTraceTextInItsFirstPage()
    {
        await GiveAsync();
        await SetAsync(Today);
        Sql("PRAGMA wal_checkpoint(TRUNCATE)");

        var page = Bytes(Db).Take(4096).ToArray();

        Encoding.UTF8.GetString(page).ShouldContain(DatabaseMigrations.EffortRatingsTable);
    }

    [Fact]
    public async Task Purge_RemovesBySessionDayAndLeavesNoBytes()
    {
        await GiveAsync();
        clock.Now = clock.Now.AddDays(-2);
        (await SetAsync(clock.Today.AddMonths(-12))).ShouldBeNull();
        (await SetAsync(clock.Today, session: "made-up-kept")).ShouldBeNull();
        // On the day of the purge: exactly 12 months back, and 12 months less a day. Both are still kept.
        (await SetAsync(clock.Today.AddDays(1).AddMonths(-12), session: "made-up-edge")).ShouldBeNull();
        (await SetAsync(clock.Today.AddDays(1).AddMonths(-12).AddDays(1), session: "made-up-less")).ShouldBeNull();
        clock.Now = clock.Now.AddDays(1);
        // Open beside the purge: the last close of a database would checkpoint by itself and hide a missing one.
        using var other = Open();
        Scalar(other, "SELECT count(*) FROM effort_ratings").ShouldBe(4);

        await store.PurgeAsync(Ct);

        (await ReadAllAsync()).Rows.Select(r => r.SessionId).ShouldBe(["made-up-edge", "made-up-less", "made-up-kept"]);
        Holds(Db, Session).ShouldBeFalse();
        Holds(Db + "-wal", Session).ShouldBeFalse();
    }

    [Theory]
    [InlineData("mark", false)]
    [InlineData("mark", true)]
    [InlineData("version", false)]
    [InlineData("version", true)]
    [InlineData("both", true)]
    public async Task Purge_OurDatabaseWithADamagedHeader_IsRestoredAndPurged(string damaged, bool walHoldsData)
    {
        await StoreOldRatingAsync();
        if (damaged != "mark")
        {
            Sql("PRAGMA user_version=0");
        }

        if (damaged != "version")
        {
            Sql("PRAGMA application_id=0");
        }

        using var keeper = walHoldsData ? KeepAWal() : null;

        await store.PurgeAsync(Ct);
        await store.PurgeAsync(Ct);

        (await ReadAllAsync()).Rows.ShouldNotContain(r => r.SessionId == Session);
        using var connection = Open();
        Scalar(connection, "PRAGMA application_id").ShouldBe(OwnInsightsFiles.DatabaseApplicationId);
        Scalar(connection, "PRAGMA user_version").ShouldBe(1);
        databaseLogger.Entries.Count(e => e.Message.Contains("is restored", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Theory]
    [InlineData("CREATE TABLE mine (x)")]
    [InlineData("CREATE INDEX mine ON effort_ratings (day)")]
    [InlineData("CREATE TRIGGER mine AFTER DELETE ON meta BEGIN SELECT 1; END")]
    [InlineData("CREATE VIEW mine AS SELECT 1")]
    [InlineData("DROP TABLE meta")]
    [InlineData("PRAGMA user_version=99")]
    [InlineData("PRAGMA user_version=2")]
    public async Task AFileThatOnlyLooksLikeOurs_StaysByteForByteAndIsReported(string change)
    {
        await StoreOldRatingAsync();
        Sql("PRAGMA application_id=0");
        Sql(change);
        Sql("PRAGMA wal_checkpoint(TRUNCATE)");
        using var keeper = KeepAWal();
        var before = Snapshot();

        (await ReadAllAsync()).IsRefused.ShouldBeTrue();
        await store.PurgeAsync(Ct);

        Snapshot().ShouldBe(before);
        databaseLogger.Entries.ShouldNotContain(e => e.Message.Contains("is restored", StringComparison.Ordinal));
        logger.Entries.ShouldContain(e => e.Message.Contains("insights.db holds effort ratings", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Purge_AnotherProgramsCorruptDatabase_IsLeftAsItIs()
    {
        Directory.CreateDirectory(Folder);
        Sql("CREATE TABLE mine (x); INSERT INTO mine VALUES (zeroblob(20000))");
        var bytes = Bytes(Db);
        bytes.AsSpan(4096).Fill(0xFF);
        File.WriteAllBytes(Db, bytes);
        var before = Snapshot();

        await store.PurgeAsync(Ct);

        Snapshot().ShouldBe(before);
        Directory.GetFiles(Folder, "insights.corrupt-*").ShouldBeEmpty();
    }

    /// <summary>
    /// As after a crash: a -wal with commits and no open connection, so that a writing check would move them into the file.
    /// </summary>
    [Fact]
    public async Task Purge_ALookalikeWithAWalLeftByACrash_IsLeftAsItIs()
    {
        await StoreOldRatingAsync();
        Sql("PRAGMA application_id=0");
        Sql("CREATE TABLE mine (x)");
        byte[] main, wal;
        using (var connection = Open())
        {
            Scalar(connection, "PRAGMA wal_autocheckpoint=0");
            Scalar(connection, "INSERT INTO mine VALUES (1)");
            main = Bytes(Db);
            wal = Bytes(Db + "-wal");
        }

        SqliteConnection.ClearAllPools();
        File.WriteAllBytes(Db, main);
        File.WriteAllBytes(Db + "-wal", wal);
        File.Delete(Db + "-shm");
        wal.ShouldNotBeEmpty();
        var before = Snapshot();

        await store.PurgeAsync(Ct);
        SqliteConnection.ClearAllPools();

        Snapshot().ShouldBe(before);
    }

    /// <summary>A damaged file that shows our table is corrupt whatever else it holds: the integrity check comes first.</summary>
    [Fact]
    public async Task Purge_ADamagedPageInADatabaseWithOurTableAndAnExtraOne_IsRenamedAside()
    {
        await StoreOldRatingAsync();
        Sql("PRAGMA application_id=0");
        Sql("CREATE TABLE mine (x); INSERT INTO mine VALUES (zeroblob(20000))");
        Sql("PRAGMA wal_checkpoint(TRUNCATE)");
        SqliteConnection.ClearAllPools();
        var bytes = Bytes(Db);
        bytes.AsSpan(bytes.Length - 4096).Fill(0xFF);
        File.WriteAllBytes(Db, bytes);

        await store.PurgeAsync(Ct);

        File.Exists(Db).ShouldBeFalse();
        Directory.GetFiles(Folder, "insights.corrupt-*.db").ShouldHaveSingleItem();
    }

    /// <summary>The database was already checked by this process, so only the check of the damaged header can find it.</summary>
    [Theory]
    [InlineData("PRAGMA application_id=0")]
    [InlineData("PRAGMA user_version=0")]
    public async Task Purge_OurDamagedDatabaseThatFailsTheQuickCheck_IsRenamedAsideAndDeletedAtTheNextRun(string damage)
    {
        await StoreOldRatingAsync();
        (await ReadAllAsync()).IsRefused.ShouldBeFalse();
        Sql("PRAGMA ignore_check_constraints=1; UPDATE effort_ratings SET rating = 'mine'");
        Sql(damage);
        Sql("PRAGMA wal_checkpoint(TRUNCATE)");

        await store.PurgeAsync(Ct);
        File.Exists(Db).ShouldBeFalse();
        Directory.GetFiles(Folder, "insights.corrupt-*.db").ShouldHaveSingleItem();

        await store.PurgeAsync(Ct);
        Directory.GetFiles(Folder, "insights.corrupt-*").ShouldBeEmpty();
    }

    [Fact]
    public async Task Purge_ACorruptDatabase_IsRenamedAsideSurvivesThatRunAndGoesAtTheNext()
    {
        await GiveAsync();
        await SetAsync(Today);
        Sql("PRAGMA wal_checkpoint(TRUNCATE)");
        SqliteConnection.ClearAllPools();
        var bytes = Bytes(Db);
        bytes.AsSpan(4096).Fill(0xFF);
        File.WriteAllBytes(Db, bytes);

        await store.PurgeAsync(Ct);
        Directory.GetFiles(Folder, "insights.corrupt-*.db").ShouldHaveSingleItem();

        await store.PurgeAsync(Ct);
        Directory.GetFiles(Folder, "insights.corrupt-*").ShouldBeEmpty();
    }

    [Fact]
    public async Task AHeldDatabase_IsLeftAndReportedByEveryOperation()
    {
        await StoreOldRatingAsync();
        var before = Snapshot();

        using (new FileStream(Db, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (await SetAsync(Today)).ShouldBe(InsightsRefusal.DatabaseUnreadable);
            (await ReadAllAsync()).Refusal.ShouldBe(InsightsRefusal.DatabaseUnreadable);
            (await store.RemoveAsync("claude", Session, Ct)).ShouldBe(InsightsRefusal.DatabaseUnreadable);
            await store.PurgeAsync(Ct);
        }

        Snapshot().ShouldBe(before);
        databaseLogger.Entries.ShouldContain(e => e.Message.Contains("Unreadable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Purge_ABlockedCheckpoint_ReturnsAndTheNextRunErasesTheBytes()
    {
        await StoreOldRatingAsync();
        using var other = Open();
        Scalar(other, "BEGIN; SELECT count(*) FROM effort_ratings");

        await store.PurgeAsync(Ct);
        logger.Entries.ShouldContain(e => e.Message.Contains("blocked", StringComparison.Ordinal));
        Scalar(other, "COMMIT");

        await store.PurgeAsync(Ct);

        Holds(Db, Session).ShouldBeFalse();
        Holds(Db + "-wal", Session).ShouldBeFalse();
    }

    [Fact]
    public async Task Purge_OneRun_DeletesATraceCopyAndKeepsWhatMayBeSomebodyElses()
    {
        const string Json = "insights.corrupt-20261202T080000Z.db";
        const string Foreign = "insights.corrupt-20261203T080000Z.db";
        await MakeCopyAsync("trace in the first page");
        File.WriteAllText(In(Json), $$"""{"note":"{{DatabaseMigrations.EffortRatingsTable}}"}""");
        using (var connection = Open())
        {
            Scalar(connection, $"PRAGMA journal_mode=WAL; PRAGMA application_id={OwnInsightsFiles.DatabaseApplicationId}; CREATE TABLE t (x)");
            File.WriteAllBytes(In(Json + "-wal"), Bytes(Db + "-wal"));
        }

        SqliteConnection.ClearAllPools();
        File.Delete(Db);
        Sql("CREATE TABLE mine (x)", In(Foreign));
        File.WriteAllText(In(Foreign + "-shm"), "x");
        string[] kept = [Json, Json + "-wal", Foreign, Foreign + "-shm"];
        var before = kept.Select(name => Convert.ToHexString(Bytes(In(name)))).ToList();
        foreach (var name in new[] { OldCopy, Json, Foreign })
        {
            notices.Record(InsightsNoticeEvent.Renamed, name);
        }

        await store.PurgeAsync(Ct);

        File.Exists(In(OldCopy)).ShouldBeFalse();
        kept.Select(name => Convert.ToHexString(Bytes(In(name)))).ShouldBe(before);
        foreach (var name in new[] { Json, Foreign })
        {
            databaseLogger.Entries.ShouldContain(e => e.Message.Contains(name, StringComparison.Ordinal)
                && !e.Message.Contains(root, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task Purge_ACopyAcknowledgedEarly_GoesAfterARestart()
    {
        await MakeCopyAsync("marked");
        var notice = notices.Record(InsightsNoticeEvent.Renamed, OldCopy);
        notices.Acknowledge(notice.Id).ShouldBeTrue();

        database.Repair();
        notices.List().ShouldHaveSingleItem().Id.ShouldBe(notice.Id);
        await store.PurgeAsync(Ct);

        File.Exists(In(OldCopy)).ShouldBeFalse();
        notices.List().ShouldHaveSingleItem().Event.ShouldBe(InsightsNoticeEvent.Deleted);
    }

    [Fact]
    public async Task Use_OurDatabaseWithADamagedMark_DoesNotRestoreIt()
    {
        await StoreOldRatingAsync();
        Sql("PRAGMA application_id=0");
        var before = Snapshot();

        database.Use(create: false, open => open.Status).ShouldBe(DatabaseOpenStatus.NotOurs);

        Snapshot().ShouldBe(before);
    }

    [Fact]
    public async Task Purge_AWalWithoutItsDatabase_IsLeftAndReported()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Db + "-wal", "x");

        await store.PurgeAsync(Ct);

        File.Exists(Db + "-wal").ShouldBeTrue();
        logger.Entries.ShouldContain(e => e.Message.Contains("insights.db-wal is left", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Purge_AnotherProgramsDatabaseWithOurTableTextOnALaterPage_IsKept()
    {
        Directory.CreateDirectory(Folder);
        var text = DatabaseMigrations.EffortRatingsTable.Replace("'", "''", StringComparison.Ordinal);
        Sql($"CREATE TABLE mine (x); INSERT INTO mine VALUES (zeroblob(20000)); INSERT INTO mine VALUES ('{text}')", In(OldCopy));
        Holds(In(OldCopy), DatabaseMigrations.EffortRatingsTable).ShouldBeTrue();
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);

        await store.PurgeAsync(Ct);

        File.Exists(In(OldCopy)).ShouldBeTrue();
    }

    [Fact]
    public async Task Purge_ASideFileInUse_DoesNotStopTheOthers()
    {
        const string Later = "insights.corrupt-20261202T080000Z.db";
        Directory.CreateDirectory(Folder);
        foreach (var name in new[] { OldCopy, Later })
        {
            File.WriteAllText(In(name + "-wal"), "x");
            notices.Record(InsightsNoticeEvent.Deleted, name);
        }

        using (new FileStream(In(OldCopy + "-wal"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await store.PurgeAsync(Ct);
        }

        File.Exists(In(Later + "-wal")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("held")]
    [InlineData("orphan")]
    public async Task HoldsInsightsData_AnUnreadableCopyAndAnOrphanedSideFile_Count(string shape)
    {
        await MakeCopyAsync("json that quotes the table");
        InsightsFiles.HoldsInsightsData(new FileSystem(), root).ShouldBeFalse();
        if (shape == "orphan")
        {
            File.Move(In(OldCopy), In(OldCopy + "-wal"));
        }

        using var held = shape == "held" ? new FileStream(In(OldCopy), FileMode.Open, FileAccess.Read, FileShare.None) : null;

        InsightsFiles.HoldsInsightsData(new FileSystem(), root).ShouldBeTrue();
    }

    [Fact]
    public async Task UnreadableConsentRecord_NothingIsReadWrittenOrRemoved()
    {
        await GiveAsync();
        await SetAsync(Today);

        using var held = new FileStream(Path.Combine(root, ConsentStore.FileName), FileMode.Open, FileAccess.Read, FileShare.None);

        (await ReadAllAsync()).Refusal.ShouldBe(InsightsRefusal.ConsentUnreadable);
        (await SetAsync(Today)).ShouldBe(InsightsRefusal.ConsentUnreadable);
        (await store.RemoveAsync("claude", Session, Ct)).ShouldBe(InsightsRefusal.ConsentUnreadable);
    }

    [Fact]
    public async Task Read_AfterACompletedWithdrawalWithADatabaseLeft_IsRefused()
    {
        await GiveAsync();
        await SetAsync(Today);
        (await consent.Service.WithdrawAsync(Kind, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);
        var at = KindWithdrawal.Of(consent.Store.Load(), Kind, null).WithdrawnAt!.Value;
        File.WriteAllText(Path.Combine(root, "insights.withdraw-done"), $$"""{"withdrawnAt":"{{KindWithdrawal.Text(at)}}"}""");

        (await ReadAllAsync()).Refusal.ShouldBe(InsightsRefusal.WithdrawPending);

        SqliteConnection.ClearAllPools();
        File.Delete(Db);
        var read = await ReadAllAsync();
        read.IsRefused.ShouldBeFalse();
        read.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task Set_WithAStaleDeleteRow_RemovesIt()
    {
        await GiveAsync();
        await SetAsync(Today);
        Sql("INSERT INTO meta (key, value) VALUES ('delete_pending:effort-ratings', 'x')");

        await SetAsync(Today, EffortRatingValue.Smooth);

        using var connection = Open();
        Scalar(connection, "SELECT count(*) FROM meta").ShouldBe(0);
    }

    [Theory]
    [InlineData("marked")]
    [InlineData("trace in the first page")]
    [InlineData("large, mark in the wal")]
    public async Task Purge_ACopyOfOurs_GoesWithItsSideFilesAndOneDeletedNotice(string shape)
    {
        await MakeCopyAsync(shape);
        File.WriteAllText(In(OldCopy + "-shm"), "x");
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);

        await store.PurgeAsync(Ct);
        await store.PurgeAsync(Ct);

        Directory.GetFiles(Folder, "insights.corrupt-*").ShouldBeEmpty();
        notices.List().Count(n => n.Event == InsightsNoticeEvent.Deleted && n.File == OldCopy).ShouldBe(1);
    }

    [Theory]
    [InlineData("json that quotes the table")]
    [InlineData("another program's database")]
    public async Task Purge_AFileThatMayBeSomebodyElses_IsKept(string shape)
    {
        await MakeCopyAsync(shape);
        var before = Bytes(In(OldCopy));
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);

        await store.PurgeAsync(Ct);

        Bytes(In(OldCopy)).ShouldBe(before);
        notices.List().ShouldNotContain(n => n.Event == InsightsNoticeEvent.Deleted);
        databaseLogger.Entries.ShouldContain(e => e.Message.Contains(OldCopy, StringComparison.Ordinal)
            && !e.Message.Contains(root, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Purge_ACopyWithoutANoticeWhenTheRunBegan_GoesAtTheNextRun()
    {
        await MakeCopyAsync("marked");
        var begun = database.NoticedCopies();
        database.Repair();

        await store.PurgeAsync(begun, Ct);
        File.Exists(In(OldCopy)).ShouldBeTrue();

        await store.PurgeAsync(Ct);
        File.Exists(In(OldCopy)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("trace in the first page", "")]
    [InlineData("large, mark in the wal", "-wal")]
    public async Task Purge_AHeldCopyOrWal_IsKeptWithoutANoticeAndGoesAfterRelease(string shape, string held)
    {
        await MakeCopyAsync(shape);
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);
        using (new FileStream(In(OldCopy + held), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await store.PurgeAsync(Ct);
            File.Exists(In(OldCopy)).ShouldBeTrue();
            notices.List().ShouldNotContain(n => n.Event == InsightsNoticeEvent.Deleted);
        }

        await store.PurgeAsync(Ct);

        Directory.GetFiles(Folder, "insights.corrupt-*").ShouldBeEmpty();
    }

    [Fact]
    public async Task Purge_ASideFileThatAStoppedDeleteLeft_Goes()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(In(OldCopy + "-wal"), "x");
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);
        notices.Record(InsightsNoticeEvent.Deleted, OldCopy);
        clock.Now = clock.Now.AddMonths(13);
        notices.RemoveExpired();
        notices.List().Count.ShouldBe(2);

        await store.PurgeAsync(Ct);

        File.Exists(In(OldCopy + "-wal")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("json that quotes the table", false)]
    [InlineData("marked", true)]
    public async Task HoldsInsightsData_ACopy_CountsUnlessItMayBeSomebodyElses(string shape, bool counts)
    {
        await MakeCopyAsync(shape);

        InsightsFiles.HoldsInsightsData(new FileSystem(), root).ShouldBe(counts);
    }

    /// <summary>
    /// An older copy of ours must not get the -wal in place of the later foreign one, and our mark in the -wal that is still to be
    /// moved must not make the foreign copy ours.
    /// </summary>
    [Fact]
    public async Task Repair_TheLatestNoticedCopyIsSomebodyElses_TheWalIsNotMovedToAnyCopy()
    {
        const string Foreign = "insights.corrupt-20261202T080000Z.db";
        await MakeCopyAsync("marked");
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);
        Sql("CREATE TABLE mine (x)", In(Foreign));
        clock.Now = clock.Now.AddHours(1);
        notices.Record(InsightsNoticeEvent.Renamed, Foreign);
        byte[] wal;
        using (var connection = Open())
        {
            Scalar(connection, $"PRAGMA journal_mode=WAL; PRAGMA application_id={OwnInsightsFiles.DatabaseApplicationId}; CREATE TABLE t (x)");
            wal = Bytes(Db + "-wal");
        }

        File.Delete(Db);
        File.WriteAllBytes(Db + "-wal", wal);
        DatabaseVersionProbe.WalHasOwnMark(new MemoryStream(wal)).ShouldBeTrue();

        database.Repair();

        File.Exists(Db + "-wal").ShouldBeTrue();
        File.Exists(In(OldCopy + "-wal")).ShouldBeFalse();
        File.Exists(In(Foreign + "-wal")).ShouldBeFalse();
    }

    [Fact]
    public async Task Run_CorruptionMetByTheWork_RenamesTheDatabaseAside()
    {
        await GiveAsync();
        await SetAsync(Today);

        var open = database.Run(create: false, _ => throw new SqliteException("made up", 11));

        open.Status.ShouldBe(DatabaseOpenStatus.Corrupt);
        File.Exists(In(open.RenamedTo!)).ShouldBeTrue();
        (await ReadAllAsync()).Refusal.ShouldBe(InsightsRefusal.DatabaseAwaitsUser);
    }

    private DateOnly Today => clock.Today;

    /// <summary>A rating that is past retention now, in a database whose table text is in the main file.</summary>
    private async Task StoreOldRatingAsync()
    {
        await GiveAsync();
        clock.Now = clock.Now.AddDays(-2);
        (await SetAsync(clock.Today.AddMonths(-12))).ShouldBeNull();
        clock.Now = clock.Now.AddDays(2);
        Sql("PRAGMA wal_checkpoint(TRUNCATE)");
        SqliteConnection.ClearAllPools();
    }

    /// <summary>A commit that stays in the -wal for as long as the connection is open.</summary>
    private SqliteConnection KeepAWal()
    {
        var connection = Open();
        Scalar(connection, "UPDATE effort_ratings SET salt_id = salt_id || 'x'");
        new FileInfo(Db + "-wal").Length.ShouldBeGreaterThan(0);
        return connection;
    }

    private string In(string name) => Path.Combine(Folder, name);

    private async Task GiveAsync() =>
        (await consent.Service.GiveAsync(Kind, Shown, Ct)).ShouldBe(ConsentChangeResult.Done);

    private Task<InsightsRefusal?> SetAsync(DateOnly day, EffortRatingValue value = EffortRatingValue.HardGoing, string session = Session) =>
        store.SetAsync(new("claude", session, "made-up-project", day, value), Ct);

    private Task<InsightsRead<EffortRating>> ReadAllAsync() =>
        store.ReadAsync("claude", new(DateOnly.MinValue, DateOnly.MaxValue), Ct);

    private SqliteConnection Open(string? path = null)
    {
        var connection = new SqliteConnection($"Data Source={path ?? Db};Pooling=False");
        connection.Open();
        return connection;
    }

    private void Sql(string sql, string? path = null)
    {
        using var connection = Open(path);
        Scalar(connection, sql);
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar() is long value ? value : 0;
    }

    private static byte[] Bytes(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        return copy.ToArray();
    }

    private static bool Holds(string path, string text) =>
        File.Exists(path) && Bytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0;

    private List<string> Snapshot() =>
        [.. Directory.GetFiles(Folder, "insights.db*").Order().Where(p => !p.EndsWith("-shm", StringComparison.Ordinal))
            .Select(p => p + Convert.ToHexString(Bytes(p)))];

    /// <summary>Leaves a file of one shape under the name of a renamed-aside database.</summary>
    private async Task MakeCopyAsync(string shape)
    {
        Directory.CreateDirectory(Folder);
        var copy = In(OldCopy);
        switch (shape)
        {
            case "json that quotes the table":
                File.WriteAllText(copy, $$"""{"note":"{{DatabaseMigrations.EffortRatingsTable}}"}""");
                return;
            case "another program's database":
                Sql("CREATE TABLE mine (x)", copy);
                return;
        }

        await GiveAsync();
        await SetAsync(Today);
        using (var connection = Open())
        {
            if (shape == "large, mark in the wal")
            {
                // A commit that writes page 1 while the connection is open, so that the mark is in the -wal.
                Scalar(connection, $"PRAGMA application_id={OwnInsightsFiles.DatabaseApplicationId}");
                File.WriteAllBytes(copy + "-wal", Bytes(Db + "-wal"));
                using var large = File.Create(copy);
                large.Write("damaged"u8);
                large.SetLength(InsightsFiles.MaxContentBytes + 1);
            }
            else
            {
                Scalar(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
            }
        }

        SqliteConnection.ClearAllPools();
        if (shape != "large, mark in the wal")
        {
            var bytes = Bytes(Db);
            if (shape == "trace in the first page")
            {
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(68), 0);
            }

            File.WriteAllBytes(copy, bytes);
        }

        File.Delete(Db);
        if (shape != "marked")
        {
            // Without the trace the purge would keep it.
            InsightsFiles.IsRemovableCopy(new FileSystem(), copy).ShouldBeFalse();
        }
    }

    private sealed class LocalClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);

        public DateOnly Today => DateOnly.FromDateTime(Now.DateTime);

        public override TimeZoneInfo LocalTimeZone =>
            TimeZoneInfo.CreateCustomTimeZone("test", Now.Offset, "test", "test");

        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    }
}
