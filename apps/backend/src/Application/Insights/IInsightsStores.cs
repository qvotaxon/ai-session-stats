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

    /// <summary>Deletes this kind's stored data at the user's request, and nothing of any other kind.</summary>
    Task DeleteAsync(CancellationToken cancellationToken);

    /// <summary>Deletes this kind's stored data because its consent was withdrawn, and nothing of any other kind.</summary>
    Task WithdrawDeleteAsync(CancellationToken cancellationToken);

    /// <summary>Every stored row of this kind, for the user's export. A kind that is withdraw pending is refused, like a read.</summary>
    Task<InsightsRead<TRecord>> ExportAsync(CancellationToken cancellationToken);
}

/// <summary>Kind <c>prompt-records</c>. The day range is the local day of each prompt.</summary>
public interface IPromptRecordStore : IInsightsKindStore<PromptRecord>;

/// <summary>
/// Kind <c>effort-ratings</c>. The day range will mean the local day of the rated session, not the day of rating, so a rating
/// made on a Monday for a session of the Friday before is read with that Friday. The stored field that carries that day is not
/// part of <see cref="EffortRating"/> yet.
/// </summary>
public interface IEffortRatingStore : IInsightsKindStore<EffortRating>;

/// <summary>Kind <c>build-test-outcomes</c>. The day range is the local day of each outcome row.</summary>
public interface IBuildTestOutcomeStore : IInsightsKindStore<BuildTestOutcome>;
