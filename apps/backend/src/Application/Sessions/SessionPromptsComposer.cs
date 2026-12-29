using System;
using System.Linq;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Sessions;

/// <summary>Turns the timeline of a session into what the API returns. Reply time is worked out here, at read time, and kept nowhere.</summary>
public static class SessionPromptsComposer
{
    public static SessionPromptsDto Compose(Session session, TimeZoneInfo zone) => new(
        session.Id,
        session.Source.ToWire(),
        TranscriptPresent: true,
        [.. session.Prompts.Select(p => new SessionPromptDto(p.Index, p.At, DayOf(p.At, zone), p.ContextTokens, ReplyMsOf(p)))]);

    private static DateOnly? DayOf(DateTimeOffset? at, TimeZoneInfo zone) =>
        at is { } t ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, zone).DateTime) : null;

    // The first prompt answers nothing, and a prompt typed while the agent worked did not wait for the end of its turn.
    private static long? ReplyMsOf(SessionPrompt prompt)
    {
        if (prompt.Index == 0 || prompt.SentWhileWorking || prompt.At is not { } at || prompt.PrecedingTurnEndedAt is not { } ended)
        {
            return null;
        }

        var reply = (long)(at - ended).TotalMilliseconds;
        return reply < 0 ? null : reply;
    }
}
