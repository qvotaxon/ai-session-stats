using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SessionInsights.Application.Insights;

/// <summary>A range of local days, both ends included.</summary>
public readonly record struct InsightsDayRange(DateOnly From, DateOnly To);

/// <summary>Why a read returned no rows although the kind may hold some. The reason is a stable name, not text for the user.</summary>
public sealed record InsightsRefusal(string Reason)
{
    /// <summary>The kind's withdrawal was recorded and the deletion of its data has not completed yet. Nothing of the kind is read.</summary>
    public static InsightsRefusal WithdrawPending { get; } = new("withdraw_pending");

    /// <summary>A per-kind delete did not finish: nothing is written or removed until it has.</summary>
    public static InsightsRefusal DeletePending { get; } = new("delete_pending");

    public static InsightsRefusal ConsentNotGiven { get; } = new("consent_not_given");

    public static InsightsRefusal ConsentUnreadable { get; } = new("consent_unreadable");

    public static InsightsRefusal StartupUnfinished { get; } = new("startup_unfinished");

    public static InsightsRefusal DayInFuture { get; } = new("day_in_future");

    public static InsightsRefusal DayPastRetention { get; } = new("day_past_retention");

    public static InsightsRefusal SaltUnavailable { get; } = new("salt_unavailable");

    public static InsightsRefusal DatabaseNewer { get; } = new("database_newer");

    public static InsightsRefusal DatabaseUnreadable { get; } = new("database_unreadable");

    public static InsightsRefusal DatabaseNotOurs { get; } = new("database_not_ours");

    /// <summary>A database was renamed aside and the user has not acknowledged that yet.</summary>
    public static InsightsRefusal DatabaseAwaitsUser { get; } = new("database_awaits_user");

    public static InsightsRefusal DatabaseFailed { get; } = new("database_failed");
}

/// <summary>
/// What a completed delete left: the bare names of files under the app's own names in the <c>insights</c> folder that were kept
/// because they may be somebody else's. While there is one, not everything is gone.
/// </summary>
public sealed record InsightsDeletion(IReadOnlyList<string> KeptFiles)
{
    public static InsightsDeletion Complete { get; } = new([]);
}

/// <summary>
/// The result of a read: the rows, or a refusal. A refusal is never an empty result, so a caller can tell "nothing stored" from
/// "not read". The weekly read API maps <see cref="InsightsRefusal.WithdrawPending"/> to its reason <c>consentOff</c>, so a kind
/// that is refused never shows 0 or a sample of 0.
/// </summary>
public sealed record InsightsRead<TRecord>
{
    private InsightsRead(IReadOnlyList<TRecord> rows, InsightsRefusal? refusal)
    {
        Rows = rows;
        Refusal = refusal;
    }

    /// <summary>The rows. Always empty when <see cref="Refusal"/> is set.</summary>
    public IReadOnlyList<TRecord> Rows { get; }

    public InsightsRefusal? Refusal { get; }

    public bool IsRefused => Refusal is not null;

    public static InsightsRead<TRecord> Of(IReadOnlyList<TRecord> rows) => new(rows, null);

    public static InsightsRead<TRecord> Refused(InsightsRefusal refusal) => new([], refusal);
}

/// <summary>
/// What every insights kind store offers to a reader. The write surfaces are not here: each kind's writer is built with its store.
/// </summary>
public interface IInsightsKindStore<TRecord>
{
    /// <summary>
    /// The rows of <paramref name="source"/> whose local day lies in <paramref name="days"/>. A kind that is withdraw pending
    /// answers with <see cref="InsightsRefusal.WithdrawPending"/> and no rows; it never answers with an empty list.
    /// </summary>
    Task<InsightsRead<TRecord>> ReadAsync(string source, InsightsDayRange days, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes this kind's stored data at the user's request, and nothing of any other kind. It throws when the delete did not
    /// complete; the result names the files that were kept.
    /// </summary>
    Task<InsightsDeletion> DeleteAsync(CancellationToken cancellationToken);

    /// <summary>As <see cref="DeleteAsync"/>, because the consent for this kind was withdrawn.</summary>
    Task<InsightsDeletion> WithdrawDeleteAsync(CancellationToken cancellationToken);

    /// <summary>Every stored row of this kind, for the user's export. A kind that is withdraw pending is refused, like a read.</summary>
    Task<InsightsRead<TRecord>> ExportAsync(CancellationToken cancellationToken);
}

/// <summary>Kind <c>prompt-records</c>. The day range is the local day of each prompt.</summary>
public interface IPromptRecordStore : IInsightsKindStore<PromptRecord>;

/// <summary>
/// Kind <c>effort-ratings</c>. The day range is the local day of the rated session, not the day of rating, so a rating made on a
/// Monday for a session of the Friday before is read with that Friday. The write surface is here, unlike that of the other kinds,
/// because the rating screen calls through this layer. Both writes return null when done.
/// </summary>
public interface IEffortRatingStore : IInsightsKindStore<EffortRating>
{
    /// <summary>Stores or changes the rating of one session.</summary>
    Task<InsightsRefusal?> SetAsync(EffortRatingDraft draft, CancellationToken cancellationToken);

    /// <summary>Clears the rating of one session. It needs no consent and creates nothing.</summary>
    Task<InsightsRefusal?> RemoveAsync(string source, string sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// The files a delete or withdrawal keeps, worked out from the disk at each call, because a withdrawal runs in the background
    /// and a delete can finish at the next start.
    /// </summary>
    Task<IReadOnlyList<string>> KeptFilesAsync(CancellationToken cancellationToken);
}

/// <summary>Kind <c>build-test-outcomes</c>. The day range is the local day of each outcome row.</summary>
public interface IBuildTestOutcomeStore : IInsightsKindStore<BuildTestOutcome>;
