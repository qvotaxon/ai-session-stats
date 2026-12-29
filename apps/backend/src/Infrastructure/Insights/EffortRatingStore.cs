using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Snapshots;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// The effort ratings in <c>insights.db</c> (ADR-0021, amendment of #619; issue #629). A rating is written only with consent, and
/// without consent no database is made. The purge, the per-kind delete and a withdrawal run without consent and in every pause.
/// The lock order is the lock of this kind, then the gate of the database. Every decision rests on one read of the consent record,
/// and an unreadable record never counts as "nothing was withdrawn" (#906).
/// </summary>
internal sealed class EffortRatingStore : IEffortRatingStore
{
    private const string ConsentKind = InsightsConsentKinds.EffortRatings;
    private const string PendingRowKey = "delete_pending:" + ConsentKind;
    private const int SchemaVersion = 1;

    /// <summary>SQLITE_ERROR, for instance a table or column that is not there.</summary>
    private const int SqlError = 1;
    private const string DayFormat = "yyyy-MM-dd";
    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fffzzz";

    /// <summary>The stored names, in the order of <see cref="EffortRatingValue"/>.</summary>
    private static readonly string[] Ratings = ["smooth", "someFriction", "hardGoing"];

    private readonly IFileSystem fs;
    private readonly string root;
    private readonly IConsentGate consent;
    private readonly IInsightsSalt salt;
    private readonly ConsentStore record;
    private readonly ConsentStartupState startup;
    private readonly InsightsDatabase database;
    private readonly InsightsKindLock ratingsLock;
    private readonly TimeProvider time;
    private readonly ILogger<EffortRatingStore> logger;
    private readonly InsightsSaltRemoval saltRemoval;

    public EffortRatingStore(
        IFileSystem fs,
        IOptions<SessionInsightsOptions> options,
        IConsentGate consent,
        IInsightsSalt salt,
        ConsentStore record,
        ConsentStartupState startup,
        InsightsDatabase database,
        InsightsLocks locks,
        TimeProvider time,
        ILogger<EffortRatingStore> logger)
    {
        this.fs = fs;
        this.consent = consent;
        this.salt = salt;
        this.record = record;
        this.startup = startup;
        this.database = database;
        this.time = time;
        this.logger = logger;
        ratingsLock = locks.Ratings;
        root = options.Value.ResolveDataRoot();
        saltRemoval = new(fs, root, consent, record, locks, logger);
    }

    private string MarkerPath => fs.Path.Combine(root, OwnInsightsFiles.RatingsDeleteMarkerFileName);

    private string WithdrawDonePath => fs.Path.Combine(root, OwnInsightsFiles.RatingsWithdrawDoneFileName);

    /// <summary>Another program's file under this name counts as no marker.</summary>
    private bool DeletePending => fs.File.Exists(MarkerPath) && !InsightsFiles.IsForeign(fs, MarkerPath, OwnInsightsFiles.Watermark);

