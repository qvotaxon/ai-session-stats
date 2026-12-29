using System;
using System.Collections.Generic;
using System.Linq;

namespace SessionInsights.Domain.Sessions;

/// <summary>The two limits of docs/metrics.md, "Where a session's time went".</summary>
public static class ActivityLimits
{
    /// <summary>Activity rows at most this far apart belong to one activity window.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMinutes(5);

    /// <summary>A session whose last activity is longer ago than this is not live.</summary>
    public static readonly TimeSpan LiveFor = TimeSpan.FromMinutes(60);
}

/// <summary>What one event of an agent's transcript says. A call, a prompt and <see cref="Work"/> are activity; the others are marks.</summary>
public enum ActivityKind
{
    Work,
    Prompt,
    QueuedPrompt,
    CallStart,
    CallEnd,
    TurnEnd,
    Abort,

    /// <summary>A row of a report turn: the gap across it is counted in no part.</summary>
    Left,
}

public enum CallKind
{
    Tool,
    Subagent,
    Question,
}

/// <summary>A time, a kind and a call id: no text and no tool arguments.</summary>
public sealed record ActivityEvent(DateTimeOffset At, ActivityKind Kind, string? CallId = null, CallKind Call = CallKind.Tool);

public sealed record SubagentActivity(string? Type, IReadOnlyList<ActivityEvent> Events);

public sealed record ActivityWindow(DateTimeOffset Start, DateTimeOffset End);

/// <summary>Where the time of one agent went. A value that is not available is null, never 0.</summary>
public sealed record AgentTime(long? WorkingMs, long? BlockedMs, long? WaitingOnSubagentsMs, long? UserTurnMs, long? OtherMs)
{
    public static AgentTime NotAvailable { get; } = new(null, null, null, null, null);
}

public sealed record SubagentTime(string? Type, AgentTime Time);

/// <summary>The last state of a session as its transcript was read. The clock turns it into a <see cref="LiveState"/>.</summary>
public sealed record LiveSignal(
    DateTimeOffset? LastActivityAt,
    bool QuestionOpen,
    bool MainWorking,
    bool SubagentCallOpen,
    DateTimeOffset? LastSubagentActivityAt,
    bool ShutDown)
{
    public static LiveSignal None { get; } = new(null, false, false, false, null, false);
}

public sealed record SessionTiming(AgentTime Main, IReadOnlyList<SubagentTime> Subagents, IReadOnlyList<ActivityWindow> Windows, LiveSignal Live)
{
    public static SessionTiming Empty { get; } = new(AgentTime.NotAvailable, [], [], LiveSignal.None);
}

/// <summary>Divides the time of each agent by what it was doing before each gap between two of its rows.</summary>
public static class SessionTimeCalculator
{
    public static SessionTiming Calculate(
        IReadOnlyList<ActivityEvent> main,
        IReadOnlyList<SubagentActivity> subagents,
        IReadOnlyList<SessionPrompt> prompts,
        DateTimeOffset? shutDownAt) => SessionTiming.Empty;
}
