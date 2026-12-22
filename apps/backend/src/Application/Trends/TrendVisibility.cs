using SessionInsights.Application.Snapshots;

namespace SessionInsights.Application.Trends;

/// <summary>Which states show stored history and names (#550, #640, owner decisions of 2026-12-20 and 2026-12-22).</summary>
public static class TrendVisibility
{
    public static bool ShowsHistory(UsageHistoryStatus status) =>
        status is { ClearPending: false, StoreUnreadable: false } && ShowsHistory(status.State);

    /// <summary>Whether the consent state alone allows history; a reader asks this before it reads any row.</summary>
    public static bool ShowsHistory(ConsentState state) =>
        state is ConsentState.Given or ConsentState.NewTextPending or ConsentState.NewTextDeclined;

    /// <summary>Whether the two consent states allow stored names (#640); a reader asks this before it reads any row.</summary>
    public static bool ShowsNames(ConsentState history, ConsentState names) =>
        ShowsHistory(history) && names is ConsentState.Given or ConsentState.NewTextPending or ConsentState.NewTextDeclined;
}