    /// <summary>Stores or changes the rating of one session; null when done. A change keeps the session day.</summary>
    public Task<InsightsRefusal?> SetAsync(EffortRatingDraft draft, CancellationToken cancellationToken)
    {
        // Before any lock or file.
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)draft.Rating, (uint)Ratings.Length, nameof(draft));
        return ratingsLock.RunAsync(() => Set(draft), cancellationToken);
    }

    /// <summary>Clears the rating of one session; null when done. An erasure: it needs no consent and creates nothing.</summary>
    public Task<InsightsRefusal?> RemoveAsync(string source, string sessionId, CancellationToken cancellationToken) =>
        ratingsLock.RunAsync(() => Remove(source, sessionId), cancellationToken);

    /// <summary>The ratings of the sessions of <paramref name="source"/> whose day lies in <paramref name="days"/>.</summary>
    public Task<InsightsRead<EffortRating>> ReadAsync(string source, InsightsDayRange days, CancellationToken cancellationToken) =>
        ratingsLock.RunAsync(() => Read(source, days), cancellationToken);

    /// <summary>Every stored rating, for the user's export. Refused like a read.</summary>
    public Task<InsightsRead<EffortRating>> ExportAsync(CancellationToken cancellationToken) =>
        ratingsLock.RunAsync(() => Read(string.Empty, new(DateOnly.MinValue, DateOnly.MaxValue)), cancellationToken);

    /// <summary>
    /// The user's export as one JSON document: the stored rows, the user's own answers for this kind and every renamed-aside
    /// database as a file that could not be read. Never the salt. What is not read is named with its reason, never shown as empty.
    /// </summary>
    public Task<JsonObject> BuildExportAsync(CancellationToken cancellationToken) =>
        ratingsLock.RunAsync(BuildExport, cancellationToken);

    public Task<IReadOnlyList<string>> KeptFilesAsync(CancellationToken cancellationToken) =>
        ratingsLock.RunAsync(database.KeptFiles, cancellationToken);

    /// <summary>
    /// Deletes every rating at the user's request, without withdrawing the consent: marker, rows, <c>VACUUM</c>, copies, marker.
    /// What is left undone keeps the marker, and the call throws; a new request, the next start or the daily run repeats it.
    /// </summary>
    public async Task<InsightsDeletion> DeleteAsync(CancellationToken cancellationToken)
    {
        var kept = await ratingsLock.RunAsync(Delete, cancellationToken).ConfigureAwait(false);

        // Outside the lock, because the salt rule takes all three.
        await saltRemoval.RunAsync(cancellationToken).ConfigureAwait(false);
        return new(kept);
    }

    /// <summary>
    /// The delete of a withdrawal, which opens no database. It throws when it did not complete, and also when it cannot know:
    /// while the consent record cannot be read, or shows no withdrawal although something is stored.
    /// </summary>
    public async Task<InsightsDeletion> WithdrawDeleteAsync(CancellationToken cancellationToken)
    {
        var kept = await ratingsLock.RunAsync(
            () =>
            {
                var consents = record.Load();
                if (consents.Health == ConsentFileHealth.Unreadable
                    || (KindWithdrawal.Of(consents, ConsentKind, null).WithdrawnAt is null && database.HoldsOwnData())
                    || !CompleteWithdrawal(waitForRecord: true))
                {
                    throw new IOException("The delete of the withdrawal is not complete.");
                }

                return database.KeptFiles();
            },
            cancellationToken).ConfigureAwait(false);
        await saltRemoval.RunAsync(cancellationToken).ConfigureAwait(false);
        return new(kept);
    }

    /// <summary>
    /// At start: an unfinished withdrawal is completed, and then an interrupted delete is repeated, unless the kind is withdrawn.
    /// It creates nothing when there is nothing to finish.
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken) => ratingsLock.RunAsync(Finish, cancellationToken);

    /// <summary>At a grant: as at start, and then the salt is made.</summary>
    public Task GrantAsync(CancellationToken cancellationToken) =>
        ratingsLock.RunAsync(
            () =>
            {
                if (Finish() && startup.Finished && consent.IsGiven(ConsentKind))
                {
                    salt.GetOrCreate();
                }

                return true;
            },
            cancellationToken);

    /// <summary>The daily run, hosted by a later issue: as at start, and then the purge.</summary>
    public async Task DailyAsync(CancellationToken cancellationToken)
    {
        var noticed = database.NoticedCopies();
        await StartAsync(cancellationToken).ConfigureAwait(false);
        await PurgeAsync(noticed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The purge of ratings older than 12 months by their session day, and of the renamed-aside databases that had their notice when
    /// this run began. It never deletes <c>insights.db</c>, acknowledges nothing and does not throw for a file it cannot use.
    /// </summary>
    public Task PurgeAsync(CancellationToken cancellationToken) => PurgeAsync(database.NoticedCopies(), cancellationToken);

    /// <summary>As <see cref="PurgeAsync(CancellationToken)"/>, for a run that began when <paramref name="noticed"/> was taken.</summary>
    internal async Task PurgeAsync(IReadOnlySet<string> noticed, CancellationToken cancellationToken)
    {
        await ratingsLock.RunAsync(() => Purge(noticed), cancellationToken).ConfigureAwait(false);

        // Outside the lock, because the salt rule takes all three.
        await saltRemoval.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string Text(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, DayFormat, CultureInfo.InvariantCulture);

    private static SqliteCommand Command(SqliteConnection connection, string sql, params (string Name, string Value)[] values)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    private static int Execute(SqliteConnection connection, string sql, params (string Name, string Value)[] values)
    {
        using var command = Command(connection, sql, values);
        return command.ExecuteNonQuery();
    }

    /// <summary>
    /// A checkpoint that another connection blocks does not throw: it says so in its first column. False when it was blocked.
    /// </summary>
    private bool Checkpoint(SqliteConnection connection)
    {
        using var command = Command(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
        if (command.ExecuteScalar() is not 1L)
        {
            return true;
        }

        logger.LogWarning("The checkpoint of the effort ratings was blocked; the next purge tries again");
        return false;
    }

    private static InsightsRefusal? Refused(DatabaseOpenStatus status) => status switch
    {
        DatabaseOpenStatus.Opened => null,
        DatabaseOpenStatus.Newer => InsightsRefusal.DatabaseNewer,
        DatabaseOpenStatus.Unreadable => InsightsRefusal.DatabaseUnreadable,
        DatabaseOpenStatus.NotOurs => InsightsRefusal.DatabaseNotOurs,
        DatabaseOpenStatus.CreationRefused => InsightsRefusal.DatabaseAwaitsUser,
        _ => InsightsRefusal.DatabaseFailed,
    };

    /// <summary>One read of the consent record, so that one decision never rests on two different answers.</summary>
    private KindWithdrawal? Withdrawal()
    {
        var consents = record.Load();
        return consents.Health == ConsentFileHealth.Unreadable ? null : KindWithdrawal.Of(consents, ConsentKind, ReadWithdrawDone());
    }

    /// <summary>The time in the withdrawal record, or null when there is none that can be read.</summary>
    private DateTimeOffset? ReadWithdrawDone() => ReadWithdrawDone(out _);

    private DateTimeOffset? ReadWithdrawDone(out bool inUse)
    {
        inUse = false;
        var path = WithdrawDonePath;
        if (!fs.File.Exists(path) || InsightsFiles.IsForeign(fs, path, OwnInsightsFiles.WithdrawDone))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(fs.File.ReadAllText(path));
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("withdrawnAt", out var at)
                && at.ValueKind == JsonValueKind.String
                && at.TryGetDateTimeOffset(out var time)
                    ? time
                    : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // Not "lost": the content may be fine.
            inUse = ex is IOException or UnauthorizedAccessException;
            return null;
        }
    }

    /// <summary>A leftover of a completed withdrawal, a restored backup for instance, is as pending as the first delete.</summary>
    private bool NeedsCompletion(KindWithdrawal withdrawal) =>
        withdrawal.Pending || (withdrawal.Withdrawn && (DeletePending || database.HoldsOwnData()));

    /// <summary>
    /// Completes an unfinished withdrawal; the caller holds the lock. False when it did not finish or when that cannot be known: the
    /// record <c>insights.withdraw-done</c> is then not written, so the kind stays pending.
    /// </summary>
    /// <param name="waitForRecord">
    /// Wait while <c>insights.withdraw-done</c> is in use and a give follows: repeating the delete would remove ratings entered
    /// since. A delete by the user does not wait, because it removes those too.
    /// </param>
    private bool CompleteWithdrawal(bool waitForRecord)
    {
        try
        {
            var done = ReadWithdrawDone(out var inUse);
            var consents = record.Load();
            if (consents.Health == ConsentFileHealth.Unreadable)
            {
                return false;
            }

            var withdrawal = KindWithdrawal.Of(consents, ConsentKind, done);
            if (withdrawal.WithdrawnAt is not { } withdrawnAt || !NeedsCompletion(withdrawal))
            {
                return true;
            }

            if (waitForRecord && inUse && withdrawal.GiveFollows)
            {
                logger.LogWarning("The delete of a withdrawal waits: a file is in use");
                return false;
            }

            if (!database.DeleteFiles())
            {
                logger.LogWarning("The delete of a withdrawal waits: {File} is newer or cannot be read", OwnInsightsFiles.DatabaseFileName);
                return false;
            }

            database.DeleteCopies();
            DeleteMarker();

            // Last, and the time as the consent record holds it, never one of a clock.
            var text = new JsonObject { ["withdrawnAt"] = KindWithdrawal.Text(withdrawnAt) }.ToJsonString();
            InsightsFiles.WriteAtomic(fs, logger, WithdrawDonePath, text, OwnInsightsFiles.WithdrawDone);
            LogKept();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The delete of a withdrawal is not complete ({ExceptionType})", ex.GetType().Name);
            return false;
        }
    }

    /// <summary>
    /// The work of a start: false when something is left unfinished. A marker of a delete is replayed also while the consent record
    /// cannot be read; the marker of a withdrawn or pending kind is the withdrawal's to remove.
    /// </summary>
    private bool Finish()
    {
        var consents = record.Load();
        var unreadable = consents.Health == ConsentFileHealth.Unreadable;
        var withdrawal = KindWithdrawal.Of(consents, ConsentKind, ReadWithdrawDone());
        if (!unreadable && NeedsCompletion(withdrawal) && !CompleteWithdrawal(waitForRecord: true))
        {
            return false;
        }

        if (!DeletePending || (!unreadable && withdrawal.Withdrawn))
        {
            return true;
        }

        try
        {
            Erase(replay: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("An interrupted delete could not be finished ({ExceptionType})", ex.GetType().Name);
            return false;
        }
    }

    private IReadOnlyList<string> Delete()
    {
        var consents = record.Load();
        var unreadable = consents.Health == ConsentFileHealth.Unreadable;
        var withdrawal = KindWithdrawal.Of(consents, ConsentKind, ReadWithdrawDone());
        if (!unreadable && NeedsCompletion(withdrawal))
        {
            return CompleteWithdrawal(waitForRecord: false)
                ? database.KeptFiles()
                : throw new IOException("The delete is not complete: the withdrawal before it is not.");
        }

        if (database.IsOutOfReach())
        {
            logger.LogWarning("{File} is newer or cannot be read, so it is not deleted", OwnInsightsFiles.DatabaseFileName);
            throw new IOException("The delete is not complete: the database is newer or cannot be read.");
        }

        // Nothing to do creates nothing. An open rename notice counts: this delete is what lifts it.
        if (!DeletePending && !database.HoldsOwnData() && !database.AwaitsUser())
        {
            LogKept();
            return database.KeptFiles();
        }

        var marker = new JsonObject
        {
            ["clearedAt"] = KindWithdrawal.Text(time.GetUtcNow()),
            ["schemaVersion"] = SchemaVersion,
        }.ToJsonString();
        InsightsFiles.WriteAtomic(fs, logger, MarkerPath, marker, OwnInsightsFiles.Watermark);
        Erase(replay: false);
        return database.KeptFiles();
    }

    /// <summary>
    /// The steps of a delete after its marker. A replay deletes no row once the delete transaction was committed, so that a rating
    /// stored after it survives. Throws while anything is left.
    /// </summary>
    private void Erase(bool replay)
    {
        if (database.IsOutOfReach())
        {
            throw new IOException("The database is newer or cannot be read.");
        }

        var blocked = false;
        var whole = false;
        var open = database.Run(create: false, connection =>
        {
            using (var transaction = connection.BeginTransaction())
            {
                using var row = Command(connection, "SELECT 1 FROM meta WHERE key = $key", ("$key", PendingRowKey));
                var deleteRows = !replay || row.ExecuteScalar() is null;
                if (deleteRows)
                {
                    Execute(connection, "DELETE FROM effort_ratings");
                }

                // Ratings in a table of another layout, or kept by a trigger, would stay: the file then goes whole. Nothing is
                // committed, so that a replay finds the same.
                using var left = Command(connection, "SELECT 1 FROM effort_ratings LIMIT 1");
                whole = !database.HasOwnSchema(connection, transaction) || (deleteRows && left.ExecuteScalar() is not null);
                if (whole)
                {
                    return;
                }

                if (deleteRows)
                {
                    Execute(
                        connection,
                        "INSERT OR REPLACE INTO meta (key, value) VALUES ($key, $value)",
                        ("$key", PendingRowKey),
                        ("$value", KindWithdrawal.Text(time.GetUtcNow())));
                }

                transaction.Commit();
            }

            // The copy that VACUUM makes stays out of the temp folder, and the second checkpoint replaces the old main file.
            Execute(connection, "PRAGMA temp_store=MEMORY");
            blocked = !Checkpoint(connection);
            Execute(connection, "VACUUM");
            blocked |= !Checkpoint(connection);
        });
        switch (open.Status)
        {
            case DatabaseOpenStatus.Opened when !whole && !blocked:
                break;
            // Only a file that the ownership rule of DeleteFiles calls ours goes.
            case DatabaseOpenStatus.Opened when whole && database.DeleteFiles():
                break;
            // Without the database: an orphaned side file, or a damaged one of ours, which goes by the trace of its format.
            case DatabaseOpenStatus.Missing or DatabaseOpenStatus.NotOurs when database.DeleteFiles():
                break;
            // Our own file with another layout: a plain SQL error, which every retry would meet again. The file goes whole. Busy,
            // full and I/O errors have other codes and keep throwing.
            case DatabaseOpenStatus.Failed when open.ErrorCode == SqlError && database.DeleteFiles():
                break;
            // Only a corrupt file that was renamed: it is a copy now. One that could not be moved may still hold ratings.
            case DatabaseOpenStatus.Corrupt when open.RenamedTo is not null:
                break;
            default:
                throw new IOException("The delete is not complete: the database could not be cleared.");
        }

        database.DeleteCopies();
        if (!whole && open.Status == DatabaseOpenStatus.Opened
            && database.Run(create: false, c => Execute(c, "DELETE FROM meta WHERE key = $key", ("$key", PendingRowKey))).Status
                != DatabaseOpenStatus.Opened)
        {
            throw new IOException("The delete is not complete: the database could not be written.");
        }

        DeleteMarker();
        LogKept();
    }

    private void DeleteMarker()
    {
        foreach (var path in new[] { MarkerPath, MarkerPath + OwnInsightsFiles.TempSuffix })
        {
            if (fs.File.Exists(path) && !InsightsFiles.IsForeign(fs, path, OwnInsightsFiles.Watermark))
            {
                fs.File.Delete(path);
            }
        }
    }

    private void LogKept()
    {
        foreach (var name in database.KeptFiles())
        {
            logger.LogWarning("{File} was kept: it may be another program's file", name);
        }
    }

    private JsonObject BuildExport()
    {
        var read = Read(string.Empty, new(DateOnly.MinValue, DateOnly.MaxValue));
        var consents = record.Load();
        var unreadable = consents.Health == ConsentFileHealth.Unreadable;
        var document = new JsonObject
        {
            ["exportedAt"] = KindWithdrawal.Text(time.GetUtcNow()),
            ["schemaVersion"] = SchemaVersion,
            ["consent"] = consents.Health == ConsentFileHealth.Ok ? consents.Root["kinds"]?[ConsentKind]?.DeepClone() : null,
            ["consentRecordUnreadable"] = unreadable,
            ["rows"] = read.IsRefused
                ? null
                : new JsonArray([.. read.Rows.Select(row => JsonSerializer.SerializeToNode(row, SnapshotJson.Options))]),
            ["unreadableFiles"] = new JsonArray(
                [.. database.ListCopies().Select(copy => (JsonNode)new JsonObject { ["name"] = copy.Name })]),
        };
        if (read.Refusal is { } refusal)
        {
            document["notRead"] = refusal.Reason;
            document["deletionPending"] = refusal == InsightsRefusal.WithdrawPending;
        }

        return document;
    }

    private InsightsRefusal? WriteRefusal()
    {
        var given = consent.IsGiven(ConsentKind);
        var deletePending = DeletePending;

        // Last, so that a withdrawal recorded since the gate was asked is seen.
        return Withdrawal() switch
        {
            null => InsightsRefusal.ConsentUnreadable,
            { Pending: true } => InsightsRefusal.WithdrawPending,
            _ when !given => InsightsRefusal.ConsentNotGiven,
            _ when !startup.Finished => InsightsRefusal.StartupUnfinished,
            _ => deletePending ? InsightsRefusal.DeletePending : null,
        };
    }

    private InsightsRefusal? Set(EffortRatingDraft draft)
    {
        if (WriteRefusal() is { } stopped)
        {
            return stopped;
        }

        // Taken once: both refusals and the stored time speak of this moment in this zone.
        var ratedAt = time.GetLocalNow();
        var ratedOn = DateOnly.FromDateTime(ratedAt.DateTime);
        var cutoff = InsightsRetention.Cutoff(ratedOn);
        if (EffortRatingRules.Refusal(draft.Day, ratedOn, cutoff) is { } refused)
        {
            return refused;
        }

        if (salt.GetOrCreate() is not { } hasher)
        {
            return InsightsRefusal.SaltUnavailable;
        }

        InsightsRefusal? pastRetention = null;
        var open = database.Run(create: true, connection =>
        {
            using var transaction = connection.BeginTransaction();
            var key = new[] { ("$source", draft.Source), ("$session", draft.SessionId) };
            using (var stored = Command(connection, "SELECT day FROM effort_ratings WHERE source = $source AND session_id = $session", key))
            {
                // A rating already past retention cannot be renewed with a later day.
                if (stored.ExecuteScalar() is string day && Day(day) < cutoff)
                {
                    pastRetention = InsightsRefusal.DayPastRetention;
                    return;
                }
            }

            Execute(
                connection,
                "INSERT INTO effort_ratings (source, session_id, day, rating, rated_at, project_hash, salt_id) "
                + "VALUES ($source, $session, $day, $rating, $ratedAt, $projectHash, $saltId) "
                + "ON CONFLICT (source, session_id) DO UPDATE SET rating = excluded.rating, rated_at = excluded.rated_at, "
                + "project_hash = excluded.project_hash, salt_id = excluded.salt_id",
                [
                    .. key,
                    ("$day", Text(draft.Day)),
                    ("$rating", Ratings[(int)draft.Rating]),
                    ("$ratedAt", ratedAt.ToString(TimeFormat, CultureInfo.InvariantCulture)),
                    ("$projectHash", hasher.Hash(draft.ProjectKey)),
                    ("$saltId", hasher.SaltId),
                ]);
            // A row left by an earlier delete would make a later interrupted delete skip its rows.
            Execute(connection, "DELETE FROM meta WHERE key = $key", ("$key", PendingRowKey));
            transaction.Commit();
        });
        return pastRetention ?? Refused(open.Status);
    }

    private InsightsRefusal? Remove(string source, string sessionId)
    {
        switch (Withdrawal())
        {
            case null:
                return InsightsRefusal.ConsentUnreadable;
            case { Pending: true }:
                return InsightsRefusal.WithdrawPending;
        }

        if (DeletePending)
        {
            return InsightsRefusal.DeletePending;
        }

        var open = database.Run(create: false, connection =>
        {
            Execute(
                connection,
                "DELETE FROM effort_ratings WHERE source = $source AND session_id = $session",
                ("$source", source),
                ("$session", sessionId));
            Checkpoint(connection);
        });
        return Missing(open.Status);
    }

    /// <summary>No database is nothing to report, unless a renamed one waits for the user: it holds ratings that were not read.</summary>
    private InsightsRefusal? Missing(DatabaseOpenStatus status) =>
        status != DatabaseOpenStatus.Missing ? Refused(status)
        : database.AwaitsUser() ? InsightsRefusal.DatabaseAwaitsUser
        : null;

    private InsightsRead<EffortRating> Read(string source, InsightsDayRange days)
    {
        var withdrawal = Withdrawal();
        if (withdrawal is null)
        {
            return InsightsRead<EffortRating>.Refused(InsightsRefusal.ConsentUnreadable);
        }

        if (withdrawal.Pending || (withdrawal.Withdrawn && (DeletePending || database.HoldsOwnData())))
        {
            return InsightsRead<EffortRating>.Refused(InsightsRefusal.WithdrawPending);
        }

        if (withdrawal.Withdrawn)
        {
            return InsightsRead<EffortRating>.Of([]);
        }

        var rows = new List<EffortRating>();
        var open = database.Run(create: false, connection =>
        {
            using var command = Command(
                connection,
                "SELECT session_id, day, rating, rated_at, project_hash, salt_id, source FROM effort_ratings "
                // An empty source means every source, for the export.
                + "WHERE ($source = '' OR source = $source) AND day BETWEEN $from AND $to ORDER BY day, session_id",
                ("$source", source),
                ("$from", Text(days.From)),
                ("$to", Text(days.To)));
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                rows.Add(new()
                {
                    Source = reader.GetString(6),
                    SessionId = reader.GetString(0),
                    Day = Day(reader.GetString(1)),
                    Rating = (EffortRatingValue)Array.IndexOf(Ratings, reader.GetString(2)),
                    RatedAt = DateTimeOffset.ParseExact(reader.GetString(3), TimeFormat, CultureInfo.InvariantCulture),
                    ProjectHash = reader.GetString(4),
                    SaltId = reader.GetString(5),
                });
            }
        });
        return Missing(open.Status) is { } refusal
            ? InsightsRead<EffortRating>.Refused(refusal)
            : InsightsRead<EffortRating>.Of(rows);
    }

    private bool Purge(IReadOnlySet<string> noticed)
    {
        var cutoff = InsightsRetention.Cutoff(DateOnly.FromDateTime(time.GetLocalNow().DateTime));
        try
        {
            // Rows first: the open finishes an interrupted rename, so that a side file is beside its copy before the copy goes.
            var open = database.Run(create: false, connection =>
            {
                Execute(connection, "DELETE FROM effort_ratings WHERE day < $cutoff", ("$cutoff", Text(cutoff)));
                // Also when no row went: a blocked checkpoint of an earlier erasure is made up here.
                Checkpoint(connection);
            });
            // A newer file, or one that only looks like ours, is never written: its old ratings stay, and that is reported.
            if (open.Status is not (DatabaseOpenStatus.Opened or DatabaseOpenStatus.Missing) && database.CarriesTrace())
            {
                logger.LogWarning(
                    database.IsOutOfReach()
                        ? "{File} holds effort ratings of a newer version; this version can neither purge nor delete it"
                        : "{File} holds effort ratings that the purge cannot remove; deleting the effort ratings removes it",
                    OwnInsightsFiles.DatabaseFileName);
            }
            else if (open.Status == DatabaseOpenStatus.Missing && database.HasOrphanedWal())
            {
                logger.LogWarning(
                    "{File} is left without its database and may hold effort ratings; the purge does not delete it",
                    OwnInsightsFiles.DatabaseFileName + OwnInsightsFiles.WalSuffix);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The effort ratings could not be purged ({ExceptionType})", ex.GetType().Name);
        }

        database.PurgeCopies(noticed);
        database.RemoveExpiredNotices();
        return true;
    }
}
