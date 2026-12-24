using System;
using System.Text.Json.Serialization;

namespace SessionInsights.Application.Snapshots;

/// <summary>Whether a read of the transcript file was complete; an incomplete read never lowers a stored value.</summary>
public enum ReadKind
{
    Complete,
    Incomplete,
}

/// <summary>
/// One metric row (ADR-0008, amendments of 2026-12-19 and 2026-12-20): a slice of (source, session, transcript file, day,
/// model), or a <c>session-total:&lt;kind&gt;</c> row. <see cref="Model"/> is null on the modelless slice. A measure that a
/// source cannot give is null (not available), never 0. It holds no name, no path, no file name and no coverage field.
/// </summary>
public sealed record ContributionRecord
{
    public required string ContributionId { get; init; }

    public required string Source { get; init; }

    public required string SessionId { get; init; }

    /// <summary>Local date of the slice; for a session total the day of the session start.</summary>
    public required DateOnly Day { get; init; }

    public string? Model { get; init; }

    /// <summary>
    /// Null on a slice. On a <c>session-total:&lt;kind&gt;</c> row, that kind (<see cref="SessionTotalKinds"/>), the same text
    /// that went into the <c>contributionId</c>. Without it a premium-requests or nano-AIU total looks like a modelless slice
    /// and a per-model total like a model slice, and a reader of the store could add a total to the slices of its session.
    /// </summary>
    public string? SessionTotalKind { get; init; }

    /// <summary>
    /// A session total is never added to the values of the slices of the same session (ADR-0008, "Session totals"). It is
    /// derived from <see cref="SessionTotalKind"/> and is not stored: a second stored copy could disagree with the kind.
    /// </summary>
    [JsonIgnore]
    public bool IsSessionTotal => SessionTotalKind is not null;

    /// <summary>
    /// The opaque file key of the transcript file this slice was built from (<see cref="IContributionIdBuilder.FileKey"/>); null on a
    /// session total. The store hashes it with the source and session into the file group key of its month index
    /// (<see cref="IContributionIdBuilder.FileGroupKey"/>). Never stored on its own: it is not written to any file.
    /// </summary>
    [JsonIgnore]
    public string? FileKey { get; init; }

    public long? InputTokens { get; init; }

    public long? OutputTokens { get; init; }

    public long? CacheReadTokens { get; init; }

    public long? CacheWriteTokens { get; init; }

    public long? ReasoningTokens { get; init; }

    public decimal? CostUsd { get; init; }

    public double? CostPremiumRequests { get; init; }

    public double? CostNanoAiu { get; init; }

    public string? CostLabel { get; init; }

    public long? ToolCalls { get; init; }

    public long? ToolFailures { get; init; }

    public long? SkillInvocations { get; init; }

    public long? SubagentInvocations { get; init; }

    public long? Hooks { get; init; }

    public long? HookFailures { get; init; }

    public long? PermissionDenials { get; init; }

    public long? UserTurns { get; init; }

    public long? AssistantTurns { get; init; }

    public long? SubagentAssistantTurns { get; init; }

    /// <summary>Request count of a per-model session total (<c>model:&lt;model&gt;</c>); null on every other row.</summary>
    public long? Requests { get; init; }

    public required string ProjectHash { get; init; }

    public required string SaltId { get; init; }

    /// <summary>Whether the slice carries harness evidence: yes or no, not which kind (#728).</summary>
    public bool HarnessUsed { get; init; }

    /// <summary>Set only when every event on the slice has the same attributed version; otherwise null (unknown).</summary>
    public string? HarnessVersion { get; init; }

    public string? CliVersion { get; init; }

    /// <summary>
    /// How completely the transcript behind this row was read. An input of the store's write only: it is not written to any file,
    /// so it is null on a row that was read from the store.
    /// </summary>
    [JsonIgnore]
    public ReadKind? ReadKind { get; init; }

    public required int SchemaVersion { get; init; }
}
