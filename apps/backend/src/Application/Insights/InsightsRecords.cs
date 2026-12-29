using System;

namespace SessionInsights.Application.Insights;

/// <summary>
/// One per-prompt record (kind <c>prompt-records</c>), with the fields of <c>docs/metrics.md</c> and no others. It does not hold
/// <c>agentWorkingMs</c> (not stored), the prompt's length in words, or any event flag. A measure a source cannot give is null
/// (not available), never 0.
/// </summary>
public sealed record PromptRecord
{
    public required string Source { get; init; }

    public required string SessionId { get; init; }

    public required string ProjectHash { get; init; }

    public required string SaltId { get; init; }

    public required string PromptId { get; init; }

    public required int PromptIndex { get; init; }

    /// <summary>The local day of the prompt.</summary>
    public required DateOnly Day { get; init; }

    public long? ContextTokens { get; init; }

    /// <summary>
    /// Null when the session writes no permission events or this prompt's count cannot be known; 0 when the session writes them
    /// and this prompt had none.
    /// </summary>
    public int? PermissionWaits { get; init; }
}

/// <summary>The three answers of an effort rating, in the words the user sees.</summary>
public enum EffortRatingValue
{
    Smooth,
    SomeFriction,
    HardGoing,
}

/// <summary>One effort rating (kind <c>effort-ratings</c>) of one session, with the fields of <c>docs/metrics.md</c> and no others.</summary>
public sealed record EffortRating
{
    public required string Source { get; init; }

    public required string SessionId { get; init; }

    public required string ProjectHash { get; init; }

    public required string SaltId { get; init; }

    public required EffortRatingValue Rating { get; init; }

    public required DateTimeOffset RatedAt { get; init; }

    /// <summary>The local day of the rated session. A change of the rating keeps it.</summary>
    public required DateOnly Day { get; init; }
}

/// <summary>
/// A rating as the caller gives it. The store sets the time of rating, and hashes <see cref="ProjectKey"/> inside its lock; the key
/// itself is never stored.
/// </summary>
public sealed record EffortRatingDraft(string Source, string SessionId, string ProjectKey, DateOnly Day, EffortRatingValue Rating);

/// <summary>One count of build and test runs of a session and a day for one command category (kind <c>build-test-outcomes</c>). It never holds command text.</summary>
public sealed record BuildTestOutcome
{
    public required string Source { get; init; }

    public required string SessionId { get; init; }

    public required DateOnly Day { get; init; }

    public required string ProjectHash { get; init; }

    public required string SaltId { get; init; }

    /// <summary>A category of the fixed list, <c>&lt;ecosystem&gt;:&lt;action&gt;</c>.</summary>
    public required string CommandCategory { get; init; }

    public required string AllowlistVersion { get; init; }

    public required int Runs { get; init; }

    public required int Failures { get; init; }
}
