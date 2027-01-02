using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>Connections and migrations against real SQLite files (#628). Each test has a data root of its own.</summary>
public sealed class InsightsDatabaseTests : IDisposable
{
    private const int Mark = OwnInsightsFiles.DatabaseApplicationId;

    private readonly string root = Directory.CreateTempSubdirectory("si-db-").FullName;
    private readonly ISnapshotFolderAccess access = Substitute.For<ISnapshotFolderAccess>();

    public InsightsDatabaseTests() => access.TryRestrictToCurrentUser(Arg.Any<string>()).Returns(true);

    private string Folder => System.IO.Path.Combine(root, "insights");

    private string Path => System.IO.Path.Combine(Folder, "insights.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(root, recursive: true);
    }

    [Theory]
    [InlineData(5, "Corrupt", false)]
    [InlineData(11, "Corrupt", true)]
    [InlineData(26, "Corrupt", true)]
    [InlineData(5, "Busy", true)]
    [InlineData(6, "Busy", true)]
    [InlineData(8, "Other", true)]
    [InlineData(3, "Other", true)]
    [InlineData(10, "Other", true)]
    [InlineData(14, "Other", true)]
    [InlineData(1, "Other", true)]
    public void Sort_ResultCode_IsCorruptBusyOrOther(int code, string failure, bool expected) =>
        (InsightsDatabase.Sort(code).ToString() == failure).ShouldBe(expected);

    [Fact]
    public void Use_NewDatabase_HasOurMarkWalForeignKeysSecureDeleteAndMigration1()
    {
        var settings = Database().Use(create: true, open =>
        {
            open.Status.ShouldBe(DatabaseOpenStatus.Opened);
            return (
                Mark: Scalar(open.Connection!, "PRAGMA application_id"),
                Journal: Text(open.Connection!, "PRAGMA journal_mode"),
                ForeignKeys: Scalar(open.Connection!, "PRAGMA foreign_keys"),
                SecureDelete: Scalar(open.Connection!, "PRAGMA secure_delete"),
                Version: Scalar(open.Connection!, "PRAGMA user_version"),
                Tables: Text(open.Connection!, "SELECT group_concat(name) FROM sqlite_schema WHERE type='table'"));
        });

        settings.ShouldBe((Mark, "wal", 1L, 1L, 1L, "meta,effort_ratings"));
        access.Received().TryRestrictToCurrentUser(Folder);
    }

    [Fact]
    public void Use_NewDatabase_HasOurMarkInTheMainFileBeforeAnyCheckpoint()
    {
        Database().Use(create: true, open =>
        {
            // The connection is open and the migration sits in the -wal: what a crash here would leave.
            using var main = File.Open(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[100];
            main.ReadExactly(header);
            BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(68)).ShouldBe(Mark);
            BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(60)).ShouldBe(0);
            new FileInfo(Path + "-wal").Length.ShouldBeGreaterThan(32);
            return true;
        });
    }

    [Theory]
    [InlineData("none")]
    [InlineData("empty")]
    [InlineData("foreign")]
    public void Use_ZeroLengthFile_IsNewAndGetsMigration1(string wal)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path, []);
        if (wal != "none")
        {
            File.WriteAllBytes(Path + "-wal", wal == "empty" ? [] : ForeignWal());
        }

        Database().Use(create: true, open => Scalar(open.Connection!, "PRAGMA user_version")).ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Use_WithoutCreate_ADatabaseThatIsNotThereIsMissingAndNothingIsMade(bool zeroLength)
    {
        if (zeroLength)
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(Path, []);
        }

        Database().Use(create: false, open => open.Status).ShouldBe(DatabaseOpenStatus.Missing);

        Directory.Exists(Folder).ShouldBe(zeroLength);
        if (zeroLength)
        {
            new FileInfo(Path).Length.ShouldBe(0);
        }
    }

    [Fact]
    public void Use_Version0_RunsEachMigrationOnce()
    {
        Make(version: 0, Mark);
        var migrations = new[] { "CREATE TABLE a(x); INSERT INTO a VALUES (1)", "INSERT INTO a VALUES (2)" };

        Database(migrations).Use(create: false, open => Text(open.Connection!, "SELECT group_concat(x) FROM a")).ShouldBe("1,2");
        Database(migrations).Use(create: false, open => Text(open.Connection!, "SELECT group_concat(x) FROM a")).ShouldBe("1,2");
        Database([.. migrations, "INSERT INTO a VALUES (3)"])
            .Use(create: false, open => Text(open.Connection!, "SELECT group_concat(x) FROM a")).ShouldBe("1,2,3");
    }

    [Fact]
    public void Use_FailingMigration_LeavesVersionAndSchemaAsTheyWere()
    {
        Make(version: 0, Mark);

        var open = Database(["CREATE TABLE a(x)", "this is no statement"]).Use(create: false, o => (o.Status, o.ErrorCode));

        open.ShouldBe((DatabaseOpenStatus.Failed, 1));
        using var connection = Open(Path);
        Scalar(connection, "PRAGMA user_version").ShouldBe(0);
        Scalar(connection, "SELECT count(*) FROM sqlite_schema WHERE name='a'").ShouldBe(0);
    }

    [Fact]
    public void Use_Version99OfOurs_OpensReadOnlyAndIsNewer()
    {
        Make(version: 99, Mark);
        var before = File.ReadAllBytes(Path);

        var result = Database().Use(create: true, open =>
        {
            var write = Should.Throw<SqliteException>(() => Execute(open.Connection!, "CREATE TABLE b(x)"));
            return (open.Status, Write: write.SqliteErrorCode, Version: Scalar(open.Connection!, "PRAGMA user_version"));
        });

        result.ShouldBe((DatabaseOpenStatus.Newer, 8, 99L));
        SqliteConnection.ClearAllPools();
        File.ReadAllBytes(Path).ShouldBe(before);
    }

    [Fact]
    public void Use_AfterInProcessWrites_TheNextOpenSeesTheCommittedState()
    {
        var database = Database();
        database.Use(create: true, open => Execute(open.Connection!, "PRAGMA user_version=99"));

        database.Use(create: false, open => open.Status).ShouldBe(DatabaseOpenStatus.Newer);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(99, 0)]
    [InlineData(0, 0x0BADF00D)]
    [InlineData(1, 0x0BADF00D)]
    public void Use_SqliteFileWithoutOurMark_IsNotOursAndStaysByteForByte(int version, int mark)
    {
        Make(version, mark);
        var before = File.ReadAllBytes(Path);

        Database().Use(create: true, open => (open.Status, open.Connection)).ShouldBe((DatabaseOpenStatus.NotOurs, null));

        File.ReadAllBytes(Path).ShouldBe(before);
        Directory.GetFiles(Folder).ShouldBe([Path]);
    }

    [Fact]
    public void Use_GarbageFile_IsRenamedAsideWithItsSideFilesAndNoNewDatabaseIsMade()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path, new string('x', 5000));
        File.WriteAllText(Path + "-wal", new string('y', 5000));
        File.WriteAllText(Path + "-shm", "z");
        var database = Database();

        var result = database.Use(create: true, open => (open.Status, open.RenamedTo));
        var again = database.Use(create: true, open => open.Status);

        result.Status.ShouldBe(DatabaseOpenStatus.Corrupt);
        var copy = database.ListCopies().ShouldHaveSingleItem();
        copy.Name.ShouldBe(result.RenamedTo);
        copy.RenamedAt.ShouldBeInRange(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow);
        again.ShouldBe(DatabaseOpenStatus.CreationRefused);
        Names().ShouldBe([copy.Name, copy.Name + "-shm", copy.Name + "-wal", "notices.json"]);
    }

    [Fact]
    public void Use_AfterTheRenameIsAcknowledged_ANewDatabaseIsMade()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path, new string('x', 5000));
        var database = Database();
        database.Use(create: true, open => open.Status);

        Notices().Acknowledge(Notices().List().ShouldHaveSingleItem().Id);

        database.Use(create: true, open => open.Status).ShouldBe(DatabaseOpenStatus.Opened);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{\"insightsNot")]
    public void Use_TheNoticeOfACopyIsLost_NoNewDatabaseIsMadeUntilItsNewNoticeIsAcknowledged(string? left)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path, new string('x', 5000));
        var database = Database();
        var copy = database.Use(create: true, open => open.RenamedTo);
        var record = System.IO.Path.Combine(Folder, "notices.json");
        if (left is null)
        {
            File.Delete(record);
        }
        else
        {
            File.WriteAllText(record, left);
        }

        database.Use(create: true, open => open.Status).ShouldBe(DatabaseOpenStatus.CreationRefused);

        File.Exists(Path).ShouldBeFalse();
        var notice = Notices().List().ShouldHaveSingleItem();
        notice.File.ShouldBe(copy);
        Notices().Acknowledge(notice.Id);
        database.Use(create: true, open => open.Status).ShouldBe(DatabaseOpenStatus.Opened);
    }

    [Fact]
    public void Use_ACopyWithoutANoticeThatCannotBeWritten_NoNewDatabaseIsMade()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "A held file cannot be replaced on Windows only.");
        Directory.CreateDirectory(Folder);
        File.WriteAllText(System.IO.Path.Combine(Folder, "insights.corrupt-20261201T080000Z.db"), "x");
        var record = System.IO.Path.Combine(Folder, "notices.json");
        File.WriteAllText(record, "{\"insightsNotices\":[]}");
        // Readable, so that the record holds no notice, and not replaceable, so that the copy cannot get one.
        using var held = File.Open(record, FileMode.Open, FileAccess.Read, FileShare.Read);

        Database().Use(create: true, open => open.Status).ShouldBe(DatabaseOpenStatus.CreationRefused);

        File.Exists(Path).ShouldBeFalse();
    }

    [Fact]
    public void Use_AFailureThatIsNotBusy_IsRetriedUntilTheTimeout()
    {
        Make(version: 0, Mark);
        var started = TimeProvider.System.GetTimestamp();

        var result = Database(["this is no statement"], TimeSpan.FromSeconds(1.5)).Use(create: false, open => (open.Status, open.ErrorCode));

        result.ShouldBe((DatabaseOpenStatus.Failed, 1));
        TimeProvider.System.GetElapsedTime(started).ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    public void Use_AfterARename_QuickCheckRunsAgain()
    {
        Make(version: 1, Mark);
        var database = Database();
        database.Use(create: false, open => open.Status).ShouldBe(DatabaseOpenStatus.Opened);
        SqliteConnection.ClearAllPools();
        File.WriteAllText(Path, new string('x', 5000));
        database.Use(create: false, open => open.RenamedTo).ShouldNotBeNull();

        MakeWithABrokenDataPage(version: 1);

        database.Use(create: false, open => open.Status).ShouldBe(DatabaseOpenStatus.Corrupt);
    }

    [Fact]
    public void Use_AnOpenThatOpensNothing_HasStillClosedThePooledConnections()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "An open file cannot be moved on Windows only.");
        Make(version: 0, mark: 0);
        using (var pooled = new SqliteConnection($"Data Source={Path}"))
        {
            pooled.Open();
            Scalar(pooled, "PRAGMA user_version");
        }

        Database().Use(create: false, open => open.Status).ShouldBe(DatabaseOpenStatus.NotOurs);

        Should.NotThrow(() => File.Move(Path, Path + ".moved"));
    }

    [Fact]
    public void Use_FileThatFailsQuickCheck_IsRenamedAside()
    {
        MakeWithABrokenDataPage(version: 1);

        var result = Database().Use(create: false, open => (open.Status, open.RenamedTo));

        result.Status.ShouldBe(DatabaseOpenStatus.Corrupt);
        result.RenamedTo.ShouldNotBeNull();
        File.Exists(Path).ShouldBeFalse();
    }

    [Fact]
    public void Use_NewerFileThatWouldFailQuickCheck_IsNotRenamedAndStaysByteForByte()
    {
        MakeWithABrokenDataPage(version: 99);
        var before = File.ReadAllBytes(Path);

        Database().Use(create: true, open => (open.Status, open.RenamedTo)).ShouldBe((DatabaseOpenStatus.Newer, null));

        SqliteConnection.ClearAllPools();
        File.ReadAllBytes(Path).ShouldBe(before);
    }

    [Fact]
    public void Use_GoodHeaderButBrokenPages_IsCorruptByTheResultCode()
    {
        Make(version: 0, Mark);
        var bytes = File.ReadAllBytes(Path);
        bytes.AsSpan(100).Fill(0xFF);
        File.WriteAllBytes(Path, bytes);

        var result = Database().Use(create: false, open => (open.Status, open.ErrorCode));

        result.Status.ShouldBe(DatabaseOpenStatus.Corrupt);
        result.ErrorCode.ShouldBeOneOf(11, 26);
        File.Exists(Path).ShouldBeFalse();
        Database().ListCopies().ShouldHaveSingleItem();
    }

    [Fact]
    public void Use_BusyFile_IsRetriedUntilTheTimeoutAndReportedWithoutARename()
    {
        Make(version: 0, Mark);
        using var holder = Open(Path);
        Execute(holder, "BEGIN IMMEDIATE");
        var started = TimeProvider.System.GetTimestamp();

        var result = Database(timeout: TimeSpan.FromSeconds(1.5)).Use(create: false, open => (open.Status, open.ErrorCode));

        result.ShouldBe((DatabaseOpenStatus.Busy, 5));
        TimeProvider.System.GetElapsedTime(started).ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1.5));
        Directory.GetFiles(Folder).Select(System.IO.Path.GetFileName).ShouldNotContain(name => name!.Contains("corrupt"));
        File.Exists(Path).ShouldBeTrue();
    }

    [Fact]
    public void Use_ReadOnlyFile_IsReportedWithItsCodeAsNeitherCorruptNorNewer()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The read-only attribute as Windows applies it.");
        Make(version: 0, Mark);
        File.SetAttributes(Path, FileAttributes.ReadOnly);

        Database().Use(create: false, open => (open.Status, open.ErrorCode)).ShouldBe((DatabaseOpenStatus.Failed, 8));
    }

    [Fact]
    public void Use_FileHeldWithoutSharing_IsUnreadable()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "File sharing is Windows behaviour.");
        Make(version: 1, Mark);
        using var held = File.Open(Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Database().Use(create: true, open => open.Status).ShouldBe(DatabaseOpenStatus.Unreadable);
    }

    [Fact]
    public void Use_UncommittedTransaction_LeavesThePreviousState()
    {
        var database = Database();
        database.Use(create: true, open =>
        {
            using var transaction = open.Connection!.BeginTransaction();
            using var command = open.Connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO meta VALUES ('k','v')";
            return command.ExecuteNonQuery();
        });

        database.Use(create: false, open => Scalar(open.Connection!, "SELECT count(*) FROM meta")).ShouldBe(0);
    }

    [Fact]
    public void Use_FolderRuleCannotBeSet_RefusesAndWritesNothing()
    {
        var fs = new MockFileSystem(new Dictionary<string, MockFileData>(), @"C:\work");
        access.TryRestrictToCurrentUser(Arg.Any<string>()).Returns(false);

        Database(fs: fs, dataRoot: @"D:\data").Use(create: true, open => open.Status).ShouldBe(DatabaseOpenStatus.CreationRefused);

        fs.AllFiles.ShouldBeEmpty();
        fs.Directory.Exists(@"D:\data\insights").ShouldBeFalse();
    }

    private InsightsDatabase Database(
        IReadOnlyList<string>? migrations = null, TimeSpan? timeout = null, IFileSystem? fs = null, string? dataRoot = null) => new(
        fs ?? new FileSystem(),
        Options.Create(new SessionInsightsOptions { DataRoot = dataRoot ?? root }),
        access,
        Notices(fs, dataRoot),
        TimeProvider.System,
        NullLogger<InsightsDatabase>.Instance,
        migrations,
        timeout ?? TimeSpan.FromMilliseconds(200));

    private InsightsNotices Notices(IFileSystem? fs = null, string? dataRoot = null) => new(
        fs ?? new FileSystem(),
        Options.Create(new SessionInsightsOptions { DataRoot = dataRoot ?? root }),
        access,
        TimeProvider.System,
        NullLogger<InsightsNotices>.Instance);

    /// <summary>A version-1 database of ours whose last page is broken: an open does not read it, `quick_check` does.</summary>
    private void MakeWithABrokenDataPage(int version)
    {
        Make(version, Mark);
        using (var connection = Open(Path))
        {
            Execute(connection, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<400) INSERT INTO t SELECT randomblob(100) FROM n");
        }

        var bytes = File.ReadAllBytes(Path);
        bytes.AsSpan(bytes.Length - 4096).Fill(0xFF);
        File.WriteAllBytes(Path, bytes);
    }

    private string[] Names() => [.. Directory.GetFiles(Folder).Select(f => System.IO.Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    /// <summary>A closed database in WAL mode with this mark and version, and one table.</summary>
    private void Make(int version, int mark)
    {
        Directory.CreateDirectory(Folder);
        using var connection = Open(Path);
        Execute(connection, $"PRAGMA application_id={mark}; PRAGMA journal_mode=WAL; CREATE TABLE t(x); PRAGMA user_version={version}");
    }

    private byte[] ForeignWal()
    {
        var other = System.IO.Path.Combine(root, "other.db");
        using var connection = Open(other);
        Execute(connection, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE t(x); PRAGMA user_version=99");
        using var wal = File.Open(other + "-wal", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var bytes = new MemoryStream();
        wal.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static int Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteNonQuery();
    }

    private static long Scalar(SqliteConnection connection, string sql) => (long)Value(connection, sql);

    private static string Text(SqliteConnection connection, string sql) => (string)Value(connection, sql);

    private static object Value(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()!;
    }
}
