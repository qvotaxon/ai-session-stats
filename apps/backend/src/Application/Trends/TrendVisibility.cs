using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.Trends;

/// <summary>Which states show stored history (#550, owner decisions of 2026-12-20 and 2026-12-22).</summary>
public static class TrendVisibility
{
    public static bool ShowsHistory(UsageHistoryStatus status) =>
        status is
        {
            ClearPending: false,
            StoreUnreadable: false,
            State: ConsentState.Given or ConsentState.NewTextPending or ConsentState.NewTextDeclined,
        };
}
