using System;
using System.Collections.Generic;
using System.Text.Json;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// Collects the timeline per prompt of one Copilot CLI session from its events, which are read in the order they happened (#254).
/// Ids and counts only, no text.
/// </summary>
internal sealed class CopilotPromptTimeline
{
    private readonly List<PromptEntry> entries = [];
    private readonly List<DateTimeOffset> turnEnds = [];
    private readonly HashSet<string> countedRequests = new(StringComparer.Ordinal);
    private PromptEntry? awaitingUsage;
    private PromptEntry? running;
    private bool inReport;
    private bool namesDecisionSource;
    private DateTimeOffset? sortAt;

    /// <summary>Every event, so that one without a time takes that of the event before it.</summary>
    public void Seen(DateTimeOffset? at) => sortAt = at ?? sortAt;

    public void Prompt(string? id, DateTimeOffset? at, bool sentWhileWorking)
    {
        awaitingUsage = new PromptEntry(sortAt, id, at, sentWhileWorking, isReport: false);
        entries.Add(awaitingUsage);
        running = awaitingUsage;
        inReport = false;
    }

    public void Report()
    {
        awaitingUsage = null;
        running = null;
        inReport = true;
        entries.Add(new PromptEntry(sortAt, null, null, false, isReport: true));
    }

    public void TurnEnd(DateTimeOffset? at)
    {
        if (at is { } t)
        {
            turnEnds.Add(t);
        }
    }

    /// <summary>A usage record of the main agent. The first one after a prompt gives its context size, or none when it names none.</summary>
    public void Usage(JsonElement? usage)
    {
        if (awaitingUsage is null)
        {
            return;
        }

        // The raw figure, cached tokens included: that is what the model was given.
        var input = usage.Num("inputTokens");
        awaitingUsage.ContextTokens = input > 0 ? input : null;
        awaitingUsage = null;
    }

    /// <summary>
    /// A permission.completed, of the main agent or a subagent. It is a wait of the running prompt only when the user decided it:
    /// the source says who did, the result kind does not (docs/metrics.md, "Blocked time per prompt").
    /// </summary>
    public void PermissionCompleted(string? requestId, string? kind, string? decisionSource)
    {
        if (inReport || string.IsNullOrEmpty(decisionSource))
        {
            return;
        }

        namesDecisionSource = true;
        var decided = decisionSource == "human_response" && kind is not null
            && (kind.StartsWith("approved", StringComparison.Ordinal) || kind.StartsWith("denied", StringComparison.Ordinal));
        if (decided && running is not null && !string.IsNullOrEmpty(requestId) && countedRequests.Add(requestId))
        {
            running.PermissionWaits = (running.PermissionWaits ?? 0) + 1;
        }
    }

    public IReadOnlyList<SessionPrompt> Build()
    {
        // A session in which no completion names a source cannot say who decided: every prompt keeps null, not 0.
        if (namesDecisionSource)
        {
            foreach (var entry in entries)
            {
                entry.PermissionWaits ??= 0;
            }
        }

        return PromptTimeline.Build(entries, turnEnds);
    }
}
