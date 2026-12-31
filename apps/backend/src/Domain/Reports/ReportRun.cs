using System;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Domain.Reports;

public enum ReportStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Cancelled,
}

/// <summary>What is known about the copy of a report run that the CLI saved in its own history.</summary>
public enum SavedCopyState
{
    /// <summary>No CLI was started, so there is no copy and nothing was sent.</summary>
    NotStarted,

    /// <summary>The copy was deleted, or the run was stopped before the CLI made one.</summary>
    Deleted,

    /// <summary>The copy can still be there.</summary>
    NotConfirmed,
}

public sealed class ReportRun
{
    public required string Id { get; init; }
    public required string SessionId { get; init; }
    public required int Version { get; init; }
    public ReportStatus Status { get; set; }
    public required SessionSource Cli { get; init; }
    public bool Forked { get; init; }
    public string? ForkedSessionId { get; set; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; set; }
    public long DurationMs { get; set; }
    public int? ExitCode { get; set; }
    public string? Error { get; set; }

    /// <summary>Null while the run is active, for a Claude run that started (it saves no copy), and for a run from before this was recorded.</summary>
    public SavedCopyState? SavedCopy { get; set; }

    public bool IsActive => Status is ReportStatus.Queued or ReportStatus.Running;
}

public static class ReportConstants
{
    public const string Prompt = "Give me a session report in markdown format";
}
