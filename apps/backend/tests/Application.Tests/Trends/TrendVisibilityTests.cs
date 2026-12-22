using System;
using System.Linq;
using SessionInsights.Application.Snapshots;
using SessionInsights.Application.Trends;
using Shouldly;
using Xunit;

namespace SessionInsights.Application.Tests.Trends;

public sealed class TrendVisibilityTests
{
    [Theory]
    [InlineData(ConsentState.RecordMissing, "record-missing", false)]
    [InlineData(ConsentState.RecordUnreadable, "record-unreadable", false)]
    [InlineData(ConsentState.NotAsked, "not-asked", false)]
    [InlineData(ConsentState.Withdrawn, "withdrawn", false)]
    [InlineData(ConsentState.Declined, "declined", false)]
    [InlineData(ConsentState.Given, "given", true)]
    [InlineData(ConsentState.NewTextPending, "new-text-pending", true)]
    [InlineData(ConsentState.NewTextDeclined, "new-text-declined", true)]
    public void ShowsHistory_PerConsentState(ConsentState state, string label, bool shows)
    {
        TrendVisibility.ShowsHistory(new UsageHistoryStatus(state, false, false, null)).ShouldBe(shows);
        ConsentLabels.Of(state).ShouldBe(label);
    }

    [Fact]
    public void ShowsHistory_ClearPendingOrStoreUnreadable_NeverShows()
    {
        foreach (var state in Enum.GetValues<ConsentState>())
        {
            TrendVisibility.ShowsHistory(new UsageHistoryStatus(state, true, false, null)).ShouldBeFalse(state.ToString());
            TrendVisibility.ShowsHistory(new UsageHistoryStatus(state, false, true, null)).ShouldBeFalse(state.ToString());
        }
    }

    [Fact]
    public void ShowsNames_EveryPairOfStates_NeedsBoth()
    {
        ConsentState[] shown = [ConsentState.Given, ConsentState.NewTextPending, ConsentState.NewTextDeclined];
        foreach (var history in Enum.GetValues<ConsentState>())
        {
            foreach (var names in Enum.GetValues<ConsentState>())
            {
                TrendVisibility.ShowsNames(history, names)
                    .ShouldBe(shown.Contains(history) && shown.Contains(names), $"{history}, {names}");
            }
        }
    }

    [Theory]
    [InlineData(ClearMarkerState.Missing, ClearMarkerState.Missing, SnapshotHealth.Ok, false, false)]
    [InlineData(ClearMarkerState.Missing, ClearMarkerState.Missing, SnapshotHealth.IndexUnreadable, false, true)]
    [InlineData(ClearMarkerState.Missing, ClearMarkerState.Missing, SnapshotHealth.JournalUnreadable, false, true)]
    [InlineData(ClearMarkerState.Ok, ClearMarkerState.Missing, null, true, false)]
    [InlineData(ClearMarkerState.Missing, ClearMarkerState.Unreadable, SnapshotHealth.IndexUnreadable, true, false)]
    public void From_DerivesTheFlags(
        ClearMarkerState before, ClearMarkerState after, SnapshotHealth? health, bool clearPending, bool storeUnreadable)
    {
        var status = UsageHistoryStatus.From(
            ConsentState.Given, new ClearMarkerRead(before, null), new ClearMarkerRead(after, null), health, 3);

        status.ShouldBe(new UsageHistoryStatus(ConsentState.Given, clearPending, storeUnreadable, 3));
    }
}
