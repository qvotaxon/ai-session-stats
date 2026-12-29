using System;

namespace SessionInsights.Domain.Sessions;

/// <summary>
/// One user prompt of a session, without its text (#254). Held in memory only; a missing value is null, never 0.
/// </summary>
/// <param name="Id">The source's own id of the prompt, or null when it wrote none.</param>
/// <param name="Index">Position among the prompts of the session, from 0, by time and then read order.</param>
/// <param name="At">When the prompt was written.</param>
/// <param name="ContextTokens">What the model was given for the first request after the prompt (docs/metrics.md, "Context size per prompt").</param>
/// <param name="ContextFromFallback">The request was taken by its position, not found through the prompt's own chain (Claude Code).</param>
/// <param name="PrecedingTurnEndedAt">
/// The last end of the main agent's turn after the previous prompt, or null. Null when that prompt has no time or a report turn lies between.
/// </param>
/// <param name="SentWhileWorking">The prompt was typed while the agent was still working.</param>
public sealed record SessionPrompt(
    string? Id,
    int Index,
    DateTimeOffset? At,
    long? ContextTokens,
    bool ContextFromFallback,
    DateTimeOffset? PrecedingTurnEndedAt,
    bool SentWhileWorking)
{
    /// <summary>
    /// The permission requests under this prompt that the user decided (docs/metrics.md, "Blocked time per prompt"), or null
    /// when the transcript cannot say who decided or cannot show this prompt's count.
    /// </summary>
    public int? PermissionWaits { get; init; }

    /// <summary>
    /// The user's reply time (docs/metrics.md, "User reply time per prompt"), or null. The first prompt answers nothing, and a
    /// prompt typed while the agent worked did not wait for the end of its turn.
    /// </summary>
    public long? ReplyMs()
    {
        if (Index == 0 || SentWhileWorking || At is not { } at || PrecedingTurnEndedAt is not { } ended)
        {
            return null;
        }

        var reply = (long)(at - ended).TotalMilliseconds;
        return reply < 0 ? null : reply;
    }
}
