using System;
using System.Collections.Generic;
using System.Linq;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Sessions;

/// <summary>
/// Turns the timeline of a session into what the API returns. Reply time, events and working time are worked out here, at read
/// time, and kept nowhere.
/// </summary>
public static class SessionPromptsComposer
{
    public static SessionPromptsDto Compose(Session session, TimeZoneInfo zone)
    {
        var events = EventsByPrompt(session);

        // The working times come in the order of the prompts; when the two do not match, none can be told apart.
        var working = session.Timing.AgentWorkingMs;
        var matches = working.Count == session.Prompts.Count;

        return new SessionPromptsDto(
            session.Id,
            session.Source.ToWire(),
            TranscriptPresent: true,
            [.. session.Prompts.Select((p, i) => new SessionPromptDto(p.Index, p.At, DayOf(p.At, zone), p.ContextTokens, p.ReplyMs())
            {
                AgentWorkingMs = matches && p.At is not null ? working[i] : null,
                Events = p.At is null ? null : events[p.Index].ToArray() is { Length: > 0 } found ? found : [],
            })]);
    }

    // An event stands under the last prompt written before it; at the same time it is the earlier prompt's.
    private static ILookup<int, PromptEventDto> EventsByPrompt(Session session) => session.Events
        .OrderBy(e => e.At)
        .Select(e => (Event: e, Prompt: session.Prompts.LastOrDefault(p => p.At < e.At)))
        .Where(x => x.Prompt is not null)
        .ToLookup(x => x.Prompt!.Index, x => new PromptEventDto(WireName(x.Event.Kind), x.Event.At));

    private static string WireName(SessionEventKind kind) => kind switch
    {
        SessionEventKind.Compaction => "compaction",
        SessionEventKind.Interruption => "interruption",
        SessionEventKind.Question => "question",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static DateOnly? DayOf(DateTimeOffset? at, TimeZoneInfo zone) =>
        at is { } t ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, zone).DateTime) : null;
}
