namespace SessionInsights.Application.Snapshots;

/// <summary>What every reader of the usage history reports about it, next to its figures (#550, and #554).</summary>
/// <param name="ClearPending">A Clear began and is not finished: no figures and no rows are shown.</param>
/// <param name="StoreUnreadable">The store's index or journal cannot be read. False while a Clear is pending, which also explains it, and when the rows were not read because the consent state shows none.</param>
/// <param name="HeldSessions">The writer's count of held sessions; null until its first pass wrote.</param>
public sealed record UsageHistoryStatus(ConsentState State, bool ClearPending, bool StoreUnreadable, int? HeldSessions)
{
    /// <summary>
    /// The marker is read before and after the rows, so that a Clear that fails during the read shows nothing.
    /// <paramref name="health"/> is null when the rows were not read.
    /// </summary>
    public static UsageHistoryStatus From(
        ConsentState state, ClearMarkerRead markerBefore, ClearMarkerRead markerAfter, SnapshotHealth? health, int? heldSessions)
    {
        var clearPending = markerBefore.State != ClearMarkerState.Missing || markerAfter.State != ClearMarkerState.Missing;
        var unreadable = !clearPending && health is SnapshotHealth.IndexUnreadable or SnapshotHealth.JournalUnreadable;
        return new UsageHistoryStatus(state, clearPending, unreadable, heldSessions);
    }
}
