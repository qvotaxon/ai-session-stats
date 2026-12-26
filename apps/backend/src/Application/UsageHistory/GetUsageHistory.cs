using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Mediator;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.UsageHistory;

/// <summary>The read of <c>GET /api/v1/usage-history</c> (#554).</summary>
public sealed record GetUsageHistoryQuery : IQuery<UsageHistoryDto>;

public sealed class GetUsageHistoryQueryHandler(
    ISnapshotStore store,
    IConsentService consent,
    IConsentGate gate,
    IHeldSessionCount held,
    IUsageHistoryFiles files,
    IExcludedSessions excluded,
    ConsentCatalogue catalogue) : IQueryHandler<GetUsageHistoryQuery, UsageHistoryDto>
{
    private static readonly ClearMarkerRead UnreadableMarker = new(ClearMarkerState.Unreadable, null);

    public async ValueTask<UsageHistoryDto> Handle(GetUsageHistoryQuery query, CancellationToken cancellationToken)
    {
        // The marker is asked first and the rows are not read while it exists: a file that another program holds is the usual reason
        // for a failed Clear. A failing read never fails the answer, which must still carry the folder and the Clear flag (#554, D3).
        var markerBefore = await ReadMarkerAsync(cancellationToken);
        var read = markerBefore.State == ClearMarkerState.Missing ? await ReadRowsAsync(cancellationToken) : null;

        var hasher = await store.GetProjectHasherAsync(cancellationToken);
        var clearedAt = await ReadClearedAtAsync(cancellationToken);
        var gateGiven = gate.IsGiven(ConsentKinds.UsageHistory);

        // The state and the marker are read again after the rows, so that a Clear that failed during the read shows no figure.
        var markerAfter = await ReadMarkerAsync(cancellationToken);

        return UsageHistoryRules.Compose(
            new UsageHistoryInputs(
                consent.StateOf(ConsentKinds.UsageHistory),
                consent.StateOf(ConsentKinds.AgentNames),
                markerBefore,
                markerAfter,
                read,
                held.Count,
                hasher is not null,
                clearedAt,
                gateGiven,
                files.Read(),
                IsExcludedListUnreadable()),
            catalogue);
    }

    private bool IsExcludedListUnreadable()
    {
        try
        {
            _ = excluded.List();
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private async Task<ClearMarkerRead> ReadMarkerAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await store.ReadClearMarkerAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A marker that cannot be read is treated as one that exists: the safe reading, no figure is shown.
            return UnreadableMarker;
        }
    }

    private async Task<SnapshotRead?> ReadRowsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await store.ReadAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<ClearedAtRead?> ReadClearedAtAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await store.ReadClearedAtAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // "Not known": the new project key is not refused because of it.
            return null;
        }
    }
}
