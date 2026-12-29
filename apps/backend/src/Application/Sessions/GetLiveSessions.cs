using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Application.Sessions;

/// <summary>What each running session is doing now (#256). Judged with the clock at each request and stored nowhere.</summary>
public sealed record GetLiveSessionsQuery : IQuery<LiveSessionsDto>;

public sealed record LiveSessionsDto(IReadOnlyList<LiveSessionDto> Sessions);

/// <summary>No time, duration or count: a time since the user's turn started would be a running reply time (ADR-0029).</summary>
public sealed record LiveSessionDto(string Id, string Source, string Title, string? Project, string State);

public static class LiveSessionsComposer
{
    public static LiveSessionsDto Compose(IReadOnlyList<Session> sessions, DateTimeOffset now) => new(
        [.. sessions
            .Select(s => (Session: s, State: LiveStates.Of(s.Timing.Live, now)))
            .Where(s => s.State is not null)
            .OrderByDescending(s => s.Session.Timing.Live.LastActivityAt)
            .Select(s => new LiveSessionDto(s.Session.Id, s.Session.Source.ToWire(), s.Session.Title, s.Session.Project, ToWire(s.State!.Value)))]);

    private static string ToWire(LiveState state) => state switch
    {
        LiveState.Working => "working",
        LiveState.WaitingOnUser => "waitingOnUser",
        _ => "userTurn",
    };
}

public sealed class GetLiveSessionsQueryHandler(ISessionIndex index, TimeProvider clock) : IQueryHandler<GetLiveSessionsQuery, LiveSessionsDto>
{
    public async ValueTask<LiveSessionsDto> Handle(GetLiveSessionsQuery query, CancellationToken cancellationToken) =>
        LiveSessionsComposer.Compose(await index.GetAllAsync(cancellationToken), clock.GetUtcNow());
}
