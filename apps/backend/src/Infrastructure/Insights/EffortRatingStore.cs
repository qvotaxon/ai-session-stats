using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Abstractions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;

namespace SessionInsights.Infrastructure.Insights;

/// <summary>
/// The effort ratings in <c>insights.db</c> (ADR-0021, amendment of #619; issue #629). A rating is written only with consent, and
/// without consent no database is made. The purge runs without consent and in every pause. The lock order is the lock of this kind,
/// then the gate of the database. The per-kind delete, the withdrawal and the export are not built yet, so the class does not yet
/// declare <see cref="IEffortRatingStore"/>.
/// </summary>
internal sealed class EffortRatingStore
{
    private const string ConsentKind = InsightsConsentKinds.EffortRatings;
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

    private bool DeletePending
    {
        get
        {
            var marker = fs.Path.Combine(root, OwnInsightsFiles.RatingsDeleteMarkerFileName);
            // Another program's file under this name counts as no marker.
            return fs.File.Exists(marker) && !InsightsFiles.IsForeign(fs, marker, OwnInsightsFiles.Watermark);
        }
    }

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

    /// <summary>A checkpoint that another connection blocks does not throw: it says so in its first column.</summary>
    private void Checkpoint(SqliteConnection connection)
    {
        using var command = Command(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
        if (command.ExecuteScalar() is 1L)
        {
            logger.LogWarning("The checkpoint of the effort ratings was blocked; the next purge tries again");
        }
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
    private DateTimeOffset? ReadWithdrawDone()
    {
        var path = fs.Path.Combine(root, OwnInsightsFiles.RatingsWithdrawDoneFileName);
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
            return null;
        }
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
            Execute(connection, "DELETE FROM meta WHERE key = $key", ("$key", "delete_pending:" + ConsentKind));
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
                "SELECT session_id, day, rating, rated_at, project_hash, salt_id FROM effort_ratings "
                + "WHERE source = $source AND day BETWEEN $from AND $to ORDER BY day, session_id",
                ("$source", source),
                ("$from", Text(days.From)),
                ("$to", Text(days.To)));
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                rows.Add(new()
                {
                    Source = source,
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
                    "{File} holds effort ratings that the purge cannot remove; deleting the effort ratings removes it",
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
