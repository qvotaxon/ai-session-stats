using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using Microsoft.Data.Sqlite;
using SessionInsights.Infrastructure.Insights;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>
/// The probe against real SQLite files (#628): the engine is what has to be proven, so each test has a folder of its own with real
/// files. A "crashed" file is a copy of the database and its <c>-wal</c>, taken while a connection that never checkpoints is open.
/// </summary>
public sealed class DatabaseVersionProbeSqliteTests : IDisposable
{
    private const int Highest = 1;

    private readonly string folder = Directory.CreateTempSubdirectory("si-probe-").FullName;
    private readonly IFileSystem fs = new FileSystem();
    private int files;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    [Theory]
    [InlineData(1, "none")]
    [InlineData(1, "empty")]
    [InlineData(1, "frames")]
    [InlineData(99, "none")]
    [InlineData(99, "empty")]
    [InlineData(99, "frames")]
    public void Probe_GivesTheSameVersionAsThePragma(int version, string wal)
    {
        var path = Database(version);
        if (wal == "empty")
        {
            File.WriteAllBytes(path + "-wal", []);
        }
        else if (wal == "frames")
        {
            path = Crash(path, writer => Execute(writer, "CREATE TABLE later(x)"));
            new FileInfo(path + "-wal").Length.ShouldBeGreaterThan(32);
        }

        var probe = Probe(path);

        probe.ShouldBe(new DatabaseProbe(version > Highest ? DatabaseState.Newer : DatabaseState.Current, version));
        probe.Version.ShouldBe(PragmaVersion(path));
    }

    [Fact]
    public void Probe_CrashedVersion1_IsCurrentAndCanBeDeletedWithoutAnOpen()
    {
        var path = Crash(Database(0), writer => Execute(writer, "PRAGMA user_version=1"));

        Probe(path).ShouldBe(new DatabaseProbe(DatabaseState.Current, 1));

        File.Delete(path);
        File.Delete(path + "-wal");
        File.Delete(path + "-shm");
        File.Exists(path).ShouldBeFalse();
        File.Exists(path + "-wal").ShouldBeFalse();
    }

    [Fact]
    public void Probe_Version99OnlyInTheWal_IsNewer()
    {
        var path = Crash(Database(1), writer => Execute(writer, "PRAGMA user_version=99"));
        BinaryPrimitives.ReadInt32BigEndian(File.ReadAllBytes(path).AsSpan(60)).ShouldBe(1);

        Probe(path).ShouldBe(new DatabaseProbe(DatabaseState.Newer, 99));
        PragmaVersion(path).ShouldBe(99);
    }

    [Fact]
    public void Probe_PageOneEarlierInTheCommit_GivesTheSameVersionAsThePragma()
    {
        var path = Crash(Database(1), writer => Execute(writer, "BEGIN; PRAGMA user_version=99; CREATE TABLE later(x); COMMIT"));

        Probe(path).Version.ShouldBe(99);
        PragmaVersion(path).ShouldBe(99);
    }

    [Fact]
    public void Probe_UncommittedFramesInTheWal_GiveTheLastCommittedVersion()
    {
        using var writer = Writer(Database(1));
        Execute(writer, "PRAGMA user_version=5; PRAGMA cache_size=1; BEGIN; PRAGMA user_version=99; CREATE TABLE big(x)");
        var committed = new FileInfo(writer.DataSource + "-wal").Length;
        Execute(writer, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<200) INSERT INTO big SELECT randomblob(2000) FROM n");
        var path = Copy(writer.DataSource);
        new FileInfo(path + "-wal").Length.ShouldBeGreaterThan(committed);

        Probe(path).Version.ShouldBe(5);
        PragmaVersion(path).ShouldBe(5);
    }

    [Theory]
    [InlineData("cut")]
    [InlineData("checksum")]
    public void Probe_TornWal_GivesTheVersionOfTheLastCommitAsSqliteDoes(string damage)
    {
        var path = Crash(Database(1), writer => Execute(writer, "PRAGMA user_version=5; PRAGMA user_version=99"));
        var wal = File.ReadAllBytes(path + "-wal");
        const int Frame = 24 + 4096;
        wal.Length.ShouldBe(32 + (2 * Frame));
        if (damage == "cut")
        {
            wal = wal[..^100];
        }
        else
        {
            wal[32 + Frame + 16] ^= 0xFF;
        }

        File.WriteAllBytes(path + "-wal", wal);

        Probe(path).Version.ShouldBe(5);
        PragmaVersion(path).ShouldBe(5);
    }

