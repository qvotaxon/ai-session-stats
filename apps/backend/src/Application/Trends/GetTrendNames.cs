using System;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.Trends;

/// <summary>Usage by name over the stored usage history (#640). The query is the one of <see cref="GetTrendsQuery"/>.</summary>
public sealed record GetTrendNamesQuery(string? From = null, string? To = null, string? Source = null, string? Project = null)
    : IQuery<TrendNamesDto>, IValidatable
{
    public string? Validate() => AsTrends().Validate();

    public TrendFilter ToFilter() => AsTrends().ToFilter();

    private GetTrendsQuery AsTrends() => new(From, To, Source, Project);
}

public sealed class GetTrendNamesQueryHandler(ISnapshotStore store, IConsentService consent, TimeProvider clock)
    : IQueryHandler<GetTrendNamesQuery, TrendNamesDto>
{
    public async ValueTask<TrendNamesDto> Handle(GetTrendNamesQuery query, CancellationToken cancellationToken)
    {
        // The store returns name rows whatever the consent says, so the rows are not read unless the marker and both consent states allow it.
        var markerBefore = await store.ReadClearMarkerAsync(cancellationToken);
        var mayRead = markerBefore.State == ClearMarkerState.Missing
            && TrendVisibility.ShowsNames(
                consent.StateOf(ConsentKinds.UsageHistory), consent.StateOf(ConsentKinds.AgentNames));
        var read = mayRead ? await store.ReadAsync(cancellationToken) : null;

        // Both states and the marker are read after the rows, so that a withdrawal or a failed Clear during the read shows nothing.
        var markerAfter = await store.ReadClearMarkerAsync(cancellationToken);
        var status = UsageHistoryStatus.From(
            consent.StateOf(ConsentKinds.UsageHistory), markerBefore, markerAfter, read?.Health, heldSessions: null);
        var agentNames = consent.StateOf(ConsentKinds.AgentNames);

        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        // A stop of the history stops the names with it (#924).
        var stopped = consent.IsStopped(ConsentKinds.AgentNames)
            && agentNames is not (ConsentState.NotAsked or ConsentState.Declined or ConsentState.Withdrawn);
        var shows = !stopped && read is not null && TrendVisibility.ShowsHistory(status) && TrendVisibility.ShowsNames(status.State, agentNames);

        return new TrendNamesDto(
            ConsentLabels.Of(status.State),
            ConsentLabels.Of(agentNames),
            status.ClearPending,
            status.StoreUnreadable,
            shows ? NameRules.Build(read!.Rows, read.Names, query.ToFilter(), today) : [],
            stopped);
    }
}
