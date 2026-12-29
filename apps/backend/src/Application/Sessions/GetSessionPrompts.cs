using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Sessions;

/// <summary>The timeline per prompt of one session (#254), from its transcript.</summary>
public sealed record GetSessionPromptsQuery(string Id) : IQuery<SessionPromptsDto>, IValidatable
{
    public string? Validate() => SessionIdFormat.IsValid(Id) ? null : "id must be a GUID.";
}

public sealed record SessionPromptsDto(string SessionId, string Source, bool TranscriptPresent, IReadOnlyList<SessionPromptDto> Prompts);

/// <summary>One prompt, without its text. A missing value is null, never 0.</summary>
public sealed record SessionPromptDto(int Index, DateTimeOffset? At, DateOnly? Day, long? ContextTokens, long? ReplyMs);

public sealed class GetSessionPromptsQueryHandler(ISessionIndex index, TimeProvider clock)
    : IQueryHandler<GetSessionPromptsQuery, SessionPromptsDto>
{
    public async ValueTask<SessionPromptsDto> Handle(GetSessionPromptsQuery query, CancellationToken cancellationToken)
    {
        // The index leaves excluded sessions out, so those are not found either.
        var session = await index.FindAsync(query.Id, cancellationToken)
            ?? throw new NotFoundException($"Session {query.Id} was not found.");
        return SessionPromptsComposer.Compose(session, clock.LocalTimeZone);
    }
}