    [Fact]
    public void Probe_OverwrittenHeaderAndNoPageOneInTheWal_IsCorrupt()
    {
        var path = Crash(Database(1), writer => Execute(writer, "INSERT INTO t VALUES (1)"));
        using (var main = File.OpenWrite(path))
        {
            main.Write(new byte[100]);
        }

        new FileInfo(path + "-wal").Length.ShouldBeGreaterThan(32);
        Probe(path).ShouldBe(new DatabaseProbe(DatabaseState.Corrupt));
    }

    [Fact]
    public void Probe_GarbageInBothFiles_IsCorrupt()
    {
        var path = NewPath();
        File.WriteAllText(path, new string('x', 5000));
        File.WriteAllText(path + "-wal", new string('y', 5000));

        Probe(path).ShouldBe(new DatabaseProbe(DatabaseState.Corrupt));
    }

    [Fact]
    public void Probe_FileHeldWithoutSharing_IsUnreadableAndNeitherCorruptNorNewer()
    {
        SkipUnlessWindows();
        var path = Database(99);
        using var held = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Probe(path).ShouldBe(new DatabaseProbe(DatabaseState.Unreadable, ErrorType: nameof(IOException)));
    }

    [Fact]
    public void Probe_WalHeldWithoutSharing_IsUnreadableAlthoughTheMainFileCanBeRead()
    {
        SkipUnlessWindows();
        var path = Crash(Database(1), writer => Execute(writer, "PRAGMA user_version=99"));
        using var held = File.Open(path + "-wal", FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Probe(path).ShouldBe(new DatabaseProbe(DatabaseState.Unreadable, ErrorType: nameof(IOException)));
    }

    [Theory]
    [InlineData("none", false)]
    [InlineData("empty", true)]
    [InlineData("foreign", false)]
    public void Probe_ZeroLengthMainFile_IsEmptyAsForSqlite(string wal, bool walStays)
    {
        var path = NewPath();
        File.WriteAllBytes(path, []);
        if (wal == "empty")
        {
            File.WriteAllBytes(path + "-wal", []);
        }
        else if (wal == "foreign")
        {
            var other = Crash(Database(1), writer => Execute(writer, "PRAGMA user_version=99"));
            File.Copy(other + "-wal", path + "-wal");
        }

        Probe(path).ShouldBe(new DatabaseProbe(DatabaseState.Empty));

        using var connection = Open(path, SqliteOpenMode.ReadWrite);
        Scalar(connection, "PRAGMA user_version").ShouldBe(0);
        // Recorded for #628: SQLite deletes a non-empty -wal beside a database of 0 pages instead of reading it, and leaves an empty one.
        File.Exists(path + "-wal").ShouldBe(walStays);
    }

    [Fact]
    public void Probe_AfterPooledWritesAndClearAllPools_SeesTheCommittedState()
    {
        var path = Database(1);
        using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            connection.Open();
            Execute(connection, "PRAGMA user_version=99");
        }

        SqliteConnection.ClearAllPools();

        Probe(path).ShouldBe(new DatabaseProbe(DatabaseState.Newer, 99));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ApplicationId_WrittenBeforeTheSwitchToWal_IsInTheMainFileOfACrashedCopy(bool beforeWal)
    {
        // A test value only: whether the database carries a mark is an open question of #628.
        const int Id = 0x0BADF00D;
        var live = NewPath();
        using var writer = Open(live, SqliteOpenMode.ReadWriteCreate);
        if (beforeWal)
        {
            Execute(writer, $"PRAGMA application_id={Id}");
        }

        Execute(writer, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0");
        if (!beforeWal)
        {
            Execute(writer, $"PRAGMA application_id={Id}");
        }

        Execute(writer, "CREATE TABLE t(x); PRAGMA user_version=1");

        var path = Copy(live);

        BinaryPrimitives.ReadInt32BigEndian(File.ReadAllBytes(path).AsSpan(68)).ShouldBe(beforeWal ? Id : 0);
    }

    [Fact]
    public void ReadOnlyOpen_CrashedVersion99_ReadsItAndChangesNoByte()
    {
        var path = Crash(Database(1), writer => Execute(writer, "PRAGMA user_version=99"));
        var main = File.ReadAllBytes(path);
        var wal = File.ReadAllBytes(path + "-wal");

        var result = ReadOnly(path);

        TestContext.Current.TestOutputHelper!.WriteLine($"crashed version-99 copy: {result}");
        result.ShouldBe((99L, 0, 0));
        File.ReadAllBytes(path).ShouldBe(main);
        File.ReadAllBytes(path + "-wal").ShouldBe(wal);
    }

    [Fact]
    public void ReadOnlyOpen_Version99HeldWithoutSharing_FailsWithCantOpen()
    {
        SkipUnlessWindows();
        var path = Database(99);
        using var held = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = ReadOnly(path);

        TestContext.Current.TestOutputHelper!.WriteLine($"version-99 file held without sharing: {result}");
        result.ShouldBe((null, 14, 14));
    }

    [Fact]
    public void ReadOnlyOpen_CleanVersion99WithoutAWal_LeavesAnEmptyWalAndAShmBehind()
    {
        var path = Database(99);
        File.Exists(path + "-wal").ShouldBeFalse();
        var main = File.ReadAllBytes(path);

        ReadOnly(path).ShouldBe((99L, 0, 0));

        File.ReadAllBytes(path).ShouldBe(main);
        // Recorded for #628: the side files stay after the close, so "a -wal exists" does not mean that somebody wrote.
        var name = Path.GetFileName(path);
        Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ShouldBe([name, name + "-shm", name + "-wal"]);
        new FileInfo(path + "-wal").Length.ShouldBe(0);
    }

    private static void SkipUnlessWindows() => Assert.SkipUnless(OperatingSystem.IsWindows(), "File sharing is Windows behaviour.");

    private DatabaseProbe Probe(string path) => DatabaseVersionProbe.Probe(fs, path, Highest);

    private string NewPath() => Path.Combine(folder, $"{++files}.db");

    /// <summary>A closed, checkpointed database in WAL mode, without side files.</summary>
    private string Database(int version)
    {
        var path = NewPath();
        using var connection = Open(path, SqliteOpenMode.ReadWriteCreate);
        Execute(connection, $"PRAGMA journal_mode=WAL; CREATE TABLE t(x); PRAGMA user_version={version}");
        return path;
    }

    private static SqliteConnection Writer(string path)
    {
        var writer = Open(path, SqliteOpenMode.ReadWrite);
        Execute(writer, "PRAGMA wal_autocheckpoint=0");
        return writer;
    }

    private string Crash(string path, Action<SqliteConnection> write)
    {
        using var writer = Writer(path);
        write(writer);
        return Copy(path);
    }

    private string Copy(string path)
    {
        var copy = NewPath();
        foreach (var suffix in new[] { string.Empty, "-wal" }.Where(s => File.Exists(path + s)))
        {
            using var source = File.Open(path + suffix, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var target = File.Create(copy + suffix);
            source.CopyTo(target);
        }

        return copy;
    }

    /// <summary>What SQLite itself reads, after a read-write open has recovered a copy, so the probed file stays as it was.</summary>
    private int PragmaVersion(string path)
    {
        using var connection = Open(Copy(path), SqliteOpenMode.ReadWrite);
        return (int)Scalar(connection, "PRAGMA user_version");
    }

    private static (long? Version, int Code, int ExtendedCode) ReadOnly(string path)
    {
        try
        {
            using var connection = Open(path, SqliteOpenMode.ReadOnly);
            return (Scalar(connection, "PRAGMA user_version"), 0, 0);
        }
        catch (SqliteException e)
        {
            return (null, e.SqliteErrorCode, e.SqliteExtendedErrorCode);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 1 }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }
}
