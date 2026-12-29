using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>Delete, withdrawal, export and the start and consent wiring of the effort ratings (#629).</summary>
public sealed partial class EffortRatingStoreTests
{
    private string Marker => Path.Combine(root, "insights.delete-pending");

    private string WithdrawDone => Path.Combine(root, "insights.withdraw-done");

    private string ConsentFile => Path.Combine(root, ConsentStore.FileName);

    [Fact]
    public async Task Delete_LeavesNoByteNoCopyAndNoMarker_AndAnOlderSessionCanBeRatedAgain()
    {
        await StoreOldRatingAsync();
        for (var i = 0; i < 200; i++)
        {
            await SetAsync(Today, session: "made-up-many-" + i);
        }

        Sql("PRAGMA wal_checkpoint(TRUNCATE)");
        var size = new FileInfo(Db).Length;
        File.WriteAllText(In(OldCopy), Session);
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);
        // Open beside the delete: the last close would checkpoint by itself and hide a missing one.
        using var other = Open();
        Scalar(other, "SELECT count(*) FROM effort_ratings").ShouldBe(201);

        (await store.DeleteAsync(Ct)).KeptFiles.ShouldBeEmpty();

        Holds(Db, Session).ShouldBeFalse();
        Holds(Db + "-wal", Session).ShouldBeFalse();
        // The main file shrinks only when the VACUUM was followed by a checkpoint.
        new FileInfo(Db).Length.ShouldBeLessThan(size);
        Scalar(other, "PRAGMA freelist_count").ShouldBe(0);
        Scalar(other, "PRAGMA application_id").ShouldBe(OwnInsightsFiles.DatabaseApplicationId);
        Scalar(other, "PRAGMA user_version").ShouldBe(1);
        Scalar(other, "SELECT count(*) FROM meta").ShouldBe(0);
        Files("insights.corrupt-*").ShouldBeEmpty();
        File.Exists(Marker).ShouldBeFalse();
        notices.List().ShouldContain(n => n.Event == InsightsNoticeEvent.Renamed && n.AcknowledgedAt != null);
        (await SetAsync(Today.AddDays(-30))).ShouldBeNull();
        (await ReadAllAsync()).Rows.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Delete_NothingStored_CreatesNothing()
    {
        (await store.DeleteAsync(Ct)).KeptFiles.ShouldBeEmpty();

        Directory.Exists(Folder).ShouldBeFalse();
        File.Exists(Marker).ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_AfterAPurgeTookTheCopy_LiftsTheOpenNotice()
    {
        await GiveAsync();
        await MakeCopyAsync("marked");
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);
        await store.PurgeAsync(Ct);
        (await SetAsync(Today)).ShouldBe(InsightsRefusal.DatabaseAwaitsUser);

        await store.DeleteAsync(Ct);

        (await SetAsync(Today)).ShouldBeNull();
    }

    [Theory]
    [InlineData("before the transaction", 0)]
    [InlineData("after the commit", 1)]
    [InlineData("stale row, then a rating", 0)]
    public async Task Start_WithADeleteMarker_FinishesTheDelete(string crash, int left)
    {
        await GiveAsync();
        await SetAsync(Today);
        if (crash == "after the commit")
        {
            // The commit left the row; the rating came after it, past the write surface, which the marker would refuse.
            Sql("INSERT INTO meta (key, value) VALUES ('delete_pending:effort-ratings', 'x')");
        }
        else if (crash == "stale row, then a rating")
        {
            Sql("INSERT INTO meta (key, value) VALUES ('delete_pending:effort-ratings', 'x')");
            await SetAsync(Today, EffortRatingValue.Smooth);
        }

        File.WriteAllText(Marker, """{"clearedAt":"2026-12-29T09:00:00.000Z","schemaVersion":1}""");

        await store.StartAsync(Ct);

        File.Exists(Marker).ShouldBeFalse();
        (await ReadAllAsync()).Rows.Count.ShouldBe(left);
    }

    [Theory]
    [InlineData("BEGIN IMMEDIATE")]
    [InlineData("BEGIN; SELECT count(*) FROM effort_ratings")]
    public async Task Delete_AgainstAnotherConnection_ThrowsKeepsItsMarkerAndRefusesWrites(string hold)
    {
        await StoreOldRatingAsync();
        using (var other = Open())
        {
            Scalar(other, hold);

            await Should.ThrowAsync<IOException>(() => store.DeleteAsync(Ct));

            File.Exists(Marker).ShouldBeTrue();
            (await SetAsync(Today)).ShouldBe(InsightsRefusal.DeletePending);
            Scalar(other, "COMMIT");
        }

        await store.DailyAsync(Ct);

        File.Exists(Marker).ShouldBeFalse();
        (await ReadAllAsync()).Rows.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("json", false, false)]
    [InlineData("json", false, true)]
    [InlineData("foreign", false, false)]
    [InlineData("foreign", false, true)]
    [InlineData("foreign", true, false)]
    [InlineData("foreign", true, true)]
    [InlineData("large", false, false)]
    [InlineData("large", false, true)]
    public async Task DeleteAndWithdrawal_KeepWhatMayBeSomebodyElsesAndNameIt(string shape, bool asDatabase, bool withdraw)
    {
        await GiveAsync();
        Directory.CreateDirectory(Folder);
        var name = asDatabase ? "insights.db" : OldCopy;
        var path = In(name);
        switch (shape)
        {
            case "json":
                File.WriteAllText(path, $$"""{"note":"{{DatabaseMigrations.EffortRatingsTable}}"}""");
                break;
            case "foreign":
                Sql("CREATE TABLE mine (x)", path);
                break;
            default:
                using (var large = File.Create(path))
                {
                    large.SetLength(InsightsFiles.MaxContentBytes + 1);
                }

                break;
        }

        File.WriteAllText(path + "-shm", "x");
        var length = new FileInfo(path).Length;
        var before = Convert.ToHexString(Bytes(path).Take(4096).ToArray());
        if (withdraw)
        {
            await WithdrawAsync();
        }

        var result = withdraw ? await store.WithdrawDeleteAsync(Ct) : await store.DeleteAsync(Ct);

        result.KeptFiles.ShouldBe([name]);
        (await store.KeptFilesAsync(Ct)).ShouldBe([name]);
        new FileInfo(path).Length.ShouldBe(length);
        Convert.ToHexString(Bytes(path).Take(4096).ToArray()).ShouldBe(before);
        File.Exists(path + "-shm").ShouldBeTrue();
        logger.Entries.ShouldContain(e => e.Message.Contains(name, StringComparison.Ordinal)
            && !e.Message.Contains(root, StringComparison.OrdinalIgnoreCase));
        SqliteConnection.ClearAllPools();
        File.Delete(path);
        (await store.KeptFilesAsync(Ct)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DeleteAndWithdrawal_OurDatabaseWithALostMarkAndAnotherLayout_Go(bool asCopy, bool withdraw)
    {
        await StoreOldRatingAsync();
        Sql("PRAGMA application_id=0");
        Sql("CREATE TABLE mine (x)");
        SqliteConnection.ClearAllPools();
        if (asCopy)
        {
            File.Move(Db, In(OldCopy));
            notices.Record(InsightsNoticeEvent.Renamed, OldCopy);
        }

        if (withdraw)
        {
            await WithdrawAsync();
        }

        var result = withdraw ? await store.WithdrawDeleteAsync(Ct) : await store.DeleteAsync(Ct);

        result.KeptFiles.ShouldBeEmpty();
        Files("insights.db*").ShouldBeEmpty();
        Files("insights.corrupt-*").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("newer", false)]
    [InlineData("newer", true)]
    [InlineData("held", false)]
    [InlineData("held", true)]
    public async Task DeleteAndWithdrawal_ADatabaseOutOfReach_IsLeftAndTheyThrow(string shape, bool withdraw)
    {
        await StoreOldRatingAsync();
        if (shape == "newer")
        {
            Sql("PRAGMA user_version=99");
        }

        if (withdraw)
        {
            await WithdrawAsync();
        }

        SqliteConnection.ClearAllPools();
        var before = Snapshot();
        using (shape == "held" ? new FileStream(Db, FileMode.Open, FileAccess.Read, FileShare.None) : null)
        {
            await Should.ThrowAsync<IOException>(() => withdraw ? store.WithdrawDeleteAsync(Ct) : store.DeleteAsync(Ct));
        }

        Snapshot().ShouldBe(before);
        File.Exists(Marker).ShouldBeFalse();
        File.Exists(WithdrawDone).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteAndWithdrawal_AHeldCopy_Throw(bool withdraw)
    {
        await GiveAsync();
        await MakeCopyAsync("marked");
        if (withdraw)
        {
            await WithdrawAsync();
        }

        using (new FileStream(In(OldCopy), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Should.ThrowAsync<IOException>(() => withdraw ? store.WithdrawDeleteAsync(Ct) : store.DeleteAsync(Ct));
        }

        File.Exists(WithdrawDone).ShouldBeFalse();
        // The marker stays until the copies are gone, so that a start or a daily run repeats the delete.
        File.Exists(Marker).ShouldBe(!withdraw);
        (withdraw ? await store.WithdrawDeleteAsync(Ct) : await store.DeleteAsync(Ct)).KeptFiles.ShouldBeEmpty();
        File.Exists(In(OldCopy)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteAndItsReplay_ACorruptDatabase_LeaveNoCopy(bool atStart)
    {
        await StoreOldRatingAsync();
        var bytes = Bytes(Db);
        bytes.AsSpan(4096).Fill(0xFF);
        File.WriteAllBytes(Db, bytes);
        if (atStart)
        {
            File.WriteAllText(Marker, """{"clearedAt":"2026-12-29T09:00:00.000Z","schemaVersion":1}""");
            await store.StartAsync(Ct);
        }
        else
        {
            await store.DeleteAsync(Ct);
        }

        Files("insights.corrupt-*").ShouldBeEmpty();
        File.Exists(Db).ShouldBeFalse();
        File.Exists(Marker).ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_ACorruptDatabaseThatCannotBeRenamed_ThrowsAndKeepsItsMarker()
    {
        await StoreOldRatingAsync();
        var bytes = Bytes(Db);
        bytes.AsSpan(4096).Fill(0xFF);
        File.WriteAllBytes(Db, bytes);

        // Readable, but it cannot be moved.
        using (new FileStream(Db, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            await Should.ThrowAsync<IOException>(() => store.DeleteAsync(Ct));
        }

        File.Exists(Db).ShouldBeTrue();
        File.Exists(Marker).ShouldBeTrue();
    }

    [Theory]
    [InlineData("database")]
    [InlineData("copy")]
    public async Task Delete_OnlyASideFileIsLeft_RemovesIt(string of)
    {
        Directory.CreateDirectory(Folder);
        var side = In((of == "copy" ? OldCopy : "insights.db") + "-wal");
        File.WriteAllText(side, Session);

        await store.DeleteAsync(Ct);

        File.Exists(side).ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_AnotherProgramsFileUnderTheMarkersName_IsNotReplayed()
    {
        await GiveAsync();
        await SetAsync(Today);
        File.WriteAllText(Marker, """{"mine":1}""");

        await store.DailyAsync(Ct);

        (await ReadAllAsync()).Rows.ShouldHaveSingleItem();
        File.ReadAllText(Marker).ShouldBe("""{"mine":1}""");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Withdrawal_ThatFailedStaysPendingThroughAGive_UntilAStartOrADailyRunCompletesIt(bool daily)
    {
        await StoreOldRatingAsync();
        await MakeCopyOfTheDatabaseAsync();
        await WithdrawAsync();
        using (new FileStream(Db, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Should.ThrowAsync<IOException>(() => store.WithdrawDeleteAsync(Ct));
            await GiveAsync();
            await store.GrantAsync(Ct);

            (await ReadAllAsync()).Refusal.ShouldBe(InsightsRefusal.WithdrawPending);
            (await SetAsync(Today)).ShouldBe(InsightsRefusal.WithdrawPending);
            (await store.ExportAsync(Ct)).Refusal.ShouldBe(InsightsRefusal.WithdrawPending);
            var export = await store.BuildExportAsync(Ct);
            export["rows"].ShouldBeNull();
            export["deletionPending"]!.GetValue<bool>().ShouldBeTrue();
        }

        await (daily ? store.DailyAsync(Ct) : store.StartAsync(Ct));

        Files("insights.db*").ShouldBeEmpty();
        Files("insights.corrupt-*").ShouldBeEmpty();
        File.Exists(WithdrawDone).ShouldBeTrue();
        (await SetAsync(Today)).ShouldBeNull();
        using var connection = Open();
        Scalar(connection, "PRAGMA user_version").ShouldBe(1);
    }

    [Fact]
    public async Task Withdrawal_LeavesNothingAndTheSaltGoes_AndALostRecordRepeatsTheDelete()
    {
        await StoreOldRatingAsync();
        File.WriteAllText(Marker, """{"clearedAt":"2026-12-29T09:00:00.000Z","schemaVersion":1}""");
        await WithdrawAsync();

        await store.WithdrawDeleteAsync(Ct);

        Files("insights.db*").ShouldBeEmpty();
        File.Exists(In("insights-salt.json")).ShouldBeFalse();
        File.Exists(Marker).ShouldBeFalse();
        (await ReadAllAsync()).Rows.ShouldBeEmpty();

        // Ratings since a new give go too when the record is lost: the delete is repeated.
        await GiveAsync();
        await SetAsync(Today);
        File.Delete(WithdrawDone);
        await store.StartAsync(Ct);

        Files("insights.db*").ShouldBeEmpty();
    }

    [Fact]
    public async Task Withdrawal_ItsRecordInUseAfterANewGive_StartWaitsAndTheUsersDeleteDoesNot()
    {
        await GiveAsync();
        await WithdrawAsync();
        await store.WithdrawDeleteAsync(Ct);
        await GiveAsync();
        await SetAsync(Today);

        using (new FileStream(WithdrawDone, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await store.StartAsync(Ct);
            File.Exists(Db).ShouldBeTrue();

            await Should.ThrowAsync<IOException>(() => store.DeleteAsync(Ct));
            File.Exists(Db).ShouldBeFalse();
        }

        await store.StartAsync(Ct);
        (await SetAsync(Today)).ShouldBeNull();
    }

    [Fact]
    public async Task Start_ACompletedWithdrawalWithARestoredDatabase_DeletesIt()
    {
        await StoreOldRatingAsync();
        var backup = Bytes(Db);
        await WithdrawAsync();
        await store.WithdrawDeleteAsync(Ct);
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Db, backup);

        await store.StartAsync(Ct);

        File.Exists(Db).ShouldBeFalse();
    }

    [Fact]
    public async Task WithdrawDelete_WithoutAWithdrawalInTheRecord_ThrowsAndDeletesNothing()
    {
        await StoreOldRatingAsync();
        var before = Snapshot();

        await Should.ThrowAsync<IOException>(() => store.WithdrawDeleteAsync(Ct));

        Snapshot().ShouldBe(before);
    }

    [Fact]
    public async Task AnUnreadableConsentRecord_TheWithdrawDeleteThrows_TheUsersDeleteRunsAndLeavesItPending()
    {
        await StoreOldRatingAsync();
        await WithdrawAsync();

        using (new FileStream(ConsentFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Should.ThrowAsync<IOException>(() => store.WithdrawDeleteAsync(Ct));
            (await store.ExportAsync(Ct)).Refusal.ShouldBe(InsightsRefusal.ConsentUnreadable);
            using (var connection = Open())
            {
                Scalar(connection, "SELECT count(*) FROM effort_ratings").ShouldBe(1);
            }

            await store.DeleteAsync(Ct);
        }

        using (var connection = Open())
        {
            Scalar(connection, "SELECT count(*) FROM effort_ratings").ShouldBe(0);
        }

        File.Exists(WithdrawDone).ShouldBeFalse();
    }

    /// <summary>The flaw of #906: a read of the consent record that fails must never look like "nothing was withdrawn".</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DeleteAndWithdrawal_AnyReadOfTheRecordFails_NeverReturnWhileARatingIsLeft(bool withdraw, bool givenAgain)
    {
        var runsWithAFailingRead = 0;
        for (var first = 1; ; first++)
        {
            await StoreOldRatingAsync();
            await WithdrawAsync();
            if (givenAgain)
            {
                await GiveAsync();
            }

            var mock = new MockFileSystem();
            var file = new HookedFile(mock);
            mock.AddFile(ConsentFile, new MockFileData(File.ReadAllBytes(ConsentFile)));
            var reads = 0;
            var failed = 0;
            file.BeforeReadAllText = path =>
            {
                // Twice, because the record is read again after a failure.
                if (path == ConsentFile && ++reads >= first && reads - first < 2)
                {
                    failed++;
                    throw new IOException("in use", unchecked((int)0x80070020));
                }
            };
            file.BeforeReadAllBytes = file.BeforeReadAllText;
            var hooked = StoreWith(new ConsentStore(
                new HookedFileSystem(mock, file, mock.Directory),
                Options.Create(new SessionInsightsOptions { DataRoot = root }),
                consent.FileAccess));

            var refused = false;
            try
            {
                await (withdraw ? hooked.WithdrawDeleteAsync(Ct) : hooked.DeleteAsync(Ct));
            }
            catch (IOException)
            {
                refused = true;
            }

            SqliteConnection.ClearAllPools();
            (refused || !Files("insights.db*").Any(p => Holds(p, Session)))
                .ShouldBeTrue($"the reads from number {first} failed");

            // Once the record is free again, the withdrawal can be completed, and the next run starts clean.
            await store.WithdrawDeleteAsync(Ct);
            Files("insights.db*").ShouldBeEmpty();
            File.Delete(WithdrawDone);
            File.Delete(ConsentFile);
            if (failed == 0)
            {
                refused.ShouldBeFalse();
                break;
            }

            runsWithAFailingRead++;
        }

        // Without this the test passes when the hook is not wired.
        runsWithAFailingRead.ShouldBeGreaterThan(0);
    }

    /// <summary>The GDPR check, case (c): the app forgets an unfinished withdrawal with the record, and the ratings show again.</summary>
    [Fact]
    public async Task ARecordThatIsLost_ForgetsAnUnfinishedWithdrawal()
    {
        await StoreOldRatingAsync();
        await WithdrawAsync();
        File.Move(ConsentFile, ConsentFile + ".aside");

        await store.StartAsync(Ct);

        (await ReadAllAsync()).Rows.ShouldHaveSingleItem();
        (await SetAsync(Today)).ShouldBe(InsightsRefusal.ConsentNotGiven);
        await store.DeleteAsync(Ct);
        (await ReadAllAsync()).Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task Export_HoldsTheRowsTheAnswersAndTheCopiesAndNeverTheSalt()
    {
        await GiveAsync();
        await SetAsync(Today);
        File.WriteAllText(In(OldCopy), "damaged");
        var salt = File.ReadAllText(In("insights-salt.json"));

        (await store.ExportAsync(Ct)).Rows.ShouldHaveSingleItem().Source.ShouldBe("claude");
        var export = await store.BuildExportAsync(Ct);

        var row = export["rows"]!.AsArray().ShouldHaveSingleItem()!;
        row["day"]!.GetValue<string>().ShouldBe("2026-12-29");
        row["rating"]!.GetValue<string>().ShouldBe("hardGoing");
        export["consent"]!["answers"]!.AsArray().Count.ShouldBe(1);
        export["unreadableFiles"]!.AsArray().ShouldHaveSingleItem()!["name"]!.GetValue<string>().ShouldBe(OldCopy);
        var saltValue = System.Text.Json.Nodes.JsonNode.Parse(salt)!["salt"]!.GetValue<string>();
        export.ToJsonString().ShouldNotContain(saltValue);
    }

    [Fact]
    public async Task Export_ANewerDatabase_IsNamedAndNotShownAsEmpty()
    {
        await StoreOldRatingAsync();
        Sql("PRAGMA user_version=99");

        var export = await store.BuildExportAsync(Ct);

        export["rows"].ShouldBeNull();
        export["notRead"]!.GetValue<string>().ShouldBe("database_newer");
    }

    [Fact]
    public async Task Startup_ADeleteAtAWithdrawalAndTheSaltAtAGive_WithoutARestart()
    {
        var events = Substitute.For<IInsightsConsent>();
        var startup = new EffortRatingStartup(store, database, events, NullLogger<EffortRatingStartup>.Instance);
        await startup.StartAsync(Ct);
        Directory.Exists(Folder).ShouldBeFalse();

        await GiveAsync();
        events.Changed += Raise.Event<Action<ConsentChange>>(new ConsentChange(Kind, ConsentAction.Give));
        await startup.Pending;
        File.Exists(In("insights-salt.json")).ShouldBeTrue();

        await SetAsync(Today);
        await WithdrawAsync();
        events.Changed += Raise.Event<Action<ConsentChange>>(new ConsentChange(Kind, ConsentAction.Withdraw));
        await startup.Pending;

        File.Exists(Db).ShouldBeFalse();
        await startup.StopAsync(Ct);
    }

    [Fact]
    public async Task Startup_ACopyWithoutANotice_SurvivesThatStart()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(In(OldCopy), "damaged");
        var startup = new EffortRatingStartup(store, database, Substitute.For<IInsightsConsent>(), NullLogger<EffortRatingStartup>.Instance);

        await startup.StartAsync(Ct);
        database.Repair();

        File.Exists(In(OldCopy)).ShouldBeTrue();
        notices.List().ShouldHaveSingleItem();
    }

    [Fact]
    public void Container_OffersTheStoreAndStartsItBeforeTheRepair()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Options.Create(new SessionInsightsOptions { DataRoot = root }));
        services.AddInfrastructure();
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IEffortRatingStore>().ShouldBeSameAs(provider.GetRequiredService<EffortRatingStore>());
        var insights = services.Where(s => s.ServiceType == typeof(IHostedService))
            .Select(s => s.ImplementationType)
            .Where(t => t == typeof(EffortRatingStartup) || t == typeof(InsightsDatabaseStartup));
        insights.ShouldBe([typeof(EffortRatingStartup), typeof(InsightsDatabaseStartup)]);
    }

    /// <summary>The folder goes with the salt when the last data is deleted.</summary>
    private string[] Files(string pattern) => Directory.Exists(Folder) ? Directory.GetFiles(Folder, pattern) : [];

    [Theory]
    [InlineData("DROP TABLE meta")]
    [InlineData("CREATE TABLE extra (x); PRAGMA user_version=0")]
    [InlineData("ALTER TABLE effort_ratings RENAME TO effort_ratings_old")]
    [InlineData("DROP TABLE meta; PRAGMA user_version=0")]
    public async Task Delete_OurDatabaseWithAnotherLayout_DeletesTheWholeFile(string change)
    {
        await StoreOldRatingAsync();
        Sql(change);
        SqliteConnection.ClearAllPools();

        (await store.DeleteAsync(Ct)).KeptFiles.ShouldBeEmpty();

        Files("insights.db*").ShouldBeEmpty();
        File.Exists(Marker).ShouldBeFalse();
        (await SetAsync(Today)).ShouldBeNull();
    }

    /// <summary>Ratings that the row delete does not reach: the file then goes whole, at the delete and at its replay.</summary>
    [Theory]
    [InlineData("CREATE TABLE extra AS SELECT * FROM effort_ratings", false)]
    [InlineData("CREATE TABLE extra AS SELECT * FROM effort_ratings", true)]
    [InlineData("CREATE TRIGGER keep BEFORE DELETE ON effort_ratings BEGIN SELECT RAISE(IGNORE); END", false)]
    [InlineData("CREATE TRIGGER keep BEFORE DELETE ON effort_ratings BEGIN SELECT RAISE(IGNORE); END", true)]
    [InlineData("ALTER TABLE effort_ratings RENAME COLUMN day TO made_up", false)]
    public async Task Delete_RatingsThatTheRowDeleteDoesNotReach_TheWholeFileGoes(string change, bool atStart)
    {
        await StoreOldRatingAsync();
        Sql(change);
        SqliteConnection.ClearAllPools();

        if (atStart)
        {
            File.WriteAllText(Marker, """{"clearedAt":"2026-12-29T09:00:00.000Z","schemaVersion":1}""");
            await store.StartAsync(Ct);
        }
        else
        {
            (await store.DeleteAsync(Ct)).KeptFiles.ShouldBeEmpty();
        }

        Files("insights.db*").ShouldBeEmpty();
        File.Exists(Marker).ShouldBeFalse();
    }

    /// <summary>
    /// The main file and the -wal are each judged by their own bytes: our mark in the -wal never makes a JSON document or another
    /// program's database ours, which SQLite would overwrite from that -wal.
    /// </summary>
    [Theory]
    [InlineData("json", "purge")]
    [InlineData("json", "delete")]
    [InlineData("json", "withdraw")]
    [InlineData("foreign", "purge")]
    [InlineData("foreign", "delete")]
    [InlineData("foreign", "withdraw")]
    public async Task AnotherProgramsInsightsDbBesideOurWal_StaysByteForByte(string shape, string operation)
    {
        await GiveAsync();
        Directory.CreateDirectory(Folder);
        byte[] wal;
        using (var connection = Open())
        {
            Scalar(connection, $"PRAGMA journal_mode=WAL; PRAGMA application_id={OwnInsightsFiles.DatabaseApplicationId}; CREATE TABLE t (x)");
            wal = Bytes(Db + "-wal");
        }

        SqliteConnection.ClearAllPools();
        File.Delete(Db);
        if (shape == "json")
        {
            File.WriteAllText(Db, """{"note":"made up"}""");
        }
        else
        {
            Sql("CREATE TABLE mine (x); INSERT INTO mine VALUES (1)");
            SqliteConnection.ClearAllPools();
        }

        File.WriteAllBytes(Db + "-wal", wal);
        var main = Bytes(Db);

        switch (operation)
        {
            case "purge":
                await store.DailyAsync(Ct);
                clock.Now = clock.Now.AddDays(1);
                await store.DailyAsync(Ct);
                break;
            case "delete":
                (await store.DeleteAsync(Ct)).KeptFiles.ShouldBe(["insights.db"]);
                break;
            default:
                await WithdrawAsync();
                (await store.WithdrawDeleteAsync(Ct)).KeptFiles.ShouldBe(["insights.db"]);
                break;
        }

        SqliteConnection.ClearAllPools();
        Bytes(Db).ShouldBe(main);
        Bytes(Db + "-wal").ShouldBe(wal);
        Files("insights.corrupt-*").ShouldBeEmpty();
    }

    /// <summary>Only a plain SQL error means another layout. A trigger gives another code, as busy, full and I/O errors do.</summary>
    [Fact]
    public async Task Delete_TheWorkFailsWithAnotherCode_ThrowsAndKeepsFileAndMarker()
    {
        await StoreOldRatingAsync();
        Sql("CREATE TRIGGER stop BEFORE DELETE ON effort_ratings BEGIN SELECT RAISE(ABORT, 'made up'); END");

        await Should.ThrowAsync<IOException>(() => store.DeleteAsync(Ct));

        File.Exists(Db).ShouldBeTrue();
        File.Exists(Marker).ShouldBeTrue();
    }

    [Fact]
    public async Task Start_WithADeleteMarkerAndAnUnreadableConsentRecord_ReplaysTheDelete()
    {
        await StoreOldRatingAsync();
        File.WriteAllText(Marker, """{"clearedAt":"2026-12-29T09:00:00.000Z","schemaVersion":1}""");

        using (new FileStream(ConsentFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await store.StartAsync(Ct);
        }

        File.Exists(Marker).ShouldBeFalse();
        using var connection = Open();
        Scalar(connection, "SELECT count(*) FROM effort_ratings").ShouldBe(0);
    }

    [Fact]
    public async Task Startup_TheNextStartCompletesAWithdrawal()
    {
        await StoreOldRatingAsync();
        await WithdrawAsync();

        await StartServiceAsync();

        Files("insights.db*").ShouldBeEmpty();
        File.Exists(WithdrawDone).ShouldBeTrue();
    }

    [Fact]
    public async Task Startup_PurgesACopyOfAnEarlierProcessAndAnOldRating()
    {
        await StoreOldRatingAsync();
        File.WriteAllText(In(OldCopy), "damaged");
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);

        await StartServiceAsync();

        File.Exists(In(OldCopy)).ShouldBeFalse();
        using var connection = Open();
        Scalar(connection, "SELECT count(*) FROM effort_ratings").ShouldBe(0);
    }

    [Fact]
    public async Task Set_ThatFailsHalfway_StoresNothing()
    {
        await GiveAsync();
        await SetAsync(Today);
        // The write removes the stale row of an earlier delete after it stored the rating.
        Sql("INSERT INTO meta (key, value) VALUES ('delete_pending:effort-ratings', 'x')");
        Sql("CREATE TRIGGER stop BEFORE DELETE ON meta BEGIN SELECT RAISE(ABORT, 'made up'); END");

        (await SetAsync(Today, session: "made-up-second")).ShouldBe(InsightsRefusal.DatabaseFailed);

        (await ReadAllAsync()).Rows.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Remove_ThatFails_LeavesTheRating()
    {
        await GiveAsync();
        await SetAsync(Today);
        Sql("CREATE TRIGGER stop AFTER DELETE ON effort_ratings BEGIN SELECT RAISE(ABORT, 'made up'); END");

        (await store.RemoveAsync("claude", Session, Ct)).ShouldBe(InsightsRefusal.DatabaseFailed);

        (await ReadAllAsync()).Rows.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Purge_ANewerDatabase_DoesNotSayThatADeleteRemovesIt()
    {
        await StoreOldRatingAsync();
        Sql("PRAGMA user_version=99");

        await store.PurgeAsync(Ct);

        logger.Entries.ShouldContain(e => e.Message.Contains("neither purge nor delete", StringComparison.Ordinal));
        logger.Entries.ShouldNotContain(e => e.Message.Contains("deleting the effort ratings removes it", StringComparison.Ordinal));
    }

    private async Task StartServiceAsync()
    {
        var startup = new EffortRatingStartup(store, database, Substitute.For<IInsightsConsent>(), NullLogger<EffortRatingStartup>.Instance);
        await startup.StartAsync(Ct);
        await startup.StopAsync(Ct);
    }

    private async Task WithdrawAsync() =>
        (await consent.Service.WithdrawAsync(Kind, ConsentSurface.Settings, Ct)).ShouldBe(ConsentChangeResult.Done);

    private async Task MakeCopyOfTheDatabaseAsync()
    {
        File.Copy(Db, In(OldCopy));
        notices.Record(InsightsNoticeEvent.Renamed, OldCopy);
        await Task.CompletedTask;
    }
}
