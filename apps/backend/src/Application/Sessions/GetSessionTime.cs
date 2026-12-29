using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Sessions;

/// <summary>Where the time of one session went and how many other sessions ran next to it (#256). Worked out at read time.</summary>
public sealed record GetSessionTimeQuery(string Id) : IQuery<SessionTimeDto>, IValidatable
{
    public string? Validate() => SessionIdFormat.IsValid(Id) ? null : "id must be a GUID.";
}

/// <summary>Durations and a count only: no date, time or window (ADR-0029).</summary>
public sealed record SessionTimeDto(string SessionId, string Source, AgentTimeDto Main, IReadOnlyList<SubagentTimeDto> Subagents, int? OtherActiveSessions);

public sealed record AgentTimeDto(long? WorkingMs, long? BlockedMs, long? WaitingOnSubagentsMs, long? UserTurnMs, long? OtherMs);

/// <summary>A subagent has no user's turn.</summary>
public sealed record SubagentTimeDto(int Index, string? Type, long? WorkingMs, long? BlockedMs, long? WaitingOnSubagentsMs, long? OtherMs);

public static class SessionTimeComposer
{
    public static SessionTimeDto Compose(Session session, IReadOnlyList<Session> all)
    {
        var main = session.Timing.Main;
        return new SessionTimeDto(
            session.Id,
            session.Source.ToWire(),
            new AgentTimeDto(main.WorkingMs, main.BlockedMs, main.WaitingOnSubagentsMs, main.UserTurnMs, main.OtherMs),
            [.. session.Timing.Subagents.Select((s, index) => new SubagentTimeDto(index, s.Type, s.Time.WorkingMs, s.Time.BlockedMs, s.Time.WaitingOnSubagentsMs, s.Time.OtherMs))],
            ParallelWork.OtherActiveSessions(session, all));
    }
}

public sealed class GetSessionTimeQueryHandler(ISessionIndex index) : IQueryHandler<GetSessionTimeQuery, SessionTimeDto>
{
    public async ValueTask<SessionTimeDto> Handle(GetSessionTimeQuery query, CancellationToken cancellationToken)
    {
        // The index leaves excluded sessions out, here and in the list the parallel count is taken over.
        var session = await index.FindAsync(query.Id, cancellationToken)
            ?? throw new NotFoundException($"Session {query.Id} was not found.");
        return SessionTimeComposer.Compose(session, await index.GetAllAsync(cancellationToken));
    }
}
