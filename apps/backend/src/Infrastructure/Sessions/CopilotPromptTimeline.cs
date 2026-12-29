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
    private PromptEntry? awaitingUsage;
    private DateTimeOffset? sortAt;

    /// <summary>Every event, so that one without a time takes that of the event before it.</summary>
    public void Seen(DateTimeOffset? at) => sortAt = at ?? sortAt;

    public void Prompt(string? id, DateTimeOffset? at, bool sentWhileWorking)
    {
        awaitingUsage = new PromptEntry(sortAt, id, at, sentWhileWorking, isReport: false);
        entries.Add(awaitingUsage);
    }

    public void Report()
    {
        awaitingUsage = null;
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

    public IReadOnlyList<SessionPrompt> Build() => PromptTimeline.Build(entries, turnEnds);
}
