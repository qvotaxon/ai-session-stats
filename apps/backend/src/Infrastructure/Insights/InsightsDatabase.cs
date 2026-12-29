using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

internal enum DatabaseOpenStatus
{
    Opened,
    Missing,
    Newer,
    NotOurs,
    Unreadable,
    Corrupt,
    Busy,
    Failed,
    CreationRefused,
}

internal enum OpenFailure
{
    Corrupt,
    Busy,
    Other,
}

/// <summary>
/// What an open gave. <paramref name="Connection"/> is set for <see cref="DatabaseOpenStatus.Opened"/>, and read-only for
/// <see cref="DatabaseOpenStatus.Newer"/>. <paramref name="ErrorCode"/> is the primary SQLite result code, or 0.
/// <paramref name="RenamedTo"/> is the bare name a <see cref="DatabaseOpenStatus.Corrupt"/> file was renamed to, or nothing when it
/// could not be renamed.
/// </summary>
internal sealed record DatabaseOpen(
    DatabaseOpenStatus Status, SqliteConnection? Connection = null, int ErrorCode = 0, string? RenamedTo = null) : IDisposable
{
    public void Dispose() => Connection?.Dispose();
}

/// <summary>
/// The connections to <c>DataRoot\insights\insights.db</c> (ADR-0021, amendment of #619): one per operation, opened lazily, inside an
/// in-process lock and only after the pools are cleared and <see cref="DatabaseVersionProbe"/> has read the version from the bytes.
/// A main file that is another program's by its own bytes is never opened, whatever its <c>-wal</c> holds.
/// A database of a newer version is opened read-only. A SQLite file without our <c>application_id</c> is never opened, with one
/// exception on the <see cref="Run"/> path: a file that holds our ratings table in its first page and a version of at most 1 is our
/// own database with a damaged header (<see cref="CheckDamagedHeader"/>), so that the retention reaches its ratings. Migrations use
/// <c>user_version</c> and run in one transaction. A corrupt file, also one that fails <c>quick_check</c> at the first open, is
/// renamed aside; no new database is made until the user has acknowledged that. A newer file is never renamed. An open deletes
/// nothing; <see cref="DeleteFiles"/>, <see cref="DeleteCopies"/> and <see cref="PurgeCopies"/> remove only what is the app's own.
/// </summary>
internal sealed class InsightsDatabase(
    IFileSystem fs,
    IOptions<SessionInsightsOptions> options,
    ISnapshotFolderAccess access,
    InsightsNotices notices,
    TimeProvider time,
    ILogger<InsightsDatabase> logger,
    IReadOnlyList<string>? migrations = null,
    TimeSpan? timeout = null)
{
    private bool isChecked;
    private InsightsCorruptCopies? corruptCopies;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(50);

    private readonly Lock gate = new();
    private readonly IReadOnlyList<string> schema = migrations ?? DatabaseMigrations.All;
    private readonly TimeSpan limit = timeout ?? TimeSpan.FromSeconds(5);
    private readonly string folder = fs.Path.Combine(options.Value.ResolveDataRoot(), OwnInsightsFiles.SaltFolderName);

    private string DatabasePath => fs.Path.Combine(folder, OwnInsightsFiles.DatabaseFileName);

    private InsightsCorruptCopies Copies => corruptCopies ??= new(fs, folder, notices, time, logger);

    /// <summary>The work at start: finishes an interrupted rename and gives a copy without a notice one. It opens no database.</summary>
    public void Repair()
    {
        lock (gate)
        {
            if (!fs.Directory.Exists(folder))
            {
                return;
            }

            Copies.FinishInterruptedRename();
            Copies.NoticeUnnoticedCopies();
        }
    }

    public IReadOnlyList<InsightsCopy> ListCopies()
    {
        lock (gate)
        {
            return Copies.List();
        }
    }

    /// <summary>
    /// Runs <paramref name="use"/> on what an open gives, inside the lock. With <paramref name="create"/> a database that is not there
    /// is made; without it the result is <see cref="DatabaseOpenStatus.Missing"/>. A failed open is a result, never an exception.
    /// </summary>
    public T Use<T>(bool create, Func<DatabaseOpen, T> use)
    {
        lock (gate)
        {
            using var open = OpenWithRetry(create);
            return use(open);
        }
    }

    /// <summary>
    /// As <see cref="Use"/>, but a newer file is not opened at all, <paramref name="work"/> runs only on an opened database, and a
    /// SQLite error of the work is a status too: a corrupt file is renamed aside then, as at an open.
    /// </summary>
    public DatabaseOpen Run(bool create, Action<SqliteConnection> work)
    {
        lock (gate)
        {
            var open = OpenWithRetry(create, openNewer: false);
            try
            {
                if (open.Status != DatabaseOpenStatus.Opened)
                {
                    return open with { Connection = null };
                }

                work(open.Connection!);
                return new(DatabaseOpenStatus.Opened);
            }
            catch (SqliteException e)
            {
                var failure = Sort(e.SqliteErrorCode);
                logger.LogWarning("Work on {File} failed, result code {ResultCode}", OwnInsightsFiles.DatabaseFileName, e.SqliteErrorCode);
                if (failure != OpenFailure.Corrupt)
                {
                    return new(failure == OpenFailure.Busy ? DatabaseOpenStatus.Busy : DatabaseOpenStatus.Failed, ErrorCode: e.SqliteErrorCode);
                }

                open.Dispose();
                SqliteConnection.ClearAllPools();
                isChecked = false;
                return new(DatabaseOpenStatus.Corrupt, ErrorCode: e.SqliteErrorCode, RenamedTo: Copies.RenameAside());
            }
            finally
            {
                open.Dispose();
            }
        }
    }

    /// <summary>True while a rename of a database waits for the user, so that no new database is made.</summary>
    public bool AwaitsUser()
    {
        lock (gate)
        {
            return fs.Directory.Exists(folder) && Copies.AwaitsUser();
        }
    }

    /// <summary>
    /// True when a database, a copy or a side file that a delete by the user would remove is on disk, and when that cannot be told.
    /// </summary>
    public bool HoldsOwnData()
    {
        lock (gate)
        {
            SqliteConnection.ClearAllPools();
            return fs.Directory.Exists(folder) && Copies.HoldsOwnData();
        }
    }

    /// <summary>
    /// True when <c>insights.db</c> is there and shows our own format (<see cref="InsightsFiles.CarriesTrace"/>): when it then does
    /// not open, its ratings are out of the reach of the purge.
    /// </summary>
    public bool CarriesTrace()
    {
        lock (gate)
        {
            SqliteConnection.ClearAllPools();
            return fs.File.Exists(DatabasePath) && InsightsFiles.CarriesTrace(fs, DatabasePath);
        }
    }

    /// <summary>A <c>-wal</c> without its database, which can hold ratings that no open reads.</summary>
    public bool HasOrphanedWal()
    {
        lock (gate)
        {
            var wal = fs.FileInfo.New(DatabasePath + OwnInsightsFiles.WalSuffix);
            var main = fs.FileInfo.New(DatabasePath);
            return wal.Exists && wal.Length > 0 && (!main.Exists || main.Length == 0);
        }
    }

    /// <summary>
    /// True when <c>insights.db</c> must not be opened, changed or deleted (#629, Scope 9): a version of ours that is newer, or a
    /// file that cannot be read.
    /// </summary>
    public bool IsOutOfReach()
    {
        lock (gate)
        {
            SqliteConnection.ClearAllPools();
            var probe = DatabaseVersionProbe.Probe(fs, DatabasePath, schema.Count);
            return probe.State == DatabaseState.Unreadable
                || (probe.State == DatabaseState.Newer && InsightsFiles.IsOwnCopy(fs, DatabasePath));
        }
    }

    /// <summary>
    /// Deletes <c>insights.db</c> with its side files, without opening it, when it is the app's own, empty or missing. False when
    /// it is out of reach (<see cref="IsOutOfReach"/>): nothing is changed then. Another program's file stays with its side files.
    /// </summary>
    public bool DeleteFiles()
    {
        lock (gate)
        {
            if (!fs.Directory.Exists(folder))
            {
                return true;
            }

            if (IsOutOfReach())
            {
                return false;
            }

            var main = fs.FileInfo.New(DatabasePath);
            if (main.Exists && main.Length > 0 && !InsightsFiles.IsOwnCopy(fs, DatabasePath))
            {
                return true;
            }

            isChecked = false;
            foreach (var suffix in OwnInsightsFiles.SideSuffixes.Prepend(string.Empty))
            {
                fs.File.Delete(DatabasePath + suffix);
            }

            return true;
        }
    }

    /// <summary>The copy part of a delete by the user; see <see cref="InsightsCorruptCopies.DeleteAll"/>.</summary>
    public void DeleteCopies()
    {
        lock (gate)
        {
            SqliteConnection.ClearAllPools();
            Copies.DeleteAll();
        }
    }

    /// <summary>See <see cref="InsightsCorruptCopies.Kept"/>. A file that cannot be read throws.</summary>
    public IReadOnlyList<string> KeptFiles()
    {
        lock (gate)
        {
            SqliteConnection.ClearAllPools();
            return Copies.Kept();
        }
    }

    /// <summary>The copies on disk that have a <c>renamed</c> notice now: what a purge run that begins now may delete.</summary>
    public IReadOnlySet<string> NoticedCopies()
    {
        lock (gate)
        {
            return Copies.Noticed();
        }
    }

    /// <summary>The copy part of a purge; see <see cref="InsightsCorruptCopies.Purge"/>.</summary>
    public void PurgeCopies(IReadOnlySet<string> noticed)
    {
        lock (gate)
        {
            SqliteConnection.ClearAllPools();
            Copies.Purge(noticed);
        }
    }

    public void RemoveExpiredNotices()
    {
        lock (gate)
        {
            try
            {
                notices.RemoveExpired();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Old notices could not be removed ({ExceptionType})", ex.GetType().Name);
            }
        }
    }

    public static OpenFailure Sort(int primaryResultCode) =>primaryResultCode switch
    {
        11 or 26 => OpenFailure.Corrupt, // SQLITE_CORRUPT, SQLITE_NOTADB
        5 or 6 => OpenFailure.Busy, // SQLITE_BUSY, SQLITE_LOCKED
        _ => OpenFailure.Other,
    };

    /// <summary>Makes SQLite overwrite what a delete frees with zeros, for this connection.</summary>
    public static void SetSecureDelete(SqliteConnection connection) => Execute(connection, "PRAGMA secure_delete=ON");

    private DatabaseOpen OpenWithRetry(bool create, bool openNewer = true)
    {
        var started = time.GetTimestamp();
        while (true)
        {
            var open = TryOpen(create, openNewer);
            if (open.Status is not (DatabaseOpenStatus.Busy or DatabaseOpenStatus.Failed) || time.GetElapsedTime(started) >= limit)
            {
                if (open.Status == DatabaseOpenStatus.Corrupt)
                {
                    SqliteConnection.ClearAllPools();
                    open = open with { RenamedTo = Copies.RenameAside() };
                    isChecked = false;
                }

                logger.Log(
                    open.Status is DatabaseOpenStatus.Opened or DatabaseOpenStatus.Missing ? LogLevel.Debug : LogLevel.Warning,
                    "Open of {File}: {Status}, result code {ResultCode}, renamed to {RenamedTo}",
                    OwnInsightsFiles.DatabaseFileName,
                    open.Status,
                    open.ErrorCode,
                    open.RenamedTo);
                return open;
            }

            Thread.Sleep(RetryDelay);
        }
    }

    private DatabaseOpen TryOpen(bool create, bool openNewer)
    {
        SqliteConnection.ClearAllPools();
        Copies.FinishInterruptedRename();
        var probe = DatabaseVersionProbe.Probe(fs, DatabasePath, schema.Count);
        // Before any SQLite open: the probe takes page 1 from the -wal, which says nothing about whose the main file is.
        if (probe.State is DatabaseState.Current or DatabaseState.Newer)
        {
            try
            {
                if (!InsightsFiles.MainFileMayBeOpened(fs, DatabasePath))
                {
                    return new(DatabaseOpenStatus.NotOurs);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(DatabaseOpenStatus.Unreadable);
            }
        }

        // Only on the Run path (openNewer false): a mark that is not ours, or no version, beside a version of at most 1.
        if (!openNewer && probe.State == DatabaseState.Current && probe.Version <= 1 && (!probe.HasOwnMark || probe.Version == 0))
        {
            switch (CheckDamagedHeader())
            {
                case DamagedHeader.Corrupt:
                    return new(DatabaseOpenStatus.Corrupt);
                case DamagedHeader.Restored:
                    SqliteConnection.ClearAllPools();
                    probe = DatabaseVersionProbe.Probe(fs, DatabasePath, schema.Count);
                    break;
            }
        }

        return probe.State switch
        {
            DatabaseState.Unreadable => new(DatabaseOpenStatus.Unreadable),
            DatabaseState.Corrupt => new(DatabaseOpenStatus.Corrupt),
            DatabaseState.Empty when !create => new(DatabaseOpenStatus.Missing),
            DatabaseState.Empty => MayCreate() ? ReadWrite(isNew: true) : new(DatabaseOpenStatus.CreationRefused),
            _ when !probe.HasOwnMark => new(DatabaseOpenStatus.NotOurs),
            DatabaseState.Newer => openNewer ? ReadOnly() : new(DatabaseOpenStatus.Newer),
            _ => ReadWrite(isNew: false),
        };
    }

    /// <summary>
    /// A file without the text of our ratings table in its first page is left alone. With it, a file that fails <c>quick_check</c> is
    /// our corrupt database. One that passes and has exactly the schema of migration 1 gets our mark and version 1 back; any other
    /// schema is left alone. All of it is checked on a read-only connection first, so that a file that is left keeps its bytes and
    /// those of its <c>-wal</c>, and again inside the write transaction. It runs whether or not this process has checked a database
    /// before. The read-only check of a file in WAL mode can leave an empty <c>-wal</c> and a <c>-shm</c> beside a file that is
    /// left: SQLite makes them to read it, and opening it as immutable, which would not, is unsafe while another process writes.
    /// The integrity check comes before the schema, so a file that fails it is corrupt also with tables of its own. One kind of
    /// damage is the exception: SQLite does not check CHECK constraints on a read-only connection, so a file with other tables than
    /// ours whose only damage is a broken CHECK constraint passes, is left for its schema and never reaches the write connection.
    /// With exactly our schema the second check, on the write connection, finds it.
    /// </summary>
    private DamagedHeader CheckDamagedHeader()
    {
        try
        {
            if (!InsightsFiles.FirstPageHoldsRatingsTable(fs, DatabasePath))
            {
                return DamagedHeader.Leave;
            }

            using (var check = Connection(SqliteOpenMode.ReadOnly))
            {
                check.Open();
                if (Judge(check, null) is var verdict and not DamagedHeader.Restored)
                {
                    return verdict;
                }
            }

            SqliteConnection.ClearAllPools();
            using var connection = Connection(SqliteOpenMode.ReadWrite);
            connection.Open();
            using var transaction = connection.BeginTransaction();
            var again = Judge(connection, transaction);
            if (again != DamagedHeader.Restored)
            {
                return again;
            }

            Execute(connection, $"PRAGMA application_id={OwnInsightsFiles.DatabaseApplicationId}", transaction);
            // Version 1 too: with the tables there and no version, the migration would fail at every run.
            Execute(connection, "PRAGMA user_version=1", transaction);
            transaction.Commit();
            logger.LogWarning("The header of {File}, the app's own database, was damaged and is restored", OwnInsightsFiles.DatabaseFileName);
            return DamagedHeader.Restored;
        }
        catch (SqliteException e) when (Sort(e.SqliteErrorCode) == OpenFailure.Corrupt)
        {
            return DamagedHeader.Corrupt;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The header of {File} could not be checked ({ExceptionType})", OwnInsightsFiles.DatabaseFileName, ex.GetType().Name);
            return DamagedHeader.Leave;
        }
    }

    /// <summary><see cref="DamagedHeader.Restored"/> here means that the header may be restored.</summary>
    private static DamagedHeader Judge(SqliteConnection connection, SqliteTransaction? transaction)
    {
        if (UserVersion(connection, transaction) is not (0 or 1))
        {
            return DamagedHeader.Leave;
        }

        if (!PassesQuickCheck(connection, transaction))
        {
            return DamagedHeader.Corrupt;
        }

        using var expected = new SqliteConnection("Data Source=:memory:;Pooling=False");
        expected.Open();
        Execute(expected, DatabaseMigrations.All[0]);
        return SchemaOf(connection, transaction).SequenceEqual(SchemaOf(expected, null)) ? DamagedHeader.Restored : DamagedHeader.Leave;
    }

    /// <summary>True when the file has exactly the tables, indexes, triggers and views that the migrations make.</summary>
    public bool HasOwnSchema(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var expected = new SqliteConnection("Data Source=:memory:;Pooling=False");
        expected.Open();
        foreach (var statement in schema)
        {
            Execute(expected, statement);
        }

        return SchemaOf(connection, transaction).SequenceEqual(SchemaOf(expected, null));
    }

    /// <summary>Every table, index, trigger and view with the text SQLite keeps of it, without SQLite's own objects.</summary>
    private static List<string> SchemaOf(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT type || '|' || name || '|' || tbl_name || '|' || coalesce(sql, '') FROM sqlite_schema "
            + "WHERE name NOT LIKE 'sqlite~_%' ESCAPE '~' ORDER BY 1";
        using var reader = command.ExecuteReader();
        var entries = new List<string>();
        while (reader.Read())
        {
            entries.Add(reader.GetString(0));
        }

        return entries;
    }

    /// <summary>A copy whose notice was lost gets a new one first, so that the user has something to acknowledge.</summary>
    private bool MayCreate()
    {
        Copies.NoticeUnnoticedCopies();
        return !Copies.AwaitsUser() && CanCreate();
    }

    private bool CanCreate()
    {
        try
        {
            return InsightsFiles.TryCreateRestrictedFolder(fs, logger, access, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The insights folder cannot be made ({ExceptionType})", ex.GetType().Name);
            return false;
        }
    }

    private DatabaseOpen ReadWrite(bool isNew)
    {
        var connection = Connection(isNew ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite);
        try
        {
            connection.Open();
            if (isNew)
            {
                // First, and before the switch to WAL, so that the mark is in the main file after any later crash.
                Execute(connection, $"PRAGMA application_id={OwnInsightsFiles.DatabaseApplicationId}");
            }

            Execute(connection, "PRAGMA journal_mode=WAL");
            SetSecureDelete(connection);
            if (!isNew && !isChecked)
            {
                // Once per process, and again after a rename; before a migration, which must not build on a broken file.
                if (!PassesQuickCheck(connection))
                {
                    connection.Dispose();
                    return new(DatabaseOpenStatus.Corrupt);
                }

                isChecked = true;
            }

            if (Migrate(connection))
            {
                return new(DatabaseOpenStatus.Opened, connection);
            }

            // A newer version wrote between the probe and this open: the next attempt probes again.
            connection.Dispose();
            return new(DatabaseOpenStatus.Failed);
        }
        catch (SqliteException e)
        {
            connection.Dispose();
            return new(
                Sort(e.SqliteErrorCode) switch
                {
                    OpenFailure.Corrupt => DatabaseOpenStatus.Corrupt,
                    OpenFailure.Busy => DatabaseOpenStatus.Busy,
                    _ => DatabaseOpenStatus.Failed,
                },
                ErrorCode: e.SqliteErrorCode);
        }
    }

    /// <summary>A newer file is only read, and whatever fails here never makes it corrupt.</summary>
    private DatabaseOpen ReadOnly()
    {
        var connection = Connection(SqliteOpenMode.ReadOnly);
        try
        {
            connection.Open();
            UserVersion(connection);
            return new(DatabaseOpenStatus.Newer, connection);
        }
        catch (SqliteException e)
        {
            connection.Dispose();
            var status = Sort(e.SqliteErrorCode) == OpenFailure.Busy ? DatabaseOpenStatus.Busy : DatabaseOpenStatus.Failed;
            return new(status, ErrorCode: e.SqliteErrorCode);
        }
    }

    private SqliteConnection Connection(SqliteOpenMode mode) => new(new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = mode,
        ForeignKeys = true,
        // Whole seconds, and never 0, which would wait without end.
        DefaultTimeout = Math.Max(1, (int)Math.Ceiling(limit.TotalSeconds)),
    }.ToString());

    /// <summary>Brings the schema to this version in one transaction. False when the file is newer than this version.</summary>
    private bool Migrate(SqliteConnection connection)
    {
        if (UserVersion(connection) == schema.Count)
        {
            return true;
        }

        using var transaction = connection.BeginTransaction();
        var version = UserVersion(connection, transaction);
        if (version > schema.Count)
        {
            return false;
        }

        foreach (var statement in schema.Skip((int)version))
        {
            Execute(connection, statement, transaction);
        }

        Execute(connection, $"PRAGMA user_version={schema.Count}", transaction);
        transaction.Commit();
        return true;
    }

    private enum DamagedHeader
    {
        Leave,
        Corrupt,
        Restored,
    }

    private static bool PassesQuickCheck(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA quick_check";
        return command.ExecuteScalar() is "ok";
    }

    private static long UserVersion(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA user_version";
        return (long)command.ExecuteScalar()!;
    }

    private static void Execute(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
