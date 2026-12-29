using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Sessions;

/// <summary>The timeline per prompt of one session (#254), from its transcript, else from the stored records.</summary>
public sealed record GetSessionPromptsQuery(string Id) : IQuery<SessionPromptsDto>, IValidatable
{
    public string? Validate() => SessionIdFormat.IsValid(Id) ? null : "id must be a GUID.";
}

public sealed record SessionPromptsDto(string SessionId, string Source, bool TranscriptPresent, IReadOnlyList<SessionPromptDto> Prompts);

/// <summary>One prompt, without its text. A missing value is null, never 0.</summary>
public sealed record SessionPromptDto(int Index, DateTimeOffset? At, DateOnly? Day, long? ContextTokens, long? ReplyMs)
{
    public long? AgentWorkingMs { get; init; }

    /// <summary>Null when the transcript is gone or the prompt has no time; empty when nothing happened.</summary>
    public IReadOnlyList<PromptEventDto>? Events { get; init; }
}

/// <summary>A compaction, interruption or question under a prompt.</summary>
public sealed record PromptEventDto(string Kind, DateTimeOffset At);

/// <summary>A stored per-prompt record, as far as it is served.</summary>
public sealed record StoredPrompt(string Source, int Index, DateOnly Day, long? ContextTokens);

/// <summary>The stored records of a session whose transcript is gone.</summary>
public interface IStoredSessionPrompts
{
    /// <summary>The records in index order, or null when there is nothing that may be served.</summary>
    Task<IReadOnlyList<StoredPrompt>?> ReadAsync(string sessionId, CancellationToken cancellationToken);
}

public sealed class GetSessionPromptsQueryHandler(ISessionIndex index, IStoredSessionPrompts storedPrompts, TimeProvider clock)
    : IQueryHandler<GetSessionPromptsQuery, SessionPromptsDto>
{
    public async ValueTask<SessionPromptsDto> Handle(GetSessionPromptsQuery query, CancellationToken cancellationToken)
    {
        // The index leaves excluded sessions out; the stored read checks the exclusions again.
        var session = await index.FindAsync(query.Id, cancellationToken);
        if (session is not null)
        {
            return SessionPromptsComposer.Compose(session, clock.LocalTimeZone);
        }

        // No rows is nothing to serve, however the reader says it.
        var rows = await storedPrompts.ReadAsync(query.Id, cancellationToken);
        if (rows is not { Count: > 0 })
        {
            throw new NotFoundException($"Session {query.Id} was not found.");
        }

        // A record keeps no time, so there is none to give and no reply time to work out.
        return new SessionPromptsDto(
            query.Id,
            rows[0].Source,
            TranscriptPresent: false,
            [.. rows.Select(row => new SessionPromptDto(row.Index, null, row.Day, row.ContextTokens, null))]);
    }
}
